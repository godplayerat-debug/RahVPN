package com.rahvpn.app

/**
 * «کانفیگ رایگان هوشمند»: خروجی تمیز/خالی برای سرویس‌های هوش مصنوعی از فهرست‌های عمومی
 * 0xRadikal/Free-v2ray-Configs. اولویت منابع صریح است: meta (Muse) > google >
 * secure > verified — هم در نمونه‌برداری وزنی، هم در امتیاز (پاداش منبع) و هم در
 * چرخش پشتیبان‌ها (اول داخل همین فهرست‌های AI). این فایل خالص است (بدون شبکه/دیسک)
 * تا SmartAiPlanTest روی JVM اجرا شود؛ پروب واقعی از داخل SOCKS با FreeConfigNet است.
 * هیچ API خصوصی/حسابی در کار نیست: فقط صفحه‌های عمومی سرویس‌ها خوانده می‌شوند.
 */
object SmartAiPlan {
    /** منابع به ترتیب اولویت (meta = فهرست Muse/متا، google = فهرست گوگل). */
    val SOURCES = listOf("meta", "google", "secure", "verified")
    /** وزن نمونه‌برداری هر منبع در استخر اسکن: meta چهار برابر verified سهم می‌گیرد. */
    val WEIGHTS = mapOf("meta" to 4, "google" to 3, "secure" to 2, "verified" to 1)
    /** پاداش امتیاز (کمتر بهتر): خروجی meta/google حتی با تأخیر بیشتر جلو می‌افتد. */
    val BONUS = mapOf("meta" to 3000.0, "google" to 2000.0, "secure" to 500.0, "verified" to 0.0)
    /** پشتیبان‌های رتبه‌بندی‌شده برای چرخش هنگام کپچا/مسدودی (بهترین + این تعداد). */
    const val BACKUPS = 7
    /** حداکثر چرخش موتور روی پشتیبان‌ها در یک اتصال (هر چرخش = xray تازه + پروب AI). */
    const val MAX_ROTATIONS = 4
    /** کلید تنظیم دستی اولویت (همان کلید ویندوز). */
    const val PRIORITY_KEY = "smartai.priority"
    /** شناسه‌های اولویت: ai = کانفیگ رایگان هوشمند اول (پیش‌فرض)، free = کانفیگ رایگان جلو می‌افتد، none = بدون مزیت هوش مصنوعی. */
    const val PRIORITY_AI = "ai"; const val PRIORITY_FREE = "free"; const val PRIORITY_NONE = "none"
    /** گزینه‌های اولویت برای تنظیمات دستی (پیش‌فرض اول است). */
    val PRIORITIES = arrayOf(
        Opt(PRIORITY_AI, "کانفیگ رایگان هوشمند (پیش‌فرض)", "در خودکار زودتر شروع می‌شود و فهرست‌های meta و google اول‌اند"),
        Opt(PRIORITY_FREE, "کانفیگ رایگان", "در خودکار کانفیگ رایگان زودتر شروع می‌شود؛ هوشمند مزیت شروع ندارد"),
        Opt(PRIORITY_NONE, "بدون مزیت هوش مصنوعی", "هیچ‌کدام جلو نمی‌افتند و فهرست‌ها سهم و امتیاز برابر دارند"))
    /** اولویت ذخیره‌شده ← شناسهٔ شناخته‌شده؛ ناشناخته/خالی = پیش‌فرض هوش مصنوعی. */
    fun normalizePriority(priority: String?): String = when ((priority ?: "").trim().lowercase()) {
        PRIORITY_FREE -> PRIORITY_FREE; PRIORITY_NONE -> PRIORITY_NONE; else -> PRIORITY_AI }
    /** مزیت کانفیگ رایگان هوشمند (اولویت منبع + شروع زودتر در خودکار) برقرار است؟ */
    fun aiAdvantage(priority: String?): Boolean = normalizePriority(priority) == PRIORITY_AI

    fun weightOf(source: String?, priority: String? = PRIORITY_AI): Int =
        if (normalizePriority(priority) == PRIORITY_NONE) 1 else WEIGHTS[source] ?: 1
    fun bonusOf(source: String?, priority: String? = PRIORITY_AI): Double =
        if (normalizePriority(priority) == PRIORITY_NONE) 0.0 else BONUS[source] ?: 0.0
    /** رتبهٔ منبع (۰ = meta)؛ منبع ناشناخته/غیر-AI همیشه بعد از هر چهار فهرست AI است. */
    fun sourceRank(source: String?): Int = SOURCES.indexOf(source).let { if (it < 0) SOURCES.size else it }

    enum class Verdict { Ok, Captcha, Waitlist, Blocked, Geo, Unknown }

    /** صفحه‌های عمومی پروب (بدون ورود): Muse/متا اول، بعد Claude، ChatGPT و Gemini. */
    val PROBES = listOf(
        "muse" to "https://www.meta.ai/",
        "claude" to "https://claude.ai/",
        "chatgpt" to "https://chatgpt.com/",
        "gemini" to "https://gemini.google.com/")

    private val CAPTCHA = listOf("captcha", "are you human", "verify you are human", "cf-chl",
        "challenge-platform", "hcaptcha", "recaptcha", "turnstile", "unusual traffic")
    private val GEO = listOf("not available in your country", "not available in your region",
        "unsupported country", "unsupported region", "not supported in your country",
        "in your country yet", "in your region yet")
    private val WAITLIST = listOf("waitlist", "join the waitlist", "coming soon to your")
    private val BLOCKED = listOf("access denied", "you have been blocked", "request blocked",
        "ip address has been blocked", "temporarily blocked")
    /** نشانهٔ صفحهٔ سالم هر سرویس (نام خودش در بدنه/عنوان)؛ بدون آن ۲۰۰ هم «نامعلوم» است. */
    private val OK_MARKERS = mapOf(
        "muse" to listOf("meta ai", "meta.ai", "muse"),
        "claude" to listOf("claude", "anthropic"),
        "chatgpt" to listOf("chatgpt", "openai"),
        "gemini" to listOf("gemini", "google ai"))

    /**
     * حکم یک پروب: ترتیب کپچا > جغرافیا > لیست انتظار > مسدود > سالم > نامعلوم.
     * [status] کد HTTP (۰ = جواب نداد)، [body] ابتدای بدنه و [location] هدر Location.
     */
    fun classify(service: String, status: Int, body: String?, location: String? = null): Verdict {
        val t = ((body ?: "") + "\n" + (location ?: "")).lowercase()
        if (CAPTCHA.any { it in t }) return Verdict.Captcha
        if (status == 451 || GEO.any { it in t }) return Verdict.Geo
        if (WAITLIST.any { it in t }) return Verdict.Waitlist
        if (status == 403 || BLOCKED.any { it in t }) return Verdict.Blocked
        val markers = OK_MARKERS[service] ?: listOf(service)
        if (status in 200..399 && markers.any { it in t }) return Verdict.Ok
        return Verdict.Unknown
    }

    /**
     * حکم کلی چند سرویس: Muse سالم به‌تنهایی کافی است (اولویت meta)؛ وگرنه دو سرویس سالم.
     * کپچا/مسدودی فقط وقتی حکم کلی است که هیچ سرویسی سالم نباشد.
     */
    fun aggregate(byService: Map<String, Verdict>): Verdict {
        if (byService.isEmpty()) return Verdict.Unknown
        val ok = byService.values.count { it == Verdict.Ok }
        if (byService["muse"] == Verdict.Ok || ok >= 2) return Verdict.Ok
        if (ok == 1 && byService.values.none { it == Verdict.Captcha || it == Verdict.Blocked || it == Verdict.Geo })
            return Verdict.Ok
        return when {
            byService.values.any { it == Verdict.Captcha } -> Verdict.Captcha
            byService.values.any { it == Verdict.Geo } -> Verdict.Geo
            byService.values.any { it == Verdict.Blocked } -> Verdict.Blocked
            byService.values.any { it == Verdict.Waitlist } -> Verdict.Waitlist
            ok == 1 -> Verdict.Ok
            else -> Verdict.Unknown
        }
    }

    /** چرخش به پشتیبان بعدی لازم است؟ کپچا/مسدود/جغرافیا یعنی IP تمیز نیست. */
    fun shouldRotate(v: Verdict): Boolean =
        v == Verdict.Captcha || v == Verdict.Blocked || v == Verdict.Geo

    /** جریمه/پاداش حکم پروب در امتیاز نهایی (کمتر بهتر). */
    fun verdictDelta(v: Verdict): Double = when (v) {
        Verdict.Ok -> -5000.0
        Verdict.Unknown -> 0.0
        Verdict.Waitlist -> 2000.0
        Verdict.Captcha -> 8000.0
        Verdict.Blocked, Verdict.Geo -> 20000.0
    }

    /** کشورهای خروجی ترجیحی برای AI (پاداش کوچک؛ ایران/نامعلوم هرگز جلو نمی‌افتد). */
    val PREFERRED_LOC = setOf("US", "CA", "GB", "DE", "NL", "FR", "IE", "SE", "CH", "AU", "JP", "SG")
    fun locDelta(loc: String?): Double =
        if ((loc ?: "").trim().uppercase() in PREFERRED_LOC) -300.0 else 0.0

    /**
     * امتیاز نهایی کانفیگ رایگان هوشمند (کمتر بهتر): امتیاز پایهٔ FreeConfig (تأخیر + دانلود)
     * منهای پاداش منبع (meta > google > secure > verified) و کشور ترجیحی،
     * به‌علاوهٔ جریمهٔ حکم پروب. پس meta سالم حتی از secure سریع‌تر جلو می‌افتد،
     * ولی meta کپچادار پشت verified سالم می‌رود (چرخش داخل فهرست‌های AI اول).
     */
    fun score(base: Double, source: String?, verdict: Verdict, loc: String? = null,
              priority: String? = PRIORITY_AI): Double =
        base - bonusOf(source, priority) + verdictDelta(verdict) + locDelta(loc)

    fun verdictFa(v: Verdict): String = when (v) {
        Verdict.Ok -> "AI باز است"
        Verdict.Captcha -> "کپچا خواست"
        Verdict.Waitlist -> "لیست انتظار"
        Verdict.Blocked -> "مسدود"
        Verdict.Geo -> "در این کشور نیست"
        Verdict.Unknown -> "نامعلوم"
    }
}
