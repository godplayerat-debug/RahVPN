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
/// </summary>
internal sealed class EngineRecovery
{
	internal enum Outcome { Recovered, EngineDown, TunDown, CapReached }

	internal const int EngineTries = 2, SocksPollMs = 1000;
	internal static readonly int[] BackoffMs = { 2000, 5000 };
	/// <summary>How long data may take to pass through the restarted engine's SOCKS (per try); slow engines (Psiphon) pass more.</summary>
	internal int SocksWaitMs = 15000;

	/// <summary>Bring the TUN (and its routes) down; the engine keeps running.</summary>
	internal Func<Task> StopTun;
	/// <summary>Start the method's engine again (outside the tunnel: the TUN is down).</summary>
	internal Func<CancellationToken, Task> RestartEngine;
	/// <summary>One end-to-end request through the engine's SOCKS (no TUN).</summary>
	internal Func<CancellationToken, Task<bool>> VerifySocks;
	/// <summary>Bring the TUN up again for the same engine.</summary>
	internal Func<CancellationToken, Task> StartTun;
	/// <summary>System traffic through the TUN (in-tunnel data check).</summary>
	internal Func<CancellationToken, Task<bool>> VerifyTun;
	internal Action<string> Log;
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
		for (int i = 0; i < EngineTries && !socks; i++)
		{
			ct.ThrowIfCancellationRequested();
			if (i > 0) await Delay(BackoffMs[Math.Min(i - 1, BackoffMs.Length - 1)], ct).ConfigureAwait(false);
			try { await RestartEngine(ct).ConfigureAwait(false); }
			catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
			catch (Exception ex) { Log?.Invoke("engine restart: " + ex.Message); continue; }
			var sw = Stopwatch.StartNew();
			while (true)
			{
				ct.ThrowIfCancellationRequested();
				bool ok;
				try { ok = await VerifySocks(ct).ConfigureAwait(false); }
				catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
				catch { ok = false; }
				if (ok) { socks = true; break; }
				if (sw.ElapsedMilliseconds >= SocksWaitMs) break;
				await Delay(SocksPollMs, ct).ConfigureAwait(false);
			}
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
}

/// <summary>Cap of engine recoveries (death or stall): <see cref="Max"/> per rolling <see cref="WindowSec"/>, growing backoff.</summary>
internal sealed class RecoveryBudget
{
	internal const int Max = 3;
	internal const double WindowSec = 300;
	/// <summary>Wait before the n-th recovery inside the window (first at once).</summary>
	internal static readonly int[] WaitMs = { 0, 3000, 10000 };
	readonly Queue<TimeSpan> taken = new Queue<TimeSpan>();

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
		waitMs = WaitMs[Math.Min(n, WaitMs.Length - 1)];
		taken.Enqueue(now);
		return true;
	}
}
