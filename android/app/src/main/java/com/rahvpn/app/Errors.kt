package com.rahvpn.app

import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/**
 * کدهای خطای راه — همان کدهای Errors.cs ویندوز (v0.12.0). کدهایی که فقط به ویندوز مربوط‌اند (کارت Wintun، sing-box، ترمیم کارت شبکه)
 * روی اندروید هرگز ساخته نمی‌شوند ولی برای یکسان ماندن گزارش‌ها همین‌جا تعریف شده‌اند.
 * دسته‌ها: 1xx مسابقهٔ روش‌ها • 2xx تونل • 3xx نگهبان اتصال • 4xx پاک‌سازی • 5xx کاربر/زمان • 9xx غیرمنتظره
 */
object Err {
    const val NoCandidates = "E101"; const val RaceFailed = "E102"; const val EngineExited = "E103"; const val ExitIran = "E104"
    const val NoIPv6 = "E105"; const val PsiphonMissing = "E106"; const val EngineMissing = "E107"; const val PortsBusy = "E108"
    const val HelperNoStrategy = "E110"; const val HelperNat64Down = "E111"; const val HelperNoIPv6 = "E112"; const val HelperPort = "E113"   // was Outline* before the method was removed; codes unchanged
    const val DirectEngine = "E114"; const val HybridGoogleDown = "E115"; const val HybridWarpDown = "E116"; const val HybridDirectDown = "E117"
    const val HybridNoRoute = "E118"
    // v0.11.0: چرا موتور WARP (aether) در مهلت مسابقه وصل نشد — از لاگ خودش (Plan.warpDiag)
    const val WarpRegister = "E119"; const val WarpNoGateway = "E120"; const val WarpTunnelBlocked = "E121"; const val WarpNoData = "E122"
    // ۰٫۱۳: کانفیگ WireGuard (رایگان/Windscribe/Proton) — همان E130–E133 ویندوز (FreeConfig)
    const val FreeNoList = "E130"; const val FreeNoneReached = "E131"; const val FreeNoneWorked = "E132"; const val FreeWrongExit = "E133"
    // ۰٫۱۳: Tor — همان E170–E172 ویندوز
    const val TorNoBridge = "E170"; const val TorBootstrap = "E171"; const val TorMissing = "E172"
    // ۰٫۱۳: فنیکس (E180–E186، همان FenixPlan) و Ghostunnel (E187–E194؛ E195–E199 با route64 بازنشسته و دوباره استفاده نمی‌شوند)
    const val FenixLogin = "E180"; const val FenixNotEntitled = "E181"; const val FenixQuota = "E182"; const val FenixRegion = "E183"
    const val FenixServer = "E184"; const val FenixNoServer = "E185"; const val FenixCheck = "E186"
    const val GhostLogin = "E187"; const val GhostQuota = "E188"; const val GhostDeviceLimit = "E189"; const val GhostNoServer = "E190"
    const val GhostApiDown = "E191"; const val GhostTransport = "E192"; const val GhostPremium = "E193"; const val GhostTwoFactor = "E194"
    // Veilora (E210–E214؛ E195–E199 با route64 بازنشسته‌اند و دوباره استفاده نمی‌شوند)
    const val VeiloraLogin = "E210"; const val VeiloraNoLink = "E211"; const val VeiloraQuota = "E212"
    const val VeiloraNoServer = "E213"; const val VeiloraTransport = "E214"
    // Windscribe in-app account (E215–E220, WindsPlan)
    const val WindsLogin = "E215"; const val WindsCaptcha = "E216"; const val WindsQuota = "E217"
    const val WindsNoServer = "E218"; const val WindsApiDown = "E219"; const val WindsConfig = "E220"
    const val TunMissing = "E202"; const val NoSystemTraffic = "E203"
    const val DeadTunnel = "E301"; const val EngineDied = "E303"; const val NetLost = "E305"; const val NetNotReady = "E308"
    const val StraysKilled = "E404"; const val TeardownIncomplete = "E405"
    const val Cancelled = "E501"; const val Timeout = "E502"; const val Unexpected = "E901"

    private val fa = mapOf(
        NoCandidates to "هیچ روشی برای این حالت در دسترس نیست", RaceFailed to "هیچ روشی روی اینترنت شما وصل نشد",
        EngineExited to "موتور روش بسته شد", ExitIran to "خروجی ایران بود (برای رفع تحریم رد شد)",
        NoIPv6 to "اینترنت شما IPv6 عمومی ندارد", PsiphonMissing to "فایل Psiphon پیدا نشد",
        EngineMissing to "فایل موتور پیدا نشد", PortsBusy to "پورت روش‌ها هنوز آزاد نشده",
        HelperNoStrategy to "راهبرد عبوری از فیلتر پیدا نشد", HelperNat64Down to "دروازهٔ NAT64 در دسترس نبود",
        HelperNoIPv6 to "بدون IPv6؛ شاخهٔ NAT64 اجرا نمی‌شود", HelperPort to "پورت موتور کمکی آزاد نیست",
        DirectEngine to "موتور ByeDPI اجرا نشد", HybridGoogleDown to "IP تمیز گوگل پیدا نشد", HybridWarpDown to "WARP هنوز آماده نیست",
        HybridDirectDown to "اتصال مستقیم سایت‌های آزمون را باز نکرد", HybridNoRoute to "نه اتصال مستقیم و نه WARP وصل شد",
        WarpRegister to "ثبت‌نام WARP (api.devices.cloudflare.com) جواب نداد", WarpNoGateway to "هیچ دروازهٔ WARP در اسکن جواب نداد",
        WarpTunnelBlocked to "دروازهٔ WARP پیدا شد ولی تونل باز نشد (احتمالاً مسدود)", WarpNoData to "تونل WARP باز شد ولی داده رد نکرد",
        FreeNoList to "کانفیگ WireGuard در دسترس نیست", FreeNoneReached to "هیچ سرور کانفیگ به دست‌دهی جواب نداد",
        FreeNoneWorked to "هیچ کانفیگ WireGuard درخواست واقعی را جواب نداد", FreeWrongExit to "کانفیگ سالم با خروجی کشور انتخابی نبود",
        TorNoBridge to "پل دستی Tor وارد نشده است", TorBootstrap to "Tor در مهلت به بوت کامل نرسید (پل بسته است؟)",
        TorMissing to "فایل موتور Tor یا lyrebird پیدا نشد",
        FenixLogin to "ورود به حساب فایرفاکس لازم است (یا ورود منقضی شده)", FenixNotEntitled to "حساب اجازهٔ VPN فایرفاکس ندارد",
        FenixQuota to "سهمیهٔ VPN فایرفاکس تمام شده است", FenixRegion to "موزیلا این کشور را سرویس نمی‌دهد",
        FenixServer to "سرور VPN فایرفاکس خطا داد", FenixNoServer to "فهرست سرورهای VPN فایرفاکس دریافت نشد",
        FenixCheck to "CDN موزیلا بررسی مرورگر خواست",
        GhostLogin to "ورود به حساب Ghostunnel لازم است (یا ورود منقضی شده)", GhostQuota to "سهمیهٔ Ghostunnel تمام شده است",
        GhostDeviceLimit to "همهٔ اتصال‌های پلن Ghostunnel در حال استفاده‌اند", GhostNoServer to "سرور Ghostunnel در دسترس نیست",
        GhostApiDown to "API ‏Ghostunnel از داخل واسط جواب نداد", GhostTransport to "اتصال Ghostunnel برقرار نشد",
        GhostPremium to "این لوکیشن Ghostunnel پولی است", GhostTwoFactor to "کد تأیید دومرحله‌ای Ghostunnel لازم است",
        VeiloraLogin to "ورود به حساب Veilora در سایت رسمی لازم است (یا ورود تمام نشده)",
        VeiloraNoLink to "لینک اشتراک Veilora گرفته نشده یا دیگر معتبر نیست؛ از تنظیمات دوباره وارد سایت رسمی شوید",
        VeiloraQuota to "سهمیهٔ Veilora تمام شده است",
        VeiloraNoServer to "سرور Veilora در اشتراک پیدا نشد (یا سرور کشور انتخابی نیست)",
        VeiloraTransport to "اتصال Veilora برقرار نشد (اشتراک یا سرورها جواب ندادند)",
        WindsLogin to "نام کاربری یا رمز Windscribe درست نیست (یا ورود منقضی شده)",
        WindsCaptcha to "Windscribe کد کپچا یا تأیید دومرحله‌ای می‌خواهد",
        WindsQuota to "سهمیهٔ ماهانهٔ Windscribe تمام شده یا درخواست‌ها زیاد شده است",
        WindsNoServer to "سرور مجاز Windscribe برای این حساب پیدا نشد",
        WindsApiDown to "API ‏Windscribe جواب نداد (فیلتر یا واسط قطع است)",
        WindsConfig to "کانفیگ Windscribe ساخته نشد",
        TunMissing to "تونل VPN ساخته نشد", NoSystemTraffic to "ترافیک گوشی از تونل رد نشد",
        DeadTunnel to "تونل داده رد نمی‌کند", EngineDied to "موتور روش حین اتصال بسته شد", NetLost to "اتصال شبکه (Wi-Fi/داده) قطع شد",
        NetNotReady to "شبکه وصل شد ولی اینترنت هنوز آماده نیست", StraysKilled to "موتورهای جامانده بسته شدند",
        TeardownIncomplete to "پاک‌سازی قطع قبلی کامل نبود", Cancelled to "لغو شد", Timeout to "زمان اتصال تمام شد",
        Unexpected to "خطای پیش‌بینی‌نشده")

    fun title(code: String?) = fa[code] ?: "خطا"

    /** آخرین خطاها برای «کپی گزارش عیب‌یابی». */
    val recent = ArrayList<String>()
    /** (code, detail) → ورکر؛ App تنظیم می‌کند. */
    @Volatile var reporter: ((String, String?) -> Unit)? = null
    @Volatile var logDir: File? = null

    fun note(code: String, detail: String? = null): String {
        val line = "${SimpleDateFormat("HH:mm:ss", Locale.US).format(Date())} [$code] ${title(code)} ${detail ?: ""}"
        synchronized(recent) { recent.add(line); if (recent.size > 50) recent.removeAt(0) }
        try {
            logDir?.let { d -> d.mkdirs(); File(d, "errors.log").appendText(SimpleDateFormat("yyyy-MM-dd ", Locale.US).format(Date()) + line + "\n") }
        } catch (_: Exception) { }
        try { reporter?.invoke(code, detail) } catch (_: Exception) { }
        return "[$code] ${title(code)}" + if (detail.isNullOrEmpty()) "" else " — $detail"
    }

    fun report() = synchronized(recent) { recent.joinToString("\n") }
}
