package com.rahvpn.app

import java.io.ByteArrayOutputStream
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.concurrent.thread

/**
 * Minimal loopback HTTP/1.1 server for unit tests (fake WARP registration API, fake generate_204). com.sun.net.httpserver is not on the
 * Android unit-test compile classpath (android.jar), so the Gradle build cannot use it (CI 50735572829: «Unresolved reference: sun»).
 * The handler gets method, path and body and returns status and body; every answer closes the connection.
 */
class FakeHttp(private val handler: (method: String, path: String, body: String) -> Pair<Int, String>) {
    private val ss = ServerSocket(0, 50, InetAddress.getByName("127.0.0.1"))
    private val stopped = AtomicBoolean(false)
    val port: Int get() = ss.localPort

    init {
        thread(isDaemon = true, name = "fake-http") {
            while (!stopped.get()) {
                val s = try { ss.accept() } catch (_: Exception) { break }
                thread(isDaemon = true) { try { s.use { serve(it) } } catch (_: Exception) { } }
            }
        }
    }

    private fun serve(s: Socket) {
        s.soTimeout = 5000
        val i = s.getInputStream()
        val head = ByteArrayOutputStream()
        while (true) {
            val b = i.read(); if (b < 0) return
            head.write(b)
            val a = head.toByteArray(); val n = a.size
            if (n >= 4 && a[n - 4] == '\r'.code.toByte() && a[n - 3] == '\n'.code.toByte() && a[n - 2] == '\r'.code.toByte() && a[n - 1] == '\n'.code.toByte()) break
        }
        val lines = head.toString("US-ASCII").split("\r\n")
        val rl = lines[0].split(' ')
        val len = lines.firstOrNull { it.lowercase().startsWith("content-length:") }?.substringAfter(':')?.trim()?.toIntOrNull() ?: 0
        val body = ByteArray(len); var got = 0
        while (got < len) { val k = i.read(body, got, len - got); if (k <= 0) break; got += k }
        val (code, out) = handler(rl.getOrElse(0) { "" }, rl.getOrElse(1) { "" }, String(body, 0, got, Charsets.UTF_8))
        val ob = out.toByteArray(Charsets.UTF_8)
        val sb = StringBuilder("HTTP/1.1 $code ${if (code == 204) "No Content" else if (code < 400) "OK" else "Error"}\r\nConnection: close\r\n")
        if (code != 204) sb.append("Content-Type: application/json\r\nContent-Length: ${ob.size}\r\n")
        sb.append("\r\n")
        s.getOutputStream().write(sb.toString().toByteArray(Charsets.US_ASCII))
        if (code != 204 && ob.isNotEmpty()) s.getOutputStream().write(ob)
        s.getOutputStream().flush()
    }

    fun stop() { stopped.set(true); try { ss.close() } catch (_: Exception) { } }
}
