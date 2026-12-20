# RahVPN 0.12.0 — hybrid mode ("حالت ترکیبی") end-to-end test on the Windows x64 runner, with the real engines:
# rah-outline.exe -mode hybrid + real ciadpi.exe (ByeDPI) + the real sing-box TUN with the app-generated config (sb-hybrid.json).
#   Phase A (informational): real WARP = two aether engines (WireGuard + MASQUE), as the app starts them.
#   Phase B (hard): WARP stand-in = a second rah-outline (plain DNS-only SOCKS, copied as hybrid-standin\aether.exe so the
#   TUN config sends its own traffic direct, like aether, and the firewall can block it alone) so the run does not depend on
#   WARP reaching Cloudflare from the runner. Checks: every route warm before READY; the per-connection race and its winner; per-service
#   memory (eTLD+1); Google hosts only on the Google route (sing-box route rule + engine); Direct blocked by the firewall →
#   WARP at once, a remembered Direct is raced again; the app's TUN verification accepts the hybrid tunnel (and the
#   pre-0.12 judgement would give a false E203); disconnect (the app's Ctrl+C) clears the memory, a new session races again.
# Tests-plus B9 (0.11.6 exit-prefs): sanctioned Google services (Play, Firebase, Gemini, SDK downloads) with WARP down fail on WARP —
# never the Google route or Direct — through the main listener, the Google listener and the real TUN; WARP up = they go out on WARP.
# -Engine <rah-outline.exe> runs the hybrid engine from another build (tools/appmutants.ps1 REPROs); -OnlySanctioned = B1 + B7 TUN + B9.
param([string]$Engine = '', [switch]$OnlySanctioned)
$ErrorActionPreference = 'Continue'
$E = (Resolve-Path engines).Path
$RO = if ($Engine) { (Resolve-Path $Engine).Path } else { "$E\rah-outline.exe" }
$full = -not $OnlySanctioned
$log = 'hybrid-test.log'
$script:fail = 0
function Log($m) { "[{0:HH:mm:ss}] $m" -f (Get-Date) | Tee-Object -Append $log }
function Bad($m) { Log "FAIL: $m"; $script:fail++ }
function Stats([int]$port = 10860) {
  try {
    $c = New-Object Net.Sockets.TcpClient('127.0.0.1', $port); $s = $c.GetStream(); $s.ReadTimeout = 3000
    $s.Write([byte[]](5, 1, 0), 0, 3); $b = New-Object byte[] 512; [void]$s.Read($b, 0, 2)
    $h = [Text.Encoding]::ASCII.GetBytes('rah-stats.invalid')
    $req = [byte[]](@(5, 1, 0, 3, $h.Length) + $h + @(0, 1)); $s.Write($req, 0, $req.Length)
    $ms = New-Object IO.MemoryStream
    while (($n = $s.Read($b, 0, 512)) -gt 0) { $ms.Write($b, 0, $n) }
    $c.Close(); $all = $ms.ToArray()
    if ($all.Length -gt 10) { return [Text.Encoding]::ASCII.GetString($all, 10, $all.Length - 10).Trim() }
  } catch { }
  return ''
}
function F([string]$st, [string]$k) { $m = [regex]::Match($st, "(^| )$k=(\d+)"); if ($m.Success) { return [int64]$m.Groups[2].Value } return -1 }
function W([string]$st, [string]$k) { $m = [regex]::Match($st, "wins=.*?$k" + ':(\d+)'); if ($m.Success) { return [int64]$m.Groups[1].Value } return -1 }
# the measurement of a new service runs on its own, after the user's request was served: wait for it (races counter)
function WaitRaces([int64]$above) {
  for ($i = 0; $i -lt 60; $i++) { $st = Stats; if ((F $st 'races') -gt $above) { return $st }; Start-Sleep -Milliseconds 250 }
  return (Stats)
}
function Code([string]$url, [string]$proxy) {
  $a = @('-s', '-m', '25', '-o', 'NUL', '-w', '%{http_code}')
  if ($proxy) { $a += @('--proxy', $proxy) }
  return ((& curl.exe @a $url) -join '')
}
# the engine runs in its own console (cmd), like the app's CreateNoWindow engines, so the app's --ctrlc reaches only it
function Start-Hybrid([string]$name, [string]$warp) {
  Remove-Item "$name.log" -ErrorAction SilentlyContinue
  $a = "-mode hybrid -listen 127.0.0.1:10860 -google-listen 127.0.0.1:10862 -warp $warp -cache `"$PWD\hybrid-id\strategy`" -find-timeout 90s -direct-strategy auto -ciadpi `"$E\ciadpi.exe`""
  New-Item -ItemType Directory hybrid-id -Force | Out-Null
  $c = Start-Process cmd.exe -ArgumentList "/c `"`"$RO`" $a > `"$PWD\$name.log`" 2>&1`"" -WindowStyle Hidden -PassThru
  Start-Sleep 1
  return (Get-CimInstance Win32_Process -Filter "ParentProcessId=$($c.Id) AND Name='rah-outline.exe'" | Select-Object -First 1).ProcessId
}
function Wait-Ready([string]$name, [int]$sec) {
  for ($i = 0; $i -lt $sec; $i++) {
    Start-Sleep 1
    if (Select-String -Path "$name.log" -Pattern 'RAH_READY' -Quiet) { return $true }
    if (Select-String -Path "$name.log" -Pattern 'RAH_NO_STRATEGY' -Quiet) { return $false }
  }
  return $false
}
function Tail([string]$name, [int]$n = 14) { Get-Content "$name.log" -ErrorAction SilentlyContinue | Where-Object { $_ -notmatch 'ciadpi: ' } | Select-Object -Last $n | ForEach-Object { Log "    $_" } }
function CtrlC([int]$enginePid) { $h = Start-Process .\VPN-Engine-v8.exe -ArgumentList "--ctrlc $enginePid" -PassThru -WindowStyle Hidden; $h.WaitForExit(6000) | Out-Null }
function Stop-Engines { Get-Process rah-outline, ciadpi, aether -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep 1 }


function B9([bool]$tun) {
  $hosts = @('play.googleapis.com', 'firebaseinstallations.googleapis.com', 'generativelanguage.googleapis.com', 'dl.google.com')
  $prof9 = Get-NetFirewallProfile | Select-Object Name, Enabled, DefaultOutboundAction
  Set-NetFirewallProfile -All -Enabled True -DefaultOutboundAction Allow
  New-NetFirewallRule -DisplayName 'rah-hybrid-test-block-warp9' -Direction Outbound -Program $standin -Action Block | Out-Null
  Start-Sleep 2
  $paths = @(, @('main listener', 'socks5h://127.0.0.1:10860')) + @(, @('Google listener', 'socks5h://127.0.0.1:10862'))
  if ($tun) { $paths += , @('TUN (sing-box rule)', $null) }
  # The wins counters are engine-wide and the TUN is up for the whole of B9, so a background connection of the machine (CI field run
  # 50445044141: the runner agent's githubapp.com went through the TUN → race → direct+1 during the dl.google.com check) can move
  # them. The request's own verdict (http 000 + fxfail+1) is never retried; only a wins change is re-measured, up to 3 times — a
  # sanctioned host that really leaks to Google/Direct/WARP leaks on every attempt (and gets an answer, so http ≠ 000 fails at once).
  foreach ($pa in $paths) { foreach ($h in $hosts) {
    $ok = $false; $hard = $false
    for ($try = 1; $try -le 3 -and -not $ok -and -not $hard; $try++) {
      if (-not $pa[1]) { Clear-DnsClientCache }
      $s0 = Stats; $c = Code "https://$h/" $pa[1]; Start-Sleep -Milliseconds 300; $s1 = Stats
      $fx = (F $s1 'fxfail') - (F $s0 'fxfail'); $dG = (W $s1 'google') - (W $s0 'google'); $dD = (W $s1 'direct') - (W $s0 'direct'); $dW = (W $s1 'warp') - (W $s0 'warp')
      Log "B9 WARP down, $h via $($pa[0]) (try $try): http=$c fxfail+$fx wins google+$dG direct+$dD warp+$dW"
      if ($c -ne '000' -or $fx -lt 1) { $hard = $true }
      elseif ($dG -eq 0 -and $dD -eq 0 -and $dW -eq 0) { $ok = $true }
      else { Log "    wins moved during the request — other connections in that window (engine log):"; Tail 'hybrid-b' 6 } }
    if (-not $ok) { Bad "B9 $h via $($pa[0]) with WARP down must fail on WARP only (no Google route, no Direct)" }
    else { Log "OK B9 $h via $($pa[0]): WARP down → closed, no other route" } } }
  Get-NetFirewallRule -DisplayName 'rah-hybrid-test-block-warp9' | Remove-NetFirewallRule
  foreach ($q in $prof9) { Set-NetFirewallProfile -Name $q.Name -Enabled $q.Enabled -DefaultOutboundAction $q.DefaultOutboundAction }
  Start-Sleep 2
  # control: with WARP up the same kind of request goes out on WARP (the failures above were the WARP-only rule, not a dead host)
  $s0 = Stats; $c = Code 'https://play.googleapis.com/' 'socks5h://127.0.0.1:10860'; $s1 = Stats
  Log "B9 control WARP up: play.googleapis.com http=$c wins warp+$((W $s1 'warp') - (W $s0 'warp')) fx+$((F $s1 'fx') - (F $s0 'fx'))"
  if ($c -eq '000' -or (W $s1 'warp') -le (W $s0 'warp')) { Bad 'B9 control: with WARP up a sanctioned host must go out on WARP' } else { Log 'OK B9 control: WARP up → sanctioned host on WARP' }
}
Stop-Engines
Log "rah-outline: $(& "$RO" -version)"

if ($full) {
# ───────── Phase A (informational): real WARP engines, exactly the app's arguments ─────────
New-Item -ItemType Directory hybrid-id\wg, hybrid-id\masque -Force | Out-Null
$aw = Start-Process "$E\aether.exe" -ArgumentList "--wg --bind 127.0.0.1:10864 --scan turbo -4 --quick-reconnect --fragment --config `"$PWD\hybrid-id\wg\aether.toml`" --masque-config `"$PWD\hybrid-id\wg\aether-masque.toml`"" -PassThru -WindowStyle Hidden -RedirectStandardOutput hybrid-aether-wg.log -RedirectStandardError hybrid-aether-wg.err.log
$am = Start-Process "$E\aether.exe" -ArgumentList "--masque --h2 --bind 127.0.0.1:10866 --scan turbo -4 --quick-reconnect --fragment --config `"$PWD\hybrid-id\masque\aether.toml`" --masque-config `"$PWD\hybrid-id\masque\aether-masque.toml`"" -PassThru -WindowStyle Hidden -RedirectStandardOutput hybrid-aether-masque.log -RedirectStandardError hybrid-aether-masque.err.log
$ep = Start-Hybrid 'hybrid-real' '127.0.0.1:10864,127.0.0.1:10866'
$r = Wait-Ready 'hybrid-real' 140
$st = Stats
Log "A) real WARP engines: ready=$r stats: $st"
if ($r) {
  Log "A) wikipedia via hybrid: $(Code https://www.wikipedia.org/ 'socks5h://127.0.0.1:10860') bbc: $(Code https://www.bbc.com/ 'socks5h://127.0.0.1:10860') youtube: $(Code https://www.youtube.com/ 'socks5h://127.0.0.1:10860')"
  Log "A) stats after: $(Stats)"
  Log "A) real WARP warm on this runner: $(if ((F $st 'warp') -eq 1) { 'yes' } else { 'no (runner cannot reach WARP; Phase B uses a stand-in)' })"
}
Tail 'hybrid-real' 12
Stop-Process -Id $aw.Id, $am.Id -Force -ErrorAction SilentlyContinue
Stop-Engines

}
# ───────── Phase B (hard) ─────────
New-Item -ItemType Directory hybrid-standin -Force | Out-Null
Copy-Item "$E\rah-outline.exe" hybrid-standin\aether.exe -Force
$standin = (Resolve-Path hybrid-standin\aether.exe).Path
$sw = Start-Process $standin -ArgumentList '-mode direct -direct-strategy dns -listen 127.0.0.1:10868 -test www.bbc.com -find-timeout 40s' -PassThru -WindowStyle Hidden -RedirectStandardOutput hybrid-warp-standin.log -RedirectStandardError hybrid-warp-standin.err.log
for ($i = 0; $i -lt 45 -and -not (Select-String -Path hybrid-warp-standin.log -Pattern RAH_READY -Quiet); $i++) { Start-Sleep 1 }
$ep = Start-Hybrid 'hybrid-b' '127.0.0.1:10868'
if (-not (Wait-Ready 'hybrid-b' 100)) { Bad 'B1 hybrid engine not ready'; Tail 'hybrid-b' 30; Stop-Engines; exit 1 }
$st = Stats; Log "B1 READY stats: $st"
if ((F $st 'direct') -ne 1 -or (F $st 'warp') -ne 1 -or (F $st 'google') -lt 1) { Bad "B1 every route must be warm before READY (direct=1 warp=1 google>0): $st" } else { Log 'OK B1 all routes warm at READY (Direct, WARP, clean Google IPs)' }

if ($full) {
# B2 race + winner remembered for the service. WARP is blocked for this one request so the winner is known (Direct): B6b
# later needs a service whose remembered route is Direct. B2a: a race with both routes open.
$prof = Get-NetFirewallProfile | Select-Object Name, Enabled, DefaultOutboundAction
Log "firewall profiles: $(($prof | ForEach-Object { "$($_.Name)=$($_.Enabled)/$($_.DefaultOutboundAction)" }) -join ' ')"
Set-NetFirewallProfile -All -Enabled True -DefaultOutboundAction Allow
$c = Code https://www.mozilla.org/ 'socks5h://127.0.0.1:10860'; $s0 = WaitRaces 0
Log "B2a mozilla.org (both routes open): $c | $s0"
if (-not ($c -match '^[23]') -or (F $s0 'races') -lt 1) { Bad 'B2a race with both routes' } else { Log 'OK B2a race with both routes open' }
New-NetFirewallRule -DisplayName 'rah-hybrid-test-block-warp' -Direction Outbound -Program $standin -Action Block | Out-Null
Start-Sleep 2
$c = Code https://www.wikipedia.org/ 'socks5h://127.0.0.1:10860'; $s1 = WaitRaces (F $s0 'races')
Get-NetFirewallRule -DisplayName 'rah-hybrid-test-block-warp' | Remove-NetFirewallRule
Log "B2 wikipedia.org (WARP blocked for this request): $c | $s1"
if (-not ($c -match '^[23]') -or (F $s1 'races') -le (F $s0 'races') -or (F $s1 'mem') -lt 2 -or (W $s1 'direct') -le (W $s0 'direct')) { Bad 'B2 first connection to a service: served at once (Direct, WARP blocked), measured, winner (Direct) remembered' } else { Log 'OK B2 served at once + measurement remembered Direct' }
# B3 same service (eTLD+1), no new race
$c = Code https://en.wikipedia.org/wiki/Main_Page 'socks5h://127.0.0.1:10860'; $s2 = Stats
Log "B3 en.wikipedia.org: $c | $s2"
if (-not ($c -match '^[23]') -or (F $s2 'races') -ne (F $s1 'races') -or (F $s2 'remembered') -le (F $s1 'remembered') -or (W $s2 'direct') -le (W $s1 'direct')) { Bad 'B3 same service must reuse the remembered route without a race' } else { Log 'OK B3 per-service memory (eTLD+1) reused, no race' }
# B4 Google host on the main listener (IP + SNI from curl's own DNS) → Google route, never raced
$c = Code https://www.youtube.com/ 'socks5://127.0.0.1:10860'; $s3 = Stats
Log "B4 youtube (main listener): $c | $s3"
if (-not ($c -match '^[23]') -or (W $s3 'google') -le (W $s2 'google') -or (F $s3 'races') -ne (F $s2 'races')) { Bad 'B4 youtube must take the Google route without a race' } else { Log 'OK B4 Google host → Google route (engine classification)' }
# B5 the Google listener (where sing-box sends Google domains)
$c = Code https://www.google.com/generate_204 'socks5h://127.0.0.1:10862'; $s4 = Stats
Log "B5 google listener: $c | $s4"
if ($c -ne '204' -or (F $s4 'gl') -lt 1) { Bad 'B5 Google listener' } else { Log 'OK B5 Google listener → Google route' }
# B5c 0.12.0-test Cloudflare route: once the background scan has a clean Cloudflare IP, a Cloudflare-hosted site (www.cloudflare.com,
# 104.16.x) is served on the edge route (cfc), not raced. No clean IP on this runner within 60 s → informational only.
$cfReady = $false
for ($i = 0; $i -lt 60 -and -not $cfReady; $i++) { $cfReady = [bool](Select-String -Path hybrid-b.log -Pattern 'clean Cloudflare IP\(s\)' -Quiet); if (-not $cfReady) { Start-Sleep 1 } }
$script:cfReady = $cfReady
if ($cfReady) {
  Log "B5c $((Select-String -Path hybrid-b.log -Pattern 'clean Cloudflare IP\(s\)' | Select-Object -Last 1).Line)"
  $q0 = Stats; $c = Code https://www.cloudflare.com/cdn-cgi/trace 'socks5h://127.0.0.1:10860'; $q1 = Stats
  Log "B5c www.cloudflare.com: $c | $q1"
  if (-not ($c -match '^[23]') -or (F $q1 'cfc') -le (F $q0 'cfc') -or (F $q1 'races') -ne (F $q0 'races')) { Bad 'B5c a Cloudflare-hosted site must take the Cloudflare route (edge, WARP on failure), not the race' }
  else { Log "OK B5c Cloudflare-hosted site → Cloudflare route (edge wins +$((W $q1 'cloudflare') - (W $q0 'cloudflare')), WARP +$((F $q1 'cfwarp') - (F $q0 'cfwarp')))" }
} else { Log 'B5c (informational) no clean Cloudflare IP on this runner within 60 s; Cloudflare-hosted sites use the normal race'; Tail 'hybrid-b' 6 }

# B6 Direct blocked (firewall blocks ciadpi.exe) → a new service is served on WARP at once; remembered Direct raced again; Google never falls to WARP
New-NetFirewallRule -DisplayName 'rah-hybrid-test-block-direct' -Direction Outbound -Program "$E\ciadpi.exe" -Action Block | Out-Null
Start-Sleep 2
$t0 = [Diagnostics.Stopwatch]::StartNew(); $c = Code https://www.bbc.com/ 'socks5h://127.0.0.1:10860'; $ms = $t0.ElapsedMilliseconds; $s5 = Stats
Log "B6 bbc.com with Direct blocked: $c in $ms ms | $s5"
if (-not ($c -match '^[23]') -or (W $s5 'warp') -le (W $s4 'warp')) { Bad 'B6 a new service with Direct blocked must be served by WARP' } else { Log "OK B6 Direct blocked → WARP won ($ms ms)" }
$c = Code https://www.wikipedia.org/ 'socks5h://127.0.0.1:10860'; $s6 = Stats
Log "B6b wikipedia (remembered Direct, now blocked): $c | $s6"
if (-not ($c -match '^[23]') -or (F $s6 'reraced') -lt 1) { Bad 'B6b a remembered route that died must be raced again once' } else { Log 'OK B6b remembered Direct died → raced again, WARP serves it' }
$c = Code https://www.google.com/ 'socks5h://127.0.0.1:10860'; $s7 = Stats
Log "B6c google with Direct blocked: $c | $s7"
if ((W $s7 'warp') -ne (W $s6 'warp')) { Bad 'B6c a Google host went through WARP' } else { Log 'OK B6c Google never falls back to WARP' }
if ($script:cfReady) {
  # B6d the edge route needs ByeDPI (blocked now): the Cloudflare-hosted site moves to WARP, never Direct
  $c = Code https://www.cloudflare.com/cdn-cgi/trace 'socks5h://127.0.0.1:10860'; $s7b = Stats
  Log "B6d www.cloudflare.com with ByeDPI blocked: $c | $s7b"
  if (-not ($c -match '^[23]') -or (F $s7b 'cfwarp') -le (F $s7 'cfwarp') -or (W $s7b 'direct') -ne (W $s7 'direct')) { Bad 'B6d Cloudflare edge down must fall back to WARP (not Direct)' } else { Log 'OK B6d Cloudflare edge down → WARP' }
}
Get-NetFirewallRule -DisplayName 'rah-hybrid-test-block-direct' | Remove-NetFirewallRule
foreach ($p in $prof) { Set-NetFirewallProfile -Name $p.Name -Enabled $p.Enabled -DefaultOutboundAction $p.DefaultOutboundAction }

}
# B7 the real sing-box TUN with the app's hybrid config
dotnet build tools/tunverify/tunverify.csproj -c Release --configfile NuGet.Config -o hybrid-tunverify-bin 2>&1 | Out-File hybrid-tunverify-build.log
# 0.12.0-e203b: the app's config sends only OUR engines folder around the TUN (full path). The WARP stand-in plays aether.exe from
# hybrid-standin\ (and -Engine may point $RO elsewhere), so the test adds their real paths the same way the app adds its engines folder.
$hj = Get-Content sb-hybrid.json -Raw
$extra = (@($standin, $RO) | ForEach-Object { '"' + ('(?i)^' + ($_ -replace '([\\.+*?()|\[\]{}^$])', '\$1') + '$').Replace('\', '\\') + '", ' }) -join ''
$hj.Replace('"process_path_regex": [', '"process_path_regex": [' + $extra) | Set-Content sb-hybrid-b7.json -Encoding utf8
$sb = Start-Process "$E\sing-box.exe" -ArgumentList 'run', '-c', 'sb-hybrid-b7.json' -PassThru -NoNewWindow -RedirectStandardError hybrid-singbox.log -RedirectStandardOutput hybrid-singbox.out.log
$up = $false
for ($i = 0; $i -lt 40 -and -not $up; $i++) { Start-Sleep 0.5; $up = [bool](Get-NetAdapter -Name RahVPN -ErrorAction SilentlyContinue | Where-Object Status -eq 'Up') }
Log "B7 TUN up=$up"
if (-not $up) { Bad 'B7 TUN did not come up'; Get-Content hybrid-singbox.log -Tail 10 | ForEach-Object { Log "    $_" } }
else {
  Start-Sleep 2; Clear-DnsClientCache
  $s8 = Stats
  $g = Code https://www.google.com/generate_204 $null; $s9 = Stats
  Log "B7 google through the TUN (no proxy): $g | $s9"
  if ($g -ne '204' -or (F $s9 'gl') -le (F $s8 'gl')) { Bad 'B7 sing-box must route Google domains to the Google listener' } else { Log 'OK B7 sing-box route rule: Google domain → Google route' }
  $t = (curl.exe -4 -s -m 20 "http://www.cloudflare.com/cdn-cgi/trace") -join ' '; $s10 = Stats
  Log "B7 trace through the TUN: $(([regex]'ip=\S+|loc=\S+|warp=\S+').Matches($t) -join ' ') | conns $(F $s9 'conns') -> $(F $s10 'conns')"
  if (-not ($t -match 'ip=') -or (F $s10 'conns') -le (F $s9 'conns')) { Bad 'B7 other sites must go through the hybrid race engine' } else { Log 'OK B7 other sites → race engine' }
  $o = & .\hybrid-tunverify-bin\tunverify.exe hybrid 55 2>&1; $rc = $LASTEXITCODE; Log "B7 tunverify hybrid -> rc=$rc $o"
  if ($rc -ne 0) { Bad 'B7 the app TUN verification rejected the working hybrid tunnel (false E203)' } else { Log 'OK B7 TUN verification accepts the hybrid tunnel (no false E203)' }
  $o = & .\hybrid-tunverify-bin\tunverify.exe hybrid-as-warp 20 2>&1; $rc = $LASTEXITCODE; Log "B7 tunverify hybrid-as-warp (pre-0.12 judgement) -> rc=$rc $o"
  if ($rc -eq 0) { Log '  (informational: the WARP judgement happened to accept this time)' } else { Log '  REPRO OK: judged like a WARP tunnel, the same working tunnel gets a false E203' }
}
B9 $up   # tests-plus: sanctioned Google with WARP down (listeners + TUN), then WARP up control
Stop-Process -Id $sb.Id -ErrorAction SilentlyContinue; Start-Sleep 3; if (-not $sb.HasExited) { Stop-Process -Id $sb.Id -Force -ErrorAction SilentlyContinue }

if ($full) {
# B8 disconnect = the app's Ctrl+C: memory cleared; a new session starts empty and races again
$before = Stats; Log "B8 before disconnect: $before"
CtrlC $ep
for ($i = 0; $i -lt 10 -and (Get-Process -Id $ep -ErrorAction SilentlyContinue); $i++) { Start-Sleep 1 }
$cl = Select-String -Path hybrid-b.log -Pattern 'per-service memory cleared \((\d+) service' | Select-Object -Last 1
Log "B8 engine log: $($cl.Line)"
if (-not $cl -or [int]$cl.Matches[0].Groups[1].Value -lt 3) { Bad 'B8 disconnect must clear the per-service memory' } else { Log 'OK B8 disconnect cleared the memory' }
Get-Process ciadpi -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1
$ep = Start-Hybrid 'hybrid-b2' '127.0.0.1:10868'
if (-not (Wait-Ready 'hybrid-b2' 100)) { Bad 'B8 second session not ready'; Tail 'hybrid-b2' }
else {
  $n0 = Stats; $c = Code https://en.wikipedia.org/ 'socks5h://127.0.0.1:10860'; $n1 = WaitRaces 0
  Log "B8 new session: $n0 → $c → $n1"
  if ((F $n0 'mem') -ne 0 -or (F $n1 'races') -ne 1) { Bad 'B8 a new session must start with an empty memory and race again' } else { Log 'OK B8 new session: empty memory, fresh race' }
}
}
Tail 'hybrid-b' 25
Stop-Process -Id $sw.Id -Force -ErrorAction SilentlyContinue
Stop-Engines
if ($script:fail -gt 0) { Log "HYBRID TEST FAILED ($script:fail)"; exit 1 }
Log 'HYBRID TEST OK'
