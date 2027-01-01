package com.rahvpn.app

/**
 * «مرورگرها» (مورد ۳ مالک، 2026-12-29) — طرح خالص، بدون اندروید/شبکه/دیسک؛ آینهٔ BrowserPlan.cs ویندوز
 * (همان شناسه‌ها، همان ساخت امضا، همان حکم‌ها). هر پروفایل هنگام ساخت یک روش خارجی قفل‌شده (و کشور) دارد،
 * پوشهٔ هویت جدا و امضای ثابت خودش را (از بذر ذخیره‌شده؛ هرگز امضای یکدست). روش باید قبل از ساخته‌شدن
 * مرورگر بالا بیاید و خروجی‌اش از داخل پروکسی ثابت شود؛ بدون روش هیچ DNS/ping/داده‌ای نیست — یا باز شدن
 * از روش خودش، یا بسته ماندن/بسته شدن فوری. هیچ مسیر مستقیم/سیستمی در این فایل نیست: با افتادن روش،
 * مرورگر می‌ایستد. حتی با VPN سیستم، خروجی نهایی باید خروجی روش پروفایل باشد (خروجی ≠ خروجی پایه و ≠ ایران).
 *
 * فعال است با دروازهٔ آزمون نشت زمان اجرا: سیم‌کشی (موتور مستقل هر پروفایل + پنجرهٔ WebView در پروسهٔ جدا +
 * رابط) وصل است، ولی هر بار باز شدن باید آزمون نشت داخل برنامه روی همان دستگاه قبول شود (ناوبری با پروکسی
 * مرده باید شکست بخورد، trace داخل مرورگر خروجی خارجی روش را نشان دهد، WebRTC خاموش و بررسی‌شده باشد)؛
 * آزمون رد یا اجرا‌نشده یعنی بسته ماندن. اثبات‌نشده‌ها صادقانه در [unprovenNotes] هستند.
 */
class BrowserProfile(
    val id: String,          // ۱۶ تا ۳۲ رقم هگز کوچک؛ نام پوشهٔ هویت هم همین است
    val name: String,        // برچسب کاربر، ۱ تا ۴۰ نویسه، بدون نویسهٔ کنترلی
    val method: String,      // هنگام ساخت قفل شده (شناسهٔ BrowserPlan.METHODS)؛ عوض‌کردنش یعنی پروفایل تازه
    val country: String,     // کشور قفل‌شده ("" = انتخاب خودکار همان روش، وگرنه کد دوحرفی)
    val seed: String,        // ۳۲ رقم هگز کوچک؛ امضای ثابت فقط از همین ساخته می‌شود
    val createdUnix: Long,
)

/** یک روش قابل قفل: شناسهٔ ثابت، عنوان فارسی، و اینکه اول حساب/کانفیگ آماده می‌خواهد یا نه. */
class BrowserMethod(val id: String, val title: String, val needsAccount: Boolean)

/** یک موتور جست‌وجوی داخلی: قالب وب + تصاویر و نشانی پیشنهاد OpenSearch، همه https با یک {q}.
 *  موتور سفارشی در نسخهٔ ۱ نیست؛ شناسهٔ ناشناخته یعنی DuckDuckGo، هرگز کرش. آینهٔ BrowserPlan.cs. */
class SearchEngine(val id: String, val title: String, val web: String,
                   val images: String, val suggest: String)

/** تنظیمات هر هویت در settings.txt کنار نشانک‌ها — جدا از خط v1| پروفایل، پس روش قفل‌شده را
 *  نمی‌تواند عوض کند و مهاجرت نمی‌خواهد. پیش‌فرض حریم‌محور: پیشنهاد آنلاین خاموش (حروف تایپ‌شده
 *  از دستگاه بیرون می‌رود، هرچند فقط از پروکسی قفل‌شده) و آیکن میانبرها خاموش (خانه نباید به
 *  همهٔ سایت‌های نشانک‌شده پینگ بزند). */
class BrowserSettings(
    var searchEngineId: String = "duckduckgo",
    var onlineSuggestions: Boolean = false,
    var showShortcuts: Boolean = true,
    var faviconTiles: Boolean = false,
    var textZoom: Int = 100,   // درصد، ۵۰ تا ۲۰۰
)

/** امضای ثابت هر پروفایل (بذر یکسان ← همیشه همان مقادیر؛ بذر دیگر ← هویت دیگر). */
class BrowserFingerprint(
    val userAgent: String, val language: String, val hardwareConcurrency: Int,
    val deviceMemoryGb: Int, val screenWidth: Int, val screenHeight: Int, val canvasSeed: String,
)

/** واقعیت‌های اندازه‌گیری‌شده‌ای که صدازننده می‌دهد؛ خود طرح هیچ کاوشی نمی‌کند. */
class BrowserFacts(
    val methodConfigured: Boolean = false,  // حساب/کانفیگ روش آماده است (اگر روش لازم دارد)
    val methodUp: Boolean = false,          // موتور روش پروفایل بالا آمده (مستقل، نه TUN سیستم)
    val proxyListening: Boolean = false,    // پروکسی SOCKS5 محلی‌اش روی proxyPort جواب می‌دهد
    val remoteDns: Boolean = false,         // نام‌ها داخل پروکسی حل می‌شوند؛ DNS محلی یعنی نشت
    val proxyPort: Int = 0,
    val exitIp: String? = null,             // خروجی سنجیده‌شده از داخل پروکسی؛ خالی = کاوش ناموفق
    val exitCountry: String? = null,        // کشور همان خروجی؛ خالی = نامعلوم
    val baselineIp: String? = null,         // خروجی بدون پروکسی پروفایل (آی‌پی واقعی یا خروجی VPN سیستم)
    val systemVpnUp: Boolean = false,       // VPN سیستم روشن است؛ خروجی نهایی باز هم باید مال روش باشد
)

enum class BrowserAction { Open, KeepOpen, CloseNow, StayClosed }

class BrowserVerdict(val action: BrowserAction, val reasonFa: String = "") {
    val allowed get() = action == BrowserAction.Open || action == BrowserAction.KeepOpen
}

/** واقعیت‌های سنجیده‌شدهٔ آزمون نشت از موتور واقعی مرورگر روی همین دستگاه. */
class BrowserLeakFacts(
    val deadProxyFailed: Boolean = false,  // ناوبری با پورت پروکسی مرده شکست خورد (مسیر مستقیم نیست)
    val liveExitIp: String? = null,        // آی‌پی trace بارگذاری‌شده داخل مرورگر از پروکسی زنده
    val liveExitCountry: String? = null,   // loc همان
    val baselineIp: String? = null,        // خروجی بدون پروکسی پروفایل (ممکن است null باشد)
    val webRtcChecked: Boolean = false,    // اسکریپت کاندید واقعاً اجرا و گزارش داد
    val webRtcCandidates: Array<String>? = null,
    val webRtcApiRemoved: Boolean = false, // اندروید: RTCPeerConnection با اسکریپت آغاز سند حذف شده
)

object BrowserPlan {
    /** سیم‌کشی فعال است (موتور + پنجره + رابط). باز شدن باز هم هر بار با آزمون نشت زمان اجرا
     *  ([judgeLeakTest]) دروازه‌بانی می‌شود؛ این پرچم به‌تنهایی هیچ مرورگری باز نمی‌کند. */
    const val ACTIVATION_PROVEN = true

    /** هر بار باز شدن باید آزمون نشت زمان اجرا قبول شود؛ تنظیم خاموش‌کردنش وجود ندارد. */
    const val LEAK_GATE_REQUIRED = true

    /** Overall open deadline (engine+leak gate): a hung engine must not hold the browser forever. */
    const val OPEN_DEADLINE_SEC = 240

    /** Debug 5b: ms left of the OVERALL open deadline for one stage (engine AND leak gate share
     *  the same 240 s; a stage never gets a fresh budget). 0 = deadline spent, stage must not start. */
    fun openStageTimeoutMs(elapsedMs: Long, stageMs: Long): Long {
        val left = OPEN_DEADLINE_SEC * 1000L - maxOf(0L, elapsedMs)
        if (left <= 0 || stageMs <= 0) return 0
        return minOf(left, stageMs)
    }

    /** Debug 5b: a profile store with any problem (corrupt/duplicate line, read error) must not be
     *  rewritten — saving the parsed subset would silently erase the corrupt lines. Corrupt != absent. */
    fun storeWriteBlocked(problems: Collection<String>?): Boolean = !problems.isNullOrEmpty()

    /** اثبات‌نشده‌ها (صادقانه؛ در رابط نشان داده می‌شوند، پنهان نمی‌شوند). */
    val unprovenNotes = arrayOf(
        "آزمون میدانی روی اینترنت ایران (ایرانسل) هنوز انجام نشده؛ تا آن روز «نشت صفر روی دستگاه کاربر» ادعا نمی‌شود و هر بار باز شدن، آزمون نشت داخل برنامه باید روی همان دستگاه قبول شود.",
        "نشتِ صرفِ DNS (بدون اتصال) از داخل دستگاه قابل مشاهده نیست؛ ساختار آن را می‌بندد (SOCKS5 با نام میزبان + کشتن حل نام محلی در ویندوز) ولی اثباتش سرور DNS کنترل‌شده می‌خواهد که نداریم.",
        "در اندروید WebRTC خاموش است (نه پروکسی‌شده) چون WebView کلید fail-closed برای UDP ندارد؛ سایت‌های نیازمند WebRTC در مرورگر اندروید کار نمی‌کنند.",
    )

    /** روش‌هایی که پروفایل می‌تواند قفل کند: فقط خروجی خارجی و یک روش مشخص (نه خودکار/مسابقه/تقسیم). */
    val METHODS = arrayOf(
        BrowserMethod("warp", "سریع (WireGuard)", false),
        BrowserMethod("masque", "پایدار (MASQUE)", false),
        BrowserMethod("psiphon", "سایفون (Psiphon)", false),
        BrowserMethod("tor", "تور (Tor)", false),
        BrowserMethod("fenix", "فایرفاکس (Firefox VPN)", true),
        BrowserMethod("ghost", "گوست (Ghostunnel)", true),
        BrowserMethod("windscribe", "ویندسکرایب (Windscribe)", true),
        BrowserMethod("proton", "پروتون (Proton VPN)", true),
        BrowserMethod("free", "سرور رایگان (کانفیگ)", false),
        BrowserMethod("smartai", "کانفیگ رایگان هوشمند", false), // خروجی تمیز برای AI؛ حساب نمی‌خواهد
    )

    /** چرا یک شناسه هرگز قفل نمی‌شود (خروجی ایران/مستقیم، تقسیم مسیر، یا روش ثابت نبودن). */
    fun rejectedMethodReason(method: String?): String? = when ((method ?: "").trim().lowercase()) {
        "direct", "hybrid" ->
            "این روش خروجی ایران یا مسیر مستقیم دارد؛ مرورگر باید فقط از خروجی خارجی روش خودش برود"
        "auto", "foreign", "gool" ->
            "این گزینه یک روش ثابت نیست؛ هنگام ساخت مرورگر باید یک روش خارجی مشخص قفل شود"
        else -> if (METHODS.any { it.id == (method ?: "").trim().lowercase() }) null else "روش ناشناخته است"
    }

    /** روش‌هایی که کشور خروجشان هنگام ساخت انتخاب و بعد هر بار اثبات می‌شود. WARP/MASQUE کشور نمی‌گیرند
     *  (کلادفلر انتخاب می‌کند، برای ایران اغلب IR — دروازه آن‌وقت رد می‌کند) و خروجی Tor چرخان است (loc=T1). */
    fun countryLockable(method: String?) =
        (method ?: "").trim().lowercase() in setOf("psiphon", "fenix", "ghost", "windscribe", "proton", "free", "smartai")

    fun methodOf(method: String?): BrowserMethod? =
        METHODS.firstOrNull { it.id == (method ?: "").trim().lowercase() }

    private fun hex(s: String?, min: Int, max: Int) =
        s != null && s.length in min..max && s.all { it in '0'..'9' || it in 'a'..'f' }

    /** ساخت پروفایل یا دلیل فارسی رد. روش/کشور/بذر از همین لحظه قفل‌اند. خروجی: (پروفایل، دلیل). */
    fun tryCreate(id: String?, name: String?, method: String?, country: String?, seed: String?,
                  createdUnix: Long): Pair<BrowserProfile?, String> {
        val m = (method ?: "").trim().lowercase()
        val cc = (country ?: "").trim().uppercase()
        val nm = (name ?: "").trim()
        if (!hex(id, 16, 32)) return null to "شناسهٔ مرورگر معتبر نیست"
        if (nm.length !in 1..40 || nm.any { it.isISOControl() }) return null to "نام مرورگر باید ۱ تا ۴۰ نویسه باشد"
        rejectedMethodReason(m)?.let { return null to it }
        if (cc.isNotEmpty() && !(cc.length == 2 && cc.all { it in 'A'..'Z' } && cc != "IR"))
            return null to "کشور خروج باید کد دوحرفی غیرایران باشد یا خالی (خودکارِ همان روش)"
        if (cc.length == 2 && !countryLockable(m))
            return null to "برای این روش کشور خروج قابل انتخاب/اثبات نیست (WARP و MASQUE کشور نمی‌گیرند و خروجی Tor چرخان است)؛ کشور را خالی بگذارید"
        if (!hex(seed, 32, 32)) return null to "بذر امضای مرورگر معتبر نیست"
        if (createdUnix <= 0) return null to "زمان ساخت مرورگر معتبر نیست"
        return BrowserProfile(id!!, nm, m, cc, seed!!, createdUnix) to ""
    }

    /** پوشهٔ هویت (نسبی؛ صدازننده ریشه را می‌چسباند). شناسه هگزِ بررسی‌شده است، پس فرار از مسیر ممکن نیست. */
    fun identityDir(p: BrowserProfile?): String? = p?.let { "browsers/" + it.id }

    // ── امضای ثابت: FNV-1a 64 روی بذر + گسترش xorshift64* (دقیقاً همان BrowserPlan.cs) ──
    private fun hash(s: String): Long {
        var h = -3750763034362895579L  // 14695981039346656037 به‌صورت Long علامت‌دار
        for (b in s.toByteArray(Charsets.UTF_8)) { h = h xor (b.toLong() and 0xff); h *= 1099511628211L }
        return h
    }

    private class Rng(seed: Long) {
        private var s = if (seed == 0L) -7046029254386353131L else seed  // 0x9E3779B97F4A7C15
        fun next(): Long {
            s = s xor (s ushr 12); s = s xor (s shl 25); s = s xor (s ushr 27)
            return s * 2685821657736338717L
        }
        fun pick(n: Int) = ((next() ushr 11) % n).toInt()
    }

    private val USER_AGENTS = arrayOf(
        "Mozilla/5.0 (Linux; Android 13; Pixel 7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.6478.71 Mobile Safari/537.36",
        "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.6613.88 Mobile Safari/537.36",
        "Mozilla/5.0 (Linux; Android 14; SM-S918B) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.6723.58 Mobile Safari/537.36",
        "Mozilla/5.0 (Linux; Android 15; Pixel 9) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.6778.39 Mobile Safari/537.36",
        "Mozilla/5.0 (Linux; Android 14; SM-A546B) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/133.0.6943.49 Mobile Safari/537.36",
    )
    private val LANGUAGES = arrayOf(
        "fa-IR,fa;q=0.9,en;q=0.8", "en-US,en;q=0.9", "en-GB,en;q=0.9",
        "de-DE,de;q=0.9,en;q=0.8", "fr-FR,fr;q=0.9,en;q=0.8", "tr-TR,tr;q=0.9,en;q=0.8",
    )
    private val CORES = intArrayOf(4, 6, 8, 12, 16)
    private val MEMORY_GB = intArrayOf(4, 8, 8, 16)
    private val SCREENS = arrayOf(1080 to 2400, 1080 to 2340, 1440 to 3120, 720 to 1600, 1080 to 2412)

    /** امضای ثابت پروفایل؛ فقط از بذرش ساخته می‌شود، نه از روش یا خروجی. */
    fun fingerprint(p: BrowserProfile?): BrowserFingerprint {
        val r = Rng(hash("rah-browser-fp-v1:" + (p?.seed ?: "")))
        val ua = USER_AGENTS[r.pick(USER_AGENTS.size)]
        val lang = LANGUAGES[r.pick(LANGUAGES.size)]
        val cores = CORES[r.pick(CORES.size)]
        val mem = MEMORY_GB[r.pick(MEMORY_GB.size)]
        val sc = SCREENS[r.pick(SCREENS.size)]
        val canvas = java.lang.Long.toHexString(r.next()).padStart(16, '0')
        return BrowserFingerprint(ua, lang, cores, mem, sc.first, sc.second, canvas)
    }

    /** اسکریپت امضای navigator (مقادیر فقط از امضا می‌آیند، هرگز از ورودی کاربر). */
    fun navigatorScript(fp: BrowserFingerprint?): String {
        if (fp == null) return ""
        val langs = fp.language.split(",").joinToString(",") { "'" + it.split(";")[0].trim() + "'" }
        return "Object.defineProperty(navigator,'hardwareConcurrency',{get:()=>${fp.hardwareConcurrency}});" +
            "Object.defineProperty(navigator,'deviceMemory',{get:()=>${fp.deviceMemoryGb}});" +
            "Object.defineProperty(navigator,'languages',{get:()=>[$langs]});"
    }

    // ── ماندگاری: یک سطر سخت‌گیر برای هر پروفایل؛ دست‌کاری/خرابی یعنی رد، نه پیش‌فرض تازه ──
    /** v1|id|method|country|seed|created|name(base64 utf8)|check8 — چک همهٔ فیلدهای پیش از خودش را می‌پوشاند. */
    fun serialize(p: BrowserProfile?): String? {
        if (p == null) return null
        val body = listOf("v1", p.id, p.method, p.country, p.seed, p.createdUnix.toString(),
            java.util.Base64.getEncoder().encodeToString(p.name.toByteArray(Charsets.UTF_8))).joinToString("|")
        return body + "|" + (hash(body) and 0xffffffffL).toString(16).padStart(8, '0')
    }

    fun tryParse(line: String?): Pair<BrowserProfile?, String> {
        val f = (line ?: "").trim().split("|")
        if (f.size != 8 || f[0] != "v1") return null to "پروفایل مرورگر خوانا نیست؛ باز نمی‌شود"
        val body = f.take(7).joinToString("|")
        if ((hash(body) and 0xffffffffL).toString(16).padStart(8, '0') != f[7])
            return null to "پروفایل مرورگر دست‌کاری یا خراب شده؛ باز نمی‌شود (روش قفل‌شده عوض نمی‌شود)"
        val name = try { String(java.util.Base64.getDecoder().decode(f[6]), Charsets.UTF_8) }
            catch (e: Exception) { return null to "نام مرورگر خوانا نیست؛ باز نمی‌شود" }
        val created = f[5].toLongOrNull() ?: return null to "زمان ساخت مرورگر خوانا نیست"
        return tryCreate(f[1], name, f[2], f[3], f[4], created)
    }

    // ── دروازهٔ fail-closed ──
    /** پورت‌های موتور اتصال اصلی؛ پروکسی مرورگر هرگز نباید با آن‌ها یکی شود. */
    val RESERVED_PORTS = intArrayOf(10808, 10809, 10810, 10811, 10812, 10813, 10814, 10815, 10816, 10817,
        10818, 10880, 10884, 10885, 10889, 10890, 10891, 10892, 10893)

    fun portUsable(port: Int) = port in 1024..65535 && port !in RESERVED_PORTS

    private fun exitProblem(p: BrowserProfile, f: BrowserFacts): String? {
        if (f.exitIp.isNullOrBlank()) return "خروجی روش مرورگر ثابت نشد؛ مرورگر باز نمی‌شود"
        val cc = (f.exitCountry ?: "").trim().uppercase()
        if (cc.length != 2) return "کشور خروجی روش مرورگر معلوم نیست؛ مرورگر باز نمی‌شود"
        if (cc == "IR") return "خروجی ایران است؛ یعنی ترافیک از روش مرورگر نرفته — مرورگر باز نمی‌شود"
        // کلادفلر خروجی Tor را loc=T1 می‌زند (کشور نیست): اثبات خارجی فقط برای Tor، هرگز روش دیگر.
        if (cc == "T1" && p.method != "tor") return "کشور خروجی روش مرورگر معلوم نیست؛ مرورگر باز نمی‌شود"
        if (p.country.length == 2 && cc != p.country)
            return "خروجی از کشور قفل‌شدهٔ این مرورگر نیست؛ مرورگر باز نمی‌شود"
        if (!f.baselineIp.isNullOrBlank() && f.exitIp.trim() == f.baselineIp.trim())
            return if (f.systemVpnUp)
                "خروجی همان خروجی VPN سیستم است، نه روش این مرورگر؛ مرورگر باز نمی‌شود"
            else "خروجی همان آی‌پی واقعی شماست؛ مرورگر باز نمی‌شود"
        return null
    }

    /** مرورگر اصلاً ساخته شود؟ فقط بعد از بالا آمدن روش قفل‌شده، پروکسی، DNS راه‌دور و اثبات خروجی.
     *  هر شکست یعنی بسته ماندن — هرگز مستقیم، هرگز مسیر سیستم. */
    fun judgeOpen(p: BrowserProfile?, f: BrowserFacts?): BrowserVerdict {
        if (p == null || f == null) return BrowserVerdict(BrowserAction.StayClosed, "پروفایل مرورگر نیست")
        val m = methodOf(p.method)
            ?: return BrowserVerdict(BrowserAction.StayClosed, "روش قفل‌شدهٔ این مرورگر شناخته‌شده نیست")
        if (m.needsAccount && !f.methodConfigured)
            return BrowserVerdict(BrowserAction.StayClosed, "برای روش «${m.title}» اول باید حساب/کانفیگ آماده باشد")
        if (!f.methodUp) return BrowserVerdict(BrowserAction.StayClosed, "روش این مرورگر هنوز بالا نیامده؛ مرورگر باز نمی‌شود")
        if (!portUsable(f.proxyPort)) return BrowserVerdict(BrowserAction.StayClosed, "پورت پروکسی مرورگر معتبر نیست")
        if (!f.proxyListening) return BrowserVerdict(BrowserAction.StayClosed, "پروکسی روش مرورگر جواب نمی‌دهد؛ مرورگر باز نمی‌شود")
        if (!f.remoteDns) return BrowserVerdict(BrowserAction.StayClosed, "DNS باید داخل روش مرورگر حل شود، نه روی سیستم؛ مرورگر باز نمی‌شود")
        exitProblem(p, f)?.let { return BrowserVerdict(BrowserAction.StayClosed, it) }
        return BrowserVerdict(BrowserAction.Open)
    }

    /** هنگام باز بودن: هر شکست روش/پروکسی/خروجی یعنی بستن فوری. مسیر مهلت یا جایگزین نیست. */
    fun judgeWhileOpen(p: BrowserProfile?, f: BrowserFacts?): BrowserVerdict {
        if (p == null || f == null) return BrowserVerdict(BrowserAction.CloseNow, "پروفایل مرورگر نیست؛ بسته شد")
        if (!f.methodUp || !f.proxyListening)
            return BrowserVerdict(BrowserAction.CloseNow, "روش این مرورگر افتاد؛ مرورگر بسته شد تا هیچ داده‌ای مستقیم نرود")
        if (!f.remoteDns)
            return BrowserVerdict(BrowserAction.CloseNow, "DNS از روش مرورگر بیرون رفت؛ مرورگر بسته شد")
        exitProblem(p, f)?.let { return BrowserVerdict(BrowserAction.CloseNow, it.replace("باز نمی‌شود", "بسته شد")) }
        return BrowserVerdict(BrowserAction.KeepOpen)
    }

    /** گام‌های راه‌اندازی مجاز با این واقعیت‌ها، به ترتیب. «create-browser» فقط با اجازهٔ judgeOpen و
     *  همیشه بعد از بالا آمدن روش و اثبات خروجی از داخل پروکسی می‌آید. */
    fun launchSteps(p: BrowserProfile?, f: BrowserFacts?): Array<String> {
        val steps = mutableListOf("start-locked-method", "wait-proxy-listening",
            "probe-exit-through-proxy", "verify-foreign-exit")
        if (judgeOpen(p, f).allowed) steps.add("create-browser")
        return steps.toTypedArray()
    }

    /** گام‌های حذف به ترتیب: اول مرورگر، بعد روشش، بعد پوشهٔ هویت. */
    fun deleteSteps(p: BrowserProfile?): Array<String> =
        if (p == null) emptyArray()
        else arrayOf("close-browser", "stop-locked-method", "delete-identity-dir:" + identityDir(p))

    // ── ناوبری: فقط http(s) به میزبان عمومی و فقط وقتی دروازه KeepOpen می‌گوید ──
    // proactive A: Chromium/WebView resolve inet_aton forms (127.1, 10.1, 0177.0.0.1, 0x7f000001,
    // 2130706433) and *.localhost — anything numeric that is not a clean public dotted quad is private.
    private fun privateHost(host: String?): Boolean {
        val h = (host ?: "").trim().trim('[', ']').lowercase().trimEnd('.').substringBefore('%')
        if (h.isEmpty() || h == "localhost" || h.endsWith(".localhost") || h.endsWith(".local") ||
            h.endsWith(".lan") || h.endsWith(".home") || h.endsWith(".internal") ||
            h.endsWith(".intranet") || h.endsWith(".corp")) return true
        if (":" in h) {
            val mapped = Regex("""::ffff:([0-9a-f]{1,4}):([0-9a-f]{1,4})""").matchEntire(h)
            if (mapped != null) {
                val hi = mapped.groupValues[1].toInt(16); val lo = mapped.groupValues[2].toInt(16)
                return privateHost("${hi shr 8}.${hi and 255}.${lo shr 8}.${lo and 255}")
            }
            if (h.startsWith("::ffff:")) return privateHost(h.removePrefix("::ffff:"))
            if (h.startsWith("::") && '.' in h) return privateHost(h.removePrefix("::"))
            return h == "::1" || h == "::" || h.startsWith("fe8") || h.startsWith("fe9") ||
                h.startsWith("fea") || h.startsWith("feb") || h.startsWith("fc") || h.startsWith("fd") ||
                h.startsWith("64:ff9b:") || h.startsWith("2001:db8:") || h.startsWith("ff")
        }
        val parts = h.split(".")
        val numeric = parts.all { it.isNotEmpty() && it.all { c -> c.isDigit() } } ||
            parts.any { it.startsWith("0x") }
        if (numeric) {
            if (parts.size != 4) return true
            val v = parts.map { it.toIntOrNull() ?: return true }
            if (v.any { it !in 0..255 } || parts.any { it.length > 1 && it.startsWith("0") }) return true
            val a = v[0]; val b = v[1]
            return a == 0 || a == 10 || a == 127 || a >= 224 || (a == 172 && b in 16..31) ||
                (a == 192 && (b == 168 || b == 0)) || (a == 169 && b == 254) ||
                (a == 100 && b in 64..127) || (a == 198 && (b == 18 || b == 19))
        }
        return false
    }

    // ── مرورگر داخلی + طرح فایرفاکس‌مانند (Patch A): آینهٔ BrowserPlan.cs ──
    /** نشانی آزمون نشت. فقط در کنترل جدا و پوشیدهٔ آزمون نشت؛ تب نمایان هرگز نباید نشانش دهد
     *  (آی‌پی خام خروجی)، حتی اگر کاربر تایپ یا نشانکش کند. */
    const val TRACE_URL = "https://www.cloudflare.com/cdn-cgi/trace"
    const val SEARCH_URL = "https://duckduckgo.com/"
    /** نگهبان صفحهٔ خانهٔ داخل برنامه؛ هرگز به‌عنوان نشانی ناوبری نمی‌شود: میزبان embeddedHomeHtml
     *  را با loadDataWithBaseURL("about:blank", …) رندر می‌کند. صفحهٔ وب نمی‌تواند از آن استفاده کند. */
    const val HOME_URL = "about:rah-home"
    const val INTERNAL_HOME_URL = HOME_URL

    val SEARCH_ENGINES = arrayOf(
        SearchEngine("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q={q}",
            "https://duckduckgo.com/?q={q}&iax=images&ia=images",
            "https://duckduckgo.com/ac/?q={q}&type=list"),
        SearchEngine("google", "Google", "https://www.google.com/search?q={q}",
            "https://www.google.com/search?tbm=isch&q={q}",
            "https://suggestqueries.google.com/complete/search?client=firefox&q={q}"),
        SearchEngine("bing", "Bing", "https://www.bing.com/search?q={q}",
            "https://www.bing.com/images/search?q={q}",
            "https://api.bing.com/osjson.aspx?query={q}"),
        SearchEngine("brave", "Brave", "https://search.brave.com/search?q={q}",
            "https://search.brave.com/images?q={q}",
            "https://search.brave.com/api/suggest?q={q}"),
    )
    fun engineOf(id: String?): SearchEngine =
        SEARCH_ENGINES.firstOrNull { it.id == (id ?: "").trim().lowercase() } ?: SEARCH_ENGINES[0]
    private fun encodeQuery(q: String?): String =
        java.net.URLEncoder.encode(q ?: "", "UTF-8")
            .replace("+", "%20").replace("%7E", "~").replace("*", "%2A")
    fun searchUrlFor(engineId: String?, query: String?, images: Boolean): String =
        (if (images) engineOf(engineId).images else engineOf(engineId).web)
            .replace("{q}", encodeQuery(query))
    fun suggestUrlFor(engineId: String?, query: String?): String =
        engineOf(engineId).suggest.replace("{q}", encodeQuery(query))

    /** تجزیهٔ بردبار تنظیمات: خط خراب/ناشناخته نادیده گرفته می‌شود، هرگز مرگبار نیست و شناسهٔ
     *  موتور دوباره از engineOf می‌گذرد تا فایل دست‌کاری‌شده نشانی تازه‌ای نسازد. */
    fun parseSettings(text: String?): BrowserSettings {
        val s = BrowserSettings()
        for (raw in (text ?: "").split("\n")) {
            val kv = raw.trim().split("=", limit = 2)
            if (kv.size != 2) continue
            val v = kv[1].trim()
            when (kv[0].trim()) {
                "searchEngine" -> s.searchEngineId = engineOf(v).id
                "onlineSuggestions" -> s.onlineSuggestions = v == "1"
                "showShortcuts" -> s.showShortcuts = v != "0"
                "faviconTiles" -> s.faviconTiles = v == "1"
                "textZoom" -> v.toIntOrNull()?.let { s.textZoom = it.coerceIn(50, 200) }
            }
        }
        return s
    }
    fun serializeSettings(s: BrowserSettings?): String =
        "searchEngine=" + engineOf(s?.searchEngineId).id +
        "\nonlineSuggestions=" + (if (s?.onlineSuggestions == true) "1" else "0") +
        "\nshowShortcuts=" + (if (s == null || s.showShortcuts) "1" else "0") +
        "\nfaviconTiles=" + (if (s?.faviconTiles == true) "1" else "0") +
        "\ntextZoom=" + (s?.textZoom ?: 100).coerceIn(50, 200) + "\n"

    /** بدنهٔ پیشنهاد OpenSearch ‏["q",["a","b"]] ← ["a","b"] (حداکثر ۸، بدون تکرار).
     *  هر چیز دیگر (HTML کپچا، خطا، آشغال) ← خالی: پیشنهاد به محلی برمی‌گردد. */
    fun parseSuggestions(json: String?): Array<String> {
        val out = mutableListOf<String>()
        if (json.isNullOrEmpty()) return emptyArray()
        var i = json.indexOf(",[")
        if (i < 0) return emptyArray()
        i += 2
        while (i < json.length && out.size < 8) {
            while (i < json.length && (json[i] == ' ' || json[i] == ',')) i++
            if (i >= json.length || json[i] == ']') break
            if (json[i] != '"') break
            i++; val sb = StringBuilder()
            while (i < json.length && json[i] != '"') {
                val c = json[i++]
                if (c == '\\' && i < json.length) {
                    val e = json[i++]
                    val cp = if (e == 'u' && i + 4 <= json.length)
                        json.substring(i, i + 4).toIntOrNull(16) else null
                    if (cp != null) { sb.append(cp.toChar()); i += 4 }
                    else sb.append(when (e) { 'n' -> '\n'; 't' -> '\t'; else -> e })
                } else sb.append(c)
            }
            i++ // کوتیشن پایانی (یا یکی بعد از انتها در بدنهٔ بریده؛ حلقه تمام می‌شود)
            val v = sb.toString().trim()
            if (v.isNotEmpty() && v.length <= 200 && v !in out) out.add(v)
        }
        return out.toTypedArray()
    }

    /** یک خط نشانک/تاریخچه: "url" (قدیمی) یا "url<TAB>title" (تازه). عنوان دست صفحه است، پس
     *  نویسه‌های کنترلی (ازجمله تب/خط تازه) حذف و طول محدود می‌شود تا عنوان خصمانه خط جعل نکند. */
    fun makeRecord(url: String?, title: String?): String {
        var t = (title ?: "").filter { it.code >= 32 && it.code != 127 }.trim()
        if (t.length > 120) t = t.substring(0, 120)
        return if (t.isEmpty()) (url ?: "") else (url ?: "") + "\t" + t
    }
    fun parseRecord(line: String?): Array<String> {
        val f = (line ?: "").trim().split("\t", limit = 2)
        return arrayOf(f[0].trim(), if (f.size > 1) f[1].trim() else "")
    }

    /** بخش محلی نوار نشانی: اول نشانک‌ها بعد تاریخچه، زیررشته در url+title، بدون تکرار و فقط
     *  نشانی‌های قابل‌ثبت (خط مسموم trace/داخلی هرگز رو نمی‌شود). بدون شبکه، فوری. */
    fun localSuggestions(query: String?, bookmarkLines: Array<String>?,
                         historyLines: Array<String>?, max: Int = 6): Array<String> {
        val q = (query ?: "").trim().lowercase()
        if (q.isEmpty() || max <= 0) return emptyArray()
        val seen = HashSet<String>(); val out = mutableListOf<String>()
        for (src in listOf(bookmarkLines, historyLines))
            for (line in src ?: emptyArray()) {
                val r = parseRecord(line)
                if (!isRecordableUrl(r[0]) || !seen.add(r[0])) continue
                if ((r[0] + " " + r[1]).lowercase().contains(q)) out.add(r[0])
                if (out.size >= max) return out.toTypedArray()
            }
        return out.toTypedArray()
    }

    /** ‏"file.zip" ← "file (2).zip" تا وقتی آزاد شود؛ دانلود تمام‌شده هرگز بازنویسی نمی‌شود. */
    fun uniqueDownloadName(name: String?, existing: Collection<String>?): String {
        // proactive A: sanitize in the plan, not only at call sites — no separators, no trailing
        // dots/spaces (Windows strips them), no reserved device names; compare case-insensitively.
        var n = (name ?: "").substringAfterLast('/').substringAfterLast('\\').trim().trimEnd('.', ' ')
        if (n.isEmpty()) n = "download"
        val reserved = setOf("CON", "PRN", "AUX", "NUL") +
            (1..9).flatMap { listOf("COM$it", "LPT$it") }
        if (n.substringBefore('.').uppercase() in reserved) n = "_$n"
        fun taken(c: String) = existing?.any { it.equals(c, true) } == true
        if (!taken(n)) return n
        val dot = n.lastIndexOf('.')
        val stem = if (dot > 0) n.substring(0, dot) else n
        val ext = if (dot > 0) n.substring(dot) else ""
        var i = 2
        while (true) { val c = "$stem ($i)$ext"; if (!taken(c)) return c; i++ }
    }

    /** کشور همان‌طور که کاربر می‌بیند: کد، یا «خارجی» برای نشان T1 تور. هرگز آی‌پی. */
    fun exitCountryDisplay(country: String?): String {
        val cc = (country ?: "").trim().uppercase()
        return if (cc.isEmpty()) "?" else if (cc == "T1") "خارجی" else cc
    }

    /** صفحهٔ خانهٔ داخل برنامه بعد از دروازهٔ نشت. هرگز trace خام: بدون آی‌پی خروجی، فقط کشور +
     *  روش قفل‌شده، جعبهٔ جست‌وجو با موتور انتخابی، نشانک و تاریخچه. آینهٔ EmbeddedHomeHtml. */
    fun embeddedHomeHtml(name: String?, method: String?, country: String?,
                         bookmarks: Array<String>?, history: Array<String>?,
                         settings: BrowserSettings? = null): String {
        val s = settings ?: BrowserSettings()
        val engine = engineOf(s.searchEngineId)
        fun enc(x: String?) = (x ?: "").replace("&", "&amp;").replace("<", "&lt;")
            .replace(">", "&gt;").replace("\"", "&quot;")
        fun links(lines: Array<String>?): String {
            val ok = (lines ?: emptyArray()).map { parseRecord(it) }
                .filter { isRecordableUrl(it[0]) }.take(12)
            if (ok.isEmpty()) return "<p class=dim>خالی است</p>"
            return ok.joinToString("") { r ->
                val uri = try { java.net.URI(r[0]) } catch (e: Exception) { null }
                val host = uri?.host ?: ""
                var label = if (r[1].isNotEmpty()) r[1] else if (host.isNotEmpty()) host else r[0]
                if (label.length > 70) label = label.substring(0, 70) + "…"
                if (!s.showShortcuts) "<a href=\"" + enc(r[0]) + "\">" + enc(label) + "</a>"
                else {
                    // کاشی: پیش‌فرض حرف اول؛ آیکن فقط از خود سایت (هرگز سرویس سوم که فهرست
                    // نشانک‌ها را لو بدهد) و فقط با انتخاب کاربر
                    val img = if (s.faviconTiles && uri != null)
                        "<img src=\"" + enc(uri.scheme + "://" + uri.authority + "/favicon.ico") +
                            "\" onerror=\"this.remove()\">" else ""
                    val letter = if (host.isNotEmpty()) host.substring(0, 1).uppercase() else "؟"
                    "<a class=tile href=\"" + enc(r[0]) + "\">" + img +
                        "<span class=letter>" + enc(letter) + "</span>" + enc(label) + "</a>"
                }
            }
        }
        return "<!doctype html><html lang=\"fa\" dir=\"rtl\"><meta charset=\"utf-8\"><title>خانه</title><style>" +
            "body{font-family:sans-serif;background:#0a0d16;color:#ecf0f8;padding:44px;max-width:820px;margin:auto}" +
            "input{width:70%;padding:13px;border-radius:10px;border:1px solid #334;background:#12182b;color:#fff;font-size:16px}" +
            "button{padding:13px 18px;border-radius:10px;border:0;background:#d9a441;font-size:16px;cursor:pointer}" +
            "a{display:block;color:#9fc1ff;margin:7px 0;direction:ltr;text-align:left}.dim{color:#93a0b8}" +
            ".tile{display:inline-block;width:150px;margin:6px;padding:14px 10px;border:1px solid #334;" +
            "border-radius:12px;background:#12182b;vertical-align:top;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}" +
            ".letter{display:inline-block;width:28px;height:28px;line-height:28px;text-align:center;" +
            "border-radius:8px;background:#d9a441;color:#111;font-weight:bold;margin-inline-end:8px}" +
            ".tile img{width:20px;height:20px;vertical-align:middle;margin-inline-end:6px}</style>" +
            "<h2>" + enc(name) + "</h2><p class=dim>روش قفل‌شده: " + enc(method) + " — خروجی: " +
            enc(exitCountryDisplay(country)) +
            " · مرورگر داخل RahVPN است؛ اگر روش بیفتد بسته می‌شود و هیچ داده‌ای مستقیم نمی‌رود.</p>" +
            "<h3>جست‌وجو با " + enc(engine.title) + "</h3>" +
            "<form id=\"f\" action=\"" + enc(engine.web.substringBefore("?")) + "\" method=\"get\">" +
            "<input id=\"q\" name=\"q\" placeholder=\"جست‌وجو یا نشانی سایت…\" autofocus> " +
            "<button>برو</button> <button type=\"button\" id=\"im\">تصاویر</button></form>" +
            // جعبهٔ خانه هم نوار نشانی است: دامنه به سایت، بقیه جست‌وجو با موتور انتخابی؛ آزمون
            // دامنهٔ JS تا حد regex آینهٔ looksLikeDomain است و دروازهٔ ناوبری حرف آخر را می‌زند.
            // قالب‌های موتور ثابت‌اند و امن؛ فقط پرس‌وجو متن کاربر است.
            "<script>function go(img){var v=document.getElementById('q').value.trim();if(!v)return;" +
            "var d=/^([a-z0-9][a-z0-9-]*\\.)+[a-z]{2,}(:[0-9]+)?([/?#].*)?$/i.test(v)" +
            "||/^localhost(:[0-9]+)?([/?#].*)?$/i.test(v)" +
            "||/^[0-9]+\\.[0-9]+\\.[0-9]+\\.[0-9]+(:[0-9]+)?([/?#].*)?$/i.test(v);" +
            "location.href=v.indexOf('//')===0?'https:'+v:v.indexOf('://')>0?v:" +
            "(!/\\s/.test(v)&&d)?'https://'+v:(img?'" + engine.images + "':'" + engine.web +
            "').replace('{q}',encodeURIComponent(v));}" +
            "document.getElementById('f').onsubmit=function(e){e.preventDefault();go(false);};" +
            "document.getElementById('im').onclick=function(){go(true);};</script>" +
            "<h3>نشانک‌ها</h3>" + links(bookmarks) + "<h3>تاریخچهٔ اخیر</h3>" + links(history) + "</html>"
    }

    private fun looksLikeDomain(u: String): Boolean {
        var host = u
        val cut = host.indexOfAny(charArrayOf('/', '?', '#'))
        if (cut >= 0) host = host.substring(0, cut)
        val at = host.lastIndexOf('@')
        if (at >= 0) host = host.substring(at + 1)
        if (host.startsWith("[")) return host.contains("]") // IPv6؛ عمومی/خصوصی را judgeNavigation می‌گوید
        val colon = host.lastIndexOf(':')
        if (colon >= 0) {
            val port = host.substring(colon + 1)
            if (port.isEmpty() || !port.all { it in '0'..'9' }) return false
            host = host.substring(0, colon)
        }
        if (host.equals("localhost", ignoreCase = true)) return true
        val labels = host.trimEnd('.').split(".")
        if (labels.size < 2) return false
        if (labels.any { it.isEmpty() || it.startsWith("-") || it.endsWith("-") ||
                !it.all { c -> c.isLetterOrDigit() || c == '-' } }) return false
        val tld = labels.last()
        val ipv4 = labels.size == 4 && labels.all { it.all { c -> c in '0'..'9' } }
        return ipv4 || (tld.length >= 2 && tld.all { it.isLetter() })
    }

    /** نوار نشانی: خالی/about:blank یعنی خانهٔ داخلی، دامنه/آی‌پی/localhost ‏https می‌گیرد، طرح
     *  صریح برای judgeNavigation می‌ماند (غیر http(s) آنجا رد می‌شود، هرگز بی‌صدا جست‌وجو نمی‌شود)
     *  و بقیه (فاصله، یک کلمه، برچسب خراب) جست‌وجوست. حالت تصاویر فقط جست‌وجو را عوض می‌کند. */
    fun normalizeAddress(text: String?, engineId: String? = "duckduckgo",
                         images: Boolean = false): String {
        val u = (text ?: "").trim()
        if (u.isEmpty() || u.equals(HOME_URL, ignoreCase = true) ||
            u.equals("about:blank", ignoreCase = true)) return HOME_URL
        if (u.any { it.isWhitespace() || it.code < 32 || it.code == 127 })
            return searchUrlFor(engineId, u, images)
        if (u.startsWith("//")) return "https:$u"
        val colon = u.indexOf(':')
        if (colon > 0) {
            val before = u.substring(0, colon)
            val cut = u.indexOfAny(charArrayOf('/', '?', '#'))
            val schemeLike = (cut < 0 || colon < cut) && before[0].isLetter() &&
                before.all { it.isLetterOrDigit() || it == '+' || it == '-' || it == '.' } &&
                !looksLikeDomain(u) // ‏example.com:8080 / localhost:8080 میزبان:پورت‌اند، نه طرح
            if (schemeLike) {
                if (before.equals("http", ignoreCase = true) ||
                    before.equals("https", ignoreCase = true))
                    return before.lowercase() + "://" + u.substring(colon + 1).trimStart('/')
                return u
            }
        }
        return if (looksLikeDomain(u)) "https://$u" else searchUrlFor(engineId, u, images)
    }

    /** هر نشانی trace به سبک Cloudflare (هر میزبانی): صفحهٔ آی‌پی خام خروجی. */
    fun isTraceUrl(url: String?): Boolean {
        val uri = try { java.net.URI((url ?: "").trim()) } catch (e: Exception) { null }
        if (uri == null) return false
        val path = (uri.path ?: "").trimEnd('/').lowercase()
        return path == "/cdn-cgi/trace" || path.endsWith("/cdn-cgi/trace")
    }

    /** حکم ناوبری سطح بالا. about:blank تنها صفحهٔ بی‌شبکه است؛ بقیه http(s) به میزبان عمومی با
     *  روش سالم. trace و نشانی دارای نام کاربری/رمز رد می‌شوند. */
    fun judgeNavigation(methodHealthy: Boolean, url: String?): BrowserVerdict {
        val u = (url ?: "").trim()
        if (u.equals("about:blank", ignoreCase = true)) return BrowserVerdict(BrowserAction.KeepOpen)
        if (!methodHealthy)
            return BrowserVerdict(BrowserAction.CloseNow, "روش این مرورگر سالم نیست؛ هیچ صفحه‌ای باز نمی‌شود")
        val uri = try { java.net.URI(u) } catch (e: Exception) { null }
        if (uri == null || (uri.scheme != "https" && uri.scheme != "http") || uri.host == null)
            return BrowserVerdict(BrowserAction.StayClosed, "فقط نشانی http/https باز می‌شود")
        if (isTraceUrl(u))
            return BrowserVerdict(BrowserAction.StayClosed,
                "صفحهٔ آزمون نشت در مرورگر نمایش داده نمی‌شود؛ فقط کشور خروجی نشان داده می‌شود")
        if (!uri.userInfo.isNullOrEmpty())
            return BrowserVerdict(BrowserAction.StayClosed, "نشانی دارای نام کاربری/رمز باز نمی‌شود")
        if (privateHost(uri.host))
            return BrowserVerdict(BrowserAction.StayClosed, "نشانی محلی/خصوصی در این مرورگر باز نمی‌شود")
        return BrowserVerdict(BrowserAction.KeepOpen)
    }

    /** نشانی‌هایی که می‌توانند وارد تاریخچه/نشانک/پیوند خانه شوند: فقط http(s) عمومی، هرگز
     *  trace/داخلی. بررسی طرح صریح است: judgeNavigation به‌تنهایی about:blank را KeepOpen می‌دهد
     *  (خالی‌کردن باید همیشه بگذرد) و آن نباید قابل‌ثبت شود. */
    fun isRecordableUrl(url: String?): Boolean {
        val uri = try { java.net.URI((url ?: "").trim()) } catch (e: Exception) { null }
        if (uri == null) return false
        return (uri.scheme == "https" || uri.scheme == "http") &&
            judgeNavigation(true, url).allowed && !isTraceUrl(url)
    }

    fun isInternalHomeUri(url: String?): Boolean {
        val u = (url ?: "").trim()
        if (u.isEmpty()) return true
        if (u.equals(HOME_URL, ignoreCase = true) ||
            u.startsWith("about:blank", ignoreCase = true) ||
            u.startsWith("about:srcdoc", ignoreCase = true)) return true
        if (u.startsWith("data:", ignoreCase = true)) {
            val rest = u.substring(5)
            return rest.startsWith("text/html", ignoreCase = true) ||
                rest.startsWith(";") || rest.startsWith(",")
        }
        return false
    }

    /** متن نوار نشانی برای منبع تب: خانه/داخلی/trace خالی نشان داده می‌شود، هرگز نشانی
     *  data:/about:/trace که کاربر دوباره بفرستد یا آی‌پی خروجی از آن بخواند. */
    fun addressDisplay(source: String?, isHome: Boolean): String {
        if (isHome) return ""
        val u = (source ?: "").trim()
        if (u.isEmpty() || isTraceUrl(u)) return ""
        if (isInternalHomeUri(u))
            return if (u.equals("about:blank", ignoreCase = true)) u else ""
        return u
    }

    // ── آزمون نشت زمان اجرا (روی دستگاه، هر بار باز شدن، پیش از هر صفحهٔ کاربر) ──
    /** صفحهٔ کاربر بار شود؟ فقط وقتی ناوبری پروکسی مرده بسته شکست خورده، trace داخل مرورگر خروجی خارجی روش
     *  قفل‌شده را نشان می‌دهد (قانون کشور مثل judgeOpen) و WebRTC نه آی‌پی پایه را نشان داده نه نشانی خام محلی را.
     *  هر تردید یعنی بسته ماندن. */
    fun judgeLeakTest(p: BrowserProfile?, f: BrowserLeakFacts?): BrowserVerdict {
        if (p == null || f == null)
            return BrowserVerdict(BrowserAction.StayClosed, "آزمون نشت اجرا نشده؛ مرورگر باز نمی‌شود")
        if (!f.deadProxyFailed)
            return BrowserVerdict(BrowserAction.StayClosed,
                "آزمون نشت رد شد: با پروکسی مرده صفحه باز شد، یعنی مسیر مستقیم وجود دارد؛ مرورگر باز نمی‌شود")
        val bf = BrowserFacts(exitIp = f.liveExitIp, exitCountry = f.liveExitCountry, baselineIp = f.baselineIp)
        exitProblem(p, bf)?.let { return BrowserVerdict(BrowserAction.StayClosed, "آزمون نشت رد شد: $it") }
        if (!f.webRtcChecked)
            return BrowserVerdict(BrowserAction.StayClosed, "آزمون نشت WebRTC اجرا نشد؛ مرورگر باز نمی‌شود")
        for (cand in f.webRtcCandidates ?: emptyArray()) {
            if (cand.isBlank()) continue
            if (!f.baselineIp.isNullOrBlank() && cand.contains(f.baselineIp.trim()))
                return BrowserVerdict(BrowserAction.StayClosed,
                    "آزمون نشت رد شد: WebRTC آی‌پی واقعی/پایه را نشان داد؛ مرورگر باز نمی‌شود")
            if (cand.contains(" typ host") && !cand.contains(".local"))
                return BrowserVerdict(BrowserAction.StayClosed,
                    "آزمون نشت رد شد: WebRTC نشانی محلی را نشان داد؛ مرورگر باز نمی‌شود")
        }
        return BrowserVerdict(BrowserAction.Open)
    }

    /** اسکریپت کاوش کاندید WebRTC: حدود ۲٫۵ ثانیه جمع می‌کند و window.__rahLeak را فهرست JSON می‌کند.
     *  هیچ کاندیدی یعنی قبول (UDP بسته است)؛ نشانی نشت‌کرده یعنی رد. */
    val webRtcProbeScript: String =
        "window.__rahLeak=null;(async()=>{try{const pc=new RTCPeerConnection({iceServers:[{urls:'stun:stun.cloudflare.com:3478'}]});" +
        "const cs=[];pc.onicecandidate=e=>{if(e.candidate)cs.push(e.candidate.candidate)};" +
        "pc.createDataChannel('x');await pc.setLocalDescription(await pc.createOffer());" +
        "await new Promise(r=>setTimeout(r,2500));window.__rahLeak=JSON.stringify(cs);pc.close();}" +
        "catch(e){window.__rahLeak=JSON.stringify(['error:'+e.name])}})();"

    /** منطقهٔ زمانی IANA کشورهای خروجی رایج (ساعت مرورگر باید با خروجی یکی باشد، نه تهران).
     *  null = کشور ناشناخته؛ صدازننده نباید از خودش بسازد. */
    fun timezoneFor(cc: String?): String? = when ((cc ?: "").trim().uppercase()) {
        "DE" -> "Europe/Berlin"; "NL" -> "Europe/Amsterdam"; "GB" -> "Europe/London"
        "FR" -> "Europe/Paris"; "FI" -> "Europe/Helsinki"; "SE" -> "Europe/Stockholm"
        "CH" -> "Europe/Zurich"; "AT" -> "Europe/Vienna"; "PL" -> "Europe/Warsaw"
        "CZ" -> "Europe/Prague"; "ES" -> "Europe/Madrid"; "IT" -> "Europe/Rome"
        "TR" -> "Europe/Istanbul"; "AE" -> "Asia/Dubai"; "SG" -> "Asia/Singapore"
        "JP" -> "Asia/Tokyo"; "KR" -> "Asia/Seoul"; "HK" -> "Asia/Hong_Kong"
        "IN" -> "Asia/Kolkata"; "AU" -> "Australia/Sydney"; "NZ" -> "Pacific/Auckland"
        "CA" -> "America/Toronto"; "US" -> "America/New_York"; "BR" -> "America/Sao_Paulo"
        "ZA" -> "Africa/Johannesburg"; "IL" -> "Asia/Jerusalem"; "RO" -> "Europe/Bucharest"
        "BG" -> "Europe/Sofia"; "HU" -> "Europe/Budapest"; "DK" -> "Europe/Copenhagen"
        "NO" -> "Europe/Oslo"; "IE" -> "Europe/Dublin"; "PT" -> "Europe/Lisbon"
        else -> null
    }
}
