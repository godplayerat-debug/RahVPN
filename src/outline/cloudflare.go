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

// cfTunnelOnlySuffixes (0.12.0-cf-leak, field report 2026-12-21 on 6fc87e2): hosts that never take the clean edge in front of a
// combined manual method, even when they are on Cloudflare. The edge is reached from the user's own (Iranian) address, so once the
// background scan finds a clean IP (~30-60 s after connect) every Cloudflare-hosted site sees that address: the IP-check pages showed
// «Irancell» and Cloudflare-hosted services that refuse Iranian addresses stopped opening, while the chosen method still worked.
// IP / identity checks and sanctioned services keep the method's foreign exit. sing-box sends the same list to the method before
// its Cloudflare rule (src/app/Rah/CfPlan.cs TunnelOnly; tools/cftest compares the two lists).
var cfTunnelOnlySuffixes = []string{
	// IP / leak checks
	"cloudflare.com", "one.one.one.one", "icanhazip.com", "ip.sb", "ipify.org", "ipinfo.io", "ipapi.co", "ip-api.com", "ipwho.is",
	"ifconfig.co", "ifconfig.me", "whatismyipaddress.com", "whatismyip.com", "whoer.net", "browserleaks.com", "ipleak.net",
	"dnsleaktest.com", "myip.com", "iplocation.net", "ip.me", "myip.wtf", "whatismyip.net", "showmyip.com", "iplocation.io",
	"ipaddress.my", "ip2location.com", "ipx.ac", "speedtest.net", "fast.com",
	// services that refuse Iranian addresses (sanctions / geo-blocks)
	"openai.com", "chatgpt.com", "oaistatic.com", "oaiusercontent.com", "sora.com", "claude.ai", "claude.com", "anthropic.com",
	"x.ai", "grok.com", "perplexity.ai", "character.ai", "poe.com", "mistral.ai", "huggingface.co", "midjourney.com",
	"canva.com", "gitlab.com", "docker.com", "docker.io", "digitalocean.com", "vercel.com", "netlify.com", "npmjs.com",
	"coinbase.com", "binance.com", "kraken.com", "bybit.com", "okx.com", "kucoin.com", "paypal.com", "stripe.com", "wise.com",
	"upwork.com", "fiverr.com", "freelancer.com", "discord.com", "discord.gg", "discordapp.com", "zoom.us", "notion.so", "figma.com",
}

// cfTunnelOnly: does this connection keep the chosen method's exit instead of the clean edge? A host of cfTunnelOnlySuffixes, or a
// plain-HTTP request for Cloudflare's own trace page (/cdn-cgi/trace on ANY Cloudflare-hosted site prints the client's address).
func cfTunnelOnly(host string, first []byte) bool {
	host = normHost(host)
	if _, err := netip.ParseAddr(host); err != nil && hasSuffix(host, cfTunnelOnlySuffixes) {
		return true
	}
	if httpMethod(first) != "" {
		// request line «METHOD PATH VERSION»: the path is the second field
		if f := strings.Fields(string(first)); len(f) >= 2 && strings.Contains(strings.ToLower(f[1]), "/cdn-cgi/trace") {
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
