# 0.12.0-test: each warpscout MASQUE-scan check must fail without the part it covers. Builds tools/wstest against mutated copies of
# Warpscout.cs / WarpscoutScan.cs / SingBoxConfig.cs. Each mutant = one way the integration could drift from warpscout's documented
# settings, lose its Iran tuning, or hand the engine something the scan did not prove.
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
$files = @{ plan = 'src/app/Rah/Warpscout.cs'; run = 'src/app/Rah/WarpscoutScan.cs'; sb = 'src/app/Rah/SingBoxConfig.cs' }
$props = @{ plan = 'WsSrc'; run = 'WsScanSrc'; sb = 'SingBoxSrc' }
$mutants = [ordered]@{
  'quic-not-h2' = @('plan', 'internal const string Proto = "masque-h2";', 'internal const string Proto = "masque";')
  'no-in-tunnel-check' = @('plan', 'new StringBuilder("scan -p " + Proto + " -P -stream-json -no-report -a "', 'new StringBuilder("scan -p " + Proto + " -stream-json -no-report -a "')
  'warpscout-sni-iran-resets' = @('plan', 'internal const string DefaultSni = "www.cloudflare.com";', 'internal const string DefaultSni = "consumer-masque.cloudflareclient.com";')
  'one-attempt-flapping' = @('plan', 'internal const int TimeoutSec = 2, Attempts = 3, Jobs = 14;', 'internal const int TimeoutSec = 2, Attempts = 1, Jobs = 14;')
  'engine-without-scan-sni' = @('plan', 'return inj == null ? null : inj + " --masque-sni " + sni;', 'return inj;')
  'torn-to-engine' = @('plan', 'foreach (var w in Working) if (!w.Torn && !l.Contains(w.Endpoint)) l.Add(w.Endpoint);', 'foreach (var w in Working) if (!l.Contains(w.Endpoint)) l.Add(w.Endpoint);')
  'best-ignored' = @('plan', 'if (Best != null && Working.Any(w => w.Endpoint == Best)) l.Add(Best);', '')
  'nat64-wrong-embed' = @('plan', 'internal static readonly string[] Nat64Embedded = { "a29f:c600/120", "a29f:c700/120" };', 'internal static readonly string[] Nat64Embedded = { "a29f:c601/128", "a29f:c602/128" };')
  'find-sni-unchecked' = @('plan', 'return ValidSni(sni) ? sni : null;', 'return sni;')
  'engine-sni-unchecked' = @('plan', 'if (ep == null || !IsKey(key) || !ValidSni(sni) ||', 'if (ep == null || !IsKey(key) ||')
  'unlimited-not-default-5' = @('plan', 'lv.TotalSec == 0 ? 5 :', 'lv.TotalSec == 0 ? 2 :')
  'wait-ignores-batches' = @('plan', 'internal static int WaitMs(ScanLevel lv) => 5000 + (Targets(SampleFor(lv)) + Jobs - 1) / Jobs * BatchMs + 2000;', 'internal static int WaitMs(ScanLevel lv) => 5000 + 2000;')
  'key-any-scan' = @('plan', 'internal static string Key(string name, string args) { var k = ScanPlan.KeyOf(name, args); return IsKey(k) ? k : null; }', 'internal static string Key(string name, string args) => ScanPlan.KeyOf(name, args);')
  'run-ignores-cache' = @('run', 'var hit = fresh ? new List<string>() : Fresh(cache, j.Key, now);', 'var hit = new List<string>();')
  'run-ignores-fresh' = @('run', 'var hit = fresh ? new List<string>() : Fresh(cache, j.Key, now);', 'var hit = Fresh(cache, j.Key, now);')
  'run-cache-not-saved' = @('run', 'Update(o.NetKey, c => { Put(c, j.Key, kr.Ranked, DateTimeOffset.UtcNow.ToUnixTimeSeconds()); MarkPassed(c, j.Key); });', 'Update(o.NetKey, c => { MarkPassed(c, j.Key); });')
  'run-register-every-time' = @('run', 'if (File.Exists(AccountFile)) return true;', '')
  'run-no-find-sni' = @('run', 'if (noneAnywhere && Interlocked.CompareExchange(ref sniSearching, 1, 0) == 0)', 'if (false && Interlocked.CompareExchange(ref sniSearching, 1, 0) == 0)')
  'run-found-sni-not-kept' = @('run', 'if (sni != null) Update(o.NetKey, c => { c.Sni = sni; c.Rows.RemoveAll(x => true); c.Dead.Clear(); c.NoSniAt = 0; });', 'if (false) { }')
  'run-old-sni-endpoints-kept' = @('run', 'c.Sni = sni; c.Rows.RemoveAll(x => true); c.Dead.Clear(); c.NoSniAt = 0;', 'c.Sni = sni; c.Dead.Clear(); c.NoSniAt = 0;')
  'run-nat64-without-ipv6' = @('run', 'var run = toScan.Where(j => j.Targets == null || hasV6).ToList();', 'var run = toScan.ToList();')
  'run-nat64-full-sample' = @('run', 'j.Targets == null ? sample : WarpscoutPlan.Nat64Sample', 'sample')
  'run-forget-noop' = @('run', 'c.Rows.RemoveAll(r => r.Key == key); });', '});')
  'run-cache-never-expires' = @('run', 'c.Rows.Where(r => r.Key == key && now - r.At <= (long)CacheMaxAge.TotalSeconds)', 'c.Rows.Where(r => r.Key == key)')
  'run-no-cap' = @('run', 'WarpscoutPlan.ScanArgs(AccountFile, o.Sni, j.Targets == null ? sample : WarpscoutPlan.Nat64Sample, j.Targets), capMs, ct, line =>', 'WarpscoutPlan.ScanArgs(AccountFile, o.Sni, j.Targets == null ? sample : WarpscoutPlan.Nat64Sample, j.Targets), int.MaxValue, ct, line =>')
  'xray-loops-into-tun' = @('sb', '"ciadpi.exe", "xray.exe", "warpscout.exe" };', '"ciadpi.exe", "warpscout.exe" };')
  'warpscout-loops-into-tun' = @('sb', '"ciadpi.exe", "xray.exe", "warpscout.exe" };', '"ciadpi.exe", "xray.exe" };')
  # 0.12.0-e203b: our engines go around the TUN by full path of our engines folder; another app's xray.exe / sing-box.exe … must not
  'engine-by-bare-name' = @('sb', 'string procs = "\"process_path_regex\": [" + string.Join(", ", OwnEngines.Select(e => JStr(EnginePathRegex(e)))) + "]";', 'string procs = "\"process_name\": [" + string.Join(", ", OwnEngines.Select(e => JStr(e))) + "]";')
  'route-rule-by-name' = @('sb', '      { {{procs}}, "outbound": "direct" },', '      { "process_name": ["aether.exe", "sing-box.exe", "psiphon-tunnel-core.exe", "rah-outline.exe", "ciadpi.exe", "xray.exe", "warpscout.exe"], "outbound": "direct" },')
  'dns-rule-by-name' = @('sb', '"rules": [{ {{procs}}, "server": "dns-engine" }', '"rules": [{ "process_name": ["aether.exe", "sing-box.exe", "psiphon-tunnel-core.exe", "rah-outline.exe", "ciadpi.exe", "xray.exe", "warpscout.exe"], "server": "dns-engine" }')
  'tcp53-rule-by-name' = @('sb', '"rules": [{ {{procs}}, "network": "tcp", "port": 53 }', '"rules": [{ "process_name": ["aether.exe", "sing-box.exe", "psiphon-tunnel-core.exe", "rah-outline.exe", "ciadpi.exe", "xray.exe", "warpscout.exe"], "network": "tcp", "port": 53 }')
  'engine-path-case-sensitive' = @('sb', 'return "(?i)^" + QuoteMeta(', 'return "^" + QuoteMeta(')
  'engine-path-not-anchored' = @('sb', 'exe))) + "$";', 'exe)));')
  'engine-path-meta-unquoted' = @('sb', 'if ("\\.+*?()|[]{}^$".IndexOf(c) >= 0)', 'if ("\\".IndexOf(c) >= 0)')
  'engine-path-backslash-unquoted' = @('sb', 'if ("\\.+*?()|[]{}^$".IndexOf(c) >= 0)', 'if (".+*?()|[]{}^$".IndexOf(c) >= 0)')
  'engine-path-json-unescaped' = @('sb', 'OwnEngines.Select(e => JStr(EnginePathRegex(e)))', 'OwnEngines.Select(e => "\"" + EnginePathRegex(e) + "\"")')
  'engine-dir-not-engines-folder' = @('sb', 'EngineDir ?? System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "engines");', 'EngineDir ?? System.AppDomain.CurrentDomain.BaseDirectory;')
  # 0.12.0-scan-window A (field log 2026-12-21, scan time 10 s: warpscout 11–14 s, masque4 117 ms after the pick): streamed endpoints, early hand-over
  'stream-json-off' = @('plan', '" -P -stream-json -no-report -a "', '" -P -json -no-report -a "')
  'stream-done-ignored' = @('plan', 'if (!line.Contains("\"done\"")) continue;', 'continue;')
  'stream-torn-early' = @('plan', 'passed.Where(e => e != null && !e.Torn)', 'passed.Where(e => e != null)')
  'stream-early-unordered' = @('plan', '.OrderBy(x => x.e.TunPingMs < 0 ? double.MaxValue : x.e.TunPingMs).ThenBy(x => x.i)', '.OrderBy(x => x.i)')
  'stream-early-ignores-deadline' = @('plan', 'passed >= EarlyEndpoints || pastDeadline && passed > 0;', 'passed >= EarlyEndpoints;')
  'stream-early-at-first' = @('plan', 'passed >= EarlyEndpoints || pastDeadline && passed > 0;', 'passed > 0;')
  'stream-event-not-endpoint' = @('plan', '&& ev as string == "endpoint")', '&& ev != null)')
  'run-no-line-callback' = @('run', 'lock (gl) passed.Add(ep);', '')
  'run-no-deadline-timer' = @('run', 'lock (gl) past = true; Check();', 'Check();')
  'run-early-without-window' = @('run', 'if (onKey == null || win == null || sent', 'if (onKey == null || sent')
  'run-early-twice' = @('run', 'if (!early) onKey?.Invoke(kr);', 'onKey?.Invoke(kr);')
  # 0.12.0-scan-window B (field log 2026-12-21: wg-nat64-fi in-method OK, TUN 0/3 + no DNS): our engines' IPv6 endpoints stay outside the TUN as /128
  'v6-bypass-args-ignored' = @('sb', 'Add(m.Groups[1].Value);', '{ }')
  'v6-bypass-bpb-endpoints-ignored' = @('sb', 'if (s.StartsWith("[") && c > 0) Add(s.Substring(0, c));', '')
  'v6-bypass-v4-too' = @('sb', 'ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6) return;', 'false) return;')
  'v6-bypass-no-gateway-fallback' = @('sb', 'if (l.Count == 0 && !string.IsNullOrEmpty(nat64Prefix)', 'if (false && !string.IsNullOrEmpty(nat64Prefix)')
  'v6-bypass-gateway-always' = @('sb', 'if (l.Count == 0 && !string.IsNullOrEmpty(nat64Prefix)', 'if (!string.IsNullOrEmpty(nat64Prefix)')
  'v6-bypass-merge-drops-outline' = @('sb', 'foreach (var x in lists ?? new string[0][]) foreach', 'foreach (var x in (lists ?? new string[0][]).Skip(1)) foreach')
  'v6-bypass-merge-empty-key' = @('sb', 'return l.Count > 0 ? l.ToArray() : null;', 'return l.ToArray();')
  # 0.12.1: per-network memory of dead keys (repeated 0 passed) and of a find-sni that found nothing
  'dead-never-skipped' = @('run', '			else if (IsDead(cache, j.Key, now))', '			else if (false)')
  'dead-after-one' = @('run', 'internal const int DeadAfter = 2;', 'internal const int DeadAfter = 1;')
  'dead-forever' = @('run', 'd.Zeros >= DeadAfter && now - d.At < (long)DeadMaxAge.TotalSeconds;', 'd.Zeros >= DeadAfter;')
  'dead-short-memory' = @('run', 'internal static readonly TimeSpan DeadMaxAge = TimeSpan.FromDays(3);', 'internal static readonly TimeSpan DeadMaxAge = TimeSpan.FromDays(1);')
  'dead-expiry-inclusive' = @('run', 'd.Zeros >= DeadAfter && now - d.At < (long)DeadMaxAge.TotalSeconds;', 'd.Zeros >= DeadAfter && now - d.At <= (long)DeadMaxAge.TotalSeconds;')
  'dead-zero-not-counted' = @('run', '			else if (res != null) Update(o.NetKey, c => MarkZero(c, j.Key, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));', '')
  'dead-no-result-counted' = @('run', '			else if (res != null) Update(o.NetKey, c => MarkZero(', '			else Update(o.NetKey, c => MarkZero(')
  'dead-not-cleared-on-pass' = @('run', 'internal static void MarkPassed(Cache c, string key) => c.Dead.Remove(key);', 'internal static void MarkPassed(Cache c, string key) { }')
  'dead-zeros-never-reset' = @('run', 'int z = c.Dead.TryGetValue(key, out var d) && now - d.At < (long)DeadMaxAge.TotalSeconds ? d.Zeros : 0;', 'int z = c.Dead.TryGetValue(key, out var d) ? d.Zeros : 0;')
  'dead-engine-waits' = @('run', 'var kd = o.Keys[j.Key] = new KeyResult { Key = j.Key, Sni = o.Sni }; onKey?.Invoke(kd);', 'var kd = o.Keys[j.Key] = new KeyResult { Key = j.Key, Sni = o.Sni };')
  'dead-fresh-scans-again' = @('run', '			else if (IsDead(cache, j.Key, now))', '			else if (!fresh && IsDead(cache, j.Key, now))')
  'dead-not-saved' = @('run', '.Concat(c.Dead.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => "dead=" + d.Key + "|" + d.Value.Zeros + "|" + d.Value.At))', '')
  'dead-not-read' = @('run', 'if (dp.Length == 3 && WarpscoutPlan.IsKey(dp[0]) && int.TryParse(dp[1], out int z) && z > 0 && long.TryParse(dp[2], out long da)) c.Dead[dp[0]] = (z, da);', '')
  'dead-bad-lines-read' = @('run', 'if (dp.Length == 3 && WarpscoutPlan.IsKey(dp[0]) && int.TryParse(dp[1], out int z) && z > 0 &&', 'if (dp.Length == 3 && int.TryParse(dp[1], out int z) &&')
  'nosni-not-remembered' = @('run', '					else Update(o.NetKey, c => c.NoSniAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()); // 0.12.1: found nothing on this network', '')
  'nosni-ignored' = @('run', 'if (noneAnywhere && !SniSearchAllowed(Load(o.NetKey), DateTimeOffset.UtcNow.ToUnixTimeSeconds()))', 'if (false)')
  'nosni-forever' = @('run', 'internal static bool SniSearchAllowed(Cache c, long now) => c == null || c.NoSniAt <= 0 || now - c.NoSniAt >= (long)DeadMaxAge.TotalSeconds;', 'internal static bool SniSearchAllowed(Cache c, long now) => c == null || c.NoSniAt <= 0;')
  'nosni-not-saved' = @('run', '.Concat(c.NoSniAt > 0 ? new[] { "nosni=" + c.NoSniAt } : new string[0])', '')
  'new-sni-keeps-dead' = @('run', 'c.Rows.RemoveAll(x => true); c.Dead.Clear(); c.NoSniAt = 0;', 'c.Rows.RemoveAll(x => true); c.NoSniAt = 0;')
}
$bad = 0
foreach ($m in $mutants.GetEnumerator()) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw
  if (-not $src.Contains($m.Value[1])) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Ws-$($m.Key).cs"
  Set-Content -Path $f -Value $src.Replace($m.Value[1], $m.Value[2]) -NoNewline
  $out = dotnet run --project tools/wstest/wstest.csproj --configfile NuGet.Config -f net8.0 "-p:$($props[$kind])=$f" 2>&1
  if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String 'FAIL ' | Select-Object -First 1))" }
}
if ($bad -gt 0) { exit 1 }
"ALL WARPSCOUT MUTANTS KILLED"
exit 0
