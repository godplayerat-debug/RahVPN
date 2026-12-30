# Tests-plus (exit-prefs 0.11.6): the real app in «اتصال مستقیم» with each «راه خروج» option, picked in the real combo like a user:
#   «خودکار (پیشنهادی)» race · «مستقیم (بدون سرور)» direct · «از راه Psiphon (با سرور)» psiphon · «از راه NAT64 (دروازهٔ عمومی)» nat64
# For each: the pick is saved (methods.txt direct.branch); only the branches the option allows are started (app log «اجرای هم‌زمان»);
# the TUN winner («برنده:») is one of them; and the ACTUAL exit through the TUN matches it: direct-pure = the machine's own IP and
# engine mode=direct; direct-psiphon = another IP with psiphon-tunnel-core running; direct-nat64 = another IP, engine mode=nat64.
# NAT64 needs IPv6: without it the option must not connect at all (and never through another branch). Disconnect leaves nothing behind.
# REPROs: tools/appmutants.ps1 builds the app with the option ignored and this test must fail.
param([string]$Exe = '.\VPN-Engine-v8.exe', [string[]]$Branches = @('race', 'direct', 'psiphon', 'nat64'), [string]$Tag = '')
$ErrorActionPreference = 'Continue'
$script:log = "direct-exit-test$Tag.log"
. "$PSScriptRoot/appdrive.ps1"
$ids = @('race', 'direct', 'psiphon', 'nat64')   # Methods.DirectModeBranches order = the combo's items
$allowed = @{ race = @('direct-pure', 'direct-nat64', 'direct-psiphon'); direct = @('direct-pure'); psiphon = @('direct-psiphon'); nat64 = @('direct-nat64') }
# stats endpoint = the rah-outline front of each branch (Engines.cs ports: psiphon SOCKS 10854 is aether's, its rah-outline helper is 10852)
$port = @{ 'direct-pure' = 10856; 'direct-nat64' = 10850; 'direct-psiphon' = 10852 }
$fail = 0
function Bad($m) { Log "  FAIL: $m"; $script:fail++ }
$own = (curl.exe -4 -s -m 12 https://api.ipify.org) -join ''
$has6 = [bool](((curl.exe -6 -s -m 8 https://api6.ipify.org) -join '').Trim())
Log "own IPv4 (no tunnel): $own; IPv6 internet: $has6; exe: $Exe"
if (-not $own) { Bad 'no direct internet before the test' }
foreach ($b in $Branches) {
  $i = [array]::IndexOf($ids, $b); Log "=== «راه خروج» $b (combo item $i)"
  $startWith = if ($b -eq 'race') { 'direct' } else { 'race' }   # the pick must change the saved value
  $p = Start-App $Exe @('5', '1', '', 'modes=2') @("direct.branch=$startWith", 'scan.budget=30', 'scan.kind=quick')  # Direct = 5 (Outline removed)
  $cb = ComboBy $p.Id 'راه خروج'
  if (-not $cb) { Bad 'exit combo next to «راه خروج» not found'; Dump $p.Id; Stop-Process -Id $p.Id -Force; continue }
  $sel = Pick $cb $i; Start-Sleep 1
  $saved = (Get-Content "$env:LOCALAPPDATA\RahVPN\methods.txt" -ErrorAction SilentlyContinue | Where-Object { $_ -like 'direct.branch=*' }) -join ''
  Log "  picked item $sel; methods.txt: $saved"
  if ($sel -ne $i -or $saved -ne "direct.branch=$b") { Bad "the pick was not applied/saved (item $sel, $saved)" }
  Shot "20-direct-$b-picked"
  $mustConnect = $b -ne 'nat64' -or $has6
  $ok = Connect-App $p 240
  Shot "20-direct-$b-$(if ($ok) { 'on' } else { 'off' })"
  $app = AppLog
  $raceLine = $app | Select-String 'اجرای هم‌زمان \d+ روش \(حالت Direct' | Select-Object -Last 1
  $started = @(); if ($raceLine) { $started = @(($raceLine.Line -replace '^.*?\):\s*', '') -split '،\s*' | ForEach-Object { ($_ -replace '\s*\[.*?\]', '' -replace '\s*\(\+.*?\)', '').Trim() } | Where-Object { $_ }) }
  $winner = ($app | Select-String 'برنده: (\S+)' | Select-Object -Last 1 | ForEach-Object { $_.Matches[0].Groups[1].Value })
  Log "  connected=$ok started=[$($started -join ', ')] winner=$winner"
  $extra = @($started | Where-Object { $allowed[$b] -notcontains $_ })
  if ($extra.Count) { Bad "branches outside the option were started: $($extra -join ', ')" }
  if ($b -ne 'race' -and $mustConnect -and ($started -join ',') -ne $allowed[$b][0]) { Bad "expected exactly [$($allowed[$b][0])] started" }
  if ($b -eq 'race' -and ($started -notcontains 'direct-pure' -or $started -notcontains 'direct-psiphon')) { Bad '«خودکار» must race the serverless direct and Psiphon (and NAT64 with IPv6)' }
  if ($winner -and $allowed[$b] -notcontains $winner) { Bad "TUN winner $winner is not allowed by the option" }
  if ($mustConnect -and -not $ok) { Bad 'did not connect'; $app | Select-Object -Last 20 | ForEach-Object { Log "    app: $_" } }
  if (-not $mustConnect) {
    if ($ok -or $winner) { Bad "NAT64 without IPv6 connected anyway (winner=$winner)" } else { Log '  OK no IPv6 → «NAT64» did not connect and used no other branch' } }
  if ($ok) {
    $tr = Trace4; $st = Stats $port[$winner]; $ps = @(Get-Process psiphon-tunnel-core -ErrorAction SilentlyContinue).Count
    Log "  exit through the TUN: ip=$($tr.Ip) loc=$($tr.Loc) | engine $winner :$($port[$winner]) $st | psiphon-tunnel-core=$ps"
    switch ($winner) {
      'direct-pure' { if ($tr.Ip -ne $own -or $st -notmatch '(^| )mode=direct( |$)') { Bad "«مستقیم» exit must be the own IP $own via the direct engine" } else { Log '  OK exit = own IP, engine mode=direct (no server)' } }
      'direct-psiphon' { if (-not $tr.Ip -or $tr.Ip -eq $own -or $ps -lt 1 -or $st -notmatch 'ready=1') { Bad 'Psiphon exit must be another IP with Psiphon running' } else { Log '  OK exit = Psiphon server IP (not own)' } }
      'direct-nat64' { if (-not $tr.Ip -or $tr.Ip -eq $own -or $st -notmatch '(^| )mode=nat64( |$)') { Bad 'NAT64 exit must be the gateway (not own IP), engine mode=nat64' } else { Log '  OK exit = NAT64 gateway, engine mode=nat64' } }
      default { Bad "unknown winner '$winner'" } } }
  $d = Disconnect-App $p
  Log "  after disconnect: badge='$($d.Badge)' left=[$($d.Left -join ',')] adapter_up=$($d.Adapter)"
  if ($d.Left.Count -or $d.Adapter) { Bad 'leftovers after disconnect' }
  Copy-Item "$script:AL\app.log" "direct-exit-$b$Tag-app.log" -ErrorAction SilentlyContinue }
Remove-Item "$env:LOCALAPPDATA\RahVPN\settings.txt", "$env:LOCALAPPDATA\RahVPN\methods.txt" -Force -ErrorAction SilentlyContinue
if ($fail) { Log "DIRECT EXIT TEST FAILED ($fail)"; exit 1 }
Log 'DIRECT EXIT TEST OK'
