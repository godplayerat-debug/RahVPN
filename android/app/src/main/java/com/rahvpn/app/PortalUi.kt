package com.rahvpn.app

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.RadialGradient
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.view.View
import android.view.animation.LinearInterpolator
import android.widget.FrameLayout
import kotlin.math.cos
import kotlin.math.sin

/**
 * طرح ۰٫۱۳ اندروید — «پورتال» (انتخاب مالک، گزینهٔ ۴): حلقه‌های هولوگرافیک
 * فیروزه‌ای/بنفش دور یک هستهٔ نورانی؛ خود پورتال دکمهٔ اتصال است و هر روش
 * اتصال یک دایرهٔ نئونی زیر آن. کاملاً متفاوت از منظومهٔ خورشیدی قبلی.
 * منطق اتصال دست نخورده؛ این فایل فقط ظاهر است.
 */

/** حساب خالص پورتال (بدون وابستگی اندرویدی؛ تست: PortalPlanTest، موتانت: android/ci/uimutants.sh). */
object PortalPlan {
    /** یک دور کامل حلقهٔ بیرونی: ۳۰ ثانیه (آرام، کم‌مصرف). */
    const val SPIN_MS = 30_000L

    /** زاویهٔ حلقهٔ [ring]؛ حلقه‌ها یکی‌درمیان خلاف جهت هم می‌چرخند و درونی‌ها تندترند.
     *  با حرکت کمتر، همه سر جای اولشان می‌ایستند. */
    fun ringAngleDeg(ring: Int, elapsedMs: Long, reducedMotion: Boolean): Double {
        val base = ring * 37.0
        if (reducedMotion) return base
        val dir = if (ring % 2 == 0) 1.0 else -1.0
        val speed = 1.0 + ring * 0.35
        return base + dir * elapsedMs.mod(SPIN_MS).toDouble() / SPIN_MS * 360.0 * speed
    }

    /** شعاع نسبی هر حلقه از بیرونی‌ترین (۱٫۰) تا هسته. */
    fun ringRadius(ring: Int): Double = when (ring.coerceIn(0, 4)) {
        0 -> 1.0; 1 -> 0.84; 2 -> 0.68; 3 -> 0.52; else -> 0.36
    }

    /** تعداد تیک/قطعهٔ هر حلقه (حلقهٔ بیرونی ریزتر و پرتیک‌تر است). */
    fun ringSegments(ring: Int): Int = when (ring.coerceIn(0, 4)) {
        0 -> 60; 1 -> 44; 2 -> 32; 3 -> 24; else -> 16
    }

    /** شعاع دایرهٔ روش (dp)؛ روش انتخاب‌شده بزرگ‌تر است. */
    fun chipRadiusDp(chosen: Boolean): Int = if (chosen) 30 else 26

    /** ارتفاع صحنهٔ پورتال (dp) متناسب با صفحه، ولی همیشه در بازهٔ خوانا. */
    fun stageHeightDp(screenHeightDp: Int): Int = (screenHeightDp * 0.40).toInt().coerceIn(280, 360)

    /** قطر پورتال (dp) نسبت به ارتفاع صحنه. */
    fun portalDp(stageHeightDp: Int): Int = (stageHeightDp * 0.94).toInt().coerceIn(250, 335)

    /** رنگ نئونی هر روش (ARGB)؛ شانزده رنگ جدا برای شانزده روش. */
    fun methodColor(index: Int): Int = when (index.mod(16)) {
        0 -> 0xFF22D3EE.toInt()   // خودکار: فیروزه‌ای
        1 -> 0xFF38BDF8.toInt()   // NAT64: آسمانی
        2 -> 0xFF818CF8.toInt()   // WireGuard: نیلی
        3 -> 0xFFA855F7.toInt()   // MASQUE: بنفش
        4 -> 0xFFE879F9.toInt()   // Psiphon: ارغوانی
        5 -> 0xFF2DD4BF.toInt()   // Gool: سبزآبی
        6 -> 0xFF34D399.toInt()   // مستقیم: سبز
        7 -> 0xFFFBBF24.toInt()   // Hybrid: کهربایی
        8 -> 0xFF7C3AED.toInt()   // Tor: بنفش تیره
        9 -> 0xFFFF7139.toInt()   // Fenix: نارنجی فایرفاکس
        10 -> 0xFFA3E635.toInt()  // Ghostunnel: لایم
        11 -> 0xFF60A5FA.toInt()  // Windscribe: آبی
        12 -> 0xFF059669.toInt()  // Proton: سبز تیره
        13 -> 0xFFFDE68A.toInt()  // کانفیگ رایگان: کرم طلایی
        14 -> 0xFFFB7185.toInt()  // Veilora: رز
        else -> 0xFF6EE7B7.toInt() // کانفیگ رایگان هوشمند: سبز نعنایی روشن
    }

    /** جای ذرهٔ [seed] به‌صورت کسر ۰..۱ از صحنه (قطعی، بدون Random تا هر فریم نلرزد). */
    fun particle(seed: Int): Pair<Double, Double> {
        var h = seed * 2654435761L
        h = h xor (h ushr 13); val x = (h and 0xFFFF) / 65535.0
        h = h xor (h ushr 17); val y = (h and 0xFFFF) / 65535.0
        return x to y
    }
}

/**
 * حساب خالص بخش تنظیمات روش‌های تازهٔ ۰٫۱۳ (Tor / فینیکس / Ghostunnel / Windscribe / Proton / کانفیگ رایگان):
 * کدام بخش زیر کدام روش بیاید، گزینه‌های کشور، بررسی ورودی فرم‌ها و متن‌های خلاصه.
 * بدون API اندروید و بدون شبکه/دیسک تا ModeUiPlanTest روی JVM اجرا شود (موتانت: android/ci/uimutants.sh).
 * خودِ ورود/سهمیه/ذخیرهٔ کانفیگ با FenixNet / GhostNet / WgStore است؛ این‌جا فقط تصمیم‌های نمایشی.
 */
object ModeUiPlan {
    enum class Section { None, Tor, Fenix, Ghost, Windscribe, Proton, Free, Veilora, SmartAi, VpnGate, TunnelBear }

    /** بخش تنظیمات هر روش؛ روش‌های قدیمی بخش تازه ندارند (گزینه‌هایشان همان Routes است). */
    fun sectionFor(m: Mode): Section = when (m) {
        Mode.Tor -> Section.Tor
        Mode.Fenix -> Section.Fenix
        Mode.Ghost -> Section.Ghost
        Mode.Windscribe -> Section.Windscribe
        Mode.Proton -> Section.Proton
        Mode.FreeConfig -> Section.Free
        Mode.Veilora -> if (VeiloraFeature.ENABLED) Section.Veilora else Section.None   // deferred: no settings section
        Mode.SmartAi -> Section.SmartAi
        Mode.VpnGate -> Section.VpnGate
        Mode.TunnelBear -> Section.TunnelBear
        else -> Section.None
    }

    /** منبع کانفیگ WireGuard هر روش؛ null = این روش کانفیگ وارداتی ندارد. */
    fun sourceFor(m: Mode): WgConfigPlan.Source? = when (m) {
        Mode.Windscribe -> WgConfigPlan.Source.Windscribe
        Mode.Proton -> WgConfigPlan.Source.Proton
        Mode.FreeConfig -> WgConfigPlan.Source.Free
        Mode.TunnelBear -> WgConfigPlan.Source.TunnelBear
        else -> null
    }

    // ───── Tor ─────
    /** پل دستی فقط برای این دو حمل‌کننده لازم است؛ بقیه پل داخلی دارند. */
    fun needsManualBridges(transport: String?): Boolean = transport == "manual" || transport == "webtunnel"

    /** خط زیر «پل دستی»: چند پل معتبر ذخیره شده؛ برای حمل‌کنندهٔ دستیِ بدون پل، هشدار (اتصال با E170 می‌میرد). */
    fun bridgeLine(transport: String?, manualText: String?): String {
        val manual = TorPlan.parseBridges(manualText)
        val n = if (transport == "webtunnel") manual.count { it.startsWith("webtunnel ") } else manual.size
        return when {
            needsManualBridges(transport) && n == 0 -> "⚠ هنوز پل معتبری وارد نشده؛ بدون پل این روش وصل نمی‌شود"
            n == 0 -> "پل دستی وارد نشده (پل‌های داخلی استفاده می‌شوند)"
            else -> "$n پل معتبر ذخیره شده"
        }
    }

    // ───── Ghostunnel: بررسی فرم ورود (همان GhostForms.ValidEmail ویندوز) ─────
    fun validEmail(e: String?): Boolean {
        val s = (e ?: "").trim()
        return s.contains("@") && s.contains(".") && !s.contains(" ")
    }

    /** کد دومرحله‌ای: خالی یعنی ندارم؛ وگرنه ۶ تا ۸ رقم (فاصله و خط تیره نادیده گرفته می‌شود). */
    fun validOtp(otp: String?): Boolean {
        val s = (otp ?: "").replace(" ", "").replace("-", "")
        return s.isEmpty() || (s.length in 6..8 && s.all { it.isDigit() })
    }

    /** اولین خطای فرم ورود Ghostunnel؛ null = فرم درست است. رمز هرگز ذخیره/لاگ نمی‌شود. */
    fun ghostSignInError(email: String?, password: String?, otp: String?): String? = when {
        !validEmail(email) -> "ایمیل درست وارد نشده است"
        password.isNullOrEmpty() -> "رمز را وارد کنید"
        !validOtp(otp) -> "کد دومرحله‌ای باید ۶ تا ۸ رقم باشد (یا خالی بماند)"
        else -> null
    }

    // ───── فینیکس: چسباندن نشانی صفحهٔ موفقیت ─────
    /** کاربر نشانی کامل صفحهٔ موفقیت موزیلا (با code=) یا خود کد را می‌چسباند؛ هر چیز دیگر خطاست. */
    fun fenixPasteError(pasted: String?): String? {
        val s = (pasted ?: "").trim()
        if (s.isEmpty()) return "نشانی صفحهٔ موفقیت موزیلا را بچسبانید"
        if (s.contains("code=")) return null
        if (!s.contains(" ") && s.length >= 8) return null   // خود کد، بدون نشانی
        return "در این متن کدی پیدا نشد؛ نشانی کامل صفحهٔ موفقیت را کپی کنید"
    }

    // ───── کانفیگ WireGuard وارداتی ─────
    /** سقف اندازهٔ فایل/متن کانفیگ وارداتی؛ کانفیگ واقعی چند صد بایت است. */
    const val MAX_IMPORT_BYTES = 256 * 1024
    fun importSizeOk(bytes: Int): Boolean = bytes in 1..MAX_IMPORT_BYTES

    /** متن چسبانده‌شده باید دست‌کم بخش‌های [Interface] و [Peer] را داشته باشد؛ بررسی کامل با WgConfigPlan است. */
    fun configPasteError(text: String?): String? {
        val s = (text ?: "").lowercase()
        if (s.isBlank()) return "متن کانفیگ WireGuard را بچسبانید"
        if (!s.contains("[interface]") || !s.contains("[peer]"))
            return "این متن کانفیگ WireGuard نیست (بخش [Interface] و [Peer] ندارد)"
        return null
    }

    /** خلاصهٔ کانفیگ‌های واردشده: تعداد و کشورها (هرگز کلید/نشانی سرور در متن نمی‌آید). */
    fun importSummary(count: Int, countries: List<String?>): String {
        if (count <= 0) return "هنوز سروری آماده نیست"
        val cs = countries.mapNotNull { WgConfigPlan.countryCode(it) }.distinct().sorted()
        return "$count سرور آمادهٔ اتصال" + if (cs.isEmpty()) "" else " (${cs.joinToString("، ")})"
    }

    // ───── گزینه‌های کشور ─────
    /** کشور فینیکس: فقط فهرست واقعی موزیلا (کش/تازه)؛ تا نیامده فقط پیشنهاد/سریع‌ترین + انتخاب ذخیره‌شده (کشور ساختگی نه — مثل Ghost item 5). */
    fun fenixCountryOptions(saved: String?, known: List<String> = emptyList(), nameOf: (String) -> String): Array<Opt> {
        val cur = FenixPlan.normalizeCountry(saved)
        // full Mozilla list when known (FenixNet.knownCountries: cache/fetch); no invented cold-start countries
        val knownCodes = known.mapNotNull { WgConfigPlan.countryCode(it) }.distinct()
        val base = knownCodes
        val codes = (base + listOfNotNull(cur.takeIf { it.length == 2 })).distinct()
        val list = arrayListOf(
            Opt(FenixPlan.MOZILLA_PICK, "پیشنهاد موزیلا", "ترتیب خود موزیلا؛ اولین سرور فهرست"),
            Opt(FenixPlan.FASTEST_PICK, "سریع‌ترین", "کمترین تأخیر اندازه‌گیری‌شده میان سرورها"))
        for (cc in codes) list.add(Opt(cc, "${nameOf(cc)} ($cc)", "فقط سرورهای فینیکس در ${nameOf(cc)}"))
        return list.toTypedArray()
    }

    /** کشور Ghostunnel: خودکار/سریع‌ترین + کشورهای فهرست سرور ([known]؛ خالی = پیش‌فرض GhostPlan)؛ انتخاب ذخیره‌شده گم نمی‌شود. */
    fun ghostCountryOptions(saved: String?, known: List<String> = emptyList(), nameOf: (String) -> String): Array<Opt> {
        // ورودی سرور/کش/تنظیمات قدیمی sanitize می‌شود (مثل wgCountryOptions): کد نامعتبر، تکراری و FASTِ داخل فهرست گزینهٔ جعلی نمی‌سازد
        val cur = WgConfigPlan.normalizePick(saved)
        val knownCodes = known.mapNotNull { WgConfigPlan.countryCode(it) }.distinct()
        val base = knownCodes // item 5: the cached server list while disconnected; no invented SG/AU
        val codes = base + listOfNotNull(cur.takeIf { it.length == 2 })
        val list = arrayListOf(
            Opt(GhostPlan.AUTO_PICK, "خودکار (پیشنهادی)", "نزدیک‌ترین منطقه به ایران (خاورمیانه و اروپا اول)، بعد سریع‌ترین سرور با اندازه‌گیری واقعی اتصال"),
            Opt(GhostPlan.FASTEST_PICK, "سریع‌ترین", "سریع‌ترین سرور با اندازه‌گیری واقعی اتصال، در هر کشوری"))
        for (cc in codes.distinct()) list.add(Opt(cc, "${nameOf(cc)} ($cc)", "فقط سرورهای Ghostunnel در ${nameOf(cc)}"))
        return list.toTypedArray()
    }

    /** کشور کانفیگ‌های وارداتی: خودکار/سریع‌ترین + کشورهایی که واقعاً کانفیگ دارند؛ انتخاب ذخیره‌شده می‌ماند. */
    fun wgCountryOptions(countries: List<String?>, saved: String?, nameOf: (String) -> String): Array<Opt> {
        val cur = WgConfigPlan.normalizePick(saved)
        val codes = (countries.mapNotNull { WgConfigPlan.countryCode(it) } +
            listOfNotNull(cur.takeIf { it.length == 2 })).distinct().sorted()
        val list = arrayListOf(
            Opt(WgConfigPlan.AUTO_PICK, "خودکار (پیشنهادی)", "بهترین کانفیگ گرفته‌شده، هر کشوری"),
            Opt(WgConfigPlan.FASTEST_PICK, "سریع‌ترین", "کمترین تأخیر اندازه‌گیری‌شده میان کانفیگ‌ها"))
        for (cc in codes) list.add(Opt(cc, "${nameOf(cc)} ($cc)", "فقط کانفیگ‌های ${nameOf(cc)}"))
        return list.toTypedArray()
    }

    /**
     * دروازهٔ دکمهٔ اتصال: روش حسابی/کانفیگی بدون حساب یا کانفیگ نباید با ضربهٔ اتصال
     * شروع شود و بعد خطا بدهد؛ دکمه خاکستری/غیرفعال می‌شود و دلیل فارسی زیر پورتال می‌آید.
     * خروجی null = اتصال مجاز است. [wgCount] تعداد کانفیگ ذخیره‌شدهٔ منبع همان روش است.
     */
    fun connectGate(m: Mode, fenixSignedIn: Boolean, ghostSignedIn: Boolean, wgCount: Int,
                    torTransport: String? = null, torBridges: String? = null,
                    veiloraHasLink: Boolean = false): String? = when (m) {
        Mode.Fenix -> if (fenixSignedIn) null else "اول پایین صفحه وارد حساب فایرفاکس شوید، بعد اتصال را بزنید"
        Mode.Ghost -> if (ghostSignedIn) null else "اول پایین صفحه وارد حساب Ghostunnel شوید، بعد اتصال را بزنید"
        Mode.Windscribe -> if (wgCount > 0) null else "اول پایین صفحه وارد Windscribe شوید (یا حساب رایگان بسازید)، بعد اتصال را بزنید"
        Mode.TunnelBear -> if (wgCount > 0) null else "اول پایین صفحه وارد TunnelBear شوید، بعد اتصال را بزنید"
        Mode.Proton -> if (wgCount > 0) null else "اول پایین صفحه از سایت Proton سرور بگیرید، بعد اتصال را بزنید"
        Mode.FreeConfig -> null   // خودکار از فهرست کشور گرفته می‌شود؛ حساب/کانفیگ لازم نیست
        Mode.SmartAi -> null      // خودکار از فهرست‌های meta/google/secure/verified گرفته می‌شود؛ حساب لازم نیست
        Mode.Veilora -> if (VeiloraFeature.ENABLED && veiloraHasLink) null else "اول پایین صفحه وارد Veilora شوید تا سرورها گرفته شوند، بعد اتصال را بزنید"
        Mode.Tor -> if (needsManualBridges(torTransport) &&
            TorPlan.parseBridges(torBridges).none { torTransport != "webtunnel" || it.startsWith("webtunnel ") })
            "برای این راه Tor اول پایین صفحه پل معتبر وارد کنید" else null
        else -> null
    }

    /** کلیک تراشهٔ روش: تراشه‌ها هرگز خاکستری/غیرفعال نمی‌شوند؛ هنگام اتصال، کلیک روش دیگر مستقیم سوییچ می‌کند (قطع فعلی + اتصال روش تازه، مثل ویندوز)، نه انتخاب برای اتصال بعدی. دروازهٔ حساب/کانفیگ پیش از سوییچ چک می‌شود تا اتصال سالم بی‌دلیل قطع نشود. */
    /** 2026-12-29 owner item 6 (Windows ModeSettings.ReconnectOnSetting): a Ghostunnel country / protocol change while connecting or connected
     *  reconnects at once when the live connection uses Ghostunnel; otherwise it applies to the next connect. */
    fun reconnectOnSetting(live: Boolean, usesMethod: Boolean): Boolean = live && usesMethod

    enum class ChipTap { Select, Switch, Already }
    fun chipTap(off: Boolean, same: Boolean): ChipTap = when {
        same -> ChipTap.Already
        off -> ChipTap.Select
        else -> ChipTap.Switch
    }

    /**
     * تنظیمات و ورود حساب هنگام اتصال هم بازند (ورود Ghost/Fenix به خروجی خارجی نیاز دارد)؛
     * فقط کار برگشت‌ناپذیر (خروج از حساب، حذف کانفیگ) تأیید می‌خواهد، نه قطع‌کردن اتصال.
     */
    fun settingsActionAllowed(connected: Boolean, destructive: Boolean, confirmed: Boolean): Boolean =
        !destructive || confirmed

    /** ضربهٔ تند پشت‌سرهم روی تراشه/دکمهٔ اتصال نباید چند سوییچ/شروع هم‌زمان بسازد (کرش تست میدانی ویندوز): حداقل فاصلهٔ دو ضربهٔ مؤثر. */
    const val TAP_GAP_MS = 800L
    fun tapAllowed(lastMs: Long, nowMs: Long): Boolean = nowMs - lastMs >= TAP_GAP_MS

    // ───── متن حساب/سهمیه ─────
    /** خط حساب: وارد شده/نشده + سهمیه اگر خوانده شده باشد. */
    fun accountLine(service: String, signedIn: Boolean, quota: String?): String =
        if (!signedIn) "حساب $service: وارد نشده‌اید"
        else "حساب $service: وارد شده‌اید" + if (quota.isNullOrBlank()) "" else " — $quota"

    /** خط سهمیه؛ خوانده‌نشده صریح گفته می‌شود، نه خالی. */
    fun quotaLine(quota: String?): String =
        if (quota.isNullOrBlank()) "حجم باقی‌مانده هنوز خوانده نشده" else quota.trim()
}

/** رنگ‌ها و ابزارهای طرح پورتال. */
object Portal {
    val BG_TOP = Color.rgb(4, 7, 24); val BG_BOTTOM = Color.rgb(2, 4, 14)
    val FG = Color.rgb(236, 254, 255); val DIM = Color.rgb(148, 184, 220)
    val CYAN = Color.rgb(34, 211, 238); val VIOLET = Color.rgb(168, 85, 247); val PINK = Color.rgb(232, 121, 249)
    val LILAC = Color.rgb(196, 181, 253); val BLUE = Color.rgb(59, 130, 246)
    val AMBER = Color.rgb(245, 158, 11); val RED = Color.rgb(248, 113, 113); val GREEN = Color.rgb(52, 211, 153)
    val GLASS = Color.argb(24, 56, 189, 248); val GLASS_BORDER = Color.argb(52, 103, 232, 249)
    val SLATE = Color.rgb(71, 85, 120)

    fun bg() = GradientDrawable(GradientDrawable.Orientation.TL_BR, intArrayOf(BG_TOP, Color.rgb(10, 8, 38), BG_BOTTOM))

    /** کارت شیشه‌ای تیره با حاشیهٔ فیروزه‌ای کم‌رنگ. */
    fun glass(c: Context, radiusDp: Int = 20, fill: Int = GLASS, border: Int = GLASS_BORDER) = GradientDrawable().apply {
        val d = c.resources.displayMetrics.density
        setColor(fill); cornerRadius = radiusDp * d; setStroke((1 * d).toInt().coerceAtLeast(1), border)
    }

    fun mix(a: Int, b: Int, t: Float): Int {
        val u = t.coerceIn(0f, 1f)
        return Color.argb((Color.alpha(a) + (Color.alpha(b) - Color.alpha(a)) * u).toInt(),
            (Color.red(a) + (Color.red(b) - Color.red(a)) * u).toInt(),
            (Color.green(a) + (Color.green(b) - Color.green(a)) * u).toInt(),
            (Color.blue(a) + (Color.blue(b) - Color.blue(a)) * u).toInt())
    }
    fun alpha(c: Int, a: Int) = Color.argb(a.coerceIn(0, 255), Color.red(c), Color.green(c), Color.blue(c))

    /** مسیر صاعقه در جعبهٔ ۲۴×۲۴ (مقیاس با s، مرکز cx,cy). */
    fun bolt(cx: Float, cy: Float, s: Float): Path {
        val k = s / 24f; val ox = cx - 12 * k; val oy = cy - 12 * k
        return Path().apply {
            moveTo(ox + 13.5f * k, oy + 1.5f * k); lineTo(ox + 4.5f * k, oy + 13.5f * k); lineTo(ox + 11f * k, oy + 13.5f * k)
            lineTo(ox + 9.5f * k, oy + 22.5f * k); lineTo(ox + 19.5f * k, oy + 9.5f * k); lineTo(ox + 12.8f * k, oy + 9.5f * k); close()
        }
    }
}

/**
 * صحنهٔ پورتال: پورتال وسط، پس‌زمینه سحابی فیروزه‌ای/بنفش و ذره‌های نور.
 * روش‌ها دیگر اینجا نیستند؛ دایره‌هایشان زیر صحنه‌اند (مثل طرح انتخابی).
 */
class PortalStage(c: Context) : FrameLayout(c) {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    init { setWillNotDraw(false); clipChildren = false; clipToPadding = false }

    override fun onLayout(changed: Boolean, l: Int, t: Int, r: Int, b: Int) {
        val cx = (r - l) / 2; val cy = (b - t) / 2
        for (i in 0 until childCount) {
            val v = getChildAt(i)
            v.layout(cx - v.measuredWidth / 2, cy - v.measuredHeight / 2,
                cx + v.measuredWidth / 2, cy + v.measuredHeight / 2)
        }
    }

    override fun dispatchDraw(cv: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val d = resources.displayMetrics.density
        p.style = Paint.Style.FILL
        p.shader = RadialGradient(w * 0.50f, h * 0.48f, w * 0.62f,
            intArrayOf(Color.argb(46, 34, 211, 238), Color.TRANSPARENT), null, Shader.TileMode.CLAMP)
        cv.drawRect(0f, 0f, w, h, p)
        p.shader = RadialGradient(w * 0.88f, h * 0.90f, w * 0.52f,
            intArrayOf(Color.argb(40, 168, 85, 247), Color.TRANSPARENT), null, Shader.TileMode.CLAMP)
        cv.drawRect(0f, 0f, w, h, p)
        p.shader = null
        for (i in 0 until 60) {
            val (fx, fy) = PortalPlan.particle(i + 1)
            p.color = Color.argb(if (i % 5 == 0) 190 else 100, 165, 243, 252)
            cv.drawCircle((fx * w).toFloat(), (fy * h).toFloat(), (if (i % 5 == 0) 1.5f else 0.9f) * d, p)
        }
        super.dispatchDraw(cv)
    }
}

/**
 * پورتال: دکمهٔ اتصال. حلقه‌های قطعه‌قطعهٔ هولوگرافیک خلاف جهت هم می‌چرخند؛
 * خاموش = کم‌نور و ساکن، در حال اتصال = تپنده و تندتر، متصل = روشن و آرام.
 */
class PortalButton(c: Context) : View(c) {
    enum class St { Off, Connecting, On, NoData }
    var state = St.Off
        set(v) { if (field != v) { field = v; restart(); invalidate() } }
    var reducedMotion = false
        set(v) { if (field != v) { field = v; restart(); invalidate() } }

    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    private var elapsed = 0L; private var phase = 0f
    private var anim: ValueAnimator? = null

    init { isClickable = true; isFocusable = true }

    override fun onAttachedToWindow() { super.onAttachedToWindow(); restart() }
    override fun onDetachedFromWindow() { anim?.cancel(); anim = null; super.onDetachedFromWindow() }
    override fun setEnabled(enabled: Boolean) { super.setEnabled(enabled); alpha = if (enabled) 1f else 0.45f }

    private fun restart() {
        anim?.cancel(); anim = null
        if (!isAttachedToWindow || reducedMotion || state == St.Off) { elapsed = 0; phase = 0f; return }
        val dur = if (state == St.Connecting || state == St.NoData) 6_000L else PortalPlan.SPIN_MS
        anim = ValueAnimator.ofFloat(0f, 1f).apply {
            duration = dur; repeatCount = ValueAnimator.INFINITE; interpolator = LinearInterpolator()
            addUpdateListener {
                elapsed = (it.animatedFraction * PortalPlan.SPIN_MS).toLong()
                phase = (it.animatedFraction * 2 * Math.PI).toFloat(); invalidate()
            }
            start()
        }
    }

    override fun onDraw(cv: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val d = resources.displayMetrics.density
        val cx = w / 2; val cy = h / 2; val R = minOf(w, h) / 2 * 0.97f
        val live = state != St.Off
        val pulse = if (state == St.Connecting || state == St.NoData) 0.5f + 0.5f * sin(phase * 4.0).toFloat() else 1f
        val ringCols = intArrayOf(Portal.CYAN, Portal.VIOLET, Portal.CYAN, Portal.PINK, Portal.BLUE)

        // هالهٔ مرکزی
        val glowA = when (state) { St.On -> 130; St.Connecting, St.NoData -> (70 + 80 * pulse).toInt(); St.Off -> 30 }
        p.style = Paint.Style.FILL
        p.shader = RadialGradient(cx, cy, R, intArrayOf(Portal.alpha(Portal.CYAN, glowA), Portal.alpha(Portal.VIOLET, glowA / 3), Color.TRANSPARENT),
            floatArrayOf(0.18f, 0.55f, 1f), Shader.TileMode.CLAMP)
        cv.drawCircle(cx, cy, R, p); p.shader = null

        // حلقه‌های هولوگرافیک: قطعه‌های کمانی + تیک‌های ریز حلقهٔ بیرونی
        p.style = Paint.Style.STROKE; p.strokeCap = Paint.Cap.ROUND
        for (ring in 0..4) {
            val rr = R * PortalPlan.ringRadius(ring).toFloat()
            val col = if (state == St.NoData) Portal.RED else if (live) ringCols[ring] else Portal.SLATE
            val a = when (state) { St.On -> 235 - ring * 22; St.Connecting, St.NoData -> (150 + 85 * pulse).toInt() - ring * 18; St.Off -> 105 - ring * 12 }
            p.color = Portal.alpha(col, a.coerceIn(40, 255))
            p.strokeWidth = (if (ring == 0) 1.4f else 2.4f - ring * 0.25f) * d
            val start = PortalPlan.ringAngleDeg(ring, elapsed, reducedMotion).toFloat()
            val segs = PortalPlan.ringSegments(ring)
            val step = 360f / segs
            val gap = if (ring == 0) step * 0.55f else step * 0.38f
            val box = RectF(cx - rr, cy - rr, cx + rr, cy + rr)
            for (s in 0 until segs) cv.drawArc(box, start + s * step, step - gap, false, p)
        }
        // کمان‌های بلند درخشان روی حلقهٔ دوم (امضای طرح پورتال)
        if (live) {
            val rr = R * PortalPlan.ringRadius(1).toFloat()
            p.strokeWidth = 3.2f * d; p.color = Portal.alpha(if (state == St.NoData) Portal.RED else Portal.CYAN, 200)
            val start = PortalPlan.ringAngleDeg(1, elapsed, reducedMotion).toFloat()
            val box = RectF(cx - rr, cy - rr, cx + rr, cy + rr)
            cv.drawArc(box, start + 20f, 70f, false, p); cv.drawArc(box, start + 200f, 70f, false, p)
        }

        // هستهٔ نورانی
        val coreR = R * 0.20f * (if (state == St.Connecting || state == St.NoData) 0.92f + 0.16f * pulse else 1f)
        p.style = Paint.Style.FILL
        p.shader = RadialGradient(cx, cy, coreR * 2.1f,
            intArrayOf(Color.argb(if (live) 255 else 190, 255, 255, 255),
                Portal.alpha(if (state == St.NoData) Portal.RED else if (live) Portal.CYAN else Portal.SLATE, if (live) 220 else 120), Color.TRANSPARENT),
            floatArrayOf(0f, 0.42f, 1f), Shader.TileMode.CLAMP)
        cv.drawCircle(cx, cy, coreR * 2.1f, p); p.shader = null

        // سه سیارهٔ کوچک دور خورشید وسط (هویت راه)؛ با حرکت کمتر سر جایشان می‌ایستند
        p.style = Paint.Style.FILL
        val planetCols = intArrayOf(Portal.CYAN, Portal.PINK, Portal.AMBER)
        for (i in 0..2) {
            val rr = R * (0.52f + i * 0.16f)
            val ang = Math.toRadians(PortalPlan.ringAngleDeg(i + 1, elapsed, reducedMotion) + i * 120.0)
            val px = cx + (rr * cos(ang)).toFloat(); val py = cy + (rr * sin(ang)).toFloat()
            p.color = Portal.alpha(planetCols[i], if (live) 235 else 130)
            cv.drawCircle(px, py, (3.2f - i * 0.5f) * d, p)
            p.color = Portal.alpha(Color.WHITE, if (live) 200 else 110)
            cv.drawCircle(px - d, py - d, 1.1f * d, p)
        }

        // نماد روشن/خاموش وسط هسته
        p.style = Paint.Style.STROKE; p.strokeCap = Paint.Cap.ROUND
        p.strokeWidth = 4f * d; p.color = if (live) Color.rgb(8, 47, 73) else Color.argb(220, 236, 254, 255)
        val pr = coreR * 0.78f
        cv.drawArc(RectF(cx - pr, cy - pr, cx + pr, cy + pr), -55f, 290f, false, p)
        cv.drawLine(cx, cy - pr * 1.3f, cx, cy - pr * 0.3f, p)
    }
}

/** نوع آیکون هر روش. */
enum class Glyph { Auto, Nat64, WireGuard, Masque, Psiphon, Gool, Direct, Hybrid, Tor, Fenix, Ghost, Windscribe, Proton, Free, Veilora, SmartAi }

/**
 * دایرهٔ یک روش اتصال: حلقهٔ نئونی دور آیکون و نام زیرش؛
 * انتخاب‌شده بزرگ‌تر، روشن‌تر و با نشان تیک (مثل طرح پورتال).
 */
class MethodChip(c: Context, val glyph: Glyph, val label: String, val index: Int) : View(c) {
    var chosen = false
        set(v) { if (field != v) { field = v; invalidate() } }
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    private val path = Path()

    init { isClickable = true; isFocusable = true; contentDescription = "روش $label" }
    // تراشهٔ روش هرگز خاکستری نمی‌شود (حتی هنگام اتصال یا بدون حساب)؛ خاکستری فقط دکمهٔ اتصال است
    override fun setEnabled(enabled: Boolean) { super.setEnabled(enabled); alpha = 1f }

    override fun onDraw(cv: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val d = resources.displayMetrics.density
        val col = PortalPlan.methodColor(index)
        val cx = w / 2; val cy = 36 * d; val r = PortalPlan.chipRadiusDp(chosen) * d

        if (chosen) {   // هالهٔ روش انتخاب‌شده
            p.style = Paint.Style.FILL
            p.shader = RadialGradient(cx, cy, r * 1.85f, intArrayOf(Portal.alpha(col, 120), Color.TRANSPARENT), null, Shader.TileMode.CLAMP)
            cv.drawCircle(cx, cy, r * 1.85f, p); p.shader = null
        }
        // بدنهٔ شیشه‌ای تیره
        p.style = Paint.Style.FILL
        p.shader = RadialGradient(cx - r * 0.4f, cy - r * 0.5f, r * 1.9f,
            intArrayOf(Color.rgb(23, 30, 66), Color.rgb(8, 11, 32)), null, Shader.TileMode.CLAMP)
        cv.drawCircle(cx, cy, r, p); p.shader = null
        // حلقهٔ نئونی: کمان اصلی رنگ روش + کمان دوم فیروزه‌ای
        p.style = Paint.Style.STROKE; p.strokeCap = Paint.Cap.ROUND
        p.strokeWidth = (if (chosen) 2.8f else 2f) * d
        p.color = Portal.alpha(col, if (chosen) 255 else 175)
        val box = RectF(cx - r, cy - r, cx + r, cy + r)
        cv.drawArc(box, -80f, 250f, false, p)
        p.color = Portal.alpha(Portal.CYAN, if (chosen) 220 else 120)
        cv.drawArc(box, 185f, 75f, false, p)

        drawGlyph(cv, cx, cy, r * 1.05f, if (chosen) Portal.FG else Portal.mix(col, Color.WHITE, 0.35f), d)

        if (chosen) {   // نشان تیک گوشهٔ بالا
            val bx = cx + r * 0.78f; val by = cy - r * 0.78f; val br = 9 * d
            p.style = Paint.Style.FILL; p.color = Portal.CYAN; cv.drawCircle(bx, by, br, p)
            p.style = Paint.Style.STROKE; p.strokeWidth = 2f * d; p.color = Color.rgb(8, 47, 73)
            cv.drawLine(bx - 4 * d, by, bx - 1.2f * d, by + 3 * d, p)
            cv.drawLine(bx - 1.2f * d, by + 3 * d, bx + 4.2f * d, by - 3.4f * d, p)
        }

        p.style = Paint.Style.FILL; p.shader = null; p.color = if (chosen) Portal.CYAN else Portal.FG
        p.textAlign = Paint.Align.CENTER; p.typeface = if (chosen) Typeface.DEFAULT_BOLD else Typeface.DEFAULT
        p.textSize = 11.5f * d
        val room = w - 4 * d
        val tw = p.measureText(label); if (tw > room) p.textSize = p.textSize * room / tw
        p.setShadowLayer(3 * d, 0f, 1 * d, Color.argb(200, 2, 4, 14))
        cv.drawText(label, cx, h - 6 * d, p)
        p.clearShadowLayer()
    }

    private fun drawGlyph(cv: Canvas, cx: Float, cy: Float, s: Float, col: Int, d: Float) {
        val k = s / 24f; val ox = cx - 12 * k; val oy = cy - 12 * k
        fun X(v: Float) = ox + v * k
        fun Y(v: Float) = oy + v * k
        p.shader = null; p.color = col; p.strokeCap = Paint.Cap.ROUND; p.strokeJoin = Paint.Join.ROUND
        when (glyph) {
            Glyph.Auto -> { p.style = Paint.Style.FILL; cv.drawPath(Portal.bolt(cx, cy, s), p) }
            Glyph.Nat64 -> {
                p.style = Paint.Style.STROKE; p.strokeWidth = 1.8f * d
                cv.drawRoundRect(RectF(X(9f), Y(2f), X(15f), Y(8f)), 1.5f * k, 1.5f * k, p)
                for (x in floatArrayOf(2f, 9f, 16f)) cv.drawRoundRect(RectF(X(x), Y(16f), X(x + 6f), Y(22f)), 1.5f * k, 1.5f * k, p)
                cv.drawLine(X(12f), Y(8f), X(12f), Y(16f), p); cv.drawLine(X(5f), Y(12f), X(19f), Y(12f), p)
                cv.drawLine(X(5f), Y(12f), X(5f), Y(16f), p); cv.drawLine(X(19f), Y(12f), X(19f), Y(16f), p)
            }
            Glyph.WireGuard -> {
                p.style = Paint.Style.STROKE; p.strokeWidth = 1.9f * d
                path.reset()
                path.moveTo(X(7f), Y(18f)); path.lineTo(X(18.5f), Y(18f))
                path.cubicTo(X(22f), Y(18f), X(23f), Y(12.5f), X(19f), Y(11.8f))
                path.cubicTo(X(18.5f), Y(7f), X(12.5f), Y(5f), X(10f), Y(9.5f))
                path.cubicTo(X(7.5f), Y(8.5f), X(5f), Y(10.5f), X(5.6f), Y(13f))
                cv.drawPath(path, p)
                cv.drawLine(X(1f), Y(14f), X(6f), Y(14f), p); cv.drawLine(X(2.5f), Y(18f), X(4.5f), Y(18f), p)
            }
            Glyph.Masque -> {
                p.style = Paint.Style.FILL
                path.reset()
                path.moveTo(X(1.5f), Y(8f)); path.cubicTo(X(6f), Y(6f), X(9f), Y(8f), X(12f), Y(9.5f))
                path.cubicTo(X(15f), Y(8f), X(18f), Y(6f), X(22.5f), Y(8f))
                path.cubicTo(X(23f), Y(14f), X(20f), Y(18f), X(16f), Y(17f))
                path.cubicTo(X(14f), Y(16.5f), X(13f), Y(14.5f), X(12f), Y(14.5f))
                path.cubicTo(X(11f), Y(14.5f), X(10f), Y(16.5f), X(8f), Y(17f))
                path.cubicTo(X(4f), Y(18f), X(1f), Y(14f), X(1.5f), Y(8f)); path.close()
                cv.drawPath(path, p)
                p.color = Color.argb(200, 20, 10, 40)
                cv.drawOval(RectF(X(5f), Y(10f), X(10f), Y(13.2f)), p); cv.drawOval(RectF(X(14f), Y(10f), X(19f), Y(13.2f)), p)
            }
            Glyph.Gool -> {
                p.style = Paint.Style.STROKE; p.strokeWidth = 1.9f * d
                cv.drawCircle(cx, cy, 10f * k, p); cv.drawCircle(cx, cy, 5.5f * k, p)
                p.style = Paint.Style.FILL; cv.drawCircle(cx, cy, 2f * k, p)
            }
            Glyph.Direct -> {
                p.style = Paint.Style.STROKE; p.strokeWidth = 2.1f * d
                cv.drawLine(X(2f), Y(12f), X(20f), Y(12f), p)
                cv.drawLine(X(14f), Y(6f), X(20.5f), Y(12f), p); cv.drawLine(X(14f), Y(18f), X(20.5f), Y(12f), p)
                cv.drawLine(X(6f), Y(8f), X(6f), Y(16f), p); cv.drawLine(X(10f), Y(9.5f), X(10f), Y(14.5f), p)
            }
            Glyph.Hybrid -> {
                p.style = Paint.Style.STROKE; p.strokeWidth = 2f * d
                path.reset(); path.moveTo(X(2f), Y(12f)); path.lineTo(X(9f), Y(12f))
                path.cubicTo(X(13f), Y(12f), X(13f), Y(5f), X(20f), Y(5f))
                path.moveTo(X(9f), Y(12f)); path.cubicTo(X(13f), Y(12f), X(13f), Y(19f), X(20f), Y(19f))
                cv.drawPath(path, p)
                p.style = Paint.Style.FILL; cv.drawCircle(X(20.5f), Y(5f), 2.2f * k, p); cv.drawCircle(X(20.5f), Y(19f), 2.2f * k, p)
            }
            Glyph.Psiphon -> {
                p.style = Paint.Style.STROKE; p.strokeWidth = 2.2f * d
                cv.save(); cv.rotate(-45f, cx, cy)
                cv.drawRoundRect(RectF(X(2f), Y(8.5f), X(14f), Y(15.5f)), 3.5f * k, 3.5f * k, p)
                cv.drawRoundRect(RectF(X(10f), Y(8.5f), X(22f), Y(15.5f)), 3.5f * k, 3.5f * k, p)
                cv.restore()
            }
            Glyph.Tor -> {   // پیاز: لایه‌های هم‌مرکز
                p.style = Paint.Style.STROKE; p.strokeWidth = 1.9f * d
                cv.drawCircle(cx, cy, 10f * k, p); cv.drawCircle(cx, cy, 6.5f * k, p); cv.drawCircle(cx, cy, 3f * k, p)
                cv.drawLine(X(12f), Y(2f), X(14f), Y(-1f), p)
            }
            Glyph.Fenix -> {   // شعله
                p.style = Paint.Style.FILL
                path.reset(); path.moveTo(X(12f), Y(1f))
                path.cubicTo(X(17f), Y(7f), X(21f), Y(10f), X(21f), Y(15f))
                path.cubicTo(X(21f), Y(20f), X(17f), Y(23f), X(12f), Y(23f))
                path.cubicTo(X(7f), Y(23f), X(3f), Y(20f), X(3f), Y(15f))
                path.cubicTo(X(3f), Y(11f), X(6f), Y(8f), X(8f), Y(5f))
                path.cubicTo(X(9f), Y(8f), X(10f), Y(9f), X(12f), Y(10f))
                path.cubicTo(X(11f), Y(6f), X(11f), Y(3f), X(12f), Y(1f)); path.close()
                cv.drawPath(path, p)
            }
            Glyph.Ghost -> {   // روح
                p.style = Paint.Style.STROKE; p.strokeWidth = 2f * d
                path.reset(); path.moveTo(X(5f), Y(21f)); path.lineTo(X(5f), Y(11f))
                path.cubicTo(X(5f), Y(5f), X(19f), Y(5f), X(19f), Y(11f)); path.lineTo(X(19f), Y(21f))
                path.lineTo(X(15.5f), Y(17.5f)); path.lineTo(X(12f), Y(21f)); path.lineTo(X(8.5f), Y(17.5f)); path.close()
                cv.drawPath(path, p)
                p.style = Paint.Style.FILL; cv.drawCircle(X(9.5f), Y(11f), 1.4f * k, p); cv.drawCircle(X(14.5f), Y(11f), 1.4f * k, p)
            }
            Glyph.Windscribe -> {   // باد
                p.style = Paint.Style.STROKE; p.strokeWidth = 2.1f * d
                cv.drawLine(X(2f), Y(8f), X(15f), Y(8f), p); cv.drawArc(RectF(X(13f), Y(4f), X(21f), Y(12f)), -90f, 180f, false, p)
                cv.drawLine(X(2f), Y(13f), X(18f), Y(13f), p)
                cv.drawLine(X(2f), Y(18f), X(12f), Y(18f), p); cv.drawArc(RectF(X(10f), Y(14f), X(18f), Y(22f)), 90f, 180f, false, p)
            }
            Glyph.Proton -> {   // سپر
                p.style = Paint.Style.STROKE; p.strokeWidth = 2f * d
                path.reset(); path.moveTo(X(12f), Y(2f)); path.lineTo(X(20f), Y(5f)); path.lineTo(X(20f), Y(12f))
                path.cubicTo(X(20f), Y(18f), X(16f), Y(21f), X(12f), Y(23f))
                path.cubicTo(X(8f), Y(21f), X(4f), Y(18f), X(4f), Y(12f)); path.lineTo(X(4f), Y(5f)); path.close()
                cv.drawPath(path, p)
                cv.drawLine(X(8.5f), Y(12f), X(11f), Y(14.5f), p); cv.drawLine(X(11f), Y(14.5f), X(15.5f), Y(9.5f), p)
            }
            Glyph.Veilora -> {   // چشم پشت پرده: پلک بادامی + عنبیه
                p.style = Paint.Style.STROKE; p.strokeWidth = 2f * d
                path.reset(); path.moveTo(X(2f), Y(12f))
                path.cubicTo(X(6f), Y(5.5f), X(18f), Y(5.5f), X(22f), Y(12f))
                path.cubicTo(X(18f), Y(18.5f), X(6f), Y(18.5f), X(2f), Y(12f)); path.close()
                cv.drawPath(path, p)
                p.style = Paint.Style.FILL; cv.drawCircle(cx, cy, 3.2f * k, p)
                p.color = Color.argb(200, 20, 10, 40); cv.drawCircle(cx, cy, 1.4f * k, p)
            }
            Glyph.SmartAi -> {   // جرقهٔ هوش مصنوعی: ستارهٔ چهارپر + نقطه
                p.style = Paint.Style.FILL
                path.reset(); path.moveTo(X(12f), Y(2f))
                path.cubicTo(X(13.5f), Y(8f), X(16f), Y(10.5f), X(22f), Y(12f))
                path.cubicTo(X(16f), Y(13.5f), X(13.5f), Y(16f), X(12f), Y(22f))
                path.cubicTo(X(10.5f), Y(16f), X(8f), Y(13.5f), X(2f), Y(12f))
                path.cubicTo(X(8f), Y(10.5f), X(10.5f), Y(8f), X(12f), Y(2f)); path.close()
                cv.drawPath(path, p)
                cv.drawCircle(X(19.5f), Y(4.5f), 1.8f * k, p)
            }
            Glyph.Free -> {   // سند/کانفیگ
                p.style = Paint.Style.STROKE; p.strokeWidth = 2f * d
                cv.drawRoundRect(RectF(X(5f), Y(2f), X(19f), Y(22f)), 2f * k, 2f * k, p)
                cv.drawLine(X(8.5f), Y(8f), X(15.5f), Y(8f), p); cv.drawLine(X(8.5f), Y(12f), X(15.5f), Y(12f), p); cv.drawLine(X(8.5f), Y(16f), X(13f), Y(16f), p)
            }
        }
    }}

/** آیکون کوچک داخل دایره برای کارت سرعت (فلش بالا = آپلود، پایین = دانلود). */
class ArrowBadge(c: Context, private val up: Boolean) : View(c) {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    override fun onDraw(cv: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val d = resources.displayMetrics.density
        val col = if (up) Portal.PINK else Portal.CYAN
        p.style = Paint.Style.FILL; p.color = Portal.alpha(col, 44); cv.drawCircle(w / 2, h / 2, minOf(w, h) / 2, p)
        p.style = Paint.Style.STROKE; p.strokeWidth = 1.8f * d; p.color = col; p.strokeCap = Paint.Cap.ROUND; p.strokeJoin = Paint.Join.ROUND
        val cx = w / 2; val cy = h / 2; val s = minOf(w, h) * 0.22f
        val dir = if (up) -1 else 1
        cv.drawLine(cx, cy - s * dir, cx, cy + s * dir * 0.9f, p)
        cv.drawLine(cx, cy + s * dir * 0.9f, cx - s * 0.7f, cy + s * dir * 0.2f, p)
        cv.drawLine(cx, cy + s * dir * 0.9f, cx + s * 0.7f, cy + s * dir * 0.2f, p)
    }
}

/** آیکون‌های نوار پایین. */
class NavIcon(c: Context, val kind: Int) : View(c) {
    companion object { const val HOME = 0; const val STATS = 1; const val SETTINGS = 2 }
    var active = false
        set(v) { if (field != v) { field = v; invalidate() } }
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    init { isClickable = true; isFocusable = true; contentDescription = when (kind) { HOME -> "خانه"; STATS -> "گزارش"; else -> "تنظیمات" } }

    override fun onDraw(cv: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val d = resources.displayMetrics.density
        if (active) {
            p.style = Paint.Style.FILL; p.color = Portal.alpha(Portal.CYAN, 36)
            val pw = 64 * d; val ph = 44 * d
            cv.drawRoundRect(RectF(w / 2 - pw / 2, h / 2 - ph / 2, w / 2 + pw / 2, h / 2 + ph / 2), ph / 2, ph / 2, p)
        }
        val col = if (active) Portal.CYAN else Portal.DIM
        p.color = col; p.strokeWidth = 1.9f * d; p.strokeCap = Paint.Cap.ROUND; p.strokeJoin = Paint.Join.ROUND
        val cx = w / 2; val cy = h / 2 - 7 * d; val k = d
        when (kind) {
            HOME -> {   // پورتال کوچک به‌جای خانه: دو حلقه و هسته
                p.style = Paint.Style.STROKE
                cv.drawCircle(cx, cy, 9.5f * k, p)
                p.strokeWidth = 1.5f * d
                cv.drawArc(RectF(cx - 6.5f * k, cy - 6.5f * k, cx + 6.5f * k, cy + 6.5f * k), -60f, 240f, false, p)
                p.style = Paint.Style.FILL; cv.drawCircle(cx, cy, 2.4f * k, p)
            }
            STATS -> {
                p.style = Paint.Style.STROKE; p.strokeWidth = 2.4f * d
                cv.drawLine(cx - 6 * k, cy + 7 * k, cx - 6 * k, cy + 1 * k, p)
                cv.drawLine(cx, cy + 7 * k, cx, cy - 7 * k, p)
                cv.drawLine(cx + 6 * k, cy + 7 * k, cx + 6 * k, cy - 2 * k, p)
            }
            else -> {
                p.style = Paint.Style.STROKE
                cv.drawCircle(cx, cy, 3 * k, p)
                for (i in 0 until 8) {
                    val a = Math.toRadians(i * 45.0)
                    cv.drawLine(cx + (6.2f * k * cos(a)).toFloat(), cy + (6.2f * k * sin(a)).toFloat(),
                        cx + (9f * k * cos(a)).toFloat(), cy + (9f * k * sin(a)).toFloat(), p)
                }
                cv.drawCircle(cx, cy, 6.2f * k, p)
            }
        }
        // برچسب فارسی زیر آیکون تا تازه‌کار حدس نزند هر دکمه چیست
        p.style = Paint.Style.FILL; p.color = col; p.textAlign = Paint.Align.CENTER
        p.typeface = if (active) Typeface.DEFAULT_BOLD else Typeface.DEFAULT; p.textSize = 11f * d
        cv.drawText(when (kind) { HOME -> "خانه"; STATS -> "گزارش"; else -> "تنظیمات" }, cx, h - 7 * d, p)
    }
}
