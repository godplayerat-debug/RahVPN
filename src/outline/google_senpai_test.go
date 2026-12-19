// 0.12.0-test: the Google edge scan uses SenPaiScanner's Phase-1 method (google.go senpaiProbe). Each test fails without the
// part of the method it covers (tools/hybridmutants.ps1).
package main

import (
	"bufio"
	"context"
	"crypto/ecdsa"
	"crypto/elliptic"
	cryptorand "crypto/rand"
	"crypto/tls"
	"crypto/x509"
	"crypto/x509/pkix"
	"errors"
	"math/big"
	"net"
	"net/netip"
	"os"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"golang.getoutline.org/sdk/transport"
)

// fake Google front end per IP: what it does with a request and with an idle connection.
type gfeMode struct {
	answer    string        // status line for GET /generate_204 ("" = never answers)
	delay     time.Duration // before answering
	rstIdle   time.Duration // > 0: an idle connection (no request) is reset after this long (DPI)
	wrongCert bool          // certificate not for www.google.com (hijack)
	failFirst int32         // the first n requests get no answer (flaky)
}

type gfe struct {
	ln       net.Listener
	mode     gfeMode
	requests atomic.Int32 // GET requests seen
	conns    atomic.Int32 // TLS connections accepted
	paths    sync.Map
}

func testCA(t *testing.T) (*x509.CertPool, func(host string) tls.Certificate) {
	t.Helper()
	caKey, _ := ecdsa.GenerateKey(elliptic.P256(), cryptorand.Reader)
	caTpl := &x509.Certificate{SerialNumber: big.NewInt(1), Subject: pkix.Name{CommonName: "rah test CA"}, NotBefore: time.Now().Add(-time.Hour),
		NotAfter: time.Now().Add(time.Hour), IsCA: true, KeyUsage: x509.KeyUsageCertSign, BasicConstraintsValid: true}
	caDER, err := x509.CreateCertificate(cryptorand.Reader, caTpl, caTpl, &caKey.PublicKey, caKey)
	if err != nil {
		t.Fatal(err)
	}
	ca, _ := x509.ParseCertificate(caDER)
	pool := x509.NewCertPool()
	pool.AddCert(ca)
	leaf := func(host string) tls.Certificate {
		k, _ := ecdsa.GenerateKey(elliptic.P256(), cryptorand.Reader)
		tpl := &x509.Certificate{SerialNumber: big.NewInt(time.Now().UnixNano()), Subject: pkix.Name{CommonName: host}, DNSNames: []string{host},
			NotBefore: time.Now().Add(-time.Hour), NotAfter: time.Now().Add(time.Hour), ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth}}
		der, err := x509.CreateCertificate(cryptorand.Reader, tpl, ca, &k.PublicKey, caKey)
		if err != nil {
			t.Fatal(err)
		}
		return tls.Certificate{Certificate: [][]byte{der}, PrivateKey: k}
	}
	return pool, leaf
}

func newGFE(t *testing.T, m gfeMode, leaf func(string) tls.Certificate) *gfe {
	t.Helper()
	host := "www.google.com"
	if m.wrongCert {
		host = "blocked.example"
	}
	ln, err := tls.Listen("tcp", "127.0.0.1:0", &tls.Config{Certificates: []tls.Certificate{leaf(host)}})
	if err != nil {
		t.Fatal(err)
	}
	g := &gfe{ln: ln, mode: m}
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
				g.conns.Add(1)
				if m.rstIdle > 0 {
					tc.SetReadDeadline(time.Now().Add(m.rstIdle))
				} else {
					tc.SetReadDeadline(time.Now().Add(10 * time.Second))
				}
				line, err := bufio.NewReader(tc).ReadString('\n')
				if err != nil {
					if tcp, ok := tc.NetConn().(*net.TCPConn); ok {
						tcp.SetLinger(0) // RST, like a DPI box
					}
					return
				}
				n := g.requests.Add(1)
				f := strings.Fields(line)
				if len(f) > 1 {
					g.paths.Store(f[1], true)
				}
				if n <= m.failFirst || m.answer == "" {
					time.Sleep(3 * time.Second)
					return
				}
				time.Sleep(m.delay)
				tc.Write([]byte(m.answer + "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"))
			}(c)
		}
	}()
	return g
}

func gfeDialer(m map[netip.Addr]*gfe) transport.StreamDialer {
	return transport.FuncStreamDialer(func(ctx context.Context, raddr string) (transport.StreamConn, error) {
		h, p, _ := net.SplitHostPort(raddr)
		g := m[netip.MustParseAddr(h)]
		if g == nil || p != "443" {
			return nil, errors.New("unreachable")
		}
		var d net.Dialer
		c, err := d.DialContext(ctx, "tcp", g.ln.Addr().String())
		if err != nil {
			return nil, err
		}
		return c.(*net.TCPConn), nil
	})
}

func fastOpts(roots *x509.CertPool) senpaiOpts {
	return senpaiOpts{tries: senpaiTries, timeout: 1500 * time.Millisecond, hold: 400 * time.Millisecond, roots: roots}
}

// SenPaiScanner constants as published (prober defaultPhase1ProbeConfig / probeStability) and its health and rank rules.
func TestGoogleSenpaiRules(t *testing.T) {
	if senpaiTries != 4 || senpaiTimeout != 5*time.Second || senpaiIdleHold != 1500*time.Millisecond {
		t.Fatalf("SenPai defaults: tries %d timeout %v hold %v, want 4 / 5s / 1.5s", senpaiTries, senpaiTimeout, senpaiIdleHold)
	}
	if o := defaultSenpaiOpts(); o.tries != 4 || o.timeout != 5*time.Second || o.hold != 1500*time.Millisecond || o.roots != nil {
		t.Fatalf("default opts %+v", o)
	}
	ms := func(v ...int) []time.Duration {
		var l []time.Duration
		for _, x := range v {
			l = append(l, time.Duration(x)*time.Millisecond)
		}
		return l
	}
	s := senpaiScore(ms(100, 0, 200, 300))
	if s.Avg != 200*time.Millisecond || s.Loss != 25 || s.Jitter < 81*time.Millisecond || s.Jitter > 82*time.Millisecond {
		t.Fatalf("score = %+v, want avg 200ms loss 25 jitter 81.6ms (population stddev of the successes)", s)
	}
	for _, c := range []struct {
		lat  []time.Duration
		want bool
	}{{ms(10, 20, 30, 40), true}, {ms(10, 0, 30, 40), true}, {ms(10, 0, 0, 40), false}, {ms(10), false}, {ms(0, 0, 0, 0), false}, {ms(10, 20), true}} {
		if got := senpaiHealthy(c.lat); got != c.want {
			t.Errorf("healthy(%v) = %v, want %v", c.lat, got, c.want)
		}
	}
	a := edgeIP{RTT: 100 * time.Millisecond, Loss: 25}
	b := edgeIP{RTT: 100 * time.Millisecond, Loss: 0, Jitter: 50 * time.Millisecond}
	c := edgeIP{RTT: 100 * time.Millisecond, Loss: 0, Jitter: 5 * time.Millisecond}
	d := edgeIP{RTT: 90 * time.Millisecond, Loss: 25, Jitter: 90 * time.Millisecond}
	if !edgeLess(d, c) || !edgeLess(c, b) || !edgeLess(b, a) || edgeLess(a, b) {
		t.Fatalf("order must be average, then loss, then jitter")
	}
}

// the probe: 4 tries of a real GET /generate_204 for www.google.com (204 only), each followed by the idle-hold check
func TestGoogleSenpaiProbe(t *testing.T) {
	roots, leaf := testCA(t)
	ip := func(s string) netip.Addr { return netip.MustParseAddr(s) }
	srv := map[netip.Addr]*gfe{
		ip("142.250.0.1"): newGFE(t, gfeMode{answer: "HTTP/1.1 204 No Content", delay: 30 * time.Millisecond}, leaf),
		ip("142.250.0.2"): newGFE(t, gfeMode{answer: "HTTP/1.1 200 OK"}, leaf),                                          // block page / not a Google 204
		ip("142.250.0.3"): newGFE(t, gfeMode{answer: "HTTP/1.1 204 No Content", rstIdle: 150 * time.Millisecond}, leaf), // DPI resets idle TLS
		ip("142.250.0.4"): newGFE(t, gfeMode{answer: "HTTP/1.1 204 No Content", wrongCert: true}, leaf),                 // hijack
		ip("142.250.0.5"): newGFE(t, gfeMode{answer: "HTTP/1.1 204 No Content", failFirst: 1}, leaf),                    // one lost try of 4
		ip("142.250.0.6"): newGFE(t, gfeMode{answer: ""}, leaf),                                                         // TLS ok, never answers
	}
	probe := senpaiProbe(gfeDialer(srv), fastOpts(roots))
	ctx := context.Background()

	sc, err := probe(ctx, ip("142.250.0.1"))
	if err != nil || sc.Loss != 0 || sc.Avg < 30*time.Millisecond {
		t.Fatalf("good front end: %+v %v, want healthy, 0 loss, avg >= the 30 ms answer delay", sc, err)
	}
	if n := srv[ip("142.250.0.1")].requests.Load(); n != 4 {
		t.Fatalf("good front end got %d requests, want SenPai's 4 tries", n)
	}
	if _, ok := srv[ip("142.250.0.1")].paths.Load("/generate_204"); !ok {
		t.Fatalf("probe must GET /generate_204")
	}
	if n := srv[ip("142.250.0.1")].conns.Load(); n != 8 {
		t.Fatalf("good front end got %d TLS connections, want 8 (a request and an idle hold per try)", n)
	}
	if _, err := probe(ctx, ip("142.250.0.2")); err == nil {
		t.Fatalf("a 200 (block page) must not pass: only a 204 proves a Google front end")
	}
	if _, err := probe(ctx, ip("142.250.0.3")); err == nil {
		t.Fatalf("an edge whose idle TLS connection is reset (DPI) must not pass (SenPai idle-hold)")
	}
	if _, err := probe(ctx, ip("142.250.0.4")); err == nil {
		t.Fatalf("a front end without a valid www.google.com certificate must not pass")
	}
	sc, err = probe(ctx, ip("142.250.0.5"))
	if err != nil || sc.Loss != 25 {
		t.Fatalf("one lost try of 4: %+v %v, want healthy with 25%% loss", sc, err)
	}
	start := time.Now()
	if _, err := probe(ctx, ip("142.250.0.6")); err == nil {
		t.Fatalf("silent front end must not pass")
	}
	if n := srv[ip("142.250.0.6")].requests.Load(); n != 2 {
		t.Fatalf("silent front end got %d requests, want 2 (healthy impossible after 2 failed tries)", n)
	}
	if el := time.Since(start); el > 2*1500*time.Millisecond+time.Second {
		t.Fatalf("silent front end took %v", el)
	}
	if _, err := probe(ctx, ip("142.250.0.9")); err == nil {
		t.Fatalf("unreachable IP must not pass")
	}
}

// the scan: healthy IPs only, SenPai order, each healthy IP handed over as soon as it is measured
func TestGoogleSenpaiScan(t *testing.T) {
	roots, leaf := testCA(t)
	ip := func(s string) netip.Addr { return netip.MustParseAddr(s) }
	srv := map[netip.Addr]*gfe{
		ip("142.250.1.1"): newGFE(t, gfeMode{answer: "HTTP/1.1 204 No Content", delay: 120 * time.Millisecond}, leaf),
		ip("142.250.1.2"): newGFE(t, gfeMode{answer: "HTTP/1.1 204 No Content", delay: 10 * time.Millisecond}, leaf),
		ip("142.250.1.3"): newGFE(t, gfeMode{answer: "HTTP/1.1 204 No Content", rstIdle: 100 * time.Millisecond}, leaf),
		ip("142.250.1.4"): newGFE(t, gfeMode{answer: "HTTP/1.1 302 Found"}, leaf),
	}
	var mu sync.Mutex
	var early []netip.Addr
	got := scanGoogle(context.Background(), senpaiProbe(gfeDialer(srv), fastOpts(roots)),
		[]netip.Addr{ip("142.250.1.1"), ip("142.250.1.2"), ip("142.250.1.3"), ip("142.250.1.4")}, nil, 8, 4,
		func(e edgeIP) { mu.Lock(); early = append(early, e.IP); mu.Unlock() })
	if len(got) != 2 || got[0].IP != ip("142.250.1.2") || got[1].IP != ip("142.250.1.1") {
		t.Fatalf("scan = %v, want the two healthy front ends, faster first", got)
	}
	if len(early) != 2 {
		t.Fatalf("onGood got %v, want each healthy IP", early)
	}
	// the pool takes them in rank order while the scan runs
	p := &googlePool{}
	rank := map[netip.Addr]edgeIP{}
	for _, e := range []edgeIP{got[1], got[0]} {
		rank[e.IP] = e
		p.add(e, rank)
	}
	if a := p.all(); len(a) != 2 || a[0] != got[0].IP {
		t.Fatalf("pool %v, want the faster IP first", a)
	}
	p.add(got[0], rank)
	if p.Len() != 2 {
		t.Fatalf("pool must not hold an IP twice")
	}
}

// wiring: the Google route of hybrid mode scans with the SenPai probe and is ready at its first healthy IP.
// The check normalises line ends: a Windows checkout (CI, core.autocrlf) has CRLF (CI 50511912138 failed on "\n\t\t})").
func senpaiWiring(src string) error {
	src = strings.ReplaceAll(src, "\r\n", "\n")
	if strings.Count(src, "senpaiProbe(dpi, defaultSenpaiOpts())") != 2 || strings.Contains(src, "tlsProbe(") {
		return errors.New("both Google scans (start and background rescan) must use senpaiProbe")
	}
	if !strings.Contains(src, "googleReadyOnce.Do(func() { close(googleReady) })\n\t\t})") || !strings.Contains(src, "upCh, googleReady, o.timeout") {
		return errors.New("hybrid must be ready for Google at the first healthy edge IP")
	}
	return nil
}

func TestGoogleSenpaiWiring(t *testing.T) {
	b, err := os.ReadFile("hybrid_run.go")
	if err != nil {
		t.Fatal(err)
	}
	src := string(b)
	if err := senpaiWiring(src); err != nil {
		t.Fatal(err)
	}
	lf := strings.ReplaceAll(src, "\r\n", "\n")
	if err := senpaiWiring(strings.ReplaceAll(lf, "\n", "\r\n")); err != nil {
		t.Fatalf("same source with CRLF line ends (Windows checkout): %v", err)
	}
}
