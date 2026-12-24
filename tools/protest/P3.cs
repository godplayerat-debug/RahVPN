// 0.12.2-pro-panels part 3 (owner field log 2026-12-23 15:47, Windows 0.12.2+2e8a579): «کانفیگ‌های BPB» connected (engine + in-method e2e OK),
// TUN came up, then «آزمون عبور ترافیک سیستم (Psiphon)» got 0/3 answers and «DNS نه» → E203, with exit CF and with exit DE/WAW; ping «اندازه‌گیری نشد».
// Root cause: the TUN's system DNS was DoH to 1.1.1.1 through the method. A Cloudflare Worker cannot open a socket to a Cloudflare IP; BPB v5.1.1
// re-sends it to its proxy IP (another server), so TLS for 1.1.1.1 fails and no name resolves inside the tunnel. Reproduced offline in workerd with
// the bundled worker.js (HANDOFF STATUS LOG 16:00). The REPRO checks below model that worker rule (BpbWorker) and fail with the old code
// (dns-remote 1.1.1.1, TUN targets with https://1.1.1.1, Psiphon rule rejecting the worker's own 204, ping to 1.1.1.1:80).
// Plus: server names resolved outside the TUN (no loop through xray), the «(Psiphon)» label, BPB ping floor, UDP, «انتخاب کانفیگ» rows / theme.
// Mutants: tools/promutants.ps1 (SingBoxConfig.cs -p:SbSrc, RaceProbe.cs -p:RaceSrc, TunCheck.cs / BpbPro.cs / FreeConfig.cs compiled in;
// Engines.cs / ProPanels.cs / ProDialogs.cs / workflow read as text).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Rah
{
	static partial class P
	{
		/// <summary>
		/// Model of a BPB v5.1.1 worker (checked in workerd with the bundled worker.js): a destination that is a Cloudflare address — an IP literal
		/// in Cloudflare's ranges or its resolvers 1.1.1.0/24, 1.0.0.0/24 — is never reached by the worker itself; BPB re-sends it to the proxy IP
		/// (another server), which only works for a name with SNI and only while the proxy IP is alive. Everything else is dialed directly.
		/// </summary>
		static class BpbWorker
		{
			static bool InCidr(IPAddress a, string cidr)
			{
				var p = cidr.Split('/'); var n = IPAddress.Parse(p[0]); int bits = int.Parse(p[1]);
				var x = a.GetAddressBytes(); var y = n.GetAddressBytes(); if (x.Length != y.Length) return false;
				for (int i = 0; i < x.Length && bits > 0; i++, bits -= 8) { int m = bits >= 8 ? 0xFF : (0xFF << (8 - bits)) & 0xFF; if ((x[i] & m) != (y[i] & m)) return false; }
				return true;
			}
			internal static bool CloudflareIp(string host) => IPAddress.TryParse((host ?? "").Trim('[', ']'), out var a) && CfPlan.Ranges.Concat(new[] { "1.1.1.0/24", "1.0.0.0/24" }).Any(c => InCidr(a, c));
			/// <summary>Does a connection to <paramref name="host"/> get through the worker? Cloudflare-hosted names only via a live proxy IP.</summary>
			internal static bool Reaches(string host, bool proxyIpAlive, bool cloudflareName = false)
				=> !CloudflareIp(host) && (!cloudflareName || proxyIpAlive);
		}

		/// <summary>Plain HTTP server on loopback, IPv6 + IPv4 (dual mode: Windows resolves «localhost» to ::1 first and a refused ::1 costs ~2 s,
		/// which timed the 1.5 s try out in CI): «/generate_204» → 204; any other path never answers (a dead proxy IP).</summary>
		sealed class Http204 : IDisposable
		{
			readonly TcpListener l = Dual(); readonly List<TcpClient> keep = new(); internal int Port;
			static TcpListener Dual() { try { var d = new TcpListener(IPAddress.IPv6Any, 0); d.Server.DualMode = true; return d; } catch { return new TcpListener(IPAddress.Loopback, 0); } }
			internal Http204()
			{
				l.Start(); Port = ((IPEndPoint)l.LocalEndpoint).Port;
				_ = Task.Run(async () =>
				{
					while (true)
					{
						TcpClient c; try { c = await l.AcceptTcpClientAsync(); } catch { return; }
						lock (keep) keep.Add(c);
						_ = Task.Run(async () =>
						{
							try
							{
								var s = c.GetStream(); var buf = new byte[4096]; var sb = new StringBuilder();
								while (!sb.ToString().Contains("\r\n\r\n")) { int n = await s.ReadAsync(buf, 0, buf.Length); if (n <= 0) return; sb.Append(Encoding.ASCII.GetString(buf, 0, n)); }
								if (!sb.ToString().StartsWith("GET /generate_204")) return; // the trace: no answer (proxy IP dead)
								var a = Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
								await s.WriteAsync(a, 0, a.Length); c.Close();
							}
							catch { }
						});
					}
				});
			}
			public void Dispose() { try { l.Stop(); } catch { } lock (keep) foreach (var c in keep) try { c.Close(); } catch { } }
		}

		static async Task Pro3(string root)
		{
			Console.WriteLine("── part 3: «کانفیگ‌های BPB» system traffic through the TUN (field log 15:47 E203) ──");
			string eng = Src(root, "src/app/Rah/Engines.cs"), pp = Src(root, "src/app/Rah/ProPanels.cs"), dlg = Src(root, "src/app/Rah/ProDialogs.cs"), yml = Src(root, ".github/workflows/rahvpn.yml");
			string cfgtest = Src(root, "tools/cfgtest/P.cs");

			// ── the sing-box config the app writes for the BPB method (same arguments as Engines.StartTunAsync for c.BpbConfigs) ──
			var hosts = new[] { "ja3sax9x.godplayerat.workers.dev", "104.21.76.172", "www.speedtest.net", "[2606:4700::6810:84e5]", "JA3SAX9X.godplayerat.workers.dev." };
			string bpbCfg = SingBoxConfig.Build(10898, true, "VPN-Engine-v8.exe", udpOk: false, remoteDns: SingBoxConfig.BpbRemoteDns, engineHosts: hosts);
			string defCfg = SingBoxConfig.Build(10801, true);
			JsonElement Server(string cfg, string tag) => JsonDocument.Parse(cfg).RootElement.GetProperty("dns").GetProperty("servers").EnumerateArray().First(x => x.GetProperty("tag").GetString() == tag);
			var rd = Server(bpbCfg, "dns-remote");
			string rdServer = rd.GetProperty("server").GetString();
			Ok("REPRO BPB: the system DNS inside the TUN goes through the method (dns-remote detour proxy)", rd.GetProperty("detour").GetString() == "proxy");
			Ok("REPRO BPB: the system DNS server is reachable through a BPB worker (not a Cloudflare IP: 1.1.1.1 was sent to the proxy IP → field «DNS نه»)",
				BpbWorker.Reaches(rdServer, proxyIpAlive: false) && BpbWorker.Reaches(rdServer, proxyIpAlive: true), rdServer);
			Ok("BPB system DNS = Google DoH 8.8.8.8 (https)", rdServer == "8.8.8.8" && rd.GetProperty("type").GetString() == "https" && SingBoxConfig.BpbRemoteDns == "8.8.8.8");
			Ok("other methods keep DoH 1.1.1.1 (unchanged)", Server(defCfg, "dns-remote").GetProperty("server").GetString() == "1.1.1.1" && SingBoxConfig.RemoteDns == "1.1.1.1");
			Ok("model check: 1.1.1.1 / 1.0.0.1 / 104.21.x are Cloudflare IPs, 8.8.8.8 is not", BpbWorker.CloudflareIp("1.1.1.1") && BpbWorker.CloudflareIp("1.0.0.1") && BpbWorker.CloudflareIp("104.21.76.172") && !BpbWorker.CloudflareIp("8.8.8.8"));
			var rules = JsonDocument.Parse(bpbCfg).RootElement.GetProperty("dns").GetProperty("rules").EnumerateArray().ToList();
			var hostRule = rules.FirstOrDefault(r => r.TryGetProperty("domain", out _) && r.GetProperty("server").GetString() == "dns-engine");
			var dom = hostRule.ValueKind == JsonValueKind.Object ? hostRule.GetProperty("domain").EnumerateArray().Select(x => x.GetString()).ToList() : new List<string>();
			Ok("REPRO BPB: the engine's server names are resolved outside the TUN (dns-engine), not through xray itself (loop)",
				dom.SequenceEqual(new[] { "ja3sax9x.godplayerat.workers.dev", "www.speedtest.net" }), string.Join(",", dom));
			Ok("server-name rule comes right after the own-engine rule (before the app / final dns-remote)", rules.Count > 1 && rules[1].TryGetProperty("domain", out _));
			Ok("ServerDomains: lower-case, trailing dot, no IPs / IPv6 / bare names / junk, no duplicates, null when none",
				SingBoxConfig.ServerDomains(new[] { "A.Example.COM.", "a.example.com", "1.2.3.4", "[::1]", "2606:4700::1", "localhost", "bad host.com", "x_y.example.org", "" })?.SequenceEqual(new[] { "a.example.com", "x_y.example.org" }) == true
				&& SingBoxConfig.ServerDomains(new[] { "Only.UPPER.Workers.DEV" })?.SequenceEqual(new[] { "only.upper.workers.dev" }) == true
				&& SingBoxConfig.ServerDomains(new[] { "1.2.3.4" }) == null && SingBoxConfig.ServerDomains(null) == null);
			Ok("no server names → no domain rule (default config unchanged)", !defCfg.Contains("\"domain\":") && SingBoxConfig.Build(10801, true, engineHosts: new[] { "1.2.3.4" }) == defCfg);
			Ok("BPB: UDP rejected in the TUN (the worker carries no UDP; QUIC falls back to TCP)", bpbCfg.Contains("{ \"network\": \"udp\", \"action\": \"reject\" }"));
			Ok("BPB TUN proxy = the BPB xray port 10898", bpbCfg.Contains("\"server_port\": 10898") && BpbPanel.EnginePort == 10898);
			var free = new List<FreeConfig.Link> { new() { Host = "a.example.com" }, new() { Host = "1.2.3.4" }, new() { Host = "a.example.com" }, new() { Host = "b.example.com" }, new() { Host = "c.example.com" }, new() { Host = "d.example.com" } };
			Ok("FreeConfig.EngineHosts = the hosts of the best + warm backups (the same links as EngineConfig)", FreeConfig.EngineHosts(free).SequenceEqual(new[] { "a.example.com", "1.2.3.4" , "b.example.com" }) && FreeConfig.Backups == 3, string.Join(",", FreeConfig.EngineHosts(free)));

			// ── the system traffic check (TunVerify) for the BPB path ──
			Ok("REPRO path: «کانفیگ‌های BPB» gets its own TUN path (was Psiphon)", TunCheck.PathFor(false, false, false, false, true, true) == TunPath.Bpb && TunCheck.PathFor(false, false, false, false, true, false) == TunPath.Psiphon
				&& TunCheck.PathFor(true, false, false, false, true, true) == TunPath.Hybrid && TunCheck.PathFor(false, true, false, false, true, true) == TunPath.Engine);
			var tgs = TunProbe.TargetsFor(TunPath.Bpb);
			Ok("REPRO BPB targets: none is a Cloudflare IP (https://1.1.1.1 always went to the proxy IP: field «1.1.1.1: AuthenticationException / timeout»)", tgs.Length > 0 && tgs.All(u => !BpbWorker.CloudflareIp(new Uri(u).Host)), string.Join(" ", tgs));
			Ok("REPRO BPB targets: one answers through the worker with a dead proxy IP (non-Cloudflare, by name)", tgs.Any(u => !TunProbe.IsTrace(u) && !TunProbe.IsIpHost(u) && BpbWorker.Reaches(new Uri(u).Host, false, cloudflareName: new Uri(u).Host.EndsWith("cloudflare.com"))));
			Ok("BPB targets: the Google 204 is checked BY NAME (www.gstatic.com, DNS through the tunnel), exactly trace + 204", tgs.Length == 2 && tgs.Contains("https://www.gstatic.com/generate_204") && tgs.Count(u => !TunProbe.IsTrace(u)) == 1 && !TunProbe.IsIpHost("https://www.gstatic.com/generate_204"), string.Join(" ", tgs));
			Ok("BPB targets keep the Cloudflare trace (exit country while the proxy IP works); other paths keep their 3 targets", tgs.Contains("https://www.cloudflare.com/cdn-cgi/trace") && TunProbe.TargetsFor(TunPath.Psiphon) == TunProbe.Targets && TunProbe.Targets.Length == 3);
			var before = new Trace { Ip = "5.1.2.3", Loc = "IR" }; var race = new Trace { Ip = "", Loc = "CF" };
			Probe P204(bool byName) => new Probe { Target = byName ? "https://www.gstatic.com/generate_204" : "https://142.250.1.1/generate_204", Answered = true, ViaName = byName };
			Ok("REPRO BPB: the worker's 204 by name passes (exit = its Cloudflare egress, like the engine check «CF»)", TunCheck.Accept(TunPath.Bpb, true, false, race, before, P204(true), true, 0, 0) == null);
			Ok("Psiphon path still waits for a trace on a 204 (unchanged)", (TunCheck.Accept(TunPath.Psiphon, true, false, race, before, P204(true), true, 0, 0) ?? "").StartsWith(TunCheck.CritExit));
			Ok("BPB: a 204 by IP (no DNS through the tunnel) does not pass", (TunCheck.Accept(TunPath.Bpb, true, false, race, before, P204(false), false, 0, 0) ?? "").StartsWith(TunCheck.CritDns));
			Ok("BPB: a trace with your own IP (leak) is refused; an Iranian exit is refused; another exit passes",
				(TunCheck.Judge(TunPath.Bpb, true, false, race, before, new Trace { Ip = "5.1.2.3", Loc = "DE" }, 0, 0) ?? "").StartsWith(TunCheck.CritExit)
				&& (TunCheck.Judge(TunPath.Bpb, true, false, race, before, new Trace { Ip = "9.9.9.9", Loc = "IR" }, 0, 0) ?? "").StartsWith(TunCheck.CritExit)
				&& TunCheck.Judge(TunPath.Bpb, true, false, race, before, new Trace { Ip = "141.1.2.3", Loc = "DE" }, 0, 0) == null);
			Ok("BPB window = 60 s cap like Psiphon", TunCheck.WindowMs(TunPath.Bpb) == 60000);
			using (var srv = new Http204())
			{
				// the field case end to end in TunVerify: trace never answers (dead proxy IP), the 204 by name answers through the tunnel
				string[] t = { $"http://localhost:{srv.Port}/cdn-cgi/trace", $"http://localhost:{srv.Port}/generate_204" };
				var v = new TunVerify { Path = TunPath.Bpb, Targets = t, Foreign = true, Race = race, Before = before, Dns = _ => Task.FromResult(true), WindowMs = 4000, TryMs = 1500, GapMs = 100 };
				var got = await v.RunAsync(CancellationToken.None);
				Ok("REPRO TunVerify (BPB, proxy IP dead): passes on the worker's 204", got != null, v.Summary() + " " + v.Why);
				var vp = new TunVerify { Path = TunPath.Psiphon, Targets = t, Foreign = true, Race = race, Before = before, Dns = _ => Task.FromResult(true), WindowMs = 2500, TryMs = 1000, GapMs = 100 };
				Ok("same answers on the old Psiphon path → E203 (what the owner saw)", await vp.RunAsync(CancellationToken.None) == null, vp.Why ?? "");
			}
			Ok("log label: «BPB» / «کانفیگ رایگان», never «Psiphon» for an xray method", TunCheck.Label(TunPath.Bpb, true) == "BPB" && TunCheck.Label(TunPath.Psiphon, true) == "کانفیگ رایگان" && TunCheck.Label(TunPath.Psiphon) == "Psiphon" && TunCheck.Label(TunPath.Warp) == "Warp");

			// ── ping of the BPB method ──
			Ok("REPRO BPB ping host is reachable through the worker (1.1.1.1:80 went to the proxy IP)", BpbWorker.Reaches(RaceProbe.PingHostFor(true), false) && RaceProbe.PingHostFor(true) == "www.gstatic.com");
			Ok("other methods keep pinging 1.1.1.1:80", RaceProbe.PingHostFor(false) == RaceProbe.PingHost && RaceProbe.PingHost == "1.1.1.1");
			var s1 = TimeSpan.FromSeconds(1);
			Ok("REPRO ping floor: a BPB method connected at the end of the scan still gets 5 s for its ping (was 0 → «اندازه‌گیری نشد»)",
				RaceProbe.PingFloorWait(new[] { TimeSpan.FromSeconds(40) }, TimeSpan.FromSeconds(40)) == TimeSpan.FromMilliseconds(RaceProbe.PingFloorMs) && RaceProbe.PingFloorMs == 5000
				&& RaceProbe.PingFloorWait(new[] { TimeSpan.FromSeconds(40) }, TimeSpan.FromSeconds(43)) == TimeSpan.FromSeconds(2)
				&& RaceProbe.PingFloorWait(new[] { TimeSpan.FromSeconds(40) }, TimeSpan.FromSeconds(46)) == TimeSpan.Zero
				&& RaceProbe.PingFloorWait(new TimeSpan[0], s1) == TimeSpan.Zero && RaceProbe.PingFloorWait(null, s1) == TimeSpan.Zero);

			// ── app wiring (Engines read as text) ──
			Ok("engine: BPB TUN gets DNS 8.8.8.8 + its server names", eng.Contains("remoteDns: c.BpbExit ? SingBoxConfig.BpbRemoteDns : null, engineHosts: c.ServerHosts"));
			Ok("engine: server names set for BPB and free configs", eng.Contains("ServerHosts = FreeConfig.EngineHosts(use);") && eng.Contains("ServerHosts = FreeConfig.EngineHosts(o.Ranked);"));
			Ok("engine: BPB path + its targets + label in the TUN check", eng.Contains("TunCheck.PathFor(c.Hybrid, engineDirect, c.Psiphon, c.Reverse, c.Free || c.FreeBranch, c.BpbExit);")
				&& eng.Contains("Targets = TunProbe.TargetsFor(path),") && eng.Contains("آزمون عبور ترافیک سیستم ({TunCheck.Label(path, c.Free)}"));
			Ok("engine: BPB ping host + ping floor", eng.Contains("RaceProbe.PingAsync(c.Port, ct, host: RaceProbe.PingHostFor(c.BpbExit));")
				&& eng.Contains("var floorWait = RaceProbe.PingFloorWait(judge.Entries.Where(e => byEntry[e].BpbExit).Select(e => e.ConnectedAt), clock.Elapsed);")
				&& eng.Contains("Task.Delay(floorWait, ct)"));
			Ok("engine: BPB rejects UDP in the TUN", eng.Contains("internal bool UdpOk => !(Psiphon && !Reverse) && !FreeBranch && !BpbConfigs;"));
			Ok("CI: sing-box checks the BPB config (8.8.8.8 via proxy, server names, UDP reject)", cfgtest.Contains("else if (m == \"bpb\")") && yml.Contains("-- bpb > sb-bpb.json") && yml.Contains("BPB SYSTEM DNS"));

			// ── «انتخاب کانفیگ» rows + theme (owner screenshot 15:5x) ──
			var off = TimeSpan.FromHours(3.5);
			var lk = new FreeConfig.Link { Proto = "vless", Host = "ja3sax9x.godplayerat.workers.dev", Port = 443, Name = "💦 1. VLESS - Domain : 443", Raw = "vless://u@ja3sax9x.godplayerat.workers.dev:443?type=ws#x" };
			var ok = new BpbPro.Result { Ok = true, Ms = 412, At = 1798027620, Detail = "DE" };
			var (top, bottom) = BpbPro.RowLines(3, lk, ok, off);
			Ok("REPRO row: short top line «n. proto address:port» (the name «💦 1. VLESS - Domain : 443» is not in it)", top == "3. vless ja3sax9x.godplayerat.workers.dev:443", top);
			Ok("row: bottom = ✓ exit · ms · time", bottom == "✓ DE · 412 ms · 15:37", bottom);
			Ok("row: failed / untested / IPv6", BpbPro.RowLines(1, lk, new BpbPro.Result { Ok = false, Detail = "خروجی IR" }, off).Bottom == "✗ خروجی IR" && BpbPro.RowLines(1, lk, null, off).Bottom == BpbPro.NotTested
				&& BpbPro.RowLines(2, new FreeConfig.Link { Proto = "trojan", Host = "2606:4700::1", Port = 2053 }, null, off).Top == "2. trojan [2606:4700::1]:2053");
			Ok("row tooltip = name + whole link", BpbPro.RowTip(lk) == lk.Name + "\n" + lk.Raw && BpbPro.RowTip(new FreeConfig.Link { Raw = "x" }) == "بی‌نام\nx");
			Ok("panels: two-line rows in an owner-drawn themed list (no horizontal scroll), tooltip", pp.Contains("var (top, bottom) = BpbPro.RowLines(++num, l, r, off);") && pp.Contains("Tip = BpbPro.RowTip(l)")
				&& pp.Contains("DrawMode = DrawMode.OwnerDrawFixed;") && pp.Contains("HorizontalScrollbar = false;") && !pp.Contains("HorizontalScrollbar = true") && pp.Contains("tip.SetToolTip(this,"));
			Ok("REPRO panels: the page scrolls in the themed ScrollBody (the native 17 px scrollbar cut 334 px rows to 329 px)", pp.Contains("scroll = new ScrollBody {") && pp.Contains("AutoScroll = false") && !pp.Contains("AutoScroll = true")
				&& pp.Contains("internal const int RowWidth = PageWidth - 2 * PagePad - 16;") && pp.Contains("int w = RowWidth;"));
			// 0.12.2-ui polish: padding 8 + 8 (was 24 + 16: 40 px empty on the right, 16 on the left) → rows at x 16..362, same margin both sides
			Ok("REPRO panels: the flow's padding 8 + 8 and RowWidth = page − 16 − 16 put rows at x 16..362 (clear of the themed thumb 5..11; CI uitest on 184e872: rows at x 8..346 over it), 16 px margin on both sides (gui shots 51530504359: 40 px on the right)",
				pp.Contains("Padding = new Padding(PagePad, 6, PagePad, 12)") && pp.Contains("internal const int PagePad = 8;") && !pp.Contains("Padding = new Padding(24, 6, 16, 12)") && pp.Contains("internal const int PageWidth = MainFormWidth - 2;"));
			Ok("panels: list / paste box scrollbars follow the theme", pp.Contains("if (multi) ProUi.DarkScroll(b);") && pp.Contains("ProUi.DarkScroll(this);") && dlg.Contains("SetWindowTheme(c.Handle, Theme.Dark ? \"DarkMode_Explorer\" : \"Explorer\", null)"));
		}
	}
}
