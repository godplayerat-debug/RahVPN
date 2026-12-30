# GUI test: launch the real app, press «اتصال» with real Win32 clicks, screenshots + log.
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class W {
  public delegate bool EP(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EP f, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EP f, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  public static string Text(IntPtr h){ var s=new StringBuilder(4096); GetWindowText(h,s,4096); return s.ToString(); }
  public static string Cls(IntPtr h){ var s=new StringBuilder(256); GetClassName(h,s,256); return s.ToString(); }
  public static List<IntPtr> Tops(uint pid){ var r=new List<IntPtr>(); EnumWindows((h,l)=>{uint p; GetWindowThreadProcessId(h,out p); if(p==pid && IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
  public static List<IntPtr> Kids(IntPtr t){ var r=new List<IntPtr>(); EnumChildWindows(t,(h,l)=>{ if(IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
  public static bool Enabled(IntPtr h){ return IsWindowEnabled(h); }
  [DllImport("ntdll.dll")] public static extern int NtSuspendProcess(IntPtr h);
}
"@
New-Item -ItemType Directory shots -Force | Out-Null
$log = 'gui-test.log'
function Log($m) { "[{0:HH:mm:ss}] $m" -f (Get-Date) | Tee-Object -Append $log }
function Shot($n) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
  $bmp.Save("shots\$n.png"); $g.Dispose(); $bmp.Dispose(); Log "shot $n"
}
function All($procId) { foreach ($t in [W]::Tops($procId)) { $t; [W]::Kids($t) } }
function Press($procId, [string[]]$names) {
  foreach ($h in (All $procId)) {
    $txt = [W]::Text($h); $cls = [W]::Cls($h)
    if ($cls -match 'BUTTON|Button' -and ($names -contains ($txt -replace '&','')) -and [W]::Enabled($h)) {
      [W]::SendMessage($h, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null   # BM_CLICK
      Log "PRESSED '$txt'"; return $true }
  }
  return $false
}
function Dump($procId) { foreach ($h in (All $procId)) { $t = [W]::Text($h); if ($t) { Log ("  [{0}] {1}" -f ([W]::Cls($h) -replace 'WindowsForms10\.','' -replace '\..*',''), ($t -replace "`r?`n",' | ').Substring(0,[Math]::Min(600,$t.Length))) } } }
function Badge($procId) { foreach ($h in (All $procId)) { $t = [W]::Text($h); if ($t -like '●*') { return $t } }; '' }
# 2026-12-29 owner (item 1): «متصل» shows at TUN up while the data check still runs behind it → the steady-state break tests wait until it ended
function Checking($procId) { foreach ($h in (All $procId)) { if ([W]::Text($h) -like '*آزمون عبور داده در پس‌زمینه*') { return $true } }; $false }
# REPRO test9 CI: after the last mode (Direct) the script finished but the step hung to its 20-min timeout —
# a leftover engine (xray from the new Ghostunnel branch) inherited the step's stdout pipe, so pwsh exit
# never closed it. Kill every engine the app can spawn, then exit explicitly.
function KillEngines { Get-Process aether, sing-box, rah-outline, ciadpi, psiphon-tunnel-core, xray, tor, lyrebird, warpscout -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue }

# --- Psiphon smoke (US runner) ---
foreach ($c in @(@{n='psiphon-only';a='--psiphon-only';port=10917}, @{n='warp-psiphon';a="--masque --h2 --psiphon --psiphon-bind 127.0.0.1:10916";port=10916}, @{n='psiphon-DE';a='--psiphon-only --psiphon-region DE';port=10918}, @{n='psiphon-JP';a='--psiphon-only --psiphon-region JP';port=10919})) {
  $d = "$env:TEMP\ps-$($c.n)"; New-Item -ItemType Directory -Force $d | Out-Null
  $bind = if ($c.n -eq 'warp-psiphon') { 10926 } else { $c.port }
  $args2 = "$($c.a) --psiphon-bin `"$PWD\engines\psiphon-tunnel-core.exe`" --psiphon-dir `"$d\psiphon`" --bind 127.0.0.1:$bind --scan turbo -4 --config `"$d\aether.toml`" --masque-config `"$d\aether-masque.toml`""
  $pp = Start-Process -FilePath .\engines\aether.exe -ArgumentList $args2 -PassThru -NoNewWindow -RedirectStandardError "$env:TEMP\ps-$($c.n).err" -RedirectStandardOutput "$env:TEMP\ps-$($c.n).out"
  $res = ''; $t0 = Get-Date
  while (((Get-Date) - $t0).TotalSeconds -lt 90 -and -not $pp.HasExited) { Start-Sleep 3; $res = curl.exe -s -m 8 --socks5-hostname 127.0.0.1:$($c.port) http://www.cloudflare.com/cdn-cgi/trace; if ($res -match 'loc=') { break } }
  Log "PSIPHON-SMOKE $($c.n) after $([int]((Get-Date)-$t0).TotalSeconds)s exited=$($pp.HasExited): $(($res -split "`n" | Select-String 'ip=|loc=|warp=') -join ' ')"
  if ($pp.HasExited -or -not ($res -match 'loc=')) { Log "  err tail: $((Get-Content "$env:TEMP\ps-$($c.n).err","$env:TEMP\ps-$($c.n).out" -ErrorAction SilentlyContinue | Select-Object -Last 6) -join ' | ')" }
  try { $pp.Kill() } catch {}
}
$directIp = (curl.exe -4 -s -m 10 https://icanhazip.com).Trim()
Log "direct ip before connect: $directIp"
New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\RahVPN" | Out-Null
Set-Content -Path "$env:LOCALAPPDATA\RahVPN\split.txt" -Value @("mode=bypass", "dom:icanhazip.com") -Encoding utf8
$p = Start-Process -FilePath .\VPN-Engine-v8.exe -PassThru
Start-Sleep 8; Shot '01-opened'; Dump $p.Id
for ($k=0; $k -lt 5; $k++) { if (Press $p.Id @('Yes','بله','OK')) { Start-Sleep 2 } }
Shot '02-consent-accepted'
$t0 = Get-Date
# اگر اتصال خودکار شروع نشده، خودمان دکمه را می‌زنیم
Start-Sleep 3
if (-not (Press $p.Id @('اتصال'))) { Log "connect button not pressed (maybe auto-connect already running)" }
$connected = $false
for ($i = 1; $i -le 44; $i++) {
  Start-Sleep 5
  $null = Press $p.Id @('Yes','OK')
  $b = Badge $p.Id
  Log "t+$([int]((Get-Date)-$t0).TotalSeconds)s badge='$b'"
  if ($i % 4 -eq 0) { Shot ("03-progress-{0:d2}" -f $i) }
  if ($b -like '*متصل*') { $connected = $true; break }
}
Start-Sleep 3; Shot '04-result'; Dump $p.Id
Log "CONNECTED=$connected after $([int]((Get-Date)-$t0).TotalSeconds)s"
if ($connected) {
  $tr = curl.exe -s -m 15 https://www.cloudflare.com/cdn-cgi/trace | Select-String '^(ip|colo|loc|warp)='
  Log "system-wide trace (no proxy, through TUN): $($tr -join ' ')"
  Log "leak check ipv4: $(curl.exe -4 -s -m 10 https://api.ipify.org)  ipv6: $(curl.exe -6 -s -m 10 https://api6.ipify.org)  any: $(curl.exe -s -m 10 https://api64.ipify.org)"
  $splitIp = (curl.exe -4 -s -m 10 https://icanhazip.com).Trim(); $tunIp = (curl.exe -4 -s -m 10 https://api.ipify.org).Trim()
  Log "split test: icanhazip.com (bypass) = $splitIp, direct = $directIp, tunnel = $tunIp, SPLIT_OK=$($splitIp -eq $directIp -and $tunIp -ne $directIp)"
  Log "dns leak check: $((Resolve-DnsName whoami.akamai.net -Type A -ErrorAction SilentlyContinue | Select-Object -First 1).IPAddress)"
  $null = Press $p.Id @('سنجش وضعیت')
  Start-Sleep 20; Shot '05-after-check'; Dump $p.Id
  $applog = "$env:LOCALAPPDATA\RahVPN\logs\app.log"
  # --- v0.10.6 (no auto-reconnect): تونلی که داده رد نمی‌کند (موتور فریز شده) → نگهبان فقط در لاگ می‌گوید؛ مسابقهٔ خودکار نباید شروع شود ---
  Get-Process aether -ErrorAction SilentlyContinue | ForEach-Object { [W]::NtSuspendProcess($_.Handle) | Out-Null; Log "suspended aether pid=$($_.Id)" }
  $t2 = Get-Date; $mark0 = (Get-Content $applog -ErrorAction SilentlyContinue | Measure-Object -Line).Lines; $sawDead = $false
  while (((Get-Date) - $t2).TotalSeconds -lt 90) {
    Start-Sleep 5
    $new0 = Get-Content $applog -ErrorAction SilentlyContinue | Select-Object -Skip $mark0
    if (-not $sawDead -and ($new0 | Select-String -Pattern 'E301' -Quiet)) { $sawDead = $true; Log "watchdog noted dead tunnel after $([int]((Get-Date)-$t2).TotalSeconds)s"; Shot '05b-watchdog' }
    if ($sawDead -and ((Get-Date) - $t2).TotalSeconds -gt 60) { break }
  }
  $new0 = Get-Content $applog -ErrorAction SilentlyContinue | Select-Object -Skip $mark0
  $autoRace0 = [bool]($new0 | Select-String 'اجرای هم‌زمان')
  # 0.11.6: a dead tunnel is shown as «متصل ولی داده رد نمی‌کند», the engine is restarted after ~6 s and a fresh race starts after ~28 s
  $restart0 = [bool]($new0 | Select-String 'ترمیم')
  Log "WATCHDOG_DEAD_TUNNEL detected=$sawDead engine_restart=$restart0 auto_race=$autoRace0 REPAIRED=$($sawDead -and ($restart0 -or $autoRace0)) after $([int]((Get-Date)-$t2).TotalSeconds)s badge='$(Badge $p.Id)'"
  Shot '05c-after-watchdog'
  # --- v0.10.6: قطع کردن وقتی تونل مرده است → اینترنت مستقیم باید بدون ریستارت برگردد ---
  if ((Badge $p.Id) -like '*متصل*') {
    Get-Process aether -ErrorAction SilentlyContinue | ForEach-Object { [W]::NtSuspendProcess($_.Handle) | Out-Null }
    Start-Sleep 12
    $null = Press $p.Id @('قطع'); $t3 = Get-Date
    while (((Get-Date) - $t3).TotalSeconds -lt 90 -and -not ((Badge $p.Id) -eq '● وصل نیست')) { Start-Sleep 2 }
    $net = ''; for ($k = 0; $k -lt 15 -and -not $net; $k++) { $net = (curl.exe -4 -s -m 6 https://icanhazip.com); if (-not $net) { Start-Sleep 3 } }
    $adapter = (Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'RahVPN*' } | ForEach-Object { "$($_.Name):$($_.Status)" }) -join ','
    $routes = (Get-NetRoute -InterfaceAlias 'RahVPN*' -ErrorAction SilentlyContinue | Measure-Object).Count
    Log "DEAD_DISCONNECT internet_ok=$([bool]$net) ip='$("$net".Trim())' (direct before=$directIp) leftover_adapter='$adapter' leftover_routes=$routes after $([int]((Get-Date)-$t3).TotalSeconds)s"
    Shot '06-disconnected'
  } else { $null = Press $p.Id @('قطع','لغو'); Start-Sleep 8; Shot '06-disconnected' }
  Log "error codes seen: $((Get-Content "$env:LOCALAPPDATA\RahVPN\logs\errors.log" -ErrorAction SilentlyContinue) -join ' || ')"
  Log "orphans after disconnect: $((Get-Process psiphon-tunnel-core,aether -ErrorAction SilentlyContinue | ForEach-Object { $_.Name }) -join ',')"
  # اتصال دوباره (باگ قفل Psiphon بعد از قطع)
  $null = Press $p.Id @('اتصال'); $t1 = Get-Date
  while (((Get-Date) - $t1).TotalSeconds -lt 120) { Start-Sleep 4; if ((Badge $p.Id) -like '*متصل*' -and -not (Checking $p.Id)) { break } }
  Log "RECONNECT badge='$(Badge $p.Id)' after $([int]((Get-Date)-$t1).TotalSeconds)s"; Shot '07-reconnected'; Dump $p.Id
  # --- v0.10.6 (no auto-reconnect): after a connection BREAKS, the app must clean up and show «قطع» (disconnected),
  #     and must NOT start a new race by itself. The user reconnects with the button.
  function WaitDropped($label, $codes, $secs, [bool]$expectOff) {
    $tb = Get-Date; $mark = (Get-Content $applog -ErrorAction SilentlyContinue | Measure-Object -Line).Lines; $saw = $false; $off = $false
    while (((Get-Date) - $tb).TotalSeconds -lt $secs) {
      Start-Sleep 4
      $new = Get-Content $applog -ErrorAction SilentlyContinue | Select-Object -Skip $mark
      if (-not $saw -and ($new | Select-String -Pattern $codes -Quiet)) { $saw = $true; $tsaw = Get-Date; Log "  $label detected after $([int]((Get-Date)-$tb).TotalSeconds)s" }
      if ($saw -and (Badge $p.Id) -eq '● وصل نیست') { $off = $true }
      if ($saw -and ((Get-Date) - $tsaw).TotalSeconds -ge 45) { break }   # 45 s of watching after the drop: no race may start
    }
    $new = Get-Content $applog -ErrorAction SilentlyContinue | Select-Object -Skip $mark
    $autoRace = [bool]($new | Select-String 'اجرای هم‌زمان')
    $badgeNow = Badge $p.Id
    $engines = (Get-Process aether,sing-box,psiphon-tunnel-core -ErrorAction SilentlyContinue | ForEach-Object { $_.Name }) -join ','
    $adapters = (Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'RahVPN*' -and $_.Status -eq 'Up' } | Measure-Object).Count
    $net = ''
    if ($expectOff) { for ($k = 0; $k -lt 10 -and -not $net; $k++) { $net = (curl.exe -4 -s -m 6 https://icanhazip.com); if (-not $net) { Start-Sleep 3 } } }
    $ok = $saw -and -not $autoRace
    if ($expectOff) { $ok = $saw -and -not $autoRace -and $off -and ($badgeNow -eq '● وصل نیست') -and -not $engines -and $adapters -eq 0 -and [bool]$net }
    Log "BREAK_TEST $label detected=$saw disconnected=$off auto_race=$autoRace badge='$badgeNow' engines='$engines' adapters_up=$adapters internet_ok=$([bool]$net) EXPECT='disconnected, no automatic reconnect' OK=$ok after $([int]((Get-Date)-$tb).TotalSeconds)s"
    return $ok
  }
  function ManualConnect($label) {
    $null = Press $p.Id @('اتصال'); $tm = Get-Date
    while (((Get-Date) - $tm).TotalSeconds -lt 150) { Start-Sleep 4; if ((Badge $p.Id) -eq '● متصل' -and -not (Checking $p.Id)) { break } }
    Log "MANUAL_CONNECT after $label badge='$(Badge $p.Id)' after $([int]((Get-Date)-$tm).TotalSeconds)s"
  }
  $bt = @{}
  if ((Badge $p.Id) -eq '● متصل') {
    # 1) 0.13.0 kill switch holder (kill switch on by default): winner engine killed → the TUN and its routes are HELD
    #    blocking for the whole recovery (foreign traffic never goes direct), the engine is restarted in place under it,
    #    «connected» again only after data passed through its SOCKS and then the TUN. The 5 s recovery gate is unchanged
    #    (holding the TUN removes the teardown/rebuild, so recovery is faster, not slower); enforced by the
    #    «Engine-kill timing gate» step: held=1 at every 100 ms poll + recovered ≤ 5 s.
    $eng = @('aether','xray','rah-outline','psiphon-tunnel-core','ciadpi')
    # owner rule: the 5 s gate stands, with ONE retry (psiphon re-establish on a runner varies 0.5-7 s)
    for ($killTry = 1; $killTry -le 2; $killTry++) {
    $mark = (Get-Content $applog -ErrorAction SilentlyContinue | Measure-Object -Line).Lines
    $tk = Get-Date; Get-Process $eng -ErrorAction SilentlyContinue | Stop-Process -Force
    $leftEng = @(Get-Process $eng -ErrorAction SilentlyContinue)
    Log "killed engines ($($leftEng.Count) left$(if ($leftEng.Count) { ': ' + (($leftEng | ForEach-Object { "$($_.ProcessName)($($_.Id))" }) -join ',') }))"
    # 0.13.0-diag (log only): a leftover started after the kill = respawned by the app; before = survived Stop-Process (cheap here; logged after the timing)
    $leftSt = @($leftEng | ForEach-Object { $st = try { '{0:+0.00;-0.00}s' -f ($_.StartTime - $tk).TotalSeconds } catch { '?' }; "$($_.ProcessName)($($_.Id)) started_vs_kill=$st" })
    $held = 1; $recoveredAt = -1
    while (((Get-Date) - $tk).TotalSeconds -lt 90) {
      $r = (Get-NetRoute -InterfaceAlias 'RahVPN*' -ErrorAction SilentlyContinue | Measure-Object).Count
      $up = (Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'RahVPN*' -and $_.Status -eq 'Up' } | Measure-Object).Count
      if ($r -eq 0 -or $up -eq 0) { $held = 0 }
      # recovered = the app's own «ترمیم کامل» log line after the kill (badge alone still says «متصل» before detection)
      $new = Get-Content $applog -ErrorAction SilentlyContinue | Select-Object -Skip $mark
      if ($new | Select-String -Pattern 'ترمیم کامل' -Quiet) { $recoveredAt = ((Get-Date) - $tk).TotalSeconds; break }
      Start-Sleep -Milliseconds 100
    }
    $back = ($recoveredAt -ge 0)
    $netNow = ''; for ($k = 0; $k -lt 3 -and -not $netNow; $k++) { $netNow = (curl.exe -4 -s -m 5 https://icanhazip.com) }
    $heldOk = ($held -eq 1)
    $fastOk = ($back -and $recoveredAt -le 5)
    if (-not $fastOk -and $killTry -eq 1 -and $back) { Log "ENGINE_KILL_RETRY first recovery $($recoveredAt)s > 5 s gate; one retry"; Start-Sleep 2; continue }
    break
    }
    Log ("ENGINE_KILL held={0} recovered_after={1:0.00}s internet_after={2} ip='{3}' EXPECT='TUN+routes held blocking through recovery, connected again <= 5 s' OK={4}" -f $held, $recoveredAt, [bool]$netNow, "$netNow".Trim(), ($heldOk -and $fastOk -and [bool]$netNow))
    foreach ($x in $leftSt) { Log "KILL_LEFTOVER $x" }
    # 0.13.0-diag (log only): the app's own recovery timeline for this kill (where the seconds went)
    Get-Content "$env:LOCALAPPDATA\RahVPN\logs\app.log" -ErrorAction SilentlyContinue | Select-Object -Last 80 | Where-Object { $_ -match 'ترمیم|diag restart|kill switch|TUN|E30' } | ForEach-Object { Log "KILL_APPLOG $_" }
    Shot '07a-engine-killed-tun-held'
    Log "BREAK_TEST engine_killed held=$heldOk recovered=$back fast=$fastOk badge='$(Badge $p.Id)' EXPECT='TUN held blocking, engine restarted in place, connected after data checks' after $([int]((Get-Date)-$tk).TotalSeconds)s"
    $bt['engine_killed_held'] = ($heldOk -and [bool]$netNow)
    $bt['engine_killed'] = $back
    $bt['engine_killed_fast'] = $fastOk
    Shot '07b-after-engine-kill'
    if ((Badge $p.Id) -notlike '*متصل*') { ManualConnect 'engine_killed' }
  }
  if ((Badge $p.Id) -eq '● متصل') {
    # 2) 0.11.6: sing-box (TUN) killed hard → E302 → cleanup + automatic reconnect (capped 3 per 5 min)
    Get-Process sing-box -ErrorAction SilentlyContinue | Stop-Process -Force; Log "killed sing-box"; $tk = Get-Date
    $back = $false; Start-Sleep 5; while (((Get-Date) - $tk).TotalSeconds -lt 150) { Start-Sleep 4; if ((Badge $p.Id) -eq '● متصل') { $back = $true; break } }
    Log "BREAK_TEST singbox_killed reconnected=$back badge='$(Badge $p.Id)' EXPECT='automatic reconnect' after $([int]((Get-Date)-$tk).TotalSeconds)s"
    $bt['singbox_killed'] = $back
    Shot '07c-after-singbox-kill'
    if ((Badge $p.Id) -notlike '*متصل*') { ManualConnect 'singbox_killed' }
  }
  if ((Badge $p.Id) -eq '● متصل') {
    # 3) network break for the engines (firewall blocks aether/psiphon/rah-outline/ciadpi): watchdog notes the dead tunnel (E301)
    #    and must NOT start a race by itself
    $fw = @()
    # v0.11.0: also rah-outline/ciadpi — in Auto the winner can be outline-/direct-psiphon, whose traffic leaves from those
    foreach ($exe in @("$PWD\engines\aether.exe", "$PWD\engines\psiphon-tunnel-core.exe", "$PWD\engines\rah-outline.exe", "$PWD\engines\ciadpi.exe")) {
      $fw += New-NetFirewallRule -DisplayName "RahTestBlock" -Direction Outbound -Program $exe -Action Block -ErrorAction SilentlyContinue
    }
    Log "firewall block on engines: rules=$($fw.Count)"
    $bt['net_break'] = @(WaitDropped 'net_break' 'E301|E303|E302|E305' 120 $false)[-1]
    Remove-NetFirewallRule -DisplayName "RahTestBlock" -ErrorAction SilentlyContinue; Log "firewall block removed"
    Shot '07d-after-net-break'
  }
  $bt['dead_tunnel'] = ($sawDead -and ($restart0 -or $autoRace0))
  Log "BREAK_TESTS $(($bt.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' ') ALL_OK=$(-not ($bt.Values -contains $false))"
  $null = Press $p.Id @('قطع'); Start-Sleep 5
}
Get-ChildItem "$env:LOCALAPPDATA\RahVPN\logs" -ErrorAction SilentlyContinue | ForEach-Object { Copy-Item $_.FullName shots\ }
Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
Start-Sleep 2
Set-Content -Path "$env:LOCALAPPDATA\RahVPN\split.txt" -Value @("mode=bypass", "app:curl.exe", "dom:icanhazip.com", "dom:aparat.com") -Encoding utf8
$sp = Start-Process -FilePath .\VPN-Engine-v8.exe -ArgumentList '--split-ui' -PassThru; Start-Sleep 12; Shot '08-split-apps'
Stop-Process -Id $sp.Id -Force -ErrorAction SilentlyContinue
KillEngines

# --- v0.10.6: هر حالت جداگانه (WireGuard=2، MASQUE=3): اتصال، ترافیک واقعی از تونل، قطع، اینترنت مستقیم ---
Remove-Item "$env:LOCALAPPDATA\RahVPN\split.txt" -Force -ErrorAction SilentlyContinue
# v0.11.0: Outline=5 و اتصال مستقیم=6 هم (رانر IPv6 ندارد: فقط شاخهٔ Psiphon از داخل راهبرد عبور اجرا می‌شود)
foreach ($m in @(@{i=2; n='WireGuard'}, @{i=3; n='MASQUE'}, @{i=5; n='Outline'}, @{i=6; n='Direct'})) {
  Set-Content -Path "$env:LOCALAPPDATA\RahVPN\settings.txt" -Value @("$($m.i)", "1", "") -Encoding utf8
  Set-Content -Path "$env:LOCALAPPDATA\RahVPN\theme.txt" -Value $(if ($m.i -eq 2) { 'dark' } else { 'light' }) -NoNewline
  $mp = Start-Process -FilePath .\VPN-Engine-v8.exe -PassThru; Start-Sleep 8
  for ($k=0; $k -lt 3; $k++) { if (Press $mp.Id @('Yes','بله','OK')) { Start-Sleep 2 } }
  Shot "09-mode-$($m.n)-off"
  $null = Press $mp.Id @('اتصال'); $tm = Get-Date; $ok = $false
  while (((Get-Date) - $tm).TotalSeconds -lt 200) { Start-Sleep 4; if ((Badge $mp.Id) -eq '● متصل') { $ok = $true; break } }
  $secs = [int]((Get-Date) - $tm).TotalSeconds
  $methodLbl = ((All $mp.Id) | ForEach-Object { [W]::Text($_) } | Where-Object { $_ -in @('WireGuard','MASQUE','Psiphon','اتصال با NAT64','WARP در WARP','Outline + Psiphon','Outline + NAT64','اتصال مستقیم + Psiphon','اتصال مستقیم + NAT64','ByeDPI + Psiphon','ByeDPI + NAT64','اتصال مستقیم (بدون سرور)','Outline (بدون سرور)') }) -join ','
  $trace = if ($ok) { (curl.exe -4 -s -m 12 https://www.cloudflare.com/cdn-cgi/trace) -split "`n" | Select-String 'ip=|loc=|warp=' } else { '' }
  Shot "09-mode-$($m.n)"
  Log "MODE_TEST $($m.n) connected=$ok after ${secs}s method='$methodLbl' trace: $($trace -join ' ')"
  if (-not $ok) { Dump $mp.Id; Log "  app.log tail: $((Get-Content "$env:LOCALAPPDATA\RahVPN\logs\app.log" -ErrorAction SilentlyContinue | Select-Object -Last 8) -join ' | ')" }
  $null = Press $mp.Id @('قطع','لغو'); $td = Get-Date
  while (((Get-Date) - $td).TotalSeconds -lt 60 -and -not ((Badge $mp.Id) -eq '● وصل نیست')) { Start-Sleep 2 }
  $net = (curl.exe -4 -s -m 8 https://icanhazip.com)
  Log "MODE_TEST $($m.n) disconnect: internet_ok=$([bool]$net) ip='$("$net".Trim())' (direct=$directIp) after $([int]((Get-Date)-$td).TotalSeconds)s engines_left=$(@(Get-Process aether, sing-box, rah-outline, ciadpi -ErrorAction SilentlyContinue).Count)"
  Stop-Process -Id $mp.Id -Force -ErrorAction SilentlyContinue; Start-Sleep 3
  KillEngines
}
KillEngines
Get-ChildItem "$env:LOCALAPPDATA\RahVPN\logs" -ErrorAction SilentlyContinue | ForEach-Object { Copy-Item $_.FullName shots\ -Force }
Log "GUI_TEST_DONE"
exit 0
