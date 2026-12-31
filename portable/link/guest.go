package link

import (
	"context"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"net/netip"
	"strconv"
	"strings"
	"time"

	"github.com/gorilla/websocket"
)

// OpenGuest serves only bundled assets on loopback. The app never embeds a
// page supplied by the LAN. A user's tap selects one specific private IPv4
// room. Only room messages and ticketed file bodies can cross that boundary.
func OpenGuest(address string) (*Panel, error) {
	a, err := netip.ParseAddrPort(address)
	if err != nil || !localAddress(a.Addr()) || a.Addr().IsLoopback() || a.Port() < 1024 || a.String() != address {
		return nil, errors.New("请选择局域网房间")
	}
	return openPanel([]string{}, address)
}

func (p *Panel) guestSocket(parent context.Context, local *websocket.Conn) {
	defer local.Close()
	ctx, cancel := context.WithCancel(parent)
	defer cancel()
	go func() {
		select {
		case <-p.done:
			cancel()
		case <-ctx.Done():
		}
	}()
	dial := websocket.Dialer{HandshakeTimeout: handshakeTimeout}
	remote, response, err := dial.DialContext(ctx, "ws://"+p.guest+"/socket",
		http.Header{"Origin": {"http://" + p.guest}})
	if err != nil {
		if response != nil {
			response.Body.Close()
		}
		local.SetWriteDeadline(time.Now().Add(writeLimit))
		local.WriteJSON(msg{"op": "bye", "message": "房间未响应，请核对地址或重新搜索。"})
		return
	}
	defer remote.Close()
	stop := context.AfterFunc(ctx, func() { local.Close(); remote.Close() })
	defer stop()
	// Android may suspend JavaScript timers while the user picks a file.
	// Keep both WebSockets alive independently of foreground UI timers.
	go func() {
		ticker := time.NewTicker(12 * time.Second)
		defer ticker.Stop()
		for {
			select {
			case <-ctx.Done():
				return
			case <-ticker.C:
				for _, c := range []*websocket.Conn{local, remote} {
					if c.WriteControl(websocket.PingMessage, nil, time.Now().Add(writeLimit)) != nil {
						cancel()
						return
					}
				}
			}
		}
	}()
	go func() {
		defer cancel()
		relayMessages(local, remote, true)
	}()
	relayMessages(remote, local, false)
}

func relayMessages(src, dest *websocket.Conn, outgoing bool) {
	src.SetReadLimit(24 << 10)
	src.SetPongHandler(func(string) error { return src.SetReadDeadline(time.Now().Add(40 * time.Second)) })
	for {
		src.SetReadDeadline(time.Now().Add(40 * time.Second))
		kind, data, err := src.ReadMessage()
		if err != nil || kind != websocket.TextMessage {
			return
		}
		var header struct{ Op string }
		if json.Unmarshal(data, &header) != nil {
			return
		}
		if outgoing {
			switch header.Op {
			case "ping", "join", "resume", "input", "leave", "offer", "cancel":
			default:
				return
			}
		} else {
			switch header.Op {
			case "pong", "waiting", "ready", "members", "state", "bye", "error",
				"file", "offered", "upload", "receiving", "transferred", "failed":
			default:
				return
			}
		}
		dest.SetWriteDeadline(time.Now().Add(writeLimit))
		if dest.WriteMessage(kind, data) != nil {
			return
		}
	}
}

// Never forward browser headers, query strings, redirects, or response HTML.
// Session cancellation interrupts network I/O, including in-progress uploads.
func (e *endpoint) guestFile(w http.ResponseWriter, r *http.Request, prefix string) {
	ticket := strings.TrimPrefix(r.URL.Path, prefix)
	upload := r.Method == http.MethodPost
	if !ticketPattern.MatchString(ticket) || (upload && (r.ContentLength < 1 || r.ContentLength > maxFileSize)) {
		http.NotFound(w, r)
		return
	}
	deadline := time.Now().Add(10 * time.Minute)
	control := http.NewResponseController(w)
	control.SetReadDeadline(deadline)
	control.SetWriteDeadline(deadline)
	var body io.Reader
	if upload {
		body = r.Body
	}
	base := "http://" + e.panel.guest
	req, err := http.NewRequestWithContext(r.Context(), r.Method, base+prefix+ticket, body)
	if err != nil {
		http.NotFound(w, r)
		return
	}
	if upload {
		req.ContentLength = r.ContentLength
		req.Header.Set("Origin", base)
		req.Header.Set("X-Eevee-Link", "1")
		req.Header.Set("Content-Type", "application/octet-stream")
	}
	// A transfer has one HTTP request and no reason to retain its connection.
	tr := &http.Transport{DisableCompression: true, DisableKeepAlives: true, ResponseHeaderTimeout: 35 * time.Second, MaxResponseHeaderBytes: 16 << 10}
	ctx, cancel := context.WithDeadline(r.Context(), deadline)
	defer cancel()
	resp, err := tr.RoundTrip(req.WithContext(ctx))
	if err != nil {
		http.Error(w, "房间未响应", http.StatusBadGateway)
		return
	}
	defer resp.Body.Close()
	if resp.StatusCode == 404 {
		http.NotFound(w, r)
		return
	}
	if upload && resp.StatusCode == http.StatusNoContent {
		w.WriteHeader(http.StatusNoContent)
		return
	}
	if upload || resp.StatusCode != http.StatusOK || resp.Header.Get("Content-Type") != "application/octet-stream" ||
		resp.ContentLength < 1 || resp.ContentLength > maxFileSize {
		http.Error(w, "文件传输已结束", http.StatusBadGateway)
		return
	}
	w.Header().Set("Content-Type", "application/octet-stream")
	w.Header().Set("Content-Length", strconv.FormatInt(resp.ContentLength, 10))
	w.Header().Set("Content-Disposition", "attachment")
	w.Header().Set("Content-Security-Policy", "sandbox; default-src 'none'")
	if _, err := io.CopyN(w, resp.Body, resp.ContentLength); err != nil {
		panic(http.ErrAbortHandler)
	}
}
