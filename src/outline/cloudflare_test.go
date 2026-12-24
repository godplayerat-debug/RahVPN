// 0.12.0-test: the Cloudflare route of hybrid mode (cloudflare.go): sites on Cloudflare's published ranges go to a clean
// Cloudflare edge IP through the desync, WARP when that fails, never Direct; sanctioned Google services stay WARP-only;
// other sites are unaffected. Each test fails without the part it covers (tools/hybridmutants.ps1).
package main

import (
	"bufio"
	"context"
	"crypto/tls"
	"errors"
	"net"
	"net/netip"
	"os"
	"strings"
	"sync/atomic"
	"testing"
	"time"

	"golang.getoutline.org/sdk/transport"
)

const cfIP = "104.16.132.229:443" // an address in Cloudflare's 104.16.0.0/13

// cfRig: the hybrid rig with a Cloudflare route (a fake server standing for the clean edge).
func cfRig(t *testing.T, direct, warp, google, cf *fakeSrv) (*rig, *atomic.Int64) {
	r := newRig(t, direct, warp, google)
	var nc atomic.Int64
	r.h.routes[routeCloudflare] = cf.route(&nc)
	return r, &nc
}

func TestHybridCloudflareRanges(t *testing.T) {
	for _, s := range []string{"104.16.132.229", "104.21.5.5", "172.67.70.1", "188.114.97.3", "162.159.137.232", "104.24.0.1",
		"131.0.72.10", "173.245.48.1", "2606:4700::6810:84e5", "::ffff:104.16.1.1"} {
		if !isCloudflareIP(netip.MustParseAddr(s)) {
			t.Errorf("%s is a Cloudflare address", s)
		}
	}
	for _, s := range []string{"142.250.185.78", "8.8.8.8", "203.0.113.7", "104.28.0.1", "104.15.255.255", "1.1.1.1", "2001:4860::8888"} {
		if isCloudflareIP(netip.MustParseAddr(s)) {
			t.Errorf("%s is not a Cloudflare address", s)
		}
	}
	if isCloudflareIP(netip.Addr{}) {
		t.Error("invalid address")
	}
	// the pinned list is Cloudflare's published one (www.cloudflare.com/ips-v4 + ips-v6, 2026-12-19): 15 v4 + 7 v6
	v4, v6 := 0, 0
	for _, p := range cloudflarePrefixes {
		if p.Addr().Is4() {
			v4++
		} else {
			v6++
		}
	}
	if v4 != 15 || v6 != 7 {
		t.Fatalf("Cloudflare ranges: %d v4 / %d v6, want 15 / 7", v4, v6)
	}
}

// a site on a Cloudflare address takes the Cloudflare route (the client's own ClientHello = original SNI), not Direct or WARP
func TestHybridCloudflareRouteChosen(t *testing.T) {
	direct, warp := newFake(t, "DIRECT", "ok", 0), newFake(t, "WARP", "ok", 0)
	cf := newFake(t, "CF", "ok", 200*time.Millisecond) // slower than both: must still be the route used
	r, nc := cfRig(t, direct, warp, newFake(t, "GOOGLE", "ok", 0), cf)
	for _, sni := range []string{"www.cf-hosted.example", "discord.com", "chat.openai.example"} {
		got, err := request(t, r.srv, cfIP, clientHello(t, sni))
		if err != nil || got != "\x16CF" {
			t.Fatalf("%s on a Cloudflare IP: got %q %v, want the Cloudflare route", sni, got, err)
		}
	}
	// plain HTTP (port 80) to a Cloudflare address too
	cf.set("http", 0)
	if got, err := request(t, r.srv, "104.16.132.229:80", []byte("GET / HTTP/1.1\r\nHost: www.cf-hosted.example\r\n\r\n")); err != nil || !strings.Contains(got, "CF") {
		t.Fatalf("http on a Cloudflare IP: %q %v", got, err)
	}
	if r.nd.Load() != 0 || r.nw.Load() != 0 || nc.Load() != 4 {
		t.Fatalf("Cloudflare sites: direct=%d warp=%d cf=%d, want only the Cloudflare route", r.nd.Load(), r.nw.Load(), nc.Load())
	}
	if st := r.h.statsLine(); !strings.Contains(st, "cfc=4") || !strings.Contains(st, "cloudflare:4") {
		t.Fatalf("stats: %s", st)
	}
}

// the edge fails (reset, filter block page, silence) → WARP, never Direct; the service is then remembered on WARP
func TestHybridCloudflareFallbackToWarp(t *testing.T) {
	direct, warp := newFake(t, "DIRECT", "ok", 0), newFake(t, "WARP", "ok", 0)
	cf := newFake(t, "CF", "reset", 0)
	r, nc := cfRig(t, direct, warp, nil, cf)
	if got, err := request(t, r.srv, cfIP, clientHello(t, "a.cf-hosted.example")); err != nil || got != "\x16WARP" {
		t.Fatalf("edge reset: got %q %v, want WARP", got, err)
	}
	if k, ok := r.h.mem.Get("cf-hosted.example"); !ok || k != routeWarp {
		t.Fatalf("service not remembered on WARP after the edge failed (%v %v)", k, ok)
	}
	// remembered: WARP first, the edge is not even dialed while WARP answers
	n0 := nc.Load()
	if got, err := request(t, r.srv, cfIP, clientHello(t, "b.cf-hosted.example")); err != nil || got != "\x16WARP" {
		t.Fatalf("remembered: got %q %v", got, err)
	}
	if nc.Load() != n0 {
		t.Fatalf("remembered WARP service still dialed the edge first")
	}
	// a filter block page on plain HTTP is not an answer
	cf.set("block", 0)
	warp.set("http", 0)
	if got, err := request(t, r.srv, "104.16.132.229:80", []byte("GET / HTTP/1.1\r\nHost: other-cf.example\r\n\r\n")); err != nil || !strings.Contains(got, "WARP") {
		t.Fatalf("block page: got %q %v, want WARP", got, err)
	}
	// a silent edge: WARP joins after the grace
	cf.set("blackhole", 0)
	warp.set("ok", 0)
	start := time.Now()
	if got, err := request(t, r.srv, cfIP, clientHello(t, "silent-cf.example")); err != nil || got != "\x16WARP" {
		t.Fatalf("silent edge: got %q %v, want WARP", got, err)
	}
	if el := time.Since(start); el > r.h.rememberedGrace+1500*time.Millisecond {
		t.Fatalf("silent edge: WARP answered after %v (grace %v)", el, r.h.rememberedGrace)
	}
	if r.nd.Load() != 0 {
		t.Fatalf("a Cloudflare site touched Direct %d time(s): never a plain direct connection", r.nd.Load())
	}
	if !strings.Contains(r.h.statsLine(), "cfwarp=4") {
		t.Fatalf("stats: %s", r.h.statsLine())
	}
}

// 0.12.0-cf: edge and WARP both down → Direct (ByeDPI on the site's own address) as the last resort, so the Cloudflare route never
// breaks a site that Direct ‖ WARP served before; a Direct block page is still no answer; Direct never joins while WARP answers.
func TestHybridCloudflareLastResortDirect(t *testing.T) {
	direct, warp := newFake(t, "DIRECT", "ok", 0), newFake(t, "WARP", "reset", 0)
	cf := newFake(t, "CF", "reset", 0)
	r, _ := cfRig(t, direct, warp, nil, cf)
	if got, err := request(t, r.srv, cfIP, clientHello(t, "down-cf.example")); err != nil || got != "\x16DIRECT" {
		t.Fatalf("edge and WARP down: got %q %v, want Direct as the last resort", got, err)
	}
	if !strings.Contains(r.h.statsLine(), "cfdirect=1") {
		t.Fatalf("stats: %s", r.h.statsLine())
	}
	if _, ok := r.h.mem.Get("down-cf.example"); ok {
		t.Fatal("last-resort Direct remembered (the edge must stay first for the next connection)")
	}
	// a silent edge and a silent WARP: Direct still answers after them
	cf.set("blackhole", 0)
	warp.set("blackhole", 0)
	if got, err := request(t, r.srv, cfIP, clientHello(t, "silent2-cf.example")); err != nil || got != "\x16DIRECT" {
		t.Fatalf("edge and WARP silent: got %q %v, want Direct", got, err)
	}
	// Direct only gets the filter's block page: no answer at all (never the block page)
	cf.set("reset", 0)
	warp.set("reset", 0)
	direct.set("block", 0)
	if got, _ := request(t, r.srv, "104.16.132.229:80", []byte("GET / HTTP/1.1\r\nHost: blocked-cf.example\r\n\r\n")); strings.Contains(got, "10.10.34") {
		t.Fatalf("block page reached the client: %q", got)
	}
	// WARP answers again: Direct is not touched
	direct.set("ok", 0)
	warp.set("ok", 0)
	n0 := r.nd.Load()
	if got, err := request(t, r.srv, cfIP, clientHello(t, "warp-again-cf.example")); err != nil || got != "\x16WARP" {
		t.Fatalf("WARP back: got %q %v", got, err)
	}
	if r.nd.Load() != n0 {
		t.Fatal("Direct dialed while WARP answered")
	}
}

// the edge works again for a service remembered on WARP (WARP failed): the edge serves and the WARP memory is dropped
func TestHybridCloudflareEdgeBackAfterWarp(t *testing.T) {
	warp := newFake(t, "WARP", "ok", 0)
	cf := newFake(t, "CF", "reset", 0)
	r, _ := cfRig(t, newFake(t, "DIRECT", "ok", 0), warp, nil, cf)
	if got, _ := request(t, r.srv, cfIP, clientHello(t, "x.cf-hosted.example")); got != "\x16WARP" {
		t.Fatalf("got %q", got)
	}
	cf.set("ok", 0)
	warp.set("reset", 0)
	if got, err := request(t, r.srv, cfIP, clientHello(t, "x.cf-hosted.example")); err != nil || got != "\x16CF" {
		t.Fatalf("WARP down: got %q %v, want the edge", got, err)
	}
	if _, ok := r.h.mem.Get("cf-hosted.example"); ok {
		t.Fatal("WARP still remembered after the edge served")
	}
}

// sanctioned Google services stay WARP-only even on a Cloudflare address; Google hosts keep the Google route
func TestHybridCloudflareSanctionedStillWarpOnly(t *testing.T) {
	warp := newFake(t, "WARP", "ok", 0)
	r, nc := cfRig(t, newFake(t, "DIRECT", "ok", 0), warp, newFake(t, "GOOGLE", "ok", 0), newFake(t, "CF", "ok", 0))
	for _, sni := range []string{"play.googleapis.com", "gemini.google.com", "x.firebaseio.com"} {
		if got, err := request(t, r.srv, cfIP, clientHello(t, sni)); err != nil || got != "\x16WARP" {
			t.Fatalf("%s: got %q %v, want WARP", sni, got, err)
		}
	}
	if got, err := request(t, r.srv, cfIP, clientHello(t, "www.youtube.com")); err != nil || got != "\x16GOOGLE" {
		t.Fatalf("youtube on a Cloudflare IP: got %q %v, want the Google route", got, err)
	}
	warp.set("reset", 0)
	if got, err := request(t, r.srv, cfIP, clientHello(t, "play.googleapis.com")); err == nil && got != "" {
		t.Fatalf("WARP down: sanctioned host got %q via another route", got)
	}
	if nc.Load() != 0 || r.nd.Load() != 0 {
		t.Fatalf("sanctioned/Google hosts touched the Cloudflare route (%d) / Direct (%d)", nc.Load(), r.nd.Load())
	}
}

// sites not on Cloudflare, other ports, and an empty edge pool keep the normal path (WARP at once, Direct ‖ WARP measured)
func TestHybridCloudflareOthersUnaffected(t *testing.T) {
	r, nc := cfRig(t, newFake(t, "DIRECT", "ok", 0), newFake(t, "WARP", "ok", 0), nil, newFake(t, "CF", "ok", 0))
	if got, err := tlsReq(t, r.srv, "www.bbc.com"); err != nil || got != "\x16WARP" { // 203.0.113.7: not Cloudflare
		t.Fatalf("non-Cloudflare site: got %q %v, want WARP at once", got, err)
	}
	if k := waitMem(t, r.h, "bbc.com"); k != routeDirect && k != routeWarp {
		t.Fatalf("non-Cloudflare site measured %v", k)
	}
	if got, err := request(t, r.srv, "104.16.132.229:8443", clientHello(t, "alt-port.example")); err != nil || got != "\x16WARP" {
		t.Fatalf("Cloudflare IP on another port: got %q %v, want the normal path", got, err)
	}
	pool := 0
	r.h.cfpool = func() int { return pool }
	if got, err := request(t, r.srv, cfIP, clientHello(t, "nopool.example")); err != nil || got != "\x16WARP" {
		t.Fatalf("no clean Cloudflare IP yet: got %q %v, want the normal path", got, err)
	}
	if nc.Load() != 0 {
		t.Fatalf("Cloudflare route used %d time(s) for non-Cloudflare / other-port / no-pool connections", nc.Load())
	}
	pool = 1
	if got, err := request(t, r.srv, cfIP, clientHello(t, "pool.example")); err != nil || got != "\x16CF" {
		t.Fatalf("pool ready: got %q %v", got, err)
	}
}

// the dialer: best clean edge IP first, a failed one demoted, never the real (DNS) address — that would be plain Direct
func TestHybridCloudflareRouteDial(t *testing.T) {
	good, bad, real := newFake(t, "EDGE-GOOD", "ok", 0), newFake(t, "EDGE-BAD", "reset", 0), newFake(t, "REAL", "ok", 0)
	ipBad, ipGood, ipReal := netip.MustParseAddr("104.16.0.1"), netip.MustParseAddr("104.16.0.2"), netip.MustParseAddr("104.16.132.229")
	addr := map[netip.Addr]*fakeSrv{ipBad: bad, ipGood: good, ipReal: real}
	var realDials atomic.Int64
	dpi := transport.FuncStreamDialer(func(ctx context.Context, raddr string) (transport.StreamConn, error) {
		h, _, _ := net.SplitHostPort(raddr)
		ip := netip.MustParseAddr(h)
		if ip == ipReal {
			realDials.Add(1)
		}
		f := addr[ip]
		if f == nil {
			return nil, errors.New("unknown")
		}
		var d net.Dialer
		c, err := d.DialContext(ctx, "tcp", f.ln.Addr().String())
		if err != nil {
			return nil, err
		}
		return c.(*net.TCPConn), nil
	})
	pool := &googlePool{}
	cfr := &googleRoute{pool: pool, dpi: dpi, poolOnly: true}
	r := newRig(t, newFake(t, "DIRECT", "ok", 0), newFake(t, "WARP", "ok", 0), nil)
	r.h.routes[routeCloudflare] = cfr.dial
	r.h.cfpool = pool.Len
	pool.set([]edgeIP{{IP: ipBad, RTT: time.Millisecond}, {IP: ipGood, RTT: 2 * time.Millisecond}})
	got, err := request(t, r.srv, cfIP, clientHello(t, "a.cf-site.example"))
	if err != nil || (got != "\x16EDGE-GOOD" && got != "\x16WARP") {
		t.Fatalf("got %q %v", got, err)
	}
	if ip, _ := pool.pick(0); ip != ipGood {
		t.Fatalf("failed edge IP not demoted (best now %v)", ip)
	}
	if got, err := request(t, r.srv, cfIP, clientHello(t, "b.cf-site2.example")); err != nil || got != "\x16EDGE-GOOD" {
		t.Fatalf("next connection: got %q %v, want the good edge", got, err)
	}
	// every edge failing: WARP, and the real address is never dialed
	good.set("reset", 0)
	for i := 0; i < 3; i++ {
		if got, err := request(t, r.srv, cfIP, clientHello(t, "c.cf-site3.example")); err != nil || got != "\x16WARP" {
			t.Fatalf("edges down: got %q %v, want WARP", got, err)
		}
	}
	if realDials.Load() != 0 || r.nd.Load() != 0 {
		t.Fatalf("Cloudflare route dialed the real address %d time(s) / Direct %d", realDials.Load(), r.nd.Load())
	}
	// pool tries used up / empty pool: the dialer refuses instead of dialing the real address
	if _, err := cfr.dial(context.Background(), "x.example", ipReal, "443", googlePoolTries); !errors.Is(err, errEdgePoolEmpty) {
		t.Fatalf("tries past the pool: %v, want errEdgePoolEmpty", err)
	}
	pool.set(nil)
	if _, err := cfr.dial(context.Background(), "x.example", ipReal, "443", 0); !errors.Is(err, errEdgePoolEmpty) || realDials.Load() != 0 {
		t.Fatalf("empty pool: %v, real dials %d", err, realDials.Load())
	}
}

// fake Cloudflare edge: TLS for www.cloudflare.com, GET /cdn-cgi/trace answered with status + body; DPI may reset idle TLS
type fakeEdge struct {
	ln       net.Listener
	requests atomic.Int32
	paths    atomic.Value
}

func newCFEdge(t *testing.T, status, body string, rstIdle time.Duration, leaf func(string) tls.Certificate) *fakeEdge {
	ln, err := tls.Listen("tcp", "127.0.0.1:0", &tls.Config{Certificates: []tls.Certificate{leaf("www.cloudflare.com")}})
	if err != nil {
		t.Fatal(err)
	}
	e := &fakeEdge{ln: ln}
	t.Cleanup(func() { ln.Close() })
	go func() {
		for {
			c, err := ln.Accept()
			if err != nil {
				return
			}
			go func(c net.Conn) {
				defer c.Close()
				tc := c.(*tls.Conn)
				if tc.Handshake() != nil {
					return
				}
				if rstIdle > 0 {
					tc.SetReadDeadline(time.Now().Add(rstIdle))
				} else {
					tc.SetReadDeadline(time.Now().Add(10 * time.Second))
				}
				line, err := bufio.NewReader(tc).ReadString('\n')
				if err != nil {
					if tcp, ok := tc.NetConn().(*net.TCPConn); ok {
						tcp.SetLinger(0)
					}
					return
				}
				e.requests.Add(1)
				if f := strings.Fields(line); len(f) > 1 {
					e.paths.Store(f[1])
				}
				tc.Write([]byte(status + "\r\nContent-Type: text/plain\r\nConnection: close\r\n\r\n" + body))
			}(c)
		}
	}()
	return e
}

func TestHybridCloudflareSenpaiProbe(t *testing.T) {
	roots, leaf := testCA(t)
	ip := func(s string) netip.Addr { return netip.MustParseAddr(s) }
	trace := "fl=1\nh=www.cloudflare.com\nip=5.1.1.1\nts=1\nvisit_scheme=https\ncolo=FRA\nloc=IR\n"
	srv := map[netip.Addr]*fakeEdge{
		ip("104.16.0.1"): newCFEdge(t, "HTTP/1.1 200 OK", trace, 0, leaf),
		ip("104.16.0.2"): newCFEdge(t, "HTTP/1.1 200 OK", "<html>blocked</html>", 0, leaf), // no colo: not a Cloudflare edge
		ip("104.16.0.3"): newCFEdge(t, "HTTP/1.1 403 Forbidden", trace, 0, leaf),
		ip("104.16.0.4"): newCFEdge(t, "HTTP/1.1 200 OK", trace, 150*time.Millisecond, leaf), // DPI resets idle TLS
	}
	d := transport.FuncStreamDialer(func(ctx context.Context, raddr string) (transport.StreamConn, error) {
		h, p, _ := net.SplitHostPort(raddr)
		e := srv[netip.MustParseAddr(h)]
		if e == nil || p != "443" {
			return nil, errors.New("unreachable")
		}
		var nd net.Dialer
		c, err := nd.DialContext(ctx, "tcp", e.ln.Addr().String())
		if err != nil {
			return nil, err
		}
		return c.(*net.TCPConn), nil
	})
	probe := senpaiProbeFor(d, fastOpts(roots), cfTarget)
	ctx := context.Background()
	if sc, err := probe(ctx, ip("104.16.0.1")); err != nil || sc.Loss != 0 {
		t.Fatalf("Cloudflare edge: %+v %v, want healthy", sc, err)
	}
	if n := srv[ip("104.16.0.1")].requests.Load(); n != 4 {
		t.Fatalf("edge got %d requests, want SenPai's 4 tries", n)
	}
	if p, _ := srv[ip("104.16.0.1")].paths.Load().(string); p != "/cdn-cgi/trace" {
		t.Fatalf("probe asked %q, want /cdn-cgi/trace", p)
	}
	if _, err := probe(ctx, ip("104.16.0.2")); err == nil {
		t.Fatal("an answer without colo= must not pass (not a Cloudflare edge)")
	}
	if _, err := probe(ctx, ip("104.16.0.3")); err == nil {
		t.Fatal("a 403 must not pass")
	}
	if _, err := probe(ctx, ip("104.16.0.4")); err == nil {
		t.Fatal("an edge whose idle TLS connection is reset must not pass")
	}
	// the Google target does not accept a Cloudflare edge (and vice versa the targets are distinct)
	if _, err := senpaiProbe(d, fastOpts(roots))(ctx, ip("104.16.0.1")); err == nil {
		t.Fatal("a Cloudflare edge passed the Google probe")
	}
	got := scanGoogle(ctx, probe, []netip.Addr{ip("104.16.0.2"), ip("104.16.0.1"), ip("104.16.0.4")}, nil, 8, 3, nil)
	if len(got) != 1 || got[0].IP != ip("104.16.0.1") {
		t.Fatalf("scan = %v, want the one healthy edge", got)
	}
}

// the cache of the network seeds the pool at once (the route is ready before any probe) and is rewritten after the scan
func TestHybridCloudflareCachedPoolReadyAtOnce(t *testing.T) {
	dir := t.TempDir()
	f := dir + "/cf-net.txt"
	os.WriteFile(f, []byte("104.16.0.9\n8.8.8.8\n172.67.1.1\n"), 0o600)
	pool := &googlePool{}
	h := newHybrid(map[routeKind]routeDialer{}, nil)
	h.log = t.Logf
	ctx, cancel := context.WithCancel(context.Background())
	never := transport.FuncStreamDialer(func(ctx context.Context, raddr string) (transport.StreamConn, error) {
		<-ctx.Done()
		return nil, ctx.Err()
	})
	done := make(chan struct{})
	go func() { runCloudflareScan(ctx, never, pool, h, f); close(done) }()
	for end := time.Now().Add(2 * time.Second); pool.Len() == 0 && time.Now().Before(end); time.Sleep(5 * time.Millisecond) {
	}
	a := pool.all()
	cancel()
	<-done
	if len(a) != 2 || a[0] != netip.MustParseAddr("104.16.0.9") || a[1] != netip.MustParseAddr("172.67.1.1") {
		t.Fatalf("pool from the network cache = %v, want its two Cloudflare IPs at once", a)
	}
	if h.up[routeCloudflare].Load() != 1 {
		t.Fatal("route not marked up from the cache")
	}
	if got := cloudflareCacheFile(hybridOpts{cache: "x\\strategy"}); got != "x\\strategy.cloudflare" {
		t.Fatalf("default cache file %q", got)
	}
	if got := cloudflareCacheFile(hybridOpts{cache: "x", cfCache: "y"}); got != "y" {
		t.Fatalf("per-network cache file %q", got)
	}
}

// wiring: the engine has the Cloudflare route, scans with SenPai's probe in the background (never waited for), and the
// app names the cache file per network (uplink).
func cloudflareWiring(run, engines string) error {
	run = strings.ReplaceAll(run, "\r\n", "\n")
	if !strings.Contains(run, "routes[routeCloudflare] = cfr.dial") || !strings.Contains(run, "cfr := &googleRoute{pool: cfPool, dpi: dpi, poolOnly: true}") {
		return errors.New("hybrid engine: no pool-only Cloudflare route")
	}
	if !strings.Contains(run, "senpaiProbeFor(dpi, defaultSenpaiOpts(), cfTarget)") {
		return errors.New("Cloudflare scan must use SenPai's probe with the Cloudflare target")
	}
	if !strings.Contains(run, "go runCloudflareScan(wctx, dpi, cfPool, h, cloudflareCacheFile(o))") {
		return errors.New("Cloudflare scan must run in the background")
	}
	if engines != "" && !strings.Contains(engines, `-cf-cache \"{od}\\cf-{WarpscoutScan.NetKey(NetWatch.UplinkId)}.txt\"";`) {
		return errors.New("app: Cloudflare cache not per network")
	}
	return nil
}

func TestHybridCloudflareWiring(t *testing.T) {
	b, err := os.ReadFile("hybrid_run.go")
	if err != nil {
		t.Fatal(err)
	}
	eng := ""
	if e, err := os.ReadFile("../app/Rah/Engines.cs"); err == nil {
		eng = string(e)
	}
	if err := cloudflareWiring(string(b), eng); err != nil {
		t.Fatal(err)
	}
	if err := cloudflareWiring(strings.ReplaceAll(string(b), "\n", "\r\n"), eng); err != nil {
		t.Fatalf("CRLF: %v", err)
	}
}

// ── 0.12.0-cf: the Cloudflare route in front of a combined manual method (-mode cf) and in Direct mode ──

// frontRig: a SOCKS server whose engine is newCloudflareFront with fallback kind fb (the fake "TUNNEL" or "DIRECT" server); the
// clean edge is the fake cf. A fake Direct route is also registered for the tunnel front, only to prove it is never used.
func frontRig(t *testing.T, fbKind routeKind, fb, cf, direct *fakeSrv) (r *rig, nf, nc *atomic.Int64) {
	r = &rig{t: t}
	nf, nc = &atomic.Int64{}, &atomic.Int64{}
	fbRoute := fb.route(nf)
	h, pool := newCloudflareFront(transport.FuncStreamDialer(func(ctx context.Context, raddr string) (transport.StreamConn, error) {
		return nil, errors.New("no desync in the test")
	}), fbKind, func(ctx context.Context, ip netip.Addr, port string) (net.Conn, error) {
		return fbRoute(ctx, "", ip, port, 0)
	},
		func(ctx context.Context, host string) ([]netip.Addr, error) {
			if strings.HasPrefix(host, "cf-") {
				return []netip.Addr{netip.MustParseAddr("104.16.132.229")}, nil
			}
			return []netip.Addr{netip.MustParseAddr("203.0.113.7")}, nil
		})
	if !h.front || h.routes[fbKind] == nil || h.routes[routeCloudflare] == nil {
		t.Fatalf("front engine: front=%v routes=%v", h.front, h.routes)
	}
	pool.set([]edgeIP{{IP: netip.MustParseAddr("104.16.0.1")}})
	h.routes[routeCloudflare] = cf.route(nc)
	if direct != nil {
		h.routes[routeDirect] = direct.route(&r.nd)
	}
	h.respTimeout, h.rememberedGrace = 2*time.Second, 300*time.Millisecond
	h.log = t.Logf
	r.h = h
	r.st = &state{}
	r.st.ready.Store(true)
	var err error
	if r.srv, err = newSocksServer("127.0.0.1:0", r.st); err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { r.srv.close(); h.close() })
	return r, nf, nc
}

// combined manual method: Cloudflare-hosted sites on the edge, everything else and every edge failure through the chosen method's
// tunnel; never the user's own connection without the edge (no Direct), not even when the edge and the tunnel both fail
func TestHybridCloudflareFrontCombined(t *testing.T) {
	tun, cf, direct := newFake(t, "TUNNEL", "ok", 0), newFake(t, "CF", "ok", 0), newFake(t, "DIRECT", "ok", 0)
	r, nt, nc := frontRig(t, routeTunnel, tun, cf, direct)
	r.srv.hy = r.h
	go r.srv.serve(context.Background())
	if got, err := request(t, r.srv, cfIP, clientHello(t, "www.cf-hosted.example")); err != nil || got != "\x16CF" {
		t.Fatalf("Cloudflare site: got %q %v, want the edge", got, err)
	}
	for _, c := range []struct{ dst, sni string }{
		{"203.0.113.7:443", "www.bbc.com"},          // not on Cloudflare
		{"104.16.132.229:8443", "alt-port.example"}, // Cloudflare address, other port
		{cfIP, "play.googleapis.com"},               // sanctioned Google service keeps the method's exit
		{cfIP, "x.firebaseio.com"},                  // sanctioned service outside the Google route's suffixes: the method's exit too
		{cfIP, "www.youtube.com"},                   // Google host
	} {
		if got, err := request(t, r.srv, c.dst, clientHello(t, c.sni)); err != nil || got != "\x16TUNNEL" {
			t.Fatalf("%s %s: got %q %v, want the chosen method's tunnel", c.dst, c.sni, got, err)
		}
	}
	if nc.Load() != 1 {
		t.Fatalf("edge used %d time(s), want only for the Cloudflare site", nc.Load())
	}
	// the edge fails → the tunnel, remembered (tunnel first next time)
	cf.set("reset", 0)
	if got, err := request(t, r.srv, cfIP, clientHello(t, "a.cf-down.example")); err != nil || got != "\x16TUNNEL" {
		t.Fatalf("edge reset: got %q %v, want the tunnel", got, err)
	}
	if k, ok := r.h.mem.Get("cf-down.example"); !ok || k != routeTunnel {
		t.Fatalf("not remembered on the tunnel: %v %v", k, ok)
	}
	n0 := nc.Load()
	if got, err := request(t, r.srv, cfIP, clientHello(t, "b.cf-down.example")); err != nil || got != "\x16TUNNEL" || nc.Load() != n0 {
		t.Fatalf("remembered: got %q %v, edge dials %d→%d", got, err, n0, nc.Load())
	}
	// a silent edge: the tunnel joins after the grace
	cf.set("blackhole", 0)
	start := time.Now()
	if got, err := request(t, r.srv, cfIP, clientHello(t, "silent-front.example")); err != nil || got != "\x16TUNNEL" {
		t.Fatalf("silent edge: got %q %v", got, err)
	}
	if el := time.Since(start); el > r.h.rememberedGrace+1500*time.Millisecond {
		t.Fatalf("silent edge: tunnel after %v", el)
	}
	// no clean IP yet: straight through the tunnel (the front is ready before its scan)
	r.h.cfpool = func() int { return 0 }
	cf.set("ok", 0)
	n0 = nc.Load()
	if got, err := request(t, r.srv, cfIP, clientHello(t, "nopool-front.example")); err != nil || got != "\x16TUNNEL" || nc.Load() != n0 {
		t.Fatalf("empty pool: got %q %v", got, err)
	}
	r.h.cfpool = func() int { return 1 }
	// edge and tunnel both down: the connection fails, never the user's own line
	cf.set("reset", 0)
	tun.set("reset", 0)
	if got, err := request(t, r.srv, cfIP, clientHello(t, "both-down-front.example")); err == nil && got != "" {
		t.Fatalf("both down: got %q", got)
	}
	if r.nd.Load() != 0 {
		t.Fatalf("combined method used Direct %d time(s): a combined method is not Direct", r.nd.Load())
	}
	if nt.Load() == 0 || !strings.Contains(r.h.statsLine(), "tunnel:") {
		t.Fatalf("stats: %s", r.h.statsLine())
	}
}

// Direct mode: Cloudflare-hosted connections (a Cloudflare address, or a name whose DNS answer is one) go to the edge, the rest keep
// the Direct dialer; an edge failure falls back to Direct (ByeDPI on the site's address), serverless both ways
func TestHybridCloudflareDirectMode(t *testing.T) {
	cf, dfb, plain := newFake(t, "CF", "ok", 0), newFake(t, "DIRECT", "ok", 0), newFake(t, "PLAIN", "ok", 0)
	r, nd, nc := frontRig(t, routeDirect, dfb, cf, nil)
	var np atomic.Int64
	r.st.dialer.Store(transport.StreamDialer(transport.FuncStreamDialer(func(ctx context.Context, raddr string) (transport.StreamConn, error) {
		np.Add(1)
		var d net.Dialer
		c, err := d.DialContext(ctx, "tcp", plain.ln.Addr().String())
		if err != nil {
			return nil, err
		}
		return c.(*net.TCPConn), nil
	})))
	r.srv.cf = r.h
	go r.srv.serve(context.Background())
	if got, err := request(t, r.srv, cfIP, clientHello(t, "www.cf-hosted.example")); err != nil || got != "\x16CF" {
		t.Fatalf("Cloudflare address: got %q %v, want the edge", got, err)
	}
	if got, err := request(t, r.srv, "cf-name.example:443", clientHello(t, "cf-name.example")); err != nil || got != "\x16CF" {
		t.Fatalf("name with a Cloudflare DNS answer: got %q %v, want the edge", got, err)
	}
	for _, dst := range []string{"203.0.113.7:443", "other.example:443", "104.16.132.229:8443"} {
		if got, err := request(t, r.srv, dst, clientHello(t, "x.example")); err != nil || got != "\x16PLAIN" {
			t.Fatalf("%s: got %q %v, want the normal Direct dialer", dst, got, err)
		}
	}
	if nc.Load() != 2 || np.Load() != 3 {
		t.Fatalf("edge %d (want 2), Direct dialer %d (want 3)", nc.Load(), np.Load())
	}
	cf.set("reset", 0)
	if got, err := request(t, r.srv, cfIP, clientHello(t, "edge-down.example")); err != nil || got != "\x16DIRECT" {
		t.Fatalf("edge reset: got %q %v, want Direct", got, err)
	}
	if nd.Load() == 0 {
		t.Fatal("Direct fallback not dialed")
	}
	r.h.cfpool = func() int { return 0 }
	if got, err := request(t, r.srv, cfIP, clientHello(t, "nopool.example")); err != nil || got != "\x16PLAIN" {
		t.Fatalf("no clean IP yet: got %q %v, want the normal Direct dialer", got, err)
	}
}

// wiring: Direct mode gets the route only without NAT64 and only when the app asks (-cf-cache); -mode cf is wired with its fallback
func cfModesWiring(main string) error {
	main = strings.ReplaceAll(main, "\r\n", "\n")
	for _, w := range []string{
		`if *modeFlag == "direct" && nat == nil && *cfCache != "" && !*noCF && *dpiStrategy != "dns" {`,
		`startDirectCloudflare(ctx, srv, ciadpiAddr(*listen), resolver, *cfCache)`,
		`code := runCloudflareFront(ctx, st, srv, cfFrontOpts{listen: *listen, ciadpi: *dpiExe, strategy: *dpiStrategy, cache: *cacheFile, cfCache: *cfCache, fallback: *cfFallback})`,
		`if *modeFlag != "outline" && *modeFlag != "direct" && *modeFlag != "hybrid" && *modeFlag != "cf" {`,
	} {
		if !strings.Contains(main, w) {
			return errors.New("main.go: missing " + w)
		}
	}
	return nil
}

func TestHybridCloudflareModesWiring(t *testing.T) {
	b, err := os.ReadFile("main.go")
	if err != nil {
		t.Fatal(err)
	}
	if err := cfModesWiring(string(b)); err != nil {
		t.Fatal(err)
	}
	// the app: only the truly serverless Direct (direct-pure) asks for the route, with a cache file per network
	if e, err := os.ReadFile("../app/Rah/Engines.cs"); err == nil {
		if !strings.Contains(string(e), `+ (Direct && Pure ? $" -cf-cache \"{od}\\cf-{WarpscoutScan.NetKey(NetWatch.UplinkId)}.txt\"" : "");`) {
			t.Fatal("app: direct-pure does not pass its per-network -cf-cache (Direct mode's Cloudflare route off)")
		}
	}
	f, err := os.ReadFile("cfroute.go")
	if err != nil {
		t.Fatal(err)
	}
	fs := strings.ReplaceAll(string(f), "\r\n", "\n")
	for _, w := range []string{
		"h, cfPool := newCloudflareFront(dpi, routeTunnel, tunnel, hc.lookup4)",
		"go runCloudflareScan(ctx, dpi, cfPool, h, o.cfCache)",
		"hc := newHostCache(newDoHResolverMulti(ipStreamDialer(tunnel)))",
		"h, cfPool := newCloudflareFront(dpi, routeDirect, socksIP(dpiAddr), hc.lookup4)",
		"go runCloudflareScan(ctx, dpi, cfPool, h, cacheFile)",
	} {
		if !strings.Contains(fs, w) {
			t.Fatalf("cfroute.go: missing %s", w)
		}
	}
	// the front is ready at once (before its scan): until the first clean IP every connection goes through the chosen method
	if !strings.Contains(fs, "st.ready.Store(true) // ready at once") {
		t.Fatal("cf front not ready at once")
	}
}

// 0.12.0-cf stage 2: the front (-mode cf) never runs without the chosen method's SOCKS (it would have nowhere to send the rest:
// exit 5 before ciadpi starts), and the edge always gets ByeDPI's desync (a "dns" / empty strategy becomes "auto")
func TestHybridCloudflareFrontFlags(t *testing.T) {
	st := &state{}
	srv, err := newSocksServer("127.0.0.1:0", st)
	if err != nil {
		t.Fatal(err)
	}
	defer srv.close()
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()
	if code := runCloudflareFront(ctx, st, srv, cfFrontOpts{listen: "127.0.0.1:0", ciadpi: "no-such-ciadpi.exe", strategy: "auto"}); code != 5 {
		t.Fatalf("-mode cf without -cf-fallback: exit %d, want 5", code)
	}
	if st.ready.Load() {
		t.Fatal("-mode cf without -cf-fallback reported ready")
	}
	for in, want := range map[string]string{"": "auto", "dns": "auto", "auto": "auto", "tlsrec": "tlsrec", "disorder": "disorder"} {
		if got := frontStrategy(in); got != want {
			t.Fatalf("frontStrategy(%q) = %q, want %q", in, got, want)
		}
	}
}

// 0.12.0-cf-leak (field report 2026-12-21, 6fc87e2): about a minute after connect (the first clean IP) the IP checks showed the user's
// Iranian address and Cloudflare-hosted services that refuse Iran stopped opening. In front of a combined method, IP / identity checks,
// sanctioned services and any /cdn-cgi/trace request keep the chosen method's exit even when they are on Cloudflare and a clean IP is ready.
func TestHybridCloudflareFrontKeepsIPChecksOnTunnel(t *testing.T) {
	tun, cf := newFake(t, "TUNNEL", "ok", 0), newFake(t, "CF", "ok", 0)
	r, _, nc := frontRig(t, routeTunnel, tun, cf, nil)
	r.srv.hy = r.h
	go r.srv.serve(context.Background())
	for _, sni := range []string{"www.cloudflare.com", "icanhazip.com", "ipv4.icanhazip.com", "api.ip.sb", "whatismyipaddress.com",
		"chatgpt.com", "cdn.oaistatic.com", "claude.ai", "api.anthropic.com", "gitlab.com", "WWW.Canva.com."} {
		if got, err := request(t, r.srv, cfIP, clientHello(t, sni)); err != nil || got != "\x16TUNNEL" {
			t.Fatalf("%s on Cloudflare: got %q %v, want the chosen method's exit (never the user's Iranian address)", sni, got, err)
		}
	}
	// a trace page of any Cloudflare-hosted site over plain HTTP prints the client's address: the method's exit
	trace := []byte("GET /cdn-cgi/trace HTTP/1.1\r\nHost: some-cf-site.example\r\n\r\n")
	if got, err := request(t, r.srv, "104.16.132.229:80", trace); err != nil || got != "\x16TUNNEL" {
		t.Fatalf("http /cdn-cgi/trace: got %q %v, want the tunnel", got, err)
	}
	if nc.Load() != 0 {
		t.Fatalf("edge used %d time(s) for IP checks / sanctioned services", nc.Load())
	}
	if !strings.Contains(r.h.statsLine(), "cfkeep=12") {
		t.Fatalf("stats: %s", r.h.statsLine())
	}
	// an ordinary Cloudflare-hosted site still takes the edge (the route itself is unchanged); lookalikes are not on the list
	for _, sni := range []string{"www.cf-hosted.example", "notchatgpt.com", "cloudflare.com.evil.example"} {
		if got, err := request(t, r.srv, cfIP, clientHello(t, sni)); err != nil || got != "\x16CF" {
			t.Fatalf("%s: got %q %v, want the edge", sni, got, err)
		}
	}
	cf.set("http", 0)
	tun.set("http", 0)
	page := []byte("GET /index.html HTTP/1.1\r\nHost: plain-cf.example\r\n\r\n")
	if got, err := request(t, r.srv, "104.16.132.229:80", page); err != nil || !strings.HasSuffix(got, "CF") {
		t.Fatalf("http page: got %q %v, want the edge", got, err)
	}
}

func TestHybridCloudflareTunnelOnlyMatch(t *testing.T) {
	for _, c := range []struct {
		host  string
		first string
		want  bool
	}{
		{"chatgpt.com", "", true}, {"ab.chatgpt.com", "", true}, {"xchatgpt.com", "", false}, {"104.16.1.1", "", false},
		{"", "GET /cdn-cgi/trace HTTP/1.1\r\nHost: a\r\n\r\n", true}, {"", "HEAD /x/CDN-CGI/TRACE?r=1 HTTP/1.1\r\n\r\n", true},
		{"", "GET / HTTP/1.1\r\nX: /cdn-cgi/trace\r\n\r\n", false}, {"example.com", "\x16\x03\x01", false},
	} {
		if got := cfTunnelOnly(c.host, []byte(c.first)); got != c.want {
			t.Errorf("cfTunnelOnly(%q, %q) = %v, want %v", c.host, c.first, got, c.want)
		}
	}
}
