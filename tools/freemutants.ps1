# 0.12.0-free-configs: each «کانفیگ رایگان» check (tools/freetest) must fail without the part it covers. FreeConfig.cs / FreeConfigScan.cs /
# Methods.cs are compiled into freetest from a mutated copy (-p:<Prop>=copy); Engines.cs / MainForm.cs / UiText.cs / the workflow are read as
# text (RAH_FREE_SRC=<rel>=<copy>, no rebuild).
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'suite/mutsel.ps1'); Mut-Init 'free' @('tools/freetest/*', 'tools/freemutants.ps1')   # CI: changed-files / shard selection (unset = all)
$files = @{ fc = 'src/app/Rah/FreeConfig.cs'; scan = 'src/app/Rah/FreeConfigScan.cs'; methods = 'src/app/Rah/Methods.cs'; smart = 'src/app/Rah/SmartAiPlan.cs'; judge = 'src/app/Rah/RaceJudge.cs'; eng = 'src/app/Rah/Engines.cs'; mf = 'src/app/Rah/MainForm.cs'; ui = 'src/app/Rah/UiText.cs'; yml = '.github/workflows/rahvpn.yml' }
$props = @{ fc = 'FreeSrc'; scan = 'FreeScanSrc'; methods = 'MethodsSrc'; smart = 'SmartSrc' }
$mutants = [ordered]@{
  # links → outbounds
  'reality-no-pbk' = @('fc', ',\"publicKey\":" + J(pbk) + ",\"shortId\":" + J(sid)', ',\"shortId\":" + J(sid)')
  'reality-without-pbk-accepted' = @('fc', '			if (pbk == "") return null;' + "`n", '')
  'reality-no-flow' = @('fc', ' + (flow != "" ? ",\"flow\":" + J(flow) : "")', '')
  'ws-path-not-decoded' = @('fc', '			try { v = Uri.UnescapeDataString(v.Replace(''+'', '' '')); } catch { }' + "`n", '')
  'ws-no-host' = @('fc', 'case "ws": sb.Append(",\"wsSettings\":{\"path\":" + J(path == "" ? "/" : path) + (host != "" ? ",\"host\":" + J(host) : "") + "}"); break;', 'case "ws": sb.Append(",\"wsSettings\":{\"path\":" + J(path == "" ? "/" : path) + "}"); break;')
  'tls-sni-ignored' = @('fc', 'string server = sni != "" ? sni : host != ""', 'string server = host != ""')
  'tls-no-alpn' = @('fc', '				+ (alpn != "" ? ",\"alpn\":[" + string.Join(",", alpn.Split('','').Select(a => J(a.Trim())).Where(a => a != "\"\"")) + "]" : "") + "}");', '				+ "}");')
  'tls-always-insecure' = @('fc', '+ (insecure ? ",\"allowInsecure\":true" : "")', '+ ",\"allowInsecure\":true"')
  'validation-allowinsecure-true-dropped' = @('fc', 'ins == "1" || ins.Equals("true", StringComparison.OrdinalIgnoreCase)', 'ins == "1"')
  'validation-fp-unsanitized' = @('fc', '		if (!fps.Contains(fp)) fp = "";' + "`n", '')
  'validation-vmess-scy-unsanitized' = @('fc', 'if (!new[] { "auto", "aes-128-gcm", "chacha20-poly1305", "none", "zero" }.Contains(scy)) scy = "auto";', '')
  'tls-no-stage1-sni' = @('fc', '			tlsSni = server;' + "`n" + '		}' + "`n" + '		else if (sec == "reality")', '		}' + "`n" + '		else if (sec == "reality")')
  'xhttp-unsupported' = @('fc', '			case "xhttp":', '			case "xhttp-no":')
  'grpc-no-multimode' = @('fc', ' + (mode == "multi" ? ",\"multiMode\":true" : "")', '')
  'trojan-not-tls-default' = @('fc', 'G(p, "security", proto == "trojan" ? "tls" : "none")', 'G(p, "security", "none")')
  'trojan-password-raw' = @('fc', 'var cred = Uri.UnescapeDataString(main.Substring(0, at));', 'var cred = main.Substring(0, at);')
  'vmess-no-tls' = @('fc', 'string sec = tls == "tls" ? "tls" : tls == "reality" ? "reality" : "none";', 'string sec = "none";')
  'vmess-http-header-dropped' = @('fc', '				if ((header ?? "").ToLowerInvariant() == "http")', '				if (false)')
  'ss-plugin-accepted' = @('fc', 'if (p.ContainsKey("plugin") && p["plugin"] != "") return null;', '')
  'ss-any-cipher' = @('fc', '		if (!SsCiphers.Contains(method)) return null;' + "`n", '')
  'ss-no-legacy' = @('fc', 'else { var all = TryB64(body); if (all == null) return null;', 'else { string all = null; if (all == null) return null;')
  'json-not-escaped' = @('fc', 'sb.Append(ch == ''"'' ? "\\\"" : ch == ''\\'' ? "\\\\"', 'sb.Append(ch == ''\\'' ? "\\\\"')
  'v6-brackets-kept' = @('fc', 'var h = hp.Substring(0, c).Trim(''['', '']'');', 'var h = hp.Substring(0, c);')
  'kcp-accepted' = @('fc', '			default: return null;' + "`n" + '		}', '			default: break;' + "`n" + '		}')
  'vless-encryption-accepted' = @('fc', 'if (proto == "vless" && G(p, "encryption", "none") != "none") return null;', '')
  'key-includes-name' = @('fc', 'var s = (link ?? "").Trim(); int h = s.IndexOf(''#''); if (h >= 0) s = s.Substring(0, h);', 'var s = (link ?? "").Trim();')
  'no-dedupe' = @('fc', 'if (l != null && seen.Add(l.Key)) r.Add(l);', 'if (l != null) r.Add(l);')
  'no-b64-subscription' = @('fc', 'internal static string TryB64(string s)', 'internal static string TryB64(string s) => null; static string TryB64Dead(string s)')
  'parseall-no-mixed-b64' = @('fc', 'else if (l == null && !raw.Contains("://")', 'else if (false && l == null && !raw.Contains("://")')
  # sources / countries / exit
  'raw-only' = @('fc', '		$"https://cdn.jsdelivr.net/gh/{Repo}@{Branch}/Countries/{file}.txt",' + "`n", '')
  'mirror-first' = @('fc', '		$"https://raw.githubusercontent.com/{Repo}/{Branch}/Countries/{file}.txt",' + "`n" + '		$"https://cdn.jsdelivr.net/gh/{Repo}@{Branch}/Countries/{file}.txt",', '		$"https://cdn.jsdelivr.net/gh/{Repo}@{Branch}/Countries/{file}.txt",' + "`n" + '		$"https://raw.githubusercontent.com/{Repo}/{Branch}/Countries/{file}.txt",')
  # field1 global sources + weighting + host:port dedupe + size cap
  'free-global-ratio-1-1' = @('fc', 'for (int k = 0; k < 3 && r.Count < cap; k++) any |= Take(a, ref ia);', 'for (int k = 0; k < 1 && r.Count < cap; k++) any |= Take(a, ref ia);')
  'free-no-hostport-dedupe' = @('fc', 'if (seen.Add(link.Key) && seenHostPort.Add(link.Host.ToLowerInvariant() + ":" + link.Port))', 'if (seen.Add(link.Key))')
  'free-global-epodonios-wrong' = @('fc', 'Ebylavista/v2ray-configs/main/Sub1.txt', 'Ebylavista/v2ray-configs/main/Sub2.txt')
  'free-global-tgparse-wrong' = @('fc', 'Surfboardv2ray/TGParse/main/splitted/mixed', 'Surfboardv2ray/TGParse/main/splitted/vless')
  'free-global-no-gcore' = @('fc', 'gcore.jsdelivr.net/gh/Ebylavista', 'cdn.jsdelivr.net/gh/Ebylavista')
  'free-list-cap-huge' = @('fc', 'internal const int MaxListBytes = 3_000_000;', 'internal const int MaxListBytes = 300_000_000;')
  'free-list-cap-zero-ok' = @('fc', 'internal static bool ListSizeOk(int bytes) => bytes > 0 && bytes <= MaxListBytes;', 'internal static bool ListSizeOk(int bytes) => bytes <= MaxListBytes;')
  'iran-offered' = @('fc', '("MM", "Myanmar", "میانمار"),', '("MM", "Myanmar", "میانمار"), ("IR", "Iran", "ایران"),')
  # batch 1 (Android parity e2ec35d): «خودکار» = all 66 lists, sampled round-robin
  'auto-eight-near' = @('fc', 'AutoCodes = Countries.Select(c => c.Code).ToArray();', 'AutoCodes = { "DE", "NL", "GB", "FR", "SE", "FI", "CH", "CA" };')
  'interleave-first-round-only' = @('fc', 'while (at[i] < l.Count)', 'while (at[i] < Math.Min(1, l.Count))')
  'interleave-no-dedupe' = @('fc', 'if (seen.Add(link.Key) && seenHostPort.Add(link.Host.ToLowerInvariant() + ":" + link.Port)) { r.Add(link);', 'if (true) { r.Add(link);')
  'interleave-cap-mid-round' = @('fc', 'if (r.Count >= cap) return r;', '')
  'interleave-duplicate-eats-slot' = @('fc', 'while (at[i] < l.Count)', 'if (at[i] < l.Count)')
  'fetch-parallel-2' = @('fc', 'internal const int FetchParallel = 12;', 'internal const int FetchParallel = 2;')
  'scan-concat-lists' = @('scan', 'links = FreeConfig.MergeWeighted(fetched.Select(f => Prep(f.Text, "country", false)).ToList(),', 'links = fetched.SelectMany(f => Prep(f.Text, "country", false)).ToList(); var unused = FreeConfig.MergeWeighted(fetched.Select(f => Prep(f.Text, "country", false)).ToList(),')
  'free-global-sequential' = @('scan', 'var globalTask = cc == "" ? Task.WhenAll(FreeConfig.GlobalSources.Select(g => FetchUrlsAsync(io, g.Id, g.Urls, b.FetchMs, ct))) : null;', 'Task<(string Text, string Source)[]> globalTask = null;')
  'free-country-no-global-fallback' = @('scan', 'fetched.All(f => FreeConfig.ParseAll(f.Text).Count == 0)', 'false')
  'eng-fetch-2-per-host' = @('eng', 'hh.MaxConnectionsPerServer = FreeConfig.FetchParallel;', '')
  'country-case-sensitive' = @('fc', 'var c = (saved ?? "").Trim().ToUpperInvariant();', 'var c = (saved ?? "").Trim();')
  'exit-any-country' = @('fc', 'return c == "" ? loc != "IR" : loc == c;', 'return loc != "IR";')
  'exit-iran-in-auto' = @('fc', 'return c == "" ? loc != "IR" : loc == c;', 'return c == "" ? true : loc == c;')
  'exit-unknown-ok' = @('fc', 'if (loc.Length != 2 || loc == "XX" || loc == "T1") return false;', 'if (loc.Length != 2) return false;')
  # configs
  'scan-shared-outbound' = @('fc', '"{\"type\":\"field\",\"inboundTag\":[\"in-" + i + "\"],\"outboundTag\":\"s-" + i + "\"}"', '"{\"type\":\"field\",\"inboundTag\":[\"in-" + i + "\"],\"outboundTag\":\"s-0\"}"')
  'scan-port-overlap' = @('fc', '",\"port\":" + (basePort + i) + ",\"settings\":{\"udp\":false}', '",\"port\":" + basePort + ",\"settings\":{\"udp\":false}')
  'engine-no-backups' = @('fc', 'var use = ranked.Take(1 + Backups).ToList();', 'var use = ranked.Take(1).ToList();')
  'engine-leastping' = @('fc', '\"strategy\":{\"type\":\"leastLoad\",\"settings\":{\"expected\":1,\"costs\":[', '\"strategy\":{\"type\":\"leastPing\",\"settings\":{\"expected\":0,\"costs\":[')
  'engine-flat-costs' = @('fc', 'internal static int Cost(int rank) => rank == 0 ? 1 : 16 << ((rank - 1) * 2);', 'internal static int Cost(int rank) => 1;')
  'engine-fallback-last' = @('fc', '\"fallbackTag\":\"f-0\"', '\"fallbackTag\":\"f-3\"')
  'engine-no-observatory' = @('fc', '\"observatory\":{\"subjectSelector\":[\"f-\"]', '\"observatory_off\":{\"subjectSelector\":[\"f-\"]')
  'engine-port-clash' = @('fc', 'internal const int EnginePort = 10890;', 'internal const int EnginePort = 10880;')
  # budget
  'budget-ignores-connect-wait' = @('fc', '		if (connectSec > 0 && connectSec < t) t = connectSec;' + "`n", '')
  'budget-no-engine-room' = @('fc', 'int ms = Math.Max(6000, t * 1000 - EngineRoomMs);', 'int ms = Math.Max(6000, t * 1000);')
  'budget-unlimited-forever' = @('fc', 'int t = scanSec > 0 ? scanSec : 45;', 'int t = scanSec > 0 ? scanSec : 600;')
  'budget-stage2-fixed' = @('fc', 'Stage2Count = (t <= 0 ? 48 : t >= 30 ? 32 : t >= 20 ? 20 : 12) * (scanMode.RequireRealData ? 2 : 1),', 'Stage2Count = 12,')
  'socks-unsupported' = @('fc', '"shadowsocks", "socks" }.Contains', '"shadowsocks" }.Contains')
  'budget-full-like-quick' = @('fc', 'Stage3Count = full ? 5 : 3,', 'Stage3Count = 3,')
  'budget-fetch-unbounded' = @('fc', 'FetchMs = Math.Min(8000, ms * 3 / 10),', 'FetchMs = ms,')
  # history / ranking
  'history-no-bonus' = @('fc', '? Math.Max(0, Math.Min(300, 100 * (h.Ok - h.Fail))) : 0;', '? 0 : 0;')
  'history-bonus-uncapped' = @('fc', 'Math.Max(0, Math.Min(300, 100 * (h.Ok - h.Fail)))', 'Math.Max(0, 100 * (h.Ok - h.Fail))')
  'history-never-expires' = @('fc', 'h.LastOk > 0 && now - h.LastOk <= (long)HistoryRecent.TotalSeconds ?', 'h.LastOk > 0 ?')
  'history-kept-forever' = @('fc', 'd.Where(kv => now - kv.Value.LastSeen <= (long)HistoryKeep.TotalSeconds)', 'd.Where(kv => true)')
  'stage2-order-ignores-history' = @('fc', 'reached.Where(x => handshakeMs(x) >= 0).OrderByDescending(bonus).ThenBy(handshakeMs)', 'reached.Where(x => handshakeMs(x) >= 0).OrderBy(handshakeMs)')
  'stage2-includes-unreachable' = @('fc', 'reached.Where(x => handshakeMs(x) >= 0).OrderByDescending(bonus)', 'reached.OrderByDescending(bonus)')
  'score-ignores-download' = @('fc', 'double dl = bytes > 0 && dlMs > 0 ? Math.Min(6000, Math.Max(dlMs, (double)RaceJudge.BwBytes * dlMs / bytes)) : 7000;', 'double dl = 0;')
  'score-ignores-bonus' = @('fc', '		return delayMs + dl - bonus;', '		return delayMs + dl;')
  # scan runtime
  'fetch-no-mirror-race' = @('fc', 'internal const int MirrorStaggerMs = 1500;', 'internal const int MirrorStaggerMs = 0;')
  'fetch-not-cached' = @('scan', '		if (usable(got)) { Save(cf, got); return (got, "net"); }', '		if (usable(got)) { return (got, "net"); }')
  'fetch-no-stale-cache' = @('scan', '		return usable(cached) ? (cached, "stale-cache") : (null, null);', '		return (null, null);')
  'fetch-fresh-cache-ignored' = @('scan', 'if (usable(cached) && age >= 0 && age < (long)FreeConfig.CacheFresh.TotalSeconds)', 'if (false)')
  'fetch-mirror-waits-for-timeout' = @('scan', 'if (prev != null) await Task.WhenAny(prev, Task.Delay(stagger, cts.Token)).ConfigureAwait(false);', 'if (prev != null) await Task.WhenAny(Task.Delay(timeoutMs, cts.Token)).ConfigureAwait(false);')
  'stage1-skipped' = @('scan', 'int ms = await io.Handshake(l.Host, l.Port, l.TlsSni, Math.Min(3000, s1), c1.Token).ConfigureAwait(false);', 'int ms = 1;')
  'stage1-no-early-stop' = @('scan', '>= b.Stage2Count && !b.Full) c1.Cancel();', '>= b.Stage2Count && false) c1.Cancel();')
  'stage1-no-time-cap' = @('scan', '			c1.CancelAfter(s1);' + "`n", '')
  'stage2-no-exit-check' = @('scan', '				bool good = r.Ms >= 0 && FreeConfig.ExitOk(cc, r.Loc);', '				bool good = r.Ms >= 0;')
  'stage2-no-early-stop' = @('scan', '>= (smart ? SmartAiPlan.MaxAttempts : 1 + FreeConfig.Backups) && !b.Full) c2.Cancel();', '>= (smart ? SmartAiPlan.MaxAttempts : 1 + FreeConfig.Backups) && false) c2.Cancel();')
  'stage2-no-time-cap' = @('scan', '				c2.CancelAfter(s2);' + "`n", '')
  'stage2-history-not-recorded' = @('scan', 'FreeConfig.Record(hist, order[i].Key, good, now);', '{ }')
  'stage2-xray-not-stopped' = @('scan', '			try { scan?.Dispose(); } catch { }' + "`n", '')
  'stage3-all-downloaded' = @('scan', '.Take(b.Stage3Count).ToList();', '.ToList();')
  'stage3-ignored-in-rank' = @('scan', 'var ranked = ok.OrderBy(Sc).ToList();', 'var ranked = ok.OrderBy(i => res2[i].Ms).ToList();')
  'stage3-no-time-cap' = @('scan', '				c3.CancelAfter(s3ms);' + "`n", '')
  'no-history-load' = @('scan', 'if (File.Exists(HistoryFile(io.Dir))) hist = FreeConfig.LoadHistory(File.ReadAllLines(HistoryFile(io.Dir)));', '{ }')
  'pool-ignores-history' = @('scan', 'var pool = links.Select((l, i) => (l, i)).OrderByDescending(x => FreeConfig.Bonus(hist, x.l.Key, now)).ThenBy(x => x.i)', 'var pool = links.Select((l, i) => (l, i)).OrderBy(x => x.i)')
  'why-wrong-code' = @('scan', 'o.Why = o.WrongExit > 0 && cc != "" ? Why(FreeConfig.FreeWrongExit,', 'o.Why = false ? Why(FreeConfig.FreeWrongExit,')
  'cancel-swallowed' = @('scan', '		ct.ThrowIfCancellationRequested();' + "`n" + '		Dictionary<FreeConfig.Link, int> hsSnap;', '		Dictionary<FreeConfig.Link, int> hsSnap;')
  'trace-waits-for-close' = @('scan', '				if (LocOf(sb.ToString()) is string loc) return ((int)sw.ElapsedMilliseconds, loc);', '')
  'trace-loc-partial' = @('scan', 'int e = body.IndexOf(''\n'', i + 5); if (e < 0) return null;', 'int e = body.IndexOf(''\n'', i + 5); if (e < 0) e = body.Length;')
  # settings
  'country-not-saved' = @('methods', '		.Append(FreeCountryKey + "=" + FreeCountry) // 0.12.0-free-configs' + "`n", '')
  'country-not-loaded' = @('methods', '					case FreeCountryKey: FreeCountry = (v ?? "").Trim().ToUpperInvariant(); break;' + "`n", '')
  # app wiring (text)
  'eng-free-in-auto' = @('eng', '		if (m == Mode.Free)' + "`n" + '		{' + "`n" + '			if (File.Exists(Paths.Engine("xray.exe"))) l.Add(new Candidate(true));' + "`n" + '			return l;' + "`n" + '		}', '		if (m == Mode.Free || m == Mode.Auto)' + "`n" + '		{' + "`n" + '			if (File.Exists(Paths.Engine("xray.exe"))) l.Add(new Candidate(true));' + "`n" + '		}')
  'eng-not-run' = @('eng', '		if (Free) return await RunFreeAsync(ct);' + "`n", '')
  'eng-ignores-settings' = @('eng', 'var budget = FreeConfig.For(Methods.ScanSeconds, connectSec: Methods.ConnectSeconds, full: Methods.FullScan);', 'var budget = FreeConfig.For(30, 0, true);')
  'eng-ignores-country' = @('eng', 'string cc = FreeConfig.Country(CountryOverride ?? Methods.FreeCountry);', 'string cc = "";')
  'eng-no-backups' = @('eng', 'FreeConfig.EngineConfig(ranked, Port, freeDialVia)', 'FreeConfig.EngineConfig(ranked.Take(1).ToList(), Port, freeDialVia)')
  'eng-no-exit-recheck' = @('eng', '				if (!FreeConfig.ExitOk(cc, t.Loc))', '				if (false)')
  'eng-no-log' = @('eng', '			foreach (var line in o.Lines) FreeLog?.Report(line);' + "`n", '')
  'eng-system-proxy' = @('eng', 'new System.Net.Http.HttpClientHandler { UseProxy = false }', 'new System.Net.Http.HttpClientHandler()')
  'eng-title-direct' = @('eng', ': Free ? "کانفیگ رایگان" :', ': Free ? "مستقیم" :')
  'eng-no-xray-check' = @('eng', '		if ((mode == Mode.Free || mode == Mode.SmartAi || mode == Mode.Fenix || mode == Mode.Ghostunnel || mode == Mode.Windscribe || mode == Mode.Proton || mode == Mode.Veilora) && !File.Exists(Paths.Engine("xray.exe"))) throw new RahException(Err.EngineMissing, "xray.exe");', '		if ((mode == Mode.SmartAi || mode == Mode.Fenix || mode == Mode.Ghostunnel || mode == Mode.Windscribe || mode == Mode.Proton || mode == Mode.Veilora) && !File.Exists(Paths.Engine("xray.exe"))) throw new RahException(Err.EngineMissing, "xray.exe");')
  'ui-no-chip' = @('mf', '("کانفیگ رایگان", 7), ', '')
  'ui-third-row' = @('mf', 'var r = k < 5 ? new Rectangle(18 + k * (c5 + 8), 530, c5, 34) : k < 9 ? new Rectangle(18 + (k - 5) * (c4 + 8), 570, c4, 34) : new Rectangle(18 + (k - 9) * (c5 + 8), 610, c5, 34);', 'var r = new Rectangle(18 + (k % 4) * (c4 + 8), 530 + (k / 4) * 40, c4, 34);')
  'ui-row-everywhere' = @('mf', 'freeShown = freeCombo != null && (m == Mode.Free || m == Mode.SmartAi || freeExit);', 'freeShown = freeCombo != null;')
  'ui-row-not-laid-out' = @('mf', 'Row(freeListLbl, freeListCombo, freeListDesc); ', '')
  'ui-country-not-saved' = @('mf', '		Methods.FreeCountry = (freeCombo.SelectedItem as Opt)?.Id ?? "";' + "`n", '')
  'ui-shown-not-saved' = @('mf', 'var fs = Methods.Find(FreeCountries, FreeConfig.Country(Methods.FreeCountry));', 'var fs = FreeCountries[0];')
  'ui-locked-again' = @('mf', '		busy = true; ShowError(null);', '		busy = true; freeCombo.Enabled = false; ShowError(null);') # batch 3: was ui-not-locked (the lock itself is gone by owner rule)
  'ui-mode-name-direct' = @('mf', '"کانفیگ رایگان", "Tor",', '"کانفیگ رایگان (مستقیم)",')
  'ui-direct-name-mostaqim' = @('mf', '"رفع فیلتر", "ترکیبی (گوگل جدا)",', '"مستقیم — رفع فیلتر", "ترکیبی (گوگل جدا)",')
  'ui-no-attribution' = @('mf', 'منبع github.com/{FreeConfig.Repo} (MIT)', 'منبع')
  'ui-connecting-generic' = @('ui', '		Mode.Free => "کانفیگ رایگان: پیدا کردن سرور سالم…",' + "`n", '')
  'ci-no-licence' = @('yml', "'Free-v2ray-Configs.LICENSE-MIT.txt','Free-v2ray-Configs.NOTICE.md') {", ") {")
  'ci-no-xray-test' = @('yml', '"XRAY REJECTED FREE $($c.Name)"', '"XRAY REJECTED $($c.Name)"')
  'ci-zip-without-free' = @('yml', 'unit-stab, unit-free, unit-fenixtor]   # the universal', 'unit-stab, unit-fenixtor]   # the universal')
  # hub settings + کانفیگ رایگان هوشمند
  'hub-meta-path-wrong' = @('fc', 'return l + "/" + (HubFormat(format) == "base64" ? "configs_base64.txt" : "configs.txt");', 'return l + "/configs.txt";')
  'hub-mirror-ignored' = @('fc', 'return HubMirror(mirror) == "raw" ? new[] { raw } : HubMirror(mirror) == "jsdelivr" ? js : new[] { raw }.Concat(js).ToArray();', 'return new[] { raw }.Concat(js).ToArray();')
  'hub-protocol-filter-off' = @('fc', 'return (links ?? Enumerable.Empty<Link>()).Where(l => l != null && l.Proto == p).ToList();', 'return (links ?? Enumerable.Empty<Link>()).ToList();')
  'hub-unsupported-substituted' = @('fc', 'if (!ProtocolSupported(p)) return new List<Link>();', 'if (!ProtocolSupported(p)) return (links ?? Enumerable.Empty<Link>()).ToList();')
  'hub-group-flat' = @('fc', 'string k = l.Proto + "|" + CountryToken(l.Name);', 'string k = "all";')
  'hub-weighted-equal' = @('fc', 'int w = weights != null && i < weights.Count ? Math.Max(0, weights[i]) : 1;', 'int w = 1;')
  'hub-settings-not-saved' = @('methods', '.Append(FreeConfig.ListKey + "=" + FreeConfig.HubList(FreeList))', '.Append("free.list=country")')
  'hub-settings-not-loaded' = @('methods', 'case FreeConfig.ProtocolKey: FreeProtocol = FreeConfig.HubProtocol(v); break;', 'case FreeConfig.ProtocolKey: break;')
  'smartai-weights-equal' = @('smart', 'internal static readonly int[] AiWeights = { 4, 3, 2, 1 };', 'internal static readonly int[] AiWeights = { 1, 1, 1, 1 };')
  'smartai-source-bonus-flat' = @('smart', '"meta" => 400,', '"meta" => 75,')
  'smartai-classify-geo-ok' = @('smart', 'return AiClass.Geo;', 'return AiClass.Ok;')
  'smartai-failover-fallback-first' = @('smart', '.OrderBy(x => NormalizePriority(priority) != PriorityNone && IsAiSource(x.c.Source) ? 0 : 1)', '.OrderBy(x => NormalizePriority(priority) != PriorityNone && IsAiSource(x.c.Source) ? 1 : 0)')
  'smartai-priority-default-none' = @('smart', '_ => PriorityAi,', '_ => PriorityNone,')
  'smartai-priority-none-keeps-bonus' = @('smart', '=> NormalizePriority(priority) == PriorityNone ? 0 : source switch', '=> source switch')
  'smartai-priority-not-saved' = @('methods', '.Append(SmartAiPlan.PriorityKey + "=" + SmartAiPlan.NormalizePriority(SmartAiPriority))', '.Append("smartai.priority=ai")')
  'auto-style-not-saved' = @('methods', '.Append(AutoStyle.Key + "=" + AutoStyle.Normalize(AutoStylePick))', '.Append("auto.style=current")')
  'smartai-score-ignores-ai' = @('smart', 'AiClass.Ok => 1000,', 'AiClass.Ok => 0,')
  'smartai-not-in-auto' = @('judge', 'l.Add(("smartai", priority == "free" || priority == "none" ? 14 : 0)); // «کانفیگ رایگان هوشمند» (clean IP for AI; meta/google first)', '')
  'smartai-priority-ignored-in-auto' = @('judge', 'l.Add(("smartai", priority == "free" || priority == "none" ? 14 : 0));', 'l.Add(("smartai", 14));')
  'eng-smartai-no-probe' = @('eng', 'var (status, body, ms) = await RaceProbe.HttpsGetViaSocksAsync(Port, ep.Host, ep.Path, 4000, ct);', 'var (status, body, ms) = (200, "", 0);')
  'eng-smartai-no-rotate' = @('eng', 'if (SmartAiPlan.ShouldRotate(ai) && attempt + 1 < attempts)', 'if (false && SmartAiPlan.ShouldRotate(ai) && attempt + 1 < attempts)')
  'ui-smartai-no-chip' = @('mf', '("کانفیگ رایگان هوشمند", 14), ("VPN Gate", 15), ("TunnelBear", 16) };', '};')
}
$proj = 'tools/freetest/freetest.csproj'
$cfg = 'NuGet.Config'
dotnet build $proj --configfile $cfg -nologo -v q 2>&1 | Out-Null
$base = dotnet run --no-build --project $proj 2>&1
if ($LASTEXITCODE -ne 0) { "REAL SOURCE FAILS freetest:"; $base | Select-String 'FAIL'; exit 1 }
$bad = 0; $done = 0
$env:RAH_FREE_STOPFIRST = '1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) 'rah-freemut'; New-Item -ItemType Directory $tmp -Force | Out-Null
$order = @($mutants.GetEnumerator() | Where-Object { -not $props[$_.Value[0]] }) + @($mutants.GetEnumerator() | Where-Object { $props[$_.Value[0]] })
foreach ($m in $order) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  if (-not (Mut-Want $files[$m.Value[0]])) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path $tmp "Free-$($m.Key)$([IO.Path]::GetExtension($files[$kind]))"
  Set-Content -Path $f -Value $src.Replace($pat, $m.Value[2]) -NoNewline -Encoding utf8
  $done++
  if ($props[$kind]) {
    $env:RAH_FREE_SRC = ''
    $out = dotnet run --project $proj --configfile $cfg "-p:$($props[$kind])=$f" 2>&1
    if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  } else {
    $env:RAH_FREE_SRC = "$($files[$kind])=$f"
    $out = dotnet run --no-build --project $proj 2>&1
    $env:RAH_FREE_SRC = ''
  }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String '^FAIL ' | Select-Object -First 1))" }
}
dotnet build $proj --configfile $cfg -nologo -v q 2>&1 | Out-Null
$env:RAH_FREE_STOPFIRST = ''
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
Mut-Summary
if ($bad -gt 0) { "$bad FREE MUTANT(S) NOT KILLED"; exit 1 }
"ALL $done FREE MUTANTS KILLED"
exit 0
