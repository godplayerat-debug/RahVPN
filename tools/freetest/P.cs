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
			Run("hub", HubChecks);
			Run("smartai", SmartAiChecks);
			Run("configs", Configs);
			Run("budget", BudgetChecks);
			Run("history", History);
			Run("wiring", () => Wiring(root));
			Run("scan", () => Scan().GetAwaiter().GetResult());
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
			var insTrue = Ob(FreeConfig.Parse(Xhttp.Replace("allowInsecure=0", "allowInsecure=true"))).GetProperty("streamSettings").GetProperty("tlsSettings");
			Ok("axis3 allowInsecure=true kept", insTrue.TryGetProperty("allowInsecure", out var ait) && ait.GetBoolean());
			var badOpt = Ob(FreeConfig.Parse("vless://u@1.2.3.4:443?type=xhttp&mode=banana&security=tls&sni=x.example&fp=banana&alpn=foo,h2")).GetProperty("streamSettings");
			Ok("axis3 invalid fp/alpn/xhttp-mode sanitized, link kept (one bad optional field must not poison the scan xray)", badOpt.GetProperty("xhttpSettings").GetProperty("mode").GetString() == "auto" && !badOpt.GetProperty("tlsSettings").TryGetProperty("fingerprint", out _) && badOpt.GetProperty("tlsSettings").GetProperty("alpn").EnumerateArray().Select(a => a.GetString()).SequenceEqual(new[] { "h2" }));
			var badVmess = Ob(FreeConfig.Parse("vmess://" + B64("{\"add\":\"5.5.5.5\",\"port\":\"8080\",\"id\":\"id-1\",\"aid\":\"-3\",\"scy\":\"banana\",\"net\":\"tcp\",\"type\":\"none\",\"tls\":\" tls \",\"sni\":\"vs.example\"}")));
			Ok("axis3 vmess scy/aid/tls sanitized", badVmess.GetProperty("settings").GetProperty("vnext")[0].GetProperty("users")[0].GetProperty("security").GetString() == "auto" && badVmess.GetProperty("settings").GetProperty("vnext")[0].GetProperty("users")[0].GetProperty("alterId").GetInt32() == 0 && badVmess.GetProperty("streamSettings").GetProperty("security").GetString() == "tls");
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
			var chunk = B64(Reality); chunk = chunk.Insert(20, " \t");
			Ok("axis3 ParseAll: mixed plain + base64 chunk (whitespace inside base64) decoded", FreeConfig.ParseAll(Trojan + "\n" + chunk).Count == 2 && FreeConfig.ParseAll(chunk).Count == 1);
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
			// batch 1 (Android parity e2ec35d FreeConfigPlan.AUTO_CODES): «خودکار» = all 66 country lists in table order (was 8 near ones), never Iran
			Ok("«خودکار» → all 66 countries' files in table order, not Iran", auto.Length == 66 && auto.SequenceEqual(FreeConfig.Countries.Select(c => c.File))
				&& FreeConfig.AutoCodes.SequenceEqual(FreeConfig.Countries.Select(c => c.Code)) && auto.Contains("Finland") && auto.Contains("Canada") && auto.Contains("Thailand") && !auto.Contains("Iran"), string.Join(",", auto));
			// batch 1: equal sampling across countries (round-robin) — a big first list no longer takes the whole PoolCap
			{
				List<FreeConfig.Link> Ls(string tag, int n) => Enumerable.Range(0, n).Select(i => FreeConfig.Parse("vless://u@" + tag + i + ".example:443")).ToList();
				var big = Ls("gb", 300); var nl = Ls("nl", 3); var fi = Ls("fi", 3);
				var pool = FreeConfig.Interleave(new List<List<FreeConfig.Link>> { big, nl, fi });
				Ok("interleave: cap PoolCap, small countries all in, big one gets the rest", pool.Count == FreeConfig.PoolCap && nl.All(pool.Contains) && fi.All(pool.Contains) && pool.Count(big.Contains) == 294);
				Ok("interleave: first round = one from each list, in list order", FreeConfig.Interleave(new List<List<FreeConfig.Link>> { big, nl, fi }, 3).SequenceEqual(new[] { big[0], nl[0], fi[0] }));
				Ok("interleave: cap honoured inside a round", FreeConfig.Interleave(new List<List<FreeConfig.Link>> { big, nl, fi }, 2).SequenceEqual(new[] { big[0], nl[0] }));
				Ok("interleave: duplicates across countries once; cap 0 / no lists empty; null list skipped; uncapped takes all",
					FreeConfig.Interleave(new List<List<FreeConfig.Link>> { nl, nl }, 10).Count == 3 && FreeConfig.Interleave(new List<List<FreeConfig.Link>> { big }, 0).Count == 0
					&& FreeConfig.Interleave(new List<List<FreeConfig.Link>>()).Count == 0 && FreeConfig.Interleave(null).Count == 0
					&& FreeConfig.Interleave(new List<List<FreeConfig.Link>> { null, nl }, 10).Count == 3
					&& FreeConfig.Interleave(new List<List<FreeConfig.Link>> { nl, fi }, int.MaxValue).Count == 6);
			}
			{
				var a = new List<FreeConfig.Link> { FreeConfig.Parse("vless://a@same.example:443"), FreeConfig.Parse("vless://a2@a2.example:443") };
				var b = new List<FreeConfig.Link> { FreeConfig.Parse("trojan://b@same.example:443"), FreeConfig.Parse("vless://b2@b2.example:443") };
				var p2 = FreeConfig.Interleave(new List<List<FreeConfig.Link>> { a, b }, 2);
				Ok("axis3 interleave: a duplicate host:port refills from the same country in the same round (equal slots)", p2.Count == 2 && p2[0] == a[0] && p2[1] == b[1], string.Join(",", p2.Select(l => l.Host)));
			}
			{
				List<FreeConfig.Link> Ls2(string tag, int n) => Enumerable.Range(0, n).Select(i => FreeConfig.Parse("vless://u@" + tag + i + ".example:443")).ToList();
				var country = new List<List<FreeConfig.Link>> { Ls2("c", 30) };
				var global = new List<List<FreeConfig.Link>> { Ls2("g", 30) };
				var merged = FreeConfig.MergeWeighted(country, global, 40);
				Ok("field1 mergeWeighted: 3 country : 1 global in the pool order",
					merged.Count == 40 && merged.Take(4).Count(l => l.Host.StartsWith("g")) == 1
					&& merged.Count(l => l.Host.StartsWith("g")) == 10 && merged[3].Host.StartsWith("g"));
				var dupHost = new List<List<FreeConfig.Link>> { new List<FreeConfig.Link> {
					FreeConfig.Parse("vless://a@same.example:443"), FreeConfig.Parse("trojan://b@same.example:443"),
					FreeConfig.Parse("vless://c@other.example:443") } };
				Ok("field1 interleave: host:port dedupe (Android parity) — one server, one pool slot",
					FreeConfig.Interleave(dupHost, 10).Count == 2
					&& FreeConfig.MergeWeighted(dupHost, global, 10).Count(l => l.Host == "same.example") == 1);
				Ok("field1 global sources: Epodonios Sub1 + TGParse mixed, raw + jsDelivr mirrors, size cap",
					FreeConfig.GlobalSources.Length == 2
					&& FreeConfig.GlobalSources[0].Urls[0].Contains("Ebylavista/v2ray-configs/main/Sub1.txt")
					&& FreeConfig.GlobalSources[1].Urls[0].Contains("Surfboardv2ray/TGParse/main/splitted/mixed")
					&& FreeConfig.GlobalSources.All(g => g.Urls.Length == 4 && g.Urls.Any(u => u.Contains("gcore.jsdelivr.net")))
					&& FreeConfig.ListSizeOk(FreeConfig.MaxListBytes) && !FreeConfig.ListSizeOk(FreeConfig.MaxListBytes + 1)
					&& !FreeConfig.ListSizeOk(0) && FreeConfig.MaxListBytes == 3_000_000);
			}
			Ok("exit check: chosen country only", FreeConfig.ExitOk("DE", "DE") && FreeConfig.ExitOk("de", "de") && !FreeConfig.ExitOk("DE", "NL"));
			Ok("exit check: «خودکار» = any non-Iranian exit", FreeConfig.ExitOk("", "US") && FreeConfig.ExitOk("", "NL") && !FreeConfig.ExitOk("", "IR"));
			Ok("exit check: unknown exit never accepted", !FreeConfig.ExitOk("", "") && !FreeConfig.ExitOk("", null) && !FreeConfig.ExitOk("", "XX") && !FreeConfig.ExitOk("", "T1"));
			Ok("titles: «خودکار (پیشنهادی)» and «نام (CC)»", FreeConfig.Title("") == "خودکار (پیشنهادی)" && FreeConfig.Title("DE") == "آلمان (DE)");
			Ok("mirror raced, not after the first times out", FreeConfig.MirrorStaggerMs > 0 && FreeConfig.MirrorStaggerMs <= 2000);
		}


		static void HubChecks()
		{
			Console.WriteLine("── hub settings (free.list/protocol/format/mirror) ──");
			var d = FreeConfig.Hub(null, null, null, null);
			Ok("hub defaults: country/all/plain/auto", d.List == "country" && d.Protocol == "all" && d.Format == "plain" && d.Mirror == "auto" && d.IsCountry);
			Ok("hub ids normalized, unknown → default", FreeConfig.Hub(" META ", "VLESS", "Base64", "JSDELIVR").List == "meta"
				&& FreeConfig.Hub("meta", "vless", "base64", "jsdelivr").Protocol == "vless"
				&& FreeConfig.Hub("banana", "x", "y", "z").List == "country" && FreeConfig.Hub("banana", "x", "y", "z").Mirror == "auto");
			Ok("hub lists: country + verified/fast/secure/iran/meta/google/all/heavy/light/top100",
				FreeConfig.HubLists.SequenceEqual(new[] { "country", "verified", "fast", "secure", "iran", "meta", "google", "all", "heavy", "light", "top100" }));
			Ok("hub paths: <list>/configs.txt, base64 variant, top100 plain only, country = none",
				FreeConfig.HubPath("meta", "plain") == "meta/configs.txt" && FreeConfig.HubPath("meta", "base64") == "meta/configs_base64.txt"
				&& FreeConfig.HubPath("google", "plain") == "google/configs.txt" && FreeConfig.HubPath("top100", "base64") == "top100.txt"
				&& FreeConfig.HubPath("country", "plain") == null);
			Ok("protocol paths: protocols/<p>.txt + _base64, all = none",
				FreeConfig.ProtocolPath("vless", "plain") == "protocols/vless.txt"
				&& FreeConfig.ProtocolPath("shadowsocks", "base64") == "protocols/shadowsocks_base64.txt"
				&& FreeConfig.ProtocolPath("hysteria2", "plain") == "protocols/hysteria2.txt"
				&& FreeConfig.ProtocolPath("all", "plain") == null);
			var auto = FreeConfig.HubUrls("meta", "plain", "auto");
			Ok("hub urls auto: raw GitHub first, then jsDelivr fronts", auto.Length == 4
				&& auto[0] == "https://raw.githubusercontent.com/0xRadikal/Free-v2ray-Configs/main/meta/configs.txt"
				&& auto[1] == "https://cdn.jsdelivr.net/gh/0xRadikal/Free-v2ray-Configs@main/meta/configs.txt"
				&& auto.Skip(2).All(u => u.Contains("jsdelivr.net")), string.Join(" ", auto));
			Ok("hub urls mirror choice honoured (raw only / jsdelivr only)",
				FreeConfig.HubUrls("meta", "plain", "raw").SequenceEqual(new[] { auto[0] })
				&& FreeConfig.HubUrls("meta", "plain", "jsdelivr").Length == 3
				&& FreeConfig.HubUrls("meta", "plain", "jsdelivr").All(u => u.Contains("jsdelivr.net"))
				&& FreeConfig.CountryUrls("Germany", "raw").Length == 1
				&& FreeConfig.CountryUrls("Germany", "auto").SequenceEqual(FreeConfig.Urls("Germany")));
			Ok("hub cache ids separate plain/base64", FreeConfig.HubCacheId("meta", "plain") != FreeConfig.HubCacheId("meta", "base64")
				&& FreeConfig.ProtocolCacheId("vless", "plain") == "hub-proto-vless-plain");
			var links = new[] { Reality, Trojan, Vmess, Ss }.Select(FreeConfig.Parse).ToList();
			Ok("protocol filter: all unchanged, one protocol only (shadowsocks name)",
				FreeConfig.FilterProtocol(links, "all").Count == 4
				&& FreeConfig.FilterProtocol(links, "vless").All(l => l.Proto == "vless") && FreeConfig.FilterProtocol(links, "vless").Count == 1
				&& FreeConfig.FilterProtocol(links, "shadowsocks").Count == 1);
			Ok("protocol filter: hysteria2 honestly empty, socks supported, never substituted",
				FreeConfig.FilterProtocol(links, "hysteria2").Count == 0
				&& !FreeConfig.ProtocolSupported("hysteria2") && FreeConfig.ProtocolSupported("socks")
				&& FreeConfig.Parse("socks://user:pass@1.2.3.4:1080#s") != null
				&& FreeConfig.Parse("socks5://1.2.3.4:1080#s") != null
				&& FreeConfig.ProtocolNote("vless") == null);
			Ok("country token from config name", FreeConfig.CountryToken("DE 🇩🇪 | @Raydikalx") == "DE"
				&& FreeConfig.CountryToken("[NL] fast") == "NL" && FreeConfig.CountryToken("no country here") == ""
				&& FreeConfig.CountryToken(null) == "");
			{
				// one hub list dominated by vless/DE: group interleave still brings trojan/NL into the first round
				var many = Enumerable.Range(0, 20).Select(i => FreeConfig.Parse($"vless://u@de{i}.example:443#DE x{i}")).ToList();
				many.Add(FreeConfig.Parse("trojan://pw@nl.example:443?sni=nl.example#NL y"));
				many.Add(FreeConfig.Parse("vless://u@us.example:443#US z"));
				var g = FreeConfig.GroupInterleave(many, 3);
				Ok("hub group interleave: protocol+country groups round-robin (no single group fills the pool)",
					g.Count == 3 && g[0].Host == "de0.example" && g[1].Host == "nl.example" && g[2].Host == "us.example",
					string.Join(",", g.Select(l => l.Host)));
				Ok("hub group interleave: cap + dedupe", FreeConfig.GroupInterleave(many.Concat(many).ToList(), 100).Count == 22);
			}
			{
				List<FreeConfig.Link> Ls(string tag, int n) => Enumerable.Range(0, n).Select(i => FreeConfig.Parse($"vless://u@{tag}{i}.example:443")).ToList();
				var merged = FreeConfig.MergeWeightedLists(
					new List<List<FreeConfig.Link>> { Ls("m", 20), Ls("g", 20), Ls("s", 20), Ls("v", 20) },
					new[] { 4, 3, 2, 1 }, 10);
				Ok("weighted merge 4:3:2:1 in the first round", merged.Count == 10
					&& merged.Count(l => l.Host.StartsWith("m")) == 4 && merged.Count(l => l.Host.StartsWith("g")) == 3
					&& merged.Count(l => l.Host.StartsWith("s")) == 2 && merged.Count(l => l.Host.StartsWith("v")) == 1,
					string.Join(",", merged.Select(l => l.Host)));
			}
			// settings persistence (methods.txt)
			Methods.Apply(new[] { "free.list=meta", "free.protocol=trojan", "free.format=base64", "free.mirror=jsdelivr" });
			Ok("hub settings saved/loaded (methods.txt free.list/protocol/format/mirror)",
				Methods.FreeList == "meta" && Methods.FreeProtocol == "trojan" && Methods.FreeFormat == "base64" && Methods.FreeMirror == "jsdelivr"
				&& Methods.Lines().Contains("free.list=meta") && Methods.Lines().Contains("free.protocol=trojan")
				&& Methods.Lines().Contains("free.format=base64") && Methods.Lines().Contains("free.mirror=jsdelivr")
				&& Methods.HubSettings().Describe().Contains("meta"));
			Methods.Apply(new[] { "free.list=banana", "free.protocol=x", "free.format=y", "free.mirror=z" });
			Ok("hub settings unknown saved values → defaults", Methods.FreeList == "country" && Methods.FreeProtocol == "all"
				&& Methods.FreeFormat == "plain" && Methods.FreeMirror == "auto");
			Ok("hub option lists cover every id, Persian titles", Methods.FreeLists.Select(o => o.Id).SequenceEqual(FreeConfig.HubLists)
				&& Methods.FreeProtocols.Select(o => o.Id).SequenceEqual(FreeConfig.HubProtocols)
				&& Methods.FreeFormats.Select(o => o.Id).SequenceEqual(FreeConfig.HubFormats)
				&& Methods.FreeMirrors.Select(o => o.Id).SequenceEqual(FreeConfig.HubMirrors));
		}

		static void SmartAiChecks()
		{
			Console.WriteLine("── کانفیگ رایگان هوشمند (clean-IP plan) ──");
			Ok("AI sources meta>google>secure>verified, weights 4:3:2:1",
				SmartAiPlan.AiLists.SequenceEqual(new[] { "meta", "google", "secure", "verified" })
				&& SmartAiPlan.AiWeights.SequenceEqual(new[] { 4, 3, 2, 1 })
				&& SmartAiPlan.SourceBonus("meta") > SmartAiPlan.SourceBonus("google")
				&& SmartAiPlan.SourceBonus("google") > SmartAiPlan.SourceBonus("secure")
				&& SmartAiPlan.SourceBonus("secure") > SmartAiPlan.SourceBonus("verified")
				&& SmartAiPlan.SourceBonus("verified") > SmartAiPlan.SourceBonus("country")
				&& SmartAiPlan.IsAiSource("meta") && SmartAiPlan.IsAiSource("google") && !SmartAiPlan.IsAiSource("secure"));
			Ok("SmartAi ports do not collide with Free (both race in Auto)",
				SmartAiPlan.Port != FreeConfig.EnginePort && SmartAiPlan.ScanBasePort != FreeConfig.ScanBasePort);
			// classification
			Ok("classify ok: 200 plain page", SmartAiPlan.Classify(200, "<html>Welcome to Muse</html>") == SmartAiPlan.AiClass.Ok);
			Ok("classify geo: marker wins even on 200", SmartAiPlan.Classify(200, "Claude is not available in your country") == SmartAiPlan.AiClass.Geo
				&& SmartAiPlan.Classify(403, "{\"error\":\"unsupported_country\"}") == SmartAiPlan.AiClass.Geo);
			Ok("classify captcha: strong marker any status, weak words only non-2xx",
				SmartAiPlan.Classify(403, "Verify you are human") == SmartAiPlan.AiClass.Captcha
				&& SmartAiPlan.Classify(429, "unusual traffic from your network") == SmartAiPlan.AiClass.Captcha
				&& SmartAiPlan.Classify(200, "<script src=recaptcha></script>hello") == SmartAiPlan.AiClass.Ok
				&& SmartAiPlan.Classify(403, "captcha required") == SmartAiPlan.AiClass.Captcha);
			Ok("classify waitlist / blocked / unknown",
				SmartAiPlan.Classify(200, "Join the waitlist") == SmartAiPlan.AiClass.Waitlist
				&& SmartAiPlan.Classify(403, "Forbidden") == SmartAiPlan.AiClass.Blocked
				&& SmartAiPlan.Classify(451, "") == SmartAiPlan.AiClass.Blocked
				&& SmartAiPlan.Classify(0, "") == SmartAiPlan.AiClass.Unknown
				&& SmartAiPlan.Classify(503, "oops") == SmartAiPlan.AiClass.Unknown);
			Ok("aggregate: hard verdict wins, else one ok is enough",
				SmartAiPlan.Aggregate(new[] { SmartAiPlan.AiClass.Ok, SmartAiPlan.AiClass.Geo }) == SmartAiPlan.AiClass.Geo
				&& SmartAiPlan.Aggregate(new[] { SmartAiPlan.AiClass.Unknown, SmartAiPlan.AiClass.Ok }) == SmartAiPlan.AiClass.Ok
				&& SmartAiPlan.Aggregate(new SmartAiPlan.AiClass[0]) == SmartAiPlan.AiClass.Unknown
				&& SmartAiPlan.ShouldRotate(SmartAiPlan.AiClass.Captcha) && !SmartAiPlan.ShouldRotate(SmartAiPlan.AiClass.Unknown));
			Ok("country tier: supported > other foreign > Iran/unknown",
				SmartAiPlan.CountryTier("US") == 2 && SmartAiPlan.CountryTier("DE") == 2
				&& SmartAiPlan.CountryTier("TR") == 1 && SmartAiPlan.CountryTier("IR") == 0
				&& SmartAiPlan.CountryTier("XX") == 0 && SmartAiPlan.CountryTier(null) == 0);
			int Sc(string src, SmartAiPlan.AiClass ai = SmartAiPlan.AiClass.Unknown, string loc = "DE", int ms = 300)
				=> SmartAiPlan.CleanScore(src, loc, "vless", ms, 0, ai);
			Ok("clean score: meta > google > secure > verified > other (same exit/latency)",
				Sc("meta") > Sc("google") && Sc("google") > Sc("secure") && Sc("secure") > Sc("verified") && Sc("verified") > Sc("country"));
			Ok("clean score: AI ok >> unknown >> captcha/geo; tier + latency count",
				Sc("meta", SmartAiPlan.AiClass.Ok) > Sc("meta") + 500
				&& Sc("meta", SmartAiPlan.AiClass.Captcha) < Sc("meta") - 500
				&& Sc("meta", SmartAiPlan.AiClass.Geo) < Sc("meta", SmartAiPlan.AiClass.Captcha)
				&& Sc("meta", loc: "US") > Sc("meta", loc: "TR") && Sc("meta", ms: 100) > Sc("meta", ms: 1500));
			{
				SmartAiPlan.Cand C(string src, int score, SmartAiPlan.AiClass ai = SmartAiPlan.AiClass.Unknown)
					=> new SmartAiPlan.Cand { Link = new FreeConfig.Link { Proto = "vless", Host = src + ".example", Source = src }, Loc = "DE", Score = score, Ai = ai };
				var order = SmartAiPlan.FailoverOrder(new[] { C("verified", 9999, SmartAiPlan.AiClass.Ok), C("secure", 900), C("google", 100), C("meta", 50) });
				Ok("failover stays within meta/google before secure/verified (even a proven verified)",
					order.Select(c => c.Source).SequenceEqual(new[] { "google", "meta", "verified", "secure" }),
					string.Join(",", order.Select(c => c.Source)));
				var order2 = SmartAiPlan.FailoverOrder(new[] { C("meta", 900, SmartAiPlan.AiClass.Captcha), C("meta", 100), C("google", 500, SmartAiPlan.AiClass.Ok) });
				Ok("failover inside AI lists: ok first, then unknown, captcha last",
					order2.Select(c => c.Score).SequenceEqual(new[] { 500, 100, 900 }));
			}
			Ok("AI endpoints are the public AI home pages", SmartAiPlan.Endpoints.Select(e => e.Host)
				.SequenceEqual(new[] { "muse.ai", "chatgpt.com", "claude.ai", "gemini.google.com" }));
			Ok("manual priority: default ai; free/none kept; unknown/missing -> ai (optional, never locked)",
				SmartAiPlan.NormalizePriority(null) == "ai" && SmartAiPlan.NormalizePriority("") == "ai"
				&& SmartAiPlan.NormalizePriority("banana") == "ai" && SmartAiPlan.NormalizePriority(" FREE ") == "free"
				&& SmartAiPlan.NormalizePriority("none") == "none" && SmartAiPlan.AiAdvantage("ai")
				&& !SmartAiPlan.AiAdvantage("free") && !SmartAiPlan.AiAdvantage("none")
				&& Methods.SmartAiPriorities.Select(o => o.Id).SequenceEqual(new[] { "ai", "free", "none" }));
			Ok("priority=none: equal sampling, no source bonus, failover by verdict/score only",
				SmartAiPlan.AiLists.All(id => SmartAiPlan.SourceWeight(id, "none") == 1)
				&& SmartAiPlan.AiLists.All(id => SmartAiPlan.SourceBonus(id, "none") == 0)
				&& SmartAiPlan.CleanScore("meta", "DE", "vless", 300, 0, SmartAiPlan.AiClass.Unknown, 0, "none")
					== SmartAiPlan.CleanScore("verified", "DE", "vless", 300, 0, SmartAiPlan.AiClass.Unknown, 0, "none"));
			{
				SmartAiPlan.Cand C2(string src, int score) => new SmartAiPlan.Cand
					{ Link = new FreeConfig.Link { Proto = "vless", Host = src + ".example", Source = src }, Loc = "DE", Score = score };
				Ok("priority=none failover: a better verified beats meta (no AI-first)",
					SmartAiPlan.FailoverOrder(new[] { C2("meta", 50), C2("verified", 900) }, "none")
						.Select(c => c.Source).SequenceEqual(new[] { "verified", "meta" }));
			}
			Methods.Apply(new[] { "smartai.priority=none", "auto.style=best" });
			Ok("priority + auto style saved/read back (methods.txt)",
				Methods.SmartAiPriority == "none" && Methods.AutoStylePick == "best"
				&& Methods.Lines().Contains("smartai.priority=none") && Methods.Lines().Contains("auto.style=best"));
			Methods.Apply(new[] { "smartai.priority=banana", "auto.style=banana" });
			Ok("unknown priority/auto style -> defaults ai/current",
				Methods.SmartAiPriority == "ai" && Methods.AutoStylePick == "current"
				&& Methods.Lines().Contains("smartai.priority=ai") && Methods.Lines().Contains("auto.style=current"));
			Ok("Mode.SmartAi appended after Veilora (saved indices keep meaning)",
				(int)Mode.Veilora == 13 && (int)Mode.SmartAi == 14
				&& SavedMode.Migrate(14, true) == 14 && SavedMode.Migrate(13, true) == 13 && SavedMode.Migrate(15, true) == 15
				&& SavedMode.Migrate(13, false) == (int)Mode.Proton);
		}

		static void Configs()
		{
			Console.WriteLine("── xray configs ──");
			var ls = Samples();
			{
				// 0.12.0-free-route (owner's request 2026-12-22): «کانفیگ رایگان» as the Direct exit — xray dials every free server through rah-outline
				var v = Js(FreeConfig.EngineConfig(ls, 10858, 10878)); var vo = v.GetProperty("outbounds");
				var free = vo.EnumerateArray().Where(o => o.GetProperty("tag").GetString().StartsWith("f-")).ToList();
				Ok("via: every free server dialed through the bypass (proxySettings tag via, transportLayer keeps its own TLS)", free.Count > 0 && free.All(o => o.TryGetProperty("proxySettings", out var ps)
					&& ps.GetProperty("tag").GetString() == FreeConfig.ViaTag && ps.GetProperty("transportLayer").GetBoolean()));
				var via = vo.EnumerateArray().FirstOrDefault(o => o.GetProperty("tag").GetString() == FreeConfig.ViaTag);
				Ok("via: SOCKS outbound to rah-outline's port", via.ValueKind == JsonValueKind.Object && via.GetProperty("protocol").GetString() == "socks"
					&& via.GetProperty("settings").GetProperty("servers")[0].GetProperty("port").GetInt32() == 10878 && via.GetProperty("settings").GetProperty("servers")[0].GetProperty("address").GetString() == "127.0.0.1");
				Ok("via: the bypass is not a balancer pick (selector «f-»)", !FreeConfig.ViaTag.StartsWith("f-"));
				Ok("via: listens on the method's port", v.GetProperty("inbounds")[0].GetProperty("port").GetInt32() == 10858);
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
			Ok("engine: costs rise with rank (best preferred while alive)", costs.GetArrayLength() == 4 && Enumerable.Range(0, 4).All(i => costs[i].GetProperty("match").GetString() == "f-" + i && costs[i].GetProperty("value").GetDouble() == new[] { 1, 16, 64, 256 }[i])
				&& !costs[0].GetProperty("regexp").GetBoolean());
			var obs = ec.GetProperty("observatory");
			Ok("engine: observatory probes every outbound (warm backups, dead best replaced)", obs.GetProperty("subjectSelector")[0].GetString() == "f-"
				&& obs.GetProperty("probeUrl").GetString() == "https://www.gstatic.com/generate_204" && obs.GetProperty("probeInterval").GetString() == "60s");
			Ok("speed S1: engine+scan carry xray policy bufferSize 512/connIdle 600, no sniffing, Free DNS is DoH+UseIPv4",
				ec.GetProperty("policy").GetProperty("levels").GetProperty("0").GetProperty("bufferSize").GetInt32() == 512
				&& ec.GetProperty("policy").GetProperty("levels").GetProperty("0").GetProperty("connIdle").GetInt32() == 600
				&& !ec.GetProperty("inbounds")[0].TryGetProperty("sniffing", out _)
				&& ec.GetProperty("dns").GetProperty("servers")[0].GetString() == "https://1.1.1.1/dns-query"
				&& ec.GetProperty("dns").GetProperty("queryStrategy").GetString() == "UseIPv4"
				&& Js(FreeConfig.ScanConfig(ls, 46100)).GetProperty("policy").GetProperty("levels").GetProperty("0").GetProperty("bufferSize").GetInt32() == 512);
			Ok("speed S1: every Windows xray builder file (loglevel) references XrayPolicy — a new builder cannot regress silently",
				Directory.GetFiles(Path.Combine(Root(), "src", "app", "Rah"), "*.cs")
					.Where(f => File.ReadAllText(f).Contains("\"loglevel\""))
					.All(f => File.ReadAllText(f).Contains("XrayPolicy")));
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
			Ok("score: 8KB partial ranks far behind 250KB; zero bytes is worst measured", FreeConfig.Score(200, 8000, 500, 0) > FreeConfig.Score(200, 250000, 500, 0)
				&& FreeConfig.Score(200, 0, 0, 0) == 7200 && FreeConfig.Score(200, 0, 0, 0) > FreeConfig.Score(200, 8000, 500, 0));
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
				Handshake = async (h, p, sni, ms, ct) => { Handshaken.Add(h); var s = Hosts.TryGetValue(h, out var x) ? x : null; if (s == null || s.Hs < 0) return -1; await Task.Delay(s.Hang ? s.Hs : Math.Min(s.Hs, ms), ct); return s.Hs <= ms ? s.Hs : -1; },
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
				var o = await FreeConfigScan.RunAsync(f.Io(Dir()), "", B(4000, true, FreeConfig.FilesFor("").Length), CancellationToken.None);
				Ok("«خودکار»: every listed country's file fetched and merged", o.Parsed == FreeConfig.FilesFor("").Length && o.Verified == o.Parsed, $"{o.Parsed}/{o.Verified}");
			}
			// axis3: chosen country with no list at all falls back to the global sources (exact exit still checked); with a list, globals are not fetched
			{
				var f = new Fake(); f.Bodies[FreeConfig.GlobalSources[0].Urls[0]] = Line("g.de"); f.Hosts["g.de"] = new Srv { Loc = "DE" };
				var o = await FreeConfigScan.RunAsync(f.Io(Dir()), "DE", B(4000), CancellationToken.None);
				Ok("axis3 chosen country, no list → global fallback connects with the chosen exit", o.Ranked.Count == 1 && o.Ranked[0].Host == "g.de" && o.ExitLoc == "DE", o.Why ?? "");
				var f2 = new Fake(); f2.Bodies[de] = Line("a.de"); f2.Hosts["a.de"] = new Srv();
				await FreeConfigScan.RunAsync(f2.Io(Dir()), "DE", B(4000), CancellationToken.None);
				Ok("axis3 chosen country with a list → global sources not fetched", !f2.Gets.Any(u => u.Contains("Ebylavista") || u.Contains("TGParse")));
			}
			// axis3: «خودکار» country + global lists fetch at once, not one fetch budget after the other
			{
				var f = new Fake { GetDelayMs = 900 };
				foreach (var file in FreeConfig.FilesFor("")) { f.Bodies[FreeConfig.Urls(file)[0]] = Line(file + ".x"); f.Hosts[file + ".x"] = new Srv { Loc = "NL" }; }
				foreach (var g in FreeConfig.GlobalSources) { f.Bodies[g.Urls[0]] = Line(g.Id + ".x"); f.Hosts[g.Id + ".x"] = new Srv { Loc = "NL" }; }
				var sw = Stopwatch.StartNew();
				var o = await FreeConfigScan.RunAsync(f.Io(Dir()), "", B(6000, true, 68), CancellationToken.None);
				Ok("axis3 «خودکار»: global lists fetched with the country lists (one fetch wait)", o.Parsed == 68 && sw.ElapsedMilliseconds < 1600, $"{sw.ElapsedMilliseconds} ms, parsed {o.Parsed}");
			}
			// batch 1: «خودکار» pool is round-robin across the 66 lists — the first list (US, PoolCap + 10 configs) no longer fills the pool alone
			{
				var f = new Fake(); var files = FreeConfig.FilesFor("");
				var us = Enumerable.Range(0, FreeConfig.PoolCap + 10).Select(i => "us" + i).ToList();
				f.Bodies[FreeConfig.Urls(files[0])[0]] = string.Join("\n", us.Select(h => Line(h)));
				foreach (var h in us) f.Hosts[h] = new Srv { Hs = -1 };
				foreach (var file in files.Skip(1)) { f.Bodies[FreeConfig.Urls(file)[0]] = Line(file + ".x"); f.Hosts[file + ".x"] = new Srv { Loc = "NL" }; }
				var o = await FreeConfigScan.RunAsync(f.Io(Dir()), "", B(4000, true, 12), CancellationToken.None);
				string lastC = files[files.Length - 1] + ".x";
				Ok("«خودکار»: pool sampled round-robin across all countries (last country tested, US capped to its share)", f.Handshaken.Count == FreeConfig.PoolCap && f.Handshaken.Contains(lastC)
					&& f.Handshaken.Count(h => h.StartsWith("us")) == FreeConfig.PoolCap - (files.Length - 1) && o.Ranked.Count > 0, $"{f.Handshaken.Count} handshakes");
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


			// hub list + protocol filter + protocols/<p> file (free.list=meta, free.protocol=trojan)
			{
				var f = new Fake();
				f.Bodies[FreeConfig.HubUrls("meta", "plain", "auto")[0]] = Line("m1") + "\n" + "vless://u@m2:443#DE";
				f.Bodies[FreeConfig.ProtocolUrls("trojan", "plain", "auto")[0]] = Line("p1");
				f.Hosts["m1"] = new Srv(); f.Hosts["m2"] = new Srv(); f.Hosts["p1"] = new Srv();
				var o = await FreeConfigScan.RunAsync(f.Io(Dir()), "DE", B(4000), CancellationToken.None,
					new FreeConfigScan.PickOptions { Hub = FreeConfig.Hub("meta", "trojan", "plain", "auto") });
				Ok("hub: meta list + protocols/trojan fetched, vless filtered out, sources tagged",
					o.Parsed == 2 && o.Ranked.All(l => l.Proto == "trojan")
					&& o.Ranked.Select(l => l.Source).OrderBy(x => x).SequenceEqual(new[] { "meta", "protocol" })
					&& f.Gets.Any(u => u.Contains("/meta/configs.txt")) && f.Gets.Any(u => u.Contains("/protocols/trojan.txt"))
					&& !f.Gets.Any(u => u.Contains("/Countries/")), string.Join(",", o.Ranked.Select(l => l.Host + "/" + l.Source)));
				var f2 = new Fake();
				var o2 = await FreeConfigScan.RunAsync(f2.Io(Dir()), "", B(3000), CancellationToken.None,
					new FreeConfigScan.PickOptions { Hub = FreeConfig.Hub("meta", "hysteria2", "plain", "auto") });
				Ok("hub: hysteria2 = honest empty, nothing fetched, note in log",
					o2.Ranked.Count == 0 && f2.Gets.Count == 0 && o2.Why != null && o2.Lines.Any(l => l.Contains("hysteria2")));
				var f3 = new Fake();
				f3.Bodies[FreeConfig.HubUrls("meta", "base64", "jsdelivr")[0]] = B64(Line("b1"));
				f3.Hosts["b1"] = new Srv();
				var o3 = await FreeConfigScan.RunAsync(f3.Io(Dir()), "DE", B(4000), CancellationToken.None,
					new FreeConfigScan.PickOptions { Hub = FreeConfig.Hub("meta", "all", "base64", "jsdelivr") });
				Ok("hub: base64 format + jsdelivr mirror only", o3.Ranked.Count == 1 && o3.Ranked[0].Host == "b1"
					&& f3.Gets.All(u => u.Contains("jsdelivr.net") && u.Contains("meta/configs_base64.txt")), string.Join(" ", f3.Gets));
			}
			// کانفیگ رایگان هوشمند pick: meta > google > secure > verified sampling + clean-IP ranking (free.list ignored)
			{
				var f = new Fake();
				foreach (var id in SmartAiPlan.AiLists)
				{
					f.Bodies[FreeConfig.HubUrls(id, "plain", "auto")[0]] =
						string.Join("\n", Enumerable.Range(0, 10).Select(i => Line(id + i)));
					for (int i = 0; i < 10; i++) f.Hosts[id + i] = new Srv { Loc = "DE", ProbeMs = id == "verified" ? 50 : 300 };
				}
				var o = await FreeConfigScan.RunAsync(f.Io(Dir()), "", B(6000, true, 40, 3), CancellationToken.None,
					new FreeConfigScan.PickOptions { Hub = FreeConfig.Hub("all", "all", "plain", "auto"), SmartAi = true });
				Ok("smartai: only meta/google/secure/verified fetched (free.list=all ignored)",
					f.Gets.All(u => SmartAiPlan.AiLists.Any(id => u.Contains("/" + id + "/configs.txt")))
					&& o.Lines[0].Contains("meta > google > secure > verified"), string.Join(" ", f.Gets.Distinct()));
				Ok("smartai: ranked meta/google first although verified answered faster; scores + locs parallel",
					o.Ranked.Count > 0 && SmartAiPlan.IsAiSource(o.Ranked[0].Source)
					&& o.Ranked.TakeWhile(l => SmartAiPlan.IsAiSource(l.Source)).Count() >= 2
					&& o.RankedLocs.Count == o.Ranked.Count && o.RankedScores.Count == o.Ranked.Count
					&& o.Lines.Any(l => l.Contains("امتیاز IP تمیز")), string.Join(",", o.Ranked.Select(l => l.Source)));
				var first10 = o.Ranked.Take(10).ToList();
				Ok("smartai: sampling weight meta>google>secure>verified in the pool order",
					first10.Count(l => l.Source == "meta") >= first10.Count(l => l.Source == "google")
					&& first10.Count(l => l.Source == "verified") <= 1, string.Join(",", first10.Select(l => l.Source)));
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

		static void Wiring(string root)
		{
			Console.WriteLine("── settings + app wiring ──");
			Ok("default country «خودکار»", Methods.FreeCountry == "" && Methods.Lines().Contains("free.country="));
			Methods.Apply(new[] { "free.country=de" });
			Ok("saved country read back and written (methods.txt free.country)", Methods.FreeCountry == "DE" && Methods.Lines().Contains("free.country=DE"));
			Methods.Apply(new[] { "free.country=" }); Ok("«خودکار» saved as empty", Methods.FreeCountry == "");
			Ok("Mode.Free renumbered (Outline removed; saved indices migrate via modes=2)", (int)Mode.Free == 7 && (int)Mode.Hybrid == 6 && (int)Mode.Direct == 5);
			string eng = Src(root, "src/app/Rah/Engines.cs"), mf = Src(root, "src/app/Rah/MainForm.cs"), ui = Src(root, "src/app/Rah/UiText.cs");
			Ok("engine: Mode.Free = one xray candidate; debug5c: free also races in Auto/Foreign (AutoRace.Extras)", eng.Contains("if (m == Mode.Free)\n\t\t{\n\t\t\tif (File.Exists(Paths.Engine(\"xray.exe\"))) l.Add(new Candidate(true));\n\t\t\treturn l;\n\t\t}")
				&& eng.Contains("AutoRace.Extras(FenixNet.SignedIn, GhostNet.SignedIn"));
			Ok("engine: RunAsync → RunFreeAsync", eng.Contains("if (Free) return await RunFreeAsync(ct);"));
			Ok("engine: pick uses the user's scan time / connect wait / scan kind and country", eng.Contains("var budget = FreeConfig.For(Methods.ScanSeconds, connectSec: Methods.ConnectSeconds, full: Methods.FullScan);")
				&& eng.Contains("string cc = FreeConfig.Country(CountryOverride ?? Methods.FreeCountry);")
				&& eng.Contains("new FreeConfigScan.PickOptions { Hub = Methods.HubSettings(), SmartAi = SmartAi, Priority = Methods.SmartAiPriority }"));
			Ok("engine: best + backups config on the engine port", eng.Contains("File.WriteAllText(cfg, FreeConfig.EngineConfig(ranked, Port, freeDialVia), new UTF8Encoding(false));") && eng.Contains("Candidate(bool free, string name = \"free\", int port = FreeConfig.EnginePort, int dialVia = 0, bool smartAi = false)") && eng.Contains("Name = name; Port = port; Free = free; SmartAi = smartAi; exe = \"xray.exe\"; freeDialVia = dialVia;"));
			Ok("engine: exit re-checked through the engine", eng.Contains("if (!FreeConfig.ExitOk(cc, t.Loc))"));
			Ok("engine: stage lines in the log", eng.Contains("foreach (var line in o.Lines) FreeLog?.Report(line);") && eng.Contains("Candidate.FreeLog = log;"));
			Ok("engine: xray.exe required for the mode", eng.Contains("if ((mode == Mode.Free || mode == Mode.SmartAi || mode == Mode.Fenix || mode == Mode.Ghostunnel || mode == Mode.Windscribe || mode == Mode.Proton || mode == Mode.Veilora) && !File.Exists(Paths.Engine(\"xray.exe\"))) throw new RahException(Err.EngineMissing, \"xray.exe\");"));
			Ok("engine: «خودکار» list fetch allows FetchParallel connections per host (net48 default 2; Android 12)", eng.Contains("hh.MaxConnectionsPerServer = FreeConfig.FetchParallel;") && FreeConfig.FetchParallel >= 12);
			Ok("engine: real IO (raw GitHub/jsDelivr without system proxy, TLS handshake, Cloudflare trace, 256 KB download)", eng.Contains("new System.Net.Http.HttpClientHandler { UseProxy = false }")
				&& eng.Contains("Handshake = (host, port, sni, ms, ct) => FreeProbe.HandshakeAsync(host, port, sni, ms, ct),") && eng.Contains("Probe = (port, ms, ct) => FreeProbe.TraceAsync(port, ms, ct),")
				&& eng.Contains("Download = (port, ms, ct) => RaceProbe.BandwidthAsync(port, ms, ct),"));
			var title = System.Text.RegularExpressions.Regex.Match(eng, "internal string BaseTitle => VpnGate \\? \"[^\"]+\" : SmartAi \\? \"([^\"]+)\" : Free \\? \"([^\"]+)\"");
			Ok("title «کانفیگ رایگان» / «کانفیگ رایگان هوشمند», never «مستقیم»", title.Success && title.Groups[1].Value == "کانفیگ رایگان هوشمند" && title.Groups[2].Value == "کانفیگ رایگان" && !title.Groups[2].Value.Contains("مستقیم"));
			Ok("ui: chip «کانفیگ رایگان» → Mode.Free (0.12.0-free-route: the mode's own name)", mf.Contains("(\"کانفیگ رایگان\", 7)"));
			// beginner names: Free mode name is plain «کانفیگ رایگان» (Tor follows it), Direct is «رفع فیلتر» — neither is «مستقیم»
			Ok("ui: mode names «کانفیگ رایگان» / Direct «رفع فیلتر» (chip + planet + connecting), not «مستقیم»", mf.Contains("\"کانفیگ رایگان\", \"Tor\",") && mf.Contains("\"رفع فیلتر\", \"ترکیبی (گوگل جدا)\",") && mf.Contains("(\"رفع فیلتر\", 5)")
				&& Src(root, "src/app/Rah/OrbitView.cs").Contains("(5, \"رفع فیلتر\")") && ui.Contains("Mode.Direct => \"رفع فیلتر:"));
			Ok("ui: chips five + four + four (Outline chip removed; Windscribe / Proton in the third row)", mf.Contains("var r = k < 5 ? new Rectangle(18 + k * (c5 + 8), 530, c5, 34) : k < 9 ? new Rectangle(18 + (k - 5) * (c4 + 8), 570, c4, 34) : new Rectangle(18 + (k - 9) * (c5 + 8), 610, c5, 34);"));
			Ok("ui: country + hub rows in Mode.Free and Mode.SmartAi", mf.Contains("freeShown = freeCombo != null && (m == Mode.Free || m == Mode.SmartAi || freeExit);")
				&& mf.Contains("Row(freeLbl, freeCombo, freeDesc); Row(freeListLbl, freeListCombo, freeListDesc); Row(freeProtoLbl, freeProtoCombo, freeProtoDesc); Row(freeFmtLbl, freeFmtCombo, freeFmtDesc); Row(freeMirrorLbl, freeMirrorCombo, freeMirrorDesc); Row(prioLbl, prioCombo, prioDesc);")
				&& mf.Contains("Methods.FreeLists") && mf.Contains("Methods.FreeProtocols") && mf.Contains("Methods.FreeFormats") && mf.Contains("Methods.FreeMirrors"));
			Ok("ui: country saved", mf.Contains("Methods.FreeCountry = (freeCombo.SelectedItem as Opt)?.Id ?? \"\";") && mf.Contains("Methods.Save();\n\t\tLog(\"کانفیگ رایگان: کشور "));
			Ok("ui: shown country = saved", mf.Contains("var fs = Methods.Find(FreeCountries, FreeConfig.Country(Methods.FreeCountry));"));
			// batch 3 (owner rule, Android d368676): menus are never locked, not even while connecting / connected (was: locked while connecting)
			Ok("ui: free-config list never locked (only the connect button is gated)", !mf.Contains("SetOptsEnabled(") && !mf.Contains("freeCombo.Enabled = false") && mf.Contains("freeCombo"));
			Ok("ui: «خودکار» first in the list", mf.Contains("new[] { new Opt(\"\", FreeConfig.Title(\"\"),"));
			Ok("ui: connecting text", ui.Contains("Mode.Free => \"کانفیگ رایگان:") && ui.Contains("Mode.SmartAi => \"کانفیگ رایگان هوشمند:"));
			Ok("ui: chip + planet + mode name «کانفیگ رایگان هوشمند» (14), Veilora enabled, indices unshifted",
				mf.Contains("(\"کانفیگ رایگان هوشمند\", 14)") && mf.Contains("\"کانفیگ رایگان هوشمند\", \"VPN Gate\", \"TunnelBear\" };")
				&& mf.Contains("static readonly string[] ModeNames = AllModeNames;")
				&& Src(root, "src/app/Rah/OrbitView.cs").Contains("(14, \"کانفیگ رایگان هوشمند\")"));
			Ok("engine: SmartAi manual candidate + Auto/Foreign extra, own ports",
				eng.Contains("if (m == Mode.SmartAi)") && eng.Contains("SmartAiCandidate()")
				&& eng.Contains("name == \"smartai\" ? SmartAiCandidate()")
				&& eng.Contains("io.ScanBasePort = SmartAiPlan.ScanBasePort;"));
			Ok("engine: SmartAi AI probe through SOCKS + rotation on captcha/geo/blocked",
				eng.Contains("RaceProbe.HttpsGetViaSocksAsync(Port, ep.Host, ep.Path, 4000, ct)") && eng.Contains("o.Ranked.Skip(attempt)")
				// exact rotation branch (eng-smartai-no-rotate SURVIVED on the loose ShouldRotate substring):
				// the condition itself, its Persian log and the continue to the next ranked backup
				&& eng.Contains("if (SmartAiPlan.ShouldRotate(ai) && attempt + 1 < attempts)\n\t\t\t\t\t{")
				&& !eng.Contains("false && SmartAiPlan.ShouldRotate(ai)")
				&& eng.Contains("چرخش به پشتیبان بعدی ({o.Ranked[attempt + 1].Source} {o.Ranked[attempt + 1].Host})")
				&& eng.IndexOf("if (SmartAiPlan.ShouldRotate(ai) && attempt + 1 < attempts)\n\t\t\t\t\t{") < eng.IndexOf("چرخش به پشتیبان بعدی")
				&& eng.IndexOf("چرخش به پشتیبان بعدی") < eng.IndexOf("continue;", eng.IndexOf("چرخش به پشتیبان بعدی")));
			Ok("auto race: manual priority wired (default AI head start; free/none restore the wave)",
				Src(root, "src/app/Rah/RaceJudge.cs").Contains("l.Add((\"smartai\", priority == \"free\" || priority == \"none\" ? 14 : 0));")
				&& eng.Contains("Methods.SmartAiPriority)") && mf.Contains("Methods.SmartAiPriorities") && mf.Contains("اولویت در خروجی غیرایرانی"));
			Ok("hub settings change saved + logged", mf.Contains("void FreeHubChanged(string kind)")
				&& mf.Contains("Methods.HubSettings().Describe()"));
			Ok("ui: source + licence named in the log", mf.Contains("منبع github.com/{FreeConfig.Repo} (MIT)"));
			string yml = Src(root, ".github/workflows/rahvpn.yml");
			Ok("CI: licence shipped and checked in the package", yml.Contains("Copy-Item licenses/Free-v2ray-Configs-LICENSE.txt engines/Free-v2ray-Configs.LICENSE-MIT.txt -Force") && yml.Contains("'Free-v2ray-Configs.LICENSE-MIT.txt'"));
			Ok("CI: generated configs accepted by the real xray.exe", yml.Contains("RAH_FREE_CFGOUT") && yml.Contains("XRAY REJECTED FREE"));
			Ok("CI: freetest + mutants job gates the universal zip", yml.Contains("./tools/freemutants.ps1") && yml.Contains("unit-free, unit-fenixtor]"));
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
			// 0.12.0-free-route: the Direct «کانفیگ رایگان» exit — every server dialed through rah-outline's SOCKS (proxySettings + transportLayer)
			File.WriteAllText(Path.Combine(dir, "free-engine-via.json"), FreeConfig.EngineConfig(ls, 10858, 10878));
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
