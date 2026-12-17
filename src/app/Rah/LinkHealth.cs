using System;

namespace Rah;

/// <summary>
/// 0.11.6 — پایش پیوستهٔ عبور داده و ترمیم سریع (درخواست کاربر ۲۰۲۶-۱۲-۱۷، موارد ۳ و ۴).
/// قبلاً: نگهبان هر ۵ ثانیه آزمون می‌کرد، بعد از سه شکست پشت‌سرهم (حدود ۲۰ ثانیه) فقط در لاگ می‌نوشت و هیچ ترمیمی نمی‌کرد
/// (اتصال دوبارهٔ خودکار حذف شده بود)؛ اگر موتور بعد از ضعیف شدن شبکه گیر می‌کرد، تونل تا قطع/وصل دستی یا تا تلاش‌های
/// کند خود موتور (backoff ده‌ها ثانیه‌ای) داده رد نمی‌کرد، و رابط همچنان «متصل» سبز نشان می‌داد.
/// حالا:
///   • وضعیت داده: بعد از NoDataAfterFails آزمون ناموفق پشت‌سرهم «متصل ولی داده رد نمی‌کند» (دکمهٔ قرمز)؛ با اولین آزمون موفق
///     همان لحظه به حالت عادی برمی‌گردد.
///   • فاصلهٔ آزمون: عادی OkIntervalMs، در وضعیت بد BadIntervalMs (برگشت داده سریع دیده شود).
///   • ترمیم (فقط وقتی شبکهٔ فیزیکی بالاست): بعد از RestartAfterSec بی‌داده، اجرای دوبارهٔ موتور روش (TUN و sing-box می‌مانند؛
///     اتصال‌های گیرکرده بسته می‌شوند و موتور با نشانی قبلی سریع وصل می‌شود)، حداکثر MaxRestarts بار با فاصلهٔ RestartGapSec؛
///     بعد از ReconnectAfterSec بی‌داده، مسابقهٔ تازه (حداکثر MaxAutoReconnects بار در AutoReconnectWindowSec).
///   • برگشت شبکه بعد از قطع/تعویض: اگر آزمون بعدی هنوز رد شد، موتور بی‌درنگ دوباره اجرا می‌شود (بدون انتظار RestartAfterSec).
/// منطق محض (زمان تزریق می‌شود)، آزمون در tools/tuntest.
/// </summary>
internal sealed class LinkHealth
{
	internal const int OkIntervalMs = 4000, BadIntervalMs = 1500, OkProbeTimeoutMs = 4000, BadProbeTimeoutMs = 3000;
	internal const int NoDataAfterFails = 2, MaxRestarts = 2, MaxAutoReconnects = 3;
	internal const double RestartAfterSec = 6, RestartGapSec = 10, ReconnectAfterSec = 28, AutoReconnectWindowSec = 300, NetBackRestartGapSec = 4;

	internal enum Act { None, ShowNoData, ShowOk, RestartEngine, Reconnect }

	bool noData, netWasDown; int fails, restarts; TimeSpan? badSince; TimeSpan lastRestart = TimeSpan.FromDays(-1);
	readonly System.Collections.Generic.Queue<TimeSpan> autoReconnects = new System.Collections.Generic.Queue<TimeSpan>();

	/// <param name="startNoData">TUN بالا آمد ولی آزمون پس از TUN رد شد (اتصال با وضعیت «داده رد نمی‌کند» شروع می‌شود)</param>
	internal LinkHealth(bool startNoData = false, TimeSpan? now = null)
	{
		if (startNoData) { noData = true; fails = NoDataAfterFails; badSince = now ?? TimeSpan.Zero; }
	}

	/// <summary>تونل تازه (بعد از هر اتصال یا اتصال دوبارهٔ خودکار): وضعیت داده از نو، ولی شمارش اتصال‌های دوبارهٔ خودکار می‌ماند.</summary>
	internal void Begin(bool startNoData, TimeSpan now)
	{
		noData = startNoData; fails = startNoData ? NoDataAfterFails : 0; badSince = startNoData ? now : (TimeSpan?)null;
		restarts = 0; netWasDown = false; lastRestart = TimeSpan.FromDays(-1);
	}

	internal bool NoData => noData;
	internal int Fails => fails;
	internal int Restarts => restarts;
	/// <summary>فاصله تا آزمون بعدی.</summary>
	internal int NextDelayMs => noData || fails > 0 ? BadIntervalMs : OkIntervalMs;
	/// <summary>مهلت آزمون بعدی (در وضعیت بد کوتاه‌تر تا برگشت داده زودتر دیده شود).</summary>
	internal int ProbeTimeoutMs => noData || fails > 0 ? BadProbeTimeoutMs : OkProbeTimeoutMs;

	/// <summary>شبکهٔ فیزیکی قطع یا عوض شد / برگشت.</summary>
	internal void NetChanged(bool up) { if (!up) netWasDown = true; }

	/// <summary>
	/// نتیجهٔ یک آزمون عبور داده. netUp: کارت فیزیکی مسیر پیش‌فرض بالاست. خروجی: یک کار برای رابط/تونل.
	/// ترتیب اولویت در یک آزمون ناموفق: اتصال دوباره > اجرای دوبارهٔ موتور > نمایش «داده رد نمی‌کند».
	/// </summary>
	internal Act Probe(bool ok, TimeSpan now, bool netUp)
	{
		if (ok)
		{
			bool was = noData;
			noData = false; fails = 0; badSince = null; restarts = 0; netWasDown = false;
			return was ? Act.ShowOk : Act.None;
		}
		fails++;
		badSince ??= now;
		bool show = false;
		if (!noData && fails >= NoDataAfterFails) { noData = true; show = true; }
		if (!netUp) { netWasDown = true; return show ? Act.ShowNoData : Act.None; }
		// شبکه برگشت ولی تونل هنوز داده رد نمی‌کند: موتور (با اتصال‌های مرده به شبکهٔ قبلی) همین حالا دوباره اجرا شود
		if (netWasDown)
		{
			netWasDown = false;
			if (now - lastRestart >= TimeSpan.FromSeconds(NetBackRestartGapSec)) { restarts++; lastRestart = now; badSince = now; return Act.RestartEngine; }
		}
		var bad = now - badSince.Value;
		if (bad >= TimeSpan.FromSeconds(ReconnectAfterSec) && AutoReconnectAllowed(now))
		{
			autoReconnects.Enqueue(now);
			badSince = now; restarts = 0;
			return Act.Reconnect;
		}
		if (bad >= TimeSpan.FromSeconds(RestartAfterSec) && restarts < MaxRestarts && now - lastRestart >= TimeSpan.FromSeconds(RestartGapSec))
		{
			restarts++; lastRestart = now;
			return Act.RestartEngine;
		}
		return show ? Act.ShowNoData : Act.None;
	}

	/// <summary>سقف اتصال دوبارهٔ خودکار (تونلی که هرگز داده رد نمی‌کند، مثلاً به‌خاطر VPN دیگر، حلقهٔ بی‌پایان نسازد).</summary>
	internal bool AutoReconnectAllowed(TimeSpan now)
	{
		while (autoReconnects.Count > 0 && now - autoReconnects.Peek() > TimeSpan.FromSeconds(AutoReconnectWindowSec)) autoReconnects.Dequeue();
		return autoReconnects.Count < MaxAutoReconnects;
	}
	/// <summary>یک اتصال دوبارهٔ خودکار از بیرون (مثلاً sing-box بسته شد) ثبت می‌شود؛ false اگر سقف پر است.</summary>
	internal bool TakeAutoReconnect(TimeSpan now)
	{
		if (!AutoReconnectAllowed(now)) return false;
		autoReconnects.Enqueue(now); return true;
	}

	/// <summary>
	/// تأخیر تلاش بعدی وقتی اتصال دوبارهٔ خودکار وصل نشد (شبکهٔ ضعیف): کوتاه و با سقف کم (۲، ۴، ۸، بعد همیشه ۱۰ ثانیه)؛
	/// قبلاً اصلاً تلاش دوباره نبود.
	/// </summary>
	internal static int RetryDelayMs(int attempt) => attempt <= 0 ? 2000 : Math.Min(10000, 2000 << Math.Min(attempt, 3));
}

/// <summary>
/// 0.11.6 — تنظیم موتور aether برای برگشت سریع بعد از افت شبکه (مورد ۴) و سربار کمتر هر اتصال (مورد ۷). متغیرهای محیطی رسمی
/// aether 2.4.0 (aether --help). پیش‌فرض‌های aether برای سرور/دسک‌تاپ پایدار است، نه شبکهٔ ضعیف ایران:
///   • MASQUE روی HTTP/2: keepalive هر ۱۵ ثانیه و ۲۰ ثانیه مهلت جواب → اتصال مرده تا ۳۵ ثانیه دیده نمی‌شد (تونل «وصل» ولی بی‌داده)؛
///     حالا ۵ + ۸ = ۱۳ ثانیه.
///   • WireGuard: ۱۰ ثانیه سکوت تا «مرده» → ۸؛ فاصلهٔ اتصال دوباره بعد از افت ۲ → ۱ ثانیه.
///   • AETHER_ROUTE_SNIFF: aether برای قواعد مسیر خودش (که راه استفاده نمی‌کند) تا ۴۰۰ میلی‌ثانیه منتظر اولین بایت هر اتصال
///     می‌ماند؛ sing-box خودش sniff می‌کند. خاموش = بدون تأخیر اضافه برای پروتکل‌هایی که اول سرور حرف می‌زند.
/// </summary>
internal static class EngineTune
{
	internal static readonly (string Key, string Value)[] AetherEnv =
	{
		("AETHER_MASQUE_H2_KEEPALIVE_SECS", "5"), ("AETHER_MASQUE_H2_KEEPALIVE_TIMEOUT_SECS", "8"),
		("AETHER_WG_STALE_SECS", "8"), ("AETHER_MASQUE_RECONNECT_SECS", "1"), ("AETHER_WG_RECONNECT_SECS", "1"),
		("AETHER_ROUTE_SNIFF", "0"),
	};
	/// <summary>حداکثر زمان تا دیده شدن اتصال مردهٔ MASQUE/HTTP2 (keepalive + مهلت جواب).</summary>
	internal static int MasqueDeadDetectSec => Get("AETHER_MASQUE_H2_KEEPALIVE_SECS", 15) + Get("AETHER_MASQUE_H2_KEEPALIVE_TIMEOUT_SECS", 20);
	internal static int Get(string key, int def) { foreach (var (k, v) in AetherEnv) if (k == key && int.TryParse(v, out int x)) return x; return def; }
}
