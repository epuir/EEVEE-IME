package link

import (
	"bytes"
	"fmt"
	"io"
	"net/http"
	"testing"
	"time"
)

// Exercise a full room through the same WebSocket transport as the preview.
// Each client moves at 25 Hz. Readers that fall behind must still receive the
// last state, without replaying an obsolete frame after it.
func TestFullRoom(t *testing.T) {
	f := create(t, 8)
	var clients []*testClient
	ids := map[string]bool{}
	for i := 1; i < 8; i++ {
		g, m := f.join(t, fmt.Sprint("玩家", i))
		ids[m["id"].(string)] = true
		clients = append(clients, g)
	}
	full := dial(t, f.address)
	full.write(msg{"op": "join", "key": f.invite["code"], "name": "第九位"})
	full.read("bye")
	const frames = 30
	tick := time.NewTicker(time.Second / 25)
	defer tick.Stop()
	start := time.Now()
	var total, peak time.Duration
	for frame := 1; frame <= frames; frame++ {
		<-tick.C
		t0 := time.Now()
		for i, g := range clients {
			g.write(msg{"op": "input", "data": []int{i, frame}})
		}
		seen := map[string]bool{}
		for range clients {
			in := f.host.read("input")
			id := in["from"].(string)
			if !ids[id] || seen[id] || in["data"].([]any)[1] != float64(frame) {
				t.Fatal("misrouted input", in)
			}
			seen[id] = true
		}
		f.host.write(msg{"op": "state", "data": msg{"frame": frame, "board": string(bytes.Repeat([]byte("x"), 1200))}})
		for _, g := range clients {
			if v := g.read("state")["rev"]; v != float64(frame) {
				t.Fatal("missing frame", v)
			}
		}
		delta := time.Since(t0)
		total += delta
		peak = max(peak, delta)
	}
	t.Logf("loopback only: %d inputs, %d client frames, elapsed %v, mean input-through-last-screen %v, peak %v", frames*len(clients), frames*len(clients), time.Since(start), total/frames, peak)
}

func TestOwnerRefreshAndNewRoom(t *testing.T) {
	f := create(t, 3)
	first, ready := f.join(t, "小米")
	f.host.write(msg{"op": "state", "data": "existing"})
	first.read("state")
	previous := f.host
	f.host = dial(t, f.admin.address)
	f.host.write(msg{"op": "hello", "key": f.key})
	f.host.read("panel")
	if f.host.read("ready")["room"] != ready["room"] || f.host.read("state")["data"] != "existing" {
		t.Fatal("owner lost state")
	}
	previous.read("bye")
	f.host.read("invite")
	f.host.write(msg{"op": "close"})
	f.host.read("ended")
	first.read("bye")
	f.host.write(msg{"op": "create", "addr": "127.0.0.1", "limit": 4, "name": "新房主"})
	if f.host.read("ready")["room"] == ready["room"] {
		t.Fatal("reused room ID")
	}
	inv := f.host.read("invite")
	f.host.read("members")
	addr := inv["url"].(string)
	addr = addr[len("http://") : len(addr)-1]
	reused := dial(t, addr)
	reused.write(msg{"op": "resume", "id": ready["id"], "resume": ready["resume"]})
	reused.read("bye")
	f.host.write(msg{"op": "ping"})
	if packet := f.host.next(); packet["op"] != "pong" {
		t.Fatal("old data delivered to new room")
	}
}

func TestTransferAbortedMidStream(t *testing.T) {
	f := create(t, 3)
	guest, _ := f.join(t, "平板")
	const length = 32 << 20
	guest.write(msg{"op": "offer", "id": "f", "to": hostID, "name": "recording.wav", "size": length})
	guest.read("offered")
	receipt := f.host.read("file")
	downloadDone := make(chan struct{})
	go func() {
		defer close(downloadDone)
		resp, err := http.Get(f.host.url + "/receive/" + receipt["ticket"].(string))
		if err == nil {
			io.Copy(io.Discard, resp.Body)
			resp.Body.Close()
		}
	}()
	cmd := guest.read("upload")
	ready, writer := io.Pipe()
	defer ready.Close()
	defer writer.Close()
	req, _ := http.NewRequest("POST", guest.url+"/send/"+cmd["ticket"].(string), ready)
	req.ContentLength = length
	req.Header.Set("Origin", guest.url)
	req.Header.Set("X-Eevee-Link", "1")
	posted := make(chan struct{})
	go func() {
		defer close(posted)
		resp, err := http.DefaultClient.Do(req)
		if err == nil {
			resp.Body.Close()
		}
	}()
	if _, err := writer.Write(make([]byte, 32768)); err != nil {
		t.Fatal(err)
	}
	f.host.write(msg{"op": "cancel", "id": receipt["id"]})
	for _, c := range []*testClient{guest, f.host} {
		if c.read("transferred")["ok"] != false {
			t.Fatal("partial file shown as sent")
		}
	}
	select {
	case <-downloadDone:
	case <-time.After(3 * time.Second):
		t.Fatal("relay remained blocked after cancellation")
	}
	writer.Close()
	<-posted
	f.host.write(msg{"op": "ping"})
	f.host.read("pong")
	f.mu.Lock()
	defer f.mu.Unlock()
	if len(f.room.offers) > 0 {
		t.Fatal("cancelled transfer retained")
	}
}
func TestRateAndExpiry(t *testing.T) {
	f := create(t, 3)
	for i := 0; i < 7; i++ {
		bad := dial(t, f.address)
		bad.write(msg{"op": "join", "name": "A", "key": "invalid"})
		reason := bad.read("bye")["message"]
		if i == 6 && reason != "尝试太频繁，请稍后重试或直接扫码" {
			t.Fatal("no throttle")
		}
	}
	f.mu.Lock()
	f.room.expiry = time.Now().Add(-time.Second)
	f.mu.Unlock()
	late := dial(t, f.address)
	late.write(msg{"op": "join", "key": f.invite["code"], "name": "B"})
	if late.read("bye")["message"] != "邀请已过期，请房主刷新邀请码" {
		t.Fatal("admitted after expiry")
	}
}
