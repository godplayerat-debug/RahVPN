# CI speed 0.12.2: the gate behind the sharded jobs of .github/workflows/rahvpn.yml (job «ci-gate»). A shard that did not run, a step
# that was skipped in every leg, or a mutant that no shard ran must fail the run — sharding may only make CI faster, never weaker.
#   1. every job in NEEDS_JSON (all matrix legs of it) = success
#   2. every run step of those jobs ran in at least one leg (none skipped everywhere) and passed (continue-on-error ones are reported)
#   3. each sharded mutant suite (pro / tel; 0.12.3: bpb removed): every shard 0..n-1 reported, same full-list total, the shards' «ran» add up to
#      the total, and the killed mutant names are that many distinct names (every mutant killed exactly once)
#   4. no SURVIVED / BROKEN / WEAK: / «pattern not found» in any log; mutant lines killed (same count as the suite report) =
#      EXPECTED_MUTANTS_TOTAL, the unsharded total
param([string]$Logs = 'logs', [string]$Workflow = '.github/workflows/rahvpn.yml', [int]$Expected = [int]$env:EXPECTED_MUTANTS_TOTAL)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'workflow.ps1')   # Read-Workflow, Count-Mutants
$script:fail = 0
function Ok($n, $c, $d = '') { "$(if ($c) { 'OK  ' } else { 'FAIL' }) $n$(if ($d) { ": $d" })"; if (-not $c) { $script:fail++ } }
$sum = New-Object Collections.ArrayList

# 1. jobs
$needs = $env:NEEDS_JSON | ConvertFrom-Json
$jobNames = @($needs.PSObject.Properties.Name)
Ok "test jobs listed" ($jobNames.Count -ge 1) ($jobNames -join ', ')
foreach ($p in $needs.PSObject.Properties) { Ok "job $($p.Name) (all legs) succeeded" ($p.Value.result -eq 'success') $p.Value.result }

# 2. steps
$repo = $env:GITHUB_REPOSITORY; $run = $env:GITHUB_RUN_ID; $att = if ($env:GITHUB_RUN_ATTEMPT) { $env:GITHUB_RUN_ATTEMPT } else { 1 }
$hdr = @{ Authorization = "Bearer $env:GH_TOKEN"; Accept = 'application/vnd.github+json' }
$api = @(); $page = 1
do { $r = Invoke-RestMethod -Headers $hdr "https://api.github.com/repos/$repo/actions/runs/$run/attempts/$att/jobs?per_page=100&page=$page"; $api += @($r.jobs); $page++ } while (@($r.jobs).Count -eq 100)
$wf = Read-Workflow $Workflow
foreach ($jn in $jobNames) {
  $j = $wf[$jn]; if (-not $j) { Ok "job $jn in the workflow" $false; continue }
  $legs = @($api | Where-Object { $_.name -eq $jn -or $_.name -like "$jn (*" })
  Ok "job $jn ran" ($legs.Count -ge 1) "$($legs.Count) leg(s): $(($legs | ForEach-Object { "$($_.name)=$($_.conclusion)" }) -join ', ')"
  foreach ($l in $legs) { if ($l.conclusion -ne 'success') { Ok "leg $($l.name)" $false $l.conclusion } }
  foreach ($s in $j.Steps) {
    if ($s.Uses -or -not $s.Run.Count) { continue }
    $hits = @($legs | ForEach-Object { $_.steps } | Where-Object { $_.name -eq $s.Name })
    $ran = @($hits | Where-Object { $_.conclusion -ne 'skipped' })
    $bad = @($ran | Where-Object { $_.conclusion -ne 'success' })
    if ($s.Coe -and $bad.Count) { "WARN continue-on-error step did not pass (as before the split, this does not fail the run): $jn / $($s.Name): $(($bad | ForEach-Object conclusion) -join ',')"; [void]$sum.Add("| $jn | $($s.Name.Substring(0, [Math]::Min(60, $s.Name.Length))) | continue-on-error: $(($bad | ForEach-Object conclusion) -join ',') |") }
    Ok "step ran: $jn / $($s.Name.Substring(0, [Math]::Min(80, $s.Name.Length)))" ($ran.Count -ge 1) "$($ran.Count) leg(s), $($hits.Count - $ran.Count) skipped by matrix"
    if (-not $s.Coe) { Ok "step passed: $jn / $($s.Name.Substring(0, [Math]::Min(80, $s.Name.Length)))" ($ran.Count -ge 1 -and $bad.Count -eq 0) (($ran | ForEach-Object conclusion) -join ',') }
  }
}

# 3. sharded mutant suites
$files = @(Get-ChildItem $Logs -Recurse -File -Filter *.log -ErrorAction SilentlyContinue)
foreach ($suite in @(@{ n = 'pro'; log = 'pro-test.log' }, @{ n = 'tel'; log = 'tel-test.log' })) {   # 0.12.3: «bpb» gone with BPB-Warp-Scanner
  $sf = @($files | Where-Object { $_.Name -eq $suite.log })
  $heads = @(); $rans = @(); $names = @()
  foreach ($f in $sf) {
    $t = Get-Content $f.FullName -Encoding utf8
    foreach ($m in ($t | Select-String "^SHARD (\d+)/(\d+) $($suite.n): total (\d+)$")) { $heads += [pscustomobject]@{ K = [int]$m.Matches[0].Groups[1].Value; N = [int]$m.Matches[0].Groups[2].Value; T = [int]$m.Matches[0].Groups[3].Value } }
    foreach ($m in ($t | Select-String "^SHARD (\d+)/(\d+) $($suite.n): ran (\d+) of (\d+)$")) { $rans += [pscustomobject]@{ K = [int]$m.Matches[0].Groups[1].Value; N = [int]$m.Matches[0].Groups[2].Value; R = [int]$m.Matches[0].Groups[3].Value; T = [int]$m.Matches[0].Groups[4].Value } }
    $names += @($t | Select-String '^mutant (\S+) killed' | ForEach-Object { $_.Matches[0].Groups[1].Value })
  }
  $n = @($heads | ForEach-Object N | Sort-Object -Unique); $tot = @($heads + $rans | ForEach-Object T | Sort-Object -Unique)
  Ok "$($suite.n): one shard count, one full-list total" ($n.Count -eq 1 -and $tot.Count -eq 1) "shards=$($n -join ',') total=$($tot -join ',')"
  if ($n.Count -eq 1 -and $tot.Count -eq 1) {
    $ks = @($rans | ForEach-Object K | Sort-Object)
    Ok "$($suite.n): every shard 0..$($n[0] - 1) finished, once" ((($ks -join ',') -eq ((0..($n[0] - 1)) -join ',')) -and $heads.Count -eq $n[0]) "finished=[$($ks -join ',')] started=$($heads.Count)"
    $ranSum = ($rans | Measure-Object R -Sum).Sum
    Ok "$($suite.n): shards ran $ranSum = full list $($tot[0])" ($ranSum -eq $tot[0])
    $u = @($names | Sort-Object -Unique)
    Ok "$($suite.n): $($names.Count) mutants killed, $($u.Count) distinct = $($tot[0])" ($names.Count -eq $tot[0] -and $u.Count -eq $tot[0])
    [void]$sum.Add("| mutants | $($suite.n) | $($names.Count) killed of $($tot[0]) over $($n[0]) shards |")
  }
}

# 4. all logs
$killed = 0; $prob = 0
foreach ($f in $files) {
  $t = @(Get-Content $f.FullName -Encoding utf8); $k, $p = Count-Mutants $t; $killed += $k; $prob += $p
  if ($p) { $t | Select-String -CaseSensitive 'SURVIVED|BROKEN|WEAK:|pattern not found' | ForEach-Object { "  $($f.Name): $($_.Line)" } }
}
Ok "no mutant survived / broke / lost its pattern" ($prob -eq 0) "$prob problem line(s)"
Ok "mutant lines killed $killed = unsharded total $Expected" ($Expected -gt 0 -and $killed -eq $Expected)
[void]$sum.Add("| mutants | all suites | $killed killed (expected $Expected), $prob problems |")

if ($env:GITHUB_STEP_SUMMARY) { (@('### ci-gate', '', '| | | |', '|---|---|---|') + $sum + @('', "result: $(if ($script:fail) { "FAIL ($script:fail)" } else { 'PASS' })")) | Add-Content $env:GITHUB_STEP_SUMMARY -Encoding utf8 }
if ($script:fail -gt 0) { "CI GATE FAILED: $script:fail check(s)"; exit 1 }
"CI GATE OK: every shard ran, $killed mutants killed = $Expected, 0 survivors, 0 skipped"
exit 0
