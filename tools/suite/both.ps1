# Tests-plus: a unit test on net48 AND net8 (same checks as the old two «dotnet run -f …» lines): one restore, both frameworks built
# at the same time (separate obj/bin per framework), then the two test runs one after the other (timing-sensitive checks such as the
# E102 thread-pool test never share the CPU with the other framework's run). Output is the same order as before: net48, then net8.
param([Parameter(Mandatory)][string]$Project, [Parameter(Mandatory)][string]$Log, [string[]]$Frameworks = @('net48', 'net8.0'))
$cfg = Join-Path (Get-Location) 'NuGet.Config'
dotnet restore $Project --configfile $cfg 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) { dotnet restore $Project --configfile $cfg 2>&1 | Tee-Object $Log; exit 1 }
$t = Get-Date
$b = $Frameworks | ForEach-Object -ThrottleLimit 4 -Parallel {
  $o = dotnet build $using:Project --no-restore -f $_ -nologo -v q 2>&1; [pscustomobject]@{ Fw = $_; Rc = $LASTEXITCODE; Out = $o } }
"built $($Frameworks -join ' + ') in parallel: {0:N0} s" -f ((Get-Date) - $t).TotalSeconds
$first = $true
foreach ($fw in $Frameworks) {
  $r = $b | Where-Object Fw -eq $fw
  if ($r.Rc -ne 0) { $r.Out | Tee-Object -Append:(-not $first) $Log; "BUILD FAILED $fw"; exit 1 }
  dotnet run --no-build --project $Project -f $fw 2>&1 | Tee-Object -Append:(-not $first) $Log
  if ($LASTEXITCODE -ne 0) { exit 1 }
  $first = $false }
exit 0
