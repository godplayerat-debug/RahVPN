package com.rahvpn.app

/**
 * 0.11.9 اندروید (پورت ScanLevel / RaceBudget / ScanKind / RaceJudge ویندوز 0.11.4–0.11.6، src/app/Rah/ScanPlan.cs و RaceJudge.cs):
 * مسابقهٔ دو مرحله‌ای به‌جای «اولین روش وصل‌شده (با فرصت به خارجی‌ها) برنده».
 *   مرحلهٔ ۱: هر روشی که وصل شد همان لحظه پینگ می‌خورد (اتصال تازه به 1.1.1.1:80 از داخل SOCKS همان روش، کمترینِ ۳ نمونه)؛
 *     برای هر خانواده (WireGuard، MASQUE، Gool، Psiphon، Outline، Direct…) فقط بهترینِ پینگ؛ چند تای اول نامزد می‌شوند.
 *   مرحلهٔ ۲: نامزدها هم‌زمان آزمون تأخیر HTTPS (generate_204 روی یک اتصال TLS نگه‌داشته) و بعد دانلود ۲۵۶ کیلوبایت.
 *     امتیاز = میانه + نصف نوسان + جریمهٔ گم‌شدن (فقط با ≥۸ نمونه) + جریمهٔ پهنای باند. کمترین برنده؛ تا ۱۰٪ مساوی → WARP، بعد زودتر.
 *   بودجه: «زمان اسکن» (۱۰ / ۲۰ / ۳۰ ثانیه / بدون محدودیت) و «نوع اتصال» (سریع / کامل) و «مهلت اتصال» (ConnectWait).
 * فقط اعداد زمانی و مسابقهٔ جدول ScanLevel پورت شده‌اند؛ اسکن نشانی‌های خود برنامه (EndpointScan ویندوز: WgPool، MasquePool، …)
 * روی اندروید نیست — aether خودش اسکن می‌کند (--scan turbo).
 * منطق محض (زمان‌ها به میلی‌ثانیه از «اتصال»)؛ آزمون RaceJudgeTest.
 */
class ScanLevel(val totalSec: Int, val minPhase1Sec: Double, val lateGraceSec: Double, val phase1CapSec: Double, val finalists: Int,
                val pingWaitSec: Double, val delaySec: Double, val bandwidthSec: Double, val minPhase2Sec: Double, val title: String) {
    /**
     * 0.12.0 (ستون PeerFallbackSec جدول ScanLevel ویندوز): موتوری که با نشانی اسکن‌شده (BPB / warpscout) تا این مدت پس از شروعش وصل
     * نشد، بدون آن (اسکن خود aether) دوباره اجرا می‌شود و نشانی‌های همان کلید روی این شبکه فراموش می‌شوند.
     */
    val peerFallbackSec: Int get() = when (totalSec) { 10 -> 3; 20 -> 5; 30 -> 8; else -> 12 }
    companion object {
        const val DEFAULT = 30
        val OPTIONS = intArrayOf(10, 20, 30, 0)
        /** همان سطرهای جدول ScanLevel.Table ویندوز (ستون‌های مسابقه). */
        val TABLE = arrayOf(
            ScanLevel(10, 3.0, 1.0, 6.0, 2, 0.5, 1.2, 1.3, 0.8, "۱۰ ثانیه (سریع)"),
            ScanLevel(20, 6.0, 2.0, 12.0, 3, 1.0, 2.3, 2.7, 1.7, "۲۰ ثانیه"),
            ScanLevel(30, 9.0, 3.0, 18.0, 3, 1.5, 3.5, 4.0, 2.5, "۳۰ ثانیه (پیشنهادی)"),
            ScanLevel(0, 9.0, 4.0, 40.0, 4, 2.0, 6.0, 8.0, 2.5, "بدون محدودیت (اسکن کامل)"))
        /** سطر جدول برای گزینهٔ ذخیره‌شده (۰ = بدون محدودیت؛ مقدار نامعتبر = پیش‌فرض ۳۰). */
        fun of(seconds: Int): ScanLevel = TABLE.firstOrNull { it.totalSec == seconds } ?: TABLE.first { it.totalSec == DEFAULT }
        fun valid(seconds: Int) = if (seconds in OPTIONS) seconds else DEFAULT
    }
}

/**
 * «نوع اتصال» (ScanKind ویندوز، 0.11.6 exit-prefs): quick (پیش‌فرض) = «اسکن سریع و اتصال سریع» (مرحلهٔ ۱ چند ثانیه بعد از اولین اتصال
 * تمام می‌شود)؛ full = «اسکن کامل تا زمان تعیین‌شده» (همهٔ روش‌ها تا نزدیک پایان زمان اسکن فرصت دارند و دست‌کم ۵ نامزد سنجیده می‌شوند).
 */
object ScanKind {
    const val QUICK = "quick"; const val FULL = "full"
    /** 0.12.0 (پورت 0.12.0-conn-time ویندوز، درخواست کاربر ۲۰۲۶-۱۲-۲۱): پیش‌فرض «اسکن کامل»؛ مقدار ذخیره‌شده (quick یا full) دست نمی‌خورد. */
    const val DEFAULT = true
    val OPTIONS = booleanArrayOf(false, true)
    /** quick / full؛ نبود کلید یا مقدار نامعتبر = پیش‌فرض. */
    fun parse(v: String?): Boolean { val t = (v ?: "").trim()
        return if (t.equals(FULL, ignoreCase = true)) true else if (t.equals(QUICK, ignoreCase = true)) false else DEFAULT }
    fun format(full: Boolean) = if (full) FULL else QUICK
    fun title(full: Boolean) = if (full) "اسکن کامل تا زمان تعیین‌شده" else "اسکن سریع و اتصال سریع"
    /** 0.12.0-conn-time: برچسب منو («پیش‌فرض: …» روی گزینهٔ پیش‌فرض). */
    fun menuTitle(full: Boolean) = SettingLabel.of(title(full), full == DEFAULT)
}

/** 0.12.0-conn-time (درخواست کاربر): گزینهٔ پیش‌فرض هر تنظیم در منو با پیشوند «پیش‌فرض:» نشان داده می‌شود. */
object SettingLabel {
    const val DEFAULT_PREFIX = "پیش‌فرض: "
    fun of(title: String, isDefault: Boolean) = if (isDefault) DEFAULT_PREFIX + title else title
}

/** بودجهٔ زمانی مسابقه (RaceBudget ویندوز). همهٔ زمان‌ها میلی‌ثانیه از لحظهٔ «اتصال»؛ Long.MAX_VALUE = بی‌سقف. */
class RaceBudget(val level: ScanLevel = ScanLevel.of(ScanLevel.DEFAULT), connectWaitSec: Int = 0, val full: Boolean = false) {
    val connectWaitSec = ConnectWait.valid(connectWaitSec)

    companion object {
        const val RESERVE_MS = 500L
        const val FULL_UNLIMITED_WAIT_MS = 60_000L
        const val FULL_FINALISTS = 5
        fun of(seconds: Int, connectWaitSec: Int = 0, full: Boolean = false) = RaceBudget(ScanLevel.of(seconds), connectWaitSec, full)
        private fun ms(sec: Double) = (sec * 1000).toLong()
    }

    val totalMs: Long? get() = if (level.totalSec > 0) level.totalSec * 1000L else null
    val minPhase1Ms get() = ms(level.minPhase1Sec)
    val lateGraceMs get() = ms(level.lateGraceSec)
    val phase1CapMs get() = ms(level.phase1CapSec)
    val pingWaitMs get() = ms(level.pingWaitSec)
    val maxDelayMs get() = ms(level.delaySec)
    val maxBandwidthMs get() = ms(level.bandwidthSec)
    val minPhase2Ms get() = ms(level.minPhase2Sec)
    /** اسکن کامل: جای مرحلهٔ ۲ کامل پیش از سقف کل. */
    val phase2RoomMs get() = pingWaitMs + maxDelayMs + maxBandwidthMs
    val finalists get() = if (full) maxOf(level.finalists, FULL_FINALISTS) else level.finalists

    private fun legacyMs(m: Mode) = Plan.deadline(m) * 1000L

    /** آخرین لحظه‌ای که وصل شدن هنوز برای «انتخاب بهترین» پذیرفته است. */
    fun connectDeadlineMs(m: Mode): Long = totalMs?.let { it - RESERVE_MS } ?: if (connectWaitSec > 0) connectWaitSec * 1000L else legacyMs(m)

    /**
     * سقف «وصل شدن»: اگر تا سقف بودجه هیچ روشی وصل نشد، تا مهلت اتصال (۰ = مهلت قدیمی هر حالت) منتظر «اولین» اتصال می‌ماند
     * و همان را بی‌درنگ انتخاب می‌کند (بودجه سقف «انتخاب بهترین» است، نه «وصل شدن»).
     */
    fun giveUpAtMs(m: Mode): Long {
        val sel = connectDeadlineMs(m)
        val legacy = if (connectWaitSec > 0) connectWaitSec * 1000L else legacyMs(m)
        return maxOf(legacy, sel)
    }

    /**
     * 0.12.0-conn-time (لاگ میدانی ۲۰۲۶-۱۲-۲۱ ۱۴:۳۳، «اسکن کامل» + ۱۰ ثانیه: «انتخاب … در ثانیهٔ 6.5»): زودترین لحظهٔ انتخاب از «اتصال».
     * اسکن کامل با زمان اسکن: خود زمان اسکن (Total − Reserve)، نه زودتر. «خودکار (حداقل ۱۰ ثانیه)»: دست‌کم ثانیهٔ ۱۰. صفر = بی‌کف.
     */
    val pickNotBeforeMs: Long get() {
        var t = ConnectWait.minPickSec(connectWaitSec) * 1000L
        val tot = totalMs
        if (full && tot != null) { val s = tot - RESERVE_MS; if (s > t) t = s }
        return t
    }
    /** 0.12.0-conn-time: انتخاب در now چقدر دیگر صبر می‌کند. اولین اتصال بعد از کف (اینترنت کند) = بی‌انتظار، همان لحظه (قاعدهٔ E102). */
    fun holdBeforePickMs(now: Long): Long = if (now >= pickNotBeforeMs) 0 else pickNotBeforeMs - now
    /** 0.12.0-conn-time: جای پس از مرحلهٔ ۱ پیش از کف انتخاب: مرحلهٔ ۲ کامل با دو خانواده، وگرنه فقط انتظار پینگ. */
    fun roomAfterPhase1Ms(groups: Int): Long = if (groups >= 2) phase2RoomMs else pingWaitMs

    /** پایان مرحلهٔ ۱ وقتی اولین روش در first وصل شد؛ groups = خانواده‌های وصل‌شده تا این لحظه. */
    fun phase1EndMs(first: Long, groups: Int = 1): Long {
        val floor = pickNotBeforeMs - roomAfterPhase1Ms(groups)   // 0.12.0-conn-time: روش‌ها تا پیش از کف انتخاب فرصت دارند
        if (full) {
            val t = totalMs
            var fe = if (t != null) t - RESERVE_MS - phase2RoomMs else first + FULL_UNLIMITED_WAIT_MS
            if (fe < floor) fe = floor
            return maxOf(fe, first)
        }
        var end = maxOf(first + lateGraceMs, minPhase1Ms)
        val cap = maxOf(first, phase1CapMs)
        if (end > cap) end = cap
        if (end < floor) end = floor   // 0.12.0-conn-time: «خودکار (حداقل ۱۰ ثانیه)»
        totalMs?.let { val hard = it - RESERVE_MS; if (end > hard) end = hard }
        return maxOf(end, first)
    }

    class Phase2Plan(val pingWaitMs: Long, val delayMs: Long, val bandwidthMs: Long) {
        val phase2 get() = delayMs > 0
        val sumMs get() = pingWaitMs + delayMs + bandwidthMs
    }

    /** تقسیم باقی‌ماندهٔ بودجه بعد از مرحلهٔ ۱ (t1 = لحظهٔ پایان مرحلهٔ ۱). */
    fun after(t1: Long, finalists: Int): Phase2Plan {
        val left = leftMs(t1)
        if (left <= 0) return Phase2Plan(0, 0, 0)
        val ping = minOf(left, pingWaitMs)
        val rest = if (left == Long.MAX_VALUE) Long.MAX_VALUE else left - ping
        if (finalists < 2 || rest < minPhase2Ms) return Phase2Plan(ping, 0, 0)
        val delay = minOf(maxDelayMs.toDouble(), rest * 0.45).toLong()
        val bw = minOf(if (rest == Long.MAX_VALUE) Long.MAX_VALUE else rest - delay, maxBandwidthMs)
        return Phase2Plan(ping, delay, bw)
    }

    /** زمان باقی‌مانده تا سقف سخت از elapsed (منفی نمی‌شود)؛ بی‌سقف = Long.MAX_VALUE. */
    fun leftMs(elapsed: Long): Long { val t = totalMs ?: return Long.MAX_VALUE; return maxOf(0, t - RESERVE_MS - elapsed) }
}

/**
 * داور مسابقه (RaceJudge ویندوز).
 * psiphonHandicap (0.11.9): حاشیهٔ ۶۰٪ مرحلهٔ ۲ برای «سایفون مستقیم» (psiphonHandicap(mode, راه خروج)).
 */
class RaceJudge(private val preferForeign: Boolean, val budget: RaceBudget = RaceBudget(), private val psiphonHandicap: Boolean = true) {
    companion object {
        const val MIN_SUCCESS = 0.6
        /**
         * 0.12.0-throttle (لاگ ۱۰:۰۸:۲۷ «پینگ: masque-nat64-fi جواب نداد» و بعد همان برنده شد): روشی که بعد از سقف زمان اسکن وصل شد
         * پینگش هنوز در جریان بود — «اندازه‌گیری نشد»، نه «جواب نداد». مرتب‌سازی مثل پینگ نامعلوم.
         */
        const val PING_NOT_MEASURED = -2
        const val PING_NOT_MEASURED_TEXT = "اندازه‌گیری نشد (وقت مرحلهٔ ۱ تمام بود)"
        fun pingResult(finished: Boolean, value: Int) = if (finished) value else PING_NOT_MEASURED
        /** متن لاگ پینگ مرحلهٔ ۱؛ null = متن معمول (Latency.format). */
        fun pingText(ping: Int): String? = if (ping == PING_NOT_MEASURED) PING_NOT_MEASURED_TEXT else null
        const val MIN_SAMPLES_FOR_LOSS = 8
        /** خروجی غیرایرانی برنده است اگر حداکثر ۲ برابر + ۲۰۰ باشد (ForeignClose ویندوز 0.11.6). */
        const val FOREIGN_TOLERANCE = 2.0; const val FOREIGN_SLACK_MS = 200.0
        const val TIE_TOLERANCE = 1.10
        const val BW_BYTES = 256_000; const val BW_WEIGHT = 0.25; const val BW_MAX_PENALTY = 3000.0
        /** 0.11.6 exit-prefs (مورد ۵): خانواده‌هایی که خروجی خارجی‌شان بر خروجی ایرانِ همان خانواده ترجیح دارد (۲ برابر + ۲۰۰). */
        val FOREIGN_FIRST_FAMILIES = listOf("Direct", "Outline")

        /**
         * 0.11.6 exit-prefs (ویندوز 55ee3f3): «سایفون مستقیم» (direct-psiphon: Psiphon از داخل راهبرد عبور ByeDPI) ناپایدار است؛
         * پینگش در رتبه‌بندی مرحلهٔ ۱ (نامزدها و انتخاب بدون مرحلهٔ ۲) ۱٫۵ برابر + ۳۰۰ میلی‌ثانیه حساب می‌شود.
         */
        const val UNSTABLE_FACTOR = 1.5; const val UNSTABLE_SLACK_MS = 300.0
        fun unstable(name: String?) = (name ?: "").trim().equals("direct-psiphon", ignoreCase = true)
        fun demote(name: String?, v: Double): Double = if (unstable(name) && v >= 0 && !v.isInfinite()) v * UNSTABLE_FACTOR + UNSTABLE_SLACK_MS else v
        /**
         * 0.11.9 (ویندوز e152b71/c5b201a، درخواست کاربر): در مرحلهٔ ۲ «سایفون مستقیم» فقط وقتی برنده می‌شود که امتیاز خامش دست‌کم ۶۰٪
         * بهتر از بهترین نامزد پایدارِ دیگر باشد (امتیاز ≤ ۰٫۴۰ × بهترینِ دیگر)؛ اگر تنها نامزد پایدار باشد باز انتخاب می‌شود.
         * نه با قاعدهٔ تساوی و نه با ترجیح خروجی خارجی دوباره برنده نمی‌شود. اگر کاربر «اتصال مستقیم» با راه خروج «از راه Psiphon
         * (با سرور)» را خودش انتخاب کرده اعمال نمی‌شود.
         */
        const val PSIPHON_PHASE2_MARGIN = 0.60
        fun psiphonBeatsByMargin(psiphonScore: Double, bestOther: Double) = psiphonScore <= bestOther * (1 - PSIPHON_PHASE2_MARGIN)
        fun psiphonHandicap(m: Mode, directBranch: String?) = !(m == Mode.Direct && directBranch == "psiphon")

        fun foreignClose(foreign: Double, best: Double) = !foreign.isInfinite() && foreign >= 0 && best >= 0 && foreign <= best * FOREIGN_TOLERANCE + FOREIGN_SLACK_MS

        /** ترجیح خروجی خارجی: «خودکار». (0.11.6 exit-prefs: و «اتصال مستقیم» با راه خروج «خودکار»؛ Plan.prefersForeign) */
        fun prefersForeign(m: Mode, directBranch: String?) = Plan.prefersForeign(m, directBranch)

        /** خانوادهٔ روش از نام (wg-nat64-de ← WireGuard، warp-psiphon ← MASQUE، …). */
        fun family(name: String?): String {
            val n = (name ?: "").lowercase()
            return when {
                n.startsWith("wg") -> "WireGuard"
                n.startsWith("masque") || n.startsWith("warp-") -> "MASQUE"
                n.startsWith("gool") -> "Gool"
                n.startsWith("mim") -> "MIM"
                n.startsWith("psiphon") -> "Psiphon"
                n.startsWith("outline") -> "Outline"
                n.startsWith("direct") -> "Direct"
                n.startsWith("hybrid") -> "Hybrid"
                else -> n.indexOf('-').let { if (it > 0) n.substring(0, it) else n }
            }
        }

        /** کمترین نمونهٔ معتبر (≥0)؛ ‎-1 اگر هیچ. */
        fun bestPing(samples: List<Int>) = samples.filter { it >= 0 }.minOrNull() ?: -1

        class DelayResult(val score: Double, val ok: Int, val median: Int)

        /** امتیاز تأخیر مرحلهٔ ۲ (میلی‌ثانیه، ‎-1 = بی‌جواب). بی‌نهایت = ناپایدار یا بی‌نمونه. */
        fun delayScore(samples: List<Int>?): DelayResult {
            if (samples.isNullOrEmpty()) return DelayResult(Double.POSITIVE_INFINITY, 0, -1)
            val good = samples.filter { it >= 0 }.sorted()
            val success = good.size.toDouble() / samples.size
            if (good.isEmpty() || success < MIN_SUCCESS) return DelayResult(Double.POSITIVE_INFINITY, good.size, -1)
            val median = good[(good.size - 1) / 2]
            val mean = good.average(); val sd = Math.sqrt(good.sumOf { (it - mean) * (it - mean) } / good.size)
            val loss = if (samples.size >= MIN_SAMPLES_FOR_LOSS) (1 - success) * 1000 else 0.0
            return DelayResult(median + 0.5 * sd + loss, good.size, median)
        }

        /** جریمهٔ پهنای باند: میلی‌ثانیهٔ لازم برای ۲۵۶ KB × ۰٫۲۵، حداکثر ۳۰۰۰. bytes<0 = اجرا نشد (بی‌جریمه). */
        fun bandwidthPenalty(bytes: Long, ms: Int): Double {
            if (bytes < 0) return 0.0
            if (bytes == 0L || ms <= 0) return BW_MAX_PENALTY
            val msFor = BW_BYTES * ms.toDouble() / bytes
            return minOf(BW_MAX_PENALTY, msFor * BW_WEIGHT)
        }
    }

    class Entry(val name: String, val foreign: Boolean, val warp: Boolean, val connectedAt: Long, val group: String) {
        var ping = -1
        var score = Double.POSITIVE_INFINITY; var delayPart = Double.POSITIVE_INFINITY; var bwPart = 0.0
        var ok = 0; var total = 0; var median = -1
        var bwBytes = -1L; var bwMs = -1
        val kbps get() = if (bwBytes > 0 && bwMs > 0) bwBytes / 1.024 / bwMs else 0.0
        val stable get() = score != Double.POSITIVE_INFINITY
    }

    private val list = ArrayList<Entry>()
    val entries: List<Entry> get() = list

    fun connected(name: String, foreign: Boolean, at: Long, warp: Boolean = false): Entry =
        Entry(name, foreign, warp, at, family(name) + if (preferForeign && foreign) "+exit" else "").also { list.add(it) }

    /** پایان مرحلهٔ ۱؛ null = هنوز هیچ روشی وصل نشده. */
    val phase1EndMs: Long? get() = list.minOfOrNull { it.connectedAt }?.let { budget.phase1EndMs(it, list.map { e -> e.group }.distinct().size) }

    internal fun pingKey(e: Entry): Int = if (e.ping < 0) Int.MAX_VALUE else demote(e.name, e.ping.toDouble()).toInt()

    /** سایفون مستقیمی که در آخرین winner با وجود امتیاز بهتر، به‌خاطر حاشیهٔ ۶۰٪ کنار رفت (برای لاگ)؛ null = هیچ. */
    var psiphonHeldBack: Entry? = null; private set

    private val byPingThenTime = compareBy<Entry>({ pingKey(it) }, { it.connectedAt })

    /** مرحلهٔ ۱: بهترینِ پینگ هر خانواده، بعد n تای اول؛ در ترجیح خارجی اگر هیچ نامزدی خارجی نیست، بهترین خارجی جای آخری. */
    fun pickFinalists(n: Int = -1): List<Entry> {
        val best = list.groupBy { it.group }.values.map { g -> g.sortedWith(byPingThenTime).first() }.sortedWith(byPingThenTime).toMutableList()
        // 0.11.6 exit-prefs: در Direct و Outline خروجی خارجیِ همان خانواده اگر تا ۲ برابر + ۲۰۰ پینگ خروجی ایرانش باشد جای آن را می‌گیرد
        if (preferForeign) for (fam in FOREIGN_FIRST_FAMILIES) {
            val ir = best.firstOrNull { it.group == fam }; val fx = best.firstOrNull { it.group == "$fam+exit" }
            if (ir != null && fx != null && fx.ping >= 0 && (ir.ping < 0 || foreignClose(pingKey(fx).toDouble(), pingKey(ir).toDouble()))) best.remove(ir)
        }
        val k = if (n < 0) budget.finalists else n
        val top = best.take(k).toMutableList()
        if (preferForeign && k > 0 && top.size == k && top.none { it.foreign }) {
            best.drop(k).firstOrNull { it.foreign }?.let { top[k - 1] = it }
        }
        return top
    }

    /** انتخاب بدون مرحلهٔ ۲ (یک نامزد، یا وقت نماند) و «همه ناپایدار»: بهترین پینگ، با همان ترجیح خارجی. */
    fun pingWinner(finalists: List<Entry>): Entry? {
        if (finalists.isEmpty()) return null
        val byPing = finalists.sortedWith(byPingThenTime)
        val top = byPing[0]
        if (preferForeign && !top.foreign) {
            val f = byPing.firstOrNull { it.foreign && it.ping >= 0 }
            if (f != null && (top.ping < 0 || foreignClose(pingKey(f).toDouble(), pingKey(top).toDouble()))) return f
        }
        return top
    }

    fun scored(e: Entry, samples: List<Int>?, bwBytes: Long = -1, bwMs: Int = -1) {
        val d = delayScore(samples)
        e.delayPart = d.score; e.ok = d.ok; e.median = d.median; e.total = samples?.size ?: 0
        e.bwBytes = bwBytes; e.bwMs = bwMs
        e.bwPart = bandwidthPenalty(bwBytes, bwMs)
        e.score = e.delayPart + e.bwPart
    }

    /**
     * برندهٔ نهایی: کمترین امتیاز؛ تا ۱۰٪ بدتر مساوی است و از مساوی‌ها WARP، بعد زودتر وصل‌شده. با ترجیح خارجی، بهترین خارجیِ پایدار
     * برنده است اگر حداکثر ۲ برابر + ۲۰۰ باشد. هیچ نامزد پایدار: بهترین پینگ.
     */
    fun winner(finalists: List<Entry>): Entry? {
        psiphonHeldBack = null
        if (finalists.isEmpty()) return null
        var stable = finalists.filter { it.stable }.sortedWith(compareBy<Entry>({ it.score }, { pingKey(it) }))
        if (stable.isEmpty()) return pingWinner(finalists)
        if (psiphonHandicap) {
            val other = stable.firstOrNull { !unstable(it.name) }   // بهترین نامزد پایدارِ غیرسایفون‌مستقیم (stable مرتب است)
            if (other != null) {
                psiphonHeldBack = stable.firstOrNull { unstable(it.name) && !psiphonBeatsByMargin(it.score, other.score) && it.score < other.score }
                stable = stable.filter { !unstable(it.name) || psiphonBeatsByMargin(it.score, other.score) }
            }
        }
        val top = stable[0]
        val best = stable.filter { it.score <= top.score * TIE_TOLERANCE }.sortedWith(compareBy<Entry>({ !it.warp }, { it.connectedAt })).first()
        if (preferForeign && !best.foreign) {
            val f = stable.firstOrNull { it.foreign }
            if (f != null && foreignClose(f.score, top.score)) return f
        }
        return best
    }
}
