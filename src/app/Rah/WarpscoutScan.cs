using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.12.0-test: runtime of the warpscout MASQUE scan (settings and attribution in <see cref="WarpscoutPlan"/>). Replaces the app's
/// own MASQUE scan (EndpointScan «masque4» / «masque-nat64-&lt;cc&gt;») when engines\warpscout.exe exists.
///   • account: <c>warpscout register</c> once into %LOCALAPPDATA%\RahVPN\warpscout\warpscout-account.json (retried next connect
///     if it fails; never logged);
///   • one <c>warpscout scan -p masque-h2 -P -json</c> per key, all at once (IPv4 pools; each NAT64 gateway with -target);
///   • results cached per network (uplink adapter) for <see cref="CacheMaxAge"/>, per key; a cached key connects with no scan;
///     <see cref="Forget"/> drops a key whose endpoint failed (engine never connected / route cut);
///   • SNI per network: <see cref="WarpscoutPlan.DefaultSni"/> until a scan with it finds nothing; then <c>find-sni -p masque-h2</c>
///     runs in the background (once at a time) and the SNI it finds is kept for this network.
///   • 0.12.1 (owner field logs: masque-nat64-de / masque-nat64-uk / masque4 «0 passed» on every connect, find-sni never finds an SNI): a key
///     whose scans on this network returned results with 0 passed <see cref="DeadAfter"/> times in a row is skipped (no scan, the engine goes on
///     with its own scan at once) until <see cref="DeadMaxAge"/> after its last such scan; one that passes clears it. find-sni does not run
///     again on a network where it found nothing within <see cref="DeadMaxAge"/>. A new SNI for the network clears every mark.
/// Every process is killed at its cap. Any failure = no result for that key → the engine scans by itself (aether, as before).
/// </summary>
internal static class WarpscoutScan
{
	internal static readonly TimeSpan CacheMaxAge = TimeSpan.FromDays(7);
	internal const int CacheKeep = 10;

	internal sealed class Exec { internal int Exit = -1; internal string Out = "", Err = ""; internal bool TimedOut; }
	/// <summary>Runs warpscout (exe, args, cap ms, each stdout line as it comes or null) to completion and returns its output. The app adds each process to its job object (<see cref="Adopt"/>).</summary>
	internal static Func<string, string, int, CancellationToken, Action<string>, Task<Exec>> Run = RunProcessAsync;
	/// <summary>The app sets this to Job.Add (killed with the app).</summary>
	internal static Action<Process> Adopt;

	static async Task<Exec> RunProcessAsync(string exe, string args, int capMs, CancellationToken ct, Action<string> onLine)
	{
		var r = new Exec();
		var si = new ProcessStartInfo(exe, args)
		{
			UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
			WorkingDirectory = Dir, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
		};
		si.EnvironmentVariables["NO_COLOR"] = "1";
		Directory.CreateDirectory(Dir);
		using var p = new Process { StartInfo = si };
		var so = new StringBuilder(); var se = new StringBuilder();
		p.OutputDataReceived += (s, e) => { if (e.Data == null) return; lock (so) so.AppendLine(e.Data); try { onLine?.Invoke(e.Data); } catch { } }; // 0.12.0-scan-window: -stream-json lines as they come
		p.ErrorDataReceived += (s, e) => { if (e.Data != null) lock (se) se.AppendLine(e.Data); };
		p.Start();
		try { Adopt?.Invoke(p); } catch { }
		try { p.StandardInput.Close(); } catch { }
		p.BeginOutputReadLine(); p.BeginErrorReadLine();
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(capMs);
		try { while (!p.HasExited) await Task.Delay(100, cts.Token).ConfigureAwait(false); }
		catch (OperationCanceledException) { r.TimedOut = true; try { p.Kill(); } catch { } }
		try { p.WaitForExit(3000); } catch { }
		try { r.Exit = p.HasExited ? p.ExitCode : -1; } catch { }
		lock (so) r.Out = so.ToString(); lock (se) r.Err = se.ToString();
		return r;
	}

	static string Dir => Path.Combine(Paths.Root, "warpscout");
	internal static string AccountFile => Path.Combine(Dir, "warpscout-account.json");
	static string CacheFile(string netKey) => Path.Combine(Dir, netKey + ".txt");
	/// <summary>Same per-network key as BPB's cache (uplink adapter id, file-name safe).</summary>
	internal static string NetKey(string uplinkId)
	{
		var k = new string((uplinkId ?? "").Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
		return k.Length == 0 ? "default" : k.Length > 64 ? k.Substring(0, 64) : k;
	}

	// ── cache: «sni=<name>» (found by find-sni for this network), then «key|endpoint|unix» per endpoint, best first;
	//    0.12.1: «dead=<key>|<zero scans in a row>|<unix of the last>» and «nosni=<unix>» (find-sni found nothing here) ──
	internal sealed class Cache
	{
		internal string Sni; internal readonly List<(string Key, string Endpoint, long At)> Rows = new List<(string, string, long)>();
		internal readonly Dictionary<string, (int Zeros, long At)> Dead = new Dictionary<string, (int, long)>();
		internal long NoSniAt;
	}
	/// <summary>0.12.1: zero-passed scans in a row after which a key is skipped on this network.</summary>
	internal const int DeadAfter = 2;
	/// <summary>0.12.1: how long a dead key / a failed find-sni is remembered for the network (then it is tried again).</summary>
	internal static readonly TimeSpan DeadMaxAge = TimeSpan.FromDays(3);
	/// <summary>0.12.1: is this key skipped on this network now (repeated 0 passed, recently)?</summary>
	internal static bool IsDead(Cache c, string key, long now) =>
		c != null && key != null && c.Dead.TryGetValue(key, out var d) && d.Zeros >= DeadAfter && now - d.At < (long)DeadMaxAge.TotalSeconds;
	/// <summary>0.12.1: a scan of the key returned results and none passed.</summary>
	internal static void MarkZero(Cache c, string key, long now)
	{
		int z = c.Dead.TryGetValue(key, out var d) && now - d.At < (long)DeadMaxAge.TotalSeconds ? d.Zeros : 0;
		c.Dead[key] = (z + 1, now);
	}
	/// <summary>0.12.1: a scan of the key found working endpoints: not dead any more.</summary>
	internal static void MarkPassed(Cache c, string key) => c.Dead.Remove(key);
	/// <summary>0.12.1: may find-sni run on this network now (it did not fail here within <see cref="DeadMaxAge"/>)?</summary>
	internal static bool SniSearchAllowed(Cache c, long now) => c == null || c.NoSniAt <= 0 || now - c.NoSniAt >= (long)DeadMaxAge.TotalSeconds;
	internal static Cache ParseCache(string text)
	{
		var c = new Cache();
		foreach (var raw in (text ?? "").Split('\n'))
		{
			var l = raw.Trim();
			if (l.StartsWith("sni=")) { var s = l.Substring(4); if (WarpscoutPlan.ValidSni(s)) c.Sni = s; continue; }
			if (l.StartsWith("nosni=")) { if (long.TryParse(l.Substring(6), out long ns)) c.NoSniAt = ns; continue; }
			if (l.StartsWith("dead="))
			{
				var dp = l.Substring(5).Split('|');
				if (dp.Length == 3 && WarpscoutPlan.IsKey(dp[0]) && int.TryParse(dp[1], out int z) && z > 0 && long.TryParse(dp[2], out long da)) c.Dead[dp[0]] = (z, da);
				continue;
			}
			var p = l.Split('|');
			if (p.Length == 3 && WarpscoutPlan.IsKey(p[0]) && ScanPlan.Ep.Parse(p[1]) != null && long.TryParse(p[2], out long at)) c.Rows.Add((p[0], p[1], at));
		}
		return c;
	}
	internal static string FormatCache(Cache c) =>
		string.Join("\n", (c.Sni != null ? new[] { "sni=" + c.Sni } : new string[0])
			.Concat(c.NoSniAt > 0 ? new[] { "nosni=" + c.NoSniAt } : new string[0])
			.Concat(c.Dead.OrderBy(d => d.Key, StringComparer.Ordinal).Select(d => "dead=" + d.Key + "|" + d.Value.Zeros + "|" + d.Value.At))
			.Concat(c.Rows.Select(r => r.Key + "|" + r.Endpoint + "|" + r.At)));
	/// <summary>Fresh (≤ 7 days) endpoints of a key, best first.</summary>
	internal static List<string> Fresh(Cache c, string key, long now) =>
		c.Rows.Where(r => r.Key == key && now - r.At <= (long)CacheMaxAge.TotalSeconds).Select(r => r.Endpoint).ToList();
	/// <summary>A new scan of a key replaces that key's rows (best first, at most <see cref="CacheKeep"/>); other keys stay.</summary>
	internal static void Put(Cache c, string key, IEnumerable<string> ranked, long now)
	{
		var keep = c.Rows.Where(r => r.Key != key).ToList();
		c.Rows.Clear(); c.Rows.AddRange(keep);
		c.Rows.AddRange(ranked.Take(CacheKeep).Select(e => (key, e, now)));
	}

	static readonly object fileLock = new object();
	static Cache Load(string netKey) { lock (fileLock) { try { var f = CacheFile(netKey); return File.Exists(f) ? ParseCache(File.ReadAllText(f)) : new Cache(); } catch { return new Cache(); } } }
	static void Save(string netKey, Cache c) { lock (fileLock) { try { Directory.CreateDirectory(Dir); File.WriteAllText(CacheFile(netKey), FormatCache(c)); } catch { } } }
	static void Update(string netKey, Action<Cache> change) { lock (fileLock) { var c = Load(netKey); change(c); Save(netKey, c); } }

	/// <summary>The endpoints of this key failed on this network: the next connect scans it again (the network's SNI stays).</summary>
	internal static bool Forget(string uplinkId, string key)
	{
		bool had = false;
		Update(NetKey(uplinkId), c => { had = c.Rows.Any(r => r.Key == key); c.Rows.RemoveAll(r => r.Key == key); });
		return had;
	}
	/// <summary>SNI scans of this network use: the one find-sni found here, else aether's default.</summary>
	internal static string SniFor(string uplinkId) => Load(NetKey(uplinkId)).Sni ?? WarpscoutPlan.DefaultSni;

	internal sealed class KeyResult { internal string Key; internal List<string> Ranked = new List<string>(); internal bool FromCache; internal string Sni; internal string Best => Ranked.FirstOrDefault(); }
	internal sealed class Outcome
	{
		internal string Sni; internal string NetKey;
		internal readonly Dictionary<string, KeyResult> Keys = new Dictionary<string, KeyResult>();
		/// <summary>0.12.1: keys skipped this time (dead on this network).</summary>
		internal readonly List<string> Skipped = new List<string>();
		internal readonly List<string> Lines = new List<string>();
		/// <summary>The find-sni search this outcome started (null = none); tests and the CI wait on it.</summary>
		internal Task<string> SniSearch;
		internal KeyResult For(string key) => key != null && Keys.TryGetValue(key, out var r) && r.Ranked.Count > 0 ? r : null;
	}

	/// <summary>A scan job: key and its -target (null = warpscout's IPv4 masque-h2 pools).</summary>
	internal static List<(string Key, string Targets)> Jobs(IEnumerable<string> keys, IEnumerable<(string Cc, string Prefix)> nat64)
	{
		var l = new List<(string, string)>();
		foreach (var k in keys.Where(WarpscoutPlan.IsKey).Distinct().OrderBy(k => k, StringComparer.Ordinal))
		{
			if (k == "masque4") { l.Add((k, null)); continue; }
			var cc = k.Substring("masque-nat64-".Length);
			var pre = nat64?.FirstOrDefault(x => x.Cc == cc).Prefix;
			if (pre != null) l.Add((k, WarpscoutPlan.Nat64Targets(pre)));
		}
		return l;
	}

	static int sniSearching;

	/// <summary>Ensure a warpscout account (register once). false = none (the scan cannot run this time).</summary>
	internal static async Task<bool> EnsureAccountAsync(string exe, Outcome o, CancellationToken ct)
	{
		if (File.Exists(AccountFile)) return true;
		Directory.CreateDirectory(Dir);
		var r = await Run(exe, WarpscoutPlan.RegisterArgs(AccountFile), WarpscoutPlan.RegisterCapMs, ct, null).ConfigureAwait(false);
		bool ok = File.Exists(AccountFile);
		o.Lines.Add(ok ? "warpscout: new WARP account (MASQUE device) registered for scanning"
			: $"warpscout: registration failed (exit {r.Exit}{(r.TimedOut ? ", timed out" : "")}: {Tail(r.Err)}) — MASQUE engines scan by themselves");
		return ok;
	}

	static string Tail(string s)
	{
		var l = (s ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).LastOrDefault() ?? "";
		return l.Length > 160 ? l.Substring(0, 160) : l;
	}

	/// <summary>
	/// The whole warpscout step of one race: account → for each key, this network's cache or a scan (all scans at once) → cache.
	/// </summary>
	/// <param name="v6">IPv6 present? (NAT64 jobs are skipped without it); null = unknown, try them</param>
	/// <param name="turn">0.12.0-throttle: waits for this scanner's turn on the race's ScanGate before probing (cache hits never wait); null = at once</param>
	/// <param name="onKey">0.12.0-throttle: each key's result as soon as it is known (a cache hit at once, a scan when its job ends)</param>
	internal static async Task<Outcome> RunAsync(string exe, string uplinkId, IList<(string Key, string Targets)> jobs, int sample, int capMs, bool fresh, Task<bool> v6, CancellationToken ct,
		Func<CancellationToken, Task<IDisposable>> turn = null, Action<KeyResult> onKey = null, Func<int?> window = null)
	{
		var sw = Stopwatch.StartNew();
		var o = new Outcome { NetKey = NetKey(uplinkId) };
		var cache = Load(o.NetKey);
		o.Sni = cache.Sni ?? WarpscoutPlan.DefaultSni;
		long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		var toScan = new List<(string Key, string Targets)>();
		foreach (var j in jobs)
		{
			var hit = fresh ? new List<string>() : Fresh(cache, j.Key, now);
			if (hit.Count > 0) { var kc = o.Keys[j.Key] = new KeyResult { Key = j.Key, Ranked = hit, FromCache = true, Sni = o.Sni }; onKey?.Invoke(kc); o.Lines.Add($"warpscout {j.Key}: {hit.Count} endpoints from this network's last scan (no scan) → {hit[0]} (SNI {o.Sni})"); }
			else if (IsDead(cache, j.Key, now))
			{
				// 0.12.1: this key found nothing on this network again and again → no scan (the engine goes on with its own scan at once)
				var kd = o.Keys[j.Key] = new KeyResult { Key = j.Key, Sni = o.Sni }; onKey?.Invoke(kd); o.Skipped.Add(j.Key);
				var dd = cache.Dead[j.Key];
				o.Lines.Add($"warpscout {j.Key}: skipped — 0 passed in the last {dd.Zeros} scans on this network (SNI {o.Sni}); scanned again from {DateTimeOffset.FromUnixTimeSeconds(dd.At + (long)DeadMaxAge.TotalSeconds):yyyy-MM-dd HH:mm} UTC");
			}
			else toScan.Add(j);
		}
		if (toScan.Count == 0) return o;
		if (!File.Exists(exe)) { o.Lines.Add("warpscout: warpscout.exe missing — MASQUE engines scan by themselves"); return o; }
		if (!await EnsureAccountAsync(exe, o, ct).ConfigureAwait(false)) return o;
		bool hasV6 = true;
		if (toScan.Any(j => j.Targets != null) && v6 != null) { try { hasV6 = await v6.ConfigureAwait(false); } catch { hasV6 = true; } }
		var run = toScan.Where(j => j.Targets == null || hasV6).ToList();
		if (run.Count < toScan.Count) o.Lines.Add("warpscout: no IPv6 — MASQUE over NAT64 not scanned");
		bool noneAnywhere = false;
		var slot = turn == null || run.Count == 0 ? null : await turn(ct).ConfigureAwait(false);
		// 0.12.0-scan-window: ms left (from this scan's turn) to hand endpoints to the engines; null = no window (whole scan, as before)
		int? win = window?.Invoke(); var wsw = Stopwatch.StartNew();
		var tasks = run.Select(async j =>
		{
			var js = Stopwatch.StartNew();
			// 0.12.0-scan-window: proven endpoints go to the engine when EarlyEndpoints passed, or at the window's deadline with ≥ 1;
			// warpscout keeps scanning and its full result fills this network's cache
			var passed = new List<WarpscoutPlan.Ep>(); bool sent = false, past = false, over = false; var gl = new object();
			void Check()
			{
				KeyResult ek;
				lock (gl)
				{
					if (onKey == null || win == null || sent || over || !WarpscoutPlan.EarlyReady(passed.Count(x => !x.Torn), past)) return;
					sent = true; ek = new KeyResult { Key = j.Key, Ranked = WarpscoutPlan.EarlyRanked(passed), Sni = o.Sni };
				}
				lock (o) o.Lines.Add($"warpscout {j.Key}: {ek.Ranked.Count} endpoints passed data by {js.ElapsedMilliseconds / 1000.0:0.0} s → to the engine now ({ek.Best}; the scan goes on for this network's cache)");
				try { onKey(ek); } catch { }
			}
			if (win != null) _ = Task.Run(async () => { try { await Task.Delay((int)Math.Max(0, win.Value - wsw.ElapsedMilliseconds), ct).ConfigureAwait(false); } catch { return; } lock (gl) past = true; Check(); });
			var r = await Run(exe, WarpscoutPlan.ScanArgs(AccountFile, o.Sni, j.Targets == null ? sample : WarpscoutPlan.Nat64Sample, j.Targets), capMs, ct, line =>
			{
				var ep = WarpscoutPlan.ParseEndpointEvent(line);
				if (ep == null || ep.Torn) return;
				lock (gl) passed.Add(ep);
				Check();
			}).ConfigureAwait(false);
			bool early; lock (gl) { over = true; early = sent; }
			var res = WarpscoutPlan.ParseScan(r.Out);
			var kr = new KeyResult { Key = j.Key, Ranked = res?.Ranked ?? new List<string>(), Sni = o.Sni };
			lock (o)
			{
				o.Keys[j.Key] = kr;
				if (res == null) o.Lines.Add($"warpscout {j.Key}: no result (exit {r.Exit}{(r.TimedOut ? ", killed at its cap" : "")}: {Tail(r.Err)}) — {js.ElapsedMilliseconds / 1000.0:0.0} s");
				else o.Lines.Add($"warpscout {j.Key} ({WarpscoutPlan.Proto}, SNI {o.Sni}, -P): {res.Total} endpoints, {res.WorkingCount} passed data, {res.TornCount} torn down"
					+ (kr.Ranked.Count > 0 ? " → best " + string.Join(", ", res.Working.Where(w => kr.Ranked.Take(3).Contains(w.Endpoint)).OrderBy(w => kr.Ranked.IndexOf(w.Endpoint)).Select(w => w.ToString())) : " → none (engine scans by itself)")
					+ $" — {js.ElapsedMilliseconds / 1000.0:0.0} s");
				if (j.Key == "masque4" && res != null && res.Total > 0 && kr.Ranked.Count == 0) noneAnywhere = true;
			}
			if (kr.Ranked.Count > 0) Update(o.NetKey, c => { Put(c, j.Key, kr.Ranked, DateTimeOffset.UtcNow.ToUnixTimeSeconds()); MarkPassed(c, j.Key); });
			else if (res != null) Update(o.NetKey, c => MarkZero(c, j.Key, DateTimeOffset.UtcNow.ToUnixTimeSeconds())); // 0.12.1: results, none passed
			if (!early) onKey?.Invoke(kr); // 0.12.0-scan-window: an early hand-over already went to the engine
		}).ToList();
		try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch (OperationCanceledException) { throw; } catch { }
		finally { slot?.Dispose(); } // 0.12.0-throttle: the link is free for the next scanner
		// warpscout README «If nothing works» → MASQUE: find an SNI that passes this network's DPI (background; next connect uses it)
		// 0.12.1: not again on a network where it already found nothing (owner field logs: it never finds one)
		if (noneAnywhere && !SniSearchAllowed(Load(o.NetKey), DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
			o.Lines.Add($"warpscout: no MASQUE endpoint passed with SNI {o.Sni}; find-sni already found nothing on this network — not run again before {DateTimeOffset.FromUnixTimeSeconds(Load(o.NetKey).NoSniAt + (long)DeadMaxAge.TotalSeconds):yyyy-MM-dd HH:mm} UTC");
		else if (noneAnywhere && Interlocked.CompareExchange(ref sniSearching, 1, 0) == 0)
		{
			o.Lines.Add($"warpscout: no MASQUE endpoint passed with SNI {o.Sni} → find-sni -p {WarpscoutPlan.Proto} in the background (the next connect uses what it finds)");
			o.SniSearch = Task.Run(async () =>
			{
				try
				{
					var r = await Run(exe, WarpscoutPlan.FindSniArgs(AccountFile), WarpscoutPlan.FindSniCapMs, CancellationToken.None, null).ConfigureAwait(false);
					var sni = WarpscoutPlan.ParseFindSni(r.Out);
					if (sni != null) Update(o.NetKey, c => { c.Sni = sni; c.Rows.RemoveAll(x => true); c.Dead.Clear(); c.NoSniAt = 0; });
					else Update(o.NetKey, c => c.NoSniAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds()); // 0.12.1: found nothing on this network
					return sni;
				}
				catch { return null; }
				finally { Interlocked.Exchange(ref sniSearching, 0); }
			});
		}
		return o;
	}
}
