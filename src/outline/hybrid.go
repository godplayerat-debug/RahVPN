// RahVPN engine — "حالت ترکیبی" (hybrid mode, v0.12.0, Windows x64 app).
//
//	sing-box TUN ──SOCKS5──▶ rah-outline -mode hybrid
//	   Google hosts  ──▶ Google route: serverless, straight to pre-scanned clean Google edge IPs, ByeDPI TLS desync (google.go)
//	   sites on Cloudflare IPs ──▶ Cloudflare route: serverless, a clean Cloudflare edge IP + ByeDPI; WARP if it fails (cloudflare.go)
//	   everything else ──▶ race: Direct (ByeDPI, no NAT64, no Psiphon, no server) ‖ Cloudflare WARP (aether SOCKS)
//
// Nobody waits for a measurement: a service with no winner yet is served on WARP at once (Direct only if WARP fails or
// gives no answer within the grace). At the same moment an isolated measurement starts on separate connections: the
// client's first bytes (TLS ClientHello / GET) are replayed on Direct and on WARP for a few rounds; a round counts only
// when the server really answers (a TLS handshake record / an HTTP status line that is not Iran's block page). The route
// with the most good rounds wins (stability), ties go to the lower median answer time plus half the jitter (speed). The winner is remembered per service (eTLD+1) for the rest
// of this engine session, and every later connection to that service goes straight to it. If the remembered route fails,
// the other route takes over at once and becomes the new winner. The memory lives only in this process: disconnecting
// stops the engine and the memory is gone (it is also cleared explicitly when the session ends).
//
// Copyright (C) RahVPN contributors. GPL-3.0 (see repository LICENSE).

package main

import (
	"bytes"
	"context"
	"encoding/binary"
	"errors"
	"fmt"
	"net"
	"net/netip"
	"sort"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"golang.org/x/net/publicsuffix"
)

// routeKind is one way out of the hybrid engine.
type routeKind int

const (
	routeDirect     routeKind = iota // ByeDPI desync on the user's own connection (no server)
	routeWarp                        // Cloudflare WARP (aether)
	routeGoogle                      // clean Google edge IP + ByeDPI desync (no server)
	routeCloudflare                  // 0.12.0-test: clean Cloudflare edge IP + ByeDPI desync (no server), WARP when it fails
	routeTunnel                      // 0.12.0-cf: the chosen method's own SOCKS (Cloudflare front of a combined manual method, -mode cf)
	nRoutes
)

func (k routeKind) String() string {
	switch k {
	case routeDirect:
		return "direct"
	case routeWarp:
		return "warp"
	case routeGoogle:
		return "google"
	case routeCloudflare:
		return "cloudflare"
	case routeTunnel:
		return "tunnel"
	}
	return "?"
}

// googleSuffixes: Google sites and services that only use the Google route. sing-box gets the same list (SingBoxConfig.cs,
// checked in CI against -print-google-domains). Any registrable domain whose first label is "google" (google.de,
// google.co.uk…) is Google too.
var googleSuffixes = []string{
	"google.com", "googlevideo.com", "youtube.com", "youtu.be", "youtube-nocookie.com", "ytimg.com", "ggpht.com",
	"gstatic.com", "googleapis.com", "googleusercontent.com", "googlesyndication.com", "googleadservices.com",
	"googletagmanager.com", "google-analytics.com", "doubleclick.net", "gvt1.com", "gvt2.com", "gvt3.com", "withgoogle.com",
	"gmail.com", "googlemail.com", "blogger.com", "blogspot.com", "appspot.com", "android.com", "googledrive.com",
	"goo.gl", "g.co", "recaptcha.net", "1e100.net",
}

// googleForeignExitSuffixes (0.11.3): Google services that refuse Iranian addresses because of US sanctions (Play Store,
// Firebase, Gemini, developer downloads, Cloud…). The Google route is serverless, so Google sees the user's Iranian IP
// and these answer with an error (Play: "Error retrieving information from server", the app then drops). They go out on
// WARP (a foreign exit) only, even when the sing-box Google rule sent them to the Google listener, and they are never
// raced against Direct (Direct is the same Iranian IP).
// 0.11.6 exit-prefs (user, 2026-12-19): WARP ONLY — no fallback. Before, when WARP failed every try they went out on the Google
// route (the user's Iranian address), which Google refuses anyway and which leaks the Iranian IP to these services. Now the
// connection fails instead. The same list is in the app's sing-box config (SingBoxConfig.ForeignExitDomains → «proxy», ahead of
// the Iranian-sites-direct rules; CI compares it with -print-foreign-exit-domains).
var googleForeignExitSuffixes = []string{
	"play.google.com", "play.googleapis.com", "play-fe.googleapis.com", "playatoms-pa.googleapis.com",
	"android.clients.google.com", "android.apis.google.com", "payments.google.com", "pay.google.com",
	"firebase.google.com", "firebaseinstallations.googleapis.com", "firebaseremoteconfig.googleapis.com",
	"firebasestorage.googleapis.com", "firestore.googleapis.com", "firebaseio.com", "firebaseapp.com", "crashlytics.com",
	"gemini.google.com", "bard.google.com", "aistudio.google.com", "generativelanguage.googleapis.com",
	"notebooklm.google.com", "labs.google", "ai.google.dev",
	"developer.android.com", "developers.google.com", "source.android.com", "android.googlesource.com",
	"dl.google.com", "dl-ssl.google.com", "maven.google.com", "cloud.google.com", "console.cloud.google.com",
	"colab.research.google.com",
	// 0.11.6 exit-prefs: more sanctioned endpoints (Firebase auth/logging/app check, Gemini web API, Android/Chrome SDK downloads)
	"firebaselogging-pa.googleapis.com", "firebaseappcheck.googleapis.com", "firebasedynamiclinks.googleapis.com",
	"identitytoolkit.googleapis.com", "securetoken.googleapis.com", "alkalimakersuite-pa.clients6.google.com",
	"makersuite.google.com", "dl.l.google.com", "edgedl.me.gvt1.com",
}

// needsForeignExit: must this host leave from a non-Iranian address (WARP)?
func needsForeignExit(host string) bool {
	host = normHost(host)
	if _, err := netip.ParseAddr(host); err == nil {
		return false
	}
	return hasSuffix(host, googleForeignExitSuffixes)
}

// googleRealIPSuffixes: Google hosts that are served by a specific cache node, not by any front end; they keep the real
// (DoH-resolved) address and only get the TLS desync (a clean front-end IP would not serve rrN---sn-….googlevideo.com).
var googleRealIPSuffixes = []string{"googlevideo.com", "gvt1.com", "1e100.net"}

func hasSuffix(host string, list []string) bool {
	for _, s := range list {
		if host == s || strings.HasSuffix(host, "."+s) {
			return true
		}
	}
	return false
}

func normHost(h string) string { return strings.TrimSuffix(strings.ToLower(strings.TrimSpace(h)), ".") }

// isGoogleHost: does this host go through the Google route only?
func isGoogleHost(host string) bool {
	host = normHost(host)
	if host == "" {
		return false
	}
	if _, err := netip.ParseAddr(host); err == nil {
		return false
	}
	if hasSuffix(host, googleSuffixes) {
		return true
	}
	// google.de, google.co.uk…: a registrable "google." under an ICANN suffix (not google.github.io-style private suffixes)
	if d, err := publicsuffix.EffectiveTLDPlusOne(host); err == nil && strings.HasPrefix(d, "google.") {
		if _, icann := publicsuffix.PublicSuffix(host); icann {
			return true
		}
	}
	return false
}

// googleNeedsRealIP: Google host served by its own cache node (see googleRealIPSuffixes).
func googleNeedsRealIP(host string) bool { return hasSuffix(normHost(host), googleRealIPSuffixes) }

// serviceKey is the memory key of a host: its registrable domain (eTLD+1), so www.bbc.com and static.bbc.com share
// the winner. An IP literal (no name known) is its own key.
func serviceKey(host string) string {
	host = normHost(host)
	if _, err := netip.ParseAddr(host); err == nil || host == "" {
		return host
	}
	if d, err := publicsuffix.EffectiveTLDPlusOne(host); err == nil {
		return d
	}
	return host
}

// sessionMemory: winning route per service for one connection session.
type sessionMemory struct {
	mu sync.Mutex
	m  map[string]routeKind
}

func newSessionMemory() *sessionMemory { return &sessionMemory{m: map[string]routeKind{}} }

func (s *sessionMemory) Get(k string) (routeKind, bool) {
	s.mu.Lock()
	defer s.mu.Unlock()
	r, ok := s.m[k]
	return r, ok
}
func (s *sessionMemory) Put(k string, r routeKind) { s.mu.Lock(); s.m[k] = r; s.mu.Unlock() }

// Forget drops k only if it still holds r (a concurrent connection may already have stored a newer winner).
func (s *sessionMemory) Forget(k string, r routeKind) {
	s.mu.Lock()
	if cur, ok := s.m[k]; ok && cur == r {
		delete(s.m, k)
	}
	s.mu.Unlock()
}
func (s *sessionMemory) Reset()   { s.mu.Lock(); s.m = map[string]routeKind{}; s.mu.Unlock() }
func (s *sessionMemory) Len() int { s.mu.Lock(); defer s.mu.Unlock(); return len(s.m) }

// rdnsMap remembers which name the engine's own DNS answered for an IP, for connections whose first bytes carry no name.
type rdnsMap struct {
	mu sync.Mutex
	m  map[netip.Addr]rdnsEntry
}
type rdnsEntry struct {
	name string
	exp  time.Time
}

func newRdns() *rdnsMap { return &rdnsMap{m: map[netip.Addr]rdnsEntry{}} }
func (r *rdnsMap) Put(ip netip.Addr, name string) {
	r.mu.Lock()
	defer r.mu.Unlock()
	if len(r.m) > 20000 {
		now := time.Now()
		for k, v := range r.m {
			if now.After(v.exp) {
				delete(r.m, k)
			}
		}
		if len(r.m) > 20000 {
			r.m = map[netip.Addr]rdnsEntry{}
		}
	}
	r.m[ip.Unmap()] = rdnsEntry{normHost(name), time.Now().Add(30 * time.Minute)}
}
func (r *rdnsMap) Get(ip netip.Addr) string {
	r.mu.Lock()
	defer r.mu.Unlock()
	e, ok := r.m[ip.Unmap()]
	if !ok || time.Now().After(e.exp) {
		return ""
	}
	return e.name
}

// routeDialer opens a raw connection to ip:port over one route. host is the name (may be empty); try counts attempts
// on the same route (the Google route moves to the next clean edge IP).
type routeDialer func(ctx context.Context, host string, ip netip.Addr, port string, try int) (net.Conn, error)

// hybrid is one engine session.
type hybrid struct {
	routes      map[routeKind]routeDialer
	mem         *sessionMemory
	rdns        *rdnsMap
	resolve     func(ctx context.Context, host string) ([]netip.Addr, error)
	peekWait    time.Duration // how long to wait for the client's first bytes (server-first protocols send none)
	dialTimeout time.Duration
	respTimeout time.Duration // first answer from the server
	// rememberedGrace: how long the remembered route of a service may take to answer before the other route joins
	rememberedGrace time.Duration
	googleTries     int
	probeRounds     int           // measurement rounds per route for a new service
	probeGap        time.Duration // pause between rounds
	log             func(string, ...any)

	conns, races, remembered, reraced atomic.Int64
	warpFirstN                        atomic.Int64 // first connections to a service served on WARP while its race runs
	probing                           sync.Map     // service → struct{}: an isolated race is running for it
	probeN                            atomic.Int64 // 0.11.2: measurements running now
	probeMax                          int64        // 0.11.2: at most this many measurements at once (TUN-up burst)
	pctx                              context.Context
	pcancel                           context.CancelFunc
	viaGoogleListener                 atomic.Int64 // connections that arrived on the Google listener (sing-box route rule)
	foreignExit                       atomic.Int64 // 0.11.3: sanctioned Google connections sent to WARP (fx=)
	cfKept                            atomic.Int64 // 0.12.0-cf-leak: Cloudflare-hosted IP checks / sanctioned services kept on the method (cfkeep=)
	foreignExitFail                   atomic.Int64 // 0.11.6 exit-prefs: sanctioned connections closed because WARP failed (fxfail=)
	wins                              [nRoutes]atomic.Int64
	up                                [nRoutes]atomic.Int32 // warm status per route: 1 ok, 0 unknown/down
	gpool                             func() int            // clean Google IPs ready
	cfpool                            func() int            // 0.12.0-test: clean Cloudflare IPs ready (nil = the route is ready whenever configured)
	cfConns, cfToWarp                 atomic.Int64          // Cloudflare-hosted connections; of them served on the fallback (WARP / tunnel / Direct: the edge failed / fallback remembered)
	cfToDirect                        atomic.Int64          // 0.12.0-cf: Cloudflare-hosted connections served on Direct as the last resort (edge and WARP both failed)
	// front (0.12.0-cf): this engine only serves the Cloudflare route in front of something else — a combined manual method (-mode cf:
	// the fallback is that method's SOCKS, routeTunnel) or Direct mode (the fallback is Direct itself). No Direct ‖ WARP race, no Google route.
	front  bool
	closed atomic.Bool
}

func newHybrid(routes map[routeKind]routeDialer, resolve func(ctx context.Context, host string) ([]netip.Addr, error)) *hybrid {
	h := &hybrid{
		routes: routes, mem: newSessionMemory(), rdns: newRdns(), resolve: resolve,
		peekWait: 300 * time.Millisecond, dialTimeout: 10 * time.Second, respTimeout: 10 * time.Second, rememberedGrace: 3 * time.Second, googleTries: 3,
		probeRounds: 3, probeGap: 250 * time.Millisecond,
		log: logf,
	}
	h.pctx, h.pcancel = context.WithCancel(context.Background())
	h.probeMax = 4
	return h
}

// close ends the session: the per-service memory is cleared (disconnect = forget every winner).
func (h *hybrid) close() {
	if h.closed.Swap(true) {
		return
	}
	h.pcancel() // isolated races still running are dropped with the session
	n := h.mem.Len()
	h.mem.Reset()
	h.log("hybrid: session ended, per-service memory cleared (%d service(s))", n)
}

func (h *hybrid) statsLine() string {
	g := 0
	if h.gpool != nil {
		g = h.gpool()
	}
	cf := 0
	if h.cfpool != nil {
		cf = h.cfpool()
	}
	return fmt.Sprintf("direct=%d warp=%d google=%d cf=%d mem=%d races=%d warpfirst=%d remembered=%d reraced=%d gl=%d fx=%d fxfail=%d cfc=%d cfwarp=%d cfdirect=%d cfkeep=%d wins=direct:%d,warp:%d,google:%d,cloudflare:%d,tunnel:%d",
		h.up[routeDirect].Load(), h.up[routeWarp].Load(), g, cf, h.mem.Len(), h.races.Load(), h.warpFirstN.Load(), h.remembered.Load(), h.reraced.Load(), h.viaGoogleListener.Load(), h.foreignExit.Load(), h.foreignExitFail.Load(),
		h.cfConns.Load(), h.cfToWarp.Load(), h.cfToDirect.Load(), h.cfKept.Load(), h.wins[routeDirect].Load(), h.wins[routeWarp].Load(), h.wins[routeGoogle].Load(), h.wins[routeCloudflare].Load(), h.wins[routeTunnel].Load())
}

// ── first bytes of the client ──

// peekFirst reads the client's first bytes (a whole TLS ClientHello record when it is one). Empty: nothing within wait.
func peekFirst(c net.Conn, wait time.Duration) []byte {
	buf := make([]byte, 0, 4096)
	tmp := make([]byte, 16384)
	c.SetReadDeadline(time.Now().Add(wait))
	n, _ := c.Read(tmp)
	buf = append(buf, tmp[:n]...)
	if n > 0 && buf[0] == 0x16 {
		end := time.Now().Add(time.Second)
		for len(buf) >= 1 && len(buf) < 16384 {
			if len(buf) >= 5 && len(buf) >= 5+int(binary.BigEndian.Uint16(buf[3:5])) {
				break
			}
			c.SetReadDeadline(end)
			m, err := c.Read(tmp)
			buf = append(buf, tmp[:m]...)
			if err != nil {
				break
			}
		}
	}
	c.SetReadDeadline(time.Time{})
	return buf
}

// tlsSNI returns the server name of a TLS ClientHello ("" when it is not one or has none).
func tlsSNI(b []byte) string {
	if len(b) < 5 || b[0] != 0x16 {
		return ""
	}
	rl := int(binary.BigEndian.Uint16(b[3:5]))
	b = b[5:]
	if len(b) > rl {
		b = b[:rl]
	}
	if len(b) < 4 || b[0] != 1 {
		return ""
	}
	hl := int(b[1])<<16 | int(b[2])<<8 | int(b[3])
	b = b[4:]
	if len(b) > hl {
		b = b[:hl]
	}
	skip := func(n int) bool {
		if len(b) < n {
			return false
		}
		b = b[n:]
		return true
	}
	vec := func(lenBytes int) bool {
		if len(b) < lenBytes {
			return false
		}
		n := 0
		for i := 0; i < lenBytes; i++ {
			n = n<<8 | int(b[i])
		}
		return skip(lenBytes + n)
	}
	if !skip(2+32) || !vec(1) || !vec(2) || !vec(1) { // version, random, session id, cipher suites, compression
		return ""
	}
	if len(b) < 2 {
		return ""
	}
	el := int(binary.BigEndian.Uint16(b))
	b = b[2:]
	if len(b) > el {
		b = b[:el]
	}
	for len(b) >= 4 {
		typ := binary.BigEndian.Uint16(b)
		l := int(binary.BigEndian.Uint16(b[2:]))
		b = b[4:]
		if len(b) < l {
			return ""
		}
		ext := b[:l]
		b = b[l:]
		if typ != 0 || len(ext) < 2 {
			continue
		}
		list := ext[2:]
		for len(list) >= 3 {
			nt := list[0]
			nl := int(binary.BigEndian.Uint16(list[1:]))
			list = list[3:]
			if len(list) < nl {
				return ""
			}
			if nt == 0 {
				return normHost(string(list[:nl]))
			}
			list = list[nl:]
		}
	}
	return ""
}

var httpMethods = []string{"GET ", "HEAD ", "POST ", "PUT ", "DELETE ", "OPTIONS ", "PATCH ", "CONNECT ", "TRACE "}

func httpMethod(b []byte) string {
	for _, m := range httpMethods {
		if bytes.HasPrefix(b, []byte(m)) {
			return strings.TrimSpace(m)
		}
	}
	return ""
}

// httpHost returns the Host header of a plain HTTP request ("" otherwise).
func httpHost(b []byte) string {
	if httpMethod(b) == "" {
		return ""
	}
	for _, line := range strings.Split(string(b), "\r\n")[1:] {
		if line == "" {
			break
		}
		if k, v, ok := strings.Cut(line, ":"); ok && strings.EqualFold(strings.TrimSpace(k), "host") {
			v = strings.TrimSpace(v)
			if h, _, err := net.SplitHostPort(v); err == nil {
				v = h
			}
			return normHost(strings.Trim(v, "[]"))
		}
	}
	return ""
}

func sniffHost(b []byte) string {
	if h := tlsSNI(b); h != "" {
		return h
	}
	return httpHost(b)
}

// replayable: the first bytes may be sent on two routes at once (a TLS ClientHello, or an HTTP request without side
// effects). Anything else races on the connection only and is sent once, on the winner.
func replayable(b []byte) bool {
	if len(b) > 0 && b[0] == 0x16 {
		return true
	}
	switch httpMethod(b) {
	case "GET", "HEAD", "OPTIONS":
		return true
	}
	return false
}

// blockPage: Iran's filter answers blocked plain-HTTP sites with an iframe to 10.10.34.34/35/36 (peyvandha.ir).
func blockPage(resp []byte) bool {
	return bytes.Contains(resp, []byte("10.10.34.3")) || bytes.Contains(resp, []byte("peyvandha"))
}

// validAnswer: did the server really answer this request (and not the filter)?
func validAnswer(req, resp []byte) error {
	if len(resp) == 0 {
		return errors.New("no answer")
	}
	if len(req) > 0 && req[0] == 0x16 {
		switch resp[0] {
		case 0x16:
			return nil
		case 0x15:
			return errors.New("TLS alert")
		}
		return fmt.Errorf("not a TLS answer (0x%02x)", resp[0])
	}
	if httpMethod(req) != "" {
		if !bytes.HasPrefix(resp, []byte("HTTP/")) {
			return errors.New("not an HTTP answer")
		}
		if blockPage(resp) {
			return errors.New("filter block page")
		}
	}
	return nil
}

// attempt is one route's try for one client connection.
type attempt struct {
	kind  routeKind
	conn  net.Conn
	first []byte // server bytes already read (sent to the client before relaying)
	err   error
	took  time.Duration
}

// try opens the route, sends the client's first bytes (when sendFirst) and waits for a real answer.
func (h *hybrid) try(ctx context.Context, kind routeKind, host string, ip netip.Addr, port string, first []byte, sendFirst bool, n int) attempt {
	start := time.Now()
	a := attempt{kind: kind}
	d := h.routes[kind]
	if d == nil {
		a.err = errors.New("route not configured")
		return a
	}
	dctx, cancel := context.WithTimeout(ctx, h.dialTimeout)
	conn, err := d(dctx, host, ip, port, n)
	cancel()
	if err != nil {
		if ctx.Err() != nil {
			err = ctx.Err()
		}
		a.err, a.took = err, time.Since(start)
		return a
	}
	if sendFirst && len(first) > 0 {
		stop := context.AfterFunc(ctx, func() { conn.Close() })
		conn.SetDeadline(time.Now().Add(h.respTimeout))
		_, err = conn.Write(first)
		var resp []byte
		if err == nil {
			buf := make([]byte, 32*1024)
			var k int
			k, err = conn.Read(buf)
			resp = buf[:k]
			if k > 0 {
				err = nil
			}
		}
		if !stop() && err == nil {
			err = ctx.Err() // the race was decided meanwhile and this connection is already closed
			if err == nil {
				err = net.ErrClosed
			}
		}
		conn.SetDeadline(time.Time{})
		if err == nil {
			err = validAnswer(first, resp)
		}
		if ctx.Err() != nil {
			err = ctx.Err() // lost the race: closed by the winner, not a failure of this route
		}
		if err != nil {
			if f, ok := conn.(interface{ Failed() }); ok && ctx.Err() == nil {
				f.Failed()
			}
			conn.Close()
			a.err, a.took = err, time.Since(start)
			return a
		}
		a.first = resp
	}
	a.conn, a.took = conn, time.Since(start)
	return a
}

// start is one route of a race and when it joins: at once (delay 0), or after delay unless another route failed first.
type start struct {
	kind  routeKind
	delay time.Duration
}

// race starts the user's connection on the routes (all at once, or the later ones after their delay / as soon as an
// earlier one fails); the first real answer wins and the others are closed. It returns as soon as there is a winner or
// every route failed: losers still dialing are closed in the background, never waited for.
func (h *hybrid) race(ctx context.Context, starts []start, host string, ip netip.Addr, port string, first []byte, sendFirst bool) (attempt, []attempt) {
	rctx, cancel := context.WithCancel(ctx)
	ch := make(chan attempt, len(starts))
	kick := make(chan struct{}) // closed when a route failed: delayed routes start at once
	var kickOnce sync.Once
	for _, st := range starts {
		go func(st start) {
			if st.delay > 0 {
				t := time.NewTimer(st.delay)
				select {
				case <-t.C:
				case <-kick:
				case <-rctx.Done():
					t.Stop()
					ch <- attempt{kind: st.kind, err: context.Canceled}
					return
				}
				t.Stop()
			}
			a := h.try(rctx, st.kind, host, ip, port, first, sendFirst, 0)
			if a.err != nil {
				kickOnce.Do(func() { close(kick) })
			}
			ch <- a
		}(st)
	}
	var lost []attempt
	for n := 0; n < len(starts); n++ {
		a := <-ch
		if a.err == nil {
			cancel() // the other routes' connections are closed (their tries return on rctx)
			go func(left int) {
				for ; left > 0; left-- {
					if b := <-ch; b.conn != nil {
						b.conn.Close() // answered too late
					}
				}
			}(len(starts) - n - 1)
			return a, lost
		}
		lost = append(lost, a)
	}
	cancel()
	win := attempt{err: errors.New("no route")}
	if len(lost) > 0 {
		win.err = lost[len(lost)-1].err
		for _, l := range lost {
			if l.err != nil && !errors.Is(l.err, context.Canceled) {
				win.err = l.err
			}
		}
	}
	return win, lost
}

func describe(as []attempt) string {
	var p []string
	for _, a := range as {
		e := "closed"
		if a.err != nil && !errors.Is(a.err, context.Canceled) {
			e = a.err.Error()
			if len(e) > 60 {
				e = e[:60]
			}
		}
		p = append(p, fmt.Sprintf("%s ✗ %s %dms", a.kind, e, a.took.Milliseconds()))
	}
	return strings.Join(p, "; ")
}

func other(k routeKind) routeKind {
	if k == routeDirect {
		return routeWarp
	}
	return routeDirect
}

// only serves a connection on one route, retried up to googleTries times; it counts the win.
func (h *hybrid) only(ctx context.Context, kind routeKind, host string, ip netip.Addr, port string, first []byte, send bool) attempt {
	var a attempt
	for n := 0; n < h.googleTries; n++ {
		a = h.try(ctx, kind, host, ip, port, first, send, n)
		if a.err == nil && !send && len(first) > 0 {
			if _, err := a.conn.Write(first); err != nil {
				a.conn.Close()
				a.conn, a.err = nil, err
			}
		}
		if a.err == nil {
			h.wins[kind].Add(1)
			return a
		}
		if ctx.Err() != nil {
			break
		}
	}
	return a
}

// open picks the route for one client connection and returns the upstream with the server's first bytes.
func (h *hybrid) open(ctx context.Context, host string, ip netip.Addr, port string, first []byte, forceGoogle bool) (attempt, error) {
	send := replayable(first)
	if h.front {
		return h.openFront(ctx, host, ip, port, first, send)
	}
	if needsForeignExit(host) {
		// 0.11.3: sanctioned Google services: WARP only (a foreign exit), never Direct, nothing remembered
		h.foreignExit.Add(1)
		// 0.11.6 exit-prefs: no fallback to the Google route or Direct (both are the user's Iranian address)
		a := h.only(ctx, routeWarp, host, ip, port, first, send)
		if a.err == nil {
			return a, nil
		}
		h.foreignExitFail.Add(1)
		h.log("hybrid: %s: WARP failed (%v); sanctioned Google service is never sent on an Iranian address → closed", host, a.err)
		return a, fmt.Errorf("warp (foreign exit only): %v", a.err)
	}
	if forceGoogle || isGoogleHost(host) {
		a := h.only(ctx, routeGoogle, host, ip, port, first, send)
		if a.err == nil {
			return a, nil
		}
		return a, fmt.Errorf("google route: %v", a.err)
	}
	if h.cloudflareReady() && isCloudflareIP(ip) && cloudflareWebPort(port) {
		return h.cloudflare(ctx, host, ip, port, first, send)
	}
	key := serviceKey(host)
	if key == "" {
		key = ip.String()
	}
	mk, remembered := h.mem.Get(key)
	if !remembered {
		return h.warpFirst(ctx, key, host, ip, port, first, send)
	}
	// the remembered route alone; only if it fails (or gives no answer within the grace) is the service raced again
	starts := []start{{mk, 0}, {other(mk), h.rememberedGrace}}
	win, lost := h.race(ctx, starts, host, ip, port, first, send)
	if remembered && win.err == nil && win.kind == mk {
		h.remembered.Add(1)
		h.wins[mk].Add(1)
		return h.finish(win, first, send)
	}
	h.races.Add(1)
	if remembered {
		h.reraced.Add(1)
		h.mem.Forget(key, mk)
		h.log("hybrid: %s: remembered %s failed (%s) → raced again", key, mk, describe(lost))
	}
	if win.err != nil {
		h.log("hybrid: %s: no route answered (%s)", key, describe(lost))
		return win, win.err
	}
	if send {
		// only a winner decided by a real answer is remembered (a bare TCP connect proves nothing behind a filter)
		h.mem.Put(key, win.kind)
	}
	h.wins[win.kind].Add(1)
	why := ""
	if len(lost) > 0 {
		why = " (" + describe(lost) + ")"
	}
	h.log("hybrid: %s → %s in %dms%s", key, win.kind, win.took.Milliseconds(), why)
	return h.finish(win, first, send)
}

// cloudflareReady: the Cloudflare route is configured and has clean edge IPs (until the background scan or the network's
// cache gives one, Cloudflare-hosted sites keep the normal Direct ‖ WARP path).
func (h *hybrid) cloudflareReady() bool {
	return h.routes[routeCloudflare] != nil && (h.cfpool == nil || h.cfpool() > 0)
}

// cfFallback is the route a Cloudflare-hosted site falls back to when the clean edge fails: WARP in hybrid mode, the chosen
// method's tunnel in front of a combined manual method (-mode cf), Direct (ByeDPI on the site's own address) in Direct mode.
func (h *hybrid) cfFallback() routeKind {
	for _, k := range []routeKind{routeWarp, routeTunnel, routeDirect} {
		if h.routes[k] != nil {
			return k
		}
	}
	return routeWarp
}

// cloudflare serves a site hosted on Cloudflare (0.12.0-test): a clean Cloudflare edge IP through ByeDPI with the client's
// own first bytes (original SNI / Host); the fallback (cfFallback) joins when the edge fails or gives no real answer within the
// grace. A service whose edge connection lost to the fallback is remembered on it for this session (fallback first, the edge
// joins only if it fails). 0.12.0-cf: in hybrid mode Direct (ByeDPI on the site's own address — what the site had before this
// route) is the last resort when the edge and WARP both failed, so the route never breaks a site that worked before; a block page
// or a reset is still no answer (validAnswer). It never joins while WARP answers.
func (h *hybrid) cloudflare(ctx context.Context, host string, ip netip.Addr, port string, first []byte, send bool) (attempt, error) {
	h.cfConns.Add(1)
	key := serviceKey(host)
	if key == "" {
		key = ip.String()
	}
	alt := h.cfFallback()
	starts := []start{{routeCloudflare, 0}, {alt, h.rememberedGrace}}
	if mk, ok := h.mem.Get(key); ok && mk == alt {
		starts = []start{{alt, 0}, {routeCloudflare, h.rememberedGrace}}
	}
	win, lost := h.race(ctx, starts, host, ip, port, first, send)
	if win.err != nil && alt == routeWarp && h.routes[routeDirect] != nil && ctx.Err() == nil {
		d := h.try(ctx, routeDirect, host, ip, port, first, send, 0)
		if d.err == nil {
			h.cfToDirect.Add(1)
			h.wins[routeDirect].Add(1)
			h.log("hybrid: %s (Cloudflare): edge and WARP failed (%s) → direct (last resort)", key, describe(lost))
			return h.finish(d, first, send)
		}
		lost = append(lost, d)
	}
	if win.err != nil {
		h.log("hybrid: %s: Cloudflare edge and %s failed (%s)", key, alt, describe(lost))
		return win, win.err
	}
	if send {
		if win.kind == alt {
			h.mem.Put(key, alt)
		} else {
			h.mem.Forget(key, alt)
		}
	}
	if win.kind == alt {
		h.cfToWarp.Add(1)
		if len(lost) > 0 {
			h.log("hybrid: %s (Cloudflare) → %s (%s)", key, alt, describe(lost))
		}
	}
	h.wins[win.kind].Add(1)
	return h.finish(win, first, send)
}

// openFront (0.12.0-cf) serves one connection in front mode: a site on Cloudflare's ranges (web ports, a clean edge IP ready)
// takes the Cloudflare route with the fallback; everything else — and sanctioned Google services and Google hosts, which keep
// their own exits — goes to the fallback alone (the chosen method's tunnel, or Direct). Nothing is raced.
func (h *hybrid) openFront(ctx context.Context, host string, ip netip.Addr, port string, first []byte, send bool) (attempt, error) {
	if !needsForeignExit(host) && !isGoogleHost(host) && h.cloudflareReady() && isCloudflareIP(ip) && cloudflareWebPort(port) {
		if cfTunnelOnly(host, first) {
			// 0.12.0-cf-leak: IP checks and sanctioned services never on the edge (it is the user's own Iranian address)
			h.cfKept.Add(1)
		} else {
			return h.cloudflare(ctx, host, ip, port, first, send)
		}
	}
	// a plain pass-through: the client's bytes go as they are and whatever the fallback answers reaches the client
	alt := h.cfFallback()
	a := h.try(ctx, alt, host, ip, port, first, false, 0)
	if a.err != nil {
		h.log("hybrid: %s: %s failed (%v)", host, alt, a.err)
		return a, a.err
	}
	h.wins[alt].Add(1)
	return h.finish(a, first, false)
}

// wantsCloudflare (0.12.0-cf, Direct mode): does this CONNECT go to the Cloudflare route? A Cloudflare address on a web port, or a
// name whose DNS answer lies in Cloudflare's ranges; only while a clean edge IP is ready. Google hosts and sanctioned services: no.
func (h *hybrid) wantsCloudflare(ctx context.Context, addr string) bool {
	host, port, err := net.SplitHostPort(addr)
	if err != nil || !cloudflareWebPort(port) || !h.cloudflareReady() {
		return false
	}
	host = normHost(strings.Trim(host, "[]"))
	if ip, err := netip.ParseAddr(host); err == nil {
		return isCloudflareIP(ip)
	}
	if needsForeignExit(host) || isGoogleHost(host) || h.resolve == nil {
		return false
	}
	rctx, cancel := context.WithTimeout(ctx, 8*time.Second)
	ips, err := h.resolve(rctx, host)
	cancel()
	return err == nil && len(ips) > 0 && isCloudflareIP(ips[0])
}

// warpFirst serves a service that has no winner yet: the user's connection goes out on WARP at once, so nobody waits for
// a race (Direct joins only if WARP fails or gives no answer within the grace). At the same time an isolated race of
// Direct and WARP runs on its own connections (probeService); its winner is remembered and every later connection to
// the service uses it.
func (h *hybrid) warpFirst(ctx context.Context, key, host string, ip netip.Addr, port string, first []byte, send bool) (attempt, error) {
	if send {
		h.probeService(key, host, ip, port, first)
	}
	win, lost := h.race(ctx, []start{{routeWarp, 0}, {routeDirect, h.rememberedGrace}}, host, ip, port, first, send)
	if win.err != nil {
		h.log("hybrid: %s: no route answered (%s)", key, describe(lost))
		return win, win.err
	}
	if win.kind == routeWarp {
		h.warpFirstN.Add(1)
	}
	h.wins[win.kind].Add(1)
	h.log("hybrid: %s → %s at once in %dms (race running)", key, win.kind, win.took.Milliseconds())
	return h.finish(win, first, send)
}

// probeService decides a service's route by measurement, not by who connects first. Direct and WARP are measured at
// the same time, each on its own connections that carry a copy of the user's replayable first bytes (a TLS ClientHello
// or a GET) and are closed after the answer; the user's own connection is never touched. Each route gets probeRounds
// rounds, probeGap apart:
//   - stability: how many rounds got a real answer (a reset, a timeout or a block page ends that route's rounds), and
//     the jitter (slowest minus fastest answer);
//   - speed: the median time to a real answer.
//
// The route with more good rounds wins; on a tie the lower median + jitter/2 wins. One measurement per service at a
// time; a result found after the session ended is dropped.
func (h *hybrid) probeService(key, host string, ip netip.Addr, port string, first []byte) {
	if _, busy := h.probing.LoadOrStore(key, struct{}{}); busy {
		return
	}
	// 0.11.2: when the TUN comes up every app reconnects at once; each new service used to start its own 2×3 probe
	// connections, hundreds at a time through aether/ciadpi. Beyond the cap the service is simply measured on a later
	// connection (it is served on WARP meanwhile).
	if h.probeN.Add(1) > h.probeMax {
		h.probeN.Add(-1)
		h.probing.Delete(key)
		return
	}
	fb := append([]byte(nil), first...)
	go func() {
		defer h.probeN.Add(-1)
		defer h.probing.Delete(key)
		res := make(chan probeResult, 2)
		for _, k := range []routeKind{routeDirect, routeWarp} {
			go func(k routeKind) { res <- h.measure(h.pctx, k, host, ip, port, fb) }(k)
		}
		d, w := <-res, <-res
		if d.kind != routeDirect {
			d, w = w, d
		}
		if h.closed.Load() {
			return
		}
		h.races.Add(1)
		if d.ok == 0 && w.ok == 0 {
			h.log("hybrid: %s: measured: no route answered (%s; %s)", key, d, w)
			return
		}
		best := d
		if better(w, d) {
			best = w
		}
		h.mem.Put(key, best.kind)
		h.log("hybrid: %s: measured %s; %s → %s remembered", key, d, w, best.kind)
	}()
}

// probeResult is one route's measurement for one service.
type probeResult struct {
	kind        routeKind
	ok, rounds  int
	med, jitter time.Duration
}

func (p probeResult) String() string {
	return fmt.Sprintf("%s %d/%d med=%dms jitter=%dms", p.kind, p.ok, p.rounds, p.med.Milliseconds(), p.jitter.Milliseconds())
}

// better: more good rounds first (stability), then the lower median + jitter/2 (speed, penalised by jitter).
func better(a, b probeResult) bool {
	if a.ok != b.ok {
		return a.ok > b.ok
	}
	return a.med+a.jitter/2 < b.med+b.jitter/2
}

func (h *hybrid) measure(ctx context.Context, kind routeKind, host string, ip netip.Addr, port string, first []byte) probeResult {
	p := probeResult{kind: kind, rounds: h.probeRounds}
	var times []time.Duration
	for i := 0; i < h.probeRounds; i++ {
		if i > 0 {
			select {
			case <-time.After(h.probeGap):
			case <-ctx.Done():
				return p
			}
		}
		a := h.try(ctx, kind, host, ip, port, first, true, 0)
		if a.conn != nil {
			a.conn.Close()
		}
		if a.err != nil {
			break // an unstable route: its remaining rounds count as failed
		}
		times = append(times, a.took)
	}
	p.ok = len(times)
	if p.ok > 0 {
		sort.Slice(times, func(i, j int) bool { return times[i] < times[j] })
		p.med, p.jitter = times[len(times)/2], times[len(times)-1]-times[0]
	}
	return p
}

// finish sends non-replayable first bytes once, on the chosen connection.
func (h *hybrid) finish(a attempt, first []byte, send bool) (attempt, error) {
	if !send && len(first) > 0 {
		if _, err := a.conn.Write(first); err != nil {
			a.conn.Close()
			return a, err
		}
	}
	return a, nil
}

// serve handles one SOCKS CONNECT (already parsed). The success reply is sent at once so the client sends its first
// bytes, which are then raced; if nothing answers, the client connection is closed.
func (h *hybrid) serve(ctx context.Context, c net.Conn, addr string, forceGoogle bool, conns, open *atomic.Int64) {
	host, port, err := net.SplitHostPort(addr)
	if err != nil {
		reply(c, 1, nil)
		return
	}
	host = normHost(strings.Trim(host, "[]"))
	var ip netip.Addr
	name := ""
	if a, err := netip.ParseAddr(host); err == nil {
		ip = a.Unmap()
	} else {
		name = host
	}
	if forceGoogle {
		h.viaGoogleListener.Add(1)
	}
	reply(c, 0, nil)
	c.SetDeadline(time.Time{})
	first := peekFirst(c, h.peekWait)
	if s := sniffHost(first); s != "" {
		name = s
	}
	if name == "" && ip.IsValid() {
		name = h.rdns.Get(ip)
	}
	if !ip.IsValid() {
		rctx, cancel := context.WithTimeout(ctx, 8*time.Second)
		ips, err := h.resolve(rctx, host)
		cancel()
		if err != nil || len(ips) == 0 {
			h.log("hybrid: resolve %s: %v", host, err)
			return
		}
		ip = ips[0]
	}
	if name == "" {
		name = ip.String()
	}
	a, err := h.open(ctx, name, ip, port, first, forceGoogle)
	if err != nil {
		return
	}
	defer a.conn.Close()
	conns.Add(1)
	h.conns.Add(1)
	if open != nil {
		open.Add(1)
		defer open.Add(-1)
	}
	if len(a.first) > 0 {
		if _, err := c.Write(a.first); err != nil {
			return
		}
	}
	relayConn(c, a.conn)
}

func relayConn(c, up net.Conn) {
	relayPair(c, up, func() {
		if tc, ok := up.(interface{ CloseWrite() error }); ok {
			tc.CloseWrite()
		} else {
			up.Close()
		}
	})
}

// ── upstream dialers ──

// warpDialer: Cloudflare WARP through the aether SOCKS proxies the app starts (WireGuard and MASQUE, one may be still
// scanning). The first one that answers a warm check is preferred; a failed dial moves to the next.
type warpDialer struct {
	ups  []string
	mu   sync.Mutex
	pref []int // order, best first
	ok   []atomic.Bool
}

func newWarpDialer(ups []string) *warpDialer {
	w := &warpDialer{ups: ups, ok: make([]atomic.Bool, len(ups))}
	for i := range ups {
		w.pref = append(w.pref, i)
	}
	return w
}

func (w *warpDialer) order() []int {
	w.mu.Lock()
	defer w.mu.Unlock()
	o := append([]int(nil), w.pref...)
	sort.SliceStable(o, func(a, b int) bool { return w.ok[o[a]].Load() && !w.ok[o[b]].Load() })
	return o
}

func (w *warpDialer) mark(i int, ok bool) { w.ok[i].Store(ok) }
func (w *warpDialer) anyUp() bool {
	for i := range w.ok {
		if w.ok[i].Load() {
			return true
		}
	}
	return false
}

func (w *warpDialer) dialIP(ctx context.Context, ip netip.Addr, port string) (net.Conn, error) {
	var lastErr error = errors.New("no WARP upstream")
	for _, i := range w.order() {
		c, err := (&socksClient{addr: w.ups[i]}).DialStream(ctx, net.JoinHostPort(ip.String(), port))
		if err == nil {
			return c.(net.Conn), nil
		}
		lastErr = err
		if ctx.Err() != nil {
			break
		}
	}
	return nil, lastErr
}
