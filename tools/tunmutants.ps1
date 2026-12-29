# 0.13.0-test3: each E203 / TunCheck check in tools/tuntest (first the Tor rule) must fail without the part it covers. TunCheck.cs is compiled
# into tuntest from a mutated copy (-p:TunCheckSrc=copy); Engines.cs is read as text (RAH_TT_SRC=<rel>=<copy>, no rebuild).
# The mutant table is tools/tunmutants.json (exact find → replace). RAH_TT_STOPFIRST=1: tuntest stops at the first failing check.
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'suite/mutsel.ps1'); Mut-Init 'tun' @('tools/tuntest/*', 'tools/tunmutants.*')   # CI: changed-files / shard selection (unset = all)
$t = Get-Content tools/tunmutants.json -Raw -Encoding utf8 | ConvertFrom-Json
$proj = 'tools/tuntest/tuntest.csproj'; $cfg = 'NuGet.Config'
dotnet build $proj --configfile $cfg -nologo -v q 2>&1 | Out-Null
$base = dotnet run --no-build --project $proj 2>&1
if ($LASTEXITCODE -ne 0) { "REAL SOURCE FAILS tuntest:"; $base | Select-String 'FAIL'; exit 1 }
$bad = 0; $done = 0
$env:RAH_TT_STOPFIRST = '1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) 'rah-ttmut'; New-Item -ItemType Directory $tmp -Force | Out-Null
$order = @($t.mutants | Where-Object { -not $t.props.($_.file) }) + @($t.mutants | Where-Object { $t.props.($_.file) })
foreach ($m in $order) {
  if ($Only -and -not ($Only -contains $m.name)) { continue }
  if (-not (Mut-Want $t.files.($m.file))) { continue }
  $rel = $t.files.($m.file); $src = (Get-Content $rel -Raw -Encoding utf8) -replace "`r", ''
  $pat = $m.find -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.name): pattern not found"; $bad++; continue }
  $f = Join-Path $tmp "TT-$($m.name)$([IO.Path]::GetExtension($rel))"
  Set-Content -Path $f -Value $src.Replace($pat, $m.replace) -NoNewline -Encoding utf8
  $done++
  $prop = $t.props.($m.file)
  if ($prop) {
    $env:RAH_TT_SRC = ''
    $out = dotnet run --project $proj --configfile $cfg "-p:$prop=$f" 2>&1
    if ($out | Select-String 'error CS') { "MUTANT $($m.name) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  } else {
    $env:RAH_TT_SRC = "$rel=$f"
    $out = dotnet run --no-build --project $proj 2>&1
    $env:RAH_TT_SRC = ''
  }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.name) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.name) killed: $(($out | Select-String '^FAIL ' | Select-Object -First 1))" }
}
dotnet build $proj --configfile $cfg -nologo -v q 2>&1 | Out-Null
$env:RAH_TT_STOPFIRST = ''
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
Mut-Summary
if ($bad -gt 0) { "$bad TUNCHECK MUTANT(S) NOT KILLED"; exit 1 }
"ALL $done TUNCHECK MUTANTS KILLED"
exit 0
