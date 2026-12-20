# 0.12.0-e203b: each Read-Workflow comment check must fail without the part it covers. Runs tools/suite/workflowtest.ps1 against
# mutated copies of tools/suite/workflow.ps1.
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot 'workflow.ps1'
$ps = if (Get-Command pwsh -ErrorAction SilentlyContinue) { 'pwsh' } else { 'powershell' }
$mutants = [ordered]@{
  'trailing-comment-kept' = @('    $v = $v -replace ''\s+#[^''''"]*$'', ''''' + "`n", '')
  'comment-without-space' = @('$v -replace ''\s+#[^''''"]*$''', '$v -replace ''#[^''''"]*$''')
  'comment-strip-in-run-block' = @('{ [void]$st.Run.Add($(if ($ln.Length -ge 10) { $ln.Substring(10) } else { '''' })); continue }', '{ [void]$st.Run.Add($(if ($ln.Length -ge 10) { $ln.Substring(10) -replace ''\s+#.*$'', '''' } else { '''' })); continue }')
}
$bad = 0
$text = ([IO.File]::ReadAllText($src)) -replace "`r", ''
foreach ($m in $mutants.GetEnumerator()) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  if (-not $text.Contains($m.Value[0])) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Wf-$($m.Key).ps1"
  [IO.File]::WriteAllText($f, $text.Replace($m.Value[0], $m.Value[1]), (New-Object Text.UTF8Encoding($true)))
  $out = & $ps -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'workflowtest.ps1') -Src $f 2>&1
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String 'FAIL ' | Select-Object -First 1))" }
}
if ($bad -gt 0) { exit 1 }
'ALL SUITE-WORKFLOW MUTANTS KILLED'
exit 0
