# Tests-plus (exit-prefs 0.11.6): the real app in «خودکار» with «نوع اتصال» = «اسکن سریع و اتصال سریع» (quick) and
# «اسکن کامل تا زمان تعیین‌شده» (full), scan time 30 s (ScanLevel 30: MinPhase1 9, LateGrace 3, Phase1Cap 18, phase 2 room
# 1.5 + 3.5 + 4 = 9, Reserve 0.5). From the app's own log (seconds from «اتصال»): first connected method T1, end of phase 1 X
# («مرحلهٔ ۱ (پینگ): تا ثانیهٔ X»), pick T2 («انتخاب: … در ثانیهٔ T2»).
#   quick: X = min(max(T1+3, 9), max(T1, 18), 29.5) and T2 ≤ X + 9 (connects soon after the first good result)
#   full : X = max(20.5, T1) and, while any method is still trying, T2 ≥ X (uses the scan time); 5 finalists max instead of 3
#   0.12.0-conn-time (field log 2026-12-21: full + 10 s picked at 6.5 s): X announced at the first connect (one family) = max(28, T1)
#     (30 − 0.5 − ping wait 1.5; a second family later moves it back to 20.5 for phase 2), and T2 ≥ 29.5 whenever T1 < 29.5 —
#     the pick waits for the scan time even when every method finished early. connect.wait=0 (old «خودکار») keeps the kind isolated.
#   both : T2 ≤ 30 (+1 s log rounding) when T1 < 29.5; the app reaches «● متصل».
# The kind is set in methods.txt (scan.kind, as the settings menu saves it; menu ↔ file is checked in uitest).
# REPROs: tools/appmutants.ps1 (full ignored / kind not applied / quick waits like full) must make this fail.
param([string]$Exe = '.\VPN-Engine-v8.exe', [string[]]$Kinds = @('quick', 'full'), [string]$Tag = '')
$ErrorActionPreference = 'Continue'
$script:log = "scan-kind-test$Tag.log"
. "$PSScriptRoot/appdrive.ps1"
$fail = 0
function Bad($m) { Log "  FAIL: $m"; $script:fail++ }
foreach ($k in $Kinds) {
  Log "=== «نوع اتصال» $k (scan 30 s, mode Auto) exe: $Exe"
  $p = Start-App $Exe @('0', '1', '') @('scan.budget=30', "scan.kind=$k", 'connect.wait=0')
  $tc = Get-Date; $ok = Connect-App $p 240; $sec = [int]((Get-Date) - $tc).TotalSeconds
  Shot "21-scan-$k-$(if ($ok) { 'on' } else { 'off' })"
  $app = AppLog
  $kindLine = $app | Select-String 'نوع اتصال: ' | Select-Object -Last 1
  $first = $app | Select-String '^\S+ \S+\s+✓ \S+ در \d+ ثانیه وصل شد' | Select-Object -First 1
  $t1 = if ($first) { Sec $first.Line 'ثانیهٔ (\d+(?:\.\d+)?) از «اتصال»' }
  $p1 = $app | Select-String 'مرحلهٔ ۱ \(پینگ\): تا ثانیهٔ (\d+(?:\.\d+)?)' | Select-Object -First 1
  $x = if ($p1) { [double]::Parse($p1.Matches[0].Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture) }
  $pick = $app | Select-String 'انتخاب: (\S+) در ثانیهٔ (\d+(?:\.\d+)?) از «اتصال»' | Select-Object -First 1
  $t2 = if ($pick) { [double]::Parse($pick.Matches[0].Groups[2].Value, [Globalization.CultureInfo]::InvariantCulture) }
  $p2 = $app | Select-String 'مرحلهٔ ۲ \(' | Select-Object -First 1
  $fin = if ($p2) { @(($p2.Line -replace '^.*\):\s*', '') -split '،\s*' | Where-Object { $_.Trim() }).Count } else { 0 }
  $raceLine = $app | Select-String 'اجرای هم‌زمان (\d+) روش' | Select-Object -First 1
  $n = if ($raceLine) { [int]$raceLine.Matches[0].Groups[1].Value } else { 0 }
  # methods still trying when the pick was made: started − (✓ + ✗ lines before the «انتخاب» line)
  $iPick = if ($pick) { $pick.LineNumber } else { $app.Count }
  $doneBefore = @($app | Select-Object -First $iPick | Select-String '^\S+ \S+\s+(✓ \S+ در \d+ ثانیه وصل شد|✗ )').Count
  $pending = $n - $doneBefore
  Log "  connected=$ok after ${sec}s; T1=$t1 phase1-end X=$x pick T2=$t2 ($(if ($pick) { $pick.Matches[0].Groups[1].Value })) finalists=$fin methods=$n still-trying-at-pick=$pending | $($kindLine.Line)"
  if (-not $ok) { Bad 'did not connect'; $app | Select-Object -Last 15 | ForEach-Object { Log "    app: $_" } }
  if ($null -eq $t1 -or $null -eq $x -or $null -eq $t2) { Bad 'race lines (first ✓ / phase 1 end / pick) missing from the app log' }
  else {
    if ($k -eq 'quick') {
      $ex = [Math]::Min([Math]::Min([Math]::Max($t1 + 3, 9), [Math]::Max($t1, 18)), 29.5)
      if ([Math]::Abs($x - $ex) -gt 1.01) { Bad "quick: phase 1 must end at $ex (first + 3 s, at least 9, at most 18), app said $x" } else { Log "  OK quick phase 1 end $x (expected $ex)" }
      if ($t2 -gt $x + 9 + 1) { Bad "quick: pick at $t2 s, later than phase 1 end + phase 2 ($($x + 9))" } else { Log "  OK quick picked $([Math]::Round($t2 - $t1, 1)) s after the first good result" }
    } else {
      $ex = [Math]::Max(28, $t1)
      if ([Math]::Abs($x - $ex) -gt 1.01) { Bad "full: phase 1 (one family) must run to scan time − ping wait ($ex), app said $x" } else { Log "  OK full phase 1 end $x (expected $ex)" }
      if ($t1 -lt 29.5 -and $t2 -lt 29.5 - 0.6) { Bad "full: picked at $t2 s — before the scan time (29.5 s); $pending method(s) still trying" }
      elseif ($t1 -lt 29.5) { Log "  OK full used the scan time: pick at $t2 s (≥ 29.5; $pending still trying at the pick)" } else { Log "  (nothing connected before the scan time: first connected picked at once)" }
      if ($fin -gt 5) { Bad "full: $fin finalists (max 5)" }
    }
    if ($t1 -lt 29.5 -and $t2 -gt 31) { Bad "pick at $t2 s exceeds the 30 s scan time" } } 
  $d = Disconnect-App $p
  Log "  after disconnect: badge='$($d.Badge)' left=[$($d.Left -join ',')] adapter_up=$($d.Adapter)"
  if ($d.Left.Count -or $d.Adapter) { Bad 'leftovers after disconnect' }
  Copy-Item "$script:AL\app.log" "scan-kind-$k$Tag-app.log" -ErrorAction SilentlyContinue }
Remove-Item "$env:LOCALAPPDATA\RahVPN\settings.txt", "$env:LOCALAPPDATA\RahVPN\methods.txt" -Force -ErrorAction SilentlyContinue
if ($fail) { Log "SCAN KIND TEST FAILED ($fail)"; exit 1 }
Log 'SCAN KIND TEST OK'
