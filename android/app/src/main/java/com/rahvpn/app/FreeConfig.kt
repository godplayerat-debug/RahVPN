package com.rahvpn.app

import java.security.MessageDigest

/**
 * 0.12.0 اندروید (پورت FreeConfig.cs ویندوز، 0.12.0-free-configs + free-route، درخواست مالک ۲۰۲۶-۱۲-۲۱/۲۲): حالت دستی «کانفیگ رایگان».
 * فهرست‌های عمومی هر کشور از 0xRadikal/Free-v2ray-Configs (پوشهٔ Countries/، MIT — assets/licenses/Free-v2ray-Configs.*) دریافت می‌شوند
 * (raw GitHub، آینه‌های jsDelivr cdn/fastly/gcore، حافظهٔ دیسک)، لینک‌های vless / vmess / trojan / ss به outbound‌های Xray تبدیل می‌شوند
 * و انتخاب مرحله‌ای (FreeConfigScan) بهترین را پیدا می‌کند: ۱) دست‌دهی TCP/TLS هم‌زمان، ۲) درخواست واقعی HTTP از داخل Xray با بررسی کشور
 * خروج، ۳) دانلود ۲۵۶ کیلوبایت روی چند تای اول. بهترین با ۲ تا ۳ پشتیبان گرم در همان xray (balancer leastLoad + observatory) وصل می‌شود.
 * هرگز در «خودکار» نیست و هرگز «مستقیم» نامیده نمی‌شود (سرورهای شخص ثالث). منطق محض (بدون دیسک و شبکه) — آزمون FreeConfigTest.
 */
object FreeConfig {
    const val FREE_NO_LIST = "E130"; const val FREE_NONE_REACHED = "E131"; const val FREE_NONE_WORKED = "E132"; const val FREE_WRONG_EXIT = "E133"
    const val REPO = "0xRadikal/Free-v2ray-Configs"; const val BRANCH = "main"
    /** کلید تنظیمات کشور انتخابی (خالی = «خودکار») — همان کلید methods.txt ویندوز. */
    const val KEY = "free.country"
    /** پورت SOCKS موتور اتصال (xray) حالت «کانفیگ رایگان». */
    const val ENGINE_PORT = 10890
    /** اولین پورت SOCKS xray اسکن مرحلهٔ ۲ (یک inbound برای هر کانفیگ). */
    const val SCAN_BASE_PORT = 46100
    /** پشتیبان‌های گرم کنار بهترین در موتور اتصال. */
    const val BACKUPS = 3
    /** سقف صف مرحلهٔ ۱ (فهرست آمریکا ~۱۴۰۰ کانفیگ) و دست‌دهی‌های هم‌زمان. */
    const val POOL_CAP = 300; const val STAGE1_PARALLEL = 48
    const val PROBE_HOST = "www.cloudflare.com"; const val PROBE_PATH = "/cdn-cgi/trace"
    const val OBSERVE_URL = "https://www.gstatic.com/generate_204"; const val OBSERVE_INTERVAL = "10s"
    /** فهرست ذخیره‌شدهٔ جوان‌تر از این همان لحظه استفاده می‌شود (و پشت صحنه تازه می‌شود). */
    const val CACHE_FRESH_SEC = 30 * 60L
    const val HISTORY_KEEP_SEC = 30 * 86400L; const val HISTORY_RECENT_SEC = 7 * 86400L
    /** شروع هر آینه بعد از قبلی (میلی‌ثانیه). */
    const val MIRROR_STAGGER_MS = 1500
    /** 0.12.0-free-route: فهرستی که هیچ حافظه‌ای ندارد دست‌کم این‌قدر وقت دریافت دارد، بعد پشت صحنه ادامه می‌دهد. */
    const val NO_CACHE_FETCH_MS = 9000; const val NO_CACHE_BACKGROUND_MS = 25000
    const val ENGINE_ROOM_MS = 3000

    class Country(val code: String, val file: String, val name: String)
    /** فایل‌های Countries/ منبع (کد، فایل، نام فارسی) — همان جدول ویندوز؛ ایران نیست. */
    val COUNTRIES = listOf(
        Country("US", "United_States", "آمریکا"), Country("GB", "United_Kingdom", "انگلستان"), Country("DE", "Germany", "آلمان"), Country("CA", "Canada", "کانادا"),
        Country("NL", "The_Netherlands", "هلند"), Country("FR", "France", "فرانسه"), Country("JP", "Japan", "ژاپن"), Country("BE", "Belgium", "بلژیک"),
        Country("CH", "Switzerland", "سوئیس"), Country("SG", "Singapore", "سنگاپور"), Country("IT", "Italy", "ایتالیا"), Country("SE", "Sweden", "سوئد"),
        Country("ES", "Spain", "اسپانیا"), Country("HK", "Hong_Kong", "هنگ‌کنگ"), Country("TR", "Turkey", "ترکیه"), Country("AT", "Austria", "اتریش"),
        Country("KR", "South_Korea", "کرهٔ جنوبی"), Country("PL", "Poland", "لهستان"), Country("FI", "Finland", "فنلاند"), Country("AU", "Australia", "استرالیا"),
        Country("KZ", "Kazakhstan", "قزاقستان"), Country("IN", "India", "هند"), Country("SK", "Slovakia", "اسلواکی"), Country("LU", "Luxembourg", "لوکزامبورگ"),
        Country("LV", "Latvia", "لتونی"), Country("TM", "Turkmenistan", "ترکمنستان"), Country("MX", "Mexico", "مکزیک"), Country("NP", "Nepal", "نپال"),
        Country("RO", "Romania", "رومانی"), Country("BG", "Bulgaria", "بلغارستان"), Country("IS", "Iceland", "ایسلند"), Country("MD", "Moldova", "مولداوی"),
        Country("NO", "Norway", "نروژ"), Country("TJ", "Tajikistan", "تاجیکستان"), Country("AR", "Argentina", "آرژانتین"), Country("BR", "Brazil", "برزیل"),
        Country("EG", "Egypt", "مصر"), Country("NZ", "New_Zealand", "نیوزیلند"), Country("UA", "Ukraine", "اوکراین"), Country("ID", "Indonesia", "اندونزی"),
        Country("IE", "Ireland", "ایرلند"), Country("IL", "Israel", "اسرائیل"), Country("LT", "Lithuania", "لیتوانی"), Country("TW", "Taiwan", "تایوان"),
        Country("ZA", "South_Africa", "آفریقای جنوبی"), Country("PH", "Philippines", "فیلیپین"), Country("PT", "Portugal", "پرتغال"), Country("RS", "Serbia", "صربستان"),
        Country("CZ", "Czechia", "چک"), Country("HR", "Croatia", "کرواسی"), Country("HU", "Hungary", "مجارستان"), Country("VN", "Vietnam", "ویتنام"),
        Country("CO", "Colombia", "کلمبیا"), Country("DK", "Denmark", "دانمارک"), Country("EE", "Estonia", "استونی"), Country("NG", "Nigeria", "نیجریه"),
        Country("PE", "Peru", "پرو"), Country("BY", "Belarus", "بلاروس"), Country("KH", "Cambodia", "کامبوج"), Country("LK", "Sri_Lanka", "سریلانکا"),
        Country("ME", "Montenegro", "مونته‌نگرو"), Country("MY", "Malaysia", "مالزی"), Country("AE", "United_Arab_Emirates", "امارات"), Country("GR", "Greece", "یونان"),
        Country("MM", "Myanmar", "میانمار"), Country("TH", "Thailand", "تایلند"))
    /** «خودکار»: فهرست‌های این کشورها با هم؛ هر خروجی غیرایرانی قبول است. */
    val AUTO_CODES = listOf("DE", "NL", "GB", "FR", "SE", "FI", "CH", "CA")

    /** کشور ذخیره‌شدهٔ معتبر (حروف بزرگ) یا "" = «خودکار». */
    fun country(saved: String?): String { val c = (saved ?: "").trim().uppercase(); return if (COUNTRIES.any { it.code == c }) c else "" }
    fun filesFor(country: String?): List<String> { val c = country(country)
        return if (c == "") AUTO_CODES.map { a -> COUNTRIES.first { it.code == a }.file } else listOf(COUNTRIES.first { it.code == c }.file) }
    /** نشانی‌های دریافت یک فایل به ترتیب: raw GitHub و سه آینهٔ jsDelivr. */
    fun urls(file: String) = listOf(
        "https://raw.githubusercontent.com/$REPO/$BRANCH/Countries/$file.txt",
        "https://cdn.jsdelivr.net/gh/$REPO@$BRANCH/Countries/$file.txt",
        "https://fastly.jsdelivr.net/gh/$REPO@$BRANCH/Countries/$file.txt",
        "https://gcore.jsdelivr.net/gh/$REPO@$BRANCH/Countries/$file.txt")
    fun title(code: String?): String { val c = country(code); return if (c == "") "خودکار (پیشنهادی)" else "${COUNTRIES.first { it.code == c }.name} ($c)" }
    /** گزینه‌های کشور برای ردیف «کشور کانفیگ» (اولی = خودکار). */
    val OPTIONS: Array<Opt> get() = (listOf(Opt("", "🌐 خودکار (پیشنهادی)", "فهرست چند کشور نزدیک با هم؛ هر خروجی غیرایرانی قبول است")) +
        COUNTRIES.map { Opt(it.code, "${MainFlags.flag(it.code)} ${it.name} (${it.code})", "") }).toTypedArray()
    /** خروجی قبول است؟ کشور انتخابی: دقیقاً همان. «خودکار»: هر کشور معلومِ غیرایرانی. */
    fun exitOk(country: String?, loc: String?): Boolean {
        val l = (loc ?: "").trim().uppercase()
        if (l.length != 2 || l == "XX" || l == "T1") return false
        val c = country(country)
        return if (c == "") l != "IR" else l == c
    }

    // ── لینک‌ها ──
    class Link(val proto: String, val host: String, val port: Int, val name: String, val outbound: String, val tlsSni: String?) {
        var raw: String = ""; var key: String = ""
        /** 0.12.2 (سازندهٔ کانفیگ، فقط فهرست BPB): outbound «freedom» فرگمنت که این کانفیگ از آن شماره‌گیری می‌کند (برچسب FRAG_TAG)، یا null. */
        var frag: String? = null
        override fun toString() = "$proto $host:$port"
    }

    /** شناسهٔ پایدار کانفیگ: ۱۶ نویسهٔ اول hex از SHA-1 لینک بدون #نام. */
    fun keyOf(link: String?): String {
        var s = (link ?: "").trim(); val h = s.indexOf('#'); if (h >= 0) s = s.substring(0, h)
        val b = MessageDigest.getInstance("SHA-1").digest(s.toByteArray(Charsets.UTF_8))
        return (0 until 8).joinToString("") { "%02x".format(b[it]) }
    }

    /** [bpbFragment] = 0.12.2: پارامتر «fragment=» لینک (سازندهٔ کانفیگ) فقط برای فهرست «کانفیگ‌های BPB» اجرا می‌شود؛ «کانفیگ رایگان» مثل 0.12.0. */
    fun parseAll(text: String?, bpbFragment: Boolean = false): List<Link> {
        val r = ArrayList<Link>(); val seen = HashSet<String>()
        if (text.isNullOrEmpty()) return r
        var body: String = text
        val t = text.trim()
        if (!t.contains("://")) tryB64(t.replace("\r", "").replace("\n", ""))?.let { if (it.contains("://")) body = it }
        for (raw in body.split('\n')) { val l = parse(raw, bpbFragment); if (l != null && seen.add(l.key)) r.add(l) }
        return r
    }

    fun parse(line: String?, bpbFragment: Boolean = false): Link? {
        val s = (line ?: "").trim()
        if (s.isEmpty() || s.startsWith("#")) return null
        return try {
            val l = when {
                s.startsWith("vless://", true) -> vless(s, "vless")
                s.startsWith("trojan://", true) -> vless(s, "trojan")
                s.startsWith("vmess://", true) -> vmess(s)
                s.startsWith("ss://", true) -> ss(s)
                else -> null
            }
            if (l == null || l.host.isEmpty() || l.port <= 0 || l.port > 65535) null
            else if (bpbFragment && (l.proto == "vless" || l.proto == "trojan") && fragOf(s) != null) withFrag(l, fragOf(s)!!).also { it.raw = s; it.key = keyOf(s) }
            else l.also { it.raw = s; it.key = keyOf(s) }
        } catch (_: Exception) { null }
    }

    private fun unesc(s: String): String = try { java.net.URLDecoder.decode(s.replace("+", "%2B"), "UTF-8") } catch (_: Exception) { s }
    private fun nameOf(s: String): String { val h = s.indexOf('#'); return if (h >= 0) unesc(s.substring(h + 1)) else "" }
    private fun noName(s: String): String { val h = s.indexOf('#'); return if (h >= 0) s.substring(0, h) else s }
    private fun query(q: String?): Map<String, String> {
        val d = java.util.TreeMap<String, String>(String.CASE_INSENSITIVE_ORDER)
        for (kv in (q ?: "").split('&')) {
            if (kv.isEmpty()) continue; val e = kv.indexOf('=')
            val k = if (e < 0) kv else kv.substring(0, e); var v = if (e < 0) "" else kv.substring(e + 1)
            v = try { java.net.URLDecoder.decode(v, "UTF-8") } catch (_: Exception) { v }
            d[k] = v
        }
        return d
    }
    private fun hostPort(hp0: String): Pair<String, Int>? {
        val hp = hp0.trim().trimEnd('/')
        val c = hp.lastIndexOf(':'); if (c <= 0) return null
        val h = hp.substring(0, c).trim('[', ']')
        val ps = hp.substring(c + 1)
        if (ps.isEmpty() || !ps.all { it in '0'..'9' }) return null
        return h to (ps.toIntOrNull() ?: return null)
    }
    private fun g(d: Map<String, String>, k: String, def: String) = d[k] ?: def

    private fun vless(s: String, proto: String): Link? {
        val body = noName(s).substring(proto.length + 3)
        val q = body.indexOf('?'); val main = if (q >= 0) body.substring(0, q) else body; val qs = if (q >= 0) body.substring(q + 1) else ""
        val at = main.lastIndexOf('@'); if (at <= 0) return null
        val cred = unesc(main.substring(0, at))
        val (host, port) = hostPort(main.substring(at + 1)) ?: return null
        if (cred.isEmpty()) return null
        val p = query(qs)
        val sec = g(p, "security", if (proto == "trojan") "tls" else "none").lowercase()
        if (sec != "none" && sec != "tls" && sec != "reality") return null
        if (proto == "vless" && g(p, "encryption", "none") != "none") return null
        val sni = arrayOfNulls<String>(1)
        val stream = stream(g(p, "type", "tcp"), g(p, "path", ""), g(p, "host", ""), g(p, "serviceName", ""), g(p, "mode", ""), g(p, "headerType", ""),
            sec, g(p, "sni", g(p, "peer", "")), g(p, "fp", ""), g(p, "alpn", ""), g(p, "pbk", ""), g(p, "sid", ""), g(p, "spx", ""),
            g(p, "allowInsecure", g(p, "insecure", "0")) == "1", host, sni) ?: return null
        val flow = g(p, "flow", "")
        if (flow != "" && flow != "xtls-rprx-vision" && flow != "xtls-rprx-vision-udp443") return null
        val settings = if (proto == "vless")
            "{\"vnext\":[{\"address\":${j(host)},\"port\":$port,\"users\":[{\"id\":${j(cred)},\"encryption\":\"none\"" + (if (flow != "") ",\"flow\":${j(flow)}" else "") + "}]}]}"
        else "{\"servers\":[{\"address\":${j(host)},\"port\":$port,\"password\":${j(cred)}}]}"
        return Link(proto, host, port, nameOf(s), "{\"protocol\":\"$proto\",\"settings\":$settings,\"streamSettings\":$stream,\"tag\":\"TAG\"}", sni[0])
    }

    private fun vmess(s: String): Link? {
        val js = tryB64(noName(s).substring(8)) ?: return null
        val d = flatJson(js) ?: return null
        val host = g(d, "add", ""); val id = g(d, "id", "")
        val port = g(d, "port", "").takeIf { it.isNotEmpty() && it.all { c -> c in '0'..'9' } }?.toIntOrNull() ?: return null
        if (host == "" || id == "") return null
        val tls = g(d, "tls", "").lowercase(); val sec = if (tls == "tls") "tls" else if (tls == "reality") "reality" else "none"
        val sni = arrayOfNulls<String>(1)
        val stream = stream(g(d, "net", "tcp"), g(d, "path", ""), g(d, "host", ""), g(d, "path", ""), g(d, "mode", ""), g(d, "type", ""),
            sec, g(d, "sni", ""), g(d, "fp", ""), g(d, "alpn", ""), g(d, "pbk", ""), g(d, "sid", ""), g(d, "spx", ""), false, host, sni) ?: return null
        val aid = g(d, "aid", "0").toIntOrNull() ?: 0
        val scy = g(d, "scy", "auto").ifEmpty { "auto" }
        return Link("vmess", host, port, g(d, "ps", ""), "{\"protocol\":\"vmess\",\"settings\":{\"vnext\":[{\"address\":${j(host)},\"port\":$port,\"users\":[{\"id\":${j(id)}" +
            ",\"alterId\":$aid,\"security\":${j(scy)}}]}]},\"streamSettings\":$stream,\"tag\":\"TAG\"}", sni[0])
    }

    val SS_CIPHERS = listOf("aes-128-gcm", "aes-256-gcm", "chacha20-poly1305", "chacha20-ietf-poly1305", "xchacha20-poly1305", "xchacha20-ietf-poly1305",
        "2022-blake3-aes-128-gcm", "2022-blake3-aes-256-gcm", "2022-blake3-chacha20-poly1305", "none", "plain")

    private fun ss(s: String): Link? {
        var body = noName(s).substring(5)
        val q = body.indexOf('?')
        if (q >= 0) { val p = query(body.substring(q + 1)); if ((p["plugin"] ?: "") != "") return null; body = body.substring(0, q) }
        body = body.trimEnd('/')
        var userinfo: String?; val hp: String
        val at = body.lastIndexOf('@')
        if (at > 0) { userinfo = unesc(body.substring(0, at)); hp = body.substring(at + 1); if (!userinfo.contains(":")) userinfo = tryB64(userinfo) }
        else { val all = tryB64(body) ?: return null; val a2 = all.lastIndexOf('@'); if (a2 <= 0) return null; userinfo = all.substring(0, a2); hp = all.substring(a2 + 1) }
        if (userinfo == null) return null
        val c = userinfo.indexOf(':'); if (c <= 0) return null
        val method = userinfo.substring(0, c).lowercase(); val pass = userinfo.substring(c + 1)
        if (method !in SS_CIPHERS) return null
        val (host, port) = hostPort(hp) ?: return null
        return Link("shadowsocks", host, port, nameOf(s), "{\"protocol\":\"shadowsocks\",\"settings\":{\"servers\":[{\"address\":${j(host)},\"port\":$port,\"method\":${j(method)}" +
            ",\"password\":${j(pass)}}]},\"tag\":\"TAG\"}", null)
    }

    /** streamSettings برای یک انتقال + امنیت، یا null وقتی پشتیبانی نمی‌شود (kcp، quic، h2، ناشناخته). tlsSni[0] = SNI مرحلهٔ ۱. */
    private fun stream(net0: String?, path: String, host: String, service: String, mode: String, header: String, sec: String, sni: String, fp: String, alpn: String,
                       pbk: String, sid: String, spx: String, insecure: Boolean, address: String, tlsSni: Array<String?>): String? {
        tlsSni[0] = null
        var net = (net0 ?: "tcp").lowercase(); if (net == "" || net == "raw") net = "tcp"
        if (net == "splithttp") net = "xhttp"
        val sb = StringBuilder("{\"network\":\"$net\"")
        val p = if (path == "") "/" else path
        when (net) {
            "tcp" -> {
                if (header.lowercase() == "http")
                    sb.append(",\"tcpSettings\":{\"header\":{\"type\":\"http\",\"request\":{\"path\":[${j(p)}]" +
                        (if (host != "") ",\"headers\":{\"Host\":[" + host.split(',').joinToString(",") { j(it.trim()) } + "]}" else "") + "}}}")
                else if (header.isNotEmpty() && header != "none") return null
            }
            "ws" -> sb.append(",\"wsSettings\":{\"path\":${j(p)}" + (if (host != "") ",\"host\":${j(host)}" else "") + "}")
            "httpupgrade" -> sb.append(",\"httpupgradeSettings\":{\"path\":${j(p)}" + (if (host != "") ",\"host\":${j(host)}" else "") + "}")
            "xhttp" -> sb.append(",\"xhttpSettings\":{\"path\":${j(p)}" + (if (host != "") ",\"host\":${j(host)}" else "") + ",\"mode\":${j(if (mode == "") "auto" else mode)}}")
            "grpc" -> sb.append(",\"grpcSettings\":{\"serviceName\":${j(service)}" + (if (mode == "multi") ",\"multiMode\":true" else "") + "}")
            else -> return null
        }
        val server = if (sni != "") sni else if (host != "" && net != "grpc") host.split(',')[0].trim() else address
        if (sec == "tls") {
            sb.append(",\"security\":\"tls\",\"tlsSettings\":{\"serverName\":${j(server)}" + (if (insecure) ",\"allowInsecure\":true" else "") +
                (if (fp != "") ",\"fingerprint\":${j(fp)}" else "") +
                (if (alpn != "") ",\"alpn\":[" + alpn.split(',').map { j(it.trim()) }.filter { it != "\"\"" }.joinToString(",") + "]" else "") + "}")
            tlsSni[0] = server
        } else if (sec == "reality") {
            if (pbk == "") return null
            sb.append(",\"security\":\"reality\",\"realitySettings\":{\"serverName\":${j(server)},\"fingerprint\":${j(if (fp == "") "chrome" else fp)}" +
                ",\"publicKey\":${j(pbk)},\"shortId\":${j(sid)}" + (if (spx != "") ",\"spiderX\":${j(spx)}" else "") + "}")
            tlsSni[0] = server
        }
        sb.append("}")
        return sb.toString()
    }

    /** base64 استاندارد یا URL-safe با/بی padding → متن UTF-8؛ null اگر base64 نیست. */
    fun tryB64(s0: String?): String? {
        if (s0.isNullOrEmpty()) return null
        var s = s0.trim().replace('-', '+').replace('_', '/')
        if (s.any { ch -> !((ch.isLetterOrDigit() && ch.code < 128) || ch == '+' || ch == '/' || ch == '=') }) return null
        s = s.trimEnd('='); s += "=".repeat((4 - s.length % 4) % 4)
        return try { String(java.util.Base64.getDecoder().decode(s), Charsets.UTF_8) } catch (_: Exception) { null }
    }

    /** شیء JSON تخت (رشته / عدد / bool) → نگاشت؛ برای لینک‌های vmess کافی است. */
    fun flatJson(js0: String): Map<String, String>? {
        val d = java.util.TreeMap<String, String>(String.CASE_INSENSITIVE_ORDER)
        val js = js0.trim()
        if (js.length < 2 || js[0] != '{') return null
        var i = 1
        fun skip() { while (i < js.length && js[i].isWhitespace()) i++ }
        fun str(): String? {
            if (js[i] != '"') return null; i++
            val sb = StringBuilder()
            while (i < js.length && js[i] != '"') {
                if (js[i] == '\\' && i + 1 < js.length) {
                    val e = js[++i]
                    if (e == 'u' && i + 4 < js.length) { sb.append(js.substring(i + 1, i + 5).toInt(16).toChar()); i += 4 }
                    else sb.append(when (e) { 'n' -> '\n'; 't' -> '\t'; 'r' -> '\r'; 'b' -> '\b'; 'f' -> '\u000c'; else -> e })
                } else sb.append(js[i])
                i++
            }
            i++
            return sb.toString()
        }
        while (i < js.length) {
            skip(); if (i >= js.length) return null
            if (js[i] == '}') return d
            if (js[i] == ',') { i++; continue }
            val k = str() ?: return null
            skip(); if (i >= js.length || js[i] != ':') return null; i++; skip()
            if (i >= js.length) return null
            val v: String? = if (js[i] == '"') str() else { val st = i; while (i < js.length && js[i] != ',' && js[i] != '}') i++; js.substring(st, i).trim().let { if (it == "null") "" else it } }
            if (v == null) return null
            d[k] = v
        }
        return null
    }

    fun j(s: String?): String {
        val sb = StringBuilder("\"")
        for (ch in s ?: "") sb.append(when { ch == '"' -> "\\\""; ch == '\\' -> "\\\\"; ch.code < 0x20 -> "\\u%04x".format(ch.code); else -> ch.toString() })
        return sb.append('"').toString()
    }

    fun outboundOf(l: Link, tag: String): String {
        val o = l.outbound.replace("\"tag\":\"TAG\"", "\"tag\":" + j(tag))
        val f = l.frag ?: return o
        return o.replace(j(FRAG_TAG), j(fragTag(tag))) + "," + f.replace(j(FRAG_TAG), j(fragTag(tag)))
    }

    // ── 0.12.2: فرگمنت لینک‌های سازندهٔ کانفیگ (fragment=<packets>,<length>,<interval>؛ Xray: sockopt.dialerProxy → freedom.fragment) ──
    const val FRAG_TAG = "FRAGTAG"
    /** برچسب outbound فرگمنت: «frag-» جلو (نه «-frag» پشت) تا گزینشگر «f-» بالانسر / observatory آن را نگیرد (وگرنه ترافیک مستقیم می‌رفت). */
    fun fragTag(tag: String) = "frag-$tag"
    val FRAG_PACKETS = listOf("tlshello", "1-1", "1-2", "1-3", "1-5")
    private fun range(v: String) = Regex("^[0-9]{1,5}(-[0-9]{1,5})?$").matches(v) && v.split('-').let { p -> p.size == 1 || p[0].toInt() <= p[1].toInt() }
    /** «fragment=» درست → (packets، length، interval)، وگرنه null (نادرست = بدون فرگمنت). */
    fun fragOf(link: String): Triple<String, String, String>? {
        val s = noName(link); val q = s.indexOf('?'); if (q < 0) return null
        val v = query(s.substring(q + 1))["fragment"] ?: return null
        val p = v.split(',').map { it.trim() }
        if (p.size != 3 || p[0] !in FRAG_PACKETS || !range(p[1]) || !range(p[2])) return null
        return Triple(p[0], p[1], p[2])
    }
    private fun withFrag(l: Link, f: Triple<String, String, String>): Link {
        val k = l.outbound.indexOf(",\"streamSettings\":"); val e = l.outbound.lastIndexOf("},\"tag\":\"TAG\"}")
        if (k < 0 || e < 0) return l
        val o = l.outbound.substring(0, e) + ",\"sockopt\":{\"dialerProxy\":${j(FRAG_TAG)}}" + l.outbound.substring(e)
        return Link(l.proto, l.host, l.port, l.name, o, l.tlsSni).also {
            it.frag = "{\"protocol\":\"freedom\",\"settings\":{\"fragment\":{\"packets\":${j(f.first)},\"length\":${j(f.second)},\"interval\":${j(f.third)}}},\"tag\":${j(FRAG_TAG)}}" }
    }

    /** xray اسکن مرحلهٔ ۲: یک inbound SOCKS برای هر کانفیگ (basePort+i) به outbound خودش «s-i». */
    fun scanConfig(links: List<Link>, basePort: Int): String {
        val sb = StringBuilder("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"},\"dns\":{\"servers\":[\"1.1.1.1\",\"8.8.8.8\"]},\"inbounds\":[")
        sb.append(links.indices.joinToString(",") { i -> "{\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":${basePort + i},\"settings\":{\"udp\":false},\"tag\":\"in-$i\"}" })
        sb.append("],\"outbounds\":[").append(links.withIndex().joinToString(",") { (i, l) -> outboundOf(l, "s-$i") })
        sb.append("],\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[")
        sb.append(links.indices.joinToString(",") { i -> "{\"type\":\"field\",\"inboundTag\":[\"in-$i\"],\"outboundTag\":\"s-$i\"}" })
        sb.append("]}}")
        return sb.toString()
    }

    const val VIA_TAG = "via"
    fun via(outbound: String, dialVia: Int): String = if (dialVia <= 0 || outbound.isEmpty() || outbound[0] != '{' || outbound.contains("\"dialerProxy\"")) outbound
        else "{\"proxySettings\":{\"tag\":\"$VIA_TAG\",\"transportLayer\":true}," + outbound.substring(1)
    /** هزینهٔ balancer رتبهٔ i (xray: RTT × √هزینه → ۱×، ۲×، ۳×، ۴×). */
    fun cost(rank: Int) = (rank + 1) * (rank + 1)

    // ── 0.12.2 (BPB + TUN، گزارش میدانی ویندوز 2e8a579: موتور وصل، ترافیک سیستم 0/3 و «DNS نه» → E203) ──
    // Worker پنل BPB v5.1.1 روی Trojan اصلاً UDP نمی‌دهد («only TCP (CONNECT) is allowed») و روی VLESS فقط UDP پورت 53 (با DoH خود Worker
    // به cloudflare-dns.com). بالانسر کانفیگ‌های Trojan و VLESS را با هم دارد، پس DNS سیستم (UDP 1.1.1.1:53 از hev) روی Trojan هیچ‌وقت جواب
    // نمی‌گرفت و QUIC/UDP دیگر روی هر دو بی‌جواب می‌ماند (آزمون محلی: Trojan قدیم = بی‌جواب، جدید = جواب ≈ 50 ms). مثل کانفیگ‌های خود BPB:
    // هر درخواست پورت 53 (UDP/TCP) → outbound «dns» Xray → DoH (TCP) به 8.8.8.8 از همان تونل (بالانسر)؛ بقیهٔ UDP (QUIC و …) → blackhole
    // تا برنامه‌ها بی‌درنگ به TCP برگردند. 8.8.8.8 چون Worker به IPهای کلادفلر (1.1.1.1) مستقیم وصل نمی‌شود (= remoteDNS پیش‌فرض BPB).
    const val BPB_DOH = "https://8.8.8.8/dns-query"; const val BPB_DNS_TAG = "dns-q"; const val BPB_DNS_OUT = "dns-out"; const val BPB_BLOCK = "block"
    const val BPB_DNS = "\"dns\":{\"servers\":[\"$BPB_DOH\"],\"queryStrategy\":\"UseIPv4\",\"tag\":\"$BPB_DNS_TAG\"},"
    const val BPB_DNS_OUTBOUNDS = ",{\"protocol\":\"dns\",\"tag\":\"$BPB_DNS_OUT\"},{\"protocol\":\"blackhole\",\"tag\":\"$BPB_BLOCK\"}"
    const val BPB_DNS_RULES = "{\"type\":\"field\",\"inboundTag\":[\"socks-in\"],\"port\":\"53\",\"outboundTag\":\"$BPB_DNS_OUT\"}," +
        "{\"type\":\"field\",\"inboundTag\":[\"$BPB_DNS_TAG\"],\"balancerTag\":\"free\"}," +
        "{\"type\":\"field\",\"inboundTag\":[\"socks-in\"],\"network\":\"udp\",\"outboundTag\":\"$BPB_BLOCK\"},"

    /**
     * موتور اتصال: SOCKS روی port → balancer روی بهترین (f-0) و تا BACKUPS پشتیبان گرم؛ leastLoad با هزینه‌های ۱، ۴، ۹، ۱۶. dialVia
     * (0.12.0-free-route): پورت SOCKS که هر سرور رایگان از آن شماره‌گیری می‌شود (راه خروج «کانفیگ رایگان» Outline / مستقیم = راه عبور rah-outline).
     */
    fun engineConfig(ranked: List<Link>, port: Int, dialVia: Int = 0, bpb: Boolean = false): String {
        val use = ranked.take(1 + BACKUPS)
        val sb = StringBuilder("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"},")
        sb.append(if (bpb) BPB_DNS else "\"dns\":{\"servers\":[\"1.1.1.1\",\"8.8.8.8\"]},")
        sb.append("\"inbounds\":[{\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":$port,\"settings\":{\"udp\":true},\"sniffing\":{\"enabled\":true,\"destOverride\":[\"http\",\"tls\"],\"routeOnly\":true},\"tag\":\"socks-in\"}],")
        sb.append("\"outbounds\":[").append(use.withIndex().joinToString(",") { (i, l) -> via(outboundOf(l, "f-$i"), dialVia) })
        if (dialVia > 0) sb.append(",{\"protocol\":\"socks\",\"settings\":{\"servers\":[{\"address\":\"127.0.0.1\",\"port\":$dialVia}]},\"tag\":\"$VIA_TAG\"}")
        if (bpb) sb.append(BPB_DNS_OUTBOUNDS)
        sb.append("],")
        sb.append("\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[").append(if (bpb) BPB_DNS_RULES else "")
        sb.append("{\"type\":\"field\",\"inboundTag\":[\"socks-in\"],\"balancerTag\":\"free\"}],")
        sb.append("\"balancers\":[{\"tag\":\"free\",\"selector\":[\"f-\"],\"fallbackTag\":\"f-0\",\"strategy\":{\"type\":\"leastLoad\",\"settings\":{\"expected\":1,\"costs\":[")
        sb.append(use.indices.joinToString(",") { i -> "{\"regexp\":false,\"match\":\"f-$i\",\"value\":${cost(i)}}" })
        sb.append("]}}}]},")
        sb.append("\"observatory\":{\"subjectSelector\":[\"f-\"],\"probeUrl\":${j(OBSERVE_URL)},\"probeInterval\":${j(OBSERVE_INTERVAL)},\"enableConcurrency\":true}}")
        return sb.toString()
    }

    // ── بودجه ──
    class Budget(val totalMs: Int, val fetchMs: Int, val stage2Count: Int, val stage3Count: Int, val full: Boolean) {
        /** تقسیم زمان باقی‌مانده بعد از دریافت: مرحلهٔ ۱ ¼، مرحلهٔ ۲ ½، مرحلهٔ ۳ ¼. */
        fun split(left0: Int): Triple<Int, Int, Int> { val l = maxOf(1500, left0); return Triple(l / 4, l / 2, l - l / 4 - l / 2) }
    }
    /** زمان انتخاب از «زمان اسکن» (۰ = بی‌محدودیت → ۴۵ ث) که «مهلت اتصال» انتخابی (>۰) سقفش است، منهای ENGINE_ROOM_MS؛ حداقل ۶ ث. */
    fun budgetFor(scanSec: Int, connectSec: Int, full: Boolean): Budget {
        var t = if (scanSec > 0) scanSec else 45
        if (connectSec in 1 until t) t = connectSec
        val ms = maxOf(6000, t * 1000 - ENGINE_ROOM_MS)
        return Budget(ms, minOf(8000, ms * 3 / 10), if (scanSec <= 0) 48 else if (scanSec >= 30) 32 else if (scanSec >= 20) 20 else 12, if (full) 5 else 3, full)
    }

    // ── سابقهٔ موفقیت ──
    class Hist(var ok: Int = 0, var fail: Int = 0, var lastOk: Long = 0, var lastSeen: Long = 0)
    fun loadHistory(lines: List<String>?): MutableMap<String, Hist> {
        val d = HashMap<String, Hist>()
        for (line in lines ?: emptyList()) {
            val p = line.trim().split(' ')
            if (p.size == 5) { val ok = p[1].toIntOrNull(); val f = p[2].toIntOrNull(); val lo = p[3].toLongOrNull(); val ls = p[4].toLongOrNull()
                if (ok != null && f != null && lo != null && ls != null) d[p[0]] = Hist(ok, f, lo, ls) }
        }
        return d
    }
    fun saveHistory(d: Map<String, Hist>, now: Long): List<String> = d.entries.filter { now - it.value.lastSeen <= HISTORY_KEEP_SEC }
        .sortedByDescending { it.value.lastSeen }.take(3000).map { "${it.key} ${it.value.ok} ${it.value.fail} ${it.value.lastOk} ${it.value.lastSeen}" }
    fun record(d: MutableMap<String, Hist>, key: String, worked: Boolean, now: Long) {
        val h = d.getOrPut(key) { Hist() }
        if (worked) { h.ok = minOf(20, h.ok + 1); h.fail = maxOf(0, h.fail - 1); h.lastOk = now } else h.fail = minOf(20, h.fail + 1)
        h.lastSeen = now
    }
    /** امتیاز (ms) کانفیگی که اخیراً کار کرده: ۱۰۰ ms برای هر موفقیت خالص، حداکثر ۳۰۰؛ اگر در HISTORY_RECENT کار نکرده ۰. */
    fun bonus(d: Map<String, Hist>?, key: String, now: Long): Int {
        val h = d?.get(key) ?: return 0
        return if (h.lastOk > 0 && now - h.lastOk <= HISTORY_RECENT_SEC) maxOf(0, minOf(300, 100 * (h.ok - h.fail))) else 0
    }

    fun <T> stage2Order(reached: Collection<T>, handshakeMs: (T) -> Int, bonus: (T) -> Int, count: Int): List<T> =
        reached.filter { handshakeMs(it) >= 0 }.sortedWith(compareByDescending<T> { bonus(it) }.thenBy { handshakeMs(it) }).take(count)

    /** امتیاز نهایی (کمتر بهتر): تأخیر درخواست واقعی + زمان دانلود ۲۵۶ KB (یا ۳ ث اگر تمام نشد) − امتیاز سابقه. */
    fun score(delayMs: Int, bytes: Long, dlMs: Int, bonus: Int): Double {
        val dl = if (bytes >= RaceJudge.BW_BYTES && dlMs > 0) dlMs.toDouble() else 3000.0 + (if (bytes > 0) 0 else 1000)
        return delayMs + dl - bonus
    }
}

/** پرچم کشور (بدون وابستگی به MainActivity تا آزمون واحد کلاس رابط را بار نکند). */
object MainFlags {
    fun flag(cc: String?): String {
        if (cc == null || cc.length != 2 || !cc.all { it in 'A'..'Z' }) return "🌐"
        return String(Character.toChars(0x1F1E6 + (cc[0] - 'A'))) + String(Character.toChars(0x1F1E6 + (cc[1] - 'A')))
    }
}
