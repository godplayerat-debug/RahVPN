# 0.11.6: each offscreen UI check (tools/uitest) must fail without the fix it covers. Builds tools/uitest against mutated copies of
# MainForm.cs / UiText.cs / Methods.cs (same scheme as stabmutants.ps1).
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'suite/mutsel.ps1'); Mut-Init 'ui' @('tools/uitest/*', 'tools/uimutants.ps1')   # CI: changed-files / shard selection (unset = all)
$files = @{ mf = 'src/app/Rah/MainForm.cs'; ui = 'src/app/Rah/UiText.cs'; me = 'src/app/Rah/Methods.cs'; ov = 'src/app/Rah/OrbitView.cs'; mode = 'src/app/Rah/Mode.cs'; cg = 'src/app/Rah/ConnectGate.cs' }
$props = @{ mf = 'MainFormSrc'; ui = 'UiTextSrc'; me = 'MethodsSrc'; ov = 'OrbitSrc'; mode = 'ModeSrc'; cg = 'ConnectGateSrc' }
$mutants = [ordered]@{
  'bidi-lri-pdi-boxes' = @('ui', 'return Latin.Replace(s, x => Rlm + x.Value + Rlm);', 'return Latin.Replace(s, x => "\u2066" + x.Value + "\u2069");')
  'bidi-no-marks' = @('ui', 'return Latin.Replace(s, x => Rlm + x.Value + Rlm);', 'return s;')
  'hints-full-description' = @('me', 'internal string Hint => Short ?? Desc;', 'internal string Hint => Desc;')
  'combo-native-disabled-look' = @('mf', ('		if (!Enabled)' + "`n" + '		{' + "`n" + '			using (var bg = new SolidBrush(BackColor))'), ('		if (false)' + "`n" + '		{' + "`n" + '			using (var bg = new SolidBrush(BackColor))'))
  'flag-centre-crop' = @('ui', '"fi" or "se" or "no" or "dk" or "is" or "ax" or "fo" => 0.37f,', '')
  'exit-note-not-drawn' = @('mf', 'if (note) using (var fN = Theme.F(7.5f))', 'if (false) using (var fN = Theme.F(7.5f))')
  'scroll-thumb-hidden' = @('mf', '		thumb.Visible = sc;', '		thumb.Visible = false;')
  'direct-exits-cut-to-one' = @('me', '		new("race", "خودکار (پیشنهادی)", "مستقیم بی‌سرور، Psiphon و (با IPv6) NAT64 با هم سنجیده می‌شوند؛ خروجی خارجی ترجیح دارد", "هر سه با هم؛ خروجی خارجی ترجیح دارد"),', '')
  'direct-ghost-dropped' = @('me', 'new(GhostPlan.Id, "از راه Ghostunnel (با سرور)"', 'new("ghostx", "از راه Ghostunnel (با سرور)"')
  'direct-default-serverless' = @('me', 'DirectBranch = "race", DirectStrategy', 'DirectBranch = "direct", DirectStrategy')
  'direct-psiphon-titled-direct' = @('me', 'new("psiphon", "از راه Psiphon (با سرور)",', 'new("psiphon", "مستقیم + Psiphon",')
  'direct-auto-hint-too-long' = @('me', ', "هر سه با هم؛ خروجی خارجی ترجیح دارد"),', '),')
  'direct-branch-not-loaded' = @('me', 'case "direct.branch": DirectBranch = Find(DirectModeBranches, v).Id; break;', 'case "direct.branch": break;')
  'scan-kind-not-loaded' = @('me', 'case "scan.kind": FullScan = ScanKind.Parse(v); sawFull = FullScan; break;', 'case "scan.kind": break;')
  'scan-kind-not-saved' = @('me', ('"connect.wait=" + ConnectSeconds,' + "`n" + '		"scan.kind=" + ScanKind.Format(FullScan), DefaultsKey + "=" + DefaultsVersion }'), '"connect.wait=" + ConnectSeconds, DefaultsKey + "=" + DefaultsVersion }')
  # 0.12.0-conn-time: new defaults for fresh installs / unset keys; saved values kept; connect.wait 10 / 15 / -10 round trip
  'conntime-wait-not-loaded' = @('me', 'case "connect.wait": ConnectSeconds = int.TryParse(v.Trim(), out int cw) ? ConnectWait.Valid(cw) : ConnectWait.Default; break;', 'case "connect.wait": break;')
  # 0.13.0-test2: 'conntime-old-wait-default', 'conntime-old-kind-default' and 'conntime-saved-auto-migrated' retired (equivalent: the defaults are
  # «خودکار» = 0 and quick scan = false again, so each mutant wrote the same value); replaced by the 0.12.x defaults coming back and the one-time migration lost
  'conntime-wait-default-30' = @('me', 'internal static int ConnectSeconds = ConnectWait.Default;', 'internal static int ConnectSeconds = 30;')
  'conntime-kind-default-full' = @('me', 'internal static bool FullScan = ScanKind.Default;', 'internal static bool FullScan = true;')
  'conntime-migration-lost' = @('me', '		if (migrate && sawFull) FullScan = ScanKind.Default;', '')
  'conntime-saved-wait-not-validated' = @('me', 'out int cw) ? ConnectWait.Valid(cw) : ConnectWait.Default; break;', 'out int cw) ? cw : ConnectWait.Default; break;')
  'scroll-ignores-wm-vscroll' = @('mf', '		if (m.Msg == WM_VSCROLL)', '		if (false)')
  # 0.13.0-ui: «خورشید» view (owner 2026-12-27: full screen, simple, low CPU)
  'orbit-frames-while-hidden' = @('ov', '		if (!visible) return 0;                 // 0 = timer stopped', '')
  'orbit-reduce-motion-ignored' = @('ov', '		if (reduceMotion) return busy ? 200 : 0; // only the busy pulse, at 5 fps', '')
  'orbit-idle-not-slowed' = @('ov', 'return idleSeconds > 60 ? 200 : 80;', 'return 80;')
  'orbit-numbers-rtl' = @('ov', 'internal static bool Rtl(string s) { if (s == null) return false; foreach', 'internal static bool Rtl(string s) { if (s != null) return true; foreach')
  'orbit-ghostunnel-missing' = @('ov', '(9, "VPN فایرفاکس"), (10, "Ghostunnel"),', '(9, "VPN فایرفاکس"),')
  'orbit-wg-planets-missing' = @('ov', ' (11, "Windscribe"), (12, "Proton"), (13, "Veilora"), (14, "کانفیگ رایگان هوشمند"), (15, "VPN Gate"), (16, "TunnelBear"), // batch 2; Veilora; کانفیگ رایگان هوشمند = 14', ' (14, "کانفیگ رایگان هوشمند"), // batch 2; Veilora; کانفیگ رایگان هوشمند = 14')
  'orbit-not-paused-on-hover' = @('ov', 'paused ? phase : (phase', 'false ? phase : (phase')
  'orbit-hit-too-small' = @('ov', 'Math.Max(18, radii[i] + 8)', '(double)radii[i]')
  'orbit-back-label-on-sun' = @('ov', '=> !front && Math.Abs(planet.X - sun.X) < sunR * 0.95f', '=> false && Math.Abs(planet.X - sun.X) < sunR * 0.95f')
  'orbit-flag-not-copied' = @('ov', 'if (value != null) flag = new Bitmap(value);', 'flag = value;')
  'orbit-paint-error-escapes' = @('ov', 'catch (Exception) { PaintErrors++; try { e.Graphics.Clear(Color.Black); } catch { } }', 'catch (Exception) { throw; }')
  # Outline / manual Cloudflare route removed: saved-mode migration (modes=2) + legacy outline.* / cf.* keys
  'savedmode-no-shift' = @('mode', 'return saved > 5 ? saved - 1 : saved;', 'return saved;')
  'savedmode-outline-kept' = @('mode', 'if (saved == 5) return (int)Mode.Foreign;', 'if (saved == 5) return 5;')
  'savedmode-marker-ignored' = @('mode', 'if (current) return saved >= 0 && saved <= (int)Mode.TunnelBear ? saved : (int)Mode.Foreign; // SmartAi = 14 (appended; 0..13 unchanged)', '')
  # Veilora deferred (owner 2026-12-30): flipping the feature flag must break the hidden-method checks
  'veilora-feature-disabled' = @('mode', 'internal const bool Enabled = true;', 'internal const bool Enabled = false;')
  'legacy-outline-no-resave' = @('me', 'if (key.StartsWith("outline.", StringComparison.Ordinal) || key.StartsWith("cf.", StringComparison.Ordinal)) legacyOutline = true;', 'if (key.StartsWith("outlinex.", StringComparison.Ordinal)) legacyOutline = true;')
  'legacy-outline-route-kept' = @('me', 'foreach (var k in route.Keys.Where(k => k.StartsWith("outline.", StringComparison.Ordinal) || k.StartsWith("cf.", StringComparison.Ordinal)).ToList()) { route.TryRemove(k, out _); legacyOutline = true; }', '')
  'planet-foreign-long-name' = @('ov', '(1, "خروجی غیرایرانی")', '(1, "خروجی خارجی")')
  'connecting-jargon' = @('ui', 'Mode.Windscribe => "Windscribe: وصل شدن به سرور…",', 'Mode.Windscribe => "Windscribe: اتصال با کانفیگ WireGuard…",')
  'orbit-background-missing' = @('ov', 'GetManifestResourceStream("Rah.orbit-bg.jpg")', 'GetManifestResourceStream("Rah.orbit-bg-missing.jpg")')
  # planet clicks: single must not switch a live connection; double on the just-selected method must still switch
  'planet-single-switches' = @('cg', 'intent == PickIntent.Single ? (same ? PickAction.ToggleDrawer : PickAction.Select)', 'intent == PickIntent.Single ? (same ? PickAction.ToggleDrawer : live ? PickAction.Switch : PickAction.Select)')
  'planet-double-blocked-by-selected' = @('cg', 'live && sameLive ? PickAction.Already', 'live && (same || sameLive) ? PickAction.Already')
}
$bad = 0
foreach ($m in $mutants.GetEnumerator()) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  if (-not (Mut-Want $files[$m.Value[0]])) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Ui-$($m.Key).cs"
  [IO.File]::WriteAllText($f, $src.Replace($pat, $m.Value[2]), (New-Object Text.UTF8Encoding $false))
  $out = dotnet run --project tools/uitest/uitest.csproj --configfile NuGet.Config "-p:$($props[$kind])=$f" 2>&1
  if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String 'FAIL ' | Select-Object -First 1))" }
}
Mut-Summary
if ($bad -gt 0) { exit 1 }
"ALL UI MUTANTS KILLED"
exit 0
