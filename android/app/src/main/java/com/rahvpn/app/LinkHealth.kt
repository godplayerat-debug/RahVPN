package com.rahvpn.app

/**
 * 0.11.6a — پورت LinkHealth ویندوز (0.11.6: 6cbe00b، 88eff3e، a7d7805): پایش پیوستهٔ عبور داده و ترمیم سریع.
 * قبلاً روی اندروید: نگهبان هر ۵ ثانیه یک trace با مهلت ثابت ۴ ثانیه می‌زد؛ بعد از سه شکست فقط E301 در لاگ و «اتصال دوبارهٔ خودکار
 * انجام نمی‌شود» — تونلی که بعد از ضعیف شدن شبکه گیر می‌کرد تا قطع/وصل دستی مرده می‌ماند، و روی خروجی کند (Psiphon، تأخیر ۱+ ثانیه)
 * یک trace تازه (DNS + TCP + HTTP ≈ ۴ رفت‌وبرگشت) از ۴ ثانیه می‌گذشت → E301 کاذب.
 * حالا (همان ثابت‌ها و منطق ویندوز):
 *   • مهلت آزمون = max(۴ / ۳ ثانیه، ۵ × تأخیر داخل تونل + ۱ ثانیه، سقف ۱۵)؛ لینک پر ۹ ثانیه.
 *   • آزمون ناموفقی که در پنجره‌اش ≥ ۱۲۸ KB از TUN رد شده شکست نیست (حداکثر ۶ بار پشت‌سرهم).
 *   • بعد از ۶ ثانیه بی‌داده اجرای دوبارهٔ موتور (حداکثر ۲ بار، فاصله max(۱۰، ۱٫۵ × زمان اتصال موتور + ۵) سقف ۶۰)؛
 *     بعد از ۲۸ ثانیه بی‌داده مسابقهٔ تازه (حداکثر ۳ بار در ۵ دقیقه). برگشت شبکه: موتور فوراً دوباره اجرا می‌شود.
 * منطق محض (زمان به میلی‌ثانیه تزریق می‌شود)؛ آزمون LinkHealthTest.
 */
/**
 * 0.11.6a fix: سابقهٔ اتصال‌های دوبارهٔ خودکار بیرون از LinkHealth. هر اتصال (از جمله اتصال دوبارهٔ خودکار) LinkHealth تازه می‌سازد؛
 * قبلاً شمارش «حداکثر ۳ بار در ۵ دقیقه» با همان نمونه از بین می‌رفت و تونلی که بعد از هر مسابقه باز بی‌داده می‌شد هر ~۳۰ ثانیه
 * بی‌پایان مسابقهٔ تازه می‌گرفت (چرخهٔ «وصل → ۲۸ ثانیه → قطع → در حال اتصال»). حالا سرویس یک سابقهٔ مشترک نگه می‌دارد؛
 * فقط اتصال دستی کاربر آن را پاک می‌کند.
 */
class ReconnectLog {
    val times = ArrayDeque<Long>()
    @Synchronized fun clear() = times.clear()
}

class LinkHealth(startNoData: Boolean = false, now: Long = 0, private val history: ReconnectLog = ReconnectLog()) {
    enum class Act { None, ShowNoData, ShowOk, RestartEngine, Reconnect }

    companion object {
        const val OK_INTERVAL_MS = 4000; const val BAD_INTERVAL_MS = 1500; const val OK_PROBE_TIMEOUT_MS = 4000; const val BAD_PROBE_TIMEOUT_MS = 3000
        const val NO_DATA_AFTER_FAILS = 2; const val MAX_RESTARTS = 2; const val MAX_AUTO_RECONNECTS = 3
        const val RESTART_AFTER_SEC = 6.0; const val RESTART_GAP_SEC = 10.0; const val RECONNECT_AFTER_SEC = 28.0
        const val AUTO_RECONNECT_WINDOW_SEC = 300.0; const val NET_BACK_RESTART_GAP_SEC = 4.0
        const val ALIVE_BYTES = 128L * 1024; const val BUSY_BYTES_PER_SEC = 128L * 1024
        const val BUSY_PROBE_TIMEOUT_MS = 9000; const val MAX_ACTIVE_OVERRIDES = 6
        const val MAX_SETUP_GAP_SEC = 60.0
        const val RTT_FACTOR = 5; const val RTT_SLACK_MS = 1000; const val MAX_PROBE_TIMEOUT_MS = 15000

        /** تأخیر تلاش بعدی وقتی اتصال دوبارهٔ خودکار وصل نشد: ۲، ۴، ۸، بعد همیشه ۱۰ ثانیه. */
        fun retryDelayMs(attempt: Int): Int = if (attempt <= 0) 2000 else minOf(10000, 2000 shl minOf(attempt, 3))
        /** 0.11.6a: اتصال دوبارهٔ خودکاری که وصل نشد (شبکهٔ ضعیف) تا این تعداد تلاش با فاصلهٔ retryDelayMs (AutoReconnect ویندوز). */
        const val AUTO_RECONNECT_TRIES = 6
    }

    private var rxWin = 0L; private var txWin = 0L; private var rate = 0.0; private var overrides = 0
    private var noData = false; private var netWasDown = false; private var fails = 0; private var restarts = 0
    private var badSince: Long? = null; private var lastRestart = Long.MIN_VALUE / 4
    @Volatile private var rttMs = -1
    var setupSec = 0.0; private set

    init { if (startNoData) { noData = true; fails = NO_DATA_AFTER_FAILS; badSince = now } }

    /** بایت‌های TUN از آخرین فراخوانی. */
    fun traffic(dRx: Long, dTx: Long, secs: Double) {
        val r = maxOf(0, dRx); val t = maxOf(0, dTx)
        rxWin += r; txWin += t
        if (secs > 0.2) rate = (r + t) / secs
    }
    val busy get() = rate >= BUSY_BYTES_PER_SEC

    /** تونل تازه (هر اتصال یا اتصال دوبارهٔ خودکار)؛ شمارش اتصال‌های دوبارهٔ خودکار می‌ماند. */
    fun begin(startNoData: Boolean, now: Long, engineSetupSec: Double = 0.0) {
        setupSec = if (engineSetupSec > 0) engineSetupSec else 0.0
        noData = startNoData; fails = if (startNoData) NO_DATA_AFTER_FAILS else 0; badSince = if (startNoData) now else null
        restarts = 0; netWasDown = false; lastRestart = Long.MIN_VALUE / 4; routeCut = false; cutReconnect = false
    }

    /**
     * 0.11.9 fix (پورت LinkHealth.RouteCut ویندوز 54d2e05، E301 میدانی ۲۰۲۶-۱۲-۱۹): عیب‌یابی E301 (DropDiag) گفت «اینترنت داخلی و موتور
     * سالم‌اند؛ مسیر خارج (فیلتر یا سرور روش) قطع است»، ولی نگهبان باز همان موتور را دوباره اجرا کرد و تازه بعد از RECONNECT_AFTER_SEC
     * مسابقهٔ تازه داد. اجرای دوبارهٔ موتور مسیرِ فیلترشده را درست نمی‌کند. حالا:
     *  • routeCut(now): داوری ROUTE برای همین قطعی؛ از آن به بعد هیچ اجرای دوبارهٔ همان موتور نیست و به محض RESTART_AFTER_SEC بی‌داده
     *    (و فاصلهٔ restartGap بعد از ترمیم قبلی) Act.Reconnect؛ سقف autoReconnectAllowed همان است (پر = رفتار قبلی، ترمیم سریع).
     *  • برگشت داده، قطع/تعویض شبکه یا تونل تازه داوری را پاک می‌کند. cutReconnect: آخرین Reconnect به‌خاطر مسیر قطع بود (RouteCuts).
     */
    private var routeCut = false
    val routeCutKnown get() = routeCut
    var cutReconnect = false; private set
    fun routeCut(now: Long): Act {
        if (!noData && fails == 0) return Act.None   // داده در این فاصله برگشت: داوری کهنه
        routeCut = true
        return if (cutDue(now)) takeCutReconnect(now) else Act.None
    }
    private fun cutDue(now: Long) = routeCut && badSince != null && sec(now - badSince!!) >= RESTART_AFTER_SEC &&
        sec(now - lastRestart) >= restartGap && autoReconnectAllowed(now)
    private fun takeCutReconnect(now: Long): Act {
        synchronized(history) { history.times.addLast(now) }
        badSince = now; restarts = 0; cutReconnect = true
        return Act.Reconnect
    }

    val restartGap get() = maxOf(RESTART_GAP_SEC, if (setupSec > 0) minOf(MAX_SETUP_GAP_SEC, 1.5 * setupSec + 5) else 0.0)
    val isNoData get() = noData
    val failCount get() = fails
    val restartCount get() = restarts
    val nextDelayMs get() = if (noData || fails > 0) BAD_INTERVAL_MS else OK_INTERVAL_MS
    val probeTimeoutMs get() = maxOf(if (busy) BUSY_PROBE_TIMEOUT_MS else if (noData || fails > 0) BAD_PROBE_TIMEOUT_MS else OK_PROBE_TIMEOUT_MS, rttProbeTimeoutMs)

    /** آخرین تأخیر داخل تونل (ms)؛ اندازه‌گیری ناموفق (<0) مقدار قبلی را نگه می‌دارد. */
    fun rtt(ms: Int) { if (ms > 0) rttMs = ms }
    val rttProbeTimeoutMs get() = if (rttMs > 0) minOf(MAX_PROBE_TIMEOUT_MS, RTT_FACTOR * rttMs + RTT_SLACK_MS) else 0

    fun netChanged(up: Boolean) { if (!up) { netWasDown = true; routeCut = false } }

    private fun sec(ms: Long) = ms / 1000.0

    /**
     * 0.12.0 (پورت «fast stall detection» ویندوز 0.12.0-test): sentAt = لحظهٔ فرستادن آزمون. آزمونی که بعد از ۳–۴ ثانیه به مهلت رسید ثابت
     * می‌کند تونل از لحظهٔ فرستادن چیزی نبرده، پس قطعی از همان لحظه شمرده می‌شود (قبلاً از لحظهٔ پایان مهلت، که یک مهلت کامل به هر قطعی
     * اضافه می‌کرد). برای جلوگیری از هشدار کاذب ترمیم همچنان «بی‌داده» (NO_DATA_AFTER_FAILS شکست پیاپی بی ترافیک تونل) لازم دارد.
     */
    fun probe(ok: Boolean, now: Long, netUp: Boolean, sentAt: Long? = null): Act {
        val active = maxOf(rxWin, txWin) >= ALIVE_BYTES
        rxWin = 0; txWin = 0
        if (ok) {
            val was = noData
            noData = false; fails = 0; badSince = null; restarts = 0; netWasDown = false; overrides = 0; routeCut = false
            return if (was) Act.ShowOk else Act.None
        }
        if (active && netUp && overrides < MAX_ACTIVE_OVERRIDES) {
            overrides++
            if (!noData) { fails = 0; badSince = null } else badSince = now
            return Act.None
        }
        fails++
        if (badSince == null) badSince = if (sentAt != null && sentAt < now) sentAt else now
        var show = false
        if (!noData && fails >= NO_DATA_AFTER_FAILS) { noData = true; show = true }
        if (!netUp) { netWasDown = true; routeCut = false; return if (show) Act.ShowNoData else Act.None }
        if (netWasDown) {
            netWasDown = false
            if (sec(now - lastRestart) >= NET_BACK_RESTART_GAP_SEC) { restarts++; lastRestart = now; badSince = now; return Act.RestartEngine }
        }
        val bad = sec(now - badSince!!)
        // 0.11.9: مسیر خارج قطع است (DropDiag ROUTE) → بدون ترمیم بی‌فایدهٔ همان موتور، مسابقهٔ تازه
        if (routeCut && autoReconnectAllowed(now)) {
            if (cutDue(now)) return takeCutReconnect(now)
            return if (show) Act.ShowNoData else Act.None
        }
        if (!noData) return if (show) Act.ShowNoData else Act.None   // 0.12.0: یک شکست آرام هرگز گیر نیست (sentAt ممکن است «بد» را همان لحظه بلند کند)
        if (bad >= RECONNECT_AFTER_SEC && sec(now - lastRestart) >= restartGap && autoReconnectAllowed(now)) {
            synchronized(history) { history.times.addLast(now) }
            badSince = now; restarts = 0; cutReconnect = false
            return Act.Reconnect
        }
        if (bad >= RESTART_AFTER_SEC && restarts < MAX_RESTARTS && sec(now - lastRestart) >= restartGap) {
            restarts++; lastRestart = now
            return Act.RestartEngine
        }
        return if (show) Act.ShowNoData else Act.None
    }

    fun autoReconnectAllowed(now: Long): Boolean {
        synchronized(history) {
            val a = history.times
            while (a.isNotEmpty() && sec(now - a.first()) > AUTO_RECONNECT_WINDOW_SEC) a.removeFirst()
            return a.size < MAX_AUTO_RECONNECTS
        }
    }
    fun takeAutoReconnect(now: Long): Boolean { synchronized(history) { if (!autoReconnectAllowed(now)) return false; history.times.addLast(now); return true } }
}

/**
 * 0.11.6a (پورت Watchdog ویندوز 0.11.6: «موتور روش بسته شد → دوباره اجرا می‌شود، نه قطع»): حداکثر ۳ اجرای دوباره در ۵ دقیقه.
 * قبلاً روی اندروید هر بسته شدن موتور برنده (مثلاً kill سیستم زیر فشار حافظه، یا crash موتور روی شبکهٔ ضعیف) کل اتصال را با E303 می‌بست.
 */
class RespawnBudget(private val max: Int = MAX, private val windowMs: Long = WINDOW_MS) {
    companion object { const val MAX = 3; const val WINDOW_MS = 300_000L }
    private var windowStart = Long.MIN_VALUE / 4; private var used = 0
    @Synchronized fun take(now: Long): Boolean {
        if (now - windowStart > windowMs) { windowStart = now; used = 0 }
        return ++used <= max
    }
}

/**
 * 0.11.9 fix (پورت RouteCuts ویندوز 54d2e05): روشی که با داوری ROUTE قطع شد (LinkHealth.cutReconnect) تا COOLDOWN_SEC (۱۰ دقیقه) و روی
 * همان شبکهٔ فیزیکی در مسابقه اجرا نمی‌شود؛ شبکهٔ دیگر = بدون کنارگذاری (uplink نامعلوم در هر طرف = همان شبکه). همهٔ روش‌های مسابقه
 * کنار رفته = همه اجرا می‌شوند (کاربر هرگز بی‌اتصال نمی‌ماند)؛ مسابقهٔ تک‌روشی دست نمی‌خورد. منطق محض (زمان میلی‌ثانیه تزریق می‌شود).
 */
class RouteCuts {
    companion object {
        const val COOLDOWN_SEC = 600L
        val shared = RouteCuts()
        /** ساعت یکنواخت (نه ساعت دیواری). */
        fun now(): Long = android.os.SystemClock.elapsedRealtime()
        class Filtered<T>(val kept: List<T>, val skipped: List<String>, val allCut: Boolean)
        /** نامزدهای این مسابقه بدون روش‌های کنارگذاشته؛ فهرست تک‌روشی (یا خالی) دست نمی‌خورد. */
        fun <T> filter(all: List<T>, name: (T) -> String, cut: Set<String>?): Filtered<T> {
            if (all.size <= 1 || cut.isNullOrEmpty()) return Filtered(all.toList(), emptyList(), false)
            val keep = all.filter { name(it) !in cut }
            if (keep.size == all.size) return Filtered(keep, emptyList(), false)
            if (keep.isEmpty()) return Filtered(all.toList(), emptyList(), true)
            return Filtered(keep, all.filter { name(it) in cut }.map(name), false)
        }
    }
    private val cuts = HashMap<String, Pair<Long, String?>>()
    @Synchronized fun cut(name: String?, uplink: String?, now: Long) { if (!name.isNullOrEmpty()) cuts[name] = now to uplink }
    @Synchronized fun active(uplink: String?, now: Long): Set<String> {
        cuts.entries.removeAll { now - it.value.first >= COOLDOWN_SEC * 1000 }
        return cuts.filter { (_, v) -> v.second == null || uplink == null || v.second == uplink }.keys.toSet()
    }
    @Synchronized fun clear() = cuts.clear()
}
