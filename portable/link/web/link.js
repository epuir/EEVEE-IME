// Browser transport for a trusted application shell. Untrusted works must
// receive a scoped input/state adapter, never the operator key or this socket.
export class Link extends EventTarget {
  constructor() {
    super();
    const hash = new URLSearchParams(location.hash.slice(1));
    if (location.hash) history.replaceState(null, '', '/');
    if (hash.has('owner')) save('owner', hash.get('owner'));
    this.remote = hash.get('remote') || '';
    this.client = this.remote ? hash.get('client') : '';
    this.ownerKey = hash.has('join') || this.remote ? '' : hash.get('owner') || load('owner');
    this.invitation = hash.get('join') || '';
    if (this.invitation) save('member', '');
    this.owner = !!this.ownerKey;
    this.id = '';
    this.room = '';
    this.rev = 0;
    this.resume = load('member');
    this.ready = false;
    this.ping = null;
    this.socket = null;
    this.retry = 0;
    this.timer = null;
  }
  on(type, handler) {
    const wrap = (e) => handler(e.detail);
    this.addEventListener(type, wrap);
    return () => this.removeEventListener(type, wrap);
  }
  emit(type, detail) {
    this.dispatchEvent(new CustomEvent(type, { detail }));
  }
  open() {
    if (this.owner || this.resume) this.connect();
    else this.emit('prompt');
  }
  join(name, code) {
    this.retry = 0;
    this.connect({ op: 'join', name, key: this.invitation || code });
  }
  connect(join) {
    this.detach();
    const query = this.client ? '?client=' + encodeURIComponent(this.client) : '';
    const ws = (this.socket = new WebSocket('ws://' + location.host + '/socket' + query));
    const timeout = setTimeout(() => ws.close(), 8000);
    ws.onopen = () => {
      clearTimeout(timeout);
      if (this.owner) this.send('hello', { key: this.ownerKey });
      else if (join) this.send('join', join);
      else if (this.resume) {
        const [id, resume] = this.resume.split('.');
        this.send('resume', { id, resume });
      }
      this.ping = setInterval(() => this.send('ping', { id: String(Date.now()) }), 3500);
    };
    ws.onmessage = (e) => this.receive(JSON.parse(e.data));
    ws.onclose = () => {
      clearTimeout(timeout);
      if (ws !== this.socket) return;
      this.detach();
      this.emit('interrupted');
      if ((this.owner || this.resume) && this.retry < 10) {
        this.timer = setTimeout(() => this.connect(), Math.min(2400, 350 * ++this.retry));
      } else {
        this.end('连接已断开，请检查网络并重新进入房间。');
      }
    };
  }
  receive(m) {
    if (!this.owner && ['panel', 'invite', 'nearby', 'requests', 'input', 'ended'].includes(m.op)) return;
    if ((m.op === 'upload' || m.op === 'file') && !/^[A-Za-z0-9_-]{32}$/.test(m.ticket)) return;
    if (m.op === 'bye') {
      this.end(m.message);
      return;
    }
    if (m.op === 'panel' || m.op === 'ready') this.retry = 0;
    if (m.op === 'ready') {
      this.limit = m.limit;
      this.id = m.id;
      this.room = m.room;
      this.rev = 0;
      this.ready = true;
      if (!this.owner) {
        this.resume = m.id + '.' + m.resume;
        save('member', this.resume);
        this.invitation = '';
      }
    }
    if (m.op === 'ended') {
      this.id = this.room = '';
      this.ready = false;
    }
    if (m.op === 'state') {
      if (!this.ready || m.rev <= this.rev) return;
      this.rev = m.rev;
    }
    this.emit(m.op, m);
  }
  input(data) {
    if (this.ready) this.send('input', { data });
  }
  broadcast(data) {
    if (this.ready && this.owner) this.send('state', { data });
  }
  send(op, fields = {}) {
    if (!this.socket || this.socket.readyState !== WebSocket.OPEN) return false;
    if (this.socket.bufferedAmount > 96 * 1024 && (op === 'input' || op === 'state')) return false;
    this.socket.send(JSON.stringify({ ...fields, op }));
    return true;
  }
  leave() {
    if (this.owner) this.send('close');
    else {
      this.send('leave');
      this.end('已退出，请重新扫码或输入入房码。');
    }
  }
  end(message) {
    this.detach();
    this.resume = this.room = this.id = '';
    save('member', '');
    this.emit('bye', { message });
  }
  detach() {
    clearTimeout(this.timer);
    clearInterval(this.ping);
    this.ready = false;
    if (this.socket) {
      this.socket.onclose = this.socket.onmessage = this.socket.onopen = null;
      this.socket.close();
      this.socket = null;
    }
  }
}
function save(key, value) {
  try {
    if (value) sessionStorage.setItem(key, value);
    else sessionStorage.removeItem(key);
  } catch {
    /* A private tab can stay connected without persistence. */
  }
}
function load(key) {
  try {
    return sessionStorage.getItem(key) || '';
  } catch {
    return '';
  }
}
