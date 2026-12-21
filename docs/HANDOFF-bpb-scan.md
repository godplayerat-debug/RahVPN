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

## State (2026-12-19 ~20:10 Tehran)
- `650c1f7` (MASQUE on warpscout + net48 fake-xray fix): CI **50505757051 green** (all 8 jobs). Earlier run 50504547957 on
  `c7bede9` failed only unit-race: bpbtest `run-best-is-fastest` / `run-ranked-by-real-delay` on net48 (thread-pool start-up
  delaying the fake xray) — fixed by 650c1f7 (test harness only).
- Test zip from 650c1f7: `RahVPN-0.12.0-test-Windows-x64.zip` (70,047,013 B, sha256 `5561405406b4eb66…c5f5c`, one top folder
  `RahVPN-0.12.0-test/`) is on the PC in `C:\RahVPN-test\0.12.0-bpb` (extracted, sha256 checked on the PC; the folder's older
  zip moved to `_prev-1949`). PC: .NET SDK 8.0.428 unpacked to `%LOCALAPPDATA%\Microsoft\dotnet` (5140/5140 files, zip sha512 =
  Microsoft's), on the user PATH, `dotnet --version` = 8.0.428.
- `a97d4e6`: WireGuard over NAT64 on BPB (plan item 2, below). CI 50510595499.
- `72345f5`: Google edge scan with SenPaiScanner's method (plan item 4, below). CI pending when written.
- Sandbox: no `git push` credentials — push with /workspace/work/ghpush4.py (Git Data API, keeps author; then
  `git fetch && git reset --soft origin/feature/bpb-scan`). Local test tools: /tmp/dotnet (SDK 8.0.428 arm64), /tmp/go (1.26.12);
  mutant runners /workspace/work/bpbtools/mut.py (C# *mutants.ps1) and gomut.py (hybridmutants.ps1).

## Scanner plan — status
1. **MASQUE** → warpscout v0.19.0 — DONE (`c7bede9`).
2. **WireGuard over NAT64** → BPB method — DONE (`a97d4e6`): `BpbWarpScan.RunNat64Async`: BPB endpoint space embedded in each
   gateway's /96 (`BpbWarp.GenerateNat64`), interleaved over the gateways, one xray (ports 33080+), same registration/noise/
   real delay/ranking; BPB's count shared between gateways (33 each at 30 s); cache per network + gateway; skipped without
   IPv6. Engines: `wg-nat64-<cc>` and `hybrid-wg-nat64-<cc>` wait for their gateway and run xray (best 3); fallback/route cut
   forget only that gateway. Tests: bpbtest (+NAT64 checks, fake-xray runtime) and 12 more mutants (32). Real xray `run -test`
   on the NAT64 configs (local arm64 xray 25.5.16: OK; CI step writes them too). Not live-tested: no IPv6 in sandbox/CI.
3. **Cloudflare clean IPs** → SenPaiScanner method — Hybrid route DONE (`cc232b5`), Direct + last-resort fallback on
   `feature/cf-route` (see «Cloudflare route» below). Original note: SenPaiScanner v1.1.1 (MIT, commit 2e5d5ee) read: method sound (real HTTPS /cdn-cgi/trace with
   colo, 4 tries, idle-hold DPI-RST check, anti-DPI fragmentation, health ≥2 ok & loss <50 %, rank avg/loss/jitter).
   **Not adopted for Cloudflare**: no Windows method takes a CF clean IP (gool/mim/WARP use WARP endpoints; MASQUE uses
   warpscout). A use would be a new "Cloudflare route" in Hybrid/Direct (CF-fronted sites via a clean CF edge + ByeDPI,
   serverless like the Google route) — needs the user's decision.
4. **Google edge IPs (Hybrid)** → SenPaiScanner's method on Google ranges — DONE (`72345f5`): `senpaiProbe` in
   src/outline/google.go (GET https://www.google.com/generate_204, 204 only, cert verified, idle hold 1.5 s, 4 tries, ByeDPI
   desync); healthy IPs join the pool as soon as measured, hybrid ready at the first one. Tests google_senpai_test.go +
   14 mutants (hybridmutants 50, all killed locally). Licence + NOTICE shipped in engines/.
5. **NAT64 gateway selection** (rah-outline nat64.go): unchanged (no known tool).
6. aether's own fallback scans stay as last resort.

## Unverified
Not run in Iran; Windows build/GUI only via CI; real-app connect on BPB endpoints only as far as CI's GUI tests exercise
WireGuard; `hybrid-wg` on xray not field-tested; arm64 package uses the x64 xray.exe under emulation.

## Stability + engine-down rule (2026-12-20, user request)
- Rule: when the method's engine dies (E303) or stalls (E301 → LinkHealth RestartEngine), the TUN and its routes come down **at once**
  (normal internet works), the engine is restarted **outside** the tunnel, data must pass through its own SOCKS (polled up to
  max(15 s, LinkHealth.RestartGap) per try, 2 tries, backoff 2 s), only then the TUN comes back and data must pass through it (≤ 8 s).
  Any failure → TUN stays down → fresh race (auto-reconnect cap) or clean disconnect. Never a TUN without a working engine.
  Cap: 3 recoveries per rolling 5 min (waits 0 / 3 / 10 s, always *after* the TUN is down); past the cap the TUN still comes down.
- `src/app/Rah/EngineRecovery.cs` (pure, steps injected: `EngineRecovery` + `RecoveryBudget`). Engines.cs `Tunnel`: `StopTunForRecovery`,
  `RestartEngineOutside`, `EngineSocksPassesAsync`, `StartTunForRecovery` (same irDirect/split config), `TunPassesAsync`; old in-place
  `RestartEngine` (TUN kept up) removed. MainForm: `RecoverEngine` runs EngineRecovery for both death and stall (no `engineRespawns`);
  `TeardownAsync` cancels a running recovery (`recCts`) and waits for it (≤ 15 s) before tearing the tunnel down.
- «Connected» only after an in-tunnel data check: TunGate `KeepLast`/`KeptWithoutData` and `Tunnel.StartedWithoutData` removed (the last
  candidate without data is torn down → E203, normal internet); TunReady shows «tunnel up, checking data…» as Connecting/Reconnecting;
  new `TunGate.OnConnected` after PostVerify; after a recovery `State.On` only on `Recovered`.
- Tests: tools/racetest (TunGate connected-after-check + KeepLast REPRO, 14 EngineRecovery checks with fake steps, 7 wiring checks);
  tools/racemutants.ps1 +17 mutants (recovery-*, keep-last-without-data, connected-before-data-check; `last-candidate-torn-down` retired,
  `connected-only-after-data-test` renamed `tun-up-ui-missing`) — all 63 killed locally (net8, Linux). stabtest wiring string updated.
  guitest: engine kill (aether/xray/rah-outline/psiphon/ciadpi) → `ENGINE_KILL routes_gone_after=…` (RahVPN routes + adapter gone ≤ 12 s,
  direct internet works) and `BREAK_TEST engine_killed … recovered=` (TUN back, «متصل»); guitest stays informational in CI.

## MTU / buffer / UDP / DNS / keepalive review (2026-12-20, live errors 24 h)
Windows 24 h: E312 199, E301 172, E404 158, E313 99, E311 62, E203 60, E110 59, E120 53, E302 46 (0.12.0w: E404 84, E301 55, E312 50,
E203 31, E313 29, E120 12, E110 9). The public endpoint gives only the 40 newest rows (no per-engine split for E120/E110), so no
setting was changed without evidence:
- E301/E312 (stalls): addressed by the engine-down rule above (the PC no longer sits in a dead TUN while the engine restarts).
- MTU: TUN 9000 (sing-box default, system stack; TCP is re-originated, so the TUN MTU never reaches the wire); WireGuard inner MTU 1280
  (BPB/xray, aether) — WG-over-NAT64 outer packet = 1280+32+8+40 = 1360 B, fits a 1400 path. No change.
- UDP: Psiphon (TCP-only) rejects UDP at once (0.11.6); xray SOCKS inbound has udp:true; hybrid rejects QUIC 443. No change.
- DNS: system DNS via the engine (dns-remote), engine processes use the network DNS (PickEngineDns), ipv4_only + v6 reject. No change.
- Keepalive: BPB/xray WG keepAlive 5 (BPB value), aether WG stale 8 s / reconnect 1 s, MASQUE H2 keepalive 5/8 s. No change.
- E120 / E110 are scan/strategy failures (no WARP gateway / no Direct strategy), not tunnel settings; 0.12.0's BPB scan already cut E120
  (65 on 0.11.9a/38 on 0.11.9w → 12 on 0.12.0w). Next step needs per-engine details for E110/E120 (worker `recent` is capped at 40).

## E203 after TUN up (branch feature/e203-datacheck, 2026-12-20)
- PC log (0.12.0+40d2f49/29536b2, 11:12–11:49 Tehran): every method (wg, wg-psiphon, psiphon, psiphon-nl, masque-nat64-fi, wg-nat64-fi) passed its
  own SOCKS test in 0.4–1.8 s, then the in-tunnel check ran **one round** in the fixed 8 s window; system DNS through the tunnel (sing-box DoH
  1.1.1.1 via the engine, 10 s exchange timeout) had not answered → E203 «…VPN/پروکسی دیگر را ببندید». BPB's network test on the same line:
  loss 65–96 %, median 140 ms–3.3 s. Before 11:09 (E305 Wi-Fi drop) the same check passed in 2–3 s. The first post-reboot failure (11:47) ran
  with no other VPN process (MLM VPN started 11:48:42); it reused the BPB NAT64 endpoints cached on disk for the network.
- Fix: `PostTun` (TunGate.cs): window = max(type floor, 3 × own SOCKS-test time + 4 s), 12 s base (above sing-box's 10 s DNS timeout), Outline/
  Direct engine and Hybrid 15 s, anything over Psiphon 20 s, cap 20 s; recovery's in-tunnel check gets the same type floor. E203 detail starts
  with the cause: timeout / no TUN = «not a sign of another VPN/proxy»; only a leak verdict (exit criterion) says to close another VPN/proxy.
  A method whose TUN came up but failed the data check: its scanned endpoints for the network are forgotten on disk (BPB, BPB-NAT64,
  warpscout, scan-cache.txt; before only the in-memory FreshScan flag) and, with alternatives, it sits out 10 min (RouteCuts).
- Tests: racetest e203 block (window, floors, REPRO slow Psiphon, scaling through the gate, cap, demotion hook, AnyTunUp, hints, wiring);
  racemutants.ps1 +25 e203 mutants (incl. Engines.cs wiring mutants via rah-src-override.txt read by racetest ReadSrc); `long-post-tun-window`
  retired (equivalent). All race mutants killed locally (net8, Linux arm64).
- Seen on the PC, not changed: system proxy 127.0.0.1:20809 = MLM VPN's own xray.exe; sing-box's process_name rule «xray.exe → direct» also
  matches that foreign xray.exe (its traffic bypasses RahVPN's TUN) — worth a process_path rule later.

## Engine-kill gate 5.47 s (CI 50607132190, 20467c7) — E203c
- Not caused by d0d9c84/20467c7: the recovery path is identical to 40d2f49 (pass, 4.32 s). Both runs paid the RecoveryBudget's 3 s wait,
  because the GUI test's engine kill is the third recovery of that connection (two dead-tunnel stall repairs ~60 s apart before it). The
  only difference was the method: 40d2f49 won with gool-classic (SOCKS 0.6 s, TUN 0.3 s), 20467c7 with masque (SOCKS 1.3 s, TUN 0.5 s).
- Fix: the 0/0/3 s budget wait is a crash-loop guard, so it now applies only when the previous recovery was < `RecoveryBudget.QuietSec`
  (60 s) ago. A kill after a healthy spell restarts at once (CI case: 96 s after the last repair). Cap unchanged (3 per 5 min).
- Tests: racetest e203c block (REPRO 0/60/156 s → no wait, RunAsync without any budget wait; loop 50/59 s → still 3 s);
  racemutants +4 (wait-without-quiet, quiet-from-first, quiet-too-long 120, quiet-too-short 30), `recovery-no-backoff` pattern updated.

## Cloudflare route (branch feature/cf-route from a1af179, 2026-12-21, user decision)
Serverless route for Cloudflare-fronted sites: a site whose address lies in Cloudflare's published ranges (ips-v4/ips-v6, pinned in
src/outline/cloudflare.go; 15 v4 + 7 v6) — or, in Direct mode, a name whose DNS answer does — on TCP 443/80 goes to the best clean
Cloudflare edge IP with the client's own ClientHello/Host (original SNI), through ByeDPI's TLS desync. No server, no NAT64, no Psiphon.
Scan = SenPaiScanner v1.1.1's Phase-1 method (already in `senpaiProbeFor` + `cfTarget`): HTTPS GET /cdn-cgi/trace (SNI www.cloudflare.com,
cert verified, 2xx/3xx with `colo=`), 4 tries, idle-hold 1.5 s DPI-RST check, through ByeDPI desync, healthy = ≥2 answers and loss < 50 %,
ranked avg → loss → jitter; random samples of the ranges + the network's cached IPs; each healthy IP joins the pool the moment it is
measured (the route is usable at the first one; the network's cache makes it usable at once), result cached per network (uplink).
Never waits the engine's readiness; nothing found → normal path, rescan every 2 min.

- Hybrid (was already in `cc232b5`, not recorded here before): edge first, WARP after the 3 s grace / at once on an edge failure, a service
  that lost to WARP is remembered on WARP for the session. **New (stage 1):** when the edge AND WARP both fail, Direct (ByeDPI on the site's
  own address — what the site had before the route) is the last resort, so the route never breaks a site; Direct never joins while WARP
  answers, a block page/reset is still no answer, the last-resort win is not remembered (`cfdirect=` in the stats line).
- Direct mode (**new**, stage 1): only the truly serverless branch `direct-pure` (app passes `-cf-cache "<id>\direct-pure\cf-<net>.txt"`;
  engine enables it only with `-cf-cache`, without NAT64 and with a desync strategy). socks.go sends a CONNECT to `srv.cf` when
  `wantsCloudflare` (Cloudflare address, or the DoH answer of the name is one; web port; clean IP ready; not Google/sanctioned hosts);
  everything else keeps the Direct dialer. Edge fails/silent → Direct (ByeDPI on the real address) after the grace / at once.
  direct-nat64 / direct-psiphon (not Direct) get no Cloudflare route.
- Code: src/outline/hybrid.go (`cfFallback`, `cloudflare`, `openFront`, `wantsCloudflare`, `routeTunnel`), src/outline/cfroute.go
  (`newCloudflareFront`, `startDirectCloudflare`), socks.go, main.go; src/app/Rah/Engines.cs (direct-pure `-cf-cache`).
- Tests: src/outline/cloudflare_test.go — TestHybridCloudflareLastResortDirect, TestHybridCloudflareDirectMode, TestHybridCloudflareModesWiring
  (+ existing CF tests adapted: the old «both down → no Direct» assertion is now the last-resort test). tools/hybridmutants.ps1: CF mutants
  re-pointed to the new code, +16 new (last resort ×3, Direct mode ×13 incl. app/engine wiring); all killed locally (Linux arm64, Go 1.26.12).
- Licence: SenPaiScanner NOTICE extended (Direct mode, last resort).

### Stage 2 — manual combination (user request 2026-12-21) — DONE on the branch, not released
Goal: «مسیر کلادفلر» as a MANUAL option for every manual mode (WireGuard, MASQUE, Psiphon, Outline, Direct NAT64/Psiphon branches, foreign exit):
Cloudflare ranges (TCP 80/443) → clean CF edge + ByeDPI, everything else and every edge failure → the chosen method's tunnel. Auto unchanged;
Hybrid / serverless Direct keep their built-in route; a combined method is never labelled «مستقیم».
- Engine: `rah-outline -mode cf -cf-fallback 127.0.0.1:<method SOCKS> -ciadpi … -cf-cache …` (cfroute.go `runCloudflareFront`, front engine
  `newCloudflareFront` with `routeTunnel`; ready at once, scan in background; names resolved by DoH through the tunnel; never Direct; exit 5
  without -cf-fallback; `frontStrategy`: "dns"/empty → "auto", the edge always gets the desync). Sanctioned services and Google hosts never
  go to the edge (they keep the method's exit).
- App: src/app/Rah/CfPlan.cs — FrontPort 10880 (+ciadpi 10881), Ranges = engine list, Offered/Key/Combined, `Runs` (+ not in split
  «only these through the tunnel»), `BuiltIn` (Direct exit «direct»), `FrontStep` (None/Start/Keep/Restart/Stop), `ConfigPort`, `FrontDead`,
  `Title(title, combined)` («… + مسیر کلادفلر», «مستقیم» never kept), FrontArgs, UpLine. Methods.CfRoutes + RouteKeys `cf.<mode>` (default off,
  methods.txt). SingBoxConfig.Build(cfPort): outbound `cf` + ip_cidr rule TCP 80/443 → cf after app/split/Iran rules; none in only-mode.
- Engines.cs Tunnel: `connMode` (ConnectAsync); StartTunAsync → `EnsureFrontAsync` (front Proc `cf-front`, logs\cf-front.log, id\cf-front\
  for its ByeDPI memory + clean IPs per network; waits ≤ 4 s for its SOCKS; a front that does not come up → the method alone, logged) before
  sing-box, `cfPort: CfPlan.ConfigPort(cfUp)`, `c.CfFront` → Candidate.Title; restart when TunGate moves to the next method or the front died;
  ProcessHealth: dead front = Err.EngineDied → engine recovery (StartTunForRecovery brings the front back); Dispose stops it (Ctrl+C, parallel).
- MainForm: row «مسیر کلادفلر» (combo خاموش/روشن + hint) for every manual mode after the method's own options; hidden in Auto/Hybrid; in
  Direct with exit «مستقیم (بدون سرور)» the hint says it is built in; saved per mode, locked while connecting, logged at connect and on change.
- Tests: tools/cftest (net8; 90+ checks: modes, combination rules, front lifecycle, title never «مستقیم», args, ranges = engine's
  cloudflare.go, port free, settings, sing-box rule/order/only-mode, Engines.cs + MainForm.cs wiring) + tools/cfmutants.ps1 (44 mutants, all
  killed locally, Linux arm64 .NET 8.0.428); CI job `unit-cf`. Go: TestHybridCloudflareFrontFlags + FrontCombined case x.firebaseio.com;
  hybridmutants +13 «CF front» mutants (105 total), all killed locally (Go 1.26.12). build-test sing-box step: sb-cf.json / sb-cf-only.json
  checked (front outbound 10880, rule after Iran rules, TCP 80/443, ranges = engine = CfPlan, none in only-mode). layouttest: the row is
  the last option row of every manual mode, absent in Auto/Hybrid; Psiphon scroll/squeeze no longer asserted (at the 720 px limit).
- NOT verified: real connect with the front on (no Iran network / no TUN in sandbox); CI GUI tests run with the option off (default).
- LEFT / ideas: an app-level REPRO (appmutants) that connects WireGuard with cf.wireguard=on on the runner and checks that a Cloudflare IP
  leaves via the front (cf-front.log `cf=`) — needs a working method on the runner; Android has no equivalent yet.

## Scan throttle + MASQUE fallback timer (branch feature/scan-throttle from cf-route 0fe0da7, 2026-12-21)
Field log 2026-12-21 (build 2b0ce7c, Iran, same network/minute): warpscout masque-nat64-fi passed data 13/14 and 3/14 with 6 methods racing
(Masque mode) but 1/14 (8 torn down) and 0/14 with 20-21 (Auto); BPB NAT64 fi 5 answered in Masque mode, 0 in Auto; BPB's network test saw
37-41% loss in Auto and its scan grew 9 s → 16-18 s. Also «↪ MASQUE روی NAT64 در 15 ثانیه وصل نشد → WireGuard روی NAT64» fired at 15 s while
warpscout was still scanning (14.0 / 14.7 s) and masque-nat64-fi connected 1-2 s later; «پینگ: masque-nat64-fi جواب نداد» although that ping
was never awaited.
- src/app/Rah/ScanGate.cs (new, pure): `ScanGate` — every heavy scanner of a race (BPB «bpb», BPB NAT64 «bpb-nat64», warpscout) is planned
  first, then takes a turn before it probes: at most `Cap` = 2 fresh scans at once, in the mode's order (`Priority`: Masque → warpscout
  first; Auto/others → BPB, warpscout, BPB NAT64 last); a scan that only serves the delayed WireGuard-on-NAT64 fallback (Masque mode, route
  NAT64) starts after the primaries' scans are done (`afterPrimary`). Cache hits never take a turn (the scanners call it after their cache
  check) → a cached race starts exactly as before. Safety: no wait beyond `MaxWaitMs` 30 s; cancel frees the turn. `Started(name)` lets the
  engines count their scan-wait cap from the scan's turn; `QuietAsync` (≤ `QuietMaxMs` 8 s) holds Outline/Direct (ByeDPI strategy search,
  not Hybrid) until the scans are done. `ScanBoard<T>`: per-key results as soon as known — before, a cached masque-nat64-fi waited 6 s for
  the de/uk scans (WarpscoutScan returned only when all keys were done), BPB NAT64 fi (cached) waited 9 s. `FallbackClock.Due`: a delayed
  fallback's clock starts when its primaries' scan waits ended (Candidate.ScanReadyAt), capped (MaxWaitMs + WarpscoutPlan.WaitMs).
- Scanners: WarpscoutScan.RunAsync / BpbWarpScan.RunAsync / RunNat64Async take optional `turn` (+ `onKey` / `onGateway`), KeyResult carries
  its SNI. Engines.cs RaceAsync: one gate per race, `plannedAll` before any turn, each scanner task frees its turn in `finally`; MASQUE /
  WG-on-NAT64 engines wait for their own key/gateway; fallback candidates wait on FallbackClock (`WaitFallbackAsync`) and the «↪» line is
  logged when the fallback really starts (`FallbackStarted`, 0.5 s check without «still trying» spam). Text now «… تا 15 ثانیه پس از پایان
  اسکنش وصل نشد …».
- Ping: `RaceJudge.PingResult/PingText` — a phase-1 ping still in flight when the budget ended is PingNotMeasured (-2, sorts like unknown)
  and logged «اندازه‌گیری نشد (وقت مرحلهٔ ۱ تمام بود)», not «جواب نداد». In all four log cases the method connected at/after the scan-time
  cap (9.0-17.1 s of 10), so PingWait was 0; the winner choice itself was right (only finalist; e2e passed). Not a probe bug.
- Tests: tools/racetest (+37 checks «throttle…»: gate cap/priority/fallback-only/cancel/safety valve/Started/Quiet, board, FallbackClock with
  the log's numbers, ping, wiring of Engines.cs/WarpscoutScan.cs/BpbWarpScan.cs) + tools/racemutants.ps1 (+45 mutants, kinds sg/wsscan/
  bpbscan; all killed locally on Linux arm64 .NET 8.0.428, each by a throttle check). bpbtest/wstest wiring strings updated.
- NOT verified: a real race on an Iran network (no TUN/Iran link in the sandbox). Expected: Auto fresh scan → BPB + warpscout first, BPB
  NAT64 after one of them; Masque mode → BPB NAT64 starts when warpscout ends, fallback ≈ scan end + 15 s.
- Ideas: weight warpscout (4 parallel processes) as 2 slots; cap engines' own scans (aether --scan) too.
