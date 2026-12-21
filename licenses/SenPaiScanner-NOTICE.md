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

Cloudflare clean IPs (SenPaiScanner's own target): reviewed 2026-12-19 and found sound, but the Windows app has no method that
takes a Cloudflare clean IP today, so it is not used for Cloudflare (see docs/HANDOFF-bpb-scan.md).

## Android (0.12.0 scanners)

The Android app's Hybrid mode runs the same `rah-outline` engine source (`lib/<abi>/librahoutline.so`, built in CI from the pinned
desktop commit 8c9792b = the 55ee3f3 engine + the SenPai Google scan 72345f5 + its CRLF test fix), so its Google route uses
the same ported method. This notice and SenPaiScanner-LICENSE.txt are in the APK under `assets/licenses/`.
