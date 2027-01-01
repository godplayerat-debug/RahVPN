package com.rahvpn.app

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import java.io.ByteArrayOutputStream
import java.net.ConnectException
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.concurrent.thread

/**
 * «تاخیر» = زمان رفت‌وبرگشت واقعی از داخل تونل (Latency.cs ویندوز): چند درخواست پشت‌سرهم روی یک اتصال keep-alive
 * از SOCKS موتور برنده (همان مسیری که hev ترافیک گوشی را می‌فرستد)؛ کمترین نمونه = یک رفت‌وبرگشت.
 */
object Latency {
    const val SAMPLES = 3

    /** نمایش: ‎-1 = «—»؛ زیر یک ثانیه با ms؛ بالاتر با ثانیه؛ سقف ‎>9.9 s. */
    fun format(ms: Int) = when {
        ms < 0 -> "—"; ms < 1000 -> "$ms ms"; ms < 10000 -> String.format(java.util.Locale.US, "%.1f s", ms / 1000.0); else -> ">9.9 s"
    }

    /** کمترین نمونهٔ معتبر (≥0)؛ اگر هیچ نمونه‌ای نبود ‎-1. */
    fun best(samples: List<Int>) = samples.filter { it >= 0 }.minOrNull() ?: -1

    /** SOCKS5 connect-reply total length from its first 4 bytes + domain length byte; -1 = malformed.
     *  proactive B: a domain (ATYP=3) or IPv6 (ATYP=4) bound address is not 10 bytes — assuming so
     *  left bytes in the stream and the HTTP head parse read garbage (false «جواب نداد»). */
    fun socksReplyLen(head: ByteArray, domainLen: Int): Int = when {
        head.size < 4 || head[0].toInt() != 5 -> -1
        head[3].toInt() == 1 -> 10
        head[3].toInt() == 4 -> 22
        head[3].toInt() == 3 && domainLen in 0..255 -> 7 + domainLen
        else -> -1
    }

    /** Exact HTTP status int from the status line ("HTTP/1.1 2040" is not 204); -1 = malformed. */
    fun httpStatus(head: String): Int {
        val line = head.substringBefore("\r\n").trim().split(Regex("\\s+"))
        if (line.size < 2 || !line[0].startsWith("HTTP/")) return -1
        return line[1].toIntOrNull()?.takeIf { it in 100..599 } ?: -1
    }

    /** Content-Length of a head, -1 = absent/malformed. 204/304 carry no body whatever it says. */
    fun contentLength(head: String): Long {
        for (raw in head.split("\r\n").drop(1)) {
            val kv = raw.split(":", limit = 2)
            if (kv.size == 2 && kv[0].trim().equals("Content-Length", true))
                return kv[1].trim().toLongOrNull()?.takeIf { it >= 0 } ?: -1
        }
        return -1
    }

    fun isChunked(head: String): Boolean = head.split("\r\n").drop(1).any { raw ->
        val kv = raw.split(":", limit = 2)
        kv.size == 2 && kv[0].trim().equals("Transfer-Encoding", true) &&
            kv[1].split(',').any { it.trim().equals("chunked", true) }
    }

    private fun readExact(i: java.io.InputStream, n: Int): ByteArray? {
        val b = ByteArray(n); var got = 0
        while (got < n) { val k = i.read(b, got, n - got); if (k <= 0) return null; got += k }
        return b
    }

    /** Byte-wise head read (no over-read into body/next response), capped; null = EOF/oversize. */
    private fun readHead(i: java.io.InputStream): String? {
        val out = ByteArrayOutputStream()
        while (out.size() < 16_384) {
            val c = i.read(); if (c < 0) return null
            out.write(c)
            if (out.size() >= 4 && out.toString("US-ASCII").endsWith("\r\n\r\n"))
                return out.toString("US-ASCII")
        }
        return null
    }

    /** Drain one response body so the next keep-alive sample starts aligned; false = stream unusable. */
    private fun drainBody(i: java.io.InputStream, head: String, status: Int): Boolean {
        if (status == 204 || status == 304) return true
        if (isChunked(head)) {
            fun readLine(): String? {
                val line = StringBuilder()
                while (true) {
                    val c = i.read(); if (c < 0) return null
                    if (c == '\n'.code) return line.toString()
                    if (c != '\r'.code) line.append(c.toChar())
                    if (line.length > 1024) return null
                }
            }
            var total = 0
            while (true) {
                val size = (readLine() ?: return false).substringBefore(';').trim().toIntOrNull(16) ?: return false
                if (size == 0) { // trailers (usually none) end at a blank line
                    while (true) { val t = readLine() ?: return false; if (t.isEmpty()) return true }
                }
                total += size; if (total > 65_536) return false
                if (readExact(i, size + 2) == null) return false   // chunk + CRLF
            }
        }
        val len = contentLength(head)
        if (len < 0) return false          // unknown framing: do not reuse this connection
        if (len > 65_536) return false
        return readExact(i, len.toInt()) != null
    }

    fun measure(socksPort: Int, timeoutMs: Int = 3000): Int {
        val got = ArrayList<Int>()
        // proactive B: one total deadline (soTimeout is per-read; a slow drip outlived timeoutMs)
        val deadline = System.nanoTime() + timeoutMs.toLong() * (SAMPLES + 1) * 1_000_000
        fun leftMs() = ((deadline - System.nanoTime()) / 1_000_000).toInt()
        try {
            Socket().use { s ->
                if (leftMs() <= 0) return -1
                s.soTimeout = leftMs()
                s.connect(InetSocketAddress("127.0.0.1", socksPort), minOf(timeoutMs, leftMs()))
                val o = s.getOutputStream(); val i = s.getInputStream()
                fun arm(): Boolean { val l = leftMs(); if (l <= 0) return false; s.soTimeout = l; return true }
                o.write(byteArrayOf(5, 1, 0))
                if (!arm()) return -1
                val greet = readExact(i, 2) ?: return -1   // a legal 1-byte partial read is not failure
                if (greet[0].toInt() != 5 || greet[1].toInt() != 0) return -1
                val host = "www.gstatic.com".toByteArray()
                o.write(byteArrayOf(5, 1, 0, 3, host.size.toByte()) + host + byteArrayOf(0, 80))
                if (!arm()) return -1
                val head4 = readExact(i, 4) ?: return -1
                if (head4[1].toInt() != 0) return -1       // REP != succeeded
                val domainLen = if (head4[3].toInt() == 3) {
                    if (!arm()) return -1
                    val lb = readExact(i, 1) ?: return -1; lb[0].toInt() and 0xFF
                } else 0
                val total = socksReplyLen(head4, domainLen)
                if (total < 0) return -1
                val rest = total - 4 - if (head4[3].toInt() == 3) 1 else 0
                if (rest > 0 && (!arm() || readExact(i, rest) == null)) return -1
                for (k in 0 until SAMPLES) {
                    if (!arm()) break
                    val t0 = System.nanoTime()
                    o.write("GET /generate_204 HTTP/1.1\r\nHost: www.gstatic.com\r\nConnection: keep-alive\r\n\r\n".toByteArray())
                    val head = readHead(i) ?: break
                    val status = httpStatus(head)
                    if (status != 204 && status != 200) break
                    got.add(((System.nanoTime() - t0) / 1_000_000).toInt())
                    if (k + 1 < SAMPLES && (!arm() || !drainBody(i, head, status))) break
                }
            }
        } catch (_: Exception) { }
        return best(got)   // any failure after >=1 good sample still returns the best sample
    }
}

/**
 * عیب‌یابی E301 (DropDiag.cs ویندوز): وقتی نگهبان E301 می‌دهد، بیرون از تونل می‌سنجد مشکل از کجاست:
 * ۱) شبکهٔ فیزیکی (Wi-Fi/داده) هست؟ ۲) دروازهٔ مودم جواب می‌دهد؟ ۳) اتصال TCP مستقیم به مقصد داخلی ایران ۴) پورت موتور گوش می‌دهد؟
 * روی اندروید پینگ ICMP بدون روت قابل اعتماد نیست؛ دروازه با TCP به پورت 53/80 سنجیده می‌شود (رد شدن اتصال هم یعنی دروازه زنده است).
 */
object DropDiag {
    const val WIFI = "wifi"; const val ISP = "isp"; const val ROUTE = "route"; const val ENGINE = "engine"; const val UNKNOWN = "unknown"
    const val CAP_MS = 4000L
    private val running = AtomicBoolean(false)

    fun verdict(uplinkUp: Boolean, gatewayOk: Boolean?, domesticOk: Boolean?, enginePortOk: Boolean?): String = when {
        !uplinkUp || gatewayOk == false -> WIFI
        domesticOk == false -> ISP
        enginePortOk == false -> ENGINE
        domesticOk == true && enginePortOk == true -> ROUTE
        else -> UNKNOWN
    }

    fun explain(v: String) = when (v) {
        WIFI -> "مشکل از Wi-Fi/مودم یا داده (شبکهٔ محلی جواب نمی‌دهد)"
        ISP -> "مشکل از خط اینترنت (مودم جواب می‌دهد ولی اینترنت داخلی بیرون از تونل هم قطع است)"
        ENGINE -> "مشکل از برنامه (اینترنت داخلی سالم است ولی موتور روش جواب نمی‌دهد)"
        ROUTE -> "اینترنت داخلی و موتور سالم‌اند؛ مسیر خارج (فیلتر یا سرور روش) قطع است"
        else -> "نامشخص"
    }

    /** فوراً برمی‌گردد؛ سنجش روی نخ جدا با سقف CAP_MS و نتیجه با log. هم‌زمان فقط یک عیب‌یابی. */
    fun start(ctx: Context, enginePort: Int, log: (String) -> Unit): Boolean {
        if (!running.compareAndSet(false, true)) return false
        thread(isDaemon = true, name = "dropdiag") {
            try {
                var line: String? = null
                val t = thread(isDaemon = true) { line = run(ctx, enginePort) }
                t.join(CAP_MS)
                log(line ?: "عیب‌یابی E301: بیش از ${CAP_MS / 1000} ثانیه طول کشید و رها شد")
            } catch (e: Exception) { log("عیب‌یابی E301 انجام نشد: ${e.javaClass.simpleName}") } finally { running.set(false) }
        }
        return true
    }

    /** زمان اتصال TCP (ms)؛ رد شدن اتصال (RST) هم یعنی مقصد زنده است. null = جواب نداد. */
    private fun tcp(net: android.net.Network?, a: InetAddress, port: Int, ms: Int, refusedOk: Boolean): Long? {
        val t0 = System.currentTimeMillis()
        return try {
            (net?.socketFactory?.createSocket() ?: Socket()).use { s -> s.connect(InetSocketAddress(a, port), ms) }
            System.currentTimeMillis() - t0
        } catch (e: ConnectException) { if (refusedOk && System.currentTimeMillis() - t0 < ms) System.currentTimeMillis() - t0 else null } catch (e: Exception) { null }
    }

    fun run(ctx: Context, enginePort: Int): String = try {
        val cm = ctx.getSystemService(ConnectivityManager::class.java)
        @Suppress("DEPRECATION")
        val up = cm.allNetworks.firstOrNull { n ->
            val c = cm.getNetworkCapabilities(n)
            c != null && !c.hasTransport(NetworkCapabilities.TRANSPORT_VPN) && c.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
        }
        val lp = up?.let { cm.getLinkProperties(it) }
        val gw = lp?.routes?.firstOrNull { it.isDefaultRoute && it.gateway is Inet4Address }?.gateway
        val name = lp?.interfaceName
        val gwMs = gw?.let { g -> tcp(up, g, 53, 1500, true) ?: tcp(up, g, 80, 1500, true) }
        val dom = if (up == null) null else tcp(up, InetAddress.getByName("178.22.122.100"), 53, 2500, false) ?: tcp(up, InetAddress.getByName("185.51.200.2"), 53, 2500, false)
        val eng = if (enginePort <= 0) null else tcp(null, InetAddress.getByName("127.0.0.1"), enginePort, 1500, false)
        val v = verdict(up != null, if (gw == null) null else gwMs != null, if (up == null) null else dom != null, if (enginePort <= 0) null else eng != null)
        fun ms(m: Long?) = if (m == null) "جواب نداد" else "$m ms"
        "عیب‌یابی E301: شبکه ${if (up == null) "فیزیکی پیدا نشد" else "${name ?: "?"} وصل"}، دروازهٔ مودم ${if (gw == null) "؟" else ms(gwMs)}، " +
            "اینترنت داخلی بیرون از تونل ${if (up == null) "؟" else ms(dom)}، موتور روش ${if (enginePort <= 0) "؟" else ms(eng)} → ${explain(v)}"
    } catch (e: Exception) { "عیب‌یابی E301 انجام نشد: ${e.javaClass.simpleName}" }
}

/** شبکهٔ فیزیکی (غیر از تونل خودمان) و آمادگی اینترنت مستقیم (NetWatch / NetFix.Ready ویندوز). */
object NetWatch {
    fun uplink(ctx: Context): android.net.Network? {
        val cm = ctx.getSystemService(ConnectivityManager::class.java)
        @Suppress("DEPRECATION")
        return cm.allNetworks.firstOrNull { n ->
            val c = cm.getNetworkCapabilities(n)
            c != null && !c.hasTransport(NetworkCapabilities.TRANSPORT_VPN) && c.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
        }
    }

    /**
     * 0.13.0: interface name of a foreign VPN that is already up, or null. Call only while RahVPN's own TUN is down
     * (before the race): Android has one active VpnService, so a TRANSPORT_VPN internet network then is another app's.
     * It is never touched; RahVPN's establish() revokes it by platform rule.
     */
    fun foreignVpn(ctx: Context): String? = try {
        val cm = ctx.getSystemService(ConnectivityManager::class.java)
        @Suppress("DEPRECATION")
        ForeignVpnPlan.detect(cm.allNetworks.map { n ->
            val c = cm.getNetworkCapabilities(n)
            ForeignVpnPlan.Net(
                c?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true,
                c?.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET) == true,
                try { cm.getLinkProperties(n)?.interfaceName } catch (_: Exception) { null })
        })
    } catch (_: Exception) { null }

    /** Pre-connect baseline trace over the current route (the foreign VPN's exit while one is up); null = no answer in 4 s. */
    fun foreignBaseline(): Trace? = try {
        Socket().use { s ->
            s.soTimeout = 4000
            s.connect(InetSocketAddress("www.cloudflare.com", 80), 4000)
            s.getOutputStream().write("GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n".toByteArray())
            val out = ByteArrayOutputStream(); val b = ByteArray(1024)
            while (out.size() < 8192) { val n = s.getInputStream().read(b); if (n <= 0) break; out.write(b, 0, n) }
            Trace.parse(out.toString("US-ASCII"))
        }
    } catch (_: Exception) { null }

    /** Per-network id for caches (Windows NetWatch.UplinkId): the physical uplink's interface name, null = unknown. */
    fun uplinkId(ctx: Context): String? = try {
        uplink(ctx)?.let { n -> ctx.getSystemService(ConnectivityManager::class.java).getLinkProperties(n)?.interfaceName }
    } catch (_: Exception) { null }

    fun uplinkName(ctx: Context): String? = uplink(ctx)?.let { n ->
        val c = ctx.getSystemService(ConnectivityManager::class.java).getNetworkCapabilities(n)
        when { c == null -> null; c.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) -> "Wi-Fi"; c.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) -> "داده همراه"
            c.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) -> "کابل"; else -> "شبکه" }
    }

    /** اینترنت مستقیم واقعاً آماده است؟ یک نام حل شود و یک مقصد خارجی با TCP جواب بدهد (بیرون از تونل؛ خود برنامه مستثناست). */
    fun ready(ctx: Context): Boolean {
        val n = uplink(ctx) ?: return false
        val dns = try { n.getAllByName("www.cloudflare.com").isNotEmpty() } catch (_: Exception) { false }
        fun t(h: String, p: Int) = try { n.socketFactory.createSocket().use { it.connect(InetSocketAddress(h, p), 3000) }; true } catch (_: Exception) { false }
        return dns && (t("1.1.1.1", 443) || t("8.8.8.8", 53) || t("1.0.0.1", 443))
    }
}
