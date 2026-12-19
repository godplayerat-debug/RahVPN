# Handoff: exit-prefs (branch feature/exit-prefs-0.11.6, from feature/telemetry-update 5ee7dcd) — TEST BUILD ON OWNER'S PC

Rules: no merge/tag/release/Telegram; never touch dev; git identity godplayerat-debug only.

## Status (2026-12-19 06:00 +0330)
- Code head 3e34233 (8e70f6c tests + racemutants/stabtest fix). CI run 50422825681 on 3e34233: build-test (x64, all unit/UI/layout/
  GUI/hybrid tests + mutants) and worker-test GREEN. CI 50417527030 on 8e70f6c had failed «Method race unit test» (racemutants pattern,
  fixed in 3e34233).
- All «LEFT» items below except the optional CI sing-box domain-list step were done in 8e70f6c (tuntest Direct expectations, uitest
  DirectModeBranches + scan.kind persistence, uimutants, layouttest Direct combo CB_GETCOUNT==4 / CB_GETCURSEL==0).
- Test build from CI artifact RahVPN-Windows-x64-build (run 50422825681), repackaged as RahVPN-0.11.6-exitprefs-test-Windows-x64.zip
  (top folder RahVPN-0.11.6-exitprefs-test, exe VPN-Engine-v8.exe sha256 2fa063dc…822e), zip sha256
  11cda6c55b98e0c85b752d8ded3ec13f96082af266c032b10b36a388e604bf57. On the owner's PC: C:\RahVPN-test\0.11.6-exitprefs\ (zip,
  unzipped folder, SHA256SUMS-Windows.txt). An earlier local build from 05:01 was moved to C:\RahVPN-test\0.11.6-exitprefs-localbuild-0501.
- exe contains «خودکار (پیشنهادی)», «مستقیم (بدون سرور)», «از راه Psiphon (با سرور)», «از راه NAT64 (دروازهٔ عمومی)»,
  «اسکن کامل تا زمان تعیین‌شده», «اسکن سریع و اتصال سریع» (checked on the PC).
- Waiting on: owner's manual test. NOT done: merge, tag, GitHub release, Telegram post (need owner's OK).

## User requests (2026-12-19) and status
1. Direct mode «راه خروج» — user: restore the old options (0.11.6 07d1fd2 had cut it to one), honest labels, DEFAULT «خودکار»
   with foreign-exit preference. DONE in code: Methods.DirectModeBranches = race «خودکار (پیشنهادی)» / direct «مستقیم (بدون سرور)» /
   psiphon «از راه Psiphon (با سرور)» / nat64 «از راه NAT64 (دروازهٔ عمومی)»; key direct.branch, default race; MainForm LoadOpts/OptChanged/
   note/region row/log restored; RoutePlan.ModeBranches = RahBranches again; RaceJudge.PrefersForeign(Direct, race) = true (Engines uses it).
   Tests: racetest (PrefersForeign, Direct «خودکار» picks foreign NAT64) + mutant direct-auto-no-foreign.
   LEFT: tuntest lines «Direct mode ignores an old saved NAT64/Psiphon branch» (tools/tuntest/P.cs ~395) now WRONG → update to expect
   race → pure,nat64,psiphon; direct → pure. uitest check: DirectModeBranches has 4, [0]=race, Methods.DirectBranch default race, non-direct
   titles without «مستقیم/بدون سرور», hints fit one line (add to the lists in item 6 check) + uimutants. layouttest: in Direct a visible combo
   with CB_GETCOUNT(0x146)==4 and CB_GETCURSEL(0x147)==0.
2. direct-psiphon («سایفون مستقیم») demoted: RaceJudge.Unstable/Demote (×1.5 + 300 ms) on PingKey and Score. DONE + racetest + 3 mutants.
3. Hybrid sanctioned Google (Play/Firebase/Gemini/SDK downloads) WARP only: engine no longer falls back to the Google route when WARP fails
   (closes; counter fxfail=), list extended; flag -print-foreign-exit-domains; SingBoxConfig.ForeignExitDomains rule → proxy placed BEFORE
   split/Iran-direct/Google rules (hybrid, not only-mode). DONE: Go test TestHybridSanctionedGoogleUsesWarp updated (REPRO WARP down → no
   answer), hybridmutants +2, stabtest section (rule order, engine list == app list) + stabmutants +2.
   LEFT: CI step (rahvpn.yml sing-box check) comparing `rah-outline -print-foreign-exit-domains` with the app list (optional, stabtest already
   compares source lists); cfgtest unchanged.
4. «نوع اتصال» (ScanKind, key scan.kind, default quick): RaceBudget.Full → Phase1End = Total − 0.5 − (PingWait+Delay+Bandwidth)
   (unlimited: first+60 s), Finalists ≥5; Methods.FullScan + Apply()/Lines() refactor; settings menu «نوع اتصال» with
   «اسکن کامل تا زمان تعیین‌شده» / «اسکن سریع و اتصال سریع». DONE + racetest + 4 mutants.
   LEFT: uitest persistence check (Methods.Apply(new[]{"scan.kind=full"}) → FullScan; Lines() contains scan.kind=full) + uimutants.
5. Direct/Outline family: foreign sibling replaces the Iranian sibling in phase 1 if within 2x+200 (RaceJudge.ForeignFirstFamilies).
   DONE + racetest + mutant no-family-foreign-preference.

## Verified locally (Linux arm64 sandbox, net8)
racetest ALL PASSED; 9 new race mutants killed (run one by one — back-to-back runs can reuse a stale build); stabtest OK;
Go `go test -run 'HybridSanctioned|ForeignExit'` ok and the fallback mutant killed. NOT run: full app build, tuntest (will FAIL, see 1),
uitest/layouttest (Windows), full mutant scripts, CI.

## How to continue
Toolchains: /tmp/dotnet (8.0.428), /tmp/go (1.26.12 arm64), /tmp/pwsh — reinstall if /tmp was wiped. Fix tuntest, add uitest/layouttest
checks, `dotnet build src/app/RahVPN.csproj -p:EnableWindowsTargeting=true`, push, wait CI (.github/workflows/rahvpn.yml), build
RahVPN-0.11.6-exitprefs-test-Windows-x64.zip from the green pkg artifact (see /workspace/work/final0116.sh).

## Tests-plus status (owner-approved: more complete + cleaner test suite; branch feature/exit-prefs-0.11.6 only)
Rules as above + never skip/loosen/delete tests; commit + push after each item; update this section after every push.
Plan: 5 race test fast → 4/6/7 local runner (repeat, parallel, report.html) → 1 Direct exit real-app → 2 scan-kind real-app →
3 hybrid sanctioned-Google no-fallback → CI wiring/parallel jobs + CI report → full local suite + CI.
- Baseline local full suite (a26b3f3, old C:\RahVPN-build\full\runner.ps1, started 06:09): steps 03–15/17–21 ok; step 16 «Method race»
  TIMEOUT at the old runner's 600 s cap (all mutants that ran were killed). Owner's RahVPN closed by the gate 07:25 (app data backed up to
  C:\RahVPN-test\appdata-backup-20261219-0725). Superseded by the tools/suite runs below (step numbers below are the NEW runner's).
- DONE item 5: racetest RAH_FAILFAST=1 (mutant runs stop at the first failing check — same verdict) + racemutants.ps1 builds each
  mutant in its own copy (<repo>/.racemut/<name>, same relative paths, repo-root lookup unchanged) and runs them in parallel (-Jobs,
  default min(4, cores); -Jobs 1 = old order). Sandbox (2 cores): 40 mutants all killed in 90 s (was ~15 s each sequential, ≈600 s+).
  No mutant or assertion changed. The 3 probe mutants are killed by their own checks (bandwidth time limit, fallback host, e2e host).
- DONE items 4/6/7 (code): tools/suite/runner.ps1 = the full local suite read straight from .github/workflows/rahvpn.yml (every pwsh
  step of the windows-latest jobs, verbatim, CI timeouts). Phases: build-test steps without RAH_SUITE → serial «pre»; each other
  windows-latest job → one parallel lane (-Lanes, default 4); build-test steps with env RAH_SUITE: net → serial after the gate
  (owner's RahVPN closed gracefully, %LOCALAPPDATA%\RahVPN backed up + restored); RAH_SUITE: post → Package/Zip. -Repeat N runs each test
  step N times → FLAKY when results differ (counts as a failure). -Override <json> {"step-name prefix": "local script"} for the PC copies
  of the CI downloads (engines, zig). Writes <Out>\run.log, logs\NN[-rK].out/err.log, results.json, report.html (+ shots\).
  tools/suite/report.ps1 (results.json → report.html, -Baseline = older results.json or {"step": seconds}), tools/suite/workflow.ps1
  (shared parser), tools/suite/both.ps1 (net48 + net8 built at once, runs one after the other — timing tests never share the CPU).
  CI: unit steps moved verbatim (only the two dotnet-run lines → both.ps1) out of build-test into parallel jobs unit-go (hybrid Go tests +
  mutants), unit-race (E203, race, E102 pool, scan), unit-stab (stability, telemetry+update, ping display, UI offscreen); each uploads
  test-logs-<job>. windows-universal now needs them too. New job suite-report (always) → artifact «suite-report» (report.html) via
  tools/suite/ci-results.ps1 (API step timings + mutant lines from the test-logs artifacts).
  Run on the PC: pwsh -File tools\suite\runner.ps1 -Sha <sha> -Repo C:\RahVPN-build\rv -Out C:\RahVPN-build\full
  -Override C:\RahVPN-build\suite\overrides.json [-Repeat 3]  (detached; poll run.log for «DONE»).
- DONE (code, not yet run on Windows) items 1–3:
  1 tools/directexittest.ps1 — real app, Direct mode, each «راه خروج» picked in the real combo (CB_SETCURSEL + CBN_SELCHANGE, saved
    to methods.txt); only allowed branches started («اجرای هم‌زمان»), TUN winner («برنده:») allowed, actual exit through the TUN:
    direct-pure = own IPv4 + engine mode=direct; direct-psiphon = other IP + psiphon-tunnel-core; direct-nat64 = other IP + mode=nat64;
    NAT64 without IPv6 must not connect. Helpers: tools/appdrive.ps1.
  2 tools/scankindtest.ps1 — real app, Auto, scan 30 s, quick vs full from the app log (T1 first ✓, X phase-1 end, T2 pick):
    quick X = min(max(T1+3,9),max(T1,18),29.5), T2 ≤ X+9; full X = max(20.5,T1), T2 ≥ X while methods still trying; T2 ≤ 30.
  3 tools/hybridtest.ps1 B9 — WARP stand-in blocked: play/firebaseinstallations/generativelanguage/dl.google.com via main listener,
    Google listener and the real TUN → http 000, fxfail+, wins google/direct/warp unchanged; control with WARP up → WARP win.
    -Engine/-OnlySanctioned for REPROs.
  REPROs tools/appmutants.ps1 (real builds): direct-option-races-all, psiphon-option-runs-direct, full-scan-ignored,
  scan-kind-not-applied, quick-waits-like-full (app); sanctioned-google-route-fallback, sanctioned-direct-fallback (rah-outline).
  Wired: build-test steps (RAH_SUITE net) after «Hybrid app test»; build-test timeout 100 → 120 min.
- Baseline local failures (a26b3f3, PC in Iran) — root causes (evidence in run.log / logs\NN.out.log on the PC):
  10 engine functional: pinned Outline DoH/DoT resolvers (9.9.9.9, AdGuard, DoT 8.8.8.8) all fail = filtered in Iran; «direct dns-only»
     cannot pass DPI; go-shadowsocks2 not built = PC GOPROXY is an offline file cache without that module (local tooling). ENV.
  13 TUN smoke + 15 hybrid e2e: test target www.bbc.com gets an injected non-TLS reply («first record does not look like a TLS
     handshake») = Iranian DPI; the WARP stand-in (dns strategy, -test www.bbc.com) never gets ready → B1/B6 fail. ENV.
  26 layout: test is for the 1024x768 runner screen; PC is 1536x864 logical at 120 DPI (125 %) → no scroll/squeeze expected. ENV.
  27 clean-state «nic-restart»: TEST BUG — counted NIC-restart lines in the whole app.log, which on a used PC holds the owner's
     sessions (lines from 2026-12-13). Fixed: only lines written during the run count.
  28 hybrid app: TEST BUG — read app.log the moment the pill said «● متصل» (TUN up, 07:43:18); the verification/route lines are
     written ~2 s later by design (07:43:19). Fixed: waits ≤ 20 s for them.
  25 notifications «badge_12»: under investigation (rerun).
  The owner's own RahVPN was NOT running during steps 10–28 (gate closed it 07:25; he restarted his 0.11.6-release copy at 07:44:35,
  after step 28) — direct exit in those logs = his own IR IP 5.122.112.28. It overlapped only step 29 (GUI), which is void.
  Owner rule (07:49): the suite never closes his RahVPN — runner -ChatDir C:\RahVPN-build\chat asks him in his chat window and
  waits for «آماده» + his app/TUN gone; tells him when he can reconnect.

### Final state (2026-12-19 09:40 +0330)
- CI: 50448469663 on 325e8fc = ALL GREEN (build-test incl. Direct exit / scan kind / hybrid B9 / app REPROs, unit-go, unit-race,
  unit-stab, worker-test, windows-arm64, windows-universal, suite-report). Fix rounds this session:
  79f8c96 hybrid B9 re-measures only engine-wide wins counters (CI 50445044141: the runner agent's githubapp.com went through the
  TUN → race → direct+1 during the dl.google.com check; http 000 + fxfail+1 are never retried, a real leak answers → fails at once;
  both sanctioned engine REPROs still killed in CI). Same CI run: scantest «silent endpoint = -1 within its timeout» 1496 ms > 1200 once
  on net48 — not reproduced in 50446407481/50448469663 (machine stall); left the bound, added a diagnostic re-measure on failure.
  325e8fc appmutants.ps1 ends with exit 0 (stale $LASTEXITCODE of the last killed mutant failed CI 50446407481 after «ALL APP MUTANTS
  KILLED») + case-sensitive FAIL reason; Count-Mutants case-sensitive (the 2 passing E203 lines «DNS broken» were counted as problems).
  06ca0e1 runner gate: loop var $l shadowed the logs dir $L (PowerShell is case-insensitive) → at 08:36 no network step started and the
  owner was told «done» by mistake; «اماده» (no madda) accepted. Later commit: -Only keeps every build-test «pre» step (06ca0e1 -Only run
  dropped «sing-box config check» → no sb-hybrid.json/sb-nat64.json).
- Local full suite on the PC: unit lanes from b0d5115 run 07:57 (C:\RahVPN-build\full-20261219-0838): pre 01–05,07,08,11 PASS (05
  upstream ciadpi informational FAIL as in CI); lanes 23–31 all PASS, all mutants killed. Network steps: 06ca0e1 run 08:38–09:29
  (-Only network steps; C:\RahVPN-build\full\report.html, results.json, logs\NN.out.log); owner closed his RahVPN himself (08:34 «اماده»).
  12 app smoke PASS · 13 notifications PASS (the old «badge_12» failure did not recur) · 15 clean-state PASS · 16 hybrid app PASS ·
  17 Direct exit PASS (direct-pure exit = own IR IP + mode=direct, psiphon = NL Psiphon IP, nat64 = DE gateway) · 18 scan kind PASS ·
  19 app REPROs: all 7 mutants killed, rc=1 only from the appmutants exit-code bug fixed in 325e8fc · 21/22 package/zip PASS.
  ENV (Iran filtering / PC screen), not loosened: 06 engine functional (pinned DoH/DoT resolvers filtered, dns-only vs DPI,
  shadowsocks key = local GOPROXY lacks go-shadowsocks2; new today: direct-psiphon / outline-psiphon trace not reached in time — Psiphon
  from Iran, likely ENV, unproven) · 09 TUN smoke (www.bbc.com gets a DPI-injected non-TLS reply; also no sb-nat64.json, see -Only) ·
  10 hybrid e2e (WARP stand-in never ready → B1/B6/B8/B9-control fail; B9 WARP-down checks via both listeners PASS; B7 TUN void — no
  sb-hybrid.json because of the -Only bug) · 14 layout (PC screen 1920x1080, test is for the 1024x768 runner) .
  VOID: 20 GUI test — the owner reconnected his own RahVPN at 09:21 during it; stopped by Hark at 09:28.
- Known risk (not fixed): guitest/hybridtest/appmutants/tunsmoke stop aether/sing-box/rah-outline/ciadpi/psiphon BY NAME, not by path
  — on the owner's PC that would also kill his engines if he reconnects mid-run (did not happen today: the GUI test never reached its
  kill lines). Fix idea: filter by ExecutablePath under the repo, like runner.ps1 does for VPN-Engine-v8.
- Test build 2: CI 50448469663 artifact RahVPN-Windows-x64-build → RahVPN-0.11.6-exitprefs-test2-Windows-x64.zip (top folder
  RahVPN-0.11.6-exitprefs-test2), zip sha256 60a370545aed9ff90ba38b0af7e9af9db3b39db1392c007fc8eb60ef64be92e6, exe sha256
  47194e8b79985334649b95e37fc58864c0b3f7eba94484fcc79382c9eac58c2f; on the PC: C:\RahVPN-test\0.11.6-exitprefs-2\ (zip, unzipped,
  SHA256SUMS-Windows.txt). exe contains all six exit/scan labels (UTF-16, checked in the sandbox and on the PC).
  C:\RahVPN-test\0.11.6-exitprefs\ (test build 1) untouched.
- Owner: do not address him by name (asked 09:03 in the PC chat window); he asked the PC chat window be checked every minute during tests.
- NOT done: -Repeat 3 flakiness pass of the unit lanes (see below), merge/tag/release/Telegram (need owner's OK).

## 0.11.9: direct-psiphon 40% phase-2 margin + version bump (2026-12-19 ~10:00 +0330)
- Owner request: «سایفون مستقیم» (direct-psiphon) should win the scan's phase 2 less often. The phase-2 ranking lives in
  src/app/Rah/RaceJudge.cs (RaceJudge.Scored → Score = HTTPS-delay score + bandwidth penalty; RaceJudge.Winner picks among the
  finalists), driven by Engines.cs RaceAsync (phase 2 block). Not in the Rust aether engine (aether only connects; ranking is the app's).
- Change: RaceJudge.PsiphonPhase2Margin = 0.40. In Winner, before the near-tie rule and the foreign-exit preference, direct-psiphon stays
  a contender only if its raw score <= (1 - 0.40) x the best OTHER healthy (stable) finalist; if it is the only healthy finalist it still
  wins (never unconnected). The old x1.5 + 300 demotion on the phase-2 score is removed (the margin replaces it); the same demotion on the
  phase-1 ping (PingKey: finalist pick and no-phase-2 PingWinner) is unchanged. Not applied when the user explicitly chose Direct mode +
  «راه خروج» = «از راه Psiphon (با سرور)» (RaceJudge.PsiphonHandicap(mode, DirectBranch); Engines passes it to the judge). In Auto the
  saved Direct exit is ignored, so the margin applies there. «Psiphon» here = direct-psiphon only (RaceJudge.Unstable), not plain
  psiphon / psiphon-nl / outline-psiphon / WARP-via-Psiphon. Log: phase-2 line says the 40% rule; a held-back direct-psiphon is logged.
- Tests (tools/racetest/P.cs, block «0.11.9»): 30% better → loses (also not rescued by the foreign preference), 50% better → wins,
  exactly 40% → wins, 37.5% → loses, only healthy finalist → wins, margin vs best healthy other, PsiphonHandicap truth table, explicit
  user Psiphon exit → no margin, app wiring check in Engines.cs. Mutants (tools/racemutants.ps1): psiphon-phase2-no-margin,
  psiphon-margin-too-small, psiphon-margin-on-user-choice, psiphon-only-healthy-dropped (all killed locally, net8);
  no-bandwidth-in-score pattern updated; demotion-ignored-in-score retired with the phase-2 demotion it covered.
- Version 0.11.9: src/app/RahVPN.csproj <Version> (exe Product/File/Informational version, window title, About, update check, telemetry
  build id all read it); .github/workflows/rahvpn.yml (rah-outline -X main.version, built-version check '0.11.9*', RahVPN-0.11.9-test*
  folder/zip/artifact names). Branch name unchanged. NOT bumped: android/app/build.gradle.kts (Android versionName 0.11.6, separate
  app, no Android change here), ci/workflows/rahvpn.yml (stale old copy at 0.11.0, not the live workflow).

## 0.11.9b: direct-psiphon phase-2 margin 40% → 60% (2026-12-19 ~10:40 +0330)
- Owner: «برتری سایفون رو ۱.۵ برابر کمتر از الان کن» → required advantage x1.5: RaceJudge.PsiphonPhase2Margin = 0.60 (score <= 0.40 x best other healthy finalist).
  Only-healthy-finalist and explicit user Psiphon exit rules unchanged. Version stays 0.11.9.
- Tests: 30% and 50% (REPRO: won under 40%) lose, exactly 60% and 70% win, 57.5% loses, 62% vs masque wins, 44% held back; mutant psiphon-margin-too-small now 0.40.

## 0.11.9c: E301 «مسیر خارج قطع است» → مسابقهٔ تازه بدون همان روش (2026-12-19 ~11:00 +0330)
- Field (owner's screenshot, 0.11.9 test build, Auto): wg-nat64-fi won (in-tunnel 132 ms, 10:36:02); 10:38:41 E301; DropDiag: Wi-Fi Up,
  gateway 2 ms, domestic 43 ms, engine port 0 ms → Route («اینترنت داخلی و موتور سالم‌اند؛ مسیر خارج (فیلتر یا سرور روش) قطع است»).
  Then «ترمیم سریع» restarted the same engine at 10:38:54 and 10:39:08 (TUN up, 8 Kb/s down, 0 up). Root cause: the DropDiag verdict
  was only a log line (LinkHealth never knew), and the following auto-reconnect race re-ran every method, so the dead wg-nat64-fi (its
  handshake/short probe still pass the filter, best phase-1 ping) could win again.
- Fix:
  DropDiag.Start(..., verdict) — callback after the log line, off the UI thread (VerdictOf(line): the line ends with «→ Explain(v)»;
  abandoned/failed = Unknown). MainForm.OnDropVerdict (UiPost, ignored if connGen changed or verdict != Route) → ApplyRouteCut →
  LinkHealth.RouteCut(now); a verdict landing during a probe/engine restart is kept (routeVerdictGen) and applied by the watchdog after it.
  LinkHealth (pure): after RouteCut no more same-engine restarts; Act.Reconnect as soon as the tunnel was RestartAfterSec without data and
  RestartGap (Psiphon setup gap) after the last restart; AutoReconnectAllowed cap unchanged (cap full → old quick repair). Data back,
  network down/change and Begin clear the verdict. CutReconnect flags a route-cut reconnect. WiFi/Isp/Engine/Unknown: unchanged.
  MainForm.NoDataReconnect (every watchdog Reconnect): on CutReconnect → RouteCuts.Shared.Cut(method, connUplink) unless the last race had
  one method (Tunnel.LastRaceSize <= 1, fixed method without alternative), log «مسیر خارج قطع است → بدون ترمیم بی‌فایده، مسابقهٔ تازه بدون
  wg-nat64-fi (10 دقیقه)», and EndpointScan.ForgetPeer(ScanKey, ScanPeer) drops the dead scanned endpoint from scan-cache.txt (that key only).
  RouteCuts (RaceJudge.cs, pure): cooldown 600 s, per physical uplink (other network = no exclusion; unknown = same); Filter in RaceAsync
  before any engine starts; all methods cut → all run (never unconnected); single-candidate list untouched. ScanPlan.KeyOf / Forget.
- Tests: stabtest block «0.11.9 fix: E301 … route cut» (REPRO old = 2 restarts then reconnect @28.5; new = Reconnect @6, no restart;
  RouteCut returns Reconnect when due; Psiphon gap respected; cap full → restart; stale verdict; data back / network change / new tunnel
  clear it; no verdict = old sequence; MainForm wiring). racetest block «0.11.9 fix (E301…)» (REPRO judge picks wg-nat64-fi without the
  filter, not with it; cooldown 599/600 s; other uplink; all-cut fallback; single method; scan-cache Forget/KeyOf; Engines wiring).
  scantest: Forget for its key only + KeyOf. tuntest: VerdictOf (field line → Route, round trip, abandoned → Unknown), verdict callback
  (Route delivered; abandoned → Unknown); wiring string updated to the new DropDiag.Start call.
  Mutants: stabmutants +9 (route-cut-*), patterns of no-auto-reconnect / repair-while-network-down updated for the new lines;
  racemutants +5 (route-cut-*); scanmutants +2 (route-cut-endpoint-*). No tuntest mutant script exists (DropDiag has none).
- Verified in the Linux sandbox (net8, dotnet 8.0.4xx + pwsh 7.4): stabtest / tuntest / scantest / racetest pass; all 16 new mutants +
  the 2 re-patterned ones killed; app builds (net48, EnableWindowsTargeting). Not run locally: net48 test runs, full mutant scripts, GUI/app tests (CI).
