# 0.11.4/0.11.5-test: each race test must fail without the part it covers. Builds tools/racetest against mutated copies of RaceJudge.cs / RaceProbe.cs.
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
$files = @{ judge = 'src/app/Rah/RaceJudge.cs'; probe = 'src/app/Rah/RaceProbe.cs'; gate = 'src/app/Rah/TunGate.cs' }
$props = @{ judge = 'RaceJudgeSrc'; probe = 'RaceProbeSrc'; gate = 'TunGateSrc' }
$mutants = [ordered]@{
  'first-connected-wins' = @('judge', 'if (finalists == null || finalists.Count == 0) return null;', 'if (finalists == null || finalists.Count == 0) return null; return finalists.OrderBy(e => e.ConnectedAt).First();')
  'phase1-ends-at-first-connect' = @('judge', 'if (end < MinPhase1) end = MinPhase1;', '')
  'no-family-grouping' = @('judge', '.Select(g => g.OrderBy(PingKey).ThenBy(e => e.ConnectedAt).First())', '.SelectMany(g => g)')
  'no-stability-check' = @('judge', 'if (good.Count == 0 || success < MinSuccess)', 'if (good.Count == 0)')
  'no-jitter-penalty' = @('judge', 'return median + 0.5 * sd +', 'return median + 0 * sd +')
  'no-foreign-preference' = @('judge', 'if (preferForeign && !best.Foreign)', 'if (false)')
  # 0.11.5
  'loss-penalty-on-4-samples' = @('judge', 'double loss = samples.Count >= MinSamplesForLoss ? (1 - success) * 1000 : 0;', 'double loss = (1 - success) * 1000;')
  'no-bandwidth-in-score' = @('judge', 'e.Score = Demote(e.Name, e.DelayPart + e.BwPart);', 'e.Score = Demote(e.Name, e.DelayPart);')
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
  'long-post-tun-window' = @('gate', 'int window = Math.Min(postTunMs, PostTunMaxMs);', 'int window = postTunMs;')
  'e102-give-up-at-budget' = @('judge', 'return legacy > sel ? legacy : sel;', 'return sel;')
  'e102-late-first-waits' = @('judge', 'if (end < first) end = first;', '')
  # 0.11.6
  'foreign-old-tolerance' = @('judge', 'foreign <= best * ForeignTolerance + ForeignSlackMs', 'foreign <= best * 1.5')
  'no-foreign-finalist' = @('judge', 'if (f != null) top[k - 1] = f;', '')
  'ping-pick-ignores-foreign' = @('judge', 'var f = byPing.FirstOrDefault(e => e.Foreign && e.Ping >= 0);', 'Entry f = null;')
  'foreign-from-label-only' = @('judge', 'if (string.IsNullOrWhiteSpace(loc)) return methodForeign;', 'return methodForeign;')
  'connect-wait-ignored' = @('judge', 'var legacy = ConnectWaitSec > 0 ? TimeSpan.FromSeconds(ConnectWaitSec) : Legacy(mode);', 'var legacy = Legacy(mode);')
  'connected-only-after-data-test' = @('gate', 'try { OnTunUp?.Invoke(c); } catch { }', '')
  'last-candidate-torn-down' = @('gate', 'if (KeepLast && tunUp && i + 1 >= ranked.Count && !ct.IsCancellationRequested)', 'if (false)')
  'tun-up-ui-after-slow-work' = @('gate', ('				try { OnTunUp?.Invoke(c); } catch { }' + "`n" + '				if (AfterTunUp != null) await AfterTunUp(c, ct).ConfigureAwait(false);'), ('				if (AfterTunUp != null) await AfterTunUp(c, ct).ConfigureAwait(false);' + "`n" + '				try { OnTunUp?.Invoke(c); } catch { }'))
  'end-to-end-single-host' = @('probe', 'foreach (var (h, p) in targets)', 'foreach (var (h, p) in new[] { targets[0] })')
  # 0.11.6 exit-prefs
  'direct-psiphon-not-demoted' = @('judge', 'Unstable(name) && v >= 0 && !double.IsInfinity(v)', 'false && v >= 0 && !double.IsInfinity(v)')
  'demotion-ignored-in-phase1' = @('judge', 'static int PingKey(Entry e) => e.Ping < 0 ? int.MaxValue : (int)Demote(e.Name, e.Ping);', 'static int PingKey(Entry e) => e.Ping < 0 ? int.MaxValue : e.Ping;')
  'demotion-ignored-in-score' = @('judge', 'e.Score = Demote(e.Name, e.DelayPart + e.BwPart);', 'e.Score = e.DelayPart + e.BwPart;')
  'no-family-foreign-preference' = @('judge', 'foreach (var fam in ForeignFirstFamilies)', 'foreach (var fam in new string[0])')
  'direct-auto-no-foreign' = @('judge', 'mode == Mode.Auto || (mode == Mode.Direct &&', 'mode == Mode.Auto || (false &&')
  'full-scan-ignored' = @('judge', 'var fe = Total.HasValue ? Total.Value - Reserve - Phase2Room : first + FullUnlimitedWait;', 'var fe = first + LateGrace;')
  'full-scan-no-phase2-room' = @('judge', 'Total.Value - Reserve - Phase2Room', 'Total.Value - Reserve')
  'full-scan-few-finalists' = @('judge', 'internal int Finalists => Full ?', 'internal int Finalists => false ?')
  'scan-kind-not-parsed' = @('judge', 'internal static bool Parse(string v) => string.Equals((v ?? "").Trim(), FullId, StringComparison.OrdinalIgnoreCase);', 'internal static bool Parse(string v) => false;')
}
$bad = 0
foreach ($m in $mutants.GetEnumerator()) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8  # UTF-8 also on Windows PowerShell 5.1 (Persian patterns)
  # the Windows checkout (core.autocrlf) gives CRLF; multi-line patterns are written with `n (as in stabmutants.ps1)
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Race-$($m.Key).cs"
  Set-Content -Path $f -Value $src.Replace($pat, $m.Value[2]) -NoNewline -Encoding utf8
  $out = dotnet run --project tools/racetest/racetest.csproj --configfile NuGet.Config -f net8.0 "-p:$($props[$kind])=$f" 2>&1
  if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String 'FAIL |error' | Select-Object -First 1))" }
}
if ($bad -gt 0) { exit 1 }
"ALL RACE MUTANTS KILLED"
exit 0
