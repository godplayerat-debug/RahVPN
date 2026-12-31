using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.11.5-test: اسکن شبکه‌ای نشانی‌ها پیش از اجرای موتورها (منطق انتخاب در ScanPlan). همهٔ صف‌ها هم‌زمان، در بودجهٔ RaceBudget.Scan:
///   WireGuard: دست‌دهی واقعی (WgHandshake) با کلید ثبت‌شدهٔ خود برنامه؛ مرحلهٔ ۲: ده تای اول ۲ بار دیگر (فاصلهٔ ۶۰ میلی‌ثانیه).
///   MASQUE (HTTP/2): اتصال TCP به پورت ۴۴۳؛ مرحلهٔ ۲: دست‌دهی TLS با SNI ‏www.cloudflare.com (جواب TLS سرور = از فیلتر رد شد).
/// هر خطا = آن نشانی بی‌جواب؛ اسکن هرگز اتصال را متوقف نمی‌کند (بدون نتیجه = موتور مثل قبل خودش اسکن می‌کند).
/// </summary>
internal static class EndpointScan
{
	internal static string CacheFile => Path.Combine(Paths.Root, "scan-cache.txt");

	/// <summary>0.11.9: نشانی مرده (مسیر قطع، DropDiag Route) از scan-cache.txt همان کلید برداشته می‌شود (ScanPlan.Forget). true اگر چیزی برداشته شد.</summary>
	internal static bool ForgetPeer(string key, ScanPlan.Ep ep)
	{
		if (string.IsNullOrEmpty(key) || ep == null) return false;
		if (ScanPlan.SkipCacheChange(NetWatch.ForeignVpnName())) return false; // foreign VPN active: not this network's verdict
		try
		{
			if (!File.Exists(CacheFile)) return false;
			var rows = ScanPlan.ParseCache(File.ReadAllLines(CacheFile));
			var kept = ScanPlan.Forget(rows, key, ep);
			if (kept.Count == rows.Count) return false;
			File.WriteAllLines(CacheFile, ScanPlan.FormatCache(kept));
			return true;
		}
		catch { return false; }
	}

	internal sealed class Result
	{
		internal readonly ScanPlan.Picks Picks = new ScanPlan.Picks();
		internal readonly List<string> Lines = new List<string>();
	}

	/// <summary>یک دست‌دهی WireGuard: میلی‌ثانیه تا جواب نوع ۲، یا ‎-1.</summary>
	internal static async Task<int> WgProbeAsync(ScanPlan.Ep ep, WgHandshake.Keys k, int timeoutMs, CancellationToken ct, int junk = 2)
	{
		using var u = new UdpClient(ep.Ip.AddressFamily);
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(timeoutMs);
		using var reg = cts.Token.Register(() => { try { u.Close(); } catch { } });
		try
		{
			u.Connect(ep.Ip, ep.Port);
			var rnd = new Random(Guid.NewGuid().GetHashCode());
			for (int i = 0; i < junk; i++) { var j = WgHandshake.Junk(rnd); await u.SendAsync(j, j.Length).ConfigureAwait(false); }
			uint idx = WgHandshake.RandomIndex();
			var init = WgHandshake.BuildInit(k.Priv, k.PeerPub, k.ClientId, idx, WgHandshake.NextStamp());
			var sw = Stopwatch.StartNew();
			await u.SendAsync(init, init.Length).ConfigureAwait(false);
			while (!cts.IsCancellationRequested)
			{
				var r = await u.ReceiveAsync().ConfigureAwait(false);
				if (WgHandshake.IsResponse(r.Buffer, r.Buffer.Length, idx)) return (int)sw.ElapsedMilliseconds;
			}
		}
		catch { }
		return -1;
	}

	/// <summary>بسته‌های آشغال پیش از هر دست‌دهی (مثل aethernoize «balanced»). بدون آن DPI در ایران آغاز WireGuard را می‌اندازد.</summary>
	internal const int Junk = 2; // balanced default; live value from StabilityPlan.Obf(StabilityPlan.CurrentObf)
	/// <summary>
	/// 0.11.5-test: نمونهٔ مرحلهٔ ۲ (آزمون تأخیر ده تای اول) با همان آشغال مرحلهٔ ۱. باگ میدانی ۲۰۲۶-۱۲-۱۷: مرحلهٔ ۲ بدون آشغال می‌فرستاد؛
	/// ۷ تا ۱۲ نشانی در مرحلهٔ ۱ جواب دادند ولی همهٔ نمونه‌های مرحلهٔ ۲ بی‌جواب ماند و قاعدهٔ دوسوم همه را رد کرد («→ هیچ؛ موتور خودش
	/// اسکن می‌کند» در هر اجرا)، پس اسکن ۵۰ نشانی WireGuard هیچ‌وقت به موتور نمی‌رسید.
	/// </summary>
	internal static Task<int> WgSampleAsync(ScanPlan.Ep ep, WgHandshake.Keys k, int timeoutMs, CancellationToken ct) => WgProbeAsync(ep, k, timeoutMs, ct, Junk);

	/// <summary>اتصال TCP: میلی‌ثانیه یا ‎-1.</summary>
	internal static async Task<int> TcpProbeAsync(ScanPlan.Ep ep, int timeoutMs, CancellationToken ct)
	{
		using var c = new TcpClient(ep.Ip.AddressFamily);
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(timeoutMs);
		using var reg = cts.Token.Register(() => { try { c.Close(); } catch { } });
		try { var sw = Stopwatch.StartNew(); await c.ConnectAsync(ep.Ip, ep.Port).ConfigureAwait(false); return (int)sw.ElapsedMilliseconds; }
		catch { return -1; }
	}

	/// <summary>اتصال TCP + دست‌دهی TLS (گواهی بررسی نمی‌شود؛ رد شدن به‌خاطر نبود گواهی کاربر هم یعنی سرور جواب TLS داد). میلی‌ثانیه یا ‎-1.</summary>
	internal static async Task<int> TlsProbeAsync(ScanPlan.Ep ep, string sni, int timeoutMs, CancellationToken ct)
	{
		using var c = new TcpClient(ep.Ip.AddressFamily);
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(timeoutMs);
		using var reg = cts.Token.Register(() => { try { c.Close(); } catch { } });
		var sw = Stopwatch.StartNew();
		try
		{
			await c.ConnectAsync(ep.Ip, ep.Port).ConfigureAwait(false);
			using var ssl = new SslStream(c.GetStream(), false, (a, b, d, e) => true);
			try { await ssl.AuthenticateAsClientAsync(sni, null, (SslProtocols)3072 | (SslProtocols)12288, false).ConfigureAwait(false); }
			catch (AuthenticationException) when (!cts.IsCancellationRequested) { } // هشدار TLS از سرور = جواب داد
			return (int)sw.ElapsedMilliseconds;
		}
		catch { return -1; }
	}

	/// <summary>کلید WireGuard ثبت‌شدهٔ خود برنامه (اولین aether.toml معتبر؛ اول روش wg).</summary>
	internal static WgHandshake.Keys FindKeys()
	{
		try
		{
			var root = Path.Combine(Paths.Root, "id");
			if (!Directory.Exists(root)) return null;
			var dirs = new[] { "wg", "hybrid-wg", "wg-psiphon", "gool-classic" }.Select(d => Path.Combine(root, d))
				.Concat(Directory.GetDirectories(root).OrderBy(d => d, StringComparer.Ordinal));
			foreach (var d in dirs.Distinct())
			{
				var f = Path.Combine(d, "aether.toml");
				if (!File.Exists(f)) continue;
				var k = WgHandshake.Keys.FromToml(File.ReadAllText(f));
				if (k != null) return k;
			}
		}
		catch { }
		return null;
	}

	/// <summary>
	/// اسکن کلیدهای لازم (ScanPlan.Needed) در حداکثر budget. nat64: (cc، پیشوند). نتیجهٔ هر کلید: بهترین نشانی و خطی برای لاگ.
	/// </summary>
	internal static async Task<Result> RunAsync(HashSet<string> need, (string Cc, string Prefix)[] nat64, ScanLevel lv, CancellationToken ct)
	{
		var budget = TimeSpan.FromMilliseconds(lv.ScanMs);
		var res = new Result();
		if (need == null || need.Count == 0) return res;
		var total = Stopwatch.StartNew();
		List<ScanPlan.CacheRow> cache;
		try { cache = File.Exists(CacheFile) ? ScanPlan.ParseCache(File.ReadAllLines(CacheFile)) : new List<ScanPlan.CacheRow>(); }
		catch { cache = new List<ScanPlan.CacheRow>(); }
		long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		var rnd = new Random();
		bool anyWg = need.Any(k => k.StartsWith("wg"));
		var keys = anyWg ? FindKeys() : null;
		if (anyWg && keys == null) res.Lines.Add("اسکن WireGuard: هنوز کلید WARP ثبت نشده؛ این بار موتور خودش اسکن می‌کند");
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(budget);
		int stage1Ms = (int)(budget.TotalMilliseconds * 0.47);

		async Task Family(string key)
		{
			bool wg = key.StartsWith("wg");
			if (wg && keys == null) return;
			var cached = ScanPlan.Cached(cache, key, now);
			string cc = key.Contains("nat64-") ? key.Substring(key.LastIndexOf('-') + 1) : null;
			string prefix = cc == null ? null : nat64.FirstOrDefault(x => x.Cc == cc).Prefix;
			if (cc != null && prefix == null) return;
			var pool = key == "wg4" ? ScanPlan.WgPoolV4(StabilityPlan.ScalePool(lv.WgPool, StabilityPlan.CurrentScan), cached, rnd)
				: key == "masque4" ? ScanPlan.MasquePoolV4(StabilityPlan.ScalePool(lv.MasquePool, StabilityPlan.CurrentScan), cached, rnd)
				: wg ? ScanPlan.Nat64WgPool(prefix, StabilityPlan.ScalePool(lv.Nat64WgPerPrefix, StabilityPlan.CurrentScan), cached, rnd)
				: ScanPlan.Nat64MasquePool(prefix, StabilityPlan.ScalePool(lv.Nat64MasquePerPrefix, StabilityPlan.CurrentScan), cached, rnd);
			var sw = Stopwatch.StartNew();
			// مرحلهٔ ۱: همه هم‌زمان (WireGuard با فاصلهٔ ۳ میلی‌ثانیه تا سرور آغازهای یک کلید را سیل حساب نکند)
			var s1 = new List<Task<int>>();
			for (int i = 0; i < pool.Count; i++)
			{
				var ep = pool[i];
				s1.Add(wg ? WgProbeAsync(ep, keys, stage1Ms, cts.Token, StabilityPlan.Obf(StabilityPlan.CurrentObf).JunkPackets) : TcpProbeAsync(ep, stage1Ms, cts.Token));
				if (wg) { try { await Task.Delay(StabilityPlan.Scan(StabilityPlan.CurrentScan).ProbeGapMs, cts.Token).ConfigureAwait(false); } catch { break; } }
			}
			try { await Task.WhenAll(s1).ConfigureAwait(false); } catch { }
			var r1 = pool.Take(s1.Count).Select((ep, i) => new KeyValuePair<ScanPlan.Ep, int>(ep, s1[i].Status == TaskStatus.RanToCompletion ? s1[i].Result : -1)).ToList();
			int ok1 = r1.Count(x => x.Value >= 0);
			var top = ScanPlan.Top(r1, StabilityPlan.ScaleTop(ScanPlan.TopCount(lv, key), StabilityPlan.CurrentScan));
			// مرحلهٔ ۲: آزمون تأخیر ده تای اول
			var samples = top.ToDictionary(e => e, e => new List<int>());
			if (wg) foreach (var e in top) samples[e].Add(r1.First(x => x.Key.Equals(e)).Value);
			int left() => (int)(budget.TotalMilliseconds - total.ElapsedMilliseconds);
			var s2 = top.Select(async e =>
			{
				if (wg)
					for (int i = 1; i < lv.WgSamples + StabilityPlan.Scan(StabilityPlan.CurrentScan).ExtraSamples && left() > 150; i++)
					{
						try { await Task.Delay(60, cts.Token).ConfigureAwait(false); } catch { return; }
						samples[e].Add(await WgSampleAsync(e, keys, Math.Min(900, left()), cts.Token).ConfigureAwait(false));
					}
				else if (left() > 150)
					samples[e].Add(await TlsProbeAsync(e, "www.cloudflare.com", Math.Min(1500, left()), cts.Token).ConfigureAwait(false));
			}).ToList();
			try { await Task.WhenAll(s2).ConfigureAwait(false); } catch { }
			Dictionary<ScanPlan.Ep, List<int>> snap; lock (samples) snap = samples.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
			var ranked = ScanPlan.Rank(snap);
			lock (res)
			{
				if (ranked.Count > 0)
				{
					res.Picks.Best[key] = ranked[0].Key;
					cache = ScanPlan.Merge(cache, key, ranked, now);
				}
				string what = key == "wg4" ? "WireGuard" : key == "masque4" ? "MASQUE (HTTP/2)" : (wg ? "WireGuard" : "MASQUE") + " روی NAT64 " + cc;
				res.Lines.Add($"اسکن {what}: {pool.Count} نشانی هم‌زمان ({cached.Count} از حافظه)، {ok1} جواب داد، {top.Count} آزمون تأخیر"
					+ (ranked.Count > 0 ? $" → بهترین {ranked[0].Key} ({ranked[0].Value} میلی‌ثانیه)" : " → هیچ؛ موتور خودش اسکن می‌کند")
					+ $" — {sw.ElapsedMilliseconds} میلی‌ثانیه");
			}
		}

		try { await Task.WhenAll(need.OrderBy(k => k, StringComparer.Ordinal).Select(Family)).ConfigureAwait(false); } catch { }
		if (!ScanPlan.SkipCacheChange(NetWatch.ForeignVpnName())) { try { Directory.CreateDirectory(Paths.Root); File.WriteAllLines(CacheFile, ScanPlan.FormatCache(cache)); } catch { } }
		return res;
	}
}
