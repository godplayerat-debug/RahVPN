# 0.12.2-ui round, 0.12.3 (BPB removed): screenshots of the connect page in each mode and of «پنل‌ها» with «گزینه‌های حرفه‌ای» on (incl. saved 0.12.2 BPB values that now load as «خودکار»),
# from the real app on the CI runner (called at the end of tools/guitest.ps1, so they land in the gui-shots artifact under ui-shots/app/).
# No connection is made: each shot launches the app with a seeded settings / methods / pro / theme state, waits, captures the window, closes it.
# Informational (never fails the job); the GUI suite's own checks decide pass / fail.
param([string]$Out = 'ui-shots\app', [string]$Exe = '.\VPN-Engine-v8.exe')
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
if (-not ('UiShotW' -as [type])) {
Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class UiShotW {
  public delegate bool EP(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rt, B; }
  [DllImport("user32.dll")] static extern bool EnumWindows(EP f, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EP f, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  public static string Text(IntPtr h){ var s=new StringBuilder(4096); GetWindowText(h,s,4096); return s.ToString(); }
  public static string Cls(IntPtr h){ var s=new StringBuilder(256); GetClassName(h,s,256); return s.ToString(); }
  public static List<IntPtr> Tops(uint pid){ var r=new List<IntPtr>(); EnumWindows((h,l)=>{uint p; GetWindowThreadProcessId(h,out p); if(p==pid && IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
  public static List<IntPtr> Kids(IntPtr t){ var r=new List<IntPtr>(); EnumChildWindows(t,(h,l)=>{ if(IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
}
"@
}
New-Item -ItemType Directory $Out -Force | Out-Null
$root = "$env:LOCALAPPDATA\RahVPN"
$log = Join-Path $Out 'uishots.log'
function ULog($m) { "[{0:HH:mm:ss}] $m" -f (Get-Date) | Tee-Object -Append $log }
function Main($procId) { [UiShotW]::Tops($procId) | Sort-Object { $r = New-Object UiShotW+R; [void][UiShotW]::GetWindowRect($_, [ref]$r); -(($r.Rt - $r.L) * ($r.B - $r.T)) } | Select-Object -First 1 }
function WinShot($procId, $name) {
  $h = Main $procId
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  if ($h) { [void][UiShotW]::SetForegroundWindow($h); Start-Sleep -Milliseconds 400; $r = New-Object UiShotW+R; [void][UiShotW]::GetWindowRect($h, [ref]$r); $rect = [System.Drawing.Rectangle]::FromLTRB([Math]::Max(0,$r.L), [Math]::Max(0,$r.T), [Math]::Min($b.Right,$r.Rt), [Math]::Min($b.Bottom,$r.B)) } else { $rect = $b }
  if ($rect.Width -lt 50 -or $rect.Height -lt 50) { $rect = $b }
  $bmp = New-Object System.Drawing.Bitmap $rect.Width, $rect.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($rect.Location, [System.Drawing.Point]::Empty, $rect.Size)
  $bmp.Save((Join-Path $Out "$name.png")); $g.Dispose(); $bmp.Dispose(); ULog "shot $name ($($rect.Width)x$($rect.Height))"
}
function ClickNamed($procId, [string]$text) {
  foreach ($t in [UiShotW]::Tops($procId)) { foreach ($k in [UiShotW]::Kids($t)) {
    if ([UiShotW]::Text($k) -eq $text) { $lp = [IntPtr]((10 -shl 16) -bor 10); [void][UiShotW]::PostMessage($k, 0x201, [IntPtr]1, $lp); Start-Sleep -Milliseconds 80; [void][UiShotW]::PostMessage($k, 0x202, [IntPtr]0, $lp); ULog "clicked '$text'"; return $true } } }
  ULog "no control '$text'"; return $false
}
function Consent($procId) { foreach ($i in 1..3) { foreach ($t in [UiShotW]::Tops($procId)) { foreach ($k in [UiShotW]::Kids($t)) { if ([UiShotW]::Cls($k) -match 'BUTTON|Button' -and (@('Yes','بله','OK') -contains ([UiShotW]::Text($k) -replace '&',''))) { [void][UiShotW]::SendMessage($k, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero); Start-Sleep 2 } } } } }

# 0.12.3: BPB removed — no BPB state is seeded; saved 0.12.2 BPB values (mode 9, «bpb» exits) must load as «خودکار»
function Seed([int]$mode, [string]$theme, [string[]]$methods, [bool]$pro = $true) {
  Get-Process VPN-Engine-v8 -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 1
  New-Item -ItemType Directory -Force $root | Out-Null
  Set-Content -Path "$root\settings.txt" -Value @("$mode", "1", "") -Encoding utf8
  Set-Content -Path "$root\theme.txt" -Value $theme -NoNewline
  Set-Content -Path "$root\pro.txt" -Value ("pro.enabled=" + $(if ($pro) { '1' } else { '0' })) -Encoding utf8
  Set-Content -Path "$root\methods.txt" -Value $methods -Encoding utf8
}
function Launch($name, [scriptblock]$after = $null) {
  $p = Start-Process -FilePath $Exe -PassThru; Start-Sleep 8; Consent $p.Id; Start-Sleep 1
  if ($after) { & $after $p.Id; Start-Sleep 2 }
  WinShot $p.Id $name
  Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; Start-Sleep 2
}
$base = @('outline.branch=race', 'direct.branch=race', 'scan.budget=20', 'connect.wait=0', 'scan.kind=full')
try {
  Seed 0 'dark' $base; Launch '01-auto-pro-dark'
  Seed 9 'dark' $base; Launch '02-saved-bpb-mode-loads-auto-dark'
  Seed 5 'dark' (@('outline.branch=bpb') + $base[1..4]); Launch '03-outline-saved-bpb-exit-dark'
  Seed 6 'light' $base; Launch '04-direct-light'
  Seed 7 'dark' ($base + @('hybrid.direct=bpb', 'hybrid.warp=bpb')); Launch '05-hybrid-saved-bpb-parts-dark'
  Seed 8 'dark' $base; Launch '06-free-dark'
  Seed 0 'dark' $base; Launch '07-panels-dark' { param($id) [void](ClickNamed $id ('▦ ' + 'پنل‌ها')) }
  Seed 0 'light' $base; Launch '08-panels-light' { param($id) [void](ClickNamed $id ('▦ ' + 'پنل‌ها')) }
  Seed 0 'dark' $base $false; Launch '09-pro-off-dark'
}
catch { ULog "uishots error: $($_.Exception.Message)" }
finally {
  Get-Process VPN-Engine-v8 -ErrorAction SilentlyContinue | Stop-Process -Force
  Remove-Item "$root\pro.txt", "$root\methods.txt" -Force -ErrorAction SilentlyContinue
}
ULog "uishots done: $(@(Get-ChildItem $Out -Filter *.png).Count) png"
