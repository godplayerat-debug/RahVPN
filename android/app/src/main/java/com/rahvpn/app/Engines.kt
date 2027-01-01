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
            val deadline = System.currentTimeMillis() + timeoutMs
            return Socket().use { s ->
                // debug: soTimeout is per-read; shrink it to the remaining absolute budget before each stage
                fun arm() { val left = deadline - System.currentTimeMillis(); if (left <= 0) throw java.net.SocketTimeoutException("trace deadline"); s.soTimeout = left.toInt() }
                arm(); s.connect(InetSocketAddress("127.0.0.1", port), (deadline - System.currentTimeMillis()).toInt().coerceAtLeast(1)); arm() // debug P1: connect gets remaining, not full timeout
                val o = s.getOutputStream(); val i = DataInputStream(s.getInputStream()); val b = ByteArray(512)
                o.write(byteArrayOf(5, 1, 0)); arm(); i.readFully(b, 0, 2)
                if (b[1].toInt() != 0) return null
                val host = "www.cloudflare.com".toByteArray()
                o.write(byteArrayOf(5, 1, 0, 3, host.size.toByte()) + host + byteArrayOf(0, 80))
                arm(); i.readFully(b, 0, 4)
                if (b[1].toInt() != 0) return null
                val rest = when (b[3].toInt()) {
                    1 -> 6; 4 -> 18
                    3 -> { arm(); i.readFully(b, 0, 1); (b[0].toInt() and 0xff) + 2 }
                    else -> return null
                }
                arm(); i.readFully(b, 0, rest)
                arm(); o.write("GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n".toByteArray())
                val out = ByteArrayOutputStream()
                while (out.size() < 8192) { arm(); val n = i.read(b); if (n <= 0) break; out.write(b, 0, n) } // debug P1: arm per read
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
        // aether پایه‌ای را که دو بار پشت‌سرهم زود قطع شده ۳۰۰ ثانیه کنار می‌گذارد؛ بعد از برگشت شبکه همان پایه‌ها تنها راه‌های باز هستند.
        // AETHER_ROUTE_SNIFF=0: sniff مسیر خاموش (فشار/کندی بی‌دلیل در تست میدانی).
        for ((k, v) in Plan.ENGINE_ENV) pb.environment()[k] = v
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
 *  - Rah: موتور librahoutline.so (اتصال مستقیم = ByeDPI، حالت direct) با شاخهٔ NAT64، یا شاخهٔ Psiphon (aether --upstream روی همان موتور)
 *  - Hybrid: rah-outline -mode hybrid + دو موتور WARP (WireGuard و MASQUE) که از لحظهٔ اتصال گرم‌اند
 *  - ۰٫۱۳: Tor (TorRunner، SOCKS روی 10880)، Fenix/Ghost/Wg (xray روی پورت خودشان؛ Ghost با واسط مسابقه‌ای یا REALITY مستقیم)
 */
class Candidate(private val ctx: Context, val spec: Spec, private val v6: Boolean, region: String? = null) {
    val name = spec.name; val port = spec.port
    val psiphon = spec.psiphon; val nat64 = spec.nat64; val foreign = spec.foreign
    val outline = spec.kind == Spec.Kind.Rah || spec.kind == Spec.Kind.Hybrid
    val direct = name.startsWith("direct-") || name == "hybrid-up-nat64"   // Hybrid NAT64 upstream is Direct/ByeDPI too
    val hybrid = spec.kind == Spec.Kind.Hybrid
    val helperPort = spec.helperPort
    val title: String get() = when (spec.kind) {
        Spec.Kind.Tor -> "Tor"
        Spec.Kind.Fenix -> "VPN فایرفاکس"
        Spec.Kind.Ghost -> "Ghostunnel"
        Spec.Kind.Veilora -> "Veilora"
        Spec.Kind.SmartAi -> "کانفیگ رایگان هوشمند"
        Spec.Kind.Wg -> when (spec.source) { "windscribe" -> "Windscribe"; "proton" -> "Proton VPN"; else -> "کانفیگ رایگان" }
        else -> when {
            hybrid -> "Hybrid"
            outline -> "اتصال مستقیم" + if (psiphon) " + Psiphon" else if (spec.pure) " (بدون سرور)" else if (spec.freeBranch) " + کانفیگ رایگان" else if (spec.ghostBranch) " + Ghostunnel" else " + NAT64"
            spec.reverse -> "WARP از داخل Psiphon"
            psiphon -> "Psiphon"; nat64 -> "اتصال با NAT64"; name == "wg" -> "WireGuard"
            name.startsWith("gool") || name == "mim" -> "WARP در WARP"
            else -> "MASQUE"
        }
    }
    private val lib = ctx.applicationInfo.nativeLibraryDir
    private val workDir = ctx.filesDir
    private val idDir = File(ctx.filesDir, "id/$name").apply { mkdirs() }.path
    /** پوشهٔ دادهٔ Psiphon (ممکن است با روش هم‌خانواده شریک باشد: Plan.psiphonDirKey). */
    private val psiphonDir = File(ctx.filesDir, "id/${Plan.psiphonDirKey(name)}/psiphon").apply { mkdirs() }.path
    private val logs = File(ctx.filesDir, "logs").apply { mkdirs() }
    private var argv: List<String>?
    private val helperArgv: List<String>?
    private val warps: List<Candidate>?
    /** Hybrid: موتور بالادست بخش «اتصال مستقیم» (NAT64 یا Psiphon)؛ null = مستقیم واقعی. */
    private val upstream: Candidate?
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
    /** موتور xray روش‌های Fenix/Ghost/Wg و موتور Tor؛ بعد از برنده شدن زنده می‌مانند تا dispose. */
    @Volatile private var xray: XrayRunner? = null
    @Volatile private var singBox: SingBoxRunner? = null
    @Volatile private var tor: TorRunner? = null
    /** Ghost: واسط برندهٔ مسابقه (تا پایان اتصال Ghost زنده می‌ماند) و همهٔ واسط‌های شروع‌شده برای پاک‌سازی. */
    @Volatile private var chainUp: Candidate? = null
    @Volatile private var ghostUps: List<Candidate> = emptyList()
    var trace: Trace? = null; var tookMs = 0L
    /** Explicit free.list=iran: an Iran exit is the chosen exit (runner + TUN verdict accept it). */
    @Volatile var iranExitAllowed = false
    /** «مرورگرها»: locked country of this browser profile ("" = method auto pick, null = not a browser engine). */
    @Volatile var countryOverride: String? = null
    /** «مرورگرها»: Ghost uplink port base of this profile (0 = the main connection's 10886..). */
    @Volatile var uplinkBase = 0
    /** field1 stability: THIS candidate's Fenix pass expiry (unix sec); renewal reads only this, never a shared global. */
    @Volatile var fenixPassExp: Long? = null
    @Volatile private var fenixRenewing = false
    /** Credentials already expired (own Fenix pass, or the chain intermediate's): same-config restart cannot heal. */
    val credsExpired: Boolean get() =
        (spec.kind == Spec.Kind.Fenix && fenixPassExp != null && fenixPassExp!! <= System.currentTimeMillis() / 1000) ||
        (chainUp?.credsExpired ?: false)

    init {
        val id = idDir
        val aetherTail = { bind: Int, v6Flag: String, quick: String ->
            listOf("--bind", "127.0.0.1:$bind", "--scan", "turbo", v6Flag, quick) + (if (StabilityPlan.fragmentFor(App.stabilityObf(ctx))) listOf("--fragment") else emptyList()) + listOf("--config", "$id/aether.toml", "--masque-config", "$id/aether-masque.toml")
        }
        when (spec.kind) {
            Spec.Kind.Aether -> {
                // با --psiphon پروکسی خروجی خارجی روی --psiphon-bind است (= port)؛ تونل خود aether روی port+10
                val chained = "--psiphon" in spec.args.split(" ")
                // WARP از داخل Psiphon (--psiphon-reverse): تونل WARP روی port، پراکسی خود Psiphon روی port+100 (نه پیش‌فرض مشترک 1821)
                // --psiphon-config همیشه هست (حتی زنجیره‌ای warp-psiphon/wg-psiphon): بدون آن psiphon-tunnel-core
                // در اندروید DNS ندارد و زنجیره هرگز وصل نمی‌شد (تست میدانی: WARP در Psiphon خراب بود)
                seedPsiphonDir()
                val ps = if (!psiphon) emptyList() else listOf("--psiphon-bin", "$lib/libpsiphon.so", "--psiphon-dir", psiphonDir,
                    "--psiphon-config", dnsConfig(ctx, id)) +
                    (if (chained) listOf("--psiphon-bind", "127.0.0.1:$port") else emptyList()) +
                    (if (spec.reverse) listOf("--psiphon-bind", "127.0.0.1:${port + 100}") else emptyList()) +
                    (spec.region?.let { listOf("--psiphon-region", it) } ?: emptyList())
                argv = listOf("$lib/libaether.so") + spec.args.split(" ").filter { it.isNotEmpty() } + ps +
                    aetherTail(if (chained) port + 10 else port, if (nat64) "-6" else "-4", if (freshScan) "--no-quick-reconnect" else "--quick-reconnect")
                helperArgv = null; warps = null; upstream = null
            }
            Spec.Kind.Rah -> {
                // شاخهٔ NAT64: فقط از دروازه (بدون دروازه = شکست). شاخهٔ Psiphon: با IPv6 از دروازه اگر جواب داد، وگرنه مستقیم.
                // Windows Candidate: free branch gets no -nat64 at all (its exit is the free server); ghost keeps
                // the gateway option without -nat64-fallback-direct=false; pure gets no NAT64.
                val n64 = if (v6 && !spec.pure && !spec.freeBranch) listOf("-nat64", Methods.nat64Arg) + (if (nat64) listOf("-nat64-fallback-direct=false") else emptyList()) else emptyList()
                helperArgv = listOf("$lib/librahoutline.so", "-mode", "direct", "-listen", "127.0.0.1:$helperPort") + n64 +
                    listOf("-cache", "$id/strategy", "-find-timeout", "75s") + spec.engineArgs.split(" ").filter { it.isNotEmpty() } +
                    listOf("-ciadpi", "$lib/libciadpi.so") +
                    // Windows 0.12.0-cf: only the truly serverless Direct (pure) gets the Cloudflare route
                    // (-cf-cache, per-network clean IPs); NAT64/Psiphon/free/ghost branches are not Direct.
                    (if (spec.pure) listOf("-cf-cache", Plan.cfCacheFile(id, NetWatch.uplinkId(ctx))) else emptyList())
                argv = if (!psiphon) null else listOf("$lib/libaether.so", "--psiphon-only", "--psiphon-bin", "$lib/libpsiphon.so",
                    "--psiphon-config", dnsConfig(ctx, id), "--upstream", "socks5://127.0.0.1:$helperPort", "--psiphon-dir", psiphonDir) +
                    (spec.region?.let { listOf("--psiphon-region", it) } ?: emptyList()) +
                    aetherTail(port, "-4", "--quick-reconnect")
                warps = null
                upstream = spec.upstream?.let { Candidate(ctx, it, v6) }   // direct-free / direct-ghost xray (dialed through the helper)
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
                argv = null
            }
            // روش‌های ۰٫۱۳ پروسهٔ aether/rah-outline ندارند؛ موتورشان در run* ساخته می‌شود (xray یا tor)
            Spec.Kind.Tor, Spec.Kind.Fenix, Spec.Kind.Ghost, Spec.Kind.Wg, Spec.Kind.Veilora, Spec.Kind.SmartAi, Spec.Kind.VpnGate -> {
                argv = null; helperArgv = null; warps = null; upstream = null
            }
        }
    }

    /** psiphon-cdn از دادهٔ آموخته‌شدهٔ psiphon بذر می‌گیرد، فقط اگر پوشهٔ خودش خالی است. */
    private fun seedPsiphonDir() {
        try {
            val target = File(psiphonDir)
            if (!Plan.shouldSeedPsiphon(name, target.listFiles().isNullOrEmpty())) return
            val src = File(ctx.filesDir, "id/psiphon/psiphon")
            if (!src.isDirectory) return
            src.walkTopDown().forEach { f ->
                if (f.isFile) {
                    val dst = File(target, f.relativeTo(src).path)
                    if (!dst.exists()) { dst.parentFile?.mkdirs(); f.copyTo(dst) }
                }
            }
        } catch (_: Exception) { }
    }

    private fun logFile(n: String) = File(logs, "$n.log")
    val logName get() = when (spec.kind) {
        Spec.Kind.Tor -> "tor"; Spec.Kind.Fenix, Spec.Kind.Ghost, Spec.Kind.Wg, Spec.Kind.Veilora, Spec.Kind.SmartAi -> "xray-$name"
        else -> if (outline && !psiphon) name else "aether-$name"
    }

    /** موتور این روش (بعد از برنده شدن) هنوز زنده است؟ Ghost با واسط، واسطش هم باید زنده باشد. */
    val engineAlive: Boolean get() = when (spec.kind) {
        Spec.Kind.Tor -> tor?.proc?.exited == false
        Spec.Kind.Fenix, Spec.Kind.Wg, Spec.Kind.Veilora, Spec.Kind.SmartAi -> xray?.proc?.exited == false
        Spec.Kind.VpnGate -> singBox?.proc?.exited == false
        Spec.Kind.Ghost -> xray?.proc?.exited == false && (chainUp?.engineAlive ?: true)
        else -> if (outline) helper?.exited == false && (!psiphon || proc?.exited == false) && (upstream?.engineAlive ?: true) else proc?.exited == false
    }

    /** ساخت پروسهٔ aether زیر قفل؛ اگر هم‌زمان Dispose شده باشد ساخته نمی‌شود. */
    /** axis6 E120: this candidate's aether actually spawned in this race (its log is this race's, not a stale file). */
    @Volatile var spawned = false; private set
    /** axis6 E120: engines whose aether log can carry E119-E122 — Hybrid's WARP sub-engines, else an aether candidate itself. */
    fun warpDiagTargets(): List<Candidate> = warps ?: if (spec.kind == Spec.Kind.Aether) listOf(this) else emptyList()
    private fun spawn(restart: Boolean = false): Boolean = synchronized(lock) {
        if (cancelled) return false
        proc = Proc(argv!!, workDir, logFile("aether-$name"), restart, "aether-$name"); spawned = true; true
    }

    /** اجرا و صبر تا وقتی اینترنت واقعاً از داخل این روش کار کند. */
    fun run(): Boolean {
        // تأخیر موجی مسابقهٔ خودکار/خارجی برای همهٔ موتورها (aether/rah/xray) یک‌جا اعمال می‌شود
        if (spec.delay > 0) { stage = "در صف (موج بعد)"; sleepUnlessCancelled(spec.delay * 1000L); if (cancelled) return false }
        val ok = when (spec.kind) {
            Spec.Kind.Tor -> runTor(); Spec.Kind.Fenix -> runFenix(); Spec.Kind.Ghost -> runGhost(); Spec.Kind.Wg -> runWg(); Spec.Kind.Veilora -> runVeilora(); Spec.Kind.SmartAi -> runSmartAi(); Spec.Kind.VpnGate -> runVpnGate()
            else -> if (outline) runRah() else runAether()
        }
        if (ok || cancelled || outline || spec.kind != Spec.Kind.Aether || !App.stabilityRetry(ctx)) return ok
        for (prof in StabilityPlan.retryOrder(App.stabilityObf(ctx), true).drop(1)) {
            if (cancelled) break
            stage = "تلاش با پنهان‌کردن " + StabilityPlan.obf(prof).title
            killTree()
            val base = argv!!.filter { it != "--fragment" }
            argv = if (StabilityPlan.fragmentFor(prof)) base.flatMap { if (it == "--config") listOf("--fragment", it) else listOf(it) } else base
            if (runAether()) return true
        }
        return false
    }

    /** Tor: TorRunner پل‌ها را از تنظیمات می‌خواند و SOCKS را روی TorPlan.PORT (10880) می‌دهد؛ trace سالم = برنده. */
    private fun runTor(): Boolean {
        val t0 = System.currentTimeMillis()
        try {
            stage = "Tor: اتصال از پل"
            val r = if (name == "tor") TorRunner(ctx)
                else TorRunner(ctx, port = port, name = name, dirName = "id/$name")
            tor = r
            if (!r.run(Plan.runDeadlineSec(spec), { cancelled })) {
                why = r.why ?: Err.note(Err.TorBootstrap, "Tor وصل نشد"); return false
            }
            trace = r.trace ?: Trace.viaSocks(port, 7000)
            if (trace == null) { why = Err.note(Err.TorBootstrap, "Tor بالا آمد ولی آزمون خروجی جواب نداد"); return false }
            tookMs = System.currentTimeMillis() - t0; return true
        } catch (e: Exception) { why = Err.note(Err.RaceFailed, "$name: ${e.javaClass.simpleName} ${e.message ?: ""}".trim()); Log.w("RahVPN", "$name: $e"); return false } // debug P1 coded why
    }

    /** Tor stability, soft E301: NEWNYM fresh circuits before any restart/reconnect (TorRunner.softRecover). */
    fun softTorRecover(): Boolean = tor?.softRecover() ?: false

    /** فنیکس: کانفیگ xray از حساب واردشده (FenixNet)؛ null = ورود نیست/منقضی یا سهمیه/سرور جواب نداد. */
    /** VPN Gate: relay list, equal country sampling, sing-box openvpn-client, trace proof. */
    private fun runVpnGate(): Boolean {
        val t0 = System.currentTimeMillis()
        try {
            stage = "VPN Gate: دریافت فهرست سرورها"
            State.log("VPN Gate: " + VpnGatePlan.WARNING)
            val prefs = App.prefs(ctx)
            val csv = try {
                val c = java.net.URL(VpnGatePlan.API_URL).openConnection() as java.net.HttpURLConnection
                c.connectTimeout = 15000; c.readTimeout = 30000
                c.setRequestProperty("User-Agent", "RahVPN/0.13.0")
                c.inputStream.bufferedReader().readText()
            } catch (e: Exception) { why = "VPN Gate: دریافت فهرست نشد (${e.javaClass.simpleName})؛ اول با یک روش دیگر وصل شوید"; return false }
            val picks = VpnGatePlan.picks(VpnGatePlan.parse(csv),
                prefs.getString(VpnGatePlan.COUNTRY_KEY, ""), prefs.getString(VpnGatePlan.PROTO_KEY, ""),
                prefs.getString(VpnGatePlan.SORT_KEY, "speed"), 12)
            if (picks.isEmpty()) { why = "VPN Gate: سروری با تنظیمات شما پیدا نشد"; return false }
            for (r in picks) {
                if (cancelled) return false
                stage = "VPN Gate: " + VpnGatePlan.relayLine(r)
                val cfg = OvpnPlan.singBoxConfig(OvpnPlan.parse(r.ovpnText), port) ?: continue
                val runner = SingBoxRunner(ctx, name, port, cfg); singBox = runner
                if (runner.run(35, { cancelled })) {
                    trace = runner.trace; tookMs = System.currentTimeMillis() - t0
                    notice = "VPN Gate ${r.country} — " + VpnGatePlan.WARNING
                    return true
                }
                why = runner.why; runner.dispose(); singBox = null
                State.log("VPN Gate: ${r.country} ${r.host} جواب نداد؛ سرور بعدی")
            }
            if (why == null) why = "VPN Gate: هیچ سروری جواب نداد"
            return false
        } catch (e: Exception) { why = Err.note(Err.RaceFailed, "$name: ${e.javaClass.simpleName}"); return false }
    }

    private fun runFenix(): Boolean {
        val t0 = System.currentTimeMillis()
        try {
            stage = "VPN فایرفاکس: ساخت کانفیگ"
            val built = FenixNet.xrayConfigWithExpiry(ctx, port, countryOverride)
            val cfg = built?.first; fenixPassExp = built?.second
            if (cfg == null) { why = FenixNet.lastError ?: Err.note(Err.FenixLogin, "کانفیگ VPN فایرفاکس ساخته نشد؛ ورود، سهمیه و کشور را بررسی کنید"); return false }
            if (cancelled) return false
            notice = listOfNotNull(FenixNet.lastTitle, FenixNet.lastQuota).joinToString(" • ").takeIf { it.isNotEmpty() }
            stage = "VPN فایرفاکس: اتصال نهایی"
            val r = XrayRunner(ctx, name, port, cfg); xray = r
            if (!r.run(Plan.finalStageSec(Plan.runDeadlineSec(spec), ((System.currentTimeMillis() - t0) / 1000).toInt(), capSec = 60), { cancelled })) { why = r.why; return false } // debug5c: no fresh 210 s after the API stage
            trace = r.trace; tookMs = System.currentTimeMillis() - t0
            startFenixRenewal() // pass expires under a live tunnel without this (Windows FenixRenewLoop parity)
            return true
        } catch (e: Exception) { why = Err.note(Err.RaceFailed, "$name: ${e.javaClass.simpleName} ${e.message ?: ""}".trim()); Log.w("RahVPN", "$name: $e"); return false } // debug P1 coded why
    }

    /** Background pass renewal: before expiry fetch a fresh config and restart xray on the same port. */
    private fun startFenixRenewal() {
        synchronized(lock) { if (cancelled || fenixRenewing) return; fenixRenewing = true }
        thread(isDaemon = true, name = "fenix-renew-$name") {
            var failed = false
            while (!cancelled) {
                try {
                    sleepUnlessCancelled(FenixPlan.renewWaitMs(failed))
                    if (cancelled) break
                    if (!FenixPlan.renewDue(fenixPassExp, System.currentTimeMillis() / 1000)) continue
                    val built = FenixNet.xrayConfigWithExpiry(ctx, port, countryOverride)
                    val cfg = built?.first; if (cfg != null) fenixPassExp = built.second
                    if (cfg == null) {
                        failed = true
                        State.log("⚠ VPN فایرفاکس: بلیت تازه دریافت نشد — " + (FenixNet.lastError ?: "خطای نامعلوم") + "؛ تلاش دوباره ${FenixPlan.RENEW_RETRY_MS / 1000} ثانیهٔ دیگر")
                        continue
                    }
                    val nr = XrayRunner(ctx, name, port, cfg)
                    val old = synchronized(lock) { if (cancelled) return@thread; val o = xray; xray = nr; o }
                    old?.disposeAndWait() // port must be free before replacement binds it
                    if (cancelled) { nr.dispose(); return@thread }
                    val ok = nr.run(30, { cancelled })
                    failed = !ok
                    if (ok) { trace = nr.trace; State.log("VPN فایرفاکس: بلیت پروکسی نو شد (موتور دوباره اجرا شد)") }
                    else if (!cancelled) State.log("⚠ VPN فایرفاکس: موتور با بلیت تازه بالا نیامد — " + (nr.why ?: "") + "؛ تلاش دوباره ${FenixPlan.RENEW_RETRY_MS / 1000} ثانیهٔ دیگر")
                } catch (e: Throwable) {
                    if (cancelled) break
                    failed = true
                    State.log("⚠ VPN فایرفاکس: حلقهٔ تمدید بلیت خطا داد — ${e.javaClass.simpleName}: ${e.message ?: ""}")
                }
            }
        }
    }

    /**
     * کانفیگ WireGuard (Windscribe/Proton/رایگان): کانفیگ انتخاب‌شدهٔ کاربر (کشور ذخیره‌شده) اول، بعد پشتیبان‌های
     * رتبه‌بندی‌شده — هر کدام با xray و آزمون trace واقعی؛ اولی که خروجی غیرایرانی داد می‌ماند.
     */
    private fun runWg(): Boolean {
        val t0 = System.currentTimeMillis()
        try {
            val source = WgConfigPlan.Source.of(spec.source)
            val dialVia = spec.helperPort   // direct-free: free servers dialed through rah-outline's bypass (0 = own internet)
            // کانفیگ رایگان مثل ویندوز خودکار گرفته می‌شود (فهرست کشور + اسکن)؛ کانفیگ وارداتی فقط پشتیبان است
            if (source == WgConfigPlan.Source.Free) {
                iranExitAllowed = FreeConfigPlan.listId(
                    try { App.prefs(ctx).getString(FreeConfigPlan.KEY_LIST, "") } catch (_: Exception) { "" }) == "iran"
                val ranked = FreeConfigNet.pick(ctx, { cancelled }, { stage = it }, countryOverride, budgetSec = if (name.startsWith("browser-")) 90 else 0)
                if (cancelled) return false
                if (ranked != null) {
                    notice = FreeConfigNet.lastTitle
                    stage = "کانفیگ رایگان: اتصال نهایی"
                    val r = XrayRunner(ctx, name, port, FreeConfigPlan.engineConfig(ranked, port, dialVia)); xray = r
                    if (r.run(Plan.finalStageSec(Plan.runDeadlineSec(spec), ((System.currentTimeMillis() - t0) / 1000).toInt(), capSec = 30), { cancelled }, iranExitAllowed)) { trace = r.trace; tookMs = System.currentTimeMillis() - t0; return true } // debug5c: final stage inside the 85 s budget, not a fresh 30 s
                    why = r.why; r.dispose(); xray = null
                    if (dialVia > 0) return false   // no straight-dialed stored-config fallback for the Direct free exit
                } else if (dialVia > 0) {
                    // Direct free exit must go through ByeDPI; a stored config dialed straight would not be that exit
                    why = FreeConfigNet.lastError ?: Err.note(Err.FreeNoList, "کانفیگ رایگان از داخل اتصال مستقیم گرفته نشد"); return false
                } else if (WgStore.configs(ctx, source).isEmpty()) {
                    why = FreeConfigNet.lastError ?: Err.note(Err.FreeNoList, "کانفیگ رایگان گرفته نشد"); return false
                } else {
                    notice = "دریافت خودکار نشد؛ کانفیگ واردشده استفاده می‌شود"
                }
            }
            val configs = WgStore.configs(ctx, source)
            if (configs.isEmpty()) {
                // OpenVPN configs connect in-app too (sing-box openvpn-client), not stored-only.
                for (imp in WgStore.ovpnImports(ctx, source).take(4)) {
                    if (cancelled) return false
                    val cfg = OvpnPlan.singBoxConfig(OvpnPlan.parse(imp.text), port) ?: continue
                    stage = "$title: OpenVPN داخل برنامه"
                    val runner = SingBoxRunner(ctx, name, port, cfg); singBox = runner
                    if (runner.run(35, { cancelled })) { trace = runner.trace; tookMs = System.currentTimeMillis() - t0; return true }
                    why = runner.why; runner.dispose(); singBox = null
                }
                why = Err.note(Err.FreeNoList, "کانفیگی برای $title نیست؛ از تنظیمات سایت رسمی را باز کنید تا کانفیگ خودش گرفته شود"); return false
            }
            val pick = countryOverride ?: WgStore.country(ctx, source)
            val ranked = WgConfigPlan.ranked(configs, pick, nowSec = System.currentTimeMillis() / 1000)
            if (ranked.isEmpty()) {
                why = Err.note(Err.FreeWrongExit, "$title: کانفیگ سالم با کشور انتخابی نیست (منقضی یا خروجی ایران)"); return false
            }
            val attempts = ranked.take(1 + WgConfigPlan.BACKUPS)
            for ((i, c) in attempts.withIndex()) {
                if (cancelled) return false
                // debug5c: attempts share the absolute 85 s budget (each used to get a fresh 22 s)
                if (i > 0 && System.currentTimeMillis() - t0 >= Plan.runDeadlineSec(spec) * 1000L) break
                stage = "$title: ${c.country ?: "??"} (${i + 1}/${attempts.size})"
                val cfg = WgConfigPlan.xrayConfig(c, port) ?: continue
                val r = XrayRunner(ctx, name, port, cfg); xray = r
                if (r.run(Plan.finalStageSec(Plan.runDeadlineSec(spec), ((System.currentTimeMillis() - t0) / 1000).toInt(), capSec = 22), { cancelled })) {
                    trace = r.trace; tookMs = System.currentTimeMillis() - t0
                    if (i > 0) notice = "$title: کانفیگ اول جواب نداد؛ پشتیبان ${c.country ?: ""} وصل شد"
                    return true
                }
                why = r.why; r.dispose(); xray = null
            }
            if (!cancelled && why == null) why = Err.note(Err.FreeNoneWorked, title)
            return false
        } catch (e: Exception) { why = Err.note(Err.RaceFailed, "$name: ${e.javaClass.simpleName} ${e.message ?: ""}".trim()); Log.w("RahVPN", "$name: $e"); return false } // debug P1 coded why
    }

    /**
     * «کانفیگ رایگان هوشمند»: همان اسکن کانفیگ رایگان با منابع meta > google > secure > verified و پروب AI؛
     * بعد از بالا آمدن موتور نهایی، خروجی واقعی دوباره پروب می‌شود و اگر کپچا/مسدود/جغرافیا بود
     * روی پشتیبان رتبه‌بندی‌شدهٔ بعدی چرخش می‌کند (اول داخل فهرست‌های AI، حداکثر MAX_ROTATIONS).
     * اگر همهٔ چرخش‌ها مسدود بودند صادقانه شکست می‌خورد تا در خودکار روش دیگری برنده شود.
     */
    private fun runSmartAi(): Boolean {
        val t0 = System.currentTimeMillis()
        try {
            val ranked = FreeConfigNet.pick(ctx, { cancelled }, { stage = it },
                countryOverride = spec.region, smartAi = true, priority = App.smartAiPriority(ctx), budgetSec = if (name.startsWith("browser-")) 90 else 0)
            if (cancelled) return false
            if (ranked.isNullOrEmpty()) {
                why = FreeConfigNet.lastError ?: Err.note(Err.FreeNoList, "کانفیگ رایگان هوشمند: کانفیگ تمیزی پیدا نشد")
                return false
            }
            notice = FreeConfigNet.lastTitle
            val attempts = minOf(SmartAiPlan.MAX_ROTATIONS, ranked.size)
            for (i in 0 until attempts) {
                if (cancelled) return false
                if (i > 0 && System.currentTimeMillis() - t0 >= Plan.runDeadlineSec(spec) * 1000L) break
                stage = "کانفیگ رایگان هوشمند: اتصال نهایی" + if (i > 0) " (پشتیبان ${i + 1})" else ""
                val r = XrayRunner(ctx, name, port, FreeConfigPlan.engineConfig(ranked.drop(i), port)); xray = r
                if (!r.run(Plan.finalStageSec(Plan.runDeadlineSec(spec),
                        ((System.currentTimeMillis() - t0) / 1000).toInt(), capSec = 30), { cancelled })) {
                    why = r.why; r.disposeAndWait(); xray = null; continue
                }
                stage = "کانفیگ رایگان هوشمند: پروب خروجی نهایی (Muse/Claude/ChatGPT/Gemini)"
                val verdict = FreeConfigNet.probeAi(port) { cancelled }
                if (cancelled) { r.dispose(); return false }
                if (!SmartAiPlan.shouldRotate(verdict)) {
                    trace = r.trace; tookMs = System.currentTimeMillis() - t0
                    notice = listOfNotNull(notice, "پروب AI: ${SmartAiPlan.verdictFa(verdict)}").joinToString(" • ")
                    return true
                }
                why = Err.note(Err.FreeNoneWorked,
                    "کانفیگ رایگان هوشمند: خروجی ${SmartAiPlan.verdictFa(verdict)} بود؛ چرخش به پشتیبان بعدی")
                stage = why
                r.disposeAndWait(); xray = null
            }
            if (!cancelled && why == null) why = Err.note(Err.FreeNoneWorked, "کانفیگ رایگان هوشمند: خروجی تمیز برای AI پیدا نشد")
            return false
        } catch (e: Exception) { why = Err.note(Err.RaceFailed, "$name: ${e.javaClass.simpleName} ${e.message ?: ""}".trim()); Log.w("RahVPN", "$name: $e"); return false }
    }

    /**
     * Ghostunnel: واسط‌ها (WARP/Psiphon/کانفیگ رایگان/فنیکس) مسابقه می‌دهند و API از داخل واسط برنده
     * می‌رود (در ایران مستقیم فیلتر است)؛ با «REALITY مستقیم» فقط دادهٔ تونل مستقیم است و اگر واسطی
     * وصل نشد، فهرست کش‌شدهٔ سرورها به کار می‌رود. GhostNet.connectConfig کانفیگ xray روی GHOST_PORT می‌دهد.
     */
    private fun runGhost(): Boolean {
        val t0 = System.currentTimeMillis()
        try {
            val pref = GhostNet.transport(ctx)
            val direct = GhostPlan.isDirect(pref)
            // direct-ghost: the given route uplink (rah-outline's ByeDPI bypass) carries API and tunnel
            // (Windows ghostUplinkPort); no uplink race. helperPort = 0 = race uplinks as before.
            val fixedUplink = spec.helperPort
            stage = if (fixedUplink > 0) "Ghostunnel از داخل اتصال مستقیم"
                else if (direct) "Ghostunnel: واسط برای API (تونل REALITY مستقیم)" else "Ghostunnel: اتصال واسط"
            val up = if (fixedUplink > 0) null else raceGhostUplinks(t0)
            val uplinkPort: Int
            if (fixedUplink > 0) {
                uplinkPort = fixedUplink   // chainUp stays null: the helper is owned by the direct-ghost parent
            } else if (up == null) {
                if (!direct) {
                    if (!cancelled) why = Err.note(Err.GhostApiDown, "هیچ واسطی برای رسیدن به Ghostunnel وصل نشد")
                    return false
                }
                uplinkPort = 0   // no intermediate: cached server list fallback in GhostNet
                stage = "Ghostunnel: ساخت تونل REALITY مستقیم (بدون واسط API)"
            } else {
                chainUp = up; uplinkPort = up.port
                stage = if (direct) "Ghostunnel: ساخت تونل REALITY مستقیم (API از واسط ${up.name})"
                        else "Ghostunnel: ساخت تونل از داخل واسط ${up.name}"
            }
            if (cancelled) return false
            var cfg = GhostNet.connectConfig(ctx, uplinkPort, port, countryOverride)
            if (cfg == null && fixedUplink > 0 && GhostPlan.fallThroughFixedUplink(GhostNet.lastErrorCode, cancelled)) {
                // fixed direct-ghost uplink (10897) E191: fall through once to the uplink race (Windows parity)
                State.log("⚠ Ghostunnel: واسط ثابت اتصال مستقیم (پورت $fixedUplink) E191 داد؛ یک بار به مسابقهٔ واسط‌ها (WARP/Psiphon/کانفیگ رایگان/فنیکس) می‌رویم")
                stage = if (direct) "Ghostunnel: واسط برای API (تونل REALITY مستقیم)" else "Ghostunnel: اتصال واسط"
                val up2 = raceGhostUplinks(t0)
                if (up2 == null && !direct) {
                    if (!cancelled) why = GhostNet.lastError ?: Err.note(Err.GhostApiDown, "هیچ واسطی برای رسیدن به Ghostunnel وصل نشد")
                    return false
                }
                if (up2 != null) {
                    chainUp = up2
                    stage = if (direct) "Ghostunnel: ساخت تونل REALITY مستقیم (API از واسط ${up2.name})"
                            else "Ghostunnel: ساخت تونل از داخل واسط ${up2.name}"
                }
                if (cancelled) return false
                cfg = GhostNet.connectConfig(ctx, up2?.port ?: 0, port, countryOverride)
            }
            if (cfg == null) {
                why = GhostNet.lastError ?: Err.note(Err.GhostApiDown, "تونل Ghostunnel ساخته نشد؛ ورود، سهمیه و کشور را بررسی کنید"); return false
            }
            if (direct && chainUp != null) { chainUp?.dispose(); chainUp = null } // debug P1: REALITY-direct data is direct; dead uplink must not kill healthy tunnel (Windows parity)
            if (cancelled) return false
            notice = listOfNotNull(GhostNet.lastTitle, GhostNet.lastQuota).joinToString(" • ").takeIf { it.isNotEmpty() }
            stage = "Ghostunnel: اتصال نهایی"
            val r = XrayRunner(ctx, name, port, cfg); xray = r
            ghostServerId = GhostNet.lastServerId
            if (!r.run(Plan.finalStageSec(Plan.runDeadlineSec(spec), ((System.currentTimeMillis() - t0) / 1000).toInt()), { cancelled })) { // debug P1: no fresh 30s past deadline
                why = r.why
                // items 5 / 7: the built tunnel carried nothing → not picked again for 10 min (next connect / auto fallback = next server)
                if (!cancelled) GhostNet.markDead(ghostServerId, "تونل ساخته شد ولی جواب نداد")
                return false
            }
            trace = r.trace; tookMs = System.currentTimeMillis() - t0; return true
        } catch (e: Exception) { why = Err.note(Err.RaceFailed, "$name: ${e.javaClass.simpleName} ${e.message ?: ""}".trim()); Log.w("RahVPN", "$name: $e"); return false } // debug P1 coded why
    }
    /** Items 5 / 7: the Ghostunnel server this candidate's tunnel was built on (0 = none). */
    @Volatile var ghostServerId = 0
    /** The Veilora server this candidate's balancer put first (null = none); dead-marked on no-data. */
    @Volatile var veiloraServerKey: String? = null

    /**
     * Veilora: اشتراک گرفته‌شده از سایت رسمی مستقیم دریافت می‌شود (واسط لازم نیست؛ سرورها
     * VLESS+XHTTP+Reality مستقیم‌اند و حالت CDN داخل خود اشتراک است) و xray با balancer روی
     * بهترین سرور + پشتیبان‌ها بالا می‌آید. VeiloraNet.connectConfig کانفیگ روی VEILORA_PORT می‌دهد.
     */
    private fun runVeilora(): Boolean {
        val t0 = System.currentTimeMillis()
        try {
            stage = "Veilora: دریافت اشتراک و انتخاب سرور"
            val cfg = VeiloraNet.connectConfig(ctx, port, countryOverride)
            if (cfg == null) {
                why = VeiloraNet.lastError ?: Err.note(Err.VeiloraTransport, "تونل Veilora ساخته نشد؛ ورود، سهمیه و کشور را بررسی کنید"); return false
            }
            if (cancelled) return false
            notice = listOfNotNull(VeiloraNet.lastTitle, VeiloraNet.lastQuota).joinToString(" • ").takeIf { it.isNotEmpty() }
            stage = "Veilora: اتصال نهایی"
            val r = XrayRunner(ctx, name, port, cfg); xray = r
            val left = Plan.runDeadlineSec(spec) - ((System.currentTimeMillis() - t0) / 1000).toInt()
            veiloraServerKey = VeiloraNet.lastServerKey
            if (!r.run(maxOf(left, 30), { cancelled })) {
                why = r.why
                if (!cancelled) VeiloraNet.markDead(veiloraServerKey, "تونل ساخته شد ولی جواب نداد")
                return false
            }
            trace = r.trace; tookMs = System.currentTimeMillis() - t0; return true
        } catch (e: Exception) { why = Err.note(Err.RaceFailed, "$name: ${e.javaClass.simpleName} ${e.message ?: ""}".trim()); Log.w("RahVPN", "$name: $e"); return false } // debug P1 coded why
    }

    /**
     * مسابقهٔ واسط‌های Ghostunnel: اولی که trace سالم داد؛ خروجی ایران (WARP محلی) فقط وقتی قبول است که تا ۱۵ ثانیه
     * واسط غیرایرانی نیاید — API ممکن است از IP ایران هم جواب بدهد، ولی خروجی خارجی مطمئن‌تر است.
     */
    private fun raceGhostUplinks(t0: Long): Candidate? {
        val ups = (if (uplinkBase > 0) Plan.ghostUplinks(uplinkBase, "$name-up")
            else Plan.ghostUplinks()).map { Candidate(ctx, it, v6) }
        ghostUps = ups
        val q = LinkedBlockingQueue<Pair<Candidate, Boolean>>()
        ups.forEach { c -> thread(isDaemon = true, name = "cand-${c.name}") { q.put(c to try { c.run() } catch (_: Throwable) { false }) } }
        val pending = ups.toMutableList()
        var iranFallback: Candidate? = null; var graceEnd = Long.MAX_VALUE
        val deadline = t0 + 100_000
        while (pending.isNotEmpty() && !cancelled) {
            val now = System.currentTimeMillis()
            if (now >= minOf(graceEnd, deadline)) break
            val (c, ok) = q.poll(minOf(minOf(graceEnd, deadline) - now, 500).coerceAtLeast(1), TimeUnit.MILLISECONDS) ?: continue
            pending.remove(c)
            if (!ok) continue
            if (c.trace?.loc?.equals("IR", ignoreCase = true) != true) {
                disposeAllParallel(ups.filter { it !== c }); return c
            }
            if (iranFallback == null) { iranFallback = c; graceEnd = now + 15_000 }
        }
        disposeAllParallel(ups.filter { it !== iranFallback })
        if (cancelled) { iranFallback?.dispose(); return null }
        return iranFallback
    }

    private fun runAether(): Boolean {
        val t0 = System.currentTimeMillis(); var irHits = 0; var restarts = 0
        try {
            if (!spawn()) return false
            while (!cancelled && System.currentTimeMillis() - t0 < 180_000) {
                sleepUnlessCancelled(1500)
                if (cancelled) return false
                if (proc!!.exited) {
                    // Psiphon بار اول فهرست سرورها را می‌گیرد و گاهی زود می‌بندد؛ دوباره امتحان کن
                    if (!psiphon || ++restarts > 3) { why = "[${Err.EngineExited}] موتور بسته شد (لاگ aether-$name.log)"; return false }
                    stage = "تلاش دوباره $restarts"
                    killTree(); sleepUnlessCancelled(1000)
                    if (!spawn(true)) return false
                    continue
                }
                val t = Trace.viaSocks(port, 7000)
                if (t == null || !(t.isWarp || psiphon && !spec.reverse)) continue   // Psiphon با warp=off هم قبول است؛ WARP از داخل Psiphon باید warp=on باشد
                // نشتی: خروجی‌ای که هنوز کشور ایران نشان بدهد برای خروجی غیرایرانی قبول نیست
                if ((foreign || psiphon) && t.loc.equals("IR", ignoreCase = true)) {
                    stage = "خروجی ایران"
                    if (++irHits >= 3) { why = "[${Err.ExitIran}] خروجی ایران بود (برای تحریم رد شد)"; return false }
                    continue
                }
                trace = t; tookMs = System.currentTimeMillis() - t0
                return true
            }
        } catch (e: Exception) { why = Err.note(Err.RaceFailed, "$name: ${e.javaClass.simpleName} ${e.message ?: ""}".trim()); Log.w("RahVPN", "$name: $e") } // debug P1 coded why
        return false
    }

    /**
     * روش‌های بدون سرور (اتصال مستقیم / Hybrid) — ترجمهٔ RunRahAsync: اول موتور rah-outline راه عبور را پیدا می‌کند (ready=1)؛
     * شاخهٔ NAT64 و Hybrid: trace واقعی از داخل همان SOCKS. شاخهٔ Psiphon: بعد aether --psiphon-only --upstream روی همین موتور.
     */
    private fun runRah(): Boolean {
        val t0 = System.currentTimeMillis(); var irHits = 0
        fun el() = (System.currentTimeMillis() - t0) / 1000
        val method = if (hybrid) "Hybrid" else "اتصال مستقیم"
        try {
            synchronized(lock) {
                if (cancelled) return false
                helper = Proc(helperArgv!!, workDir, logFile(name), false, name)
            }
            val h = helper!!
            warps?.forEach { it.spawn() }   // Hybrid: موتورهای WARP هم‌زمان با موتور اصلی گرم می‌شوند
            upstream?.startBackground()      // Hybrid: بالادست بخش «اتصال مستقیم» (NAT64 / Psiphon)
            // ۱) موتور rah-outline آماده شود (بررسی اول بی‌درنگ، بعد هر ۵۰۰ms)
            var firstPoll = true
            while (true) {
                sleepUnlessCancelled(if (firstPoll) 0 else 500); firstPoll = false
                if (cancelled) return false
                val cap = Plan.outlineReadyCapSec(hybrid)
                if (el() > cap) { why = Err.note(if (hybrid) Err.HybridNoRoute else Err.HelperNoStrategy, "موتور $method در $cap ثانیه آماده نشد"); return false }
                if (h.exited) {
                    val code = h.exitCode
                    why = when {
                        code == 2 && hybrid -> Err.note(Err.HybridNoRoute, "نه اتصال مستقیم (ByeDPI) سایت‌های آزمون را باز کرد و نه WARP بالا آمد")
                        code == 2 -> Err.note(Err.HelperNoStrategy, "$method: هیچ راهبردی سایت‌های آزمون را باز نکرد")
                        code == 3 -> Err.note(Err.HelperNat64Down, "هیچ دروازهٔ عمومی NAT64 جواب نداد")
                        code == 4 -> Err.note(Err.HelperPort, "پورت $helperPort دست برنامهٔ دیگری است")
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
            if (psiphon && !nat64Active && lastV6) notice = Err.note(Err.HelperNat64Down, "Psiphon بدون NAT64 (دروازه‌ها جواب ندادند) از راهبرد عبور وصل می‌شود")
            // Windows RunRahAsync free/ghost: bypass ready → the free/ghost xray connects through it; its trace is the exit
            if (spec.freeBranch || spec.ghostBranch) {
                val up = upstream ?: run { why = Err.note(Err.RaceFailed, "$name: موتور خروجی ساخته نشده"); return false }
                stage = (if (spec.freeBranch) "کانفیگ رایگان" else "Ghostunnel") + " از داخل اتصال مستقیم"
                if (!up.run()) { why = up.why ?: Err.note(Err.RaceFailed, "$title وصل نشد"); return false }
                if (h.exited) { why = "[${Err.EngineExited}] موتور اتصال مستقیم زیر $title بسته شد"; return false }
                trace = up.trace; notice = up.notice; ghostServerId = up.ghostServerId
                tookMs = System.currentTimeMillis() - t0; return true
            }
            // ۲) شاخهٔ NAT64 و Hybrid: آزمون واقعی از داخل موتور
            if (!psiphon) {
                while (el() < Plan.outlineTraceCapSec(hybrid) && !cancelled) {
                    val t = Trace.viaSocks(helperPort, 7000)
                    if (h.exited) { why = "[${Err.EngineExited}] موتور $method بسته شد"; return false }
                    if (t == null) { stage = "بررسی خروجی"; sleepUnlessCancelled(1500); continue }
                    // Hybrid رفع فیلتر است (مستقیم = IP خود شما، WARP = IP هم‌منطقه)؛ خروجی ایران رد نمی‌شود
                    if (!hybrid && !spec.pure && t.loc.equals("IR", ignoreCase = true)) { // pure exit is the user's own (IR is correct)
                        stage = "خروجی ایران"
                        if (++irHits >= 3) { why = "[${Err.ExitIran}] خروجی NAT64 ایران بود"; return false }
                        sleepUnlessCancelled(1500); continue
                    }
                    trace = t; tookMs = System.currentTimeMillis() - t0; return true
                }
                if (!cancelled) why = if (hybrid) Err.note(Err.HybridNoRoute, "آزمون از داخل موتور Hybrid جواب نداد") else Err.note(Err.HelperNoStrategy, "آزمون خروجی NAT64 جواب نداد")
                return false
            }
            // ۳) شاخهٔ Psiphon: aether --psiphon-only --upstream socks5://127.0.0.1:helperPort
            stage = "Psiphon"
            if (!spawn()) return false
            var restarts = 0
            while (el() < Plan.OUTLINE_PSIPHON_CAP_SEC && !cancelled) {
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
        } catch (e: Exception) { why = Err.note(Err.RaceFailed, "$name: ${e.javaClass.simpleName} ${e.message ?: ""}".trim()); Log.w("RahVPN", "$name: $e") } // debug P1 coded why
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

    /** فقط اجرای پروسه (بدون آزمون): موتور aether، یا موتور rah-outline برای بالادست NAT64؛ روش ۰٫۱۳ در رشتهٔ جدا اجرا می‌شود. */
    private fun startBackground() {
        if (spec.ported) { thread(isDaemon = true, name = "cand-$name") { try { run() } catch (_: Throwable) { } }; return }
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
        f.writeText(Plan.psiphonConfigJson(dns))
        return f.path
    }

    /** موتور و همهٔ زیرپروسه‌هایش (psiphon-tunnel-core، ciadpi، موتورهای WARP حالت Hybrid، xray/tor و واسط Ghost) را کامل می‌بندد. */
    fun dispose() {
        synchronized(lock) { cancelled = true }
        warps?.forEach { it.dispose() }; upstream?.dispose()
        ghostUps.forEach { it.dispose() }; chainUp?.dispose()
        try { xray?.dispose() } catch (_: Exception) { }
        try { singBox?.dispose() } catch (_: Exception) { }
        try { tor?.dispose() } catch (_: Exception) { }
        killTree()
    }

    /** قطع کاربر: Direct و Hybrid با SIGINT بسته می‌شوند تا ciadpi حافظهٔ «راه جواب‌داده برای هر سایت» را بنویسد. */
    fun stopGracefully() {
        val h = helper
        if ((direct || hybrid) && h != null && !h.exited) {
            synchronized(lock) { cancelled = true }
            upstream?.dispose()   // direct-free/ghost xray first, then the helper it dials through
            proc?.let { killAll(setOf(it.pid)) }
            h.interrupt()
            val end = System.currentTimeMillis() + 4000
            while (!h.exited && System.currentTimeMillis() < end) Thread.sleep(50)
        }
        dispose()
    }

    private fun killTree() {
        val roots = HashSet<Int>()
        listOfNotNull(proc, helper, xray?.proc, tor?.proc).forEach { p -> p.pid.takeIf { it > 0 }?.let { roots.add(it) } }
        // هر پروسه‌ای که با فایل‌های همین روش اجرا شده (aether با --config id/<name>/…، psiphon و ciadpi با پوشهٔ id/<name>/)
        val tag = "$idDir/"
        procTable().forEach { (pid, e) -> if (e.cmd.contains(tag)) roots.add(pid) }
        killAll(roots)
        for (p in listOfNotNull(proc, helper, xray?.proc, tor?.proc)) {
            try { p.process.destroy() } catch (_: Exception) { }
            val end = System.currentTimeMillis() + 3000
            while (!p.exited && System.currentTimeMillis() < end) Thread.sleep(50)
        }
    }

    companion object {
        /** بستن موازی بازنده‌های مسابقه: killTree هر کدام تا چند ثانیه صبر دارد و پشت‌سرهم یعنی تأخیر محسوس. */
        fun disposeAllParallel(list: List<Candidate>) {
            val ts = list.map { c -> thread(isDaemon = true, name = "dispose-${c.name}") { try { c.dispose() } catch (_: Throwable) { } } }
            ts.forEach { it.join(10_000) }
        }

        const val HYBRID_PORT = 10860; const val HYBRID_GOOGLE_PORT = 10862
        val HYBRID_WARP_PORTS = intArrayOf(10864, 10866)
        /**
         * اگر یک مسابقه شکست خورد، مسابقهٔ بعد پایهٔ «آخرین اتصال موفق» ذخیره‌شدهٔ aether را کنار می‌گذارد (--no-quick-reconnect)
         * و از اول اسکن می‌کند (همان FreshScan ویندوز). بعد از اتصال موفق false.
         */
        @Volatile var freshScan = false
        /** نتیجهٔ آخرین تشخیص IPv6 مسابقه. */
        @Volatile var lastV6 = false

        /** کاندیداهای یک حالت انتخابی (Plan.specs = Candidate.For ویندوز). */
        fun forMode(ctx: Context, m: Mode, region: String?, opts: MethodOpts, v6: Boolean): List<Candidate> =
            Plan.specs(m, v6, region, opts, configured = configuredModes(ctx)).map { Candidate(ctx, it, v6, region) }

        /**
         * روش‌های ۰٫۱۳ که واقعاً تنظیم شده‌اند و می‌توانند در «خودکار»/«خروجی غیرایرانی» مسابقه بدهند:
         * ورود فنیکس/Ghostunnel/Veilora ذخیره‌شده. کانفیگ رایگان همیشه در خودکار هست. خطای هر فروشگاه = تنظیم‌نشده (مسابقه ادامه دارد).
         */
        fun configuredModes(ctx: Context): Set<Mode> {
            val s = HashSet<Mode>()
            try { if (FenixNet.signedIn(ctx)) s.add(Mode.Fenix) } catch (_: Exception) { }
            try { if (GhostNet.signedIn(ctx)) s.add(Mode.Ghost) } catch (_: Exception) { }
            try { if (VeiloraFeature.ENABLED && VeiloraNet.hasLink(ctx)) s.add(Mode.Veilora) } catch (_: Exception) { }   // deferred: never in the Auto race
            // کانفیگ رایگان همیشه در خودکار هست (خودش می‌گیرد)؛ این‌جا فقط روش‌های حسابی‌اند
            return s
        }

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
                all.reversed().forEach { try { android.system.Os.kill(it, 9) } catch (_: Exception) { try { android.os.Process.killProcess(it) } catch (_: Exception) { } } }
                if (all.isEmpty()) return
                Thread.sleep(200)
            }
        }

        fun pidOf(p: Process): Int = try { p.javaClass.getDeclaredField("pid").apply { isAccessible = true }.getInt(p) } catch (_: Throwable) { -1 }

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
                // «مرورگرها»: the :browser process and its standalone engines (browser-<id> names/paths) are
                // alive on purpose; a main-connection race must never kill them as strays.
                if (e.cmd.contains(":browser") || e.cmd.contains("browser-")) return@forEach
                if (e.cmd.startsWith(lib) || e.cmd.contains("$files/") || e.cmd.contains("libaether.so") || e.cmd.contains("libpsiphon.so") || e.uid == myUid) roots.add(pid)
            }
            killAll(roots)
            if (roots.isNotEmpty()) Log.i("RahVPN", "RAH_KILLSTALE killed=${roots.size}")
            return roots.size
        }

        /**
         * همهٔ روش‌ها هم‌زمان (RaceAsync ویندوز)؛ روش‌های با خروجی غیرایرانی برتری دارند: اگر روش دیگری زودتر وصل شد،
         * تا مدتی متناسب با زمان آن (۱۰ تا ۳۰ ثانیه) منتظر آن‌ها می‌مانیم. سقف کل: Plan.deadline (۹۰ / ۱۵۰ Hybrid / ۱۸۰ مستقیم).
         */
        fun race(ctx: Context, mode: Mode, region: String?, opts: MethodOpts, log: (String) -> Unit, cancelled: () -> Boolean): Candidate? {
            val start = System.currentTimeMillis() // debug5c: absolute race deadline counts from here (IPv6 detection included, like the Windows race clock)
            val strays = killStale(ctx)
            if (strays > 0) log(Err.note(Err.StraysKilled, "$strays پردازش"))
            // Hybrid NAT64 ندارد؛ تشخیص IPv6 لازم نیست
            // Hybrid هم: «خودکار» در بخش WARP با IPv6 یک WireGuard روی NAT64 اضافه می‌کند
            val v6 = detectIPv6(ctx)
            lastV6 = v6
            val all = forMode(ctx, mode, region, opts, v6)
            if (all.isEmpty()) {
                log(Err.note(Err.NoCandidates, if (mode == Mode.Direct && !v6) "راه خروج «NAT64» بدون IPv6 اجرا نمی‌شود؛ «خودکار» یا راه دیگری را انتخاب کنید" else mode.name))
                return null
            }
            if ((mode == Mode.Direct || mode == Mode.Auto) && !v6 && all.any { it.name == "direct-psiphon" })
                log("اینترنت IPv6 ندارد؛ شاخهٔ NAT64 اتصال مستقیم اجرا نمی‌شود.")
            if (all.any { it.nat64 && !it.outline } && !v6)
                log("⚠ " + Err.note(Err.NoIPv6, "روش‌های NAT64 احتمالاً وصل نمی‌شوند (اینترنت همراه معمولاً IPv6 دارد)"))
            log("اجرای هم‌زمان ${all.size} روش (حالت ${mode.name}${if (freshScan) "، اسکن تازه" else ""}): " +
                all.joinToString("، ") { it.name + if (it.spec.delay > 0) " (+${it.spec.delay}s)" else "" })
            val q = LinkedBlockingQueue<Pair<Candidate, Boolean>>()
            val raceT0 = start
            all.forEach { c -> thread(isDaemon = true, name = "cand-${c.name}") {
                log("▶ ${c.name} شروع شد (${(System.currentTimeMillis() - raceT0) / 1000}s از شروع مسابقه" +
                    (if (c.spec.delay > 0) "، موج +${c.spec.delay}s" else "") + ")")
                val ok = try { c.run() } catch (_: Throwable) { false }
                if (ok) log("⏱ ${c.name} اولین موفقیت در ${(System.currentTimeMillis() - raceT0) / 1000}s (خود روش ${c.tookMs / 1000}s)")
                q.put(c to ok)
            } }
            val pending = all.toMutableList()
            var winner: Candidate? = null; var fallback: Candidate? = null
            var graceEnd = Long.MAX_VALUE
            val dl = Plan.raceDeadline(mode, all.map { it.spec })
            val deadline = start + dl * 1000L
            var nextTick = System.currentTimeMillis() + 10_000
            while (pending.isNotEmpty() && winner == null && !cancelled()) {
                val now = System.currentTimeMillis()
                if (now >= minOf(graceEnd, deadline)) {
                    if (fallback == null) {
                        log("[${Err.RaceFailed}] زمان $dl ثانیه تمام شد؛ این روش‌ها روی اینترنت شما وصل نشدند: " + pending.joinToString("، ") { it.name })
                        // v0.11.0: aether با دروازهٔ بسته خارج نمی‌شود؛ علت هر موتور WARP از لاگ خودش (E119–E122)
                        pending.flatMap { it.warpDiagTargets() }.filter { it.spawned }.forEach { c -> Plan.warpDiag(c.logTail())?.let { (code, d) -> log("✗ ${c.name}: " + Err.note(code, d)) } }
                    }
                    break
                }
                if (now >= nextTick) {
                    nextTick += 10_000
                    log("… ${(now - start) / 1000} ثانیه — هنوز تلاش: " + pending.joinToString("، ") { c -> c.stage?.let { "${c.name} ($it)" } ?: c.name })
                }
                val (c, ok) = q.poll(minOf(minOf(graceEnd, deadline, nextTick) - now, 500).coerceAtLeast(1), TimeUnit.MILLISECONDS) ?: continue
                pending.remove(c)
                if (!ok) { if (!cancelled()) log("✗ ${c.name}: ${c.why ?: "وصل نشد"}"); continue }
                log("✓ ${c.name} در ${c.tookMs / 1000} ثانیه وصل شد (${c.trace?.loc}، ${c.trace?.colo})" +
                    if (c.outline) (if (c.nat64Active) " — NAT64 از دروازهٔ ${c.gateway}" else if (c.psiphon) " — Psiphon از راهبرد عبور" else "") else "")
                c.notice?.let { log("⚠ $it") }
                val foreignLeft = pending.any { it.foreign }
                // Windows RaceJudge.PrefersForeign: Auto and Direct-race wait for a foreign exit;
                // an explicit single exit never waits (the user chose it)
                if (c.foreign || !foreignLeft || !Plan.prefersForeign(mode, opts.directBranch, opts.autoStyle)) winner = c
                else if (fallback == null) {
                    fallback = c
                    val grace = Plan.foreignGraceSec(c.tookMs)
                    graceEnd = System.currentTimeMillis() + grace * 1000L
                    log("… $grace ثانیه فرصت به روش‌های با خروجی غیرایرانی داده شد")
                }
            }
            if (winner == null) winner = fallback
            disposeAllParallel(all.filter { it !== winner })
            if (cancelled()) { winner?.dispose(); return null }
            return winner
        }
    }
}
