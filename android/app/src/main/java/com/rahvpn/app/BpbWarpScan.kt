package com.rahvpn.app

import java.io.File
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URL
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread
import kotlin.random.Random

/**
 * 0.12.0 اندروید (پورت BpbWarpScan.cs ویندوز): اجرای اسکن BPB-Warp-Scanner (منطق و انتساب در [BpbWarp]). پیش از بالا آمدن تونل اجرا
 * می‌شود (خود برنامه هم همیشه بیرون از VPN است). نتیجه برای هر شبکه (uplink) ۷ روز نگه داشته می‌شود؛ شبکهٔ ذخیره‌شده بدون اسکن وصل می‌شود.
 * اسکن تازه (با ثبت‌نام تازهٔ WARP، مثل BPB) وقتی شبکه نتیجهٔ تازه ندارد، بعد از مسابقهٔ ناموفق (freshScan) یا وقتی نشانی‌های ذخیره‌شده
 * جواب ندادند ([forget]).
 */
object BpbWarpScan {
    const val CACHE_MAX_AGE_SEC = 7 * 86400L
    const val CACHE_KEEP = 10
    /** پوشهٔ حافظه (files/bpb-warp)؛ Candidate پیش از مسابقه تنظیمش می‌کند. */
    @Volatile var dir: File = File(System.getProperty("java.io.tmpdir"), "bpb-warp")
    /** اجرای xray (پیکربندی، نام لاگ) → بستنی؛ Candidate آن را به Proc وصل می‌کند. */
    @Volatile var start: (File, String) -> AutoCloseable = { _, _ -> AutoCloseable { } }
    /** نشانی ثبت‌نام (آزمون: سرور محلی). */
    @Volatile var regUrl = BpbWarp.REG_URL
    /** آزمون شبکه (آزمون: سرور محلی)؛ null = http://www.google.com/generate_204. */
    @Volatile var netUrl: String? = null
    /** آزمون: پورت واقعی هر inbound (فیک xray). */
    @Volatile var probePortFor: ((Int) -> Int)? = null

    class Outcome(var account: BpbWarp.Account? = null) {
        var ranked: List<BpbWarp.Result> = emptyList()
        val lines = ArrayList<String>()
        var fromCache = false; var ms = 0L; var scanned = 0; var netKey = ""
        /** 0.12.0-scan-window: پیش از پایان اسکن به موتور رسید (هر چه تا آن لحظه جواب داد)؛ حافظه نتیجهٔ کامل را می‌گیرد. */
        var early = false
        val usable get() = account != null && ranked.isNotEmpty()
        val endpoints get() = ranked.map { it.endpoint }
    }

    fun netKey(uplinkId: String?): String { val k = (uplinkId ?: "").filter { it.isLetterOrDigit() || it == '-' }; return if (k.isEmpty()) "default" else k.take(64) }
    fun nat64NetKey(uplinkId: String?, cc: String) = netKey(uplinkId) + "-nat64-" + cc.filter { it.isLetterOrDigit() }
    private fun cacheFile(key: String) = File(dir, "$key.txt")
    private val accountFile get() = File(dir, "last-account.txt")

    fun formatCache(a: BpbWarp.Account, ranked: List<BpbWarp.Result>, at: Long) =
        a.save() + "\nat=$at\n" + ranked.take(CACHE_KEEP).joinToString("\n") { "ep=${it.endpoint}|${it.latency}|${"%.1f".format(java.util.Locale.US, it.loss)}" }
    fun parseCache(text: String?, now: Long): Outcome? {
        if (text.isNullOrEmpty()) return null
        val lines = text.split('\n')
        val a = BpbWarp.Account.load(lines.filter { !it.startsWith("ep=") && !it.startsWith("at=") }.joinToString("\n")) ?: return null
        val at = lines.firstOrNull { it.startsWith("at=") }?.substring(3)?.trim()?.toLongOrNull() ?: return null
        if (now - at > CACHE_MAX_AGE_SEC) return null
        val o = Outcome(a).apply { fromCache = true }
        o.ranked = lines.filter { it.startsWith("ep=") }.mapNotNull { l -> val p = l.substring(3).trim().split('|')
            if (p.size >= 2) p[1].toLongOrNull()?.let { BpbWarp.Result(p[0], it, p.getOrNull(2)?.toDoubleOrNull() ?: 0.0) } else null }
        return if (o.ranked.isNotEmpty()) o else null
    }
    fun forget(uplinkId: String?): Boolean = forgetKey(netKey(uplinkId))
    fun forget(uplinkId: String?, nat64Cc: String): Boolean = forgetKey(nat64NetKey(uplinkId, nat64Cc))
    private fun forgetKey(key: String): Boolean = try { val f = cacheFile(key); f.exists() && f.delete() } catch (_: Exception) { false }
    fun cached(uplinkId: String?) = cachedKey(netKey(uplinkId))
    fun cached(uplinkId: String?, nat64Cc: String) = cachedKey(nat64NetKey(uplinkId, nat64Cc))
    private fun cachedKey(key: String): Outcome? = try { val f = cacheFile(key); if (f.exists()) parseCache(f.readText(), System.currentTimeMillis() / 1000) else null } catch (_: Exception) { null }

    /** warp.go در BPB: ثبت‌نام تازهٔ WARP. */
    fun register(url: String = regUrl, timeoutMs: Int = 5000): BpbWarp.Account? = try {
        val priv = X25519.newPrivate()
        val pub = java.util.Base64.getEncoder().encodeToString(X25519.publicKey(priv)); val privB = java.util.Base64.getEncoder().encodeToString(priv)
        val c = URL(url).openConnection() as HttpURLConnection
        c.connectTimeout = timeoutMs; c.readTimeout = timeoutMs; c.requestMethod = "POST"; c.doOutput = true
        c.setRequestProperty("User-Agent", BpbWarp.REG_USER_AGENT); c.setRequestProperty("Content-Type", "application/json; charset=utf-8")
        try {
            c.outputStream.use { it.write(BpbWarp.regBody(pub, System.currentTimeMillis()).toByteArray()) }
            if (c.responseCode >= 400) null else BpbWarp.parseReg(c.inputStream.bufferedReader().readText(), privB)
        } finally { c.disconnect() }
    } catch (_: Exception) { null }

    /** network.go در BPB: ۱۰۰ × HEAD generate_204، ۵ هم‌زمان؛ سقف capMs (ناتمام = گم‌شده). */
    fun network(url0: String?, capMs: Int, stop: () -> Boolean): BpbWarp.NetStats {
        val url = url0 ?: "http://${BpbWarp.NET_TEST_HOST}${BpbWarp.NET_TEST_PATH}"
        val lat = LongArray(BpbWarp.NET_TEST_COUNT) { -1 }
        val end = System.currentTimeMillis() + capMs
        val ex = Executors.newFixedThreadPool(BpbWarp.NET_TEST_CONCURRENCY) { r -> Thread(r, "bpb-net").apply { isDaemon = true } }
        val left = CountDownLatch(lat.size)
        for (i in lat.indices) ex.execute {
            try {
                if (!stop() && System.currentTimeMillis() < end) {
                    val t0 = System.currentTimeMillis()
                    val c = URL(url).openConnection() as HttpURLConnection
                    val to = minOf(BpbWarp.NET_TEST_TIMEOUT_MS.toLong(), maxOf(1, end - t0)).toInt()
                    c.connectTimeout = to; c.readTimeout = to; c.requestMethod = "HEAD"; c.instanceFollowRedirects = false
                    try { if (c.responseCode == 204 && System.currentTimeMillis() <= end) lat[i] = System.currentTimeMillis() - t0 } finally { c.disconnect() }
                }
            } catch (_: Exception) { } finally { left.countDown() }
        }
        while (!stop() && System.currentTimeMillis() < end && !left.await(50, TimeUnit.MILLISECONDS)) { }
        ex.shutdownNow()
        return BpbWarp.network(lat.toList())
    }

    /** یک تلاش تأخیر واقعی: HEAD http://www.gstatic.com/generate_204 از داخل inbound HTTP (BPB: ۲ ث، فقط ۲۰۴). ms یا ‎-1. */
    fun probe(port: Int, timeoutMs: Int = BpbWarp.PROBE_TIMEOUT_MS): Long {
        val t0 = System.currentTimeMillis()
        return try {
            Socket().use { s ->
                s.soTimeout = timeoutMs; s.connect(InetSocketAddress("127.0.0.1", port), timeoutMs)
                s.getOutputStream().write(BpbWarp.proxyHead(BpbWarp.PROBE_HOST, BpbWarp.PROBE_PATH))
                val i = s.getInputStream(); val buf = ByteArray(256); var n = 0
                while (n < buf.size) { val k = i.read(buf, n, buf.size - n); if (k <= 0) break; n += k; if ((0 until n).any { buf[it] == '\n'.code.toByte() }) break }
                val line = String(buf, 0, n, Charsets.US_ASCII).split('\n')[0]
                val ms = System.currentTimeMillis() - t0
                if (BpbWarp.is204(line) && ms <= timeoutMs) ms else -1
            }
        } catch (_: Exception) { -1 }
    }

    val PLAIN_BASES = intArrayOf(31080, 41080, 51080, 36080)
    val NAT64_BASES = intArrayOf(33080, 43080, 53080, 38080)
    fun freeBase(count: Int, bases: IntArray): Int {
        for (b in bases) { if (b + count >= 65535) continue; if (intArrayOf(b, b + count / 2, b + count - 1).all { Ports.free(it) }) return b }
        return bases[0]
    }
    private fun waitListening(port: Int, maxMs: Int, stop: () -> Boolean): Boolean {
        val end = System.currentTimeMillis() + maxMs
        while (!stop() && System.currentTimeMillis() < end) {
            try { Socket().use { it.connect(InetSocketAddress("127.0.0.1", port), 200); return true } } catch (_: Exception) { }
            Thread.sleep(100)
        }
        return false
    }

    /** شروع هر اسکن BPB: ثبت‌نام تازه ∥ آزمون شبکه؛ ثبت‌نام قبلی اگر API جواب نداد. */
    private fun prepare(lines: MutableList<String>, window: Int?, stop: () -> Boolean): Pair<BpbWarp.Account?, BpbWarp.NetStats> {
        val regMs = BpbWarp.regTimeoutFor(window); val netMs = BpbWarp.netCapFor(window)
        var acc: BpbWarp.Account? = null
        val rt = thread(isDaemon = true, name = "bpb-reg") { acc = register(regUrl, regMs) }
        val net = network(netUrl, netMs, stop)
        rt.join(regMs + 1000L)
        var a = acc; val fresh = a != null
        if (a != null) { try { dir.mkdirs(); accountFile.writeText(a.save()) } catch (_: Exception) { } }
        else a = try { if (accountFile.exists()) BpbWarp.Account.load(accountFile.readText()) else null } catch (_: Exception) { null }
        synchronized(lines) { lines.add("BPB-Warp-Scanner: network ${net.verdict} (median ${net.median} ms, jitter ${"%.1f".format(java.util.Locale.US, net.jitter)} ms, loss ${"%.1f".format(java.util.Locale.US, net.loss)}% of ${net.total}) → ${net.retries} tries per endpoint" +
            if (fresh) " • new WARP registration" else if (a != null) " • WARP registration failed → last registration" else " • WARP registration failed") }
        return a to net
    }

    private fun fitted(count: Int, retries: Int, win: Int?, usedMs: Long, lines: MutableList<String>): Pair<Int, Int> {
        if (win == null) return count to retries
        val probeMs = maxOf(0L, win - usedMs - BpbWarp.XRAY_START_MS).toInt()
        val (c, r) = BpbWarp.fit(count, retries, probeMs)
        if (c != count || r != retries) synchronized(lines) { lines.add("BPB-Warp-Scanner: scan window ${"%.1f".format(java.util.Locale.US, win / 1000.0)} s → $c endpoints × $r tries (was $count × $retries) so the endpoints reach the engine before the pick") }
        return c to r
    }
    private fun deadline(win: Int?, usedMs: Long): Int? = win?.let { maxOf(0L, it - usedMs - BpbWarp.XRAY_START_MS).toInt() }

    /**
     * یک xray با همهٔ نشانی‌ها، تلاش‌های تأخیر واقعی با برنامهٔ BPB؛ امتیاز هر نشانی، null اگر xray اجرا نشد. 0.12.0-scan-window: هر تلاش
     * Pending شروع می‌شود؛ هر تلاش موفق (و مهلت پنجره) ممکن است رتبه‌بندی ناقص هر گروه را زودتر به موتورش بدهد.
     */
    private fun probeAll(eps: List<String>, acc: BpbWarp.Account, retries: Int, bases: IntArray, cfgName: String, logName: String, lines: MutableList<String>,
                         stop: () -> Boolean, deadlineMs: Int?, groupOf: List<(Int) -> Boolean>?, onEarly: List<(List<BpbWarp.Result>) -> Unit>?): Array<BpbWarp.Result?>? {
        val basePort = freeBase(eps.size, bases)
        dir.mkdirs()
        val cfg = File(dir, cfgName); cfg.writeText(BpbWarp.scanConfig(eps, acc, true, basePort))
        var xr: AutoCloseable? = null
        val res = arrayOfNulls<BpbWarp.Result>(eps.size)
        try {
            xr = start(cfg, logName)
            if (!waitListening(probePortFor?.invoke(basePort) ?: basePort, 5000, stop)) { synchronized(lines) { lines.add("BPB-Warp-Scanner: xray did not start (log $logName.log)") }; return null }
            val t0 = System.currentTimeMillis()
            val all = eps.map { LongArray(retries) { BpbWarp.PENDING } }
            val groups = onEarly?.size ?: 0; val sent = BooleanArray(groups); var past = false; var over = false; val gl = Any()
            fun check() {
                if (groups == 0) return
                for (g in 0 until groups) {
                    var part: List<BpbWarp.Result>
                    synchronized(gl) {
                        if (over || sent[g]) return@synchronized null
                        val idx = eps.indices.filter { groupOf!![g](it) }
                        part = BpbWarp.partial(idx.map { eps[it] }, idx.map { all[it].clone() })
                        if (!BpbWarp.earlyReady(part.size, past)) return@synchronized null
                        sent[g] = true; part
                    }?.let { p -> try { onEarly!![g](p) } catch (_: Exception) { } }
                }
            }
            if (deadlineMs != null && groups > 0) thread(isDaemon = true, name = "bpb-window") {
                val end = t0 + deadlineMs; while (!stop() && System.currentTimeMillis() < end) Thread.sleep(50)
                if (!stop()) { synchronized(gl) { past = true }; check() }
            }
            val ex = Executors.newCachedThreadPool { r -> Thread(r, "bpb-probe").apply { isDaemon = true } }
            val left = CountDownLatch(eps.size * retries)
            for (i in eps.indices) for (t in 0 until retries) ex.execute {
                try {
                    val wait = BpbWarp.startMs(i, t) - (System.currentTimeMillis() - t0)
                    val end = System.currentTimeMillis() + wait; while (!stop() && System.currentTimeMillis() < end) Thread.sleep(10)
                    if (!stop()) {
                        val v = probe(probePortFor?.invoke(basePort + i) ?: (basePort + i))
                        synchronized(gl) { all[i][t] = v }
                        if (v >= 0) check()
                    }
                } catch (_: Exception) { } finally { left.countDown() }
            }
            while (!stop() && !left.await(50, TimeUnit.MILLISECONDS)) { }
            ex.shutdownNow()
            synchronized(gl) { over = true; for (i in eps.indices) res[i] = BpbWarp.score(eps[i], all[i].filter { it != BpbWarp.PENDING }) }
        } finally { try { xr?.close() } catch (_: Exception) { } }
        return res
    }

    /**
     * کل اسکن BPB: ثبت‌نام ∥ آزمون شبکه → یک xray با همهٔ نشانی‌ها → تلاش‌های تأخیر واقعی → رتبه. turn (0.12.0-throttle): نوبت این
     * اسکنر روی ScanGate پیش از سنجش (حافظه هرگز منتظر نمی‌ماند)؛ window (0.12.0-scan-window): میلی‌ثانیهٔ باقی برای تحویل به موتور.
     */
    fun run(uplinkId: String?, count: Int, fresh: Boolean, stop: () -> Boolean, hasXray: Boolean = true, turn: (() -> AutoCloseable?)? = null,
            window: (() -> Int?)? = null, onEarly: ((Outcome) -> Unit)? = null): Outcome {
        var t0 = System.currentTimeMillis()
        val key = netKey(uplinkId)
        if (!fresh) cached(uplinkId)?.let { c ->
            c.netKey = key; c.ms = System.currentTimeMillis() - t0
            c.lines.add("BPB-Warp-Scanner: ${c.ranked.size} endpoints from this network's last scan (no scan) → best ${c.ranked[0].endpoint} (${c.ranked[0].latency} ms)")
            return c
        }
        val o = Outcome().apply { netKey = key }
        if (!hasXray) { o.lines.add("BPB-Warp-Scanner: libxray.so missing — WireGuard falls back to the engine's own scan"); return o }
        val slot = turn?.invoke()
        try {
            t0 = System.currentTimeMillis()
            val win = window?.invoke()
            val (acc, net) = prepare(o.lines, win, stop)
            if (acc == null || stop()) { o.ms = System.currentTimeMillis() - t0; return o }
            o.account = acc
            val (fc, fr) = fitted(count, net.retries, win, System.currentTimeMillis() - t0, o.lines)
            val eps = BpbWarp.generate(fc, Random.Default)
            val early: ((List<BpbWarp.Result>) -> Unit)? = if (onEarly == null || win == null) null else { part ->
                synchronized(o.lines) { o.lines.add("BPB-Warp-Scanner: ${part.size} endpoints answered by ${"%.1f".format(java.util.Locale.US, (System.currentTimeMillis() - t0) / 1000.0)} s → to the engine now (best ${part[0].endpoint} ${part[0].latency} ms; the scan goes on for this network's cache)") }
                onEarly(Outcome(acc).apply { ranked = part; netKey = key; this.early = true; scanned = eps.size; ms = System.currentTimeMillis() - t0 })
            }
            val res = probeAll(eps, acc, fr, PLAIN_BASES, "scan.json", "xray-bpb-scan", o.lines, stop, deadline(win, System.currentTimeMillis() - t0),
                early?.let { listOf<(Int) -> Boolean>({ true }) }, early?.let { listOf(it) })
            o.ms = System.currentTimeMillis() - t0
            if (res == null) return o
            o.ranked = BpbWarp.rank(res.toList()); o.scanned = eps.size
            synchronized(o.lines) { o.lines.add("BPB-Warp-Scanner: ${eps.size} endpoints (noise ${BpbWarp.NOISE_TYPE} ${BpbWarp.NOISE_PACKET} B, ${BpbWarp.NOISE_DELAY} ms ×${BpbWarp.NOISE_COUNT}), ${o.ranked.size} answered" +
                (if (o.ranked.isNotEmpty()) " → best " + o.ranked.take(3).joinToString(", ") { "${it.endpoint} ${it.latency} ms/${"%.1f".format(java.util.Locale.US, it.loss)}%" } else " → none (engine scans by itself)") +
                " — ${"%.1f".format(java.util.Locale.US, o.ms / 1000.0)} s") }
            if (o.ranked.isNotEmpty()) try { cacheFile(key).writeText(formatCache(acc, o.ranked, System.currentTimeMillis() / 1000)) } catch (_: Exception) { }
            return o
        } finally { try { slot?.close() } catch (_: Exception) { } }
    }

    class Nat64Outcome { val byCc = HashMap<String, Outcome>(); val lines = ArrayList<String>(); var ms = 0L
        fun forCc(cc: String?): Outcome? = cc?.let { byCc[it] }?.takeIf { it.usable } }

    /** اسکن BPB برای WireGuard روی NAT64: همان روش با نشانی‌های BPB داخل ‎/96 هر دروازه، نوبتی؛ هر دروازه حافظهٔ خودش. بدون IPv6 → هیچ. */
    fun runNat64(uplinkId: String?, gateways: List<Pair<String, String>>, perGateway: Int, fresh: Boolean, v6: Boolean, stop: () -> Boolean, hasXray: Boolean = true,
                 turn: (() -> AutoCloseable?)? = null, onGateway: ((String, Outcome) -> Unit)? = null, window: (() -> Int?)? = null): Nat64Outcome {
        var t0 = System.currentTimeMillis()
        val r = Nat64Outcome()
        val todo = ArrayList<Pair<String, String>>()
        for (g in gateways) {
            val c = if (fresh) null else cached(uplinkId, g.first)
            if (c != null) { c.netKey = nat64NetKey(uplinkId, g.first); r.byCc[g.first] = c; onGateway?.invoke(g.first, c)
                r.lines.add("BPB-Warp-Scanner NAT64 ${g.first}: ${c.ranked.size} endpoints from this network's last scan (no scan) → best ${c.ranked[0].endpoint} (${c.ranked[0].latency} ms)") }
            else todo.add(g)
        }
        if (todo.isEmpty()) { r.ms = System.currentTimeMillis() - t0; return r }
        if (!v6) { r.lines.add("BPB-Warp-Scanner NAT64: no IPv6 on this network — WireGuard over NAT64 not scanned"); return r }
        if (!hasXray) { r.lines.add("BPB-Warp-Scanner NAT64: libxray.so missing — WireGuard over NAT64 falls back to the engine's own scan"); return r }
        val slot = turn?.invoke()
        try {
            t0 = System.currentTimeMillis()
            val win = window?.invoke()
            val (acc, net) = prepare(r.lines, win, stop)
            if (acc == null || stop()) { r.ms = System.currentTimeMillis() - t0; return r }
            val (fc, fr) = fitted(perGateway * todo.size, net.retries, win, System.currentTimeMillis() - t0, r.lines)
            val per = maxOf(1, fc / maxOf(1, todo.size))
            val tagged = BpbPlan.interleave(todo.map { it.first to BpbWarp.generateNat64(it.second, per, Random.Default) })
            val early = if (onGateway == null || win == null) null else todo.map { g -> { part: List<BpbWarp.Result> ->
                synchronized(r.lines) { r.lines.add("BPB-Warp-Scanner NAT64 ${g.first}: ${part.size} endpoints answered by ${"%.1f".format(java.util.Locale.US, (System.currentTimeMillis() - t0) / 1000.0)} s → to the engine now (best ${part[0].endpoint} ${part[0].latency} ms; the scan goes on for this network's cache)") }
                onGateway(g.first, Outcome(acc).apply { netKey = nat64NetKey(uplinkId, g.first); ranked = part; this.early = true; ms = System.currentTimeMillis() - t0 }) } }
            val groupOf = todo.map { g -> { k: Int -> tagged[k].first == g.first } }
            val res = probeAll(tagged.map { it.second }, acc, fr, NAT64_BASES, "scan-nat64.json", "xray-bpb-nat64-scan", r.lines, stop, deadline(win, System.currentTimeMillis() - t0),
                if (early == null) null else groupOf, early)
            r.ms = System.currentTimeMillis() - t0
            if (res == null) return r
            val at = System.currentTimeMillis() / 1000
            for (g in todo) {
                val mine = tagged.indices.filter { tagged[it].first == g.first }.map { res[it] }
                val o = Outcome(acc).apply { netKey = nat64NetKey(uplinkId, g.first); ranked = BpbWarp.rank(mine); scanned = tagged.count { it.first == g.first }; ms = r.ms }
                r.byCc[g.first] = o; onGateway?.invoke(g.first, o)
                synchronized(r.lines) { r.lines.add("BPB-Warp-Scanner NAT64 ${g.first}: ${o.scanned} endpoints in ${g.second}/96, ${o.ranked.size} answered" +
                    (if (o.ranked.isNotEmpty()) " → best " + o.ranked.take(3).joinToString(", ") { "${it.endpoint} ${it.latency} ms/${"%.1f".format(java.util.Locale.US, it.loss)}%" } else " → none (engine scans by itself)") +
                    " — ${"%.1f".format(java.util.Locale.US, r.ms / 1000.0)} s") }
                if (o.ranked.isNotEmpty()) try { cacheFile(o.netKey).writeText(formatCache(acc, o.ranked, at)) } catch (_: Exception) { }
            }
            return r
        } finally { try { slot?.close() } catch (_: Exception) { } }
    }
}
