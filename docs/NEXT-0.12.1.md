# NEXT — RahVPN 0.12.1 (Windows), branch feature/0.12.1 — newest state at the top

Read docs/HANDOFF-0.12.1.md first (rules, scope, STATUS LOG).

## State 2026-12-24 13:05
- Owner's connect-failure review done (see STATUS LOG 13:00); fixes + tests pushed WITHOUT [skip ci] for the full CI. Next: watch it (wstest flake
  fix, Best-method gate in build-test, uitest in unit-stab), look at gui-shots 09-mode-*-off / 04-result / ui-shots, then zips → /workspace/rahvpn/out-0121/.

## State 2026-12-24 12:55
- Fix commit pushed WITHOUT [skip ci] (uitest fonts, netBest on Shown, NETBEST GUI gate). Next: watch the full CI run; every job green; look at
  gui-shots 09-mode-*-off (netBest two lines, info line under it), 04-result / 07-reconnected (usage «مصرف 12.3 MB» left-to-right), ui-shots-unit-stab;
  then zips x64 / arm64 / universal + SHA256SUMS.txt → /workspace/rahvpn/out-0121/.

## State 2026-12-24 12:10
- All local tests + mutants green (see STATUS LOG). Full CI started on this push: check every job; look at gui-shots (04-result: usage under
  «مدت اتصال»; 06-disconnected / 09-mode-*-off: «بهترین روش روی این شبکه») and ui-shots-unit-stab (net-best.png, session-usage.png);
  then zips x64 / arm64 / universal + SHA256SUMS.txt → /workspace/rahvpn/out-0121/.

## State 2026-12-24 11:30
- Code for items 1–7 + tests in place (see STATUS LOG). Next: netmutants all killed locally (a few re-runs pending), wsmutants new ones
  locally (needs the 4 Linux-only path checks skipped locally), then ONE full CI run, look at gui-shots / ui-shots-unit-stab, zips.

## State 2026-12-24 10:40
- 22d644b has code for items 1–7 (see HANDOFF STATUS LOG); app compiles. Next: local runs of racetest/freetest/stabtest/wstest + mutants, then tools/nettest +
  netmutants.ps1 + CI job unit-net (NetMemory / FastPath / FastResume / WarmPlan / SessionUsage + wiring), GUI shots, one full CI, zips.

## State 2026-12-24 10:05
- Done: branch + version 0.12.1 + docs.
- Next, in order: item 1 (0-of-0, port of pro-panels RaceProbe.Phase2Async + racetest/racemutants), item 2 (TunTeardown.RecentTeardown +
  MainForm wait, FreeProbe failure kinds + freetest/freemutants/stabtest/stabmutants), item 3 (WarpscoutScan dead-key memory + wstest/wsmutants),
  items 4–7 (new NetMemory / FastResume / WarmBackup / SessionUsage logic in a new tools/nettest + netmutants.ps1 + CI job unit-net),
  GUI screenshots, one full CI, zips → /workspace/rahvpn/out-0121/.
- Local toolchain: /workspace/work/tools/dotnet (8.0.428) + /workspace/work/tools/pwsh (7.4.6) — `export PATH=/workspace/work/tools/dotnet:/workspace/work/tools/pwsh:$PATH`.
