# Tests-plus: one HTML report from a results.json (written by tools/suite/runner.ps1 on the PC, or by tools/suite/ci-results.ps1 in CI):
# step / phase / pass-fail (FLAKY when repeats differ) / duration per run / mutant lines killed and problems / log and screenshot links.
# -Baseline: an older results.json (or a {"step name": seconds} map) shown as a «before» duration column.
param([Parameter(Mandatory)][string]$Results, [Parameter(Mandatory)][string]$Html, [string]$Baseline = '')
$r = Get-Content $Results -Raw -Encoding utf8 | ConvertFrom-Json
$base = @{}
if ($Baseline -and (Test-Path $Baseline)) {
  $b = Get-Content $Baseline -Raw -Encoding utf8 | ConvertFrom-Json
  if ($b.steps) { foreach ($s in $b.steps) { $base[$s.name] = (@($s.runs | % { [int]$_.Sec }) | Measure-Object -Maximum).Maximum } }
  else { $b.PSObject.Properties | % { $base[$_.Name] = [int]$_.Value } } }
function E([string]$s) { [Net.WebUtility]::HtmlEncode($s) }
function Dur([int]$s) { if ($s -ge 60) { '{0}m{1:D2}s' -f [int][Math]::Floor($s / 60), ($s % 60) } else { "${s}s" } }
$css = 'body{font:14px system-ui,Segoe UI,sans-serif;margin:24px;color:#222}table{border-collapse:collapse;width:100%}td,th{border:1px solid #ddd;padding:4px 8px;vertical-align:top}th{background:#f3f3f3;text-align:left}.PASS{background:#d9f7d9}.FAIL,.TIMEOUT{background:#ffd6d6}.FLAKY{background:#ffe9b3}.NOTRUN{background:#eee}.coe{color:#777;font-size:12px}.n{white-space:nowrap}img{max-width:240px;border:1px solid #ccc;margin:4px}'
$tot = @($r.steps).Count; $pass = @($r.steps | ? status -eq 'PASS').Count
$killed = 0; $prob = 0; foreach ($s in $r.steps) { foreach ($x in $s.runs) { $killed += [int]$x.Killed; $prob += [int]$x.Problems } }
$h = New-Object Text.StringBuilder
[void]$h.Append("<!doctype html><html><head><meta charset='utf-8'><title>RahVPN suite $(E $r.sha.Substring(0,7))</title><style>$css</style></head><body>")
[void]$h.Append("<h1>RahVPN test suite — $(E $r.source) — $(E $r.sha.Substring(0,7))</h1>")
[void]$h.Append("<p>host $(E $r.host) · started $(E $r.started) · total $(Dur $r.seconds) · repeat ×$($r.repeat) · steps $pass/$tot pass · mutant lines killed $killed, problems $prob</p>")
$verdict = if (@($r.failed).Count -or @($r.flaky).Count) { 'FAIL' } else { 'PASS' }
[void]$h.Append("<p class='$verdict'><b>$verdict</b> failed=[$(E (@($r.failed) -join ', '))] flaky=[$(E (@($r.flaky) -join ', '))] continue-on-error failed=[$(E (@($r.coe_failed) -join ', '))]</p>")
[void]$h.Append("<table><tr><th>#</th><th>phase / job</th><th>step</th><th>result</th><th>runs (rc · duration)</th><th>duration</th>$(if ($base.Count) { '<th>before</th>' })<th>mutants killed / problems</th><th>log</th></tr>")
foreach ($s in $r.steps) {
  $runs = @($s.runs); $max = (@($runs | % { [int]$_.Sec }) + 0 | Measure-Object -Maximum).Maximum
  $k = (@($runs | % { [int]$_.Killed }) + 0 | Measure-Object -Maximum).Maximum; $p = (@($runs | % { [int]$_.Problems }) + 0 | Measure-Object -Maximum).Maximum
  $cls = ($s.status -replace ' ', '')
  $logs = ($runs | ? Log | % { if ($r.logs -match '^https?:') { "<a href='$(E $r.logs)'>$(E $_.Log)</a>" } else { "<a href='$(E ($r.logs + '/' + $_.Log))'>$(E $_.Log)</a>" } }) -join ' '
  [void]$h.Append("<tr class='$cls'><td>$(E $s.id)</td><td class='n'>$(E $s.cls) $(if ($s.cls -eq 'lane' -or $r.source -ne 'local') { E $s.job })</td><td>$(E $s.name)$(if ($s.coe) { " <span class='coe'>(continue-on-error in CI)</span>" })</td>")
  [void]$h.Append("<td><b>$(E $s.status)</b></td><td class='n'>$(($runs | % { "$(E $_.Rc) · $(Dur ([int]$_.Sec))" }) -join '<br>')</td><td class='n'>$(Dur $max)</td>")
  if ($base.Count) { [void]$h.Append("<td class='n'>$(if ($base.ContainsKey($s.name)) { Dur $base[$s.name] } else { '—' })</td>") }
  [void]$h.Append("<td class='n'>$(if ($k -or $p) { "$k / $p" } else { '' })</td><td>$logs</td></tr>") }
[void]$h.Append('</table>')
$dir = Split-Path ([IO.Path]::GetFullPath($Html)) -Parent
if ($r.shots -match '^https?:') { [void]$h.Append("<h2>Screenshots</h2><p><a href='$(E $r.shots)'>$(E $r.shots)</a></p>") }
elseif ($r.shots -and (Test-Path (Join-Path $dir $r.shots))) {
  $imgs = @(Get-ChildItem (Join-Path $dir $r.shots) -Recurse -Include *.png | Sort-Object FullName)
  [void]$h.Append("<h2>Screenshots ($($imgs.Count))</h2>")
  foreach ($i in $imgs) { $rel = $i.FullName.Substring($dir.Length + 1).Replace('\', '/'); [void]$h.Append("<a href='$(E $rel)' title='$(E $rel)'><img src='$(E $rel)' alt='$(E $rel)'></a>") } }
[void]$h.Append('</body></html>')
[IO.File]::WriteAllText($Html, $h.ToString(), (New-Object Text.UTF8Encoding $false))
"report: $Html ($pass/$tot pass, $verdict)"
