package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import kotlin.concurrent.thread

/**
 * 0.11.9 (پورت latencytest ویندوز ff4c914): «تاخیر از داخل تونل» روش‌های موتور rah-outline با HTTPS، و نمونهٔ اول مهلت ۶ ثانیه
 * (اتصال تازه از داخل موتور کند است). REPRO: نمونهٔ اولی که ۴ ثانیه طول می‌کشد با مهلت ۳ ثانیه دور ریخته می‌شد → «جواب نداد».
 */
class LatencyTest {
    private fun server(handler: (Socket) -> Unit): ServerSocket {
        val ss = ServerSocket(0, 50, InetAddress.getLoopbackAddress())
        thread(isDaemon = true) { while (!ss.isClosed) { val c = try { ss.accept() } catch (_: Exception) { break }; thread(isDaemon = true) { try { c.use { handler(it) } } catch (_: Exception) { } } } }
        return ss
    }
    private fun readHead(i: java.io.InputStream): Boolean { var st = 0; while (true) { val b = i.read(); if (b < 0) return false; st = if (b == '\r'.code && st % 2 == 0 || b == '\n'.code && st % 2 == 1) st + 1 else 0; if (st == 4) return true } }
    /** اولین پاسخ هر اتصال بعد از firstDelay، بقیه بعد از rtt. */
    private fun http(firstDelay: Long, rtt: Long) = server { c -> val i = c.getInputStream(); val o = c.getOutputStream(); var n = 0
        while (readHead(i)) { Thread.sleep(if (n++ == 0) firstDelay else rtt); o.write("HTTP/1.1 204 No Content\r\nConnection: keep-alive\r\n\r\n".toByteArray()); o.flush() } }
    private fun socks(backend: Int) = server { c -> val i = c.getInputStream(); val o = c.getOutputStream(); val b = ByteArray(300)
        i.read(b, 0, 3); o.write(byteArrayOf(5, 0)); var n = 0; while (n < 4) n += i.read(b, n, 4 - n)
        var rest = when (b[3].toInt()) { 1 -> 6; 4 -> 18; else -> -1 }; if (rest < 0) { i.read(b, 0, 1); rest = b[0] + 2 }
        var g = 0; while (g < rest) g += i.read(b, g, rest - g)
        o.write(byteArrayOf(5, 0, 0, 1, 127, 0, 0, 1, 0, 0))
        Socket(InetAddress.getLoopbackAddress(), backend).use { up -> val t = thread(isDaemon = true) { try { up.getInputStream().copyTo(o) } catch (_: Exception) { } }; try { i.copyTo(up.getOutputStream()) } catch (_: Exception) { }; t.join(2000) } }

    @Test fun slowFirstSampleKept() {
        val h = http(4000, 60); val sp = socks(h.localPort)
        val ms = Latency.measure(sp.localPort, 3000)
        assertTrue("REPRO: first sample 4 s (> 3 s) no longer cancels the warm connection: $ms ms", ms in 55..1000)
        assertEquals("health probe keeps its own short timeout", -1, Latency.measure(sp.localPort, 1000, firstMs = 1000))
        h.close(); sp.close()
    }

    @Test fun httpsForEngineMethods() {
        assertTrue("rah-outline methods (Outline / Direct / Hybrid, Windows ff4c914 + 4901008) → HTTPS; aether (WARP/Psiphon) → HTTP", Latency.tlsFor(true, false) && Latency.tlsFor(true, true) && !Latency.tlsFor(false, false))
        val rel = "src/main/java/com/rahvpn/app/RahVpnService.kt"
        val s = listOf(File(rel), File("app/$rel"), File("android/app/$rel")).first { it.exists() }.readText()
        assertTrue("service measures with the method's protocol", s.contains("val pingTls = Latency.tlsFor(w.outline, w.hybrid)") && s.contains("Latency.measure(w.port, tls = pingTls)") && s.contains("Latency.measure(w.port, tmo, pingTls)"))
        assertTrue("watchdog does not wait for the latency measurement", s.contains("if (!pinging) {") && s.contains("thread(isDaemon = true, name = \"ping\")"))
    }
}
