# 0.12.0-test: each BPB-Warp-Scanner port check must fail without the part it covers. Builds tools/bpbtest against mutated copies of
# BpbWarp.cs / BpbWarpScan.cs. Each mutant = one way the port could drift from BPB (or from its Iran settings).
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
$files = @{ bpb = 'src/app/Rah/BpbWarp.cs'; run = 'src/app/Rah/BpbWarpScan.cs' }
$props = @{ bpb = 'BpbSrc'; run = 'BpbScanSrc' }
$mutants = [ordered]@{
  'no-noise' = @('bpb', '+ (noise ? ",\"streamSettings\":{\"sockopt\":{\"dialerProxy\":\"" + NoiseTag + "\"}}" : "") + "}";', '+ "}";')
  'noise-default-xray-not-iran' = @('bpb', 'NoisePacket = "50-100", NoiseDelay = "1-5";', 'NoisePacket = "10-20", NoiseDelay = "10-16";')
  'noise-once' = @('bpb', 'internal const int NoiseCount = 5;', 'internal const int NoiseCount = 1;')
  'engine-without-noise' = @('bpb', 'internal static string EngineConfig(IList<string> endpoints, Account a, int socksPort, bool noise = true)', 'internal static string EngineConfig(IList<string> endpoints, Account a, int socksPort, bool noise = false)')
  'ping-not-real-delay' = @('bpb', 'internal const string ProbeHost = "www.gstatic.com", ProbePath = "/generate_204";', 'internal const string ProbeHost = "www.gstatic.com", ProbePath = "/";')
  'no-endpoint-stagger' = @('bpb', 'internal const int RetryStaggerMs = 200, EndpointStaggerMs = 100;', 'internal const int RetryStaggerMs = 200, EndpointStaggerMs = 0;')
  'fixed-3-tries' = @('bpb', '{ s.Retries = RetriesPoor; s.Verdict = "slow/unstable"; }', '{ s.Retries = RetriesGood; s.Verdict = "slow/unstable"; }')
  'moderate-not-5' = @('bpb', '{ s.Retries = RetriesModerate; s.Verdict = "moderate"; }', '{ s.Verdict = "moderate"; }')
  'jitter-unsorted' = @('bpb', 'var ok = latencies.Where(x => x >= 0).OrderBy(x => x).ToList();', 'var ok = latencies.Where(x => x >= 0).ToList();')
  'v6-from-peer-endpoint' = @('bpb', '"\"interface\"\\s*:\\s*\\{\\s*\"addresses\"\\s*:\\s*\\{[^}]*?\"v6\"\\s*:\\s*\"([^\"]+)\""', '"\"v6\"\\s*:\\s*\"([^\"]+)\""')
  'no-reserved' = @('bpb', '",\"reserved\":[" + string.Join(",", a.Reserved) + "]', '",\"reserved\":[0,0,0]')
  'mtu-default' = @('bpb', 'internal const int Mtu = 1280, KeepAlive = 5;', 'internal const int Mtu = 1420, KeepAlive = 5;')
  'rank-by-loss-first' = @('bpb', 'rs.Where(r => r != null).OrderBy(r => r.Latency).ToList();', 'rs.Where(r => r != null).OrderBy(r => r.Loss).ToList();')
  'prefixes-old-aether-7' = @('bpb', '"162.159.192.", "162.159.193.", "162.159.195.", "8.34.146.",', '"162.159.192.", "162.159.193.", "162.159.195.", "188.114.96.",')
  'plan-nat64-on-bpb' = @('bpb', 'internal static bool Eligible(string name, string args) => (name == "wg" || name == "hybrid-wg") && (args ?? "").Trim() == "--wg";', 'internal static bool Eligible(string name, string args) => (args ?? "").StartsWith("--wg");')
  'run-ignores-cache' = @('run', 'if (!fresh && Cached(uplinkId) is Outcome cached)', 'if (false && Cached(uplinkId) is Outcome cached)')
  'run-cache-not-saved' = @('run', 'if (o.Ranked.Count > 0) { try { File.WriteAllText(CacheFile(key)', 'if (false) { try { File.WriteAllText(CacheFile(key)')
  'run-no-reg-fallback' = @('run', 'else { try { acc = File.Exists(AccountFile) ? BpbWarp.Account.Load(File.ReadAllText(AccountFile)) : null; } catch { } }', '')
  'run-accepts-any-status' = @('run', 'return BpbWarp.Is204(line) && !cts.IsCancellationRequested ? sw.ElapsedMilliseconds : -1;', 'return n > 0 ? sw.ElapsedMilliseconds : -1;')
  'cache-never-expires' = @('run', '|| now - at > (long)CacheMaxAge.TotalSeconds) return null;', ') return null;')
}
$bad = 0
foreach ($m in $mutants.GetEnumerator()) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw
  if (-not $src.Contains($m.Value[1])) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Bpb-$($m.Key).cs"
  Set-Content -Path $f -Value $src.Replace($m.Value[1], $m.Value[2]) -NoNewline
  $out = dotnet run --project tools/bpbtest/bpbtest.csproj --configfile NuGet.Config -f net8.0 "-p:$($props[$kind])=$f" 2>&1
  if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String 'FAIL |error' | Select-Object -First 1))" }
}
if ($bad -gt 0) { exit 1 }
"ALL BPB MUTANTS KILLED"
exit 0
