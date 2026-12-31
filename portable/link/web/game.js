// The sample uses only members, input and broadcast. The room owner runs
// movement, collisions and scoring. Other players can request a destination.
const $ = (id) => document.getElementById(id);
const TAU = Math.PI * 2;
const W = 720,
  H = 650;
const colors = ['#ffae55', '#64e1e2', '#c9a1ff', '#fd8298', '#8cc0ff', '#b3ee76', '#fff2dc', '#ffa4dd'];
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
const point = (x, y) => [clamp(x, 28, W - 28), clamp(y, 66, H - 28)];

function star(ctx, x, y, r, color) {
  ctx.save();
  ctx.translate(x, y);
  ctx.beginPath();
  for (let i = 0; i < 4; ++i) {
    ctx.rotate(Math.PI / 2);
    ctx.moveTo(0, -r);
    ctx.quadraticCurveTo(r * 0.13, -r * 0.14, r, 0);
    ctx.lineTo(0, 0);
  }
  ctx.fillStyle = color;
  ctx.fill();
  ctx.restore();
}
function orbit(ctx, x, y, rx, ry, angle, color, width) {
  ctx.beginPath();
  ctx.ellipse(x, y, rx, ry, angle, 0, TAU);
  ctx.strokeStyle = color;
  ctx.lineWidth = width;
  ctx.stroke();
}
function ship(ctx, x, y, angle, color, scale) {
  ctx.save();
  ctx.translate(x, y);
  ctx.rotate(angle);
  ctx.scale(scale, scale);
  const flame = ctx.createLinearGradient(-45, 0, -10, 0);
  flame.addColorStop(0, color + '00');
  flame.addColorStop(1, '#fff6dd');
  ctx.fillStyle = flame;
  ctx.beginPath();
  ctx.moveTo(-51, 0);
  ctx.lineTo(-13, 7);
  ctx.lineTo(-13, -7);
  ctx.fill();
  ctx.beginPath();
  ctx.moveTo(25, 0);
  ctx.quadraticCurveTo(24, -7, -18, -18);
  ctx.lineTo(-11, 0);
  ctx.lineTo(-18, 18);
  ctx.quadraticCurveTo(24, 7, 25, 0);
  ctx.fillStyle = color;
  ctx.fill();
  ctx.beginPath();
  ctx.moveTo(24, 0);
  ctx.lineTo(-11, 0);
  ctx.lineTo(-18, -18);
  ctx.quadraticCurveTo(24, -7, 24, 0);
  ctx.fillStyle = '#ffffff99';
  ctx.fill();
  ctx.beginPath();
  ctx.moveTo(21, 0);
  ctx.lineTo(-13, -3);
  ctx.lineTo(-18, 18);
  ctx.fillStyle = '#131f5c36';
  ctx.fill();
  ctx.restore();
}
function drawBackground(ctx, w, h, cover) {
  const g = ctx.createLinearGradient(0, 0, w * 0.5, h);
  g.addColorStop(0, '#101c43');
  g.addColorStop(0.55, '#1e367f');
  g.addColorStop(1, '#395bc1');
  ctx.fillStyle = g;
  ctx.fillRect(0, 0, w, h);
  for (let i = 0; i < 120; i++) {
    const x = (((i * 17 + 11) ** 2 % 179) / 179) * w;
    const y = (((i * 37 + 7) ** 2 % 157) / 157) * h;
    if (i % 13 === 0) star(ctx, x, y, i % 2 ? 5 : 3, '#ffffffa8');
    else {
      ctx.fillStyle = i % 2 ? '#d5e9ff70' : '#d5e9ff40';
      ctx.beginPath();
      ctx.arc(x, y, (i % 4) * 0.37 + 0.5, 0, TAU);
      ctx.fill();
    }
  }
  const x = w * (cover ? 0.76 : 0.72),
    y = h * (cover ? 0.73 : 0.72);
  for (let i = 1; i < 6; i++)
    orbit(ctx, x, y, w * (i * 0.14 + 0.1), w * i * 0.085, -0.48, '#c7ecff26', 1.2);
  if (!cover) return;
  const s = Math.min(w * 0.25, h * 0.33);
  ctx.save();
  ctx.translate(x, y);
  ctx.rotate(-0.48);
  const sun = ctx.createRadialGradient(-s * 0.42, -s * 0.6, 0, 0, 0, s);
  sun.addColorStop(0, '#ffecb7');
  sun.addColorStop(0.56, '#ffb058');
  sun.addColorStop(1, '#e65e4c');
  ctx.shadowColor = '#ff995a88';
  ctx.shadowBlur = 32;
  ctx.beginPath();
  ctx.arc(0, 0, s, 0, TAU);
  ctx.fillStyle = sun;
  ctx.fill();
  ctx.shadowBlur = 0;
  for (let i = 0; i < 3; i++) {
    ctx.beginPath();
    ctx.ellipse(0, 0, s * (1.6 + i * 0.1), s * (0.25 + i * 0.07), 0, -0.92, Math.PI + 0.92);
    ctx.strokeStyle = i === 1 ? '#f4eae6c0' : '#fff1d666';
    ctx.lineWidth = (i === 1 ? 0.07 : 0.02) * s;
    ctx.stroke();
  }
  ctx.restore();
  ship(ctx, x - s * 0.46, y - s * 1.47, -0.72, '#72eff9', s * 0.013);
  ship(ctx, x - s * 1.65, y - s * 0.11, -0.43, '#ff9963', s * 0.009);
  star(ctx, x + s * 0.57, y - s * 1.84, s * 0.19, '#fffce6');
}

export function cover() {
  const c = $('cover');
  function paint() {
    if (!c.clientWidth) return;
    const density = Math.min(devicePixelRatio || 1, 2);
    c.width = c.clientWidth * density;
    c.height = c.clientHeight * density;
    const ctx = c.getContext('2d');
    ctx.scale(density, density);
    drawBackground(ctx, c.clientWidth, c.clientHeight, true);
  }
  window.addEventListener('resize', paint);
  if ('ResizeObserver' in window) new ResizeObserver(paint).observe(c);
  paint();
}

export function game(link, showArena) {
  const canvas = $('sky');
  const density = Math.min(2, window.devicePixelRatio || 1);
  canvas.width = W * density;
  canvas.height = H * density;
  const ctx = canvas.getContext('2d');
  ctx.scale(density, density);
  const bg = document.createElement('canvas');
  bg.width = W;
  bg.height = H;
  drawBackground(bg.getContext('2d'), W, H, false);
  let state,
    players = [],
    membersKey = '',
    last = 0,
    frame = 0,
    previous = '',
    target,
    keys = new Set(),
    timer = 0;
  const goals = new Map(),
    view = new Map();
  const empty = () => ({ phase: 'idle', left: 30, ends: 0, star: [W / 2, H / 2], units: [] });
  function reset() {
    clearInterval(timer);
    timer = 0;
    state = empty();
    membersKey = previous = '';
    last = 0;
    players = [];
    keys.clear();
    goals.clear();
    view.clear();
    target = null;
    cancelAnimationFrame(frame);
    frame = 0;
  }
  reset();
  function members(list) {
    players = list;
    membersKey = JSON.stringify(list);
    for (const id of view.keys()) if (!players.some((p) => p.id === id)) view.delete(id);
    if (link.owner && state.phase !== 'done') {
      state.units = players.map((m) => {
        const old = state.units.find((u) => u.id === m.id);
        if (old && state.phase !== 'idle') return old;
        const a = (m.slot * TAU) / link.limit - Math.PI / 2;
        return {
          id: m.id,
          x: W / 2 + Math.cos(a) * 220,
          y: H / 2 + Math.sin(a) * 204,
          score: 0,
          a: a + Math.PI,
        };
      });
      for (const id of goals.keys()) if (!players.some((p) => p.id === id && p.online)) goals.delete(id);
      link.broadcast(state);
    }
    update();
  }
  function apply(id, data) {
    if (
      state.phase !== 'running' ||
      !Array.isArray(data) ||
      data.length !== 2 ||
      !data.every(Number.isFinite)
    )
      return;
    goals.set(id, point(data[0], data[1]));
  }
  function spread() {
    const units = state.units;
    let pos;
    for (let i = 0; i < 24; i++) {
      pos = point(42 + Math.random() * (W - 84), 90 + Math.random() * (H - 132));
      if (units.every((u) => Math.hypot(pos[0] - u.x, pos[1] - u.y) > 145)) break;
    }
    state.star = pos.map(Math.round);
  }
  function play() {
    if (!link.owner || !link.ready) return;
    state = empty();
    goals.clear();
    target = null;
    keys.clear();
    members(players);
    state.ends = Date.now() + 32000;
    state.phase = 'countdown';
    state.left = 2;
    link.broadcast(state);
    update();
  }
  function finish() {
    if (!link.owner || !link.ready || !['running', 'countdown'].includes(state.phase)) return;
    state.results = players.map(({ id, name, slot }) => ({ id, name, slot }));
    state.phase = 'done';
    state.left = 0;
    link.broadcast(state);
    update();
    paint();
  }
  function tick() {
    if (!link.ready || !(state.phase === 'running' || state.phase === 'countdown')) {
      last = 0;
      return;
    }
    const my = state.units.find((u) => u.id === link.id);
    if (my && keys.size) {
      const x = Number(keys.has('ArrowRight')) - Number(keys.has('ArrowLeft'));
      const y = Number(keys.has('ArrowDown')) - Number(keys.has('ArrowUp'));
      target = point(my.x + x * 40, my.y + y * 40);
    }
    if (target && state.phase === 'running') {
      if (link.owner) apply(link.id, target);
      else link.input(target);
      target = null;
    }
    if (!link.owner) return;
    const now = performance.now(),
      dt = Math.min((now - last) / 1000, 0.08);
    last = now;
    const ms = state.ends - Date.now();
    if (ms <= 0) {
      finish();
      return;
    }
    state.phase = ms > 30000 ? 'countdown' : 'running';
    state.left = Math.ceil((ms > 30000 ? ms - 30000 : ms) / 1000);
    if (state.phase === 'running') {
      let closest = 46,
        winner = null;
      for (const u of state.units) {
        const goal = goals.get(u.id);
        if (goal) {
          const dx = goal[0] - u.x,
            dy = goal[1] - u.y,
            d = Math.hypot(dx, dy);
          if (d > 1) {
            u.a = Math.round(Math.atan2(dy, dx) * 100) / 100;
            u.x = Math.round(u.x + dx * Math.min(1, (dt * 525) / d));
            u.y = Math.round(u.y + dy * Math.min(1, (dt * 525) / d));
          }
        }
        if (!players.some((p) => p.id === u.id && p.online)) continue;
        const dist = Math.hypot(state.star[0] - u.x, state.star[1] - u.y);
        if (dist < closest) {
          closest = dist;
          winner = u;
        }
      }
      if (winner) {
        winner.score++;
        spread();
      }
    }
    link.broadcast(state);
    update();
  }
  function update() {
    const match = state.phase === 'running' || state.phase === 'countdown';
    if (link.ready && match && !timer) timer = setInterval(tick, 40);
    if (!match && timer) {
      clearInterval(timer);
      timer = 0;
    }
    const ranked = [...state.units].sort((a, b) => b.score - a.score);
    const roster = state.results || players;
    const key =
      state.phase +
      '|' +
      state.left +
      '|' +
      membersKey +
      '|' +
      ranked.map((u) => u.id + ':' + u.score).join(',');
    if (previous === key) return;
    previous = key;
    $('clock').textContent = (state.phase === 'countdown' ? 30 : state.left) + ' s';
    $('reset').hidden = !match || !link.owner;
    $('gameAction').hidden = state.phase === 'running';
    $('play').hidden = match || !link.owner;
    let title = '准备出发',
      info = link.owner ? '抢到一颗星星得 1 分' : '等房主开始比赛';
    if (state.phase === 'countdown') {
      title = String(state.left);
      info = '按住画面拖动飞船';
    }
    if (state.phase === 'done') {
      const names = ranked
        .filter((u) => u.score === ranked[0].score)
        .map((u) => roster.find((p) => p.id === u.id)?.name);
      title = names.length > 1 ? '平局' : (names[0] || '本局') + ' 获胜';
      info = '最高得分 ' + (ranked[0]?.score || 0) + ' ✦';
    }
    $('gameTitle').textContent = title;
    $('gameInfo').textContent = info;
    $('play').textContent =
      state.phase === 'done' ? '再来一局' : players.length === 1 ? '单人练习' : '开始比赛';
    const list = $('ranking');
    list.textContent = '';
    for (const u of ranked) {
      const p = roster.find((p) => p.id === u.id);
      if (!p) continue;
      const row = document.createElement('div'),
        color = document.createElement('i'),
        name = document.createElement('span'),
        score = document.createElement('b');
      color.style.backgroundColor = colors[p.slot];
      name.textContent =
        p.name + (p.id === link.id ? '（我）' : '') + (p.online === false ? ' · 离线' : '');
      score.textContent = u.score;
      row.append(color, name, score);
      list.append(row);
    }
  }
  function draw(now) {
    if ($('arena').hidden || !link.ready || document.hidden) {
      frame = 0;
      return;
    }
    ctx.drawImage(bg, 0, 0);
    if (state.phase === 'done' || state.phase === 'idle') {
      // Reserve the middle for the title and action, even on narrow devices.
      ctx.save();
      ctx.shadowColor = '#ffbc50';
      ctx.shadowBlur = 24;
      star(ctx, W * 0.5, H * 0.166, 47, '#ffdf79');
      star(ctx, W * 0.568, H * 0.132, 13, '#fff');
      star(ctx, W * 0.432, H * 0.211, 9, '#fff');
      ctx.restore();
      ship(ctx, W * 0.14, H * 0.78, -0.72, colors[0], 1.4);
      ship(ctx, W * 0.86, H * 0.8, -2.36, colors[1], 1.6);
      frame = 0;
      return;
    }
    if (state.phase === 'running') {
      const [x, y] = state.star;
      const halo = ctx.createRadialGradient(x, y, 0, x, y, 62);
      halo.addColorStop(0, '#ffb344cd');
      halo.addColorStop(1, '#ffb34400');
      ctx.fillStyle = halo;
      ctx.fillRect(x - 62, y - 62, 124, 124);
      star(ctx, x, y, 31 + Math.sin(now * 0.008) * 3, '#fff6ae');
      star(ctx, x + 24, y - 20, 8, 'white');
      orbit(ctx, x, y, 40, 40, 0, '#ffeead57', 2);
    }
    for (const u of state.units) {
      const p = players.find((p) => p.id === u.id);
      if (!p) continue;
      const v = view.get(u.id) || [u.x, u.y];
      v[0] += (u.x - v[0]) * 0.48;
      v[1] += (u.y - v[1]) * 0.48;
      view.set(u.id, v);
      ctx.globalAlpha = p.online ? 1 : 0.4;
      const color = colors[p.slot];
      if (u.id === link.id) orbit(ctx, v[0], v[1], 33, 33, 0, color + 'bd', 2);
      ship(ctx, v[0], v[1], u.a, color, 1.1);
      ctx.font = 'bold 21px system-ui, sans-serif';
      ctx.textAlign = 'center';
      ctx.fillStyle = '#fff';
      ctx.fillText(
        u.id === link.id ? '我' : p.name,
        clamp(v[0], 65, W - 65),
        v[1] + (v[1] > H - 60 ? -46 : 54),
        125
      );
      ctx.globalAlpha = 1;
    }
    frame = requestAnimationFrame(draw);
  }
  function paint() {
    if (!frame) frame = requestAnimationFrame(draw);
  }
  function aim(e) {
    const r = canvas.getBoundingClientRect();
    target = point(
      Math.round(((e.clientX - r.left) * W) / r.width),
      Math.round(((e.clientY - r.top) * H) / r.height)
    );
  }
  canvas.onpointerdown = (e) => {
    canvas.setPointerCapture(e.pointerId);
    aim(e);
  };
  canvas.onpointermove = (e) => {
    if (canvas.hasPointerCapture(e.pointerId)) aim(e);
  };
  window.addEventListener('keydown', (e) => {
    if (!$('arena').hidden && e.key.startsWith('Arrow') && state.phase === 'running') {
      keys.add(e.key);
      e.preventDefault();
    }
  });
  window.addEventListener('keyup', (e) => keys.delete(e.key));
  window.addEventListener('blur', () => keys.clear());
  document.addEventListener('visibilitychange', paint);
  $('play').onclick = () => {
    play();
    paint();
  };
  $('reset').onclick = finish;
  link.on('input', (m) => apply(m.from, m.data));
  link.on('state', (m) => {
    if (m.data.phase === 'countdown' && state.phase !== 'countdown') showArena();
    state = m.data;
    update();
    paint();
  });
  link.on('members', (m) => {
    members(m.players);
    paint();
  });
  link.on('ended', reset);
  link.on('bye', reset);
  link.on('interrupted', () => {
    clearInterval(timer);
    timer = 0;
    keys.clear();
    target = null;
  });
  return { paint };
}
