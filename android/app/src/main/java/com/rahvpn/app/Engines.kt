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

enum class Mode { Auto, Foreign, WireGuard, Masque, Psiphon, Outline }

/** v0.11.0: وضعیت موتور Outline از SOCKS (CONNECT به rah-stats.invalid:1 → «ready=1 mode=nat64 gw=de conns=3 …»). */
class OutlineStats(val ready: Boolean, val mode: String, val gw: String, val conns: Long) {
    companion object {
        fun parse(line: String?): OutlineStats? {
            if (line == null || !line.startsWith("ready=")) return null
            val m = HashMap<String, String>()
            line.trim().split(' ').forEach { val k = it.indexOf('='); if (k > 0) m[it.substring(0, k)] = it.substring(k + 1) }
            return OutlineStats(m["ready"] == "1", m["mode"] ?: "", m["gw"] ?: "", m["conns"]?.toLongOrNull() ?: 0)
        }

        fun get(port: Int, timeoutMs: Int = 3000): OutlineStats? { try {
            return Socket().use { s ->
                s.soTimeout = timeoutMs
                s.connect(InetSocketAddress("127.0.0.1", port), timeoutMs)
                val o = s.getOutputStream(); val i = DataInputStream(s.getInputStream()); val b = ByteArray(512)
                o.write(byteArrayOf(5, 1, 0)); i.readFully(b, 0, 2)
                val host = "rah-stats.invalid".toByteArray()
                o.write(byteArrayOf(5, 1, 0, 3, host.size.toByte()) + host + byteArrayOf(0, 1))
                i.readFully(b, 0, 10)
                if (b[1].toInt() != 0) return null
                val out = ByteArrayOutputStream()
                while (out.size() < 2048) { val n = i.read(b); if (n <= 0) break; out.write(b, 0, n) }
                parse(out.toString("US-ASCII"))
            }
        } catch (e: Exception) { return null } }
    }
}

/** یک روش اتصال Aether روی پورت مخصوص خودش (پروسهٔ libaether.so) — هم‌منطق با Engines.cs 0.10.3 */
class Candidate(ctx: Context, val name: String, args: String, val port: Int, private val delay: Int) {
    val psiphon = name.contains("psiphon")
    val nat64 = name.contains("nat64")
    /** v0.11.0: روش Outline (موتور librahoutline.so = rah-outline، نه aether). */
    val outline = name.startsWith("outline")
    /** Outline: NAT64 واقعاً فعال شد (مقصد IP دروازهٔ خارجی را می‌بیند) و نام دروازه؛ notice = یادداشت بعد از اتصال (بدون تغییر IP). */
    @Volatile var nat64Active = false; @Volatile var gateway = ""; @Volatile var notice: String? = null
    private val staticForeign = !outline && (psiphon || nat64 || name == "gool" || name == "mim" || name == "gool-classic")
    val foreign get() = staticForeign || (outline && nat64Active)
    val title get() = if (outline) (if (nat64Active) "Outline + NAT64 (IP خارجی)" else "Outline (عبور از فیلتر DNS/SNI)")
        else if (psiphon) "Psiphon" else if (foreign) "اتصال با NAT64" else if (name == "wg") "WireGuard" else "MASQUE"
    private val exe = File(ctx.applicationInfo.nativeLibraryDir, if (outline) "librahoutline.so" else "libaether.so").path
    private val workDir = ctx.filesDir
    private val idDir: String
    private val logFile = File(File(ctx.filesDir, "logs").apply { mkdirs() }, if (outline) "outline.log" else "aether-$name.log")
    private val wantV6: Boolean
    private val argv: List<String>
    @Volatile private var proc: Process? = null
    @Volatile private var cancelled = false
    @Volatile var why: String? = null
    @Volatile var stage: String? = null
    var trace: Trace? = null; var tookMs = 0L

    init {
        val id = File(ctx.filesDir, "id/$name").apply { mkdirs() }.path
        idDir = id
        // با --psiphon پروکسی خروجی خارجی روی --psiphon-bind است (= port)؛ تونل خود aether روی port+10
        val chained = "--psiphon" in args.split(" ")
        wantV6 = outline && hasIPv6(ctx)
        val ps = if (!psiphon) emptyList() else listOf("--psiphon-bin", File(ctx.applicationInfo.nativeLibraryDir, "libpsiphon.so").path,
            "--psiphon-dir", "$id/psiphon") + (if (chained) listOf("--psiphon-bind", "127.0.0.1:$port") else listOf("--psiphon-config", dnsConfig(ctx, id)))
        argv = if (outline)
            // v0.11.0: با IPv6 از دروازه‌های NAT64 همین برنامه؛ بدون IPv6 مستقیم. باینری استاتیک است و resolv.conf ندارد → بدون DNS سیستم
            listOf(exe, "-listen", "127.0.0.1:$port", "-no-system-dns", "-cache", "$id/strategy", "-find-timeout", "75s") +
                (if (wantV6) listOf("-nat64", NAT64.joinToString(",") { "${it.first}=${it.second}" }) else emptyList())
        else listOf(exe) + args.split(" ").filter { it.isNotEmpty() } + ps + listOf("--bind", "127.0.0.1:${if (chained) port + 10 else port}", "--scan", "turbo",
            if (nat64) "-6" else "-4", "--quick-reconnect", "--fragment",
            "--config", "$id/aether.toml", "--masque-config", "$id/aether-masque.toml")
    }

    val exited: Boolean get() = proc?.let { try { it.exitValue(); true } catch (e: IllegalThreadStateException) { false } } ?: true

    private fun launch(attempt: Int) {
        val p = ProcessBuilder(argv).directory(workDir).redirectErrorStream(true).start()
        proc = p
        p.outputStream.close()
        thread(isDaemon = true, name = "log-$name") {
            java.io.PrintWriter(java.io.FileWriter(logFile, attempt > 0)).use { w ->
                w.println((if (attempt > 0) "==== restart $attempt\n" else "") + argv.joinToString(" ")); w.println("----"); w.flush()
                try { p.inputStream.bufferedReader().forEachLine { w.println(it); w.flush(); Log.d("aether-$name", it) } } catch (_: Exception) { }
            }
        }
    }

    /** اجرا و صبر تا وقتی اینترنت واقعاً از داخل این روش کار کند. */
    fun run(): Boolean {
        if (outline) return runOutline()
        val t0 = System.currentTimeMillis(); var irHits = 0; var restarts = 0
        try {
            if (delay > 0) sleepUnlessCancelled(delay * 1000L)
            if (cancelled) return false
            launch(0)
            while (!cancelled && System.currentTimeMillis() - t0 < 180_000) {
                sleepUnlessCancelled(1500)
                if (cancelled) return false
                if (exited) {
                    // Psiphon بار اول فهرست سرورها را می‌گیرد و گاهی زود می‌بندد؛ دوباره امتحان کن
                    if (!psiphon || ++restarts > 3) { why = "موتور بسته شد"; return false }
                    stage = "تلاش دوباره $restarts"
                    killTree(); sleepUnlessCancelled(1000)
                    if (cancelled) return false
                    launch(restarts); continue
                }
                val t = Trace.viaSocks(port, 7000)
                if (t == null || !(t.isWarp || psiphon)) continue   // Psiphon با warp=off هم قبول است
                // نشتی: خروجی‌ای که هنوز کشور ایران نشان بدهد برای خروجی غیرایرانی قبول نیست
                if (foreign && t.loc.equals("IR", ignoreCase = true)) {
                    stage = "خروجی ایران"
                    if (++irHits >= 3) { why = "خروجی ایران بود (برای تحریم رد شد)"; return false }
                    continue
                }
                trace = t; tookMs = System.currentTimeMillis() - t0
                return true
            }
        } catch (e: Exception) { why = e.message; Log.w("RahVPN", "$name: $e") }
        return false
    }

    /**
     * v0.11.0: Outline — صبر تا موتور روش عبور (DNS/TLS) را پیدا کند (stats ready=1)، بعد trace واقعی از داخل SOCKS.
     * با NAT64 خروجی باید غیرایرانی باشد؛ بدون NAT64 خروجی همان IP خود کاربر است (فقط رفع فیلتر).
     */
    private fun runOutline(): Boolean {
        val t0 = System.currentTimeMillis(); var irHits = 0
        try {
            if (delay > 0) sleepUnlessCancelled(delay * 1000L)
            if (cancelled) return false
            launch(0)
            while (!cancelled && System.currentTimeMillis() - t0 < 120_000) {
                sleepUnlessCancelled(1000)
                if (cancelled) return false
                if (exited) {
                    val code = try { proc?.exitValue() ?: -1 } catch (_: Exception) { -1 }
                    why = when (code) {
                        2 -> "[E110] Outline راه عبوری از فیلتر پیدا نکرد — روش‌های دیگر (WireGuard/MASQUE/Psiphon) را امتحان کنید"
                        4 -> "[E113] پورت موتور Outline آزاد نیست — برنامه را کامل ببندید و دوباره باز کنید"
                        else -> "موتور Outline بسته شد (کد $code)"
                    }
                    return false
                }
                val st = OutlineStats.get(port)
                if (st == null) { stage = "راه‌اندازی"; continue }
                if (!st.ready) { stage = if (st.mode == "nat64") "جستجوی روش عبور (NAT64 ${st.gw})" else "جستجوی روش عبور"; continue }
                nat64Active = st.mode == "nat64"; gateway = st.gw
                val t = Trace.viaSocks(port, 7000)
                if (t == null) { stage = "بررسی خروجی"; continue }
                if (nat64Active && t.loc.equals("IR", ignoreCase = true)) {
                    stage = "خروجی ایران"
                    if (++irHits >= 3) { why = "خروجی NAT64 ایران بود"; return false }
                    continue
                }
                if (!nat64Active) notice = if (wantV6) "[E111] دروازه‌های NAT64 جواب ندادند؛ فقط عبور از فیلتر DNS/SNI — IP شما عوض نمی‌شود"
                    else "[E112] اینترنت شما IPv6 ندارد؛ فقط عبور از فیلتر DNS/SNI — IP شما عوض نمی‌شود (اینترنت همراه معمولاً IPv6 دارد)"
                trace = t; tookMs = System.currentTimeMillis() - t0
                return true
            }
            if (why == null) why = "[E110] موتور Outline در ۱۲۰ ثانیه آماده نشد"
        } catch (e: Exception) { why = e.message; Log.w("RahVPN", "$name: $e") }
        return false
    }

    private fun sleepUnlessCancelled(ms: Long) {
        val end = System.currentTimeMillis() + ms
        while (!cancelled && System.currentTimeMillis() < end) Thread.sleep(100)
    }

    /**
     * psiphon-tunnel-core یک باینری Go استاتیک لینوکسی است و در اندروید /etc/resolv.conf ندارد؛ بدون این،
     * psiphon-only (بدون تونل WARP) هیچ نامی را resolve نمی‌کند. DNSهای شبکهٔ فعلی گوشی + چند DNS عمومی را به آن می‌دهیم.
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

    /** موتور و همهٔ زیرپروسه‌هایش (psiphon-tunnel-core) را کامل می‌بندد. */
    fun dispose() { cancelled = true; killTree() }

    private fun killTree() {
        val p = proc
        val roots = HashSet<Int>()
        if (p != null) pidOf(p).takeIf { it > 0 }?.let { roots.add(it) }
        // هر پروسه‌ای که با فایل‌های همین روش اجرا شده (aether با --config id/<name>/…، psiphon با پوشهٔ id/<name>/psiphon)
        val tag = "$idDir/"
        procTable().forEach { (pid, e) -> if (e.cmd.contains(tag)) roots.add(pid) }
        killAll(roots)
        if (p != null) {
            try { p.destroy() } catch (_: Exception) { }
            val end = System.currentTimeMillis() + 3000
            while (!exited && System.currentTimeMillis() < end) Thread.sleep(50)
        }
    }

    companion object {
        /** پیشوندهای /96 سرویس عمومی NAT64 (https://v6tools.kasperd.dk/nat64handoff/service). */
        val NAT64 = arrayOf("de" to "2a01:4f8:c2c:123f:64::", "fi" to "2a01:4f9:c010:3f02:64::", "uk" to "2a00:1098:2b::")

        /** کاندیداهای یک حالت انتخابی (هم‌منطق با Engines.cs 0.10.3). region: کد کشور Psiphon یا null (فقط در حالت Psiphon). */
        fun forMode(ctx: Context, m: Mode, region: String? = null, hasV6: Boolean = hasIPv6(ctx)): List<Candidate> {
            val l = ArrayList<Candidate>()
            fun a(ms: Array<Mode>, n: String, args: String, port: Int, d: Int) { if (m in ms) l.add(Candidate(ctx, n, args, port, d)) }
            val auto = Mode.Auto; val fo = Mode.Foreign
            a(arrayOf(auto, fo), "gool", "--gool", 10811, 0)
            a(arrayOf(auto, fo), "mim", "--mim --h2", 10814, 0)
            a(arrayOf(auto, fo), "gool-classic", "--gool-classic", 10815, 0)
            // NAT64 عمومی (nat64.net): از IPv6 به اندپوینت IPv4 کلادفلر؛ کلادفلر IP سرور NAT64 (اروپا) را می‌بیند.
            // در خودکار فقط وقتی اینترنت IPv6 عمومی دارد.
            var np = 10830
            val n64 = if (m == Mode.Auto && !hasV6) arrayOf(fo) else arrayOf(auto, fo)
            for ((cc, pre) in NAT64) {
                a(n64, "wg-nat64-$cc", "--wg --peer [${pre}a29f:c001]:2408", np++, 0)          // 162.159.192.1:2408
                a(n64, "masque-nat64-$cc", "--masque --h2 --peer [${pre}a29f:c601]:443", np++, 0) // 162.159.198.1:443
            }
            a(arrayOf(auto, Mode.WireGuard), "wg", "--wg", 10813, 0)
            a(arrayOf(auto, Mode.Masque), "masque", "--masque --h2", 10812, 0) // HTTP/2 روی TCP؛ QUIC در ایران معمولاً بسته است
            a(arrayOf(auto, Mode.Masque), "masque-h3", "--masque", 10818, if (m == Mode.Auto) 5 else 0)
            // خروجی واقعاً خارجی (نه IP ایرانیِ WARP): aether → warp → psiphon → اینترنت؛ فقط در خودکار و Psiphon
            val pr = if (m == Mode.Psiphon && !region.isNullOrEmpty()) " --psiphon-region $region" else ""
            a(arrayOf(auto, Mode.Psiphon), "warp-psiphon", "--masque --h2 --psiphon$pr", 10816, 0)
            a(arrayOf(auto, Mode.Psiphon), "wg-psiphon", "--wg --psiphon$pr", 10819, 0)       // WireGuard در ایران سریع وصل می‌شود
            a(arrayOf(auto, Mode.Psiphon), "psiphon", "--psiphon-only$pr", 10817, 0)
            a(arrayOf(auto, Mode.Psiphon), "psiphon-cdn", "--psiphon-only --psiphon-mode cdn$pr", 10820, 0) // فقط meek پشت CDN
            // v0.11.0: Outline SDK (DNS رمزشده + تکه‌تکه کردن TLS/TCP؛ با IPv6 از دروازهٔ NAT64) — فقط حالت جدای خودش
            a(arrayOf(Mode.Outline), "outline", "", 10840, 0)
            return l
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

        private class PEntry(val ppid: Int, val uid: Int, val cmd: String)

        private fun procTable(): Map<Int, PEntry> {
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
        private fun killAll(roots: Set<Int>) {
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

        private fun pidOf(p: Process): Int = try { p.javaClass.getDeclaredField("pid").apply { isAccessible = true }.getInt(p) } catch (_: Throwable) { -1 }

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
                if (e.cmd.startsWith(lib) || e.cmd.contains("$files/") || e.cmd.contains("libaether.so") || e.cmd.contains("libpsiphon.so") || e.cmd.contains("librahoutline.so") || e.uid == myUid) roots.add(pid)
            }
            killAll(roots)
            if (roots.isNotEmpty()) Log.i("RahVPN", "RAH_KILLSTALE killed=${roots.size}")
            return roots.size
        }

        /**
         * همهٔ روش‌ها هم‌زمان؛ روش‌های با خروجی غیرایرانی برتری دارند: اگر روش دیگری زودتر وصل شد،
         * تا مدتی متناسب با زمان آن (۱۰ تا ۳۰ ثانیه) منتظر آن‌ها می‌مانیم. سقف کل ۹۰ ثانیه.
         */
        fun race(ctx: Context, mode: Mode, region: String?, log: (String) -> Unit, cancelled: () -> Boolean): Candidate? {
            killStale(ctx)
            val v6 = hasIPv6(ctx)
            val all = forMode(ctx, mode, region, v6)
            if (mode == Mode.Outline) log(if (v6) "Outline: IPv6 دارید؛ ترافیک از دروازهٔ NAT64 خارجی می‌رود و IP عوض می‌شود." else "⚠ Outline: این اینترنت IPv6 ندارد؛ فقط فیلتر DNS/SNI دور زده می‌شود و IP شما عوض نمی‌شود.")
            if (all.any { it.nat64 } && !v6)
                log("⚠ این اینترنت IPv6 عمومی ندارد؛ روش‌های NAT64 احتمالاً وصل نمی‌شوند (اینترنت همراه معمولاً IPv6 دارد).")
            log("اجرای هم‌زمان ${all.size} روش: ${all.joinToString("، ") { it.name }}")
            val q = LinkedBlockingQueue<Pair<Candidate, Boolean>>()
            all.forEach { c -> thread(isDaemon = true, name = "cand-${c.name}") { q.put(c to try { c.run() } catch (_: Throwable) { false }) } }
            val pending = all.toMutableList()
            var winner: Candidate? = null; var fallback: Candidate? = null
            var graceEnd = Long.MAX_VALUE
            val start = System.currentTimeMillis(); val deadline = start + if (mode == Mode.Outline) 120_000 else 90_000
            var nextTick = start + 10_000
            while (pending.isNotEmpty() && winner == null && !cancelled()) {
                val now = System.currentTimeMillis()
                if (now >= minOf(graceEnd, deadline)) {
                    if (fallback == null) log("زمان ۹۰ ثانیه تمام شد؛ این روش‌ها روی اینترنت شما وصل نشدند: " + pending.joinToString("، ") { it.name })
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
                    if (c.outline) (if (c.nat64Active) " — NAT64 از دروازهٔ ${c.gateway}" else " — بدون تغییر IP") else "")
                c.notice?.let { log("⚠ $it") }
                val foreignLeft = pending.any { it.foreign }
                if (c.foreign || !foreignLeft || mode != Mode.Auto) winner = c
                else if (fallback == null) {
                    fallback = c
                    val grace = (c.tookMs / 1000.0 * 1.5).coerceIn(10.0, 30.0).toInt()
                    graceEnd = System.currentTimeMillis() + grace * 1000L
                    log("… $grace ثانیه فرصت به روش‌های با خروجی غیرایرانی (NAT64/Psiphon) داده شد")
                }
            }
            if (winner == null) winner = fallback
            all.forEach { if (it !== winner) it.dispose() }
            if (cancelled()) { winner?.dispose(); return null }
            return winner
        }
    }
}
