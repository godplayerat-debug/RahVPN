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
        (method ?: "").trim().lowercase() in setOf("psiphon", "fenix", "ghost", "windscribe", "proton", "free")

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
    private fun privateHost(host: String?): Boolean {
        val h = (host ?: "").trim().trim('[', ']').lowercase()
        if (h.isEmpty() || h == "localhost" || h.endsWith(".local") || h.endsWith(".lan") || h.endsWith(".home"))
            return true
        if (":" in h)
            return h == "::1" || h == "::" || h.startsWith("fe8") || h.startsWith("fe9") ||
                h.startsWith("fea") || h.startsWith("feb") || h.startsWith("fc") || h.startsWith("fd") ||
                h.startsWith("::ffff:127.") || h.startsWith("::ffff:10.") || h.startsWith("::ffff:192.168.")
        val parts = h.split(".")
        if (parts.size == 4 && parts.all { (it.toIntOrNull() ?: -1) in 0..255 }) {
            val a = parts[0].toInt(); val b = parts[1].toInt()
            return a == 0 || a == 10 || a == 127 || (a == 172 && b in 16..31) || (a == 192 && b == 168) ||
                (a == 169 && b == 254) || (a == 100 && b in 64..127)
        }
        return false
    }

    /** Address-bar normalization like a real browser: URL kept, bare domain gets https,
     *  anything else (single word "g", spaces) is a web search — never https://g. */
    const val HOME_URL = "https://duckduckgo.com/"
    fun normalizeAddress(text: String?): String {
        val u = (text ?: "").trim()
        if (u.isEmpty()) return HOME_URL
        if (u.contains("://")) return u
        val looksDomain = !u.contains(" ") && u.contains(".") && !u.startsWith(".") && !u.endsWith(".")
        return if (looksDomain) "https://$u"
        else "https://duckduckgo.com/?q=" + java.net.URLEncoder.encode(u, "UTF-8")
    }

    /** حکم ناوبری سطح بالا. about:blank تنها صفحهٔ بی‌شبکه است؛ بقیه http(s) به میزبان عمومی با روش سالم.
     *  نشانی دارای نام کاربری/رمز رد می‌شود. */
    fun judgeNavigation(methodHealthy: Boolean, url: String?): BrowserVerdict {
        val u = (url ?: "").trim()
        if (u == "about:blank") return BrowserVerdict(BrowserAction.KeepOpen)
        if (!methodHealthy)
            return BrowserVerdict(BrowserAction.CloseNow, "روش این مرورگر سالم نیست؛ هیچ صفحه‌ای باز نمی‌شود")
        val uri = try { java.net.URI(u) } catch (e: Exception) { null }
        if (uri == null || (uri.scheme != "https" && uri.scheme != "http") || uri.host == null)
            return BrowserVerdict(BrowserAction.StayClosed, "فقط نشانی http/https باز می‌شود")
        if (!uri.userInfo.isNullOrEmpty())
            return BrowserVerdict(BrowserAction.StayClosed, "نشانی دارای نام کاربری/رمز باز نمی‌شود")
        if (privateHost(uri.host))
            return BrowserVerdict(BrowserAction.StayClosed, "نشانی محلی/خصوصی در این مرورگر باز نمی‌شود")
        return BrowserVerdict(BrowserAction.KeepOpen)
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
