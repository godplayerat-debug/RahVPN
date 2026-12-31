// Owner item 3 «مرورگرها»: pure-plan checks — locked foreign method, separate identity, fixed distinct
// fingerprint, method-before-browser, and fail-closed on every leak path (no DNS/ping/data without the
// method, drop = stop, final exit = profile method even with a system VPN). Activation is on only behind the
// per-launch runtime leak gate; these checks pin that honesty too.
using System;
using System.Linq;

namespace Rah
{
	static class P
	{
		static int fail;
		static void Ok(string name, bool cond, string detail = "")
		{
			Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
			if (!cond) fail++;
		}

		static BrowserProfile Make(string method = "tor", string country = "", string seed = "0123456789abcdef0123456789abcdef",
			string id = "a1b2c3d4e5f60718", string name = "مرورگر یک")
		{
			bool ok = BrowserPlan.TryCreate(id, name, method, country, seed, 1767000000, out var p, out var why);
			if (!ok) throw new Exception("fixture profile rejected: " + why);
			return p;
		}

		// fully healthy facts: method up, proxy listening, remote DNS, verified foreign exit != baseline
		static BrowserFacts Good() => new BrowserFacts
		{
			MethodConfigured = true, MethodUp = true, ProxyListening = true, RemoteDns = true,
			ProxyPort = 10901, ExitIp = "185.10.20.30", ExitCountry = "DE", BaselineIp = "5.200.1.1",
			SystemVpnUp = false,
		};

		static int Main()
		{
			// ---------- activation honesty: wired, but leak-gated every launch ----------
			Ok("wiring active behind leak gate", BrowserPlan.ActivationProven && BrowserPlan.LeakGateRequired);
			Ok("browser open deadline 240", BrowserPlan.OpenDeadlineSec == 240);
			// debug 5b: engine + leak gate share ONE 240s budget; a later stage gets only what is left
			Ok("open stage timeout shares deadline", BrowserPlan.OpenStageTimeoutMs(0, 999999) == 240000
				&& BrowserPlan.OpenStageTimeoutMs(0, 30000) == 30000
				&& BrowserPlan.OpenStageTimeoutMs(230000, 30000) == 10000
				&& BrowserPlan.OpenStageTimeoutMs(240000, 30000) == 0
				&& BrowserPlan.OpenStageTimeoutMs(300000, 30000) == 0
				&& BrowserPlan.OpenStageTimeoutMs(0, 0) == 0);
			Ok("corrupt profile store write blocked", BrowserPlan.StoreWriteBlocked(new System.Collections.Generic.List<string> { "x" })
				&& !BrowserPlan.StoreWriteBlocked(new System.Collections.Generic.List<string>())
				&& !BrowserPlan.StoreWriteBlocked(null));
			Ok("unproven named, not hidden", BrowserPlan.UnprovenNotes.Length >= 3
				&& BrowserPlan.UnprovenNotes.All(b => b.Length > 20)
				&& BrowserPlan.UnprovenNotes.Any(b => b.Contains("ایرانسل"))
				&& BrowserPlan.UnprovenNotes.Any(b => b.Contains("DNS")));

			// ---------- locked method: foreign + deterministic only ----------
			foreach (string m in new[] { "warp", "masque", "psiphon", "tor", "fenix", "ghost", "windscribe", "proton", "free" })
				Ok("lockable " + m, BrowserPlan.TryCreate("a1b2c3d4e5f60718", "x", m, "", "0123456789abcdef0123456789abcdef", 1, out _, out _));
			foreach (string m in new[] { "direct", "outline", "hybrid", "auto", "foreign", "gool", "route64", "", null })
				Ok("not lockable " + (m ?? "null"),
					!BrowserPlan.TryCreate("a1b2c3d4e5f60718", "x", m, "", "0123456789abcdef0123456789abcdef", 1, out _, out var why) && why.Length > 0);
			Ok("account methods flagged", BrowserPlan.MethodOf("fenix").NeedsAccount && BrowserPlan.MethodOf("ghost").NeedsAccount
				&& BrowserPlan.MethodOf("windscribe").NeedsAccount && BrowserPlan.MethodOf("proton").NeedsAccount
				&& !BrowserPlan.MethodOf("tor").NeedsAccount && !BrowserPlan.MethodOf("free").NeedsAccount);

			// ---------- profile validation / identity isolation ----------
			Ok("bad id rejected (path escape)", !BrowserPlan.TryCreate("../evil", "x", "tor", "", "0123456789abcdef0123456789abcdef", 1, out _, out _));
			Ok("upper-case id rejected", !BrowserPlan.TryCreate("A1B2C3D4E5F60718", "x", "tor", "", "0123456789abcdef0123456789abcdef", 1, out _, out _));
			Ok("empty/long/control name rejected",
				!BrowserPlan.TryCreate("a1b2c3d4e5f60718", " ", "tor", "", "0123456789abcdef0123456789abcdef", 1, out _, out _)
				&& !BrowserPlan.TryCreate("a1b2c3d4e5f60718", new string('x', 41), "tor", "", "0123456789abcdef0123456789abcdef", 1, out _, out _)
				&& !BrowserPlan.TryCreate("a1b2c3d4e5f60718", "a\nb", "tor", "", "0123456789abcdef0123456789abcdef", 1, out _, out _));
			Ok("IR country rejected at creation", !BrowserPlan.TryCreate("a1b2c3d4e5f60718", "x", "psiphon", "IR", "0123456789abcdef0123456789abcdef", 1, out _, out _));
			Ok("bad seed rejected", !BrowserPlan.TryCreate("a1b2c3d4e5f60718", "x", "tor", "", "xyz", 1, out _, out _));
			var p1 = Make(); var p2 = Make(id: "0011223344556677", seed: "fedcba9876543210fedcba9876543210", name: "دو");
			Ok("separate identity dirs", BrowserPlan.IdentityDir(p1) == "browsers/a1b2c3d4e5f60718"
				&& BrowserPlan.IdentityDir(p2) == "browsers/0011223344556677"
				&& BrowserPlan.IdentityDir(p1) != BrowserPlan.IdentityDir(p2));

			// ---------- fixed, distinct fingerprint (never uniform) ----------
			var f1 = BrowserPlan.Fingerprint(p1); var f1b = BrowserPlan.Fingerprint(Make());
			var f2 = BrowserPlan.Fingerprint(p2);
			Ok("fingerprint stable for same seed", f1.UserAgent == f1b.UserAgent && f1.Language == f1b.Language
				&& f1.HardwareConcurrency == f1b.HardwareConcurrency && f1.DeviceMemoryGb == f1b.DeviceMemoryGb
				&& f1.ScreenWidth == f1b.ScreenWidth && f1.CanvasSeed == f1b.CanvasSeed);
			Ok("fingerprint differs per profile", f1.CanvasSeed != f2.CanvasSeed
				&& (f1.UserAgent != f2.UserAgent || f1.Language != f2.Language
					|| f1.HardwareConcurrency != f2.HardwareConcurrency || f1.ScreenWidth != f2.ScreenWidth));
			// many seeds must not collapse to one identity
			var seeds = Enumerable.Range(0, 40).Select(i => BrowserPlan.Fingerprint(
				Make(seed: i.ToString("x8") + "0123456789abcdef01234567")).CanvasSeed).Distinct().Count();
			Ok("40 seeds -> 40 canvas identities", seeds == 40, seeds.ToString());
			string script = BrowserPlan.NavigatorScript(f1);
			Ok("navigator script carries the fingerprint", script.Contains("hardwareConcurrency")
				&& script.Contains(f1.HardwareConcurrency.ToString()) && script.Contains("deviceMemory")
				&& script.Contains("languages") && !script.Contains(p1.Name));

			// ---------- persistence: round-trip, tamper rejects (locked method cannot be edited) ----------
			string line = BrowserPlan.Serialize(p1);
			Ok("serialize/parse round-trip", BrowserPlan.TryParse(line, out var back, out _)
				&& back.Id == p1.Id && back.Method == p1.Method && back.Seed == p1.Seed && back.Name == p1.Name);
			Ok("method tamper rejected", !BrowserPlan.TryParse(line.Replace("|tor|", "|direct|"), out _, out _));
			Ok("seed tamper rejected", !BrowserPlan.TryParse(line.Replace("0123456789abcdef", "0123456789abcde0"), out _, out _));
			Ok("garbage rejected, never defaulted", !BrowserPlan.TryParse("hello", out var none, out _) && none == null
				&& !BrowserPlan.TryParse(null, out none, out _) && none == null);

			// ---------- fail-closed open gate: method first, verified foreign exit ----------
			Ok("healthy facts open", BrowserPlan.JudgeOpen(p1, Good()).Action == BrowserAction.Open);
			void Closed(string name, Action<BrowserFacts> spoil)
			{
				var f = Good(); spoil(f);
				var v = BrowserPlan.JudgeOpen(p1, f);
				Ok("stay closed: " + name, v.Action == BrowserAction.StayClosed && v.ReasonFa.Length > 0, v.ReasonFa);
			}
			Closed("method down", f => f.MethodUp = false);
			Closed("proxy not listening", f => f.ProxyListening = false);
			Closed("local DNS", f => f.RemoteDns = false);
			Closed("exit probe failed", f => f.ExitIp = null);
			Closed("exit country unknown", f => f.ExitCountry = "");
			Closed("exit is Iran", f => f.ExitCountry = "IR");
			Closed("exit is real IP", f => f.ExitIp = f.BaselineIp);
			Closed("reserved engine port", f => f.ProxyPort = 10880);
			Closed("privileged port", f => f.ProxyPort = 443);
			// system VPN up: final exit must be the profile method's, not the system VPN's
			Closed("exit is system VPN exit", f => { f.SystemVpnUp = true; f.ExitIp = f.BaselineIp; });
			var sysOk = Good(); sysOk.SystemVpnUp = true;
			Ok("system VPN up + method exit differs -> open", BrowserPlan.JudgeOpen(p1, sysOk).Allowed);
			// locked country must match the verified exit
			var pDe = Make(method: "psiphon", country: "DE");
			// country cannot be locked where it cannot be chosen/proven (warp/masque/tor)
			foreach (string m in new[] { "warp", "masque", "tor" })
				Ok("country not lockable for " + m,
					!BrowserPlan.TryCreate("a1b2c3d4e5f60718", "x", m, "DE", "0123456789abcdef0123456789abcdef", 1, out _, out var cwhy) && cwhy.Length > 0);
			foreach (string m in new[] { "psiphon", "fenix", "ghost", "windscribe", "proton", "free" })
				Ok("country lockable for " + m,
					BrowserPlan.TryCreate("a1b2c3d4e5f60718", "x", m, "DE", "0123456789abcdef0123456789abcdef", 1, out _, out _));
			// Tor exit loc=T1 is foreign proof for Tor only
			var fT1 = Good(); fT1.ExitCountry = "T1";
			Ok("tor T1 exit opens", BrowserPlan.JudgeOpen(p1, fT1).Allowed);
			Ok("T1 exit for non-tor stays closed",
				BrowserPlan.JudgeOpen(Make(method: "psiphon"), fT1).Action == BrowserAction.StayClosed);
			Ok("locked country matches", BrowserPlan.JudgeOpen(pDe, Good()).Allowed);
			var fNl = Good(); fNl.ExitCountry = "NL";
			Ok("locked country mismatch stays closed", BrowserPlan.JudgeOpen(pDe, fNl).Action == BrowserAction.StayClosed);
			// account method without account/config: greyed, reason shown
			var pFx = Make(method: "fenix"); var fNoAcc = Good(); fNoAcc.MethodConfigured = false;
			var vNoAcc = BrowserPlan.JudgeOpen(pFx, fNoAcc);
			Ok("account method unconfigured stays closed", vNoAcc.Action == BrowserAction.StayClosed
				&& vNoAcc.ReasonFa.Contains("حساب"));
			Ok("null profile/facts stay closed", BrowserPlan.JudgeOpen(null, Good()).Action == BrowserAction.StayClosed
				&& BrowserPlan.JudgeOpen(p1, null).Action == BrowserAction.StayClosed);

			// ---------- while open: drop = stop, never leak ----------
			Ok("healthy stays open", BrowserPlan.JudgeWhileOpen(p1, Good()).Action == BrowserAction.KeepOpen);
			void Closes(string name, Action<BrowserFacts> spoil)
			{
				var f = Good(); spoil(f);
				var v = BrowserPlan.JudgeWhileOpen(p1, f);
				Ok("close now: " + name, v.Action == BrowserAction.CloseNow && v.ReasonFa.Length > 0, v.ReasonFa);
			}
			Closes("method dropped", f => f.MethodUp = false);
			Closes("proxy dropped", f => f.ProxyListening = false);
			Closes("DNS went local", f => f.RemoteDns = false);
			Closes("exit probe lost", f => f.ExitIp = null);
			Closes("exit became Iran", f => f.ExitCountry = "ir");
			Closes("exit became baseline", f => f.ExitIp = f.BaselineIp);

			// ---------- launch order: browser last, only when allowed ----------
			var steps = BrowserPlan.LaunchSteps(p1, Good());
			Ok("browser created last", steps[steps.Length - 1] == "create-browser"
				&& Array.IndexOf(steps, "start-locked-method") < Array.IndexOf(steps, "create-browser")
				&& Array.IndexOf(steps, "verify-foreign-exit") < Array.IndexOf(steps, "create-browser"));
			var fDown = Good(); fDown.MethodUp = false;
			Ok("no browser step without method", !BrowserPlan.LaunchSteps(p1, fDown).Contains("create-browser"));
			Ok("delete order", BrowserPlan.DeleteSteps(p1).SequenceEqual(
				new[] { "close-browser", "stop-locked-method", "delete-identity-dir:browsers/a1b2c3d4e5f60718" }));

			// ---------- navigation ----------
			Ok("https public ok", BrowserPlan.JudgeNavigation(true, "https://example.com/x").Allowed);
			// field regression: home must show (search/bookmarks/history, country only), trace never — not
			// even via a poisoned bookmark/history entry left by the old visible-trace version
			string home = BrowserPlan.EmbeddedHomeHtml("هویت ۱", "فایرفاکس VPN", "NL",
				new[] { "https://example.com/", BrowserPlan.TraceUrl, "data:text/html,hi" },
				new[] { "https://example.org/", "https://www.cloudflare.com/cdn-cgi/trace" });
			Ok("embedded home: search+bookmarks+history, no raw trace/ip",
				home.Contains("duckduckgo.com") && home.Contains("example.com") && home.Contains("example.org")
				&& !home.Contains("cdn-cgi/trace") && !home.Contains("185.10.20.30") && home.Contains("NL")
				&& home.Contains("<title>خانه</title>") && home.Contains("onsubmit"));
			Ok("home country display: code/T1/unknown, never ip",
				BrowserPlan.ExitCountryDisplay("de") == "DE" && BrowserPlan.ExitCountryDisplay("T1") == "خارجی"
				&& BrowserPlan.ExitCountryDisplay(null) == "?" && BrowserPlan.ExitCountryDisplay("") == "?");
			// field regression root cause: NavigateToString's URI (empty/data:/about:srcdoc depending on
			// runtime) was judged as a user navigation and cancelled by the http/https gate, leaving the
			// trace page on screen. Host-armed internal navigation must pass; page-initiated must not.
			foreach (string u in new[] { "", "about:blank", "about:srcdoc", "data:text/html,<h1>خانه</h1>",
				"data:text/html;base64,PGgxPg==", BrowserPlan.InternalHomeUrl })
				Ok("host-armed home navigation allowed [" + u + "]",
					BrowserPlan.DecideNavigation(true, u, true) == BrowserPlan.BrowserNavDecision.AllowInternalHome);
			foreach (string u in new[] { "data:text/html,hi", "about:srcdoc", BrowserPlan.InternalHomeUrl, "" })
				Ok("page-initiated internal navigation blocked [" + u + "]",
					BrowserPlan.DecideNavigation(true, u, false) == BrowserPlan.BrowserNavDecision.Block);
			Ok("armed home never admits trace/public/private",
				BrowserPlan.DecideNavigation(true, BrowserPlan.TraceUrl, true) == BrowserPlan.BrowserNavDecision.Block
				&& BrowserPlan.DecideNavigation(true, "https://example.com/", true) == BrowserPlan.BrowserNavDecision.AllowPublic
				&& BrowserPlan.DecideNavigation(true, "https://127.0.0.1/", true) == BrowserPlan.BrowserNavDecision.Block);
			Ok("home not shown while method unhealthy, blanking always allowed",
				BrowserPlan.DecideNavigation(false, "data:text/html,hi", true) == BrowserPlan.BrowserNavDecision.Block
				&& BrowserPlan.DecideNavigation(false, "about:blank", false) == BrowserPlan.BrowserNavDecision.AllowBlank
				&& BrowserPlan.DecideNavigation(false, "https://example.com/", false) == BrowserPlan.BrowserNavDecision.Block);
			// trace is never a visible-tab navigation, however it is reached
			foreach (string u in new[] { BrowserPlan.TraceUrl, "https://cloudflare.com/cdn-cgi/trace",
				"http://example.com/cdn-cgi/trace?x=1", "https://example.com/foo/cdn-cgi/trace/" })
				Ok("trace blocked in visible tab " + u,
					!BrowserPlan.JudgeNavigation(true, u).Allowed && BrowserPlan.IsTraceUrl(u)
					&& !BrowserPlan.IsRecordableUrl(u));
			Ok("recordable: public only",
				BrowserPlan.IsRecordableUrl("https://example.com/")
				&& !BrowserPlan.IsRecordableUrl("about:blank") && !BrowserPlan.IsRecordableUrl("data:text/html,hi")
				&& !BrowserPlan.IsRecordableUrl(BrowserPlan.InternalHomeUrl) && !BrowserPlan.IsRecordableUrl(null));
			Ok("address display hides home/internal/trace sources",
				BrowserPlan.AddressDisplay("data:text/html,hi", true) == ""
				&& BrowserPlan.AddressDisplay(BrowserPlan.TraceUrl, false) == ""
				&& BrowserPlan.AddressDisplay("data:text/html,hi", false) == ""
				&& BrowserPlan.AddressDisplay("about:blank", false) == "about:blank"
				&& BrowserPlan.AddressDisplay("https://example.com/x", false) == "https://example.com/x");
			Ok("address normalize: search/domain/url/home",
				BrowserPlan.NormalizeAddress("g").StartsWith("https://duckduckgo.com/?q=g")
				&& BrowserPlan.NormalizeAddress("example.com") == "https://example.com"
				&& BrowserPlan.NormalizeAddress("https://example.com/x") == "https://example.com/x"
				&& BrowserPlan.NormalizeAddress("") == BrowserPlan.InternalHomeUrl
				&& BrowserPlan.NormalizeAddress("   ") == BrowserPlan.InternalHomeUrl
				&& BrowserPlan.NormalizeAddress("about:blank") == BrowserPlan.InternalHomeUrl
				&& BrowserPlan.NormalizeAddress("hello world").Contains("q=hello%20world"));
			Ok("address normalize: domain forms",
				BrowserPlan.NormalizeAddress("www.example.co.uk/path?q=1") == "https://www.example.co.uk/path?q=1"
				&& BrowserPlan.NormalizeAddress("example.com.") == "https://example.com."
				&& BrowserPlan.NormalizeAddress("example.com:8080/x") == "https://example.com:8080/x"
				&& BrowserPlan.NormalizeAddress("//example.com/x") == "https://example.com/x"
				&& BrowserPlan.NormalizeAddress("https:example.com") == "https://example.com"
				&& BrowserPlan.NormalizeAddress("HTTP://example.com/x") == "http://example.com/x"
				&& BrowserPlan.NormalizeAddress("1.2.3.4/x") == "https://1.2.3.4/x"
				&& BrowserPlan.NormalizeAddress("[2606:4700:4700::1111]/") == "https://[2606:4700:4700::1111]/");
			Ok("address normalize: searches, not broken URLs",
				BrowserPlan.NormalizeAddress("vpn").Contains("q=vpn")
				&& BrowserPlan.NormalizeAddress("a.b").Contains("q=a.b")
				&& BrowserPlan.NormalizeAddress("example..com").Contains("q=example..com")
				&& BrowserPlan.NormalizeAddress("-example.com").Contains("q=-example.com")
				&& BrowserPlan.NormalizeAddress("example_domain.com").Contains("q=example_domain.com")
				&& BrowserPlan.NormalizeAddress("چطور vpn").Contains("duckduckgo.com/?q="));
			Ok("address normalize: explicit schemes judged, never searched",
				BrowserPlan.NormalizeAddress("file:///etc/passwd") == "file:///etc/passwd"
				&& BrowserPlan.NormalizeAddress("javascript:alert(1)") == "javascript:alert(1)"
				&& BrowserPlan.NormalizeAddress("data:text/html,hi") == "data:text/html,hi"
				&& !BrowserPlan.JudgeNavigation(true, BrowserPlan.NormalizeAddress("javascript:alert(1)")).Allowed
				&& !BrowserPlan.JudgeNavigation(true, BrowserPlan.NormalizeAddress(BrowserPlan.TraceUrl)).Allowed
				&& !BrowserPlan.JudgeNavigation(true, BrowserPlan.NormalizeAddress("localhost:8080")).Allowed
				&& !BrowserPlan.JudgeNavigation(true, BrowserPlan.NormalizeAddress("127.0.0.1:8080")).Allowed
				&& !BrowserPlan.JudgeNavigation(true, BrowserPlan.NormalizeAddress("[::1]")).Allowed);
			Ok("about:blank ok even while starting", BrowserPlan.JudgeNavigation(false, "about:blank").Allowed);
			foreach (string u in new[] { "https://127.0.0.1/admin", "http://localhost:8080/", "https://192.168.1.1/",
				"https://10.0.0.5/", "https://[::1]/", "https://printer.local/", "file:///etc/passwd",
				"javascript:alert(1)", "data:text/html,hi", "chrome://settings", "https://user:pass@example.com/",
				"ftp://example.com/", BrowserPlan.InternalHomeUrl, "", null })
				Ok("navigation blocked " + (u ?? "null"), !BrowserPlan.JudgeNavigation(true, u).Allowed);
			Ok("no navigation while method unhealthy",
				BrowserPlan.JudgeNavigation(false, "https://example.com/").Action == BrowserAction.CloseNow);

			// ---------- runtime leak self-test verdict ----------
			BrowserPlan.BrowserLeakFacts LeakGood() => new BrowserPlan.BrowserLeakFacts
			{
				DeadProxyFailed = true, LiveExitIp = "185.10.20.30", LiveExitCountry = "DE",
				BaselineIp = "5.200.1.1", WebRtcChecked = true, WebRtcCandidates = new string[0],
			};
			Ok("leak test pass opens", BrowserPlan.JudgeLeakTest(p1, LeakGood()).Action == BrowserAction.Open);
			void LeakClosed(string name, Action<BrowserPlan.BrowserLeakFacts> spoil)
			{
				var f = LeakGood(); spoil(f);
				var v = BrowserPlan.JudgeLeakTest(p1, f);
				Ok("leak test stays closed: " + name, v.Action == BrowserAction.StayClosed && v.ReasonFa.Length > 0, v.ReasonFa);
			}
			LeakClosed("dead proxy still loaded (direct path)", f => f.DeadProxyFailed = false);
			LeakClosed("live trace failed", f => f.LiveExitIp = null);
			LeakClosed("live exit Iran", f => f.LiveExitCountry = "IR");
			LeakClosed("live exit is baseline", f => f.LiveExitIp = f.BaselineIp);
			LeakClosed("webrtc not checked", f => f.WebRtcChecked = false);
			LeakClosed("webrtc srflx baseline", f => f.WebRtcCandidates =
				new[] { "candidate:1 1 udp 123 5.200.1.1 54321 typ srflx raddr 0.0.0.0 rport 0" });
			LeakClosed("webrtc raw host", f => f.WebRtcCandidates =
				new[] { "candidate:2 1 udp 123 192.168.1.7 54321 typ host" });
			var fMdns = LeakGood(); fMdns.WebRtcCandidates = new[] { "candidate:3 1 udp 123 abc.local 54321 typ host" };
			Ok("webrtc mdns host only opens", BrowserPlan.JudgeLeakTest(p1, fMdns).Allowed);
			Ok("leak test null stays closed", BrowserPlan.JudgeLeakTest(p1, null).Action == BrowserAction.StayClosed
				&& BrowserPlan.JudgeLeakTest(null, LeakGood()).Action == BrowserAction.StayClosed);
			Ok("timezone matches exit, unknown not invented", BrowserPlan.TimezoneFor("DE") == "Europe/Berlin"
				&& BrowserPlan.TimezoneFor("IR") == null && BrowserPlan.TimezoneFor(null) == null
				&& BrowserPlan.TimezoneFor("XX") == null);
			Ok("webrtc probe script present", BrowserPlan.WebRtcProbeScript.Contains("RTCPeerConnection")
				&& BrowserPlan.WebRtcProbeScript.Contains("__rahLeak"));

			// ---------- WebView2 arguments: proxy-only, no DNS/WebRTC/QUIC/loopback leak paths ----------
			string args = BrowserPlan.WebView2Args(10901);
			Ok("socks5 loopback proxy", args.Contains("--proxy-server=\"socks5://127.0.0.1:10901\""), args);
			Ok("loopback bypass removed", args.Contains("--proxy-bypass-list=\"<-loopback>\""));
			Ok("local DNS resolution killed", args.Contains("--host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE 127.0.0.1\""));
			Ok("quic off", args.Contains("--disable-quic"));
			Ok("webrtc non-proxied udp off", args.Contains("--force-webrtc-ip-handling-policy=disable_non_proxied_udp"));
			Ok("dns prefetch + pings off", args.Contains("--dns-prefetch-disable") && args.Contains("--no-pings"));
			Ok("no direct/pac fallback in args", !args.Contains("direct") && !args.Contains("pac"));
			Ok("bad port -> no args (no browser)", BrowserPlan.WebView2Args(10880) == null
				&& BrowserPlan.WebView2Args(0) == null && BrowserPlan.WebView2Args(70000) == null);

			Console.WriteLine(fail == 0 ? "ALL BROWSER OK" : fail + " FAILURES");
			return fail == 0 ? 0 : 1;
		}
	}
}
