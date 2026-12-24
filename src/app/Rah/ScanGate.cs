using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.12.0-throttle (field log 2026-12-21, build 2b0ce7c, Iran): the heavy endpoint scanners of one race (BPB-Warp-Scanner, its NAT64
/// variant, warpscout) all probed the link at the same moment next to 20 engines. Same network, same minute: warpscout masque-nat64-fi
/// passed data 13/14 and 3/14 with 6 methods racing (Masque mode) but 1/14 and 0/14 with 20-21 (Auto); BPB's network test saw 37-41%
/// loss and its scan grew 9 s → 16-18 s. The gate lets at most <see cref="Cap"/> fresh scans probe at once, in the mode's priority
/// order (<see cref="Priority"/>); a scanner whose endpoints all come from this network's last scan never takes a slot (no probing),
/// so a cached race starts exactly as before. A scan that only serves a delayed fallback (MASQUE on NAT64 → WireGuard on NAT64)
/// starts after the primary's scans are done. Pure logic (no Windows), tested in tools/racetest.
/// </summary>
internal sealed class ScanGate
{
	/// <summary>Fresh scans probing the link at once (BPB + warpscout ran fine together in Masque mode; three plus 20 engines did not).</summary>
	internal const int Cap = 2;
	/// <summary>Safety: nobody waits for a slot longer than this (a planned scanner that never shows up cannot block the others).</summary>
	internal const int MaxWaitMs = 30000;
	/// <summary>Outline / Direct (ByeDPI strategy search) wait at most this long for the scans to finish before they start probing.</summary>
	internal const int QuietMaxMs = 8000;
	/// <summary>0.12.3: BPB-Warp-Scanner (and its NAT64 scan) removed; warpscout (MASQUE) is the gate's scanner — WireGuard endpoints come from the
	/// app's own handshake scan again (EndpointScan «wg4» / «wg-nat64-&lt;cc&gt;»), which never takes a turn here.</summary>
	internal const string Warpscout = "warpscout";

	/// <summary>Order of the scanners per mode (0 first): the mode's own method first, a fallback-only scan last.</summary>
	internal static int Priority(string scanner, Mode mode) => scanner == Warpscout ? 0 : 1;

	enum St { Planned, Waiting, Active, Done }
	sealed class Reg
	{
		internal string Name; internal int Prio, Seq; internal bool AfterPrimary; internal St State = St.Planned;
		internal readonly TaskCompletionSource<bool> Go = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		internal readonly TaskCompletionSource<bool> Started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
	}
	readonly object l = new object();
	readonly List<Reg> regs = new List<Reg>();
	readonly int cap, maxWaitMs;
	TaskCompletionSource<bool> quiet = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
	int active, peak;

	internal ScanGate(int cap = Cap, int maxWaitMs = MaxWaitMs) { this.cap = cap < 1 ? 1 : cap; this.maxWaitMs = maxWaitMs; quiet.TrySetResult(true); }

	/// <summary>Scans probing right now / the most at once so far.</summary>
	internal int Active { get { lock (l) return active; } }
	internal int Peak { get { lock (l) return peak; } }

	/// <summary>A scanner this race will run (before any of them starts). afterPrimary: only after every non-fallback scanner is done.</summary>
	internal void Plan(string name, int priority, bool afterPrimary = false)
	{
		lock (l)
		{
			if (regs.Any(r => r.Name == name)) return;
			regs.Add(new Reg { Name = name, Prio = priority, Seq = regs.Count, AfterPrimary = afterPrimary });
			if (quiet.Task.IsCompleted) quiet = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		}
	}

	/// <summary>
	/// Wait for this scanner's turn to probe; dispose the result when probing ends. A name never planned enters at once (tests, other
	/// callers). Cancelled → the scanner counts as done (it frees its turn).
	/// </summary>
	internal async Task<IDisposable> EnterAsync(string name, CancellationToken ct)
	{
		Reg r;
		lock (l)
		{
			r = regs.FirstOrDefault(x => x.Name == name);
			if (r == null || r.State == St.Active || r.State == St.Done) return new Slot(null, null);
			r.State = St.Waiting;
			Pump();
		}
		if (!r.Go.Task.IsCompleted)
		{
			try
			{
				using (ct.Register(() => r.Go.TrySetCanceled()))
				{
					var t = await Task.WhenAny(r.Go.Task, Task.Delay(maxWaitMs)).ConfigureAwait(false);
					if (t != r.Go.Task) lock (l) { if (r.State == St.Waiting) Grant(r); } // safety valve
					await r.Go.Task.ConfigureAwait(false);
				}
			}
			catch (OperationCanceledException) { Done(name); throw; }
		}
		return new Slot(this, name);
	}

	/// <summary>The scanner finished (or needed no scan: this network's cache). Idempotent.</summary>
	internal void Done(string name)
	{
		lock (l)
		{
			var r = regs.FirstOrDefault(x => x.Name == name);
			if (r == null || r.State == St.Done) return;
			if (r.State == St.Active) active--;
			r.State = St.Done;
			r.Go.TrySetCanceled(); r.Started.TrySetResult(true);
			Pump();
		}
	}

	/// <summary>Completes when the scanner starts probing or is done (unknown name: at once). Consumers count their own wait from here.</summary>
	internal Task Started(string name)
	{
		lock (l) { var r = regs.FirstOrDefault(x => x.Name == name); return r == null ? Task.CompletedTask : r.Started.Task; }
	}

	/// <summary>Wait until no planned scanner is still to run or running, at most maxMs.</summary>
	internal async Task QuietAsync(int maxMs, CancellationToken ct)
	{
		Task q; lock (l) q = quiet.Task;
		if (q.IsCompleted) return;
		await Task.WhenAny(q, Task.Delay(maxMs, ct)).ConfigureAwait(false);
		ct.ThrowIfCancellationRequested();
	}

	// under lock
	bool May(Reg r)
	{
		if (active >= cap) return false;
		if (r.AfterPrimary && regs.Any(x => !x.AfterPrimary && x.State != St.Done)) return false;
		// a higher-priority scanner that has not started yet goes first (running ones only count against the cap)
		return !regs.Any(x => x != r && (x.State == St.Planned || x.State == St.Waiting) && (x.Prio < r.Prio || x.Prio == r.Prio && x.Seq < r.Seq && x.State == St.Waiting));
	}

	void Grant(Reg r) { r.State = St.Active; active++; if (active > peak) peak = active; r.Go.TrySetResult(true); r.Started.TrySetResult(true); }

	void Pump()
	{
		foreach (var r in regs.Where(x => x.State == St.Waiting).OrderBy(x => x.Prio).ThenBy(x => x.Seq).ToList())
			if (May(r)) Grant(r);
		if (regs.All(x => x.State == St.Done)) quiet.TrySetResult(true);
	}

	sealed class Slot : IDisposable
	{
		ScanGate g; readonly string n;
		internal Slot(ScanGate g, string n) { this.g = g; this.n = n; }
		public void Dispose() { var x = Interlocked.Exchange(ref g, null); x?.Done(n); }
	}
}

/// <summary>
/// 0.12.0-throttle: per-key results of one scanner as soon as each is known. Before, warpscout returned only when every key was done,
/// so masque-nat64-fi with this network's cached endpoints waited 6 s for the de/uk scans (log 09:53:38 → 09:53:44); BPB NAT64 fi
/// (cached) waited 9 s for de/uk. A cached key is now usable at once.
/// </summary>
internal sealed class ScanBoard<T> where T : class
{
	readonly Dictionary<string, TaskCompletionSource<T>> m = new Dictionary<string, TaskCompletionSource<T>>();
	TaskCompletionSource<T> Get(string key)
	{
		lock (m)
		{
			if (!m.TryGetValue(key ?? "", out var t))
			{
				m[key ?? ""] = t = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
				if (closed) t.TrySetResult(null); // asked after the scanner ended: no result, never a wait
			}
			return t;
		}
	}
	internal void Set(string key, T value) => Get(key).TrySetResult(value);
	internal Task<T> For(string key) => Get(key).Task;
	/// <summary>The scanner ended: every key not set by now has no result (null).</summary>
	internal void Close() { lock (m) { closed = true; foreach (var t in m.Values) t.TrySetResult(null); } }
	volatile bool closed;
	internal bool Closed => closed;
}

/// <summary>
/// 0.12.0-throttle bug (log 10:00:18, 10:08:25): «MASQUE روی NAT64 در 15 ثانیه وصل نشد → WireGuard روی NAT64» fired while warpscout was
/// still scanning (14.0 / 14.7 s); masque-nat64-fi then connected 1-2 s later. The fallback's 15 s counted the primary's scan. Now its
/// clock starts when the primaries' scans are done (their engines start then); capSec bounds a primary that never reports.
/// </summary>
internal static class FallbackClock
{
	/// <summary>May the delayed fallback start at nowSec (race clock)? primaryScanDone: when each primary's scan wait ended (null = still scanning).</summary>
	internal static bool Due(int delaySec, double nowSec, IEnumerable<double?> primaryScanDone, double capSec)
	{
		var l = (primaryScanDone ?? Enumerable.Empty<double?>()).ToList();
		double from = l.Count == 0 ? 0 : l.All(x => x.HasValue) ? l.Max(x => x.Value) : capSec;
		if (from > capSec) from = capSec;
		return nowSec >= from + delaySec;
	}
}

/// <summary>
/// 0.12.0-scan-window (field log 2026-12-21, scan time 10 s, «اسکن کامل تا زمان تعیین‌شده»): BPB-Warp-Scanner and warpscout fresh scans took
/// 11–14 s while the pick is at 9.5 s, so their good endpoints (masque4 117 ms) arrived after it. With a capped scan time every fresh scan
/// has to hand its endpoints to the engines by <see cref="DeliverByMs"/> = <see cref="Share"/> of the pick time (10 s → 6.2 s; 20 s → 12.7 s;
/// 30 s → 19.2 s), leaving the engine time to connect and be pinged. The scanners fit their size into what is left (0.12.3: the BPB WARP scanner that did so is removed), hand over
/// what passed as it passes (3) or at that moment (≥ 1), and keep scanning for the network's cache. «بدون محدودیت» = no window (unchanged).
/// Pure (tools/racetest).
/// </summary>
internal static class ScanWindow
{
	internal const double Share = 0.65;
	/// <summary>A scanner whose turn comes late (window nearly over) still gets this much (it hands over at its first answer).</summary>
	internal const int MinLeftMs = 3000;
	/// <summary>ms from «اتصال» by which fresh scans hand their endpoints over; null = no window (unlimited scan time).</summary>
	internal static int? DeliverByMs(ScanLevel lv) => lv == null || lv.TotalSec <= 0 ? (int?)null : (int)((lv.TotalSec * 1000 - RaceBudget.Reserve.TotalMilliseconds) * Share);
	/// <summary>Window left for a scanner starting at raceMs (race clock), at least <see cref="MinLeftMs"/>; null = no window.</summary>
	internal static int? LeftMs(ScanLevel lv, long raceMs)
	{
		var d = DeliverByMs(lv); if (d == null) return null;
		return (int)Math.Max(MinLeftMs, d.Value - raceMs);
	}
}
