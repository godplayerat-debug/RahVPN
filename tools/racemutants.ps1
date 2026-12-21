# 0.11.4/0.11.5-test: each race test must fail without the part it covers. Builds tools/racetest against mutated copies of RaceJudge.cs / RaceProbe.cs.
# Tests-plus (exit-prefs 0.11.6): every mutant is built once in its own copy of the test project (no shared obj/, so builds can run
# in parallel) and run with RAH_FAILFAST=1 (stops at the first failing check: same killed/survived verdict, no wait for the slow
# real-socket checks after it). -Jobs 1 = the old one-at-a-time order. Nothing about which mutants exist or what kills them changed.
param([string[]]$Only, [int]$Jobs = [Math]::Max(1, [Math]::Min(4, [Environment]::ProcessorCount)))
$ErrorActionPreference = 'Stop'
$files = @{ judge = 'src/app/Rah/RaceJudge.cs'; probe = 'src/app/Rah/RaceProbe.cs'; gate = 'src/app/Rah/TunGate.cs'; rec = 'src/app/Rah/EngineRecovery.cs'; eng = 'src/app/Rah/Engines.cs'; main = 'src/app/Rah/MainForm.cs' }
# 0.12.0-e203: 'eng' is not compiled by racetest; its wiring checks read the mutated copy named in <mutant>/rah-src-override.txt
$props = @{ judge = 'RaceJudgeSrc'; probe = 'RaceProbeSrc'; gate = 'TunGateSrc'; rec = 'EngineRecoverySrc'; eng = $null; main = $null }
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
  'scan-kind-not-parsed' = @('judge', 'internal static bool Parse(string v) => string.Equals((v ?? "").Trim(), FullId, StringComparison.OrdinalIgnoreCase);', 'internal static bool Parse(string v) => false;')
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
  'e203-eng-bpb-cache-kept' = @('eng', 'return BpbWarpScan.Forget(uplink) ?', 'return false ?')
  'e203-eng-recovery-fixed-window' = @('eng', 'TunCheckMs, RecoveryTunWindowMs(active), TunCheckInFlight', 'TunCheckMs, 8000, TunCheckInFlight')
  # 0.12.0 (CI 50747041241): a new connection clears the crash-loop timer (cap kept); 'main' (MainForm.cs) is wiring-only, like 'eng'
  'budget-newconn-noop' = @('rec', 'internal void NewConnection() { last = null; }', 'internal void NewConnection() { }')
  'budget-newconn-clears-cap' = @('rec', 'internal void NewConnection() { last = null; }', 'internal void NewConnection() { last = null; taken.Clear(); }')
  'budget-newconn-unwired' = @('main', ('			recBudget.NewConnection(); // 0.12.0'), '			// 0.12.0')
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
  Copy-Item tools/racetest/P.cs $d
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
