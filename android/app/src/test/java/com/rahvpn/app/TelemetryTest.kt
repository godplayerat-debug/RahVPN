package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** 0.11.2 telemetry (same cases as tools/teltest on Windows). Each test must fail with its feature removed (android/ci/telmutants.sh). */
class TelemetryTest {
    private val t = 1_000_000L
    private fun e(code: String, eng: String = "wg", detail: String? = null) = TelEvent(code, eng, "Auto", "fi", detail)

    @Test fun buildIdHidden() {
        assertEquals("0.11.6a", BuildId.forVersion("0.11.6", BuildId.ANDROID))
        assertEquals("0.11.6a", BuildId.forVersion("0.11.6a", BuildId.ANDROID))
        assertEquals("android", BuildId.platformOf("0.11.6a")); assertEquals("windows", BuildId.platformOf("0.11.6w")); assertNull(BuildId.platformOf("0.11.0"))
    }

    @Test fun sanitizeRemovesPersonalData() {
        val s = Telemetry.sanitize("gw 162.159.192.1:2408 v6 [2606:4700:d0::a29f:c001]:443 host www.google.com url https://x.y/z?q=1 mail a.b@gmail.com /data/user/0/com.rahvpn.app/files /storage/emulated/0/Download/Sara-notes/cfg libaether.so")!!
        for (bad in listOf("162.159", "2606:4700", "google", "q=1", "gmail", "com.rahvpn.app/files", "Sara-notes", "emulated")) assertFalse("$bad in $s", s.contains(bad))
        assertTrue(s.contains("libaether.so"))
        assertEquals("روش wg-nat64 بسته شد", Telemetry.sanitize("روش wg-nat64 بسته شد"))
        assertEquals(120, Telemetry.sanitize("x".repeat(500))!!.length)
    }

    @Test fun dedupeRepeats() {
        val q = TelQueue(); repeat(5) { q.add(e("E301"), t + it * 60) }
        assertEquals(1, q.count)
        val b = q.takeBatch(t + 300)!!; assertEquals(5, b[0].count); assertEquals(t + 240, b[0].lastAt); q.done(true, t + 300)
        q.add(e("E301"), t + 1000); q.add(e("E301"), t + 1000 + TelQueue.DEDUPE_SEC + 1); assertEquals(2, q.count)
        q.add(e("E301", "masque"), t + 1001); assertEquals(3, q.count)
    }

    @Test fun rateLimitAndDroppedReport() {
        val q = TelQueue()
        repeat(TelQueue.MAX_NEW_PER_HOUR + 5) { q.add(e("E" + (100 + it).toString(), "e$it"), t + it) }
        assertEquals(TelQueue.MAX_NEW_PER_HOUR, q.count); assertEquals(5, q.droppedCount)
        val all = ArrayList<TelEvent>()
        while (true) { val b = q.takeBatch(t + 100) ?: break; assertTrue(b.size <= TelQueue.BATCH_MAX); all += b; q.done(true, t + 100) }
        assertEquals(5, all.first { it.code == TelCodes.TelemetryDropped }.count)
    }

    @Test fun offlineRequeueAndBackoff() {
        val q = TelQueue(); repeat(12) { q.add(e("E3" + (10 + it)), t) }
        assertTrue(q.due(t))
        q.takeBatch(t); q.done(false, t); assertEquals(12, q.count)
        assertEquals(t + 60, q.nextTryAt); assertFalse(q.due(t + 59)); assertTrue(q.due(t + 60))
        q.takeBatch(t + 60); q.done(false, t + 60); assertEquals(t + 180, q.nextTryAt)
        repeat(20) { q.takeBatch(t); q.done(false, t) }; assertEquals(TelQueue.MAX_BACKOFF_SEC, q.nextTryAt - t)
        assertEquals("E310", q.takeBatch(t + 99999)!![0].code); q.done(true, t + 99999); assertEquals(0, q.count)
    }

    @Test fun flushTimingAndCap() {
        var q = TelQueue(); q.add(e("E301"), t); assertFalse(q.due(t + 10)); assertTrue(q.due(t + TelQueue.FLUSH_AFTER_SEC))
        q = TelQueue(); q.add(e(TelCodes.Crash), t); assertTrue(q.due(t))
        q = TelQueue(); for (h in 0 until 10) for (i in 0 until 60) q.add(e("E" + (100 + i), "h$h"), t + h * 3600L + i)
        assertEquals(TelQueue.MAX_EVENTS, q.count); assertEquals(600 - TelQueue.MAX_EVENTS, q.droppedCount)
    }

    @Test fun persistenceRoundTrip() {
        val q = TelQueue(); q.add(TelEvent("E902", "x", detail = "NullPointer\tat Foo\nbar", durMs = 5, value = 7), t); q.add(e("E301"), t)
        val q2 = TelQueue(); q2.load(q.save(), t + 10); val l = q2.takeBatch(t + 10)!!
        assertEquals(2, l.size); assertEquals("NullPointer at Foo bar", l[0].detail); assertEquals(5, l[0].durMs); assertEquals(7, l[0].value)
        val q3 = TelQueue(); q3.load(q.save(), t + 8 * 86400); assertEquals(0, q3.count)
        val q5 = TelQueue(); q5.load(TelQueue.line(TelEvent("E901", detail = "a\tb\nc\\d", firstAt = t, lastAt = t)), t)
        assertEquals("a\tb\nc\\d", q5.takeBatch(t)!![0].detail)
    }

    @Test fun jsonBody() {
        val m = TelMeta("abc12345", BuildId.forVersion("0.11.6", 'a'), "android", "Android", "14", "arm64-v8a", "cellular")
        val q = TelQueue(); q.add(TelEvent("E301", "wg", "Auto", "fi", "dead 1.2.3.4", durMs = 1234), t)
        val js = Telemetry.json(m, q.takeBatch(t)!!, t)
        assertTrue(js, js.contains("\"build\":\"0.11.6a\"") && js.contains("\"osVersion\":\"14\"") && js.contains("\"arch\":\"arm64-v8a\"") && js.contains("\"country\":\"FI\"") && js.contains("\"durMs\":1234"))
        assertFalse(js.contains("1.2.3.4"))
        val esc = Telemetry.json(m, listOf(TelEvent("E901", detail = "a\"b\\c", firstAt = 1, lastAt = 1)), 1)
        assertTrue(esc, esc.contains("a\\\"b\\\\c"))
    }

    @Test fun detectors() {
        var w = SessionWatch(); w.connected(t); assertEquals(TelCodes.SilentDrop, w.ended(true, t + 100))
        w = SessionWatch(); w.connected(t); w.noted("E301", t + 90); assertNull(w.ended(true, t + 100))
        w = SessionWatch(); w.connected(t); assertNull(w.ended(false, t + 100)); assertNull(w.ended(true, t + 200))
        assertNull(Telemetry.stallCode(4.9)); assertEquals(TelCodes.Stall, Telemetry.stallCode(5.0))
        assertEquals(TelCodes.SlowSpeed, Telemetry.slowSpeedCode(30.0)); assertNull(Telemetry.slowSpeedCode(500.0)); assertNull(Telemetry.slowSpeedCode(0.0))
        assertEquals(TelCodes.SlowConnect, Telemetry.slowConnectCode(31.0)); assertNull(Telemetry.slowConnectCode(8.0))
        val lw = LatencyWatch(); assertNull(lw.sample(2000)); assertNull(lw.sample(2000)); assertEquals(TelCodes.HighLatency, lw.sample(2000)); assertNull(lw.sample(2000))
        lw.sample(100); assertNull(lw.sample(2000))
    }

    @Test fun buildIdNotInUi() {
        val dir = java.io.File("src/main/java/com/rahvpn/app").takeIf { it.isDirectory } ?: java.io.File("app/src/main/java/com/rahvpn/app")
        assertTrue(dir.path, dir.isDirectory)
        for (f in listOf("MainActivity.kt", "NeonUi.kt", "SplitActivity.kt")) {
            val bad = java.io.File(dir, f).takeIf { it.exists() }?.readLines()?.filter { it.contains("BuildId") }.orEmpty()
            assertTrue("$f: $bad", bad.isEmpty())
        }
    }
}
