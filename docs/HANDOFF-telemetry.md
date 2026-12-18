# Handoff: telemetry + in-app update (branch feature/telemetry-update)

Owner rules: no merge into dev/main, no tag/release. Never push to feature/stability-0.11.6 (another agent works there).
Worker deploy to rahvpn-stats is allowed (user, 2026-12-18 17:02) after local tests, with backup + backward compatible v1 endpoints.

## Base
- Merge of feature/stability-0.11.6 (a7d7805, Windows 0.11.6) + feature/android-google-fix (fe474b4, Android 0.11.1-test). Clean merge.
- Windows version bumped to 0.11.7 (test zips RahVPN-0.11.7-test-*). Android version: see below.

## Plan / status
1. [x] Windows 0.11.7: hidden build id + telemetry queue + hooks (MainForm/Program). Compiles on Linux; teltest ALL OK on net8.
2. [x] Android 0.11.2: Telemetry.kt/TelClient.kt + hooks (App, RahVpnService, Remote.post). InstaBox build OK, TelemetryTest 10/10.
   Android CI: dispatch android.yml on this branch (workflow_dispatch; push trigger is dev only). Mutants: android/ci/telmutants.sh.
3. [~] Worker — CODE DONE + LOCAL TESTS GREEN, NOT DEPLOYED. worker/worker.js (v2 endpoints, dashboard per platform),
   worker/migrations/0001_init.sql (live schema) + 0002_events.sql (table ev), worker/test/worker.test.mjs (11 checks:
   v1 heartbeat/errors/stats unchanged, v2 store/validation/rate limit, counts per platform/build/OS with legacy rows merged,
   server-side scrub, dashboard). Run: `node --experimental-sqlite worker/test/worker.test.mjs worker` (real SQLite behind a D1 shim;
   Miniflare/workerd cannot start in the Hark sandbox). Mutant spot-check: rate-limit and legacy-merge mutants killed; build-suffix
   and server-scrub mutants not applied (shell escaping) → still to verify. Before deploy: run against real D1 (wrangler dev --remote
   or a scratch D1), then apply 0002 to rahvpn-stats and upload. Was (before this commit): Live worker still = repo worker/worker.js (identical, checked 2026-12-18 17:10).
   Clients 0.11.7w/0.11.2a POST /api/v2/events → the live worker answers 404 → client keeps the queue and backs off (1..60 min),
   so nothing is lost but nothing is counted until the worker is deployed. v1 heartbeat already carries the …w/…a version.
4. [ ] In-app update (Windows + Android) — NOT STARTED.

## Worker plan (step 3)
- Backups taken (sandbox, not in repo): /workspace/work/tele/worker-backup/ — deployed-worker.js, settings.json (D1 binding DB =
  3068fc75-b6e2-45b6-9f3f-633e82a11cc7, compat 2026-01-01), schema-backup.txt, data-er.json (452 rows), data-hb.json (249 rows).
  Rollback = re-upload deployed-worker.js with the same D1 binding; new tables can stay (unused).
- Live schema: hb(id PK, s, p, v, t) idx hb_t; er(k PK autoinc, id, c, t, d, m, x, v, o) idx er_t, er_id_t.
- Migration worker/migrations/0002_events.sql (additive only):
  ev(k INTEGER PK AUTOINCREMENT, id, t, c, pl, b, osv, ar, nt, en, md, cc, du, va, n, d) + INDEX ev_t(t), ev_id_t(id,t).
  No per-event aggregate table (each extra upsert costs D1 writes); counts = SUM(n) over ev in a window; prune > 14 days.
- POST /api/v2/events: validate installId [A-Za-z0-9-]{8,40}, build ^\d+(\.\d+){1,3}[wa]$ and platform matching the suffix,
  1..25 events, code ^E\d{3}$, clamp numbers, clean strings + strip IPv4/URLs again server-side; per install ≤60 rows/hour
  (SELECT on ev_id_t), daily guard (e.g. >50k ev rows today → 503 "budget", heartbeats unaffected). One D1 batch insert.
- GET /api/v2/errors?h=72: {platforms:{windows:{total,codes}, android:{...}}, byBuild:{"0.11.7w":{E301:n}}, byOs:{android:{"14":{..}},
  windows:{"10.0.22631":{..}}}, recent}. Legacy er rows merged: platform from o ("Android 14" → android/14, "Microsoft Windows NT
  10.0.22631.0" → windows/10.0.22631), build = v + inferred suffix. Keep /api/v1/* unchanged (0.11.x clients). Stats: add
  platforms count from version suffix. Dashboard: Windows and Android error tables side by side, code × version per platform,
  Android OS version and Windows build breakdown.
- Local test: /workspace/work/tele/wtest has miniflare@4 installed (node). Plan: node:test script that loads worker.js with a
  D1 binding, applies the live schema + 0002, posts v1 + v2 payloads, checks counts/validation/rate limit/backward compat.
- Deploy (user allowed after local tests): Cloudflare API PUT /accounts/{acct}/workers/scripts/rahvpn-stats (multipart, main module
  worker.js, binding DB), D1 migration via /d1/database/{id}/query. Verify live: GET /api/v1/stats, /api/v1/errors, /api/v2/errors,
  POST a v2 test batch with a test installId, then delete those rows.

## In-app update plan (step 4)
- Source: GitHub Releases of godplayerat-debug/RahVPN (list /releases, skip draft/prerelease; Windows tags windows-vX.Y.Z,
  Android tags android-vX.Y.Z; NOT releases/latest, which mixes platforms). Assets: RahVPN-X-Windows-x64.zip, -Windows-arm64.zip,
  -Windows.zip (universal); RahVPN-X-arm64-v8a.apk, -armeabi-v7a.apk, -x86_64.apk, -universal.apk. No Windows x86 build exists
  (app is x64; x86 OS → E602). The API gives a per-asset "digest":"sha256:…"; SHA256SUMS-*.txt exists for some releases (check both
  when present; mismatch = E604). Existing Remote.cs/Remote.kt still read releases of the my-configs repo (banner only).
- Pick order: Windows arm64 → arm64, x64, universal; x64 → x64, universal. Android: Build.SUPPORTED_ABIS order → universal.
- Windows: show changelog (release body), confirm → disconnect → download to %LOCALAPPDATA%\RahVPN\update → sha256+size → zip
  must contain VPN-Engine-v8.exe with FileVersion = target and PE machine matching → helper .cmd waits for our PID, backs up the
  app dir, copies, relaunches (inherits elevation), writes result file; next start reports E605 on failure and restores backup.
- Android: REQUEST_INSTALL_PACKAGES + canRequestPackageInstalls(); download, sha256; getPackageArchiveInfo: package com.rahvpn.app,
  versionCode > current, same signing cert as installed; PackageInstaller session + status PendingIntent.
- Pure parts to put in src/app/Rah/UpdatePlan.cs (teltest already compiles it if it exists; mutants src key "upd").

## Decisions
- Hidden build id = version + "w" (Windows) / "a" (Android), only in telemetry JSON and heartbeat "version" field, never in UI.
  Test "build id not in UI" scans MainForm.cs.
- Error codes added (Windows Errors.cs via TelCodes in Telemetry.cs; same numbers on Android):
  E310 silent drop (ended, user still wanted it, no code in last 15 s) • E311 stall ≥5 s then recovered (durMs) •
  E312 watchdog engine restart • E313 watchdog auto reconnect • E314 DNS via tunnel failed during a drop •
  E315 slow winner (<64 KB/s race download probe, value=KB/s) • E316 connect ≥30 s (durMs) • E317 warm latency ≥1500 ms ×3 (value=ms) •
  E601 update check failed • E602 no build for this CPU • E603 download failed • E604 verification failed • E605 install failed •
  E701 events dropped (count) • E902 crash (unhandled exception; written to queue file before exit) • E903 UI-thread exception.
- Queue (TelQueue): dedupe same code+engine+mode+country within 10 min (count++), ≤60 new events/hour, cap 200 (oldest dropped → E701),
  batch ≤25, send when ≥10 waiting or oldest ≥10 min or crash/connect/app start; failure → requeue + backoff 1,2,4…60 min; file
  %LOCALAPPDATA%\RahVPN\telemetry-queue.txt (events older than 7 days dropped on load).
- Sanitize: URLs, e-mail, IPv4/IPv6(+port), host names, Windows user paths, Android data paths removed; 120 chars max.
- Install id = existing anonymous random client-id file (same as heartbeat).
- Event JSON: {v:2, installId, build, platform, os, osVersion, arch, net, sentAt, events:[{code, engine, mode, country, durMs, value, detail, at, last, count}]}

## Build / test
- Local (Linux sandbox): PATH=/tmp/dotnet:$PATH; `dotnet run --project tools/teltest/teltest.csproj --configfile NuGet.Config -f net8.0`
  App compiles on Linux: `dotnet build src/app/RahVPN.csproj --configfile NuGet.Config -p:EnableWindowsTargeting=true`.
- Mutants: tools/telmutants.ps1 (CI, pwsh) reading tools/teltest/mutants.txt; each mutant does a fresh --no-incremental build
  (back-to-back incremental builds reused a stale dll and gave wrong results).
- CI: .github/workflows/rahvpn.yml step "Telemetry + update unit test" (net48 + net8 + mutants). Runs on push to feature/**.

## Commits (feature/telemetry-update, remote SHAs)
- 3c94889 merge base (stability-0.11.6 a7d7805 + android-google-fix fe474b4)
- dafc886 Windows telemetry 0.11.7
- (this push) Android telemetry 0.11.2 + this handoff

## Open issues / to verify
- Full telmutants run only in CI (locally all 31 checked, but first local runs reused stale incremental builds; runner fixed to
  --no-incremental). Android telmutants.sh not run locally yet (CI).
- Windows hooks untested on a real PC (no PC Bridge use allowed for this task). E310 rule may still fire on paths that tear down
  while wantConnected is true without a code (server "reconnect" command is excluded).
- Version on public posts: Windows test is 0.11.7 here while 0.11.6 is still in progress on feature/stability-0.11.6.
