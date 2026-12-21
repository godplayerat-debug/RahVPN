// RahVPN Outline engine — NAT64 base dialer.
// Copyright (C) RahVPN contributors. GPL-3.0 (see repository LICENSE).
//
// The base dialer every Outline SDK strategy (DNS-over-HTTPS/TLS resolvers, TLS fragmentation, TCP split)
// is built on. When NAT64 is active, an IPv4 destination a.b.c.d is reached at <prefix>::a.b.c.d over the
// device's own IPv6, so the destination sees the public NAT64 gateway's IPv4 address (outside Iran) instead
// of the user's address. Native IPv6 destinations are refused, so Happy Eyeballs falls back to IPv4 and the
// real IPv6 address of the user never reaches a destination.

package main

import (
	"context"
	"errors"
	"fmt"
	"net"
	"net/netip"
	"sort"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"golang.getoutline.org/sdk/transport"
)

var errNativeIPv6 = errors.New("nat64: native IPv6 destination refused (the IP would not change)")

// gateway is one public NAT64 service: a /96 prefix.
type gateway struct {
	Name   string
	Prefix netip.Addr // only the first 12 bytes are used
	RTT    time.Duration
}

// synth returns <prefix>::a.b.c.d (RFC 6052, /96).
func (g gateway) synth(v4 netip.Addr) netip.Addr {
	p := g.Prefix.As16()
	a := v4.As4()
	copy(p[12:], a[:])
	return netip.AddrFrom16(p)
}

// parseGateways parses "de=2a01:4f8:c2c:123f:64::,fi=…" (the app passes its own NAT64 prefix book).
func parseGateways(s string) ([]gateway, error) {
	var out []gateway
	for _, part := range strings.Split(s, ",") {
		part = strings.TrimSpace(part)
		if part == "" {
			continue
		}
		name, pre, ok := strings.Cut(part, "=")
		if !ok {
			pre, name = part, part
		}
		a, err := netip.ParseAddr(strings.TrimSpace(pre))
		if err != nil || !a.Is6() || a.Is4In6() {
			return nil, fmt.Errorf("bad NAT64 prefix %q", pre)
		}
		out = append(out, gateway{Name: strings.TrimSpace(name), Prefix: a})
	}
	if len(out) == 0 {
		return nil, errors.New("no NAT64 prefix")
	}
	return out, nil
}

// probeGateways measures every gateway (TCP to well-known IPv4 HTTPS endpoints through it) and returns the
// working ones, fastest first.
func probeGateways(ctx context.Context, gws []gateway, timeout time.Duration) []gateway {
	targets := []netip.Addr{netip.MustParseAddr("1.1.1.1"), netip.MustParseAddr("8.8.8.8"), netip.MustParseAddr("9.9.9.9")}
	var mu sync.Mutex
	var ok []gateway
	var wg sync.WaitGroup
	for _, g := range gws {
		wg.Add(1)
		go func(g gateway) {
			defer wg.Done()
			best := time.Duration(0)
			for _, t := range targets {
				c, cancel := context.WithTimeout(ctx, timeout)
				start := time.Now()
				var d net.Dialer
				conn, err := d.DialContext(c, "tcp6", netip.AddrPortFrom(g.synth(t), 443).String())
				cancel()
				if err != nil {
					logf("nat64 probe %s via %s: %v", g.Name, t, err)
					continue
				}
				conn.Close()
				rtt := time.Since(start)
				if best == 0 || rtt < best {
					best = rtt
				}
			}
			if best > 0 {
				g.RTT = best
				mu.Lock()
				ok = append(ok, g)
				mu.Unlock()
			}
		}(g)
	}
	wg.Wait()
	sort.Slice(ok, func(i, j int) bool { return ok[i].RTT < ok[j].RTT })
	return ok
}

// gwCountry is the country of a gateway name the app passes: "level66-de" → de, "nat64net-uk2" → uk, "de2" → de.
func gwCountry(name string) string {
	s := strings.ToLower(name)
	if i := strings.LastIndex(s, "-"); i >= 0 {
		s = s[i+1:]
	}
	return strings.TrimRight(s, "0123456789")
}

// preferCountry (0.12.0-nat64gw, the app's «دروازهٔ NAT64»): the working gateways with the chosen country's first (fastest first among
// them), the others after them as the Auto fallback. honoured=false when none of the chosen country answered (the caller logs it: the
// engine then runs on Auto, the fastest other gateway). Empty country = Auto: the list as probed (fastest first).
func preferCountry(ok []gateway, country string) ([]gateway, bool) {
	if country == "" {
		return ok, true
	}
	var mine, rest []gateway
	for _, g := range ok {
		if gwCountry(g.Name) == country {
			mine = append(mine, g)
		} else {
			rest = append(rest, g)
		}
	}
	return append(mine, rest...), len(mine) > 0
}

// nat64Dialer is a transport.StreamDialer that reaches IPv4 destinations through NAT64 gateways
// (the fastest first, the next one when it fails).
type nat64Dialer struct {
	gws     []gateway
	cur     atomic.Int32
	network string // "tcp6" (default); tests use "tcp" with the IPv4-mapped prefix
	country string // 0.12.0-nat64gw: chosen country ("" = Auto); a switch away from it is logged as the Auto fallback
}

// fellBack: a country was chosen and the active gateway is of another country (Auto fallback); stats n64fb=1.
func (d *nat64Dialer) fellBack() bool {
	return d.country != "" && gwCountry(d.Active()) != d.country
}

// switchNote is the log line of a gateway switch (plain about leaving the chosen country).
func (d *nat64Dialer) switchNote(g gateway) string {
	if d.country != "" && gwCountry(g.Name) != d.country {
		return fmt.Sprintf("nat64: switched to gateway %s — the chosen country %s failed, Auto fallback (fastest other gateway)", g.Name, d.country)
	}
	return "nat64: switched to gateway " + g.Name
}

var _ transport.StreamDialer = (*nat64Dialer)(nil)

func (d *nat64Dialer) Active() string { return d.gws[int(d.cur.Load())%len(d.gws)].Name }

func (d *nat64Dialer) DialStream(ctx context.Context, raddr string) (transport.StreamConn, error) {
	host, port, err := net.SplitHostPort(raddr)
	if err != nil {
		return nil, err
	}
	ip, err := netip.ParseAddr(host)
	if err != nil {
		// Strategies always resolve first (DoH/DoT); a bare name here would need the system resolver.
		return nil, fmt.Errorf("nat64: %q is not an IP address", host)
	}
	ip = ip.Unmap()
	if !ip.Is4() {
		return nil, errNativeIPv6
	}
	if ip.IsPrivate() || ip.IsLoopback() || ip.IsUnspecified() {
		return nil, fmt.Errorf("nat64: refusing non-public %v", ip)
	}
	start := int(d.cur.Load())
	var lastErr error
	for i := 0; i < len(d.gws); i++ {
		k := (start + i) % len(d.gws)
		g := d.gws[k]
		var nd net.Dialer
		c, cancel := context.WithTimeout(ctx, 8*time.Second)
		network := d.network
		if network == "" {
			network = "tcp6"
		}
		conn, err := nd.DialContext(c, network, net.JoinHostPort(g.synth(ip).String(), port))
		cancel()
		if err == nil {
			if k != start {
				d.cur.Store(int32(k))
				logf("%s", d.switchNote(g))
			}
			return conn.(*net.TCPConn), nil
		}
		lastErr = err
		if ctx.Err() != nil {
			break
		}
	}
	return nil, lastErr
}
