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
			Ok("guardian host vpn.mozilla.org (vpn.mozilla.com is NXDOMAIN)", FenixPlan.Guardian == "https://vpn.mozilla.org" && new Uri(FenixPlan.Guardian).Host == "vpn.mozilla.org" && FenixPlan.Fpn == "https://vpn.mozilla.org/api/v1/fpn");
			// 0.13.0-test3: the FREE Firefox VPN sign-in (FxA password → emailed code → OAuth VPN scope → Guardian fpn), not the paid /api/v2/vpn/login flow
			Ok("fxa endpoints", FenixPlan.Fxa == "https://api.accounts.firefox.com/v1" && FenixPlan.ClientId == "5882386c6d801776" && FenixPlan.Scope == "profile https://identity.mozilla.com/apps/vpn");
			Ok("signup link", FenixPlan.SignupUrl == "https://accounts.firefox.com/signup" && FenixPlan.AccountsUrl == "https://accounts.firefox.com/");
			// FxA onepw published test vector (mozilla/ecosystem-platform «onepw protocol»)
			Ok("authPW onepw vector", FenixPlan.AuthPw("andré@example.org", "pässwörd") == "247b675ffb4c46310bc87e26d712153abe5e1c90ef00a4784594f97ef54f2375", FenixPlan.AuthPw("andré@example.org", "pässwörd"));
			Ok("quickStretch (PBKDF2-SHA256, 1000) vector", FenixPlan.Hex(FenixPlan.Pbkdf2(System.Text.Encoding.UTF8.GetBytes("pässwörd"), System.Text.Encoding.UTF8.GetBytes("identity.mozilla.com/picl/v1/quickStretch:andré@example.org"), 1000, 32)) == "e4e8889bd8bd61ad6de6b95c059d56e7b50dacdaf62bd84644af7e2add84345d");
			// RFC 6070-style PBKDF2-HMAC-SHA256 vector (P="password", S="salt", c=2, dkLen=32) and a 40-byte output (two blocks)
			Ok("pbkdf2 c=2", FenixPlan.Hex(FenixPlan.Pbkdf2(System.Text.Encoding.ASCII.GetBytes("password"), System.Text.Encoding.ASCII.GetBytes("salt"), 2, 32)) == "ae4d0c95af6b46d32d0adff928f06dd02a303f8ef3c251dfd6e2d85a95474c43");
			Ok("pbkdf2 two blocks", FenixPlan.Hex(FenixPlan.Pbkdf2(System.Text.Encoding.ASCII.GetBytes("passwordPASSWORDpassword"), System.Text.Encoding.ASCII.GetBytes("saltSALTsaltSALTsaltSALTsaltSALTsalt"), 4096, 40)) == "348c89dbcbd32b2f32d814b8116e84cf2b17347ebc1800181c4e2a1fb8dd53e1c635518c7dac47e9");
			// RFC 5869 test case 3 (SHA-256, empty salt, empty info) — our Hkdf takes info as a string, so empty info
			Ok("hkdf rfc5869 case 3", FenixPlan.Hex(FenixPlan.Hkdf(Enumerable.Repeat((byte)0x0b, 22).ToArray(), "", 42)) == "8da4e775a563c18f715f802a063c5a31b8a11f5c5ee1879ec3454e5f3c738d2d9d201395faa4b61a96c8");
			var (hid, hkey) = FenixPlan.HawkCreds("a0a1a2a3a4a5a6a7a8a9aaabacadaeafb0b1b2b3b4b5b6b7b8b9babbbcbdbebf");
			Ok("sessionToken → Hawk id/key (onepw vector)", hid == "c0a29dcf46174973da1378696e4c82ae10f723cf4f4d9f75e39f4ae3851595ab" && FenixPlan.Hex(hkey) == "9d8f22998ee7f5798b887042466b72d53e56ab0c094388bf65831f702d2febc0", hid);
			Ok("hawk creds of junk", FenixPlan.HawkCreds("zz").Id == null && FenixPlan.HawkCreds(null).Id == null);
			// Hawk 1 spec vectors (hueniverse/hawk README): GET without payload, POST with payload, both with ext
			var hk = System.Text.Encoding.ASCII.GetBytes("werxhqb98rpaxn39848xrunpaw3489ruxnpa98w4rxn");
			var h1 = FenixPlan.HawkHeader("GET", new Uri("http://example.com:8000/resource/1?b=1&a=2"), "dh37fgj492je", hk, null, null, 1353832234, "j4h3g2", "some-app-ext-data");
			Ok("hawk spec GET vector", h1 == "Hawk id=\"dh37fgj492je\", ts=\"1353832234\", nonce=\"j4h3g2\", ext=\"some-app-ext-data\", mac=\"6R4rV5iE+NPoym+WwjeHzjAGXUtLNIxmo1vpMofpLAE=\"", h1);
			Ok("hawk spec payload hash", FenixPlan.PayloadHash("text/plain", "Thank you for flying Hawk") == "Yi9LfIIFRtBEPt74PVmbTF/xVAwPn7ub15ePICfgnuY=");
			var h2 = FenixPlan.HawkHeader("post", new Uri("http://example.com:8000/resource/1?b=1&a=2"), "dh37fgj492je", hk, "text/plain", "Thank you for flying Hawk", 1353832234, "j4h3g2", "some-app-ext-data");
			Ok("hawk spec POST vector", h2.EndsWith("mac=\"aSe1DERmZuRl3pI36/9BdZmnErTw3sNzOOAUlfeKjVw=\"") && h2.Contains("hash=\"Yi9LfIIFRtBEPt74PVmbTF/xVAwPn7ub15ePICfgnuY=\""), h2);
			// our own FxA call with a fixed ts / nonce (expected values from an independent Python hashlib/hmac computation)
			var h3 = FenixPlan.HawkHeader("POST", new Uri(FenixPlan.Fxa + "/oauth/token"), hid, hkey, "application/json", FenixPlan.OAuthBody(), 1700000000, "AbCdEfGh");
			Ok("hawk fxa oauth fixed ts/nonce", h3 == "Hawk id=\"c0a29dcf46174973da1378696e4c82ae10f723cf4f4d9f75e39f4ae3851595ab\", ts=\"1700000000\", nonce=\"AbCdEfGh\", hash=\"9yqFNj5ft5dZizMmfcQJFt4Y7H8s0k+W85/KwrJnPII=\", mac=\"A+0Wav1zFUk7ctqGLB2lo+z58CorTwzpMz7vAPztvVg=\"", h3);
			Ok("nonce", FenixPlan.Nonce().Length == 8 && FenixPlan.Nonce() != FenixPlan.Nonce());
			Ok("oauth body", FenixPlan.OAuthBody() == "{\"client_id\":\"5882386c6d801776\",\"grant_type\":\"fxa-credentials\",\"scope\":\"profile https://identity.mozilla.com/apps/vpn\",\"access_type\":\"offline\"}");
			Ok("refresh body", FenixPlan.RefreshBody("r1") == "{\"client_id\":\"5882386c6d801776\",\"grant_type\":\"refresh_token\",\"refresh_token\":\"r1\",\"scope\":\"profile https://identity.mozilla.com/apps/vpn\"}");
			Ok("login body", FenixPlan.LoginBody("a@b.c", "ff", true) == "{\"email\":\"a@b.c\",\"authPW\":\"ff\",\"verificationMethod\":\"email-2fa\"}" && FenixPlan.LoginBody("a\"@b.c", "ff", false) == "{\"email\":\"a\\\"@b.c\",\"authPW\":\"ff\"}");
			Ok("code body", FenixPlan.CodeBody(" 123456 ") == "{\"code\":\"123456\"}" && FenixPlan.CodeBody("a\nb") == "{\"code\":\"a\\u000ab\"}");
			string sess = new string('a', 64);
			Ok("parse login", FenixPlan.ParseLogin("{\"uid\":\"u\",\"sessionToken\":\"" + sess + "\",\"verified\":false}") == (sess, false) && FenixPlan.ParseLogin("{\"sessionToken\":\"" + sess + "\",\"verified\":true}").Verified
				&& FenixPlan.ParseLogin("{\"sessionToken\":\"xyz\"}").Session == null && FenixPlan.ParseLogin("{\"sessionToken\":\"abcd\"}").Session == null && FenixPlan.ParseLogin("junk").Session == null);
			Ok("errno", FenixPlan.Errno("{\"code\":400,\"errno\":107,\"message\":\"x\"}") == 107 && FenixPlan.Errno("<html>") == -1);
			Ok("retry without email-code method only on 400/107", FenixPlan.RetryWithoutMethod(400, 107) && !FenixPlan.RetryWithoutMethod(400, 103) && !FenixPlan.RetryWithoutMethod(401, 107));
			Ok("fxa texts", FenixPlan.FxaText(400, 103).Contains("رمز") && FenixPlan.FxaText(400, 102).Contains("ساخت حساب") && FenixPlan.FxaText(429, 114).Contains("محدود") && FenixPlan.FxaText(500, -1).Contains("HTTP 500") && FenixPlan.FxaText(400, 183).Contains("کد"));
			Ok("bad emailed code asks again", FenixPlan.BadCode(183) && FenixPlan.BadCode(105) && FenixPlan.BadCode(152) && !FenixPlan.BadCode(103) && !FenixPlan.BadCode(-1));
			Ok("server time (clock skew)", FenixPlan.ServerTime("{\"errno\":111,\"serverTime\":1767000000}") == 1767000000 && FenixPlan.ServerTime("{\"errno\":111}") == null);
			var tk = FenixPlan.ParseOAuth("{\"access_token\":\"A1\",\"refresh_token\":\"R1\",\"expires_in\":21600,\"scope\":\"x\"}", 1000);
			Ok("parse oauth", tk != null && tk.Access == "A1" && tk.Refresh == "R1" && tk.Exp == 22600);
			var tk2 = FenixPlan.ParseOAuth("{\"access_token\":\"A2\"}", 1000, "R1");
			Ok("refresh answer keeps old refresh token, 1 day default", tk2.Refresh == "R1" && tk2.Exp == 87400 && FenixPlan.ParseOAuth("{\"refresh_token\":\"R\"}", 0) == null && FenixPlan.ParseOAuth("x", 0) == null);
			Ok("access refresh 2 min early", FenixPlan.AccessDue(1000, 880) && !FenixPlan.AccessDue(1000, 879));
			Ok("refresh rejected = signed out", FenixPlan.RefreshSignedOut(400) && FenixPlan.RefreshSignedOut(401) && FenixPlan.RefreshSignedOut(403) && !FenixPlan.RefreshSignedOut(500) && !FenixPlan.RefreshSignedOut(429));
			Ok("guardian rejected = refresh once", FenixPlan.Rejected(401) && FenixPlan.Rejected(403) && !FenixPlan.Rejected(429) && !FenixPlan.Rejected(200));
			var st0 = FenixPlan.ParseStore(FenixPlan.StoreText(tk));
			Ok("store round trip (no password field)", st0.Access == "A1" && st0.Refresh == "R1" && st0.Exp == 22600 && !FenixPlan.StoreText(tk).Contains("pass") && FenixPlan.ParseStore("old-paid-flow-token") == null);
			Ok("status parse", FenixPlan.ParseStatus("{\"subscribed\":false,\"limited_bandwidth\":true,\"maxBytes\":53687091200}") == (false, true, 53687091200L) && FenixPlan.ParseStatus("{\"maxBytes\":null}").MaxBytes == null);
			Ok("quota text", FenixPlan.QuotaText("53687091200", "42949672960") == "40 گیگابایت از 50 گیگابایت مانده" && FenixPlan.QuotaText(null, null) == null && FenixPlan.QuotaText("53687091200", null) == "سهمیه 50 گیگابایت");
			Ok("406 = browser check E186", FenixPlan.StatusError(406) == "E186" && FenixPlan.Text("E186").Contains("406") && FenixPlan.CheckText("vpn.mozilla.org").Contains("vpn.mozilla.org"));
			Ok("sign-in timeout 15 min", FenixPlan.SignInTimeout == TimeSpan.FromMinutes(15) && FenixPlan.SignInTimeoutText == "۱۵ دقیقه");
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
			string fnet = Src(root, "src/app/Rah/FenixNet.cs"), fforms = Src(root, "src/app/Rah/FenixForms.cs");
			Ok("sign-in: in-app dialog, password not kept", form.Contains("var login = FenixForm.AskLogin(this);") && form.Contains("FenixForm.AskCode(this, note)") && form.Contains("login = null;")
				&& fforms.Contains("UseSystemPasswordChar = true") && fforms.Contains("FenixPlan.SignupUrl"));
			Ok("sign-in: free fpn flow steps", fnet.Contains("FxaAsync(\"/account/login\", FenixPlan.LoginBody(email, authPw, true)") && fnet.Contains("FenixPlan.RetryWithoutMethod(st, FenixPlan.Errno(b))")
				&& fnet.Contains("FxaAsync(\"/session/verify_code\", FenixPlan.CodeBody(code), session, t)") && fnet.Contains("FxaAsync(\"/oauth/token\", FenixPlan.OAuthBody(), session, t)")
				&& fnet.Contains("FenixPlan.Fpn + \"/activate\", null, null, tok.Access") && fnet.Contains("FenixPlan.Fpn + \"/token\""));
			Ok("sign-in: 15 min, Persian log at each step", fnet.Contains("cts.CancelAfter(FenixPlan.SignInTimeout);") && fnet.Contains("درخواست ورود به حساب موزیلا فرستاده شد") && fnet.Contains("منتظر کد ایمیل‌شده")
				&& fnet.Contains("توکن OAuth (دسترسی VPN) دریافت") && fnet.Contains("سهمیهٔ رایگان فعال است") && !System.Text.RegularExpressions.Regex.IsMatch(fnet, "(?<!۱)۵ دقیقه") && !System.Text.RegularExpressions.Regex.IsMatch(form, "(?<!۱)۵ دقیقه مهلت"));
			Ok("sign-in: only tokens stored (DPAPI), never the password", fnet.Contains("ProtectedData.Protect(Encoding.UTF8.GetBytes(FenixPlan.StoreText(t))") && !fnet.Contains("Save(password") && !fnet.Contains("Report(password") && !System.Text.RegularExpressions.Regex.IsMatch(fnet, @"Report\([^;]*(password|authPw|Access|Refresh|session)\b"));
			Ok("pass: rejected token refreshed once, then E180", fnet.Contains("if (FenixPlan.Rejected(st) && attempt == 0)") && fnet.Contains("(access, code) = await AccessAsync(true, ct);") && fnet.Contains("if (st == 401) SignOut();"));
			Ok("refresh: 400/401/403 → signed out", fnet.Contains("if (FenixPlan.RefreshSignedOut(st)) { SignOut(); return (null, FenixPlan.LoginNeeded); }"));
			Ok("406 → check page opened, E186", fnet.Contains("if ((int)r.StatusCode == 406) throw new CheckNeeded(u.Host);") && fnet.Contains("Err.Note(FenixPlan.BrowserCheck, FenixPlan.CheckText(host))") && err.Contains("FenixCheck        = FenixPlan.BrowserCheck"));
			Ok("renew loop never opens a browser", eng.Contains("await FenixNet.PassAsync(ct, false);"));
			Ok("version", proj.Contains("<Version>0.13.0</Version>") && wf.Contains("'0.13.0*'") && wf.Contains("main.version=0.13.0"));
			Ok("workflow tor pinned", wf.Contains("tor-expert-bundle-windows-x86_64-16.0.4.tar.gz") && wf.Contains("a604c095282582fb7a466a47c945715f0ea148cbe8bbfe71a070970c702dbbd9"));
			Ok("workflow runs test", wf.Contains("tools/fenixtortest"));

			Console.WriteLine(fail == 0 ? "ALL OK" : $"{fail} FAILED");
			return fail == 0 ? 0 : 1;
		}
	}
}
