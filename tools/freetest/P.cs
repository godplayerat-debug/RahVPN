// 0.12.0-free-configs (owner's request 2026-12-21): «کانفیگ رایگان» — Windows manual method on public configs of 0xRadikal/Free-v2ray-Configs
// (Countries/, MIT). Each check fails without the part it covers: tools/freemutants.ps1 mutates FreeConfig.cs / FreeConfigScan.cs / Methods.cs
// (compiled in) and Engines.cs / MainForm.cs / Mode.cs / the workflow (read as text; RAH_FREE_SRC=«relative path=mutated copy»).
// The network, xray and the clock are fakes (FreeConfigScan.Io): no network is used. RAH_FREE_CFGOUT=<dir> writes sample scan / engine
// configs for `xray run -test` (CI step on the real xray.exe).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Rah
{
	/// <summary>Methods.cs needs only Paths.Root (methods.txt); the test never saves.</summary>
	internal static class Paths { internal static readonly string Root = Path.Combine(Path.GetTempPath(), "rahvpn-freetest"); }

	static class P
	{
		static int fail;
		static void Ok(string name, bool cond, string detail = "")
		{
			Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
			if (!cond) fail++;
			// freemutants: a mutant is killed by its first failing check (keeps ~100 mutants inside the CI job time)
			if (!cond && Environment.GetEnvironmentVariable("RAH_FREE_STOPFIRST") == "1") { Console.WriteLine("STOP at first FAIL"); Environment.Exit(1); }
		}
		static string Root()
		{
			foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
				for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
					if (File.Exists(Path.Combine(d.FullName, "src", "app", "Rah", "FreeConfig.cs"))) return d.FullName;
			throw new Exception("repo root not found");
		}
		static string Src(string root, string rel)
		{
			var o = Environment.GetEnvironmentVariable("RAH_FREE_SRC");
			if (!string.IsNullOrEmpty(o)) { int i = o.IndexOf('='); if (i > 0 && o.Substring(0, i) == rel) return File.ReadAllText(o.Substring(i + 1)).Replace("\r", ""); }
			return File.ReadAllText(Path.Combine(root, rel)).Replace("\r", "");
		}
		static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
		static JsonElement Js(string s) => JsonDocument.Parse(s).RootElement;
		static JsonElement Ob(FreeConfig.Link l) => Js(FreeConfig.OutboundOf(l, "t"));

		// sample links (the shapes found in the source's Countries/ files)
		const string Reality = "vless://9015f0bc-2053-4ca1-9b9b-a018b97b32d2@144.31.125.60:443?security=reality&encryption=none&pbk=SVgtyuD9khylgHuB0treGekxVSHPOS-wPZTNHUf6zj8&headerType=none&type=tcp&flow=xtls-rprx-vision&sni=www.intel.com&sid=85c86a9863#DE 🇩🇪 | @Raydikalx | A70BFD";
		const string WsTls = "vless://11111111-2222-3333-4444-555555555555@h.example.org:443?type=ws&security=tls&path=%2Fws%3Fed%3D2048&host=cdn.example.org&sni=sni.example.org&fp=firefox&alpn=h2%2Chttp%2F1.1#ws";
		const string Xhttp = "vless://43875cea-4940-4e9c-8362-b3858171968f@31.76.30.253:8010?mode=auto&path=/xh&security=tls&encryption=none&insecure=0&host=fi2.example.world&fp=chrome&type=xhttp&allowInsecure=0&sni=fi2.example.world#FI";
		const string Grpc = "vless://u-1@3.3.3.3:443?type=grpc&serviceName=svc&mode=multi&security=tls&sni=g.example#g";
		const string Trojan = "trojan://p%40ss@4.4.4.4:443?sni=t.example&type=tcp#t";
		const string V6 = "vless://u-2@[2001:db8::1]:8443?security=none&type=tcp#v6";
		static readonly string Vmess = "vmess://" + B64("{\"v\":\"2\",\"ps\":\"n\",\"add\":\"5.5.5.5\",\"port\":\"8080\",\"id\":\"id-1\",\"aid\":\"0\",\"scy\":\"auto\",\"net\":\"ws\",\"type\":\"none\",\"host\":\"vh.example\",\"path\":\"/vp\",\"tls\":\"tls\",\"sni\":\"vs.example\"}");
		static readonly string VmessHttp = "vmess://" + B64("{\"v\":\"2\",\"ps\":\"FI\",\"add\":\"185.212.149.7\",\"port\":\"52080\",\"id\":\"ec3c8b97-f308-4fee-aa16-95e2c7595acd\",\"aid\":\"0\",\"scy\":\"auto\",\"net\":\"tcp\",\"type\":\"http\",\"tls\":\"\",\"alpn\":\"\",\"path\":\"/3x\",\"host\":\"down-cdn.dingtalk.com\"}");
		static readonly string Ss = "ss://" + B64("aes-256-gcm:pa\"ss") + "@6.6.6.6:19999#s";
		static readonly string SsLegacy = "ss://" + B64("chacha20-ietf-poly1305:pw@7.7.7.7:8388") + "#old";
		static readonly string SsPlugin = "ss://" + B64("aes-128-gcm:x") + "@8.8.8.8:1?plugin=obfs-local%3Bobfs%3Dhttp#p";
		static readonly string SsRc4 = "ss://" + B64("rc4-md5:x") + "@9.9.9.9:1#rc4";

		static int Main()
		{
			string root = Root();
			// an exception inside a section (e.g. a mutant drops a JSON property the check reads) is a FAIL of that section, not a crash
			void Run(string n, Action a) { try { a(); } catch (Exception ex) { Ok($"{n}: no exception", false, ex.GetType().Name + ": " + ex.Message); } }
			Run("parsing", Parsing);
			Run("countries", Countries);
			Run("configs", Configs);
			Run("budget", BudgetChecks);
			Run("history", History);
			Run("wiring", () => Wiring(root));
			Run("scan", () => Scan().GetAwaiter().GetResult());
			Run("stage-1 failure kinds", () => HsKinds().GetAwaiter().GetResult());
			var cfgOut = Environment.GetEnvironmentVariable("RAH_FREE_CFGOUT");
			if (!string.IsNullOrEmpty(cfgOut)) WriteConfigs(cfgOut);
			if (Environment.GetEnvironmentVariable("RAH_FREE_LIVE") is string live && live.Length > 0) Live(live).GetAwaiter().GetResult(); // informational
			Console.WriteLine(fail == 0 ? "ALL FREE CHECKS OK" : $"{fail} FAILED");
			return fail == 0 ? 0 : 1;
		}

		static List<FreeConfig.Link> Samples() => new[] { Reality, WsTls, Xhttp, Grpc, Trojan, V6, Vmess, VmessHttp, Ss, SsLegacy }.Select(FreeConfig.Parse).ToList();

		static void Parsing()
		{
			Console.WriteLine("── links → Xray outbounds ──");
			var r = FreeConfig.Parse(Reality); var ro = Ob(r);
			var rs = ro.GetProperty("streamSettings");
			Ok("vless reality: vnext address/port/uuid/flow", r != null && r.Proto == "vless" && r.Host == "144.31.125.60" && r.Port == 443
				&& ro.GetProperty("settings").GetProperty("vnext")[0].GetProperty("users")[0].GetProperty("id").GetString() == "9015f0bc-2053-4ca1-9b9b-a018b97b32d2"
				&& ro.GetProperty("settings").GetProperty("vnext")[0].GetProperty("users")[0].GetProperty("flow").GetString() == "xtls-rprx-vision");
			Ok("vless reality: realitySettings (pbk, sid, sni, fp default chrome)", rs.GetProperty("security").GetString() == "reality"
				&& rs.GetProperty("realitySettings").GetProperty("publicKey").GetString() == "SVgtyuD9khylgHuB0treGekxVSHPOS-wPZTNHUf6zj8"
				&& rs.GetProperty("realitySettings").GetProperty("shortId").GetString() == "85c86a9863"
				&& rs.GetProperty("realitySettings").GetProperty("serverName").GetString() == "www.intel.com"
				&& rs.GetProperty("realitySettings").GetProperty("fingerprint").GetString() == "chrome", rs.ToString());
			Ok("vless reality: stage-1 TLS SNI = reality serverName", r.TlsSni == "www.intel.com");
			Ok("reality without pbk rejected", FreeConfig.Parse(Reality.Replace("pbk=SVgtyuD9khylgHuB0treGekxVSHPOS-wPZTNHUf6zj8&", "")) == null);

			var w = FreeConfig.Parse(WsTls); var ws = Ob(w).GetProperty("streamSettings");
			Ok("vless ws: path decoded + host", ws.GetProperty("network").GetString() == "ws" && ws.GetProperty("wsSettings").GetProperty("path").GetString() == "/ws?ed=2048"
				&& ws.GetProperty("wsSettings").GetProperty("host").GetString() == "cdn.example.org", ws.ToString());
			Ok("vless ws tls: serverName = sni, fingerprint, alpn list", ws.GetProperty("security").GetString() == "tls" && ws.GetProperty("tlsSettings").GetProperty("serverName").GetString() == "sni.example.org"
				&& ws.GetProperty("tlsSettings").GetProperty("fingerprint").GetString() == "firefox"
				&& ws.GetProperty("tlsSettings").GetProperty("alpn").EnumerateArray().Select(x => x.GetString()).SequenceEqual(new[] { "h2", "http/1.1" }) && w.TlsSni == "sni.example.org");
			var noSni = FreeConfig.Parse(WsTls.Replace("&sni=sni.example.org", ""));
			Ok("tls without sni: serverName = Host header", Ob(noSni).GetProperty("streamSettings").GetProperty("tlsSettings").GetProperty("serverName").GetString() == "cdn.example.org" && noSni.TlsSni == "cdn.example.org");

			var x = Ob(FreeConfig.Parse(Xhttp)).GetProperty("streamSettings");
			Ok("vless xhttp: xhttpSettings path/host/mode", x.GetProperty("network").GetString() == "xhttp" && x.GetProperty("xhttpSettings").GetProperty("path").GetString() == "/xh"
				&& x.GetProperty("xhttpSettings").GetProperty("mode").GetString() == "auto" && x.GetProperty("xhttpSettings").GetProperty("host").GetString() == "fi2.example.world");
			Ok("insecure=0 / allowInsecure=0 → certificate checked", !x.GetProperty("tlsSettings").TryGetProperty("allowInsecure", out _));
			var ins = Ob(FreeConfig.Parse(Xhttp.Replace("allowInsecure=0", "allowInsecure=1"))).GetProperty("streamSettings").GetProperty("tlsSettings");
			Ok("allowInsecure=1 kept", ins.TryGetProperty("allowInsecure", out var ai) && ai.GetBoolean());
			var g = Ob(FreeConfig.Parse(Grpc)).GetProperty("streamSettings");
			Ok("vless grpc: serviceName + multiMode", g.GetProperty("network").GetString() == "grpc" && g.GetProperty("grpcSettings").GetProperty("serviceName").GetString() == "svc" && g.GetProperty("grpcSettings").GetProperty("multiMode").GetBoolean());

			var t = FreeConfig.Parse(Trojan); var to = Ob(t);
			Ok("trojan: password decoded, TLS by default", t.Proto == "trojan" && to.GetProperty("settings").GetProperty("servers")[0].GetProperty("password").GetString() == "p@ss"
				&& to.GetProperty("streamSettings").GetProperty("security").GetString() == "tls" && t.TlsSni == "t.example");

			var v = FreeConfig.Parse(Vmess); var vo = Ob(v);
			var vu = vo.GetProperty("settings").GetProperty("vnext")[0];
			Ok("vmess: base64 JSON → vnext + user", v != null && v.Proto == "vmess" && vu.GetProperty("address").GetString() == "5.5.5.5" && vu.GetProperty("port").GetInt32() == 8080
				&& vu.GetProperty("users")[0].GetProperty("id").GetString() == "id-1" && vu.GetProperty("users")[0].GetProperty("security").GetString() == "auto");
			Ok("vmess ws tls: path, host, sni", vo.GetProperty("streamSettings").GetProperty("wsSettings").GetProperty("path").GetString() == "/vp"
				&& vo.GetProperty("streamSettings").GetProperty("tlsSettings").GetProperty("serverName").GetString() == "vs.example" && v.TlsSni == "vs.example");
			var vh = Ob(FreeConfig.Parse(VmessHttp)).GetProperty("streamSettings");
			Ok("vmess tcp + http header obfuscation", vh.GetProperty("tcpSettings").GetProperty("header").GetProperty("type").GetString() == "http"
				&& vh.GetProperty("tcpSettings").GetProperty("header").GetProperty("request").GetProperty("headers").GetProperty("Host")[0].GetString() == "down-cdn.dingtalk.com"
				&& !vh.TryGetProperty("security", out _), vh.ToString());
			Ok("vmess no tls → plain TCP stage 1", FreeConfig.Parse(VmessHttp).TlsSni == null);

			var s = FreeConfig.Parse(Ss); var so = Ob(s).GetProperty("settings").GetProperty("servers")[0];
			Ok("ss SIP002: method + password (quote escaped in JSON)", s.Proto == "shadowsocks" && so.GetProperty("method").GetString() == "aes-256-gcm" && so.GetProperty("password").GetString() == "pa\"ss" && s.Port == 19999);
			var sl = FreeConfig.Parse(SsLegacy);
			Ok("ss legacy (whole base64)", sl != null && sl.Host == "7.7.7.7" && sl.Port == 8388 && Ob(sl).GetProperty("settings").GetProperty("servers")[0].GetProperty("method").GetString() == "chacha20-ietf-poly1305");
			Ok("ss with plugin skipped (Xray has no SIP003 plugins)", FreeConfig.Parse(SsPlugin) == null);
			Ok("ss with an unsupported cipher skipped", FreeConfig.Parse(SsRc4) == null);
			Ok("unsupported schemes / transports skipped", FreeConfig.Parse("hysteria2://pw@1.2.3.4:443?sni=x#h") == null && FreeConfig.Parse("vless://u@1.2.3.4:443?type=kcp&security=none") == null
				&& FreeConfig.Parse("vless://u@1.2.3.4:443?type=quic&security=tls") == null);
			Ok("VLESS encryption other than none skipped", FreeConfig.Parse("vless://u@1.2.3.4:443?security=tls&encryption=mlkem768x25519plus.native.0rtt.abc&type=tcp") == null);
			var six = FreeConfig.Parse(V6);
			Ok("IPv6 host in brackets", six != null && six.Host == "2001:db8::1" && six.Port == 8443);
			Ok("comment / empty lines skipped", FreeConfig.Parse("# @Raydikalx — FINLAND (FI) — 15 configs") == null && FreeConfig.Parse("") == null);
			Ok("config id ignores the #name", FreeConfig.KeyOf(Reality) == FreeConfig.KeyOf(Reality.Substring(0, Reality.IndexOf('#')) + "#other") && FreeConfig.KeyOf(Reality) != FreeConfig.KeyOf(WsTls));
			string text = "#profile-title: x\n" + Reality + "\n" + Reality.Replace("A70BFD", "dup") + "\r\n" + SsPlugin + "\n" + Trojan + "\n";
			var all = FreeConfig.ParseAll(text);
			Ok("ParseAll: supported, de-duplicated, file order", all.Count == 2 && all[0].Proto == "vless" && all[1].Proto == "trojan", all.Count.ToString());
			Ok("ParseAll: whole-base64 subscription decoded", FreeConfig.ParseAll(B64(Reality + "\n" + Trojan)).Count == 2);
			Ok("all sample shapes parse", Samples().All(l => l != null), string.Join(",", Samples().Select(l => l == null ? "null" : l.Proto)));
		}

		static void Countries()
		{
			Console.WriteLine("── countries, sources ──");
			Ok("source = 0xRadikal/Free-v2ray-Configs main", FreeConfig.Repo == "0xRadikal/Free-v2ray-Configs" && FreeConfig.Branch == "main");
			var u = FreeConfig.Urls("Germany");
			Ok("raw GitHub first, then the jsDelivr mirrors (Countries/<file>.txt)", u.Length == 4 && u[0] == "https://raw.githubusercontent.com/0xRadikal/Free-v2ray-Configs/main/Countries/Germany.txt"
				&& u[1] == "https://cdn.jsdelivr.net/gh/0xRadikal/Free-v2ray-Configs@main/Countries/Germany.txt", string.Join(" ", u));
			// 0.12.0-free-route (field log 2026-12-22, AE / GR: «0 کانفیگ از 1 فهرست (هیچ)» with no cache → E130)
			Ok("REPRO more jsDelivr fronts (fastly / gcore) after the main mirror", u.Skip(2).All(x => x.EndsWith("jsdelivr.net/gh/0xRadikal/Free-v2ray-Configs@main/Countries/Germany.txt")) && u.Distinct().Count() == 4);
			Ok("REPRO no cache → the list gets ≥ 9 s (a 10 s scan gave it 2.1 s), then keeps loading in the background", FreeConfig.NoCacheFetchMs >= 9000 && FreeConfig.NoCacheBackgroundMs > FreeConfig.NoCacheFetchMs);
			Ok("~66 countries, unique codes and files", FreeConfig.Countries.Length >= 60 && FreeConfig.Countries.Select(c => c.Code).Distinct().Count() == FreeConfig.Countries.Length
				&& FreeConfig.Countries.Select(c => c.File).Distinct().Count() == FreeConfig.Countries.Length);
			Ok("Iran is not offered as an exit country", !FreeConfig.Countries.Any(c => c.Code == "IR"));
			Ok("country names Persian", FreeConfig.Countries.All(c => c.Name.Any(ch => ch >= 0x0600 && ch <= 0x06FF)));
			Ok("saved country validated (lower case ok, unknown → خودکار)", FreeConfig.Country("de") == "DE" && FreeConfig.Country("ZZ") == "" && FreeConfig.Country(null) == "" && FreeConfig.Country("IR") == "");
			Ok("country → its one file", FreeConfig.FilesFor("FI").SequenceEqual(new[] { "Finland" }));
			var auto = FreeConfig.FilesFor("");
			Ok("«خودکار» → several countries' files (not the 385 KB US list, not Iran)", auto.Length >= 4 && !auto.Contains("United_States") && !auto.Contains("Iran") && auto.Contains("Germany"), string.Join(",", auto));
			Ok("exit check: chosen country only", FreeConfig.ExitOk("DE", "DE") && FreeConfig.ExitOk("de", "de") && !FreeConfig.ExitOk("DE", "NL"));
			Ok("exit check: «خودکار» = any non-Iranian exit", FreeConfig.ExitOk("", "US") && FreeConfig.ExitOk("", "NL") && !FreeConfig.ExitOk("", "IR"));
			Ok("exit check: unknown exit never accepted", !FreeConfig.ExitOk("", "") && !FreeConfig.ExitOk("", null) && !FreeConfig.ExitOk("", "XX") && !FreeConfig.ExitOk("", "T1"));
			Ok("titles: «خودکار (پیشنهادی)» and «نام (CC)»", FreeConfig.Title("") == "خودکار (پیشنهادی)" && FreeConfig.Title("DE") == "آلمان (DE)");
			Ok("mirror raced, not after the first times out", FreeConfig.MirrorStaggerMs > 0 && FreeConfig.MirrorStaggerMs <= 2000);
		}

		static void Configs()
		{
			Console.WriteLine("── xray configs ──");
			var ls = Samples();
			{
				// 0.12.0-free-route (owner's request 2026-12-22): «کانفیگ رایگان» as the Outline / Direct exit — xray dials every free server through rah-outline
				var v = Js(FreeConfig.EngineConfig(ls, 10848, 10876)); var vo = v.GetProperty("outbounds");
				var free = vo.EnumerateArray().Where(o => o.GetProperty("tag").GetString().StartsWith("f-")).ToList();
				Ok("via: every free server dialed through the bypass (proxySettings tag via, transportLayer keeps its own TLS)", free.Count > 0 && free.All(o => o.TryGetProperty("proxySettings", out var ps)
					&& ps.GetProperty("tag").GetString() == FreeConfig.ViaTag && ps.GetProperty("transportLayer").GetBoolean()));
				var via = vo.EnumerateArray().FirstOrDefault(o => o.GetProperty("tag").GetString() == FreeConfig.ViaTag);
				Ok("via: SOCKS outbound to rah-outline's port", via.ValueKind == JsonValueKind.Object && via.GetProperty("protocol").GetString() == "socks"
					&& via.GetProperty("settings").GetProperty("servers")[0].GetProperty("port").GetInt32() == 10876 && via.GetProperty("settings").GetProperty("servers")[0].GetProperty("address").GetString() == "127.0.0.1");
				Ok("via: the bypass is not a balancer pick (selector «f-»)", !FreeConfig.ViaTag.StartsWith("f-"));
				Ok("via: listens on the method's port", v.GetProperty("inbounds")[0].GetProperty("port").GetInt32() == 10848);
				var plain = FreeConfig.EngineConfig(ls, FreeConfig.EnginePort);
				Ok("no via: straight from the user's internet (mode «کانفیگ رایگان», WARP / hybrid through it)", !plain.Contains("proxySettings") && !plain.Contains("\"tag\":\"" + FreeConfig.ViaTag + "\""));
			}
			var sc = Js(FreeConfig.ScanConfig(ls, 46100));
			var ins = sc.GetProperty("inbounds"); var outs = sc.GetProperty("outbounds"); var rules = sc.GetProperty("routing").GetProperty("rules");
			Ok("scan: one SOCKS inbound per config on basePort+i", ins.GetArrayLength() == ls.Count && Enumerable.Range(0, ls.Count).All(i => ins[i].GetProperty("port").GetInt32() == 46100 + i
				&& ins[i].GetProperty("listen").GetString() == "127.0.0.1" && ins[i].GetProperty("protocol").GetString() == "socks"));
			Ok("scan: inbound i routed to config i only", Enumerable.Range(0, ls.Count).All(i => rules[i].GetProperty("inboundTag")[0].GetString() == ins[i].GetProperty("tag").GetString()
				&& rules[i].GetProperty("outboundTag").GetString() == outs[i].GetProperty("tag").GetString()) && outs.EnumerateArray().Select(o => o.GetProperty("tag").GetString()).Distinct().Count() == ls.Count);
			Ok("scan: outbound i is config i", Enumerable.Range(0, ls.Count).All(i => outs[i].GetProperty("protocol").GetString() == ls[i].Proto));
			var ec = Js(FreeConfig.EngineConfig(ls, 10890));
			var eo = ec.GetProperty("outbounds");
			Ok("engine: best + 3 warm backups (4 outbounds, best first)", eo.GetArrayLength() == 1 + FreeConfig.Backups && FreeConfig.Backups >= 2 && FreeConfig.Backups <= 3
				&& eo[0].GetProperty("tag").GetString() == "f-0" && eo[0].GetProperty("protocol").GetString() == ls[0].Proto && eo[1].GetProperty("protocol").GetString() == ls[1].Proto);
			Ok("engine: SOCKS 127.0.0.1:10890 with UDP", ec.GetProperty("inbounds")[0].GetProperty("port").GetInt32() == 10890 && FreeConfig.EnginePort == 10890
				&& ec.GetProperty("inbounds")[0].GetProperty("settings").GetProperty("udp").GetBoolean() && ec.GetProperty("inbounds")[0].GetProperty("listen").GetString() == "127.0.0.1");
			var bal = ec.GetProperty("routing").GetProperty("balancers")[0];
			Ok("engine: all traffic → balancer", ec.GetProperty("routing").GetProperty("rules")[0].GetProperty("balancerTag").GetString() == bal.GetProperty("tag").GetString());
			Ok("engine: leastLoad expected 1 (one carries traffic), fallback = best", bal.GetProperty("strategy").GetProperty("type").GetString() == "leastLoad"
				&& bal.GetProperty("strategy").GetProperty("settings").GetProperty("expected").GetInt32() == 1 && bal.GetProperty("fallbackTag").GetString() == "f-0"
				&& bal.GetProperty("selector")[0].GetString() == "f-");
			var costs = bal.GetProperty("strategy").GetProperty("settings").GetProperty("costs");
			Ok("engine: costs rise with rank (best preferred while alive)", costs.GetArrayLength() == 4 && Enumerable.Range(0, 4).All(i => costs[i].GetProperty("match").GetString() == "f-" + i && costs[i].GetProperty("value").GetDouble() == (i + 1) * (i + 1))
				&& !costs[0].GetProperty("regexp").GetBoolean());
			var obs = ec.GetProperty("observatory");
			Ok("engine: observatory probes every outbound (warm backups, dead best replaced)", obs.GetProperty("subjectSelector")[0].GetString() == "f-"
				&& obs.GetProperty("probeUrl").GetString() == "https://www.gstatic.com/generate_204" && obs.GetProperty("probeInterval").GetString() == "10s");
			Ok("engine: fewer configs than backups → only what exists", Js(FreeConfig.EngineConfig(ls.Take(2).ToList(), 10890)).GetProperty("outbounds").GetArrayLength() == 2);
		}

		static void BudgetChecks()
		{
			Console.WriteLine("── time budget (زمان اسکن / مهلت اتصال / نوع اتصال) ──");
			var b10 = FreeConfig.For(10, -10, false); var b30 = FreeConfig.For(30, -10, true); var bu = FreeConfig.For(0, 0, true);
			Ok("pick fits «زمان اسکن» minus room for the engine", b10.TotalMs == 7000 && b30.TotalMs == 27000 && FreeConfig.EngineRoomMs == 3000, $"{b10.TotalMs} {b30.TotalMs}");
			Ok("unlimited scan time → 45 s", bu.TotalMs == 42000);
			Ok("a chosen «مهلت اتصال» shorter than the scan time caps it", FreeConfig.For(30, 15, true).TotalMs == 12000 && FreeConfig.For(30, 60, true).TotalMs == 27000);
			Ok("«خودکار» connect wait (0 / −10) does not cap", FreeConfig.For(20, 0, true).TotalMs == 17000 && FreeConfig.For(20, -10, true).TotalMs == 17000);
			Ok("at least 6 s", FreeConfig.For(30, 5, true).TotalMs == 6000);
			Ok("fetch ≤ 30 % (8 s cap)", b10.FetchMs == 2100 && bu.FetchMs == 8000);
			Ok("stage 2 size grows with the scan time", b10.Stage2Count == 12 && FreeConfig.For(20, 0, false).Stage2Count == 20 && b30.Stage2Count == 32 && bu.Stage2Count == 48);
			Ok("stage 3: full scan 5, quick 3", b30.Stage3Count == 5 && b10.Stage3Count == 3 && b10.Full == false && b30.Full);
			var sp = b30.Split(20000);
			Ok("split ¼ / ½ / ¼", sp.S1 == 5000 && sp.S2 == 10000 && sp.S3 == 5000);
		}

		static void History()
		{
			Console.WriteLine("── success history ──");
			long now = 1_800_000_000;
			var h = new Dictionary<string, FreeConfig.Hist>();
			FreeConfig.Record(h, "a", true, now); FreeConfig.Record(h, "a", true, now);
			FreeConfig.Record(h, "b", false, now);
			Ok("record ok/fail", h["a"].Ok == 2 && h["a"].LastOk == now && h["b"].Fail == 1 && h["b"].Ok == 0);
			Ok("bonus for previously working, none for failing", FreeConfig.Bonus(h, "a", now) == 200 && FreeConfig.Bonus(h, "b", now) == 0 && FreeConfig.Bonus(h, "zz", now) == 0);
			for (int i = 0; i < 9; i++) FreeConfig.Record(h, "a", true, now);
			Ok("bonus capped at 300 ms", FreeConfig.Bonus(h, "a", now) == 300);
			Ok("bonus only when it worked within 7 days", FreeConfig.Bonus(h, "a", now + 8 * 86400) == 0 && FreeConfig.Bonus(h, "a", now + 6 * 86400) == 300);
			var round = FreeConfig.LoadHistory(FreeConfig.SaveHistory(h, now));
			Ok("save/load round trip", round.Count == 2 && round["a"].Ok == h["a"].Ok && round["a"].LastOk == now && round["b"].Fail == 1);
			Ok("entries unseen for 30 days dropped", FreeConfig.SaveHistory(h, now + 31 * 86400).Length == 0 && FreeConfig.SaveHistory(h, now + 29 * 86400).Length == 2);
			Ok("bad lines ignored", FreeConfig.LoadHistory(new[] { "x", "k 1 2", "k a b c d" }).Count == 0);
			var order = FreeConfig.Stage2Order(new[] { ("slow-known", 900), ("fast", 50), ("dead", -1), ("mid", 300) }, x => x.Item2, x => x.Item1 == "slow-known" ? 200 : 0, 2);
			Ok("stage 2 order: previously working first, then fastest handshake; unreachable never", order.Select(x => x.Item1).SequenceEqual(new[] { "slow-known", "fast" }), string.Join(",", order.Select(x => x.Item1)));
			Ok("score: a finished download counts; unfinished ranks behind", FreeConfig.Score(300, 256000, 800, 0) < FreeConfig.Score(250, 100000, 3000, 0) && FreeConfig.Score(300, 256000, 800, 0) == 1100
				&& FreeConfig.Score(200, 0, 0, 0) > FreeConfig.Score(200, 100000, 3000, 0));
			Ok("trace: loc read as soon as its line ends (not at the server's close)", FreeProbe.LocOf("HTTP/1.1 200 OK\r\n\r\nfl=1\nip=1.2.3.4\nloc=DE\n") == "DE"
				&& FreeProbe.LocOf("fl=1\nip=1.2.3.4\nloc=D") == null && FreeProbe.LocOf("fl=1\nip=1.2.3.4\n") == null);
			Ok("score: history bonus subtracted", FreeConfig.Score(300, 256000, 800, 200) == 900);
		}

		// ── fake network / xray ─────────────────────────────────────────────────────────────────────────────────────────────────────
		sealed class Srv { internal bool Hang; internal int Hs = 50; internal int ProbeMs = 200; internal string Loc = "DE"; internal long Bytes = 256000; internal int DlMs = 1000; }
		sealed class Fake
		{
			internal readonly Dictionary<string, Srv> Hosts = new();
			internal readonly Dictionary<string, string> Bodies = new(); // url → body (missing = failure)
			internal readonly ConcurrentBag<string> Gets = new(), Probed = new(), Downloaded = new(), Handshaken = new();
			internal int GetDelayMs; internal long Now = 1_800_000_000;
			internal List<string> ScanHosts = new(); internal int Started, Stopped;
			internal FreeConfigScan.Io Io(string dir) => new FreeConfigScan.Io
			{
				Dir = dir, Now = () => Now,
				Get = async (u, ms, ct) => { Gets.Add(u); if (GetDelayMs > 0) await Task.Delay(GetDelayMs, ct); return Bodies.TryGetValue(u, out var b) ? b : null; },
				Handshake = async (h, p, sni, ms, ct) => { Handshaken.Add(h); var s = Hosts.TryGetValue(h, out var x) ? x : null; if (s == null) return -1; if (s.Hs < 0) return s.Hs; await Task.Delay(s.Hang ? s.Hs : Math.Min(s.Hs, ms), ct); return s.Hs <= ms ? s.Hs : -1; },
				StartXray = (cfg, log) =>
				{
					var j = Js(File.ReadAllText(cfg)); Started++;
					ScanHosts = j.GetProperty("outbounds").EnumerateArray().Select(o => { var st = o.GetProperty("settings"); return (st.TryGetProperty("vnext", out var vn) ? vn : st.GetProperty("servers"))[0].GetProperty("address").GetString(); }).ToList();
					return new Stop(() => Stopped++);
				},
				Probe = async (port, ms, ct) =>
				{
					var h = ScanHosts[port - FreeConfig.ScanBasePort]; Probed.Add(h);
					var s = Hosts[h]; if (s.ProbeMs < 0) return (-1, null);
					await Task.Delay(s.Hang ? s.ProbeMs : Math.Min(s.ProbeMs, ms), ct); // Hang: a socket that ignores its own timeout (only the stage's cancel ends it)
					return s.ProbeMs <= ms ? (s.ProbeMs, s.Loc) : (-1, null);
				},
				Download = async (port, ms, ct) =>
				{
					var h = ScanHosts[port - FreeConfig.ScanBasePort]; Downloaded.Add(h);
					var s = Hosts[h]; await Task.Delay(s.Hang ? s.DlMs : Math.Min(50, ms), ct); return (s.Bytes, s.DlMs);
				},
			};
		}
		sealed class Stop : IDisposable { readonly Action a; internal Stop(Action a) { this.a = a; } public void Dispose() => a(); }
		static string Line(string host, int port = 443) => $"trojan://pw@{host}:{port}?sni={host}#{host}";
		static string Dir() { var d = Path.Combine(Path.GetTempPath(), "rah-free-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }
		static FreeConfig.Budget B(int total, bool full = true, int s2 = 12, int s3 = 3) => new FreeConfig.Budget { TotalMs = total, FetchMs = 800, Stage2Count = s2, Stage3Count = s3, Full = full };

		static async Task Scan()
		{
			Console.WriteLine("── staged pick (fake network + xray) ──");
			string de = FreeConfig.Urls("Germany")[0], deMirror = FreeConfig.Urls("Germany")[1];

			// lists: raw GitHub filtered → jsDelivr; cached on disk
			{
				var f = new Fake(); var dir = Dir();
				f.Bodies[deMirror] = Line("a.de") + "\n" + Line("b.de");
				f.Hosts["a.de"] = new Srv(); f.Hosts["b.de"] = new Srv();
				var swF = Stopwatch.StartNew();
				var o = await FreeConfigScan.RunAsync(f.Io(dir), "DE", B(4000), CancellationToken.None);
				Ok("fetch: raw GitHub fails → jsDelivr mirror", o.Parsed == 2 && f.Gets.Contains(de) && f.Gets.Contains(deMirror), o.Lines.FirstOrDefault());
				// 0.12.0-free-route: with no cache the list gets ≥ 9 s — a failed raw GitHub must still hand over to the mirror at once, not after that wait
				Ok("fetch: failed source → next mirror at once (no cache: not after the long list wait)", swF.ElapsedMilliseconds < 4000 + 1500, $"{swF.ElapsedMilliseconds} ms");
				Ok("fetch: list cached on disk", File.Exists(FreeConfigScan.CacheFile(dir, "Germany")) && FreeConfig.ParseAll(File.ReadAllText(FreeConfigScan.CacheFile(dir, "Germany"))).Count == 2);
				// later: offline (both mirrors down), cache older than CacheFresh → the cache still connects
				var f2 = new Fake { Now = f.Now }; f2.Hosts["a.de"] = new Srv(); f2.Hosts["b.de"] = new Srv();
				File.SetLastWriteTimeUtc(FreeConfigScan.CacheFile(dir, "Germany"), DateTime.UtcNow.AddHours(-5));
				f2.Now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
				var o2 = await FreeConfigScan.RunAsync(f2.Io(dir), "DE", B(4000), CancellationToken.None);
				Ok("fetch fails → stale cache used", o2.Parsed == 2 && o2.FromCache && o2.Ranked.Count == 2 && f2.Gets.Count > 0, o2.Lines.FirstOrDefault());
				// fresh cache: used without waiting for the network
				File.SetLastWriteTimeUtc(FreeConfigScan.CacheFile(dir, "Germany"), DateTime.UtcNow.AddMinutes(-5));
				var f3 = new Fake { Now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), GetDelayMs = 3000 }; f3.Hosts["a.de"] = new Srv(); f3.Hosts["b.de"] = new Srv();
				var sw = Stopwatch.StartNew();
				var o3 = await FreeConfigScan.RunAsync(f3.Io(dir), "DE", B(6000), CancellationToken.None);
				Ok("fresh cache (< 30 min) used at once, refreshed in the background", o3.Parsed == 2 && !o3.FromCache && sw.ElapsedMilliseconds < 2500, $"{sw.ElapsedMilliseconds} ms");
				var f4 = new Fake(); var o4 = await FreeConfigScan.RunAsync(f4.Io(Dir()), "DE", B(3000), CancellationToken.None);
				Ok("no list, no cache → E130", o4.Ranked.Count == 0 && o4.Why != null && o4.Why.StartsWith(FreeConfig.FreeNoList));
				var f5 = new Fake(); f5.Bodies[de] = Line("r.de"); f5.Bodies[deMirror] = Line("m.de"); f5.Hosts["r.de"] = new Srv(); f5.Hosts["m.de"] = new Srv();
				var o5 = await FreeConfigScan.RunAsync(f5.Io(Dir()), "DE", B(3000), CancellationToken.None);
				Ok("raw GitHub answering wins (mirror not needed)", o5.Ranked.Count == 1 && o5.Ranked[0].Host == "r.de");
			}

			// «خودکار» fetches several countries
			{
				var f = new Fake();
				foreach (var file in FreeConfig.FilesFor("")) { f.Bodies[FreeConfig.Urls(file)[0]] = Line(file + ".x"); f.Hosts[file + ".x"] = new Srv { Loc = "NL" }; }
				var o = await FreeConfigScan.RunAsync(f.Io(Dir()), "", B(4000), CancellationToken.None);
				Ok("«خودکار»: every listed country's file fetched and merged", o.Parsed == FreeConfig.FilesFor("").Length && o.Verified == o.Parsed, $"{o.Parsed}/{o.Verified}");
			}

			// stage 1 filters, stage 2 exit country, stage 3 download decides
			{
				var f = new Fake(); var hosts = new[] { "dead", "us1", "de-slowdl", "de-fastdl", "de3", "ir1" };
				f.Bodies[de] = string.Join("\n", hosts.Select(h => Line(h)));
				f.Hosts["dead"] = new Srv { Hs = -1 };
				f.Hosts["us1"] = new Srv { Loc = "US", ProbeMs = 50 };
				f.Hosts["de-slowdl"] = new Srv { ProbeMs = 100, DlMs = 2500 };
				f.Hosts["de-fastdl"] = new Srv { ProbeMs = 180, DlMs = 600 };
				f.Hosts["de3"] = new Srv { ProbeMs = 400, DlMs = 900 };
				f.Hosts["ir1"] = new Srv { Loc = "IR", ProbeMs = 60 };
				var o = await FreeConfigScan.RunAsync(f.Io(Dir()), "DE", B(6000), CancellationToken.None);
				Ok("stage 1: unreachable server never reaches stage 2", !f.ScanHosts.Contains("dead") && f.Handshaken.Contains("dead") && o.Reached == 5);
				Ok("stage 2: real request through xray for every reached config", f.Started == 1 && new[] { "us1", "de-slowdl", "de-fastdl", "de3", "ir1" }.All(f.Probed.Contains));
				Ok("stage 2: exit country must match (US / IR exits rejected)", o.Ranked.All(l => l.Host.StartsWith("de")) && o.WrongExit == 2 && o.Verified == 3, string.Join(",", o.Ranked.Select(l => l.Host)));
				Ok("stage 3: 256 KB download decides (faster download beats a lower delay)", o.Ranked[0].Host == "de-fastdl" && o.Ranked[1].Host == "de3", string.Join(",", o.Ranked.Select(l => l.Host)));
				Ok("stage 3 only on verified configs", !f.Downloaded.Contains("us1") && !f.Downloaded.Contains("ir1"));
				Ok("scan xray stopped after the pick", f.Stopped == 1);
				Ok("exit of the best reported", o.ExitLoc == "DE");
				var o2 = await FreeConfigScan.RunAsync(new Fake { Bodies = { [FreeConfig.Urls("Finland")[0]] = Line("us1") }, Hosts = { ["us1"] = new Srv { Loc = "US" } } }.Io(Dir()), "FI", B(3000), CancellationToken.None);
				Ok("only wrong exits → E133 (pick another country)", o2.Ranked.Count == 0 && o2.Why.StartsWith(FreeConfig.FreeWrongExit));
				var o3 = await FreeConfigScan.RunAsync(new Fake { Bodies = { [de] = Line("x1") }, Hosts = { ["x1"] = new Srv { ProbeMs = -1 } } }.Io(Dir()), "DE", B(3000), CancellationToken.None);
				Ok("reached but no real answer → E132", o3.Ranked.Count == 0 && o3.Why.StartsWith(FreeConfig.FreeNoneWorked));
				var o4 = await FreeConfigScan.RunAsync(new Fake { Bodies = { [de] = Line("x2") }, Hosts = { ["x2"] = new Srv { Hs = -1 } } }.Io(Dir()), "DE", B(3000), CancellationToken.None);
				Ok("none reached → E131", o4.Ranked.Count == 0 && o4.Why.StartsWith(FreeConfig.FreeNoneReached));
			}

			// stage 3 only on the top few
			{
				var f = new Fake(); var hs = Enumerable.Range(0, 8).Select(i => "h" + i).ToList();
				f.Bodies[de] = string.Join("\n", hs.Select(h => Line(h)));
				for (int i = 0; i < hs.Count; i++) f.Hosts[hs[i]] = new Srv { ProbeMs = 50 + 30 * i };
				var o = await FreeConfigScan.RunAsync(f.Io(Dir()), "DE", B(6000, true, 12, 3), CancellationToken.None);
				Ok("stage 3: only the top Stage3Count (by delay) downloaded", f.Downloaded.Count == 3 && new[] { "h0", "h1", "h2" }.All(f.Downloaded.Contains), string.Join(",", f.Downloaded));
				Ok("ranked list keeps every verified config (best first, backups after)", o.Ranked.Count == 8 && o.Ranked[0].Host == "h0");
			}

			// stage 2 size cap + history preference
			{
				var dir = Dir(); var f = new Fake(); var hs = Enumerable.Range(0, 10).Select(i => "k" + i).ToList();
				f.Bodies[de] = string.Join("\n", hs.Select(h => Line(h)));
				for (int i = 0; i < hs.Count; i++) f.Hosts[hs[i]] = new Srv { Hs = 10 + 20 * i, ProbeMs = i == 9 ? 100 : -1 };
				var o = await FreeConfigScan.RunAsync(f.Io(dir), "DE", B(6000, true, 4, 3), CancellationToken.None);
				Ok("stage 2 tests at most Stage2Count (fastest handshakes)", f.ScanHosts.Count == 4 && f.ScanHosts.SequenceEqual(new[] { "k0", "k1", "k2", "k3" }) && o.Ranked.Count == 0, string.Join(",", f.ScanHosts));
				var hist = FreeConfig.LoadHistory(File.ReadAllLines(FreeConfigScan.HistoryFile(dir)));
				Ok("failures recorded in the history", hs.Take(4).All(h => hist.TryGetValue(FreeConfig.KeyOf(Line(h)), out var x) && x.Fail == 1));
				// k9 worked before → it gets into stage 2 although its handshake is the slowest
				var h2 = new Dictionary<string, FreeConfig.Hist>(); FreeConfig.Record(h2, FreeConfig.KeyOf(Line("k9")), true, f.Now); FreeConfig.Record(h2, FreeConfig.KeyOf(Line("k9")), true, f.Now);
				File.WriteAllLines(FreeConfigScan.HistoryFile(dir), FreeConfig.SaveHistory(h2, f.Now));
				var g = new Fake { Now = f.Now }; foreach (var kv in f.Bodies) g.Bodies[kv.Key] = kv.Value; foreach (var kv in f.Hosts) g.Hosts[kv.Key] = kv.Value;
				var o2 = await FreeConfigScan.RunAsync(g.Io(dir), "DE", B(6000, true, 4, 3), CancellationToken.None);
				Ok("previously working config preferred (enters stage 2 first, connects)", g.ScanHosts.FirstOrDefault() == "k9" && o2.Ranked.Count == 1 && o2.Ranked[0].Host == "k9", string.Join(",", g.ScanHosts));
				var hist2 = FreeConfig.LoadHistory(File.ReadAllLines(FreeConfigScan.HistoryFile(dir)));
				Ok("success recorded in the history", hist2[FreeConfig.KeyOf(Line("k9"))].Ok == 3 && hist2[FreeConfig.KeyOf(Line("k9"))].LastOk == g.Now);
			}

			// the real stage-2 probe against a local SOCKS5 server that answers the trace and keeps the connection open (a proxy slow to pass on the close)
			{
				var lis = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); lis.Start();
				int lp = ((System.Net.IPEndPoint)lis.LocalEndpoint).Port; string seenHost = null;
				var srv = Task.Run(async () =>
				{
					using var c = await lis.AcceptTcpClientAsync(); var st = c.GetStream(); var b = new byte[1024];
					await st.ReadAsync(b, 0, 3); await st.WriteAsync(new byte[] { 5, 0 }, 0, 2);
					int n = await st.ReadAsync(b, 0, b.Length); seenHost = Encoding.ASCII.GetString(b, 5, b[4]);
					await st.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 }, 0, 10);
					await st.ReadAsync(b, 0, b.Length);
					var body = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\n\r\nfl=1\nh=www.cloudflare.com\nip=1.2.3.4\nloc=NL\ntls=off\n");
					await st.WriteAsync(body, 0, body.Length); await Task.Delay(5000);
				});
				var swt = Stopwatch.StartNew();
				var tr = await FreeProbe.TraceAsync(lp, 3000, CancellationToken.None);
				Ok("stage-2 probe: real SOCKS5 + HTTP trace, answer as soon as loc= arrives (server keeps the connection open)", tr.Ms >= 0 && tr.Loc == "NL" && swt.ElapsedMilliseconds < 1500 && seenHost == FreeConfig.ProbeHost,
					$"{tr.Ms} ms {tr.Loc} host {seenHost}");
				lis.Stop();
			}

			// pool cap (the US list has ~1400): a config that worked before is in the pool even far down the list
			{
				var dir = Dir(); var f = new Fake(); var hs = Enumerable.Range(0, FreeConfig.PoolCap + 10).Select(i => "p" + i).ToList();
				f.Bodies[de] = string.Join("\n", hs.Select(h => Line(h)));
				foreach (var h in hs) f.Hosts[h] = new Srv { Hs = -1 };
				string last = hs[hs.Count - 1]; f.Hosts[last] = new Srv();
				var hh = new Dictionary<string, FreeConfig.Hist>(); FreeConfig.Record(hh, FreeConfig.KeyOf(Line(last)), true, f.Now);
				File.WriteAllLines(FreeConfigScan.HistoryFile(dir), FreeConfig.SaveHistory(hh, f.Now));
				var o = await FreeConfigScan.RunAsync(f.Io(dir), "DE", B(4000), CancellationToken.None);
				Ok("pool capped at PoolCap; previously working config kept in it even at the end of the list", f.Handshaken.Count == FreeConfig.PoolCap && f.Handshaken.Contains(last) && o.Ranked.Count == 1, $"{f.Handshaken.Count} handshakes");
			}

			// quick vs full scan
			{
				Fake Mk() { var f = new Fake(); var hs = Enumerable.Range(0, 16).Select(i => "q" + i).ToList(); f.Bodies[de] = string.Join("\n", hs.Select(h => Line(h))); for (int i = 0; i < hs.Count; i++) f.Hosts[hs[i]] = new Srv { Hs = 5 + i * 10, ProbeMs = i < 4 ? 30 : 1500 }; return f; }
				var fq = Mk(); var sw = Stopwatch.StartNew();
				var oq = await FreeConfigScan.RunAsync(fq.Io(Dir()), "DE", B(8000, false, 16, 3), CancellationToken.None);
				long quick = sw.ElapsedMilliseconds;
				var ff = Mk(); sw.Restart();
				var of = await FreeConfigScan.RunAsync(ff.Io(Dir()), "DE", B(8000, true, 16, 3), CancellationToken.None);
				long full = sw.ElapsedMilliseconds;
				Ok("«اسکن سریع»: stage 2 ends once best + backups verified (others cut)", oq.Verified == 1 + FreeConfig.Backups && quick < 1400, $"{quick} ms, verified {oq.Verified}");
				Ok("«اسکن کامل»: every stage-2 config measured within the time", of.Verified == 16 && full >= 1400, $"{full} ms, verified {of.Verified}");
				var fs = new Fake(); var hs1 = Enumerable.Range(0, 30).Select(i => "s" + i).ToList(); fs.Bodies[de] = string.Join("\n", hs1.Select(h => Line(h)));
				for (int i = 0; i < hs1.Count; i++) fs.Hosts[hs1[i]] = new Srv { Hs = 20 + i * 100 };
				sw.Restart(); await FreeConfigScan.RunAsync(fs.Io(Dir()), "DE", B(8000, false, 3, 3), CancellationToken.None);
				Ok("«اسکن سریع»: stage 1 ends once enough answered for stage 2", fs.Handshaken.Count < 30 || sw.ElapsedMilliseconds < 1500, $"{sw.ElapsedMilliseconds} ms");
			}

			// the whole pick stays inside its time
			{
				var f = new Fake(); var hs = Enumerable.Range(0, 40).Select(i => "t" + i).ToList();
				f.Bodies[de] = string.Join("\n", hs.Select(h => Line(h)));
				for (int i = 0; i < hs.Count; i++) f.Hosts[hs[i]] = new Srv { Hs = 2500, ProbeMs = 5000, DlMs = 9000 };
				var sw = Stopwatch.StartNew();
				var o = await FreeConfigScan.RunAsync(f.Io(Dir()), "DE", B(3000, true, 40, 5), CancellationToken.None);
				Ok("slow servers: pick ends within its budget (no wait past the scan time)", sw.ElapsedMilliseconds < 3000 + 900 && o.Ranked.Count == 0, $"{sw.ElapsedMilliseconds} ms");
				var fh = new Fake(); fh.Bodies[de] = string.Join("\n", hs.Select(h => Line(h)));
				foreach (var h in hs) fh.Hosts[h] = new Srv { Hs = 6000, Hang = true };
				sw.Restart(); await FreeConfigScan.RunAsync(fh.Io(Dir()), "DE", B(3000, true, 40, 5), CancellationToken.None);
				Ok("stage 1 cut at its share of the time even if a handshake ignores its timeout", sw.ElapsedMilliseconds < 3000 + 900, $"{sw.ElapsedMilliseconds} ms");
				var fp = new Fake(); fp.Bodies[de] = string.Join("\n", hs.Select(h => Line(h)));
				foreach (var h in hs) fp.Hosts[h] = new Srv { Hs = 5, ProbeMs = 6000, Hang = true };
				sw.Restart(); await FreeConfigScan.RunAsync(fp.Io(Dir()), "DE", B(3000, true, 40, 5), CancellationToken.None);
				Ok("stage 2 cut at its share of the time even if a request ignores its timeout", sw.ElapsedMilliseconds < 3000 + 900, $"{sw.ElapsedMilliseconds} ms");
				var fd = new Fake(); fd.Bodies[de] = Line("d1"); fd.Hosts["d1"] = new Srv { Hs = 5, ProbeMs = 5, DlMs = 6000, Hang = true };
				sw.Restart(); var od = await FreeConfigScan.RunAsync(fd.Io(Dir()), "DE", B(3000, true), CancellationToken.None);
				Ok("stage 3 cut at the end of the budget even if a download ignores its timeout (config still used)", sw.ElapsedMilliseconds < 3000 + 900 && od.Ranked.Count == 1, $"{sw.ElapsedMilliseconds} ms");
				var f2 = new Fake(); f2.Bodies[de] = Line("ok1"); f2.Hosts["ok1"] = new Srv { DlMs = 9000, Bytes = 1000 };
				sw.Restart();
				var o2 = await FreeConfigScan.RunAsync(f2.Io(Dir()), "DE", B(3000, true), CancellationToken.None);
				Ok("cancel token honoured", await Cancelled(), "");
			}
		}
		static async Task<bool> Cancelled()
		{
			var f = new Fake(); f.Bodies[FreeConfig.Urls("Germany")[0]] = Line("c1"); f.Hosts["c1"] = new Srv { Hs = 3000 };
			using var cts = new CancellationTokenSource(300);
			try { await FreeConfigScan.RunAsync(f.Io(Dir()), "DE", B(8000), cts.Token); return false; } catch (OperationCanceledException) { return true; }
		}

		/// <summary>
		/// 0.12.2-ui (Q1, owner log: stage 1 «0 از 8» right after a disconnect, no reason given): each failed stage-1 handshake carries its kind
		/// (DNS / refused / route / TLS cut / timeout) and the «مرحلهٔ ۱» line counts them.
		/// </summary>
		static async Task HsKinds()
		{
			System.Net.Sockets.SocketException Se(System.Net.Sockets.SocketError e) => new System.Net.Sockets.SocketException((int)e);
			Ok("Q1 kind: DNS (host not found / no data / try again)", FreeProbe.KindOf(Se(System.Net.Sockets.SocketError.HostNotFound), false, false) == FreeProbe.HsDns
				&& FreeProbe.KindOf(Se(System.Net.Sockets.SocketError.NoData), false, false) == FreeProbe.HsDns && FreeProbe.KindOf(Se(System.Net.Sockets.SocketError.TryAgain), false, false) == FreeProbe.HsDns);
			Ok("Q1 kind: refused", FreeProbe.KindOf(Se(System.Net.Sockets.SocketError.ConnectionRefused), false, false) == FreeProbe.HsRefused);
			Ok("Q1 kind: route (network / host unreachable, network down)", FreeProbe.KindOf(Se(System.Net.Sockets.SocketError.NetworkUnreachable), false, false) == FreeProbe.HsRoute
				&& FreeProbe.KindOf(Se(System.Net.Sockets.SocketError.HostUnreachable), false, false) == FreeProbe.HsRoute && FreeProbe.KindOf(Se(System.Net.Sockets.SocketError.NetworkDown), false, false) == FreeProbe.HsRoute);
			Ok("Q1 kind: socket timeout and any cancelled try = timeout", FreeProbe.KindOf(Se(System.Net.Sockets.SocketError.TimedOut), false, false) == FreeProbe.HsTimeout
				&& FreeProbe.KindOf(Se(System.Net.Sockets.SocketError.HostNotFound), false, true) == FreeProbe.HsTimeout && FreeProbe.KindOf(new IOException("x"), true, true) == FreeProbe.HsTimeout);
			Ok("Q1 kind: a cut during TLS = TLS; the same error while connecting = other", FreeProbe.KindOf(new IOException("reset"), true, false) == FreeProbe.HsTls
				&& FreeProbe.KindOf(new IOException("reset", Se(System.Net.Sockets.SocketError.ConnectionReset)), true, false) == FreeProbe.HsTls
				&& FreeProbe.KindOf(new InvalidOperationException(), true, false) == FreeProbe.HsTls && FreeProbe.KindOf(new IOException("reset"), false, false) == FreeProbe.HsOther && FreeProbe.KindOf(new InvalidOperationException(), false, false) == FreeProbe.HsOther);
			Ok("Q1 kind: wrapped socket error read from the inner exception", FreeProbe.KindOf(new IOException("x", Se(System.Net.Sockets.SocketError.HostNotFound)), false, false) == FreeProbe.HsDns);
			Ok("Q1 kinds are distinct negatives (all count as «no answer»)", new[] { FreeProbe.HsTimeout, FreeProbe.HsDns, FreeProbe.HsRefused, FreeProbe.HsRoute, FreeProbe.HsTls, FreeProbe.HsOther }.Distinct().Count() == 6
				&& new[] { FreeProbe.HsTimeout, FreeProbe.HsDns, FreeProbe.HsRefused, FreeProbe.HsRoute, FreeProbe.HsTls, FreeProbe.HsOther }.All(x => x < 0) && FreeProbe.HsTimeout == -1);
			Ok("Q1 text of each kind", FreeProbe.HsText(FreeProbe.HsDns) == "نام سرور پیدا نشد (DNS)" && FreeProbe.HsText(FreeProbe.HsRefused) == "سرور اتصال را رد کرد"
				&& FreeProbe.HsText(FreeProbe.HsRoute) == "مسیر شبکه آماده نبود" && FreeProbe.HsText(FreeProbe.HsTls) == "دست‌دهی TLS قطع شد" && FreeProbe.HsText(FreeProbe.HsOther) == "خطای دیگر"
				&& FreeProbe.HsText(FreeProbe.HsTimeout) == "در مهلت جوابی نیامد" && FreeProbe.HsText(-99) == "خطای دیگر");
			var sum = FreeProbe.HsSummary(new[] { 50, -2, -2, -1, -2, -4, 80, -1 });
			Ok("Q1 summary: counts per kind, most first, answers left out", sum == "3× نام سرور پیدا نشد (DNS)، 2× در مهلت جوابی نیامد، 1× مسیر شبکه آماده نبود", sum);
			Ok("Q1 summary: a tie lists the kinds in a fixed order; nothing failed = \"\"", FreeProbe.HsSummary(new[] { -1, -3 }) == "1× در مهلت جوابی نیامد، 1× سرور اتصال را رد کرد"
				&& FreeProbe.HsSummary(new[] { 10, 20 }) == "" && FreeProbe.HsSummary(null) == "");
			// real sockets: a closed local port is refused (Windows and Linux both answer RST on loopback)
			var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start(); int closed = ((System.Net.IPEndPoint)l.LocalEndpoint).Port; l.Stop();
			int rf = await FreeProbe.HandshakeAsync("127.0.0.1", closed, null, 8000, CancellationToken.None); // Windows answers a closed loopback port after ~2 s of SYN retries
			Ok("Q1 real: closed local port → refused (was a bare -1)", rf == FreeProbe.HsRefused, rf.ToString());
			// a TCP server that closes right after accept: TLS handshake cut
			var l2 = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l2.Start(); int cut = ((System.Net.IPEndPoint)l2.LocalEndpoint).Port;
			_ = Task.Run(async () => { try { var c = await l2.AcceptTcpClientAsync(); await c.GetStream().ReadAsync(new byte[16], 0, 16); c.Client.LingerState = new System.Net.Sockets.LingerOption(true, 0); c.Close(); } catch { } }); // reads the TLS hello, then resets
			int tc = await FreeProbe.HandshakeAsync("127.0.0.1", cut, "example.com", 2000, CancellationToken.None); l2.Stop();
			Ok("Q1 real: server cuts during TLS → TLS kind", tc == FreeProbe.HsTls, tc.ToString());
			// a TCP server that never answers the TLS hello → timeout
			var l3 = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l3.Start(); int mute = ((System.Net.IPEndPoint)l3.LocalEndpoint).Port;
			System.Net.Sockets.TcpClient held = null; _ = Task.Run(async () => { try { held = await l3.AcceptTcpClientAsync(); } catch { } });
			int to = await FreeProbe.HandshakeAsync("127.0.0.1", mute, "example.com", 400, CancellationToken.None); l3.Stop(); held?.Close();
			Ok("Q1 real: silent server → timeout", to == FreeProbe.HsTimeout, to.ToString());
			// the scan: the stage-1 line names the reasons and each failed row keeps its own
			var f = new Fake(); string de = FreeConfig.Urls("Germany")[0];
			var hosts = new[] { "ok1", "dns1", "dns2", "ref1", "slow1" };
			f.Bodies[de] = string.Join("\n", hosts.Select(h => Line(h)));
			f.Hosts["ok1"] = new Srv(); f.Hosts["dns1"] = new Srv { Hs = FreeProbe.HsDns }; f.Hosts["dns2"] = new Srv { Hs = FreeProbe.HsDns };
			f.Hosts["ref1"] = new Srv { Hs = FreeProbe.HsRefused }; f.Hosts["slow1"] = new Srv { Hs = -1 };
			var dir = Path.Combine(Path.GetTempPath(), "rah-free-q1-" + Guid.NewGuid().ToString("N").Substring(0, 6));
			var o = await FreeConfigScan.RunAsync(f.Io(dir), "DE", B(3000), CancellationToken.None);
			var s1 = o.Lines.FirstOrDefault(x => x.StartsWith("مرحلهٔ ۱")) ?? "";
			Ok("Q1 scan: REPRO stage-1 line says why («علت جواب نگرفتن: 2× DNS، 1× رد، 1× مهلت»)", s1.EndsWith("؛ علت جواب نگرفتن: 2× نام سرور پیدا نشد (DNS)، 1× در مهلت جوابی نیامد، 1× سرور اتصال را رد کرد") && s1.Contains("1 از 5 جواب دادند"), s1);
			Ok("Q1 scan: each failed config keeps its own reason (rows of «انتخاب کانفیگ»)", o.Tried.Any(t => t.Link.Host == "dns1" && t.Why == "دست‌دهی TCP/TLS جواب نداد: نام سرور پیدا نشد (DNS)")
				&& o.Tried.Any(t => t.Link.Host == "ref1" && t.Why.EndsWith("سرور اتصال را رد کرد")) && o.Tried.Any(t => t.Link.Host == "slow1" && t.Why.EndsWith("در مهلت جوابی نیامد")), string.Join(" | ", o.Tried.Select(t => t.Link.Host + ":" + t.Why)));
			var f2 = new Fake(); f2.Bodies[de] = Line("ok2"); f2.Hosts["ok2"] = new Srv();
			var o2 = await FreeConfigScan.RunAsync(f2.Io(dir + "b"), "DE", B(3000), CancellationToken.None);
			Ok("Q1 scan: all answered → no reason part", o2.Lines.Any(x => x.StartsWith("مرحلهٔ ۱") && x.EndsWith("ثانیه)")), string.Join(" / ", o2.Lines));
		}

		static void Wiring(string root)
		{
			Console.WriteLine("── settings + app wiring ──");
			Ok("default country «خودکار»", Methods.FreeCountry == "" && Methods.Lines().Contains("free.country="));
			Methods.Apply(new[] { "free.country=de" });
			Ok("saved country read back and written (methods.txt free.country)", Methods.FreeCountry == "DE" && Methods.Lines().Contains("free.country=DE"));
			Methods.Apply(new[] { "free.country=" }); Ok("«خودکار» saved as empty", Methods.FreeCountry == "");
			Ok("Mode.Free appended (saved mode indices 0–7 unchanged)", (int)Mode.Free == 8 && (int)Mode.Hybrid == 7);
			Ok("not offered the Cloudflare combination (own engine)", !CfPlan.Offered(Mode.Free));
			string eng = Src(root, "src/app/Rah/Engines.cs"), mf = Src(root, "src/app/Rah/MainForm.cs"), ui = Src(root, "src/app/Rah/UiText.cs");
			Ok("engine: Mode.Free = one xray candidate, never in Auto", eng.Contains("if (m == Mode.Free)\n\t\t{\n\t\t\tif (File.Exists(Paths.Engine(\"xray.exe\"))) l.Add(new Candidate(true));\n\t\t\treturn l;\n\t\t}")
				&& !eng.Contains("Mode.Auto, Mode.Free") && !eng.Contains("auto, Mode.Free"));
			Ok("engine: RunAsync → RunFreeAsync", eng.Contains("if (Free) return await RunFreeAsync(ct);"));
			Ok("engine: pick uses the user's scan time / connect wait / scan kind and country", eng.Contains("var budget = FreeConfig.For(Methods.ScanSeconds, connectSec: Methods.ConnectSeconds, full: Methods.FullScan);")
				&& eng.Contains("string cc = FreeConfig.Country(Methods.FreeCountry);") && eng.Contains("var o = await FreeConfigScan.RunAsync(io, cc, budget, ct);"));
			Ok("engine: best + backups config on the engine port", eng.Contains("File.WriteAllText(cfg, FreeConfig.EngineConfig(o.Ranked, Port, freeDialVia), new UTF8Encoding(false));") && eng.Contains("Candidate(bool free, string name = \"free\", int port = FreeConfig.EnginePort, int dialVia = 0)") && eng.Contains("Name = name; Port = port; Free = free; exe = \"xray.exe\"; freeDialVia = dialVia;"));
			Ok("engine: exit re-checked through the engine", eng.Contains("if (!FreeConfig.ExitOk(cc, t.Loc))"));
			Ok("engine: stage lines in the log", eng.Contains("foreach (var line in o.Lines) FreeLog?.Report(line);") && eng.Contains("Candidate.FreeLog = log;"));
			Ok("engine: xray.exe required for the mode", eng.Contains("if (mode == Mode.Free && !File.Exists(Paths.Engine(\"xray.exe\"))) throw new RahException(Err.EngineMissing, \"xray.exe\");"));
			Ok("engine: real IO (raw GitHub/jsDelivr without system proxy, TLS handshake, Cloudflare trace, 256 KB download)", eng.Contains("new System.Net.Http.HttpClientHandler { UseProxy = false }")
				&& eng.Contains("Handshake = (host, port, sni, ms, ct) => FreeProbe.HandshakeAsync(host, port, sni, ms, ct),") && eng.Contains("Probe = (port, ms, ct) => FreeProbe.TraceAsync(port, ms, ct),")
				&& eng.Contains("Download = (port, ms, ct) => RaceProbe.BandwidthAsync(port, ms, ct),"));
			var title = System.Text.RegularExpressions.Regex.Match(eng, "internal string BaseTitle => (?:BpbConfigs \\? BpbPanel.ModeTitle : )?Free \\? \"([^\"]+)\"");
			Ok("title «کانفیگ رایگان», never «مستقیم»", title.Success && title.Groups[1].Value == "کانفیگ رایگان" && !title.Groups[1].Value.Contains("مستقیم"));
			Ok("ui: chip «کانفیگ رایگان» → Mode.Free (0.12.0-free-route: the mode's own name)", mf.Contains("(\"کانفیگ رایگان\", 8)"));
			var mn = System.Text.RegularExpressions.Regex.Match(mf, "\"کانفیگ رایگان \\(([^\"]*)\\)\" \\}");
			Ok("ui: mode name, not «مستقیم»", mn.Success && !mn.Value.Contains("مستقیم"));
			Ok("ui: chips stay two rows (five + four)", mf.Contains("var r = k < 5 ? new Rectangle(18 + k * (c5 + 8), 530, c5, 34) : new Rectangle(18 + (k - 5) * (c4 + 8), 570, c4, 34);"));
			Ok("ui: country row only in this mode", mf.Contains("freeShown = freeCombo != null && (m == Mode.Free || freeExit);") && mf.Contains("if (freeCombo != null && freeShown) Row(freeLbl, freeCombo, freeDesc);"));
			Ok("ui: country saved", mf.Contains("Methods.FreeCountry = (freeCombo.SelectedItem as Opt)?.Id ?? \"\";") && mf.Contains("Methods.Save();\n\t\tLog(\"کانفیگ رایگان: کشور "));
			Ok("ui: shown country = saved", mf.Contains("var fs = Methods.Find(FreeCountries, FreeConfig.Country(Methods.FreeCountry));"));
			Ok("ui: locked while connecting", mf.Contains("new Control[] { optBranch, optStrat, optDns }.Append(freeCombo).Concat(rt"));
			Ok("ui: «خودکار» first in the list", mf.Contains("new[] { new Opt(\"\", FreeConfig.Title(\"\"),"));
			Ok("ui: connecting text", ui.Contains("Mode.Free => \"کانفیگ رایگان:"));
			Ok("ui: source + licence named in the log", mf.Contains("منبع github.com/{FreeConfig.Repo} (MIT)"));
			string yml = Src(root, ".github/workflows/rahvpn.yml");
			Ok("CI: licence shipped and checked in the package", yml.Contains("Copy-Item licenses/Free-v2ray-Configs-LICENSE.txt engines/Free-v2ray-Configs.LICENSE-MIT.txt -Force") && yml.Contains("'Free-v2ray-Configs.LICENSE-MIT.txt'"));
			Ok("CI: generated configs accepted by the real xray.exe", yml.Contains("RAH_FREE_CFGOUT") && yml.Contains("XRAY REJECTED FREE"));
			Ok("CI: freetest + mutants job gates the universal zip", yml.Contains("./tools/freemutants.ps1") && yml.Contains("unit-free]"));
		}

		/// <summary>
		/// Informational live run (RAH_FREE_LIVE=«country or auto», RAH_XRAY=path to xray): the real lists, real handshakes, a real xray
		/// and real requests from this machine (no Iran filtering here, so it proves the plumbing, not the pick quality in Iran).
		/// </summary>
		static async Task Live(string country)
		{
			Console.WriteLine("── LIVE (informational) ──");
			var xray = Environment.GetEnvironmentVariable("RAH_XRAY");
			var io = new FreeConfigScan.Io
			{
				Dir = Path.Combine(Path.GetTempPath(), "rah-free-live"),
				Get = async (u, ms, ct) => { try { using var h = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMilliseconds(ms) }; var r = await h.GetAsync(u, ct); return r.IsSuccessStatusCode ? await r.Content.ReadAsStringAsync() : null; } catch { return null; } },
				Handshake = FreeProbe.HandshakeAsync,
				StartXray = (cfg, log) => { var p = Process.Start(new ProcessStartInfo(xray, $"run -c \"{cfg}\"") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true }); p.OutputDataReceived += (a, b) => { }; p.BeginOutputReadLine(); p.ErrorDataReceived += (a, b) => { }; p.BeginErrorReadLine(); return new Stop(() => { try { p.Kill(); } catch { } }); },
				Probe = FreeProbe.TraceAsync,
				Download = (port, ms, ct) => RaceProbe.BandwidthAsync(port, ms, ct),
			};
			var b = FreeConfig.For(30, -10, true);
			var sw0 = Stopwatch.StartNew();
			var o = await FreeConfigScan.RunAsync(io, country == "auto" ? "" : country, b, CancellationToken.None);
			foreach (var l in o.Lines) Console.WriteLine("LIVE " + l);
			Console.WriteLine($"LIVE result: {o.Ranked.Count} ranked, why={o.Why}, {sw0.ElapsedMilliseconds} ms (budget {b.TotalMs} ms)");
			if (o.Ranked.Count > 0)
			{
				var cfg = Path.Combine(io.Dir, "xray-free.json"); File.WriteAllText(cfg, FreeConfig.EngineConfig(o.Ranked, FreeConfig.EnginePort));
				using var x = io.StartXray(cfg, "e"); await Task.Delay(1500);
				var r = await io.Probe(FreeConfig.EnginePort, 8000, CancellationToken.None);
				Console.WriteLine($"LIVE engine (best + backups) through 10890: {r.Ms} ms exit {r.Loc}");
			}
		}

		static void WriteConfigs(string dir)
		{
			Directory.CreateDirectory(dir);
			var ls = Samples();
			File.WriteAllText(Path.Combine(dir, "free-scan.json"), FreeConfig.ScanConfig(ls, FreeConfig.ScanBasePort));
			File.WriteAllText(Path.Combine(dir, "free-engine.json"), FreeConfig.EngineConfig(ls, FreeConfig.EnginePort));
			File.WriteAllText(Path.Combine(dir, "free-engine-2.json"), FreeConfig.EngineConfig(ls.Skip(4).Take(2).ToList(), FreeConfig.EnginePort));
			// 0.12.0-free-route: the Outline / Direct «کانفیگ رایگان» exit — every server dialed through rah-outline's SOCKS (proxySettings + transportLayer)
			File.WriteAllText(Path.Combine(dir, "free-engine-via.json"), FreeConfig.EngineConfig(ls, 10848, 10876));
			// a list file given in RAH_FREE_LIST (local check against the real source): every parsed link in one scan config
			var list = Environment.GetEnvironmentVariable("RAH_FREE_LIST");
			if (!string.IsNullOrEmpty(list))
				foreach (var f in list.Split(';'))
				{
					var all = FreeConfig.ParseAll(File.ReadAllText(f));
					File.WriteAllText(Path.Combine(dir, "free-list-" + Path.GetFileNameWithoutExtension(f) + ".json"), FreeConfig.ScanConfig(all, FreeConfig.ScanBasePort));
					Console.WriteLine($"list {Path.GetFileName(f)}: {all.Count} parsed of {File.ReadAllLines(f).Count(l => l.Contains("://"))} links");
				}
			Console.WriteLine("configs written to " + dir);
		}
	}
}
