package com.rahvpn.app

import java.io.File
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Runtime of the warpscout MASQUE scan (settings and attribution in [WarpscoutPlan]) — Android port of Windows WarpscoutScan.cs (c7bede9).
 * Replaces aether's own MASQUE scan («--scan turbo») for every method with a MASQUE-over-HTTP/2 hop (WarpscoutPlan.key) when
 * nativeLibraryDir/libwarpscout.so exists:
 *   • account: `warpscout register` once into filesDir/warpscout/warpscout-account.json (retried next connect if it fails; never logged);
 *   • one `warpscout scan -p masque-h2 -P -json` per key, all at once (IPv4 pools; each NAT64 gateway with -target);
 *   • results cached per network (NetWatch.scanNetKey) for [CACHE_MAX_AGE_SEC], per key; a cached key connects with no scan;
 *     [forget] drops a key whose endpoint failed (engine never connected / route cut / no data);
 *   • SNI per network: WarpscoutPlan.DEFAULT_SNI until a scan with it finds nothing; then `find-sni -p masque-h2` runs in the background
 *     (once at a time) and the SNI it finds is kept for this network.
 * Every process is killed at its cap. Any failure = no result for that key → the engine scans by itself (aether, as before).
 * Runs before the tunnel is up; the app's own uid is outside its VPN. No Android classes: JVM unit tests use a fake warpscout ([exec]).
 */
object WarpscoutScan {
    const val CACHE_MAX_AGE_SEC = 7L * 24 * 3600
    const val CACHE_KEEP = 10
    const val ACCOUNT = "warpscout-account.json"

    class Exec { var exit = -1; var out = ""; var err = ""; var timedOut = false; var cancelled = false }

    /**
     * Runs warpscout (argv, cap ms, working dir, cancelled) to completion; killed at its cap or as soon as the race is cancelled (disconnect:
     * no scanner outlives the connection). The service keeps the default; tests put a fake here.
     */
    @Volatile var exec: (List<String>, Int, File, () -> Boolean) -> Exec = { argv, capMs, dir, cancelled -> runProcess(argv, capMs, dir, cancelled) }

    fun runProcess(argv: List<String>, capMs: Int, dir: File, cancelled: () -> Boolean = { false }): Exec {
        val r = Exec()
        try {
            dir.mkdirs()
            val pb = ProcessBuilder(argv).directory(dir)
            pb.environment()["NO_COLOR"] = "1"; pb.environment()["HOME"] = dir.path
            val p = pb.start()
            try { p.outputStream.close() } catch (_: Exception) { }
            val so = java.io.ByteArrayOutputStream(); val se = java.io.ByteArrayOutputStream()
            val t1 = Api24Proc.drain(p.inputStream, so); val t2 = Api24Proc.drain(p.errorStream, se)
            val end = System.currentTimeMillis() + capMs
            while (Api24Proc.alive(p)) {
                if (cancelled()) { r.cancelled = true; Api24Proc.kill(p); break }
                if (System.currentTimeMillis() >= end) { r.timedOut = true; Api24Proc.kill(p); break }
                Thread.sleep(50)
            }
            t1.join(2000); t2.join(2000)
            r.exit = try { p.exitValue() } catch (_: Exception) { -1 }
            r.out = so.toString("UTF-8"); r.err = se.toString("UTF-8")
        } catch (e: Exception) { r.err = e.toString() }
        return r
    }

    // ── cache: «sni=<name>» (found by find-sni for this network), then «key|endpoint|unix» per endpoint, best first ──
    class Cache { var sni: String? = null; val rows = ArrayList<Triple<String, String, Long>>() }

    fun parseCache(text: String?): Cache {
        val c = Cache()
        for (raw in (text ?: "").split('\n')) {
            val l = raw.trim()
            if (l.startsWith("sni=")) { val s = l.substring(4); if (WarpscoutPlan.validSni(s)) c.sni = s; continue }
            val p = l.split('|')
            val at = p.getOrNull(2)?.toLongOrNull()
            if (p.size == 3 && WarpscoutPlan.isKey(p[0]) && WarpscoutPlan.validEndpoint(p[1]) && at != null) c.rows.add(Triple(p[0], p[1], at))
        }
        return c
    }
    fun formatCache(c: Cache): String = (if (c.sni != null) "sni=${c.sni}\n" else "") + c.rows.joinToString("\n") { "${it.first}|${it.second}|${it.third}" }
    /** Fresh (≤ 7 days) endpoints of a key, best first. */
    fun fresh(c: Cache, key: String, now: Long): List<String> = c.rows.filter { it.first == key && now - it.third <= CACHE_MAX_AGE_SEC }.map { it.second }
    /** A new scan of a key replaces that key's rows (best first, at most [CACHE_KEEP]); other keys stay. */
    fun put(c: Cache, key: String, ranked: List<String>, now: Long) {
        val keep = c.rows.filter { it.first != key }
        c.rows.clear(); c.rows.addAll(keep); c.rows.addAll(ranked.take(CACHE_KEEP).map { Triple(key, it, now) })
    }

    private val fileLock = Any()
    private fun cacheFile(dir: File, netKey: String) = File(dir, "$netKey.txt")
    fun load(dir: File, netKey: String): Cache = synchronized(fileLock) { try { val f = cacheFile(dir, netKey); if (f.exists()) parseCache(f.readText()) else Cache() } catch (_: Exception) { Cache() } }
    private fun save(dir: File, netKey: String, c: Cache) = synchronized(fileLock) { try { dir.mkdirs(); cacheFile(dir, netKey).writeText(formatCache(c)) } catch (_: Exception) { } }
    private fun update(dir: File, netKey: String, change: (Cache) -> Unit) = synchronized(fileLock) { val c = load(dir, netKey); change(c); save(dir, netKey, c) }

    /** The endpoints of this key failed on this network: the next connect scans it again (the network's SNI stays). */
    fun forget(dir: File, netKey: String, key: String): Boolean {
        var had = false
        update(dir, netKey) { c -> had = c.rows.any { it.first == key }; c.rows.removeAll { it.first == key } }
        return had
    }
    /** SNI the scans of this network use: the one find-sni found here, else aether's default. */
    fun sniFor(dir: File, netKey: String): String = load(dir, netKey).sni ?: WarpscoutPlan.DEFAULT_SNI

    class KeyResult(val key: String, val ranked: List<String>, val fromCache: Boolean) { val best: String? get() = ranked.firstOrNull() }
    class Outcome {
        var sni: String = WarpscoutPlan.DEFAULT_SNI; var netKey = ""
        val keys = HashMap<String, KeyResult>()
        val lines = ArrayList<String>()
        /** The find-sni search this outcome started (null = none); tests wait on it. */
        var sniSearch: Thread? = null
        @Volatile var sniFound: String? = null
        fun forKey(key: String?): KeyResult? = key?.let { synchronized(keys) { keys[it] } }?.takeIf { it.ranked.isNotEmpty() }
    }

    /** Scan jobs: key and its -target (null = warpscout's IPv4 masque-h2 pools); NAT64 keys only for a known gateway. */
    fun jobs(keys: Collection<String>, nat64: Array<Pair<String, String>>): List<Pair<String, String?>> {
        val l = ArrayList<Pair<String, String?>>()
        for (k in keys.filter { WarpscoutPlan.isKey(it) }.distinct().sorted()) {
            if (k == "masque4") { l.add(k to null); continue }
            val cc = k.removePrefix("masque-nat64-")
            val pre = nat64.firstOrNull { it.first == cc }?.second ?: continue
            l.add(k to WarpscoutPlan.nat64Targets(pre))
        }
        return l
    }

    private val sniSearching = AtomicBoolean(false)

    private fun tail(s: String?): String { val l = (s ?: "").split('\n').map { it.trim() }.lastOrNull { it.isNotEmpty() } ?: ""; return if (l.length > 160) l.substring(0, 160) else l }

    /** Ensure a warpscout account (register once). false = none (the scan cannot run this time). */
    fun ensureAccount(exe: String, dir: File, o: Outcome, cancelled: () -> Boolean = { false }): Boolean {
        val acc = File(dir, ACCOUNT)
        if (acc.exists()) return true
        dir.mkdirs()
        val r = exec(listOf(exe) + WarpscoutPlan.registerArgs(acc.path), WarpscoutPlan.REGISTER_CAP_MS, dir, cancelled)
        val ok = acc.exists()
        o.lines.add(if (ok) "warpscout: new WARP account (MASQUE device) registered for scanning"
            else "warpscout: registration failed (exit ${r.exit}${if (r.timedOut) ", timed out" else ""}: ${tail(r.err)}) — MASQUE engines scan by themselves")
        return ok
    }

    /**
     * The whole warpscout step of one race: account → for each key, this network's cache or a scan (all scans at once) → cache.
     * @param v6 IPv6 present? (NAT64 jobs are skipped without it)
     */
    fun run(exe: String, dir: File, netKey: String, jobs: List<Pair<String, String?>>, sample: Int, capMs: Int, fresh: Boolean, v6: Boolean,
            cancelled: () -> Boolean = { false }): Outcome {
        val t0 = System.currentTimeMillis()
        val o = Outcome().apply { this.netKey = netKey }
        val cache = load(dir, netKey)
        o.sni = cache.sni ?: WarpscoutPlan.DEFAULT_SNI
        val now = System.currentTimeMillis() / 1000
        val toScan = ArrayList<Pair<String, String?>>()
        for (j in jobs) {
            val hit = if (fresh) emptyList() else fresh(cache, j.first, now)
            if (hit.isNotEmpty()) { o.keys[j.first] = KeyResult(j.first, hit, true); o.lines.add("warpscout ${j.first}: ${hit.size} endpoints from this network's last scan (no scan) → ${hit[0]} (SNI ${o.sni})") }
            else toScan.add(j)
        }
        if (toScan.isEmpty()) return o
        if (!File(exe).exists()) { o.lines.add("warpscout: ${WarpscoutPlan.LIB} missing — MASQUE engines scan by themselves"); return o }
        if (cancelled() || !ensureAccount(exe, dir, o, cancelled)) return o
        val run = toScan.filter { it.second == null || v6 }
        if (run.size < toScan.size) o.lines.add("warpscout: no IPv6 — MASQUE over NAT64 not scanned")
        val acc = File(dir, ACCOUNT).path
        var noneAnywhere = false
        val pool = Executors.newCachedThreadPool { r -> Thread(r, "warpscout").apply { isDaemon = true } }
        try {
            val fs = run.map { j -> pool.submit {
                val js = System.currentTimeMillis()
                val r = exec(listOf(exe) + WarpscoutPlan.scanArgs(acc, o.sni, if (j.second == null) sample else WarpscoutPlan.NAT64_SAMPLE, j.second), capMs, dir, cancelled)
                val res = WarpscoutPlan.parseScan(r.out)
                val kr = KeyResult(j.first, res?.ranked ?: emptyList(), false)
                val sec = "%.1f".format(java.util.Locale.US, (System.currentTimeMillis() - js) / 1000.0)
                synchronized(o.keys) {
                    o.keys[j.first] = kr
                    if (res == null) o.lines.add("warpscout ${j.first}: no result (exit ${r.exit}${if (r.timedOut) ", killed at its cap" else ""}: ${tail(r.err)}) — $sec s")
                    else o.lines.add("warpscout ${j.first} (${WarpscoutPlan.PROTO}, SNI ${o.sni}, -P): ${res.total} endpoints, ${res.workingCount} passed data, ${res.tornCount} torn down" +
                        (if (kr.ranked.isNotEmpty()) " → best " + kr.ranked.take(3).mapNotNull { e -> res.working.firstOrNull { it.endpoint == e } }.joinToString(", ") else " → none (engine scans by itself)") + " — $sec s")
                    if (j.first == "masque4" && res != null && res.total > 0 && kr.ranked.isEmpty()) noneAnywhere = true
                }
                if (kr.ranked.isNotEmpty()) update(dir, netKey) { c -> put(c, j.first, kr.ranked, System.currentTimeMillis() / 1000) }
            } }
            for (f in fs) try { f.get(capMs + 5000L, TimeUnit.MILLISECONDS) } catch (_: Exception) { }
        } finally { pool.shutdownNow() }
        // warpscout README «If nothing works» → MASQUE: find an SNI that passes this network's DPI (background; next connect uses it)
        if (noneAnywhere && sniSearching.compareAndSet(false, true)) {
            o.lines.add("warpscout: no MASQUE endpoint passed with SNI ${o.sni} → find-sni -p ${WarpscoutPlan.PROTO} in the background (the next connect uses what it finds)")
            o.sniSearch = Thread({
                try {
                    val r = exec(listOf(exe) + WarpscoutPlan.findSniArgs(acc), WarpscoutPlan.FIND_SNI_CAP_MS, dir, cancelled)
                    val sni = WarpscoutPlan.parseFindSni(r.out)
                    if (sni != null) update(dir, netKey) { c -> c.sni = sni; c.rows.clear() }
                    o.sniFound = sni
                } catch (_: Exception) { } finally { sniSearching.set(false) }
            }, "warpscout-find-sni").apply { isDaemon = true; start() }
        }
        o.lines.add("warpscout: ${"%.1f".format(java.util.Locale.US, (System.currentTimeMillis() - t0) / 1000.0)} s")
        return o
    }
}

/**
 * Child processes on Android 7.0/7.1 (minSdk 24): ProcessBuilder.redirectOutput/redirectError, Process.waitFor(timeout), destroyForcibly and
 * isAlive are API 26 — on API 24/25 they throw NoSuchMethodError (an Error: no catch (Exception) stops it), so the scan would silently never run.
 * Only API-1 calls here: exitValue() polling, destroy(), stream copy threads. Used by the scanners' xray and warpscout processes.
 */
object Api24Proc {
    fun alive(p: Process): Boolean = try { p.exitValue(); false } catch (_: IllegalThreadStateException) { true }
    /** Waits up to [ms] for the process to exit; true = it exited. */
    fun waitExit(p: Process, ms: Long): Boolean {
        val end = System.currentTimeMillis() + ms
        while (alive(p)) { if (System.currentTimeMillis() >= end) return false; try { Thread.sleep(50) } catch (_: InterruptedException) { return !alive(p) } }
        return true
    }
    /** destroy() (SIGTERM on Android/Linux), then up to 3 s for the exit. */
    fun kill(p: Process) { try { p.destroy() } catch (_: Exception) { }; waitExit(p, 3000) }
    /** Copies [from] into [to] on a daemon thread until EOF, then closes [to]. */
    fun drain(from: java.io.InputStream, to: java.io.OutputStream): Thread = Thread({
        try { val b = ByteArray(8192); while (true) { val n = from.read(b); if (n < 0) break; synchronized(to) { to.write(b, 0, n); to.flush() } } } catch (_: Exception) { }
        finally { try { to.close() } catch (_: Exception) { } }
    }, "proc-drain").apply { isDaemon = true; start() }
}
