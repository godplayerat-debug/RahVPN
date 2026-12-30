# v0.11.0 Pass 5: the system is left exactly as it was after every way a connection can end (blocking).
# Real app, WireGuard mode (fastest on the runner). Before anything, a snapshot of: all IPv4/IPv6 routes, RahVPN adapters (also
# hidden / PnP), DNS servers of every interface, NRPT rules, WinINet proxy (ProxyEnable/ProxyServer/ProxyOverride/AutoConfigURL/
# AutoDetect), WinHTTP proxy. After each scenario the same snapshot must match, no engine may run, and direct internet + system DNS
# must work. Scenarios: 3 connect/disconnect cycles; failed connect after the TUN came up (the engine is frozen the moment the TUN
# stage starts; since 0.13.0-test2 KeepLast the last method whose own SOCKS test passed is kept as «متصل ولی داده رد نمی‌کند» under the
# watchdog instead of E203 teardown, so this scenario accepts verification-failure cleanup, kept-no-data, or watchdog recovery —
# then disconnects and still requires the clean snapshot); cancel during the race; crash while connected (app killed) + next launch.
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class CW {
  public delegate bool EP(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EP f, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EP f, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  public static string Text(IntPtr h){ var s=new StringBuilder(4096); GetWindowText(h,s,4096); return s.ToString(); }
  public static string Cls(IntPtr h){ var s=new StringBuilder(256); GetClassName(h,s,256); return s.ToString(); }
  public static List<IntPtr> Tops(uint pid){ var r=new List<IntPtr>(); EnumWindows((h,l)=>{uint p; GetWindowThreadProcessId(h,out p); if(p==pid && IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
  public static List<IntPtr> Kids(IntPtr t){ var r=new List<IntPtr>(); EnumChildWindows(t,(h,l)=>{ if(IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
  public static bool Enabled(IntPtr h){ return IsWindowEnabled(h); }
  [DllImport("ntdll.dll")] public static extern int NtSuspendProcess(IntPtr h);
  [DllImport("ntdll.dll")] public static extern int NtResumeProcess(IntPtr h);
}
"@
$log = 'clean-check.log'
function Log($m) { "[{0:HH:mm:ss}] $m" -f (Get-Date) | Tee-Object -Append $log }
function All($procId) { foreach ($t in [CW]::Tops($procId)) { $t; [CW]::Kids($t) } }
function Press($procId, [string[]]$names) {
  foreach ($h in (All $procId)) {
    $txt = [CW]::Text($h); $cls = [CW]::Cls($h)
    if ($cls -match 'BUTTON|Button' -and ($names -contains ($txt -replace '&','')) -and [CW]::Enabled($h)) { [CW]::SendMessage($h, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; return $true }
  }
  return $false
}
function Badge($procId) { foreach ($h in (All $procId)) { $t = [CW]::Text($h); if ($t -like '●*') { return $t } }; '' }
$engines = 'sing-box','aether','psiphon-tunnel-core','rah-outline','ciadpi'
$applog = "$env:LOCALAPPDATA\RahVPN\logs\app.log"
# tests-plus: only this run's lines count (on a used PC app.log holds the user's older sessions; CI starts with none)
$runStart = (Get-Content $applog -ErrorAction SilentlyContinue | Measure-Object -Line).Lines

function Snap {
  $ik = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' -ErrorAction SilentlyContinue
  [pscustomobject]@{
    Routes   = @(Get-NetRoute -ErrorAction SilentlyContinue | Where-Object { $_.DestinationPrefix -notlike 'ff00::/8' -and $_.DestinationPrefix -notlike 'fe80::*' -and $_.DestinationPrefix -notlike '224.0.0.0/4' -and $_.DestinationPrefix -ne '255.255.255.255/32' } |
                 ForEach-Object { "$($_.InterfaceAlias)|$($_.DestinationPrefix)|$($_.NextHop)" } | Sort-Object -Unique)
    Adapters = @(Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'RahVPN*' -or $_.InterfaceDescription -like '*RahVPN*' } | ForEach-Object { "$($_.Name):$($_.Status)" })
    Pnp      = @(Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.FriendlyName -like '*RahVPN*' } | ForEach-Object { $_.FriendlyName })
    Dns      = @(Get-DnsClientServerAddress -ErrorAction SilentlyContinue | Where-Object { $_.ServerAddresses.Count -gt 0 } | ForEach-Object { "$($_.InterfaceAlias)|$($_.AddressFamily)|$($_.ServerAddresses -join ',')" } | Sort-Object -Unique)
    Nrpt     = @(Get-DnsClientNrptRule -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Namespace)|$($_.NameServers -join ',')" })
    Proxy    = "enable=$($ik.ProxyEnable) server=$($ik.ProxyServer) override=$($ik.ProxyOverride) pac=$($ik.AutoConfigURL) autodetect=$($ik.AutoDetect)"
    WinHttp  = ((netsh winhttp show proxy) -join ' ' -replace '\s+', ' ').Trim()
  }
}
function Diff($a, $b) { $d = Compare-Object @($a) @($b); if ($d) { ($d | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join ' ; ' } else { '' } }
$fails = @()
function Check($label) {
  $t0 = Get-Date
  # the app's own cleanup runs right after «قطع»; give it up to 30 s to settle before judging
  for ($k = 0; $k -lt 15; $k++) {
    $s = Snap; $eng = @(Get-Process $engines -ErrorAction SilentlyContinue | ForEach-Object { $_.Name })
    $bad = @()
    $r = Diff $base.Routes $s.Routes; if ($r) { $bad += "routes: $r" }
    if ($s.Adapters.Count) { $bad += "adapter: $($s.Adapters -join ',')" }
    if ($s.Pnp.Count) { $bad += "pnp: $($s.Pnp -join ',')" }
    $r = Diff $base.Dns $s.Dns; if ($r) { $bad += "dns: $r" }
    $r = Diff $base.Nrpt $s.Nrpt; if ($r) { $bad += "nrpt: $r" }
    if ($s.Proxy -ne $base.Proxy) { $bad += "wininet proxy: $($s.Proxy) (was $($base.Proxy))" }
    if ($s.WinHttp -ne $base.WinHttp) { $bad += "winhttp proxy: $($s.WinHttp)" }
    if ($eng.Count) { $bad += "engines: $($eng -join ',')" }
    if ($bad.Count -eq 0) { break }
    Start-Sleep 2
  }
  Clear-DnsClientCache
  $ip = ''; for ($k = 0; $k -lt 5 -and -not $ip; $k++) { $ip = "$(curl.exe -4 -s -m 8 https://icanhazip.com)".Trim(); if (-not $ip) { Start-Sleep 2 } }
  $dns = $null; try { $dns = (Resolve-DnsName www.google.com -Type A -DnsOnly -ErrorAction Stop | Where-Object Type -eq 'A' | Select-Object -First 1).IPAddress } catch { }
  if ($ip -ne $directIp) { $bad += "direct internet: '$ip' (want $directIp)" }
  if (-not $dns) { $bad += "system DNS did not resolve" }
  $ok = $bad.Count -eq 0
  Log "CLEAN $label ok=$ok after $([int]((Get-Date)-$t0).TotalSeconds)s ip=$ip dns=$dns $(if (-not $ok) { '| ' + ($bad -join ' | ') })"
  if (-not $ok) { $script:fails += $label }
}
function Launch {
  Set-Content -Path "$env:LOCALAPPDATA\RahVPN\settings.txt" -Value @('2', '1', '', 'modes=2') -Encoding utf8   # WireGuard
  $p = Start-Process -FilePath .\VPN-Engine-v8.exe -PassThru; Start-Sleep 8
  for ($k = 0; $k -lt 3; $k++) { if (Press $p.Id @('Yes','بله','OK')) { Start-Sleep 2 } }
  return $p
}
function WaitBadge($p, $want, $secs) { $t = Get-Date; while (((Get-Date) - $t).TotalSeconds -lt $secs) { if ((Badge $p.Id) -eq $want) { return $true }; Start-Sleep 2 }; return $false }
function LogMark { (Get-Content $applog -ErrorAction SilentlyContinue | Measure-Object -Line).Lines }
function LogSince($m) { Get-Content $applog -ErrorAction SilentlyContinue | Select-Object -Skip $m }

New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\RahVPN" | Out-Null
Remove-Item "$env:LOCALAPPDATA\RahVPN\split.txt" -Force -ErrorAction SilentlyContinue
Get-Process $engines -ErrorAction SilentlyContinue | Stop-Process -Force
$directIp = "$(curl.exe -4 -s -m 10 https://icanhazip.com)".Trim()
$base = Snap
Log "baseline: direct ip=$directIp routes=$($base.Routes.Count) dns=[$($base.Dns -join ' ; ')] nrpt=$($base.Nrpt.Count) proxy=[$($base.Proxy)] winhttp=[$($base.WinHttp)]"
$connects = 0

# ── 1) three connect / disconnect cycles ──
$p = Launch
for ($c = 1; $c -le 3; $c++) {
  $null = Press $p.Id @('اتصال'); $t = Get-Date
  $on = WaitBadge $p '● متصل' 150
  $tr = if ($on) { ((curl.exe -4 -s -m 10 https://www.cloudflare.com/cdn-cgi/trace) -split "`n" | Select-String 'ip=|warp=') -join ' ' } else { '' }
  Log "cycle $c connected=$on after $([int]((Get-Date)-$t).TotalSeconds)s through tunnel: $tr"
  if ($on) { $connects++ }
  $null = Press $p.Id @('قطع','لغو'); $off = WaitBadge $p '● وصل نیست' 90
  Log "cycle $c disconnected=$off"
  Check "cycle$c-disconnect"
}

# ── 2) failed connect AFTER the TUN came up: freeze the engine the moment the TUN stage starts ──
# Intended outcomes (0.13.0-test2 KeepLast): (a) verification fails (E203/E302/E303) → automatic cleanup → «● وصل نیست»;
# (b) the last method's own SOCKS test had passed → TUN kept as «● متصل ولی داده رد نمی‌کند» (log «TUN می‌ماند» / watchdog E301);
# (c) the watchdog recovers it to «● متصل». In (b)/(c) we press «قطع» ourselves; either way the clean snapshot below must hold.
$m = LogMark
$null = Press $p.Id @('اتصال'); $t = Get-Date; $frozen = $false
while (((Get-Date) - $t).TotalSeconds -lt 150 -and -not $frozen) {
  if (LogSince $m | Select-String 'راه‌اندازی تونل سراسری' -Quiet) {
    Get-Process aether -ErrorAction SilentlyContinue | ForEach-Object { [CW]::NtSuspendProcess($_.Handle) | Out-Null }; $frozen = $true
  } else { Start-Sleep -Milliseconds 150 }
}
$t2 = Get-Date; $path = ''
while (((Get-Date) - $t2).TotalSeconds -lt 120 -and -not $path) {
  $new = LogSince $m; $badge = Badge $p.Id
  if ($badge -eq '● متصل ولی داده رد نمی‌کند' -or ($new | Select-String 'TUN می‌ماند|\[E301\]' -Quiet)) { $path = 'kept-no-data' }
  elseif ($badge -eq '● متصل') { $path = 'connected-or-recovered' }
  elseif (($new | Select-String 'E203|E302|E303' -Quiet) -and $badge -eq '● وصل نیست') { $path = 'verification-failed-cleanup' }
  else { Start-Sleep 2 }
}
$tunSeen = [bool](LogSince $m | Select-String 'آزمون عبور ترافیک سیستم' -Quiet)
Log "failed-connect: engine frozen at TUN stage=$frozen, path=$(if ($path) { $path } else { 'timeout' }) (verification ran=$tunSeen) badge='$(Badge $p.Id)' :: $((LogSince $m | Select-String 'E203|E301|TUN می‌ماند|آزمون عبور' | Select-Object -Last 2) -join ' || ')"
# unfreeze the engine before any teardown so cleanup can never hang on a suspended process
Get-Process aether -ErrorAction SilentlyContinue | ForEach-Object { [CW]::NtResumeProcess($_.Handle) | Out-Null }
if (-not $path) { $fails += 'failed-connect-after-tun-no-outcome' }
if ((Badge $p.Id) -ne '● وصل نیست') {
  Log "  (disconnecting before the clean check; badge='$(Badge $p.Id)')"
  $off = $false
  for ($k = 0; $k -lt 3 -and -not $off; $k++) { $null = Press $p.Id @('قطع','لغو'); $off = WaitBadge $p '● وصل نیست' 30 }
  Log "  disconnected=$off badge='$(Badge $p.Id)'"
  if (-not $off) { $fails += 'failed-connect-after-tun-still-connected' }
}
Check 'failed-connect-after-tun'

# ── 3) cancel during the race ──
$null = Press $p.Id @('اتصال'); Start-Sleep 3; $null = Press $p.Id @('لغو','قطع'); $null = WaitBadge $p '● وصل نیست' 60
Check 'cancel-during-race'

# ── 4) crash while connected (process killed), then the next launch cleans up ──
$null = Press $p.Id @('اتصال'); $on = WaitBadge $p '● متصل' 150; if ($on) { $connects++ }
Log "crash: connected=$on → killing the app"
Stop-Process -Id $p.Id -Force; Start-Sleep 5
$s = Snap; Log "crash: right after kill: adapters=[$($s.Adapters -join ',')] engines=[$((Get-Process $engines -ErrorAction SilentlyContinue | ForEach-Object Name) -join ',')] routes-diff=[$(Diff $base.Routes $s.Routes)]"
$p = Launch; Start-Sleep 20
Check 'crash-then-next-launch'
# ── 5) connected, then the app is closed normally (window closed) ──
$null = Press $p.Id @('اتصال'); $on = WaitBadge $p '● متصل' 150; if ($on) { $connects++ }
Log "exit: connected=$on → closing the window"
$null = $p.CloseMainWindow(); for ($k = 0; $k -lt 15 -and -not $p.HasExited; $k++) { Start-Sleep 2; $p.Refresh() }
Log "exit: app exited=$($p.HasExited)"
if (-not $p.HasExited) { $null = Press $p.Id @('قطع'); Start-Sleep 10; Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
Check 'connected-then-app-closed'

# the app must not have restarted the physical adapter on its own in any scenario (Pass 5: RepairPolicy)
$nic = Get-Content $applog -ErrorAction SilentlyContinue | Select-Object -Skip $runStart | Select-String -Pattern 'راه‌اندازی دوبارهٔ کارت شبکه' 
Log "physical adapter restarts by the app: $(@($nic).Count)"
if (@($nic).Count) { $fails += 'nic-restart' }
Get-Content $applog -ErrorAction SilentlyContinue | Select-Object -Skip $runStart | Set-Content clean-check-app.log -Encoding utf8
Remove-Item "$env:LOCALAPPDATA\RahVPN\settings.txt" -Force -ErrorAction SilentlyContinue   # the GUI test starts from defaults
if ($connects -eq 0) { Log "CLEAN CHECK INCONCLUSIVE: no connection succeeded"; exit 1 }
if ($fails.Count) { Log "CLEAN CHECK FAILED: $($fails -join ', ')"; exit 1 }
Log "CLEAN CHECK OK ($connects connections)"
