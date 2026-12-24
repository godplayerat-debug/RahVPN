# HANDOFF — RahVPN 0.12.1 (Windows) — branch feature/0.12.1

Created 2026-12-24 10:05 Tehran (+03:30). Base = released Windows tag **windows-v0.12.0 (0f5f22e)**. Version 0.12.1 (log line «نسخهٔ برنامه: 0.12.1+<sha>»).
Read with docs/NEXT-0.12.1.md (what is left, in order).

## Owner rules (this round)
- Windows only (no Android builds). Complete and clean: unit tests + mutation tests (every mutant killed) for every new/changed logic and a full
  green «RahVPN build and test» before delivery; no quick untested builds. WIP commits carry `[skip ci]`.
- Free config («کانفیگ رایگان») stays manual-only (never in Auto). Psiphon behaviour unchanged. WARP exit «IR» from inside Iran is normal.
- Persian UI text; the name is written «RahVPN».
- NOT in this branch (owner removed them entirely): BPB panel / «پنل‌ها» page / «گزینه‌های حرفه‌ای» pro section (abandoned branch
  feature/pro-panels-0.12.2, head 76acaff). Only general fixes are ported from it, by reading its diffs.
- UI changes: GUI screenshots from CI, looked at for overflow / truncation.
- Something loops more than twice → stop and report.
- Git identity godplayerat-debug <godplayerat@gmail.com>; never touch main / README / tags / releases / notifications / Telegram.

## Batch 1 scope
1. «0 از 0» (stage 2 «ناپایدار (موفق 0 از 0، دانلود 0 …)» in Auto): keep the delay samples when the download runs out of time; download gets
   only the time left before the cap (skipped below 300 ms); a connect too slow for the test = one failed sample.
2. Manual connect within ~10 s of a disconnect waits for the internet like the auto-reconnect; each stage-1 handshake failure classified
   (DNS, refused, route, TLS cut, timeout, other) in the stage-1 log line.
3. Dead scans: warpscout MASQUE keys that return 0 passed on this network again and again are skipped (per-network memory, expires);
   find-sni does not run again on a network where it already failed.
4. Fast resume after sleep / wake or a network change.
5. Instant switch to a warm backup method when the active tunnel drops (no full rescan); full connect only if the backup fails.
6. «بهترین روش روی این شبکه» per network (Wi-Fi SSID / adapter) on the connect screen; tried first.
7. Live speed (already there) + session data-usage counter in the UI.

## STATUS LOG (newest first)
- 2026-12-24 ~13:00: CI 51545831877 (ac3ecfb): worker-test / unit-go / unit-net / unit-cf / unit-free green; build-test FAILED in wstest
  (attempt 1 of this failure) «dead: a new SNI clears the marks»: test-only race — the net-Y / net-W calls started background find-sni
  searches that were not awaited, so the one-at-a-time guard (sniSearching) skipped the net-U search → wstest now awaits them. GUI test did
  not run on that build (steps after the failure skipped). unit-race / unit-stab still running when superseded.
  OWNER REQUEST (0.12.2+ae44840 from the pro-panels branch does not connect at all): ported pieces re-diffed against windows-v0.12.0:
  * Phase 2 (RaceProbe.Phase2Async): same cap as 0.12.0 (budget.Left / plan + 3 s); the delay test is capped at the cap and returns its
    samples on cancel (DelayTestAsync breaks, never throws); a finished test scores its own samples, only an unfinished / empty one = one lost
    sample (0.12.0 scored an EMPTY list whenever delay + download missed the cap). Judge / winner code unchanged; with every finalist unstable
    0.12.0's «best ping» pick still applies. New racetest REPRO: two finalists through local SOCKS, the real DelayTestAsync + BandwidthAsync via
    Phase2Async with the race's cap, scored like RaceAsync → both stable, winner = the fast one. New racemutants q2-samples-always-lost,
    q2-phase2-scored-as-failed (killed).
  * Wait after a disconnect: FIXED two things that could add a ≤ 10 s wait (never a block; the wait is capped at ReadyBeforeRaceMs and the
    connect always goes on): Tunnel.Teardown stamped after EVERY teardown, also a connect that failed before any TUN → now only when a TUN
    was there (`bool tunWas = singBox != null || TunPresent();` before Dispose); RecentTeardown treated any clock that went back as recent
    → now only within 10 s either way. A first connect in a new run never waits (no stamp). stabtest REPRO «first manual connect in a new run
    → no wait» + clock-back checks; nettest wiring checks (stamp only with a TUN; wait gated by RecentTeardown, capped, never throws);
    mutants q1-clock-back-unbounded / q1-clock-back-never, eng-stamp-without-tun / eng-tun-checked-after-dispose / mf-wait-every-connect /
    mf-wait-blocks-connect (all killed).
  * Stage-1 failure kinds (FreeProbe.KindOf / HsSummary): «کانفیگ رایگان» stage-1 log text only; success path unchanged (manual-only mode).
  * Nothing BPB in this branch's diff vs windows-v0.12.0 (BpbWarp scan files are the released 0.12.0 ones, untouched). Files changed only on
    pro-panels and NOT here: TunCheck.cs (trace read stops at «Complete()» + throws on a cut body — the in-tunnel check every method passes),
    SingBoxConfig.cs (remote-DNS server / engine-host DNS rule), RoutePlan.cs, Methods.cs, Mode.cs, Errors.cs, UiText.cs, FreeConfig.cs —
    the likeliest places for a total connect failure in 0.12.2 (not verified: that branch is out of scope).
  Local (net8): racetest (3/3 runs green; one load-timing flake of the existing «silent tunnel fails within its timeout» check under
  parallel load), stabtest, nettest, freetest OK; wstest only the 4 known Linux path checks; new mutants all killed.
- 2026-12-24 ~12:45 (new agent, picked up 4f81aab): CI 51534436612 rest of the jobs: build-test, unit-race, windows-arm64, suite-report green
  (universal skipped because unit-stab failed). 4f81aab checked: (a) uitest's old «item 6: hints fit one line under the combo» check had been
  switched to 7.5 pt by mistake (the netBest measurement right below still used 8 pt) → hints back to 8 pt, netBest measured at its 7.5 pt font;
  (b) GUI shots of that run: «بهترین روش روی این شبکه» was NEVER shown (09-mode-*-off after a WireGuard connect) — NetWatch.Start runs in the
  constructor before the handle exists, so its SsidChanged post (UiPost) was dropped and nothing re-read NetMemory on a fresh start → fix:
  `Shown += (s, e) => ShowNetBest();` + nettest REPRO check + netmutant mf-netbest-not-on-shown; guitest logs «NETBEST <mode> shown=…» on each
  fresh start and a new enforced build-test step «Best-method gate» fails when it is not shown after a connect on the runner. Usage text in
  04-result was «KB 7 ↑ KB 15 ↓ مصرف» (reversed) → 4f81aab's single total with an LRM. Local (net8): nettest 94 OK, netmutants 141/141
  killed, stabtest / freetest / racetest OK (racetest: one timing flake «delay test samples…» under load, OK on re-run), uitest + app compile
  (uitest only runs on Windows), workflowtest OK, gate script checked on synthetic logs. Next: ONE full CI run on this commit.
- 2026-12-24 12:45: CI 51534436612 (5757ccf): unit-net / unit-go / unit-cf / unit-free / worker-test green; unit-stab FAILED in uitest (attempt 1
  of this failure): two lines at 8 pt = 38 px > 30 px label; «مصرف ↓ 99.9 MB ↑ 99.9 MB» 134 px > 122 px; the CI shot also showed «MB 99.9»
  (RLM marks put the number on the RTL side). Fixes: netBest 7.5 pt, 38 px high, info / error line moves down 8 px while it is shown (ShiftInfo,
  kept through Arrange); usage = one total «مصرف <LRM>12.3 MB», not passed through UiText.Isolate. nettest / netmutants / uitest updated.
  build-test and unit-race still running on that run.
- 2026-12-24 12:10: warm switch after an engine death takes the TUN down FIRST (stability rule + GUI engine-kill gate «routes gone ≤ 1.5 s»),
  and StopTun runs off the UI thread (Task.Run) in SwitchToWarmAsync. Local, all green on net8: racetest, stabtest, freetest, nettest (wstest:
  only the 4 known Linux path checks). Mutants killed locally: all 133 net, new race 13, stab 6, free 17 + 7 re-run, ws 22 (ws with the 4 Linux
  path checks skipped in a throw-away worktree only). All mutant patterns of every *mutants.ps1 still found in the sources.
  Next: ONE full CI run (this commit, no [skip ci]).
- 2026-12-24 11:30: local runs (net8; Linux can't run net48 / WinForms): racetest, freetest, stabtest OK; wstest has 4 path checks that fail on Linux
  only (Windows '\' paths; same 4 fail on the base 0f5f22e) — CI decides. New mutants of 22d644b killed locally: race 12/12, stab 6/6, free 17/17.
  Fixes: stabtest «auto-reconnect waits for system DNS» looked up the first ConnectOnce(true) (ConnectLoop now has its own) → searched after the wait;
  stage 2 scores Phase2Result.Samples (an unfinished delay test = one lost sample, never «0 از 0») + racetest check + mutant q2-unfinished-delay-empty.
  Item 6 UI: netBest label two lines (8 pt, 298..328, NetMemory.Text = network ⏎ method • successes), moves with the body scroll / squeeze (was a
  fixed form control over the scroll body). Item 7: SessionUsage.Bytes ≤ 7 chars (3 significant digits) so «مصرف ↓ … ↑ …» fits the half card.
  New tools/nettest (NetMemory / FastPath / FastResume / WarmPlan / SessionUsage + wiring as text) + tools/netmutants.ps1 (130 mutants) + CI job
  unit-net (gates universal zip + report); uitest: fit checks + shots net-best / session-usage (ui-shots uploaded from unit-stab), uimutant.
  NOTE (pre-existing, not fixed): in several *mutants.ps1 tables an entry written `'a' + "`n", 'b'` is parsed by PowerShell as 4 array items
  (comma binds tighter than +); 2-part «line + newline → ''» ones still mutate the same way by accident. netmutants wraps them in ( ).
- 2026-12-24 10:40: WIP 22d644b (items 1–7 code, untested) picked up by a new agent; app compiles on Linux (EnableWindowsTargeting, dotnet 8.0.428).
  Next: run racetest/freetest/stabtest/wstest + mutants (net8 locally), write tools/nettest + netmutants.ps1 + CI job unit-net.
- 2026-12-24 ~10:10: WIP commit 22d644b [skip ci] — code for all 7 items + racetest/freetest/stabtest/wstest checks and mutants (previous agent; quota ran out before any test run).
- 2026-12-24 10:05: branch feature/0.12.1 created from windows-v0.12.0; version 0.12.1 (csproj, workflow version check, rah-outline -X main.version,
  zip names RahVPN-0.12.1-test-*). Docs created.
