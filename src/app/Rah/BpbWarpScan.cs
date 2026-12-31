using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.12.0-test: runtime of the BPB-Warp-Scanner port (logic and attribution in <see cref="BpbWarp"/>). Replaces the app's own
/// WireGuard handshake scan (EndpointScan «wg4»). Runs before the tunnel is up (BPB: «disconnect your VPN before scanning»).
/// Results are cached per network (uplink adapter id) for <see cref="CacheMaxAge"/>; a cached network connects with no scan at all
/// (BPB's usage: scan once, keep the endpoints). A new scan — with a NEW WARP registration, as BPB does per scan — runs when the
/// network has no fresh result, after a failed race (Candidate.FreshScan) or after the cached endpoints failed (<see cref="Forget"/>).
/// </summary>
internal static class BpbWarpScan
{
	internal static readonly TimeSpan CacheMaxAge = TimeSpan.FromDays(7);
	internal const int CacheKeep = 10;
	/// <summary>Starts xray (exe, args, log name) and returns its handle. The app sets this to its Proc (job object + log file).</summary>
	internal static Func<string, string, string, IDisposable> Start = (exe, args, name) =>
	{
		var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe) });
		return new Killer(p);
	};
	sealed class Killer : IDisposable
	{
		readonly Process p; internal Killer(Process p) { this.p = p; }
		public void Dispose() { try { if (!p.HasExited) p.Kill(); p.WaitForExit(3000); } catch { } try { p.Dispose(); } catch { } }
	}

	internal sealed class Outcome
	{
		internal BpbWarp.Account Account;
		internal List<BpbWarp.Result> Ranked = new List<BpbWarp.Result>();
		internal readonly List<string> Lines = new List<string>();
		internal bool FromCache; internal long Ms; internal int Scanned; internal string NetKey;
		/// <summary>0.12.0-scan-window: handed to the engine before the scan ended (what answered by then); the cache gets the full scan.</summary>
		internal bool Early;
		internal bool Usable => Account != null && Ranked.Count > 0;
		internal List<string> Endpoints => Ranked.Select(r => r.Endpoint).ToList();
	}

	static string Dir => Path.Combine(Paths.Root, "bpb-warp");
	internal static string NetKey(string uplinkId)
	{
		var k = new string((uplinkId ?? "").Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
		return k.Length == 0 ? "default" : k.Length > 64 ? k.Substring(0, 64) : k;
	}
	static string CacheFile(string netKey) => Path.Combine(Dir, netKey + ".txt");
	/// <summary>0.12.0-test: cache key of one NAT64 gateway's BPB endpoints on this network.</summary>
	internal static string Nat64NetKey(string uplinkId, string cc) => NetKey(uplinkId) + "-nat64-" + new string((cc ?? "").Where(char.IsLetterOrDigit).ToArray());

	// ── cache: account lines, then «ep|ms|loss», then «at=unix» ──
	internal static string FormatCache(BpbWarp.Account a, IEnumerable<BpbWarp.Result> ranked, long at) =>
		a.Save() + "\nat=" + at + "\n" + string.Join("\n", ranked.Take(CacheKeep).Select(r => "ep=" + r.Endpoint + "|" + r.Latency + "|" + r.Loss.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)));
	internal static Outcome ParseCache(string text, long now)
	{
		if (string.IsNullOrEmpty(text)) return null;
		var a = BpbWarp.Account.Load(string.Join("\n", text.Split('\n').Where(l => !l.StartsWith("ep=") && !l.StartsWith("at="))));
		var atLine = text.Split('\n').FirstOrDefault(l => l.StartsWith("at="));
		if (a == null || atLine == null || !long.TryParse(atLine.Substring(3).Trim(), out long at) || now - at > (long)CacheMaxAge.TotalSeconds) return null;
		var o = new Outcome { Account = a, FromCache = true };
		foreach (var l in text.Split('\n').Where(l => l.StartsWith("ep=")))
		{
			var p = l.Substring(3).Trim().Split('|');
			if (p.Length >= 2 && long.TryParse(p[1], out long ms)) o.Ranked.Add(new BpbWarp.Result { Endpoint = p[0], Latency = ms, Loss = p.Length > 2 && double.TryParse(p[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double ls) ? ls : 0 });
		}
		return o.Ranked.Count > 0 ? o : null;
	}

	/// <summary>The cached endpoints of this network failed (engine never connected / route cut): next connect scans again.</summary>
	internal static bool Forget(string uplinkId) => ForgetKey(NetKey(uplinkId));
	/// <summary>0.12.0-test: one NAT64 gateway's BPB endpoints of this network failed → only that gateway scans again.</summary>
	internal static bool Forget(string uplinkId, string nat64Cc) => ForgetKey(Nat64NetKey(uplinkId, nat64Cc));
	static bool ForgetKey(string key)
	{
		if (ScanPlan.SkipCacheChange(NetWatch.ForeignVpnName())) return false; // foreign VPN active: not this network's verdict
		try { var f = CacheFile(key); if (!File.Exists(f)) return false; File.Delete(f); return true; } catch { return false; }
	}
	static void WriteCache(string key, BpbWarp.Account acc, IEnumerable<BpbWarp.Result> ranked)
	{
		if (ScanPlan.SkipCacheChange(NetWatch.ForeignVpnName())) return;
		try { File.WriteAllText(CacheFile(key), FormatCache(acc, ranked, DateTimeOffset.UtcNow.ToUnixTimeSeconds())); } catch { }
	}

	/// <summary>Cached result for this network or null.</summary>
	internal static Outcome Cached(string uplinkId) => CachedKey(NetKey(uplinkId));
	/// <summary>Cached result for this network and NAT64 gateway or null.</summary>
	internal static Outcome Cached(string uplinkId, string nat64Cc) => CachedKey(Nat64NetKey(uplinkId, nat64Cc));
	static Outcome CachedKey(string key)
	{
		try { var f = CacheFile(key); return File.Exists(f) ? ParseCache(File.ReadAllText(f), DateTimeOffset.UtcNow.ToUnixTimeSeconds()) : null; }
		catch { return null; }
	}

	/// <summary>Last registration (any network) — used only if a new registration fails, so a scan can still run.</summary>
	static string AccountFile => Path.Combine(Dir, "last-account.txt");

	// ── BPB warp.go: register a new WARP account ──
	internal static async Task<BpbWarp.Account> RegisterAsync(CancellationToken ct, string url = BpbWarp.RegUrl, int timeoutMs = 5000)
	{
		var priv = new byte[32]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(priv);
		priv[0] &= 248; priv[31] &= 127; priv[31] |= 64;
		string pub = Convert.ToBase64String(WgHandshake.PublicKey(priv)), privB = Convert.ToBase64String(priv);
		using var h = new HttpClientHandler { UseProxy = false };
		using var c = new HttpClient(h) { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
		var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(BpbWarp.RegBody(pub, DateTime.UtcNow), Encoding.UTF8, "application/json") };
		req.Headers.TryAddWithoutValidation("User-Agent", BpbWarp.RegUserAgent);
		using var resp = await c.SendAsync(req, ct).ConfigureAwait(false);
		if ((int)resp.StatusCode >= 400) return null;
		return BpbWarp.ParseReg(await resp.Content.ReadAsStringAsync().ConfigureAwait(false), privB);
	}

	// ── BPB network.go checkNetworkStats() ──
	internal static async Task<BpbWarp.NetStats> NetworkAsync(CancellationToken ct, string url = null, int capMs = BpbWarp.NetTestCapMs)
	{
		url ??= "http://" + BpbWarp.NetTestHost + BpbWarp.NetTestPath;
		var lat = new long[BpbWarp.NetTestCount]; for (int i = 0; i < lat.Length; i++) lat[i] = -1;
		using var cap = CancellationTokenSource.CreateLinkedTokenSource(ct); cap.CancelAfter(capMs);
		try { ServicePointManager.FindServicePoint(new Uri(url)).ConnectionLimit = Math.Max(BpbWarp.NetTestConcurrency, 2); } catch { }
		using var h = new HttpClientHandler { UseProxy = false };
		using var c = new HttpClient(h) { Timeout = TimeSpan.FromMilliseconds(BpbWarp.NetTestTimeoutMs) };
		using var gate = new SemaphoreSlim(BpbWarp.NetTestConcurrency);
		var tasks = Enumerable.Range(0, BpbWarp.NetTestCount).Select(async i =>
		{
			try { await gate.WaitAsync(cap.Token).ConfigureAwait(false); } catch { return; }
			try
			{
				var sw = Stopwatch.StartNew();
				using var r = await c.SendAsync(new HttpRequestMessage(HttpMethod.Head, url), cap.Token).ConfigureAwait(false);
				if (r.StatusCode == HttpStatusCode.NoContent) lat[i] = sw.ElapsedMilliseconds;
			}
			catch { }
			finally { gate.Release(); }
		}).ToList();
		try { await Task.WhenAll(tasks).ConfigureAwait(false); } catch { }
		ct.ThrowIfCancellationRequested();
		return BpbWarp.Network(lat);
	}

	/// <summary>One real-delay try: HEAD http://www.gstatic.com/generate_204 through the HTTP inbound (BPB: 2 s, 204 only). ms or -1.</summary>
	internal static async Task<long> ProbeAsync(int port, CancellationToken ct, string host = BpbWarp.ProbeHost, string path = BpbWarp.ProbePath, int timeoutMs = BpbWarp.ProbeTimeoutMs)
	{
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(timeoutMs);
		using var tc = new TcpClient(AddressFamily.InterNetwork);
		using var reg = cts.Token.Register(() => { try { tc.Close(); } catch { } });
		var sw = Stopwatch.StartNew();
		try
		{
			await tc.ConnectAsync(IPAddress.Loopback, port).ConfigureAwait(false);
			var s = tc.GetStream();
			var q = BpbWarp.ProxyHead(host, path);
			await s.WriteAsync(q, 0, q.Length, cts.Token).ConfigureAwait(false);
			var buf = new byte[256]; int n = 0;
			while (n < buf.Length)
			{
				int k = await s.ReadAsync(buf, n, buf.Length - n, cts.Token).ConfigureAwait(false);
				if (k <= 0) break; n += k;
				if (Array.IndexOf(buf, (byte)'\n', 0, n) >= 0) break;
			}
			var line = Encoding.ASCII.GetString(buf, 0, n).Split('\n')[0];
			return BpbWarp.Is204(line) && !cts.IsCancellationRequested ? sw.ElapsedMilliseconds : -1;
		}
		catch { return -1; }
	}

	internal static readonly int[] PlainBases = { 31080, 41080, 51080, 36080 };
	/// <summary>0.12.0-test: the NAT64 scan runs at the same time as the plain one (own xray) → its own port ranges (plain ≤ 1000 ports).</summary>
	internal static readonly int[] Nat64Bases = { 33080, 43080, 53080, 38080 };
	internal static int FreeBase(int count) => FreeBase(count, PlainBases);
	internal static int FreeBase(int count, int[] bases)
	{
		foreach (var b in bases)
		{
			if (b + count >= 65535) continue;
			bool ok = true;
			foreach (int p in new[] { b, b + count / 2, b + count - 1 })
			{
				try { var l = new TcpListener(IPAddress.Loopback, p); l.Start(); l.Stop(); } catch { ok = false; break; }
			}
			if (ok) return b;
		}
		return bases[0];
	}

	static async Task<bool> WaitListeningAsync(int port, int maxMs, CancellationToken ct)
	{
		var sw = Stopwatch.StartNew();
		while (sw.ElapsedMilliseconds < maxMs)
		{
			try { using var t = new TcpClient(); var c = t.ConnectAsync(IPAddress.Loopback, port); if (await Task.WhenAny(c, Task.Delay(200, ct)).ConfigureAwait(false) == c && t.Connected) return true; } catch { }
			await Task.Delay(100, ct).ConfigureAwait(false);
		}
		return false;
	}

	/// <summary>
	/// The whole BPB scan: registration ∥ network test → one xray with all endpoints → real-delay tries on BPB's schedule → rank.
	/// </summary>
	/// <param name="count">endpoints to scan (BpbWarp.CountFor)</param>
	/// <param name="fresh">ignore this network's cache</param>
	/// <param name="turn">0.12.0-throttle: waits for this scanner's turn on the race's ScanGate before probing (a cache hit never waits); null = at once</param>
	internal static async Task<Outcome> RunAsync(string xrayExe, string uplinkId, int count, bool fresh, CancellationToken ct, string regUrl = BpbWarp.RegUrl, string netUrl = null, Func<int, int> probePortFor = null,
		Func<CancellationToken, Task<IDisposable>> turn = null, Func<int?> window = null, Action<Outcome> onEarly = null)
	{
		var sw = Stopwatch.StartNew();
		string key = NetKey(uplinkId);
		if (!fresh && Cached(uplinkId) is Outcome cached)
		{
			cached.NetKey = key; cached.Ms = sw.ElapsedMilliseconds;
			cached.Lines.Add($"BPB-Warp-Scanner: {cached.Ranked.Count} endpoints from this network's last scan (no scan) → best {cached.Ranked[0].Endpoint} ({cached.Ranked[0].Latency} ms)");
			return cached;
		}
		var o = new Outcome { NetKey = key };
		if (!File.Exists(xrayExe)) { o.Lines.Add("BPB-Warp-Scanner: xray.exe missing — WireGuard falls back to the engine's own scan"); return o; }
		Directory.CreateDirectory(Dir);
		using var slot = turn == null ? null : await turn(ct).ConfigureAwait(false); // 0.12.0-throttle: network test + scan only in this scanner's turn
		sw.Restart(); // the scan's own time (not its wait for a turn)
		int? win = window?.Invoke(); // 0.12.0-scan-window: ms left to hand endpoints over (from this scan's turn); null = no window
		var (acc, net) = await PrepareAsync(o.Lines, regUrl, netUrl, ct, win).ConfigureAwait(false);
		if (acc == null) { o.Ms = sw.ElapsedMilliseconds; return o; }
		o.Account = acc;
		var (fc, fr) = Fitted(count, net.Retries, win, sw.ElapsedMilliseconds, o.Lines);
		var eps = BpbWarp.Generate(fc, true, false, new Random());
		Action<List<BpbWarp.Result>, long> early = onEarly == null || win == null ? null : (part, ms) =>
		{
			lock (o.Lines) o.Lines.Add($"BPB-Warp-Scanner: {part.Count} endpoints answered by {(sw.ElapsedMilliseconds) / 1000.0:0.0} s → to the engine now (best {part[0].Endpoint} {part[0].Latency} ms; the scan goes on for this network's cache)");
			// 0.13.0-test2: scans are cancelled at the pick now → what the engine got is this network's cache (the full scan may never end)
			WriteCache(key, acc, part);
			onEarly(new Outcome { Account = acc, Ranked = part, NetKey = key, Early = true, Scanned = eps.Count, Ms = sw.ElapsedMilliseconds });
		};
		var res = await ProbeAllAsync(xrayExe, eps, acc, fr, PlainBases, "scan.json", "xray-bpb-scan", o.Lines, ct, probePortFor,
			Deadline(win, sw.ElapsedMilliseconds), early == null ? null : new[] { (Func<int, bool>)(_ => true) }, early == null ? null : new[] { early }).ConfigureAwait(false);
		if (res == null) { o.Ms = sw.ElapsedMilliseconds; return o; }
		o.Ranked = BpbWarp.Rank(res); o.Scanned = eps.Count; o.Ms = sw.ElapsedMilliseconds;
		o.Lines.Add($"BPB-Warp-Scanner: {eps.Count} endpoints (noise {BpbWarp.NoiseType} {BpbWarp.NoisePacket} B, {BpbWarp.NoiseDelay} ms ×{BpbWarp.NoiseCount}), {o.Ranked.Count} answered"
			+ (o.Ranked.Count > 0 ? $" → best {string.Join(", ", o.Ranked.Take(3).Select(r => $"{r.Endpoint} {r.Latency} ms/{r.Loss:0.#}%"))}" : " → none (engine scans by itself)") + $" — {o.Ms / 1000.0:0.0} s");
		if (o.Ranked.Count > 0) WriteCache(key, acc, o.Ranked);
		return o;
	}

	/// <summary>BPB's per-scan start: a NEW WARP registration ∥ the network test (retries 3/5/7). Last registration if the API fails.</summary>
	static async Task<(BpbWarp.Account, BpbWarp.NetStats)> PrepareAsync(List<string> lines, string regUrl, string netUrl, CancellationToken ct, int? window = null)
	{
		// 0.12.0-scan-window: inside a scan window the registration and the network test get a share of it (BpbWarp.RegTimeoutFor / NetCapFor)
		int regMs = BpbWarp.RegTimeoutFor(window), netMs = BpbWarp.NetCapFor(window);
		var regTask = Task.Run(async () => { try { return await RegisterAsync(ct, regUrl, regMs).ConfigureAwait(false); } catch { return null; } });
		var netTask = Task.Run(async () => { try { return await NetworkAsync(ct, netUrl, netMs).ConfigureAwait(false); } catch (OperationCanceledException) { throw; } catch { return BpbWarp.Network(new long[0]); } });
		var acc = await regTask.ConfigureAwait(false);
		bool newReg = acc != null;
		if (acc != null) { try { File.WriteAllText(AccountFile, acc.Save()); } catch { } }
		else { try { acc = File.Exists(AccountFile) ? BpbWarp.Account.Load(File.ReadAllText(AccountFile)) : null; } catch { } }
		var net = await netTask.ConfigureAwait(false);
		lines.Add($"BPB-Warp-Scanner: network {net.Verdict} (median {net.Median} ms, jitter {net.Jitter:0.0} ms, loss {net.Loss:0.#}% of {net.Total}) → {net.Retries} tries per endpoint"
			+ (newReg ? " • new WARP registration" : acc != null ? " • WARP registration failed → last registration" : " • WARP registration failed"));
		return (acc, net);
	}

	/// <summary>One xray with every endpoint (BPB buildConfig), real-delay tries on BPB's schedule; scores per endpoint, null if xray did not start.</summary>
	/// <summary>
	/// 0.12.0-scan-window: count / tries fitted into the window left after the registration + network test (BpbWarp.Fit), logged when cut.
	/// </summary>
	static (int, int) Fitted(int count, int retries, int? win, long usedMs, List<string> lines)
	{
		if (win == null) return (count, retries);
		int probeMs = (int)Math.Max(0, win.Value - usedMs - BpbWarp.XrayStartMs);
		var (c, r) = BpbWarp.Fit(count, retries, probeMs);
		if (c != count || r != retries)
			lines.Add($"BPB-Warp-Scanner: scan window {win.Value / 1000.0:0.0} s → {c} endpoints × {r} tries (was {count} × {retries}) so the endpoints reach the engine before the pick");
		return (c, r);
	}
	/// <summary>0.12.0-scan-window: ms after xray is up at which what answered goes to the engine (null = no window).</summary>
	static int? Deadline(int? win, long usedMs) => win == null ? (int?)null : (int)Math.Max(0, win.Value - usedMs - BpbWarp.XrayStartMs);

	/// <param name="deadlineMs">0.12.0-scan-window: from probe start, when each group's endpoints that answered go to its engine (≥ 1); null = none</param>
	/// <param name="groupOf">0.12.0-scan-window: which endpoint index belongs to each group (one per NAT64 gateway; plain = one group)</param>
	/// <param name="onEarly">0.12.0-scan-window: per group, called once with the partial ranking (BpbWarp.EarlyReady), never after the scan ended</param>
	static async Task<BpbWarp.Result[]> ProbeAllAsync(string xrayExe, IList<string> eps, BpbWarp.Account acc, int retries, int[] bases, string cfgName, string logName, List<string> lines, CancellationToken ct, Func<int, int> probePortFor,
		int? deadlineMs = null, IList<Func<int, bool>> groupOf = null, IList<Action<List<BpbWarp.Result>, long>> onEarly = null)
	{
		int basePort = FreeBase(eps.Count, bases);
		var cfg = Path.Combine(Dir, cfgName);
		File.WriteAllText(cfg, BpbWarp.ScanConfig(eps, acc, true, basePort), new UTF8Encoding(false));
		IDisposable xr = null;
		var res = new BpbWarp.Result[eps.Count];
		try
		{
			xr = Start(xrayExe, $"run -c \"{cfg}\"", logName);
			if (!await WaitListeningAsync(probePortFor?.Invoke(basePort) ?? basePort, 5000, ct).ConfigureAwait(false)) { lines.Add($"BPB-Warp-Scanner: xray did not start (log {logName}.log)"); return null; }
			var t0 = Stopwatch.StartNew();
			// 0.12.0-scan-window: every try starts Pending; each finished try (and the deadline) may hand a group's partial ranking over
			var all = eps.Select(_ => Enumerable.Repeat(BpbWarp.Pending, retries).ToArray()).ToList();
			int groups = onEarly?.Count ?? 0; var sent = new bool[groups]; bool past = false, over = false; var gl = new object();
			void Check()
			{
				if (groups == 0) return;
				for (int g = 0; g < groups; g++)
				{
					List<BpbWarp.Result> part;
					lock (gl)
					{
						if (over || sent[g]) continue;
						var idx = Enumerable.Range(0, eps.Count).Where(k => groupOf[g](k)).ToList();
						part = BpbWarp.Partial(idx.Select(k => eps[k]).ToList(), idx.Select(k => (long[])all[k].Clone()).ToList());
						if (!BpbWarp.EarlyReady(part.Count, past)) continue;
						sent[g] = true;
					}
					try { onEarly[g](part, t0.ElapsedMilliseconds); } catch { }
				}
			}
			var timer = deadlineMs == null || groups == 0 ? null : Task.Run(async () => { try { await Task.Delay(deadlineMs.Value, ct).ConfigureAwait(false); } catch { return; } lock (gl) past = true; Check(); });
			var jobs = eps.Select(async (ep, i) =>
			{
				var tries = all[i];
				var inner = Enumerable.Range(0, retries).Select(async t =>
				{
					int wait = BpbWarp.StartMs(i, t) - (int)t0.ElapsedMilliseconds;
					if (wait > 0) await Task.Delay(wait, ct).ConfigureAwait(false);
					int port = probePortFor?.Invoke(basePort + i) ?? basePort + i;
					long v = await ProbeAsync(port, ct).ConfigureAwait(false);
					lock (gl) tries[t] = v;
					if (v >= 0) Check();
				}).ToList();
				await Task.WhenAll(inner).ConfigureAwait(false);
				lock (gl) res[i] = BpbWarp.Score(ep, tries);
			}).ToList();
			await Task.WhenAll(jobs).ConfigureAwait(false);
			lock (gl) over = true; // the full result goes out the normal way from here
		}
		finally { try { xr?.Dispose(); } catch { } }
		return res;
	}

	/// <summary>0.12.0-test: BPB results of WireGuard over NAT64, one per gateway (country code).</summary>
	internal sealed class Nat64Outcome
	{
		internal readonly Dictionary<string, Outcome> ByCc = new Dictionary<string, Outcome>();
		internal readonly List<string> Lines = new List<string>();
		internal long Ms;
		internal Outcome For(string cc) => cc != null && ByCc.TryGetValue(cc, out var o) && o.Usable ? o : null;
	}

	/// <summary>
	/// 0.12.0-test: the BPB scan for WireGuard over NAT64 — the same method as <see cref="RunAsync"/> (new registration ∥ network test,
	/// one xray, Iran noise, real delay through WireGuard on BPB's schedule, rank by average latency) with BPB's endpoints embedded in
	/// each gateway's /96 (BpbWarp.GenerateNat64), interleaved over the gateways. Each gateway has its own cache on this network; only
	/// gateways without a fresh cache are scanned. No IPv6 → nothing (NAT64 needs IPv6).
	/// </summary>
	/// <param name="turn">0.12.0-throttle: waits for this scanner's turn on the race's ScanGate before probing (cached gateways never wait); null = at once</param>
	/// <param name="onGateway">0.12.0-throttle: each gateway's result as soon as it is known (a cached gateway at once)</param>
	internal static async Task<Nat64Outcome> RunNat64Async(string xrayExe, string uplinkId, IList<(string Cc, string Prefix)> gateways, int perGateway, bool fresh,
		Task<bool> v6, CancellationToken ct, string regUrl = BpbWarp.RegUrl, string netUrl = null, Func<int, int> probePortFor = null,
		Func<CancellationToken, Task<IDisposable>> turn = null, Action<string, Outcome> onGateway = null, Func<int?> window = null)
	{
		var sw = Stopwatch.StartNew();
		var r = new Nat64Outcome();
		var todo = new List<(string Cc, string Prefix)>();
		foreach (var g in gateways)
		{
			if (!fresh && Cached(uplinkId, g.Cc) is Outcome c)
			{
				c.NetKey = Nat64NetKey(uplinkId, g.Cc); r.ByCc[g.Cc] = c; onGateway?.Invoke(g.Cc, c);
				r.Lines.Add($"BPB-Warp-Scanner NAT64 {g.Cc}: {c.Ranked.Count} endpoints from this network's last scan (no scan) → best {c.Ranked[0].Endpoint} ({c.Ranked[0].Latency} ms)");
			}
			else todo.Add(g);
		}
		if (todo.Count == 0) { r.Ms = sw.ElapsedMilliseconds; return r; }
		bool hasV6 = true;
		if (v6 != null) { try { hasV6 = await v6.ConfigureAwait(false); } catch (OperationCanceledException) { throw; } catch { hasV6 = false; } }
		if (!hasV6) { r.Lines.Add("BPB-Warp-Scanner NAT64: no IPv6 on this network — WireGuard over NAT64 not scanned"); r.Ms = sw.ElapsedMilliseconds; return r; }
		if (!File.Exists(xrayExe)) { r.Lines.Add("BPB-Warp-Scanner NAT64: xray.exe missing — WireGuard over NAT64 falls back to the engine's own scan"); r.Ms = sw.ElapsedMilliseconds; return r; }
		Directory.CreateDirectory(Dir);
		using var slot = turn == null ? null : await turn(ct).ConfigureAwait(false); // 0.12.0-throttle: network test + scan only in this scanner's turn
		sw.Restart(); // the scan's own time (not its wait for a turn)
		int? win = window?.Invoke(); // 0.12.0-scan-window
		var (acc, net) = await PrepareAsync(r.Lines, regUrl, netUrl, ct, win).ConfigureAwait(false);
		if (acc == null) { r.Ms = sw.ElapsedMilliseconds; return r; }
		var rnd = new Random();
		var (fc, fr) = Fitted(perGateway * todo.Count, net.Retries, win, sw.ElapsedMilliseconds, r.Lines);
		int per = Math.Max(1, fc / Math.Max(1, todo.Count));
		var tagged = BpbPlan.Interleave(todo.Select(g => (g.Cc, BpbWarp.GenerateNat64(g.Prefix, per, rnd))).ToList());
		var early = onGateway == null || win == null ? null : todo.Select(g => (Action<List<BpbWarp.Result>, long>)((part, ms) =>
		{
			lock (r.Lines) r.Lines.Add($"BPB-Warp-Scanner NAT64 {g.Cc}: {part.Count} endpoints answered by {sw.ElapsedMilliseconds / 1000.0:0.0} s → to the engine now (best {part[0].Endpoint} {part[0].Latency} ms; the scan goes on for this network's cache)");
			onGateway(g.Cc, new Outcome { Account = acc, NetKey = Nat64NetKey(uplinkId, g.Cc), Ranked = part, Early = true, Ms = sw.ElapsedMilliseconds });
		})).ToList();
		var groupOf = todo.Select(g => (Func<int, bool>)(k => tagged[k].Cc == g.Cc)).ToList();
		var res = await ProbeAllAsync(xrayExe, tagged.Select(x => x.Endpoint).ToList(), acc, fr, Nat64Bases, "scan-nat64.json", "xray-bpb-nat64-scan", r.Lines, ct, probePortFor,
			Deadline(win, sw.ElapsedMilliseconds), early == null ? null : groupOf, early).ConfigureAwait(false);
		r.Ms = sw.ElapsedMilliseconds;
		if (res == null) return r;
		long at = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		foreach (var g in todo)
		{
			var mine = Enumerable.Range(0, tagged.Count).Where(i => tagged[i].Cc == g.Cc).Select(i => res[i]);
			var o = new Outcome { Account = acc, NetKey = Nat64NetKey(uplinkId, g.Cc), Ranked = BpbWarp.Rank(mine), Scanned = tagged.Count(x => x.Cc == g.Cc), Ms = r.Ms };
			r.ByCc[g.Cc] = o; onGateway?.Invoke(g.Cc, o);
			r.Lines.Add($"BPB-Warp-Scanner NAT64 {g.Cc}: {o.Scanned} endpoints in {g.Prefix}/96, {o.Ranked.Count} answered"
				+ (o.Ranked.Count > 0 ? $" → best {string.Join(", ", o.Ranked.Take(3).Select(x => $"{x.Endpoint} {x.Latency} ms/{x.Loss:0.#}%"))}" : " → none (engine scans by itself)") + $" — {r.Ms / 1000.0:0.0} s");
			if (o.Ranked.Count > 0) WriteCache(o.NetKey, acc, o.Ranked);
		}
		return r;
	}
}
