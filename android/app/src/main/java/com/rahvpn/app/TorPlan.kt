package com.rahvpn.app

/**
 * «Tor» — tor از Tor Expert Bundle با پل‌های Snowflake، obfs4، meek یا پل دستی؛ lyrebird هر سه حمل‌کننده را دارد.
 * sing-box ترافیک را به SocksPort همین tor می‌فرستد. ترجمهٔ مستقیم TorPlan.cs ویندوز؛ منطق خالص و بدون وابستگی
 * به اندروید تا در TorPlanTest روی JVM آزموده شود. تنها تفاوت: مسیر lyrebird در اندروید نسبی نیست (کتابخانهٔ
 * بومی در nativeLibraryDir است) پس به‌صورت پارامتر [torrc] می‌آید، نه ثابت ویندوزی pluggable_transports\lyrebird.exe.
 */
object TorPlan {
    const val PORT = 10880
    /** پورت کنترل tor (فقط 127.0.0.1، احراز هویت با کوکی)؛ شمارش جریان‌های کاربر برای اثبات مسیر TUN. */
    const val CONTROL_PORT = 10881
    const val TRANSPORT_KEY = "tor.transport"
    const val BRIDGES_KEY = "tor.bridges"
    const val EXIT_KEY = "tor.exit"

    /** گزینه‌های «پل Tor» (شناسه در تنظیمات؛ اولی پیش‌فرض است). */
    val TRANSPORTS = arrayOf(
        Opt("snowflake", "Snowflake (پیشنهادی)", "پل Snowflake از راه WebRTC و دامنهٔ CDN؛ در ایران بیشتر از بقیه باز می‌ماند"),
        Opt("obfs4", "obfs4", "پل‌های داخلی obfs4 نسخهٔ Tor Browser؛ ترافیک شبیه داده‌ی تصادفی"),
        Opt("meek", "meek (پشت CDN)", "پل meek پشت CDN77؛ کند ولی سخت بسته می‌شود"),
        Opt("auto", "خودکار (همهٔ پل‌های داخلی)", "Snowflake و obfs4 و meek با هم؛ Tor خودش راه باز را پیدا می‌کند"),
        Opt("webtunnel", "WebTunnel (پل دستی)", "پل WebTunnel خودتان از bridges.torproject.org (در کادر پل دستی؛ شبیه HTTPS معمولی)"),
        Opt("manual", "پل دستی", "پل‌هایی که خودتان از bridges.torproject.org یا @GetBridgesBot گرفته‌اید (هر خط یک پل)"))

    /** Exit country options (Windows TorPlan.ExitCountries parity; "" = any non-Iran, IR never offered). */
    val EXIT_COUNTRIES = arrayOf(
        Opt("", "کشور خروجی: خودکار (غیرایرانی)", "Tor خودش سریع‌ترین خروجی غیرایرانی را پیدا می‌کند"),
        Opt("DE", "آلمان", "خروجی Tor از آلمان"), Opt("NL", "هلند", "خروجی Tor از هلند"),
        Opt("GB", "انگلستان", "خروجی Tor از انگلستان"), Opt("FR", "فرانسه", "خروجی Tor از فرانسه"),
        Opt("US", "آمریکا", "خروجی Tor از آمریکا"), Opt("CA", "کانادا", "خروجی Tor از کانادا"),
        Opt("CH", "سوئیس", "خروجی Tor از سوئیس"), Opt("SE", "سوئد", "خروجی Tor از سوئد"),
        Opt("JP", "ژاپن", "خروجی Tor از ژاپن"))
    fun normalizeExit(cc: String?): String {
        val c = (cc ?: "").trim().uppercase()
        return if (EXIT_COUNTRIES.any { it.id == c }) c else ""
    }
    fun setExitLine(cc: String?): String =
        if (normalizeExit(cc).isEmpty()) "SETCONF ExitNodes=\r\n"
        else "SETCONF ExitNodes={" + normalizeExit(cc).lowercase() + "}\r\n"

    /** پل‌های داخلی pt_config.json همان Expert Bundle (همان خط‌های TorPlan.cs). */
    val BUILT_IN: Map<String, List<String>> = mapOf(
        "meek" to listOf("meek_lite 192.0.2.20:80 url=https://1603026938.rsc.cdn77.org front=www.phpmyadmin.net utls=HelloRandomizedALPN"),
        "obfs4" to listOf(
            "obfs4 37.218.245.14:38224 D9A82D2F9C2F65A18407B1D2B764F130847F8B5D cert=bjRaMrr1BRiAW8IE9U5z27fQaYgOhX1UCmOpg2pFpoMvo6ZgQMzLsaTzzQNTlm7hNcb+Sg iat-mode=0",
            "obfs4 209.148.46.65:443 74FAD13168806246602538555B5521A0383A1875 cert=ssH+9rP8dG2NLDN2XuFw63hIO/9MNNinLmxQDpVa+7kTOa9/m+tGWT1SmSYpQ9uTBGa6Hw iat-mode=0",
            "obfs4 146.57.248.225:22 10A6CD36A537FCE513A322361547444B393989F0 cert=K1gDtDAIcUfeLqbstggjIw2rtgIKqdIhUlHp82XRqNSq/mtAjp1BIC9vHKJ2FAEpGssTPw iat-mode=0",
            "obfs4 45.145.95.6:27015 C5B7CD6946FF10C5B3E89691A7D3F2C122D2117C cert=TD7PbUO0/0k6xYHMPW3vJxICfkMZNdkRrb63Zhl5j9dW3iRGiCx0A7mPhe5T2EDzQ35+Zw iat-mode=0",
            "obfs4 51.222.13.177:80 5EDAC3B810E12B01F6FD8050D2FD3E277B289A08 cert=2uplIpLQ0q9+0qMFrK5pkaYRDOe460LL9WHBvatgkuRr/SL31wBOEupaMMJ6koRE6Ld0ew iat-mode=0",
            "obfs4 212.83.43.95:443 BFE712113A72899AD685764B211FACD30FF52C31 cert=ayq0XzCwhpdysn5o0EyDUbmSOx3X/oTEbzDMvczHOdBJKlvIdHHLJGkZARtT4dcBFArPPg iat-mode=1",
            "obfs4 212.83.43.74:443 39562501228A4D5E27FCA4C0C81A01EE23AE3EE4 cert=PBwr+S8JTVZo6MPdHnkTwXJPILWADLqfMGoVvhZClMq/Urndyd42BwX9YFJHZnBB3H0XCw iat-mode=1"),
        "snowflake" to listOf(
            "snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 fingerprint=2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=https://1098762253.rsc.cdn77.org/ fronts=app.datapacket.com,www.datapacket.com ice=stun:stun.epygi.com:3478,stun:stun.uls.co.za:3478,stun:stun.voipgate.com:3478,stun:stun.mixvoip.com:3478,stun:stun.telnyx.com:3478,stun:stun.hot-chilli.net:3478,stun:stun.fitauto.ru:3478,stun:stun.m-online.net:3478 utls-imitate=hellorandomizedalpn",
            "snowflake 192.0.2.4:80 8838024498816A039FCBBAB14E6F40A0843051FA fingerprint=8838024498816A039FCBBAB14E6F40A0843051FA url=https://1098762253.rsc.cdn77.org/ fronts=app.datapacket.com,www.datapacket.com ice=stun:stun.epygi.com:3478,stun:stun.uls.co.za:3478,stun:stun.voipgate.com:3478,stun:stun.mixvoip.com:3478,stun:stun.telnyx.com:3478,stun:stun.hot-chilli.net:3478,stun:stun.fitauto.ru:3478,stun:stun.m-online.net:3478 utls-imitate=hellorandomizedalpn"))

    private val KNOWN_PTS = listOf("obfs4", "meek_lite", "snowflake", "webtunnel", "obfs3", "scramblesuit")

    /**
     * متن پل‌های دستی → فهرست پل‌های معتبر. «Bridge » ابتدای خط، خطوط خالی و # حذف؛ فقط حمل‌کنندهٔ شناخته‌شده
     * یا IP:پورت ساده (پل vanilla). تکراری‌ها یک بار می‌آیند.
     */
    fun parseBridges(text: String?): List<String> {
        val l = mutableListOf<String>()
        for (raw in (text ?: "").replace("\r", "").split('\n')) {
            var s = raw.trim()
            if (s.startsWith("Bridge ", ignoreCase = true)) s = s.substring(7).trim()
            if (s.isEmpty() || s.startsWith("#")) continue
            var first = s.split(' ')[0]
            if (first == "meek") s = "meek_lite" + s.substring(4)
            first = s.split(' ')[0]
            val ok = if (first in KNOWN_PTS) s.split(' ').size >= 2 && hostPort(s.split(' ')[1]) else hostPort(first)
            if (ok && s !in l) l.add(s)
        }
        return l
    }

    private fun hostPort(s: String): Boolean {
        val i = s.lastIndexOf(':'); if (i <= 0 || i == s.length - 1) return false
        val p = s.substring(i + 1).toIntOrNull() ?: return false
        if (p < 1 || p > 65535) return false
        return isIp(s.substring(0, i).trim('[', ']'))
    }

    /** IPAddress.TryParse ویندوز، بدون DNS: IPv4 چهاربخشی یا IPv6 (با :: و دم IPv4). */
    private fun isIp(h: String): Boolean {
        if (':' !in h) return isIpv4(h)
        var s = h
        val zone = s.indexOf('%')
        if (zone >= 0) { if (zone == s.length - 1) return false; s = s.substring(0, zone) }
        val halves = s.split("::")
        if (halves.size > 2) return false
        fun groups(part: String): List<String>? {
            if (part.isEmpty()) return emptyList()
            val g = part.split(':')
            for ((n, x) in g.withIndex()) {
                if ('.' in x) { if (n != g.size - 1 || !isIpv4(x)) return null }
                else if (x.isEmpty() || x.length > 4 || !x.all { it in '0'..'9' || it in 'a'..'f' || it in 'A'..'F' }) return null
            }
            return g
        }
        val left = groups(halves[0]) ?: return false
        if (halves.size == 1) return left.size == 8 || (left.size == 7 && '.' in left.last())
        val right = groups(halves[1]) ?: return false
        val count = left.size + right.size + (if ((left + right).any { '.' in it }) 1 else 0)
        return count < 8
    }

    private fun isIpv4(h: String): Boolean {
        val p = h.split('.')
        return p.size == 4 && p.all { it.isNotEmpty() && it.length <= 3 && it.all { c -> c in '0'..'9' } && it.toInt() <= 255 }
    }

    /** پل‌های این اتصال؛ خالی = پل دستی بدون پل معتبر (خطای E170). حمل‌کنندهٔ ناشناخته/تهی = Snowflake. */
    fun bridges(transport: String?, manual: String?): List<String> = when (transport) {
        "manual" -> parseBridges(manual)
        // پل‌های WebTunnel برای هر کاربر جدا هستند (BridgeDB/Moat)؛ خط‌های webtunnel کادر دستی
        "webtunnel" -> parseBridges(manual).filter { it.startsWith("webtunnel ") }
        "auto" -> BUILT_IN.getValue("snowflake") + BUILT_IN.getValue("obfs4") + BUILT_IN.getValue("meek")
        else -> BUILT_IN[transport ?: ""] ?: BUILT_IN.getValue("snowflake")
    }

    /**
     * متن torrc. dataDir = DataDirectory؛ geoDir = پوشهٔ geoip (هر دو کل مقدار در گیومه — tor آن را باز می‌کند).
     * [lyrebirdPath] مسیر کامل lyrebird در اندروید (nativeLibraryDir) و بدون گیومه نوشته می‌شود: tor مقدار
     * ClientTransportPlugin را روی فاصله می‌شکند و گیومه‌ها را نگه می‌دارد، پس گیومه یعنی argv[0] با گیومهٔ لفظی
     * و پل هرگز اجرا نمی‌شود (بوت روی 0٪ می‌ماند)؛ مسیرهای اندروید فاصله ندارند.
     */
    fun torrc(bridges: List<String>, dataDir: String, geoDir: String?, lyrebirdPath: String,
              port: Int = PORT, control: Int = CONTROL_PORT, exitCountry: String = ""): String {
        val sb = StringBuilder()
        sb.append("SocksPort 127.0.0.1:").append(port).append('\n')
        // پورت کنترل برای شمارش جریان (فقط loopback؛ فایل کوکی در DataDirectory)
        sb.append("ControlPort 127.0.0.1:").append(control).append("\nCookieAuthentication 1\n")
        sb.append("DataDirectory ").append(q(dataDir)).append('\n')
        if (geoDir != null) {
            sb.append("GeoIPFile ").append(q(join(geoDir, "geoip"))).append('\n')
            sb.append("GeoIPv6File ").append(q(join(geoDir, "geoip6"))).append('\n')
        }
        // Tor stability (Windows TorPlan.cs parity): AvoidDiskWrites 0 keeps the consensus/microdescriptor
        // cache on disk; entry guards stay pinned; keepalives + fresh circuits keep a long-lived tunnel alive.
        sb.append("AvoidDiskWrites 0\nUseEntryGuards 1\nKeepalivePeriod 30\nMaxCircuitDirtiness 300\nNewCircuitPeriod 30\nFetchDirInfoEarly 1\nUseMicrodescriptors 1\nSocksTimeout 90\nClientOnly 1\nLog notice stdout\n")
        // خروجی Tor هرگز ایران نیست
        sb.append("ExcludeExitNodes {ir}\nStrictNodes 0\n")
        if (normalizeExit(exitCountry).isNotEmpty()) sb.append("ExitNodes {").append(normalizeExit(exitCountry).lowercase()).append("}\n")
        if (bridges.isNotEmpty()) {
            sb.append("UseBridges 1\n")
            val pts = bridges.map { it.split(' ')[0] }.filter { it in KNOWN_PTS }.distinct()
            val lyPts = pts.filter { it != "snowflake" }
            if (lyPts.isNotEmpty()) sb.append("ClientTransportPlugin ").append(lyPts.joinToString(","))
                .append(" exec ").append(lyrebirdPath).append('\n')
            if ("snowflake" in pts) sb.append("ClientTransportPlugin snowflake exec ").append(lyrebirdPath).append('\n')
            for (b in bridges) sb.append("Bridge ").append(b).append('\n')
        }
        return sb.toString()
    }

    private fun q(p: String?) = "\"" + (p ?: "").replace("\\", "/") + "\""

    // ───── Tor stability: stall rotation, trace-failure actions, soft recovery (pure; TorEngine wires them) ─────
    /** Overall connect deadline for one Tor run (all bridge-window attempts share it). */
    const val DEADLINE_SEC = 175
    /** No bootstrap progress for this long = the bridge window is stalled. */
    const val STALL_NO_PROGRESS_SEC = 40
    /** Still below [STALL_SLOW_PCT] after this long in one attempt = stalled. */
    const val STALL_SLOW_SEC = 90
    const val STALL_SLOW_PCT = 50
    /** Never rotate this close to the overall deadline: a fresh attempt could not finish anyway. */
    const val STALL_DEADLINE_GUARD_SEC = 25
    /** Bridges per attempt (a rotating interleaved window of the full list). */
    const val ATTEMPT_BRIDGE_COUNT = 3

    /**
     * Is this attempt stalled and worth killing for the next bridge window? No progress for 40 s, or still
     * under 50% after 90 s in the attempt — but never at 100% and never within 25 s of the overall deadline.
     */
    fun stallDue(attemptElapsedSec: Double, sinceProgressSec: Double, pct: Int,
                 overallElapsedSec: Double, deadlineSec: Double = DEADLINE_SEC.toDouble()): Boolean {
        if (pct >= 100) return false
        if (deadlineSec - overallElapsedSec <= STALL_DEADLINE_GUARD_SEC) return false
        return sinceProgressSec >= STALL_NO_PROGRESS_SEC ||
            (attemptElapsedSec >= STALL_SLOW_SEC && pct < STALL_SLOW_PCT)
    }

    /**
     * The bridges of attempt [attempt]: the full list interleaved round-robin by transport
     * (snowflake, obfs4, meek, snowflake, …) so every window mixes transports, then a rotating window of
     * [ATTEMPT_BRIDGE_COUNT] (wrapping). Fewer bridges than the window = all of them, every attempt.
     */
    fun attemptBridges(bridges: List<String>?, attempt: Int): List<String> {
        val all = bridges ?: emptyList()
        if (all.isEmpty()) return emptyList()
        val groups = mutableListOf<MutableList<String>>()
        val byKey = mutableMapOf<String, MutableList<String>>()
        for (b in all) {
            val key = b.split(' ')[0]
            val g = byKey.getOrPut(key) { mutableListOf<String>().also { groups.add(it) } }
            g.add(b)
        }
        val mixed = mutableListOf<String>()
        var i = 0
        while (mixed.size < all.size) {
            for (g in groups) if (i < g.size) mixed.add(g[i])
            i++
        }
        val n = mixed.size
        val take = minOf(ATTEMPT_BRIDGE_COUNT, n)
        if (n < ATTEMPT_BRIDGE_COUNT) return mixed // fewer than the window: all of them, same order, every attempt
        val start = ((attempt % n) + n) % n * ATTEMPT_BRIDGE_COUNT % n
        return (0 until take).map { mixed[(start + it) % n] }
    }

    enum class TraceAction { None, Newnym, Rotate }
    /** Bootstrap done but the trace probe keeps failing: 2 fails = fresh circuits (NEWNYM + DNS cache
     *  clear), 4 fails = rotate to the next bridge window. Anything else = keep probing this attempt. */
    fun traceFailAction(fails: Int): TraceAction = when {
        fails >= 4 -> TraceAction.Rotate
        fails == 2 -> TraceAction.Newnym
        else -> TraceAction.None
    }

    /** Guard state deleted between attempts (a pinned dead guard must not poison the next window);
     *  the consensus/microdescriptor cache files are deliberately NOT here — they stay (AvoidDiskWrites 0). */
    val GUARD_STATE_FILES = listOf("state")

    /** Control-port signal lines (tor control-spec): fresh circuits / clear the DNS cache. */
    const val NEWNYM_LINE = "SIGNAL NEWNYM\r\n"
    const val CLEAR_DNS_LINE = "SIGNAL CLEARDNSCACHE\r\n"

    /** Persian log line for a stall/trace rotation to the next bridge window. */
    fun rotateLog(pct: Int, attempt: Int): String =
        "Tor: پل‌ها گیر کردند (بوت ${maxOf(0, pct)}٪)؛ با دستهٔ پل بعدی دوباره تلاش می‌شود (تلاش ${attempt + 1})…"
    /** Persian log line for the soft E301 recovery (NEWNYM before any restart). */
    const val SOFT_LOG = "Tor: داده رد نمی‌کند؛ پیش از راه‌اندازی دوباره، مدار تازه درخواست شد (NEWNYM)…"
    private fun join(dir: String, name: String) = if (dir.isEmpty()) name else dir.trimEnd('/') + "/" + name

    /**
     * سطر لاگ tor که می‌گوید پل (managed proxy / lyrebird) اجرا نشد یا بسته شد — بی‌درنگ خطا، نه انتظار در «بوت 0٪».
     * سطر لاگ خود پل («Managed proxy "lyrebird": … failed …») خرابی اجرا نیست و نادیده گرفته می‌شود.
     */
    fun ptFailed(line: String?): Boolean =
        line != null && line.contains("Managed proxy at '") &&
            (line.contains("' failed at launch") || line.contains("' failed the configuration protocol"))

    /** درصد بوت از سطر لاگ tor («Bootstrapped 45% (...)»)؛ -1 = سطر بوت نیست. */
    fun bootstrap(line: String?): Int {
        if (line == null) return -1
        val i = line.indexOf("Bootstrapped "); if (i < 0) return -1
        val j = i + 13; var k = j
        while (k < line.length && line[k].isDigit()) k++
        if (k <= j || k >= line.length || line[k] != '%') return -1
        val v = line.substring(j, k).toIntOrNull() ?: return -1
        return if (v <= 100) v else -1
    }

    // ───── پورت کنترل (شمارش جریان) — tor control-spec.txt ─────
    /** tor کوکی احراز هویت ۳۲ بایتی را اینجا می‌نویسد (CookieAuthentication 1). */
    fun cookieFile(dataDir: String?): String = join(dataDir ?: "", "control_auth_cookie")

    /** AUTHENTICATE با کوکی به‌صورت hex؛ null = کوکی ۳۲ بایتی نیست. */
    fun authLine(cookie: ByteArray?): String? {
        if (cookie == null || cookie.size != 32) return null
        val sb = StringBuilder("AUTHENTICATE ")
        for (b in cookie) sb.append("%02X".format(b.toInt() and 0xFF))
        return sb.append("\r\n").toString()
    }

    /** سطر پاسخ نهایی «250 OK» (AUTHENTICATE / SETEVENTS). */
    fun replyOk(line: String?): Boolean = line != null && line.trimEnd() == "250 OK"

    /**
     * رویداد «650 STREAM <id> SUCCEEDED <circ> <target> …» یک جریان کاربر (اتصال SOCKS از همین tor).
     * جریان‌های دایرکتوری خود tor (PURPOSE=DIR_FETCH / DIR_UPLOAD) شمرده نمی‌شوند؛ بدون PURPOSE شمرده می‌شود.
     */
    fun userStreamSucceeded(line: String?): Boolean {
        if (line == null || !line.startsWith("650 STREAM ")) return false
        val w = line.trimEnd().split(' ')
        if (w.size < 6 || w[3] != "SUCCEEDED") return false
        val purpose = w.firstOrNull { it.startsWith("PURPOSE=") } ?: return true
        return !purpose.substring(8).startsWith("DIR")
    }
}
