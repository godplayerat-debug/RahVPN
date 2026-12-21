# v0.11.0 layout test (v0.12.0: + Hybrid chip and note; v0.11.1: + manual route rows of WireGuard/MASQUE/Hybrid): on the runner's 1024x768 screen the main window must fit the working area with Outline/Direct
# options shown; the footer stays visible; the option rows are reachable by scrolling the body panel. Fails hard.
# 0.11.6 fix: no native scrollbar (the body draws its own thin themed bar on the left; window text «scroll» when it scrolls), the status
# pill stays visible when the body is scrolled to the bottom, the power button shrinks when the options do not fit (Hybrid + WARP from
# Psiphon + country + direct part), idle pill «● وصل نیست», and «نمایش جزئیات» docks the log inside the main window.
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
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, UIntPtr e);
  // 0.11.6 fix: a real mouse click (cursor + button down/up) — a LinkLabel ignores WM_LBUTTONDOWN/UP sent with SendMessage
  // (CI run 50257015467: «نمایش جزئیات» never toggled), the same click works with the real mouse (field test on the user's PC)
  [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr h, uint id, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
  // MSAA DoDefaultAction (LinkLabel's link child = 1); the managed UIA client found no Invoke pattern on it (field test 12:48)
  public static string MsaaDefault(IntPtr h, int child){ string res="timeout"; var th=new System.Threading.Thread(()=>{ try{ var g=new Guid("618736E0-3C3D-11CF-810C-00AA00389B71"); object o; int hr=AccessibleObjectFromWindow(h,0xFFFFFFFC,ref g,out o); if(hr!=0||o==null){ res="hr="+hr; return; } o.GetType().InvokeMember("accDoDefaultAction", System.Reflection.BindingFlags.InvokeMethod, null, o, new object[]{child}); res="ok"; } catch(Exception e){ res=e.GetBaseException().Message; } }); th.IsBackground=true; th.SetApartmentState(System.Threading.ApartmentState.STA); th.Start(); th.Join(5000); return res; }
  public static void RealClick(IntPtr top, IntPtr h){ var r=Rect(h); SetForegroundWindow(top); System.Threading.Thread.Sleep(300); SetCursorPos((r.Left+r.Right)/2,(r.Top+r.Bottom)/2); System.Threading.Thread.Sleep(200); mouse_event(2,0,0,0,UIntPtr.Zero); System.Threading.Thread.Sleep(80); mouse_event(4,0,0,0,UIntPtr.Zero); }
  public static string Text(IntPtr h){ var s=new StringBuilder(4096); GetWindowText(h,s,4096); return s.ToString(); }
  public static string Cls(IntPtr h){ var s=new StringBuilder(256); GetClassName(h,s,256); return s.ToString(); }
  public static List<IntPtr> Tops(uint pid){ var r=new List<IntPtr>(); EnumWindows((h,l)=>{uint p; GetWindowThreadProcessId(h,out p); if(p==pid && IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
  public static List<IntPtr> Kids(IntPtr t){ var r=new List<IntPtr>(); EnumChildWindows(t,(h,l)=>{ if(IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
  public static RECT Rect(IntPtr h){ RECT r; GetWindowRect(h, out r); return r; }
}
"@
[L]::SetProcessDPIAware() | Out-Null
New-Item -ItemType Directory shots -Force | Out-Null
# 0.11.6 fix: $m is not part of the format string (a message with { } — e.g. the screen size «{Width=1024, Height=768}» — threw
# FormatException), and the file name lives in $script:layoutLog, not $log (the details check below reused $log for the log box,
# so every later Log call failed with «Cannot bind argument to parameter 'FilePath' because it is null»)
$script:layoutLog = Join-Path (Get-Location) 'layout-test.log'
function Log([string]$m) { ('[{0:HH:mm:ss}] ' -f (Get-Date)) + $m | Tee-Object -Append -FilePath $script:layoutLog }
# «نمایش جزئیات» is a LinkLabel: real mouse click (twice), then MSAA DoDefaultAction (time-limited), until the link text changes.
# Only the method name is returned (Log output inside goes to the host, not into the return value).
function ClickLink($top, $h, [string]$expect) {
  foreach ($try in 1, 2) { [L]::RealClick($top, $h); Start-Sleep 2; if ([L]::Text($h) -eq $expect) { return "mouse-$try" } }
  # fallback, time-limited (an earlier UI Automation attempt hung the script; managed UIA offers no Invoke on a LinkLabel)
  foreach ($c in 1, 0) { $r = [L]::MsaaDefault($h, $c); Start-Sleep 2; if ([L]::Text($h) -eq $expect) { return "msaa-$c" } else { Log "  msaa child $c`: $r" | Out-Host } }
  return 'none'
}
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
# squeeze: power button smaller because the options do not fit the 720 px working area (0.11.6; $null = not checked)
# 0.12.0-nat64gw: Hybrid's last row is «دروازهٔ NAT64» (default WARP route auto uses NAT64); n64 = that row shown.
# 0.12.0-cf stage 2: every manual mode has a last row «مسیر کلادفلر» (cf=$true: shown and reachable); Auto / Hybrid never show it (cf=$false).
# Psiphon (country + that row) is now right at the 720 px limit, so its scroll/squeeze are not asserted any more ($null).
foreach ($m in @(@{i=5; n='Outline'; last='مسیر کلادفلر'; scroll=$true; squeeze=$true; cf=$true; n64=$true}, @{i=6; n='Direct'; last='مسیر کلادفلر'; scroll=$true; squeeze=$true; exits=4; cf=$true; n64=$true}, @{i=4; n='Psiphon'; last='مسیر کلادفلر'; scroll=$null; squeeze=$null; cf=$true; n64=$false}, @{i=0; n='Auto'; last=$null; scroll=$false; squeeze=$false; details=$true; cf=$false; n64=$false}, @{i=7; n='Hybrid'; last='دروازهٔ NAT64'; scroll=$null; note='WARP'; squeeze=$true; cf=$false; n64=$true}, @{i=7; n='Hybrid-Psiphon'; last='بخش مستقیم'; scroll=$true; note='WARP'; squeeze=$true; cf=$false; n64=$false; methods=@('hybrid.warp=psiphon','hybrid.warpRegion=GB')}, @{i=2; n='WireGuard'; last='مسیر کلادفلر'; scroll=$null; cf=$true; n64=$true}, @{i=3; n='MASQUE'; last='مسیر کلادفلر'; scroll=$null; cf=$true; n64=$true})) {
  Set-Content -Path "$env:LOCALAPPDATA\RahVPN\settings.txt" -Value @("$($m.i)", "1", "") -Encoding utf8
  if ($m.methods) { Set-Content -Path "$env:LOCALAPPDATA\RahVPN\methods.txt" -Value $m.methods -Encoding utf8 } else { Remove-Item "$env:LOCALAPPDATA\RahVPN\methods.txt" -Force -ErrorAction SilentlyContinue }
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
  # 0.11.6: no native (light-grey, right-side) scrollbar on any plain WinForms window; the body marks itself «scroll» when it scrolls
  $native = $kids | Where-Object { ([L]::GetWindowLong($_, -16) -band 0x00200000) -ne 0 -and [L]::Cls($_) -match '^WindowsForms10\.Window\.' } | Select-Object -First 1
  if ($native) { Log "  native scrollbar on $(Rc $native) (0.11.3 look: light grey, on the right)"; $fail++ }
  $body = $kids | Where-Object { [L]::Text($_) -eq 'scroll' -and [L]::Cls($_) -match '^WindowsForms10\.Window\.' } | Select-Object -First 1
  Log "  body scrolls: $([bool]$body) (expected: $($m.scroll))"
  $pill = $kids | Where-Object { [L]::Text($_) -like '●*' } | Select-Object -First 1
  if (-not $pill -or [L]::Text($pill) -ne '● وصل نیست') { Log "  idle pill: '$(if ($pill) { [L]::Text($pill) })' (expected '● وصل نیست')"; $fail++ }
  $orb = $kids | Where-Object { [L]::Text($_) -eq 'اتصال' } | Select-Object -First 1
  if ($orb -and $null -ne $m.squeeze) { $orr = [L]::Rect($orb); $oh = $orr.Bottom - $orr.Top; $sq = $oh -lt 190; Log "  power button height $oh (squeezed=$sq, expected $($m.squeeze))"; if ($sq -ne $m.squeeze) { $fail++ } }
  if ($null -ne $m.scroll -and [bool]$body -ne $m.scroll) { $fail++ }  # v0.11.1: Hybrid/WireGuard/MASQUE route rows may or may not need scrolling
  Shot "10-layout-$($m.n)-top"
  # 0.11.6 exit-prefs: Direct mode «راه خروج» shows its four options again (07d1fd2 cut it to one), default «خودکار» = item 0
  if ($m.exits) {
    $xl = $kids | Where-Object { [L]::Text($_) -eq 'راه خروج' } | Select-Object -First 1
    $combos = @($kids | Where-Object { [L]::Cls($_) -match 'COMBOBOX' })
    $xc = $null
    if ($xl) { $xr = [L]::Rect($xl); $xc = $combos | Where-Object { $cr2 = [L]::Rect($_); $cr2.Top -lt $xr.Bottom + 4 -and $cr2.Bottom -gt $xr.Top - 4 } | Select-Object -First 1 }
    if (-not $xc) { Log "  exit combo next to 'راه خروج' not found (label found=$([bool]$xl), visible combos=$($combos.Count))"; $fail++ }
    else {
      $cnt = [int][L]::SendMessage($xc, 0x146, [IntPtr]::Zero, [IntPtr]::Zero); $cur = [int][L]::SendMessage($xc, 0x147, [IntPtr]::Zero, [IntPtr]::Zero)  # CB_GETCOUNT, CB_GETCURSEL
      $ok = $cnt -eq $m.exits -and $cur -eq 0
      Log "  exit combo $(Rc $xc): $cnt options (expected $($m.exits)), selected index $cur (expected 0 = «خودکار»)=$ok"
      if (-not $ok) { $fail++ }
    }
  }
  # 0.12.0-nat64gw: «دروازهٔ NAT64» row only where the mode's routes leave through NAT64 (default routes: every mode but Auto / Psiphon /
  # Hybrid with WARP from inside Psiphon); Hybrid's last row is now this one (it has no «مسیر کلادفلر»)
  if ($null -ne $m.n64) {
    $nl = $kids | Where-Object { [L]::Text($_) -eq 'دروازهٔ NAT64' } | Select-Object -First 1
    Log "  «دروازهٔ NAT64» row shown=$([bool]$nl) (expected $($m.n64))"
    if ([bool]$nl -ne $m.n64) { $fail++ }
  }
  # 0.12.0-cf: «مسیر کلادفلر» row only for manual modes
  if ($null -ne $m.cf) {
    $cfl = $kids | Where-Object { [L]::Text($_) -eq 'مسیر کلادفلر' } | Select-Object -First 1
    Log "  «مسیر کلادفلر» row shown=$([bool]$cfl) (expected $($m.cf))"
    if ([bool]$cfl -ne $m.cf) { $fail++ }
  }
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
      # 0.11.6: the status pill is not part of the scrolled body — still fully visible at the bottom of the scroll
      # only when the body scrolls: without a scrolling body there is no body top to compare with ($view is the whole window, so
      # «pill above the body» was always false — CI 50360702949 failed WireGuard and MASQUE on 1024x768, where they fit without scrolling)
      if ($pill -and $body) { $pr = [L]::Rect($pill); $ok = $pr.Top -ge $mr.Top -and $pr.Bottom -le $view.Top + 2; Log "  status pill $(Rc $pill) still visible above the body after scrolling=$ok"; if (-not $ok) { $fail++ } }
      elseif ($pill) { $pr = [L]::Rect($pill); $ok = $pr.Top -ge $mr.Top -and $pr.Bottom -le $mr.Bottom; Log "  status pill $(Rc $pill) inside the window (body does not scroll)=$ok"; if (-not $ok) { $fail++ } }
      Shot "10-layout-$($m.n)-bottom"
      if ($body) {
        [L]::SendMessage($body, 0x115, [IntPtr]6, [IntPtr]::Zero) | Out-Null; Start-Sleep 1   # SB_TOP
        $orb = $kids | Where-Object { [L]::Text($_) -eq 'اتصال' } | Select-Object -First 1
        if ($orb) { $or = [L]::Rect($orb); $ok = $or.Top -ge $view.Top -and $or.Bottom -le $view.Bottom; Log "  power button back in view after scrolling up=$ok"; if (-not $ok) { $fail++ } }
      }
    }
  }
  # 0.11.6: «نمایش جزئیات» docks the log inside the main window (0.11.3: separate window, missing from single-window recordings)
  if ($m.details -and $det) {
    $w0 = $mr.Right - $mr.Left
    $how = ClickLink $main $det 'پنهان کردن جزئیات'
    $mr2 = [L]::Rect($main); $w1 = $mr2.Right - $mr2.Left
    $tops = @([L]::Tops($p.Id) | Where-Object { $_ -ne $main -and [L]::Text($_) -like 'راه*' })
    $logBox = [L]::Kids($main) | Where-Object { [L]::Cls($_) -match 'EDIT' } | Select-Object -First 1
    $inWa = $mr2.Left -ge $wa.Left -and $mr2.Right -le $wa.Right
    $logOk = $false; if ($logBox) { $lr2 = [L]::Rect($logBox); $logOk = $lr2.Left -ge $mr2.Left -and $lr2.Right -le $mr2.Right -and ($lr2.Right - $lr2.Left) -gt 200 -and ($lr2.Bottom - $lr2.Top) -gt 200 -and $lr2.Right -le $mr2.Left + ($w1 - $w0) + 4 }
    Log "  details (click: $how): window width $w0 -> $w1, log box $(if ($logBox) { Rc $logBox }) inside the main window on the left=$logOk, inside working area=$inWa, separate windows=$($tops.Count)"
    if ($w1 - $w0 -lt 300 -or -not $logOk -or -not $inWa -or $tops.Count -gt 0) { $fail++ }
    $det2 = [L]::Kids($main) | Where-Object { [L]::Text($_) -eq 'پنهان کردن جزئیات' } | Select-Object -First 1
    Shot "10-layout-$($m.n)-details"
    if ($det2) { $how2 = ClickLink $main $det2 'نمایش جزئیات'; Log "  hide details (click: $how2)"; $mr3 = [L]::Rect($main); $back = ($mr3.Right - $mr3.Left) -eq $w0 -and $mr3.Right -eq $mr2.Right; Log "  details hidden again: width $($mr3.Right - $mr3.Left), main content in place=$back"; if (-not $back) { $fail++ } }
    else { Log "  link did not switch to 'پنهان کردن جزئیات'"; $fail++ }
  }
  Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; Start-Sleep 2
}
Remove-Item "$env:LOCALAPPDATA\RahVPN\settings.txt", "$env:LOCALAPPDATA\RahVPN\methods.txt" -Force -ErrorAction SilentlyContinue
if ($fail -gt 0) { Log "LAYOUT TEST FAILED ($fail)"; exit 1 }
Log "LAYOUT TEST OK"
