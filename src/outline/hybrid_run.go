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
}

// newDoHResolverMulti races the DoH servers over several dialers at once (Direct and WARP): whichever path answers.
func newDoHResolverMulti(ds ...transport.StreamDialer) *raceResolver {
	r := &raceResolver{}
	for _, s := range dohServers {
		for _, d := range ds {
			r.rs = append(r.rs, dns.NewHTTPSResolver(d, s.addr, s.url))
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
func runHybrid(ctx context.Context, st *state, srv *socksServer, o hybridOpts) int {
	st.mode.Store("hybrid")
	var gsrv *socksServer
	if o.googleListen != "" {
		var err error
		if gsrv, err = newSocksServer(o.googleListen, st); err != nil {
			logf("listen %s: %v", o.googleListen, err)
			return 4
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
		return 6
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
	h := newHybrid(map[routeKind]routeDialer{
		routeDirect: func(ctx context.Context, host string, ip netip.Addr, port string, n int) (net.Conn, error) {
			return directIP(ctx, ip, port)
		},
		routeWarp: func(ctx context.Context, host string, ip netip.Addr, port string, n int) (net.Conn, error) {
			return warp.dialIP(ctx, ip, port)
		},
		routeGoogle: gr.dial,
	}, hc.lookup4)
	h.gpool = pool.Len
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
	var once [3]sync.Once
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
	// WARP: each aether upstream; a working one is rechecked every 30 s, a scanning one every 2 s
	for i := range o.warp {
		go func(i int) {
			one := nameDialer(hc, func(ctx context.Context, ip netip.Addr, port string) (net.Conn, error) {
				c, err := (&socksClient{addr: o.warp[i]}).DialStream(ctx, net.JoinHostPort(ip.String(), port))
				if err != nil {
					return nil, err
				}
				return c.(net.Conn), nil
			})
			for wctx.Err() == nil {
				err := testTLS(wctx, one, "www.cloudflare.com", 10*time.Second)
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
	googleDone := make(chan struct{})
	go func() {
		defer close(googleDone)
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
		samples := sampleRanges(rand.New(rand.NewSource(time.Now().UnixNano())), googleRanges, 48)
		sctx, cancel := context.WithTimeout(wctx, 25*time.Second)
		start := time.Now()
		good := scanGoogle(sctx, tlsProbe(dpi, 5*time.Second), seeds, samples, 8, 16)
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
					g := scanGoogle(sctx, tlsProbe(dpi, 5*time.Second), nil, sampleRanges(rand.New(rand.NewSource(time.Now().UnixNano())), googleRanges, 48), 8, 16)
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

	// ready when the Google scan is done and Direct or WARP works; the other gets up to 20 s more to warm up
	deadline := time.After(o.timeout)
	first, graceOver := false, false
	var grace <-chan time.Time
	gDone := googleDone
	for !(gDone == nil && first && (graceOver || (h.up[routeDirect].Load() == 1 && h.up[routeWarp].Load() == 1))) {
		select {
		case <-ctx.Done():
			return 0
		case <-st.dead:
			logf("RAH_NO_STRATEGY ciadpi exited")
			return 6
		case <-gDone:
			gDone = nil
		case <-upCh:
			if !first {
				first = true
				grace = time.After(20 * time.Second)
			}
		case <-grace:
			graceOver = true
		case <-deadline:
			if !first {
				logf("RAH_NO_STRATEGY neither Direct (ByeDPI) nor WARP worked in %v", o.timeout)
				return 2
			}
			graceOver = true
			if gDone != nil {
				<-gDone // the scan has its own 25 s limit
				gDone = nil
			}
		}
	}
	if h.up[routeDirect].Load() == 0 {
		logf("RAH_DIRECT_DOWN Direct (ByeDPI) did not open the test sites yet; it keeps racing, WARP answers meanwhile")
	}
	if h.up[routeWarp].Load() == 0 {
		logf("RAH_WARP_DOWN WARP is not up yet; it keeps warming, Direct answers meanwhile")
	}
	st.selected.Store("hybrid=1")
	st.ready.Store(true)
	logf("RAH_READY %s", strings.TrimSpace(st.line()))
	select {
	case <-ctx.Done():
	case <-st.dead:
		logf("RAH_ENGINE_DOWN ciadpi exited")
		return 6
	}
	return 0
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

func printGoogleDomains() {
	for _, s := range googleSuffixes {
		fmt.Fprintln(os.Stdout, s)
	}
}
