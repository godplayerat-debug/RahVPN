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

    /**
     * 0.11.9 (پورت 0.11.6 fix ویندوز ff4c914): برای روش‌های موتور rah-outline (Outline / اتصال مستقیم با NAT64، Psiphon یا بی‌سرور)
     * تاخیر با HTTPS سنجیده می‌شود (tls=true): HTTP سادهٔ پورت 80 بی‌SNI است، راهبردهای شکستن TLS روی آن کاری نمی‌کنند و فیلتر Host
     * آن را می‌بندد → «جواب نداد» با تونل سالم. نمونهٔ اول (اتصال تازه: DNS از داخل موتور، دروازه/Psiphon، TLS) مهلت
     * FIRST_SAMPLE_TIMEOUT_MS دارد؛ قبلاً با مهلت ۳ ثانیه دور ریخته می‌شد و اتصال هرگز گرم نمی‌شد.
     */
    const val FIRST_SAMPLE_TIMEOUT_MS = 6000
    /** Hybrid هم همان موتور rah-outline است (ویندوز 4901008): مسیر گوگل بی‌SNI کار نمی‌کند و پورت 80 فیلتر است → HTTPS. */
    fun tlsFor(outline: Boolean, hybrid: Boolean) = outline || hybrid

    fun measure(socksPort: Int, timeoutMs: Int = 3000, tls: Boolean = false, firstMs: Int = maxOf(timeoutMs, FIRST_SAMPLE_TIMEOUT_MS),
                host: String = "www.gstatic.com", port: Int = if (tls) 443 else 80): Int {
        val got = ArrayList<Int>()
        try {
            Socket().use { raw ->
                val first = firstMs
                RaceProbe.socks(raw, socksPort, host, port, first)
                val s: Socket = if (tls) (javax.net.ssl.SSLSocketFactory.getDefault() as javax.net.ssl.SSLSocketFactory).createSocket(raw, host, port, true)
                    .also { (it as javax.net.ssl.SSLSocket).soTimeout = first; it.startHandshake() } else raw
                val o = s.getOutputStream(); val i = s.getInputStream(); val b = ByteArray(1024)
                for (k in 0 until SAMPLES) {
                    s.soTimeout = if (k == 0) first else timeoutMs
                    val t0 = System.nanoTime()
                    o.write("GET /generate_204 HTTP/1.1\r\nHost: $host\r\nConnection: keep-alive\r\n\r\n".toByteArray())
                    val head = ByteArrayOutputStream()
                    while (!head.toString("US-ASCII").contains("\r\n\r\n")) { val r = i.read(b); if (r <= 0) break; head.write(b, 0, r) }
                    val h = head.toString("US-ASCII")
                    if (!h.startsWith("HTTP/1.1 204") && !h.startsWith("HTTP/1.1 200")) break
                    got.add(((System.nanoTime() - t0) / 1_000_000).toInt())
                }
            }
        } catch (_: Exception) { }
        return best(got)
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

    /**
     * 0.11.9 (ویندوز 54d2e05): داوری از روی خط لاگ عیب‌یابی (خط با «→ explain(v)» تمام می‌شود). رهاشده/خطا/ناشناخته = UNKNOWN.
     */
    fun verdictOf(line: String?): String {
        if (line.isNullOrEmpty()) return UNKNOWN
        for (v in listOf(WIFI, ISP, ENGINE, ROUTE)) if (line.endsWith("→ " + explain(v))) return v
        return UNKNOWN
    }

    /**
     * فوراً برمی‌گردد؛ سنجش روی نخ جدا با سقف capMs و نتیجه با log. هم‌زمان فقط یک عیب‌یابی.
     * 0.11.9: verdict (اختیاری) بعد از خط لاگ روی همان نخ داوری را می‌گیرد (WIFI/ISP/ENGINE/ROUTE/UNKNOWN؛ رهاشده یا خطا = UNKNOWN).
     * run فقط برای آزمون واحد عوض می‌شود.
     */
    fun start(ctx: Context?, enginePort: Int, log: (String) -> Unit, run: ((Int) -> String)? = null, capMs: Long = CAP_MS, verdict: ((String) -> Unit)? = null): Boolean {
        if (!running.compareAndSet(false, true)) return false
        val probe = run ?: { p -> run(ctx!!, p) }
        thread(isDaemon = true, name = "dropdiag") {
            try {
                var line: String? = null
                val t = thread(isDaemon = true) { line = probe(enginePort) }
                t.join(capMs)
                val done = line
                log(done ?: "عیب‌یابی E301: بیش از ${capMs / 1000} ثانیه طول کشید و رها شد")
                try { verdict?.invoke(if (done != null) verdictOf(done) else UNKNOWN) } catch (_: Exception) { }
            } catch (e: Exception) { log("عیب‌یابی E301 انجام نشد: ${e.javaClass.simpleName}"); try { verdict?.invoke(UNKNOWN) } catch (_: Exception) { } } finally { running.set(false) }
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
     * 0.11.9 (NetWatch.UplinkId ویندوز): شناسهٔ شبکهٔ فیزیکی فعلی برای RouteCuts — نوع (Wi-Fi/داده/…) + شناسهٔ شبکهٔ اندروید.
     * شبکهٔ دیگر (یا همان Wi-Fi بعد از قطع و وصل، که اندروید شبکهٔ تازه می‌سازد) = کنارگذاری نمی‌شود. null = نامعلوم.
     */
    fun uplinkId(ctx: Context): String? = try { uplink(ctx)?.let { n -> (uplinkName(ctx) ?: "net") + ":" + n.networkHandle } } catch (_: Exception) { null }

    /**
     * 0.12.0: شناسهٔ پایدار شبکه برای حافظه‌های هر شبکه (BPB، warpscout، IPهای تمیز کلادفلر — همان uplink adapter id ویندوز). uplinkId
     * با هر قطع و وصل عوض می‌شود (networkHandle تازه)؛ این یکی برای Wi-Fi = دروازه + DNS، برای دادهٔ همراه = کد اپراتور (MCC+MNC).
     */
    fun cacheId(ctx: Context): String? = try {
        uplink(ctx)?.let { n ->
            val cm = ctx.getSystemService(ConnectivityManager::class.java)
            val c = cm.getNetworkCapabilities(n); val lp = cm.getLinkProperties(n)
            if (c?.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) == true) {
                val op = try { (ctx.getSystemService(Context.TELEPHONY_SERVICE) as android.telephony.TelephonyManager).networkOperator } catch (_: Exception) { null }
                "cell-" + (op?.takeIf { it.isNotEmpty() } ?: lp?.interfaceName ?: "x")
            } else {
                val gw = lp?.routes?.firstOrNull { it.isDefaultRoute && it.gateway is java.net.Inet4Address }?.gateway?.hostAddress ?: ""
                val dns = lp?.dnsServers?.firstOrNull()?.hostAddress ?: ""
                (if (c?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true) "wifi-" else "net-") + gw.replace('.', '-') + "-" + dns.replace('.', '-').replace(':', '-')
            }
        }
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
