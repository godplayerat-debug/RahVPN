# Tests-plus: shared by tools/suite/runner.ps1 (PC) and tools/suite/ci-results.ps1 (CI report job).
# ---- workflow → steps (small parser for this file's shape: jobs at 2 spaces, steps «      - », keys at 8, run: | blocks at 10) ----
function Read-Workflow($path) {
  $jobs = [ordered]@{}; $job = $null; $st = $null; $inRun = $false
  foreach ($ln in [IO.File]::ReadAllLines((Resolve-Path $path))) {
    if ($inRun) {
      if ($ln.Trim() -eq '' -or ($ln.Length - $ln.TrimStart().Length) -ge 10) { [void]$st.Run.Add($(if ($ln.Length -ge 10) { $ln.Substring(10) } else { '' })); continue }
      $inRun = $false }
    if ($ln -match '^  ([A-Za-z0-9_-]+):\s*$') { $job = $Matches[1]; $jobs[$job] = [pscustomobject]@{ Name = $job; RunsOn = ''; Steps = (New-Object Collections.ArrayList) }; $st = $null; continue }
    if (-not $job) { continue }
    if ($ln -match '^    runs-on:\s*(\S+)') { $jobs[$job].RunsOn = $Matches[1]; continue }
    if ($ln -match '^      - ([A-Za-z][\w-]*):\s*(.*)$') {
      $st = [pscustomobject]@{ Job = $job; Name = ''; Uses = ''; Shell = ''; Tmo = 0; Coe = $false; Env = @{}; Run = (New-Object Collections.ArrayList) }
      [void]$jobs[$job].Steps.Add($st); $k = $Matches[1]; $v = $Matches[2] }
    elseif ($st -and $ln -match '^        ([A-Za-z][\w-]*):\s*(.*)$') { $k = $Matches[1]; $v = $Matches[2] }
    else { continue }
    # 0.12.0-e203b: YAML trailing comment («timeout-minutes: 20   # …», whitespace before #) is not part of the value; without this the
    # [int] cast threw and CI run 50605305213 had no suite report. «C#» (no space before #) stays; run: | block lines are script text.
    $v = $v -replace '\s+#[^''"]*$', ''
    switch ($k) {
      'name' { $st.Name = $v } 'uses' { $st.Uses = $v } 'shell' { $st.Shell = $v } 'timeout-minutes' { $st.Tmo = [int]$v }
      'continue-on-error' { $st.Coe = ($v -eq 'true') }
      'env' { foreach ($m in [regex]::Matches($v, '([A-Za-z_][A-Za-z0-9_]*)\s*:\s*([^,}]+)')) { $st.Env[$m.Groups[1].Value] = $m.Groups[2].Value.Trim().Trim("'", '"') } }
      'run' { if ($v -eq '|') { $inRun = $true } else { [void]$st.Run.Add($v) } } } }
  $jobs }

# mutant lines in a step's output: «mutant X killed…» / «killed: X» count as killed; SURVIVED / BROKEN / WEAK / pattern not found as problems
function Count-Mutants($txt) {
  $k = @($txt | Select-String '(?i)(^|\s)(mutant\b.*\bkilled|killed:)').Count
  # case-sensitive: the mutant scripts print SURVIVED / BROKEN / WEAK: / «pattern not found» exactly; the E203 test's own passing
  # lines say «DNS broken = browsing broken» / «DNS through the tunnel broken» (local report counted them as 2 problems)
  $p = @($txt | Select-String -CaseSensitive 'SURVIVED|BROKEN|WEAK:|pattern not found').Count
  return $k, $p }
