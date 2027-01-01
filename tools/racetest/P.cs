// 0.11.4-test: آزمون مسابقهٔ دو مرحله‌ای (RaceJudge + RaceProbe). 0.11.5-test: + بودجهٔ ۱۰/۲۰/۳۰ ثانیه/بدون محدودیت، پهنای باند، جریمهٔ گم‌شدن، تساوی.
// REPRO: قبلاً اولین روشِ وصل‌شده برنده بود؛ این آزمون با آن منطق (و با جهش‌های tools/racemutants.ps1) شکست می‌خورد.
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
	static bool Do(Action a) { a(); return true; }
	static void Ok(string name, bool cond, string detail = "")
	{
		Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
		if (!cond) { fail++; if (FailFast) { Console.WriteLine("1 FAILED (RAH_FAILFAST: stopped at the first failure)"); Environment.Exit(1); } }
	}
	/// <summary>Tests-plus: mutant runs (tools/racemutants.ps1) set RAH_FAILFAST=1 — a mutant is killed by its first failing check, so the
	/// run stops there (same verdict, no wait for the slow real-socket probe checks). Normal runs never set it and run every check.</summary>
	static readonly bool FailFast = Environment.GetEnvironmentVariable("RAH_FAILFAST") == "1";
	/// <summary>
	/// 0.12.0-e203: source text for the wiring checks. tools/racemutants.ps1 mutates Engines.cs / MainForm.cs by writing
	/// «rah-src-override.txt» (lines «relative/path=absolute mutated copy») into the mutant's project folder; this test finds it by walking up
	/// from its own bin folder. Normal runs have no such file and read the repo's source.
	/// </summary>
	static string ReadSrc(string root, string rel)
	{
		for (var d = AppDomain.CurrentDomain.BaseDirectory; d != null; d = System.IO.Path.GetDirectoryName(d.TrimEnd('/', '\\')))
		{
			var f = System.IO.Path.Combine(d, "rah-src-override.txt");
			if (!System.IO.File.Exists(f)) continue;
			foreach (var l in System.IO.File.ReadAllLines(f))
			{
				int i = l.IndexOf('=');
				if (i > 0 && l.Substring(0, i).Trim() == rel) return System.IO.File.ReadAllText(l.Substring(i + 1).Trim());
			}
			break;
		}
		return System.IO.File.ReadAllText(System.IO.Path.Combine(root, rel));
	}
	static List<int> Rep(int ms, int n) => Enumerable.Repeat(ms, n).ToList();
	static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

	/// <summary>سرور HTTP/1.1 محلی: هر پاسخ بعد از rttMs؛ silent = هرگز جواب نمی‌دهد.</summary>
	static int Http(int rttMs, bool silent, CancellationToken ct)
	{
		var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
		ct.Register(() => { try { l.Stop(); } catch { } });
		_ = Task.Run(async () =>
		{
			while (!ct.IsCancellationRequested)
			{
				TcpClient c; try { c = await l.AcceptTcpClientAsync(); } catch { return; }
				_ = Task.Run(async () =>
				{
					using var _c = c; var s = c.GetStream(); var buf = new byte[4096]; var acc = new StringBuilder();
					try
					{
						while (true)
						{
							int n = await s.ReadAsync(buf, 0, buf.Length); if (n <= 0) return;
							acc.Append(Encoding.ASCII.GetString(buf, 0, n));
							while (acc.ToString().Contains("\r\n\r\n"))
							{
								var all = acc.ToString(); int e = all.IndexOf("\r\n\r\n"); acc.Clear().Append(all.Substring(e + 4));
								if (silent) { await Task.Delay(-1, ct); return; }
								await Task.Delay(rttMs);
								var resp = Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nConnection: keep-alive\r\n\r\n");
								await s.WriteAsync(resp, 0, resp.Length);
							}
						}
					}
					catch { }
				});
			}
		});
		return ((IPEndPoint)l.LocalEndpoint).Port;
	}

	/// <summary>سرور HTTP/1.1 محلی با بدنهٔ bytes بایتی و سرعت محدود (bytesPerSec؛ ۰ = هرگز جواب نمی‌دهد).</summary>
	static int Bulk(int bytes, int bytesPerSec, CancellationToken ct)
	{
		var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
		ct.Register(() => { try { l.Stop(); } catch { } });
		_ = Task.Run(async () =>
		{
			while (!ct.IsCancellationRequested)
			{
				TcpClient c; try { c = await l.AcceptTcpClientAsync(); } catch { return; }
				_ = Task.Run(async () =>
				{
					using var _c = c; var s = c.GetStream(); var buf = new byte[4096]; var acc = new StringBuilder();
					try
					{
						while (!acc.ToString().Contains("\r\n\r\n")) { int n = await s.ReadAsync(buf, 0, buf.Length); if (n <= 0) return; acc.Append(Encoding.ASCII.GetString(buf, 0, n)); }
						if (bytesPerSec <= 0) { await Task.Delay(-1, ct); return; }
						var h = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {bytes}\r\nConnection: close\r\n\r\n");
						await s.WriteAsync(h, 0, h.Length);
						int chunk = Math.Max(512, bytesPerSec / 20), sent = 0; var data = new byte[chunk];
						while (sent < bytes && !ct.IsCancellationRequested) { int k = Math.Min(chunk, bytes - sent); await s.WriteAsync(data, 0, k); sent += k; await Task.Delay(50, ct); }
					}
					catch { }
				});
			}
		});
		return ((IPEndPoint)l.LocalEndpoint).Port;
	}

	/// <summary>SOCKS5 ساختگی که CONNECT را فوراً تأیید می‌کند (مثل موتورهایی که قبل از اتصال واقعی جواب می‌دهند) و همه را به backend می‌برد.</summary>
	static int Socks(int backend, CancellationToken ct)
	{
		var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
		ct.Register(() => { try { l.Stop(); } catch { } });
		_ = Task.Run(async () =>
		{
			while (!ct.IsCancellationRequested)
			{
				TcpClient c; try { c = await l.AcceptTcpClientAsync(); } catch { return; }
				_ = Task.Run(async () =>
				{
					using var _c = c; var s = c.GetStream(); var b = new byte[300];
					try
					{
						await s.ReadAsync(b, 0, 3); await s.WriteAsync(new byte[] { 5, 0 }, 0, 2);
						int n = await s.ReadAsync(b, 0, 4); int rest = b[3] == 1 ? 6 : b[3] == 4 ? 18 : -1;
						bool dom = rest < 0;
						if (rest < 0) { await s.ReadAsync(b, 0, 1); rest = b[0] + 2; }
						int got = 0; while (got < rest) got += await s.ReadAsync(b, got, rest - got);
						if (dom && Encoding.ASCII.GetString(b, 0, rest - 2) == "blocked.local") { await s.WriteAsync(new byte[] { 5, 5, 0, 1, 0, 0, 0, 0, 0, 0 }, 0, 10); return; }
						await s.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 0 }, 0, 10);
						using var up = new TcpClient(); await up.ConnectAsync(IPAddress.Loopback, backend); var us = up.GetStream();
						var a = s.CopyToAsync(us); var z = us.CopyToAsync(s);
						await Task.WhenAny(a, z);
					}
					catch { }
				});
			}
		});
		return ((IPEndPoint)l.LocalEndpoint).Port;
	}

	static int Main()
	{
		// ── 0.13.0-tunfix (CI 52520540992: engine-kill recovery 57.3 s, gate 5 s; the in-TUN check waited 25-27 s before any next path) ──
		{
			Ok("REPRO tunfix: the recovery's in-TUN check budget is short (6 s, Psiphon 12 s), far below the connect's 25 s / 60 s",
				RecoveryTun.WindowMs(false) == 6000 && RecoveryTun.WindowMs(true) == 12000 && RecoveryTun.BaseMs < PostTun.BaseMs && RecoveryTun.PsiphonMs < PostTun.PsiphonFloorMs,
				$"{RecoveryTun.WindowMs(false)} / {RecoveryTun.WindowMs(true)}");
			Ok("direct/hybrid budgets (OutlineBudget): ready 110/130, trace to the mode deadline 180/150, psiphon 180; recovery SOCKS wait has a helper-engine-only 45 s floor",
				OutlineBudget.ReadyCapSec(false) == 110 && OutlineBudget.ReadyCapSec(true) == 130
				&& OutlineBudget.TraceCapSec(false) == 180 && OutlineBudget.TraceCapSec(true) == 150 && OutlineBudget.PsiphonCapSec == 180
				&& RecoveryTun.SocksWaitMsFor(30000, true) == 45000 && RecoveryTun.SocksWaitMsFor(60000, true) == 60000
				&& RecoveryTun.SocksWaitMsFor(30000, false) == 30000 && RecoveryTun.SocksWaitMsFor(15000, false) == 15000);
			// the recovery with a TUN that never answers: TunDown, TUN removed again, quickly (ordering of EngineRecovery with the hedged check)
			var rev = new List<string>(); var rsw = Stopwatch.StartNew();
			var rec = new EngineRecovery
			{
				StopTun = async () => { await Task.Yield(); rev.Add("stop"); },
				RestartEngine = async (n, c) => { await Task.Yield(); rev.Add("restart"); },
				VerifySocks = async c => { await Task.Yield(); return true; },
				StartTun = async c => { await Task.Yield(); rev.Add("tun"); },
				VerifyTun = c => EngineRecovery.FirstTrueAsync(x => Task.FromResult(false), 50, 100, 300, 2, null, c),
			};
			var ro = rec.RunAsync(new RecoveryBudget(), TimeSpan.FromSeconds(1000), CancellationToken.None).Result;
			Ok("tunfix: a recovered engine whose TUN never answers → TUN down again at the end of the (short) budget, no hang",
				ro == EngineRecovery.Outcome.TunDown && rec.TunDown && string.Join(">", rev) == "stop>restart>tun>stop" && rsw.ElapsedMilliseconds < 3000, $"{ro} {string.Join(">", rev)} {rsw.ElapsedMilliseconds} ms");
			string rootT = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory));
			while (rootT != null && !System.IO.File.Exists(System.IO.Path.Combine(rootT, "src/app/Rah/Engines.cs"))) rootT = System.IO.Path.GetDirectoryName(rootT);
			if (rootT == null) Ok("repo root found for tunfix wiring checks", false);
			else
			{
				string engT = ReadSrc(rootT, "src/app/Rah/Engines.cs").Replace("\r", ""), mfT = ReadSrc(rootT, "src/app/Rah/MainForm.cs").Replace("\r", "");
				int iSt = engT.IndexOf("async Task StartTunAsync(Candidate c, bool irDirect,"), iV4 = engT.IndexOf("internal string[] V4Bypass()");
				Ok("REPRO tunfix wiring: every TUN excludes the method's IPv4 engine endpoints (BPB xray WireGuard) — this engine, hybrid's WARP engines, its upstream",
					iSt > 0 && engT.IndexOf("c.V4Bypass()); // 0.13.0-tunfix", iSt) > iSt && engT.IndexOf("c.V4Bypass()); // 0.13.0-tunfix", iSt) < engT.IndexOf("SingBoxConfig.Build(c.Port", iSt)
					&& iV4 > 0 && engT.IndexOf("all.Add(SingBoxConfig.EngineV4Bypass(a, eps));", iV4) > iV4
					&& engT.IndexOf("foreach (var x in new[] { this }.Concat(warps ?? new Candidate[0]).Concat(upstream != null ? new[] { upstream } : new Candidate[0]))", iV4) > iV4);
				int iDem = mfT.IndexOf("if (o == EngineRecovery.Outcome.TunDown) Tunnel.DemoteAfterDataFail(a, Tunnel.LastRaceSize > 1, NetWatch.UplinkId, log);");
				// kill switch holder: demotion now sits before BOTH exits (held retry and fresh race), so the method is
				// demoted whichever path the failure takes
				Ok("tunfix wiring: a repair whose TUN carried no data demotes the method before the fresh race / held retry (next path first)",
					iDem > 0 && iDem < mfT.IndexOf("_ = AutoReconnect(\"ترمیم موتور نشد\");")
					&& iDem < mfT.IndexOf("KillSwitchPlan.AfterFailure.HoldAndRetry"));
			}
		}
		// ── 0.12.0-proxy-conflict (owner report 2026-12-21): E203 «…VPN/پروکسی دیگری … ببندید» + intermittent no-connect with no other proxy on.
		// Cause: RahVPN's OWN leftovers — the real-IP probe ran before the leftover RahVPN tunnel was cleaned, and engines of another RahVPN
		// folder were never cleaned. Foreign apps (MLM VPN's xray 20085/20808/20809, socksproxy.exe 8123, Tailscale, warp-svc) stay untouched. ──
		{
			const string ours = @"C:\RahVPN-test\0.12.0-conn-time\RahVPN-0.12.0\engines", other = @"C:\RahVPN-test\0.12.0-e203\RahVPN-0.12.0";
			var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ours + @"\rah-outline.exe", other + @"\engines\rah-outline.exe", @"C:\Tools\rah-outline.exe" };
			var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			OwnLeftovers.Kind K(string exe, string name) => OwnLeftovers.Classify(exe, name, ours, files.Contains, live.Contains);
			Ok("own: an engine in our engines folder is ours", K(ours + @"\aether.exe", "aether") == OwnLeftovers.Kind.Ours);
			Ok("own: path compare ignores case and a trailing slash", OwnLeftovers.Classify(ours.ToUpperInvariant() + @"\SING-BOX.EXE", "sing-box", ours + @"\", files.Contains, live.Contains) == OwnLeftovers.Kind.Ours);
			Ok("own: REPRO orphan sing-box of another RahVPN folder (its app closed) is a removable leftover (was ignored → TUN/ports kept)",
				K(other + @"\engines\sing-box.exe", "sing-box") == OwnLeftovers.Kind.OrphanRah && OwnLeftovers.Removable(OwnLeftovers.Kind.OrphanRah));
			live.Add(other);
			Ok("own: engines of another RahVPN folder whose app is running are left alone", K(other + @"\engines\aether.exe", "aether") == OwnLeftovers.Kind.LiveRah && !OwnLeftovers.Removable(OwnLeftovers.Kind.LiveRah));
			live.Clear();
			Ok("own: MLM VPN's xray (20085/20808/20809) is foreign", K(@"C:\Program Files\MLM VPN\core\xray.exe", "xray") == OwnLeftovers.Kind.Foreign && !OwnLeftovers.Removable(OwnLeftovers.Kind.Foreign));
			Ok("own: another app's «engines» folder without rah-outline.exe is foreign", K(@"C:\Program Files\MLM VPN\engines\xray.exe", "xray") == OwnLeftovers.Kind.Foreign);
			Ok("own: a folder with rah-outline.exe but not named «engines» is foreign", K(@"C:\Tools\xray.exe", "xray") == OwnLeftovers.Kind.Foreign);
			Ok("own: unreadable path (other user's / protected process) is foreign", K(null, "sing-box") == OwnLeftovers.Kind.Foreign);
			Ok("own: socksproxy.exe / Tailscale / warp-svc are foreign", K(@"C:\Program Files\socksproxy\socksproxy.exe", "socksproxy") == OwnLeftovers.Kind.Foreign
				&& K(@"C:\Program Files\Tailscale\tailscaled.exe", "tailscaled") == OwnLeftovers.Kind.Foreign && K(@"C:\Program Files\Cloudflare\Cloudflare WARP\warp-svc.exe", "warp-svc") == OwnLeftovers.Kind.Foreign);
			Ok("own: rah-outline from any folder is ours (unchanged)", K(@"D:\old\rah-outline.exe", "rah-outline") == OwnLeftovers.Kind.Ours);
			Ok("own: app-live lookup failing → not killed", OwnLeftovers.Classify(other + @"\engines\xray.exe", "xray", ours, files.Contains, _ => throw new InvalidOperationException()) == OwnLeftovers.Kind.LiveRah);
			Ok("own: marker lookup failing → foreign", OwnLeftovers.Classify(other + @"\engines\xray.exe", "xray", ours, _ => throw new UnauthorizedAccessException(), live.Contains) == OwnLeftovers.Kind.Foreign);
			// REPRO: a leftover RahVPN TUN (previous session) is up; the real-IP probe measures whatever route is current when it starts
			bool tunLeft = true; var ev = new List<string>();
			Func<Task<string>> measure = () => { ev.Add("measure"); return Task.FromResult(tunLeft ? "old-tunnel-exit" : "real-ip"); };
			var got = OwnLeftovers.MeasureAfterCleanup(() => tunLeft, () => { ev.Add("cleanup"); tunLeft = false; }, measure).Result;
			Ok("own: REPRO real IP is measured only after RahVPN's leftover tunnel is gone (was: old tunnel's exit taken for «your real IP» → «close other proxy»)",
				got == "real-ip" && string.Join(">", ev) == "cleanup>measure", got + " " + string.Join(">", ev));
			ev.Clear(); bool cleaned = false;
			got = OwnLeftovers.MeasureAfterCleanup(() => false, () => cleaned = true, measure).Result;
			Ok("own: nothing left → no cleanup (no delay)", !cleaned && got == "real-ip");
			got = OwnLeftovers.MeasureAfterCleanup(() => throw new InvalidOperationException(), () => cleaned = true, measure).Result;
			Ok("own: leftover check failing → cleanup anyway", cleaned);
			string troot = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory));
			while (troot != null && !System.IO.File.Exists(System.IO.Path.Combine(troot, "src/app/Rah/Engines.cs"))) troot = System.IO.Path.GetDirectoryName(troot);
			string te = troot == null ? "" : ReadSrc(troot, "src/app/Rah/Engines.cs").Replace("\r", "");
			Ok("own: app wiring: ConnectAsync measures the real IP after cleaning RahVPN's leftovers (KillStrays + EnsureClean)",
				te.Contains(": OwnLeftovers.MeasureAfterCleanup(() => Leftovers() != null, () => { int k0 = Proc.KillStrays();") && te.Contains("var beforeTask = UnderBlocker ? Task.FromResult<Trace>(null)")
				&& te.Contains(" EnsureClean(log); }, () => TunProbe.RealIpAsync(6000));") && !te.Contains("var beforeTask = TunProbe.RealIpAsync"));
			int uses = 0; for (int i = te.IndexOf("OwnLeftovers.Removable(Whose(x, n))"); i >= 0; i = te.IndexOf("OwnLeftovers.Removable(Whose(x, n))", i + 1)) uses++;
			Ok("own: app wiring: KillStrays and CountOurs both use the own-leftover rule (not «our folder only»)", uses == 2 && !te.Contains("n == \"rah-outline\" || x.MainModule"), $"{uses}");
			Ok("own: app wiring: the rule gets our engines folder, the real file check and the running-app lookup", te.Contains("OwnLeftovers.Classify(exe, n, Paths.Engines, File.Exists, AppLiveIn)"));
			Ok("own: app wiring: an app counts as running only by its own exe folder, never an engine", te.Contains("if (Array.IndexOf(EngineNames, p.ProcessName) >= 0) continue;"));
			// ── 0.13.0-test2 (E404/E405 review): Tor's engines live one / two folders below «engines»; teardown settles before E405; disposals tracked ──
			Ok("own: REPRO tor.exe in engines\\tor is ours (was foreign: a stray tor kept port 10880 and was never killed or counted)", K(ours + @"\tor\tor.exe", "tor") == OwnLeftovers.Kind.Ours);
			Ok("own: REPRO lyrebird.exe in engines\\tor\\pluggable_transports is ours", K(ours + @"\tor\pluggable_transports\lyrebird.exe", "lyrebird") == OwnLeftovers.Kind.Ours);
			Ok("own: tor / lyrebird of another RahVPN folder (its app closed) are orphans", K(other + @"\engines\tor\tor.exe", "tor") == OwnLeftovers.Kind.OrphanRah
				&& K(other + @"\engines\tor\pluggable_transports\lyrebird.exe", "lyrebird") == OwnLeftovers.Kind.OrphanRah);
			Ok("own: Tor Browser's own tor.exe / lyrebird.exe are foreign", K(@"C:\Users\Ali Reza\Desktop\Tor Browser\Browser\TorBrowser\Tor\tor.exe", "tor") == OwnLeftovers.Kind.Foreign
				&& K(@"C:\Users\Ali Reza\Desktop\Tor Browser\Browser\TorBrowser\Tor\PluggableTransports\lyrebird.exe", "lyrebird") == OwnLeftovers.Kind.Foreign);
			Ok("own: only tor / lyrebird get the Tor layout (a sing-box in engines\\tor, a lyrebird not under tor, a tor in pluggable_transports are foreign)",
				K(ours + @"\tor\sing-box.exe", "sing-box") == OwnLeftovers.Kind.Foreign && K(ours + @"\pluggable_transports\lyrebird.exe", "lyrebird") == OwnLeftovers.Kind.Foreign
				&& K(ours + @"\tor\pluggable_transports\tor.exe", "tor") == OwnLeftovers.Kind.Foreign && K(ours + @"\other\pluggable_transports\lyrebird.exe", "lyrebird") == OwnLeftovers.Kind.Foreign);
			Ok("own: Tor layout ignores case", K(ours + @"\TOR\Pluggable_Transports\LYREBIRD.EXE", "LYREBIRD") == OwnLeftovers.Kind.Ours && K(ours + @"\Tor\tor.exe", "Tor") == OwnLeftovers.Kind.Ours);
			Ok("own: app wiring: tor and lyrebird are engine names (KillStrays / CountOurs see them)", te.Contains("\"xray\", \"warpscout\", \"tor\", \"lyrebird\" };"));
			{
				int slept = 0, looks = 0; var seq = new Queue<string>(new[] { "1 موتور", "کارت RahVPN", null });
				string Left() { looks++; return seq.Count > 0 ? seq.Dequeue() : null; }
				var r = OwnLeftovers.Settle(Left, () => false, ms => slept += ms, 4000, 15000, 250);
				Ok("settle: REPRO a slow but normal teardown (adapter gone after 0.5 s) is clean, no E405 (was reported at the first look)", r == null && slept == 500 && looks == 3, $"{r} {slept} {looks}");
				slept = 0; r = OwnLeftovers.Settle(() => "کارت RahVPN", () => false, ms => slept += ms, 4000, 15000, 250);
				Ok("settle: still left after the grace → reported, waited exactly the grace", r == "کارت RahVPN" && slept == 4000, $"{r} {slept}");
				slept = 0; int busyFor = 6000; r = OwnLeftovers.Settle(() => slept < 7000 ? "2 موتور" : null, () => slept < busyFor, ms => slept += ms, 4000, 15000, 250);
				Ok("settle: our own disposals still running → keeps waiting past the grace until they finish", r == "2 موتور" && slept == 6000, $"{r} {slept}");
				slept = 0; r = OwnLeftovers.Settle(() => "1 موتور", () => true, ms => slept += ms, 4000, 15000, 250);
				Ok("settle: pending disposals never finishing → capped", r == "1 موتور" && slept == 15000, $"{r} {slept}");
				slept = 0; r = OwnLeftovers.Settle(() => null, () => true, ms => slept += ms, 4000, 15000, 250);
				Ok("settle: clean at once → no wait at all", r == null && slept == 0);
				slept = 0; r = OwnLeftovers.Settle(() => throw new InvalidOperationException(), () => throw new InvalidOperationException(), ms => slept += ms, 4000, 15000, 250);
				Ok("settle: a failing check counts as left (waits the grace only)", r == "?" && slept == 4000, $"{r} {slept}");
			}
			Ok("own: app wiring: EnsureClean settles (grace + our disposals) before its first E405",
				te.Contains("var left = OwnLeftovers.Settle(Leftovers, () => Cleanup.Busy, Thread.Sleep, TunTeardown.GraceMs, 15000, 250);") && !te.Contains("		var left = Leftovers();\n		if (left == null) return true;"));
			Ok("own: app wiring: REPRO every background disposal is tracked (TunGate drop, unused backups, early drops, race losers) — none fire-and-forget",
				!te.Contains("Task.Run(() => Cleanup.DisposeAll(") && te.Contains("Drop = c => { dropped.Add(c); if (active == c) active = null; Cleanup.Background(new[] { c }, 15000); },")
				&& te.Contains("if (unused.Count > 0) Cleanup.Background(unused, 15000);") && te.Contains("earlyJobs.Add(Cleanup.Background(l, 15000));") && te.Contains("pendingCleanup = Cleanup.Track(Task.Run(async () =>"));
			Ok("own: app wiring: a race, a connect and a teardown wait for our own disposals before counting strays (E404)",
				te.Contains("await Task.WhenAny(Task.WhenAll(pendingCleanup, Cleanup.Pending()), Task.Delay(15000, ct));")
				&& te.Contains("try { await Task.WhenAny(Cleanup.Pending(), Task.Delay(15000)); } catch { } // 0.13.0-test2: a reconnect waits")
				&& te.Contains("try { Cleanup.Pending().Wait(15000); } catch { } // 0.13.0-test2: our own background disposals are not strays (E404)\n		int k = Proc.KillStrays();"));
		}
		// ── 0.12.0-scan-window (field log 2026-12-21, scan time 10 s: BPB / warpscout scans 11–14 s, pick at 9.5 s; wg-nat64-fi TUN 0/3) ──
		{
			Ok("scan window: 10 s → endpoints to the engines by 6.2 s (65 % of the pick at 9.5 s)", ScanWindow.DeliverByMs(ScanLevel.For(10)) == 6175, $"{ScanWindow.DeliverByMs(ScanLevel.For(10))}");
			Ok("scan window: 20 / 30 s scale with the scan time", ScanWindow.DeliverByMs(ScanLevel.For(20)) == 12675 && ScanWindow.DeliverByMs(ScanLevel.For(30)) == 19175);
			Ok("scan window: unlimited scan time → no window (scans unchanged)", ScanWindow.DeliverByMs(ScanLevel.For(0)) == null && ScanWindow.LeftMs(ScanLevel.For(0), 5000) == null);
			Ok("scan window: a scan's share = what is left of the window when its turn comes", ScanWindow.LeftMs(ScanLevel.For(10), 100) == 6075 && ScanWindow.LeftMs(ScanLevel.For(10), 2000) == 4175);
			Ok("scan window: a late turn still gets the minimum (it hands over at its first answer)", ScanWindow.LeftMs(ScanLevel.For(10), 6100) == ScanWindow.MinLeftMs && ScanWindow.LeftMs(ScanLevel.For(10), 20000) == ScanWindow.MinLeftMs && ScanWindow.MinLeftMs == 3000);
			var b10 = RaceBudget.Of(10, 0, true);
			Ok("scan window: REPRO — the window ends early enough for an engine to connect (≥ 3 s) before the full-scan pick", ScanWindow.DeliverByMs(ScanLevel.For(10)).Value + 3000 <= b10.PickNotBefore.TotalMilliseconds, $"{b10.PickNotBefore.TotalMilliseconds}");
			string sroot = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory));
			while (sroot != null && !System.IO.File.Exists(System.IO.Path.Combine(sroot, "src/app/Rah/Engines.cs"))) sroot = System.IO.Path.GetDirectoryName(sroot);
			if (sroot == null) Ok("scan window: repo root found", false);
			else
			{
				string eng = ReadSrc(sroot, "src/app/Rah/Engines.cs").Replace("\r", "");
				Ok("scan window wiring: each race's window from the scan time and the race clock", eng.Contains("Func<int?> Window = () => ScanWindow.LeftMs(lv, clock.ElapsedMilliseconds);"));
				Ok("scan window wiring: BPB gets the window and hands endpoints over early", eng.Contains("turn: Turn(ScanGate.Bpb), window: Window, onEarly: e => bpbFirst.TrySetResult(e));")
					&& eng.Contains("_ = Candidate.Bpb.ContinueWith(t => bpbFirst.TrySetResult(t.Status == TaskStatus.RanToCompletion ? t.Result : null), TaskScheduler.Default);"));
				Ok("scan window wiring: WireGuard takes the early BPB hand-over", eng.Contains("var b = BpbFirst ?? Bpb;") && eng.Contains("if (await Task.WhenAny(b, Task.Delay(BpbPlan.WaitMs(Level), ct)) == b) o = b.Result;"));
				Ok("scan window wiring: BPB NAT64 and warpscout get the window", eng.Contains("onGateway: (cc, o) => n64Board.Set(cc, o), window: Window); }") && eng.Contains("Turn(ScanGate.Warpscout), kr => wsBoard.Set(kr.Key, kr), Window); }"));
				Ok("scan window wiring: early BPB task reset per race", eng.Contains("Candidate.Bpb = null; Candidate.BpbFirst = null;"));
				// B: the IPv6 endpoints our engines dial over NAT64 stay outside the TUN (REPRO: only Direct NAT64 excluded its /96s)
				Ok("NAT64 bypass wiring: TUN excludes every engine IPv6 endpoint of the method (+ Direct's /96s)", eng.Contains("string[] v6Exclude = SingBoxConfig.MergeExcludes(engineDirect && c.Nat64Active ? Methods.Nat64Book.Select(x => x.Prefix + \"/96\").ToArray() : null, c.V6Bypass(),")
					&& eng.Contains("(c.Ghost || c.GhostBranch) && c.GhostPeerExclude != null ? new[] { c.GhostPeerExclude } : null"));
				Ok("NAT64 bypass wiring: the method, hybrid's WARP engines and the upstream all count", eng.Contains("foreach (var x in new[] { this }.Concat(warps ?? new Candidate[0]).Concat(upstream != null ? new[] { upstream } : new Candidate[0]))")
					&& eng.Contains("all.Add(SingBoxConfig.EngineV6Bypass(a, eps, Nat64PrefixOf(x.Name)));"));
				Ok("NAT64 bypass wiring: xray's BPB endpoints kept when it runs on them, dropped when back on aether", eng.Contains("bpbEps = o.Endpoints.Take(BpbWarp.EngineEndpoints).ToArray();") && eng.Contains("if (OnBpb) bpbEps = null;"));
				Ok("NAT64 bypass wiring: gateway of wg-nat64 / masque-nat64 / hybrid-wg-nat64 methods", eng.Contains("@\"^(?:hybrid-)?(?:wg|masque)-nat64-([a-z0-9]+)$\"") && eng.Contains("RoutePlan.Nat64Prefixes.FirstOrDefault(g => g.Cc == m.Groups[1].Value).Prefix"));
			}
		}
		// ── 0.12.0-throttle (field log 2026-12-21, build 2b0ce7c): scanners crowd each other; MASQUE→WireGuard fallback counted the scan ──
		{
			bool Done(Task t, int ms = 1000) { try { return t.Wait(ms); } catch (AggregateException) { return t.IsCompleted; } }
			// REPRO Auto, fresh scan: BPB, warpscout and BPB NAT64 all probed at once (BPB NAT64 fi 5 answered in Masque mode, 0 in Auto)
			var g = new ScanGate();
			g.Plan(ScanGate.Bpb, ScanGate.Priority(ScanGate.Bpb, Mode.Auto)); g.Plan(ScanGate.Warpscout, ScanGate.Priority(ScanGate.Warpscout, Mode.Auto)); g.Plan(ScanGate.BpbNat64, ScanGate.Priority(ScanGate.BpbNat64, Mode.Auto));
			var n64 = g.EnterAsync(ScanGate.BpbNat64, CancellationToken.None);
			var bpb = g.EnterAsync(ScanGate.Bpb, CancellationToken.None);
			var ws = g.EnterAsync(ScanGate.Warpscout, CancellationToken.None);
			Ok("throttle: REPRO Auto — at most ScanGate.Cap (2) fresh scans probe at once; the third waits", Done(bpb) && Done(ws) && !Done(n64, 200) && g.Active == 2 && ScanGate.Cap == 2, $"active {g.Active}");
			bpb.Result.Dispose();
			Ok("throttle: the waiting scan starts as soon as one finishes", Done(n64) && g.Active == 2 && g.Peak == 2, $"active {g.Active} peak {g.Peak}");
			bpb.Result.Dispose(); // idempotent: a second Dispose frees nothing more
			Ok("throttle: a slot is freed once", g.Active == 2, $"active {g.Active}");
			ws.Result.Dispose(); n64.Result.Dispose();
			Ok("throttle: all done → nothing active", g.Active == 0);
			// the mode's own scanner goes first: a later-priority scan does not jump ahead of one that has not started yet
			var g2 = new ScanGate();
			g2.Plan(ScanGate.Warpscout, ScanGate.Priority(ScanGate.Warpscout, Mode.Masque)); g2.Plan(ScanGate.Bpb, ScanGate.Priority(ScanGate.Bpb, Mode.Masque));
			var early = g2.EnterAsync(ScanGate.Bpb, CancellationToken.None);
			Ok("throttle: a lower-priority scan waits while the mode's first scanner has not started", !Done(early, 200));
			var first = g2.EnterAsync(ScanGate.Warpscout, CancellationToken.None);
			Ok("throttle: once it started, the next one runs beside it (cap 2)", Done(first) && Done(early) && g2.Active == 2);
			first.Result.Dispose(); early.Result.Dispose();
			var g3 = new ScanGate(); g3.Plan(ScanGate.Bpb, 0); g3.Plan(ScanGate.Warpscout, 1);
			var w3 = g3.EnterAsync(ScanGate.Warpscout, CancellationToken.None);
			g3.Done(ScanGate.Bpb); // BPB had this network's cache: no scan
			Ok("throttle: a cached scanner (Done without a scan) never holds the others back", Done(w3) && g3.Active == 1);
			w3.Result.Dispose();
			Ok("throttle: priorities — Masque: warpscout first; Auto/WireGuard: BPB first; BPB NAT64 last",
				ScanGate.Priority(ScanGate.Warpscout, Mode.Masque) < ScanGate.Priority(ScanGate.Bpb, Mode.Masque) && ScanGate.Priority(ScanGate.Bpb, Mode.Masque) < ScanGate.Priority(ScanGate.BpbNat64, Mode.Masque)
				&& ScanGate.Priority(ScanGate.Bpb, Mode.Auto) < ScanGate.Priority(ScanGate.Warpscout, Mode.Auto) && ScanGate.Priority(ScanGate.Warpscout, Mode.Auto) < ScanGate.Priority(ScanGate.BpbNat64, Mode.Auto)
				&& ScanGate.Priority(ScanGate.Bpb, Mode.WireGuard) < ScanGate.Priority(ScanGate.BpbNat64, Mode.WireGuard));
			// Masque mode: BPB NAT64 serves only the delayed WireGuard fallback → it starts after warpscout is done, even with a free slot
			var g4 = new ScanGate();
			g4.Plan(ScanGate.Warpscout, 0); g4.Plan(ScanGate.BpbNat64, 2, true);
			var p4 = g4.EnterAsync(ScanGate.Warpscout, CancellationToken.None);
			var f4 = g4.EnterAsync(ScanGate.BpbNat64, CancellationToken.None);
			Ok("throttle: a fallback-only scan waits for the primary's scan even with a free slot", Done(p4) && !Done(f4, 200) && g4.Active == 1);
			p4.Result.Dispose();
			Ok("throttle: …and starts when the primary's scan is done", Done(f4));
			f4.Result.Dispose();
			var cts5 = new CancellationTokenSource(); var other = new ScanGate(1); other.Plan("a", 0); other.Plan("b", 1); other.Plan("c", 2);
			var a5 = other.EnterAsync("a", CancellationToken.None); var b5 = other.EnterAsync("b", cts5.Token); var c5 = other.EnterAsync("c", CancellationToken.None); cts5.Cancel();
			bool threw = false; try { b5.Wait(1000); } catch (AggregateException) { threw = true; }
			Done(a5); a5.Result.Dispose();
			Ok("throttle: a cancelled wait throws and frees its turn (the next scan gets it)", threw && b5.IsCanceled && Done(c5) && other.Active == 1, $"active {other.Active}");
			Ok("throttle: an unplanned scanner enters at once (tests, other callers)", Done(new ScanGate(1).EnterAsync("never-planned", CancellationToken.None)));
			var g6 = new ScanGate(1, 300); g6.Plan("p", 0); g6.Plan("q", 1);
			var q6 = g6.EnterAsync("q", CancellationToken.None);
			Ok("throttle: a planned scanner that never shows up blocks nobody past MaxWaitMs", Done(q6, 2000) && ScanGate.MaxWaitMs <= 30000);
			var g7 = new ScanGate(); g7.Plan("s", 0);
			var st = g7.Started("s"); var quiet = g7.QuietAsync(5000, CancellationToken.None);
			Ok("throttle: Started/Quiet wait while the scan is planned", !Done(st, 100) && !Done(quiet, 100));
			var s7 = g7.EnterAsync("s", CancellationToken.None);
			Ok("throttle: Started completes when the scan gets its turn (consumers count their wait from here)", Done(st) && !Done(quiet, 100));
			s7.Result.Dispose();
			Ok("throttle: Quiet completes when every planned scan is done (ByeDPI strategy search starts then)", Done(quiet));
			var g8 = new ScanGate(); g8.Plan("s", 0); var sw8 = Stopwatch.StartNew();
			g8.QuietAsync(300, CancellationToken.None).Wait(3000);
			Ok("throttle: Quiet never waits past its cap", sw8.ElapsedMilliseconds < 1500 && ScanGate.QuietMaxMs <= 10000, $"{sw8.ElapsedMilliseconds} ms");
			// cached endpoints first: a cached key is usable before the other keys' scans end
			var board = new ScanBoard<string>();
			var fi = board.For("masque-nat64-fi"); var de = board.For("masque-nat64-de");
			board.Set("masque-nat64-fi", "cached");
			Ok("throttle: REPRO a cached key's result is there at once (masque-nat64-fi waited 6 s for de/uk scans)", Done(fi, 100) && fi.Result == "cached" && !Done(de, 100));
			board.Close();
			Ok("throttle: when the scanner ends, keys without a result get none (null)", Done(de, 100) && de.Result == null && Done(board.For("later"), 100) && board.For("later").Result == null);
			// REPRO fallback timer: log 10:08:10 → warpscout fi done 14.7 s, fallback fired at 15 s, MASQUE connected at 17.1 s
			Ok("throttle: REPRO fallback does not fire while the primary is still scanning", !FallbackClock.Due(15, 15.0, new double?[] { 6.2, null, 6.2 }, 60));
			Ok("throttle: REPRO fallback does not fire 15 s from the race start when the scan ended at 14.7 s", !FallbackClock.Due(15, 17.1, new double?[] { 6.2, 14.7, 6.2 }, 60));
			Ok("throttle: fallback fires 15 s after the last primary scan ended", FallbackClock.Due(15, 29.8, new double?[] { 6.2, 14.7, 6.2 }, 60) && !FallbackClock.Due(15, 29.6, new double?[] { 6.2, 14.7, 6.2 }, 60));
			Ok("throttle: cached primaries (scan done at once) → fallback at its usual 15 s", FallbackClock.Due(15, 15.4, new double?[] { 0.3, 0.3, 0.3 }, 60) && !FallbackClock.Due(15, 14.9, new double?[] { 0.3, 0.3, 0.3 }, 60));
			Ok("throttle: a primary that never reports cannot hold the fallback back past its cap", FallbackClock.Due(15, 75.1, new double?[] { null }, 60) && !FallbackClock.Due(15, 74.0, new double?[] { null }, 60)
				&& FallbackClock.Due(15, 75.1, new double?[] { 70 }, 60));
			Ok("throttle: no primaries → the fallback's own delay", FallbackClock.Due(15, 15, new double?[0], 60) && !FallbackClock.Due(15, 14, new double?[0], 60));
			// REPRO ping: «پینگ: masque-nat64-fi جواب نداد» although the ping was never awaited (no ping wait left after the cap)
			Ok("throttle: REPRO an unfinished ping is «not measured», not «no answer»", RaceJudge.PingResult(false, -1) == RaceJudge.PingNotMeasured && RaceJudge.PingText(RaceJudge.PingNotMeasured) == RaceJudge.PingNotMeasuredText
				&& !RaceJudge.PingNotMeasuredText.Contains("جواب نداد"));
			Ok("throttle: a finished ping keeps its value (-1 = really no answer)", RaceJudge.PingResult(true, -1) == -1 && RaceJudge.PingResult(true, 123) == 123 && RaceJudge.PingText(-1) == null && RaceJudge.PingText(123) == null);
			var jn = new RaceJudge(false); var en1 = jn.Connected("masque-nat64-fi", true, S(17)); en1.Ping = RaceJudge.PingNotMeasured; var en2 = jn.Connected("wg-nat64-fi", true, S(17.5)); en2.Ping = 300;
			Ok("throttle: an unmeasured ping sorts like an unknown one (never ahead of a measured ping)", jn.PingWinner(new List<RaceJudge.Entry> { en1, en2 }) == en2);
			// wiring (source checks; mutated by tools/racemutants.ps1 'eng' / 'wsscan' / 'bpbscan')
			string troot = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory));
			while (troot != null && !System.IO.File.Exists(System.IO.Path.Combine(troot, "src/app/Rah/Engines.cs"))) troot = System.IO.Path.GetDirectoryName(troot);
			string te = troot == null ? "" : ReadSrc(troot, "src/app/Rah/Engines.cs").Replace("\r", "");
			string tw = troot == null ? "" : ReadSrc(troot, "src/app/Rah/WarpscoutScan.cs").Replace("\r", "");
			string tb = troot == null ? "" : ReadSrc(troot, "src/app/Rah/BpbWarpScan.cs").Replace("\r", "");
			Ok("throttle wiring: RaceAsync plans every scanner on one gate before any turn is given",
				te.Contains("gate.Plan(ScanGate.Bpb, ScanGate.Priority(ScanGate.Bpb, mode));") && te.Contains("gate.Plan(ScanGate.Warpscout, ScanGate.Priority(ScanGate.Warpscout, mode));")
				&& te.Contains("gate.Plan(ScanGate.BpbNat64, ScanGate.Priority(ScanGate.BpbNat64, mode), n64FallbackOnly);")
				&& te.IndexOf("plannedAll.TrySetResult(true);") > te.IndexOf("gate.Plan(ScanGate.Warpscout,") && te.Contains("await plannedAll.Task.ConfigureAwait(false); return await gate.EnterAsync(scanner, t)"));
			Ok("throttle wiring: each scanner takes its turn and frees it when it ends",
				te.Contains("turn: Turn(ScanGate.Bpb), window: Window, onEarly: e => bpbFirst.TrySetResult(e)); } finally { gate.Done(ScanGate.Bpb); }") && te.Contains("turn: Turn(ScanGate.BpbNat64), onGateway: (cc, o) => n64Board.Set(cc, o), window: Window); }")
				&& te.Contains("finally { gate.Done(ScanGate.BpbNat64); n64Board.Close(); }") && te.Contains("Turn(ScanGate.Warpscout), kr => wsBoard.Set(kr.Key, kr), Window); }") && te.Contains("finally { gate.Done(ScanGate.Warpscout); wsBoard.Close(); }"));
			Ok("throttle wiring: BPB NAT64 that only serves the MASQUE fallback is fallback-only",
				te.Contains("n64FallbackOnly = planned.Any(c => c.BpbNat64Cc != null) && planned.Where(c => c.BpbNat64Cc != null).All(c => c.FallbackNote != null);"));
			Ok("throttle wiring: scanners probe only in their turn; cache hits never wait",
				tw.Contains("var slot = turn == null || run.Count == 0 ? null : await turn(ct).ConfigureAwait(false);") && tw.Contains("finally { slot?.Dispose(); }")
				&& tw.IndexOf("await turn(") > tw.IndexOf("if (toScan.Count == 0) return o;")
				&& tb.Split(new[] { "using var slot = turn == null ? null : await turn(ct).ConfigureAwait(false);" }, StringSplitOptions.None).Length == 3
				&& tb.IndexOf("await turn(") > tb.IndexOf("if (!fresh && Cached(uplinkId) is Outcome cached)") && tb.LastIndexOf("await turn(") > tb.IndexOf("if (todo.Count == 0) { r.Ms = sw.ElapsedMilliseconds; return r; }"));
			Ok("throttle wiring: per-key results as soon as known (cache hit at once, scan when its job ends)",
				tw.Contains("Sni = o.Sni }; onKey?.Invoke(kc);") && tw.Contains("			if (!early) onKey?.Invoke(kr); // 0.12.0-scan-window: an early hand-over already went to the engine\n") && tb.Contains("r.ByCc[g.Cc] = c; onGateway?.Invoke(g.Cc, c);") && tb.Contains("r.ByCc[g.Cc] = o; onGateway?.Invoke(g.Cc, o);"));
			Ok("throttle wiring: MASQUE / WireGuard-on-NAT64 engines take their own key's result and count their wait from the scan's turn",
				te.Contains("var key = board.For(WsKey);") && te.Contains("await Task.WhenAny(key, Gate?.Started(ScanGate.Warpscout) ?? Task.CompletedTask).ConfigureAwait(false);")
				&& te.Contains("var g = Nat64Board.For(BpbNat64Cc);") && te.Contains("await Task.WhenAny(g, Gate?.Started(ScanGate.BpbNat64) ?? Task.CompletedTask).ConfigureAwait(false);")
				&& te.Contains("await Task.WhenAny(b, Gate?.Started(ScanGate.Bpb) ?? Task.CompletedTask).ConfigureAwait(false);"));
			Ok("throttle wiring: the fallback waits on FallbackClock (primaries' scan end), the race logs it when it really starts",
				te.Contains("if (FallbackNote != null && Primaries != null) { await WaitFallbackAsync(ct); Stage = null; sw.Restart(); }")
				&& te.Contains("ScanReadyAt = RaceClock?.Elapsed.TotalSeconds ?? 0;") && te.Contains("c.Primaries = all.Where(p => p.FallbackNote == null).ToList();")
				&& te.Contains("!fbNoted.Contains(x.FallbackNote) && x.FallbackStarted)") && te.Contains("Candidate.RaceClock = clock;"));
			Ok("throttle wiring: ByeDPI strategy search starts when the scans are quiet (capped)", te.Contains("if (!Hybrid && Gate != null) { Stage = \"منتظر پایان اسکن نشانی‌ها\"; await Gate.QuietAsync(ScanGate.QuietMaxMs, ct);"));
			Ok("throttle wiring: phase-1 ping log says «not measured» for a ping still in flight",
				te.Contains("kv.Key.Ping = RaceJudge.PingResult(kv.Value.Task.Status == TaskStatus.RanToCompletion,") && te.Contains("kv.Value.Best") && RaceJudge.PingResult(false, 123) == 123 && te.Contains("{RaceJudge.PingText(e.Ping) ?? Latency.Format(e.Ping)}"));
		}
		// ── REPRO: اولین وصل‌شده کند است، سومی سریع؛ برنده باید سریع‌ترین باشد ──
		{
			// 0.13.0-test2: quick scan (default) = first good method wins at once; the comparison below is the chosen full scan
			var q = new RaceJudge(false); q.Connected("gool", false, S(1));
			Ok("REPRO 0.13.0-test2 quick scan (default): phase 1 ends at the first connect (first good method wins, no 9 s minimum)", q.Phase1End == S(1) && q.Budget.Finalists == 1, q.Phase1End?.ToString());
			var j = new RaceJudge(false, RaceBudget.Of(30, 0, true));
			var slow = j.Connected("gool", false, S(1)); slow.Ping = 450;
			var fast = j.Connected("wg", false, S(6)); fast.Ping = 90;
			var mid = j.Connected("masque", false, S(7)); mid.Ping = 120;
			Ok("full scan: phase 1 keeps the others trying (3 families → to 20.5 s) even when one connects at 1 s", j.Phase1End == TimeSpan.FromSeconds(20.5), j.Phase1End?.ToString());
			var f = j.PickFinalists();
			Ok("finalists = top 3 by ping", f.Count == 3 && f[0] == fast && f[1] == mid && f[2] == slow, string.Join(",", f.Select(e => e.Name)));
			j.Scored(slow, Rep(420, 12)); j.Scored(fast, Rep(110, 14)); j.Scored(mid, Rep(140, 13));
			var w = j.Winner(f);
			Ok("REPRO winner is the fastest, not the first connected", w == fast, w?.Name);
		}
		// ── یک بهترین برای هر خانواده (WireGuard: wg / wg-nat64 / wg-psiphon) ──
		{
			var j = new RaceJudge(false, RaceBudget.Of(30, 0, true));
			var a = j.Connected("wg", false, S(2)); a.Ping = 300;
			var b = j.Connected("wg-nat64-de", true, S(3)); b.Ping = 80;
			var c = j.Connected("wg-psiphon", true, S(4)); c.Ping = 200;
			var d = j.Connected("masque-h3", false, S(5)); d.Ping = 250;
			var e = j.Connected("warp-psiphon", true, S(5)); e.Ping = 100;
			var g = j.Connected("psiphon-cdn", true, S(8)); g.Ping = 400;
			var h = j.Connected("direct-pure", false, S(8)); h.Ping = 500;
			var f = j.PickFinalists();
			Ok("family grouping", RaceJudge.Family("wg-nat64-de") == "WireGuard" && RaceJudge.Family("warp-psiphon") == "MASQUE" && RaceJudge.Family("gool-classic") == "Gool" && RaceJudge.Family("direct-psiphon") == "Direct" && RaceJudge.Family("direct-nat64") == "Direct");
			Ok("one best per family, then top 3", f.Count == 3 && f[0] == b && f[1] == e && f[2] == g, string.Join(",", f.Select(x => x.Name)));
		}
		// ── هیچ‌کس تا ۹ ثانیه وصل نشد: ۳ ثانیه بعد از اولی ──
		{
			var j = new RaceJudge(false);
			Ok("no phase1 end before any connect", j.Phase1End == null);
			j.Connected("psiphon", true, S(12));
			Ok("late first connect → picked at once (quick scan: first good method wins)", j.Phase1End == S(12), j.Phase1End?.ToString());
			var j2 = new RaceJudge(false); j2.Connected("psiphon", true, S(20));
			Ok("30 s budget: first connect after the 18 s phase-1 cap ends phase 1 at once", j2.Phase1End == S(20), j2.Phase1End?.ToString());
		}
		// ── پایداری: کم‌تأخیر ولی پرخطا می‌بازد ──
		{
			var j = new RaceJudge(false);
			var flaky = j.Connected("wg", false, S(1)); flaky.Ping = 50;
			var steady = j.Connected("masque", false, S(2)); steady.Ping = 70;
			var fl = new List<int> { 60, -1, 55, -1, -1, 58, -1, -1 };
			j.Scored(flaky, fl); j.Scored(steady, Rep(150, 10));
			Ok("flaky (<60% ok) is unstable", !flaky.Stable && steady.Stable);
			Ok("stable beats flaky", j.Winner(new List<RaceJudge.Entry> { flaky, steady }) == steady);
			double jit = RaceJudge.DelayScore(new List<int> { 100, 100, 100, 100, 100, 100, 100, 100, 100, 900 }, out _, out int med);
			double calm = RaceJudge.DelayScore(Rep(160, 10), out _, out _);
			Ok("jitter is penalised", med == 100 && jit > calm, $"jit={jit} calm={calm}");
			Ok("one lost request costs more than a few ms", RaceJudge.DelayScore(new List<int> { 100, 100, 100, 100, 100, 100, 100, 100, 100, -1 }, out _, out _) > RaceJudge.DelayScore(Rep(120, 10), out _, out _));
			Ok("no samples = unstable", double.IsPositiveInfinity(RaceJudge.DelayScore(new List<int>(), out _, out _)));
		}
		// ── همه ناپایدار: بهترین پینگ ──
		{
			var j = new RaceJudge(false);
			var a = j.Connected("wg", false, S(1)); a.Ping = 300;
			var b = j.Connected("masque", false, S(2)); b.Ping = 90;
			j.Scored(a, Rep(-1, 4)); j.Scored(b, Rep(-1, 4));
			Ok("all unstable → best ping", j.Winner(new List<RaceJudge.Entry> { a, b }) == b);
		}
		// ── خودکار: خروجی غیرایرانی تا ۱٫۵ برابر ──
		{
			var j = new RaceJudge(true);
			var ir = j.Connected("wg", false, S(1)); ir.Ping = 60;
			var fo = j.Connected("wg-psiphon", true, S(3)); fo.Ping = 200;
			Ok("auto: foreign variant competes as its own group", ir.Group != fo.Group);
			j.Scored(ir, Rep(100, 10)); j.Scored(fo, Rep(140, 10));
			Ok("auto: foreign within 1.5x wins", j.Winner(new List<RaceJudge.Entry> { ir, fo }) == fo);
			j.Scored(fo, Rep(500, 10));
			Ok("auto: foreign 5x slower loses", j.Winner(new List<RaceJudge.Entry> { ir, fo }) == ir);
			var k = new RaceJudge(false);
			var x = k.Connected("wg", false, S(1)); var y = k.Connected("wg-psiphon", true, S(2));
			k.Scored(x, Rep(100, 10)); k.Scored(y, Rep(140, 10));
			Ok("manual mode: no foreign bonus", k.Winner(new List<RaceJudge.Entry> { x, y }) == x);
		}
		// ── 0.11.6 REPRO (گزارش کاربر): خروجی ایران فقط چون سریع‌تر است برنده می‌شد ──
		{
			// ۱) WireGuard ایران (میانه ۹۰) در برابر WARP+Psiphon آلمان (میانه ۲۲۰): با ۱٫۵ برابر (۱۳۵) ایران می‌برد؛ حالا خارجی
			var j = new RaceJudge(true);
			var ir = j.Connected("wg", false, S(1)); ir.Ping = 60;
			var fo = j.Connected("warp-psiphon", true, S(4)); fo.Ping = 210;
			j.Scored(ir, Rep(90, 10), 256000, 300); j.Scored(fo, Rep(220, 10), 256000, 600);
			Ok("REPRO 0.11.6: a reasonably close foreign exit beats a faster Iranian one", j.Winner(new List<RaceJudge.Entry> { ir, fo }) == fo, $"ir={ir.Score:0} fo={fo.Score:0}");
			// ۲) خارجی‌ها پینگ بالاتری دارند و قبلاً به مرحلهٔ ۲ نمی‌رسیدند (سه نامزد = سه خانوادهٔ ایرانیِ سریع‌تر)
			var k = new RaceJudge(true, RaceBudget.Of(30, 0, true));
			var a = k.Connected("wg", false, S(1)); a.Ping = 50;
			var b = k.Connected("masque", false, S(1.5)); b.Ping = 70;
			var c = k.Connected("gool", false, S(2)); c.Ping = 80;
			var d = k.Connected("psiphon", true, S(5)); d.Ping = 240;
			var f = k.PickFinalists();
			Ok("REPRO 0.11.6: the best foreign exit always reaches phase 2 in auto", f.Count == 3 && f.Contains(d) && f.Contains(a) && f.Contains(b), string.Join(",", f.Select(e => e.Name)));
			var m = new RaceJudge(false);
			var a2 = m.Connected("wg", false, S(1)); a2.Ping = 50; var b2 = m.Connected("masque", false, S(1)); b2.Ping = 70;
			var c2 = m.Connected("gool", false, S(1)); c2.Ping = 80; var d2 = m.Connected("psiphon", true, S(1)); d2.Ping = 240;
			Ok("manual mode: finalists by ping only", !m.PickFinalists().Contains(d2));
			// ۳) بدون مرحلهٔ ۲ (یک نامزد / وقت نماند): قبلاً همیشه کمترین پینگ
			Ok("REPRO 0.11.6: pick without phase 2 still prefers a close foreign exit", k.PingWinner(new List<RaceJudge.Entry> { a, d }) == d);
			var far = k.Connected("psiphon-cdn", true, S(6)); far.Ping = 900;
			Ok("pick without phase 2: a far foreign exit does not win", k.PingWinner(new List<RaceJudge.Entry> { a, far }) == a);
			Ok("pick without phase 2, manual: best ping", m.PingWinner(new List<RaceJudge.Entry> { a2, d2 }) == a2);
			// ۴) «خارجی» از خروجی واقعی
			Ok("foreign from the real exit: WARP with a German exit is foreign, Psiphon with an IR exit is not, unknown keeps the method label",
				RaceJudge.IsForeignExit(false, "DE") && !RaceJudge.IsForeignExit(true, "IR") && RaceJudge.IsForeignExit(true, null) && !RaceJudge.IsForeignExit(false, ""));
		}
		// ── 0.11.6 exit-prefs (مورد ۲): «سایفون مستقیم» (direct-psiphon) ناپایدار است؛ فقط وقتی واضحاً بهتر است برنده می‌شود ──
		{
			Ok("only direct-psiphon is demoted", RaceJudge.Unstable("direct-psiphon") && !RaceJudge.Unstable("wg-psiphon") && !RaceJudge.Unstable("psiphon") && !RaceJudge.Unstable("direct-pure"));
			Ok("demotion = 1.5x + 300 ms; unknown/infinite untouched", RaceJudge.Demote("direct-psiphon", 100) == 450 && RaceJudge.Demote("wg", 100) == 100 && RaceJudge.Demote("direct-psiphon", -1) == -1 && double.IsPositiveInfinity(RaceJudge.Demote("direct-psiphon", double.PositiveInfinity)));
			// REPRO: a slightly faster direct-psiphon beat WARP+Psiphon (both foreign) and, with the foreign bonus, a faster Iranian WireGuard
			var j = new RaceJudge(true);
			var dp = j.Connected("direct-psiphon", true, S(2)); dp.Ping = 150;
			var wp = j.Connected("warp-psiphon", true, S(3)); wp.Ping = 190;
			var wg = j.Connected("wg", false, S(1)); wg.Ping = 60;
			j.Scored(dp, Rep(150, 10)); j.Scored(wp, Rep(180, 10)); j.Scored(wg, Rep(90, 10));
			Ok("REPRO exit-prefs: direct-psiphon only slightly faster loses to another foreign exit", j.Winner(new List<RaceJudge.Entry> { dp, wp }) == wp, $"dp={dp.Score:0} wp={wp.Score:0}");
			Ok("REPRO exit-prefs: direct-psiphon does not get the foreign bonus over a much faster Iranian exit", j.Winner(new List<RaceJudge.Entry> { dp, wg }) == wg, $"dp={dp.Score:0} wg={wg.Score:0}");
			j.Scored(dp, Rep(100, 10)); j.Scored(wp, Rep(500, 10));
			Ok("direct-psiphon still wins when clearly better", j.Winner(new List<RaceJudge.Entry> { dp, wp }) == dp, $"dp={dp.Score:0} wp={wp.Score:0}");
			// phase 1: its ping counts demoted, so it does not take a finalist slot from a steadier method
			var k = new RaceJudge(true);
			var a = k.Connected("wg", false, S(1)); a.Ping = 60; var b = k.Connected("masque", false, S(1)); b.Ping = 70;
			var c = k.Connected("direct-psiphon", true, S(2)); c.Ping = 90; var d = k.Connected("psiphon", true, S(4)); d.Ping = 200;
			var f = k.PickFinalists(3);
			Ok("REPRO exit-prefs: phase 1 ranks direct-psiphon by its demoted ping", f.Contains(d) && !f.Contains(c), string.Join(",", f.Select(e => e.Name)));
			Ok("pick without phase 2: demoted too", k.PingWinner(new List<RaceJudge.Entry> { c, d }) == d);
		}
		// ── 0.11.9 (درخواست کاربر): در مرحلهٔ ۲ «سایفون مستقیم» فقط با امتیاز دست‌کم ۶۰٪ بهتر (0.11.9b؛ قبلاً ۴۰٪) از بهترین نامزد دیگر برنده می‌شود ──
		{
			Ok("psiphon phase-2 margin is 60%", RaceJudge.PsiphonPhase2Margin == 0.60);
			// خودکار (ترجیح خروجی خارجی روشن): سایفون مستقیم خارجی است و ForeignClose(140, 200) هم برقرار است — نباید از آن راه برگردد
			var j = new RaceJudge(true);
			var dp = j.Connected("direct-psiphon", true, S(2)); dp.Ping = 120;
			var wg = j.Connected("wg", false, S(1)); wg.Ping = 60;
			var ms = j.Connected("masque", false, S(1.5)); ms.Ping = 70;
			var fin = new List<RaceJudge.Entry> { dp, wg, ms };
			j.Scored(wg, Rep(200, 10)); j.Scored(ms, Rep(260, 10));
			j.Scored(dp, Rep(140, 10)); // ۳۰٪ بهتر از بهترین دیگر (wg ۲۰۰)
			Ok("phase-2 score is the raw score (no 1.5x + 300 on top)", dp.Score == 140 && wg.Score == 200, $"dp={dp.Score:0} wg={wg.Score:0}");
			Ok("REPRO 0.11.9: direct-psiphon 30% better than the best other finalist loses (also not rescued by the foreign preference)", j.Winner(fin) == wg && j.PsiphonHeldBack == dp, $"dp={dp.Score:0} wg={wg.Score:0} ms={ms.Score:0}");
			j.Scored(dp, Rep(100, 10)); // ۵۰٪ بهتر: با حاشیهٔ قبلی (۴۰٪) برنده بود، حالا نه
			Ok("REPRO 0.11.9b: direct-psiphon 50% better (won under the old 40% margin) now loses", j.Winner(fin) == wg && j.PsiphonHeldBack == dp, $"dp={dp.Score:0} wg={wg.Score:0}");
			j.Scored(dp, Rep(60, 10)); // ۷۰٪ بهتر
			Ok("direct-psiphon 70% better than the best other finalist wins", j.Winner(fin) == dp && j.PsiphonHeldBack == null, $"dp={dp.Score:0} wg={wg.Score:0}");
			j.Scored(dp, Rep(80, 10)); // دقیقاً ۶۰٪ بهتر = «دست‌کم ۶۰٪»
			Ok("direct-psiphon exactly 60% better wins (at least 60%)", j.Winner(fin) == dp, $"dp={dp.Score:0} wg={wg.Score:0}");
			j.Scored(dp, Rep(85, 10));
			Ok("direct-psiphon 57.5% better loses", j.Winner(fin) == wg, $"dp={dp.Score:0} wg={wg.Score:0}");
			// تنها نامزد سالم: باز هم انتخاب می‌شود (کاربر بی‌اتصال نمی‌ماند)
			j.Scored(dp, Rep(400, 10)); j.Scored(wg, Rep(-1, 10)); j.Scored(ms, new List<int>(), 0, 2000);
			Ok("direct-psiphon as the only healthy finalist is chosen", j.Winner(fin) == dp && j.PsiphonHeldBack == null, $"dp={dp.Score:0} wg stable={wg.Stable} ms stable={ms.Stable}");
			// مقایسه با بهترین «پایدار» دیگر: نامزد ناپایدار معیار نیست
			j.Scored(ms, Rep(500, 10)); j.Scored(dp, Rep(190, 10));
			Ok("margin is measured against the best healthy other finalist (62% better than masque 500 → wins)", j.Winner(fin) == dp, $"dp={dp.Score:0} ms={ms.Score:0}");
			j.Scored(dp, Rep(280, 10));
			Ok("44% better than the best healthy other finalist → held back", j.Winner(fin) == ms && j.PsiphonHeldBack == dp, $"dp={dp.Score:0} ms={ms.Score:0}");
			// انتخاب صریح کاربر: «اتصال مستقیم» با «راه خروج» = «از راه Psiphon (با سرور)» → بدون حاشیه
			Ok("handicap only in automatic choice: off for Direct + exit «از راه Psiphon (با سرور)», on for Direct «خودکار»/unset, Auto (any saved exit), other modes",
				!RaceJudge.PsiphonHandicap(Mode.Direct, "psiphon") && RaceJudge.PsiphonHandicap(Mode.Direct, "race") && RaceJudge.PsiphonHandicap(Mode.Direct, null)
				&& RaceJudge.PsiphonHandicap(Mode.Auto, "psiphon") && RaceJudge.PsiphonHandicap(Mode.Auto, "race") && RaceJudge.PsiphonHandicap(Mode.Hybrid, "psiphon"));
			var u = new RaceJudge(RaceJudge.PrefersForeign(Mode.Direct, "psiphon"), null, RaceJudge.PsiphonHandicap(Mode.Direct, "psiphon"));
			var udp = u.Connected("direct-psiphon", true, S(2)); var uo = u.Connected("direct-pure", false, S(1));
			u.Scored(udp, Rep(140, 10)); u.Scored(uo, Rep(200, 10));
			Ok("user picked «از راه Psiphon (با سرور)»: no 60% margin (30% better still wins)", u.Winner(new List<RaceJudge.Entry> { udp, uo }) == udp && u.PsiphonHeldBack == null, $"dp={udp.Score:0} other={uo.Score:0}");
		}
		// ── 0.11.9 fix (E301 میدانی ۲۰۲۶-۱۲-۱۹، خودکار): روشی که مسیر خارجش قطع شد (DropDiag Route) ۱۰ دقیقه از مسابقه کنار می‌رود ──
		{
			// field: wg-nat64-fi won (in-tunnel 132 ms), then its route was filtered; the auto-reconnect race re-ran the same methods and
			// wg-nat64-fi (fastest ping in phase 1, its handshake still passes the filter) could win again → same dead tunnel.
			var auto = new List<string> { "gool", "mim", "wg-nat64-de", "masque-nat64-de", "wg-nat64-fi", "masque-nat64-fi", "wg", "masque", "wg-psiphon", "psiphon" };
			var book = new RouteCuts();
			book.Cut("wg-nat64-fi", "wifi-1", S(100));
			var cut = book.Active("wifi-1", S(110));
			var kept = RouteCuts.Filter(auto, x => x, cut, out var skipped, out bool allCut);
			// the race judge picks among what runs: wg-nat64-fi had the best ping and would win again (old logic: no filter)
			RaceJudge.Entry Race(IEnumerable<string> names)
			{
				var j = new RaceJudge(true); var es = new List<RaceJudge.Entry>();
				foreach (var n in names) { var e = j.Connected(n, n.Contains("nat64") || n.Contains("psiphon"), S(1)); e.Ping = n == "wg-nat64-fi" ? 40 : n.StartsWith("wg-nat64") ? 90 : 150; es.Add(e); }
				return j.PingWinner(j.PickFinalists());
			}
			Ok("REPRO E301 route cut: old race (all methods) picks the dead wg-nat64-fi again", Race(auto).Name == "wg-nat64-fi", Race(auto).Name);
			Ok("REPRO E301 route cut: the auto-reconnect race does not run wg-nat64-fi (and so cannot pick it)", !kept.Contains("wg-nat64-fi") && Race(kept).Name != "wg-nat64-fi"
				&& skipped.SequenceEqual(new[] { "wg-nat64-fi" }) && !allCut, $"{string.Join(",", kept)} → {Race(kept).Name}");
			Ok("only the cut method is left out (its NAT64 siblings and other families still race)", kept.Count == auto.Count - 1 && kept.Contains("wg-nat64-de") && kept.Contains("masque-nat64-fi"));
			Ok("REPRO 0.13.0-test2 bench 90 s (was 10 min): still out at 89 s, back at 90 s", RouteCuts.CooldownSec == 90 && book.Active("wifi-1", S(100 + 89)).Contains("wg-nat64-fi") && !book.Active("wifi-1", S(100 + 90)).Contains("wg-nat64-fi"));
			var b2 = new RouteCuts(); b2.Cut("wg-nat64-fi", "wifi-1", S(0));
			Ok("other physical network (Wi-Fi → mobile): not left out; unknown uplink counts as the same network", !b2.Active("mobile-2", S(5)).Contains("wg-nat64-fi") && b2.Active(null, S(5)).Contains("wg-nat64-fi"));
			var b3 = new RouteCuts(); foreach (var n in new[] { "wg-nat64-de", "wg-nat64-fi", "wg-nat64-uk" }) b3.Cut(n, null, S(0));
			var only = new List<string> { "wg-nat64-de", "wg-nat64-fi", "wg-nat64-uk" };
			var k3 = RouteCuts.Filter(only, x => x, b3.Active(null, S(1)), out var s3, out bool all3);
			Ok("REPRO every method of the race was cut → all run again (never left unconnected)", k3.SequenceEqual(only) && all3 && s3.Count == 0, string.Join(",", k3));
			var k4 = RouteCuts.Filter(new List<string> { "hybrid" }, x => x, new HashSet<string> { "hybrid" }, out var s4, out bool all4);
			Ok("fixed single method without an alternative (e.g. Hybrid): no exclusion", k4.SequenceEqual(new[] { "hybrid" }) && s4.Count == 0 && !all4);
			var k5 = RouteCuts.Filter(auto, x => x, new HashSet<string>(), out var s5, out bool all5);
			Ok("nothing cut → candidate list unchanged", k5.SequenceEqual(auto) && s5.Count == 0 && !all5);
			var b6 = new RouteCuts(); b6.Cut("wg", "w", S(0)); b6.Clear();
			Ok("Clear forgets every cut", b6.Active("w", S(1)).Count == 0);
			// scan cache: the dead endpoint of that key is dropped, the rest stays
			var ep = ScanPlan.Ep.Parse("[2a00:1098:2c::5:a29f:c001]:2408"); var other = ScanPlan.Ep.Parse("[2a00:1098:2c::5:a29f:c00a]:500");
			var rows = ScanPlan.ParseCache(new[] { "wg-nat64-fi|" + ep + "|40|100", "wg-nat64-fi|" + other + "|70|100", "wg-nat64-de|" + ep + "|50|100", "wg4|162.159.192.1:2408|30|100" });
			var left = ScanPlan.Forget(rows, "wg-nat64-fi", ep);
			Ok("REPRO scan cache: the cut endpoint is dropped for its key only", left.Count == 3 && !left.Any(r => r.Key == "wg-nat64-fi" && r.Ep.Equals(ep)) && left.Any(r => r.Key == "wg-nat64-de" && r.Ep.Equals(ep)) && left.Any(r => r.Key == "wg-nat64-fi" && r.Ep.Equals(other)),
				string.Join(" ", ScanPlan.FormatCache(left)));
			Ok("scan cache: no endpoint → nothing dropped", ScanPlan.Forget(rows, "wg-nat64-fi", null).Count == 4);
			Ok("scan-cache key of a method = the key its scanned endpoint came from", ScanPlan.KeyOf("wg-nat64-fi", "--wg --peer [2a00::a29f:c001]:2408") == "wg-nat64-fi"
				&& ScanPlan.KeyOf("masque-nat64-de", "--masque --h2 --peer [2a00::a29f:c601]:443") == "masque-nat64-de" && ScanPlan.KeyOf("wg", "--wg") == "wg4" && ScanPlan.KeyOf("masque", "--masque --h2") == "masque4"
				&& ScanPlan.KeyOf("psiphon", "--psiphon-only") == null && ScanPlan.KeyOf("warp-psiphon", "--masque --h2 --psiphon-reverse") == null,
				$"{ScanPlan.KeyOf("wg-nat64-fi", "--wg --peer [2a00::a29f:c001]:2408")} {ScanPlan.KeyOf("wg", "--wg")} {ScanPlan.KeyOf("psiphon", "--psiphon-only")}");
			string root = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory)));
			while (root != null && !System.IO.File.Exists(System.IO.Path.Combine(root, "src/app/Rah/Engines.cs"))) root = System.IO.Path.GetDirectoryName(root);
			string eng = root == null ? "" : ReadSrc(root, "src/app/Rah/Engines.cs");
			int iFor = eng.IndexOf("var all = Candidate.For(mode, v6);"), iFilter = eng.IndexOf("RouteCuts.Filter(all, c => c.Name, cutNow, out var skipped, out bool allCut)"), iRun = eng.IndexOf("var tasks = all.ToDictionary(c => c.RunAsync(race.Token), c => c);");
			Ok("app wiring: RaceAsync filters the candidates with RouteCuts (this network) before any engine starts", iFor > 0 && iFilter > iFor && iRun > iFilter
				&& eng.Contains("RouteCuts.Shared.Active(NetWatch.UplinkId, RouteCuts.Now)") && eng.Contains("LastRaceSize = all.Count;"), $"{iFor} {iFilter} {iRun}");
			Ok("app wiring: a candidate knows its scan-cache key and the endpoint it ran with", eng.Contains("ScanKey = ScanPlan.KeyOf(name, args); scanEp = Picks?.Get(ScanKey);") && eng.Contains("internal ScanPlan.Ep ScanPeer => peerDropped ? null : scanEp;"));
		}
		// ── 0.11.6 exit-prefs (مورد ۵): در Direct خروجی خارجیِ همان خانواده بر خروجی ایران ترجیح دارد (۲ برابر + ۲۰۰) ──
		{
			var j = new RaceJudge(true);
			var pure = j.Connected("direct-pure", false, S(1)); pure.Ping = 40;
			var n64 = j.Connected("direct-nat64", true, S(3)); n64.Ping = 120;
			var wg = j.Connected("wg", false, S(1)); wg.Ping = 50; var ms = j.Connected("masque", false, S(1)); ms.Ping = 55;
			var f = j.PickFinalists(3);
			Ok("REPRO exit-prefs: Direct family sends its foreign exit, not the faster Iranian one, to phase 2", f.Contains(n64) && !f.Contains(pure), string.Join(",", f.Select(e => e.Name)));
			var k = new RaceJudge(true);
			var op = k.Connected("direct-pure", false, S(1)); op.Ping = 40; var ops = k.Connected("direct-free", true, S(4)); ops.Ping = 250;
			var kf = k.PickFinalists(3);
			Ok("REPRO exit-prefs: same for the FreeConfig branch (foreign within 2x+200)", kf.Contains(ops) && !kf.Contains(op), string.Join(",", kf.Select(e => e.Name)));
			var m = new RaceJudge(true);
			var mp = m.Connected("direct-pure", false, S(1)); mp.Ping = 40; var mn = m.Connected("direct-nat64", true, S(3)); mn.Ping = 400;
			Ok("a far foreign sibling (> 2x+200) does not push out the Iranian one", m.PickFinalists(3).Contains(mp));
			var q = new RaceJudge(false);
			var qp = q.Connected("direct-pure", false, S(1)); qp.Ping = 40; var qn = q.Connected("direct-nat64", true, S(3)); qn.Ping = 120;
			Ok("no foreign preference: both stay (by ping)", q.PickFinalists(3).Contains(qp));
		}
		// ── 0.11.6 exit-prefs (مورد ۱): «راه خروج» خودکار در حالت مستقیم = همه با هم و ترجیح خروجی خارجی ──
		{
			Ok("foreign preference: Auto always; Direct with exit «خودکار» (race, also unset); not Direct «مستقیم» or other modes",
				RaceJudge.PrefersForeign(Mode.Auto, "direct") && RaceJudge.PrefersForeign(Mode.Direct, "race") && RaceJudge.PrefersForeign(Mode.Direct, null)
				&& !RaceJudge.PrefersForeign(Mode.Direct, "direct") && !RaceJudge.PrefersForeign(Mode.Direct, "psiphon") && !RaceJudge.PrefersForeign(Mode.Hybrid, "race") && !RaceJudge.PrefersForeign(Mode.WireGuard, "race"));
			Ok("auto style: default current; best only in Auto (Direct race keeps foreign preference + psiphon margin)",
				AutoStyle.Normalize(null) == "current" && AutoStyle.Normalize("banana") == "current" && AutoStyle.TrulyBest(" BEST ")
				&& !RaceJudge.PrefersForeign(Mode.Auto, "race", "best") && RaceJudge.PrefersForeign(Mode.Auto, "race", "current")
				&& RaceJudge.PrefersForeign(Mode.Direct, "race", "best")
				&& !RaceJudge.PsiphonHandicap(Mode.Auto, "race", "best") && RaceJudge.PsiphonHandicap(Mode.Auto, "race", "current")
				&& RaceJudge.PsiphonHandicap(Mode.Direct, "race", "best"));
			{
				// truly best, no cheating: the faster Iran exit wins over a close foreign one; no psiphon margin/demote
				var bj = new RaceJudge(false, null, false, trulyBest: true);
				var ir = bj.Connected("wg", false, S(1)); ir.Ping = 50;
				var fx = bj.Connected("psiphon", true, S(2)); fx.Ping = 90;
				var dp = bj.Connected("direct-psiphon", true, S(1)); dp.Ping = 40;
				bj.Scored(ir, Rep(80, 10)); bj.Scored(fx, Rep(120, 10)); bj.Scored(dp, Rep(60, 10));
				Ok("truly best: lowest measured score wins even with Iran exit (foreign close does not steal it)",
					bj.Winner(new List<RaceJudge.Entry> { ir, fx }) == ir
					&& bj.PingWinner(new List<RaceJudge.Entry> { ir, fx }) == ir);
				Ok("truly best: direct-psiphon judged by measurement only (no 60% margin, no ping demote)",
					bj.Winner(new List<RaceJudge.Entry> { ir, dp }) == dp && bj.PsiphonHeldBack == null
					&& bj.PickFinalists(3).Contains(dp));
			}
			var j = new RaceJudge(RaceJudge.PrefersForeign(Mode.Direct, "race"));
			var pure = j.Connected("direct-pure", false, S(1)); pure.Ping = 40;
			var n64 = j.Connected("direct-nat64", true, S(3)); n64.Ping = 110;
			var f = j.PickFinalists();
			j.Scored(pure, Rep(80, 10)); j.Scored(n64, Rep(200, 10));
			Ok("REPRO exit-prefs: Direct «خودکار» picks the foreign exit (NAT64) over the faster Iranian one", j.Winner(new List<RaceJudge.Entry> { pure, n64 }) == n64 && j.PingWinner(new List<RaceJudge.Entry> { pure, n64 }) == n64 && f.Contains(n64), $"pure={pure.Score:0} nat64={n64.Score:0}");
		}
		// ── 0.11.6 exit-prefs (مورد ۴): «نوع اتصال» — اسکن کامل تا زمان تعیین‌شده / اسکن سریع و اتصال سریع ──
		{
			Ok("REPRO scan kind (0.13.0-test2): default quick again; «full»/«quick» parsed; anything else the default; round trip", ScanKind.Default == false && ScanKind.Parse("full") && ScanKind.Parse(" FULL ") && !ScanKind.Parse("quick") && !ScanKind.Parse(" Quick ") && !ScanKind.Parse(null) && !ScanKind.Parse("x")
				&& ScanKind.Parse(ScanKind.Format(true)) && !ScanKind.Parse(ScanKind.Format(false)));
			Ok("scan kind titles (Persian)", ScanKind.Title(true) == "اسکن کامل تا زمان تعیین‌شده" && ScanKind.Title(false) == "اسکن سریع و اتصال سریع");
			var quick = RaceBudget.Of(30); var full = RaceBudget.Of(30, 0, true);
			Ok("quick (default): phase 1 ends at the first connect (first good method wins)", quick.Phase1End(S(5)) == S(5) && quick.Phase1End(S(8)) == S(8) && !quick.Full && quick.HoldBeforePick(S(1)) == TimeSpan.Zero, quick.Phase1End(S(5)).ToString());
			Ok("REPRO full: two families connected → phase 1 runs until the scan time minus a full phase 2 (30 s → 20.5 s), not 3 s after the first", full.Phase1End(S(5), 2) == TimeSpan.FromSeconds(20.5), full.Phase1End(S(5), 2).ToString());
			foreach (int T in new[] { 10, 20, 30 })
			{
				var b = RaceBudget.Of(T, 0, true);
				foreach (double first in new[] { 0.5, 2, 5, 8 })
				{
					if (first >= T) continue;
					var t1 = b.Phase1End(S(first), 2); var plan = b.After(t1, b.Finalists);
					bool ok = t1 >= RaceBudget.Of(T).Phase1End(S(first)) && t1 + plan.Sum <= TimeSpan.FromSeconds(T) - RaceBudget.Reserve + TimeSpan.FromMilliseconds(1) && (first > t1.TotalSeconds - 0.01 || plan.Phase2);
					if (!ok) Ok($"full {T}s first {first}s: phase 1 at least quick's, full phase 2 fits, budget kept", false, $"t1={t1.TotalSeconds} sum={plan.Sum.TotalSeconds} phase2={plan.Phase2}");
				}
			}
			Ok("full: every level keeps its total and a full phase 2", true);
			Ok("full unlimited: waits up to 60 s after the first connect for the rest", RaceBudget.Of(0, 0, true).Phase1End(S(5)) == S(65));
			Ok("REPRO 0.13.0-test2: full compares at most 3 (was 5), quick one (first good wins)", full.Finalists == 3 && quick.Finalists == 1 && RaceBudget.Of(10, 0, true).Finalists == 2 && RaceBudget.Of(0, 0, true).Finalists == 3);
			var j = new RaceJudge(false, full);
			foreach (var (n, p) in new[] { ("wg", 50), ("masque", 60), ("gool", 70), ("psiphon", 200), ("direct-pure", 80), ("mim", 90) }) { var e = j.Connected(n, false, S(1)); e.Ping = p; }
			Ok("full: judge sends 3 families to phase 2", j.PickFinalists().Count == 3 && new RaceJudge(false, quick).PickFinalists().Count == 0);
		}
		// ── 0.11.5: REPRO اجرای ۴ (0.11.4): یک درخواست گیرکرده از ۴ نمونه نباید ۲۵۰ امتیاز جریمه بگیرد ──
		{
			var j = new RaceJudge(false);
			var wg = j.Connected("wg-nat64-fi", true, S(3)); wg.Ping = 268;
			var ps = j.Connected("psiphon", true, S(9)); ps.Ping = 392;
			j.Scored(wg, new List<int> { 159, 158, 161, -1 }); j.Scored(ps, Rep(197, 11));
			Ok("REPRO run 4: one stalled request out of 4 is not a 250-point loss", wg.Score < 200 && j.Winner(new List<RaceJudge.Entry> { wg, ps }) == wg, $"wg={wg.Score:0} psiphon={ps.Score:0}");
			Ok("loss still counts with >= 8 samples", RaceJudge.DelayScore(new List<int> { 100, 100, 100, 100, 100, 100, 100, -1 }, out _, out _) > 200);
		}
		// ── 0.11.5: پهنای باند — کم‌تأخیر ولی تقریباً بی‌پهنا (Psiphon هلند ۸ کیلوبایت بر ثانیه) می‌بازد ──
		{
			var j = new RaceJudge(false);
			var ps = j.Connected("psiphon", true, S(2)); ps.Ping = 150;
			var wg = j.Connected("wg", false, S(4)); wg.Ping = 200;
			j.Scored(ps, Rep(120, 14), 8 * 1024 * 4, 4000);      // ۸ کیلوبایت بر ثانیه
			j.Scored(wg, Rep(160, 14), 256000, 250);              // ~۱ مگابایت بر ثانیه
			Ok("REPRO run 4 bandwidth: near-zero-bandwidth tunnel loses to a fast one", j.Winner(new List<RaceJudge.Entry> { ps, wg }) == wg, $"ps={ps.Score:0} wg={wg.Score:0}");
			Ok("bandwidth penalty scale", RaceJudge.BandwidthPenalty(256000, 250) < 100 && RaceJudge.BandwidthPenalty(0, 4000) == RaceJudge.BwMaxPenalty && RaceJudge.BandwidthPenalty(-1, -1) == 0);
		}
		// ── 0.11.5: تساوی (۱۰٪) → WARP، بعد زودتر وصل‌شده ──
		{
			var j = new RaceJudge(false);
			var ps = j.Connected("psiphon", true, S(1), warp: false); var wg = j.Connected("wg", false, S(3), warp: true);
			j.Scored(ps, Rep(100, 12)); j.Scored(wg, Rep(108, 12));
			Ok("near-tie: WARP preferred", j.Winner(new List<RaceJudge.Entry> { ps, wg }) == wg);
			var k = new RaceJudge(false);
			var a = k.Connected("masque", false, S(5), true); var b = k.Connected("wg", false, S(2), true);
			k.Scored(a, Rep(100, 12)); k.Scored(b, Rep(105, 12));
			Ok("near-tie: first connected preferred", k.Winner(new List<RaceJudge.Entry> { a, b }) == b);
			k.Scored(b, Rep(130, 12));
			Ok("not a tie (>10%): faster wins", k.Winner(new List<RaceJudge.Entry> { a, b }) == a);
		}
		// ── 0.11.5: بودجهٔ کل ۱۰/۲۰/۳۰ ثانیه هرگز رد نمی‌شود (همهٔ زمان‌های اولین اتصال و تعداد نامزد؛ همهٔ حالت‌ها) ──
		foreach (int T in new[] { 10, 20, 30 })
		{
			var b = RaceBudget.Of(T); double worst = 0; bool ok = true; string bad = "";
			for (double t = 0; t <= T - 0.5; t += 0.05) // اولین اتصال بعد از سقف: آزمون‌های REPRO E102 پایین
				for (int f = 1; f <= 4; f++)
				{
					var e = b.Phase1End(S(t)); var pl = b.After(e, f);
					double end = (e + pl.Sum).TotalSeconds;
					if (end > worst) worst = end;
					// multi-entry ping floor may pass the cap by at most PingWaitSec (measured comparison, not arbitrary)
					double cap = T - 0.5 + (f >= 2 ? b.PingWait.TotalSeconds : 0);
					if (end > cap + 1e-9 || (t <= T - 0.5 && e < S(t) - TimeSpan.FromMilliseconds(1) && e < S(T - 0.5))) { ok = false; bad = $"t={t:0.00} f={f} end={end:0.00}"; }
				}
			Ok($"{T} s budget: connect→choice never exceeds {T - 0.5} s (+ ping floor only, multi-entry)", ok, $"worst {worst:0.00} s {bad}");
			Ok($"{T} s budget: connect deadline within the cap in every mode (auto and manual)", Enum.GetValues(typeof(Mode)).Cast<Mode>().All(m => b.ConnectDeadline(m) <= S(T - 0.5)));
			var mid = b.After(b.Phase1End(S(T * 0.15)), 3);
			Ok($"{T} s budget: early connect leaves time for delay + bandwidth tests", mid.Phase2 && mid.Delay >= S(1) && mid.Bandwidth >= S(1), $"delay={mid.Delay.TotalSeconds:0.0} bw={mid.Bandwidth.TotalSeconds:0.0}");
			Ok($"{T} s budget: Left never negative", b.Left(S(T + 5)) == TimeSpan.Zero);
			Ok($"{T} s ping: single entry waits 0, multi-entry floor is PingWaitSec even past the cap, hard token floor matches",
				b.After(S(1), 1, 1).PingWait == TimeSpan.Zero && b.After(S(T + 5), 1, 1).Sum == TimeSpan.Zero
				&& b.After(S(T + 5), 2, 3).PingWait == b.PingWait && b.After(S(T - 0.6), 2, 2).PingWait == b.PingWait
				&& b.HardLeft(S(T + 5), 2) == b.PingWait && b.HardLeft(S(T + 5), 1) == TimeSpan.Zero
				&& b.HardLeft(S(1), 2) == b.Left(S(1)));
		}
		// ── hard cap guard: a level whose phase-1 timings exceed its own total (a future table edit) still never runs phase 1 past
		// Total − Reserve when the first connect came before it (the cap is the overall promise; Phase1Cap/MinPhase1 are only shape) ──
		{
			var odd = new RaceBudget(new ScanLevel { TotalSec = 10, ScanMs = 1200, MinPhase1Sec = 12, LateGraceSec = 3, Phase1CapSec = 20, Finalists = 2, PingWaitSec = 0.5, DelaySec = 1.2, BandwidthSec = 1.3, MinPhase2Sec = 0.8 });
			bool ok = true; string bad = "";
			for (double t = 0; t <= 9.5; t += 0.05)
			{
				var e = odd.Phase1End(S(t));
				if (e > S(9.5) + TimeSpan.FromMilliseconds(1) || e < S(t) - TimeSpan.FromMilliseconds(1)) { ok = false; bad = $"t={t:0.00} end={e.TotalSeconds:0.00}"; break; }
			}
			Ok("phase 1 never runs past the hard cap (Total − Reserve), even if MinPhase1/Phase1Cap of a level exceed it", ok, bad);
			Ok("every scan level keeps its phase-1 cap inside its total", new[] { 10, 20, 30 }.All(T => RaceBudget.Of(T).Phase1Cap <= RaceBudget.Of(T).Total.Value - RaceBudget.Reserve));
		}
		{
			var u = RaceBudget.Of(0);
			Ok("unlimited: no overall cap", u.Total == null && u.Left(S(500)) == TimeSpan.MaxValue);
			Ok("unlimited: old per-mode connect timeouts (sane, finite)", u.ConnectDeadline(Mode.Auto) == S(90) && u.ConnectDeadline(Mode.Direct) == S(180) && u.ConnectDeadline(Mode.Tor) == S(180) && u.ConnectDeadline(Mode.Hybrid) == S(150) && u.ConnectDeadline(Mode.WireGuard) == S(90));
			var pl = u.After(u.Phase1End(S(50)), 4);
			Ok("unlimited: every step still has its own timeout", u.Phase1End(S(50)) == S(50) && pl.Phase2 && pl.Delay <= S(6) && pl.Bandwidth <= S(8) && pl.PingWait <= S(2));
			Ok("unlimited: 4 finalists, deeper", new RaceJudge(false, u).PickFinalists().Count == 0 && u.Level.Finalists == 4);
		}
		// ── 0.11.5 REPRO E102 (آزمون میدانی ۲۰۲۶-۱۲-۱۷): روی اینترنت کند (دست‌دهی TLS شش ثانیه) هیچ روشی تا ثانیهٔ ۲۹٫۵ وصل نشد و
		// مسابقه با E102 تمام شد، در حالی که موتورها کمی بعد وصل می‌شدند. حالا بودجه سقف «انتخاب» است و تا مهلت قدیمی هر حالت منتظر
		// اولین اتصال می‌ماند؛ اولین اتصال دیرتر از سقف همان لحظه انتخاب می‌شود (بدون مرحلهٔ ۲).
		foreach (int T in new[] { 10, 20, 30 })
		{
			var b = RaceBudget.Of(T);
			Ok($"REPRO E102 {T} s budget: no method yet at the cap is not a failure — keep waiting for the first connect (auto 90, hybrid 150, direct 180 s)",
				b.GiveUpAt(Mode.Auto) == S(90) && b.GiveUpAt(Mode.WireGuard) == S(90) && b.GiveUpAt(Mode.Hybrid) == S(150) && b.GiveUpAt(Mode.Direct) == S(180) && b.GiveUpAt(Mode.Tor) == S(180),
				b.GiveUpAt(Mode.Auto).ToString());
			var late = S(T + 7);
			var e = b.Phase1End(late); var pl = b.After(e, 1, 1); // late FIRST connect = single entry: picked at once, ping wait 0
			Ok($"REPRO E102 {T} s budget: first connect after the cap ends phase 1 at that moment, no phase 2 (picked at once)", e == late && !pl.Phase2 && pl.Sum == TimeSpan.Zero, $"phase1 end {e.TotalSeconds:0.0}, plan {pl.Sum.TotalSeconds:0.0}");
			var j = new RaceJudge(true, b); var x = j.Connected("wg", false, late, true);
			Ok($"REPRO E102 {T} s budget: judge ends phase 1 at the late first connect", j.Phase1End == late);
		}
		Ok("GiveUpAt never earlier than the selection deadline (unlimited)", RaceBudget.Of(0).GiveUpAt(Mode.Auto) >= RaceBudget.Of(0).ConnectDeadline(Mode.Auto));
		// ── 0.11.6 REPRO (درخواست کاربر): «مهلت اتصال» دوباره دست کاربر است (0.11.5 همیشه ۹۰/۱۵۰/۱۸۰ ثانیه صبر می‌کرد) ──
		{
			Ok("REPRO 0.11.6: chosen connect wait 60 s caps connecting in auto (0.11.5: 90 s)", RaceBudget.Of(30, 60).GiveUpAt(Mode.Auto) == S(60), RaceBudget.Of(30, 60).GiveUpAt(Mode.Auto).ToString());
			Ok("REPRO 0.11.6: chosen connect wait 30 s caps hybrid too (0.11.5: 150 s)", RaceBudget.Of(10, 30).GiveUpAt(Mode.Hybrid) == S(30));
			Ok("connect wait 180 s extends a 10 s scan in auto", RaceBudget.Of(10, 180).GiveUpAt(Mode.Auto) == S(180));
			Ok("connect wait never ends before the scan budget", RaceBudget.Of(30, 30).GiveUpAt(Mode.Auto) >= RaceBudget.Of(30, 30).ConnectDeadline(Mode.Auto));
			Ok("connect wait «auto» keeps the 0.11.5 per-mode waits", RaceBudget.Of(30, 0).GiveUpAt(Mode.Auto) == S(90) && RaceBudget.Of(30, 0).GiveUpAt(Mode.Hybrid) == S(150) && RaceBudget.Of(30, 0).GiveUpAt(Mode.Direct) == S(180));
			Ok("unlimited scan + connect wait 60 s: both deadlines 60 s", RaceBudget.Of(0, 60).GiveUpAt(Mode.Auto) == S(60) && RaceBudget.Of(0, 60).ConnectDeadline(Mode.Auto) == S(60));
			Ok("invalid connect wait → the default", ConnectWait.Valid(45) == ConnectWait.Default && ConnectWait.Valid(120) == 120 && RaceBudget.Of(30, 7).ConnectWaitSec == ConnectWait.Default);
			Ok("attempt cap leaves room after the connect wait (>= 4 min)", RaceBudget.Of(30, 180).AttemptCap(Mode.Direct) >= S(270) && RaceBudget.Of(30, 30).AttemptCap(Mode.Auto) == TimeSpan.FromMinutes(4));
			// debug5c: Windows Auto/Foreign race ready Fenix/Ghost + always Free (Android parity), absolute deadlines
			Ok("auto extras default priority=ai: smartai head start, free keeps +12 wave",
				AutoRace.Extras(true, true, true).SequenceEqual(new[] { ("fenix", 0), ("ghost", 10), ("free", 12), ("smartai", 0) }));
			Ok("auto extras priority=free: free head start, smartai back to +14; priority=none: no advantage, both waves",
				AutoRace.Extras(true, true, true, "free").SequenceEqual(new[] { ("fenix", 0), ("ghost", 10), ("free", 0), ("smartai", 14) })
				&& AutoRace.Extras(true, true, true, "none").SequenceEqual(new[] { ("fenix", 0), ("ghost", 10), ("free", 12), ("smartai", 14) }));
			Ok("debug5c auto extras: account methods only when signed in; free always; none without xray",
				AutoRace.Extras(false, false, true).SequenceEqual(new[] { ("free", 12), ("smartai", 0) })
				&& AutoRace.Extras(true, false, true).Select(x => x.Name).SequenceEqual(new[] { "fenix", "free", "smartai" })
				&& AutoRace.Extras(false, true, true).Select(x => x.Name).SequenceEqual(new[] { "ghost", "free", "smartai" })
				&& AutoRace.Extras(true, true, false).Count == 0);
			Ok("debug5c slow extras: Auto/Foreign give up at 150 s absolute (not 90), plain Auto stays 90",
				RaceBudget.Of(30).GiveUpAt(Mode.Auto, true) == S(150) && RaceBudget.Of(30).GiveUpAt(Mode.Foreign, true) == S(150)
				&& RaceBudget.Of(30).GiveUpAt(Mode.Auto) == S(90) && RaceBudget.Of(0).GiveUpAt(Mode.Auto, true) == S(150));
			Ok("debug5c slow extras: a connect wait the user chose still caps; manual modes unchanged",
				RaceBudget.Of(30, 60).GiveUpAt(Mode.Auto, true) == S(60) && RaceBudget.Of(30).GiveUpAt(Mode.Direct, true) == S(180)
				&& RaceBudget.Of(30).GiveUpAt(Mode.Ghostunnel, true) == S(210));
			Ok("debug5c wave delay is absolute from the race start (queued start waits nothing more)",
				RaceBudget.WaveWaitSec(12, 0) == 12 && RaceBudget.WaveWaitSec(12, 5) == 7 && RaceBudget.WaveWaitSec(12, 12) == 0
				&& RaceBudget.WaveWaitSec(10, 40) == 0 && RaceBudget.WaveWaitSec(0, 0) == 0);
			Ok("debug5c final cap: slow API keeps 30 s room, fast API keeps the base, never past the cap",
				RaceBudget.FinalCapSec(10, 90) == 90 && RaceBudget.FinalCapSec(80, 90) == 110 && RaceBudget.FinalCapSec(140, 90) == 150
				&& RaceBudget.FinalCapSec(200, 90) == 150);
		}
		// ── 0.12.0-conn-time (field log 2026-12-21 14:33): «اسکن کامل تا زمان تعیین‌شده» + ۱۰ ثانیه picked at 6.5 s; connect-time options ──
		{
			// the field case: 10 s scan time, full scan, one family (masque-nat64-fi) connected at 2.4 s, the others still trying
			var b10 = RaceBudget.Of(10, 0, true);
			var j = new RaceJudge(true, b10); j.Connected("masque-nat64-fi", true, TimeSpan.FromSeconds(2.4), true);
			var p1 = j.Phase1End.Value; var plan = b10.After(p1, 1);
			var pickAt = p1 + plan.Sum + b10.HoldBeforePick(p1 + plan.Sum);
			Ok("REPRO field 14:33 full 10 s, one family at 2.4 s: the others keep trying past 6.5 s (phase 1 to 9 s)", p1 == S(9), $"phase 1 end {p1.TotalSeconds}");
			Ok("REPRO field 14:33 full 10 s, one family at 2.4 s: the pick is made at the scan time (9.5 s), not 6.5 s", pickAt >= TimeSpan.FromSeconds(9.5) && pickAt <= S(10), $"pick {pickAt.TotalSeconds}");
			Ok("full: the pick floor is the scan time (Total − Reserve) for 10/20/30 s; none for quick or unlimited", b10.PickNotBefore == TimeSpan.FromSeconds(9.5) && RaceBudget.Of(20, 0, true).PickNotBefore == TimeSpan.FromSeconds(19.5)
				&& RaceBudget.Of(30, 0, true).PickNotBefore == TimeSpan.FromSeconds(29.5) && RaceBudget.Of(30, 0, false).PickNotBefore == TimeSpan.Zero && RaceBudget.Of(0, 0, true).PickNotBefore == TimeSpan.Zero);
			Ok("REPRO full: every method finished early (all done at 4 s, phase 2 ends 7 s) → the pick still waits until the scan time", b10.HoldBeforePick(S(7)) == TimeSpan.FromSeconds(2.5) && RaceBudget.Of(30, 0, true).HoldBeforePick(S(12)) == TimeSpan.FromSeconds(17.5));
			Ok("full: nothing connected until the scan time → first connected is picked at once (no hold)", b10.HoldBeforePick(S(24)) == TimeSpan.Zero && b10.Phase1End(S(24)) == S(24));
			Ok("quick + «خودکار»: no hold, phase 1 ends at the first connect", RaceBudget.Of(10, 0, false).HoldBeforePick(S(4)) == TimeSpan.Zero && RaceBudget.Of(10, 0, false).Phase1End(S(2)) == S(2) && RaceBudget.Of(30).Phase1End(S(5), 2) == S(5));
			Ok("full, one family: phase 1 runs to the scan time minus the ping wait (10 → 9, 20 → 18.5, 30 → 28)", b10.Phase1End(S(2)) == S(9) && RaceBudget.Of(20, 0, true).Phase1End(S(2)) == TimeSpan.FromSeconds(18.5) && RaceBudget.Of(30, 0, true).Phase1End(S(2)) == S(28));
			var j2 = new RaceJudge(false, RaceBudget.Of(30, 0, true)); j2.Connected("masque", false, S(2)); var before = j2.Phase1End.Value; j2.Connected("wg", false, S(4));
			Ok("full: a second family moves phase 1 back to make room for phase 2 (28 → 20.5)", before == S(28) && j2.Phase1End.Value == TimeSpan.FromSeconds(20.5), $"{before.TotalSeconds} → {j2.Phase1End.Value.TotalSeconds}");
			foreach (int T in new[] { 10, 20, 30 })
				foreach (double first in new[] { 0.5, 2, 5, 8 })
					foreach (int g in new[] { 1, 2 })
					{
						var b = RaceBudget.Of(T, ConnectWait.Default, true); var e = b.Phase1End(S(first), g); var pl = b.After(e, g);
						var end = e + pl.Sum; var pick = end + b.HoldBeforePick(end);
						if (pick < b.PickNotBefore || pick > S(T) || b.PickNotBefore < TimeSpan.FromSeconds(T - 0.5)) Ok($"full {T}s first {first}s families {g}: pick between the scan time and the cap", false, $"pick {pick.TotalSeconds}");
					}
			Ok("full: every level, first-connect time and family count picks at the scan time, within the cap", true);
			// connect-time setting («مهلت اتصال»): + 10 s, 15 s, «خودکار (حداقل ۱۰ ثانیه)» (default); the old «خودکار» kept
			// 0.13.0-test2 (owner 2026-12-25): «خودکار» is the default again; the «حداقل ۱۰ ثانیه» option and its pick floor are gone (a saved ‎-10 reads as «خودکار»)
			Ok("connect wait options: auto (default), 10, 15, 30, 60, 90, 120, 180", ConnectWait.Options.SequenceEqual(new[] { 0, 10, 15, 30, 60, 90, 120, 180 }) && ConnectWait.Default == ConnectWait.Auto
				&& ConnectWait.Valid(10) == 10 && ConnectWait.Valid(15) == 15 && ConnectWait.Valid(0) == 0 && ConnectWait.Valid(-10) == ConnectWait.Auto && ConnectWait.Valid(-5) == ConnectWait.Default);
			Ok("connect wait titles + «پیش‌فرض:» on the default only", ConnectWait.MenuTitle(0) == "پیش‌فرض: خودکار (۹۰ / ترکیبی ۱۵۰ / رفع فیلتر ۱۸۰ ثانیه)" && ConnectWait.MenuTitle(15) == "15 ثانیه" && ConnectWait.MenuTitle(10) == "10 ثانیه",
				string.Join(" | ", ConnectWait.Options.Select(ConnectWait.MenuTitle)));
			Ok("scan kind menu: «پیش‌فرض: اسکن سریع و اتصال سریع», full without the prefix", ScanKind.MenuTitle(false) == "پیش‌فرض: اسکن سریع و اتصال سریع" && ScanKind.MenuTitle(true) == "اسکن کامل تا زمان تعیین‌شده");
			var m10 = RaceBudget.Of(30, ConnectWait.AutoMin10, false); var a0 = RaceBudget.Of(30, 0, false);
			Ok("REPRO 0.13.0-test2 no 10 s pick floor: a saved ‎-10 picks at the first connect (was: held until second 10)", m10.PickNotBefore == TimeSpan.Zero && m10.HoldBeforePick(S(1)) == TimeSpan.Zero && m10.Phase1End(S(1)) == S(1) && ConnectWait.MinPickSec(ConnectWait.AutoMin10) == 0);
			Ok("REPRO 0.13.0-test2 RaceBudget table: quick picks at the first connect for every scan time and connect wait",
				new[] { 10, 20, 30, 0 }.All(T => ConnectWait.Options.Append(ConnectWait.AutoMin10).All(w => { var b = RaceBudget.Of(T, w, false); return new[] { 0.5, 2, 5, 12 }.All(f => b.Phase1End(S(f)) == S(f) && b.HoldBeforePick(S(f)) == TimeSpan.Zero) && b.Finalists == 1; })));
			Ok("auto keeps its upper limits (90 / hybrid 150 / direct 180) and the attempt cap", m10.GiveUpAt(Mode.Auto) == S(90) && m10.GiveUpAt(Mode.Hybrid) == S(150) && m10.GiveUpAt(Mode.Direct) == S(180) && m10.AttemptCap(Mode.Direct) == a0.AttemptCap(Mode.Direct));
			Ok("full 10 s keeps its scan-time floor (a chosen full scan still compares); one family keeps trying until 9", RaceBudget.Of(10, ConnectWait.Auto, true).PickNotBefore == TimeSpan.FromSeconds(9.5) && RaceBudget.Of(10, ConnectWait.Auto, true).Phase1End(S(2)) == S(9));
			Ok("connect wait 10 / 15 s: a 10 s scan gives up at 10 / 15 s; unlimited scan at 10 / 15 s; no pick floor", RaceBudget.Of(10, 10).GiveUpAt(Mode.Auto) == S(10) && RaceBudget.Of(10, 15).GiveUpAt(Mode.Hybrid) == S(15)
				&& RaceBudget.Of(0, 15).GiveUpAt(Mode.Auto) == S(15) && RaceBudget.Of(0, 10).ConnectDeadline(Mode.Direct) == S(10) && RaceBudget.Of(30, 15).PickNotBefore == TimeSpan.Zero);
			Ok("connect wait 15 s never ends before the 30 s scan time", RaceBudget.Of(30, 15).GiveUpAt(Mode.Auto) == TimeSpan.FromSeconds(29.5));
			// wiring: the race uses the user's connect wait + kind, holds the pick, logs the second-family phase-1 change; the menus show the defaults
			string root = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory)));
			while (root != null && !System.IO.File.Exists(System.IO.Path.Combine(root, "src/app/Rah/Engines.cs"))) root = System.IO.Path.GetDirectoryName(root);
			var eng = ReadSrc(root, "src/app/Rah/Engines.cs"); var mf = ReadSrc(root, "src/app/Rah/MainForm.cs"); var me = ReadSrc(root, "src/app/Rah/Methods.cs");
			Ok("wiring: the race holds the pick (HoldBeforePick → Task.Delay) before «انتخاب:»", eng.Contains("var holdPick = budget.HoldBeforePick(clock.Elapsed);") && eng.Contains("try { await Task.Delay(holdPick, ct); }")
				&& eng.IndexOf("try { await Task.Delay(holdPick, ct); }", StringComparison.Ordinal) < eng.IndexOf("log.Report($\"انتخاب: {winner.Name}", StringComparison.Ordinal));
			Ok("wiring: the race budget gets the user's connect wait and scan kind", eng.Contains("new RaceBudget(ScanLevel.For(Methods.ScanSeconds), Methods.ConnectSeconds, Methods.FullScan)"));
			Ok("debug5c wiring: Auto/Foreign add the ready extras; deadline counts them; wave delay absolute",
				eng.Contains("AutoRace.Extras(FenixNet.SignedIn, GhostNet.SignedIn, File.Exists(Paths.Engine(\"xray.exe\")), Methods.SmartAiPriority)")
				&& eng.Contains("budget.GiveUpAt(mode, started.Concat(queued).Any(c => c.Fenix || c.Ghost))")
				&& eng.Contains("RaceBudget.WaveWaitSec(delay, RaceClock?.Elapsed.TotalSeconds ?? 0)")
				&& eng.Contains("new Candidate(Mode.Fenix, ub + 3, un + \"-fenix\")"));
			Ok("wiring: menus label the defaults («پیش‌فرض:»)", mf.Contains("new ToolStripMenuItem(ConnectWait.MenuTitle(o))") && mf.Contains("new ToolStripMenuItem(ScanKind.MenuTitle(f))") && mf.Contains("SettingLabel.Of(ScanLevel.For(o).Title, o == ScanLevel.Default)"));
			Ok("wiring: settings default to the new defaults and keep a saved value", me.Contains("internal static int ConnectSeconds = ConnectWait.Default;") && me.Contains("internal static bool FullScan = ScanKind.Default;")
				&& me.Contains("case \"connect.wait\": ConnectSeconds = int.TryParse(v.Trim(), out int cw) ? ConnectWait.Valid(cw) : ConnectWait.Default; break;") && me.Contains("case \"scan.kind\": FullScan = ScanKind.Parse(v); sawFull = FullScan; break;")
				&& me.Contains("if (migrate && sawFull) FullScan = ScanKind.Default;"));
		}
		// ── 0.11.5: TunGate — اینترنت سیستم پیش از وصل شدن قطع نمی‌شود ──
		{
			var ev = new List<string>(); bool tunUp = false; int window = -1; bool tunWhileNoPre = false;
			var passPre = new HashSet<string> { "B", "C" }; var passPost = new HashSet<string> { "C" }; var preOk = new HashSet<string>();
			var g = new TunGate<string, string>
			{
				PreVerify = async (c, t) => { await Task.Yield(); ev.Add("pre " + c); bool ok = passPre.Contains(c); if (ok) preOk.Add(c); return ok; },
				StartTun = async (c, t) => { await Task.Yield(); if (!preOk.Contains(c)) tunWhileNoPre = true; ev.Add("start " + c); tunUp = true; },
				PostVerify = async (c, w, t) => { await Task.Yield(); window = w; ev.Add("post " + c); return passPost.Contains(c) ? "ok-" + c : null; },
				StopTun = async () => { await Task.Yield(); ev.Add("stop"); tunUp = false; },
				Drop = c => ev.Add("drop " + c),
			};
			var r = g.RunAsync(new List<string> { "A", "B", "C" }, 60000, CancellationToken.None).Result;
			Ok("TUN never started before the method's own end-to-end test passed", !tunWhileNoPre && !ev.Contains("start A"), string.Join(" > ", ev));
			Ok("failed post-TUN check: TUN torn down at once, before the next candidate", ev.IndexOf("stop") > ev.IndexOf("post B") && ev.IndexOf("stop") < ev.IndexOf("pre C"));
			Ok("next candidate used after a failure", r.Cand == "C" && r.Result == "ok-C" && tunUp);
			Ok("post-TUN check window bounded: fast method gets the 12 s base, never the old 25-60 s (0.12.0-e203: was a fixed 8 s)", window == PostTun.BaseMs, $"{window} ms");
			ev.Clear(); passPost.Clear();
			var r2 = g.RunAsync(new List<string> { "B", "C" }, 25000, CancellationToken.None).Result;
			Ok("nothing works: TUN left down (no kill switch, direct internet)", r2.Result == null && !tunUp && ev.Last() != "start C", string.Join(" > ", ev));
			ev.Clear(); passPost.Add("C");
			var g2 = new TunGate<string, string> { PreVerify = g.PreVerify, PostVerify = g.PostVerify, StopTun = g.StopTun, Drop = g.Drop,
				StartTun = async (c, t) => { await Task.Yield(); tunUp = true; throw new InvalidOperationException("sing-box exited"); } };
			bool threw = false; try { g2.RunAsync(new List<string> { "B" }, 8000, CancellationToken.None).Wait(); } catch { threw = true; }
			Ok("TUN start error on the last candidate: TUN torn down, error reported", threw && !tunUp);
		}
		// ── 0.12.0-test stability rule: «connected» only after the in-tunnel data check; KeepLast removed (no TUN without data) ──
		{
			var ev = new List<string>(); bool tunUp = false;
			var passPost = new HashSet<string>();
			var g = new TunGate<string, string>
			{
				PreVerify = async (c, t) => { await Task.Yield(); return true; },
				StartTun = async (c, t) => { await Task.Yield(); ev.Add("start " + c); tunUp = true; },
				PostVerify = async (c, w, t) => { await Task.Delay(30); ev.Add("post " + c); return passPost.Contains(c) ? "ok-" + c : null; },
				StopTun = async () => { await Task.Yield(); ev.Add("stop"); tunUp = false; },
				Drop = c => ev.Add("drop " + c),
				OnTunUp = c => ev.Add("UI-tunup " + c), OnSwitch = c => ev.Add("UI-switch " + c), OnConnected = c => ev.Add("UI-connected " + c),
			};
			passPost.Add("B");
			var r = g.RunAsync(new List<string> { "A", "B" }, 8000, CancellationToken.None).Result;
			Ok("«connected» only after the in-tunnel data check passed (never for a TUN that failed it)",
				!ev.Contains("UI-connected A") && ev.Contains("UI-connected B") && ev.IndexOf("UI-connected B") > ev.IndexOf("post B") && r.Result == "ok-B", string.Join(" > ", ev));
			Ok("data-pass test failed with another candidate left: UI told about the switch, then the next TUN", ev.Contains("UI-switch A") && ev.IndexOf("UI-switch A") < ev.IndexOf("start B") && r.Cand == "B" && r.Result == "ok-B");
			ev.Clear(); passPost.Clear();
			var r2 = g.RunAsync(new List<string> { "A", "B" }, 8000, CancellationToken.None).Result;
			Ok("REPRO 0.11.6 KeepLast: last candidate up but no data → TUN torn down (normal internet), failure — no TUN without data",
				r2.Result == null && !tunUp && ev.LastIndexOf("stop") > ev.IndexOf("post B") && !ev.Any(x => x.StartsWith("UI-connected")), string.Join(" > ", ev));
			ev.Clear();
			var g4 = new TunGate<string, string> { PreVerify = async (c, t) => { await Task.Yield(); return false; }, StartTun = g.StartTun, PostVerify = g.PostVerify, StopTun = g.StopTun, Drop = g.Drop, OnConnected = g.OnConnected };
			var r4 = g4.RunAsync(new List<string> { "B" }, 8000, CancellationToken.None).Result;
			Ok("a method whose own SOCKS test failed never gets a TUN", r4.Result == null && !ev.Contains("start B") && !ev.Contains("UI-connected B"));
		}
		// ── 0.12.0-e203: post-TUN data-check window by method type and measured speed; E203 text names the real cause; demotion ──
		{
			// field log 2026-12-20 11:12–11:49: SOCKS test 0.4–1.8 s, then one round in the fixed 8 s window, in-tunnel DNS (sing-box DoH via
			// the engine, 10 s exchange timeout) not yet answered → E203 «close other proxies» on every method
			Ok("e203: base window above sing-box's 10 s DNS exchange timeout (was 8 s)", PostTun.BaseMs > 10000 && PostTun.WindowMs(0, 400) == PostTun.BaseMs, PostTun.WindowMs(0, 400) + " ms");
			// 0.13.0-test2 (C2, owner 2026-12-25): 0.10.6's windows again — 25 s, 60 s over Psiphon (was 12–20 s)
			Ok("REPRO 0.13.0-test2: data-check window 25 s, never above 60 s", PostTun.BaseMs == 25000 && PostTun.MaxMs == 60000 && PostTun.WindowMs(PostTun.PsiphonFloorMs, 90000) == 60000 && PostTun.WindowMs(0, 30000) == 60000);
			Ok("e203: Psiphon floor 60 s, Tor 55 s, Direct engine and Hybrid 25 s, others the base 25 s",
				PostTun.FloorMs(true, false) == 60000 && PostTun.FloorMs(true, true) == 60000 && PostTun.FloorMs(false, false, true) == 55000 && PostTun.FloorMs(false, true) == 25000 && PostTun.FloorMs(false, false) == PostTun.BaseMs);
			Ok("REPRO 0.13.0-test2: Psiphon gets 60 s even with a fast SOCKS test (field: psiphon-nl SOCKS 0.4 s, failed in 8 s)", PostTun.WindowMs(PostTun.FloorMs(true, false), 400) == 60000);
			Ok("e203: slow SOCKS test scales the window (3 × measured + 4 s) above the 25 s base", PostTun.WindowMs(0, 3000) == 25000 && PostTun.WindowMs(0, 9000) == 31000 && PostTun.WindowMs(PostTun.EngineFloorMs, 10000) == 34000,
				$"{PostTun.WindowMs(0, 3000)} / {PostTun.WindowMs(0, 9000)} / {PostTun.WindowMs(PostTun.EngineFloorMs, 10000)}");
			Ok("e203: the gate's own cap is 60 s", TunGate<string, string>.PostTunMaxMs == 60000);

			var ev = new List<string>(); var windows = new Dictionary<string, int>(); var failed = new List<string>();
			// «psi» passes only when its check gets ≥ 15 s (a slow Psiphon in the field); «slow» needs ≥ 26 s and its SOCKS test takes 8 s
			// (0.13.0-test2: 3 × 8 + 4 = 28 s is above the 25 s base, so only the speed rule gives it enough; was 3 s / 12.5 s under the 12 s base)
			var need = new Dictionary<string, int> { ["psi"] = 15000, ["slow"] = 26000, ["dead"] = int.MaxValue, ["fast"] = 0 };
			TunGate<string, string> Mk() => new TunGate<string, string>
			{
				PreVerify = async (c, t) => { if (c == "slow") await Task.Delay(8000, t); else await Task.Yield(); return c != "nosocks"; },
				StartTun = async (c, t) => { await Task.Yield(); ev.Add("start " + c); },
				PostVerify = async (c, w, t) => { await Task.Yield(); windows[c] = w; return w >= need[c] ? "ok-" + c : null; },
				StopTun = async () => { await Task.Yield(); ev.Add("stop"); }, Drop = c => ev.Add("drop " + c),
				FloorMs = c => PostTun.FloorMs(c == "psi", false), OnDataFail = c => failed.Add(c),
			};
			var gp = Mk(); var rp = gp.RunAsync(new List<string> { "psi" }, TunGate<string, string>.PostTunMaxMs, CancellationToken.None).Result;
			Ok("e203: REPRO slow Psiphon whose data check needs 15 s now connects (the old fixed 8 s gave E203)", rp.Result == "ok-psi" && windows["psi"] == 60000 && gp.LastWindowMs == 60000, $"{(windows.TryGetValue("psi", out var wp) ? wp : -1)} ms");
			var gs = Mk(); var rs = gs.RunAsync(new List<string> { "slow" }, TunGate<string, string>.PostTunMaxMs, CancellationToken.None).Result;
			Ok("e203: the gate scales a slow method's window above the 25 s base (8 s SOCKS test → ≥ 28 s)", rs.Result == "ok-slow" && windows["slow"] >= 27900 && windows["slow"] <= 60000, $"{(windows.TryGetValue("slow", out var wsl) ? wsl : -1)} ms");
			var gf = Mk(); var rf = gf.RunAsync(new List<string> { "fast" }, TunGate<string, string>.PostTunMaxMs, CancellationToken.None).Result;
			Ok("e203: a fast method keeps the base window", windows["fast"] == PostTun.BaseMs);
			var gc = Mk(); var rc = gc.RunAsync(new List<string> { "psi" }, 8000, CancellationToken.None).Result;
			Ok("e203: the caller's cap still holds", windows["psi"] == 8000 && rc.Result == null);
			failed.Clear(); ev.Clear();
			var gd = Mk(); var rd = gd.RunAsync(new List<string> { "nosocks", "dead", "fast" }, TunGate<string, string>.PostTunMaxMs, CancellationToken.None).Result;
			Ok("e203: a method that got a TUN and failed the data check is reported for demotion (not one that failed its SOCKS test, not the winner)",
				failed.Count == 1 && failed[0] == "dead" && rd.Result == "ok-fast", string.Join(",", failed));
			var gn = Mk(); gn.RunAsync(new List<string> { "nosocks" }, TunGate<string, string>.PostTunMaxMs, CancellationToken.None).Wait();
			var gt = Mk(); gt.RunAsync(new List<string> { "dead" }, TunGate<string, string>.PostTunMaxMs, CancellationToken.None).Wait();
			Ok("e203: the gate tells whether any TUN came up (data check ran) and resets per run", !gn.AnyTunUp && gt.AnyTunUp && gt.LastWindowMs == PostTun.BaseMs);
			gt.RunAsync(new List<string> { "nosocks" }, TunGate<string, string>.PostTunMaxMs, CancellationToken.None).Wait();
			Ok("e203: AnyTunUp reset at the start of a run", !gt.AnyTunUp);

			string hTimeout = PostTun.E203Hint(true, false, 20000), hLeak = PostTun.E203Hint(true, true, 20000), hNoTun = PostTun.E203Hint(false, false, 0);
			Ok("e203: REPRO data-check timeout is not blamed on other proxies (old text ended «VPN/پروکسی دیگر را ببندید» for every E203)",
				!hTimeout.Contains("را ببندید") && hTimeout.Contains("20 ثانیه") && hTimeout.Contains("نشانهٔ VPN/پروکسی دیگر نیست"), hTimeout);
			Ok("e203: a leak (exit = own IP / Iran) still says to close another VPN/proxy", hLeak == PostTun.HintLeak && hLeak.Contains("را ببندید"));
			Ok("e203: no TUN at all (every SOCKS test failed) is not blamed on other proxies", hNoTun == PostTun.HintNoTun && !hNoTun.Contains("را ببندید"));

			string root = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory));
			while (root != null && !System.IO.File.Exists(System.IO.Path.Combine(root, "src/app/Rah/Engines.cs"))) root = System.IO.Path.GetDirectoryName(root);
			if (root == null) Ok("repo root found for e203 wiring checks", false);
			else
			{
				string eng = ReadSrc(root, "src/app/Rah/Engines.cs").Replace("\r", "");
				Ok("e203 wiring: the connect's gate gets the method-type floor and the demotion hook",
					eng.Contains("FloorMs = c => PostTun.FloorMs(c.Psiphon, c.Hybrid || (c.Outline && !c.Psiphon), c.Tor),")
					&& eng.Contains("OnDataFail = c => DemoteAfterDataFail(c, ranked.Count > 1 || LastRaceSize > 1, NetWatch.UplinkId, log),")
					&& eng.Contains("var (cand, got) = await gate.RunAsync(ranked, TunGate<Candidate, Trace>.PostTunMaxMs, ct);"));
				int iThrow = eng.IndexOf("throw new RahException(Err.NoSystemTraffic,");
				Ok("e203 wiring: E203 detail starts with the cause hint (leak only from the exit criterion); no fixed «close other VPN/proxy»",
					iThrow > 0 && eng.IndexOf("$\"{PostTun.E203Hint(gate.AnyTunUp, leak, gate.LastWindowMs)}؛ ", iThrow) == eng.IndexOf("$\"", iThrow)
					&& eng.Contains("bool leak = (lastV?.Why ?? \"\").StartsWith(TunCheck.CritExit, StringComparison.Ordinal);") && !eng.Contains("VPN/پروکسی دیگر را ببندید"));
				int iD = eng.IndexOf("internal static void DemoteAfterDataFail(");
				Ok("e203 wiring: demotion forgets the network's scan cache on disk and cuts the method for 10 min only when there are alternatives",
					iD > 0 && eng.IndexOf("if (alternatives) { RouteCuts.Shared.Cut(c.Name, uplink, RouteCuts.Now);", iD) > iD && eng.IndexOf("var m = ForgetScanCache(c, uplink);", iD) > iD);
				int iF = eng.IndexOf("internal static string ForgetScanCache(");
				Ok("e203 wiring: ForgetScanCache covers BPB, BPB-NAT64, warpscout and scan-cache.txt",
					iF > 0 && eng.IndexOf("BpbWarpScan.Forget(uplink) ?", iF) > iF && eng.IndexOf("BpbWarpScan.Forget(uplink, cc) ?", iF) > iF
					&& eng.IndexOf("WarpscoutScan.Forget(uplink, ws) ?", iF) > iF && eng.IndexOf("EndpointScan.ForgetPeer(a.ScanKey, ep) ?", iF) > iF);
				// 0.13.0-tunfix: the recovery's in-tunnel check no longer takes the connect's 25 s / 60 s floor (owner: fail fast after a repair)
				Ok("tunfix wiring: recovery's in-tunnel check uses the short recovery budget (Psiphon its own), not the connect's window",
					eng.Contains("internal static int RecoveryTunWindowMs(Candidate a) => RecoveryTun.WindowMs(a != null && (a.Psiphon || a.Outline));")
					&& eng.Contains("while (sw.Elapsed.TotalSeconds < OutlineBudget.TraceCapSec(Hybrid))"));
			}
		}
		// ── 0.13.0-diag (log only): Candidate.Restart's diagnostic line for the engine-kill gate (old PIDs, disposal, port free, port owners) ──
		{
			string busy = RestartDiag.Line(10884, new[] { 4100, 4200 }, false, 8001, false, 3000, "4100:xray");
			Ok("diag: busy-port line names old PIDs, disposal, wait and owners",
				busy == "diag restart port=10884 old_pids=4100,4200 dispose_ok=0 dispose_ms=8001 port_free=0 wait_ms=3000 owners=4100:xray killed=0 freed_after_kill=0", busy);
			string free = RestartDiag.Line(10884, new List<int>(), true, 40, true, 0, "ignored");
			Ok("diag: free-port line has no owners and '-' for no old PID", free == "diag restart port=10884 old_pids=- dispose_ok=1 dispose_ms=40 port_free=1 wait_ms=0", free);
			Ok("diag: busy port with unknown owners says '?'", RestartDiag.Line(1, null, true, 0, false, 3000, "").Contains(" owners=? killed=0"));
			string ns = "\r\nActive Connections\r\n\r\n  Proto  Local Address          Foreign Address        State           PID\r\n"
				+ "  TCP    127.0.0.1:10884        0.0.0.0:0              LISTENING       10100\r\n"
				+ "  TCP    127.0.0.1:10884        127.0.0.1:51000        ESTABLISHED     4242\r\n"
				+ "  TCP    127.0.0.1:51000        127.0.0.1:10884        ESTABLISHED     999\r\n"
				+ "  TCP    0.0.0.0:108840         0.0.0.0:0              LISTENING       7\r\n"
				+ "  TCP    [::1]:10884            [::]:0                 LISTENING       10100\r\n"
				+ "  TCP    127.0.0.1:10885        0.0.0.0:0              LISTENING       555\r\n";
			var lp = RestartDiag.ListenPids(ns, 10884);
			Ok("diag: netstat parse keeps only LISTENING on that exact port, each PID once", lp.Count == 1 && lp[0] == 10100, string.Join(",", lp));
			Ok("diag: netstat parse of another port", RestartDiag.ListenPids(ns, 10885).Count == 1 && RestartDiag.ListenPids(ns, 10885)[0] == 555);
			var own = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(10100, "xray"), new KeyValuePair<int, string>(77, "RahVPN"),
				new KeyValuePair<int, string>(88, "chrome"), new KeyValuePair<int, string>(99, null), new KeyValuePair<int, string>(10100, "XRAY"), new KeyValuePair<int, string>(66, "Sing-Box") };
			var kill = RestartDiag.OwnEngineListeners(own, new[] { "sing-box", "xray" }, 77);
			Ok("portfix: only our own engines on the port are killed (case-insensitive, each once; never self, another program or an unknown PID)",
				kill.Count == 2 && kill[0] == 10100 && kill[1] == 66, string.Join(",", kill));
			Ok("portfix: this app is never killed even if its name were an engine name", RestartDiag.OwnEngineListeners(own, new[] { "RahVPN" }, 77).Count == 0);
			Ok("portfix: owners text", RestartDiag.Owners(own) == "10100:xray,77:RahVPN,88:chrome,99:gone,10100:XRAY,66:Sing-Box", RestartDiag.Owners(own));
			string kl = RestartDiag.Line(10884, new[] { 1 }, true, 5, false, 3000, "10100:xray", 1, true);
			Ok("portfix: busy line reports the kill and whether the port came free", kl.EndsWith(" owners=10100:xray killed=1 freed_after_kill=1"), kl);
			Ok("diag: empty netstat → no PIDs", RestartDiag.ListenPids("", 10884).Count == 0 && RestartDiag.ListenPids(null, 10884).Count == 0);
			string droot = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory));
			while (droot != null && !System.IO.File.Exists(System.IO.Path.Combine(droot, "src/app/Rah/Engines.cs"))) droot = System.IO.Path.GetDirectoryName(droot);
			if (droot == null) Ok("diag: repo root found", false);
			else
			{
				string de = ReadSrc(droot, "src/app/Rah/Engines.cs").Replace("\r", "");
				Ok("diag wiring: Restart records the port-free result and owners", de.Contains("bool portFree = Tunnel.WaitPortFree(waitPort, 3000);")
					&& de.Contains("LastRestartDiag = RestartDiag.Line(waitPort, oldPids, disposeOk, disposeMs, portFree, waitMs, owners, killed, freedAfterKill);"));
				Ok("portfix wiring: a held port kills only our own engine listeners, then waits again", de.Contains("foreach (var id in RestartDiag.OwnEngineListeners(own, Proc.EngineNames, SelfPid)) { Proc.KillTree(id); killed++; }")
					&& de.Contains("if (killed > 0) freedAfterKill = Tunnel.WaitPortFree(waitPort, 1500);"));
				Ok("portfix wiring: no new engine on a port still held", de.Contains("if (!portFree && !freedAfterKill) { PortHeld = true; return; }") && de.Contains("PortHeld = false;"));
				Ok("portfix wiring: a held port fails the restart at once (next try / fresh race, no 15 s SOCKS wait)",
					de.Contains("if (a.PortHeld) throw new InvalidOperationException(\"engine port held by another program, engine not started\");"));
				Ok("diag wiring: Restart records disposal result and old PIDs", de.Contains("bool disposeOk = Cleanup.DisposeAll(old, 8000);") && de.Contains("if (p != null) oldPids.Add(p.Pid); if (h != null) oldPids.Add(h.Pid);"));
				Ok("diag wiring: the recovery log line carries the diag", de.Contains("(attempt == 0 ? \"آخرین نشانی سالم\" : \"اسکن تازه\")}) {a.LastRestartDiag}\");"));
				Ok("diag wiring: owners parsed from netstat", de.Contains("RestartDiag.ListenPids(o, port)"));
			}
		}
		// ── 0.12.0-test EngineRecovery: engine died/stalled → TUN down at once, engine restarted outside, SOCKS check, TUN back, in-tunnel check ──
		{
			var ev = new List<string>(); bool tun = true; int restarts = 0; var tries = new List<int>();
			Func<int, CancellationToken, Task> fakeDelay = async (ms, t) => { ev.Add("wait " + ms); await Task.Delay(Math.Min(ms, 15), t); };
			EngineRecovery Mk(Func<int, bool> socksOk, Func<bool> tunOk, Func<CancellationToken, Task> startTun = null) => new EngineRecovery
			{
				StopTun = async () => { await Task.Yield(); ev.Add("stop-tun"); tun = false; },
				RestartEngine = async (n, t) => { await Task.Yield(); restarts++; tries.Add(n); ev.Add("restart"); },
				VerifySocks = async t => { await Task.Yield(); bool ok = socksOk(restarts); ev.Add(ok ? "socks-ok" : "socks-fail"); return ok; },
				StartTun = startTun ?? (async t => { await Task.Yield(); ev.Add("start-tun"); tun = true; }),
				VerifyTun = async t => { await Task.Yield(); bool ok = tunOk(); ev.Add(ok ? "tun-ok" : "tun-fail"); return ok; },
				Delay = fakeDelay, SocksWaitMs = 200, TunUp = () => tun,
			};
			TimeSpan T(double s) => TimeSpan.FromSeconds(s);
			var b = new RecoveryBudget();
			var o1 = Mk(n => true, () => true).RunAsync(b, T(0), CancellationToken.None).Result;
			string s1 = string.Join(" > ", ev);
			Ok("REPRO engine died: TUN and routes removed first (before the restart), engine restarted outside the tunnel",
				ev.Count > 1 && ev[0] == "stop-tun" && ev.IndexOf("restart") > 0, s1);
			Ok("TUN back only after data passed through the engine's SOCKS, then the in-tunnel check → Recovered",
				o1 == EngineRecovery.Outcome.Recovered && ev.IndexOf("socks-ok") > ev.IndexOf("restart") && ev.IndexOf("start-tun") > ev.IndexOf("socks-ok") && ev.IndexOf("tun-ok") > ev.IndexOf("start-tun") && tun, s1);
			Ok("first recovery in the window starts at once (no wait)", !ev.Any(x => x.StartsWith("wait ") && x != "wait " + EngineRecovery.SocksPollMs), s1);
			// 0.12.0-test fast recovery: the second recovery in the window also starts at once (CI: engine kill 20 s after a stall repair
			// waited 3 s here); the third one waits 3 s — after the TUN is already down
			ev.Clear(); tun = true; restarts = 0;
			var o2 = Mk(n => true, () => true).RunAsync(b, T(20), CancellationToken.None).Result;
			Ok("REPRO fast recovery: second recovery in 5 min starts at once (was a 3 s backoff), TUN down first", o2 == EngineRecovery.Outcome.Recovered && ev[0] == "stop-tun" && !ev.Any(x => x.StartsWith("wait ") && x != "wait " + EngineRecovery.SocksPollMs), string.Join(" > ", ev));
			ev.Clear(); tun = true; restarts = 0;
			Mk(n => true, () => true).RunAsync(b, T(40), CancellationToken.None).Wait();
			Ok("backoff grows: third recovery waits 3 s — after the TUN is already down", ev[0] == "stop-tun" && ev.IndexOf("wait 3000") > 0 && ev.IndexOf("wait 3000") < ev.IndexOf("restart"), string.Join(" > ", ev));
			ev.Clear(); tun = true; restarts = 0;
			var o4 = Mk(n => true, () => true).RunAsync(b, T(60), CancellationToken.None).Result;
			Ok("cap: 3 recoveries per 5 min — the 4th is refused, but the TUN still comes down (never a TUN without an engine)",
				o4 == EngineRecovery.Outcome.CapReached && ev.Count >= 1 && ev[0] == "stop-tun" && !ev.Contains("restart") && !ev.Contains("start-tun") && !tun, string.Join(" > ", ev));
			ev.Clear(); tun = true; restarts = 0;
			var o5 = Mk(n => true, () => true).RunAsync(b, T(301), CancellationToken.None).Result;
			Ok("cap window rolls: allowed again 5 min after the first one", o5 == EngineRecovery.Outcome.Recovered, string.Join(" > ", ev));
			// 0.12.0-e203c: the 3 s wait is a crash-loop guard — it applies only when the previous recovery was < QuietSec ago.
			// REPRO CI 50607132190: two stall repairs 60 s apart, then the engine killed 96 s after the last one → waited 3 s, «connected» at 5.47 s
			{
				var bq = new RecoveryBudget(); int w0, w1, w2;
				bq.TryTake(T(0), out w0); bq.TryTake(T(60), out w1); bq.TryTake(T(156), out w2);
				Ok("REPRO e203c: third recovery 96 s after a healthy spell starts at once (no 3 s wait), cap unchanged", w0 == 0 && w1 == 0 && w2 == 0 && bq.Count(T(156)) == 3 && !bq.TryTake(T(157), out _), $"{w0}/{w1}/{w2}");
				ev.Clear(); tun = true; restarts = 0;
				var bq2 = new RecoveryBudget(); bq2.TryTake(T(0), out _); bq2.TryTake(T(60), out _);
				var oq = Mk(n => true, () => true).RunAsync(bq2, T(156), CancellationToken.None).Result;
				Ok("REPRO e203c: engine kill after a healthy spell → restart without any budget wait", oq == EngineRecovery.Outcome.Recovered && ev[0] == "stop-tun" && !ev.Any(x => x.StartsWith("wait ") && x != "wait " + EngineRecovery.SocksPollMs), string.Join(" > ", ev));
				// a loop still waits: measured from the LAST recovery (not the first), and the quiet spell is 60 s
				var bl = new RecoveryBudget(); int l2, m2;
				bl.TryTake(T(0), out _); bl.TryTake(T(50), out _); bl.TryTake(T(100), out l2);
				var bm = new RecoveryBudget(); bm.TryTake(T(0), out _); bm.TryTake(T(10), out _); bm.TryTake(T(69), out m2);
				Ok("e203c: crash loop still backs off — third recovery 50 s / 59 s after the previous one waits 3 s", l2 == 3000 && m2 == 3000 && RecoveryBudget.QuietSec == 60, $"{l2}/{m2}");
			}
			Ok("budget waits 0 / 0 / 3 s (was 0 / 3 / 10), cap still 3 per 300 s", RecoveryBudget.Max == 3 && RecoveryBudget.WindowSec == 300 && RecoveryBudget.WaitMs[0] == 0 && RecoveryBudget.WaitMs[1] == 0 && RecoveryBudget.WaitMs[2] == 3000);
			// engine never carries data through its SOCKS → TUN stays down, engine tried EngineTries times with a backoff between
			ev.Clear(); tun = true; restarts = 0; tries.Clear();
			var o6 = Mk(n => false, () => true).RunAsync(new RecoveryBudget(), T(0), CancellationToken.None).Result;
			Ok("engine without data through its SOCKS: TUN never comes back (normal internet), EngineDown",
				o6 == EngineRecovery.Outcome.EngineDown && !ev.Contains("start-tun") && !tun && restarts == EngineRecovery.EngineTries, string.Join(" > ", ev));
			Ok("engine retried with a backoff between tries", ev.IndexOf("wait " + EngineRecovery.BackoffMs[0]) > ev.IndexOf("restart") && ev.LastIndexOf("restart") > ev.IndexOf("wait " + EngineRecovery.BackoffMs[0]), string.Join(" > ", ev));
			Ok("REPRO fast recovery: retry backoff ≤ 1 s (was 2 s)", EngineRecovery.BackoffMs[0] <= 1000, EngineRecovery.BackoffMs[0] + " ms");
			Ok("REPRO fast recovery: first try reuses the last good endpoint (try 0), the retry rescans (try 1)", tries.Count == 2 && tries[0] == 0 && tries[1] == 1, string.Join(",", tries));
			ev.Clear(); tun = true; restarts = 0;
			var o7 = Mk(n => n >= 2, () => true).RunAsync(new RecoveryBudget(), T(0), CancellationToken.None).Result;
			Ok("second engine try that carries data → Recovered", o7 == EngineRecovery.Outcome.Recovered && restarts == 2 && tun, string.Join(" > ", ev));
			// SOCKS polled while the engine connects (slow engines): data on the 3rd poll still counts
			ev.Clear(); tun = true; restarts = 0; int polls = 0;
			var o8 = Mk(n => ++polls >= 3, () => true).RunAsync(new RecoveryBudget(), T(0), CancellationToken.None).Result;
			Ok("SOCKS polled until SocksWaitMs (engine still connecting) → Recovered with one restart", o8 == EngineRecovery.Outcome.Recovered && restarts == 1 && polls == 3, string.Join(" > ", ev));
			// TUN back but no data through it → TUN removed again
			ev.Clear(); tun = true; restarts = 0;
			var o9 = Mk(n => true, () => false).RunAsync(new RecoveryBudget(), T(0), CancellationToken.None).Result;
			Ok("TUN back but the in-tunnel check fails → TUN removed again (normal internet), TunDown", o9 == EngineRecovery.Outcome.TunDown && !tun && ev.Last() == "stop-tun", string.Join(" > ", ev));
			ev.Clear(); tun = true; restarts = 0;
			var o10 = Mk(n => true, () => true, async t => { await Task.Yield(); ev.Add("start-tun"); tun = true; throw new InvalidOperationException("sing-box exited"); }).RunAsync(new RecoveryBudget(), T(0), CancellationToken.None).Result;
			Ok("TUN start error → TUN removed, TunDown", o10 == EngineRecovery.Outcome.TunDown && !tun && ev.Last() == "stop-tun", string.Join(" > ", ev));
			// cancellation (teardown) while the engine is being checked: no TUN started afterwards
			ev.Clear(); tun = true; restarts = 0;
			using (var cts = new CancellationTokenSource())
			{
				var rc = Mk(n => { cts.Cancel(); return true; }, () => true);
				bool cancelled = false;
				try { rc.RunAsync(new RecoveryBudget(), T(0), cts.Token).Wait(); } catch (AggregateException ae) when (ae.InnerException is OperationCanceledException) { cancelled = true; }
				Ok("teardown cancels the recovery: no TUN started after the cancel", cancelled && !ev.Contains("start-tun") && !tun, string.Join(" > ", ev));
			}
			ev.Clear(); tun = true; restarts = 0;
			var rx = Mk(n => true, () => true); rx.VerifySocks = async t => { await Task.Yield(); throw new System.IO.IOException("socks refused"); };
			var o11 = rx.RunAsync(new RecoveryBudget(), T(0), CancellationToken.None).Result;
			Ok("SOCKS test error counts as no data (TUN stays down)", o11 == EngineRecovery.Outcome.EngineDown && !ev.Contains("start-tun") && !tun, string.Join(" > ", ev));

			// ── 0.12.0-test fast recovery: hedged SOCKS check, hard per-probe cap, give up on a route-cut verdict ──
			// a probe stuck on a dead connection (first one after the restart) must not hold the next one back
			ev.Clear(); tun = true; restarts = 0; int calls = 0, inFlight = 0, maxIn = 0;
			var rh = Mk(n => true, () => true); rh.SocksWaitMs = 5000; rh.SocksProbeMs = 2000;
			rh.VerifySocks = async t =>
			{
				int k = Interlocked.Increment(ref calls); int f = Interlocked.Increment(ref inFlight); lock (ev) maxIn = Math.Max(maxIn, f);
				try { if (k == 1) { await Task.Delay(2000, t); return false; } await Task.Yield(); return true; }
				finally { Interlocked.Decrement(ref inFlight); }
			};
			var swh = System.Diagnostics.Stopwatch.StartNew();
			var oh = rh.RunAsync(new RecoveryBudget(), T(0), CancellationToken.None).Result;
			Ok("REPRO hedged SOCKS check: a hung first probe does not delay the next (data in < 1 s; sequential: ~2 s)", oh == EngineRecovery.Outcome.Recovered && swh.ElapsedMilliseconds < 1000 && maxIn >= 2, swh.ElapsedMilliseconds + " ms, max in flight " + maxIn);
			// probes that ignore their token and never finish: each is cut at SocksProbeMs, the check ends at SocksWaitMs (no hang)
			ev.Clear(); tun = true; restarts = 0; int started = 0;
			var rn = Mk(n => true, () => true); rn.SocksWaitMs = 300; rn.SocksProbeMs = 150;
			rn.VerifySocks = t => { Interlocked.Increment(ref started); return new TaskCompletionSource<bool>().Task; };
			var jn = rn.RunAsync(new RecoveryBudget(), T(0), CancellationToken.None);
			bool endedN = jn.Wait(8000);
			Ok("REPRO probe that never answers is cut at SocksProbeMs: EngineDown, TUN stays down (no hang)", endedN && jn.Result == EngineRecovery.Outcome.EngineDown && !tun && !ev.Contains("start-tun"), $"ended={endedN} started={started}");
			Ok("hedge keeps at most SocksInFlight probes running", EngineRecovery.SocksInFlight >= 2 && EngineRecovery.SocksInFlight <= 4 && EngineRecovery.SocksProbeMinMs <= 3000 && EngineRecovery.SocksPollMs <= 500);
			// E301 diagnosis «route abroad cut» lands during the recovery: stop waiting for the same engine, no second try
			ev.Clear(); tun = true; restarts = 0; bool cut = false;
			var rg = Mk(n => false, () => true); rg.SocksWaitMs = 3000; rg.Delay = async (ms, t) => { ev.Add("wait " + ms); await Task.Delay(Math.Min(ms, 30), t); };
			rg.VerifySocks = async t => { await Task.Yield(); cut = true; return false; };
			rg.GiveUp = () => cut;
			var swg = System.Diagnostics.Stopwatch.StartNew();
			var og = rg.RunAsync(new RecoveryBudget(), T(0), CancellationToken.None).Result;
			Ok("REPRO route-cut verdict during the recovery: check ends at once, no second engine try, TUN stays down (fresh race next)",
				og == EngineRecovery.Outcome.EngineDown && restarts == 1 && !tun && !ev.Contains("start-tun") && swg.ElapsedMilliseconds < 1500, $"{swg.ElapsedMilliseconds} ms restarts={restarts}");
			// 0.13.0-test2 (owner 2026-12-25, telemetry E312 «no data» restarts 3 s into a stall): a STALL restarts the engine in place, the TUN stays
			ev.Clear(); tun = true; restarts = 0;
			var ok1 = Mk(n => true, () => true).RunAsync(new RecoveryBudget(), T(0), CancellationToken.None, keepTun: true).Result;
			Ok("REPRO 0.13.0-test2 stall recovery keeps the TUN: no stop-tun / start-tun, engine restarted, SOCKS then in-tunnel check → Recovered",
				ok1 == EngineRecovery.Outcome.Recovered && tun && !ev.Contains("stop-tun") && !ev.Contains("start-tun") && ev.IndexOf("restart") >= 0 && ev.IndexOf("tun-ok") > ev.IndexOf("socks-ok"), string.Join(" > ", ev));
			ev.Clear(); tun = true; restarts = 0;
			var full = new RecoveryBudget(); for (int i = 0; i < RecoveryBudget.Max; i++) full.TryTake(T(i), out _);
			var ok2 = Mk(n => true, () => true).RunAsync(full, T(10), CancellationToken.None, keepTun: true).Result;
			Ok("stall over the shared cap: nothing touched (TUN up, no restart) → CapReached", ok2 == EngineRecovery.Outcome.CapReached && tun && ev.Count == 0, string.Join(" > ", ev));
			ev.Clear(); tun = true; restarts = 0;
			var ok3 = Mk(n => false, () => true).RunAsync(new RecoveryBudget(), T(0), CancellationToken.None, keepTun: true).Result;
			Ok("stall: the restarted engine carries nothing → only then the TUN comes down (EngineDown)", ok3 == EngineRecovery.Outcome.EngineDown && !tun && ev.Last() == "stop-tun" && ev.IndexOf("stop-tun") > ev.IndexOf("restart"), string.Join(" > ", ev));
			ev.Clear(); tun = true; restarts = 0;
			var ok4 = Mk(n => true, () => false).RunAsync(new RecoveryBudget(), T(0), CancellationToken.None, keepTun: true).Result;
			Ok("stall: in-tunnel check fails after the restart → TUN removed (TunDown)", ok4 == EngineRecovery.Outcome.TunDown && !tun && ev.Last() == "stop-tun" && !ev.Contains("start-tun"), string.Join(" > ", ev));
			// ── 0.13.0 kill switch holder: engine death under the hold never opens foreign traffic ──
			Ok("kill switch plan: hold only while the user wants the connection; failure under a held TUN retries, never races open",
				KillSwitchPlan.Hold(true, true) && !KillSwitchPlan.Hold(false, true) && !KillSwitchPlan.Hold(true, false)
				&& KillSwitchPlan.After(true, true) == KillSwitchPlan.AfterFailure.HoldAndRetry
				&& KillSwitchPlan.After(true, false) == KillSwitchPlan.AfterFailure.RaceOrDisconnect
				&& KillSwitchPlan.After(false, true) == KillSwitchPlan.AfterFailure.RaceOrDisconnect
				&& KillSwitchPlan.RetryAfterMs == 30000);
			ev.Clear(); tun = true; restarts = 0;
			var hk1 = Mk(n => true, () => true).RunAsync(new RecoveryBudget(), T(0), CancellationToken.None, holdTun: true).Result;
			Ok("REPRO kill switch: engine died → TUN held (no stop-tun/start-tun), engine restarted in place, SOCKS + in-TUN check → Recovered",
				hk1 == EngineRecovery.Outcome.Recovered && tun && !ev.Contains("stop-tun") && !ev.Contains("start-tun") && ev.IndexOf("restart") >= 0 && ev.IndexOf("tun-ok") > ev.IndexOf("socks-ok"), string.Join(" > ", ev));
			ev.Clear(); tun = true; restarts = 0;
			var hkRec = Mk(n => false, () => true);
			var hk2 = hkRec.RunAsync(new RecoveryBudget(), T(0), CancellationToken.None, holdTun: true).Result;
			Ok("REPRO kill switch: engine carries nothing → EngineDown but TUN stays held blocking (no stop-tun, TunDown=false)",
				hk2 == EngineRecovery.Outcome.EngineDown && tun && !ev.Contains("stop-tun") && !hkRec.TunDown && restarts == EngineRecovery.EngineTries, string.Join(" > ", ev));
			ev.Clear(); tun = true; restarts = 0;
			var hkRec3 = Mk(n => true, () => false);
			var hk3 = hkRec3.RunAsync(new RecoveryBudget(), T(0), CancellationToken.None, keepTun: true, holdTun: true).Result;
			Ok("REPRO kill switch: in-TUN check fails → TunDown outcome but TUN stays held blocking (stall removal overridden)",
				hk3 == EngineRecovery.Outcome.TunDown && tun && !ev.Contains("stop-tun") && !hkRec3.TunDown, string.Join(" > ", ev));
			ev.Clear(); tun = true; restarts = 0;
			var hkFull = new RecoveryBudget(); for (int i = 0; i < RecoveryBudget.Max; i++) hkFull.TryTake(T(i), out _);
			var hk4 = Mk(n => true, () => true).RunAsync(hkFull, T(10), CancellationToken.None, holdTun: true).Result;
			Ok("kill switch: cap reached on engine death → nothing restarted, TUN stays held (never removed for the cap)",
				hk4 == EngineRecovery.Outcome.CapReached && tun && ev.Count == 0, string.Join(" > ", ev));
			// sing-box itself died: TUN really down → blocker TUN raised FIRST (before restart, before the cap)
			ev.Clear(); tun = false; restarts = 0;
			var hk5 = Mk(n => true, () => true).RunAsync(new RecoveryBudget(), T(0), CancellationToken.None, holdTun: true).Result;
			Ok("REPRO kill switch: sing-box died → blocker TUN raised first, then engine restart under it → Recovered",
				hk5 == EngineRecovery.Outcome.Recovered && tun && ev.Count > 1 && ev[0] == "start-tun" && ev.IndexOf("restart") > 0 && !ev.Contains("stop-tun"), string.Join(" > ", ev));
			ev.Clear(); tun = false; restarts = 0;
			var hkFull2 = new RecoveryBudget(); for (int i = 0; i < RecoveryBudget.Max; i++) hkFull2.TryTake(T(i), out _);
			var hk6 = Mk(n => true, () => true).RunAsync(hkFull2, T(10), CancellationToken.None, holdTun: true).Result;
			Ok("kill switch: sing-box died over the cap → blocker TUN still raised first, CapReached, no restart",
				hk6 == EngineRecovery.Outcome.CapReached && tun && ev.Count == 1 && ev[0] == "start-tun", string.Join(" > ", ev));
			ev.Clear(); tun = false; restarts = 0;
			var hkRec7 = Mk(n => true, () => true, async t => { await Task.Yield(); ev.Add("start-tun"); throw new InvalidOperationException("sing-box exited"); });
			var hk7 = hkRec7.RunAsync(new RecoveryBudget(), T(0), CancellationToken.None, holdTun: true).Result;
			Ok("kill switch: blocker TUN cannot be raised → TunDown with TunDown=true (only then may the caller race/disconnect)",
				hk7 == EngineRecovery.Outcome.TunDown && !tun && hkRec7.TunDown && !ev.Contains("restart"), string.Join(" > ", ev));
			// sing-box dies mid-recovery (TUN drops during the SOCKS check): the blocker is raised again on the failure exit
			ev.Clear(); tun = true; restarts = 0;
			var hkRec8 = Mk(n => { tun = false; return false; }, () => true);
			var hk8 = hkRec8.RunAsync(new RecoveryBudget(), T(0), CancellationToken.None, holdTun: true).Result;
			Ok("REPRO kill switch: TUN dropped mid-recovery → blocker raised again before EngineDown returns (held invariant)",
				hk8 == EngineRecovery.Outcome.EngineDown && tun && ev.Contains("start-tun") && !ev.Contains("stop-tun") && !hkRec8.TunDown, string.Join(" > ", ev));
			// ONE limiter: LinkHealth and the engine recovery take from the same RecoveryBudget (was two caps → up to 6 interruptions per 5 min)
			var lh = new LinkHealth();
			Ok("REPRO 0.13.0-test2 one shared cap: 2 recoveries + 1 fresh race fill it; a 4th action of either kind is refused",
				lh.Budget.TryTake(T(0), out _) && lh.Budget.TryTake(T(1), out _) && lh.TakeAutoReconnect(T(2)) && !lh.TakeAutoReconnect(T(3)) && !lh.AutoReconnectAllowed(T(3)) && !lh.Budget.TryTake(T(4), out _)
				&& lh.AutoReconnectAllowed(T(301)) && LinkHealth.MaxAutoReconnects == RecoveryBudget.Max);
			// RestartArgs: try 0 = last good endpoint (--quick-reconnect even after a fresh-scan race), later tries rescan
			string a0 = "--masque --bind 127.0.0.1:10900 --scan turbo -4 --no-quick-reconnect --fragment --config x";
			Ok("REPRO restart try 0 reuses the last good endpoint (--no-quick-reconnect → --quick-reconnect)", EngineRecovery.RestartArgs(a0, 0) == a0.Replace("--no-quick-reconnect", "--quick-reconnect"), EngineRecovery.RestartArgs(a0, 0));
			string q0 = a0.Replace("--no-quick-reconnect", "--quick-reconnect");
			Ok("restart try 1 rescans (--quick-reconnect → --no-quick-reconnect); try 0 keeps --quick-reconnect", EngineRecovery.RestartArgs(q0, 1) == a0 && EngineRecovery.RestartArgs(q0, 0) == q0 && EngineRecovery.RestartArgs(a0, 1) == a0, EngineRecovery.RestartArgs(q0, 1));
			Ok("args without the flag (rah-outline, xray) unchanged", EngineRecovery.RestartArgs("-mode direct -listen 127.0.0.1:1", 0) == "-mode direct -listen 127.0.0.1:1" && EngineRecovery.RestartArgs("-mode direct", 1) == "-mode direct" && EngineRecovery.RestartArgs(null, 0) == null);
			// FirstTrueAsync on its own: stop, cap
			var f1 = EngineRecovery.FirstTrueAsync(async t => { await Task.Delay(5000, t); return true; }, 50, 5000, 10000, 2, null, CancellationToken.None, stop: () => true);
			Ok("FirstTrueAsync: stop → false at once", f1.Wait(1000) && !f1.Result);
			var swf = System.Diagnostics.Stopwatch.StartNew();
			var f2 = EngineRecovery.FirstTrueAsync(async t => { await Task.Delay(30, t); return false; }, 50, 1000, 300, 2, null, CancellationToken.None);
			Ok("FirstTrueAsync: all false → false soon after the cap", f2.Wait(3000) && !f2.Result && swf.ElapsedMilliseconds >= 250, swf.ElapsedMilliseconds + " ms");
			// P0 resurrection fence: teardown/close cancels while RestartEngine is spawning (it ignores the
			// token and returns normally) → RunAsync must throw cancelled and never verify / raise the TUN
			{
				var cts = new CancellationTokenSource(); bool socks = false, tunStarted = false;
				var rec = new EngineRecovery
				{
					StopTun = () => Task.CompletedTask,
					RestartEngine = (n, c) => { cts.Cancel(); return Task.CompletedTask; },
					VerifySocks = c => { socks = true; return Task.FromResult(true); },
					StartTun = c => { tunStarted = true; return Task.CompletedTask; },
					VerifyTun = c => Task.FromResult(true),
					Delay = (ms, c) => Task.CompletedTask,
				};
				bool cancelled = false;
				try { rec.RunAsync(new RecoveryBudget(), TimeSpan.Zero, cts.Token).Wait(); }
				catch (AggregateException ex) { cancelled = ex.InnerException is OperationCanceledException; }
				Ok("REPRO P0: cancel during RestartEngine → cancelled, no SOCKS verify, no TUN resurrection", cancelled && !socks && !tunStarted);
			}
			{
				var cts = new CancellationTokenSource(); bool restarted = false; var budget = new RecoveryBudget();
				var rec = new EngineRecovery
				{
					StopTun = () => { cts.Cancel(); return Task.CompletedTask; },
					RestartEngine = (n, c) => { restarted = true; return Task.CompletedTask; },
					VerifySocks = c => Task.FromResult(true),
					StartTun = c => Task.CompletedTask,
					VerifyTun = c => Task.FromResult(true),
					Delay = (ms, c) => Task.CompletedTask,
				};
				bool cancelled = false;
				try { rec.RunAsync(budget, TimeSpan.Zero, cts.Token).Wait(); }
				catch (AggregateException ex) { cancelled = ex.InnerException is OperationCanceledException; }
				Ok("REPRO P0: cancel during StopTun → cancelled, engine never restarted behind teardown, recovery budget not consumed", cancelled && !restarted && budget.Count(TimeSpan.Zero) == 0);
			}
		}
		// ── 0.12.0-test wiring: the watchdog uses EngineRecovery for engine death and stalls; teardown cancels it; KeepLast gone ──
		{
			string root = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory));
			while (root != null && !System.IO.File.Exists(System.IO.Path.Combine(root, "src/app/Rah/MainForm.cs"))) root = System.IO.Path.GetDirectoryName(root);
			if (root == null) Ok("repo root found for wiring checks", false);
			else
			{
				string mf = ReadSrc(root, "src/app/Rah/MainForm.cs").Replace("\r", "");
				string eng = ReadSrc(root, "src/app/Rah/Engines.cs").Replace("\r", "");
				int iW = mf.IndexOf("async Task Watchdog()"), iDied = mf.IndexOf("if (h == Err.EngineDied && tunnel.Active != null)", iW), iRec = mf.IndexOf("await RecoverEngine(", iDied);
				Ok("wiring: engine death → RecoverEngine (no in-place respawn under a live TUN, no engineRespawns)", iDied > iW && iRec > iDied && iRec < mf.IndexOf("if (h == Err.SingBoxDied", iDied) && !mf.Contains("engineRespawns"));
				Ok("wiring: stall (LinkHealth RestartEngine) → RecoverEngine", mf.Contains("if (act == LinkHealth.Act.RestartEngine) {") && mf.IndexOf("await RecoverEngine(", mf.IndexOf("if (act == LinkHealth.Act.RestartEngine) {")) > 0);
				int iR = mf.IndexOf("async Task RecoverEngine(string why, bool stall = false)");
				Ok("wiring: RecoverEngine runs EngineRecovery with the tunnel's steps and the shared budget", iR > 0 && mf.IndexOf("new EngineRecovery", iR) > iR && mf.Contains("StopTun = () => t.StopTunForRecovery(log)") && mf.Contains("VerifySocks = c => t.EngineSocksPassesAsync(c)")
					&& mf.Contains("RestartEngine = (n, c) => Task.Run(() => { if (!t.RestartEngineOutside(log, n)) throw")
					&& mf.Contains("StartTun = c => Task.Run(() => t.StartTunForRecovery(log, c), c)") && mf.Contains("VerifyTun = c => t.TunPassesAsync(c)") && mf.Contains("rec.RunAsync(recBudget, healthClock.Elapsed, cts.Token, keepTun: stall, holdTun: hold)") && mf.Contains("RecoveryBudget recBudget => health.Budget;"));
				int iOk = mf.IndexOf("if (o == EngineRecovery.Outcome.Recovered)", iR), iOn = mf.IndexOf("SetState(State.On", iR);
				Ok("wiring: «connected» after a recovery only on Recovered (after both data checks)", iOk > iR && iOn > iOk && mf.IndexOf("SetState(State.Reconnecting", iR) < iOk);
				int iTd = mf.IndexOf("async Task TeardownAsync("), iCancel = mf.IndexOf("rc?.Cancel()", iTd), iWait = mf.IndexOf("await Task.WhenAny(rt, Task.Delay(15000))", iTd), iTear = mf.IndexOf("t.Teardown(", iTd);
				Ok("wiring: teardown cancels a running recovery and waits for it before tearing the tunnel down", iTd > 0 && iCancel > iTd && iWait > iCancel && iTear > iWait);
				// P0: recovering clears only after that wait (clearing it first let a watchdog tick act mid-teardown)
				Ok("REPRO P0 wiring: recovering = false only after the recovery wait in TeardownAsync",
					mf.IndexOf("recovering = false", iTd) > iWait && mf.Contains("recovering = false; // after the wait, never before it"));
				// P0 FormClosing: cancel the close, cancel flow+recovery, dispose in Task.Run, then really close
				int iFc = mf.IndexOf("FormClosing +="), iFcEnd = iFc < 0 ? -1 : mf.IndexOf("finally { closeReady = true; Close(); }", iFc);
				string fc = iFc < 0 || iFcEnd < 0 ? "" : mf.Substring(iFc, iFcEnd - iFc); // bounded to the handler: an unbounded search finds TeardownAsync's rc?.Cancel() / a later Task.Run and the mutants survive
				Ok("REPRO P0 wiring: FormClosing cancels the close, cancels recCts, disposes off the UI thread, then closes",
					fc.Contains("e.Cancel = true;")
					&& fc.Contains("{ var rc = recCts; recCts = null; try { rc?.Cancel(); } catch { } var rt = recTask; if (!rt.IsCompleted) try { await Task.WhenAny(rt, Task.Delay(15000)); } catch { } } // close: cancel recovery")
					&& fc.Contains("await Task.Run(() =>\n\t\t\t{\n\t\t\t\tt?.Dispose(null, false);")
					&& fc.IndexOf("// close: cancel recovery") < fc.IndexOf("await Task.Run(() =>")
					&& iFcEnd > iFc
					&& !mf.Contains("tunnel?.Dispose(null, false);"));
				// P0 Tunnel fence: dead + tunGate around sing-box spawn / StopTun / Dispose, dead check after engine restart
				string recSrc = ReadSrc(root, "src/app/Rah/EngineRecovery.cs").Replace("\r", "");
				int iRestart = recSrc.IndexOf("await RestartEngine(i, ct)"), iCtAfter = recSrc.IndexOf("ct.ThrowIfCancellationRequested(); // P0:", iRestart);
				Ok("REPRO P0 wiring: EngineRecovery checks ct right after RestartEngine, before the SOCKS verify",
					iRestart > 0 && iCtAfter > iRestart && iCtAfter < recSrc.IndexOf("FirstTrueAsync(VerifySocks", iRestart));
				int iStopRec = recSrc.IndexOf("await StopTun().ConfigureAwait(false);"), iCtStop = iStopRec < 0 ? -1 : recSrc.IndexOf("ct.ThrowIfCancellationRequested(); // teardown/close during StopTun", iStopRec);
				Ok("REPRO P0 wiring: EngineRecovery checks ct right after StopTun, before TunDown / the budget",
					iCtStop > iStopRec && iCtStop < recSrc.IndexOf("TunDown = true;", iStopRec) && iCtStop < recSrc.IndexOf("budget.TryTake", iStopRec));
				int iSpawn = eng.IndexOf("sb = singBox = new Proc(Paths.Engine(\"sing-box.exe\")");
				int iDispose = eng.IndexOf("internal void Dispose(IProgress<string> log, bool repair = true)");
				int iStopTun = eng.IndexOf("void StopTun(IProgress<string> log)");
				Ok("REPRO P0 wiring: Tunnel dead+tunGate fence (spawn / StopTun / Dispose serialized, dead set before capture)",
					eng.Contains("volatile bool dead;") && eng.Contains("readonly object tunGate = new object();")
					&& eng.Split(new[] { "lock (tunGate)" }, StringSplitOptions.None).Length - 1 >= 3
					&& iSpawn > 0 && eng.LastIndexOf("if (dead) throw new OperationCanceledException", iSpawn) > 0
					&& eng.IndexOf("lock (tunGate)", iStopTun) > iStopTun && eng.IndexOf("lock (tunGate)", iStopTun) < eng.IndexOf("var sb = singBox; singBox = null;", iStopTun)
					&& eng.IndexOf("dead = true;", iDispose) > iDispose && eng.IndexOf("dead = true;", iDispose) < eng.IndexOf("var sb = singBox; var a = active;", iDispose)
					&& eng.IndexOf("if (dead) { try { a.StopGracefully(); } catch { } return false; } // disposed mid-restart", eng.IndexOf("a.Restart(attempt);")) > eng.IndexOf("a.Restart(attempt);")
					&& eng.IndexOf("if (dead) { try { a.StopGracefully(); } catch { } return false; } // disposed mid-restart", eng.IndexOf("a.Restart(attempt);")) < eng.IndexOf("log?.Report($\"موتور {a.Name} دوباره اجرا شد", eng.IndexOf("a.Restart(attempt);")));
				Ok("wiring: owner 2026-12-29 (item 1): TUN up = green «متصل» at once (TunReady → UiText.OnTunUp), red only after a failed data check; 0.13.0-test2 KeepLast → health starts in «no data»",
					mf.Contains("t0.TunReady = c => UiPost(() => { tunReadyAt = healthClock.Elapsed; tunReadyGen = connGen + 1; if (tunnel != t0 || token.IsCancellationRequested) return; SetState(UiText.OnTunUp(),")
					&& !mf.Contains("SetState(auto ? State.Reconnecting : State.Connecting, $\"{c.Name} • تونل بالا آمد")
					&& eng.Contains("KeepLast = c => (lastV?.Why ?? \"\").StartsWith(TunCheck.CritExit, StringComparison.Ordinal) ? null : (lastV?.Last ?? c.Trace),")
					&& eng.Contains("StartedNoData = gate.KeptWithoutData;") && mf.Contains("health.Begin(t0.StartedNoData, healthClock.Elapsed,"));
				// 0.13.0-test4: cleancheck scenario 2 follows KeepLast semantics (CI 51794670701: kept-no-data was judged as leftovers).
				// It must accept verification-failure cleanup, kept-no-data and watchdog recovery, unfreeze aether, and disconnect
				// («● وصل نیست») before the clean-state Check so leftovers are still verified.
				{
					string cc = ReadSrc(root, "tools/cleancheck.ps1").Replace("\r", "");
					int i2 = cc.IndexOf("# ── 2)"), i3 = cc.IndexOf("# ── 3)", i2);
					string sc2 = i2 >= 0 && i3 > i2 ? cc.Substring(i2, i3 - i2) : "";
					int iPress = sc2.IndexOf("for ($k = 0; $k -lt 3 -and -not $off; $k++) { $null = Press $p.Id @('قطع','لغو'); $off = WaitBadge $p '● وصل نیست' 30 }");
					int iCheck = sc2.IndexOf("Check 'failed-connect-after-tun'");
					Ok("REPRO wiring: cleancheck scenario 2 accepts kept-no-data / E301 / recovery, resumes aether, disconnects before Check",
						sc2.Contains("$path = 'kept-no-data'") && sc2.Contains("● متصل ولی داده رد نمی‌کند") && sc2.Contains("TUN می‌ماند") && sc2.Contains("\\[E301\\]")
						&& sc2.Contains("$path = 'verification-failed-cleanup'") && sc2.Contains("$path = 'connected-or-recovered'")
						&& sc2.Contains("[CW]::NtResumeProcess($_.Handle)") && iPress > 0 && iCheck > iPress);
				}
				Ok("wiring: recovery engine restart has no TUN requirement and the SOCKS check uses the engine's port",
					eng.Contains("internal bool RestartEngineOutside(IProgress<string> log, int attempt = 0)") && eng.Contains("return RaceProbe.EndToEndAsync(a.Port, TunGate<Candidate, Trace>.PreVerifyMs, ct);") && !eng.Contains("internal bool RestartEngine(IProgress<string> log)"));
				// 0.12.0-test fast recovery wiring
				int iProc = eng.IndexOf("p = new Process { StartInfo = si };"), iStart = eng.IndexOf("p.Start();", iProc);
				int iE = eng.IndexOf("p.EnableRaisingEvents = true;", iProc), iX = eng.IndexOf("p.Exited += (s, e) => { try { AnyExited?.Invoke(name); } catch { } };", iProc);
				Ok("REPRO wiring: engine / sing-box exit is an event (EnableRaisingEvents + Exited → Proc.AnyExited) set before Start",
					iProc > 0 && iE > iProc && iE < iStart && iX > iProc && iX < iStart);
				Ok("REPRO wiring: a process exit runs the watchdog at once (UI thread via BeginInvoke, only while connected, idle and watching, only for the active engine / sing-box); unsubscribed on close",
					mf.Contains("Proc.AnyExited += OnProcExited;") && mf.Contains("Proc.AnyExited -= OnProcExited;")
					&& mf.Contains("void OnProcExited(string name) => UiPost(() => { if (tunnel != null && wantConnected && !busy && !recovering && watch.Enabled && tunnel.IsActiveProc(name)) _ = Guard(\"نگهبان\", Watchdog); });")
					&& mf.Contains("void UiPost(Action a) { if (IsDisposed || !IsHandleCreated) return; try { BeginInvoke(a); } catch { } }"));
				int iRs = eng.IndexOf("internal void Restart(int attempt = 0)");
				Ok("wiring: restart try reaches the engine args (last good endpoint first)", iRs > 0 && eng.Contains("a.Restart(attempt);") && eng.IndexOf("args = EngineRecovery.RestartArgs(args, attempt);", iRs) > iRs
					&& eng.IndexOf("args = EngineRecovery.RestartArgs(args, attempt);", iRs) < eng.IndexOf("proc = new Proc(Paths.Engine(exe), args, \"aether-\" + Name);", iRs));
				Ok("wiring: short per-probe SOCKS cap (RTT-based for slow engines) and give-up on a route-cut verdict",
					mf.Contains("SocksProbeMs = Math.Max(EngineRecovery.SocksProbeMinMs, health.RttProbeTimeoutMs),") && mf.Contains("GiveUp = () => !hold && routeVerdictGen == gen,"));
				Ok("REPRO wiring: kill switch holder — hold from Methods.KillSwitch, TunHeld probe, failure stays held with slow retry, sing-box death recovers under the hold (no open race)",
					mf.Contains("bool hold = KillSwitchPlan.Hold(Methods.KillSwitch, wantConnected);")
					&& mf.Contains("TunUp = () => t.TunHeld,")
					&& mf.Contains("KillSwitchPlan.After(hold, !rec.TunDown) == KillSwitchPlan.AfterFailure.HoldAndRetry")
					&& mf.Contains("holdRetryAt = healthClock.Elapsed + TimeSpan.FromMilliseconds(KillSwitchPlan.RetryAfterMs);")
					&& mf.Contains("if (h == Err.SingBoxDied && KillSwitchPlan.Hold(Methods.KillSwitch, wantConnected) && tunnel.Active != null)")
					&& eng.Contains("internal bool TunHeld => singBox != null && !singBox.Exited && TunUp();"));
				Ok("REPRO wiring: in-tunnel check after the recovery is hedged and stops when sing-box is gone (was 3 s check + 500 ms pause in a row)",
					eng.Contains("=> EngineRecovery.FirstTrueAsync(c => PassesDataAsync(TunCheckMs), TunCheckEveryMs, TunCheckMs, RecoveryTunWindowMs(active), TunCheckInFlight, null, ct,")
					&& eng.Contains("stop: () => { var sb = singBox; return sb == null || sb.Exited; });") && !eng.Contains("if (await PassesDataAsync(3000)) return true;"));
			}
		}
		// ── 0.11.6 fix: «متصل» پیش از کارهای بعد از TUN (صبر برای IP واقعی تا ۳ ثانیه)، نه بعد از آنها ──
		{
			var ev = new List<string>(); var sw = System.Diagnostics.Stopwatch.StartNew(); long tUp = -1, tUi = -1;
			var g = new TunGate<string, string>
			{
				PreVerify = async (c, t) => { await Task.Yield(); return true; },
				StartTun = async (c, t) => { await Task.Yield(); ev.Add("tun-up"); tUp = sw.ElapsedMilliseconds; },
				AfterTunUp = async (c, t) => { ev.Add("after-begin"); await Task.Delay(1500, t); ev.Add("after-end"); },
				PostVerify = async (c, w, t) => { await Task.Yield(); ev.Add("verify"); return "ok"; },
				StopTun = async () => { await Task.Yield(); }, Drop = c => { },
				OnTunUp = c => { ev.Add("UI-connected"); tUi = sw.ElapsedMilliseconds; },
			};
			var r = g.RunAsync(new List<string> { "A" }, 8000, CancellationToken.None).Result;
			Ok("REPRO «Connected» lag: UI «tunnel up, checking data» right at TUN up, before the slow after-TUN work (real-IP wait up to 3 s)",
				r.Result == "ok" && ev.IndexOf("UI-connected") == ev.IndexOf("tun-up") + 1 && ev.IndexOf("UI-connected") < ev.IndexOf("after-begin") && ev.IndexOf("after-end") < ev.IndexOf("verify") && tUi - tUp < 300,
				string.Join(" > ", ev) + $"; UI {tUi - tUp} ms after TUN up");
			string root = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory)));
			while (root != null && !System.IO.File.Exists(System.IO.Path.Combine(root, "src/app/Rah/Engines.cs"))) root = System.IO.Path.GetDirectoryName(root);
			if (root != null)
			{
				string eng = ReadSrc(root, "src/app/Rah/Engines.cs");
				int iStart = eng.IndexOf("StartTun = async (c, t) =>"), iAfter = eng.IndexOf("AfterTunUp = async (c, t) =>"), iWait = eng.IndexOf("Task.WhenAny(beforeTask, Task.Delay(3000, t))");
				Ok("app wiring: the real-IP wait sits in AfterTunUp, not in StartTun", iStart > 0 && iAfter > iStart && iWait > iAfter, $"{iStart} {iAfter} {iWait}");
				Ok("app wiring: the race judge gets the 0.11.9 direct-psiphon margin from the mode and the Direct exit choice", eng.Contains("new RaceJudge(RaceJudge.PrefersForeign(mode, Methods.DirectBranch, Methods.AutoStylePick), budget, RaceJudge.PsiphonHandicap(mode, Methods.DirectBranch, Methods.AutoStylePick), mode == Mode.Auto && AutoStyle.TrulyBest(Methods.AutoStylePick))"));
				Ok("app wiring: TUN-up polled every 150 ms (was 500 ms)", eng.Contains("await Task.Delay(150, ct);") && !eng.Contains("for (int i = 0; i < 40 && !TunUp(); i++)"));
			}
			else Ok("repo root found for wiring checks", false);
		}
		// ── سنجش واقعی از داخل SOCKS ──
		using (var cts = new CancellationTokenSource())
		{
			var ct = cts.Token;
			int fastHttp = Http(30, false, ct), slowHttp = Http(300, false, ct), deadHttp = Http(0, true, ct);
			int fastS = Socks(fastHttp, ct), slowS = Socks(slowHttp, ct), deadS = Socks(deadHttp, ct);
			int pf = RaceProbe.PingAsync(fastS, ct, host: "test.local", port: 80).Result, ps = RaceProbe.PingAsync(slowS, ct, host: "test.local", port: 80).Result;
			Ok("ping waits for the real answer (instant SOCKS CONNECT ≠ 0 ms)", pf >= 25 && pf < 250, $"{pf} ms");
			Ok("ping ranks slow tunnel slower", ps >= 280 && ps > pf, $"{ps} ms");
			var sw = Stopwatch.StartNew();
			int pd = RaceProbe.PingAsync(deadS, ct, timeoutMs: 600, host: "test.local", port: 80).Result;
			Ok("silent tunnel ping = -1 within timeouts", pd == -1 && sw.ElapsedMilliseconds < 2500, $"{pd} in {sw.ElapsedMilliseconds} ms");
			sw.Restart();
			var df = RaceProbe.DelayTestAsync(fastS, 1500, ct, "test.local", 80, false, "/generate_204", 800, 20).Result;
			long took = sw.ElapsedMilliseconds;
			Ok("delay test samples the tunnel repeatedly", df.Count >= 5 && df.All(v => v >= 25 && v < 250), string.Join(",", df));
			Ok("delay test respects its duration", took < 1500 + 900, $"{took} ms");
			var dd = RaceProbe.DelayTestAsync(deadS, 1500, ct, "test.local", 80, false, "/generate_204", 400, 20).Result;
			Ok("silent tunnel = lost samples", dd.Count >= 1 && dd.All(v => v < 0), string.Join(",", dd));
			// 0.11.5: آزمون پهنای باند از داخل SOCKS و لغو
			int fastB = Bulk(256000, 2_000_000, ct), slowB = Bulk(256000, 10_000, ct), deadB = Bulk(256000, 0, ct);
			var tgt = new[] { ("test.local", "/x") };
			var bf = RaceProbe.BandwidthAsync(Socks(fastB, ct), 3000, ct, 256000, tgt, 80, false).Result;
			var bs = RaceProbe.BandwidthAsync(Socks(slowB, ct), 1500, ct, 256000, tgt, 80, false).Result;
			Ok("bandwidth probe: fast tunnel downloads 256 KB", bf.Bytes >= 256000 && bf.Ms < 2000, $"{bf.Bytes} B in {bf.Ms} ms");
			Ok("bandwidth probe: slow tunnel stops at its time limit, low throughput", bs.Bytes > 0 && bs.Bytes < 60000 && bs.Ms <= 1800, $"{bs.Bytes} B in {bs.Ms} ms");
			Ok("bandwidth penalty ranks them", RaceJudge.BandwidthPenalty(bs.Bytes, bs.Ms) > RaceJudge.BandwidthPenalty(bf.Bytes, bf.Ms) + 1000);
			var fb = RaceProbe.BandwidthAsync(Socks(fastB, ct), 3000, ct, 256000, new[] { ("blocked.local", "/x"), ("test.local", "/x") }, 80, false).Result;
			Ok("bandwidth probe falls back to the next host (first blocked inside the tunnel)", fb.Bytes >= 256000, $"{fb.Bytes}");
			using (var c3 = new CancellationTokenSource(300))
			{
				sw.Restart();
				var bd = RaceProbe.BandwidthAsync(Socks(deadB, ct), 600000, c3.Token, 256000, tgt, 80, false).Result;
				var dd2 = RaceProbe.DelayTestAsync(deadS, 600000, c3.Token, "test.local", 80, false, "/generate_204", 600000, 20).Result;
				Ok("unlimited budget: probes stay cancellable", sw.ElapsedMilliseconds < 1500 && bd.Bytes == 0, $"{sw.ElapsedMilliseconds} ms");
			}
			// 0.11.5: آزمون سرتاسری پیش از TUN
			var e2eT = new[] { ("blocked.local", "/generate_204"), ("test.local", "/generate_204") };
			Ok("end-to-end via SOCKS: working tunnel passes (first host blocked → second)", RaceProbe.EndToEndAsync(fastS, 2000, ct, e2eT, 80, false).Result);
			sw.Restart();
			Ok("end-to-end via SOCKS: silent tunnel fails within its timeout", !RaceProbe.EndToEndAsync(deadS, 800, ct, e2eT, 80, false).Result && sw.ElapsedMilliseconds < 2000, $"{sw.ElapsedMilliseconds} ms");
			// کامل: کند زود وصل شد، سریع دیر؛ داور با سنجش واقعی سریع را برمی‌گزیند
			var j = new RaceJudge(false);
			var eSlow = j.Connected("gool", false, S(0.5)); eSlow.Ping = ps;
			var eFast = j.Connected("wg", false, S(7)); eFast.Ping = pf;
			var eDead = j.Connected("masque", false, S(8)); eDead.Ping = pd;
			var fin = j.PickFinalists();
			var t = fin.ToDictionary(e => e, e => RaceProbe.DelayTestAsync(e == eSlow ? slowS : e == eFast ? fastS : deadS, 1500, ct, "test.local", 80, false, "/generate_204", 800, 20));
			Task.WaitAll(t.Values.ToArray());
			foreach (var kv in t) j.Scored(kv.Key, kv.Value.Result);
			var w = j.Winner(fin);
			Ok("end-to-end: measured fastest wins over first connected", w == eFast, w?.Name);
			cts.Cancel();
		}
		// ── 0.13.0-test2: TunGate keeps the last method (C2), cache strikes (D4), Auto cap + network win history (C1), sequential bandwidth ──
		{
			var ev = new List<string>(); var dataFail = new List<string>();
			TunGate<string, string> G(Func<string, string> keep) => new TunGate<string, string>
			{
				PreVerify = async (c, t) => { await Task.Yield(); return c != "nosocks"; },
				StartTun = async (c, t) => { await Task.Yield(); ev.Add("start " + c); },
				PostVerify = async (c, w, t) => { await Task.Yield(); return c == "good" ? "ok-" + c : null; },
				StopTun = async () => { await Task.Yield(); ev.Add("stop"); }, Drop = c => ev.Add("drop " + c), OnDataFail = c => dataFail.Add(c), KeepLast = keep,
			};
			var g1 = G(c => "kept-" + c); var r1 = g1.RunAsync(new List<string> { "a", "b" }, TunGate<string, string>.PostTunMaxMs, CancellationToken.None).Result;
			Ok("REPRO 0.13.0-test2 KeepLast: the last method whose own SOCKS test passed stays up without a passed data check (no E203, no teardown)",
				r1.Cand == "b" && r1.Result == "kept-b" && g1.KeptWithoutData && ev.SequenceEqual(new[] { "start a", "stop", "drop a", "start b" }) && dataFail.SequenceEqual(new[] { "a" }), string.Join(" > ", ev));
			ev.Clear(); dataFail.Clear();
			var g2 = G(c => null); var r2 = g2.RunAsync(new List<string> { "a" }, TunGate<string, string>.PostTunMaxMs, CancellationToken.None).Result;
			Ok("KeepLast null (a leak) → torn down as before", r2.Result == null && !g2.KeptWithoutData && ev.Contains("stop") && ev.Contains("drop a"), string.Join(" > ", ev));
			ev.Clear(); dataFail.Clear();
			var g3 = G(c => "kept-" + c); var r3 = g3.RunAsync(new List<string> { "a", "nosocks" }, TunGate<string, string>.PostTunMaxMs, CancellationToken.None).Result;
			Ok("KeepLast never keeps a method while another candidate is left, nor one whose SOCKS test failed", r3.Result == null && !g3.KeptWithoutData, string.Join(" > ", ev));
			ev.Clear(); dataFail.Clear();
			var g4 = G(c => "kept-" + c); var r4 = g4.RunAsync(new List<string> { "good" }, TunGate<string, string>.PostTunMaxMs, CancellationToken.None).Result;
			Ok("a passing method is connected normally (not «kept»)", r4.Result == "ok-good" && !g4.KeptWithoutData);

			var cs = new CacheStrikes(); var t0 = TimeSpan.FromSeconds(100);
			Ok("REPRO 0.13.0-test2 one failure never wipes the saved endpoints; the second within 30 min does",
				!cs.Hit("wg", "wifi", t0) && cs.Count("wg", "wifi") == 1 && cs.Hit("wg", "wifi", t0 + TimeSpan.FromSeconds(60)) && cs.Count("wg", "wifi") == 0);
			Ok("strikes are per network and per method; a success forgives; old strikes expire",
				!cs.Hit("wg", "wifi", t0) && !cs.Hit("wg", "lte", t0) && !cs.Hit("masque", "wifi", t0) && Do(() => cs.Ok("wg", "wifi")) && !cs.Hit("wg", "wifi", t0 + TimeSpan.FromSeconds(1))
				&& !cs.Hit("masque", "wifi", t0 + TimeSpan.FromSeconds(CacheStrikes.WindowSec + 1)));

			var names = new List<string> { "wg", "masque", "gool", "mim", "psiphon", "psiphon-nl", "warp-psiphon", "wg-psiphon", "masque-h3", "direct-psiphon" };
			var lines = MethodHistory.Won(MethodHistory.Won(MethodHistory.Won(new string[0], "wifi", "psiphon-nl", 100), "wifi", "psiphon-nl", 200), "wifi", "masque-h3", 300);
			lines = MethodHistory.Won(lines, "lte", "wg", 400);
			var rk = MethodHistory.Rank(names, lines, "wifi");
			Ok("REPRO 0.13.0-test2 Auto order: this network's winners first (most wins, then latest), the rest in race order",
				rk[0] == "psiphon-nl" && rk[1] == "masque-h3" && rk[2] == "wg" && rk[3] == "masque" && rk.Count == names.Count, string.Join(",", rk));
			var sp = MethodHistory.Split(rk, true); var sp2 = MethodHistory.Split(rk, false);
			Ok("REPRO 0.13.0-test2 Auto cap: at most 6 methods at once, the rest queued; other modes run all",
				MethodHistory.MaxConcurrent == 6 && sp.Now.Count == 6 && sp.Queue.Count == names.Count - 6 && sp.Now[0] == "psiphon-nl" && sp2.Now.Count == names.Count && sp2.Queue.Count == 0);
			var many = new List<string>(); for (int i = 0; i < 100; i++) many = MethodHistory.Won(many, "n" + i, "wg", i);
			// axis6 E120: a blocked WARP engine never exits, so the Auto queue must age, not only advance on failure
			Ok("REPRO axis6 queue aging: due at the interval only while nobody connected and someone is queued",
				!MethodHistory.QueueDue(14.9, MethodHistory.QueueAgeSec, 0, 3) && MethodHistory.QueueDue(15, MethodHistory.QueueAgeSec, 0, 3)
				&& !MethodHistory.QueueDue(60, MethodHistory.QueueAgeSec, 1, 3) && !MethodHistory.QueueDue(60, MethodHistory.QueueAgeSec, 0, 0));
			Ok("win file stays small (newest 40 lines) and ignores junk", many.Count == MethodHistory.Keep && MethodHistory.Parse(new[] { "x", "wifi|wg|z|1", "wifi|wg|2|5" }, "wifi")["wg"].N == 2);
			Ok("REPRO 0.13.0-test2 phase 2: downloads one finalist at a time, each at least 1 s of the bandwidth time", RaceJudge.BwSliceMs(4000, 3) == 1333 && RaceJudge.BwSliceMs(1300, 2) == 1000 && RaceJudge.BwSliceMs(4000, 0) == 4000);
			Ok("REPRO 0.13.0-test2 PoolTune floor covers the capped race (6 engines + helpers + 3 scanners + sing-box, 2 blocked readers each)", PoolTune.Needed(40) >= (MethodHistory.MaxConcurrent * 3 + 3 + 1) * PoolTune.PerEngine);

			string root2 = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory));
			while (root2 != null && !System.IO.File.Exists(System.IO.Path.Combine(root2, "src/app/Rah/Engines.cs"))) root2 = System.IO.Path.GetDirectoryName(root2);
			var e2 = ReadSrc(root2, "src/app/Rah/Engines.cs").Replace("\r", ""); var m2 = ReadSrc(root2, "src/app/Rah/MainForm.cs").Replace("\r", "");
			Ok("wiring: Auto cap + queue (a free slot starts the next queued method)", e2.Contains("if (mode == Mode.Auto && all.Count > MethodHistory.MaxConcurrent)") && e2.Contains("var nx = queued[0]; queued.RemoveAt(0); started.Add(nx);")
				&& e2.Contains("MethodHistory.QueueDue(clock.Elapsed.TotalSeconds, nextQueueAt, judge.Entries.Count, queued.Count)")
				&& e2.Contains("Cleanup.DisposeAll(started.Concat(queued).Distinct()"));
			Ok("REPRO wiring: every endpoint scanner runs on scanCts, cancelled at the pick (S2)", e2.Contains("Candidate.FreshScan, sct, turn: Turn(ScanGate.Bpb)") && e2.Contains("n64Fresh, v6Task, sct, turn:") && e2.Contains("wsFresh, v6Task, sct, Turn(ScanGate.Warpscout)")
				&& e2.IndexOf("try { scanCts.Cancel(); } catch { }", StringComparison.Ordinal) > e2.IndexOf("log.Report($\"انتخاب: {winner.Name}", StringComparison.Ordinal));
			Ok("wiring: phase 2 downloads run one after another", e2.Contains("foreach (var e in finalists) { if (hard.IsCancellationRequested) break; try { bws[e] = await RaceProbe.BandwidthAsync(byEntry[e].Port, slice, hard.Token); }"));
			Ok("wiring: a data-check failure forgets saved endpoints only on the second strike; a success forgives + records the win",
				e2.Contains("if (CacheStrikes.Shared.Hit(c.Name, uplink, RouteCuts.Now)) _ = Task.Run(() => { var m = ForgetScanCache(c, uplink);") && e2.Contains("CacheStrikes.Shared.Ok(cand.Name, NetWatch.UplinkId);")
				&& e2.Contains("if (!gate.KeptWithoutData) RecordWin(NetWatch.UplinkId, cand.Name);") && m2.Contains("if (n != null && !CacheStrikes.Shared.Hit(n, connUplink, RouteCuts.Now))"));
			// field1 stability escalation ladder: stage1 restart once, expired creds skip it, stage2 race, backoff caps, never terminal
			Ok("escalation: first failure restarts once; expired creds or a failed restart go straight to a fresh race",
				EscalationPlan.Next(0, false) == EscalationPlan.Stage.RestartOnce
				&& EscalationPlan.Next(0, true) == EscalationPlan.Stage.FreshRace
				&& EscalationPlan.Next(1, false) == EscalationPlan.Stage.FreshRace
				&& EscalationPlan.Next(9, false) == EscalationPlan.Stage.FreshRace);
			Ok("escalation: backoff 2/4/8/15/30/60 then 60 for ever; keep trying while wanted and not cancelled",
				EscalationPlan.BackoffMs(0) == 2000 && EscalationPlan.BackoffMs(1) == 4000 && EscalationPlan.BackoffMs(2) == 8000
				&& EscalationPlan.BackoffMs(3) == 15000 && EscalationPlan.BackoffMs(4) == 30000 && EscalationPlan.BackoffMs(5) == 60000
				&& EscalationPlan.BackoffMs(100) == 60000 && EscalationPlan.KeepTrying(true, false)
				&& !EscalationPlan.KeepTrying(false, false) && !EscalationPlan.KeepTrying(true, true));
			{
				// REPRO field1: Iran-direct TUN traffic kept pushing the outage clock; restart/reconnect never fired
				var lh2 = new LinkHealth(); lh2.Begin(false, TimeSpan.Zero);
				LinkHealth.Act act = LinkHealth.Act.None; double actAt = -1;
				for (double t = 0; t <= 240; t += 5)
				{
					lh2.Traffic(256 * 1024, 0, 5);
					act = lh2.Probe(false, TimeSpan.FromSeconds(t), true);
					if (act == LinkHealth.Act.RestartEngine || act == LinkHealth.Act.Reconnect) { actAt = t; break; }
				}
				Ok("REPRO field1: constant TUN (Iran-direct) traffic cannot suppress the watchdog for ever — an action fires",
					actAt >= 0 && actAt <= 180, act + " at " + actAt);
			}
			Ok("wiring field1: stage-2 race under blocker, never-give-up loop, candidate-owned Fenix renewal, probe hard deadline",
				m2.Contains("EscalationPlan.Next(holdFailures, tunnel.Active?.CredsExpired ?? false) == EscalationPlan.Stage.FreshRace")
				&& m2.Contains("AutoReconnect(cut ? \"مسیر خارج قطع بود\" : \"تونل داده رد نمی‌کرد\", underBlocker: true)")
				&& m2.Contains("for (int attempt = 0; EscalationPlan.KeepTrying(wantConnected, ct.IsCancellationRequested); attempt++)")
				&& e2.Contains("void StartFenixRenewal(FenixPlan.Server srv, string pass, string cfg)")
				&& e2.Contains("fenixCts = new CancellationTokenSource()")
				&& !e2.Contains("_ = Task.Run(() => FenixRenewLoop(srv, pass, cfg, ct));\n\t			return true;")
				&& e2.Contains("if (keepBlocker && singBox != null && !singBox.Exited)") && !e2.Contains("if (false && keepBlocker")
				&& e2.Contains("if (UnderBlocker) log.Report(\"kill switch مرحلهٔ ۲:"));
			Ok("wiring: stall → RecoverEngine(stall: true) (TUN kept); a stall over the cap keeps the tunnel and watches",
				m2.Contains("ثانیه بی‌داده\", stall: true); }") && m2.Contains("if (stall && o == EngineRecovery.Outcome.CapReached && !rec.TunDown)"));
		}
		{ var b = new RecoveryBudget(); for (int i = 0; i < RecoveryBudget.Max; i++) b.TryTake(S(i), out _);
  var lh = new LinkHealth(budget: b); lh.Begin(false, S(10)); LinkHealth.Act a1 = LinkHealth.Act.None, a2 = LinkHealth.Act.None;
  for (double tt = 10; tt <= 120; tt += 5) { var a = lh.Probe(false, S(tt), true); if (a == LinkHealth.Act.RestartEngine && a1 == LinkHealth.Act.None) a1 = a; if (a == LinkHealth.Act.Reconnect) { a2 = a; break; } }
  Ok("recovery: full budget still reconnects by 75s (never silent)", a2 == LinkHealth.Act.Reconnect, a1 + "/" + a2); }
{ var lh = new LinkHealth(); lh.Begin(false, S(0)); lh.Probe(false, S(0), true); lh.Probe(false, S(5), true); double at = -1;
  for (double tt = 20; tt <= 90; tt += 5) { if (tt % 20 == 0) { lh.NetChanged(false); lh.NetReturned(); } var a = lh.Probe(false, S(tt), true); if (a == LinkHealth.Act.RestartEngine || a == LinkHealth.Act.Reconnect) { at = tt; break; } }
  Ok("recovery: 20s Wi-Fi flap still restarts", at >= 0 && at <= 60, "at " + at); }
Ok("ping: partial sample counts, https domain target", RaceJudge.PingResult(false, 123) == 123 && RaceProbe.PingHost == "www.gstatic.com");
Console.WriteLine(fail == 0 ? "ALL RACE TESTS PASSED" : $"{fail} FAILED");
		return fail == 0 ? 0 : 1;
	}
} }
