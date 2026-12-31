package link

import (
	"context"
	"io"
	"mime"
	"net/http"
	"regexp"
	"strconv"
	"strings"
	"time"
)

// File content is relayed only after the receiver chooses Save. Neither the
// room nor a peer can name paths on another device. Each direction gets a
// different single-use capability scoped to that peer's listener.
const maxFileSize = 512 << 20

var ticketPattern = regexp.MustCompile("^[a-zA-Z0-9_-]{32}$")

type transfer struct {
	id, ref, filename string
	size              int64
	from, to          *peer
	download, upload  string
	deadline          time.Time
	ctx               context.Context
	stop              context.CancelFunc
	data              chan upload
}
type upload struct {
	reader   io.Reader
	result   chan bool
	released chan struct{}
}

// The callback touches a live ResponseWriter. Wait for an already scheduled
// callback before returning it to net/http's connection pool.
func interruptOn(ctx context.Context, fn func()) func() {
	done := make(chan struct{})
	stop := context.AfterFunc(ctx, func() { defer close(done); fn() })
	return func() {
		if !stop() {
			<-done
		}
	}
}

func fileName(s string) string {
	name := strings.Map(func(r rune) rune {
		if strings.ContainsRune("/\\:*?\"<>|", r) {
			return '_'
		}
		return r
	}, clean(s, 120))
	return strings.Trim(name, ". ")
}

func (r *room) offer(c *peer, m command) {
	dest := r.players[m.To]
	name := fileName(m.Name)
	fail := func(why string) { c.send(msg{"op": "failed", "ref": clean(m.Id, 64), "message": why}) }
	if dest == nil || dest.conn == nil || dest.conn == c {
		fail("请选择其他在线设备")
		return
	}
	if name == "" || m.Size < 1 || m.Size > maxFileSize || len(m.Id) < 1 || len(m.Id) > 64 {
		fail("请选择非空文件，单个文件最大 512 MiB")
		return
	}
	n := 0
	for _, f := range r.offers {
		if f.from == c {
			if f.ref == m.Id {
				fail("请勿重复发送")
				return
			}
			n++
		}
	}
	if n >= 4 {
		fail("请先完成正在发送的文件")
		return
	}
	ctx, stop := context.WithCancel(context.Background())
	f := &transfer{id: token(), ref: m.Id, filename: name, size: m.Size, from: c, to: dest.conn,
		download: token(), deadline: time.Now().Add(2 * time.Minute), ctx: ctx, stop: stop, data: make(chan upload)}
	r.offers[f.id] = f
	c.send(msg{"op": "offered", "id": f.id, "ref": m.Id, "to": m.To, "name": name, "size": m.Size})
	f.to.send(msg{"op": "file", "id": f.id, "from": c.id, "name": name, "size": m.Size, "ticket": f.download})
}
func (r *room) cancel(c *peer, id string) {
	if f := r.offers[id]; f != nil && (f.from == c || f.to == c) {
		r.endTransfer(f, false)
	}
}
func (r *room) forgetTransfers(id string) {
	for _, f := range r.offers {
		if f.from.id == id || f.to.id == id {
			r.endTransfer(f, false)
		}
	}
}
func (r *room) endTransfer(f *transfer, ok bool) {
	if r.offers[f.id] != f {
		return
	}
	delete(r.offers, f.id)
	f.stop()
	packet := encode(msg{"op": "transferred", "id": f.id, "ok": ok})
	f.from.queue(packet)
	f.to.queue(packet)
}

func (e *endpoint) claim(ticket string, receive bool) *transfer {
	if !ticketPattern.MatchString(ticket) {
		return nil
	}
	p := e.panel
	p.mu.Lock()
	defer p.mu.Unlock()
	if p.room == nil {
		return nil
	}
	for _, f := range p.room.offers {
		if time.Now().After(f.deadline) {
			continue
		}
		if receive && f.to.ep == e && same(ticket, f.download) {
			f.download = ""
			f.upload = token()
			f.deadline = time.Now().Add(10 * time.Minute)
			f.from.send(msg{"op": "upload", "ref": f.ref, "id": f.id, "ticket": f.upload})
			f.to.send(msg{"op": "receiving", "id": f.id})
			return f
		}
		if !receive && f.from.ep == e && same(ticket, f.upload) {
			f.upload = ""
			return f
		}
	}
	return nil
}

func (e *endpoint) finish(f *transfer, ok bool) {
	p := e.panel
	p.mu.Lock()
	defer p.mu.Unlock()
	if p.room != nil {
		p.room.endTransfer(f, ok)
	}
}

func (e *endpoint) upload(w http.ResponseWriter, r *http.Request, ticket string) {
	f := e.claim(ticket, false)
	if f == nil {
		http.NotFound(w, r)
		return
	}
	if r.ContentLength != f.size {
		e.finish(f, false)
		http.Error(w, "文件长度不符", http.StatusBadRequest)
		return
	}
	control := http.NewResponseController(w)
	control.SetReadDeadline(f.deadline)
	control.SetWriteDeadline(f.deadline)
	// Do not return from this HTTP handler until the receiving handler has
	// finished with the request body, including on cancellation.
	u := upload{reader: r.Body, result: make(chan bool, 1), released: make(chan struct{})}
	select {
	case <-f.ctx.Done():
		http.Error(w, "文件传输已结束", http.StatusGone)
		return
	case <-r.Context().Done():
		e.finish(f, false)
		return
	case f.data <- u:
	}
	interrupt := interruptOn(f.ctx, func() { http.NewResponseController(w).SetReadDeadline(time.Now()) })
	ok := <-u.result
	interrupt()
	close(u.released)
	if ok {
		w.WriteHeader(http.StatusNoContent)
	} else {
		http.Error(w, "传输中断", http.StatusBadGateway)
	}
}

func (e *endpoint) receive(w http.ResponseWriter, r *http.Request, ticket string) {
	f := e.claim(ticket, true)
	if f == nil {
		http.NotFound(w, r)
		return
	}
	ok := false
	http.NewResponseController(w).SetWriteDeadline(f.deadline)
	defer func() { e.finish(f, ok) }()
	var u upload
	select {
	case u = <-f.data:
	case <-r.Context().Done():
		return
	case <-f.ctx.Done():
		http.Error(w, "已取消", http.StatusGone)
		return
	case <-time.After(25 * time.Second):
		http.Error(w, "发送端未响应", http.StatusGatewayTimeout)
		return
	}
	defer func() { u.result <- ok; <-u.released }()
	// Stop blocked reads/writes on cancellation (also when the user quits).
	interrupt := interruptOn(f.ctx, func() { http.NewResponseController(w).SetWriteDeadline(time.Now()) })
	defer interrupt()
	cancel := context.AfterFunc(r.Context(), f.stop)
	defer cancel()
	w.Header().Set("Content-Type", "application/octet-stream")
	w.Header().Set("Content-Length", strconv.FormatInt(f.size, 10))
	w.Header().Set("Content-Disposition", mime.FormatMediaType("attachment", map[string]string{"filename": f.filename}))
	w.Header().Set("Content-Security-Policy", "sandbox; default-src 'none'")
	n, err := io.CopyN(w, u.reader, f.size)
	ok = err == nil && n == f.size && f.ctx.Err() == nil
	if !ok && n == 0 {
		w.Header().Del("Content-Disposition")
		http.Error(w, "传输已中断", http.StatusBadGateway)
	}
}
