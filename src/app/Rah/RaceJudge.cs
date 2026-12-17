using System;
using System.Collections.Generic;
using System.Linq;

namespace Rah;

/// <summary>
/// 0.11.4-test: داور مسابقهٔ روش‌ها، دو مرحله‌ای (درخواست کاربر ۲۰۲۶-۱۲-۱۷).
/// قبلاً «اولین روشی که وصل شد» برنده می‌شد، نه سریع‌ترین. حالا:
///   مرحلهٔ ۱ (۹ ثانیه): هر روشی که وصل شد پینگ می‌خورد و برای هر خانواده (WireGuard، MASQUE، Gool، Psiphon، Outline، اتصال مستقیم…)
///     فقط بهترینِ پینگ می‌ماند. اگر تا ۹ ثانیه هیچ روشی وصل نشد، مرحله تا ۳ ثانیه بعد از اولین اتصال ادامه دارد.
///   مرحلهٔ ۲ (۵٫۵ ثانیه): سه نامزد با بهترین پینگ هم‌زمان آزمون تأخیر واقعی (HTTPS از داخل همان روش) می‌گیرند؛
///     امتیاز = میانه + نصف نوسان (انحراف معیار) + جریمهٔ درخواست‌های بی‌جواب. کمترین امتیاز برنده است.
/// این کلاس هیچ شبکه یا پردازشی ندارد (قابل آزمون در tools/racetest).
/// </summary>
internal sealed class RaceJudge
{
	internal static readonly TimeSpan Phase1 = TimeSpan.FromSeconds(9);
	/// <summary>وقتی تا پایان ۹ ثانیه هیچ روشی وصل نشده: فرصت بقیه بعد از اولین اتصال.</summary>
	internal static readonly TimeSpan LateGrace = TimeSpan.FromSeconds(3);
	internal const int Phase2Ms = 5500, Finalists = 3;
	/// <summary>حداقل نسبت درخواست‌های موفق مرحلهٔ ۲ تا روش «پایدار» حساب شود.</summary>
	internal const double MinSuccess = 0.6;
	/// <summary>حالت خودکار: خروجی غیرایرانی (رفع تحریم) برنده است اگر امتیازش حداکثر این ضریب از بهترین بدتر باشد.</summary>
	internal const double ForeignTolerance = 1.5;

	internal sealed class Entry
	{
		internal string Name, Group; internal bool Foreign;
		internal TimeSpan ConnectedAt; internal int Ping = -1;
		internal double Score = double.PositiveInfinity; internal int Ok, Total, Median = -1;
		internal bool Stable => !double.IsPositiveInfinity(Score);
	}

	readonly bool preferForeign;
	readonly List<Entry> entries = new List<Entry>();
	internal IReadOnlyList<Entry> Entries => entries;
	internal RaceJudge(bool preferForeign) { this.preferForeign = preferForeign; }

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

	internal Entry Connected(string name, bool foreign, TimeSpan at)
	{
		var e = new Entry { Name = name, Foreign = foreign, ConnectedAt = at, Group = Family(name) + (preferForeign && foreign ? "+exit" : "") };
		entries.Add(e); return e;
	}

	/// <summary>پایان مرحلهٔ ۱ نسبت به شروع مسابقه؛ null = هنوز هیچ روشی وصل نشده (ادامهٔ انتظار تا سقف کل مسابقه).</summary>
	internal TimeSpan? Phase1End
	{
		get
		{
			if (entries.Count == 0) return null;
			var first = entries.Min(e => e.ConnectedAt);
			var late = first + LateGrace;
			return late > Phase1 ? late : Phase1;
		}
	}

	/// <summary>کمترین نمونهٔ معتبر پینگ (≥0)؛ ‎-1 اگر هیچ.</summary>
	internal static int BestPing(IEnumerable<int> samples)
	{
		var ok = samples.Where(x => x >= 0).ToList();
		return ok.Count == 0 ? -1 : ok.Min();
	}

	static int PingKey(Entry e) => e.Ping < 0 ? int.MaxValue : e.Ping;

	/// <summary>مرحلهٔ ۱: بهترینِ پینگ هر خانواده، بعد سه تای اول (پینگ نامعلوم آخر صف؛ تساوی ← زودتر وصل‌شده).</summary>
	internal List<Entry> PickFinalists(int n = Finalists) =>
		entries.GroupBy(e => e.Group)
			.Select(g => g.OrderBy(PingKey).ThenBy(e => e.ConnectedAt).First())
			.OrderBy(PingKey).ThenBy(e => e.ConnectedAt)
			.Take(n).ToList();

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
		return median + 0.5 * sd + (1 - success) * 1000;
	}

	internal void Scored(Entry e, IList<int> samples)
	{
		e.Score = DelayScore(samples, out e.Ok, out e.Median);
		e.Total = samples?.Count ?? 0;
	}

	/// <summary>
	/// برندهٔ نهایی از نامزدها: کمترین امتیاز تأخیر. در حالت خودکار بهترین خروجی غیرایرانیِ پایدار برنده است اگر حداکثر
	/// ۱٫۵ برابر بهترین باشد. اگر هیچ نامزدی پایدار نبود (مثلاً آزمون HTTPS همه‌جا بسته بود)، بهترینِ پینگ.
	/// </summary>
	internal Entry Winner(IList<Entry> finalists)
	{
		if (finalists == null || finalists.Count == 0) return null;
		var stable = finalists.Where(e => e.Stable).OrderBy(e => e.Score).ThenBy(PingKey).ToList();
		if (stable.Count == 0) return finalists.OrderBy(PingKey).ThenBy(e => e.ConnectedAt).First();
		var best = stable[0];
		if (preferForeign && !best.Foreign)
		{
			var f = stable.FirstOrDefault(e => e.Foreign);
			if (f != null && f.Score <= best.Score * ForeignTolerance) return f;
		}
		return best;
	}
}
