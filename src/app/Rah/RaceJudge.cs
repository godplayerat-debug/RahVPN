using System;
using System.Collections.Generic;
using System.Linq;

namespace Rah;

/// <summary>
/// 0.11.5-test: بودجهٔ زمانی مسابقه (درخواست کاربر ۲۰۲۶-۱۲-۱۷): از «اتصال» تا انتخاب روش حداکثر ۱۰/۲۰/۳۰ ثانیه (تنظیم «زمان اسکن»)
/// یا بدون سقف کلی، در همهٔ حالت‌ها (خودکار و هر روش دستی). همهٔ اعداد از جدول ScanLevel (ScanPlan.cs) می‌آیند:
///   ۰ تا Scan: اسکن نشانی‌ها (EndpointScan) هم‌زمان با تشخیص IPv6؛
///   تا پایان مرحلهٔ ۱: روش‌ها وصل می‌شوند و همان لحظه پینگ می‌خورند (حداقل MinPhase1، LateGrace بعد از اولین اتصال، حداکثر Phase1Cap)؛
///   بعد از باقی‌ماندهٔ بودجه: صبر پینگ‌های نیمه‌تمام، آزمون تأخیر HTTPS، آزمون پهنای باند؛ نیم ثانیهٔ آخر برای انتخاب.
///   هیچ روشی تا سقف وصل نشد = شکست (E102). «بدون محدودیت»: بدون سقف کلی، ولی هر مرحله مهلت خودش را دارد و لغو همیشه کار می‌کند.
/// این کلاس هیچ شبکه یا پردازشی ندارد (قابل آزمون در tools/racetest).
/// </summary>
internal sealed class RaceBudget
{
	internal readonly ScanLevel Level;
	/// <summary>0.11.6: «مهلت اتصال» انتخابی کاربر (ثانیه؛ ۰ = خودکار: ۹۰ / ترکیبی ۱۵۰ / Outline و مستقیم ۱۸۰). جدول ConnectWait.</summary>
	internal readonly int ConnectWaitSec;
	internal RaceBudget(ScanLevel level, int connectWaitSec = 0) { Level = level ?? ScanLevel.For(ScanLevel.Default); ConnectWaitSec = ConnectWait.Valid(connectWaitSec); }
	internal static RaceBudget Of(int seconds, int connectWaitSec = 0) => new RaceBudget(ScanLevel.For(seconds), connectWaitSec);
	static TimeSpan Legacy(Mode mode) => TimeSpan.FromSeconds(mode == Mode.Outline || mode == Mode.Direct ? 180 : mode == Mode.Hybrid ? 150 : 90);

	/// <summary>سقف سخت از «اتصال» تا انتخاب روش؛ null = بدون محدودیت.</summary>
	internal TimeSpan? Total => Level.TotalSec > 0 ? TimeSpan.FromSeconds(Level.TotalSec) : (TimeSpan?)null;
	internal static readonly TimeSpan Reserve = TimeSpan.FromMilliseconds(500);
	internal TimeSpan Scan => TimeSpan.FromMilliseconds(Level.ScanMs);
	internal TimeSpan DetectV6 => TimeSpan.FromMilliseconds(Math.Min(2700, Level.ScanMs));
	internal TimeSpan MinPhase1 => TimeSpan.FromSeconds(Level.MinPhase1Sec);
	internal TimeSpan LateGrace => TimeSpan.FromSeconds(Level.LateGraceSec);
	internal TimeSpan Phase1Cap => TimeSpan.FromSeconds(Level.Phase1CapSec);
	internal TimeSpan PingWait => TimeSpan.FromSeconds(Level.PingWaitSec);
	internal TimeSpan MaxDelay => TimeSpan.FromSeconds(Level.DelaySec);
	internal TimeSpan MaxBandwidth => TimeSpan.FromSeconds(Level.BandwidthSec);
	internal TimeSpan MinPhase2 => TimeSpan.FromSeconds(Level.MinPhase2Sec);

	/// <summary>آخرین لحظه‌ای که وصل شدن هنوز پذیرفته می‌شود. بدون محدودیت: مهلت قدیمی هر حالت (۹۰ / ترکیبی ۱۵۰ / Outline و مستقیم ۱۸۰ ثانیه).</summary>
	internal TimeSpan ConnectDeadline(Mode mode) => Total.HasValue ? Total.Value - Reserve
		: ConnectWaitSec > 0 ? TimeSpan.FromSeconds(ConnectWaitSec) : Legacy(mode);

	/// <summary>
	/// 0.11.5-test (رفع E102 روی اینترنت کند): اگر تا سقف بودجه هیچ روشی وصل نشده بود، مسابقه شکست نمی‌خورد؛ تا مهلت قدیمی هر حالت
	/// (۹۰ / ترکیبی ۱۵۰ / Outline و مستقیم ۱۸۰ ثانیه) منتظر «اولین» اتصال می‌ماند و همان را بی‌درنگ (بدون مرحلهٔ ۲) انتخاب می‌کند.
	/// بودجه سقف «انتخاب بهترین» است، نه سقف «وصل شدن». قبلاً روی اینترنت کند (دست‌دهی TLS شش ثانیه) سه بار پشت‌سرهم E102.
	/// </summary>
	/// <remarks>
	/// 0.11.6 (درخواست کاربر): «مهلت اتصال» دوباره دست کاربر است. اگر انتخاب کرده (۳۰ / ۶۰ / ۹۰ / ۱۲۰ / ۱۸۰ ثانیه)، همان سقف
	/// وصل شدن است (هرگز کوتاه‌تر از زمان اسکن نمی‌شود)؛ «خودکار» = رفتار 0.11.5 (مهلت قدیمی هر حالت).
	/// </remarks>
	internal TimeSpan GiveUpAt(Mode mode)
	{
		var sel = ConnectDeadline(mode);
		var legacy = ConnectWaitSec > 0 ? TimeSpan.FromSeconds(ConnectWaitSec) : Legacy(mode);
		return legacy > sel ? legacy : sel;
	}
	/// <summary>0.11.6: سقف کل یک تلاش (مسابقه + TUN): مهلت اتصال + ۹۰ ثانیه برای آزمون‌ها و TUN، حداقل ۴ دقیقهٔ قبلی.</summary>
	internal TimeSpan AttemptCap(Mode mode) { var c = GiveUpAt(mode) + TimeSpan.FromSeconds(90); return c > TimeSpan.FromMinutes(4) ? c : TimeSpan.FromMinutes(4); }

	/// <summary>پایان مرحلهٔ ۱ (نسبت به «اتصال») وقتی اولین روش در first وصل شد.</summary>
	internal TimeSpan Phase1End(TimeSpan first)
	{
		var end = first + LateGrace;
		if (end < MinPhase1) end = MinPhase1;
		var cap = first > Phase1Cap ? first : Phase1Cap;
		if (end > cap) end = cap;
		if (Total.HasValue) { var hard = Total.Value - Reserve; if (end > hard) end = hard; }
		if (end < first) end = first; // اولین اتصال بعد از سقف (GiveUpAt): همان لحظه انتخاب، بدون انتظار
		return end;
	}

	internal readonly struct Plan
	{
		internal readonly TimeSpan PingWait, Delay, Bandwidth;
		internal Plan(TimeSpan p, TimeSpan d, TimeSpan b) { PingWait = p; Delay = d; Bandwidth = b; }
		internal bool Phase2 => Delay > TimeSpan.Zero;
		internal TimeSpan Sum => PingWait + Delay + Bandwidth;
	}

	/// <summary>تقسیم باقی‌ماندهٔ بودجه بعد از مرحلهٔ ۱ (t1 = لحظهٔ پایان مرحلهٔ ۱).</summary>
	internal Plan After(TimeSpan t1, int finalists)
	{
		var left = Left(t1);
		if (left <= TimeSpan.Zero) return new Plan(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);
		var ping = left < PingWait ? left : PingWait;
		var rest = left - ping;
		if (finalists < 2 || rest < MinPhase2) return new Plan(ping, TimeSpan.Zero, TimeSpan.Zero);
		var delay = TimeSpan.FromMilliseconds(Math.Min(MaxDelay.TotalMilliseconds, rest.TotalMilliseconds * 0.45));
		var bw = rest - delay; if (bw > MaxBandwidth) bw = MaxBandwidth;
		return new Plan(ping, delay, bw);
	}

	/// <summary>زمان باقی‌مانده تا سقف سخت از لحظهٔ elapsed (منفی نمی‌شود)؛ بدون محدودیت = بی‌نهایت (TimeSpan.MaxValue).</summary>
	internal TimeSpan Left(TimeSpan elapsed)
	{
		if (!Total.HasValue) return TimeSpan.MaxValue;
		var l = Total.Value - Reserve - elapsed; return l < TimeSpan.Zero ? TimeSpan.Zero : l;
	}
}

/// <summary>0.11.6: گزینه‌های تنظیم «مهلت اتصال» (حداکثر انتظار برای وصل شدن اولین روش). ۰ = خودکار.</summary>
internal static class ConnectWait
{
	internal const int Default = 0;
	internal static readonly int[] Options = { 0, 30, 60, 90, 120, 180 };
	internal static int Valid(int s) => Array.IndexOf(Options, s) >= 0 ? s : Default;
	internal static string Title(int s) => s <= 0 ? "خودکار (۹۰ / ترکیبی ۱۵۰ / Outline و مستقیم ۱۸۰ ثانیه)" : s + " ثانیه";
}

/// <summary>
/// داور مسابقهٔ روش‌ها (0.11.4: دو مرحله‌ای؛ 0.11.5: با پهنای باند و بودجهٔ ۳۰ ثانیه).
///   مرحلهٔ ۱: هر روشی که وصل شد پینگ می‌خورد و برای هر خانواده (WireGuard، MASQUE، Gool، Psiphon، Outline، اتصال مستقیم…)
///     فقط بهترینِ پینگ می‌ماند؛ سه تای اول نامزد می‌شوند.
///   مرحلهٔ ۲: نامزدها هم‌زمان آزمون تأخیر HTTPS و بعد دانلود ۲۵۶ کیلوبایت از داخل همان روش.
///     امتیاز = میانه + نصف نوسان + جریمهٔ گم‌شدن (فقط با ≥۸ نمونه) + جریمهٔ پهنای باند. کمترین امتیاز برنده است؛
///     اختلاف کمتر از ۱۰٪ = مساوی → روش WARP، بعد زودتر وصل‌شده.
/// </summary>
internal sealed class RaceJudge
{
	/// <summary>حداقل نسبت درخواست‌های موفق مرحلهٔ ۲ تا روش «پایدار» حساب شود.</summary>
	internal const double MinSuccess = 0.6;
	/// <summary>جریمهٔ درخواست بی‌جواب فقط وقتی نمونه‌ها کافی است؛ با ۴ نمونه یک درخواست گیرکرده ۲۵۰ امتیاز نمی‌گیرد (اجرای ۴، 0.11.4).</summary>
	internal const int MinSamplesForLoss = 8;
	/// <summary>
	/// حالت خودکار: خروجی غیرایرانی (رفع تحریم) برنده است اگر امتیازش حداکثر «ضریب × بهترین + حاشیه» باشد.
	/// 0.11.6 (گزارش کاربر ۲۰۲۶-۱۲-۱۷): با ۱٫۵ برابر، WireGuard با خروجی ایران (پینگ ۶۰) تقریباً همیشه از Psiphon/WARP+Psiphon
	/// (پینگ ۲۰۰ تا ۳۰۰) می‌برد. حالا ۲ برابر + ۲۰۰ میلی‌ثانیه؛ یعنی خروجی خارجی‌ای که «معقولانه نزدیک» است انتخاب می‌شود.
	/// </summary>
	internal const double ForeignTolerance = 2.0, ForeignSlackMs = 200;
	/// <summary>آیا خروجی خارجی در محدودهٔ ترجیح است (امتیاز یا پینگ)؟</summary>
	internal static bool ForeignClose(double foreign, double best) => !double.IsInfinity(foreign) && foreign >= 0 && best >= 0 && foreign <= best * ForeignTolerance + ForeignSlackMs;
	/// <summary>
	/// 0.11.6: «خارجی» از خروجی واقعی (loc آزمون trace) وقتی معلوم است: WARP معمولی که برای کاربر خروجی آلمان داد خارجی است و
	/// Psiphon/NAT64ای که ایران نشان داد نه؛ loc نامعلوم = برچسب روش.
	/// </summary>
	internal static bool IsForeignExit(bool methodForeign, string loc)
	{
		if (string.IsNullOrWhiteSpace(loc)) return methodForeign;
		return !string.Equals(loc.Trim(), "IR", StringComparison.OrdinalIgnoreCase);
	}
	/// <summary>اختلاف کمتر از این نسبت = مساوی.</summary>
	internal const double TieTolerance = 1.10;
	/// <summary>حجم آزمون پهنای باند و وزن/سقف جریمهٔ آن (میلی‌ثانیهٔ لازم برای ۲۵۶ کیلوبایت × وزن).</summary>
	internal const int BwBytes = 256000;
	internal const double BwWeight = 0.25, BwMaxPenalty = 3000;

	internal sealed class Entry
	{
		internal string Name, Group; internal bool Foreign, Warp;
		internal TimeSpan ConnectedAt; internal int Ping = -1;
		internal double Score = double.PositiveInfinity, DelayPart = double.PositiveInfinity, BwPart; internal int Ok, Total, Median = -1;
		/// <summary>آزمون پهنای باند: بایت دریافتی و مدت (میلی‌ثانیه)؛ ‎-1 = اجرا نشد.</summary>
		internal long BwBytesGot = -1; internal int BwMs = -1;
		internal double KBps => BwBytesGot > 0 && BwMs > 0 ? BwBytesGot / 1.024 / BwMs : 0;
		internal bool Stable => !double.IsPositiveInfinity(Score);
	}

	readonly bool preferForeign;
	internal readonly RaceBudget Budget;
	readonly List<Entry> entries = new List<Entry>();
	internal IReadOnlyList<Entry> Entries => entries;
	internal RaceJudge(bool preferForeign, RaceBudget budget = null) { this.preferForeign = preferForeign; Budget = budget ?? RaceBudget.Of(ScanLevel.Default); }

	/// <summary>خانوادهٔ روش از نام نامزد (wg-nat64-de ← WireGuard، warp-psiphon ← MASQUE، …). در حالت خودکار نسخه‌های با
	/// خروجی غیرایرانی جدا رقابت می‌کنند تا بهترین رفع‌تحریم کنار بهترین سریع‌ترین بماند.</summary>
	internal static string Family(string name)
	{
		string n = (name ?? "").ToLowerInvariant();
		if (n.StartsWith("wg")) return "WireGuard";
		if (n.StartsWith("masque") || n.StartsWith("warp-")) return "MASQUE";
		if (n.StartsWith("gool")) return "Gool";
		if (n.StartsWith("mim")) return "MIM";
		if (n.StartsWith("psiphon")) return "Psiphon";
		if (n.StartsWith("outline")) return "Outline";
		if (n.StartsWith("direct")) return "Direct";
		if (n.StartsWith("hybrid")) return "Hybrid";
		int i = n.IndexOf('-'); return i > 0 ? n.Substring(0, i) : n;
	}

	internal Entry Connected(string name, bool foreign, TimeSpan at, bool warp = false)
	{
		var e = new Entry { Name = name, Foreign = foreign, Warp = warp, ConnectedAt = at, Group = Family(name) + (preferForeign && foreign ? "+exit" : "") };
		entries.Add(e); return e;
	}

	/// <summary>پایان مرحلهٔ ۱ نسبت به «اتصال»؛ null = هنوز هیچ روشی وصل نشده (انتظار تا سقف بودجه).</summary>
	internal TimeSpan? Phase1End => entries.Count == 0 ? (TimeSpan?)null : Budget.Phase1End(entries.Min(e => e.ConnectedAt));

	/// <summary>کمترین نمونهٔ معتبر پینگ (≥0)؛ ‎-1 اگر هیچ.</summary>
	internal static int BestPing(IEnumerable<int> samples)
	{
		var ok = samples.Where(x => x >= 0).ToList();
		return ok.Count == 0 ? -1 : ok.Min();
	}

	static int PingKey(Entry e) => e.Ping < 0 ? int.MaxValue : e.Ping;

	/// <summary>
	/// مرحلهٔ ۱: بهترینِ پینگ هر خانواده، بعد سه تای اول (پینگ نامعلوم آخر صف؛ تساوی ← زودتر وصل‌شده).
	/// 0.11.6: در خودکار اگر هیچ نامزدی خروجی خارجی ندارد ولی روشی با خروجی خارجی وصل شده، بهترینِ آن جای آخرین نامزد را می‌گیرد؛
	/// قبلاً روش‌های خارجی (پینگ بالاتر) اصلاً به مرحلهٔ ۲ نمی‌رسیدند و ترجیح خارجی هرگز اعمال نمی‌شد.
	/// </summary>
	internal List<Entry> PickFinalists(int n = -1)
	{
		var best = entries.GroupBy(e => e.Group)
			.Select(g => g.OrderBy(PingKey).ThenBy(e => e.ConnectedAt).First())
			.OrderBy(PingKey).ThenBy(e => e.ConnectedAt).ToList();
		int k = n < 0 ? Budget.Level.Finalists : n;
		var top = best.Take(k).ToList();
		if (preferForeign && k > 0 && top.Count == k && !top.Any(e => e.Foreign))
		{
			var f = best.Skip(k).FirstOrDefault(e => e.Foreign);
			if (f != null) top[k - 1] = f;
		}
		return top;
	}

	/// <summary>
	/// 0.11.6: انتخاب بدون مرحلهٔ ۲ (یک نامزد، یا وقت نماند) و «همه ناپایدار»: بهترین پینگ، با همان ترجیح خارجی در خودکار.
	/// قبلاً در این مسیر همیشه اولی (کمترین پینگ) انتخاب می‌شد.
	/// </summary>
	internal Entry PingWinner(IList<Entry> finalists)
	{
		if (finalists == null || finalists.Count == 0) return null;
		var byPing = finalists.OrderBy(PingKey).ThenBy(e => e.ConnectedAt).ToList();
		var top = byPing[0];
		if (preferForeign && !top.Foreign)
		{
			var f = byPing.FirstOrDefault(e => e.Foreign && e.Ping >= 0);
			if (f != null && (top.Ping < 0 || ForeignClose(f.Ping, top.Ping))) return f;
		}
		return top;
	}

	/// <summary>امتیاز تأخیر مرحلهٔ ۲ از نمونه‌ها (میلی‌ثانیه، ‎-1 = بی‌جواب). بی‌نهایت = ناپایدار یا بی‌نمونه.</summary>
	internal static double DelayScore(IList<int> samples, out int ok, out int median)
	{
		ok = 0; median = -1;
		if (samples == null || samples.Count == 0) return double.PositiveInfinity;
		var good = samples.Where(x => x >= 0).OrderBy(x => x).ToList();
		ok = good.Count;
		double success = (double)good.Count / samples.Count;
		if (good.Count == 0 || success < MinSuccess) return double.PositiveInfinity;
		median = good[(good.Count - 1) / 2];
		double mean = good.Average(), sd = Math.Sqrt(good.Sum(x => (x - mean) * (x - mean)) / good.Count);
		double loss = samples.Count >= MinSamplesForLoss ? (1 - success) * 1000 : 0;
		return median + 0.5 * sd + loss;
	}

	/// <summary>
	/// جریمهٔ پهنای باند: میلی‌ثانیهٔ لازم برای ۲۵۶ کیلوبایت با سرعت اندازه‌گیری‌شده × ۰٫۲۵، حداکثر ۳۰۰۰.
	/// ۱ مگابایت بر ثانیه ≈ +۶۲، ۱۰۰ کیلوبایت ≈ +۶۲۵، ۸ کیلوبایت (Psiphon هلند اجرای ۴) = +۳۰۰۰. bytes&lt;0 = آزمون اجرا نشد (بی‌جریمه).
	/// </summary>
	internal static double BandwidthPenalty(long bytes, int ms)
	{
		if (bytes < 0) return 0;
		if (bytes == 0 || ms <= 0) return BwMaxPenalty;
		double msFor = BwBytes * (double)ms / bytes;
		return Math.Min(BwMaxPenalty, msFor * BwWeight);
	}

	internal void Scored(Entry e, IList<int> samples, long bwBytes = -1, int bwMs = -1)
	{
		e.DelayPart = DelayScore(samples, out e.Ok, out e.Median);
		e.Total = samples?.Count ?? 0;
		e.BwBytesGot = bwBytes; e.BwMs = bwMs;
		e.BwPart = BandwidthPenalty(bwBytes, bwMs);
		e.Score = e.DelayPart + e.BwPart;
	}

	/// <summary>
	/// برندهٔ نهایی از نامزدها: کمترین امتیاز؛ تا ۱۰٪ بدتر از آن مساوی است و از میان مساوی‌ها روش WARP، بعد زودتر وصل‌شده برنده است.
	/// در حالت خودکار بهترین خروجی غیرایرانیِ پایدار برنده است اگر حداکثر ۲ برابر + ۲۰۰ باشد (ForeignClose). هیچ نامزد پایدار: بهترینِ پینگ.
	/// </summary>
	internal Entry Winner(IList<Entry> finalists)
	{
		if (finalists == null || finalists.Count == 0) return null;
		var stable = finalists.Where(e => e.Stable).OrderBy(e => e.Score).ThenBy(PingKey).ToList();
		if (stable.Count == 0) return PingWinner(finalists);
		var top = stable[0];
		var best = stable.Where(e => e.Score <= top.Score * TieTolerance)
			.OrderByDescending(e => e.Warp).ThenBy(e => e.ConnectedAt).First();
		if (preferForeign && !best.Foreign)
		{
			var f = stable.FirstOrDefault(e => e.Foreign);
			if (f != null && ForeignClose(f.Score, top.Score)) return f;
		}
		return best;
	}
}
