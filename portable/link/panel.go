// Package link hosts a small, opt-in LAN room. The operator and guests always
// use different listeners, even in loopback-only tests.
package link

import (
	"context"
	"crypto/rand"
	"crypto/subtle"
	"embed"
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"math/big"
	"net"
	"net/http"
	"net/netip"
	"strings"
	"sync"
	"time"

	"github.com/gorilla/websocket"
)

//go:embed web/*
var assets embed.FS

const (
	invitationLifetime = 5 * time.Minute
	pendingLifetime    = time.Minute
	resumeLifetime     = 30 * time.Second
	maxPending         = 8
	handshakeTimeout   = 6 * time.Second
	writeLimit         = 5 * time.Second
)

func token() string {
	b := make([]byte, 24)
	rand.Read(b)
	return base64.RawURLEncoding.EncodeToString(b)
}

func digits() string {
	n, err := rand.Int(rand.Reader, big.NewInt(1_000_000))
	if err != nil {
		panic(err)
	}
	return fmt.Sprintf("%06d", n.Int64())
}

func same(a, b string) bool {
	return b != "" && subtle.ConstantTimeCompare([]byte(a), []byte(b)) == 1
}

// Panel owns one local dashboard and at most one publicly reachable room.
// All mutations are serialized by mu. Network I/O runs outside that lock.
type Panel struct {
	mu          sync.Mutex
	admin       *endpoint
	owner       *peer
	key         string
	guest       string // Fixed peer for an optional local guest view.
	addresses   []string
	room        *room
	done        chan struct{}
	peers       map[*peer]struct{}
	ownerLost   time.Time
	discovering bool
}

type endpoint struct {
	panel    *Panel
	address  string
	server   *http.Server
	listener net.Listener
	local    bool
	slots    chan struct{}
}

func localAddress(ip netip.Addr) bool {
	return ip.Is4() && (ip.IsPrivate() || ip.IsLoopback() || ip.IsLinkLocalUnicast())
}

// Open starts only a loopback control surface. On Android the caller passes
// interface addresses from Java since Android can restrict netlink enumeration.
func Open(addresses []string) (*Panel, error) {
	return openPanel(addresses, "")
}

func openPanel(addresses []string, guest string) (*Panel, error) {
	if addresses == nil {
		addrs, _ := net.InterfaceAddrs()
		for _, a := range addrs {
			if n, ok := a.(*net.IPNet); ok {
				addresses = append(addresses, n.IP.String())
			}
		}
	}
	p := &Panel{key: token(), done: make(chan struct{}), peers: make(map[*peer]struct{}), guest: guest}
	seen := map[string]bool{}
	for _, s := range addresses {
		ip, err := netip.ParseAddr(s)
		if err == nil && localAddress(ip) && !ip.IsLoopback() && !seen[s] {
			seen[s] = true
			p.addresses = append(p.addresses, s)
		}
	}
	p.addresses = append(p.addresses, "127.0.0.1")
	var err error
	p.admin, err = p.listen("127.0.0.1", true)
	if err != nil {
		return nil, err
	}
	go p.tick()
	return p, nil
}

func (p *Panel) URL() string {
	if p.guest != "" {
		return "http://" + p.admin.address + "/#remote=" + p.guest + "&client=" + p.key
	}
	return "http://" + p.admin.address + "/#owner=" + p.key
}
func (p *Panel) Done() <-chan struct{} { return p.done }

func (p *Panel) Close() {
	p.mu.Lock()
	if p.closed() {
		p.mu.Unlock()
		return
	}
	close(p.done)
	p.stopRoom("房主已关闭互联")
	for c := range p.peers {
		c.stop("已退出伊布互联")
	}
	p.mu.Unlock()
	p.admin.server.Close()
}

func (p *Panel) closed() bool {
	select {
	case <-p.done:
		return true
	default:
		return false
	}
}

func (p *Panel) listen(ip string, local bool) (*endpoint, error) {
	l, err := net.Listen("tcp4", net.JoinHostPort(ip, "0"))
	if err != nil {
		return nil, err
	}
	e := &endpoint{panel: p, listener: l, address: l.Addr().String(), local: local, slots: make(chan struct{}, 32)}
	e.server = &http.Server{
		Handler: e, ReadHeaderTimeout: 5 * time.Second, IdleTimeout: 35 * time.Second,
		ReadTimeout: 12 * time.Second, WriteTimeout: 15 * time.Second, MaxHeaderBytes: 12 << 10,
	}
	go func() {
		err := e.server.Serve(l)
		if err != nil && !errors.Is(err, http.ErrServerClosed) {
			if local {
				p.Close()
				return
			}
			p.mu.Lock()
			if p.room != nil && p.room.endpoint == e {
				p.stopRoom("网络已断开，请重新建房")
			}
			p.mu.Unlock()
		}
	}()
	return e, nil
}

var static = map[string]string{
	"/":             "text/html; charset=utf-8",
	"/link.js":      "text/javascript; charset=utf-8",
	"/app.js":       "text/javascript; charset=utf-8",
	"/game.js":      "text/javascript; charset=utf-8",
	"/style.css":    "text/css; charset=utf-8",
	"/mark.svg":     "image/svg+xml",
	"/licenses.txt": "text/plain; charset=utf-8",
}

func (e *endpoint) ServeHTTP(w http.ResponseWriter, r *http.Request) {
	w.Header().Set("Cache-Control", "no-store")
	w.Header().Set("X-Content-Type-Options", "nosniff")
	w.Header().Set("Referrer-Policy", "no-referrer")
	w.Header().Set("X-Frame-Options", "DENY")
	w.Header().Set("Cross-Origin-Resource-Policy", "same-origin")
	w.Header().Set("Content-Security-Policy", "default-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'; img-src 'self' data:; style-src 'self'; script-src 'self'; connect-src 'self' ws://"+e.address)
	origin := r.Header.Get("Origin")
	remote, err := netip.ParseAddrPort(r.RemoteAddr)
	if err != nil || !localAddress(remote.Addr()) || r.Host != e.address || (origin != "" && origin != "http://"+e.address) ||
		(e.local && !remote.Addr().IsLoopback()) {
		http.Error(w, "仅允许同源局域网访问", http.StatusForbidden)
		return
	}
	isGet := r.Method == http.MethodGet
	if t, ok := static[r.URL.Path]; ok && isGet {
		file := "web" + r.URL.Path
		if file == "web/" {
			file = "web/index.html"
		}
		data, err := assets.ReadFile(file)
		if err != nil {
			http.NotFound(w, r)
			return
		}
		w.Header().Set("Content-Type", t)
		w.Write(data)
		return
	}
	switch {
	case isGet && r.URL.Path == "/socket" && origin != "" && websocket.IsWebSocketUpgrade(r):
		e.upgrade(w, r, remote.Addr().String())
	case isGet && strings.HasPrefix(r.URL.Path, "/receive/"):
		if e.panel.guest != "" {
			e.guestFile(w, r, "/receive/")
			return
		}
		e.receive(w, r, strings.TrimPrefix(r.URL.Path, "/receive/"))
	case r.Method == http.MethodPost && strings.HasPrefix(r.URL.Path, "/send/") && origin != "" && r.Header.Get("X-Eevee-Link") == "1":
		if e.panel.guest != "" {
			e.guestFile(w, r, "/send/")
			return
		}
		e.upload(w, r, strings.TrimPrefix(r.URL.Path, "/send/"))
	default:
		http.NotFound(w, r)
	}
}

// Transport has a bounded reliable message queue. State snapshots use a
// separate, overwriteable slot so slow screens don't accumulate stale frames.
type peer struct {
	ep        *endpoint
	ws        *websocket.Conn
	ip        string
	out       chan []byte
	latest    chan []byte
	closed    chan string
	finished  bool
	id        string
	lastScan  time.Time
	allowance bucket
}

type msg map[string]any

func encode(m msg) []byte {
	b, err := json.Marshal(m)
	if err != nil {
		panic(err)
	}
	return b
}

func (c *peer) send(m msg) { c.queue(encode(m)) }
func (c *peer) queue(b []byte) {
	if c.finished {
		return
	}
	select {
	case c.out <- b:
	default:
		c.stop("连接拥堵，请重新连接")
	}
}
func (c *peer) snapshot(b []byte) {
	select {
	case <-c.latest:
	default:
	}
	c.latest <- b
}
func (c *peer) stop(reason string) {
	if !c.finished {
		c.finished = true
		c.closed <- reason
	}
}

func (c *peer) writer() {
	ticker := time.NewTicker(10 * time.Second)
	defer ticker.Stop()
	defer c.ws.Close()
	for {
		var b []byte
		select {
		case b = <-c.out:
			// Send admission and team updates before the first state.
		default:
			select {
			case reason := <-c.closed:
				if reason != "" {
					c.ws.SetWriteDeadline(time.Now().Add(time.Second))
					c.ws.WriteMessage(websocket.TextMessage, encode(msg{"op": "bye", "message": reason}))
				}
				c.ws.WriteControl(websocket.CloseMessage, websocket.FormatCloseMessage(websocket.CloseNormalClosure, ""), time.Now().Add(time.Second))
				return
			case b = <-c.out:
			case b = <-c.latest:
			case <-ticker.C:
				if c.ws.WriteControl(websocket.PingMessage, nil, time.Now().Add(writeLimit)) != nil {
					return
				}
				continue
			}
		}
		c.ws.SetWriteDeadline(time.Now().Add(writeLimit))
		if c.ws.WriteMessage(websocket.TextMessage, b) != nil {
			return
		}
	}
}

func (e *endpoint) upgrade(w http.ResponseWriter, r *http.Request, ip string) {
	if e.panel.guest != "" && !same(e.panel.key, r.URL.Query().Get("client")) {
		http.Error(w, "请从伊布互联打开访客页", http.StatusForbidden)
		return
	}
	select {
	case e.slots <- struct{}{}:
		defer func() { <-e.slots }()
	default:
		http.Error(w, "连接已满", 429)
		return
	}
	u := websocket.Upgrader{HandshakeTimeout: handshakeTimeout, ReadBufferSize: 4096, WriteBufferSize: 4096}
	ws, err := u.Upgrade(w, r, nil)
	if err != nil {
		return
	}
	c := &peer{ep: e, ws: ws, ip: ip, out: make(chan []byte, 48), latest: make(chan []byte, 1), closed: make(chan string, 1)}
	p := e.panel
	if p.guest != "" {
		p.guestSocket(r.Context(), ws)
		return
	}
	p.mu.Lock()
	if p.closed() || (!e.local && (p.room == nil || p.room.endpoint != e)) {
		p.mu.Unlock()
		ws.Close()
		return
	}
	p.peers[c] = struct{}{}
	p.mu.Unlock()
	go c.writer()
	defer func() {
		p.mu.Lock()
		delete(p.peers, c)
		p.disconnect(c)
		c.stop("")
		p.mu.Unlock()
	}()
	ws.SetReadLimit(24 << 10)
	ws.SetReadDeadline(time.Now().Add(handshakeTimeout))
	ws.SetPongHandler(func(string) error { return ws.SetReadDeadline(time.Now().Add(32 * time.Second)) })
	for {
		kind, b, err := ws.ReadMessage()
		if err != nil {
			return
		}
		var m command
		if kind != websocket.TextMessage || json.Unmarshal(b, &m) != nil {
			return
		}
		p.mu.Lock()
		if !c.finished {
			if !c.allowance.allow(time.Now(), 100, 150) {
				c.stop("消息过于频繁，请稍后重试")
			} else if c.id == "" {
				p.hello(c, m)
				if c.id != "" {
					ws.SetReadDeadline(time.Now().Add(32 * time.Second))
				}
			} else {
				p.handle(c, m)
			}
		}
		done := c.finished
		p.mu.Unlock()
		if done {
			return
		}
	}
}

type bucket struct {
	last   time.Time
	tokens float64
}

func (b *bucket) allow(now time.Time, rate, burst float64) bool {
	if b.last.IsZero() {
		b.tokens = burst
	}
	b.tokens = min(burst, b.tokens+now.Sub(b.last).Seconds()*rate)
	b.last = now
	if b.tokens < 1 {
		return false
	}
	b.tokens--
	return true
}

// graceStop lets a just-finished download and pending HTTP responses settle.
func (e *endpoint) graceStop() {
	e.listener.Close()
	ctx, cancel := context.WithTimeout(context.Background(), time.Second)
	defer cancel()
	if e.server.Shutdown(ctx) != nil {
		e.server.Close()
	}
}
