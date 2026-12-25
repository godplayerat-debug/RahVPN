using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.10.7 (خط پایدار): تصمیم‌های کوچک بدون وابستگی به ویندوز/رابط تا آزمون واحد داشته باشند (tools/stabletest).
/// برگرفته از 0.11.2 (f4c5945d9) با کمترین تغییر.
/// </summary>
internal static class FlowPolicy
{
	internal enum ToggleAction { Cancel, Disconnect, Connect, QueueConnect }

	/// <summary>
	/// دکمهٔ اتصال/لغو/قطع. باگ 0.10.6 (کاربر زیاد «لغو» و بلافاصله «اتصال» می‌زند): تا پاک‌سازی جریانِ لغوشده تمام نشده بود
	/// flowCts هنوز null نبود، پس کلیک دوم دوباره «لغو» حساب می‌شد و کلیک «اتصال» گم می‌شد؛ در حال قطع (stopping) هم کلیک
	/// کلاً نادیده گرفته می‌شد. حالا کلیک روی جریانی که لغوش درخواست شده یا در حال قطع است، یک اتصال در صف می‌گذارد که بعد از
	/// پایان پاک‌سازی اجرا می‌شود (Exclusive منتظر قفل جریان می‌ماند).
	/// </summary>
	internal static ToggleAction Toggle(bool stopping, bool flowActive, bool flowCancelRequested, bool tunnelUp)
	{
		if (stopping || (flowActive && flowCancelRequested)) return ToggleAction.QueueConnect;
		if (flowActive) return ToggleAction.Cancel;
		if (tunnelUp) return ToggleAction.Disconnect;
		return ToggleAction.Connect;
	}
}

internal static class VersionCmp
{
	/// <summary>
	/// مقایسهٔ نسخه‌ها (۴ عدد اول). باگ: Regex «\d+» در .NET رقم‌های فارسی/عربی را هم می‌گیرد و int.Parse روی آن‌ها
	/// FormatException می‌دهد (و عدد خیلی بزرگ OverflowException)؛ کل بررسی نسخه/اعلان‌ها شکست می‌خورد.
	/// حالا رقم‌های فارسی/عربی به لاتین تبدیل و عدد بزرگ محدود می‌شود؛ هرگز استثنا نمی‌دهد.
	/// </summary>
	internal static int Compare(string a, string b)
	{
		var x = Parts(a); var y = Parts(b);
		for (int k = 0; k < 4; k++) if (x[k] != y[k]) return x[k].CompareTo(y[k]);
		return 0;
	}
	/// <summary>«0.10.7+5882b30…» → «0.10.7»؛ خالی/نامعتبر → fallback.</summary>
	internal static string Plain(string info, string fallback)
	{
		if (string.IsNullOrWhiteSpace(info)) return fallback;
		int i = info.IndexOf('+'); string v = (i >= 0 ? info.Substring(0, i) : info).Trim();
		return Regex.IsMatch(v, "^[0-9]+(\\.[0-9]+){1,3}([-.][0-9A-Za-z.]+)?$") ? v : fallback;
	}
	/// <summary>«0.10.7+5882b30abcdef» → «0.10.7+5882b30» (نسخه + ۷ نویسهٔ commit)؛ بدون commit همان نسخه.</summary>
	internal static string Short(string info, string fallback)
	{
		if (string.IsNullOrWhiteSpace(info)) return fallback;
		int i = info.IndexOf('+');
		return i > 0 && info.Length > i + 8 ? info.Substring(0, i + 8) : info;
	}
	internal static string Latin(string s)
	{
		if (s == null) return "";
		var c = s.ToCharArray();
		for (int i = 0; i < c.Length; i++)
		{
			if (c[i] >= '\u06F0' && c[i] <= '\u06F9') c[i] = (char)('0' + (c[i] - '\u06F0'));      // فارسی
			else if (c[i] >= '\u0660' && c[i] <= '\u0669') c[i] = (char)('0' + (c[i] - '\u0660')); // عربی
		}
		return new string(c);
	}
	static long[] Parts(string s) => Regex.Matches(Latin(s), "[0-9]+").Cast<Match>().Take(4)
		.Select(m => long.TryParse(m.Value.Length > 15 ? m.Value.Substring(0, 15) : m.Value, out long v) ? v : 0L)
		.Concat(new long[4]).Take(4).ToArray();
}

/// <summary>
/// 0.10.7: کانال پایدار. برنامه هیچ به‌روزرسانی خودکاری ندارد (فقط نوار «نسخهٔ جدید — دانلود»)؛ این نوار فقط نسخهٔ جدیدتر
/// از همین خط پایدار (0.10.x) را پیشنهاد می‌دهد. نسخه‌های خط آزمایشی (0.11 / 0.12 / 0.13 …) فقط یک بار در لاگ گفته می‌شوند.
/// </summary>
internal static class UpdatePolicy
{
	internal enum Offer { None, Banner, LogOnly }

	internal static Offer For(string latest, string current)
	{
		if (string.IsNullOrWhiteSpace(latest) || VersionCmp.Compare(latest, current) <= 0) return Offer.None;
		return SameLine(latest, current) ? Offer.Banner : Offer.LogOnly;
	}

	/// <summary>هم‌خط = دو عدد اول نسخه برابر (0.10.7 و 0.10.9 بله؛ 0.10.7 و 0.12.0 نه).</summary>
	internal static bool SameLine(string a, string b) => VersionCmp.Compare(Line(a), Line(b)) == 0;

	static string Line(string v)
	{
		var m = Regex.Matches(VersionCmp.Latin(v), "[0-9]+").Cast<Match>().Take(2).Select(x => x.Value).ToList();
		while (m.Count < 2) m.Add("0");
		return m[0] + "." + m[1];
	}
}

/// <summary>
/// 0.10.7 (ایدهٔ 3fa4c41cc): «IP واقعی پیش از تونل» فقط بعد از پاک شدن باقی‌ماندهٔ خود RahVPN (کارت/مسیر/موتور) سنجیده می‌شود.
/// قبلاً این سنجش پیش از KillStrays/EnsureClean شروع می‌شد و می‌توانست از تونل جامانده رد شود؛ خروجی همان تونل «IP واقعی»
/// حساب می‌شد و بعداً E203 کاذب «VPN/پروکسی دیگر را ببندید» می‌آمد.
/// </summary>
internal static class OwnLeftovers
{
	internal static async Task<T> MeasureAfterCleanup<T>(Func<bool> leftovers, Action cleanup, Func<Task<T>> measure)
	{
		bool left; try { left = leftovers(); } catch { left = true; }
		if (left) try { cleanup(); } catch { }
		return await measure().ConfigureAwait(false);
	}
}

/// <summary>
/// 0.10.7 (برگرفته از f727f260b): بستن sing-box. مهلت Ctrl+C همان ۸ ثانیهٔ 0.10.6 می‌ماند. اگر sing-box به Ctrl+C جواب نداد و
/// کشته شد، پاک‌سازی DNS/مسیر خودش انجام نشده؛ پس پاک‌سازی ما هرگز رد نمی‌شود (حتی اگر کارت رفته باشد) و پیش از مسابقهٔ
/// بعدی (اتصال دوباره) تا ۱۰ ثانیه صبر می‌شود تا DNS سیستم جواب بدهد.
/// </summary>
internal static class StopPolicy
{
	/// <summary>مهلت بستن مؤدبانهٔ sing-box (همان 0.10.6؛ 0.11.6 آن را ۳ ثانیه کرده بود).</summary>
	internal const int SingBoxStopWaitMs = 8000;
	/// <summary>سقف صبر برای DNS سیستم پیش از مسابقهٔ تازه، فقط بعد از بستن اجباری sing-box.</summary>
	internal const int ReadyAfterForcedStopMs = 10000, ReadyGapMs = 700;

	/// <summary>بعد از بستن: پاک‌سازی (مسیرها، NRPT، کش DNS) لازم است؟ کشته شدن sing-box همیشه پاک‌سازی می‌خواهد.</summary>
	internal static bool NeedsCleanup(bool hadSingBox, bool forced, bool adapterPresent) => hadSingBox || forced || adapterPresent;

	/// <summary>تا ready() جواب مثبت بدهد صبر (حداکثر capMs). true = آماده. استثنا = آماده نیست.</summary>
	internal static async Task<bool> WaitReadyAsync(Func<bool> ready, int capMs, int gapMs, CancellationToken ct)
	{
		var sw = System.Diagnostics.Stopwatch.StartNew();
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			bool ok = false;
			try { ok = await Task.Run(ready, ct).ConfigureAwait(false); } catch (OperationCanceledException) { throw; } catch { }
			if (ok) return true;
			int left = capMs - (int)sw.ElapsedMilliseconds;
			if (left <= 0) return false;
			await Task.Delay(Math.Min(gapMs, left), ct).ConfigureAwait(false);
		}
	}
}
