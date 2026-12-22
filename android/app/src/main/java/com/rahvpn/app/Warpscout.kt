package com.rahvpn.app

import java.io.File
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.concurrent.thread

/**
 * 0.12.0 اندروید (پورت Warpscout.cs ویندوز): نشانی‌های MASQUE (HTTP/2) وارپ از **warpscout** (https://github.com/vernette/warpscout،
 * v0.19.0، commit 2ffee8fe30466cd08e3e4a840df8b4252ef9b287، MIT، © 2026 Nikita S.؛ assets/licenses/warpscout.*). منطق محض — آزمون WarpscoutTest.
 * همان تنظیمات ویندوز: register یک بار در فایل حساب خودمان؛ scan -p masque-h2 -P (داده باید واقعاً از تونل رد شود)، -masque-attempts 3،
 * -t 2، -jt 14، SNI اول همان SNI MASQUE خود aether (www.cloudflare.com؛ SNI پیش‌فرض warpscout در ایران reset می‌شود)، و اگر هیچ چیز
 * رد نشد find-sni پشت صحنه؛ NAT64 با -target (دو ‎/24 MASQUE داخل ‎/96 هر دروازه). تونل همچنان aether است (--peer و --masque-sni).
 */
object WarpscoutPlan {
    const val VERSION = "0.19.0"; const val COMMIT = "2ffee8fe30466cd08e3e4a840df8b4252ef9b287"
    const val PROTO = "masque-h2"
    const val DEFAULT_SNI = "www.cloudflare.com"
    const val WARPSCOUT_DEFAULT_SNI = "consumer-masque.cloudflareclient.com"
    const val TIMEOUT_SEC = 2; const val ATTEMPTS = 3; const val JOBS = 14
    const val NAT64_SAMPLE = 1
    val NAT64_EMBEDDED = arrayOf("a29f:c600/120", "a29f:c700/120")
    fun sampleFor(totalSec: Int) = if (totalSec == 0) 5 else if (totalSec <= 20) 1 else 2
    fun targets(sample: Int) = 2 * sample * 7
    const val BATCH_MS = 8000
    fun waitMs(totalSec: Int) = 5000 + (targets(sampleFor(totalSec)) + JOBS - 1) / JOBS * BATCH_MS + 2000
    fun scanCapMs(totalSec: Int) = waitMs(totalSec) + 30000
    const val REGISTER_CAP_MS = 45000; const val FIND_SNI_CAP_MS = 150000

    fun isKey(key: String?) = key != null && (key == "masque4" || key.startsWith("masque-nat64-"))
    fun scanKey(key: String) = "warpscout-$key"
    private val NAT64_CC = Regex("nat64-([a-z0-9]+)$")
    private fun has(args: String, flag: String) = " $args ".contains(" $flag ")

    /**
     * کلید warpscout یک روش (null = هیچ): هر روش aether که پرش MASQUE روی HTTP/2 دارد و نشانی اسکن‌شده می‌گیرد — masque،
     * masque-nat64-<cc>، hybrid-masque، warp-psiphon و mim (پرش بیرونی). نه: QUIC، WARP از داخل Psiphon یا کانفیگ رایگان، WireGuard.
     */
    fun key(name: String, args: String): String? {
        if (args.isEmpty() || has(args, "--psiphon-reverse") || has(args, "--psiphon-only") || has(args, "--upstream")) return null
        if (has(args, "--gool-classic") || has(args, "--gool") || has(args, "--wg")) return null
        val h2 = has(args, "--h2")
        if (has(args, "--mim")) return if (h2 && !has(args, "--mim-outer")) "masque4" else null
        if (!has(args, "--masque") || !h2) return null
        val m = NAT64_CC.find(name)
        return if (m != null) (if (args.contains("--peer ")) "masque-nat64-" + m.groupValues[1] else null) else if (!args.contains("--peer ")) "masque4" else null
    }

    /** آرگومان‌های aether روی نشانی warpscout: --peer (یا جایگزینی --peer NAT64، یا --mim-outer) + SNI اثبات‌شده (--masque-sni). */
    fun engineArgs(name: String, args: String, key: String?, endpoint: String?, sni: String?): String? {
        if (endpoint == null || !validEndpoint(endpoint) || !isKey(key) || !validSni(sni) || args.contains("--masque-sni") || key(name, args) != key) return null
        val inj = when {
            has(args, "--mim") -> "$args --mim-outer $endpoint"
            args.contains("--peer ") -> args.replace(Regex("--peer\\s+\\S+"), "--peer $endpoint")
            else -> "$args --peer $endpoint"
        }
        return "$inj --masque-sni $sni"
    }

    fun q(path: String) = path
    fun registerArgs(account: String) = listOf("register", "-a", account)
    fun scanArgs(account: String, sni: String, sample: Int, targets: String? = null): List<String> {
        val l = arrayListOf("scan", "-p", PROTO, "-P", "-stream-json", "-no-report", "-a", account, "-masque-sni", sni, "-masque-attempts", "$ATTEMPTS", "-t", "$TIMEOUT_SEC", "-jt", "$JOBS")
        if (targets != null) { l.add("-target"); l.add(targets) }
        l.add("-n"); l.add("$sample")
        return l
    }
    fun findSniArgs(account: String) = listOf("find-sni", "-p", PROTO, "-plain", "-a", account)
    fun nat64Targets(prefix: String) = NAT64_EMBEDDED.joinToString(",") { prefix + it }

    private val DOMAIN = Regex("^(?=.{1,253}$)([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\\.)+[A-Za-z]{2,63}$")
    fun validSni(s: String?) = !s.isNullOrEmpty() && DOMAIN.matches(s)
    /** «ip:port» یا «[v6]:port». */
    fun validEndpoint(e: String?): Boolean {
        if (e.isNullOrEmpty()) return false
        val m = Regex("^(?:\\[([0-9a-fA-F:.]+)]|(\\d{1,3}(?:\\.\\d{1,3}){3})):(\\d{1,5})$").find(e) ?: return false
        val p = m.groupValues[3].toInt(); if (p !in 1..65535) return false
        val v4 = m.groupValues[2]; if (v4.isNotEmpty() && v4.split('.').any { it.toInt() > 255 }) return false
        return true
    }

    /** خروجی find-sni: فرمان آمادهٔ «warpscout scan -proto masque-h2 [-masque-sni X]»؛ بی -masque-sni = پیش‌فرض warpscout برنده شد. */
    fun parseFindSni(stdout: String?): String? {
        if (stdout.isNullOrEmpty()) return null
        val clean = stdout.replace(Regex("\u001b\\[[0-9;]*[A-Za-z]"), "")
        for (line in clean.split('\n').map { it.trim() }.asReversed()) {
            val m = Regex("\\bscan -proto " + Regex.escape(PROTO) + "(?: -masque-sni (\\S+))?$").find(line) ?: continue
            val sni = m.groups[1]?.value ?: WARPSCOUT_DEFAULT_SNI
            return if (validSni(sni)) sni else null
        }
        return null
    }

    class Ep(val endpoint: String, val tunPingMs: Double = -1.0, val lossPct: Double = -1.0, val node: String? = null, val torn: Boolean = false) {
        override fun toString() = endpoint + (if (tunPingMs >= 0) " ${"%.0f".format(java.util.Locale.US, tunPingMs)} ms" else "") + (if (lossPct >= 0) "/${"%.1f".format(java.util.Locale.US, lossPct)}%" else "") + (node?.let { " $it" } ?: "")
    }
    class ScanResult(val proto: String?, val total: Int, val workingCount: Int, val best: String?, val working: List<Ep>, val tornCount: Int) {
        /** نشانی‌ها برای موتور، بهترین اول: «best» بعد بقیهٔ working به ترتیب warpscout (torn هرگز). */
        val ranked: List<String> get() {
            val l = ArrayList<String>()
            if (best != null && working.any { it.endpoint == best }) l.add(best)
            for (w in working) if (!w.torn && w.endpoint !in l) l.add(w.endpoint)
            return l
        }
    }

    const val EARLY_ENDPOINTS = 3
    fun earlyReady(passed: Int, pastDeadline: Boolean) = passed >= EARLY_ENDPOINTS || pastDeadline && passed > 0
    private fun epOf(o: Map<*, *>): Ep? {
        val e = o["endpoint"] as? String ?: return null
        if (!validEndpoint(e)) return null
        return Ep(e, (o["tun_ping_ms"] as? Double) ?: -1.0, (o["loss_pct"] as? Double) ?: -1.0, o["node"] as? String, o["torn"] == true)
    }
    /** یک سطر «scan -stream-json»: رویداد «endpoint» = نشانی‌ای که آزمون تونلش رد شد؛ null = هر سطر دیگر. */
    fun parseEndpointEvent(line: String?): Ep? {
        if (line.isNullOrBlank() || !line.contains("\"endpoint\"")) return null
        return try {
            val d = MiniJson.parse(line.trim()) as? Map<*, *> ?: return null
            if (d["event"] != "endpoint") return null
            epOf(d["endpoint"] as? Map<*, *> ?: return null)
        } catch (_: Exception) { null }
    }
    fun earlyRanked(passed: List<Ep>): List<String> = passed.filter { !it.torn }.withIndex()
        .sortedWith(compareBy<IndexedValue<Ep>> { if (it.value.tunPingMs < 0) Double.MAX_VALUE else it.value.tunPingMs }.thenBy { it.index }).map { it.value.endpoint }.distinct()

    /** «scan -json» (schema warpscout-v1، نسخهٔ ۱) یا رویداد «done» از «scan -stream-json». null = هیچ‌کدام. */
    fun parseScan(json: String?): ScanResult? {
        if (json.isNullOrBlank()) return null
        var root: Any? = null
        for (line in json.split('\n').asReversed()) {
            if (!line.contains("\"done\"")) continue
            try { val ev = MiniJson.parse(line.trim()) as? Map<*, *>; if (ev != null && ev["event"] == "done" && ev.containsKey("result")) { root = ev["result"]; break } } catch (_: Exception) { }
        }
        if (root == null) root = try { val i = json.indexOf('{'); if (i < 0) return null; MiniJson.parse(json.substring(i)) } catch (_: Exception) { return null }
        val d = root as? Map<*, *> ?: return null
        if ((d["version"] as? Double) != 1.0) return null
        val working = (d["working"] as? List<*>)?.mapNotNull { (it as? Map<*, *>)?.let { m -> epOf(m) } } ?: emptyList()
        var best = d["best"] as? String; if (best != null && !validEndpoint(best)) best = null
        return ScanResult(d["proto"] as? String, (d["total"] as? Double)?.toInt() ?: 0, (d["working_count"] as? Double)?.toInt() ?: 0, best, working, (d["torn"] as? List<*>)?.size ?: 0)
    }
}

/**
 * 0.12.0 اندروید (پورت WarpscoutScan.cs ویندوز): اجرای اسکن MASQUE با warpscout (libwarpscout.so). حساب یک بار ثبت می‌شود؛ یک scan برای
 * هر کلید، همه با هم؛ نتیجه برای هر شبکه و هر کلید ۷ روز در حافظه؛ SNI هر شبکه. هر پروسه سر سقفش بسته می‌شود. هر شکست = بی‌نتیجه
 * برای آن کلید → موتور خودش اسکن می‌کند (aether، مثل قبل).
 */
object WarpscoutScan {
    const val CACHE_MAX_AGE_SEC = 7 * 86400L; const val CACHE_KEEP = 10
    class Exec(var exit: Int = -1, var out: String = "", var err: String = "", var timedOut: Boolean = false)
    @Volatile var dir: File = File(System.getProperty("java.io.tmpdir"), "warpscout")
    /** مسیر libwarpscout.so (null = نیست). */
    @Volatile var exe: String? = null
    /** اجرای warpscout (argv، سقف ms، stop، هر سطر stdout) تا پایان. آزمون: جعلی. */
    @Volatile var run: (List<String>, Int, () -> Boolean, ((String) -> Unit)?) -> Exec = ::runProcess

    fun runProcess(argv: List<String>, capMs: Int, stop: () -> Boolean, onLine: ((String) -> Unit)?): Exec {
        val r = Exec()
        val e = exe ?: return r
        dir.mkdirs()
        val pb = ProcessBuilder(listOf(e) + argv).directory(dir)
        pb.environment()["NO_COLOR"] = "1"; pb.environment()["HOME"] = dir.path
        val p = try { pb.start() } catch (_: Exception) { return r }
        try { p.outputStream.close() } catch (_: Exception) { }
        val so = StringBuilder(); val se = StringBuilder()
        val t1 = thread(isDaemon = true, name = "ws-out") { try { p.inputStream.bufferedReader().forEachLine { synchronized(so) { so.append(it).append('\n') }; try { onLine?.invoke(it) } catch (_: Exception) { } } } catch (_: Exception) { } }
        val t2 = thread(isDaemon = true, name = "ws-err") { try { p.errorStream.bufferedReader().forEachLine { synchronized(se) { se.append(it).append('\n') } } } catch (_: Exception) { } }
        val end = System.currentTimeMillis() + capMs
        while (true) {
            if (p.waitFor(100, TimeUnit.MILLISECONDS)) break
            if (stop() || System.currentTimeMillis() >= end) { r.timedOut = true; p.destroy(); if (!p.waitFor(2, TimeUnit.SECONDS)) p.destroyForcibly(); break }
        }
        t1.join(2000); t2.join(500)
        r.exit = try { p.exitValue() } catch (_: Exception) { -1 }
        r.out = synchronized(so) { so.toString() }; r.err = synchronized(se) { se.toString() }
        return r
    }

    val accountFile get() = File(dir, "warpscout-account.json")
    private fun cacheFile(netKey: String) = File(dir, "$netKey.txt")
    fun netKey(uplinkId: String?) = BpbWarpScan.netKey(uplinkId)

    class Cache { var sni: String? = null; val rows = ArrayList<Triple<String, String, Long>>() }
    fun parseCache(text: String?): Cache {
        val c = Cache()
        for (raw in (text ?: "").split('\n')) {
            val l = raw.trim()
            if (l.startsWith("sni=")) { val s = l.substring(4); if (WarpscoutPlan.validSni(s)) c.sni = s; continue }
            val p = l.split('|')
            if (p.size == 3 && WarpscoutPlan.isKey(p[0]) && WarpscoutPlan.validEndpoint(p[1])) p[2].toLongOrNull()?.let { c.rows.add(Triple(p[0], p[1], it)) }
        }
        return c
    }
    fun formatCache(c: Cache) = (c.sni?.let { "sni=$it\n" } ?: "") + c.rows.joinToString("\n") { "${it.first}|${it.second}|${it.third}" }
    fun fresh(c: Cache, key: String, now: Long) = c.rows.filter { it.first == key && now - it.third <= CACHE_MAX_AGE_SEC }.map { it.second }
    fun put(c: Cache, key: String, ranked: List<String>, now: Long) { c.rows.removeAll { it.first == key }; c.rows.addAll(ranked.take(CACHE_KEEP).map { Triple(key, it, now) }) }

    private val fileLock = Any()
    private fun load(netKey: String): Cache = synchronized(fileLock) { try { val f = cacheFile(netKey); if (f.exists()) parseCache(f.readText()) else Cache() } catch (_: Exception) { Cache() } }
    private fun save(netKey: String, c: Cache) = synchronized(fileLock) { try { dir.mkdirs(); cacheFile(netKey).writeText(formatCache(c)) } catch (_: Exception) { } }
    private fun update(netKey: String, change: (Cache) -> Unit) = synchronized(fileLock) { val c = load(netKey); change(c); save(netKey, c) }
    /** نشانی‌های این کلید روی این شبکه جواب ندادند: اتصال بعدی دوباره اسکن می‌کند (SNI شبکه می‌ماند). */
    fun forget(uplinkId: String?, key: String): Boolean { var had = false; update(netKey(uplinkId)) { c -> had = c.rows.any { it.first == key }; c.rows.removeAll { it.first == key } }; return had }
    fun sniFor(uplinkId: String?) = load(netKey(uplinkId)).sni ?: WarpscoutPlan.DEFAULT_SNI

    class KeyResult(val key: String, val ranked: List<String>, val fromCache: Boolean = false, val sni: String? = null) { val best get() = ranked.firstOrNull() }
    class Outcome { var sni: String = WarpscoutPlan.DEFAULT_SNI; var netKey = ""; val keys = HashMap<String, KeyResult>(); val lines = ArrayList<String>(); var sniSearch: Thread? = null
        fun forKey(key: String?): KeyResult? = key?.let { keys[it] }?.takeIf { it.ranked.isNotEmpty() } }

    /** یک کار اسکن: کلید و ‎-target آن (null = استخرهای IPv4 masque-h2 خود warpscout). */
    fun jobs(keys: Collection<String>, nat64: List<Pair<String, String>>): List<Pair<String, String?>> {
        val l = ArrayList<Pair<String, String?>>()
        for (k in keys.filter { WarpscoutPlan.isKey(it) }.distinct().sorted()) {
            if (k == "masque4") { l.add(k to null); continue }
            val cc = k.removePrefix("masque-nat64-")
            nat64.firstOrNull { it.first == cc }?.let { l.add(k to WarpscoutPlan.nat64Targets(it.second)) }
        }
        return l
    }

    private val sniSearching = AtomicBoolean(false)
    private fun tail(s: String): String { val l = s.split('\n').map { it.trim() }.lastOrNull { it.isNotEmpty() } ?: ""; return l.take(160) }

    fun ensureAccount(o: Outcome, stop: () -> Boolean): Boolean {
        if (accountFile.exists()) return true
        dir.mkdirs()
        val r = run(WarpscoutPlan.registerArgs(accountFile.path), WarpscoutPlan.REGISTER_CAP_MS, stop, null)
        val ok = accountFile.exists()
        synchronized(o) { o.lines.add(if (ok) "warpscout: new WARP account (MASQUE device) registered for scanning"
            else "warpscout: registration failed (exit ${r.exit}${if (r.timedOut) ", timed out" else ""}: ${tail(r.err)}) — MASQUE engines scan by themselves") }
        return ok
    }

    /** کل گام warpscout یک مسابقه: حساب → برای هر کلید حافظهٔ این شبکه یا اسکن (همه با هم) → حافظه. */
    fun scan(uplinkId: String?, jobs: List<Pair<String, String?>>, sample: Int, capMs: Int, freshScan: Boolean, v6: Boolean, stop: () -> Boolean,
             turn: (() -> AutoCloseable?)? = null, onKey: ((KeyResult) -> Unit)? = null, window: (() -> Int?)? = null): Outcome {
        val o = Outcome(); o.netKey = netKey(uplinkId)
        val cache = load(o.netKey)
        o.sni = cache.sni ?: WarpscoutPlan.DEFAULT_SNI
        val now = System.currentTimeMillis() / 1000
        val toScan = ArrayList<Pair<String, String?>>()
        for (j in jobs) {
            val hit = if (freshScan) emptyList() else fresh(cache, j.first, now)
            if (hit.isNotEmpty()) { val kc = KeyResult(j.first, hit, true, o.sni); o.keys[j.first] = kc; onKey?.invoke(kc); o.lines.add("warpscout ${j.first}: ${hit.size} endpoints from this network's last scan (no scan) → ${hit[0]} (SNI ${o.sni})") }
            else toScan.add(j)
        }
        if (toScan.isEmpty()) return o
        if (exe == null) { o.lines.add("warpscout: libwarpscout.so missing — MASQUE engines scan by themselves"); return o }
        if (!ensureAccount(o, stop)) return o
        val runJobs = toScan.filter { it.second == null || v6 }
        if (runJobs.size < toScan.size) o.lines.add("warpscout: no IPv6 — MASQUE over NAT64 not scanned")
        var noneAnywhere = false
        val slot = if (turn == null || runJobs.isEmpty()) null else turn()
        try {
            val win = window?.invoke(); val w0 = System.currentTimeMillis()
            val ts = runJobs.map { j -> thread(isDaemon = true, name = "warpscout-${j.first}") {
                val js = System.currentTimeMillis()
                val passed = ArrayList<WarpscoutPlan.Ep>(); var sent = false; var past = false; var over = false; val gl = Any()
                fun check() {
                    val ek: KeyResult
                    synchronized(gl) {
                        if (onKey == null || win == null || sent || over || !WarpscoutPlan.earlyReady(passed.count { !it.torn }, past)) return
                        sent = true; ek = KeyResult(j.first, WarpscoutPlan.earlyRanked(passed), false, o.sni)
                    }
                    synchronized(o) { o.lines.add("warpscout ${j.first}: ${ek.ranked.size} endpoints passed data by ${"%.1f".format(java.util.Locale.US, (System.currentTimeMillis() - js) / 1000.0)} s → to the engine now (${ek.best}; the scan goes on for this network's cache)") }
                    try { onKey?.invoke(ek) } catch (_: Exception) { }
                }
                if (win != null) thread(isDaemon = true, name = "ws-window") {
                    val end = w0 + win; while (!stop() && System.currentTimeMillis() < end) Thread.sleep(50)
                    if (!stop()) { synchronized(gl) { past = true }; check() }
                }
                val r = run(WarpscoutPlan.scanArgs(accountFile.path, o.sni, if (j.second == null) sample else WarpscoutPlan.NAT64_SAMPLE, j.second), capMs, stop) { line ->
                    val ep = WarpscoutPlan.parseEndpointEvent(line)
                    if (ep != null && !ep.torn) { synchronized(gl) { passed.add(ep) }; check() }
                }
                val early = synchronized(gl) { over = true; sent }
                val res = WarpscoutPlan.parseScan(r.out)
                val kr = KeyResult(j.first, res?.ranked ?: emptyList(), false, o.sni)
                synchronized(o) {
                    o.keys[j.first] = kr
                    val sec = "%.1f".format(java.util.Locale.US, (System.currentTimeMillis() - js) / 1000.0)
                    if (res == null) o.lines.add("warpscout ${j.first}: no result (exit ${r.exit}${if (r.timedOut) ", killed at its cap" else ""}: ${tail(r.err)}) — $sec s")
                    else o.lines.add("warpscout ${j.first} (${WarpscoutPlan.PROTO}, SNI ${o.sni}, -P): ${res.total} endpoints, ${res.workingCount} passed data, ${res.tornCount} torn down" +
                        (if (kr.ranked.isNotEmpty()) " → best " + res.working.filter { it.endpoint in kr.ranked.take(3) }.sortedBy { kr.ranked.indexOf(it.endpoint) }.joinToString(", ") else " → none (engine scans by itself)") + " — $sec s")
                    if (j.first == "masque4" && res != null && res.total > 0 && kr.ranked.isEmpty()) noneAnywhere = true
                }
                if (kr.ranked.isNotEmpty()) update(o.netKey) { c -> put(c, j.first, kr.ranked, System.currentTimeMillis() / 1000) }
                if (!early) onKey?.invoke(kr)
            } }
            ts.forEach { it.join() }
        } finally { try { slot?.close() } catch (_: Exception) { } }
        // README warpscout «If nothing works» → MASQUE: SNI که از DPI این شبکه رد شود (پشت صحنه؛ اتصال بعدی از آن استفاده می‌کند)
        if (noneAnywhere && sniSearching.compareAndSet(false, true)) {
            o.lines.add("warpscout: no MASQUE endpoint passed with SNI ${o.sni} → find-sni -p ${WarpscoutPlan.PROTO} in the background (the next connect uses what it finds)")
            o.sniSearch = thread(isDaemon = true, name = "ws-findsni") {
                try {
                    val r = run(WarpscoutPlan.findSniArgs(accountFile.path), WarpscoutPlan.FIND_SNI_CAP_MS, { false }, null)
                    WarpscoutPlan.parseFindSni(r.out)?.let { sni -> update(o.netKey) { c -> c.sni = sni; c.rows.clear() } }
                } catch (_: Exception) { } finally { sniSearching.set(false) }
            }
        }
        return o
    }
}
