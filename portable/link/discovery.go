package link

import (
	"net"
	"net/netip"
	"sort"
	"strconv"
	"strings"
	"sync"
	"time"
)

// Queries never enumerate addresses or contain room credentials. The only
// metadata returned to an explicit broadcast is a TCP port, as an untrusted
// hint. The user still has to pick a room, enter its code and be admitted.
const discoveryPort = 48971
const queryPrefix = "EEVEE-LINK/1 DISCOVER "
const replyPrefix = "EEVEE-LINK/1 ROOM "

func (p *Panel) advertise(r *room) *net.UDPConn {
	host, port, _ := net.SplitHostPort(r.endpoint.address)
	if host == "127.0.0.1" {
		return nil
	}
	conn, err := net.ListenUDP("udp4", &net.UDPAddr{Port: discoveryPort})
	if err != nil {
		return nil
	}
	go func() {
		var buf [256]byte
		var rate bucket
		for {
			n, from, err := conn.ReadFromUDPAddrPort(buf[:])
			if err != nil {
				return
			}
			if n != len(queryPrefix)+32 || !localAddress(from.Addr()) || from.Addr().IsLoopback() {
				continue
			}
			nonce, ok := strings.CutPrefix(string(buf[:n]), queryPrefix)
			if !ok || !ticketPattern.MatchString(nonce) || !rate.allow(time.Now(), 8, 16) {
				continue
			}
			p.mu.Lock()
			active := p.room == r && p.owner != nil && time.Now().Before(r.expiry) && len(r.players) < r.limit
			p.mu.Unlock()
			if !active {
				continue
			}
			// Only answer on the interface selected for this room.
			route, err := net.DialUDP("udp4", nil, net.UDPAddrFromAddrPort(from))
			if err != nil {
				continue
			}
			if route.LocalAddr().(*net.UDPAddr).IP.String() == host {
				route.Write([]byte(replyPrefix + nonce + " " + port))
			}
			route.Close()
		}
	}()
	return conn
}

func roomAddress(response, nonce string, from netip.Addr) string {
	port, ok := strings.CutPrefix(response, replyPrefix+nonce+" ")
	n, err := strconv.Atoi(port)
	if !ok || !localAddress(from) || from.IsLoopback() || err != nil || n < 1024 || n > 65535 || strconv.Itoa(n) != port {
		return ""
	}
	return net.JoinHostPort(from.String(), port)
}

func (p *Panel) discover(c *peer) {
	if p.discovering || time.Since(c.lastScan) < 2*time.Second {
		c.fail("请稍后再搜索")
		return
	}
	p.discovering = true
	c.lastScan = time.Now()
	go func() {
		found := make(map[string]bool)
		var wg sync.WaitGroup
		var mu sync.Mutex
		for _, ip := range p.addresses {
			if ip == "127.0.0.1" {
				continue
			}
			wg.Add(1)
			go func() {
				defer wg.Done()
				conn, err := net.ListenUDP("udp4", &net.UDPAddr{IP: net.ParseIP(ip)})
				if err != nil {
					return
				}
				defer conn.Close()
				nonce := token()
				var buf [256]byte
				for attempt := 0; attempt < 2; attempt++ {
					conn.SetDeadline(time.Now().Add(600 * time.Millisecond))
					if _, err := conn.WriteToUDP([]byte(queryPrefix+nonce), &net.UDPAddr{IP: net.IPv4bcast, Port: discoveryPort}); err != nil {
						return
					}
					for {
						n, from, err := conn.ReadFromUDPAddrPort(buf[:])
						if err != nil {
							break
						}
						address := roomAddress(string(buf[:n]), nonce, from.Addr())
						if address != "" {
							mu.Lock()
							if len(found) < 32 {
								found[address] = true
							}
							mu.Unlock()
						}
					}
				}
			}()
		}
		wg.Wait()
		p.mu.Lock()
		defer p.mu.Unlock()
		p.discovering = false
		rooms := make([]string, 0, len(found))
		for addr := range found {
			if p.room == nil || addr != p.room.endpoint.address {
				rooms = append(rooms, addr)
			}
		}
		sort.Strings(rooms)
		c.send(msg{"op": "nearby", "rooms": rooms})
	}()
}
