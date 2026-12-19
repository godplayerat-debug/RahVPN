// RahVPN engine — the Cloudflare route of hybrid mode (0.12.0-test, user's decision 2026-12-19): sites hosted on Cloudflare
// are reached serverless, like the Google route: the connection goes straight to a clean Cloudflare edge IP (found with
// SenPaiScanner's method in the background, cached per network) through ByeDPI's TLS desync, with the client's own
// ClientHello / Host header (the original SNI) — any Cloudflare edge serves every Cloudflare-hosted site by SNI. If it fails,
// the connection moves to WARP; it never falls back to a plain direct connection (a filtered answer), and sanctioned Google
// services stay WARP-only (they are decided before this route, hybrid.open).
//
// A site is "on Cloudflare" when the address it resolves to lies in Cloudflare's published ranges
// (https://www.cloudflare.com/ips-v4 and /ips-v6, pinned below as fetched 2026-12-19).
// Copyright (C) RahVPN contributors. GPL-3.0 (see repository LICENSE). The scan ports SenPaiScanner's method (MIT,
// licenses/SenPaiScanner-*).

package main

import (
	"fmt"
	"net/netip"
	"os"
	"strings"
)

// cloudflareRanges: https://www.cloudflare.com/ips-v4/ and https://www.cloudflare.com/ips-v6/ (2026-12-19).
var cloudflareRanges = []string{
	"173.245.48.0/20", "103.21.244.0/22", "103.22.200.0/22", "103.31.4.0/22", "141.101.64.0/18", "108.162.192.0/18",
	"190.93.240.0/20", "188.114.96.0/20", "197.234.240.0/22", "198.41.128.0/17", "162.158.0.0/15", "104.16.0.0/13",
	"104.24.0.0/14", "172.64.0.0/13", "131.0.72.0/22",
	"2400:cb00::/32", "2606:4700::/32", "2803:f800::/32", "2405:b500::/32", "2405:8100::/32", "2a06:98c0::/29", "2c0f:f248::/32",
}

var cloudflarePrefixes = func() []netip.Prefix {
	var ps []netip.Prefix
	for _, s := range cloudflareRanges {
		ps = append(ps, netip.MustParsePrefix(s))
	}
	return ps
}()

// isCloudflareIP: is ip one of Cloudflare's published addresses?
func isCloudflareIP(ip netip.Addr) bool {
	if !ip.IsValid() {
		return false
	}
	ip = ip.Unmap()
	for _, p := range cloudflarePrefixes {
		if p.Contains(ip) {
			return true
		}
	}
	return false
}

// cloudflareWebPort: the edge IPs are used for the web ports only (like the Google route).
func cloudflareWebPort(port string) bool { return port == "443" || port == "80" }

// cfTarget is SenPaiScanner's identity check of a Cloudflare edge (prober.probeTrace): GET /cdn-cgi/trace, a 2xx/3xx answer
// whose body carries the edge's colo. SNI www.cloudflare.com (one of SenPai's trace hosts) with the certificate verified.
var cfTarget = edgeTarget{host: "www.cloudflare.com", path: "/cdn-cgi/trace", body: true, ok: func(line string, body []byte) bool {
	f := strings.Fields(line)
	if len(f) < 2 || !strings.HasPrefix(f[0], "HTTP/") || len(f[1]) != 3 || f[1][0] < '2' || f[1][0] > '3' {
		return false
	}
	return strings.Contains(string(body), "colo=")
}}

// cloudflareScanSize: clean Cloudflare IPs to keep, probes at once, random samples of the ranges (background scan; the
// Google scan runs at the same time through the same ByeDPI, so this one is lighter).
const (
	cfKeep    = 8
	cfConc    = 8
	cfSamples = 48
)

func printCloudflareRanges() {
	for _, s := range cloudflareRanges {
		fmt.Fprintln(os.Stdout, s)
	}
}
