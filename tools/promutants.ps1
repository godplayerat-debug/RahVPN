# 0.12.2-pro-panels → 0.12.3 (BPB removed from Windows): each check of tools/protest must fail without the part it covers — the «گزینه‌های حرفه‌ای»
# switch / «پنل‌ها», the safe handling of what 0.12.2 saved for BPB, nothing BPB left in the app / build / CI, and the non-BPB fixes of the
# pro-panels rounds (free-config scan reasons / ports, TunCheck.Complete, sleep note, stamped log, WhereText, Q1 wait). ProSwitch.cs /
# FreeConfigScan.cs / FreeConfig.cs / TunCheck.cs / SingBoxConfig.cs / RaceProbe.cs / RaceJudge.cs / Methods.cs are compiled into protest from a
# mutated copy (-p:<Prop>=copy); Engines.cs / MainForm.cs / ProPanels.cs / RahVPN.csproj / the workflow are read as text (RAH_PRO_SRC=<rel>=<copy>, no rebuild).
# CI speed (0.12.2): -Shard k -Shards n runs every n-th mutant of the full ordered list starting at k (round-robin, deterministic);
# the ci-gate job checks that the shards together ran every mutant exactly once. Default = all mutants (unchanged).
param([string[]]$Only, [int]$Shard = 0, [int]$Shards = 1)
if ($Shards -lt 1 -or $Shard -lt 0 -or $Shard -ge $Shards) { "BAD SHARD $Shard/$Shards"; exit 1 }
$ErrorActionPreference = 'Stop'
$files = @{ psw = 'src/app/Rah/ProSwitch.cs'; scan = 'src/app/Rah/FreeConfigScan.cs'; tun = 'src/app/Rah/TunCheck.cs'; fc = 'src/app/Rah/FreeConfig.cs'; eng = 'src/app/Rah/Engines.cs'; mf = 'src/app/Rah/MainForm.cs'; pp = 'src/app/Rah/ProPanels.cs'; csproj = 'src/app/RahVPN.csproj'; yml = '.github/workflows/rahvpn.yml'; sb = 'src/app/Rah/SingBoxConfig.cs'; race = 'src/app/Rah/RaceProbe.cs'; judge = 'src/app/Rah/RaceJudge.cs'; me = 'src/app/Rah/Methods.cs' }
$props = @{ psw = 'ProSwitchSrc'; scan = 'FreeScanSrc'; tun = 'TunSrc'; fc = 'FreeSrc'; sb = 'SbSrc'; race = 'RaceSrc'; judge = 'JudgeSrc'; me = 'MethodsSrc' }
# 0.12.3: the 209 mutants of the removed BPB code (panel, Cloudflare deploy, pro features, BPB probe / exits / picker) are gone with it.
$mutants = [ordered]@{
  # 0.12.3: «گزینه‌های حرفه‌ای» switch (ProSwitch.cs, compiled in)
  'psw-default-on' = @('psw', 'try { return File.Exists(File_(root)) && ', 'try { return !File.Exists(File_(root)) || ')
  'psw-any-content-on' = @('psw', '.Any(l => l.Trim() == "pro.enabled=1")', '.Any(l => l.Trim() != "pro.enabled=0")')
  'psw-not-saved-off' = @('psw', '"pro.enabled=" + (on ? "1" : "0")', '"pro.enabled=1"')
  # 0.12.3: saved 0.12.2 BPB mode / data
  'psw-legacy-9-to-free' = @('psw', 'if (i == LegacyBpbMode) return Mode.Auto;', 'if (i == LegacyBpbMode) return Mode.Free;')
  'psw-unknown-clamped' = @('psw', 'return i >= 0 && i < modeCount && Enum.IsDefined(typeof(Mode), i) ? (Mode)i : Mode.Auto;', 'return (Mode)Math.Max(0, Math.Min(i, modeCount - 1));')
  'psw-modecount-ignored' = @('psw', 'i >= 0 && i < modeCount && ', 'i >= 0 && ')
  'psw-garbage-throws' = @('psw', 'if (!int.TryParse((saved ?? "").Trim(), out int i)) return Mode.Auto;', 'int i = int.Parse(saved.Trim());')
  'psw-clean-keeps-bpb' = @('psw', '		Dir(Path.Combine(root, "id", "bpb"));', '')
  'psw-clean-keeps-scanner-cache' = @('psw', '		Dir(Path.Combine(root, "bpb-warp"));', '')
  'psw-clean-keeps-xray-bpb' = @('psw', 'try { if (File.Exists(f)) { File.Delete(f); gone.Add(f); } } catch { }', '')
  'psw-clean-wrong-file' = @('psw', 'var f = Path.Combine(d, "xray-bpb.json");', 'var f = Path.Combine(d, "aether.toml");')
  'psw-clean-not-reported' = @('psw', '{ Directory.Delete(d, true); gone.Add(d); }', '{ Directory.Delete(d, true); }')
  'me-legacy-route-kept' = @('me', 'if (RouteKeys.Any(r => r.Key == key) && IsLegacyBpb(v)) { legacySs = true; SetRoute(key, null); }', 'if (false) { }')
  'me-legacy-never' = @('me', 'internal static bool IsLegacyBpb(string v) => string.Equals((v ?? "").Trim(), LegacyBpbRoute, StringComparison.OrdinalIgnoreCase);', 'internal static bool IsLegacyBpb(string v) => false;')
  'me-legacy-always' = @('me', 'internal static bool IsLegacyBpb(string v) => string.Equals((v ?? "").Trim(), LegacyBpbRoute, StringComparison.OrdinalIgnoreCase);', 'internal static bool IsLegacyBpb(string v) => true;')
  'mf-saved-mode-clamped' = @('mf', 'mode.SelectedIndex = (int)ProSwitch.SavedMode(s[0], ModeNames.Length);', 'mode.SelectedIndex = Math.Min(int.Parse(s[0]), ModeNames.Length - 1);')
  'mf-legacy-not-cleaned' = @('mf', 'if (ProSwitch.CleanLegacyBpb(Paths.Root).Length > 0) ((IProgress<string>)lg).Report(', 'if (false) ((IProgress<string>)lg).Report(')
  'mf-switch-after-mode' = @('mf', ('		SetPro(ProSwitch.Load(Paths.Root), false);' + "`n" + '		LoadSettings();'), ('		LoadSettings();' + "`n" + '		SetPro(ProSwitch.Load(Paths.Root), false);'))
  'mf-switch-saved-on-load' = @('mf', 'if (save) ProSwitch.Save(Paths.Root, on);', 'ProSwitch.Save(Paths.Root, on);')
  # 0.12.3: nothing BPB left in the engine / build / CI (read as text)
  'eng-wg-via-xray' = @('eng', 'string exe = "aether.exe";', 'string exe = "xray.exe";')
  'eng-wg-own-scan-missing' = @('eng', 'var scanTask = EndpointScan.RunAsync(need, RoutePlan.Nat64Prefixes, lv, ct);', 'var scanTask = Task.FromResult(0);')
  'eng-free-exit-ports-swapped' = @('eng', '["outline-free"] = (10848, 10876), ["direct-free"] = (10858, 10878) };', '["outline-free"] = (10858, 10878), ["direct-free"] = (10848, 10876) };')
  'csproj-old-version' = @('csproj', '<Version>0.12.3</Version>', '<Version>0.12.2</Version>')
  'ci-old-zip-names' = @('yml', 'RahVPN-0.12.3-test-Windows-x64.zip', 'RahVPN-0.12.2-test-Windows-x64.zip')
  'ci-xray-fork' = @('yml', 'XTLS/Xray-core/releases/download/v25.5.16/Xray-windows-64.zip', 'bia-pain-bache/Xray-core/releases/download/v25.5.16/Xray-windows-64.zip')
  'mf-menu-missing' = @('mf', 'kindMenu, proItem, new ToolStripSeparator()', 'kindMenu, new ToolStripSeparator()')
  'mf-tabs-always' = @('mf', 'tabMain.Visible = tabPanels.Visible = on;', 'tabMain.Visible = tabPanels.Visible = true;')
  'mf-off-keeps-panels' = @('mf', ('		if (!on) ShowSection(0);' + "`n" + ''), '')
  'mf-panels-over-body' = @('mf', ('		body.Visible = section == 0;' + "`n" + ''), '')
  'mf-section-without-switch' = @('mf', 'section = pro ? k : 0;', 'section = k;')
  'mf-panels-not-resized' = @('mf', '		if (panels != null) panels.Bounds = body.Bounds; // 0.12.2-pro-panels', '		// 0.12.2-pro-panels')
  'mf-diag-index' = @('mf', 'sb.AppendLine($"حالت: {mode.Items[Math.Max(0, mode.SelectedIndex)]} •', 'sb.AppendLine($"حالت: {ModeNames[Math.Max(0, mode.SelectedIndex)]} •')
  'ci-zip-without-pro' = @('yml', 'unit-race, unit-pro, unit-stab, unit-cf, unit-free]   # the universal', 'unit-race, unit-stab, unit-cf, unit-free]   # the universal')
  'tun-complete-ignored' = @('tun', '				if (Complete(sb.ToString())) break;', '')
  'tun-complete-no-length' = @('tun', 'int.TryParse(v, out int len) && len >= 0) return body.Length >= len;', 'int.TryParse(v, out int len) && len >= 0) return false;')
  'tun-complete-no-chunked' = @('tun', 'return body.StartsWith("0\r\n\r\n", StringComparison.Ordinal) || body.IndexOf("\r\n0\r\n\r\n", StringComparison.Ordinal) >= 0;', 'return false;')
  'tun-bodydone-fallback-removed' = @('tun', 'if (stage == "http" && !ct.IsCancellationRequested && BodyDone(sb.ToString())', 'if (false && BodyDone(sb.ToString())')
  'scan-tries-ignored' = @('scan', 'for (int tr = 0; tr < tries && !c2.IsCancellationRequested; tr++)', 'for (int tr = 0; tr < 3 && !c2.IsCancellationRequested; tr++)')
  'scan-tried-stage1-missing' = @('scan', '		foreach (var kv in hsSnap) if (kv.Value < 0) o.Tried.Add((kv.Key, -1, null, "دست‌دهی TCP/TLS جواب نداد: " + FreeProbe.HsText(kv.Value)));', '')
  'scan-tried-ok-as-fail' = @('scan', 'o.Tried.Add((order[i], good ? r.Ms : -1,', 'o.Tried.Add((order[i], -1,')
  'scan-gen204-any-status' = @('scan', 'return st == "204" ? (r.Ms, null) : (-1, "http " + st);', 'return (r.Ms, null);')
  'scan-gen204-wrong-host' = @('scan', 'internal const string Gen204Host = "www.gstatic.com", Gen204Path = "/generate_204";', 'internal const string Gen204Host = "www.cloudflare.com", Gen204Path = "/generate_204";')
  'sb-no-host-rule' = @('sb', 'string hostDns = hosts != null ?', 'string hostDns = false ?')
  'sb-host-rule-keeps-ips' = @('sb', ' || System.Net.IPAddress.TryParse(h, out _) ||', ' ||')
  'sb-host-rule-case' = @('sb', 'var h = (h0 ?? "").Trim().Trim(''['', '']'').TrimEnd(''.'').ToLowerInvariant();', 'var h = (h0 ?? "").Trim().Trim(''['', '']'').TrimEnd(''.'');')
  'sb-host-rule-direct-dns' = @('sb', '\"server\": \"dns-engine\" }}" : "";', '\"server\": \"dns-remote\" }}" : "";')
  'fc-engine-hosts-first-only' = @('fc', '.Take(1 + Backups).Select(l => l.Host)', '.Take(1).Select(l => l.Host)')
  'eng-hosts-not-wired' = @('eng', 'engineHosts: c.ServerHosts,', 'engineHosts: null,')
  'eng-free-hosts-not-set' = @('eng', '			ServerHosts = FreeConfig.EngineHosts(o.Ranked);', '			ServerHosts = null;')
  'eng-label-enum' = @('eng', 'آزمون عبور ترافیک سیستم ({TunCheck.Label(path, c.Free)}', 'آزمون عبور ترافیک سیستم ({path}')
  'pp-native-scroll' = @('pp', 'WrapContents = false, AutoScroll = false, RightToLeft = RightToLeft.Yes, Padding = new Padding(PagePad, 6, PagePad, 12)', 'WrapContents = false, AutoScroll = true, RightToLeft = RightToLeft.Yes, Padding = new Padding(PagePad, 6, PagePad, 12)')
  'pp-rows-too-wide' = @('pp', 'internal const int RowWidth = PageWidth - 2 * PagePad - 16;', 'internal const int RowWidth = PageWidth - 2 * PagePad - 8;')
  'tun-ip-answer-no-dns' = @('tun', 'if (!p.ViaName && !dnsOk) return CritDns', 'if (false) return CritDns')
  'pp-pad-under-thumb' = @('pp', 'internal const int PagePad = 8;', 'internal const int PagePad = 12;')
  'scan-socks-as-closed' = @('scan', '!local ? "socks"', '!local ? "closed"')
  'scan-method-refusal-as-closed' = @('scan', 'if (await ReadN(s, b, 2).ConfigureAwait(false) < 2 || b[1] != 0) return (-1, "", "xray");', 'if (await ReadN(s, b, 2).ConfigureAwait(false) < 2 || b[1] != 0) return (-1, "", "closed");')
  'scan-connect-refusal-as-closed' = @('scan', 'if (b[1] != 0) return (-1, "", "xray");', 'if (b[1] != 0) return (-1, "", "closed");')
  'scan-closed-as-timeout' = @('scan', ' : "closed"));', ' : "timeout"));')
  'scan-timeout-as-closed' = @('scan', '!local ? "socks" : cts.IsCancellationRequested ? "timeout"', '!local ? "socks" : false ? "timeout"')
  'scan-odd-ignored' = @('scan', 'static string Odd(StringBuilder sb) { var t = sb.ToString(); return t.StartsWith', 'static string Odd(StringBuilder sb) { var t = sb.ToString(); return null; return t.StartsWith')
  'scan-gen204-status-dropped' = @('scan', 'return st == "204" ? (r.Ms, null) : (-1, "http " + st);', 'return st == "204" ? (r.Ms, null) : (-1, null);')
  'scan-why-not-recorded' = @('scan', 'if (FreeProbe.IsFail(r.Loc) && Volatile.Read(ref enoughStop) == 0) why2[i] = r.Loc;', '')
  'scan-why-after-enough' = @('scan', 'if (FreeProbe.IsFail(r.Loc) && Volatile.Read(ref enoughStop) == 0) why2[i] = r.Loc;', 'if (FreeProbe.IsFail(r.Loc)) why2[i] = r.Loc;')
  'scan-summary-counts-cut' = @('scan', 'res2[i].Ms < 0 && (w != null || enoughStop == 0)', 'res2[i].Ms < 0')
  'scan-enough-not-flagged' = @('scan', '{ Volatile.Write(ref enoughStop, 1); c2.Cancel(); }', '{ c2.Cancel(); }')
  'scan-row-no-why' = @('scan', ' + (FreeProbe.WhyText(why2[i]) is string wt ? $" ({wt})" : "")', '')
  'scan-log-no-why' = @('scan', 'if (FreeConfigScan.WhySummary(', 'if (false && FreeConfigScan.WhySummary(')
  'scan-summary-order' = @('scan', '.OrderByDescending(x => x.Count())', '.OrderBy(x => x.Count())')
  'scan-whytext-empty' = @('scan', 'return t.Length == 0 ? null : t;', 'return t;')
  'scan-base-ignored' = @('scan', 'int scanBase = FreeConfig.PickScanBase(io.ScanBase, order.Count, io.PortFree ?? FreeConfig.PortFreeNow);', 'int scanBase = FreeConfig.ScanBasePort;')
  'scan-base-not-moved' = @('scan', 'int scanBase = FreeConfig.PickScanBase(io.ScanBase, order.Count, io.PortFree ?? FreeConfig.PortFreeNow);', 'int scanBase = io.ScanBase;')
  'scan-probe-old-port' = @('scan', 'io.Probe(scanBase + i,', 'io.Probe(FreeConfig.ScanBasePort + i,')
  'scan-download-old-port' = @('scan', 'io.Download(scanBase + i,', 'io.Download(FreeConfig.ScanBasePort + i,')
  'scan-config-old-port' = @('scan', 'FreeConfig.ScanConfig(order, scanBase)', 'FreeConfig.ScanConfig(order, FreeConfig.ScanBasePort)')
  'scan-move-not-logged' = @('scan', 'if (scanBase != io.ScanBase) o.Lines.Add(', 'if (false) o.Lines.Add(')
  'fc-pick-no-move' = @('fc', 'int b = want + k * ScanRangeStep;', 'int b = want;')
  'fc-pick-first-port-only' = @('fc', 'Enumerable.Range(b, Math.Max(1, count))', 'Enumerable.Range(b, 1)')
  'fc-pick-count-short' = @('fc', 'Enumerable.Range(b, Math.Max(1, count))', 'Enumerable.Range(b, Math.Max(1, count - 1))')
  'fc-pick-none-moved' = @('fc', ('		return want;' + "`n" + '	}' + "`n" + '	internal const int ScanRangeStep'), ('		return want + ScanRangeStep;' + "`n" + '	}' + "`n" + '	internal const int ScanRangeStep'))
  'fc-portfree-always' = @('fc', '{ var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port) { ExclusiveAddressUse = true }; l.Start(); l.Stop(); return true; }', '{ return true; }')
  'judge-sleep-sign' = @('judge', '(Biased() - b0) - (Unbiased() - u0)', '(Unbiased() - u0) - (Biased() - b0)')
  'judge-sleep-negative' = @('judge', 'Math.Max(0, (Biased() - b0) - (Unbiased() - u0))', '((Biased() - b0) - (Unbiased() - u0))')
  'judge-sleep-repeat' = @('judge', ('		noted = s;' + "`n" + ''), '')
  'judge-sleep-threshold' = @('judge', 'if (s - noted < NoteMs) return null;', 'if (s - noted <= 0) return null;')
  'eng-sleep-not-reported' = @('eng', ('				if (sleepWatch.NewSleepNote() is string slept) log.Report(slept);' + "`n" + ''), '')
  'mf-log-ui-time' = @('mf', 'logBox.AppendText($"{at:HH:mm:ss}  {m}\r\n");', 'logBox.AppendText($"{DateTime.Now:HH:mm:ss}  {m}\r\n");')
  'mf-file-ui-time' = @('mf', '$"{at:yyyy-MM-dd HH:mm:ss}  {m}\r\n"', '$"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {m}\r\n"')
  'mf-invoke-drops-time' = @('mf', 'BeginInvoke(new Action(() => LogAt(m, at)))', 'BeginInvoke(new Action(() => Log(m)))')
  'mf-progress-unstamped' = @('mf', 'var progress = LogProgress();', 'var progress = new Progress<string>(Log);')
  'mf-teardown-unstamped' = @('mf', 't.Teardown(LogProgress(), r)', 't.Teardown(new Progress<string>(Log), r)')
  'mf-stamp-late' = @('mf', 'public void Report(string m) => f.LogAt(m, DateTime.Now);', 'public void Report(string m) => f.BeginInvoke(new Action(() => f.LogAt(m, DateTime.Now)));')
  'ui5-eng-old-branch' = @('eng', 'string sel = Methods.Branch(method == "direct");', 'string sel = method == "outline" ? Methods.OutlineBranch : Methods.DirectBranch;')
  'ui5-where-empty-kept' = @('race', 'new[] { loc, colo }.Where(x => !string.IsNullOrWhiteSpace(x))', 'new[] { loc ?? "", colo ?? "" }')
  'ui5-where-untrimmed' = @('race', '.Select(x => x.Trim()).Append(', '.Append(')
  'ui5-eng-where-not-used' = @('eng', '({RaceProbe.WhereText(c.Trace.Loc, c.Trace.Colo, clock.Elapsed.TotalSeconds)})', '({c.Trace.Loc}، {c.Trace.Colo}، ثانیهٔ {clock.Elapsed.TotalSeconds:0.0} از «اتصال»)')
  'q1-eng-no-stamp' = @('eng', ('		TunTeardown.StampTeardown(DateTime.UtcNow);'), '')
  'q1-mf-manual-connect-no-ready-gate' = @('mf', ('			if (TunTeardown.RecentTeardown(TunTeardown.LastTeardownAt, DateTime.UtcNow)) await WaitAfterTeardownAsync(ct);'), '')
  'q1-mf-gate-after-race' = @('mf', 'bool ready = await TunTeardown.WaitReadyAsync(NetFix.Ready, TunTeardown.ReadyBeforeRaceMs, TunTeardown.ReadyGapMs, ct);', 'bool ready = true;')
  'q1-mf-not-ready-silent' = @('mf', 'if (!ready) Log(Err.Note(Err.NetNotReady,', 'if (false) Log(Err.Note(Err.NetNotReady,')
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
"SHARD $Shard/$Shards pro: total $($order.Count)"
$idx = -1
foreach ($m in $order) {
  $idx++; if (($idx % $Shards) -ne $Shard) { continue }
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
"SHARD $Shard/$Shards pro: ran $done of $($order.Count)"
if ($bad -gt 0) { "$bad PRO MUTANT(S) NOT KILLED"; exit 1 }
"ALL $done PRO MUTANTS KILLED"
exit 0
