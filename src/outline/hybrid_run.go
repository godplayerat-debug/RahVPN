// RahVPN engine — hybrid mode start-up: every route is opened and warmed before the engine reports ready, and kept
// warm for the whole session (see hybrid.go for the per-connection race and memory, google.go for the Google route).
// Copyright (C) RahVPN contributors. GPL-3.0 (see repository LICENSE).

package main

import (
	"context"
	"errors"
	"fmt"
	"math/rand"
	"net"
	"net/netip"
	"os"
	"strings"
	"sync"
	"time"

	"golang.getoutline.org/sdk/dns"
	"golang.getoutline.org/sdk/transport"
	"golang.org/x/net/dns/dnsmessage"
)

type hybridOpts struct {
	listen, googleListen, ciadpi, strategy, cache string
	directUpstream                                string // Android 0.11.0: SOCKS5 proxy the Direct route leaves through (NAT64 or Psiphon engine); empty = the user's own connection
	warp                                          []string
	tests                                         []string
	timeout                                       time.Duration
	warmTimeout                                   time.Duration // 0.11.2: ready with whatever works after this (0 = 40 s)
	googleKeep, googleConc, googleSamples         int           // 0.11.5: clean Google edge scan size (0 = 8 / 16 / 48, as before); the app sets them from its scan-time level
	cfCache                                       string        // 0.12.0-test: clean Cloudflare IPs of this network (the app names the file per uplink); empty = <cache>.cloudflare
	noCloudflare                                  bool          // 0.12.0-test: no Cloudflare route (Cloudflare-hosted sites race Direct ‖ WARP like any site)
}

// 0.11.2: the WARP warm check — a verified TLS handshake with www.cloudflare.com through one aether upstream, dialed at
// Cloudflare's fixed anycast addresses first (no DNS needed), then at the DoH answer if those fail.
const warpCheckHost = "www.cloudflare.com"

var (
	warpCheckIPs     = []netip.Addr{netip.MustParseAddr("104.16.123.96"), netip.MustParseAddr("104.16.124.96")}
	warpCheckTimeout = 15 * time.Second
)

func warpCheckDialer(up string, hc *hostCache) transport.StreamDialer {
	return transport.FuncStreamDialer(func(ctx context.Context, raddr string) (transport.StreamConn, error) {
		host, port, err := net.SplitHostPort(raddr)
		if err != nil {
			return nil, err
		}
		ips := append([]netip.Addr(nil), warpCheckIPs...)
		var lastErr error = errors.New("no address")
		for k := 0; k < 2; k++ {
			for _, ip := range ips {
				c, err := (&socksClient{addr: up}).DialStream(ctx, net.JoinHostPort(ip.String(), port))
				if err == nil {
					return c, nil
				}
				lastErr = err
				if ctx.Err() != nil {
					return nil, lastErr
				}
			}
			if k == 0 && hc != nil {
				lctx, cancel := context.WithTimeout(ctx, 4*time.Second)
				more, err := hc.lookup4(lctx, host)
				cancel()
				if err != nil || len(more) == 0 {
					break
				}
				ips = more
			}
		}
		return nil, lastErr
	})
}

// waitHybridReady blocks until the hybrid engine may report ready (true) or must give up (false: ctx ended, ciadpi died or
// nothing worked by timeout). Ready: the Google scan finished and Direct or WARP works, and either both work or the second
// had grace to warm up; or, at the warm deadline, any route works (whatever is ready).
func waitHybridReady(ctx context.Context, dead <-chan struct{}, up func(routeKind) bool, upCh <-chan routeKind, googleDone <-chan struct{},
	timeout, warm, grace time.Duration) bool {
	if warm <= 0 {
		warm = 40 * time.Second
	}
	if warm > timeout {
		warm = timeout
	}
	deadline, warmT := time.After(timeout), time.After(warm)
	first, graceOver := false, false
	var graceT <-chan time.Time
	gDone := googleDone
	anyUp := func() bool { return first || up(routeDirect) || up(routeWarp) || up(routeGoogle) }
	for !(gDone == nil && first && (graceOver || (up(routeDirect) && up(routeWarp)))) {
		select {
		case <-ctx.Done():
			return false
		case <-dead:
			return false
		case <-gDone:
			gDone = nil
		case <-upCh:
			if !first {
				first = true
				graceT = time.After(grace)
			}
		case <-graceT:
			graceOver = true
		case <-warmT:
			if anyUp() {
				logf("hybrid: warm deadline %v — ready with the routes that work (direct=%v warp=%v google=%v); the rest keep warming", warm, up(routeDirect), up(routeWarp), up(routeGoogle))
				return true
			}
		case <-deadline:
			return anyUp()
		}
	}
	return true
}

// newDoHResolverMulti races the DoH servers over several dialers at once (Direct and WARP): whichever path answers.
func newDoHResolverMulti(ds ...transport.StreamDialer) *raceResolver {
	r := &raceResolver{}
	for _, s := range dohServers {
		for _, d := range ds {
			r.rs = append(r.rs, dns.NewHTTPSResolver(d, s.addr, s.url))
		}
	}
	for _, a := range tcpDNSServers { // 0.11.6: DoH blocked on the line → DNS over TCP 53 (see resolver.go)
		for _, d := range ds {
			r.rs = append(r.rs, dns.NewTCPResolver(d, a))
		}
	}
	return r
}

// nameDialer resolves a host name over DoH (hostCache) and dials its first addresses with ipDial.
func nameDialer(hc *hostCache, ipDial func(ctx context.Context, ip netip.Addr, port string) (net.Conn, error)) transport.StreamDialer {
	return transport.FuncStreamDialer(func(ctx context.Context, raddr string) (transport.StreamConn, error) {
		host, port, err := net.SplitHostPort(raddr)
		if err != nil {
			return nil, err
		}
		var ips []netip.Addr
		if ip, err := netip.ParseAddr(host); err == nil {
			ips = []netip.Addr{ip}
		} else if ips, err = hc.lookup4(ctx, host); err != nil {
			return nil, err
		}
		var lastErr error = errors.New("no address")
		for i, ip := range ips {
			if i >= 3 {
				break
			}
			c, err := ipDial(ctx, ip, port)
			if err == nil {
				if sc, ok := c.(transport.StreamConn); ok {
					return sc, nil
				}
				c.Close()
				return nil, errors.New("not a stream connection")
			}
			lastErr = err
			if ctx.Err() != nil {
				break
			}
		}
		return nil, lastErr
	})
}

// runHybrid runs the hybrid engine until ctx ends. Exit codes as main: 2 no route at all, 4 listen failed, 6 ciadpi.
// googleScanSize is the clean Google edge scan of this run: how many answering IPs to keep, how many probes at once and how
// many random samples of the Google ranges (0.11.5: set by the app from its scan-time level; zero values keep 8 / 16 / 48).
func googleScanSize(o hybridOpts) (keep, conc, samples int) {
	keep, conc, samples = 8, 16, 48
	if o.googleKeep > 0 {
		keep = o.googleKeep
	}
	if o.googleConc > 0 {
		conc = o.googleConc
	}
	if o.googleSamples > 0 {
		samples = o.googleSamples
	}
	return
}

func runHybrid(ctx context.Context, st *state, srv *socksServer, o hybridOpts) int {
	st.routing.Store("hybrid")
	var gsrv *socksServer
	if o.googleListen != "" {
		var err error
		if gsrv, err = newSocksServer(o.googleListen, st); err != nil {
			logf("listen %s: %v", o.googleListen, err)
			return exitListen
		}
		gsrv.forceGoogle = true
		go gsrv.serve(ctx)
		defer gsrv.close()
	}
	logf("RAH_MODE hybrid (Google → clean Google edge IPs + ByeDPI; other sites → race Direct/ByeDPI ‖ WARP %s; no NAT64, no Psiphon)", strings.Join(o.warp, ","))
	strategy := o.strategy
	if strategy == "" || strategy == "dns" {
		strategy = "auto" // the Direct and Google routes need the desync
	}
	dpiAddr, err := startDirectEngine(ctx, st, o.ciadpi, strategy, o.listen, o.cache)
	if err != nil {
		logf("RAH_NO_STRATEGY %v", err)
		return exitCiadpi
	}
	dpi := &socksClient{addr: dpiAddr}
	dpiIP := func(ctx context.Context, ip netip.Addr, port string) (net.Conn, error) {
		c, err := dpi.DialStream(ctx, net.JoinHostPort(ip.String(), port))
		if err != nil {
			return nil, err
		}
		return c.(net.Conn), nil
	}
	// Direct route: ByeDPI on the user's own connection, or (user's choice on Android) through an upstream SOCKS5 proxy
	directIP := dpiIP
	if o.directUpstream != "" {
		up := &socksClient{addr: o.directUpstream}
		directIP = func(ctx context.Context, ip netip.Addr, port string) (net.Conn, error) {
			c, err := up.DialStream(ctx, net.JoinHostPort(ip.String(), port))
			if err != nil {
				return nil, err
			}
			return c.(net.Conn), nil
		}
		logf("RAH_DIRECT_UPSTREAM %s (the Direct route leaves through this proxy, not ByeDPI)", o.directUpstream)
	}
	warp := newWarpDialer(o.warp)
	ipOnly := func(f func(ctx context.Context, ip netip.Addr, port string) (net.Conn, error)) transport.StreamDialer {
		return transport.FuncStreamDialer(func(ctx context.Context, raddr string) (transport.StreamConn, error) {
			host, port, err := net.SplitHostPort(raddr)
			if err != nil {
				return nil, err
			}
			ip, err := netip.ParseAddr(host)
			if err != nil {
				return nil, fmt.Errorf("%q is not an IP address", host)
			}
			c, err := f(ctx, ip, port)
			if err != nil {
				return nil, err
			}
			return c.(transport.StreamConn), nil
		})
	}
	res := newDoHResolverMulti(ipOnly(dpiIP), ipOnly(warp.dialIP))
	hc := newHostCache(res)
	pool := &googlePool{}
	gr := &googleRoute{pool: pool, dpi: dpi, idle: &warmIdle{maxAge: 15 * time.Second}}
	// 0.12.0-test Cloudflare route: its own pool of clean Cloudflare edge IPs, same desync dialer, never the plain DNS answer
	cfPool := &googlePool{}
	cfr := &googleRoute{pool: cfPool, dpi: dpi, poolOnly: true}
	routes := map[routeKind]routeDialer{
		routeDirect: func(ctx context.Context, host string, ip netip.Addr, port string, n int) (net.Conn, error) {
			return directIP(ctx, ip, port)
		},
		routeWarp: func(ctx context.Context, host string, ip netip.Addr, port string, n int) (net.Conn, error) {
			return warp.dialIP(ctx, ip, port)
		},
		routeGoogle: gr.dial,
	}
	if !o.noCloudflare {
		routes[routeCloudflare] = cfr.dial
	}
	h := newHybrid(routes, hc.lookup4)
	h.gpool = pool.Len
	h.cfpool = cfPool.Len
	defer h.close() // disconnect: the per-service memory is gone with the session
	srv.hy = h
	srv.initDNS(res)
	if gsrv != nil {
		gsrv.hy = h
		gsrv.initDNS(res)
	}
	st.extra = h.statsLine
	st.dialer.Store(nameDialer(hc, dpiIP))

	// ── warm every route at once ──
	wctx, wcancel := context.WithCancel(ctx)
	defer wcancel()
	directD := nameDialer(hc, directIP)
	upCh := make(chan routeKind, 8)
	var once [nRoutes]sync.Once
	markUp := func(k routeKind, ok bool) {
		if ok {
			if h.up[k].Swap(1) == 0 {
				logf("hybrid: %s route warm ✓", k)
			}
			once[k].Do(func() { upCh <- k })
		} else if h.up[k].Swap(0) == 1 {
			logf("hybrid: %s route check failed (stays in the race)", k)
		}
	}
	// Direct: the test sites through ByeDPI; rechecked every minute (a failing check backs off 3 s → 60 s)
	go func() {
		backoff := 3 * time.Second
		for wctx.Err() == nil {
			ok := false
			for _, d := range o.tests {
				if err := testTLS(wctx, directD, d, 10*time.Second); err == nil {
					ok = true
					break
				} else {
					logf("hybrid warm direct %s: %v", d, err)
				}
			}
			markUp(routeDirect, ok)
			wait := 60 * time.Second
			if !ok {
				wait, backoff = backoff, min(2*backoff, 60*time.Second)
			} else {
				backoff = 3 * time.Second
			}
			select {
			case <-wctx.Done():
			case <-time.After(wait):
			}
		}
	}()
	// WARP: each aether upstream; a working one is rechecked every 30 s, a scanning one every 2 s.
	// 0.11.2: the check dials Cloudflare's fixed addresses (warpCheckDialer), not a DoH answer: the DoH race goes over Direct
	// and WARP, so with Direct blocked and WARP not yet up the name never resolved and WARP could never warm (Iran log
	// 0.11.1: «WARP inside Psiphon» stuck at «WARP …» until cancel). 15 s per check: WARP inside Psiphon is a long chain.
	for i := range o.warp {
		go func(i int) {
			one := warpCheckDialer(o.warp[i], hc)
			for wctx.Err() == nil {
				err := testTLS(wctx, one, warpCheckHost, warpCheckTimeout)
				if err != nil {
					logf("hybrid warm warp %s: %v", o.warp[i], err)
				}
				warp.mark(i, err == nil)
				markUp(routeWarp, warp.anyUp())
				wait := 30 * time.Second
				if err != nil {
					wait = 2 * time.Second
				}
				select {
				case <-wctx.Done():
				case <-time.After(wait):
				}
			}
		}(i)
	}
	// Google: light scan of clean edge IPs (last session's first), then idle connections to the best one
	// googleReady: the scan ended, or (0.12.0-test) its first healthy edge IP is in the pool — whichever comes first
	googleReady := make(chan struct{})
	var googleReadyOnce sync.Once
	go func() {
		defer googleReadyOnce.Do(func() { close(googleReady) })
		cacheFile := ""
		if o.cache != "" {
			cacheFile = o.cache + ".google"
		}
		seeds := loadEdgeCache(cacheFile)
		for _, n := range []string{"www.google.com", "www.youtube.com"} {
			if ips, err := hc.lookup4(wctx, n); err == nil {
				seeds = append(seeds, ips...)
			}
		}
		gKeep, gConc, gSamples := googleScanSize(o)
		samples := sampleRanges(rand.New(rand.NewSource(time.Now().UnixNano())), googleRanges, gSamples)
		sctx, cancel := context.WithTimeout(wctx, 25*time.Second)
		start := time.Now()
		// 0.12.0-test: SenPaiScanner's method (senpaiProbe); each healthy IP joins the pool and makes the route ready at once
		var rmu sync.Mutex
		rank := map[netip.Addr]edgeIP{}
		good := scanGoogle(sctx, senpaiProbe(dpi, defaultSenpaiOpts()), seeds, samples, gKeep, gConc, func(e edgeIP) {
			rmu.Lock()
			rank[e.IP] = e
			pool.add(e, rank)
			rmu.Unlock()
			h.up[routeGoogle].Store(1)
			googleReadyOnce.Do(func() { close(googleReady) })
		})
		cancel()
		pool.set(good)
		if len(good) == 0 {
			// nothing answered (network still settling?): scan again every 2 minutes in the background
			go func() {
				for wctx.Err() == nil && pool.Len() == 0 {
					select {
					case <-wctx.Done():
						return
					case <-time.After(2 * time.Minute):
					}
					sctx, cancel := context.WithTimeout(wctx, 25*time.Second)
					g := scanGoogle(sctx, senpaiProbe(dpi, defaultSenpaiOpts()), nil, sampleRanges(rand.New(rand.NewSource(time.Now().UnixNano())), googleRanges, gSamples), gKeep, gConc, nil)
					cancel()
					if len(g) > 0 {
						pool.set(g)
						h.up[routeGoogle].Store(1)
						saveEdgeCache(cacheFile, pool.all())
						logf("hybrid: rescan found %d clean Google edge IP(s)", len(g))
					}
				}
			}()
		}
		var names []string
		for _, e := range good {
			names = append(names, fmt.Sprintf("%s(%dms)", e.IP, e.RTT.Milliseconds()))
		}
		if len(good) == 0 {
			logf("RAH_GOOGLE_DOWN no clean Google edge IP answered in %v; Google sites use their DNS address with the desync", time.Since(start).Round(time.Second))
		} else {
			logf("hybrid: %d clean Google edge IP(s) in %v: %s", len(good), time.Since(start).Round(time.Second), strings.Join(names, " "))
			saveEdgeCache(cacheFile, pool.all())
			h.up[routeGoogle].Store(1)
		}
		go gr.keepWarm(wctx, 2)
	}()

	// 0.12.0-test: Cloudflare edge scan in the background — never waited for (not part of waitHybridReady)
	if !o.noCloudflare {
		go runCloudflareScan(wctx, dpi, cfPool, h, cloudflareCacheFile(o))
	}

	// ready when the Google scan is done and Direct or WARP works; the other gets up to 20 s more to warm up.
	// 0.11.2: at the warm deadline the engine is ready with whatever route works by then (even Google alone); the others
	// keep warming in the background. Only when nothing at all works by -find-timeout does the engine give up (exitNoStrategy).
	if !waitHybridReady(ctx, st.dead, func(k routeKind) bool { return h.up[k].Load() == 1 }, upCh, googleReady, o.timeout, o.warmTimeout, 20*time.Second) {
		if ctx.Err() != nil {
			return exitOK
		}
		select {
		case <-st.dead:
			logf("RAH_NO_STRATEGY ciadpi exited")
			return exitCiadpi
		default:
		}
		logf("RAH_NO_STRATEGY neither Direct (ByeDPI), WARP nor the Google route worked in %v", o.timeout)
		return exitNoStrategy
	}
	if h.up[routeDirect].Load() == 0 {
		logf("RAH_DIRECT_DOWN Direct (ByeDPI) did not open the test sites yet; it keeps racing, WARP answers meanwhile")
	}
	if h.up[routeWarp].Load() == 0 {
		logf("RAH_WARP_DOWN WARP is not up yet; it keeps warming, Direct answers meanwhile")
	}
	if h.up[routeGoogle].Load() == 0 {
		logf("RAH_GOOGLE_DOWN no clean Google edge IP yet; Google sites use their DNS address with the desync")
	}
	st.selected.Store("hybrid=1")
	st.ready.Store(true)
	logf("RAH_READY %s", strings.TrimSpace(st.line()))
	select {
	case <-ctx.Done():
	case <-st.dead:
		logf("RAH_ENGINE_DOWN ciadpi exited")
		return exitCiadpi
	}
	return exitOK
}

// recordDNS feeds the reverse map with the A answers the engine itself gave (names for connections without SNI/Host).
func (h *hybrid) recordDNS(q dnsmessage.Question, m *dnsmessage.Message) {
	name := strings.TrimSuffix(q.Name.String(), ".")
	for _, a := range m.Answers {
		if rr, ok := a.Body.(*dnsmessage.AResource); ok {
			h.rdns.Put(netip.AddrFrom4(rr.A), name)
		}
	}
}

// printForeignExitDomains (0.11.6 exit-prefs): the sanctioned Google suffixes that leave on WARP only; CI compares them with the
// app's sing-box rule (SingBoxConfig.ForeignExitDomains).
func printForeignExitDomains() {
	for _, s := range googleForeignExitSuffixes {
		fmt.Fprintln(os.Stdout, s)
	}
}

func printGoogleDomains() {
	for _, s := range googleSuffixes {
		fmt.Fprintln(os.Stdout, s)
	}
}

// cloudflareCacheFile: the clean Cloudflare IPs of this network (the app passes a file per uplink adapter).
func cloudflareCacheFile(o hybridOpts) string {
	if o.cfCache != "" {
		return o.cfCache
	}
	if o.cache != "" {
		return o.cache + ".cloudflare"
	}
	return ""
}

// runCloudflareScan (0.12.0-test) fills the Cloudflare route's pool: the network's cached clean IPs are usable at once, then
// SenPaiScanner's probe (senpaiProbeFor + cfTarget) measures the cached IPs first and random samples of Cloudflare's ranges;
// each healthy IP joins the pool as soon as it is measured, the ranked result replaces the pool and is saved for this network.
// Nothing found: the scan repeats every 2 minutes. Until the pool has an IP, Cloudflare-hosted sites use the normal path.
func runCloudflareScan(ctx context.Context, dpi transport.StreamDialer, cfPool *googlePool, h *hybrid, cacheFile string) {
	seeds := loadEdgeCache(cacheFile)
	var cached []edgeIP
	for _, ip := range seeds {
		if isCloudflareIP(ip) {
			cached = append(cached, edgeIP{IP: ip})
		}
	}
	if len(cached) > 0 {
		cfPool.set(cached)
		h.up[routeCloudflare].Store(1)
		logf("hybrid: %d clean Cloudflare IP(s) from this network's cache (rechecking in the background)", len(cached))
	}
	for wait := time.Duration(0); ctx.Err() == nil; wait = 2 * time.Minute {
		select {
		case <-ctx.Done():
			return
		case <-time.After(wait):
		}
		var rmu sync.Mutex
		rank := map[netip.Addr]edgeIP{}
		samples := sampleRanges(rand.New(rand.NewSource(time.Now().UnixNano())), cloudflareRanges, cfSamples)
		sctx, cancel := context.WithTimeout(ctx, 30*time.Second)
		start := time.Now()
		good := scanGoogle(sctx, senpaiProbeFor(dpi, defaultSenpaiOpts(), cfTarget), seeds, samples, cfKeep, cfConc, func(e edgeIP) {
			rmu.Lock()
			rank[e.IP] = e
			cfPool.add(e, rank)
			rmu.Unlock()
			h.up[routeCloudflare].Store(1)
		})
		cancel()
		if ctx.Err() != nil {
			return
		}
		if len(good) > 0 {
			cfPool.set(good)
			h.up[routeCloudflare].Store(1)
			saveEdgeCache(cacheFile, cfPool.all())
			var names []string
			for _, e := range good {
				names = append(names, fmt.Sprintf("%s(%dms)", e.IP, e.RTT.Milliseconds()))
			}
			logf("hybrid: %d clean Cloudflare IP(s) in %v: %s", len(good), time.Since(start).Round(time.Second), strings.Join(names, " "))
			return
		}
		// the cached IPs did not pass again: drop them (Cloudflare-hosted sites use the normal path until a rescan finds one)
		cfPool.set(nil)
		h.up[routeCloudflare].Store(0)
		seeds = nil
		logf("RAH_CF_DOWN no clean Cloudflare IP answered in %v; Cloudflare-hosted sites race Direct ‖ WARP; rescan in 2 min", time.Since(start).Round(time.Second))
	}
}
