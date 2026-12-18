# Handoff: telemetry + in-app update (branch feature/telemetry-update)

Owner rules: no merge into dev/main, no tag/release. Never push to feature/stability-0.11.6 (another agent works there).
Worker deploy to rahvpn-stats is allowed (user, 2026-12-18 17:02) after local tests, with backup + backward compatible v1 endpoints.

## Base
- Merge of feature/stability-0.11.6 (a7d7805, Windows 0.11.6) + feature/android-google-fix (fe474b4, Android 0.11.1-test). Clean merge.
- Windows version bumped to 0.11.7 (test zips RahVPN-0.11.7-test-*). Android version: see below.

## Plan / status
1. [x] Windows: hidden build id + telemetry queue (this commit)
2. [ ] Android: same (Telemetry.kt, crash handler, hooks in RahVpnService)
3. [ ] Worker: POST /api/v2/events, D1 migration, per-platform / per-version / per-OS counts, dashboard; deploy (backup first)
4. [ ] In-app update Windows (UpdatePlan.cs pure + Updater) and Android (PackageInstaller)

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

## Commits
(see git log; updated each push)
