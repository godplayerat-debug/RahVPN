# CI speed-up (owner decision 2026-12-29): which mutants a mutant script runs. Dot-sourced by every tools/*mutants.ps1.
#   RAH_MUT_MODE     'changed' = only the mutants whose target source file is in RAH_MUT_CHANGED (every mutant of the suite when one
#                    of the suite's own test / mutant files changed); anything else or unset = every mutant (full). The PC runner
#                    (tools/suite/runner.ps1) never sets it, so local runs stay full.
#   RAH_MUT_CHANGED  repo-relative paths changed since the last green CI run of this branch, ';'-separated (tools/suite/mutplan.sh)
#   RAH_MUT_SHARD    'k/n': this job runs the k-th of every n selected mutants (CI matrix shards); unset = all
# The unit tests themselves always run in full; only the mutant selection changes.
function Mut-Init([string]$Suite, [string[]]$Own) {
  $script:mutSuite = $Suite; $script:mutSeen = 0; $script:mutSel = 0; $script:mutRun = 0
  $script:mutChanged = @("$env:RAH_MUT_CHANGED" -split ';' | ForEach-Object { $_.Trim().Replace('\', '/') } | Where-Object { $_ })
  $script:mutFull = $env:RAH_MUT_MODE -ne 'changed'; $why = 'full mode'
  if (-not $script:mutFull) {
    $why = "changed files only ($($script:mutChanged.Count) changed)"
    foreach ($p in @($Own) + 'tools/suite/mutsel.ps1') { if (@($script:mutChanged | Where-Object { $_ -like $p }).Count) { $script:mutFull = $true; $why = "all: $p changed"; break } } }
  $script:mutK = 0; $script:mutN = 1
  if ("$env:RAH_MUT_SHARD" -match '^(\d+)/(\d+)$' -and [int]$Matches[2] -gt 1) { $script:mutK = [int]$Matches[1]; $script:mutN = [int]$Matches[2] }
  "mutant selection ${Suite}: $why$(if ($script:mutN -gt 1) { ", shard $($script:mutK)/$($script:mutN)" })" }
# $true = run this mutant here. $File = the repo-relative source file the mutant changes.
function Mut-Want([string]$File) {
  $script:mutSeen++
  $f = "$File".Replace('\', '/') -replace '^\./', ''
  if (-not $script:mutFull -and -not ($script:mutChanged -contains $f)) { return $false }
  $i = $script:mutSel; $script:mutSel++
  if (($i % $script:mutN) -ne $script:mutK) { return $false }
  $script:mutRun++; return $true }
function Mut-Summary { "mutant selection $($script:mutSuite): $($script:mutRun) run here, $($script:mutSel) selected of $($script:mutSeen)$(if ($script:mutN -gt 1) { " (shard $($script:mutK)/$($script:mutN))" })" }
