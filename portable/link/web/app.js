import { Link } from './link.js';
import { cover, game } from './game.js';

const $ = (id) => document.getElementById(id);
const link = new Link();
const tabs = ['lobby', 'arena', 'files'];
let players = [],
  invite,
  expiry,
  toastTimer,
  tab = 'lobby',
  lastRoom = '';
let destination = '',
  preferred = '',
  shared = false;
const outgoing = new Map(),
  transfers = new Map();

function node(tag, text = '', cls = '') {
  const e = document.createElement(tag);
  e.textContent = text;
  e.className = cls;
  return e;
}
function button(text, fn, cls = 'quiet') {
  const el = node('button', text, cls);
  el.onclick = fn;
  return el;
}
function toast(message) {
  $('toast').textContent = message;
  $('toast').hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => ($('toast').hidden = true), 4000);
}
function status(text, online = false) {
  $('status').textContent = text;
  $('status').className = online ? 'online' : '';
}
function notice(text = '') {
  $('notice').textContent = text;
  $('notice').hidden = !text;
}
function ask(title, content, action, fn) {
  $('detailTitle').textContent = title;
  const block = $('detailText');
  block.textContent = '';
  for (const item of content) block.append(typeof item === 'string' ? node('p', item) : item);
  $('confirm').hidden = !fn;
  $('confirm').textContent = action || '';
  $('confirm').onclick = () => {
    $('dialog').close();
    fn?.();
  };
  $('dismiss').textContent = fn ? '取消' : '知道了';
  if (!$('dialog').open) $('dialog').showModal();
}
$('dismiss').onclick = () => $('dialog').close();
$('help').onclick = () => {
  const license = button(
    '开源许可',
    async () => {
      try {
        const text = await (await fetch('/licenses.txt')).text();
        ask('开源许可', [node('pre', text, 'license')], '返回说明', () => $('help').click());
      } catch {
        toast('暂时无法加载许可信息');
      }
    },
    'plain'
  );
  ask('如何联机', [
    '1. 让设备连上同一个可信 Wi-Fi，或连接房主的热点。访客网络可能不允许设备互访。',
    '2. 房主选择与朋友相通的网络，创建房间。其他人用手机相机扫码，或在浏览器中输入房间地址和入房码。',
    '3. 对照双方屏幕上的四位数字，由房主同意。加入后可以玩追星赛或互传文件。',
    '请保持房主页面打开。传输未加密，切勿发送敏感文件。退出后需重新建房。',
    license,
  ]);
};
function choose(group, current) {
  for (const b of $(group).children) {
    const yes = b.dataset.view === current;
    b.classList.toggle('selected', yes);
    b.setAttribute('aria-pressed', String(yes));
  }
}
function setup(view) {
  closeQR();
  $('start').hidden = false;
  $('room').hidden = true;
  $('choices').hidden = !link.owner;
  $('leave').hidden = true;
  $('requests').hidden = true;
  for (const id of ['join', 'waiting', 'create', 'discover']) $(id).hidden = view !== id;
  choose('choices', view);
  $('openRoom').disabled = $('apply').disabled = false;
  notice();
  if (view === 'discover') scan();
}
function show(view) {
  for (const id of tabs) $(id).hidden = id !== view;
  tab = view;
  choose('tabs', view);
  if (view === 'files') $('badge').hidden = true;
  if (view === 'arena') arena.paint();
}
const arena = game(link, () => show('arena'));
cover();
window.addEventListener('link-apk-ready', () => {
  shared = true;
  $('sendShared').hidden = false;
  $('sendShared').disabled = $('choose').disabled;
  $('sharedTip').hidden = link.ready;
  if (link.ready) show('files');
});
for (const b of $('choices').children) b.onclick = () => setup(b.dataset.view);
for (const b of $('tabs').children) b.onclick = () => show(b.dataset.view);
$('enterGame').onclick = () => show('arena');
$('leave').onclick = () =>
  ask(
    link.owner ? '解散房间？' : '离开房间？',
    [
      link.owner
        ? '所有设备将断开，正在进行的传输也会停止。'
        : '正在传输的文件会中断，返回时需要重新加入。',
    ],
    link.owner ? '确认解散' : '离开',
    () => link.leave()
  );

function promptJoin() {
  setup('join');
  status('等待加入');
  $('joiningAddress').textContent = link.remote || location.host;
  $('returnHome').hidden = !link.remote;
  $('browserDownload').hidden = !!link.remote || !/Android|iPhone|iPad/i.test(navigator.userAgent);
  $('guestName').value = $('guestName').value || '玩家' + Math.floor(100 + Math.random() * 900);
  $('pin').hidden = !!link.invitation;
  $('code').required = !link.invitation;
  $('code').value = '';
}
link.on('prompt', promptJoin);
link.on('panel', (m) => {
  status('本机就绪', true);
  setup('create');
  const sel = $('address');
  sel.textContent = '';
  for (const ip of m.addresses) sel.add(new Option(ip === '127.0.0.1' ? '仅本机试用' : ip, ip));
  sel.onchange = () => {
    $('netTip').textContent =
      sel.value === '127.0.0.1'
        ? '此模式只能在本机打开邀请链接。若要连接其他设备，请连上 Wi-Fi 后重新启动。'
        : '朋友需连接同一个 Wi-Fi 或你的手机热点。';
  };
  sel.onchange();
});
$('create').onsubmit = (e) => {
  e.preventDefault();
  const name = $('hostName').value.trim();
  if (!name) return notice('请填写昵称');
  $('openRoom').disabled = link.send('create', {
    addr: $('address').value,
    name,
    limit: Number($('limit').value),
  });
};
$('join').onsubmit = (e) => {
  e.preventDefault();
  const name = $('guestName').value.trim();
  if (!name) return notice('请填写昵称');
  $('apply').disabled = true;
  notice('正在申请…');
  link.join(name, $('code').value.trim());
};
$('cancel').onclick = () => link.leave();
link.on('waiting', (m) => {
  setup('waiting');
  $('check').textContent = m.check;
  status('等待确认');
});
link.on('requests', (m) => {
  if (m.requests.length) closeQR();
  const box = $('requests');
  box.textContent = '';
  box.hidden = !m.requests.length;
  for (const q of m.requests) {
    const row = node('div', '', 'row');
    const info = node('div');
    info.append(node('b', q.name + ' 申请加入'), node('p', '核对码 ' + q.check, 'note'));
    row.append(
      info,
      button('拒绝', () => link.send('deny', { id: q.id })),
      button('同意', () => link.send('approve', { id: q.id }), 'primary')
    );
    box.append(row);
  }
});
link.on('ready', (m) => {
  $('sharedTip').hidden = true;
  status('已连接', true);
  $('room').hidden = false;
  $('start').hidden = true;
  $('leave').hidden = false;
  $('leave').textContent = link.owner ? '解散' : '离开';
  $('invitation').hidden = !link.owner;
  $('lobby').classList.toggle('guest', !link.owner);
  if (lastRoom !== m.room) {
    preferred = destination = '';
    show(link.owner ? 'lobby' : 'arena');
    clearTransfers();
  } else show(tab);
  lastRoom = m.room;
});
function updateTimer() {
  if (!link.owner || !invite) return;
  const time = Math.max(0, Math.ceil((expiry - Date.now()) / 1000));
  $('ttl').textContent = time
    ? Math.floor(time / 60) + ' 分 ' + String(time % 60).padStart(2, '0') + ' 秒后失效'
    : '邀请已关闭，刷新后可重新加入';
  $('qrArea').hidden = $('lock').hidden = !time;
  if (!time) closeQR();
}
function closeQR() {
  if ($('largeQR') && $('dialog').open) $('dialog').close();
}
$('zoomQR').onclick = () => {
  if (!link.owner || !link.ready || !invite || Date.now() >= expiry) return;
  const image = node('img');
  image.id = 'largeQR';
  image.src = $('qr').src;
  image.alt = '放大的房间二维码';
  ask($('inviteTitle').textContent, [image, '入房码 ' + $('digits').textContent]);
  $('dismiss').textContent = '收起';
};
setInterval(updateTimer, 1000);
link.on('invite', (m) => {
  closeQR();
  invite = m;
  expiry = Date.now() + m.ttl;
  const local = m.url.startsWith('http://127.');
  $('inviteTitle').textContent = local ? '本机试用' : '扫码加入';
  $('instructions').textContent = local
    ? '其他设备无法加入。复制链接到本机浏览器的新标签页试用。'
    : '朋友用相机扫码，或打开下方地址输入入房码。';
  if (m.ttl > 0) {
    $('qr').src = 'data:image/png;base64,' + m.qr;
    $('digits').textContent = m.code.slice(0, 3) + ' ' + m.code.slice(3);
  }
  $('roomAddress').textContent = m.url;
  updateTimer();
});
$('renew').onclick = () => link.send('rotate');
$('lock').onclick = () => link.send('lock');
$('copy').onclick = async () => {
  try {
    await navigator.clipboard.writeText(invite.join);
    toast('已复制邀请链接');
  } catch {
    const input = node('input');
    input.value = invite.join;
    input.readOnly = true;
    ask('复制邀请链接', [input, '仅分享给信任的朋友。']);
    input.select();
  }
};
function scan() {
  $('results').textContent = '正在搜索附近的房间…';
  $('scan').disabled = true;
  link.send('discover');
  setTimeout(() => ($('scan').disabled = false), 2100);
}
$('scan').onclick = scan;
link.on('nearby', (m) => {
  const list = $('results');
  list.textContent = '';
  if (!m.rooms.length) list.textContent = '未发现房间，可以直接扫码或输入地址。';
  for (const room of m.rooms) {
    const el = node('a', room + '  ↗', 'roomLink');
    el.href = 'http://' + room + '/';
    list.append(el);
  }
});
$('manual').oninput = () => {
  const a = $('visit');
  a.removeAttribute('href');
  a.classList.add('disabled');
  const match = $('manual')
    .value.trim()
    .match(/^(?:http:\/\/)?(\d{1,3}(?:\.\d{1,3}){3}):(\d{4,5})\/?(?:#join=([A-Za-z0-9_-]{32}))?$/);
  if (!match) return;
  const parts = match[1].split('.').map(Number),
    port = Number(match[2]);
  if (parts.join('.') !== match[1] || parts.some((n) => n > 255) || port < 1024 || port > 65535) return;
  const [x, y] = parts;
  if (
    x !== 10 &&
    !(x === 192 && y === 168) &&
    !(x === 172 && y >= 16 && y < 32) &&
    !(x === 169 && y === 254)
  )
    return;
  a.href = 'http://' + match[1] + ':' + port + '/' + (match[3] ? '#join=' + match[3] : '');
  a.classList.remove('disabled');
};
link.on('members', (m) => {
  players = m.players;
  const slot = players.length + ' / ' + link.limit;
  $('count').textContent = players.length;
  $('slots').textContent = slot;
  $('members').textContent = '';
  const select = $('recipient');
  select.textContent = '';
  for (const p of players) {
    const mine = p.id === link.id;
    const row = node('div', '', 'person row');
    const icon = node('span', Array.from(p.name)[0], 'avatar c' + p.slot);
    const title = node('b', p.name + (mine ? '（我）' : ''));
    row.append(icon, title, node('small', !p.online ? '重连中' : p.id === 'host' ? '房主' : '在线'));
    if (link.owner && !mine)
      row.append(
        button(
          '移除',
          () =>
            ask('移除成员？', [p.name + ' 将断开连接。'], '移除', () =>
              link.send('remove', { id: p.id })
            ),
          'plain'
        )
      );
    $('members').append(row);
    if (p.online && !mine) select.add(new Option(p.name + ' · ' + (p.slot + 1) + ' 号', p.id));
  }
  select.disabled = !select.length;
  if (!preferred && select.length === 1) preferred = select.value;
  if (Array.from(select.options).some((o) => o.value === preferred)) {
    select.value = preferred;
  } else {
    const prompt = new Option(select.length ? '请选择接收设备' : '等待其他设备加入', '');
    prompt.disabled = true;
    select.add(prompt, 0);
    select.value = '';
  }
  $('sendShared').disabled = $('choose').disabled = !select.value;
  select.onchange = () => {
    preferred = select.value;
    $('sendShared').disabled = $('choose').disabled = !preferred || !link.ready;
  };
  $('hint').textContent =
    players.length === 1 ? '等待朋友加入，也可以先单人练习。' : '游戏由房主开始，请保持页面打开。';
});
link.on('pong', (m) => {
  if (!link.ready) return;
  $('latency').textContent = link.owner
    ? '本机主持'
    : '往返 ' + Math.max(0, Date.now() - Number(m.id)) + ' ms';
});
link.on('error', (m) => {
  $('openRoom').disabled = false;
  if (link.ready) toast(m.message);
  else notice(m.message);
});
link.on('interrupted', () => {
  closeQR();
  status('正在重连');
  $('requests').hidden = true;
  if (link.room) {
    for (const { detail, actions } of transfers.values()) {
      detail.textContent = '连接已断开，请重新发送';
      actions.remove();
    }
    for (const t of transfers.values()) t.xhr?.abort();
    transfers.clear();
    outgoing.clear();
    $('choose').disabled = $('sendShared').disabled = true;
  }
});
link.on('bye', (m) => {
  lastRoom = '';
  clearTransfers();
  if (link.owner) {
    setup('');
    $('choices').hidden = true;
    status('已断开');
  } else {
    link.invitation = '';
    promptJoin();
  }
  notice(m.message);
});
link.on('ended', (m) => {
  lastRoom = '';
  invite = null;
  clearTransfers();
  setup('create');
  $('sharedTip').hidden = !shared;
  status('本机就绪', true);
  toast(m.message);
});

function clearTransfers() {
  for (const t of transfers.values()) t.xhr?.abort();
  transfers.clear();
  outgoing.clear();
  $('transfers').textContent = '';
  $('badge').hidden = true;
}
function fileSize(n) {
  return n < 1024
    ? n + ' B'
    : n < 1048576
      ? (n / 1024).toFixed(1) + ' KiB'
      : (n / 1048576).toFixed(1) + ' MiB';
}
// The device list can change while the system file picker is open. Never
// redirect a pending send to a different device when the first one leaves.
function pick(id) {
  destination = $('recipient').value;
  $(id).click();
}
$('choose').onclick = () => pick('picker');
$('sendShared').onclick = () => pick('sharedPicker');
$('sharedPicker').onchange = () => {
  const files = Array.from($('sharedPicker').files),
    to = destination;
  $('sharedPicker').value = '';
  $('sendShared').hidden = true;
  shared = false;
  const recipient = players.find((p) => p.id === to && p.online);
  if (!recipient || !files.length) return toast('无法发送，请重新选择设备和文件');
  ask(
    '发送给 ' + recipient.name + ' · ' + (recipient.slot + 1) + ' 号？',
    [files[0].name + ' · ' + fileSize(files[0].size), '对方可以保存安装包，伊布互联不会自动安装。'],
    '发送',
    () => sendFiles(files, to)
  );
};
$('picker').onchange = () => {
  const files = Array.from($('picker').files);
  $('picker').value = '';
  sendFiles(files, destination);
};
function sendFiles(files, to) {
  if (!files.length) return;
  if (!link.ready || !players.some((p) => p.id === to && p.online))
    return toast('对方已离开，请重新选择设备');
  if (files.length + outgoing.size > 4) return toast('最多同时发送 4 个文件');
  for (const file of files) {
    if (!file.size || file.size > 512 * 1024 * 1024) {
      toast('文件为空或超过 512 MiB');
      continue;
    }
    const id = Array.from(crypto.getRandomValues(new Uint32Array(4))).join('-');
    if (link.send('offer', { id, to, name: file.name, size: file.size })) outgoing.set(id, file);
    else toast('连接中断，请稍后重试');
  }
}
function makeTransfer(m) {
  const received = m.op === 'file';
  const other = players.find((p) => p.id === (m.from || m.to));
  const row = node('article', '', 'transfer');
  const peer = other ? other.name + ' · ' + (other.slot + 1) + ' 号' : '其他设备';
  const summary = (received ? '来自 ' : '发给 ') + peer + ' · ' + fileSize(m.size);
  const detail = node('p', received ? '等待接收 · 两分钟有效' : '等待对方保存', 'note');
  const actions = node('div', '', 'row');
  actions.append(button(received ? '拒绝' : '取消', () => link.send('cancel', { id: m.id }), 'plain'));
  if (received) {
    const a = node('a', '保存', 'quiet');
    a.href = '/receive/' + m.ticket + '?name=' + encodeURIComponent(m.name);
    actions.append(a);
    $('badge').hidden = tab === 'files';
    if (tab !== 'files') toast('收到文件，请到「传文件」查看');
  }
  row.append(node('b', m.name), node('div', summary, 'note'), detail, actions);
  $('transfers').prepend(row);
  transfers.set(m.id, { ref: m.ref, row, actions, detail });
}
link.on('offered', makeTransfer);
link.on('file', makeTransfer);
link.on('failed', (m) => {
  outgoing.delete(m.ref);
  toast(m.message);
});
link.on('receiving', (m) => {
  const t = transfers.get(m.id);
  if (!t) return;
  t.actions.querySelector('a')?.remove();
  t.detail.textContent = '正在接收…';
});
link.on('upload', (m) => {
  const file = outgoing.get(m.ref),
    t = transfers.get(m.id);
  if (!file || !t) {
    link.send('cancel', { id: m.id });
    return;
  }
  const xhr = (t.xhr = new XMLHttpRequest());
  xhr.open('POST', '/send/' + m.ticket);
  xhr.setRequestHeader('X-Eevee-Link', '1');
  xhr.setRequestHeader('Content-Type', 'application/octet-stream');
  xhr.upload.onprogress = (e) => {
    if (transfers.has(m.id))
      t.detail.textContent = '正在发送 ' + Math.floor((e.loaded / file.size) * 100) + '%';
  };
  xhr.onerror = () => link.send('cancel', { id: m.id });
  xhr.onload = () => {
    if (xhr.status !== 204) link.send('cancel', { id: m.id });
  };
  xhr.send(file);
});
link.on('transferred', (m) => {
  const t = transfers.get(m.id);
  if (!t) return;
  if (!m.ok) t.xhr?.abort();
  t.actions.remove();
  t.row.classList.add('finished');
  t.detail.textContent = m.ok ? '传输完成' : '已取消、过期或连接中断';
  outgoing.delete(t.ref);
  transfers.delete(m.id);
  const history = $('transfers').querySelectorAll('.finished');
  if (history.length > 12) history[history.length - 1].remove();
});
link.open();
