# HANDOFF — BPB-Warp-Scanner scan in the Windows app (0.12.0-test)

Branch `feature/bpb-scan` from `54d2e05` (= tag windows-v0.11.9). Not merged, not tagged, not released. Version label 0.12.0
(zip `RahVPN-0.12.0-test-Windows-x64.zip`).

## Why
User's request 2026-12-19: stop using our own scanners; use proven scanners tuned for Iran. Telemetry: top error E120 «no WARP
gateway answered» (detail `scan mode=turbo ip=ipv4 candidates=2079 ports=[443,500,1701,4500,4443,8443,8095] concurrency=20
per_probe=6s`): our scans sent no noise and measured a handshake/ping, not real delay. A year ago the user's best WARP endpoints
came from BPB-Warp-Scanner with its Iran settings.

## Source studied
- BPB-Warp-Scanner v1.1.1, commit `e03a4d6220cc924643c6262776077823cc371761` (2025-07-27, latest): main.go, network.go,
  core.go, warp.go, README, RELEASE.md. Ships Xray-core from `bia-pain-bache/Xray-core` (latest v25.5.16).
- BPB-Worker-Panel `9b2e33e` (src/settings/settings.ts defaults, src/cores/xray/outbounds.ts, docs warp/warp-pro).

## BPB settings applied (exact)
BPB has no separate «Iran preset» in code; its Iran path is the interactive choice **«Warp is totally blocked on my ISP» → noise
ON** + **«Use default noise»**, which the README says must equal BPB Panel's v2ray noise (Panel default `xrayUdpNoises`):
- UDP noise: type `rand`, packet `50-100` bytes, delay `1-5` ms, count `5` (5 noise entries), freedom outbound `udp-noise`,
  every WireGuard outbound `sockopt.dialerProxy = udp-noise`.
- Endpoints: random IP in 14 /24s (188.114.96-99, 162.159.192/193/195, 8.34.146, 8.39.214, 8.39.204, 8.6.112, 8.35.211,
  8.39.125, 8.47.69) × random port of 54 (500, 854 … 8886, incl. 1701, 2408, 4500); IPv4 mode.
- WARP: new registration per scan (POST api.cloudflareclient.com/v0a4005/reg, UA insomnia/8.6.1, type Android, model PC),
  reserved = client_id bytes, MTU 1280, keepAlive 5, address 172.16.0.2/32 + account v6/128.
- Real delay: HEAD http://www.gstatic.com/generate_204 through each endpoint, 2 s timeout, only 204 counts; endpoint i starts
  at i×100 ms, retry t at +t×200 ms.
- Retries from the network test (100 × HEAD http://www.google.com/generate_204, 5 at once): median ≥200 ms or loss ≥10 % or
  jitter ≥10 ms → 7; ≥100 ms / ≥5 % / ≥5 ms → 5; else 3 (unreachable → 3, BPB fallback).
- Rank: average latency of successes (loss shown, not ranked).
- Count: BPB Quick = 100 at «scan time» 30 s; 70 at 20 s; 40 at 10 s; BPB Normal = 1000 at «unlimited».
- Connection engine = what BPB Panel's «Warp Pro» Xray config does with endpoints: same registration, best 3 endpoints, same
  noise, `leastPing` balancer with observatory (BPB Panel best-ping interval default 30 s), DNS 1.1.1.1 (Panel warpRemoteDNS).
- Not applied: BPB Panel's MahsaNG/xray-knocker noise (`quic`, count 10-15, size 5-10, delay 1) and Amnezia (Jc 5, Jmin 50,
  Jmax 100) — they need other cores (Xray-knocker / AmneziaWG); our engine is Xray-core like the scanner.

Deviations: network test capped at 4 s (unfinished requests = lost); xray readiness polled (≤5 s) instead of a fixed 1 s sleep;
results cached per network (uplink adapter) for 7 days — a cached network connects with no scan.

## What changed
- `src/app/Rah/BpbWarp.cs` — pure port (constants, generation, network rule, registration body/parse, Xray scan + engine
  configs, scoring) + `BpbPlan` (which methods use it: `wg` and `hybrid-wg`; not NAT64, WARP+Psiphon, gool-classic, MASQUE).
- `src/app/Rah/BpbWarpScan.cs` — runtime (registration ∥ network test, one xray, real-delay tries, cache in
  `%LOCALAPPDATA%\RahVPN\bpb-warp\<uplink>.txt`, last registration fallback).
- `Engines.cs` — RaceAsync: `wg4` handshake scan replaced by BPB when `engines\xray.exe` exists (cached → instant; else
  background task). WireGuard candidates wait for it (`PrepareBpbAsync`, cap `BpbPlan.WaitMs`), then run **xray** with
  `id\<name>\xray-bpb.json` instead of aether. No BPB result → aether as before. xray not connected by `PeerFallbackSec` →
  aether own scan + BPB cache of the network forgotten. Cached BPB best also feeds gool-classic `--wiw-outer`. `xray` added to
  stray-engine cleanup. MainForm: route cut (E301 Route) on a BPB engine forgets the network's BPB cache.
- CI: fetch `bia-pain-bache/Xray-core v25.5.16 Xray-windows-amd64.zip` (zip sha256 `09d7a8b4…1621`, xray.exe `529cdb84…6712`),
  package `engines/xray.exe` + `xray.LICENSE-MPL-2.0.txt` + `BPB-Warp-Scanner.LICENSE-GPL-3.0.txt` + NOTICE; new steps:
  bpbtest + 20 mutants (net8+net48); `xray run -test` on generated configs with the real xray.exe; live BPB scan from the runner
  (informational, prints time vs 0.11.9 scan).
- `licenses/BPB-Warp-Scanner-LICENSE.txt`, `licenses/BPB-Warp-Scanner-NOTICE.md`, README credits. Version 0.12.0.

## Tests
`tools/bpbtest` (net8 + net48): BPB constants, generation, 3/5/7 rule incl. sorted-gap jitter, registration parse (interface
v6 not the peer endpoint v6), Xray configs, scoring/rank, plan, cache; runtime with a fake xray (loopback HTTP proxies; silent,
503 and 204 endpoints), fake registration API and fake generate_204: stagger 100/200 ms, 3 vs 5 tries, silent/503 dropped,
ranking by real delay, cache hit = no xray/no registration, fresh rescans, Forget, registration fallback, no xray. Wiring checks
on Engines.cs/MainForm.cs. `tools/bpbmutants.ps1`: 20 mutants, all killed locally (net8, Linux).

Live (sandbox, Linux arm64, real xray 25.5.16, outside Iran): 100 endpoints, 90 answered, best 29 ms, **13.7 s**; 0.11.9
handshake scan on the same line: 2.0 s (level 30, 50 endpoints) / 4.1 s (unlimited, 100). BPB is slower per scan (its
100 ms stagger + real HTTP through WireGuard) but measures what matters; repeat connects on the same network use the cache (0 s).
Generated configs pass `xray run -test`. Through the engine config: `warp=on`.

## State (2026-12-19 17:05 Tehran)
- Pushed: `76c5c52` (= local 8486072) on `feature/bpb-scan`. CI run **50492959472** started 16:5x (result not known when this
  was written; engine fetch incl. pinned xray passed). This doc commit is `[skip ci]`.
- Next step when CI is green: x64 zip `RahVPN-0.12.0-test-Windows-x64.zip` → PC `C:\RahVPN-test\0.12.0-bpb` (close running
  RahVPN first; at 17:0x the user's PC was running VPN-Engine-v8 + aether + sing-box + psiphon).

## Not done yet — plan for the next session (user widened scope 16:34: replace ALL scanners with proven ones)
Scans still our own in the Windows app:
1. **MASQUE** (`masque4`, `masque-nat64-*` in EndpointScan: TCP connect + TLS SNI www.cloudflare.com to 162.159.198.1/.2).
   Pick: **warpscout** (vernette/warpscout, MIT, Go, v0.19.0, 869★, active Dec 2026). It scans `masque` (QUIC) and `masque-h2`
   (TCP; whole 162.159.198.0/24 + 199.0/24 answer per its docs, ≥3 attempts each) with in-tunnel verification (`-P`), and has
   `find-sni -p masque-h2` to find an SNI that passes DPI. Plan: bundle `warpscout.exe` (windows_amd64 v0.19.0, pin sha256),
   `warpscout register` once into an id dir, `warpscout scan -p masque-h2 -P -json -no-report -table-off [-masque-sni X]`,
   parse `best`/`working` (schema/warpscout-v1.schema.json), feed best to aether `--masque --h2 --peer`; check whether aether
   needs the same SNI (it may not have an SNI flag → then run MASQUE through warpscout `socks`/usque instead). Sandbox test
   2026-12-19: masque-h2 0/70 passed data from the sandbox network (inconclusive; awg/wg not tried to completion).
2. **WireGuard over NAT64** (`wg-nat64-*`, handshake scan). Plan: same BPB method (Xray + noise + real delay) with endpoints
   embedded in each NAT64 /96 prefix (BpbWarp.Generate → ScanPlan.Embed), separate cache key per gateway.
3. **Cloudflare clean IPs**: the Windows app has no CF clean-IP scan of its own today (gool/mim use aether's internal scan).
   Candidates: SenPaiScanner (MatinSenPai, MIT, Go, 2.5k★, Iran-focused, Oct 2026), CFScanner (MortezaBashsiz, GPL-3,
   1.8k★, Iran-focused, Aug 2026), XIU2/CloudflareSpeedTest (GPL-3, 30.7k★, China-focused). Pick by evidence: SenPaiScanner
   first (Iran, MIT, newest) — read its source before deciding; needed only if a method gets a CF-IP input.
4. **Google edge clean IPs** (Hybrid, rah-outline `google.go` scanGoogle: TLS probe on sampled Google ranges). No well-known
   dedicated Google scanner found yet; plan: apply the chosen CF scanner's method (real HTTPS delay + speed) to Google ranges.
5. **NAT64 gateway selection** (rah-outline `nat64.go`): no known tool; keep, or rank by real delay like BPB.
6. aether's own fallback scans (`--scan turbo`) stay as last resort.

## Unverified
Not run in Iran; Windows build/GUI only via CI; real-app connect on BPB endpoints only as far as CI's GUI tests exercise
WireGuard; `hybrid-wg` on xray not field-tested; arm64 package uses the x64 xray.exe under emulation.
