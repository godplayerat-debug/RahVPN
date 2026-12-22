# SenPaiScanner (method ported)

RahVPN's clean Google edge scan (Hybrid mode's Google route; src/outline/google.go `senpaiProbe`, built into
`rah-outline.exe`) ports the Phase-1 probe method of **SenPaiScanner** by MatinSenPai —
https://github.com/MatinSenPai/SenPaiScanner — v1.1.1 (commit 2e5d5ee7f8ce0c480a3bace6d69b2d33155a7953, 2026-10-04),
licensed **MIT** (full text: SenPaiScanner-LICENSE.txt, "Copyright (c) 2026 SenPaiScanner"). No SenPaiScanner binary is
bundled; RahVPN itself is GPL-3.0.

Ported from internal/prober/prober.go and internal/result/result.go: 4 tries per IP; each try a fresh-connection HTTPS GET of
an identity URL with a 5 s budget split ¼ TCP / ½ TLS / ¼ answer; an idle-hold check after every successful try (a new TLS
connection held 1.5 s without data — Iranian DPI often resets it); 10-59 ms jitter between tries; healthy = at least 2
answers and loss below 50 %; ranked by average latency, then loss, then jitter (standard deviation of the successful tries).

Adapted for Google front ends: identity URL https://www.google.com/generate_204 (only a 204 counts; SenPaiScanner checks
Cloudflare's /cdn-cgi/trace colo), SNI www.google.com with the certificate verified, every connection through ByeDPI's TLS
desync (the Google route's anti-DPI) instead of SenPaiScanner's ClientHello fragmentation; a probe stops once healthy is
no longer reachable (same verdict, less time); healthy IPs are used as soon as they are measured.

Cloudflare clean IPs (SenPaiScanner's own target, 0.12.0-test): Hybrid mode's Cloudflare route (src/outline/cloudflare.go,
`cfTarget`) scans clean Cloudflare edge IPs with the same ported probe and SenPaiScanner's identity check — HTTPS GET
`/cdn-cgi/trace` (SNI www.cloudflare.com, one of SenPaiScanner's trace hosts, certificate verified), accepted only with a 2xx/3xx
answer whose body carries `colo=` — over random addresses of Cloudflare's published ranges (www.cloudflare.com/ips-v4, ips-v6),
through ByeDPI's desync; healthy IPs are ranked the same way and cached per network. Sites whose address lies in those ranges
are then sent to the best clean edge with their own SNI/Host; WARP takes over when the edge fails, and Direct (ByeDPI on the site's
own address) only when the edge and WARP both failed (0.12.0-cf). The same route is in Direct mode (the serverless branch only,
src/outline/cfroute.go): Cloudflare-hosted sites (a Cloudflare address, or a name whose DNS answer is one) go to the clean edge,
and Direct takes over when the edge fails.
0.12.0-cf stage 2: the same scan and route also run as a manual option («مسیر کلادفلر») in front of any manual method (WireGuard,
MASQUE, Psiphon, Outline, the NAT64/Psiphon branches of Direct, foreign exit): `rah-outline -mode cf` (src/outline/cfroute.go)
sends Cloudflare-hosted sites to the clean edge and everything else, and every edge failure, through the chosen method's tunnel.
