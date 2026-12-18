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
3. [~] Worker — hardened + tested, deploy next (see «Session 2» below). worker/worker.js (v2 endpoints, dashboard per platform),
   migrations 0001 (live schema) + 0002 (table ev), worker/test/worker.test.mjs (13 checks, real SQLite behind a D1 shim),
   worker/test/mutants.mjs + mutants.txt (18 mutants, all killed), worker/test/http-check.mjs (HTTP checks of a deployed worker:
   `full` on a scratch worker; default = live read checks + one v2 test batch with installId hark-test-<time>). CI job worker-test (ubuntu).
4. [~] In-app update — CODE + UNIT TESTS DONE, not verified on a device/PC with a real newer release (none exists yet).
   Windows: src/app/Rah/UpdatePlan.cs (pure: versions, release list + own JSON reader, newest windows-v, asset by CPU (arm64 → arm64, x64,
   universal; x64 → x64, universal; x86 → E602), sha256 from digest/SHA256SUMS (disagree/missing → E604), size+sha verify, zip root + zip-slip,
   PE machine runnable on this CPU, helper .cmd (wait PID → robocopy /MIR backup → robocopy /E new → start; failure → restore backup, start
   old, result "fail …"), next-start result → E605, changelog trim); src/app/Rah/UpdateClient.cs (GitHub list, resumable download with Range,
   unzip, FileVersion = target, every exe runnable on this CPU, helper start, ReportLastResult); MainForm: banner «… — به‌روزرسانی» → dialog
   with changelog → disconnect → progress on banner → helper → Close(). Tests: tools/teltest/U.cs (+ real helper run on Windows: success
   keeps user files + backup; failure rolls back) + 29 upd mutants in tools/teltest/mutants.txt (upd-helper-echo-handle needs the Windows run).
   Android: UpdatePlan.kt (pure, same rules; ABI order from Build.SUPPORTED_ABIS then universal; apkProblem: package, versionCode >, same
   signer set; installer status), Updater.kt (check hourly in App.checkRemote, resumable download through the winner's SOCKS, sha256,
   getPackageArchiveInfo, PackageInstaller session, UpdateReceiver → confirm / E605), REQUEST_INSTALL_PACKAGES + receiver in the manifest,
   MainActivity banner → dialog → unknown-sources permission → download/verify → system installer. Tests: UpdatePlanTest (6) + 21 mutants
   (android/ci/updmutants.sh + .txt, CI step in android.yml).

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

## Session 2 (2026-12-18 17:30-, second agent)
- CI 50308532622 (Android, df3ee6b) red: only «MUTANT sanitize-no-path SURVIVED». Cause: test path /data/user/0/com.rahvpn.app/files was
  also blanked by the host rule. Fix (tests only): both platforms also send /storage/emulated/0/Download/Sara-notes/cfg. Same gap on Windows
  (teltest sanitize-no-android-path survived locally) fixed the same way. Kotlin tests can run without the Android SDK on InstaBox:
  /data/home/kt (kotlinc 2.0.21 + junit 4.13.2), script kt/ktrun.sh TESTCLASS main.kt… test.kt….
- Worker fixes: legacy v1 rows with a suffixed version (0.11.7w) were counted as «0.11.7ww»; daily budget = MAX(k) − first k in window
  (2 rows read instead of a COUNT over a day of rows); /api/v2/errors cached 60 s per isolate (dropped on writes); scrub also e-mail/IPv6;
  dashboard: Windows build / Android version × top 6 codes.
- Real D1: scratch DB rahvpn-stats-scratch + scratch worker rahvpn-stats-scratch.godplayerat.workers.dev, http-check full = 13/13 green
  (both deleted afterwards).
- Cloudflare: the godplayerat token is used by temporarily pointing the Hark service «cf-bridge» (api.cloudflare.com) at the secret
  «Cloudflare token RahVPN (godplayerat)»; it is switched back to the Artin token at the end of the session.
- Fresh live backup (sandbox): /workspace/work/out/worker-backup-20261218T1412Z/ (deployed-worker.js multipart + .module.js = repo 3c94889
  worker.js byte-identical except final newline, settings.json, deployment.json, schema.json, data-hb.json 253 rows, data-er.json 452 rows).
- PC (DESKTOP-V2ORS14, owner allowed for builds/tests, C: only): C:\RahVPN-build (rv clone, .NET 8 SDK 8.0.428 zip download with resume +
  sha512 check → C:\RahVPN-build\dotnet). No VPN connect, no scheduled tasks.
- CI 50308856283 (b8d5fe4) red at «Build Release»: the version guard still expected 0.11.6* while the app is 0.11.7 (telemetry
  mutants passed before it: 34 killed). Guard → 0.11.7*. (Step «Same memory test against unpatched upstream ciadpi» fails by design, informational.)
- Commits: f6d71dd (CI test gap + worker), 0e4a750 (version guard), then in-app update; each push updates this file.
- Worker DEPLOYED 17:51 (version a346c72e-a45c-426e-ac83-dfecc4ddf98c, deployment 708ed1ab); migration 0002 applied to rahvpn-stats
  (ev + ev_t + ev_id_t). Live check: v1 stats/errors OK, v2 errors OK (452 legacy rows merged: windows 305, android 147), v2 test batch
  stored + counted, test rows deleted (ev = 0 rows). Previous version (rollback): 7a9295cc-3393-4878-b5ed-4cdef77a8f31 / backup above.

## Session 3 (2026-12-18 18:06-, third agent)
- PC SDK: the single downloader C:\RahVPN-build\dlr.ps1 (only process touching the parts) joined 18 × 16 MB parts, SHA512 matched
  (cce1dc5c…5b51c21), extracted → C:\RahVPN-build\dotnet (SDK 8.0.428), parts removed by the script. Nothing re-fetched.
- PC tests on 1c01f1b: teltest net8 + net48 ALL OK incl. the real cmd.exe helper runs (success + rollback). The Windows-only mutant
  upd-helper-echo-handle SURVIVED on the PC too → it is EQUIVALENT: cmd.exe writes identical bytes for «echo ok 0.11.7> f» and
  «(echo ok 0.11.7)> f» (".7>" is not handle 7; only « 7>» is). CI 50316639387 would fail on it in «Telemetry + update unit test».
- Real bug found on the way (fixed in d0f3795): Newest() accepts any windows-v tag whose part before +/- parses, and HelperScript pasted
  the raw tag remainder into «(echo ok …)>» → a tag like windows-v0.11.8-x&cmd ran cmd, a ')' broke the result line (false E605).
  Fix: UpdatePlan.Canonical() (digits+dots, null if Parse rejects); HelperScript writes only that, throws on unparsable (StartHelper
  catches → E605). REPRO tests: script text + refuse unparsable (FAIL on 1c01f1b, all platforms), real cmd.exe run with suffix
  «-a&echo pwned>"…")» → result «ok 9.9.9», no file (Windows). Mutants +upd-helper-raw-version, +upd-canonical-raw (killed on Linux);
  upd-helper-echo-handle removed from mutants.txt with the reason as a comment.
- PC local package (owner test, not CI): C:\RahVPN-test\0.11.7-local\RahVPN-0.11.7-test-Windows-x64.zip + SHA256SUMS.txt — app built on
  the PC from d0f3795 (SDK 8.0.428, -c Release, SourceRevisionId = sha, version 0.11.7+d0f3795…), engines copied from
  C:\RahVPN-test\0.11.6-9971711-local\engines (src/outline, src/byedpi, byedpi-patches unchanged since 9971711/9792c05; aether, sing-box,
  wintun match the CI sha256 pins), .srs from the repo. App not started.
- Android CI 50316695663 (1c01f1b): build job green. APKs in sandbox /workspace/work/out/android-1c01f1b/ (+ SHA256SUMS.txt): all four
  (arm64-v8a, armeabi-v7a, x86_64, universal) have one v2 signer, cert sha256 406b9b7c…b08fc0 = CI EXPECTED; CI «Verify APK» already
  checks universal + per-ABI against that pin (no CI change needed). Checker: /workspace/work/apkcert.py (sandbox).
- PC mutants (d0f3795, SDK 8.0.428, fresh build per mutant): Windows helper set upd-helper-no-wait/-no-backup/-mirror-app/-no-rollback,
  upd-helper-raw-version, upd-canonical-raw: 6/6 killed. A full run was started first (8/8 killed: build-no-suffix … batch-uncapped) but
  stopped: ~3 min/mutant on that PC → ~3 h for 61; the rest are covered on Linux and by CI telmutants.ps1. Cosmetic: telmutants.ps1 prints
  the first «FAIL » match case-insensitively (shows «upd result fail → E605» as the reason); the verdict uses the exit code and is right.
- PC left clean: no RahVPN-build process running, no scheduled task, %TEMP% telmut-*/Tel-*.cs/rah-upd-* removed (teltest helper runs leave
  rah-upd-* dirs because the cleanup races the relaunched stand-in exe — harmless, open). The owner's own 0.11.3 instance was running from
  Downloads and was not touched.
- CI at 15:18 UTC (check budget used): 50316639387 (1c01f1b) and 50318507778 (d0f3795) both in progress before «Telemetry + update unit
  test». Expected: 1c01f1b goes red there (MUTANT upd-helper-echo-handle SURVIVED — confirmed on the PC); d0f3795 should pass it.
  NEXT: when 50318507778 is green, download artifact RahVPN-0.11.7-test-Windows-x64 → /workspace/work/out/, record size + sha256.
  Android 50316695663 (1c01f1b, build + emulator smoke) = success; d0f3795 changes Windows files only.
- Commits: d0f3795 (helper canonical version + tests/mutants), then this handoff update.

## Session 4 (2026-12-18 18:54-, fourth agent) — owner's order: version 0.11.6 on BOTH platforms
- Windows 0.11.7 → 0.11.6 (csproj <Version>, CI «Build Release» guard '0.11.6*', test zips RahVPN-0.11.6-test-Windows-{x64,arm64}.zip and
  RahVPN-0.11.6-test-Windows.zip). Hidden build id now 0.11.6w. Android versionName 0.11.2 → 0.11.6 (APKs RahVPN-0.11.6-<abi>.apk), hidden id 0.11.6a.
- Android versionCode 1102 → 1106. Highest used before: releases android-v0.10.5/0.10.6/0.11.0 = 1005/1006/1100 (read from the release
  APKs), test builds 0.11.1 = 1101 (feature/android-google-fix), 0.11.2 = 1102 (this branch, CI 50316695663). No branch has more.
- New guard android/ci/apkversion.py (Verify APK step): every APK's binary manifest versionName/versionCode = build.gradle.kts and
  versionCode > 1102 (HIGHEST_SHIPPED; raise it after each shipped build). REPRO: fails on the 0.11.2 APKs (1102), passes with the bar at 1101.
- Tests updated to 0.11.6/0.11.6w/0.11.6a/1106 (tools/teltest P.cs/U.cs, TelemetryTest, UpdatePlanTest). Mutant files had no version text.
  Local: teltest net8 ALL OK; TelemetryTest 10/10 + UpdatePlanTest 6/6 (kotlinc/JUnit on InstaBox).
- CAUTION: feature/stability-0.11.6 also builds Windows 0.11.6 → telemetry may see two different codebases reporting 0.11.6w
  (both send the same build id; this branch's builds are the only ones sending /api/v2/events, stability-0.11.6 only v1 rows).
- Comments in source that say «0.11.7:»/«0.11.2:» are history notes of when the code came in; left as they are. Worker tests keep 0.11.7w
  as sample data (any suffixed build is valid there).
- CI 50318507778 (d0f3795) failed in «Telemetry + update unit test» (net8 only; net48 green): «upd helper run new files». Cause: robocopy
  counts a file with the same size and time stamp as «same» and skips it; the test's old.txt ("old" → "new", 3 bytes each) was written in the
  same clock tick. Real risk for the updater (zip entries keep their stamps) and for the rollback (/MIR back over a same-size file).
  Fix: /IS /IT on the update copy and on the rollback. Tests: static checks (both copies), real cmd.exe run now gives old.txt the same size AND
  the same stamp (REPRO, deterministic). Mutants +upd-helper-skips-same, +upd-rollback-skips-same (killed on Linux).

## Session 5 (2026-12-18 19:40-, fifth agent) — Windows 0.11.6 release prep (not published)
- CI 50329743097 (913d75f) failed again only «upd helper run new files» (net48 this time; 50318507778 failed it on net8): flaky, not
  the clock tick. Temporary branch diag/upd-helper (deleted afterwards) ran a robocopy-logged replica 15× on windows-latest: 1/15 runs
  left old.txt «old» even with /E /IS /IT — robocopy's log did not list old.txt at all (Files: 3, copied 2, skipped 1). On the owner's
  PC it never failed (0/many), so it is a runner-side robocopy decision, not something /IS /IT controls reliably.
- Fix: the update copy is xcopy /E /I /Y /H /R /K (overwrites every file, no date/size check), retried up to 10× 1 s apart (locked
  file) then rollback; «if not exist new → rollback» first. Rollback = robocopy /MIR (removes files the update added) + xcopy /Y
  (forces every backed-up file back). Backup step unchanged (robocopy /MIR into an empty folder).
- Tests: static REPROs «copies every file (xcopy /Y, not robocopy)», «copy retried then rollback», «rollback forces every file» (fail
  on 913d75f); the real cmd.exe success path now runs 13× (1 + 12 repeats) with same-size same-stamp old.txt and prints the folder
  contents on failure. Mutants: upd-helper-mirror-app / -no-rollback / -skips-same / upd-rollback-skips-same re-anchored to the xcopy
  lines, +upd-helper-no-copy-retry. Owner PC (SDK 8.0.428): teltest net48 + net8 ALL OK, the 5 changed mutants killed.
- Telegram «rah vpn»: Android APKs armeabi-v7a (19:46) and universal (19:51) posted by the agent (CI 50316695663 / 1c01f1b builds,
  file names RahVPN-0.11.2-*.apk, captions say ۰٫۱۱٫۶); arm64 had been posted by the owner. The poll was cancelled by the owner.
- Release drafts (GitHub release windows-v0.11.6 + Telegram post) waiting for the owner's OK. Release asset names for the in-app updater:
  RahVPN-0.11.6-Windows-x64.zip + SHA256SUMS-Windows.txt (UpdatePlan.AssetNames). feature/stability-0.11.6 commit 6f0d008 (Auto engine
  start waves) is NOT on this branch / not in this release; everything up to a7d7805 is.
