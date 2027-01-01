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
/// 0.12.0-free-configs: fetch + staged pick of «کانفیگ رایگان» (FreeConfig). Every outside effect goes through <see cref="Io"/> (real one in
/// Engines.cs, fakes in tools/freetest), so the stages, the time budget, the cache fallback and the history are testable without network.
/// </summary>
internal static class FreeConfigScan
{
	internal sealed class Io
	{
		/// <summary>GET url → body, or null on any failure / non-200 / timeout.</summary>
		internal Func<string, int, CancellationToken, Task<string>> Get;
		/// <summary>TCP connect (sni == null) or TCP + TLS handshake with this SNI → ms, -1 on failure.</summary>
		internal Func<string, int, string, int, CancellationToken, Task<int>> Handshake;
		/// <summary>Start xray with a config file (log name) → handle that stops it.</summary>
		internal Func<string, string, IDisposable> StartXray;
		/// <summary>Real HTTP request (Cloudflare trace) through a SOCKS port → (ms, loc) or (-1, null).</summary>
		internal Func<int, int, CancellationToken, Task<(int Ms, string Loc)>> Probe;
		/// <summary>256 KB download through a SOCKS port within ms → (bytes, ms).</summary>
		internal Func<int, int, CancellationToken, Task<(long Bytes, int Ms)>> Download;
		internal Func<long> Now = () => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		/// <summary>Folder of the list cache, history.txt and the scan config (…\RahVPN\id\free).</summary>
		internal string Dir;
		/// <summary>First stage-2 scan SOCKS port (0 = FreeConfig.ScanBasePort; SmartAi uses its own so Free + SmartAi can race).</summary>
		internal int ScanBasePort; internal string ScanId = "";
	}

	/// <summary>Hub settings + SmartAi flag of one pick (null = the existing country behaviour).</summary>
	internal sealed class PickOptions
	{
		internal FreeConfig.HubSettings Hub = FreeConfig.Hub(null, null, null, null);
		/// <summary>«کانفیگ رایگان هوشمند»: ignore free.list; meta &gt; google &gt; secure &gt; verified, clean-IP ranking (SmartAiPlan).</summary>
		internal bool SmartAi;
		/// <summary>Manual priority of this pick (smartai.priority; none = equal sampling, no source bonus).</summary>
		internal string Priority = SmartAiPlan.PriorityAi;
	}

	internal sealed class Outcome
	{
		internal readonly List<string> Lines = new();
		internal List<FreeConfig.Link> Ranked = new();
		/// <summary>Exit country / clean-IP score per Ranked entry (parallel lists; score 0 outside SmartAi).</summary>
		internal List<string> RankedLocs = new(); internal List<int> RankedScores = new();
		/// <summary>Failed pick: «code|detail» (E130–E133); Engines turns it into Err.Note.</summary>
		internal string Why;
		internal int Parsed, Reached, Tested, Verified, WrongExit, Measured;
		internal bool FromCache;
		internal string ExitLoc;
	}
	static string Why(string code, string detail) => code + "|" + detail;

	internal static string CacheFile(string dir, string file) => Path.Combine(dir, "list-" + file + ".txt");
	internal static string HistoryFile(string dir) => Path.Combine(dir, "history.txt");

	/// <summary>
	/// One Countries/ file: a fresh cache (&lt; CacheFresh) at once (refreshed in the background); otherwise raw GitHub, then the jsDelivr mirror
	/// after MirrorStaggerMs (raced), first body with a link wins, cached; nothing within timeoutMs → the cache of any age.
	/// </summary>
	internal static Task<(string Text, string Source)> FetchAsync(Io io, string file, int timeoutMs, CancellationToken ct, string mirror = "auto")
		=> FetchUrlsAsync(io, file, FreeConfig.CountryUrls(file, mirror), timeoutMs, ct);

	/// <summary>Same fetch/cache for a global source (its own cache file + mirror URLs).</summary>
	internal static async Task<(string Text, string Source)> FetchUrlsAsync(Io io, string file, string[] urls, int timeoutMs, CancellationToken ct)
	{
		var cf = CacheFile(io.Dir, file);
		string cached = null; long age = long.MaxValue;
		try { if (File.Exists(cf)) { cached = File.ReadAllText(cf); age = io.Now() - new DateTimeOffset(File.GetLastWriteTimeUtc(cf)).ToUnixTimeSeconds(); } } catch { }
		bool usable(string t) => t != null && FreeConfig.ListSizeOk(System.Text.Encoding.UTF8.GetByteCount(t)) && FreeConfig.ParseAll(t).Count > 0;
		if (usable(cached) && age >= 0 && age < (long)FreeConfig.CacheFresh.TotalSeconds)
		{
			_ = Task.Run(async () => { try { var t = await Race(io, urls, 15000, CancellationToken.None).ConfigureAwait(false); if (usable(t)) Save(cf, t); } catch { } });
			return (cached, "cache");
		}
		string got = null;
		// 0.12.0-free-route (field log 2026-12-22, AE / GR with no cache: E130 after the 2.1 s fetch of a 10 s scan): no cache → NoCacheFetchMs at least
		bool none = !usable(cached);
		Task<string> net = Race(io, urls, none ? Math.Max(timeoutMs, FreeConfig.NoCacheFetchMs) : timeoutMs, ct);
		try { got = await net.ConfigureAwait(false); } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
		if (usable(got)) { Save(cf, got); return (got, "net"); }
		// still nothing: keep loading in the background so the next connection has the list
		if (none) _ = Task.Run(async () => { try { var t = await Race(io, urls, FreeConfig.NoCacheBackgroundMs, CancellationToken.None).ConfigureAwait(false); if (usable(t)) Save(cf, t); } catch { } });
		return usable(cached) ? (cached, "stale-cache") : (null, null);
	}
	static void Save(string f, string t) { try { Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, t, new UTF8Encoding(false)); } catch { } }

	/// <summary>Mirrors raced: each starts MirrorStaggerMs after the previous; the first body with at least one link wins.</summary>
	static async Task<string> Race(Io io, string[] urls, int timeoutMs, CancellationToken ct)
	{
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(Math.Max(500, timeoutMs));
		// the next mirror starts after the stagger (at most a third of the time), or at once when the one before has already failed
		int stagger = Math.Min(FreeConfig.MirrorStaggerMs, Math.Max(200, timeoutMs / 3));
		var clock = Stopwatch.StartNew();
		var tasks = new List<Task<string>>();
		for (int k = 0; k < urls.Length; k++)
		{
			int i = k; var prev = i > 0 ? tasks[i - 1] : null;
			tasks.Add(Task.Run(async () =>
			{
				if (prev != null) await Task.WhenAny(prev, Task.Delay(stagger, cts.Token)).ConfigureAwait(false);
				cts.Token.ThrowIfCancellationRequested();
				return await io.Get(urls[i], Math.Max(300, timeoutMs - (int)clock.ElapsedMilliseconds), cts.Token).ConfigureAwait(false);
			}));
		}
		var left = tasks.ToList();
		while (left.Count > 0)
		{
			var done = await Task.WhenAny(left).ConfigureAwait(false);
			left.Remove(done);
			string body = null; try { body = await done.ConfigureAwait(false); } catch { }
			if (body != null && FreeConfig.ListSizeOk(System.Text.Encoding.UTF8.GetByteCount(body)) && FreeConfig.ParseAll(body).Count > 0) { cts.Cancel(); return body; }
		}
		return null;
	}

	/// <summary>The whole pick: lists → stage 1 → stage 2 → stage 3 → ranked configs (best first) for FreeConfig.EngineConfig.</summary>
	internal static Task<Outcome> RunAsync(Io io, string country, FreeConfig.Budget b, CancellationToken ct)
		=> RunAsync(io, country, b, ct, null);

	/// <summary>
	/// The pick with hub settings. Sources: SmartAi = meta &gt; google &gt; secure &gt; verified (weighted, free.list ignored);
	/// a hub list = that list (group-interleaved by protocol/country token); «country» = the existing Countries/ + global
	/// behaviour. free.protocol != all also fetches protocols/&lt;p&gt; and filters every parsed link; hysteria2/socks are an
	/// honest empty result. Validation stages and the exit-country check (FreeConfig.ExitOk) are unchanged for every source.
	/// </summary>
	internal static async Task<Outcome> RunAsync(Io io, string country, FreeConfig.Budget b, CancellationToken ct, PickOptions opt)
	{
		var o = new Outcome(); var clock = Stopwatch.StartNew();
		long now = io.Now();
		Directory.CreateDirectory(io.Dir);
		var hist = new Dictionary<string, FreeConfig.Hist>();
		try { if (File.Exists(HistoryFile(io.Dir))) hist = FreeConfig.LoadHistory(File.ReadAllLines(HistoryFile(io.Dir))); } catch { }
		string cc = FreeConfig.Country(country);
		var hub = opt?.Hub ?? FreeConfig.Hub(null, null, null, null);
		bool smart = opt?.SmartAi == true;
		string priority = SmartAiPlan.NormalizePriority(opt?.Priority);
		if (!hub.ProtocolSupported)
		{
			string note = FreeConfig.ProtocolNote(hub.Protocol);
			o.Lines.Add("کانفیگ رایگان: " + note);
			o.Why = Why(FreeConfig.FreeNoneWorked, note);
			return o;
		}
		// one fetched list → tagged, protocol-filtered links (grouped = equal sampling inside a single hub list)
		List<FreeConfig.Link> Prep(string text, string source, bool grouped)
		{
			var ls = FreeConfig.FilterProtocol(grouped ? FreeConfig.GroupInterleave(FreeConfig.ParseAll(text), int.MaxValue) : FreeConfig.ParseAll(text), hub.Protocol);
			foreach (var l in ls) l.Source = source;
			return ls;
		}
		Task<(string Text, string Source)> ProtoTask() => hub.Protocol == "all" ? null
			: FetchUrlsAsync(io, FreeConfig.ProtocolCacheId(hub.Protocol, hub.Format), FreeConfig.ProtocolUrls(hub.Protocol, hub.Format, hub.Mirror), b.FetchMs, ct);
		// ── lists ──
		List<FreeConfig.Link> links; int listCount; var srcs = new List<string>();
		if (smart)
		{
			var aiTask = Task.WhenAll(SmartAiPlan.AiLists.Select(id => FetchUrlsAsync(io, FreeConfig.HubCacheId(id, hub.Format),
				FreeConfig.HubUrls(id, hub.Format, hub.Mirror), b.FetchMs, ct)));
			var protoTask = ProtoTask();
			var fetchedAi = await aiTask.ConfigureAwait(false);
			var per = fetchedAi.Select((f, i) => Prep(f.Text, SmartAiPlan.AiLists[i], true)).ToList();
			var weights = SmartAiPlan.AiLists.Select(id => SmartAiPlan.SourceWeight(id, priority)).ToList(); // priority=none: equal
			srcs.AddRange(fetchedAi.Select(f => f.Source));
			if (protoTask != null)
			{
				var proto = await protoTask.ConfigureAwait(false);
				per.Add(Prep(proto.Text, "protocol", true)); weights.Add(1); srcs.Add(proto.Source);
			}
			// dra: the site's AI configs first — weighted sampling meta 4 : google 3 : secure 2 : verified 1
			// (manual priority=none removes that advantage: equal sampling)
			links = FreeConfig.MergeWeightedLists(per, weights, int.MaxValue);
			listCount = per.Count;
		}
		else if (!hub.IsCountry)
		{
			var hubTask = FetchUrlsAsync(io, FreeConfig.HubCacheId(hub.List, hub.Format), FreeConfig.HubUrls(hub.List, hub.Format, hub.Mirror), b.FetchMs, ct);
			var protoTask = ProtoTask();
			var fetchedHub = await hubTask.ConfigureAwait(false);
			srcs.Add(fetchedHub.Source);
			var primary = Prep(fetchedHub.Text, hub.List, true);
			if (protoTask != null)
			{
				var proto = await protoTask.ConfigureAwait(false);
				srcs.Add(proto.Source);
				links = FreeConfig.Interleave(new List<List<FreeConfig.Link>> { primary, Prep(proto.Text, "protocol", true) }, int.MaxValue);
				listCount = 2;
			}
			else { links = primary; listCount = 1; }
		}
		else
		{
			var files = FreeConfig.FilesFor(cc);
			// axis3: «خودکار» starts the global sources (Epodonios Sub1 + TGParse mixed) with the country lists, not after
			// them (one fetch wait, not two); a chosen country keeps its own list, globals only as a zero-list fallback
			// (today that case is a certain E130; the exact exit-country check in stage 2 still applies to global configs)
			var countryTask = Task.WhenAll(files.Select(f => FetchAsync(io, f, b.FetchMs, ct, hub.Mirror)));
			var globalTask = cc == "" ? Task.WhenAll(FreeConfig.GlobalSources.Select(g => FetchUrlsAsync(io, g.Id, g.Urls, b.FetchMs, ct))) : null;
			var protoTask = ProtoTask();
			var fetched = await countryTask.ConfigureAwait(false);
			var globals = globalTask != null ? await globalTask.ConfigureAwait(false)
				: cc == "" || fetched.All(f => FreeConfig.ParseAll(f.Text).Count == 0)
					? await Task.WhenAll(FreeConfig.GlobalSources.Select(g => FetchUrlsAsync(io, g.Id, g.Urls, b.FetchMs, ct))).ConfigureAwait(false)
					: Array.Empty<(string Text, string Source)>();
			// batch 1 (Android parity): lists in the fixed file order, sampled round-robin (FreeConfig.Interleave) — network arrival order never decides;
			// global lists join weighted 3:1 (FreeConfig.MergeWeighted), never flooding the country pool
			links = FreeConfig.MergeWeighted(fetched.Select(f => Prep(f.Text, "country", false)).ToList(),
				globals.Select(f => Prep(f.Text, "global", false)).ToList(), int.MaxValue);
			srcs.AddRange(fetched.Select(f => f.Source));
			listCount = files.Length + globals.Length;
			if (protoTask != null)
			{
				var proto = await protoTask.ConfigureAwait(false);
				srcs.Add(proto.Source);
				links = FreeConfig.Interleave(new List<List<FreeConfig.Link>> { links, Prep(proto.Text, "protocol", true) }, int.MaxValue);
				listCount++;
			}
		}
		o.FromCache = srcs.Any(s => s == "stale-cache");
		o.Parsed = links.Count;
		string src = string.Join("، ", srcs.Where(s => s != null).Distinct().Select(s => s == "net" ? "اینترنت" : s == "cache" ? "حافظه (تازه)" : "حافظهٔ قدیمی (دریافت نشد)"));
		o.Lines.Add(smart
			? $"کانفیگ رایگان هوشمند (meta > google > secure > verified • {hub.Describe()} • کشور {FreeConfig.Title(cc)}): {links.Count} کانفیگ از {listCount} فهرست ({(src == "" ? "هیچ" : src)}) در {clock.Elapsed.TotalSeconds:0.0} ثانیه"
			: $"کانفیگ رایگان ({FreeConfig.Title(cc)} • {hub.Describe()}): {links.Count} کانفیگ از {listCount} فهرست ({(src == "" ? "هیچ" : src)}) در {clock.Elapsed.TotalSeconds:0.0} ثانیه");
		if (links.Count == 0) { o.Why = Why(FreeConfig.FreeNoList, "فهرست کانفیگ‌ها دریافت نشد و حافظه‌ای هم نبود"); return o; }
		// previously working first, then the sampled order; pool capped
		var pool = links.Select((l, i) => (l, i)).OrderByDescending(x => FreeConfig.Bonus(hist, x.l.Key, now)).ThenBy(x => x.i).Take(Math.Min(FreeConfig.PoolCap, StabilityPlan.ScalePool(FreeConfig.PoolCap, StabilityPlan.CurrentScan))).Select(x => x.l).ToList();
		var (s1, s2, s3) = b.Split(b.TotalMs - (int)clock.ElapsedMilliseconds);

		// ── stage 1: TCP / TLS handshake, many at once ──
		var hs = new Dictionary<FreeConfig.Link, int>();
		using (var c1 = CancellationTokenSource.CreateLinkedTokenSource(ct))
		{
			c1.CancelAfter(s1);
			var gate = new SemaphoreSlim(FreeConfig.Stage1Parallel);
			int reached = 0;
			var jobs = pool.Select(l => Task.Run(async () =>
			{
				try
				{
					await gate.WaitAsync(c1.Token).ConfigureAwait(false);
					try
					{
						int ms = await io.Handshake(l.Host, l.Port, l.TlsSni, Math.Min(3000, s1), c1.Token).ConfigureAwait(false);
						lock (hs) hs[l] = ms;
						// «اسکن سریع»: enough reached for stage 2 → stage 1 ends now
						if (ms >= 0 && Interlocked.Increment(ref reached) >= b.Stage2Count && !b.Full) c1.Cancel();
					}
					finally { gate.Release(); }
				}
				catch { }
			})).ToList();
			try { await Task.WhenAll(jobs).ConfigureAwait(false); } catch { }
		}
		ct.ThrowIfCancellationRequested();
		Dictionary<FreeConfig.Link, int> hsSnap; lock (hs) hsSnap = new Dictionary<FreeConfig.Link, int>(hs);
		o.Reached = hsSnap.Count(kv => kv.Value >= 0);
		o.Lines.Add($"مرحلهٔ ۱ (دست‌دهی TCP/TLS): {o.Reached} از {hsSnap.Count} جواب دادند ({pool.Count} در صف، {s1 / 1000.0:0.#} ثانیه)");
		var orderAll = FreeConfig.Stage2Order(hsSnap.Keys, l => hsSnap[l], l => FreeConfig.Bonus(hist, l.Key, now), int.MaxValue);
		if (orderAll.Count == 0) { o.Why = Why(FreeConfig.FreeNoneReached, "هیچ سرور کانفیگ رایگانی از اینترنت شما جواب نداد"); SaveHistory(io, hist, now); return o; }
		// stage 2 in refill waves: a failed first wave no longer ends the pick while time/candidates remain
		int scanBase = io.ScanBasePort > 0 ? io.ScanBasePort : FreeConfig.ScanBasePort;
		string scanId = string.IsNullOrEmpty(io.ScanId) ? scanBase.ToString() : io.ScanId;
		var tested = new List<FreeConfig.Link>(); var resMap = new Dictionary<FreeConfig.Link, (int Ms, string Loc)>();
		int wantOk = smart ? SmartAiPlan.MaxAttempts : 1 + FreeConfig.Backups;
		long s2Deadline = clock.ElapsedMilliseconds + s2;
		IDisposable scan = null;
		try
		{
			for (int waveStart = 0; waveStart < orderAll.Count; waveStart += Math.Max(1, b.Stage2Count))
			{
				var wave = orderAll.Skip(waveStart).Take(Math.Max(1, b.Stage2Count)).ToList();
				int left = (int)(s2Deadline - clock.ElapsedMilliseconds);
				if (left < 500 && tested.Count > 0) break;
				left = Math.Max(500, left);
				var cfg = Path.Combine(io.Dir, "xray-scan-" + scanId + ".json");
				File.WriteAllText(cfg, FreeConfig.ScanConfig(wave, scanBase), new UTF8Encoding(false));
				try { scan?.Dispose(); } catch { }
				scan = io.StartXray(cfg, "xray-free-scan-" + scanId);
				var waveRes = new (int Ms, string Loc)[wave.Count];
				for (int i = 0; i < waveRes.Length; i++) waveRes[i] = (-1, null);
				int verifiedWave = 0;
				using (var c2 = CancellationTokenSource.CreateLinkedTokenSource(ct))
				{
					c2.CancelAfter(left);
					var jobs = wave.Select((l, i) => Task.Run(async () =>
					{
						try
						{
							for (int tr = 0; tr < 3 && !c2.IsCancellationRequested; tr++)
							{
								var tsw = Stopwatch.StartNew();
								var r = await io.Probe(scanBase + i, Math.Max(500, (int)(s2Deadline - clock.ElapsedMilliseconds)), c2.Token).ConfigureAwait(false);
								if (r.Ms >= 0) { waveRes[i] = r; break; }
								if (tsw.ElapsedMilliseconds > 1500) break;
								await Task.Delay(400, c2.Token).ConfigureAwait(false);
							}
							if (waveRes[i].Ms >= 0 && FreeConfig.ExitOk(cc, waveRes[i].Loc) && Interlocked.Increment(ref verifiedWave) >= wantOk && !b.Full) c2.Cancel();
						}
						catch { }
					})).ToList();
					try { await Task.WhenAll(jobs).ConfigureAwait(false); } catch { }
				}
				ct.ThrowIfCancellationRequested();
				for (int i = 0; i < wave.Count; i++) { tested.Add(wave[i]); resMap[wave[i]] = waveRes[i]; }
				int okSoFar = tested.Count(l => resMap[l].Ms >= 0 && FreeConfig.ExitOk(cc, resMap[l].Loc));
				o.Lines.Add($"مرحلهٔ ۲ موج {waveStart / Math.Max(1, b.Stage2Count) + 1}: {okSoFar} قبول از {tested.Count} آزموده");
				if (okSoFar > 0) break; // refill only when a whole wave failed
				if (clock.ElapsedMilliseconds >= s2Deadline) break;
			}
			var order = tested;
			var res2 = order.Select(l => resMap[l]).ToArray();
			var ok = new List<int>();
			for (int i = 0; i < order.Count; i++)
			{
				var r = res2[i];
				bool good = r.Ms >= 0 && FreeConfig.ExitOk(cc, r.Loc);
				if (r.Ms >= 0) o.Tested++;
				if (r.Ms >= 0 && !good) o.WrongExit++;
				if (r.Ms >= 0 || hsSnap[order[i]] >= 0 && b.Full) FreeConfig.Record(hist, order[i].Key, good, now);
				if (good) ok.Add(i);
			}
			o.Verified = ok.Count;
			o.Lines.Add($"مرحلهٔ ۲ (درخواست واقعی از داخل Xray + کشور خروج): {ok.Count} از {order.Count} قبول" + (o.WrongExit > 0 ? $"، {o.WrongExit} با خروجی کشور دیگر رد شد" : "")
				+ $" ({s2 / 1000.0:0.#} ثانیه)");
			if (ok.Count == 0)
			{
				o.Why = o.WrongExit > 0 && cc != "" ? Why(FreeConfig.FreeWrongExit, $"کانفیگ‌هایی که کار کردند خروجی {FreeConfig.Title(cc)} نداشتند؛ «خودکار» یا کشور دیگری را امتحان کنید")
					: Why(FreeConfig.FreeNoneWorked, "هیچ کانفیگ رایگانی از داخل Xray درخواست واقعی را جواب نداد");
				return o;
			}
			// ── stage 3: 256 KB download on the top few (SmartAi: top by preliminary clean-IP score, so a meta/google
			// candidate is measured even when a verified one answered faster) ──
			int Prelim(int i) => SmartAiPlan.CleanScore(order[i].Source, res2[i].Loc, order[i].Proto, res2[i].Ms,
				FreeConfig.Bonus(hist, order[i].Key, now), SmartAiPlan.AiClass.Unknown, 0, priority);
			var top = (smart ? ok.OrderByDescending(Prelim) : ok.OrderBy(i => res2[i].Ms - FreeConfig.Bonus(hist, order[i].Key, now)))
				.Take(b.RequireRealData ? int.MaxValue : b.Stage3Count).ToList();
			// stage 3 ports: single wave already maps i->scanBase+i; refill waves need a fresh scan xray over top
			bool remap = tested.Count > Math.Max(1, b.Stage2Count);
			if (remap) { try { scan?.Dispose(); } catch { }
			var cfg3 = Path.Combine(io.Dir, "xray-scan-" + scanId + ".json");
			File.WriteAllText(cfg3, FreeConfig.ScanConfig(top.Select(i => order[i]).ToList(), scanBase), new UTF8Encoding(false));
			scan = io.StartXray(cfg3, "xray-free-scan-" + scanId); }
			int s3ms = Math.Max(1000, b.TotalMs - (int)clock.ElapsedMilliseconds);
			var dl = new Dictionary<int, (long Bytes, int Ms)>();
			using (var c3 = CancellationTokenSource.CreateLinkedTokenSource(ct))
			{
				c3.CancelAfter(s3ms);
				var jobs = top.Select(i => Task.Run(async () =>
				{
					try { var r = await io.Download(scanBase + (remap ? top.IndexOf(i) : i), s3ms, c3.Token).ConfigureAwait(false); lock (dl) dl[i] = r; } catch { }
				})).ToList();
				try { await Task.WhenAll(jobs).ConfigureAwait(false); } catch { }
			}
			ct.ThrowIfCancellationRequested();
			o.Measured = dl.Count(kv => kv.Value.Bytes > 0);
			if (b.RequireRealData) { ok = ok.Where(i => dl.TryGetValue(i, out var dv) && dv.Bytes > 0).ToList(); o.Verified = ok.Count;
				if (ok.Count == 0) { o.Why = Why(FreeConfig.FreeNoneWorked, "اسکن مطمئن: هیچ کانفیگی دادهٔ واقعی (دانلود) رد نکرد"); return o; } }
			double Sc(int i) => dl.TryGetValue(i, out var d) ? FreeConfig.Score(res2[i].Ms, d.Bytes, d.Ms, FreeConfig.Bonus(hist, order[i].Key, now))
				: 1e6 + res2[i].Ms - FreeConfig.Bonus(hist, order[i].Key, now);
			if (smart)
			{
				// clean-IP ranking: meta/google first (FailoverOrder), then score; the AI probe in Engines may rotate further
				var cands = ok.Select(i => new SmartAiPlan.Cand
				{
					Link = order[i], Loc = res2[i].Loc,
					Score = SmartAiPlan.CleanScore(order[i].Source, res2[i].Loc, order[i].Proto, res2[i].Ms,
						FreeConfig.Bonus(hist, order[i].Key, now), SmartAiPlan.AiClass.Unknown,
						dl.TryGetValue(i, out var dd) ? Math.Max(0, FreeConfig.Score(0, dd.Bytes, dd.Ms, 0)) : 7000, priority),
				}).ToList();
				var fo = SmartAiPlan.FailoverOrder(cands, priority);
				o.Ranked = fo.Select(c => c.Link).ToList();
				o.RankedLocs = fo.Select(c => c.Loc).ToList();
				o.RankedScores = fo.Select(c => c.Score).ToList();
				o.ExitLoc = fo[0].Loc;
				o.Lines.Add("کانفیگ رایگان هوشمند: " + SmartAiPlan.Reason(fo[0].Source, fo[0].Loc, fo[0].Link.Proto, fo[0].Score, SmartAiPlan.AiClass.Unknown)
					+ $"؛ ترتیب جایگزینی: {string.Join("، ", fo.Take(SmartAiPlan.MaxAttempts).Select(c => c.Source + "/" + c.Loc))}");
			}
			else
			{
				var ranked = ok.OrderBy(Sc).ToList();
				o.Ranked = ranked.Select(i => order[i]).ToList();
				o.RankedLocs = ranked.Select(i => res2[i].Loc).ToList();
				o.RankedScores = ranked.Select(i => 0).ToList();
				o.ExitLoc = res2[ranked[0]].Loc;
			}
			o.Lines.Add($"مرحلهٔ ۳ (دانلود {RaceJudge.BwBytes / 1000} کیلوبایت): " + string.Join("، ", top.Select(i => $"{order[i].Proto} {order[i].Host} {res2[i].Loc} {res2[i].Ms} ms"
				+ (dl.TryGetValue(i, out var d) && d.Bytes > 0 ? $" {d.Bytes / 1000} KB/{d.Ms / 1000.0:0.0}s" : " دانلود نشد"))));
			o.Lines.Add($"بهترین: {o.Ranked[0].Proto} {o.Ranked[0].Host}:{o.Ranked[0].Port} (خروجی {o.ExitLoc}) + {Math.Min(FreeConfig.Backups, o.Ranked.Count - 1)} پشتیبان گرم؛ انتخاب در {clock.Elapsed.TotalSeconds:0.0} ثانیه");
			return o;
		}
		finally
		{
			try { scan?.Dispose(); } catch { }
			SaveHistory(io, hist, now);
		}
	}

	static readonly object HistLock = new object();
	static void SaveHistory(Io io, Dictionary<string, FreeConfig.Hist> hist, long now)
	{
		lock (HistLock) { try { string f = HistoryFile(io.Dir), tmp = f + "." + Guid.NewGuid().ToString("N") + ".tmp";
			File.WriteAllLines(tmp, FreeConfig.SaveHistory(hist, now)); File.Copy(tmp, f, true); File.Delete(tmp); } catch { } }
	}
}

/// <summary>0.12.0-free-configs stage 1: TCP connect, or TCP + TLS handshake with the config's SNI (certificate not checked; a TLS alert = it answered).</summary>
internal static class FreeProbe
{
	internal static async Task<int> HandshakeAsync(string host, int port, string sni, int timeoutMs, CancellationToken ct)
	{
		using var c = new System.Net.Sockets.TcpClient();
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(Math.Max(300, timeoutMs));
		using var reg = cts.Token.Register(() => { try { c.Close(); } catch { } });
		var sw = Stopwatch.StartNew();
		try
		{
			await c.ConnectAsync(host, port).ConfigureAwait(false);
			if (sni == null) return (int)sw.ElapsedMilliseconds;
			using var ssl = new System.Net.Security.SslStream(c.GetStream(), false, (a, b, d, e) => true);
			try { await ssl.AuthenticateAsClientAsync(sni, null, (System.Security.Authentication.SslProtocols)3072 | (System.Security.Authentication.SslProtocols)12288, false).ConfigureAwait(false); }
			catch (System.Security.Authentication.AuthenticationException) when (!cts.IsCancellationRequested) { }
			return cts.IsCancellationRequested ? -1 : (int)sw.ElapsedMilliseconds;
		}
		catch { return -1; }
	}

	/// <summary>
	/// Stage 2: real HTTP request (Cloudflare trace) through the config's SOCKS port → (ms to the «loc=» line, loc), or (-1, null). Stops
	/// reading once the loc line is complete (a proxy that is slow to pass on the server's close must not look slow).
	/// </summary>
	internal static async Task<(int Ms, string Loc)> TraceAsync(int port, int timeoutMs, CancellationToken ct)
	{
		using var c = new System.Net.Sockets.TcpClient();
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(Math.Max(300, timeoutMs));
		using var reg = cts.Token.Register(() => { try { c.Close(); } catch { } });
		var sw = Stopwatch.StartNew();
		try
		{
			await c.ConnectAsync("127.0.0.1", port).ConfigureAwait(false);
			var s = c.GetStream(); var b = new byte[4096];
			await s.WriteAsync(new byte[] { 5, 1, 0 }, 0, 3).ConfigureAwait(false);
			if (await ReadN(s, b, 2).ConfigureAwait(false) < 2 || b[1] != 0) return (-1, null);
			var host = Encoding.ASCII.GetBytes(FreeConfig.ProbeHost);
			var req = new List<byte> { 5, 1, 0, 3, (byte)host.Length }; req.AddRange(host); req.AddRange(new byte[] { 0, 80 });
			await s.WriteAsync(req.ToArray(), 0, req.Count).ConfigureAwait(false);
			if (await ReadN(s, b, 4).ConfigureAwait(false) < 4 || b[1] != 0) return (-1, null);
			int rest = b[3] == 1 ? 6 : b[3] == 4 ? 18 : -1;
			if (rest < 0) { if (await ReadN(s, b, 1).ConfigureAwait(false) < 1) return (-1, null); rest = b[0] + 2; }
			if (await ReadN(s, b, rest).ConfigureAwait(false) < rest) return (-1, null);
			var get = Encoding.ASCII.GetBytes($"GET {FreeConfig.ProbePath} HTTP/1.1\r\nHost: {FreeConfig.ProbeHost}\r\nUser-Agent: RahVPN\r\nConnection: close\r\n\r\n");
			await s.WriteAsync(get, 0, get.Length).ConfigureAwait(false);
			var sb = new StringBuilder(); int n;
			while (sb.Length < 8192 && (n = await s.ReadAsync(b, 0, b.Length).ConfigureAwait(false)) > 0)
			{
				sb.Append(Encoding.ASCII.GetString(b, 0, n));
				if (LocOf(sb.ToString()) is string loc) return ((int)sw.ElapsedMilliseconds, loc);
			}
			return (-1, null);
		}
		catch { return (-1, null); }
	}
	/// <summary>Country of a trace body once its «loc=XX» line has ended, else null.</summary>
	internal static string LocOf(string body)
	{
		int i = body.IndexOf("\nloc=", StringComparison.Ordinal); if (i < 0) return null;
		int e = body.IndexOf('\n', i + 5); if (e < 0) return null;
		var v = body.Substring(i + 5, e - i - 5).Trim();
		return v.Length == 0 ? null : v;
	}
	static async Task<int> ReadN(System.Net.Sockets.NetworkStream s, byte[] b, int n)
	{
		int got = 0, r;
		while (got < n && (r = await s.ReadAsync(b, got, n - got).ConfigureAwait(false)) > 0) got += r;
		return got;
	}
}
