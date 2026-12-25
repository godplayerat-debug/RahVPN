using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Rah;

/// <summary>v0.11.2: تصمیم‌های کوچک بدون وابستگی به ویندوز/رابط تا آزمون واحد داشته باشند (tools/tuntest).</summary>
internal static class FlowPolicy
{
	internal enum ToggleAction { Cancel, Disconnect, Connect, QueueConnect }

	/// <summary>
	/// دکمهٔ اتصال/لغو/قطع. باگ 0.11.1 (کاربر زیاد «لغو» و بلافاصله «اتصال» می‌زند): تا پاک‌سازی جریانِ لغوشده تمام نشده بود
	/// flowCts هنوز null نبود، پس کلیک دوم دوباره «لغو» حساب می‌شد (یک خط «لغو توسط کاربر» اضافه و بی‌اثر) و کلیک «اتصال» گم می‌شد؛
	/// در حال قطع (stopping) هم کلیک کلاً نادیده گرفته می‌شد. حالا کلیک روی جریانی که لغوش درخواست شده یا در حال قطع است، یک اتصال
	/// در صف می‌گذارد که بعد از پایان پاک‌سازی اجرا می‌شود (Exclusive منتظر قفل جریان می‌ماند).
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
	/// مقایسهٔ نسخه‌ها (۴ عدد اول). باگ: Regex «\d+» در .NET رقم‌های فارسی/عربی (۰-۹) را هم می‌گیرد و int.Parse روی آن‌ها
	/// FormatException می‌دهد (و عدد خیلی بزرگ OverflowException)؛ این استثنا از CheckAsync بیرون می‌زد و کل بررسی نسخه/اعلان‌ها
	/// بی‌صدا شکست می‌خورد. حالا رقم‌های فارسی/عربی به لاتین تبدیل و عدد بزرگ محدود می‌شود؛ هرگز استثنا نمی‌دهد.
	/// </summary>
	internal static int Compare(string a, string b)
	{
		var x = Parts(a); var y = Parts(b);
		for (int k = 0; k < 4; k++) if (x[k] != y[k]) return x[k].CompareTo(y[k]);
		return 0;
	}
	/// <summary>«0.11.2+5882b30…» → «0.11.2»؛ خالی/نامعتبر → fallback.</summary>
	internal static string Plain(string info, string fallback)
	{
		if (string.IsNullOrWhiteSpace(info)) return fallback;
		int i = info.IndexOf('+'); string v = (i >= 0 ? info.Substring(0, i) : info).Trim();
		return Regex.IsMatch(v, "^[0-9]+(\\.[0-9]+){1,3}([-.][0-9A-Za-z.]+)?$") ? v : fallback;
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

internal static class Cleanup
{
	/// <summary>
	/// v0.11.2: بستن هم‌زمان چند موتور (هر Dispose یک taskkill /T و تا چند ثانیه انتظار دارد). قبلاً بازنده‌های مسابقه پشت‌سرهم
	/// بسته می‌شدند و با ۵ تا ۸ روش، بین «✓ وصل شد» و «راه‌اندازی تونل سراسری» چند ثانیه تا ده‌ها ثانیه بی‌خبر می‌گذشت.
	/// حداکثر capMs صبر؛ استثنای هر Dispose بلعیده می‌شود. true اگر همه در مهلت تمام شدند.
	/// </summary>
	/// <summary>
	/// 0.13.0-test2 (E404/E405): every background disposal is tracked. Before, only the race's own pendingCleanup was awaited by the next race;
	/// engines dropped by the TUN gate and unused backups were disposed fire-and-forget, so a reconnect that started while they were still exiting
	/// killed them as «strays» (E404) and counted them as leftovers (E405).
	/// </summary>
	static readonly List<System.Threading.Tasks.Task> pending = new List<System.Threading.Tasks.Task>();
	internal static System.Threading.Tasks.Task Track(System.Threading.Tasks.Task t)
	{
		lock (pending) { pending.RemoveAll(x => x.IsCompleted); pending.Add(t); }
		return t;
	}
	/// <summary>Dispose these in the background (DisposeAll, capMs), tracked.</summary>
	internal static System.Threading.Tasks.Task Background(IEnumerable<IDisposable> items, int capMs)
	{
		var l = items.Where(x => x != null).ToList();
		return Track(System.Threading.Tasks.Task.Run(() => { DisposeAll(l, capMs); }));
	}
	/// <summary>Completes when every tracked disposal started so far has finished.</summary>
	internal static System.Threading.Tasks.Task Pending() { lock (pending) { pending.RemoveAll(x => x.IsCompleted); return System.Threading.Tasks.Task.WhenAll(pending.ToArray()); } }
	internal static bool Busy { get { lock (pending) { pending.RemoveAll(x => x.IsCompleted); return pending.Count > 0; } } }

	internal static bool DisposeAll(IEnumerable<IDisposable> items, int capMs)
	{
		// نخ جدا برای هر موتور (نه Task.Run): Dispose با taskkill/WaitForExit مسدود می‌شود و روی ماشین کم‌هسته استخر نخ‌ها
		// آن‌ها را پشت‌سرهم اجرا می‌کرد (آزمون: ۵ × ۴۰۰ میلی‌ثانیه = ۱٫۶ ثانیه به جای ۰٫۴)
		var threads = items.Where(x => x != null).Select(x => new System.Threading.Thread(() => { try { x.Dispose(); } catch { } }) { IsBackground = true }).ToList();
		foreach (var t in threads) t.Start();
		var sw = System.Diagnostics.Stopwatch.StartNew();
		bool all = true;
		foreach (var t in threads) all &= t.Join(Math.Max(0, capMs - (int)sw.ElapsedMilliseconds));
		return all;
	}
}
