package com.rahvpn.app

import java.io.InputStream
import java.io.OutputStream
import java.net.InetSocketAddress
import java.net.Socket

/**
 * 0.11.9 اندروید (پورت RaceProbe.cs ویندوز 0.11.4/0.11.5): سنجش‌های مسابقه از داخل SOCKS هر روش (همان مسیری که hev بعداً استفاده می‌کند).
 *  پینگ (مرحلهٔ ۱): اتصال تازه به 1.1.1.1:80 از داخل روش و زمان تا اولین بایت پاسخ یک HEAD — مستقل از اینکه موتور CONNECT را زود
 *    تأیید کند (هیچ موتوری با تأیید محلی «پینگ صفر» نمی‌گیرد). کمترینِ ۳ نمونه.
 *  آزمون تأخیر (مرحلهٔ ۲): درخواست‌های پشت‌سرهم HTTPS به generate_204 روی یک اتصال TLS نگه‌داشته؛ هر درخواست بی‌جواب ‎-1 و اتصال تازه.
 *  پهنای باند (مرحلهٔ ۲): دانلود تا ۲۵۶ کیلوبایت (speed.cloudflare.com، بعد proof.ovh.net / tele2).
 * tls=false و مقصدها فقط برای آزمون واحد (سرور محلی HTTP پشت SOCKS آزمایشی).
 */
object RaceProbe {
    const val PING_HOST = "1.1.1.1"; const val DELAY_HOST = "www.gstatic.com"; const val DELAY_PATH = "/generate_204"
    val BW_TARGETS = listOf("speed.cloudflare.com" to "/__down?bytes=${RaceJudge.BW_BYTES}", "proof.ovh.net" to "/files/1Mb.dat", "speedtest.tele2.net" to "/1MB.zip")

    /** اتصال SOCKS5 (بدون احراز هویت) به host:port از داخل پروکسی محلی؛ خطا = استثنا. */
    fun socks(s: Socket, socksPort: Int, host: String, port: Int, timeoutMs: Int) {
        s.tcpNoDelay = true
        s.soTimeout = timeoutMs
        s.connect(InetSocketAddress("127.0.0.1", socksPort), timeoutMs)
        val o = s.getOutputStream(); val i = s.getInputStream(); val b = ByteArray(300)
        o.write(byteArrayOf(5, 1, 0))
        if (readN(i, b, 2) < 2 || b[1].toInt() != 0) throw java.io.IOException("socks auth")
        val ip = Regex("^(\\d{1,3})\\.(\\d{1,3})\\.(\\d{1,3})\\.(\\d{1,3})$").find(host)
        val addr = if (ip != null) byteArrayOf(1) + ip.groupValues.drop(1).map { it.toInt().toByte() }.toByteArray()
            else host.toByteArray(Charsets.US_ASCII).let { byteArrayOf(3, it.size.toByte()) + it }
        o.write(byteArrayOf(5, 1, 0) + addr + byteArrayOf((port shr 8).toByte(), port.toByte()))
        if (readN(i, b, 4) < 4 || b[1].toInt() != 0) throw java.io.IOException("socks connect")
        var rest = when (b[3].toInt()) { 1 -> 6; 4 -> 18; else -> -1 }
        if (rest < 0) { if (readN(i, b, 1) < 1) throw java.io.IOException("socks reply"); rest = (b[0].toInt() and 0xff) + 2 }
        if (readN(i, b, rest) < rest) throw java.io.IOException("socks reply")
    }

    private fun readN(i: InputStream, b: ByteArray, n: Int): Int {
        var got = 0
        while (got < n) { val r = i.read(b, got, n - got); if (r <= 0) break; got += r }
        return got
    }

    private fun tlsOver(s: Socket, host: String, port: Int): Socket {
        val ssl = (javax.net.ssl.SSLSocketFactory.getDefault() as javax.net.ssl.SSLSocketFactory).createSocket(s, host, port, true) as javax.net.ssl.SSLSocket
        ssl.soTimeout = s.soTimeout
        ssl.startHandshake()
        return ssl
    }

    /** یک نمونهٔ پینگ (میلی‌ثانیه) یا ‎-1. */
    fun pingOnce(socksPort: Int, timeoutMs: Int, host: String = PING_HOST, port: Int = 80): Int = try {
        Socket().use { s ->
            val t0 = System.nanoTime()
            socks(s, socksPort, host, port, timeoutMs)
            s.getOutputStream().write("HEAD / HTTP/1.1\r\nHost: $host\r\nConnection: close\r\n\r\n".toByteArray(Charsets.US_ASCII))
            if (s.getInputStream().read() < 0) -1 else ((System.nanoTime() - t0) / 1_000_000).toInt()
        }
    } catch (_: Exception) { -1 }

    /** پینگ مرحلهٔ ۱: کمترینِ چند نمونهٔ پشت‌سرهم؛ دو بار بی‌جواب = بقیه هم احتمالاً همین‌اند. */
    fun ping(socksPort: Int, cancelled: () -> Boolean = { false }, samples: Int = 3, timeoutMs: Int = 1500, host: String = PING_HOST, port: Int = 80): Int {
        val got = ArrayList<Int>()
        for (i in 0 until samples) {
            if (cancelled()) break
            val ms = pingOnce(socksPort, timeoutMs, host, port)
            got.add(ms)
            if (ms < 0 && i >= 1 && got.all { it < 0 }) break
        }
        return RaceJudge.bestPing(got)
    }

    /** خواندن یک پاسخ HTTP/1.1 کامل (سربرگ + بدنه با Content-Length؛ 204 بدون بدنه). true اگر 2xx. */
    fun readResponse(i: InputStream, buf: ByteArray = ByteArray(4096)): Boolean {
        val head = java.io.ByteArrayOutputStream(); var text: String
        while (true) {
            val n = i.read(buf); if (n <= 0) return false
            head.write(buf, 0, n); text = head.toString("ISO-8859-1")
            if (text.contains("\r\n\r\n")) break
            if (head.size() > 32768) return false
        }
        val e = text.indexOf("\r\n\r\n"); val hdr = text.substring(0, e)
        if (!hdr.startsWith("HTTP/1.")) return false
        val code = hdr.split(' ').getOrNull(1)?.toIntOrNull() ?: return false
        val len = hdr.split("\r\n").firstOrNull { it.startsWith("Content-Length:", true) }?.substring(15)?.trim()?.toLongOrNull() ?: 0L
        var have = (text.length - (e + 4)).toLong()
        while (have < len && code != 204) { val n = i.read(buf, 0, minOf(buf.size.toLong(), len - have).toInt()); if (n <= 0) return false; have += n }
        return code in 200..299
    }

    /** آزمون تأخیر مرحلهٔ ۲ تا durationMs: نمونه‌ها (میلی‌ثانیه یا ‎-1). ساخت اتصال/TLS جزو نمونه نیست ولی شکستش نمونهٔ بی‌جواب است. */
    fun delayTest(socksPort: Int, durationMs: Int, cancelled: () -> Boolean = { false }, host: String = DELAY_HOST, port: Int = 443, tls: Boolean = true,
                  path: String = DELAY_PATH, requestTimeoutMs: Int = 2000, gapMs: Long = 120, stopOnFirst: Boolean = false): List<Int> {
        val samples = ArrayList<Int>(); val t0 = System.currentTimeMillis()
        fun el() = System.currentTimeMillis() - t0
        var raw: Socket? = null; var s: Socket? = null
        val req = "GET $path HTTP/1.1\r\nHost: $host\r\nUser-Agent: RahVPN\r\nConnection: keep-alive\r\n\r\n".toByteArray(Charsets.US_ASCII)
        fun drop() { try { s?.close() } catch (_: Exception) { }; try { raw?.close() } catch (_: Exception) { }; s = null; raw = null }
        val buf = ByteArray(4096)
        try {
            while (el() < durationMs && !cancelled()) {
                val left = (durationMs - el()).toInt()
                val budget = minOf(requestTimeoutMs, maxOf(1, left))
                try {
                    if (s == null) {
                        val r = Socket(); raw = r
                        socks(r, socksPort, host, port, budget * 2)   // ساخت اتصال + TLS مهلت دوبرابر
                        s = if (tls) tlsOver(r, host, port) else r
                    }
                    if (el() >= durationMs) break
                    val c = s!!; c.soTimeout = budget
                    val q0 = System.nanoTime()
                    c.getOutputStream().write(req)
                    if (!readResponse(c.getInputStream(), buf)) throw java.io.IOException("bad response")
                    samples.add(((System.nanoTime() - q0) / 1_000_000).toInt())
                    if (stopOnFirst) break
                } catch (_: Exception) {
                    if (cancelled()) break
                    if (el() >= durationMs && samples.isNotEmpty()) break   // درخواست نیمه‌کاره در پایان مهلت حساب نمی‌شود
                    samples.add(-1); drop()
                }
                if (gapMs > 0 && el() + gapMs < durationMs) Thread.sleep(gapMs)
            }
        } finally { drop() }
        return samples
    }

    /**
     * آزمون پهنای باند از داخل SOCKS روش: دانلود تا maxBytes در حداکثر durationMs. خروجی (بایت دریافتی بدنه، میلی‌ثانیه از ارسال درخواست).
     * مقصدی که وصل نشد یا خطای HTTP داد → مقصد بعدی تا وقتی مهلت هست. (0, ms) = هیچ داده‌ای نرسید.
     */
    fun bandwidth(socksPort: Int, durationMs: Int, cancelled: () -> Boolean = { false }, maxBytes: Int = RaceJudge.BW_BYTES,
                  targets: List<Pair<String, String>> = BW_TARGETS, port: Int = 443, tls: Boolean = true): Pair<Long, Int> {
        val t0 = System.currentTimeMillis()
        var best = 0L; var bestMs = durationMs
        for ((host, path) in targets) {
            val left = durationMs - (System.currentTimeMillis() - t0).toInt()
            if (left < 300 || cancelled()) break
            var got = 0L; var headerOk = false; var q0 = System.nanoTime()
            val raw = Socket()
            val killer = Thread { try { Thread.sleep(left.toLong()); raw.close() } catch (_: Exception) { } }.apply { isDaemon = true; start() }
            try {
                socks(raw, socksPort, host, port, left)
                val s = if (tls) tlsOver(raw, host, port) else raw
                q0 = System.nanoTime()
                s.getOutputStream().write("GET $path HTTP/1.1\r\nHost: $host\r\nUser-Agent: RahVPN\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n".toByteArray(Charsets.US_ASCII))
                val i = s.getInputStream(); val buf = ByteArray(16384); val head = java.io.ByteArrayOutputStream()
                while (true) {
                    val n = i.read(buf); if (n <= 0) break
                    if (!headerOk) {
                        head.write(buf, 0, n); val t = head.toString("ISO-8859-1"); val e = t.indexOf("\r\n\r\n")
                        if (e < 0) { if (head.size() > 32768) break; continue }
                        if (t.split(' ').getOrNull(1)?.startsWith("2") != true) break   // 4xx/5xx: مقصد بعدی
                        headerOk = true; got = (t.length - (e + 4)).toLong()
                    } else got += n
                    if (got >= maxBytes) break
                }
            } catch (_: Exception) { } finally { killer.interrupt(); try { raw.close() } catch (_: Exception) { } }
            val ms = ((System.nanoTime() - q0) / 1_000_000).toInt()
            if (got > 0 && (best == 0L || got * bestMs.toLong() > best * maxOf(1, ms).toLong())) { best = got; bestMs = maxOf(1, ms) }
            if (got >= maxBytes || (headerOk && got > 0)) break
        }
        return minOf(best, maxBytes.toLong()) to if (best > 0) bestMs else (System.currentTimeMillis() - t0).toInt()
    }
}
