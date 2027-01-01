// 0.11.6: آزمون پایداری — پایش پیوستهٔ عبور داده و ترمیم سریع (LinkHealth)، قطع سریع/اتصال مطمئن بعد از قطع (TunTeardown).
// هر باگ یک REPRO دارد که با منطق 0.11.5 شکست می‌خورد؛ tools/stabmutants.ps1 هر بخش را جهش می‌دهد و آزمون باید رد شود.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Rah { static class P {
	static int fail;
	static void Ok(string name, bool cond, string detail = "")
	{
		Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
		if (!cond) fail++;
	}
	static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

	/// <summary>نگهبان 0.11.5 (کپی منطق): هر ۵ ثانیه، بعد از ۳ شکست فقط لاگ؛ هیچ کار دیگری.</summary>
	static (bool noted, bool acted) Legacy(IEnumerable<bool> probes)
	{
		int dead = 0; bool noted = false;
		foreach (var ok in probes) { if (ok) { dead = 0; noted = false; continue; } if (++dead >= 3 && !noted) noted = true; }
		return (noted, false);
	}

	/// <summary>آزمون اینترنت مستقیم 0.11.5 (کپی منطق NetFix.Probe): WaitAll روی همهٔ مقصدها.</summary>
	static bool LegacyProbe(Func<bool>[] targets)
	{
		var tasks = targets.Select(t => Task.Run(t)).ToArray();
		try { Task.WaitAll(tasks, 6000); } catch { }
		return tasks.Any(t => t.IsCompleted && !t.IsFaulted && t.Result);
	}

	/// <summary>یک دنبالهٔ آزمون: (زمان، نتیجه، شبکه بالا) → کارها با زمانشان.</summary>
	static List<(double T, LinkHealth.Act A)> Run(LinkHealth h, IEnumerable<(double t, bool ok, bool net)> seq)
	{
		var r = new List<(double, LinkHealth.Act)>();
		foreach (var (t, ok, net) in seq) { var a = h.Probe(ok, S(t), net); if (a != LinkHealth.Act.None) r.Add((t, a)); }
		return r;
	}
	static IEnumerable<(double, bool, bool)> Dead(double from, double to, double step = 1.5, bool net = true)
	{
		for (double t = from; t <= to + 1e-9; t += step) yield return (t, false, net);
	}

	static string FindRoot()
	{
		var d = new DirectoryInfo(AppContext.BaseDirectory);
		while (d != null && !File.Exists(Path.Combine(d.FullName, "src/app/Rah/MainForm.cs"))) d = d.Parent;
		return d?.FullName ?? Directory.GetCurrentDirectory();
	}

	// 2026-12-29 item 4: the Iran direct domain_suffix list = .ir + SingBoxConfig.IranDirectDomains (aparat, filimo, …)
	static readonly string IrJ = "[\"ir\", \"xn--mgba3a4f16a\"" + string.Concat(SingBoxConfig.IranDirectDomains.Select(d => ", \"" + d + "\"")) + "]";
	static int Main()
	{
		ThreadPool.SetMinThreads(64, 64); // مثل برنامه (PoolTune): آزمون‌های مسدودکننده نخ‌ها را تمام نکنند
		Console.WriteLine("── LinkHealth: وضعیت داده (مورد ۳) ──");
		{
			// REPRO: 0.11.5 بعد از ۳ آزمون ناموفق (۱۵ ثانیه) فقط لاگ می‌نوشت، رابط «متصل» سبز می‌ماند و هیچ ترمیمی نبود
			var lg = Legacy(new[] { false, false, false, false, false, false, false, false });
			var h = new LinkHealth();
			var acts = Run(h, Dead(0, 12));
			Ok("REPRO 0.11.5 watchdog only logged a dead tunnel (no UI state, no repair) — new: «no data» after 2 failed probes", lg.noted && !lg.acted
				&& acts.Count > 0 && acts[0].A == LinkHealth.Act.ShowNoData && acts[0].T <= 1.5, string.Join(",", acts.Select(a => $"{a.T}:{a.A}")));
			Ok("one failed probe alone does not flip the UI", new LinkHealth().Probe(false, S(0), true) == LinkHealth.Act.None);
			var a2 = h.Probe(true, S(13), true);
			Ok("first good probe → normal state at once", a2 == LinkHealth.Act.ShowOk && !h.NoData);
			Ok("good probe while already normal: nothing", h.Probe(true, S(17), true) == LinkHealth.Act.None);
			var b = new LinkHealth(); b.Begin(true, S(100));
			Ok("tunnel kept without data starts in «no data»", b.NoData && b.Probe(true, S(101), true) == LinkHealth.Act.ShowOk);
			var c = new LinkHealth();
			Ok("probe interval: 15 s when fine (speed S2, was 4 s), 1.5 s when failing (data coming back is seen quickly)", c.NextDelayMs == 15000 && c.ProbeTimeoutMs == 4000);
			var tp = new LinkHealth(); tp.Traffic(LinkHealth.AliveBytes - 1, 0, 1.0);
			Ok("speed S2: traffic below AliveBytes does not prove alive", !tp.TrafficProvesAlive && !tp.SkipProbeForTraffic());
			tp.Traffic(1, 0, 1.0);
			Ok("speed S2: >=128 KB in window proves alive and skips the probe", tp.TrafficProvesAlive && tp.SkipProbeForTraffic());
			int skips = 1; while (tp.SkipProbeForTraffic()) skips++;
			Ok("speed S2: traffic skips capped (direct traffic cannot hide a dead tunnel)", skips == LinkHealth.MaxActiveOverrides);
			tp.Probe(true, S(20), true); tp.Traffic(200_000, 0, 1.0);
			Ok("speed S2: a real probe re-arms the skip cap", tp.SkipProbeForTraffic());
			var tn = new LinkHealth(); tn.Begin(true, S(0)); tn.Traffic(200_000, 0, 1.0);
			Ok("speed S2: never skip while noData (recovery needs a real probe)", !tn.SkipProbeForTraffic());
			c.Probe(false, S(0), true);
			Ok("probe interval after a failure", c.NextDelayMs == 1500 && c.ProbeTimeoutMs == 3000);
			// 2026-12-30 grace after TUN up (false E301): no watchdog data probe for 3 s, generation-scoped, boundary exclusive
			Ok("tun grace: inside window", WatchdogPolicy.InTunGrace(3, 3, 0) && WatchdogPolicy.InTunGrace(3, 3, 2999) && WatchdogPolicy.TunGraceMs == 3000);
			Ok("tun grace: expires at boundary", !WatchdogPolicy.InTunGrace(3, 3, 3000) && !WatchdogPolicy.InTunGrace(3, 3, 3001) && !WatchdogPolicy.InTunGrace(3, 3, -1));
			Ok("tun grace: other generation never gated", !WatchdogPolicy.InTunGrace(2, 3, 0) && !WatchdogPolicy.InTunGrace(-1, -1, 0));
			Ok("wiring: TunReady stamps grace, watchdog honours it", File.ReadAllText(Path.Combine(FindRoot(), "src/app/Rah/MainForm.cs")).Contains("tunReadyGen = connGen + 1")
				&& File.ReadAllText(Path.Combine(FindRoot(), "src/app/Rah/MainForm.cs")).Contains("WatchdogPolicy.InTunGrace(tunReadyGen, connGen"));
		}

		Console.WriteLine("── LinkHealth: ترمیم سریع بعد از شبکهٔ ضعیف (مورد ۴) ──");
		{
			var h = new LinkHealth();
			var acts = Run(h, Dead(0, 30));
			var restarts = acts.Where(a => a.A == LinkHealth.Act.RestartEngine).Select(a => a.T).ToList();
			var rec = acts.Where(a => a.A == LinkHealth.Act.Reconnect).Select(a => a.T).ToList();
			// 0.13.0-test2 (owner 2026-12-25; telemetry: E312 «no data» restarts 3 s into a stall): short stalls are left alone (0.10.6)
			Ok("REPRO 0.13.0-test2: no engine restart on a short stall — first (and only) restart after a confirmed 30 s outage (was ~6 s, twice)", restarts.Count == 1 && restarts[0] >= LinkHealth.RestartAfterSec && restarts[0] < LinkHealth.RestartAfterSec + 1.5, string.Join(",", restarts));
			var acts2 = Run(new LinkHealth(), Dead(0, 80));
			var rec2 = acts2.Where(a => a.A == LinkHealth.Act.Reconnect).Select(a => a.T).ToList();
			Ok("then a fresh race only after 75 s of confirmed outage (was 28 s)", rec.Count == 0 && rec2.Count == 1 && rec2[0] >= LinkHealth.ReconnectAfterSec && rec2[0] < LinkHealth.ReconnectAfterSec + 1.5, string.Join(",", rec2));
			// tunnel that never passes data (other VPN): at most 3 automatic reconnects per 5 minutes
			var k = new LinkHealth(); int n = 0;
			for (double t = 0; t < 280; t += 1.5) { if (k.Probe(false, S(t), true) == LinkHealth.Act.Reconnect) { n++; k.Begin(true, S(t)); } }
			Ok("automatic reconnects capped (3 per 5 min) for a tunnel that never passes data", n == LinkHealth.MaxAutoReconnects, n.ToString());
			Ok("cap frees up after the window", k.AutoReconnectAllowed(S(700)));
			// network down: no repair while the physical network is down; on return and still dead → restart at once
			var w = new LinkHealth();
			var a1 = Run(w, Dead(0, 30, 1.5, net: false));
			Ok("no engine restart / reconnect while the physical network is down", a1.All(a => a.A == LinkHealth.Act.ShowNoData), string.Join(",", a1.Select(a => $"{a.T}:{a.A}")));
			Ok("REPRO 0.13.0-test2: network back but tunnel still silent → no instant restart; the outage counts from the return (network up)",
				w.Probe(false, S(31.5), true) == LinkHealth.Act.None && w.Probe(false, S(46.5), true) == LinkHealth.Act.RestartEngine);
			var w2 = new LinkHealth(); w2.Probe(true, S(0), true); w2.NetChanged(false);
			Ok("network change event + failed probe → no immediate restart (aether redials by itself)", w2.Probe(false, S(2), true) == LinkHealth.Act.None);
			Ok("data back after a restart resets the repair counters", w2.Probe(true, S(4), true) == LinkHealth.Act.None && w2.Restarts == 0);
			Ok("retry after a failed automatic reconnect: short and capped (2, 4, 8, 10, 10 s)",
				LinkHealth.RetryDelayMs(0) == 2000 && LinkHealth.RetryDelayMs(1) == 4000 && LinkHealth.RetryDelayMs(2) == 8000 && LinkHealth.RetryDelayMs(3) == 10000 && LinkHealth.RetryDelayMs(9) == 10000);
			var x = new LinkHealth();
			Ok("external auto-reconnects (sing-box died) share the same cap", x.TakeAutoReconnect(S(0)) && x.TakeAutoReconnect(S(1)) && x.TakeAutoReconnect(S(2)) && !x.TakeAutoReconnect(S(3)));
		}

		Console.WriteLine("── 0.12.0-test fast stall detection: a stall counts from when the failed probe was SENT ──");
		{
			// real watchdog timing: a failing probe takes its whole timeout (4 s when fine, 3 s when failing), then NextDelayMs to the next one.
			// stall starts at t=0 with a probe in flight. Old: the stall was counted from the first timeout (t=4) → repair at ~13 s.
			double Timed(bool sent)
			{
				var h = new LinkHealth(); double t = 0;
				for (int i = 0; i < 20; i++)
				{
					double at = t; t += h.ProbeTimeoutMs / 1000.0;
					var a = h.Probe(false, S(t), true, sent ? S(at) : (TimeSpan?)null);
					if (a == LinkHealth.Act.RestartEngine || a == LinkHealth.Act.Reconnect) return t;
					t += h.NextDelayMs / 1000.0;
				}
				return -1;
			}
			double old = Timed(false), now = Timed(true);
			Ok("REPRO 0.13.0-test2: a stall is repaired only after ≥ 30 s of confirmed outage, counted from when the failed probe was sent", now >= LinkHealth.RestartAfterSec && now <= LinkHealth.RestartAfterSec + 4 && old >= now, $"old {old} s, new {now} s");
			var one = new LinkHealth();
			Ok("no false positive: one failed probe that ran 31 s (busy link; longer than RestartAfterSec) never repairs on its own — needs «no data» (2 quiet failures)",
				one.Probe(false, S(31), true, S(0)) == LinkHealth.Act.None && !one.NoData);
			var two = new LinkHealth(); two.Probe(false, S(4), true, S(0));
			Ok("second quiet failure 8.5 s in → no repair yet; ≥ RestartAfterSec since the first was sent → repair", two.Probe(false, S(8.5), true, S(5.5)) == LinkHealth.Act.ShowNoData && two.Probe(false, S(30.5), true, S(27)) == LinkHealth.Act.RestartEngine);
			var tr = new LinkHealth(); tr.Probe(false, S(4), true, S(0)); tr.Traffic(500_000, 500_000, 1.0);
			Ok("no false positive: traffic through the tunnel between the failures still resets the stall", tr.Probe(false, S(8.5), true, S(5.5)) == LinkHealth.Act.None && !tr.NoData);
			var nt = new LinkHealth();
			Ok("sentAt after the result time is ignored (clock skew)", nt.Probe(false, S(4), true, S(9)) == LinkHealth.Act.None && nt.Probe(false, S(5.5), true, S(5)) == LinkHealth.Act.ShowNoData
				&& nt.Probe(false, S(10.5), true, S(9)) == LinkHealth.Act.None && nt.Probe(false, S(34.5), true, S(33)) == LinkHealth.Act.RestartEngine);
			string mf0 = File.ReadAllText(Path.Combine(FindRoot(), "src/app/Rah/MainForm.cs"));
			int iS = mf0.IndexOf("var sentAt = healthClock.Elapsed;"), iP = mf0.IndexOf("bool okData = trafficAlive || await Tunnel.PassesDataAsync(health.ProbeTimeoutMs);");
			Ok("wiring: the watchdog passes the probe's send time", iS > 0 && iP > iS && mf0.Contains("var act = health.Probe(okData, healthClock.Elapsed, NetWatch.EvaluateNotDown(false), sentAt, trafficAlive);") && mf0.Contains("health.SkipProbeForTraffic()"));
		}

		Console.WriteLine("── 0.11.6 fix: no false E301 under upload load (speedtests 2026-12-18) ──");
		{
			// REPRO: 10 of 13 speedtests got E301 during upload (loaded latency 2.5–5.3 s > 3–4 s probe timeout) while bytes kept flowing.
			// 0.11.6 before the fix: two failed probes → «no data» regardless of traffic.
			var h = new LinkHealth(); var acts = new List<LinkHealth.Act>();
			for (int i = 0; i < 5; i++) { h.Traffic(150_000, 1_400_000, 1.0); acts.Add(h.Probe(false, S(i * 1.5), true)); }
			Ok("REPRO probes failing while ~1.4 MB/s flows through the tunnel → never «no data»", !h.NoData && acts.All(a => a == LinkHealth.Act.None), string.Join(",", acts));
			var busy = new LinkHealth(); busy.Traffic(100_000, 400_000, 1.0);
			Ok("REPRO busy link → long probe timeout (≥ 9 s; was 4 s)", busy.Busy && busy.ProbeTimeoutMs >= 9000 && busy.ProbeTimeoutMs > LinkHealth.OkProbeTimeoutMs, busy.ProbeTimeoutMs + " ms");
			var idle = new LinkHealth(); idle.Traffic(2_000, 2_000, 1.0);
			Ok("idle link keeps the normal timeout", !idle.Busy && idle.ProbeTimeoutMs == LinkHealth.OkProbeTimeoutMs);
			var q = new LinkHealth(); q.Traffic(20_000, 20_000, 1.0); // only our own probe/TLS bytes
			Ok("probe-sized traffic does not count as data passing", q.Probe(false, S(0), true) == LinkHealth.Act.None && q.Probe(false, S(1.5), true) == LinkHealth.Act.ShowNoData);
			var z = new LinkHealth();
			Ok("zero traffic: «no data» after N consecutive failures as before", z.Probe(false, S(0), true) == LinkHealth.Act.None && z.Probe(false, S(1.5), true) == LinkHealth.Act.ShowNoData);
			// dead foreign tunnel + direct Iranian traffic through the TUN: capped, still detected
			var d = new LinkHealth(); int k = 0; double t = 0; LinkHealth.Act a = LinkHealth.Act.None;
			while (a != LinkHealth.Act.ShowNoData && k < 30) { d.Traffic(300_000, 300_000, 1.0); a = d.Probe(false, S(t), true); t += 1.5; k++; }
			Ok("endless traffic cannot hide a dead tunnel forever (capped overrides)", a == LinkHealth.Act.ShowNoData && k == LinkHealth.MaxActiveOverrides + LinkHealth.NoDataAfterFails, k + " probes");
			var r = new LinkHealth(); r.Probe(false, S(0), true); r.Traffic(500_000, 500_000, 1.0); r.Probe(false, S(1.5), true);
			Ok("traffic between failures resets the count (needs N consecutive quiet failures)", !r.NoData && r.Fails == 0);
			var u = new LinkHealth(); for (int i = 0; i < 4; i++) { u.Traffic(500_000, 500_000, 1.0); u.Probe(false, S(i * 1.5), true); }
			u.Probe(true, S(7), true); u.Traffic(500_000, 500_000, 1.0);
			Ok("a good probe resets the override cap", u.Probe(false, S(8), true) == LinkHealth.Act.None && !u.NoData);
			var nd = new LinkHealth(); nd.Begin(true, S(0));
			var nacts = new List<LinkHealth.Act>(); for (double tt = 0; tt <= 9; tt += 1.5) { nd.Traffic(400_000, 400_000, 1.0); nacts.Add(nd.Probe(false, S(tt), true)); }
			Ok("bytes flowing while red: no engine restart/reconnect on a busy link", nacts.All(x => x == LinkHealth.Act.None), string.Join(",", nacts));
		}

		Console.WriteLine("── 0.11.6 fix: engine restarts give Psiphon time to re-establish (field 2026-12-18 psiphon-nl / warp-via-psiphon) ──");
		{
			// field: no data after TUN up → restart at 8 s, again at 21-31 s (10 s gap), Psiphon needs 10-46 s to re-establish,
			// so every restart killed the previous re-establish → dead 63-105 s until the auto reconnect (a fresh race).
			// model: the engine passes data again 25 s after its LAST restart (Psiphon connected in 17 s on this line).
			string Sim(double setup, out double okAt)
			{
				var h = new LinkHealth(); h.Begin(true, S(0), setup); double last = -1; okAt = -1; var log = new System.Collections.Generic.List<string>();
				for (double t = 1.5; t < 120; t += 1.5)
				{
					bool ok = last >= 0 && t - last >= 25;
					var a = h.Probe(ok, S(t), true);
					if (ok) { okAt = t; break; }
					if (a == LinkHealth.Act.RestartEngine) { last = t; log.Add("R" + t); }
					if (a == LinkHealth.Act.Reconnect) { log.Add("X" + t); break; }
				}
				return string.Join(",", log);
			}
			string ps = Sim(17, out double psOk);
			Ok("REPRO Psiphon (setup 17 s, re-establish 25 s): one restart, data back without an auto reconnect", psOk > 0 && psOk <= 60 && ps == "R30", ps + " ok@" + psOk);
			var g = new LinkHealth(); g.Begin(false, S(0), 17);
			Ok("Psiphon restart gap = 1.5 × setup + 5 s", Math.Abs(g.RestartGap - 30.5) < 0.01, g.RestartGap.ToString());
			var w = new LinkHealth(); w.Begin(false, S(0), 46);
			Ok("Psiphon gap capped (MaxSetupGapSec)", w.RestartGap == LinkHealth.MaxSetupGapSec, w.RestartGap.ToString());
			// 0.13.0-test2: the fresh race (75 s) also waits the slow engine's restart gap after the in-place restart (was only checked on the old 28 s path)
			var pg = new LinkHealth(); pg.Begin(true, S(0), 46);
			var pgl = Run(pg, Dead(1.5, 150)).Where(x => x.A == LinkHealth.Act.RestartEngine || x.A == LinkHealth.Act.Reconnect).ToList();
			Ok("slow Psiphon (gap 60 s): one restart, the fresh race only a full restart gap later (its re-establish is not cut short)",
				pgl.Count >= 2 && pgl[0].A == LinkHealth.Act.RestartEngine && pgl[1].A == LinkHealth.Act.Reconnect && pgl[1].T - pgl[0].T >= LinkHealth.MaxSetupGapSec, string.Join(",", pgl.Select(x => x.A + "@" + x.T)));
			var f = new LinkHealth(); f.Begin(false, S(0));
			Ok("non-Psiphon engines keep the fast 10 s repair gap", f.RestartGap == LinkHealth.RestartGapSec);
			string wg = Sim(0, out double _);
			Ok("non-Psiphon: one restart after the 30 s outage (no second restart 10 s later), data back", wg == "R30", wg);
			var r = new LinkHealth(); r.Begin(false, S(0), 0);
			Ok("wiring: MainForm passes the Psiphon engine's connect time", File.ReadAllText(Path.Combine(FindRoot(), "src/app/Rah/MainForm.cs")).Contains("health.Begin(t0.StartedNoData, healthClock.Elapsed, a.Psiphon ? a.Took.TotalSeconds : 0);"));
		}
		Console.WriteLine("── 0.11.9 fix: E301 with DropDiag «route cut» → fresh race, no useless same-engine restarts (field 2026-12-19, wg-nat64-fi) ──");
		{
			// field: wg-nat64-fi, E301, DropDiag: Wi-Fi Up, gateway 2 ms, domestic 43 ms, engine port 0 ms → Route («مسیر خارج قطع است»);
			// then «ترمیم سریع» restarted the same engine twice (TUN up, download 8 Kb/s, upload 0) before any fresh race.
			// model: probes every 1.5 s, all fail; the diagnosis verdict lands ~3.5 s after «no data» (t = 5).
			string Seq(LinkHealth h, double verdictAt, double until, out double recAt, double from = 0)
			{
				var log = new List<string>(); recAt = -1; bool fed = verdictAt < 0;
				for (double t = from; t <= until + 1e-9; t += 1.5)
				{
					if (!fed && t >= verdictAt) { fed = true; var v = h.RouteCut(S(verdictAt)); if (v != LinkHealth.Act.None) log.Add($"{v}@{verdictAt}"); if (v == LinkHealth.Act.Reconnect) { recAt = verdictAt; break; } }
					var a = h.Probe(false, S(t), true);
					if (a == LinkHealth.Act.RestartEngine || a == LinkHealth.Act.Reconnect) log.Add($"{a}@{t}");
					if (a == LinkHealth.Act.Reconnect) { recAt = t; break; }
				}
				return string.Join(",", log);
			}
			var old = Seq(new LinkHealth(), -1, 40, out double oldRec);
			var h1 = new LinkHealth();
			var nw = Seq(h1, 5, 40, out double rec1);
			Ok("without a verdict: one in-place restart at 30 s, no fresh race before 75 s", old == "RestartEngine@30" && oldRec < 0, old);
			Ok("REPRO route cut: Route verdict → fresh race as soon as the tunnel was RestartAfterSec without data, no engine restart", !nw.Contains("RestartEngine") && rec1 >= LinkHealth.RestartAfterSec && rec1 <= LinkHealth.RestartAfterSec + 1.5 && h1.CutReconnect, nw);
			var h3 = new LinkHealth(); for (double t = 0; t <= 28.5; t += 1.5) h3.Probe(false, S(t), true);
			var a3e = new LinkHealth(); a3e.Probe(false, S(0), true); a3e.Probe(false, S(1.5), true);
			var a3 = h3.RouteCut(S(30.5));
			Ok("RouteCut itself returns Reconnect when already due (30 s outage; no wait for the next probe); not on a short stall", a3 == LinkHealth.Act.Reconnect && h3.CutReconnect && a3e.RouteCut(S(6.5)) == LinkHealth.Act.None, a3.ToString());
			// slow engine (Psiphon, setup 17 s → gap 30.5 s): a restart already ran; the verdict does not cut its re-establish short and does not restart again
			var h4 = new LinkHealth(); h4.Begin(true, S(0), 17);
			var p4 = Seq(h4, 9, 60, out double rec4, 1.5);
			Ok("route cut (slow engine): no useless restart, a fresh race once the outage is 30 s", !p4.Contains("RestartEngine") && rec4 >= LinkHealth.RestartAfterSec && rec4 < LinkHealth.RestartAfterSec + 1.6, p4);
			// auto-reconnect cap full: old behaviour (engine restart is the only repair left)
			var h5 = new LinkHealth(); for (int i = 0; i < LinkHealth.MaxAutoReconnects; i++) h5.TakeAutoReconnect(S(i));
			h5.Begin(true, S(10)); var a5 = h5.RouteCut(S(17));
			Ok("REPRO 0.13.0-test2 one shared cap full: no Reconnect and no restart — the tunnel is left alone (was: quick repair loop)", a5 == LinkHealth.Act.None && h5.Probe(false, S(17.5), true) == LinkHealth.Act.None && h5.Probe(false, S(45), true) == LinkHealth.Act.None, a5.ToString());
			// 0.13.0-test2: shared cap full and a 34 s outage → the Route verdict starts no fresh race either
			var h5b = new LinkHealth(); for (int i = 0; i < RecoveryBudget.Max; i++) h5b.TakeAutoReconnect(S(i)); for (double t = 0; t <= 33; t += 1.5) h5b.Probe(false, S(t), true);
			var a5b = h5b.RouteCut(S(34));
			Ok("route cut with the shared cap full: no fresh race (the verdict takes from the same RecoveryBudget)", a5b == LinkHealth.Act.None && !h5b.CutReconnect, a5b.ToString());
			// 0.13.0-test2: an in-place restart already ran (slow engine, gap 30.5 s): a later Route verdict waits the restart gap before the fresh race
			var h4b = new LinkHealth(); h4b.Begin(true, S(0), 17);
			var p4b = Seq(h4b, 33, 120, out double rec4b, 1.5);
			var r4b = p4b.Split(',').Where(x => x.StartsWith("RestartEngine@")).Select(x => double.Parse(x.Substring(14), System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
			Ok("route cut after an in-place restart: the fresh race waits the restart gap (re-establish not cut short)", r4b > 0 && rec4b > 0 && rec4b - r4b >= h4b.RestartGap - 1e-9, p4b);
			var h6 = new LinkHealth(); h6.Probe(false, S(0), true); h6.Probe(false, S(1.5), true); h6.Probe(true, S(3), true);
			Ok("stale verdict (data already back) is ignored", h6.RouteCut(S(4)) == LinkHealth.Act.None && !h6.RouteCutKnown);
			var h7 = new LinkHealth(); h7.Probe(false, S(0), true); h7.Probe(false, S(1.5), true); h7.RouteCut(S(3)); h7.Probe(true, S(4), true);
			var s7 = Seq(h7, -1, 40, out double _, 5);
			Ok("data back clears the verdict: the next drop gets the normal quick repair", s7.StartsWith("RestartEngine"), s7);
			var h8 = new LinkHealth(); h8.Probe(false, S(0), true); h8.Probe(false, S(1.5), true); h8.RouteCut(S(4)); h8.NetChanged(false);
			var s8 = Seq(h8, -1, 40, out double _, 6);
			Ok("network change clears the verdict (it was about the old network): no restart on return, the normal 30 s rule from then", s8 == "RestartEngine@30" && !h8.RouteCutKnown, s8);
			// other verdicts (WiFi/Isp/Engine/Unknown) never reach LinkHealth: unchanged behaviour
			var h9 = new LinkHealth(); var s9 = Seq(h9, -1, 40, out double rec9);
			Ok("no Route verdict: two restarts, then the normal fresh race, not flagged as a route cut", s9 == old && !h9.CutReconnect && rec9 == oldRec, s9);
			var t10 = new LinkHealth(); t10.Probe(false, S(0), true); t10.Probe(false, S(1.5), true); t10.RouteCut(S(4)); t10.Begin(false, S(10));
			Ok("a new tunnel starts without the old verdict", !t10.RouteCutKnown && !t10.CutReconnect);
			string mf = File.ReadAllText(Path.Combine(FindRoot(), "src/app/Rah/MainForm.cs"));
			Ok("wiring: the DropDiag verdict reaches the UI thread with its connection generation", mf.Contains("DropDiag.Start(port, Log, verdict: v => UiPost(() => OnDropVerdict(gen, v)));"));
			Ok("wiring: only a Route verdict of the current connection is used", mf.Contains("if (verdict != DropDiag.Route || gen != connGen || tunnel == null || !wantConnected) return;") && mf.Contains("var act = health.RouteCut(healthClock.Elapsed);"));
			Ok("wiring: a verdict that lands during a probe/repair is applied by the watchdog after it", mf.Contains("if (routeVerdictGen == connGen && !probing) { routeVerdictGen = -1; if (ApplyRouteCut()) return; }"));
			Ok("wiring: a route-cut reconnect leaves the method out of the next races on this network and forgets its dead endpoint", mf.Contains("RouteCuts.Shared.Cut(n, connUplink, RouteCuts.Now);") && mf.Contains("bool single = Tunnel.LastRaceSize <= 1;")
				&& mf.Contains("EndpointScan.ForgetPeer(key, ep)") && mf.Contains("مسیر خارج قطع است → بدون ترمیم بی‌فایده، مسابقهٔ تازه بدون {n}"));
			Ok("wiring: every watchdog Reconnect goes through NoDataReconnect", mf.Contains("else if (act == LinkHealth.Act.Reconnect) NoDataReconnect();"));
		}

		Console.WriteLine("── 0.11.6 fix: watchdog probe timeout follows the tunnel RTT (Psiphon field test 2026-12-18) ──");
		{
			// psiphon US/LAX: in-tunnel latency 1.3 s, fresh HTTPS probe through the TUN 4.5-7.5 s → every probe timed out at 3-4 s → E301 + engine restart
			var ps = new LinkHealth(); ps.Rtt(1300);
			Ok("REPRO high-RTT tunnel (1.3 s): probe timeout ≥ 7 s (fixed 4 s failed a working Psiphon tunnel)", ps.ProbeTimeoutMs >= 7000, ps.ProbeTimeoutMs + " ms");
			var lg = new LinkHealth(); lg.Rtt(1300); var acts = new System.Collections.Generic.List<LinkHealth.Act>();
			// the same 5-7 s probes: with the RTT-based timeout they answer, so no «no data» and no restart
			foreach (int took in new[] { 4600, 5200, 7400, 6700, 4700 }) acts.Add(lg.Probe(took <= lg.ProbeTimeoutMs, TimeSpan.FromSeconds(acts.Count * 4), true));
			Ok("REPRO Psiphon 4.6-7.4 s probes: no E301, no engine restart", acts.TrueForAll(a => a == LinkHealth.Act.None) && !lg.NoData, string.Join(",", acts));
			var fast = new LinkHealth(); fast.Rtt(150);
			Ok("fast tunnel (150 ms) keeps the 4 s timeout (dead tunnels still found quickly)", fast.ProbeTimeoutMs == LinkHealth.OkProbeTimeoutMs, fast.ProbeTimeoutMs + " ms");
			var cap = new LinkHealth(); cap.Rtt(9000);
			Ok("timeout capped (MaxProbeTimeoutMs)", cap.ProbeTimeoutMs == LinkHealth.MaxProbeTimeoutMs);
			var keep = new LinkHealth(); keep.Rtt(1300); keep.Rtt(-1);
			Ok("a failed latency measurement keeps the last RTT", keep.ProbeTimeoutMs >= 7000);
			var bad = new LinkHealth(); bad.Rtt(1300); bad.Probe(false, TimeSpan.Zero, true);
			Ok("after a failure the short bad-state timeout does not undercut the RTT timeout", bad.ProbeTimeoutMs >= 7000, bad.ProbeTimeoutMs + " ms");
			Ok("wiring: every latency result reaches LinkHealth", System.IO.File.ReadAllText(System.IO.Path.Combine(FindRoot(), "src/app/Rah/MainForm.cs")).Contains("void ShowPing(int ms) { pingMs = ms; health.Rtt(ms);"));
		}

		Console.WriteLine("── 0.11.6 fix: speed meter (identical up/down during E301) ──");
		{
			// sing-box «system» stack: every app byte crosses the TUN twice → TUN sent ≈ received ≈ up + down
			static (long, long) Legacy(long tRx, long tTx, long pRx, long pTx) => (Math.Min(tRx, pRx), Math.Min(tTx, pTx));
			var lg = Legacy(340_000, 340_000, 1_000_000, 900_000);
			var nw = SpeedMeter.Split(340_000, 340_000, 1_000_000, 900_000, true);
			Ok("REPRO symmetric TUN counters below both physical directions → old meter showed identical up/down", lg.Item1 == lg.Item2 && nw.Down != nw.Up && Math.Abs(nw.Down + nw.Up - 340_000) <= 2, $"old {lg}, new {nw}");
			var dl = SpeedMeter.Split(1_050_000, 1_050_000, 1_100_000, 60_000, true);
			Ok("download: direction follows the physical adapter", dl.Down > 900_000 && dl.Up < 80_000, dl.ToString());
			var ul = SpeedMeter.Split(2_100_000, 2_100_000, 90_000, 2_000_000, true);
			Ok("upload: up = physical tx, down small", ul.Up == 2_000_000 && ul.Down == 90_000, ul.ToString());
			Ok("nothing through the tunnel → 0/0 (Wi-Fi traffic outside the tunnel not shown)", SpeedMeter.Split(0, 0, 500_000, 500_000, true) == (0, 0));
			Ok("physical adapter idle → 0/0 (packets only reaching the TUN are not traffic)", SpeedMeter.Split(400_000, 400_000, 0, 0, true) == (0, 0));
			Ok("no physical adapter known → TUN counters as before", SpeedMeter.Split(5, 7, 0, 0, false) == (5, 7));
		}

		Console.WriteLine("── 0.11.6 fix: speed meter during an upload buffered by the engine (field test 2026-12-18) ──");
		{
			// diag-auto-fix15: 15 MB entered the TUN in the first ~3 s, then TUN +1-3 KB/s (ACKs) while Wi-Fi sent 300-400 KB/s for 20 s
			var m = new SpeedMeter();
			var first = m.Next(15_000_000, 15_000_000, 24_000, 405_000, true, 1.0);
			Ok("burst tick: shows what really left the adapter, not the 15 MB the TUN swallowed", first == (24_000, 405_000), first.ToString());
			long upSum = 0; int zeroTicks = 0;
			for (int i = 0; i < 20; i++) { var x = m.Next(1_500, 1_500, 23_000, 370_000, true, 1.0); upSum += x.Up; if (x.Up < 100_000) zeroTicks++; }
			Ok("REPRO upload drain: up follows the Wi-Fi (~370 KB/s) while the TUN is quiet — old meter showed ~0", zeroTicks == 0 && upSum >= 20 * 360_000, $"up sum {upSum}, ticks < 100 KB/s: {zeroTicks}");
			var legacy = SpeedMeter.Split(1_500, 1_500, 23_000, 370_000, true);
			Ok("(the stateless per-tick rule alone gives ~0 for the same tick)", legacy.Up < 5_000, legacy.ToString());
			Ok("backlog is paid out, not invented: credit falls by what the adapter carried", m.Credit == 15_000_000 - 429_000 + 20 * (1_500 - 393_000), m.Credit.ToString());
			// the backlog expires: once nothing new entered the TUN for CreditLifeSec, Wi-Fi traffic outside the tunnel is not shown
			var e = new SpeedMeter(); e.Next(5_000_000, 5_000_000, 0, 100_000, true, 1.0);
			for (int i = 0; i < (int)SpeedMeter.CreditLifeSec + 1; i++) e.Next(0, 0, 0, 0, true, 1.0);
			Ok("backlog expires CreditLifeSec after its last top-up", e.Next(0, 0, 200_000, 200_000, true, 1.0) == (0, 0) && e.Credit == 0, e.Credit.ToString());
			var c = new SpeedMeter(); c.Next(900_000_000, 900_000_000, 0, 0, true, 1.0);
			Ok("backlog capped (MaxCredit)", c.Credit == SpeedMeter.MaxCredit, c.Credit.ToString());
			var r = new SpeedMeter(); r.Next(3_000_000, 3_000_000, 0, 50_000, true, 1.0); r.Reset();
			Ok("Reset (connect/disconnect) clears the backlog", r.Credit == 0 && r.Next(0, 0, 100_000, 100_000, true, 1.0) == (0, 0));
			var st = new SpeedMeter(); var s1 = st.Next(1_000_000, 1_000_000, 900_000, 170_000, true, 1.0);
			Ok("steady traffic (TUN a bit below the adapter: headers) scaled as before, no backlog", s1 == SpeedMeter.Split(1_000_000, 1_000_000, 900_000, 170_000, true) && s1.Down + s1.Up <= 1_000_000 && st.Credit == 0, s1 + " credit " + st.Credit);
		}

		Console.WriteLine("── TunTeardown: قطع سریع و اتصال فوری بعد از قطع (مورد ۱) ──");
		{
			// REPRO: sing-box GUID = md5("wintun"+name). Same name while the old adapter is still being removed → it reopens the stale
			// adapter (routes «already exists», no traffic). A new TUN must never take a name that is still present.
			Ok("REPRO: new TUN never reuses the name of an adapter still present", TunTeardown.PickName(new[] { "RahVPN" }, "RahVPN") == "RahVPN2" && TunTeardown.PickName(new[] { "RahVPN2" }, "RahVPN2") == "RahVPN");
			Ok("names alternate even when the old adapter is already gone", TunTeardown.PickName(new string[0], "RahVPN") == "RahVPN2" && TunTeardown.PickName(new string[0], "RahVPN2") == "RahVPN" && TunTeardown.PickName(new string[0], null) == "RahVPN");
			Ok("both present: the older name (not the last used) is taken", TunTeardown.PickName(new[] { "RahVPN", "RahVPN2" }, "RahVPN2") == "RahVPN");
			Ok("name check is case-insensitive", TunTeardown.PickName(new[] { "rahvpn" }, null) == "RahVPN2");
			Ok("all TUN names are ours (cleanup patterns RahVPN* keep working)", TunTeardown.Names.All(TunTeardown.IsOurName) && !TunTeardown.IsOurName("Wi-Fi"));
			Ok("adapter gone right after sing-box stopped: done, no heavy cleanup", TunTeardown.Decide(false, false, false, 200) == TunTeardown.Step.Done);
			Ok("REPRO: adapter still being removed by the driver → wait, no PowerShell/pnputil (0.11.5 ran both on every disconnect)", TunTeardown.Decide(true, false, false, 1500) == TunTeardown.Step.Wait);
			Ok("adapter left after the grace period → heavy cleanup", TunTeardown.Decide(true, false, false, TunTeardown.GraceMs) == TunTeardown.Step.HeavyCleanup);
			Ok("sing-box still alive → wait", TunTeardown.Decide(true, false, true, 9000) == TunTeardown.Step.Wait);
			Ok("graceful stop wait shortened (0.11.5: 8 s)", TunTeardown.StopWaitMs <= 3000 && TunTeardown.GraceMs <= 4000);
			// 0.11.6 fix (video 2026-12-18): reconnect after E301 → Chrome ERR_CONNECTION_RESET then ~24 s DNS_PROBE_FINISHED_NO_INTERNET
			// with a healthy Wi-Fi. A force-killed sing-box skipped its own DNS/route clean-up and «adapter gone» counted as done.
			Ok("REPRO sing-box force-killed, adapter already gone → DNS/route cleanup before going on (was Done)", TunTeardown.Decide(false, false, false, 200, forcedStop: true) == TunTeardown.Step.DnsCleanup);
			Ok("graceful stop, adapter gone → done (no extra cleanup)", TunTeardown.Decide(false, false, false, 200, forcedStop: false) == TunTeardown.Step.Done);
			Ok("force-killed but adapter still there → same wait/heavy path as before", TunTeardown.Decide(true, false, false, 500, true) == TunTeardown.Step.Wait && TunTeardown.Decide(true, false, false, TunTeardown.GraceMs, true) == TunTeardown.Step.HeavyCleanup);
			{
				int calls = 0; var swr = Stopwatch.StartNew();
				bool rdy = TunTeardown.WaitReadyAsync(() => ++calls >= 3, 5000, 50, CancellationToken.None).GetAwaiter().GetResult();
				Ok("ready gate returns as soon as system DNS answers", rdy && calls == 3 && swr.ElapsedMilliseconds < 1500, $"{calls} calls, {swr.ElapsedMilliseconds} ms");
				swr.Restart();
				bool never = TunTeardown.WaitReadyAsync(() => false, 600, 100, CancellationToken.None).GetAwaiter().GetResult();
				Ok("ready gate gives up at its cap (race still starts)", !never && swr.ElapsedMilliseconds < 1500, $"{swr.ElapsedMilliseconds} ms");
				Ok("ready gate: exceptions = not ready", !TunTeardown.WaitReadyAsync(() => throw new Exception("x"), 200, 50, CancellationToken.None).GetAwaiter().GetResult());
			}

			// REPRO: direct-internet probe waited for every target; one blocked target (1.1.1.1:443 in Iran) → 4 s each time
			Func<bool> fast = () => { Thread.Sleep(50); return true; };
			Func<bool> blocked = () => { Thread.Sleep(3000); return false; };
			var targets = new[] { blocked, fast, blocked, blocked };
			var sw = Stopwatch.StartNew(); bool lo = LegacyProbe(targets); long legacyMs = sw.ElapsedMilliseconds;
			sw.Restart(); bool no = TunTeardown.AnyTrue(targets, TunTeardown.ProbeCapMs); long newMs = sw.ElapsedMilliseconds;
			Ok("REPRO: direct-internet probe returns at the first answer (0.11.5 waited for the blocked targets)", lo && legacyMs >= 2900 && no && newMs < 1000, $"old {legacyMs} ms, new {newMs} ms");
			sw.Restart(); bool none = TunTeardown.AnyTrue(new[] { blocked, blocked }, 1000);
			Ok("probe gives up at its cap when nothing answers", !none && sw.ElapsedMilliseconds < 1800, $"{sw.ElapsedMilliseconds} ms");
			sw.Restart(); bool allFalse = TunTeardown.AnyTrue(new Func<bool>[] { () => false, () => throw new Exception("x") }, 3000);
			Ok("all targets fail quickly → false quickly (exceptions = false)", !allFalse && sw.ElapsedMilliseconds < 800, $"{sw.ElapsedMilliseconds} ms");
		}

		Console.WriteLine("── موتورها و sing-box: برگشت سریع و سربار کمتر (موارد ۴ و ۷) ──");
		{
			// 0.13.0-test2 (owner 2026-12-25): aether's own keepalive defaults again — 5 + 8 s / 8 s / 1 s redialled lossy Iranian links over and over
			Ok("REPRO 0.13.0-test2: MASQUE/HTTP2 keepalive 15 s + 20 s timeout (aether defaults; was 5 + 8)", EngineTune.MasqueDeadDetectSec == 35 && EngineTune.Get("AETHER_MASQUE_H2_KEEPALIVE_SECS", 0) == 15 && EngineTune.Get("AETHER_MASQUE_H2_KEEPALIVE_TIMEOUT_SECS", 0) == 20, EngineTune.MasqueDeadDetectSec + " s");
			Ok("REPRO 0.13.0-test2: WireGuard stale 10 s, redial 2 s (aether defaults; was 8 / 1)", EngineTune.Get("AETHER_WG_STALE_SECS", 0) == 10 && EngineTune.Get("AETHER_WG_RECONNECT_SECS", 0) == 2 && EngineTune.Get("AETHER_MASQUE_RECONNECT_SECS", 0) == 2);
			Ok("aether's own 400 ms sniff off (sing-box sniffs; aether routing rules unused)", EngineTune.Get("AETHER_ROUTE_SNIFF", 1) == 0);
			Ok("REPRO: engine DNS after TUN = the user's network DNS (0.11.5: always 1.1.1.1:53, tampered in Iran)", SingBoxConfig.PickEngineDns(new[] { "fe80::1", "127.0.0.1", "172.19.0.2", "192.168.1.1", "8.8.8.8" }) == "192.168.1.1");
			Ok("engine DNS falls back to 1.1.1.1 when the network has none", SingBoxConfig.PickEngineDns(new string[0]) == "1.1.1.1" && SingBoxConfig.PickEngineDns(null) == "1.1.1.1" && SingBoxConfig.PickEngineDns(new[] { "x", "" }) == "1.1.1.1");
			string ps = SingBoxConfig.Build(10817, false, engineDns: "10.0.0.1", udpOk: false, tunName: "RahVPN2");
			string wg = SingBoxConfig.Build(10813, false);
			string only = SingBoxConfig.Build(10817, false, "VPN-Engine-v8.exe", new[] { "chrome.exe" }, null, true, udpOk: false);
			Ok("REPRO: TCP-only exit (Psiphon) rejects UDP at once (0.11.5: QUIC black-holed until the app's timeout)", ps.Contains("{ \"network\": \"udp\", \"action\": \"reject\" }") && !wg.Contains("{ \"network\": \"udp\", \"action\": \"reject\" }"));
			Ok("UDP reject comes after the Iran/LAN direct rules (those keep UDP)", ps.IndexOf("\"network\": \"udp\", \"action\": \"reject\"") > ps.IndexOf("\"ip_is_private\": true"));
			Ok("split «only these through the tunnel»: other apps' UDP is never rejected", !only.Contains("{ \"network\": \"udp\", \"action\": \"reject\" }"));
			Ok("TUN MTU = sing-box default 9000 (0.11.5: 1400, ~6x the packets through Wintun + the system stack)", ps.Contains("\"mtu\": 9000,") && SingBoxConfig.TunMtu == 9000);
			Ok("engine DNS and TUN name land in the config", ps.Contains("\"tag\": \"dns-engine\", \"server\": \"10.0.0.1\"") && ps.Contains("\"interface_name\": \"RahVPN2\""));
			// 0.11.6 fix (field test 9792c05, Direct): rah-outline's DNS over TCP 53 was hijacked by sing-box after TUN up (youtube 0/3, google 1/3)
			// 0.12.0-e203b: our engines are matched by full path of our engines folder (process_path_regex), not by bare name
			string ownProcs = "\"process_path_regex\": [" + string.Join(", ", SingBoxConfig.OwnEngines.Select(e => "\"" + SingBoxConfig.EnginePathRegex(e).Replace("\\", "\\\\") + "\"")) + "]";
			int iEng53 = wg.IndexOf("{ \"type\": \"logical\", \"mode\": \"and\", \"rules\": [{ " + ownProcs + ", \"network\": [\"tcp\", \"udp\"], \"port\": 53 }, { \"ip_is_private\": true, \"invert\": true }], \"outbound\": \"direct\" }");
			int iHijack = wg.IndexOf("{ \"protocol\": \"dns\", \"port\": 53, \"action\": \"hijack-dns\" }"), iSniff = wg.IndexOf("{ \"action\": \"sniff\" }");
			Ok("REPRO engines' DNS over TCP+UDP 53 to public resolvers goes direct BEFORE hijack-dns (private/TUN DNS still hijacked)", iEng53 > iSniff && iSniff >= 0 && iHijack > iEng53, $"sniff {iSniff} eng53 {iEng53} hijack {iHijack}");
			string fx = SingBoxConfig.Build(10884, false, udpOk: false, domainProxy: true);
			Ok("REPRO test7 E201: no override_destination anywhere (sing-box 1.14 removed it; TUN never came up)", !fx.Contains("override_destination") && fx.Contains("{ \"action\": \"sniff\" }"));
			Ok("REPRO Fenix/Ghost TUN: fake-IP DNS hands the domain to the engine (Fastly rejects IP-literal CONNECT; Ghost DoH-through-proxy died)", fx.Contains("\"type\": \"fakeip\", \"tag\": \"dns-fake\", \"inet4_range\": \"198.18.0.0/15\"") && fx.Contains("{ \"query_type\": [\"A\"], \"server\": \"dns-fake\", \"rewrite_ttl\": 10 }") && !wg.Contains("dns-fake"));
			Ok("fake-IP: no dead 198.18 route rule (domain restored before routing), log info, direct resolves via dns-engine",
				!fx.Contains("\"ip_cidr\": [\"198.18.0.0/15\"]") && fx.Contains("\"log\": { \"level\": \"info\"") && wg.Contains("\"log\": { \"level\": \"warn\"")
				&& fx.Contains("{ \"type\": \"direct\", \"tag\": \"direct\", \"domain_resolver\": \"dns-engine\" }"));
			Ok("DNS predefined: use-application-dns.net NXDOMAIN + HTTPS/SVCB empty NOERROR in every config",
				fx.Contains("{ \"domain\": [\"use-application-dns.net\"], \"action\": \"predefined\", \"rcode\": \"NXDOMAIN\" }")
				&& fx.Contains("{ \"query_type\": [\"HTTPS\", \"SVCB\"], \"action\": \"predefined\", \"rcode\": \"NOERROR\" }")
				&& wg.Contains("\"use-application-dns.net\"") && wg.Contains("\"HTTPS\", \"SVCB\""));
			Ok("REPRO Fenix DNS: DoH by domain one.one.one.one via proxy, not 1.1.1.1 IP literal", fx.Contains("\"server\": \"one.one.one.one\", \"domain_resolver\": \"dns-direct\", \"detour\": \"proxy\"") && wg.Contains("\"server\": \"1.1.1.1\""));
			// colleague-3/Hark: split-direct + .ir DNS before fake-IP catch-all; only-mode split after (proxy by domain); self after fake-IP
			string fxSplit = SingBoxConfig.Build(10884, true, "VPN-Engine-v8.exe", new[] { "chrome.exe" }, new[] { "example.com" }, false, udpOk: false, domainProxy: true);
			int iFake = fxSplit.IndexOf("\"server\": \"dns-fake\"");
			Ok("fake-IP after split-direct and .ir DNS rules, before self dns-remote", iFake > fxSplit.IndexOf("{ \"domain_suffix\": [\"example.com\"], \"server\": \"dns-direct\" }")
				&& iFake > fxSplit.IndexOf("{ \"domain_suffix\": " + IrJ + ", \"server\": \"dns-direct\" }")
				&& iFake < fxSplit.IndexOf("{ \"process_name\": [\"VPN-Engine-v8.exe\"], \"server\": \"dns-remote\" }"), "fake " + iFake);
			string fxOnly = SingBoxConfig.Build(10884, true, "VPN-Engine-v8.exe", null, new[] { "example.com" }, true, udpOk: false, domainProxy: true);
			Ok("only-mode split DNS after fake-IP (domain restored for proxy), .ir still before", fxOnly.IndexOf("\"server\": \"dns-fake\"") < fxOnly.IndexOf("{ \"domain_suffix\": [\"example.com\"], \"server\": \"dns-remote\" }")
				&& fxOnly.IndexOf("{ \"domain_suffix\": " + IrJ + ", \"server\": \"dns-direct\" }") < fxOnly.IndexOf("\"server\": \"dns-fake\""));
			// NAT64 regression after route64 removal: gateway /96 excluded from TUN, other IPv6 rejected, ipv4_only DNS
			string nat = SingBoxConfig.Build(10817, false, excludeRoutes: SingBoxConfig.EngineV6Bypass("", null, "64:ff9b::"));
			Ok("coexist: Tailscale/ZeroTier mesh 100.64/10 stays direct, active mesh does not break RahVPN", nat.Contains("\"ip_cidr\": [\"100.64.0.0/10\"], \"outbound\": \"direct\""));
			Ok("NAT64 /96 route_exclude_address kept + v6 reject + ipv4_only", nat.Contains("\"route_exclude_address\": [\"64:ff9b::/96\"]")
				&& nat.Contains("{ \"ip_version\": 6, \"action\": \"reject\" }") && nat.Contains("\"strategy\": \"ipv4_only\"")
				&& SingBoxConfig.EngineV6Bypass("--peer [2001:db8::1]:51820", null, "64:ff9b::")[0] == "2001:db8::1/128");
			// 0.13.0-tunfix (CI 52520540992: «wg» on BPB xray 0/6 through the TUN, engine-kill recovery 57 s): IPv4 endpoints the engines dial → /32 outside the TUN
			var bpb4 = SingBoxConfig.EngineV4Bypass("run -c \"C:\\x\\xray-bpb.json\"", new[] { "8.39.204.95:3476", "162.159.192.83:8886", "162.159.192.158:928", "[2a01:4f9:c010:3f02:64:0:82f:457a]:2371" });
			Ok("REPRO tunfix: xray's BPB IPv4 WireGuard endpoints are /32 route excludes (IPv6 ones stay EngineV6Bypass's)",
				bpb4.SequenceEqual(new[] { "8.39.204.95/32", "162.159.192.83/32", "162.159.192.158/32" }), string.Join(",", bpb4));
			var ae4 = SingBoxConfig.EngineV4Bypass("--wg --peer 162.159.192.1:2408 --bind 127.0.0.1:10813 --dns 1.1.1.1:53", null);
			Ok("tunfix: aether --peer v4 literal excluded; --bind 127.0.0.1 and other ip:port arguments (--dns 1.1.1.1) never", ae4.SequenceEqual(new[] { "162.159.192.1/32" }), string.Join(",", ae4));
			var wiw4 = SingBoxConfig.EngineV4Bypass("--gool --wiw-outer 8.39.204.95:3476 --mim-outer [162.159.198.1]:443 --peer [2001:db8::1]:51820", new[] { "8.39.204.95:3476" });
			Ok("tunfix: --wiw-outer / --mim-outer (bracketed too) as /32, each once, IPv6 peer not", wiw4.SequenceEqual(new[] { "8.39.204.95/32", "162.159.198.1/32" }), string.Join(",", wiw4));
			var priv4 = SingBoxConfig.EngineV4Bypass("--peer 10.1.2.3:51820", new[] { "192.168.1.1:2", "172.16.5.5:3", "172.31.255.1:3", "100.64.1.1:4", "169.254.1.1:5", "127.0.0.1:6", "224.0.0.1:7", "0.0.0.0:8", "172.32.0.1:9", "100.128.0.1:10", "172.15.0.1:11", "nothost:12", "" });
			Ok("tunfix: private / loopback / link-local / CGNAT / multicast / unspecified endpoints never excluded; their neighbours are",
				priv4.SequenceEqual(new[] { "172.32.0.1/32", "100.128.0.1/32", "172.15.0.1/32" }), string.Join(",", priv4));
			Ok("tunfix: nothing to exclude → empty (no route_exclude_address)", SingBoxConfig.EngineV4Bypass(null, null).Length == 0 && SingBoxConfig.MergeExcludes(SingBoxConfig.EngineV4Bypass("--wg --bind 127.0.0.1:10813", null)) == null);
			string wgCfg = SingBoxConfig.Build(10813, true, "VPN-Engine-v8.exe", excludeRoutes: SingBoxConfig.MergeExcludes(SingBoxConfig.EngineV6Bypass("run -c x", bpb4), bpb4));
			Ok("REPRO tunfix: the wg TUN config keeps xray's WireGuard endpoints outside the TUN", wgCfg.Contains("\"route_exclude_address\": [\"8.39.204.95/32\", \"162.159.192.83/32\", \"162.159.192.158/32\"]"), wgCfg.Length.ToString());
			Ok("…in every config (split «only» mode too)", only.IndexOf("\"port\": 53 }, { \"ip_is_private\": true, \"invert\": true }") is int k53 && k53 > 0 && k53 < only.IndexOf("\"hijack-dns\""));
		}

		Console.WriteLine("── 0.11.6 exit-prefs (مورد ۳): سرویس‌های تحریمی گوگل در ترکیبی فقط از WARP ──");
		{
			string hy = SingBoxConfig.Build(10860, true, "VPN-Engine-v8.exe", null, new[] { "google.com" }, false, dnsViaProxyUdp: true, hybridGooglePort: 10862);
			string plain = SingBoxConfig.Build(10813, true);
			string rule = "{ \"domain_suffix\": [" + string.Join(", ", SingBoxConfig.ForeignExitDomains.Select(d => "\"" + d + "\"")) + "], \"outbound\": \"proxy\" }";
			int iF = hy.IndexOf(rule), iIr = hy.IndexOf("{ \"domain_suffix\": " + IrJ + ", \"outbound\": \"direct\" }"),
				iSplit = hy.IndexOf("{ \"domain_suffix\": [\"google.com\"], \"outbound\": \"direct\" }"), iG = hy.IndexOf("\"outbound\": \"google\"");
			Ok("REPRO hybrid: sanctioned Google domains (Play, Firebase, Gemini, SDK downloads) have their own rule to the hybrid engine (WARP only)", iF > 0, "rule missing");
			Ok("REPRO …ahead of the Iranian-sites-direct rules, a user «direct» split domain and the Google route (never an Iranian address)", iF > 0 && iIr > iF && iSplit > iF && iG > iF, $"foreign {iF} ir {iIr} split {iSplit} google {iG}");
			Ok("no sanctioned rule outside the hybrid mode", !plain.Contains("play.googleapis.com"));
			Ok("covers Play, Firebase, Gemini and developer downloads", new[] { "play.googleapis.com", "android.clients.google.com", "firebaseinstallations.googleapis.com", "gemini.google.com", "generativelanguage.googleapis.com", "dl.google.com", "developer.android.com" }.All(d => SingBoxConfig.ForeignExitDomains.Contains(d)));
			// same list as the engine (src/outline/hybrid.go googleForeignExitSuffixes); CI also compares with rah-outline -print-foreign-exit-domains
			string go = File.ReadAllText(Path.Combine(FindRoot(), "src/outline/hybrid.go")).Replace("\r", ""); // CRLF on a Windows checkout (autocrlf)
			int g0 = go.IndexOf("var googleForeignExitSuffixes = []string{"), g1 = go.IndexOf("\n}\n", g0);
			var goList = System.Text.RegularExpressions.Regex.Matches(go.Substring(g0, g1 - g0), "\"([^\"]+)\"").Cast<System.Text.RegularExpressions.Match>().Select(m => m.Groups[1].Value).ToList();
			Ok("sing-box list = engine list", goList.Count > 20 && goList.SequenceEqual(SingBoxConfig.ForeignExitDomains), $"engine {goList.Count}, app {SingBoxConfig.ForeignExitDomains.Length}");
		}

		Console.WriteLine("── 0.11.6 fix: UI text (mode-aware connecting text, bidi isolation) ──");
		{
			// REPRO: «همهٔ روش‌ها هم‌زمان امتحان می‌شوند…» was shown for every mode, also Hybrid (one engine, no race)
			Ok("REPRO Hybrid connecting text names the hybrid mode, not a race of all methods", UiText.Connecting(Mode.Hybrid).Contains("ترکیبی") && !UiText.Connecting(Mode.Hybrid).Contains("همهٔ روش‌ها"));
			Ok("Auto keeps «all methods at once»; single-method modes name their method", UiText.Connecting(Mode.Auto).Contains("همهٔ روش‌ها") && UiText.Connecting(Mode.Direct).Contains("رفع فیلتر") && !UiText.Connecting(Mode.Direct).Contains("مستقیم") && UiText.Connecting(Mode.Psiphon).Contains("Psiphon") && UiText.Connecting(Mode.WireGuard).Contains("WireGuard"));
			// 0.11.6 fix (مورد ۵): LRI/PDI در Label وین‌فرمز جعبهٔ «LRI»/«PDI» می‌کشید (tools/uitest، رندر offscreen) → RLM دور هر تکهٔ لاتین/عدد
			string iso = UiText.Isolate("direct-psiphon • تونل بالاست ولی داده رد نمی‌کند");
			Ok("REPRO Latin method name inside a Persian subtitle is fenced with RLM (no LRI/PDI: GDI draws them as boxes)", iso.StartsWith("\u200Fdirect-psiphon\u200F") && iso.EndsWith("داده رد نمی‌کند") && iso.IndexOf('\u2066') < 0 && iso.IndexOf('\u2069') < 0, iso.Replace('\u200F', '|'));
			string iso2 = UiText.Isolate("وصل نشد؛ تلاش دوباره تا 4 ثانیه دیگر (sing-box بسته شد)");
			Ok("every Latin/number run fenced, Persian untouched", iso2.Contains("\u200F4\u200F") && iso2.Contains("\u200Fsing-box\u200F") && iso2.Replace("\u200F", "") == "وصل نشد؛ تلاش دوباره تا 4 ثانیه دیگر (sing-box بسته شد)");
			string iso3 = UiText.Isolate("direct-nat64 • 18 ثانیه • IP 141.98.136.76 (DE)");
			Ok("REPRO video subtitle: number «18» kept apart from «direct-nat64» (0.11.3 rendered «direct-nat64 ثانیه • 18»)", iso3 == "\u200Fdirect-nat64\u200F • \u200F18\u200F ثانیه • \u200FIP 141.98.136.76 (DE)\u200F", iso3.Replace('\u200F', '|'));
			Ok("isolation is idempotent and leaves pure Persian alone", UiText.Isolate(iso) == iso && UiText.Isolate("قطع شد") == "قطع شد" && UiText.Isolate(null) == null);
		}

		Console.WriteLine("── 0.11.6 fix: status pill, stats on disconnect, hybrid exit note, flag crop, layout squeeze, details dock ──");
		{
			var off = UiText.Look(UiText.State.Off);
			Ok("REPRO idle pill: «● وصل نیست» in neutral grey (was red «● قطع», the same word as the Disconnect button)", off.Badge == "● وصل نیست" && off.Tone == UiText.Tone.Neutral && !off.Badge.Contains("قطع") && off.Button == "اتصال");
			Ok("red only for «connected but no data»; connected button still «قطع»", UiText.Look(UiText.State.OnNoData).Tone == UiText.Tone.Red && UiText.Look(UiText.State.OnNoData).Badge == UiText.NoDataBadge
				&& UiText.Look(UiText.State.On).Button == "قطع" && UiText.Look(UiText.State.On).Tone == UiText.Tone.Green
				&& !new[] { UiText.State.Off, UiText.State.Connecting, UiText.State.Reconnecting, UiText.State.Stopping, UiText.State.NoNetwork, UiText.State.On }.Any(x => UiText.Look(x).Tone == UiText.Tone.Red));
			Ok("waiting for the network no longer says «قطع»", !UiText.Look(UiText.State.NoNetwork).Badge.Contains("قطع"));
			Ok("REPRO disconnect keeps exit card/timer until teardown finished (0.11.3 cleared them on click)", UiText.KeepsStats(UiText.State.Stopping) && UiText.KeepsStats(UiText.State.On) && UiText.KeepsStats(UiText.State.OnNoData) && !UiText.KeepsStats(UiText.State.Off) && !UiText.KeepsStats(UiText.State.Connecting));
			// 0.13.0 field fix: «متصل» only after a passed data check (Windows showed «وصل، بدون داده» as connected right after the tunnel came up)
			// 0.13.0 owner decision (2026-12-29, both platforms): «متصل» as soon as the tunnel is up; red «وصل، بدون داده» only after a data check failed
			Ok("owner 2026-12-29: TUN up → green «متصل» at once (data check behind it), not amber «در حال اتصال»", UiText.OnTunUp() == UiText.State.On && UiText.Look(UiText.OnTunUp()).Tone == UiText.Tone.Green && UiText.ShowsConnected(UiText.OnTunUp()));
			Ok("owner: tunnel up shows connected at once, also when kept without a passed data check", UiText.AfterTunnel(true) == UiText.State.On && UiText.ShowsConnected(UiText.AfterTunnel(true)) && UiText.AfterTunnel(false) == UiText.State.On);
			Ok("Verifying is amber «بررسی اتصال», button «قطع», no timer/exit card", UiText.Look(UiText.State.Verifying).Tone == UiText.Tone.Amber && UiText.Look(UiText.State.Verifying).Badge.Contains("بررسی اتصال")
				&& !UiText.Look(UiText.State.Verifying).Badge.Contains("متصل") && UiText.Look(UiText.State.Verifying).Button == "قطع" && !UiText.KeepsStats(UiText.State.Verifying));
			Ok("only On / OnNoData show connected", UiText.ShowsConnected(UiText.State.On) && UiText.ShowsConnected(UiText.State.OnNoData)
				&& !new[] { UiText.State.Off, UiText.State.Connecting, UiText.State.Reconnecting, UiText.State.Stopping, UiText.State.NoNetwork, UiText.State.Verifying }.Any(UiText.ShowsConnected));
			Ok("data loss: red «no data» only after a verified On; unverified stays Verifying", UiText.OnDataLoss(UiText.State.On) == UiText.State.OnNoData && UiText.OnDataLoss(UiText.State.Verifying) == UiText.State.Verifying);
			{
				var lh = new LinkHealth(); lh.Begin(true, TimeSpan.Zero);
				Ok("first passing probe after a kept-without-data start reports ShowOk (Verifying → On)", lh.Probe(true, TimeSpan.FromSeconds(2), true) == LinkHealth.Act.ShowOk);
			}
			{
				var lh = new LinkHealth(); lh.Begin(true, TimeSpan.Zero);
				bool before = lh.ShowNoData;
				lh.Probe(false, TimeSpan.FromSeconds(2), true);
				Ok("owner: kept-without-data tunnel not red before its first check; red right after a failed check", !before && lh.NoData && lh.ShowNoData, $"{before} {lh.ShowNoData}");
				var lp = new LinkHealth(); lp.Begin(true, TimeSpan.Zero); lp.Probe(true, TimeSpan.FromSeconds(2), true);
				Ok("owner: passed first check → never red", !lp.ShowNoData && !lp.NoData);
				var lt = new LinkHealth(); lt.Begin(true, TimeSpan.Zero); lt.Traffic(LinkHealth.AliveBytes * 4, LinkHealth.AliveBytes * 4, 4); lt.Probe(false, TimeSpan.FromSeconds(2), true);
				Ok("owner: failed check while tunnel traffic still flows stays green", !lt.ShowNoData);
				var lv = new LinkHealth(); lv.Begin(false, TimeSpan.Zero);
				for (int i = 1; i <= LinkHealth.NoDataAfterFails; i++) lv.Probe(false, TimeSpan.FromSeconds(2 * i), true);
				Ok("verified tunnel: red after the usual failed checks (unchanged)", lv.NoData && lv.ShowNoData);
			}
			Ok("REPRO hybrid exit card says Google/YouTube go direct; other modes no note", UiText.ExitNote(true) == "گوگل/یوتیوب: مستقیم" && UiText.ExitNote(false) == null);
			Ok("REPRO Nordic cross flags cropped around the cross (Finland looked cut off on the left)", UiText.FlagFocusX("FI") < 0.4f && UiText.FlagFocusX("se") < 0.4f && UiText.FlagFocusX("DE") == 0.5f && UiText.FlagFocusX(null) == 0.5f);
			// Hybrid + WARP از داخل Psiphon + کشور + بخش مستقیم: محتوا 835 پیکسل، ناحیهٔ کاری کاربر 816 (حداکثر پنجره 800)
			Ok("REPRO Hybrid options on the user's 816 px working area: squeeze makes them fit without scrolling", 835 - UiText.Squeeze(835, 800) <= 800 && UiText.Squeeze(700, 800) == 0);
			Ok("squeeze is capped (the power button stays usable; small screens scroll)", UiText.Squeeze(2000, 700) == UiText.MaxSqueeze && UiText.MaxSqueeze <= 60);
			// پنجره 380 پیکسلی در [464..844] روی صفحهٔ 1536: گزارش به چپ باز می‌شود و محتوای اصلی تکان نمی‌خورد
			Ok("REPRO details dock opens to the left inside the working area, main content stays put", UiText.DockLeft(464, 380, 360, 0, 1536) == 104 && UiText.UndockLeft(104, 740, 360, 0, 1536) == 464);
			Ok("details dock never leaves the screen (window at the left edge / right edge)", UiText.DockLeft(10, 380, 360, 0, 1536) == 0 && UiText.DockLeft(1150, 380, 360, 0, 1536) + 740 <= 1536
				&& UiText.DockLeft(0, 380, 360, 0, 600) == 0 && UiText.UndockLeft(1000, 740, 360, 0, 1536) + 380 <= 1536);
		}

		Console.WriteLine("── سیم‌کشی در کد برنامه ──");
		{
			string root = FindRoot();
			string eng = File.ReadAllText(Path.Combine(root, "src/app/Rah/Engines.cs")), sb = File.ReadAllText(Path.Combine(root, "src/app/Rah/SingBoxConfig.cs")), mf = File.ReadAllText(Path.Combine(root, "src/app/Rah/MainForm.cs"));
			Ok("sing-box gets the rotating TUN name", eng.Contains("TunTeardown.PickName(OurAdapterNames(), lastTunName)") && sb.Contains("\"interface_name\": \"{{tunName}}\""));
			Ok("disconnect stops sing-box and the engine in parallel, light cleanup unless something is left", eng.Contains("jobs.Add(Task.Run(() => { if (!sb.StopGracefully(TunTeardown.StopWaitMs)) forced = true; }));") && eng.Contains("NetFix.AfterStop(log, sw, probe: repair, forced: forced);"));
			{
				int iT = mf.IndexOf("await TeardownAsync(quiet: true, keepState: true, keepBlocker: underBlocker);"), iR = mf.IndexOf("TunTeardown.WaitReadyAsync(NetFix.Ready"), iC = mf.IndexOf("if (await ConnectOnce(true, ct, underBlocker: underBlocker)) return;");
				Ok("REPRO auto-reconnect waits for system DNS between teardown and the new race", iT > 0 && iR > iT && iC > iR, $"{iT} {iR} {iC}");
				Ok("forced stop runs the DNS/route cleanup", eng.Contains("if (step == TunTeardown.Step.DnsCleanup)") && eng.Contains("CleanupDns();"));
			}
			{
				// 2026-12-29: Windows firewall rule for the system-stack TUN (CI 0/6 for 25 s after every TUN up, engine-kill gate 18–26 s)
				string exe = @"C:\Program Files\RahVPN\engines\sing-box.exe";
				string add = SingBoxFirewall.AddArgs(exe);
				Ok("REPRO firewall rule: inbound allow for our sing-box.exe on every profile", add.Contains("dir=in") && add.Contains("action=allow") && add.Contains("profile=any")
					&& add.Contains("program=\"" + exe + "\"") && add.Contains("name=\"" + SingBoxFirewall.RuleName + "\""));
				Ok("firewall rule needed when missing / for another path; not when present for this exe",
					SingBoxFirewall.Needed("No rules match the specified criteria.", exe) && SingBoxFirewall.Needed("", exe) && SingBoxFirewall.Needed("Rule Name: Other app\r\nProgram: " + exe, exe)
					&& SingBoxFirewall.Needed("Rule Name: " + SingBoxFirewall.RuleName + "\r\nProgram: D:\\old\\sing-box.exe", exe)
					&& !SingBoxFirewall.Needed("Rule Name: " + SingBoxFirewall.RuleName + "\r\nProgram: " + exe.ToLowerInvariant(), exe));
				Ok("wiring: firewall checked before sing-box starts", eng.Replace("\r", "").Contains("NetFix.EnsureSingBoxFirewall(log);\n\t\tProc sb;\n\t\tlock (tunGate) // spawn fence: dead/ct checked and singBox assigned atomically vs Dispose/StopTun\n\t\t{\n\t\t\tif (dead) throw new OperationCanceledException(\"tunnel disposed\");\n\t\t\tct.ThrowIfCancellationRequested();\n\t\t\tsb = singBox = new Proc(Paths.Engine(\"sing-box.exe\")")); // P0 fence between the check and the spawn; still checked first, adjacency pinned
				Ok("wiring: rule re-created and verified", eng.Contains("Run(\"netsh\", SingBoxFirewall.DeleteArgs, 5000);") && eng.Contains("Run(\"netsh\", SingBoxFirewall.AddArgs(exe), 5000);") && eng.Contains("if (fwChecked) return; fwChecked = true;"));
			}
			Ok("ARP cache of the physical adapter only cleared by the manual repair", eng.Contains("if (full) Run(\"netsh\", \"interface ip delete arpcache\");"));
			Ok("wiring: connect → UiText.AfterTunnel, data loss → UiText.OnDataLoss, orbit → UiText.ShowsConnected",
				mf.Contains("SetState(UiText.AfterTunnel(t0.StartedNoData),") && mf.Contains("if (health.ShowNoData && badge.Text != NoDataBadge && UiText.OnDataLoss(shownState) == State.OnNoData) SetState(State.OnNoData,")
				&& mf.Contains("bool on = UiText.ShowsConnected(st);") && !mf.Contains("if (t0.StartedNoData) SetState(State.OnNoData"));
			Ok("wiring: TunGate.OnTunUp (TunReady) → UiText.OnTunUp", mf.Contains("t0.TunReady = c => UiPost(() => { tunReadyAt = healthClock.Elapsed; tunReadyGen = connGen + 1; if (tunnel != t0 || token.IsCancellationRequested) return; SetState(UiText.OnTunUp(),"));
			Ok("watchdog uses LinkHealth and the red «no data» state", mf.Contains("health.Probe(okData") && mf.Contains("State.OnNoData") && mf.Contains("PowerOrb.Look.Warn"));
			Ok("tunnel bytes reach LinkHealth and the speed meter uses SpeedMeter (with backlog; wire bytes count as tunnel traffic)", mf.Contains("health.Traffic(Math.Max(tRx, dRx), Math.Max(tTx, dTx), secs);") && mf.Contains("meter.Next(tRx, tTx,") && mf.IndexOf("meter.Next(tRx, tTx,") < mf.IndexOf("health.Traffic(Math.Max(tRx, dRx)") && mf.Contains("meter.Reset();") && mf.Contains("Tunnel.PassesDataAsync(health.ProbeTimeoutMs)"));
			Ok("status pill and button from UiText.Look; stats kept per UiText.KeepsStats; hybrid exit note set on connect",
				mf.Contains("var look = UiText.Look(st);") && mf.Contains("if (!UiText.KeepsStats(st)) ResetStats();") && mf.Contains("stExit.Note = UiText.ExitNote(a.Hybrid);") && !mf.Contains("\"● قطع\""));
			Ok("layout: squeeze via UiText.Squeeze; details dock via UiText.DockLeft (no separate log window)", mf.Contains("UiText.Squeeze(Arrange(0, false) + FooterH, avail)") && mf.Contains("UiText.DockLeft(Left, Width, LogW") && !mf.Contains("logWin"));
			Ok("subtitle goes through UiText.Isolate; connecting text from UiText.Connecting", mf.Contains("info.Text = UiText.Isolate(sub);") && mf.Contains("UiText.Connecting(over ?? (Mode)Math.Max(0, mode.SelectedIndex))") && !mf.Contains("State.Connecting, \"همهٔ روش‌ها هم‌زمان امتحان می‌شوند…\""));
			{
				int iTd = mf.IndexOf("async Task TeardownAsync("), iRun = mf.IndexOf("t.Teardown(", iTd);
				// batch 3 (owner rule, Android d368676): chips / options are never locked — not while disconnecting either (0.11.6 locked them here);
				// the busy / stopping flags still serialise the flows (Exclusive), and the unlock in finally is gone with the lock
				string td = iTd > 0 && iRun > iTd ? mf.Substring(iTd, iRun - iTd) : "";
				Ok("disconnect: busy + stopping set before the teardown runs; chips / options stay usable (no lock, owner rule batch 3)",
					td.Contains("busy = true; stopping = true;") && !td.Contains("Enabled = false") && !td.Contains("SetOptsEnabled(") && !mf.Contains("SetOptsEnabled(false)"));
			}
			Ok("ping: engine methods and Hybrid measured over HTTPS, watchdog does not wait for it", mf.Contains("Latency.MeasureAsync(gen, url: PingUrl())") && mf.Contains("Latency.UrlFor(tunnel?.Active?.Outline == true, tunnel?.Active?.Hybrid == true)") && !mf.Contains("int ms = await Latency.MeasureAsync(gen);"));
			Ok("hybrid: WARP engines that exit while warming are started again (0.11.5: only after «connected»)", eng.Contains("if (Hybrid) foreach (var wn in RespawnDeadWarps())"));
			Ok("IPv6 detection ignores every RahVPN adapter (RahVPN2 too)", eng.Contains("!NetWatch.IsOurs(n)) ") || eng.Contains("&& !NetWatch.IsOurs(n))"));
		}

		Console.WriteLine("── 0.13.0-test2: LinkHealth soak (1000 probes) — bounded automatic actions ──");
		{
			// 1) flaky link: 20 % of probes fail at random (seeded), no tunnel traffic → never a restart / fresh race
			var rnd = new Random(1213); var h = new LinkHealth(); double t = 0; int acts = 0, shows = 0;
			for (int i = 0; i < 1000; i++)
			{
				bool ok = rnd.NextDouble() >= 0.2;
				var a = h.Probe(ok, S(t), true, S(Math.Max(0, t - 3)));
				if (a == LinkHealth.Act.RestartEngine) { acts++; h.Budget.TryTake(S(t), out _); }
				if (a == LinkHealth.Act.Reconnect) { acts++; h.Begin(true, S(t)); }
				if (a == LinkHealth.Act.ShowNoData) shows++;
				t += h.NextDelayMs / 1000.0 + h.ProbeTimeoutMs / 1000.0 * (ok ? 0.1 : 1);
			}
			Ok("REPRO 0.13.0-test2 soak: 1000 probes, 20 % random failures → 0 engine restarts / fresh races (was: a restart on every 2 failures ≥ 6 s apart)", acts == 0, $"actions {acts}, «no data» flips {shows}, {t / 60:0} min");
			// 2) dead tunnel for 1000 probes: actions per rolling 5 min never above the one shared cap
			var d = new LinkHealth(); t = 0; var at = new List<double>();
			for (int i = 0; i < 1000; i++)
			{
				var a = d.Probe(false, S(t), true);
				if (a == LinkHealth.Act.RestartEngine) { if (d.Budget.TryTake(S(t), out _)) at.Add(t); }
				if (a == LinkHealth.Act.Reconnect) { at.Add(t); d.Begin(true, S(t)); }
				t += 1.5;
			}
			int worst = at.Select(x => at.Count(y => y >= x && y < x + RecoveryBudget.WindowSec)).DefaultIfEmpty(0).Max();
			double perMin = at.Count / (t / 60);
			Ok("REPRO 0.13.0-test2 soak: dead tunnel, 1000 probes → bounded actions (≤4 per 5 min incl. one over-budget), never silent, ≤1 per minute average", at.Count > 0 && worst <= RecoveryBudget.Max + 1 && perMin <= 1, $"{at.Count} actions in {t / 60:0} min, worst 5-min window {worst}, {perMin:0.00}/min");
			// 3) traffic still flowing while probes fail (busy link): never an action
			var b = new LinkHealth(); int ba = 0; t = 0;
			for (int i = 0; i < 1000; i++) { b.Traffic(300_000, 300_000, 1.0); var a = b.Probe(false, S(t), true); if (a == LinkHealth.Act.RestartEngine || a == LinkHealth.Act.Reconnect) ba++; t += 1.5; }
			// field1 stability: TUN traffic includes Iran-direct, so it must not suppress the watchdog for ever;
			// actions fire once the override budget is spent, still bounded by the shared cap (≤1/min average)
			Ok("REPRO field1 soak: constant TUN traffic + failing probes → bounded automatic actions, never suppressed for ever", ba > 0 && ba <= 25, ba.ToString());
			// 4) network down half the time: nothing while down, the clock restarts at each return
			var n = new LinkHealth(); int na = 0; t = 0;
			for (int i = 0; i < 1000; i++) { bool up = (i / 10) % 2 == 0; if (!up) n.NetChanged(false); var a = n.Probe(false, S(t), up); if (a == LinkHealth.Act.RestartEngine || a == LinkHealth.Act.Reconnect) na++; t += 1.5; }
			Ok("soak: network flapping every 15 s → bounded action, never starved for ever", na > 0 && na <= 10, na.ToString());
		}

		Console.WriteLine(fail == 0 ? "STABILITY TEST OK" : $"STABILITY TEST FAILED ({fail})");
		return fail == 0 ? 0 : 1;
	}
} }
