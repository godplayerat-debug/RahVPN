# Tests-plus REPROs for the real-app/real-engine tests: each mutant is a real build (app or rah-outline) with one part of the
# 0.11.6 exit-prefs behaviour removed; the matching real test must FAIL with it (and passes with the real source, as its own step).
#   app mutants  → mutated copy of src/app built to <tmp>\out (+ engines\ copied), test run with -Exe
#   engine mutant → mutated copy of src/outline built to <tmp>\rah-outline.exe, hybridtest.ps1 -OnlySanctioned -Engine
param([string[]]$Only)
$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'suite/mutsel.ps1'); Mut-Init 'app' @('tools/appmutants.ps1', 'tools/directexittest.ps1', 'tools/scankindtest.ps1', 'tools/hybridtest.ps1', 'tools/appdrive.ps1')   # CI: changed-files / shard selection (unset = all)
$log = 'app-mutants.log'
function Log($m) { "[{0:HH:mm:ss}] $m" -f (Get-Date) | Tee-Object -Append $log }
$mutants = @(
  @{ n = 'direct-option-races-all'; k = 'app'; f = 'Rah/RoutePlan.cs'; o = 'else if (sel != "direct" && sel != "psiphon" && sel != "nat64") sel = "race";'; r = 'else sel = "race";'
     t = { ./tools/directexittest.ps1 -Exe $exe -Branches direct -Tag '-mut' } }
  @{ n = 'psiphon-option-runs-direct'; k = 'app'; f = 'Rah/Engines.cs'; o = 'string sel = method == "outline" ? Methods.OutlineBranch : Methods.DirectBranch;'; r = 'string sel = method == "outline" ? Methods.OutlineBranch : (Methods.DirectBranch == "psiphon" ? "direct" : Methods.DirectBranch);'
     t = { ./tools/directexittest.ps1 -Exe $exe -Branches psiphon -Tag '-mut' } }
  # 0.12.0-conn-time (field log 2026-12-21: full + 10 s picked at 6.5 s): the full-scan pick floor dropped = the field bug (pick right after phase 1)
  @{ n = 'full-picks-before-scan-time'; k = 'app'; f = 'Rah/RaceJudge.cs'; o = '			if (Full && Total.HasValue) { var s = Total.Value - Reserve; if (s > t) t = s; }'; r = ''
     t = { ./tools/scankindtest.ps1 -Exe $exe -Kinds full -Tag '-mut' } }
  @{ n = 'scan-kind-not-applied'; k = 'app'; f = 'Rah/Engines.cs'; o = 'Methods.ConnectSeconds, Methods.FullScan);'; r = 'Methods.ConnectSeconds, false);'
     t = { ./tools/scankindtest.ps1 -Exe $exe -Kinds full -Tag '-mut' } }
  @{ n = 'quick-waits-like-full'; k = 'app'; f = 'Rah/RaceJudge.cs'; o = "		if (Full)`n		{`n			// "; r = "		if (true)`n		{`n			// "
     t = { ./tools/scankindtest.ps1 -Exe $exe -Kinds quick -Tag '-mut' } }
  @{ n = 'sanctioned-google-route-fallback'; k = 'engine'; f = 'hybrid.go'; o = '		h.foreignExitFail.Add(1)'; r = "		if g := h.only(ctx, routeGoogle, host, ip, port, first, send); g.err == nil {`n			return g, nil`n		}`n		h.foreignExitFail.Add(1)"
     t = { ./tools/hybridtest.ps1 -OnlySanctioned -Engine $eng } }
  @{ n = 'sanctioned-direct-fallback'; k = 'engine'; f = 'hybrid.go'; o = '		h.foreignExitFail.Add(1)'; r = "		if g := h.only(ctx, routeDirect, host, ip, port, first, send); g.err == nil {`n			return g, nil`n		}`n		h.foreignExitFail.Add(1)"
     t = { ./tools/hybridtest.ps1 -OnlySanctioned -Engine $eng } }
)
$bad = 0; $root = Join-Path ([IO.Path]::GetTempPath()) "appmut-$PID"
foreach ($m in $mutants) {
  if ($Only -and -not ($Only -contains $m.n)) { continue }
  if (-not (Mut-Want "$(if ($m.k -eq 'app') { 'src/app' } else { 'src/outline' })/$($m.f)")) { continue }
  $d = Join-Path $root $m.n; New-Item -ItemType Directory $d -Force | Out-Null
  $srcDir = if ($m.k -eq 'app') { 'src/app' } else { 'src/outline' }
  Copy-Item $srcDir (Join-Path $d 'src') -Recurse -Force
  Remove-Item (Join-Path $d 'src/bin'), (Join-Path $d 'src/obj') -Recurse -Force -ErrorAction SilentlyContinue
  $file = Join-Path (Join-Path $d 'src') $m.f; $orig = [IO.File]::ReadAllText($file)
  $bom = ((([IO.File]::ReadAllBytes($file) | Select-Object -First 3) -join ',') -eq '239,187,191')
  $nl = if ($orig.Contains("`r`n")) { "`r`n" } else { "`n" }
  $o = $m.o.Replace("`r", '').Replace("`n", $nl); $r = $m.r.Replace("`n", $nl)
  if (-not $orig.Contains($o)) { Log "BROKEN MUTANT (pattern not found): $($m.n)"; $bad++; continue }
  $i = $orig.IndexOf($o); [IO.File]::WriteAllText($file, $orig.Substring(0, $i) + $r + $orig.Substring($i + $o.Length), (New-Object Text.UTF8Encoding $bom))
  $t0 = Get-Date
  if ($m.k -eq 'app') {
    $out = Join-Path $d 'out'
    $b = dotnet build (Join-Path $d 'src/RahVPN.csproj') -c Release --configfile NuGet.Config -o $out -nologo -v q 2>&1
    $exe = Join-Path $out 'VPN-Engine-v8.exe'
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $exe)) { Log "BROKEN MUTANT (does not build): $($m.n) $(($b | Select-String 'error' | Select-Object -First 1))"; $bad++; continue }
    Copy-Item engines (Join-Path $out 'engines') -Recurse -Force
  } else {
    Push-Location (Join-Path $d 'src'); $env:CGO_ENABLED = '0'; $env:GOOS = 'windows'; $env:GOARCH = 'amd64'
    $eng = Join-Path $d 'rah-outline.exe'; $b = go build -trimpath -buildvcs=false -o $eng . 2>&1; $rc = $LASTEXITCODE
    Remove-Item env:GOOS, env:GOARCH, env:CGO_ENABLED -ErrorAction SilentlyContinue; Pop-Location
    if ($rc -ne 0) { Log "BROKEN MUTANT (does not build): $($m.n) $($b | Select-Object -First 2)"; $bad++; continue }
  }
  $res = & $m.t 2>&1; $rc = $LASTEXITCODE
  $why = $res | Select-String -CaseSensitive 'FAIL' | Select-Object -First 1   # case-sensitive: «fxfail=0» in hybrid stats lines is not a failure
  if ($rc -eq 0) { Log "SURVIVED: $($m.n) — the real test passes without this part ($([int]((Get-Date) - $t0).TotalSeconds) s)"; $bad++ }
  else { Log "mutant $($m.n) killed: $why ($([int]((Get-Date) - $t0).TotalSeconds) s)" }
}
Get-Process VPN-Engine-v8 -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$root\*" } | Stop-Process -Force -ErrorAction SilentlyContinue
Get-Process aether, sing-box, rah-outline, ciadpi, psiphon-tunnel-core -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep 2; Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
Mut-Summary
if ($bad) { Log "APP MUTANTS: $bad problem(s)"; exit 1 }
Log 'ALL APP MUTANTS KILLED'
# explicit: $LASTEXITCODE still holds the last (killed = failing) mutant test's exit code, and the CI pwsh wrapper exits with it
# (CI 50446407481: «ALL APP MUTANTS KILLED», step failed with exit code 1)
exit 0
