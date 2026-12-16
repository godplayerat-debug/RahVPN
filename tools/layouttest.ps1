# v0.11.0 layout test (v0.12.0: + Hybrid chip and note; v0.11.1: + manual route rows of WireGuard/MASQUE/Hybrid): on the runner's 1024x768 screen the main window must fit the working area with Outline/Direct
# options shown; the footer stays visible; the option rows are reachable by scrolling the body panel. Fails hard.
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class L {
  public delegate bool EP(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] static extern bool EnumWindows(EP f, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EP f, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  public static string Text(IntPtr h){ var s=new StringBuilder(4096); GetWindowText(h,s,4096); return s.ToString(); }
  public static string Cls(IntPtr h){ var s=new StringBuilder(256); GetClassName(h,s,256); return s.ToString(); }
  public static List<IntPtr> Tops(uint pid){ var r=new List<IntPtr>(); EnumWindows((h,l)=>{uint p; GetWindowThreadProcessId(h,out p); if(p==pid && IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
  public static List<IntPtr> Kids(IntPtr t){ var r=new List<IntPtr>(); EnumChildWindows(t,(h,l)=>{ if(IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
  public static RECT Rect(IntPtr h){ RECT r; GetWindowRect(h, out r); return r; }
}
"@
New-Item -ItemType Directory shots -Force | Out-Null
$log = 'layout-test.log'
function Log($m) { "[{0:HH:mm:ss}] $m" -f (Get-Date) | Tee-Object -Append $log }
function Shot($n) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
  $bmp.Save("shots\$n.png"); $g.Dispose(); $bmp.Dispose()
}
function Rc($h) { $r = [L]::Rect($h); "[$($r.Left),$($r.Top)-$($r.Right),$($r.Bottom)]" }
$wa = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
Log "screen $([System.Windows.Forms.Screen]::PrimaryScreen.Bounds.Size) working area $wa"
$fail = 0
New-Item -ItemType Directory -Force "$env:LOCALAPPDATA\RahVPN" | Out-Null
# last: the last option row (Outline: DNS, since the Shadowsocks row was removed)
# scroll: on the 1024x768 runner (working area 720) Outline/Direct need more height than fits; Psiphon/Auto fit without a scrollbar
foreach ($m in @(@{i=5; n='Outline'; last='DNS'; scroll=$true}, @{i=6; n='Direct'; last='راهبرد ByeDPI'; scroll=$true}, @{i=4; n='Psiphon'; last=$null; scroll=$false}, @{i=0; n='Auto'; last=$null; scroll=$false}, @{i=7; n='Hybrid'; last='بخش مستقیم'; scroll=$null; note='WARP'}, @{i=2; n='WireGuard'; last='اتصال WARP'; scroll=$null}, @{i=3; n='MASQUE'; last='اتصال WARP'; scroll=$null})) {
  Set-Content -Path "$env:LOCALAPPDATA\RahVPN\settings.txt" -Value @("$($m.i)", "1", "") -Encoding utf8
  $p = Start-Process -FilePath .\VPN-Engine-v8.exe -PassThru; Start-Sleep 8
  for ($k = 0; $k -lt 3; $k++) {
    foreach ($t in [L]::Tops($p.Id)) { foreach ($h in [L]::Kids($t)) { if ([L]::Cls($h) -match 'Button' -and (([L]::Text($h) -replace '&','') -in @('Yes','بله','OK'))) { [L]::SendMessage($h, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null; Start-Sleep 2 } } }
  }
  $main = [L]::Tops($p.Id) | Where-Object { [L]::Text($_) -like 'راه VPN*' } | Select-Object -First 1
  if (-not $main) { Log "LAYOUT $($m.n): main window not found"; $fail++; Stop-Process -Id $p.Id -Force; continue }
  $mr = [L]::Rect($main); $kids = [L]::Kids($main)
  $inside = $mr.Top -ge $wa.Top -and $mr.Bottom -le $wa.Bottom -and $mr.Left -ge $wa.Left -and $mr.Right -le $wa.Right
  Log "LAYOUT $($m.n): window $(Rc $main) height=$($mr.Bottom - $mr.Top) inside_working_area=$inside"
  if (-not $inside) { $fail++ }
  $det = $kids | Where-Object { [L]::Text($_) -eq 'نمایش جزئیات' } | Select-Object -First 1
  if ($det) { $dr = [L]::Rect($det); $ok = $dr.Top -ge $mr.Top -and $dr.Bottom -le $mr.Bottom -and $dr.Bottom -le $wa.Bottom; Log "  footer 'نمایش جزئیات' $(Rc $det) visible=$ok"; if (-not $ok) { $fail++ } }
  else { Log "  footer link not found"; $fail++ }
  # the body panel is a plain WinForms window (not a COMBOBOX, which always carries WS_VSCROLL) with a vertical scrollbar
  $body = $kids | Where-Object { ([L]::GetWindowLong($_, -16) -band 0x00200000) -ne 0 -and [L]::Cls($_) -match '^WindowsForms10\.Window\.' } | Select-Object -First 1
  Log "  body scrollbar: $([bool]$body) (expected: $($m.scroll))"
  if ($null -ne $m.scroll -and [bool]$body -ne $m.scroll) { $fail++ }  # v0.11.1: Hybrid/WireGuard/MASQUE route rows may or may not need scrolling
  Shot "10-layout-$($m.n)-top"
  # v0.11.0: بخش کلید Shadowsocks از رابط حذف شد؛ هیچ کنترلی با این نام نباید باشد
  $ss = $kids | Where-Object { [L]::Text($_) -match 'Shadowsocks' } | Select-Object -First 1
  if ($ss) { Log "  Shadowsocks control still present: $(Rc $ss)"; $fail++ }
  # v0.12.0: «ترکیبی» — هشت تراشه در دو ردیف چهارتایی، تراشهٔ ترکیبی و توضیح یک‌خطی‌اش دیده می‌شوند
  $chip = $kids | Where-Object { [L]::Text($_) -eq 'ترکیبی' } | Select-Object -First 1
  if (-not $chip) { Log "  chip 'ترکیبی' not found"; $fail++ } else { $cr = [L]::Rect($chip); $ok = $cr.Left -ge $mr.Left -and $cr.Right -le $mr.Right; Log "  chip 'ترکیبی' $(Rc $chip) inside window=$ok"; if (-not $ok) { $fail++ } }
  if ($m.note) {
    $nl = $kids | Where-Object { [L]::Text($_) -match $m.note -and [L]::Text($_) -match 'گوگل' } | Select-Object -First 1
    if (-not $nl) { Log "  hybrid note not found"; $fail++ } else { $nr = [L]::Rect($nl); $ok = $nr.Bottom -le $mr.Bottom -and $nr.Top -ge $mr.Top; Log "  hybrid note $(Rc $nl) visible=$ok text='$([L]::Text($nl))'"; if (-not $ok) { $fail++ } }
  }
  if ($m.last) {
    $lbl = $kids | Where-Object { [L]::Text($_) -eq $m.last } | Select-Object -First 1
    if (-not $lbl) { Log "  option row '$($m.last)' not found"; $fail++ }
    else {
      $view = if ($body) { [L]::Rect($body) } else { $mr }
      if ($body) { [L]::SendMessage($body, 0x115, [IntPtr]7, [IntPtr]::Zero) | Out-Null; Start-Sleep 1 }  # WM_VSCROLL, SB_BOTTOM
      $lr = [L]::Rect($lbl); $ok = $lr.Top -ge $view.Top -and $lr.Bottom -le $view.Bottom
      Log "  last option row '$($m.last)' $(Rc $lbl) inside visible body $(Rc $(if ($body) { $body } else { $main })) after scroll=$ok"
      if (-not $ok) { $fail++ }
      Shot "10-layout-$($m.n)-bottom"
      if ($body) {
        [L]::SendMessage($body, 0x115, [IntPtr]6, [IntPtr]::Zero) | Out-Null; Start-Sleep 1   # SB_TOP
        $orb = $kids | Where-Object { [L]::Text($_) -eq 'اتصال' } | Select-Object -First 1
        if ($orb) { $or = [L]::Rect($orb); $ok = $or.Top -ge $view.Top -and $or.Bottom -le $view.Bottom; Log "  power button back in view after scrolling up=$ok"; if (-not $ok) { $fail++ } }
      }
    }
  }
  Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; Start-Sleep 2
}
Remove-Item "$env:LOCALAPPDATA\RahVPN\settings.txt" -Force -ErrorAction SilentlyContinue
if ($fail -gt 0) { Log "LAYOUT TEST FAILED ($fail)"; exit 1 }
Log "LAYOUT TEST OK"
