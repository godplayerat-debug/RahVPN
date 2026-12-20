package com.rahvpn.app

import java.util.concurrent.TimeUnit
import java.util.concurrent.locks.ReentrantLock

/**
 * 0.11.11 fix (BIG BUG «قطع و وصل سریع اینترنت گوشی را می‌کشد تا Force close»): پشت‌سرهم «قطع / اتصال» دو نمونهٔ سرویس (یا دو مسیر
 * شروع) می‌ساخت؛ هر نمونه gen / tun / hev / موتور خودش را داشت، پس قطعِ نمونهٔ تازه TUN نمونهٔ قبلی را نمی‌بست و killStale موتورش
 * را می‌کشت: یک TUN بی‌موتور می‌ماند که همهٔ ترافیک گوشی را می‌بلعید. حالا یک دروازهٔ واحد در کل پروسه (منطق محض، بدون اندروید):
 *  • نسل (gen) مشترک: هر اتصال/قطع از هر نمونه نسل قبلی را لغو می‌کند؛
 *  • یک TUN و یک پمپ (hev + پراکسی جلویی) و یک موتور فعال؛ نصب TUN تازه اول قبلی را می‌بندد؛ TUN نسل کهنه اصلاً باز نمی‌شود؛
 *  • exclusive: کارِ هر اتصال (مسابقه، تونل، نگهبان) پشت یک قفل؛ اتصال تازه تا پایان کامل جمع‌کردن قبلی صبر می‌کند.
 * opened/closed فقط برای آزمون‌ها و لاگ (RAH_STATE).
 */
class TunGate<T : AutoCloseable, E : Any>(private val stopPump: () -> Unit = {}) {
    private val lock = Any()
    private val run = ReentrantLock()
    @Volatile var gen = 0; private set
    private var tun: T? = null
    @Volatile var pumpUp = false; private set
    private var engine: E? = null
    @Volatile var opened = 0; private set
    @Volatile var closed = 0; private set

    /** تعداد TUNهای باز (هرگز بیش از ۱). */
    val openTuns: Int get() = opened - closed
    val hasTun: Boolean get() = synchronized(lock) { tun != null }
    val activeEngine: E? get() = synchronized(lock) { engine }

    /** اتصال تازه: هر چه باز است بسته، نسل تازه. موتور قبلی برگردانده می‌شود تا بیرون از قفل بسته شود. */
    fun begin(): Pair<Int, E?> = synchronized(lock) { val e = closeLocked(); gen++; gen to e }

    /** قطع/لغو: نسل تازه (هر کار نسل قبلی لغو می‌شود)، TUN و پمپ بسته؛ موتور برای بستن برگردانده می‌شود. */
    fun cancel(): E? = synchronized(lock) { val e = closeLocked(); gen++; e }

    /** cancel فقط اگر نسل هنوز my است (null = بی‌شرط). first = انجام شد؟ */
    fun cancelIf(my: Int?): Pair<Boolean, E?> = synchronized(lock) { if (my != null && my != gen) false to null else true to cancel() }

    fun current(my: Int) = my == gen

    /** برندهٔ مسابقه برای همین نسل؛ false = نسل کهنه (فراخواننده موتور را خودش می‌بندد). */
    fun adopt(my: Int, e: E): Boolean = synchronized(lock) { if (my != gen) return false; engine = e; true }

    /**
     * TUN همین نسل: نسل کهنه → null و هیچ TUNی باز نمی‌شود. TUN قبلی (هر نسل/نمونه) اول بسته می‌شود. اگر پمپ بالا نیامد TUN همان
     * لحظه بسته و خطا پرتاب می‌شود (هرگز TUN بی‌پمپ).
     */
    fun install(my: Int, open: () -> T?, startPump: (T) -> Boolean): T? = synchronized(lock) {
        if (my != gen) return null
        dropLocked()
        val t = open() ?: return null
        tun = t; opened++
        val ok = try { startPump(t) } catch (e: Throwable) { dropLocked(); throw e }
        if (!ok) { dropLocked(); throw IllegalStateException("pump did not start") }
        pumpUp = true
        t
    }

    /** قانون «موتور از کار افتاد»: TUN و پمپ همان لحظه برداشته می‌شوند (اینترنت عادی گوشی)، نسل و موتور می‌مانند. */
    fun dropTun(my: Int): Boolean = synchronized(lock) { if (my != gen) return false; dropLocked(); true }

    private fun dropLocked() {
        if (pumpUp) { pumpUp = false; try { stopPump() } catch (_: Throwable) { } }
        val t = tun; tun = null
        if (t != null) { closed++; try { t.close() } catch (_: Throwable) { } }
    }

    private fun closeLocked(): E? { dropLocked(); val e = engine; engine = null; return e }

    /**
     * کار یک اتصال پشت قفل مشترک: تا کار نسل قبلی (که با begin/cancel لغو شده) کامل بیرون نرفته، شروع نمی‌شود. اگر در انتظار نسل
     * عوض شد (کاربر دوباره زد) کاری انجام نمی‌شود (null). maxWaitMs: سقف ایمنی برای کاری که گیر کرده است (بعد از آن onTimeout و اجرا).
     */
    fun <R> exclusive(my: Int, maxWaitMs: Long = 60_000, onTimeout: () -> Unit = {}, body: () -> R): R? {
        val end = System.currentTimeMillis() + maxWaitMs
        var locked = false
        while (my == gen && !locked) {
            locked = run.tryLock(100, TimeUnit.MILLISECONDS)
            if (!locked && System.currentTimeMillis() >= end) { onTimeout(); break }
        }
        if (my != gen) { if (locked) run.unlock(); return null }
        try { return body() } finally { if (locked) run.unlock() }
    }

    /** آیا کار اتصالی هنوز در جریان است (برای آزمون‌ها). */
    val busy: Boolean get() = run.isLocked
}

/**
 * 0.11.11: سقف ترمیم «موتور از کار افتاد» — حداکثر MAX ترمیم در WINDOW_MS (۳ در ۵ دقیقه)؛ اولی بی‌درنگ، بعد ۱، ۲، ۴ ثانیه (سقف ۸).
 * next(now) = تأخیر پیش از ترمیم بعدی، یا null اگر سقف پر است.
 */
class RecoveryBudget(private val max: Int = MAX, private val windowMs: Long = WINDOW_MS) {
    companion object {
        const val MAX = 3; const val WINDOW_MS = 300_000L; const val BASE_BACKOFF_MS = 1000L; const val MAX_BACKOFF_MS = 8000L
        /** 0.11.11 (owner: fast recovery): the first recovery has no backoff; then 1, 2, 4 s (cap 8). */
        fun backoffMs(i: Int): Long = if (i <= 0) 0L else minOf(MAX_BACKOFF_MS, BASE_BACKOFF_MS shl minOf(i - 1, 3))
    }
    private val times = ArrayDeque<Long>()
    @Synchronized fun next(now: Long): Long? {
        while (times.isNotEmpty() && now - times.first() >= windowMs) times.removeFirst()
        if (times.size >= max) return null
        val d = backoffMs(times.size); times.addLast(now); return d
    }
    @Synchronized fun clear() = times.clear()
    @Synchronized fun used(now: Long): Int { while (times.isNotEmpty() && now - times.first() >= windowMs) times.removeFirst(); return times.size }
}

/**
 * 0.11.11 قانون «موتور از کار افتاد / گیر کرد» (منطق محض؛ سرویس کارها را تزریق می‌کند):
 *  1) TUN همان لحظه برداشته می‌شود → اینترنت عادی گوشی کار می‌کند (هرگز TUN بدون موتور سالم);
 *  2) صبر برای شبکهٔ فیزیکی (بدون مصرف سهمیه)، سپس با فاصلهٔ رو به افزایش و سقف RecoveryBudget موتور بیرون از تونل دوباره اجرا می‌شود؛
 *  3) عبور داده از SOCKS خود موتور (بیرون از تونل) بررسی می‌شود؛ بدون آن TUN ساخته نمی‌شود؛
 *  4) TUN دوباره ساخته و عبور داده از داخل آن بررسی می‌شود؛ ناموفق → TUN دوباره برداشته می‌شود و تلاش بعدی؛
 *  5) فقط بعد از تأیید داخل تونل connected() («متصل»).
 */
object EngineDown {
    enum class Result { Recovered, GaveUp, Cancelled }
    interface Ops {
        fun cancelled(): Boolean
        fun dropTun()
        /** false = شبکه برنگشت/لغو شد. */
        fun waitNetwork(): Boolean
        /** false = لغو شد. */
        fun sleep(ms: Long): Boolean
        /** attempt = 0 for the first restart of this episode (reuse the last good endpoint). */
        fun restartEngine(attempt: Int): Boolean
        fun socksOk(): Boolean
        fun rebuildTun(): Boolean
        fun tunOk(): Boolean
        fun connected()
        fun log(s: String) {}
    }

    fun recover(o: Ops, budget: RecoveryBudget, now: () -> Long): Result {
        o.dropTun()
        var attempt = 0
        while (true) {
            if (o.cancelled()) return Result.Cancelled
            if (!o.waitNetwork()) return if (o.cancelled()) Result.Cancelled else Result.GaveUp
            val wait = budget.next(now()) ?: return Result.GaveUp
            if (!o.sleep(wait) || o.cancelled()) return Result.Cancelled
            if (!o.restartEngine(attempt++)) return if (o.cancelled()) Result.Cancelled else Result.GaveUp
            if (o.cancelled()) return Result.Cancelled
            if (!o.socksOk()) { o.log("engine SOCKS: no data (outside the tunnel) → TUN stays down"); continue }
            if (o.cancelled()) return Result.Cancelled
            if (!o.rebuildTun()) { o.dropTun(); continue }
            if (o.cancelled()) { o.dropTun(); return Result.Cancelled }
            if (o.tunOk()) { o.connected(); return Result.Recovered }
            o.log("TUN rebuilt but no data through it → TUN removed again")
            o.dropTun()
        }
    }
}

/** 0.11.11 (fast recovery): aether argv for «reuse the last good endpoint first» (pure, tested in TunSessionTest). */
object EngineArgs {
    fun reuseLast(a: List<String>): List<String> = a.map { if (it == "--no-quick-reconnect") "--quick-reconnect" else it }
}
