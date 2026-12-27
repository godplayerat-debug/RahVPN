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

		/// <summary>A fake tor control port: checks the cookie, answers SETEVENTS, sends STREAM events; TorControl must count only user SUCCEEDED ones.</summary>
		static void TorControlFake(byte[] cookie)
		{
			var dir = Path.Combine(Path.GetTempPath(), "rah-ft-ctl-" + Environment.ProcessId); Directory.CreateDirectory(dir);
			File.WriteAllBytes(TorPlan.CookieFile(dir), cookie);
			var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start();
			int port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
			var go = new System.Threading.ManualResetEventSlim(false); string authSeen = null;
			var srv = System.Threading.Tasks.Task.Run(() =>
			{
				using var c = l.AcceptTcpClient(); var s = c.GetStream();
				var rd = new StreamReader(s, System.Text.Encoding.ASCII); var w = new StreamWriter(s, System.Text.Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
				authSeen = rd.ReadLine(); w.WriteLine(authSeen == TorPlan.AuthLine(cookie).TrimEnd() ? "250 OK" : "515 Authentication failed");
				if (rd.ReadLine() == "SETEVENTS STREAM") w.WriteLine("250 OK");
				go.Wait(5000);
				w.WriteLine("650 STREAM 1 NEW 0 www.cloudflare.com:443 PURPOSE=USER");
				w.WriteLine("650 STREAM 1 SUCCEEDED 4 104.16.123.96:443 PURPOSE=USER");
				w.WriteLine("650 STREAM 2 SUCCEEDED 4 1.2.3.4:9001 PURPOSE=DIR_FETCH");
				w.WriteLine("650 STREAM 3 SUCCEEDED 5 1.1.1.1:443");
				System.Threading.Thread.Sleep(300);
			});
			var (ctl, why) = TorControl.OpenAsync(port, TorPlan.CookieFile(dir), 3000, System.Threading.CancellationToken.None).GetAwaiter().GetResult();
			Ok("tor control: cookie auth + SETEVENTS", ctl != null && ctl.Live && ctl.Streams == 0, why ?? "");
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
			Ok("REPRO test7: fenix xray resolves Fastly host via DoH IP literal after TUN hijacks system DNS", xc.Contains("\"dns\": { \"servers\": [ \"https://1.1.1.1/dns-query\", \"localhost\" ], \"queryStrategy\": \"UseIPv4\" }"));
			Ok("fenix xray outbound domainStrategy UseIPv4 (never an AAAA for the Fastly host)", xc.Contains("\"tag\": \"fenix\", \"domainStrategy\": \"UseIPv4\""));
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
			Ok("quota text", FenixPlan.QuotaText("53687091200", "42949672960") == "40 گیگابایت از 50 گیگابایت مانده" && FenixPlan.QuotaText(null, null) == null && FenixPlan.QuotaText("53687091200", null) == "سهمیه 50 گیگابایت");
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
				&& acc2.List[0].QuotaLine == "40 گیگابایت از 50 گیگابایت مانده" && acc2.List[1].QuotaLine == "سهمیه خوانده نشده"
				&& !FenixPlan.AccountsText(acc).Contains("password"));
			Ok("fenix accounts legacy single-account migration", FenixPlan.ParseAccounts(FenixPlan.StoreText(tk)) is var lg && lg.List.Count == 1 && lg.Active.Tok.Access == "A1" && lg.Active.Label == "حساب 1");
			Ok("fenix accounts remove active -> next active", FenixPlan.Remove(acc2, acc2.ActiveId) && acc2.List.Count == 1 && acc2.Active.Label == "b@example.com" && acc2.ActiveId == acc2.List[0].Id && !FenixPlan.Remove(acc2, "nope"));
			Ok("fenix profile email + label", FenixPlan.ProfileEmail("{\"email\":\"x@y.z\"}") == "x@y.z" && FenixPlan.ProfileEmail("{}") == null
				&& FenixPlan.AccountLabel("x@y.z", 0) == "x@y.z" && FenixPlan.AccountLabel(null, 1) == "حساب 2" && FenixPlan.ProfileUrl == "https://profile.accounts.firefox.com/v1/profile");

			// ---------- wiring (read as text) ----------
			var root = Root();
			string mode = Src(root, "src/app/Rah/Mode.cs"), form = Src(root, "src/app/Rah/MainForm.cs"), eng = Src(root, "src/app/Rah/Engines.cs"),
				err = Src(root, "src/app/Rah/Errors.cs"), wf = Src(root, ".github/workflows/rahvpn.yml"), proj = Src(root, "src/app/RahVPN.csproj"), meth = Src(root, "src/app/Rah/Methods.cs");
			Ok("mode enum", mode.Contains("Hybrid, Free, Tor, Fenix, Ghostunnel, Route64 }"));
			Ok("mode names", form.Contains("\"Tor (Snowflake / obfs4 / meek)\", \"VPN فایرفاکس (حساب موزیلا)\", \"Ghostunnel (با واسط)\", \"route64 (خروجی IPv6 با واسط)\" };"));
			Ok("engines tor", eng.Contains("if (m == Mode.Tor)") && eng.Contains("RunTorAsync(ct)") && eng.Contains("TorPlan.Torrc("));
			Ok("engines tor cwd = engines\\tor (relative PtExec)", eng.Contains("WorkingDirectory = Path.GetDirectoryName(exe)") && eng.Contains("TorPlan.Torrc(bridges, data, geo, Port)") && eng.Contains("Path.Combine(Path.GetDirectoryName(torExe), TorPlan.PtExec)"));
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
			Ok("ghost errors", GhostPlan.StatusError(422, "data_limit") == GhostPlan.Quota && GhostPlan.StatusError(401, "invalid_credentials") == GhostPlan.LoginNeeded
				&& GhostPlan.StatusError(422, "device_limit") == GhostPlan.DeviceLimit && GhostPlan.StatusError(401, "two_factor_required") == GhostPlan.TwoFactor);
			var gservers = GhostPlan.ParseServers("{\"data\":[{\"id\":3,\"name\":\"Singapore 1\",\"country\":{\"code\":\"SG\"},\"city\":\"Singapore\",\"allowed\":true,\"available\":true,\"load\":25,\"transports\":[{\"protocol\":\"wireguard\",\"host\":\"203.0.113.5\",\"port\":51820},{\"protocol\":\"reality\",\"host\":\"203.0.113.5\",\"port\":443}]},{\"id\":4,\"name\":\"Sydney 1\",\"country\":{\"code\":\"AU\"},\"allowed\":true,\"available\":true,\"load\":5,\"transports\":[{\"protocol\":\"reality\",\"host\":\"203.0.113.6\",\"port\":443}]},{\"id\":5,\"name\":\"Premium\",\"country\":{\"code\":\"SG\"},\"allowed\":false,\"available\":true,\"load\":1,\"transports\":[{\"protocol\":\"reality\",\"host\":\"x\",\"port\":443}]}]}");
			var (gsrv, gtr) = GhostPlan.Pick(gservers, "");
			Ok("ghost pick reality SG first", gservers.Count == 2 && gsrv.Id == 3 && gtr == "reality");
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
			Ok("ghost wiring", eng.Contains("if (m == Mode.Ghostunnel)") && eng.Contains("RunGhostAsync(ct)") && eng.Contains("GhostNet.ConnectAsync(winner.Port")
				&& form.Contains("GhostForms.Ask(this)") && meth.Contains("case GhostPlan.CountryKey:") && err.Contains("GhostApiDown      = GhostPlan.ApiDown"));
			string gnet = Src(root, "src/app/Rah/GhostNet.cs");
			Ok("ghost api via uplink socks, tokens dpapi, no password stored", System.Text.RegularExpressions.Regex.Matches(gnet, "servers\\?country=IR.*uplinkPort").Count == 2 && !gnet.Contains("servers?country=IR\", null, tok.Access, 0, ct)")
				&& gnet.Contains("ProtectedData.Protect") && !gnet.Contains("Save(password") && gnet.Contains("/v1/tokens/refresh"));
			// پاسخ SOCKS5 واسط: طول نشانی مقصد بر اساس atyp (IPv4=4، نام=طول+نام، IPv6=16) و بعد ۲ بایت پورت خوانده می‌شود
			Ok("ghost socks reply atyp lengths", gnet.Contains("int addr = buf[3] == 1 ? 4 : buf[3] == 4 ? 16 : buf[3] == 3 ? -1 : throw new IOException(\"socks atyp\");")
				&& gnet.Contains("if (addr < 0)") && gnet.Contains("addr = buf[0];") && gnet.Contains("await ReadN(s, buf, addr + 2, t);"));
			Ok("fenix country+accounts wiring", form.Contains("fxCountry.Items.Add(FenixPlan.CountryTitle(FenixPlan.MozillaPick))") && form.Contains("FenixPlan.Countries(servers)")
				&& form.Contains("FenixNet.SwitchAccount(accts[i].Id)") && form.Contains("FenixNet.RefreshQuotasAsync") && form.Contains("FenixNet.RemoveAccount(id)")
				&& eng.Contains("FenixNet.LatenciesAsync(servers, ct)") && eng.Contains("FenixPlan.Pick(servers, Methods.FenixCountry, lat)")
				&& fnet.Contains("FenixPlan.Upsert(acc, FenixPlan.AccountLabel(email, acc.List.Count), tok)") && fnet.Contains("a.QuotaRemaining = qr")
				&& meth.Contains("FenixCountry = FenixPlan.NormalizeCountry(v)"));
			string gforms = Src(root, "src/app/Rah/GhostForms.cs");
			Ok("ghost sign-in page: steps, show password, validation, themed", gforms.Contains("GhostForms") && gforms.Contains("نمایش رمز")
				&& gforms.Contains("pass.UseSystemPasswordChar = !show.Checked") && gforms.Contains("ValidEmail(email.Text)")
				&& gforms.Contains("Theme.Bg") && gforms.Contains("خروجی غیرایرانی") && gforms.Contains("کد دومرحله‌ای")
				&& form.Contains("GhostNet.LastQuota"));
			Ok("kill switch: ir-direct forced off in generated config", SingBoxConfig.Build(10885, true, "RahVPN.exe", killSwitch: true).Contains("\"domain_suffix\": [\"ir\"") == false
				&& SingBoxConfig.Build(10885, true, "RahVPN.exe").Contains("\"domain_suffix\": [\"ir\""));
			Ok("kill switch wiring", Src(root, "src/app/Rah/SingBoxConfig.cs").Contains("if (killSwitch) irDirect = false;")
				&& eng.Contains("killSwitch: Methods.KillSwitch") && meth.Contains("kill.switch"));

			// ---------- fake-IP hardening (domainProxy = Fenix + Ghostunnel) ----------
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
				eng.Contains("if (got == null && (c.Fenix || c.Ghost)) { string sbLog = LastLines(\"sing-box\", 4);")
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
				&& eng.Contains("c.Ghost && c.GhostPeerExclude != null ? new[] { c.GhostPeerExclude } : null")
				&& SingBoxConfig.Build(10885, true, "RahVPN.exe", domainProxy: true, excludeRoutes: new[] { "203.0.113.5/32" })
					.Contains("\"route_exclude_address\": [\"203.0.113.5/32\"]"));


			// ---------- route64: خروجی IPv6 با WireGuard از داخل واسط UDP ----------
			string r64priv = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
			string r64pub = Convert.ToBase64String(Enumerable.Range(101, 32).Select(i => (byte)i).ToArray());
			string r64conf = "[Interface]\nPrivateKey = " + r64priv + "\nAddress = 2001:db8:64::2/64\nDNS = 2606:4700:4700::1111\nMTU = 1420\n\n[Peer]\nPublicKey = " + r64pub
				+ "\nAllowedIPs = ::/1, 8000::/1\nEndpoint = 203.0.113.7:51820\nPersistentKeepalive = 15\n";
			var (r64, r64err) = Route64Plan.Parse(r64conf);
			Ok("route64 parse manager shape", r64 != null && r64err == null && r64.Addresses.SequenceEqual(new[] { "2001:db8:64::2/64" })
				&& r64.Endpoint == "203.0.113.7:51820" && r64.Mtu == 1240 && r64.KeepAlive == 15 && r64.Dns.SequenceEqual(new[] { "2606:4700:4700::1111" })
				&& r64.Summary.Contains("2001:db8:64::2/64") && !r64.Summary.Contains(r64priv));
			var (r64b, _) = Route64Plan.Parse(r64conf.Replace("::/1, 8000::/1", "::/0").Replace("203.0.113.7:51820", "[2001:db8::1]:51821")
				.Replace("PersistentKeepalive = 15", "PersistentKeepalive = 5\nPresharedKey = " + r64pub));
			Ok("route64 parse ::/0 + v6 endpoint + preshared + keepalive clamp", r64b != null && r64b.Endpoint == "[2001:db8::1]:51821" && r64b.PresharedKey == r64pub && r64b.KeepAlive == 10);
			Ok("route64 rejects bad configs", Route64Plan.Parse(r64conf.Replace(r64priv, "AAAA")).Cfg == null
				&& Route64Plan.Parse(r64conf.Replace(r64pub, "AAAA")).Cfg == null
				&& Route64Plan.Parse(r64conf.Replace("2001:db8:64::2/64", "10.0.0.2/32")).Cfg == null
				&& Route64Plan.Parse(r64conf.Replace("2001:db8:64::2/64", "fd00::2/64")).Cfg == null
				&& Route64Plan.Parse(r64conf.Replace("::/1, 8000::/1", "2001:db8::/32")).Cfg == null
				&& Route64Plan.Parse(r64conf.Replace("AllowedIPs = ::/1, 8000::/1\n", "")).Cfg == null
				&& Route64Plan.Parse(r64conf + "\n[Peer]\nPublicKey = " + r64pub + "\n").Cfg == null
				&& Route64Plan.Parse(r64conf.Replace(":51820", ":0")).Cfg == null
				&& Route64Plan.Parse("hello").Cfg == null && Route64Plan.Parse("").Cfg == null && Route64Plan.Parse(null).Cfg == null);
			var (r64w, _) = Route64Plan.Parse(r64conf.Replace("MTU = 1420", "MTU = 1420\nPostUp = rm -rf /").Replace("::/1, 8000::/1", "::/0, 0.0.0.0/0"));
			Ok("route64 warnings: PostUp never runs, v4 allowed noted", r64w != null && r64w.Warnings.Any(w => w.Contains("postup") && w.Contains("اجرا نمی‌شود"))
				&& r64w.Warnings.Any(w => w.Contains("IPv4")));
			string r64x = Route64Plan.XrayConfig(r64, 10891, Route64Plan.Ipv4Uplink);
			Ok("route64 xray chained via uplink, v6->route64 v4->uplink", r64x.Contains("\"proxySettings\": { \"tag\": \"uplink\"") && r64x.Contains("\"port\": 10891")
				&& r64x.Contains("\"port\": " + Route64Plan.Port) && r64x.Contains("{ \"type\": \"field\", \"ip\": [\"::/0\"], \"outboundTag\": \"route64\" }")
				&& r64x.Contains("{ \"type\": \"field\", \"ip\": [\"0.0.0.0/0\"], \"outboundTag\": \"uplink\" }")
				&& r64x.Contains("\"allowedIPs\": [\"::/0\"]") && r64x.Contains("\"domainStrategy\": \"ForceIPv6\"") && r64x.Contains("\"queryStrategy\": \"UseIP\"")
				&& r64x.Contains("{ \"type\": \"field\", \"inboundTag\": [\"dns\"], \"outboundTag\": \"route64\" }")
				&& r64x.Contains("\"address\": [\"2001:db8:64::2/128\"]") && !r64x.Contains("2001:db8:64::2/64"));
			string r64xb = Route64Plan.XrayConfig(r64, 10891, Route64Plan.Ipv4Block);
			Ok("route64 xray ipv4 blocked", r64xb.Contains("{ \"type\": \"field\", \"ip\": [\"0.0.0.0/0\"], \"outboundTag\": \"block\" }")
				&& r64xb.Contains("\"protocol\": \"blackhole\"") && r64xb.Contains("\"queryStrategy\": \"UseIPv6\"")
				&& Route64Plan.XrayConfig(null, 10891, "uplink") == null && Route64Plan.XrayConfig(r64, 0, "uplink") == null);
			Ok("route64 auto-login: csrf + tunnelbroker link found in manager pages", Route64Plan.Csrf("<input name=\"csrfmiddlewaretoken\" value=\"tok123\">") == "tok123"
				&& Route64Plan.FindLink("<a href=\"/tb/list/\">IPv6 Tunnelbroker</a>", "tunnelbroker") == "/tb/list/");
			Ok("route64 auto-login: config extracted from Show Config page", Route64Plan.ExtractConfig("<pre>" + r64conf.Replace("\n", "<br>") + "</pre>") != null
				&& Route64Plan.ExtractConfig("<p>no tunnel</p>") == null);
			Ok("route64 login: password only over https to manager itself; TLS error distinct",
				Route64Plan.IsHttpsManager("https://manager.route64.org/account/login/")
				&& !Route64Plan.IsHttpsManager("http://manager.route64.org/account/login/")
				// http روی پورت 443 هم رد است: چک scheme جدا از چک پورت است، وگرنه ریدایرکت به http:443 رمز را لو می‌دهد
				&& !Route64Plan.IsHttpsManager("http://manager.route64.org:443/account/login/")
				&& !Route64Plan.IsHttpsManager("https://evil.example/account/login/")
				&& !Route64Plan.IsHttpsManager("/account/login/") && !Route64Plan.IsHttpsManager(null)
				&& Route64Plan.IsTlsFailure("HttpRequestException: AuthenticationException certificate")
				&& !Route64Plan.IsTlsFailure("SocketException connection refused")
				&& Route64Plan.NotHttps.Contains("رمز فرستاده نشد") && Route64Plan.TlsError.Contains("گواهی") && Route64Plan.TlsError.Contains("رمز فرستاده نشد"));
			var r64form = Route64Plan.TunnelForm("<form><input name=\"csrfmiddlewaretoken\" value=\"t\"><input name=\"remote_endpoint\" value=\"\">"
				+ "<select name=\"tunnel_type\"><option value=\"gre\">GRE</option><option value=\"wg\">WireGuard</option></select>"
				+ "<select name=\"region\"><option value=\"ams\">Amsterdam</option><option value=\"fra\">Frankfurt</option></select></form>", "198.51.100.9");
			Ok("route64 auto-login: tunnel form picks WireGuard + Frankfurt + endpoint", r64form["tunnel_type"] == "wg" && r64form["region"] == "fra" && r64form["remote_endpoint"] == "198.51.100.9" && r64form["csrfmiddlewaretoken"] == "t");
			// Hark 2-8: فرم ورود allauth از خود صفحه (csrf + bid_ls از data-browser-id + login/password/remember)
			string r64loginHtml = "<body data-browser-id=\"bid-42\"><form action=\"/search/\"><input name=\"csrfmiddlewaretoken\" value=\"wrong\"><input name=\"q\"></form>"
				+ "<form method=\"post\" action=\"/account/login/\"><input type=\"hidden\" name=\"csrfmiddlewaretoken\" value=\"tok9\">"
				+ "<input type=\"hidden\" name=\"bid_ls\" value=\"\"><input type=\"hidden\" name=\"next\" value=\"/tunnelbroker/\">"
				+ "<input name=\"login\"><input type=\"password\" name=\"password\"><input type=\"checkbox\" name=\"remember\" value=\"on\"></form></body>";
			var r64lf = Route64Plan.LoginForm(r64loginHtml, "  user@example.com ", "s3cret");
			Ok("route64 LoginForm: csrf+bid_ls(data-browser-id)+login+password+remember from the login form only",
				r64lf["csrfmiddlewaretoken"] == "tok9" && r64lf["bid_ls"] == "bid-42" && r64lf["login"] == "user@example.com"
				&& r64lf["password"] == "s3cret" && r64lf["remember"] == "on" && r64lf["next"] == "/tunnelbroker/" && !r64lf.ContainsKey("q"));
			var r64lf2 = Route64Plan.LoginForm("<form action=\"/account/login/\"><input name=\"csrfmiddlewaretoken\" value=\"t2\">"
				+ "<input type=\"hidden\" name=\"bid_ls\" value=\"ready-7\"><input name=\"login\"><input type=\"password\" name=\"password\"></form>", "u", "p");
			Ok("route64 LoginForm: ready bid_ls value kept, remember defaults on",
				r64lf2["bid_ls"] == "ready-7" && r64lf2["remember"] == "on" && r64lf2["csrfmiddlewaretoken"] == "t2");
			Ok("route64 form actions: same-host https login/tunnel only, external or http rejected",
				Route64Plan.LoginAction(r64loginHtml, Route64Plan.LoginUrl) == "https://manager.route64.org/account/login/"
				&& Route64Plan.LoginAction("<form action=\"https://evil.example/account/login/\"><input type=\"password\" name=\"password\"></form>", Route64Plan.LoginUrl) == null
				&& Route64Plan.LoginAction("<form action=\"http://manager.route64.org/account/login/\"><input type=\"password\" name=\"password\"></form>", Route64Plan.LoginUrl) == null
				&& Route64Plan.LoginAction("<form action=\"http://manager.route64.org:443/account/login/\"><input type=\"password\" name=\"password\"></form>", Route64Plan.LoginUrl) == null
				&& Route64Plan.ResolveManager(Route64Plan.LoginUrl, "http://manager.route64.org:443/account/login/") == null
				&& Route64Plan.LoginAction("<form><input type=\"password\" name=\"password\"></form>", Route64Plan.LoginUrl) == Route64Plan.LoginUrl
				&& Route64Plan.TunnelAction("<form action=\"/tunnelbroker/add/\"><input name=\"remote_endpoint\"></form>", "https://manager.route64.org/tunnelbroker/add/") == "https://manager.route64.org/tunnelbroker/add/"
				&& Route64Plan.TunnelAction("<form action=\"https://evil.example/tunnelbroker/add/\"><input name=\"remote_endpoint\"></form>", "https://manager.route64.org/tunnelbroker/add/") == null
				&& Route64Plan.ResolveManager(Route64Plan.LoginUrl, "//evil.example/tunnelbroker/") == null
				&& Route64Plan.ResolveManager(Route64Plan.LoginUrl, "http://manager.route64.org/tunnelbroker/") == null
				&& Route64Plan.MaxRedirects == 5 && Route64Plan.Origin == "https://manager.route64.org");
			Ok("route64 login verdict: success vs wrong password vs 403 vs 429 distinct",
				Route64Plan.LoginVerdict(200, "https://manager.route64.org/tunnelbroker/", "<p>welcome</p>") == null
				&& Route64Plan.LoginVerdict(200, Route64Plan.LoginUrl, "<ul class=\"errorlist\"><li>bad</li></ul>") == Route64Plan.LoginFailedError
				&& Route64Plan.LoginVerdict(200, "https://manager.route64.org/", "<div class=\"alert alert-danger\">bad</div>") == Route64Plan.LoginFailedError
				&& Route64Plan.LoginVerdict(403, Route64Plan.LoginUrl, "<p>forbidden</p>") == Route64Plan.ForbiddenError
				&& Route64Plan.LoginVerdict(429, Route64Plan.LoginUrl, "") == Route64Plan.RateLimitError
				&& Route64Plan.ForbiddenError.Contains("403") && Route64Plan.ForbiddenError != Route64Plan.LoginFailedError
				&& Route64Plan.RateLimitError.Contains("429") && Route64Plan.HttpPageError(403) == Route64Plan.ForbiddenError
				&& Route64Plan.HttpPageError(200) == null && (Route64Plan.HttpPageError(500) ?? "").Contains("500"));
			Ok("route64 login verdict: 2fa and confirm-email distinct from wrong password",
				Route64Plan.LoginVerdict(200, "https://manager.route64.org/account/2fa/", "<input name=\"code\">") == Route64Plan.TwoFactorError
				&& Route64Plan.LoginVerdict(200, "https://manager.route64.org/account/mfa/authenticate/", "") == Route64Plan.TwoFactorError
				&& Route64Plan.LoginVerdict(200, "https://manager.route64.org/account/confirm-email/", "") == Route64Plan.ConfirmEmailError
				&& Route64Plan.LoginVerdict(200, "https://manager.route64.org/account/login/", "<p>verify your email</p>") == Route64Plan.ConfirmEmailError
				&& Route64Plan.TwoFactorError.Contains("دومرحله") && Route64Plan.ConfirmEmailError.Contains("تأیید"));
			Ok("route64 tls/timeout: inner AuthenticationException and WebException statuses distinct",
				Route64Plan.IsTlsFailure(new Exception("outer", new System.Security.Authentication.AuthenticationException("cert")))
				&& Route64Plan.IsTlsFailure(new System.Net.WebException("tls", null, System.Net.WebExceptionStatus.TrustFailure, null))
				&& Route64Plan.IsTlsFailure(new System.Net.WebException("tls", null, System.Net.WebExceptionStatus.SecureChannelFailure, null))
				&& Route64Plan.IsTlsFailure("WebException TrustFailure") && Route64Plan.IsTlsFailure("SecureChannelFailure")
				&& !Route64Plan.IsTlsFailure(new System.Net.WebException("refused", null, System.Net.WebExceptionStatus.ConnectFailure, null))
				&& Route64Plan.IsTimeout(new TimeoutException()) && Route64Plan.IsTimeout(new OperationCanceledException())
				&& Route64Plan.IsTimeout(new System.Net.WebException("slow", null, System.Net.WebExceptionStatus.Timeout, null))
				&& !Route64Plan.IsTimeout(new Exception("boom")) && Route64Plan.TimeoutError != Route64Plan.TlsError
				&& Route64Plan.TimeoutError.Contains("مهلت"));
			Ok("route64 FindLink: same-host tunnel links only",
				Route64Plan.FindLink("<a href=\"https://evil.example/tunnelbroker/\">Tunnelbroker</a><a href=\"/tunnelbroker/\">Tunnelbroker</a>", "tunnelbroker") == "/tunnelbroker/"
				&& Route64Plan.FindLink("<a href=\"http://manager.route64.org/tunnelbroker/\">Tunnelbroker</a>", "tunnelbroker") == null
				&& Route64Plan.FindLink("<a href=\"/account/add-email/\">Add email</a><a href=\"/tunnelbroker/add/\">Add</a>", "add tunnelbroker") == "/tunnelbroker/add/"
				&& Route64Plan.FindLink("<a href=\"/account/logout/\">Logout tunnel</a>", "tunnel") == null
				&& Route64Plan.FindLink("<a href=\"/tunnelbroker/5/config/\">Show config</a>", "show config") == "/tunnelbroker/5/config/"
				&& Route64Plan.FindLink("<a href=\"/help/config/\">Show config</a>", "show config") == null);
			string r64tunnelHtml = "<form action=\"/search/\"><input name=\"q\" value=\"x\"><input name=\"csrfmiddlewaretoken\" value=\"wrong\"></form>"
				+ "<form method=\"post\" action=\"/tunnelbroker/add/\">"
				+ "<input type=\"hidden\" name=\"csrfmiddlewaretoken\" value=\"tokT\">"
				+ "<input name=\"name\" value=\"rah\"><input name=\"ipv4_address\" value=\"203.0.113.44\">"
				+ "<input name=\"remote_endpoint\" value=\"\"><input type=\"password\" name=\"password\" value=\"no\">"
				+ "<input type=\"checkbox\" name=\"ipv4_enabled\" value=\"yes\" checked>"
				+ "<input type=\"checkbox\" name=\"ipv6_only\" value=\"yes\">"
				+ "<input type=\"radio\" name=\"proto\" value=\"gre\"><input type=\"radio\" name=\"proto\" value=\"wg\" checked>"
				+ "<input type=\"checkbox\" name=\"terms\" checked>"
				+ "<input name=\"disabled_field\" value=\"x\" disabled>"
				+ "<select name=\"tunnel_type\"><option value=\"gre\" selected>GRE</option><option value=\"wg\">WireGuard</option></select>"
				+ "<select name=\"location\"><option value=\"ams\">Amsterdam</option><option value=\"fra1\">Frankfurt</option></select>"
				+ "<select name=\"prefix\"><option value=\"64\">/64</option><option value=\"48\" selected>/48</option></select>"
				+ "<textarea name=\"description\"> hi </textarea></form>";
			var r64tf = Route64Plan.TunnelForm(r64tunnelHtml, "198.51.100.9");
			Ok("route64 TunnelForm: tunnel form only, checkbox/radio/select defaults, ipv4 not overwritten",
				r64tf["csrfmiddlewaretoken"] == "tokT" && !r64tf.ContainsKey("q") && !r64tf.ContainsKey("password") && !r64tf.ContainsKey("disabled_field")
				&& r64tf["ipv4_address"] == "203.0.113.44" && r64tf["remote_endpoint"] == "198.51.100.9"
				&& r64tf["ipv4_enabled"] == "yes" && !r64tf.ContainsKey("ipv6_only") && r64tf["proto"] == "wg" && r64tf["terms"] == "on"
				&& r64tf["tunnel_type"] == "wg" && r64tf["location"] == "fra1" && r64tf["prefix"] == "48" && r64tf["description"] == "hi");
			var r64tf2 = Route64Plan.TunnelForm("<form action=\"/tunnelbroker/add/\"><input name=\"csrfmiddlewaretoken\" value=\"t\">"
				+ "<input name=\"ipv4_address\" value=\"\"></form>", "198.51.100.9");
			Ok("route64 TunnelForm: empty ipv4 endpoint filled, bad endpoint ip ignored, error form detected",
				r64tf2["ipv4_address"] == "198.51.100.9"
				&& Route64Plan.TunnelForm(r64tunnelHtml, "not-an-ip")["remote_endpoint"] == ""
				&& Route64Plan.TunnelForm("<form action=\"/search/\"><input name=\"q\"></form>", "198.51.100.9").Count == 0
				&& Route64Plan.FormHasError("<ul class=\"errorlist\">") && !Route64Plan.FormHasError("<p>ok</p>"));
			Ok("route64 leak verdict", Route64Plan.LeakVerdict("2001:db8:64::2", "198.51.100.9", r64, "192.0.2.55", "uplink").Ok
				&& Route64Plan.LeakVerdict("2001:db8:64::2", null, r64, "192.0.2.55", "block").Ok
				&& !Route64Plan.LeakVerdict("2001:db8:99::2", "198.51.100.9", r64, null, "uplink").Ok
				&& !Route64Plan.LeakVerdict(null, "198.51.100.9", r64, null, "uplink").Ok
				&& !Route64Plan.LeakVerdict("2001:db8:64::2", "198.51.100.9", r64, null, "block").Ok
				&& !Route64Plan.LeakVerdict("2001:db8:64::2", "192.0.2.55", r64, "192.0.2.55", "uplink").Ok
				&& !Route64Plan.LeakVerdict("2001:db8:64::2", null, r64, null, "uplink").Ok);
			Ok("route64 ipv4 mode + errors", Route64Plan.Ipv4Mode("block") == "block" && Route64Plan.Ipv4Mode("junk") == "uplink" && Route64Plan.Ipv4Mode(null) == "uplink"
				&& Route64Plan.NoConfig == "E195" && Route64Plan.Leak == "E199" && Route64Plan.ManagerUrl == "https://manager.route64.org");
			string sb6 = SingBoxConfig.Build(Route64Plan.Port, true, "RahVPN.exe", ipv6Exit: true);
			string sb4 = SingBoxConfig.Build(10885, true, "RahVPN.exe");
			Ok("sing-box route64: prefer_ipv6 + no v6 reject + DoH v6; default unchanged", sb6.Contains("\"strategy\": \"prefer_ipv6\"")
				&& !sb6.Contains("\"ip_version\": 6") && sb6.Contains("2606:4700:4700::1111")
				&& sb4.Contains("\"strategy\": \"ipv4_only\"") && sb4.Contains("\"ip_version\": 6"));
			Methods.Apply(new[] { "route64.ipv4=block" });
			Ok("route64 methods key round trip", Methods.Route64Ipv4 == "block" && Methods.Lines().Contains("route64.ipv4=block"));
			Methods.Apply(new[] { "route64.ipv4=uplink" });
			Ok("route64 chained modes get 210 s", RaceBudget.Of(0).GiveUpAt(Mode.Route64) == TimeSpan.FromSeconds(210)
				&& RaceBudget.Of(0).GiveUpAt(Mode.Ghostunnel) == TimeSpan.FromSeconds(210));
			Ok("route64 wiring", eng.Contains("if (m == Mode.Route64)") && eng.Contains("RunRoute64Async(ct)") && eng.Contains("route64-up-wg")
				&& !eng.Contains("route64-up-psiphon") && eng.Contains("Route64Net.LeakCheckAsync(Port, cfg, homeIp")
				&& eng.Contains("ipv6Exit: c.Route64") && eng.Contains("chainUp == null || chainUp.EngineAlive") && eng.Contains("chainUp?.Restart(attempt);")
				&& eng.Contains("if (Route64) Route64Net.DeleteXray();")
				&& form.Contains("Route64Forms.Ask(this") && form.Contains("Route64Plan.Ipv4Options") && form.Contains("(\"route64\", 12)")
				&& meth.Contains("case Route64Plan.Ipv4Key:") && err.Contains("Route64Leak       = Route64Plan.Leak")
				&& Src(root, "src/app/Rah/UiText.cs").Contains("Mode.Route64 =>"));
			string r64net = Src(root, "src/app/Rah/Route64Net.cs"), r64forms = Src(root, "src/app/Rah/Route64Forms.cs");
			Ok("route64 config DPAPI only, leak probes api6/api4, key never logged", r64net.Contains("ProtectedData.Protect(Encoding.UTF8.GetBytes(text.Trim())")
				&& r64net.Contains("Route64Plan.LoginForm(login.Html, user, password)")
				&& r64net.Contains("if (!Route64Plan.IsHttpsManager(login.Url)) return Route64Plan.NotHttps;")
				&& r64net.Contains("if (Route64Plan.IsTlsFailure(ex)) return Route64Plan.TlsError;")
				&& r64net.Contains("\"api6.ipify.org\"") && r64net.Contains("\"api4.ipify.org\"") && r64net.Contains("DeleteXray")
				&& !System.Text.RegularExpressions.Regex.IsMatch(r64net + r64forms, @"Report\([^;]*PrivateKey"));
			Ok("route64 net: manual same-host redirects, referer+origin, form actions checked", r64net.Contains("AllowAutoRedirect = false")
				&& r64net.Contains("hop >= Route64Plan.MaxRedirects") && r64net.Contains("Route64Plan.ResolveManager(cur, loc)")
				&& r64net.Contains("req.Headers.Referrer = new Uri(refer)") && r64net.Contains("TryAddWithoutValidation(\"Origin\", Route64Plan.Origin)")
				&& r64net.Contains("Route64Plan.LoginAction(login.Html, login.Url)") && r64net.Contains("Route64Plan.TunnelAction(add.Html, add.Url)")
				&& r64net.Contains("Route64Plan.LoginVerdict(after.Status, after.Url, after.Html)")
				&& r64net.Contains("if (Route64Plan.IsTimeout(ex)) return Route64Plan.TimeoutError;"));
			Ok("route64 forms: cancel on close, 90s deadline, disposed guard, password cleared before await, enter signs in",
				r64forms.Contains("f.FormClosing += (s, e) => { closing = true; try { setupCts?.Cancel(); }")
				&& r64forms.Contains("cts.CancelAfter(TimeSpan.FromSeconds(90))")
				&& r64forms.Contains("if (closing || f.IsDisposed) return;")
				&& r64forms.IndexOf("passBox.Clear();") >= 0 && r64forms.IndexOf("passBox.Clear();") < r64forms.IndexOf("await Route64Net.SetupAsync")
				&& r64forms.Contains("userBox.KeyDown += EnterSignIn;") && r64forms.Contains("passBox.KeyDown += EnterSignIn;")
				&& r64forms.Contains("if (auto.Enabled) auto.PerformClick();"));
			Ok("route64 import page: manager steps, file, delete, themed", r64forms.Contains("manager.route64.org") && r64forms.Contains("نام کاربری / ایمیل") && r64forms.Contains("Route64Plan.LoginButton")
				&& r64forms.Contains("OpenFileDialog") && r64forms.Contains("حذف کانفیگ ذخیره‌شده") && r64forms.Contains("Theme.Bg")
				&& r64forms.Contains("Route64Plan.Parse(box.Text)"));
			if (!string.IsNullOrEmpty(outDir))
			{
				File.WriteAllText(Path.Combine(outDir, "xray-fenix-route64.json"), r64x);
				File.WriteAllText(Path.Combine(outDir, "xray-fenix-route64-block.json"), r64xb);
				Ok("route64 cfgout for xray -test", wf.Contains("ftcfg/xray-fenix*.json"));
			}

			Console.WriteLine(fail == 0 ? "ALL OK" : $"{fail} FAILED");
			return fail == 0 ? 0 : 1;
		}
	}
}
