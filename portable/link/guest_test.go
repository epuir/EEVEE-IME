package link

import (
	"io"
	"net/http"
	"net/http/httptest"
	"strings"
	"sync/atomic"
	"testing"

	"github.com/gorilla/websocket"
)

func TestAppGuest(t *testing.T) {
	for _, addr := range []string{"", "127.0.0.1:5000", "203.0.113.4:2028", "10.0.2.2:80", "192.168.1.1:8090/", "192.168.1.1:8080?x", "192.168.0.1:00081", "10.0.0.1:65536"} {
		if panel, err := OpenGuest(addr); err == nil {
			panel.Close()
			t.Fatal("accepted", addr)
		}
	}
	available, err := OpenGuest("192.168.1.8:51234")
	if err != nil {
		t.Fatal(err)
	}
	available.Close()
	f := create(t, 3)
	// Loopback is allowed only inside this fixture.
	client, err := openPanel([]string{}, f.address)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(client.Close)
	target := "http://" + client.admin.address
	if strings.Contains(client.URL(), "#owner=") || !strings.Contains(client.URL(), "&client=") {
		t.Fatal("wrong guest role")
	}
	wsAddr := "ws://" + client.admin.address + "/socket"
	header := http.Header{"Origin": {target}}
	c, resp, _ := websocket.DefaultDialer.Dial(wsAddr, header)
	if c != nil || resp == nil || resp.StatusCode != 403 {
		t.Fatal("local client key is required")
	}
	resp.Body.Close()
	c, _, err = websocket.DefaultDialer.Dial(wsAddr+"?client="+client.key, header)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { c.Close() })
	guest := &testClient{t, c, target}
	guest.write(msg{"op": "join", "name": "安卓", "key": f.invite["code"]})
	req := guest.read("waiting")
	a := f.host.read("requests")["requests"].([]any)[0].(map[string]any)
	if a["check"] != req["check"] {
		t.Fatal("check mismatch")
	}
	f.host.write(msg{"op": "approve", "id": a["id"]})
	ready := guest.read("ready")
	guest.read("members")
	guest.write(msg{"op": "input", "data": 123})
	if f.host.read("input")["from"] != ready["id"] {
		t.Fatal("lost input")
	}
	f.host.write(msg{"op": "state", "data": 456})
	if guest.read("state")["data"] != float64(456) {
		t.Fatal("lost state")
	}
	checkTransfers(t, f, guest, ready)
	client.Close()
	for {
		for _, item := range f.host.read("members")["players"].([]any) {
			m := item.(map[string]any)
			if m["id"] == ready["id"] && m["online"] == false {
				return
			}
		}
	}
}

func TestAppGuestDoesNotLoadRemotePages(t *testing.T) {
	var count atomic.Int32
	ticket := token()
	remote := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		count.Add(1)
		if r.URL.Path != "/receive/"+ticket || r.URL.RawQuery != "" || r.Header.Get("Cookie") != "" {
			t.Error("unexpected request", r.URL)
		}
		http.Redirect(w, r, "/elsewhere", 302)
	}))
	defer remote.Close()
	p, err := openPanel([]string{}, remote.Listener.Addr().String())
	if err != nil {
		t.Fatal(err)
	}
	defer p.Close()
	base := "http://" + p.admin.address
	assertHTTP(t, base+"/", 200)
	assertHTTP(t, base+"/app.js", 200)
	assertHTTP(t, base+"/receive/not-a-ticket", 404)
	resp, err := http.Get(base + "/receive/" + ticket + "?name=plain.txt")
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	b, _ := io.ReadAll(resp.Body)
	if resp.StatusCode != 502 || count.Load() != 1 || strings.Contains(string(b), "elsewhere") {
		t.Fatal("followed remote redirect or served remote assets")
	}
}
