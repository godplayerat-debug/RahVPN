package com.rahvpn.app

import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

/**
 * 0.12.0 اندروید (پورت EngineRecovery.cs ویندوز، قاعدهٔ پایداری درخواست کاربر ۲۰۲۶-۱۲-۲۰): «هرگز TUN بدون موتور سالم».
 * قبلاً در اندروید وقتی موتور روش بسته می‌شد (E303) یا گیر می‌کرد (E301 → LinkHealth RestartEngine)، موتور دوباره اجرا می‌شد در حالی که
 * TUN و hev بالا می‌ماندند؛ در تمام مدت اجرای دوباره (Psiphon ده‌ها ثانیه، یا برای همیشه اگر موتور برنمی‌گشت) همهٔ برنامه‌های گوشی داده را
 * به تونل مرده می‌فرستادند. حالا به این ترتیب:
 *   ۱) TUN همان لحظه پایین می‌آید (اینترنت معمولی گوشی کار می‌کند)،
 *   ۲) موتور بیرون از تونل دوباره اجرا می‌شود (ENGINE_TRIES بار، با فاصلهٔ BACKOFF_MS)،
 *   ۳) داده باید از SOCKS خود موتور رد شود (تا socksWaitMs برای هر تلاش، آزمون‌های هم‌پوشان)؛ نشد → TUN پایین می‌ماند،
 *   ۴) فقط بعد TUN برمی‌گردد و داده باید از آن رد شود؛ نشد → TUN دوباره پایین.
 * حداکثر [RecoveryBudget.MAX] ترمیم در هر [RecoveryBudget.WINDOW_SEC] ثانیه. منطق ترتیب محض (گام‌ها تزریق می‌شوند) — آزمون EngineRecoveryTest.
 */
class EngineRecovery {
    enum class Outcome { Recovered, EngineDown, TunDown, CapReached }
    companion object {
        const val ENGINE_TRIES = 2; const val SOCKS_POLL_MS = 400L; const val SOCKS_IN_FLIGHT = 3; const val SOCKS_PROBE_MIN_MS = 3000L
        val BACKOFF_MS = longArrayOf(1000, 3000)

        /** آرگومان‌های تلاش attempt: تلاش ۰ نشانی آخر را دوباره به کار می‌برد (--quick-reconnect)، بعدی‌ها از نو اسکن (--no-quick-reconnect). */
        fun restartArgs(args: List<String>, attempt: Int): List<String> = when {
            attempt <= 0 -> args.map { if (it == "--no-quick-reconnect") "--quick-reconnect" else it }
            "--no-quick-reconnect" in args -> args
            else -> args.map { if (it == "--quick-reconnect") "--no-quick-reconnect" else it }
        }

        /**
         * آزمون هم‌پوشان: probe همان لحظه، بعد هر staggerMs یکی دیگر (حداکثر maxInFlight هم‌زمان)، هر کدام سر probeMs بریده می‌شود حتی اگر
         * گوش ندهد؛ true با اولین موفقیت، false وقتی capMs تمام شد و هیچ موفق نبود (یا stop). استثنا = false.
         */
        fun firstTrue(probe: (Long) -> Boolean, staggerMs: Long, probeMs: Long, capMs: Long, maxInFlight: Int, stop: () -> Boolean = { false }): Boolean {
            val t0 = System.currentTimeMillis(); val q = LinkedBlockingQueue<Boolean>()
            var running = 0; var nextAt = t0
            while (true) {
                if (stop()) return false
                val now = System.currentTimeMillis(); val open = now - t0 < capMs
                if (open && running < maxInFlight && now >= nextAt) {
                    running++; nextAt = now + staggerMs
                    thread(isDaemon = true, name = "recover-probe") {
                        val r = LinkedBlockingQueue<Boolean>()
                        thread(isDaemon = true) { r.put(try { probe(probeMs) } catch (_: Throwable) { false }) }
                        q.put(r.poll(probeMs, TimeUnit.MILLISECONDS) ?: false)
                    }
                }
                if (!open && running == 0) return false
                val wait = if (open) maxOf(1, minOf(50, nextAt - System.currentTimeMillis())) else 50
                val v = q.poll(wait, TimeUnit.MILLISECONDS) ?: continue
                running--
                if (v) return true
            }
        }
    }

    var socksProbeMs = SOCKS_PROBE_MIN_MS
    var socksWaitMs = 15_000L
    /** TUN (و hev) پایین؛ موتور می‌ماند. */
    var stopTun: () -> Unit = {}
    /** موتور روش دوباره (بیرون از تونل)؛ آرگومان = شمارهٔ تلاش (۰ = نشانی آخر). */
    var restartEngine: (Int) -> Unit = {}
    /** یک درخواست سرتاسری از داخل SOCKS موتور (بدون TUN)؛ ورودی = مهلت ms. */
    var verifySocks: (Long) -> Boolean = { false }
    /** TUN دوباره برای همان موتور (خطا = استثنا). */
    var startTun: () -> Unit = {}
    /** ترافیک سیستم از داخل TUN. */
    var verifyTun: () -> Boolean = { false }
    var log: (String) -> Unit = {}
    /** true = دیگر منتظر موتور نمان (عیب‌یابی E301 گفت مسیر خارج قطع است؛ ترمیم = مسابقهٔ تازه). */
    var giveUp: () -> Boolean = { false }
    var delay: (Long) -> Unit = { Thread.sleep(it) }
    var cancelled: () -> Boolean = { false }
    @Volatile var tunDown = false; private set

    fun run(budget: RecoveryBudget, nowSec: Double): Outcome {
        // ۱) TUN اول پایین می‌آید، همیشه — پیش از هر انتظار و پیش از تصمیم سقف
        stopTun(); tunDown = true
        log("TUN همان لحظه پایین آمد: تا اجرای دوبارهٔ موتور اینترنت معمولی گوشی کار می‌کند")
        val wait = budget.tryTake(nowSec)
        if (wait == null) { log("سقف ترمیم (${RecoveryBudget.MAX} بار در ${(RecoveryBudget.WINDOW_SEC / 60).toInt()} دقیقه) پر شد: TUN پایین می‌ماند"); return Outcome.CapReached }
        if (wait > 0) { log("انتظار ${wait / 1000.0} ثانیه پیش از اجرای دوباره"); delay(wait) }
        // ۲) + ۳) موتور بیرون از تونل تا وقتی داده از SOCKS خودش رد شود
        var socks = false
        var i = 0
        while (i < ENGINE_TRIES && !socks && !giveUp()) {
            if (cancelled()) return Outcome.EngineDown
            if (i > 0) delay(BACKOFF_MS[minOf(i - 1, BACKOFF_MS.size - 1)])
            try { restartEngine(i) } catch (e: Exception) { log("اجرای دوبارهٔ موتور: ${e.message}"); i++; continue }
            val t0 = System.currentTimeMillis()
            socks = firstTrue(verifySocks, SOCKS_POLL_MS, socksProbeMs, socksWaitMs, SOCKS_IN_FLIGHT) { giveUp() || cancelled() }
            log(if (socks) "داده از SOCKS موتور اجراشده رد شد (${"%.1f".format(java.util.Locale.US, (System.currentTimeMillis() - t0) / 1000.0)} ثانیه)"
                else "در ${socksWaitMs / 1000} ثانیه داده از SOCKS موتور رد نشد (تلاش ${i + 1} از $ENGINE_TRIES)")
            i++
        }
        if (!socks) return Outcome.EngineDown
        // ۴) فقط حالا TUN برمی‌گردد و باید داده رد کند
        if (cancelled()) return Outcome.EngineDown
        var tun = false
        try { startTun(); tunDown = false; tun = verifyTun() } catch (e: Exception) { log("بالا آوردن TUN: ${e.message}") }
        if (tun) return Outcome.Recovered
        stopTun(); tunDown = true
        log("بعد از اجرای دوباره داده از TUN رد نشد: TUN دوباره پایین آمد (اینترنت معمولی)")
        return Outcome.TunDown
    }
}

/** سقف ترمیم موتور (بسته شدن یا گیر کردن): MAX در هر WINDOW_SEC ثانیهٔ غلتان، انتظار رو به رشد فقط در QUIET_SEC پس از ترمیم قبلی. */
class RecoveryBudget {
    companion object {
        const val MAX = 3; const val WINDOW_SEC = 300.0; const val QUIET_SEC = 60.0
        val WAIT_MS = longArrayOf(0, 0, 3000)
    }
    private val taken = ArrayDeque<Double>(); private var last: Double? = null
    fun count(now: Double): Int { while (taken.isNotEmpty() && now - taken.first() >= WINDOW_SEC) taken.removeFirst(); return taken.size }
    /** انتظار پیش از این ترمیم (ms)، یا null = سقف پر است. */
    fun tryTake(now: Double): Long? {
        val n = count(now)
        if (n >= MAX) return null
        val l = last
        val w = if (l != null && now - l < QUIET_SEC) WAIT_MS[minOf(n, WAIT_MS.size - 1)] else 0L
        taken.addLast(now); last = now
        return w
    }
}
