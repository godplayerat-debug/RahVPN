using System;
using System.Collections.Generic;
using System.Linq;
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
/// 0.13.0 kill switch holder (owner 2026-12-30): with the kill switch ON that rule leaked — the TUN came down for the whole
/// recovery and foreign traffic went direct with the user's real IP. Now (holdTun) the TUN is HELD for the whole recovery:
/// sing-box stays up, its proxy outbound points at the dead/restarting engine (foreign = refused, fail-closed), Iranian
/// domains still go direct by the same sing-box rules (item 4, no geoip-ir needed), and our own engines still dial direct
/// by process path, so the engine restarts in place exactly like a stall. If sing-box itself died (TUN really down), the
/// blocker TUN is raised again FIRST, before the engine restart and before the cap decides anything. A failed / capped
/// recovery under the hold never removes the TUN: it stays blocking and the caller retries slowly (KillSwitchPlan) or the
/// user disconnects. Kill switch OFF = the old behaviour above, unchanged.
/// </summary>
/// <summary>
/// 0.13.0 kill switch holder, pure decisions (Windows; Android mirror: Plan.kt KillSwitchPlan). The hold applies only
/// while the user still wants the connection: a user disconnect/switch is the one deliberate way the TUN opens.
/// </summary>
internal static class KillSwitchPlan
{
	/// <summary>Hold the TUN blocking through engine death / recovery / failure (never an open fresh race under it).</summary>
	internal static bool Hold(bool killSwitch, bool wantConnected) => killSwitch && wantConnected;
	/// <summary>After a failed/capped recovery under the hold, the next automatic retry waits this long (watchdog ticks in
	/// between only probe; no restart loop, no log spam). The RecoveryBudget cap still applies on top.</summary>
	internal const int RetryAfterMs = 30000;
	internal enum AfterFailure { HoldAndRetry, RaceOrDisconnect }
	/// <summary>Recovery failed: TUN still held → stay fail-closed and retry; TUN really down (blocker could not be
	/// raised) or no hold → the old fresh-race / disconnect path is the only way back.</summary>
	internal static AfterFailure After(bool hold, bool tunHeld) => hold && tunHeld ? AfterFailure.HoldAndRetry : AfterFailure.RaceOrDisconnect;
}

/// <summary>
/// field1 stability escalation ladder (both platforms; Android mirror Plan.Escalation): stage 1 = restart the same
/// engine ONCE (skipped when its credentials are already expired — restarting an expired Fenix pass / dead config
/// can never heal), stage 2 = a fresh race under the blocker/held TUN, then repeat stage 2 with growing backoff
/// for ever while the user still wants the connection. The budget caps speed, never existence: no terminal give-up.
/// </summary>
internal static class EscalationPlan
{
	internal enum Stage { RestartOnce, FreshRace }
	internal static Stage Next(int failures, bool credsExpired)
		=> failures <= 0 && !credsExpired ? Stage.RestartOnce : Stage.FreshRace;
	/// <summary>Wait before retry attempt n (0-based): 2,4,8,15,30, then 60 s for ever.</summary>
	internal static int BackoffMs(int attempt)
	{
		int[] steps = { 2000, 4000, 8000, 15000, 30000, 60000 };
		return steps[Math.Min(Math.Max(attempt, 0), steps.Length - 1)];
	}
	/// <summary>Never give up while the user wants the connection; only a user disconnect/cancel stops the ladder.</summary>
	internal static bool KeepTrying(bool wantConnected, bool cancelled) => wantConnected && !cancelled;
}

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
	/// <summary>0.13.0 kill switch holder: is the TUN actually up right now (sing-box alive + adapter up)? Under holdTun a
	/// TUN that is really down (sing-box died) is raised again as a blocker before anything else. Null = assume up.</summary>
	internal Func<bool> TunUp;
	internal Func<int, CancellationToken, Task> Delay = (ms, ct) => Task.Delay(ms, ct);

	/// <summary>True while the TUN is really down because of this recovery. Under the kill-switch hold it stays false
	/// (TUN held blocking) even on failure; true only when the blocker TUN could not be raised at all.</summary>
	internal bool TunDown { get; private set; }

	/// <param name="keepTun">
	/// 0.13.0-test2 (owner 2026-12-25): true = a STALL (the engine process is alive, LinkHealth confirmed a long outage): the engine is
	/// restarted in place and the TUN stays up — no teardown, no route/DNS churn, no new adapter (0.11.6 behaviour). Only when the
	/// restarted engine carries no data through its SOCKS, or the TUN check fails, does the TUN come down. Over the cap nothing is touched
	/// (CapReached with the TUN still up: the watchdog keeps watching). false = the engine process DIED: TUN down first (unchanged rule).
	/// </param>
	/// <param name="holdTun">
	/// 0.13.0 kill switch holder: true = the TUN is held blocking for the whole recovery, whatever died (engine, stall or
	/// sing-box itself) and whatever the outcome (recovered, failed, capped): foreign traffic has no direct escape, Iran
	/// stays direct by the sing-box rules, the engine restarts in place (own engines dial direct by process path). Only a
	/// user teardown removes the TUN. Overrides the TUN-removal half of <paramref name="keepTun"/> on failure.
	/// </param>
	internal async Task<Outcome> RunAsync(RecoveryBudget budget, TimeSpan now, CancellationToken ct, bool keepTun = false, bool holdTun = false)
	{
		int waitMs;
		if (keepTun || holdTun)
		{
			// kill switch: a TUN that is really down (sing-box died) comes back as a blocker FIRST — before the cap,
			// before any wait — so foreign traffic is closed again at once; the engine restart happens under it.
			if (holdTun && !await EnsureBlockerAsync(ct).ConfigureAwait(false)) return Outcome.TunDown;
			if (!budget.TryTake(now, out waitMs))
			{
				Log?.Invoke($"recovery cap reached ({RecoveryBudget.Max} in {RecoveryBudget.WindowSec / 60:0} min): nothing restarted, TUN stays as it is");
				return Outcome.CapReached;
			}
			Log?.Invoke(holdTun ? "kill switch: TUN held blocking (foreign closed, Iran direct); the engine is restarted in place"
				: "stall: the engine is restarted in place, the TUN stays up");
		}
		else
		{
			// 1) engine died: the TUN comes down first, always — before any wait, before the cap check decides anything
			await StopTun().ConfigureAwait(false);
			ct.ThrowIfCancellationRequested(); // teardown/close during StopTun: never restart the engine behind it
			TunDown = true;
			Log?.Invoke("TUN and its routes removed at once: normal internet works while the engine is restarted");
			if (!budget.TryTake(now, out waitMs))
			{
				Log?.Invoke($"recovery cap reached ({RecoveryBudget.Max} in {RecoveryBudget.WindowSec / 60:0} min): TUN stays down");
				return Outcome.CapReached;
			}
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
			ct.ThrowIfCancellationRequested(); // P0: restart ignored the token (sync engine spawn) and teardown/close cancelled meanwhile: no SOCKS/TUN step behind it
			var sw = Stopwatch.StartNew();
			socks = await FirstTrueAsync(VerifySocks, SocksPollMs, SocksProbeMs, SocksWaitMs, SocksInFlight, Delay, ct, GiveUp).ConfigureAwait(false);
			Log?.Invoke(socks ? $"data passes through the restarted engine's SOCKS ({sw.Elapsed.TotalSeconds:0.0} s)" : $"no data through the engine's SOCKS in {SocksWaitMs / 1000} s (try {i + 1}/{EngineTries})");
		}
		if (!socks)
		{
			if (holdTun) { await EnsureBlockerAsync(ct).ConfigureAwait(false); Log?.Invoke("kill switch: the restarted engine carries no data → TUN stays held blocking (no direct escape); retry or disconnect"); }
			else if (keepTun) { await StopTun().ConfigureAwait(false); TunDown = true; Log?.Invoke("the restarted engine carries no data: TUN removed (normal internet)"); }
			return Outcome.EngineDown;
		}
		// 4) TUN back only now (kept up for a stall / held by the kill switch), and it must carry data
		ct.ThrowIfCancellationRequested();
		bool tun = false;
		try
		{
			if (!keepTun && !holdTun) await StartTun(ct).ConfigureAwait(false);
			TunDown = false;
			tun = await VerifyTun(ct).ConfigureAwait(false);
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
		catch (Exception ex) { Log?.Invoke("TUN start: " + ex.Message); }
		if (tun) return Outcome.Recovered;
		if (holdTun) { await EnsureBlockerAsync(ct).ConfigureAwait(false); Log?.Invoke("kill switch: no data through the TUN after the restart → TUN stays held blocking (no direct escape); retry or disconnect"); return Outcome.TunDown; }
		await StopTun().ConfigureAwait(false);
		TunDown = true;
		Log?.Invoke("no data through the TUN after the restart: TUN removed again (normal internet)");
		return Outcome.TunDown;
	}

	/// <summary>
	/// Kill-switch hold invariant: on every hold exit the TUN is up blocking, or TunDown says the blocker could not be
	/// raised (sing-box died mid-recovery → raised again here). True = TUN held. Cancellation propagates (user teardown).
	/// </summary>
	async Task<bool> EnsureBlockerAsync(CancellationToken ct)
	{
		if (TunUp == null || TunUp()) { TunDown = false; return true; }
		try { await StartTun(ct).ConfigureAwait(false); TunDown = false; Log?.Invoke("kill switch: TUN was down (sing-box died) → blocker TUN raised again (foreign closed, Iran direct)"); return true; }
		catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
		catch (Exception ex) { TunDown = true; Log?.Invoke("kill switch: blocker TUN could not be raised (" + ex.Message + ")"); return false; }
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

// RecoveryBudget (the one cap of automatic actions) lives in LinkHealth.cs since 0.13.0-test2 (shared with LinkHealth).

/// <summary>
/// 0.13.0-tunfix (owner 2026-12-29, CI 52520540992: after the engine kill the recovery's in-tunnel check waited 25-27 s before the fresh
/// race): the recovery's in-TUN data check gets a SHORT budget. The restarted engine has just carried data through its own SOCKS, so a
/// working TUN answers at once (every passing check of that run answered in its first round, under a second after the TUN came up); the
/// budget only decides how long a broken TUN holds the next path back. Probes start the moment the TUN is up (hedged, every
/// <c>Tunnel.TunCheckEveryMs</c>); over the budget the TUN comes down and the fresh race starts. The first connect keeps its own windows
/// (<c>PostTun</c>).
/// </summary>
internal static class RecoveryTun
{
	/// <summary>In-TUN check budget after a recovery: 6 s; slow paths (Psiphon high RTT, Direct/Hybrid strategy
	/// engines) 12 s. Was the connect's 25 s / 60 s. Only the slow-path budget grows — the base 6 s fail-fast is unchanged,
	/// and a working TUN still answers in the first hedged round, so nothing that worked gets slower.</summary>
	internal const int BaseMs = 6000, PsiphonMs = 12000;
	internal static int WindowMs(bool slowPath) => slowPath ? PsiphonMs : BaseMs;
	/// <summary>How long the restarted engine may take to carry data through its SOCKS: Direct/Hybrid re-run their
	/// strategy search on restart (ready cap 110/130 s on connect), so the generic ~30 s gave up mid-search and forced a
	/// fresh race; 45 s floor for them, other methods unchanged. Success still returns at the first passing probe.</summary>
	internal const int OutlineSocksWaitMs = 45000;
	internal static int SocksWaitMsFor(int baseMs, bool outline) => outline ? Math.Max(baseMs, OutlineSocksWaitMs) : baseMs;
}

/// <summary>
/// Direct/Hybrid connect budgets (seconds from engine start), one place for Windows + Android (Plan.outline*CapSec).
/// Bug fixed: the NAT64 trace phase stopped at 150 s even for Direct whose race deadline is 180 s — an engine that
/// became ready at ~110 s got only ~40 s of exit checks while the Psiphon branch already had until 180 s. Now the trace
/// phase runs to the mode's own deadline (Hybrid 150 s, Direct 180 s); no deadline is shortened anywhere.
/// </summary>
internal static class OutlineBudget
{
	internal static int ReadyCapSec(bool hybrid) => hybrid ? 130 : 110;
	internal static int TraceCapSec(bool hybrid) => hybrid ? 150 : 180;
	internal const int PsiphonCapSec = 180;
}

/// <summary>
/// 0.13.0-diag (log only, owner 2026-12-29): what <c>Candidate.Restart</c> saw — old engine PIDs, whether their disposal finished in its cap,
/// whether the engine port was free before the new engine started, and (only when it was not) which PIDs still listen on it.
/// Changes no behaviour; it exists to find the cause of the 31.8 s engine-kill recovery on the runner.
/// </summary>
internal static class RestartDiag
{
	internal static string Line(int port, IList<int> oldPids, bool disposeOk, long disposeMs, bool portFree, long waitMs, string owners, int killed = 0, bool freedAfterKill = false)
		=> $"diag restart port={port} old_pids={(oldPids == null || oldPids.Count == 0 ? "-" : string.Join(",", oldPids))} dispose_ok={(disposeOk ? 1 : 0)} dispose_ms={disposeMs} port_free={(portFree ? 1 : 0)} wait_ms={waitMs}"
			+ (portFree ? "" : " owners=" + (string.IsNullOrEmpty(owners) ? "?" : owners) + $" killed={killed} freed_after_kill={(freedAfterKill ? 1 : 0)}");
	/// <summary>
	/// 0.13.0-portfix: which listeners on a busy engine port to kill before the new engine starts — only our own engines (name in
	/// <paramref name="engineNames"/>, case-insensitive), never this app itself and never another program. Each PID once, in order.
	/// </summary>
	internal static List<int> OwnEngineListeners(IEnumerable<KeyValuePair<int, string>> owners, IEnumerable<string> engineNames, int selfPid)
	{
		var r = new List<int>();
		if (owners == null || engineNames == null) return r;
		var names = new HashSet<string>(engineNames, StringComparer.OrdinalIgnoreCase);
		foreach (var o in owners)
			if (o.Key > 0 && o.Key != selfPid && o.Value != null && names.Contains(o.Value) && !r.Contains(o.Key)) r.Add(o.Key);
		return r;
	}
	/// <summary>0.13.0-portfix: «pid:name,…» for the log line.</summary>
	internal static string Owners(IEnumerable<KeyValuePair<int, string>> owners)
		=> owners == null ? "" : string.Join(",", owners.Select(o => o.Key + ":" + (o.Value ?? "gone")));
	/// <summary>PIDs listening on TCP <paramref name="port"/> in «netstat -ano -p TCP» output (each once, in order).</summary>
	internal static List<int> ListenPids(string netstat, int port)
	{
		var r = new List<int>();
		if (string.IsNullOrEmpty(netstat)) return r;
		foreach (var raw in netstat.Split('\n'))
		{
			var f = raw.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
			if (f.Length < 5 || !f[0].Equals("TCP", StringComparison.OrdinalIgnoreCase) || !f[3].Equals("LISTENING", StringComparison.OrdinalIgnoreCase)) continue;
			int c = f[1].LastIndexOf(':');
			if (c < 0 || !int.TryParse(f[1].Substring(c + 1), out int lp) || lp != port) continue;
			if (int.TryParse(f[4], out int pid) && !r.Contains(pid)) r.Add(pid);
		}
		return r;
	}
}
