# 0.12.1: each network-memory / fast-path check (tools/nettest) must fail without the part it covers. NetMemory.cs is compiled into nettest
# from a mutated copy (-p:NetMemorySrc=copy); Engines.cs / MainForm.cs / NetWatch.cs / the workflow are read as text (RAH_NET_SRC=<rel>=<copy>,
# no rebuild). Same scheme as freemutants.ps1; RAH_NET_STOPFIRST=1 stops each run at its first failing check.
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
$files = @{ nm = 'src/app/Rah/NetMemory.cs'; eng = 'src/app/Rah/Engines.cs'; mf = 'src/app/Rah/MainForm.cs'; nw = 'src/app/Rah/NetWatch.cs'; yml = '.github/workflows/rahvpn.yml' }
$props = @{ nm = 'NetMemorySrc' }
$mutants = [ordered]@{
  # ── NetMemory: which network ──
  'key-ssid-ignored' = @('nm', '		if (string.IsNullOrEmpty(ssid)) return k;', '		return k;')
  'key-ssid-in-file-name' = @('nm', 'return k + "-w" + string.Concat(h.Take(4).Select(b => b.ToString("x2")));', 'return k + "-w" + ssid;')
  'key-unsafe-chars' = @('nm', 'var k = new string((uplinkId ?? "").Where(c => char.IsLetterOrDigit(c) || c == ''-'').ToArray());', 'var k = uplinkId ?? "";')
  'key-no-default' = @('nm', 'k = k.Length == 0 ? "default" :', 'k = k.Length == 0 ? "" :')
  'key-not-cut' = @('nm', ': k.Length > 64 ? k.Substring(0, 64) : k;', ': k;')
  'label-ssid-not-cut' = @('nm', 'var s = ssid.Length > 18 ? ssid.Substring(0, 17) + "…" : ssid;', 'var s = ssid;')
  'label-adapter-not-trimmed' = @('nm', ': adapterName.Trim();', ': adapterName;')
  'ssid-bssid-matched' = @('nm', 'var ssid = kv.FirstOrDefault(x => x.K == "SSID").V;', 'var ssid = kv.FirstOrDefault(x => x.K.EndsWith("SSID")).V;')
  'ssid-any-adapter' = @('nm', ('			if (!kv.Any(x => string.Equals(x.V, adapterName.Trim(), StringComparison.OrdinalIgnoreCase))) continue;' + "`n"), '')
  'ssid-adapter-case' = @('nm', 'string.Equals(x.V, adapterName.Trim(), StringComparison.OrdinalIgnoreCase)', 'string.Equals(x.V, adapterName.Trim(), StringComparison.Ordinal)')
  'ssid-colon-cut' = @('nm', 'int i = l.IndexOf('':'');', 'int i = l.LastIndexOf('':'');')
  # ── NetMemory: the record ──
  'ok-not-counted' = @('nm', 'r.Ok++; r.FailRow = 0; r.LastOk = now;', 'r.FailRow = 0; r.LastOk = now;')
  'ok-failrow-kept' = @('nm', 'r.Ok++; r.FailRow = 0; r.LastOk = now;', 'r.Ok++; r.LastOk = now;')
  'ok-time-not-stamped' = @('nm', 'r.Ok++; r.FailRow = 0; r.LastOk = now;', 'r.Ok++; r.FailRow = 0;')
  'ok-title-overwritten-by-null' = @('nm', 'r.Title = title ?? r.Title ?? name;', 'r.Title = title ?? name;')
  'ok-no-name-recorded' = @('nm', ('		if (string.IsNullOrEmpty(name)) return;' + "`n" + '		var r = b.Find(name);' + "`n" + '		if (r == null)'), ('		var r = b.Find(name);' + "`n" + '		if (r == null)'))
  'ok-no-cap' = @('nm', ('		if (b.Recs.Count > Keep) b.Recs.Remove(b.Recs.OrderBy(x => x.LastOk).First(x => x != r));' + "`n"), '')
  'ok-evicts-newest' = @('nm', 'b.Recs.OrderBy(x => x.LastOk).First(x => x != r)', 'b.Recs.OrderByDescending(x => x.LastOk).First(x => x != r)')
  'ok-evicts-current' = @('nm', 'b.Recs.OrderBy(x => x.LastOk).First(x => x != r)', 'b.Recs.OrderBy(x => x.LastOk).First()')
  'keep-more' = @('nm', 'internal const int Keep = 12;', 'internal const int Keep = 13;')
  'fail-not-counted' = @('nm', '		r.FailRow++; r.LastFail = now;', '		r.LastFail = now;')
  'fail-time-lost' = @('nm', '		r.FailRow++; r.LastFail = now;', '		r.FailRow++;')
  'fail-adds-record' = @('nm', ('		var r = b.Find(name); if (r == null) return;' + "`n" + '		r.FailRow++;'), ('		var r = b.Find(name); if (r == null) { r = new Rec { Name = name }; b.Recs.Add(r); }' + "`n" + '		r.FailRow++;'))
  # ── file format ──
  'parse-dup-kept' = @('nm', ' || b.Find(p[1]) != null) continue;', ') continue;')
  'parse-empty-name' = @('nm', 'p[0] != "m" || p[1].Length == 0 ||', 'p[0] != "m" ||')
  'parse-negative-kept' = @('nm', ' || ok < 0 || fr < 0) continue;', ') continue;')
  'parse-other-tag' = @('nm', 'if (p.Length != 7 || p[0] != "m" ||', 'if (p.Length != 7 ||')
  'parse-label-lost' = @('nm', 'if (l.StartsWith("label=")) { b.Label = l.Substring(6); continue; }', 'if (l.StartsWith("label=")) continue;')
  'format-not-cleaned' = @('nm', 'static string Clean(string s) => (s ?? "").Replace("|", "/").Replace("\n", " ").Replace("\r", " ");', 'static string Clean(string s) => s ?? "";')
  'format-label-always' = @('nm', '(b.Label != null ? new[] { "label=" + Clean(b.Label) } : new string[0])', 'new[] { "label=" + Clean(b.Label) }')
  'update-label-cleared' = @('nm', '			if (label != null) b.Label = label;', '			b.Label = label;')
  'update-not-saved' = @('nm', 'File.WriteAllText(FileOf(dir, key), Format(b), new UTF8Encoding(false));', '')
  'update-bom' = @('nm', 'File.WriteAllText(FileOf(dir, key), Format(b), new UTF8Encoding(false));', 'File.WriteAllText(FileOf(dir, key), Format(b), new UTF8Encoding(true));')
  # ── best ──
  'usable-old-ok' = @('nm', ' && now - r.LastOk < (long)MaxAge.TotalSeconds', '')
  'usable-failrow-ignored' = @('nm', ' && r.FailRow < MaxFailRow', '')
  'usable-never-ok' = @('nm', 'r != null && r.Ok > 0 &&', 'r != null &&')
  'usable-future-trusted' = @('nm', ' && now >= r.LastOk - 300;', ';')
  'maxage-7-days' = @('nm', 'internal static readonly TimeSpan MaxAge = TimeSpan.FromDays(14);', 'internal static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);')
  'maxfail-3' = @('nm', 'internal const int MaxFailRow = 2;', 'internal const int MaxFailRow = 3;')
  'best-most-successes' = @('nm', '.OrderByDescending(r => r.LastOk).ThenByDescending(r => r.Ok)', '.OrderByDescending(r => r.Ok).ThenByDescending(r => r.LastOk)')
  'best-tie-ignored' = @('nm', '.OrderByDescending(r => r.LastOk).ThenByDescending(r => r.Ok)', '.OrderByDescending(r => r.LastOk)')
  'best-ignores-allowed' = @('nm', 'Usable(r, now) && (allowed == null || allowed(r.Name))', 'Usable(r, now)')
  'text-one-line' = @('nm', '({b.Label ?? "این شبکه"})\n{t}', '({b.Label ?? "این شبکه"}): {t}')
  'text-no-label-default' = @('nm', '({b.Label ?? "این شبکه"})', '({b.Label})')
  'text-name-twice' = @('nm', 'string t = string.IsNullOrEmpty(r.Title) || r.Title == r.Name ? r.Name : $"{r.Title} ({r.Name})";', 'string t = $"{r.Title} ({r.Name})";')
  # ── FastPath ──
  'fast-full-scan' = @('nm', 'if (best == null || fullScan || mode == Mode.Free', 'if (best == null || mode == Mode.Free')
  'fast-free-mode' = @('nm', ' || mode == Mode.Free || mode == Mode.Psiphon', ' || mode == Mode.Psiphon')
  'fast-psiphon-mode' = @('nm', ' || mode == Mode.Psiphon || mode == Mode.Hybrid) return null;', ' || mode == Mode.Hybrid) return null;')
  'fast-hybrid-mode' = @('nm', ' || mode == Mode.Hybrid) return null;', ') return null;')
  'fast-not-planned' = @('nm', ('		if (c.Name == null || c.Psiphon || c.Free || c.Hybrid) return null;' + "`n" + '		return c.Name;'), ('		if (c.Psiphon || c.Free || c.Hybrid) return null;' + "`n" + '		return best.Name;'))
  'fast-psiphon-engine' = @('nm', 'if (c.Name == null || c.Psiphon || c.Free || c.Hybrid) return null;', 'if (c.Name == null || c.Free || c.Hybrid) return null;')
  'fast-free-engine' = @('nm', 'if (c.Name == null || c.Psiphon || c.Free || c.Hybrid) return null;', 'if (c.Name == null || c.Psiphon || c.Hybrid) return null;')
  'fast-hybrid-engine' = @('nm', 'if (c.Name == null || c.Psiphon || c.Free || c.Hybrid) return null;', 'if (c.Name == null || c.Psiphon || c.Free) return null;')
  'takes-not-first' = @('nm', 'connected == preferred && firstConnected && raceSec <= WindowSec;', 'connected == preferred && raceSec <= WindowSec;')
  'takes-no-window' = @('nm', 'connected == preferred && firstConnected && raceSec <= WindowSec;', 'connected == preferred && firstConnected;')
  'takes-window-exclusive' = @('nm', 'firstConnected && raceSec <= WindowSec;', 'firstConnected && raceSec < WindowSec;')
  'takes-any-method' = @('nm', 'preferred != null && connected == preferred && firstConnected', 'preferred != null && firstConnected')
  'window-20' = @('nm', '	internal const int WindowSec = 12;', '	internal const int WindowSec = 20;')
  # ── FastResume ──
  'resume-no-probe' = @('nm', '=> connected ? Act.Probe : connecting ? Act.RestartConnect : Act.None;', '=> connecting ? Act.RestartConnect : Act.None;')
  'resume-no-restart' = @('nm', '=> connected ? Act.Probe : connecting ? Act.RestartConnect : Act.None;', '=> connected ? Act.Probe : Act.None;')
  'sleep-retry-cancelled' = @('nm', '=> failed && !cancelled && sleptMs >= SleepRetryMs;', '=> failed && sleptMs >= SleepRetryMs;')
  'sleep-retry-not-failed' = @('nm', '=> failed && !cancelled && sleptMs >= SleepRetryMs;', '=> !cancelled && sleptMs >= SleepRetryMs;')
  'sleep-retry-any-sleep' = @('nm', '=> failed && !cancelled && sleptMs >= SleepRetryMs;', '=> failed && !cancelled;')
  'sleep-retry-exclusive' = @('nm', 'sleptMs >= SleepRetryMs;', 'sleptMs > SleepRetryMs;')
  'kick-no-window' = @('nm', ' || now - kickAt.Value > TimeSpan.FromSeconds(WindowSec)) return Act.None;', ') return Act.None;')
  'kick-before-ok' = @('nm', 'if (!kickAt.HasValue || now < kickAt.Value ||', 'if (!kickAt.HasValue ||')
  'kick-window-exclusive' = @('nm', 'now - kickAt.Value > TimeSpan.FromSeconds(WindowSec)', 'now - kickAt.Value >= TimeSpan.FromSeconds(WindowSec)')
  'kick-never-reconnect' = @('nm', 'return uplinkNow != null && connUplink != null && uplinkNow != connUplink ? Act.Reconnect : Act.Recover;', 'return Act.Recover;')
  'kick-always-reconnect' = @('nm', 'return uplinkNow != null && connUplink != null && uplinkNow != connUplink ? Act.Reconnect : Act.Recover;', 'return Act.Reconnect;')
  'kick-unknown-reconnect' = @('nm', 'return uplinkNow != null && connUplink != null && uplinkNow != connUplink ?', 'return uplinkNow != connUplink ?')
  'resume-window-60' = @('nm', '	internal const int WindowSec = 30;', '	internal const int WindowSec = 60;')
  # ── WarmPlan ──
  'warm-same-family-first' = @('nm', 'return ok.FirstOrDefault(b => RaceJudge.Family(name(b)) != fam) ?? ok.FirstOrDefault();', 'return ok.FirstOrDefault();')
  'warm-other-family-only' = @('nm', 'return ok.FirstOrDefault(b => RaceJudge.Family(name(b)) != fam) ?? ok.FirstOrDefault();', 'return ok.FirstOrDefault(b => RaceJudge.Family(name(b)) != fam);')
  'warm-active-allowed' = @('nm', 'b != null && eligible(b) && name(b) != activeName', 'b != null && eligible(b)')
  'warm-ineligible-allowed' = @('nm', 'b != null && eligible(b) && name(b) != activeName', 'b != null && name(b) != activeName')
  # ── SessionUsage ──
  'usage-negative-down' = @('nm', 'if (d > 0) down += d;', 'down += d;')
  'usage-negative-up' = @('nm', 'if (u > 0) up += u;', 'up += u;')
  'usage-no-reset' = @('nm', 'internal void Reset() { down = up = 0; }', 'internal void Reset() { }')
  'bytes-long' = @('nm', 'string n = v >= 99.95 ? v.ToString("0", CultureInfo.InvariantCulture) :', 'string n = v >= 99.95 ? v.ToString("0.0", CultureInfo.InvariantCulture) :')
  'bytes-culture' = @('nm', ': v.ToString("0.00", CultureInfo.InvariantCulture);', ': v.ToString("0.00", new CultureInfo("fa-IR"));')
  'bytes-no-rollover' = @('nm', 'while (v >= 999.5 && i < u.Length - 1);', 'while (v >= 1024 && i < u.Length - 1);')
  'usage-text' = @('nm', 'internal string Text => $"مصرف {Lrm}{Bytes(down + up)}";', 'internal string Text => $"↓ {Lrm}{Bytes(down)} ↑ {Bytes(up)}";')
  'usage-down-only' = @('nm', 'internal string Text => $"مصرف {Lrm}{Bytes(down + up)}";', 'internal string Text => $"مصرف {Lrm}{Bytes(down)}";')
  'usage-no-lrm' = @('nm', 'internal string Text => $"مصرف {Lrm}{Bytes(down + up)}";', 'internal string Text => $"مصرف {Bytes(down + up)}";')
  'mf-usage-isolated' = @('mf', 'usage.Add(dRx, dTx); stTime.Note = usage.Text;', 'usage.Add(dRx, dTx); stTime.Note = UiText.Isolate(usage.Text);')
  # ── wiring (text) ──
  'eng-best-any-network' = @('eng', 'NetMemory.Load(Paths.Root, NetWatch.NetKey)', 'NetMemory.Load(Paths.Root, "default")')
  'eng-best-not-candidates' = @('eng', 'var best = NetMemory.Best(book, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), n => all.Any(c => c.Name == n));', 'var best = NetMemory.Best(book, DateTimeOffset.UtcNow.ToUnixTimeSeconds());')
  'eng-fast-ignores-full-scan' = @('eng', 'fast = FastPath.Pick(mode, budget.Full, best,', 'fast = FastPath.Pick(mode, false, best,')
  'eng-fast-not-first' = @('eng', 'all.First(c => c.Name == fast).StartFirst(); FastTried = fast;', 'FastTried = fast;')
  'eng-fast-always' = @('eng', ('		if (allowFast)' + "`n"), ('		if (true)' + "`n"))
  'eng-fast-never-taken' = @('eng', 'if (FastPath.Takes(fast, c.Name, firstOne, clock.Elapsed.TotalSeconds))', 'if (false)')
  'eng-fast-others-run' = @('eng', 'if (fastWon) race.Cancel();', 'if (fastWon) { }')
  'eng-fast-fail-no-race' = @('eng', 'if (round > 0 || FastPicked == null) break;', 'break;')
  'eng-fast-retry-fast-again' = @('eng', 'winner = await RaceAsync(mode, log, ct, allowFast: false)', 'winner = await RaceAsync(mode, log, ct)')
  'eng-sleep-not-kept' = @('eng', 'RaceSleptMs = sleepWatch.SuspendedMs;', '')
  'eng-no-warm' = @('eng', 'if (connected) KeepWarm(unused, log);', '')
  'eng-warm-hybrid' = @('eng', 'c != null && !c.Hybrid && !c.Free', 'c != null && !c.Free')
  'eng-warm-dead-engine' = @('eng', '!c.FreeBranch && c.EngineAlive;', '!c.FreeBranch;')
  'eng-warm-no-socks-check' = @('eng', 'bool socks = w.EngineAlive && await RaceProbe.EndToEndAsync(w.Port, TunGate<Candidate, Trace>.PreVerifyMs, ct);', 'bool socks = w.EngineAlive;')
  'eng-warm-no-tun-check' = @('eng', 'if (singBox != null && await TunPassesAsync(ct))', 'if (singBox != null)')
  'eng-warm-fail-old-lost' = @('eng', 'await Task.Run(() => StopTun(log)); active = old;', 'await Task.Run(() => StopTun(log));')
  'eng-warm-dead-engine-tun-kept' = @('eng', '		if (downFirst) await Task.Run(() => StopTun(log));', '')
  'eng-warm-stoptun-on-ui' = @('eng', '		if (!downFirst) await Task.Run(() => StopTun(log));', '		if (!downFirst) StopTun(log);')
  'mf-death-tun-kept' = @('mf', 'TrySwitchWarm("موتور بسته شد", downFirst: true)', 'TrySwitchWarm("موتور بسته شد")')
  'eng-warm-not-closed' = @('eng', ('		if (wb != null) jobs.Add(Task.Run(() => wb.StopGracefully()));' + "`n"), '')
  'eng-stamp-without-tun' = @('eng', 'if (tunWas) TunTeardown.StampTeardown(DateTime.UtcNow);', 'TunTeardown.StampTeardown(DateTime.UtcNow);')
  'eng-tun-checked-after-dispose' = @('eng', ('		bool tunWas = singBox != null || TunPresent();' + "`n" + '		Dispose(log, repair);'), ('		Dispose(log, repair);' + "`n" + '		bool tunWas = singBox != null || TunPresent();'))
  'mf-wait-every-connect' = @('mf', 'if (TunTeardown.RecentTeardown(TunTeardown.LastTeardownAt, DateTime.UtcNow)) await WaitAfterTeardownAsync(ct); // 0.12.1', 'await WaitAfterTeardownAsync(ct); // 0.12.1')
  'mf-wait-blocks-connect' = @('mf', 'if (!ready) Log(Err.Note(Err.NetNotReady, $"بعد از قطع قبلی', 'if (!ready) throw new OperationCanceledException(); if (!ready) Log(Err.Note(Err.NetNotReady, $"بعد از قطع قبلی')
  'eng-no-teardown-stamp' = @('eng', 'TunTeardown.StampTeardown(DateTime.UtcNow);', '')
  'mf-no-record' = @('mf', 'RecordNet(a, t0.FastFailed ?? (t0.FastTried != a.Name ? t0.FastTried : null));', '')
  'mf-fast-loss-not-failure' = @('mf', 'RecordNet(a, t0.FastFailed ?? (t0.FastTried != a.Name ? t0.FastTried : null));', 'RecordNet(a, t0.FastFailed);')
  'mf-free-recorded' = @('mf', 'if (a == null || a.Free || a.FreeBranch || a.Hybrid) {', 'if (a == null || a.Hybrid) {')
  'mf-fail-not-recorded' = @('mf', 'if ((t0.FastTried ?? t0.FastFailed) is string ft) RecordNetFail(ft);', '')
  'mf-netbest-when-connected' = @('mf', ('		if (shownState == State.Off)' + "`n"), ('		if (true)' + "`n"))
  'mf-netbest-not-refreshed' = @('mf', ('		ShowNetBest(); // 0.12.1' + "`n"), '')
  'mf-netbest-not-on-shown' = @('mf', 'Shown += (s, e) => ShowNetBest();', 'Shown += (s, e) => { };')
  'mf-netbest-no-ssid-event' = @('mf', 'NetWatch.SsidChanged += OnSsidChanged;', '')
  'mf-netbest-one-line' = @('mf', 'internal const int NetBestTop = 298, NetBestHeight = 38, NetBestShift = 8;', 'internal const int NetBestTop = 304, NetBestHeight = 22, NetBestShift = 0;')
  'mf-netbest-big-font' = @('mf', 'netBest = Lbl("", Theme.F(7.5f),', 'netBest = Lbl("", Theme.F(8.5f),')
  'mf-info-not-shifted' = @('mf', ('		netBest.Visible = netBestShown = text != null;' + "`n" + '		ShiftInfo();'), '		netBest.Visible = netBestShown = text != null;')
  'mf-info-shift-one-way' = @('mf', 'int d = netBestShown ? NetBestShift : -NetBestShift;', 'int d = netBestShown ? NetBestShift : 0;')
  'mf-info-shift-lost-on-layout' = @('mf', 'infoShifted = false; ShiftInfo();', '')
  'mf-netbest-not-scrolled' = @('mf', '{ power, method, netBest, info, errLine, statsCard,', '{ power, method, info, errLine, statsCard,')
  'mf-netbest-not-squeezed' = @('mf', 'new Control[] { method, netBest, info, errLine, statsCard, infoCard, modeLbl }', 'new Control[] { method, info, errLine, statsCard, infoCard, modeLbl }')
  'mf-no-resume' = @('mf', 'Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerMode;', '')
  'mf-resume-no-kick' = @('mf', 'resumeKickAt = DateTime.UtcNow; health.NetChanged(true);', 'health.NetChanged(true);')
  'mf-resume-slow-probe' = @('mf', 'watch.Interval = 300;', 'watch.Interval = 5000;')
  'mf-resume-no-reconnect' = @('mf', ('				Log("رایانه وسط «اتصال» به خواب رفته بود → اتصال از نو (روش بهترین این شبکه اول)");' + "`n" + '				_ = Exclusive(ct => ConnectLoop(true, ct));'), '				Log("رایانه وسط «اتصال» به خواب رفته بود → اتصال از نو (روش بهترین این شبکه اول)");')
  'mf-net-change-no-kick' = @('mf', 'if (up) resumeKickAt = DateTime.UtcNow;', '')
  'mf-kick-ignored' = @('mf', 'var fr = FastResume.OnFailedProbe(resumeKickAt, DateTime.UtcNow, connUplink, NetWatch.UplinkId);', 'var fr = FastResume.Act.None;')
  'mf-kick-no-warm' = @('mf', 'if (await TrySwitchWarm("بعد از خواب / تغییر شبکه داده رد نشد")) return;', '')
  'mf-no-sleep-retry' = @('mf', 'retryAfterSleep = FastResume.RetryAfterSleep(t0.RaceSleptMs,', 'retryAfterSleep = false && FastResume.RetryAfterSleep(t0.RaceSleptMs,')
  'mf-sleep-retry-no-connect' = @('mf', ('				await WaitAfterTeardownAsync(ct);' + "`n" + '				if (await ConnectOnce(true, ct)) return;'), '				await WaitAfterTeardownAsync(ct);')
  'mf-drop-no-warm' = @('mf', 'if (tunnel.HasWarm && await TrySwitchWarm("تونل داده رد نمی‌کند")) return;', '')
  'mf-death-no-warm' = @('mf', 'if (tunnel.HasWarm) { Log(Err.Note(Err.EngineDied, tunnel.Active.Name)); if (await TrySwitchWarm("موتور بسته شد", downFirst: true)) return; }', '')
  'mf-warm-not-recorded' = @('mf', 'TelClient.Engine = a.Name; RecordNet(a);', 'TelClient.Engine = a.Name;')
  'mf-warm-health-not-reset' = @('mf', ('		var a = t.Active;' + "`n" + '		health.Begin(false, healthClock.Elapsed,'), ('		var a = t.Active;' + "`n" + '		_ = (false, healthClock.Elapsed,'))
  'mf-usage-not-reset' = @('mf', 'wantConnected = true; usage.Reset();', 'wantConnected = true;')
  'mf-usage-not-counted' = @('mf', 'usage.Add(dRx, dTx); stTime.Note = usage.Text;', 'stTime.Note = usage.Text;')
  'mf-usage-not-cleared' = @('mf', 'stExit.Note = null; stTime.Note = null;', 'stExit.Note = null;')
  'nw-ssid-not-refreshed' = @('nw', 'if (ok) RefreshSsid(id, name); else ssid = null;', 'if (!ok) ssid = null;')
  'nw-key-no-ssid' = @('nw', 'internal static string NetKey => NetMemory.Key(uplinkId, Ssid);', 'internal static string NetKey => NetMemory.Key(uplinkId, null);')
  'ci-no-unit-net' = @('yml', '          ./tools/netmutants.ps1 2>&1 | Tee-Object -Append net-test.log', '          echo skipped')
  'ci-zip-without-net' = @('yml', 'unit-race, unit-net, unit-stab, unit-cf, unit-free]   # the universal', 'unit-race, unit-stab, unit-cf, unit-free]   # the universal')
}
$proj = 'tools/nettest/nettest.csproj'
$cfg = 'NuGet.Config'
dotnet build $proj -f net8.0 --configfile $cfg -nologo -v q 2>&1 | Out-Null
$base = dotnet run --no-build --project $proj -f net8.0 2>&1
if ($LASTEXITCODE -ne 0) { "REAL SOURCE FAILS nettest:"; $base | Select-String 'FAIL'; exit 1 }
$bad = 0; $done = 0
$env:RAH_NET_STOPFIRST = '1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) 'rah-netmut'; New-Item -ItemType Directory $tmp -Force | Out-Null
# text mutants first (no rebuild: the built test reads the swapped source), then the compiled ones
$order = @($mutants.GetEnumerator() | Where-Object { -not $props[$_.Value[0]] }) + @($mutants.GetEnumerator() | Where-Object { $props[$_.Value[0]] })
foreach ($m in $order) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path $tmp "Net-$($m.Key)$([IO.Path]::GetExtension($files[$kind]))"
  Set-Content -Path $f -Value $src.Replace($pat, $m.Value[2]) -NoNewline -Encoding utf8
  $done++
  if ($props[$kind]) {
    $env:RAH_NET_SRC = ''
    $out = dotnet run --project $proj -f net8.0 --configfile $cfg "-p:$($props[$kind])=$f" 2>&1
    if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  } else {
    $env:RAH_NET_SRC = "$($files[$kind])=$f"
    $out = dotnet run --no-build --project $proj -f net8.0 2>&1
    $env:RAH_NET_SRC = ''
  }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String '^FAIL ' | Select-Object -First 1))" }
}
dotnet build $proj -f net8.0 --configfile $cfg -nologo -v q 2>&1 | Out-Null
$env:RAH_NET_STOPFIRST = ''
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
if ($bad -gt 0) { "$bad NET MUTANT(S) NOT KILLED"; exit 1 }
"ALL $done NET MUTANTS KILLED"
exit 0
