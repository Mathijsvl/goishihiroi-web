// 道中 Dōchū, the roguelite (dev only).
//
// A board has pebbles and trouble stones on it. You place your own stones from your hand, then walk
// one path that picks them up, Goishi Hiroi style. Every stone adds chips or mult as it's picked up;
// the walk scores chips × mult, like a hand in Balatro. Reach the board's target within your walks.
//
// The server decides everything: placing, every step, the score, the teahouse. This page sends what
// you do and shows what happened; it mirrors the walking rules only to show where you can go.
// The look is its own: washi paper, sumi ink, woodblock colours, cards like hanafuda.
(function () {
  'use strict';

  const $ = (id) => document.getElementById(id);
  const NS = 'http://www.w3.org/2000/svg';
  const fmt = (n) => {
    if (!Number.isFinite(n)) return '∞';
    if (Math.abs(n) >= 1e12) return n.toExponential(2).replace('+', '');
    return Math.round(n).toLocaleString('en-US');
  };
  const fmtMult = (n) => (Number.isInteger(n) || Math.abs(n) >= 100 ? fmt(n) : n.toFixed(1));
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const key = (x, y) => `${x},${y}`;

  const el = {
    coins: $('coins'), bag: $('bag'),
    screens: { start: $('screenStart'), play: $('screenPlay'), shop: $('screenShop'), end: $('screenEnd') },
    where: $('where'), master: $('master'),
    target: $('target'), targetBar: $('targetBar'), targetGhost: $('targetGhost'), targetTotal: $('targetTotal'), walkPips: $('walkPips'),
    walkScore: $('walkScore'), chips: $('chips'), mult: $('mult'), walkBadges: $('walkBadges'),
    board: $('board'), note: $('note'), hand: $('hand'), handWrap: $('handWrap'),
    walk: $('btnWalk'), clear: $('btnClear'), redraw: $('btnRedraw'), handLabel: $('handLabel'),
    charms: $('charms'),
    reward: $('reward'),
    gifts: $('gifts'), offers: $('offers'), owned: $('owned'), bagList: $('bagList'),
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
  const kind = (k) => run.kinds[k] ?? { name: k, kanji: '', text: '', family: '', enemy: false };
  const has = (charm) => run?.charms.some((c) => c.id === charm);
  const level = (k) => run?.levels?.[k] ?? 0;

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

  // ---------------------------------------------------------------- stones, drawn like woodblock prints
  //
  // Flat colour, a sumi outline with a little brush wobble, a crescent of light, and the kanji.
  // Each family has its colour; the board's pebbles are plain white go stones.

  const COLOUR = {
    blade: '#51617a', whet: '#8b7a5e', thorn: '#55652f', bomb: '#2b2826', armour: '#6b7380',
    bloom: '#c0476e', spring: '#2f8fa6', lightning: '#e3aa1e',
    venom: '#55882a', wither: '#9a8442', fire: '#d9541e', oil: '#4e3a16',
    sprout: '#78a83a', gather: '#a68a4c', drum: '#8a3a2a', echo: '#6f62a8', mirror: '#aebdd2', coin: '#c99a3a',
    pebble: '#fbf7ec', oni: '#a3261a', snake: '#4f6a28', ember: '#c2410c', spider: '#3a2e48', kappa: '#2a8a72',
  };
  const DARK_INK = new Set(['lightning', 'mirror', 'pebble', 'coin', 'sprout', 'gather', 'wither', 'whet']);
  const FAMILY = {
    blade: ['刃', 'Blades'], poison: ['毒', 'Poison'], fire: ['火', 'Fire'], lightning: ['雷', 'Lightning'],
    mult: ['華', 'Mult'], garden: ['庭', 'Garden'], turns: ['曲', 'Turns'], tricks: ['奇', 'Tricks'], gold: ['金', 'Gold'], trouble: ['禍', 'Trouble'],
  };

  /** What a stone does, in a word or two, on its card in your hand. */
  const SHORT = {
    blade: () => `+${10 + 6 * level('blade') + (has('sharp') ? 6 : 0)} chips`,
    whet: () => 'Blades +6',
    thorn: () => `+${3 + 2 * level('thorn')} a stone`,
    bomb: () => '+8 a neighbour',
    armour: () => `+${5 + 8 * level('armour') + (has('bulwark') ? 20 : 0)}, blocks`,
    bloom: () => `+${3 + 2 * level('bloom')} mult`,
    spring: () => '×1.5 mult',
    lightning: () => `+${2 + level('lightning')} mult, doubles`,
    venom: () => `poison +${1 + (has('sac') ? 1 : 0) + level('venom')}`,
    wither: () => 'poison ×3 now',
    fire: () => `burn +${5 + (has('bellows') ? 3 : 0) + 3 * level('fire')}`,
    oil: () => 'burn ×2',
    sprout: (s) => `+${1 + (s?.growth ?? 0)} mult, grows`,
    gather: () => `+${8 + 4 * level('gather')} a pebble`,
    drum: () => `+${2 + level('drum')} mult a turn`,
    echo: () => 'fires the last',
    mirror: () => 'next fires 2×',
    coin: () => '+3, +2 文',
  };

  function addDefs() {
    const holder = svg('svg', { width: 0, height: 0, 'aria-hidden': 'true', class: 'run-defs' });
    const defs = svg('defs', {}, holder);
    // a little wobble, so lines look drawn with a brush
    const brush = svg('filter', { id: 'brush', x: '-10%', y: '-10%', width: '120%', height: '120%' }, defs);
    svg('feTurbulence', { type: 'fractalNoise', baseFrequency: '1.6', numOctaves: '2', seed: '7', result: 'n' }, brush);
    svg('feDisplacementMap', { in: 'SourceGraphic', in2: 'n', scale: '0.018', xChannelSelector: 'R', yChannelSelector: 'G' }, brush);
    const ink = svg('filter', { id: 'ink-bleed', x: '-20%', y: '-20%', width: '140%', height: '140%' }, defs);
    svg('feTurbulence', { type: 'fractalNoise', baseFrequency: '3', numOctaves: '1', seed: '3', result: 'n' }, ink);
    svg('feDisplacementMap', { in: 'SourceGraphic', in2: 'n', scale: '0.08' }, ink);
    document.body.prepend(holder);
  }

  function svg(name, attrs, parent) {
    const node = document.createElementNS(NS, name);
    for (const [k, v] of Object.entries(attrs)) node.setAttribute(k, v);
    if (parent) parent.appendChild(node);
    return node;
  }

  function drawStone(parent, k, x, y, edition = null, onBoard = false) {
    const info = kind(k);
    const trouble = info.family === 'trouble';
    const r = 0.4;
    if (trouble && onBoard) svg('circle', { class: 'menace', cx: x, cy: y, r: 0.5 }, parent);
    svg('ellipse', { class: 'shadow', cx: x + 0.05, cy: y + 0.07, rx: r, ry: r * 0.92 }, parent);
    svg('circle', { class: 'stone-body', cx: x, cy: y, r, fill: COLOUR[k] ?? '#888' }, parent);
    // a crescent of light, like the bokashi shading of a woodblock print
    svg('path', { class: 'stone-light', d: `M${x - r * 0.72},${y - r * 0.1} A${r * 0.8},${r * 0.8} 0 0 1 ${x + r * 0.1},${y - r * 0.72} A${r * 0.62},${r * 0.62} 0 0 0 ${x - r * 0.72},${y - r * 0.1}Z` }, parent);
    // and a soft shade on the far side, so it looks round
    svg('path', { class: 'stone-shade', d: `M${x + r * 0.95},${y - r * 0.3} A${r},${r} 0 0 1 ${x - r * 0.3},${y + r * 0.95} A${r * 1.1},${r * 1.1} 0 0 0 ${x + r * 0.95},${y - r * 0.3}Z` }, parent);
    svg('circle', { class: `stone-line${trouble ? ' trouble' : ''}`, cx: x, cy: y, r }, parent);
    if (info.kanji && k !== 'pebble') {
      const t = svg('text', { class: `stone-mark${DARK_INK.has(k) ? ' dark' : ''}`, x, y: y + 0.13 }, parent);
      t.textContent = info.kanji;
    }
    if (edition) {
      svg('circle', { class: `edition-ring ${edition}`, cx: x, cy: y, r: r + 0.08 }, parent);
      const mark = svg('text', { class: `edition-mark ${edition}`, x: x + 0.3, y: y - 0.3 }, parent);
      mark.textContent = edition === 'gold' ? '金' : '光';
    }
    // what a trouble stone will do, on a paper slip under it
    if (onBoard && trouble && info.intent) {
      const w = 0.085 * info.intent.length + 0.16;
      svg('rect', { class: 'intent-tag', x: x - w / 2, y: y + 0.36, width: w, height: 0.21, rx: 0.03 }, parent);
      const t = svg('text', { class: 'intent-text', x, y: y + 0.47 }, parent);
      t.textContent = info.intent;
    }
  }

  function stoneIcon(k, edition = null) {
    const icon = svg('svg', { viewBox: '-0.58 -0.58 1.16 1.16', class: 'stone-icon', 'aria-hidden': 'true' });
    drawStone(icon, k, 0, 0, edition);
    return icon;
  }

  /** A little tag saying which family something belongs to, for building. */
  function familyTag(family) {
    const tag = document.createElement('span');
    tag.className = `fam fam-${family}`;
    const [kanji, name] = FAMILY[family] ?? ['', family];
    tag.innerHTML = '';
    const k = document.createElement('i');
    k.lang = 'ja';
    k.textContent = kanji;
    tag.append(k, name);
    return tag;
  }

  // ---------------------------------------------------------------- the board

  const layers = {};

  function drawBoard() {
    const n = field().size;
    const pad = 0.62;
    el.board.replaceChildren();
    el.board.setAttribute('viewBox', `${-pad} ${-pad} ${n - 1 + pad * 2} ${n - 1 + pad * 2}`);
    const grid = svg('g', { class: 'grid', filter: 'url(#brush)' }, el.board);
    for (let i = 0; i < n; i++) {
      svg('line', { class: 'grid-line', x1: -0.04, y1: i, x2: n - 1 + 0.04, y2: i }, grid);
      svg('line', { class: 'grid-line', x1: i, y1: -0.04, x2: i, y2: n - 1 + 0.04 }, grid);
    }
    svg('rect', { class: 'grid-edge', x: -0.04, y: -0.04, width: n - 1 + 0.08, height: n - 1 + 0.08 }, grid);
    layers.points = svg('g', {}, el.board);
    layers.trail = svg('g', { filter: 'url(#brush)' }, el.board);
    layers.stones = svg('g', {}, el.board);
    layers.here = svg('g', {}, el.board);
    layers.preview = svg('g', { class: 'previews' }, el.board);
    layers.fx = svg('g', {}, el.board);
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
            svg('circle', { cx: x, cy: y, r: 0.11 }, g);
          }
    }

    layers.stones.replaceChildren();
    for (const [k, p] of stones) {
      const [x, y] = k.split(',').map(Number);
      const cls = ['stone', p.kind, p.enemy ? 'theirs' : 'mine'];
      if (targets.has(k)) cls.push('target');
      else if (walking && path.length) cls.push('blocked');
      const g = svg('g', { class: cls.join(' '), 'data-key': k, 'data-tip': `stone:${k}`, role: 'button', 'aria-label': `${kind(p.kind).name}, column ${x + 1}, row ${y + 1}` }, layers.stones);
      svg('circle', { class: 'target-ring', cx: x, cy: y, r: 0.52 }, g);
      drawStone(g, p.kind, x, y, p.edition, !walking || !path.length);
    }
    el.board.classList.toggle('walking', walking);
    el.board.classList.toggle('arranging', !walking);

    layers.trail.replaceChildren();
    layers.here.replaceChildren();
    if (path.length > 1) svg('polyline', { class: 'trail', points: path.map((m) => `${m.x},${m.y}`).join(' ') }, layers.trail);
    for (const m of path.slice(0, -1)) svg('circle', { class: 'trail-dot', cx: m.x, cy: m.y, r: 0.08 }, layers.trail);
    const at = path[path.length - 1];
    if (at) svg('circle', { class: 'here', cx: at.x, cy: at.y, r: 0.22 }, layers.here);

    // your hand: cards, like hanafuda
    el.hand.replaceChildren();
    for (const s of field().hand) {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = `card fam-${kind(s.kind).family}${selected === s.id ? ' selected' : ''}${s.edition ? ` ${s.edition}` : ''}`;
      b.disabled = walking || busy;
      b.dataset.tip = `hand:${s.id}`;
      b.setAttribute('aria-label', kind(s.kind).name);
      const name = document.createElement('span');
      name.className = 'card-name';
      name.textContent = kind(s.kind).name.replace(' stone', '');
      const what = document.createElement('span');
      what.className = 'card-what';
      what.textContent = SHORT[s.kind]?.(s) ?? '';
      b.append(stoneIcon(s.kind, s.edition), name, what);
      b.addEventListener('click', () => {
        if (busy || walking) return;
        selected = selected === s.id ? null : s.id;
        sound.place();
        say(selected === null ? '' : 'Now tap an empty point.');
        update();
      });
      el.hand.appendChild(b);
    }
    if (!field().hand.length) {
      const none = document.createElement('p');
      none.className = 'hand-empty';
      none.textContent = walking ? 'Walking…' : field().inBag ? 'All on the board.' : 'All on the board, and the bag is empty.';
      el.hand.appendChild(none);
    }
    el.handWrap.classList.toggle('walking', walking);
    el.handLabel.textContent = `Your hand · ${field().inBag} left in the bag`;

    const placed = field().pieces.filter((p) => !p.enemy).length;
    el.walk.textContent = walking ? (path.length ? 'Stop here' : 'Back to placing') : 'Walk';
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
        ? (path.length && stones.size ? (can ? 'A clean path is still open: ×2.' : 'No clean path left: this walk won’t get the ×2.') : '')
        : (can ? 'One path can pick up every stone: a clean path, ×2.' : 'No path picks up every stone yet. You can still walk, without the ×2.');

    renderHud();
    renderCharms();
  }

  // ---------------------------------------------------------------- what the next stone would do
  //
  // While walking, every stone you can pick up next shows the chips × mult after it, worked out on
  // the server exactly as the real step would go.

  let previewKey = '';
  let previews = new Map();
  async function previewTargets(targets) {
    const k = `${run.board}|${field().walksUsed}|${JSON.stringify(field().path?.moves ?? [])}|${[...targets].join(';')}`;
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
      const text = r.ended ? `= ${fmt(r.score)}` : `${fmt(r.chips)} × ${fmtMult(r.mult)}`;
      const w = 0.082 * text.length + 0.16;
      const g = svg('g', { class: `preview${r.ended === 'cleared' ? ' clean' : ''}` }, layers.preview);
      const top = y - 0.8 < -0.55 ? y + 0.5 : y - 0.8;
      const cx = Math.min(Math.max(x, w / 2 - 0.55), field().size - 0.45 - w / 2);
      svg('rect', { x: cx - w / 2, y: top, width: w, height: 0.25, rx: 0.02 }, g);
      const label = svg('text', { x: cx, y: top + 0.13 }, g);
      label.textContent = text;
    }
  }

  // ---------------------------------------------------------------- the target, and this walk's score

  function hudState() {
    const p = field().path;
    return {
      chips: p?.chips ?? (has('shell') ? 20 : 0), mult: p?.mult ?? 1, poison: p?.poison ?? 0, burn: p?.burn ?? 0,
      total: field().total,
    };
  }

  function renderHud(override) {
    const f = field();
    const s = override ?? hudState();
    el.target.textContent = fmt(f.target);
    const share = Math.min(1, s.total / f.target);
    el.targetBar.style.width = `${share * 100}%`;
    el.targetGhost.style.width = el.targetBar.style.width;
    el.targetTotal.textContent = `${fmt(s.total)} scored${s.total < f.target ? ` · ${fmt(f.target - s.total)} to go` : ''}`;
    el.walkPips.replaceChildren(...Array.from({ length: f.walks + f.walksUsed }, (_, i) => {
      const pip = document.createElement('i');
      pip.className = i < f.walksUsed ? 'used' : i === f.walksUsed && walking ? 'now' : '';
      return pip;
    }));
    el.chips.textContent = fmt(s.chips);
    el.mult.textContent = fmtMult(s.mult);
    el.walkBadges.replaceChildren();
    for (const [name, value, mark, tip] of [['poison', s.poison, '毒', 'poison'], ['burn', s.burn, '火', 'burn']]) {
      if (!value) continue;
      const b = document.createElement('span');
      b.className = `badge ${name}`;
      b.dataset.tip = tip;
      const k = document.createElement('i');
      k.lang = 'ja';
      k.textContent = mark;
      b.append(k, ` ${fmt(value)}`);
      el.walkBadges.appendChild(b);
    }
  }

  function bump(node) {
    node.classList.remove('bump');
    void node.offsetWidth;
    node.classList.add('bump');
  }

  // ---------------------------------------------------------------- placing and walking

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
        return act('/place', { stone, x, y }, 'Place more, or press Walk.');
      }
      if (p && !p.enemy) { sound.place(); return act('/take', { x, y }, 'Back in your hand.'); }
      if (p && p.enemy) return say(`${kind(p.kind).name}: ${kind(p.kind).text} Your path picks it up too.`);
      return say(field().hand.length ? 'Choose a stone from your hand, then tap an empty point.' : '');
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
  // a tap on the next stone while the last step is still playing out waits its turn, not lost
  let queued = null;

  function explain(x, y) {
    const path = moves();
    const at = path[path.length - 1];
    if (!at) return '';
    if (at.x !== x && at.y !== y) return 'Only up, down, left or right.';
    const before = path[path.length - 2];
    if (before && Math.sign(x - at.x) === -Math.sign(at.x - before.x) && Math.sign(y - at.y) === -Math.sign(at.y - before.y)) return 'You can’t turn back.';
    return 'Only the first stone in a line can be picked up.';
  }

  async function step(x, y) {
    busy = true;
    const before = hudState();
    const picked = stonesNow().get(key(x, y))?.kind;
    try {
      const { result, run: next } = await call('/step', { x, y });
      sound.pick(moves().length + 1, picked);
      // show the stone gone and the path grown, then what it did
      const prevRun = run;
      run = { ...prevRun, field: { ...prevRun.field, path: { ...(prevRun.field.path ?? {}), moves: [...(prevRun.field.path?.moves ?? []), [x, y]] } } };
      update();
      renderHud(before);
      if (picked) burst(x, y, picked);
      await playEvents(result.events, before);
      await walkEnds(result, before, next);
    } catch (e) {
      busy = false;
      say(e.message);
      update();
    }
  }

  async function stopHere() {
    busy = true;
    const before = hudState();
    try {
      const { result, run: next } = await call('/giveup', {});
      await playEvents(result.events, before);
      await walkEnds(result, before, next);
    } catch (e) {
      busy = false;
      say(e.message);
      update();
    }
  }

  /** After a step: if the walk is over, its score counts up into the target, with a moment of its own. */
  async function walkEnds(result, before, next) {
    if (!result.ended) {
      run = next;
      busy = false;
      update();
      return;
    }
    // the score of the walk: chips × mult, counted up big over the board
    await scoreMoment(result);
    const total = result.total;
    renderHud({ ...before, chips: result.chips, mult: result.mult, total });
    bump(el.targetBar.parentElement);
    await sleep(450);
    run = next;
    walking = false;
    busy = false;
    if (result.outcome === 'won') {
      sound.win();
      stamp('勝', 'Beaten!');
      await sleep(1300);
      return render();
    }
    if (result.outcome === 'lost') {
      stamp('終', 'Out of walks');
      await sleep(1300);
      return render();
    }
    render();
    const f = field();
    say(`That walk scored ${fmt(result.score)}. ${f.walks} walk${f.walks === 1 ? '' : 's'} left, ${fmt(f.target - f.total)} to go. New stones are in your hand.`);
  }

  /** chips × mult = score, big over the board: the Balatro moment. */
  async function scoreMoment(result) {
    const n = field().size;
    const mid = (n - 1) / 2;
    const g = svg('g', { class: 'score-moment' }, layers.fx);
    svg('rect', { class: 'score-slip', x: -0.4, y: mid - 0.75, width: n - 0.2, height: 1.5, rx: 0.04 }, g);
    const line = svg('text', { class: 'score-line', x: mid, y: mid - 0.3 }, g);
    line.textContent = `${fmt(result.chips)} × ${fmtMult(result.mult)}`;
    const big = svg('text', { class: 'score-big', x: mid, y: mid + 0.35 }, g);
    const target = result.score;
    const steps = 18;
    for (let i = 1; i <= steps; i++) {
      big.textContent = fmt(Math.round(target * (i / steps) ** 2));
      sound.tick(i);
      await sleep(26);
    }
    big.textContent = fmt(target);
    if (target >= field().target) splash(mid, mid);
    sound.boom(target >= field().target ? 200 : target >= field().target / 3 ? 60 : 20);
    await sleep(900);
    g.classList.add('gone');
    setTimeout(() => g.remove(), 400);
  }

  /** A splash of ink behind a great score. */
  function splash(x, y) {
    const g = svg('g', { class: 'splash', filter: 'url(#ink-bleed)' }, layers.fx);
    for (let i = 0; i < 9; i++) {
      const t = Math.random() * Math.PI * 2, d = 0.6 + Math.random() * 1.4;
      svg('circle', { cx: x + Math.cos(t) * d, cy: y + Math.sin(t) * d * 0.7, r: 0.05 + Math.random() * 0.16 }, g);
    }
    setTimeout(() => g.remove(), 1400);
  }

  /** A red seal stamped onto the board: beaten, or the end. */
  function stamp(kanji, text) {
    const n = field().size;
    const mid = (n - 1) / 2;
    const g = svg('g', { class: 'stamp' }, layers.fx);
    svg('rect', { class: 'stamp-box', x: mid - 0.9, y: mid - 0.9, width: 1.8, height: 1.8, rx: 0.12 }, g);
    const k = svg('text', { class: 'stamp-kanji', x: mid, y: mid + 0.05 }, g);
    k.textContent = kanji;
    const t = svg('text', { class: 'stamp-text', x: mid, y: mid + 0.68 }, g);
    t.textContent = text;
  }

  /** Plays what a step did, one thing at a time, counting the chips and mult along. */
  async function playEvents(events, s) {
    s = { ...s };
    for (const e of events) {
      switch (e.kind) {
        case 'chips': s.chips += e.amount; bump(el.chips); break;
        case 'mult': s.mult += e.amount; bump(el.mult); break;
        case 'xmult': s.mult *= e.amount; bump(el.mult); bigPop(`×${fmtMult(e.amount)}`, e, 'xmult'); break;
        case 'poison': s.poison += e.amount; break;
        case 'burn': s.burn += e.amount; break;
        case 'turn': case 'mirror': bigPop(`×${e.amount}`, e, 'turn'); break;
      }
      if (e.label === 'Kappa: your poison is gone') s.poison = 0;
      if (e.label === 'Ember: your burn is out') s.burn = 0;
      if (e.label && !/^(Again|Poison|Burn|Turn)/.test(e.label)) fireCharm(e.label);
      pop(e);
      renderHud(s);
      sound.event(e.kind, e.amount);
      await sleep(e.label === 'Poison' || e.label === 'Burn' ? 170 : e.kind === 'turn' || e.kind === 'xmult' ? 420 : 240);
    }
    return s;
  }

  const POP = {
    chips: (e) => [e.amount >= 0 ? `+${fmt(e.amount)}` : `−${fmt(-e.amount)}`, e.amount >= 0 ? 'chips' : 'loss'],
    mult: (e) => [e.amount >= 0 ? `+${fmtMult(e.amount)} mult` : `−${fmtMult(-e.amount)} mult`, e.amount >= 0 ? 'mult' : 'loss'],
    poison: (e) => [`poison +${e.amount}`, 'poison'],
    burn: (e) => [`burn +${fmt(e.amount)}`, 'burn'],
    coins: (e) => [`+${e.amount} 文`, 'coins'],
    web: () => ['webbed', 'loss'],
    none: (e) => [e.label ?? '', 'none'],
  };

  // a few spots around the stone, so several things from one step don't pile up
  let popTurn = 0;
  function pop(e) {
    if (e.kind === 'turn' || e.kind === 'mirror' || e.kind === 'xmult') return; // shown big instead
    const [text, cls] = (POP[e.kind] ?? POP.none)(e);
    if (!text) return;
    const offsets = [[0, -0.5], [0, 0.6], [0.12, -0.75], [-0.12, 0.85]];
    const [dx, dy] = offsets[popTurn++ % offsets.length];
    const n = field().size;
    const anchor = e.x < 1 ? 'start' : e.x > n - 2 ? 'end' : 'middle';
    const x = e.x + dx + (anchor === 'start' ? -0.38 : anchor === 'end' ? 0.38 : 0);
    const t = svg('text', { class: `pop ${cls}`, x, y: e.y + dy, 'text-anchor': anchor }, layers.fx);
    const label = e.label && e.kind !== 'none' && !/^(Again)$/.test(e.label) ? ` ${e.label}` : '';
    t.textContent = `${text}${label}`;
    t.addEventListener('animationend', () => t.remove());
  }

  /** A big brush number over a stone: ×2 for a turn, ×1.5 for a spring. */
  function bigPop(text, at, cls) {
    const n = field().size;
    const x = Math.min(Math.max(at.x, 0.5), n - 1.5);
    const y = Math.max(at.y - 0.3, 0.4);
    const t = svg('text', { class: `big-pop ${cls}`, x, y }, layers.fx);
    t.textContent = text;
    t.addEventListener('animationend', () => t.remove());
  }

  /** An ink ring and a few drops where a stone was picked up. */
  function burst(x, y, k) {
    const g = svg('g', { class: 'burst' }, layers.fx);
    svg('circle', { class: 'burst-ring', cx: x, cy: y, r: 0.42, stroke: COLOUR[k] ?? '#1f1a17' }, g);
    for (let i = 0; i < 6; i++) {
      const t = (i / 6) * Math.PI * 2 + Math.random() * 0.5;
      const d = 0.55 + Math.random() * 0.25;
      const drop = svg('circle', { class: 'drop', cx: x, cy: y, r: 0.035 + Math.random() * 0.04, fill: COLOUR[k] ?? '#1f1a17' }, g);
      drop.style.setProperty('--dx', `${Math.cos(t) * d}px`);
      drop.style.setProperty('--dy', `${Math.sin(t) * d}px`);
    }
    setTimeout(() => g.remove(), 700);
  }

  function fireCharm(name) {
    const i = run.charms.findIndex((c) => c.name === name);
    const node = i >= 0 ? el.charms.children[i] : null;
    if (!node) return;
    node.classList.remove('fire');
    void node.offsetWidth;
    node.classList.add('fire');
  }

  function shake(k) {
    const node = layers.stones.querySelector(`[data-key="${k}"]`);
    if (!node) return;
    node.classList.remove('shake');
    void node.getBBox();
    node.classList.add('shake');
    sound.reject();
  }

  // ---------------------------------------------------------------- charms: ofuda talismans

  function renderCharms() {
    el.charms.replaceChildren();
    for (let i = 0; i < run.charmSlots; i++) {
      const c = run.charms[i];
      const b = document.createElement('button');
      b.type = 'button';
      b.className = c ? `ofuda ${c.tag} fam-${c.family}` : 'ofuda empty';
      b.dataset.tip = c ? `charm:${i}` : 'empty-charm';
      if (c) {
        const k = document.createElement('span');
        k.className = 'ofuda-kanji';
        k.lang = 'ja';
        k.textContent = c.kanji;
        b.appendChild(k);
        b.setAttribute('aria-label', c.name);
      }
      el.charms.appendChild(b);
    }
  }

  // ---------------------------------------------------------------- the teahouse

  function offerCard(o, button, onClick) {
    const card = document.createElement('div');
    card.className = `offer ${o.item.tag} offer-${o.kind}${o.sold ? ' sold' : ''}`;
    const head = document.createElement('div');
    head.className = 'offer-head';
    if (o.kind === 'stone' || o.kind === 'level') head.appendChild(stoneIcon(o.item.id, o.edition));
    else {
      const kanji = document.createElement('span');
      kanji.className = 'offer-kanji';
      kanji.lang = 'ja';
      kanji.textContent = o.item.kanji;
      head.appendChild(kanji);
    }
    const titles = document.createElement('div');
    const kindLine = document.createElement('div');
    kindLine.className = 'offer-kind';
    kindLine.textContent = o.kind === 'polish' ? 'polish' : o.kind === 'deal' ? 'a deal' : o.kind === 'level' ? 'level up' : o.kind === 'remove' ? 'let go'
      : `${o.edition ? `${o.edition} ` : ''}${o.item.tag} ${o.kind}`;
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
    b.className = 'paper-btn';
    b.textContent = button.text;
    b.disabled = button.disabled;
    b.addEventListener('click', () => { if (!b.disabled) { card.classList.add('bought'); onClick(); } });
    if (o.item.family && FAMILY[o.item.family]) card.append(head, familyTag(o.item.family), text, b);
    else card.append(head, text, b);
    return card;
  }

  let polishing = null; // the polisher's or monk's offer chosen, waiting for a stone
  /** The wares are laid out one by one (on a visit and a reroll). */
  function deal() {
    el.offers.classList.add('shuffle');
    setTimeout(() => el.offers.classList.remove('shuffle'), 1200);
  }

  /** The noren curtain over the teahouse door, with paper lanterns either side. */
  function drawNoren() {
    if (el.noren.childElementCount) return;
    svg('rect', { class: 'noren-rod', x: 40, y: 4, width: 320, height: 6, rx: 3 }, el.noren);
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
      svg('ellipse', { class: 'lantern-body', cx: x, cy: 44, rx: 15, ry: 28 }, g);
      for (const dy of [-16, -6, 4, 14]) svg('line', { class: 'lantern-rib', x1: x - Math.sqrt(1 - (dy / 28) ** 2) * 15, y1: 44 + dy, x2: x + Math.sqrt(1 - (dy / 28) ** 2) * 15, y2: 44 + dy }, g);
      svg('rect', { class: 'lantern-cap', x: x - 8, y: 14, width: 16, height: 4, rx: 1 }, g);
      svg('rect', { class: 'lantern-cap', x: x - 8, y: 70, width: 16, height: 4, rx: 1 }, g);
    }
  }

  /** One line of your bag, with a button: for the polisher and the monk. */
  function bagButtons(label, disabled, onClick) {
    el.bagList.replaceChildren();
    for (const st of run.bag) {
      const line = document.createElement('div');
      line.className = 'bag-line';
      line.appendChild(stoneIcon(st.kind, st.edition));
      const text = document.createElement('span');
      const b = document.createElement('b');
      b.textContent = kind(st.kind).name;
      text.append(b, st.edition ? ` · ${st.edition}` : '');
      const go = document.createElement('button');
      go.type = 'button';
      go.className = 'paper-btn';
      go.textContent = label;
      go.disabled = disabled(st);
      go.addEventListener('click', () => onClick(st));
      line.append(text, go);
      el.bagList.appendChild(line);
    }
  }

  /**
   * The teahouse, one thing at a time, like a stop in The Bazaar: what the board gave you, then
   * three stops to choose from, then only the one you chose.
   */
  function renderShop() {
    const shop = run.shop;
    drawNoren();
    el.reward.textContent = shop.reward ? `Board beaten: ${shop.reward}.` : '';

    const relicsOpen = shop.relics.length > 0 && !shop.relics[0].sold && run.charms.length < run.charmSlots;
    $('relicBox').hidden = !shop.relics.length || shop.relics[0].sold;
    $('relics').replaceChildren(...shop.relics.map((o) => offerCard(o,
      { text: run.charms.length >= run.charmSlots ? 'Charm slots full' : 'Take it', disabled: o.sold || run.charms.length >= run.charmSlots },
      () => { sound.chime(); shopAct('/relic', { slot: o.slot }); })));

    const m = shop.merchant;
    el.merchantTitle.hidden = relicsOpen || !!m;
    el.merchants.hidden = relicsOpen || !!m;
    el.stall.hidden = !m;
    el.bagList.replaceChildren();
    el.gifts.replaceChildren();
    el.offers.replaceChildren();
    if (!m) {
      polishing = null;
      el.merchants.replaceChildren(...shop.merchants.map((mer) => {
        const b = document.createElement('button');
        b.type = 'button';
        b.className = `merchant m-${mer.id}`;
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
        b.append(sign, name, line);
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

      if (m.id === 'gift') {
        el.gifts.replaceChildren(...shop.gifts.map((o) => offerCard(o,
          { text: o.sold ? 'Taken' : 'Take it', disabled: o.sold },
          () => { sound.chime(); shopAct('/gift', { slot: o.slot }); })));
        el.gifts.classList.toggle('done', !!shop.gifts[0]?.sold);
      }
      el.offers.replaceChildren(...shop.offers.map((o) => offerCard(o,
        o.kind === 'polish' || o.kind === 'remove'
          ? { text: o.sold ? 'Done' : polishing === o.slot ? 'Now choose a stone below' : o.price ? `Polish · ${o.price} 文` : 'Choose a stone', disabled: o.sold || run.coins < o.price }
          : o.kind === 'deal'
            ? { text: o.sold ? 'Done' : o.price ? `Accept · ${o.price} 文` : 'Accept', disabled: o.sold || run.coins < o.price }
            : o.kind === 'level'
              ? { text: o.sold ? 'Done' : 'Level up', disabled: o.sold }
              : { text: o.sold ? 'Bought' : `Buy · ${o.price} 文`, disabled: o.sold || run.coins < o.price },
        () => {
          if (o.kind === 'polish' || o.kind === 'remove') { polishing = o.slot; renderShop(); el.bagList.scrollIntoView({ behavior: 'smooth', block: 'center' }); return; }
          if (o.kind === 'level') sound.chime(); else sound.coins();
          shopAct('/buy', { slot: o.slot });
        })));
      el.reroll.hidden = !m.sells;
      el.reroll.textContent = `Reroll · ${shop.rerollCost} 文`;
      el.reroll.disabled = run.coins < shop.rerollCost;

      const offer = polishing !== null ? shop.offers[polishing] : null;
      if (offer && !offer.sold) {
        const removing = offer.kind === 'remove';
        bagButtons(removing ? 'Let this one go' : 'Polish this one',
          (st) => removing ? run.bag.length <= shop.smallestBag : st.edition === offer.item.id,
          (st) => { const slot = polishing; polishing = null; sound.chime(); shopAct('/buy', { slot, stone: st.id }); });
      }
    }
    if (shop.deal) el.shopNote.textContent = shop.deal;

    el.owned.replaceChildren(...run.charms.map((c, i) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = `ofuda ${c.tag} fam-${c.family}`;
      b.dataset.tip = `charm:${i}`;
      const k = document.createElement('span');
      k.className = 'ofuda-kanji';
      k.lang = 'ja';
      k.textContent = c.kanji;
      b.appendChild(k);
      b.addEventListener('click', () => { if (confirm(`Sell ${c.name} for ${c.price} 文?`)) shopAct('/sell', { id: c.id }); });
      return b;
    }));
    $('btnContinue').textContent = run.board + 1 === run.boards ? 'On to the last board' : 'On to the next board';
  }

  async function shopAct(path, body) {
    if (busy) return;
    busy = true;
    try {
      run = (await call(path, body)).run;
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
    el.abandon.hidden = !run || name === 'end' || name === 'start';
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
    el.where.textContent = `Board ${run.board} of ${run.boards}${f.master ? ' · Master' : ''}${run.heat ? ` · Heat ${run.heat}` : ''}`;
    el.master.hidden = !f.master;
    el.screens.play.classList.toggle('master', !!f.master);
    if (f.master) {
      el.master.replaceChildren();
      const b = document.createElement('b');
      b.textContent = f.master.name;
      el.master.append(b, ` · ${f.master.text}`);
    }
    drawBoard();
    update();
    if (run.board === 1 && f.walksUsed === 0 && !f.pieces.some((p) => !p.enemy))
      say(`Place stones among the pebbles so one path picks them all up. ${tips.hover ? 'Hover over' : 'Hold your finger on'} anything to see what it does.`);
  }

  function renderEnd() {
    showScreen('end');
    const won = run.phase === 'won';
    el.endSeal.textContent = won ? '京' : '終';
    el.endSeal.className = `end-seal${won ? '' : ' lost'}`;
    el.endTitle.textContent = won ? 'You reached Kyoto' : 'The journey ends here';
    el.endText.textContent = won ? 'Every board beaten, every master too.' : `Out of walks on board ${run.board}.`;
    el.stats.replaceChildren();
    const s = run.summary;
    for (const [label, value] of [['Boards beaten', s.boardsWon], ['Best walk', fmt(s.bestWalk)], ['Charms', run.charms.map((c) => c.name).join(', ') || 'none'],
      ['Stones in your bag', run.bag.length], ['Seed', run.seed]]) {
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
      : `Targets ${heat * 25}% higher, and trouble stones hurt as if ${heat} board${heat > 1 ? 's' : ''} further on.`;
    $('history').hidden = records.journeys === 0;
    $('historySum').textContent = `${records.journeys} journey${records.journeys === 1 ? '' : 's'}, ${records.wins} reached Kyoto. Furthest: ${records.bestBoard > 8 ? 'Kyoto' : `board ${records.bestBoard}`}.`;
    $('historyList').replaceChildren(...records.history.map((h) => {
      const li = document.createElement('li');
      li.className = h.won ? 'won' : '';
      li.textContent = `${h.traveller}${h.heat ? `, heat ${h.heat}` : ''}: ${h.won ? 'reached Kyoto' : `out of walks on board ${h.board}`}`;
      return li;
    }));
  }

  function say(text) { el.note.textContent = text; }

  async function act(path, body, done = '') {
    if (busy) return;
    busy = true;
    try {
      run = (await call(path, body)).run;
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
    const stoneTip = (k, s) => {
      const info = kind(k);
      const lvl = level(k);
      const fam = FAMILY[info.family]?.[1];
      const extra = [lvl ? `Level ${lvl + 1}: ${SHORT[k]?.(s) ?? ''}.` : '', k === 'sprout' && s ? `Grown ${s.growth} so far.` : ''].filter(Boolean).join(' ');
      return [`${info.name}${fam ? ` · ${fam}` : ''}`, `${info.text}${extra ? ` ${extra}` : ''}${info.enemy ? ' Your path picks it up too.' : ''}`];
    };
    switch (what) {
      case 'stone': { const p = stonesNow().get(arg); return p ? stoneTip(p.kind, run.bag.find((b) => b.id === p.stone)) : null; }
      case 'hand': { const s = f.hand.find((h) => h.id === Number(arg)); if (!s) return null; const [t, x] = stoneTip(s.kind, s); return [t, `${x} Tap it, then an empty point, to place it.`]; }
      case 'hand-label': return ['Your hand', `Up to ${f.handSize} stones drawn from your bag. After a walk, the stones you walked go aside and new ones come. ${f.inBag} still to draw.`];
      case 'redraw': return ['Redraw', `The stones in your hand that you haven’t placed go aside, and new ones come. ${f.redraws} left on this board.`];
      case 'target': return ['The target', `Every walk adds its score. Reach ${fmt(f.target)} within your walks to beat the board.`];
      case 'walks': return ['Walks', `${f.walks} left on this board. Run out before the target, and the journey ends.`];
      case 'score': return ['This walk', 'Chips × mult. Stones add chips (blue) or mult (red); a stone after a turn fires twice; a clean path (every stone picked up) doubles it at the end.'];
      case 'poison': return ['Poison', 'Adds itself to mult after every stone picked up, for the rest of this walk. Early is best.'];
      case 'burn': return ['Burn', 'Adds itself to chips after every stone picked up. It grows with Fire in a row, and dies down by 1 after other stones.'];
      case 'walk': return walking
        ? ['Stop here', 'Ends this walk now: it scores what it has, without the ×2 of a clean path.']
        : ['Walk', 'Start walking: tap the stones one by one. Every stone you can reach shows what the walk would be after it.'];
      case 'clear': return ['Clear', 'Takes all your stones off the board, back into your hand.'];
      case 'bag': {
        const counts = new Map();
        for (const s of run.bag) counts.set(s.kind, (counts.get(s.kind) ?? 0) + 1);
        const levels = Object.entries(run.levels ?? {}).map(([k, l]) => `${kind(k).name} level ${l + 1}`);
        return ['Your bag', `${[...counts].map(([k, c]) => `${c} ${kind(k).name}`).join(', ')}.${levels.length ? ` ${levels.join(', ')}.` : ''} You draw a hand of ${run.field.handSize} from it.`];
      }
      case 'coins': return ['Coins (文)', 'Spend them in the teahouse. You get them for beating a board, +1 for every walk to spare, from coin and gold stones, and as interest: +1 for every 5 you hold (at most 5).'];
      case 'master': return [f?.master?.name ?? 'Master', `A master board, with a rule of its own: ${f?.master?.text ?? ''}`];
      case 'charm': {
        const c = run.charms[Number(arg)];
        return c ? [`${c.name} · ${FAMILY[c.family]?.[1] ?? ''}`, `${c.text} Always on. ${run.phase === 'shop' ? `Tap to sell it for ${c.price} 文.` : `Sells for ${c.price} 文 in the teahouse.`}`] : null;
      }
      case 'empty-charm': return ['Empty charm slot', 'Charms change the rules while you hold them, like jokers. Merchants sell them.'];
      case 'reroll': return ['Reroll', 'New wares. Costs 1 more each time.'];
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
      bloom: () => { tone(880, 260, 'sine', 0.04); tone(1320, 300, 'sine', 0.03, null, 70); },
      spring: () => { noise(240, 'bandpass', 3000, 0.05, 8000, 0, 3); tone(1200, 260, 'sine', 0.03, 1800); },
      sprout: () => { tone(500, 200, 'sine', 0.04, 900); },
      gather: () => { tone(700, 60, 'triangle', 0.03); tone(900, 60, 'triangle', 0.03, null, 60); },
      drum: () => { tone(90, 220, 'sine', 0.1, 55); noise(80, 'lowpass', 400, 0.06); },
      pebble: () => { tone(1500, 40, 'triangle', 0.02); noise(30, 'highpass', 4000, 0.03); },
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
      event: (k, amount) => {
        if (amount < 0) { tone(150, 140, 'square', 0.03, 90); noise(90, 'lowpass', 500, 0.05); }
        else if (k === 'turn' || k === 'mirror') tone(520, 180, 'triangle', 0.04, 1040);
        else if (k === 'xmult') { tone(660, 220, 'sawtooth', 0.03, 1320); noise(120, 'highpass', 3000, 0.04); }
        else if (k === 'coins') tone(2400, 90, 'square', 0.015);
        else if (k === 'chips') tone(620, 50, 'triangle', 0.025);
        else if (k === 'mult') tone(880, 60, 'triangle', 0.025);
        else tone(360, 50, 'triangle', 0.02);
      },
      // the score counting up: ticks that climb
      tick: (i) => tone(300 + i * 40, 30, 'triangle', 0.02),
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

  addDefs();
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
      say('Tap the stone to start on, then the next, and the next.');
      return update();
    }
    if (!moves().length) { walking = false; say(''); return update(); }
    await stopHere();
  });
  el.redraw.addEventListener('click', () => { selected = null; act('/redraw', {}, 'New stones drawn.'); });
  el.clear.addEventListener('click', async () => {
    for (const p of field().pieces.filter((q) => !q.enemy)) {
      try { run = (await call('/take', { x: p.x, y: p.y })).run; } catch { break; }
    }
    render();
  });
  $('btnBegin').addEventListener('click', async () => {
    try { { const data = await call('/start', { traveller, heat }); run = data.run; records = data.records; } render(); } catch (e) { say(e.message); }
  });
  // after a journey: back to the start, to choose who travels next
  $('btnAgain').addEventListener('click', async () => {
    await call('/abandon', {});
    { const data = await call(''); run = data.run; records = data.records; }
    render();
  });
  $('btnContinue').addEventListener('click', () => shopAct('/continue', {}));
  el.reroll.addEventListener('click', () => { sound.shuffle(); deal(); shopAct('/reroll', {}); });
  el.bag.addEventListener('click', () => tips.show(el.bag));
  el.abandon.addEventListener('click', async () => {
    if (!confirm('Abandon this journey?')) return;
    run = (await call('/abandon', {})).run;
    { const data = await call(''); run = data.run; records = data.records; }
    render();
  });
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Escape' && selected !== null) { selected = null; say(''); update(); }
  });

  (async function boot() {
    try {
      { const data = await call(''); run = data.run; records = data.records; }
    } catch (e) {
      el.screens.start.hidden = false;
      $('btnBegin').disabled = true;
      el.screens.start.querySelector('h1').textContent = e.message;
      return;
    }
    render();
  })();
})();
