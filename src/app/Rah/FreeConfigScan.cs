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
		/// <summary>
		/// 0.12.2-pro-panels: first SOCKS port of the stage-2 scan xray (one per config). «کانفیگ‌های BPB» has its own range (BpbPanel.ScanBasePort)
		/// so it never shares ports with a free-config scan; a busy range moves up (FreeConfig.PickScanBase).
		/// </summary>
		internal int ScanBase = FreeConfig.ScanBasePort;
		/// <summary>Is this local TCP port free? null = a real bind check on 127.0.0.1.</summary>
		internal Func<int, bool> PortFree;
		/// <summary>Folder of the list cache, history.txt and the scan config (…\RahVPN\id\free).</summary>
		internal string Dir;
	}

	internal sealed class Outcome
	{
		internal readonly List<string> Lines = new();
		internal List<FreeConfig.Link> Ranked = new();
		/// <summary>Failed pick: «code|detail» (E130–E133); Engines turns it into Err.Note.</summary>
		internal string Why;
		internal int Parsed, Reached, Tested, Verified, WrongExit, Measured;
		internal bool FromCache;
		internal string ExitLoc;
		/// <summary>0.12.2-pro-panels: every config with a real outcome (stage 1 no answer, stage 2 answer / no answer / wrong exit): Ms -1 = failed, Why = reason.</summary>
		internal readonly List<(FreeConfig.Link Link, int Ms, string Loc, string Why)> Tried = new();
	}
	static string Why(string code, string detail) => code + "|" + detail;

	internal static string CacheFile(string dir, string file) => Path.Combine(dir, "list-" + file + ".txt");
	internal static string HistoryFile(string dir) => Path.Combine(dir, "history.txt");

	/// <summary>
	/// One Countries/ file: a fresh cache (&lt; CacheFresh) at once (refreshed in the background); otherwise raw GitHub, then the jsDelivr mirror
	/// after MirrorStaggerMs (raced), first body with a link wins, cached; nothing within timeoutMs → the cache of any age.
	/// </summary>
	internal static async Task<(string Text, string Source)> FetchAsync(Io io, string file, int timeoutMs, CancellationToken ct)
	{
		var cf = CacheFile(io.Dir, file);
		string cached = null; long age = long.MaxValue;
		try { if (File.Exists(cf)) { cached = File.ReadAllText(cf); age = io.Now() - new DateTimeOffset(File.GetLastWriteTimeUtc(cf)).ToUnixTimeSeconds(); } } catch { }
		bool usable(string t) => t != null && FreeConfig.ParseAll(t).Count > 0;
		if (usable(cached) && age >= 0 && age < (long)FreeConfig.CacheFresh.TotalSeconds)
		{
			_ = Task.Run(async () => { try { var t = await Race(io, file, 15000, CancellationToken.None).ConfigureAwait(false); if (usable(t)) Save(cf, t); } catch { } });
			return (cached, "cache");
		}
		string got = null;
		// 0.12.0-free-route (field log 2026-12-22, AE / GR with no cache: E130 after the 2.1 s fetch of a 10 s scan): no cache → NoCacheFetchMs at least
		bool none = !usable(cached);
		Task<string> net = Race(io, file, none ? Math.Max(timeoutMs, FreeConfig.NoCacheFetchMs) : timeoutMs, ct);
		try { got = await net.ConfigureAwait(false); } catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
		if (usable(got)) { Save(cf, got); return (got, "net"); }
		// still nothing: keep loading in the background so the next connection has the list
		if (none) _ = Task.Run(async () => { try { var t = await Race(io, file, FreeConfig.NoCacheBackgroundMs, CancellationToken.None).ConfigureAwait(false); if (usable(t)) Save(cf, t); } catch { } });
		return usable(cached) ? (cached, "stale-cache") : (null, null);
	}
	static void Save(string f, string t) { try { Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllText(f, t, new UTF8Encoding(false)); } catch { } }

	/// <summary>Mirrors raced: each starts MirrorStaggerMs after the previous; the first body with at least one link wins.</summary>
	static async Task<string> Race(Io io, string file, int timeoutMs, CancellationToken ct)
	{
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(Math.Max(500, timeoutMs));
		var urls = FreeConfig.Urls(file);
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
			if (body != null && FreeConfig.ParseAll(body).Count > 0) { cts.Cancel(); return body; }
		}
		return null;
	}

	/// <summary>The whole pick: lists → stage 1 → stage 2 → stage 3 → ranked configs (best first) for FreeConfig.EngineConfig.</summary>
	/// <param name="given">0.12.2-pro-panels: the links to test instead of the Countries/ lists (Mode.Bpb: the user's saved BPB configs); no fetch.</param>
	/// <param name="tries">0.12.2-pro-panels: stage-2 tries per config while each failure is quick (BPB: BpbPanel.ProbeTries).</param>
	internal static async Task<Outcome> RunAsync(Io io, string country, FreeConfig.Budget b, CancellationToken ct, IList<FreeConfig.Link> given = null, int tries = 3)
	{
		var o = new Outcome(); var clock = Stopwatch.StartNew();
		long now = io.Now();
		Directory.CreateDirectory(io.Dir);
		var hist = new Dictionary<string, FreeConfig.Hist>();
		try { if (File.Exists(HistoryFile(io.Dir))) hist = FreeConfig.LoadHistory(File.ReadAllLines(HistoryFile(io.Dir))); } catch { }
		string cc = FreeConfig.Country(country);
		// ── lists ──
		var files = given != null ? new string[0] : FreeConfig.FilesFor(cc);
		var fetched = await Task.WhenAll(files.Select(f => FetchAsync(io, f, b.FetchMs, ct))).ConfigureAwait(false);
		var links = new List<FreeConfig.Link>(); var keys = new HashSet<string>();
		if (given != null) foreach (var l in given) if (l != null && keys.Add(l.Key)) links.Add(l);
		foreach (var (text, _) in fetched) foreach (var l in FreeConfig.ParseAll(text)) if (keys.Add(l.Key)) links.Add(l);
		o.FromCache = fetched.Any(f => f.Source == "stale-cache");
		o.Parsed = links.Count;
		string src = string.Join("، ", fetched.Select(f => f.Source).Where(s => s != null).Distinct().Select(s => s == "net" ? "اینترنت" : s == "cache" ? "حافظه (تازه)" : "حافظهٔ قدیمی (دریافت نشد)"));
		if (given != null) o.Lines.Add($"کانفیگ‌های BPB: {links.Count} کانفیگ ذخیره‌شده");
		else o.Lines.Add($"کانفیگ رایگان ({FreeConfig.Title(cc)}): {links.Count} کانفیگ از {files.Length} فهرست ({(src == "" ? "هیچ" : src)}) در {clock.Elapsed.TotalSeconds:0.0} ثانیه");
		if (links.Count == 0) { o.Why = Why(FreeConfig.FreeNoList, "فهرست کانفیگ‌ها دریافت نشد و حافظه‌ای هم نبود"); return o; }
		// previously working first, then file order; pool capped
		var pool = links.Select((l, i) => (l, i)).OrderByDescending(x => FreeConfig.Bonus(hist, x.l.Key, now)).ThenBy(x => x.i).Take(FreeConfig.PoolCap).Select(x => x.l).ToList();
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
		foreach (var kv in hsSnap) if (kv.Value < 0) o.Tried.Add((kv.Key, -1, null, "دست‌دهی TCP/TLS جواب نداد: " + FreeProbe.HsText(kv.Value)));
		// 0.12.2-ui (Q1): the stage-1 line says why the others failed («علت: 5× نام سرور پیدا نشد (DNS)، 3× در مهلت جوابی نیامد»)
		var hsWhy = FreeProbe.HsSummary(hsSnap.Values);
		o.Lines.Add($"مرحلهٔ ۱ (دست‌دهی TCP/TLS): {o.Reached} از {hsSnap.Count} جواب دادند ({pool.Count} در صف، {s1 / 1000.0:0.#} ثانیه)" + (hsWhy == "" ? "" : $"؛ علت جواب نگرفتن: {hsWhy}"));
		var order = FreeConfig.Stage2Order(hsSnap.Keys, l => hsSnap[l], l => FreeConfig.Bonus(hist, l.Key, now), b.Stage2Count);
		if (order.Count == 0) { o.Why = Why(FreeConfig.FreeNoneReached, "هیچ سرور کانفیگ رایگانی از اینترنت شما جواب نداد"); SaveHistory(io, hist, now); return o; }

		// ── stage 2: real HTTP request through xray, exit-country check ──
		var cfg = Path.Combine(io.Dir, "xray-scan.json");
		// 0.12.2-pro-panels: a scan port still held (an old scan xray, another program) made every probe of this scan hit the wrong process
		int scanBase = FreeConfig.PickScanBase(io.ScanBase, order.Count, io.PortFree ?? FreeConfig.PortFreeNow);
		if (scanBase != io.ScanBase) o.Lines.Add($"   پورت‌های اسکن {io.ScanBase}… گرفته بود؛ اسکن روی {scanBase}…");
		File.WriteAllText(cfg, FreeConfig.ScanConfig(order, scanBase), new UTF8Encoding(false));
		var res2 = new (int Ms, string Loc)[order.Count];
		for (int i = 0; i < res2.Length; i++) res2[i] = (-1, null);
		var why2 = new string[order.Count]; // 0.12.2-pro-panels: last failure code of each config (FreeProbe.Fail)
		IDisposable scan = null;
		try
		{
			scan = io.StartXray(cfg, "xray-free-scan");
			int s2End = (int)clock.ElapsedMilliseconds + s2;
			int verified = 0, enoughStop = 0; // enoughStop: stage 2 ended early with enough configs (the probes cut then did not fail)
			using (var c2 = CancellationTokenSource.CreateLinkedTokenSource(ct))
			{
				c2.CancelAfter(s2);
				var jobs = order.Select((l, i) => Task.Run(async () =>
				{
					try
					{
						for (int tr = 0; tr < tries && !c2.IsCancellationRequested; tr++)
						{
							var tsw = Stopwatch.StartNew();
							var r = await io.Probe(scanBase + i, Math.Max(500, s2End - (int)clock.ElapsedMilliseconds), c2.Token).ConfigureAwait(false);
							if (r.Ms >= 0) { res2[i] = r; break; }
							if (FreeProbe.IsFail(r.Loc) && Volatile.Read(ref enoughStop) == 0) why2[i] = r.Loc;
							// a quick refusal is usually xray still starting: try again shortly; a slow failure is the config
							if (tsw.ElapsedMilliseconds > 1500) break;
							await Task.Delay(400, c2.Token).ConfigureAwait(false);
						}
						if (res2[i].Ms >= 0 && FreeConfig.ExitOk(cc, res2[i].Loc) && Interlocked.Increment(ref verified) >= 1 + FreeConfig.Backups && !b.Full) { Volatile.Write(ref enoughStop, 1); c2.Cancel(); }
					}
					catch { }
				})).ToList();
				try { await Task.WhenAll(jobs).ConfigureAwait(false); } catch { }
			}
			ct.ThrowIfCancellationRequested();
			var ok = new List<int>();
			for (int i = 0; i < order.Count; i++)
			{
				var r = res2[i];
				bool good = r.Ms >= 0 && FreeConfig.ExitOk(cc, r.Loc);
				if (r.Ms >= 0) o.Tested++;
				if (r.Ms >= 0 && !good) o.WrongExit++;
				// only real answers change the history (a config not reached in the time left is not «failed»)
				if (r.Ms >= 0 || hsSnap[order[i]] >= 0 && b.Full) FreeConfig.Record(hist, order[i].Key, good, now);
				o.Tried.Add((order[i], good ? r.Ms : -1, r.Loc, good ? null : r.Ms >= 0 ? "خروجی " + r.Loc : "از داخل Xray جواب نداد" + (FreeProbe.WhyText(why2[i]) is string wt ? $" ({wt})" : "")));
				if (good) ok.Add(i);
			}
			o.Verified = ok.Count;
			o.Lines.Add($"مرحلهٔ ۲ (درخواست واقعی از داخل Xray + کشور خروج): {ok.Count} از {order.Count} قبول" + (o.WrongExit > 0 ? $"، {o.WrongExit} با خروجی کشور دیگر رد شد" : "")
				+ $" ({s2 / 1000.0:0.#} ثانیه)");
			// 0.12.2-pro-panels (owner field log 18:26: stage 2 0/8, nothing said why): the failure kinds of stage 2, counted
			if (FreeConfigScan.WhySummary(why2.Where((w, i) => res2[i].Ms < 0 && (w != null || enoughStop == 0))) is string ws) o.Lines.Add("   علت جواب نگرفتن مرحلهٔ ۲: " + ws);
			if (ok.Count == 0)
			{
				o.Why = o.WrongExit > 0 && cc != "" ? Why(FreeConfig.FreeWrongExit, $"کانفیگ‌هایی که کار کردند خروجی {FreeConfig.Title(cc)} نداشتند؛ «خودکار» یا کشور دیگری را امتحان کنید")
					: Why(FreeConfig.FreeNoneWorked, "هیچ کانفیگ رایگانی از داخل Xray درخواست واقعی را جواب نداد");
				return o;
			}
			// ── stage 3: 256 KB download on the top few ──
			var top = ok.OrderBy(i => res2[i].Ms - FreeConfig.Bonus(hist, order[i].Key, now)).Take(b.Stage3Count).ToList();
			int s3ms = Math.Max(1000, b.TotalMs - (int)clock.ElapsedMilliseconds);
			var dl = new Dictionary<int, (long Bytes, int Ms)>();
			using (var c3 = CancellationTokenSource.CreateLinkedTokenSource(ct))
			{
				c3.CancelAfter(s3ms);
				var jobs = top.Select(i => Task.Run(async () =>
				{
					try { var r = await io.Download(scanBase + i, s3ms, c3.Token).ConfigureAwait(false); lock (dl) dl[i] = r; } catch { }
				})).ToList();
				try { await Task.WhenAll(jobs).ConfigureAwait(false); } catch { }
			}
			ct.ThrowIfCancellationRequested();
			o.Measured = dl.Count(kv => kv.Value.Bytes > 0);
			double Sc(int i) => dl.TryGetValue(i, out var d) ? FreeConfig.Score(res2[i].Ms, d.Bytes, d.Ms, FreeConfig.Bonus(hist, order[i].Key, now))
				: 1e6 + res2[i].Ms - FreeConfig.Bonus(hist, order[i].Key, now);
			var ranked = ok.OrderBy(Sc).ToList();
			o.Ranked = ranked.Select(i => order[i]).ToList();
			o.ExitLoc = res2[ranked[0]].Loc;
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

	/// <summary>0.12.2-pro-panels: «n× text، …» of the failure codes (FreeProbe.Fail) of stage 2, most frequent first; null when none.</summary>
	internal static string WhySummary(IEnumerable<string> codes)
	{
		var g = (codes ?? new string[0]).Select(c => FreeProbe.WhyText(c) ?? (c == null ? "بی‌جواب" : null)).Where(t => t != null).GroupBy(t => t).OrderByDescending(x => x.Count()).ThenBy(x => x.Key, StringComparer.Ordinal).ToList();
		return g.Count == 0 ? null : string.Join("، ", g.Select(x => $"{x.Count()}× {x.Key}"));
	}

	static void SaveHistory(Io io, Dictionary<string, FreeConfig.Hist> hist, long now)
	{
		try { File.WriteAllLines(HistoryFile(io.Dir), FreeConfig.SaveHistory(hist, now)); } catch { }
	}
}

/// <summary>0.12.0-free-configs stage 1: TCP connect, or TCP + TLS handshake with the config's SNI (certificate not checked; a TLS alert = it answered).</summary>
internal static class FreeProbe
{
	// ── 0.12.2-ui (Q1, owner log: stage 1 «0 از 8» right after a disconnect, no reason): why a stage-1 handshake failed, as its negative result ──
	/// <summary>No answer in time (also: cancelled).</summary>
	internal const int HsTimeout = -1;
	/// <summary>The server name did not resolve (DNS not ready / blocked).</summary>
	internal const int HsDns = -2;
	/// <summary>The server refused the TCP connection.</summary>
	internal const int HsRefused = -3;
	/// <summary>No route: network / host unreachable, network down (the adapter / routes not ready).</summary>
	internal const int HsRoute = -4;
	/// <summary>TCP connected but the TLS handshake was cut (reset / closed before any answer).</summary>
	internal const int HsTls = -5;
	/// <summary>Any other error.</summary>
	internal const int HsOther = -6;
	/// <summary>The failure kind of an exception of the TCP connect (tls = false) or after it, in the TLS handshake (tls = true); cancelled = timeout.</summary>
	internal static int KindOf(Exception ex, bool tls, bool cancelled)
	{
		if (cancelled) return HsTimeout;
		var se = ex as System.Net.Sockets.SocketException ?? ex?.InnerException as System.Net.Sockets.SocketException;
		if (se != null)
			switch (se.SocketErrorCode)
			{
				case System.Net.Sockets.SocketError.HostNotFound: case System.Net.Sockets.SocketError.NoData: case System.Net.Sockets.SocketError.TryAgain: return HsDns;
				case System.Net.Sockets.SocketError.ConnectionRefused: return HsRefused;
				case System.Net.Sockets.SocketError.NetworkUnreachable: case System.Net.Sockets.SocketError.HostUnreachable: case System.Net.Sockets.SocketError.NetworkDown: return HsRoute;
				case System.Net.Sockets.SocketError.TimedOut: return HsTimeout;
			}
		return tls ? HsTls : HsOther; // after the TCP connect every other error cut the TLS handshake
	}
	/// <summary>Persian text of a stage-1 result below 0.</summary>
	internal static string HsText(int ms) => ms < HsOther ? HsText(HsOther) : ms switch
	{
		HsDns => "نام سرور پیدا نشد (DNS)",
		HsRefused => "سرور اتصال را رد کرد",
		HsRoute => "مسیر شبکه آماده نبود",
		HsTls => "دست‌دهی TLS قطع شد",
		HsOther => "خطای دیگر",
		_ => "در مهلت جوابی نیامد",
	};
	/// <summary>Counts of the stage-1 failure kinds for the «مرحلهٔ ۱» line, most first: «3× نام سرور پیدا نشد (DNS)، 1× …»; "" when none failed.</summary>
	internal static string HsSummary(IEnumerable<int> results)
	{
		var g = (results ?? new int[0]).Where(x => x < 0).GroupBy(x => x < HsOther ? HsOther : x).OrderByDescending(x => x.Count()).ThenByDescending(x => x.Key);
		return string.Join("، ", g.Select(x => $"{x.Count()}× {HsText(x.Key)}"));
	}

	internal static async Task<int> HandshakeAsync(string host, int port, string sni, int timeoutMs, CancellationToken ct)
	{
		using var c = new System.Net.Sockets.TcpClient();
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(Math.Max(300, timeoutMs));
		using var reg = cts.Token.Register(() => { try { c.Close(); } catch { } });
		var sw = Stopwatch.StartNew();
		bool tls = false;
		try
		{
			await c.ConnectAsync(host, port).ConfigureAwait(false);
			if (sni == null) return (int)sw.ElapsedMilliseconds;
			tls = true;
			using var ssl = new System.Net.Security.SslStream(c.GetStream(), false, (a, b, d, e) => true);
			try { await ssl.AuthenticateAsClientAsync(sni, null, (System.Security.Authentication.SslProtocols)3072 | (System.Security.Authentication.SslProtocols)12288, false).ConfigureAwait(false); }
			catch (System.Security.Authentication.AuthenticationException) when (!cts.IsCancellationRequested) { }
			return cts.IsCancellationRequested ? HsTimeout : (int)sw.ElapsedMilliseconds;
		}
		catch (Exception ex) { return KindOf(ex, tls, cts.IsCancellationRequested); }
	}

	/// <summary>
	/// 0.12.2-pro-panels (owner field log 18:26, «کانفیگ‌های BPB» stage 2 0/8 with stage 1 8/8): why a probe through a SOCKS port got no answer,
	/// carried in the Loc of a failed probe as «!code» so the log / the «انتخاب کانفیگ» row says which side failed:
	/// socks = nothing listens on the local scan port (xray did not start or the port belongs to another process), xray = xray refused the
	/// SOCKS request, closed = the server side closed without an answer (wrong UUID / password / path, a blocked or over-quota worker),
	/// timeout = no answer in time (dead proxy IP, filtered route), http NNN = an HTTP answer that is not the expected one.
	/// </summary>
	internal static string Fail(string code) => "!" + code;
	internal static bool IsFail(string loc) => loc != null && loc.StartsWith("!", StringComparison.Ordinal);
	/// <summary>Persian text of a failure code (Fail), null when <paramref name="loc"/> is not one.</summary>
	internal static string WhyText(string loc)
	{
		if (!IsFail(loc)) return null;
		var parts = loc.Substring(1).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Select(One).Distinct();
		var t = string.Join("؛ ", parts);
		return t.Length == 0 ? null : t;
		static string One(string c) => c.StartsWith("204:", StringComparison.Ordinal) ? "204 گوگل: " + One(c.Substring(4)) : c.StartsWith("trace:", StringComparison.Ordinal) ? "trace کلادفلر: " + One(c.Substring(6))
			: c == "socks" ? "Xray اسکن روی پورت محلی در دسترس نبود" : c == "xray" ? "Xray درخواست را رد کرد"
			: c == "closed" ? "سرور اتصال را بی‌جواب بست" : c == "timeout" ? "در مهلت جوابی نیامد"
			: c.StartsWith("http ", StringComparison.Ordinal) ? "جواب HTTP " + c.Substring(5) : c;
	}

	/// <summary>
	/// HTTP GET http://host/path through a SOCKS5 port (no auth) → ms once <paramref name="enough"/> says the answer so far is complete (the
	/// connection is not read to its end: a BPB worker never closes it), else (-1, body so far, failure code for Fail).
	/// </summary>
	internal static async Task<(int Ms, string Body, string Why)> SocksGetAsync(int port, string host, string path, int timeoutMs, CancellationToken ct, Func<string, bool> enough, int max = 8192)
	{
		using var c = new System.Net.Sockets.TcpClient();
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(Math.Max(300, timeoutMs));
		using var reg = cts.Token.Register(() => { try { c.Close(); } catch { } });
		var sw = Stopwatch.StartNew();
		bool local = false; var sb = new StringBuilder();
		try
		{
			await c.ConnectAsync("127.0.0.1", port).ConfigureAwait(false);
			local = true;
			var s = c.GetStream(); var b = new byte[4096];
			await s.WriteAsync(new byte[] { 5, 1, 0 }, 0, 3).ConfigureAwait(false);
			if (await ReadN(s, b, 2).ConfigureAwait(false) < 2 || b[1] != 0) return (-1, "", "xray");
			var h = Encoding.ASCII.GetBytes(host);
			var req = new List<byte> { 5, 1, 0, 3, (byte)h.Length }; req.AddRange(h); req.AddRange(new byte[] { 0, 80 });
			await s.WriteAsync(req.ToArray(), 0, req.Count).ConfigureAwait(false);
			if (await ReadN(s, b, 4).ConfigureAwait(false) < 4) return (-1, "", cts.IsCancellationRequested ? "timeout" : "closed");
			if (b[1] != 0) return (-1, "", "xray");
			int rest = b[3] == 1 ? 6 : b[3] == 4 ? 18 : -1;
			if (rest < 0) { if (await ReadN(s, b, 1).ConfigureAwait(false) < 1) return (-1, "", "closed"); rest = b[0] + 2; }
			if (await ReadN(s, b, rest).ConfigureAwait(false) < rest) return (-1, "", "closed");
			var get = Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: {host}\r\nUser-Agent: RahVPN\r\nConnection: close\r\n\r\n");
			await s.WriteAsync(get, 0, get.Length).ConfigureAwait(false);
			int n;
			while (sb.Length < max && (n = await s.ReadAsync(b, 0, b.Length).ConfigureAwait(false)) > 0)
			{
				sb.Append(Encoding.ASCII.GetString(b, 0, n));
				if (enough(sb.ToString())) return ((int)sw.ElapsedMilliseconds, sb.ToString(), null);
				if (Odd(sb) is string odd) return (-1, sb.ToString(), odd); // a 403 / 5xx will not turn into the answer: fail now (the worker keeps the socket open)
			}
			return (-1, sb.ToString(), Odd(sb) ?? (cts.IsCancellationRequested ? "timeout" : sb.Length > 0 ? "http " + Status(sb.ToString()) : "closed"));
		}
		catch { return (-1, sb.ToString(), Odd(sb) ?? (!local ? "socks" : cts.IsCancellationRequested ? "timeout" : sb.Length > 0 ? "http " + Status(sb.ToString()) : "closed")); } // a local connect never takes long: not done = nothing listens (Windows retries a refused one ~2 s)
	}
	/// <summary>An answer whose status line is not 200 (a BPB worker that answers 403 / 5xx and keeps the socket open) → «http NNN», else null.</summary>
	static string Odd(StringBuilder sb) { var t = sb.ToString(); return t.StartsWith("HTTP/", StringComparison.Ordinal) && t.Contains("\r\n") && Status(t) != "200" ? "http " + Status(t) : null; }
	static string Status(string t) { int e = t.IndexOf("\r\n", StringComparison.Ordinal); var line = e > 0 ? t.Substring(0, e) : t; return line.Split(' ').ElementAtOrDefault(1) ?? "?"; }

	/// <summary>
	/// Stage 2: real HTTP request (Cloudflare trace) through the config's SOCKS port → (ms to the «loc=» line, loc), or (-1, «!code», see Fail).
	/// Stops reading once the loc line is complete (a proxy that is slow to pass on the server's close must not look slow).
	/// </summary>
	internal static async Task<(int Ms, string Loc)> TraceAsync(int port, int timeoutMs, CancellationToken ct)
	{
		var r = await SocksGetAsync(port, FreeConfig.ProbeHost, FreeConfig.ProbePath, timeoutMs, ct, t => LocOf(t) != null).ConfigureAwait(false);
		return r.Ms >= 0 ? (r.Ms, LocOf(r.Body)) : (-1, Fail(r.Why));
	}
	/// <summary>
	/// 0.12.2-pro-panels: non-Cloudflare check through a SOCKS port — HTTP GET http://www.gstatic.com/generate_204 → ms when the answer is
	/// «204», else -1. Through a BPB worker a Cloudflare-hosted target (the trace) is reached only via BPB's proxy IP; this one shows the
	/// config itself works.
	/// </summary>
	internal static async Task<int> Gen204Async(int port, int timeoutMs, CancellationToken ct) => (await Gen204WhyAsync(port, timeoutMs, ct).ConfigureAwait(false)).Ms;
	/// <summary>Gen204Async with the failure code (Fail) when it did not get its 204.</summary>
	internal static async Task<(int Ms, string Why)> Gen204WhyAsync(int port, int timeoutMs, CancellationToken ct)
	{
		var r = await SocksGetAsync(port, Gen204Host, Gen204Path, timeoutMs, ct, t => t.IndexOf("\r\n", StringComparison.Ordinal) > 0, 4096).ConfigureAwait(false);
		if (r.Ms < 0) return (-1, r.Why);
		var st = Status(r.Body);
		return st == "204" ? (r.Ms, null) : (-1, "http " + st);
	}
	/// <summary>
	/// 0.12.2-pro-panels (owner field log 18:26): stage 2 / «آزمون» of a BPB config = the non-Cloudflare 204 decides pass / fail, the Cloudflare
	/// trace only adds the exit country when BPB's proxy IP answers (else the exit is <paramref name="workerLoc"/>, the worker's own egress);
	/// both failing → (-1, «!204-code|trace-code») so the log tells a dead config from a dead proxy IP.
	/// </summary>
	internal static async Task<(int Ms, string Loc)> BpbProbeAsync(int port, int timeoutMs, string workerLoc, CancellationToken ct)
	{
		string gw = null;
		var r = await BpbAsync(TraceAsync, async (p, m, c) => { var g = await Gen204WhyAsync(p, m, c).ConfigureAwait(false); gw = g.Why; return g.Ms; }, port, timeoutMs, workerLoc, ct).ConfigureAwait(false);
		if (r.Ms >= 0) return r;
		var tw = IsFail(r.Loc) ? r.Loc.Substring(1) : null;
		return (-1, Fail("204:" + (gw ?? "timeout") + (tw != null ? "|trace:" + tw : "")));
	}
	internal const string Gen204Host = "www.gstatic.com", Gen204Path = "/generate_204";

	/// <summary>
	/// 0.12.2-pro-panels: stage-2 / engine check of a BPB config: the Cloudflare trace (exit country) and the non-Cloudflare 204 at once. The trace
	/// wins when it answers; a 204 alone counts after a short wait for the trace (exit = <paramref name="workerLoc"/>, the worker's Cloudflare egress).
	/// </summary>
	internal static async Task<(int Ms, string Loc)> BpbAsync(Func<int, int, CancellationToken, Task<(int Ms, string Loc)>> trace, Func<int, int, CancellationToken, Task<int>> gen204,
		int port, int timeoutMs, string workerLoc, CancellationToken ct, int graceMs = 2500)
	{
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		var sw = Stopwatch.StartNew();
		var t = trace(port, timeoutMs, cts.Token);
		var g = gen204(port, timeoutMs, cts.Token);
		try
		{
			var first = await Task.WhenAny(t, g).ConfigureAwait(false);
			if (first == t && t.Result.Ms >= 0) { cts.Cancel(); return t.Result; }
			int ms = await g.ConfigureAwait(false);
			if (ms < 0) { var tr = await t.ConfigureAwait(false); return tr; }
			int left = Math.Max(0, Math.Min(graceMs, timeoutMs - (int)sw.ElapsedMilliseconds));
			if (await Task.WhenAny(t, Task.Delay(left, ct)).ConfigureAwait(false) == t && t.Result.Ms >= 0) return t.Result;
			cts.Cancel();
			return (ms, workerLoc);
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (-1, null); }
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
