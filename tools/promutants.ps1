# 0.12.2-pro-panels: each «گزینه‌های حرفه‌ای» / «پنل‌ها» / «کانفیگ‌های BPB» check (tools/protest) must fail without the part it covers. BpbPanel.cs /
# FreeConfigScan.cs are compiled into protest from a mutated copy (-p:<Prop>=copy); Engines.cs / MainForm.cs / ProPanels.cs / UiText.cs / Errors.cs /
# RahVPN.csproj / the workflow are read as text (RAH_PRO_SRC=<rel>=<copy>, no rebuild).
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
$files = @{ bpb = 'src/app/Rah/BpbPanel.cs'; scan = 'src/app/Rah/FreeConfigScan.cs'; eng = 'src/app/Rah/Engines.cs'; mf = 'src/app/Rah/MainForm.cs'; pp = 'src/app/Rah/ProPanels.cs'; ui = 'src/app/Rah/UiText.cs'; err = 'src/app/Rah/Errors.cs'; csproj = 'src/app/RahVPN.csproj'; yml = '.github/workflows/rahvpn.yml' }
$props = @{ bpb = 'BpbSrc'; scan = 'FreeScanSrc' }
$mutants = [ordered]@{
  'pin-wrong-sha' = @('bpb', 'internal const string ScriptSha256 = "5f411c31573542a609d5172a3d2230cd8c84e709166e68dfe7211504d7634598";', 'internal const string ScriptSha256 = "0000000000000000000000000000000000000000000000000000000000000000";')
  'pin-not-checked' = @('bpb', 'internal static string Checked(byte[] b) => PinOk(b) ? Encoding.UTF8.GetString(b) : null;', 'internal static string Checked(byte[] b) => Encoding.UTF8.GetString(b);')
  'pro-default-on' = @('bpb', 'try { return File.Exists(ProFile(root)) && File.ReadAllLines(ProFile(root)).Any(l => l.Trim() == "pro.enabled=1"); } catch { return false; }', 'try { return !File.Exists(ProFile(root)) || File.ReadAllLines(ProFile(root)).Any(l => l.Trim() == "pro.enabled=1"); } catch { return false; }')
  'pro-any-content-on' = @('bpb', '.Any(l => l.Trim() == "pro.enabled=1")', '.Any(l => l.Trim() != "pro.enabled=0")')
  'pro-not-saved-off' = @('bpb', '"pro.enabled=" + (on ? "1" : "0")', '"pro.enabled=1"')
  'effective-bpb-without-switch' = @('bpb', 'if (saved == (int)Mode.Bpb) return pro ? Mode.Bpb : Mode.Auto;', 'if (saved == (int)Mode.Bpb) return Mode.Bpb;')
  'effective-bpb-to-free' = @('bpb', 'if (saved == (int)Mode.Bpb) return pro ? Mode.Bpb : Mode.Auto;', 'if (saved == (int)Mode.Bpb) return pro ? Mode.Bpb : Mode.Free;')
  'port-clash-free' = @('bpb', 'internal const int EnginePort = 10898;', 'internal const int EnginePort = 10890;')
  'token-url-no-kv' = @('bpb', '"workers_kv_storage:edit" }', '"workers_kv_storage:read" }')
  'token-url-user-again' = @('bpb', '"workers_kv_storage:edit" };', '"workers_kv_storage:edit", "user_details:read" };')
  'json-escape-quote' = @('bpb', 'if (ch == ''"'') sb.Append("\\\"");', 'if (false) sb.Append("\\\"");')
  'json-no-unicode' = @('bpb', 'case ''u'': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber)); i += 4; break;', 'case ''u'': sb.Append(''u''); break;')
  'verify-inactive-ok' = @('bpb', 'if (!t.Ok || Get(t.Result, "status") as string != "active")', 'if (!t.Ok)')
  'verify-short-token-sent' = @('bpb', 'if (token.Length < 20) { v.Why = TokenBad + "|توکن کوتاه یا خالی است"; return v; }', '')
  'verify-not-trimmed' = @('bpb', 'token = (token ?? "").Trim();', 'token = token ?? "";')
  'verify-no-accounts-ok' = @('bpb', 'if (v.Accounts.Count == 0) { v.Why = AccountBad', 'if (false) { v.Why = AccountBad')
  'verify-email-optional' = @('bpb', 'if (!IsEmail(v.Email)) { v.Why = AccountBad', 'if (false) { v.Why = AccountBad')
  'verify-email-case' = @('bpb', 'v.Email = (email ?? "").Trim().ToLowerInvariant();', 'v.Email = (email ?? "").Trim();')
  'verify-ignores-typed-email' = @('bpb', 'v.Email = (email ?? "").Trim().ToLowerInvariant();', 'v.Email = "";')
  'verify-requires-user' = @('bpb', 'v.Email = (email ?? "").Trim().ToLowerInvariant();', 'var u0 = await Call(io, token, "GET", "/user", null, ct).ConfigureAwait(false); if (!u0.Ok) { v.Why = AccountBad + "|" + u0.Error; return v; } v.Email = (email ?? "").Trim().ToLowerInvariant();')
  'verify-user-always-called' = @('bpb', 'if (v.Email == "")', 'if (true)')
  'call-no-cf-message' = @('bpb', 'err = string.Join("؛ ", es.Select(', 'err = "HTTP " + r.Status; if (false) err = string.Join("؛ ", es.Select(')
  'call-http-error-ok' = @('bpb', 'bool ok = Get(o, "success") is bool s && s && r.Status >= 200 && r.Status < 300;', 'bool ok = r.Status >= 200 && r.Status < 300 || r.Status == 400;')
  'call-no-bearer' = @('bpb', 'Url = Api + path, Token = token,', 'Url = Api + path, Token = null,')
  'uuid-not-v4' = @('bpb', 'c[12] = ''4''; c[16] = hx[8 + io.Rand(4)];', 'c[16] = hx[8 + io.Rand(4)];')
  'uuid-no-variant' = @('bpb', 'c[12] = ''4''; c[16] = hx[8 + io.Rand(4)];', 'c[12] = ''4'';')
  'password-no-digit-check' = @('bpb', 'if (p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit)) return p;', 'return p;')
  'path-fixed-length' = @('bpb', 'int n = min + io.Rand(max - min + 1);', 'int n = min;')
  'worker-name-prefix' = @('bpb', 'internal static string WorkerName(Io io) => "rah-bpb-" + Rnd(io, NameChars, 8, 8);', 'internal static string WorkerName(Io io) => "rah_bpb_" + Rnd(io, NameChars, 8, 8);')
  'subdomain-not-created' = @('bpb', '			var mk = await Call(io, token, "PUT", a + "/workers/subdomain"', '			var mk = await Call(io, token, "GET", a + "/workers/subdomain"')
  'kv-not-created' = @('bpb', 'var kv = await Call(io, token, "POST", a + "/storage/kv/namespaces"', 'var kv = await Call(io, token, "GET", a + "/storage/kv/namespaces"')
  'kv-binding-name' = @('bpb', '\"name\":\"kv\",\"namespace_id\":', '\"name\":\"KV\",\"namespace_id\":')
  'no-nodejs-compat' = @('bpb', ',\"compatibility_flags\":[\"nodejs_compat\"]', ',\"compatibility_flags\":[]')
  'service-worker-format' = @('bpb', '"{\"main_module\":\"worker.js\",', '"{\"body_part\":\"worker.js\",')
  'script-not-module' = @('bpb', 'Content-Type: application/javascript+module\r\n', 'Content-Type: application/javascript\r\n')
  'settings-env-style' = @('bpb', 'sb.Append("const EMBEDED_SETTINGS = ").Append(SettingsJson(s)).Append('';'');', 'sb.Append("const SETTINGS = ").Append(SettingsJson(s)).Append('';'');')
  'settings-no-token' = @('bpb', ',\"apiToken\":" + J(s.Token)', ',\"apiToken\":" + J("")')
  'settings-wrong-domain' = @('bpb', 'Path = Rnd(io, PathChars, 16, 32), Domain = host };', 'Path = Rnd(io, PathChars, 16, 32), Domain = sd };')
  'script-no-junk' = @('bpb', 'int n = 50 + io.Rand(101);', 'int n = 0;')
  'worker-not-appended' = @('bpb', ('		sb.Append(worker);' + "`n" + ''), '')
  'subdomain-route-off' = @('bpb', '"/subdomain", "{\"enabled\":true}"', '"/subdomain", "{\"enabled\":false}"')
  'subdomain-route-skipped' = @('bpb', ('		if (!on.Ok) { Fail("روشن کردن workers.dev", on.Error); return d; }' + "`n" + ''), ('		on = new Reply { Ok = true };' + "`n" + '		if (!on.Ok) { Fail("روشن کردن workers.dev", on.Error); return d; }' + "`n" + ''))
  'password-not-in-kv' = @('bpb', '"/values/pwd", null, ct, Encoding.UTF8.GetBytes(pw), "text/plain"', '"/values/password", null, ct, Encoding.UTF8.GetBytes(pw), "text/plain"')
  'password-json' = @('bpb', 'Encoding.UTF8.GetBytes(pw), "text/plain"', 'Encoding.UTF8.GetBytes(J(pw)), "application/json"')
  'upload-failure-ignored' = @('bpb', ('		if (!up.Ok) { Fail("بارگذاری اسکریپت", up.Error); return d; }' + "`n" + ''), '')
  'no-worker-still-deploys' = @('bpb', 'if (string.IsNullOrEmpty(worker)) { Fail(', 'if (false) { Fail(')
  'sub-url-normal' = @('bpb', '"/sub/raw?app=xray";', '"/sub/normal?app=clash";')
  'panel-url-unescaped' = @('bpb', 'internal string Url => "https://" + Host + "/" + Uri.EscapeDataString(Path) + "/panel";', 'internal string Url => "https://" + Host + "/panel";')
  'cf-token-not-saved' = @('bpb', '"cf.token=" + token,', '"cf.token=",')
  'sub-http-allowed' = @('bpb', '|| !url.Trim().StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return', '|| false) return')
  'sub-error-ignored' = @('bpb', 'if (r == null || r.Status < 200 || r.Status >= 300) return', 'if (r == null) return')
  'sub-empty-ok' = @('bpb', 'if (FreeConfig.ParseAll(r.Body).Count == 0) return', 'if (false) return')
  'scan-given-still-fetches' = @('scan', 'var files = given != null ? new string[0] : FreeConfig.FilesFor(cc);', 'var files = FreeConfig.FilesFor(cc);')
  'scan-given-ignored' = @('scan', ('		if (given != null) foreach (var l in given) if (l != null && keys.Add(l.Key)) links.Add(l);' + "`n" + ''), '')
  'eng-bpb-in-auto' = @('eng', ('		if (m == Mode.Bpb)' + "`n" + '		{' + "`n" + '			if (File.Exists(Paths.Engine("xray.exe"))) l.Add(new Candidate(true, "bpb", BpbPanel.EnginePort) { BpbConfigs = true });' + "`n" + '			return l;' + "`n" + '		}'), ('		if (m == Mode.Bpb || m == Mode.Auto)' + "`n" + '		{' + "`n" + '			if (File.Exists(Paths.Engine("xray.exe"))) l.Add(new Candidate(true, "bpb", BpbPanel.EnginePort) { BpbConfigs = true });' + "`n" + '		}'))
  'eng-bpb-free-port' = @('eng', 'new Candidate(true, "bpb", BpbPanel.EnginePort) { BpbConfigs = true }', 'new Candidate(true) { BpbConfigs = true }')
  'eng-not-run' = @('eng', ('		if (BpbConfigs) return await RunBpbAsync(ct);' + "`n" + ''), '')
  'eng-free-lists' = @('eng', 'var o = await FreeConfigScan.RunAsync(io, "", budget, ct, links, BpbPanel.ProbeTries);', 'var o = await FreeConfigScan.RunAsync(io, "", budget, ct);')
  'eng-no-config-check' = @('eng', 'if (links.Count == 0) { Why = Err.Note(BpbPanel.NoConfigs,', 'if (false) { Why = Err.Note(BpbPanel.NoConfigs,')
  'eng-exit-unchecked' = @('eng', 'if (!FreeConfig.ExitOk("", t.Loc))', 'if (false)')
  'eng-shared-config-file' = @('eng', 'var cfg = Path.Combine(dir, "xray-bpb.json");', 'var cfg = Path.Combine(dir, "xray-free.json");')
  'eng-title-free' = @('eng', 'BaseTitle => BpbConfigs ? BpbPanel.ModeTitle : Free', 'BaseTitle => Free')
  'eng-no-xray-check' = @('eng', ('		if (mode == Mode.Bpb && !File.Exists(Paths.Engine("xray.exe"))) throw new RahException(Err.EngineMissing, "xray.exe"); // 0.12.2-pro-panels' + "`n" + ''), '')
  'mf-menu-missing' = @('mf', 'kindMenu, proItem, new ToolStripSeparator()', 'kindMenu, new ToolStripSeparator()')
  'mf-default-checked' = @('mf', '{ CheckOnClick = true, Checked = false, ToolTipText = BpbPanel.ProHint', '{ CheckOnClick = true, Checked = true, ToolTipText = BpbPanel.ProHint')
  'mf-switch-after-mode' = @('mf', ('SetPro(BpbPanel.LoadPro(Paths.Root), false);' + "`n" + '		LoadSettings();'), ('LoadSettings();' + "`n" + '		SetPro(BpbPanel.LoadPro(Paths.Root), false);'))
  'mf-chip-always' = @('mf', 'bpbChip.Visible = on; tabMain.Visible', 'bpbChip.Visible = true; tabMain.Visible')
  'mf-tabs-always' = @('mf', 'tabMain.Visible = tabPanels.Visible = on;', 'tabMain.Visible = tabPanels.Visible = true;')
  'mf-off-keeps-bpb' = @('mf', ('		if (!on && mode.SelectedIndex == (int)Mode.Bpb) mode.SelectedIndex = 0;' + "`n" + ''), '')
  'mf-off-keeps-panels' = @('mf', ('		if (!on) ShowSection(0);' + "`n" + ''), '')
  'mf-saved-on-load' = @('mf', 'if (save) BpbPanel.SavePro(Paths.Root, on);', 'BpbPanel.SavePro(Paths.Root, on);')
  'mf-saved-bpb-ignores-switch' = @('mf', 'mode.SelectedIndex = (int)BpbPanel.Effective(int.Parse(s[0]), pro, mode.Items.Count);', 'mode.SelectedIndex = int.Parse(s[0]);')
  'mf-no-mode-item' = @('mf', '		mode.Items.Add(BpbPanel.ModeName);', '		//')
  'mf-panels-over-body' = @('mf', ('		body.Visible = section == 0;' + "`n" + ''), '')
  'mf-section-without-switch' = @('mf', 'section = pro ? k : 0;', 'section = k;')
  'mf-panels-not-resized' = @('mf', '		if (panels != null) panels.Bounds = body.Bounds; // 0.12.2-pro-panels', '		// 0.12.2-pro-panels')
  'mf-layout-ignores-switch' = @('mf', 'design[pro ? chips[chips.Length - 1] : chips[chips.Length - 2]]', 'design[chips[chips.Length - 1]]')
  'mf-note-direct' = @('mf', 'if (bp) { int nb = BpbPanel.LoadConfigs(BpbPanel.Dir(Paths.Root)).Count; outlineNote.Text = BpbPanel.ModeNote', 'if (bp) { int nb = BpbPanel.LoadConfigs(BpbPanel.Dir(Paths.Root)).Count; outlineNote.Text = "مستقیم"')
  'mf-diag-index' = @('mf', 'sb.AppendLine($"حالت: {mode.Items[Math.Max(0, mode.SelectedIndex)]} •', 'sb.AppendLine($"حالت: {ModeNames[Math.Max(0, mode.SelectedIndex)]} •')
  'ui-connecting-generic' = @('ui', ('		Mode.Bpb => "کانفیگ‌های BPB: آزمون کانفیگ‌های پنل شما…", // 0.12.2-pro-panels' + "`n" + ''), '')
  'pp-deploy-before-accept' = @('pp', 'deployBtn.Visible = deployState.Visible = accepted;', 'deployBtn.Visible = deployState.Visible = true;')
  'pp-token-not-saved' = @('pp', ('			BpbPanel.SaveCf(Dir, token.Text.Trim(), v.Accounts[0].Id, v.Email);' + "`n" + ''), '')
  'pp-panel-not-saved' = @('pp', ('			BpbPanel.SavePanel(Dir, d.Panel);' + "`n" + ''), '')
  'pp-unpinned-script' = @('pp', 'cf.Email, BpbPanel.BundledWorker(),', 'cf.Email, null,')
  'pp-no-paste' = @('pp', 'var (added, total) = BpbPanel.AddConfigs(Dir, text ?? "");', 'var (added, total) = (0, 0);')
  'err-no-text' = @('err', ('		[BpbNoneWorked] = "هیچ کانفیگ BPB جواب نداد",' + "`n" + ''), '')
  'csproj-not-embedded' = @('csproj', '<EmbeddedResource Include="bpb\worker.js" LogicalName="Rah.bpb.worker.js" />', '')
  'csproj-old-version' = @('csproj', '<Version>0.12.2</Version>', '<Version>0.12.0</Version>')
  'ci-no-licence' = @('yml', '''BPB-Worker-Panel.LICENSE-GPL-3.0.txt'',''BPB-Worker-Panel.NOTICE.md'') {', ') {')
  'ci-zip-without-pro' = @('yml', 'unit-race, unit-pro, unit-stab, unit-cf, unit-free]   # the universal', 'unit-race, unit-stab, unit-cf, unit-free]   # the universal')
  'configs-dup-added' = @('bpb', 'if (at.TryGetValue(k, out int i)) { if (have[i].Raw != l.Raw) { have[i] = l; changed = true; } continue; }', 'if (false && at.TryGetValue(k, out int i)) { continue; }')
  'configs-refetch-not-updated' = @('bpb', 'if (have[i].Raw != l.Raw) { have[i] = l; changed = true; }', '{ }')
  'configs-key-with-path' = @('bpb', '.Where(x => x != "" && !x.StartsWith("path=", StringComparison.OrdinalIgnoreCase))', '.Where(x => x != "")')
  'configs-key-sni-case' = @('bpb', '.Select(x => x.StartsWith("sni=", StringComparison.OrdinalIgnoreCase) ? x.ToLowerInvariant() : x)', '.Select(x => x)')
  'configs-key-with-name' = @('bpb', 'var raw = l.Raw ?? ""; int h = raw.IndexOf(''#''); if (h >= 0) raw = raw.Substring(0, h);', 'var raw = l.Raw ?? "";')
  'configs-not-saved' = @('bpb', 'if (changed) { Directory.CreateDirectory(dir); File.WriteAllLines(', 'if (false) { Directory.CreateDirectory(dir); File.WriteAllLines(')
}
$proj = 'tools/protest/protest.csproj'
$cfg = 'NuGet.Config'
dotnet build $proj --configfile $cfg -nologo -v q 2>&1 | Out-Null
$base = dotnet run --no-build --project $proj 2>&1
if ($LASTEXITCODE -ne 0) { "REAL SOURCE FAILS protest:"; $base | Select-String 'FAIL'; exit 1 }
$bad = 0; $done = 0
$env:RAH_PRO_STOPFIRST = '1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) 'rah-promut'; New-Item -ItemType Directory $tmp -Force | Out-Null
$order = @($mutants.GetEnumerator() | Where-Object { -not $props[$_.Value[0]] }) + @($mutants.GetEnumerator() | Where-Object { $props[$_.Value[0]] })
foreach ($m in $order) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path $tmp "Pro-$($m.Key)$([IO.Path]::GetExtension($files[$kind]))"
  Set-Content -Path $f -Value $src.Replace($pat, $m.Value[2]) -NoNewline -Encoding utf8
  $done++
  if ($props[$kind]) {
    $env:RAH_PRO_SRC = ''
    $out = dotnet run --project $proj --configfile $cfg "-p:$($props[$kind])=$f" 2>&1
    if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  } else {
    $env:RAH_PRO_SRC = "$($files[$kind])=$f"
    $out = dotnet run --no-build --project $proj 2>&1
    $env:RAH_PRO_SRC = ''
  }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String '^FAIL ' | Select-Object -First 1))" }
}
dotnet build $proj --configfile $cfg -nologo -v q 2>&1 | Out-Null
$env:RAH_PRO_STOPFIRST = ''
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
if ($bad -gt 0) { "$bad PRO MUTANT(S) NOT KILLED"; exit 1 }
"ALL $done PRO MUTANTS KILLED"
exit 0
