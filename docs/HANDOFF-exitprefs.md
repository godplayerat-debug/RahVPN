# Handoff: exit-prefs (branch feature/exit-prefs-0.11.6, from feature/telemetry-update 5ee7dcd) — WIP

Rules: no merge/tag/release/Telegram; never touch dev; git identity godplayerat-debug only. CI not yet run on this branch.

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
