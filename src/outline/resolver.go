// RahVPN engine — encrypted DNS used by the Direct (ByeDPI) mode, the UDP DNS answers of the local SOCKS5
// server, and Shadowsocks server names. Every query is raced over several DNS-over-HTTPS resolvers from
// different operators (Google, Quad9, Cloudflare, AdGuard), addressed by IP so there is no plain DNS lookup to
// poison, and sent through the same dialer as the traffic (ByeDPI desync and/or NAT64).
// Copyright (C) RahVPN contributors. GPL-3.0 (see repository LICENSE).

package main

import (
	"context"
	"errors"
	"fmt"
	"net/netip"
	"strings"
	"sync"
	"time"

	"golang.getoutline.org/sdk/dns"
	"golang.getoutline.org/sdk/transport"
	"golang.org/x/net/dns/dnsmessage"
)

// dohServers: IPv4 only (with NAT64 they are reached through the gateway; an IPv6 resolver would expose the
// user's own IPv6). Several operators, because Cloudflare ranges are throttled in Iran (Nov 2026).
var dohServers = []struct{ addr, url string }{
	{"8.8.8.8:443", "https://8.8.8.8/dns-query"},
	{"9.9.9.9:443", "https://9.9.9.9/dns-query"},
	{"1.1.1.1:443", "https://1.1.1.1/dns-query"},
	{"94.140.14.14:443", "https://dns.adguard-dns.com/dns-query"},
	{"8.8.4.4:443", "https://8.8.4.4/dns-query"},
	{"149.112.112.112:443", "https://149.112.112.112/dns-query"},
}

// tcpDNSServers: plain DNS over TCP port 53, asked after the DoH resolvers (0.11.6 fix). Field test 2026-12-18 on an
// Iranian line: every DoH endpoint (Google, Cloudflare, Quad9, AdGuard, OpenDNS, NextDNS, Mullvad, … 33 tried, also by
// name with SNI) had its TLS handshake cut, directly and through ciadpi, so Direct failed with E110 and Hybrid with E118
// (both "dns …: context deadline exceeded") before a single strategy was tried. DNS over UDP 53 to a foreign resolver is
// answered by the ISP with the injected 10.10.34.x, but DNS over TCP 53 to 8.8.8.8 / 1.1.1.1 / 9.9.9.9 returned the
// real addresses in 0.15-1.1 s. Answers are checked by poisoned() like DoH answers, so a hijacked TCP 53 is not used.
var tcpDNSServers = []string{"8.8.8.8:53", "1.1.1.1:53", "9.9.9.9:53", "8.8.4.4:53"}

// raceResolver asks all resolvers at once (staggered by 150 ms) and returns the first good answer.
// A resolver that answered before is asked first next time.
type raceResolver struct {
	rs   []dns.Resolver
	mu   sync.Mutex
	best int
}

func newDoHResolver(d transport.StreamDialer) *raceResolver {
	r := &raceResolver{}
	for _, s := range dohServers {
		r.rs = append(r.rs, dns.NewHTTPSResolver(d, s.addr, s.url))
	}
	for _, a := range tcpDNSServers {
		r.rs = append(r.rs, dns.NewTCPResolver(d, a))
	}
	return r
}

func (r *raceResolver) Query(ctx context.Context, q dnsmessage.Question) (*dnsmessage.Message, error) {
	ctx, cancel := context.WithCancel(ctx)
	defer cancel()
	type res struct {
		i   int
		m   *dnsmessage.Message
		err error
	}
	r.mu.Lock()
	best := r.best
	r.mu.Unlock()
	order := []int{best}
	for i := range r.rs {
		if i != best {
			order = append(order, i)
		}
	}
	ch := make(chan res, len(order))
	for k, i := range order {
		go func(k, i int) {
			if k > 0 {
				select {
				case <-time.After(time.Duration(k) * 150 * time.Millisecond):
				case <-ctx.Done():
					ch <- res{i, nil, ctx.Err()}
					return
				}
			}
			m, err := r.rs[i].Query(ctx, q)
			if err == nil && m.RCode != dnsmessage.RCodeSuccess && m.RCode != dnsmessage.RCodeNameError {
				err = fmt.Errorf("rcode %v", m.RCode)
			}
			if err == nil && poisoned(m) {
				err = errors.New("poisoned answer (private address)")
			}
			ch <- res{i, m, err}
		}(k, i)
	}
	var lastErr error
	for range order {
		x := <-ch
		if x.err == nil {
			r.mu.Lock()
			r.best = x.i
			r.mu.Unlock()
			return x.m, nil
		}
		lastErr = x.err
	}
	return nil, lastErr
}

// poisoned: Iran's injected answers for blocked names are private addresses (10.10.34.x).
func poisoned(m *dnsmessage.Message) bool {
	for _, a := range m.Answers {
		if rr, ok := a.Body.(*dnsmessage.AResource); ok {
			ip := netip.AddrFrom4(rr.A)
			if ip.IsPrivate() || ip.IsLoopback() || ip.IsUnspecified() {
				return true
			}
		}
	}
	return false
}

// hostCache remembers A answers for a few minutes so every new connection does not wait for DoH.
type hostCache struct {
	r      dns.Resolver
	mu     sync.Mutex
	m      map[string]cacheEntry
	flight map[string]*lookupCall // 0.11.2: one DoH race per name at a time
}

type lookupCall struct {
	done chan struct{}
	ips  []netip.Addr
	err  error
}

type cacheEntry struct {
	ips []netip.Addr
	exp time.Time
}

func newHostCache(r dns.Resolver) *hostCache {
	return &hostCache{r: r, m: map[string]cacheEntry{}, flight: map[string]*lookupCall{}}
}

// lookup4 returns the IPv4 addresses of host (IPv4 only: with NAT64 they go through the gateway; without it
// Iranian mobile IPv6 is rarely the better path and IPv4 keeps DPI strategies consistent).
func (c *hostCache) lookup4(ctx context.Context, host string) ([]netip.Addr, error) {
	host = strings.TrimSuffix(strings.ToLower(host), ".")
	c.mu.Lock()
	e, ok := c.m[host]
	if ok && time.Now().Before(e.exp) {
		c.mu.Unlock()
		return e.ips, nil
	}
	// 0.11.2: concurrent lookups of the same name share one DoH race (a browser opens several connections to a site at
	// once; in hybrid mode each race is 6 resolvers × 2 routes, so a TUN-up burst multiplied into hundreds of DoH dials)
	if call, ok := c.flight[host]; ok {
		c.mu.Unlock()
		select {
		case <-call.done:
			return call.ips, call.err
		case <-ctx.Done():
			return nil, ctx.Err()
		}
	}
	call := &lookupCall{done: make(chan struct{})}
	c.flight[host] = call
	c.mu.Unlock()
	call.ips, call.err = c.query(ctx, host)
	c.mu.Lock()
	delete(c.flight, host)
	c.mu.Unlock()
	close(call.done)
	return call.ips, call.err
}

func (c *hostCache) query(ctx context.Context, host string) ([]netip.Addr, error) {
	q, err := dns.NewQuestion(host+".", dnsmessage.TypeA)
	if err != nil {
		return nil, err
	}
	qctx, cancel := context.WithTimeout(ctx, 8*time.Second)
	defer cancel()
	m, err := c.r.Query(qctx, *q)
	if err != nil {
		return nil, fmt.Errorf("dns %s: %w", host, err)
	}
	var ips []netip.Addr
	var ttl uint32 = 300
	for _, a := range m.Answers {
		if rr, ok := a.Body.(*dnsmessage.AResource); ok {
			ips = append(ips, netip.AddrFrom4(rr.A))
			if a.Header.TTL < ttl && a.Header.TTL >= 30 {
				ttl = a.Header.TTL
			}
		}
	}
	if len(ips) == 0 {
		return nil, fmt.Errorf("dns %s: no IPv4 address", host)
	}
	c.mu.Lock()
	c.m[host] = cacheEntry{ips, time.Now().Add(time.Duration(ttl) * time.Second)}
	c.mu.Unlock()
	return ips, nil
}
