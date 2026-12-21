package com.rahvpn.app

import java.io.File
import java.net.HttpURLConnection
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.URL
import java.security.SecureRandom
import java.util.Random
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.Semaphore
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Runtime of the BPB-Warp-Scanner port (logic and attribution in [BpbWarp]) — Android port of Windows BpbWarpScan.cs. Replaces aether's
 * own WireGuard scan («--scan turbo») for «wg», «hybrid-wg» and WireGuard over NAT64. Runs before the tunnel is up (BPB: «disconnect your VPN
 * before scanning»; on Android the app's uid is outside its own VPN anyway). Results are cached per network (NetWatch.scanNetKey) for
 * [CACHE_MAX_AGE_SEC]: a cached network connects with no scan. A new scan — with a NEW WARP registration, as BPB does — runs when the network
 * has no fresh result, after a failed race (Candidate.freshScan) or after the cached endpoints failed ([forget]).
 * No Android classes: runs in JVM unit tests with a fake xray / registration API / generate_204.
 */
object BpbScan {
    const val CACHE_MAX_AGE_SEC = 7L * 24 * 3600
    const val CACHE_KEEP = 10
    val PLAIN_BASES = intArrayOf(31080, 41080, 51080, 36080)
    /** The NAT64 scan runs at the same time as the plain one (own xray) → its own port ranges (plain ≤ 1000 ports). */
    val NAT64_BASES = intArrayOf(33080, 43080, 53080, 38080)

    /** Starts xray (argv, log file) and returns a handle that kills it. The service may replace it (tests: a fake xray). */
    @Volatile var start: (List<String>, File) -> AutoCloseable = { argv, log ->
        // API 24/25 safe (Api24Proc): no ProcessBuilder.redirectOutput / Process.waitFor(timeout) / destroyForcibly (all API 26)
        val p = ProcessBuilder(argv).redirectErrorStream(true).start()
        try { p.outputStream.close() } catch (_: Exception) { }
        Api24Proc.drain(p.inputStream, java.io.FileOutputStream(log))
        AutoCloseable { Api24Proc.kill(p) }
    }

    class Outcome {
        var account: BpbWarp.Account? = null
        var ranked: List<BpbWarp.Result> = emptyList()
        val lines = ArrayList<String>()
        var fromCache = false; var ms = 0L; var scanned = 0; var netKey = ""
        val usable get() = account != null && ranked.isNotEmpty()
        val endpoints get() = ranked.map { it.endpoint }
    }

    fun netKey(id: String?): String {
        val k = (id ?: "").filter { it.isLetterOrDigit() && it.code < 128 || it == '-' }
        return if (k.isEmpty()) "default" else k.take(64)
    }
    fun nat64NetKey(id: String?, cc: String) = netKey(id) + "-nat64-" + cc.filter { it.isLetterOrDigit() }
    private fun cacheFile(dir: File, key: String) = File(dir, "$key.txt")

    // ── cache: account lines, then «at=unix», then «ep=endpoint|ms|loss» ──
    fun formatCache(a: BpbWarp.Account, ranked: List<BpbWarp.Result>, at: Long): String =
        a.save() + "\nat=" + at + "\n" + ranked.take(CACHE_KEEP).joinToString("\n") { "ep=" + it.endpoint + "|" + it.latency + "|" + String.format(java.util.Locale.US, "%.1f", it.loss) }

    fun parseCache(text: String?, now: Long): Outcome? {
        if (text.isNullOrEmpty()) return null
        val lines = text.split('\n')
        val a = BpbWarp.Account.load(lines.filter { !it.startsWith("ep=") && !it.startsWith("at=") }.joinToString("\n")) ?: return null
        val at = lines.firstOrNull { it.startsWith("at=") }?.substring(3)?.trim()?.toLongOrNull() ?: return null
        if (now - at > CACHE_MAX_AGE_SEC) return null
        val r = ArrayList<BpbWarp.Result>()
        for (l in lines.filter { it.startsWith("ep=") }) {
            val p = l.substring(3).trim().split('|')
            val ms = p.getOrNull(1)?.toLongOrNull() ?: continue
            r.add(BpbWarp.Result(p[0], ms, p.getOrNull(2)?.toDoubleOrNull() ?: 0.0))
        }
        if (r.isEmpty()) return null
        return Outcome().apply { account = a; ranked = r; fromCache = true }
    }

    /** The cached endpoints of this network (or of one NAT64 gateway on it: key from [nat64NetKey]) failed: the next connect scans again. */
    fun forget(dir: File, key: String): Boolean = try { val f = cacheFile(dir, key); f.exists() && f.delete() } catch (_: Exception) { false }

    fun cached(dir: File, key: String, now: Long = System.currentTimeMillis() / 1000): Outcome? =
        try { val f = cacheFile(dir, key); if (f.exists()) parseCache(f.readText(), now)?.also { it.netKey = key } else null } catch (_: Exception) { null }

    /** Last registration (any network) — used only if a new registration fails, so a scan can still run. */
    private fun accountFile(dir: File) = File(dir, "last-account.txt")

    // ── BPB warp.go: register a new WARP account ──
    fun register(url: String = BpbWarp.REG_URL, timeoutMs: Int = 5000): BpbWarp.Account? {
        val priv = ByteArray(32).also { SecureRandom().nextBytes(it) }
        val cl = X25519.clamp(priv)
        val pub = B64.encode(X25519.publicKey(cl)); val privB = B64.encode(cl)
        val c = URL(url).openConnection(java.net.Proxy.NO_PROXY) as HttpURLConnection
        try {
            c.connectTimeout = timeoutMs; c.readTimeout = timeoutMs; c.requestMethod = "POST"; c.doOutput = true
            c.setRequestProperty("User-Agent", BpbWarp.REG_USER_AGENT); c.setRequestProperty("Content-Type", "application/json; charset=utf-8")
            c.outputStream.use { it.write(BpbWarp.regBody(pub, System.currentTimeMillis()).toByteArray(Charsets.UTF_8)) }
            if (c.responseCode >= 400) return null
            return BpbWarp.parseReg(c.inputStream.bufferedReader().readText(), privB)
        } finally { c.disconnect() }
    }

    // ── BPB network.go checkNetworkStats(): 100 × HEAD, 5 at once, capped at NET_TEST_CAP_MS ──
    fun network(url: String = "http://" + BpbWarp.NET_TEST_HOST + BpbWarp.NET_TEST_PATH): BpbWarp.NetStats {
        val lat = LongArray(BpbWarp.NET_TEST_COUNT) { -1 }
        val end = System.currentTimeMillis() + BpbWarp.NET_TEST_CAP_MS
        val pool = Executors.newFixedThreadPool(BpbWarp.NET_TEST_CONCURRENCY) { r -> Thread(r, "bpb-net").apply { isDaemon = true } }
        val done = CountDownLatch(lat.size)
        for (i in lat.indices) pool.execute {
            try {
                val left = (end - System.currentTimeMillis()).toInt()
                if (left > 0) {
                    val t0 = System.nanoTime()
                    val c = URL(url).openConnection(java.net.Proxy.NO_PROXY) as HttpURLConnection
                    try {
                        val to = minOf(left, BpbWarp.NET_TEST_TIMEOUT_MS); c.connectTimeout = to; c.readTimeout = to; c.requestMethod = "HEAD"
                        if (c.responseCode == 204 && System.currentTimeMillis() <= end) lat[i] = (System.nanoTime() - t0) / 1_000_000
                    } finally { try { c.inputStream.close() } catch (_: Exception) { } }
                }
            } catch (_: Exception) { } finally { done.countDown() }
        }
        try { done.await(BpbWarp.NET_TEST_CAP_MS + 1500L, TimeUnit.MILLISECONDS) } catch (_: InterruptedException) { }
        pool.shutdownNow()
        return BpbWarp.network(synchronized(lat) { lat.toList() })
    }

    /** One real-delay try: HEAD http://www.gstatic.com/generate_204 through the HTTP inbound (BPB: 2 s, 204 only). ms or -1. */
    fun probe(port: Int, host: String = BpbWarp.PROBE_HOST, path: String = BpbWarp.PROBE_PATH, timeoutMs: Int = BpbWarp.PROBE_TIMEOUT_MS): Long {
        val t0 = System.nanoTime(); val end = System.currentTimeMillis() + timeoutMs
        return try {
            Socket().use { s ->
                s.connect(InetSocketAddress(InetAddress.getByName("127.0.0.1"), port), timeoutMs)
                s.getOutputStream().write(BpbWarp.proxyHead(host, path))
                val i = s.getInputStream(); val buf = ByteArray(256); var n = 0
                while (n < buf.size) {
                    val left = (end - System.currentTimeMillis()).toInt(); if (left <= 0) return -1
                    s.soTimeout = left
                    val k = i.read(buf, n, buf.size - n); if (k <= 0) break; n += k
                    if ((0 until n).any { buf[it] == '\n'.code.toByte() }) break
                }
                val line = String(buf, 0, n, Charsets.US_ASCII).split('\n')[0]
                if (BpbWarp.is204(line) && System.currentTimeMillis() <= end) (System.nanoTime() - t0) / 1_000_000 else -1
            }
        } catch (_: Exception) { -1 }
    }

    fun freeBase(count: Int, bases: IntArray): Int {
        for (b in bases) {
            if (b + count >= 65535) continue
            val ok = intArrayOf(b, b + count / 2, b + count - 1).all { p -> try { ServerSocket(p, 1, InetAddress.getByName("127.0.0.1")).close(); true } catch (_: Exception) { false } }
            if (ok) return b
        }
        return bases[0]
    }

    private fun waitListening(port: Int, maxMs: Long, cancelled: () -> Boolean): Boolean {
        val end = System.currentTimeMillis() + maxMs
        while (System.currentTimeMillis() < end && !cancelled()) {
            try { Socket().use { it.connect(InetSocketAddress("127.0.0.1", port), 200); return true } } catch (_: Exception) { }
            Thread.sleep(100)
        }
        return false
    }

    /** BPB's per-scan start: a NEW WARP registration ∥ the network test (tries 3/5/7). Last registration if the API fails. */
    private fun prepare(dir: File, lines: MutableList<String>, regUrl: String, netUrl: String?): Pair<BpbWarp.Account?, BpbWarp.NetStats> {
        var reg: BpbWarp.Account? = null
        val rt = Thread({ reg = try { register(regUrl) } catch (_: Exception) { null } }, "bpb-reg").apply { isDaemon = true; start() }
        val net = try { if (netUrl != null) network(netUrl) else network() } catch (_: Exception) { BpbWarp.network(emptyList()) }
        rt.join(8000)
        var acc = reg; val newReg = acc != null
        if (acc != null) try { accountFile(dir).writeText(acc.save()) } catch (_: Exception) { }
        else acc = try { BpbWarp.Account.load(accountFile(dir).takeIf { it.exists() }?.readText()) } catch (_: Exception) { null }
        lines.add("BPB-Warp-Scanner: network ${net.verdict} (median ${net.median} ms, jitter ${"%.1f".format(java.util.Locale.US, net.jitter)} ms, loss ${"%.0f".format(java.util.Locale.US, net.loss)}% of ${net.total}) → ${net.retries} tries per endpoint" +
            if (newReg) " • new WARP registration" else if (acc != null) " • WARP registration failed → last registration" else " • WARP registration failed")
        return acc to net
    }

    /** One xray with every endpoint (BPB buildConfig), real-delay tries on BPB's schedule; scores per endpoint; null if xray did not start. */
    private fun probeAll(dir: File, xray: String, eps: List<String>, acc: BpbWarp.Account, retries: Int, bases: IntArray, cfgName: String, logName: String,
                         lines: MutableList<String>, cancelled: () -> Boolean, probePortFor: ((Int) -> Int)?): Array<BpbWarp.Result?>? {
        val basePort = freeBase(eps.size, bases)
        val cfg = File(dir, cfgName); cfg.writeText(BpbWarp.scanConfig(eps, acc, true, basePort))
        val res = arrayOfNulls<BpbWarp.Result>(eps.size)
        var xr: AutoCloseable? = null
        val sched = Executors.newScheduledThreadPool(2) { r -> Thread(r, "bpb-sched").apply { isDaemon = true } }
        val pool = Executors.newCachedThreadPool { r -> Thread(r, "bpb-probe").apply { isDaemon = true } }
        try {
            xr = start(listOf(xray, "run", "-c", cfg.path), File(dir, "$logName.log"))
            if (!waitListening(probePortFor?.invoke(basePort) ?: basePort, 5000, cancelled)) { lines.add("BPB-Warp-Scanner: xray did not start (log $logName.log)"); return null }
            val tries = Array(eps.size) { LongArray(retries) { -1 } }
            val done = CountDownLatch(eps.size * retries)
            val stop = AtomicBoolean(false)
            for (i in eps.indices) for (t in 0 until retries) {
                sched.schedule({
                    try {
                        pool.execute {
                            try { if (!stop.get()) tries[i][t] = probe(probePortFor?.invoke(basePort + i) ?: (basePort + i)) } finally { done.countDown() }
                        }
                    } catch (_: Exception) { done.countDown() }
                }, BpbWarp.startMs(i, t).toLong(), TimeUnit.MILLISECONDS)
            }
            val capMs = BpbWarp.startMs(eps.size, retries).toLong() + BpbWarp.PROBE_TIMEOUT_MS + 3000
            val end = System.currentTimeMillis() + capMs
            while (!done.await(200, TimeUnit.MILLISECONDS)) { if (cancelled() || System.currentTimeMillis() > end) { stop.set(true); break } }
            for (i in eps.indices) res[i] = BpbWarp.score(eps[i], synchronized(tries[i]) { tries[i].toList() })
        } finally {
            sched.shutdownNow(); pool.shutdownNow()
            try { xr?.close() } catch (_: Exception) { }
        }
        return res
    }

    /** The whole BPB scan: registration ∥ network test → one xray with all endpoints → real-delay tries on BPB's schedule → rank → cache. */
    fun run(dir: File, xray: String, netKey: String, count: Int, fresh: Boolean, regUrl: String = BpbWarp.REG_URL, netUrl: String? = null,
            probePortFor: ((Int) -> Int)? = null, cancelled: () -> Boolean = { false }): Outcome {
        val t0 = System.currentTimeMillis()
        if (!fresh) cached(dir, netKey)?.let { c ->
            c.ms = System.currentTimeMillis() - t0
            c.lines.add("BPB-Warp-Scanner: ${c.ranked.size} endpoints from this network's last scan (no scan) → best ${c.ranked[0].endpoint} (${c.ranked[0].latency} ms)")
            return c
        }
        val o = Outcome().apply { this.netKey = netKey }
        if (!File(xray).exists()) { o.lines.add("BPB-Warp-Scanner: xray missing — WireGuard falls back to the engine's own scan"); return o }
        dir.mkdirs()
        val (acc, net) = prepare(dir, o.lines, regUrl, netUrl)
        if (acc == null || cancelled()) { o.ms = System.currentTimeMillis() - t0; return o }
        o.account = acc
        val eps = BpbWarp.generate(count, Random())
        val res = probeAll(dir, xray, eps, acc, net.retries, PLAIN_BASES, "scan.json", "xray-bpb-scan", o.lines, cancelled, probePortFor)
        o.ms = System.currentTimeMillis() - t0
        if (res == null) return o
        o.ranked = BpbWarp.rank(res.toList()); o.scanned = eps.size
        o.lines.add("BPB-Warp-Scanner: ${eps.size} endpoints (noise ${BpbWarp.NOISE_TYPE} ${BpbWarp.NOISE_PACKET} B, ${BpbWarp.NOISE_DELAY} ms ×${BpbWarp.NOISE_COUNT}), ${o.ranked.size} answered" +
            (if (o.ranked.isNotEmpty()) " → best " + o.ranked.take(3).joinToString(", ") { "${it.endpoint} ${it.latency} ms/${"%.0f".format(java.util.Locale.US, it.loss)}%" } else " → none (engine scans by itself)") +
            " — ${"%.1f".format(java.util.Locale.US, o.ms / 1000.0)} s")
        if (o.ranked.isNotEmpty()) try { cacheFile(dir, netKey).writeText(formatCache(acc, o.ranked, System.currentTimeMillis() / 1000)) } catch (_: Exception) { }
        return o
    }

    /** BPB results of WireGuard over NAT64, one per gateway (country code). */
    class Nat64Outcome {
        val byCc = HashMap<String, Outcome>()
        val lines = ArrayList<String>()
        var ms = 0L
        fun forCc(cc: String?): Outcome? = cc?.let { byCc[it] }?.takeIf { it.usable }
    }

    /**
     * The BPB scan for WireGuard over NAT64 (Windows a97d4e6 RunNat64Async): same method as [run] with BPB's endpoints embedded in each gateway's
     * /96, interleaved over the gateways, one xray. Each gateway has its own cache on this network; only gateways without a fresh cache are scanned.
     * No IPv6 → nothing (NAT64 needs IPv6).
     */
    fun runNat64(dir: File, xray: String, netId: String?, gateways: List<Pair<String, String>>, perGateway: Int, fresh: Boolean, v6: Boolean,
                 regUrl: String = BpbWarp.REG_URL, netUrl: String? = null, probePortFor: ((Int) -> Int)? = null, cancelled: () -> Boolean = { false }): Nat64Outcome {
        val t0 = System.currentTimeMillis()
        val r = Nat64Outcome()
        val todo = ArrayList<Pair<String, String>>()
        for (g in gateways) {
            val c = if (fresh) null else cached(dir, nat64NetKey(netId, g.first))
            if (c != null) { r.byCc[g.first] = c; r.lines.add("BPB-Warp-Scanner NAT64 ${g.first}: ${c.ranked.size} endpoints from this network's last scan (no scan) → best ${c.ranked[0].endpoint} (${c.ranked[0].latency} ms)") }
            else todo.add(g)
        }
        if (todo.isEmpty()) { r.ms = System.currentTimeMillis() - t0; return r }
        if (!v6) { r.lines.add("BPB-Warp-Scanner NAT64: no IPv6 on this network — WireGuard over NAT64 not scanned"); r.ms = System.currentTimeMillis() - t0; return r }
        if (!File(xray).exists()) { r.lines.add("BPB-Warp-Scanner NAT64: xray missing — WireGuard over NAT64 falls back to the engine's own scan"); r.ms = System.currentTimeMillis() - t0; return r }
        dir.mkdirs()
        val (acc, net) = prepare(dir, r.lines, regUrl, netUrl)
        if (acc == null || cancelled()) { r.ms = System.currentTimeMillis() - t0; return r }
        val rnd = Random()
        val tagged = BpbPlan.interleave(todo.map { it.first to BpbWarp.generateNat64(it.second, perGateway, rnd) })
        val res = probeAll(dir, xray, tagged.map { it.second }, acc, net.retries, NAT64_BASES, "scan-nat64.json", "xray-bpb-nat64-scan", r.lines, cancelled, probePortFor)
        r.ms = System.currentTimeMillis() - t0
        if (res == null) return r
        val at = System.currentTimeMillis() / 1000
        for (g in todo) {
            val mine = tagged.indices.filter { tagged[it].first == g.first }.map { res[it] }
            val o = Outcome().apply { account = acc; netKey = nat64NetKey(netId, g.first); ranked = BpbWarp.rank(mine); scanned = mine.size; ms = r.ms }
            r.byCc[g.first] = o
            r.lines.add("BPB-Warp-Scanner NAT64 ${g.first}: ${o.scanned} endpoints in ${g.second}/96, ${o.ranked.size} answered" +
                (if (o.ranked.isNotEmpty()) " → best " + o.ranked.take(3).joinToString(", ") { "${it.endpoint} ${it.latency} ms/${"%.0f".format(java.util.Locale.US, it.loss)}%" } else " → none (engine scans by itself)") +
                " — ${"%.1f".format(java.util.Locale.US, r.ms / 1000.0)} s")
            if (o.ranked.isNotEmpty()) try { cacheFile(dir, o.netKey).writeText(formatCache(acc, o.ranked, at)) } catch (_: Exception) { }
        }
        return r
    }
}
