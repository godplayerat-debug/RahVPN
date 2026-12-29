# Tests-plus: CI side of the suite report. Reads this run's jobs/steps (GitHub API: conclusion + timestamps), maps every workflow
# step that has a run block to its result and duration, counts mutant lines in the logs the step writes (test-logs* artifacts,
# downloaded to -Logs), and writes results.json for tools/suite/report.ps1 (same format as the PC runner's).
param([string]$Logs = 'logs', [string]$Out = 'results.json', [string]$Workflow = '.github/workflows/rahvpn.yml')
. (Join-Path $PSScriptRoot 'workflow.ps1')
$repo = $env:GITHUB_REPOSITORY; $run = $env:GITHUB_RUN_ID; $att = if ($env:GITHUB_RUN_ATTEMPT) { $env:GITHUB_RUN_ATTEMPT } else { 1 }
$hdr = @{ Authorization = "Bearer $env:GH_TOKEN"; Accept = 'application/vnd.github+json' }
$api = (Invoke-RestMethod -Headers $hdr "https://api.github.com/repos/$repo/actions/runs/$run/attempts/$att/jobs?per_page=100").jobs
$wf = Read-Workflow $Workflow
function LogNames($s) {
  $t = $s.Run -join "`n"; $names = @([regex]::Matches($t, '[\w.-]+\.log\b') | % Value)
  foreach ($m in [regex]::Matches($t, '\./tools/([\w-]+\.ps1)')) { $f = Join-Path 'tools' $m.Groups[1].Value; if (Test-Path $f) { $names += @([regex]::Matches((Get-Content $f -Raw), "'([\w.-]+\.log)'") | % { $_.Groups[1].Value }) } }
  @($names | Select-Object -Unique) }
$rows = @(); $failed = @(); $coe = @(); $n = 0; $t0 = $null; $t1 = $null
foreach ($j in $wf.Values) {
  # CI speed-up 2026-12-29: a matrix job (mutant shards) shows up as «name (0)», «name (1)», …: one row, all shards together
  $ajs = @($api | ? { $_.name -eq $j.Name -or $_.name -like "$($j.Name) (*)" })
  foreach ($s in $j.Steps) {
    if ($s.Uses -or -not $s.Run.Count) { continue }
    $n++; $id = '{0:D2}' -f $n
    $ass = @(foreach ($aj in $ajs) { $aj.steps | ? { $_.name -eq $s.Name -or $_.name -eq "Run $($s.Run[0])".Trim() } | Select-Object -First 1 })
    $sec = 0; $rc = 'NOT RUN'; $status = 'NOT RUN'
    foreach ($as in $ass) { if ($as.started_at -and $as.completed_at) {
      $a = [datetime]$as.started_at; $b = [datetime]$as.completed_at; $sec = [Math]::Max($sec, [int]($b - $a).TotalSeconds)   # shards: the longest one
      if (-not $t0 -or $a -lt $t0) { $t0 = $a }; if (-not $t1 -or $b -gt $t1) { $t1 = $b } } }
    $bad = @($ass | ? { $_.conclusion -and $_.conclusion -notin 'success', 'skipped' }) | Select-Object -First 1
    if ($bad) { $rc = $bad.conclusion; $status = 'FAIL' }
    elseif ($ass | ? { -not $_.conclusion }) { $rc = ($ass | ? { -not $_.conclusion } | Select-Object -First 1).status; $status = 'NOT RUN' }
    elseif ($ass | ? { $_.conclusion -eq 'success' }) { $rc = '0'; $status = 'PASS' }
    elseif ($ass.Count) { $rc = 'skipped'; $status = 'NOT RUN' }
    $txt = @(); foreach ($ln in LogNames $s) { Get-ChildItem $Logs -Recurse -Filter $ln -ErrorAction SilentlyContinue | % { $txt += Get-Content $_.FullName -Encoding utf8 } }
    $k, $p = Count-Mutants $txt
    if ($status -eq 'FAIL') { if ($s.Coe) { $coe += $id } else { $failed += $id } }
    $rows += [pscustomobject]@{ id = $id; job = $j.Name; cls = $j.Name; name = $s.Name; coe = $s.Coe; status = $status
      runs = @([pscustomobject]@{ Rep = 1; Rc = $rc; Sec = $sec; Killed = $k; Problems = $p; Log = '' }) } } }
$url = "https://github.com/$repo/actions/runs/$run"
[pscustomobject]@{ source = "CI run $run"; sha = $env:GITHUB_SHA; host = 'GitHub Actions'; started = "$t0"; seconds = $(if ($t0) { [int]($t1 - $t0).TotalSeconds } else { 0 })
  repeat = 1; lanes = 0; failed = $failed; flaky = @(); coe_failed = $coe; steps = $rows; shots = $url; logs = $url } | ConvertTo-Json -Depth 6 | Set-Content $Out -Encoding utf8
"results: $($rows.Count) steps, failed=[$($failed -join ', ')]"
