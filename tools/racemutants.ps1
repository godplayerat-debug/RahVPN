# 0.11.4/0.11.5-test: each race test must fail without the part it covers. Builds tools/racetest against mutated copies of RaceJudge.cs / RaceProbe.cs.
# Tests-plus (exit-prefs 0.11.6): every mutant is built once in its own copy of the test project (no shared obj/, so builds can run
# in parallel) and run with RAH_FAILFAST=1 (stops at the first failing check: same killed/survived verdict, no wait for the slow
# real-socket checks after it). -Jobs 1 = the old one-at-a-time order. Nothing about which mutants exist or what kills them changed.
param([string[]]$Only, [int]$Jobs = [Math]::Max(1, [Math]::Min(4, [Environment]::ProcessorCount)))
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'suite/mutsel.ps1'); Mut-Init 'race' @('tools/racetest/*', 'tools/racemutants.ps1')   # CI: changed-files / shard selection (unset = all)
$files = @{ judge = 'src/app/Rah/RaceJudge.cs'; probe = 'src/app/Rah/RaceProbe.cs'; gate = 'src/app/Rah/TunGate.cs'; rec = 'src/app/Rah/EngineRecovery.cs'; eng = 'src/app/Rah/Engines.cs'
  sg = 'src/app/Rah/ScanGate.cs'; wsscan = 'src/app/Rah/WarpscoutScan.cs'; bpbscan = 'src/app/Rah/BpbWarpScan.cs'
  mf = 'src/app/Rah/MainForm.cs'; me = 'src/app/Rah/Methods.cs'; own = 'src/app/Rah/OwnLeftovers.cs'; lh = 'src/app/Rah/LinkHealth.cs'; cc = 'tools/cleancheck.ps1' }
# 0.12.0-e203: 'eng' is not compiled by racetest; its wiring checks read the mutated copy named in <mutant>/rah-src-override.txt
$props = @{ judge = 'RaceJudgeSrc'; probe = 'RaceProbeSrc'; gate = 'TunGateSrc'; rec = 'EngineRecoverySrc'; eng = $null; sg = 'ScanGateSrc'; wsscan = $null; bpbscan = $null; mf = $null; me = $null; own = 'OwnLeftoversSrc'; lh = 'LinkHealthSrc'; cc = $null }
# 0.13.0-test2: RecoveryBudget moved to LinkHealth.cs ('lh', compiled by racetest through LinkHealthSrc)
# 0.12.0-throttle: 'sg' (ScanGate.cs) is compiled by racetest; 'wsscan' / 'bpbscan' are wiring-only (read through rah-src-override.txt like 'eng')
$mutants = [ordered]@{
  # 0.13.0-diag (log only): Candidate.Restart's diagnostic line
  'diag-any-state' = @('rec', '|| !f[3].Equals("LISTENING", StringComparison.OrdinalIgnoreCase)) continue;', ') continue;')
  'diag-any-port' = @('rec', '|| lp != port) continue;', ') continue;')
  'diag-pid-twice' = @('rec', 'if (int.TryParse(f[4], out int pid) && !r.Contains(pid)) r.Add(pid);', 'if (int.TryParse(f[4], out int pid)) r.Add(pid);')
  'diag-owners-always' = @('rec', '+ (portFree ? "" : " owners="', '+ (false ? "" : " owners="')
  'diag-no-owner-mark' = @('rec', '(string.IsNullOrEmpty(owners) ? "?" : owners)', '(owners ?? "")')
  'diag-no-old-pid-mark' = @('rec', 'oldPids == null || oldPids.Count == 0 ? "-"', 'oldPids == null ? "-"')
  'diag-free-ignored' = @('eng', 'bool portFree = Tunnel.WaitPortFree(waitPort, 3000);', 'bool portFree = true; Tunnel.WaitPortFree(waitPort, 3000);')
  'diag-not-logged' = @('eng', '(attempt == 0 ? "آخرین نشانی سالم" : "اسکن تازه")}) {a.LastRestartDiag}");', '(attempt == 0 ? "آخرین نشانی سالم" : "اسکن تازه")})");')
  # 0.13.0-portfix: a held engine port after the engine kill
  'portfix-kills-any' = @('rec', '&& names.Contains(o.Value) &&', '&&')
  'portfix-kills-self' = @('rec', 'o.Key > 0 && o.Key != selfPid &&', 'o.Key > 0 &&')
  'portfix-kill-twice' = @('rec', 'names.Contains(o.Value) && !r.Contains(o.Key)) r.Add(o.Key);', 'names.Contains(o.Value)) r.Add(o.Key);')
  'portfix-no-kill-report' = @('rec', '+ $" killed={killed} freed_after_kill={(freedAfterKill ? 1 : 0)}"', '')
  'portfix-no-kill' = @('eng', '{ Proc.KillTree(id); killed++; }', '{ killed++; }')
  'portfix-no-rewait' = @('eng', 'if (killed > 0) freedAfterKill = Tunnel.WaitPortFree(waitPort, 1500);', 'if (killed > 0) freedAfterKill = true;')
  'portfix-starts-on-held' = @('eng', 'if (!portFree && !freedAfterKill) { PortHeld = true; return; }', 'if (!portFree && !freedAfterKill) { PortHeld = true; }')
  'portfix-no-fast-fail' = @('eng', 'if (a.PortHeld) throw new InvalidOperationException("engine port held by another program, engine not started");', '')
  # 0.13.0-tunfix (CI 52520540992: engine-kill recovery 57.3 s): short recovery TUN budget, early switch to a running backup, demotion, IPv4 endpoint bypass
  'tunfix-recovery-long-budget' = @('rec', 'internal const int BaseMs = 6000, PsiphonMs = 12000;', 'internal const int BaseMs = 25000, PsiphonMs = 12000;')
  'tunfix-recovery-psiphon-same' = @('rec', 'internal static int WindowMs(bool slowPath) => slowPath ? PsiphonMs : BaseMs;', 'internal static int WindowMs(bool slowPath) => BaseMs;')
  'tunfix-eng-recovery-connect-window' = @('eng', 'internal static int RecoveryTunWindowMs(Candidate a) => RecoveryTun.WindowMs(a != null && (a.Psiphon || a.Outline));', 'internal static int RecoveryTunWindowMs(Candidate a) => a == null ? PostTun.BaseMs : PostTun.WindowMs(PostTun.FloorMs(a.Psiphon, false), 0);')
  'tunfix-eng-recovery-no-psiphon' = @('eng', 'RecoveryTun.WindowMs(a != null && (a.Psiphon || a.Outline));', 'RecoveryTun.WindowMs(false);')
  'outline-trace-cap-150' = @('rec', 'internal static int TraceCapSec(bool hybrid) => hybrid ? 150 : 180;', 'internal static int TraceCapSec(bool hybrid) => 150;')
  'outline-ready-cap-short' = @('rec', 'internal static int ReadyCapSec(bool hybrid) => hybrid ? 130 : 110;', 'internal static int ReadyCapSec(bool hybrid) => hybrid ? 130 : 60;')
  'outline-recovery-socks-no-floor' = @('rec', 'internal static int SocksWaitMsFor(int baseMs, bool outline) => outline ? Math.Max(baseMs, OutlineSocksWaitMs) : baseMs;', 'internal static int SocksWaitMsFor(int baseMs, bool outline) => baseMs;')
  'outline-eng-trace-hardcoded' = @('eng', 'while (sw.Elapsed.TotalSeconds < OutlineBudget.TraceCapSec(Hybrid))', 'while (sw.Elapsed.TotalSeconds < 150)')
  'tunfix-mf-no-demote' = @('mf', 'if (o == EngineRecovery.Outcome.TunDown) Tunnel.DemoteAfterDataFail(a, Tunnel.LastRaceSize > 1, NetWatch.UplinkId, log);', '')
  'tunfix-eng-no-v4-bypass' = @('eng', 'c.V4Bypass()); // 0.13.0-tunfix', 'null); // 0.13.0-tunfix')
  'tunfix-eng-v4-bypass-no-bpb' = @('eng', 'all.Add(SingBoxConfig.EngineV4Bypass(a, eps));', 'all.Add(SingBoxConfig.EngineV4Bypass(a, null));')
  # field1 stability escalation ladder + watchdog traffic override + blocker race + candidate-owned Fenix renewal
  'esc-restart-forever' = @('rec', '=> failures <= 0 && !credsExpired ? Stage.RestartOnce : Stage.FreshRace;', '=> Stage.RestartOnce;')
  'esc-expired-restarted' = @('rec', 'failures <= 0 && !credsExpired', 'failures <= 0')
  'esc-backoff-flat' = @('rec', 'int[] steps = { 2000, 4000, 8000, 15000, 30000, 60000 };', 'int[] steps = { 2000, 2000, 2000, 2000, 2000, 2000 };')
  'esc-gives-up' = @('rec', 'internal static bool KeepTrying(bool wantConnected, bool cancelled) => wantConnected && !cancelled;', 'internal static bool KeepTrying(bool wantConnected, bool cancelled) => false;')
  'lh-traffic-suppresses-forever' = @('lh', 'if (active && overrides < MaxActiveOverrides) lastTraffic = now;', 'if (active) lastTraffic = now;')
  'mf-no-stage2-race' = @('mf', 'AutoReconnect(cut ? "مسیر خارج قطع بود" : "تونل داده رد نمی‌کرد", underBlocker: true);', 'RecoverEngine(cut ? "مسیر خارج قطع بود" : "تونل داده رد نمی‌کرد", stall: true);')
  'mf-autoreconnect-terminal' = @('mf', 'for (int attempt = 0; EscalationPlan.KeepTrying(wantConnected, ct.IsCancellationRequested); attempt++)', 'for (int attempt = 0; attempt < 6 && wantConnected; attempt++)')
  'eng-fenix-renewal-race-token' = @('eng', 'fenixCts = new CancellationTokenSource();', 'fenixCts = null;')
  'eng-blocker-not-kept' = @('eng', 'if (keepBlocker && singBox != null && !singBox.Exited)', 'if (false && keepBlocker && singBox != null && !singBox.Exited)')
  'eng-race-cleans-blocker' = @('eng', 'if (UnderBlocker) log.Report("kill switch مرحلهٔ ۲:', 'if (false) log.Report("kill switch مرحلهٔ ۲:')
  'first-connected-wins' = @('judge', 'if (finalists == null || finalists.Count == 0) return null;', 'if (finalists == null || finalists.Count == 0) return null; return finalists.OrderBy(e => e.ConnectedAt).First();')
  # 0.13.0-test2: quick scan = first good method wins (Phase1End returns first); the old quick-path clamps were unreachable and are gone, so
  # 'phase1-ends-at-first-connect', 'no-phase1-cap', 'phase1-past-hard-cap' and 'conntime-quick-floor-missing' are retired; replaced by the old waits coming back
  'quick-min-phase1-back' = @('judge', '		return first;', '		return first < MinPhase1 ? MinPhase1 : first;')
  'no-family-grouping' = @('judge', '.Select(g => g.OrderBy(PingKey).ThenBy(e => e.ConnectedAt).First())', '.SelectMany(g => g)')
  'no-stability-check' = @('judge', 'if (good.Count == 0 || success < MinSuccess)', 'if (good.Count == 0)')
  'no-jitter-penalty' = @('judge', 'return median + 0.5 * sd +', 'return median + 0 * sd +')
  'no-foreign-preference' = @('judge', 'if (preferForeign && !best.Foreign)', 'if (false)')
  # 0.11.5
  'loss-penalty-on-4-samples' = @('judge', 'double loss = samples.Count >= MinSamplesForLoss ? (1 - success) * 1000 : 0;', 'double loss = (1 - success) * 1000;')
  'no-bandwidth-in-score' = @('judge', 'e.Score = e.DelayPart + e.BwPart;', 'e.Score = e.DelayPart;')
  'no-near-tie-rule' = @('judge', '.OrderByDescending(e => e.Warp).ThenBy(e => e.ConnectedAt).First();', '.OrderBy(e => e.Score).First();')
  'quick-late-grace-back' = @('judge', '		return first;', '		return first + LateGrace;')
  # (retired: 'phase1-past-hard-cap' — see above)
  'phase2-ignores-budget' = @('judge', 'var left = Left(t1);', 'var left = TimeSpan.FromSeconds(30);')
  'ping-single-entry-waits' = @('judge', 'if (entries < 2) return new Plan(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);', 'if (entries < 0) return new Plan(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);')
  'ping-multi-no-floor' = @('judge', 'var ping = PingWait;', 'var ping = left < PingWait ? left : PingWait;')
  'ping-hard-no-floor' = @('judge', 'return entries >= 2 && l < PingWait ? PingWait : l;', 'return l;')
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
  # debug5c: Windows Auto extras + absolute race/wave/final deadlines
  'auto5c-fenix-unconfigured' = @('judge', 'if (fenixSignedIn) l.Add(("fenix", 0));', 'l.Add(("fenix", 0));')
  'auto5c-ghost-unconfigured' = @('judge', 'if (ghostSignedIn) l.Add(("ghost", 10));', 'l.Add(("ghost", 10));')
  'auto5c-free-dropped' = @('judge', 'l.Add(("free", priority == "free" ? 0 : 12));', '')
  'auto5c-no-xray-still-races' = @('judge', 'if (!hasXray) return l;', '')
  'auto5c-ghost-no-wave' = @('judge', 'l.Add(("ghost", 10));', 'l.Add(("ghost", 0));')
  'auto5c-slow-deadline-90' = @('judge', 'Math.Max(Legacy(mode).TotalSeconds, 150)', 'Legacy(mode).TotalSeconds')
  'auto5c-user-wait-overridden' = @('judge', 'var legacy = ConnectWaitSec > 0 ?', 'var legacy = ConnectWaitSec > 0 && !slowExtras ?')
  'auto5c-wave-restarts' = @('judge', 'Math.Max(0, delaySec - Math.Max(0, elapsedSec))', 'delaySec')
  'axis6-queue-never-ages' = @('judge', '=> queued > 0 && entries == 0 && elapsedSec >= nextAtSec;', '=> false;')
  'axis6-queue-ages-with-winner' = @('judge', '=> queued > 0 && entries == 0 && elapsedSec >= nextAtSec;', '=> queued > 0 && elapsedSec >= nextAtSec;')
  'auto5c-final-squeezed' = @('judge', 'Math.Min(capSec, Math.Max(baseSec, Math.Max(0, elapsedSec) + roomSec))', 'baseSec')
  'auto5c-extras-not-wired' = @('eng', 'AutoRace.Extras(FenixNet.SignedIn, GhostNet.SignedIn', 'AutoRace.Extras(false, false')
  'auto5c-deadline-ignores-extras' = @('eng', 'budget.GiveUpAt(mode, started.Concat(queued).Any(c => c.Fenix || c.Ghost))', 'budget.GiveUpAt(mode)')
  'e102-late-first-waits' = @('judge', '			if (fe < first) fe = first;', '')  # 0.13.0-test2: the clamp lives in the full-scan path only (quick returns first)
  # 0.11.6
  'foreign-old-tolerance' = @('judge', 'foreign <= best * ForeignTolerance + ForeignSlackMs', 'foreign <= best * 1.5')
  'no-foreign-finalist' = @('judge', 'if (f != null) top[k - 1] = f;', '')
  'ping-pick-ignores-foreign' = @('judge', 'var f = byPing.FirstOrDefault(e => e.Foreign && e.Ping >= 0);', 'Entry f = null;')
  'foreign-from-label-only' = @('judge', 'if (string.IsNullOrWhiteSpace(loc)) return methodForeign;', 'return methodForeign;')
  'connect-wait-ignored' = @('judge', 'var legacy = ConnectWaitSec > 0 ? TimeSpan.FromSeconds(ConnectWaitSec)', 'var legacy = false ? TimeSpan.FromSeconds(ConnectWaitSec)')
  'tun-up-ui-missing' = @('gate', 'try { OnTunUp?.Invoke(c); } catch { }', '')
  # 0.12.0-test: 'last-candidate-torn-down' retired with KeepLast (the rule is now the opposite: no TUN without data → 'keep-last-without-data')
  'tun-up-ui-after-slow-work' = @('gate', ('				try { OnTunUp?.Invoke(c); } catch { }' + "`n" + '				if (AfterTunUp != null) await AfterTunUp(c, ct).ConfigureAwait(false);'), ('				if (AfterTunUp != null) await AfterTunUp(c, ct).ConfigureAwait(false);' + "`n" + '				try { OnTunUp?.Invoke(c); } catch { }'))
  'end-to-end-single-host' = @('probe', 'foreach (var (h, p) in targets)', 'foreach (var (h, p) in new[] { targets[0] })')
  # 0.11.6 exit-prefs
  'direct-psiphon-not-demoted' = @('judge', 'Unstable(name) && v >= 0 && !double.IsInfinity(v)', 'false && v >= 0 && !double.IsInfinity(v)')
  'demotion-ignored-in-phase1' = @('judge', 'int PingKey(Entry e) => e.Ping < 0 ? int.MaxValue : trulyBest ? e.Ping : (int)Demote(e.Name, e.Ping);', 'int PingKey(Entry e) => e.Ping < 0 ? int.MaxValue : e.Ping;')
  # 0.11.9: 'demotion-ignored-in-score' retired with the 1.5x + 300 phase-2 score demotion it covered (replaced by the phase-2 margin below, now 60%)
  'no-family-foreign-preference' = @('judge', 'foreach (var fam in ForeignFirstFamilies)', 'foreach (var fam in new string[0])')
  'direct-auto-no-foreign' = @('judge', '(mode == Mode.Auto && !AutoStyle.TrulyBest(autoStyle)) || (mode == Mode.Direct &&', '(mode == Mode.Auto && !AutoStyle.TrulyBest(autoStyle)) || (false &&')
  'full-scan-ignored' = @('judge', 'var fe = Total.HasValue ? Total.Value - Reserve - Phase2Room : first + FullUnlimitedWait;', 'var fe = first + LateGrace;')
  'full-scan-no-phase2-room' = @('judge', 'Total.Value - Reserve - Phase2Room', 'Total.Value - Reserve')
  'full-scan-few-finalists' = @('judge', 'internal int Finalists => Full ?', 'internal int Finalists => false ?')
  'scan-kind-not-parsed' = @('judge', '		var t = (v ?? "").Trim();', '		return Default; var t = (v ?? "").Trim();')
  # 0.11.9: direct-psiphon wins phase 2 only when >= 60% better (was 40%) than the best other healthy finalist, except the user's explicit Psiphon exit
  'psiphon-phase2-no-margin' = @('judge', '		if (psiphonHandicap)', '		if (false)')
  'psiphon-margin-too-small' = @('judge', 'psiphonScore <= bestOther * (1 - PsiphonPhase2Margin)', 'psiphonScore <= bestOther * (1 - 0.40)')
  'psiphon-margin-on-user-choice' = @('judge', '!(mode == Mode.Direct && directBranch == "psiphon") && !(mode == Mode.Auto && AutoStyle.TrulyBest(autoStyle))', 'true')
  'auto-best-still-prefers-foreign' = @('judge', '(mode == Mode.Auto && !AutoStyle.TrulyBest(autoStyle))', '(mode == Mode.Auto)')
  'auto-best-keeps-psiphon-margin' = @('judge', '&& !(mode == Mode.Auto && AutoStyle.TrulyBest(autoStyle))', '')
  'auto-best-foreign-steals' = @('judge', 'this.preferForeign = preferForeign && !trulyBest;', 'this.preferForeign = preferForeign;')
  'psiphon-only-healthy-dropped' = @('judge', '			if (other != null)', '			if (other == null) return PingWinner(finalists.Where(e => !Unstable(e.Name)).ToList()) ?? finalists[0];' + "`n" + '			if (other != null)')
  # 0.11.9 E301 route cut: a method whose foreign route was cut (DropDiag Route) sits out the races on that network for 10 minutes
  'route-cut-not-excluded' = @('judge', 'var keep = all.Where(c => !cut.Contains(name(c))).ToList();', 'var keep = all.ToList();')
  'route-cut-all-excluded-unconnected' = @('judge', 'if (keep.Count == 0) { allCut = true; return all.ToList(); }', 'if (keep.Count == 0) { allCut = true; return keep; }')
  'route-cut-single-method-excluded' = @('judge', 'if (all.Count <= 1 || cut == null || cut.Count == 0) return all.ToList();', 'if (cut == null || cut.Count == 0) return all.ToList();')
  'route-cut-never-expires' = @('judge', 'foreach (var k in cuts.Where(kv => now - kv.Value.At >= TimeSpan.FromSeconds(CooldownSec)).Select(kv => kv.Key).ToList()) cuts.Remove(k);', '')
  'route-cut-any-network' = @('judge', 'if (kv.Value.Uplink == null || uplink == null || kv.Value.Uplink == uplink) r.Add(kv.Key);', 'r.Add(kv.Key);')
  # 0.12.0-test stability rule: «connected» only after the in-tunnel data check; never a TUN without a working engine (EngineRecovery)
  'keep-last-without-data' = @('gate', 'if (r != null) { try { OnConnected?.Invoke(c); } catch { } return (c, r); }', 'if (r != null || (tunUp && i + 1 >= ranked.Count)) { try { OnConnected?.Invoke(c); } catch { } return (c, r); }')
  # 0.13.0-test4 (CI 51794670701): cleancheck scenario 2 must follow KeepLast — kept-no-data accepted, disconnect before the clean Check
  'ghost-peer-exclude-dropped' = @('eng', '(c.Ghost || c.GhostBranch) && c.GhostPeerExclude != null ? new[] { c.GhostPeerExclude } : null', 'null')
  'clean-kept-no-data-ignored' = @('cc', "`$path = 'kept-no-data'", "`$path = ''")
  'clean-no-disconnect-before-check' = @('cc', "for (`$k = 0; `$k -lt 3 -and -not `$off; `$k++) { `$null = Press `$p.Id @('قطع','لغو'); `$off = WaitBadge `$p '● وصل نیست' 30 }", "`$off = WaitBadge `$p '● وصل نیست' 90")
  'connected-before-data-check' = @('gate', ('				tunUp = AnyTunUp = true;' + "`n"), ('				tunUp = AnyTunUp = true; try { OnConnected?.Invoke(c); } catch { }' + "`n"))
  'recovery-tun-stays-up' = @('rec', ('			await StopTun().ConfigureAwait(false);' + "`n" + '			ct.ThrowIfCancellationRequested(); // teardown/close during StopTun: never restart the engine behind it' + "`n" + '			TunDown = true;' + "`n" + '			Log?.Invoke("TUN and its routes removed'), '			Log?.Invoke("TUN and its routes removed')  # 0.13.0-test2: death path (keepTun=false) only
  'recovery-cap-keeps-tun' = @('rec', '			// 1) engine died: the TUN comes down first, always', ('			if (budget.Count(now) >= RecoveryBudget.Max) return Outcome.CapReached;' + "`n" + '			// 1) engine died: the TUN comes down first, always'))
  'recovery-wait-before-tun-down' = @('rec', '			// 1) engine died: the TUN comes down first, always', ('			if (budget.Count(now) > 0) await Delay(RecoveryBudget.WaitMs[Math.Min(budget.Count(now), 2)], ct).ConfigureAwait(false);' + "`n" + '			// 1) engine died: the TUN comes down first, always'))
  'recovery-uncapped' = @('lh', 'if (n >= Max) return false;', '')
  'recovery-no-backoff' = @('lh', 'waitMs = last.HasValue && now - last.Value < TimeSpan.FromSeconds(QuietSec) ? WaitMs[Math.Min(n, WaitMs.Length - 1)] : 0;', 'waitMs = 0;')
  'recovery-window-never-rolls' = @('lh', 'while (taken.Count > 0 && now - taken.Peek() >= TimeSpan.FromSeconds(WindowSec)) taken.Dequeue();', '')
  'recovery-no-socks-check' = @('rec', ('		if (!socks)' + "`n" + '		{'), ('		if (false)' + "`n" + '		{'))
  'recovery-socks-not-polled' = @('rec', 'tick = null; mayLaunch = true;', 'tick = null; mayLaunch = false;')
  'recovery-single-engine-try' = @('rec', 'for (int i = 0; i < EngineTries && !socks && !(GiveUp?.Invoke() ?? false); i++)', 'for (int i = 0; i < 1 && !socks && !(GiveUp?.Invoke() ?? false); i++)')
  'recovery-no-engine-backoff' = @('rec', 'if (i > 0) await Delay(BackoffMs[Math.Min(i - 1, BackoffMs.Length - 1)], ct).ConfigureAwait(false);', '')
  'recovery-no-tun-check' = @('rec', '		if (tun) return Outcome.Recovered;', '		return Outcome.Recovered;')
  'recovery-tun-fail-keeps-tun' = @('rec', ('		await StopTun().ConfigureAwait(false);' + "`n" + '		TunDown = true;' + "`n" + '		Log?.Invoke("no data through the TUN'), ('		TunDown = true;' + "`n" + '		Log?.Invoke("no data through the TUN'))  # kill switch holder: non-hold TUN-fail removal only
  'recovery-tun-after-cancel' = @('rec', ('		ct.ThrowIfCancellationRequested();' + "`n" + '		bool tun = false;'), '		bool tun = false;')
  'recovery-socks-error-counts-ok' = @('rec', 'catch (Exception) { return false; } // a probe that failed', 'catch (Exception) { return true; } // a probe that failed')
  # 0.13.0 kill switch holder: engine death / failure / cap under the hold never opens foreign traffic
  'killswitch-hold-ignored' = @('rec', 'if (keepTun || holdTun)', 'if (keepTun)')
  'killswitch-hold-without-want' = @('rec', 'internal static bool Hold(bool killSwitch, bool wantConnected) => killSwitch && wantConnected;', 'internal static bool Hold(bool killSwitch, bool wantConnected) => killSwitch;')
  'killswitch-hold-when-off' = @('rec', 'internal static bool Hold(bool killSwitch, bool wantConnected) => killSwitch && wantConnected;', 'internal static bool Hold(bool killSwitch, bool wantConnected) => wantConnected;')
  'killswitch-failure-races-open' = @('rec', 'internal static AfterFailure After(bool hold, bool tunHeld) => hold && tunHeld ? AfterFailure.HoldAndRetry : AfterFailure.RaceOrDisconnect;', 'internal static AfterFailure After(bool hold, bool tunHeld) => AfterFailure.RaceOrDisconnect;')
  'killswitch-failure-holds-without-tun' = @('rec', 'internal static AfterFailure After(bool hold, bool tunHeld) => hold && tunHeld ? AfterFailure.HoldAndRetry : AfterFailure.RaceOrDisconnect;', 'internal static AfterFailure After(bool hold, bool tunHeld) => hold ? AfterFailure.HoldAndRetry : AfterFailure.RaceOrDisconnect;')
  'killswitch-retry-instant' = @('rec', 'internal const int RetryAfterMs = 30000;', 'internal const int RetryAfterMs = 0;')
  'killswitch-socks-fail-removes-tun' = @('rec', 'if (holdTun) { await EnsureBlockerAsync(ct).ConfigureAwait(false); Log?.Invoke("kill switch: the restarted engine carries no data', 'if (holdTun) { await StopTun().ConfigureAwait(false); TunDown = true; Log?.Invoke("kill switch: the restarted engine carries no data')
  'killswitch-tun-fail-removes-tun' = @('rec', 'if (holdTun) { await EnsureBlockerAsync(ct).ConfigureAwait(false); Log?.Invoke("kill switch: no data through the TUN', 'if (holdTun) { await StopTun().ConfigureAwait(false); TunDown = true; Log?.Invoke("kill switch: no data through the TUN')
  'killswitch-blocker-not-raised' = @('rec', 'if (holdTun && !await EnsureBlockerAsync(ct).ConfigureAwait(false)) return Outcome.TunDown;', '')
  'killswitch-blocker-assumes-up' = @('rec', 'if (TunUp == null || TunUp()) { TunDown = false; return true; }', 'if (true) { TunDown = false; return true; }')
  'killswitch-blocker-fail-hidden' = @('rec', 'catch (Exception ex) { TunDown = true; Log?.Invoke("kill switch: blocker TUN could not be raised (" + ex.Message + ")"); return false; }', 'catch (Exception ex) { TunDown = false; Log?.Invoke("kill switch: blocker TUN could not be raised (" + ex.Message + ")"); return true; }')
  'killswitch-mf-hold-not-wired' = @('mf', 'rec.RunAsync(recBudget, healthClock.Elapsed, cts.Token, keepTun: stall, holdTun: hold)', 'rec.RunAsync(recBudget, healthClock.Elapsed, cts.Token, keepTun: stall)')
  'killswitch-mf-failure-races' = @('mf', 'KillSwitchPlan.After(hold, !rec.TunDown) == KillSwitchPlan.AfterFailure.HoldAndRetry', 'false')
  'killswitch-mf-singbox-races' = @('mf', 'if (h == Err.SingBoxDied && KillSwitchPlan.Hold(Methods.KillSwitch, wantConnected) && tunnel.Active != null)', 'if (false)')
  'killswitch-eng-tunheld-always' = @('eng', 'internal bool TunHeld => singBox != null && !singBox.Exited && TunUp();', 'internal bool TunHeld => true;')
  # 0.12.0-test fast recovery (owner request 2026-12-20): no backoff on the first two recoveries, short retry backoff, last good endpoint first,
  # hedged SOCKS check with a hard per-probe cap, give up on a route-cut verdict
  # 0.12.0-e203c
  'e203c-wait-without-quiet' = @('lh', 'waitMs = last.HasValue && now - last.Value < TimeSpan.FromSeconds(QuietSec) ? WaitMs[Math.Min(n, WaitMs.Length - 1)] : 0;', 'waitMs = WaitMs[Math.Min(n, WaitMs.Length - 1)];')
  'e203c-quiet-from-first' = @('lh', 'taken.Enqueue(now); last = now;', 'taken.Enqueue(now); last ??= now;')
  'e203c-quiet-too-long' = @('lh', 'internal const double QuietSec = 60;', 'internal const double QuietSec = 120;')
  'e203c-quiet-too-short' = @('lh', 'internal const double QuietSec = 60;', 'internal const double QuietSec = 30;')
  'recovery-old-budget-waits' = @('lh', 'internal static readonly int[] WaitMs = { 0, 0, 3000 };', 'internal static readonly int[] WaitMs = { 0, 3000, 10000 };')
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
  'e203-old-fixed-8s-window' = @('gate', 'internal const int BaseMs = 25000, EngineFloorMs = 25000, PsiphonFloorMs = 60000, TorFloorMs = 55000, MaxMs = 60000;', 'internal const int BaseMs = 8000, EngineFloorMs = 8000, PsiphonFloorMs = 8000, TorFloorMs = 8000, MaxMs = 8000;')
  'e203-base-below-dns-timeout' = @('gate', 'internal const int BaseMs = 25000,', 'internal const int BaseMs = 8000,')
  'e203-no-psiphon-floor' = @('gate', 'psiphon ? PsiphonFloorMs : tor ? TorFloorMs', 'psiphon ? BaseMs : tor ? TorFloorMs')
  # 0.13.0-test2: 'e203-no-engine-floor' retired (equivalent: BaseMs = EngineFloorMs = 25 s); replaced by the engine floor taking Psiphon's 60 s
  'e203-engine-floor-psiphon' = @('gate', 'engineOrHybrid ? EngineFloorMs : BaseMs', 'engineOrHybrid ? PsiphonFloorMs : BaseMs')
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
  'e203-eng-no-floor' = @('eng', ('			FloorMs = c => PostTun.FloorMs(c.Psiphon, c.Hybrid || (c.Outline && !c.Psiphon), c.Tor), // Tor: 55 s post-TUN window (slow circuits)' + "`n"), '')
  'e203-eng-no-demotion' = @('eng', ('			OnDataFail = c => DemoteAfterDataFail(c, ranked.Count > 1 || LastRaceSize > 1, NetWatch.UplinkId, log),' + "`n"), '')
  'e203-eng-old-proxy-text' = @('eng', '{(lastV != null ? lastV.Summary() : "هیچ روشی از داخل خودش جواب سرتاسری نداد")}" + (foreignVpn != null ? $"؛ VPN خارجی «{foreignVpn}» پیش از اتصال فعال بود و خروجی پایه از آن سنجیده شد، نه IP واقعی — آن را ببندید و دوباره امتحان کنید" : ""));', '{(lastV != null ? lastV.Summary() : "هیچ روشی از داخل خودش جواب سرتاسری نداد")}؛ VPN/پروکسی دیگر را ببندید" + (foreignVpn != null ? $"؛ VPN خارجی «{foreignVpn}» پیش از اتصال فعال بود و خروجی پایه از آن سنجیده شد، نه IP واقعی — آن را ببندید و دوباره امتحان کنید" : ""));')
  'e203-eng-hint-not-first' = @('eng', '$"{PostTun.E203Hint(gate.AnyTunUp, leak, gate.LastWindowMs)}؛ {lastV?.Why ?? gate.LastWhy}؛ {exit}؛ ', '$"{lastV?.Why ?? gate.LastWhy}؛ {PostTun.E203Hint(gate.AnyTunUp, leak, gate.LastWindowMs)}؛ {exit}؛ ')
  'e203-eng-leak-from-any-why' = @('eng', 'bool leak = (lastV?.Why ?? "").StartsWith(TunCheck.CritExit, StringComparison.Ordinal);', 'bool leak = lastV?.Why != null;')
  'e203-eng-cache-kept' = @('eng', '_ = Task.Run(() => { var m = ForgetScanCache(c, uplink); if (m != null) log?.Report(m); });', '')
  'e203-eng-no-route-cut' = @('eng', 'if (alternatives) { RouteCuts.Shared.Cut(c.Name, uplink, RouteCuts.Now);', 'if (alternatives) {')
  'e203-eng-bpb-cache-kept' = @('eng', 'return BpbWarpScan.Forget(uplink) ?', 'return false ?')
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
  'throttle-priority-masque-bpb-first' = @('sg', 'if (mode == Mode.Masque) return scanner == Warpscout ? 0 : scanner == Bpb ? 1 : 2;', '')
  'throttle-priority-n64-not-last' = @('sg', 'return scanner == Bpb ? 0 : scanner == Warpscout ? 1 : 2;', 'return scanner == Bpb ? 0 : scanner == Warpscout ? 2 : 1;')
  'throttle-board-key-not-set' = @('sg', 'internal void Set(string key, T value) => Get(key).TrySetResult(value);', 'internal void Set(string key, T value) { }')
  'throttle-board-close-leaves-waiters' = @('sg', 'closed = true; foreach (var t in m.Values) t.TrySetResult(null);', 'closed = true;')
  'throttle-board-late-key-waits' = @('sg', '				if (closed) t.TrySetResult(null); // asked after the scanner ended: no result, never a wait', '')
  'fallback-counts-from-race-start' = @('sg', 'double from = l.Count == 0 ? 0 : l.All(x => x.HasValue) ? l.Max(x => x.Value) : capSec;', 'double from = 0;')
  'fallback-first-primary-only' = @('sg', 'l.All(x => x.HasValue) ? l.Max(x => x.Value) : capSec;', 'l.Any(x => x.HasValue) ? l.Where(x => x.HasValue).Min(x => x.Value) : capSec;')
  'fallback-uncapped' = @('sg', '		if (from > capSec) from = capSec;', '')
  'ping-unmeasured-as-no-answer' = @('judge', 'internal static int PingResult(bool finished, int value) => value >= 0 ? value : finished ? value : PingNotMeasured;', 'internal static int PingResult(bool finished, int value) => finished ? value : -1;')
  'ping-unmeasured-text-missing' = @('judge', 'internal static string PingText(int ping) => ping == PingNotMeasured ? PingNotMeasuredText : null;', 'internal static string PingText(int ping) => null;')
  'ping-unmeasured-sorts-first' = @('judge', 'internal const int PingNotMeasured = -2;', 'internal const int PingNotMeasured = 0;')
  'throttle-eng-bpb-no-turn' = @('eng', 'ct, turn: Turn(ScanGate.Bpb), window: Window,', 'ct, window: Window,')
  'throttle-eng-turns-before-plan' = @('eng', '		plannedAll.TrySetResult(true); // every scanner of this race is planned: turns are handed out from here', '')
  'throttle-eng-ws-gate-not-freed' = @('eng', 'finally { gate.Done(ScanGate.Warpscout); wsBoard.Close(); }', 'finally { wsBoard.Close(); }')
  'throttle-eng-n64-not-fallback-only' = @('eng', 'gate.Plan(ScanGate.BpbNat64, ScanGate.Priority(ScanGate.BpbNat64, mode), n64FallbackOnly);', 'gate.Plan(ScanGate.BpbNat64, ScanGate.Priority(ScanGate.BpbNat64, mode));')
  'throttle-eng-n64-fallback-only-wrong' = @('eng', '.All(c => c.FallbackNote != null);', '.Any(c => c.FallbackNote != null);')
  'throttle-eng-ws-waits-all-keys' = @('eng', 'var key = board.For(WsKey);', 'var key = Ws.ContinueWith(t => t.Result.For(WsKey));')
  'throttle-eng-ws-wait-from-race-start' = @('eng', 'await Task.WhenAny(key, Gate?.Started(ScanGate.Warpscout) ?? Task.CompletedTask).ConfigureAwait(false);', '')
  'throttle-eng-n64-waits-all-gateways' = @('eng', 'var g = Nat64Board.For(BpbNat64Cc);', 'var g = BpbNat64.ContinueWith(t => t.Result.For(BpbNat64Cc));')
  'throttle-eng-fallback-fixed-delay' = @('eng', 'if (FallbackNote != null && Primaries != null) { await WaitFallbackAsync(ct); Stage = null; sw.Restart(); }', 'if (false) { }')
  'throttle-eng-fallback-note-by-clock' = @('eng', '!fbNoted.Contains(x.FallbackNote) && x.FallbackStarted)', '!fbNoted.Contains(x.FallbackNote) && clock.Elapsed.TotalSeconds >= x.Delay)')
  'throttle-eng-no-scan-ready' = @('eng', ' ScanReadyAt = RaceClock?.Elapsed.TotalSeconds ?? 0;', '')
  'throttle-eng-no-primaries' = @('eng', '			c.Primaries = all.Where(p => p.FallbackNote == null).ToList();', '')
  'throttle-eng-outline-not-quiet' = @('eng', 'if (!Hybrid && Gate != null) { Stage = "منتظر پایان اسکن نشانی‌ها"; await Gate.QuietAsync(ScanGate.QuietMaxMs, ct); Stage = null; sw.Restart(); }', '')
  'throttle-eng-ping-dishonest' = @('eng', 'kv.Key.Ping = RaceJudge.PingResult(kv.Value.Task.Status == TaskStatus.RanToCompletion,', 'kv.Key.Ping = RaceJudge.PingResult(true,')
  'throttle-eng-ping-old-text' = @('eng', '{RaceJudge.PingText(e.Ping) ?? Latency.Format(e.Ping)}', '{Latency.Format(e.Ping)}')
  'throttle-ws-no-turn' = @('wsscan', 'var slot = turn == null || run.Count == 0 ? null : await turn(ct).ConfigureAwait(false);', 'var slot = (IDisposable)null;')
  'throttle-ws-cache-waits-turn' = @('wsscan', ('		if (toScan.Count == 0) return o;' + "`n"), ('		var slot0 = turn == null ? null : await turn(ct).ConfigureAwait(false);' + "`n" + '		if (toScan.Count == 0) return o;' + "`n"))
  'throttle-ws-slot-kept' = @('wsscan', 'finally { slot?.Dispose(); }', 'finally { }')
  'throttle-ws-cache-key-late' = @('wsscan', 'Sni = o.Sni }; onKey?.Invoke(kc);', 'Sni = o.Sni };')
  'throttle-ws-scan-key-not-reported' = @('wsscan', 'if (!early) onKey?.Invoke(kr);', '')
  'throttle-bpb-no-turn' = @('bpbscan', 'using var slot = turn == null ? null : await turn(ct).ConfigureAwait(false);', 'IDisposable slot = null;')
  'throttle-bpb-n64-cache-late' = @('bpbscan', 'r.ByCc[g.Cc] = c; onGateway?.Invoke(g.Cc, c);', 'r.ByCc[g.Cc] = c;')
  'throttle-bpb-n64-scan-not-reported' = @('bpbscan', 'r.ByCc[g.Cc] = o; onGateway?.Invoke(g.Cc, o);', 'r.ByCc[g.Cc] = o;')
  # 0.12.0-conn-time (field log 2026-12-21 14:33: «اسکن کامل تا زمان تعیین‌شده» + 10 s picked at 6.5 s): the pick waits for the scan time in full
  # scan (and for second 10 with «خودکار (حداقل ۱۰ ثانیه)»); one family keeps phase 1 open; connect wait + 10 / 15 s; new defaults labelled «پیش‌فرض:»
  'conntime-full-picks-before-scan-time' = @('judge', '			if (Full && Total.HasValue) { var s = Total.Value - Reserve; if (s > t) t = s; }', '')
  'conntime-second-family-no-phase2-room' = @('judge', 'internal TimeSpan RoomAfterPhase1(int groups) => groups >= 2 ? Phase2Room : PingWait;', 'internal TimeSpan RoomAfterPhase1(int groups) => PingWait;')
  'conntime-judge-ignores-families' = @('judge', 'Budget.Phase1End(entries.Min(e => e.ConnectedAt), entries.Select(e => e.Group).Distinct().Count())', 'Budget.Phase1End(entries.Min(e => e.ConnectedAt), 1)')
  'conntime-no-hold' = @('judge', 'internal TimeSpan HoldBeforePick(TimeSpan now) => now >= PickNotBefore ? TimeSpan.Zero : PickNotBefore - now;', 'internal TimeSpan HoldBeforePick(TimeSpan now) => TimeSpan.Zero;')
  'conntime-full-floor-missing' = @('judge', '			if (fe < floor) fe = floor;', '')
  # (retired: 'conntime-quick-floor-missing' — quick scan has no floor; 'conntime-quick-floor-back' covers it coming back)
  # 0.13.0-test2: 'conntime-no-min10' / 'conntime-min10-is-9' retired (the 10 s pick floor and MinPick are gone); replaced by the floor coming back
  'conntime-quick-floor-back' = @('judge', '			var t = TimeSpan.Zero;', '			var t = TimeSpan.FromSeconds(Full ? 0 : 10);')
  'conntime-min10-floor-back' = @('judge', 'internal static int MinPickSec(int s) => 0;', 'internal static int MinPickSec(int s) => s == AutoMin10 ? 10 : 0;')
  'conntime-min10-not-default' = @('judge', 'internal const int Default = Auto;', 'internal const int Default = AutoMin10;')  # 0.13.0-test2: «خودکار» is the default again
  'conntime-no-10-15-options' = @('judge', '{ Auto, 10, 15, 30, 60, 90, 120, 180 }', '{ Auto, 30, 60, 90, 120, 180 }')
  # 0.13.0-test2: 'conntime-no-auto-min10-option' retired (the option is gone on purpose); replaced by it coming back
  'conntime-min10-option-back' = @('judge', '{ Auto, 10, 15, 30, 60, 90, 120, 180 }', '{ AutoMin10, Auto, 10, 15, 30, 60, 90, 120, 180 }')
  'conntime-old-auto-dropped' = @('judge', '{ Auto, 10, 15, 30, 60, 90, 120, 180 }', '{ 10, 15, 30, 60, 90, 120, 180 }')
  # 0.13.0-test2: 'conntime-min10-no-upper-limits' retired (equivalent: ConnectWait.Valid maps a saved -10 to Auto, ConnectWaitSec is never negative);
  # replaced by the saved -10 kept as its own value instead of «خودکار»
  'conntime-min10-kept' = @('judge', 'internal static int Valid(int s) => s == AutoMin10 ? Auto :', 'internal static int Valid(int s) => s == AutoMin10 ? AutoMin10 :')
  # 0.13.0-test2: 'conntime-full-not-default' retired (quick scan is the default again); replaced by full coming back as the default
  'conntime-full-default-back' = @('judge', 'internal const bool Default = false;', 'internal const bool Default = true;')
  # 0.13.0-test2: 'conntime-quick-not-parsed' retired (equivalent: «quick» and an unknown value both give the quick default now); replaced by
  'conntime-full-not-parsed' = @('judge', '		if (string.Equals(t, FullId, StringComparison.OrdinalIgnoreCase)) return true;', '')
  'conntime-no-default-prefix' = @('judge', 'internal static string Of(string title, bool isDefault) => isDefault ? DefaultPrefix + title : title;', 'internal static string Of(string title, bool isDefault) => title;')
  'conntime-prefix-on-every-option' = @('judge', 'internal static string Of(string title, bool isDefault) => isDefault ? DefaultPrefix + title : title;', 'internal static string Of(string title, bool isDefault) => DefaultPrefix + title;')
  # 0.13.0-test2: 'conntime-min10-title' retired (‎-10 is never shown: Valid turns it into «خودکار»); replaced by a saved ‎-10 being kept
  'conntime-saved-min10-kept' = @('judge', 'internal static int Valid(int s) => s == AutoMin10 ? Auto :', 'internal static int Valid(int s) => s == AutoMin10 ? AutoMin10 :')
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
  'own-eng-real-ip-first' = @('eng', ': OwnLeftovers.MeasureAfterCleanup(() => Leftovers() != null, () => { int k0 = Proc.KillStrays(); if (k0 > 0) log.Report(Err.Note(Err.StraysKilled, $"{k0} پردازش (پیش از سنجش IP واقعی)")); EnsureClean(log); }, () => TunProbe.RealIpAsync(6000));', ': TunProbe.RealIpAsync(6000);')
  'own-eng-no-ensureclean' = @('eng', ' EnsureClean(log); }, () => TunProbe.RealIpAsync(6000));', ' }, () => TunProbe.RealIpAsync(6000));')
  'own-eng-kill-old-rule' = @('eng', 'try { if (OwnLeftovers.Removable(Whose(x, n))) { x.Kill();', 'try { if (n == "rah-outline" || x.MainModule.FileName.StartsWith(Paths.Engine(""), StringComparison.OrdinalIgnoreCase)) { x.Kill();')
  'own-eng-count-old-rule' = @('eng', 'try { if (OwnLeftovers.Removable(Whose(x, n))) k++; }', 'try { if (x.MainModule.FileName.StartsWith(Paths.Engine(""), StringComparison.OrdinalIgnoreCase)) k++; }')
  'own-eng-no-live-lookup' = @('eng', 'OwnLeftovers.Classify(exe, n, Paths.Engines, File.Exists, AppLiveIn)', 'OwnLeftovers.Classify(exe, n, Paths.Engines, File.Exists, _ => false)')
  'own-eng-engine-counts-as-app' = @('eng', '				if (Array.IndexOf(EngineNames, p.ProcessName) >= 0) continue;' + "`n", '')
  # 0.13.0-test2 (E404/E405 review): Tor layout, teardown settle, tracked disposals
  'own-tor-layout-ignored' = @('own', 'string dir = EnginesDirOf(Dir(exe), name);', 'string dir = Dir(exe);')
  'own-tor-pt-not-under-tor' = @('own', '			&& string.Equals(Name(Dir(dir)), TorDir, StringComparison.OrdinalIgnoreCase)) return Dir(Dir(dir));', '			) return Dir(Dir(dir));')
  'own-tor-layout-any-name' = @('own', 'if (string.Equals(name, "tor", StringComparison.OrdinalIgnoreCase) && string.Equals(Name(dir), TorDir', 'if (string.Equals(Name(dir), TorDir')
  'own-lyrebird-layout-any-name' = @('own', 'if (string.Equals(name, "lyrebird", StringComparison.OrdinalIgnoreCase) && string.Equals(Name(dir), PtDir', 'if (string.Equals(Name(dir), PtDir')
  'own-tor-layout-case' = @('own', 'internal const string TorDir = "tor", PtDir = "pluggable_transports";', 'internal const string TorDir = "Tor", PtDir = "PluggableTransports";')
  'settle-no-grace' = @('own', 'left != null && (waited < graceMs ||', 'left != null && (false ||')
  'settle-ignores-pending' = @('own', '(waited < pendingCapMs && Busy())', 'false')
  'settle-error-is-clean' = @('own', 'string Look() { try { return leftovers(); } catch { return "?"; } }', 'string Look() { try { return leftovers(); } catch { return null; } }')
  'own-eng-no-tor-names' = @('eng', '"xray", "warpscout", "tor", "lyrebird" };', '"xray", "warpscout" };')
  'own-eng-e405-first-look' = @('eng', 'var left = OwnLeftovers.Settle(Leftovers, () => Cleanup.Busy, Thread.Sleep, TunTeardown.GraceMs, 15000, 250);', 'var left = Leftovers();')
  'own-eng-drop-untracked' = @('eng', 'Cleanup.Background(new[] { c }, 15000); },', 'Task.Run(() => Cleanup.DisposeAll(new[] { c }, 15000)); },')
  'own-eng-unused-untracked' = @('eng', 'if (unused.Count > 0) Cleanup.Background(unused, 15000);', 'if (unused.Count > 0) _ = Task.Run(() => Cleanup.DisposeAll(unused, 15000));')
  'own-eng-race-no-pending-wait' = @('eng', 'await Task.WhenAny(Task.WhenAll(pendingCleanup, Cleanup.Pending()), Task.Delay(15000, ct));', 'await Task.WhenAny(pendingCleanup, Task.Delay(15000, ct));')
  'own-eng-teardown-no-wait' = @('eng', '		try { Cleanup.Pending().Wait(15000); } catch { } // 0.13.0-test2: our own background disposals are not strays (E404)' + "`n", '')
  # 0.12.0-scan-window (field log 2026-12-21, 10 s: BPB / warpscout 11–14 s, pick at 9.5 s; wg-nat64-fi in-method OK, TUN 0/3)
  'window-unlimited-gets-one' = @('sg', 'lv == null || lv.TotalSec <= 0 ? (int?)null :', 'lv == null ? (int?)null :')
  'window-whole-pick-time' = @('sg', 'internal const double Share = 0.65;', 'internal const double Share = 1.0;')
  'window-no-minimum' = @('sg', 'return (int)Math.Max(MinLeftMs, d.Value - raceMs);', 'return (int)(d.Value - raceMs);')
  'window-from-race-start' = @('sg', 'return (int)Math.Max(MinLeftMs, d.Value - raceMs);', 'return (int)Math.Max(MinLeftMs, d.Value);')
  'window-not-wired' = @('eng', 'Func<int?> Window = () => ScanWindow.LeftMs(lv, clock.ElapsedMilliseconds);', 'Func<int?> Window = () => null;')
  'bpb-no-early-handover' = @('eng', 'window: Window, onEarly: e => bpbFirst.TrySetResult(e));', 'window: Window);')
  'bpb-engine-waits-whole-scan' = @('eng', 'var b = BpbFirst ?? Bpb;', 'var b = Bpb;')
  'bpb-first-never-set-without-early' = @('eng', '_ = Candidate.Bpb.ContinueWith(t => bpbFirst.TrySetResult(t.Status == TaskStatus.RanToCompletion ? t.Result : null), TaskScheduler.Default);', '')
  'nat64-bpb-no-window' = @('eng', 'onGateway: (cc, o) => n64Board.Set(cc, o), window: Window); }', 'onGateway: (cc, o) => n64Board.Set(cc, o)); }')
  'warpscout-no-window' = @('eng', 'Turn(ScanGate.Warpscout), kr => wsBoard.Set(kr.Key, kr), Window); }', 'Turn(ScanGate.Warpscout), kr => wsBoard.Set(kr.Key, kr)); }')
  'bpb-first-stale' = @('eng', 'Candidate.Bpb = null; Candidate.BpbFirst = null;', 'Candidate.Bpb = null;')
  'tun-v6-only-outline' = @('eng', 'Methods.Nat64Book.Select(x => x.Prefix + "/96").ToArray() : null, c.V6Bypass(),', 'Methods.Nat64Book.Select(x => x.Prefix + "/96").ToArray() : null,')
  'tun-v6-no-hybrid-warps' = @('eng', 'foreach (var x in new[] { this }.Concat(warps ?? new Candidate[0]).Concat(', 'foreach (var x in new[] { this }.Concat(')
  'tun-v6-no-bpb-endpoints' = @('eng', 'bpbEps = o.Endpoints.Take(BpbWarp.EngineEndpoints).ToArray();', '')
  'tun-v6-stale-bpb-endpoints' = @('eng', 'if (OnBpb) bpbEps = null;', '')
  'tun-v6-no-gateway' = @('eng', 'all.Add(SingBoxConfig.EngineV6Bypass(a, eps, Nat64PrefixOf(x.Name)));', 'all.Add(SingBoxConfig.EngineV6Bypass(a, eps, null));')
  # P0 resurrection fence + async FormClosing (teardown/close must never let a recovery raise the TUN behind it)
  'p0-formclosing-no-cancel' = @('mf', 'e.Cancel = true;', 'e.Cancel = false;')
  'p0-formclosing-no-rec-cancel' = @('mf', 'try { rc?.Cancel(); } catch { } var rt = recTask; if (!rt.IsCompleted) try { await Task.WhenAny(rt, Task.Delay(15000)); } catch { } } // close: cancel recovery', 'var rt = recTask; } // close: cancel recovery')
  'p0-formclosing-sync-dispose' = @('mf', ('			await Task.Run(() =>' + "`n" + '			{' + "`n" + '				t?.Dispose(null, false); // Tunnel.dead fences any late sing-box spawn / engine restart behind this' + "`n" + '				// بستن وسط «در حال اتصال»: موتورهای مسابقه هنوز تونل ندارند؛ همین‌جا بسته شوند تا بار بعد E404 نشود' + "`n" + '				try { if (Proc.KillStrays() > 0) { System.Threading.Thread.Sleep(300); Proc.KillStrays(); NetFix.Cleanup(false); } } catch { }' + "`n" + '			});'), ('			t?.Dispose(null, false);' + "`n" + '			try { if (Proc.KillStrays() > 0) { System.Threading.Thread.Sleep(300); Proc.KillStrays(); NetFix.Cleanup(false); } } catch { }'))
  'p0-recovering-cleared-before-wait' = @('mf', 'watch.Stop(); clock.Stop(); deadProbes = 0; dropNoted = false; connGen++; probing = false; routeVerdictGen = -1;', 'watch.Stop(); clock.Stop(); deadProbes = 0; dropNoted = false; connGen++; probing = false; recovering = false; routeVerdictGen = -1;')
  'p0-recovery-no-ct-after-restart' = @('rec', 'ct.ThrowIfCancellationRequested(); // P0: restart ignored the token (sync engine spawn) and teardown/close cancelled meanwhile: no SOCKS/TUN step behind it', '')
  'p0-recovery-no-ct-after-stoptun' = @('rec', 'ct.ThrowIfCancellationRequested(); // teardown/close during StopTun: never restart the engine behind it', '')
  'p0-tunnel-dispose-not-dead' = @('eng', 'dead = true;', '')
  'p0-tunnel-spawn-no-dead-check' = @('eng', ('			if (dead) throw new OperationCanceledException("tunnel disposed");' + "`n" + '			ct.ThrowIfCancellationRequested();'), '			ct.ThrowIfCancellationRequested();')
  'p0-tunnel-stoptun-no-gate' = @('eng', ('		lock (tunGate) // serialized with the sing-box spawn and Dispose: no spawn can slip between capture and stop' + "`n" + '		{'), '		{')
  'p0-tunnel-restart-resurrects' = @('eng', 'if (dead) { try { a.StopGracefully(); } catch { } return false; } // disposed mid-restart: the respawned engine must not outlive the Tunnel', '')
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
  if (-not (Mut-Want $files[$m.Value[0]])) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8  # UTF-8 also on Windows PowerShell 5.1 (Persian patterns)
  # the Windows checkout (core.autocrlf) gives CRLF; multi-line patterns are written with `n (as in stabmutants.ps1)
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $d = Join-Path $work $m.Key; New-Item -ItemType Directory $d -Force | Out-Null
  $f = Join-Path $work "Race-$($m.Key).cs"   # outside the copy (not globbed twice)
  Set-Content -Path $f -Value $src.Replace($pat, $m.Value[2]) -NoNewline -Encoding utf8
  Copy-Item tools/racetest/P.cs $d
  Set-Content -Path (Join-Path $d 'racetest.csproj') -Value $proj -NoNewline -Encoding utf8   # same project file, same relative paths
  Set-Content -Path (Join-Path $d 'rah-src-override.txt') -Value "$($files[$kind])=$f" -Encoding utf8   # wiring checks (ReadSrc) must read the mutated copy for compiled kinds too (rec: the ct-after-restart wiring read the original EngineRecovery.cs, so that mutant survived)
  if ($props[$kind]) { $arg = "-p:$($props[$kind])=$f" }
  else { $arg = '-p:RahNoOverride=1' }   # wiring-only source: read by tools/racetest ReadSrc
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
Mut-Summary
if ($bad -gt 0) { exit 1 }
"ALL RACE MUTANTS KILLED"
exit 0
