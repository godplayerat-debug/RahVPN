# 0.12.1-opera: each «Opera» exit check (tools/operatest) must fail without the part it covers. OperaProxy.cs / Methods.cs / RoutePlan.cs are
# compiled into operatest from a mutated copy (-p:<Prop>=copy); Engines.cs / MainForm.cs / Errors.cs / the workflow are read as text
# (RAH_OPERA_SRC=<rel>=<copy>, no rebuild).
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
$files = @{ op = 'src/app/Rah/OperaProxy.cs'; methods = 'src/app/Rah/Methods.cs'; rp = 'src/app/Rah/RoutePlan.cs'; eng = 'src/app/Rah/Engines.cs'; mf = 'src/app/Rah/MainForm.cs'; err = 'src/app/Rah/Errors.cs'; yml = '.github/workflows/rahvpn.yml' }
$props = @{ op = 'OperaSrc'; methods = 'MethodsSrc'; rp = 'RoutePlanSrc' }
$mutants = [ordered]@{
  # OperaPlan
  'region-default-as' = @('op', 'internal const string DefaultRegion = "EU";', 'internal const string DefaultRegion = "AS";')
  'region-case-sensitive' = @('op', 'var c = (saved ?? "").Trim().ToUpperInvariant();', 'var c = (saved ?? "").Trim();')
  'region-any-accepted' = @('op', 'return Regions.Any(r => r.Code == c) ? c : DefaultRegion;', 'return c == "" ? DefaultRegion : c;')
  'region-am-missing' = @('op', '		("AM", "آمریکا", "سرورهای Opera در قارهٔ آمریکا"),' + "`n", '')
  'args-no-proxy' = @('op', ' -proxy socks5://127.0.0.1:{via}', '')
  'args-proxy-own-port' = @('op', '-proxy socks5://127.0.0.1:{via} ', '-proxy socks5://127.0.0.1:{port} ')
  'args-bootstrap-doh' = @('op', ' -bootstrap-dns= ', ' ')
  'args-bind-all' = @('op', '-bind-address 127.0.0.1:{port}', '-bind-address 0.0.0.0:{port}')
  'args-no-socks-mode' = @('op', ' -socks-mode', '')
  'args-region-ignored' = @('op', '$"-country {Region(region)} -socks-mode', '$"-country EU -socks-mode')
  'via-wrong' = @('op', 'return int.TryParse(e < 0 ? rest : rest.Substring(0, e), out int p) ? p : 0;', 'return 0;')
  'port-clash-wg' = @('op', 'WarpPort = 10936,', 'WarpPort = 10813,')
  'allports-missing-via' = @('op', 'OutlineVia, DirectVia, DirectVia + 1, HybridUpVia, HybridUpVia + 1 };', 'DirectVia, DirectVia + 1, HybridUpVia, HybridUpVia + 1 };')
  'start-too-short' = @('op', 'internal const int StartSec = 150;', 'internal const int StartSec = 30;')
  'no-extra-deadline' = @('op', 'internal const int ExtraSec = 150;', 'internal const int ExtraSec = 0;')
  'chosen-in-auto' = @('op', '		_ => false,' + "`n" + '	};' + "`n" + '	internal static int ExtraFor', '		Mode.Auto => true,' + "`n" + '		_ => false,' + "`n" + '	};' + "`n" + '	internal static int ExtraFor')
  'chosen-no-hybrid-direct' = @('op', 'route("hybrid.warp") == Id || route("hybrid.direct") == Id', 'route("hybrid.warp") == Id')
  'chosen-masque-key-wrong' = @('op', 'Mode.Masque => route("masque.route") == Id,', 'Mode.Masque => route("wg.route") == Id,')
  'chosen-direct-uses-outline' = @('op', 'Mode.Direct => directBranch == Id,', 'Mode.Direct => outlineBranch == Id,')
  'extra-always' = @('op', '=> Chosen(m, outlineBranch, directBranch, route) ? ExtraSec : 0;', '=> ExtraSec;')
  'exit-iran-ok' = @('op', '		return l != "IR";', '		return true;')
  'exit-unknown-ok' = @('op', 'if (l.Length != 2 || l == "XX" || l == "T1") return false;', 'if (l.Length == 0) return false;')
  'exit-case-sensitive' = @('op', 'var l = (loc ?? "").Trim().ToUpperInvariant();', 'var l = (loc ?? "").Trim();')
  'title-direct' = @('op', '+ " + Opera";', '+ " + مستقیم";')
  # RoutePlan
  'rp-warp-opera-ignored' = @('rp', '		if (sel == OperaId && hasOpera) { l.Add(', '		if (false) { l.Add(')
  'rp-warp-no-opera-port' = @('rp', 'new PlanItem("wg", "--wg", 10813) { OperaPort = OperaWarpPort }', 'new PlanItem("wg", "--wg", 10813)')
  'rp-masque-h3' = @('rp', 'new PlanItem("masque", "--masque --h2", 10812) { OperaPort = OperaWarpPort }', 'new PlanItem("masque", "--masque", 10812) { OperaPort = OperaWarpPort }')
  'rp-warp-without-exe' = @('rp', 'if (sel == OperaId && hasOpera) {', 'if (sel == OperaId) {')
  'rp-warp-opera-in-auto' = @('rp', '			if (wg) l.Add(new PlanItem("wg", "--wg", 10813));', '			if (wg) l.Add(new PlanItem("wg", "--wg", 10813) { OperaPort = OperaWarpPort });')
  'rp-hybrid-no-opera' = @('rp', 'if (hasOpera) { l.Add(new PlanItem("hybrid-wg", "--wg", p[0]) { OperaPort = OperaHybridWarpPort }); break; }', 'if (hasOpera) { l.Add(new PlanItem("hybrid-wg", "--wg", p[0])); break; }')
  'rp-hybrid-port' = @('rp', 'OperaHybridWarpPort = 10938', 'OperaHybridWarpPort = 10936')
  'rp-branches-race-too' = @('rp', 'else if (sel == OperaId) { l.Add(OperaId); return l; }', 'else if (sel == OperaId) { l.Add(OperaId); l.Add("pure"); return l; }')
  'rp-branches-opera-ignored' = @('rp', '		else if (sel == OperaId) { l.Add(OperaId); return l; }' + "`n", '')
  'rp-branches-in-auto' = @('rp', '		if (autoMode) sel = "legacy";', '		if (autoMode) { sel = "legacy"; l.Add(OperaId); }')
  'rp-up-no-opera' = @('rp', '		OperaId => new PlanItem("hybrid-up-opera", "", OperaHybridUpPort) { OperaPort = OperaHybridUpPort },' + "`n", '')
  'rp-up-label' = @('rp', ': upstreamName.EndsWith("-opera") ? "Opera (به‌جای مستقیم)"', ': upstreamName.EndsWith("-opera") ? "مستقیم"')
  # Methods
  'methods-no-option-warp' = @('methods', '		new(OperaRoute, "Opera از داخل WARP",', '		new("opera-x", "Opera از داخل WARP",')
  'methods-no-option-branches' = @('methods', '		new(OperaRoute, "Opera", "خروج از سرورهای رایگان Opera', '		new("opera-x", "Opera", "خروج از سرورهای رایگان Opera')
  'methods-no-option-hybrid-direct' = @('methods', '		new(OperaRoute, "از راه Opera", "این سهم', '		new("opera-x", "از راه Opera", "این سهم')
  'methods-opera-first' = @('methods', '		new("race", "خودکار (پیشنهادی)", "مستقیم واقعی (بدون سرور)', '		new(OperaRoute, "Opera", "مستقیم نیست"), new("race", "خودکار (پیشنهادی)", "مستقیم واقعی (بدون سرور)')
  'methods-title-direct' = @('methods', 'new(OperaRoute, "از راه Opera (با سرور)",', 'new(OperaRoute, "Opera مستقیم",')
  'methods-region-default' = @('methods', 'internal static string OperaRegion = "EU";', 'internal static string OperaRegion = "AM";')
  'methods-region-not-saved' = @('methods', '		.Append(OperaRegionKey + "=" + OperaRegion) // 0.12.1-opera' + "`n", '')
  'methods-region-not-loaded' = @('methods', 'case OperaRegionKey: OperaRegion = ', 'case "opera.region.old": OperaRegion = ')
  'methods-region-any' = @('methods', '(orr == "EU" || orr == "AS" || orr == "AM") ? orr : "EU"', 'orr != "" ? orr : "EU"')
  # Engines (text)
  'eng-not-run' = @('eng', '		if (Opera) return await RunOperaAsync(ct); // 0.12.1-opera' + "`n", '')
  'eng-region-ignored' = @('eng', 'args = OperaPlan.Args(port, under.Port, Methods.OperaRegion);', 'args = OperaPlan.Args(port, under.Port, "EU");')
  'eng-not-foreign' = @('eng', '		Foreign = true; // only a verified non-Iranian exit is accepted (OperaPlan.ExitOk)', '		Foreign = false;')
  'eng-warp-no-opera' = @('eng', '		return OperaOver(it, c);', '		return c;')
  'eng-warp-no-exe-check' = @('eng', 'File.Exists(Paths.Engine("xray.exe")), File.Exists(Paths.Engine(OperaPlan.Exe))))', 'File.Exists(Paths.Engine("xray.exe")), true))')
  'eng-hybrid-up-psiphon' = @('eng', 'OperaPlan.HybridUpVia, OperaPlan.HybridUpVia, false, "-direct-strategy auto", "")', 'OperaPlan.HybridUpVia, OperaPlan.HybridUpVia, false, "-direct-strategy auto", "--psiphon-only")')
  'eng-branch-psiphon' = @('eng', 'new Candidate($"{method}-opera-via", op.Helper, op.Helper, v6, ea, "")', 'new Candidate($"{method}-opera-via", op.Helper, op.Helper, v6, ea, psb)')
  'eng-branch-no-exe-check' = @('eng', '						if (!File.Exists(Paths.Engine(OperaPlan.Exe))) continue;' + "`n", '')
  'eng-bypass-nat64' = @('eng', 'OperaBranch = name.EndsWith("-opera-via"); if (OperaBranch) Nat64 = false;', 'OperaBranch = name.EndsWith("-opera-via");')
  'eng-bypass-checks-exit' = @('eng', '			if (OperaBranch) { Stage = "راه عبور آماده؛ Opera از داخل آن"; Took = sw.Elapsed; return true; }' + "`n", '')
  'eng-opera-first' = @('eng', '			if (!await Under.RunAsync(ct)) { Why = Under.Why ?? Err.Note(Err.OperaNoStart, Under.Name + " وصل نشد"); return false; }' + "`n" + '			Stage = $"Opera ({OperaPlan.Title(Methods.OperaRegion)}) از داخل {Under.Name}";' + "`n" + '			if (!Spawn(ct)) return false;', '			Stage = $"Opera ({OperaPlan.Title(Methods.OperaRegion)}) از داخل {Under.Name}";' + "`n" + '			if (!Spawn(ct)) return false;' + "`n" + '			if (!await Under.RunAsync(ct)) { Why = Under.Why ?? Err.Note(Err.OperaNoStart, Under.Name + " وصل نشد"); return false; }')
  'eng-no-exit-check' = @('eng', '				if (!OperaPlan.ExitOk(t.Loc))', '				if (false)')
  'eng-fixed-window' = @('eng', 'while (ow.Elapsed.TotalSeconds < OperaPlan.StartSec)', 'while (ow.Elapsed.TotalSeconds < 30)')
  'eng-under-death-ignored' = @('eng', '				if (!Under.EngineAlive) { Why =', '				if (false) { Why =')
  'eng-alive-ignores-under' = @('eng', '		&& (Under == null || Under.EngineAlive); // 0.12.1-opera', '		; // 0.12.1-opera')
  'eng-restart-skips-under' = @('eng', '		Under?.Restart(attempt);', '		')
  'eng-udp' = @('eng', '!FreeBranch && !Opera; // 0.12.1-opera', '!FreeBranch; // 0.12.1-opera')
  'eng-tun-warp-rule' = @('eng', 'c.Free || c.FreeBranch || c.Opera)', 'c.Free || c.FreeBranch)')
  'eng-no-deadline' = @('eng', 'if (operaExtra > 0) { deadline += TimeSpan.FromSeconds(operaExtra);', 'if (operaExtra > 0) {')
  'eng-ports-not-freed' = @('eng', 'foreach (var c in all.Where(c => c.Hybrid || c.Opera)) ports.UnionWith(OperaPlan.AllPorts);', 'foreach (var c in all.Where(c => c.Hybrid)) ports.UnionWith(OperaPlan.AllPorts);')
  'eng-v6-bypass-skips-under' = @('eng', '.SelectMany(c => c.Under != null ? new[] { c, c.Under } : new[] { c })) // 0.12.1-opera', ') // 0.12.1-opera')
  'eng-scan-not-under' = @('eng', '		if (Under != null) { await Under.PrepareBpbAsync(ct); return; }', '		')
  'eng-no-missing-check' = @('eng', '			throw new RahException(Err.EngineMissing, OperaPlan.Exe);', '			{ }')
  'eng-title' = @('eng', ': Opera ? OperaPlan.TitleOver(', ': Opera && false ? OperaPlan.TitleOver(')
  'eng-no-cleanup-name' = @('eng', ', "warpscout", "opera-proxy" };', ', "warpscout" };')
  'err-no-text' = @('err', '		[OperaWrongExit] = "خروجی Opera غیرایرانی نبود",' + "`n", '')
  # MainForm (text)
  'ui-row-everywhere' = @('mf', 'operaShown = operaCombo != null && OperaPlan.Chosen(m, Methods.OutlineBranch, Methods.DirectBranch, Methods.Route);', 'operaShown = operaCombo != null;')
  'ui-row-not-laid-out' = @('mf', '		if (operaCombo != null && operaShown) Row(operaLbl, operaCombo, operaDesc); // 0.12.1-opera' + "`n", '')
  'ui-region-not-saved' = @('mf', '		Methods.OperaRegion = OperaPlan.Region((operaCombo.SelectedItem as Opt)?.Id);' + "`n" + '		Methods.Save();', '		Methods.OperaRegion = OperaPlan.Region((operaCombo.SelectedItem as Opt)?.Id);')
  'ui-shown-not-saved' = @('mf', 'var os = Methods.Find(OperaRegions, OperaPlan.Region(Methods.OperaRegion));', 'var os = OperaRegions[0];')
  'ui-not-locked' = @('mf', ' if (operaCombo != null) operaCombo.Enabled = on; }', ' }')
  'ui-cap-not-extended' = @('mf', '		  if (ox > 0) cap.CancelAfter(', '		  if (false) cap.CancelAfter(')
  'ui-not-hooked' = @('mf', '		operaCombo.SelectedIndexChanged += (s, e) => OperaChanged();' + "`n", '')
  # workflow (text)
  'ci-no-pin' = @('yml', 'Pin engines/opera-proxy.exe 7ac851f4836b5c94e73543e48cf0032987b86ac5c63f98952a81c5a05ddcaf4e', '')
  'ci-no-arm64' = @('yml', 'Pin op.exe 418784e5e70b67ae5af4dba08233ecd54bb515ae4c7287f808b7b0179466053b', '')
  'ci-no-licence' = @('yml', "'opera-proxy.exe','opera-proxy.LICENSE-MIT.txt','opera-proxy.NOTICE.md'", "'opera-proxy.exe'")
  'ci-no-flag-check' = @('yml', "'-bootstrap-dns','-init-retry-interval','-country') {", "'-country') {")
  'ci-zip-without-opera' = @('yml', 'unit-race, unit-opera, unit-stab, unit-cf, unit-free]   # the universal', 'unit-race, unit-stab, unit-cf, unit-free]   # the universal')
}
$proj = 'tools/operatest/operatest.csproj'
$cfg = 'NuGet.Config'
dotnet build $proj --configfile $cfg -nologo -v q 2>&1 | Out-Null
$base = dotnet run --no-build --project $proj 2>&1
if ($LASTEXITCODE -ne 0) { "REAL SOURCE FAILS operatest:"; $base | Select-String 'FAIL'; exit 1 }
$bad = 0; $done = 0
$env:RAH_OPERA_STOPFIRST = '1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) 'rah-operamut'; New-Item -ItemType Directory $tmp -Force | Out-Null
$order = @($mutants.GetEnumerator() | Where-Object { -not $props[$_.Value[0]] }) + @($mutants.GetEnumerator() | Where-Object { $props[$_.Value[0]] })
foreach ($m in $order) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path $tmp "Opera-$($m.Key)$([IO.Path]::GetExtension($files[$kind]))"
  Set-Content -Path $f -Value $src.Replace($pat, $m.Value[2]) -NoNewline -Encoding utf8
  $done++
  if ($props[$kind]) {
    $env:RAH_OPERA_SRC = ''
    $out = dotnet run --project $proj --configfile $cfg "-p:$($props[$kind])=$f" 2>&1
    if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  } else {
    $env:RAH_OPERA_SRC = "$($files[$kind])=$f"
    $out = dotnet run --no-build --project $proj 2>&1
    $env:RAH_OPERA_SRC = ''
  }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String '^FAIL ' | Select-Object -First 1))" }
}
dotnet build $proj --configfile $cfg -nologo -v q 2>&1 | Out-Null
$env:RAH_OPERA_STOPFIRST = ''
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
if ($bad -gt 0) { "$bad OPERA MUTANT(S) NOT KILLED"; exit 1 }
"ALL $done OPERA MUTANTS KILLED"
exit 0
