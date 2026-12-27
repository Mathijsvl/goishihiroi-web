// 道中 Dōchū, the roguelite: the battle version (dev only).
//
// Every board starts with enemy stones on it. You place your own stones from your bag, then walk
// one path that picks up every stone. Each stone fires as it's picked up: yours damage, poison or
// burn the board, give you armour or heal you; enemy stones hit back. Your health carries over.
//
// The server decides everything: placing, every step of the fight, the teahouse. This page sends
// what you do and shows what happened; it mirrors the walking rules only to show where you can go.
(function () {
  'use strict';

  const $ = (id) => document.getElementById(id);
  const NS = 'http://www.w3.org/2000/svg';
  const fmt = (n) => Math.round(n).toLocaleString('en-US');
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const key = (x, y) => `${x},${y}`;

  const el = {
    coins: $('coins'), bag: $('bag'),
    screens: { start: $('screenStart'), play: $('screenPlay'), shop: $('screenShop'), end: $('screenEnd') },
    where: $('where'), master: $('master'),
    youBar: $('youBar'), youText: $('youText'), youBadges: $('youBadges'), hudYou: $('hudYou'),
    boardBar: $('boardBar'), boardText: $('boardText'), boardBadges: $('boardBadges'), hudBoard: $('hudBoard'),
    board: $('board'), note: $('note'), hand: $('hand'), handWrap: $('handWrap'),
    walk: $('btnWalk'), clear: $('btnClear'), redraw: $('btnRedraw'), handLabel: $('handLabel'),
    charms: $('charms'),
    reward: $('reward'), restText: $('restText'), rest: $('btnRest'),
    gifts: $('gifts'), offers: $('offers'), owned: $('owned'), bagTitle: $('bagTitle'), bagList: $('bagList'),
    reroll: $('btnReroll'), shopNote: $('shopNote'),
    merchants: $('merchants'), stall: $('stall'), stallSign: $('stallSign'), merchantTitle: $('merchantTitle'), noren: $('noren'),
    endSeal: $('endSeal'), endTitle: $('endTitle'), endText: $('endText'), stats: $('stats'),
    abandon: $('btnAbandon'),
  };

  // ---------------------------------------------------------------- server

  async function call(path, body) {
    const res = await fetch(`/api/run${path}`, {
      method: body === undefined ? 'GET' : 'POST',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    const data = await res.json().catch(() => ({}));
    if (!res.ok) throw new Error(data.error || `Something went wrong (${res.status}).`);
    return data;
  }

  // ---------------------------------------------------------------- state

  let run = null;
  let records = null;    // between journeys: what's unlocked, the last journeys
  let traveller = 'ronin';
  let heat = 0;
  let walking = false;   // false: placing your stones; true: walking the path
  let selected = null;   // the id of the stone from your hand about to be placed
  let busy = false;

  const field = () => run.field;
  const kind = (k) => run.kinds[k] ?? { name: k, kanji: '', text: '', enemy: false };
  const has = (charm) => run?.charms.some((c) => c.id === charm);

  /** What's on the board now: everything placed, minus what the path has picked up. */
  function stonesNow() {
    const stones = new Map(field().pieces.map((p) => [key(p.x, p.y), p]));
    for (const [x, y] of field().path?.moves ?? []) stones.delete(key(x, y));
    return stones;
  }
  const moves = () => (field().path?.moves ?? []).map(([x, y]) => ({ x, y }));

  // ---------------------------------------------------------------- the walking rules (as on the server)

  function reachable(stones, path) {
    if (path.length === 0) return [...stones.keys()];
    const at = path[path.length - 1];
    const before = path[path.length - 2];
    const back = before ? [-Math.sign(at.x - before.x), -Math.sign(at.y - before.y)] : null;
    const n = field().size;
    const out = [];
    for (const [dx, dy] of [[0, -1], [1, 0], [0, 1], [-1, 0]]) {
      if (back && dx === back[0] && dy === back[1]) continue;
      for (let x = at.x + dx, y = at.y + dy; x >= 0 && y >= 0 && x < n && y < n; x += dx, y += dy)
        if (stones.has(key(x, y))) { out.push(key(x, y)); break; }
    }
    return out;
  }

  // ---------------------------------------------------------------- stones, drawn
  //
  // Each kind looks like what it does: armour has lacquered plates, fire glows, venom has a
  // sickly sheen, a coin stone is a mon with a square hole. Enemy stones are darker, with a red ring.

  const LOOK = {
    blade: ['#ffffff', '#c9ced6', '#5d646f'],
    armour: ['#b7bcc4', '#5b6470', '#22272e'],
    fire: ['#fff3b0', '#ff8a1e', '#a3200a'],
    venom: ['#d8f28a', '#4e8f2a', '#173a10'],
    heal: ['#e9fff4', '#7fcfa8', '#2f7a58'],
    echo: ['#e4dcff', '#8a7cc0', '#3d3360'],
    whet: ['#d9cdb8', '#8b7a5e', '#4a3e2b'],
    cleanse: ['#ffffff', '#cfeef3', '#6fb4c2'],
    coin: ['#f6dca8', '#b8843f', '#5f3b15'],
    thorn: ['#c8d6a0', '#5c6b33', '#262d13'],
    lightning: ['#fffbe0', '#f2c21b', '#7a5400'],
    bomb: ['#8a8a8a', '#2b2b2b', '#050505'],
    oni: ['#c45a4a', '#5e1710', '#1c0604'],
    snake: ['#9aa85a', '#3d4a1c', '#141a07'],
    ember: ['#ffb36b', '#a3260f', '#2a0702'],
    guard: ['#8f9399', '#3b4048', '#111317'],
    priest: ['#c9c3e8', '#4d4677', '#16132b'],
    oil: ['#e0c27a', '#5a4116', '#140d03'],
    wither: ['#e3d3a3', '#8a7442', '#3a2c12'],
    mirror: ['#ffffff', '#b9c6d8', '#4a5870'],
    spider: ['#9a8aa8', '#2e2438', '#0a070e'],
    kappa: ['#a8e6cf', '#2a8a72', '#08302a'],
  };
  /** What a stone does, in a word or two, under it in your hand. */
  const SHORT = {
    blade: () => `${5 + (has('sharp') ? 2 : 0)} damage`,
    armour: () => `+${5 + (has('bulwark') ? 3 : 0)} armour`,
    venom: () => `poison ${2 + (has('sac') ? 1 : 0)}`,
    fire: () => `burn ${4 + (has('bellows') ? 2 : 0)}`,
    heal: () => '+5 health',
    echo: () => 'fires again',
    whet: () => 'blades +3',
    cleanse: () => 'cleanse',
    coin: () => '+2 文',
    thorn: () => 'damage per stone',
    lightning: () => '3, doubling',
    bomb: () => '4 per neighbour',
    oil: () => 'burn ×2',
    wither: () => 'poison ticks 3×',
    mirror: () => 'next fires 2×',
  };

  const INK = { lightning: '#3a2700', blade: '#2b3038', cleanse: '#1e5866', heal: '#103d2a', fire: '#3b0a00', coin: '#3b2208', whet: '#f3ead8', mirror: '#24324a', wither: '#2a1f0a' };

  function addGradients() {
    const holder = svg('svg', { width: 0, height: 0, 'aria-hidden': 'true', class: 'run-defs' });
    const defs = svg('defs', {}, holder);
    for (const [name, stops] of Object.entries(LOOK)) {
      const g = svg('radialGradient', { id: `stone-${name}`, cx: '.36', cy: '.32', r: '.75' }, defs);
      stops.forEach((c, i) => svg('stop', { offset: ['0', '.48', '1'][i], 'stop-color': c }, g));
    }
    const glow = svg('radialGradient', { id: 'fire-glow' }, defs);
    svg('stop', { offset: '.55', 'stop-color': '#ff7a1a', 'stop-opacity': '.55' }, glow);
    svg('stop', { offset: '1', 'stop-color': '#ff7a1a', 'stop-opacity': '0' }, glow);
    // a glossy highlight over every stone, and a darker rim, so they look round and polished
    const gloss = svg('radialGradient', { id: 'stone-gloss', cx: '.34', cy: '.26', r: '.5' }, defs);
    svg('stop', { offset: '0', 'stop-color': '#fff', 'stop-opacity': '.75' }, gloss);
    svg('stop', { offset: '.35', 'stop-color': '#fff', 'stop-opacity': '.18' }, gloss);
    svg('stop', { offset: '1', 'stop-color': '#fff', 'stop-opacity': '0' }, gloss);
    const rim = svg('radialGradient', { id: 'stone-rim', r: '.5' }, defs);
    svg('stop', { offset: '.78', 'stop-color': '#000', 'stop-opacity': '0' }, rim);
    svg('stop', { offset: '1', 'stop-color': '#000', 'stop-opacity': '.45' }, rim);
    const clip = svg('clipPath', { id: 'stone-clip', clipPathUnits: 'objectBoundingBox' }, defs);
    svg('circle', { cx: '.5', cy: '.5', r: '.5' }, clip);
    document.body.prepend(holder);
  }

  function svg(name, attrs, parent) {
    const node = document.createElementNS(NS, name);
    for (const [k, v] of Object.entries(attrs)) node.setAttribute(k, v);
    if (parent) parent.appendChild(node);
    return node;
  }

  function drawStone(parent, k, x, y, edition = null, intent = false) {
    const enemy = kind(k).enemy;
    const r = 0.42;
    if (k === 'fire' || k === 'ember') svg('circle', { cx: x, cy: y, r: 0.62, fill: 'url(#fire-glow)', class: 'glow' }, parent);
    // an enemy on the board breathes a red menace
    if (enemy && intent) svg('circle', { class: 'menace', cx: x, cy: y, r: 0.5 }, parent);
    svg('ellipse', { class: 'shadow', cx: x + 0.04, cy: y + 0.09, rx: 0.42, ry: 0.38 }, parent);
    svg('circle', { cx: x, cy: y, r, fill: `url(#stone-${k})` }, parent);
    svg('circle', { cx: x, cy: y, r, fill: 'url(#stone-rim)', 'pointer-events': 'none' }, parent);

    // the details that make it look like what it does
    const g = svg('g', { class: 'detail' }, parent);
    if (k === 'armour' || k === 'guard') {
      // lacquered plates, laced together
      for (const dy of [-0.17, 0, 0.17]) {
        const w = Math.sqrt(r * r - dy * dy) * 0.92;
        svg('line', { x1: x - w, y1: y + dy + 0.06, x2: x + w, y2: y + dy + 0.06, stroke: 'rgba(0,0,0,.45)', 'stroke-width': 0.03 }, g);
        svg('line', { x1: x - w, y1: y + dy + 0.085, x2: x + w, y2: y + dy + 0.085, stroke: 'rgba(255,255,255,.18)', 'stroke-width': 0.015 }, g);
      }
    }
    if (k === 'blade') svg('line', { x1: x - 0.26, y1: y + 0.22, x2: x + 0.22, y2: y - 0.26, stroke: 'rgba(255,255,255,.85)', 'stroke-width': 0.035, 'stroke-linecap': 'round' }, g);
    if (k === 'venom' || k === 'snake') for (const [dx, dy, rr] of [[-0.14, 0.14, 0.05], [0.12, 0.2, 0.035], [0.18, -0.02, 0.03]])
      svg('circle', { cx: x + dx, cy: y + dy, r: rr, fill: 'rgba(220,255,140,.35)' }, g);
    if (k === 'coin') svg('rect', { x: x - 0.09, y: y - 0.09, width: 0.18, height: 0.18, fill: '#3b2208', opacity: 0.75 }, g);
    if (k === 'thorn') for (let a = 0; a < 8; a++) {
      const t = (a / 8) * Math.PI * 2;
      const [cx, cy] = [x + Math.cos(t) * r, y + Math.sin(t) * r];
      svg('path', { d: `M${cx + Math.cos(t + 1.6) * 0.06},${cy + Math.sin(t + 1.6) * 0.06} L${x + Math.cos(t) * (r + 0.1)},${y + Math.sin(t) * (r + 0.1)} L${cx + Math.cos(t - 1.6) * 0.06},${cy + Math.sin(t - 1.6) * 0.06}Z`, fill: '#262d13' }, g);
    }
    if (k === 'lightning') svg('path', { d: `M${x + 0.06},${y - 0.3} L${x - 0.12},${y + 0.02} L${x + 0.02},${y + 0.02} L${x - 0.06},${y + 0.3} L${x + 0.14},${y - 0.04} L${x},${y - 0.04}Z`, fill: 'rgba(255,255,255,.55)' }, g);
    if (k === 'bomb') {
      svg('path', { d: `M${x + 0.22},${y - 0.3} q${0.12},${-0.12} ${0.2},${-0.04}`, fill: 'none', stroke: '#8a6a3a', 'stroke-width': 0.04 }, g);
      svg('circle', { class: 'spark', cx: x + 0.43, cy: y - 0.34, r: 0.06, fill: '#ffb020' }, g);
    }
    if (k === 'oil') {
      // a drop of oil, with a gleam on it
      svg('path', { d: `M${x},${y - 0.3} C${x + 0.05},${y - 0.18} ${x + 0.2},${y - 0.02} ${x + 0.2},${y + 0.1} A0.2,0.2 0 0 1 ${x - 0.2},${y + 0.1} C${x - 0.2},${y - 0.02} ${x - 0.05},${y - 0.18} ${x},${y - 0.3}Z`, fill: 'rgba(255,190,80,.28)' }, g);
      svg('ellipse', { cx: x - 0.16, cy: y - 0.18, rx: 0.07, ry: 0.04, fill: 'rgba(255,255,255,.55)', transform: `rotate(-35 ${x - 0.16} ${y - 0.18})` }, g);
    }
    if (k === 'wither') for (const d of [`M${x - 0.3},${y - 0.1} l0.14,0.06 l0.05,0.14 l0.12,0.03`, `M${x + 0.28},${y - 0.2} l-0.12,0.1 l0.02,0.13`, `M${x + 0.05},${y + 0.36} l0.02,-0.12 l0.12,-0.06`])
      svg('path', { d, fill: 'none', stroke: 'rgba(40,25,5,.6)', 'stroke-width': 0.025, 'stroke-linejoin': 'round' }, g);
    if (k === 'mirror') for (const [o, w] of [[-0.12, 0.08], [0.06, 0.035]])
      svg('line', { x1: x - 0.3 + o, y1: y + 0.25 + o, x2: x + 0.25 + o, y2: y - 0.3 + o, stroke: 'rgba(255,255,255,.75)', 'stroke-width': w, 'stroke-linecap': 'round', 'clip-path': 'url(#stone-clip)' }, g);
    if (k === 'spider') {
      // a web: spokes and two rings
      for (let a = 0; a < 6; a++) {
        const t = (a / 6) * Math.PI * 2 + 0.3;
        svg('line', { x1: x, y1: y, x2: x + Math.cos(t) * r * 0.95, y2: y + Math.sin(t) * r * 0.95, stroke: 'rgba(235,225,255,.35)', 'stroke-width': 0.012 }, g);
      }
      for (const rr of [0.17, 0.31]) svg('circle', { cx: x, cy: y, r: rr, fill: 'none', stroke: 'rgba(235,225,255,.3)', 'stroke-width': 0.012, 'stroke-dasharray': '0.05 0.02' }, g);
    }
    if (k === 'kappa') for (const rr of [0.14, 0.26])
      svg('path', { d: `M${x - rr},${y + 0.14} a${rr},${rr * 0.45} 0 0 0 ${rr * 2},0`, fill: 'none', stroke: 'rgba(220,255,245,.45)', 'stroke-width': 0.025 }, g);
    if (k === 'heal' || k === 'cleanse') svg('circle', { cx: x - 0.12, cy: y - 0.14, r: 0.1, fill: 'rgba(255,255,255,.5)' }, g);
    if (enemy) svg('circle', { cx: x, cy: y, r: r + 0.025, fill: 'none', stroke: '#d4402f', 'stroke-width': 0.05 }, g);
    else svg('circle', { class: 'ally-ring', cx: x, cy: y, r: r + 0.03, fill: 'none', stroke: '#f4dc8c', 'stroke-width': 0.045 }, g);

    if (k !== 'coin' && kind(k).kanji) {
      const t = svg('text', { class: 'stone-mark', x, y: y + 0.12, fill: INK[k] ?? '#f6f1e6' }, parent);
      t.textContent = kind(k).kanji;
    }
    svg('ellipse', { cx: x - 0.1, cy: y - 0.15, rx: 0.26, ry: 0.19, fill: 'url(#stone-gloss)', 'pointer-events': 'none' }, parent);
    // a polished stone: a shimmering ring (shiny) or a gold one, with a small mark
    if (edition) {
      svg('circle', { class: `edition-ring ${edition}`, cx: x, cy: y, r: r + 0.07, fill: 'none', 'stroke-width': 0.06 }, parent);
      const mark = svg('text', { class: `edition-mark ${edition}`, x: x + 0.3, y: y - 0.28 }, parent);
      mark.textContent = edition === 'gold' ? '金' : '光';
    }
    // what an enemy will do, on a little tag under it, so you can read the board at a glance
    if (intent && enemy && kind(k).intent) {
      const label = kind(k).intent;
      const w = 0.09 * label.length + 0.14;
      svg('rect', { class: 'intent-tag', x: x - w / 2, y: y + 0.36, width: w, height: 0.2, rx: 0.06 }, parent);
      const t = svg('text', { class: 'intent-text', x, y: y + 0.465 }, parent);
      t.textContent = label;
    }
  }

  function stoneIcon(k, edition = null) {
    const icon = svg('svg', { viewBox: '-0.56 -0.56 1.12 1.12', class: 'stone-icon', 'aria-hidden': 'true' });
    drawStone(icon, k, 0, 0, edition);
    return icon;
  }

  // ---------------------------------------------------------------- the board

  const layers = {};

  function drawBoard() {
    const n = field().size;
    const pad = 0.6;
    el.board.replaceChildren();
    el.board.setAttribute('viewBox', `${-pad} ${-pad} ${n - 1 + pad * 2} ${n - 1 + pad * 2}`);
    const grid = svg('g', {}, el.board);
    for (let i = 0; i < n; i++) {
      svg('line', { class: 'grid-line', x1: 0, y1: i, x2: n - 1, y2: i }, grid);
      svg('line', { class: 'grid-line', x1: i, y1: 0, x2: i, y2: n - 1 }, grid);
    }
    layers.points = svg('g', {}, el.board);
    layers.trail = svg('g', {}, el.board);
    layers.stones = svg('g', {}, el.board);
    layers.here = svg('g', {}, el.board);
    layers.preview = svg('g', { class: 'previews' }, el.board);
    layers.fx = svg('g', {}, el.board);
    // the damage of the path so far, counting up like a score
    layers.tally = svg('text', { class: 'tally', x: (n - 1) / 2, y: -0.36 }, el.board);
    setTally(pathDamage);
  }

  let pathDamage = 0;
  let polishing = null;
  /** The wares are laid out on the counter one by one (on a visit and a reroll). */
  function deal() {
    el.offers.classList.add('shuffle');
    setTimeout(() => el.offers.classList.remove('shuffle'), 1200);
  } // the polisher's offer chosen, waiting for a stone

  /** The noren curtain over the teahouse door, with paper lanterns either side. */
  function drawNoren() {
    if (el.noren.childElementCount) return;
    const rod = svg('rect', { class: 'noren-rod', x: 40, y: 4, width: 320, height: 6, rx: 3 }, el.noren);
    void rod;
    const letters = ['', '茶', '屋', ''];
    for (let i = 0; i < 4; i++) {
      const g = svg('g', { class: `noren-panel p${i}` }, el.noren);
      svg('path', { class: 'noren-cloth', d: `M${52 + i * 74},8 h70 v66 q-35 8 -70 0z` }, g);
      if (letters[i]) {
        const t = svg('text', { class: 'noren-letter', x: 87 + i * 74, y: 52 }, g);
        t.textContent = letters[i];
      }
    }
    for (const x of [22, 378]) {
      const g = svg('g', { class: 'lantern' }, el.noren);
      svg('line', { x1: x, y1: 0, x2: x, y2: 14, class: 'lantern-cord' }, g);
      svg('ellipse', { class: 'lantern-glow', cx: x, cy: 44, rx: 26, ry: 32 }, g);
      svg('ellipse', { class: 'lantern-body', cx: x, cy: 44, rx: 15, ry: 28 }, g);
      for (const dy of [-16, -6, 4, 14]) svg('line', { class: 'lantern-rib', x1: x - Math.sqrt(1 - (dy / 28) ** 2) * 15, y1: 44 + dy, x2: x + Math.sqrt(1 - (dy / 28) ** 2) * 15, y2: 44 + dy }, g);
      svg('rect', { class: 'lantern-cap', x: x - 8, y: 14, width: 16, height: 4, rx: 1 }, g);
      svg('rect', { class: 'lantern-cap', x: x - 8, y: 70, width: 16, height: 4, rx: 1 }, g);
    }
  }
  function setTally(n, bump) {
    if (!layers.tally) return;
    layers.tally.textContent = n > 0 ? `${fmt(n)} damage this path` : '';
    layers.tally.classList.toggle('hot', n >= field().maxHealth);
    if (bump) {
      layers.tally.classList.remove('bump');
      void layers.tally.getBBox();
      layers.tally.classList.add('bump');
    }
  }

  /** A hit: a star of light at the stone, bigger for bigger hits; red when it's you who's hurt. */
  function impact(e, who, amount) {
    if (!layers.fx || /^(Poison|Burn)/.test(e.label ?? '')) return;
    const size = Math.min(0.32 + Math.log10(amount + 1) * 0.22, 0.95);
    const points = [];
    for (let i = 0; i < 16; i++) {
      const t = (i / 16) * Math.PI * 2 + 0.2;
      const r = i % 2 ? size * 0.38 : size;
      points.push(`${(e.x + Math.cos(t) * r).toFixed(3)},${(e.y + Math.sin(t) * r).toFixed(3)}`);
    }
    const star = svg('polygon', { class: `impact ${who}`, points: points.join(' ') }, layers.fx);
    star.addEventListener('animationend', () => star.remove());
    if (who === 'foe' && amount >= 5) {
      // a slash across the stone
      const slash = svg('line', { class: 'slash', x1: e.x - size, y1: e.y + size * 0.7, x2: e.x + size, y2: e.y - size * 0.7 }, layers.fx);
      slash.addEventListener('animationend', () => slash.remove());
    }
  }

  /** A red flash around the screen when you get hurt. */
  let vignette = null;
  function hurtFlash(amount) {
    if (!vignette) { vignette = document.createElement('div'); vignette.className = 'hurt-vignette'; document.body.appendChild(vignette); }
    vignette.style.setProperty('--hurt', Math.min(0.25 + amount / 20, 0.85).toFixed(2));
    vignette.classList.remove('on');
    void vignette.offsetWidth;
    vignette.classList.add('on');
  }

  /** A ring and a few shards where a stone was picked up, in its colours. */
  function burst(x, y, k) {
    const [light, mid] = LOOK[k] ?? ['#fff', '#888'];
    const g = svg('g', { class: 'burst' }, layers.fx);
    svg('circle', { class: 'burst-ring', cx: x, cy: y, r: 0.42, fill: 'none', stroke: mid, 'stroke-width': 0.08 }, g);
    for (let i = 0; i < 7; i++) {
      const t = (i / 7) * Math.PI * 2 + Math.random() * 0.5;
      const d = 0.55 + Math.random() * 0.25;
      const shard = svg('circle', { class: 'shard', cx: x, cy: y, r: 0.05 + Math.random() * 0.04, fill: i % 2 ? light : mid }, g);
      shard.style.setProperty('--dx', `${Math.cos(t) * d}px`);
      shard.style.setProperty('--dy', `${Math.sin(t) * d}px`);
    }
    setTimeout(() => g.remove(), 700);
  }

  function update() {
    const stones = stonesNow();
    const path = moves();
    const targets = new Set(walking ? reachable(stones, path) : []);

    // empty points to place on
    layers.points.replaceChildren();
    if (!walking && selected !== null) {
      const n = field().size;
      for (let y = 0; y < n; y++)
        for (let x = 0; x < n; x++)
          if (!stones.has(key(x, y))) {
            const g = svg('g', { class: 'point', 'data-key': key(x, y) }, layers.points);
            svg('rect', { x: x - 0.5, y: y - 0.5, width: 1, height: 1 }, g);
            svg('circle', { cx: x, cy: y, r: 0.12 }, g);
          }
    }

    layers.stones.replaceChildren();
    for (const [k, p] of stones) {
      const [x, y] = k.split(',').map(Number);
      const cls = ['stone', p.kind, p.enemy ? 'enemy' : 'mine'];
      if (targets.has(k)) cls.push('target');
      else if (walking && path.length) cls.push('blocked');
      const g = svg('g', { class: cls.join(' '), 'data-key': k, 'data-tip': `stone:${k}`, role: 'button', 'aria-label': `${kind(p.kind).name}, column ${x + 1}, row ${y + 1}` }, layers.stones);
      svg('circle', { class: 'target-ring', cx: x, cy: y, r: 0.52 }, g);
      drawStone(g, p.kind, x, y, p.edition, !walking);
    }
    el.board.classList.toggle('started', walking && path.length > 0);
    el.board.classList.toggle('show-targets', walking);
    el.board.classList.toggle('arranging', !walking);

    layers.trail.replaceChildren();
    layers.here.replaceChildren();
    if (path.length > 1) svg('polyline', { class: 'trail', points: path.map((m) => `${m.x},${m.y}`).join(' ') }, layers.trail);
    for (const m of path.slice(0, -1)) svg('circle', { class: 'trail-dot', cx: m.x, cy: m.y, r: 0.07 }, layers.trail);
    const at = path[path.length - 1];
    if (at) {
      svg('circle', { class: 'here-pulse', cx: at.x, cy: at.y, r: 0.34 }, layers.here);
      svg('circle', { class: 'here', cx: at.x, cy: at.y, r: 0.2 }, layers.here);
    }

    // your stones not on the board
    el.hand.replaceChildren();
    for (const s of field().hand) {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = `hand-stone ${s.kind}${selected === s.id ? ' selected' : ''}`;
      b.disabled = walking || busy;
      b.dataset.tip = `hand:${s.id}`;
      b.setAttribute('aria-label', `${kind(s.kind).name}`);
      const name = document.createElement('span');
      name.className = 'hand-name';
      name.textContent = kind(s.kind).name.replace(' stone', '');
      const what = document.createElement('span');
      what.className = 'hand-what';
      what.textContent = SHORT[s.kind]?.() ?? '';
      b.append(stoneIcon(s.kind, s.edition), name, what);
      b.addEventListener('click', () => {
        selected = selected === s.id ? null : s.id;
        say(selected === null ? '' : 'Tap an empty point to place it.');
        update();
      });
      el.hand.appendChild(b);
    }
    if (field().hand.length === 0) {
      const none = document.createElement('span');
      none.className = 'hand-empty';
      none.textContent = field().inBag ? 'all on the board' : 'all on the board, and the bag is empty';
      el.hand.appendChild(none);
    }
    el.handWrap.classList.toggle('walking', walking);
    el.handLabel.textContent = `Your hand · ${field().inBag} left in the bag`;

    const placed = field().pieces.filter((p) => !p.enemy).length;
    el.walk.textContent = walking ? (path.length ? 'Give up this path' : 'Back to placing') : 'Walk';
    el.walk.classList.toggle('btn-primary', !walking);
    el.walk.disabled = busy;
    el.clear.hidden = walking;
    el.clear.disabled = busy || placed === 0;
    el.redraw.hidden = walking;
    el.redraw.textContent = `Redraw · ${field().redraws}`;
    el.redraw.disabled = busy || field().redraws === 0 || field().hand.length === 0 || field().inBag === 0;

    if (walking) previewTargets(targets); else if (layers.preview) { previewKey = ''; layers.preview.replaceChildren(); }

    // can one path still pick up everything? Said plainly, so nobody walks into a dead end
    const can = clearable(stones, path);
    const check = $('pathCheck');
    check.className = `path-check ${can === false ? 'bad' : can ? 'good' : ''}`;
    check.textContent = can === null ? ''
      : walking
        ? (path.length && stones.size ? (can ? 'A way through everything is still open.' : 'No way left to pick up every stone from here.') : '')
        : (can ? 'One path can pick up every stone.' : 'No path can pick up every stone yet. Move or add stones.');

    renderHud();
    renderCharms();
  }

  // ---------------------------------------------------------------- what the next stone would do
  //
  // While walking, every stone you can pick up next shows what it would do: the damage to the
  // board, and what it costs you. Worked out on the server, exactly as the real step would go.

  let previewKey = '';
  let previews = new Map();
  async function previewTargets(targets) {
    const k = `${run.board}|${JSON.stringify(field().path?.moves ?? [])}|${[...targets].join(';')}`;
    if (k === previewKey) return drawPreviews();
    previewKey = k;
    previews = new Map();
    drawPreviews();
    for (const t of targets) {
      const [x, y] = t.split(',').map(Number);
      try {
        const r = await call('/preview', { path: [[x, y]] });
        if (previewKey !== k) return;
        previews.set(t, r);
        drawPreviews();
      } catch { /* no preview then */ }
    }
  }

  function drawPreviews() {
    if (!layers.preview) return;
    layers.preview.replaceChildren();
    if (!walking || busy) return;
    for (const [t, r] of previews) {
      const [x, y] = t.split(',').map(Number);
      const parts = [];
      if (r.ended === 'won') parts.push('beats it!');
      else if (r.damage > 0) parts.push(`−${fmt(r.damage)}`);
      if (r.hurt > 0) parts.push(`you −${r.hurt}`);
      else if (r.hurt < 0) parts.push(`you +${-r.hurt}`);
      if (!parts.length) continue;
      const text = parts.join(' · ');
      const w = 0.085 * text.length + 0.16;
      const g = svg('g', { class: `preview${r.ended === 'won' ? ' win' : r.ended === 'lost' ? ' lose' : ''}` }, layers.preview);
      const top = y - 0.78 < -0.5 ? y + 0.5 : y - 0.78;
      const cx = Math.min(Math.max(x, w / 2 - 0.5), field().size - 0.5 - w / 2);
      svg('rect', { x: cx - w / 2, y: top, width: w, height: 0.24, rx: 0.08 }, g);
      const label = svg('text', { x: cx, y: top + 0.125 }, g);
      label.textContent = text;
    }
  }

  /** Whether some path can still pick up every stone: true, false, or null if it's too much to work out. */
  function clearable(stones, path) {
    let budget = 200000;
    const left = new Map(stones);
    const trail = path.slice();
    function go() {
      if (left.size === 0) return true;
      if (--budget < 0) return null;
      for (const k of reachable(left, trail)) {
        const p = left.get(k);
        const [x, y] = k.split(',').map(Number);
        left.delete(k);
        trail.push({ x, y });
        const r = go();
        trail.pop();
        left.set(k, p);
        if (r !== false) return r;
      }
      return false;
    }
    return left.size ? go() : null;
  }

  // ---------------------------------------------------------------- health, armour, poison, burn

  function renderHud(override) {
    const p = field().path;
    const s = override ?? {
      health: run.health, maxHealth: run.maxHealth,
      armour: p?.armour ?? (has('shell') ? 4 : 0), poison: p?.poison ?? 0, burn: p?.burn ?? 0,
      boardHealth: p?.boardHealth ?? field().maxHealth, boardMax: field().maxHealth,
      boardArmour: p?.boardArmour ?? 0, boardPoison: p?.boardPoison ?? 0, boardBurn: p?.boardBurn ?? 0,
    };
    el.youBar.style.width = `${Math.max(0, (s.health / s.maxHealth) * 100)}%`;
    // the ghost lags behind the bar, so you see the chunk you just lost
    $('youGhost').style.width = el.youBar.style.width;
    $('boardGhost').style.width = `${Math.max(0, (s.boardHealth / s.boardMax) * 100)}%`;
    el.youText.textContent = `${fmt(Math.max(0, s.health))} / ${fmt(s.maxHealth)}`;
    el.boardBar.style.width = `${Math.max(0, (s.boardHealth / s.boardMax) * 100)}%`;
    el.boardText.textContent = `${fmt(Math.max(0, s.boardHealth))} / ${fmt(s.boardMax)}`;
    badges(el.youBadges, 'you', s.armour, s.poison, s.burn);
    badges(el.boardBadges, 'board', s.boardArmour, s.boardPoison, s.boardBurn);
    effects(el.hudYou, s.armour, s.poison, s.burn);
    effects(el.hudBoard, s.boardArmour, s.boardPoison, s.boardBurn);
    effects(el.board, s.boardArmour, s.boardPoison, s.boardBurn);
    document.body.classList.toggle('you-burning', s.burn > 0);
    document.body.classList.toggle('you-poisoned', s.poison > 0);
  }

  /** Flames while burning, a green glow with bubbles while poisoned, a steel sheen with armour. */
  function effects(node, armour, poison, burn) {
    node.classList.toggle('burning', burn > 0);
    node.classList.toggle('poisoned', poison > 0);
    node.classList.toggle('armoured', armour > 0);
    node.style.setProperty('--heat', Math.min(burn, 20));
  }

  /** A short flash in the colour of what just ticked. */
  function flash(node, what) {
    node.classList.remove('flash-burn', 'flash-poison');
    void node.getBoundingClientRect();
    node.classList.add(`flash-${what}`);
    setTimeout(() => node.classList.remove(`flash-${what}`), 500);
  }

  function badges(node, who, armour, poison, burn) {
    node.replaceChildren();
    for (const [name, value, mark] of [['armour', armour, '鎧'], ['poison', poison, '毒'], ['burn', burn, '火']]) {
      if (!value) continue;
      const b = document.createElement('span');
      b.className = `badge ${name}`;
      b.dataset.tip = `${who}-${name}`;
      const m = document.createElement('span');
      m.lang = 'ja';
      m.textContent = mark;
      b.append(m, ` ${fmt(value)}`);
      node.appendChild(b);
    }
  }

  // ---------------------------------------------------------------- placing and walking

  // a tap on the next stone while the last step is still playing out waits its turn, not lost
  let queued = null;
  async function tapPoint(x, y) {
    if (busy && walking) { queued = { x, y }; return; }
    if (busy || run.phase !== 'board') return;
    const stones = stonesNow();
    const k = key(x, y);
    const p = stones.get(k);

    if (!walking) {
      if (!p && selected !== null) {
        const stone = selected;
        selected = null;
        sound.place();
        return act('/place', { stone, x, y }, 'Place more, or press Walk when you’re ready.');
      }
      if (p && !p.enemy) { sound.place(); return act('/take', { x, y }, 'Back in your hand.'); }
      if (p && p.enemy) return say(`${kind(p.kind).name}: ${kind(p.kind).text} Your path has to pick it up too.`);
      return say(field().hand.length ? 'Choose one of your stones below, then tap an empty point.' : '');
    }

    if (!p) return;
    if (!reachable(stones, moves()).includes(k)) { shake(k); return say(explain(x, y)); }
    await step(x, y);
    if (queued) {
      const next = queued;
      queued = null;
      if (walking && run.phase === 'board') await tapPoint(next.x, next.y);
    }
  }

  function explain(x, y) {
    const path = moves();
    const at = path[path.length - 1];
    if (x !== at.x && y !== at.y) return 'Only up, down, left or right.';
    const before = path[path.length - 2];
    if (before && Math.sign(x - at.x) === -Math.sign(at.x - before.x) && Math.sign(y - at.y) === -Math.sign(at.y - before.y)) return 'You can’t turn back.';
    return 'Only the first stone in a line can be picked up.';
  }

  async function step(x, y) {
    busy = true;
    // what the HUD showed before this step, to count from
    const before = hudState();
    const picked = stonesNow().get(key(x, y))?.kind;
    if (moves().length === 0) { pathDamage = 0; setTally(0); }
    try {
      const { result, run: next } = await call('/step', { x, y });
      sound.pick(moves().length + 1, picked);
      if (picked) burst(x, y, picked);
      // show the stone gone and the path grown, then what it did
      const prevRun = run;
      run = next;
      if (result.ended) {
        // the path is over on the server: draw this last step from what was there before
        run = { ...prevRun, health: next.health, field: { ...prevRun.field, path: { ...(prevRun.field.path ?? {}), moves: [...(prevRun.field.path?.moves ?? []), [x, y]] } } };
      }
      update();
      renderHud(before);
      await playEvents(result.events, before);
      run = next;
      busy = false;
      await ended(result.ended);
    } catch (e) {
      busy = false;
      say(e.message);
      update();
    }
  }

  function hudState() {
    const p = field().path;
    return {
      health: run.health, maxHealth: run.maxHealth,
      armour: p?.armour ?? (has('shell') ? 4 : 0), poison: p?.poison ?? 0, burn: p?.burn ?? 0,
      boardHealth: p?.boardHealth ?? field().maxHealth, boardMax: field().maxHealth,
      boardArmour: p?.boardArmour ?? (field().master?.name === 'Iron Skin' ? 15 : 0), boardPoison: p?.boardPoison ?? 0, boardBurn: p?.boardBurn ?? 0,
    };
  }

  /** Plays what a step did, one thing at a time, counting the HUD along. */
  async function playEvents(events, s) {
    s = { ...s };
    // a step that does a lot of damage gets a moment of its own at the end
    const total = events.filter((e) => e.kind === 'damage').reduce((sum, e) => sum + e.amount, 0);
    for (const e of events) {
      switch (e.kind) {
        case 'damage': pathDamage += e.amount; setTally(pathDamage, true); if (e.amount > 0) impact(e, 'foe', e.amount); s.boardHealth -= e.amount; if (e.label?.includes('blocked')) s.boardArmour = Math.max(0, s.boardArmour - Number(e.label.match(/(\d+) blocked/)?.[1] ?? 0)); hit(el.hudBoard); break;
        case 'board-armour': s.boardArmour += e.amount; break;
        case 'board-heal': s.boardHealth += e.amount; break;
        case 'board-poison': s.boardPoison += e.amount; break;
        case 'board-burn': s.boardBurn += e.amount; break;
        case 'hurt': if (e.amount > 0) { impact(e, 'you', e.amount); hurtFlash(e.amount); } s.health -= e.amount; if (e.label?.includes('blocked')) s.armour = Math.max(0, s.armour - Number(e.label.match(/(\d+) blocked/)?.[1] ?? 0)); if (e.amount > 0) hit(el.hudYou); break;
        case 'armour': s.armour += e.amount; break;
        case 'heal': s.health += e.amount; break;
        case 'poison': s.poison += e.amount; break;
        case 'burn': s.burn += e.amount; break;
        case 'cleanse': s.poison = 0; s.burn = 0; break;
        case 'board-cleanse': s.boardPoison = 0; s.boardBurn = 0; break;
        case 'turn': case 'mirror': bigPop(`×${e.amount}`, true, e); break;
      }
      if (e.label && !e.label.includes('blocked')) fireCharm(e.label);
      const ticked = e.label?.startsWith('Poison') ? 'poison' : e.label?.startsWith('Burn') ? 'burn' : null;
      if (ticked) flash(e.kind === 'damage' ? el.board : el.hudYou, ticked);
      pop(e);
      renderHud(s);
      sound.event(e.kind);
      await sleep(e.label === 'Poison' || e.label === 'Burn' ? 220 : e.kind === 'turn' ? 420 : 300);
    }
    if (total >= 15) {
      // the bigger the hit, the bigger the moment: a number, a quake, and past 100 a golden flash
      const huge = total >= 100;
      bigPop(total >= 1000 ? `${fmt(total)}!!` : `${fmt(total)}!`, total >= 40, huge ? null : events[0], huge ? 'huge' : '');
      el.board.classList.remove('quake', 'quake-small', 'quake-huge', 'gold');
      void el.board.getBoundingClientRect();
      el.board.classList.add(huge ? 'quake-huge' : total >= 40 ? 'quake' : 'quake-small');
      if (huge) el.board.classList.add('gold');
      setTimeout(() => el.board.classList.remove('quake', 'quake-small', 'quake-huge', 'gold'), 900);
      sound.boom(total);
      await sleep(huge ? 900 : 500);
    }
  }

  const POP = {
    damage: (e) => [`−${e.amount}`, 'foe'],
    'board-armour': (e) => [`+${e.amount} armour`, 'foe-good'],
    'board-heal': (e) => [`+${e.amount} health`, 'foe-good'],
    'board-poison': (e) => [`+${e.amount} poison`, 'poison'],
    'board-burn': (e) => [`+${e.amount} burn`, 'burn'],
    hurt: (e) => [`−${e.amount} you`, 'you-hurt'],
    armour: (e) => [`+${e.amount} armour`, 'you-good'],
    heal: (e) => [`+${e.amount} health`, 'you-good'],
    poison: (e) => [`+${e.amount} poison on you`, 'poison'],
    burn: (e) => [`+${e.amount} burn on you`, 'burn'],
    cleanse: () => ['cleansed', 'you-good'],
    'board-cleanse': () => ['washed clean', 'foe-good'],
    web: () => ['webbed!', 'web'],
    turn: () => ['', 'none'],
    coins: (e) => [`+${e.amount} 文`, 'coins'],
    none: (e) => [e.label ?? '', 'none'],
  };

  // a few spots around the stone, so several things from one step don't pile up
  let popTurn = 0;
  function pop(e) {
    if (e.kind === 'turn' || e.kind === 'mirror') return; // shown big instead
    const [text, cls] = (POP[e.kind] ?? POP.none)(e);
    const offsets = [[0, -0.42], [0, 0.56], [0.1, -0.7], [-0.1, 0.84]];
    const [dx, dy] = offsets[popTurn++ % offsets.length];
    // near an edge, the text grows inwards so it stays on the board
    const n = field().size;
    const anchor = e.x < 1 ? 'start' : e.x > n - 2 ? 'end' : 'middle';
    const x = e.x + dx + (anchor === 'start' ? -0.35 : anchor === 'end' ? 0.35 : 0);
    const t = svg('text', { class: `pop ${cls}`, x, y: e.y + dy, 'text-anchor': anchor }, layers.fx);
    const label = e.label && e.kind !== 'none'
      ? ` ${e.label.replace(/,? ?(\d+) blocked by (your )?armour/, ' ($1 blocked)').trim()}`
      : '';
    t.textContent = `${text}${label}`;
    t.addEventListener('animationend', () => t.remove());
  }

  function hit(node) {
    node.classList.remove('hit');
    void node.offsetWidth;
    node.classList.add('hit');
  }

  function fireCharm(name) {
    const i = run.charms.findIndex((c) => c.name === name);
    const node = i >= 0 ? el.charms.children[i] : null;
    if (!node) return;
    node.classList.remove('fire');
    void node.offsetWidth;
    node.classList.add('fire');
  }

  async function ended(how) {
    if (!how) return update();
    if (how === 'won') {
      sound.win();
      bigPop('Beaten!', true);
      await sleep(1100);
      walking = false;
      return render();
    }
    if (how === 'lost') { await sleep(700); return render(); }
    walking = false;
    render();
    say(how === 'stuck'
      ? 'Stuck: not every stone was picked up. Your wounds stay, and the enemies grow angrier. Change your stones and try again.'
      : 'The board survives: its health isn’t at 0. Your wounds stay, and the enemies grow angrier. Try a stronger setup.');
  }

  /** A big number or word over the board: in the middle, or over a stone. */
  function bigPop(text, loud, at, extra = '') {
    const n = field().size;
    const [x, y] = at ? [Math.min(Math.max(at.x, 0.6), n - 1.6), Math.max(at.y - 0.2, 0.5)] : [(n - 1) / 2, (n - 1) / 2];
    const t = svg('text', { class: `big-pop${loud ? ' clear' : ''}${at ? ' small' : ''}${extra ? ` ${extra}` : ''}`, x, y }, layers.fx);
    t.textContent = text;
    t.addEventListener('animationend', () => t.remove());
  }

  function shake(k) {
    const node = layers.stones.querySelector(`[data-key="${k}"]`);
    if (!node) return;
    node.classList.remove('shake');
    void node.getBBox();
    node.classList.add('shake');
    sound.reject();
  }

  // ---------------------------------------------------------------- charms

  function renderCharms() {
    el.charms.replaceChildren();
    for (let i = 0; i < run.charmSlots; i++) {
      const c = run.charms[i];
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'item charm';
      if (!c) {
        b.classList.add('empty');
        b.dataset.tip = 'empty-charm';
        b.setAttribute('aria-label', 'Empty charm slot');
      } else {
        b.textContent = c.kanji;
        b.lang = 'ja';
        b.classList.add(c.tag);
        b.dataset.tip = `charm:${i}`;
        b.setAttribute('aria-label', `${c.name}: ${c.text}`);
      }
      b.addEventListener('click', () => tips.show(b));
      el.charms.appendChild(b);
    }
  }

  // ---------------------------------------------------------------- the teahouse

  function offerCard(o, button, onClick) {
    const card = document.createElement('div');
    card.className = `offer ${o.item.tag} offer-${o.kind}${o.sold ? ' sold' : ''}`;
    const head = document.createElement('div');
    head.className = 'offer-head';
    if (o.kind === 'stone') {
      // a stone sits in a little bowl
      const bowl = document.createElement('span');
      bowl.className = 'bowl';
      bowl.appendChild(stoneIcon(o.item.id, o.edition));
      head.appendChild(bowl);
    } else {
      const kanji = document.createElement('span');
      kanji.className = 'offer-kanji';
      kanji.lang = 'ja';
      kanji.textContent = o.item.kanji;
      head.appendChild(kanji);
    }
    const titles = document.createElement('div');
    const kindLine = document.createElement('div');
    kindLine.className = 'offer-kind';
    kindLine.textContent = o.kind === 'polish' ? 'polish' : o.kind === 'deal' ? 'a deal' : `${o.edition ? `${o.edition} ` : ''}${o.item.tag} ${o.kind}`;
    const name = document.createElement('div');
    name.className = 'offer-name';
    name.textContent = o.item.name;
    titles.append(kindLine, name);
    head.appendChild(titles);
    const text = document.createElement('p');
    text.className = 'offer-text';
    text.textContent = o.item.text;
    const b = document.createElement('button');
    b.type = 'button';
    b.className = 'btn';
    b.textContent = button.text;
    b.disabled = button.disabled;
    b.addEventListener('click', () => { if (!b.disabled) { card.classList.add('bought'); onClick(); } });
    card.append(head, text, b);
    return card;
  }

  function renderShop() {
    const shop = run.shop;
    el.reward.textContent = shop.reward ? `Board beaten: ${shop.reward}.` : '';
    el.restText.textContent = `Health ${run.health} / ${run.maxHealth}. A rest gives ${shop.restHealth} back.`;
    el.rest.textContent = `Rest · ${shop.restCost} 文`;
    el.rest.disabled = run.coins < shop.restCost || run.health >= run.maxHealth;

    el.gifts.replaceChildren(...shop.gifts.map((o) => offerCard(o,
      { text: o.sold ? 'Taken' : 'Take it', disabled: o.sold },
      () => shopAct('/gift', { slot: o.slot }))));
    el.gifts.classList.toggle('done', !!shop.gifts[0]?.sold);

    $('relicBox').hidden = !shop.relics.length;
    $('relics').replaceChildren(...shop.relics.map((o) => offerCard(o,
      { text: o.sold ? 'Taken' : run.charms.length >= run.charmSlots ? 'Charm slots full' : 'Take it', disabled: o.sold || run.charms.length >= run.charmSlots },
      () => { sound.chime(); shopAct('/relic', { slot: o.slot }); })));
    $('relics').classList.toggle('done', !!shop.relics[0]?.sold);

    // the merchants on offer, or the one you chose, with their wares on the counter
    drawNoren();
    const m = shop.merchant;
    el.merchantTitle.textContent = m ? 'At the stall' : `Who will you visit? Choose one of ${shop.merchants.length}.`;
    el.merchants.hidden = !!m;
    el.stall.hidden = !m;
    if (!m) {
      polishing = null;
      el.merchants.replaceChildren(...shop.merchants.map((mer) => {
        const b = document.createElement('button');
        b.type = 'button';
        b.className = `merchant m-${mer.id}`;
        const awning = document.createElement('span');
        awning.className = 'awning';
        const sign = document.createElement('span');
        sign.className = 'merchant-kanji';
        sign.lang = 'ja';
        sign.textContent = mer.kanji;
        const name = document.createElement('span');
        name.className = 'merchant-name';
        name.textContent = mer.name;
        const line = document.createElement('span');
        line.className = 'merchant-line';
        line.textContent = mer.line;
        b.append(awning, sign, name, line);
        b.addEventListener('click', () => { sound.bell(); deal(); shopAct('/visit', { id: mer.id }); });
        return b;
      }));
    } else {
      el.stall.className = `stall m-${m.id}`;
      el.stallSign.replaceChildren();
      const k = document.createElement('span');
      k.className = 'merchant-kanji';
      k.lang = 'ja';
      k.textContent = m.kanji;
      const t = document.createElement('span');
      const b = document.createElement('b');
      b.textContent = m.name;
      t.append(b, ` · ${m.line}`);
      el.stallSign.append(k, t);
      el.offers.replaceChildren(...shop.offers.map((o) => offerCard(o,
        o.kind === 'polish'
          ? { text: o.sold ? 'Done' : polishing === o.slot ? 'Now choose a stone below' : `Polish · ${o.price} 文`, disabled: o.sold || run.coins < o.price }
          : o.kind === 'deal'
            ? { text: o.sold ? 'Done' : o.price ? `Accept · ${o.price} 文` : 'Accept', disabled: o.sold || run.coins < o.price }
            : { text: o.sold ? 'Bought' : `Buy · ${o.price} 文`, disabled: o.sold || run.coins < o.price },
        () => {
          if (o.kind === 'polish') { polishing = o.slot; renderShop(); el.bagList.scrollIntoView({ behavior: 'smooth', block: 'center' }); return; }
          sound.coins();
          shopAct('/buy', { slot: o.slot });
        })));
      const canReroll = !['polisher', 'fortune', 'shrine', 'wanderer'].includes(m.id);
      el.reroll.hidden = !canReroll;
      el.reroll.textContent = `Reroll · ${shop.rerollCost} 文`;
      el.reroll.disabled = run.coins < shop.rerollCost;
    }
    if (shop.deal) el.shopNote.textContent = shop.deal;

    el.owned.replaceChildren();
    if (run.charms.length === 0) {
      const none = document.createElement('p');
      none.className = 'shop-hint';
      none.textContent = 'No charms yet.';
      el.owned.appendChild(none);
    }
    for (const c of run.charms) {
      const line = document.createElement('div');
      line.className = 'owned';
      const icon = document.createElement('span');
      icon.className = `item ${c.tag}`;
      icon.lang = 'ja';
      icon.textContent = c.kanji;
      const text = document.createElement('span');
      const b = document.createElement('b');
      b.textContent = c.name;
      text.append(b, ` · ${c.text}`);
      const sell = document.createElement('button');
      sell.type = 'button';
      sell.className = 'btn';
      sell.textContent = `Sell +${c.price} 文`;
      sell.addEventListener('click', () => shopAct('/sell', { id: c.id }));
      line.append(icon, text, sell);
      el.owned.appendChild(line);
    }

    el.bagTitle.textContent = `Your bag · ${run.bag.length} stones`;
    el.bagList.replaceChildren();
    const byKind = new Map();
    // polished stones get a line of their own
    for (const s of run.bag) { const g = `${s.kind}|${s.edition ?? ''}`; byKind.set(g, [...(byKind.get(g) ?? []), s]); }
    // while polishing, every stone is its own line, with a button to polish it
    if (polishing !== null) {
      for (const st of run.bag) {
        const line = document.createElement('div');
        line.className = 'bag-line polishing';
        line.appendChild(stoneIcon(st.kind, st.edition));
        const text = document.createElement('span');
        const b = document.createElement('b');
        b.textContent = kind(st.kind).name;
        text.append(b, st.edition ? ` · already ${st.edition}` : '');
        const go = document.createElement('button');
        go.type = 'button';
        go.className = 'btn btn-primary';
        go.textContent = 'Polish this one';
        go.disabled = !!st.edition && st.edition === shop.offers[polishing]?.item.id;
        go.addEventListener('click', () => { const slot = polishing; polishing = null; sound.chime(); shopAct('/buy', { slot, stone: st.id }); });
        line.append(text, go);
        el.bagList.appendChild(line);
      }
      $('btnContinue').textContent = run.board + 1 === run.boards ? 'On to the last board' : 'On to the next board';
      return;
    }
    for (const [group, list] of byKind) {
      const k = group.split('|')[0];
      const line = document.createElement('div');
      line.className = 'bag-line';
      line.appendChild(stoneIcon(k, list[0].edition));
      const text = document.createElement('span');
      const b = document.createElement('b');
      b.textContent = `${list.length} × ${list[0].edition ? `${list[0].edition} ` : ''}${kind(k).name}`;
      text.append(b, ` · ${kind(k).text}`);
      const out = document.createElement('button');
      out.type = 'button';
      out.className = 'btn';
      out.textContent = `Take one out · ${shop.removeCost} 文`;
      out.disabled = shop.removed || run.coins < shop.removeCost || run.bag.length <= shop.smallestBag;
      out.addEventListener('click', () => shopAct('/remove', { stone: list[0].id }));
      line.append(text, out);
      el.bagList.appendChild(line);
    }
    $('btnContinue').textContent = run.board + 1 === run.boards ? 'On to the last board' : 'On to the next board';
  }

  async function shopAct(path, body) {
    if (busy) return;
    busy = true;
    try {
      ({ run } = await call(path, body));
      el.shopNote.textContent = '';
      busy = false;
      render();
    } catch (e) {
      busy = false;
      el.shopNote.textContent = e.message;
    }
  }

  // ---------------------------------------------------------------- screens

  function showScreen(name) {
    for (const [k, node] of Object.entries(el.screens)) node.hidden = k !== name;
    if (name !== 'play') document.body.classList.remove('you-burning', 'you-poisoned');
    el.abandon.hidden = !(name === 'play' || name === 'shop');
  }

  function render() {
    tips.hide();
    el.coins.hidden = el.bag.hidden = !run;
    if (!run) { showScreen('start'); return renderStart(); }
    el.coins.textContent = fmt(run.coins);
    el.bag.textContent = `Bag ${run.bag.length}`;
    if (run.phase === 'shop') { showScreen('shop'); window.scrollTo(0, 0); renderShop(); return; }
    if (run.phase === 'won' || run.phase === 'lost') return renderEnd();

    const wasShowing = !el.screens.play.hidden;
    showScreen('play');
    if (!wasShowing) window.scrollTo(0, 0);
    const f = field();
    walking = !!f.path;
    el.where.textContent = `Board ${run.board} of ${run.boards}${f.master ? ' · Master' : ''}${run.heat ? ` · Heat ${run.heat}` : ''}${f.tries > 1 ? ` · try ${f.tries}, the enemies are angrier` : ''}`;
    el.master.hidden = !f.master;
    el.board.classList.toggle('master', !!f.master);
    if (f.master) {
      el.master.replaceChildren();
      const b = document.createElement('b');
      b.textContent = f.master.name;
      el.master.append(b, ` · ${f.master.text}`);
    }
    drawBoard();
    update();
    if (run.board === 1 && f.tries === 1 && !f.pieces.some((p) => !p.enemy))
      say(`Place your stones so one path can pick up everything, enemies included. ${tips.hover ? 'Hover over' : 'Hold your finger on'} anything to see what it does.`);
  }

  function renderEnd() {
    showScreen('end');
    window.scrollTo(0, 0);
    const won = run.phase === 'won';
    el.endSeal.textContent = won ? '京' : '終';
    el.endSeal.classList.toggle('lost', !won);
    el.endTitle.textContent = won ? 'You reached Kyoto' : 'The journey ends here';
    el.endText.textContent = won ? 'Every board beaten, every master too.' : `Your health ran out on board ${run.board}.`;
    const s = run.summary;
    el.stats.replaceChildren();
    for (const [label, value] of [['Boards beaten', s.boardsWon], ['Tries', s.tries], ['Beaten on the first try', s.firstTry],
      ['Health left', Math.max(0, run.health)], ['Stones in your bag', run.bag.length], ['Seed', run.seed]]) {
      const dt = document.createElement('dt');
      dt.textContent = label;
      const dd = document.createElement('dd');
      dd.textContent = value;
      el.stats.append(dt, dd);
    }
  }

  /** The start: who travels, at what heat, and how the last journeys went. */
  function renderStart() {
    if (!records) return;
    const box = $('travellers');
    box.replaceChildren(...records.travellers.map((t) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = `traveller${t.id === traveller ? ' chosen' : ''}${t.unlocked ? '' : ' locked'}`;
      b.disabled = !t.unlocked;
      const k = document.createElement('span');
      k.className = 'traveller-kanji';
      k.lang = 'ja';
      k.textContent = t.unlocked ? t.kanji : '？';
      const n = document.createElement('b');
      n.textContent = t.name;
      const d = document.createElement('span');
      d.textContent = t.unlocked ? t.text : `Locked. ${t.unlock}`;
      b.append(k, n, d);
      b.addEventListener('click', () => { traveller = t.id; sound.place(); renderStart(); });
      return b;
    }));
    $('heatRow').hidden = records.heatUnlocked === 0;
    $('heat').replaceChildren(...Array.from({ length: records.heatUnlocked + 1 }, (_, i) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = `heat-step${i === heat ? ' chosen' : ''}`;
      b.textContent = i === 0 ? 'None' : `${i}`;
      b.addEventListener('click', () => { heat = i; renderStart(); });
      return b;
    }));
    $('heatText').textContent = heat === 0
      ? 'Win a journey to turn up the heat.'
      : `Enemies hit as if ${heat} board${heat > 1 ? 's' : ''} further on, and boards have ${heat * 15}% more health.`;
    $('history').hidden = records.journeys === 0;
    $('historySum').textContent = `${records.journeys} journey${records.journeys === 1 ? '' : 's'}, ${records.wins} reached Kyoto. Furthest: ${records.bestBoard > 8 ? 'Kyoto' : `board ${records.bestBoard}`}.`;
    $('historyList').replaceChildren(...records.history.map((h) => {
      const li = document.createElement('li');
      li.className = h.won ? 'won' : '';
      li.textContent = `${h.traveller}${h.heat ? `, heat ${h.heat}` : ''}: ${h.won ? 'reached Kyoto' : `fell on board ${h.board}`}`;
      return li;
    }));
  }

  function say(text) { el.note.textContent = text; }

  async function act(path, body, done = '') {
    if (busy) return;
    busy = true;
    try {
      ({ run } = await call(path, body));
      busy = false;
      render();
      if (done) say(done);
    } catch (e) {
      busy = false;
      say(e.message);
      update();
    }
  }

  // ---------------------------------------------------------------- what everything does
  //
  // Anything with data-tip explains itself: hover with a mouse, or hold a finger on it.

  function tipFor(name) {
    const f = run?.field;
    const [what, arg] = name.split(':');
    const stoneTip = (k) => {
      const info = kind(k);
      let text = info.text;
      if (k === 'blade' && has('sharp')) text = '7 damage to the board (Sharp Edge).';
      return [`${info.name}${info.enemy ? ' (enemy)' : ''}`, info.enemy ? `${text} Your path has to pick it up.` : text];
    };
    switch (what) {
      case 'stone': { const p = stonesNow().get(arg); return p ? stoneTip(p.kind) : null; }
      case 'hand': { const s = f.hand.find((h) => h.id === Number(arg)); return s ? [stoneTip(s.kind)[0], `${stoneTip(s.kind)[1]} Tap it, then an empty point, to place it.`] : null; }
      case 'hand-label': return ['Your hand', `Up to ${f.handSize} stones drawn from your bag. Every stone you place has to be picked up by your path; the others just wait. ${f.inBag} still in the bag to draw.`];
      case 'redraw': return ['Redraw', `The stones in your hand that you haven’t placed go back, and new ones are drawn from your bag. ${f.redraws} left on this board.`];
      case 'you-health': return ['Your health', 'It carries over from board to board. Healing stones and resting in the teahouse bring it back. At 0 the journey ends.'];
      case 'board-health': return ['The board’s health', 'Bring it to 0, and pick up every stone in the same path, to beat the board. It’s full again on every try.'];
      case 'you-armour': return ['Your armour', 'Takes damage and burn before your health does. Poison goes straight past it. Lasts this path.'];
      case 'board-armour': return ['The board’s armour', 'Takes your damage and burn before the board’s health does. Poison goes straight past it.'];
      case 'you-poison': return ['Poison on you', 'You take this much every time a stone is picked up, for the rest of the path. Armour doesn’t help.'];
      case 'board-poison': return ['Poison on the board', 'The board takes this much every time a stone is picked up, for the rest of the path. Poison early is worth the most.'];
      case 'you-burn': return ['Burn on you', 'You take this much every time a stone is picked up. It grows when Embers come in a row, and dies down by 1 after other stones.'];
      case 'board-burn': return ['Burn on the board', 'The board takes this much every time a stone is picked up. It grows when you pick Fire in a row, and dies down by 1 after other stones.'];
      case 'walk': return walking
        ? ['Give up', 'Ends this path. The board is set up again as you placed it; the damage you took stays.']
        : ['Walk', 'Start walking: tap the stones one by one. A path that can’t pick up everything fails, and your wounds stay.'];
      case 'clear': return ['Clear my stones', 'Takes all your stones off the board, back into your hand.'];
      case 'bag': {
        const counts = new Map();
        for (const s of run.bag) counts.set(s.kind, (counts.get(s.kind) ?? 0) + 1);
        return ['Your bag', `${[...counts].map(([k, c]) => `${c} ${kind(k).name}`).join(', ')}. You draw a hand of ${run.field.handSize} from it on every board. Stones are never used up; the teahouse adds more.`];
      }
      case 'coins': return ['Coins (文)', 'Spend them in the teahouse. You get them for beating a board (more on the first try), from coin stones, and as interest: +1 for every 5 you hold (at most 5).'];
      case 'master': return [f?.master?.name ?? 'Master', `A master board, with a rule of its own: ${f?.master?.text ?? ''}`];
      case 'charm': { const c = run.charms[Number(arg)]; return c ? [c.name, `${c.text} Always on. Sells for ${c.price} 文.`] : null; }
      case 'empty-charm': return ['Empty charm slot', 'Charms change the rules while you hold them. Buy them in the teahouse.'];
      case 'reroll': return ['Reroll', 'New things for sale. Costs 1 more each time.'];
      default: return null;
    }
  }

  const tips = (() => {
    const box = document.createElement('div');
    box.className = 'tip';
    box.setAttribute('role', 'tooltip');
    box.hidden = true;
    document.body.appendChild(box);
    const hover = matchMedia('(hover: hover) and (pointer: fine)').matches;
    let hoverTimer = 0, pressTimer = 0, pressAt = null, swallowClick = false;

    function show(node) {
      const content = run && tipFor(node.dataset.tip);
      if (!content) return;
      const title = document.createElement('b');
      title.textContent = content[0];
      box.replaceChildren(title, document.createTextNode(content[1]));
      box.hidden = false;
      const r = node.getBoundingClientRect();
      const w = box.offsetWidth, h = box.offsetHeight;
      const left = Math.min(Math.max(8, r.left + r.width / 2 - w / 2), innerWidth - w - 8);
      const above = r.top - h - 10;
      box.style.left = `${left}px`;
      box.style.top = `${above >= 8 ? above : r.bottom + 10}px`;
    }
    const hide = () => { box.hidden = true; clearTimeout(hoverTimer); };

    document.addEventListener('pointerover', (e) => {
      if (e.pointerType !== 'mouse') return;
      const node = e.target.closest?.('[data-tip]');
      clearTimeout(hoverTimer);
      if (!node) return hide();
      hoverTimer = setTimeout(() => show(node), 250);
    });
    document.addEventListener('pointerdown', (e) => {
      hide();
      if (e.pointerType === 'mouse') return;
      const node = e.target.closest?.('[data-tip]');
      if (!node) return;
      pressAt = [e.clientX, e.clientY];
      pressTimer = setTimeout(() => { show(node); swallowClick = true; navigator.vibrate?.(8); }, 420);
    });
    const cancel = () => clearTimeout(pressTimer);
    document.addEventListener('pointerup', cancel);
    document.addEventListener('pointercancel', cancel);
    document.addEventListener('pointermove', (e) => {
      if (pressAt && Math.hypot(e.clientX - pressAt[0], e.clientY - pressAt[1]) > 10) cancel();
    });
    document.addEventListener('click', (e) => {
      if (!swallowClick) return;
      swallowClick = false;
      e.stopPropagation();
      e.preventDefault();
    }, true);
    document.addEventListener('contextmenu', (e) => { if (e.target.closest?.('[data-tip]')) e.preventDefault(); });
    addEventListener('scroll', hide, { passive: true });

    return { show, hide, hover };
  })();

  // ---------------------------------------------------------------- sound (made on the fly, like the game's)

  // Sounds, made on the fly: every kind of stone has its own, and a long path climbs in pitch.
  const sound = (() => {
    let ctx = null;
    let master = null;
    const on = () => localStorage.getItem('gh.sound') !== 'off';
    function audio() {
      if (!on()) return null;
      try {
        if (!ctx) {
          ctx = new (window.AudioContext || window.webkitAudioContext)();
          master = ctx.createGain();
          master.gain.value = 0.8;
          master.connect(ctx.destination);
        }
        if (ctx.state === 'suspended') ctx.resume();
        return ctx;
      } catch { return null; }
    }
    /** A tone that can glide: from freq to `to` over ms. */
    function tone(freq, ms, type = 'sine', gain = 0.06, to = null, delay = 0) {
      const c = audio();
      if (!c) return;
      const t0 = c.currentTime + delay / 1000;
      const o = c.createOscillator();
      const g = c.createGain();
      o.type = type;
      o.frequency.setValueAtTime(freq, t0);
      if (to) o.frequency.exponentialRampToValueAtTime(to, t0 + ms / 1000);
      g.gain.setValueAtTime(0.0001, t0);
      g.gain.exponentialRampToValueAtTime(gain, t0 + 0.008);
      g.gain.exponentialRampToValueAtTime(0.0001, t0 + ms / 1000);
      o.connect(g).connect(master);
      o.start(t0);
      o.stop(t0 + ms / 1000 + 0.02);
    }
    /** A burst of filtered noise: slashes, whooshes, booms. */
    function noise(ms, filter = 'bandpass', freq = 1200, gain = 0.08, to = null, delay = 0, q = 1) {
      const c = audio();
      if (!c) return;
      const t0 = c.currentTime + delay / 1000;
      const buffer = c.createBuffer(1, Math.ceil(c.sampleRate * ms / 1000), c.sampleRate);
      const data = buffer.getChannelData(0);
      for (let i = 0; i < data.length; i++) data[i] = Math.random() * 2 - 1;
      const src = c.createBufferSource();
      src.buffer = buffer;
      const f = c.createBiquadFilter();
      f.type = filter;
      f.Q.value = q;
      f.frequency.setValueAtTime(freq, t0);
      if (to) f.frequency.exponentialRampToValueAtTime(to, t0 + ms / 1000);
      const g = c.createGain();
      g.gain.setValueAtTime(gain, t0);
      g.gain.exponentialRampToValueAtTime(0.0001, t0 + ms / 1000);
      src.connect(f).connect(g).connect(master);
      src.start(t0);
    }
    const STONE = {
      blade: () => { noise(130, 'highpass', 2500, 0.09, 6000); tone(1800, 90, 'triangle', 0.02, 900); },
      armour: () => { tone(380, 160, 'square', 0.025, 360); tone(760, 120, 'triangle', 0.03, null, 10); noise(60, 'bandpass', 3000, 0.04); },
      guard: () => { tone(300, 180, 'square', 0.025, 280); noise(60, 'bandpass', 2500, 0.04); },
      venom: () => { for (let i = 0; i < 3; i++) tone(260 + Math.random() * 200, 70, 'sine', 0.05, 520 + Math.random() * 200, i * 55); },
      snake: () => { noise(260, 'highpass', 4000, 0.03, 7000); tone(200, 120, 'sine', 0.04, 140, 60); },
      fire: () => { noise(360, 'lowpass', 400, 0.1, 2400); },
      ember: () => { noise(320, 'lowpass', 300, 0.08, 1500); tone(120, 200, 'sawtooth', 0.02); },
      oil: () => { tone(180, 160, 'sine', 0.05, 90); noise(200, 'lowpass', 500, 0.05, 1800, 80); },
      heal: () => { tone(880, 260, 'sine', 0.04); tone(1320, 300, 'sine', 0.03, null, 70); },
      priest: () => { tone(660, 260, 'sine', 0.035); tone(990, 300, 'sine', 0.025, null, 70); },
      cleanse: () => { noise(240, 'bandpass', 3000, 0.05, 8000, 0, 3); tone(1200, 200, 'sine', 0.02); },
      kappa: () => { noise(260, 'bandpass', 900, 0.06, 2200, 0, 2); },
      lightning: () => { noise(90, 'highpass', 5000, 0.12); noise(420, 'lowpass', 900, 0.08, 120, 60); },
      bomb: () => { noise(520, 'lowpass', 900, 0.16, 60); tone(80, 380, 'sine', 0.08, 40); },
      thorn: () => { tone(1400, 50, 'square', 0.02); tone(1100, 50, 'square', 0.02, null, 45); },
      echo: () => { for (let i = 0; i < 3; i++) tone(700, 120, 'triangle', 0.04 / (i + 1), null, i * 110); },
      mirror: () => { tone(1600, 200, 'sine', 0.03, 2400); tone(2000, 220, 'sine', 0.02, 3000, 60); },
      whet: () => { noise(220, 'bandpass', 3500, 0.06, 5000, 0, 4); },
      wither: () => { tone(400, 400, 'sawtooth', 0.02, 120); },
      coin: () => { tone(2200, 80, 'square', 0.02); tone(2900, 120, 'square', 0.02, null, 60); },
      oni: () => { tone(110, 260, 'sawtooth', 0.06, 70); noise(160, 'lowpass', 600, 0.08); },
      spider: () => { for (let i = 0; i < 4; i++) tone(1800 - i * 200, 40, 'square', 0.012, null, i * 35); },
    };
    return {
      // picking a stone: its own sound, over a soft click that climbs as the path grows
      pick: (n, k) => { tone(420 + Math.min(n, 24) * 18, 60, 'triangle', 0.03); STONE[k]?.(); },
      place: () => { tone(300, 60, 'sine', 0.05); noise(40, 'bandpass', 1800, 0.03); },
      reject: () => tone(140, 120, 'square', 0.03),
      boom: (n) => {
        noise(600, 'lowpass', 1200, 0.14, 50);
        tone(90, 400, 'sine', 0.09, 40);
        if (n >= 40) tone(60, 600, 'square', 0.03, 30, 80);
        if (n >= 100) [523, 659, 784, 1046].forEach((f, i) => tone(f, 420, 'triangle', 0.04, null, 180 + i * 70)); // a fanfare
      },
      event: (k) => {
        if (k === 'hurt') { tone(150, 140, 'square', 0.035, 90); noise(90, 'lowpass', 500, 0.05); }
        else if (k === 'turn' || k === 'mirror') tone(520, 180, 'triangle', 0.04, 1040);
        else if (k === 'coins') tone(2400, 90, 'square', 0.015);
        else tone({ damage: 520, heal: 660, armour: 440 }[k] ?? 360, 60, 'triangle', 0.025);
      },
      win: () => { [523, 659, 784, 1046].forEach((f, i) => tone(f, 260, 'triangle', 0.05, null, i * 100)); },
      // the teahouse
      bell: () => { tone(1568, 900, 'sine', 0.04); tone(2350, 700, 'sine', 0.015, null, 5); },
      coins: () => { [2600, 3100, 2800].forEach((f, i) => tone(f, 110, 'square', 0.015, null, i * 70)); },
      chime: () => { [1046, 1318, 1568, 2093].forEach((f, i) => tone(f, 380, 'sine', 0.03, null, i * 80)); },
      pour: () => { noise(700, 'bandpass', 800, 0.04, 1600, 0, 2); },
      shuffle: () => { for (let i = 0; i < 5; i++) noise(50, 'highpass', 2500, 0.04, null, i * 60); },
    };
  })();

  // ---------------------------------------------------------------- start

  addGradients();
  el.board.addEventListener('click', (e) => {
    const node = e.target.closest('[data-key]');
    if (!node) return;
    const [x, y] = node.dataset.key.split(',').map(Number);
    tapPoint(x, y);
  });
  el.walk.addEventListener('click', async () => {
    if (busy) return;
    if (!walking) {
      walking = true;
      selected = null;
      say('Tap the stone to start on, then the next, and the next. Every stone has to be picked up.');
      return update();
    }
    if (!moves().length) { walking = false; say(''); return update(); }
    await act('/giveup', {}, 'Given up. Your wounds stay, and the enemies grow angrier. Change your stones and try again.');
  });
  el.redraw.addEventListener('click', () => { selected = null; act('/redraw', {}, 'New stones drawn.'); });
  el.clear.addEventListener('click', async () => {
    for (const p of field().pieces.filter((q) => !q.enemy)) {
      try { ({ run } = await call('/take', { x: p.x, y: p.y })); } catch { break; }
    }
    render();
  });
  $('btnBegin').addEventListener('click', async () => {
    try { ({ run, records } = await call('/start', { traveller, heat })); render(); } catch (e) { say(e.message); }
  });
  // after a journey: back to the start, to choose who travels next
  $('btnAgain').addEventListener('click', async () => {
    await call('/abandon', {});
    ({ run, records } = await call(''));
    render();
  });
  $('btnContinue').addEventListener('click', () => shopAct('/continue', {}));
  el.reroll.addEventListener('click', () => { sound.shuffle(); deal(); shopAct('/reroll', {}); });
  el.rest.addEventListener('click', () => { sound.pour(); shopAct('/rest', {}); });
  el.bag.addEventListener('click', () => tips.show(el.bag));
  el.abandon.addEventListener('click', async () => {
    if (!confirm('Abandon this journey?')) return;
    ({ run } = await call('/abandon', {}));
    render();
  });
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && selected !== null) { selected = null; say(''); update(); }
  });

  (async function boot() {
    try {
      ({ run, records } = await call(''));
    } catch (e) {
      el.screens.start.hidden = false;
      $('btnBegin').disabled = true;
      el.screens.start.querySelector('h1').textContent = e.message;
      return;
    }
    render();
  })();
})();
