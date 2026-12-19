# Tests-plus: shared helpers for the real-app tests (directexittest.ps1, scankindtest.ps1): find/press controls of the running app,
# read the status pill, select a combo item the way a user's pick does (CB_SETCURSEL + CBN_SELCHANGE → SelectedIndexChanged),
# screenshots, the rah-outline stats endpoint, the app log. Same Win32 calls as hybridapptest.ps1 / layouttest.ps1.
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
if (-not ('AD' -as [type])) {
Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class AD {
  public delegate bool EP(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] static extern bool EnumWindows(EP f, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EP f, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
  [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  public static string Text(IntPtr h){ var s=new StringBuilder(4096); GetWindowText(h,s,4096); return s.ToString(); }
  public static string Cls(IntPtr h){ var s=new StringBuilder(256); GetClassName(h,s,256); return s.ToString(); }
  public static List<IntPtr> Tops(uint pid){ var r=new List<IntPtr>(); EnumWindows((h,l)=>{uint p; GetWindowThreadProcessId(h,out p); if(p==pid && IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
  public static List<IntPtr> Kids(IntPtr t){ var r=new List<IntPtr>(); EnumChildWindows(t,(h,l)=>{ if(IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
}
"@ }
$script:AL = "$env:LOCALAPPDATA\RahVPN\logs"
function Log($m) { "[{0:HH:mm:ss}] $m" -f (Get-Date) | Tee-Object -Append $script:log }
function Shot($n) {
  New-Item -ItemType Directory shots -Force | Out-Null
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
  $bmp.Save("shots\$n.png"); $g.Dispose(); $bmp.Dispose(); Log "shot $n" }
function All($procId) { foreach ($t in [AD]::Tops($procId)) { $t; [AD]::Kids($t) } }
function Press($procId, [string[]]$names) {
  foreach ($h in (All $procId)) {
    if ([AD]::Cls($h) -match 'BUTTON|Button' -and ($names -contains (([AD]::Text($h)) -replace '&', '')) -and [AD]::IsWindowEnabled($h)) {
      [AD]::SendMessage($h, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; Log "PRESSED '$([AD]::Text($h))'"; return $true } }
  return $false }
function Badge($procId) { foreach ($h in (All $procId)) { $t = [AD]::Text($h); if ($t -like '●*') { return $t } }; '' }
function Dump($procId) { foreach ($h in (All $procId)) { $t = [AD]::Text($h); if ($t) { Log ("  [{0}] {1}" -f ([AD]::Cls($h) -replace 'WindowsForms10\.', '' -replace '\..*', ''), ($t -replace "`r?`n", ' | ').Substring(0, [Math]::Min(300, $t.Length))) } } }
# the combo on the same row as a label (layouttest.ps1 finds «راه خروج» the same way)
function ComboBy($procId, [string]$label) {
  $kids = @(All $procId); $l = $kids | Where-Object { [AD]::Text($_) -eq $label } | Select-Object -First 1; if (-not $l) { return $null }
  $lr = New-Object AD+RECT; [void][AD]::GetWindowRect($l, [ref]$lr)
  $kids | Where-Object { [AD]::Cls($_) -match 'COMBOBOX' } | Where-Object { $r = New-Object AD+RECT; [void][AD]::GetWindowRect($_, [ref]$r); $r.Top -lt $lr.Bottom + 4 -and $r.Bottom -gt $lr.Top - 4 } | Select-Object -First 1 }
# a user's pick: CB_SETCURSEL, then CBN_SELCHANGE to the parent (WinForms reflects it to the ComboBox → SelectedIndexChanged → app saves)
function Pick($combo, [int]$i) {
  [void][AD]::SendMessage($combo, 0x14E, [IntPtr]$i, [IntPtr]::Zero)
  $w = [IntPtr](([int64]1 -shl 16) -bor ([AD]::GetDlgCtrlID($combo) -band 0xFFFF))
  [void][AD]::SendMessage([AD]::GetParent($combo), 0x111, $w, $combo)
  [int][AD]::SendMessage($combo, 0x147, [IntPtr]::Zero, [IntPtr]::Zero) }
function Stats([int]$port) {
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
  return '' }
function Stop-Engines { Get-Process aether, sing-box, rah-outline, ciadpi, psiphon-tunnel-core -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; Start-Sleep 1 }
function Start-App([string]$exe, [string[]]$settings, [string[]]$methods) {
  Stop-Engines
  Remove-Item "$script:AL\app.log", "$script:AL\errors.log" -ErrorAction SilentlyContinue
  New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\RahVPN" | Out-Null
  Set-Content -Path "$env:LOCALAPPDATA\RahVPN\settings.txt" -Value $settings -Encoding utf8
  Set-Content -Path "$env:LOCALAPPDATA\RahVPN\methods.txt" -Value $methods -Encoding utf8
  $p = Start-Process -FilePath $exe -PassThru; Start-Sleep 8
  for ($k = 0; $k -lt 3; $k++) { if (Press $p.Id @('Yes', 'بله', 'OK')) { Start-Sleep 2 } }
  $p }
# connect: press «اتصال», wait for «● متصل» (true) or for the attempt to end with «● وصل نیست» (false)
function Connect-App($p, [int]$sec) {
  if (-not (Press $p.Id @('اتصال'))) { Log 'connect button not found'; Dump $p.Id; return $false }
  $t = Get-Date; Start-Sleep 4
  while (((Get-Date) - $t).TotalSeconds -lt $sec) {
    $b = Badge $p.Id; if ($b -eq '● متصل') { return $true }
    if ($b -eq '● وصل نیست' -and ((Get-Date) - $t).TotalSeconds -gt 8) { return $false }
    Start-Sleep 2 }
  $false }
function Disconnect-App($p) {
  $null = Press $p.Id @('قطع', 'لغو'); $t = Get-Date
  while (((Get-Date) - $t).TotalSeconds -lt 60 -and (Badge $p.Id) -ne '● وصل نیست') { Start-Sleep 2 }
  Start-Sleep 3
  $left = @(Get-Process aether, sing-box, rah-outline, ciadpi, psiphon-tunnel-core -ErrorAction SilentlyContinue | ForEach-Object Name)
  $adapter = [bool](Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'RahVPN*' -and $_.Status -eq 'Up' })
  Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; Start-Sleep 1
  [pscustomobject]@{ Badge = (Badge $p.Id); Left = $left; Adapter = $adapter } }
function AppLog { @(Get-Content "$script:AL\app.log" -Encoding utf8 -ErrorAction SilentlyContinue) }
# seconds from «اتصال» written in a log line: «… ثانیهٔ 12.3 از «اتصال»…» / «تا ثانیهٔ 20»
function Sec([string]$line, [string]$pat) { $m = [regex]::Match($line, $pat); if ($m.Success) { [double]::Parse($m.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture) } else { $null } }
function Trace4 { $t = (curl.exe -4 -s -m 20 https://www.cloudflare.com/cdn-cgi/trace) -join "`n"; [pscustomobject]@{ Ip = ([regex]::Match($t, '(?m)^ip=(\S+)')).Groups[1].Value; Loc = ([regex]::Match($t, '(?m)^loc=(\S+)')).Groups[1].Value; Warp = ([regex]::Match($t, '(?m)^warp=(\S+)')).Groups[1].Value } }
