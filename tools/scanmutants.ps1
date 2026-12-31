# 0.11.5-test: each scan test must fail without the part it covers. Builds tools/scantest against mutated copies of ScanPlan.cs / WgHandshake.cs.
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'suite/mutsel.ps1'); Mut-Init 'scan' @('tools/scantest/*', 'tools/scanmutants.ps1')   # CI: changed-files / shard selection (unset = all)
$files = @{ plan = 'src/app/Rah/ScanPlan.cs'; wg = 'src/app/Rah/WgHandshake.cs'; scan = 'src/app/Rah/EndpointScan.cs'; stab = 'src/app/Rah/StabilityPlan.cs' }
$props = @{ plan = 'ScanPlanSrc'; wg = 'WgSrc'; scan = 'ScanSrc'; stab = 'StabSrc' }
$mutants = [ordered]@{
  'stability-default-scan-not-thorough' = @('stab', 'internal const string DefaultScan = "thorough";', 'internal const string DefaultScan = "turbo";')
  'stability-jitter-fixed-10' = @('stab', 'return f + r * (t - f);', 'return 10;')
  'stability-obf-aggressive-no-junk' = @('stab', 'new("aggressive", "تهاجمی", "برای شبکه‌های سخت‌گیر (GFW)", 6, 10)', 'new("aggressive", "تهاجمی", "برای شبکه‌های سخت‌گیر (GFW)", 0, 10)')
  'first-lucky-answer-wins' = @('plan', '.OrderBy(x => x.Ok[(x.Ok.Count - 1) / 2]).ThenByDescending(x => x.Ok.Count)', '.OrderBy(x => x.Ok[0]).ThenByDescending(x => x.Ok.Count)')
  'top-not-one-per-ip' = @('plan', '.GroupBy(kv => kv.Key.Ip).Select(g => g.First())', '.GroupBy(kv => kv.Key).Select(g => g.First())')
  'no-2of3-stability' = @('plan', '.Where(x => x.Ok.Count > 0 && x.Ok.Count * 3 >= x.N * 2)', '.Where(x => x.Ok.Count > 0)')
  'cache-never-expires' = @('plan', 'rows.Where(r => r.Key == key && now - r.At <= (long)CacheMaxAge.TotalSeconds)', 'rows.Where(r => r.Key == key)')
  'cache-not-first' = @('plan', 'foreach (var c in cached ?? Enumerable.Empty<Ep>()) if (l.Count < n && c != null && c.Ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && seen.Add(c)) l.Add(c);', '')
  'reverse-psiphon-gets-peer' = @('plan', 'Has(args, "--psiphon-reverse") != null || ', '')
  'nat64-keeps-fixed-peer' = @('plan', 'if (m.Success) return picks.Get("wg-nat64-" + m.Groups[1].Value) is Ep n && args.Contains("--peer ") ? ReplacePeer(args, n) : null;', 'if (m.Success) return null;')
  'old-scan-level' = @('plan', 'TotalSec = 30, ScanMs = 3000, WgPool = 50,  WgTop = 10', 'TotalSec = 30, ScanMs = 3000, WgPool = 5,  WgTop = 2')
  'tai64-wireguard-go-base' = @('wg', 'ulong t = (1UL << 62) + 37 + (ulong)secs;', 'ulong t = (1UL << 62) + 10 + (ulong)secs;')
  'mac1-over-client-id' = @('wg', '		var mac1 = Blake2s(msg.Take(116)', ('		if (clientId != null) Array.Copy(clientId, 0, msg, 1, 3);' + "`n" + '		var mac1 = Blake2s(msg.Take(116)'))
  'no-client-id' = @('wg', 'if (clientId != null && clientId.Length == 3) Array.Copy(clientId, 0, msg, 1, 3);', '')
  'stage2-no-junk' = @('scan', 'WgProbeAsync(ep, k, timeoutMs, ct, Junk);', 'WgProbeAsync(ep, k, timeoutMs, ct, 0);')
  'masque-random-range-ips' = @('plan', 'foreach (var s in MasqueGatewaysV4) Add(new Ep(IPAddress.Parse(s), 443));', ('foreach (var s in MasqueGatewaysV4) Add(new Ep(IPAddress.Parse(s), 443));' + "`n" + '		var its = MasquePrefixesV4.Select(c => Sample(c, rnd).GetEnumerator()).ToList();' + "`n" + '		for (int guard = 0; l.Count < n && guard < 600; guard++) { var e = its[guard % its.Count]; if (e.MoveNext()) Add(new Ep(e.Current, 443)); }'))
  'masque-cache-unfiltered' = @('plan', 'c.Ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && IsMasqueGateway(c.Ip) && c.Port == 443) Add(c);', 'c.Ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) Add(c);')
  'psiphon-no-near-candidate' = @('plan', '		l.Add(new Item("psiphon-" + NearRegion.ToLowerInvariant(), NearRegion, NearPort));', '')
  'psiphon-near-ignores-user-country' = @('plan', 'if (!string.IsNullOrWhiteSpace(userRegion)) { l.Add(new Item("psiphon", userRegion.Trim(), port)); return l; }', '')
  'psiphon-pair-full-tries' = @('plan', 'instances > 1 ? Math.Max(10, level / instances) : level', 'level')
  'psiphon-near-cold-dir' = @('plan', 'internal static string SeedFrom(string name) => name == "psiphon-" + NearRegion.ToLowerInvariant() ? "psiphon" : null;', 'internal static string SeedFrom(string name) => null;')
  'start-all-at-once' = @('plan', 'bool stagger = items.Count >= MinToStagger && items.Any(i => Wave(i) == 0);', 'bool stagger = false;')
  'scanned-peer-not-first' = @('plan', '		if (it.HasPeer) return 0;', '')
  'strategy-search-not-last' = @('plan', '		if (it.Outline) return 2;', '		if (it.Outline) return 1;')
  'own-delay-lost' = @('plan', 'Math.Max(i.Delay, Wave(i) * WaveSec)', 'Wave(i) * WaveSec')
  'manual-modes-staggered' = @('plan', 'items.Count >= MinToStagger && items.Any', 'items.Any')
  'idle-wave-without-fast' = @('plan', ' && items.Any(i => Wave(i) == 0);', ';')
  'x25519-no-clamp' = @('wg', 'k[0] &= 248; k[31] &= 127; k[31] |= 64;', '')
  # 0.11.9 E301 route cut: the dead endpoint leaves scan-cache.txt for its key only
  'route-cut-endpoint-kept' = @('plan', '.Where(r => !(ep != null && r.Key == key && ep.Equals(r.Ep))).ToList();', '.ToList();')
  'route-cut-endpoint-dropped-everywhere' = @('plan', '.Where(r => !(ep != null && r.Key == key && ep.Equals(r.Ep))).ToList();', '.Where(r => !(ep != null && ep.Equals(r.Ep))).ToList();')
}
$bad = 0
foreach ($m in $mutants.GetEnumerator()) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  if (-not (Mut-Want $files[$m.Value[0]])) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw
  if (-not $src.Contains($m.Value[1])) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Scan-$($m.Key).cs"
  Set-Content -Path $f -Value $src.Replace($m.Value[1], $m.Value[2]) -NoNewline
  $out = dotnet run --project tools/scantest/scantest.csproj --configfile NuGet.Config -f net8.0 "-p:$($props[$kind])=$f" 2>&1
  if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String 'FAIL |error' | Select-Object -First 1))" }
}
Mut-Summary
if ($bad -gt 0) { exit 1 }
"ALL SCAN MUTANTS KILLED"
exit 0
