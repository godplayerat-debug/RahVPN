// RahVPN engine (rah-outline): a local SOCKS5 proxy with two serverless modes.
//
//	-mode outline: Jigsaw's Outline SDK smart dialer (golang.getoutline.org/sdk, Apache-2.0) races encrypted DNS
//	  resolvers and TLS ClientHello strategies (record fragmentation, TCP split/disorder); optional Shadowsocks key.
//	-mode direct: ByeDPI (ciadpi, MIT) desync strategies behind a DoH resolver (see direct.go).
//
// When the device has IPv6, every IPv4 destination is reached through a public NAT64 gateway so the destination
// sees the gateway's (foreign) IP. The app also chains Psiphon (aether --upstream) through this proxy.
//
// Copyright (C) RahVPN contributors. GPL-3.0 (see repository LICENSE). Outline SDK parts: Apache-2.0.
//
// Status lines on stdout (read by the app's log): RAH_MODE, RAH_NAT64_DOWN, RAH_READY, RAH_NO_STRATEGY.
// Exit codes: 2 no strategy found, 3 NAT64 required but no gateway reachable, 4 listen failed, 5 bad arguments,
// 6 ciadpi (ByeDPI) missing or exited.
package main

import (
	"context"
	_ "embed"
	"errors"
	"flag"
	"fmt"
	"io"
	"net"
	"net/netip"
	"net/url"
	"os"
	"os/signal"
	"strings"
	"sync"
	"sync/atomic"
	"syscall"
	"time"

	"github.com/goccy/go-yaml"
	"github.com/godplayerat-debug/RahVPN/src/outline/third_party/smart"
	"golang.getoutline.org/sdk/dns"
	"golang.getoutline.org/sdk/transport"
	"golang.getoutline.org/sdk/x/configurl"
	_ "golang.org/x/crypto/x509roots/fallback" // CA roots when the OS store is unreadable (static binary on Android; harmless on Windows)
)

//go:embed strategy.yaml
var defaultStrategy []byte

var version = "dev"

func logf(format string, a ...any) {
	fmt.Fprintf(os.Stdout, time.Now().Format("15:04:05.000 ")+format+"\n", a...)
}

// engine state shown by the stats endpoint (SOCKS CONNECT to rah-stats.invalid:1).
type state struct {
	ready     atomic.Bool
	mode      atomic.Value // "nat64" | "direct"
	gw        func() string
	selected  atomic.Value // "dns=… tls=…"
	conns     atomic.Int64 // CONNECTs served so far (cumulative)
	open      atomic.Int64 // 0.11.2: connections relaying right now (a leak shows as an ever-growing open=)
	dialer    atomic.Value // transport.StreamDialer
	nat64     bool
	dead      <-chan struct{} // Direct: closed when ciadpi exits
	waitChild func()          // Direct: wait for ciadpi to write its cache and exit
	extra     func() string   // hybrid: route status, memory and race counters
}

func (s *state) line() string {
	gw := "-"
	if s.gw != nil {
		gw = s.gw()
	}
	sel, _ := s.selected.Load().(string)
	mode, _ := s.mode.Load().(string)
	r := 0
	if s.ready.Load() {
		r = 1
	}
	ex := ""
	if s.extra != nil {
		ex = " " + s.extra()
	}
	return fmt.Sprintf("ready=%d mode=%s gw=%s conns=%d open=%d %s%s\n", r, mode, gw, s.conns.Load(), s.open.Load(), sel, ex)
}

// selWriter forwards finder logs to stdout and remembers the selected DNS resolver / TLS strategy.
type selWriter struct {
	mu       sync.Mutex
	dns, tls string
}

func (w *selWriter) Write(p []byte) (int, error) {
	w.mu.Lock()
	defer w.mu.Unlock()
	// one finder log call = one line (YAML resolver ids contain newlines)
	l := strings.Join(strings.Fields(strings.ReplaceAll(string(p), "\n", " ")), " ")
	if strings.Contains(l, "selected DNS resolver") {
		w.dns = strings.TrimSpace(strings.SplitN(strings.SplitN(l, "resolver", 2)[1], " in ", 2)[0])
	}
	if strings.Contains(l, "selected TLS strategy") {
		w.tls = strings.Trim(strings.TrimSpace(strings.SplitN(strings.SplitN(l, "strategy", 2)[1], " in ", 2)[0]), "'")
	}
	if l != "" {
		os.Stdout.WriteString(time.Now().Format("15:04:05.000 ") + l + "\n")
	}
	return len(p), nil
}

func main() {
	modeFlag := flag.String("mode", "outline", "outline (Outline SDK smart dialer) | direct (ByeDPI desync, serverless) | hybrid (Google route + Direct‖WARP race) | cf (Cloudflare route in front of another method, -cf-fallback)")
	googleListen := flag.String("google-listen", "", "hybrid: second SOCKS5 address whose connections only use the Google route (sing-box sends Google domains there)")
	directUpstream := flag.String("direct-upstream", "", "hybrid: SOCKS5 address the Direct route leaves through (NAT64 / Psiphon engine); empty = ByeDPI on your own connection")
	warpUps := flag.String("warp", "", "hybrid: comma-separated SOCKS5 addresses of the WARP engines (aether), e.g. 127.0.0.1:10864,127.0.0.1:10866")
	printGoogle := flag.Bool("print-google-domains", false, "print the Google domain suffixes of the hybrid mode and exit")
	printCF := flag.Bool("print-cloudflare-ranges", false, "print Cloudflare's published ranges the hybrid Cloudflare route uses and exit")
	cfCache := flag.String("cf-cache", "", "hybrid / direct / cf: file of this network's clean Cloudflare IPs (hybrid: empty = <cache>.cloudflare); direct: the Cloudflare route is on only with this file and without NAT64")
	noCF := flag.Bool("no-cloudflare", false, "hybrid / direct: no Cloudflare route (Cloudflare-hosted sites race Direct and WARP like any site)")
	cfFallback := flag.String("cf-fallback", "", "cf: SOCKS5 address of the chosen method; everything not served on a clean Cloudflare edge goes there")
	printForeign := flag.Bool("print-foreign-exit-domains", false, "print the sanctioned Google suffixes that leave on WARP only (hybrid) and exit")
	listen := flag.String("listen", "127.0.0.1:10840", "local SOCKS5 address")
	nat64Flag := flag.String("nat64", "", "NAT64 /96 prefixes name=prefix,… (empty: no NAT64)")
	fallbackDirect := flag.Bool("nat64-fallback-direct", true, "run the strategies directly when no NAT64 gateway answers")
	noSystemDNS := flag.Bool("no-system-dns", false, "never use the system resolver")
	testDomains := flag.String("test", "www.youtube.com,www.bbc.com", "comma-separated test domains (TLS on 443) a strategy must reach")
	testDomains2 := flag.String("test2", "www.youtube.com", "second, smaller test set if the first finds nothing")
	strategyFile := flag.String("strategy", "", "Outline: strategy YAML (default: the embedded Iran-tuned config)")
	tlsPin := flag.String("tls", "auto", "Outline: TLS strategy (auto = search; or one Outline transport such as tlsfrag:1, split:1, disorder:0|split:1)")
	dnsPin := flag.String("dns", "auto", "Outline: DNS resolver (auto = search; or https:<ip>, https:<name>@<ip:port>, tls:<ip>, tcp:<ip:port>)")
	ssKey := flag.String("ss", "", "Outline: optional Shadowsocks access key (ss://…); traffic then goes through that server")
	dpiExe := flag.String("ciadpi", "", "Direct: path of the ByeDPI ciadpi executable")
	dpiStrategy := flag.String("direct-strategy", "auto", "Direct: auto | tlsrec | split1 | splitrec | disorder | oob | snisplit | multisplit | dns")
	cacheFile := flag.String("cache", "", "file that remembers the winning strategy")
	findTimeout := flag.Duration("find-timeout", 75*time.Second, "time limit for the strategy search")
	warmTimeout := flag.Duration("warm-timeout", 40*time.Second, "hybrid: after this the engine is ready with whatever route works (the rest keep warming)")
	googleKeep := flag.Int("google-keep", 0, "hybrid: clean Google edge IPs to keep (0 = 8)")
	googleConc := flag.Int("google-conc", 0, "hybrid: Google edge probes at once (0 = 16)")
	googleSamples := flag.Int("google-samples", 0, "hybrid: random samples of the Google ranges (0 = 48)")
	showVersion := flag.Bool("version", false, "print version")
	flag.Parse()
	if *showVersion {
		fmt.Println("rah-outline", version)
		return
	}
	if *printGoogle {
		printGoogleDomains()
		return
	}
	if *printCF {
		printCloudflareRanges()
		return
	}
	if *printForeign {
		printForeignExitDomains()
		return
	}
	if *modeFlag != "outline" && *modeFlag != "direct" && *modeFlag != "hybrid" && *modeFlag != "cf" {
		logf("bad -mode %q", *modeFlag)
		os.Exit(5)
	}

	st := &state{}
	st.mode.Store("starting")
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()

	srv, err := newSocksServer(*listen, st)
	if err != nil {
		logf("listen %s: %v", *listen, err)
		os.Exit(4)
	}
	go srv.serve(ctx)
	logf("rah-outline %s listening on %s (SOCKS5, %s mode)", version, *listen, *modeFlag)
	if *modeFlag == "cf" {
		// 0.12.0-cf: Cloudflare route in front of a combined manual method; -nat64 is ignored
		code := runCloudflareFront(ctx, st, srv, cfFrontOpts{listen: *listen, ciadpi: *dpiExe, strategy: *dpiStrategy, cache: *cacheFile, cfCache: *cfCache, fallback: *cfFallback})
		logf("stopping")
		srv.close()
		if st.waitChild != nil {
			st.waitChild()
		}
		if code != 0 && ctx.Err() == nil {
			os.Exit(code)
		}
		return
	}
	if *modeFlag == "hybrid" {
		// no NAT64 and no Psiphon here: Direct is the user's own connection; -nat64 is ignored
		code := runHybrid(ctx, st, srv, hybridOpts{listen: *listen, googleListen: *googleListen, ciadpi: *dpiExe, strategy: *dpiStrategy,
			cache: *cacheFile, directUpstream: *directUpstream, warp: splitList(*warpUps), tests: splitList(*testDomains), timeout: *findTimeout, warmTimeout: *warmTimeout,
			googleKeep: *googleKeep, googleConc: *googleConc, googleSamples: *googleSamples,
			cfCache: *cfCache, noCloudflare: *noCF})
		logf("stopping")
		srv.close()
		if st.waitChild != nil {
			st.waitChild()
		}
		if code != 0 && ctx.Err() == nil {
			os.Exit(code)
		}
		return
	}

	// NAT64: probe the public gateways the app passes (fastest first). Without a working gateway the strategies run
	// directly (Psiphon branch) or the engine exits with code 3 (NAT64 branch, -nat64-fallback-direct=false).
	var nat *nat64Dialer
	var base transport.StreamDialer = &transport.TCPDialer{}
	if *nat64Flag != "" {
		gws, err := parseGateways(*nat64Flag)
		if err != nil {
			logf("%v", err)
			os.Exit(5)
		}
		ok := probeGateways(ctx, gws, 5*time.Second)
		if len(ok) > 0 {
			names := []string{}
			for _, g := range ok {
				names = append(names, fmt.Sprintf("%s(%dms)", g.Name, g.RTT.Milliseconds()))
			}
			nat = &nat64Dialer{gws: ok}
			base, st.nat64, st.gw = nat, true, nat.Active
			st.mode.Store("nat64")
			logf("RAH_MODE nat64 gateways=%s", strings.Join(names, ","))
		} else if *fallbackDirect {
			st.mode.Store("direct")
			logf("RAH_NAT64_DOWN no NAT64 gateway answered; running the strategies directly (IP will not change)")
		} else {
			logf("RAH_NAT64_DOWN no NAT64 gateway answered")
			os.Exit(3)
		}
	} else {
		st.mode.Store("direct")
		logf("RAH_MODE direct (no IPv6/NAT64: the destination sees your own IP)")
	}

	var dialer transport.StreamDialer
	var resolver dns.Resolver
	code := 2
	if *modeFlag == "direct" {
		dialer, resolver, err = runDirect(ctx, st, nat, *dpiExe, *dpiStrategy, *listen, *cacheFile, []string{*testDomains, *testDomains2}, *findTimeout)
		if errors.Is(err, errCiadpi) {
			code = 6
		}
	} else {
		dialer, err = runOutline(ctx, st, base, *strategyFile, *tlsPin, *dnsPin, *ssKey, *cacheFile, *noSystemDNS,
			[]string{*testDomains, *testDomains2}, *findTimeout)
		if dialer != nil {
			resolver = newDoHResolver(dialer)
		}
	}
	if err != nil || dialer == nil {
		srv.close()
		if st.waitChild != nil {
			st.waitChild()
		}
		if ctx.Err() != nil {
			return
		}
		logf("RAH_NO_STRATEGY %v", err)
		os.Exit(code)
	}
	st.dialer.Store(dialer)
	srv.initDNS(resolver)
	// 0.12.0-cf: Direct mode's Cloudflare route — only the truly serverless Direct (no NAT64 gateway) and only when the app asks (-cf-cache)
	if *modeFlag == "direct" && nat == nil && *cfCache != "" && !*noCF && *dpiStrategy != "dns" {
		startDirectCloudflare(ctx, srv, ciadpiAddr(*listen), resolver, *cfCache)
	}
	st.ready.Store(true)
	logf("RAH_READY %s", strings.TrimSpace(st.line()))
	select {
	case <-ctx.Done():
	case <-st.dead:
		logf("RAH_ENGINE_DOWN ciadpi exited")
		srv.close()
		os.Exit(6)
	}
	logf("stopping")
	srv.close()
	if st.waitChild != nil {
		st.waitChild()
	}
}

var errCiadpi = errors.New("ciadpi")

// directSetBudget: how long one test set may search. Later sets (the -test2 fallback) keep a reserve of
// 20 s each, capped at half the remaining time, so the first set cannot starve the fallback (runOutline parity).
func directSetBudget(remaining time.Duration, idx, total int) time.Duration {
	later := total - idx - 1
	if later <= 0 || remaining <= 0 {
		return remaining
	}
	reserve := 20 * time.Second * time.Duration(later)
	if reserve > remaining/2 {
		reserve = remaining / 2
	}
	return remaining - reserve
}

// directSetContext bounds one set's search inside the overall find context.
func directSetContext(parent context.Context, idx, total int) (context.Context, context.CancelFunc) {
	dl, ok := parent.Deadline()
	if !ok {
		return context.WithCancel(parent)
	}
	return context.WithTimeout(parent, directSetBudget(time.Until(dl), idx, total))
}

// walkDirectSets tries each test set in order (empty sets skipped) until one passes, the parent context
// ends, or every set failed. find runs one set's search under its reserved-budget context.
func walkDirectSets(ctx context.Context, testSets []string, find func(context.Context, []string) error) error {
	var lastErr error = errors.New("no test ran")
	sets := make([][]string, 0, len(testSets))
	for _, set := range testSets {
		if domains := splitList(set); len(domains) > 0 {
			sets = append(sets, domains)
		}
	}
	for i, domains := range sets {
		sctx, cancel := directSetContext(ctx, i, len(sets))
		err := find(sctx, domains)
		cancel()
		if err == nil {
			return nil
		}
		lastErr = err
		if ctx.Err() != nil {
			break
		}
		logf("no direct strategy for %s: %v", strings.Join(domains, ", "), err)
	}
	return lastErr
}

// runDirect starts ciadpi (unless the strategy is DNS-only) and checks real TLS sites through it.
// testSets are tried in order like runOutline: the -test set, then the smaller -test2 fallback.
func runDirect(ctx context.Context, st *state, nat *nat64Dialer, exe, strategy, listen, cache string, testSets []string, timeout time.Duration) (transport.StreamDialer, dns.Resolver, error) {
	dpiAddr, err := startDirectEngine(ctx, st, exe, strategy, listen, cache)
	if err != nil {
		return nil, nil, err
	}
	d, res, err := newDirectDialer(dpiAddr, nat)
	if err != nil {
		return nil, nil, err
	}
	fctx, cancel := context.WithTimeout(ctx, timeout)
	defer cancel()
	err = walkDirectSets(fctx, testSets, func(sctx context.Context, domains []string) error {
		logf("searching (direct strategy %s, test: %s)", strategy, strings.Join(domains, ", "))
		return findDirect(sctx, d, domains, st.dead)
	})
	if err != nil {
		if st.dead != nil {
			select {
			case <-st.dead:
				return nil, nil, fmt.Errorf("%w: exited", errCiadpi)
			default:
			}
		}
		return nil, nil, err
	}
	st.selected.Store(fmt.Sprintf("direct=%s dns=doh", strategy))
	return d, res, nil
}

// startDirectEngine starts ciadpi on the port after listen (unless the strategy is DNS-only, then "" is returned) and
// waits until it listens. Shared by the Direct and hybrid modes.
func startDirectEngine(ctx context.Context, st *state, exe, strategy, listen, cache string) (string, error) {
	dpiAddr := ""
	if strategy != "dns" {
		if exe == "" {
			return "", fmt.Errorf("%w: -ciadpi not given", errCiadpi)
		}
		// ciadpi listens on the next port (loopback only)
		dpiAddr = ciadpiAddr(listen)
		c := ""
		if cache != "" {
			c = cache + ".ciadpi"
		}
		args, err := ciadpiArgs(strategy, dpiAddr, c)
		if err != nil {
			return "", err
		}
		if c != "" && strategy == "auto" {
			groups := len(directStrategies()) + 1
			prepareGroupCache(c, groups)
			logf("direct: per-site memory %s.0..%d, %d remembered site(s)", c, groups-1, rememberedSites(c, groups))
		}
		cctx, cancel := context.WithCancel(context.Background()) // outlives ctx so ciadpi can write its cache on Ctrl+C
		done, err := startCiadpi(cctx, exe, args)
		if err != nil {
			cancel()
			return "", fmt.Errorf("%w: %v", errCiadpi, err)
		}
		st.dead = done
		st.waitChild = func() {
			// after Ctrl+C ciadpi got the signal too (shared console): give it 3 s to write its cache, then stop it
			if ctx.Err() != nil {
				select {
				case <-done:
				case <-time.After(3 * time.Second):
				}
			}
			cancel()
			<-done
		}
		go func() { <-ctx.Done(); time.Sleep(4 * time.Second); cancel() }()
		if err := waitListening(ctx, dpiAddr, 10*time.Second); err != nil {
			return "", fmt.Errorf("%w: %v", errCiadpi, err)
		}
	}
	return dpiAddr, nil
}

// runOutline runs the Outline SDK smart dialer search (or only the pinned DNS/TLS entries), optionally under a
// Shadowsocks server.
func runOutline(ctx context.Context, st *state, base transport.StreamDialer, strategyFile, tlsPin, dnsPin, ssKey, cacheFile string,
	noSystemDNS bool, testSets []string, timeout time.Duration) (transport.StreamDialer, error) {
	cfg := defaultStrategy
	if strategyFile != "" {
		b, err := os.ReadFile(strategyFile)
		if err != nil {
			return nil, fmt.Errorf("cannot read strategy: %v", err)
		}
		cfg = b
	}
	var err error
	if cfg, err = pinStrategy(cfg, dnsPin, tlsPin); err != nil {
		return nil, err
	}
	if st.nat64 || noSystemDNS {
		cfg = dropSystemDNS(cfg)
	}
	registry := configurl.NewDefaultRegistry()
	configurl.RegisterBase(registry, func(context.Context, configurl.Registry, *configurl.Config) (transport.StreamDialer, error) {
		return base, nil
	})
	if st.nat64 {
		// No UDP resolvers are configured; refuse any UDP base use so nothing leaves outside the gateway.
		configurl.RegisterBase[transport.PacketDialer](registry, nil)
	}

	if ssKey != "" {
		return runShadowsocks(ctx, st, registry, base, ssKey, tlsPin, testSets[0], timeout)
	}

	sw := &selWriter{}
	fc := smart.NewFinderConfig().SetConfigURLRegistry(registry).SetLogWriter(sw).SetTestTimeout(6 * time.Second)
	if cacheFile != "" && tlsPin == "auto" && dnsPin == "auto" {
		// one cache per path type: a strategy that works through NAT64 says nothing about the direct path
		mode, _ := st.mode.Load().(string)
		if c, err := newFileCache(cacheFile + "." + mode); err == nil {
			fc.SetCache(c)
		} else {
			logf("cache disabled: %v", err)
		}
	}
	finder, err := fc.New()
	if err != nil {
		return nil, fmt.Errorf("finder: %v", err)
	}
	findCtx, cancel := context.WithTimeout(ctx, timeout)
	defer cancel()
	var dialer transport.StreamDialer
	for _, set := range testSets {
		domains := splitList(set)
		if len(domains) == 0 {
			continue
		}
		logf("searching strategies (dns=%s tls=%s, test: %s)", dnsPin, tlsPin, strings.Join(domains, ", "))
		dialer, err = finder.NewDialer(findCtx, domains, cfg)
		if err == nil || findCtx.Err() != nil {
			break
		}
		logf("no strategy for %s: %v", strings.Join(domains, ", "), err)
	}
	if dialer == nil {
		return nil, err
	}
	sw.mu.Lock()
	st.selected.Store(fmt.Sprintf("dns=%q tls=%q", sw.dns, sw.tls))
	sw.mu.Unlock()
	return dialer, nil
}

// pinStrategy restricts the YAML to one DNS entry and/or one TLS strategy (the user's manual choice).
func pinStrategy(cfg []byte, dnsPin, tlsPin string) ([]byte, error) {
	if (dnsPin == "" || dnsPin == "auto") && (tlsPin == "" || tlsPin == "auto") {
		return cfg, nil
	}
	var m map[string]any
	if err := yaml.Unmarshal(cfg, &m); err != nil {
		return nil, err
	}
	if dnsPin != "" && dnsPin != "auto" {
		e, err := dnsEntry(dnsPin)
		if err != nil {
			return nil, err
		}
		m["dns"] = []any{e}
	}
	if tlsPin != "" && tlsPin != "auto" {
		if tlsPin == "none" {
			tlsPin = ""
		}
		m["tls"] = []any{tlsPin}
	}
	return yaml.Marshal(m)
}

// dnsEntry turns https:<ip>, https:<name>@<ip:port>, tls:<ip>, tcp:<ip:port> or system into a smart-dialer DNS entry.
func dnsEntry(s string) (map[string]any, error) {
	kind, v, _ := strings.Cut(s, ":")
	switch kind {
	case "system":
		return map[string]any{"system": map[string]any{}}, nil
	case "https", "tls":
		name, addr, hasAddr := strings.Cut(v, "@")
		e := map[string]any{"name": name}
		if hasAddr {
			e["address"] = addr
		}
		return map[string]any{kind: e}, nil
	case "tcp", "udp":
		return map[string]any{kind: map[string]any{"address": v}}, nil
	}
	return nil, fmt.Errorf("bad -dns %q", s)
}

// runShadowsocks: the Outline access key path. The server name (if any) is resolved over DoH through base, a
// stream-only TLS/TCP pin (split/disorder) is placed under Shadowsocks, and a real TLS site is checked through it.
func runShadowsocks(ctx context.Context, st *state, registry configurl.Registry, base transport.StreamDialer, key, tlsPin, tests string, timeout time.Duration) (transport.StreamDialer, error) {
	key = strings.TrimSpace(key)
	if i := strings.Index(key, "#"); i >= 0 {
		key = key[:i]
	}
	key = strings.TrimSuffix(strings.TrimSuffix(key, "/?outline=1"), "?outline=1")
	u, err := url.Parse(key)
	if err != nil || u.Scheme != "ss" || u.Host == "" {
		return nil, errors.New("bad Shadowsocks key (expected ss://…@host:port)")
	}
	if h := u.Hostname(); h != "" {
		if _, err := netip.ParseAddr(h); err != nil {
			ips, err := newHostCache(newDoHResolver(base)).lookup4(ctx, h)
			if err != nil {
				return nil, fmt.Errorf("shadowsocks server %s: %v", h, err)
			}
			u.Host = net.JoinHostPort(ips[0].String(), u.Port())
			key = u.String()
			logf("shadowsocks server %s = %s", h, ips[0])
		}
	}
	pre := ""
	if tlsPin != "" && tlsPin != "auto" && tlsPin != "none" && !strings.Contains(tlsPin, "tlsfrag") {
		pre = tlsPin + "|" // stream split/disorder applies to the Shadowsocks connection itself
	}
	d, err := configurl.New[transport.StreamDialer](ctx, registry, pre+key)
	if err != nil {
		return nil, fmt.Errorf("shadowsocks: %v", err)
	}
	fctx, cancel := context.WithTimeout(ctx, timeout)
	defer cancel()
	if err := findDirect(fctx, d, splitList(tests), nil); err != nil {
		return nil, fmt.Errorf("shadowsocks server unreachable: %v", err)
	}
	st.selected.Store(fmt.Sprintf("ss=%s tls=%q", u.Host, strings.TrimSuffix(pre, "|")))
	return d, nil
}

func splitList(s string) []string {
	var out []string
	for _, p := range strings.Split(s, ",") {
		if p = strings.TrimSpace(p); p != "" {
			out = append(out, p)
		}
	}
	return out
}

// dropSystemDNS removes "system" resolver entries from the strategy YAML.
func dropSystemDNS(cfg []byte) []byte {
	var m map[string]any
	if err := yaml.Unmarshal(cfg, &m); err != nil {
		return cfg
	}
	if l, ok := m["dns"].([]any); ok {
		var keep []any
		for _, e := range l {
			if em, ok := e.(map[string]any); ok {
				if _, sys := em["system"]; sys {
					continue
				}
			}
			keep = append(keep, e)
		}
		m["dns"] = keep
	}
	b, err := yaml.Marshal(m)
	if err != nil {
		return cfg
	}
	return b
}

// fileCache implements smart.StrategyResultCache with a small JSON-ish file (key\tvalue lines).
type fileCache struct {
	mu   sync.Mutex
	path string
	m    map[string][]byte
}

func newFileCache(path string) (*fileCache, error) {
	c := &fileCache{path: path, m: map[string][]byte{}}
	b, err := os.ReadFile(path)
	if err != nil && !os.IsNotExist(err) {
		return nil, err
	}
	var raw map[string]string
	if len(b) > 0 && yaml.Unmarshal(b, &raw) == nil {
		for k, v := range raw {
			c.m[k] = []byte(v)
		}
	}
	return c, nil
}

func (c *fileCache) Get(key string) ([]byte, bool) {
	c.mu.Lock()
	defer c.mu.Unlock()
	v, ok := c.m[key]
	return v, ok
}

func (c *fileCache) Put(key string, val []byte) {
	c.mu.Lock()
	defer c.mu.Unlock()
	if val == nil {
		delete(c.m, key)
	} else {
		c.m[key] = val
	}
	raw := map[string]string{}
	for k, v := range c.m {
		raw[k] = string(v)
	}
	if b, err := yaml.Marshal(raw); err == nil {
		_ = os.WriteFile(c.path, b, 0o600)
	}
}

var _ io.Writer = (*selWriter)(nil)
