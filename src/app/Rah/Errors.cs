using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Rah;

/// <summary>
/// کدهای خطای راه (v0.10.6؛ E110–E114 برای اتصال مستقیم در v0.11.0؛ E115–E118 برای حالت ترکیبی در v0.12.0). هر خطا یک کد ثابت دارد که در لاگ، صفحهٔ برنامه و گزارش ورکر می‌آید.
/// دسته‌ها: 1xx مسابقهٔ روش‌ها • 2xx تونل sing-box • 3xx نگهبان اتصال • 4xx پاک‌سازی/ترمیم شبکه • 5xx کاربر/زمان • 9xx غیرمنتظره
/// </summary>
internal static class Err
{
	internal const string
		NoCandidates   = "E101", // هیچ روشی برای این حالت وجود ندارد (مثلاً Psiphon بدون psiphon-tunnel-core.exe)
		RaceFailed     = "E102", // هیچ روشی در ۹۰ ثانیه وصل نشد
		EngineExited   = "E103", // موتور aether یک روش زود بسته شد
		ExitIran       = "E104", // خروجی روش ایران بود و برای «رفع تحریم» رد شد
		NoIPv6         = "E105", // روش‌های NAT64 بدون IPv6 عمومی
		PsiphonMissing = "E106", // فایل psiphon-tunnel-core.exe پیدا نشد
		EngineMissing  = "E107", // aether.exe یا sing-box.exe پیدا نشد (آنتی‌ویروس؟)
		PortsBusy      = "E108", // v0.10.6: پورت‌های روش‌ها هنوز دست پردازش قبلی است (بعد از ۵ ثانیه صبر)
		ModeFallback   = "E109", // v0.10.6 fix2: اتصال دوبارهٔ خودکار در حالت تک‌روشی (WireGuard/MASQUE) دو بار شکست خورد → یک مسابقهٔ کامل (خودکار)
		BypassNoStrategy = "E110", // v0.11.0: اتصال مستقیم هیچ راهبرد (DNS رمزشده، تکه‌تکه کردن TLS، ByeDPI) پیدا نکرد که سایت‌های آزمون را باز کند
		BypassNat64Down  = "E111", // v0.11.0: IPv6 هست ولی هیچ دروازهٔ عمومی NAT64 جواب نداد (شاخهٔ NAT64 شکست؛ Psiphon بدون NAT64)
		BypassNoIPv6     = "E112", // v0.11.0: اینترنت IPv6 ندارد → شاخهٔ NAT64 اجرا نمی‌شود
		BypassPort       = "E113", // v0.11.0: پورت محلی موتور اتصال مستقیم آزاد نیست
		DirectEngine      = "E114", // v0.11.0: ciadpi.exe (ByeDPI) اجرا نشد یا وسط کار بسته شد
		HybridGoogleDown  = "E115", // v0.12.0: حالت ترکیبی — هیچ IP تمیز لبهٔ گوگل در اسکن جواب نداد؛ گوگل با IP همان DNS و شکستن TLS می‌رود
		HybridWarpDown    = "E116", // v0.12.0: حالت ترکیبی — WARP هنگام وصل شدن هنوز آماده نبود (گرم شدن ادامه دارد؛ تا آن موقع مستقیم)
		HybridDirectDown  = "E117", // v0.12.0: حالت ترکیبی — مستقیم (ByeDPI) سایت‌های آزمون را باز نکرد (در مسابقه می‌ماند؛ WARP جواب می‌دهد)
		HybridNoRoute     = "E118", // v0.12.0: حالت ترکیبی — نه مستقیم و نه WARP در مهلت کار نکرد
		WarpRegister      = RoutePlan.WarpRegister,      // E119 v0.11.1: ثبت‌نام WARP جواب نداد (از لاگ aether)
		WarpNoGateway     = RoutePlan.WarpNoGateway,     // E120 v0.11.1: هیچ دروازهٔ WARP در اسکن جواب نداد
		WarpTunnelBlocked = RoutePlan.WarpTunnelBlocked, // E121 v0.11.1: دروازه پیدا شد ولی تونل باز نشد (احتمالاً مسدود)
		WarpNoData        = RoutePlan.WarpNoData,        // E122 v0.11.1: تونل WARP باز شد ولی داده رد نکرد
		FreeNoList        = FreeConfig.FreeNoList, // E130 0.12.0-free-configs: فهرست «کانفیگ رایگان» دریافت نشد و حافظه‌ای هم نبود
		FreeNoneReached   = FreeConfig.FreeNoneReached, // E131 0.12.0-free-configs: هیچ سرور کانفیگ رایگان به دست‌دهی TCP/TLS جواب نداد
		FreeNoneWorked    = FreeConfig.FreeNoneWorked, // E132 0.12.0-free-configs: هیچ کانفیگ رایگان درخواست واقعی از داخل Xray را جواب نداد
		FreeWrongExit     = FreeConfig.FreeWrongExit, // E133 0.12.0-free-configs: کانفیگ‌های سالم خروجی کشور انتخابی را نداشتند
		TorNoBridge       = "E170", // 0.13.0-tor: «پل دستی» انتخاب شده ولی هیچ پل معتبری وارد نشده
		TorBootstrap      = "E171", // 0.13.0-tor: tor در مهلت به ۱۰۰٪ بوت نرسید (پل بسته است؟ پل دیگری امتحان کنید)
		TorMissing        = "E172", // 0.13.0-tor: engines\tor\tor.exe یا lyrebird.exe پیدا نشد
		FenixLogin        = FenixPlan.LoginNeeded, // E180 0.13.0-fenix: ورود به حساب موزیلا لازم است / منقضی شد
		FenixNotEntitled  = FenixPlan.NotEntitled, // E181 0.13.0-fenix: حساب اجازهٔ VPN فایرفاکس ندارد (403)
		FenixQuota        = FenixPlan.Quota,       // E182 0.13.0-fenix: سهمیهٔ ماهانه تمام شد (429)
		FenixRegion       = FenixPlan.Region,      // E183 0.13.0-fenix: موزیلا این کشور را سرویس نمی‌دهد (451)
		FenixServer       = FenixPlan.ServerErr,   // E184 0.13.0-fenix: سرور Guardian خطا داد
		FenixNoServer     = FenixPlan.NoServer,    // E185 0.13.0-fenix: فهرست سرورهای Fastly دریافت نشد
		FenixCheck        = FenixPlan.BrowserCheck, // E186 0.13.0-test3: Fastly (CDN موزیلا) بررسی مرورگر خواست (406)
		GhostLogin        = GhostPlan.LoginNeeded, // E187 0.13.0-test5: ورود Ghostunnel لازم است
		GhostQuota        = GhostPlan.Quota,       // E188 سهمیهٔ Ghostunnel تمام شد
		GhostDeviceLimit  = GhostPlan.DeviceLimit, // E189
		GhostNoServer     = GhostPlan.NoServer,    // E190
		GhostApiDown      = GhostPlan.ApiDown,     // E191 API از داخل واسط جواب نداد
		GhostTransport    = GhostPlan.TransportDown, // E192
		GhostPremium      = GhostPlan.Premium,     // E193
		GhostTwoFactor    = GhostPlan.TwoFactor,   // E194 (E195–E199 retired with route64, not reused)
		VeilLogin         = VeilPlan.LoginNeeded,   // E210 Veilora: لینک اشتراک گرفته نشده / منقضی شده
		VeilFetch         = VeilPlan.FetchDown,     // E211 دریافت اشتراک جواب نداد
		VeilNoServer      = VeilPlan.NoServer,      // E212 سرور قابل استفاده‌ای در اشتراک نیست
		VeilQuota         = VeilPlan.Quota,         // E213 سهمیه تمام / اشتراک منقضی
		VeilTransport     = VeilPlan.TransportDown, // E214 اتصال Veilora برقرار نشد
		SingBoxExited  = "E201", // sing-box هنگام راه‌اندازی بسته شد (لاگ sing-box.log)
		TunMissing     = "E202", // کارت شبکهٔ مجازی RahVPN ساخته نشد (wintun / دسترسی Administrator)
		NoSystemTraffic= "E203", // TUN بالا آمد ولی ترافیک سیستم از تونل رد نشد
		ConfigWrite    = "E204", // نوشتن sing-box.json ممکن نشد
		RulesMissing   = "E205", // فایل‌های قواعد ایران (geoip-ir / geosite-ir) نیست؛ فقط .ir مستقیم است
		DeadTunnel     = "E301", // نگهبان: تونل داده رد نمی‌کند → مسابقه از اول
		SingBoxDied    = "E302", // نگهبان: sing-box حین اتصال بسته شد
		EngineDied     = "E303", // نگهبان: موتور روش برنده حین اتصال بسته شد
		RetryFailed    = "E304", // اتصال دوباره خودکار ناموفق بود؛ تلاش بعدی با فاصله
		NetLost        = "E305", // v0.10.6: کارت شبکهٔ فیزیکی (Wi-Fi/کابل) قطع شد → قطع فوری و تمیز، انتظار برای شبکه
		NetChanged     = "E306", // v0.10.6: شبکهٔ فیزیکی عوض شد (Wi-Fi دیگر/کابل) → یک مسابقهٔ تازه
		OfflineWait    = "E307", // v0.10.6: تلاش ناموفق و اینترنت مستقیم هم نیست → به‌جای مسابقهٔ پشت‌سرهم، انتظار برای شبکه
		SilentDrop     = TelCodes.SilentDrop,    // E310 0.11.7: اتصال بی‌هیچ کد خطایی افتاد
		Stall          = TelCodes.Stall,         // E311 0.11.7: چند ثانیه داده رد نشد و بعد برگشت
		EngineRestart  = TelCodes.EngineRestart, // E312 0.11.7: نگهبان موتور را دوباره اجرا کرد
		WatchdogReconnect = TelCodes.WatchdogReconnect, // E313 0.11.7: نگهبان مسابقهٔ تازه شروع کرد
		DnsFail        = TelCodes.DnsFail,       // E314 0.11.7: DNS از داخل تونل جواب نداد
		SlowSpeed      = TelCodes.SlowSpeed,     // E315 0.11.7: سرعت دانلود روش برنده کم بود
		SlowConnect    = TelCodes.SlowConnect,   // E316 0.11.7: اتصال بیش از ۳۰ ثانیه طول کشید
		HighLatency    = TelCodes.HighLatency,   // E317 0.11.7: تاخیر بالای ۱٫۵ ثانیه
		UpdateCheck    = TelCodes.UpdateCheck,   // E601..E605 0.11.7: به‌روزرسانی داخل برنامه
		UpdateNoAsset  = TelCodes.UpdateNoAsset,
		UpdateDownload = TelCodes.UpdateDownload,
		UpdateVerify   = TelCodes.UpdateVerify,
		UpdateInstall  = TelCodes.UpdateInstall,
		TelemetryDropped = TelCodes.TelemetryDropped, // E701
		Crash          = TelCodes.Crash,         // E902 کرش (استثنای مدیریت‌نشده)
		UiException    = TelCodes.UiException,   // E903 استثنای رشتهٔ رابط
		NetNotReady    = "E308", // v0.10.6 fix2: کارت شبکه برگشت ولی اینترنت (DNS + مقصد خارجی) هنوز آماده نیست → صبر قبل از مسابقه
		AdapterLeft    = "E401", // بعد از قطع، کارت RahVPN جا مانده بود و حذف شد
		NetNotRestored = "E402", // بعد از پاک‌سازی، اینترنت مستقیم برنگشت → راه‌اندازی دوبارهٔ کارت شبکه
		NetRestartFail = "E403", // راه‌اندازی دوبارهٔ کارت شبکهٔ فیزیکی هم اینترنت را برنگرداند
		StraysKilled   = "E404", // موتورهای جامانده از اجرای قبلی بسته شدند
		TeardownIncomplete = "E405", // v0.10.6 fix2: بعد از قطع، هنوز کارت/مسیر RahVPN یا موتور جامانده بود → پاک‌سازی دوباره قبل از مسابقهٔ بعد
		Cancelled      = "E501", // لغو توسط کاربر
		Timeout        = "E502", // سقف ۴ دقیقه برای اتصال تمام شد
		Unexpected     = "E901"; // خطای پیش‌بینی‌نشده

	static readonly Dictionary<string, string> Fa = new()
	{
		[NoCandidates] = "هیچ روشی برای این حالت در دسترس نیست",
		[RaceFailed] = "هیچ روشی روی اینترنت شما وصل نشد",
		[EngineExited] = "موتور روش بسته شد",
		[ExitIran] = "خروجی ایران بود (برای رفع تحریم رد شد)",
		[NoIPv6] = "اینترنت شما IPv6 عمومی ندارد",
		[PsiphonMissing] = "فایل Psiphon پیدا نشد",
		[EngineMissing] = "فایل موتور پیدا نشد (آنتی‌ویروس را بررسی کنید)",
		[PortsBusy] = "پورت روش‌ها هنوز آزاد نشده",
		[ModeFallback] = "حالت انتخابی وصل نشد؛ مسابقهٔ کامل",
		[BypassNoStrategy] = "راهبرد عبوری از فیلتر پیدا نشد",
		[BypassNat64Down] = "دروازهٔ NAT64 در دسترس نبود",
		[BypassNoIPv6] = "بدون IPv6؛ شاخهٔ NAT64 اجرا نمی‌شود",
		[BypassPort] = "پورت موتور اتصال مستقیم آزاد نیست",
		[DirectEngine] = "موتور ByeDPI اجرا نشد",
		[HybridGoogleDown] = "IP تمیز گوگل پیدا نشد",
		[HybridWarpDown] = "WARP هنوز آماده نیست",
		[HybridDirectDown] = "اتصال مستقیم سایت‌های آزمون را باز نکرد",
		[HybridNoRoute] = "نه اتصال مستقیم و نه WARP وصل شد",
		[WarpRegister] = "ثبت‌نام WARP (api.devices.cloudflare.com) جواب نداد",
		[WarpNoGateway] = "هیچ دروازهٔ WARP در اسکن جواب نداد",
		[WarpTunnelBlocked] = "دروازهٔ WARP پیدا شد ولی تونل باز نشد (احتمالاً مسدود)",
		[WarpNoData] = "تونل WARP باز شد ولی داده رد نکرد",
		[FreeNoList] = "فهرست کانفیگ رایگان دریافت نشد",
		[FreeNoneReached] = "هیچ سرور کانفیگ رایگان جواب نداد",
		[FreeNoneWorked] = "هیچ کانفیگ رایگان کار نکرد",
		[FreeWrongExit] = "کانفیگ رایگانی با خروجی این کشور کار نکرد",
		[FenixCheck] = "موزیلا بررسی مرورگر خواست",
		[GhostLogin] = "ورود به حساب Ghostunnel لازم است",
		[GhostQuota] = "سهمیهٔ Ghostunnel تمام شده است",
		[GhostDeviceLimit] = "اتصال‌های Ghostunnel پر است",
		[GhostNoServer] = "سرور Ghostunnel در دسترس نیست",
		[GhostApiDown] = "API ‏Ghostunnel جواب نداد (فیلتر یا واسط قطع است)",
		[GhostTransport] = "اتصال Ghostunnel برقرار نشد",
		[GhostPremium] = "لوکیشن Ghostunnel پولی است",
		[GhostTwoFactor] = "کد دومرحله‌ای Ghostunnel لازم است",
		[VeilLogin] = "اشتراک Veilora گرفته نشده است",
		[VeilFetch] = "اشتراک Veilora دریافت نشد",
		[VeilNoServer] = "سرور Veilora در دسترس نیست",
		[VeilQuota] = "سهمیهٔ Veilora تمام شده است",
		[VeilTransport] = "اتصال Veilora برقرار نشد",
		[SingBoxExited] = "تونل sing-box بسته شد",
		[TunMissing] = "کارت شبکهٔ مجازی ساخته نشد",
		[NoSystemTraffic] = "ترافیک سیستم از تونل رد نشد",
		[ConfigWrite] = "پیکربندی تونل نوشته نشد",
		[RulesMissing] = "قواعد سایت‌های ایرانی پیدا نشد",
		[DeadTunnel] = "تونل داده رد نمی‌کند",
		[SingBoxDied] = "تونل حین اتصال بسته شد",
		[EngineDied] = "موتور روش حین اتصال بسته شد",
		[RetryFailed] = "اتصال دوباره ناموفق بود",
		[NetLost] = "اتصال شبکه (Wi-Fi/کابل) قطع شد",
		[NetChanged] = "شبکه عوض شد",
		[OfflineWait] = "اینترنت در دسترس نیست؛ منتظر شبکه",
		[NetNotReady] = "شبکه وصل شد ولی اینترنت هنوز آماده نیست",
		[AdapterLeft] = "کارت شبکهٔ جامانده حذف شد",
		[NetNotRestored] = "اینترنت بعد از قطع برنگشت",
		[NetRestartFail] = "اینترنت با راه‌اندازی دوبارهٔ کارت شبکه هم برنگشت",
		[StraysKilled] = "موتورهای جامانده بسته شدند",
		[TeardownIncomplete] = "پاک‌سازی قطع قبلی کامل نبود",
		[Cancelled] = "لغو شد",
		[Timeout] = "زمان اتصال تمام شد",
		[Unexpected] = "خطای پیش‌بینی‌نشده",
		[SilentDrop] = "اتصال بدون خطای مشخص قطع شد",
		[Stall] = "چند ثانیه داده رد نشد",
		[EngineRestart] = "موتور روش دوباره اجرا شد",
		[WatchdogReconnect] = "اتصال دوبارهٔ خودکار",
		[DnsFail] = "DNS از داخل تونل جواب نداد",
		[SlowSpeed] = "سرعت کم",
		[SlowConnect] = "اتصال طول کشید",
		[HighLatency] = "تاخیر زیاد",
		[UpdateCheck] = "بررسی به‌روزرسانی ناموفق بود",
		[UpdateNoAsset] = "نسخهٔ جدید برای این پردازنده نیست",
		[UpdateDownload] = "دانلود به‌روزرسانی ناموفق بود",
		[UpdateVerify] = "فایل به‌روزرسانی معتبر نبود",
		[UpdateInstall] = "نصب به‌روزرسانی ناموفق بود",
		[TelemetryDropped] = "گزارش‌های زیادی جا ماند",
		[Crash] = "برنامه کرش کرد",
		[UiException] = "خطای رابط برنامه",
	};
	internal static string Title(string code) => code != null && Fa.TryGetValue(code, out var t) ? t : "خطا";

	/// <summary>آخرین خطاها برای «کپی گزارش» و ارسال به ورکر.</summary>
	internal static readonly List<(DateTime At, string Code, string Detail)> Recent = new();
	internal static Action<string, string> Reporter; // (code, detail) → ورکر

	internal static string Note(string code, string detail = null)
	{
		lock (Recent) { Recent.Add((DateTime.Now, code, detail)); if (Recent.Count > 50) Recent.RemoveAt(0); }
		try
		{
			Directory.CreateDirectory(Paths.Logs);
			File.AppendAllText(Path.Combine(Paths.Logs, "errors.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{code}] {Title(code)} {detail}\r\n");
		}
		catch { }
		try { Reporter?.Invoke(code, detail); } catch { }
		return $"[{code}] {Title(code)}" + (string.IsNullOrEmpty(detail) ? "" : " — " + detail);
	}

	internal static string Report()
	{
		lock (Recent) return string.Join("\r\n", Recent.Select(r => $"{r.At:HH:mm:ss} [{r.Code}] {Title(r.Code)} {r.Detail}"));
	}
}

/// <summary>استثنای کددار؛ پیام آن همیشه با [Exxx] شروع می‌شود.</summary>
internal sealed class RahException : Exception
{
	internal readonly string Code;
	internal RahException(string code, string detail = null) : base(Err.Note(code, detail)) => Code = code;
}
