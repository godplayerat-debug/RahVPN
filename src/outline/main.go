// RahVPN Outline engine (rah-outline): a local SOCKS5 proxy built on Jigsaw's Outline SDK smart dialer
// (golang.getoutline.org/sdk, Apache-2.0). It races encrypted DNS resolvers and TLS ClientHello strategies
// (record fragmentation, TCP split/disorder) and, when the device has IPv6, reaches every IPv4 destination
// through a public NAT64 gateway so the destination sees the gateway's (foreign) IP.
//
// Copyright (C) RahVPN contributors. GPL-3.0 (see repository LICENSE). Outline SDK parts: Apache-2.0.
//
// Status lines on stdout (read by the app's log): RAH_MODE, RAH_NAT64_DOWN, RAH_READY, RAH_NO_STRATEGY.
// Exit codes: 2 no strategy found, 3 NAT64 required but no gateway reachable, 4 listen failed, 5 bad arguments.
package main

import (
	"context"
	_ "embed"
	"flag"
	"fmt"
	"io"
	"os"
	"os/signal"
	"strings"
	"sync"
	"sync/atomic"
	"syscall"
	"time"

	"github.com/goccy/go-yaml"
	"github.com/godplayerat-debug/RahVPN/src/outline/third_party/smart"
	"golang.getoutline.org/sdk/transport"
	"golang.getoutline.org/sdk/x/configurl"
)

//go:embed strategy.yaml
var defaultStrategy []byte

var version = "dev"

func logf(format string, a ...any) {
	fmt.Fprintf(os.Stdout, time.Now().Format("15:04:05.000 ")+format+"\n", a...)
}

// engine state shown by the stats endpoint (SOCKS CONNECT to rah-stats.invalid:1).
type state struct {
	ready    atomic.Bool
	mode     atomic.Value // "nat64" | "direct"
	gw       func() string
	selected atomic.Value // "dns=… tls=…"
	conns    atomic.Int64
	dialer   atomic.Value // transport.StreamDialer
	nat64    bool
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
	return fmt.Sprintf("ready=%d mode=%s gw=%s conns=%d %s\n", r, mode, gw, s.conns.Load(), sel)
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
	listen := flag.String("listen", "127.0.0.1:10840", "local SOCKS5 address")
	nat64Flag := flag.String("nat64", "", "NAT64 /96 prefixes name=prefix,… (empty: no NAT64)")
	fallbackDirect := flag.Bool("nat64-fallback-direct", true, "run the strategies directly when no NAT64 gateway answers")
	noSystemDNS := flag.Bool("no-system-dns", false, "never use the system resolver (Android static binary)")
	testDomains := flag.String("test", "www.youtube.com,www.bbc.com", "comma-separated test domains (TLS on 443) a strategy must reach")
	testDomains2 := flag.String("test2", "www.youtube.com", "second, smaller test set if the first finds nothing")
	strategyFile := flag.String("strategy", "", "strategy YAML (default: the embedded Iran-tuned config)")
	cacheFile := flag.String("cache", "", "file that remembers the winning strategy")
	findTimeout := flag.Duration("find-timeout", 75*time.Second, "time limit for the strategy search")
	showVersion := flag.Bool("version", false, "print version")
	flag.Parse()
	if *showVersion {
		fmt.Println("rah-outline", version)
		return
	}

	cfg := defaultStrategy
	if *strategyFile != "" {
		b, err := os.ReadFile(*strategyFile)
		if err != nil {
			logf("cannot read strategy: %v", err)
			os.Exit(5)
		}
		cfg = b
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
	logf("rah-outline %s listening on %s (SOCKS5)", version, *listen)

	// Base dialer: NAT64 when requested and a gateway answers, else plain TCP.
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
			d := &nat64Dialer{gws: ok}
			base, st.nat64, st.gw = d, true, d.Active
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

	if st.nat64 || *noSystemDNS {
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
	sw := &selWriter{}
	fc := smart.NewFinderConfig().SetConfigURLRegistry(registry).SetLogWriter(sw).SetTestTimeout(6 * time.Second)
	if *cacheFile != "" {
		// one cache per path type: a strategy that works through NAT64 says nothing about the direct path
		mode, _ := st.mode.Load().(string)
		if c, err := newFileCache(*cacheFile + "." + mode); err == nil {
			fc.SetCache(c)
		} else {
			logf("cache disabled: %v", err)
		}
	}
	finder, err := fc.New()
	if err != nil {
		logf("finder: %v", err)
		os.Exit(5)
	}

	findCtx, cancel := context.WithTimeout(ctx, *findTimeout)
	var dialer transport.StreamDialer
	for _, set := range []string{*testDomains, *testDomains2} {
		domains := splitList(set)
		if len(domains) == 0 {
			continue
		}
		logf("searching strategies (test: %s)", strings.Join(domains, ", "))
		dialer, err = finder.NewDialer(findCtx, domains, cfg)
		if err == nil || findCtx.Err() != nil {
			break
		}
		logf("no strategy for %s: %v", strings.Join(domains, ", "), err)
	}
	cancel()
	if dialer == nil {
		if ctx.Err() != nil {
			return
		}
		logf("RAH_NO_STRATEGY %v", err)
		os.Exit(2)
	}
	sw.mu.Lock()
	st.selected.Store(fmt.Sprintf("dns=%q tls=%q", sw.dns, sw.tls))
	sw.mu.Unlock()
	st.dialer.Store(dialer)
	srv.initDNS(dialer)
	st.ready.Store(true)
	logf("RAH_READY %s", strings.TrimSpace(st.line()))
	<-ctx.Done()
	logf("stopping")
	srv.close()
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
