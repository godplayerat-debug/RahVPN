// RahVPN engine — the Google route of hybrid mode (v0.12.0): Google has no WARP-like service, so "the Google route" is
// a serverless connection straight to clean Google front-end (edge) IPs, found by a light scan when the session starts
// (and remembered on disk for the next start), with ByeDPI's TLS desync on every connection. Front ends serve every
// Google site by SNI, so any clean edge IP works for google.com / youtube.com / gstatic.com / googleapis.com / ggpht.com…;
// video cache nodes (googlevideo.com) keep their real address (googleNeedsRealIP).
// Copyright (C) RahVPN contributors. GPL-3.0 (see repository LICENSE).

package main

import (
	"bufio"
	"context"
	"crypto/tls"
	"crypto/x509"
	"errors"
	"io"
	"math"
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

// edgeIP is one scanned Google front end: its average real delay (SenPaiScanner Avg), loss and jitter over the tries.
type edgeIP struct {
	IP     netip.Addr
	RTT    time.Duration
	Loss   float64
	Jitter time.Duration
}

// edgeScore is what a probe measured for one IP.
type edgeScore struct {
	Avg    time.Duration
	Loss   float64
	Jitter time.Duration
}

// googleProbe checks one candidate (0.12.0-test: SenPaiScanner's method, senpaiProbe); an error = not healthy.
type googleProbe func(ctx context.Context, ip netip.Addr) (edgeScore, error)

// edgeLess is SenPaiScanner's default order (result.compareResults, SortByAvg): average latency, then loss, then jitter.
func edgeLess(a, b edgeIP) bool {
	if a.RTT != b.RTT {
		return a.RTT < b.RTT
	}
	if a.Loss != b.Loss {
		return a.Loss < b.Loss
	}
	return a.Jitter < b.Jitter
}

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
// and returns up to keep healthy IPs in SenPaiScanner's order (edgeLess). It stops early once keep IPs are healthy.
// onGood (may be nil) gets each healthy IP as soon as it is measured, so the route can use it before the scan ends.
func scanGoogle(ctx context.Context, probe googleProbe, seeds, samples []netip.Addr, keep, conc int, onGood func(edgeIP)) []edgeIP {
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
			sc, err := probe(ctx, ip)
			if err != nil {
				return
			}
			e := edgeIP{IP: ip, RTT: sc.Avg, Loss: sc.Loss, Jitter: sc.Jitter}
			mu.Lock()
			if len(good) >= keep {
				mu.Unlock()
				return
			}
			good = append(good, e)
			if len(good) >= keep {
				cancel()
			}
			mu.Unlock()
			if onGood != nil {
				onGood(e)
			}
		}(ip)
	}
	wg.Wait()
	sort.SliceStable(good, func(a, b int) bool { return edgeLess(good[a], good[b]) })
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

// add puts one healthy IP measured while the scan still runs into the pool, in rank order among the scanned ones
// (0.12.0-test: the SenPai probe takes seconds per IP, so the route uses the first healthy IP at once).
func (p *googlePool) add(e edgeIP, rank map[netip.Addr]edgeIP) {
	p.mu.Lock()
	defer p.mu.Unlock()
	for _, x := range p.ips {
		if x == e.IP {
			return
		}
	}
	i := len(p.ips)
	for j, x := range p.ips {
		if r, ok := rank[x]; ok && edgeLess(e, r) {
			i = j
			break
		}
	}
	p.ips = append(p.ips[:i], append([]netip.Addr{e.IP}, p.ips[i:]...)...)
}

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
	// 0.12.0-test Cloudflare route (same dialer, its own pool): poolOnly = never the DNS answer itself (that would be a plain
	// direct connection, which the filter blocks; the hybrid engine moves the connection to WARP instead)
	poolOnly bool
}

var errEdgePoolEmpty = errors.New("no clean edge IP left for this connection")

func (g *googleRoute) dial(ctx context.Context, host string, ip netip.Addr, port string, n int) (net.Conn, error) {
	target := ip
	// front ends serve the web ports only; other ports (e.g. 5228 push) and cache nodes keep the real address
	usePool := (g.poolOnly || !googleNeedsRealIP(host)) && (port == "443" || port == "80")
	if usePool {
		// every failed try demotes its IP to the back, so the best one is always the next untried IP; the last
		// try (or every try once the pool is used up) goes to the DNS answer itself
		if e, ok := g.pool.pick(0); ok && n < g.pool.Len() && n < googlePoolTries {
			target = e
		} else {
			usePool = false
		}
	}
	if !usePool && g.poolOnly {
		return nil, errEdgePoolEmpty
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

// ── 0.12.0-test: SenPaiScanner's Phase-1 method on Google front ends ──
// SenPaiScanner v1.1.1 (github.com/MatinSenPai/SenPaiScanner, commit 2e5d5ee, MIT, © MatinSenPai; licenses/SenPaiScanner-*)
// scans Cloudflare edges for Iranian networks: per IP 4 tries (defaultPhase1ProbeConfig), each a fresh-connection HTTPS GET of
// an identity URL with a 5 s budget split ¼ TCP / ½ TLS / ¼ HTTP (probeTrace), accepted only with a 2xx/3xx answer that proves
// the edge (colo), then an idle-hold check (probeStability: a new TLS connection held 1.5 s without data — DPI in Iran often
// lets the first request through and RSTs the connection shortly after); 10-59 ms jitter between tries; healthy = ≥ 2
// successes and loss < 50 % (result.IsHealthy); ranked by average latency, loss, jitter (stddev). Its anti-DPI is ClientHello
// fragmentation; here every connection goes through ByeDPI's desync dialer instead (the Google route's own anti-DPI).
// Applied to Google: identity URL https://www.google.com/generate_204 (only a Google front end answers 204; a block page or
// a hijacking box does not), SNI www.google.com, certificate verified (SenPai skips it in Phase 1 and verifies in Phase 2).
// Deviation (same verdict, less time): an IP stops being probed once healthy is impossible (2 failed tries of 4).
const (
	senpaiTries     = 4
	senpaiTimeout   = 5 * time.Second
	senpaiIdleHold  = 1500 * time.Millisecond
	googleProbeHost = "www.google.com"
	googleProbePath = "/generate_204"
)

var errNotHealthy = errors.New("not healthy (SenPaiScanner rule: >= 2 answers and loss < 50%)")

// senpaiOpts: the probe's knobs (tests shorten them and trust a test CA; nil roots = the system's).
type senpaiOpts struct {
	tries         int
	timeout, hold time.Duration
	roots         *x509.CertPool
}

func defaultSenpaiOpts() senpaiOpts {
	return senpaiOpts{tries: senpaiTries, timeout: senpaiTimeout, hold: senpaiIdleHold}
}

// senpaiScore is SenPaiScanner's result.Avg / Loss / Jitter over the tries (0 = failed try).
func senpaiScore(lat []time.Duration) edgeScore {
	var s edgeScore
	if len(lat) == 0 {
		s.Loss = 100
		return s
	}
	var sum time.Duration
	n := 0
	for _, l := range lat {
		if l > 0 {
			sum += l
			n++
		}
	}
	s.Loss = float64(len(lat)-n) / float64(len(lat)) * 100
	if n == 0 {
		return s
	}
	s.Avg = sum / time.Duration(n)
	if n >= 2 {
		var v float64
		for _, l := range lat {
			if l > 0 {
				d := float64(l) - float64(s.Avg)
				v += d * d
			}
		}
		s.Jitter = time.Duration(math.Sqrt(v / float64(n)))
	}
	return s
}

// senpaiHealthy is SenPaiScanner's result.IsHealthy for an HTTP probe: ≥ 2 tries, ≥ 2 successes, loss < 50 %.
func senpaiHealthy(lat []time.Duration) bool {
	n := 0
	for _, l := range lat {
		if l > 0 {
			n++
		}
	}
	s := senpaiScore(lat)
	return len(lat) >= 2 && n >= 2 && s.Loss < 50 && s.Avg > 0
}

// edgeTarget is the identity a SenPai try checks on an edge IP: the SNI/Host, the path, and the answer that proves the edge.
type edgeTarget struct {
	host, path string
	body       bool                                  // read the answer's body (up to 8 KB) for ok
	ok         func(status string, body []byte) bool // status = the HTTP status line
}

// googleTarget: only a Google front end answers 204 for www.google.com/generate_204.
var googleTarget = edgeTarget{host: googleProbeHost, path: googleProbePath, ok: func(line string, _ []byte) bool {
	return strings.HasPrefix(line, "HTTP/1.1 204") || strings.HasPrefix(line, "HTTP/1.0 204")
}}

// senpaiProbe is the Google edge scan probe (through d, the desync dialer).
func senpaiProbe(d transport.StreamDialer, o senpaiOpts) googleProbe {
	return senpaiProbeFor(d, o, googleTarget)
}

// senpaiProbeFor is SenPaiScanner's Phase-1 probe of one edge IP for target t (Google front ends, Cloudflare edges).
func senpaiProbeFor(d transport.StreamDialer, o senpaiOpts, t edgeTarget) googleProbe {
	return func(ctx context.Context, ip netip.Addr) (edgeScore, error) {
		lat := make([]time.Duration, o.tries)
		failed := 0
		for i := 0; i < o.tries && ctx.Err() == nil; i++ {
			l := edgeTry(ctx, d, ip, o, t)
			if l > 0 && !idleHoldSurvives(ctx, d, ip, o, t.host) {
				l = 0 // DPI killed the idle connection: this try failed (SenPai probeStability)
			}
			lat[i] = l
			if l == 0 {
				if failed++; failed > o.tries-(o.tries/2+1) {
					break // healthy needs loss < 50 %: no longer reachable
				}
			}
			if i < o.tries-1 {
				select {
				case <-ctx.Done():
				case <-time.After(time.Duration(rand.Intn(50)+10) * time.Millisecond):
				}
			}
		}
		if !senpaiHealthy(lat) {
			return senpaiScore(lat), errNotHealthy
		}
		return senpaiScore(lat), nil
	}
}

// edgeTry is one try: a new connection, a verified TLS handshake for t.host and GET t.path; the time to the answer, or 0
// unless t.ok accepts it (SenPai probeTrace: budget ¼ TCP, ½ TLS, the rest for the answer).
func edgeTry(ctx context.Context, d transport.StreamDialer, ip netip.Addr, o senpaiOpts, t edgeTarget) time.Duration {
	ctx, cancel := context.WithTimeout(ctx, o.timeout)
	defer cancel()
	start := time.Now()
	dctx, dcancel := context.WithTimeout(ctx, max(o.timeout/4, min(2*time.Second, o.timeout)))
	c, err := d.DialStream(dctx, net.JoinHostPort(ip.String(), "443"))
	dcancel()
	if err != nil {
		return 0
	}
	defer c.Close()
	if dl, ok := ctx.Deadline(); ok {
		c.SetDeadline(dl)
	}
	tc := tls.Client(c, &tls.Config{ServerName: t.host, NextProtos: []string{"http/1.1"}, RootCAs: o.roots, MinVersion: tls.VersionTLS12})
	hctx, hcancel := context.WithTimeout(ctx, max(o.timeout/2, min(3*time.Second, o.timeout)))
	err = tc.HandshakeContext(hctx)
	hcancel()
	if err != nil {
		return 0
	}
	if _, err := tc.Write([]byte("GET " + t.path + " HTTP/1.1\r\nHost: " + t.host + "\r\nUser-Agent: Mozilla/5.0\r\nConnection: close\r\n\r\n")); err != nil {
		return 0
	}
	br := bufio.NewReaderSize(tc, 512)
	line, err := br.ReadString('\n')
	if err != nil {
		return 0
	}
	var body []byte
	if t.body {
		body, _ = io.ReadAll(io.LimitReader(br, 8192)) // Connection: close (a timeout keeps what arrived)
	}
	if !t.ok(line, body) {
		return 0
	}
	if l := time.Since(start); l > 0 {
		return l
	}
	return time.Nanosecond
}

// idleHoldSurvives is SenPai probeStability: a new TLS connection held idle (hold, at least 500 ms, at most half the time
// left); a read timeout means it survived, a reset or EOF means DPI killed it.
func idleHoldSurvives(ctx context.Context, d transport.StreamDialer, ip netip.Addr, o senpaiOpts, sni string) bool {
	ctx, cancel := context.WithTimeout(ctx, max(o.timeout, 3*time.Second))
	defer cancel()
	dctx, dcancel := context.WithTimeout(ctx, max(o.timeout/4, min(2*time.Second, o.timeout)))
	c, err := d.DialStream(dctx, net.JoinHostPort(ip.String(), "443"))
	dcancel()
	if err != nil {
		return false
	}
	defer c.Close()
	tc := tls.Client(c, &tls.Config{ServerName: sni, NextProtos: []string{"http/1.1"}, InsecureSkipVerify: true}) // verified by edgeTry
	hctx, hcancel := context.WithTimeout(ctx, max(o.timeout/2, min(3*time.Second, o.timeout)))
	err = tc.HandshakeContext(hctx)
	hcancel()
	if err != nil {
		return false
	}
	hold := o.hold
	if dl, ok := ctx.Deadline(); ok {
		if left := time.Until(dl); left < 2*hold {
			hold = left / 2
		}
	}
	if hold < 500*time.Millisecond && o.hold >= 500*time.Millisecond {
		hold = 500 * time.Millisecond
	}
	tc.SetReadDeadline(time.Now().Add(hold))
	_, err = tc.Read(make([]byte, 1))
	var ne net.Error
	return err == nil || errors.As(err, &ne) && ne.Timeout()
}
