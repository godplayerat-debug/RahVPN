package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Collections
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

/**
 * 0.12.0 اندروید (پورت ScanGate.cs ویندوز، 0.12.0-throttle و 0.12.0-scan-window): حداکثر ۲ اسکن تازه هم‌زمان، ترتیب هر حالت، اسکن
 * «بعد از اصلی‌ها»، سوپاپ انتظار، لغو، quiet، ScanBoard، FallbackClock و ScanWindow (۶۵٪).
 */
class ScanGateTest {
    private fun enterAsync(g: ScanGate, name: String, order: MutableList<String>, stop: () -> Boolean = { false }): Pair<Thread, CountDownLatch> {
        val release = CountDownLatch(1)
        return thread(isDaemon = true) {
            try { val s = g.enter(name, stop); order.add(name); release.await(10, TimeUnit.SECONDS); s.close() } catch (_: InterruptedException) { order.add("$name:cancelled") }
        } to release
    }
    private fun waitFor(c: () -> Boolean) { val end = System.currentTimeMillis() + 5000; while (!c() && System.currentTimeMillis() < end) Thread.sleep(10) }

    @Test fun priorityPerMode() {
        assertEquals(2, ScanGate.CAP); assertEquals(30_000L, ScanGate.MAX_WAIT_MS); assertEquals(8_000L, ScanGate.QUIET_MAX_MS)
        assertEquals("Masque: warpscout first", listOf(0, 1, 2), listOf(ScanGate.WARPSCOUT, ScanGate.BPB, ScanGate.BPB_NAT64).map { ScanGate.priority(it, Mode.Masque) })
        for (m in listOf(Mode.Auto, Mode.WireGuard, Mode.Hybrid)) assertEquals("$m: BPB, warpscout, BPB NAT64 last", listOf(0, 1, 2), listOf(ScanGate.BPB, ScanGate.WARPSCOUT, ScanGate.BPB_NAT64).map { ScanGate.priority(it, m) })
    }

    @Test(timeout = 20_000) fun capTwoInPriorityOrder() {
        val g = ScanGate()
        g.plan("c", 2); g.plan("a", 0); g.plan("b", 1)
        val order = Collections.synchronizedList(ArrayList<String>())
        // the lowest priority asks first: it still waits for a and b (planned, higher priority)
        val (tc, rc) = enterAsync(g, "c", order); Thread.sleep(200)
        assertTrue("c waits while higher-priority scanners are only planned", order.isEmpty())
        val (ta, ra) = enterAsync(g, "a", order); val (tb, rb) = enterAsync(g, "b", order)
        waitFor { order.size >= 2 }; Thread.sleep(200)
        assertEquals("a and b run, c waits (cap 2)", setOf("a", "b"), order.toSet()); assertEquals(2, g.activeCount)
        ra.countDown(); waitFor { order.size >= 3 }
        assertEquals("c runs once a slot is free", "c", order[2]); assertEquals(2, g.peak)
        rb.countDown(); rc.countDown(); listOf(ta, tb, tc).forEach { it.join(5000) }
        assertEquals(0, g.activeCount)
    }

    @Test(timeout = 20_000) fun capOneSerialises() {
        val g = ScanGate(cap = 1)
        g.plan("a", 0); g.plan("b", 1)
        val order = Collections.synchronizedList(ArrayList<String>())
        val (ta, ra) = enterAsync(g, "a", order); val (tb, rb) = enterAsync(g, "b", order)
        waitFor { order.isNotEmpty() }; Thread.sleep(200)
        assertEquals(listOf("a"), order.toList())
        ra.countDown(); waitFor { order.size == 2 }; rb.countDown(); ta.join(); tb.join()
        assertEquals(1, g.peak)
        assertEquals("cap < 1 → 1", 1, ScanGate(cap = 0).let { z -> z.plan("x", 0); z.plan("y", 0); val s = z.enter("x"); val t = thread { z.enter("y").close() }; Thread.sleep(150); val p = z.peak; s.close(); t.join(); p })
    }

    @Test(timeout = 20_000) fun afterPrimaryValveCancelQuiet() {
        // afterPrimary: only after every primary scanner is done
        val g = ScanGate()
        g.plan("fallback", 2, afterPrimary = true); g.plan("p", 0)   // fallback = lowest priority (BPB NAT64), as in Windows
        val order = Collections.synchronizedList(ArrayList<String>())
        val (tp, rp) = enterAsync(g, "p", order); waitFor { order.isNotEmpty() }
        val (tf, rf) = enterAsync(g, "fallback", order); Thread.sleep(250)
        assertEquals("a free slot, but the fallback waits for the primary scan to finish", listOf("p"), order.toList())
        rp.countDown(); waitFor { order.size == 2 }; assertEquals("fallback", order[1]); rf.countDown(); tf.join(); tp.join()

        // safety valve: no wait beyond maxWaitMs
        val v = ScanGate(cap = 1, maxWaitMs = 300)
        v.plan("a", 0); v.plan("b", 1)
        val sa = v.enter("a"); val t0 = System.currentTimeMillis()
        val sb = v.enter("b")
        assertTrue("valve opened after ~300 ms", System.currentTimeMillis() - t0 in 250..3000); assertEquals(2, v.activeCount)
        sa.close(); sb.close(); sb.close()
        assertEquals("double close releases once", 0, v.activeCount)

        // cancel: stop → InterruptedException, slot released
        val c = ScanGate(cap = 1)
        c.plan("a", 0); c.plan("b", 1)
        val s = c.enter("a"); var stop = false
        val o2 = Collections.synchronizedList(ArrayList<String>())
        val (tb, _) = enterAsync(c, "b", o2) { stop }
        Thread.sleep(150); stop = true; tb.join(3000)
        assertEquals(listOf("b:cancelled"), o2.toList()); assertTrue(c.isStarted("b"))
        s.close()

        // unplanned = at once; quiet waits for every planned scanner
        val q = ScanGate()
        q.enter("nobody").close()
        q.quiet(50)   // nothing planned → returns
        q.plan("a", 0)
        assertFalse(q.isStarted("a")); assertTrue("unplanned counts as started", q.isStarted("zzz"))
        val qt0 = System.currentTimeMillis(); q.quiet(300)
        assertTrue("quiet waits up to its cap while a scan is planned", System.currentTimeMillis() - qt0 >= 250)
        thread { Thread.sleep(200); q.done("a") }
        val qt1 = System.currentTimeMillis(); q.quiet(5000)
        assertTrue("quiet returns when the scans are done", System.currentTimeMillis() - qt1 < 3000)
        val qt2 = System.currentTimeMillis(); q.plan("b", 0); var st = false; thread { Thread.sleep(100); st = true }; q.quiet(5000) { st }
        assertTrue("quiet stops on cancel", System.currentTimeMillis() - qt2 < 3000)
    }

    @Test(timeout = 10_000) fun board() {
        val b = ScanBoard<String>()
        assertFalse(b.isSet("k"))
        thread { Thread.sleep(100); b.set("k", "v1"); b.set("k", "v2") }
        assertEquals("first value wins, as soon as it is known", "v1", b.await("k", 3000))
        assertEquals("v1", b.await("k", 0))
        val t0 = System.currentTimeMillis(); assertNull(b.await("none", 200)); assertTrue(System.currentTimeMillis() - t0 >= 150)
        var stop = false; thread { Thread.sleep(100); stop = true }
        val t1 = System.currentTimeMillis(); assertNull(b.await("none2", 5000) { stop }); assertTrue(System.currentTimeMillis() - t1 < 3000)
        thread { Thread.sleep(100); b.close() }
        val t2 = System.currentTimeMillis(); assertNull("close wakes every waiter", b.await("none3", 5000)); assertTrue(System.currentTimeMillis() - t2 < 3000)
        assertTrue(b.closed && b.isSet("after-close"))
    }

    @Test fun fallbackClockAndWindow() {
        assertTrue(FallbackClock.due(5, 5.0, emptyList(), 20.0)); assertFalse(FallbackClock.due(5, 4.9, emptyList(), 20.0))
        assertFalse("counted from the last primary scan's end", FallbackClock.due(5, 12.0, listOf(3.0, 8.0), 20.0)); assertTrue(FallbackClock.due(5, 13.0, listOf(3.0, 8.0), 20.0))
        assertFalse("a primary still scanning → from the cap", FallbackClock.due(5, 24.0, listOf(3.0, null), 20.0)); assertTrue(FallbackClock.due(5, 25.0, listOf(3.0, null), 20.0))
        assertTrue("capped", FallbackClock.due(5, 25.0, listOf(40.0), 20.0))
        assertEquals(0.65, ScanWindow.SHARE, 0.0)
        assertEquals("10 s → second 6.2", 6175, ScanWindow.deliverByMs(10)); assertEquals(19175, ScanWindow.deliverByMs(30))
        assertNull("unlimited = no window", ScanWindow.deliverByMs(0))
        assertEquals(4175, ScanWindow.leftMs(10, 2000)); assertEquals("at least 3 s", 3000, ScanWindow.leftMs(10, 5000)); assertNull(ScanWindow.leftMs(0, 0))
    }
}
