using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// v0.11.0: «تاخیر» نمایش‌داده‌شده = زمان رفت‌وبرگشت واقعی از داخل تونل.
/// قبلاً زمان یک درخواست HTTP کامل با اتصال تازه (ConnectionClose) اندازه گرفته می‌شد: DNS (در شاخهٔ NAT64 از داخل موتور با DoH)،
/// اتصال تازهٔ موتور به مقصد (از دروازهٔ NAT64 / ByeDPI / جریان تازهٔ Psiphon)، تشخیص پروکسی سیستم و خود درخواست —
/// یعنی چند رفت‌وبرگشت و بسیار پرنوسان (اغلب ۱ تا ۴ ثانیه). اتصال TCP تا sing-box هم محلی است (TUN آن را همان‌جا می‌پذیرد)،
/// پس زمان connect هم معیار نیست. حالا یک اتصال HTTP نگه‌داشته (keep-alive) از داخل TUN باز می‌ماند و زمان درخواست‌های
/// روی همان اتصال گرم سنجیده می‌شود؛ کمترینِ چند نمونه = یک رفت‌وبرگشت تا اینترنت از مسیر تونل (برای همهٔ روش‌ها یکسان).
/// </summary>
internal static class Latency
{
	internal const string DefaultUrl = "http://www.gstatic.com/generate_204";
	/// <summary>
	/// 0.11.6 fix (مورد ۳، ویدیو ۲۰۲۶-۱۲-۱۸): برای روش‌های موتور rah-outline (direct-nat64، outline-nat64، outline-psiphon…) «تاخیر از
	/// داخل تونل» همیشه «جواب نداد» بود در حالی که تونل کار می‌کرد (پینگ اسپیدتست ۱۲۱–۱۳۳ ms). دو علت:
	///   ۱) HTTP سادهٔ پورت 80 (بی‌SNI): راهبردهای شکستن TLS روی آن کاری نمی‌کنند و فیلتر Host آن را می‌بندد — همان چیزی که v0.11.2
	///      برای آزمون‌های تونل (TunProbe، همه HTTPS) پیدا کرد. برای این روش‌ها حالا HTTPS (همان راهی که مرورگر می‌رود).
	///   ۲) نمونهٔ اول اتصال تازه می‌سازد (DNS از داخل موتور، اتصال از دروازهٔ NAT64 / جریان تازهٔ Psiphon، TLS) و از مهلت ۳ ثانیه
	///      بیشتر طول می‌کشید؛ با timeout اتصال دور ریخته می‌شد و نمونهٔ بعد دوباره همان هزینه را می‌داد → هرگز اتصال گرم نمی‌شد.
	///      حالا نمونهٔ اول هر سنجش مهلت FirstSampleTimeoutMs دارد.
	/// </summary>
	internal const string HttpsUrl = "https://www.gstatic.com/generate_204";
	internal const int FirstSampleTimeoutMs = 6000;
	internal static string UrlFor(bool engineMethod) => engineMethod ? HttpsUrl : DefaultUrl;
	internal const int Samples = 3;
	/// <summary>متن «بی‌جواب» (0.11.6 fix: قبلاً «—»، که با «هنوز سنجیده نشده» یکی بود).</summary>
	internal const string NoAnswer = "جواب نداد", NotMeasured = "—";

	/// <summary>نمایش: ‎-1 (بی‌جواب) = «جواب نداد»؛ زیر یک ثانیه با ms؛ بالاتر با ثانیه؛ سقف ‎>9.9 s.</summary>
	internal static string Format(int ms) =>
		ms < 0 ? NoAnswer : ms < 1000 ? $"{ms} ms" : ms < 10000 ? (ms / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s" : ">9.9 s";

	/// <summary>کمترین نمونهٔ معتبر (≥0)؛ اگر هیچ نمونه‌ای نبود ‎-1.</summary>
	internal static int Best(IEnumerable<int> samples)
	{
		var ok = samples.Where(x => x >= 0).ToList();
		return ok.Count == 0 ? -1 : ok.Min();
	}

	static readonly object gate = new object();
	static HttpClient client; static int clientGen = int.MinValue; static string clientUrl;

	/// <summary>کلاینت مشترک هر اتصال (gen = شمارهٔ اتصال)؛ با اتصال تازه یا قطع، کلاینت قبلی دور ریخته می‌شود.</summary>
	static HttpClient For(int gen, string url)
	{
		lock (gate)
		{
			if (client != null && clientGen == gen && clientUrl == url) return client;
			try { client?.Dispose(); } catch { }
			// بدون پروکسی سیستم: درخواست خود برنامه همیشه از TUN می‌رود و تشخیص خودکار پروکسی (WPAD) چند ثانیه به نمونهٔ اول اضافه می‌کرد
			client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
			clientGen = gen; clientUrl = url;
			return client;
		}
	}

	/// <summary>پاک کردن کلاینت (قطع اتصال).</summary>
	internal static void Reset()
	{
		lock (gate) { try { client?.Dispose(); } catch { } client = null; clientGen = int.MinValue; }
	}

	/// <summary>
	/// چند درخواست پشت‌سرهم روی یک اتصال keep-alive؛ نمونهٔ اول (یا هر نمونه‌ای که اتصال را تازه باز کرد) شامل DNS و ساخت اتصال است
	/// و با «کمترین» کنار می‌رود. هر نمونه حداکثر timeoutMs؛ ‎-1 اگر هیچ‌کدام جواب نداد.
	/// </summary>
	internal static async Task<int> MeasureAsync(int gen, int timeoutMs = 3000, string url = DefaultUrl, int samples = Samples)
	{
		var got = new List<int>();
		HttpClient h;
		try { h = For(gen, url); } catch { return -1; }
		for (int i = 0; i < samples; i++)
		{
			var sw = Stopwatch.StartNew();
			try
			{
				using var cts = new System.Threading.CancellationTokenSource(i == 0 ? Math.Max(timeoutMs, FirstSampleTimeoutMs) : timeoutMs);
				using var r = await h.GetAsync(url, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false);
				sw.Stop();
				if ((int)r.StatusCode == 204 || r.IsSuccessStatusCode) got.Add((int)sw.ElapsedMilliseconds);
			}
			catch
			{
				// بی‌جواب در مهلت: نمونه‌های بعدی هم احتمالاً همین‌اند؛ اگر هنوز نمونهٔ خوبی نداریم، بیشتر صبر نمی‌کنیم
				if (got.Count == 0 && i >= 1) break;
			}
		}
		return Best(got);
	}
}
