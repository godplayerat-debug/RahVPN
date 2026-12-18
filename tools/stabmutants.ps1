# 0.11.6: each stability test must fail without the part it covers. Builds tools/stabtest against mutated copies of LinkHealth.cs / TunTeardown.cs.
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
$files = @{ health = 'src/app/Rah/LinkHealth.cs'; down = 'src/app/Rah/TunTeardown.cs'; sb = 'src/app/Rah/SingBoxConfig.cs'; ui = 'src/app/Rah/UiText.cs' }
$props = @{ health = 'LinkHealthSrc'; down = 'TunTeardownSrc'; sb = 'SingBoxSrc'; ui = 'UiTextSrc' }
$mutants = [ordered]@{
  'no-data-state-never-shown' = @('health', 'if (!noData && fails >= NoDataAfterFails) { noData = true; show = true; }', 'if (false) { noData = true; show = true; }')
  'ok-not-reported' = @('health', 'return was ? Act.ShowOk : Act.None;', 'return Act.None;')
  'no-engine-restart' = @('health', 'restarts++; lastRestart = now;' + "`n" + '			return Act.RestartEngine;', 'return Act.None;')
  'no-auto-reconnect' = @('health', 'autoReconnects.Enqueue(now);' + "`n" + '			badSince = now; restarts = 0;' + "`n" + '			return Act.Reconnect;', 'return Act.None;')
  'reconnect-uncapped' = @('health', 'return autoReconnects.Count < MaxAutoReconnects;', 'return true;')
  'repair-while-network-down' = @('health', 'if (!netUp) { netWasDown = true; return show ? Act.ShowNoData : Act.None; }', '')
  'no-restart-on-network-return' = @('health', 'if (now - lastRestart >= TimeSpan.FromSeconds(NetBackRestartGapSec)) { restarts++; lastRestart = now; badSince = now; return Act.RestartEngine; }', '')
  'slow-probe-when-failing' = @('health', 'internal int NextDelayMs => noData || fails > 0 ? BadIntervalMs : OkIntervalMs;', 'internal int NextDelayMs => OkIntervalMs;')
  'long-retry-backoff' = @('health', 'Math.Min(10000, 2000 << Math.Min(attempt, 3))', '2000 << Math.Min(attempt, 6)')
  'tun-same-name' = @('down', 'var free = Names.Where(n => !p.Contains(n)).ToList();', 'var free = Names.ToList(); return Names[0];')
  'heavy-cleanup-at-once' = @('down', 'if (singBoxAlive || sinceStopMs < GraceMs) return Step.Wait;', '')
  'masque-default-keepalive' = @('health', '("AETHER_MASQUE_H2_KEEPALIVE_SECS", "5"), ("AETHER_MASQUE_H2_KEEPALIVE_TIMEOUT_SECS", "8"),', '')
  'engine-dns-cloudflare' = @('sb', 'engineDns = PickEngineDns(new[] { engineDns });', 'engineDns = "1.1.1.1";')
  'psiphon-udp-blackhole' = @('sb', 'string udpReject = udpOk || only ? "" :', 'string udpReject = true ? "" :')
  'udp-reject-in-only-mode' = @('sb', 'string udpReject = udpOk || only ? "" :', 'string udpReject = udpOk ? "" :')
  'traffic-ignored' = @('health', 'bool active = Math.Max(rxWin, txWin) >= AliveBytes;', 'bool active = false;')
  'traffic-override-uncapped' = @('health', 'if (active && netUp && overrides < MaxActiveOverrides)', 'if (active && netUp)')
  'no-busy-timeout' = @('health', 'internal int ProbeTimeoutMs => Busy ? BusyProbeTimeoutMs :', 'internal int ProbeTimeoutMs => false ? BusyProbeTimeoutMs :')
  'speed-tun-caps-each-direction' = @('health', 'if (total >= phys) return (dPhysRx, dPhysTx);', 'return (Math.Min(dTunRx, dPhysRx), Math.Min(dTunTx, dPhysTx));')
  'no-dns-cleanup-after-kill' = @('down', 'return forcedStop ? Step.DnsCleanup : Step.Done;', 'return Step.Done;')
  'ready-gate-never-waits' = @('down', 'if (ok) return true;', 'return true;')
  'no-bidi-isolation' = @('ui', 'return Latin.Replace(s, x => Lri + x.Value + Pdi);', 'return s;')
  'hybrid-says-all-methods' = @('ui', 'Mode.Hybrid => ', 'Mode.Hybrid when false => ')
  'probe-waits-for-all' = @('down', 'if (t.Status == TaskStatus.RanToCompletion && t.Result) return true;', '')
}
$bad = 0
foreach ($m in $mutants.GetEnumerator()) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Stab-$($m.Key).cs"
  Set-Content -Path $f -Value $src.Replace($pat, $m.Value[2]) -NoNewline
  $out = dotnet run --project tools/stabtest/stabtest.csproj --configfile NuGet.Config -f net8.0 "-p:$($props[$kind])=$f" 2>&1
  if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String 'FAIL |error' | Select-Object -First 1))" }
}
if ($bad -gt 0) { exit 1 }
"ALL STABILITY MUTANTS KILLED"
exit 0
