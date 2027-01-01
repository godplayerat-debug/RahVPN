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
			if (!string.IsNullOrEmpty(o)) { int i = o.IndexOf('='); if (i > 0 && o.Substring(0, i).Replace('\\', '/') == rel) return File.ReadAllText(o.Substring(i + 1)).Replace("\r", ""); }
			return File.ReadAllText(Path.Combine(root, rel)).Replace("\r", ""); // CRLF checkout on Windows = same text as the mutant copies
		}

		/// <summary>A fake tor control port: checks the cookie, answers SETEVENTS, sends STREAM events; TorControl must count only user SUCCEEDED ones.</summary>
		static void TorControlFake(byte[] cookie)
		{
			var dir = Path.Combine(Path.GetTempPath(), "rah-ft-ctl-" + Environment.ProcessId); Directory.CreateDirectory(dir);
			File.WriteAllBytes(TorPlan.CookieFile(dir), cookie);
			var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start();
			int port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
			var go = new System.Threading.ManualResetEventSlim(false); string authSeen = null;
			var signals = new List<string>();
			var srv = System.Threading.Tasks.Task.Run(() =>
			{
				using var c = l.AcceptTcpClient(); var s = c.GetStream();
				var rd = new StreamReader(s, System.Text.Encoding.ASCII); var w = new StreamWriter(s, System.Text.Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
				authSeen = rd.ReadLine(); w.WriteLine(authSeen == TorPlan.AuthLine(cookie).TrimEnd() ? "250 OK" : "515 Authentication failed");
				if (rd.ReadLine() == "SETEVENTS STREAM") w.WriteLine("250 OK");
				for (int i = 0; i < 2; i++) { signals.Add(rd.ReadLine()); w.WriteLine("250 OK"); } // NEWNYM + CLEARDNSCACHE
				go.Wait(5000);
				w.WriteLine("650 STREAM 1 NEW 0 www.cloudflare.com:443 PURPOSE=USER");
				w.WriteLine("650 STREAM 1 SUCCEEDED 4 104.16.123.96:443 PURPOSE=USER");
				w.WriteLine("650 STREAM 2 SUCCEEDED 4 1.2.3.4:9001 PURPOSE=DIR_FETCH");
				w.WriteLine("650 STREAM 3 SUCCEEDED 5 1.1.1.1:443");
				System.Threading.Thread.Sleep(300);
			});
			var (ctl, why) = TorControl.OpenAsync(port, TorPlan.CookieFile(dir), 3000, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
			Ok("tor control: cookie auth + SETEVENTS", ctl != null && ctl.Live && ctl.Streams == 0, why ?? "");
			bool sig = ctl != null && ctl.NewnymAsync(System.Threading.CancellationToken.None).GetAwaiter().GetResult();
			for (int i = 0; i < 40 && signals.Count < 2; i++) System.Threading.Thread.Sleep(50);
			Ok("tor control: NEWNYM + CLEARDNSCACHE signals sent", sig && signals.SequenceEqual(new[] { "SIGNAL NEWNYM", "SIGNAL CLEARDNSCACHE" }), string.Join(" | ", signals));
			go.Set();
			for (int i = 0; i < 40 && ctl != null && ctl.Streams < 2; i++) System.Threading.Thread.Sleep(50);
			Ok("tor control: counts user streams only", ctl != null && ctl.Streams == 2, ctl == null ? "" : ctl.Streams.ToString());
			srv.Wait(3000);
			for (int i = 0; i < 40 && ctl != null && ctl.Live; i++) System.Threading.Thread.Sleep(50);
			Ok("tor control: closed by tor → count unknown (-1)", ctl != null && !ctl.Live && ctl.Streams == -1);
			ctl?.Dispose(); l.Stop();
			// wrong cookie → no control (the data check then accepts only a T1 exit)
			var l2 = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l2.Start(); int p2 = ((System.Net.IPEndPoint)l2.LocalEndpoint).Port;
			var srv2 = System.Threading.Tasks.Task.Run(() => { using var c = l2.AcceptTcpClient(); var s = c.GetStream(); var rd = new StreamReader(s); var w = new StreamWriter(s) { NewLine = "\r\n", AutoFlush = true }; rd.ReadLine(); w.WriteLine("515 Authentication failed: Wrong length on authentication cookie."); System.Threading.Thread.Sleep(200); });
			var (bad, bwhy) = TorControl.OpenAsync(p2, TorPlan.CookieFile(dir), 3000, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
			Ok("tor control: refused auth → null", bad == null && bwhy != null && bwhy.StartsWith("AUTHENTICATE"), bwhy ?? "");
			srv2.Wait(2000); l2.Stop();
			var (none, nwhy) = TorControl.OpenAsync(p2, Path.Combine(dir, "missing"), 1000, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
			Ok("tor control: no cookie → null", none == null && nwhy.StartsWith("cookie"));
			try { Directory.Delete(dir, true); } catch { }
		}

		/// <summary>
		/// 0.13.0-test3 live (tools/torlive.ps1, real tor on the runner): RAH_FT_TORCTL=«controlPort|cookieFile|socksPort». Opens the app's TorControl,
		/// makes one SOCKS5 CONNECT through that tor and checks that the stream counter grew. rc 0 = grew, 2 = control/auth failed,
		/// 3 = the stream went through but the counter did not grow, 4 = the SOCKS connect itself failed (runner network: soft).
		/// </summary>
		static int TorCtlLive(string spec)
		{
			var a = spec.Split('|'); int cport = int.Parse(a[0]), sport = int.Parse(a[2]);
			var (ctl, why) = TorControl.OpenAsync(cport, a[1], 5000, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
			if (ctl == null) { Console.WriteLine("TORCTL live: control port FAILED — " + why); return 2; }
			long s0 = ctl.Streams; string socks = "?", body = "";
			try
			{
				using var c = new System.Net.Sockets.TcpClient(); c.ReceiveTimeout = c.SendTimeout = 30000;
				c.Connect("127.0.0.1", sport); var st = c.GetStream(); var b = new byte[4096];
				st.Write(new byte[] { 5, 1, 0 }, 0, 3); st.Read(b, 0, 2);
				var host = System.Text.Encoding.ASCII.GetBytes("www.cloudflare.com");
				var req = new List<byte> { 5, 1, 0, 3, (byte)host.Length }; req.AddRange(host); req.AddRange(new byte[] { 0, 80 });
				st.Write(req.ToArray(), 0, req.Count);
				int n = st.Read(b, 0, 10); socks = n >= 2 ? b[1].ToString() : "short";
				if (n >= 2 && b[1] == 0)
				{
					var g = System.Text.Encoding.ASCII.GetBytes("GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n"); st.Write(g, 0, g.Length);
					try { int k; while ((k = st.Read(b, 0, b.Length)) > 0 && body.Length < 8192) body += System.Text.Encoding.ASCII.GetString(b, 0, k); } catch { }
				}
			}
			catch (Exception e) { socks = e.GetType().Name; }
			for (int i = 0; i < 50 && ctl.Streams <= s0; i++) System.Threading.Thread.Sleep(100);
			long s1 = ctl.Streams; ctl.Dispose();
			var loc = System.Text.RegularExpressions.Regex.Match(body, @"\nloc=(\S+)").Groups[1].Value;
			Console.WriteLine($"TORCTL live: streams {s0}→{s1}, socks reply {socks}, trace loc={(loc.Length > 0 ? loc : "?")}");
			return s1 > s0 && s0 >= 0 ? 0 : socks == "0" ? 3 : 4;
		}

		static int Main()
		{
			var live = Environment.GetEnvironmentVariable("RAH_FT_TORCTL");
			if (!string.IsNullOrEmpty(live)) return TorCtlLive(live);
			// ---------- Tor ----------
			Ok("tor transports", TorPlan.Transports.Select(t => t.Id).SequenceEqual(new[] { "snowflake", "obfs4", "meek", "auto", "webtunnel", "manual" }));
			Ok("tor default snowflake", Methods.Find(TorPlan.Transports, null).Id == "snowflake");
			var sf = TorPlan.Bridges("snowflake", "");
			Ok("snowflake bridges", sf.Count == 2 && sf.Select(b => b.Split(' ')[1]).Distinct().Count() == 2 && sf.All(b => b.StartsWith("snowflake 192.0.2.") && b.Contains("url=https://1098762253.rsc.cdn77.org/")));
			Ok("obfs4 bridges", TorPlan.Bridges("obfs4", "").Count == 7 && TorPlan.Bridges("obfs4", "").All(b => b.StartsWith("obfs4 ") && b.Contains(" cert=")));
			Ok("meek bridge", TorPlan.Bridges("meek", "").Single().StartsWith("meek_lite 192.0.2.20:80 url=https://1603026938.rsc.cdn77.org"));
			Ok("unknown transport -> snowflake", TorPlan.Bridges("xx", "").SequenceEqual(sf));
			var man = TorPlan.ParseBridges("# c\r\nBridge obfs4 1.2.3.4:443 ABCDEF cert=x iat-mode=0\n\nmeek 192.0.2.20:80 url=https://a front=b\n5.6.7.8:9001 FP\nbogus line\nobfs4 1.2.3.4:443 ABCDEF cert=x iat-mode=0\nobfs4 999.1.1.1:443 X\nwebtunnel [2001:db8::1]:443 FP url=https://x\nobfs4 1.2.3.4:0 X");
			Ok("manual parse", man.Count == 4 && man[0] == "obfs4 1.2.3.4:443 ABCDEF cert=x iat-mode=0" && man[1].StartsWith("meek_lite 192.0.2.20:80") && man[2] == "5.6.7.8:9001 FP" && man[3].StartsWith("webtunnel [2001:db8::1]:443"), string.Join(" | ", man));
			Ok("tor auto+webtunnel", TorPlan.Bridges("auto", "").Count == 10 && TorPlan.Bridges("webtunnel", "webtunnel [2001:db8::1]:443 FP url=https://x\nobfs4 1.2.3.4:443 A cert=c").Count == 1);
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
			// Tor stability torrc: consensus cache kept, guards pinned, keepalive/circuit/DNS tuning
			Ok("torrc stability lines", rc.Contains("AvoidDiskWrites 0\nUseEntryGuards 1\nKeepalivePeriod 30\nMaxCircuitDirtiness 300\nNewCircuitPeriod 30\nFetchDirInfoEarly 1\nUseMicrodescriptors 1\nSocksTimeout 90\nClientOnly 1\n")
				&& !rc.Contains("AvoidDiskWrites 1"));
			// stall rotation decision: 40 s no progress, or <50% after 90 s; never at 100%, never within 25 s of the 175 s deadline
			Ok("tor stall: no progress 40 s", !TorPlan.StallDue(39, 39, 10, 39) && TorPlan.StallDue(40, 40, 10, 40) && TorPlan.StallDue(100, 40, 80, 100));
			Ok("tor stall: slow under 50% after 90 s", !TorPlan.StallDue(89, 5, 49, 89) && TorPlan.StallDue(90, 5, 49, 90) && !TorPlan.StallDue(90, 5, 50, 90) && !TorPlan.StallDue(120, 5, 99, 120));
			Ok("tor stall: never at 100% or within 25 s of deadline", !TorPlan.StallDue(100, 100, 100, 100)
				&& TorPlan.StallDue(100, 100, 10, 149) && !TorPlan.StallDue(100, 100, 10, 150) && !TorPlan.StallDue(100, 100, 10, 174)
				&& TorPlan.DeadlineSec == 175 && TorPlan.StallNoProgressSec == 40 && TorPlan.StallSlowSec == 90 && TorPlan.StallSlowPct == 50 && TorPlan.StallDeadlineGuardSec == 25);
			// rotating 3-bridge interleaved window (auto = snowflake + obfs4 + meek)
			var autoB = TorPlan.Bridges("auto", "");
			string Tr(List<string> l) => string.Join(",", l.Select(b => b.Split(' ')[0]));
			Ok("tor attempt bridges: interleaved window mixes transports", TorPlan.AttemptBridges(autoB, 0).Count == 3
				&& Tr(TorPlan.AttemptBridges(autoB, 0)) == "snowflake,obfs4,meek_lite"
				&& TorPlan.AttemptBridges(autoB, 0)[0] == autoB[0] && TorPlan.AttemptBridges(autoB, 0)[1] == autoB[2]);
			Ok("tor attempt bridges: window rotates and wraps", Tr(TorPlan.AttemptBridges(autoB, 1)) == "snowflake,obfs4,obfs4"
				&& TorPlan.AttemptBridges(autoB, 1)[0] == autoB[1]
				&& TorPlan.AttemptBridges(autoB, 3).SequenceEqual(new[] { autoB[8], autoB[0], autoB[2] })
				&& TorPlan.AttemptBridges(TorPlan.Bridges("obfs4", ""), 1).SequenceEqual(TorPlan.Bridges("obfs4", "").Skip(3).Take(3)));
			Ok("tor attempt bridges: small/empty lists", TorPlan.AttemptBridges(sf, 5).SequenceEqual(sf)
				&& TorPlan.AttemptBridges(new List<string>(), 0).Count == 0 && TorPlan.AttemptBridges(null, 0).Count == 0
				&& TorPlan.AttemptBridgeCount == 3);
			Ok("tor trace fails: 2 = NEWNYM, 4 = rotate", TorPlan.TraceFailAction(0) == TorPlan.TraceAction.None
				&& TorPlan.TraceFailAction(1) == TorPlan.TraceAction.None && TorPlan.TraceFailAction(2) == TorPlan.TraceAction.Newnym
				&& TorPlan.TraceFailAction(3) == TorPlan.TraceAction.None && TorPlan.TraceFailAction(4) == TorPlan.TraceAction.Rotate
				&& TorPlan.TraceFailAction(9) == TorPlan.TraceAction.Rotate);
			Ok("tor guard state only deleted, consensus kept; signal lines; Persian logs",
				TorPlan.GuardStateFiles.SequenceEqual(new[] { "state" })
				&& TorPlan.NewnymLine == "SIGNAL NEWNYM\r\n" && TorPlan.ClearDnsLine == "SIGNAL CLEARDNSCACHE\r\n"
				&& TorPlan.RotateLog(45, 0).Contains("پل‌ها گیر کردند (بوت 45٪)") && TorPlan.RotateLog(45, 0).Contains("دستهٔ پل بعدی")
				&& TorPlan.SoftLog.Contains("NEWNYM") && TorPlan.SoftLog.Contains("پیش از راه‌اندازی دوباره"));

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
			Ok("REPRO test7: fenix xray resolves Fastly host via DoH IP literal after TUN hijacks system DNS", xc.Contains("\"dns\": { \"servers\": [ \"https+local://1.1.1.1/dns-query\", \"localhost\" ], \"queryStrategy\": \"UseIPv4\" }"));
			Ok("fenix xray sockopt.domainStrategy UseIPv4 (never an AAAA for the Fastly host)", xc.Contains("\"sockopt\": { \"domainStrategy\": \"UseIPv4\" }") && !xc.Contains("\"tag\": \"fenix\", \"domainStrategy\""));
			Ok("guardian host vpn.mozilla.org (vpn.mozilla.com is NXDOMAIN)", FenixPlan.Guardian == "https://vpn.mozilla.org" && new Uri(FenixPlan.Guardian).Host == "vpn.mozilla.org" && FenixPlan.Fpn == "https://vpn.mozilla.org/api/v1/fpn");
			// 0.13.0-test4: sign-in in the user's own browser (OAuth code + PKCE, Firefox for Android's public client), no password in the app
			Ok("oauth client / scope / hosts", FenixPlan.ClientId == "a2270f727f45f648" && FenixPlan.Scope == "profile https://identity.mozilla.com/apps/vpn"
				&& FenixPlan.Redirect == "https://accounts.firefox.com/oauth/success/a2270f727f45f648" && FenixPlan.AuthorizeUrl == "https://accounts.firefox.com/authorization"
				&& FenixPlan.TokenUrl == "https://oauth.accounts.firefox.com/v1/token" && FenixPlan.OldClientId == "5882386c6d801776");
			Ok("pkce S256 (RFC 7636 appendix B vector)", FenixPlan.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk") == "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM");
			var vf = FenixPlan.Verifier();
			Ok("pkce verifier 43 unreserved chars, random", vf.Length == 43 && System.Text.RegularExpressions.Regex.IsMatch(vf, "^[A-Za-z0-9_-]{43}$") && vf != FenixPlan.Verifier(), vf);
			var stt = FenixPlan.State();
			Ok("state 32 hex, random", System.Text.RegularExpressions.Regex.IsMatch(stt, "^[0-9a-f]{32}$") && stt != FenixPlan.State(), stt);
			var au = FenixPlan.AuthUrl("st1", "ch1");
			Ok("authorization url", au == "https://accounts.firefox.com/authorization?client_id=a2270f727f45f648&scope=profile%20https%3A%2F%2Fidentity.mozilla.com%2Fapps%2Fvpn&response_type=code&access_type=offline"
				+ "&redirect_uri=https%3A%2F%2Faccounts.firefox.com%2Foauth%2Fsuccess%2Fa2270f727f45f648&state=st1&code_challenge=ch1&code_challenge_method=S256", au);
			string cd = "8a1f" + new string('0', 56) + "beef", ok1 = FenixPlan.Redirect + "?code=" + cd + "&state=st1";
			Ok("redirect: success url → code", FenixPlan.ParseRedirect(ok1, "st1", false)?.Code == cd && FenixPlan.ParseRedirect("  \"" + ok1 + "\" ", "st1", false)?.Code == cd
				&& FenixPlan.ParseRedirect("accounts.firefox.com/oauth/success/a2270f727f45f648/?state=st1&code=" + cd.ToUpperInvariant(), "st1", false)?.Code == cd);
			Ok("redirect: wrong state = old sign-in (error, not used)", FenixPlan.ParseRedirect(FenixPlan.Redirect + "?code=" + cd + "&state=other", "st1", false) is var w1 && w1 != null && w1.Code == null && w1.Error.Contains("قبلی")
				&& FenixPlan.ParseRedirect(FenixPlan.Redirect + "?code=" + cd, "st1", false)?.Code == null);
			Ok("redirect: mozilla error page", FenixPlan.ParseRedirect(FenixPlan.Redirect + "?error=access_denied&state=st1", "st1", false)?.Error?.Contains("access_denied") == true);
			Ok("redirect: other hosts / clients / http ignored", FenixPlan.ParseRedirect("https://evil.example/oauth/success/a2270f727f45f648?code=" + cd + "&state=st1", "st1", false) == null
				&& FenixPlan.ParseRedirect("https://accounts.firefox.com/oauth/success/5882386c6d801776?code=" + cd + "&state=st1", "st1", false) == null
				&& FenixPlan.ParseRedirect("http://accounts.firefox.com/oauth/success/a2270f727f45f648?code=" + cd + "&state=st1", "st1", false) == null
				&& FenixPlan.ParseRedirect("https://accounts.firefox.com.evil.example/oauth/success/a2270f727f45f648?code=" + cd + "&state=st1", "st1", false) == null);
			Ok("redirect: page without code keeps waiting", FenixPlan.ParseRedirect(FenixPlan.Redirect, "st1", false) == null && FenixPlan.ParseRedirect("hello", "st1", false) == null && FenixPlan.ParseRedirect(null, "st1", false) == null && FenixPlan.ParseRedirect("", "st1", true) == null);
			Ok("redirect: bare code only when pasted (never from the clipboard watch)", FenixPlan.ParseRedirect(cd, "st1", true)?.Code == cd && FenixPlan.ParseRedirect(cd, "st1", false) == null && FenixPlan.ParseRedirect(cd.Substring(2), "st1", true) == null);
			Ok("redirect: junk code rejected", FenixPlan.ParseRedirect(FenixPlan.Redirect + "?code=abc%20def&state=st1", "st1", false)?.Error != null && FenixPlan.ParseRedirect(FenixPlan.Redirect + "?code=" + new string('a', 4100) + "&state=st1", "st1", false) == null);
			Ok("code body (pkce)", FenixPlan.CodeBody("c1", "v1") == "{\"client_id\":\"a2270f727f45f648\",\"grant_type\":\"authorization_code\",\"code\":\"c1\",\"code_verifier\":\"v1\"}" && FenixPlan.CodeBody("a\"b", "v").Contains("\"a\\\"b\"") && FenixPlan.CodeBody("a\nb", "v").Contains("\"a\\u000ab\""));
			Ok("refresh body names the token's client", FenixPlan.RefreshBody("r1", null) == "{\"client_id\":\"a2270f727f45f648\",\"grant_type\":\"refresh_token\",\"refresh_token\":\"r1\",\"scope\":\"profile https://identity.mozilla.com/apps/vpn\"}"
				&& FenixPlan.RefreshBody("r1", "5882386c6d801776").StartsWith("{\"client_id\":\"5882386c6d801776\""));
			Ok("errno", FenixPlan.Errno("{\"code\":400,\"errno\":105,\"message\":\"x\"}") == 105 && FenixPlan.Errno("<html>") == -1);
			Ok("fxa texts", FenixPlan.FxaText(400, 105).Contains("منقضی") && FenixPlan.FxaText(429, 114).Contains("محدود") && FenixPlan.FxaText(500, -1).Contains("HTTP 500") && FenixPlan.FxaText(406, -1).Contains("406"));
			Ok("agents: never a browser «Mozilla/5.0» agent on the API (Fastly 406)", !FenixPlan.BrowserAgent(FenixPlan.ApiAgent) && !FenixPlan.BrowserAgent(FenixPlan.AltAgent) && FenixPlan.ApiAgent != FenixPlan.AltAgent
				&& FenixPlan.BrowserAgent("Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:146.0) Gecko/20100101 Firefox/146.0") && FenixPlan.BrowserAgent(" mozilla/5.0 Firefox/149.0") && !FenixPlan.BrowserAgent(null)
				&& !FenixPlan.AltAgent.StartsWith("Mozilla"));
			Ok("406: one retry with the other agent, then E186", FenixPlan.RetryAfterCheck(406, 0) && !FenixPlan.RetryAfterCheck(406, 1) && !FenixPlan.RetryAfterCheck(401, 0) && !FenixPlan.RetryAfterCheck(200, 0));
			var tk = FenixPlan.ParseOAuth("{\"access_token\":\"A1\",\"refresh_token\":\"R1\",\"expires_in\":21600,\"scope\":\"profile https://identity.mozilla.com/apps/vpn\"}", 1000);
			Ok("oauth answer", tk.Access == "A1" && tk.Refresh == "R1" && tk.Exp == 22600 && tk.Client == "a2270f727f45f648");
			var tk2 = FenixPlan.ParseOAuth("{\"access_token\":\"A2\"}", 1000, "R1", "5882386c6d801776");
			Ok("refresh answer keeps old refresh token + client, 1 day default", tk2.Refresh == "R1" && tk2.Client == "5882386c6d801776" && tk2.Exp == 87400 && FenixPlan.ParseOAuth("{\"refresh_token\":\"R\"}", 0) == null && FenixPlan.ParseOAuth("x", 0) == null);
			Ok("vpn scope granted", FenixPlan.VpnScope("{\"access_token\":\"a\",\"scope\":\"profile https://identity.mozilla.com/apps/vpn\"}") && FenixPlan.VpnScope("{\"access_token\":\"a\"}")
				&& !FenixPlan.VpnScope("{\"access_token\":\"a\",\"scope\":\"profile\"}") && !FenixPlan.VpnScope("{\"scope\":\"https://identity.mozilla.com/apps/vpnx\"}"));
			Ok("access refresh 2 min early", FenixPlan.AccessDue(1000, 880) && !FenixPlan.AccessDue(1000, 879));
			Ok("refresh rejected = signed out", FenixPlan.RefreshSignedOut(400) && FenixPlan.RefreshSignedOut(401) && FenixPlan.RefreshSignedOut(403) && !FenixPlan.RefreshSignedOut(500) && !FenixPlan.RefreshSignedOut(429) && !FenixPlan.RefreshSignedOut(406));
			Ok("guardian rejected = refresh once", FenixPlan.Rejected(401) && FenixPlan.Rejected(403) && !FenixPlan.Rejected(429) && !FenixPlan.Rejected(200));
			var st0 = FenixPlan.ParseStore(FenixPlan.StoreText(tk));
			Ok("store round trip (tokens + client, no password field)", st0.Access == "A1" && st0.Refresh == "R1" && st0.Client == "a2270f727f45f648" && st0.Exp == 22600 && !FenixPlan.StoreText(tk).Contains("pass") && FenixPlan.ParseStore("old-paid-flow-token") == null);
			Ok("test3 store (no client) refreshes with the desktop client", FenixPlan.ParseStore("{\"access\":\"A\",\"refresh\":\"R\",\"exp\":5}").Client == "5882386c6d801776");
			Ok("status parse", FenixPlan.ParseStatus("{\"subscribed\":false,\"limited_bandwidth\":true,\"maxBytes\":53687091200}") == (false, true, 53687091200L) && FenixPlan.ParseStatus("{\"maxBytes\":null}").MaxBytes == null);
			Ok("quota text", FenixPlan.QuotaText("53687091200", "42949672960") == "40 گیگابایت از 50 گیگابایت مانده (مصرف‌شده 10 گیگابایت)" && FenixPlan.QuotaText("53687091200", "53500000000").StartsWith("49.83 گیگابایت از 50") && FenixPlan.QuotaText(null, null) == null && FenixPlan.QuotaText("53687091200", null) == "سهمیه 50 گیگابایت");
			Ok("406 = E186, no browser page promised", FenixPlan.StatusError(406) == "E186" && FenixPlan.Text("E186").Contains("406") && FenixPlan.CheckText("vpn.mozilla.org").Contains("vpn.mozilla.org") && !FenixPlan.CheckText("x").Contains("مرورگر باز"));
			Ok("sign-in timeout 15 min", FenixPlan.SignInTimeout == TimeSpan.FromMinutes(15) && FenixPlan.SignInTimeoutText == "۱۵ دقیقه");
			Ok("one sign-in button (Google too)", FenixPlan.SignInButton == "ورود با حساب فایرفاکس (یا Google)");
			Ok("old paid flow gone", !File.ReadAllText(Path.Combine(Root(), "src/app/Rah/FenixPlan.cs")).Contains("/api/v2/vpn/login") && !Src(Root(), "src/app/Rah/FenixNet.cs").Contains("/api/v2/vpn/login") && !Src(Root(), "src/app/Rah/FenixNet.cs").Contains("HttpListener"));

			// ---------- Tor control port (stream counter for the post-TUN data check) ----------
			Ok("torrc control port", rc.Contains("ControlPort 127.0.0.1:10881\nCookieAuthentication 1\n") && TorPlan.ControlPort == 10881 && TorPlan.ControlPort != TorPlan.Port);
			Ok("cookie file in DataDirectory", TorPlan.CookieFile(@"C:\d") == Path.Combine(@"C:\d", "control_auth_cookie"));
			var ck = Enumerable.Range(0, 32).Select(i => (byte)(i * 7)).ToArray();
			Ok("auth line hex", TorPlan.AuthLine(ck) == "AUTHENTICATE 00070E151C232A31383F464D545B626970777E858C939AA1A8AFB6BDC4CBD2D9\r\n" && TorPlan.AuthLine(new byte[31]) == null && TorPlan.AuthLine(null) == null);
			Ok("reply ok", TorPlan.ReplyOk("250 OK\r") && !TorPlan.ReplyOk("515 Authentication failed") && !TorPlan.ReplyOk("250-OK") && !TorPlan.ReplyOk(null));
			Ok("stream events: user SUCCEEDED counted", TorPlan.UserStreamSucceeded("650 STREAM 41 SUCCEEDED 12 104.16.123.96:443 SOURCE_ADDR=127.0.0.1:50123 PURPOSE=USER")
				&& TorPlan.UserStreamSucceeded("650 STREAM 7 SUCCEEDED 3 www.cloudflare.com:443"));
			Ok("stream events: dir / other states not counted", !TorPlan.UserStreamSucceeded("650 STREAM 9 SUCCEEDED 3 1.2.3.4:9001 PURPOSE=DIR_FETCH") && !TorPlan.UserStreamSucceeded("650 STREAM 41 NEW 0 104.16.123.96:443 PURPOSE=USER")
				&& !TorPlan.UserStreamSucceeded("650 STREAM 41 CLOSED 12 104.16.123.96:443 REASON=DONE") && !TorPlan.UserStreamSucceeded("650 CIRC 5 BUILT") && !TorPlan.UserStreamSucceeded("250 OK") && !TorPlan.UserStreamSucceeded(null));
			TorControlFake(ck);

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

			// ---------- Tor bridges / WebTunnel plan (TorBridgePlan) ----------
			string fp40 = "0123456789ABCDEF0123456789ABCDEF01234567";
			string wt = "webtunnel [2001:db8::1]:443 " + fp40 + " url=https://cdn.example.com/s3cr3tpath ver=0.0.1";
			Ok("tbp: webtunnel parse", TorBridgePlan.TryParse("Bridge " + wt, out var bwt, out _) && bwt.Transport == "webtunnel" && bwt.Host == "2001:db8::1" && bwt.Port == 443
				&& bwt.Fingerprint == fp40 && bwt.Arg("url") == "https://cdn.example.com/s3cr3tpath" && bwt.Arg("ver") == "0.0.1" && bwt.Line == wt && bwt.Supported);
			Ok("tbp: webtunnel no fingerprint / ver optional", TorBridgePlan.TryParse("webtunnel 192.0.2.3:1 url=https://x.example/abc", out var bwt2, out _) && bwt2.Fingerprint == null && bwt2.Arg("ver") == null);
			Ok("tbp: webtunnel rejects http/missing url/bad ver", !TorBridgePlan.TryParse("webtunnel 192.0.2.3:443 " + fp40 + " url=http://x.example/a ver=0.0.1", out _, out var wUrl) && wUrl == "url"
				&& !TorBridgePlan.TryParse("webtunnel 192.0.2.3:443 " + fp40 + " ver=0.0.1", out _, out var wUrl2) && wUrl2 == "url"
				&& !TorBridgePlan.TryParse("webtunnel 192.0.2.3:443 " + fp40 + " url=https://x.example/a ver=1", out _, out var wVer) && wVer == "ver"
				&& !TorBridgePlan.TryParse("webtunnel 192.0.2.3:443 " + fp40 + " url=https://user@x.example/a", out _, out var wUi) && wUi == "url");
			string cert = "bjRaMrr1BRiAW8IE9U5z27fQaYgOhX1UCmOpg2pFpoMvo6ZgQMzLsaTzzQNTlm7hNcb+Sg";
			Ok("tbp: obfs4 parse + normalized fingerprint case", TorBridgePlan.TryParse("obfs4 37.218.245.14:38224 " + fp40.ToLowerInvariant() + " cert=" + cert + " iat-mode=1", out var bob, out _)
				&& bob.Fingerprint == fp40 && bob.Line == "obfs4 37.218.245.14:38224 " + fp40 + " cert=" + cert + " iat-mode=1");
			Ok("tbp: obfs4 rejects missing/short cert, bad iat-mode, short fingerprint", !TorBridgePlan.TryParse("obfs4 1.2.3.4:443 " + fp40 + " iat-mode=0", out _, out var wCert) && wCert == "cert"
				&& !TorBridgePlan.TryParse("obfs4 1.2.3.4:443 " + fp40 + " cert=AAAA iat-mode=0", out _, out var wCert2) && wCert2 == "cert"
				&& !TorBridgePlan.TryParse("obfs4 1.2.3.4:443 " + fp40 + " cert=" + cert + " iat-mode=9", out _, out var wIat) && wIat == "iat-mode"
				&& !TorBridgePlan.TryParse("obfs4 1.2.3.4:443 ABCDEF cert=" + cert, out _, out var wFp) && wFp == "fingerprint");
			var sfLine = TorPlan.Bridges("snowflake", "")[0];
			Ok("tbp: built-in snowflake/meek/obfs4 lines all validate", TorPlan.Bridges("snowflake", "").Concat(TorPlan.Bridges("meek", "")).Concat(TorPlan.Bridges("obfs4", ""))
				.All(l => TorBridgePlan.TryParse(l, out var bb, out _) && bb.Supported && bb.Line == l));
			Ok("tbp: snowflake fingerprint mismatch / bad ice rejected", !TorBridgePlan.TryParse(sfLine.Replace("fingerprint=2B28", "fingerprint=3B28"), out _, out var wSf) && wSf == "fingerprint"
				&& !TorBridgePlan.TryParse("snowflake 192.0.2.3:80 " + fp40 + " url=https://broker.example/ ice=http://x:3478", out _, out var wIce) && wIce == "ice");
			Ok("tbp: meek alias normalized, front validated", TorBridgePlan.TryParse("meek 192.0.2.20:80 url=https://1603026938.rsc.cdn77.org front=www.phpmyadmin.net", out var bmk, out _)
				&& bmk.Transport == "meek_lite" && bmk.Line.StartsWith("meek_lite 192.0.2.20:80")
				&& !TorBridgePlan.TryParse("meek_lite 192.0.2.20:80 url=https://a.example front=nodot", out _, out var wFront) && wFront == "front");
			Ok("tbp: vanilla + address strictness", TorBridgePlan.TryParse("5.6.7.8:9001 " + fp40, out var bvn, out _) && bvn.Transport == "vanilla" && bvn.Line == "5.6.7.8:9001 " + fp40
				&& !TorBridgePlan.TryParse("example.com:9001 " + fp40, out _, out var wHost) && wHost == "transport"
				&& !TorBridgePlan.TryParse("obfs4 01.2.3.4:443 " + fp40 + " cert=" + cert, out _, out var wLz) && wLz == "address"
				&& !TorBridgePlan.TryParse("obfs4 999.1.1.1:443 " + fp40 + " cert=" + cert, out _, out var wIp) && wIp == "address"
				&& !TorBridgePlan.TryParse("obfs4 1.2.3.4:0 " + fp40 + " cert=" + cert, out _, out var wPort) && wPort == "port"
				&& !TorBridgePlan.TryParse("webtunnel 2001:db8::1:443 " + fp40 + " url=https://x.example/a", out _, out var wV6) && wV6 == "address");
			Ok("tbp: arg strictness (dup key, bare token, empty value)", !TorBridgePlan.TryParse("webtunnel 192.0.2.3:443 url=https://x.example/a url=https://y.example/b", out _, out var wDup) && wDup == "arg"
				&& !TorBridgePlan.TryParse("webtunnel 192.0.2.3:443 url=https://x.example/a junk", out _, out var wBare) && wBare == "arg"
				&& !TorBridgePlan.TryParse("webtunnel 192.0.2.3:443 url=", out _, out var wEmpty) && wEmpty == "arg"
				&& !TorBridgePlan.TryParse("bogus 1.2.3.4:443 " + fp40, out _, out var wTr) && wTr == "transport");
			var rep = TorBridgePlan.ParseAll("# c\r\nBridge " + wt + "\n\n" + wt + "\nobfs4 1.2.3.4:443 ABCDEF cert=x\n5.6.7.8:9001 " + fp40 + "\n");
			Ok("tbp: ParseAll dedupe/reject report (no raw line in reasons)", rep.Bridges.Count == 2 && rep.Duplicates == 1 && rep.Rejected == 1
				&& rep.Reasons.SequenceEqual(new[] { "fingerprint" }) && TorBridgePlan.ParseAll(null).Bridges.Count == 0);
			Ok("tbp: preference incl webtunnel first", TorBridgePlan.Preference.SequenceEqual(new[] { "webtunnel", "snowflake", "obfs4", "meek_lite", "vanilla" })
				&& TorBridgePlan.Rank("webtunnel") == 0 && TorBridgePlan.Rank("meek") == 3 && TorBridgePlan.Rank("bogus") == 5);
			Ok("tbp: sorted/best/order/next fallback chain", TorBridgePlan.Sorted(rep.Bridges).Select(b => b.Transport).SequenceEqual(new[] { "webtunnel", "vanilla" })
				&& TorBridgePlan.BestTransport(rep.Bridges) == "webtunnel" && TorBridgePlan.BestTransport(new List<TorBridgePlan.Bridge>()) == null
				&& TorBridgePlan.OrderFrom("obfs4").SequenceEqual(new[] { "obfs4", "meek_lite", "vanilla", "webtunnel", "snowflake" })
				&& TorBridgePlan.OrderFrom("manual").SequenceEqual(TorBridgePlan.Preference)
				&& TorBridgePlan.NextAfter("snowflake", new[] { "snowflake", "obfs4" }) == "meek_lite"
				&& TorBridgePlan.NextAfter("snowflake", TorBridgePlan.Preference) == null);
			// Moat request plan
			var rq = TorBridgePlan.SettingsRequest("IR", new[] { "obfs4", "webtunnel", "obfs4", "bogus" });
			Ok("tbp: moat settings request", rq.Method == "POST" && rq.Url == "https://bridges.torproject.org/moat/circumvention/settings"
				&& rq.Type == "application/vnd.api+json" && rq.Body == "{\"country\":\"ir\",\"transports\":[\"webtunnel\",\"obfs4\"]}", rq.Body);
			Ok("tbp: moat defaults/builtin/map + bad country omitted + default transports",
				TorBridgePlan.DefaultsRequest("ir").Url == "https://bridges.torproject.org/moat/circumvention/defaults"
				&& TorBridgePlan.DefaultsRequest("iran!").Body == "{\"transports\":[\"webtunnel\",\"snowflake\",\"obfs4\",\"meek_lite\"]}"
				&& TorBridgePlan.BuiltinRequest() is var rb && rb.Method == "GET" && rb.Url == "https://bridges.torproject.org/moat/circumvention/builtin" && rb.Body == null
				&& TorBridgePlan.MapRequest().Url == "https://bridges.torproject.org/moat/circumvention/map"
				&& TorBridgePlan.Country(" IR ") == "ir" && TorBridgePlan.Country("i1") == null && TorBridgePlan.Country(null) == null);
			Ok("tbp: bridges page + bot + status error", TorBridgePlan.BridgesPageUrl("webtunnel") == "https://bridges.torproject.org/bridges/?transport=webtunnel"
				&& TorBridgePlan.BridgesPageUrl("bogus") == "https://bridges.torproject.org/bridges/?transport=webtunnel"
				&& TorBridgePlan.GetBridgesBot == "@GetBridgesBot"
				&& TorBridgePlan.StatusError(200) == null && TorBridgePlan.StatusError(429) == "E174" && TorBridgePlan.StatusError(0) == "E174");
			string settingsJson = "{\"settings\":[{\"bridges\":{\"type\":\"obfs4\",\"source\":\"bridgedb\",\"bridge_strings\":[\"obfs4 37.218.245.14:38224 " + fp40 + " cert=" + cert + " iat-mode=0\",\"junk line\"]}},"
				+ "{\"bridges\":{\"type\":\"webtunnel\",\"source\":\"bridgedb\",\"bridge_strings\":[\"" + wt + "\"]}}],\"country\":\"ir\"}";
			var fromMoat = TorBridgePlan.ParseSettings(settingsJson);
			Ok("tbp: parse moat settings (validated, webtunnel first, junk dropped)", fromMoat.Count == 2 && fromMoat[0].Transport == "webtunnel" && fromMoat[1].Transport == "obfs4"
				&& TorBridgePlan.ParseSettings("not json").Count == 0 && TorBridgePlan.ParseSettings(null).Count == 0 && TorBridgePlan.ParseSettings("{}").Count == 0);
			Ok("tbp: moat errors extracted", TorBridgePlan.SettingsErrors("{\"errors\":[{\"code\":404,\"detail\":\"no bridges\"},{\"code\":500}]}").SequenceEqual(new[] { "404: no bridges", "500" })
				&& TorBridgePlan.SettingsErrors(settingsJson).Count == 0);
			string builtinJson = "{\"obfs4\":[\"obfs4 37.218.245.14:38224 " + fp40 + " cert=" + cert + " iat-mode=0\"],\"meek_azure\":[\"meek_lite 192.0.2.20:80 url=https://1603026938.rsc.cdn77.org front=www.phpmyadmin.net\"],\"snowflake\":[\"" + sfLine + "\"]}";
			Ok("tbp: parse builtin (preference order)", TorBridgePlan.ParseBuiltin(builtinJson).Select(b => b.Transport).SequenceEqual(new[] { "snowflake", "obfs4", "meek_lite" })
				&& TorBridgePlan.ParseBuiltin("[]").Count == 0);
			// torrc lines
			var mixed = TorBridgePlan.ParseAll(wt + "\n" + sfLine + "\nobfs4 37.218.245.14:38224 " + fp40 + " cert=" + cert + " iat-mode=0\n5.6.7.8:9001 " + fp40 + "\nobfs3 9.9.9.9:443 " + fp40).Bridges;
			string tlines = TorBridgePlan.TorrcLines(mixed);
			Ok("tbp: torrc lines (plugin grouping, snowflake apart, obfs3 excluded)", tlines.StartsWith("UseBridges 1\n")
				&& tlines.Contains("ClientTransportPlugin webtunnel,obfs4 exec pluggable_transports\\lyrebird.exe\n")
				&& tlines.Contains("ClientTransportPlugin snowflake exec pluggable_transports\\lyrebird.exe\n")
				&& tlines.Split('\n').Count(l => l.StartsWith("Bridge ")) == 4 && !tlines.Contains("obfs3")
				&& tlines.IndexOf("Bridge webtunnel") < tlines.IndexOf("Bridge snowflake") && tlines.IndexOf("Bridge snowflake") < tlines.IndexOf("Bridge obfs4")
				&& !tlines.Contains('"'), tlines.Replace("\n", " | "));
			Ok("tbp: torrc empty/unsupported-only + unsupported list", TorBridgePlan.TorrcLines(new List<TorBridgePlan.Bridge>()) == ""
				&& TorBridgePlan.TorrcLines(TorBridgePlan.ParseAll("obfs3 9.9.9.9:443 " + fp40).Bridges) == ""
				&& TorBridgePlan.Unsupported(mixed).Select(b => b.Transport).SequenceEqual(new[] { "obfs3" }));
			Ok("tbp: torrc vanilla needs no plugin", TorBridgePlan.TorrcLines(TorBridgePlan.ParseAll("5.6.7.8:9001 " + fp40).Bridges)
				== "UseBridges 1\nBridge 5.6.7.8:9001 " + fp40 + "\n");
			// error codes + Persian logs (secrets never logged)
			Ok("tbp: E173/E174 constants + texts", TorBridgePlan.InvalidBridge == "E173" && TorBridgePlan.BridgeFetch == "E174"
				&& TorBridgePlan.Text("E173").Contains("نامعتبر") && TorBridgePlan.Text("E174").Contains("BridgeDB"));
			Ok("tbp: describe redacts webtunnel secret path + cert", TorBridgePlan.Describe(bwt) == "webtunnel cdn.example.com"
				&& !TorBridgePlan.UsingLog(bwt).Contains("s3cr3tpath") && TorBridgePlan.UsingLog(bwt) == "Tor: استفاده از پل webtunnel cdn.example.com"
				&& TorBridgePlan.Describe(bob) == "obfs4 37.218.245.14:38224" && !TorBridgePlan.Describe(bob).Contains(cert)
				&& TorBridgePlan.Describe(bvn).Contains("پل ساده") && TorBridgePlan.Describe(null).Contains("نامشخص"));
			Ok("tbp: Persian fetch/fallback logs", TorBridgePlan.FetchLog("ir") == "Tor: درخواست پل تازه از BridgeDB (کشور: IR)…"
				&& TorBridgePlan.FetchLog(null) == "Tor: درخواست پل تازه از BridgeDB…"
				&& TorBridgePlan.FetchedLog(3).Contains("3 پل تازه") && TorBridgePlan.InvalidLog(2).Contains("[E173]")
				&& TorBridgePlan.FetchFailedLog(503).Contains("HTTP 503") && TorBridgePlan.FetchFailedLog(503).Contains("[E174]")
				&& TorBridgePlan.FetchFailedLog(0).Contains("شبکه") && TorBridgePlan.FallbackLog("webtunnel", "snowflake").Contains("تلاش با snowflake"));
			Ok("tbp: json escape", TorBridgePlan.JsonStr("a\"b\\c\nd") == "\"a\\\"b\\\\c\\u000ad\"");

			// انتخاب کشور موزیلا: پیشنهاد موزیلا / سریع‌ترین / کشور
			Ok("fenix country normalize", FenixPlan.NormalizeCountry("") == "mozilla" && FenixPlan.NormalizeCountry("FASTEST") == "fastest"
				&& FenixPlan.NormalizeCountry(" de ") == "DE" && FenixPlan.NormalizeCountry("x1") == "mozilla" && FenixPlan.NormalizeCountry(null) == "mozilla");
			Ok("fenix countries distinct in mozilla order", FenixPlan.Countries(sv).Select(c => c.Cc).SequenceEqual(new[] { "ZA", "DE" }) && FenixPlan.Countries(null).Count == 0);
			Ok("fenix pick mozilla/fastest/country", FenixPlan.Pick(sv, "mozilla").Cc == "ZA" && FenixPlan.Pick(sv, "DE").Cc == "DE"
				&& FenixPlan.Pick(sv, "fastest", new Dictionary<string, int> { ["faor73.m1.fastly-masque.net"] = 300, ["fra1.m1.fastly-masque.net"] = 90 }).Cc == "DE"
				&& FenixPlan.Pick(sv, "fastest").Cc == "ZA" && FenixPlan.Pick(sv, "fastest", new Dictionary<string, int>()).Cc == "ZA");
			// axis2: live-list shape — REC recommended + CatchAll Anycast US duplicate before real US
			string liveRec = "{\"data\":[" +
				"{\"code\":\"ZA\",\"name\":\"South Africa\",\"locked\":false,\"cities\":[{\"servers\":[{\"hostname\":\"faor73.m1.fastly-masque.net\",\"port\":2499}]}]}," +
				"{\"code\":\"US\",\"name\":\"CatchAll Anycast\",\"locked\":false,\"cities\":[{\"servers\":[{\"hostname\":\"p.m1.fastly-masque.net\",\"port\":2499}]}]}," +
				"{\"code\":\"REC\",\"name\":\"Recomended Location\",\"locked\":false,\"cities\":[{\"servers\":[{\"hostname\":\"p.m1.fastly-masque.net\",\"port\":2499}]}]}," +
				"{\"code\":\"US\",\"name\":\"United States\",\"locked\":false,\"cities\":[{\"servers\":[{\"hostname\":\"us.m1.fastly-masque.net\",\"port\":2499}]}]}]}";
			var lvRec = FenixPlan.ParseServers(liveRec);
			Ok("axis2 fenix mozilla pick is REC, US pick is real US, countries omit REC",
				FenixPlan.Pick(lvRec, "mozilla").Cc == "REC" && FenixPlan.Pick(lvRec, "fastest").Cc == "REC"
				&& FenixPlan.Pick(lvRec, "US").Host == "us.m1.fastly-masque.net"
				&& FenixPlan.Pick(lvRec, "NL").Cc == "REC"
				&& FenixPlan.Countries(lvRec).Select(c => c.Cc).SequenceEqual(new[] { "ZA", "US" }));
			Ok("fenix country titles", FenixPlan.CountryTitle("mozilla") == "پیشنهاد موزیلا" && FenixPlan.CountryTitle("fastest") == "سریع‌ترین" && FenixPlan.CountryTitle("DE", "Germany") == "Germany (DE)");
			// چند حساب موزیلا + سهمیهٔ هر حساب
			var acc = new FenixPlan.Accounts();
			var a1 = FenixPlan.Upsert(acc, "a@example.com", tk); a1.QuotaLimit = 53687091200L; a1.QuotaRemaining = 42949672960L; a1.QuotaAt = 123;
			var a2 = FenixPlan.Upsert(acc, "b@example.com", tk2);
			Ok("fenix accounts add + active switches to newest", acc.List.Count == 2 && acc.Active.Label == "b@example.com" && a1.Id != a2.Id);
			FenixPlan.Upsert(acc, "a@example.com", tk2);
			Ok("fenix accounts same label replaces tokens, no duplicate", acc.List.Count == 2 && acc.Active.Label == "a@example.com");
			var acc2 = FenixPlan.ParseAccounts(FenixPlan.AccountsText(acc));
			Ok("fenix accounts store round trip with quotas", acc2.List.Count == 2 && acc2.Active.Label == "a@example.com"
				&& acc2.List[0].QuotaLine == "40 گیگابایت از 50 گیگابایت مانده (مصرف‌شده 10 گیگابایت)" && acc2.List[1].QuotaLine == "سهمیه خوانده نشده"
				&& !FenixPlan.AccountsText(acc).Contains("password"));
			Ok("fenix accounts legacy single-account migration", FenixPlan.ParseAccounts(FenixPlan.StoreText(tk)) is var lg && lg.List.Count == 1 && lg.Active.Tok.Access == "A1" && lg.Active.Label == "حساب 1");
			Ok("fenix accounts remove active -> next active", FenixPlan.Remove(acc2, acc2.ActiveId) && acc2.List.Count == 1 && acc2.Active.Label == "b@example.com" && acc2.ActiveId == acc2.List[0].Id && !FenixPlan.Remove(acc2, "nope"));
			Ok("fenix profile email + label", FenixPlan.ProfileEmail("{\"email\":\"x@y.z\"}") == "x@y.z" && FenixPlan.ProfileEmail("{}") == null
				&& FenixPlan.AccountLabel("x@y.z", 0) == "x@y.z" && FenixPlan.AccountLabel(null, 1) == "حساب 2" && FenixPlan.ProfileUrl == "https://profile.accounts.firefox.com/v1/profile");

			// ---------- wiring (read as text) ----------
			var root = Root();
			string mode = Src(root, "src/app/Rah/Mode.cs"), form = Src(root, "src/app/Rah/MainForm.cs"), eng = Src(root, "src/app/Rah/Engines.cs"),
				err = Src(root, "src/app/Rah/Errors.cs"), wf = Src(root, ".github/workflows/rahvpn.yml"), proj = Src(root, "src/app/RahVPN.csproj"), meth = Src(root, "src/app/Rah/Methods.cs");
			Ok("mode enum", mode.Contains("Hybrid, Free, Tor, Fenix, Ghostunnel, Windscribe, Proton, Veilora, SmartAi, VpnGate, TunnelBear }") && (int)Mode.Veilora == 13 && (int)Mode.SmartAi == 14 && (int)Mode.VpnGate == 15 && (int)Mode.TunnelBear == 16 && !mode.Contains("Ghostunnel, Route64"));
			Ok("mode names (beginner-short)", form.Contains("\"Tor\", \"VPN فایرفاکس\", \"Ghostunnel\", \"Windscribe\", \"Proton VPN\", \"Veilora\", \"کانفیگ رایگان هوشمند\", \"VPN Gate\", \"TunnelBear\" };") && form.Contains("\"خروجی غیرایرانی\", \"خروجی غیرایرانی\"") && form.Contains("(\"خروجی غیرایرانی\", 1)") && !form.Contains("(\"خودکار\", 0)") && !form.Contains("\"route64\""));
			Ok("engines tor", eng.Contains("if (m == Mode.Tor)") && eng.Contains("RunTorAsync(ct)") && eng.Contains("TorPlan.Torrc("));
			Ok("engines tor cwd = engines\\tor (relative PtExec)", eng.Contains("WorkingDirectory = Path.GetDirectoryName(exe)") && eng.Contains("TorPlan.Torrc(window, data, geo, Port,") && eng.Contains("Path.Combine(Path.GetDirectoryName(torExe), TorPlan.PtExec)"));
			// Tor stability wiring: rotating bridge window + stall/trace rotation + guard-state delete + soft E301 + domainProxy + 55 s post-TUN
			string tunCheck = Src(root, "src/app/Rah/TunCheck.cs"), tunGate = Src(root, "src/app/Rah/TunGate.cs"), tctl = Src(root, "src/app/Rah/TorControl.cs");
			Ok("engines tor stall rotation wired", eng.Contains("TorPlan.AttemptBridges(bridges, attempt)")
				&& eng.Contains("if (TorPlan.StallDue(attemptSw.Elapsed.TotalSeconds, attemptSw.Elapsed.TotalSeconds - lastProgressAt, Math.Max(0, pct), sw.Elapsed.TotalSeconds)) { rotate = true; break; }")
				&& !eng.Contains("false && TorPlan.StallDue") && eng.Contains("TorPlan.TraceFailAction(++traceFails)")
				&& eng.Contains("TorPlan.TraceAction.Newnym") && eng.Contains("TorPlan.TraceAction.Rotate")
				&& eng.Contains("TorPlan.RotateLog(last, attempt)") && eng.Contains("foreach (var f in TorPlan.GuardStateFiles) try { File.Delete(Path.Combine(data, f)); }")
				&& eng.Contains("sw.Elapsed.TotalSeconds < TorPlan.DeadlineSec") && !eng.Contains("TorPlan.Torrc(bridges,"));
			Ok("engines tor soft E301 before restart", eng.Contains("if (attempt == 0 && a.Tor)")
				&& eng.Contains("a.SoftTorRecoverAsync(CancellationToken.None)") && eng.Contains("ترمیم نرم (NEWNYM) جواب داد")
				&& eng.Contains("!await torCtl.NewnymAsync(ct)") && eng.Contains("await ctl.NewnymAsync(ct)")
				&& tctl.Contains("SignalAsync(TorPlan.NewnymLine, ct)") && tctl.Contains("SignalAsync(TorPlan.ClearDnsLine, ct)"));
			Ok("engines tor domainProxy fake-IP DNS + targets + 55 s floor", eng.Contains("domainProxy: c.Tor || c.Fenix || c.Ghost || c.GhostBranch")
				&& eng.Contains("TunProbe.TargetsFor(c.Tor || c.Fenix || c.Ghost || c.GhostBranch)")
				&& eng.Contains("if (c.Tor || c.Fenix || c.Ghost || c.GhostBranch) Directory.CreateDirectory(Path.Combine(Paths.Root, \"id\")); // sing-box cache_file")
				&& eng.Contains("PostTun.FloorMs(c.Psiphon, c.Hybrid || (c.Outline && !c.Psiphon), c.Tor)")
				&& tunCheck.Contains("p == TunPath.Tor ? 55") && tunGate.Contains("TorFloorMs = 55000") && tunGate.Contains("tor ? TorFloorMs"));
			Ok("engines ghost REALITY direct: intermediates still race for the API; tunnel built direct, API-only intermediate dropped after the build",
				eng.Contains("int gup = ghostUplinkPort;") && eng.Contains("if (gup > 0)\n") && !eng.Contains("if (gup > 0 || ghostDirect)") && eng.Contains("await GhostNet.ConnectAsync(gup, FreeLog, ct, Port, CountryOverride)")
				&& eng.Contains("else if (GhostPlan.KeepUplinkAfterBuild(Methods.GhostTransport))") && eng.Contains("await GhostNet.ConnectAsync(winner?.Port ?? 0, FreeLog, ct, Port, CountryOverride);\n\t\t\t// REALITY-direct: the intermediate was needed for the API only; the tunnel no longer depends on it\n\t\t\tapiOnly?.Dispose();")
				&& eng.Contains("if (!ghostDirect || ct.IsCancellationRequested) { Why = Err.Note(Err.GhostApiDown, \"هیچ واسطی برای رسیدن به Ghostunnel وصل نشد\"); return false; }")
				&& !eng.Contains("Ghostunnel: REALITY مستقیم، بدون واسط ("));
			Ok("engines tor pt failure fast", eng.Contains("TorPlan.PtFailed(ln)") && eng.Contains("if (ptErr != null)"));
			Ok("workflow tor live bootstrap", wf.Contains("./tools/torlive.ps1") && Src(root, "tools/torlive.ps1").Contains("-WorkingDirectory $tordir"));
			Ok("engines fenix", eng.Contains("if (m == Mode.Fenix)") && eng.Contains("RunFenixAsync(ct)") && eng.Contains("FenixPlan.XrayConfig("));
			Ok("udp off", eng.Contains("&& !Tor && !Fenix"));
			Ok("errors", err.Contains("TorNoBridge       = \"E170\"") && err.Contains("FenixRegion       = FenixPlan.Region"));
			Ok("methods keys", meth.Contains("case TorPlan.TransportKey:") && meth.Contains("case TorPlan.BridgesKey:") && meth.Contains("case FenixPlan.CountryKey:"));
			Ok("warning shown", form.Contains("FenixPlan.SignInWarning"));
			string fnet = Src(root, "src/app/Rah/FenixNet.cs"), fforms = Src(root, "src/app/Rah/FenixForms.cs");
			Ok("sign-in: browser + code dialog, no password in the app", form.Contains("FenixNet.SignInAsync((state, deadline, reopen) => Task.FromResult(FenixCodeForm.Wait(this, state, deadline, reopen))")
				&& !form.Contains("AskLogin") && !fforms.Contains("UseSystemPasswordChar") && !fnet.Contains("/account/login") && !fnet.Contains("string password")
				&& form.Contains("fxLogin = new Button { Text = FenixPlan.SignInButton,") && form.Contains(": FenixPlan.SignInButton;") && eng.Contains("FenixPlan.SignInButton"));
			Ok("sign-in: pkce oauth steps", fnet.Contains("string state = FenixPlan.State(), verifier = FenixPlan.Verifier();") && fnet.Contains("FenixPlan.AuthUrl(state, FenixPlan.Challenge(verifier))")
				&& fnet.Contains("await waitCode(state, deadline, Open);") && fnet.Contains("SendAsync(HttpMethod.Post, FenixPlan.TokenUrl, FenixPlan.CodeBody(code, verifier), null, t)")
				&& fnet.Contains("if (!FenixPlan.VpnScope(b))") && fnet.Contains("FenixPlan.Fpn + \"/activate\", null, tok.Access") && fnet.Contains("FenixPlan.Fpn + \"/token\""));
			Ok("sign-in: browser opened once, re-open only by the user", System.Text.RegularExpressions.Regex.Matches(fnet, @"Process\.Start").Count == 1 && System.Text.RegularExpressions.Regex.Matches(fnet, @"\bOpen\(\)").Count == 2
				&& fforms.Contains("again.Click += (s, e) => note.Text = reopen()") && System.Text.RegularExpressions.Regex.Matches(fforms, @"reopen\(\)").Count == 1);
			Ok("code dialog: clipboard watch (not pasted), paste box (pasted), deadline", fforms.Contains("Try(clip, false);") && fforms.Contains("box.TextChanged += (s, e) => Try(box.Text, true);")
				&& fforms.Contains("FenixPlan.ParseRedirect(text, state, pasted)") && fforms.Contains("if (rest <= TimeSpan.Zero) { DialogResult = DialogResult.Cancel; Close(); return; }") && fforms.Contains("Continue with Google")
				&& !System.Text.RegularExpressions.Regex.IsMatch(fforms, @"Log\(|Report\("));
			Ok("sign-in: 15 min, Persian log at each step", fnet.Contains("cts.CancelAfter(FenixPlan.SignInTimeout);") && fnet.Contains("var deadline = DateTime.UtcNow + FenixPlan.SignInTimeout;") && fnet.Contains("صفحهٔ ورود موزیلا در مرورگر باز شد")
				&& fnet.Contains("کد ورود از صفحهٔ موزیلا دریافت شد") && fnet.Contains("توکن OAuth (دسترسی VPN) دریافت") && fnet.Contains("سهمیهٔ رایگان فعال است") && !System.Text.RegularExpressions.Regex.IsMatch(fnet, "(?<!۱)۵ دقیقه") && !System.Text.RegularExpressions.Regex.IsMatch(form, "(?<!۱)۵ دقیقه مهلت"));
			Ok("sign-in: only tokens stored (DPAPI), never logged", fnet.Contains("ProtectedData.Protect(Encoding.UTF8.GetBytes(FenixPlan.AccountsText(acc))") && !System.Text.RegularExpressions.Regex.IsMatch(fnet, @"Report\([^;]*\b(code|verifier|state|url|Access|Refresh)\b"));
			Ok("api agent: control-plane identity, 406 retried once with the other agent", fnet.Contains("attempt == 0 ? FenixPlan.ApiAgent : FenixPlan.AltAgent") && fnet.Contains("if (FenixPlan.RetryAfterCheck(st, attempt)) { r.Dispose(); continue; }")
				&& fnet.Contains("if (st == 406) throw new CheckNeeded(u.Host);") && !fnet.Contains("FxaAgent") && !fnet.Contains("api.accounts.firefox.com"));
			Ok("pass: rejected token refreshed once, then E180", fnet.Contains("if (FenixPlan.Rejected(st) && attempt == 0)") && fnet.Contains("(access, code) = await AccessAsync(true, ct, accountId);") && fnet.Contains("if (a != null) RemoveAccount(a.Id);"));
			Ok("refresh: token host + the token's client; 400/401/403 → signed out", fnet.Contains("SendAsync(HttpMethod.Post, FenixPlan.TokenUrl, FenixPlan.RefreshBody(s.Refresh, s.Client), null, ct)") && fnet.Contains("FenixPlan.ParseOAuth(b, Now, s.Refresh, s.Client)")
				&& fnet.Contains("if (FenixPlan.RefreshSignedOut(st)) { RemoveAccount(a.Id); return (null, FenixPlan.LoginNeeded); }"));
			Ok("406 → E186, never a browser page", fnet.Contains("static string CheckError(string host) => Err.Note(FenixPlan.BrowserCheck, FenixPlan.CheckText(host));") && fnet.Contains("catch (CheckNeeded) { return (null, FenixPlan.BrowserCheck); }")
				&& err.Contains("FenixCheck        = FenixPlan.BrowserCheck") && !fnet.Contains("AccountsUrl"));
			Ok("renew loop never opens a browser", eng.Contains("await FenixNet.PassAsync(ct); // background") && !eng.Contains("PassAsync(ct, "));
			Ok("version", proj.Contains("<Version>0.13.0</Version>") && wf.Contains("'0.13.0*'") && wf.Contains("main.version=0.13.0"));
			Ok("workflow tor pinned", wf.Contains("tor-expert-bundle-windows-x86_64-16.0.4.tar.gz") && wf.Contains("a604c095282582fb7a466a47c945715f0ea148cbe8bbfe71a070970c702dbbd9"));
			Ok("workflow runs test", wf.Contains("tools/fenixtortest"));
			// Hark item1: xray.exe comes from the BPB-Warp-Scanner v1.1.1 release zip (core/xray.exe + core/LICENSE), zip and exe both pinned
			Ok("workflow xray from BPB-Warp-Scanner release, pinned, core/ paths", wf.Contains("https://github.com/bia-pain-bache/BPB-Warp-Scanner/releases/download/v1.1.1/BPB-Warp-Scanner-windows-amd64.zip")
				&& wf.Contains("Pin xr.zip 7425ebe0dece83c99175bc6a27b3a9b6a1ed4b46568843f11decb7f9f1dbceda")
				&& wf.Contains("Pin engines/xray.exe 529cdb840a27ffbc3194a55706b08dbe3ada88b70fa7d10b82be7cce247d6712")
				&& wf.Contains("Copy-Item xr/core/xray.exe engines/xray.exe") && wf.Contains("Copy-Item xr/core/LICENSE engines/xray.LICENSE-MPL-2.0.txt")
				&& !wf.Contains("bia-pain-bache/Xray-core/releases"));
			// Hark item15: cfgtest fenix / fenix-only / fenix-kill (domainProxy fake-IP, TCP-only, kill switch) each sing-box-checked in CI
			string cfg = Src(root, "tools/cfgtest/P.cs");
			Ok("workflow fenix sing-box check (plain/only/kill)", wf.Contains("-- fenix > sb-fenix.json") && wf.Contains("-- fenix-only > sb-fenix-only.json") && wf.Contains("-- fenix-kill > sb-fenix-kill.json")
				&& wf.Contains("check -c sb-fenix.json") && wf.Contains("check -c sb-fenix-only.json") && wf.Contains("check -c sb-fenix-kill.json")
				&& System.Text.RegularExpressions.Regex.Matches(cfg, "domainProxy: true").Count == 3
				&& System.Text.RegularExpressions.Regex.Matches(cfg, "killSwitch: true").Count == 1
				&& cfg.Contains("Build(10884, true"));


			// 0.13.0-test5: Ghostunnel via intermediate
			Ok("signup urls per provider", WgConfig.SignupUrl(WgConfig.Source.TunnelBear).Contains("tunnelbear.com") && WgConfig.SignupUrl(WgConfig.Source.Windscribe).Contains("windscribe.com") && WgConfig.SignupSteps(WgConfig.Source.TunnelBear).Contains("TunnelBear"));
			Ok("ghost errors", GhostPlan.StatusError(422, "data_limit") == GhostPlan.Quota && GhostPlan.StatusError(401, "invalid_credentials") == GhostPlan.LoginNeeded
				&& GhostPlan.StatusError(422, "device_limit") == GhostPlan.DeviceLimit && GhostPlan.StatusError(401, "two_factor_required") == GhostPlan.TwoFactor);
			var gservers = GhostPlan.ParseServers("{\"data\":[{\"id\":3,\"name\":\"Singapore 1\",\"country\":{\"code\":\"SG\"},\"city\":\"Singapore\",\"allowed\":true,\"available\":true,\"load\":25,\"transports\":[{\"protocol\":\"wireguard\",\"host\":\"203.0.113.5\",\"port\":51820},{\"protocol\":\"reality\",\"host\":\"203.0.113.5\",\"port\":443}]},{\"id\":4,\"name\":\"Sydney 1\",\"country\":{\"code\":\"AU\"},\"allowed\":true,\"available\":true,\"load\":5,\"transports\":[{\"protocol\":\"reality\",\"host\":\"203.0.113.6\",\"port\":443}]},{\"id\":5,\"name\":\"Premium\",\"country\":{\"code\":\"SG\"},\"allowed\":false,\"available\":true,\"load\":1,\"transports\":[{\"protocol\":\"reality\",\"host\":\"x\",\"port\":443}]}]}");
			var (gsrv, gtr) = GhostPlan.Pick(gservers, "");
			// batch 1 (Android parity e2ec35d): nothing measured → nearest region before load (SG beats the less-loaded Sydney)
			Ok("ghost pick reality first; auto unmeasured = nearest region, then load", gservers.Count == 2 && gsrv.Id == 3 && gtr == "reality" && GhostPlan.Pick(gservers, "SG").Srv.Id == 3 && GhostPlan.Pick(gservers, "AU").Srv.Id == 4);
			Ok("ghost bodies", GhostPlan.AuthBody("a@b.c", "p\"x").Contains("\\\"") && GhostPlan.DeviceBody("0.13.0").Contains("\"platform\":\"windows\"")
				&& GhostPlan.TunnelBody(3, "reality", null) == "{\"server_id\":3,\"transport\":\"reality\",\"name\":\"RahVPN\"}"
				&& GhostPlan.TunnelBody(3, "wireguard", "PK=").Contains("\"public_key\":\"PK=\""));
			var gtun = "{\"uuid\":\"u1\",\"transport\":\"reality\",\"server\":{\"name\":\"Singapore 1\"},\"config\":{\"protocol\":\"vless\",\"address\":\"203.0.113.5\",\"port\":443,\"id\":\"6ba7b810-9dad-11d1-80b4-00c04fd430c8\",\"flow\":\"xtls-rprx-vision\",\"reality\":{\"serverName\":\"www.microsoft.com\",\"publicKey\":\"Hy3\",\"shortId\":\"a1b2\",\"fingerprint\":\"chrome\"}}}";
			var gout = GhostPlan.RealityOutbound(gtun);
			Ok("ghost reality outbound", gout != null && gout.Contains("\"protocol\":\"vless\"") && gout.Contains("www.microsoft.com") && gout.Contains("\"shortId\":\"a1b2\""));
			var gcfg = GhostPlan.XrayConfig(gout, 10886);
			Ok("ghost xray chained via uplink", gcfg.Contains("\"proxySettings\":{\"tag\":\"uplink\"") && gcfg.Contains("\"port\": 10886") && gcfg.Contains("\"port\": " + GhostPlan.Port));
			Ok("REPRO test7 Ghost TUN 0/6: xray resolves Ghost server via DoH IP literal after TUN hijacks system DNS", gcfg.Contains("\"dns\": { \"servers\": [ \"https://1.1.1.1/dns-query\" ]"));
			var gwg = "{\"config\":{\"interface\":{\"address\":\"10.200.0.2/32\",\"dns\":[\"10.200.0.1\"]},\"peer\":{\"public_key\":\"PUB=\",\"endpoint\":\"203.0.113.5:51820\",\"allowed_ips\":[\"0.0.0.0/0\"],\"persistent_keepalive\":21}}}";
			Ok("ghost wg outbound", (GhostPlan.WireGuardOutbound(gwg, "PRIV=") ?? "").Contains("\"endpoint\":\"203.0.113.5:51820\""));
			// RFC 7748 test vector
			var gscalar = Convert.FromHexString("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
			var gu = Convert.FromHexString("0900000000000000000000000000000000000000000000000000000000000000");
			Ok("ghost x25519 rfc7748", Convert.ToHexString(GhostPlan.X25519(gscalar, gu)).ToLowerInvariant() == "8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a");
			var (gpriv, gpub) = GhostPlan.NewKeyPair();
			Ok("ghost keypair valid + clamped", GhostPlan.ValidKey(gpriv) && GhostPlan.ValidKey(gpub) && gpriv != gpub);
			Ok("ghost quota text", (GhostPlan.QuotaText("{\"limits\":{\"monthly_data_bytes\":10737418240},\"usage\":{\"data_used_bytes\":5368709120}}") ?? "").Contains("5"));
			// ورود Ghostunnel: شکل‌های واقعی OpenAPI (TokenPair تخت، خطای {code,message}، دستگاه بدون device در پاسخ auth)
			Ok("ghost auth body per openapi", GhostPlan.AuthBody("  User@Example.COM ", "p@ss", " 123456 ") == "{\"email\":\"user@example.com\",\"password\":\"p@ss\",\"otp_code\":\"123456\"}"
				&& GhostPlan.AuthBody("a@b.c", "x") == "{\"email\":\"a@b.c\",\"password\":\"x\"}");
			Ok("ghost tokenpair flat, no device field (KeyNotFound regression)", GhostPlan.ParseTokens("{\"access_token\":\"A\",\"refresh_token\":\"R\"}") is var gt && gt.Access == "A" && gt.Refresh == "R" && gt.Device == null
				&& GhostPlan.ParseTokens("{\"data\":{\"access_token\":\"A2\",\"refresh_token\":\"R2\"}}").Access == "A2");
			Ok("ghost device uuid shapes", GhostPlan.DeviceUuid("{\"access_token\":\"A\",\"refresh_token\":\"R\",\"device\":{\"uuid\":\"u1\"}}") == "u1"
				&& GhostPlan.DeviceUuid("{\"data\":{\"uuid\":\"u2\"}}") == "u2" && GhostPlan.DeviceUuid("{}") == null);
			Ok("ghost error shape + google hint + server message", GhostPlan.ApiCode("{\"code\":\"invalid_credentials\",\"message\":\"account not found\"}") == "invalid_credentials"
				&& GhostPlan.SignInError(401, "{\"code\":\"invalid_credentials\",\"message\":\"account not found\"}").Contains("account not found")
				&& GhostPlan.SignInError(401, "{\"code\":\"invalid_credentials\"}").Contains("Google")
				&& GhostPlan.SignInError(401, "{\"code\":\"two_factor_required\",\"two_factor_required\":true}").Contains("دومرحله‌ای"));
			Ok("ghost optional fields never throw", GhostPlan.ParseServers("{\"data\":[{\"id\":1,\"allowed\":true,\"available\":true,\"transports\":[{\"protocol\":\"reality\"}]}]}").Count == 1
				&& GhostPlan.QuotaText("{}") == null && GhostPlan.ParseTunnel("{}") == null && GhostPlan.RealityOutbound("{}") == null && GhostPlan.WireGuardOutbound("{}", "k") == null);
			Ok("ghost wiring", eng.Contains("if (m == Mode.Ghostunnel)") && eng.Contains("RunGhostAsync(ct)") && eng.Contains("GhostNet.ConnectAsync(winner?.Port ?? 0")
				&& form.Contains("GhostForms.Ask(this)") && meth.Contains("case GhostPlan.CountryKey:") && err.Contains("GhostApiDown      = GhostPlan.ApiDown"));
			string gnet = Src(root, "src/app/Rah/GhostNet.cs");
			Ok("ghost api via uplink socks, tokens dpapi, no password stored", System.Text.RegularExpressions.Regex.Matches(gnet, "servers\\?country=IR.*(apiUp|uplinkPort)\\b").Count == 3 && !gnet.Contains("servers?country=IR\", null, tok.Access, 0, ct)")
				&& gnet.Contains("int apiUp = GhostPlan.ApiUplinkFor(pref, uplinkPort), tunUp = GhostPlan.TunnelUplinkFor(pref, uplinkPort);")
				&& gnet.Contains("RaceApiUplinkAsync(apiUp, log, ct)") && gnet.Contains("apiUp = raceUp;") && gnet.Contains("Task.WhenAny(directTask, uplinkTask)") && !gnet.Contains("TransportUnsupported")
				&& gnet.Contains("CallAsync(\"POST\", \"/v1/tunnels\", GhostPlan.TunnelBody(srv.Id, transport, pub), tok.Access, apiUp, bct)") && gnet.Contains("var cfg = GhostPlan.XrayConfig(outbound, tunUp, port);")
				&& gnet.Contains("var tok = await FreshAsync(apiUp, ct);")
				&& gnet.Contains("ProtectedData.Protect") && !gnet.Contains("Save(password") && gnet.Contains("/v1/tokens/refresh"));
			// پاسخ SOCKS5 واسط: طول نشانی مقصد بر اساس atyp (IPv4=4، نام=طول+نام، IPv6=16) و بعد ۲ بایت پورت خوانده می‌شود
			Ok("ghost socks reply atyp lengths", gnet.Contains("int addr = buf[3] == 1 ? 4 : buf[3] == 4 ? 16 : buf[3] == 3 ? -1 : throw new IOException(\"socks atyp\");")
				&& gnet.Contains("if (addr < 0)") && gnet.Contains("addr = buf[0];") && gnet.Contains("await ReadN(s, buf, addr + 2, t);"));
			Ok("fenix country+accounts wiring", form.Contains("fxCountry.Items.Add(FenixPlan.CountryTitle(FenixPlan.MozillaPick))") && form.Contains("FenixPlan.Countries(servers)")
				&& form.Contains("FenixNet.SwitchAccount(accts[i].Id)") && form.Contains("FenixNet.RefreshQuotasAsync") && form.Contains("FenixNet.RemoveAccount(id)")
				&& eng.Contains("FenixNet.LatenciesAsync(servers, ct)") && eng.Contains("FenixPlan.Pick(servers, fenixPick, lat)")
				&& fnet.Contains("FenixPlan.Upsert(acc, FenixPlan.AccountLabel(email, acc.List.Count), tok)") && fnet.Contains("a.QuotaRemaining = qr")
				&& meth.Contains("FenixCountry = FenixPlan.NormalizeCountry(v)"));
			// axis2: programmatic country-list rebuild must not fire FenixCountryChanged
			// (saved country absent from the list was persisted as "fastest"), saved pick kept
			Ok("axis2 fenix country load keeps saved pick, no handler fire",
				form.Contains("bool wasFx = optLoading; optLoading = true;")
				&& form.Contains("if (cur.Length == 2 && countries.All(c => c.Cc != cur)) fxCountry.Items.Add(FenixPlan.CountryTitle(cur));")
				&& !form.Contains("Math.Max(0, 2 + FenixPlan.Countries(servers).FindIndex"));
			// سهمیهٔ فایرفاکس کهنه نمی‌ماند: بعد از اتصال و بعد از قطع (اگر دست‌کم ۶۰ ثانیه از خواندن گذشته) تازه خوانده می‌شود؛ دکمه همیشه همهٔ حساب‌ها را می‌خواند
			Ok("fenix quota refresh due: never read or 60s old", FenixPlan.QuotaRefreshDue(0, 1000) && FenixPlan.QuotaRefreshDue(940, 1000)
				&& !FenixPlan.QuotaRefreshDue(941, 1000) && !FenixPlan.QuotaRefreshDue(1000, 1000));
			Ok("fenix quota refresh on connect + disconnect + button", System.Text.RegularExpressions.Regex.Matches(form, "_ = RefreshFenixQuotaAsync\\(\\);").Count == 2
				&& form.Contains("await FenixNet.RefreshQuotaAsync(new Progress<string>(Log), System.Threading.CancellationToken.None);")
				&& form.Contains("fxQuota.Click += async") && form.Contains("await FenixNet.RefreshQuotasAsync(new Progress<string>(Log), System.Threading.CancellationToken.None);")
				&& fnet.Contains("if (a != null && FenixPlan.QuotaRefreshDue(a.QuotaAt, Now)) await RefreshOneQuotaAsync(a, log, ct);")
				&& fnet.Contains("foreach (var a in Load().List) await RefreshOneQuotaAsync(a, log, ct);"));
			string gforms = Src(root, "src/app/Rah/GhostForms.cs");
			Ok("ghost sign-in page: steps, show password, validation, themed", gforms.Contains("GhostForms") && gforms.Contains("نمایش رمز")
				&& gforms.Contains("pass.UseSystemPasswordChar = !show.Checked") && gforms.Contains("ValidEmail(email.Text)")
				&& gforms.Contains("Theme.Bg") && gforms.Contains("خروجی غیرایرانی") && gforms.Contains("کد دومرحله‌ای")
				&& form.Contains("GhostNet.LastQuota"));
			// 2026-12-29 owner: Iranian sites must open with the kill switch on (field: ap / filimo failed on Windows) → Iran rules stay, nothing else direct
			{
				string kOn = SingBoxConfig.Build(10885, true, "RahVPN.exe", killSwitch: true), kOff = SingBoxConfig.Build(10885, false, "RahVPN.exe", killSwitch: true);
				Ok("REPRO kill switch keeps Iran routing (.ir direct) when ir-direct is on", kOn.Contains("\"domain_suffix\": [\"ir\"") && SingBoxConfig.Build(10885, true, "RahVPN.exe").Contains("\"domain_suffix\": [\"ir\""));
				Ok("kill switch with ir-direct off: no Iran direct rule", !kOff.Contains("\"domain_suffix\": [\"ir\""));
			}
			// 2026-12-29 owner (item 4): aparat / filimo / irancell direct with the kill switch on, in every method incl. Ghostunnel / Fenix (fake-IP),
			// also without geosite-ir.srs (RuleDir unset here): route rule → direct and DNS → dns-direct before the fake-IP rule
			{
				static bool IranDirect(string cfg, string host)
				{
					using var d = System.Text.Json.JsonDocument.Parse(cfg);
					bool Has(System.Text.Json.JsonElement r) => r.TryGetProperty("domain_suffix", out var ds) && ds.EnumerateArray().Any(x => host == x.GetString() || host.EndsWith("." + x.GetString()));
					int route = -1, i = 0; foreach (var r in d.RootElement.GetProperty("route").GetProperty("rules").EnumerateArray()) { if (Has(r)) { route = r.TryGetProperty("outbound", out var o) && o.GetString() == "direct" ? 1 : 0; break; } i++; }
					int dnsAt = -1, fakeAt = -1, j = 0; string dnsSrv = null;
					foreach (var r in d.RootElement.GetProperty("dns").GetProperty("rules").EnumerateArray())
					{
						if (dnsAt < 0 && Has(r)) { dnsAt = j; dnsSrv = r.GetProperty("server").GetString(); }
						if (fakeAt < 0 && r.TryGetProperty("server", out var sv) && sv.GetString() == "dns-fake") fakeAt = j;
						j++;
					}
					return route == 1 && dnsSrv == "dns-direct" && (fakeAt < 0 || dnsAt < fakeAt);
				}
				var cfgs = new (string Name, string Cfg)[]
				{
					("plain + kill switch", SingBoxConfig.Build(10885, true, "RahVPN.exe", killSwitch: true)),
					("Ghostunnel (fake-IP) + kill switch", SingBoxConfig.Build(10885, true, "RahVPN.exe", killSwitch: true, domainProxy: true, udpOk: false)),
					("Fenix (fake-IP) + kill switch", SingBoxConfig.Build(10884, true, "RahVPN.exe", killSwitch: true, domainProxy: true)),
					("Ghostunnel without kill switch", SingBoxConfig.Build(10885, true, "RahVPN.exe", domainProxy: true)),
				};
				foreach (var (n, c) in cfgs)
					Ok("item 4: aparat / filimo / irancell direct (route + DNS before fake-IP): " + n, new[] { "aparat.com", "www.aparat.com", "filimo.com", "irancell.ir", "my.irancell.ir", "www.digikala.com" }.All(h => IranDirect(c, h)));
				Ok("item 4: ir-direct off → aparat not direct (kill switch keeps no escape)", !IranDirect(SingBoxConfig.Build(10885, false, "RahVPN.exe", killSwitch: true), "aparat.com"));
				Ok("item 4: foreign sites never direct with the kill switch", !IranDirect(SingBoxConfig.Build(10885, true, "RahVPN.exe", killSwitch: true, domainProxy: true), "google.com") && !SingBoxConfig.IranDirectDomains.Contains("radiojavan.com"));
			}
			Ok("kill switch wiring", !Src(root, "src/app/Rah/SingBoxConfig.cs").Contains("if (killSwitch) irDirect = false;")
				&& eng.Contains("killSwitch: Methods.KillSwitch") && meth.Contains("kill.switch"));

			// ---------- fake-IP hardening (domainProxy = Tor + Fenix + Ghostunnel) ----------
			string sbFake = SingBoxConfig.Build(10884, true, "RahVPN.exe", udpOk: false, domainProxy: true, cacheFile: @"C:\Users\x\AppData\Local\RahVPN\id\sing-box-cache.db");
			string sbPlain = SingBoxConfig.Build(10885, true, "RahVPN.exe", cacheFile: @"C:\Users\x\AppData\Local\RahVPN\id\sing-box-cache.db");
			Ok("fake-ip table persists: experimental.cache_file store_fakeip at the given path",
				sbFake.Contains("\"experimental\": { \"cache_file\": { \"enabled\": true, \"path\": \"C:\\\\Users\\\\x\\\\AppData\\\\Local\\\\RahVPN\\\\id\\\\sing-box-cache.db\", \"store_fakeip\": true } }"));
			Ok("cache_file only for domainProxy with a path", !sbPlain.Contains("cache_file")
				&& !SingBoxConfig.Build(10884, true, "RahVPN.exe", domainProxy: true).Contains("cache_file"));
			Ok("cache_file wiring: Paths.Root\\id\\sing-box-cache.db, folder created first",
				eng.Contains("cacheFile: Path.Combine(Paths.Root, \"id\", \"sing-box-cache.db\")")
				&& eng.Contains("Directory.CreateDirectory(Path.Combine(Paths.Root, \"id\")); // sing-box cache_file"));
			Ok("fake-IP answers rewrite_ttl 10 (clients re-ask soon after the TUN drops)",
				sbFake.Contains("{ \"query_type\": [\"A\"], \"server\": \"dns-fake\", \"rewrite_ttl\": 10 }"));
			Ok("dead 198.18 route rule removed (sing-box restores the domain before routing)",
				!sbFake.Contains("\"ip_cidr\": [\"198.18.0.0/15\"]") && sbFake.Contains("\"inet4_range\": \"198.18.0.0/15\""));
			Ok("sing-box log info for domainProxy (PostVerify diagnostics), warn otherwise",
				sbFake.Contains("\"log\": { \"level\": \"info\"") && sbPlain.Contains("\"log\": { \"level\": \"warn\""));
			Ok("PostVerify failure logs the last sing-box info lines",
				eng.Contains("if (got == null && (c.Tor || c.Fenix || c.Ghost || c.GhostBranch)) { string sbLog = LastLines(\"sing-box\", 4);")
				&& eng.Contains("log.Report(\"sing-box (info): \" + sbLog);"));
			int iTunMissing = eng.IndexOf("Err.TunMissing"), iFlush = eng.IndexOf("NetFix.FlushDns(); // drop pre-TUN cached answers");
			Ok("FlushDns right after TunUp (pre-TUN cached answers dropped before the data check)",
				iFlush > iTunMissing && iTunMissing > 0 && eng.IndexOf("کارت TUN بالا آمد", iFlush) > iFlush);
			Ok("direct outbound resolves via dns-engine (never dns-local = this TUN = a fake IP to dial direct)",
				sbFake.Contains("{ \"type\": \"direct\", \"tag\": \"direct\", \"domain_resolver\": \"dns-engine\" }")
				&& sbPlain.Contains("{ \"type\": \"direct\", \"tag\": \"direct\", \"domain_resolver\": \"dns-engine\" }"));
			string canary = "{ \"domain\": [\"use-application-dns.net\"], \"action\": \"predefined\", \"rcode\": \"NXDOMAIN\" }";
			string httpsSVCB = "{ \"query_type\": [\"HTTPS\", \"SVCB\"], \"action\": \"predefined\", \"rcode\": \"NOERROR\" }";
			Ok("DNS predefined: Firefox DoH canary NXDOMAIN + HTTPS/SVCB empty NOERROR (no IP hints past fake-IP), every mode",
				sbFake.Contains(canary) && sbFake.Contains(httpsSVCB) && sbPlain.Contains(canary) && sbPlain.Contains(httpsSVCB));
			Ok("fake-IP A rule before self-process dns-remote (test8 Ghost 0/6, Fenix probe timeouts)",
				sbFake.IndexOf("\"server\": \"dns-fake\"") < sbFake.IndexOf("\"process_name\": [\"RahVPN.exe\"], \"server\": \"dns-remote\""));
			Ok("predefined rules after the engines' dns-engine rule, before the fake-IP A rule",
				sbFake.IndexOf("\"server\": \"dns-engine\" }") < sbFake.IndexOf(canary)
				&& sbFake.IndexOf(httpsSVCB) < sbFake.IndexOf("\"server\": \"dns-fake\""));
			Ok("ghost peer IPv4 -> /32 route_exclude (reality address + wireguard endpoint)",
				GhostPlan.PeerExclude(gtun) == "203.0.113.5/32" && GhostPlan.PeerExclude(gwg) == "203.0.113.5/32");
			Ok("ghost peer exclude: hostname / IPv6 / loopback / junk -> null",
				GhostPlan.PeerExclude("{\"config\":{\"address\":\"ghost.example.com\"}}") == null
				&& GhostPlan.PeerExclude("{\"config\":{\"peer\":{\"endpoint\":\"[2001:db8::1]:51820\"}}}") == null
				&& GhostPlan.PeerExclude("{\"config\":{\"address\":\"127.0.0.1\"}}") == null
				&& GhostPlan.PeerExclude("{}") == null && GhostPlan.PeerExclude(null) == null);
			Ok("ghost peer exclude wiring: GhostNet returns it, Candidate keeps it, StartTun merges it into route_exclude",
				gnet.Contains("GhostPlan.PeerExclude(tb)") && eng.Contains("GhostPeerExclude = peerExclude;")
				&& eng.Contains("(c.Ghost || c.GhostBranch) && c.GhostPeerExclude != null ? new[] { c.GhostPeerExclude } : null")
				&& SingBoxConfig.Build(10885, true, "RahVPN.exe", domainProxy: true, excludeRoutes: new[] { "203.0.113.5/32" })
					.Contains("\"route_exclude_address\": [\"203.0.113.5/32\"]"));


			// ---------- Ghostunnel countries / settings / quota / supported-method routes ----------
			string gserversJson = "{\"data\":[{\"id\":1,\"name\":\"Singapore 1\",\"city\":\"Singapore\",\"load\":40,\"allowed\":true,\"available\":true,\"country\":{\"code\":\"SG\"},\"transports\":[{\"protocol\":\"reality\",\"available\":true},{\"protocol\":\"wireguard\",\"available\":true}]},"
				+ "{\"id\":2,\"name\":\"Sydney 1\",\"city\":\"Sydney\",\"load\":10,\"allowed\":true,\"available\":true,\"country\":{\"code\":\"AU\"},\"transports\":[{\"protocol\":\"reality\",\"available\":true}]},"
				+ "{\"id\":3,\"name\":\"Frankfurt 1\",\"city\":\"Frankfurt\",\"load\":20,\"allowed\":true,\"available\":true,\"country\":{\"code\":\"DE\"},\"transports\":[{\"protocol\":\"amneziawg\",\"available\":true}]}]}";
			var gcs = GhostPlan.Countries(gserversJson);
			Ok("ghost countries from server list", gcs.Select(c => c.Cc).SequenceEqual(new[] { "AU", "SG" })
				&& GhostPlan.CountryOptions(gcs).Select(o => o.Id).SequenceEqual(new[] { "", "FAST", "AU", "SG" })
				&& GhostPlan.CountryOptions(null).Select(o => o.Id).SequenceEqual(new[] { "", "FAST" })); // 2026-12-29 item 5: no invented SG/AU
			var glist = GhostPlan.ParseServers(gserversJson);
			Ok("ghost pick: auto/fastest unmeasured = nearest region (SG before AU), country pins, transport pref respected",
				GhostPlan.Pick(glist, "").Srv.Cc == "SG" && GhostPlan.Pick(glist, "FAST").Srv.Cc == "SG" && GhostPlan.Pick(glist, "AU").Srv.Cc == "AU"
				&& GhostPlan.Pick(glist, "SG").Srv.Cc == "SG" && GhostPlan.NormalizeTransport("amneziawg") == "auto" && !GhostPlan.TransportOptions.Any(o => o.Id == "amneziawg") && !GhostPlan.TransportOrder.Contains("amneziawg") && !GhostPlan.Buildable("amneziawg")
				&& GhostPlan.Pick(glist, "", "wireguard").Srv.Cc == "SG"
				&& GhostPlan.NormalizeTransport("junk") == "auto" && GhostPlan.NormalizeTransport("REALITY") == "auto");
			Ok("ghost REALITY direct: option kept, reality only, tunnel data direct; others keep the uplink",
				GhostPlan.NormalizeTransport("Reality-Direct") == "reality-direct" && GhostPlan.TransportOrderFor("reality-direct").SequenceEqual(new[] { "reality" })
				&& GhostPlan.Pick(glist, "", "reality-direct").Transport == "reality"
				&& GhostPlan.IsDirect("reality-direct") && !GhostPlan.IsDirect("reality") && !GhostPlan.IsDirect("auto")
				&& GhostPlan.TunnelUplinkFor("reality-direct", 10886) == 0 && GhostPlan.TunnelUplinkFor("reality", 10886) == 10886 && GhostPlan.TunnelUplinkFor("auto", 10886) == 10886);
			// ---------- 2026-12-29 owner items 5 + 7: next server on retry, dead servers last, no hysteria2, cached countries, saved quota ----------
			{
				GhostPlan.Server S(int id, string cc, int? ms, params string[] t) { var x = new GhostPlan.Server { Id = id, Cc = cc, Name = "s" + id, Load = id, LatencyMs = ms }; x.Transports.AddRange(t); return x; }
				var l5 = new List<GhostPlan.Server> { S(1, "DE", null, "reality", "wireguard"), S(2, "NL", null, "reality"), S(3, "TR", null, "wireguard") };
				var tried5 = new HashSet<string>(); var order5 = new List<string>();
				for (int i = 0; i < 4; i++) { var (sv5, tp5) = GhostPlan.NextPick(l5, "", "auto", tried5); if (sv5 == null) break; var k = GhostPlan.TryKey(sv5, tp5); if (!tried5.Add(k)) { order5.Add("DUP " + k); break; } order5.Add(k); }
				Ok("REPRO item 5: retry never repeats a (server, transport) pair (field: same server 4×); REALITY servers first", order5.Count == 4 && order5.Distinct().Count() == 4 && !order5.Any(x => x.StartsWith("DUP")) && order5[0].EndsWith(":reality") && order5[1].EndsWith(":reality"), string.Join(",", order5));
				var dl = new GhostPlan.DeadServers(); dl.Mark(1, 1000);
				var l7 = new List<GhostPlan.Server> { S(1, "TR", 10, "reality"), S(2, "DE", 50, "reality") };
				Ok("item 7: a server that failed is skipped for 10 min, used only when nothing else is left",
					GhostPlan.NextPick(l7, "", "auto", new HashSet<string>(), id => dl.IsDead(id, 1100)).Srv.Id == 2
					&& GhostPlan.NextPick(l7, "", "auto", new HashSet<string> { "2:reality" }, id => dl.IsDead(id, 1100)).Srv.Id == 1
					&& GhostPlan.NextPick(l7, "", "auto", new HashSet<string>(), id => dl.IsDead(id, 1000 + GhostPlan.DeadServers.DeadSec)).Srv.Id == 1
					&& GhostPlan.DeadServers.DeadSec == 600 && GhostPlan.NextPick(l7, "", "reality", new HashSet<string> { "1:reality", "2:reality" }).Srv == null);
				Ok("item 5: hysteria2 never attempted (bundled xray has no Hysteria2 core)", !GhostPlan.Buildable("hysteria2") && GhostPlan.Buildable("reality")
					&& GhostPlan.TransportOrderFor("auto").SequenceEqual(new[] { "reality", "wireguard" }) && GhostPlan.TransportOrderFor("amneziawg").SequenceEqual(new[] { "reality", "wireguard" })
					&& GhostPlan.NextPick(new List<GhostPlan.Server> { S(9, "JP", null, "hysteria2") }, "", "auto", new HashSet<string>()).Srv == null);
				var l5h = GhostPlan.ParseServers("{\"data\":[{\"id\":7,\"load\":3,\"name\":\"tr1\",\"country\":{\"code\":\"TR\"},\"allowed\":true,\"available\":true,\"transports\":[{\"protocol\":\"wireguard\",\"endpoint\":\"9.9.9.9:51820\"},{\"protocol\":\"reality\",\"address\":\"tr1.example.net\",\"port\":443}]},"
					+ "{\"id\":8,\"load\":3,\"country\":{\"code\":\"DE\"},\"allowed\":true,\"available\":true,\"transports\":[{\"protocol\":\"wireguard\",\"endpoint\":\"[2001:db8::1]:51820\"}]}]}");
				Ok("item 5: probe host from the REALITY transport (fastest / REALITY-direct measure something)", l5h.Count == 2 && l5h[0].Host == "tr1.example.net" && l5h[1].Host == "2001:db8::1");
				Ok("item 5: quota store round trip", GhostPlan.ParseQuotaStore(GhostPlan.QuotaStoreText(5, 10, 99)) == (5L, 10L, 99L) && GhostPlan.ParseQuotaStore(null) == null && GhostPlan.ParseQuotaStore("1 0 3") == null
					&& GhostPlan.QuotaTextOf(2684354560, 10737418240) == GhostPlan.QuotaText("{\"limits\":{\"monthly_data_bytes\":10737418240},\"usage\":{\"data_used_bytes\":2684354560}}"));
				Ok("item 5/7 wiring: NextPick + dead list in ConnectAsync, dead marked on a failed build and on a failed TUN data check, quota on disk, cached countries in the UI",
					gnet.Contains("GhostPlan.NextPick(servers, countryOverride ?? Methods.GhostCountry, pref, tried, id => Dead.IsDead(id, nowSec))") && !gnet.Contains("servers.FindAll(s => s.Transports.Exists(t => !tried.Contains(")
					&& gnet.Contains("if (cfg != null) LastServerId = srv.Id;") && gnet.Contains("SaveQuota(value.Value.Used, value.Value.Total)") && gnet.Contains("GhostPlan.Countries(LoadServerCache())")
					&& eng.Contains("if (!ok && ghostServerId > 0 && !ct.IsCancellationRequested) GhostNet.MarkDead(ghostServerId,") && eng.Contains("if (gid > 0) GhostNet.MarkDead(gid,")
					&& eng.Contains("ghostServerId = GhostNet.LastServerId;") && form.Contains("GhostPlan.CountryOptions(GhostNet.KnownCountries())") && !form.Contains("GhostPlan.CountryOptions(GhostNet.LastCountries)"));
			}
			// ---------- batch 3: REALITY-direct API through an intermediate (Android d72f5f2), cached server list, full exception text ----------
			Ok("ghost REALITY direct: API still rides the intermediate (field E191: direct API filtered in Iran)",
				GhostPlan.ApiUplinkFor("reality-direct", 10886) == 10886 && GhostPlan.ApiUplinkFor("auto", 10886) == 10886 && GhostPlan.ApiUplinkFor(null, 10886) == 10886
				&& GhostPlan.ApiUplinkFor("reality-direct", 0) == 0 && GhostPlan.TunnelUplinkFor("auto", 0) == 0
				&& !GhostPlan.KeepUplinkAfterBuild("reality-direct") && GhostPlan.KeepUplinkAfterBuild("auto") && GhostPlan.KeepUplinkAfterBuild("reality")
				&& GhostPlan.TransportOptions.First(o => o.Id == "reality-direct").Desc.Contains("API از واسط") && !GhostPlan.TransportOptions.Any(o => o.Id == "reality") && GhostPlan.NormalizeTransport("reality") == "auto");
			{
				var fresh3 = GhostPlan.ParseServers(gserversJson);
				Ok("ghost cached server list: fresh wins, cache only when fresh is empty, junk = empty",
					GhostPlan.ChooseServers(fresh3, null).Select(x => x.Id).SequenceEqual(fresh3.Select(x => x.Id))
					&& GhostPlan.ChooseServers(new List<GhostPlan.Server>(), gserversJson).Select(x => x.Id).SequenceEqual(fresh3.Select(x => x.Id))
					&& GhostPlan.ChooseServers(null, gserversJson).Count == fresh3.Count && GhostPlan.ChooseServers(new List<GhostPlan.Server>(), null).Count == 0
					&& GhostPlan.ChooseServers(new List<GhostPlan.Server>(), "{").Count == 0 && fresh3.Count > 0);
			}
			Ok("ghost E191 text names the path actually used",
				GhostPlan.ApiDownText(true, true).Contains("از داخل واسط") && GhostPlan.ApiDownText(true, true).Contains("تونل REALITY مستقیم")
				&& GhostPlan.ApiDownText(true, false).Contains("مستقیم جواب نداد") && !GhostPlan.ApiDownText(true, false).Contains("از داخل واسط")
				&& GhostPlan.ApiDownText(false, true).Contains("از داخل واسط") && !GhostPlan.ApiDownText(false, false).Contains("از داخل واسط")
				&& !GhostPlan.Text(GhostPlan.ApiDown).Contains("از داخل واسط"));
			Ok("ghost uplink-ready wait: bounded backoff before any API call, precise not-ready text (E191 uplink-ready)",
				GhostPlan.UplinkWaitDelaysMs.Length == 4 && GhostPlan.UplinkWaitDelaysMs[0] == 0
				&& GhostPlan.UplinkWaitDelaysMs.Zip(GhostPlan.UplinkWaitDelaysMs.Skip(1), (a, b) => b > a).All(x => x)
				&& GhostPlan.UplinkWaitDelaysMs.Sum() + GhostPlan.UplinkWaitDelaysMs.Length * GhostPlan.UplinkProbeTimeoutMs <= GhostPlan.UplinkWaitBudgetMs
				&& GhostPlan.UplinkNotReadyText(10886, 4, 13500).Contains("10886") && GhostPlan.UplinkNotReadyText(10886, 4, 13500).Contains("4")
				&& GhostPlan.UplinkNotReadyText(10886, 4, 13500).Contains("API") && GhostPlan.UplinkNotReadyText(10886, 4, 13500) != GhostPlan.ApiDownText(false, true)
				&& GhostPlan.UplinkNotReadyText(10886, 4, 13500).StartsWith("واسط Ghostunnel (پورت 10886) پس از 4 تلاش در ")
				&& GhostPlan.UplinkNotReadyText(10886, 4, 13500).Contains("ثانیه آماده نشد؛ API اصلاً صدا زده نشد")
				&& !GhostPlan.UplinkNotReadyText(10886, 4, 13500).Contains(GhostPlan.ApiDownText(false, true))
				&& !GhostPlan.UplinkNotReadyText(10886, 4, 13500).Contains("جواب نداد"));
			Ok("ghost api race: direct vs intermediate parallel, first proven wins, neither = -1",
				GhostPlan.ApiRaceWinner(10897, true, false, true) == 0 && GhostPlan.ApiRaceWinner(10897, false, true, false) == 10897
				&& GhostPlan.ApiRaceWinner(10897, true, true, true) == 0 && GhostPlan.ApiRaceWinner(10897, true, true, false) == 10897
				&& GhostPlan.ApiRaceWinner(10897, false, false, true) == -1);
			{
				string gnetW = Src(Root(), "src/app/Rah/GhostNet.cs");
				int iWait = gnetW.IndexOf("await RaceApiUplinkAsync(apiUp, log, ct)"), iFresh = gnetW.IndexOf("var tok = await FreshAsync(apiUp, ct)");
				Ok("ghost wiring: uplink readiness is proven before the first API call (token refresh included)",
					iWait > 0 && iFresh > iWait && gnetW.Contains("ProbeStageAsync(host, 443, uplinkPort, GhostPlan.UplinkProbeTimeoutMs, ct)") && gnetW.Contains("پروب واسط ناموفق stage="));
			}
			Ok("ghost full exception text: type + message (+ inner + socket code), never the bare type",
				GhostPlan.ExceptionText(new ArgumentException("bad host")) == "ArgumentException: bad host"
				&& GhostPlan.ExceptionText(new System.Net.Sockets.SocketException(10060)).StartsWith("SocketException: ") && GhostPlan.ExceptionText(new System.Net.Sockets.SocketException(10060)).EndsWith("(TimedOut)")
				&& GhostPlan.ExceptionText(new System.IO.IOException("socks connect", new System.Net.Sockets.SocketException(10061))).Contains("socks connect ← SocketException")
				&& GhostPlan.ExceptionText(new System.IO.IOException("socks connect", new System.Net.Sockets.SocketException(10061))).EndsWith("(ConnectionRefused)")
				&& GhostPlan.ExceptionText(new Exception(new string('x', 300))).Length < 230 && GhostPlan.ExceptionText(null) == ""
				&& GhostPlan.ExceptionText(new InvalidOperationException("a\r\nb")) == "InvalidOperationException: a  b");
			{
				// batch 3: GhostNet response parsing by BYTES (chunk sizes are byte counts; was cut by chars → corrupted multi-byte UTF-8)
				byte[] B(string x) => System.Text.Encoding.UTF8.GetBytes(x);
				byte[] Cat(params byte[][] parts) { var l = new List<byte>(); foreach (var p in parts) l.AddRange(p); return l.ToArray(); }
				string fa = "{\"city\":\"سنگاپور 🌏\",\"cc\":\"SG\"}";
				byte[] fb = B(fa); int cut = 14; // inside the Persian text: a char-based cut lands elsewhere
				byte[] chunked = Cat(B("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nTransfer-Encoding: chunked\r\n\r\n"),
					B(cut.ToString("x") + "\r\n"), fb.Take(cut).ToArray(), B("\r\n"), B((fb.Length - cut).ToString("x") + ";ext=1\r\n"), fb.Skip(cut).ToArray(), B("\r\n0\r\n\r\n"));
				bool httpOk; string httpWhy = "";
				try
				{
					var r1 = GhostPlan.ParseHttp(chunked);
					var r2 = GhostPlan.ParseHttp(Cat(B("HTTP/1.1 201 Created\r\nContent-Length: " + fb.Length + "\r\n\r\n"), fb));
					var r3 = GhostPlan.ParseHttp(Cat(B("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n"), B("40\r\n"), B("{\"a\":1}")));
					var r4 = GhostPlan.ParseHttp(Cat(B("HTTP/1.1 200 OK\r\nTRANSFER-ENCODING: Chunked\r\n\r\n"), B("2\r\nab\r\n"), B("zz\r\nxx\r\n"), B("1\r\nc\r\n0\r\n\r\n")));
					httpOk = r1.St == 200 && r1.Body == fa && r2.St == 201 && r2.Body == fa && r3.St == 200 && r3.Body == "{\"a\":1}" && r4.Body == "ab"
						&& GhostPlan.ParseHttp(null).St == 0 && GhostPlan.ParseHttp(new byte[0]).St == 0 && GhostPlan.ParseHttp(B("HTTP/1.1 200 OK\r\n")).St == 0
						&& GhostPlan.ParseHttp(B("garbage\r\n\r\n")).St == 0 && GhostPlan.ParseHttp(B("HTTP/1.1 2\r\n\r\n")).St == 0;
					httpWhy = r1.Body + " | " + r4.Body;
				}
				catch (Exception ex) { httpOk = false; httpWhy = ex.GetType().Name; } // a short / bad chunk must never throw
				Ok("ghost http parse by bytes: chunked multi-byte UTF-8 intact, extensions ignored, plain body, short last chunk, bad size ends body, junk = 0, never throws", httpOk, httpWhy);
				string gnetP = Src(root, "src/app/Rah/GhostNet.cs");
				Ok("ghost http wiring: CallAsync hands the raw bytes to GhostPlan.ParseHttp (no string-based parser left)",
					gnetP.Contains("return GhostPlan.ParseHttp(ms.ToArray());") && !gnetP.Contains("ParseHttp(Encoding.UTF8.GetString(") && !gnetP.Contains("static (int St, string Body) ParseHttp(string"));
			}
			Ok("ghost E301 chain note: intermediate, engine state, recent Fenix pass swap only",
				GhostPlan.ChainNote(null, true, 3) == "" && GhostPlan.ChainNote("", true, null) == ""
				&& GhostPlan.ChainNote("fenix", true, null) == " • واسط fenix: موتور زنده" && GhostPlan.ChainNote("ghost-up-psiphon", false, null) == " • واسط ghost-up-psiphon: موتور بسته شده"
				&& GhostPlan.ChainNote("fenix", true, 7.4) == " • واسط fenix: موتور زنده، 7 ثانیه پیش برای بلیت تازهٔ فایرفاکس دوباره اجرا شد"
				&& GhostPlan.ChainNote("fenix", true, GhostPlan.ChainSwapRecentSec).Contains("دوباره اجرا شد") && !GhostPlan.ChainNote("fenix", true, GhostPlan.ChainSwapRecentSec + 1).Contains("دوباره اجرا شد")
				&& !GhostPlan.ChainNote("fenix", true, -1).Contains("دوباره اجرا شد") && GhostPlan.ChainSwapRecentSec == 120);
			// ---------- batch 1: Ghost Auto = measured RTT first, then nearest region, then load (Android GhostPlanTest parity) ----------
			GhostPlan.Server GS(int id, int load, string cc, int? ms = null, string host = "") => new GhostPlan.Server { Id = id, Load = load, Name = cc, Cc = cc, City = "", Transports = { "reality" }, LatencyMs = ms, Host = host };
			{
				var b1l = new List<GhostPlan.Server> { GS(1, 1, "AU"), GS(2, 50, "DE"), GS(3, 90, "TR"), GS(4, 5, "US") };
				Ok("ghost auto unmeasured: nearest region (TR) even with more load; then Europe; America before Oceania; explicit country kept",
					GhostPlan.Pick(b1l, "").Srv.Id == 3 && GhostPlan.Pick(b1l, null).Srv.Id == 3 && GhostPlan.Pick(b1l, "FAST").Srv.Id == 3
					&& GhostPlan.Pick(b1l.Where(x => x.Cc != "TR").ToList(), "").Srv.Id == 2
					&& GhostPlan.Pick(b1l.Where(x => x.Cc == "AU" || x.Cc == "US").ToList(), "").Srv.Id == 4
					&& GhostPlan.Pick(b1l, "AU").Srv.Id == 1 && GhostPlan.Pick(b1l, "XX").Srv.Id == 3
					&& GhostPlan.Pick(new List<GhostPlan.Server> { GS(1, 1, "SG"), GS(2, 90, "TR") }, "").Srv.Id == 2);
				Ok("ghost region ranks (Android table)", GhostPlan.RegionRank("tr") == 0 && GhostPlan.RegionRank("DE") == 1 && GhostPlan.RegionRank("SG") == 2
					&& GhostPlan.RegionRank("US") == 3 && GhostPlan.RegionRank("AU") == 4 && GhostPlan.RegionRank(null) == 4 && GhostPlan.RegionRank("IS") == 1);
				var b1m = new List<GhostPlan.Server> { GS(1, 1, "TR", 800), GS(2, 90, "TR", 300), GS(3, 5, "DE", 50), GS(4, 1, "AU", 10) };
				Ok("ghost auto: measured latency first (far AU 10 ms beats near TR 300 ms); FAST same; explicit country = fastest inside it",
					GhostPlan.Pick(b1m, "").Srv.Id == 4 && GhostPlan.Pick(b1m, "FAST").Srv.Id == 4 && GhostPlan.Pick(b1m, "TR").Srv.Id == 2);
				var b1un = new List<GhostPlan.Server> { GS(1, 40, "TR"), GS(2, 5, "TR"), GS(3, 1, "DE") };
				Ok("ghost probe failed everywhere: load decides inside the nearest region", GhostPlan.Pick(b1un, "").Srv.Id == 2 && GhostPlan.Pick(b1un, "FAST").Srv.Id == 2);
				Ok("ghost measured beats unmeasured in the same region even when the unmeasured one is least loaded",
					GhostPlan.Pick(new List<GhostPlan.Server> { GS(1, 1, "TR"), GS(2, 90, "TR", 900) }, "").Srv.Id == 2);
				var b1tie = new List<GhostPlan.Server> { GS(1, 1, "AU", 100), GS(2, 90, "TR", 100), GS(3, 5, "DE", 100) };
				Ok("ghost candidates ordered + bounded; latency tie → nearest region, then load",
					GhostPlan.Candidates(b1m, "", "auto", 3).Select(x => x.Srv.Id).SequenceEqual(new[] { 4, 3, 2 })
					&& GhostPlan.Pick(b1tie, "").Srv.Id == 2 && GhostPlan.Candidates(b1tie, "", "auto", 3).Select(x => x.Srv.Id).SequenceEqual(new[] { 2, 3, 1 })
					&& GhostPlan.Candidates(b1m, "FAST", "auto", 6).Select(x => x.Srv.Id).SequenceEqual(new[] { 4, 3, 2, 1 })
					&& GhostPlan.Candidates(b1m, "", "auto", 0).Count == 0 && GhostPlan.Candidates(null, "", "auto", 6).Count == 0);
				var b1many = new List<GhostPlan.Server> { GS(1, 1, "TR"), GS(2, 2, "TR"), GS(3, 3, "DE"), GS(4, 4, "SG"), GS(5, 5, "US"), GS(6, 6, "AU"), GS(7, 7, "DE") };
				Ok("ghost probe set: one per region (nearest first) before a second from any, cap 6; explicit country stays inside it",
					GhostPlan.ProbeCandidates(b1many, "", "auto", 6).Select(x => x.Srv.Id).SequenceEqual(new[] { 1, 3, 4, 5, 6, 2 })
					&& GhostPlan.ProbeCandidates(b1many, "TR", "auto", 6).Select(x => x.Srv.Id).SequenceEqual(new[] { 1, 2 })
					&& GhostPlan.ProbeCandidates(b1many, "", "auto", 0).Count == 0 && GhostPlan.ProbeCount == 6);
				var b1mixed = new List<GhostPlan.Server> { GS(1, 1, "TR"), GS(2, 2, "DE", 70), GS(3, 3, "AU") };
				Ok("ghost probe set: already-measured first, explicit country with no server falls back elsewhere",
					GhostPlan.ProbeCandidates(b1mixed, "", "auto", 2).Select(x => x.Srv.Id).SequenceEqual(new[] { 2, 1 })
					&& GhostPlan.ProbeCandidates(b1mixed, "JP", "auto", 6).Count == 3);
				var b1parsed = GhostPlan.ParseServers("{\"data\":[{\"id\":7,\"load\":3,\"name\":\"tr1\",\"city\":\"Istanbul\",\"country\":{\"code\":\"TR\"},\"allowed\":true,\"available\":true,\"latency_ms\":123,\"host\":\"tr1.example:443\",\"transports\":[{\"protocol\":\"reality\",\"available\":true}]},"
					+ "{\"id\":8,\"load\":3,\"country\":{\"code\":\"DE\"},\"allowed\":true,\"available\":true,\"ping\":-5,\"address\":\"[2001:db8::1]\",\"transports\":[{\"protocol\":\"reality\"}]}]}");
				Ok("ghost latency/host parsed when the API lists them; absent/negative = unmeasured / no host",
					b1parsed.Count == 2 && b1parsed[0].ApiLatencyMs == 123 && b1parsed[0].LatencyMs == null && b1parsed[0].Host == "tr1.example" && b1parsed[1].LatencyMs == null && b1parsed[1].ApiLatencyMs == null
					&& glist.All(x => x.LatencyMs == null && x.Host == ""));
				var b1opts = GhostPlan.CountryOptions(null);
				Ok("ghost auto/fastest labels say fastest, not least load", b1opts[1].Title == "سریع‌ترین" && b1opts[0].Desc.Contains("سریع‌ترین") && !b1opts[0].Desc.Contains("کم‌بار") && !b1opts[1].Desc.Contains("کمترین بار"));
				Ok("ghost probe budget beats the slow intermediate (field 2026-12-30: 0/3 at 1.5 s through fenix ZA; uplink probe itself needed >2.5 s)",
				GhostPlan.ProbeTimeoutMs >= GhostPlan.UplinkProbeTimeoutMs && GhostPlan.ProbeTimeoutMs == 4000
				&& GhostPlan.ProbeBudgetMs >= GhostPlan.ProbeTimeoutMs && GhostPlan.ProbeBudgetMs <= 5000
				&& GhostPlan.UplinkProbeTimeoutMs == 4000 && GhostPlan.UplinkWaitBudgetMs == 20000
				&& GhostPlan.UplinkWaitDelaysMs.Sum() + GhostPlan.UplinkWaitDelaysMs.Length * GhostPlan.UplinkProbeTimeoutMs <= GhostPlan.UplinkWaitBudgetMs);
			Ok("ghost connect budget: 45 s attempt-loop cap only (pre-API phases uncapped, 0800b7a regression), wiring + linked token",
				GhostPlan.ConnectBudgetMs == 45000 && GhostPlan.ConnectAttemptAllowed(0) && GhostPlan.ConnectAttemptAllowed(44999)
				&& !GhostPlan.ConnectAttemptAllowed(45000) && !GhostPlan.ConnectAttemptAllowed(70000)
				&& gnet.Contains("GhostPlan.ConnectAttemptAllowed(loopSw.ElapsedMilliseconds)") && gnet.Contains("RaceApiUplinkAsync(apiUp, log, ct)") && !gnet.Contains("RaceApiUplinkAsync(apiUp, log, bct)")
				&& gnet.Contains("budgetCts.CancelAfter(GhostPlan.ConnectBudgetMs)"));
			Ok("pinging never wedges and never overlaps: owner-gen finally",
				Src(root, "src/app/Rah/MainForm.cs").Contains("finally { if (pingGen == gen) pinging = false; }")
				&& Src(root, "src/app/Rah/MainForm.cs").Contains("pinging = true; pingGen = gen;"));
			Ok("ghost probe wait: stops at first hit + grace or budget, never before a measurement on a slow path",
				!GhostPlan.ProbeWaitDone(0, 3, 3000, -1) && !GhostPlan.ProbeWaitDone(1, 3, 3000, 2900)
				&& GhostPlan.ProbeWaitDone(1, 3, 3900, 2900) && GhostPlan.ProbeWaitDone(3, 3, 500, 400)
				&& GhostPlan.ProbeWaitDone(0, 3, GhostPlan.ProbeBudgetMs, -1) && GhostPlan.ProbeWaitDone(0, 0, 0, -1)
				&& gnet.Contains("GhostPlan.ProbeWaitDone(measured, cands.Count, sw.ElapsedMilliseconds, firstMs)"));
			Ok("ghost probe wiring: measured before any tunnel, through the tunnel's path, TLS round trip, bounded, title shows ms",
					gnet.Contains("await ProbeHostsAsync(servers, countryOverride ?? Methods.GhostCountry, pref, tunUp, log, ct);")
					&& gnet.IndexOf("await ProbeHostsAsync(servers") < gnet.IndexOf("CallAsync(\"POST\", \"/v1/tunnels\"")
					&& gnet.Contains("GhostPlan.ProbeCandidates(servers, cc, transportPref)") && gnet.Contains("s.Host.Length > 0 && s.LatencyMs == null")
					&& gnet.Contains("await ssl.AuthenticateAsClientAsync(host);") && gnet.Contains("budget.CancelAfter(GhostPlan.ProbeBudgetMs);")
					&& gnet.Contains("ProbeStageAsync(srv.Host, 443, uplinkPort, GhostPlan.ProbeTimeoutMs, budget.Token)")
					&& gnet.Contains("if (ms >= 0) srv.LatencyMs = ms;") && gnet.Contains("(srv.LatencyMs != null ? $\" • پینگ واقعی {srv.LatencyMs}ms\" : \" • پینگ واقعی اندازه‌گیری نشد\")"));
			}

			// ---------- batch 1: connect gate (Android ModeUiPlan.connectGate parity) ----------
			Ok("gate: Fenix needs its sign-in", ConnectGate.For(Mode.Fenix, false, true, "snowflake", "") == ConnectGate.FenixText && ConnectGate.FenixText.Contains("فایرفاکس")
				&& ConnectGate.For(Mode.Fenix, true, false, "snowflake", "") == null);
			Ok("gate: Ghostunnel needs its sign-in", ConnectGate.For(Mode.Ghostunnel, true, false, "snowflake", "") == ConnectGate.GhostText && ConnectGate.GhostText.Contains("Ghostunnel")
				&& ConnectGate.For(Mode.Ghostunnel, false, true, "snowflake", "") == null);
			Ok("gate: Tor built-in bridges open; manual / webtunnel without a valid bridge closed, with one open",
				ConnectGate.For(Mode.Tor, false, false, "snowflake", "") == null && ConnectGate.For(Mode.Tor, false, false, "auto", "") == null
				&& ConnectGate.For(Mode.Tor, false, false, "manual", "") == ConnectGate.TorText && ConnectGate.TorText.Contains("پل")
				&& ConnectGate.For(Mode.Tor, false, false, "webtunnel", "obfs4 1.2.3.4:443 ABC") == ConnectGate.TorText
				&& ConnectGate.For(Mode.Tor, false, false, "manual", "obfs4 1.2.3.4:443 ABC") == null);
			Ok("gate: methods without an account never gated (free configs fetch by themselves)",
				Enum.GetValues(typeof(Mode)).Cast<Mode>().Where(x => x != Mode.Fenix && x != Mode.Ghostunnel && x != Mode.Tor && x != Mode.Windscribe && x != Mode.Proton && x != Mode.Veilora && x != Mode.TunnelBear).All(x => ConnectGate.For(x, false, false, "manual", "") == null));
			Ok("gate texts recognised (cleared once open, other errors never hidden)", ConnectGate.IsGateText(ConnectGate.FenixText) && ConnectGate.IsGateText(ConnectGate.GhostText)
				&& ConnectGate.IsGateText(ConnectGate.TorText) && !ConnectGate.IsGateText("E187") && !ConnectGate.IsGateText(null));
			Ok("gate wiring: connect click refused before any race, reason shown while idle, refreshed on mode/sign-in changes",
				form.Contains("string Gate() => ConnectGate.For((Mode)Math.Max(0, mode.SelectedIndex), FenixNet.SignedIn, GhostNet.SignedIn, Methods.TorTransport, Methods.TorBridges,")
				&& form.Contains("if (gate != null) { wantConnected = false; Log(gate); ShowError(gate); SyncOrbit(); return; }")
				&& form.IndexOf("var gate = Gate();") > form.IndexOf("async Task Toggle()") && form.IndexOf("var gate = Gate();") < form.IndexOf("await Exclusive(ct => ConnectLoop(false, ct));")
				&& form.IndexOf("RefreshGate();", form.IndexOf("void UpdateRegion()")) < form.IndexOf("string Gate() =>") && form.Contains("if (st == State.Off) RefreshGate();")
				&& form.Contains("if (g != null && (!errLine.Visible || showingGate)) ShowError(g);") && form.Contains("else if (g == null && showingGate) ShowError(null);"));

			var gq = GhostPlan.QuotaValues("{\"limits\":{\"monthly_data_bytes\":10737418240},\"usage\":{\"data_used_bytes\":2147483648}}");
			Ok("ghost quota used/total + text", gq != null && gq.Value.Used == 2147483648L && gq.Value.Total == 10737418240L
				&& GhostPlan.QuotaText("{\"limits\":{\"monthly_data_bytes\":10737418240},\"usage\":{\"data_used_bytes\":2147483648}}").Contains("8 از 10")
				&& GhostPlan.QuotaValues("{}") == null);
			Methods.Apply(new[] { "ghost.country=DE", "ghost.transport=wireguard" });
			Ok("ghost settings round trip", Methods.GhostCountry == "DE" && Methods.GhostTransport == "wireguard"
				&& Methods.Lines().Contains("ghost.country=DE") && Methods.Lines().Contains("ghost.transport=wireguard"));
			Methods.Apply(new[] { "ghost.country=", "ghost.transport=auto" });
			Ok("ghost in supported-method lists", meth.Split(new[] { "new(GhostPlan.Id," }, StringSplitOptions.None).Length == 4 && Methods.DirectModeBranches.Any(o => o.Id == "ghost")
				&& Methods.WarpRoutes.Any(o => o.Id == "ghost") && Methods.HybridDirectRoutes.Any(o => o.Id == "ghost"));
			Ok("guitest kills every engine + exits (test9 hang after Direct: leftover xray held the step pipe)", Src(root, "tools/guitest.ps1").Contains("xray, tor, lyrebird, warpscout") && Src(root, "tools/guitest.ps1").Contains("GUI_TEST_DONE"));
			string p1gnet = Src(root, "src/app/Rah/GhostNet.cs");
			Ok("ghost wiring: quota/countries static, branch + warp-through-ghost, settings rows",
				p1gnet.Contains("internal static async Task<(long Used, long Total, string Text)?> QuotaAsync(int uplinkPort, CancellationToken ct)")
				&& p1gnet.Contains("CountriesAsync(int uplinkPort, CancellationToken ct)")
				&& p1gnet.Contains("string pref = Methods.GhostTransport;") && p1gnet.Contains("GhostPlan.NextPick(servers, countryOverride ?? Methods.GhostCountry, pref, tried,")
				&& eng.Contains("if (GhostBranch) GhostUp = new Candidate(name + \"-xray\", port, helperPort);")
				&& eng.Contains("if (it.GhostPort > 0) c.GhostUp = new Candidate(it.Name + \"-xray\", it.GhostPort, 0);")
				&& eng.Contains("await GhostUp.RunGhostAsync(ct)") && eng.Contains("PrepareGhostAsync(ct)")
				&& form.Contains("ghCountry = OptCombo") && form.Contains("ghTransport = OptCombo") && form.Contains("GhostNet.QuotaAsync(0,"));
			Ok("route64 removed", !eng.Contains("Route64") && !meth.Contains("Route64") && !err.Contains("Route64Plan"));
			Ok("Outline method removed (helper rah-outline/direct/hybrid/cf stays)", !eng.Contains("Mode.Outline") && !meth.Contains("OutlineBranch") && !meth.Contains("OutlineTls")
				&& !form.Contains("Mode.Outline") && !eng.Contains("\"-mode outline") && !eng.Contains("outline-pure") && eng.Contains("-mode direct") && eng.Contains("-mode hybrid"));

			// ---------- batch 2: Windscribe (11) / Proton VPN (12; Outline removed) — Android WgConfigPlan / WgStore / ModeUiPlan parity ----------
			{
				string K(int seed) => Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i * 7 + seed)).ToArray());
				string priv = K(1), pub = K(2), psk = K(3), pub2 = K(4);
				var W = WgConfig.Source.Windscribe; var Pv = WgConfig.Source.Proton;
				string ws = "[Interface]\nPrivateKey = " + priv + "\nAddress = 100.70.1.2/32\nDNS = 10.255.255.3\n\n[Peer]\nPublicKey = " + pub + "\nPresharedKey = " + psk
					+ "\nAllowedIPs = 0.0.0.0/0\nEndpoint = fra-374-wg.whiskergalaxy.com:443\n";
				string pr = "\uFEFF[Interface]\r\n# Key for wg-NL-FREE-7\r\nPrivateKey = " + priv + "\r\nAddress = 10.2.0.2/32, 2a07:b944::2:2/128\r\nDNS = 10.2.0.1\r\n[Peer]\r\n# NL-FREE#7\r\nPublicKey = " + pub2
					+ "\r\nAllowedIPs = 0.0.0.0/0, ::/0\r\nEndpoint = 185.107.56.1:51820\r\nPersistentKeepalive = 25 # proton\r\n";
				var rw = WgConfig.Parse(ws, W, "Windscribe-Frankfurt-Bratwurst.conf", "", 1000);
				Ok("wg parse: Windscribe config (host endpoint, PSK, DNS) usable, country from the file name", rw.Ok && rw.Config.Country == "DE" && rw.Config.EndpointHost == "fra-374-wg.whiskergalaxy.com"
					&& rw.Config.EndpointPort == 443 && rw.Config.Peers[0].PresharedKey == psk && rw.Config.Dns.SequenceEqual(new[] { "10.255.255.3" }) && rw.Config.Name == "Windscribe-Frankfurt-Bratwurst", string.Join(";", rw.Problems));
				var rp = WgConfig.Parse(pr, Pv, "wg-NL-FREE-7.conf");
				Ok("wg parse: Proton config (BOM, CRLF, IPv6 + ::/0, inline comment) usable, NL", rp.Ok && rp.Config.Country == "NL" && rp.Config.Addresses.Count == 2 && rp.Config.Peers[0].KeepAliveSec == 25, string.Join(";", rp.Problems));
				Ok("wg parse: a split tunnel is refused (no 0.0.0.0/0)", !WgConfig.Parse(ws.Replace("0.0.0.0/0", "10.0.0.0/8"), W).Ok);
				Ok("wg parse: IPv6 address without ::/0 is refused (v6 would leak)", !WgConfig.Parse(pr.Replace("0.0.0.0/0, ::/0", "0.0.0.0/0"), Pv).Ok);
				Ok("wg parse: PostUp / PreUp scripts are refused (an import never runs code)", !WgConfig.Parse(ws.Replace("DNS = ", "PostUp = calc.exe\nDNS = "), W).Ok && !WgConfig.Parse(ws.Replace("DNS = ", "PreUp = x\nDNS = "), W).Ok);
				Ok("wg parse: bad / short keys refused", !WgConfig.Parse(ws.Replace(priv, priv.Substring(4)), W).Ok && !WgConfig.Parse(ws.Replace(pub, "AAAA"), W).Ok
					&& !WgConfig.IsKey(K(1).Replace("=", "A")) && WgConfig.IsKey(K(9)) && !WgConfig.IsKey(Convert.ToBase64String(new byte[31]) + "AAA=") && !WgConfig.IsKey(null));
				Ok("wg parse: two peers, duplicate keys, no [Interface], empty → refused", !WgConfig.Parse(ws + "[Peer]\nPublicKey = " + pub2 + "\nAllowedIPs = 0.0.0.0/0\nEndpoint = 1.2.3.4:51820\n", W).Ok
					&& !WgConfig.Parse(ws.Replace("DNS = 10.255.255.3", "DNS = 10.255.255.3\nDNS = 1.1.1.1"), W).Ok && !WgConfig.Parse("[Peer]\nPublicKey = " + pub, W).Ok
					&& WgConfig.Parse("", W).Config == null && WgConfig.Parse(null, W).Problems.Count == 1);
				Ok("wg parse: bad MTU / DNS / endpoint refused; problems never echo a key", !WgConfig.Parse(ws.Replace("DNS = 10.255.255.3", "MTU = 70000"), W).Ok && !WgConfig.Parse(ws.Replace("10.255.255.3", "dns.example"), W).Ok
					&& !WgConfig.Parse(ws.Replace(":443", ""), W).Ok && WgConfig.Parse(ws.Replace("PrivateKey = ", "PrivateKey "), W).Problems.All(x => !x.Contains(priv)));
				Ok("wg country: two letters only in upper case, names before cities, endpoint labels, TLD never read, IP → none",
					WgConfig.CountryOf("", "my-config", new string[0], "1.2.3.4") == null && WgConfig.CountryOf("", "MADE IN GERMANY", new string[0], null) == "DE"
					&& WgConfig.CountryOf("", "", new string[0], "de1-x.example.net") == "DE" && WgConfig.CountryOf("", "", new string[0], "server.io") == null
					&& WgConfig.CountryOf("", "", new[] { "CH-12" }, null) == "CH" && WgConfig.CountryOf("uk", "Germany", new string[0], null) == "GB" && WgConfig.CountryOf("", "", new string[0], "ams3.wg.example.com") == "NL");
				Ok("wg endpoint parse", WgConfig.EndpointOf("[2001:db8::1]:51820") == ("2001:db8::1", 51820) && WgConfig.EndpointOf("a.b:0") == null && WgConfig.EndpointOf("a.b") == null
					&& WgConfig.EndpointOf("-x.com:1") == null && WgConfig.EndpointOf("1.2.3.4:65535") == ("1.2.3.4", 65535));
				Ok("wg pick normalize: FAST / UK→GB / junk → auto", WgConfig.NormalizePick("fast") == "FAST" && WgConfig.NormalizePick(" uk ") == "GB" && WgConfig.NormalizePick("xx") == "" && WgConfig.NormalizePick(null) == "");

				WgConfig.Config C(string cc, int seed, long exp = 0) { var c = WgConfig.Parse(ws.Replace(pub, K(seed)), W, "", cc, 100, exp).Config; return c; }
				var de = C("DE", 10); var nl = C("NL", 11); var ir = C("IR", 12); var old = C("FR", 13, 500); var de2 = C("DE", 14);
				var all = new List<WgConfig.Config> { de, nl, ir, old, de2 };
				Ok("wg ranked: a chosen country is matched exactly, never replaced", WgConfig.Ranked(all, "DE").SequenceEqual(new[] { de, de2 }) && WgConfig.Ranked(all, "SE").Count == 0 && WgConfig.Pick(all, "SE") == null);
				Ok("wg ranked: Iranian exits and expired configs out", !WgConfig.Ranked(all, "", nowSec: 1000).Contains(ir) && !WgConfig.Ranked(all, "", nowSec: 1000).Contains(old) && WgConfig.Ranked(all, "", nowSec: 0).Contains(old));
				Ok("wg ranked: measured first (fastest), unmeasured keep order", WgConfig.Ranked(all, "FAST", new Dictionary<string, int> { [de2.Id] = 40, [nl.Id] = 90 }, 1000).Take(3).SequenceEqual(new[] { de2, nl, de }));
				Ok("field1 wg keepalive floor 15: provider 0/tiny cannot let the NAT mapping die; 25 kept, absent = default",
					WgConfig.KeepAlive(0) == 8 && WgConfig.KeepAlive(25) == 8
					&& WgConfig.KeepAlive(null) == 8
					&& WgConfig.XrayOutbound(WgConfig.Parse(pr.Replace("PersistentKeepalive = 25", "PersistentKeepalive = 0"), Pv).Config, "wg").Contains("\"keepAlive\":8"));
				Ok("field1 fenix country list refresh age is bounded (not one-shot per run)", FenixPlan.CountriesFreshMin == 10);
				Ok("wg countries: present ones, sorted, never IR", WgConfig.Countries(all).SequenceEqual(new[] { "DE", "FR", "NL" }));
				Ok("wg config id: stable 16 hex, no key inside", de.Id.Length == 16 && de.Id == C("DE", 10).Id && de.Id != de2.Id && !WgConfig.Summary(de).Contains(priv) && WgConfig.Summary(de).Contains("DE fra-374-wg.whiskergalaxy.com:443"));
				Ok("wg expiry comment + refresh due", WgConfig.ExpiryOf(new[] { "Expires: 2027-01-31" }) == 1801353600 && WgConfig.ExpiryOf(new[] { "valid until 2027-02-30" }) == 0 && WgConfig.ExpiryOf(new[] { "2027-01-31" }) == 0
					&& WgConfig.RefreshDue(old, 500 - 3600) && !WgConfig.RefreshDue(old, 500 - 2 * 86400) && WgConfig.RefreshDue(WgConfig.Parse(ws, W).Config, 5) && !WgConfig.RefreshDue(de, 100 + 86400)
					&& WgConfig.RefreshDue(de, 100 + WgConfig.MaxAgeSec) && WgConfig.RefreshDue(new List<WgConfig.Config>(), 0) && WgConfig.Expired(old, 500) && !WgConfig.Expired(de, long.MaxValue));
				string red = WgConfig.Redact(ws + "Password = hunter2\n{\"secretKey\":\"abc\"} https://x/?token=zz&a=1");
				Ok("wg redact: private / preshared / any bare key, password, JSON secret, token= gone; endpoint stays", !red.Contains(priv) && !red.Contains(psk) && !red.Contains(pub) && red.Contains("PrivateKey = ***")
					&& red.Contains("Password = ***") && red.Contains("\"secretKey\":\"***\"") && red.Contains("token=***&a=1") && red.Contains("fra-374-wg.whiskergalaxy.com:443"));
				string b2xc = WgConfig.XrayConfig(rw.Config, W.Port, 0, "203.0.113.9");
				bool xjson = false; try { using var jd = System.Text.Json.JsonDocument.Parse(b2xc); xjson = jd.RootElement.GetProperty("outbounds")[0].GetProperty("protocol").GetString() == "wireguard"; } catch { }
				Ok("wg xray: valid JSON, SOCKS 127.0.0.1 (UDP) → wireguard, keys + PSK, peer dialed by the pre-resolved IPv4, default MTU 1280, no kernel TUN, provider DNS",
					xjson && b2xc.Contains("\"listen\":\"127.0.0.1\",\"port\":10891,\"protocol\":\"socks\",\"settings\":{\"udp\":true") && b2xc.Contains("\"secretKey\":\"" + priv + "\"")
					&& b2xc.Contains("\"preSharedKey\":\"" + psk + "\"") && b2xc.Contains("\"endpoint\":\"203.0.113.9:443\"") && !b2xc.Contains("whiskergalaxy") && b2xc.Contains("\"mtu\":1280,\"noKernelTun\":true")
					&& b2xc.Contains("\"servers\":[\"10.255.255.3\"]") && !b2xc.Contains("proxySettings"), b2xc == null ? "null" : WgConfig.Redact(b2xc));
				string xh = WgConfig.XrayConfig(rp.Config, Pv.Port, 10886, null);
				Ok("wg xray: no resolved IP → the config's own endpoint; uplink chain; bad ports / configs → null", xh.Contains("\"endpoint\":\"185.107.56.1:51820\"") && xh.Contains("\"proxySettings\":{\"tag\":\"uplink\",\"transportLayer\":true}")
					&& xh.Contains("\"port\":10886") && !xh.Contains("preSharedKey") && WgConfig.XrayConfig(rw.Config, 10891, 10891) == null && WgConfig.XrayConfig(rw.Config, 0) == null
					&& WgConfig.XrayConfig(null, 10891) == null && WgConfig.XrayConfig(rw.Config, 10891, 0, "2001:db8::1").Contains("whiskergalaxy.com:443"));
				Ok("wg peer exclude: IPv4 /32 only", WgConfig.PeerExclude("203.0.113.9") == "203.0.113.9/32" && WgConfig.PeerExclude(null) == null && WgConfig.PeerExclude("2001:db8::1") == null);

				var i1 = new WgConfig.Import(ws, "a\tb.conf", "DE", 10); var i2 = new WgConfig.Import(ws, "new.conf", "DE", 20); var i3 = new WgConfig.Import(pr, "wg-NL-FREE-7.conf", "", 5, 9);
				var bad = new WgConfig.Import("[Interface]\nPrivateKey = x", "bad.conf");
				var split = new WgConfig.Import(ws.Replace(pub, K(30)).Replace("0.0.0.0/0", "10.0.0.0/8"), "split.conf", "DE", 30);
				var u = WgConfig.UsableImports(W, new[] { i1, bad, split, i3, i2 });
				Ok("wg store: only usable imports, same server keeps the newest fetch in its first place", u.Count == 2 && u[0] == i2 && u[1] == i3);
				Ok("wg store: merge old + new by the same rule", WgConfig.MergeImports(W, new[] { i2 }, new[] { i1 }).Single() == i2 && WgConfig.MergeImports(W, new[] { i1 }, new[] { i2 }).Single() == i2);
				var dec = WgConfig.DecodeImports(WgConfig.EncodeImports(new[] { i1, i3 }));
				Ok("wg store blob round trip (tabs in a name cleaned, text verbatim)", dec.Count == 2 && dec[0].Text == ws && dec[0].Name == "a b.conf" && dec[0].Country == "DE" && dec[0].FetchedAtSec == 10
					&& dec[1].Text == pr && dec[1].ExpiresAtSec == 9 && WgConfig.EncodeImports(new WgConfig.Import[0]) == "RAHWG1\n0\n");
				Ok("wg store blob: malformed → nothing, never a crash", WgConfig.DecodeImports("RAHWG1\n1\nn\tc\t0\t0\t99999\nshort\n").Count == 0 && WgConfig.DecodeImports("RAHWG2\n0\n").Count == 0
					&& WgConfig.DecodeImports(null).Count == 0 && WgConfig.DecodeImports("RAHWG1\n-1\n").Count == 0 && WgConfig.DecodeImports("RAHWG1\n1\nx\t0\n").Count == 0);
				Ok("wg official site only: provider hosts over https (+ blob/data downloads); look-alikes, http, other providers → own browser",
					WgConfig.OfficialUrl(W, "https://windscribe.com/myaccount/config-generator#wireguard") && WgConfig.OfficialUrl(W, "https://www.windscribe.com/login")
					&& !WgConfig.OfficialUrl(W, "https://evil-windscribe.com/") && !WgConfig.OfficialUrl(W, "https://windscribe.com.evil.net/") && !WgConfig.OfficialUrl(W, "http://windscribe.com/")
					&& !WgConfig.OfficialUrl(W, "https://account.proton.me/") && WgConfig.OfficialUrl(Pv, "https://account.proton.me/login") && WgConfig.OfficialUrl(Pv, "https://account.protonvpn.com/downloads")
					&& WgConfig.OfficialUrl(Pv, "blob:https://account.protonvpn.com/1") && !WgConfig.OfficialUrl(Pv, "file:///c:/x") && !WgConfig.OfficialUrl(null, "https://windscribe.com") && !WgConfig.OfficialUrl(W, "not a url"));
				Ok("wg sources: modes 11 / 12, own ports and keys, official generator pages, free-plan notes",
					WgConfig.Source.For(Mode.Windscribe) == W && WgConfig.Source.For(Mode.Proton) == Pv && WgConfig.Source.For(Mode.Ghostunnel) == null && (int)Mode.Windscribe == 11 && (int)Mode.Proton == 12
					&& W.Port == 10891 && Pv.Port == 10893 && new[] { GhostPlan.Port, FenixPlan.Port, TorPlan.Port, FreeConfig.EnginePort, TorPlan.ControlPort }.All(x => x != W.Port && x != Pv.Port)
					&& !Src(root, "src/app/Rah/RoutePlan.cs").Contains(" " + Pv.Port.ToString()) && !Src(root, "src/app/Rah/RoutePlan.cs").Contains(" " + W.Port.ToString())
					&& W.CountryKey == "windscribe.country" && Pv.CountryKey == "proton.country" && W.GeneratorUrl.StartsWith("https://windscribe.com/") && Pv.GeneratorUrl.StartsWith("https://account.protonvpn.com/")
					&& W.FreeNote.Contains("حساب رایگان") && W.FreeNote.Contains("ورود به حساب رایگان") && W.FreeNote.Contains("ساخت حساب رایگان") && Pv.FreeNote.Contains("کشور") && WgConfig.Source.Of("PROTON") == Pv && WgConfig.Source.Of("x") == null);
				Ok("wg official window: captcha hosts allowed (Android parity), google only recaptcha path, look-alikes refused",
				WgConfig.OfficialUrl(Pv, "https://newassets.hcaptcha.com/captcha/v1/x") && WgConfig.OfficialUrl(Pv, "https://challenges.cloudflare.com/turnstile/v0/api.js")
				&& WgConfig.OfficialUrl(Pv, "https://www.google.com/recaptcha/api2/anchor") && !WgConfig.OfficialUrl(Pv, "https://www.google.com/search")
				&& !WgConfig.OfficialUrl(Pv, "https://hcaptcha.com.evil.example/x") && !WgConfig.OfficialUrl(W, "http://hcaptcha.com/x"));
			Ok("wg generator redirect: login Home landing goes to generator, login/captcha/generator/foreign never",
				WgConfig.NeedsGeneratorRedirect(Pv, "https://account.protonvpn.com/") && WgConfig.NeedsGeneratorRedirect(Pv, "https://account.proton.me/u/0")
				&& WgConfig.NeedsGeneratorRedirect(Pv, "https://account.protonvpn.com/u/0/home") && WgConfig.NeedsGeneratorRedirect(W, "https://windscribe.com/myaccount")
				&& !WgConfig.NeedsGeneratorRedirect(Pv, "https://account.protonvpn.com/downloads#wireguard-configuration")
				&& !WgConfig.NeedsGeneratorRedirect(Pv, "https://account.proton.me/login") && !WgConfig.NeedsGeneratorRedirect(Pv, "https://hcaptcha.com/")
				&& !WgConfig.NeedsGeneratorRedirect(Pv, "https://evil.example/") && !WgConfig.NeedsGeneratorRedirect(null, "https://account.protonvpn.com/")
				&& WgConfig.IsGeneratorPage(Pv, "https://account.protonvpn.com/downloads") && WgConfig.IsGeneratorPage(W, "https://windscribe.com/myaccount/config-generator#wireguard")
				&& !WgConfig.IsGeneratorPage(Pv, "https://account.protonvpn.com/"));
			string ovpn = "client\ndev tun\nproto udp\nremote ca-free-4.protonvpn.udp.ovpn 1194\nauth-user-pass\n<ca>\n-----BEGIN CERTIFICATE-----\n</ca>\n";
			Ok("wg multi-download + OpenVPN detect: .ovpn named, WG never, banner/return, steps stay open",
				WgConfig.LooksOpenVpn(ovpn) && !WgConfig.LooksOpenVpn(pr) && !WgConfig.LooksOpenVpn("client\n") && !WgConfig.LooksOpenVpn(null)
				&& WgConfig.FirstProblem(Pv, new[] { new WgConfig.Import(ovpn, "ca-free-4.protonvpn.udp.ovpn") }) == "openvpn-config"
				&& WgConfig.ImportedText(Pv, -1, "openvpn-config").Contains("OpenVPN") && WgConfig.ImportedText(Pv, -1, "openvpn-config").Contains("WireGuard configuration")
				&& WgConfig.BannerText(Pv, 2, 5).Contains("2 کانفیگ") && WgConfig.BannerText(Pv, 2, 5).Contains("باز هم دانلود")
				&& WgConfig.ReturnButton.Contains("برگشت به راه") && WgConfig.SiteSteps(Pv).Contains("پنجره بسته نمی‌شود")
				&& WgConfig.SiteSteps(Pv).Contains("CA-FREE") && WgConfig.WireGuardScrollJs.Contains("wireguard configuration")
				&& WgConfig.ImportedText(Pv, 3).Contains("باز هم دانلود")
				&& WgConfig.ParseOvpn(ovpn, "ca-free-4.protonvpn.udp.ovpn").RemoteHost == "ca-free-4.protonvpn.udp.ovpn"
				&& WgConfig.ParseOvpn(ovpn).Proto == "udp" && WgConfig.ParseOvpn(ovpn).AuthUserPass
				&& WgConfig.ParseOvpn(ovpn.Replace("proto udp", "proto tcp-client")).Proto == "tcp"
				&& WgConfig.ParseOvpn(pr) == null && WgConfig.OvpnSavedText(Pv, 2).Contains("OpenVPN")
				&& WgConfig.OvpnSummary(WgConfig.ParseOvpn(ovpn)).Contains("/udp"));
			Ok("wg capture log: five redacted fields, unknown = na",
				WgConfig.CaptureLog("https", "x.conf", "text/plain", "200", "account.protonvpn.com")
					== "wg capture path=https name='x.conf' mime='text/plain' code=200 host=account.protonvpn.com"
				&& WgConfig.CaptureLog("blob", null, null, null, null)
					== "wg capture path=blob name='na' mime='na' code=na host=na");
			Ok("wg download size gate: unknown (null/0, blob/chunked) lands, known over cap refused, steps say Create then Download",
				WgConfig.DownloadSizeOk(null) && WgConfig.DownloadSizeOk(0) && WgConfig.DownloadSizeOk(512) && WgConfig.DownloadSizeOk(256 * 1024) && !WgConfig.DownloadSizeOk(256 * 1024 + 1)
				&& WgConfig.SiteSteps(Pv).Contains("Create") && WgConfig.SiteSteps(Pv).Contains("Download"));
			Ok("wg ui texts (Android ModeUiPlan)", WgConfig.PasteError("") != null && WgConfig.PasteError("[Interface]\nx") != null && WgConfig.PasteError("[interface]\n[peer]") == null
					&& WgConfig.ImportSummary(0, null) == "هنوز کانفیگی نیست؛ اول وارد حساب شوید" && WgConfig.ImportSummary(3, new[] { "nl", "DE", null, "DE" }) == "3 کانفیگ آمادهٔ اتصال (DE، NL)"
					&& WgConfig.ImportSizeOk(1) && !WgConfig.ImportSizeOk(0) && !WgConfig.ImportSizeOk(256 * 1024 + 1)
					&& WgConfig.ImportedText(W, -1, "bad PrivateKey").Contains("bad PrivateKey") && WgConfig.ImportedText(Pv, 4).Contains("4 کانفیگ")
					&& WgConfig.SiteSteps(W).Contains(W.FreeNote) && WgConfig.SiteSteps(Pv).Contains("رمز شما در RahVPN ذخیره نمی‌شود") && WgConfig.SiteButton(Pv) == "راه پشتیبان: گرفتن کانفیگ از سایت Proton VPN"
					&& W.FreeNote.Contains("حساب رایگان") && W.FreeNote.Contains("ورود به حساب رایگان") && W.FreeNote.Contains("ساخت حساب رایگان") && !W.FreeNote.Contains("وارد کنید") && WgConfig.ImportedText(Pv, 2).Contains("آمادهٔ اتصال") && WgConfig.ImportedText(W, -1).Contains("دوباره")
					&& WgConfig.SocialBlocked("https://accounts.google.com/signin") && WgConfig.SocialBlocked("https://appleid.apple.com/auth/authorize") && !WgConfig.SocialBlocked("https://windscribe.com/login") && !WgConfig.SocialBlocked("http://accounts.google.com/x") && !WgConfig.SocialBlocked("https://accounts.google.com.evil.example/x")
					&& WgConfig.SocialText(W).Contains("باز کردن در مرورگر") && WgConfig.SocialText(Pv).Contains("گوگل/اپل") && !WgConfig.SocialText(W).Contains("وارد کردن از فایل")
					&& WgConfig.FirstProblem(W, new[] { bad }) != null && WgConfig.FirstProblem(W, new[] { i1 }) == null);
				Ok("windscribe free route: in-app login + signup in official-site window (generator paid-only, NO extension/official-app section)",
					WgConfig.WindscribeFree.SignupUrl == "https://windscribe.com/signup"
					&& WgConfig.OfficialUrl(W, WgConfig.WindscribeFree.SignupUrl)
					&& WgConfig.WindscribeFree.SignupButton.Contains("ساخت حساب رایگان")
					&& WgConfig.WindscribeFree.SignupDesc.Contains("۱۰ گیگابایت") && WgConfig.WindscribeFree.SignupDesc.Contains("۲ گیگابایت")
					&& WgConfig.WindscribeFree.SignupSteps.Contains("کپچا") && WgConfig.WindscribeFree.SignupSteps.Contains("رمز را فقط در همین صفحهٔ Windscribe")
					&& WgConfig.WindscribeFree.SignupSteps.Contains("ذخیره و لاگ نمی‌کند")
					&& WgConfig.WindscribeFree.Button(null) == WindscribePlan.LoginButton
					&& WgConfig.WindscribeFree.Button("x") == WindscribePlan.LoginButton
					&& WgConfig.WindscribeFree.Desc.Contains("۲ گیگابایت") && WgConfig.WindscribeFree.Desc.Contains("۱۰ گیگابایت")
					&& WgConfig.WindscribeFree.Desc.Contains("فقط برای حساب پولی") && WgConfig.WindscribeFree.Desc.Contains("رمز ذخیره و لاگ نمی‌شود")
					&& !WgConfig.WindscribeFree.Desc.Contains("افزونه") && !WgConfig.WindscribeFree.Desc.Contains("وارد کنید")
					&& ConnectGate.WindscribeText.Contains("ساخت حساب رایگان") && ConnectGate.WindscribeText.Contains("حساب پولی")
					&& WgConfig.WindscribePlanChoice("free") == WgConfig.WindscribePlan.Free
					&& WgConfig.WindscribePlanChoice("paid") == WgConfig.WindscribePlan.Paid
					&& WgConfig.WindscribePlanChoice("signup") == WgConfig.WindscribePlan.Signup
					&& WgConfig.WindscribePlanChoice("cancel") == WgConfig.WindscribePlan.Cancel
					&& WgConfig.WindscribePlanChoice(null) == WgConfig.WindscribePlan.Cancel
					&& WgConfig.SiteButton(W) == "حساب پولی: گرفتن کانفیگ از سایت"
					&& WgConfig.WindscribePlanText.Contains("برای حساب رایگان قفل است")
					&& WgConfig.SiteSteps(W).Contains("قفل Pro"));
				var co = WgConfig.CountryOptions(new[] { "NL", "de", "IR", null }, "SE", cc => "n" + cc);
				Ok("wg country options: auto, fastest, then the countries with a config + the saved pick, sorted", co.Select(o => o.Id).SequenceEqual(new[] { "", "FAST", "DE", "IR", "NL", "SE" }) && co[2].Title == "nDE (DE)" && co[0].Title == "خودکار (پیشنهادی)");
				Methods.Apply(new[] { "windscribe.country=de", "proton.country=fast" });
				Ok("wg settings round trip (methods.txt)", Methods.WindscribeCountry == "DE" && Methods.ProtonCountry == "FAST" && Methods.Lines().Contains("windscribe.country=DE") && Methods.Lines().Contains("proton.country=FAST")
					&& meth.Contains("case WindscribeCountryKey: WindscribeCountry = WgConfig.NormalizePick(v); break;") && meth.Contains("case ProtonCountryKey: ProtonCountry = WgConfig.NormalizePick(v); break;"));
				Methods.Apply(new[] { "windscribe.country=", "proton.country=" });

				Ok("gate: Windscribe / Proton need a usable WireGuard config", ConnectGate.For(Mode.Windscribe, true, true, "snowflake", "", 0) == ConnectGate.WindscribeText && ConnectGate.WindscribeText.Contains("Windscribe") && ConnectGate.WindscribeText.Contains("ساخت حساب رایگان") && !ConnectGate.WindscribeText.Contains("وارد کنید") && !ConnectGate.ProtonText.Contains("وارد کنید")
					&& ConnectGate.For(Mode.Windscribe, false, false, "manual", "", 1) == null && ConnectGate.For(Mode.Proton, true, true, "snowflake", "") == ConnectGate.ProtonText
					&& ConnectGate.ProtonText.Contains("Proton VPN") && ConnectGate.For(Mode.Proton, false, false, "manual", "", 2) == null && ConnectGate.For(Mode.Auto, false, false, "snowflake", "", 0) == null);
				Ok("gate: Windscribe / Proton texts recognised", ConnectGate.IsGateText(ConnectGate.WindscribeText) && ConnectGate.IsGateText(ConnectGate.ProtonText));

				string wforms = Src(root, "src/app/Rah/WgForms.cs"), wstore = Src(root, "src/app/Rah/WgStore.cs"), wcfg = Src(root, "src/app/Rah/WgConfig.cs");
				Ok("wg wiring: engines run the stored configs (pick + backups, pre-resolved peer kept outside the TUN), manual only",
					eng.Contains("if (Wg != null) return await RunWgAsync(ct);") && eng.Contains("WgConfig.Ranked(configs, CountryOverride ?? WgStore.Country(Wg), nowSec: WgStore.Now)") && eng.Contains("ranked.Take(1 + WgConfig.Backups)")
					&& eng.Contains("string ip = await WgStore.ResolveV4Async(c.EndpointHost, ct);") && eng.Contains("c.Wg != null && c.WgPeerExclude != null ? new[] { c.WgPeerExclude } : null")
					&& eng.Contains("if (WgConfig.Source.For(m) != null) { if (File.Exists(Paths.Engine(\"xray.exe\"))) l.Add(new Candidate(m)); return l; }")
					&& eng.Contains("mode == Mode.Windscribe || mode == Mode.Proton || mode == Mode.Veilora) && !File.Exists") && eng.Contains("Err.Note(Err.FreeNoList,") && eng.Contains("Err.Note(Err.FreeWrongExit,"));
				Ok("wg wiring: form gate counts the source's configs, rows only in their mode, chips + site, NO manual import row anywhere (item 2), fallback browser",
					form.Contains("WgStore.OvpnCount(gs) : 0), VeilNet.HasSubscription);") && form.Contains("wgShown = wgSite != null && ws != null && secs.Contains(ModeSettings.Wg);")
					&& form.Contains("(\"Windscribe\", 11), (\"Proton\", 12)") && form.Contains("WgForms.TryOpenSite(this, s,") && form.Contains("WgForms.OpenInBrowser(s);\n\t\t\tLog(s.Title + \": WebView2 در دسترس نیست")
					&& form.Contains("wgFreeShown = ws != null;") && form.Contains("ProtonNet.LoginAndFetchAsync") && form.Contains("ProtonForms.Ask") && form.Contains("await WindscribeFreeAsync();") && form.Contains("await WindscribeLoginAsync();") && !form.Contains("WgImport") && !form.Contains("از فایل .conf") && !form.Contains("چسباندن متن") && !form.Contains("برای تغییر تنظیمات اول اتصال را قطع کنید") && form.Contains("int n = WgStore.Count(s); if (n == 0) return;"));
				Ok("wg official-site window: provider hosts only, generator download taken (no bar, temp file deleted), no password autosave, only blob-download hook injected / no private API / no spoofed header",
					wforms.Contains("if (WgConfig.SocialBlocked(e.Uri)) { e.Cancel = true; Say(WgConfig.SocialText(src)); return; }") && wforms.Contains("banner.Visible = true;") && wforms.Contains("void ImportOne(string name, string text)") && !wforms.Contains("ClaimImport") && wforms.Contains("WgConfig.BannerText(src, _added, n)") && wforms.Contains("WireGuardScrollJs") && wforms.Contains("cw.WebMessageReceived += OnWebMessage;") && wforms.Contains("AddScriptToExecuteOnDocumentCreatedAsync(BlobHookJs)") && wforms.Contains("CaptureLog(dlPath") && wforms.Contains("CaptureLog(\"blob\"") && wforms.Contains("cw.SourceChanged += ") && wforms.Contains("MaybeRedirectToGenerator(cw)") && !wforms.Contains("PickFiles") && !wforms.Contains("AskPaste") && wforms.Contains("باز کردن در مرورگر") && wforms.Contains("WgConfig.SignupUrl(src)") && wforms.Contains("if (signup || _generatorReached") && wforms.Contains("if (WgConfig.OfficialUrl(src, e.Uri)) return;") && wforms.Contains("e.ResultFilePath = tmp; e.Handled = true;") && wforms.Contains("finally { try { File.Delete(tmp); } catch { } }")
					&& wforms.Contains("cw.Settings.IsPasswordAutosaveEnabled = false; ") && wforms.Contains("cw.Navigate(src.GeneratorUrl);")
					&& wforms.Contains("fetch(href).then(r => r.text())") && wforms.Contains("blob-map-miss-fetch-failed") && wforms.Contains("HTMLAnchorElement.prototype.click = function") && wforms.Contains("atob(body)") && wforms.Contains("CaptureDataUri(e.Uri)") && wforms.Contains("CaptureBlobUri(cw, e.Uri)") && wforms.Contains("ناوبری سایت رسمی تمام شد host=") && wforms.Contains("پنجرهٔ سایت رسمی از قبل باز بود") && wforms.Contains("FormWindowState.Minimized") && wforms.Contains("wg blob miss reason=") && wforms.Contains("دانلود لغو شد؛ حجم شناخته‌شده") && wforms.Contains("wg multi-download added=")
					&& new[] { wstore, wcfg }.All(t => !t.Contains("ExecuteScriptAsync")) && !wforms.Contains("ExecuteScriptAsync(\"1\")") && wforms.Contains("new-window-blob-fetch-failed")
					&& new[] { wforms, wstore, wcfg }.All(t => !t.Contains("UserAgent") && !t.Contains("HttpClient")
						&& !t.Contains("WebResourceRequested") && !t.Contains("/api/") && !t.Contains("api.windscribe") && !t.Contains("api.protonvpn") && !t.Contains("SRPAuth")));
				Ok("wg configs DPAPI at rest, never plain", wstore.Contains("ProtectedData.Protect(Encoding.UTF8.GetBytes(WgConfig.EncodeImports(imports)), Entropy, DataProtectionScope.CurrentUser)") && !wstore.Contains("File.WriteAllText"));
				Ok("wg field: Create-then-Download hint everywhere, store -2 distinct from -1, no extension/official-app helpers left",
					WgConfig.CreateDownloadHint.Contains("Create") && WgConfig.CreateDownloadHint.Contains("Download")
					&& WgConfig.SiteSteps(Pv).Contains(WgConfig.CreateDownloadHint) && WgConfig.SiteSteps(W).Contains(WgConfig.CreateDownloadHint)
					&& WgConfig.ImportedText(Pv, -2).Contains("خوانا نیست") && WgConfig.ImportedText(Pv, -2) != WgConfig.ImportedText(Pv, -1)
					&& WgConfig.ImportedText(W, -1).Contains(WgConfig.CreateDownloadHint)
					&& !wcfg.Contains("ChromeExtensionUrl") && !wcfg.Contains("ExtensionButton") && !wcfg.Contains("CandidatePaths")
					&& !wcfg.Contains("افزونهٔ رسمی") && !form.Contains("wgExt") && !form.Contains("WgOpenExtension"));
				Ok("wg field wiring: signup next to login, free = in-app login, paid = generator kept",
					form.Contains("wgSignup.Click += (s, e) => WgOpenSignup();") && form.Contains("WgConfig.WindscribeFree.SignupButton")
					&& form.Contains("signup: true") && form.Contains("WgConfig.WindscribePlanChoice")
					&& form.Contains("صفحهٔ قفل‌شدهٔ حساب پولی باز نشد؛ ورود داخل راه")
					&& form.Contains("حساب رایگان دارم — ورود") && form.Contains("حساب ندارم — ساخت حساب") && form.Contains("حساب پولی — گرفتن کانفیگ")
					&& form.Contains("صفحهٔ قفل‌شدهٔ حساب پولی باز نشد؛ ورود داخل راه\"); await WindscribeLoginAsync(); return;")
					&& !form.Contains("WgOpenFree") && form.Contains("WgForms.TryOpenSite(this, s,"));
				Ok("ghost field: fixed-uplink E191 falls through once, probe stages named",
					GhostPlan.FallThroughFixedUplink(GhostPlan.ApiDown, false) && !GhostPlan.FallThroughFixedUplink(GhostPlan.ApiDown, true)
					&& !GhostPlan.FallThroughFixedUplink(GhostPlan.Quota, false) && !GhostPlan.FallThroughFixedUplink(GhostPlan.TransportDown, false)
					&& !GhostPlan.FallThroughFixedUplink(null, false)
					&& GhostPlan.ProbeStageText("socks").Contains("SOCKS") && GhostPlan.ProbeStageText("timeout").Contains("blackhole")
					&& GhostPlan.ProbeStageText("reset").Contains("reset") && GhostPlan.ProbeStageText("tls").Contains("TLS")
					&& eng.Contains("if (fcfg == null && GhostPlan.FallThroughFixedUplink(fcode, ct.IsCancellationRequested))")
					&& eng.Contains("یک بار به مسابقهٔ واسط‌ها"));
				Ok("wg package: WebView2 SDK + loader + licence shipped and checked", proj.Contains("<PackageReference Include=\"Microsoft.Web.WebView2\" Version=\"1.0.4443.33\" />")
					&& wf.Contains("Copy-Item Microsoft.Web.WebView2.Core.dll,Microsoft.Web.WebView2.WinForms.dll -Destination pkg") && wf.Contains("'runtimes/win-x64/native/WebView2Loader.dll'")
					&& wf.Contains("Copy-Item src/app/bin/Release/net48/runtimes/win-x64/native/WebView2Loader.dll runtimes/win-x64/native/ -Force"));
			}

			// ---------- Windscribe in-app login (free account; paid generator kept) ----------
			{
				var W = WgConfig.Source.Windscribe; string wstore = Src(root, "src/app/Rah/WgStore.cs");
				string wsnet = Src(root, "src/app/Rah/WindscribeNet.cs"), wsforms = Src(root, "src/app/Rah/WindscribeForms.cs"), wsplan = Src(root, "src/app/Rah/WindscribePlan.cs");
				Ok("ws api shape: form + platform/app_version, empty dropped, ascii captcha, desktop session type",
					WindscribePlan.Api == "https://api.windscribe.com/" && WindscribePlan.Platform == "windows"
					&& WindscribePlan.AuthTokenForm(" user_1 ") == "username=user_1&captcha_type=ascii&platform=windows&app_version=" + WindscribePlan.AppVersion
					&& WindscribePlan.Form(("a", ""), ("b", "x y")) == "b=x%20y&platform=windows&app_version=" + WindscribePlan.AppVersion
					&& WindscribePlan.Url("Inventory/servers", ("backup", "0")).StartsWith("https://api.windscribe.com/Inventory/servers?backup=0&platform=windows")
					&& WindscribePlan.LoginForm("u", "p@ss word", "", "tok", "AB12").Contains("username=u&password=p%40ss%20word&session_type_id=3&secure_token=tok&secure_token_sig=")
					&& WindscribePlan.LoginForm("u", "p", "", "tok", "AB12").Contains("&captcha_solution=AB12&platform=windows")
					&& !WindscribePlan.LoginForm("u", "p", "", "tok", "").Contains("2fa_code")
					&& WindscribePlan.LoginForm("u", "p", "123456", "tok", "").Contains("2fa_code=123456")
					&& WindscribePlan.WgInitForm("PUB", "dev-1", false).StartsWith("wg_pubkey=PUB&device_id=dev-1&platform=")
					&& WindscribePlan.WgInitForm("PUB", "dev-1", true).Contains("force_init=1"));
				Ok("ws secure_token_sig: sha256 hex of token+constant, stable, token-bound",
					WindscribePlan.SecureTokenSig("tok") == "8ac3138412abc8e29f9dffc40c7fec660ac224a4597856d2426da525be173484"
					&& WindscribePlan.SecureTokenSig("tok") == WindscribePlan.SecureTokenSig("tok")
					&& WindscribePlan.SecureTokenSig("tok") != WindscribePlan.SecureTokenSig("tok2")
					&& System.Text.RegularExpressions.Regex.IsMatch(WindscribePlan.SecureTokenSig("tok"), "^[0-9a-f]{64}$"));
				var at = WindscribePlan.ParseAuthToken("{\"data\":{\"token\":\"T1\",\"captcha\":{\"ascii_art\":\"  #  \\n # # \"}}}");
				var at2 = WindscribePlan.ParseAuthToken("{\"data\":{\"token\":\"T2\"}}");
				var at3 = WindscribePlan.ParseAuthToken("{\"data\":{\"token\":\"T3\",\"captcha\":{\"background\":\"b\",\"slider\":\"s\",\"top\":4}}}");
				Ok("ws authtoken: ascii captcha, no captcha, slider named, errors",
					at.Ok && at.Token == "T1" && at.CaptchaRequired && at.AsciiArt.Contains("#") && !at.SliderCaptcha
					&& at2.Ok && !at2.CaptchaRequired && at3.SliderCaptcha
					&& WindscribePlan.ParseAuthToken("{\"errorCode\":707}").Error == 707
					&& WindscribePlan.ParseAuthToken("junk").Token == null
					&& WindscribePlan.ErrorText(707).Contains("محدود") && WindscribePlan.ErrorText(502).Contains("نام کاربری"));
				var sess = WindscribePlan.ParseSession("{\"data\":{\"session_auth_hash\":\"HASH\",\"status\":1,\"is_premium\":0,\"billing_plan_id\":0,\"traffic_used\":1073741824,\"traffic_max\":10737418240,\"user_id\":\"9\",\"username\":\"freeuser\",\"email\":\"\",\"email_status\":1,\"loc_hash\":\"x\"}}");
				Ok("ws session: auth hash, free plan, quota text; GET without hash still ok; errors named",
					sess.Ok && sess.AuthHash == "HASH" && sess.Username == "freeuser" && !sess.IsPremium
					&& WindscribePlan.QuotaText(sess).Contains("حساب رایگان") && WindscribePlan.QuotaText(sess).Contains("9 گیگابایت از 10")
					&& WindscribePlan.ParseSession("{\"data\":{\"status\":1,\"is_premium\":1,\"traffic_used\":0,\"traffic_max\":-1,\"username\":\"pro\"}}").Ok
					&& WindscribePlan.ParseSession("{\"errorCode\":1340}").Error == 1340
					&& WindscribePlan.ErrorText(1340).Contains("دومرحله‌ای") && WindscribePlan.ErrorText(1341).Contains("درست نیست")
					&& WindscribePlan.ErrorText(702).Contains("رمز") && WindscribePlan.ErrorText(701).Contains("دوباره وارد شوید")
					&& WindscribePlan.ErrorText(708).Contains("کپچای تازه") && WindscribePlan.ErrorText(1313).Contains("پر است")
					&& WindscribePlan.ParseSession("{\"data\":{}}").Error == -1);
				string dcPub = Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(i + 40)).ToArray());
				string locJson = "{\"data\":{\"locations\":["
					+ "{\"id\":1,\"name\":\"Germany\",\"country_code\":\"DE\",\"short_name\":\"DE\",\"datacenters\":[{\"id\":11,\"city\":\"Frankfurt\",\"nick\":\"Castle\",\"iata\":\"FRA\",\"status\":1,\"p2p\":1,\"premium\":0,\"wg_pubkey\":\"" + dcPub + "\",\"wg_endpoint\":\"de-fra.windscribe.com\",\"ovpn_x509\":\"de-fra.windscribe.com\",\"link_speed\":1000},"
					+ "{\"id\":12,\"city\":\"Berlin\",\"nick\":\"Pro\",\"iata\":\"BER\",\"status\":1,\"p2p\":1,\"premium\":1,\"wg_pubkey\":\"" + dcPub + "\",\"wg_endpoint\":\"de-ber.windscribe.com\",\"ovpn_x509\":\"de-ber.windscribe.com\",\"link_speed\":1000}]},"
					+ "{\"id\":2,\"name\":\"Iran\",\"country_code\":\"IR\",\"short_name\":\"IR\",\"datacenters\":[{\"id\":21,\"city\":\"Tehran\",\"nick\":\"x\",\"iata\":\"IKA\",\"status\":1,\"p2p\":0,\"premium\":0,\"wg_pubkey\":\"" + dcPub + "\",\"wg_endpoint\":\"ir.windscribe.com\",\"ovpn_x509\":\"ir.windscribe.com\",\"link_speed\":100}]},"
					+ "{\"id\":3,\"name\":\"Broken\",\"country_code\":\"NL\",\"short_name\":\"NL\",\"datacenters\":[{\"id\":31,\"city\":\"Amsterdam\"}]}]}}";
				string srvJson = "{\"data\":{\"revision\":7,\"servers\":["
					+ "{\"id\":101,\"host\":\"de-fra-101.windscribe.com\",\"ip\":\"203.0.113.11\",\"ip2\":\"203.0.113.12\",\"ip3\":null,\"dc_id\":11,\"weight\":1,\"net_load\":80},"
					+ "{\"id\":102,\"host\":\"de-fra-102.windscribe.com\",\"ip\":\"203.0.113.21\",\"ip2\":\"203.0.113.22\",\"ip3\":\"203.0.113.23\",\"dc_id\":11,\"weight\":1,\"net_load\":10},"
					+ "{\"id\":103,\"host\":\"de-ber-103.windscribe.com\",\"ip\":\"203.0.113.31\",\"ip2\":\"203.0.113.32\",\"ip3\":null,\"dc_id\":12,\"weight\":1,\"net_load\":5},"
					+ "{\"id\":104,\"host\":\"ir-104.windscribe.com\",\"ip\":\"203.0.113.41\",\"ip2\":\"203.0.113.42\",\"ip3\":null,\"dc_id\":21,\"weight\":1,\"net_load\":1},"
					+ "{\"id\":105,\"host\":\"bad\",\"dc_id\":11}]}}";
				var locs = WindscribePlan.ParseLocations(locJson);
				var srvs = WindscribePlan.ParseServers(srvJson);
				var freePicks = WindscribePlan.Picks(locs, srvs, false);
				var proPicks = WindscribePlan.Picks(locs, srvs, true);
				Ok("ws inventory: locations/servers parsed, broken rows skipped, free drops premium + IR, best server by load",
					locs.Count == 2 && srvs.Count == 4 && freePicks.Count == 1 && freePicks[0].Dc.Id == 11 && freePicks[0].Srv.Id == 102
					&& proPicks.Count == 2 && proPicks[0].Dc.Id == 11 && freePicks[0].Name.StartsWith(WindscribePlan.ApiNamePrefix));
				var pm = WindscribePlan.ParsePortMap("{\"data\":{\"portmap\":[{\"heading\":\"WireGuard\",\"use\":\"ip2\",\"ports\":[\"443\",\"51820\"]},{\"heading\":\"UDP\",\"use\":\"ip\",\"ports\":[443,1194]},{\"heading\":\"TCP\",\"use\":\"hostname\",\"ports\":[443]}]}}");
				Ok("ws portmap: headings, use, string/number ports, defaults",
					pm.Count == 3 && WindscribePlan.PortOf(pm, "WireGuard") == 443 && WindscribePlan.PortFor(pm, "wireguard").Use == "ip2"
					&& WindscribePlan.PortOf(pm, "UDP") == 443 && WindscribePlan.PortOf(pm, "IKEv2") == 443
					&& srvs[1].IpFor("ip2") == "203.0.113.22" && srvs[1].IpFor("hostname") == srvs[1].Host);
				string myPub = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8="; // bytes 0..31
				Ok("ws hashed client address: sha256(pubkey) host bits (Desktop-App vector), v6 host bits, junk refused",
					WindscribePlan.ClientAddress("100.64.0.0/10", myPub) == "100.77.205.41"
					&& WindscribePlan.ClientAddress("10.0.0.0/8", myPub) == "10.13.205.41"
					&& WindscribePlan.ClientAddress("bad", myPub) == null && WindscribePlan.ClientAddress("100.64.0.0/33", myPub) == null
					&& WindscribePlan.ClientAddressV6("fd00::/64", myPub).StartsWith("fd00:0:0:0:")
					&& WindscribePlan.ClientAddressV6("fd00::/64", myPub) != WindscribePlan.ClientAddressV6("fd00::/64", dcPub)
					&& WindscribePlan.ClientAddressV6("nope/64", myPub) == null);
				string psk = Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)(200 - i)).ToArray());
				var init = WindscribePlan.ParseWgInit("{\"data\":{\"config\":{\"PresharedKey\":\"" + psk + "\",\"AllowedIPs\":\"0.0.0.0/0\",\"AllowedIPsV6\":\"::/0\",\"HashedCIDR\":[\"100.64.0.0/10\"],\"HashedCIDRv6\":[\"fd00::/64\"]}}}");
				var (myPriv, myPub2) = GhostPlan.NewKeyPair();
				var wgImps = WindscribePlan.WgImports(freePicks, init, myPriv, myPub2, pm, 1234);
				Ok("ws wgconfigs/init: psk + hashed cidrs parsed; config built via WgConfig.Parse, endpoint = portmap ip2:443",
					init.Ok && init.PresharedKey == psk && wgImps.Count == 1
					&& WgConfig.Parse(wgImps[0].Text, W, wgImps[0].Name, wgImps[0].Country).Ok
					&& wgImps[0].Text.Contains("Endpoint = 203.0.113.22:443") && wgImps[0].Text.Contains("PresharedKey = " + psk)
					&& wgImps[0].Text.Contains("DNS = 10.255.255.1") && wgImps[0].Text.Contains("AllowedIPs = 0.0.0.0/0, ::/0")
					&& wgImps[0].Country == "DE" && wgImps[0].FetchedAtSec == 1234
					&& WindscribePlan.ParseWgInit("{\"errorCode\":1313}").Error == 1313
					&& WindscribePlan.WgImports(freePicks, WindscribePlan.ParseWgInit("{}"), myPriv, myPub2, pm, 1).Count == 0);
				var cred = WindscribePlan.ParseServerCredentials("{\"data\":{\"username\":\"" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("ovpnuser"))
					+ "\",\"password\":\"" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("ovpnpass")) + "\"}}");
				string template = "client\ndev tun\nproto udp\nremote old.example 1194\nauth-user-pass\nscript-security 2\nup /tmp/evil.sh\n<ca>\n-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----\n</ca>\n";
				string cfgB64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(template));
				var ovpnImps = WindscribePlan.OvpnImports(freePicks, WindscribePlan.ParseServerConfigs(cfgB64), pm, cred.User, cred.Pass, 1234);
				Ok("ws openvpn: credentials base64, template base64, sanitised + remote/port/x509/inline auth, AddOvpn-shaped",
					cred.User == "ovpnuser" && cred.Pass == "ovpnpass"
					&& WindscribePlan.ParseServerConfigs(cfgB64) == template && WindscribePlan.ParseServerConfigs("!!!") == null
					&& ovpnImps.Count == 1 && WgConfig.ParseOvpn(ovpnImps[0].Text, ovpnImps[0].Name) != null
					&& ovpnImps[0].Text.Contains("remote 203.0.113.21") && ovpnImps[0].Text.Contains("port 443")
					&& ovpnImps[0].Text.Contains("verify-x509-name de-fra.windscribe.com name")
					&& ovpnImps[0].Text.Contains("<auth-user-pass>\novpnuser\novpnpass\n</auth-user-pass>")
					&& !ovpnImps[0].Text.Contains("evil.sh") && !ovpnImps[0].Text.Contains("script-security") && !ovpnImps[0].Text.Contains("old.example")
					&& WindscribePlan.OvpnText(template, freePicks[0], pm, "u\nremote evil", "p") == null);
				var stored = new WindscribePlan.Stored { AuthHash = "H", Username = "freeuser", DeviceId = "d1", WgPrivateKey = myPriv, WgPublicKey = myPub2, IsPremium = false, TrafficUsed = 5, TrafficMax = 10 };
				Ok("ws stored session: round trip, no password field anywhere, username shape",
					WindscribePlan.ParseStored(WindscribePlan.StoredText(stored)).AuthHash == "H"
					&& !WindscribePlan.StoredText(stored).ToLowerInvariant().Contains("pass")
					&& WindscribePlan.ParseStored("{}") == null && WindscribePlan.ParseStored("junk") == null
					&& WindscribePlan.ValidUsername("free_user-1") && !WindscribePlan.ValidUsername("a@b.com")
					&& !WindscribePlan.ValidUsername("ab") && !WindscribePlan.ValidUsername(null));
				Ok("ws wiring: net endpoints + Bearer + DPAPI session, password dropped, configs via WgStore/AddOvpn, form captcha",
					wsnet.Contains("\"AuthToken/login\"") && wsnet.Contains("\"Session\"") && wsnet.Contains("\"Inventory/locations\"")
					&& wsnet.Contains("\"Inventory/servers\"") && wsnet.Contains("\"PortMap\"") && wsnet.Contains("\"WgConfigs/init\"")
					&& wsnet.Contains("\"ServerCredentials\"") && wsnet.Contains("\"ServerConfigs\"")
					&& wsnet.Contains("\"Bearer \" + bearer") && wsnet.Contains("ProtectedData.Protect") && wsnet.Contains("DataProtectionScope.CurrentUser")
					&& wsnet.Contains("password = null; // dropped as soon as the one login request is sent")
					&& wsnet.Contains("WgStore.ReplaceNamed(WgConfig.Source.Windscribe, WindscribePlan.ApiNamePrefix, wg)")
					&& wsnet.Contains("WgStore.AddOvpn(WgConfig.Source.Windscribe, imp)")
					&& wsnet.Contains("GhostPlan.NewKeyPair()") && wsnet.Contains("init.Error == 1313") && wsnet.Contains("WgInitForm(stored.WgPublicKey, stored.DeviceId, true)")
					&& !wsnet.Contains("Log(password") && !wsplan.Contains("password = \"")
					&& wsforms.Contains("WindscribePlan.ValidUsername") && wsforms.Contains("t.AsciiArt") && wsforms.Contains("pass.Text = \"\"")
					&& wstore.Contains("ReplaceNamed") && wstore.Contains("StartsWith(prefix"));
			}

			// ---------- Proton in-app login (like Windscribe; official-site fallback kept) ----------
			{
				string rootP = Root();
				string pnet = Src(rootP, "src/app/Rah/ProtonNet.cs"), pforms = Src(rootP, "src/app/Rah/ProtonForms.cs"), pplan = Src(rootP, "src/app/Rah/ProtonPlan.cs");
				Ok("proton api shape: bodies, appversion, certificate persistent EC, errors named",
					ProtonPlan.Api == "https://vpn-api.proton.me" && ProtonPlan.AppVersion.StartsWith("linux-vpn-gui@")
					&& ProtonPlan.AuthInfoBody(" user ") == "{\"Username\":\"user\"}"
					&& ProtonPlan.AuthBody("u", "A", "M", "S").Contains("\"ClientEphemeral\":\"A\"")
					&& ProtonPlan.TwoFaBody("123456") == "{\"TwoFactorCode\":\"123456\"}"
					&& ProtonPlan.CertificateBody("PEM", "RahVPN").Contains("\"ClientPublicKeyMode\":\"EC\"")
					&& ProtonPlan.CertificateBody("PEM", "RahVPN").Contains("\"Mode\":\"persistent\"")
					&& ProtonPlan.ErrorText(8002).Contains("درست نیست") && ProtonPlan.ErrorText(9001).Contains("کپچا")
					&& ProtonPlan.ErrorText(5003).Contains("قدیمی"));
				Ok("proton expandHash + bcrypt salt encode vectors",
					Convert.ToHexString(ProtonPlan.ExpandHash(System.Text.Encoding.ASCII.GetBytes("rah"))).ToLowerInvariant().StartsWith("28d89ab11d3d21cd")
					&& ProtonPlan.ExpandHash(new byte[0]).Length == 256
					&& ProtonPlan.BcryptSaltEncode(new byte[16]) == "......................"
					&& ProtonPlan.BcryptSaltEncode(Enumerable.Range(0, 16).Select(i => (byte)i).ToArray()).Length == 22);
				var seed = Convert.FromHexString("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
				Ok("proton ed25519 RFC8032 vector + wg derivation + PEM",
					Convert.ToHexString(ProtonPlan.EdPublicKey(seed)).ToLowerInvariant() == "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a"
					&& ProtonPlan.WgPrivateKey(seed) == "MHyDhk8oM8tCei7xwAoBPP3/J2jZgMCjpSDwBpBN6U8="
					&& ProtonPlan.PublicKeyPem(seed).StartsWith("-----BEGIN PUBLIC KEY-----\nMCowBQYDK2VwAyEA"));
				var info = ProtonPlan.ParseAuthInfo("{\"Code\":1000,\"Version\":4,\"Username\":\"canon\",\"Salt\":\"" +
					Convert.ToBase64String(new byte[10]) + "\",\"SRPSession\":\"sess\",\"ServerEphemeral\":\"" +
					Convert.ToBase64String(Enumerable.Range(0, 256).Select(i => (byte)(i % 251)).ToArray()) +
					"\",\"Modulus\":\"-----BEGIN PGP SIGNED MESSAGE-----\\nHash: SHA256\\n\\n" +
					Convert.ToBase64String(Enumerable.Range(0, 256).Select(i => (byte)(255 - i % 251)).ToArray()) +
					"\\n-----BEGIN PGP SIGNATURE-----\\nx\\n-----END PGP SIGNATURE-----\"}", "typed");
				var proofs = ProtonPlan.GenerateProofs(info, "password", Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
				var proofs2 = ProtonPlan.GenerateProofs(info, "password", Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
				Ok("proton srp: info parsed (canonical username), proofs deterministic 256-byte, password-bound",
					info.Ok && info.Username == "canon" && proofs != null
					&& Convert.FromBase64String(proofs.ClientEphemeral).Length == 256
					&& Convert.FromBase64String(proofs.ClientProof).Length == 256
					&& proofs.ClientProof.StartsWith("q36jnl/ErWcjJu9QdXY+Z7O1dDSTBCzDcH+QjLyqDhFvR5UMtAbBayIAjhdUGKlmpiZofZrMDUwHPvW4zlmCYbdLLzADSprbk2oorxagEpEzKQoFGw3HONeg210VHb8b/CJfz4GAu9SgtaOmvXw4POaENE9GV2V0v5EcwkIEw6L6Z+zsI/+qihNAkBBLYRHvwgbLlSKWM6k3dbBjm/tS8R/ARZStC1YGeS5hqbSgRUBhDkOsJApV7Db4ag52cNqmaw5WHwBsdywK7SO01V6QmbadEyvfHMlTJF3es6wpsbJziyiGf9Ou2SYflZdJs0z/WsuTriT8/2HyrdaTx7Cz+Q==") && proofs.ClientProof == proofs2.ClientProof && proofs.ExpectedServerProof == proofs2.ExpectedServerProof
					&& ProtonPlan.GenerateProofs(info, "wrong", Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()).ClientProof != proofs.ClientProof
					&& ProtonPlan.ParseAuthInfo("{\"Code\":9001}", "u").Error == 9001);
				var psess = ProtonPlan.ParseSession("{\"Code\":1000,\"UID\":\"uid1\",\"AccessToken\":\"at\",\"RefreshToken\":\"rt\",\"ServerProof\":\"sp\",\"2FA\":{\"Enabled\":1}}");
				Ok("proton session: tokens, 2fa bit, stored round trip without password",
					psess.Ok && psess.NeedTwoFa && !psess.NeedFido
					&& ProtonPlan.ParseSession("{\"Code\":8002}").Error == 8002
					&& ProtonPlan.ParseStored(ProtonPlan.StoredText(new ProtonPlan.Stored { Username = "u", Uid = "uid1", AccessToken = "at", RefreshToken = "rt", EdSeed = "seed" })).Uid == "uid1"
					&& !ProtonPlan.StoredText(new ProtonPlan.Stored { Uid = "x", AccessToken = "y" }).ToLowerInvariant().Contains("pass"));
				string myPub = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";
				string logicals = "{\"Code\":1000,\"LogicalServers\":[" +
					"{\"Name\":\"NL-FREE#1\",\"ExitCountry\":\"NL\",\"Tier\":0,\"Status\":1,\"Load\":40,\"Score\":2.5,\"Servers\":[{\"Domain\":\"nl-free-01.protonvpn.net\",\"EntryIP\":\"185.159.157.1\",\"X25519PublicKey\":\"" + myPub + "\",\"Status\":1}]}," +
					"{\"Name\":\"US-FREE#1\",\"ExitCountry\":\"US\",\"Tier\":0,\"Status\":1,\"Load\":80,\"Score\":1.5,\"Servers\":[{\"Domain\":\"us-free-01.protonvpn.net\",\"X25519PublicKey\":\"" + myPub + "\",\"Status\":1}]}," +
					"{\"Name\":\"CH-PLUS#1\",\"ExitCountry\":\"CH\",\"Tier\":2,\"Status\":1,\"Load\":10,\"Score\":0.5,\"Servers\":[{\"Domain\":\"ch-plus-01.protonvpn.net\",\"X25519PublicKey\":\"" + myPub + "\",\"Status\":1}]}," +
					"{\"Name\":\"DE-DOWN#1\",\"ExitCountry\":\"DE\",\"Tier\":0,\"Status\":0,\"Load\":0,\"Score\":0.1,\"Servers\":[{\"Domain\":\"de.protonvpn.net\",\"X25519PublicKey\":\"" + myPub + "\",\"Status\":1}]}]}";
				var picks = ProtonPlan.Picks(ProtonPlan.ParseLogicals(logicals), 0);
				var pimps = ProtonPlan.Imports(picks, ProtonPlan.WgPrivateKey(seed), 1234, 9999);
				Ok("proton logicals: free tier only, down skipped, score order, config parses via WgConfig",
					picks.Count == 2 && picks[0].ExitCountry == "US" && pimps.Count == 2
					&& pimps[0].Name.StartsWith("proton-api-US-") && pimps[0].Country == "US"
					&& WgConfig.Parse(pimps[0].Text, WgConfig.Source.Proton, pimps[0].Name, pimps[0].Country).Ok
					&& pimps[0].Text.Contains("Address = 10.2.0.2/32") && pimps[0].Text.Contains("Endpoint = us-free-01.protonvpn.net:51820"));
				Ok("proton wiring: srp endpoints, DPAPI, server proof checked, configs via ReplaceNamed, signup official page",
					pnet.Contains("\"/core/v4/auth/info\"") && pnet.Contains("\"/core/v4/auth\"") && pnet.Contains("\"/core/v4/auth/2fa\"")
					&& pnet.Contains("\"/vpn/v1/logicals\"") && pnet.Contains("\"/vpn/v1/certificate\"")
					&& pnet.Contains("ProtectedData.Protect") && pnet.Contains("sess.ServerProof != proofs.ExpectedServerProof")
					&& pnet.Contains("WgStore.ReplaceNamed(WgConfig.Source.Proton, ProtonPlan.ApiNamePrefix, imports)")
					&& !pnet.Contains("Log(password") && pforms.Contains("pass.Text = \"\"")
					&& ProtonPlan.SignupUrl == "https://account.protonvpn.com/signup"
					&& pplan.Contains("password never sent, never stored"));
			}

			// ---------- VPN Gate + Tor exit country ----------
			{
				string ovpnB64 = "Y2xpZW50CmRldiB0dW4KcHJvdG8gdWRwCnJlbW90ZSAyMDMuMC4xMTMuNSAxMTk0CjxjYT4KLS0tLS1CRUdJTiBDRVJUSUZJQ0FURS0tLS0tCk1JSUIKLS0tLS1FTkQgQ0VSVElGSUNBVEUtLS0tLQo8L2NhPgo=";
				string csv = "#HostName,IP,Score,Ping,Speed,CountryLong,CountryShort,NumVpnSessions,Uptime,TotalUsers,TotalTraffic,LogType,Operator,Message,OpenVPN_ConfigData_Base64\n" +
					"jp1,203.0.113.5,100,20,50000000,Japan,JP,10,1000,5,100,2weeks,op,," + ovpnB64 + "\n" +
					"jp2,203.0.113.6,90,30,90000000,Japan,JP,3,1000,5,100,2weeks,op,," + ovpnB64 + "\n" +
					"de1,203.0.113.7,80,40,70000000,Germany,DE,20,1000,5,100,2weeks,op,," + ovpnB64 + "\n" +
					"ir1,203.0.113.8,80,5,99000000,Iran,IR,1,1000,5,100,2weeks,op,," + ovpnB64 + "\n" +
					"bad,row\n";
				var relays = VpnGatePlan.Parse(csv);
				var picks = VpnGatePlan.Picks(relays, "", "", "speed", 3);
				Ok("vpngate: csv parsed, IR dropped, equal country sampling, warning present",
					relays.Count == 3 && picks.Count == 3 && picks[0].Country != picks[1].Country
					&& VpnGatePlan.Picks(relays, "JP", "udp", "ping")[0].Host == "jp1"
					&& VpnGatePlan.Warning.Contains("داوطلبانه") && VpnGatePlan.ApiUrl.Contains("vpngate.net"));
				Ok("tor exit: normalize, torrc ExitNodes, live SETCONF line, IR never",
					TorPlan.NormalizeExit("de") == "DE" && TorPlan.NormalizeExit("IR") == "" && TorPlan.NormalizeExit("XX") == ""
					&& TorPlan.Torrc(new System.Collections.Generic.List<string>(), "d", null, 10880, 10881, "DE").Contains("ExitNodes {de}")
					&& !TorPlan.Torrc(new System.Collections.Generic.List<string>(), "d", null).Contains("\nExitNodes {")
					&& TorPlan.SetExitLine("NL") == "SETCONF ExitNodes={nl}\r\n" && TorPlan.SetExitLine("") == "SETCONF ExitNodes=\r\n");
			}

			// ---------- DNS/proxy snapshot + OpenVPN engine config ----------
			{
				var entries = DnsSnapshot.Parse("Wi-Fi|Enabled|192.168.1.1\nEthernet|Disabled|1.1.1.1,8.8.8.8\nRahVPN|Disabled|10.0.0.1\njunk");
				string restore = DnsSnapshot.RestorePs(entries);
				Ok("dns snapshot: dhcp reset, manual exact, own adapter excluded, round trip",
					entries.Count == 2 && restore.Contains("-InterfaceAlias 'Wi-Fi' -ResetServerAddresses")
					&& restore.Contains("-InterfaceAlias 'Ethernet' -ServerAddresses @('1.1.1.1','8.8.8.8')")
					&& DnsSnapshot.Parse(DnsSnapshot.Serialize(entries)).Count == 2
					&& DnsSnapshot.IsCgnat("100.64.240.99") && !DnsSnapshot.IsCgnat("192.168.1.1")
					&& DnsSnapshot.UsableUplinkDns(new System.Collections.Generic.List<string> { "100.64.240.99", "1.1.1.1" }).Count == 1);
				var proxy = ProxySnapshot.Parse("proxy|1|127.0.0.1:20809|");
				Ok("proxy snapshot: parse, stale dead localhost only, live/remote untouched",
					proxy.Enabled && ProxySnapshot.IsStale(proxy, p => false) && !ProxySnapshot.IsStale(proxy, p => true)
					&& !ProxySnapshot.IsStale(ProxySnapshot.Parse("proxy|1|203.0.113.9:8080|"), p => false)
					&& ProxySnapshot.Endpoint("socks=127.0.0.1:1080").Value.Port == 1080);
				string ovpnText = "client\ndev tun\nproto udp\nremote nl-free-1.protonvpn.net 1194\nverify-x509-name nl-free-1.protonvpn.net name\ndata-ciphers AES-256-GCM:AES-128-GCM\nauth SHA256\n<ca>\n-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----\n</ca>\n<auth-user-pass>\nuser1\npass1\n</auth-user-pass>\n";
				var ovpn = OvpnPlan.Parse(ovpnText);
				string sbCfg = OvpnPlan.SingBoxConfig(ovpn, 10895);
				Ok("openvpn engine: .ovpn -> sing-box openvpn-client endpoint, auth, ciphers, socks inbound",
					ovpn != null && ovpn.Host == "nl-free-1.protonvpn.net" && sbCfg.Contains("\"type\":\"openvpn-client\"")
					&& sbCfg.Contains("\"username\":\"user1\"") && sbCfg.Contains("AES-256-GCM")
					&& sbCfg.Contains("\"listen_port\":10895") && OvpnPlan.Parse("junk") == null
					&& OvpnPlan.Parse("client\nremote x.example.com 1194\n") == null); // no CA -> rejected
			}

			{
				string tbOvpn = TunnelBearPlan.BuildOvpn("client\ndev tun0\nproto udp\nremote nl.lazerpenguin.com 443\nca CACertificate.crt\ncert UserCertificate.crt\nauth-user-pass\ncipher AES-256-GCM\nauth SHA256\nkeysize 256\n",
					"CA-PEM", "CERT-PEM", "KEY-PEM", "a@b.c", "secret");
				Ok("tunnelbear: login body, token parse, bundle ovpn inline ca/cert/key/auth, ghostbear not claimed",
					TunnelBearPlan.LoginBody("a@b.c", "p\"w").Contains("grant_type")
					&& TunnelBearPlan.ParseToken("{\"access_token\":\"abcdefgh123\"}") == "abcdefgh123"
					&& tbOvpn.Contains("<ca>") && tbOvpn.Contains("remote nl.lazerpenguin.com 443")
					&& tbOvpn.Contains("<auth-user-pass>") && !tbOvpn.Contains("keysize")
					&& TunnelBearPlan.BuildOvpn("client\nremote nl.lazerpenguin.com 443\n", null, null, null, "a@b.c", "x") == null
					&& TunnelBearPlan.RelayName("TunnelBear Netherlands.ovpn") == "Netherlands"
					&& TunnelBearPlan.GhostNote.Contains("نیست"));
			}

			// ---------- batch 3 ----------
			{
				string root3 = Root();
				string eng3 = Src(root3, "src/app/Rah/Engines.cs"), form3 = Src(root3, "src/app/Rah/MainForm.cs"), orb3 = Src(root3, "src/app/Rah/OrbitView.cs"), fnet3 = Src(root3, "src/app/Rah/FenixNet.cs");
				// 1) Fenix pass renewal: a failed renewal is retried after 15 s (was a whole minute: E184 at 05:54 left an expiring pass under Ghostunnel)
				Ok("fenix renew: retry after 15 s when the renewal failed, normal check every 60 s; wired into the renew loop",
					FenixPlan.RenewWaitMs(false) == 60000 && FenixPlan.RenewWaitMs(true) == 15000 && FenixPlan.RenewRetryMs < FenixPlan.RenewCheckMs
					&& eng3.Contains("bool failed = false;\n\t\t\twhile (!ct.IsCancellationRequested && !disposed)") && eng3.Contains("await Task.Delay(FenixPlan.RenewWaitMs(failed), ct);")
					&& eng3.Contains("failed = np == null;") && !eng3.Contains("await Task.Delay(60000, ct);\n\t\t\t\tif (!FenixPlan.RenewDue("));
				Ok("fenix renew: still swaps the engine (a pass that runs out kills new CONNECTs), stamps the swap, logs the full E184 cause",
					eng3.Contains("oldFenix?.Dispose(); // outside lock") && eng3.Contains("proc = new Proc(Paths.Engine(exe), args, \"aether-\" + Name); EngineSwapAt = DateTime.UtcNow; }")
					&& eng3.Contains("(FenixNet.LastErrorDetail != null ? \" (\" + FenixNet.LastErrorDetail + \")\" : \"\")")
					&& fnet3.Contains("LastErrorDetail = GhostPlan.ExceptionText(e); return (null, FenixPlan.ServerErr);") && fnet3.Contains("LastErrorDetail = null;\n\t\t\tvar (access, code) = await AccessAsync(false, ct, accountId);"));
				Ok("E301 log names the Ghostunnel intermediate, its engine state and a recent pass swap",
					form3.Contains("+ \" — «متصل ولی داده رد نمی‌کند»؛ پایش پیوسته و ترمیم خودکار\" + (tunnel.Active?.ChainNote ?? \"\"));")
					&& eng3.Contains("return GhostPlan.ChainNote(up.Name, up.proc != null && !up.proc.Exited, swap.HasValue ? (DateTime.UtcNow - swap.Value).TotalSeconds : (double?)null);")
					&& eng3.Contains("var up = chainUp; if (up == null) return \"\";"));
				// 2) owner UI rule (Android d368676): the gate greys only the sun; methods / chips / menus are never disabled
				Ok("ui: sun locked only while idle with a closed gate",
					ModeSettings.SunLocked("x", true) && !ModeSettings.SunLocked("x", false) && !ModeSettings.SunLocked(null, true)
					&& form3.Contains("sunLocked = ModeSettings.SunLocked(g, shownState == State.Off && tunnel == null && !busy);") && form3.Contains("orbit.Locked = sunLocked && !on && !orbit.Busy;")
					&& orb3.Contains("var glowC = Locked ? Color.FromArgb(150, 150, 150)") && form3.Contains("Locked ? Color.FromArgb(110, Theme.Dim)"));
				Ok("ui: chips / mode / options never disabled — not while connecting, connected or disconnecting; no «اول قطع کنید»",
					!form3.Contains("mode.Enabled = region.Enabled = false") && !form3.Contains("mode.Enabled = false") && !form3.Contains("SetOptsEnabled(") && !form3.Contains(".Enabled = !busy")
					&& !form3.Contains("وسط اتصال نمی‌شود روش را عوض کرد") && !form3.Contains("اول قطع کنید") && !form3.Contains("برای تغییر تنظیمات اول اتصال را قطع کنید")
					&& !form3.Contains("if (mode.Enabled) mode.SelectedIndex") && form3.Contains("finally { busy = false; }") && form3.Contains("finally { busy = false; stopping = false; }"));
				Ok("item 6: Ghostunnel country / protocol change while live reconnects a Ghostunnel connection; idle or other method = next connect",
					ModeSettings.ReconnectOnSetting(true, true) && !ModeSettings.ReconnectOnSetting(false, true) && !ModeSettings.ReconnectOnSetting(true, false));
				Ok("item 6 wiring: both Ghostunnel settings call ReconnectForGhostSetting (ConnectLoop through Exclusive), Ghost / Ghost branch / WARP-through-Ghost count",
					System.Text.RegularExpressions.Regex.Matches(form3, @"_ = ReconnectForGhostSetting\(""Ghostunnel: (کشور|پروتکل) ").Count == 2
					&& form3.Contains("if (!ModeSettings.ReconnectOnSetting(live, usesGhost)) { Log(what + \" (از اتصال بعدی)\"); return; }")
					&& form3.Contains("(act.Ghost || act.GhostBranch || act.GhostUp != null)") && form3.Contains("await Exclusive(ct => ConnectLoop(false, ct));\n\t}\n\tvoid GhostTransportChanged()"));
				Ok("ui: a pick while live switches cleanly when its gate is open, keeps the connection when closed; idle = select; same = drawer",
					ModeSettings.OnPick(true, true, true) == ModeSettings.PickAction.ToggleDrawer && ModeSettings.OnPick(true, false, false) == ModeSettings.PickAction.ToggleDrawer
					&& ModeSettings.OnPick(false, false, true) == ModeSettings.PickAction.Select && ModeSettings.OnPick(false, false, false) == ModeSettings.PickAction.Select
					&& ModeSettings.OnPick(false, true, true) == ModeSettings.PickAction.Switch && ModeSettings.OnPick(false, true, false) == ModeSettings.PickAction.SelectKeep);
				{
					int iP = form3.IndexOf("async Task PickMethod(int m, bool drawer,"), iSel = form3.IndexOf("mode.SelectedIndex = m;", iP), iGate = form3.IndexOf("gate = Gate();", iP),
						iSw = form3.IndexOf("case ModeSettings.PickAction.Switch:", iP), iEx = form3.IndexOf("await Exclusive(ct => ConnectLoop(false, ct));", iP), iKeep = form3.IndexOf("case ModeSettings.PickAction.SelectKeep:", iP);
					Ok("ui wiring: planets and chips go through PickMethod; new pick selected before the gate is read; switch = Exclusive(ConnectLoop) (old flow cancelled / torn down first)",
						iP > 0 && iSel > iP && iGate > iSel && iSw > iGate && iEx > iSw && iKeep > iEx
						&& form3.Contains("bool live = wantConnected && !stopping && (tunnel != null || busy || flowCts != null);")
						&& form3.Contains("switch (ModeSettings.OnPick(intent, same, live, gate == null, tunnelMode == m))")
						&& form3.Contains("orbit.PlanetClicked += async (m, right) => { drawerLeft = right; await PickMethod(m, true, ModeSettings.PickIntent.Single); };") && form3.Contains("orbit.PlanetDoubleClicked") && form3.Contains("ch.Click += async (s, e) => await PickMethod(((Chip)s).Index, false);")
						&& form3.Contains("if (await ConnectOnce(true, ct, underBlocker: underBlocker)) return;") && form3.Contains("if (tunnel != null) await TeardownAsync(quiet: true);\n\t\t\tawait WaitForNetworkAsync(ct, force: false);"));
				}
				// 3) every selectable method opens its own settings section (field: Windscribe planet → «تنظیم جداگانه ندارد» + empty drawer)
				var want = new Dictionary<Mode, string> { [Mode.Auto] = ModeSettings.None, [Mode.Foreign] = ModeSettings.None, [Mode.WireGuard] = ModeSettings.Routes, [Mode.Masque] = ModeSettings.Routes,
					[Mode.Psiphon] = ModeSettings.Region, [Mode.Direct] = ModeSettings.Opts, [Mode.Hybrid] = ModeSettings.Routes, [Mode.Free] = ModeSettings.Free,
					[Mode.Tor] = ModeSettings.Tor, [Mode.Fenix] = ModeSettings.Fenix, [Mode.Ghostunnel] = ModeSettings.Ghost, [Mode.Windscribe] = ModeSettings.Wg, [Mode.Proton] = ModeSettings.Wg, [Mode.Veilora] = ModeSettings.Veil, [Mode.SmartAi] = ModeSettings.Free, [Mode.VpnGate] = ModeSettings.VpnGate, [Mode.TunnelBear] = ModeSettings.Wg }; // Veilora deferred: no section; SmartAi shares Free hub section
				var bad = ((Mode[])Enum.GetValues(typeof(Mode))).Where(m => !want.ContainsKey(m) || ModeSettings.SectionFor(m) != want[m]).ToList();
				Ok("ui: mode id → settings section (every mode mapped; only Auto / Foreign / deferred Veilora have none)", bad.Count == 0 && want.Count == Enum.GetValues(typeof(Mode)).Length, string.Join(",", bad));
				Ok("ui: Ghostunnel / free-config exits open their sections too (route lists)",
					ModeSettings.Sections(Mode.WireGuard, new[] { "ghost" }).SequenceEqual(new[] { ModeSettings.Routes, ModeSettings.Ghost })
					&& ModeSettings.Sections(Mode.Direct, new[] { "free", "ghost" }).SequenceEqual(new[] { ModeSettings.Opts, ModeSettings.Free, ModeSettings.Ghost })
					&& ModeSettings.Sections(Mode.Auto, null).Count == 0 && ModeSettings.Sections(Mode.Ghostunnel, new[] { "ghost" }).Count == 1
					&& Methods.WarpRoutes.Any(o => o.Id == GhostPlan.Id) && form3.Contains("ghShown = ghLogin != null && secs.Contains(ModeSettings.Ghost);")
					&& form3.Contains("wgShown = wgSite != null && ws != null && secs.Contains(ModeSettings.Wg);") && form3.Contains("torShown = torCombo != null && secs.Contains(ModeSettings.Tor);")
					&& form3.Contains("fxShown = fxLogin != null && secs.Contains(ModeSettings.Fenix);"));
				{
					int iMove = form3.IndexOf("var move = new System.Collections.Generic.List<Control>"), iEnd = form3.IndexOf("SuspendLayout(); body.SuspendLayout();", iMove);
					string mv = iMove > 0 && iEnd > iMove ? form3.Substring(iMove, iEnd - iMove) : "";
					var rows = new Dictionary<string, string[]> {
						["wg"] = new[] { "wgCountryLbl", "wgCountry", "wgCountryDesc", "wgSiteLbl", "wgSite", "wgSiteDesc", "wgImpLbl", "wgImpDesc", "wgClear" },
						["veil"] = new[] { "vlPickLbl", "vlPick", "vlPickDesc", "vlCdnLbl", "vlCdn", "vlCdnDesc", "vlSiteLbl", "vlSite", "vlSiteDesc", "vlQuotaLbl", "vlQuota", "vlImpLbl", "vlImpDesc", "vlClear" },
						["ghost"] = new[] { "ghLbl", "ghLogin", "ghDesc", "ghCountryLbl", "ghCountry", "ghCountryDesc", "ghTransportLbl", "ghTransport", "ghTransportDesc", "ghQuotaLbl", "ghQuota" },
						["fenix"] = new[] { "fxLbl", "fxLogin", "fxDesc", "fxCountryLbl", "fxCountry", "fxCountryDesc", "fxAcctLbl", "fxAcct", "fxBtnLbl", "fxQuota", "fxRemove" },
						["tor"] = new[] { "torLbl", "torCombo", "torDesc", "torBrLbl", "torBridges" }, ["free"] = new[] { "freeLbl", "freeCombo", "freeDesc" }, ["region"] = new[] { "region" },
						["opts"] = new[] { "optBranchLbl", "optBranch", "optBranchDesc", "optStratLbl", "optStrat", "optStratDesc" } };
					var missing = rows.SelectMany(kv => kv.Value.Where(c => !System.Text.RegularExpressions.Regex.IsMatch(mv, "\\b" + c + "\\b")).Select(c => kv.Key + ":" + c)).ToList();
					Ok("ui: every section's controls live in the settings drawer (body move list; Windscribe / Proton rows were left on the form = empty drawer top-right)", mv.Length > 0 && missing.Count == 0, string.Join(",", missing));
				}
				Ok("ui: a pick opens that method's settings; «no settings» only for methods without any",
					form3.Contains("if (drawer) drawerOn = has;") && form3.Contains("if (!same) mode.SelectedIndex = m;") && form3.Contains("drawerOn = !drawerOn && has; if (!has) Log(\"این روش تنظیم جداگانه ندارد\");")
					&& form3.Contains("if (drawerOn && content <= 0) { drawerOn = false; body.Visible = false; if (!ModeSettings.HasSettings((Mode)Math.Max(0, mode.SelectedIndex))) Log(\"این روش تنظیم جداگانه ندارد\"); }")
					&& !ModeSettings.HasSettings(Mode.Auto) && !ModeSettings.HasSettings(Mode.Foreign) && ModeSettings.HasSettings(Mode.Windscribe) && ModeSettings.HasSettings(Mode.Proton) && ModeSettings.HasSettings(Mode.Ghostunnel) && ModeSettings.HasSettings(Mode.Veilora) && ModeSettings.HasSettings(Mode.VpnGate));
				Ok("ui: header shows the connected method, and the selected one when a closed gate kept the connection",
					ModeSettings.HeaderTitle("Ghostunnel", 10, 11, "Windscribe") == "Ghostunnel • اتصال بعدی: Windscribe" && ModeSettings.HeaderTitle("Ghostunnel", 10, 10, "Ghostunnel") == "Ghostunnel"
					&& ModeSettings.HeaderTitle("", 10, 11, "Windscribe") == "" && ModeSettings.HeaderTitle("WARP", -1, 3, "MASQUE") == "WARP"
					&& form3.Contains("orbit.Method = on ? UiText.Isolate(ModeSettings.HeaderTitle(method.Text, tunnelMode,") && form3.Contains("tunnelMode = mi;"));
			}


			// ---------- Veilora (13): official site in-app, subscription link captured automatically, VLESS+XHTTP+Reality ----------
			{
				string vu = "11111111-2222-3333-4444-555555555555", pbk = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
				string vde = "vless://" + vu + "@de1.example.net:443?encryption=none&security=reality&sni=www.microsoft.com&fp=chrome&pbk=" + pbk + "&sid=a1b2&type=xhttp&path=%2Fveil&host=de1.example.net&mode=auto&flow=xtls-rprx-vision&extra=%7B%22xPaddingBytes%22%3A%22100-1000%22%7D#\U0001F1E9\U0001F1EA Germany 1";
				string vnl = "vless://" + vu + "@cdn-nl.example.net:443?encryption=none&security=reality&sni=www.microsoft.com&fp=chrome&pbk=" + pbk + "&sid=c3d4&type=xhttp&path=%2Fveil&mode=auto#NL CDN 1";
				string vus = "vless://" + vu + "@us1.example.net:443?encryption=none&security=reality&sni=www.microsoft.com&fp=chrome&pbk=" + pbk + "&sid=e5f6&type=tcp&flow=xtls-rprx-vision#\U0001F1FA\U0001F1F8 United States 1";
				string vir = "vless://" + vu + "@ir1.example.net:443?encryption=none&security=reality&sni=www.microsoft.com&pbk=" + pbk + "&type=xhttp&path=%2Fveil#IR Tehran";
				string vbody = vde + "\n" + vnl + "\n" + vus + "\n" + vir + "\ntrojan://pw@x.example.net:443?security=tls#trojan skipped\n";
				var vs = VeilPlan.ParseServers(vbody);
				Ok("veil parse: VLESS only, flag/name/code countries, CDN + XHTTP-Reality flags",
					vs.Count == 4 && vs[0].Cc == "DE" && vs[0].Name == "Germany 1" && vs[0].XhttpReality && !vs[0].IsCdn
					&& vs[1].Cc == "NL" && vs[1].IsCdn && vs[2].Cc == "US" && !vs[2].XhttpReality && vs[3].Cc == "IR",
					string.Join(",", vs.Select(s => s.Name + "/" + s.Cc + "/" + s.IsCdn)));
				Ok("veil parse: whole-base64 subscription body",
					VeilPlan.ParseServers(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(vbody))).Count == 4);
				Ok("veil rank auto: CDN off = direct XHTTP-Reality first, IR dropped; CDN on = CDN variant first",
					VeilPlan.Ranked(vs, "", false).Select(s => s.Name).SequenceEqual(new[] { "Germany 1", "United States 1", "NL CDN 1" })
					&& VeilPlan.Ranked(vs, "", true).Select(s => s.Name).SequenceEqual(new[] { "NL CDN 1", "Germany 1", "United States 1" }));
				Ok("veil rank pick: country / exact server beat the CDN toggle",
					VeilPlan.Ranked(vs, "CC:US", true)[0].Name == "United States 1"
					&& VeilPlan.Ranked(vs, "SRV:NL CDN 1", false)[0].Name == "NL CDN 1"
					&& VeilPlan.NormalizePick("cc:de") == "CC:DE" && VeilPlan.NormalizePick("junk") == "" && VeilPlan.NormalizePick("CC:DEU") == "");
				var vopts = VeilPlan.PickOptions(vs, "CC:DE");
				Ok("veil pick options: auto, countries, named servers (CDN marked); known-cache round trip",
					vopts[0].Id == "" && vopts.Any(o => o.Id == "CC:NL") && vopts.Any(o => o.Id == "SRV:NL CDN 1" && o.Title.Contains("CDN"))
					&& VeilPlan.ParseKnown(vs.Select(VeilPlan.KnownLine)).Select(s => s.Name).SequenceEqual(vs.Select(s => s.Name)));
				Ok("veilora sub host capture", VeilPlan.IsSubscriptionUrl("https://sub.veilora.net/abc123token") && VeilPlan.IsSubscriptionUrl("https://my.veilora.net/sub/abc123") && !VeilPlan.IsSubscriptionUrl("https://evil.example/sub/abc123") && !VeilPlan.IsSubscriptionUrl("https://user@sub.veilora.net/abc123"));
			var vq = VeilPlan.ParseUserinfo("upload=1073741824; download=4294967296; total=10737418240; expire=1893456000");
				Ok("veil quota: subscription-userinfo used/total/expire + Ghost-style text; gone when used up or expired",
					vq != null && vq.Used == 5368709120L && vq.Total == 10737418240L && vq.Expire == 1893456000
					&& (VeilPlan.QuotaText(vq, 0) ?? "").Contains("5 از 10") && (VeilPlan.QuotaText(vq, 0) ?? "").Contains("2030-01-01")
					&& VeilPlan.QuotaGone(new VeilPlan.QuotaInfo { Used = 10, Total = 10 }, 0)
					&& VeilPlan.QuotaGone(new VeilPlan.QuotaInfo { Used = 0, Total = 10, Expire = 100 }, 200)
					&& !VeilPlan.QuotaGone(vq, 0) && VeilPlan.ParseUserinfo("") == null && VeilPlan.ParseUserinfo("junk") == null
					&& VeilPlan.HeaderValue("HTTP/1.1 200 OK\r\nSubscription-Userinfo: upload=1; total=2\r\n\r\n", "subscription-userinfo") == "upload=1; total=2");
				Ok("veil subscription url: veilora.net sub shapes only; look-alikes, http, plain pages refused",
					VeilPlan.IsSubscriptionUrl("https://my.veilora.net/sub/abc123token")
					&& VeilPlan.IsSubscriptionUrl("https://my.veilora.net/api/subscription/abc123token")
					&& VeilPlan.IsSubscriptionUrl("https://veilora.net/sub?token=abc123")
					&& !VeilPlan.IsSubscriptionUrl("https://my.veilora.net/sub")
					&& !VeilPlan.IsSubscriptionUrl("https://my.veilora.net/dashboard")
					&& !VeilPlan.IsSubscriptionUrl("http://my.veilora.net/sub/abc123token")
					&& !VeilPlan.IsSubscriptionUrl("https://veilora.net.evil.example/sub/abc123token")
					&& !VeilPlan.IsSubscriptionUrl("https://notveilora.net/sub/abc123token"));
				Ok("veil official site only: veilora.net https (+ captcha); social sign-in refused, no UA spoofing",
					VeilPlan.OfficialUrl("https://my.veilora.net/login") && VeilPlan.OfficialUrl("https://veilora.net/")
					&& !VeilPlan.OfficialUrl("https://veilora.net.evil.example/") && !VeilPlan.OfficialUrl("http://my.veilora.net/")
					&& VeilPlan.SocialBlocked("https://accounts.google.com/o/oauth2") && VeilPlan.SocialText.Contains("گوگل"));
				string vcfg = VeilPlan.XrayConfig(VeilPlan.Ranked(vs, "", false));
				Ok("veil xray: SOCKS 10895 -> leastLoad balancer v-0.. + observatory, DoH, xhttp extra kept, vision flow dropped on xhttp, no link inside",
					vcfg != null && vcfg.Contains("\"port\":10895") && vcfg.Contains("\"balancerTag\":\"veil\"") && vcfg.Contains("\"fallbackTag\":\"v-0\"")
					&& vcfg.Contains("\"network\":\"xhttp\"") && vcfg.Contains("\"security\":\"reality\"") && vcfg.Contains("\"extra\":{\"xPaddingBytes\":\"100-1000\"}")
					&& !VeilPlan.Outbound(vs[0], "v-0").Contains("xtls-rprx-vision") && VeilPlan.Outbound(vs[2], "v-1").Contains("xtls-rprx-vision")
					&& vcfg.Contains("https://1.1.1.1/dns-query") && !vcfg.Contains("my.veilora.net/sub") && VeilPlan.Port == 10895
					&& VeilPlan.XrayConfig(new List<VeilPlan.Server>()) == null);
				Ok("veil errors E210-E214 (E195-E199 stay retired)",
					VeilPlan.LoginNeeded == "E210" && VeilPlan.FetchDown == "E211" && VeilPlan.NoServer == "E212"
					&& VeilPlan.Quota == "E213" && VeilPlan.TransportDown == "E214"
					&& VeilPlan.StatusError(401) == "E210" && VeilPlan.StatusError(429) == "E213" && VeilPlan.StatusError(500) == "E211"
					&& err.Contains("VeilLogin         = VeilPlan.LoginNeeded") && !err.Contains("\"E195\""));
				Ok("gate: Veilora enabled — gate opens only with its captured subscription; text recognised",
					ConnectGate.For(Mode.Veilora, true, true, "snowflake", "", 0, false) == ConnectGate.VeilText
					&& ConnectGate.For(Mode.Veilora, false, false, "snowflake", "", 0, true) == null
					&& VeiloraFeature.Enabled
					&& ConnectGate.VeilText.Contains("Veilora") && ConnectGate.IsGateText(ConnectGate.VeilText));
				Methods.Apply(new[] { "veilora.pick=CC:DE", "veilora.cdn=1" });
				Ok("veil settings round trip (methods.txt; the link itself is never there)",
					Methods.VeilPick == "CC:DE" && Methods.VeilCdn && Methods.Lines().Contains("veilora.pick=CC:DE") && Methods.Lines().Contains("veilora.cdn=1")
					&& !Methods.Lines().Any(l => l.Contains("veilora.net/sub")));
				Methods.Apply(new[] { "veilora.pick=", "veilora.cdn=0" });
				string vnet = Src(root, "src/app/Rah/VeilNet.cs"), vforms = Src(root, "src/app/Rah/VeilForms.cs");
				Ok("veil wiring: engines fetch direct, uplink race on E211 only, tunnel direct; form rows + gate; DPAPI link, never logged, no manual import",
					eng.Contains("if (m == Mode.Veilora)") && eng.Contains("if (Veil) return await RunVeilAsync(ct);")
					&& eng.Contains("await VeilNet.ConnectAsync(0, FreeLog, ct, Port)")
					&& eng.Contains("code == VeilPlan.FetchDown") && eng.Contains("await VeilNet.ConnectAsync(winner.Port, FreeLog, ct, Port);")
					&& form.Contains("vlPick = OptCombo") && form.Contains("VeilForms.TryOpenSite(this,") && form.Contains("VeilNet.HasSubscription);")
					&& form.Contains("(\"Veilora\", 13)")
					// deferred: chip + mode-name list filter Veilora out, and no candidate is created for it
					&& form.Contains("chipDefs = chipDefs.Where(d => d.M != (int)Mode.Veilora).ToArray()")
					&& form.Contains("static readonly string[] ModeNames = AllModeNames;")
					&& eng.Contains("if (VeiloraFeature.Enabled && File.Exists(Paths.Engine(\"xray.exe\"))) l.Add(new Candidate(Mode.Veilora)); return l;")
					&& vnet.Contains("ProtectedData.Protect(Encoding.UTF8.GetBytes(url.Trim()), Entropy, DataProtectionScope.CurrentUser)")
					&& vnet.Contains("subscription-userinfo") && !vnet.Contains("Report(link") && !vnet.Contains("Report(\"Veilora: \" + link")
					&& vforms.Contains("VeilPlan.IsSubscriptionUrl(e.Uri)") && vforms.Contains("AddScriptToExecuteOnDocumentCreatedAsync(CaptureJs)") && vforms.Contains("input:not([type=password])")
					&& !vforms.Contains("UseSystemPasswordChar") && !form.Contains("VeilImport") && !vforms.Contains("Paste"));
			}

			{ // debug P1 wiring asserts
				string zzp1gnet = Src(root, "src/app/Rah/GhostNet.cs"), zzp1fnet = Src(root, "src/app/Rah/FenixNet.cs"), zzp1wgs = Src(root, "src/app/Rah/WgStore.cs"), zzp1meth = Src(root, "src/app/Rah/Methods.cs");
				Ok("p1: ghost api cancel closes socket; fenix servers cancellable; free final bounded; fenix renew survives; log file fallback; store/settings errors surfaced",
					zzp1gnet.Contains("using var reg = t.Register(() => { try { tcp.Close(); }")
					&& zzp1fnet.Contains("h.GetAsync(FenixPlan.ServerList, ct)")
					&& eng.Contains("budget.TotalMs / 1000.0 + 30") 
					&& eng.Contains("حلقهٔ تمدید بلیت خطا داد")
					&& form.Contains("closing/disposed must not lose teardown logs")
					&& zzp1wgs.Contains("LastStoreError") && zzp1wgs.Contains("if (LastStoreError != null) return -2;")
					&& zzp1meth.Contains("LastSettingsError") && zzp1meth.Contains("internal static bool Save()"));
			}
			{ // debug 5b wiring asserts: corrupt stores (fenix/ghost/browser/wg) + browser overall deadline
				string zz5bf = Src(root, "src/app/Rah/FenixNet.cs"), zz5bg = Src(root, "src/app/Rah/GhostNet.cs"),
					zz5bb = Src(root, "src/app/Rah/BrowserStore.cs"), zz5bw = Src(root, "src/app/Rah/WgStore.cs"),
					zz5bbf = Src(root, "src/app/Rah/BrowserForms.cs");
				Ok("5b: fenix/ghost corrupt store not overwritten, surfaced, sign-out recovers",
					zz5bf.Contains("if (LastStoreError != null) return false; // debug 5b: corrupt fenix store kept untouched")
					&& zz5bf.Contains("acc.List.Count == 0 ? \"ذخیره‌گاه حساب‌های فایرفاکس خوانا نیست")
					&& zz5bf.Contains("if (!Save(acc)) return LastStoreError")
					&& zz5bg.Contains("if (LastStoreError != null) return false; // debug 5b: corrupt ghost store kept untouched")
					&& zz5bg.Contains("t == null ? \"ذخیره‌گاه توکن Ghostunnel خوانا نیست")
					&& zz5bg.Contains("if (!Save(dev)) return LastStoreError"));
				Ok("5b: browser/wg corrupt store not rewritten away",
					zz5bb.Contains("if (BrowserPlan.StoreWriteBlocked(problems)) // debug 5b: corrupt store is not absent")
					&& zz5bb.Contains("if (BrowserPlan.StoreWriteBlocked(problems)) // debug 5b: deleting would rewrite")
					&& zz5bw.Contains("if (l.Count == 0) { cache.Remove(s.Id); LastStoreError = s.Id + \": corrupt\";"));
				Ok("5b: browser leak stage shares the 240s open deadline",
					zz5bbf.Contains("var leak = await LeakTestAsync(facts, openSw); // debug 5b")
					&& zz5bbf.Contains("int Cap(int ms) => (int)BrowserPlan.OpenStageTimeoutMs(openSw.ElapsedMilliseconds, ms); // debug 5b")
					&& zz5bbf.Contains("var done = await Task.WhenAny(t, Task.Delay(Math.Max(1, Cap(ms))));")
					&& zz5bbf.Contains("NavigateAndWait(dead.CoreWebView2, BrowserPlan.TraceUrl, Cap(12000))")
					&& zz5bbf.Contains("NavigateAndWait(cw, BrowserPlan.TraceUrl, Cap(30000))")
					&& zz5bbf.Contains("Controls.Add(leakView); Controls.Add(cover); cover.BringToFront();"));
			}
			Console.WriteLine(fail == 0 ? "ALL OK" : $"{fail} FAILED");
			return fail == 0 ? 0 : 1;
		}
	}
}
