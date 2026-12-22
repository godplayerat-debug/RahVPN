package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.util.Collections
import java.util.concurrent.atomic.AtomicInteger

/**
 * 0.12.0 اندروید (پورت EngineRecovery.cs ویندوز، «هرگز TUN بدون موتور سالم»): TUN همیشه اول پایین، سقف ۳ در ۵ دقیقه با انتظار در
 * پنجرهٔ آرام، تلاش‌های موتور با فاصله، داده از SOCKS پیش از TUN، TUN بی‌داده = دوباره پایین، restartArgs و firstTrue؛ و
 * LinkHealth sentAt (پورت «fast stall detection» ویندوز): قطعی از لحظهٔ فرستادن آزمون، ولی یک شکست آرام هرگز گیر نیست.
 */
class EngineRecoveryTest {
    private class Rig(socks: (Int) -> Boolean = { true }, tun: Boolean = true) {
        val ev = Collections.synchronizedList(ArrayList<String>())
        var restarts = 0
        val r = EngineRecovery().apply {
            socksWaitMs = 400; socksProbeMs = 150
            stopTun = { ev.add("tun-down") }
            restartEngine = { a -> restarts++; ev.add("engine-$a") }
            verifySocks = { _ -> val ok = socks(restarts); if (ok) ev.add("socks-ok"); ok }
            startTun = { ev.add("tun-up") }
            verifyTun = { ev.add("tun-check"); tun }
            delay = { ms -> ev.add("wait-$ms") }
        }
    }

    @Test(timeout = 20_000) fun recoveredTunDownFirst() {
        val g = Rig()
        assertEquals(EngineRecovery.Outcome.Recovered, g.r.run(RecoveryBudget(), 0.0))
        assertEquals("TUN down first, engine outside the tunnel, data through its SOCKS, only then TUN", listOf("tun-down", "engine-0", "socks-ok", "tun-up", "tun-check"), g.ev.toList())
        assertFalse(g.r.tunDown)
    }

    @Test(timeout = 20_000) fun engineDownKeepsTunDown() {
        val g = Rig(socks = { false })
        assertEquals(EngineRecovery.Outcome.EngineDown, g.r.run(RecoveryBudget(), 0.0))
        assertEquals("2 tries with a 1 s back-off, never TUN up", listOf("tun-down", "engine-0", "wait-1000", "engine-1"), g.ev.toList())
        assertTrue(g.r.tunDown); assertEquals(EngineRecovery.ENGINE_TRIES, g.restarts)
        // second try works (fresh scan) → recovered
        val g2 = Rig(socks = { n -> n >= 2 })
        assertEquals(EngineRecovery.Outcome.Recovered, g2.r.run(RecoveryBudget(), 0.0))
        assertEquals(listOf("tun-down", "engine-0", "wait-1000", "engine-1", "socks-ok", "tun-up", "tun-check"), g2.ev.toList())
        // a restart that throws counts as a try
        val g3 = Rig(); var first = true
        g3.r.restartEngine = { a -> g3.ev.add("engine-$a"); if (first) { first = false; throw Exception("busy") } }
        assertEquals(EngineRecovery.Outcome.Recovered, g3.r.run(RecoveryBudget(), 0.0))
        assertEquals(listOf("tun-down", "engine-0", "wait-1000", "engine-1", "socks-ok", "tun-up", "tun-check"), g3.ev.toList())
    }

    @Test(timeout = 20_000) fun tunWithoutDataGoesDownAgain() {
        val g = Rig(tun = false)
        assertEquals(EngineRecovery.Outcome.TunDown, g.r.run(RecoveryBudget(), 0.0))
        assertEquals(listOf("tun-down", "engine-0", "socks-ok", "tun-up", "tun-check", "tun-down"), g.ev.toList())
        assertTrue(g.r.tunDown)
        val g2 = Rig(); g2.r.startTun = { throw Exception("no vpn") }
        assertEquals("TUN that cannot come up = down", EngineRecovery.Outcome.TunDown, g2.r.run(RecoveryBudget(), 0.0))
        assertEquals("tun-down", g2.ev.last())
    }

    @Test(timeout = 20_000) fun capQuietGiveUpCancel() {
        val b = RecoveryBudget()
        for (i in 0 until 3) assertEquals(EngineRecovery.Outcome.Recovered, Rig().r.run(b, 100.0 + i * 100))
        val g = Rig()
        assertEquals("4th within 5 min", EngineRecovery.Outcome.CapReached, g.r.run(b, 350.0))
        assertEquals("TUN still goes down at the cap", listOf("tun-down"), g.ev.toList())
        assertEquals("the window rolls", EngineRecovery.Outcome.Recovered, Rig().r.run(b, 401.0))
        // budget: waits 0, 0, 3000 only inside 60 s of the last recovery
        val q = RecoveryBudget()
        assertEquals(listOf(0L, 0L, 3000L), listOf(q.tryTake(0.0), q.tryTake(10.0), q.tryTake(20.0)))
        assertNull(q.tryTake(30.0)); assertEquals(3, q.count(30.0)); assertEquals(0, q.count(320.0))
        val q2 = RecoveryBudget(); q2.tryTake(0.0); q2.tryTake(100.0)
        assertEquals("quiet gap passed → no wait", 0L, q2.tryTake(200.0))
        val g2 = Rig(); val qb = RecoveryBudget(); qb.tryTake(0.0); qb.tryTake(1.0)
        g2.r.run(qb, 2.0)
        assertEquals("3rd recovery inside the quiet window waits 3 s", listOf("tun-down", "wait-3000", "engine-0"), g2.ev.take(3))
        // giveUp (E301 ROUTE): no engine wait
        val g3 = Rig(); g3.r.giveUp = { true }
        assertEquals(EngineRecovery.Outcome.EngineDown, g3.r.run(RecoveryBudget(), 0.0)); assertEquals(listOf("tun-down"), g3.ev.toList())
        val g4 = Rig(); g4.r.cancelled = { true }
        assertEquals(EngineRecovery.Outcome.EngineDown, g4.r.run(RecoveryBudget(), 0.0)); assertEquals(listOf("tun-down"), g4.ev.toList())
    }

    @Test fun restartArgs() {
        assertEquals("attempt 0 reuses the last endpoint", listOf("--wg", "--quick-reconnect"), EngineRecovery.restartArgs(listOf("--wg", "--no-quick-reconnect"), 0))
        assertEquals(listOf("--wg", "--quick-reconnect"), EngineRecovery.restartArgs(listOf("--wg", "--quick-reconnect"), 0))
        assertEquals("later attempts scan afresh", listOf("--wg", "--no-quick-reconnect"), EngineRecovery.restartArgs(listOf("--wg", "--quick-reconnect"), 1))
        assertEquals(listOf("--wg", "--no-quick-reconnect"), EngineRecovery.restartArgs(listOf("--wg", "--no-quick-reconnect"), 2))
        assertEquals(listOf("--wg"), EngineRecovery.restartArgs(listOf("--wg"), 1))
        assertEquals(listOf(2, 3), listOf(EngineRecovery.ENGINE_TRIES, RecoveryBudget.MAX)); assertEquals(300.0, RecoveryBudget.WINDOW_SEC, 0.0)
    }

    @Test(timeout = 20_000) fun firstTrueOverlapping() {
        val n = AtomicInteger()
        assertTrue("true on the 3rd probe", EngineRecovery.firstTrue({ _ -> n.incrementAndGet() >= 3 }, 20, 500, 3000, 3))
        val t0 = System.currentTimeMillis()
        assertFalse(EngineRecovery.firstTrue({ _ -> false }, 20, 100, 400, 3))
        assertTrue("ends after its cap", System.currentTimeMillis() - t0 in 350..3000)
        // a probe that never answers is cut at probeMs; overlapping probes, at most maxInFlight at once
        val live = AtomicInteger(); val peak = AtomicInteger(); val calls = AtomicInteger()
        val t1 = System.currentTimeMillis()
        val ok = EngineRecovery.firstTrue({ _ -> val c = calls.incrementAndGet(); val l = live.incrementAndGet(); peak.accumulateAndGet(l) { a, b -> maxOf(a, b) }
            try { if (c < 4) { Thread.sleep(5000); false } else true } finally { live.decrementAndGet() } }, 50, 300, 5000, 2)
        assertTrue("a hung probe does not block the next", ok && System.currentTimeMillis() - t1 < 4000)
        assertTrue("later probes ran while the first hung", calls.get() >= 4)
        assertFalse("exception = false", EngineRecovery.firstTrue({ _ -> throw RuntimeException("x") }, 20, 100, 300, 3))
        val t2 = System.currentTimeMillis()
        assertFalse("stop", EngineRecovery.firstTrue({ _ -> Thread.sleep(50); false }, 20, 100, 10_000, 3) { System.currentTimeMillis() - t2 > 200 })
        assertTrue(System.currentTimeMillis() - t2 < 3000)
    }

    // ── LinkHealth sentAt ──
    @Test fun linkHealthSentAt() {
        fun seq(withSentAt: Boolean): List<LinkHealth.Act> {
            val lh = LinkHealth()
            // each failed probe was sent 3 s before its timeout
            return listOf(10_000L, 11_500L, 13_100L).map { now -> lh.probe(false, now, true, if (withSentAt) now - 3000 else null) }
        }
        assertEquals("stall counted from when the first failed probe was sent (7.0 s) → engine restart at 13.1 s",
            listOf(LinkHealth.Act.None, LinkHealth.Act.ShowNoData, LinkHealth.Act.RestartEngine), seq(true))
        assertEquals("without sentAt the same stall is found a whole timeout later",
            listOf(LinkHealth.Act.None, LinkHealth.Act.ShowNoData, LinkHealth.Act.None), seq(false))
        // one quiet failure is never a stall, however old its probe
        val lh = LinkHealth()
        assertEquals(LinkHealth.Act.None, lh.probe(false, 60_000, true, 1_000))
        assertFalse(lh.isNoData)
        // sentAt in the future is ignored
        val f = LinkHealth(); f.probe(false, 10_000, true, 99_000); f.probe(false, 11_500, true, 99_000)
        assertEquals(LinkHealth.Act.None, f.probe(false, 13_100, true, 99_000))
        assertEquals("counted from now instead", LinkHealth.Act.RestartEngine, f.probe(false, 16_100, true, 99_000))
        // wired: the watchdog passes the probe's send time
        val rel = "src/main/java/com/rahvpn/app/RahVpnService.kt"
        val s = listOf(File(rel), File("app/$rel"), File("android/app/$rel")).first { it.exists() }.readText()
        assertTrue(Regex("val sentAt = System\\.currentTimeMillis\\(\\)[^\\n]*\\n\\s*val okData = ").containsMatchIn(s) && s.contains("lh.probe(okData, System.currentTimeMillis(), netUp, sentAt)"))
    }

    @Test fun serviceRecoveryWiring() {
        val rel = "src/main/java/com/rahvpn/app/RahVpnService.kt"
        val s = listOf(File(rel), File("app/$rel"), File("android/app/$rel")).first { it.exists() }.readText()
        assertTrue("stopTun = bringTunDown", s.contains("r.stopTun = { bringTunDown()"))
        assertTrue("engine re-run", s.contains("w.restartEngine(attempt)"))
        assertTrue("data through the engine's own SOCKS", s.contains("r.verifySocks = { ms -> Trace.viaSocks(w.port, ms.toInt()) != null }"))
        assertTrue("TUN back only after", s.contains("bringTunUp(w, split) }; State.socksPort = w.port"))
        assertTrue("E301 ROUTE gives up", s.contains("r.giveUp = { routeVerdict == my }"))
        assertTrue("per-connection budget", s.contains("r.run(recBudget,") && s.contains("recBudget = RecoveryBudget()"))
        assertTrue("engine death recovers", Regex("!w\\.engineAlive\\)[\\s\\S]{0,500}?if \\(recoverEngine\\(w, my, split\\)\\)").containsMatchIn(s))
    }
}
