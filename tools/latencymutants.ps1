# 0.11.6: each latency test must fail without the part it covers. Builds tools/latencytest against mutated copies of Latency.cs.
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'suite/mutsel.ps1'); Mut-Init 'latency' @('tools/latencytest/*', 'tools/latencymutants.ps1')   # CI: changed-files / shard selection (unset = all)
$files = @{ lat = 'src/app/Rah/Latency.cs'; probe = 'src/app/Rah/ProbeHttp.cs' }
$props = @{ lat = 'LatencySrc'; probe = 'ProbeHttpSrc' }
$mutants = [ordered]@{
  'hybrid-plain-http' = @('lat', 'internal static string UrlFor(bool outline, bool hybrid) => outline || hybrid ? HttpsUrl : DefaultUrl;', 'internal static string UrlFor(bool outline, bool hybrid) => outline && !hybrid ? HttpsUrl : DefaultUrl;')
  'engine-plain-http' = @('lat', 'internal static string UrlFor(bool engineMethod) => engineMethod ? HttpsUrl : DefaultUrl;', 'internal static string UrlFor(bool engineMethod) => DefaultUrl;')
  'first-sample-no-grace' = @('lat', 'i == 0 ? Math.Max(timeoutMs, FirstSampleTimeoutMs) : timeoutMs', 'timeoutMs')
  'probe-bytes-not-subtracted' = @('probe', 'return (Math.Max(0, dTunRx - probe), Math.Max(0, dTunTx - probe));', 'return (Math.Max(0, dTunRx), Math.Max(0, dTunTx));')
  'probe-payload-not-counted' = @('probe', 'if (ledger) ProbeLedger.Add(n); }', '}')
  'probe-headers-not-settled' = @('probe', '			Counter.Settle();' + "`n" + '			if (close) Dispose();', '			if (close) Dispose();')
  'no-answer-dash' = @('lat', 'ms < 0 ? NoAnswer :', 'ms < 0 ? NotMeasured :')
}
$bad = 0
foreach ($m in $mutants.GetEnumerator()) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  if (-not (Mut-Want $files[$m.Value[0]])) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8  # UTF-8 also on Windows PowerShell 5.1 (Persian patterns)
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Lat-$($m.Key).cs"
  Set-Content -Path $f -Value $src.Replace($pat, $m.Value[2]) -NoNewline -Encoding utf8
  $out = dotnet run --project tools/latencytest/latencytest.csproj --configfile NuGet.Config -f net8.0 "-p:$($props[$kind])=$f" 2>&1
  if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String 'FAIL ' | Select-Object -First 1))" }
}
Mut-Summary
if ($bad -gt 0) { exit 1 }
"ALL LATENCY MUTANTS KILLED"
exit 0
