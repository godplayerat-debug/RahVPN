using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.12.2 «اتصال سریع بدون اسکن» (owner request 2026-12-24 16:01): when an established connection drops (engine / sing-box gone) or stops
/// carrying data (watchdog stall), the app no longer starts a new full scan / race first. It switches at once to the warm backups that the
/// last race already prepared, in this order (<see cref="Order"/>):
///   1) runner-up methods of the last race on the SAME network whose engines are still running (kept after the connect: <see cref="KeepWarm"/>;
///      already connected, so they need no start at all; a runner-up whose engine died is not warm any more and is skipped),
///   2) «پشتیبان گرم» of the same xray («کانفیگ رایگان»: the ranked configs after the best — the «+3 پشتیبان گرم» of the pick); the
///      engine restarts with the next config as its best (rotation k drops the first k configs; the balancer keeps the ones after it),
///   3) the same engine again on its last good endpoint (no scan) — last, except after a sing-box exit (the engine itself was fine → first).
/// Each backup: its own SOCKS must carry data (hedged, <see cref="SocksMs"/>), then the TUN comes up for it and data must pass through it
/// (<see cref="TunMs"/>); a failure brings the TUN down again (normal internet) before the next one. The whole chain is capped at
/// <see cref="TotalMs"/> counted from when the network is ready; past the cap or when every backup failed → E152 and the normal full scan.
/// Rules: the TUN comes down first (stability rule: never a TUN without a working engine); while the network itself is down (Wi-Fi off / no
/// internet) no backup is tried — the chain waits for the network (NetReady) and only then starts its clock; a backup is used only when it
/// is consistent with the user's choice (<see cref="Usable"/>: the choice that raced them is still the choice now; a single user-chosen config
/// has no other config to rotate to; Psiphon methods are never kept warm, so Psiphon's behaviour is unchanged).
/// Pure ordering logic (steps injected), tested in tools/racetest; wired into MainForm (RecoverEngine / NoDataReconnect / sing-box exit).
/// </summary>
internal static class WarmPlan
{
	/// <summary>E152 (Windows; E134–E139 and E146–E148 were taken): every warm backup failed → full scan.</summary>
	internal const string AllFailed = "E152";
	/// <summary>Hedged SOCKS check of one backup (a restarted engine gets <see cref="SocksAfterRestartMs"/>).</summary>
	internal const int SocksMs = 5000, SocksAfterRestartMs = 8000;
	/// <summary>In-tunnel data check of one backup (capped below the connect's 12–20 s window: these backups were verified minutes ago).</summary>
	internal const int TunMs = 12000;
	/// <summary>Whole chain, from «network ready» to the last backup's verdict.</summary>
	internal const int TotalMs = 30000;
	/// <summary>Runner-up methods kept running after a connect, and xray rotations tried (= FreeConfig.Backups).</summary>
	internal const int MaxRunnerUps = 2, MaxRotations = 3;

	internal enum Kind { Rotate, RunnerUp, SameEngine }
	/// <summary>What ended the connection: engine death / data stall (RecoverEngine), the 28 s no-data or route-cut reconnect, or a sing-box exit.</summary>
	internal enum Trigger { EngineDown, NoData, SingBoxDown }

	internal sealed class Item
	{
		internal Kind Kind; internal string Name; internal int Rotation; internal object Tag;
		public override string ToString() => Kind == Kind.Rotate ? $"{Name} (کانفیگ پشتیبان {Rotation})" : Kind == Kind.SameEngine ? $"{Name} (همان موتور، آخرین نشانی سالم)" : Name;
	}

	/// <summary>
	/// Runner-ups of the race that stay running as warm backups after the connect: not Psiphon (Psiphon unchanged), not combined
	/// («حالت ترکیبی» keeps its own warm WARP engines), at most <see cref="MaxRunnerUps"/>, in race order.
	/// </summary>
	internal static List<T> KeepWarm<T>(IEnumerable<T> unused, Func<T, bool> psiphon, Func<T, bool> hybrid)
		=> (unused ?? Enumerable.Empty<T>()).Where(c => c != null && !psiphon(c) && !hybrid(c)).Take(MaxRunnerUps).ToList();

	/// <summary>Number of config rotations of the active xray: the ranked configs after the best, none for a single (user-chosen) config.</summary>
	internal static int Rotations(int rankedConfigs, bool chosenSingle) => chosenSingle || rankedConfigs <= 1 ? 0 : Math.Min(MaxRotations, rankedConfigs - 1);

	/// <summary>The choice that raced the backups is still the user's choice (else nothing warm is used; the full scan follows the new choice).</summary>
	internal static bool Usable(string choiceAtConnect, string choiceNow) => choiceAtConnect != null && choiceAtConnect == choiceNow;

	/// <summary>
	/// Backups in the order they are tried. Runner-ups only on the network they were raced on (uplink ids equal) and only while their engine
	/// runs (a dead one is not warm: restarting it would be a cold start); they come first (no start needed). The same engine is last,
	/// except after a sing-box exit (first: that engine never failed); after the no-data reconnect it is not tried at all (it just failed
	/// its own repair or its route is cut).
	/// </summary>
	internal static List<Item> Order(Trigger t, string activeName, bool activePsiphon, int rotations, IEnumerable<(string Name, bool Alive, object Tag)> runnerUps,
		string warmUplink, string uplinkNow)
	{
		var r = new List<Item>();
		if (activeName == null || activePsiphon) return r; // Psiphon unchanged: its own recovery path, no fast switch
		if (warmUplink != null && warmUplink == uplinkNow)
			foreach (var (n, alive, tag) in (runnerUps ?? Enumerable.Empty<(string, bool, object)>()).Take(MaxRunnerUps))
				if (n != null && alive && n != activeName) r.Add(new Item { Kind = Kind.RunnerUp, Name = n, Tag = tag });
		for (int k = 1; k <= Math.Min(rotations, MaxRotations); k++) r.Add(new Item { Kind = Kind.Rotate, Name = activeName, Rotation = k });
		if (r.Count == 0) return r; // no warm backup → the caller keeps its old path (engine recovery / full scan) exactly as before
		var same = new Item { Kind = Kind.SameEngine, Name = activeName };
		if (t == Trigger.SingBoxDown) r.Insert(0, same);
		else if (t == Trigger.EngineDown) r.Add(same);
		return r;
	}

	/// <summary>Fast reconnect applies when at least one real warm backup (not only the same engine) exists.</summary>
	internal static bool UseFast(IList<Item> items) => items != null && items.Any(i => i.Kind != Kind.SameEngine);

	/// <summary>Time one backup may use: its own cap, never past the chain's cap (≥ 0).</summary>
	internal static int StepMs(int ownMs, long elapsedMs) => (int)Math.Max(0, Math.Min(ownMs, TotalMs - elapsedMs));

	internal static string Sec(long ms) => (ms / 1000.0).ToString("0.0");
	internal static string StartLine(Trigger t, IList<Item> items) =>
		$"ترمیم با اتصال سریع بدون اسکن ({(t == Trigger.SingBoxDown ? "sing-box بسته شد" : t == Trigger.NoData ? "تونل داده رد نمی‌کرد" : "موتور از کار افتاد")}): "
		+ $"{items.Count} پشتیبان گرم به ترتیب — {string.Join("، ", items.Select(i => "«" + i + "»"))}؛ سقف {TotalMs / 1000} ثانیه";
	internal static string OkLine(int i, int n, Item it, long ms) => $"اتصال سریع به پشتیبان گرم {i}/{n} «{it}»: وصل شد ✓ ({Sec(ms)} ثانیه)";
	internal static string FailLine(int i, int n, Item it, string why, long ms) => $"اتصال سریع به پشتیبان گرم {i}/{n} «{it}»: رد شد ({why}، {Sec(ms)} ثانیه)";
	internal static string AllFailedLine(long ms, bool capped) =>
		$"[{AllFailed}] همهٔ پشتیبان‌ها رد شدند{(capped ? $" (سقف {TotalMs / 1000} ثانیه)" : "")} در {Sec(ms)} ثانیه؛ اسکن کامل";
}

/// <summary>The fast-reconnect chain (see <see cref="WarmPlan"/>); every network / process step is injected.</summary>
internal sealed class FastReconnect
{
	internal enum Outcome { Switched, AllFailed }

	/// <summary>Bring the TUN (and its routes) down; engines keep running.</summary>
	internal Func<Task> StopTun;
	/// <summary>Wait until the network is up and ready (DNS + a foreign host); never tries a backup before. May wait long; cancellable.</summary>
	internal Func<CancellationToken, Task> NetReady;
	/// <summary>Make the backup ready (rotate the xray / restart a dead runner-up / restart the same engine); true = its engine (re)started.</summary>
	internal Func<WarmPlan.Item, CancellationToken, Task<bool>> Prepare;
	/// <summary>Data through the backup's own SOCKS within the given ms (hedged).</summary>
	internal Func<WarmPlan.Item, int, CancellationToken, Task<bool>> VerifySocks;
	/// <summary>TUN up for this backup.</summary>
	internal Func<WarmPlan.Item, CancellationToken, Task> StartTun;
	/// <summary>Data through the TUN within the given ms.</summary>
	internal Func<WarmPlan.Item, int, CancellationToken, Task<bool>> VerifyTun;
	/// <summary>The backup failed (dispose a runner-up; nothing for the others).</summary>
	internal Action<WarmPlan.Item> Reject;
	internal Action<string> Log;
	/// <summary>Monotonic ms clock (tests inject one).</summary>
	internal Func<long> Now;

	internal WarmPlan.Item Winner { get; private set; }
	internal bool TunDown { get; private set; }

	internal async Task<Outcome> RunAsync(WarmPlan.Trigger t, IList<WarmPlan.Item> items, CancellationToken ct)
	{
		var clock = Now ?? StopwatchNow();
		// 1) TUN down first, always (normal internet while the backups are checked)
		await StopTun().ConfigureAwait(false);
		TunDown = true;
		Log?.Invoke(WarmPlan.StartLine(t, items));
		// 2) no backup is spent while the network itself is down: the chain's clock starts when the network is ready
		long w0 = clock();
		if (NetReady != null) await NetReady(ct).ConfigureAwait(false);
		long waited = clock() - w0;
		if (waited >= 1000) Log?.Invoke($"شبکه آماده شد بعد از {WarmPlan.Sec(waited)} ثانیه؛ حالا پشتیبان‌های گرم");
		long t0 = clock();
		for (int i = 0; i < items.Count; i++)
		{
			ct.ThrowIfCancellationRequested();
			var it = items[i]; long s0 = clock();
			if (WarmPlan.StepMs(WarmPlan.SocksMs, s0 - t0) <= 0) { Log?.Invoke(WarmPlan.AllFailedLine(s0 - t0, true)); return Outcome.AllFailed; }
			string why = null;
			try
			{
				bool restarted = await Prepare(it, ct).ConfigureAwait(false);
				int sm = WarmPlan.StepMs(restarted ? WarmPlan.SocksAfterRestartMs : WarmPlan.SocksMs, clock() - t0);
				if (sm <= 0 || !await VerifySocks(it, sm, ct).ConfigureAwait(false)) why = "از داخل SOCKS خودش داده رد نکرد";
				else
				{
					ct.ThrowIfCancellationRequested();
					TunDown = false; // a TUN start that throws half-way is brought down too
					await StartTun(it, ct).ConfigureAwait(false);
					int tm = WarmPlan.StepMs(WarmPlan.TunMs, clock() - t0);
					if (tm <= 0 || !await VerifyTun(it, tm, ct).ConfigureAwait(false)) why = "از داخل TUN داده رد نکرد";
				}
			}
			catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
			catch (Exception ex) { why = ex.Message; }
			if (why == null)
			{
				Winner = it;
				Log?.Invoke(WarmPlan.OkLine(i + 1, items.Count, it, clock() - s0) + $" — کل اتصال سریع {WarmPlan.Sec(clock() - t0)} ثانیه");
				return Outcome.Switched;
			}
			if (!TunDown) { await StopTun().ConfigureAwait(false); TunDown = true; }
			Log?.Invoke(WarmPlan.FailLine(i + 1, items.Count, it, why, clock() - s0));
			try { Reject?.Invoke(it); } catch { }
		}
		Log?.Invoke(WarmPlan.AllFailedLine(clock() - t0, false));
		return Outcome.AllFailed;
	}

	static Func<long> StopwatchNow() { var sw = Stopwatch.StartNew(); return () => sw.ElapsedMilliseconds; }
}
