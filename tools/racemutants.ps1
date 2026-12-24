# 0.11.4/0.11.5-test: each race test must fail without the part it covers. Builds tools/racetest against mutated copies of RaceJudge.cs / RaceProbe.cs.
# Tests-plus (exit-prefs 0.11.6): every mutant is built once in its own copy of the test project (no shared obj/, so builds can run
# in parallel) and run with RAH_FAILFAST=1 (stops at the first failing check: same killed/survived verdict, no wait for the slow
# real-socket checks after it). -Jobs 1 = the old one-at-a-time order. Nothing about which mutants exist or what kills them changed.
param([string[]]$Only, [int]$Jobs = [Math]::Max(1, [Math]::Min(4, [Environment]::ProcessorCount)))
$ErrorActionPreference = 'Stop'
$files = @{ judge = 'src/app/Rah/RaceJudge.cs'; probe = 'src/app/Rah/RaceProbe.cs'; gate = 'src/app/Rah/TunGate.cs'; rec = 'src/app/Rah/EngineRecovery.cs'; eng = 'src/app/Rah/Engines.cs'
  sg = 'src/app/Rah/ScanGate.cs'; wsscan = 'src/app/Rah/WarpscoutScan.cs'
  mf = 'src/app/Rah/MainForm.cs'; me = 'src/app/Rah/Methods.cs'; own = 'src/app/Rah/OwnLeftovers.cs'
  fast = 'src/app/Rah/FastReconnect.cs'; err = 'src/app/Rah/Errors.cs' }
# 0.12.0-e203: 'eng' is not compiled by racetest; its wiring checks read the mutated copy named in <mutant>/rah-src-override.txt
$props = @{ judge = 'RaceJudgeSrc'; probe = 'RaceProbeSrc'; gate = 'TunGateSrc'; rec = 'EngineRecoverySrc'; eng = $null; sg = 'ScanGateSrc'; wsscan = $null; mf = $null; me = $null; own = 'OwnLeftoversSrc'; fast = 'FastReconnectSrc'; err = $null }
# 0.12.0-throttle: 'sg' (ScanGate.cs) is compiled by racetest; 'wsscan' is wiring-only (read through rah-src-override.txt like 'eng'); 0.12.3: 'bpbscan' gone
$mutants = [ordered]@{
  'first-connected-wins' = @('judge', 'if (finalists == null || finalists.Count == 0) return null;', 'if (finalists == null || finalists.Count == 0) return null; return finalists.OrderBy(e => e.ConnectedAt).First();')
  'phase1-ends-at-first-connect' = @('judge', 'if (end < MinPhase1) end = MinPhase1;', '')
  'no-family-grouping' = @('judge', '.Select(g => g.OrderBy(PingKey).ThenBy(e => e.ConnectedAt).First())', '.SelectMany(g => g)')
  'no-stability-check' = @('judge', 'if (good.Count == 0 || success < MinSuccess)', 'if (good.Count == 0)')
  'no-jitter-penalty' = @('judge', 'return median + 0.5 * sd +', 'return median + 0 * sd +')
  'no-foreign-preference' = @('judge', 'if (preferForeign && !best.Foreign)', 'if (false)')
  # 0.11.5
  'loss-penalty-on-4-samples' = @('judge', 'double loss = samples.Count >= MinSamplesForLoss ? (1 - success) * 1000 : 0;', 'double loss = (1 - success) * 1000;')
  'no-bandwidth-in-score' = @('judge', 'e.Score = e.DelayPart + e.BwPart;', 'e.Score = e.DelayPart;')
  'no-near-tie-rule' = @('judge', '.OrderByDescending(e => e.Warp).ThenBy(e => e.ConnectedAt).First();', '.OrderBy(e => e.Score).First();')
  'no-phase1-cap' = @('judge', 'if (end > cap) end = cap;', '')
  'phase1-past-hard-cap' = @('judge', 'if (Total.HasValue) { var hard = Total.Value - Reserve; if (end > hard) end = hard; }', '')
  'phase2-ignores-budget' = @('judge', 'var left = Left(t1);', 'var left = TimeSpan.FromSeconds(30);')
  'manual-modes-old-deadlines' = @('judge', 'internal TimeSpan ConnectDeadline(Mode mode) => Total.HasValue ?', 'internal TimeSpan ConnectDeadline(Mode mode) => false ?')
  'unlimited-gets-a-cap' = @('judge', 'internal TimeSpan? Total => Level.TotalSec > 0 ?', 'internal TimeSpan? Total => Level.TotalSec >= 0 ?')
  'no-bandwidth-step-limit' = @('judge', 'var bw = rest - delay; if (bw > MaxBandwidth) bw = MaxBandwidth;', 'var bw = rest - delay;')
  'bandwidth-no-time-limit' = @('probe', 'cts.CancelAfter(left);', '')
  'bandwidth-no-fallback-host' = @('probe', 'foreach (var (host, path) in targets)', 'foreach (var (host, path) in new[] { targets[0] })')
  'tun-before-socks-verify' = @('gate', 'if (!pre)', 'if (false)')
  'no-tun-teardown-on-fail' = @('gate', ('			await StopTun().ConfigureAwait(false);' + "`n" + '			LastWhy ??='), '			LastWhy ??=')
  # 0.12.0-e203: 'long-post-tun-window' retired — the 20 s bound now lives in PostTun.WindowMs ('e203-window-uncapped'), the gate's Math.Min with
  # PostTunMaxMs became an equivalent mutant; the caller's cap is covered by 'e203-gate-ignores-caller-cap'
  'e102-give-up-at-budget' = @('judge', 'return legacy > sel ? legacy : sel;', 'return sel;')
  'e102-late-first-waits' = @('judge', 'if (end < first) end = first;', '')
  # 0.11.6
  'foreign-old-tolerance' = @('judge', 'foreign <= best * ForeignTolerance + ForeignSlackMs', 'foreign <= best * 1.5')
  'no-foreign-finalist' = @('judge', 'if (f != null) top[k - 1] = f;', '')
  'ping-pick-ignores-foreign' = @('judge', 'var f = byPing.FirstOrDefault(e => e.Foreign && e.Ping >= 0);', 'Entry f = null;')
  'foreign-from-label-only' = @('judge', 'if (string.IsNullOrWhiteSpace(loc)) return methodForeign;', 'return methodForeign;')
  'connect-wait-ignored' = @('judge', 'var legacy = ConnectWaitSec > 0 ? TimeSpan.FromSeconds(ConnectWaitSec) : Legacy(mode);', 'var legacy = Legacy(mode);')
  'tun-up-ui-missing' = @('gate', 'try { OnTunUp?.Invoke(c); } catch { }', '')
  # 0.12.0-test: 'last-candidate-torn-down' retired with KeepLast (the rule is now the opposite: no TUN without data → 'keep-last-without-data')
  'tun-up-ui-after-slow-work' = @('gate', ('				try { OnTunUp?.Invoke(c); } catch { }' + "`n" + '				if (AfterTunUp != null) await AfterTunUp(c, ct).ConfigureAwait(false);'), ('				if (AfterTunUp != null) await AfterTunUp(c, ct).ConfigureAwait(false);' + "`n" + '				try { OnTunUp?.Invoke(c); } catch { }'))
  'end-to-end-single-host' = @('probe', 'foreach (var (h, p) in targets)', 'foreach (var (h, p) in new[] { targets[0] })')
  # 0.11.6 exit-prefs
  'direct-psiphon-not-demoted' = @('judge', 'Unstable(name) && v >= 0 && !double.IsInfinity(v)', 'false && v >= 0 && !double.IsInfinity(v)')
  'demotion-ignored-in-phase1' = @('judge', 'static int PingKey(Entry e) => e.Ping < 0 ? int.MaxValue : (int)Demote(e.Name, e.Ping);', 'static int PingKey(Entry e) => e.Ping < 0 ? int.MaxValue : e.Ping;')
  # 0.11.9: 'demotion-ignored-in-score' retired with the 1.5x + 300 phase-2 score demotion it covered (replaced by the phase-2 margin below, now 60%)
  'no-family-foreign-preference' = @('judge', 'foreach (var fam in ForeignFirstFamilies)', 'foreach (var fam in new string[0])')
  'direct-auto-no-foreign' = @('judge', 'mode == Mode.Auto || (mode == Mode.Direct &&', 'mode == Mode.Auto || (false &&')
  'full-scan-ignored' = @('judge', 'var fe = Total.HasValue ? Total.Value - Reserve - Phase2Room : first + FullUnlimitedWait;', 'var fe = first + LateGrace;')
  'full-scan-no-phase2-room' = @('judge', 'Total.Value - Reserve - Phase2Room', 'Total.Value - Reserve')
  'full-scan-few-finalists' = @('judge', 'internal int Finalists => Full ?', 'internal int Finalists => false ?')
  'scan-kind-not-parsed' = @('judge', '		var t = (v ?? "").Trim();', '		return Default; var t = (v ?? "").Trim();')
  # 0.11.9: direct-psiphon wins phase 2 only when >= 60% better (was 40%) than the best other healthy finalist, except the user's explicit Psiphon exit
  'psiphon-phase2-no-margin' = @('judge', '		if (psiphonHandicap)', '		if (false)')
  'psiphon-margin-too-small' = @('judge', 'psiphonScore <= bestOther * (1 - PsiphonPhase2Margin)', 'psiphonScore <= bestOther * (1 - 0.40)')
  'psiphon-margin-on-user-choice' = @('judge', 'internal static bool PsiphonHandicap(Mode mode, string directBranch) => !(mode == Mode.Direct && directBranch == "psiphon");', 'internal static bool PsiphonHandicap(Mode mode, string directBranch) => true;')
  'psiphon-only-healthy-dropped' = @('judge', '			if (other != null)', '			if (other == null) return PingWinner(finalists.Where(e => !Unstable(e.Name)).ToList()) ?? finalists[0];' + "`n" + '			if (other != null)')
  # 0.11.9 E301 route cut: a method whose foreign route was cut (DropDiag Route) sits out the races on that network for 10 minutes
  'route-cut-not-excluded' = @('judge', 'var keep = all.Where(c => !cut.Contains(name(c))).ToList();', 'var keep = all.ToList();')
  'route-cut-all-excluded-unconnected' = @('judge', 'if (keep.Count == 0) { allCut = true; return all.ToList(); }', 'if (keep.Count == 0) { allCut = true; return keep; }')
  'route-cut-single-method-excluded' = @('judge', 'if (all.Count <= 1 || cut == null || cut.Count == 0) return all.ToList();', 'if (cut == null || cut.Count == 0) return all.ToList();')
  'route-cut-never-expires' = @('judge', 'foreach (var k in cuts.Where(kv => now - kv.Value.At >= TimeSpan.FromSeconds(CooldownSec)).Select(kv => kv.Key).ToList()) cuts.Remove(k);', '')
  'route-cut-any-network' = @('judge', 'if (kv.Value.Uplink == null || uplink == null || kv.Value.Uplink == uplink) r.Add(kv.Key);', 'r.Add(kv.Key);')
  # 0.12.0-test stability rule: «connected» only after the in-tunnel data check; never a TUN without a working engine (EngineRecovery)
  'keep-last-without-data' = @('gate', 'if (r != null) { try { OnConnected?.Invoke(c); } catch { } return (c, r); }', 'if (r != null || (tunUp && i + 1 >= ranked.Count)) { try { OnConnected?.Invoke(c); } catch { } return (c, r); }')
  'connected-before-data-check' = @('gate', ('				tunUp = AnyTunUp = true;' + "`n"), ('				tunUp = AnyTunUp = true; try { OnConnected?.Invoke(c); } catch { }' + "`n"))
  'recovery-tun-stays-up' = @('rec', ('		await StopTun().ConfigureAwait(false);' + "`n" + '		TunDown = true;' + "`n" + '		Log?.Invoke("TUN and its routes removed'), '		Log?.Invoke("TUN and its routes removed')
  'recovery-cap-keeps-tun' = @('rec', '		// 1) the TUN comes down first, always', ('		if (budget.Count(now) >= RecoveryBudget.Max) return Outcome.CapReached;' + "`n" + '		// 1)'))
  'recovery-wait-before-tun-down' = @('rec', '		// 1) the TUN comes down first, always', ('		if (budget.Count(now) > 0) await Delay(RecoveryBudget.WaitMs[Math.Min(budget.Count(now), 2)], ct).ConfigureAwait(false);' + "`n" + '		// 1)'))
  'recovery-uncapped' = @('rec', 'if (n >= Max) return false;', '')
  'recovery-no-backoff' = @('rec', 'waitMs = last.HasValue && now - last.Value < TimeSpan.FromSeconds(QuietSec) ? WaitMs[Math.Min(n, WaitMs.Length - 1)] : 0;', 'waitMs = 0;')
  'recovery-window-never-rolls' = @('rec', 'while (taken.Count > 0 && now - taken.Peek() >= TimeSpan.FromSeconds(WindowSec)) taken.Dequeue();', '')
  'recovery-no-socks-check' = @('rec', '		if (!socks) return Outcome.EngineDown;', '')
  'recovery-socks-not-polled' = @('rec', 'tick = null; mayLaunch = true;', 'tick = null; mayLaunch = false;')
  'recovery-single-engine-try' = @('rec', 'for (int i = 0; i < EngineTries && !socks && !(GiveUp?.Invoke() ?? false); i++)', 'for (int i = 0; i < 1 && !socks && !(GiveUp?.Invoke() ?? false); i++)')
  'recovery-no-engine-backoff' = @('rec', 'if (i > 0) await Delay(BackoffMs[Math.Min(i - 1, BackoffMs.Length - 1)], ct).ConfigureAwait(false);', '')
  'recovery-no-tun-check' = @('rec', '		if (tun) return Outcome.Recovered;', '		return Outcome.Recovered;')
  'recovery-tun-fail-keeps-tun' = @('rec', ('		if (tun) return Outcome.Recovered;' + "`n" + '		await StopTun().ConfigureAwait(false);'), '		if (tun) return Outcome.Recovered;')
  'recovery-tun-after-cancel' = @('rec', ('		ct.ThrowIfCancellationRequested();' + "`n" + '		bool tun = false;'), '		bool tun = false;')
  'recovery-socks-error-counts-ok' = @('rec', 'catch (Exception) { return false; } // a probe that failed', 'catch (Exception) { return true; } // a probe that failed')
  # 0.12.0-test fast recovery (owner request 2026-12-20): no backoff on the first two recoveries, short retry backoff, last good endpoint first,
  # hedged SOCKS check with a hard per-probe cap, give up on a route-cut verdict
  # 0.12.0-e203c
  'e203c-wait-without-quiet' = @('rec', 'waitMs = last.HasValue && now - last.Value < TimeSpan.FromSeconds(QuietSec) ? WaitMs[Math.Min(n, WaitMs.Length - 1)] : 0;', 'waitMs = WaitMs[Math.Min(n, WaitMs.Length - 1)];')
  'e203c-quiet-from-first' = @('rec', 'taken.Enqueue(now); last = now;', 'taken.Enqueue(now); last ??= now;')
  'e203c-quiet-too-long' = @('rec', 'internal const double QuietSec = 60;', 'internal const double QuietSec = 120;')
  'e203c-quiet-too-short' = @('rec', 'internal const double QuietSec = 60;', 'internal const double QuietSec = 30;')
  'recovery-old-budget-waits' = @('rec', 'internal static readonly int[] WaitMs = { 0, 0, 3000 };', 'internal static readonly int[] WaitMs = { 0, 3000, 10000 };')
  'recovery-old-retry-backoff' = @('rec', 'internal static readonly int[] BackoffMs = { 1000, 3000 };', 'internal static readonly int[] BackoffMs = { 2000, 5000 };')
  'recovery-restart-ignores-try' = @('rec', 'try { await RestartEngine(i, ct).ConfigureAwait(false); }', 'try { await RestartEngine(0, ct).ConfigureAwait(false); }')
  'recovery-first-try-stale-endpoint' = @('rec', 'if (attempt <= 0) return args.Contains(nq) ? args.Replace(nq, q) : args;', 'if (attempt <= 0) return args;')
  'recovery-retry-same-endpoint' = @('rec', 'return args.Contains(q) && !args.Contains(nq) ? args.Replace(q, nq) : args;', 'return args;')
  'recovery-socks-sequential' = @('rec', 'SocksPollMs = 400, SocksInFlight = 3,', 'SocksPollMs = 400, SocksInFlight = 1,')
  'recovery-probe-uncapped' = @('rec', 'if (await Task.WhenAny(t, Task.Delay(probeMs)).ConfigureAwait(false) != t) { _ = t.ContinueWith(x => { _ = x.Exception; }, TaskScheduler.Default); return false; }', '')
  'recovery-giveup-ignored-in-check' = @('rec', 'SocksWaitMs, SocksInFlight, Delay, ct, GiveUp)', 'SocksWaitMs, SocksInFlight, Delay, ct)')
  'recovery-giveup-retries' = @('rec', 'for (int i = 0; i < EngineTries && !socks && !(GiveUp?.Invoke() ?? false); i++)', 'for (int i = 0; i < EngineTries && !socks; i++)')
  'recovery-check-ignores-stop' = @('rec', 'if (stop != null && stop()) return false;', '')
  # 0.12.0-e203: post-TUN data-check window by method type / measured speed (was a fixed 8 s), E203 text by cause, demotion after a data-check failure
  'e203-old-fixed-8s-window' = @('gate', 'internal const int BaseMs = 12000, EngineFloorMs = 15000, PsiphonFloorMs = 20000, MaxMs = 20000;', 'internal const int BaseMs = 8000, EngineFloorMs = 8000, PsiphonFloorMs = 8000, MaxMs = 8000;')
  'e203-base-below-dns-timeout' = @('gate', 'internal const int BaseMs = 12000,', 'internal const int BaseMs = 8000,')
  'e203-no-psiphon-floor' = @('gate', 'psiphon ? PsiphonFloorMs : engineOrHybrid', 'psiphon ? BaseMs : engineOrHybrid')
  'e203-no-engine-floor' = @('gate', 'engineOrHybrid ? EngineFloorMs : BaseMs', 'engineOrHybrid ? BaseMs : BaseMs')
  'e203-not-scaled-by-speed' = @('gate', 'if (preMs > 0) w = Math.Max(w, preMs * PreFactor + PreSlackMs);', '')
  'e203-window-uncapped' = @('gate', 'return (int)Math.Min(w, MaxMs);', 'return (int)w;')
  'e203-gate-ignores-floor' = @('gate', 'PostTun.WindowMs(FloorMs?.Invoke(c) ?? 0, preMs)', 'PostTun.WindowMs(0, preMs)')
  'e203-gate-ignores-speed' = @('gate', 'PostTun.WindowMs(FloorMs?.Invoke(c) ?? 0, preMs)', 'PostTun.WindowMs(FloorMs?.Invoke(c) ?? 0, 0)')
  'e203-gate-ignores-caller-cap' = @('gate', 'PostTun.WindowMs(FloorMs?.Invoke(c) ?? 0, preMs), cap)', 'PostTun.WindowMs(FloorMs?.Invoke(c) ?? 0, preMs), PostTunMaxMs)')
  'e203-no-demotion-hook' = @('gate', '			if (tunUp) try { OnDataFail?.Invoke(c); } catch { }', '')
  'e203-demotes-socks-failures' = @('gate', ('				Drop?.Invoke(c);' + "`n" + '				continue;'), ('				Drop?.Invoke(c); try { OnDataFail?.Invoke(c); } catch { }' + "`n" + '				continue;'))
  'e203-tun-up-not-tracked' = @('gate', 'tunUp = AnyTunUp = true;', 'tunUp = true;')
  'e203-tun-up-not-reset' = @('gate', 'AnyTunUp = false; LastWindowMs = 0;', 'LastWindowMs = 0;')
  'e203-timeout-blames-proxies' = @('gate', ': leak ? HintLeak', ': true ? HintLeak')
  'e203-no-tun-blames-proxies' = @('gate', '=> !tunUp ? HintNoTun', '=> false ? HintNoTun')
  'e203-leak-not-named' = @('gate', ': leak ? HintLeak', ': false ? HintLeak')
  'e203-eng-no-floor' = @('eng', ('			FloorMs = c => PostTun.FloorMs(c.Psiphon, c.Hybrid || (c.Outline && !c.Psiphon)),' + "`n"), '')
  'e203-eng-no-demotion' = @('eng', ('			OnDataFail = c => DemoteAfterDataFail(c, ranked.Count > 1 || LastRaceSize > 1, NetWatch.UplinkId, log),' + "`n"), '')
  'e203-eng-old-proxy-text' = @('eng', '{(lastV != null ? lastV.Summary() : "هیچ روشی از داخل خودش جواب سرتاسری نداد")}");', '{(lastV != null ? lastV.Summary() : "هیچ روشی از داخل خودش جواب سرتاسری نداد")}؛ VPN/پروکسی دیگر را ببندید");')
  'e203-eng-hint-not-first' = @('eng', '$"{PostTun.E203Hint(gate.AnyTunUp, leak, gate.LastWindowMs)}؛ {lastV?.Why ?? gate.LastWhy}؛ {exit}؛ ', '$"{lastV?.Why ?? gate.LastWhy}؛ {PostTun.E203Hint(gate.AnyTunUp, leak, gate.LastWindowMs)}؛ {exit}؛ ')
  'e203-eng-leak-from-any-why' = @('eng', 'bool leak = (lastV?.Why ?? "").StartsWith(TunCheck.CritExit, StringComparison.Ordinal);', 'bool leak = lastV?.Why != null;')
  'e203-eng-cache-kept' = @('eng', '_ = Task.Run(() => { var m = ForgetScanCache(c, uplink); if (m != null) log?.Report(m); });', '')
  'e203-eng-no-route-cut' = @('eng', 'if (alternatives) { RouteCuts.Shared.Cut(c.Name, uplink, RouteCuts.Now);', 'if (alternatives) {')
  'e203-eng-recovery-fixed-window' = @('eng', 'TunCheckMs, RecoveryTunWindowMs(active), TunCheckInFlight', 'TunCheckMs, 8000, TunCheckInFlight')
  # 0.12.0-throttle (field log 2026-12-21): scan gate (at most 2 fresh scans, mode priority, fallback-only scan after the primary, cache never waits),
  # per-key early results, MASQUE→WireGuard fallback clock from the end of the primaries' scans, honest «not measured» ping
  'throttle-no-cap' = @('sg', '		if (active >= cap) return false;', '')
  'throttle-cap-3' = @('sg', 'internal const int Cap = 2;', 'internal const int Cap = 3;')
  'throttle-no-priority' = @('sg', 'return !regs.Any(x => x != r && (x.State == St.Planned || x.State == St.Waiting) && (x.Prio < r.Prio || x.Prio == r.Prio && x.Seq < r.Seq && x.State == St.Waiting));', 'return true;')
  'throttle-fallback-scan-not-after-primary' = @('sg', '		if (r.AfterPrimary && regs.Any(x => !x.AfterPrimary && x.State != St.Done)) return false;', '')
  'throttle-slot-never-freed' = @('sg', '			if (r.State == St.Active) active--;', '')
  'throttle-cancel-keeps-turn' = @('sg', 'catch (OperationCanceledException) { Done(name); throw; }', 'catch (OperationCanceledException) { throw; }')
  'throttle-no-safety-valve' = @('sg', 'if (t != r.Go.Task) lock (l) { if (r.State == St.Waiting) Grant(r); } // safety valve', '')
  'throttle-started-never-signalled' = @('sg', 'if (active > peak) peak = active; r.Go.TrySetResult(true); r.Started.TrySetResult(true); }', 'if (active > peak) peak = active; r.Go.TrySetResult(true); }')
  'throttle-quiet-ignores-scans' = @('sg', '		if (regs.All(x => x.State == St.Done)) quiet.TrySetResult(true);', '		quiet.TrySetResult(true);')
  'throttle-quiet-not-reset-by-plan' = @('sg', '			if (quiet.Task.IsCompleted) quiet = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);', '')
  'throttle-quiet-uncapped' = @('sg', 'await Task.WhenAny(q, Task.Delay(maxMs, ct)).ConfigureAwait(false);', 'await q.ConfigureAwait(false);')
  'throttle-board-key-not-set' = @('sg', 'internal void Set(string key, T value) => Get(key).TrySetResult(value);', 'internal void Set(string key, T value) { }')
  'throttle-board-close-leaves-waiters' = @('sg', 'closed = true; foreach (var t in m.Values) t.TrySetResult(null);', 'closed = true;')
  'throttle-board-late-key-waits' = @('sg', '				if (closed) t.TrySetResult(null); // asked after the scanner ended: no result, never a wait', '')
  'fallback-counts-from-race-start' = @('sg', 'double from = l.Count == 0 ? 0 : l.All(x => x.HasValue) ? l.Max(x => x.Value) : capSec;', 'double from = 0;')
  'fallback-first-primary-only' = @('sg', 'l.All(x => x.HasValue) ? l.Max(x => x.Value) : capSec;', 'l.Any(x => x.HasValue) ? l.Where(x => x.HasValue).Min(x => x.Value) : capSec;')
  'fallback-uncapped' = @('sg', '		if (from > capSec) from = capSec;', '')
  'ping-unmeasured-as-no-answer' = @('judge', 'internal static int PingResult(bool finished, int value) => finished ? value : PingNotMeasured;', 'internal static int PingResult(bool finished, int value) => finished ? value : -1;')
  'ping-unmeasured-text-missing' = @('judge', 'internal static string PingText(int ping) => ping == PingNotMeasured ? PingNotMeasuredText : null;', 'internal static string PingText(int ping) => null;')
  'ping-unmeasured-sorts-first' = @('judge', 'internal const int PingNotMeasured = -2;', 'internal const int PingNotMeasured = 0;')
  'throttle-eng-turns-before-plan' = @('eng', '		plannedAll.TrySetResult(true); // every scanner of this race is planned: turns are handed out from here', '')
  'throttle-eng-ws-gate-not-freed' = @('eng', 'finally { gate.Done(ScanGate.Warpscout); wsBoard.Close(); }', 'finally { wsBoard.Close(); }')
  'throttle-eng-ws-waits-all-keys' = @('eng', 'var key = board.For(WsKey);', 'var key = Ws.ContinueWith(t => t.Result.For(WsKey));')
  'throttle-eng-ws-wait-from-race-start' = @('eng', 'await Task.WhenAny(key, Gate?.Started(ScanGate.Warpscout) ?? Task.CompletedTask).ConfigureAwait(false);', '')
  'throttle-eng-fallback-fixed-delay' = @('eng', 'if (FallbackNote != null && Primaries != null) { await WaitFallbackAsync(ct); Stage = null; sw.Restart(); }', 'if (false) { }')
  'throttle-eng-fallback-note-by-clock' = @('eng', '!fbNoted.Contains(x.FallbackNote) && x.FallbackStarted)', '!fbNoted.Contains(x.FallbackNote) && clock.Elapsed.TotalSeconds >= x.Delay)')
  'throttle-eng-no-scan-ready' = @('eng', 'ScanReadyAt = RaceClock?.Elapsed.TotalSeconds ?? 0; // 0.12.0-throttle: ScanReadyAt starts', '// 0.12.0-throttle: ScanReadyAt starts')
  # 0.12.3: BPB-Warp-Scanner gone — warpscout is the gate's first scanner in every mode
  'throttle-priority-warpscout-not-first' = @('sg', 'internal static int Priority(string scanner, Mode mode) => scanner == Warpscout ? 0 : 1;', 'internal static int Priority(string scanner, Mode mode) => 0;')
  'throttle-eng-no-primaries' = @('eng', '			c.Primaries = all.Where(p => p.FallbackNote == null).ToList();', '')
  'throttle-eng-outline-not-quiet' = @('eng', 'if (!Hybrid && Gate != null) { Stage = "منتظر پایان اسکن نشانی‌ها"; await Gate.QuietAsync(ScanGate.QuietMaxMs, ct); Stage = null; sw.Restart(); }', '')
  'throttle-eng-ping-dishonest' = @('eng', 'kv.Key.Ping = RaceJudge.PingResult(kv.Value.Status == TaskStatus.RanToCompletion,', 'kv.Key.Ping = RaceJudge.PingResult(true,')
  'throttle-eng-ping-old-text' = @('eng', '{RaceJudge.PingText(e.Ping) ?? Latency.Format(e.Ping)}', '{Latency.Format(e.Ping)}')
  'throttle-ws-no-turn' = @('wsscan', 'var slot = turn == null || run.Count == 0 ? null : await turn(ct).ConfigureAwait(false);', 'var slot = (IDisposable)null;')
  'throttle-ws-cache-waits-turn' = @('wsscan', ('		if (toScan.Count == 0) return o;' + "`n"), ('		var slot0 = turn == null ? null : await turn(ct).ConfigureAwait(false);' + "`n" + '		if (toScan.Count == 0) return o;' + "`n"))
  'throttle-ws-slot-kept' = @('wsscan', 'finally { slot?.Dispose(); }', 'finally { }')
  'throttle-ws-cache-key-late' = @('wsscan', 'Sni = o.Sni }; onKey?.Invoke(kc);', 'Sni = o.Sni };')
  'throttle-ws-scan-key-not-reported' = @('wsscan', 'if (!early) onKey?.Invoke(kr);', '')
  # 0.12.0-conn-time (field log 2026-12-21 14:33: «اسکن کامل تا زمان تعیین‌شده» + 10 s picked at 6.5 s): the pick waits for the scan time in full
  # scan (and for second 10 with «خودکار (حداقل ۱۰ ثانیه)»); one family keeps phase 1 open; connect wait + 10 / 15 s; new defaults labelled «پیش‌فرض:»
  'conntime-full-picks-before-scan-time' = @('judge', '			if (Full && Total.HasValue) { var s = Total.Value - Reserve; if (s > t) t = s; }', '')
  'conntime-second-family-no-phase2-room' = @('judge', 'internal TimeSpan RoomAfterPhase1(int groups) => groups >= 2 ? Phase2Room : PingWait;', 'internal TimeSpan RoomAfterPhase1(int groups) => PingWait;')
  'conntime-judge-ignores-families' = @('judge', 'Budget.Phase1End(entries.Min(e => e.ConnectedAt), entries.Select(e => e.Group).Distinct().Count())', 'Budget.Phase1End(entries.Min(e => e.ConnectedAt), 1)')
  'conntime-no-hold' = @('judge', 'internal TimeSpan HoldBeforePick(TimeSpan now) => now >= PickNotBefore ? TimeSpan.Zero : PickNotBefore - now;', 'internal TimeSpan HoldBeforePick(TimeSpan now) => TimeSpan.Zero;')
  'conntime-full-floor-missing' = @('judge', '			if (fe < floor) fe = floor;', '')
  'conntime-quick-floor-missing' = @('judge', '		if (end < floor) end = floor; // 0.12.0-conn-time', '		// 0.12.0-conn-time')
  'conntime-no-min10' = @('judge', 'internal static int MinPickSec(int s) => s == AutoMin10 ? MinPick : 0;', 'internal static int MinPickSec(int s) => 0;')
  'conntime-min10-is-9' = @('judge', 'internal const int MinPick = 10;', 'internal const int MinPick = 9;')
  'conntime-min10-not-default' = @('judge', 'internal const int Default = AutoMin10;', 'internal const int Default = Auto;')
  'conntime-no-10-15-options' = @('judge', '{ AutoMin10, Auto, 10, 15, 30, 60, 90, 120, 180 }', '{ AutoMin10, Auto, 30, 60, 90, 120, 180 }')
  'conntime-no-auto-min10-option' = @('judge', '{ AutoMin10, Auto, 10, 15, 30, 60, 90, 120, 180 }', '{ Auto, 10, 15, 30, 60, 90, 120, 180 }')
  'conntime-old-auto-dropped' = @('judge', '{ AutoMin10, Auto, 10, 15, 30, 60, 90, 120, 180 }', '{ AutoMin10, 10, 15, 30, 60, 90, 120, 180 }')
  'conntime-min10-no-upper-limits' = @('judge', 'var legacy = ConnectWaitSec > 0 ? TimeSpan.FromSeconds(ConnectWaitSec) : Legacy(mode);', 'var legacy = ConnectWaitSec != 0 ? TimeSpan.FromSeconds(Math.Abs(ConnectWaitSec)) : Legacy(mode);')
  'conntime-full-not-default' = @('judge', 'internal const bool Default = true;', 'internal const bool Default = false;')
  'conntime-quick-not-parsed' = @('judge', '		if (string.Equals(t, Quick, StringComparison.OrdinalIgnoreCase)) return false;', '')
  'conntime-no-default-prefix' = @('judge', 'internal static string Of(string title, bool isDefault) => isDefault ? DefaultPrefix + title : title;', 'internal static string Of(string title, bool isDefault) => title;')
  'conntime-prefix-on-every-option' = @('judge', 'internal static string Of(string title, bool isDefault) => isDefault ? DefaultPrefix + title : title;', 'internal static string Of(string title, bool isDefault) => DefaultPrefix + title;')
  'conntime-min10-title' = @('judge', 's == AutoMin10 ? "خودکار (حداقل ۱۰ ثانیه)" :', 's == AutoMin10 ? "خودکار" :')
  'conntime-eng-no-hold' = @('eng', '					try { await Task.Delay(holdPick, ct); } catch (OperationCanceledException) { }', '')
  'conntime-eng-kind-not-applied' = @('eng', 'Methods.ConnectSeconds, Methods.FullScan);', 'Methods.ConnectSeconds, false);')
  'conntime-mf-wait-menu-no-prefix' = @('mf', 'new ToolStripMenuItem(ConnectWait.MenuTitle(o))', 'new ToolStripMenuItem(ConnectWait.Title(o))')
  'conntime-mf-kind-menu-no-prefix' = @('mf', 'new ToolStripMenuItem(ScanKind.MenuTitle(f))', 'new ToolStripMenuItem(ScanKind.Title(f))')
  'conntime-mf-scan-menu-no-prefix' = @('mf', 'SettingLabel.Of(ScanLevel.For(o).Title, o == ScanLevel.Default)', 'ScanLevel.For(o).Title')
  'conntime-me-old-wait-default' = @('me', 'internal static int ConnectSeconds = ConnectWait.Default;', 'internal static int ConnectSeconds = 0;')
  'conntime-me-old-kind-default' = @('me', 'internal static bool FullScan = ScanKind.Default;', 'internal static bool FullScan = false;')
  # 0.12.0-proxy-conflict (owner report 2026-12-21): «close other VPN/proxy» came from RahVPN's own leftovers, not a foreign proxy
  'own-other-folder-ignored' = @('own', 'bool rah; try { rah = exists(Join(dir, Marker)); } catch { rah = false; }', 'bool rah = false;')
  'own-no-marker-check' = @('own', 'bool rah; try { rah = exists(Join(dir, Marker)); } catch { rah = false; }', 'bool rah = true;')
  'own-marker-error-kills' = @('own', 'catch { rah = false; }', 'catch { rah = true; }')
  'own-no-engines-name-check' = @('own', '		if (!string.Equals(Name(dir), "engines", StringComparison.OrdinalIgnoreCase)) return Kind.Foreign;', '')
  'own-live-killed' = @('own', 'return live ? Kind.LiveRah : Kind.OrphanRah;', 'return Kind.OrphanRah;')
  'own-live-unsure-killed' = @('own', 'catch { live = true; }', 'catch { live = false; }')
  'own-case-sensitive' = @('own', 'static bool Same(string a, string b) => string.Equals(Trim(a), Trim(b), StringComparison.OrdinalIgnoreCase);', 'static bool Same(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);')
  'own-removable-live' = @('own', 'internal static bool Removable(Kind k) => k == Kind.Ours || k == Kind.OrphanRah;', 'internal static bool Removable(Kind k) => k != Kind.Foreign;')
  'own-removable-foreign' = @('own', 'internal static bool Removable(Kind k) => k == Kind.Ours || k == Kind.OrphanRah;', 'internal static bool Removable(Kind k) => k != Kind.LiveRah;')
  'own-removable-orphan-kept' = @('own', 'internal static bool Removable(Kind k) => k == Kind.Ours || k == Kind.OrphanRah;', 'internal static bool Removable(Kind k) => k == Kind.Ours;')
  'own-rah-outline-not-special' = @('own', '		if (string.Equals(name, "rah-outline", StringComparison.OrdinalIgnoreCase)) return Kind.Ours;', '')
  'own-null-exe-ours' = @('own', 'if (string.IsNullOrEmpty(exe)) return Kind.Foreign;', 'if (string.IsNullOrEmpty(exe)) return Kind.Ours;')
  'own-measure-no-cleanup' = @('own', '		if (left) try { cleanup(); } catch { }', '')
  'own-measure-always-cleanup' = @('own', '		if (left) try { cleanup(); } catch { }', '		try { cleanup(); } catch { }')
  'own-measure-check-error-no-cleanup' = @('own', 'catch { left = true; }', 'catch { left = false; }')
  'own-measure-before-cleanup' = @('own', ('		if (left) try { cleanup(); } catch { }' + "`n" + '		return await measure().ConfigureAwait(false);'), ('		var r = measure(); if (left) try { cleanup(); } catch { }' + "`n" + '		return await r.ConfigureAwait(false);'))
  'own-eng-real-ip-first' = @('eng', 'var beforeTask = OwnLeftovers.MeasureAfterCleanup(() => Leftovers() != null, () => { int k0 = Proc.KillStrays(); if (k0 > 0) log.Report(Err.Note(Err.StraysKilled, $"{k0} پردازش (پیش از سنجش IP واقعی)")); EnsureClean(log); }, () => TunProbe.RealIpAsync(6000));', 'var beforeTask = TunProbe.RealIpAsync(6000);')
  'own-eng-no-ensureclean' = @('eng', ' EnsureClean(log); }, () => TunProbe.RealIpAsync(6000));', ' }, () => TunProbe.RealIpAsync(6000));')
  'own-eng-kill-old-rule' = @('eng', 'try { if (OwnLeftovers.Removable(Whose(x, n))) { x.Kill();', 'try { if (n == "rah-outline" || x.MainModule.FileName.StartsWith(Paths.Engine(""), StringComparison.OrdinalIgnoreCase)) { x.Kill();')
  'own-eng-count-old-rule' = @('eng', 'try { if (OwnLeftovers.Removable(Whose(x, n))) k++; }', 'try { if (x.MainModule.FileName.StartsWith(Paths.Engine(""), StringComparison.OrdinalIgnoreCase)) k++; }')
  'own-eng-no-live-lookup' = @('eng', 'OwnLeftovers.Classify(exe, n, Paths.Engines, File.Exists, AppLiveIn)', 'OwnLeftovers.Classify(exe, n, Paths.Engines, File.Exists, _ => false)')
  'own-eng-engine-counts-as-app' = @('eng', '				if (Array.IndexOf(EngineNames, p.ProcessName) >= 0) continue;' + "`n", '')
  # 0.12.0-scan-window (field log 2026-12-21, 10 s: BPB / warpscout 11–14 s, pick at 9.5 s; wg-nat64-fi in-method OK, TUN 0/3)
  'window-unlimited-gets-one' = @('sg', 'lv == null || lv.TotalSec <= 0 ? (int?)null :', 'lv == null ? (int?)null :')
  'window-whole-pick-time' = @('sg', 'internal const double Share = 0.65;', 'internal const double Share = 1.0;')
  'window-no-minimum' = @('sg', 'return (int)Math.Max(MinLeftMs, d.Value - raceMs);', 'return (int)(d.Value - raceMs);')
  'window-from-race-start' = @('sg', 'return (int)Math.Max(MinLeftMs, d.Value - raceMs);', 'return (int)Math.Max(MinLeftMs, d.Value);')
  'window-not-wired' = @('eng', 'Func<int?> Window = () => ScanWindow.LeftMs(lv, clock.ElapsedMilliseconds);', 'Func<int?> Window = () => null;')
  'warpscout-no-window' = @('eng', 'Turn(ScanGate.Warpscout), kr => wsBoard.Set(kr.Key, kr), Window); }', 'Turn(ScanGate.Warpscout), kr => wsBoard.Set(kr.Key, kr)); }')
  'tun-v6-only-outline' = @('eng', 'Methods.Nat64Book.Select(x => x.Prefix + "/96").ToArray() : null, c.V6Bypass());', 'Methods.Nat64Book.Select(x => x.Prefix + "/96").ToArray() : null);')
  'tun-v6-no-hybrid-warps' = @('eng', 'foreach (var x in new[] { this }.Concat(warps ?? new Candidate[0]).Concat(', 'foreach (var x in new[] { this }.Concat(')
  # 0.12.2-ui (Q2, owner log «ناپایدار (موفق 0 از 0)»): stage 2 keeps what each finalist gathered when the cap is reached
  'q2-slow-connect-no-sample' = @('probe', 'if (total.ElapsedMilliseconds >= durationMs) { if (samples.Count == 0) samples.Add(-1); break; }', 'if (total.ElapsedMilliseconds >= durationMs) break;')
  'q2-phase2-drops-delay-on-timeout' = @('probe', ('		into.SetDelays(d != null && d.Count > 0 ? d : new List<int> { -1 });' + "`n" + '		into.DelayDone = true;' + "`n"), '')
  'q2-phase2-empty-not-lost' = @('probe', 'd != null && d.Count > 0 ? d : new List<int> { -1 }', 'd ?? new List<int>()')
  'q2-phase2-bw-ignores-cap' = @('probe', 'int ms = Math.Min(bwMs, left);', 'int ms = bwMs;')
  'q2-phase2-bw-not-skipped' = @('probe', 'if (left < Phase2MinBwMs || ct.IsCancellationRequested)', 'if (ct.IsCancellationRequested)')
  'q2-phase2-delay-ignores-cap' = @('probe', 'Math.Max(1, Math.Min(delayMs, capMs))', 'Math.Max(1, delayMs)')
  'q2-phase2-no-cancel-at-cap' = @('probe', '		cts.CancelAfter(Math.Max(1, capMs));' + "`n", '')
  'q2-phase2-min-bw' = @('probe', 'internal const int Phase2MinBwMs = 300;', 'internal const int Phase2MinBwMs = 30;')
  'q2-race-old-phase2' = @('eng', 'foreach (var e in finalists) judge.Scored(e, got[e].Delays, got[e].BwBytes, got[e].BwBytes > 0 ? got[e].BwMs : bMs);', 'foreach (var e in finalists) judge.Scored(e, got[e].DelayDone && tests.All(x => x.IsCompleted) ? got[e].Delays : new List<int>(), got[e].BwBytes, bMs);')
  'q2-race-no-grace' = @('eng', 'if (got.Values.Any(r => !r.DelayDone)) try {', 'if (false) try {')
  # 0.12.2 fast reconnect without a scan, straight to a warm backup (owner request 2026-12-24 16:01; tools/racetest/Fast.cs)
  'fast-tun-not-down-first' = @('fast', ('		await StopTun().ConfigureAwait(false);' + "`n" + '		TunDown = true;' + "`n" + '		Log?.Invoke(WarmPlan.StartLine(t, items));'), '		Log?.Invoke(WarmPlan.StartLine(t, items));')
  'fast-no-net-gate' = @('fast', '		if (NetReady != null) await NetReady(ct).ConfigureAwait(false);', '')
  'fast-clock-before-net' = @('fast', '		long t0 = clock();', '		long t0 = w0;')
  'fast-tun-before-socks' = @('fast', 'if (sm <= 0 || !await VerifySocks(it, sm, ct).ConfigureAwait(false)) why =', 'if (sm <= 0) why =')
  'fast-no-tun-check' = @('fast', 'if (tm <= 0 || !await VerifyTun(it, tm, ct).ConfigureAwait(false)) why =', 'if (tm <= 0) why =')
  'fast-tun-left-up-on-fail' = @('fast', '			if (!TunDown) { await StopTun().ConfigureAwait(false); TunDown = true; }', '')
  'fast-tun-start-error-left-up' = @('fast', ('					TunDown = false; // a TUN start that throws half-way is brought down too' + "`n" + '					await StartTun(it, ct).ConfigureAwait(false);'), ('					await StartTun(it, ct).ConfigureAwait(false);' + "`n" + '					TunDown = false;'))
  'fast-no-reject' = @('fast', '			try { Reject?.Invoke(it); } catch { }', '')
  'fast-uncapped-step' = @('fast', 'internal static int StepMs(int ownMs, long elapsedMs) => (int)Math.Max(0, Math.Min(ownMs, TotalMs - elapsedMs));', 'internal static int StepMs(int ownMs, long elapsedMs) => ownMs;')
  'fast-no-cap-check' = @('fast', '			if (WarmPlan.StepMs(WarmPlan.SocksMs, s0 - t0) <= 0) { Log?.Invoke(WarmPlan.AllFailedLine(s0 - t0, true)); return Outcome.AllFailed; }', '')
  'fast-restart-same-window' = @('fast', 'restarted ? WarmPlan.SocksAfterRestartMs : WarmPlan.SocksMs', 'WarmPlan.SocksMs')
  'fast-prepare-error-ends-chain' = @('fast', '			catch (Exception ex) { why = ex.Message; }', '			catch (Exception ex) { Log?.Invoke(ex.Message); return Outcome.AllFailed; }')
  'fast-cancel-rejects-backup' = @('fast', '			catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }' + "`n" + '			catch (Exception ex) { why = ex.Message; }', '			catch (Exception ex) { why = ex.Message; }')
  'fast-winner-not-set' = @('fast', '				Winner = it;', '')
  'fast-dead-runnerup-used' = @('fast', 'if (n != null && alive && n != activeName)', 'if (n != null && n != activeName)')
  'fast-runnerup-any-network' = @('fast', 'if (warmUplink != null && warmUplink == uplinkNow)', 'if (true)')
  'fast-active-own-backup' = @('fast', 'if (n != null && alive && n != activeName)', 'if (n != null && alive)')
  'fast-psiphon-switched' = @('fast', 'if (activeName == null || activePsiphon) return r;', 'if (activeName == null) return r;')
  'fast-singbox-same-last' = @('fast', 'if (t == Trigger.SingBoxDown) r.Insert(0, same);', 'if (t == Trigger.SingBoxDown) r.Add(same);')
  'fast-nodata-retries-same' = @('fast', 'else if (t == Trigger.EngineDown) r.Add(same);', 'else r.Add(same);')
  'fast-enginedown-no-same' = @('fast', 'else if (t == Trigger.EngineDown) r.Add(same);', '')
  'fast-same-engine-alone' = @('fast', '		if (r.Count == 0) return r; // no warm backup', '		// no warm backup')
  'fast-rotations-first' = @('fast', ('		if (warmUplink != null && warmUplink == uplinkNow)' + "`n" + '			foreach (var (n, alive, tag) in (runnerUps ?? Enumerable.Empty<(string, bool, object)>()).Take(MaxRunnerUps))' + "`n" + '				if (n != null && alive && n != activeName) r.Add(new Item { Kind = Kind.RunnerUp, Name = n, Tag = tag });' + "`n" + '		for (int k = 1; k <= Math.Min(rotations, MaxRotations); k++) r.Add(new Item { Kind = Kind.Rotate, Name = activeName, Rotation = k });'), ('		for (int k = 1; k <= Math.Min(rotations, MaxRotations); k++) r.Add(new Item { Kind = Kind.Rotate, Name = activeName, Rotation = k });' + "`n" + '		if (warmUplink != null && warmUplink == uplinkNow)' + "`n" + '			foreach (var (n, alive, tag) in (runnerUps ?? Enumerable.Empty<(string, bool, object)>()).Take(MaxRunnerUps))' + "`n" + '				if (n != null && alive && n != activeName) r.Add(new Item { Kind = Kind.RunnerUp, Name = n, Tag = tag });'))
  'fast-runnerups-uncapped' = @('fast', '(runnerUps ?? Enumerable.Empty<(string, bool, object)>()).Take(MaxRunnerUps))', '(runnerUps ?? Enumerable.Empty<(string, bool, object)>()))')
  'fast-rotations-uncapped' = @('fast', 'for (int k = 1; k <= Math.Min(rotations, MaxRotations); k++)', 'for (int k = 1; k <= rotations; k++)')
  'fast-chosen-rotates' = @('fast', 'chosenSingle || rankedConfigs <= 1 ? 0', 'rankedConfigs <= 1 ? 0')
  'fast-rotation-count-no-max' = @('fast', 'Math.Min(MaxRotations, rankedConfigs - 1)', 'rankedConfigs - 1')
  'fast-choice-not-checked' = @('fast', 'choiceAtConnect != null && choiceAtConnect == choiceNow', 'true')
  'fast-choice-null-ok' = @('fast', 'choiceAtConnect != null && choiceAtConnect == choiceNow', 'choiceAtConnect == choiceNow')
  'fast-keep-psiphon' = @('fast', '!psiphon(c) && !hybrid(c)', '!hybrid(c)')
  'fast-keep-hybrid' = @('fast', '!psiphon(c) && !hybrid(c)', '!psiphon(c)')
  'fast-keep-unlimited' = @('fast', '!hybrid(c)).Take(MaxRunnerUps).ToList();', '!hybrid(c)).ToList();')
  'fast-usefast-same-only' = @('fast', 'items.Any(i => i.Kind != Kind.SameEngine)', 'items.Count > 0')
  'fast-long-chain' = @('fast', 'internal const int TotalMs = 30000;', 'internal const int TotalMs = 90000;')
  'fast-other-code' = @('fast', 'internal const string AllFailed = "E152";', 'internal const string AllFailed = "E139";')
  'fast-mf-recover-no-fast' = @('mf', ('		var fast = await FastAsync(WarmPlan.Trigger.EngineDown, why);' + "`n" + '		if (fast == Fast.Switched || fast == Fast.Gone) return;' + "`n" + '		if (fast == Fast.Failed) { await FastFailed(why); return; }' + "`n"), '')
  'fast-mf-nodata-old-race' = @('mf', '_ = FastOrRace(WarmPlan.Trigger.NoData, cut ?', '_ = AutoReconnect(cut ?')
  'fast-mf-singbox-old-race' = @('mf', '_ = FastOrRace(WarmPlan.Trigger.SingBoxDown, "sing-box بسته شد");', '_ = AutoReconnect("sing-box بسته شد");')
  'fast-mf-failed-no-race' = @('mf', '			_ = AutoReconnect("پشتیبان‌های گرم رد شدند");', '')
  'fast-mf-no-choice-check' = @('mf', 'if (!WarmPlan.Usable(connChoice, ChoiceKey((Mode)Math.Max(0, mode.SelectedIndex))))', 'if (false)')
  'fast-mf-no-choice-snapshot' = @('mf', '			connChoice = ChoiceKey((Mode)mi);', '')
  'fast-mf-no-net-gate' = @('mf', '			NetReady = c => OnUi(() => FastNetReadyAsync(waitMs, c)),', '')
  'fast-mf-no-link-wait' = @('mf', '			while (NetWatch.Down) { ct.ThrowIfCancellationRequested(); await NetWatch.WaitChangeAsync(15000, ct); NetWatch.Evaluate(false); }', '')
  'fast-mf-no-budget' = @('mf', 'if (!recBudget.TryTake(healthClock.Elapsed, out int waitMs))', 'int waitMs = 0; if (false)')
  'fast-mf-not-cancellable' = @('mf', 'var job = fr.RunAsync(trig, items, cts.Token); recTask = job;', 'var job = fr.RunAsync(trig, items, CancellationToken.None);')
  'fast-mf-no-commit' = @('mf', '		var a = t.CommitWarm(fr.Winner);', '		var a = t.Active;')
  'fast-eng-commit-keeps-warm' = @('eng', ('		lock (warmLock) Warm.Remove(c);' + "`n" + '		active = c;'), '		active = c;')
  'fast-eng-no-keep-warm' = @('eng', 'var warm = active != null ? WarmPlan.KeepWarm(unused, x => x.Psiphon, x => x.Hybrid) : new List<Candidate>();', 'var warm = new List<Candidate>();')
  'fast-eng-warm-also-disposed' = @('eng', '			unused = unused.Except(warm).ToList();', '')
  'fast-eng-warm-not-disposed' = @('eng', '		if (warm.Count > 0) jobs.Add(Task.Run(() => Cleanup.DisposeAll(warm, 12000)));', '')
  'fast-eng-free-no-warm' = @('eng', '			SetWarm(o.Ranked, cfg, false);', '')
  'fast-eng-chosen-rotates' = @('eng', 'if (k < 0 || k >= x.warmLinks.Count || (k > 0 && x.warmChosen)) return false;', 'if (k < 0 || k >= x.warmLinks.Count) return false;')
  'fast-eng-dead-runnerup-restarted' = @('eng', 'if (!((Candidate)it.Tag).EngineAlive) throw new InvalidOperationException("موتور پشتیبان بسته شده بود");', 'if (!((Candidate)it.Tag).EngineAlive) ((Candidate)it.Tag).Restart(0);')
  'fast-eng-liveness-ignored' = @('eng', '(c.Name, c.EngineAlive, (object)c)', '(c.Name, true, (object)c)')
  'fast-eng-network-ignored' = @('eng', 'return WarmPlan.Order(t, a.Name, a.Psiphon, a.WarmRotations, ups, wu, NetWatch.UplinkId);', 'return WarmPlan.Order(t, a.Name, a.Psiphon, a.WarmRotations, ups, wu, wu);')
  'fast-err-no-title' = @('err', ('		[WarmFailed] = "اتصال سریع به پشتیبان گرم ناموفق",' + "`n"), '')
  'tun-v6-no-gateway' = @('eng', 'all.Add(SingBoxConfig.EngineV6Bypass(a, null, Nat64PrefixOf(x.Name)));', 'all.Add(SingBoxConfig.EngineV6Bypass(a, null, null));')
}
$bad = 0
$repo = (Get-Location).Path
# copies live in <repo>/.racemut/<mutant>/ (two levels below the root, like tools/racetest): ../../src and the test's own repo-root
# lookup (wiring checks) resolve exactly as in tools/racetest; no project globs this folder
$work = Join-Path $repo '.racemut'; Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $work -Force | Out-Null
$proj = Get-Content tools/racetest/racetest.csproj -Raw -Encoding utf8
$todo = @()
foreach ($m in $mutants.GetEnumerator()) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8  # UTF-8 also on Windows PowerShell 5.1 (Persian patterns)
  # the Windows checkout (core.autocrlf) gives CRLF; multi-line patterns are written with `n (as in stabmutants.ps1)
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $d = Join-Path $work $m.Key; New-Item -ItemType Directory $d -Force | Out-Null
  $f = Join-Path $work "Race-$($m.Key).cs"   # outside the copy (not globbed twice)
  Set-Content -Path $f -Value $src.Replace($pat, $m.Value[2]) -NoNewline -Encoding utf8
  Copy-Item tools/racetest/*.cs $d   # P.cs + Fast.cs (0.12.2 fast reconnect checks)
  Set-Content -Path (Join-Path $d 'racetest.csproj') -Value $proj -NoNewline -Encoding utf8   # same project file, same relative paths
  if ($props[$kind]) { $arg = "-p:$($props[$kind])=$f" }
  else { Set-Content -Path (Join-Path $d 'rah-src-override.txt') -Value "$($files[$kind])=$f" -Encoding utf8; $arg = '-p:RahNoOverride=1' }   # wiring-only source: read by tools/racetest ReadSrc
  $todo += [pscustomobject]@{ Key = $m.Key; Dir = $d; Arg = $arg }
}
$cfg = Join-Path $repo 'NuGet.Config'
$t0 = Get-Date
$res = $todo | ForEach-Object -ThrottleLimit $Jobs -Parallel {
  $t = Get-Date; $p = Join-Path $_.Dir 'racetest.csproj'
  $bo = dotnet build $p --configfile $using:cfg -f net8.0 -nologo -v q $_.Arg 2>&1
  if ($LASTEXITCODE -ne 0 -or ($bo | Select-String 'error CS')) {
    return [pscustomobject]@{ Key = $_.Key; Line = "MUTANT $($_.Key) BROKEN (does not compile): $(($bo | Select-String 'error CS|error ' | Select-Object -First 1))"; Bad = 1; Sec = ((Get-Date) - $t).TotalSeconds } }
  $env:RAH_FAILFAST = '1'
  $out = dotnet run --no-build --project $p -f net8.0 2>&1; $rc = $LASTEXITCODE
  $why = $out | Select-String '^FAIL |Unhandled|Exception' | Select-Object -First 1
  if ($rc -eq 0) { [pscustomobject]@{ Key = $_.Key; Line = "MUTANT $($_.Key) SURVIVED (tests passed without the fix)"; Bad = 1; Sec = ((Get-Date) - $t).TotalSeconds } }
  else { [pscustomobject]@{ Key = $_.Key; Line = "mutant $($_.Key) killed: $why"; Bad = 0; Sec = ((Get-Date) - $t).TotalSeconds } }
}
foreach ($k in $todo.Key) { $r = $res | Where-Object Key -eq $k; if (-not $r) { "MUTANT ${k}: no result"; $bad++; continue }; "$($r.Line) ({0:N0} s)" -f $r.Sec; $bad += $r.Bad }
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
"{0} race mutants in {1:N0} s ({2} at a time)" -f $todo.Count, ((Get-Date) - $t0).TotalSeconds, $Jobs
if ($bad -gt 0) { exit 1 }
"ALL RACE MUTANTS KILLED"
exit 0
