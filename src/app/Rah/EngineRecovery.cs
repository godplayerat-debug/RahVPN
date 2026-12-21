using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.12.0-test stability rule (user request 2026-12-20): «never leave a TUN without a working engine».
/// Before: when the method's engine died (E303) or stalled (E301, LinkHealth RestartEngine), the engine was restarted while the TUN and
/// its routes stayed up, so for the whole restart (Psiphon 10-46 s, xray/aether several seconds, or for ever if the engine never came
/// back) every app on the PC sent its traffic into a dead tunnel: no internet at all, and the UI could still say «connected».
/// Now, in this order:
///   1) the TUN and its routes come down at once (normal direct internet works again),
///   2) the engine is restarted outside the tunnel (EngineTries times, BackoffMs between tries),
///   3) data must pass through the engine's own SOCKS (polled for up to SocksWaitMs per try); never → TUN stays down,
///   4) only then the TUN comes back, and data must pass through it (TunVerify); never → TUN down again.
/// At most <see cref="RecoveryBudget.Max"/> recoveries per <see cref="RecoveryBudget.WindowSec"/> s (first one at once, later ones after a
/// growing backoff); past the cap the TUN still comes down and the caller decides (fresh race or disconnect).
/// Pure ordering logic (steps injected), tested in tools/racetest; wired into the MainForm watchdog with cancellation on teardown.
/// 0.12.0-test fast recovery (owner request 2026-12-20, CI: routes gone 3.9 s after the kill, «connected» again at 10 s):
///   • the first engine try starts at once and reuses the last good endpoint (<see cref="RestartArgs"/>: --quick-reconnect); a later try
///     rescans (--no-quick-reconnect) after a short <see cref="BackoffMs"/>; the first two recoveries in the window wait nothing (<see cref="RecoveryBudget.WaitMs"/>);
///   • the SOCKS check is hedged (<see cref="FirstTrueAsync"/>): a new short probe every <see cref="SocksPollMs"/>, up to <see cref="SocksInFlight"/>
///     at once, each cut at <see cref="SocksProbeMs"/> even if it ignores its token, first success wins — a probe stuck on a dead connection
///     no longer holds the next one back.
/// The safety rule is unchanged: TUN down first, back only after data passed through the SOCKS and then the TUN, cap 3 per 5 min.
/// </summary>
internal sealed class EngineRecovery
{
	internal enum Outcome { Recovered, EngineDown, TunDown, CapReached }

	internal const int EngineTries = 2, SocksPollMs = 400, SocksInFlight = 3, SocksProbeMinMs = 3000;
	internal static readonly int[] BackoffMs = { 1000, 3000 };
	/// <summary>Hard cap of one SOCKS probe (the caller raises it for high-RTT engines, LinkHealth.RttProbeTimeoutMs).</summary>
	internal int SocksProbeMs = SocksProbeMinMs;
	/// <summary>How long data may take to pass through the restarted engine's SOCKS (per try); slow engines (Psiphon) pass more.</summary>
	internal int SocksWaitMs = 15000;

	/// <summary>Bring the TUN (and its routes) down; the engine keeps running.</summary>
	internal Func<Task> StopTun;
	/// <summary>Start the method's engine again (outside the tunnel: the TUN is down); arg = try index (0 = reuse the last good endpoint).</summary>
	internal Func<int, CancellationToken, Task> RestartEngine;
	/// <summary>One end-to-end request through the engine's SOCKS (no TUN).</summary>
	internal Func<CancellationToken, Task<bool>> VerifySocks;
	/// <summary>Bring the TUN up again for the same engine.</summary>
	internal Func<CancellationToken, Task> StartTun;
	/// <summary>System traffic through the TUN (in-tunnel data check).</summary>
	internal Func<CancellationToken, Task<bool>> VerifyTun;
	internal Action<string> Log;
	/// <summary>
	/// 0.12.0-test: true = stop waiting for the engine (MainForm: the E301 diagnosis said the route abroad is cut, so the same engine cannot
	/// carry data; a fresh race is the repair). The SOCKS check ends at once and no further try starts → EngineDown, TUN stays down.
	/// </summary>
	internal Func<bool> GiveUp;
	internal Func<int, CancellationToken, Task> Delay = (ms, ct) => Task.Delay(ms, ct);

	/// <summary>True while the TUN is down because of this recovery (for the UI: normal internet, reconnecting).</summary>
	internal bool TunDown { get; private set; }

	internal async Task<Outcome> RunAsync(RecoveryBudget budget, TimeSpan now, CancellationToken ct)
	{
		// 1) the TUN comes down first, always — before any wait, before the cap check decides anything
		await StopTun().ConfigureAwait(false);
		TunDown = true;
		Log?.Invoke("TUN and its routes removed at once: normal internet works while the engine is restarted");
		if (!budget.TryTake(now, out int waitMs))
		{
			Log?.Invoke($"recovery cap reached ({RecoveryBudget.Max} in {RecoveryBudget.WindowSec / 60:0} min): TUN stays down");
			return Outcome.CapReached;
		}
		if (waitMs > 0) { Log?.Invoke($"backoff {waitMs / 1000.0:0.#} s before the restart"); await Delay(waitMs, ct).ConfigureAwait(false); }
		// 2) + 3) engine restarted outside the tunnel until data passes through its own SOCKS
		bool socks = false;
		for (int i = 0; i < EngineTries && !socks && !(GiveUp?.Invoke() ?? false); i++)
		{
			ct.ThrowIfCancellationRequested();
			if (i > 0) await Delay(BackoffMs[Math.Min(i - 1, BackoffMs.Length - 1)], ct).ConfigureAwait(false);
			try { await RestartEngine(i, ct).ConfigureAwait(false); }
			catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
			catch (Exception ex) { Log?.Invoke("engine restart: " + ex.Message); continue; }
			var sw = Stopwatch.StartNew();
			socks = await FirstTrueAsync(VerifySocks, SocksPollMs, SocksProbeMs, SocksWaitMs, SocksInFlight, Delay, ct, GiveUp).ConfigureAwait(false);
			Log?.Invoke(socks ? $"data passes through the restarted engine's SOCKS ({sw.Elapsed.TotalSeconds:0.0} s)" : $"no data through the engine's SOCKS in {SocksWaitMs / 1000} s (try {i + 1}/{EngineTries})");
		}
		if (!socks) return Outcome.EngineDown;
		// 4) TUN back only now, and it must carry data
		ct.ThrowIfCancellationRequested();
		bool tun = false;
		try
		{
			await StartTun(ct).ConfigureAwait(false);
			TunDown = false;
			tun = await VerifyTun(ct).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
		catch (Exception ex) { Log?.Invoke("TUN start: " + ex.Message); }
		if (tun) return Outcome.Recovered;
		await StopTun().ConfigureAwait(false);
		TunDown = true;
		Log?.Invoke("no data through the TUN after the restart: TUN removed again (normal internet)");
		return Outcome.TunDown;
	}

	/// <summary>
	/// Engine arguments for restart try <paramref name="attempt"/>: try 0 reuses the endpoint that just carried data (--quick-reconnect,
	/// even if this connection was raced with --no-quick-reconnect after an earlier failed race); later tries rescan (--no-quick-reconnect).
	/// Arguments without the flag (rah-outline, xray) are returned unchanged.
	/// </summary>
	internal static string RestartArgs(string args, int attempt)
	{
		if (string.IsNullOrEmpty(args)) return args;
		const string q = " --quick-reconnect", nq = " --no-quick-reconnect";
		if (attempt <= 0) return args.Contains(nq) ? args.Replace(nq, q) : args;
		return args.Contains(q) && !args.Contains(nq) ? args.Replace(q, nq) : args;
	}

	/// <summary>
	/// Hedged check: starts <paramref name="probe"/> at once, then one more every <paramref name="staggerMs"/> (at most
	/// <paramref name="maxInFlight"/> running), each cut at <paramref name="probeMs"/> even if it ignores its token; true at the first success,
	/// false when none succeeded and <paramref name="capMs"/> is over (probes already running may finish), or when <paramref name="stop"/> says so.
	/// An exception in a probe counts as false. The losers are cancelled.
	/// </summary>
	internal static async Task<bool> FirstTrueAsync(Func<CancellationToken, Task<bool>> probe, int staggerMs, int probeMs, int capMs, int maxInFlight,
		Func<int, CancellationToken, Task> delay, CancellationToken ct, Func<bool> stop = null)
	{
		var sw = Stopwatch.StartNew();
		var all = CancellationTokenSource.CreateLinkedTokenSource(ct);
		var running = new List<Task<bool>>();
		Task tick = null; bool mayLaunch = true;
		try
		{
			while (true)
			{
				ct.ThrowIfCancellationRequested();
				if (stop != null && stop()) return false;
				bool open = sw.ElapsedMilliseconds < capMs;
				if (mayLaunch && open && running.Count < maxInFlight) { running.Add(Capped(probe, probeMs, all.Token)); mayLaunch = false; }
				if (!open && running.Count == 0) return false;
				if (open && tick == null) tick = (delay ?? ((ms, c) => Task.Delay(ms, c)))(staggerMs, all.Token);
				var wait = new List<Task>(running);
				if (open && tick != null) wait.Add(tick);
				var done = await Task.WhenAny(wait).ConfigureAwait(false);
				if (done == tick)
				{
					tick = null; mayLaunch = true;
					try { await done.ConfigureAwait(false); } catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; } catch { }
					continue;
				}
				var p = (Task<bool>)done; running.Remove(p);
				if (p.Result) return true;
			}
		}
		finally { try { all.Cancel(); } catch { } }
	}

	static async Task<bool> Capped(Func<CancellationToken, Task<bool>> probe, int probeMs, CancellationToken parent)
	{
		var c = CancellationTokenSource.CreateLinkedTokenSource(parent);
		c.CancelAfter(probeMs);
		Task<bool> t;
		try { t = probe(c.Token) ?? Task.FromResult(false); } catch { return false; }
		try
		{
			if (await Task.WhenAny(t, Task.Delay(probeMs)).ConfigureAwait(false) != t) { _ = t.ContinueWith(x => { _ = x.Exception; }, TaskScheduler.Default); return false; }
			return await t.ConfigureAwait(false);
		}
		catch (Exception) { return false; } // a probe that failed (refused, reset, cancelled) carried no data
	}
}

/// <summary>Cap of engine recoveries (death or stall): <see cref="Max"/> per rolling <see cref="WindowSec"/>, growing backoff.</summary>
internal sealed class RecoveryBudget
{
	internal const int Max = 3;
	internal const double WindowSec = 300;
	/// <summary>Wait before the n-th recovery inside the window (0.12.0-test fast recovery: first two at once, the third after 3 s; was 0/3/10 s) — only inside <see cref="QuietSec"/> of the previous one.</summary>
	internal static readonly int[] WaitMs = { 0, 0, 3000 };
	/// <summary>
	/// 0.12.0-e203c: the growing wait is a crash-loop guard, so it applies only when the previous recovery was less than QuietSec ago (the
	/// engine died again soon after it was repaired). A recovery after a healthy spell starts at once (cap unchanged: 3 per 5 min).
	/// CI 50607132190: engine kill 96 s after two successful stall repairs still waited 3 s → «connected» again at 5.47 s (gate 5 s).
	/// </summary>
	internal const double QuietSec = 60;
	readonly Queue<TimeSpan> taken = new Queue<TimeSpan>();
	TimeSpan? last;

	internal int Count(TimeSpan now)
	{
		while (taken.Count > 0 && now - taken.Peek() >= TimeSpan.FromSeconds(WindowSec)) taken.Dequeue();
		return taken.Count;
	}
	internal bool TryTake(TimeSpan now, out int waitMs)
	{
		int n = Count(now);
		waitMs = 0;
		if (n >= Max) return false;
		waitMs = last.HasValue && now - last.Value < TimeSpan.FromSeconds(QuietSec) ? WaitMs[Math.Min(n, WaitMs.Length - 1)] : 0;
		taken.Enqueue(now); last = now;
		return true;
	}
	/// <summary>
	/// 0.12.0: a new connection starts with no crash-loop timer — repairs of the previous connection never make the first recovery of this
	/// one wait (CI 50747041241: engine kill 23 s after the new connect waited 3 s for the old connection's repairs → gate 5 s failed).
	/// The cap (<see cref="Max"/> per <see cref="WindowSec"/>) still counts across connections: <c>taken</c> is kept.
	/// </summary>
	internal void NewConnection() { last = null; }
}
