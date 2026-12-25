// 0.13.0 (owner's request 2026-12-24): Tor + «VPN فایرفاکس» — pure logic checks; each fails without the part it covers (tools/fenixtormutants.ps1).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Rah
{
	internal static class Paths { internal static readonly string Root = Path.Combine(Path.GetTempPath(), "rahvpn-fenixtortest"); internal static string Engine(string n) => n; }

	static class P
	{
		static int fail;
		static void Ok(string name, bool cond, string detail = "")
		{
			Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
			if (!cond) fail++;
			if (!cond && Environment.GetEnvironmentVariable("RAH_FT_STOPFIRST") == "1") { Console.WriteLine("STOP at first FAIL"); Environment.Exit(1); }
		}
		static string Root()
		{
			foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
				for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
					if (File.Exists(Path.Combine(d.FullName, "src", "app", "Rah", "TorPlan.cs"))) return d.FullName;
			throw new Exception("repo root not found");
		}
		/// <summary>RAH_FT_SRC=«rel=path» replaces one text-read file with a mutated copy.</summary>
		static string Src(string root, string rel)
		{
			var o = Environment.GetEnvironmentVariable("RAH_FT_SRC");
			if (!string.IsNullOrEmpty(o)) { int i = o.IndexOf('='); if (i > 0 && o.Substring(0, i).Replace('\\', '/') == rel) return File.ReadAllText(o.Substring(i + 1)); }
			return File.ReadAllText(Path.Combine(root, rel));
		}

		static int Main()
		{
			// ---------- Tor ----------
			Ok("tor transports", TorPlan.Transports.Select(t => t.Id).SequenceEqual(new[] { "snowflake", "obfs4", "meek", "manual" }));
			Ok("tor default snowflake", Methods.Find(TorPlan.Transports, null).Id == "snowflake");
			var sf = TorPlan.Bridges("snowflake", "");
			Ok("snowflake bridges", sf.Count == 2 && sf.Select(b => b.Split(' ')[1]).Distinct().Count() == 2 && sf.All(b => b.StartsWith("snowflake 192.0.2.") && b.Contains("url=https://1098762253.rsc.cdn77.org/")));
			Ok("obfs4 bridges", TorPlan.Bridges("obfs4", "").Count == 7 && TorPlan.Bridges("obfs4", "").All(b => b.StartsWith("obfs4 ") && b.Contains(" cert=")));
			Ok("meek bridge", TorPlan.Bridges("meek", "").Single().StartsWith("meek_lite 192.0.2.20:80 url=https://1603026938.rsc.cdn77.org"));
			Ok("unknown transport -> snowflake", TorPlan.Bridges("xx", "").SequenceEqual(sf));
			var man = TorPlan.ParseBridges("# c\r\nBridge obfs4 1.2.3.4:443 ABCDEF cert=x iat-mode=0\n\nmeek 192.0.2.20:80 url=https://a front=b\n5.6.7.8:9001 FP\nbogus line\nobfs4 1.2.3.4:443 ABCDEF cert=x iat-mode=0\nobfs4 999.1.1.1:443 X\nwebtunnel [2001:db8::1]:443 FP url=https://x\nobfs4 1.2.3.4:0 X");
			Ok("manual parse", man.Count == 4 && man[0] == "obfs4 1.2.3.4:443 ABCDEF cert=x iat-mode=0" && man[1].StartsWith("meek_lite 192.0.2.20:80") && man[2] == "5.6.7.8:9001 FP" && man[3].StartsWith("webtunnel [2001:db8::1]:443"), string.Join(" | ", man));
			Ok("manual empty -> none", TorPlan.Bridges("manual", "  \n# x\n").Count == 0);
			Ok("manual uses text", TorPlan.Bridges("manual", "obfs4 1.2.3.4:443 A cert=c").Count == 1);
			var rc = TorPlan.Torrc(sf, @"C:\d", @"C:\e\tor\data");
			Ok("torrc socks", rc.Contains("SocksPort 127.0.0.1:10880\n"));
			Ok("torrc data", rc.Contains("DataDirectory \"C:/d\"\n"));
			Ok("torrc geoip", rc.Contains("GeoIPFile \"C:/e/tor/data/geoip\"\n") && rc.Contains("GeoIPv6File \"C:/e/tor/data/geoip6\"\n"));
			Ok("torrc no ir exit", rc.Contains("ExcludeExitNodes {ir}\n"));
			Ok("torrc bridges", rc.Contains("UseBridges 1\n") && rc.Split('\n').Count(l => l.StartsWith("Bridge snowflake ")) == 2);
			Ok("torrc snowflake plugin", rc.Contains("ClientTransportPlugin snowflake exec pluggable_transports\\lyrebird.exe\n") && !rc.Contains("ClientTransportPlugin obfs4"));
			var rc2 = TorPlan.Torrc(TorPlan.Bridges("obfs4", "").Concat(TorPlan.Bridges("meek", "")).ToList(), "d", null, 1234);
			Ok("torrc lyrebird plugin", rc2.Contains("ClientTransportPlugin obfs4,meek_lite exec pluggable_transports\\lyrebird.exe\n") && !rc2.Contains("snowflake") && rc2.Contains("SocksPort 127.0.0.1:1234\n") && !rc2.Contains("GeoIPFile"));
			Ok("torrc one plugin line for snowflake", rc.Split('\n').Count(l => l.StartsWith("ClientTransportPlugin ")) == 1);
			var rc4 = TorPlan.Torrc(TorPlan.Bridges("obfs4", "").Concat(sf).ToList(), "d", null);
			Ok("torrc obfs4 + snowflake plugins apart", rc4.Contains("ClientTransportPlugin obfs4 exec pluggable_transports\\lyrebird.exe\n") && rc4.Contains("ClientTransportPlugin snowflake exec pluggable_transports\\lyrebird.exe\n"));
			// 0.13.0-test2 REPRO (field log: «Tor: بوت 0٪» 46–83 s): tor splits ClientTransportPlugin on whitespace and keeps quotes, so a quoted
			// (or absolute, maybe spaced) exec path never launches lyrebird. Every plugin line: exactly «<pts> exec <relative path>», no quote, no drive.
			var spaced = TorPlan.Torrc(TorPlan.Bridges("obfs4", "").Concat(sf).Concat(TorPlan.Bridges("meek", "")).ToList(), @"C:\Users\Ali Reza\AppData\Rah\id\tor\data", @"C:\Program Files\Rah VPN\engines\tor\data");
			var plug = spaced.Split('\n').Where(l => l.StartsWith("ClientTransportPlugin ")).ToList();
			Ok("REPRO: plugin exec path unquoted, relative, no spaces (tor does not strip quotes here)", plug.Count == 2 && plug.All(l => { var w = l.Split(' '); return w.Length == 4 && w[2] == "exec" && w[3] == TorPlan.PtExec && !w[3].Contains('"') && !w[3].Contains(':') && !Path.IsPathRooted(w[3]); }), string.Join(" | ", plug));
			Ok("pt exec = Tor Browser layout", TorPlan.PtExec == @"pluggable_transports\lyrebird.exe" && !TorPlan.PtExec.Contains(' '));
			Ok("torrc spaced dirs whole-value quoted", spaced.Contains("DataDirectory \"C:/Users/Ali Reza/AppData/Rah/id/tor/data\"\n") && spaced.Contains("GeoIPFile \"C:/Program Files/Rah VPN/engines/tor/data/geoip\"\n"));
			var rc3 = TorPlan.Torrc(new List<string>(), "d", null);
			Ok("torrc without bridges", !rc3.Contains("UseBridges") && !rc3.Contains("ClientTransportPlugin"));
			Ok("pt launch failure lines", TorPlan.PtFailed("Dec 25 [warn] Managed proxy at 'pluggable_transports\\lyrebird.exe' failed at launch.")
				&& TorPlan.PtFailed("[warn] Managed proxy at '\"C:/x/lyrebird.exe\"' failed at launch.") && TorPlan.PtFailed("[warn] Managed proxy at 'x' failed the configuration protocol and will be destroyed."));
			Ok("pt relayed log not a failure", !TorPlan.PtFailed("[notice] Managed proxy \"lyrebird\": snowflake: failed to connect to broker") && !TorPlan.PtFailed("Bootstrapped 0% (starting): Starting") && !TorPlan.PtFailed(null));
			Ok("bootstrap parse", TorPlan.Bootstrap("Dec 24 [notice] Bootstrapped 45% (requesting_descriptors): x") == 45 && TorPlan.Bootstrap("Bootstrapped 100% (done): Done") == 100);
			Ok("bootstrap non-lines", TorPlan.Bootstrap("hello") == -1 && TorPlan.Bootstrap(null) == -1 && TorPlan.Bootstrap("Bootstrapped x%") == -1 && TorPlan.Bootstrap("Bootstrapped 101%") == -1 && TorPlan.Bootstrap("Bootstrapped 45 (x)") == -1);

			// ---------- Firefox VPN ----------
			Ok("status map", FenixPlan.StatusError(200) == null && FenixPlan.StatusError(401) == "E180" && FenixPlan.StatusError(403) == "E181"
				&& FenixPlan.StatusError(429) == "E182" && FenixPlan.StatusError(451) == "E183" && FenixPlan.StatusError(503) == "E184");
			Ok("region text", FenixPlan.Text("E183").Contains("451"));
			Ok("warning text", FenixPlan.SignInWarning.Contains("خروجی غیرایرانی") && FenixPlan.SignInWarning.Contains("موزیلا"));
			string list = "{\"data\":[{\"code\":\"MY\",\"name\":\"Malaysia\",\"cities\":[{\"servers\":[{\"port\":2499,\"hostname\":\"kul98.m1.fastly-masque.net\",\"quarantined\":true}]}],\"locked\":false}," +
				"{\"code\":\"IT\",\"name\":\"Italy\",\"cities\":[{\"servers\":[{\"port\":2499,\"hostname\":\"lime121.m1.fastly-masque.net\"}]}],\"locked\":true}," +
				"{\"code\":\"za\",\"name\":\"South Africa\",\"cities\":[{\"servers\":[{\"port\":2499,\"hostname\":\"faor73.m1.fastly-masque.net\"},{\"hostname\":\"bad host\"}]}],\"locked\":false}," +
				"{\"code\":\"DE\",\"name\":\"Germany\",\"cities\":[{\"servers\":[{\"hostname\":\"fra1.m1.fastly-masque.net\"}]}]}]}";
			var sv = FenixPlan.ParseServers(list);
			Ok("server list", sv.Count == 2 && sv[0].Host == "faor73.m1.fastly-masque.net" && sv[0].Cc == "ZA" && sv[0].Port == 2499 && sv[1].Port == 443, string.Join(",", sv.Select(s => s.Host)));
			Ok("server list junk", FenixPlan.ParseServers("not json").Count == 0 && FenixPlan.ParseServers(null).Count == 0);
			Ok("pick", FenixPlan.Pick(sv, "de").Host == "fra1.m1.fastly-masque.net" && FenixPlan.Pick(sv, "").Cc == "ZA" && FenixPlan.Pick(sv, "XX").Cc == "ZA" && FenixPlan.Pick(new List<FenixPlan.Server>(), "") == null);
			string payload = null;
			for (int pad = 0; payload == null; pad++) // a payload whose base64 has '-' / '_' (base64url must be decoded as such)
			{
				var b = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{\"exp\":1800000000,\"p\":\"" + new string('?', pad) + ">>\"}")).TrimEnd('=');
				if (b.Contains('+') || b.Contains('/')) payload = b.Replace('+', '-').Replace('/', '_');
			}
			string jwt = "eyJhbGciOiJIUzI1NiJ9." + payload + ".sig_-x";
			Ok("pass token", FenixPlan.PassToken("{\"token\":\"" + jwt + "\"}") == jwt && FenixPlan.PassToken("{\"token\":\"a.b\"}") == null && FenixPlan.PassToken("{\"token\":\"a.b.c d\"}") == null && FenixPlan.PassToken("x") == null);
			Ok("expiry", FenixPlan.Expiry(jwt) == DateTimeOffset.FromUnixTimeSeconds(1800000000) && FenixPlan.Expiry("bad") == null);
			var e = DateTimeOffset.FromUnixTimeSeconds(1800000000);
			Ok("renew", FenixPlan.RenewDue(e, e.AddMinutes(-4)) && !FenixPlan.RenewDue(e, e.AddMinutes(-6)) && FenixPlan.RenewDue(null, e));
			var xc = FenixPlan.XrayConfig(sv[0], jwt);
			var xd = MiniJson.Parse(xc) as Dictionary<string, object>;
			Ok("xray json", xd != null);
			Ok("xray socks inbound", xc.Contains("\"port\": 10884") && xc.Contains("\"protocol\": \"socks\"") && xc.Contains("\"listen\": \"127.0.0.1\""));
			Ok("xray http+tls outbound", xc.Contains("\"protocol\": \"http\"") && xc.Contains("\"address\": \"faor73.m1.fastly-masque.net\", \"port\": 2499") && xc.Contains("\"security\": \"tls\"") && xc.Contains("\"serverName\": \"faor73.m1.fastly-masque.net\""));
			Ok("xray bearer", xc.Contains("\"Proxy-Authorization\": \"Bearer " + jwt + "\""));
			var v = FenixPlan.Verifier();
			Ok("pkce", v.Length == 43 && FenixPlan.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk") == "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM");
			Ok("guardian host vpn.mozilla.org (vpn.mozilla.com is NXDOMAIN)", FenixPlan.Guardian == "https://vpn.mozilla.org" && new Uri(FenixPlan.Guardian).Host == "vpn.mozilla.org" && FenixPlan.VerifyUrl.StartsWith("https://vpn.mozilla.org/"));
			Ok("login url", FenixPlan.LoginUrl("abc", 51000) == "https://vpn.mozilla.org/api/v2/vpn/login/windows?code_challenge=abc&code_challenge_method=S256&port=51000&user_agent=RahVPN");
			Ok("verify body", FenixPlan.VerifyBody("c\"1", "v") == "{\"code\":\"c\\\"1\",\"code_verifier\":\"v\"}");
			Ok("code from query", FenixPlan.CodeFromQuery("/?code=ab-c.1") == "ab-c.1" && FenixPlan.CodeFromQuery("/?x=1&code=z") == "z" && FenixPlan.CodeFromQuery("/?error=denied") == null);
			Ok("account token", FenixPlan.AccountToken("{\"token\":\" t1 \",\"user\":{}}") == "t1" && FenixPlan.AccountToken("{}") == null);

			// RAH_FT_CFGOUT=<dir>: sample torrc for every transport + the Firefox VPN xray config, for tor --verify-config / xray run -test (CI on the real engines)
			var outDir = Environment.GetEnvironmentVariable("RAH_FT_CFGOUT");
			if (!string.IsNullOrEmpty(outDir))
			{
				Directory.CreateDirectory(outDir);
				var eng0 = Environment.GetEnvironmentVariable("RAH_FT_ENGINES") ?? outDir;
				string geo = Path.Combine(eng0, "tor", "data");
				foreach (var t in new[] { "snowflake", "obfs4", "meek" })
				{
					var dd = Path.Combine(outDir, "data-" + t); Directory.CreateDirectory(dd);
					File.WriteAllText(Path.Combine(outDir, "torrc-" + t), TorPlan.Torrc(TorPlan.Bridges(t, ""), dd, geo));
				}
				var dm = Path.Combine(outDir, "data-manual"); Directory.CreateDirectory(dm);
				File.WriteAllText(Path.Combine(outDir, "torrc-manual"), TorPlan.Torrc(TorPlan.Bridges("manual", "obfs4 192.0.2.10:443 0123456789ABCDEF0123456789ABCDEF01234567 cert=AAAA iat-mode=0\nwebtunnel [2001:db8::1]:443 0123456789ABCDEF0123456789ABCDEF01234567 url=https://example.com/x"), dm, geo));
				File.WriteAllText(Path.Combine(outDir, "xray-fenix.json"), FenixPlan.XrayConfig(sv[0], jwt));
				Ok("cfgout written", Directory.GetFiles(outDir, "torrc-*").Length == 4);
			}

			// ---------- wiring (read as text) ----------
			var root = Root();
			string mode = Src(root, "src/app/Rah/Mode.cs"), form = Src(root, "src/app/Rah/MainForm.cs"), eng = Src(root, "src/app/Rah/Engines.cs"),
				err = Src(root, "src/app/Rah/Errors.cs"), wf = Src(root, ".github/workflows/rahvpn.yml"), proj = Src(root, "src/app/RahVPN.csproj"), meth = Src(root, "src/app/Rah/Methods.cs");
			Ok("mode enum", mode.Contains("Hybrid, Free, Tor, Fenix }"));
			Ok("mode names", form.Contains("\"Tor (Snowflake / obfs4 / meek)\", \"VPN فایرفاکس (حساب موزیلا)\" };"));
			Ok("engines tor", eng.Contains("if (m == Mode.Tor)") && eng.Contains("RunTorAsync(ct)") && eng.Contains("TorPlan.Torrc("));
			Ok("engines tor cwd = engines\\tor (relative PtExec)", eng.Contains("WorkingDirectory = Path.GetDirectoryName(exe)") && eng.Contains("TorPlan.Torrc(bridges, data, geo, Port)") && eng.Contains("Path.Combine(Path.GetDirectoryName(torExe), TorPlan.PtExec)"));
			Ok("engines tor pt failure fast", eng.Contains("TorPlan.PtFailed(ln)") && eng.Contains("if (ptErr != null)"));
			Ok("workflow tor live bootstrap", wf.Contains("./tools/torlive.ps1") && Src(root, "tools/torlive.ps1").Contains("-WorkingDirectory $tordir"));
			Ok("engines fenix", eng.Contains("if (m == Mode.Fenix)") && eng.Contains("RunFenixAsync(ct)") && eng.Contains("FenixPlan.XrayConfig("));
			Ok("udp off", eng.Contains("&& !Tor && !Fenix"));
			Ok("errors", err.Contains("TorNoBridge       = \"E170\"") && err.Contains("FenixRegion       = FenixPlan.Region"));
			Ok("methods keys", meth.Contains("case TorPlan.TransportKey:") && meth.Contains("case TorPlan.BridgesKey:") && meth.Contains("case FenixPlan.CountryKey:"));
			Ok("warning shown", form.Contains("FenixPlan.SignInWarning"));
			Ok("version", proj.Contains("<Version>0.13.0</Version>") && wf.Contains("'0.13.0*'") && wf.Contains("main.version=0.13.0"));
			Ok("workflow tor pinned", wf.Contains("tor-expert-bundle-windows-x86_64-16.0.4.tar.gz") && wf.Contains("a604c095282582fb7a466a47c945715f0ea148cbe8bbfe71a070970c702dbbd9"));
			Ok("workflow runs test", wf.Contains("tools/fenixtortest"));

			Console.WriteLine(fail == 0 ? "ALL OK" : $"{fail} FAILED");
			return fail == 0 ? 0 : 1;
		}
	}
}
