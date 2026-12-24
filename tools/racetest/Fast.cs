// 0.12.2 «اتصال سریع بدون اسکن به پشتیبان گرم» (owner request 2026-12-24 16:01): checks of WarmPlan / FastReconnect (src/app/Rah/FastReconnect.cs)
// and of their wiring in MainForm.cs / Engines.cs. Each check must fail without the part it covers (tools/racemutants.ps1, «fast-*»).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Rah { static partial class FastChecks {
	internal static void Run(Action<string, bool, string> Ok, Func<string, string, string> ReadSrc)
	{
		var T = WarmPlan.Trigger.EngineDown;
		string Names(List<WarmPlan.Item> l) => string.Join(",", l.Select(i => i.Kind + ":" + i.Name + (i.Kind == WarmPlan.Kind.Rotate ? "#" + i.Rotation : "")));
		var ups = new List<(string, bool, object)> { ("wg-a", true, "A"), ("masque-b", true, "B") };

		// ── order of the warm backups ──
		var o1 = WarmPlan.Order(T, "bpb", false, 3, ups, "net1", "net1");
		Ok("fast order: alive runner-ups first (no start needed), then the xray's warm configs 1..3, the same engine last", Names(o1) == "RunnerUp:wg-a,RunnerUp:masque-b,Rotate:bpb#1,Rotate:bpb#2,Rotate:bpb#3,SameEngine:bpb", Names(o1));
		Ok("fast order: a runner-up keeps its tag (the engine to use)", o1[0].Tag as string == "A" && o1[1].Tag as string == "B", "");
		var o2 = WarmPlan.Order(T, "wg", false, 0, new List<(string, bool, object)> { ("wg-a", false, "A"), ("masque-b", true, "B") }, "net1", "net1");
		Ok("fast order: a runner-up whose engine died is not warm (skipped, no cold start)", Names(o2) == "RunnerUp:masque-b,SameEngine:wg", Names(o2));
		var o3 = WarmPlan.Order(T, "bpb", false, 2, ups, "net1", "net2");
		Ok("fast order: runner-ups only on the network they were raced on (Wi-Fi changed → only the configs)", Names(o3) == "Rotate:bpb#1,Rotate:bpb#2,SameEngine:bpb", Names(o3));
		var o3b = WarmPlan.Order(T, "bpb", false, 0, ups, null, null);
		Ok("fast order: unknown network → no runner-up", Names(o3b) == "", Names(o3b));
		var o4 = WarmPlan.Order(T, "psiphon", true, 0, ups, "net1", "net1");
		Ok("fast order: Psiphon active → nothing (Psiphon behaviour unchanged)", o4.Count == 0, Names(o4));
		var o5 = WarmPlan.Order(WarmPlan.Trigger.SingBoxDown, "wg", false, 0, ups, "net1", "net1");
		Ok("fast order: sing-box exit → the same (healthy) engine first, then the warm runner-ups", Names(o5) == "SameEngine:wg,RunnerUp:wg-a,RunnerUp:masque-b", Names(o5));
		var o6 = WarmPlan.Order(WarmPlan.Trigger.NoData, "wg", false, 1, ups, "net1", "net1");
		Ok("fast order: no-data reconnect → the failed engine is not tried again", Names(o6) == "RunnerUp:wg-a,RunnerUp:masque-b,Rotate:wg#1", Names(o6));
		var o7 = WarmPlan.Order(T, "wg", false, 0, new List<(string, bool, object)>(), "net1", "net1");
		Ok("fast: no warm backup → old path unchanged (not even the same engine is listed)", o7.Count == 0 && !WarmPlan.UseFast(o7) && !WarmPlan.UseFast(new List<WarmPlan.Item> { new WarmPlan.Item { Kind = WarmPlan.Kind.SameEngine, Name = "wg" } }) && WarmPlan.UseFast(o1), Names(o7));
		var o8 = WarmPlan.Order(T, "wg", false, 9, Enumerable.Range(0, 5).Select(i => ("r" + i, true, (object)i)).ToList(), "n", "n");
		Ok("fast order: at most MaxRunnerUps runner-ups and MaxRotations configs", o8.Count(i => i.Kind == WarmPlan.Kind.RunnerUp) == WarmPlan.MaxRunnerUps && o8.Count(i => i.Kind == WarmPlan.Kind.Rotate) == WarmPlan.MaxRotations && WarmPlan.MaxRunnerUps == 2 && WarmPlan.MaxRotations == 3, Names(o8));
		var o9 = WarmPlan.Order(T, "wg", false, 0, new List<(string, bool, object)> { ("wg", true, "self"), ("x", true, "X") }, "n", "n");
		Ok("fast order: the active method is never its own backup", Names(o9) == "RunnerUp:x,SameEngine:wg", Names(o9));

		// ── user's choice ──
		Ok("fast choice: a chosen (single) BPB config has no other config to rotate to", WarmPlan.Rotations(8, true) == 0, WarmPlan.Rotations(8, true).ToString());
		Ok("fast choice: rotations = ranked configs after the best, at most 3", WarmPlan.Rotations(1, false) == 0 && WarmPlan.Rotations(3, false) == 2 && WarmPlan.Rotations(10, false) == 3 && WarmPlan.Rotations(0, false) == 0,
			$"{WarmPlan.Rotations(1, false)} {WarmPlan.Rotations(3, false)} {WarmPlan.Rotations(10, false)}");
		Ok("fast choice: backups only while the choice that raced them is still the user's choice", WarmPlan.Usable("1|wg", "1|wg") && !WarmPlan.Usable("1|wg", "1|masque") && !WarmPlan.Usable(null, null) && !WarmPlan.Usable(null, "x"), "");
		var kept = WarmPlan.KeepWarm(new[] { "psi", "hyb", "wg1", "wg2", "wg3" }, x => x == "psi", x => x == "hyb");
		Ok("fast keep: runner-ups kept warm = not Psiphon, not combined, at most 2, race order", string.Join(",", kept) == "wg1,wg2", string.Join(",", kept));
		Ok("fast keep: nothing to keep → empty", WarmPlan.KeepWarm<string>(null, x => false, x => false).Count == 0, "");

		// ── time bounds ──
		Ok("fast time: one step never past the chain's cap", WarmPlan.StepMs(5000, 0) == 5000 && WarmPlan.StepMs(5000, WarmPlan.TotalMs - 2000) == 2000 && WarmPlan.StepMs(5000, WarmPlan.TotalMs + 50) == 0,
			$"{WarmPlan.StepMs(5000, WarmPlan.TotalMs - 2000)}");
		Ok("fast time: short bounds (SOCKS ≤ 8 s, TUN ≤ 12 s, whole chain ≤ 30 s)", WarmPlan.SocksMs <= 5000 && WarmPlan.SocksAfterRestartMs <= 8000 && WarmPlan.TunMs <= 12000 && WarmPlan.TotalMs <= 30000 && WarmPlan.TotalMs >= 20000, "");
		Ok("fast: error code E152 (next free Windows code)", WarmPlan.AllFailed == "E152", WarmPlan.AllFailed);

		// ── the chain ──
		List<string> ev = null; long now = 0;
		FastReconnect Mk(Func<WarmPlan.Item, bool> socks, Func<WarmPlan.Item, bool> tun, Func<WarmPlan.Item, int> cost = null, Func<WarmPlan.Item, bool> restarted = null)
		{
			ev = new List<string>(); now = 0;
			return new FastReconnect
			{
				StopTun = () => { ev.Add("stop-tun"); return Task.CompletedTask; },
				NetReady = c => { ev.Add("net-ready"); return Task.CompletedTask; },
				Prepare = (it, c) => { ev.Add("prep " + it.Name); return Task.FromResult(restarted?.Invoke(it) ?? false); },
				VerifySocks = (it, ms, c) => { ev.Add($"socks {it.Name} {ms}"); now += cost?.Invoke(it) ?? 100; return Task.FromResult(socks(it)); },
				StartTun = (it, c) => { ev.Add("start-tun " + it.Name); return Task.CompletedTask; },
				VerifyTun = (it, ms, c) => { ev.Add($"tun {it.Name} {ms}"); now += 100; return Task.FromResult(tun(it)); },
				Reject = it => ev.Add("reject " + it.Name),
				Log = m => ev.Add("log " + m),
				Now = () => now,
			};
		}
		var items = WarmPlan.Order(T, "act", false, 1, new List<(string, bool, object)> { ("r1", true, null), ("r2", true, null) }, "n", "n");
		string Ev() => string.Join(" > ", ev.Where(e => !e.StartsWith("log ")));
		var f1 = Mk(it => it.Name != "r1", it => true);
		var r1 = f1.RunAsync(T, items, CancellationToken.None).Result;
		Ok("fast chain: TUN down first, network gate before any backup, a backup whose SOCKS fails never gets the TUN, next one wins",
			r1 == FastReconnect.Outcome.Switched && f1.Winner == items[1] && ev[0] == "stop-tun" && ev.IndexOf("net-ready") > 0 && ev.IndexOf("net-ready") < ev.IndexOf("prep r1")
			&& !ev.Contains("start-tun r1") && ev.Contains("reject r1") && ev.IndexOf("start-tun r2") > ev.IndexOf("socks r2 " + WarmPlan.SocksMs) && ev.IndexOf("tun r2 " + WarmPlan.TunMs) > ev.IndexOf("start-tun r2")
			&& !ev.Contains("prep act") && !f1.TunDown, Ev());
		Ok("fast chain log: Persian lines with timings («وصل شد» / «رد شد (علت)»)", ev.Any(e => e.StartsWith("log ") && e.Contains("اتصال سریع به پشتیبان گرم 1/") && e.Contains("رد شد (از داخل SOCKS") && e.Contains("ثانیه)"))
			&& ev.Any(e => e.StartsWith("log ") && e.Contains("اتصال سریع به پشتیبان گرم 2/") && e.Contains("وصل شد ✓")) && ev.Any(e => e.StartsWith("log ترمیم با اتصال سریع بدون اسکن")), string.Join(" | ", ev.Where(e => e.StartsWith("log "))));
		var f2 = Mk(it => true, it => it.Name == "act" && it.Kind == WarmPlan.Kind.SameEngine);
		var r2 = f2.RunAsync(T, items, CancellationToken.None).Result;
		Ok("fast chain: in-tunnel check fails → TUN down again before the next backup; the same engine last",
			r2 == FastReconnect.Outcome.Switched && f2.Winner.Kind == WarmPlan.Kind.SameEngine && ev.IndexOf("stop-tun", ev.IndexOf("tun r1 " + WarmPlan.TunMs)) > 0
			&& ev.IndexOf("stop-tun", ev.IndexOf("tun r1 " + WarmPlan.TunMs)) < ev.IndexOf("prep r2") && ev.Contains("reject r1") && ev.Contains("reject r2"), Ev());
		var f3 = Mk(it => false, it => true);
		var r3 = f3.RunAsync(T, items, CancellationToken.None).Result;
		Ok("fast chain: every backup fails → AllFailed, TUN down, E152 «همهٔ پشتیبان‌ها رد شدند … اسکن کامل»",
			r3 == FastReconnect.Outcome.AllFailed && f3.TunDown && !ev.Any(e => e.StartsWith("start-tun")) && ev.Count(e => e.StartsWith("reject")) == items.Count
			&& ev.Any(e => e.StartsWith("log [E152] همهٔ پشتیبان‌ها رد شدند") && e.Contains("اسکن کامل")), Ev());
		var f4 = Mk(it => false, it => true, it => 12_000);
		var r4 = f4.RunAsync(T, items, CancellationToken.None).Result;
		Ok("fast chain: the whole chain is capped (slow backups → the rest are not tried, full scan)", r4 == FastReconnect.Outcome.AllFailed && ev.Count(e => e.StartsWith("prep ")) == 3
			&& ev.Contains("socks act " + WarmPlan.SocksMs) && ev.Contains("prep act") && ev.Any(e => e.Contains("[E152]") && e.Contains("سقف")), Ev());
		var f4b = Mk(it => false, it => true, it => 16_000);
		var r4b = f4b.RunAsync(T, items, CancellationToken.None).Result;
		Ok("fast chain: past the cap no further backup starts (E152 with «سقف»)", r4b == FastReconnect.Outcome.AllFailed && ev.Count(e => e.StartsWith("prep ")) == 2 && ev.Any(e => e.Contains("[E152]") && e.Contains("سقف")), Ev());
		// restarted engine gets the longer SOCKS window; never past the cap
		var f5 = Mk(it => it.Kind == WarmPlan.Kind.Rotate, it => true, null, it => it.Kind == WarmPlan.Kind.Rotate);
		f5.RunAsync(T, items, CancellationToken.None).Wait();
		Ok("fast chain: a restarted engine (rotated xray) gets SocksAfterRestartMs", ev.Contains("socks act " + WarmPlan.SocksAfterRestartMs) && ev.Contains("socks r1 " + WarmPlan.SocksMs), Ev());
		// the network gate: waiting for the network does not eat the chain's cap (no backup wasted while the network is down)
		var f6 = Mk(it => it.Name == "r1", it => true);
		f6.NetReady = c => { ev.Add("net-ready"); now += 120_000; return Task.CompletedTask; };
		var r6 = f6.RunAsync(T, items, CancellationToken.None).Result;
		Ok("fast chain: the clock starts when the network is ready (2 min without network → backups still tried with their full time)", r6 == FastReconnect.Outcome.Switched && f6.Winner.Name == "r1" && ev.Contains("socks r1 " + WarmPlan.SocksMs), Ev());
		// a prepare that throws (dead runner-up) is a rejected backup, not the end of the chain
		var f7 = Mk(it => true, it => true);
		f7.Prepare = (it, c) => { ev.Add("prep " + it.Name); if (it.Name == "r1") throw new InvalidOperationException("موتور پشتیبان بسته شده بود"); return Task.FromResult(false); };
		var r7 = f7.RunAsync(T, items, CancellationToken.None).Result;
		Ok("fast chain: a backup that cannot start is rejected (reason logged), the next one is tried", r7 == FastReconnect.Outcome.Switched && f7.Winner.Name == "r2" && ev.Contains("reject r1") && !ev.Contains("socks r1 " + WarmPlan.SocksMs)
			&& ev.Any(e => e.Contains("رد شد (موتور پشتیبان بسته شده بود")), Ev());
		// a TUN start that throws: the TUN is brought down again
		var f8 = Mk(it => true, it => true);
		f8.StartTun = (it, c) => { ev.Add("start-tun " + it.Name); if (it.Name == "r1") throw new Exception("sing-box"); return Task.CompletedTask; };
		var r8 = f8.RunAsync(T, items, CancellationToken.None).Result;
		Ok("fast chain: a TUN start error brings the TUN down before the next backup", r8 == FastReconnect.Outcome.Switched && f8.Winner.Name == "r2" && ev.IndexOf("stop-tun", ev.IndexOf("start-tun r1")) > 0 && ev.IndexOf("stop-tun", ev.IndexOf("start-tun r1")) < ev.IndexOf("prep r2"), Ev());
		// teardown cancels the chain
		var cc = new CancellationTokenSource(); var f9 = Mk(it => true, it => true);
		f9.VerifySocks = (it, ms, c) => { ev.Add("socks " + it.Name); cc.Cancel(); throw new OperationCanceledException(c); };
		bool threw = false; try { f9.RunAsync(T, items, cc.Token).Wait(); } catch (AggregateException ae) when (ae.InnerException is OperationCanceledException) { threw = true; }
		Ok("fast chain: cancelled by the teardown (no further backup, the warm one is not thrown away)", threw && ev.Count(e => e.StartsWith("prep ")) == 1 && !ev.Contains("reject r1"), Ev());

		// ── wiring ──
		string root = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory));
		while (root != null && !System.IO.File.Exists(System.IO.Path.Combine(root, "src/app/Rah/Engines.cs"))) root = System.IO.Path.GetDirectoryName(root);
		string mf = ReadSrc(root, "src/app/Rah/MainForm.cs").Replace("\r", ""), en = ReadSrc(root, "src/app/Rah/Engines.cs").Replace("\r", ""), er = ReadSrc(root, "src/app/Rah/Errors.cs").Replace("\r", "");
		int rec = mf.IndexOf("async Task RecoverEngine(string why)"), recFast = mf.IndexOf("var fast = await FastAsync(WarmPlan.Trigger.EngineDown, why);", Math.Max(0, rec)), recOld = mf.IndexOf("var rec = new EngineRecovery", Math.Max(0, rec));
		Ok("fast wiring: engine death / stall → warm backups before the old engine recovery", rec > 0 && recFast > rec && recOld > recFast
			&& mf.Contains("if (fast == Fast.Switched || fast == Fast.Gone) return;\n		if (fast == Fast.Failed) { await FastFailed(why); return; }"), "");
		Ok("fast wiring: no-data / route-cut reconnect and sing-box exit → warm backups first, then the full scan",
			mf.Contains("_ = FastOrRace(WarmPlan.Trigger.NoData, cut ?") && mf.Contains("_ = FastOrRace(WarmPlan.Trigger.SingBoxDown, \"sing-box بسته شد\");")
			&& !mf.Contains("_ = AutoReconnect(cut ?") && !mf.Contains("_ = AutoReconnect(\"sing-box بسته شد\")") && mf.Contains("if (f == Fast.Failed) watch.Stop();\n		await AutoReconnect(why);"), "");
		Ok("fast wiring: all failed → full scan (auto-reconnect cap) or a clean disconnect with E152", mf.Contains("_ = AutoReconnect(\"پشتیبان‌های گرم رد شدند\");") && mf.Contains("await ConnectionDropped(Err.WarmFailed,"), "");
		Ok("fast wiring: the user's choice is checked (snapshot at connect, compared at the drop)", mf.Contains("connChoice = ChoiceKey((Mode)mi);") && mf.Contains("if (!WarmPlan.Usable(connChoice, ChoiceKey((Mode)Math.Max(0, mode.SelectedIndex))))")
			&& mf.Contains("bpb={BpbPro.LoadChosen(BpbPanel.Dir(Paths.Root))}") && mf.Contains("if (!WarmPlan.UseFast(items)) return Fast.NotUsed;"), "");
		Ok("fast wiring: network gate (link, then DHCP/DNS via TunTeardown.WaitReadyAsync + NetFix.Ready) before any backup", mf.Contains("NetReady = c => OnUi(() => FastNetReadyAsync(waitMs, c)),")
			&& mf.Contains("while (NetWatch.Down) { ct.ThrowIfCancellationRequested(); await NetWatch.WaitChangeAsync(15000, ct); NetWatch.Evaluate(false); }")
			&& mf.Contains("if (await TunTeardown.WaitReadyAsync(NetFix.Ready, TunTeardown.ReadyBeforeRaceMs, TunTeardown.ReadyGapMs, ct)) return;"), "");
		Ok("fast wiring: shares the recovery guard and cap (recovering, recCts, RecoveryBudget)", mf.Contains("if (!recBudget.TryTake(healthClock.Elapsed, out int waitMs))") && mf.Contains("var job = fr.RunAsync(trig, items, cts.Token); recTask = job;"), "");
		Ok("fast wiring: a runner-up becomes the active method only after its in-tunnel check", mf.Contains("var a = t.CommitWarm(fr.Winner);") && en.Contains("lock (warmLock) Warm.Remove(c);\n		active = c;"), "");
		Ok("fast wiring: runner-ups of the race stay warm (KeepWarm, not Psiphon / combined) tied to the network, closed with the connection",
			en.Contains("var warm = active != null ? WarmPlan.KeepWarm(unused, x => x.Psiphon, x => x.Hybrid) : new List<Candidate>();") && en.Contains("WarmUplink = NetWatch.UplinkId; }")
			&& en.Contains("unused = unused.Except(warm).ToList();") && en.Contains("if (warm.Count > 0) jobs.Add(Task.Run(() => Cleanup.DisposeAll(warm, 12000)));"), "");
		Ok("fast wiring: free / BPB xray remember their ranked configs; a chosen BPB config is marked (no rotation)",
			en.Contains("SetWarm(o.Ranked, cfg, false);") && en.Contains("SetWarm(use, cfg, chosen != null);") && en.Contains("if (k < 0 || k >= x.warmLinks.Count || (k > 0 && x.warmChosen)) return false;"), "");
		Ok("fast wiring: WarmItems passes engine liveness and the current network", en.Contains("ups = Warm.Select(c => (c.Name, c.EngineAlive, (object)c)).ToList();") && en.Contains("return WarmPlan.Order(t, a.Name, a.Psiphon, a.WarmRotations, ups, wu, NetWatch.UplinkId);"), "");
		Ok("fast wiring: a dead runner-up is rejected, not cold-started", en.Contains("if (!((Candidate)it.Tag).EngineAlive) throw new InvalidOperationException(\"موتور پشتیبان بسته شده بود\");"), "");
		Ok("fast wiring: E152 has a Persian title", er.Contains("WarmFailed        = WarmPlan.AllFailed,") && er.Contains("[WarmFailed] = \"اتصال سریع به پشتیبان گرم ناموفق\","), "");
	}
} }
