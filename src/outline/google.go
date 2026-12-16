// RahVPN engine — the Google route of hybrid mode (v0.12.0): Google has no WARP-like service, so "the Google route" is
// a serverless connection straight to clean Google front-end (edge) IPs, found by a light scan when the session starts
// (and remembered on disk for the next start), with ByeDPI's TLS desync on every connection. Front ends serve every
// Google site by SNI, so any clean edge IP works for google.com / youtube.com / gstatic.com / googleapis.com / ggpht.com…;
// video cache nodes (googlevideo.com) keep their real address (googleNeedsRealIP).
// Copyright (C) RahVPN contributors. GPL-3.0 (see repository LICENSE).

package main

import (
	"context"
	"crypto/tls"
	"math/rand"
	"net"
	"net/netip"
	"os"
	"sort"
	"strings"
	"sync"
	"time"

	"golang.getoutline.org/sdk/transport"
)

// googleRanges: Google front-end IPv4 blocks (AS15169, the ones www.google.com / youtube.com answer from).
var googleRanges = []string{
	"142.250.0.0/15", "172.217.0.0/16", "216.58.192.0/19", "74.125.0.0/16", "173.194.0.0/16",
	"64.233.160.0/19", "108.177.0.0/17", "209.85.128.0/17", "172.253.0.0/16", "142.251.0.0/16",
}

// edgeIP is one scanned Google front end and its handshake time.
type edgeIP struct {
	IP  netip.Addr
	RTT time.Duration
}

// googleProbe checks one candidate: a verified TLS handshake for www.google.com, through the desync.
type googleProbe func(ctx context.Context, ip netip.Addr) (time.Duration, error)

// sampleRanges picks n random addresses spread over the ranges (host part 1..254 of a random /24).
func sampleRanges(r *rand.Rand, ranges []string, n int) []netip.Addr {
	var ps []netip.Prefix
	for _, s := range ranges {
		if p, err := netip.ParsePrefix(s); err == nil && p.Addr().Is4() {
			ps = append(ps, p.Masked())
		}
	}
	seen := map[netip.Addr]bool{}
	var out []netip.Addr
	for i := 0; len(ps) > 0 && len(out) < n && i < n*10; i++ {
		p := ps[i%len(ps)]
		a := p.Addr().As4()
		hostBits := 32 - p.Bits()
		v := uint32(a[0])<<24 | uint32(a[1])<<16 | uint32(a[2])<<8 | uint32(a[3])
		if hostBits > 0 {
			v |= uint32(r.Int63()) & (1<<uint(hostBits) - 1)
		}
		v = v&^0xff | uint32(1+r.Intn(254))
		ip := netip.AddrFrom4([4]byte{byte(v >> 24), byte(v >> 16), byte(v >> 8), byte(v)})
		if !p.Contains(ip) || seen[ip] {
			continue
		}
		seen[ip] = true
		out = append(out, ip)
	}
	return out
}

// scanGoogle probes the seeds first (last session's clean IPs, DoH answers), then random samples, conc at a time,
// and returns up to keep answering IPs, fastest first. It stops early once keep IPs answered.
func scanGoogle(ctx context.Context, probe googleProbe, seeds, samples []netip.Addr, keep, conc int) []edgeIP {
	ctx, cancel := context.WithCancel(ctx)
	defer cancel()
	var list []netip.Addr
	seen := map[netip.Addr]bool{}
	for _, l := range [][]netip.Addr{seeds, samples} {
		for _, ip := range l {
			if ip.IsValid() && !seen[ip] {
				seen[ip] = true
				list = append(list, ip)
			}
		}
	}
	var mu sync.Mutex
	var good []edgeIP
	sem := make(chan struct{}, conc)
	var wg sync.WaitGroup
	for _, ip := range list {
		mu.Lock()
		enough := len(good) >= keep
		mu.Unlock()
		if enough || ctx.Err() != nil {
			break
		}
		select {
		case sem <- struct{}{}:
		case <-ctx.Done():
		}
		if ctx.Err() != nil {
			break
		}
		wg.Add(1)
		go func(ip netip.Addr) {
			defer wg.Done()
			defer func() { <-sem }()
			rtt, err := probe(ctx, ip)
			if err != nil {
				return
			}
			mu.Lock()
			good = append(good, edgeIP{ip, rtt})
			if len(good) >= keep {
				cancel()
			}
			mu.Unlock()
		}(ip)
	}
	wg.Wait()
	sort.SliceStable(good, func(a, b int) bool { return good[a].RTT < good[b].RTT })
	if len(good) > keep {
		good = good[:keep]
	}
	return good
}

// googlePool holds the clean edge IPs of this session. A failed IP moves to the back.
type googlePool struct {
	mu  sync.Mutex
	ips []netip.Addr
}

func (p *googlePool) set(l []edgeIP) {
	p.mu.Lock()
	defer p.mu.Unlock()
	p.ips = p.ips[:0]
	for _, e := range l {
		p.ips = append(p.ips, e.IP)
	}
}
func (p *googlePool) Len() int { p.mu.Lock(); defer p.mu.Unlock(); return len(p.ips) }

// pick returns the n-th best IP (false when n is past the end: the caller falls back to the DNS answer).
func (p *googlePool) pick(n int) (netip.Addr, bool) {
	p.mu.Lock()
	defer p.mu.Unlock()
	if n < 0 || n >= len(p.ips) {
		return netip.Addr{}, false
	}
	return p.ips[n], true
}
func (p *googlePool) demote(ip netip.Addr) {
	p.mu.Lock()
	defer p.mu.Unlock()
	for i, x := range p.ips {
		if x == ip {
			p.ips = append(append(p.ips[:i:i], p.ips[i+1:]...), ip)
			return
		}
	}
}
func (p *googlePool) all() []netip.Addr {
	p.mu.Lock()
	defer p.mu.Unlock()
	return append([]netip.Addr(nil), p.ips...)
}

func loadEdgeCache(path string) []netip.Addr {
	b, err := os.ReadFile(path)
	if err != nil {
		return nil
	}
	var out []netip.Addr
	for _, l := range strings.Fields(string(b)) {
		if ip, err := netip.ParseAddr(l); err == nil && ip.Is4() {
			out = append(out, ip)
		}
	}
	return out
}

func saveEdgeCache(path string, ips []netip.Addr) {
	if path == "" || len(ips) == 0 {
		return
	}
	var b strings.Builder
	for _, ip := range ips {
		b.WriteString(ip.String() + "\n")
	}
	_ = os.WriteFile(path, []byte(b.String()), 0o600)
}

// edgeConn marks a connection to a pool IP so a failed answer demotes that IP.
type edgeConn struct {
	net.Conn
	fail func()
}

func (c *edgeConn) Failed() { c.fail() }

// CloseWrite keeps the half-close of the relay (net.Conn alone does not expose it).
func (c *edgeConn) CloseWrite() error {
	if cw, ok := c.Conn.(interface{ CloseWrite() error }); ok {
		return cw.CloseWrite()
	}
	return c.Conn.Close()
}

// warmIdle keeps a few connections to the best edge IP (port 443) already open, so the first Google request does not
// wait for TCP: an idle connection is used within maxAge or closed.
type warmIdle struct {
	mu     sync.Mutex
	conns  []idleConn
	maxAge time.Duration
}
type idleConn struct {
	ip netip.Addr
	c  net.Conn
	at time.Time
}

func (w *warmIdle) take(ip netip.Addr) net.Conn {
	w.mu.Lock()
	defer w.mu.Unlock()
	now := time.Now()
	keep := w.conns[:0]
	var got net.Conn
	for _, x := range w.conns {
		switch {
		case now.Sub(x.at) > w.maxAge:
			x.c.Close()
		case got == nil && x.ip == ip:
			got = x.c
		default:
			keep = append(keep, x)
		}
	}
	w.conns = keep
	return got
}
func (w *warmIdle) put(ip netip.Addr, c net.Conn) {
	w.mu.Lock()
	w.conns = append(w.conns, idleConn{ip, c, time.Now()})
	w.mu.Unlock()
}

// count returns the fresh idle connections to ip. Expired ones are closed here too: without Google traffic nothing calls
// take, and keepWarm would otherwise pile up a new pair of open connections every maxAge for the whole session.
func (w *warmIdle) count(ip netip.Addr) int {
	w.mu.Lock()
	defer w.mu.Unlock()
	n := 0
	keep := w.conns[:0]
	for _, x := range w.conns {
		if time.Since(x.at) > w.maxAge {
			x.c.Close()
			continue
		}
		keep = append(keep, x)
		if x.ip == ip {
			n++
		}
	}
	w.conns = keep
	return n
}
func (w *warmIdle) closeAll() {
	w.mu.Lock()
	for _, x := range w.conns {
		x.c.Close()
	}
	w.conns = nil
	w.mu.Unlock()
}

// googlePoolTries: clean edge IPs tried per connection before the DNS answer (hybrid.googleTries = this + 1).
const googlePoolTries = 2

// googleRoute dials Google hosts: the best not-yet-failed clean edge IP (real address for cache nodes, or when the pool is
// empty/exhausted), always through the desync dialer.
type googleRoute struct {
	pool *googlePool
	dpi  transport.StreamDialer
	idle *warmIdle
}

func (g *googleRoute) dial(ctx context.Context, host string, ip netip.Addr, port string, n int) (net.Conn, error) {
	target := ip
	// front ends serve the web ports only; other ports (e.g. 5228 push) and cache nodes keep the real address
	usePool := !googleNeedsRealIP(host) && (port == "443" || port == "80")
	if usePool {
		// every failed try demotes its IP to the back, so the best one is always the next untried IP; the last
		// try (or every try once the pool is used up) goes to the DNS answer itself
		if e, ok := g.pool.pick(0); ok && n < g.pool.Len() && n < googlePoolTries {
			target = e
		} else {
			usePool = false
		}
	}
	var c net.Conn
	if usePool && port == "443" && g.idle != nil {
		c = g.idle.take(target)
	}
	if c == nil {
		sc, err := g.dpi.DialStream(ctx, net.JoinHostPort(target.String(), port))
		if err != nil {
			if usePool {
				g.pool.demote(target)
			}
			return nil, err
		}
		c = sc.(net.Conn)
	}
	if !usePool {
		return c, nil
	}
	return &edgeConn{Conn: c, fail: func() { g.pool.demote(target) }}, nil
}

// keepWarm refills the idle connections to the best edge IP until ctx ends.
func (g *googleRoute) keepWarm(ctx context.Context, want int) {
	for ctx.Err() == nil {
		if ip, ok := g.pool.pick(0); ok && g.idle.count(ip) < want {
			dctx, cancel := context.WithTimeout(ctx, 8*time.Second)
			c, err := g.dpi.DialStream(dctx, net.JoinHostPort(ip.String(), "443"))
			cancel()
			if err == nil {
				g.idle.put(ip, c.(net.Conn))
				continue
			}
		}
		select {
		case <-ctx.Done():
		case <-time.After(3 * time.Second):
		}
	}
	g.idle.closeAll()
}

// tlsProbe is the real scan probe: through d (the desync dialer), a verified TLS handshake with SNI www.google.com.
func tlsProbe(d transport.StreamDialer, timeout time.Duration) googleProbe {
	return func(ctx context.Context, ip netip.Addr) (time.Duration, error) {
		ctx, cancel := context.WithTimeout(ctx, timeout)
		defer cancel()
		start := time.Now()
		c, err := d.DialStream(ctx, net.JoinHostPort(ip.String(), "443"))
		if err != nil {
			return 0, err
		}
		defer c.Close()
		if dl, ok := ctx.Deadline(); ok {
			c.SetDeadline(dl)
		}
		tc := tls.Client(c, &tls.Config{ServerName: "www.google.com", NextProtos: []string{"http/1.1"}})
		if err := tc.HandshakeContext(ctx); err != nil {
			return 0, err
		}
		return time.Since(start), nil
	}
}
