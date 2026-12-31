using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace Rah;

/// <summary>
/// 0.11.5-test: جدول برنامهٔ اسکن و مسابقه برای هر گزینهٔ «زمان اسکن» (۱۰ / ۲۰ / ۳۰ ثانیه / بدون محدودیت). تنها منبع همهٔ اندازه‌ها و
/// مهلت‌ها؛ هم خودکار و هم هر روش دستی از همین جدول (RaceBudget، EndpointScan، Candidate). سطر به سطر:
///   TotalSec           سقف سخت «اتصال ← انتخاب روش» (۰ = بدون سقف کلی)
///   ScanMs             اسکن نشانی‌ها (همهٔ خانواده‌ها هم‌زمان؛ ۴۷٪ مرحلهٔ دست‌دهی/اتصال، بقیه آزمون تأخیر نامزدها)
///   WgPool/WgTop/WgSamples        WireGuard: نشانی هم‌زمان، نامزد آزمون تأخیر، نمونهٔ دست‌دهی هر نامزد (میانه)
///   Nat64WgPerPrefix/Nat64WgTop   WireGuard روی NAT64 برای هر دروازه (۳ دروازه)
///   MasquePool/MasqueTop          MASQUE روی HTTP/2: اتصال TCP هم‌زمان، نامزد دست‌دهی TLS
///   Nat64MasquePerPrefix          MASQUE روی NAT64 برای هر دروازه (نامزدها = نصف، حداقل ۱)
///   PsiphonWorkers                تلاش هم‌زمان Psiphon (ConnectionWorkerPoolSize؛ پیش‌فرض خود Psiphon ۱۰)
///   PeerFallbackSec               موتوری که با نشانی اسکن‌شده تا این مدت وصل نشد، بدون آن (اسکن خود موتور) دوباره اجرا می‌شود
///   GoogleKeep/Conc/Samples       ترکیبی: IP تمیز گوگل نگه‌داشته / آزمون هم‌زمان TLS / نمونهٔ بازه‌های گوگل (قبلاً ۸ / ۱۶ / ۴۸)
///   FindSec / WarmSec             rah-outline: مهلت جستجوی راهبرد (مستقیم / ترکیبی) و آماده شدن ترکیبی
///   MinPhase1Sec/LateGraceSec/Phase1CapSec  مرحلهٔ ۱ (وصل شدن + پینگ ۳ نمونه)
///   Finalists                      نامزدهای مرحلهٔ ۲
///   PingWaitSec/DelaySec/BandwidthSec/MinPhase2Sec  مرحلهٔ ۲: صبر پینگ، آزمون تأخیر HTTPS (keep-alive)، دانلود ۲۵۶ کیلوبایت
/// </summary>
internal sealed class ScanLevel
{
	internal int TotalSec, ScanMs, WgPool, WgTop, WgSamples, Nat64WgPerPrefix, Nat64WgTop, MasquePool, MasqueTop, Nat64MasquePerPrefix,
		PsiphonWorkers, PeerFallbackSec, FindSec, WarmSec, Finalists, GoogleKeep, GoogleConc, GoogleSamples;
	internal double MinPhase1Sec, LateGraceSec, Phase1CapSec, PingWaitSec, DelaySec, BandwidthSec, MinPhase2Sec;
	internal string Title;

	internal const int Default = 30;
	internal static readonly int[] Options = { 10, 20, 30, 0 };
	internal static readonly ScanLevel[] Table =
	{
		//            سقف   اسکن   WG(نشانی/نامزد/نمونه)  NAT64-WG  MASQUE  NAT64-M  Psiphon  جایگزین  Find/Warm  مرحلهٔ۱(حداقل/مهلت/سقف)  نامزد  مرحلهٔ۲(پینگ/تأخیر/پهنا/حداقل)
		new ScanLevel { TotalSec = 10, ScanMs = 1200, WgPool = 20,  WgTop = 4,  WgSamples = 2, Nat64WgPerPrefix = 7,  Nat64WgTop = 2, MasquePool = 20,  MasqueTop = 4,  Nat64MasquePerPrefix = 3,  PsiphonWorkers = 20, PeerFallbackSec = 3,  GoogleKeep = 4,  GoogleConc = 24, GoogleSamples = 96,  FindSec = 7,  WarmSec = 6,  MinPhase1Sec = 3, LateGraceSec = 1, Phase1CapSec = 6,  Finalists = 2, PingWaitSec = 0.5, DelaySec = 1.2, BandwidthSec = 1.3, MinPhase2Sec = 0.8, Title = "۱۰ ثانیه (سریع)" },
		new ScanLevel { TotalSec = 20, ScanMs = 2200, WgPool = 35,  WgTop = 7,  WgSamples = 3, Nat64WgPerPrefix = 12, Nat64WgTop = 3, MasquePool = 35,  MasqueTop = 7,  Nat64MasquePerPrefix = 4,  PsiphonWorkers = 25, PeerFallbackSec = 5,  GoogleKeep = 8,  GoogleConc = 32, GoogleSamples = 240, FindSec = 15, WarmSec = 12, MinPhase1Sec = 6, LateGraceSec = 2, Phase1CapSec = 12, Finalists = 3, PingWaitSec = 1.0, DelaySec = 2.3, BandwidthSec = 2.7, MinPhase2Sec = 1.7, Title = "۲۰ ثانیه" },
		new ScanLevel { TotalSec = 30, ScanMs = 3000, WgPool = 50,  WgTop = 10, WgSamples = 3, Nat64WgPerPrefix = 17, Nat64WgTop = 5, MasquePool = 50,  MasqueTop = 10, Nat64MasquePerPrefix = 6,  PsiphonWorkers = 30, PeerFallbackSec = 8,  GoogleKeep = 10, GoogleConc = 48, GoogleSamples = 480, FindSec = 22, WarmSec = 18, MinPhase1Sec = 9, LateGraceSec = 3, Phase1CapSec = 18, Finalists = 3, PingWaitSec = 1.5, DelaySec = 3.5, BandwidthSec = 4.0, MinPhase2Sec = 2.5, Title = "۳۰ ثانیه (پیشنهادی)" },
		new ScanLevel { TotalSec = 0,  ScanMs = 6000, WgPool = 100, WgTop = 20, WgSamples = 5, Nat64WgPerPrefix = 34, Nat64WgTop = 8, MasquePool = 100, MasqueTop = 20, Nat64MasquePerPrefix = 10, PsiphonWorkers = 40, PeerFallbackSec = 12, GoogleKeep = 16, GoogleConc = 64, GoogleSamples = 960, FindSec = 75, WarmSec = 40, MinPhase1Sec = 9, LateGraceSec = 4, Phase1CapSec = 40, Finalists = 4, PingWaitSec = 2.0, DelaySec = 6.0, BandwidthSec = 8.0, MinPhase2Sec = 2.5, Title = "بدون محدودیت (اسکن کامل)" },
	};
	/// <summary>سطر جدول برای گزینهٔ ذخیره‌شده (۰ = بدون محدودیت؛ مقدار نامعتبر = پیش‌فرض ۳۰).</summary>
	internal static ScanLevel For(int seconds) => Table.FirstOrDefault(l => l.TotalSec == seconds) ?? Table.First(l => l.TotalSec == Default);
}

/// <summary>
/// 0.11.5-test: اسکن عمیق‌تر نشانی‌ها در هر روش (درخواست کاربر ۲۰۲۶-۱۲-۱۷: «مثلاً اگر WireGuard پنج IP را پینگ می‌کرد و دو تای
/// اول را آزمون تأخیر، حالا ۵۰ IP هم‌زمان و ده تای اول»). منطق محض (بدون شبکه؛ قابل آزمون در tools/scantest).
/// سطح‌ها، قبل ← بعد:
///   WireGuard (wg، hybrid-wg، wg-psiphon، بیرونی gool-classic): aether ‎--scan turbo = اولین دست‌دهی موفق برنده (۱۲ هم‌زمان، بدون
///     مقایسهٔ زمان)، یا نشانی ذخیره‌شدهٔ قبلی بدون اسکن ← ۵۰ نشانی IP:پورت از ۷ بازهٔ کلادفلر و پورت‌های شناخته‌شده، دست‌دهی
///     واقعی WireGuard هم‌زمان، ده تای اول ۳ بار دیگر، بهترینِ میانه به موتور (‎--peer / ‎--wiw-outer).
///   WireGuard روی NAT64: یک نشانی ثابت برای هر دروازه (162.159.192.1:2408) ← ۱۷ نشانی برای هر دروازه (۵۱ در کل)، ده تای اول، بهترینِ هر دروازه.
///   MASQUE روی HTTP/2 (masque، hybrid-masque، warp-psiphon، بیرونی mim): turbo (۲۰ هم‌زمان، اولین جواب) ← ۵۰ نشانی، اتصال TCP
///     هم‌زمان، ده تای اول دست‌دهی TLS، بهترین به موتور.
///   MASQUE روی NAT64: یک نشانی ثابت (162.159.198.1:443) ← ۶ نشانی برای هر دروازه.
///   MASQUE روی HTTP/3 و gool (بیرونی QUIC): بدون تغییر (دست‌دهی QUIC در برنامه پیاده نشده)؛ WARP از داخل Psiphon: بدون نشانی (از داخل Psiphon).
/// نشانی اسکن‌شده اگر تا RaceBudget.PeerFallbackSec وصل نشد، موتور با اسکن خودش دوباره اجرا می‌شود. نتیجه‌ها در scan-cache.txt
/// می‌مانند و دفعهٔ بعد اول صف‌اند.
/// </summary>
internal static class ScanPlan
{
	internal const int CacheKeep = 5; internal static readonly TimeSpan CacheMaxAge = TimeSpan.FromDays(7);
	/// <summary>While a foreign VPN is active the scan measured the VPN's exit network, not this network:
	/// never forget or write per-network scan caches then (a failure/success under the VPN says nothing here).</summary>
	internal static bool SkipCacheChange(string foreignVpnName) => !string.IsNullOrEmpty(foreignVpnName);
	/// <summary>سطح‌های قبلی برای لاگ «قبل ← بعد».</summary>
	internal const string OldLevel = "قبلاً: WireGuard/MASQUE اولین جواب‌دهنده (بدون مقایسه)، NAT64 یک نشانی ثابت";

	// همان بازه‌ها و پورت‌های aether v2.4.0 (wireguard.rs / prober.rs)
	internal static readonly string[] WgPrefixesV4 = { "162.159.192.0/24", "162.159.195.0/24", "188.114.96.0/24", "188.114.97.0/24", "188.114.98.0/24", "188.114.99.0/24", "162.159.193.0/24" };
	internal static readonly string[] WgSeedsV4 = { "162.159.192.1", "162.159.195.1", "188.114.96.1", "188.114.97.1", "162.159.193.1" };
	internal static readonly int[] WgPorts = { 2408, 500, 1701, 4500, 854, 859, 864, 878, 880, 890, 891, 894, 903, 908, 928, 934, 939, 942, 943, 945, 946, 955, 968, 987, 988,
		1002, 1010, 1014, 1018, 1070, 1074, 1180, 1387, 1843, 2371, 2506, 3138, 3476, 3581, 3854, 4177, 4198, 4233, 5279, 5956, 7103, 7152, 7156, 7281, 7559, 8319, 8742, 8854, 8886 };
	internal static readonly string[] MasqueSeedsV4 = { "162.159.198.1", "162.159.198.2", "162.159.199.1", "162.159.199.2" };
	internal static readonly string[] MasquePrefixesV4 = { "162.159.198.0/24", "162.159.199.0/24" };
	internal const string Nat64WgDefault = "162.159.192.1", Nat64MasqueDefault = "162.159.198.1";

	internal sealed class Ep : IEquatable<Ep>
	{
		internal readonly IPAddress Ip; internal readonly int Port;
		internal Ep(IPAddress ip, int port) { Ip = ip; Port = port; }
		internal static Ep Parse(string s)
		{
			s = (s ?? "").Trim(); int i = s.LastIndexOf(':'); if (i <= 0) return null;
			var h = s.Substring(0, i).Trim('[', ']');
			return IPAddress.TryParse(h, out var ip) && int.TryParse(s.Substring(i + 1), out int p) && p > 0 && p < 65536 ? new Ep(ip, p) : null;
		}
		public override string ToString() => Ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{Ip}]:{Port}" : $"{Ip}:{Port}";
		public bool Equals(Ep o) => o != null && o.Port == Port && o.Ip.Equals(Ip);
		public override bool Equals(object o) => Equals(o as Ep);
		public override int GetHashCode() => Ip.GetHashCode() * 31 + Port;
	}

	/// <summary>آدرس IPv4 داخل پیشوند /96 NAT64.</summary>
	internal static IPAddress Embed(string prefix, IPAddress v4)
	{
		var b = IPAddress.Parse(prefix).GetAddressBytes(); var a = v4.GetAddressBytes();
		Array.Copy(a, 0, b, 12, 4); return new IPAddress(b);
	}

	static IEnumerable<IPAddress> Sample(string cidr, Random rnd)
	{
		var b = IPAddress.Parse(cidr.Split('/')[0]).GetAddressBytes();
		foreach (var h in Enumerable.Range(1, 254).OrderBy(_ => rnd.Next())) { var c = (byte[])b.Clone(); c[3] = (byte)h; yield return new IPAddress(c); }
	}

	/// <summary>صف IPهای WireGuard: اول seedها، بعد نمونهٔ تصادفی بازه‌ها به نوبت (هر بازه یکی).</summary>
	static IEnumerable<IPAddress> WgIps(Random rnd)
	{
		foreach (var s in WgSeedsV4) yield return IPAddress.Parse(s);
		var its = WgPrefixesV4.Select(c => Sample(c, rnd).GetEnumerator()).ToList();
		while (true) foreach (var e in its) { e.MoveNext(); yield return e.Current; }
	}

	/// <summary>
	/// صف نشانی‌های WireGuard (IPv4): نشانی‌های خوب قبلی (cache)، بعد IPها با پورت‌های چرخان (2408 و پورت‌های شناخته‌شده؛ هیچ پورتی
	/// پشت‌سرهم تکرار نمی‌شود)، بدون تکرار، n تا.
	/// </summary>
	internal static List<Ep> WgPoolV4(int n, IEnumerable<Ep> cached, Random rnd)
	{
		var l = new List<Ep>(); var seen = new HashSet<Ep>();
		foreach (var c in cached ?? Enumerable.Empty<Ep>()) if (l.Count < n && c != null && c.Ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && seen.Add(c)) l.Add(c);
		int i = 0;
		foreach (var ip in WgIps(rnd))
		{
			if (l.Count >= n) break;
			var e = new Ep(ip, WgPorts[i++ % WgPorts.Length]);
			if (seen.Add(e)) l.Add(e);
		}
		return l;
	}

	/// <summary>صف WireGuard روی یک دروازهٔ NAT64: cache، نشانی ثابت قبلی (162.159.192.1:2408) و بعد همان صف IPv4 داخل پیشوند.</summary>
	internal static List<Ep> Nat64WgPool(string prefix, int n, IEnumerable<Ep> cached, Random rnd)
	{
		var l = new List<Ep>(); var seen = new HashSet<Ep>();
		void Add(Ep e) { if (l.Count < n && e != null && seen.Add(e)) l.Add(e); }
		foreach (var c in cached ?? Enumerable.Empty<Ep>()) Add(c);
		Add(new Ep(Embed(prefix, IPAddress.Parse(Nat64WgDefault)), 2408));
		foreach (var e in WgPoolV4(n * 2, null, rnd)) Add(new Ep(Embed(prefix, e.Ip), e.Port));
		return l;
	}

	/// <summary>
	/// 0.11.6: فقط دروازه‌های واقعی MASQUE کلادفلر (162.159.198.1 و .2، همان‌ها که کلاینت WARP اعلام می‌کند). باگ 0.11.5 (آزمون
	/// میدانی): اسکن IPهای تصادفی کل دو بازهٔ /24 را با دست‌دهی TLS می‌سنجید؛ همهٔ آن IPها TLS کلادفلر جواب می‌دهند ولی فقط دروازه‌ها
	/// MASQUE دارند و بقیه به CONNECT-IP «status 400» می‌دهند؛ «سریع‌ترین» اغلب همین‌ها بود، به موتور داده می‌شد و هفت روز در cache
	/// اول صف می‌ماند (موتور تا PeerFallbackSec وصل نمی‌شد). حالا صف و cache فقط این دروازه‌هاست و بین آن‌ها با زمان TLS انتخاب می‌شود.
	/// </summary>
	internal static readonly string[] MasqueGatewaysV4 = { "162.159.198.1", "162.159.198.2" };
	internal static bool IsMasqueGateway(IPAddress ip)
	{
		if (ip == null) return false;
		if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) { var b = ip.GetAddressBytes(); ip = new IPAddress(new[] { b[12], b[13], b[14], b[15] }); } // داخل /96 NAT64
		return MasqueGatewaysV4.Contains(ip.ToString());
	}

	/// <summary>صف MASQUE روی HTTP/2 (TCP 443): cache (فقط دروازه‌ها) و بعد دروازه‌های MASQUE.</summary>
	internal static List<Ep> MasquePoolV4(int n, IEnumerable<Ep> cached, Random rnd)
	{
		var l = new List<Ep>(); var seen = new HashSet<Ep>();
		void Add(Ep e) { if (l.Count < n && e != null && seen.Add(e)) l.Add(e); }
		foreach (var c in cached ?? Enumerable.Empty<Ep>()) if (c != null && c.Ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && IsMasqueGateway(c.Ip) && c.Port == 443) Add(c);
		foreach (var s in MasqueGatewaysV4) Add(new Ep(IPAddress.Parse(s), 443));
		return l;
	}

	internal static List<Ep> Nat64MasquePool(string prefix, int n, IEnumerable<Ep> cached, Random rnd)
	{
		var l = new List<Ep>(); var seen = new HashSet<Ep>();
		void Add(Ep e) { if (l.Count < n && e != null && seen.Add(e)) l.Add(e); }
		foreach (var c in cached ?? Enumerable.Empty<Ep>()) if (c != null && IsMasqueGateway(c.Ip)) Add(c);
		Add(new Ep(Embed(prefix, IPAddress.Parse(Nat64MasqueDefault)), 443));
		foreach (var e in MasquePoolV4(n * 2, null, rnd)) Add(new Ep(Embed(prefix, e.Ip), e.Port));
		return l;
	}

	/// <summary>تعداد نامزد آزمون تأخیر برای یک کلید اسکن (از جدول).</summary>
	internal static int TopCount(ScanLevel lv, string key) =>
		key == "wg4" ? lv.WgTop : key == "masque4" ? lv.MasqueTop : key.StartsWith("wg-nat64") ? lv.Nat64WgTop : Math.Max(1, lv.Nat64MasquePerPrefix / 2);

	/// <summary>مرحلهٔ ۱ اسکن: جواب‌داده‌ها (rtt ≥ 0) به ترتیب زمان، هر IP یک بار (دو پورت یک لبه یک انتخاب‌اند)، k تا.</summary>
	internal static List<Ep> Top(IEnumerable<KeyValuePair<Ep, int>> stage1, int k) =>
		stage1.Where(kv => kv.Value >= 0).OrderBy(kv => kv.Value)
			.GroupBy(kv => kv.Key.Ip).Select(g => g.First())
			.OrderBy(kv => kv.Value).Take(k).Select(kv => kv.Key).ToList();

	/// <summary>
	/// مرحلهٔ ۲ اسکن (آزمون تأخیر نامزدها): نمونه‌های هر نشانی (اولی از مرحلهٔ ۱)؛ کنار می‌رود اگر کمتر از دوسوم نمونه‌ها جواب داد.
	/// ترتیب: میانهٔ نمونه‌های موفق، بعد بیشترین موفق. خروجی (نشانی، میانه) بهترین اول.
	/// </summary>
	internal static List<KeyValuePair<Ep, int>> Rank(IDictionary<Ep, List<int>> samples) =>
		samples.Select(kv => new { kv.Key, Ok = kv.Value.Where(x => x >= 0).OrderBy(x => x).ToList(), N = kv.Value.Count })
			.Where(x => x.Ok.Count > 0 && x.Ok.Count * 3 >= x.N * 2)
			.OrderBy(x => x.Ok[(x.Ok.Count - 1) / 2]).ThenByDescending(x => x.Ok.Count)
			.Select(x => new KeyValuePair<Ep, int>(x.Key, x.Ok[(x.Ok.Count - 1) / 2])).ToList();

	// ── حافظهٔ نشانی‌های خوب (scan-cache.txt: key|ip:port|ms|unix) ──
	internal sealed class CacheRow { internal string Key; internal Ep Ep; internal int Ms; internal long At; }
	internal static List<CacheRow> ParseCache(IEnumerable<string> lines)
	{
		var l = new List<CacheRow>();
		foreach (var line in lines ?? Enumerable.Empty<string>())
		{
			var p = (line ?? "").Split('|'); if (p.Length != 4) continue;
			var e = Ep.Parse(p[1]);
			if (e == null || !int.TryParse(p[2], out int ms) || !long.TryParse(p[3], out long at)) continue;
			l.Add(new CacheRow { Key = p[0], Ep = e, Ms = ms, At = at });
		}
		return l;
	}
	internal static IEnumerable<string> FormatCache(IEnumerable<CacheRow> rows) =>
		rows.Select(r => $"{r.Key}|{r.Ep}|{r.Ms.ToString(CultureInfo.InvariantCulture)}|{r.At.ToString(CultureInfo.InvariantCulture)}");
	/// <summary>نشانی‌های ذخیره‌شدهٔ یک کلید، تازه‌تر از ۷ روز، سریع‌ترین اول.</summary>
	internal static List<Ep> Cached(IEnumerable<CacheRow> rows, string key, long now) =>
		rows.Where(r => r.Key == key && now - r.At <= (long)CacheMaxAge.TotalSeconds).OrderBy(r => r.Ms).Select(r => r.Ep).Distinct().Take(CacheKeep).ToList();
	/// <summary>ادغام نتیجهٔ تازهٔ یک کلید: نتیجهٔ تازه جای قبلی را می‌گیرد؛ ۵ تای اول هر کلید؛ کهنه‌تر از ۷ روز حذف.</summary>
	internal static List<CacheRow> Merge(IEnumerable<CacheRow> rows, string key, IEnumerable<KeyValuePair<Ep, int>> ranked, long now)
	{
		var fresh = ranked.Take(CacheKeep).Select(kv => new CacheRow { Key = key, Ep = kv.Key, Ms = kv.Value, At = now }).ToList();
		var keep = rows.Where(r => now - r.At <= (long)CacheMaxAge.TotalSeconds && !(r.Key == key && fresh.Count > 0)).ToList();
		return keep.Concat(fresh).GroupBy(r => r.Key).SelectMany(g => g.OrderBy(r => r.Ms).Take(CacheKeep)).ToList();
	}

	/// <summary>
	/// 0.11.9 fix (E301 میدانی ۲۰۲۶-۱۲-۱۹): نشانی‌ای که مسیرش قطع شد (DropDiag Route) از حافظهٔ همان کلید برداشته می‌شود تا اسکن بعدی
	/// (بعد از ۱۰ دقیقه کنارگذاری روش، RouteCuts) آن را اول صف نگذارد؛ بقیهٔ نشانی‌ها و کلیدها دست نمی‌خورند.
	/// </summary>
	internal static List<CacheRow> Forget(IEnumerable<CacheRow> rows, string key, Ep ep) =>
		(rows ?? Enumerable.Empty<CacheRow>()).Where(r => !(ep != null && r.Key == key && ep.Equals(r.Ep))).ToList();

		// ── تحویل نشانی به موتور ──
	/// <summary>بهترین نشانی‌های این اسکن: "wg4"، "masque4"، "wg-nat64-&lt;cc&gt;"، "masque-nat64-&lt;cc&gt;".</summary>
	internal sealed class Picks
	{
		internal readonly Dictionary<string, Ep> Best = new Dictionary<string, Ep>();
		internal Ep Get(string k) => Best.TryGetValue(k, out var e) ? e : null;
	}

	static readonly Regex Nat64Cc = new Regex(@"nat64-([a-z0-9]+)$");
	static string Has(string args, string flag) => (" " + args + " ").Contains(" " + flag + " ") ? flag : null;
	static string ReplacePeer(string args, Ep e) => Regex.Replace(args, @"--peer\s+\S+", "--peer " + e);

	/// <summary>
	/// آرگومان‌های aether با نشانی اسکن‌شده؛ null = این روش نشانی نمی‌گیرد. خودکار و دستی هر دو از همین‌جا (Candidate).
	/// WARP از داخل Psiphon (‎--psiphon-reverse): هرگز (نشانی از داخل Psiphon دیده می‌شود، نه از شبکهٔ کاربر).
	/// </summary>
	internal static string Inject(string name, string args, Picks picks)
	{
		if (picks == null || string.IsNullOrEmpty(args) || Has(args, "--psiphon-reverse") != null || Has(args, "--psiphon-only") != null || Has(args, "--upstream") != null) return null; // 0.12.0-free-route: WARP through a free config sees gateways from the free server, not the user's network
		var m = Nat64Cc.Match(name ?? "");
		bool h2 = Has(args, "--h2") != null;
		if (Has(args, "--gool-classic") != null)
			return picks.Get("wg4") is Ep g && Has(args, "--wiw-outer") == null ? args + " --wiw-outer " + g : null;
		if (Has(args, "--mim") != null)
			return h2 && picks.Get("masque4") is Ep mo && Has(args, "--mim-outer") == null ? args + " --mim-outer " + mo : null;
		if (Has(args, "--gool") != null) return null; // بیرونی MASQUE روی QUIC
		if (Has(args, "--wg") != null)
		{
			if (m.Success) return picks.Get("wg-nat64-" + m.Groups[1].Value) is Ep n && args.Contains("--peer ") ? ReplacePeer(args, n) : null;
			return picks.Get("wg4") is Ep w && !args.Contains("--peer ") ? args + " --peer " + w : null;
		}
		if (Has(args, "--masque") != null && h2)
		{
			if (m.Success) return picks.Get("masque-nat64-" + m.Groups[1].Value) is Ep n && args.Contains("--peer ") ? ReplacePeer(args, n) : null;
			return picks.Get("masque4") is Ep q && !args.Contains("--peer ") ? args + " --peer " + q : null;
		}
		return null;
	}

	/// <summary>نشانی داده‌شده به موتور (برای لاگ): «‎--peer X» / «‎--wiw-outer X» / «‎--mim-outer X».</summary>
	internal static string PeerOf(string args)
	{
		var m = Regex.Matches(args ?? "", @"(--peer|--wiw-outer|--mim-outer)\s+(\S+)");
		return m.Count == 0 ? null : m[m.Count - 1].Groups[1].Value + " " + m[m.Count - 1].Groups[2].Value;
	}

	/// <summary>0.11.9: کلید حافظهٔ اسکن یک روش (همان قاعدهٔ <see cref="Needed"/>)؛ null = این روش نشانی اسکن‌شده نمی‌گیرد.</summary>
	internal static string KeyOf(string name, string args)
	{
		var m = Nat64Cc.Match(name ?? "");
		return Needed(new[] { (name, args) }, m.Success ? new[] { m.Groups[1].Value } : new string[0]).FirstOrDefault();
	}

		/// <summary>کدام اسکن‌ها برای این نامزدها لازم است (بر اساس آرگومان‌های بدون نشانی؛ همان قاعدهٔ Inject).</summary>
	internal static HashSet<string> Needed(IEnumerable<(string Name, string Args)> items, IEnumerable<string> nat64Ccs)
	{
		var all = new Picks();
		all.Best["wg4"] = all.Best["masque4"] = new Ep(IPAddress.Loopback, 1);
		foreach (var cc in nat64Ccs) all.Best["wg-nat64-" + cc] = all.Best["masque-nat64-" + cc] = new Ep(IPAddress.IPv6Loopback, 1);
		var need = new HashSet<string>();
		foreach (var (name, args) in items)
		{
			var a = Inject(name, args, all); if (a == null) continue;
			var m = Nat64Cc.Match(name ?? "");
			bool wg = Has(args, "--wg") != null || Has(args, "--gool-classic") != null;
			need.Add(m.Success ? (wg ? "wg-nat64-" : "masque-nat64-") + m.Groups[1].Value : wg ? "wg4" : "masque4");
		}
		return need;
	}
}

/// <summary>
/// 0.11.6: نامزدهای Psiphon ساده. خود Psiphon کشور خروج را تصادفی برمی‌دارد؛ آزمون میدانی 2026-12-18 روی خط کاربر:
/// خروج US (LAX/ATL) با تأخیر 1.1-1.6 ثانیه تا کلادفلر، هر درخواست HTTPS 2.4-5 ثانیه، دانلود 44-49 KB/s و آپلود شکست؛
/// همان موتور وقتی خروج NL (AMS) گرفت 0.45 ثانیه و درخواست‌ها 0.6-1.5 ثانیه. تعداد تلاش هم‌زمان (۰ در برابر ۳۰) زمان آماده‌شدن را
/// عوض نکرد (7-9 ثانیه هر دو). پس وقتی کاربر کشوری انتخاب نکرده، یک Psiphon دوم با کشور نزدیک کنار همان Psiphon مسابقه می‌دهد
/// و داور مسابقه (یک بهترین برای هر خانواده با تأخیر) کم‌تأخیرتر را نگه می‌دارد. کشور انتخابی کاربر همیشه برنده است (نامزد دوم نمی‌سازیم).
/// </summary>
internal static class PsiphonPlan
{
	internal const int NearPort = 10822;
	/// <summary>کشور نزدیک (کم‌تأخیرترین خروج دیده‌شده از ایران).</summary>
	internal const string NearRegion = "NL";
	/// <summary>تلاش هم‌زمان هر نمونهٔ Psiphon وقتی دو نمونه با هم می‌دوند (مجموع هم‌اندازهٔ یک نمونهٔ تنها می‌ماند).</summary>
	internal static int WorkersEach(int level, int instances) => instances > 1 ? Math.Max(10, level / instances) : level;

	internal readonly struct Item
	{
		internal readonly string Name, Region; internal readonly int Port;
		internal Item(string name, string region, int port) { Name = name; Region = region; Port = port; }
	}

	/// <param name="userRegion">کشوری که کاربر برای Psiphon انتخاب کرده (null/خالی = خودکار)</param>
	internal static List<Item> Plain(string userRegion, int port)
	{
		var l = new List<Item>();
		if (!string.IsNullOrWhiteSpace(userRegion)) { l.Add(new Item("psiphon", userRegion.Trim(), port)); return l; }
		l.Add(new Item("psiphon", null, port));
		l.Add(new Item("psiphon-" + NearRegion.ToLowerInvariant(), NearRegion, NearPort));
		return l;
	}

	/// <summary>پوشهٔ Psiphon نامزد دوم از کجا گرم شود (فهرست سرورها و اعتبارها؛ پوشهٔ تازه بی‌فهرست کند وصل می‌شود). null = خودش.</summary>
	internal static string SeedFrom(string name) => name == "psiphon-" + NearRegion.ToLowerInvariant() ? "psiphon" : null;
}

/// <summary>
/// 0.11.6: ترتیب شروع موتورهای مسابقهٔ «خودکار» (رفع E102 زیر بار). آزمون میدانی 2026-12-18 16:25: ۲۱ موتور هم‌زمان شروع شدند؛
/// اسکن برنامه چند ثانیه قبل WireGuard 188.114.97.133:3138 را ۹۵ میلی‌ثانیه و wg-nat64-fi را ۲۲۱ میلی‌ثانیه دیده بود، ولی زیر بار
/// اسکن‌های خود موتورها (۱۵ موتور WARP × ۲۰ کاوش هم‌زمان)، سه Psiphon و جستجوی راهبرد مستقیم، همان نشانی‌ها با
/// rtt ۶٫۲-۶٫۵ ثانیه دست دادند، در مهلت نشانی اسکن‌شده وصل نشدند و به اسکن کامل موتور برگشتند (بار بیشتر) → ۹۰ ثانیه هیچ؛
/// یک دقیقه بعد WireGuard دستی (۳ موتور) در ۳ ثانیه وصل شد.
/// موج ۰ (همان لحظه): موتورهایی که نشانی اسکن‌شدهٔ جواب‌داده دارند + Psiphon ساده (سبک، اغلب سریع).
/// موج ۱ (+WaveSec): بقیهٔ موتورهای WARP (اسکن خود موتور). موج ۲ (+۲×WaveSec): سنگین‌ها: مستقیم (جستجوی راهبرد)،
/// WARP در WARP، psiphon-cdn و MASQUE روی QUIC. اگر موج ۰ چیزی ندارد یا روش‌ها کم‌اند (حالت‌های دستی)، همه مثل قبل.
/// </summary>
internal static class StartPlan
{
	/// <summary>کمتر از این تعداد روش (WireGuard/MASQUE/Psiphon دستی) پله‌ای نمی‌شود.</summary>
	internal const int MinToStagger = 8;
	internal const int WaveSec = 5;

	internal readonly struct Item
	{
		internal readonly string Name; internal readonly bool HasPeer, Outline; internal readonly int Delay;
		internal Item(string name, bool hasPeer, bool outline, int delay) { Name = name; HasPeer = hasPeer; Outline = outline; Delay = delay; }
	}

	/// <summary>موج هر روش: ۰ سریع، ۱ WARP با اسکن خود موتور، ۲ سنگین.</summary>
	internal static int Wave(Item it)
	{
		if (it.HasPeer) return 0;
		if (it.Outline) return 2;
		string n = it.Name ?? "";
		if (n == "psiphon" || PsiphonPlan.SeedFrom(n) != null) return 0;
		if (n.StartsWith("gool") || n == "mim" || n == "psiphon-cdn" || n == "masque-h3") return 2;
		return 1;
	}

	/// <summary>تأخیر شروع هر روش (ثانیه، از شروع مسابقه)؛ تأخیر خود روش (جایگزین تأخیری) کمتر نمی‌شود.</summary>
	internal static Dictionary<string, int> Delays(IList<Item> items)
	{
		var d = new Dictionary<string, int>();
		bool stagger = items.Count >= MinToStagger && items.Any(i => Wave(i) == 0);
		foreach (var i in items) d[i.Name] = stagger ? Math.Max(i.Delay, Wave(i) * WaveSec) : i.Delay;
		return d;
	}
}
