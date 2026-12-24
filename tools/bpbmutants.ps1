# 0.12.0-test: each BPB-Warp-Scanner port check must fail without the part it covers. Builds tools/bpbtest against mutated copies of
# BpbWarp.cs / BpbWarpScan.cs. Each mutant = one way the port could drift from BPB (or from its Iran settings).
# CI speed (0.12.2): -Shard k -Shards n runs every n-th mutant (round-robin over the full ordered list, deterministic); the ci-gate
# job checks that the shards together ran every mutant exactly once. Default = all mutants (unchanged).
param([string[]]$Only, [int]$Shard = 0, [int]$Shards = 1)
if ($Shards -lt 1 -or $Shard -lt 0 -or $Shard -ge $Shards) { "BAD SHARD $Shard/$Shards"; exit 1 }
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
  'run-ignores-network-tries' = @('run', 'var (fc, fr) = Fitted(count, net.Retries, win', 'var (fc, fr) = Fitted(count, BpbWarp.RetriesGood, win')
  # 0.12.0-test: WireGuard over NAT64 on BPB endpoints
  'n64-endpoint-not-embedded' = @('bpb', 'return "[" + ScanPlan.Embed(prefix, IPAddress.Parse(e.Substring(0, c))) + "]:" + e.Substring(c + 1);', 'return e;')
  'n64-plan-ignores-args' = @('bpb', 'return m.Success && a.StartsWith("--wg --peer [") && !a.Contains("--psiphon") && !a.Contains("--masque") ? m.Groups[1].Value : null;', 'return m.Success ? m.Groups[1].Value : null;')
  'n64-plan-no-hybrid' = @('bpb', 'new Regex(@"^(?:hybrid-)?wg-nat64-([a-z0-9]+)$")', 'new Regex(@"^wg-nat64-([a-z0-9]+)$")')
  'n64-count-not-shared' = @('bpb', 'internal static int Nat64Count(ScanLevel lv, int gateways) => Math.Max(5, BpbWarp.CountFor(lv) / Math.Max(1, gateways));', 'internal static int Nat64Count(ScanLevel lv, int gateways) => BpbWarp.CountFor(lv);')
  'n64-wait-too-short' = @('bpb', 'internal static int Nat64WaitMs(ScanLevel lv, int gateways) => Nat64Count(lv, gateways) * Math.Max(1, gateways) * BpbWarp.EndpointStaggerMs + 15000;', 'internal static int Nat64WaitMs(ScanLevel lv, int gateways) => 15000;')
  'n64-no-interleave' = @('run', 'var tagged = BpbPlan.Interleave(todo.Select(g => (g.Cc, BpbWarp.GenerateNat64(g.Prefix, per, rnd))).ToList());', 'var tagged = todo.SelectMany(g => BpbWarp.GenerateNat64(g.Prefix, per, rnd).Select(e => (Cc: g.Cc, Endpoint: e))).ToList();')
  'n64-shared-cache-key' = @('run', 'internal static string Nat64NetKey(string uplinkId, string cc) => NetKey(uplinkId) + "-nat64-" + new string((cc ?? "").Where(char.IsLetterOrDigit).ToArray());', 'internal static string Nat64NetKey(string uplinkId, string cc) => NetKey(uplinkId);')
  'n64-same-ports-as-plain' = @('run', 'internal static readonly int[] Nat64Bases = { 33080, 43080, 53080, 38080 };', 'internal static readonly int[] Nat64Bases = { 31080, 41080, 51080, 36080 };')
  'n64-ignores-cache' = @('run', 'if (!fresh && Cached(uplinkId, g.Cc) is Outcome c)', 'if (false && Cached(uplinkId, g.Cc) is Outcome c)')
  'n64-scans-without-ipv6' = @('run', 'if (!hasV6) { r.Lines.Add(', 'if (false) { r.Lines.Add(')
  'n64-forget-all' = @('run', 'internal static bool Forget(string uplinkId, string nat64Cc) => ForgetKey(Nat64NetKey(uplinkId, nat64Cc));', 'internal static bool Forget(string uplinkId, string nat64Cc) => ForgetKey(NetKey(uplinkId));')
  'n64-rank-merged' = @('run', 'var mine = Enumerable.Range(0, tagged.Count).Where(i => tagged[i].Cc == g.Cc).Select(i => res[i]);', 'var mine = res.AsEnumerable();')
  # 0.12.0-scan-window (field log 2026-12-21, scan time 10 s: BPB 11–14 s, pick at 9.5 s): fitted to the window, early hand-over
  'window-no-fit' = @('run', 'var (fc, fr) = Fitted(count, net.Retries, win, sw.ElapsedMilliseconds, o.Lines);', 'var (fc, fr) = (count, net.Retries);')
  'window-nat64-no-fit' = @('run', 'var (fc, fr) = Fitted(perGateway * todo.Count, net.Retries, win, sw.ElapsedMilliseconds, r.Lines);', 'var (fc, fr) = (perGateway * todo.Count, net.Retries);')
  'fit-ignores-window' = @('bpb', 'if (probeMs == null) return (count, retries);', 'return (count, retries);')
  'fit-no-tries-cut' = @('bpb', 'while (c < MinFitCount && rr > MinFitRetries) { rr--; c = Max(rr); }', '')
  'fit-more-than-asked' = @('bpb', '		c = Math.Min(count, c);', '')
  'net-cap-no-share' = @('bpb', 'internal static int NetCapFor(int? windowMs) => windowMs == null ?', 'internal static int NetCapFor(int? windowMs) => true ?')
  'reg-timeout-no-share' = @('bpb', 'internal static int RegTimeoutFor(int? windowMs) => windowMs == null ?', 'internal static int RegTimeoutFor(int? windowMs) => true ?')
  'early-ignores-deadline' = @('bpb', 'answered >= EarlyEndpoints || pastDeadline && answered > 0;', 'answered >= EarlyEndpoints;')
  'early-at-first-answer' = @('bpb', 'answered >= EarlyEndpoints || pastDeadline && answered > 0;', 'answered >= 1;')
  'partial-pending-as-failure' = @('bpb', 'Score(e, tries[i].Where(x => x != Pending).ToList())', 'Score(e, tries[i].ToList())')
  'no-early-handover' = @('run', '					if (v >= 0) Check();', '')
  'no-deadline-handover' = @('run', 'lock (gl) past = true; Check();', 'Check();')
  'early-without-window' = @('run', 'Action<List<BpbWarp.Result>, long> early = onEarly == null || win == null ? null', 'Action<List<BpbWarp.Result>, long> early = onEarly == null ? null')
  'nat64-early-mixes-gateways' = @('run', 'var groupOf = todo.Select(g => (Func<int, bool>)(k => tagged[k].Cc == g.Cc)).ToList();', 'var groupOf = todo.Select(g => (Func<int, bool>)(k => true)).ToList();')
}
$bad = 0; $idx = -1; $ran = 0
"SHARD $Shard/$Shards bpb: total $($mutants.Count)"
foreach ($m in $mutants.GetEnumerator()) {
  $idx++; if (($idx % $Shards) -ne $Shard) { continue }
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  $ran++
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw
  if (-not $src.Contains($m.Value[1])) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Bpb-$($m.Key).cs"
  Set-Content -Path $f -Value $src.Replace($m.Value[1], $m.Value[2]) -NoNewline
  $out = dotnet run --project tools/bpbtest/bpbtest.csproj --configfile NuGet.Config -f net8.0 "-p:$($props[$kind])=$f" 2>&1
  if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String 'FAIL |error' | Select-Object -First 1))" }
}
"SHARD $Shard/$Shards bpb: ran $ran of $($mutants.Count)"
if ($bad -gt 0) { exit 1 }
"ALL BPB MUTANTS KILLED"
exit 0
