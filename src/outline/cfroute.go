// RahVPN engine — the Cloudflare route outside hybrid mode (0.12.0-cf, user's decision 2026-12-21):
//
//   - Direct mode (-mode direct with -cf-cache, no NAT64): Cloudflare-hosted sites (a Cloudflare address, or a name whose DNS
//     answer is one) go to a clean Cloudflare edge IP through ByeDPI with the original SNI/Host; when the edge fails, the normal
//     Direct connection (ByeDPI on the site's own address) takes over. Serverless both ways.
//
// Same scan as hybrid's Cloudflare route (runCloudflareScan: SenPaiScanner's method, cached per network, ready at the first
// healthy IP). Copyright (C) RahVPN contributors. GPL-3.0 (see repository LICENSE).

package main

import (
	"context"
	"fmt"
	"net"
	"net/netip"

	"golang.getoutline.org/sdk/dns"
	"golang.getoutline.org/sdk/transport"
)

// socksIP dials ip:port through a SOCKS5 proxy.
func socksIP(addr string) func(ctx context.Context, ip netip.Addr, port string) (net.Conn, error) {
	up := &socksClient{addr: addr}
	return func(ctx context.Context, ip netip.Addr, port string) (net.Conn, error) {
		c, err := up.DialStream(ctx, net.JoinHostPort(ip.String(), port))
		if err != nil {
			return nil, err
		}
		return c.(net.Conn), nil
	}
}

func ipStreamDialer(f func(ctx context.Context, ip netip.Addr, port string) (net.Conn, error)) transport.StreamDialer {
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

// newCloudflareFront builds the front-mode engine: the pool-only Cloudflare route on the desync dialer dpi, and one fallback
// route (routeTunnel = the chosen method, or routeDirect in Direct mode). The scan is started by the caller.
func newCloudflareFront(dpi transport.StreamDialer, fbKind routeKind, fb func(ctx context.Context, ip netip.Addr, port string) (net.Conn, error),
	resolve func(ctx context.Context, host string) ([]netip.Addr, error)) (*hybrid, *googlePool) {
	cfPool := &googlePool{}
	cfr := &googleRoute{pool: cfPool, dpi: dpi, poolOnly: true}
	routes := map[routeKind]routeDialer{
		routeCloudflare: cfr.dial,
		fbKind: func(ctx context.Context, host string, ip netip.Addr, port string, n int) (net.Conn, error) {
			return fb(ctx, ip, port)
		},
	}
	h := newHybrid(routes, resolve)
	h.front = true
	h.cfpool = cfPool.Len
	return h, cfPool
}

// startDirectCloudflare adds the Cloudflare route to Direct mode (no NAT64): Cloudflare-hosted connections go to srv.cf (edge first,
// Direct on failure), the rest keep the Direct dialer. dpiAddr is ciadpi's address, res the Direct resolver (DoH through ByeDPI).
func startDirectCloudflare(ctx context.Context, srv *socksServer, dpiAddr string, res dns.Resolver, cacheFile string) *hybrid {
	dpi := &socksClient{addr: dpiAddr}
	hc := newHostCache(res)
	h, cfPool := newCloudflareFront(dpi, routeDirect, socksIP(dpiAddr), hc.lookup4)
	srv.cf = h
	go runCloudflareScan(ctx, dpi, cfPool, h, cacheFile)
	logf("direct: Cloudflare route on (clean Cloudflare edge IP + ByeDPI for Cloudflare-hosted sites, Direct when it fails; cache %s)", cacheFile)
	return h
}

// ciadpiAddr: ciadpi listens on the port after the engine's own (loopback only).
func ciadpiAddr(listen string) string {
	return fmt.Sprintf("127.0.0.1:%d", parsePortFromAddr(listen)+1)
}
