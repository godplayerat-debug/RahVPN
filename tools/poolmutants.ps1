# 0.11.5-test: the E102 thread-pool test must fail without PoolTune.Ensure (each mutant must be killed).
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'suite/mutsel.ps1'); Mut-Init 'pool' @('tools/pooltest/*', 'tools/poolmutants.ps1')   # CI: changed-files / shard selection (unset = all)
$src = Get-Content 'src/app/Rah/PoolTune.cs' -Raw
$mutants = [ordered]@{
  'no-pool-tune' = @('if (nw != w || nio != io) ThreadPool.SetMinThreads(nw, nio);', '')
  'only-io-threads' = @('if (nw != w || nio != io) ThreadPool.SetMinThreads(nw, nio);', 'if (nio != io) ThreadPool.SetMinThreads(w, nio);')
}
$bad = 0
foreach ($m in $mutants.GetEnumerator()) {
  if (-not (Mut-Want 'src/app/Rah/PoolTune.cs')) { continue }
  if (-not $src.Contains($m.Value[0])) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "PoolTune-$($m.Key).cs"
  Set-Content -Path $f -Value $src.Replace($m.Value[0], $m.Value[1]) -NoNewline
  foreach ($fw in 'net48', 'net8.0') {
    $out = dotnet run --project tools/pooltest/pooltest.csproj --configfile NuGet.Config -f $fw "-p:PoolTuneSrc=$f" 2>&1
    if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN: $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
    if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) [$fw] SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) [$fw] killed: $(($out | Select-String 'FAIL ' | Select-Object -First 1))" }
  }
}
Mut-Summary
if ($bad -gt 0) { exit 1 }
"ALL POOL MUTANTS KILLED"
exit 0
