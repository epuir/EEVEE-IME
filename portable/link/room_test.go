package link

import (
	"bytes"
	"encoding/json"
	"github.com/gorilla/websocket"
	"io"
	"net/http"
	"net/netip"
	"strings"
	"testing"
	"time"
)

type testClient struct {
	t   *testing.T
	ws  *websocket.Conn
	url string
}

func dial(t *testing.T, addr string) *testClient {
	t.Helper()
	conn, _, err := websocket.DefaultDialer.Dial("ws://"+addr+"/socket", http.Header{"Origin": {"http://" + addr}})
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { conn.Close() })
	return &testClient{t, conn, "http://" + addr}
}
func (c *testClient) write(m msg) {
	c.t.Helper()
	if err := c.ws.WriteJSON(m); err != nil {
		c.t.Fatal(err)
	}
}
func (c *testClient) next() msg {
	c.t.Helper()
	var m msg
	c.ws.SetReadDeadline(time.Now().Add(3 * time.Second))
	if err := c.ws.ReadJSON(&m); err != nil {
		c.t.Fatal(err)
	}
	return m
}
func (c *testClient) read(op string) msg {
	c.t.Helper()
	for range 18 {
		m := c.next()
		if m["op"] == op {
			return m
		}
		switch m["op"] {
		case "members", "requests", "state", "receiving":
		default:
			c.t.Fatalf("expected %s, got %v", op, m)
		}
	}
	c.t.Fatalf("expected %s", op)
	return nil
}

type fixture struct {
	*Panel
	host    *testClient
	address string
	invite  msg
}

func create(t *testing.T, limit int) *fixture {
	t.Helper()
	p, err := Open([]string{"127.0.0.1", "not an ip", "203.0.113.20"})
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(p.Close)
	if len(p.addresses) != 1 || p.room != nil {
		t.Fatal("listener exposed on startup")
	}
	host := dial(t, p.admin.address)
	host.write(msg{"op": "hello", "key": p.key})
	host.read("panel")
	host.write(msg{"op": "create", "name": "房主", "limit": limit, "addr": "127.0.0.1"})
	host.read("ready")
	invite := host.read("invite")
	host.read("members")
	return &fixture{p, host, strings.TrimSuffix(strings.TrimPrefix(invite["url"].(string), "http://"), "/"), invite}
}
func (f *fixture) request(t *testing.T, name string, key any) (*testClient, string) {
	t.Helper()
	guest := dial(t, f.address)
	guest.write(msg{"op": "join", "key": key, "name": name})
	wait := guest.read("waiting")
	for {
		pending := f.host.read("requests")["requests"].([]any)
		for _, obj := range pending {
			item := obj.(map[string]any)
			if wait["check"] == item["check"] {
				return guest, item["id"].(string)
			}
		}
	}
}
func (f *fixture) join(t *testing.T, name string) (*testClient, msg) {
	t.Helper()
	c, id := f.request(t, name, strings.Split(f.invite["join"].(string), "#join=")[1])
	f.host.write(msg{"op": "approve", "id": id})
	ready := c.read("ready")
	if ready["id"] != id || ready["resume"] == "" {
		t.Fatal(ready)
	}
	return c, ready
}

func TestApprovalAndRoles(t *testing.T) {
	f := create(t, 3)
	bad := dial(t, f.address)
	bad.write(msg{"op": "hello", "key": f.key})
	bad.read("bye")
	c, id := f.request(t, "手机A", f.invite["code"])
	c.write(msg{"op": "approve", "id": id})
	c.read("error")
	f.host.write(msg{"op": "state", "data": msg{"score": 42}})
	c.write(msg{"op": "input", "data": "move"})
	if m := c.next(); m["op"] != "error" {
		t.Fatal("pending peer received data", m)
	}
	f.host.write(msg{"op": "approve", "id": id})
	c.read("ready")
	if v := c.read("state")["data"].(map[string]any)["score"]; v != float64(42) {
		t.Fatal(v)
	}
	c.read("members")
	for _, op := range []string{"state", "remove", "exit", "close", "lock", "rotate", "discover"} {
		c.write(msg{"op": op, "data": 1, "id": hostID})
		c.read("error")
	}
	c.write(msg{"op": "input", "from": hostID, "data": "test"})
	m := f.host.read("input")
	if m["from"] != id || m["data"] != "test" {
		t.Fatal(m)
	}
	f.host.write(msg{"op": "remove", "id": id})
	c.read("bye")
	f.host.write(msg{"op": "close"})
	f.host.read("ended")
}
func TestFourPlayersAndResume(t *testing.T) {
	f := create(t, 4)
	a, ready := f.join(t, "甲")
	b, _ := f.join(t, "乙")
	c, _ := f.join(t, "丙")
	d := dial(t, f.address)
	d.write(msg{"op": "join", "name": "丁", "key": f.invite["code"]})
	if !strings.Contains(d.read("bye")["message"].(string), "满") {
		t.Fatal("room not capped")
	}
	for i, g := range []*testClient{a, b, c} {
		g.write(msg{"op": "input", "data": i})
		if v := f.host.read("input")["data"]; v != float64(i) {
			t.Fatal(v)
		}
	}
	f.host.write(msg{"op": "state", "data": []int{1, 2}})
	for _, g := range []*testClient{a, b, c} {
		if v := g.read("state")["rev"]; v != float64(1) {
			t.Fatal(v)
		}
	}
	a.ws.Close()
	f.host.write(msg{"op": "state", "data": "新进度"})
	b.read("state")
	retry := dial(t, f.address)
	resume := msg{"op": "resume", "id": ready["id"], "resume": ready["resume"]}
	retry.write(resume)
	fresh := retry.read("ready")
	if fresh["resume"] == ready["resume"] || retry.read("state")["data"] != "新进度" {
		t.Fatal("stale resume")
	}
	replay := dial(t, f.address)
	replay.write(resume)
	replay.read("bye")
	f.host.write(msg{"op": "close"})
	f.host.read("ended")
	for _, g := range []*testClient{retry, b, c} {
		g.read("bye")
	}
}
func TestTimeLimitsAndRotation(t *testing.T) {
	f := create(t, 3)
	first, id := f.request(t, "A", f.invite["code"])
	f.host.write(msg{"op": "deny", "id": id})
	first.read("bye")
	waiting, _ := f.request(t, "B", f.invite["code"])
	f.host.write(msg{"op": "rotate"})
	old := f.invite
	f.invite = f.host.read("invite")
	waiting.read("bye")
	c := dial(t, f.address)
	c.write(msg{"op": "join", "key": strings.Split(old["join"].(string), "#join=")[1], "name": "A"})
	c.read("bye")
	g, ready := f.join(t, "客人")
	f.host.write(msg{"op": "lock"})
	if f.host.read("invite")["ttl"] != float64(0) {
		t.Fatal("lock failed")
	}
	h := dial(t, f.address)
	h.write(msg{"op": "join", "key": f.invite["code"], "name": "B"})
	h.read("bye")
	g.write(msg{"op": "ping"})
	g.read("pong")
	g.ws.Close()
	for {
		rows := f.host.read("members")["players"].([]any)
		if len(rows) == 2 && rows[1].(map[string]any)["online"] == false {
			break
		}
	}
	f.mu.Lock()
	f.sweep(time.Now().Add(resumeLifetime + time.Second))
	f.mu.Unlock()
	fresh := dial(t, f.address)
	fresh.write(msg{"op": "resume", "id": ready["id"], "resume": ready["resume"]})
	fresh.read("bye")
}

func TestHTTPBoundary(t *testing.T) {
	f := create(t, 3)
	for _, addr := range []string{f.address, f.admin.address} {
		for _, origin := range []string{"https://wrong.invalid", "null", ""} {
			c, resp, _ := websocket.DefaultDialer.Dial("ws://"+addr+"/socket", http.Header{"Origin": {origin}})
			if c != nil || resp == nil || resp.StatusCode != 403 && resp.StatusCode != 404 {
				t.Fatal("bad origin accepted")
			}
			resp.Body.Close()
		}
		req, _ := http.NewRequest("GET", "http://"+addr+"/", nil)
		req.Host = "fake.invalid"
		resp, err := http.DefaultClient.Do(req)
		if err != nil {
			t.Fatal(err)
		}
		resp.Body.Close()
		if resp.StatusCode != 403 {
			t.Fatal("Host not checked")
		}
		resp, err = http.Get("http://" + addr + "/licenses.txt")
		if err != nil {
			t.Fatal(err)
		}
		resp.Body.Close()
		if resp.StatusCode != 200 || resp.Header.Get("X-Frame-Options") != "DENY" {
			t.Fatal(resp)
		}
	}
	c := dial(t, f.admin.address)
	c.write(msg{"op": "hello", "key": f.invite["code"]})
	c.read("bye")
}
func TestTransferBothDirections(t *testing.T) {
	f := create(t, 3)
	guest, ready := f.join(t, "访客")
	checkTransfers(t, f, guest, ready)
}

func checkTransfers(t *testing.T, f *fixture, guest *testClient, ready msg) {
	t.Helper()
	data := bytes.Repeat([]byte("EEVEE \x00\xff联机"), 20000)
	for _, reverse := range []bool{false, true} {
		from, to, toID := f.host, guest, ready["id"]
		if reverse {
			from, to, toID = guest, f.host, hostID
		}
		from.write(msg{"op": "offer", "id": "work", "to": toID, "name": "../测试\u202e.html", "size": len(data)})
		f1 := from.read("offered")
		f2 := to.read("file")
		if f1["id"] != f2["id"] || f2["name"] != "_测试.html" {
			t.Fatal(f2)
		}
		path := "/receive/" + f2["ticket"].(string)
		assertHTTP(t, from.url+path, 404)
		var resp *http.Response
		var err error
		var downloaded []byte
		got := make(chan struct{})
		go func() {
			resp, err = http.Get(to.url + path)
			if err == nil {
				downloaded, err = io.ReadAll(resp.Body)
				resp.Body.Close()
			}
			close(got)
		}()
		upload := from.read("upload")
		target := from.url + "/send/" + upload["ticket"].(string)
		req, _ := http.NewRequest("POST", target, bytes.NewReader(data))
		req.Header.Set("Origin", from.url)
		req.Header.Set("X-Eevee-Link", "1")
		post, postErr := http.DefaultClient.Do(req)
		if postErr != nil {
			t.Fatal(postErr)
		}
		errData, _ := io.ReadAll(post.Body)
		post.Body.Close()
		<-got
		if err != nil {
			t.Fatal(err)
		}
		if post.StatusCode != 204 || err != nil || !bytes.Equal(data, downloaded) || !strings.HasPrefix(resp.Header.Get("Content-Disposition"), "attachment") {
			t.Fatal("corrupt download", reverse, err, post.StatusCode, string(errData), resp.StatusCode, len(downloaded), resp.Header.Get("Content-Disposition"))
		}
		for _, client := range []*testClient{from, to} {
			if client.read("transferred")["ok"] != true {
				t.Fatal("transfer reported failure")
			}
		}
		assertHTTP(t, to.url+path, 404)
	}
}
func assertHTTP(t *testing.T, url string, want int) {
	t.Helper()
	resp, err := http.Get(url)
	if err != nil {
		t.Fatal(err)
	}
	resp.Body.Close()
	if resp.StatusCode != want {
		t.Fatal(resp.StatusCode, want)
	}
}
func TestCancelAndLimits(t *testing.T) {
	f := create(t, 3)
	a, _ := f.join(t, "A")
	b, _ := f.join(t, "B")
	offer := msg{"op": "offer", "name": "work.zip", "size": maxFileSize + 1, "id": "x", "to": hostID}
	a.write(offer)
	a.read("failed")
	offer["size"] = 32
	a.write(offer)
	id := a.read("offered")["id"]
	file := f.host.read("file")
	b.write(msg{"op": "cancel", "id": id})
	b.write(msg{"op": "ping"})
	b.read("pong")
	f.host.write(msg{"op": "cancel", "id": id})
	if a.read("transferred")["ok"] != false {
		t.Fatal("cancel not reported")
	}
	assertHTTP(t, f.host.url+"/receive/"+file["ticket"].(string), 404)
}
func TestDiscovery(t *testing.T) {
	nonce := token()
	ip := netip.MustParseAddr("192.168.0.1")
	prefix := replyPrefix + nonce + " "
	for _, bad := range []string{prefix + "22", prefix + "9000/path", prefix + "65536", replyPrefix + token() + " 5555"} {
		if roomAddress(bad, nonce, ip) != "" {
			t.Fatal(bad)
		}
	}
	if roomAddress(prefix+"8100", nonce, ip) != "192.168.0.1:8100" {
		t.Fatal("discovery")
	}
	if roomAddress(prefix+"8100", nonce, netip.MustParseAddr("203.0.113.5")) != "" {
		t.Fatal("non-local host")
	}
}
func TestLimitsAndSanitizing(t *testing.T) {
	var wire command
	if json.Unmarshal([]byte(`{"op":"input","data":{"x":true}}`), &wire) != nil || wire.Op != "input" {
		t.Fatal("wire protocol")
	}
	if clean(" 小\n\t米14   ", 2) != "小米" {
		t.Fatal("name")
	}
	var b bucket
	now := time.Now()
	if !b.allow(now, 1, 1) || b.allow(now, 1, 1) || !b.allow(now.Add(time.Second), 1, 1) {
		t.Fatal("rate limit")
	}
}
