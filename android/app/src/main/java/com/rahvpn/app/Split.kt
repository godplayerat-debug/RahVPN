package com.rahvpn.app

import android.content.Context
import android.util.Log
import java.io.Closeable
import java.io.DataInputStream
import java.io.InputStream
import java.io.OutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketAddress
import java.util.Collections
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicLong
import java.util.concurrent.Executors
import kotlin.concurrent.thread

/**
 * جداسازی تونل (هم‌منطق با Split در SplitTunnel.cs ویندوز 0.10.5):
 *  - حالت bypass (پیش‌فرض): برنامه‌ها/سایت‌های انتخاب‌شده مستقیم (بدون تونل) می‌روند.
 *  - حالت only: فقط برنامه‌ها/سایت‌های انتخاب‌شده از تونل می‌روند، بقیه مستقیم.
 * برنامه‌ها با VpnService.Builder (addDisallowedApplication / addAllowedApplication) و
 * سایت‌ها با MapDNS در hev-socks5-tunnel (نام دامنه به SOCKS می‌رسد) + پراکسی جلویی SplitProxy.
 */
data class SplitConfig(val only: Boolean, val apps: List<String>, val domains: List<String>) {
    val active get() = apps.isNotEmpty() || domains.isNotEmpty()
    fun matches(host: String) = Split.matches(host, domains)
}

object Split {
    private const val K_ONLY = "split_only"; private const val K_APPS = "split_apps"; private const val K_DOMS = "split_domains"

    fun load(c: Context): SplitConfig {
        val p = App.prefs(c)
        return SplitConfig(p.getBoolean(K_ONLY, false), lines(p.getString(K_APPS, "")), lines(p.getString(K_DOMS, "")))
    }
    fun save(c: Context, s: SplitConfig) {
        App.prefs(c).edit().putBoolean(K_ONLY, s.only)
            .putString(K_APPS, s.apps.distinct().joinToString("\n"))
            .putString(K_DOMS, s.domains.distinct().joinToString("\n")).commit()
    }
    private fun lines(s: String?) = (s ?: "").split('\n').map { it.trim() }.filter { it.isNotEmpty() }.distinct()

    fun matches(host: String, domains: List<String>): Boolean {
        val h = host.lowercase(Locale.US).trimEnd('.')
        return domains.any { d -> h == d || h.endsWith(".$d") }
    }

    /** همان NormalizeDomain ویندوز: لینک کامل یا *.x.com → x.com؛ null یعنی نامعتبر. */
    fun normalizeDomain(input: String?): String? {
        var s = (input ?: "").trim().lowercase(Locale.US)
        if (s.contains("://")) s = s.substring(s.indexOf("://") + 3)
        val i = s.indexOfFirst { it == '/' || it == '?' || it == '#' || it == ':' }; if (i >= 0) s = s.substring(0, i)
        s = s.trimStart('*', '.')
        if (s.startsWith("www.")) s = s.substring(4)
        return if (s.contains('.') && !s.endsWith(".") && s.all { it.isLetterOrDigit() || it == '.' || it == '-' }) s else null
    }

    // ── پیشنهادهای هوشمند: پیشوند نام بسته → دلیل (فقط برنامه‌های نصب‌شده نمایش داده می‌شوند) ──
    private const val VPN = "VPN دیگر — تونل در تونل کند و ناپایدار است"
    private const val MSG = "پیام‌رسان ایرانی — با IP خارجی کند یا محدود است"
    private const val BANK = "بانک / پرداخت — معمولاً با IP خارجی باز نمی‌شود"
    private const val IRS = "سرویس ایرانی — مستقیم سریع‌تر است و IP ایران می‌خواهد"
    private const val DL = "دانلود منیجر / تورنت — ترافیک سنگین، بدون مصرف تونل"
    val SUGGEST: List<Pair<String, String>> = listOf(
        "com.v2ray.ang" to VPN, "app.hiddify.com" to VPN, "moe.nb4a" to VPN, "com.psiphon3" to VPN, "com.wireguard.android" to VPN,
        "com.cloudflare.onedotonedotonedotone" to VPN, "net.openvpn.openvpn" to VPN, "de.blinkt.openvpn" to VPN, "ch.protonvpn.android" to VPN,
        "io.nekohasekai.sfa" to VPN, "com.github.metacubex.clash" to VPN, "com.github.kr328.clash" to VPN, "org.outline.android.client" to VPN,
        "ir.nasim" to MSG, "ir.eitaa.messenger" to MSG, "app.rbmain.a" to MSG, "mobi.mmdt.ottplus" to MSG, "ir.medu.shad" to MSG, "net.igap" to MSG,
        "ir.mci.ecareapp" to "همراه من (اپراتور) — سرویس ایرانی",
        "com.farazpardazan.enbank" to BANK, "mob.banking.android" to BANK, "ir.tejaratbank" to BANK, "com.sadad" to BANK, "ir.bmi.bam" to BANK,
        "ir.shahr.bank" to BANK,
        "cab.snapp.passenger" to IRS, "taxi.tap30.passenger" to IRS, "ir.divar" to IRS, "com.digikala" to IRS, "com.farsitel.bazaar" to IRS,
        "ir.mservices.market" to IRS, "com.aparat" to IRS, "com.sabaidea.filimo" to IRS, "ir.namava" to IRS,
        "ir.skyroom" to "اسکای‌روم — کلاس آنلاین ایرانی", "online.skyroom" to "اسکای‌روم — کلاس آنلاین ایرانی",
        "com.dv.adm" to DL, "idm.internet.download.manager" to DL, "com.delphicoder.flud" to DL, "com.utorrent.client" to DL,
        "com.bittorrent.client" to DL, "org.proninyaroslav.libretorrent" to DL, "org.transdroid" to DL,
    )
    fun suggestionFor(pkg: String): String? = SUGGEST.firstOrNull { pkg.startsWith(it.first) }?.second

    /** همان DomainPresets در SplitTunnel.cs */
    val PRESETS: List<Pair<String, List<String>>> = listOf(
        "سایت‌های ایرانی با دامنهٔ غیر .ir" to listOf("aparat.com", "digikala.com", "filimo.com", "namava.ir", "telewebion.com", "varzesh3.com", "torob.com", "divar.ir", "snapp.ir", "tapsi.ir", "emalls.ir", "sheypoor.com", "zoomit.ir", "digiato.com", "cafebazaar.ir", "myket.ir", "isna.ir", "irna.ir", "tasnimnews.com", "farsnews.ir", "khabaronline.ir", "shaparak.ir", "eghtesadnews.com", "jobinja.ir", "e-estekhdam.com", "alibaba.ir", "snapptrip.com", "flightio.com", "upera.tv", "tamasha.com", "radiojavan.com"),
        "بانک‌ها و درگاه‌های پرداخت" to listOf("shaparak.ir", "bmi.ir", "bankmellat.ir", "bpi.ir", "tejaratbank.ir", "bsi.ir", "banksepah.ir", "bki.ir", "sb24.ir", "enbank.ir", "postbank.ir", "zarinpal.com", "idpay.ir", "pay.ir", "asanpardakht.ir", "sep.ir", "irkish.com", "pec.ir"),
        "سامانه‌های دانشگاهی و آموزشی" to listOf("ac.ir", "skyroom.online", "golestan.ir", "lms.ir", "maktabkhooneh.org", "faradars.org"),
    )

    /**
     * دامنه‌های ایرانیِ همیشه‌مستقیم وقتی irDirect روشن است (پیش‌فرض): .ir + فهرست‌های پیش‌فرض
     * (aparat.com/filimo.com و…). قبلاً فقط .ir بود و آن هم فقط وقتی کاربر جداسازی سایت را خودش
     * فعال کرده بود؛ در حالت پیش‌فرض DNS از تونل می‌رفت، آپارات/فیلیمو از CDN خارجی IP می‌گرفتند
     * و از تونل می‌رفتند (IP خارجی را رد می‌کنند). اگر CI فایل assets/ir-domains.txt را از
     * geosite-ir.srs بسازد (همان فایل ویندوز)، همان فهرست کامل جای این فهرست می‌نشیند.
     */
    // 2026-12-29 item 4: irancell explicit (Windows SingBoxConfig.IranDirectDomains parity); radiojavan.com is not Iranian-hosted (filtered
    // inside Iran) — it stays a split preset but never goes direct by «Iranian sites direct»
    val NOT_IRAN_HOSTED = setOf("radiojavan.com")
    val IRAN_DOMAINS: List<String> = (listOf("ir", "xn--mgba3a4f16a", "irancell.ir", "mtnirancell.ir") + PRESETS.flatMap { it.second }).filter { it !in NOT_IRAN_HOSTED }.distinct()
    fun loadIranDomains(c: Context): List<String> = try {
        val l = c.assets.open("ir-domains.txt").bufferedReader().readLines()
            .map { it.trim().lowercase(Locale.US).removePrefix("+.") }
            .filter { it.isNotEmpty() && !it.startsWith("#") && !it.contains('*') && !it.contains(':') }
        if (l.size > IRAN_DOMAINS.size) (listOf("ir", "xn--mgba3a4f16a") + l).distinct() else IRAN_DOMAINS
    } catch (_: Exception) { IRAN_DOMAINS }

    /**
     * 2026-12-29 item 4: the domain front proxy (MapDNS + SplitProxy) runs for EVERY method — Ghostunnel / Fenix / Tor / free configs
     * included — whenever Iranian sites go direct or the user split domains; only «these apps only» (allowed apps) skips it.
     * Tor stability: Tor forces it even with irDirect off and no split domains — without MapDNS + SplitProxy,
     * hev hands Tor IP literals and UDP DNS, which Tor SOCKS cannot carry; with it, Tor gets domain names.
     * «These apps only» included (CI smoke SPLIT_APP_ONLY: an Auto winner Tor there got 1.1.1.1 UDP DNS +
     * IP literals and the allowed app's traffic died); isDirect tunnels everything arriving from the
     * allowed apps in that mode, so forcing the proxy cannot leak unselected domains direct.
     */
    fun domainProxyNeeded(active: Boolean, allowedApps: Int, domains: Int, irDirect: Boolean, tor: Boolean = false): Boolean =
        tor || (if (!active) irDirect else allowedApps == 0 && (domains > 0 || irDirect))

    /** تصمیم مستقیم/تونل برای یک دامنه (null = IP خام، هرگز از این مسیر مستقیم نمی‌شود). انتخاب صریح کاربر بر irDirect مقدم است. */
    fun isDirect(host: String?, cfg: SplitConfig, irDirect: Boolean, iranDomains: List<String> = IRAN_DOMAINS): Boolean {
        // «these apps only»: the TUN already carries only the allowed apps and the domain list is not applied
        // (applySplit), so everything arriving tunnels — except irDirect Iranian domains, as in full tunnel.
        // Without this, forcing SplitProxy for Tor (domainProxyNeeded) would send it all direct.
        if (cfg.only && cfg.apps.isNotEmpty()) return host != null && irDirect && matches(host, iranDomains)
        if (host == null) return cfg.only   // IP خام: در حالت only انتخاب‌نشده است و مستقیم می‌رود؛ وگرنه تونل (IP ایران را مسیرهای TUN بیرون نگه داشته‌اند)
        if (cfg.matches(host)) return !cfg.only
        if (irDirect && matches(host, iranDomains)) return true
        return cfg.only
    }

    /** MapDNS در hev: پاسخ DNS با IP جعلی از این بازه؛ اتصال به آن IP با نام دامنه به SOCKS می‌رسد. */
    const val MAPDNS_ADDR = "198.18.0.2"
    fun hevMapDns() = "mapdns:\n  address: $MAPDNS_ADDR\n  port: 53\n  network: 198.19.0.0\n  netmask: 255.255.0.0\n  cache-size: 10000\n"
}

/**
 * پراکسی SOCKS5 جلویی بین hev و موتور (aether): برای هر اتصال TCP و هر بستهٔ UDP بر اساس نام دامنه
 * تصمیم می‌گیرد مستقیم برود یا به SOCKS موتور. خود برنامه از VPN مستثناست، پس سوکت‌های «مستقیم» و
 * DNS آن‌ها از شبکهٔ واقعی می‌روند (همان dns-direct ویندوز).
 */
class SplitProxy(private val upstreamPort: Int, private val cfg: SplitConfig, private val irDirect: Boolean = false,
                 private val iranDomains: List<String> = Split.IRAN_DOMAINS) : Closeable {
    private val server = ServerSocket(0, 256, InetAddress.getByName("127.0.0.1"))
    val port: Int get() = server.localPort
    /** field1 stability: watchdog checks the front proxy itself, not only the engine SOCKS behind it.
     *  axis4: a dead accept thread with an open server socket used to read alive for ever
     *  (hev connections pile into the backlog, user data stops, SOCKS trace stays green). */
    val alive: Boolean get() = !closed && !server.isClosed && acceptThread?.isAlive == true
    @Volatile private var acceptThread: Thread? = null
    @Volatile private var closed = false
    private val pool = Executors.newCachedThreadPool { r -> Thread(r, "split").apply { isDaemon = true } }
    private val open: MutableSet<Closeable> = Collections.newSetFromMap(ConcurrentHashMap())
    @Volatile var directCount = 0L; @Volatile var proxyCount = 0L
    /** UDP packets dropped by the relay (fragmented/short, unparsable, DNS failure or DNS-cap overflow,
     *  no upstream relay, no known client, send failure) — was silent, so UDP loss was undiagnosable. */
    val udpDropped = AtomicLong(0)
    private val dnsInFlight = AtomicInteger(0)

    companion object {
        /** Upstream SOCKS handshake read cap: connect() already had 5 s, but the greeting/request reads
         *  had no soTimeout at all — a wedged engine hung the pool thread (and the client) for ever. */
        const val UPSTREAM_HANDSHAKE_TIMEOUT_MS = 30_000
        /** Max concurrent off-relay DNS resolves for direct UDP; beyond it packets drop (counted), never queue unbounded. */
        const val MAX_UDP_DNS_IN_FLIGHT = 32
    }

    fun start(): SplitProxy {
        acceptThread = thread(isDaemon = true, name = "split-accept") {
            while (!closed) {
                val s = try { server.accept() } catch (_: Exception) { break }
                try { pool.execute { handle(s) } } catch (_: Exception) { q(s) }
            }
        }
        return this
    }
    override fun close() { closed = true; q(server); open.toList().forEach { q(it) }; open.clear(); pool.shutdownNow() }

    /** host = نام دامنه، یا null برای IP خام؛ DNS دامنهٔ مستقیم با resolver محلی (برنامه از TUN مستثناست) حل می‌شود */
    private fun direct(host: String?): Boolean = Split.isDirect(host, cfg, irDirect, iranDomains)

    private fun q(c: Closeable?) { try { c?.close() } catch (_: Exception) { } }
    private fun <T : Closeable> track(c: T): T { open.add(c); return c }

    private class Dest(val raw: ByteArray, val host: String?, val ip: ByteArray?, val port: Int) {
        fun label() = (host ?: InetAddress.getByAddress(ip).hostAddress) + ":" + port
    }
    /** ATYP + ADDR + PORT از جریان */
    private fun readDest(i: DataInputStream): Dest {
        val atyp = i.readUnsignedByte()
        val (addr, host) = when (atyp) {
            1 -> ByteArray(4).also { i.readFully(it) } to null
            4 -> ByteArray(16).also { i.readFully(it) } to null
            3 -> { val n = i.readUnsignedByte(); val b = ByteArray(n); i.readFully(b); b to String(b, Charsets.US_ASCII) }
            else -> throw IllegalStateException("atyp $atyp")
        }
        val pb = ByteArray(2); i.readFully(pb)
        val raw = byteArrayOf(atyp.toByte()) + (if (atyp == 3) byteArrayOf(addr.size.toByte()) else ByteArray(0)) + addr + pb
        return Dest(raw, host, if (host == null) addr else null, ((pb[0].toInt() and 0xff) shl 8) or (pb[1].toInt() and 0xff))
    }
    private fun resolve(d: Dest): InetAddress = if (d.host != null) InetAddress.getByName(d.host) else InetAddress.getByAddress(d.ip)

    private fun reply(o: OutputStream, rep: Int, bind: InetSocketAddress? = null) {
        val a = bind?.address as? Inet4Address
        val ab = a?.address ?: byteArrayOf(0, 0, 0, 0); val p = bind?.port ?: 0
        o.write(byteArrayOf(5, rep.toByte(), 0, 1) + ab + byteArrayOf((p shr 8).toByte(), p.toByte())); o.flush()
    }

    /** دست‌دهی با SOCKS موتور؛ پاسخ کامل (VER REP RSV ATYP ADDR PORT) را برمی‌گرداند.
     *  Handshake reads are capped (UPSTREAM_HANDSHAKE_TIMEOUT_MS); callers reset soTimeout to 0 for the
     *  established relay. A failed handshake closes and untracks its socket here — it used to leak in
     *  [open] (and stay connected to the engine) until the whole proxy closed. */
    private fun upstream(cmd: Int, raw: ByteArray): Triple<Socket, DataInputStream, ByteArray> {
        val u = track(Socket())
        try {
            u.tcpNoDelay = true; u.soTimeout = UPSTREAM_HANDSHAKE_TIMEOUT_MS
            u.connect(InetSocketAddress("127.0.0.1", upstreamPort), 5000)
            val o = u.getOutputStream(); val i = DataInputStream(u.getInputStream())
            o.write(byteArrayOf(5, 1, 0)); o.flush()
            val g = ByteArray(2); i.readFully(g); if (g[1].toInt() != 0) throw IllegalStateException("upstream auth")
            o.write(byteArrayOf(5, cmd.toByte(), 0) + raw); o.flush()
            val h = ByteArray(3); i.readFully(h)
            val d = readDest(i)
            return Triple(u, i, h + d.raw)
        } catch (e: Exception) { q(u); open.remove(u); throw e }
    }

    private fun handle(c: Socket) {
        track(c)
        try {
            c.tcpNoDelay = true; c.soTimeout = 15000
            val i = DataInputStream(c.getInputStream()); val o = c.getOutputStream()
            if (i.readUnsignedByte() != 5) return
            val n = i.readUnsignedByte(); i.readFully(ByteArray(n))
            o.write(byteArrayOf(5, 0)); o.flush()
            val h = ByteArray(3); i.readFully(h)
            val d = readDest(i)
            when (h[1].toInt()) {
                1 -> connect(c, i, o, d)
                3 -> udp(c, i, o)
                else -> reply(o, 7)
            }
        } catch (e: Exception) {
            if (!closed) Log.d("RahVPN", "split: $e")
        } finally { q(c); open.remove(c) }
    }

    private fun connect(c: Socket, i: InputStream, o: OutputStream, d: Dest) {
        val out: Socket; val oi: InputStream
        if (direct(d.host)) {
            out = track(Socket())
            try { out.tcpNoDelay = true; out.connect(InetSocketAddress(resolve(d), d.port), 10000) }
            catch (e: Exception) { reply(o, 4); q(out); open.remove(out); return }
            directCount++
            reply(o, 0, InetSocketAddress(out.localAddress, out.localPort))
            oi = out.getInputStream()
        } else {
            val (u, ui, rep) = try { upstream(1, d.raw) } catch (e: Exception) { reply(o, 1); return }
            o.write(rep); o.flush()
            if (rep[1].toInt() != 0) { q(u); open.remove(u); return }
            proxyCount++
            out = u; oi = ui
        }
        c.soTimeout = 0; out.soTimeout = 0
        val t = pool.submit { pipe(oi, c.getOutputStream()); try { c.shutdownOutput() } catch (_: Exception) { } }
        pipe(i, out.getOutputStream()); try { out.shutdownOutput() } catch (_: Exception) { }
        try { t.get() } catch (_: Exception) { }
        q(out); open.remove(out)
    }

    private fun pipe(i: InputStream, o: OutputStream) {
        val b = ByteArray(16384)
        try { while (true) { val n = i.read(b); if (n < 0) break; o.write(b, 0, n); o.flush() } } catch (_: Exception) { }
    }

    /**
     * UDP ASSOCIATE: رله‌ای روی 127.0.0.1 برای hev. بسته‌های «تونل» دست‌نخورده به رلهٔ UDP موتور می‌روند،
     * بسته‌های «مستقیم» از سوکت مستقیم؛ پاسخ مستقیم با همان سرآیند مقصد اصلی (دامنه/IP جعلی) برمی‌گردد.
     */
    private fun udp(c: Socket, i: DataInputStream, o: OutputStream) {
        val local = track(DatagramSocket(InetSocketAddress(InetAddress.getByName("127.0.0.1"), 0)))
        val dsock = track(DatagramSocket())
        val (up, upRelay) = try {
            val (u, _, rep) = upstream(3, byteArrayOf(1, 0, 0, 0, 0, 0, 0))
            if (rep[1].toInt() == 0) {
                val di = DataInputStream(rep.copyOfRange(3, rep.size).inputStream()); val d = readDest(di)
                var ad = resolve(d); if (ad.isAnyLocalAddress) ad = InetAddress.getByName("127.0.0.1")
                Pair<Socket?, InetSocketAddress?>(u, InetSocketAddress(ad, d.port))
            } else { q(u); Pair<Socket?, InetSocketAddress?>(null, null) }
        } catch (e: Exception) { Log.d("RahVPN", "split udp upstream: $e"); Pair<Socket?, InetSocketAddress?>(null, null) }
        reply(o, 0, InetSocketAddress(InetAddress.getByName("127.0.0.1"), local.localPort))
        val clientRef = java.util.concurrent.atomic.AtomicReference<SocketAddress?>(null)
        val origin = ConcurrentHashMap<InetSocketAddress, ByteArray>()   // مقصد واقعی → سرآیند اصلی
        val cache = ConcurrentHashMap<String, InetAddress>()
        val a = pool.submit {
            val buf = ByteArray(65535); val p = DatagramPacket(buf, buf.size)
            try { while (true) {
                p.setData(buf); local.receive(p)
                if (upRelay != null && p.socketAddress == upRelay) {          // پاسخ از موتور → hev
                    val cl = clientRef.get()
                    if (cl == null) { udpDropped.incrementAndGet(); continue }
                    try { local.send(DatagramPacket(p.data, p.offset, p.length, cl)) } catch (_: Exception) { udpDropped.incrementAndGet() }
                    continue
                }
                clientRef.set(p.socketAddress)
                if (p.length < 4 || buf[2].toInt() != 0) { udpDropped.incrementAndGet(); continue }            // FRAG پشتیبانی نمی‌شود
                val di = DataInputStream(buf.inputStream(3, p.length - 3))
                val d = try { readDest(di) } catch (_: Exception) { udpDropped.incrementAndGet(); continue }
                val hl = 3 + d.raw.size
                if (direct(d.host)) {
                    val host = d.host
                    val cached = if (host != null) cache[host] else try { InetAddress.getByAddress(d.ip) } catch (_: Exception) { null }
                    if (cached != null) {
                        val dst = InetSocketAddress(cached, d.port)
                        origin[dst] = buf.copyOfRange(0, hl)
                        try { dsock.send(DatagramPacket(buf, hl, p.length - hl, dst)) } catch (_: Exception) { udpDropped.incrementAndGet() }
                    } else if (host == null) udpDropped.incrementAndGet()
                    else {
                        // P0: DNS resolve off the relay thread — getByName used to block this loop (every
                        // other UDP packet, incl. tunnel replies) for the whole resolver wait. The packet
                        // is copied (buf is reused), resolved on the pool, then sent; origin is set before
                        // the send so the reply header mapping is ready. Overflow drops, counted.
                        if (dnsInFlight.incrementAndGet() > MAX_UDP_DNS_IN_FLIGHT) { dnsInFlight.decrementAndGet(); udpDropped.incrementAndGet() }
                        else {
                            val hdr = buf.copyOfRange(0, hl); val payload = buf.copyOfRange(hl, p.length); val dport = d.port
                            try {
                                pool.execute {
                                    try {
                                        val ip = cache.getOrPut(host) { InetAddress.getByName(host) }
                                        val dst = InetSocketAddress(ip, dport)
                                        origin[dst] = hdr
                                        dsock.send(DatagramPacket(payload, payload.size, dst))
                                    } catch (_: Exception) { udpDropped.incrementAndGet() } // dns resolve/send failure
                                    finally { dnsInFlight.decrementAndGet() }
                                }
                            } catch (_: Exception) { dnsInFlight.decrementAndGet(); udpDropped.incrementAndGet() }
                        }
                    }
                } else if (upRelay != null) {
                    try { local.send(DatagramPacket(buf, 0, p.length, upRelay)) } catch (_: Exception) { udpDropped.incrementAndGet() }
                } else udpDropped.incrementAndGet()   // tunnel packet but the engine UDP relay never came up
            } } catch (_: Exception) { }
        }
        val b = pool.submit {
            val buf = ByteArray(65535); val p = DatagramPacket(buf, buf.size)
            try { while (true) {
                p.setData(buf); dsock.receive(p)
                val src = p.socketAddress as InetSocketAddress
                val hdr = origin[src] ?: run {
                    val ab = src.address.address; val pt = src.port
                    byteArrayOf(0, 0, 0, if (ab.size == 4) 1 else 4) + ab + byteArrayOf((pt shr 8).toByte(), pt.toByte())
                }
                val cl = clientRef.get()
                if (cl == null) { udpDropped.incrementAndGet(); continue }
                val outb = hdr + buf.copyOfRange(0, p.length)
                try { local.send(DatagramPacket(outb, outb.size, cl)) } catch (_: Exception) { udpDropped.incrementAndGet() }
            } } catch (_: Exception) { }
        }
        // ارتباط تا وقتی TCP کنترل (از سمت hev یا موتور) باز است زنده می‌ماند
        val u = up
        val w = if (u != null) pool.submit { try { u.soTimeout = 0; while (u.getInputStream().read() >= 0) { } } catch (_: Exception) { }; q(c) } else null
        try { c.soTimeout = 0; while (i.read() >= 0) { } } catch (_: Exception) { }
        q(local); q(dsock); q(u); open.remove(local); open.remove(dsock); u?.let { open.remove(it) }
        a.cancel(true); b.cancel(true); w?.cancel(true)
    }
}
