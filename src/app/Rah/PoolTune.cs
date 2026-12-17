using System;
using System.Threading;

namespace Rah;

/// <summary>
/// 0.11.5-test — رفع E102 «موتورها وصل شدند ولی برنامه نفهمید» (آزمون میدانی ۲۰۲۶-۱۲-۱۷، سه بار پشت‌سرهم در خودکار).
/// ریشه: در .NET Framework خواندن خروجی هر موتور (RedirectStandardOutput/Error + BeginOutputReadLine روی لولهٔ ناهم‌زمان‌نشده)
/// برای هر جریان یک نخ thread pool را تا رسیدن خط بعد مسدود نگه می‌دارد؛ خودکار ۲۰ روش (و rah-outline/Psiphon/ciadpi) هم‌زمان
/// اجرا می‌کند، یعنی حدود ۵۰ نخ مسدود در برابر حداقل ۱۲ نخ (تعداد هسته). thread pool فقط حدود دو نخ در ثانیه اضافه می‌کند، پس
/// تایمرهای Task.Delay (حلقهٔ بررسی هر روش، تیک مسابقه) ده‌ها ثانیه دیر اجرا می‌شدند: در لاگ میدانی حلقهٔ هیچ روشی تا ثانیهٔ ۴۶
/// حتی یک بار اجرا نشد و حتی E102 «۳۰ ثانیه» در ثانیهٔ ۴۶ چاپ شد. با مهلت قدیمی ۹۰ ثانیه این تأخیر پنهان می‌ماند؛ بودجهٔ ۳۰ ثانیه‌ای
/// 0.11.5 آن را به شکست قطعی تبدیل کرد.
/// رفع: حداقل نخ‌های thread pool پیش از اجرای موتورها به اندازهٔ همهٔ جریان‌های خروجی + حاشیه بالا برده می‌شود (فقط بالا، هرگز پایین).
/// </summary>
internal static class PoolTune
{
	/// <summary>نخ‌هایی که هر موتور در بدترین حالت مسدود نگه می‌دارد (stdout + stderr).</summary>
	internal const int PerEngine = 2;
	/// <summary>حاشیه برای تایمرها، سنجش‌ها و اسکن نشانی‌ها.</summary>
	internal const int Headroom = 64;

	/// <summary>حداقل نخ لازم برای engines موتور هم‌زمان (حداقل ۱۲۸).</summary>
	internal static int Needed(int engines) => Math.Max(128, Math.Max(0, engines) * PerEngine + Headroom);

	/// <summary>بالا بردن حداقل نخ‌های worker و IO (هرگز پایین نمی‌آورد). خروجی: حداقل worker پس از تنظیم.</summary>
	internal static int Ensure(int engines)
	{
		int need = Needed(engines);
		ThreadPool.GetMinThreads(out int w, out int io);
		ThreadPool.GetMaxThreads(out int mw, out int mio);
		int nw = Math.Min(Math.Max(w, need), mw), nio = Math.Min(Math.Max(io, need), mio);
		if (nw != w || nio != io) ThreadPool.SetMinThreads(nw, nio);
		ThreadPool.GetMinThreads(out w, out _);
		return w;
	}

	/// <summary>وضعیت thread pool برای لاگ (نخ آزاد worker از حداکثر، حداقل).</summary>
	internal static string Describe()
	{
		ThreadPool.GetAvailableThreads(out int aw, out _); ThreadPool.GetMaxThreads(out int mw, out _); ThreadPool.GetMinThreads(out int nw, out _);
		return $"thread pool: {mw - aw} در کار، حداقل {nw}";
	}
}
