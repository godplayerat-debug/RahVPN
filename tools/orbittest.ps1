# 0.13.0-ui: real-app test of the full-screen «خورشید» view (owner 2026-12-27: full screen is the normal mode; F11 = whole screen; Esc back).
# Starts the real app without RAHVPN_CLASSIC_UI, checks the window covers the working area, a full-window orbit child window is there,
# F11 covers the whole screen and Esc returns; saves screenshots to orbit-shots/. Fails hard.
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class O {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  public delegate bool EP(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EP f, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
  public static System.Collections.Generic.List<IntPtr> Top(IntPtr t) { var r = new System.Collections.Generic.List<IntPtr>(); EnumChildWindows(t, (h, l) => { if (IsWindowVisible(h) && GetParent(h) == t) r.Add(h); return true; }, IntPtr.Zero); return r; }
  public static void Key(byte vk) { keybd_event(vk, 0, 0, UIntPtr.Zero); System.Threading.Thread.Sleep(40); keybd_event(vk, 0, 2, UIntPtr.Zero); }
}
"@
[O]::SetProcessDPIAware() | Out-Null
$env:RAHVPN_CLASSIC_UI = '0'
New-Item -ItemType Directory -Force orbit-shots | Out-Null
$fail = 0
function Ok($name, $cond) { if ($cond) { "OK   $name" } else { "FAIL $name"; $script:fail++ } }
function Rect($h) { $r = New-Object O+RECT; [O]::GetWindowRect($h, [ref]$r) | Out-Null; $r }
function Shot($name) { $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds; $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height; $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size); $bmp.Save("orbit-shots/$name.png"); $g.Dispose(); $bmp.Dispose() }
$p = Start-Process -FilePath .\VPN-Engine-v8.exe -PassThru
$h = [IntPtr]::Zero
for ($i = 0; $i -lt 60 -and $h -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 500; $p.Refresh(); $h = $p.MainWindowHandle }
Ok 'main window appears' ($h -ne [IntPtr]::Zero)
if ($h -ne [IntPtr]::Zero) {
  Start-Sleep 3
  $wa = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea; $sb = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $r = Rect $h
  "window [$($r.Left),$($r.Top)]-[$($r.Right),$($r.Bottom)] working area $wa screen $sb"
  Ok 'normal mode covers the working area (taskbar visible)' ([math]::Abs($r.Left - $wa.Left) -le 2 -and [math]::Abs($r.Top - $wa.Top) -le 2 -and [math]::Abs($r.Right - $wa.Right) -le 2 -and [math]::Abs($r.Bottom - $wa.Bottom) -le 2)
  # the orbit view is a plain WinForms child window: a visible direct child that fills the window (the classic body is hidden)
  $ww = $r.Right - $r.Left; $wh = $r.Bottom - $r.Top; $orb = $null
  foreach ($k in [O]::Top($h)) { $kr = Rect $k; "child [$($kr.Left),$($kr.Top)]-[$($kr.Right),$($kr.Bottom)]"; if ($orb -eq $null -and ($kr.Right - $kr.Left) -ge $ww - 20 -and ($kr.Bottom - $kr.Top) -ge $wh - 20) { $orb = $k } }
  Ok 'orbit view present and fills the window' ($orb -ne $null)
  Shot 'orbit-normal'
  [O]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 400; [O]::Key(0x7A); Start-Sleep 1   # F11
  $r = Rect $h
  Ok 'F11 covers the whole screen' ([math]::Abs($r.Left - $sb.Left) -le 2 -and [math]::Abs($r.Top - $sb.Top) -le 2 -and [math]::Abs($r.Right - $sb.Right) -le 2 -and [math]::Abs($r.Bottom - $sb.Bottom) -le 2)
  Shot 'orbit-fullscreen'
  [O]::Key(0x1B); Start-Sleep 1   # Esc
  $r = Rect $h
  Ok 'Esc returns to the working area' ([math]::Abs($r.Bottom - $wa.Bottom) -le 2 -and [math]::Abs($r.Right - $wa.Right) -le 2)
  $p.Refresh(); Ok 'app still alive' (-not $p.HasExited)
}
if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force }
if ($fail -gt 0) { "ORBIT TEST FAILED ($fail)"; exit 1 }
"ORBIT TEST OK"
exit 0
