# Owner item 3 «مرورگرها»: every browser-plan test must fail without the guarantee it covers.
# Mutants are in tools/browsertest/mutants.txt (name ||| pattern ||| replacement; {NL} and {TAB} escapes).
# Builds tools/browsertest against a mutated copy of BrowserPlan.cs.
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'suite/mutsel.ps1'); Mut-Init 'browser' @('tools/browsertest/*', 'tools/browsermutants.ps1')   # CI: changed-files / shard selection (unset = all)
$bad = 0; $n = 0
foreach ($line in Get-Content tools/browsertest/mutants.txt -Encoding utf8) {
  if ($line -match '^\s*(#|$)') { continue }
  $p = $line -split ' \|\|\| ', 3
  if ($p.Count -lt 3) { $p = $line -split '\|\|\|', 3 }
  $name = $p[0].Trim()
  if ($Only -and -not ($Only -contains $name)) { continue }
  if (-not (Mut-Want 'src/app/Rah/BrowserPlan.cs')) { continue }
  $pat = $p[1].Replace('{NL}', "`n").Replace('{TAB}', "`t"); $rep = $p[2].Replace('{NL}', "`n").Replace('{TAB}', "`t")
  $src = (Get-Content 'src/app/Rah/BrowserPlan.cs' -Raw -Encoding utf8) -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT ${name}: pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Browser-$name.cs"
  Set-Content -Path $f -Value $src.Replace($pat, $rep) -NoNewline -Encoding utf8
  # fresh full build into its own folder (incremental builds of back-to-back mutants can reuse a stale dll)
  $o = Join-Path ([IO.Path]::GetTempPath()) "browsermut-$name"
  $out = dotnet build tools/browsertest/browsertest.csproj --configfile NuGet.Config -f net8.0 --no-incremental "-p:BrowserSrc=$f" -o $o 2>&1
  if (-not ($out | Select-String 'error CS')) { $out = dotnet "$o/browsertest.dll" 2>&1 }
  $n++
  if ($out | Select-String 'error CS') { "MUTANT $name BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  if ($LASTEXITCODE -eq 0) { "MUTANT $name SURVIVED (tests passed without the guarantee)"; $bad++ } else { "mutant $name killed: $(($out | Select-String 'FAIL ' | Select-Object -First 1))" }
}
Mut-Summary
"$n mutants, $bad problems"
exit $(if ($bad -eq 0) { 0 } else { 1 })
