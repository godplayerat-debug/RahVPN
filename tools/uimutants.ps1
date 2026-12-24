# 0.11.6: each offscreen UI check (tools/uitest) must fail without the fix it covers. Builds tools/uitest against mutated copies of
# MainForm.cs / UiText.cs / Methods.cs (same scheme as stabmutants.ps1).
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
$files = @{ mf = 'src/app/Rah/MainForm.cs'; ui = 'src/app/Rah/UiText.cs'; me = 'src/app/Rah/Methods.cs'; pp = 'src/app/Rah/ProPanels.cs' }
$props = @{ mf = 'MainFormSrc'; ui = 'UiTextSrc'; me = 'MethodsSrc'; pp = 'ProPanelsSrc' }
$mutants = [ordered]@{
  'bidi-lri-pdi-boxes' = @('ui', 'return Latin.Replace(s, x => Rlm + x.Value + Rlm);', 'return Latin.Replace(s, x => "\u2066" + x.Value + "\u2069");')
  'bidi-no-marks' = @('ui', 'return Latin.Replace(s, x => Rlm + x.Value + Rlm);', 'return s;')
  'hints-full-description' = @('me', 'internal string Hint => Short ?? Desc;', 'internal string Hint => Desc;')
  'combo-native-disabled-look' = @('mf', ('		if (!Enabled)' + "`n" + '		{' + "`n" + '			using (var bg = new SolidBrush(BackColor))'), ('		if (false)' + "`n" + '		{' + "`n" + '			using (var bg = new SolidBrush(BackColor))'))
  'flag-centre-crop' = @('ui', '"fi" or "se" or "no" or "dk" or "is" or "ax" or "fo" => 0.37f,', '')
  'exit-note-not-drawn' = @('mf', 'if (note) using (var fN = Theme.F(7.5f))', 'if (false) using (var fN = Theme.F(7.5f))')
  'scroll-thumb-hidden' = @('mf', '		thumb.Visible = sc;', '		thumb.Visible = false;')
  'direct-exits-cut-to-one' = @('me', '		new("race", "خودکار (پیشنهادی)", "مستقیم بی‌سرور، Psiphon و (با IPv6) NAT64 با هم سنجیده می‌شوند؛ خروجی خارجی ترجیح دارد", "هر سه با هم؛ خروجی خارجی ترجیح دارد"),', '')
  'direct-default-serverless' = @('me', 'DirectBranch = "race", OutlineTlsId', 'DirectBranch = "direct", OutlineTlsId')
  'direct-psiphon-titled-direct' = @('me', 'new("psiphon", "از راه Psiphon (با سرور)",', 'new("psiphon", "مستقیم + Psiphon",')
  'direct-auto-hint-too-long' = @('me', ', "هر سه با هم؛ خروجی خارجی ترجیح دارد"),', '),')
  'direct-branch-not-loaded' = @('me', 'case "direct.branch": DirectBranch = Find(All(DirectModeBranches), v).Id; break;', 'case "direct.branch": break;')
  'scan-kind-not-loaded' = @('me', 'case "scan.kind": FullScan = ScanKind.Parse(v); break;', 'case "scan.kind": break;')
  'scan-kind-not-saved' = @('me', ('"connect.wait=" + ConnectSeconds,' + "`n" + '		"scan.kind=" + ScanKind.Format(FullScan) }'), '"connect.wait=" + ConnectSeconds }')
  # 0.12.0-conn-time: new defaults for fresh installs / unset keys; saved values kept; connect.wait 10 / 15 / -10 round trip
  'conntime-wait-not-loaded' = @('me', 'case "connect.wait": ConnectSeconds = int.TryParse(v.Trim(), out int cw) ? ConnectWait.Valid(cw) : ConnectWait.Default; break;', 'case "connect.wait": break;')
  'conntime-old-wait-default' = @('me', 'internal static int ConnectSeconds = ConnectWait.Default;', 'internal static int ConnectSeconds = 0;')
  'conntime-old-kind-default' = @('me', 'internal static bool FullScan = ScanKind.Default;', 'internal static bool FullScan = false;')
  'conntime-saved-auto-migrated' = @('me', 'case "connect.wait": ConnectSeconds = int.TryParse(v.Trim(), out int cw) ? ConnectWait.Valid(cw) : ConnectWait.Default; break;', 'case "connect.wait": ConnectSeconds = int.TryParse(v.Trim(), out int cw) && cw != 0 ? ConnectWait.Valid(cw) : ConnectWait.Default; break;')
  'scroll-ignores-wm-vscroll' = @('mf', '		if (m.Msg == WM_VSCROLL)', '		if (false)')
  # 0.12.2-pro-panels (owner screenshot 15:5x): «پنل‌ها» rows cut on the left/right, light list in the dark theme
  # 0.12.2-ui polish (gui shots 51530504359 / uitest renders): same margin both sides, no empty status gaps, chosen mark on the right
  'panels-margins-uneven' = @('pp', 'internal const int RowWidth = PageWidth - 2 * PagePad - 16;', 'internal const int RowWidth = PageWidth - 2 * PagePad - 40;')
  'panels-empty-hint-shown' = @('pp', ', Visible = t != "" };', ' };')
  'list-mark-left' = @('pp', 'new Rectangle(inner.Right - mw, b.Y + 1, mw, half)', 'new Rectangle(inner.X, b.Y + 1, mw, half)')
  'panels-rows-too-wide' = @('pp', 'internal const int RowWidth = PageWidth - 2 * PagePad - 16;', 'internal const int RowWidth = PageWidth - 2 * PagePad - 8;')
  'panels-native-scroll' = @('pp', 'scroll = new ScrollBody { Dock = DockStyle.Fill, BackColor = Theme.Bg, RightToLeft = RightToLeft.No, TabStop = false, Name = "panelsScroll" };', 'scroll = new ScrollBody { Dock = DockStyle.Fill, BackColor = Theme.Bg, RightToLeft = RightToLeft.No, TabStop = false, Name = "panelsScroll", AutoScroll = true };')
  'list-native-rows' = @('pp', 'DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = RowH;', 'DrawMode = DrawMode.Normal; ItemHeight = RowH;')
  'list-light-rows' = @('pp', 'using (var bg = new SolidBrush(sel ? Theme.Mix(Theme.Surface, Theme.Accent, 0.35f) : Theme.Surface)) g.FillRectangle(bg, b);', 'using (var bg = new SolidBrush(sel ? Theme.Mix(Theme.Surface, Theme.Accent, 0.35f) : Color.White)) g.FillRectangle(bg, b);')
  'list-one-line' = @('pp', 'if (it is Row r) return ((r.Chosen ? "● " : "○ ") + r.Top, r.Bottom,', 'if (it is Row r) return ((r.Chosen ? "● " : "○ ") + r.Top + " • " + r.Bottom, null,')
}
$bad = 0
foreach ($m in $mutants.GetEnumerator()) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Ui-$($m.Key).cs"
  [IO.File]::WriteAllText($f, $src.Replace($pat, $m.Value[2]), (New-Object Text.UTF8Encoding $false))
  $out = dotnet run --project tools/uitest/uitest.csproj --configfile NuGet.Config "-p:$($props[$kind])=$f" 2>&1
  if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String 'FAIL ' | Select-Object -First 1))" }
}
if ($bad -gt 0) { exit 1 }
"ALL UI MUTANTS KILLED"
exit 0
