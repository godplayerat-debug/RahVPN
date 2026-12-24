# 0.12.0-e203b: Read-Workflow (tools/suite/workflow.ps1, shared by the PC runner and the CI report job) must read YAML trailing comments.
# REPRO CI run 50605305213, job suite-report: "timeout-minutes: 20   # 0.12.0-e203: 97 race mutants (was 72)" -> the [int] cast threw,
# so the whole run had no report. Mutants: tools/suite/workflowmutants.ps1 (-Src = a mutated copy of workflow.ps1).
param([string]$Src = (Join-Path $PSScriptRoot 'workflow.ps1'))
$ErrorActionPreference = 'Stop'
. $Src
$script:fail = 0
function Ok($n, $c, $d = '') { "$(if ($c) { 'OK  ' } else { 'FAIL' }) $n$(if ($d) { ": $d" })"; if (-not $c) { $script:fail++ } }
$tmp = Join-Path ([IO.Path]::GetTempPath()) "wf-$([guid]::NewGuid().ToString('N')).yml"
@'
name: t
jobs:
  lane:
    runs-on: windows-latest   # comment
    steps:
      - name: Race test (C# style)   # trailing comment
        shell: pwsh   # pwsh
        timeout-minutes: 20   # 0.12.0-e203: 97 race mutants (was 72)
        continue-on-error: true # informational
        env: { RAH_SUITE: net }   # lane
        run: |
          ./x.ps1   # stays in the script
      - uses: actions/upload-artifact@v4   # up
        timeout-minutes: 7
'@ | Set-Content $tmp
$jobs = $null
try { $jobs = Read-Workflow $tmp } catch { Ok 'REPRO: a trailing comment on timeout-minutes does not throw' $false $_.Exception.Message }
if ($jobs) {
  $s = $jobs['lane'].Steps
  Ok 'REPRO: timeout-minutes with a trailing comment = 20' ($s[0].Tmo -eq 20) "$($s[0].Tmo)"
  Ok 'plain timeout-minutes still read' ($s[1].Tmo -eq 7) "$($s[1].Tmo)"
  Ok 'name keeps C# (no space before #), drops the trailing comment' ($s[0].Name -eq 'Race test (C# style)') $s[0].Name
  Ok 'shell / continue-on-error / env / uses without their comments' ($s[0].Shell -eq 'pwsh' -and $s[0].Coe -and $s[0].Env['RAH_SUITE'] -eq 'net' -and $s[1].Uses -eq 'actions/upload-artifact@v4') "shell=$($s[0].Shell) coe=$($s[0].Coe) env=$($s[0].Env['RAH_SUITE']) uses=$($s[1].Uses)"
  Ok 'run: | block kept verbatim (a # inside the script is script text)' ($s[0].Run -contains './x.ps1   # stays in the script') ($s[0].Run -join '|')
}
Remove-Item $tmp -ErrorAction SilentlyContinue
$wf = Join-Path $PSScriptRoot '../../.github/workflows/rahvpn.yml'
$real = $null
try { $real = Read-Workflow $wf } catch { Ok 'REPRO: the real rahvpn.yml parses' $false $_.Exception.Message }
if ($real) {
  $race = $real['unit-race'].Steps | Where-Object { $_.Name -like 'Method race unit test*' } | Select-Object -First 1
  Ok 'REPRO: the real rahvpn.yml parses; race step timeout = 20 (line carries a comment)' ($race -and $race.Tmo -eq 20) "$($race.Tmo)"
}
# CI speed 0.12.2 (merged into the UI round): every sharded mutant call «-Shard ${{ matrix.shard }} -Shards N» must have exactly the matrix legs
# 0..N-1 (for its «matrix.part» when the step has one) — a missing leg would silently drop 1/N of a suite, a duplicate would run it twice; the
# ci-gate job must wait for that job and know the suite (it checks at run time that the shards' union = the full list, each mutant once)
$rawWf = (Get-Content $wf -Raw -Encoding utf8) -replace "`r", ''
$blocks = [regex]::Split($rawWf, '(?m)^(?=  [a-z0-9-]+:\s*$)')
$gate = $blocks | Where-Object { $_ -match '^  ci-gate:' } | Select-Object -First 1
$gateNeeds = if ($gate -match 'needs:\s*\[([^\]]+)\]') { @($Matches[1] -split ',' | ForEach-Object { $_.Trim() }) } else { @() }
$gateSrc = Get-Content (Join-Path $PSScriptRoot 'ci-gate.ps1') -Raw -Encoding utf8
$nShard = 0
foreach ($blk in $blocks) {
  if ($blk -notmatch '^  ([a-z0-9-]+):') { continue }; $job = $Matches[1]
  $legs = @()
  foreach ($m in [regex]::Matches($blk, '- \{ part: (\w+), shard: (\d+) \}')) { $legs += [pscustomobject]@{ P = $m.Groups[1].Value; K = [int]$m.Groups[2].Value } }
  if ($blk -match '(?m)^\s+shard: \[([0-9, ]+)\]') { foreach ($k in ($Matches[1] -split ',')) { $legs += [pscustomobject]@{ P = ''; K = [int]$k.Trim() } } }
  $steps = [regex]::Split($blk, '(?m)^(?=      - )')
  foreach ($st in $steps) {
    foreach ($m in [regex]::Matches($st, '\./tools/(\w+)\.ps1 -Shard \$\{\{ matrix\.shard \}\} -Shards (\d+)')) {
      $nShard++; $script = $m.Groups[1].Value; $n = [int]$m.Groups[2].Value
      $part = if ($st -match "if: matrix\.part == '(\w+)'") { $Matches[1] } else { '' }
      $ks = @($legs | Where-Object { $_.P -eq $part } | ForEach-Object K | Sort-Object)
      Ok "shards of $job / $script cover 0..$($n - 1) once$(if ($part) { " (part $part)" })" (($ks -join ',') -eq ((0..($n - 1)) -join ',')) "legs [$($ks -join ',')]"
      $suite = $script -replace 'mutants$', ''
      $src = Get-Content (Join-Path $PSScriptRoot "../$script.ps1") -Raw -Encoding utf8
      Ok "$script prints the SHARD lines ci-gate reads and picks every n-th mutant" ($src.Contains("`"SHARD `$Shard/`$Shards $($suite): total ") -and $src.Contains("`"SHARD `$Shard/`$Shards $($suite): ran ") -and $src.Contains('if (($idx % $Shards) -ne $Shard) { continue }'))
      Ok "ci-gate waits for $job and checks the $suite shards" (($gateNeeds -contains $job) -and $gateSrc.Contains("n = '$suite'"))
    }
  }
}
Ok 'the sharded mutant calls were found (pro, tel; 0.12.3: no bpb)' ($nShard -ge 2) "$nShard"
Ok '0.12.3: no BPB-Warp-Scanner shards / suite left' (-not $rawWf.Contains('bpbmutants') -and -not $gateSrc.Contains("n = 'bpb'"))
if ($script:fail -gt 0) { "FAILED $script:fail"; exit 1 }
'ALL OK'
exit 0
