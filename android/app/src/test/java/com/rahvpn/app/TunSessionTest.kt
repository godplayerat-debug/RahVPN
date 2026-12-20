package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.util.Collections
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread

/**
 * 0.11.11 BIG BUG («قطع و وصل سریع اینترنت گوشی را تا Force close می‌کشد»): TunGate (یک نسل/TUN/hev/موتور در کل پروسه، کار اتصال
 * پشت یک قفل) و EngineDown (TUN برداشته، ترمیم بیرون از تونل، SOCKS، TUN، «متصل» فقط بعد از داده). هر آزمون REPRO بدون رفع شکست
 * می‌خورد (android/ci/dbgmutants.txt، بخش 0.11.11).
 */
class TunSessionTest {
    /** TUN جعلی: شمارش TUNهای هم‌زمان باز. */
    class FakeTun(private val live: AtomicInteger, private val peak: AtomicInteger) : AutoCloseable {
        @Volatile var closed = false
        init { val n = live.incrementAndGet(); peak.accumulateAndGet(n) { a, b -> maxOf(a, b) } }
        override fun close() { if (!closed) { closed = true; live.decrementAndGet() } }
    }
    class Eng(val id: Int) { @Volatile var disposed = false }

    private val live = AtomicInteger(); private val peak = AtomicInteger()
    private var pumpStops = 0
    private fun gate() = TunGate<FakeTun, Eng> { pumpStops++ }
    private fun open() = FakeTun(live, peak)

    @Test fun staleGenerationNeverOpensTun() {
        val g = gate()
        val (my, _) = g.begin()
        g.cancel()                                     // کاربر «قطع» زد پیش از ساختن TUN
        var opened = false
        assertNull(g.install(my, { opened = true; open() }, { true }))
        assertFalse("REPRO: a cancelled connect must not establish a TUN", opened)
        assertEquals(0, live.get()); assertFalse(g.hasTun)
        assertFalse("stale winner is not adopted", g.adopt(my, Eng(1)))
    }

    @Test fun oneTunAtATime() {
        val g = gate()
        val (my, _) = g.begin()
        val a = g.install(my, { open() }, { true })!!
        val b = g.install(my, { open() }, { true })!!
        assertTrue("REPRO: the previous TUN is closed before a new one", a.closed && !b.closed)
        assertEquals(1, live.get()); assertEquals(1, g.openTuns); assertEquals(1, peak.get())
    }

    @Test fun cancelClosesTunPumpAndHandsBackEngine() {
        val g = gate()
        val (my, _) = g.begin()
        val e = Eng(1); assertTrue(g.adopt(my, e))
        val t = g.install(my, { open() }, { true })!!
        assertTrue(g.pumpUp)
        val back = g.cancel()
        assertTrue("REPRO: stop closes the TUN", t.closed); assertEquals(0, g.openTuns)
        assertFalse("pump stopped", g.pumpUp); assertEquals(1, pumpStops)
        assertTrue("REPRO: stop hands the engine back to be killed", back === e)
        assertNull(g.activeEngine)
        assertFalse(g.current(my))
    }

    @Test fun beginClosesPreviousSession() {
        val g = gate()
        val (my, _) = g.begin(); val e = Eng(1); g.adopt(my, e)
        val t = g.install(my, { open() }, { true })!!
        val (my2, old) = g.begin()
        assertTrue("REPRO: a new connect closes the old TUN", t.closed)
        assertTrue(old === e); assertTrue(my2 != my)
    }

    @Test fun pumpFailureNeverLeavesTun() {
        val g = gate()
        val (my, _) = g.begin()
        var t: FakeTun? = null
        try { g.install(my, { open().also { t = it } }, { false }); throw AssertionError("must throw") } catch (_: IllegalStateException) { }
        assertTrue("REPRO: TUN without hev is closed at once", t!!.closed); assertEquals(0, g.openTuns); assertFalse(g.pumpUp)
        try { g.install(my, { open() }, { throw RuntimeException("hev") }); throw AssertionError("must throw") } catch (_: RuntimeException) { }
        assertEquals(0, live.get())
    }

    @Test fun dropTunKeepsGenerationAndEngine() {
        val g = gate()
        val (my, _) = g.begin(); val e = Eng(1); g.adopt(my, e)
        val t = g.install(my, { open() }, { true })!!
        assertTrue(g.dropTun(my))
        assertTrue(t.closed); assertFalse(g.pumpUp); assertTrue(g.current(my)); assertTrue(g.activeEngine === e)
        g.cancel(); assertFalse("stale generation cannot drop/raise", g.dropTun(my))
    }

    /**
     * REPRO (the field bug): two service instances / start paths toggled fast. Many «connect» workers (each: begin → race → adopt → TUN)
     * and «stop» calls from several threads; at no moment more than one TUN, and after the last stop no TUN and no engine left.
     */
    @Test fun rapidToggleLeavesNoTunAndNoEngine() {
        val g = gate()
        val engines = Collections.synchronizedList(ArrayList<Eng>())
        val rnd = java.util.Random(7)
        val workers = ArrayList<Thread>()
        fun dispose(e: Eng?) { e?.disposed = true }
        repeat(60) { i ->
            val (my, old) = g.begin(); dispose(old)
            val delay = rnd.nextInt(4).toLong()
            workers += thread {
                g.exclusive(my, 5000) {
                    Thread.sleep(delay)                          // race
                    val e = Eng(i); engines.add(e)
                    if (!g.adopt(my, e)) { dispose(e); return@exclusive }
                    try { g.install(my, { open() }, { true }) } catch (_: Exception) { }
                    while (g.current(my)) Thread.sleep(1)        // watchdog until stopped
                }
            }
            Thread.sleep(rnd.nextInt(3).toLong())
            if (rnd.nextBoolean()) thread { dispose(g.cancel()) }.join()   // stop from «another instance»
        }
        dispose(g.cancel())
        workers.forEach { it.join(10_000) }
        assertTrue("workers finished", workers.none { it.isAlive })
        assertEquals("REPRO: no TUN left after the last stop", 0, live.get())
        assertEquals(0, g.openTuns)
        assertTrue("REPRO: never two TUNs at once (peak ${peak.get()})", peak.get() <= 1)
        assertTrue("REPRO: no orphan engine", engines.all { it.disposed })
        assertFalse(g.busy)
    }

    @Test fun newConnectWaitsForOldTeardown() {
        val g = gate()
        val (my1, _) = g.begin()
        val started = CountDownLatch(1)
        val oldDone = java.util.concurrent.atomic.AtomicLong(); val newStart = java.util.concurrent.atomic.AtomicLong()
        val old = thread {
            g.exclusive(my1) {
                started.countDown()
                while (g.current(my1)) Thread.sleep(2)
                Thread.sleep(300)                                 // old teardown: engines still closing
                oldDone.set(System.nanoTime())
            }
        }
        assertTrue(started.await(2, TimeUnit.SECONDS))
        val (my2, _) = g.begin()
        val r = g.exclusive(my2) { newStart.set(System.nanoTime()); 1 }
        old.join()
        assertEquals(1, r)
        assertTrue("REPRO: the new connect starts only after the old work fully finished", newStart.get() >= oldDone.get() && oldDone.get() > 0)
    }

    @Test fun supersededConnectNeverRuns() {
        val g = gate()
        val (my1, _) = g.begin()
        val started = CountDownLatch(1); val release = CountDownLatch(1)
        val old = thread { g.exclusive(my1) { started.countDown(); release.await(3, TimeUnit.SECONDS) } }
        assertTrue(started.await(2, TimeUnit.SECONDS))
        val (my2, _) = g.begin()
        @Suppress("VARIABLE_WITH_REDUNDANT_INITIALIZER") var ran = false
        val waiter = thread { g.exclusive(my2) { ran = true } }
        Thread.sleep(150)
        g.begin()                                                 // user tapped again
        release.countDown(); old.join(); waiter.join(3000)
        assertFalse("a connect superseded while waiting does nothing", ran)
    }

    // ── EngineDown ────────────────────────────────────────────────────────────────────────────────────────────────
    class Ops(var socks: List<Boolean> = listOf(true), var tun: List<Boolean> = listOf(true), var net: Boolean = true,
              var cancelAt: String? = null) : EngineDown.Ops {
        val ev = ArrayList<String>(); private var si = 0; private var ti = 0; var cancelled = false
        val sleeps = ArrayList<Long>(); val attempts = ArrayList<Int>()
        private fun e(s: String) { ev += s; if (s == cancelAt) cancelled = true }
        override fun cancelled() = cancelled
        override fun dropTun() = e("drop")
        override fun waitNetwork(): Boolean { e("net"); return net }
        override fun sleep(ms: Long): Boolean { sleeps += ms; e("sleep"); return !cancelled }
        override fun restartEngine(attempt: Int): Boolean { attempts += attempt; e("restart"); return true }
        override fun socksOk(): Boolean { val r = socks[minOf(si++, socks.size - 1)]; e(if (r) "socks+" else "socks-"); return r }
        override fun rebuildTun(): Boolean { e("tun"); return true }
        override fun tunOk(): Boolean { val r = tun[minOf(ti++, tun.size - 1)]; e(if (r) "data+" else "data-"); return r }
        override fun connected() = e("connected")
    }
    private var clock = 0L

    @Test fun engineDownDropsTunFirstThenRebuildsAfterSocks() {
        val o = Ops()
        assertEquals(EngineDown.Result.Recovered, EngineDown.recover(o, RecoveryBudget()) { clock })
        assertEquals("REPRO: TUN removed at once, engine restarted outside, SOCKS checked, TUN rebuilt, data checked, then connected",
            listOf("drop", "net", "sleep", "restart", "socks+", "tun", "data+", "connected"), o.ev)
    }

    @Test fun noTunWithoutWorkingEngine() {
        val o = Ops(socks = listOf(false))
        assertEquals(EngineDown.Result.GaveUp, EngineDown.recover(o, RecoveryBudget()) { clock })
        assertFalse("REPRO: no TUN while the engine SOCKS passes no data", "tun" in o.ev)
        assertFalse("never «connected»", "connected" in o.ev)
        assertEquals("cap 3 recoveries", 3, o.ev.count { it == "restart" })
        assertEquals("backoff: first attempt immediate, then 1 s, 2 s", listOf(0L, 1000L, 2000L), o.sleeps)
        assertEquals("TUN dropped first", "drop", o.ev.first())
    }

    @Test fun tunWithoutDataIsRemovedAgain() {
        val o = Ops(tun = listOf(false, true))
        assertEquals(EngineDown.Result.Recovered, EngineDown.recover(o, RecoveryBudget()) { clock })
        val i = o.ev.indexOf("data-")
        assertEquals("REPRO: rebuilt TUN that passes no data is removed", "drop", o.ev[i + 1])
        assertEquals("connected only after in-tunnel data", "data+", o.ev[o.ev.indexOf("connected") - 1])
        assertEquals(1, o.ev.count { it == "connected" })
    }

    @Test fun recoveryCapThreePerFiveMinutes() {
        val b = RecoveryBudget()
        assertEquals(0L, b.next(0)); assertEquals(1000L, b.next(10_000)); assertEquals(2000L, b.next(20_000))
        assertNull("REPRO: 4th recovery within 5 min refused", b.next(60_000))
        assertNull(b.next(299_999))
        assertEquals("first slot free after 5 min", 2000L, b.next(300_000))
        assertEquals(4000L, RecoveryBudget.backoffMs(3)); assertEquals(8000L, RecoveryBudget.backoffMs(4)); assertEquals(8000L, RecoveryBudget.backoffMs(9))
        // the budget is shared: a second episode inside the window gets no more than the rest
        val s = RecoveryBudget(); s.next(0); s.next(1)
        val o = Ops(socks = listOf(false))
        EngineDown.recover(o, s) { 2 }
        assertEquals(1, o.ev.count { it == "restart" })
    }

    /** 0.11.11 (owner: fast recovery): no backoff before the first attempt, which reuses the last good endpoint; later ones rescan. */
    @Test fun firstRecoveryImmediateAndReusesLastEndpoint() {
        val o = Ops(socks = listOf(false, false, true))
        assertEquals(EngineDown.Result.Recovered, EngineDown.recover(o, RecoveryBudget()) { clock })
        assertEquals("REPRO: first attempt without backoff", 0L, o.sleeps.first())
        assertEquals("attempt numbers", listOf(0, 1, 2), o.attempts)
        assertEquals(0L, RecoveryBudget.backoffMs(0)); assertEquals(1000L, RecoveryBudget.backoffMs(1))
        val a = listOf("libaether.so", "--bind", "127.0.0.1:1", "--no-quick-reconnect", "--config", "x")
        assertEquals("REPRO: last good endpoint reused (quick reconnect)", listOf("libaether.so", "--bind", "127.0.0.1:1", "--quick-reconnect", "--config", "x"), EngineArgs.reuseLast(a))
        assertEquals(listOf("a", "--quick-reconnect"), EngineArgs.reuseLast(listOf("a", "--quick-reconnect")))
    }

    @Test fun fastRecoveryWired() {
        val s = src("src/main/java/com/rahvpn/app/RahVpnService.kt"); val e = src("src/main/java/com/rahvpn/app/Engines.kt")
        assertTrue("REPRO: engine exit watched (waitFor), not polled", e.contains("try { p.waitFor() } catch (_: InterruptedException) { return@thread }") && e.contains("try { onExit?.invoke(this) } catch (_: Throwable) { }"))
        assertTrue("REPRO: exit hook wired to the service", s.contains("init { Proc.onExit = { p -> watch?.invoke(p) } }") && s.contains("watch = { p -> if (my == gen && !w.engineAlive) fastDrop(w, my, p) }"))
        val fd = s.substring(s.indexOf("private fun fastDrop("), s.indexOf("private fun fastDrop(") + 700)
        assertTrue("REPRO: TUN closed on the exit thread, watchdog woken", fd.contains("if (gate.dropTun(my) && had) {") && fd.contains("wake.notifyAll()"))
        assertTrue("REPRO: first restart reuses the last endpoint", s.contains("w.restartEngine(reuseLast = attempt == 0)") && e.contains("val argv = if (reuseLast) this.argv?.let { EngineArgs.reuseLast(it) } else this.argv"))
        assertTrue("REPRO: tight SOCKS probes", s.contains("Trace.viaSocks(w.port, FAST_PROBE_MS) != null) return true; sleepWake(my, FAST_POLL_MS)") && s.contains("const val FAST_PROBE_MS = 2000; const val FAST_POLL_MS = 200L"))
        assertTrue("REPRO: fast in-tunnel check after recovery", s.contains("verifyTunnel(w, my, split, fast = true)") && s.contains("val httpMs = if (fast) FAST_PROBE_MS + 500 else 8000; val gapMs = if (fast) 150L else 1500L") && s.contains("Thread.sleep(gapMs)"))
        val t = src("ci/toggle.sh")
        assertTrue("emulator timing gates", t.contains("TEARDOWN_MAX_MS=1500") && t.contains("RECONNECT_MAX_MS=5000"))
    }

    @Test fun cancelStopsRecoveryWithoutTun() {
        val o = Ops(cancelAt = "restart")
        assertEquals(EngineDown.Result.Cancelled, EngineDown.recover(o, RecoveryBudget()) { clock })
        assertFalse("REPRO: a stop during recovery builds no TUN", "tun" in o.ev)
        val p = Ops(cancelAt = "tun")
        assertEquals(EngineDown.Result.Cancelled, EngineDown.recover(p, RecoveryBudget()) { clock })
        assertEquals("TUN raised during a stop is removed", "drop", p.ev.last())
    }

    @Test fun networkDownUsesNoBudget() {
        val b = RecoveryBudget()
        val o = Ops(net = false)
        EngineDown.recover(o, b) { clock }
        assertEquals(0, b.used(clock)); assertFalse("restart" in o.ev)
    }

    // ── wiring (service depends on Android; source text like WiringTest) ──
    private fun src(rel: String): String =
        listOf(File(rel), File("app/$rel"), File("android/app/$rel"), File("../$rel")).first { it.exists() }.readText()

    @Test fun serviceUsesOneProcessWideGate() {
        val s = src("src/main/java/com/rahvpn/app/RahVpnService.kt")
        val comp = s.indexOf("companion object {")
        assertTrue("REPRO: the gate lives in the companion (one per process, not per service instance)", comp > 0 && s.indexOf("val gate = TunGate<ParcelFileDescriptor, Candidate>") > comp)
        assertFalse("no per-instance TUN / generation", s.contains("private var tun: ParcelFileDescriptor") || s.contains("@Volatile private var gen = 0"))
        assertTrue("generation from the gate", s.contains("private val gen: Int get() = gate.gen"))
        assertTrue("REPRO: stop does not kill a queued connect", s.contains("stopSelfResult(startId); return START_NOT_STICKY"))
        assertTrue("REPRO: connect waits for the old work", s.contains("thread(name = \"connect\") {") && s.contains("gate.exclusive(my, onTimeout"))
        assertTrue("TUN only through the gate", s.contains("val fd = gate.install(my, open = {") && !s.contains("tun = fd"))
        assertTrue("winner adopted per generation", s.contains("if (!gate.adopt(my, w)) { w.dispose(); return }"))
        assertTrue("REPRO: destroy cancels any running connect", s.contains("override fun onDestroy() { if (gate.hasTun || gate.activeEngine != null || gate.busy) teardown("))
        assertTrue("teardown through the gate", s.contains("val (done, a) = gate.cancelIf(only)"))
        assertTrue("REPRO: a stop right after a tap on connect (service not started yet) is not dropped", s.contains("fun stop(c: Context) { if (State.status != State.S.Off || starting) send(c, ACTION_STOP) }") && s.contains("if (action != ACTION_STOP) starting = true") && s.contains("        starting = false\n        when (intent?.action) {"))
        val m = src("src/main/java/com/rahvpn/app/MainActivity.kt")
        assertTrue("REPRO: a fast second tap is a stop, never a second connect", m.contains("private fun toggle() { if (RahVpnService.idle()) connect() else RahVpnService.stop(this) }") && s.contains("fun idle(): Boolean = State.status == State.S.Off && !starting"))
    }

    @Test fun serviceEngineDownRule() {
        val s = src("src/main/java/com/rahvpn/app/RahVpnService.kt")
        val verify = s.indexOf("val first = verifyTunnel(w, my, split)"); val on = s.indexOf("State.set(State.S.On")
        assertTrue("REPRO: «Connected» only after the in-tunnel data check ($verify $on)", verify > 0 && on > verify)
        assertTrue("TUN up shows connecting", s.contains("State.set(State.S.Connecting, \"روش \${w.name} • تونل بالا • بررسی عبور داده…\""))
        assertEquals("REPRO: the engine restarts only inside EngineDown (never under a live TUN)", 1, Regex("w\\.restartEngine\\(").findAll(s).count())
        val ed = s.indexOf("private fun engineDown("); val rs = s.indexOf("w.restartEngine(")
        assertTrue(ed > 0 && rs > ed)
        assertTrue("dead engine → EngineDown", Regex("if \\(my == gen && !w\\.engineAlive\\) \\{[\\s\\S]{0,600}?engineDown\\(w, split, my, \"بسته شد\"\\)").containsMatchIn(s))
        assertTrue("stall (no data / restart) → EngineDown", s.contains("if (!stalled(\"داده رد نمی‌کند\")) return") && s.contains("if (!stalled(\"گیر کرد\")) return"))
        assertTrue("first verify failure → EngineDown", s.contains("when (engineDown(w, split, my, \"داده رد نکرد\"))"))
        assertTrue("shared budget 3/5 min", s.contains("EngineDown.recover(ops, recoveries)") && s.contains("if (!auto) recoveries.clear()"))
        assertTrue("drop through the gate", s.contains("if (!gate.dropTun(my) || !had) return"))
    }

    @Test fun emulatorToggleTestWired() {
        val y = src("../.github/workflows/android.yml")
        val t = src("ci/toggle.sh")
        assertTrue(y.contains("bash android/ci/toggle.sh"))
        assertTrue(t.contains("RAH_STATE") && t.contains("tun_ifaces") && t.contains("engines"))
    }
}
