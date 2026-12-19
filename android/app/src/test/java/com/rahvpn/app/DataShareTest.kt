package com.rahvpn.app

import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.ServerSocket
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread

/** 0.11.10 (Play Protect / clear disclosure): the user switch stops every send to the stats worker; on (default) sends as before. */
class DataShareTest {
    @After fun reset() { DataShare.on = true }

    /** heartbeat / error report to a local listener: count TCP connections. */
    private fun connections(send: (String) -> Unit): Int {
        val ss = ServerSocket(0); val n = AtomicInteger()
        val t = thread(isDaemon = true) { try { while (true) { ss.accept().use { n.incrementAndGet() } } } catch (_: Exception) { } }
        try { send("https://127.0.0.1:${ss.localPort}") } catch (_: Exception) { }
        Thread.sleep(200); ss.close(); t.join(1000)
        return n.get()
    }

    @Test fun offSendsNothing() {
        DataShare.on = false
        assertEquals(0, connections { Remote.heartbeat(it, "id", true, "wg") })
        assertEquals(0, connections { Remote.reportError(it, "id", "E102", "x", "auto", "wg") })
        val before = TelClient.q.save()
        TelClient.report("E311", "stall")
        assertEquals("nothing queued while off", before, TelClient.q.save())
    }

    @Test fun onSendsAsBefore() {
        DataShare.on = true
        assertTrue(connections { Remote.heartbeat(it, "id", true, "wg") } >= 1)
        assertTrue(connections { Remote.reportError(it, "id", "E102", "x", "auto", "wg") } >= 1)
    }

    @Test fun disclosureAndDefault() {
        assertTrue(DataShare.DISCLOSURE.contains("خاموش") && DataShare.DISCLOSURE.contains("هیچ سایت"))
        val a = java.io.File(listOf(java.io.File("."), java.io.File("app"), java.io.File("android/app")).first { java.io.File(it, "src/main/AndroidManifest.xml").exists() },
            "src/main/java/com/rahvpn/app")
        assertTrue("default on (as before 0.11.10)", a.resolve("DataShare.kt").readText().contains("@Volatile var on = true"))
        assertTrue("setting loaded before telemetry starts", a.resolve("App.kt").readText().let { it.indexOf("DataShare.on = prefs(this).getBoolean(DataShare.KEY, true)") in 0 until it.indexOf("TelClient.init(this)") })
        assertTrue("telemetry batches gated too", Regex("""fun tick\(worker: String\) \{\s+if \(!DataShare\.on \|\|""").containsMatchIn(a.resolve("TelClient.kt").readText()))
        assertTrue("settings row with the disclosure", Regex("""(?m)^\s*col\.addView\(tv\(DataShare\.DISCLOSURE""").containsMatchIn(a.resolve("MainActivity.kt").readText()))
    }
}
