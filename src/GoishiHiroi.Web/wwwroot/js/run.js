// 道中 Dōchū, the roguelite (dev only).
//
// Your path is your poker hand. Stones from your bag are dealt onto the board and into your hand;
// you place, lift and then walk a path, and every stone fires in the order you pick it up.
//
// The server decides everything: the deal, whether a turn is allowed, the score and the teahouse.
// This page keeps the turn being made (lifts, placements, the path) until End path, so all of it
// can be undone; it mirrors the walking rules to show which stones can be reached, and asks the
// server for the score on every step, so the number you see is the number you get.
(function () {
  'use strict';

  const $ = (id) => document.getElementById(id);
  const NS = 'http://www.w3.org/2000/svg';
  const fmt = (n) => Math.round(n).toLocaleString('en-US');
  const fmtMult = (m) => (Number.isInteger(m) ? fmt(m) : m.toLocaleString('en-US', { maximumFractionDigits: 1 }));
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const key = (x, y) => `${x},${y}`;

  const el = {
    coins: $('coins'), bag: $('bag'),
    screens: { start: $('screenStart'), play: $('screenPlay'), shop: $('screenShop'), end: $('screenEnd') },
    where: $('where'), master: $('master'), score: $('score'), target: $('target'), meter: $('meter'), paths: $('paths'),
    chips: $('chips'), mult: $('mult'), total: $('total'),
    board: $('board'), note: $('note'), hand: $('hand'),
    lift: $('btnLift'), undo: $('btnUndo'), endPath: $('btnEndPath'),
    charms: $('charms'),
    reward: $('reward'), gifts: $('gifts'), offers: $('offers'), owned: $('owned'), bagTitle: $('bagTitle'), bagList: $('bagList'),
    reroll: $('btnReroll'), shopNote: $('shopNote'),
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

  let run = null;          // the run as the server sent it
  let dealt = new Map();   // the board as dealt: "x,y" → stone { id, kind, grow }
  let actions = [];        // the turn so far, in order: { type: 'lift' | 'place' | 'move', x, y, stone }
  let selected = null;     // the id of the hand stone about to be placed
  let lifting = false;     // Lift is on: the next stone tapped goes into the hand
  let busy = false;
  let live = { seq: 0, shown: 0, applied: 0 }; // the live score: steps already shown, steps the tally holds

  const field = () => run.field;
  const kind = (k) => run.kinds[k] ?? { name: k, kanji: '', text: '' };
  const has = (charm) => run?.charms.some((c) => c.id === charm);

  /** The board, the hand and the turn as they are now, after what's been done this turn. */
  function now() {
    const stones = new Map(dealt);
    const hand = [...field().hand];
    const lifts = [], places = [], moves = [];
    for (const a of actions) {
      const k = key(a.x, a.y);
      if (a.type === 'lift') { hand.push(stones.get(k)); stones.delete(k); lifts.push({ x: a.x, y: a.y }); }
      if (a.type === 'place') {
        const [s] = hand.splice(hand.findIndex((h) => h.id === a.stone), 1);
        stones.set(k, s);
        places.push({ stone: a.stone, x: a.x, y: a.y });
      }
      if (a.type === 'move') { stones.delete(k); moves.push({ x: a.x, y: a.y }); }
    }
    return { stones, hand, lifts, places, moves };
  }

  const liftsLeft = () => field().liftsLeft - actions.filter((a) => a.type === 'lift').length;
  const placedHere = (x, y) => actions.findIndex((a) => a.type === 'place' && a.x === x && a.y === y);

  // ---------------------------------------------------------------- the walking rules (as on the server)

  function landing(stones, x, y, dx, dy) {
    const n = field().size;
    for (x += dx, y += dy; x >= 0 && y >= 0 && x < n && y < n; x += dx, y += dy) {
      const s = stones.get(key(x, y));
      if (s) return s.kind === 'rock' ? null : key(x, y);
    }
    return null;
  }

  /** The points the path can go to next. */
  function reachable(stones, moves) {
    if (moves.length === 0) return [...stones].filter(([, s]) => s.kind !== 'rock').map(([k]) => k);
    const at = moves[moves.length - 1];
    const before = moves[moves.length - 2];
    const prev = before ? [Math.sign(at.x - before.x), Math.sign(at.y - before.y)] : null;
    const out = [];
    for (const [dx, dy] of [[0, -1], [1, 0], [0, 1], [-1, 0]]) {
      if (prev && dx === -prev[0] && dy === -prev[1]) continue;
      if (field().onlyLeft && prev && !(dx === prev[0] && dy === prev[1]) && !(dx === prev[1] && dy === -prev[0])) continue;
      const k = landing(stones, at.x, at.y, dx, dy);
      if (k) out.push(k);
    }
    return out;
  }

  // ---------------------------------------------------------------- stones, drawn

  const LOOK = {
    white: { stops: ['#ffffff', '#f1ece2', '#bdb5a6'], ink: '#6d665b', mark: false },
    black: { stops: ['#6b6a66', '#232220', '#080807'], ink: '#f1ebdf', mark: false },
    echo: { stops: ['#d9d3ea', '#857ca3', '#3d3655'], ink: '#f7f3ff' },
    snow: { stops: ['#ffffff', '#cfe3f1', '#7ea3bd'], ink: '#24506e' },
    gold: { stops: ['#fff1b8', '#d9a521', '#7a5208'], ink: '#4a3204' },
    red: { stops: ['#ff9c8a', '#c0392b', '#5e130b'], ink: '#fff1ec' },
    lantern: { stops: ['#ffe9b8', '#e3922c', '#8a4a0c'], ink: '#4a2402' },
    kado: { stops: ['#c4ead9', '#3f8a6c', '#1b4434'], ink: '#effff7' },
    coin: { stops: ['#f3d7ae', '#b07b3e', '#5f3b15'], ink: '#fff4e2' },
    rock: { stops: ['#a39d92', '#6f695f', '#3d3933'], ink: '#efe9df' },
  };

  /** The gradients, once for the whole page: the board and the hand both use them. */
  function addGradients() {
    const holder = svg('svg', { width: 0, height: 0, 'aria-hidden': 'true', class: 'run-defs' });
    const defs = svg('defs', {}, holder);
    for (const [name, look] of Object.entries(LOOK)) {
      const g = svg('radialGradient', { id: `stone-${name}`, cx: '.36', cy: '.32', r: '.75' }, defs);
      look.stops.forEach((c, i) => svg('stop', { offset: ['0', '.45', '1'][i], 'stop-color': c }, g));
    }
    document.body.prepend(holder);
  }

  function svg(name, attrs, parent) {
    const node = document.createElementNS(NS, name);
    for (const [k, v] of Object.entries(attrs)) node.setAttribute(k, v);
    if (parent) parent.appendChild(node);
    return node;
  }

  /** A stone at (x, y), r ≈ .43: its colour, its kanji, and for a Snowball what it's worth now. */
  function drawStone(parent, s, x, y) {
    const look = LOOK[s.kind] ?? LOOK.black;
    svg('ellipse', { class: 'shadow', cx: x + 0.035, cy: y + 0.07, rx: 0.42, ry: 0.4 }, parent);
    svg('circle', { cx: x, cy: y, r: s.kind === 'rock' ? 0.39 : 0.43, fill: `url(#stone-${s.kind})` }, parent);
    if (look.mark !== false) {
      const t = svg('text', { class: 'stone-mark', x, y: y + 0.11, fill: look.ink }, parent);
      t.textContent = kind(s.kind).kanji;
    }
    if (s.kind === 'snow') {
      const v = svg('text', { class: 'stone-value', x: x + 0.3, y: y - 0.26 }, parent);
      v.textContent = 5 + s.grow;
    }
  }

  function stoneIcon(s) {
    const icon = svg('svg', { viewBox: '-0.5 -0.5 1 1', class: 'stone-icon', 'aria-hidden': 'true' });
    drawStone(icon, s, 0, 0);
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
    layers.fx = svg('g', {}, el.board);
  }

  function update() {
    const { stones, hand, moves } = now();
    const walking = moves.length > 0;
    const targets = new Set(walking || (!lifting && selected === null) ? reachable(stones, moves) : []);

    // empty points you can place on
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

    // the stones
    layers.stones.replaceChildren();
    for (const [k, s] of stones) {
      const [x, y] = k.split(',').map(Number);
      const cls = ['stone', s.kind];
      if (targets.has(k)) cls.push('target');
      else if (walking) cls.push('blocked');
      if (placedHere(x, y) >= 0) cls.push('placed');
      if (lifting && s.kind !== 'rock') cls.push('liftable');
      const g = svg('g', { class: cls.join(' '), 'data-key': k, 'data-tip': `stone:${k}`, role: 'button', 'aria-label': `${kind(s.kind).name}, column ${x + 1}, row ${y + 1}` }, layers.stones);
      svg('circle', { class: 'target-ring', cx: x, cy: y, r: 0.5 }, g);
      drawStone(g, s, x, y);
    }
    el.board.classList.toggle('started', walking);
    el.board.classList.toggle('show-targets', walking);
    el.board.classList.toggle('lifting', lifting);

    // the path so far
    layers.trail.replaceChildren();
    layers.here.replaceChildren();
    if (moves.length > 1) svg('polyline', { class: 'trail', points: moves.map((m) => `${m.x},${m.y}`).join(' ') }, layers.trail);
    for (const m of moves.slice(0, -1)) svg('circle', { class: 'trail-dot', cx: m.x, cy: m.y, r: 0.07 }, layers.trail);
    const at = moves[moves.length - 1];
    if (at) {
      // tapping where you are steps back
      const g = svg('g', { class: 'here-spot', 'data-key': key(at.x, at.y), 'data-tip': 'here' }, layers.here);
      svg('circle', { class: 'here-pulse', cx: at.x, cy: at.y, r: 0.34 }, g);
      svg('circle', { class: 'here', cx: at.x, cy: at.y, r: 0.2 }, g);
    }

    // the hand
    el.hand.replaceChildren();
    for (const s of hand) {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = `hand-stone${selected === s.id ? ' selected' : ''}`;
      b.disabled = walking || busy;
      b.dataset.tip = `hand:${s.id}`;
      b.setAttribute('aria-label', `${kind(s.kind).name} in your hand`);
      b.appendChild(stoneIcon(s));
      b.addEventListener('click', () => selectHand(s.id));
      el.hand.appendChild(b);
    }
    if (hand.length === 0) {
      const none = document.createElement('span');
      none.className = 'hand-empty';
      none.textContent = 'empty';
      el.hand.appendChild(none);
    }

    // the buttons
    const left = liftsLeft();
    el.lift.textContent = `Lift · ${left}`;
    el.lift.disabled = busy || walking || (left === 0 && !actions.some((a) => a.type === 'place'));
    el.lift.classList.toggle('armed', lifting);
    el.undo.disabled = busy || actions.length === 0;
    el.endPath.disabled = busy || !walking;
    el.endPath.textContent = walking ? `End path · ${moves.length} ${moves.length === 1 ? 'stone' : 'stones'}` : 'End path';
    const stuck = walking && targets.size === 0;
    el.endPath.classList.toggle('ready', stuck);
    if (stuck) say('No stone in reach. End the path, or tap where you are to step back.');

    if (!walking) { show(0, 1); el.total.textContent = ''; }
    renderCharms();
  }

  // ---------------------------------------------------------------- a turn

  function selectHand(id) {
    if (busy) return;
    selected = selected === id ? null : id;
    lifting = false;
    say(selected === null ? '' : 'Tap an empty point to place it.');
    update();
  }

  function tapPoint(x, y) {
    if (busy || run.phase !== 'board') return;
    const { stones, moves } = now();
    const k = key(x, y);
    const s = stones.get(k);
    const at = moves[moves.length - 1];

    if (at && at.x === x && at.y === y) return undo();          // where you are: a step back
    if (!s) {
      if (moves.length || selected === null) return;
      actions.push({ type: 'place', x, y, stone: selected });
      selected = null;
      sound.place();
      say('');
      return update();
    }
    if (s.kind === 'rock') { shake(k); return say('Rocks can’t be picked up, and block the line.'); }

    if (!moves.length && lifting) {
      const placed = placedHere(x, y);
      if (placed >= 0) actions.splice(placed, 1);               // a stone placed this turn just goes back
      else if (liftsLeft() > 0) actions.push({ type: 'lift', x, y });
      else return say('No lifts left on this board.');
      lifting = false;
      sound.place();
      say('In your hand now. Tap it, then an empty point, to put it somewhere else.');
      return update();
    }
    selected = null;

    if (!reachable(stones, moves).includes(k)) {
      shake(k);
      return say(explain(x, y, moves));
    }
    actions.push({ type: 'move', x, y });
    sound.pick(moves.length + 1);
    say('');
    update();
    preview();
  }

  function explain(x, y, moves) {
    const at = moves[moves.length - 1];
    if (x !== at.x && y !== at.y) return 'Only up, down, left or right.';
    const before = moves[moves.length - 2];
    if (before && Math.sign(x - at.x) === -Math.sign(at.x - before.x) && Math.sign(y - at.y) === -Math.sign(at.y - before.y)) return 'You can’t turn back.';
    if (field().onlyLeft) return 'On the mountain pass you may only go straight on or turn left.';
    return 'Only the first stone in a line can be picked up.';
  }

  function undo() {
    if (busy || actions.length === 0) return;
    const a = actions.pop();
    live.shown = Math.min(live.shown, actions.filter((x) => x.type === 'move').length);
    say('');
    update();
    if (a.type === 'move' && actions.some((x) => x.type === 'move')) preview();
  }

  function shake(k) {
    const node = layers.stones.querySelector(`[data-key="${k}"]`);
    if (!node) return;
    node.classList.remove('shake');
    void node.getBBox();
    node.classList.add('shake');
    sound.reject();
  }

  function turnToSend() {
    const { lifts, places, moves } = now();
    return { lifts, places, moves };
  }

  /** Asks the server what the path so far scores, and shows what the newest stones added. */
  async function preview() {
    const seq = ++live.seq;
    const turn = turnToSend();
    try {
      const { result } = await call('/preview', turn);
      if (seq !== live.seq) return; // a newer step (or the end of the path) took over
      let points = 0, mult = 1;
      for (const e of result.events.filter((ev) => ev.step != null)) {
        if (e.kind === 'points') points += e.amount;
        if (e.kind === 'mult') mult += e.amount;
        if (e.kind === 'times') mult *= e.amount;
        if (e.step >= live.shown) {
          popAt(e);
          if (e.label) fireCharm(e.label);
        }
      }
      if (points !== Number(el.chips.dataset.value)) tick(el.chips);
      if (mult !== Number(el.mult.dataset.value)) tick(el.mult);
      live.shown = live.applied = turn.moves.length;
      show(points, mult);
      el.total.textContent = `= ${fmt(points * mult)}`;
    } catch { /* the turn is checked again when it's played */ }
  }

  async function endPath() {
    if (busy || !actions.some((a) => a.type === 'move')) return;
    busy = true;
    live.seq++; // previews still on their way are ignored from here
    const applied = live.applied;
    update();
    try {
      const { result, run: next } = await call('/play', turnToSend());
      await playScore(result, applied);
      run = next;
      busy = false;
      render();
    } catch (e) {
      busy = false;
      say(e.message);
      update();
    }
  }

  // ---------------------------------------------------------------- the score, step by step

  const popText = (e) => ({
    points: `+${fmt(e.amount)}`,
    mult: `+${fmtMult(e.amount)} mult`,
    times: `×${fmtMult(e.amount)}`,
    coins: `+${e.amount} 文`,
    none: e.label ?? '·',
  })[e.kind];

  /** After a path: what the live tally already holds stays, the rest is played out. */
  async function playScore(result, applied) {
    let points = 0, mult = 1;
    const seen = (e) => e.step != null && e.step < applied;
    for (const e of result.events.filter(seen)) {
      if (e.kind === 'points') points += e.amount;
      if (e.kind === 'mult') mult += e.amount;
      if (e.kind === 'times') mult *= e.amount;
    }
    show(points, mult);
    const events = result.events.filter((e) => !seen(e));
    for (let i = 0; i < events.length; i++) {
      const e = events[i];
      if (e.kind === 'points') { points += e.amount; tick(el.chips); }
      if (e.kind === 'mult') { mult += e.amount; tick(el.mult); }
      if (e.kind === 'times') { mult *= e.amount; tick(el.mult); }
      if (e.label) fireCharm(e.label);
      if (e.step == null) bigPop(`${e.label ? `${e.label} ` : ''}${popText(e)}`, e.label?.includes('cleared'));
      else popAt(e);
      show(points, mult);
      sound.score(i, e.kind);
      await sleep(e.step == null ? 700 : Math.max(14, 170 - i * 10));
    }
    if (result.coins) bumpCoins(result.coins);
    el.total.textContent = `= ${fmt(result.total)}`;
    el.total.classList.remove('show');
    void el.total.offsetWidth;
    el.total.classList.add('show');
    sound.total();
    await countUp(field().score, field().score + result.total);
    await sleep(550);
  }

  function show(points, mult) {
    el.chips.textContent = fmt(points);
    el.chips.dataset.value = points;
    el.mult.textContent = fmtMult(mult);
    el.mult.dataset.value = mult;
  }

  function tick(node) {
    node.classList.add('tick');
    setTimeout(() => node.classList.remove('tick'), 110);
  }

  // Each kind of number has its own spot around the stone, so they don't pile up.
  const SPOTS = { points: [0, -0.34], mult: [0, 0.52], times: [0, 0.52], coins: [0.44, 0.08], none: [0, 0.52] };

  function popAt(e) {
    const [dx, dy] = SPOTS[e.kind];
    const t = svg('text', { class: `pop ${e.kind}`, x: e.x + dx, y: e.y + dy }, layers.fx);
    t.textContent = e.label && e.kind !== 'none' && e.label !== 'Turn' ? `${popText(e)} ${e.label}` : popText(e);
    if (e.label === 'Turn') t.textContent = `+${fmtMult(e.amount)} turn`;
    t.addEventListener('animationend', () => t.remove());
  }

  function bigPop(text, clear) {
    const n = field().size;
    const t = svg('text', { class: `big-pop${clear ? ' clear' : ''}`, x: (n - 1) / 2, y: (n - 1) / 2 }, layers.fx);
    t.textContent = text;
    t.style.fontSize = `${Math.min(1.3, (n + 0.2) * 1.7 / Math.max(6, text.length))}px`;
    t.addEventListener('animationend', () => t.remove());
  }

  /** The charm that's scoring lights up in the row below the board. */
  function fireCharm(name) {
    const i = run.charms.findIndex((c) => c.name === name);
    const node = i >= 0 ? el.charms.children[i] : null;
    if (!node) return;
    node.classList.remove('fire');
    void node.offsetWidth;
    node.classList.add('fire');
  }

  function countUp(from, to) {
    return new Promise((done) => {
      const start = performance.now();
      const target = field().target;
      const step = (t) => {
        const p = Math.min(1, (t - start) / 700);
        const v = from + (to - from) * (1 - Math.pow(1 - p, 3));
        el.score.textContent = fmt(v);
        el.meter.style.width = `${Math.min(100, (v / target) * 100)}%`;
        el.meter.parentElement.classList.toggle('full', v >= target);
        if (p < 1) requestAnimationFrame(step); else done();
      };
      requestAnimationFrame(step);
    });
  }

  function bumpCoins(n) {
    run.coins += n;
    el.coins.textContent = fmt(run.coins);
    el.coins.classList.remove('bump');
    void el.coins.offsetWidth;
    el.coins.classList.add('bump');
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
      b.addEventListener('click', () => tips.show(b)); // a charm does nothing when tapped, so it explains itself
      el.charms.appendChild(b);
    }
  }

  // ---------------------------------------------------------------- the teahouse

  function offerCard(o, button, onClick) {
    const card = document.createElement('div');
    card.className = `offer ${o.item.tag}${o.sold ? ' sold' : ''}`;
    const head = document.createElement('div');
    head.className = 'offer-head';
    if (o.kind === 'stone') head.appendChild(stoneIcon({ kind: o.item.id, grow: 0 }));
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
    kindLine.textContent = o.kind === 'charm' ? `${o.item.tag} charm` : `${o.item.tag} stone`;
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
    b.addEventListener('click', onClick);
    card.append(head, text, b);
    return card;
  }

  function renderShop() {
    const shop = run.shop;
    el.reward.textContent = shop.reward ? `Board won: ${shop.reward}.` : '';

    el.gifts.replaceChildren(...shop.gifts.map((o) => offerCard(o,
      { text: o.sold ? 'Taken' : 'Take it', disabled: o.sold },
      () => act('/gift', { slot: o.slot }, el.shopNote))));
    if (shop.gifts[0]?.sold) el.gifts.classList.add('done'); else el.gifts.classList.remove('done');

    el.offers.replaceChildren(...shop.offers.map((o) => offerCard(o,
      { text: o.sold ? 'Bought' : `Buy · ${o.price} 文`, disabled: o.sold || run.coins < o.price },
      () => act('/buy', { slot: o.slot }, el.shopNote))));
    el.reroll.textContent = `Reroll · ${shop.rerollCost} 文`;
    el.reroll.disabled = run.coins < shop.rerollCost;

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
      sell.addEventListener('click', () => act('/sell', { id: c.id }, el.shopNote));
      line.append(icon, text, sell);
      el.owned.appendChild(line);
    }

    // the bag, by kind
    el.bagTitle.textContent = `Your bag · ${run.bag.length} stones`;
    el.bagList.replaceChildren();
    const byKind = new Map();
    for (const s of run.bag) byKind.set(s.kind, [...(byKind.get(s.kind) ?? []), s]);
    for (const [k, list] of byKind) {
      const line = document.createElement('div');
      line.className = 'bag-line';
      line.appendChild(stoneIcon(list[0]));
      const text = document.createElement('span');
      const b = document.createElement('b');
      b.textContent = `${list.length} × ${kind(k).name}`;
      text.append(b, ` · ${kind(k).text}`);
      const out = document.createElement('button');
      out.type = 'button';
      out.className = 'btn';
      out.textContent = `Take one out · ${shop.removeCost} 文`;
      out.disabled = shop.removed || run.coins < shop.removeCost || run.bag.length <= 8;
      // the weakest one goes: for a Snowball, the one that has grown least
      const weakest = [...list].sort((a, c) => a.grow - c.grow)[0];
      out.addEventListener('click', () => act('/remove', { stone: weakest.id }, el.shopNote));
      line.append(text, out);
      el.bagList.appendChild(line);
    }
    $('btnContinue').textContent = run.board + 1 === run.boards ? 'On to the last board' : 'On to the next board';
  }

  // ---------------------------------------------------------------- screens

  function showScreen(name) {
    for (const [k, node] of Object.entries(el.screens)) node.hidden = k !== name;
    el.abandon.hidden = !(name === 'play' || name === 'shop');
    window.scrollTo(0, 0);
  }

  function render() {
    tips.hide();
    el.coins.hidden = el.bag.hidden = !run;
    if (!run) return showScreen('start');
    el.coins.textContent = fmt(run.coins);
    el.bag.textContent = `Bag ${run.bag.length}`;
    if (run.phase === 'shop') { showScreen('shop'); renderShop(); return; }
    if (run.phase === 'won' || run.phase === 'lost') return renderEnd();

    showScreen('play');
    const f = field();
    el.where.textContent = `Board ${run.board} of ${run.boards}${f.master ? ' · Master' : ''}`;
    el.master.hidden = !f.master;
    if (f.master) {
      el.master.replaceChildren();
      const b = document.createElement('b');
      b.textContent = f.master.name;
      el.master.append(b, ` · ${f.master.text}`);
    }
    el.score.textContent = fmt(f.score);
    el.target.textContent = fmt(f.target);
    el.meter.style.width = `${Math.min(100, (f.score / f.target) * 100)}%`;
    el.meter.parentElement.classList.toggle('full', f.score >= f.target);
    el.paths.replaceChildren();
    for (let i = 0; i < f.pathsTotal; i++) {
      const dot = document.createElement('span');
      if (i >= f.pathsLeft) dot.className = 'used';
      el.paths.appendChild(dot);
    }
    el.paths.setAttribute('aria-label', `${f.pathsLeft} of ${f.pathsTotal} paths left`);

    dealt = new Map(f.stones.map((s) => [key(s.x, s.y), s]));
    actions = [];
    selected = null;
    lifting = false;
    live = { seq: live.seq + 1, shown: 0, applied: 0 };
    drawBoard();
    update();
    if (run.board === 1 && f.pathsLeft === f.pathsTotal)
      say(`Place stones from your hand, then tap stones to walk a path. ${tips.hover ? 'Hover over' : 'Hold your finger on'} anything to see what it does.`);
    else say('');
  }

  function renderEnd() {
    showScreen('end');
    const won = run.phase === 'won';
    el.endSeal.textContent = won ? '京' : '終';
    el.endSeal.classList.toggle('lost', !won);
    el.endTitle.textContent = won ? 'You reached Kyoto' : 'The journey ends here';
    el.endText.textContent = won
      ? 'Every board cleared, every master beaten.'
      : `Board ${run.board}: ${fmt(field().score)} of the ${fmt(field().target)} needed.`;
    const s = run.summary;
    el.stats.replaceChildren();
    for (const [label, value] of [['Total score', fmt(s.totalScore)], ['Best path', fmt(s.bestPath)], ['Boards won', s.boardsWon],
      ['Boards cleared in one path', s.clears], ['Stones in your bag', run.bag.length], ['Seed', run.seed]]) {
      const dt = document.createElement('dt');
      dt.textContent = label;
      const dd = document.createElement('dd');
      dd.textContent = value;
      el.stats.append(dt, dd);
    }
  }

  function say(text) { el.note.textContent = text; }

  /** Sends an action and shows the run that comes back. */
  async function act(path, body, note = el.note) {
    if (busy) return;
    busy = true;
    try {
      ({ run } = await call(path, body));
      note.textContent = '';
      busy = false;
      render();
    } catch (e) {
      busy = false;
      note.textContent = e.message;
    }
  }

  // ---------------------------------------------------------------- what everything does
  //
  // Anything with data-tip explains itself: hover with a mouse, or hold a finger on it.

  function stoneTip(s) {
    const k = kind(s.kind);
    switch (s.kind) {
      case 'white': return [k.name, `+${has('heavy') ? 20 : 10} points.`];
      case 'snow': return [k.name, `+${5 + s.grow} points now. Grows by ${has('avalanche') ? 10 : 5} for the rest of the run each time you pick it up.`];
      case 'gold': return [k.name, has('cat') ? '×2 mult, anywhere in the path (Lucky Cat).' : k.text];
      default: return [k.name, k.text];
    }
  }

  function tipFor(name) {
    const f = run?.field;
    const [what, arg] = name.split(':');
    switch (what) {
      case 'stone': {
        const s = now().stones.get(arg);
        if (!s) return null;
        const tip = stoneTip(s);
        if (s.kind === 'lantern') {
          const [x, y] = arg.split(',').map(Number);
          let around = 0;
          const all = now().stones;
          for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) if ((dx || dy) && all.has(key(x + dx, y + dy))) around++;
          tip[1] += ` Right now: ${around} around it, so +${around * 5}.`;
        }
        return tip;
      }
      case 'hand': {
        const s = now().hand.find((h) => h.id === Number(arg));
        return s ? [stoneTip(s)[0], `${stoneTip(s)[1]} Tap it, then an empty point, to place it.`] : null;
      }
      case 'here': return ['Where you are', 'Tap it to step back one stone.'];
      case 'points': return ['Points', 'What the stones in your path add up to. Your path scores points × mult.'];
      case 'mult': return ['Mult', `Starts at 1 for every path. Black stones add +2, and every turn in your path adds +${f?.noTurnMult ? 0 : has('crane') ? 2 : 1}. Some stones multiply it. Clearing the whole board in one path: ×${has('zen') ? 10 : 5}.`];
      case 'total': return ['Path score', 'Points × mult: what this path adds to the board’s score.'];
      case 'score': return ['Board score', `All your paths on this board add up. Reach ${fmt(f?.target ?? 0)} to win the board.`];
      case 'paths': return ['Paths', `${f?.pathsLeft} of ${f?.pathsTotal} left. After a path, new stones from your bag fill the gaps. Run out before the target and the journey ends. Each unused path is worth a coin when you win.`];
      case 'lift': return ['Lift', `Take a stone off the board into your hand, to place it somewhere better. ${liftsLeft()} left on this board. A stone you placed this turn goes back for free.`];
      case 'hand-label': return ['Your hand', 'Stones you can place on any empty point before you start walking. After a path, your hand is filled up again from your bag.'];
      case 'bag': {
        const counts = new Map();
        for (const s of run.bag) counts.set(s.kind, (counts.get(s.kind) ?? 0) + 1);
        const list = [...counts].map(([k, c]) => `${c} ${kind(k).name}`).join(', ');
        return ['Your bag', `${run.bag.length} stones: ${list}. ${run.inBag} still in the bag on this board. Picked-up stones are shuffled back in.`];
      }
      case 'coins': return ['Coins (文)', 'Spend them in the teahouse. You get them for winning a board, for unused paths, from coin stones, and as interest: +1 for every 5 you hold when a board is won (at most 5).'];
      case 'master': return [f?.master?.name ?? 'Master', `${f?.master?.text ?? ''} Beat it to go on.`];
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
      hoverTimer = setTimeout(() => show(node), 220);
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
    // the tap that ends a long press doesn't also do something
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

  const sound = (() => {
    let ctx = null;
    const on = () => localStorage.getItem('gh.sound') !== 'off';
    function tone(freq, ms, type = 'sine', gain = 0.06) {
      if (!on()) return;
      try {
        ctx = ctx || new (window.AudioContext || window.webkitAudioContext)();
        const o = ctx.createOscillator();
        const g = ctx.createGain();
        o.type = type;
        o.frequency.value = freq;
        g.gain.setValueAtTime(gain, ctx.currentTime);
        g.gain.exponentialRampToValueAtTime(0.0001, ctx.currentTime + ms / 1000);
        o.connect(g).connect(ctx.destination);
        o.start();
        o.stop(ctx.currentTime + ms / 1000);
      } catch { /* no sound then */ }
    }
    return {
      pick: (n) => tone(420 + Math.min(n, 24) * 14, 70, 'triangle'),
      place: () => tone(300, 60, 'sine', 0.05),
      reject: () => tone(140, 120, 'square', 0.03),
      score: (i, k) => tone((k === 'times' ? 660 : k === 'mult' ? 520 : k === 'none' ? 200 : 380) * Math.pow(1.025, Math.min(i, 50)), 55, k === 'times' ? 'sawtooth' : 'triangle', 0.04),
      total: () => { tone(523, 160); setTimeout(() => tone(784, 220), 90); },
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
  el.lift.addEventListener('click', () => {
    lifting = !lifting;
    selected = null;
    say(lifting ? 'Tap a stone to take it into your hand.' : '');
    update();
  });
  el.undo.addEventListener('click', undo);
  el.endPath.addEventListener('click', endPath);
  $('btnBegin').addEventListener('click', () => act('/start', {}));
  $('btnAgain').addEventListener('click', () => act('/start', {}));
  $('btnContinue').addEventListener('click', () => act('/continue', {}, el.shopNote));
  el.reroll.addEventListener('click', () => act('/reroll', {}, el.shopNote));
  el.bag.addEventListener('click', () => tips.show(el.bag));
  el.abandon.addEventListener('click', async () => {
    if (!confirm('Abandon this journey?')) return;
    ({ run } = await call('/abandon', {}));
    render();
  });
  document.addEventListener('keydown', (e) => {
    if (run?.phase !== 'board') return;
    if (e.key === 'Enter') endPath();
    if (e.key === 'Backspace' || (e.key === 'z' && (e.ctrlKey || e.metaKey))) { e.preventDefault(); undo(); }
    if (e.key === 'Escape' && (selected !== null || lifting)) { selected = null; lifting = false; say(''); update(); }
  });

  (async function boot() {
    try {
      ({ run } = await call(''));
    } catch (e) {
      el.screens.start.hidden = false;
      $('btnBegin').disabled = true;
      el.screens.start.querySelector('h1').textContent = e.message;
      return;
    }
    render();
  })();
})();
