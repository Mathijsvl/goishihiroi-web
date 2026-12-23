/*
 * Goishi Hiroi — browser client.
 *
 * The browser only draws the board and gives instant feedback.
 * The server is the authority: it hands out one unlocked level at a time,
 * re-checks every solution in C#, and keeps the (encrypted) progress.
 */
(() => {
  'use strict';

  // ---------------------------------------------------------------- api

  const api = {
    async get(url) {
      const res = await fetch(url, { credentials: 'same-origin', headers: { Accept: 'application/json' } });
      if (!res.ok) throw new Error(`${res.status}`);
      return res.json();
    },
    async post(url, body) {
      const res = await fetch(url, {
        method: 'POST',
        credentials: 'same-origin',
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify(body),
      });
      if (!res.ok) throw new Error(`${res.status}`);
      return res.json();
    },
    progress: () => api.get('/api/progress'),
    level: (pack, id) => api.get(`/api/packs/${encodeURIComponent(pack)}/levels/${id}`),
    solve: (pack, id, moves, elapsedMs) =>
      api.post(`/api/packs/${encodeURIComponent(pack)}/levels/${id}/solve`, { moves, elapsedMs }),

    /** Tells the server about a failed attempt, for the anonymous play statistics. Fire and forget. */
    attempt(pack, id, outcome, moves, elapsedMs) {
      fetch(`/api/packs/${encodeURIComponent(pack)}/levels/${id}/attempt`, {
        method: 'POST',
        credentials: 'same-origin',
        keepalive: true,
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ outcome, moves, elapsedMs }),
      }).catch(() => {});
    },
  };

  // ---------------------------------------------------------------- rules (mirrors Game/Rules.cs)

  const DIRS = {
    up: { dx: 0, dy: -1, back: 'down' },
    down: { dx: 0, dy: 1, back: 'up' },
    left: { dx: -1, dy: 0, back: 'right' },
    right: { dx: 1, dy: 0, back: 'left' },
  };

  const key = (x, y) => `${x},${y}`;

  function directionBetween(a, b) {
    if (a.y === b.y && a.x !== b.x) return b.x > a.x ? 'right' : 'left';
    if (a.x === b.x && a.y !== b.y) return b.y > a.y ? 'down' : 'up';
    return null;
  }

  /** The stone you'd land on moving from `from` in `dir`, or null. */
  function nextStone(from, dir) {
    if (!dir || (state.lastDir && DIRS[state.lastDir].back === dir)) return null;
    const { dx, dy } = DIRS[dir];
    for (let x = from.x + dx, y = from.y + dy; x >= 0 && y >= 0 && x < state.size && y < state.size; x += dx, y += dy) {
      if (state.remaining.has(key(x, y))) return { x, y };
    }
    return null;
  }

  function legalTargets() {
    if (!state.here) return null; // anything goes before the first pick
    return Object.keys(DIRS).map((d) => nextStone(state.here, d)).filter(Boolean);
  }

  // ---------------------------------------------------------------- state

  const state = {
    progress: null,   // { packs: [{ id, name, size, total, unlocked, completed[], tutorials }] }
    packId: null,     // which series is being played; "main" is the campaign
    levelId: 0,
    tip: null,        // tutorial text for the current level
    openedAt: 0,      // when the level was opened (performance.now), for the statistics
    size: 8,
    stones: [],       // [{x,y}] as given by the server
    remaining: new Set(),
    moves: [],        // [{x,y,dir}]
    here: null,
    lastDir: null,
    finished: false,
    busy: false,
  };

  // ---------------------------------------------------------------- dom

  const $ = (id) => document.getElementById(id);
  const el = {
    board: $('board'),
    tip: $('tip'),
    levelLabel: $('levelLabel'),
    levelDiff: $('levelDiff'),
    packTabs: $('packTabs'),
    levelNumber: $('levelNumber'),
    levelTotal: $('levelTotal'),
    stonesLeft: $('stonesLeft'),
    hint: $('hint'),
    verdict: $('verdict'),
    verdictTitle: $('verdictTitle'),
    verdictText: $('verdictText'),
    btnNext: $('btnNext'),
    btnRestart: $('btnRestart'),
    levelsSheet: $('levelsSheet'),
    levelsSummary: $('levelsSummary'),
    levelGrid: $('levelGrid'),
    rulesSheet: $('rulesSheet'),
  };

  const SVG = 'http://www.w3.org/2000/svg';
  function svg(tag, attrs = {}, parent) {
    const n = document.createElementNS(SVG, tag);
    for (const [k, v] of Object.entries(attrs)) n.setAttribute(k, v);
    if (parent) parent.appendChild(n);
    return n;
  }

  const layers = {};

  // ---------------------------------------------------------------- board drawing

  function drawBoard() {
    const n = state.size;
    const pad = 0.72;
    el.board.replaceChildren();
    el.board.setAttribute('viewBox', `${-pad} ${-pad} ${n - 1 + pad * 2} ${n - 1 + pad * 2}`);

    const defs = svg('defs', {}, el.board);
    const grad = svg('radialGradient', { id: 'stoneFill', cx: '.36', cy: '.32', r: '.75' }, defs);
    svg('stop', { offset: '0', 'stop-color': '#6b6a66' }, grad);
    svg('stop', { offset: '.42', 'stop-color': '#232220' }, grad);
    svg('stop', { offset: '1', 'stop-color': '#080807' }, grad);

    layers.grid = svg('g', {}, el.board);
    for (let i = 0; i < n; i++) {
      svg('line', { class: 'grid-line', x1: 0, y1: i, x2: n - 1, y2: i }, layers.grid);
      svg('line', { class: 'grid-line', x1: i, y1: 0, x2: i, y2: n - 1 }, layers.grid);
    }
    svg('rect', { class: 'grid-line grid-frame', x: 0, y: 0, width: n - 1, height: n - 1 }, layers.grid);

    layers.trail = svg('g', {}, el.board);
    layers.here = svg('g', {}, el.board);
    layers.stones = svg('g', {}, el.board);
    layers.fx = svg('g', {}, el.board);

    for (const s of state.stones) {
      const g = svg('g', { class: 'stone', 'data-key': key(s.x, s.y), role: 'button', 'aria-label': `Stone at column ${s.x + 1}, row ${s.y + 1}` }, layers.stones);
      svg('circle', { class: 'target-ring', cx: s.x, cy: s.y, r: 0.5 }, g);
      svg('ellipse', { class: 'shadow', cx: s.x + 0.035, cy: s.y + 0.07, rx: 0.42, ry: 0.4 }, g);
      svg('circle', { cx: s.x, cy: s.y, r: 0.43, fill: 'url(#stoneFill)' }, g);
      g.addEventListener('click', () => tapStone(s));
    }
  }

  function stoneNode(x, y) {
    return layers.stones.querySelector(`[data-key="${key(x, y)}"]`);
  }

  function refresh() {
    // stones on the board
    for (const node of layers.stones.children) {
      node.style.display = state.remaining.has(node.dataset.key) ? '' : 'none';
    }

    // legal targets
    const targets = legalTargets();
    const targetKeys = new Set((targets || []).map((t) => key(t.x, t.y)));
    for (const node of layers.stones.children) {
      const isTarget = targets === null || targetKeys.has(node.dataset.key);
      node.classList.toggle('target', isTarget);
      node.classList.toggle('blocked', !isTarget);
    }
    el.board.classList.toggle('started', !!state.here);

    // trail
    layers.trail.replaceChildren();
    if (state.moves.length > 1) {
      svg('polyline', { class: 'trail', points: state.moves.map((m) => `${m.x},${m.y}`).join(' ') }, layers.trail);
    }
    for (const m of state.moves.slice(0, -1)) svg('circle', { class: 'trail-dot', cx: m.x, cy: m.y, r: 0.07 }, layers.trail);

    // current position
    layers.here.replaceChildren();
    if (state.here) {
      svg('circle', { class: 'here-pulse', cx: state.here.x, cy: state.here.y, r: 0.34 }, layers.here);
      svg('circle', { class: 'here', cx: state.here.x, cy: state.here.y, r: 0.2 }, layers.here);
    }

    // header + controls
    const left = state.remaining.size;
    el.stonesLeft.innerHTML = left === 0 ? 'All stones picked' : `<b>${left}</b> ${left === 1 ? 'stone' : 'stones'} left`;
    el.btnRestart.disabled = state.moves.length === 0 || state.busy;
  }

  // ---------------------------------------------------------------- playing

  function tapStone(s) {
    if (state.finished || state.busy || !state.remaining.has(key(s.x, s.y))) return;

    if (!state.here) return pick(s, null);

    const dir = directionBetween(state.here, s);
    const landing = nextStone(state.here, dir);
    if (landing && landing.x === s.x && landing.y === s.y) return pick(s, dir);

    reject(s, explain(dir));
  }

  function step(dir) {
    if (state.finished || state.busy) return;
    if (!state.here) return say('Tap any stone to begin.');
    const target = nextStone(state.here, dir);
    if (target) pick(target, dir);
    else say(state.lastDir && DIRS[state.lastDir].back === dir ? 'You can’t turn back.' : 'No stone that way.');
  }

  function explain(dir) {
    if (!dir) return 'Only straight lines — no diagonals.';
    if (state.lastDir && DIRS[state.lastDir].back === dir) return 'You can’t turn back the way you came.';
    return 'You can’t jump over a stone.';
  }

  function pick(s, dir) {
    const node = stoneNode(s.x, s.y);
    if (node) {
      const ghost = node.cloneNode(true);
      ghost.classList.remove('target', 'blocked', 'shake');
      ghost.classList.add('lifted');
      layers.fx.appendChild(ghost);
      ghost.addEventListener('animationend', () => ghost.remove(), { once: true });
    }

    state.remaining.delete(key(s.x, s.y));
    state.moves.push({ x: s.x, y: s.y, dir });
    state.here = { x: s.x, y: s.y };
    state.lastDir = dir;
    say('');
    refresh();

    if (state.remaining.size === 0) return complete();
    if (legalTargets().length === 0) stuck();
  }

  function reject(s, message) {
    const node = stoneNode(s.x, s.y);
    if (node) {
      node.classList.remove('shake');
      void node.getBBox(); // restart the animation
      node.classList.add('shake');
      node.addEventListener('animationend', () => node.classList.remove('shake'), { once: true });
    }
    say(message);
  }

  /** Time since the level was opened, restarts included (for the statistics). */
  const elapsedMs = () => Math.round(performance.now() - state.openedAt);

  /** Restart chosen by the player in the middle of an attempt: counts as a failed attempt. */
  function restartByPlayer() {
    if (!state.busy && !state.finished && state.moves.length > 0)
      api.attempt(state.packId, state.levelId, 'restart', state.moves.length, elapsedMs());
    restart();
  }

  function restart() {
    if (state.busy) return;
    state.remaining = new Set(state.stones.map((s) => key(s.x, s.y)));
    state.moves = [];
    state.here = null;
    state.lastDir = null;
    state.finished = false;
    el.board.classList.remove('solved');
    hideVerdict();
    say('');
    refresh();
  }

  function stuck() {
    state.finished = true;
    api.attempt(state.packId, state.levelId, 'stuck', state.moves.length, elapsedMs());
    showVerdict({
      stuck: true,
      title: 'No way forward',
      text: `${state.remaining.size} ${state.remaining.size === 1 ? 'stone remains' : 'stones remain'}. Try the level again.`,
      action: 'restart',
    });
  }

  async function complete() {
    state.finished = true;
    state.busy = true;
    el.board.classList.add('solved');
    refresh();

    try {
      state.progress = await api.solve(state.packId, state.levelId, state.moves.map((m) => [m.x, m.y]), elapsedMs());
      const pack = currentPack();
      const last = state.levelId >= pack.total;
      const tutorialDone = state.tip && state.levelId === pack.tutorials;
      const nextSize = pack.sizes[state.levelId]; // sizes[] is 0-based, so this is the next level's board
      const boardGrows = !last && nextSize > state.size;

      let text = `${state.tip ? 'Tutorial' : 'Level'} ${state.levelId} of ${state.tip ? pack.tutorials : pack.total}.`;
      if (tutorialDone) text = 'You know the rules. From here on, the levels slowly get harder.';
      if (boardGrows) text += ` Next, the board grows to ${nextSize} × ${nextSize}.`;
      if (last) text = `You’ve cleared all ${pack.total} levels. More are on the way.`;

      showVerdict({
        title: last ? 'Every stone gathered' : tutorialDone ? 'Tutorial complete' : state.tip ? 'Got it' : 'Cleared',
        text,
        action: last ? null : 'next',
      });
    } catch {
      showVerdict({
        stuck: true,
        title: 'Not saved yet',
        text: 'Your solution couldn’t reach the server. Check your connection.',
        action: 'retry',
      });
    } finally {
      state.busy = false;
      refresh();
    }
  }

  // ---------------------------------------------------------------- verdict

  const ACTION_LABELS = { next: 'Next level', restart: 'Restart level', retry: 'Try again' };

  /** action: 'next' | 'restart' | 'retry' | null — what the main button does. */
  function showVerdict({ title, text, stuck = false, action = null }) {
    el.verdictTitle.textContent = title;
    el.verdictText.textContent = text;
    el.verdict.classList.toggle('stuck', stuck);
    el.verdict.querySelector('.hanko').textContent = stuck ? '詰' : '済';
    el.btnNext.hidden = !action;
    el.btnNext.dataset.action = action || '';
    el.btnNext.textContent = ACTION_LABELS[action] || '';
    el.verdict.hidden = false;
    el.btnNext.focus({ preventScroll: true });
  }

  function hideVerdict() {
    el.verdict.hidden = true;
  }

  // ---------------------------------------------------------------- levels

  const currentPack = () => packById(state.packId);
  const packById = (id) => state.progress.packs.find((p) => p.id === id);

  async function loadLevel(packId, id) {
    state.busy = true;
    try {
      const level = await api.level(packId, id);
      state.packId = level.pack;
      state.levelId = level.id;
      state.size = level.size;
      state.tip = level.tip || null;
      state.stones = level.stones.map(([x, y]) => ({ x, y }));
      state.openedAt = performance.now();
      state.busy = false;
      localStorage.setItem('gh.pack', level.pack);

      const pack = currentPack();
      el.levelLabel.textContent = state.tip ? 'Tutorial' : 'Level';
      el.levelNumber.textContent = String(level.id).padStart(2, '0');
      el.levelTotal.textContent = `/ ${pack.total}${state.progress.packs.length > 1 ? ` · ${pack.name}` : ''}`;
      // Difficulty from the server: Easy, Medium, Hard, Expert or Master (tutorials have none).
      const difficulty = state.tip ? null : level.label;
      el.levelDiff.textContent = difficulty || '';
      el.levelDiff.hidden = !difficulty;
      el.tip.textContent = state.tip || '';
      el.tip.hidden = !state.tip;
      document.title = `${state.tip ? 'Tutorial' : 'Level'} ${level.id} — Goishi Hiroi`;
      drawBoard();
      restart();
    } catch {
      state.busy = false;
      say('That level couldn’t be loaded.');
    }
  }

  function openLevels(packId = state.packId) {
    const packs = state.progress.packs;
    const p = packById(packId);
    const done = new Set(p.completed);
    el.levelsSummary.textContent = `${done.size} of ${p.total} cleared`;

    // Tabs appear as soon as there's more than one pack (e.g. a future daily puzzle).
    el.packTabs.hidden = packs.length < 2;
    el.packTabs.replaceChildren(...packs.map((pk) => {
      const tab = document.createElement('button');
      tab.type = 'button';
      tab.setAttribute('role', 'tab');
      tab.setAttribute('aria-selected', String(pk.id === p.id));
      tab.textContent = pk.name;
      tab.addEventListener('click', () => openLevels(pk.id));
      return tab;
    }));

    el.levelGrid.replaceChildren();
    let chapter = '';
    for (let i = 1; i <= p.total; i++) {
      // A heading whenever a new part starts: the tutorial, then each board size.
      const size = p.sizes[i - 1];
      const title = i <= p.tutorials ? 'Tutorial' : `${size} × ${size}`;
      if (title !== chapter) {
        chapter = title;
        const h = document.createElement('li');
        h.className = 'level-chapter';
        h.textContent = title;
        h.setAttribute('aria-hidden', 'true');
        el.levelGrid.appendChild(h);
      }

      const li = document.createElement('li');
      const status = done.has(i) ? 'done' : i <= p.unlocked ? 'open' : 'locked';
      const isCurrent = p.id === state.packId && i === state.levelId;
      li.className = `level-cell ${status}${isCurrent ? ' current' : ''}${i <= p.tutorials ? ' tutorial' : ''}`;
      const b = document.createElement('button');
      b.type = 'button';
      b.textContent = i;
      b.disabled = status === 'locked';
      const label = p.labels[i - 1];
      b.setAttribute('aria-label', `${i <= p.tutorials ? 'Tutorial' : 'Level'} ${i}${label && i > p.tutorials ? `, ${label}` : ''}${status === 'done' ? ', cleared' : status === 'locked' ? ', locked' : ''}`);
      b.addEventListener('click', () => {
        el.levelsSheet.close();
        loadLevel(p.id, i);
      });
      li.appendChild(b);
      if (label && i > p.tutorials) {
        const diff = document.createElement('span');
        diff.className = 'cell-diff';
        diff.textContent = label;
        diff.setAttribute('aria-hidden', 'true');
        li.appendChild(diff);
      }
      el.levelGrid.appendChild(li);
    }
    if (!el.levelsSheet.open) el.levelsSheet.showModal();
    el.levelGrid.querySelector('.current button, .open button')?.focus();
  }

  // ---------------------------------------------------------------- hints

  let hintTimer = 0;
  function say(text) {
    clearTimeout(hintTimer);
    el.hint.textContent = text;
    if (text) hintTimer = setTimeout(() => (el.hint.textContent = ''), 3200);
  }

  // ---------------------------------------------------------------- wiring

  el.btnRestart.addEventListener('click', restartByPlayer);
  $('btnLevels').addEventListener('click', () => openLevels());
  $('btnVerdictLevels').addEventListener('click', () => openLevels());
  $('btnRules').addEventListener('click', () => el.rulesSheet.showModal());
  el.btnNext.addEventListener('click', () => {
    const action = el.btnNext.dataset.action;
    if (action === 'next') loadLevel(state.packId, state.levelId + 1);
    else if (action === 'restart') restart();
    else if (action === 'retry') complete();
  });

  for (const dialog of [el.levelsSheet, el.rulesSheet]) {
    dialog.addEventListener('click', (e) => {
      if (e.target === dialog || e.target.closest('[data-close]')) dialog.close();
    });
  }

  const KEY_DIRS = { ArrowUp: 'up', ArrowDown: 'down', ArrowLeft: 'left', ArrowRight: 'right', w: 'up', s: 'down', a: 'left', d: 'right' };

  document.addEventListener('keydown', (e) => {
    if (document.querySelector('dialog[open]') || e.altKey || e.metaKey) return;
    if (e.ctrlKey) return;
    const k = e.key.length === 1 ? e.key.toLowerCase() : e.key;

    if (KEY_DIRS[k]) { e.preventDefault(); step(KEY_DIRS[k]); }
    else if (k === 'r') restartByPlayer();
    else if (k === 'l') openLevels();
    else if (k === '?' || k === 'h') el.rulesSheet.showModal();
    else if (k === 'Enter' && !el.verdict.hidden && !el.btnNext.hidden && document.activeElement !== el.btnNext) el.btnNext.click();
  });

  // ---------------------------------------------------------------- start

  (async function boot() {
    try {
      state.progress = await api.progress();
    } catch {
      say('Couldn’t reach the server. Refresh to try again.');
      return;
    }
    // Continue in the pack played last (normally the campaign), at the furthest unlocked level.
    // New players start at tutorial 1, which explains the rules on the board itself.
    const pack = packById(localStorage.getItem('gh.pack')) || state.progress.packs[0];
    await loadLevel(pack.id, pack.unlocked);
  })();
})();
