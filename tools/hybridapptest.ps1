# RahVPN 0.12.0 — the real app in «ترکیبی» (hybrid) mode on the Windows x64 runner: Connect with a real click, the app's own race
# (one hybrid engine + two WARP engines), sing-box TUN and TUN verification must reach «متصل» (no false E203); Google through
# the TUN goes to the Google route (sing-box rule → Google listener), other sites through the race engine; Disconnect stops the
# engine gracefully, which clears the per-service memory, leaves no engine/adapter behind and the internet works.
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
$log = 'hybrid-app-test.log'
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
$fail = 0
$L = "$env:LOCALAPPDATA\RahVPN\logs"
Get-Process aether, sing-box, rah-outline, ciadpi, psiphon-tunnel-core -ErrorAction SilentlyContinue | Stop-Process -Force
Remove-Item "$L\app.log", "$L\hybrid.log" -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\RahVPN" | Out-Null
Set-Content -Path "$env:LOCALAPPDATA\RahVPN\settings.txt" -Value @('6', '1', '', 'modes=2') -Encoding utf8  # Hybrid = 6 (Outline removed)
$mp = Start-Process -FilePath .\VPN-Engine-v8.exe -PassThru; Start-Sleep 8
for ($k = 0; $k -lt 3; $k++) { if (Press $mp.Id @('Yes', 'بله', 'OK')) { Start-Sleep 2 } }
Shot '11-hybrid-off'
if (-not (Press $mp.Id @('اتصال'))) { Log 'connect button not found'; Dump $mp.Id; $fail++ }
$tm = Get-Date; $ok = $false
while (((Get-Date) - $tm).TotalSeconds -lt 230) { Start-Sleep 4; if ((Badge $mp.Id) -eq '● متصل') { $ok = $true; break } }
$secs = [int]((Get-Date) - $tm).TotalSeconds
Shot '11-hybrid-on'
Log "HYBRID APP connected=$ok after ${secs}s"
# tests-plus: «● متصل» shows at TUN up, the verification and route lines follow ~2 s later (AfterTunUp); wait for them (≤ 20 s)
# instead of reading app.log at the badge (local run 2026-12-19: lines at 07:43:19, read at 07:43:18 → false FAIL)
for ($i = 0; $ok -and $i -lt 20; $i++) { $app = Get-Content "$L\app.log" -ErrorAction SilentlyContinue; if (($app | Select-String 'آزمون عبور ترافیک سیستم \(Hybrid') -and ($app | Select-String 'مسیرهای حالت ترکیبی')) { break }; Start-Sleep 1 }
$app = Get-Content "$L\app.log" -ErrorAction SilentlyContinue
if (-not $ok) { $fail++; Dump $mp.Id; $app | Select-Object -Last 25 | ForEach-Object { Log "  app: $_" } }
else {
  $ver = $app | Select-String 'آزمون عبور ترافیک سیستم \(Hybrid' | Select-Object -Last 1
  Log "  TUN verification: $($ver.Line)"
  if (-not $ver) { Log '  FAIL: no hybrid TUN verification line'; $fail++ }
  $routes = $app | Select-String 'مسیرهای حالت ترکیبی' | Select-Object -Last 1
  Log "  routes: $($routes.Line)"
  if (-not $routes) { Log '  FAIL: route status line missing'; $fail++ }
  if ($app | Select-String 'E203') { Log '  FAIL: E203 in the app log'; $fail++ }
  $s0 = Stats
  $g = (curl.exe -s -m 20 -o NUL -w '%{http_code}' https://www.google.com/generate_204) -join ''
  $y = (curl.exe -s -m 25 -o NUL -w '%{http_code}' https://www.youtube.com/) -join ''
  $t = (curl.exe -4 -s -m 20 https://www.wikipedia.org/ -o NUL -w '%{http_code}') -join ''
  $s1 = Stats
  for ($i = 0; $i -lt 60 -and (F $s1 'races') -le (F $s0 'races') -and (F $s1 'remembered') -le (F $s0 'remembered'); $i++) { Start-Sleep -Milliseconds 250; $s1 = Stats }
  Log "  through the TUN: google_204=$g youtube=$y wikipedia=$t | $s0 → $s1"
  if ($g -ne '204' -or (F $s1 'gl') -le (F $s0 'gl')) { Log '  FAIL: Google through the TUN did not take the Google route'; $fail++ }
  $routed = ((F $s1 'races') -gt (F $s0 'races')) -or ((F $s1 'remembered') -gt (F $s0 'remembered'))
  if (-not ($t -match '^[23]') -or -not $routed) { Log '  FAIL: other sites did not go through the race engine'; $fail++ }
  if ((F $s1 'warp') -ne 1) { Log '  (informational: real WARP not warm on this runner)' }
  # a WARP engine that dies mid-session is started again by the app's watchdog (WARP stays in the race), the connection stays
  # hybrid-wg runs on bundled Xray (BPB scan, best 3 endpoints) with aether as fallback: accept either engine on WARP's port
  function WarpWg { @(Get-CimInstance Win32_Process | Where-Object { ($_.Name -eq 'aether.exe' -and $_.CommandLine -match '127\.0\.0\.1:10864') -or ($_.Name -eq 'xray.exe' -and $_.CommandLine -match 'hybrid-wg\\xray-bpb\.json') }) }
  $wg = WarpWg
  if ($wg.Count -ne 1) { Log "  FAIL: expected one WARP (WireGuard) engine on 10864, found $($wg.Count)"; $fail++ }
  else {
    Stop-Process -Id $wg[0].ProcessId -Force; $tk = Get-Date; $back = $null
    while (((Get-Date) - $tk).TotalSeconds -lt 30 -and -not $back) {
      Start-Sleep 2
      $back = WarpWg | Where-Object { $_.ProcessId -ne $wg[0].ProcessId } | Select-Object -First 1
    }
    $note = Get-Content "$L\app.log" -ErrorAction SilentlyContinue | Select-String 'دوباره اجرا شد' | Select-Object -Last 1
    Log "  WARP engine killed → restarted=$([bool]$back) after $([int]((Get-Date) - $tk).TotalSeconds)s badge='$(Badge $mp.Id)' log: $($note.Line)"
    if (-not $back -or -not $note) { Log '  FAIL: the killed WARP engine was not started again'; $fail++ }
    if ((Badge $mp.Id) -ne '● متصل') { Log '  FAIL: the connection dropped when a WARP engine died'; $fail++ }
  }
}
$null = Press $mp.Id @('قطع', 'لغو'); $td = Get-Date
while (((Get-Date) - $td).TotalSeconds -lt 60 -and -not ((Badge $mp.Id) -eq '● وصل نیست')) { Start-Sleep 2 }
Start-Sleep 3
$cleared = Select-String -Path "$L\hybrid.log" -Pattern 'per-service memory cleared' -ErrorAction SilentlyContinue | Select-Object -Last 1
$left = @(Get-Process aether, sing-box, rah-outline, ciadpi -ErrorAction SilentlyContinue).Count
$adapter = [bool](Get-NetAdapter -Name RahVPN -ErrorAction SilentlyContinue)
$net = (curl.exe -4 -s -m 10 -o NUL -w '%{http_code}' https://www.cloudflare.com/cdn-cgi/trace) -join ''
Log "HYBRID APP disconnect: badge='$(Badge $mp.Id)' memory: $($cleared.Line) engines_left=$left adapter_left=$adapter direct_internet=$net"
if ($ok -and -not $cleared) { Log '  FAIL: the engine was not stopped gracefully (memory-cleared line missing)'; $fail++ }
if ($left -gt 0 -or $adapter) { Log '  FAIL: leftovers after disconnect'; $fail++ }
if (-not ($net -match '^[23]')) { Log '  FAIL: direct internet not back'; $fail++ }
Shot '11-hybrid-disconnected'
Stop-Process -Id $mp.Id -Force -ErrorAction SilentlyContinue
foreach ($f in 'app.log', 'hybrid.log', 'sing-box.log', 'aether-hybrid-wg.log', 'aether-hybrid-masque.log', 'errors.log') { Copy-Item "$L\$f" "hybrid-app-$f" -ErrorAction SilentlyContinue }
Remove-Item "$env:LOCALAPPDATA\RahVPN\settings.txt" -Force -ErrorAction SilentlyContinue
if ($fail -gt 0) { Log "HYBRID APP TEST FAILED ($fail)"; exit 1 }
Log 'HYBRID APP TEST OK'
