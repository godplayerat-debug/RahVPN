// Tests of the hybrid mode (v0.12.0): Google-domain routing, the per-connection race and its winner, the per-service
// memory, the fallback to WARP when Direct is blocked, re-racing a remembered route that died, and the memory being
// cleared when the session ends (disconnect). Every route is a real local TCP server; the client is a real SOCKS5 client
// talking to the engine's real SOCKS server.
package main

import (
	"bytes"
	"context"
	"crypto/tls"
	"errors"
	"fmt"
	"io"
	"math/rand"
	"net"
	"net/netip"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"golang.getoutline.org/sdk/transport"
)

// ── fake upstream servers ──

type fakeSrv struct {
	t      *testing.T
	ln     net.Listener
	name   string
	mu     sync.Mutex
	mode   string // ok | reset | blackhole | block | http
	delay  time.Duration
	accept atomic.Int64 // connections accepted
	firsts atomic.Int64 // first payloads received
	closed chan string  // a connection closed by the engine (name)
	posts  atomic.Int64
}

func newFake(t *testing.T, name, mode string, delay time.Duration) *fakeSrv {
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	f := &fakeSrv{t: t, ln: ln, name: name, mode: mode, delay: delay, closed: make(chan string, 64)}
	t.Cleanup(func() { ln.Close() })
	go func() {
		for {
			c, err := ln.Accept()
			if err != nil {
				return
			}
			f.accept.Add(1)
			go f.handle(c)
		}
	}()
	return f
}

func (f *fakeSrv) set(mode string, delay time.Duration) {
	f.mu.Lock()
	f.mode, f.delay = mode, delay
	f.mu.Unlock()
}

func (f *fakeSrv) handle(c net.Conn) {
	defer c.Close()
	f.mu.Lock()
	mode, delay := f.mode, f.delay
	f.mu.Unlock()
	buf := make([]byte, 32*1024)
	if mode == "banner" { // server-first protocol (SMTP, SSH…): speaks before the client
		time.Sleep(delay)
		io.WriteString(c, "BANNER-"+f.name)
		io.Copy(io.Discard, c)
		f.closed <- f.name
		return
	}
	n, err := c.Read(buf)
	if err != nil {
		f.closed <- f.name
		return
	}
	f.firsts.Add(1)
	if bytes.HasPrefix(buf[:n], []byte("POST ")) {
		f.posts.Add(1)
	}
	if mode == "flaky" && f.firsts.Load() > 1 { // answers once, then resets every connection
		mode = "reset"
	}
	switch mode {
	case "reset":
		if tc, ok := c.(*net.TCPConn); ok {
			tc.SetLinger(0)
		}
		return
	case "blackhole":
		io.Copy(io.Discard, c)
		f.closed <- f.name
		return
	}
	select {
	case <-time.After(delay):
	}
	var resp string
	switch mode {
	case "ok", "flaky":
		resp = "\x16" + f.name
	case "block":
		resp = "HTTP/1.1 403 Forbidden\r\nContent-Length: 60\r\n\r\n<iframe src=\"http://10.10.34.34?type=Invalid Site\"></iframe>"
	case "http":
		resp = "HTTP/1.1 200 OK\r\nContent-Length: 6\r\n\r\n" + f.name
	}
	if _, err := io.WriteString(c, resp); err != nil {
		f.closed <- f.name
		return
	}
	// echo until the engine closes it
	for {
		n, err := c.Read(buf)
		if err != nil {
			f.closed <- f.name
			return
		}
		c.Write(buf[:n])
	}
}

func (f *fakeSrv) route(dials *atomic.Int64) routeDialer {
	return func(ctx context.Context, host string, ip netip.Addr, port string, n int) (net.Conn, error) {
		if dials != nil {
			dials.Add(1)
		}
		var d net.Dialer
		return d.DialContext(ctx, "tcp", f.ln.Addr().String())
	}
}

// clientHello returns a real TLS ClientHello for sni.
func clientHello(t *testing.T, sni string) []byte {
	a, b := net.Pipe()
	go func() { tls.Client(a, &tls.Config{ServerName: sni, InsecureSkipVerify: true}).Handshake() }()
	buf := make([]byte, 16384)
	b.SetReadDeadline(time.Now().Add(3 * time.Second))
	n, err := b.Read(buf)
	a.Close()
	b.Close()
	if err != nil || n < 50 {
		t.Fatalf("clientHello: %v", err)
	}
	return buf[:n]
}

// ── engine under test ──

type rig struct {
	t                    *testing.T
	h                    *hybrid
	srv, gsrv            *socksServer
	st                   *state
	direct, warp, google *fakeSrv
	nd, nw, ng           atomic.Int64
	cancel               context.CancelFunc
}

func newRig(t *testing.T, direct, warp, google *fakeSrv) *rig {
	r := &rig{t: t, direct: direct, warp: warp, google: google}
	routes := map[routeKind]routeDialer{routeDirect: direct.route(&r.nd), routeWarp: warp.route(&r.nw)}
	if google != nil {
		routes[routeGoogle] = google.route(&r.ng)
	}
	r.h = newHybrid(routes, func(ctx context.Context, host string) ([]netip.Addr, error) {
		return []netip.Addr{netip.MustParseAddr("203.0.113.7")}, nil
	})
	r.h.respTimeout = 2 * time.Second
	r.h.rememberedGrace = 300 * time.Millisecond
	r.h.probeGap = 20 * time.Millisecond
	// background measurements may outlive the test (a stuck fake route): never t.Logf after it ended (panic under -race timing)
	var logMu sync.Mutex
	logDone := false
	r.h.log = func(f string, a ...any) {
		logMu.Lock()
		defer logMu.Unlock()
		if !logDone {
			t.Logf(f, a...)
		}
	}
	t.Cleanup(func() { logMu.Lock(); logDone = true; logMu.Unlock(); r.h.close() })
	r.st = &state{}
	r.st.ready.Store(true)
	ctx, cancel := context.WithCancel(context.Background())
	r.cancel = cancel
	var err error
	if r.srv, err = newSocksServer("127.0.0.1:0", r.st); err != nil {
		t.Fatal(err)
	}
	r.srv.hy = r.h
	if r.gsrv, err = newSocksServer("127.0.0.1:0", r.st); err != nil {
		t.Fatal(err)
	}
	r.gsrv.hy, r.gsrv.forceGoogle = r.h, true
	go r.srv.serve(ctx)
	go r.gsrv.serve(ctx)
	t.Cleanup(func() { cancel(); r.srv.close(); r.gsrv.close() })
	return r
}

// request opens a SOCKS5 CONNECT to ip:port through srv, sends payload and returns the first answer (or an error).
func request(t *testing.T, srv *socksServer, dst string, payload []byte) (string, error) {
	c, err := net.Dial("tcp", srv.ln.Addr().String())
	if err != nil {
		t.Fatal(err)
	}
	defer c.Close()
	c.SetDeadline(time.Now().Add(6 * time.Second))
	c.Write([]byte{5, 1, 0})
	b := make([]byte, 512)
	if _, err := io.ReadFull(c, b[:2]); err != nil {
		return "", err
	}
	host, port, _ := net.SplitHostPort(dst)
	var pn int
	fmt.Sscan(port, &pn)
	req := []byte{5, 1, 0}
	if ip, err := netip.ParseAddr(host); err == nil {
		a := ip.As4()
		req = append(append(req, 1), a[:]...)
	} else {
		req = append(append(req, 3, byte(len(host))), host...)
	}
	req = append(req, byte(pn>>8), byte(pn))
	c.Write(req)
	if _, err := io.ReadFull(c, b[:10]); err != nil {
		return "", err
	}
	if b[1] != 0 {
		return "", fmt.Errorf("socks reply %d", b[1])
	}
	c.Write(payload)
	n, err := c.Read(b)
	if n == 0 {
		return "", fmt.Errorf("no answer: %v", err)
	}
	return string(b[:n]), nil
}

func tlsReq(t *testing.T, srv *socksServer, sni string) (string, error) {
	return request(t, srv, "203.0.113.7:443", clientHello(t, sni))
}

// waitMem waits for the isolated measurement of a service to remember its route.
func waitMem(t *testing.T, h *hybrid, key string) routeKind {
	t.Helper()
	for end := time.Now().Add(8 * time.Second); time.Now().Before(end); time.Sleep(10 * time.Millisecond) {
		if _, busy := h.probing.Load(key); busy {
			continue
		}
		if k, ok := h.mem.Get(key); ok {
			return k
		}
	}
	t.Fatalf("%s: no route remembered", key)
	return 0
}

func drain(f *fakeSrv) {
	for {
		select {
		case <-f.closed:
		default:
			return
		}
	}
}

func waitClosed(t *testing.T, f *fakeSrv, d time.Duration) bool {
	select {
	case <-f.closed:
		return true
	case <-time.After(d):
		return false
	}
}

// ── pure functions ──

func TestHybridGoogleDomains(t *testing.T) {
	for _, h := range []string{"www.google.com", "google.com", "rr3---sn-4g5e6nsz.googlevideo.com", "www.youtube.com", "youtu.be",
		"i.ytimg.com", "yt3.ggpht.com", "fonts.gstatic.com", "www.googleapis.com", "lh3.googleusercontent.com", "www.google.de",
		"www.google.co.uk", "WWW.GOOGLE.COM.", "redirector.gvt1.com"} {
		if !isGoogleHost(h) {
			t.Errorf("%s should use the Google route", h)
		}
	}
	for _, h := range []string{"www.bbc.com", "notgoogle.com", "google.com.evil.net", "mygoogle.com", "youtube.com.example.org",
		"142.250.185.78", "", "cloudflare.com", "gstatic.com.ir", "google.github.io", "google.blogspot.com.evil.org"} {
		if isGoogleHost(h) {
			t.Errorf("%s must not use the Google route", h)
		}
	}
	if !googleNeedsRealIP("rr1---sn-abc.googlevideo.com") || googleNeedsRealIP("www.youtube.com") {
		t.Error("only cache nodes keep their real IP")
	}
}

func TestHybridServiceKey(t *testing.T) {
	for in, want := range map[string]string{"www.bbc.com": "bbc.com", "static.files.bbc.co.uk": "bbc.co.uk", "Cdn.Example.COM.": "example.com",
		"1.2.3.4": "1.2.3.4", "github.io": "github.io", "user.github.io": "user.github.io"} {
		if got := serviceKey(in); got != want {
			t.Errorf("serviceKey(%q) = %q, want %q", in, got, want)
		}
	}
}

func TestHybridSniff(t *testing.T) {
	ch := clientHello(t, "www.example.org")
	if got := tlsSNI(ch); got != "www.example.org" {
		t.Errorf("SNI = %q", got)
	}
	if got := sniffHost([]byte("GET / HTTP/1.1\r\nHost: Example.NET:8080\r\nAccept: */*\r\n\r\n")); got != "example.net" {
		t.Errorf("Host = %q", got)
	}
	if sniffHost([]byte{0x16, 3, 1, 0, 2, 1, 0}) != "" || sniffHost([]byte("SSH-2.0-x\r\n")) != "" {
		t.Error("garbage must give no name")
	}
	if !replayable(ch) || !replayable([]byte("GET / HTTP/1.1\r\n")) || replayable([]byte("POST /x HTTP/1.1\r\n")) || replayable(nil) {
		t.Error("replayable")
	}
}

// ── Google routing ──

func TestHybridGoogleOnlyGoogleRoute(t *testing.T) {
	direct := newFake(t, "DIRECT", "ok", 0)
	warp := newFake(t, "WARP", "ok", 0)
	google := newFake(t, "GOOGLE", "ok", 300*time.Millisecond) // slower than both: must still be the only one used
	r := newRig(t, direct, warp, google)
	for _, sni := range []string{"www.youtube.com", "rr2---sn-x.googlevideo.com", "fonts.gstatic.com", "yt3.ggpht.com", "www.googleapis.com"} {
		got, err := tlsReq(t, r.srv, sni)
		if err != nil || got != "\x16GOOGLE" {
			t.Fatalf("%s: got %q %v, want the Google route", sni, got, err)
		}
	}
	// the Google listener (sing-box route rule) forces the Google route even for a name the engine would not classify
	if got, err := tlsReq(t, r.gsrv, "unknown-name.example"); err != nil || got != "\x16GOOGLE" {
		t.Fatalf("google listener: got %q %v", got, err)
	}
	if r.h.viaGoogleListener.Load() != 1 || !strings.Contains(r.h.statsLine(), "gl=1") {
		t.Fatalf("google listener counter: %s", r.h.statsLine())
	}
	if r.nd.Load() != 0 || r.nw.Load() != 0 {
		t.Fatalf("Google hosts touched Direct (%d) / WARP (%d)", r.nd.Load(), r.nw.Load())
	}
	if r.h.mem.Len() != 0 {
		t.Fatal("Google hosts are not raced, so nothing is remembered")
	}
	// a plain-HTTP Google request (Host header, generate_204 of the tunnel check) also takes the Google route
	google.set("http", 0)
	if got, err := request(t, r.srv, "203.0.113.7:80", []byte("GET /generate_204 HTTP/1.1\r\nHost: www.gstatic.com\r\n\r\n")); err != nil || !strings.Contains(got, "GOOGLE") {
		t.Fatalf("http google: %q %v", got, err)
	}
}

// 0.11.3: Google Play, Firebase, Gemini… refuse Iranian addresses. The Google route is serverless (Iranian IP), so these
// must leave on WARP even when they arrive on the Google listener, never on Direct, and fall back to the Google route
// only when WARP fails.
func TestHybridSanctionedGoogleUsesWarp(t *testing.T) {
	direct := newFake(t, "DIRECT", "ok", 0)
	warp := newFake(t, "WARP", "ok", 200*time.Millisecond) // slower than Direct: must still be the only one used
	google := newFake(t, "GOOGLE", "ok", 0)
	r := newRig(t, direct, warp, google)
	for _, sni := range []string{"play.googleapis.com", "play-fe.googleapis.com", "android.clients.google.com", "play.google.com",
		"gemini.google.com", "firebaseinstallations.googleapis.com", "x.firebaseio.com", "dl.google.com", "developer.android.com"} {
		for _, srv := range []*socksServer{r.srv, r.gsrv} {
			got, err := tlsReq(t, srv, sni)
			if err != nil || got != "\x16WARP" {
				t.Fatalf("%s: got %q %v, want WARP (a foreign exit)", sni, got, err)
			}
		}
	}
	if r.nd.Load() != 0 || r.ng.Load() != 0 {
		t.Fatalf("sanctioned hosts touched Direct (%d) / Google route (%d)", r.nd.Load(), r.ng.Load())
	}
	if r.h.mem.Len() != 0 {
		t.Fatal("sanctioned hosts are not raced, so nothing is remembered")
	}
	if !strings.Contains(r.h.statsLine(), "fx=18") {
		t.Fatalf("foreign-exit counter: %s", r.h.statsLine())
	}
	// the rest of Google keeps the fast serverless route
	if got, err := tlsReq(t, r.srv, "www.youtube.com"); err != nil || got != "\x16GOOGLE" {
		t.Fatalf("youtube: got %q %v, want the Google route", got, err)
	}
	// 0.11.6 exit-prefs REPRO (user 2026-12-19): WARP down → the connection is closed; it never falls back to the Google route or
	// Direct (both the user's Iranian address). 0.11.3 sent it to the Google route as a «last resort».
	warp.set("reset", 0)
	nd0, ng0 := r.nd.Load(), r.ng.Load()
	for _, sni := range []string{"play.googleapis.com", "gemini.google.com", "x.firebaseio.com", "identitytoolkit.googleapis.com"} {
		for _, srv := range []*socksServer{r.srv, r.gsrv} {
			if got, err := tlsReq(t, srv, sni); err == nil && got != "" {
				t.Fatalf("warp down: %s got %q, want no answer (never an Iranian route)", sni, got)
			}
		}
	}
	if r.nd.Load() != nd0 || r.ng.Load() != ng0 {
		t.Fatalf("WARP down: sanctioned hosts touched Direct (%d) / Google route (%d)", r.nd.Load()-nd0, r.ng.Load()-ng0)
	}
	if !strings.Contains(r.h.statsLine(), "fxfail=8") {
		t.Fatalf("foreign-exit failure counter: %s", r.h.statsLine())
	}
}

func TestHybridForeignExitDomains(t *testing.T) {
	for _, h := range []string{"play.googleapis.com", "PLAY.GOOGLEAPIS.COM.", "android.clients.google.com", "gemini.google.com",
		"generativelanguage.googleapis.com", "abc.firebaseio.com", "dl.google.com", "labs.google", "developer.android.com",
		"identitytoolkit.googleapis.com", "alkalimakersuite-pa.clients6.google.com", "dl.l.google.com", "edgedl.me.gvt1.com"} {
		if !needsForeignExit(h) {
			t.Errorf("%s must leave on WARP", h)
		}
	}
	for _, h := range []string{"www.google.com", "www.youtube.com", "fonts.gstatic.com", "www.googleapis.com", "play-lh.googleusercontent.com",
		"notplay.google.com.evil.net", "myfirebaseio.com", "142.250.185.78", ""} {
		if needsForeignExit(h) {
			t.Errorf("%s must keep its normal route", h)
		}
	}
}

func TestHybridGoogleRouteFailover(t *testing.T) {
	good := newFake(t, "EDGE-GOOD", "ok", 0)
	bad := newFake(t, "EDGE-BAD", "reset", 0)
	real := newFake(t, "REAL-NODE", "ok", 0)
	ipBad, ipGood, ipReal := netip.MustParseAddr("142.250.0.1"), netip.MustParseAddr("142.250.0.2"), netip.MustParseAddr("203.0.113.7")
	addr := map[netip.Addr]*fakeSrv{ipBad: bad, ipGood: good, ipReal: real}
	dpi := transport.FuncStreamDialer(func(ctx context.Context, raddr string) (transport.StreamConn, error) {
		h, _, _ := net.SplitHostPort(raddr)
		f := addr[netip.MustParseAddr(h)]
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
	pool.set([]edgeIP{{IP: ipBad, RTT: time.Millisecond}, {IP: ipGood, RTT: 2 * time.Millisecond}})
	gr := &googleRoute{pool: pool, dpi: dpi}
	r := newRig(t, newFake(t, "DIRECT", "ok", 0), newFake(t, "WARP", "ok", 0), nil)
	r.h.routes[routeGoogle] = gr.dial
	if got, err := tlsReq(t, r.srv, "www.google.com"); err != nil || got != "\x16EDGE-GOOD" {
		t.Fatalf("got %q %v, want the next clean edge IP", got, err)
	}
	if ip, _ := pool.pick(0); ip != ipGood {
		t.Fatalf("failed edge IP was not demoted (best now %v)", ip)
	}
	// cache nodes keep their own address
	if got, err := tlsReq(t, r.srv, "rr5---sn-q4f.googlevideo.com"); err != nil || got != "\x16REAL-NODE" {
		t.Fatalf("googlevideo: got %q %v", got, err)
	}
	// front ends serve only the web ports: push (5228) keeps the real address and does not demote the pool
	if got, err := request(t, r.srv, "203.0.113.7:5228", clientHello(t, "mtalk.google.com")); err != nil || got != "\x16REAL-NODE" {
		t.Fatalf("port 5228: got %q %v", got, err)
	}
	if ip, _ := pool.pick(0); ip != ipGood {
		t.Fatal("a non-web port changed the pool order")
	}
	// every clean IP failing → the last try is the DNS answer itself
	good.set("reset", 0)
	if got, err := tlsReq(t, r.srv, "www.google.com"); err != nil || got != "\x16REAL-NODE" {
		t.Fatalf("pool exhausted: got %q %v, want the DNS address as the last try", got, err)
	}
}

func TestGoogleScan(t *testing.T) {
	rtt := map[string]time.Duration{"142.250.1.1": 40 * time.Millisecond, "142.250.1.2": 10 * time.Millisecond, "142.250.1.3": 25 * time.Millisecond}
	var probed atomic.Int64
	probe := func(ctx context.Context, ip netip.Addr) (edgeScore, error) {
		probed.Add(1)
		if d, ok := rtt[ip.String()]; ok {
			return edgeScore{Avg: d}, nil
		}
		return edgeScore{Loss: 100}, errors.New("blocked")
	}
	var seeds []netip.Addr
	for _, s := range []string{"10.0.0.1", "142.250.1.1", "142.250.1.2", "142.250.1.3"} {
		seeds = append(seeds, netip.MustParseAddr(s))
	}
	got := scanGoogle(context.Background(), probe, seeds, nil, 8, 2, nil)
	if len(got) != 3 || got[0].IP.String() != "142.250.1.2" || got[2].IP.String() != "142.250.1.1" {
		t.Fatalf("scan = %v, want the 3 answering IPs fastest first", got)
	}
	samples := sampleRanges(rand.New(rand.NewSource(1)), googleRanges, 40)
	if len(samples) != 40 {
		t.Fatalf("samples = %d", len(samples))
	}
	for _, ip := range samples {
		in := false
		for _, r := range googleRanges {
			if netip.MustParsePrefix(r).Contains(ip) {
				in = true
			}
		}
		if !in || ip.As4()[3] == 0 || ip.As4()[3] == 255 {
			t.Fatalf("sample %v outside the Google ranges", ip)
		}
	}
	// stops early once enough answered
	probed.Store(0)
	many := append(append([]netip.Addr{}, seeds[1:]...), samples...)
	if got := scanGoogle(context.Background(), probe, many, nil, 2, 1, nil); len(got) != 2 || probed.Load() > 3 {
		t.Fatalf("early stop: %d results after %d probes", len(got), probed.Load())
	}
}

// ── race and winner ──

// a new service: the user is served on WARP at once, and the isolated measurement (real answers, not a ping) remembers
// the faster route; both routes really received the user's first bytes in the measurement
func TestHybridRacePicksFirstRealAnswer(t *testing.T) {
	for _, c := range []struct {
		name         string
		dDelay, wDel time.Duration
		want         routeKind
	}{
		{"direct-faster", 20 * time.Millisecond, 250 * time.Millisecond, routeDirect},
		{"warp-faster", 250 * time.Millisecond, 20 * time.Millisecond, routeWarp},
	} {
		t.Run(c.name, func(t *testing.T) {
			direct := newFake(t, "DIRECT", "ok", c.dDelay)
			warp := newFake(t, "WARP", "ok", c.wDel)
			r := newRig(t, direct, warp, nil)
			got, err := tlsReq(t, r.srv, "www.example.com")
			if err != nil || got != "\x16WARP" {
				t.Fatalf("got %q %v, want WARP at once", got, err)
			}
			if k := waitMem(t, r.h, "example.com"); k != c.want {
				t.Fatalf("remembered %v, want %v", k, c.want)
			}
			if direct.firsts.Load() != 3 || warp.firsts.Load() != 4 {
				t.Fatalf("ClientHello reached direct=%d warp=%d, want 3 measurement rounds each (+1 user on WARP)", direct.firsts.Load(), warp.firsts.Load())
			}
			if got, _ := tlsReq(t, r.srv, "www.example.com"); got != "\x16"+strings.ToUpper(c.want.String()) {
				t.Fatalf("second request: %q, want the remembered %v", got, c.want)
			}
		})
	}
}

// nobody waits for the measurement: a slower WARP still serves the first request, Direct (faster) is not used for it
func TestHybridServedOnWarpAtOnce(t *testing.T) {
	direct := newFake(t, "DIRECT", "ok", 0)
	warp := newFake(t, "WARP", "ok", 150*time.Millisecond)
	r := newRig(t, direct, warp, nil)
	start := time.Now()
	if got, err := tlsReq(t, r.srv, "www.first.example"); err != nil || got != "\x16WARP" {
		t.Fatalf("got %q %v, want WARP", got, err)
	}
	if d := time.Since(start); d > time.Second {
		t.Fatalf("first request took %v: it must not wait for the measurement", d)
	}
	if k := waitMem(t, r.h, "first.example"); k != routeDirect {
		t.Fatalf("remembered %v, want direct", k)
	}
	if got, _ := tlsReq(t, r.srv, "www.first.example"); got != "\x16DIRECT" {
		t.Fatalf("after the measurement: %q, want DIRECT", got)
	}
}

// WARP down: the first request is served by Direct at once
func TestHybridWarpDownServedByDirect(t *testing.T) {
	direct := newFake(t, "DIRECT", "ok", 0)
	warp := newFake(t, "WARP", "reset", 0)
	r := newRig(t, direct, warp, nil)
	start := time.Now()
	if got, err := tlsReq(t, r.srv, "www.nowarp.example"); err != nil || got != "\x16DIRECT" {
		t.Fatalf("got %q %v, want DIRECT", got, err)
	}
	if d := time.Since(start); d > time.Second {
		t.Fatalf("took %v", d)
	}
	if k := waitMem(t, r.h, "nowarp.example"); k != routeDirect {
		t.Fatalf("remembered %v", k)
	}
}

// stability before speed: a fast Direct that answers once and then resets loses to a slower, steady WARP
func TestHybridMeasureStabilityBeatsSpeed(t *testing.T) {
	direct := newFake(t, "DIRECT", "flaky", 0)
	warp := newFake(t, "WARP", "ok", 100*time.Millisecond)
	r := newRig(t, direct, warp, nil)
	if got, err := tlsReq(t, r.srv, "www.flaky.example"); err != nil || got != "\x16WARP" {
		t.Fatalf("got %q %v", got, err)
	}
	if k := waitMem(t, r.h, "flaky.example"); k != routeWarp {
		t.Fatalf("remembered %v: the unstable route must lose", k)
	}
}

// jitter counts: same stability, the steadier route wins even with a slightly higher median
func TestHybridMeasureBetter(t *testing.T) {
	ms := time.Millisecond
	steady := probeResult{kind: routeWarp, ok: 3, rounds: 3, med: 120 * ms, jitter: 10 * ms}
	jumpy := probeResult{kind: routeDirect, ok: 3, rounds: 3, med: 100 * ms, jitter: 200 * ms}
	if !better(steady, jumpy) || better(jumpy, steady) {
		t.Fatal("jitter not taken into account")
	}
	if !better(probeResult{ok: 3, med: 900 * ms}, probeResult{ok: 2, med: 10 * ms}) {
		t.Fatal("more good rounds must win")
	}
}

func TestHybridNonReplayableSentOnce(t *testing.T) {
	direct := newFake(t, "DIRECT", "http", 0)
	warp := newFake(t, "WARP", "http", 0)
	r := newRig(t, direct, warp, nil)
	got, err := request(t, r.srv, "203.0.113.7:80", []byte("POST /pay HTTP/1.1\r\nHost: shop.example\r\nContent-Length: 0\r\n\r\n"))
	if err != nil || !strings.HasPrefix(got, "HTTP/1.1 200") {
		t.Fatalf("got %q %v", got, err)
	}
	if n := direct.posts.Load() + warp.posts.Load(); n != 1 {
		t.Fatalf("POST delivered %d times, want exactly once", n)
	}
}

// ── fallback to WARP when Direct is blocked ──

func TestHybridFallbackToWarpWhenDirectBlocked(t *testing.T) {
	for _, mode := range []string{"reset", "blackhole", "block"} {
		t.Run(mode, func(t *testing.T) {
			direct := newFake(t, "DIRECT", mode, 0)
			warp := newFake(t, "WARP", "ok", 150*time.Millisecond)
			if mode == "block" {
				warp.set("http", 150*time.Millisecond)
			}
			r := newRig(t, direct, warp, nil)
			start := time.Now()
			var got string
			var err error
			if mode == "block" {
				got, err = request(t, r.srv, "203.0.113.7:80", []byte("GET / HTTP/1.1\r\nHost: blocked.example\r\n\r\n"))
			} else {
				got, err = tlsReq(t, r.srv, "blocked.example")
			}
			took := time.Since(start)
			if err != nil || !strings.Contains(got, "WARP") {
				t.Fatalf("got %q %v, want WARP", got, err)
			}
			if took > time.Second {
				t.Fatalf("fallback took %v: WARP must answer as soon as it answers, not after Direct times out", took)
			}
			if k := waitMem(t, r.h, "blocked.example"); k != routeWarp {
				t.Fatalf("remembered %v, want warp", k)
			}
			if mode == "blackhole" && !waitClosed(t, direct, 3*time.Second) {
				t.Fatal("the hanging Direct measurement connection was never closed")
			}
		})
	}
}

// ── per-service memory ──

func TestHybridMemoryPerService(t *testing.T) {
	direct := newFake(t, "DIRECT", "ok", 300*time.Millisecond)
	warp := newFake(t, "WARP", "ok", 10*time.Millisecond)
	r := newRig(t, direct, warp, nil)
	if got, _ := tlsReq(t, r.srv, "www.example.com"); got != "\x16WARP" {
		t.Fatalf("first: %q", got)
	}
	if k := waitMem(t, r.h, "example.com"); k != routeWarp {
		t.Fatalf("remembered %v", k)
	}
	nd := r.nd.Load()
	// Direct is now much faster, but the service already has its winner: no race, same route
	direct.set("ok", 0)
	for _, sni := range []string{"cdn.example.com", "www.example.com", "img.static.example.com"} {
		if got, _ := tlsReq(t, r.srv, sni); got != "\x16WARP" {
			t.Fatalf("%s: %q, want the remembered WARP", sni, got)
		}
	}
	if r.nd.Load() != nd {
		t.Fatalf("Direct was dialed again (%d → %d) for a remembered service", nd, r.nd.Load())
	}
	if r.h.races.Load() != 1 || r.h.remembered.Load() != 3 {
		t.Fatalf("races=%d remembered=%d, want 1 and 3", r.h.races.Load(), r.h.remembered.Load())
	}
	// another service gets its own measurement
	if got, _ := tlsReq(t, r.srv, "www.other.org"); got != "\x16WARP" {
		t.Fatalf("other service, first request: %q", got)
	}
	if k := waitMem(t, r.h, "other.org"); k != routeDirect {
		t.Fatal("other.org must remember direct")
	}
	if got, _ := tlsReq(t, r.srv, "www.other.org"); got != "\x16DIRECT" {
		t.Fatalf("other service: %q", got)
	}
	if !strings.Contains(r.h.statsLine(), "mem=2") {
		t.Fatalf("stats: %s", r.h.statsLine())
	}
}

func TestHybridRememberedRouteDiesReraces(t *testing.T) {
	direct := newFake(t, "DIRECT", "ok", 0)
	warp := newFake(t, "WARP", "ok", 200*time.Millisecond)
	r := newRig(t, direct, warp, nil)
	tlsReq(t, r.srv, "www.news.example")
	if k := waitMem(t, r.h, "news.example"); k != routeDirect {
		t.Fatalf("first: remembered %v", k)
	}
	direct.set("reset", 0) // Direct gets blocked mid-session
	if got, err := tlsReq(t, r.srv, "www.news.example"); err != nil || got != "\x16WARP" {
		t.Fatalf("after Direct died: %q %v, want WARP", got, err)
	}
	if r.h.reraced.Load() != 1 || r.h.races.Load() != 2 {
		t.Fatalf("reraced=%d races=%d, want one new race", r.h.reraced.Load(), r.h.races.Load())
	}
	if k, _ := r.h.mem.Get("news.example"); k != routeWarp {
		t.Fatalf("memory = %v, want the new winner warp", k)
	}
	if got, _ := tlsReq(t, r.srv, "www.news.example"); got != "\x16WARP" || r.h.races.Load() != 2 {
		t.Fatalf("third request must use WARP without a race (%q, races=%d)", got, r.h.races.Load())
	}
}

// ── memory cleared on disconnect ──

func TestHybridMemoryClearedOnDisconnect(t *testing.T) {
	direct := newFake(t, "DIRECT", "ok", 300*time.Millisecond)
	warp := newFake(t, "WARP", "ok", 10*time.Millisecond)
	r := newRig(t, direct, warp, nil)
	tlsReq(t, r.srv, "www.example.com")
	tlsReq(t, r.srv, "www.other.org")
	waitMem(t, r.h, "example.com")
	waitMem(t, r.h, "other.org")
	if r.h.mem.Len() != 2 {
		t.Fatalf("mem=%d", r.h.mem.Len())
	}
	r.h.close() // disconnect
	if r.h.mem.Len() != 0 {
		t.Fatal("memory survived the disconnect")
	}
	// a new connection session starts empty and races again (Direct is the faster route now)
	direct.set("ok", 0)
	warp.set("ok", 300*time.Millisecond)
	r2 := newRig(t, direct, warp, nil)
	if r2.h.mem.Len() != 0 {
		t.Fatal("new session must start with an empty memory")
	}
	tlsReq(t, r2.srv, "www.example.com")
	if k := waitMem(t, r2.h, "example.com"); k != routeDirect || r2.h.races.Load() != 1 {
		t.Fatalf("new session: %v races=%d, want a fresh measurement won by DIRECT", k, r2.h.races.Load())
	}
}

// the session end in runHybrid (Ctrl+C from the app's disconnect) clears the memory too: a real engine session
func TestHybridSessionEndClearsMemory(t *testing.T) {
	direct := newFake(t, "DIRECT", "ok", 0)
	warp := newFake(t, "WARP", "ok", 100*time.Millisecond)
	h := newHybrid(map[routeKind]routeDialer{routeDirect: direct.route(nil), routeWarp: warp.route(nil)}, nil)
	h.log = t.Logf
	ctx, cancel := context.WithCancel(context.Background())
	done := make(chan struct{})
	go func() { // what runHybrid does around the session
		defer close(done)
		defer h.close()
		<-ctx.Done()
	}()
	ip := netip.MustParseAddr("203.0.113.7")
	if a, err := h.open(context.Background(), "www.example.com", ip, "443", clientHello(t, "www.example.com"), false); err != nil {
		t.Fatal(err)
	} else {
		a.conn.Close()
	}
	waitMem(t, h, "example.com")
	if h.mem.Len() != 1 {
		t.Fatal("not remembered")
	}
	cancel()
	<-done
	if h.mem.Len() != 0 {
		t.Fatal("session end did not clear the memory")
	}
}

func TestHybridNotReadyRefuses(t *testing.T) {
	r := newRig(t, newFake(t, "DIRECT", "ok", 0), newFake(t, "WARP", "ok", 0), nil)
	r.st.ready.Store(false)
	if _, err := tlsReq(t, r.srv, "www.example.com"); err == nil {
		t.Fatal("must refuse while the routes are warming up")
	}
}

// a loser that hangs while dialing (ignores cancellation) must not delay the winner
func TestHybridRaceDoesNotWaitForLoser(t *testing.T) {
	direct := newFake(t, "DIRECT", "ok", 0)
	warp := newFake(t, "WARP", "ok", 0)
	r := newRig(t, direct, warp, nil)
	r.h.routes[routeWarp] = func(ctx context.Context, host string, ip netip.Addr, port string, n int) (net.Conn, error) {
		time.Sleep(4 * time.Second) // a stuck SOCKS handshake that only its own deadline ends
		return nil, errors.New("late")
	}
	start := time.Now()
	if got, err := tlsReq(t, r.srv, "www.fast.example"); err != nil || got != "\x16DIRECT" {
		t.Fatalf("got %q %v", got, err)
	}
	if d := time.Since(start); d > time.Second {
		t.Fatalf("the winner waited %v for the stuck loser", d)
	}
}

// the remembered route hangs (no reset, no answer): the other route joins after the grace, not after the full timeout
func TestHybridRememberedRouteHangs(t *testing.T) {
	direct := newFake(t, "DIRECT", "ok", 0)
	warp := newFake(t, "WARP", "ok", 150*time.Millisecond)
	r := newRig(t, direct, warp, nil)
	tlsReq(t, r.srv, "www.site.example")
	if k := waitMem(t, r.h, "site.example"); k != routeDirect {
		t.Fatalf("first: remembered %v", k)
	}
	time.Sleep(100 * time.Millisecond)
	drain(direct)
	direct.set("blackhole", 0)
	start := time.Now()
	got, err := tlsReq(t, r.srv, "www.site.example")
	if err != nil || got != "\x16WARP" {
		t.Fatalf("got %q %v, want WARP after the grace", got, err)
	}
	if d := time.Since(start); d > 1500*time.Millisecond {
		t.Fatalf("took %v (grace 300 ms + WARP 150 ms expected)", d)
	}
	if k, _ := r.h.mem.Get("site.example"); k != routeWarp || r.h.reraced.Load() != 1 {
		t.Fatalf("memory %v reraced %d", k, r.h.reraced.Load())
	}
	if !waitClosed(t, direct, time.Second) {
		t.Fatal("the hanging Direct connection was not closed when WARP won")
	}
}

// server-first protocols (nothing to replay): raced on the connection, served, but such a winner is not remembered
func TestHybridConnectOnlyWinnerNotRemembered(t *testing.T) {
	direct := newFake(t, "DIRECT", "banner", 0)
	warp := newFake(t, "WARP", "banner", 0)
	r := newRig(t, direct, warp, nil)
	got, err := request(t, r.srv, "198.51.100.9:25", nil)
	if err != nil || !strings.HasPrefix(got, "BANNER-") {
		t.Fatalf("got %q %v", got, err)
	}
	time.Sleep(300 * time.Millisecond)
	if r.h.mem.Len() != 0 {
		t.Fatal("a winner decided by a bare connect was remembered")
	}
}

// the Google route's wrapped connection keeps TCP half-close (a client that shuts its sending side still gets the answer)
func TestHybridEdgeConnHalfClose(t *testing.T) {
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer ln.Close()
	go func() {
		c, err := ln.Accept()
		if err != nil {
			return
		}
		defer c.Close()
		b, _ := io.ReadAll(c) // until the half-close
		c.Write(append([]byte("got:"), b...))
	}()
	raw, err := net.Dial("tcp", ln.Addr().String())
	if err != nil {
		t.Fatal(err)
	}
	ec := &edgeConn{Conn: raw, fail: func() {}}
	ec.Write([]byte("req"))
	if err := ec.CloseWrite(); err != nil {
		t.Fatal(err)
	}
	ec.SetReadDeadline(time.Now().Add(3 * time.Second))
	b, err := io.ReadAll(ec)
	if string(b) != "got:req" {
		t.Fatalf("after half-close got %q %v", b, err)
	}
}

// idle warm connections to the Google edge that expire unused are closed (no pile-up of open connections while there is
// no Google traffic for a long time: keepWarm only calls count and put)
func TestGoogleWarmIdleExpiredClosed(t *testing.T) {
	w := &warmIdle{maxAge: 50 * time.Millisecond}
	ip := netip.MustParseAddr("142.250.1.1")
	var peers []net.Conn
	for i := 0; i < 2; i++ {
		a, b := net.Pipe()
		peers = append(peers, b)
		w.put(ip, a)
	}
	if n := w.count(ip); n != 2 {
		t.Fatalf("fresh idle connections: %d, want 2", n)
	}
	time.Sleep(120 * time.Millisecond)
	if n := w.count(ip); n != 0 {
		t.Fatalf("expired idle connections still counted: %d", n)
	}
	for i, b := range peers {
		b.SetReadDeadline(time.Now().Add(time.Second))
		if _, err := b.Read(make([]byte, 1)); err != io.EOF {
			t.Fatalf("expired idle connection %d not closed (read: %v)", i, err)
		}
	}
	w.mu.Lock()
	left := len(w.conns)
	w.mu.Unlock()
	if left != 0 {
		t.Fatalf("%d expired connection(s) kept in the pool", left)
	}
}

// 0.11.5-test: the app's scan-time level sizes the clean Google edge scan; zero keeps the old 8 / 16 / 48.
func TestGoogleScanSizeFromLevel(t *testing.T) {
	if k, c, s := googleScanSize(hybridOpts{}); k != 8 || c != 16 || s != 48 {
		t.Fatalf("defaults changed: %d %d %d", k, c, s)
	}
	if k, c, s := googleScanSize(hybridOpts{googleKeep: 10, googleConc: 48, googleSamples: 480}); k != 10 || c != 48 || s != 480 {
		t.Fatalf("level ignored: %d %d %d", k, c, s)
	}
}
