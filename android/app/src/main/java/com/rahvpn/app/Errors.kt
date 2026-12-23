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
    const val OutlineNoStrategy = "E110"; const val OutlineNat64Down = "E111"; const val OutlineNoIPv6 = "E112"; const val OutlinePort = "E113"
    const val DirectEngine = "E114"; const val HybridGoogleDown = "E115"; const val HybridWarpDown = "E116"; const val HybridDirectDown = "E117"
    const val HybridNoRoute = "E118"
    // v0.11.0: چرا موتور WARP (aether) در مهلت مسابقه وصل نشد — از لاگ خودش (Plan.warpDiag)
    const val WarpRegister = "E119"; const val WarpNoGateway = "E120"; const val WarpTunnelBlocked = "E121"; const val WarpNoData = "E122"
    // 0.12.0 (پورت 0.12.0-free-configs ویندوز): «کانفیگ رایگان»
    const val FreeNoList = FreeConfig.FREE_NO_LIST; const val FreeNoneReached = FreeConfig.FREE_NONE_REACHED
    const val FreeNoneWorked = FreeConfig.FREE_NONE_WORKED; const val FreeWrongExit = FreeConfig.FREE_WRONG_EXIT
    // 0.12.2: «پنل‌ها» / «کانفیگ‌های BPB» (همان ترتیب E134–E139 ویندوز)
    const val BpbTokenBad = BpbPanel.TOKEN_BAD; const val BpbAccountBad = BpbPanel.ACCOUNT_BAD; const val BpbDeployFailed = BpbPanel.DEPLOY_FAILED
    const val BpbSubFailed = BpbPanel.SUB_FAILED; const val BpbNoConfigs = BpbPanel.NO_CONFIGS; const val BpbNoneWorked = BpbPanel.NONE_WORKED
    // 0.12.2 pro features (ترتیب E146–E148 ویندوز): ورود به پنل، ذخیرهٔ تنظیمات پنل، سازندهٔ کانفیگ
    const val BpbLoginFailed = BpbPanelApi.LOGIN_FAILED; const val BpbSaveFailed = BpbPanelApi.SAVE_FAILED; const val BpbBuildFailed = BpbPanelApi.BUILD_FAILED
    const val TunMissing = "E202"; const val NoSystemTraffic = "E203"
    const val DeadTunnel = "E301"; const val EngineDied = "E303"; const val NetLost = "E305"; const val NetNotReady = "E308"
    // 0.11.6a: همان کدهای ویندوز — نگهبان (LinkHealth) و «ترمیم اینترنت سیستم»
    const val EngineRestart = TelCodes.EngineRestart; const val WatchdogReconnect = TelCodes.WatchdogReconnect; const val RetryFailed = "E304"
    const val NetNotRestored = "E402"; const val NetRestartFail = "E403"
    const val StraysKilled = "E404"; const val TeardownIncomplete = "E405"
    const val Cancelled = "E501"; const val Timeout = "E502"; const val Unexpected = "E901"

    private val fa = mapOf(
        NoCandidates to "هیچ روشی برای این حالت در دسترس نیست", RaceFailed to "هیچ روشی روی اینترنت شما وصل نشد",
        EngineExited to "موتور روش بسته شد", ExitIran to "خروجی ایران بود (برای رفع تحریم رد شد)",
        NoIPv6 to "اینترنت شما IPv6 عمومی ندارد", PsiphonMissing to "فایل Psiphon پیدا نشد",
        EngineMissing to "فایل موتور پیدا نشد", PortsBusy to "پورت روش‌ها هنوز آزاد نشده",
        OutlineNoStrategy to "راهبرد عبوری از فیلتر پیدا نشد", OutlineNat64Down to "دروازهٔ NAT64 در دسترس نبود",
        OutlineNoIPv6 to "بدون IPv6؛ شاخهٔ NAT64 اجرا نمی‌شود", OutlinePort to "پورت موتور Outline آزاد نیست",
        DirectEngine to "موتور ByeDPI اجرا نشد", HybridGoogleDown to "IP تمیز گوگل پیدا نشد", HybridWarpDown to "WARP هنوز آماده نیست",
        HybridDirectDown to "اتصال مستقیم سایت‌های آزمون را باز نکرد", HybridNoRoute to "نه اتصال مستقیم و نه WARP وصل شد",
        WarpRegister to "ثبت‌نام WARP (api.devices.cloudflare.com) جواب نداد", WarpNoGateway to "هیچ دروازهٔ WARP در اسکن جواب نداد",
        WarpTunnelBlocked to "دروازهٔ WARP پیدا شد ولی تونل باز نشد (احتمالاً مسدود)", WarpNoData to "تونل WARP باز شد ولی داده رد نکرد",
        FreeNoList to "فهرست کانفیگ رایگان دریافت نشد", FreeNoneReached to "هیچ سرور کانفیگ رایگان جواب نداد",
        FreeNoneWorked to "هیچ کانفیگ رایگان کار نکرد", FreeWrongExit to "کانفیگ رایگانی با خروجی این کشور کار نکرد",
        BpbTokenBad to "توکن کلادفلر پذیرفته نشد", BpbAccountBad to "حساب یا ایمیل کلادفلر پذیرفته نشد",
        BpbDeployFailed to "ساخت پنل BPB ناموفق", BpbSubFailed to "دریافت اشتراک پنل BPB ناموفق",
        BpbNoConfigs to "هیچ کانفیگ BPB ذخیره نشده", BpbNoneWorked to "هیچ کانفیگ BPB جواب نداد",
        BpbLoginFailed to "ورود به پنل BPB ناموفق", BpbSaveFailed to "ذخیرهٔ تنظیمات پنل BPB ناموفق", BpbBuildFailed to "ساخت کانفیگ ناموفق (مقدار نادرست)",
        TunMissing to "تونل VPN ساخته نشد", NoSystemTraffic to "ترافیک گوشی از تونل رد نشد",
        DeadTunnel to "تونل داده رد نمی‌کند", EngineDied to "موتور روش حین اتصال بسته شد", NetLost to "اتصال شبکه (Wi-Fi/داده) قطع شد",
        NetNotReady to "شبکه وصل شد ولی اینترنت هنوز آماده نیست", StraysKilled to "موتورهای جامانده بسته شدند",
        TeardownIncomplete to "پاک‌سازی قطع قبلی کامل نبود",
        EngineRestart to "نگهبان موتور را دوباره اجرا کرد", WatchdogReconnect to "نگهبان مسابقهٔ تازه شروع کرد",
        RetryFailed to "اتصال دوبارهٔ خودکار ناموفق بود؛ تلاش بعدی با فاصله",
        NetNotRestored to "بعد از پاک‌سازی، اینترنت مستقیم برنگشت", NetRestartFail to "ترمیم هم اینترنت مستقیم را برنگرداند", Cancelled to "لغو شد", Timeout to "زمان اتصال تمام شد",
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
