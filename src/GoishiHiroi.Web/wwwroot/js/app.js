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
    daily: () => api.get('/api/daily'),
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
    daily: null,      // { today, streak, days: [{ id, date, size, label, solved }] } newest first; null if unavailable
    packId: null,     // which series is being played; "main" is the campaign, "daily" the daily puzzle
    campaignPackId: null, // the last campaign pack played, to return to from a daily puzzle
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
    btnDaily: $('btnDaily'),
    btnVerdictLevels: $('btnVerdictLevels'),
    btnPlayToday: $('btnPlayToday'),
    boardKanji: $('boardKanji'),
    levelsTitle: $('levelsTitle'),
    levelsSheet: $('levelsSheet'),
    levelsSummary: $('levelsSummary'),
    levelGrid: $('levelGrid'),
    rulesSheet: $('rulesSheet'),
    soundChoice: $('soundChoice'),
    themeChoice: $('themeChoice'),
    installLine: $('installLine'),
    btnInstall: $('btnInstall'),
    btnInstallSettings: $('btnInstallSettings'),
    installSteps: $('installSteps'),
    devBadge: $('devBadge'),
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

  // ---------------------------------------------------------------- sound & vibration

  /**
   * Stone sounds, made on the fly with Web Audio (no sound files): a short filtered click with a
   * small wooden knock, like a go stone on a kaya board. Plus a tiny vibration on phones that
   * support it. One setting turns both off ("gh.sound" = "off").
   */
  const sound = (() => {
    let ctx = null;
    const enabled = () => localStorage.getItem('gh.sound') !== 'off';

    function audio() {
      const AC = window.AudioContext || window.webkitAudioContext;
      if (!AC) return null;
      if (!ctx) ctx = new AC();
      if (ctx.state === 'suspended') ctx.resume();
      return ctx;
    }

    /** pitch ~1 = a normal stone; volume 0..1 */
    function click(pitch = 1, volume = 0.5, at = 0) {
      const a = audio();
      if (!a) return;
      const t = a.currentTime + at;

      // the "tick": 30 ms of noise, fading fast, through a band-pass
      const len = Math.floor(a.sampleRate * 0.03);
      const buffer = a.createBuffer(1, len, a.sampleRate);
      const data = buffer.getChannelData(0);
      for (let i = 0; i < len; i++) data[i] = (Math.random() * 2 - 1) * Math.pow(1 - i / len, 6);
      const noise = a.createBufferSource();
      noise.buffer = buffer;
      const band = a.createBiquadFilter();
      band.type = 'bandpass';
      band.frequency.value = 2600 * pitch;
      band.Q.value = 1.4;
      const noiseGain = a.createGain();
      noiseGain.gain.value = volume;
      noise.connect(band).connect(noiseGain).connect(a.destination);
      noise.start(t);

      // the "knock": a quick falling tone, the wood under the stone
      const knock = a.createOscillator();
      knock.frequency.setValueAtTime(1100 * pitch, t);
      knock.frequency.exponentialRampToValueAtTime(380 * pitch, t + 0.05);
      const knockGain = a.createGain();
      knockGain.gain.setValueAtTime(volume * 0.3, t);
      knockGain.gain.exponentialRampToValueAtTime(0.0001, t + 0.07);
      knock.connect(knockGain).connect(a.destination);
      knock.start(t);
      knock.stop(t + 0.08);
    }

    /** A soft, low tone: for "not allowed" and "stuck". */
    function thud(freq = 150, volume = 0.25, length = 0.12) {
      const a = audio();
      if (!a) return;
      const t = a.currentTime;
      const o = a.createOscillator();
      o.type = 'sine';
      o.frequency.setValueAtTime(freq, t);
      o.frequency.exponentialRampToValueAtTime(freq * 0.6, t + length);
      const g = a.createGain();
      g.gain.setValueAtTime(volume, t);
      g.gain.exponentialRampToValueAtTime(0.0001, t + length);
      o.connect(g).connect(a.destination);
      o.start(t);
      o.stop(t + length + 0.02);
    }

    /** A soft bell: a sine tone with a quiet overtone, fading out slowly. */
    function bell(freq, volume, length, at = 0) {
      const a = audio();
      if (!a) return;
      const t = a.currentTime + at;
      for (const [mult, part] of [[1, 1], [2.76, 0.25]]) {
        const o = a.createOscillator();
        o.frequency.value = freq * mult;
        const g = a.createGain();
        g.gain.setValueAtTime(0.0001, t);
        g.gain.exponentialRampToValueAtTime(volume * part, t + 0.01);
        g.gain.exponentialRampToValueAtTime(0.0001, t + length / mult);
        o.connect(g).connect(a.destination);
        o.start(t);
        o.stop(t + length + 0.05);
      }
    }

    const vibrate = (pattern) => { if (navigator.vibrate) navigator.vibrate(pattern); };

    return {
      enabled,
      set(on) { localStorage.setItem('gh.sound', on ? 'on' : 'off'); },
      pick() { if (!enabled()) return; click(0.95 + Math.random() * 0.1); vibrate(8); },
      reject() { if (!enabled()) return; thud(170, 0.22, 0.09); vibrate([14]); },
      stuck() { if (!enabled()) return; thud(120, 0.3, 0.35); vibrate([20, 60, 20]); },
      /** During the replay: quieter clicks that rise a little in pitch. */
      replay(i, n) { if (enabled()) click(0.9 + (0.35 * i) / Math.max(1, n), 0.28); },
      /** The last stone of the replay: a bright click with a soft bell under it. */
      finale() {
        if (!enabled()) return;
        click(1.5, 0.4);
        bell(1318.5, 0.12, 0.9);         // E6
        bell(1975.5, 0.06, 0.7, 0.06);   // B6, a moment later
      },
      /** No sound of its own (the replay is the celebration): a happy buzz on phones. */
      solved() { if (enabled()) vibrate([10, 40, 10, 40, 24]); },
    };
  })();

  // ---------------------------------------------------------------- settings

  const THEME_COLOURS = { light: '#f1ebdf', dark: '#1a1815' };

  function applyTheme(theme) {
    if (theme === 'light' || theme === 'dark') document.documentElement.dataset.theme = theme;
    else delete document.documentElement.dataset.theme; // auto: follow the device
    // The browser's own bar (theme-color) follows along when a theme is picked by hand.
    for (const meta of document.querySelectorAll('meta[name="theme-color"]')) {
      if (theme === 'light' || theme === 'dark') meta.content = THEME_COLOURS[theme];
      else meta.content = meta.media.includes('dark') ? THEME_COLOURS.dark : THEME_COLOURS.light;
    }
  }

  function renderSettings() {
    const theme = localStorage.getItem('gh.theme') || 'auto';
    for (const b of el.themeChoice.querySelectorAll('button')) b.setAttribute('aria-pressed', String(b.dataset.value === theme));
    const soundOn = sound.enabled() ? 'on' : 'off';
    for (const b of el.soundChoice.querySelectorAll('button')) b.setAttribute('aria-pressed', String(b.dataset.value === soundOn));
  }

  el.themeChoice.addEventListener('click', (e) => {
    const value = e.target.closest('button')?.dataset.value;
    if (!value) return;
    if (value === 'auto') localStorage.removeItem('gh.theme');
    else localStorage.setItem('gh.theme', value);
    applyTheme(value);
    renderSettings();
  });

  el.soundChoice.addEventListener('click', (e) => {
    const value = e.target.closest('button')?.dataset.value;
    if (!value) return;
    sound.set(value === 'on');
    renderSettings();
    sound.pick(); // a sample, so the player hears what they switched on
  });

  // ---------------------------------------------------------------- installing as an app

  // Chrome, Edge and Samsung Internet offer installing through a prompt we can trigger from a
  // button. iPhone and iPad have no such prompt: there the button shows the two steps in Safari.
  let installPrompt = null;
  const isInstalled = () => matchMedia('(display-mode: standalone)').matches || navigator.standalone === true;
  const isApple = () => /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);

  function renderInstall() {
    const can = !isInstalled() && (installPrompt !== null || isApple());
    el.installLine.hidden = !can;
    el.btnInstallSettings.hidden = !can;
  }

  async function install() {
    if (installPrompt) {
      installPrompt.prompt();
      await installPrompt.userChoice.catch(() => null);
      installPrompt = null;
      renderInstall();
      return;
    }
    // iPhone / iPad: show how, in the settings sheet.
    el.installSteps.hidden = false;
    if (!el.rulesSheet.open) el.rulesSheet.showModal();
    el.installSteps.scrollIntoView({ block: 'nearest' });
  }

  window.addEventListener('beforeinstallprompt', (e) => {
    e.preventDefault(); // we show our own, quieter button instead of the browser's banner
    installPrompt = e;
    renderInstall();
  });
  window.addEventListener('appinstalled', () => { installPrompt = null; renderInstall(); });
  el.btnInstall.addEventListener('click', install);

  // ---------------------------------------------------------------- feedback

  // Opens the player's mail app, with the puzzle they're on filled in, so a bug report says where.
  const FEEDBACK_ADDRESS = 'hello@goishihiroi.com';
  $('feedbackLink').addEventListener('click', (e) => {
    const where = document.title.split(' — ')[0]; // "Level 12", "Daily puzzle, 23 Dec"
    const body = `\n\n\n—\nPlaying: ${where}`;
    e.currentTarget.href = `mailto:${FEEDBACK_ADDRESS}?subject=${encodeURIComponent('Goishi Hiroi feedback')}&body=${encodeURIComponent(body)}`;
  });
  el.btnInstallSettings.addEventListener('click', install);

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
    else {
      sound.reject();
      say(state.lastDir && DIRS[state.lastDir].back === dir ? 'You can’t turn back.' : 'No stone that way.');
    }
  }

  function explain(dir) {
    if (!dir) return 'Only straight lines — no diagonals.';
    if (state.lastDir && DIRS[state.lastDir].back === dir) return 'You can’t turn back the way you came.';
    return 'You can’t jump over a stone.';
  }

  /** The little "lifted off the board" animation of a picked-up stone. */
  function liftGhost(s) {
    const node = stoneNode(s.x, s.y);
    if (!node) return;
    const ghost = node.cloneNode(true);
    ghost.classList.remove('target', 'blocked', 'shake');
    ghost.classList.add('lifted');
    layers.fx.appendChild(ghost);
    ghost.addEventListener('animationend', () => ghost.remove(), { once: true });
  }

  function pick(s, dir) {
    liftGhost(s);
    sound.pick();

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
    sound.reject();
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
    el.board.classList.remove('solved', 'replaying');
    hideVerdict();
    say('');
    refresh();
  }

  function stuck() {
    state.finished = true;
    sound.stuck();
    api.attempt(state.packId, state.levelId, 'stuck', state.moves.length, elapsedMs());
    showVerdict({
      stuck: true,
      title: 'No way forward',
      text: `${state.remaining.size} ${state.remaining.size === 1 ? 'stone remains' : 'stones remain'}. Try the level again.`,
      action: 'restart',
    });
  }

  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  let skipReplay = false;

  /**
   * After a solve: the path runs backwards, last stone first, each stone dropping back onto the
   * board with a click that rises in pitch. About a second; a tap on the board skips it. Left out
   * for players who prefer reduced motion. The board stays as it ends (full, no path) until the
   * next level; state.moves keeps the solved path, for "Try again" if saving failed.
   */
  async function replay() {
    if (matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    const moves = state.moves.slice();
    const step = Math.max(40, Math.min(110, 1100 / moves.length));
    skipReplay = false;

    await sleep(380); // let the last stone lift off first
    el.board.classList.add('replaying');

    for (let i = moves.length - 1; i >= 0; i--) {
      const m = moves[i];
      state.remaining.add(key(m.x, m.y));
      state.moves = moves.slice(0, i);
      state.here = i > 0 ? { x: moves[i - 1].x, y: moves[i - 1].y } : null;
      refresh();
      if (!skipReplay) {
        const node = stoneNode(m.x, m.y);
        if (node) {
          node.classList.add('returning');
          node.addEventListener('animationend', () => node.classList.remove('returning'), { once: true });
        }
        if (i > 0) {
          sound.replay(moves.length - 1 - i, moves.length);
          await sleep(step);
        } else {
          // the first stone of the path, last one back: a bell and a ripple over the board
          sound.finale();
          svg('circle', { class: 'ripple', cx: m.x, cy: m.y, r: 0.45 }, layers.fx)
            .addEventListener('animationend', (e) => e.target.remove(), { once: true });
          await sleep(140);
        }
      }
    }

    state.moves = moves; // the drawn board stays full; this is only for "Try again"
    el.stonesLeft.textContent = 'All stones picked';
    await sleep(skipReplay ? 0 : 260);
  }

  async function complete(withReplay = true) {
    state.finished = true;
    state.busy = true;
    el.board.classList.add('solved');
    refresh();

    try {
      // Check the solution with the server while the replay plays.
      const solving = api.solve(state.packId, state.levelId, state.moves.map((m) => [m.x, m.y]), elapsedMs());
      solving.catch(() => {}); // handled below, after the replay
      if (withReplay) await replay();
      const result = await solving;
      sound.solved(); // together with the result card
      if (isDaily()) {
        state.daily = result;
        showVerdict(dailyVerdict());
        return;
      }
      state.progress = result;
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

  /** action: 'next' | 'restart' | 'retry' | 'daily-today' | 'campaign' | null — what the main button does. */
  function showVerdict({ title, text, stuck = false, action = null, label = null, stamp = null }) {
    el.verdictTitle.textContent = title;
    el.verdictText.textContent = text;
    el.verdict.classList.toggle('stuck', stuck);
    el.verdict.querySelector('.hanko').textContent = stuck ? '詰' : stamp || '済';
    el.btnNext.hidden = !action;
    el.btnNext.dataset.action = action || '';
    el.btnNext.textContent = label || ACTION_LABELS[action] || '';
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
      if (!isDaily(level.pack)) state.campaignPackId = level.pack;

      if (isDaily(level.pack)) {
        // "Today 23  Wed · Dec", or "Daily 21  Mon · Dec" for an earlier day.
        const iso = isoFromId(level.id);
        el.levelLabel.textContent = iso === state.daily?.today ? 'Today' : 'Daily';
        el.levelNumber.textContent = fmt(iso, { day: '2-digit' });
        el.levelTotal.textContent = `${fmt(iso, { weekday: 'short' })} · ${fmt(iso, { month: 'short' })}`;
      } else {
        const pack = currentPack();
        el.levelLabel.textContent = state.tip ? 'Tutorial' : 'Level';
        el.levelNumber.textContent = String(level.id).padStart(2, '0');
        el.levelTotal.textContent = `/ ${pack.total}${state.progress.packs.length > 1 ? ` · ${pack.name}` : ''}`;
      }
      el.btnVerdictLevels.textContent = isDaily(level.pack) ? 'Calendar' : 'All levels';
      // Difficulty from the server: Easy, Medium, Hard, Expert or Master (tutorials have none).
      const difficulty = state.tip ? null : level.label;
      el.levelDiff.textContent = difficulty || '';
      el.levelDiff.hidden = !difficulty;
      // A special day (Christmas, Pi Day, Tanabata…) gets its note above the board and its kanji on the wood.
      const special = isDaily(level.pack) ? dayById(level.id)?.special : null;
      const note = state.tip || special?.note || '';
      el.tip.textContent = note;
      el.tip.hidden = !note;
      el.boardKanji.textContent = special?.kanji || '';
      el.boardKanji.hidden = !special;
      document.title = isDaily(level.pack)
        ? `Daily puzzle, ${fmt(isoFromId(level.id), { day: 'numeric', month: 'short' })} — Goishi Hiroi`
        : `${state.tip ? 'Tutorial' : 'Level'} ${level.id} — Goishi Hiroi`;
      drawBoard();
      restart();
    } catch {
      state.busy = false;
      say('That level couldn’t be loaded.');
    }
  }

  /** The levels sheet: always the campaign (never the daily calendar, that's the Daily button). */
  function openLevels(packId = campaignPack().id) {
    const p = packById(packId) || state.progress.packs[0];
    el.btnPlayToday.hidden = true;
    const done = new Set(p.completed);
    el.levelsTitle.textContent = 'Levels';
    el.levelsSummary.textContent = `${done.size} of ${p.total} cleared`;
    renderTabs(p.id);

    el.levelGrid.className = 'level-grid';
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

  /** The campaign pack to return to: the one being played, or the last one played. */
  const campaignPack = () => packById(state.campaignPackId) || state.progress.packs[0];

  /** Back from a daily puzzle to where the player is in the campaign: the furthest open level. */
  function continueCampaign() {
    const p = campaignPack();
    loadLevel(p.id, p.next);
  }

  /** Tabs at the top of the levels sheet, only when there's more than one level pack (later: bought packs). */
  function renderTabs(activeId) {
    const tabs = state.progress.packs.map((pk) => ({ id: pk.id, name: pk.name }));
    el.packTabs.hidden = tabs.length < 2;
    el.packTabs.replaceChildren(...tabs.map((t) => {
      const tab = document.createElement('button');
      tab.type = 'button';
      tab.setAttribute('role', 'tab');
      tab.setAttribute('aria-selected', String(t.id === activeId));
      tab.textContent = t.name;
      tab.addEventListener('click', () => openLevels(t.id));
      return tab;
    }));
  }

  // ---------------------------------------------------------------- daily puzzle

  const isDaily = (packId = state.packId) => packId === 'daily';
  const hasDaily = () => !!state.daily && state.daily.days.length > 0;
  const todayPuzzle = () => state.daily?.days.find((d) => d.date === state.daily.today) || null;
  const dayById = (id) => state.daily?.days.find((d) => d.id === id) || null;

  /** 20261223 → "2026-12-23" */
  const isoFromId = (id) => { const s = String(id); return `${s.slice(0, 4)}-${s.slice(4, 6)}-${s.slice(6, 8)}`; };
  /** Dates are calendar days, not moments: format them in UTC so the browser's time zone can't shift them. */
  const fmt = (iso, options) => new Date(`${iso}T00:00:00Z`).toLocaleDateString('en-GB', { timeZone: 'UTC', ...options });
  const addDays = (iso, n) => { const d = new Date(`${iso}T00:00:00Z`); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); };

  async function refreshDaily() {
    try { state.daily = await api.daily(); } catch { /* keep what we have */ }
    el.btnDaily.hidden = !state.daily;
  }

  /** The Daily button: always the calendar, with "Play today's puzzle" on top while it's open. */
  async function showDaily() {
    await refreshDaily(); // a new day may have started since the page was opened
    if (!hasDaily()) return say('Today’s puzzle is being made. Try again in a minute.');
    openDaily();
  }

  function dailyVerdict() {
    const iso = isoFromId(state.levelId);
    const isToday = iso === state.daily.today;
    const today = todayPuzzle();
    let text = isToday
      ? 'Today’s puzzle is done. A new one arrives at midnight.'
      : `The puzzle of ${fmt(iso, { weekday: 'long', day: 'numeric', month: 'long' })}.`;
    if (state.daily.streak > 1) text += ` ${state.daily.streak} days in a row.`;
    // Next: today's puzzle if that's still open, otherwise back to the campaign.
    // Other days are one tap away under "Calendar".
    const todayOpen = today && !today.solved;
    const p = campaignPack();
    const special = dayById(state.levelId)?.special;
    return {
      title: special?.greeting || 'Cleared',
      stamp: special?.kanji,
      text,
      action: todayOpen ? 'daily-today' : 'campaign',
      label: todayOpen ? 'Today’s puzzle' : `Back to ${p.next <= p.tutorials ? 'tutorial' : 'level'} ${p.next}`,
    };
  }

  /** The calendar of daily puzzles: newest month first, weeks from Monday to Sunday. */
  function openDaily() {
    if (!hasDaily()) return openLevels(state.progress.packs[0].id);
    const d = state.daily;
    const solved = d.days.filter((x) => x.solved).length;
    el.levelsTitle.textContent = 'Daily puzzle';
    el.levelsSummary.textContent = `${solved} of ${d.days.length} solved${d.streak > 1 ? ` · ${d.streak} days in a row` : ''}`;
    el.packTabs.hidden = true;
    const today = todayPuzzle();
    el.btnPlayToday.hidden = !today || today.solved || (isDaily() && state.levelId === today.id);
    el.btnPlayToday.textContent = today?.special ? `Play today’s puzzle · ${today.special.name}` : 'Play today’s puzzle';

    el.levelGrid.className = 'level-grid daily';
    el.levelGrid.replaceChildren();
    const byDate = new Map(d.days.map((x) => [x.date, x]));
    const months = [...new Set(d.days.map((x) => x.date.slice(0, 7)))]; // newest first

    for (const month of months) {
      const h = document.createElement('li');
      h.className = 'level-chapter';
      h.textContent = fmt(`${month}-01`, { month: 'long', year: 'numeric' });
      h.setAttribute('aria-hidden', 'true');
      el.levelGrid.appendChild(h);
      for (const letter of ['M', 'T', 'W', 'T', 'F', 'S', 'S']) {
        const w = document.createElement('li');
        w.className = 'weekday';
        w.textContent = letter;
        w.setAttribute('aria-hidden', 'true');
        el.levelGrid.appendChild(w);
      }

      // From the first to the last puzzle of the month, with blanks so each day sits under its weekday.
      const inMonth = d.days.filter((x) => x.date.startsWith(month));
      const first = inMonth[inMonth.length - 1].date;
      const last = inMonth[0].date;
      const mondayOffset = (new Date(`${first}T00:00:00Z`).getUTCDay() + 6) % 7;
      for (let i = 0; i < mondayOffset; i++) el.levelGrid.appendChild(document.createElement('li'));

      for (let iso = first; iso <= last; iso = addDays(iso, 1)) {
        const day = byDate.get(iso);
        const li = document.createElement('li');
        if (day) {
          const isCurrent = isDaily() && state.levelId === day.id;
          li.className = `level-cell ${day.solved ? 'done' : 'open'}${iso === d.today ? ' today' : ''}${isCurrent ? ' current' : ''}`;
          const b = document.createElement('button');
          b.type = 'button';
          b.textContent = Number(iso.slice(8));
          b.setAttribute('aria-label', `${iso === d.today ? 'Today, ' : ''}${fmt(iso, { weekday: 'long', day: 'numeric', month: 'long' })}${day.special ? `, ${day.special.name}` : ''}, ${day.size} by ${day.size}${day.label ? `, ${day.label}` : ''}${day.solved ? ', solved' : ''}`);
          if (day.special) b.title = day.special.name;
          b.addEventListener('click', () => {
            el.levelsSheet.close();
            loadLevel('daily', day.id);
          });
          li.appendChild(b);
          if (day.special) {
            const mark = document.createElement('span');
            mark.className = 'cell-mark';
            mark.textContent = day.special.kanji;
            mark.setAttribute('aria-hidden', 'true');
            li.appendChild(mark);
          }
          if (day.label) {
            const diff = document.createElement('span');
            diff.className = 'cell-diff';
            diff.textContent = iso === d.today ? 'Today' : day.label;
            diff.setAttribute('aria-hidden', 'true');
            li.appendChild(diff);
          }
        }
        el.levelGrid.appendChild(li);
      }
    }

    if (!el.levelsSheet.open) el.levelsSheet.showModal();
    (el.btnPlayToday.hidden ? el.levelGrid.querySelector('.current button, .today button, .open button') : el.btnPlayToday)?.focus();
  }

  // ---------------------------------------------------------------- hints

  let hintTimer = 0;
  function say(text) {
    clearTimeout(hintTimer);
    el.hint.textContent = text;
    if (text) hintTimer = setTimeout(() => (el.hint.textContent = ''), 3200);
  }

  // ---------------------------------------------------------------- wiring

  el.board.addEventListener('click', () => { if (el.board.classList.contains('replaying')) skipReplay = true; });
  el.btnRestart.addEventListener('click', restartByPlayer);
  $('btnLevels').addEventListener('click', () => openLevels());
  el.btnDaily.addEventListener('click', showDaily);
  el.btnVerdictLevels.addEventListener('click', () => (isDaily() ? openDaily() : openLevels()));
  el.btnPlayToday.addEventListener('click', () => {
    el.levelsSheet.close();
    loadLevel('daily', todayPuzzle().id);
  });
  $('btnRules').addEventListener('click', () => el.rulesSheet.showModal());
  el.btnNext.addEventListener('click', () => {
    const action = el.btnNext.dataset.action;
    if (action === 'next') loadLevel(state.packId, state.levelId + 1);
    else if (action === 'restart') restart();
    else if (action === 'retry') complete(false);
    else if (action === 'daily-today') loadLevel('daily', todayPuzzle().id);
    else if (action === 'campaign') continueCampaign();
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
    else if (k === 't' && state.daily) showDaily();
    else if (k === '?' || k === 'h') el.rulesSheet.showModal();
    else if (k === 'Enter' && !el.verdict.hidden && !el.btnNext.hidden && document.activeElement !== el.btnNext) el.btnNext.click();
  });

  // ---------------------------------------------------------------- start

  (async function boot() {
    applyTheme(localStorage.getItem('gh.theme') || 'auto');
    renderSettings();
    renderInstall();
    // The service worker makes the game installable and lets opened levels load offline.
    if ('serviceWorker' in navigator) navigator.serviceWorker.register('/sw.js').catch(() => {});

    try {
      // The daily puzzle is optional: if it can't be loaded, the campaign still works.
      [state.progress, state.daily] = await Promise.all([api.progress(), api.daily().catch(() => null)]);
      el.devBadge.hidden = !state.progress.dev; // dev mode, turned on from /stats
    } catch {
      say('Couldn’t reach the server. Refresh to try again.');
      return;
    }
    el.btnDaily.hidden = !state.daily; // also while the very first puzzle is still being made

    // Continue where the player left off: today's daily puzzle if that's what they played last
    // and it's still open, otherwise the campaign at the furthest unlocked level.
    // New players start at tutorial 1, which explains the rules on the board itself.
    const today = todayPuzzle();
    if (isDaily(localStorage.getItem('gh.pack')) && today && !today.solved) return loadLevel('daily', today.id);
    const pack = packById(localStorage.getItem('gh.pack')) || state.progress.packs[0];
    await loadLevel(pack.id, pack.next);
  })();
})();
