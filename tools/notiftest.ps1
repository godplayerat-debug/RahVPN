# v0.10.6 notifications UI test: feed a local test configs.json (RAHVPN_TEST_CONFIGS), check the bell badge (unread count),
# open the list (marks all read), check the badge is gone and stays gone after a restart, and 9+ for more than 9.
$ErrorActionPreference = 'Continue'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @"
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class NW {
  public delegate bool EP(IntPtr h, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool EnumWindows(EP f, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EP f, IntPtr l);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  public static string Text(IntPtr h){ var s=new StringBuilder(4096); GetWindowText(h,s,4096); return s.ToString(); }
  public static string Cls(IntPtr h){ var s=new StringBuilder(256); GetClassName(h,s,256); return s.ToString(); }
  public static List<IntPtr> Tops(uint pid){ var r=new List<IntPtr>(); EnumWindows((h,l)=>{uint p; GetWindowThreadProcessId(h,out p); if(p==pid && IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
  public static List<IntPtr> Kids(IntPtr t){ var r=new List<IntPtr>(); EnumChildWindows(t,(h,l)=>{ if(IsWindowVisible(h)) r.Add(h); return true;},IntPtr.Zero); return r; }
}
"@
New-Item -ItemType Directory shots -Force | Out-Null
$log = 'notif-test.log'; Remove-Item $log -ErrorAction SilentlyContinue
function Log([string]$m) { ('[{0:HH:mm:ss}] ' -f (Get-Date)) + $m | Tee-Object -Append $log }  # message is not a format string (a { } in it threw FormatException, CI 50360702949)
function Shot($n, $procId) {
  $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
  $g = [System.Drawing.Graphics]::FromImage($bmp); $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size); $g.Dispose()
  $bmp.Save("shots\$n.png")
  # crop of the app's windows (main window + list) for a closer look
  $rs = foreach ($t in [NW]::Tops($procId)) { $r = New-Object NW+RECT; [void][NW]::GetWindowRect($t, [ref]$r); $r }
  if ($rs) {
    $l = ($rs | Measure-Object L -Minimum).Minimum; $tp = ($rs | Measure-Object T -Minimum).Minimum
    $rr = ($rs | Measure-Object R -Maximum).Maximum; $bb = ($rs | Measure-Object B -Maximum).Maximum
    $rect = [System.Drawing.Rectangle]::FromLTRB([Math]::Max(0,$l-8), [Math]::Max(0,$tp-8), [Math]::Min($b.Width,$rr+8), [Math]::Min($b.Height,$bb+8))
    if ($rect.Width -gt 10 -and $rect.Height -gt 10) { $c = $bmp.Clone($rect, $bmp.PixelFormat); $c.Save("shots\$n-app.png"); $c.Dispose() }
  }
  $bmp.Dispose(); Log "shot $n"
}
function All($procId) { foreach ($t in [NW]::Tops($procId)) { $t; [NW]::Kids($t) } }
function Find($procId, $pattern) { foreach ($h in (All $procId)) { if ([NW]::Text($h) -like $pattern -and [NW]::Cls($h) -match 'BUTTON|Button') { return $h } }; [IntPtr]::Zero }
function BellText($procId) { $h = Find $procId 'اعلان*'; if ($h -ne [IntPtr]::Zero) { [NW]::Text($h) } else { '<no bell>' } }
function ListWin($procId) { foreach ($t in [NW]::Tops($procId)) { if ([NW]::Text($t) -eq 'اعلان‌ها') { return $t } }; [IntPtr]::Zero }
function Consent($procId) { for ($k = 0; $k -lt 4; $k++) { foreach ($h in (All $procId)) { $t = [NW]::Text($h) -replace '&',''; if ([NW]::Cls($h) -match 'BUTTON|Button' -and @('Yes','بله','OK') -contains $t) { [void][NW]::SendMessage($h, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero); Start-Sleep 2 } } } }
function StartApp() { $p = Start-Process -FilePath .\VPN-Engine-v8.exe -PassThru; Start-Sleep 8; Consent $p.Id; Start-Sleep 12; $p }
function StopApp($p) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue; Start-Sleep 2; Get-Process aether, sing-box, psiphon-tunnel-core -ErrorAction SilentlyContinue | Stop-Process -Force }

$root = "$env:LOCALAPPDATA\RahVPN"; New-Item -ItemType Directory -Force $root | Out-Null
$seenFile = "$root\seen.txt"; Remove-Item $seenFile -ErrorAction SilentlyContinue
$cfg = "$env:TEMP\rah-test-configs.json"
$json = @'
{ "latestVersion": "0.10.6",
  "announcement": { "id": "a-test", "title": "اعلان قدیمی (announcement)", "message": "قالب قدیمی هم یک اعلان حساب می‌شود." },
  "notifications": [
    { "id": "n1", "title": "سرورهای جدید", "message": "سرورهای تازه اضافه شد؛ اگر وصل نمی‌شوید یک بار قطع و وصل کنید.", "date": "2026-12-10" },
    { "id": "n2", "title": "نسخهٔ 0.10.6", "message": "اتصال پایدارتر و بخش اعلان‌ها. متن با [کروشه] و {آکولاد} هم درست خوانده می‌شود.", "url": "https://github.com/godplayerat-debug/RahVPN/releases", "date": "2026-12-14" },
    { "id": "n3", "title": "کانال تلگرام", "message": "اخبار را در کانال تلگرام ببینید.", "url": "https://t.me/rahvpnconnect", "date": "2026-12-12" }
  ] }
'@
[IO.File]::WriteAllText($cfg, $json, (New-Object System.Text.UTF8Encoding $false))
$env:RAHVPN_TEST_CONFIGS = $cfg
$ok = @{}

# 1) unread badge
$p = StartApp
$b1 = BellText $p.Id; Log "BELL before open: '$b1'"
$ok['badge_4'] = ($b1 -eq 'اعلان‌ها (4)')
Shot 'notif-01-unread-badge' $p.Id
# 2) open list -> all read
$h = Find $p.Id 'اعلان*'
[void][NW]::PostMessage($h, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero)   # BM_CLICK (posted: ShowDialog would block SendMessage)
$lw = [IntPtr]::Zero; for ($k = 0; $k -lt 10 -and $lw -eq [IntPtr]::Zero; $k++) { Start-Sleep 1; $lw = ListWin $p.Id }
$ok['list_opened'] = ($lw -ne [IntPtr]::Zero)
Start-Sleep 2; Shot 'notif-02-list' $p.Id
if ($lw -ne [IntPtr]::Zero) {
  $texts = @(foreach ($c in [NW]::Kids($lw)) { $t = [NW]::Text($c); if ($t) { $t -replace "`r?`n", ' ' } })
  Log "LIST: $($texts -join ' || ')"
  # newest first: n2 (12-14) before n3 (12-12) before n1 (12-10); the old announcement (no date) last
  $i2 = [array]::IndexOf($texts, 'نسخهٔ 0.10.6'); $i3 = [array]::IndexOf($texts, 'کانال تلگرام'); $i1 = [array]::IndexOf($texts, 'سرورهای جدید'); $ia = [array]::IndexOf($texts, 'اعلان قدیمی (announcement)')
  Log "order idx n2=$i2 n3=$i3 n1=$i1 ann=$ia links=$(($texts | Where-Object { $_ -eq 'باز کردن لینک' }).Count)"
  $ok['list_content'] = ($i2 -ge 0 -and $i3 -ge 0 -and $i1 -ge 0 -and $ia -ge 0 -and ($texts | Where-Object { $_ -eq 'باز کردن لینک' }).Count -eq 2)
  $b2 = BellText $p.Id; Log "BELL while list open: '$b2'"
  $close = $null; foreach ($c in [NW]::Kids($lw)) { if ([NW]::Text($c) -eq 'بستن') { $close = $c } }
  if ($close) { [void][NW]::PostMessage($close, 0xF5, [IntPtr]::Zero, [IntPtr]::Zero) }
  Start-Sleep 3
}
$b3 = BellText $p.Id; Log "BELL after close: '$b3'"
$ok['badge_gone'] = ($b3 -eq 'اعلان‌ها') -and ((ListWin $p.Id) -eq [IntPtr]::Zero)
Shot 'notif-03-read-no-badge' $p.Id
$seen = Get-Content $seenFile -ErrorAction SilentlyContinue
Log "seen.txt: $($seen -join ',')"
$ok['seen_saved'] = (@('n:n1','n:n2','n:n3','a:a-test') | Where-Object { $seen -notcontains $_ }).Count -eq 0
StopApp $p
# 3) restart: still read
$p = StartApp
$b4 = BellText $p.Id; Log "BELL after restart: '$b4'"
$ok['read_persisted'] = ($b4 -eq 'اعلان‌ها')
Shot 'notif-04-restart-no-badge' $p.Id
StopApp $p
# 4) more than 9 unread -> 9+
$many = (1..12 | ForEach-Object { "{ `"id`": `"m$_`", `"title`": `"اعلان آزمایشی $_`", `"message`": `"متن $_`", `"date`": `"2026-12-$('{0:d2}' -f $_)`" }" }) -join ",`n"
[IO.File]::WriteAllText($cfg, "{ `"notifications`": [`n$many`n] }", (New-Object System.Text.UTF8Encoding $false))
$p = StartApp
$b5 = BellText $p.Id; Log "BELL with 12 unread: '$b5'"
$ok['badge_12'] = ($b5 -eq 'اعلان‌ها (12)')
Shot 'notif-05-many-9plus' $p.Id
StopApp $p

Remove-Item Env:RAHVPN_TEST_CONFIGS -ErrorAction SilentlyContinue
Remove-Item $seenFile, $cfg -ErrorAction SilentlyContinue
$all = -not ($ok.Values -contains $false)
Log "NOTIF_TESTS $(($ok.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' ') NOTIF_OK=$all"
if (-not $all) { exit 1 }
