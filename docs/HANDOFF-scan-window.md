# HANDOFF — feature/scan-window (from feature/conn-time 44003b5)

Owner's field log 2026-12-21 (scan time 10 s, «اسکن کامل تا زمان تعیین‌شده»). Two bugs. Rules: git identity godplayerat-debug <godplayerat@gmail.com>;
never touch dev/main; no merge/tag/release; every fix = a test that fails without it + mutants (all killed); push via GitHub Git Data API
(sandbox helper /workspace/work/scanwin/push.py); CI poll ≤ every 20–30 min, same failure twice → stop and report.

## A) Scans longer than the 10 s scan window
BPB-Warp-Scanner and warpscout (MASQUE) fresh scans take 11–14 s; the pick is at 9.5 s, so good results (masque4 117 ms) came after it.
Plan:
1. `ScanWindow` (ScanGate.cs): a capped scan time gives every fresh scan a «deliver by» moment = 65 % of (scan time − 0.5 s) from «اتصال»
   (10 s → 6.2 s); unlimited = none (unchanged behaviour).
2. BPB (BpbWarp/BpbWarpScan): network test / registration caps and the endpoint count / tries scaled to fit before «deliver by»
   (BPB schedule: last start + 2 s timeout); endpoints handed to the engine as soon as 3 answered or at «deliver by» with ≥ 1
   (the scan keeps running and writes the full ranking to the per-network cache).
3. warpscout: `-stream-json` instead of `-json`; proven (non-torn) endpoints handed over when 3 passed or at «deliver by» with ≥ 1;
   the process keeps running to fill the cache.

## B) wg-nat64-fi passes in-method e2e, then TUN data test 0/3 (DNS too)
Root cause in code: Engines.cs StartTun passed `route_exclude_address` (NAT64 /96s) only for Outline NAT64 (`engineDirect && c.Nat64Active`).
xray (BPB WireGuard over NAT64) and aether (MASQUE over NAT64) relied only on sing-box's process_path rule; their IPv6 packets to the gateway
enter the TUN (address fdfe:dcba:9876::1/126, auto_route) and any miss of the process lookup (UDP on Windows) hits `ip_version 6 → reject`.
Fix: every engine's IPv6 endpoint (aether `--peer [v6]:port`, xray's BPB endpoints) gets a /128 route_exclude_address (gateway /96 when a
NAT64 method has no literal endpoint), merged with the Outline /96 list; hybrid's WARP engines and upstream included.

## What changed (code)
- `src/app/Rah/ScanGate.cs` — `ScanWindow`: `DeliverByMs(lv)` = 0.65 × (scan time − 0.5 s) (10 s → 6175 ms, 20 → 12675, 30 → 19175, unlimited null);
  `LeftMs(lv, raceMs)` = what is left at a scanner's turn, min 3 s.
- `src/app/Rah/BpbWarp.cs` — `Pending`, `EarlyEndpoints` (3), `MinFitCount` 8 / `MinFitRetries` 2, `XrayStartMs` 500, `NetCapFor` (¼ of window, 1–4 s),
  `RegTimeoutFor` (35 %, 1.5–5 s), `Fit(count, retries, probeMs)` (BPB schedule last start + 2 s ≤ probeMs; count first, then tries), `EarlyReady`,
  `Partial` (ranking of finished tries).
- `src/app/Rah/BpbWarpScan.cs` — RunAsync/RunNat64Async take `window` (+ `onEarly` / per-gateway early via `onGateway`); registration/network test
  scaled; count/tries fitted (logged «scan window X s → N endpoints × R tries»); ProbeAllAsync hands each group's partial ranking over once
  (3 answered, or the deadline with ≥ 1), the scan continues and caches the full ranking. No window → nothing changes.
- `src/app/Rah/Warpscout.cs` — scan uses `-stream-json` (warpscout 0.19.0 json.go: progress / endpoint / done NDJSON); `ParseScan` reads the «done»
  event (plain -json still parsed); `ParseEndpointEvent`, `EarlyReady`, `EarlyRanked` (by in-tunnel ping, torn never).
- `src/app/Rah/WarpscoutScan.cs` — `Run` delegate gets an `onLine` callback (stdout lines as they come); RunAsync takes `window`: proven endpoints
  go to `onKey` when 3 passed or at the deadline with ≥ 1; the final result fills the cache (onKey not called twice).
- `src/app/Rah/Engines.cs` — `Window` func per race (+ log line «پنجرهٔ اسکن …»), passed to BPB / BPB NAT64 / warpscout; `Candidate.BpbFirst`
  (early hand-over or whole scan) used by PrepareBpbAsync. B: `bpbEps`, `Nat64PrefixOf`, `V6Bypass()`; StartTun `v6Exclude = MergeExcludes(Outline /96s, c.V6Bypass())`.
- `src/app/Rah/SingBoxConfig.cs` — `EngineV6Bypass(args, endpoints, nat64Prefix)` (/128 per IPv6 literal, gateway /96 fallback), `MergeExcludes`.

## Tests / mutants
- tools/wstest: `V6Bypass()` (B, incl. Build output), `Stream()` (pure stream parsing / early rule), `StreamRuntime` (fake streaming warpscout:
  early hand-over at 3, deadline hand-over with 1, no window unchanged). Fake `Run` has the new `onLine` parameter.
- tools/bpbtest: `Window()` (Fit / caps / early rule / Partial) + runtime scenario 9 (window fits count, early hand-over before the scan ends,
  late turn hands over the first answer, no window unchanged, NAT64 per gateway).
- tools/racetest: ScanWindow numbers + REPRO (window + 3 s ≤ pick at 9.5 s) + Engines wiring for A and B.
- Mutants: wsmutants.ps1 (+7 B «v6-bypass-*», +10 A «stream-*»/«run-*»; 'no-in-tunnel-check' pattern now -stream-json), bpbmutants.ps1 (+14),
  racemutants.ps1 (+16: sg window-*, eng wiring). Run locally on Linux net8 with /workspace/work/scanwin/mut.py (killed = new FAIL vs baseline;
  wstest has 4 Windows-path FAILs on Linux as baseline).

## Not verified
No Iran link / TUN in the sandbox. B's root cause is inferred from code (process-rule miss for IPv6 UDP → v6 reject); the /128 exclusion
avoids the TUN whatever the cause. Real warpscout 0.19.0 accepts `-stream-json` with our flags (checked with the Linux arm64 binary);
endpoint events' shape taken from warpscout source (json.go/main.go) — not observed live (sandbox network blocks MASQUE).

## Status (2026-12-21 ~20:00 Tehran)
- [x] A implemented + tests + mutants (bpb 14 + 2 re-pointed, ws 10 + 2 re-pointed, race 11 + 2 re-pointed) — all killed locally (Linux net8)
- [x] B implemented + tests + mutants (ws 7, race 5) — all killed locally; cfgtest «wgnat64» + CI `sing-box check` of a /128 config
- [x] App builds locally (net48 Release, 0 errors); racetest/stabtest/scantest/tuntest/cftest/bpbtest pass; wstest only its 4 known
      Windows-path checks fail on Linux (same at 44003b5)
- [x] CI: BPB step timeout 25 → 40 min (47 mutants)
- [ ] CI run 50838333947 on code commit db266ab (https://github.com/godplayerat-debug/RahVPN/actions/runs/50838333947) was in progress
      at 19:37 Tehran (unit-cf, unit-go, worker-test green; build-test / unit-race (BPB mutants, 40 min cap) / unit-stab running).
      When green: download the Windows x64 zip artifact, give the owner size + sha256. If it fails: read the failing step's log; same
      failure twice → stop and report.
- Next: owner field test on 10 s scan time (log lines «پنجرهٔ اسکن», «→ to the engine now», «scan window X s → N endpoints»), and a wg-nat64
  winner's TUN data test (sing-box config should list the /128s under route_exclude_address).

## How to test / continue
- Local (Linux, .NET 8 at /workspace/work/dotnet): `cd tools/<t> && dotnet run -f net8.0 --configfile ../../NuGet.Config` for wstest, bpbtest,
  racetest, cfgtest (`-- wgnat64` prints the /128 config). Mutants: `python3 /workspace/work/scanwin/mut.py tools/<x>mutants.ps1 tools/<t>/<t>.csproj [names]`
  (killed = FAIL line not in the baseline run). `python3 /workspace/work/scanwin/patcheck.py` checks every mutant pattern still exists.
- Push: commit locally (identity godplayerat-debug <godplayerat@gmail.com>), then `python3 /workspace/work/scanwin/push.py` (Git Data API;
  diffs against the last pushed local commit in /workspace/work/scanwin/pushed.txt). WIP commits end with [skip ci].
- Owner field test (x64 zip): scan time 10 s, full scan, fresh network; expect «پنجرهٔ اسکن …تا ثانیهٔ 6.2», «scan window … → N endpoints × R
  tries», «→ to the engine now» lines before the pick; a wg-nat64 winner should pass the post-TUN data test (sing-box.json lists its /128s).
- Ideas not done: let a method whose scan result arrives within a small grace after the pick keep competing; weight warpscout as 2 gate slots.
