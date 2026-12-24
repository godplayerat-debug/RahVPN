# Tests-plus (exit-prefs 0.11.6): the FULL local suite = every pwsh step of the Windows x64 jobs of .github/workflows/rahvpn.yml, run
# verbatim (GitHub's pwsh wrapper: $ErrorActionPreference='stop' + exit $LASTEXITCODE; ${{ github.sha }} = -Sha), each with its CI
# timeout. The workflow is the single source: a step added there runs here too. Where a step runs is read from the workflow:
#   job build-test, no RAH_SUITE  → «pre»: serial, in workflow order (fetch/build/unit steps that need the build)
#   every other windows-latest job → one parallel lane per job (unit tests + mutants; they compile their own sources, touch no network)
#   build-test, env RAH_SUITE: net → serial, after the lanes, behind the gate (owner's RahVPN closed gracefully, app data backed up)
#   build-test, env RAH_SUITE: post → serial at the end (Package, Zip)
# CI speed 0.12.2: the «gui» job (the real-app suite, a 4-runner matrix in CI) is classed like build-test (net steps behind the gate);
# matrix shards are run unsharded here (« -Shard ${{ matrix.shard }} -Shards N» dropped = every mutant), the «if: matrix…» lines are ignored.
# -Repeat N runs every test step N times and reports any step whose result differs (FLAKY). -Lanes caps the parallel lanes.
# -Override <json> maps a step-name prefix to a local script (PC copies of the CI downloads; same sha256 pins).
# Results: <Out>\run.log (one line per step, «NN name rc=… in …s»), <Out>\logs\*, <Out>\results.json, <Out>\report.html.
param([string]$Sha, [string]$Repo = (Get-Location).Path, [string]$Out = 'C:\RahVPN-build\full', [string]$Override = '',
      [int]$Repeat = 1, [int]$Lanes = 4, [string]$ChatDir = '', [int]$OwnerWaitMin = 60, [string]$RestoreFirst = '', [string[]]$Only = @(), [switch]$NoGate, [string]$Workflow = '.github/workflows/rahvpn.yml')
$ErrorActionPreference = 'Continue'
$L = Join-Path $Out 'logs'; $log = Join-Path $Out 'run.log'; $tmpD = Join-Path $Out 'tmp'
New-Item -ItemType Directory $L, $tmpD -Force | Out-Null
function Log($m) { "[{0:HH:mm:ss}] $m" -f (Get-Date) | Out-File -Append -Encoding utf8 $log }
Set-Location $Repo
if (-not $Sha) { $Sha = (git rev-parse HEAD) }
$env:CI = 'true'; $env:GITHUB_WORKSPACE = $Repo; $env:GITHUB_SHA = $Sha

. (Join-Path $PSScriptRoot 'workflow.ps1')   # Read-Workflow, Count-Mutants (shared with tools/suite/ci-results.ps1)
$wf = Read-Workflow $Workflow
$main = $wf['build-test']; if (-not $main) { Log 'workflow has no build-test job -> stop'; exit 2 }
$ov = @{}; if ($Override -and (Test-Path $Override)) { (Get-Content $Override -Raw -Encoding utf8 | ConvertFrom-Json).PSObject.Properties | % { $ov[$_.Name] = $_.Value } }
$all = New-Object Collections.ArrayList; $n = 0
foreach ($j in $wf.Values) {
  if ($j.RunsOn -ne 'windows-latest') { continue }
  foreach ($s in $j.Steps) {
    if ($s.Uses -or -not $s.Run.Count) { continue }
    $n++; $cls = if ($j.Name -notin 'build-test', 'gui') { 'lane' } elseif ($s.Env['RAH_SUITE']) { $s.Env['RAH_SUITE'] } else { 'pre' }
    $s | Add-Member Id ('{0:D2}' -f $n); $s | Add-Member Class $cls
    $s | Add-Member Test (-not ($s.Name -match '^(Fetch|Build|Package|Zip|Engine help)'))
    $s | Add-Member Results (New-Object Collections.ArrayList)
    [void]$all.Add($s) } }
# -Only keeps every build-test «pre» step: some are named like tests but produce what the network steps read (local run 06ca0e1
# with -Only <network steps>: «sing-box config check» was dropped → no sb-hybrid.json / sb-nat64.json → hybrid B7 «TUN did not come up»)
if ($Only.Count) { $all = [Collections.ArrayList]@($all | ? { $nm = $_.Name; $_.Class -eq 'pre' -or ($_.Class -ne 'lane' -and -not $_.Test) -or ($Only | ? { $nm -like "$_*" }) }) }

function Script-For($s) {
  $body = $null; foreach ($k in $ov.Keys) { if ($s.Name.StartsWith($k)) { $body = [IO.File]::ReadAllText($ov[$k]); break } }
  if (-not $body) { $body = "`$ErrorActionPreference = 'stop'`r`n[Console]::OutputEncoding = [Text.Encoding]::UTF8`r`n" + ((($s.Run -join "`r`n").Replace('${{ github.sha }}', $Sha)) -replace ' -Shard \$\{\{ matrix\.shard \}\} -Shards \d+', '') + "`r`nif ((Test-Path -LiteralPath variable:\LASTEXITCODE)) { exit `$LASTEXITCODE }`r`n" }
  $f = Join-Path $tmpD "step$($s.Id).ps1"; [IO.File]::WriteAllText($f, $body, (New-Object Text.UTF8Encoding $true)); $f }
function Start-Step($s, [int]$r) {
  $sfx = if ($Repeat -gt 1 -and $s.Test) { "-r$r" } else { '' }
  $o = Join-Path $L "$($s.Id)$sfx.out.log"; $e = Join-Path $L "$($s.Id)$sfx.err.log"
  foreach ($k in $s.Env.Keys) { Set-Item "env:$k" $s.Env[$k] }
  $sp = @{ FilePath = 'pwsh'; ArgumentList = @('-NoLogo','-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',(Script-For $s)); WorkingDirectory = $Repo
           RedirectStandardOutput = $o; RedirectStandardError = $e; PassThru = $true }
  if ($IsWindows -or $PSVersionTable.PSEdition -eq 'Desktop') { $sp.WindowStyle = 'Hidden' }
  $p = Start-Process @sp
  foreach ($k in $s.Env.Keys) { Remove-Item "env:$k" -ErrorAction SilentlyContinue }
  $null = $p.Handle   # keep the handle so ExitCode is available after exit (Start-Process quirk)
  [pscustomobject]@{ Step = $s; P = $p; T = (Get-Date); Out = $o; Err = $e; Rep = $r } }
function Finish-Step($h, [bool]$timedOut) {
  if ($timedOut) { if ($IsWindows) { & taskkill /T /F /PID $h.P.Id 2>&1 | Out-Null } else { $h.P.Kill($true) }; $rc = 'TIMEOUT' } else { $h.P.WaitForExit(); $rc = "$($h.P.ExitCode)" }
  $sec = [int]((Get-Date) - $h.T).TotalSeconds; $s = $h.Step
  $txt = @(Get-Content $h.Out, $h.Err -Encoding UTF8 -ErrorAction SilentlyContinue)
  $killed, $prob = Count-Mutants $txt
  $txt | Select-String 'FAIL|error CS|SURVIVED|BROKEN|ALL |mutants?, |sha256 mismatch|built version|TEST OK|TEST FAILED|FLAKY' | Select-Object -Last 6 | % { Log "   $($_.Line.Substring(0,[Math]::Min(180,$_.Line.Length)))" }
  [void]$s.Results.Add([pscustomobject]@{ Rep = $h.Rep; Rc = $rc; Sec = $sec; Killed = $killed; Problems = $prob; Log = (Split-Path $h.Out -Leaf) })
  Log ("{0} [{1}] {2} rc={3} in {4:N0}s{5}{6}" -f $s.Id, $(if ($s.Class -eq 'lane') { $s.Job } else { $s.Class }), $s.Name.Substring(0, [Math]::Min(70, $s.Name.Length)), $rc, $sec,
    $(if ($Repeat -gt 1 -and $s.Test) { " (run $($h.Rep)/$Repeat)" } else { '' }), $(if ($s.Coe) { ' (continue-on-error in CI)' } else { '' })) }
function Tmo($s) { if ($s.Tmo -gt 0) { $s.Tmo } else { 60 } }
function Run-Serial($list) {
  foreach ($s in $list) { $reps = if ($s.Test) { $Repeat } else { 1 }
    for ($r = 1; $r -le $reps; $r++) { $h = Start-Step $s $r; $done = $h.P.WaitForExit((Tmo $s) * 60000); Finish-Step $h (-not $done) } } }
function Run-Lanes($laneSets) {
  # one queue per CI job; at most -Lanes jobs at a time; inside a lane the steps keep their order (and repeats)
  $queues = New-Object Collections.ArrayList
  foreach ($ln in $laneSets) {
    $q = [pscustomobject]@{ Q = (New-Object Collections.Queue); Cur = $null }
    foreach ($s in $ln) { $reps = if ($s.Test) { $Repeat } else { 1 }; for ($r = 1; $r -le $reps; $r++) { $q.Q.Enqueue([pscustomobject]@{ S = $s; R = $r }) } }
    [void]$queues.Add($q) }
  while ($true) {
    $busy = 0; foreach ($q in $queues) { if ($null -ne $q.Cur) { $busy++ } }
    foreach ($q in $queues) { if ($null -eq $q.Cur -and $q.Q.Count -gt 0 -and $busy -lt $Lanes) { $x = $q.Q.Dequeue(); $q.Cur = Start-Step $x.S $x.R; $busy++ } }
    $left = 0; foreach ($q in $queues) { if ($null -ne $q.Cur -or $q.Q.Count -gt 0) { $left++ } }
    if ($left -eq 0) { break }
    Start-Sleep 2
    foreach ($q in $queues) { if ($null -ne $q.Cur) {
      if ($q.Cur.P.HasExited) { Finish-Step $q.Cur $false; $q.Cur = $null }
      elseif (((Get-Date) - $q.Cur.T).TotalMinutes -gt (Tmo $q.Cur.Step)) { Finish-Step $q.Cur $true; $q.Cur = $null } } } } }

$T0 = Get-Date
Log "suite start sha=$Sha repo=$Repo head=$(git rev-parse HEAD) dirty=$((git status --porcelain --untracked-files=no | Measure-Object).Count) repeat=$Repeat lanes=$Lanes steps=$($all.Count) pwsh=$($PSVersionTable.PSVersion)"
if ((git rev-parse HEAD) -ne $Sha) { Log "HEAD is not $Sha -> stop"; Log 'DONE failed=[head]'; exit 2 }
$fw = if (Test-Path 'C:\RahVPN-build\fwcancel.ps1') { Start-Process powershell -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File','C:\RahVPN-build\fwcancel.ps1' -WindowStyle Hidden -PassThru }
if (Get-Command go -ErrorAction SilentlyContinue) { & go clean -testcache 2>&1 | Out-Null }

Run-Serial @($all | ? Class -eq 'pre')
$laneJobs = @($all | ? Class -eq 'lane' | Group-Object Job)
Log "lanes: $(($laneJobs | % { "$($_.Name)($($_.Count))" }) -join ', ') — up to $Lanes at a time"
$laneList = New-Object Collections.ArrayList; foreach ($g in $laneJobs) { [void]$laneList.Add(@($g.Group)) }
Run-Lanes $laneList

# gate: network steps run only when the owner's RahVPN (and any other sing-box TUN) is off — he closes it himself (see below)
$net = @($all | ? Class -eq 'net'); $gateOk = $true; $bk = $null; $ad = "$env:LOCALAPPDATA\RahVPN"
if ($net.Count -and -not $NoGate) {
  # owner's rule (2026-12-19): his RahVPN is never closed by the suite. With -ChatDir the runner asks him in his chat window
  # (to-user.txt → «Hark> …», his replies in from-user.txt) to disconnect and close it, and waits for his OK and for it to be gone.
  function Owner { @(Get-CimInstance Win32_Process -Filter "Name='VPN-Engine-v8.exe'" | ? { $_.ExecutablePath -notlike "$Repo\*" }) }
  function OtherTun { @(Get-CimInstance Win32_Process -Filter "Name='sing-box.exe'" | ? { $_.ExecutablePath -notlike "$Repo\*" }) }
  function Say($m) { if ($ChatDir) { [IO.File]::AppendAllText((Join-Path $ChatDir 'to-user.txt'), "$m`r`n", (New-Object Text.UTF8Encoding $false)) }; Log "chat> $m" }
  $owner = Owner
  if ($owner -or (OtherTun)) {
    Log "gate: owner's RahVPN running: $(($owner | % ExecutablePath) -join ', '); other TUN engines: $((OtherTun | % ExecutablePath) -join ', ')"
    if (-not $ChatDir) { $gateOk = $false }
    else {
      $fu = Join-Path $ChatDir 'from-user.txt'; $mark = @(Get-Content $fu -Encoding utf8 -ErrorAction SilentlyContinue).Count
      Say 'آزمون‌های شبکه آماده‌اند. لطفاً RahVPN خودت را «قطع» کن و ببند، بعد اینجا بنویس «آماده». (تا تمام شدن خبر می‌دهم)'
      $t = Get-Date; $okSaid = $false
      while (((Get-Date) - $t).TotalMinutes -lt $OwnerWaitMin) {
        Start-Sleep 5
        $new = @(Get-Content $fu -Encoding utf8 -ErrorAction SilentlyContinue | Select-Object -Skip $mark); $mark += $new.Count
        # NB: never name this loop variable $l — PowerShell names are case-insensitive and $L is the logs folder (local run 08:36: every
        # network step failed to start, «drive '[08' not found»). The owner types «اماده» (no madda) as often as «آماده».
        foreach ($chatLine in $new) { Log "chat< $chatLine"; if ($chatLine -match 'آماده|اماده|ok|باشه|بسته') { $okSaid = $true } }
        if ($okSaid) {
          if (-not (Owner) -and -not (OtherTun)) { break }
          Say 'هنوز RahVPN (یا موتور sing-box آن) باز است؛ لطفاً قطع کن و پنجره را ببند، بعد دوباره «آماده» بنویس.'; $okSaid = $false } }
      if ((Owner) -or (OtherTun) -or -not $okSaid) { $gateOk = $false; Say 'باشه، آزمون‌های شبکه این بار اجرا نشد. می‌توانی RahVPN خودت را استفاده کنی.' }
      else { Log 'gate: owner closed his RahVPN himself'; Say 'ممنون. آزمون‌های شبکه شروع شد (اینترنت چند بار قطع و وصل می‌شود). وقتی تمام شد همین‌جا خبر می‌دهم.' } } }
  if (-not $owner) { Log "gate: owner's RahVPN not running" }
  # -RestoreFirst <dir>: the owner's app data snapshot to put back before the network steps (e.g. taken before an earlier run)
  if ($gateOk -and $RestoreFirst -and (Test-Path $RestoreFirst)) { & robocopy $RestoreFirst $ad /MIR /R:1 /W:1 /NFL /NDL /NJH /NJS | Out-Null; Log "gate: app data reset from $RestoreFirst (rc=$LASTEXITCODE)" }
  $bk = "C:\RahVPN-test\appdata-backup-$(Get-Date -f yyyyMMdd-HHmm)"
  if (Test-Path $ad) { & robocopy $ad $bk /E /R:1 /W:1 /NFL /NDL /NJH /NJS | Out-Null; Log "gate: backed up $ad -> $bk ($((Get-ChildItem $bk -Recurse -File).Count) files)" } else { $bk = $null }
}
if ($gateOk) { Run-Serial $net } else { Log 'network steps NOT RUN: owner''s RahVPN still running'; foreach ($s in $net) { [void]$s.Results.Add([pscustomobject]@{ Rep = 1; Rc = 'NOT RUN'; Sec = 0; Killed = 0; Problems = 0; Log = '' }) } }
if ($bk) {
  Get-Process VPN-Engine-v8 -ErrorAction SilentlyContinue | ? { $_.Path -like "$Repo\*" } | Stop-Process -Force -ErrorAction SilentlyContinue
  & robocopy $ad (Join-Path $Out 'appdata-after-tests') /E /R:1 /W:1 /NFL /NDL /NJH /NJS | Out-Null
  & robocopy $bk $ad /MIR /R:1 /W:1 /NFL /NDL /NJH /NJS | Out-Null; Log "restored $ad from $bk (rc=$LASTEXITCODE)" }
if ($gateOk -and $net.Count -and -not $NoGate) { Say 'آزمون‌های شبکه تمام شد و تنظیمات RahVPN تو برگردانده شد؛ حالا می‌توانی RahVPN خودت را باز و وصل کنی. ممنون!' }
Run-Serial @($all | ? Class -eq 'post')
if ($fw) { Stop-Process -Id $fw.Id -Force -ErrorAction SilentlyContinue }

# results → results.json + report.html (screenshots copied next to the report)
$shots = Join-Path $Out 'shots'; Remove-Item $shots -Recurse -Force -ErrorAction SilentlyContinue; New-Item -ItemType Directory $shots -Force | Out-Null
foreach ($d in 'shots', 'ui-shots') { if (Test-Path (Join-Path $Repo $d)) { Copy-Item (Join-Path $Repo $d) (Join-Path $shots $d) -Recurse -Force } }
$failed = @(); $coe = @(); $flaky = @()
$rows = foreach ($s in $all) {
  $rcs = @($s.Results | % Rc); $pass = @($rcs | ? { $_ -eq '0' }).Count
  $status = if (-not $rcs.Count) { 'NOT RUN' } elseif ($pass -eq $rcs.Count) { 'PASS' } elseif ($pass -eq 0) { 'FAIL' } else { 'FLAKY' }
  if ($status -eq 'FLAKY') { $flaky += $s.Id } elseif ($status -ne 'PASS') { if ($s.Coe) { $coe += $s.Id } else { $failed += $s.Id } }
  [pscustomobject]@{ id = $s.Id; job = $s.Job; cls = $s.Class; name = $s.Name; coe = $s.Coe; status = $status; runs = @($s.Results) } }
$sum = [pscustomobject]@{ source = 'local'; sha = $Sha; host = $env:COMPUTERNAME; started = $T0.ToString('s'); seconds = [int]((Get-Date) - $T0).TotalSeconds; repeat = $Repeat; lanes = $Lanes
  failed = $failed; flaky = $flaky; coe_failed = $coe; steps = @($rows); shots = 'shots'; logs = 'logs' }
$sum | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $Out 'results.json') -Encoding utf8
& (Join-Path $Repo 'tools/suite/report.ps1') -Results (Join-Path $Out 'results.json') -Html (Join-Path $Out 'report.html')
Log ("DONE sha=$Sha in {0:N0}s failed=[{1}] flaky=[{2}] continue-on-error-failed=[{3}] report={4}" -f ((Get-Date) - $T0).TotalSeconds, ($failed -join ', '), ($flaky -join ', '), ($coe -join ', '), (Join-Path $Out 'report.html'))
if ($failed.Count -or $flaky.Count) { exit 1 }
exit 0
