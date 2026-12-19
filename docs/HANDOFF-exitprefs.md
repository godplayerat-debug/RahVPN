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
- Baseline local full suite (a26b3f3, C:\RahVPN-build\full\runner.ps1, started 06:09): steps 03–15/17–21 ok; step 16 «Method race»
  TIMEOUT at the runner's 600 s cap (all mutants that ran were killed; 3 left unrun). Owner's RahVPN closed gracefully by the gate 07:25
  (app data backed up to C:\RahVPN-test\appdata-backup-20261219-0725). Final result: (pending)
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
