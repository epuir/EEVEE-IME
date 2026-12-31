package link

import (
	"encoding/base64"
	"encoding/json"
	"net"
	"sort"
	"strings"
	"time"
	"unicode"

	"github.com/skip2/go-qrcode"
)

const hostID = "host"

type command struct {
	Op     string
	Key    string
	Name   string
	Addr   string
	Limit  int
	To     string
	Resume string
	Id     string
	Size   int64
	Data   json.RawMessage
}

type player struct {
	ID       string `json:"id"`
	Name     string `json:"name"`
	Slot     int    `json:"slot"`
	Online   bool   `json:"online"`
	conn     *peer
	resume   string
	deadline time.Time
}
type request struct {
	ID       string `json:"id"`
	Name     string `json:"name"`
	Check    string `json:"check"`
	conn     *peer
	deadline time.Time
}

func (r *room) checkCode() string {
	for {
		candidate := digits()[:4]
		unique := true
		for _, q := range r.pending {
			if q.Check == candidate {
				unique = false
				break
			}
		}
		if unique {
			return candidate
		}
	}
}

type room struct {
	id           string
	endpoint     *endpoint
	players      map[string]*player
	pending      map[string]*request
	limit        int
	invite, code string
	expiry       time.Time
	wrong        map[string]*bucket
	latest       []byte
	revision     int64
	offers       map[string]*transfer
	discovery    *net.UDPConn
}

func clean(s string, maxChars int) string {
	var out []rune
	for _, r := range strings.TrimSpace(s) {
		if unicode.IsControl(r) || unicode.Is(unicode.Cf, r) || r == '\u2028' || r == '\u2029' {
			continue
		}
		out = append(out, r)
		if len(out) == maxChars {
			break
		}
	}
	return strings.TrimSpace(string(out))
}

func (p *Panel) hello(c *peer, m command) {
	r := p.room
	if c.ep.local {
		if m.Op != "hello" || !same(m.Key, p.key) {
			c.stop("请从伊布互联重新打开管理页")
			return
		}
		if p.owner != nil {
			p.owner.stop("已切换至新的管理页面")
		}
		p.owner = c
		p.ownerLost = time.Time{}
		c.id = hostID
		c.send(msg{"op": "panel", "addresses": p.addresses})
		if r != nil {
			if old := r.players[hostID].conn; old != nil && old != c {
				r.forgetTransfers(old.id)
			}
			r.players[hostID].conn = c
			r.players[hostID].Online = true
			r.welcome(c)
			r.invitation()
			r.sendPending()
			r.roster()
		}
		return
	}
	if r == nil || r.endpoint != c.ep {
		c.stop("房间已解散")
		return
	}
	now := time.Now()
	if m.Op == "resume" {
		member := r.players[m.Id]
		if member == nil || member.ID == hostID || !same(m.Resume, member.resume) ||
			(!member.Online && !now.Before(member.deadline)) {
			c.stop("重连已过期，请重新申请加入")
			return
		}
		if member.conn != nil {
			member.conn.stop("已在新页面恢复连接")
			r.forgetTransfers(member.ID)
		}
		c.id = member.ID
		member.conn = c
		member.Online = true
		member.deadline = time.Time{}
		member.resume = token()
		r.welcome(c)
		r.roster()
		return
	}
	if m.Op != "join" || p.owner == nil {
		c.stop("房主暂时不在线")
		return
	}
	if !now.Before(r.expiry) {
		c.stop("邀请已过期，请房主刷新邀请码")
		return
	}
	if !same(m.Key, r.invite) {
		b := r.wrong[c.ip]
		if b == nil {
			if len(r.wrong) >= 256 {
				c.stop("请直接扫码加入")
				return
			}
			b = &bucket{}
			r.wrong[c.ip] = b
		}
		if !b.allow(now, 0.1, 6) {
			c.stop("尝试太频繁，请稍后重试或直接扫码")
			return
		}
		if !same(m.Key, r.code) {
			c.stop("入房码不正确，请再次核对")
			return
		}
	}
	if len(r.players) >= r.limit {
		c.stop("房间人数已满")
		return
	}
	if len(r.pending) >= maxPending {
		c.stop("等待确认的人数较多，请稍后重试")
		return
	}
	name := clean(m.Name, 16)
	if name == "" {
		c.stop("请先填写昵称")
		return
	}
	c.id = token()
	q := &request{ID: c.id, Name: name, Check: r.checkCode(), conn: c, deadline: now.Add(pendingLifetime)}
	r.pending[c.id] = q
	c.send(msg{"op": "waiting", "check": q.Check})
	r.sendPending()
}

func (r *room) welcome(c *peer) {
	m := r.players[c.id]
	c.send(msg{"op": "ready", "room": r.id, "id": m.ID, "resume": m.resume, "limit": r.limit})
	if r.latest != nil {
		c.queue(r.latest)
	}
}
func (r *room) broadcast(packet []byte) {
	for _, m := range r.players {
		if m.conn != nil {
			m.conn.queue(packet)
		}
	}
}
func (r *room) roster() {
	list := make([]*player, 0, len(r.players))
	for _, m := range r.players {
		list = append(list, m)
	}
	sort.Slice(list, func(i, j int) bool { return list[i].Slot < list[j].Slot })
	r.broadcast(encode(msg{"op": "members", "players": list}))
}
func (r *room) sendPending() {
	if c := r.players[hostID].conn; c != nil {
		list := make([]*request, 0, len(r.pending))
		for _, q := range r.pending {
			list = append(list, q)
		}
		sort.Slice(list, func(i, j int) bool { return list[i].deadline.Before(list[j].deadline) })
		c.send(msg{"op": "requests", "requests": list})
	}
}
func (r *room) decide(id string, accept bool) {
	q := r.pending[id]
	if q == nil {
		return
	}
	delete(r.pending, id)
	r.sendPending()
	if !accept || time.Now().After(q.deadline) {
		q.conn.stop("本次加入申请已结束")
		return
	}
	if len(r.players) >= r.limit {
		q.conn.stop("房间人数已满")
		return
	}
	used := [8]bool{}
	for _, m := range r.players {
		used[m.Slot] = true
	}
	slot := 0
	for used[slot] {
		slot++
	}
	member := &player{ID: id, Name: q.Name, Slot: slot, Online: true, conn: q.conn, resume: token()}
	r.players[id] = member
	r.welcome(q.conn)
	r.roster()
	if len(r.players) == r.limit {
		r.clearPending("房间人数已满")
	}
}
func (r *room) clearPending(reason string) {
	if len(r.pending) == 0 {
		return
	}
	for id, q := range r.pending {
		q.conn.stop(reason)
		delete(r.pending, id)
	}
	r.sendPending()
}
func (r *room) remove(id, why string) {
	if m := r.players[id]; m != nil && id != hostID {
		r.forgetTransfers(id)
		delete(r.players, id)
		if m.conn != nil {
			m.conn.stop(why)
		}
		r.roster()
	}
}

func (p *Panel) create(c *peer, m command) {
	ok := false
	for _, addr := range p.addresses {
		if m.Addr == addr {
			ok = true
		}
	}
	name := clean(m.Name, 16)
	if !ok || m.Limit < 2 || m.Limit > 8 || name == "" {
		c.fail("请检查网络地址、人数和昵称")
		return
	}
	e, err := p.listen(m.Addr, false)
	if err != nil {
		c.fail("此网络不可用，请换一个地址或重新打开互联")
		return
	}
	r := &room{
		id: token(), endpoint: e, limit: m.Limit,
		players: map[string]*player{hostID: {ID: hostID, Name: name, Online: true, conn: c}},
		pending: make(map[string]*request), offers: make(map[string]*transfer),
	}
	p.room = r
	r.discovery = p.advertise(r)
	r.welcome(c)
	r.rotate()
	r.roster()
}
func (r *room) rotate() {
	r.clearPending("邀请码已刷新，请重新扫码")
	r.invite = token()
	for old := r.code; r.code == old; {
		r.code = digits()
	}
	r.expiry = time.Now().Add(invitationLifetime)
	r.wrong = make(map[string]*bucket)
	r.invitation()
}
func (r *room) invitation() {
	c := r.players[hostID].conn
	if c == nil {
		return
	}
	ttl := time.Until(r.expiry).Milliseconds()
	url := "http://" + r.endpoint.address + "/"
	if ttl <= 0 {
		c.send(msg{"op": "invite", "url": url, "ttl": 0})
		return
	}
	join := url + "#join=" + r.invite
	// An integral pixel count per module keeps the enlarged code crisp.
	png, err := qrcode.Encode(join, qrcode.Medium, -12)
	if err != nil {
		c.fail("无法生成二维码，请刷新邀请")
		return
	}
	c.send(msg{"op": "invite", "url": url, "join": join, "code": r.code, "qr": base64.StdEncoding.EncodeToString(png), "ttl": ttl, "discovery": r.discovery != nil})
}

func (p *Panel) stopRoom(why string) {
	r := p.room
	if r == nil {
		return
	}
	p.room = nil
	r.clearPending(why)
	for _, f := range r.offers {
		r.endTransfer(f, false)
	}
	for c := range p.peers {
		if c.ep == r.endpoint {
			c.stop(why)
		}
	}
	if p.owner != nil {
		p.owner.send(msg{"op": "ended", "message": why})
	}
	if r.discovery != nil {
		r.discovery.Close()
	}
	go r.endpoint.graceStop()
}
func (p *Panel) disconnect(c *peer) {
	r := p.room
	if c == p.owner {
		p.owner = nil
		p.ownerLost = time.Now()
	}
	if r == nil {
		return
	}
	if _, ok := r.pending[c.id]; ok {
		delete(r.pending, c.id)
		r.sendPending()
	}
	if m := r.players[c.id]; m != nil && m.conn == c {
		r.forgetTransfers(c.id)
		m.conn = nil
		m.Online = false
		m.deadline = time.Now().Add(resumeLifetime)
		r.roster()
	}
}

func (c *peer) fail(message string) { c.send(msg{"op": "error", "message": message}) }

func (p *Panel) handle(c *peer, m command) {
	if m.Op == "ping" {
		c.send(msg{"op": "pong", "id": clean(m.Id, 24)})
		return
	}
	r := p.room
	if c == p.owner {
		switch m.Op {
		case "create":
			if r == nil {
				p.create(c, m)
			}
			return
		case "close":
			p.stopRoom("房主已解散房间")
			return
		case "exit":
			go p.Close()
			return
		case "discover":
			p.discover(c)
			return
		}
	}
	if r == nil {
		c.fail("请先创建房间")
		return
	}
	if m.Op == "leave" && c != p.owner {
		if r.pending[c.id] != nil {
			delete(r.pending, c.id)
			r.sendPending()
			c.stop("已取消申请")
		} else {
			r.remove(c.id, "已离开房间")
		}
		return
	}
	if member := r.players[c.id]; member == nil || member.conn != c {
		c.fail("请先等待房主同意")
		return
	}
	if c == p.owner {
		switch m.Op {
		case "approve", "deny":
			r.decide(m.Id, m.Op == "approve")
			return
		case "remove":
			r.remove(m.Id, "房主已移除此设备")
			return
		case "rotate":
			r.rotate()
			return
		case "lock":
			r.expiry = time.Time{}
			r.clearPending("房主已暂停加入")
			r.invitation()
			return
		case "state":
			if len(m.Data) == 0 || len(m.Data) > 16<<10 {
				c.fail("状态不能超过 16 KiB")
				return
			}
			r.revision++
			r.latest = encode(msg{"op": "state", "rev": r.revision, "data": m.Data})
			for id, v := range r.players {
				if id != hostID && v.conn != nil {
					v.conn.snapshot(r.latest)
				}
			}
			return
		}
	}
	switch m.Op {
	case "input":
		if len(m.Data) == 0 || len(m.Data) > 1024 {
			c.fail("操作数据不能超过 1 KiB")
			return
		}
		if p.owner != nil {
			p.owner.send(msg{"op": "input", "from": c.id, "data": m.Data})
		}
	case "offer":
		r.offer(c, m)
	case "cancel":
		r.cancel(c, m.Id)
	default:
		c.fail("此操作不可用")
	}
}

func (p *Panel) tick() {
	t := time.NewTicker(time.Second)
	defer t.Stop()
	for {
		select {
		case <-p.done:
			return
		case now := <-t.C:
			p.mu.Lock()
			p.sweep(now)
			p.mu.Unlock()
		}
	}
}

func (p *Panel) sweep(now time.Time) {
	if p.owner == nil && !p.ownerLost.IsZero() && now.Sub(p.ownerLost) > resumeLifetime {
		p.stopRoom("房主已离线")
		if now.Sub(p.ownerLost) > 2*time.Minute {
			go p.Close()
		}
	}
	r := p.room
	if r == nil {
		return
	}
	for id, q := range r.pending {
		if now.After(q.deadline) {
			r.decide(id, false)
		}
	}
	for id, m := range r.players {
		if !m.Online && now.After(m.deadline) {
			r.remove(id, "重连已超时")
		}
	}
	for _, f := range r.offers {
		if now.After(f.deadline) {
			r.endTransfer(f, false)
		}
	}
}
