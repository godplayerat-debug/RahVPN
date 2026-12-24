# 0.11.7: every telemetry/update test must fail without the part it covers. Mutants are in tools/teltest/mutants.txt
# (name ||| tel|upd ||| pattern ||| replacement; {NL} and {TAB} escapes). Builds tools/teltest against a mutated copy.
# CI speed (0.12.2): -Shard k -Shards n runs every n-th mutant of mutants.txt (round-robin, deterministic); the ci-gate job checks
# that the shards together ran every mutant exactly once. Default = all mutants (unchanged).
param([string[]]$Only, [int]$Shard = 0, [int]$Shards = 1)
if ($Shards -lt 1 -or $Shard -lt 0 -or $Shard -ge $Shards) { "BAD SHARD $Shard/$Shards"; exit 1 }
$ErrorActionPreference = 'Stop'
$files = @{ tel = 'src/app/Rah/Telemetry.cs'; upd = 'src/app/Rah/UpdatePlan.cs' }
$props = @{ tel = 'TelemetrySrc'; upd = 'UpdateSrc' }
$bad = 0; $n = 0; $idx = -1; $ran = 0
$all = @(Get-Content tools/teltest/mutants.txt -Encoding utf8 | Where-Object { $_ -notmatch '^\s*(#|$)' })
"SHARD $Shard/$Shards tel: total $($all.Count)"
foreach ($line in $all) {
  $idx++; if (($idx % $Shards) -ne $Shard) { continue }
  $ran++
  $p = $line -split ' \|\|\| ', 4
  if ($p.Count -lt 4) { $p = $line -split '\|\|\|', 4 }
  $name = $p[0].Trim(); $kind = $p[1].Trim()
  if ($Only -and -not ($Only -contains $name)) { continue }
  $pat = $p[2].Replace('{NL}', "`n").Replace('{TAB}', "`t"); $rep = $p[3].Replace('{NL}', "`n").Replace('{TAB}', "`t")
  $src = (Get-Content $files[$kind] -Raw -Encoding utf8) -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT ${name}: pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Tel-$name.cs"
  Set-Content -Path $f -Value $src.Replace($pat, $rep) -NoNewline -Encoding utf8
  # fresh full build into its own folder (incremental builds of back-to-back mutants can reuse a stale dll)
  $o = Join-Path ([IO.Path]::GetTempPath()) "telmut-$name"
  $out = dotnet build tools/teltest/teltest.csproj --configfile NuGet.Config -f net8.0 --no-incremental "-p:$($props[$kind])=$f" -o $o 2>&1
  $env:RAH_TELMUT_KIND = $kind  # teltest skips the slow real helper runs it does not need for this kind (see U.cs)
  if (-not ($out | Select-String 'error CS')) { $out = dotnet "$o/teltest.dll" 2>&1 }
  $env:RAH_TELMUT_KIND = $null
  $n++
  if ($out | Select-String 'error CS') { "MUTANT $name BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  if ($LASTEXITCODE -eq 0) { "MUTANT $name SURVIVED (tests passed without the feature)"; $bad++ } else { "mutant $name killed: $(($out | Select-String 'FAIL ' | Select-Object -First 1))" }
}
"SHARD $Shard/$Shards tel: ran $ran of $($all.Count)"
"$n mutants, $bad problems"
exit $(if ($bad -eq 0) { 0 } else { 1 })
