// v0.11.0: آزمون واحد داوری E203 (TunCheck.Judge/Accept، TunVerify) و تصمیم ترمیم خودکار (RepairPolicy).
// Pass 5: هر باگ یک «بازتولید» دارد: همان سناریو با منطق قدیمی (کپی دقیق کد bc1021d در Legacy) باید رد شود و با منطق تازه قبول.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah { static class P {
	static int fail;
	static void Ok(string name, string got, bool wantPass)
	{
		bool pass = got == null;
		Console.WriteLine($"{(pass == wantPass ? "OK  " : "FAIL")} {name}: {(got ?? "pass")}");
		if (pass != wantPass) { fail++; StopFirst(); }
	}
	static void StopFirst() { if (Environment.GetEnvironmentVariable("RAH_TT_STOPFIRST") == "1") { Console.WriteLine("STOP at first FAIL"); Environment.Exit(1); } }
	static void Is(string name, bool cond, string detail = "")
	{
		detail ??= "(null)"; // a mutant that accepts a leak leaves Why null: report FAIL, do not crash
		Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
		if (!cond) { fail++; StopFirst(); }
	}
	static string FindRoot()
	{
		var d = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
		while (d != null && !System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "src/app/Rah/MainForm.cs"))) d = d.Parent;
		return d?.FullName ?? System.IO.Directory.GetCurrentDirectory();
	}
	/// <summary>0.13.0-test3: RAH_TT_SRC=«rel=path» replaces one text-read source with a mutated copy (tools/tunmutants.ps1).</summary>
	static string Src(string rel)
	{
		var o = Environment.GetEnvironmentVariable("RAH_TT_SRC");
		if (!string.IsNullOrEmpty(o)) { int i = o.IndexOf('='); if (i > 0 && o.Substring(0, i).Replace('\\', '/') == rel) return System.IO.File.ReadAllText(o.Substring(i + 1)).Replace("\r", ""); }
		return System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), rel)).Replace("\r", ""); // CRLF checkout on Windows = same text as the mutant copies
	}
	static Trace T(string ip, string loc, string colo = "FRA", string warp = "off") => Trace.Parse($"fl=1\nip={ip}\nloc={loc}\ncolo={colo}\nwarp={warp}\n");

	// ───────── Legacy: کد آزمون bc1021d، کپی دقیق (برای بازتولید باگ‌ها) ─────────
	static string LegacyJudge(TunPath path, bool foreign, bool nat64, Trace race, Trace before, Trace now, long conns0, long conns1)
	{
		if (now == null) return "درخواست آزمون از داخل تونل جواب نگرفت";
		if (foreign && string.Equals(now.Loc, "IR", StringComparison.OrdinalIgnoreCase)) return "خروجی ایران بود (ترافیک از تونل نرفت)";
		switch (path)
		{
			case TunPath.Engine:
				if (conns0 < 0 || conns1 < 0) return "شمارندهٔ موتور خوانده نشد";
				if (conns1 <= conns0) return "موتور هیچ اتصالی از تونل نگرفت (ترافیک از کنار تونل رفت)";
				if (!nat64) return race != null && now.Ip == race.Ip ? null : "IP خروجی با IP آزمون موتور فرق داشت";
				if (now.Ip != null && now.Ip.Contains(":")) return "خروجی IPv6 خودِ شما بود (ترافیک از موتور نگذشت)";
				if (before != null && !string.IsNullOrEmpty(before.Ip) && now.Ip == before.Ip) return "خروجی همان IP واقعی شما بود";
				return null;
			case TunPath.Psiphon:
				if (race != null && now.Ip == race.Ip) return null;
				if (before != null && !string.IsNullOrEmpty(before.Ip) && now.Ip != before.Ip) return null;
				return "خروجی با Psiphon فرق داشت";
			default:
				if ((race != null && now.Ip == race.Ip) || now.IsWarp) return null;
				return "خروجی نه IP روش برنده بود نه وارپ";
		}
	}
	/// <summary>حلقهٔ آزمون ConnectAsync در bc1021d: یک مقصد (trace کلادفلر با نام)، شمارندهٔ پایه فقط یک بار، پنجرهٔ ثابت.</summary>
	static async Task<string> LegacyVerify(string url, TunPath path, bool foreign, bool nat64, Trace race, Trace before, Func<long> conns, int windowMs, int tryMs)
	{
		var sw = Stopwatch.StartNew(); string why = null;
		long oc0 = conns != null ? conns() : 0, oc1 = oc0;
		while (sw.ElapsedMilliseconds < windowMs)
		{
			var last = (await TunProbe.OneAsync(url, true, tryMs, CancellationToken.None)).Trace;
			if (conns != null) oc1 = conns();
			why = LegacyJudge(path, foreign, nat64, race, before, last, oc0, oc1);
			if (why == null) return null;
			await Task.Delay(200);
		}
		return why ?? "no attempt";
	}
	static bool LegacyRestartAdapter(bool probeOk) => !probeOk; // NetFix.AfterDisconnect در bc1021d

	// ───────── سرورهای محلی برای شبیه‌سازی مقصدها از داخل تونل ─────────
	static readonly List<TcpListener> servers = new List<TcpListener>();
	/// <summary>سرور HTTP: body=null یعنی سیاه‌چاله (اتصال را می‌پذیرد و هرگز جواب نمی‌دهد؛ مثل مقصدی که زیر desync گیر می‌کند).</summary>
	static int Serve(Func<string> body, int status = 200, Action onConn = null)
	{
		// dual-stack: on Windows "localhost" resolves to ::1 first
		var l = new TcpListener(IPAddress.IPv6Any, 0); l.Server.DualMode = true; l.Start(); servers.Add(l);
		_ = Task.Run(async () =>
		{
			while (true)
			{
				TcpClient c; try { c = await l.AcceptTcpClientAsync(); } catch { return; }
				onConn?.Invoke();
				_ = Task.Run(async () =>
				{
					try
					{
						var s = c.GetStream(); var buf = new byte[4096];
						await s.ReadAsync(buf, 0, buf.Length);
						var b = body?.Invoke();
						if (b == null) { await Task.Delay(Timeout.Infinite); return; }
						string reason = status == 204 ? "No Content" : "OK";
						string resp = status == 204 ? $"HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
							: $"HTTP/1.1 {status} {reason}\r\nContent-Type: text/plain\r\nContent-Length: {Encoding.ASCII.GetByteCount(b)}\r\nConnection: close\r\n\r\n{b}";
						var o = Encoding.ASCII.GetBytes(resp); await s.WriteAsync(o, 0, o.Length); c.Close();
					}
					catch { }
				});
			}
		});
		return ((IPEndPoint)l.LocalEndpoint).Port;
	}
	static int ClosedPort() { var l = new TcpListener(IPAddress.IPv6Any, 0); l.Server.DualMode = true; l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
	static string TraceBody(Trace t) => $"fl=1\nip={t.Ip}\nloc={t.Loc}\ncolo={t.Colo}\nwarp={t.Warp}\n";

	/// <summary>شمارندهٔ موتور شبیه‌سازی‌شده: اولین n خواندن ‎-1 (موتور مشغول)، بعد هر اتصال واقعی به سرورها یکی اضافه می‌کند.</summary>
	sealed class Engine { internal long Conns; internal int FailFirst; internal bool Frozen; int reads;
		internal long Read() { reads++; return reads <= FailFirst ? -1 : Interlocked.Read(ref Conns); }
		internal void Hit() { if (!Frozen) Interlocked.Increment(ref Conns); } }

	static async Task<(Trace got, TunVerify v, long ms)> Run(TunVerify v)
	{
		var sw = Stopwatch.StartNew();
		var got = await v.RunAsync(CancellationToken.None);
		return (got, v, sw.ElapsedMilliseconds);
	}

	static int Main() => MainAsync().GetAwaiter().GetResult();
	static async Task<int> MainAsync()
	{
		// 0.13.0-test3: first, so a mutant (tools/tunmutants.ps1, RAH_TT_STOPFIRST=1) stops here without the slow real-socket checks below
		Console.WriteLine("── 0.13.0-test3: Tor — own rule (T1 / race-IP exit + this tor's stream counter), never Iran / the user's IP ──");
		{
			// field log 0.13.0+0d9a69d: «10 دور، جواب 26/30، DNS بله»، exit T1/TXL, E203 «خروجی نه IP روش برنده بود نه وارپ»
			var torRace = T("185.220.101.4", "T1", "FRA"); var torNow = T("192.42.116.16", "T1", "TXL"); var real = T("5.120.33.9", "IR", "IKA");
			var torPath = TunCheck.PathFor(false, false, false, false, false, true);
			Is("tor → its own path (log label «Tor», not «Warp»)", torPath == TunPath.Tor && torPath.ToString() == "Tor" && TunCheck.PathFor(true, true, true, true, true, true) == TunPath.Tor);
			Is("not tor → unchanged paths", TunCheck.PathFor(false, false, false, false, false, false) == TunPath.Warp && TunCheck.PathFor(false, false, true, false, false, false) == TunPath.Psiphon);
			Is("REPRO field log: the old default (Warp) rule rejects a working Tor exit", LegacyJudge(TunPath.Warp, true, false, torRace, real, torNow, -1, -1) != null
				&& TunCheck.Judge(TunPath.Warp, true, false, torRace, real, torNow, -1, -1) != null);
			Ok("T1 exit (other circuit) + stream counter grew → pass", TunCheck.Judge(TunPath.Tor, true, false, torRace, real, torNow, 4, 6), true);
			Ok("race IP exit (not T1) + counter grew → pass", TunCheck.Judge(TunPath.Tor, true, false, torRace, real, T("185.220.101.4", "DE"), 4, 5), true);
			Ok("T1 exit but the counter did not grow → fail (not through this tor)", TunCheck.Judge(TunPath.Tor, true, false, torRace, real, torNow, 6, 6), false);
			Is("… and the reason names the engine counter", (TunCheck.Judge(TunPath.Tor, true, false, torRace, real, torNow, 6, 6) ?? "").StartsWith(TunCheck.CritEngine));
			Ok("non-T1 foreign exit ≠ race IP (stale WARP / other proxy) → fail even with the counter grown", TunCheck.Judge(TunPath.Tor, true, false, torRace, real, T("104.28.1.2", "DE", "FRA", "on"), 4, 9), false);
			Is("… as an exit (leak) reason", (TunCheck.Judge(TunPath.Tor, true, false, torRace, real, T("104.28.1.2", "DE"), 4, 9) ?? "").StartsWith(TunCheck.CritExit));
			Ok("Iran exit → fail (even with foreign=false and the counter grown)", TunCheck.Judge(TunPath.Tor, false, false, torRace, real, T("2.176.1.1", "IR"), 4, 9), false);
			Ok("Iran exit → fail even when it is the race IP (foreign=false, counter grown)", TunCheck.Judge(TunPath.Tor, false, false, T("2.176.1.1", "IR"), real, T("2.176.1.1", "IR"), 4, 9), false);
			Is("… as an exit (leak) reason", (TunCheck.Judge(TunPath.Tor, false, false, torRace, real, T("2.176.1.1", "IR"), 4, 9) ?? "").StartsWith(TunCheck.CritExit));
			Ok("the user's real IP → fail (counter grown)", TunCheck.Judge(TunPath.Tor, true, false, torRace, T("5.120.33.9", "DE"), T("5.120.33.9", "DE"), 4, 9), false);
			Ok("the user's real IP even if marked T1 → fail", TunCheck.Judge(TunPath.Tor, true, false, torRace, T("5.120.33.9", "T1"), T("5.120.33.9", "T1"), 4, 9), false);
			Ok("race IP = real IP (odd race) still fails", TunCheck.Judge(TunPath.Tor, true, false, real, real, real, 4, 9), false);
			Ok("no answer → fail", TunCheck.Judge(TunPath.Tor, true, false, torRace, real, null, 4, 9), false);
			Ok("counter unavailable (control port did not open): T1 still passes", TunCheck.Judge(TunPath.Tor, true, false, torRace, real, torNow, -1, -1), true);
			Ok("counter unavailable: race IP alone (not T1) fails", TunCheck.Judge(TunPath.Tor, true, false, torRace, real, T("185.220.101.4", "DE"), -1, -1), false);
			Ok("counter half-read → fail", TunCheck.Judge(TunPath.Tor, true, false, torRace, real, torNow, 4, -1), false);
			Ok("real IP unknown: T1 + counter → pass", TunCheck.Judge(TunPath.Tor, true, false, torRace, null, torNow, 1, 2), true);
			Ok("race unknown: T1 + counter → pass", TunCheck.Judge(TunPath.Tor, true, false, null, real, torNow, 1, 2), true);
			Ok("race unknown: non-T1 → fail", TunCheck.Judge(TunPath.Tor, true, false, null, real, T("9.9.9.9", "DE"), 1, 2), false);
			Ok("t1 lower-case loc accepted", TunCheck.Judge(TunPath.Tor, true, false, torRace, real, T("192.42.116.16", "t1"), 1, 2), true);
			// Accept: a 204 (no exit info) is never enough for Tor; an IP target trace waits for DNS like the others
			Ok("Accept: 204 only → wait for a trace", TunCheck.Accept(TunPath.Tor, true, false, torRace, real, new Probe { Answered = true, ViaName = true }, true, 1, 5), false);
			Ok("Accept: T1 trace by name + counter → pass", TunCheck.Accept(TunPath.Tor, true, false, torRace, real, new Probe { Answered = true, ViaName = true, Trace = torNow }, true, 1, 5), true);
			Ok("Accept: T1 trace via IP, DNS not yet → wait", TunCheck.Accept(TunPath.Tor, true, false, torRace, real, new Probe { Answered = true, ViaName = false, Trace = torNow }, false, 1, 5), false);
			Is("tor window 55 s (slow circuits, was 25)", TunCheck.WindowMs(TunPath.Tor) == 55000);
			string engT = Src("src/app/Rah/Engines.cs");
			Is("wiring: PathFor gets c.Tor", engT.Contains("TunCheck.PathFor(c.Hybrid, engineDirect, c.Psiphon, c.Reverse, c.Free || c.FreeBranch || c.Wg != null || c.Veil, c.Tor, c.Fenix || c.Ghost || c.GhostBranch)")
				&& engT.Contains("FloorMs = c => PostTun.FloorMs(c.Psiphon, c.Hybrid || (c.Outline && !c.Psiphon), c.Tor),"));
			Is("wiring: the data check reads this tor's stream counter", engT.Contains("Conns = engineDirect ? (x => c.OutlineConnsAsync(x)) : c.Tor ? (x => c.TorStreamsAsync(x)) : c.Fenix || c.Ghost || c.GhostBranch ? (x => c.SocksConnsAsync(x)) : null,")
				&& engT.Contains("internal Task<long> TorStreamsAsync(CancellationToken ct) => Task.FromResult(torCtl?.Streams ?? -1);"));
			Is("wiring: the control connection opens after bootstrap and closes with the engine", engT.Contains("await TorControl.OpenAsync(\n\t\t\t\t\t\t\tControlPortOverride > 0 ? ControlPortOverride : TorPlan.ControlPort, TorPlan.CookieFile(data), 3000, ct)")
				&& engT.Contains("p?.Dispose(); h?.Dispose(); torCtl?.Dispose();") && engT.Contains("p?.Dispose(); torCtl?.Dispose();"));
		}


		// test8 field: Fenix DE/MUC inside ok, TUN 18/20 answers, exit DE/MUC, still E203 (Warp rule: exit IP rotated, warp=off);
		// Ghost E301 twice. Fenix/Ghost get ForeignExit: foreign, never IR, never own IP.
		Console.WriteLine("── test8: Fenix/Ghost ForeignExit TUN rule ──");
		{
			var raceF = T("185.10.20.30", "DE", "MUC"); var realF = T("5.120.33.9", "IR", "IKA");
			Is("domainProxy -> ForeignExit", TunCheck.PathFor(false,false,false,false,false,false,true) == TunPath.ForeignExit);
			Ok("rotated DE exit != race IP passes with engine proof", TunCheck.Judge(TunPath.ForeignExit,true,false,raceF,realF,T("185.10.20.99","DE","MUC"),3,7), true);
			Ok("foreign exit differing from real IP passes even if SOCKS counter missed short probes (5badc1d E203)", TunCheck.Judge(TunPath.ForeignExit,true,false,raceF,realF,T("185.10.20.99","DE","MUC"),7,7), true);
			Ok("foreign exit differing from real IP passes with counter unreadable", TunCheck.Judge(TunPath.ForeignExit,true,false,raceF,realF,T("185.10.20.99","DE","MUC"),-1,-1), true);
			Ok("real IP unknown + rotated exit + engine proof passes (fenix E203)", TunCheck.Judge(TunPath.ForeignExit,true,false,raceF,null,T("185.10.20.99","DE","MUC"),3,7), true);
			Ok("real IP unknown + rotated exit no proof = inconclusive", TunCheck.Judge(TunPath.ForeignExit,true,false,raceF,null,T("185.10.20.99","DE","MUC"),7,7), false);
			Ok("real IP unknown + exact race IP + engine proof passes", TunCheck.Judge(TunPath.ForeignExit,true,false,raceF,null,raceF,3,7), true);
			Ok("IR exit fails", TunCheck.Judge(TunPath.ForeignExit,true,false,raceF,realF,T("5.120.1.1","IR"),3,7), false);
			Ok("own IP fails", TunCheck.Judge(TunPath.ForeignExit,true,false,raceF,realF,realF,3,7), false);
			Is("ForeignExit window 55 s (rotation/latency, was 25)", TunCheck.WindowMs(TunPath.ForeignExit) == 55000);
			Is("ghost branch -> ForeignExit + ghost route in supported lists", TunCheck.PathFor(false,false,false,false,false,false,true) == TunPath.ForeignExit
				&& string.Join(",", RoutePlan.RahBranches("ghost", false, true, true)) == "ghost"
				&& RoutePlan.Warp(false, "ghost", null, true, true)[0].GhostPort == RoutePlan.GhostWarpXrayPort
				&& RoutePlan.HybridUpstream("ghost", null, true).GhostPort == RoutePlan.HybridUpGhostPort
				&& RoutePlan.HybridWarps("ghost", null, true, true, true)[0].GhostPort == RoutePlan.HybridGhostWarpXrayPort);
			var tv = new TunVerify { Path = TunPath.Tor };
			Is("all paths need >=2 accepted probes", TunVerify.MinAnswers == 2);
			tv.HostCounts["www.cloudflare.com"] = (9, 10); tv.HostCounts["www.gstatic.com"] = (0, 10); tv.LastError["www.gstatic.com"] = "timeout";
			Is("per-host answered/total in summary", tv.Summary().Contains("www.cloudflare.com: 9/10") && tv.HostSummary().Contains("www.gstatic.com: 0/10 (timeout)"));
			string sbSrc = Src("src/app/Rah/SingBoxConfig.cs");
			Is("hijack-dns only protocol dns on port 53 after sniff", sbSrc.Contains("{{sniff}},") && sbSrc.Contains("{ \"protocol\": \"dns\", \"port\": 53, \"action\": \"hijack-dns\" }")
				&& sbSrc.IndexOf("{{sniff}},") < sbSrc.IndexOf("{ \"protocol\": \"dns\", \"port\": 53, \"action\": \"hijack-dns\" }"));
			Ok("no answer fails", TunCheck.Judge(TunPath.ForeignExit,true,false,raceF,realF,null,-1,-1), false);
		}

		Console.WriteLine("── 0.13.0 foreign VPN detector + baseline split (ExpressVPN / Firefox VPN already up) ──");
		{
			bool F(string n, string d, string t = "Ethernet", bool up = true, bool addr = true, bool route = true) => ForeignVpn.IsForeign(n, d, t, up, addr, route);
			Is("foreign: ExpressVPN Lightway adapter detected", F("ExpressVPN Lightway", "ExpressVPN Lightway Driver") && F("ExpressVPN", "") && F("Lightway", ""));
			Is("foreign: Mozilla/Firefox VPN WireGuard adapter detected", F("Mozilla VPN", "WireGuard Tunnel") && F("Firefox VPN", "Wintun Userspace Tunnel") && F("Mozilla VPN", "") && F("Firefox VPN", ""));
			Is("foreign: generic WireGuard / OpenVPN TAP / Wintun / WAN Miniport VPN detected",
				F("wg0", "WireGuard Tunnel") && F("OpenVPN TAP-Windows6", "TAP-Windows Adapter V9") && F("sing-tun", "Wintun Userspace Tunnel")
				&& F("VPN Connection", "WAN Miniport (IKEv2)", "Ppp") && F("Tailscale", "Tailscale Tunnel") && F("CloudflareWARP", "Wintun Userspace Tunnel"));
			Is("foreign: generic up Tunnel interface with an address detected", F("tun0", "Some Tunnel", "Tunnel"));
			Is("foreign: RahVPN's own TUN is never foreign", !F("RahVPN", "Wintun Userspace Tunnel") && !F("RahVPN-2", "RahVPN Tunnel", "Tunnel"));
			Is("foreign: physical Wi-Fi/Ethernet are not VPNs", !F("Wi-Fi", "Intel(R) Wi-Fi 6 AX201 160MHz", "Wireless80211") && !F("Ethernet", "Realtek PCIe GbE Family Controller"));
			Is("foreign: PPPoE (the user's own line) is not a VPN", !F("Broadband Connection", "WAN Miniport (PPPOE)", "Ppp"));
			Is("foreign: Teredo/ISATAP pseudo-interfaces and host-only virtual adapters are not VPNs",
				!F("Teredo Tunneling Pseudo-Interface", "Teredo Tunneling Pseudo-Interface", "Tunnel")
				&& !F("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter") && !F("VMware Network Adapter VMnet8", "VMware Virtual Ethernet Adapter"));
			Is("foreign: a down or address-less VPN adapter is not active", !F("Mozilla VPN", "WireGuard Tunnel", "Ethernet", up: false) && !F("ExpressVPN Lightway", "ExpressVPN Lightway Driver", "Ethernet", addr: false));
			Is("foreign: inactive Tailscale/ZeroTier mesh adapter (Up+address, no internet route) does not warn", !F("Tailscale", "Tailscale Tunnel", route: false) && !F("ZeroTier One", "ZeroTier Virtual Port", route: false));
			Is("foreign: Tailscale/ZeroTier with exit-node internet route still warns", F("Tailscale", "Tailscale Tunnel", route: true) && F("ZeroTier One", "ZeroTier Virtual Port", route: true));
			Is("foreign: any VPN adapter without internet route does not warn (leftover/disconnected)", !F("ExpressVPN Lightway", "ExpressVPN Lightway Driver", route: false) && !F("wg0", "WireGuard Tunnel", route: false));
			var ads = new List<ForeignVpn.Adapter> {
				new ForeignVpn.Adapter { Name = "Wi-Fi", Description = "Intel(R) Wi-Fi 6 AX201", Type = "Wireless80211", Up = true, HasAddress = true },
				new ForeignVpn.Adapter { Name = "RahVPN", Description = "Wintun Userspace Tunnel", Type = "Ethernet", Up = true, HasAddress = true },
				new ForeignVpn.Adapter { Name = "ExpressVPN Lightway", Description = "ExpressVPN Lightway Driver", Type = "Ethernet", Up = true, HasAddress = true, RoutesInternet = true } };
			Is("foreign: Detect ignores inactive Tailscale, names routing Tailscale", ForeignVpn.Detect(new[] { new ForeignVpn.Adapter { Name = "Tailscale", Description = "Tailscale Tunnel", Type = "Ethernet", Up = true, HasAddress = true, RoutesInternet = false } }) == null
				&& ForeignVpn.Detect(new[] { new ForeignVpn.Adapter { Name = "Tailscale", Description = "Tailscale Tunnel", Type = "Ethernet", Up = true, HasAddress = true, RoutesInternet = true } }) == "Tailscale");
			Is("foreign: Detect names the foreign VPN, skipping physical + own TUN", ForeignVpn.Detect(ads) == "ExpressVPN Lightway");
			Is("foreign: Detect is null with only physical + own TUN", ForeignVpn.Detect(ads.Take(2)) == null && ForeignVpn.Detect(null) == null);
			// baseline split: the same measurement is the real IP only with no foreign VPN up
			var measured = T("104.28.9.9", "NL", "AMS");
			var blReal = Baseline.Of(measured, null); var blForeign = Baseline.Of(measured, "ExpressVPN Lightway");
			Is("baseline: no foreign VPN -> measured exit is the real IP", blReal.Real == measured && blReal.ForeignExit == null && blReal.ForeignName == null);
			Is("baseline: foreign VPN up -> measured exit is its exit, real IP unknown (never conflated)",
				blForeign.Real == null && blForeign.ForeignExit == measured && blForeign.ForeignName == "ExpressVPN Lightway");
			Is("baseline: failed measurement stays unknown either way", Baseline.Of(null, "Mozilla VPN").Real == null && Baseline.Of(null, "Mozilla VPN").ForeignExit == null && Baseline.Of(null, null).Real == null);
			// judge: exit == foreign baseline = bypass through that VPN, for every foreign-exit path (was: «your real IP» / false pass)
			var raceX = T("185.10.20.30", "DE", "MUC"); var fx = measured;
			Ok("foreign bypass: Psiphon exit = foreign baseline fails (was accepted as not-your-IP)", TunCheck.Judge(TunPath.Psiphon, true, false, raceX, null, fx, 0, 0, fx), false);
			Ok("foreign bypass: ForeignExit exit = foreign baseline fails even with engine counter", TunCheck.Judge(TunPath.ForeignExit, true, false, raceX, null, fx, 3, 7, fx), false);
			Ok("foreign bypass: NAT64 exit = foreign baseline fails even with engine counter", TunCheck.Judge(TunPath.Engine, true, true, raceX, null, fx, 3, 7, fx), false);
			Ok("foreign bypass: Warp exit = foreign baseline (warp=off) fails", TunCheck.Judge(TunPath.Warp, true, false, raceX, null, fx, 0, 0, fx), false);
			Ok("foreign bypass: Tor exit = foreign baseline fails", TunCheck.Judge(TunPath.Tor, true, false, raceX, null, fx, 1, 2, fx), false);
			Is("foreign bypass verdict names the foreign VPN, not the user's real IP",
				(TunCheck.Judge(TunPath.Psiphon, true, false, raceX, null, fx, 0, 0, fx) ?? "").Contains("VPN خارجی"));
			// separation benefit: real IP unknown because a foreign VPN is up, but the exit differs from its baseline + engine proof
			Ok("foreign baseline known + rotated ForeignExit passes (was inconclusive: real IP unknown)",
				TunCheck.Judge(TunPath.ForeignExit, true, false, raceX, null, T("185.10.20.99", "DE", "MUC"), 3, 7, fx), true);
			Ok("foreign baseline known + rotated exit passes even if counter idle (5badc1d)",
				TunCheck.Judge(TunPath.ForeignExit, true, false, raceX, null, T("185.10.20.99", "DE", "MUC"), 7, 7, fx), true);
			Ok("Psiphon exit differing from the foreign baseline passes", TunCheck.Judge(TunPath.Psiphon, true, false, raceX, null, T("185.10.20.99", "DE"), 0, 0, fx), true);
			// own-IP paths: the engine dials through the existing route, so the foreign exit is expected; the counter is the proof
			Ok("Direct (no NAT64) exit = foreign baseline passes with engine proof", TunCheck.Judge(TunPath.Engine, false, false, fx, null, fx, 1, 2, fx), true);
			Ok("Hybrid exit = foreign baseline passes with engine proof", TunCheck.Judge(TunPath.Hybrid, false, false, fx, null, fx, 1, 2, fx), true);
			Ok("Direct exit = foreign baseline but engine idle still fails", TunCheck.Judge(TunPath.Engine, false, false, fx, null, fx, 2, 2, fx), false);
			// the foreign VPN may itself be the WARP app sharing the WARP exit pool: warp=on stays proof on the Warp path
			Ok("Warp exit = foreign baseline with warp=on passes (foreign VPN is the WARP app)",
				TunCheck.Judge(TunPath.Warp, true, false, raceX, null, T("104.28.9.9", "NL", "AMS", "on"), 0, 0, fx), true);
			// Accept carries the foreign baseline through
			var probeFx = new Probe { Target = "https://www.cloudflare.com/cdn-cgi/trace", Answered = true, ViaName = true, Trace = fx };
			Ok("Accept: foreign-baseline exit rejected through the probe path", TunCheck.Accept(TunPath.Psiphon, true, false, raceX, null, probeFx, true, 0, 0, fx), false);
			// wiring: detector before the race, baseline split after the measurement, TunVerify + E203 attribution
			string engFx = Src("src/app/Rah/Engines.cs"), nwFx = Src("src/app/Rah/NetWatch.cs");
			Is("foreign wiring: ConnectAsync detects before the race and warns by name",
				engFx.Contains("string foreignVpn = NetWatch.ForeignVpnName();") && engFx.Contains("VPN خارجی «{foreignVpn}» از قبل فعال است")
				&& engFx.IndexOf("NetWatch.ForeignVpnName()") < engFx.IndexOf("var winner = await RaceAsync"));
			Is("foreign wiring: baseline split (Baseline.Of) feeds Before/ForeignExit separately",
				engFx.Contains("var bl = Baseline.Of(beforeTask.Result, foreignVpn); before = bl.Real; foreignExit = bl.ForeignExit;")
				&& engFx.Contains("Before = before, ForeignExit = foreignExit,"));
			Is("foreign wiring: E203 names the foreign VPN instead of blaming the real IP",
				engFx.Contains("VPN خارجی «{foreignVpn}» پیش از اتصال فعال بود و خروجی پایه از آن سنجیده شد، نه IP واقعی"));
			Is("foreign wiring: NetWatch enumerates adapters through ForeignVpn and never picks a foreign VPN as the uplink",
				nwFx.Contains("internal static string ForeignVpnName()") && nwFx.Contains("ForeignVpn.Detect(NetworkInterface.GetAllNetworkInterfaces()")
				&& nwFx.Contains("!ForeignVpn.HasMarker(n.Name, n.Description)") && nwFx.Contains("RoutesInternet = RoutesInternet(n, ifs)") && nwFx.Contains("InternetRouteIfIndexes()"));
		}

		var user = T("5.120.10.20", "IR", "IKA");             // IP واقعی کاربر ایرانی
		var race = T("185.10.20.30", "DE");                     // آزمون مسابقه از دروازهٔ NAT64 (level66)
		var gwOther = T("185.10.20.31", "DE");                  // همان دروازه، IPv4 دیگری از استخر خروجی
		var gwSwitched = T("46.4.10.11", "FI", "HEL");          // موتور به دروازهٔ بعدی رفت
		var e = TunPath.Engine;

		Console.WriteLine("── Judge: NAT64 (اتصال مستقیم) ──");
		Ok("nat64 same IP as race", TunCheck.Judge(e, true, true, race, user, race, 10, 12), true);
		Ok("nat64 other IPv4 of the gateway pool (the 0.11.0 test-build E203)", TunCheck.Judge(e, true, true, race, user, gwOther, 10, 12), true);
		Ok("nat64 engine switched gateway", TunCheck.Judge(e, true, true, race, user, gwSwitched, 10, 11), true);
		Ok("nat64 real IP unknown (pre-tunnel trace failed)", TunCheck.Judge(e, true, true, race, null, gwOther, 0, 3), true);
		Ok("nat64 no answer through the tun", TunCheck.Judge(e, true, true, race, user, null, 10, 10), false);
		Ok("nat64 leak: Iranian exit", TunCheck.Judge(e, true, true, race, user, user, 10, 12), false);
		Ok("nat64 leak: user's own IPv6", TunCheck.Judge(e, true, true, race, user, T("2a01:5ec0:1000::1", "DE"), 10, 12), false);
		Ok("nat64 leak: exit = real IP (non-IR geo)", TunCheck.Judge(e, true, true, race, T("91.1.2.3", "TR"), T("91.1.2.3", "TR"), 10, 12), false);
		Ok("nat64 engine got no connection (traffic bypassed the tun)", TunCheck.Judge(e, true, true, race, user, gwOther, 10, 10), false);
		Ok("nat64 engine stats unreadable", TunCheck.Judge(e, true, true, race, user, gwOther, -1, -1), false);
		Ok("nat64 another VPN in front (foreign exit, engine idle)", TunCheck.Judge(e, true, true, race, user, T("104.28.1.1", "NL"), 10, 10), false);
		Console.WriteLine("── Judge: اتصال مستقیم بدون NAT64 (خروج از IP خود کاربر، طراحی روش) ──");
		Ok("engine direct same IP", TunCheck.Judge(e, false, false, user, user, user, 1, 2), true);
		Ok("engine direct CGNAT: another IP of the user's own pool (Pass 5)", TunCheck.Judge(e, false, false, user, user, gwOther, 1, 2), true);
		Ok("engine direct exit = user's real Iranian IP, candidate marked foreign (Pass 5)", TunCheck.Judge(e, true, false, user, user, user, 1, 2), true);
		Ok("engine direct: engine idle → still fails", TunCheck.Judge(e, true, false, user, user, user, 2, 2), false);
		Ok("engine direct: no answer → still fails", TunCheck.Judge(e, true, false, user, user, null, 1, 2), false);
		Console.WriteLine("── Judge: Psiphon و WARP ──");
		Ok("psiphon new server", TunCheck.Judge(TunPath.Psiphon, true, false, T("1.2.3.4", "NL"), user, T("5.6.7.8", "DE"), 0, 0), true);
		Ok("psiphon new server, real IP unknown (Pass 5)", TunCheck.Judge(TunPath.Psiphon, true, false, T("1.2.3.4", "NL"), null, T("5.6.7.8", "DE"), 0, 0), true);
		Ok("psiphon real IP unknown, Iranian exit → fails", TunCheck.Judge(TunPath.Psiphon, true, false, T("1.2.3.4", "NL"), null, user, 0, 0), false);
		Ok("psiphon exit = real IP", TunCheck.Judge(TunPath.Psiphon, true, false, T("1.2.3.4", "NL"), T("9.9.9.1", "TR"), T("9.9.9.1", "TR"), 0, 0), false);
		Ok("psiphon Iranian exit", TunCheck.Judge(TunPath.Psiphon, true, false, T("1.2.3.4", "NL"), user, user, 0, 0), false);
		Ok("warp exit", TunCheck.Judge(TunPath.Warp, false, false, T("1.2.3.4", "IR"), user, T("104.28.0.9", "IR", "IKA", "on"), 0, 0), true);
		Ok("warp no warp, other IP", TunCheck.Judge(TunPath.Warp, false, false, T("1.2.3.4", "IR"), user, user, 0, 0), false);
		Ok("trace parse needs ip=", Trace.Parse("<html>blocked</html>") == null ? null : "parsed", true);
		Is("every rejection names its criterion", new[] {
			TunCheck.Judge(e, true, true, race, user, null, 1, 2), TunCheck.Judge(e, true, true, race, user, user, 1, 2), TunCheck.Judge(e, true, true, race, user, gwOther, 2, 2),
			TunCheck.Accept(e, true, true, race, user, new Probe { Answered = true, ViaName = false, Trace = gwOther }, false, 1, 2) }
			.All(w => w != null && w.StartsWith("معیار")));

		Console.WriteLine("── Accept: جواب از هر مقصد ──");
		var p204 = new Probe { Target = "http://www.gstatic.com/generate_204", Answered = true, ViaName = true };
		Ok("engine: 204 + engine relayed → pass", TunCheck.Accept(e, true, true, race, user, p204, true, 3, 5), true);
		Ok("engine: 204 but engine idle → fail", TunCheck.Accept(e, true, true, race, user, p204, true, 3, 3), false);
		Ok("psiphon: 204 alone (exit unknown) → keep waiting", TunCheck.Accept(TunPath.Psiphon, true, false, race, user, p204, true, 0, 0), false);
		var pIp = new Probe { Target = "http://1.1.1.1/cdn-cgi/trace", Answered = true, ViaName = false, Trace = gwOther };
		Ok("IP-literal trace, DNS never answered → fail (DNS broken = browsing broken)", TunCheck.Accept(e, true, true, race, user, pIp, false, 3, 5), false);
		Ok("IP-literal trace, DNS answered → pass", TunCheck.Accept(e, true, true, race, user, pIp, true, 3, 5), true);

		Console.WriteLine("── Legacy (bc1021d) reproductions of the Judge bugs: must FAIL with the old code ──");
		Is("REPRO old code rejects Psiphon new server when the real IP is unknown", LegacyJudge(TunPath.Psiphon, true, false, T("1.2.3.4", "NL"), null, T("5.6.7.8", "DE"), 0, 0) != null);
		Is("REPRO old code rejects Direct (no NAT64) exiting from the user's Iranian IP", LegacyJudge(e, true, false, user, user, user, 1, 2) != null);
		Is("REPRO old code rejects Direct (no NAT64) on a CGNAT pool IP", LegacyJudge(e, false, false, user, user, gwOther, 1, 2) != null);
		Is("REPRO old code rejects a working NAT64 tunnel when the first stats read failed (-1 for the whole window)", LegacyJudge(e, true, true, race, user, gwOther, -1, 7) != null);

		Console.WriteLine("── TunVerify against simulated targets (local servers) ──");
		var eng = new Engine { FailFirst = 1 };
		int blackhole = Serve(() => null, 200, eng.Hit);
		int traceGw = Serve(() => TraceBody(gwOther), 200, eng.Hit);
		int ok204 = Serve(() => "", 204, eng.Hit);
		string nameBlack = $"http://localhost:{blackhole}/cdn-cgi/trace", ipTrace = $"http://127.0.0.1:{traceGw}/cdn-cgi/trace", name204 = $"http://localhost:{ok204}/generate_204";
		TunVerify V(string[] targets, Engine en, bool dns = true, TunPath path = TunPath.Engine, bool nat64 = true, Trace before = null, Trace rc = null, int window = 6000) => new TunVerify
		{
			Path = path, Foreign = true, Nat64 = nat64, Race = rc ?? race, Before = before ?? user,
			Conns = en == null ? null : (_ => Task.FromResult(en.Read())), Dns = _ => Task.FromResult(dns),
			Targets = targets, WindowMs = window, TryMs = 1500, GapMs = 200,
		};

		// The user's log (bc1021d), attempt 1: direct-nat64 won (level66-de), tunnel works, cloudflare-by-name hangs under desync,
		// first stats read times out → E203 "exit ?/?" after the window. Old loop: fails. New verifier: passes.
		var legacy1 = await LegacyVerify(nameBlack, e, true, true, race, user, () => new Engine { FailFirst = 1 }.Read(), 4000, 1500);
		Is("REPRO user log #1 (cloudflare by name stuck, stats busy): old loop → E203", legacy1 != null, legacy1 ?? "passed?!");
		var r1 = await Run(V(new[] { nameBlack, ipTrace, name204 }, eng));
		Is("user log #1 path: new verifier accepts the working tunnel", r1.got != null, $"{r1.v.Why ?? "pass"} | {r1.v.Summary()} | {r1.ms} ms");

		// Attempt 2: exit DE/FRA answered through the tun, but the baseline stats read failed once → old code kept oc0=-1 → E203 with DE/FRA.
		var eng2 = new Engine { FailFirst = 1 };
		int traceGw2 = Serve(() => TraceBody(gwOther), 200, eng2.Hit);
		string nameTrace2 = $"http://localhost:{traceGw2}/cdn-cgi/trace";
		var legacy2 = await LegacyVerify(nameTrace2, e, true, true, race, user, eng2.Read, 4000, 1500);
		Is("REPRO user log #2 (exit DE/FRA answered, first stats read failed): old loop → E203", legacy2 != null, legacy2 ?? "passed?!");
		var eng2b = new Engine { FailFirst = 1 };
		int traceGw2b = Serve(() => TraceBody(gwOther), 200, eng2b.Hit);
		var r2 = await Run(V(new[] { $"http://localhost:{traceGw2b}/cdn-cgi/trace" }, eng2b));
		Is("user log #2 path: new verifier re-reads the baseline and accepts", r2.got != null && r2.got.Loc == "DE", $"{r2.v.Why ?? "pass"} | {r2.v.Summary()}");

		// Only the 204 target answers (both traces stuck), engine relays → accepted for the Engine path; exit shown = race trace.
		var eng3 = new Engine();
		int ok204b = Serve(() => "", 204, eng3.Hit);
		var r3 = await Run(V(new[] { nameBlack, $"http://127.0.0.1:{blackhole}/cdn-cgi/trace", $"http://localhost:{ok204b}/generate_204" }, eng3));
		Is("only generate_204 answers, engine relays → pass (Engine path)", r3.got != null, $"{r3.v.Why ?? "pass"} | {r3.v.Summary()}");

		// IP-literal trace answers first (DNS not yet proven), then generate_204 by name answers, cloudflare-by-name is stuck:
		// accepted as soon as the 204 proves DNS — not after the stuck target's timeout (seen on the Windows TUN test).
		var eng3b = new Engine();
		int traceFast = Serve(() => TraceBody(gwOther), 200, eng3b.Hit);
		int ok204Slow = Serve(() => { Thread.Sleep(300); return ""; }, 204, eng3b.Hit);
		var v3b = V(new[] { nameBlack, $"http://127.0.0.1:{traceFast}/cdn-cgi/trace", $"http://localhost:{ok204Slow}/generate_204" }, eng3b, dns: false);
		v3b.TryMs = 4000;
		var r3b = await Run(v3b);
		Is("IP trace waits for DNS proof, then accepted without waiting for the stuck target", r3b.got != null && r3b.got.Loc == "DE" && r3b.ms < 2500, $"{r3b.v.Why ?? "pass"} | {r3b.ms} ms | {r3b.v.Summary()}");

		// 0.13.0 owner (field log: TUN up 18:10:42, «connected» 13 s later): the first round right after TUN up stalls (every target hangs
		// until its timeout), the next requests answer at once. Overlapping waves: accepted ~1 wave later, not after the stalled round's TryMs.
		{
			var engW = new Engine(); int hitsW = 0;
			int stallFirst = Serve(() => Interlocked.Increment(ref hitsW) <= 1 ? null : TraceBody(gwOther), 200, engW.Hit);
			var vw = V(new[] { $"http://localhost:{stallFirst}/cdn-cgi/trace" }, engW, window: 12000);
			vw.TryMs = 6000;
			var rw = await Run(vw);
			Is("0.13.0: stalled first round → next wave answers, accepted < 3 s (not after the 6 s probe timeout)", rw.got != null && rw.got.Loc == "DE" && rw.ms < 3000, $"{rw.v.Why ?? "pass"} | {rw.ms} ms | {rw.v.Summary()}");
			Is("0.13.0: each probe keeps its own timeout (TryMs is not shortened by the waves)", vw.TryMs == 6000 && new TunVerify().TryMs == 10000 && new TunVerify().WindowMs == 40000);
			Is("0.13.0: waves overlap (a new wave every second, ≤ 4 in flight)", new TunVerify().WaveMs == 1000 && new TunVerify().MaxWaves >= 2);
		}

		// Dead tunnel: nothing answers → rejected, with criterion and per-target errors, within window + one try.
		int closed = ClosedPort();
		var r4 = await Run(V(new[] { nameBlack, $"http://127.0.0.1:{closed}/cdn-cgi/trace", $"http://localhost:{closed}/generate_204" }, new Engine(), window: 4000));
		Is("dead tunnel (no answers) → rejected", r4.got == null && r4.v.Why.StartsWith(TunCheck.CritAnswer), $"{r4.v.Why} | {r4.v.Summary()}");
		Is("dead tunnel verdict within window + one try", r4.ms < 4000 + 1500 + 1500, $"{r4.ms} ms");
		Is("dead tunnel summary names each target's error", r4.v.LastError.Count >= 2, r4.v.Summary());

		// Traffic bypassing the tun: answers arrive but the engine relays nothing → rejected (criterion: engine counter).
		var frozen = new Engine { Frozen = true, Conns = 5 };
		var r5 = await Run(V(new[] { ipTrace, name204 }, frozen, window: 3000));
		Is("answers but engine idle (bypass) → rejected", r5.got == null && r5.v.Why.StartsWith(TunCheck.CritEngine), r5.v.Why);

		// Partial leak: trace says Iran while 204 answers and the engine counter rises → rejected (204 cannot override a leak).
		var eng6 = new Engine();
		int traceIr = Serve(() => TraceBody(user), 200, eng6.Hit);
		int ok204c = Serve(() => "", 204, eng6.Hit);
		var r6 = await Run(V(new[] { $"http://localhost:{traceIr}/cdn-cgi/trace", $"http://localhost:{ok204c}/generate_204" }, eng6, window: 3000));
		Is("Iranian exit + 204 + engine relays → rejected (leak wins)", r6.got == null && r6.v.Why.StartsWith(TunCheck.CritExit), r6.v.Why);

		// DNS broken through the tunnel: only the IP-literal trace answers → rejected (criterion: DNS).
		var eng7 = new Engine();
		int traceGw7 = Serve(() => TraceBody(gwOther), 200, eng7.Hit);
		var r7 = await Run(V(new[] { nameBlack, $"http://127.0.0.1:{traceGw7}/cdn-cgi/trace" }, eng7, dns: false, window: 3000));
		Is("DNS through the tunnel broken (IP target only) → rejected", r7.got == null && r7.v.Why.StartsWith(TunCheck.CritDns), r7.v.Why);

		// direct-psiphon: Psiphon switched server and the pre-tunnel real-IP lookup failed → accepted (was E203).
		int tracePs = Serve(() => TraceBody(T("5.6.7.8", "DE")), 200);
		var vps = V(new[] { $"http://localhost:{tracePs}/cdn-cgi/trace" }, null, path: TunPath.Psiphon, nat64: false, rc: T("1.2.3.4", "NL"));
		vps.Before = null;
		var r8 = await Run(vps);
		Is("direct-psiphon: new Psiphon server, real IP unknown → pass", r8.got != null, r8.v.Why ?? "pass");

		// Old proxy-dependent probe: a dead system proxy cannot affect the new probe (UseProxy=false). Simulated with HTTP_PROXY,
		// which the .NET default proxy honours on net8; the Windows WinINet case is the CI TUN test (tools/tunverify, net48).
		Environment.SetEnvironmentVariable("HTTP_PROXY", $"http://127.0.0.1:{closed}");
		var legacyProxy = await LegacyDefaultClient($"http://127.0.0.1:{traceGw}/cdn-cgi/trace");
		var newProxy = await TunProbe.OneAsync($"http://127.0.0.1:{traceGw}/cdn-cgi/trace", true, 3000, CancellationToken.None);
		Environment.SetEnvironmentVariable("HTTP_PROXY", null);
		Is("REPRO dead system proxy: old probe (default HttpClient) gets no answer", legacyProxy == null);
		Is("dead system proxy: new probe ignores it and answers", newProxy.Answered, newProxy.Error ?? "");

		Console.WriteLine("── v0.12.0 حالت ترکیبی (TunPath.Hybrid): مستقیم ‖ WARP برای هر سرویس + مسیر گوگل ──");
		var h = TunPath.Hybrid;
		var warpExit = T("104.28.0.9", "IR", "IKA", "on");
		Ok("hybrid: exit = user's own Iranian IP (Direct won cloudflare.com) + engine relayed → pass", TunCheck.Judge(h, false, false, user, user, user, 3, 5), true);
		Ok("hybrid: exit = WARP IP (WARP won) → pass", TunCheck.Judge(h, false, false, user, user, warpExit, 3, 5), true);
		Ok("hybrid: exit differs from the engine's own check (other route this time) → pass", TunCheck.Judge(h, false, false, warpExit, user, user, 3, 4), true);
		Ok("hybrid marked foreign, Iranian exit → still pass (hybrid unblocks, it does not change the country)", TunCheck.Judge(h, true, false, user, user, user, 3, 4), true);
		Ok("hybrid: engine idle (traffic bypassed the tun) → fail", TunCheck.Judge(h, false, false, user, user, user, 5, 5), false);
		Ok("hybrid: engine stats unreadable → fail", TunCheck.Judge(h, false, false, user, user, user, -1, -1), false);
		Ok("hybrid: no answer → fail", TunCheck.Judge(h, false, false, user, user, null, 3, 5), false);
		Ok("hybrid: generate_204 only (Google route) + engine relayed → pass", TunCheck.Accept(h, false, false, user, user, p204, true, 3, 5), true);
		Ok("hybrid: generate_204 only, engine idle → fail", TunCheck.Accept(h, false, false, user, user, p204, true, 5, 5), false);
		Ok("hybrid: IP-literal trace, DNS never answered → fail", TunCheck.Accept(h, false, false, user, user, new Probe { Answered = true, ViaName = false, Trace = user }, false, 3, 5), false);
		// REPRO: judged like the paths that existed before (WARP engines are running, or a Direct engine marked foreign),
		// a working hybrid tunnel whose check went out through Direct gets a false E203
		Is("REPRO hybrid judged as a WARP tunnel: Direct exit (user's IP, warp=off) → false E203", TunCheck.Judge(TunPath.Warp, false, false, warpExit, user, user, 3, 5) != null);
		Is("REPRO hybrid judged as a WARP tunnel: generate_204 via the Google route never accepted", TunCheck.Accept(TunPath.Warp, false, false, warpExit, user, p204, true, 3, 5) != null);
		Is("REPRO hybrid judged as Engine+NAT64 (foreign): Iranian Direct exit → false E203", TunCheck.Judge(e, true, true, warpExit, user, user, 3, 5) != null);
		var engH = new Engine();
		int traceUser = Serve(() => TraceBody(user), 200, engH.Hit);
		var vh = V(new[] { $"http://localhost:{traceUser}/cdn-cgi/trace", nameBlack }, engH, path: h, nat64: false, rc: warpExit);
		vh.Foreign = false;
		var rh = await Run(vh);
		Is("hybrid TunVerify: Direct exit from the user's IP, engine relays → accepted", rh.got != null && rh.got.Ip == user.Ip, $"{rh.v.Why ?? "pass"} | {rh.v.Summary()}");
		var engH2 = new Engine();
		int ok204h = Serve(() => "", 204, engH2.Hit);
		var vh2 = V(new[] { nameBlack, $"http://localhost:{ok204h}/generate_204" }, engH2, path: h, nat64: false, rc: warpExit);
		vh2.Foreign = false;
		var rh2 = await Run(vh2);
		Is("hybrid TunVerify: only the Google-route 204 answers (traces stuck), engine relays → accepted", rh2.got != null, $"{rh2.v.Why ?? "pass"} | {rh2.v.Summary()}");
		var vh3 = V(new[] { $"http://localhost:{traceUser}/cdn-cgi/trace" }, new Engine { Frozen = true, Conns = 9 }, path: h, nat64: false, rc: warpExit, window: 3000);
		vh3.Foreign = false;
		var rh3 = await Run(vh3);
		Is("hybrid TunVerify: answers but engine idle (bypass) → rejected", rh3.got == null && rh3.v.Why.StartsWith(TunCheck.CritEngine), rh3.v.Why ?? "pass?!");
		var vhOld = V(new[] { $"http://localhost:{traceUser}/cdn-cgi/trace" }, new Engine(), path: TunPath.Warp, nat64: false, rc: warpExit, window: 3000);
		vhOld.Foreign = false;
		var rhOld = await Run(vhOld);
		Is("REPRO hybrid TunVerify judged as WARP: same working tunnel → false E203", rhOld.got == null, rhOld.v.Why ?? "passed?!");

		Console.WriteLine("── RepairPolicy: automatic NIC restart after disconnect / failed connect ──");
		Is("REPRO old code restarts the physical adapter after one failed probe with nothing left over", LegacyRestartAdapter(false));
		Is("auto, probe failed, nothing left over → no adapter restart", !RepairPolicy.RestartPhysicalAdapter(false, false, false));
		Is("auto, probe failed, tunnel leftovers remain → deep repair", RepairPolicy.RestartPhysicalAdapter(false, true, false));
		Is("manual repair button, probe failed → deep repair", RepairPolicy.RestartPhysicalAdapter(false, false, true));
		Is("probe ok → nothing", !RepairPolicy.RestartPhysicalAdapter(true, true, true));
		Is("auto repair probes several times", RepairPolicy.AutoProbes >= 3);

		Console.WriteLine("── v0.11.1: manual routes (port of Android 2ad889b) ──");
		{
			string N(List<PlanItem> l) => string.Join(",", l.Select(x => x.Name));
			// REPRO: Windows 0.11.0 MASQUE mode only tried IPv4 WARP gateways (masque, masque-h3); on the phone that never connected
			var legacyMasque = new List<PlanItem> { new("masque", "--masque --h2", 10812), new("masque-h3", "--masque", 10818) };
			bool Races(List<PlanItem> l) => l.Any(x => x.Name.StartsWith("masque-nat64-")) && l.Any(x => x.Reverse);
			Is("REPRO legacy MASQUE plan has no NAT64/Psiphon route (bug reproduced)", !Races(legacyMasque));
			var ma = RoutePlan.Warp(false, "auto", null, true, true);
			Is("MASQUE auto races IPv4 + NAT64 + WARP over Psiphon", Races(ma) && ma.Any(x => x.Name == "masque") && ma.Any(x => x.Name == "masque-h3"), N(ma));
			Is("MASQUE auto without IPv6 has no NAT64", !RoutePlan.Warp(false, "auto", null, false, true).Any(x => x.Name.Contains("nat64")));
			Is("WireGuard auto includes WARP over Psiphon", RoutePlan.Warp(true, "auto", null, false, true).Any(x => x.Name == "warp-via-psiphon"));
			Is("WireGuard direct = wg only", N(RoutePlan.Warp(true, "direct", null, true, true)) == "wg");
			Is("MASQUE direct = masque,masque-h3", N(RoutePlan.Warp(false, "direct", null, true, true)) == "masque,masque-h3");
			var wn = RoutePlan.Warp(true, "nat64", null, false, true);
			Is("explicit NAT64 runs even without IPv6", N(wn) == "wg-nat64-de,wg-nat64-fi,wg-nat64-uk", N(wn));
			Is("MASQUE NAT64 peers are IPv6 :443", RoutePlan.Warp(false, "nat64", null, false, true).Where(x => x.Fallback == null).All(x => x.Args.StartsWith("--masque --h2 --peer [") && x.Args.EndsWith(":443")));
			var wp = RoutePlan.Warp(true, "psiphon", "DE", false, true);
			Is("WireGuard over Psiphon = MASQUE h2 reverse with country", wp.Count == 1 && wp[0].Args == "--masque --h2 --psiphon-reverse" && wp[0].Region == "DE" && wp[0].Reverse, N(wp));
			Is("auto ignores country (picker only shown for Psiphon)", RoutePlan.Warp(true, "auto", "DE", false, true).Single(x => x.Reverse).Region == null);
			Is("no Psiphon binary → no reverse route", !RoutePlan.Warp(false, "psiphon", null, true, false).Any());
			Is("hybrid WARP auto (no IPv6) = wg + masque", N(RoutePlan.HybridWarps("auto", null, false, true)) == "hybrid-wg,hybrid-masque");
			Is("hybrid WARP auto (IPv6) adds wg over NAT64", N(RoutePlan.HybridWarps("auto", null, true, true)) == "hybrid-wg,hybrid-masque,hybrid-wg-nat64-fi");
			Is("hybrid WARP direct never adds NAT64", N(RoutePlan.HybridWarps("direct", null, true, true)) == "hybrid-wg,hybrid-masque");
			// REPRO (لاگ ایران): WARP روی NAT64 در حالت ترکیبی فقط wg-de + MASQUE-NAT64 بود و هرگز گرم نشد؛ حالا WireGuard روی هر سه دروازه
			var hn = RoutePlan.HybridWarps("nat64", null, false, true);
			Is("REPRO hybrid WARP NAT64 = WireGuard over all three gateways (no MASQUE-over-NAT64)", N(hn) == "hybrid-wg-nat64-de,hybrid-wg-nat64-fi,hybrid-wg-nat64-uk" && hn.All(x => x.Args.StartsWith("--wg --peer [")), N(hn));
			Is("REPRO hybrid Psiphon reuses the warm Psiphon folder", RoutePlan.PsiphonDirKey("hybrid-warp-via-psiphon") == "warp-via-psiphon" && RoutePlan.PsiphonDirKey("hybrid-up-psiphon") == "psiphon" && RoutePlan.PsiphonDirKey("wg-psiphon") == "wg-psiphon");
			const string uni = "https://github.com/godplayerat-debug/RahVPN/releases/download/windows-v0.11.0/RahVPN-0.11.0-Windows.zip";
			Is("REPRO download button: universal zip → arm64 asset on ARM64", ArchUrl.For(uni, "arm64") == "https://github.com/godplayerat-debug/RahVPN/releases/download/windows-v0.11.0/RahVPN-0.11.0-Windows-arm64.zip");
			Is("download button: universal zip → x64 asset on x64", ArchUrl.For(uni, "x64").EndsWith("/RahVPN-0.11.0-Windows-x64.zip"));
			Is("download button: {arch} placeholder", ArchUrl.For("https://x/RahVPN-{arch}.zip", "arm64") == "https://x/RahVPN-arm64.zip");
			Is("download button: other links untouched", ArchUrl.For("https://t.me/rahvpnconnect", "arm64") == "https://t.me/rahvpnconnect" && ArchUrl.For(uni.Replace(".zip", "-x64.zip"), "arm64").EndsWith("-x64.zip"));
			Is("hybrid WARP NAT64 ports distinct", hn.Select(x => x.Port).Distinct().Count() == 3);
			// REPRO (گزارش کاربر): اتصال مستقیم هیچ شاخهٔ مستقیمِ واقعی (بدون سرور) نداشت
			Is("REPRO Direct auto races serverless + NAT64 + Psiphon", string.Join(",", RoutePlan.RahBranches("race", false, true, true)) == "pure,nat64,psiphon");
			Is("Direct 'direct' = serverless only", string.Join(",", RoutePlan.RahBranches("direct", false, true, true)) == "pure");
			Is("Direct auto without IPv6 = serverless + Psiphon", string.Join(",", RoutePlan.RahBranches("race", false, false, true)) == "pure,psiphon");
			Is("Direct NAT64 / Psiphon only", string.Join(",", RoutePlan.RahBranches("nat64", false, true, true)) == "nat64" && string.Join(",", RoutePlan.RahBranches("psiphon", false, true, true)) == "psiphon");
			Is("global Auto mode keeps nat64 + psiphon only", string.Join(",", RoutePlan.RahBranches("direct", true, true, true)) == "nat64,psiphon");
			var hp = RoutePlan.HybridWarps("psiphon", "NL", false, true);
			Is("hybrid WARP over Psiphon", hp.Count == 1 && hp[0].Reverse && hp[0].Region == "NL" && hp[0].Port == 10864);
			Is("hybrid WARP ports distinct", RoutePlan.HybridWarps("auto", null, true, true).Select(x => x.Port).Distinct().Count() == 3);
			// «مستقیم» واقعاً بی‌سرور: خودکار و مستقیم هیچ بالادستی ندارند
			Is("hybrid direct auto/direct = serverless (no upstream)", RoutePlan.HybridUpstream("auto", null, true) == null && RoutePlan.HybridUpstream("direct", null, true) == null);
			Is("hybrid direct over NAT64 (ByeDPI strategy, no Outline -tls/-dns)", RoutePlan.HybridUpstream("nat64", null, true)?.Name == "hybrid-up-nat64" && RoutePlan.HybridUpstream("nat64", null, true)?.Args == "-direct-strategy auto");
			var hu = RoutePlan.HybridUpstream("psiphon", "SE", true);
			Is("hybrid direct over Psiphon", hu?.Args == "--psiphon-only" && hu.Region == "SE");
			Is("WarpDiag: no data", RoutePlan.WarpDiag(new[] { "[+] identity ready", "[+] socks5 server listening on 127.0.0.1:10812" })?.Code == "E122");
			Is("WarpDiag: blocked", RoutePlan.WarpDiag(new[] { "[+] identity ready", "[-] tunnel startup timed out" })?.Code == "E121");
			Is("WarpDiag: no gateway", RoutePlan.WarpDiag(new[] { "[+] loaded existing identity", "[*] scan mode=turbo 0/200" })?.Code == "E120");
			Is("WarpDiag: register", RoutePlan.WarpDiag(new[] { "[*] registering device", "[-] error: timeout" })?.Code == "E119");
			Is("WarpDiag: unknown", RoutePlan.WarpDiag(new[] { "hello" }) == null);
			var d120 = RoutePlan.WarpDiag(new[] { "[+] loaded existing identity", "[*] scan mode=turbo 0/200" }, "masque", true, true, "ExpressVPN");
			Is("WarpDiag E120 detail: method/warpscout/dropped/foreign flags", d120?.Code == "E120" && d120.Value.Detail.Contains("method=masque") && d120.Value.Detail.Contains("warpscout=yes") && d120.Value.Detail.Contains("dropped=yes") && d120.Value.Detail.Contains("foreign-vpn=ExpressVPN") && d120.Value.Detail.Contains("scan mode=turbo"));
			var dTrunc = RoutePlan.WarpDiag(Enumerable.Repeat("[+] loaded existing identity", 80).ToArray(), "wg");
			Is("WarpDiag E120 detail: truncated log marked, defaults honest", dTrunc.Value.Detail.Contains("truncated=yes") && dTrunc.Value.Detail.Contains("warpscout=no") && dTrunc.Value.Detail.Contains("foreign-vpn=none"));
			// axis6: identity with no scan line (fixed --peer NAT64 / quick-reconnect) is still E120, but must not claim a scan ran
			var dNoScan = RoutePlan.WarpDiag(new[] { "[+] identity ready" }, "wg-nat64-fi");
			Is("WarpDiag E120 identity-only: scan-line=missing, no invented scan", dNoScan?.Code == "E120" && dNoScan.Value.Detail.Contains("scan-line=missing") && !dNoScan.Value.Detail.Contains("scan mode="));
		}

		Console.WriteLine("── DropDiag: E301 diagnosis verdict ──");
		Is("modem gateway silent → Wi-Fi", DropDiag.Verdict(true, false, false, true) == DropDiag.WiFi);
		Is("no physical uplink → Wi-Fi", DropDiag.Verdict(false, null, null, true) == DropDiag.WiFi);
		Is("gateway ok, domestic down → ISP line", DropDiag.Verdict(true, true, false, true) == DropDiag.Isp);
		Is("domestic ok, engine port closed → app engine", DropDiag.Verdict(true, true, true, false) == DropDiag.Engine);
		Is("all local ok → foreign route", DropDiag.Verdict(true, true, true, true) == DropDiag.Route);
		Is("unknown when nothing measured", DropDiag.Verdict(true, null, null, null) == DropDiag.Unknown);
		// 0.11.9 (E301 میدانی ۲۰۲۶-۱۲-۱۹): داوری از خط لاگ عیب‌یابی به LinkHealth می‌رسد (Route → مسابقهٔ تازه بدون ترمیم بی‌فایده)
		{
			string field = "عیب‌یابی E301: کارت Wi-Fi Up، دروازهٔ مودم 2 ms، اینترنت داخلی بیرون از تونل 43 ms، موتور روش 0 ms → " + DropDiag.Explain(DropDiag.Route);
			Is("REPRO field E301 line (Wi-Fi up, gateway 2 ms, domestic 43 ms, engine 0 ms) → verdict Route", DropDiag.VerdictOf(field) == DropDiag.Route);
			Is("every verdict survives the log line round trip", new[] { DropDiag.WiFi, DropDiag.Isp, DropDiag.Engine, DropDiag.Route }.All(v => DropDiag.VerdictOf("عیب‌یابی E301: … → " + DropDiag.Explain(v)) == v));
			Is("abandoned/failed/unknown diagnosis → Unknown (never Route)", DropDiag.VerdictOf("عیب‌یابی E301: بیش از 6 ثانیه طول کشید و رها شد") == DropDiag.Unknown && DropDiag.VerdictOf("عیب‌یابی E301 انجام نشد: X") == DropDiag.Unknown
				&& DropDiag.VerdictOf(null) == DropDiag.Unknown && DropDiag.VerdictOf("… → " + DropDiag.Explain(DropDiag.Unknown)) == DropDiag.Unknown);
		}

		Console.WriteLine("── 0.11.6 fix: E301 domestic probe really leaves the tunnel (field 2026-12-18) ──");
		{
			// REPRO: 0.11.3/0.11.6 probed TCP port 53 (178.22.122.100:53, 185.51.200.2:53). sing-box strict_route blocks DNS (port 53)
			// outside the TUN with WFP: measured on the user's PC with 0.11.3 up — bound to the Wi-Fi IP, :53 timed out, :443 connected in 30–80 ms.
			Is("REPRO domestic targets never use port 53 (blocked outside the TUN by strict_route)", DropDiag.DomesticTargets.Length >= 3 && DropDiag.DomesticTargets.All(t => t.Port != 53), string.Join(",", DropDiag.DomesticTargets.Select(t => t.Ip + ":" + t.Port)));
			Is("domestic timeout tolerates a loaded link (≥3 s) and fits the diagnosis cap", DropDiag.DomesticTimeoutMs >= 3000 && DropDiag.DomesticTimeoutMs < DropDiag.CapMs);
			Is("one target answers → domestic internet OK", DropDiag.Domestic(new[] { DropDiag.Outcome.Timeout, DropDiag.Outcome.Ok, DropDiag.Outcome.Timeout }) == true);
			Is("REPRO a RST (refused) proves the line works (0.11.3: any exception = dead)", DropDiag.Domestic(new[] { DropDiag.Outcome.Refused, DropDiag.Outcome.Timeout }) == true);
			Is("all measured targets silent → domestic down", DropDiag.Domestic(new[] { DropDiag.Outcome.Timeout, DropDiag.Outcome.Unreachable }) == false);
			Is("only local errors (bind/permission) → unknown, not «ISP down»", DropDiag.Domestic(new[] { DropDiag.Outcome.LocalError, DropDiag.Outcome.LocalError }) == null && DropDiag.Domestic(new DropDiag.Outcome[0]) == null);
			Is("unknown domestic + gateway ok + engine ok → not blamed on the ISP", DropDiag.Verdict(true, true, DropDiag.Domestic(new[] { DropDiag.Outcome.LocalError }), true) != DropDiag.Isp);
			Is("socket errors classified (refused/reset = reachable; unreachable; access denied = local)", DropDiag.Classify(SocketError.ConnectionRefused) == DropDiag.Outcome.Refused && DropDiag.Classify(SocketError.ConnectionReset) == DropDiag.Outcome.Refused
				&& DropDiag.Classify(SocketError.NetworkUnreachable) == DropDiag.Outcome.Unreachable && DropDiag.Classify(SocketError.TimedOut) == DropDiag.Outcome.Timeout && DropDiag.Classify(SocketError.AccessDenied) == DropDiag.Outcome.LocalError && DropDiag.Classify(null) == DropDiag.Outcome.LocalError);
			string dd = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/DropDiag.cs"));
			Is("probe pins the physical interface (bind to its IP + IP_UNICAST_IF)", dd.Contains("(SocketOptionName)31, IPAddress.HostToNetworkOrder(ifIndex)") && dd.Contains("s.Bind(new IPEndPoint(bindLocal, 0));") && dd.Contains("TcpOutcomeAsync(new IPEndPoint(IPAddress.Parse(t.Ip), t.Port), local, ifIndex, DomesticTimeoutMs)"));
		}

		Console.WriteLine("── 0.11.6 exit-prefs: «Direct» mode exit options restored (user request 2026-12-19) ──");
		{
			// 0.11.6 (07d1fd2) cut Direct mode to direct-pure only; the user asked for the old options back with honest labels and
			// default «خودکار» (serverless + NAT64 + Psiphon raced, foreign exit preferred by RaceJudge.PrefersForeign).
			Is("Direct mode «خودکار» (race) runs serverless + NAT64 + Psiphon", string.Join(",", RoutePlan.RahBranches("race", false, true, true)) == "pure,nat64,psiphon", string.Join(",", RoutePlan.RahBranches("race", false, true, true)));
			Is("Direct mode «مستقیم (بدون سرور)» runs only the serverless branch", RoutePlan.RahBranches("direct", false, true, true).SequenceEqual(new[] { "pure" }));
			Is("Direct mode honours a saved NAT64 / Psiphon exit", RoutePlan.RahBranches("nat64", false, true, true).SequenceEqual(new[] { "nat64" }) && RoutePlan.RahBranches("psiphon", false, false, true).SequenceEqual(new[] { "psiphon" }));
			Is("Auto keeps the ByeDPI NAT64/Psiphon variants", string.Join(",", RoutePlan.RahBranches("race", true, true, true)) == "nat64,psiphon");
			Is("Direct free / Ghostunnel exits = that branch only", string.Join(",", RoutePlan.RahBranches("free", false, true, true)) == "free" && string.Join(",", RoutePlan.RahBranches("ghost", false, true, true)) == "ghost");
			string root = FindRoot();
			string engSrc = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src/app/Rah/Engines.cs"));
			Is("candidate list uses RahBranches (Direct only, no outline-* candidates)", engSrc.Contains("RoutePlan.RahBranches(sel, false, v6, hasPs)") && !engSrc.Contains("outline-pure") && !engSrc.Contains("Mode.Outline"));
			Is("REPRO ByeDPI over NAT64/Psiphon is not titled «اتصال مستقیم»", engSrc.Contains("Pure ? \"اتصال مستقیم\" : \"ByeDPI\""));
			string mf2 = Src("src/app/Rah/MainForm.cs");
			Is("Direct UI offers the Direct exit options and saves the choice (no Outline options)", mf2.Contains("Sel(optBranch, Methods.DirectModeBranches, Methods.DirectBranch);") && mf2.Contains("Methods.DirectBranch = b;") && !mf2.Contains("Methods.Branches") && !mf2.Contains("optDns"));
			string meth2 = Src("src/app/Rah/Methods.cs");
			Is("batch2: route dictionary concurrent-safe, TryRemove only", meth2.Contains("ConcurrentDictionary<string, string> route") && meth2.Contains("route.TryRemove(key, out _)") && !meth2.Contains("route.Remove("));
			Is("batch2: manual-connect gate only in Toggle, recovery/switch ungated", mf2.Contains("Interlocked.Exchange(ref _manualConnect, 1)") && mf2.Contains("Volatile.Write(ref _manualConnect, 0)") && mf2.Split(new[] { "_manualConnect" }, StringSplitOptions.None).Length == 4);
		}

		Console.WriteLine("── DropDiag: never blocks the watchdog/UI thread (GUI test hang in 9d104df) ──");
		{
			// REPRO: 9d104df ran «Log(await DropDiag.RunAsync(port))» inside MainForm.Watchdog on the UI thread.
			// A diagnosis whose synchronous part blocks (NIC query, socket Bind/Dispose) froze the UI → guitest's SendMessage hung forever.
			string mf = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/MainForm.cs"));
			Is("REPRO MainForm no longer awaits DropDiag (9d104df: Log(await DropDiag.RunAsync(port)))", !mf.Contains("await DropDiag"));
			Is("MainForm starts DropDiag fire-and-forget (0.11.9: verdict callback posted to the UI thread)", mf.Contains("DropDiag.Start(port, Log, verdict: v => UiPost(() => OnDropVerdict(gen, v)));"));
			var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
			var sw = Stopwatch.StartNew();
			bool started = DropDiag.Start(1, logs.Enqueue, _ => { Thread.Sleep(3000); return Task.FromResult("never"); }, capMs: 600);
			long back = sw.ElapsedMilliseconds;
			Is("Start returns at once even when the diagnosis blocks synchronously", started && back < 300, back + " ms");
			Is("second diagnosis while one runs is skipped", !DropDiag.Start(1, logs.Enqueue, _ => Task.FromResult("dup"), capMs: 600));
			for (int i = 0; i < 40 && logs.IsEmpty; i++) Thread.Sleep(50);
			string first = logs.TryPeek(out var f) ? f : null;
			Is("hung diagnosis is abandoned at the cap with a log line", first != null && first.Contains("رها شد") && sw.ElapsedMilliseconds < 1800, (first ?? "no line") + $" @ {sw.ElapsedMilliseconds} ms");
			for (int i = 0; i < 20; i++) { if (DropDiag.Start(1, logs.Enqueue, _ => Task.FromResult("quick ok"), capMs: 2000)) break; Thread.Sleep(50); }
			for (int i = 0; i < 40 && !logs.Contains("quick ok"); i++) Thread.Sleep(50);
			Is("normal diagnosis result is logged", logs.Contains("quick ok"));
			var thrown = new System.Collections.Concurrent.ConcurrentQueue<string>();
			for (int i = 0; i < 20; i++) { if (DropDiag.Start(1, thrown.Enqueue, _ => throw new InvalidOperationException("x"), capMs: 2000)) break; Thread.Sleep(50); }
			for (int i = 0; i < 40 && thrown.IsEmpty; i++) Thread.Sleep(50);
			Is("diagnosis exception is logged, not thrown", thrown.TryPeek(out var th) && th.Contains("InvalidOperationException"));
			// 0.11.9: verdict callback (off the UI thread, after the log line)
			var got = new System.Collections.Concurrent.ConcurrentQueue<string>();
			for (int i = 0; i < 20; i++) { if (DropDiag.Start(1, _ => { }, _ => Task.FromResult("x → " + DropDiag.Explain(DropDiag.Route)), 2000, got.Enqueue)) break; Thread.Sleep(50); }
			for (int i = 0; i < 40 && got.IsEmpty; i++) Thread.Sleep(50);
			Is("REPRO the verdict reaches the caller (0.11.6–0.11.9: only a log line, LinkHealth never knew the route was cut)", got.TryPeek(out var gv) && gv == DropDiag.Route, gv ?? "none");
			var hung = new System.Collections.Concurrent.ConcurrentQueue<string>();
			for (int i = 0; i < 20; i++) { if (DropDiag.Start(1, _ => { }, _ => { Thread.Sleep(2000); return Task.FromResult("x → " + DropDiag.Explain(DropDiag.Route)); }, 300, hung.Enqueue)) break; Thread.Sleep(50); }
			for (int i = 0; i < 40 && hung.IsEmpty; i++) Thread.Sleep(50);
			Is("abandoned diagnosis reports Unknown, not Route", hung.TryPeek(out var hv) && hv == DropDiag.Unknown, hv ?? "none");
			Thread.Sleep(1900); // the abandoned run finishes before the next Start
		}

		// ───────── v0.11.2: bugs from the Iran test of 0.11.1+5882b30 and the audit (each REPRO must fail with the old logic) ─────────
		Console.WriteLine("── v0.11.2: MASQUE over NAT64 → automatic WireGuard over NAT64 ──");
		{
			var m = RoutePlan.Warp(false, "nat64", null, true, true);
			var fb = m.Where(x => x.Fallback != null).ToList();
			Is("REPRO MASQUE + NAT64 has a WireGuard-over-NAT64 fallback (0.11.1: only masque-nat64-*, never connected)", fb.Select(x => x.Name).SequenceEqual(new[] { "wg-nat64-de", "wg-nat64-fi", "wg-nat64-uk" }), string.Join(",", m));
			Is("fallback starts after 15 s, MASQUE at once", fb.All(x => x.Delay == RoutePlan.MasqueNat64FallbackSec && x.Args.StartsWith("--wg --peer [")) && m.Where(x => x.Fallback == null).All(x => x.Delay == 0 && x.Name.StartsWith("masque-nat64-")));
			Is("fallback ports differ from the MASQUE ones (both run at once)", m.Select(x => x.Port).Distinct().Count() == m.Count && m.SelectMany(x => new[] { x.Port, x.Port + 10 }).Distinct().Count() == 2 * m.Count, string.Join(",", m.Select(x => x.Port)));
			Is("fallback log line says what happens", fb[0].Fallback.Contains("WireGuard") && fb[0].Fallback.Contains("15"));
			Is("WireGuard + NAT64 and MASQUE auto: no fallback rows", RoutePlan.Warp(true, "nat64", null, true, true).All(x => x.Fallback == null) && RoutePlan.Warp(false, "auto", null, true, true).All(x => x.Fallback == null));
			string engSrc = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/Engines.cs"));
			Is("race logs the moment the fallback starts", engSrc.Contains("log.Report(\"↪ \" + x.FallbackNote)") && engSrc.Contains("FallbackNote = it.Fallback"));
		}
		Console.WriteLine("── v0.11.2: «WARP inside Psiphon» with a pinned country falls back to auto ──");
		{
			Is("REPRO pinned country dropped after 25 s without a connection (0.11.1: GB never warmed, auto connects in 11-15 s)", RoutePlan.DropPinnedRegion(true, true, false, false, 25));
			Is("not before 25 s", !RoutePlan.DropPinnedRegion(true, true, false, false, 24.9));
			Is("only once", !RoutePlan.DropPinnedRegion(true, true, true, false, 60));
			Is("not for plain Psiphon/Direct (country = the exit the user chose)", !RoutePlan.DropPinnedRegion(false, true, false, false, 60));
			Is("not when connected / no country", !RoutePlan.DropPinnedRegion(true, true, false, true, 60) && !RoutePlan.DropPinnedRegion(true, false, false, false, 60));
			string a = "--masque --h2 --psiphon-reverse --psiphon-bin \"C:\\e\\psiphon-tunnel-core.exe\" --psiphon-region GB --psiphon-dir \"C:\\id\\warp-via-psiphon\\psiphon\" --bind 127.0.0.1:10864";
			string w = RoutePlan.WithoutRegion(a);
			Is("WithoutRegion drops only --psiphon-region XX", !RoutePlan.HasRegion(w) && w.Contains("--psiphon-reverse") && w.Contains("--psiphon-dir") && w.Contains("--bind 127.0.0.1:10864"), w);
			string engSrc = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/Engines.cs"));
			Is("WireGuard/MASQUE race and Hybrid warm-up both apply it", engSrc.Contains("if (DropRegionIfDue(false, sw.Elapsed.TotalSeconds, ct)) continue;") && engSrc.Contains("w.DropRegionIfDue(false, sw.Elapsed.TotalSeconds, ct)"));
		}
		Console.WriteLine("── v0.11.2: exit label of Direct + Psiphon ──");
		{
			string Legacy(bool outline, bool nat64Active, string gw, string warp) => outline ? (nat64Active ? $" (NAT64، دروازهٔ {gw})" : "") : $" warp={warp}";
			string old = Legacy(true, true, "level66-de", null), now = RoutePlan.ExitNote(true, true, true, "level66-de", null);
			Is("REPRO legacy label claims a NAT64 exit for Direct + Psiphon", old.StartsWith(" (NAT64"), old);
			Is("new label: the exit is Psiphon, the gateway only the way to it", !now.StartsWith(" (NAT64") && now.Contains("Psiphon") && now.Contains("level66-de"), now);
			Is("NAT64 branch keeps its NAT64 label", RoutePlan.ExitNote(true, false, true, "level66-de", null) == " (NAT64، دروازهٔ level66-de)");
			Is("WARP methods keep warp=", RoutePlan.ExitNote(false, false, false, null, "on") == " warp=on");
			Is("race line: Psiphon first, gateway as the way", RoutePlan.RaceNote(true, true, true, "level66-de").StartsWith(" — Psiphon"), RoutePlan.RaceNote(true, true, true, "level66-de"));
			string mf = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/MainForm.cs"));
			Is("MainForm uses ExitNote", mf.Contains("RoutePlan.ExitNote(a.Outline, a.Psiphon, a.Nat64Active, a.Gateway, t?.Warp)"));
		}
		Console.WriteLine("── v0.11.2: tunnel set-up after a win (WireGuard + WARP inside Psiphon sat 49-56 s in «راه‌اندازی تونل سراسری») ──");
		{
			TunPath LegacyPath(bool hybrid, bool engineDirect, bool psiphon) => hybrid ? TunPath.Hybrid : engineDirect ? TunPath.Engine : psiphon ? TunPath.Psiphon : TunPath.Warp;
			Is("REPRO legacy: WARP inside Psiphon judged as Psiphon with a 60 s silent window", LegacyPath(false, false, true) == TunPath.Psiphon);
			Is("WARP inside Psiphon → Warp path, 25 s window", TunCheck.PathFor(false, false, true, true) == TunPath.Warp && TunCheck.WindowMs(TunCheck.PathFor(false, false, true, true)) == 25000);
			Is("Psiphon / Engine / Hybrid unchanged", TunCheck.PathFor(false, false, true, false) == TunPath.Psiphon && TunCheck.WindowMs(TunPath.Psiphon) == 60000
				&& TunCheck.PathFor(false, true, false, false) == TunPath.Engine && TunCheck.WindowMs(TunPath.Engine) == 55000 && TunCheck.PathFor(true, true, false, false) == TunPath.Hybrid && TunCheck.WindowMs(TunPath.Hybrid) == 55000);
			Is("a reverse exit (warp=on, other IP than the race) passes the Warp judge", TunCheck.Judge(TunPath.Warp, true, false, T("104.28.1.1", "GB", "LHR", "on"), T("5.1.1.1", "IR"), T("104.28.9.9", "DE", "FRA", "on"), -1, -1) == null);
			var prog = new List<string>();
			var vp = new TunVerify { Path = TunPath.Warp, Targets = new[] { "http://127.0.0.1:1/cdn-cgi/trace" }, Dns = _ => Task.FromResult(false), WindowMs = 9000, TryMs = 500, GapMs = 200, Progress = prog.Add, ProgressEveryMs = 0 };
			await vp.RunAsync(CancellationToken.None);
			var prog2 = new List<string>();
			await new TunVerify { Path = TunPath.Warp, Targets = new[] { "http://127.0.0.1:1/cdn-cgi/trace" }, Dns = _ => Task.FromResult(false), WindowMs = 2500, TryMs = 500, GapMs = 200, Progress = prog2.Add }.RunAsync(CancellationToken.None);
			Is("progress is throttled (default every 5 s: fast-failing rounds do not flood the log)", prog2.Count == 1, prog2.Count + " lines");
			Is("TunVerify reports every round after the first (no silent minute)", prog.Count >= 2 && prog[0].Contains("دور 2"), prog.Count + " lines: " + (prog.FirstOrDefault() ?? ""));
			string engSrc = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/Engines.cs"));
			Is("ConnectAsync logs TUN up and passes the progress", engSrc.Contains("Progress = m => log.Report(\"… \" + m)") && engSrc.Contains("کارت TUN بالا آمد"));
			Is("race losers are disposed in parallel", engSrc.Contains("Cleanup.DisposeAll(started.Concat(queued).Distinct().Where(c => !keep.Contains(c) && !gone.Contains(c)), 15000)") /* 0.11.5: winner and TunGate backups kept; 0.13.0-test2: + queued (Auto cap) */ && !engSrc.Contains("foreach (var c in all) if (c != winner) c.Dispose();"));
			var sw = Stopwatch.StartNew();
			var items = Enumerable.Range(0, 5).Select(i => (IDisposable)new SlowDispose(i == 2)).ToList();
			bool allDone = Cleanup.DisposeAll(items, 5000);
			Is("DisposeAll: 5 × 400 ms engines closed at once, a throwing Dispose is swallowed", allDone && sw.ElapsedMilliseconds < 1500 && items.All(x => ((SlowDispose)x).Done), sw.ElapsedMilliseconds + " ms");
			// 0.13.0-test2 (E404/E405): background disposals are tracked, so the next race / connect / teardown can wait for them
			var slow = new SlowDispose(false); var bg = Cleanup.Background(new IDisposable[] { slow, null }, 5000);
			bool busyNow = Cleanup.Busy, pendingDone = Cleanup.Pending().Wait(3000);
			Is("Background disposal is tracked: busy while it runs, Pending completes with it, then idle", busyNow && pendingDone && bg.IsCompleted && slow.Done && !Cleanup.Busy, $"{busyNow} {pendingDone} {slow.Done}");
		}
		Console.WriteLine("── v0.11.2: system-traffic probes are HTTPS (SNI) ──");
		{
			Is("REPRO probe targets were plain HTTP (no SNI: desync strategies do nothing, Iran's Host filter resets) — now all HTTPS",
				TunProbe.Targets.All(u => u.StartsWith("https://")) && TunProbe.Targets.Count(TunProbe.IsTrace) == 2, string.Join(" ", TunProbe.Targets));
			Is("watchdog targets HTTPS", TunProbe.WatchTargets.All(u => u.StartsWith("https://")));
			Is("Fenix/Tor TunVerify targets exclude the 1.1.1.1 IP literal (Fastly CONNECT / Tor by domain only); others keep all three",
				TunProbe.TargetsFor(true).SequenceEqual(new[] { "https://www.cloudflare.com/cdn-cgi/trace", "https://www.gstatic.com/generate_204" })
				&& TunProbe.TargetsFor(false).SequenceEqual(TunProbe.Targets)
				&& Src("src/app/Rah/Engines.cs").Contains("Targets = TunProbe.TargetsFor(c.Tor || c.Fenix || c.Ghost || c.GhostBranch),"));
			string engSrc = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/Engines.cs"));
			Is("PassesDataAsync uses the watchdog targets", !engSrc.Contains("\"http://www.gstatic.com/generate_204\"") && engSrc.Contains("TunProbe.WatchTargets[1]"));
		}
		Console.WriteLine("── v0.11.2: cancel and reconnect at once ──");
		{
			string Legacy(bool stopping, bool flowActive, bool tunnelUp) => stopping ? "Ignore" : flowActive ? "Cancel" : tunnelUp ? "Disconnect" : "Connect";
			Is("REPRO legacy: a click while the cancelled flow cleans up is a second «cancel» (the connect click is lost)", Legacy(false, true, false) == "Cancel");
			Is("click on a flow whose cancel was requested → queued connect", FlowPolicy.Toggle(false, true, true, false) == FlowPolicy.ToggleAction.QueueConnect);
			Is("REPRO legacy: a click while disconnecting is ignored", Legacy(true, true, false) == "Ignore");
			Is("click while disconnecting → queued connect", FlowPolicy.Toggle(true, true, false, false) == FlowPolicy.ToggleAction.QueueConnect);
			Is("click while connecting → cancel; connected → disconnect; idle → connect", FlowPolicy.Toggle(false, true, false, false) == FlowPolicy.ToggleAction.Cancel
				&& FlowPolicy.Toggle(false, false, false, true) == FlowPolicy.ToggleAction.Disconnect && FlowPolicy.Toggle(false, false, false, false) == FlowPolicy.ToggleAction.Connect);
			string mf = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/MainForm.cs"));
			Is("MainForm.Toggle uses FlowPolicy", mf.Contains("FlowPolicy.Toggle(stopping, c0 != null, c0 != null && c0.IsCancellationRequested, tunnel != null)") && !mf.Contains("if (stopping) return;"));
		}
		Console.WriteLine("── v0.11.2: version compare and version label ──");
		{
			bool legacyThrows = false;
			try { System.Text.RegularExpressions.Regex.Matches("۰.۱۲.۰", "\\d+").Cast<System.Text.RegularExpressions.Match>().Select(x => int.Parse(x.Value)).ToArray(); } catch (FormatException) { legacyThrows = true; }
			Is("REPRO legacy Cmp throws on Persian digits (whole update check failed)", legacyThrows);
			int c1 = 99; try { c1 = VersionCmp.Compare("۰.۱۲.۰", "0.11.2"); } catch (Exception ex) { Console.WriteLine(ex.GetType().Name); }
			Is("Persian digits compare as numbers", c1 > 0, c1.ToString());
			int c2 = 99; try { c2 = VersionCmp.Compare("0.11.99999999999999999999", "0.11.1"); } catch (Exception ex) { Console.WriteLine(ex.GetType().Name); }
			Is("huge number does not throw", c2 > 0, c2.ToString());
			Is("plain compare", VersionCmp.Compare("0.11.2", "0.11.10") < 0 && VersionCmp.Compare("v0.12.0", "0.11.9") > 0 && VersionCmp.Compare(null, "0.0") == 0);
			string root = FindRoot();
			string mf = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src/app/Rah/MainForm.cs"));
			string csproj = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src/app/RahVPN.csproj"));
			string ver = System.Text.RegularExpressions.Regex.Match(csproj, "<Version>([^<]+)</Version>").Groups[1].Value;
			Is("REPRO the window title/update check no longer use a hand-written version constant (0.11.1 builds said 0.11.0)", !System.Text.RegularExpressions.Regex.IsMatch(mf, "const string Version = \""), "csproj " + ver);
			Is("Version comes from the build (InformationalVersion)", VersionCmp.Plain(ver + "+5882b30abc", "x") == ver && VersionCmp.Plain(null, "fb") == "fb" && VersionCmp.Plain("garbage", "fb") == "fb");
		}

		Console.WriteLine("── v0.11.2: «Direct» only for serverless routes (NAT64 and Psiphon are not direct) ──");
		{
			string root = FindRoot();
			string mth = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src/app/Rah/Methods.cs"));
			string mf = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src/app/Rah/MainForm.cs"));
			var optLines = mth.Split('\n').Where(l => l.Contains("new(\"nat64\"") || l.Contains("new(\"psiphon\"")).ToList();
			Is("REPRO NAT64/Psiphon options are not described as serverless (0.11.1: «بدون سرور: خروج از دروازهٔ عمومی NAT64»)", optLines.Count >= 4 && optLines.All(l => !l.Contains("بدون سرور")), optLines.Count + " lines");
			Is("mode names: Direct no longer claims «بدون سرور» while it races NAT64/Psiphon; no Outline name", !mf.Contains("Outline (") && !mf.Contains("اتصال مستقیم (ByeDPI، بدون سرور)") && !mf.Contains("شاخهٔ NAT64 (خروج از دروازهٔ خارجی، بدون سرور)"));
			Is("hybrid Direct share via NAT64/Psiphon is not labelled «مستقیم»", RoutePlan.HybridDirectLabel(null) == "مستقیم" && !RoutePlan.HybridDirectLabel("hybrid-up-nat64").StartsWith("مستقیم") && RoutePlan.HybridDirectLabel("hybrid-up-psiphon").StartsWith("Psiphon"));
			Is("Direct-mode «direct» branch has no NAT64/Psiphon", RoutePlan.RahBranches("direct", false, true, true).SequenceEqual(new[] { "pure" }) && RoutePlan.HybridUpstream("direct", null, true) == null && RoutePlan.HybridUpstream("auto", null, true) == null);
		}

		Console.WriteLine("── v0.11.2: timer handlers never surface exceptions as message boxes ──");
		{
			string mf = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/MainForm.cs"));
			Is("REPRO watchdog/remote/heartbeat timers were bare async lambdas (exception → Application.ThreadException MessageBox)",
				!mf.Contains("watch.Tick += async (s, e) => await Watchdog();") && !mf.Contains("remoteTimer.Tick += async (s, e) => await CheckRemote();")
				&& mf.Contains("await Guard(\"نگهبان\", Watchdog)") && mf.Contains("await Guard(\"بررسی نسخه\", CheckRemote)"));
		}

		Console.WriteLine("── v0.11.2: process handles and stuck helper processes ──");
		{
			string engP = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/Engines.cs"));
			Is("REPRO Proc.Dispose released the Process handle (0.11.1 leaked one per engine per connect)", engP.Contains("try { p.Dispose(); } catch { }"));
			Is("NetFix.Run kills a helper that passed its timeout and drains stderr", engP.Contains("if (!k.WaitForExit(timeout)) { try { k.Kill(); } catch { } }") && engP.Contains("k.StandardError.ReadToEndAsync()"));
		}

		Console.WriteLine("── 0.12.0-free-route: «کانفیگ رایگان» as a manual exit (like Psiphon / NAT64); TUN check of the free xray ──");
		{
			var w = RoutePlan.Warp(true, "free", null, true, true, true);
			Is("WireGuard «WARP از داخل کانفیگ رایگان» = one aether MASQUE/H2 through the free xray", w.Count == 1 && w[0].Name == "warp-via-free" && w[0].FreePort == RoutePlan.FreeWarpXrayPort
				&& w[0].Args == "--masque --h2 --upstream socks5://127.0.0.1:" + RoutePlan.FreeWarpXrayPort && w[0].Port == RoutePlan.FreeWarpPort, string.Join(",", w.Select(x => x.Name + " " + x.Args)));
			var mq = RoutePlan.Warp(false, "free", null, false, false, true);
			Is("MASQUE: the same", mq.Count == 1 && mq[0].Name == "warp-via-free" && RoutePlan.IsFreeUpstream(mq[0].Args));
			Is("no xray.exe → «خودکار» as before", RoutePlan.Warp(true, "free", null, false, false, false).All(x => x.FreePort == 0) && RoutePlan.Warp(true, "free", null, false, false, false).Any(x => x.Name == "wg"));
			Is("never in «خودکار»", RoutePlan.Warp(true, "auto", null, true, true, true).All(x => x.FreePort == 0 && !RoutePlan.IsFreeUpstream(x.Args)) && RoutePlan.Warp(false, "auto", null, true, true, true).All(x => x.FreePort == 0));
			var hw = RoutePlan.HybridWarps("free", null, true, true, true);
			Is("hybrid WARP part through a free config", hw.Count == 1 && hw[0].Name == "hybrid-warp-via-free" && hw[0].Port == RoutePlan.HybridWarpPorts[0] && hw[0].FreePort == RoutePlan.HybridFreeWarpXrayPort);
			Is("hybrid WARP part, no xray → default engines", RoutePlan.HybridWarps("free", null, false, true, false).Select(x => x.Name).SequenceEqual(new[] { "hybrid-wg", "hybrid-masque" }));
			var hu = RoutePlan.HybridUpstream("free", null, true);
			Is("hybrid «مستقیم» part from a free config (xray is the upstream)", hu != null && hu.Name == "hybrid-up-free" && hu.Port == RoutePlan.HybridUpFreePort && hu.FreePort == RoutePlan.HybridUpFreePort);
			Is("hybrid «مستقیم» label honest", RoutePlan.HybridDirectLabel("hybrid-up-free") == "کانفیگ رایگان (به‌جای مستقیم)");
			Is("Direct exit «کانفیگ رایگان» = the free branch only", string.Join(",", RoutePlan.RahBranches("free", false, true, true)) == "free");
			Is("global Auto never gets the free branch", !RoutePlan.RahBranches("free", true, true, true).Contains("free") && !RoutePlan.RahBranches("race", false, true, true).Contains("free"));
			var ports = new[] { RoutePlan.FreeWarpPort, RoutePlan.FreeWarpXrayPort, RoutePlan.HybridFreeWarpXrayPort, RoutePlan.HybridUpFreePort, 10858, 10878, 10879 };
			string engF = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/Engines.cs")), rpF = System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/RoutePlan.cs"));
			Is("free-route ports unique and not used by another engine", ports.Distinct().Count() == ports.Length
				&& !new[] { 10812, 10813, 10816, 10817, 10818, 10819, 10820, 10821, 10822, 10840, 10846, 10850, 10856, 10860, 10862, 10866, 10868, 10870, 10872, 10880, 10890 }.Intersect(ports).Any());
			Is("wiring: Direct free branch on its ports (no outline-free)", engF.Contains("[\"direct-free\"] = (10858, 10878)") && !engF.Contains("outline-free"));
			int iFree = engF.IndexOf("if (FreeUp != null) { await PrepareFreeAsync(ct); if (freeFailed) { Why = FreeUp.Why");
			Is("wiring: free xray picked before WARP dials through it (aether spawned after)", iFree > 0 && iFree < engF.IndexOf("if (!Spawn(ct)) return false;", iFree)
				&& engF.Contains("if (FreeUp != null && !Outline) await PrepareFreeAsync(ct);") && engF.Contains("freeFailed = !await FreeUp.RunFreeAsync(ct);"));
			Is("wiring: the Direct free xray dials through rah-outline", engF.Contains("if (FreeBranch) FreeUp = new Candidate(true, name + \"-xray\", port, helperPort);"));
			Is("wiring: free branch traffic is not «engine direct» (it enters xray)", engF.Contains("internal bool EngineDirect => Outline && !Psiphon && !FreeBranch && !GhostBranch;") && engF.Contains("bool engineDirect = c.EngineDirect;"));
			// REPRO (field log 2026-12-22, «کانفیگ رایگان» NL/FR, 0.12.0+4dc6dae): 24/24 answers, exit NL, still E203 — the system traffic left from a warm backup
			Is("REPRO free xray → Psiphon rule (any exit but the user's own / Iran), not «exactly the race IP»", TunCheck.PathFor(false, false, false, false, true) == TunPath.Psiphon
				&& engF.Contains("TunCheck.PathFor(c.Hybrid, engineDirect, c.Psiphon, c.Reverse, c.Free || c.FreeBranch || c.Wg != null || c.Veil, c.Tor, c.Fenix || c.Ghost || c.GhostBranch)"));
			var raceT = Trace.Parse("ip=217.217.212.45\nloc=NL\nwarp=off\n"); var backupT = Trace.Parse("ip=89.222.112.210\nloc=NL\nwarp=off\n"); var realT = Trace.Parse("ip=5.120.1.2\nloc=IR\nwarp=off\n");
			Is("REPRO exit from a backup server of the same pick passes", TunCheck.Judge(TunCheck.PathFor(false, false, false, false, true), true, false, raceT, realT, backupT, -1, -1) == null);
			Is("free: the user's own IP still fails", TunCheck.Judge(TunPath.Psiphon, true, false, raceT, realT, realT, -1, -1) != null);
			Is("WARP through a free config keeps the WARP rule", TunCheck.PathFor(false, false, false, false, false) == TunPath.Warp);
		}

		Console.WriteLine("── 0.13.0-test2: the SOCKS trace probe does not wait for the server's close (free-config «اتصال کانفیگ انتخاب‌شده» E102) ──");
		{
			// fake SOCKS5 proxy: answers the trace at once and then keeps the connection open (a free shadowsocks server that never passes the close on)
			var fake = new TcpListener(IPAddress.Loopback, 0); fake.Start(); servers.Add(fake);
			int fport = ((IPEndPoint)fake.LocalEndpoint).Port; var hold = new List<TcpClient>();
			_ = Task.Run(async () =>
			{
				while (true)
				{
					TcpClient c; try { c = await fake.AcceptTcpClientAsync(); } catch { return; }
					hold.Add(c);
					_ = Task.Run(async () =>
					{
						try
						{
							var st = c.GetStream(); var buf = new byte[1024];
							await st.ReadAsync(buf, 0, 3); await st.WriteAsync(new byte[] { 5, 0 }, 0, 2);
							int n = await st.ReadAsync(buf, 0, buf.Length);
							await st.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 80 }, 0, 10);
							await st.ReadAsync(buf, 0, buf.Length);
							var body = "fl=1\nh=www.cloudflare.com\nip=3.123.36.7\nts=1\nvisit_scheme=http\nuag=RahVPN\ncolo=FRA\nsliver=none\nhttp=http/1.1\nloc=DE\ntls=off\nsni=off\nwarp=off\ngateway=off\nrbi=off\nkex=none\n";
							var resp = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: " + body.Length + "\r\n\r\n" + body);
							await st.WriteAsync(resp, 0, resp.Length); // … and never closes
						}
						catch { }
					});
				}
			});
			var swF = Stopwatch.StartNew();
			var (tr, why) = await Trace.ProbeAsync(fport, 7000, CancellationToken.None);
			Is("REPRO 0.13.0-test2: trace through a proxy that never passes the close → read at once (was: 7 s timeout every time → E102 at 90 s)", tr != null && tr.Loc == "DE" && tr.Ip == "3.123.36.7" && swF.ElapsedMilliseconds < 3000, $"{swF.ElapsedMilliseconds} ms {why}");
			Is("a trace is complete only with ip, loc and a finished warp line", Trace.Complete("ip=1.2.3.4\nloc=DE\nwarp=off\n") && !Trace.Complete("ip=1.2.3.4\nloc=DE\nwarp=of") && !Trace.Complete("ip=1.2.3.4\nwarp=off\n") && !Trace.Complete(null));
			foreach (var c in hold) try { c.Close(); } catch { }
		}

		foreach (var l in servers) try { l.Stop(); } catch { }
		Console.WriteLine(fail == 0 ? "TUNCHECK TEST OK" : $"TUNCHECK TEST FAILED ({fail})");
		return fail == 0 ? 0 : 1;
	}

	sealed class SlowDispose : IDisposable
	{
		readonly bool boom; internal volatile bool Done;
		internal SlowDispose(bool boom) { this.boom = boom; }
		public void Dispose() { Thread.Sleep(400); Done = true; if (boom) throw new InvalidOperationException("taskkill failed"); }
	}

	/// <summary>Trace.DirectAsync در bc1021d: HttpClient پیش‌فرض (پروکسی سیستم).</summary>
	static async Task<Trace> LegacyDefaultClient(string url)
	{
		try
		{
			using var h = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMilliseconds(3000) };
			h.DefaultRequestHeaders.ConnectionClose = true;
			return Trace.Parse(await h.GetStringAsync(url + "?r=" + Environment.TickCount));
		}
		catch { return null; }
	}
} }
