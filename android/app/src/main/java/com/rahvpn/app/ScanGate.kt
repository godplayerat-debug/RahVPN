package com.rahvpn.app

import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

/**
 * 0.12.0 اندروید (پورت ScanGate.cs ویندوز، 0.12.0-throttle — لاگ میدانی ۲۰۲۶-۱۲-۲۱: با ۲۰ روش در خودکار اسکن‌های سنگین هم‌زمان خط را
 * شلوغ می‌کردند و masque-nat64-fi از ۱۳/۱۴ به ۱/۱۴ رسید): هر اسکنر سنگین یک مسابقه (BPB «bpb»، BPB روی NAT64 «bpb-nat64»، warpscout)
 * اول برنامه‌ریزی می‌شود، بعد پیش از سنجش نوبت می‌گیرد: حداکثر [CAP] = ۲ اسکن تازه هم‌زمان، به ترتیب حالت (Masque → اول warpscout؛
 * بقیه → BPB، warpscout، BPB NAT64 آخر)؛ اسکنی که فقط جایگزین تأخیری را تغذیه می‌کند بعد از اسکن‌های اصلی. حافظه هرگز نوبت نمی‌گیرد.
 * سوپاپ: هیچ انتظاری بیش از [MAX_WAIT_MS]؛ لغو نوبت را آزاد می‌کند. [quiet] جستجوی راهبرد ByeDPI/Outline را تا پایان اسکن‌ها (≤ ۸ ث) نگه می‌دارد.
 * منطق محض (بدون شبکه) — آزمون ScanGateTest.
 */
class ScanGate(cap: Int = CAP, private val maxWaitMs: Long = MAX_WAIT_MS) {
    companion object {
        const val CAP = 2
        const val MAX_WAIT_MS = 30_000L
        const val QUIET_MAX_MS = 8_000L
        const val BPB = "bpb"; const val BPB_NAT64 = "bpb-nat64"; const val WARPSCOUT = "warpscout"
        fun priority(scanner: String, mode: Mode): Int =
            if (mode == Mode.Masque) (if (scanner == WARPSCOUT) 0 else if (scanner == BPB) 1 else 2)
            else (if (scanner == BPB) 0 else if (scanner == WARPSCOUT) 1 else 2)
    }
    private enum class St { Planned, Waiting, Active, Done }
    private class Reg(val name: String, val prio: Int, val seq: Int, val afterPrimary: Boolean) {
        var state = St.Planned; val go = CountDownLatch(1); val started = CountDownLatch(1); var granted = false
    }
    private val cap = if (cap < 1) 1 else cap
    private val regs = ArrayList<Reg>()
    private var active = 0
    var peak = 0; private set
    private var quiet = CountDownLatch(0)
    val activeCount: Int get() = synchronized(this) { active }

    fun plan(name: String, priority: Int, afterPrimary: Boolean = false) = synchronized(this) {
        if (regs.any { it.name == name }) return
        regs.add(Reg(name, priority, regs.size, afterPrimary))
        if (quiet.count == 0L) quiet = CountDownLatch(1)
    }

    /** نوبت این اسکنر (مسدود تا اجازه یا سوپاپ)؛ close آن را آزاد می‌کند. اسکنر برنامه‌ریزی‌نشده = بی‌درنگ. stop = لغو. */
    fun enter(name: String, stop: () -> Boolean = { false }): AutoCloseable {
        val r: Reg
        synchronized(this) {
            r = regs.firstOrNull { it.name == name } ?: return AutoCloseable { }
            if (r.state == St.Active || r.state == St.Done) return AutoCloseable { }
            r.state = St.Waiting
            pump()
        }
        val end = System.currentTimeMillis() + maxWaitMs
        while (!r.go.await(50, TimeUnit.MILLISECONDS)) {
            if (stop()) { done(name); throw InterruptedException("cancelled") }
            if (System.currentTimeMillis() >= end) { synchronized(this) { if (r.state == St.Waiting) grant(r) }; break } // سوپاپ
        }
        if (!r.granted) { done(name); throw InterruptedException("cancelled") }
        var closed = false
        return AutoCloseable { synchronized(this) { if (closed) return@AutoCloseable; closed = true }; done(name) }
    }

    fun done(name: String) = synchronized(this) {
        val r = regs.firstOrNull { it.name == name } ?: return
        if (r.state == St.Done) return
        if (r.state == St.Active) active--
        r.state = St.Done
        r.go.countDown(); r.started.countDown()
        pump()
    }

    /** آیا نوبت این اسکنر شروع شد (یا تمام شد / برنامه‌ریزی نشده)؛ برای شروع شمارش سقف انتظار موتور از نوبت اسکن. */
    fun started(name: String): CountDownLatch = synchronized(this) { regs.firstOrNull { it.name == name }?.started ?: CountDownLatch(0) }
    fun isStarted(name: String) = started(name).count == 0L

    /** تا پایان همهٔ اسکن‌های برنامه‌ریزی‌شده (حداکثر maxMs) صبر. */
    fun quiet(maxMs: Long, stop: () -> Boolean = { false }) {
        val q = synchronized(this) { quiet }
        val end = System.currentTimeMillis() + maxMs
        while (!stop() && System.currentTimeMillis() < end && !q.await(50, TimeUnit.MILLISECONDS)) { }
    }

    private fun may(r: Reg): Boolean {
        if (active >= cap) return false
        if (r.afterPrimary && regs.any { !it.afterPrimary && it.state != St.Done }) return false
        return !regs.any { x -> x !== r && (x.state == St.Planned || x.state == St.Waiting) && (x.prio < r.prio || x.prio == r.prio && x.seq < r.seq && x.state == St.Waiting) }
    }
    private fun grant(r: Reg) { r.state = St.Active; r.granted = true; active++; if (active > peak) peak = active; r.go.countDown(); r.started.countDown() }
    private fun pump() {
        for (r in regs.filter { it.state == St.Waiting }.sortedWith(compareBy<Reg> { it.prio }.thenBy { it.seq })) if (may(r)) grant(r)
        if (regs.all { it.state == St.Done }) quiet.countDown()
    }
}

/** 0.12.0-throttle: نتیجهٔ هر کلید به محض معلوم شدن (قبلاً masque-nat64-fi ذخیره‌شده ۶ ثانیه منتظر اسکن de/uk می‌ماند). */
class ScanBoard<T : Any> {
    private class Slot<T> { val latch = CountDownLatch(1); @Volatile var v: T? = null }
    private val m = HashMap<String, Slot<T>>()
    @Volatile var closed = false; private set
    private fun slot(key: String): Slot<T> = synchronized(m) { m.getOrPut(key) { Slot<T>().also { if (closed) it.latch.countDown() } } }
    fun set(key: String, value: T) { val s = slot(key); synchronized(s) { if (s.latch.count > 0) { s.v = value; s.latch.countDown() } } }
    /** صبر تا maxMs برای نتیجهٔ کلید؛ null = نتیجه‌ای نبود. */
    fun await(key: String, maxMs: Long, stop: () -> Boolean = { false }): T? {
        val s = slot(key); val end = System.currentTimeMillis() + maxMs
        while (!stop() && System.currentTimeMillis() < end) if (s.latch.await(50, TimeUnit.MILLISECONDS)) break
        return s.v
    }
    fun isSet(key: String) = slot(key).latch.count == 0L
    fun close() = synchronized(m) { closed = true; m.values.forEach { it.latch.countDown() } }
}

/** 0.12.0-throttle: جایگزین تأخیری (WireGuard روی NAT64 برای MASQUE روی NAT64) از پایان انتظار اسکن روش‌های اصلی شمرده می‌شود (سقف‌دار). */
object FallbackClock {
    fun due(delaySec: Int, nowSec: Double, primaryScanDone: List<Double?>, capSec: Double): Boolean {
        var from = if (primaryScanDone.isEmpty()) 0.0 else if (primaryScanDone.all { it != null }) primaryScanDone.maxOf { it!! } else capSec
        if (from > capSec) from = capSec
        return nowSec >= from + delaySec
    }
}

/**
 * 0.12.0-scan-window (لاگ میدانی ۲۰۲۶-۱۲-۲۱، زمان اسکن ۱۰ ث: اسکن BPB و warpscout ۱۱ تا ۱۴ ثانیه، masque4 با ۱۱۷ ms بعد از انتخاب رسید):
 * هر اسکن تازه تا ۶۵٪ زمان انتخاب نشانی‌ها را به موتور می‌دهد (۱۰ ث → ثانیهٔ ۶٫۲). «بدون محدودیت» = بدون پنجره.
 */
object ScanWindow {
    const val SHARE = 0.65
    const val MIN_LEFT_MS = 3000
    fun deliverByMs(totalSec: Int): Int? = if (totalSec <= 0) null else ((totalSec * 1000 - RaceBudget.RESERVE_MS) * SHARE).toInt()
    fun leftMs(totalSec: Int, raceMs: Long): Int? { val d = deliverByMs(totalSec) ?: return null; return maxOf(MIN_LEFT_MS.toLong(), d - raceMs).toInt() }
}
