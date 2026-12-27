/*
 * Goishi Hiroi: the browser client.
 *
 * The browser only draws the board and gives instant feedback.
 * The server is the authority: it hands out one unlocked level at a time,
 * re-checks every solution in C#, and keeps the (encrypted) progress.
 */
(() => {
  'use strict';

  // Texts in the player's language (js/i18n.js).
  const { i18n } = window;
  const { t } = i18n;
  /** Two sentences after each other. */
  const sentences = (...parts) => parts.filter(Boolean).join(' ');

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
    hint: (pack, id) => api.post(`/api/packs/${encodeURIComponent(pack)}/levels/${id}/hint`, {}),
    transfer: () => api.post('/api/transfer', {}),
    redeem: (code) => api.post('/api/transfer/redeem', { code }),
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
    level: null,      // the level as the server sent it
    solveMs: 0,       // time of the last solve, for sharing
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
    tries: 0,         // restarts and dead ends on this level since it was opened
    hint: null,       // {x,y}: the starting stone from a hint, once asked for
    offered: false,   // the "Stuck? A hint…" line was shown on this level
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
    btnHint: $('btnHint'),
    btnVerdictLevels: $('btnVerdictLevels'),
    boardKanji: $('boardKanji'),
    levelsTitle: $('levelsTitle'),
    levelsSheet: $('levelsSheet'),
    levelsSummary: $('levelsSummary'),
    levelGrid: $('levelGrid'),
    rulesSheet: $('rulesSheet'),
    soundChoice: $('soundChoice'),
    themeChoice: $('themeChoice'),
    btnInstall: $('btnInstall'),
    btnInstallSettings: $('btnInstallSettings'),
    installSteps: $('installSteps'),
    devBadge: $('devBadge'),
    btnShare: $('btnShare'),
    langChoice: $('langChoice'),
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
      const g = svg('g', { class: 'stone', 'data-key': key(s.x, s.y), role: 'button', 'aria-label': t('aria.stone', { x: s.x + 1, y: s.y + 1 }) }, layers.stones);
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

    // current position, or before the first move the stone from a hint
    layers.here.replaceChildren();
    if (!state.here && state.hint && !state.finished) {
      svg('circle', { class: 'hint-glow', cx: state.hint.x, cy: state.hint.y, r: 0.5 }, layers.here);
      svg('circle', { class: 'hint-ring', cx: state.hint.x, cy: state.hint.y, r: 0.56 }, layers.here);
    }
    if (state.here) {
      svg('circle', { class: 'here-pulse', cx: state.here.x, cy: state.here.y, r: 0.34 }, layers.here);
      svg('circle', { class: 'here', cx: state.here.x, cy: state.here.y, r: 0.2 }, layers.here);
    }

    // header + controls
    const left = state.remaining.size;
    el.stonesLeft.innerHTML = left === 0 ? t('stones.done') : t('stones.left', { n: left });
    el.btnRestart.disabled = state.moves.length === 0 || state.busy;
    renderHintButton();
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
    for (const b of el.langChoice.querySelectorAll('button')) b.setAttribute('aria-pressed', String(b.dataset.value === i18n.choice));
  }

  el.langChoice.addEventListener('click', (e) => {
    const value = e.target.closest('button')?.dataset.value;
    if (!value) return;
    i18n.setChoice(value); // the page's fixed texts
    renderSettings();
    if (state.level) renderHeader(); // and the ones the game wrote
    if (state.progress) renderHome();
    titleSheet();
    for (const node of layers.stones?.children || []) {
      const [x, y] = node.dataset.key.split(',').map(Number);
      node.setAttribute('aria-label', t('aria.stone', { x: x + 1, y: y + 1 }));
    }
    if (layers.stones) refresh(); // no board yet while only the home screen has been shown
    if (!el.verdict.hidden) hideVerdict(); // its text was written in the old language
  });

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
    el.btnInstall.hidden = !can;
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
    const where = document.title.split(' · ')[0]; // "Level 12", "Daily puzzle, 23 Dec"
    const body = `\n\n\n${t('mail.playing')}: ${where}`;
    e.currentTarget.href = `mailto:${FEEDBACK_ADDRESS}?subject=${encodeURIComponent('Goishi Hiroi feedback')}&body=${encodeURIComponent(body)}`;
  });
  el.btnInstallSettings.addEventListener('click', install);

  // ---------------------------------------------------------------- moving progress

  // To another device with a short code (see Progress/ProgressTransfer.cs). The old device
  // shows a code; the new one enters it and gets both devices' progress together.
  const transferEl = {
    send: $('transferSend'),
    receive: $('transferReceive'),
    code: $('transferCode'),
    input: $('transferInput'),
    result: $('transferResult'),
    link: $('btnTransferLink'),
  };
  let transferLink = '';

  /** "K7M4QX" → "K7M-4QX", easier to read out and type. */
  const showCode = (code) => `${code.slice(0, 3)}-${code.slice(3)}`;

  async function sendProgress() {
    transferEl.receive.hidden = true;
    transferEl.send.hidden = false;
    transferEl.code.textContent = '…';
    try {
      const { code } = await api.transfer();
      transferEl.code.textContent = showCode(code);
      transferLink = `${location.origin}/#code=${code}`;
      transferEl.link.textContent = t('transfer.link');
    } catch {
      transferEl.code.textContent = '';
      transferEl.send.hidden = true;
      say(t('offline'));
    }
  }

  /** The link: the phone's share menu (WhatsApp, mail…), otherwise copied. */
  async function sendLink() {
    if (!transferLink) return;
    if (navigator.share && matchMedia('(pointer: coarse)').matches) {
      try { await navigator.share({ text: t('transfer.linkText'), url: transferLink }); return; } catch (e) { if (e?.name === 'AbortError') return; }
    }
    try {
      await navigator.clipboard.writeText(transferLink);
      transferEl.link.textContent = t('transfer.linkCopied');
    } catch { /* no clipboard */ }
  }

  function openReceive(code = '') {
    transferEl.send.hidden = true;
    transferEl.receive.hidden = false;
    transferEl.result.textContent = '';
    transferEl.input.value = code ? showCode(code) : '';
    if (!el.rulesSheet.open) el.rulesSheet.showModal();
    transferEl.receive.scrollIntoView({ block: 'nearest' });
    // From a link the code is filled in, but loading waits for a tap: nothing merges by accident.
    (code ? transferEl.receive.querySelector('button[type=submit]') : transferEl.input).focus();
  }

  async function receiveProgress(e) {
    e.preventDefault();
    const code = transferEl.input.value;
    if (!code.trim()) return transferEl.input.focus();
    transferEl.result.textContent = t('transfer.loading');
    try {
      const r = await api.redeem(code);
      state.progress = r.progress;
      transferEl.result.textContent = t('transfer.done', { levels: r.levels, daily: r.daily });
      transferEl.input.value = '';
      await refreshDaily();
      if (!isDaily()) continueCampaign(); // pick up where the other device was
    } catch (err) {
      transferEl.result.textContent = err.message === '404' ? t('transfer.bad') : err.message === '429' ? t('transfer.tooMany') : t('offline');
    }
  }

  /** Opened from a "move progress" link (…/#code=K7M4QX): offer to load it. */
  /**
   * Opened at /daily/2026-12-24 (or /daily for today): straight to that puzzle, with home behind
   * it so Back goes there. A day that isn't out yet, or doesn't exist, stays on home and says so.
   */
  async function openLinkedDay(iso, asToday) {
    const day = state.daily?.days.find((d) => d.date === iso);
    if (!day) return say(t(!state.daily?.days.length ? 'daily.making' : iso > state.daily.today ? 'daily.notYet' : 'daily.unknown'));
    if (asToday) history.replaceState(history.state, '', '/daily'); // keeps the /daily address for today's puzzle
    await loadLevel('daily', day.id);
  }

  function openLinkedCode() {
    const linked = location.hash.match(/^#code=([A-Za-z0-9]{6})$/)?.[1];
    if (!linked) return;
    history.replaceState(null, '', location.pathname + location.search);
    openReceive(linked.toUpperCase());
  }

  $('btnTransferSend').addEventListener('click', sendProgress);
  $('btnTransferReceive').addEventListener('click', () => openReceive());
  transferEl.link.addEventListener('click', sendLink);
  transferEl.receive.addEventListener('submit', receiveProgress);
  el.rulesSheet.addEventListener('close', () => {
    transferEl.send.hidden = true;
    transferEl.receive.hidden = true;
  });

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
    if (!state.here) return say(t('hint.begin'));
    const target = nextStone(state.here, dir);
    if (target) pick(target, dir);
    else {
      sound.reject();
      say(state.lastDir && DIRS[state.lastDir].back === dir ? t('hint.noTurnBack') : t('hint.noStone'));
    }
  }

  function explain(dir) {
    if (!dir) return t('hint.diagonal');
    if (state.lastDir && DIRS[state.lastDir].back === dir) return t('hint.turnBack');
    return t('hint.jump');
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
    if (!state.busy && !state.finished && state.moves.length > 0) {
      api.attempt(state.packId, state.levelId, 'restart', state.moves.length, elapsedMs());
      tried();
    }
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
    say(timeToOfferHint() ? t('hint.offer') : '');
    refresh();
  }

  function stuck() {
    state.finished = true;
    sound.stuck();
    api.attempt(state.packId, state.levelId, 'stuck', state.moves.length, elapsedMs());
    tried();
    showVerdict({
      stuck: true,
      title: t('stuck.title'),
      text: t('stuck.text', { n: state.remaining.size }),
      action: 'restart',
    });
  }

  // ---------------------------------------------------------------- hints

  // A hint is a starting stone from which the board can be cleared, worked out by the server.
  // The button is always there (not in the tutorial, which teaches), but quiet: after three
  // restarts or dead ends on the same level it lights up and says so once. Getting stuck is part
  // of the puzzle; after three tries the frustration starts to win, and that's when to offer help.
  const HINT_AFTER = 3;

  const isTutorialLevel = () => !!state.tip;

  function tried() {
    state.tries++;
    renderHintButton();
  }

  /** True once, on the restart after the third try: the moment to say a hint is there. */
  function timeToOfferHint() {
    if (state.offered || state.hint || state.tries < HINT_AFTER || isTutorialLevel()) return false;
    state.offered = true;
    return true;
  }

  function renderHintButton() {
    el.btnHint.hidden = isTutorialLevel();
    el.btnHint.classList.toggle('nudge', state.tries >= HINT_AFTER && !state.hint);
  }

  async function showHint() {
    if (state.busy || isTutorialLevel()) return;
    if (!state.hint) {
      try {
        state.hint = await api.hint(state.packId, state.levelId);
      } catch {
        return say(t('offline'));
      }
    }
    // A start hint means nothing halfway along a path: back to the full board first.
    if (state.moves.length > 0 && !state.finished) restartByPlayer();
    else if (state.finished) restart();
    refresh();
    say(t('hint.startHere'));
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
    el.stonesLeft.textContent = t('stones.done');
    await sleep(skipReplay ? 0 : 260);
  }

  async function complete(withReplay = true) {
    state.finished = true;
    state.busy = true;
    el.board.classList.add('solved');
    refresh();

    try {
      // Check the solution with the server while the replay plays.
      state.solveMs = elapsedMs();
      const solving = api.solve(state.packId, state.levelId, state.moves.map((m) => [m.x, m.y]), state.solveMs);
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

      let text = state.tip
        ? t('verdict.ofTutorial', { n: state.levelId, total: pack.tutorials })
        : t('verdict.ofLevel', { n: state.levelId, total: pack.total });
      if (tutorialDone) text = t('verdict.tutorialDone');
      if (boardGrows) text = sentences(text, t('verdict.boardGrows', { n: nextSize }));
      if (last) text = t('verdict.last', { n: pack.total });

      showVerdict({
        title: t(last ? 'v.last' : tutorialDone ? 'v.tutorialDone' : state.tip ? 'v.gotIt' : 'v.cleared'),
        text,
        action: last ? null : 'next',
      });
    } catch {
      showVerdict({
        stuck: true,
        title: t('unsaved.title'),
        text: t('unsaved.text'),
        action: 'retry',
      });
    } finally {
      state.busy = false;
      refresh();
    }
  }

  // ---------------------------------------------------------------- verdict

  const ACTION_LABELS = { next: 'action.next', restart: 'action.restart', retry: 'action.retry' };

  /**
   * action: 'next' | 'restart' | 'retry' | 'daily-today' | 'campaign' | null: what the main button does.
   * share: the text the "Share result" link shares (daily puzzles), or null.
   */
  function showVerdict({ title, text, stuck = false, action = null, label = null, stamp = null, share = null }) {
    el.verdictTitle.textContent = title;
    el.verdictText.textContent = text;
    el.btnShare.hidden = !share;
    el.btnShare.textContent = t('share');
    shareText = share;
    el.verdict.classList.toggle('stuck', stuck);
    el.verdict.querySelector('.hanko').textContent = stuck ? '詰' : stamp || '済';
    el.btnNext.hidden = !action;
    el.btnNext.dataset.action = action || '';
    el.btnNext.textContent = label || (ACTION_LABELS[action] ? t(ACTION_LABELS[action]) : '');
    el.verdict.hidden = false;
    el.btnNext.focus({ preventScroll: true });
  }

  function hideVerdict() {
    el.verdict.hidden = true;
  }

  // ---------------------------------------------------------------- screens

  // Two screens in one page: home (the daily puzzle, continue, levels, how to play) and the
  // game. Going into a level adds a step to the browser's history, so the phone's back button
  // (or swiping back) returns home instead of leaving the site.
  const screens = { home: $('home'), game: $('game') };
  const HOME_TITLE = document.title;
  const onHome = () => document.body.dataset.screen !== 'game';

  function showScreen(name) {
    document.body.dataset.screen = name;
    screens.home.hidden = name !== 'home';
    screens.game.hidden = name !== 'game';
    if (name === 'home') document.title = HOME_TITLE;
    else if (state.level) renderHeader(); // also sets the level's title
    window.scrollTo(0, 0);
  }

  function enterGame() {
    if (!onHome()) return;
    // Picked on the levels or calendar page: the game takes that page's place in the history,
    // so Back from the game goes straight home.
    if (history.state?.page) history.replaceState({ screen: 'game' }, '');
    else history.pushState({ screen: 'game' }, '');
    showScreen('game');
  }

  // The levels and calendar pages each get a step in the history, like the game, so the phone's
  // Back button (or swipe) closes them instead of leaving the site.
  let pageToGame = false;

  function openPage(dialog) {
    if (dialog.open) return;
    history.pushState({ screen: onHome() ? 'home' : 'game', page: dialog.id }, '');
    dialog.showModal();
  }

  /** Closes a page because a level was picked on it: on home its history step becomes the game's. */
  function closePageForGame(dialog) {
    pageToGame = onHome();
    dialog.close();
    pageToGame = false;
  }

  function pageClosed(dialog) {
    if (history.state?.page !== dialog.id || pageToGame) return; // already gone back, or the game takes its place
    history.back();
  }

  function goHome() {
    if (history.state?.screen === 'game') history.back(); // the popstate below shows home
    else showHome();
  }

  async function showHome() {
    showScreen('home');
    showAddress();
    renderHome();
    await refreshDaily(); // a new day may have started while playing
    renderHome();
  }

  window.addEventListener('popstate', (e) => {
    for (const d of document.querySelectorAll('dialog[open]')) d.close();
    if (e.state?.screen === 'game' && state.level) {
      showScreen('game');
      showAddress(); // a level picked on the levels or calendar page while the game was open
    }
    else showHome();
  });

  /**
   * The address bar follows the game: a daily puzzle has its own address (/daily/2026-12-26,
   * to share or bookmark), everything else is the home page's. Opened as /daily, today's puzzle
   * keeps that address, so a bookmark of /daily always gives the puzzle of the day.
   */
  function addressFor(level) {
    if (!level || !isDaily(level.pack)) return '/';
    const iso = isoFromId(level.id);
    return iso === state.daily?.today && location.pathname.replace(/\/$/, '') === '/daily' ? '/daily' : `/daily/${iso}`;
  }

  function showAddress() {
    const path = onHome() ? '/' : addressFor(state.level);
    if (location.pathname !== path) history.replaceState(history.state, '', path + location.hash);
  }

  /** "Continue · Level 28 · Hard", the levels count and the daily puzzle card. */
  function renderHome() {
    const p = campaignPack();
    const done = p.completed.length;
    const allDone = done >= p.total;
    const tutorial = p.next <= p.tutorials;
    const label = p.labels?.[p.next - 1];
    $('continueTitle').textContent = t(allDone ? 'home.allDone' : done === 0 ? 'home.start' : 'home.continue');
    $('continueSub').textContent = allDone
      ? ''
      : [t('aria.level', { tutorial, n: p.next }), !tutorial && label ? t(`diff.${label}`) : null].filter(Boolean).join(' · ');
    $('levelsSub').textContent = t('levels.summary', { done, total: p.total });
    renderDailyCard();
  }

  function renderDailyCard() {
    const card = $('dailyCard');
    const today = todayPuzzle();
    card.hidden = !today; // also while the very first puzzle is still being made
    if (!today) return;
    const special = i18n.special(today.special);
    card.classList.toggle('solved', today.solved);
    // 新 "new" while today's puzzle waits, 済 "done" once it's solved.
    $('dailyCardSeal').textContent = today.solved ? '済' : '新';
    $('dailyCardDay').textContent = Number(today.date.slice(8));
    $('dailyCardMonth').textContent = `${fmt(today.date, { weekday: 'long' })} · ${fmt(today.date, { month: 'long' })}`;
    const meta = [];
    if (special) meta.push(special.name);
    if (today.solved) meta.push(t('home.solvedToday', { when: nextPuzzleAt() }));
    else meta.push([`${today.size} × ${today.size}`, today.label && t(`diff.${today.label}`)].filter(Boolean).join(' · ') + '.');
    $('dailyCardMeta').textContent = meta.join(' ');
    // The streak as a tag from two days in a row, also while today's puzzle is still open.
    const streak = $('dailyCardStreak');
    streak.hidden = state.daily.streak < 2;
    streak.textContent = t('home.streak', { n: state.daily.streak });
    streak.setAttribute('aria-label', t('daily.streakShort', { n: state.daily.streak }));
    $('btnDailyPlay').textContent = today.solved ? t('home.playEarlier') : t('cal.play');
    $('btnDailyCalendar').hidden = today.solved;
  }

  /** The how-to-play sheet. From the game it's the settings, with the rules below them. */
  function openSheet(fromGame) {
    el.rulesSheet.classList.toggle('settings-first', fromGame);
    titleSheet();
    if (!el.rulesSheet.open) el.rulesSheet.showModal();
  }
  function titleSheet() {
    $('rulesTitle').textContent = t(el.rulesSheet.classList.contains('settings-first') ? 'settings' : 'rules.title');
  }

  $('btnContinue').addEventListener('click', () => {
    const p = campaignPack();
    if (p.completed.length >= p.total) openLevels();
    else continueCampaign();
  });
  $('btnHomeLevels').addEventListener('click', () => openLevels());
  $('btnHomeRules').addEventListener('click', () => openSheet(false));
  $('btnDailyPlay').addEventListener('click', () => {
    const today = todayPuzzle();
    if (today && !today.solved) loadLevel('daily', today.id);
    else showDaily();
  });
  $('btnDailyCalendar').addEventListener('click', showDaily);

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
      state.tries = 0;
      state.offered = false;
      state.hint = null;
      state.level = level;
      state.busy = false;
      localStorage.setItem('gh.pack', level.pack);
      if (!isDaily(level.pack)) state.campaignPackId = level.pack;
      enterGame();
      showAddress();
      renderHeader();
      drawBoard();
      restart();
    } catch {
      state.busy = false;
      say(t('loadFailed'));
    }
  }

  /** The texts around the board for the current level, in the player's language. */
  function renderHeader() {
    const level = state.level;
    if (isDaily(level.pack)) {
      // "Today 23  Wed · Dec", or "Daily 21  Mon · Dec" for an earlier day.
      const iso = isoFromId(level.id);
      el.levelLabel.textContent = iso === state.daily?.today ? t('today') : t('daily');
      el.levelNumber.textContent = fmt(iso, { day: '2-digit' });
      el.levelTotal.textContent = `${fmt(iso, { weekday: 'short' })} · ${fmt(iso, { month: 'short' })}`;
    } else {
      const pack = currentPack();
      el.levelLabel.textContent = state.tip ? t('tutorial') : t('level');
      el.levelNumber.textContent = String(level.id).padStart(2, '0');
      el.levelTotal.textContent = `/ ${pack.total}${state.progress.packs.length > 1 ? ` · ${pack.name}` : ''}`;
    }
    el.btnVerdictLevels.textContent = isDaily(level.pack) ? t('calendar') : t('allLevels');
    // Difficulty from the server: Easy, Medium, Hard, Expert or Master (tutorials have none).
    const difficulty = state.tip ? null : level.label;
    el.levelDiff.textContent = difficulty ? t(`diff.${difficulty}`) : '';
    el.levelDiff.hidden = !difficulty;
    // A special day (Christmas, Pi Day, Tanabata…) gets its note above the board and its kanji on the wood.
    // Tutorial tips come from the server in English; i18n has them in the other languages.
    const special = isDaily(level.pack) ? i18n.special(dayById(level.id)?.special) : null;
    const tip = state.tip ? i18n.maybe(`tip.${level.pack}.${level.id}`) || state.tip : null;
    const note = tip || special?.note || '';
    el.tip.textContent = note;
    el.tip.hidden = !note;
    el.boardKanji.textContent = special?.kanji || '';
    el.boardKanji.hidden = !special;
    document.title = isDaily(level.pack)
      ? t('title.daily', { date: fmt(isoFromId(level.id), { day: 'numeric', month: 'short' }) })
      : t(state.tip ? 'title.tutorial' : 'title.level', { n: level.id });
  }

  /** The levels sheet: always the campaign (never the daily calendar, that's the Daily button). */
  function openLevels(packId = campaignPack().id) {
    const p = packById(packId) || state.progress.packs[0];
    const done = new Set(p.completed);
    el.levelsTitle.textContent = t('levels.title');
    el.levelsSummary.textContent = t('levels.summary', { done: done.size, total: p.total });
    renderTabs(p.id);

    el.levelGrid.className = 'level-grid';
    el.levelGrid.replaceChildren();
    let chapter = '';
    for (let i = 1; i <= p.total; i++) {
      // A heading whenever a new part starts: the tutorial, then each board size.
      const size = p.sizes[i - 1];
      const title = i <= p.tutorials ? t('tutorial') : `${size} × ${size}`;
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
      b.setAttribute('aria-label', `${t('aria.level', { tutorial: i <= p.tutorials, n: i })}${label && i > p.tutorials ? `, ${t(`diff.${label}`)}` : ''}${status === 'done' ? t('aria.cleared') : status === 'locked' ? t('aria.locked') : ''}`);
      b.addEventListener('click', () => {
        closePageForGame(el.levelsSheet);
        loadLevel(p.id, i);
      });
      li.appendChild(b);
      if (label && i > p.tutorials) {
        const diff = document.createElement('span');
        diff.className = 'cell-diff';
        diff.textContent = t(`diff.${label}`);
        diff.setAttribute('aria-hidden', 'true');
        li.appendChild(diff);
      }
      el.levelGrid.appendChild(li);
    }
    openPage(el.levelsSheet);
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
  const fmt = (iso, options) => new Date(`${iso}T00:00:00Z`).toLocaleDateString(i18n.locale, { timeZone: 'UTC', ...options });
  const addDays = (iso, n) => { const d = new Date(`${iso}T00:00:00Z`); d.setUTCDate(d.getUTCDate() + n); return d.toISOString().slice(0, 10); };

  /**
   * When the next daily puzzle arrives, in the player's own time. The day changes at midnight
   * Dutch time for everyone (Daily/DailyPuzzles.cs), so that's "at midnight" in the Netherlands,
   * "at 18:00" in New York and "tomorrow at 08:00" in Tokyo.
   */
  function nextPuzzleAt() {
    // Midnight in Amsterdam at the start of tomorrow: try that moment as if it were UTC, see what
    // the clock in Amsterdam says then, and shift by the difference.
    const [y, m, d] = state.daily.today.split('-').map(Number);
    const guess = Date.UTC(y, m - 1, d + 1);
    const parts = Object.fromEntries(new Intl.DateTimeFormat('en-GB', {
      timeZone: 'Europe/Amsterdam', hourCycle: 'h23', year: 'numeric', month: 'numeric', day: 'numeric', hour: 'numeric', minute: 'numeric',
    }).formatToParts(guess).map((p) => [p.type, Number(p.value)]));
    const amsterdamWall = Date.UTC(parts.year, parts.month - 1, parts.day, parts.hour, parts.minute);
    const at = new Date(guess - (amsterdamWall - guess));

    if (at.getHours() === 0 && at.getMinutes() === 0) return t('next.midnight');
    const time = at.toLocaleTimeString(i18n.locale, { hour: '2-digit', minute: '2-digit' });
    const tomorrow = at.toDateString() !== new Date().toDateString();
    return t(tomorrow ? 'next.tomorrow' : 'next.at', { time });
  }

  async function refreshDaily() {
    try { state.daily = await api.daily(); } catch { /* keep what we have */ }
  }

  /** The Daily button: always the calendar, with "Play today's puzzle" on top while it's open. */
  async function showDaily() {
    await refreshDaily(); // a new day may have started since the page was opened
    if (!hasDaily()) return say(t('daily.making'));
    openDaily();
  }

  function dailyVerdict() {
    const iso = isoFromId(state.levelId);
    const isToday = iso === state.daily.today;
    const today = todayPuzzle();
    const standing = state.daily.standing; // how the time compares, from the server
    let text = isToday
      ? t('daily.doneToday', { when: nextPuzzleAt() })
      : t('daily.doneDay', { date: fmt(iso, { weekday: 'long', day: 'numeric', month: 'long' }) });
    if (standing?.hinted) text = sentences(text, t('standing.hinted'));
    else if (standing) {
      text = sentences(text, standing.fasterThan != null
        ? t('standing.faster', { p: standing.fasterThan })
        : standing.players <= 1 ? t('standing.first') : t('standing.early', { n: standing.players }));
    }
    if (state.daily.streak > 1) text = sentences(text, t('daily.streak', { n: state.daily.streak }));
    // Next: today's puzzle if that's still open, otherwise back to the campaign.
    // Other days are one tap away under "Calendar".
    const todayOpen = today && !today.solved;
    const p = campaignPack();
    const special = i18n.special(dayById(state.levelId)?.special);
    return {
      title: special?.greeting || t('v.cleared'),
      stamp: special?.kanji,
      text,
      action: todayOpen ? 'daily-today' : 'campaign',
      label: todayOpen ? t('action.today') : t(p.next <= p.tutorials ? 'action.backTutorial' : 'action.backLevel', { n: p.next }),
      share: shareResult(iso, standing, special),
    };
  }

  /** m:ss, or h:mm:ss for very long ones. */
  function clock(ms) {
    const s = Math.max(1, Math.round(ms / 1000));
    const pad = (n) => String(n).padStart(2, '0');
    return s >= 3600 ? `${Math.floor(s / 3600)}:${pad(Math.floor(s / 60) % 60)}:${pad(s % 60)}` : `${Math.floor(s / 60)}:${pad(s % 60)}`;
  }

  /**
   * The text to share after a daily puzzle, e.g.
   *   Goishi Hiroi · 24 Dec 聖
   *   ✓ 1:42 · faster than 62% · 🔥 5 days
   *   https://www.goishihiroi.com/daily/2026-12-24
   */
  function shareResult(iso, standing, special) {
    const head = t('share.head', { date: fmt(iso, { day: 'numeric', month: 'short' }) }) + (special ? ` ${special.kanji}` : '');
    const parts = [`✓ ${clock(state.solveMs)}`];
    if (standing?.hinted) parts.push(t('share.hinted'));
    else if (standing?.fasterThan != null) parts.push(t('share.faster', { p: standing.fasterThan }));
    if (state.daily.streak > 1) parts.push(t('share.streak', { n: state.daily.streak }));
    return `${head}\n${parts.join(' · ')}\nhttps://www.goishihiroi.com/daily/${iso}`;
  }

  let shareText = null;

  /** The phone's own share menu where there is one, otherwise copied to the clipboard. */
  async function share() {
    if (!shareText) return;
    if (navigator.share && matchMedia('(pointer: coarse)').matches) {
      try { await navigator.share({ text: shareText }); return; } catch (e) { if (e?.name === 'AbortError') return; }
    }
    try {
      await navigator.clipboard.writeText(shareText);
      el.btnShare.textContent = t('shared');
      setTimeout(() => (el.btnShare.textContent = t('share')), 2400);
    } catch { /* no clipboard (very old browser or blocked): nothing to do */ }
  }

  /**
   * The daily page: one month at a time, every day of it, weeks from Monday to Sunday. Tap a
   * day to pick it, then Play. Above it the stone bowl, whose upturned lid holds a stone for
   * every puzzle solved that month.
   */
  const cal = {
    sheet: $('dailySheet'),
    grid: $('calGrid'),
    month: '',     // "2026-12"
    selected: '',  // "2026-12-24"
  };

  const JP_MONTHS = ['一月', '二月', '三月', '四月', '五月', '六月', '七月', '八月', '九月', '十月', '十一月', '十二月'];
  const monthOf = (iso) => iso.slice(0, 7);
  const addMonths = (month, n) => {
    const d = new Date(`${month}-01T00:00:00Z`);
    d.setUTCMonth(d.getUTCMonth() + n);
    return d.toISOString().slice(0, 7);
  };
  const daysIn = (month) => { const d = new Date(`${month}-01T00:00:00Z`); d.setUTCMonth(d.getUTCMonth() + 1, 0); return d.getUTCDate(); };

  /** The months there are puzzles for: from the oldest to the newest (today's, or later in dev mode). */
  function calMonths() {
    const days = state.daily.days; // newest first
    return { first: monthOf(days[days.length - 1].date), last: monthOf(days[0].date > state.daily.today ? days[0].date : state.daily.today) };
  }

  function openDaily() {
    if (!hasDaily()) return openLevels();
    const d = state.daily;
    // Start on the puzzle being played, otherwise today.
    const current = isDaily() && dayById(state.levelId);
    cal.selected = current ? current.date : (todayPuzzle()?.date || d.days[0].date);
    cal.month = monthOf(cal.selected);
    $('dailyStreak').textContent = d.streak > 1 ? t('daily.streakShort', { n: d.streak }) : '';
    renderMonth();
    openPage(cal.sheet);
    $('btnPlayDay').focus();
  }

  function renderMonth() {
    const d = state.daily;
    const byDate = new Map(d.days.map((x) => [x.date, x]));
    const month = cal.month;
    const { first, last } = calMonths();

    $('monthTitle').textContent = fmt(`${month}-01`, { month: 'long', year: 'numeric' });
    $('btnMonthPrev').disabled = month <= first;
    $('btnMonthNext').disabled = month >= last;

    const inMonth = d.days.filter((x) => x.date.startsWith(month));
    const solved = inMonth.filter((x) => x.solved).length;
    $('monthCount').textContent = `${solved} / ${inMonth.length}`;
    $('monthCount').setAttribute('aria-label', t('cal.count', { solved, total: inMonth.length }));
    renderArt(month, solved, inMonth.length);

    const grid = cal.grid;
    grid.replaceChildren();
    // Monday to Sunday, one letter each in the player's language (5 Jan 2026 was a Monday).
    for (let i = 0; i < 7; i++) {
      const w = document.createElement('li');
      w.className = 'weekday';
      w.textContent = fmt(addDays('2026-01-05', i), { weekday: 'narrow' });
      w.setAttribute('aria-hidden', 'true');
      grid.appendChild(w);
    }
    const firstDay = `${month}-01`;
    const mondayOffset = (new Date(`${firstDay}T00:00:00Z`).getUTCDay() + 6) % 7;
    for (let i = 0; i < mondayOffset; i++) grid.appendChild(document.createElement('li'));

    for (let n = 1; n <= daysIn(month); n++) {
      const iso = `${month}-${String(n).padStart(2, '0')}`;
      const day = byDate.get(iso);
      const li = document.createElement('li');
      li.dataset.date = iso;
      const b = document.createElement('button');
      b.type = 'button';
      b.textContent = n;
      li.className = `level-cell ${day ? (day.solved ? 'done' : 'open') : 'none'}${iso === d.today ? ' today' : ''}${iso === cal.selected ? ' selected' : ''}`;
      if (day) {
        const special = i18n.special(day.special);
        b.setAttribute('aria-label', `${iso === d.today ? t('aria.today') : ''}${fmt(iso, { weekday: 'long', day: 'numeric', month: 'long' })}${special ? `, ${special.name}` : ''}${day.solved ? t('aria.solved') : ''}`);
        b.setAttribute('aria-pressed', String(iso === cal.selected));
        if (special) b.title = special.name;
        // Tap to pick; tapping the picked day again plays it.
        b.addEventListener('click', () => (iso === cal.selected ? playSelected() : select(iso)));
        if (day.special) {
          const mark = document.createElement('span');
          mark.className = 'cell-mark';
          mark.textContent = day.special.kanji;
          mark.setAttribute('aria-hidden', 'true');
          li.appendChild(mark);
        }
      } else {
        b.disabled = true; // before the first puzzle, or still to come
      }
      li.prepend(b);
      grid.appendChild(li);
    }
    renderSelection();
  }

  function select(iso) {
    cal.selected = iso;
    for (const li of cal.grid.querySelectorAll('.level-cell')) {
      const on = li.dataset.date === iso;
      li.classList.toggle('selected', on);
      if (!li.classList.contains('none')) li.firstChild.setAttribute('aria-pressed', String(on));
    }
    renderSelection();
  }

  /** The line under the calendar and the Play button, for the picked day. */
  function renderSelection() {
    const day = monthOf(cal.selected) === cal.month ? state.daily.days.find((x) => x.date === cal.selected) : null;
    const play = $('btnPlayDay');
    play.hidden = !day;
    if (!day) { $('calInfo').textContent = ''; return; }
    const special = i18n.special(day.special);
    const parts = [fmt(day.date, { weekday: 'long', day: 'numeric', month: 'long' })];
    if (special) parts.push(special.name);
    parts.push(t('aria.size', { n: day.size }));
    if (day.label) parts.push(t(`diff.${day.label}`));
    if (day.solved) parts.push(`✓ ${t('cal.solved')}`);
    $('calInfo').textContent = parts.join(' · ');
    play.textContent = day.solved ? t('cal.again') : day.date === state.daily.today ? t('cal.today') : t('cal.play');
  }

  function playSelected() {
    const day = state.daily.days.find((x) => x.date === cal.selected);
    if (!day) return;
    closePageForGame(cal.sheet);
    loadLevel('daily', day.id);
  }

  function stepMonth(n) {
    const { first, last } = calMonths();
    const month = addMonths(cal.month, n);
    if (month < first || month > last) return;
    cal.month = month;
    // Keep a day picked: today in this month, otherwise its newest puzzle.
    const inMonth = state.daily.days.filter((x) => x.date.startsWith(month));
    if (monthOf(cal.selected) !== month) cal.selected = inMonth.find((x) => x.date === state.daily.today)?.date || inMonth[0]?.date || '';
    renderMonth();
  }

  /**
   * The picture: the month in kanji, and a stone in the lid for every puzzle solved. A red seal
   * (満, "full") once every puzzle of the month is solved.
   */
  const LID_SLOTS = (() => {
    // Places for 31 stones in the lid, filled from the middle outwards, in two layers.
    const slots = [];
    for (const [layer, dy] of [[0, 0], [1, -5]]) {
      const layerSlots = [];
      for (let row = -1; row <= 1; row++) {
        for (let col = -3; col <= 3; col++) {
          const x = 236 + col * 19 + (row % 2 ? 9.5 : 0) + layer * 9.5;
          const y = 112 + row * 7.5 + dy;
          if (((x - 236) / 66) ** 2 + ((y - 112 - dy) / 11) ** 2 <= 1) layerSlots.push({ x, y, d: Math.hypot(x - 236, (y - 112 - dy) * 2.5) });
        }
      }
      slots.push(...layerSlots.sort((a, b) => a.d - b.d));
    }
    return slots;
  })();

  function renderArt(month, solved, total) {
    $('heroMonth').textContent = JP_MONTHS[Number(month.slice(5)) - 1];
    // A month is full once it's over (or at its last day) and every puzzle in it is solved.
    const over = month < monthOf(state.daily.today) || total === daysIn(month);
    $('heroSeal').hidden = !(total > 0 && solved === total && over);
    const g = $('artStones');
    g.replaceChildren();
    const svg = 'http://www.w3.org/2000/svg';
    const stones = LID_SLOTS.slice(0, Math.min(solved, LID_SLOTS.length)).sort((a, b) => a.y - b.y);
    stones.forEach((p, i) => {
      const e = document.createElementNS(svg, 'ellipse');
      // A little unevenness, the same every time for the same stone.
      const jx = Math.sin(i * 12.9898) * 1.6, jy = Math.cos(i * 78.233) * .8;
      e.setAttribute('cx', (p.x + jx).toFixed(1));
      e.setAttribute('cy', (p.y + jy).toFixed(1));
      e.setAttribute('rx', '9.5');
      e.setAttribute('ry', '5.6');
      e.setAttribute('class', 'art-stone');
      g.appendChild(e);
    });
  }

  $('btnMonthPrev').addEventListener('click', () => stepMonth(-1));
  $('btnMonthNext').addEventListener('click', () => stepMonth(1));
  $('btnPlayDay').addEventListener('click', playSelected);
  // Swipe the calendar sideways on a phone to change month.
  {
    let x0 = null, y0 = 0;
    cal.grid.addEventListener('pointerdown', (e) => { if (e.pointerType !== 'mouse') { x0 = e.clientX; y0 = e.clientY; } });
    cal.grid.addEventListener('pointerup', (e) => {
      if (x0 === null) return;
      const dx = e.clientX - x0, dy = e.clientY - y0;
      x0 = null;
      if (Math.abs(dx) > 50 && Math.abs(dx) > 2 * Math.abs(dy)) stepMonth(dx < 0 ? 1 : -1);
    });
    cal.grid.addEventListener('pointercancel', () => (x0 = null));
  }

  // ---------------------------------------------------------------- hints

  let hintTimer = 0;
  function say(text) {
    clearTimeout(hintTimer);
    const target = onHome() ? $('homeNote') : el.hint;
    target.textContent = text;
    if (text) hintTimer = setTimeout(() => (target.textContent = ''), 3200);
  }

  // ---------------------------------------------------------------- wiring

  el.board.addEventListener('click', () => { if (el.board.classList.contains('replaying')) skipReplay = true; });
  el.btnRestart.addEventListener('click', restartByPlayer);
  el.btnShare.addEventListener('click', share);
  $('btnLevels').addEventListener('click', () => openLevels());
  el.btnHint.addEventListener('click', showHint);
  el.btnVerdictLevels.addEventListener('click', () => (isDaily() ? openDaily() : openLevels()));
  $('btnHome').addEventListener('click', goHome);
  $('btnSettings').addEventListener('click', () => openSheet(true));
  el.btnNext.addEventListener('click', () => {
    const action = el.btnNext.dataset.action;
    if (action === 'next') loadLevel(state.packId, state.levelId + 1);
    else if (action === 'restart') restart();
    else if (action === 'retry') complete(false);
    else if (action === 'daily-today') loadLevel('daily', todayPuzzle().id);
    else if (action === 'campaign') continueCampaign();
  });

  for (const dialog of [el.levelsSheet, el.rulesSheet, cal.sheet]) {
    dialog.addEventListener('click', (e) => {
      if (e.target === dialog || e.target.closest('[data-close]')) dialog.close();
    });
  }
  for (const dialog of [el.levelsSheet, cal.sheet]) dialog.addEventListener('close', () => pageClosed(dialog));

  const KEY_DIRS = { ArrowUp: 'up', ArrowDown: 'down', ArrowLeft: 'left', ArrowRight: 'right', w: 'up', s: 'down', a: 'left', d: 'right' };

  document.addEventListener('keydown', (e) => {
    if (document.querySelector('dialog[open]') || e.altKey || e.metaKey) return;
    if (e.ctrlKey || !state.progress) return;
    const k = e.key.length === 1 ? e.key.toLowerCase() : e.key;

    if (k === 'l') openLevels();
    else if (k === '?') openSheet(!onHome());
    else if (onHome()) { if (k === 't' && hasDaily()) showDaily(); }
    else if (KEY_DIRS[k]) { e.preventDefault(); step(KEY_DIRS[k]); }
    else if (k === 'r') restartByPlayer();
    else if (k === 'h' && !el.btnHint.hidden) showHint();
    else if (k === 'Escape' || k === 'Backspace') goHome();
    else if (k === 'Enter' && !el.verdict.hidden && !el.btnNext.hidden && document.activeElement !== el.btnNext) el.btnNext.click();
  });

  // ---------------------------------------------------------------- start

  (async function boot() {
    i18n.apply();
    applyTheme(localStorage.getItem('gh.theme') || 'auto');
    renderSettings();
    renderInstall();
    // The service worker makes the game installable and lets opened levels load offline.
    if ('serviceWorker' in navigator) navigator.serviceWorker.register('/sw.js').catch(() => {});

    showScreen('home');
    try {
      // The daily puzzle is optional: if it can't be loaded, the campaign still works.
      [state.progress, state.daily] = await Promise.all([api.progress(), api.daily().catch(() => null)]);
      el.devBadge.hidden = !state.progress.dev; // dev mode, turned on from /stats
      $('runLink').hidden = !state.progress.dev; // the roguelite, dev only while it's tried out
    } catch {
      say(t('offline'));
      return;
    }

    // Always the home screen first: today's puzzle, and "Continue" where the player left off.
    // New players start at tutorial 1, which explains the rules on the board itself.
    const linkedDay = location.pathname.match(/^\/daily(?:\/(\d{4}-\d{2}-\d{2}))?\/?$/i);
    history.replaceState({ screen: 'home' }, '', linkedDay ? '/' : location.pathname + location.search + location.hash);
    showScreen('home');
    renderHome();
    openLinkedCode();
    if (linkedDay) openLinkedDay(linkedDay[1] || state.daily?.today, !linkedDay[1]);
    window.addEventListener('hashchange', openLinkedCode); // a link opened in a tab that's already here
  })();
})();
