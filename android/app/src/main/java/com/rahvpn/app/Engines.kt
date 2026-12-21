package com.rahvpn.app

import android.content.Context
import android.util.Log
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.File
import java.net.Inet6Address
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.Socket
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

/** نتیجهٔ تست واقعی اینترنت (cdn-cgi/trace کلادفلر) — هم‌منطق با Engines.cs */
class Trace(val ip: String, val loc: String, val colo: String, val warp: String) {
    val isWarp get() = warp == "on" || warp == "plus"

    companion object {
        fun parse(body: String?): Trace? {
            if (body == null || !body.contains("ip=")) return null
            val d = HashMap<String, String>()
            for (raw in body.split('\n')) {
                val l = raw.trim(); val k = l.indexOf('=')
                if (k > 0 && !d.containsKey(l.substring(0, k))) d[l.substring(0, k)] = l.substring(k + 1)
            }
            return Trace(d["ip"] ?: "", d["loc"] ?: "", d["colo"] ?: "", d["warp"] ?: "")
        }

        /** درخواست HTTP واقعی از داخل SOCKS5 (همان مسیری که hev-socks5-tunnel استفاده می‌کند). */
        fun viaSocks(port: Int, timeoutMs: Int): Trace? { try {
            return Socket().use { s ->
                s.soTimeout = timeoutMs
                s.connect(InetSocketAddress("127.0.0.1", port), timeoutMs)
                val o = s.getOutputStream(); val i = DataInputStream(s.getInputStream()); val b = ByteArray(512)
                o.write(byteArrayOf(5, 1, 0)); i.readFully(b, 0, 2)
                if (b[1].toInt() != 0) return null
                val host = "www.cloudflare.com".toByteArray()
                o.write(byteArrayOf(5, 1, 0, 3, host.size.toByte()) + host + byteArrayOf(0, 80))
                i.readFully(b, 0, 4)
                if (b[1].toInt() != 0) return null
                val rest = when (b[3].toInt()) {
                    1 -> 6; 4 -> 18
                    3 -> { i.readFully(b, 0, 1); (b[0].toInt() and 0xff) + 2 }
                    else -> return null
                }
                i.readFully(b, 0, rest)
                o.write("GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n".toByteArray())
                val out = ByteArrayOutputStream()
                while (out.size() < 8192) { val n = i.read(b); if (n <= 0) break; out.write(b, 0, n) }
                parse(out.toString("US-ASCII"))
            }
        } catch (e: Exception) { return null } }
    }
}

/** یک پروسهٔ موتور با فایل لاگ (همان Proc ویندوز؛ stdin بسته، stdout/stderr در لاگ). */
class Proc(private val argv: List<String>, workDir: File, logFile: File, append: Boolean, private val tag: String) {
    val process: Process

    init {
        val pb = ProcessBuilder(argv).directory(workDir).redirectErrorStream(true)
        // aether پایه‌ای را که دو بار پشت‌سرهم زود قطع شده ۳۰۰ ثانیه کنار می‌گذارد؛ بعد از برگشت شبکه همان پایه‌ها تنها راه‌های باز هستند
        pb.environment()["AETHER_WG_ENDPOINT_COOLDOWN_SECS"] = "20"
        process = pb.start()
        process.outputStream.close()
        val p = process
        thread(isDaemon = true, name = "log-$tag") {
            try {
                java.io.PrintWriter(java.io.FileWriter(logFile, append)).use { w ->
                    w.println((if (append) "==== restart\n" else "") + argv.joinToString(" ")); w.println("----"); w.flush()
                    try { p.inputStream.bufferedReader().forEachLine { w.println(it); w.flush(); Log.d(tag, it) } } catch (_: Exception) { }
                }
            } catch (_: Exception) { }
        }
        // 0.11.11 (fast recovery): engine exit is seen the moment it happens (waitFor), not at the watchdog's next poll (up to 4 s)
        thread(isDaemon = true, name = "exit-$tag") {
            try { p.waitFor() } catch (_: InterruptedException) { return@thread }
            exitedAt = android.os.SystemClock.elapsedRealtime()
            try { onExit?.invoke(this) } catch (_: Throwable) { }
        }
    }
    /** elapsedRealtime of the exit (0 = running). */
    @Volatile var exitedAt = 0L; private set

    companion object {
        /** 0.11.11: called on the exit-watch thread right after any engine process exits (RahVpnService removes the TUN at once). */
        @Volatile var onExit: ((Proc) -> Unit)? = null
    }

    val exited: Boolean get() = try { process.exitValue(); true } catch (e: IllegalThreadStateException) { false }
    val exitCode: Int get() = try { process.exitValue() } catch (e: IllegalThreadStateException) { 0 }
    val pid: Int get() = Candidate.pidOf(process)

    /** Ctrl+C (SIGINT): موتور rah-outline پایان نشست را می‌نویسد و ciadpi حافظهٔ راه هر سایت را ذخیره می‌کند. */
    fun interrupt() { val id = pid; if (id > 0) try { android.system.Os.kill(id, android.system.OsConstants.SIGINT) } catch (_: Exception) { } }
}

/** v0.11.0: وضعیت موتور rah-outline از SOCKS (CONNECT به rah-stats.invalid:1 → «ready=1 mode=nat64 gw=de conns=3 …»). */
class OutlineStats {
    var ready = false; var mode = ""; var gw = ""; var conns = 0L
    var hDirect = -1; var hWarp = -1; var hGoogle = -1; var mem = -1; var wins = ""

    companion object {
        fun parse(line: String?): OutlineStats? {
            if (line == null || !line.startsWith("ready=")) return null
            val o = OutlineStats()
            for (tok in line.trim().split(' ')) {
                val kv = tok.split('=', limit = 2); if (kv.size != 2) continue
                when (kv[0]) {
                    "ready" -> o.ready = kv[1] == "1"; "mode" -> o.mode = kv[1]; "gw" -> o.gw = kv[1]; "conns" -> o.conns = kv[1].toLongOrNull() ?: 0
                    "direct" -> o.hDirect = kv[1].toIntOrNull() ?: -1; "warp" -> o.hWarp = kv[1].toIntOrNull() ?: -1
                    "google" -> o.hGoogle = kv[1].toIntOrNull() ?: -1; "mem" -> o.mem = kv[1].toIntOrNull() ?: -1; "wins" -> o.wins = kv[1]
                }
            }
            return o
        }

        fun get(port: Int, timeoutMs: Int): OutlineStats? = try {
            Socket().use { s ->
                s.soTimeout = timeoutMs
                s.connect(InetSocketAddress("127.0.0.1", port), timeoutMs)
                val o = s.getOutputStream(); val i = s.getInputStream(); val b = ByteArray(512)
                o.write(byteArrayOf(5, 1, 0))
                if (i.read(b, 0, 2) < 2) return null
                val host = "rah-stats.invalid".toByteArray()
                o.write(byteArrayOf(5, 1, 0, 3, host.size.toByte()) + host + byteArrayOf(0, 1))
                val sb = ByteArrayOutputStream()
                while (sb.size() < 2048) { val n = i.read(b); if (n <= 0) break; sb.write(b, 0, n) }
                val all = sb.toByteArray()
                if (all.size > 10 && all[1].toInt() == 0) parse(String(all, 10, all.size - 10, Charsets.US_ASCII)) else null
            }
        } catch (e: Exception) { null }
    }
}

/**
 * یک روش اتصال روی پورت مخصوص خودش — ترجمهٔ Candidate در Engines.cs ویندوز (v0.12.0):
 *  - Aether: یک پروسهٔ libaether.so (WARP، NAT64، Psiphon، Gool)
 *  - Rah: موتور librahoutline.so (Outline یا اتصال مستقیم = ByeDPI) با شاخهٔ NAT64، یا شاخهٔ Psiphon (aether --upstream روی همان موتور)
 *  - Hybrid: rah-outline -mode hybrid + دو موتور WARP (WireGuard و MASQUE) که از لحظهٔ اتصال گرم‌اند
 */
class Candidate(private val ctx: Context, val spec: Spec, v6: Boolean, region: String? = null) {
    val name = spec.name; val port = spec.port
    val psiphon = spec.psiphon; val nat64 = spec.nat64; val foreign = spec.foreign
    val outline = spec.kind != Spec.Kind.Aether
    val direct = name.startsWith("direct-")
    /** 0.11.6a: مستقیمِ واقعی (outline-pure / direct-pure): بدون NAT64 و Psiphon؛ خروجی = اینترنت خود کاربر (ایران). */
    val pure = spec.pure
    /** 0.11.6a: تأخیر شروع (موج‌های StartPlan در خودکار؛ هرگز کمتر از تأخیر خود روش). */
    @Volatile var startDelay = spec.delay
        private set
    fun startAfter(sec: Int) { if (sec > startDelay) { startDelay = sec; stage = "در صف شروع (ثانیهٔ $sec)" } }
    val hybrid = spec.kind == Spec.Kind.Hybrid
    val helperPort = spec.helperPort
    val title: String get() = when {
        hybrid -> "Hybrid"
        outline -> (if (direct) (if (pure) "اتصال مستقیم" else "ByeDPI") else "Outline") + if (psiphon) " + Psiphon" else if (pure) " (بدون سرور)" else " + NAT64"
        spec.reverse -> "WARP از داخل Psiphon"
        psiphon -> "Psiphon"; nat64 -> "اتصال با NAT64"; name == "wg" -> "WireGuard"
        name.startsWith("gool") || name == "mim" -> "WARP در WARP"
        else -> "MASQUE"
    }
    private val lib = ctx.applicationInfo.nativeLibraryDir
    private val workDir = ctx.filesDir
    private val idDir = File(ctx.filesDir, "id/$name").apply { mkdirs() }.path
    /** 0.11.6a: پوشهٔ دادهٔ Psiphon (PsiphonDirs.key: Hybrid با همتای حالت جدا مشترک). */
    private val psDir = File(ctx.filesDir, "id/${PsiphonDirs.key(name)}/psiphon").path
    private val logs = File(ctx.filesDir, "logs").apply { mkdirs() }
    /** Engine argv: aether, or (0.12.0 scanners) xray on BPB-Warp-Scanner endpoints after [prepareBpb]; restarts use the current one. */
    @Volatile private var argv: List<String>?
    /** aether argv of an Aether method with other args (gool-classic --wiw-outer); null for the other kinds. */
    private val buildAether: ((String) -> List<String>)?
    /** 0.12.0 scanners: the argv this method had before a scanned endpoint (aether's own scan) — back to it by [dropPeerIfDue]. */
    @Volatile private var argvFallback: List<String>? = null
    @Volatile private var peerDropped = false
    /** 0.12.0 (port of Windows BpbPlan.Eligible): this WireGuard method connects on BPB-Warp-Scanner endpoints when the race has a BPB result. */
    val bpbEligible = spec.kind == Spec.Kind.Aether && BpbPlan.eligible(name, spec.args)
    /** 0.12.0 scanners (port of Windows a97d4e6): NAT64 gateway of a WireGuard-over-NAT64 method on BPB endpoints (BpbPlan.nat64Cc); null = none. */
    val bpbNat64Cc: String? = if (spec.kind == Spec.Kind.Aether) BpbPlan.nat64Cc(name, spec.args) else null
    /** 0.12.0 scanners (port of Windows c7bede9): warpscout key of this method's MASQUE-over-HTTP/2 hop (WarpscoutPlan.key); null = none. */
    val wsKey: String? = if (spec.kind == Spec.Kind.Aether) WarpscoutPlan.key(name, spec.args) else null
    /** Runs aether on a warpscout endpoint (--peer / NAT64 --peer / --mim-outer + --masque-sni). */
    @Volatile var onWs = false; private set
    /** Runs xray on BPB endpoints (instead of aether's own WireGuard scan) and the scan-cache key it came from. */
    @Volatile var onBpb = false; private set
    @Volatile private var scanCacheKey: String? = null
    /** What the engine was given (BPB endpoints) for the log; null = the engine's own scan. */
    @Volatile var peerNote: String? = null
    private val helperArgv: List<String>?
    private val warps: List<Candidate>?
    /** Hybrid: موتور بالادست بخش «اتصال مستقیم» (NAT64 یا Psiphon)؛ null = مستقیم واقعی. */
    private val upstream: Candidate?
    internal val upstreamC get() = upstream
    internal val warpsC get() = warps ?: emptyList()
    private val lock = Any()
    @Volatile private var proc: Proc? = null
    @Volatile private var helper: Proc? = null
    @Volatile private var cancelled = false
    @Volatile var why: String? = null
    @Volatile var stage: String? = null
    @Volatile var notice: String? = null
    @Volatile var nat64Active = false
    @Volatile var gateway: String? = null
    @Volatile var hybridStats: OutlineStats? = null
    private var respawns = 0
    var trace: Trace? = null; var tookMs = 0L

    init {
        val id = idDir
        val aetherTail = { bind: Int, v6Flag: String, quick: String ->
            listOf("--bind", "127.0.0.1:$bind", "--scan", "turbo", v6Flag, quick, "--fragment", "--config", "$id/aether.toml", "--masque-config", "$id/aether-masque.toml")
        }
        when (spec.kind) {
            Spec.Kind.Aether -> {
                // با --psiphon پروکسی خروجی خارجی روی --psiphon-bind است (= port)؛ تونل خود aether روی port+10
                val chained = "--psiphon" in spec.args.split(" ")
                // WARP از داخل Psiphon (--psiphon-reverse): تونل WARP روی port، پراکسی خود Psiphon روی port+100 (نه پیش‌فرض مشترک 1821)
                val ps = if (!psiphon) emptyList() else listOf("--psiphon-bin", "$lib/libpsiphon.so", "--psiphon-dir", psDir) +
                    (if (chained) listOf("--psiphon-bind", "127.0.0.1:$port") else listOf("--psiphon-config", dnsConfig(ctx, id))) +
                    (if (spec.reverse) listOf("--psiphon-bind", "127.0.0.1:${port + 100}") else emptyList()) +
                    (spec.region?.let { listOf("--psiphon-region", it) } ?: emptyList())
                val build = { a: String -> listOf("$lib/libaether.so") + a.split(" ").filter { it.isNotEmpty() } + ps +
                    aetherTail(if (chained) port + 10 else port, if (nat64) "-6" else "-4", if (freshScan) "--no-quick-reconnect" else "--quick-reconnect") }
                argv = build(spec.args); buildAether = build
                helperArgv = null; warps = null; upstream = null
            }
            Spec.Kind.Rah -> {
                // شاخهٔ NAT64: فقط از دروازه (بدون دروازه = شکست). شاخهٔ Psiphon: با IPv6 از دروازه اگر جواب داد، وگرنه مستقیم.
                val n64 = if (v6 && !spec.pure) listOf("-nat64", Methods.nat64Arg) + (if (nat64) listOf("-nat64-fallback-direct=false") else emptyList()) else emptyList()
                helperArgv = listOf("$lib/librahoutline.so", "-mode", if (direct) "direct" else "outline", "-listen", "127.0.0.1:$helperPort") + n64 +
                    listOf("-cache", "$id/strategy", "-find-timeout", "75s") + spec.engineArgs.split(" ").filter { it.isNotEmpty() } +
                    (if (direct) listOf("-ciadpi", "$lib/libciadpi.so") else emptyList())
                argv = if (!psiphon) null else listOf("$lib/libaether.so", "--psiphon-only", "--psiphon-bin", "$lib/libpsiphon.so",
                    "--psiphon-config", dnsConfig(ctx, id), "--upstream", "socks5://127.0.0.1:$helperPort", "--psiphon-dir", psDir) +
                    (spec.region?.let { listOf("--psiphon-region", it) } ?: emptyList()) +
                    aetherTail(port, "-4", "--quick-reconnect")
                warps = null; upstream = null; buildAether = null
            }
            Spec.Kind.Hybrid -> {
                // موتورهای WARP و بالادست «مستقیم» از تنظیمات (Plan.hybrid)؛ نسخهٔ قبلی همیشه hybrid-wg + hybrid-masque بود
                val ws = spec.warps.ifEmpty { Plan.hybrid(false, MethodOpts()).warps }
                warps = ws.map { Candidate(ctx, it, true) }
                upstream = spec.upstream?.let { Candidate(ctx, it, true) }
                // پیش‌فرض بدون -nat64 و بدون Psiphon: مستقیمِ واقعی. حافظهٔ روش هر سرویس فقط داخل پروسهٔ موتور است.
                helperArgv = listOf("$lib/librahoutline.so", "-mode", "hybrid", "-listen", "127.0.0.1:$HYBRID_PORT",
                    "-google-listen", "127.0.0.1:$HYBRID_GOOGLE_PORT", "-warp", ws.joinToString(",") { "127.0.0.1:${it.port}" },
                    "-cache", "$id/strategy", "-find-timeout", "90s", "-direct-strategy", "auto", "-ciadpi", "$lib/libciadpi.so") +
                    (spec.upstream?.let { listOf("-direct-upstream", "127.0.0.1:${it.port}") } ?: emptyList())
                argv = null; buildAether = null
            }
        }
    }

    /**
     * 0.12.0 scanners (port of Windows Candidate.PrepareBpbAsync, 76c5c52): WireGuard on BPB-Warp-Scanner endpoints. Waits for this race's BPB
     * result (cache = instant, scan = BPB's own time, capped by BpbPlan.waitMs); with endpoints the engine is xray (BpbWarp.engineConfig: the
     * scan's WARP registration, best 3 endpoints behind a best-ping balancer, the same Iran noise as the scan). No result → aether with its own
     * scan, as before. Not connected by BpbPlan.fallbackSec after xray starts → [dropPeerIfDue].
     */
    internal fun prepareBpb() {
        // 0.12.0 scanners (Windows a97d4e6): WireGuard over NAT64 takes its gateway's result of the NAT64 BPB scan (BpbScan.runNat64)
        val cc = bpbNat64Cc
        val f: java.util.concurrent.Future<*>? = if (cc != null) bpbNat64 else bpb
        if (f == null || !(bpbEligible || cc != null) || onBpb || peerDropped) return
        stage = "اسکن BPB-Warp-Scanner"
        val r = waitFor(f, (if (cc != null) BpbPlan.nat64WaitMs(scanTotalSec, bpbNat64Gateways) else BpbPlan.waitMs(scanTotalSec)).toLong())
        stage = null
        if (cancelled) return
        val o = if (cc != null) (r as? BpbScan.Nat64Outcome)?.forCc(cc) else r as? BpbScan.Outcome
        val xray = "$lib/libxray.so"
        if (o == null || !o.usable || !File(xray).exists()) { peerNote = null; notice = "BPB-Warp-Scanner نشانی نداد؛ WireGuard با اسکن خود موتور"; return }
        val cfg = File(idDir, "xray-bpb.json")
        try { cfg.writeText(BpbWarp.engineConfig(o.endpoints, o.account!!, port)) } catch (_: Exception) { return }
        synchronized(lock) {
            argvFallback = argv
            argv = listOf(xray, "run", "-c", cfg.path); onBpb = true; scanCacheKey = o.netKey
            peerNote = "BPB " + o.endpoints.take(BpbWarp.ENGINE_ENDPOINTS).joinToString(" ") + if (o.fromCache) " (حافظهٔ همین شبکه)" else ""
        }
    }

    /** Waits (cancellable) up to [ms] for a scan of this race; its result, or null if it is not done by then. */
    private fun waitFor(f: java.util.concurrent.Future<*>, ms: Long): Any? {
        val end = System.currentTimeMillis() + ms
        while (!f.isDone && !cancelled && System.currentTimeMillis() < end) Thread.sleep(100)
        return if (f.isDone) try { f.get() } catch (_: Exception) { null } else null
    }

    /**
     * 0.12.0 scanners (port of Windows Candidate.PrepareWarpscoutAsync, c7bede9): MASQUE over HTTP/2 on a warpscout endpoint. Waits for
     * this race's warpscout result (cache = instant, scan = its batches, capped by WarpscoutPlan.waitMs); with an endpoint the engine stays
     * aether, given that endpoint (--peer / NAT64 --peer / mim --mim-outer) and the SNI the scan proved (--masque-sni). No result → aether
     * with its own scan, as before. Not connected by BpbPlan.fallbackSec → [dropPeerIfDue]: aether's own scan + this key forgotten here.
     */
    internal fun prepareWarpscout() {
        val f = ws; val k = wsKey; val b = buildAether
        if (f == null || k == null || b == null || onWs || peerDropped) return
        stage = "اسکن warpscout (MASQUE)"
        val o = waitFor(f, WarpscoutPlan.waitMs(scanTotalSec).toLong()) as? WarpscoutScan.Outcome
        stage = null
        if (cancelled) return
        val r = o?.forKey(k)
        val inj = if (o == null || r == null) null else WarpscoutPlan.engineArgs(name, spec.args, k, r.best, o.sni)
        if (o == null || r == null || inj == null) { notice = "warpscout نشانی MASQUE نداد؛ MASQUE با اسکن خود موتور"; return }
        synchronized(lock) {
            argvFallback = argv
            argv = b(inj); onWs = true; scanCacheKey = o.netKey
            peerNote = "warpscout ${r.best} SNI ${o.sni}" + if (r.fromCache) " (حافظهٔ همین شبکه)" else ""
        }
    }

    /**
     * 0.12.0 scanners (Windows DropPeerIfDue): the scanned endpoints did not connect within BpbPlan.fallbackSec of the engine start (or xray
     * exited) → the engine goes back to aether's own scan on the same port and this network's cache of that scan is forgotten.
     */
    internal fun dropPeerIfDue(elapsedSec: Double): Boolean {
        val fb = argvFallback ?: return false
        if (peerDropped || elapsedSec < BpbPlan.fallbackSec(scanTotalSec)) return false
        val note = peerNote
        synchronized(lock) {
            if (cancelled) return false
            peerDropped = true
            proc?.let { p -> killAll(setOf(p.pid)); try { p.process.destroy() } catch (_: Exception) { } }
            Ports.waitFree(listOf(port), 3000)
            argv = fb
            if (onBpb) { onBpb = false; val k = scanCacheKey; if (k != null) thread(isDaemon = true) { BpbScan.forget(bpbDir(ctx), k) } }
            if (onWs) { onWs = false; val k = scanCacheKey; val wk = wsKey; if (k != null && wk != null) thread(isDaemon = true) { WarpscoutScan.forget(wsDir(ctx), k, wk) } }
            proc = Proc(fb, workDir, logFile("aether-$name"), true, "aether-$name")
        }
        stage = "نشانی اسکن‌شده جواب نداد → اسکن موتور"
        notice = "نشانی اسکن‌شده ($note) در ${BpbPlan.fallbackSec(scanTotalSec)} ثانیه وصل نشد؛ موتور با اسکن خودش دوباره اجرا شد"
        return true
    }

    /** 0.12.0 scanners: «WARP in WARP» (gool-classic) takes the cached BPB best as its WireGuard outer hop (Windows --wiw-outer). */
    internal fun useWiwOuter(best: String): Boolean {
        val b = buildAether ?: return false
        val a = BpbPlan.wiwOuter(name, spec.args, best) ?: return false
        synchronized(lock) { argv = b(a) }
        peerNote = "BPB --wiw-outer $best"
        return true
    }

    /** 0.12.0 scanners: this method's BPB endpoints failed after it won (route cut / no data through the TUN) → this network scans again next time. */
    fun forgetScanned(): Boolean {
        val k = scanCacheKey ?: return false
        if (onBpb) return BpbScan.forget(bpbDir(ctx), k)
        val wk = wsKey
        return onWs && wk != null && WarpscoutScan.forget(wsDir(ctx), k, wk)   // 0.12.0: warpscout MASQUE endpoints of this network
    }

    private fun logFile(n: String) = File(logs, "$n.log")
    val logName get() = if (outline && !psiphon) name else "aether-$name"

    /** 0.11.6a: پوشهٔ Psiphon نیست → از گرم‌ترین پوشهٔ موجود کپی (قبل از اجرا؛ PsiphonDirs). */
    fun seedPsiphon(): Boolean {
        if (!psiphon) return false
        val to = File(psDir); return PsiphonDirs.seed(PsiphonDirs.seedSource(File(ctx.filesDir, "id"), PsiphonDirs.key(name)), to)
    }

    /** موتور این روش (بعد از برنده شدن) هنوز زنده است؟ */
    val engineAlive: Boolean get() = if (outline) helper?.exited == false && (!psiphon || proc?.exited == false) else proc?.exited == false

    /** ساخت پروسهٔ aether زیر قفل؛ اگر هم‌زمان Dispose شده باشد ساخته نمی‌شود. */
    private fun spawn(restart: Boolean = false): Boolean = synchronized(lock) {
        if (cancelled) return false
        proc = Proc(argv!!, workDir, logFile("aether-$name"), restart, "aether-$name"); true
    }

    /** اجرا و صبر تا وقتی اینترنت واقعاً از داخل این روش کار کند. */
    fun run(): Boolean = if (outline) runRah() else runAether()

    private fun runAether(): Boolean {
        var t0 = System.currentTimeMillis(); var irHits = 0; var restarts = 0
        try {
            if (startDelay > 0) { sleepUnlessCancelled(startDelay * 1000L); stage = null; t0 = System.currentTimeMillis() } // زمان اتصال بدون انتظار صف
            prepareWarpscout(); if (onWs) t0 = System.currentTimeMillis()   // 0.12.0: MASQUE waits for warpscout; the fallback clock starts with aether
            prepareBpb(); if (onBpb) t0 = System.currentTimeMillis()   // 0.12.0: WireGuard waits for BPB-Warp-Scanner; the fallback clock starts with xray
            if (!spawn()) return false
            while (!cancelled && System.currentTimeMillis() - t0 < 180_000) {
                sleepUnlessCancelled(1500)
                if (cancelled) return false
                if (proc!!.exited && onBpb && dropPeerIfDue(Double.MAX_VALUE)) continue   // xray exited → aether's own scan
                if (proc!!.exited) {
                    // Psiphon بار اول فهرست سرورها را می‌گیرد و گاهی زود می‌بندد؛ دوباره امتحان کن
                    if (!psiphon || ++restarts > 3) { why = "[${Err.EngineExited}] موتور بسته شد (لاگ aether-$name.log)"; return false }
                    stage = "تلاش دوباره $restarts"
                    killTree(); sleepUnlessCancelled(1000)
                    if (!spawn(true)) return false
                    continue
                }
                val t = Trace.viaSocks(port, 7000)
                if (t == null || !(t.isWarp || psiphon && !spec.reverse)) { dropPeerIfDue((System.currentTimeMillis() - t0) / 1000.0); continue }   // Psiphon با warp=off هم قبول است؛ WARP از داخل Psiphon باید warp=on باشد
                // نشتی: خروجی‌ای که هنوز کشور ایران نشان بدهد برای خروجی غیرایرانی قبول نیست
                if ((foreign || psiphon) && t.loc.equals("IR", ignoreCase = true)) {
                    stage = "خروجی ایران"
                    if (++irHits >= 3) { why = "[${Err.ExitIran}] خروجی ایران بود (برای تحریم رد شد)"; return false }
                    continue
                }
                trace = t; tookMs = System.currentTimeMillis() - t0
                return true
            }
        } catch (e: Exception) { why = e.message; Log.w("RahVPN", "$name: $e") }
        return false
    }

    /**
     * روش‌های بدون سرور (Outline / اتصال مستقیم / Hybrid) — ترجمهٔ RunRahAsync: اول موتور rah-outline راه عبور را پیدا می‌کند (ready=1)؛
     * شاخهٔ NAT64 و Hybrid: trace واقعی از داخل همان SOCKS. شاخهٔ Psiphon: بعد aether --psiphon-only --upstream روی همین موتور.
     */
    private fun runRah(): Boolean {
        var t0 = System.currentTimeMillis(); var irHits = 0
        fun el() = (System.currentTimeMillis() - t0) / 1000
        val method = if (hybrid) "Hybrid" else if (direct) "اتصال مستقیم" else "Outline"
        try {
            // 0.11.6a: موج شروع (StartPlan) — جستجوی راهبرد Outline/مستقیم سنگین است و در خودکار دیرتر شروع می‌شود
            if (startDelay > 0) { sleepUnlessCancelled(startDelay * 1000L); stage = null; t0 = System.currentTimeMillis() }
            synchronized(lock) {
                if (cancelled) return false
                helper = Proc(helperArgv!!, workDir, logFile(name), false, name)
            }
            val h = helper!!
            // Hybrid: موتورهای WARP هم‌زمان با موتور اصلی گرم می‌شوند؛ 0.12.0: hybrid-wg first waits for its BPB-Warp-Scanner endpoints (own thread,
            // the main engine does not wait) and goes back to aether's own scan if xray carries nothing by BpbPlan.fallbackSec
            warps?.forEach { w -> thread(isDaemon = true, name = "warp-${w.name}") {
                w.prepareWarpscout(); w.prepareBpb(); w.spawn()   // 0.12.0: hybrid-masque on warpscout, hybrid-wg(-nat64) on BPB
                if (w.onBpb || w.onWs) {
                    val fb = BpbPlan.fallbackSec(scanTotalSec); w.sleepUnlessCancelled(fb * 1000L)
                    if (!w.cancelled && Trace.viaSocks(w.port, 3000) == null && w.dropPeerIfDue(fb.toDouble())) w.notice?.let { log -> Log.i("RahVPN", "${w.name}: $log") }
                }
            } }
            upstream?.startBackground()      // Hybrid: بالادست بخش «اتصال مستقیم» (NAT64 / Psiphon)
            // ۱) موتور rah-outline آماده شود
            while (true) {
                sleepUnlessCancelled(1000)
                if (cancelled) return false
                val cap = if (hybrid) 130 else 110
                if (el() > cap) { why = Err.note(if (hybrid) Err.HybridNoRoute else Err.OutlineNoStrategy, "موتور $method در $cap ثانیه آماده نشد"); return false }
                if (h.exited) {
                    val code = h.exitCode
                    why = when {
                        code == 2 && hybrid -> Err.note(Err.HybridNoRoute, "نه اتصال مستقیم (ByeDPI) سایت‌های آزمون را باز کرد و نه WARP بالا آمد")
                        code == 2 -> Err.note(Err.OutlineNoStrategy, "$method: هیچ راهبردی سایت‌های آزمون را باز نکرد")
                        code == 3 -> Err.note(Err.OutlineNat64Down, "هیچ دروازهٔ عمومی NAT64 جواب نداد")
                        code == 4 -> Err.note(Err.OutlinePort, "پورت $helperPort دست برنامهٔ دیگری است")
                        code == 6 -> Err.note(Err.DirectEngine, "ciadpi (ByeDPI) اجرا نشد یا بسته شد")
                        else -> "[${Err.EngineExited}] موتور $method بسته شد (کد $code، لاگ $name.log)"
                    }
                    return false
                }
                val st = OutlineStats.get(helperPort, 3000)
                if (st == null) { stage = "راه‌اندازی"; continue }
                if (!st.ready) {
                    stage = if (hybrid) "گرم کردن مسیرها (مستقیم ${if (st.hDirect == 1) "✓" else "…"}، WARP ${if (st.hWarp == 1) "✓" else "…"}، گوگل ${if (st.hGoogle > 0) "${st.hGoogle} IP" else "…"})"
                        else if (st.mode == "nat64") "جستجوی راه عبور (NAT64 ${st.gw})" else "جستجوی راه عبور"
                    continue
                }
                nat64Active = st.mode == "nat64"; gateway = st.gw
                if (hybrid) {
                    hybridStats = st
                    val notes = ArrayList<String>()
                    if (st.hGoogle == 0) notes.add(Err.note(Err.HybridGoogleDown, "گوگل با IP همان DNS و شکستن TLS می‌رود"))
                    if (st.hWarp == 0) notes.add(Err.note(Err.HybridWarpDown, "تا آماده شدن WARP، سایت‌ها با اتصال مستقیم می‌روند"))
                    if (st.hDirect == 0) notes.add(Err.note(Err.HybridDirectDown, "مستقیم در مسابقه می‌ماند؛ هر سایتی که مستقیم باز نشد با WARP می‌رود"))
                    if (notes.isNotEmpty()) notice = notes.joinToString(" • ")
                }
                break
            }
            if (psiphon && !nat64Active && lastV6) notice = Err.note(Err.OutlineNat64Down, "Psiphon بدون NAT64 (دروازه‌ها جواب ندادند) از راهبرد عبور وصل می‌شود")
            // ۲) شاخهٔ NAT64 و Hybrid: آزمون واقعی از داخل موتور
            if (!psiphon) {
                while (el() < 150 && !cancelled) {
                    val t = Trace.viaSocks(helperPort, 7000)
                    if (h.exited) { why = "[${Err.EngineExited}] موتور $method بسته شد"; return false }
                    if (t == null) { stage = "بررسی خروجی"; sleepUnlessCancelled(1500); continue }
                    // Hybrid رفع فیلتر است (مستقیم = IP خود شما، WARP = IP هم‌منطقه)؛ خروجی ایران رد نمی‌شود
                    if (!hybrid && !pure && t.loc.equals("IR", ignoreCase = true)) {
                        stage = "خروجی ایران"
                        if (++irHits >= 3) { why = "[${Err.ExitIran}] خروجی NAT64 ایران بود"; return false }
                        sleepUnlessCancelled(1500); continue
                    }
                    trace = t; tookMs = System.currentTimeMillis() - t0; return true
                }
                if (!cancelled) why = if (hybrid) Err.note(Err.HybridNoRoute, "آزمون از داخل موتور Hybrid جواب نداد") else Err.note(Err.OutlineNoStrategy, "آزمون خروجی NAT64 جواب نداد")
                return false
            }
            // ۳) شاخهٔ Psiphon: aether --psiphon-only --upstream socks5://127.0.0.1:helperPort
            stage = "Psiphon"
            if (!spawn()) return false
            var restarts = 0
            while (el() < 180 && !cancelled) {
                sleepUnlessCancelled(1500)
                if (cancelled) return false
                if (h.exited) { why = "[${Err.EngineExited}] موتور $method زیر Psiphon بسته شد"; return false }
                if (proc!!.exited) {
                    if (++restarts > 3) { why = "[${Err.EngineExited}] Psiphon بسته شد (لاگ aether-$name.log)"; return false }
                    stage = "Psiphon، تلاش ${restarts + 1}"
                    killAll(setOf(proc!!.pid)); sleepUnlessCancelled(1000)
                    if (!spawn(true)) return false
                    continue
                }
                val t = Trace.viaSocks(port, 7000) ?: continue
                if (t.loc.equals("IR", ignoreCase = true)) {
                    stage = "خروجی ایران"
                    if (++irHits >= 3) { why = "[${Err.ExitIran}] خروجی Psiphon ایران بود"; return false }
                    continue
                }
                trace = t; tookMs = System.currentTimeMillis() - t0; return true
            }
            if (!cancelled) why = "[${Err.RaceFailed}] Psiphon از داخل $method در ۱۸۰ ثانیه وصل نشد"
        } catch (e: Exception) { why = e.message; Log.w("RahVPN", "$name: $e") }
        return false
    }

    /** Hybrid: موتور WARP بسته‌شده دوباره اجرا می‌شود (حداکثر ۲۰ بار برای هر موتور در یک نشست). نام موتورهای اجراشده. */
    fun respawnDeadWarps(): List<String> {
        val r = ArrayList<String>()
        if (cancelled) return r
        warps?.forEach { w ->
            synchronized(w.lock) {
                val p = w.proc
                if (w.cancelled || p == null || !p.exited || w.respawns >= 20) return@forEach
                w.respawns++
                w.proc = Proc(w.argv!!, w.workDir, w.logFile("aether-${w.name}"), true, "aether-${w.name}")
                r.add(w.name)
            }
        }
        return r
    }

    /**
     * 0.11.6a (پورت RestartEngine ویندوز / LinkHealth): اجرای دوبارهٔ موتور(های) همین روش روی همان پورت‌ها، در حالی که TUN و hev
     * می‌مانند (اتصال‌های گیرکرده بسته می‌شوند و موتور با نشانی قبلی سریع وصل می‌شود). false اگر روش لغو شده.
     */
    fun restartEngine(reuseLast: Boolean = false): Boolean {
        if (cancelled) return false
        // 0.11.11 (fast recovery): the first restart reconnects to the last good endpoint (aether --quick-reconnect) instead of a fresh scan
        val argv = if (reuseLast) this.argv?.let { EngineArgs.reuseLast(it) } else this.argv
        killTree()
        warps?.forEach { it.killTree() }
        Ports.waitFree(localPorts, 3000)   // موتور تازه روی همان پورت‌ها (بدون E103 از پورت هنوز بسته)
        synchronized(lock) {
            if (cancelled) return false
            if (helperArgv != null) helper = Proc(helperArgv, workDir, logFile(name), true, name)
            if (argv != null) proc = Proc(argv, workDir, logFile("aether-$name"), true, "aether-$name")
        }
        warps?.forEach { w -> synchronized(w.lock) { val wa = w.argv; if (!w.cancelled && wa != null) w.proc = Proc(wa, w.workDir, w.logFile("aether-${w.name}"), true, "aether-${w.name}") } }
        upstream?.restartEngine()
        return true
    }

    /** پورت‌های محلی این روش (SOCKS، موتور کمکی، ciadpi، پورت داخلی aether زنجیره‌ای / Psiphon). */
    val localPorts: List<Int> get() {
        val l = ArrayList<Int>(); l.add(port)
        if (helperPort > 0) l.add(helperPort)
        if (direct || hybrid) l.add(helperPort + 1)
        if (!outline && "--psiphon" in spec.args.split(" ")) l.add(port + 10)
        if (spec.reverse) l.add(port + 100)
        warps?.forEach { l.addAll(it.localPorts) }; upstream?.let { l.addAll(it.localPorts) }
        if (hybrid) l.add(HYBRID_GOOGLE_PORT)
        return l.distinct()
    }

    /** فقط اجرای پروسه (بدون آزمون): موتور aether، یا موتور rah-outline برای بالادست NAT64. */
    private fun startBackground() {
        if (!outline) { spawn(); return }
        synchronized(lock) { if (!cancelled) helper = Proc(helperArgv!!, workDir, logFile(name), false, name) }
    }

    /** چند خط آخر لاگ aether این روش (برای Plan.warpDiag). */
    fun logTail(n: Int = 80): List<String> = try { logFile("aether-$name").readLines().takeLast(n) } catch (_: Exception) { emptyList() }

    private fun sleepUnlessCancelled(ms: Long) {
        val end = System.currentTimeMillis() + ms
        while (!cancelled && System.currentTimeMillis() < end) Thread.sleep(100)
    }

    /**
     * psiphon-tunnel-core یک باینری Go استاتیک لینوکسی است و در اندروید /etc/resolv.conf ندارد؛ بدون این،
     * psiphon-only هیچ نامی را resolve نمی‌کند. DNSهای شبکهٔ فعلی گوشی + چند DNS عمومی را به آن می‌دهیم.
     */
    private fun dnsConfig(ctx: Context, id: String): String {
        val dns = ArrayList<String>()
        try {
            val cm = ctx.getSystemService(android.net.ConnectivityManager::class.java)
            cm.activeNetwork?.let { n -> cm.getLinkProperties(n)?.dnsServers?.forEach { a -> a.hostAddress?.let { h -> if (!h.contains(':')) dns.add(h) } } }
        } catch (_: Exception) { }
        dns.addAll(listOf("1.1.1.1", "8.8.8.8", "9.9.9.9"))
        val f = File(id, "psiphon-dns.json")
        f.writeText("{\"DNSResolverAlternateServers\": [" + dns.distinct().joinToString(",") { "\"$it\"" } + "]}")
        return f.path
    }

    /** موتور و همهٔ زیرپروسه‌هایش (psiphon-tunnel-core، ciadpi، موتورهای WARP حالت Hybrid) را کامل می‌بندد. */
    fun dispose() { synchronized(lock) { cancelled = true }; warps?.forEach { it.dispose() }; upstream?.dispose(); killTree() }

    /** قطع کاربر: Direct و Hybrid با SIGINT بسته می‌شوند تا ciadpi حافظهٔ «راه جواب‌داده برای هر سایت» را بنویسد. */
    fun stopGracefully() {
        val h = helper
        if ((direct || hybrid) && h != null && !h.exited) {
            synchronized(lock) { cancelled = true }
            proc?.let { killAll(setOf(it.pid)) }
            h.interrupt()
            val end = System.currentTimeMillis() + 4000
            while (!h.exited && System.currentTimeMillis() < end) Thread.sleep(50)
        }
        dispose()
    }

    private fun killTree() {
        val roots = HashSet<Int>()
        listOfNotNull(proc, helper).forEach { p -> p.pid.takeIf { it > 0 }?.let { roots.add(it) } }
        // هر پروسه‌ای که با فایل‌های همین روش اجرا شده (aether با --config id/<name>/…، psiphon و ciadpi با پوشهٔ id/<name>/)
        val tag = "$idDir/"
        procTable().forEach { (pid, e) -> if (e.cmd.contains(tag)) roots.add(pid) }
        killAll(roots)
        for (p in listOfNotNull(proc, helper)) {
            try { p.process.destroy() } catch (_: Exception) { }
            val end = System.currentTimeMillis() + 3000
            while (!p.exited && System.currentTimeMillis() < end) Thread.sleep(50)
        }
    }

    companion object {
        const val HYBRID_PORT = 10860; const val HYBRID_GOOGLE_PORT = 10862
        val HYBRID_WARP_PORTS = intArrayOf(10864, 10866)
        /**
         * اگر یک مسابقه شکست خورد، مسابقهٔ بعد پایهٔ «آخرین اتصال موفق» ذخیره‌شدهٔ aether را کنار می‌گذارد (--no-quick-reconnect)
         * و از اول اسکن می‌کند (همان FreshScan ویندوز). بعد از اتصال موفق false.
         */
        @Volatile var freshScan = false
        /** 0.12.0 scanners: this race's BPB-Warp-Scanner result (cache or scan), set by [race] before the candidates start; null = none. */
        @Volatile var bpb: java.util.concurrent.Future<BpbScan.Outcome>? = null
        /** «زمان اسکن» of this race in seconds (0 = unlimited) for the BPB counts, waits and fallback. */
        @Volatile var scanTotalSec = ScanLevel.DEFAULT
        fun bpbDir(ctx: Context) = File(ctx.filesDir, "bpb-warp")
        /** 0.12.0 scanners: this race's BPB result for WireGuard over NAT64 (one per gateway) and how many gateways it scans. */
        @Volatile var bpbNat64: java.util.concurrent.Future<BpbScan.Nat64Outcome>? = null
        @Volatile var bpbNat64Gateways = 1
        /** 0.12.0 scanners: this race's warpscout result (MASQUE endpoints, cache or scan); null = none. */
        @Volatile var ws: java.util.concurrent.Future<WarpscoutScan.Outcome>? = null
        fun wsDir(ctx: Context) = File(ctx.filesDir, "warpscout")
        /** نتیجهٔ آخرین تشخیص IPv6 مسابقه. */
        @Volatile var lastV6 = false
        /** 0.11.6a: خلاصهٔ آخرین مسابقهٔ ناموفق (RaceSummary) برای گزارش E102. */
        @Volatile var lastFailure: String? = null
        /** 0.11.9: تعداد روش‌های آخرین مسابقه پیش از RouteCuts (۱ = روش ثابت بی‌جایگزین؛ کنارگذاری بی‌معنی است). */
        @Volatile var lastRaceSize = 0

        /** کاندیداهای یک حالت انتخابی (Plan.specs = Candidate.For ویندوز). */
        fun forMode(ctx: Context, m: Mode, region: String?, opts: MethodOpts, v6: Boolean): List<Candidate> =
            Plan.specs(m, v6, region, opts).map { Candidate(ctx, it, v6, region) }

        /**
         * تشخیص IPv6 مقاوم در برابر لحظهٔ قطع/وصل شبکه (DetectIPv6Async ویندوز): تا ۲٫۵ ثانیه دنبال آدرس IPv6 سراسری،
         * بعد اتصال TCP کوتاه به سه مقصد IPv6 مستقل؛ یکی کافی است.
         */
        fun detectIPv6(ctx: Context): Boolean {
            for (i in 0 until 5) { if (hasIPv6(ctx)) return true; Thread.sleep(500) }
            val q = LinkedBlockingQueue<Boolean>()
            val probes = listOf("2001:4860:4860::8888", "2620:fe::fe", "2001:67c:2960:6464::808:808")
            probes.forEach { a -> thread(isDaemon = true) { q.put(try { Socket().use { s -> s.connect(InetSocketAddress(java.net.InetAddress.getByName(a), 443), 1500); true } } catch (_: Exception) { false }) } }
            repeat(probes.size) { if (q.poll(2, TimeUnit.SECONDS) == true) return true }
            return false
        }

        /** آیا شبکهٔ فعلی (غیر از تونل خودمان) آدرس IPv6 عمومی (2000::/3) دارد؟ */
        fun hasIPv6(ctx: Context): Boolean {
            fun global(a: java.net.InetAddress) = a is Inet6Address && !a.isLinkLocalAddress && !a.isSiteLocalAddress && !a.isLoopbackAddress &&
                (a.address[0].toInt() and 0xE0) == 0x20
            try {
                val cm = ctx.getSystemService(android.net.ConnectivityManager::class.java)
                @Suppress("DEPRECATION")
                for (n in cm.allNetworks) {
                    val caps = cm.getNetworkCapabilities(n) ?: continue
                    if (caps.hasTransport(android.net.NetworkCapabilities.TRANSPORT_VPN)) continue
                    if (cm.getLinkProperties(n)?.linkAddresses?.any { global(it.address) } == true) return true
                }
            } catch (_: Exception) { }
            try {
                NetworkInterface.getNetworkInterfaces()?.toList()?.forEach { ni ->
                    if (!ni.isUp || ni.isLoopback || ni.name.startsWith("tun")) return@forEach
                    if (ni.inetAddresses.toList().any { global(it) }) return true
                }
            } catch (_: Exception) { }
            return false
        }

        class PEntry(val ppid: Int, val uid: Int, val cmd: String)

        fun procTable(): Map<Int, PEntry> {
            val m = HashMap<Int, PEntry>()
            File("/proc").listFiles()?.forEach { f ->
                val pid = f.name.toIntOrNull() ?: return@forEach
                try {
                    val st = File(f, "stat").readText()
                    val ppid = st.substring(st.lastIndexOf(')') + 2).split(" ")[1].toInt()
                    val uid = try { android.system.Os.stat(f.path).st_uid } catch (_: Exception) { -1 }
                    val cmd = try { File(f, "cmdline").readText().replace('\u0000', ' ') } catch (_: Exception) { "" }
                    m[pid] = PEntry(ppid, uid, cmd)
                } catch (_: Exception) { }
            }
            return m
        }

        /** ریشه‌ها و همهٔ نوادگانشان را با SIGKILL می‌بندد (اول فهرست کامل، بعد کشتن — تا فرزندان یتیم جا نمانند). */
        fun killAll(roots: Set<Int>) {
            if (roots.isEmpty()) return
            val me = android.os.Process.myPid()
            repeat(2) {
                val tab = procTable()
                val kids = HashMap<Int, MutableList<Int>>()
                tab.forEach { (pid, e) -> kids.getOrPut(e.ppid) { ArrayList() }.add(pid) }
                val all = LinkedHashSet<Int>()
                fun walk(p: Int) { if (p != me && all.add(p)) kids[p]?.forEach { walk(it) } }
                roots.forEach { if (tab.containsKey(it)) walk(it) }
                // 0.11.9 fix: not all.reversed() — with compileSdk 35 Kotlin binds it to Java 21 LinkedHashSet.reversed() (Android 15+ only):
                // NoSuchMethodError «race-drop» crashed every race on Android 11 (CI emulator). asReversed() is the stdlib view.
                all.toList().asReversed().forEach { try { android.system.Os.kill(it, 9) } catch (_: Exception) { try { android.os.Process.killProcess(it) } catch (_: Exception) { } } }
                if (all.isEmpty()) return
                Thread.sleep(200)
            }
        }

        /** 0.11.10 (Play Protect / targetSdk 36): the pid from the public Process.toString() of Android's libcore («Process[pid=1234,
         *  hasExited=false]»); the private-field reflection (a non-SDK interface) is only the fallback for a runtime that does not print it. */
        fun pidOf(p: Process): Int {
            Regex("""pid=(\d+)""").find(p.toString())?.groupValues?.get(1)?.toIntOrNull()?.let { return it }
            return try { p.javaClass.getDeclaredField("pid").apply { isAccessible = true }.getInt(p) } catch (_: Throwable) { -1 }
        }

        /**
         * پروسه‌های جامانده (aether/psiphon از اجرای قبلی یا بعد از crash): هر پروسه‌ای که از nativeLibraryDir یا filesDir ما اجرا شده
         * یا هم‌uid برنامه است (برنامه فقط یک پروسه دارد؛ هر پروسهٔ دیگرِ این uid موتور است).
         */
        fun killStale(ctx: Context): Int {
            val lib = ctx.applicationInfo.nativeLibraryDir; val files = ctx.filesDir.path
            val me = android.os.Process.myPid(); val myUid = android.os.Process.myUid()
            val roots = HashSet<Int>()
            procTable().forEach { (pid, e) ->
                if (pid == me || e.cmd.isEmpty()) return@forEach
                if (e.cmd.startsWith(lib) || e.cmd.contains("$files/") || e.cmd.contains("libaether.so") || e.cmd.contains("libpsiphon.so") || e.uid == myUid) roots.add(pid)
            }
            killAll(roots)
            if (roots.isNotEmpty()) Log.i("RahVPN", "RAH_KILLSTALE killed=${roots.size}")
            return roots.size
        }

        /**
         * همهٔ روش‌ها هم‌زمان (RaceAsync ویندوز)؛ روش‌های با خروجی غیرایرانی برتری دارند: اگر روش دیگری زودتر وصل شد،
         * تا مدتی متناسب با زمان آن (۱۰ تا ۳۰ ثانیه) منتظر آن‌ها می‌مانیم. سقف کل: Plan.deadline (۹۰ / ۱۵۰ Hybrid / ۱۸۰ Outline و مستقیم).
         */
        /**
         * 0.11.6a (پورت WaitPortsFreeAsync ویندوز، E108): پورت‌های روش‌ها تا ۵ ثانیه باید آزاد شوند. قبلاً بلافاصله بعد از قطع/لغو،
         * موتوری که هنوز بسته نشده بود پورت را نگه می‌داشت، موتور تازه روی همان پورت bind نمی‌کرد و همان لحظه «موتور بسته شد» (E103)
         * — یکی از علت‌های «گاهی وصل می‌شود، گاهی نه» در اتصال پشت‌سرهم. پورت‌های هنوز بسته: نامشان برگردانده می‌شود.
         */
        fun waitPortsFree(ports: List<Int>, maxMs: Long = 5000): List<Int> = Ports.waitFree(ports, maxMs)

        /**
         * 0.12.0 scanners (port of Windows RaceAsync, 76c5c52): WireGuard endpoints come from BPB-Warp-Scanner (BpbScan) instead of aether's own
         * scan. Cached per network → instant; otherwise the scan runs in the background and only the WireGuard engines wait for it. The cached BPB
         * best also feeds gool-classic's WireGuard outer hop (--wiw-outer).
         */
        private fun startScans(ctx: Context, all: List<Candidate>, totalSec: Int, log: (String) -> Unit, cancelled: () -> Boolean) {
            bpb = null; bpbNat64 = null; ws = null; scanTotalSec = totalSec
            val everyone = all.flatMap { listOf(it) + it.warpsC }
            startWarpscout(ctx, everyone, totalSec, log, cancelled)
            startBpbNat64(ctx, everyone, totalSec, log, cancelled)
            if (everyone.none { it.bpbEligible }) return
            val xray = "${ctx.applicationInfo.nativeLibraryDir}/libxray.so"
            if (!File(xray).exists()) { log("BPB-Warp-Scanner: libxray.so نیست؛ WireGuard با اسکن خود موتور"); return }
            val dir = bpbDir(ctx).apply { mkdirs() }; val key = NetWatch.scanNetKey(ctx); val fresh = freshScan; val n = BpbWarp.countFor(totalSec)
            val cached = if (fresh) null else BpbScan.cached(dir, key)
            val task = java.util.concurrent.FutureTask { BpbScan.run(dir, xray, key, n, fresh, cancelled = cancelled).also { o -> o.lines.forEach(log) } }
            bpb = task; thread(isDaemon = true, name = "bpb-scan") { task.run() }
            log(if (cached != null) "BPB-Warp-Scanner: نشانی‌های WireGuard این شبکه از اسکن قبلی (${cached.ranked.size} نشانی، بدون اسکن تازه)"
                else "BPB-Warp-Scanner: اسکن $n نشانی WireGuard با نویز UDP (${BpbWarp.NOISE_TYPE} ${BpbWarp.NOISE_PACKET} بایت، ${BpbWarp.NOISE_DELAY} میلی‌ثانیه ×${BpbWarp.NOISE_COUNT}) و آزمون تأخیر واقعی (Xray)")
            cached?.ranked?.firstOrNull()?.let { best -> all.filter { it.useWiwOuter(best.endpoint) }.forEach { log("${it.name}: WireGuard بیرونی روی بهترین نشانی BPB (${best.endpoint})") } }
        }

        /**
         * 0.12.0 scanners (port of Windows RaceAsync, c7bede9): MASQUE-over-HTTP/2 endpoints come from warpscout (WarpscoutScan) instead of
         * aether's own scan. Cached per network and key → instant; otherwise warpscout scans in the background and only the MASQUE engines
         * wait for it (WarpscoutPlan.waitMs). NAT64 keys only with IPv6.
         */
        private fun startWarpscout(ctx: Context, everyone: List<Candidate>, totalSec: Int, log: (String) -> Unit, cancelled: () -> Boolean) {
            val keys = everyone.mapNotNull { it.wsKey }.distinct()
            if (keys.isEmpty()) return
            val exe = "${ctx.applicationInfo.nativeLibraryDir}/${WarpscoutPlan.LIB}"
            if (!File(exe).exists()) { log("warpscout: ${WarpscoutPlan.LIB} نیست؛ MASQUE با اسکن خود موتور"); return }
            val jobs = WarpscoutScan.jobs(keys, Methods.NAT64_PREFIXES)
            if (jobs.isEmpty()) return
            val dir = wsDir(ctx).apply { mkdirs() }; val key = NetWatch.scanNetKey(ctx); val fresh = freshScan; val v6 = lastV6
            val sample = WarpscoutPlan.sampleFor(totalSec)
            val task = java.util.concurrent.FutureTask { WarpscoutScan.run(exe, dir, key, jobs, sample, WarpscoutPlan.scanCapMs(totalSec), fresh, v6, cancelled).also { o ->
                o.lines.forEach(log)
                o.sniSearch?.let { t -> thread(isDaemon = true) { t.join(); log(o.sniFound?.let { "warpscout find-sni: SNI $it passes this network → the next connect scans MASQUE with it" }
                    ?: "warpscout find-sni: no SNI got a MASQUE endpoint through on this network") } }
            } }
            ws = task; thread(isDaemon = true, name = "warpscout-scan") { task.run() }
            log("warpscout ${WarpscoutPlan.VERSION}: MASQUE (${WarpscoutPlan.PROTO}) endpoints for ${jobs.joinToString(", ") { it.first }} — in-tunnel check (-P), " +
                "${WarpscoutPlan.targets(sample)} endpoints, SNI ${WarpscoutScan.sniFor(dir, key)}" + if (fresh) " (fresh scan)" else " (this network's cache first)")
        }

        /**
         * 0.12.0 scanners (port of Windows a97d4e6): WireGuard over NAT64 («wg-nat64-<cc>», Hybrid's «hybrid-wg-nat64») on BPB-Warp-Scanner
         * endpoints inside each gateway's /96 (BpbScan.runNat64: one xray for all gateways, cache per network + gateway). Without IPv6 nothing
         * is scanned and those engines keep aether's own scan.
         */
        private fun startBpbNat64(ctx: Context, everyone: List<Candidate>, totalSec: Int, log: (String) -> Unit, cancelled: () -> Boolean) {
            val ccs = everyone.mapNotNull { it.bpbNat64Cc }.distinct()
            if (ccs.isEmpty()) return
            val xray = "${ctx.applicationInfo.nativeLibraryDir}/libxray.so"
            if (!File(xray).exists()) { log("BPB-Warp-Scanner NAT64: libxray.so نیست؛ WireGuard روی NAT64 با اسکن خود موتور"); return }
            val gws = Methods.NAT64_PREFIXES.filter { it.first in ccs }.map { it.first to it.second }
            bpbNat64Gateways = gws.size
            val dir = bpbDir(ctx).apply { mkdirs() }; val key = NetWatch.scanNetKey(ctx); val fresh = freshScan; val v6 = lastV6
            val per = BpbPlan.nat64Count(totalSec, gws.size)
            val task = java.util.concurrent.FutureTask { BpbScan.runNat64(dir, xray, key, gws, per, fresh, v6, cancelled = cancelled).also { o -> o.lines.forEach(log) } }
            bpbNat64 = task; thread(isDaemon = true, name = "bpb-nat64-scan") { task.run() }
            log("BPB-Warp-Scanner NAT64: WireGuard روی دروازه‌های ${gws.joinToString("، ") { it.first }} — $per نشانی برای هر دروازه داخل /96 آن، همان نویز و آزمون تأخیر واقعی")
        }

        fun race(ctx: Context, mode: Mode, region: String?, opts: MethodOpts, log: (String) -> Unit, cancelled: () -> Boolean, connectWait: Int = 0,
                 scanSec: Int = ScanLevel.DEFAULT, fullScan: Boolean = ScanKind.DEFAULT): Candidate? {
            // 0.11.9: یک بودجهٔ کل از «اتصال» تا انتخاب روش (زمان اسکن / نوع اتصال / مهلت اتصال؛ RaceBudget ویندوز)
            val budget = RaceBudget(ScanLevel.of(scanSec), connectWait, fullScan)
            val start = System.currentTimeMillis()
            fun el() = System.currentTimeMillis() - start
            log("زمان اسکن: ${budget.level.title}" + (budget.totalMs?.let { " — انتخاب روش حداکثر تا ثانیهٔ ${it / 1000}" } ?: " — بدون سقف کلی (هر مرحله مهلت خودش را دارد)") +
                " • مهلت اتصال: ${ConnectWait.title(budget.connectWaitSec)} (تا ثانیهٔ ${budget.giveUpAtMs(mode) / 1000})" + " • نوع اتصال: ${ScanKind.title(budget.full)}")
            val strays = killStale(ctx)
            if (strays > 0) log(Err.note(Err.StraysKilled, "$strays پردازش"))
            // Hybrid NAT64 ندارد؛ تشخیص IPv6 لازم نیست
            // Hybrid هم: «خودکار» در بخش WARP با IPv6 یک WireGuard روی NAT64 اضافه می‌کند
            val v6 = detectIPv6(ctx)
            lastV6 = v6
            var all = forMode(ctx, mode, region, opts, v6)
            // 0.11.9 fix (E301 میدانی، RouteCuts ویندوز): روشی که مسیر خارجش همین تازگی قطع شد (DropDiag ROUTE) ۱۰ دقیقه روی همین شبکه
            // کنار می‌رود؛ همه کنار رفته = همه اجرا (هرگز بی‌اتصال)؛ مسابقهٔ تک‌روشی دست نمی‌خورد
            lastRaceSize = all.size
            run {
                val f = RouteCuts.filter(all, { it.name }, RouteCuts.shared.active(NetWatch.uplinkId(ctx), RouteCuts.now()))
                if (f.skipped.isNotEmpty()) log("مسیر خارج این روش‌ها تازه قطع شد (عیب‌یابی E301) → در این مسابقه اجرا نمی‌شوند (تا ${RouteCuts.COOLDOWN_SEC / 60} دقیقه): " + f.skipped.joinToString("، "))
                else if (f.allCut) log("مسیر خارج همهٔ روش‌های این حالت تازه قطع شده بود → همه دوباره امتحان می‌شوند (بی‌اتصال نمی‌مانید)")
                all = f.kept
            }
            if (all.isEmpty()) {
                log(Err.note(Err.NoCandidates, if ((mode == Mode.Outline || mode == Mode.Direct) && !v6) "شاخهٔ «فقط NAT64» بدون IPv6 اجرا نمی‌شود؛ «Psiphon» یا «هر دو» را انتخاب کنید" else mode.name))
                return null
            }
            if ((mode == Mode.Outline || mode == Mode.Auto) && !v6 && all.any { it.outline && !it.pure })
                log("اینترنت IPv6 ندارد؛ شاخهٔ NAT64 روش‌های Outline/اتصال مستقیم اجرا نمی‌شود و فقط شاخهٔ Psiphon مسابقه می‌دهد.")
            if (all.any { it.nat64 && !it.outline } && !v6)
                log("⚠ " + Err.note(Err.NoIPv6, "روش‌های NAT64 احتمالاً وصل نمی‌شوند (اینترنت همراه معمولاً IPv6 دارد)"))
            startScans(ctx, all, budget.level.totalSec, log, cancelled)
            // 0.11.6a: موج‌های شروع (StartPlan) — در خودکار اول Psiphon و WARP ساده، بعد بقیه (رفع E102 زیر بار، پورت 6f0d008)
            StartPlan.delays(all.map { it.spec }).forEachIndexed { i, d -> all[i].startAfter(d) }
            val busy = waitPortsFree(all.flatMap { it.localPorts })
            // 0.11.6a: پوشه‌های Psiphon تازه از پوشهٔ گرم (فهرست سرورها) — همهٔ موتورها الان بسته‌اند
            val seeded = all.flatMap { listOfNotNull(it, it.upstreamC) + it.warpsC }.filter { it.seedPsiphon() }.map { it.name }
            if (seeded.isNotEmpty()) log("فهرست سرورهای Psiphon برای ${seeded.joinToString("، ")} از اتصال‌های قبلی گرم شد")
            if (busy.isNotEmpty()) log(Err.note(Err.PortsBusy, "پورت‌های ${busy.joinToString(",")} بعد از ۵ ثانیه هنوز آزاد نشده‌اند"))
            log("اجرای هم‌زمان ${all.size} روش (حالت ${mode.name}${if (freshScan) "، اسکن تازه" else ""}): ${all.joinToString("، ") { it.name + if (it.startDelay > 0) " (+${it.startDelay} ث)" else "" }}")
            val q = LinkedBlockingQueue<Pair<Candidate, Boolean>>()
            all.forEach { c -> thread(isDaemon = true, name = "cand-${c.name}") { q.put(c to try { c.run() } catch (_: Throwable) { false }) } }
            val pending = all.toMutableList()
            var winner: Candidate? = null
            // 0.11.9: مسابقهٔ دو مرحله‌ای (RaceJudge ویندوز) به‌جای «اولین وصل‌شده برنده»
            val judge = RaceJudge(Plan.prefersForeign(mode, opts.directBranch), budget, RaceJudge.psiphonHandicap(mode, opts.directBranch))   // 0.11.9: حاشیهٔ ۶۰٪ سایفون مستقیم جز با انتخاب صریح کاربر
            val byEntry = HashMap<RaceJudge.Entry, Candidate>()
            val pings = HashMap<RaceJudge.Entry, java.util.concurrent.Future<Int>>()
            val pool = java.util.concurrent.Executors.newCachedThreadPool { r -> Thread(r, "race-probe").apply { isDaemon = true } }
            val deadline = budget.giveUpAtMs(mode); val selectBy = budget.connectDeadlineMs(mode)
            var overNoted = false
            var nextTick = 10_000L
            try {
                while (pending.isNotEmpty() && !cancelled()) {
                    val p1 = judge.phase1EndMs
                    val until = if (p1 != null && p1 < deadline) p1 else deadline
                    val now = el(); val left = until - now
                    if (!overNoted && judge.entries.isEmpty() && budget.totalMs != null && now >= selectBy) {
                        overNoted = true
                        log("⚠ تا سقف ${budget.totalMs!! / 1000} ثانیه هیچ روشی وصل نشد (اینترنت کند)؛ تا ثانیهٔ ${deadline / 1000} منتظر اولین اتصال می‌مانم و همان را بی‌درنگ انتخاب می‌کنم")
                    }
                    if (left <= 0) {
                        if (judge.entries.isEmpty()) {
                            log("[${Err.RaceFailed}] زمان ${deadline / 1000} ثانیه تمام شد؛ این روش‌ها روی اینترنت شما وصل نشدند: " + pending.joinToString("، ") { it.name } +
                                if (budget.totalMs != null) " (زمان اسکن ${budget.level.title}؛ با گزینهٔ بلندتر فرصت بیشتری دارند)" else "")
                            // v0.11.0: aether با دروازهٔ بسته خارج نمی‌شود؛ علت هر موتور WARP از لاگ خودش (E119–E122)
                            pending.filter { !it.outline }.forEach { c -> Plan.warpDiag(c.logTail())?.let { (code, d) -> log("✗ ${c.name}: " + Err.note(code, d)) } }
                        }
                        break
                    }
                    if (now >= nextTick) {
                        nextTick += 10_000
                        if (judge.entries.isEmpty()) log("… ${now / 1000} ثانیه — هنوز تلاش: " + pending.joinToString("، ") { c -> c.stage?.let { "${c.name} ($it)" } ?: c.name })
                    }
                    val (c, ok) = q.poll(minOf(left, nextTick - now, 500).coerceAtLeast(1), TimeUnit.MILLISECONDS) ?: continue
                    pending.remove(c)
                    if (!ok) { if (!cancelled()) log("✗ ${c.name}: ${c.why ?: "وصل نشد"}"); continue }
                    log("✓ ${c.name} در ${c.tookMs / 1000} ثانیه وصل شد (${c.trace?.loc}، ${c.trace?.colo}، ثانیهٔ ${"%.1f".format(java.util.Locale.US, el() / 1000.0)} از «اتصال»)" +
                        if (c.outline) (if (c.nat64Active) " — NAT64 از دروازهٔ ${c.gateway}" else if (c.psiphon) " — Psiphon از راهبرد عبور" else "") else "")
                    c.notice?.let { log("⚠ $it") }
                    c.peerNote?.let { log("   ${c.name}: $it") }
                    val firstOne = judge.entries.isEmpty()
                    // 0.11.6a/0.11.9: «خارجی» از خروجی واقعی همین اتصال (loc)، نه فقط برچسب روش
                    val en = judge.connected(c.name, ForeignPref.isForeign(c.foreign, c.trace?.loc), el(), c.trace?.isWarp == true)
                    byEntry[en] = c
                    val port = c.port
                    pings[en] = pool.submit<Int> { RaceProbe.ping(port, cancelled) }   // پینگ همان لحظهٔ وصل شدن، هم‌زمان با بقیهٔ مسابقه
                    if (firstOne && pending.isNotEmpty()) log("مرحلهٔ ۱ (پینگ): تا ثانیهٔ ${judge.phase1EndMs!! / 1000} روش‌های دیگر هم فرصت دارند")
                }
                if (judge.entries.isNotEmpty() && !cancelled()) {
                    // پایان مرحلهٔ ۱: روش‌های هنوز وصل‌نشده کنار می‌روند (پهنای باند آزمون مرحلهٔ ۲ را نگیرند)
                    if (pending.isNotEmpty()) {
                        log("مرحلهٔ ۱ در ثانیهٔ ${el() / 1000} تمام شد؛ این روش‌ها تا این لحظه وصل نشدند و کنار رفتند: " + pending.joinToString("، ") { it.name })
                        val drop = pending.toList(); thread(isDaemon = true, name = "race-drop") { drop.forEach { it.dispose() } }
                    }
                    val groups = judge.entries.map { it.group }.distinct().size
                    val plan = budget.after(el(), minOf(groups, budget.finalists))
                    fun waitAll(fs: Collection<java.util.concurrent.Future<*>>, maxMs: Long) {
                        val end = System.currentTimeMillis() + minOf(maxMs, budget.leftMs(el()))
                        while (System.currentTimeMillis() < end && !cancelled() && fs.any { !it.isDone }) Thread.sleep(50)
                    }
                    waitAll(pings.values, plan.pingWaitMs)
                    for ((e, f) in pings) e.ping = if (f.isDone) try { f.get() } catch (_: Exception) { -1 } else -1
                    log("پینگ: " + judge.entries.sortedBy { if (it.ping < 0) Int.MAX_VALUE else it.ping }.joinToString("، ") { "${it.name} ${Latency.format(it.ping)}" })
                    val finalists = judge.pickFinalists()
                    val losers = judge.entries.filter { it !in finalists }.map { byEntry[it]!! }
                    if (losers.isNotEmpty()) thread(isDaemon = true, name = "race-losers") { losers.forEach { it.dispose() } }
                    if (finalists.size == 1 || !plan.phase2) {
                        val pw = judge.pingWinner(finalists)!!
                        winner = byEntry[pw]
                        if (finalists.size > 1) log("⚠ برای آزمون تأخیر و پهنای باند وقت نماند؛ بهترین پینگ انتخاب شد")
                    } else if (!cancelled()) {
                        val dMs = plan.delayMs.toInt(); val bMs = plan.bandwidthMs.toInt()
                        log("مرحلهٔ ۲ (آزمون تأخیر HTTPS ${"%.1f".format(java.util.Locale.US, dMs / 1000.0)} ثانیه، بعد دانلود ${RaceJudge.BW_BYTES / 1000} کیلوبایت تا ${"%.1f".format(java.util.Locale.US, bMs / 1000.0)} ثانیه): " + finalists.joinToString("، ") { it.name })
                        val phaseEnd = System.currentTimeMillis() + minOf(plan.delayMs + plan.bandwidthMs + 3000, budget.leftMs(el()))
                        val stop = { cancelled() || System.currentTimeMillis() >= phaseEnd }
                        val tests = finalists.associateWith { e -> val p = byEntry[e]!!.port
                            pool.submit<Pair<List<Int>, Pair<Long, Int>>> { RaceProbe.delayTest(p, dMs, stop) to RaceProbe.bandwidth(p, bMs, stop) } }
                        waitAll(tests.values, phaseEnd - System.currentTimeMillis())
                        for ((e, f) in tests) {
                            val r = if (f.isDone) try { f.get() } catch (_: Exception) { null } else null
                            if (r != null) judge.scored(e, r.first, r.second.first, r.second.second) else judge.scored(e, emptyList(), 0, bMs)
                        }
                        for (e in finalists) log(if (e.stable) "   ${e.name}: میانه ${Latency.format(e.median)}، موفق ${e.ok} از ${e.total}، دانلود ${"%.0f".format(java.util.Locale.US, e.kbps)} کیلوبایت بر ثانیه (${e.bwBytes / 1000} کیلوبایت در ${"%.1f".format(java.util.Locale.US, e.bwMs / 1000.0)} ثانیه)، امتیاز ${"%.0f".format(java.util.Locale.US, e.score)} (تأخیر ${"%.0f".format(java.util.Locale.US, e.delayPart)} + پهنای باند ${"%.0f".format(java.util.Locale.US, e.bwPart)})" +
                                (if (RaceJudge.unstable(e.name) && RaceJudge.psiphonHandicap(mode, opts.directBranch)) " — سایفون مستقیم: فقط با امتیاز دست‌کم ${(RaceJudge.PSIPHON_PHASE2_MARGIN * 100).toInt()}٪ بهتر از بهترین روش دیگر برنده می‌شود" else "")
                            else "   ${e.name}: ناپایدار (موفق ${e.ok} از ${e.total}، دانلود ${"%.0f".format(java.util.Locale.US, e.kbps)} کیلوبایت بر ثانیه)")
                        val w = judge.winner(finalists)!!
                        judge.psiphonHeldBack?.let { log("   ${it.name} امتیاز بهتری داشت ولی کمتر از ${(RaceJudge.PSIPHON_PHASE2_MARGIN * 100).toInt()}٪ بهتر از بهترین روش دیگر بود؛ کنار رفت") }
                        if (!w.stable) log("⚠ آزمون تأخیر روی هیچ نامزدی پایدار نبود؛ بهترین پینگ انتخاب شد")
                        winner = byEntry[w]
                    }
                    winner?.let { log("انتخاب: ${it.name} در ثانیهٔ ${"%.1f".format(java.util.Locale.US, el() / 1000.0)} از «اتصال»" + (budget.totalMs?.let { t -> " (سقف ${t / 1000})" } ?: "")) }
                }
            } finally { pool.shutdownNow() }
            lastFailure = if (winner == null && !cancelled()) RaceSummary.line(mode.name, all.map { it.name to (it.why ?: if (it in pending) "[${Err.Timeout}]" else null) }) else null
            all.forEach { if (it !== winner) it.dispose() }
            if (cancelled()) { winner?.dispose(); return null }
            return winner
        }
    }
}
