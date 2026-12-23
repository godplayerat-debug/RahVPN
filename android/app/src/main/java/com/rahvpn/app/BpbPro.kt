package com.rahvpn.app

import java.net.URLEncoder
import java.util.Random

/**
 * 0.12.2 «Shared decisions — pro features» (docs/HANDOFF-pro-panels-0.12.2.md، درخواست مالک ۲۰۲۶-۱۲-۲۳): هر سه زیر «گزینه‌های حرفه‌ای» → «پنل‌ها».
 * ۱) [BpbChoice] انتخاب دستی کانفیگ BPB، آخرین نتیجهٔ آزمون هر کانفیگ، تغییر نام، حذف.
 * ۲) [BpbBuilder] «ساخت کانفیگ» با هر تنظیمی (vless/trojan، پورت، TLS، SNI، Host، مسیر ws، early data، اثر انگشت، ALPN، IP تمیز، فرگمنت).
 * ۳) [BpbPanelApi] «تنظیمات پنل BPB» با API خود پنل (ورود، خواندن، ذخیره، پیش‌فرض، رمز، Warp) و [BpbFields] فهرست کامل تنظیمات.
 * منطق محض (بدون شبکه و دیسک) — آزمون BpbProTest؛ شبکهٔ واقعی فقط NetHttp.
 */
object BpbChoice {
    /** prefs: ServerKey کانفیگ انتخاب‌شده ("" = «خودکار») و نتیجه‌ها (هر خط ServerKey\tok|fail\tms\tunix\tdetail). */
    const val CHOSEN_KEY = "bpb.chosen"; const val RESULTS_KEY = "bpb.results"
    const val AUTO = "خودکار (بهترین کانفیگ)"; const val UNTESTED = "آزمون نشده"
    const val CHOSEN_FAILED = "کانفیگ انتخاب‌شده جواب نداد"
    const val RESULTS_CAP = 300

    /** همان BpbPanel.ServerKey ویندوز: لینک بدون #نام و بدون path=، پارامترها مرتب، sni= کوچک. BPB در هر دریافت فقط path را عوض می‌کند. */
    fun serverKey(raw: String?): String {
        var s = (raw ?: "").trim(); val h = s.indexOf('#'); if (h >= 0) s = s.substring(0, h)
        val q = s.indexOf('?'); if (q < 0) return s
        val ps = s.substring(q + 1).split('&').filter { it != "" && !it.startsWith("path=", true) }
            .map { if (it.startsWith("sni=", true)) it.lowercase() else it }.sorted()
        return s.substring(0, q) + "?" + ps.joinToString("&")
    }

    class Res(val key: String, val ok: Boolean, val ms: Int, val unix: Long, val detail: String) {
        fun line() = "$key\t${if (ok) "ok" else "fail"}\t$ms\t$unix\t${clean(detail)}"
    }
    fun clean(s: String?) = (s ?: "").replace('\t', ' ').replace('\r', ' ').replace('\n', ' ').trim().take(160)
    fun results(stored: String?): Map<String, Res> {
        val d = LinkedHashMap<String, Res>()
        for (l in (stored ?: "").split('\n')) {
            val p = l.split('\t'); if (p.size != 5 || p[0].isEmpty() || (p[1] != "ok" && p[1] != "fail")) continue
            val ms = p[2].toIntOrNull() ?: continue; val t = p[3].toLongOrNull() ?: continue
            d[p[0]] = Res(p[0], p[1] == "ok", ms, t, p[4])
        }
        return d
    }
    /** نتیجه‌های تازه جای قبلی‌های همان کلید؛ تازه‌ترها اول، حداکثر RESULTS_CAP خط. */
    fun record(stored: String?, add: List<Res>): String {
        val old = results(stored); val keys = add.map { it.key }.toHashSet()
        return (add.distinctBy { it.key } + old.values.filter { it.key !in keys }).take(RESULTS_CAP).joinToString("\n") { it.line() }
    }

    /** کانفیگ انتخاب‌شده (از فهرست BPB) یا null = «خودکار» (کلید خالی، یا کلیدی که دیگر در فهرست نیست). */
    fun chosen(stored: String?, chosenKey: String?): FreeConfig.Link? {
        val k = chosenKey?.trim().orEmpty(); if (k.isEmpty()) return null
        return BpbConfigs.links(stored).firstOrNull { serverKey(it.raw) == k }
    }

    fun esc(s: String): String = URLEncoder.encode(s, "UTF-8").replace("+", "%20").replace("*", "%2A").replace("%7E", "~")
    /** نام نمایشی: #نام لینک (vmess: ps) یا «proto host:port». */
    fun nameOf(l: FreeConfig.Link): String = l.name.trim().ifEmpty { "${l.proto} ${l.host}:${l.port}" }
    private fun mapLines(stored: String?, f: (String) -> String?): String =
        (stored ?: "").split('\n').map { it.trim() }.filter { it.isNotEmpty() }.mapNotNull { f(it) }.joinToString("\n")
    /** تغییر نام = بازنویسی #نام همان لینک (کلید عوض نمی‌شود). */
    fun rename(stored: String?, key: String, name: String): String = mapLines(stored) { line ->
        if (FreeConfig.parse(line) != null && serverKey(line) == key) { val h = line.indexOf('#'); (if (h >= 0) line.substring(0, h) else line) + "#" + esc(name.trim()) } else line }
    /** حذف = برداشتن خط(های) همان کلید. */
    fun delete(stored: String?, key: String): String = mapLines(stored) { line -> if (FreeConfig.parse(line) != null && serverKey(line) == key) null else line }

    /** «✓ {loc} {ms} ms ({hh:mm})» / «✗ {detail}» / «آزمون نشده». [hhmm] = ساعت محلی از unix. */
    fun last(r: Res?, hhmm: (Long) -> String): String = when {
        r == null -> UNTESTED
        r.ok -> "✓ ${r.detail} ${r.ms} ms (${hhmm(r.unix)})"
        else -> "✗ ${r.detail}"
    }
    /** متن ردیف: «{name} • {proto} {address}:{port} • {last}». */
    fun row(l: FreeConfig.Link, r: Res?, hhmm: (Long) -> String) = "${nameOf(l)} • ${l.proto} ${l.host}:${l.port} • ${last(r, hhmm)}"
}

/** 0.12.2: «ساخت کانفیگ» — لینک vless / trojan با ws به سبک BPB (FreeConfig همان را می‌خواند؛ fragment= فقط در فهرست BPB). */
object BpbBuilder {
    val TLS_PORTS = listOf(443, 8443, 2053, 2083, 2087, 2096)
    val PLAIN_PORTS = listOf(80, 8080, 8880, 2052, 2082, 2086, 2095)
    val FINGERPRINTS = listOf("chrome", "firefox", "safari", "ios", "android", "edge", "360", "qq", "random", "randomized", "none")
    val ALPNS = listOf("http/1.1", "h2,http/1.1", "none")
    const val EARLY_DATA = 2560
    fun tlsFor(port: Int) = port !in PLAIN_PORTS

    class Spec(
        val proto: String = "vless", val cred: String = "", val address: String = "", val port: Int = 443, val tls: Boolean = true,
        val sni: String = "", val host: String = "", val path: String = "", val earlyData: Int = EARLY_DATA, val fp: String = "chrome",
        val alpn: String = "http/1.1", val insecure: Boolean = false, val fragment: Boolean = false, val fragPackets: String = "tlshello",
        val fragLength: String = "100-200", val fragInterval: String = "1-1", val name: String = "")

    /** مسیر ws پیش‌فرض: «/vl/…» یا «/tr/…» با ۱۶ نویسهٔ تصادفی (BPB فقط بخش اول را مسیریابی می‌کند). */
    fun randomPath(proto: String, r: Random) = (if (proto == "trojan") "/tr/" else "/vl/") + BpbPanel.rand(r, BpbPanel.ALNUM, 16)

    /** UUID / رمز trojan: تنظیمات پنل (ورود) → پنل ذخیره‌شده (uuid / trpass) → یک کانفیگ ذخیره‌شدهٔ همان پروتکل؛ هیچ → "". */
    fun credFor(proto: String, settings: Map<String, Any?>?, panel: BpbPanel.Panel?, stored: String?): String {
        val k = if (proto == "trojan") "trPass" else "vlUUID"
        (settings?.get(k) as? String)?.takeIf { it.isNotEmpty() }?.let { return it }
        (if (proto == "trojan") panel?.trPass else panel?.uuid)?.takeIf { it.isNotEmpty() }?.let { return it }
        for (line in (stored ?: "").split('\n')) {
            val s = line.trim(); if (!s.startsWith("$proto://", true)) continue
            val at = s.indexOf('@'); if (at <= proto.length + 3) continue
            val c = try { java.net.URLDecoder.decode(s.substring(proto.length + 3, at).replace("+", "%2B"), "UTF-8") } catch (_: Exception) { continue }
            if (c.isNotEmpty()) return c
        }
        return ""
    }

    private val HOST_RE = Regex("^[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?(\\.[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?)*$")
    private val UUID_RE = Regex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$")
    fun hostOk(h: String) = h.length in 1..253 && (HOST_RE.matches(h) || ipv6(h) != null)
    private fun ipv6(h: String): String? { val s = h.trim('[', ']'); return if (s.contains(':') && s.all { it.isLetterOrDigit() || it == ':' || it == '.' }) s else null }
    private fun range(v: String) = Regex("^[0-9]{1,5}(-[0-9]{1,5})?$").matches(v) && v.split('-').let { p -> p.size == 1 || p[0].toInt() <= p[1].toInt() }

    class Out(val link: String?, val why: String?)
    /** لینک یا دلیل نادرستی (E151 «ساخت کانفیگ ناموفق (مقدار نادرست)»). */
    fun build(s: Spec): Out {
        fun bad(w: String) = Out(null, w)
        if (s.proto != "vless" && s.proto != "trojan") return bad("پروتکل باید vless یا trojan باشد")
        if (s.cred.isEmpty()) return bad(if (s.proto == "trojan") "رمز Trojan پنل پیدا نشد (اول «ورود به پنل» یا «دریافت از پنل»)" else "UUID پنل پیدا نشد (اول «ورود به پنل» یا «دریافت از پنل»)")
        if (s.proto == "vless" && !UUID_RE.matches(s.cred)) return bad("UUID نادرست است")
        val addr = s.address.trim(); if (!hostOk(addr)) return bad("نشانی (IP تمیز یا دامنه) نادرست است")
        if (s.port !in 1..65535) return bad("پورت باید ۱ تا ۶۵۵۳۵ باشد")
        val host = s.host.trim(); if (!hostOk(host)) return bad("Host نادرست است")
        val sni = s.sni.trim().ifEmpty { host }; if (s.tls && !hostOk(sni)) return bad("SNI نادرست است")
        var path = s.path.trim(); if (!path.startsWith("/") || path.any { it <= ' ' }) return bad("مسیر ws باید با / شروع شود و فاصله نداشته باشد")
        if (s.earlyData < 0 || s.earlyData > 65535) return bad("Early data باید ۰ تا ۶۵۵۳۵ باشد")
        if (s.earlyData > 0 && !path.contains("?ed=")) path += "?ed=${s.earlyData}"
        if (s.fp !in FINGERPRINTS) return bad("اثر انگشت نادرست است")
        if (s.alpn !in ALPNS) return bad("ALPN نادرست است")
        if (s.fragment && (s.fragPackets !in FreeConfig.FRAG_PACKETS || !range(s.fragLength) || !range(s.fragInterval))) return bad("فرگمنت نادرست است (بسته‌ها، طول و فاصله مثل 100-200)")
        val e = BpbChoice::esc
        val a = ipv6(addr)?.let { "[$it]" } ?: addr
        val head = if (s.proto == "vless") "vless://${s.cred}@$a:${s.port}?encryption=none&" else "trojan://${e(s.cred)}@$a:${s.port}?"
        val q = StringBuilder("type=ws&host=${e(host)}&path=${e(path)}&security=${if (s.tls) "tls" else "none"}")
        if (s.tls) {
            q.append("&sni=${e(sni)}")
            if (s.fp != "none") q.append("&fp=${e(s.fp)}")
            if (s.alpn != "none") q.append("&alpn=${e(s.alpn)}")
            if (s.insecure) q.append("&allowInsecure=1")
        }
        if (s.fragment) q.append("&fragment=${e("${s.fragPackets},${s.fragLength},${s.fragInterval}")}")
        val name = s.name.trim().ifEmpty { "RahVPN ${s.proto} $addr:${s.port}" }
        val link = "$head$q#${e(name)}"
        return if (FreeConfig.parse(link, true) == null) bad("Xray این کانفیگ را نمی‌پذیرد") else Out(link, null)
    }
}

/**
 * 0.12.2: «تنظیمات پنل BPB» — API خود پنل (base = https://host/securePath). ورود با ایمیل حساب + رمز پنل → کوکی jwtToken؛ هر پاسخ
 * {success,status,message,body}. خطاها: E149 ورود، E150 ذخیره (Android؛ ویندوز E146 / E147).
 */
object BpbPanelApi {
    const val LOGIN_FAILED = "E149"; const val SAVE_FAILED = "E150"; const val BUILD_FAILED = "E151"
    /** کلیدهای مشتق که صفحهٔ وب BPB نمی‌فرستد (Worker دوباره می‌سازد). */
    val DERIVED = listOf("remoteDnsHost", "upstreamParams", "chainProxyParams", "panelVersion")
    /** تغییر این کلیدها باعث می‌شود Worker خودش را دوباره روی کلادفلر بسازد. */
    val REDEPLOY = listOf("vlUUID", "trPass", "securePath", "proxyIpMode", "proxyIPs", "prefixes", "fallback", "dohUrl")

    class Resp(val code: Int, val body: String?, val cookies: List<String> = emptyList())
    interface Web {
        /** code ‎-1 = شبکه ناموفق. [cookie] = «jwtToken=…»؛ [json] = بدنهٔ JSON. */
        fun call(method: String, url: String, cookie: String?, json: String?): Resp
    }
    class Out<T>(val value: T?, val code: String?, val detail: String?) {
        val ok get() = code == null
        override fun toString() = if (ok) "OK" else "[$code] ${Err.title(code)} — $detail"
    }

    fun base(p: BpbPanel.Panel) = "https://${p.host}/${p.path}"
    /** کوکی jwtToken از Set-Cookie‌ها (خالی / منقضی = null). */
    fun jwt(cookies: List<String>): String? {
        for (c in cookies) for (part in c.split(';')) { val t = part.trim(); if (t.startsWith("jwtToken=")) { val v = t.substring(9); if (v.isNotEmpty()) return v } }
        return null
    }
    private fun msg(body: String?): String = ((MiniJson.parse(body) as? Map<*, *>)?.get("message") as? String)?.trim().orEmpty()
    private fun netOrHttp(r: Resp) = if (r.code < 0) "پنل در دسترس نبود" else ("HTTP ${r.code}" + msg(r.body).let { if (it.isEmpty()) "" else ": $it" })

    fun login(w: Web, base: String, email: String, password: String): Out<String> {
        val r = w.call("POST", "$base/login/authenticate", null, "{\"username\":${FreeConfig.j(BpbPanel.normEmail(email))},\"password\":${FreeConfig.j(password)}}")
        if (r.code == 401) return Out(null, LOGIN_FAILED, "نام کاربری (ایمیل) یا رمز پنل درست نیست")
        val j = jwt(r.cookies)
        if (r.code !in 200..299 || j == null) return Out(null, LOGIN_FAILED, if (r.code in 200..299) "پنل کوکی ورود نداد" else netOrHttp(r))
        return Out(j, null, null)
    }

    /** GET panel/settings → proxySettings (همهٔ کلیدها به همان ترتیب). 401 = نشست تمام شد (code "401"). */
    fun read(w: Web, base: String, jwt: String): Out<LinkedHashMap<String, Any?>> {
        val r = w.call("GET", "$base/panel/settings", "jwtToken=$jwt", null)
        if (r.code == 401) return Out(null, "401", "نشست پنل تمام شد")
        val ps = ((MiniJson.parse(r.body) as? Map<*, *>)?.get("body") as? Map<*, *>)?.get("proxySettings") as? Map<*, *>
        if (r.code !in 200..299 || ps == null) return Out(null, LOGIN_FAILED, if (r.code in 200..299) "پاسخ تنظیمات پنل خوانا نبود" else netOrHttp(r))
        val m = LinkedHashMap<String, Any?>(); ps.forEach { (k, v) -> if (k is String) m[k] = v }
        return Out(m, null, null)
    }

    /** بدنهٔ PUT: همان proxySettings بدون کلیدهای مشتق (کلیدهای ناشناخته همان‌طور برمی‌گردند). */
    fun saveBody(settings: Map<String, Any?>) = Json.write(settings.filterKeys { it !in DERIVED })
    /** 400 «Validation Error» → «field: پیام‌ها» هر خط. */
    fun validation(body: String?): String {
        val b = (MiniJson.parse(body) as? Map<*, *>)?.get("body") as? List<*> ?: return msg(body)
        return b.mapNotNull { e -> (e as? Map<*, *>)?.let { m -> val f = m["field"]?.toString() ?: "?"
            val ms = (m["message"] as? List<*>)?.joinToString("، ") { it.toString() } ?: m["message"]?.toString().orEmpty(); "${BpbFields.errLabel(f)}: $ms" } }.joinToString("\n")
    }
    fun save(w: Web, base: String, jwt: String, settings: Map<String, Any?>): Out<Unit> {
        val r = w.call("PUT", "$base/panel/update-settings", "jwtToken=$jwt", saveBody(settings))
        if (r.code == 401) return Out(null, "401", "نشست پنل تمام شد")
        if (r.code == 400) return Out(null, SAVE_FAILED, validation(r.body).ifEmpty { "مقدار نادرست" })
        if (r.code !in 200..299) return Out(null, SAVE_FAILED, netOrHttp(r))
        return Out(Unit, null, null)
    }
    /** POST بدون بدنه (reset-settings / update-warp). */
    fun post(w: Web, base: String, jwt: String, what: String): Out<Unit> {
        val r = w.call("POST", "$base/panel/$what", "jwtToken=$jwt", null)
        if (r.code == 401) return Out(null, "401", "نشست پنل تمام شد")
        if (r.code !in 200..299) return Out(null, SAVE_FAILED, netOrHttp(r))
        return Out(Unit, null, null)
    }
    /** قاعدهٔ صفحهٔ BPB: دست‌کم ۸ نویسه، حرف بزرگ + کوچک + رقم، نه همان رمز قبلی. null = درست. */
    fun passwordWhy(new: String, old: String?): String? = when {
        new.length < 8 -> "رمز دست‌کم ۸ نویسه"
        !new.any { it in 'A'..'Z' } || !new.any { it in 'a'..'z' } || !new.any { it in '0'..'9' } -> "رمز باید حرف بزرگ، حرف کوچک و رقم داشته باشد"
        new.any { it <= ' ' } -> "رمز فاصله نداشته باشد"
        new == old -> "رمز تازه با رمز فعلی یکی است"
        else -> null
    }
    fun password(w: Web, base: String, jwt: String, email: String, new: String, old: String?): Out<Unit> {
        passwordWhy(new, old)?.let { return Out(null, SAVE_FAILED, it) }
        val r = w.call("POST", "$base/panel/reset-password", "jwtToken=$jwt", "{\"username\":${FreeConfig.j(BpbPanel.normEmail(email))},\"password\":${FreeConfig.j(new)}}")
        if (r.code == 401) return Out(null, "401", "نشست پنل تمام شد")
        if (r.code !in 200..299) return Out(null, SAVE_FAILED, netOrHttp(r))
        return Out(Unit, null, null)
    }

    /** کار با نشست: یک بار ورود اگر کوکی نیست، و یک بار ورود دوباره اگر 401 آمد. [jwt] = کوکی قبلی (به‌روز می‌شود). */
    class Session(private val w: Web, val base: String, private val email: String, private var pass: String) {
        var jwt: String? = null
        fun <T> run(op: (String) -> Out<T>): Out<T> {
            for (k in 0..1) {
                val j = jwt ?: login(w, base, email, pass).let { l -> if (!l.ok) return Out(null, l.code, l.detail); l.value!! }
                jwt = j
                val r = op(j)
                if (r.code != "401") return r
                jwt = null
            }
            return Out(null, LOGIN_FAILED, "نشست پنل دوباره تمام شد")
        }
        fun newPassword(p: String) { pass = p; jwt = null }
    }

    /** بعد از ذخیره: پنل ذخیره‌شده با مسیر / UUID / رمز Trojan تازه (نشانی پنل و اشتراک با securePath تازه). */
    fun updatedPanel(p: BpbPanel.Panel, s: Map<String, Any?>): BpbPanel.Panel {
        val path = (s["securePath"] as? String)?.trim()?.takeIf { it.isNotEmpty() } ?: p.path
        return p.copy(path = path, uuid = (s["vlUUID"] as? String) ?: p.uuid, trPass = (s["trPass"] as? String) ?: p.trPass)
    }
}

/** JSON نویس کوچک برای بدنهٔ PUT (عدد صحیح بدون «.0»؛ BPB عددها را اعتبارسنجی می‌کند). */
object Json {
    fun write(v: Any?): String = when (v) {
        null -> "null"
        is String -> FreeConfig.j(v)
        is Boolean -> v.toString()
        is Double -> if (v == Math.floor(v) && !v.isInfinite() && Math.abs(v) < 1e15) v.toLong().toString() else v.toString()
        is Float -> write(v.toDouble())
        is Number -> v.toString()
        is Map<*, *> -> v.entries.joinToString(",", "{", "}") { (k, x) -> FreeConfig.j(k.toString()) + ":" + write(x) }
        is List<*> -> v.joinToString(",", "[", "]") { write(it) }
        is Array<*> -> write(v.toList())
        else -> FreeConfig.j(v.toString())
    }
}

/** 0.12.2: همهٔ تنظیمات پنل BPB v5.1.1 (همان فهرست Shared decisions) با برچسب فارسی و نوع، برای فرم «تنظیمات پنل BPB». */
object BpbFields {
    enum class T { TEXT, BOOL, INT, LINES, INTS, CHOICE, NOISES }
    class F(val key: String, val label: String, val type: T, val section: String, val options: List<String> = emptyList())
    private fun f(k: String, l: String, t: T, s: String, o: List<String> = emptyList()) = F(k, l, t, s, o)
    const val GENERAL = "عمومی"; const val PROXY_IP = "Proxy IP"; const val ECH = "ECH"; const val CDN = "CDN اختصاصی"; const val FRAG = "فرگمنت"
    const val SUBS = "اشتراک‌ها"; const val WARP = "WARP"; const val ROUTING = "مسیریابی"
    val ALL: List<F> = listOf(
        f("remoteDNS", "DNS راه دور", T.TEXT, GENERAL), f("localDNS", "DNS محلی", T.TEXT, GENERAL), f("antiSanctionDNS", "DNS ضد تحریم", T.TEXT, GENERAL),
        f("fakeDNS", "Fake DNS", T.BOOL, GENERAL), f("enableIPv6", "IPv6", T.BOOL, GENERAL), f("allowLANConnection", "اتصال از شبکهٔ محلی", T.BOOL, GENERAL),
        f("logLevel", "سطح لاگ", T.CHOICE, GENERAL, listOf("none", "warning", "error", "info", "debug")), f("customDomain", "دامنهٔ اختصاصی", T.TEXT, GENERAL),
        f("dohUrl", "DoH زیرین", T.TEXT, GENERAL), f("securePath", "مسیر پنل و اشتراک", T.TEXT, GENERAL), f("fallback", "دامنهٔ جایگزین (fallback)", T.TEXT, GENERAL),
        f("protocols", "پروتکل‌ها", T.CHOICE, GENERAL, listOf("vless,trojan", "vless", "trojan")), f("vlUUID", "UUID پروتکل VLESS", T.TEXT, GENERAL),
        f("trPass", "رمز Trojan", T.TEXT, GENERAL), f("upstreamProxy", "پراکسی TCP بالادستی", T.TEXT, GENERAL), f("chainProxy", "پراکسی زنجیره‌ای", T.TEXT, GENERAL),
        f("cleanIPs", "IP / دامنهٔ تمیز", T.LINES, GENERAL), f("fingerprint", "اثر انگشت TLS", T.CHOICE, GENERAL, BpbBuilder.FINGERPRINTS.filter { it != "none" }),
        f("bestPingInterval", "فاصلهٔ Best Ping (ثانیه)", T.INT, GENERAL), f("enableTFO", "TCP Fast Open", T.BOOL, GENERAL), f("ports", "پورت‌ها", T.INTS, GENERAL),
        f("proxyIpMode", "روش", T.CHOICE, PROXY_IP, listOf("proxyip", "prefix")), f("proxyIPs", "Proxy IP / دامنه", T.LINES, PROXY_IP), f("prefixes", "پیشوندهای NAT64", T.LINES, PROXY_IP),
        f("enableECH", "ECH", T.BOOL, ECH), f("echServerName", "نام سرور ECH", T.TEXT, ECH),
        f("customCdnAddrs", "نشانی‌ها", T.LINES, CDN), f("customCdnHost", "Host", T.TEXT, CDN), f("customCdnSni", "SNI", T.TEXT, CDN),
        f("fragmentMode", "حالت", T.CHOICE, FRAG, listOf("custom", "low", "medium", "high", "severe")), f("fragmentPackets", "بسته‌ها", T.CHOICE, FRAG, FreeConfig.FRAG_PACKETS),
        f("fragmentLengthMin", "طول (کمینه)", T.INT, FRAG), f("fragmentLengthMax", "طول (بیشینه)", T.INT, FRAG), f("fragmentDelayMin", "تأخیر (کمینه)", T.INT, FRAG),
        f("fragmentDelayMax", "تأخیر (بیشینه)", T.INT, FRAG), f("fragmentMaxSplitMin", "بیشینهٔ تکه (کمینه)", T.INT, FRAG), f("fragmentMaxSplitMax", "بیشینهٔ تکه (بیشینه)", T.INT, FRAG),
        f("customSubs", "اشتراک‌های خام بیرونی", T.LINES, SUBS), f("customConfigs", "کانفیگ‌های تکی", T.LINES, SUBS), f("remoteSettings", "نشانی تنظیمات راه دور", T.TEXT, SUBS),
        f("warpRemoteDNS", "DNS راه دور WARP", T.TEXT, WARP), f("warpEndpoints", "Endpointها", T.LINES, WARP), f("warpBestPingInterval", "فاصلهٔ Best Ping WARP", T.INT, WARP),
        f("warpReservedBytes", "Reserved Bytes", T.BOOL, WARP), f("xrayUdpNoises", "نویزهای UDP در Xray", T.NOISES, WARP),
        f("knockerNoiseMode", "نویز MahsaNG — حالت", T.CHOICE, WARP, listOf("none", "quic", "random", "hex")),
        f("knockerNoiseCountMin", "نویز MahsaNG — تعداد (کمینه)", T.INT, WARP), f("knockerNoiseCountMax", "نویز MahsaNG — تعداد (بیشینه)", T.INT, WARP),
        f("knockerNoiseSizeMin", "نویز MahsaNG — اندازه (کمینه)", T.INT, WARP), f("knockerNoiseSizeMax", "نویز MahsaNG — اندازه (بیشینه)", T.INT, WARP),
        f("knockerNoiseDelayMin", "نویز MahsaNG — تأخیر (کمینه)", T.INT, WARP), f("knockerNoiseDelayMax", "نویز MahsaNG — تأخیر (بیشینه)", T.INT, WARP),
        f("amneziaNoiseCount", "نویز Amnezia — تعداد", T.INT, WARP), f("amneziaNoiseSizeMin", "نویز Amnezia — اندازه (کمینه)", T.INT, WARP), f("amneziaNoiseSizeMax", "نویز Amnezia — اندازه (بیشینه)", T.INT, WARP),
        f("bypassIran", "دور زدن ایران", T.BOOL, ROUTING), f("bypassChina", "دور زدن چین", T.BOOL, ROUTING), f("bypassRussia", "دور زدن روسیه", T.BOOL, ROUTING),
        f("bypassOpenAi", "دور زدن ChatGPT", T.BOOL, ROUTING), f("bypassGoogleAi", "دور زدن Google AI", T.BOOL, ROUTING), f("bypassMicrosoft", "دور زدن Microsoft", T.BOOL, ROUTING),
        f("bypassOracle", "دور زدن Oracle", T.BOOL, ROUTING), f("bypassDocker", "دور زدن Docker", T.BOOL, ROUTING), f("bypassAdobe", "دور زدن Adobe", T.BOOL, ROUTING),
        f("bypassEpicGames", "دور زدن Epic Games", T.BOOL, ROUTING), f("bypassIntel", "دور زدن Intel", T.BOOL, ROUTING), f("bypassAmd", "دور زدن AMD", T.BOOL, ROUTING),
        f("bypassNvidia", "دور زدن Nvidia", T.BOOL, ROUTING), f("bypassAsus", "دور زدن Asus", T.BOOL, ROUTING), f("bypassHp", "دور زدن HP", T.BOOL, ROUTING),
        f("bypassLenovo", "دور زدن Lenovo", T.BOOL, ROUTING), f("blockAds", "مسدود: تبلیغات", T.BOOL, ROUTING), f("blockPorn", "مسدود: محتوای بزرگسال", T.BOOL, ROUTING),
        f("blockUDP443", "مسدود: QUIC", T.BOOL, ROUTING), f("blockMalware", "مسدود: بدافزار", T.BOOL, ROUTING), f("blockPhishing", "مسدود: فیشینگ", T.BOOL, ROUTING),
        f("blockCryptominers", "مسدود: استخراج رمزارز", T.BOOL, ROUTING), f("customBypassRules", "IP / دامنهٔ مستقیم", T.LINES, ROUTING),
        f("customBlockRules", "IP / دامنهٔ مسدود", T.LINES, ROUTING), f("customBypassSanctionRules", "دامنه‌های ضد تحریم", T.LINES, ROUTING))
    val SECTIONS = listOf(GENERAL, PROXY_IP, ECH, CDN, FRAG, SUBS, WARP, ROUTING)
    fun of(key: String) = ALL.firstOrNull { it.key == key }
    fun label(key: String) = of(key)?.label ?: key
    /** نام‌های فیلد در پاسخ 400 «Validation Error» پنل BPB v5.1.1 (برچسب انگلیسی صفحهٔ پنل، نه کلید) → برچسب فارسی. */
    val ERR_LABELS = mapOf(
        "Remote DNS" to "DNS راه دور", "Local DNS" to "DNS محلی", "Anti Sanction DNS" to "DNS ضد تحریم", "Warp Remote DNS" to "DNS راه دور WARP",
        "Clean IPs - Domains" to "IP / دامنهٔ تمیز", "Proxy IPs - Domains" to "Proxy IP / دامنه", "NAT64 Prefixes" to "پیشوندهای NAT64",
        "Warp Endpoints" to "Endpointها", "Ports" to "پورت‌ها", "Custom Domain" to "دامنهٔ اختصاصی", "Fallback Domain" to "دامنهٔ جایگزین (fallback)",
        "Underlying DoH URL" to "DoH زیرین", "Panel - Subscriptions Path" to "مسیر پنل و اشتراک", "Upstream Proxy" to "پراکسی TCP بالادستی",
        "Chain Proxy" to "پراکسی زنجیره‌ای", "Custom CDN" to "CDN اختصاصی", "Custom CDN Addresses" to "CDN اختصاصی — نشانی‌ها",
        "ECH Server Name" to "نام سرور ECH", "External Raw subscriptions" to "اشتراک‌های خام بیرونی", "Remote Settings URL" to "نشانی تنظیمات راه دور",
        "Routing Custom Rules" to "قوانین مسیریابی سفارشی", "Routing Sanction Rules" to "دامنه‌های ضد تحریم", "MahsaNG Noise" to "نویز MahsaNG",
        "Xray Noise Packet" to "نویزهای UDP در Xray — بسته", "Xray Noise Delay" to "نویزهای UDP در Xray — تأخیر")
    /** «برچسب فارسی (نام BPB)»؛ نام ناشناخته فقط یک بار (نه «Ports (Ports)»). */
    fun errLabel(field: String) = (of(field)?.label ?: ERR_LABELS[field])?.let { "$it ($field)" } ?: field

    /** مقدار تنظیم → متن خانهٔ فرم. */
    fun text(f: F, v: Any?): String = when (f.type) {
        T.BOOL -> if (v == true) "1" else "0"
        T.INT -> (v as? Number)?.let { Json.write(it.toDouble()) } ?: v?.toString().orEmpty()
        T.LINES, T.INTS -> when (v) { is List<*> -> v.joinToString("\n") { x -> if (x is Double) Json.write(x) else x.toString() }; null -> ""; else -> v.toString() }
        T.NOISES -> (v as? List<*>)?.joinToString("\n") { n -> (n as? Map<*, *>)?.let { m -> listOf("type", "packet", "delay", "count").joinToString(" ") { k -> m[k]?.let { x -> if (x is Double) Json.write(x) else x.toString() } ?: "" } } ?: "" } ?: ""
        else -> v?.toString().orEmpty()
    }

    /** متن خانهٔ فرم → مقدار، یا خطا (نوع نادرست). [old] = مقدار خوانده‌شده (رشته در برابر فهرست همان‌طور می‌ماند). */
    fun value(f: F, text: String, old: Any?): Pair<Any?, String?> {
        val t = text.trim()
        fun lines() = text.split('\n', ',').map { it.trim() }.filter { it.isNotEmpty() }
        return when (f.type) {
            T.BOOL -> (t == "1" || t.equals("true", true)) to null
            T.INT -> t.toLongOrNull()?.let { it.toDouble() to null } ?: (null to "${f.label}: عدد صحیح لازم است")
            T.CHOICE -> if (f.options.isEmpty() || t in f.options) t to null else (null to "${f.label}: یکی از ${f.options.joinToString(" | ")}")
            T.LINES -> if (old is String) t to null else lines() to null
            T.INTS -> { val l = lines(); val n = l.map { it.toIntOrNull() }
                if (n.any { it == null || it !in 1..65535 }) null to "${f.label}: فقط شمارهٔ پورت (۱ تا ۶۵۵۳۵)" else n.map { it!!.toDouble() } to null }
            T.NOISES -> { val out = ArrayList<Map<String, Any?>>()
                for (line in text.split('\n').map { it.trim() }.filter { it.isNotEmpty() }) {
                    val p = line.split(Regex("\\s+"))
                    if (p.size != 4 || p[0] !in listOf("rand", "base64", "hex", "array", "str") || p[3].toIntOrNull() == null) return null to "${f.label}: هر خط «type packet delay count» (type: rand|base64|hex|array|str)"
                    out.add(linkedMapOf("type" to p[0], "packet" to p[1], "delay" to p[2], "count" to p[3].toInt().toDouble()))
                }
                out to null }
            else -> t to null
        }
    }

    /** فرم → تنظیمات تازه: همهٔ کلیدهای خوانده‌شده (ناشناخته‌ها دست‌نخورده) + مقادیر فرم. خطاها (هر خط یکی). */
    fun apply(read: Map<String, Any?>, form: Map<String, String>): Pair<LinkedHashMap<String, Any?>, List<String>> {
        val out = LinkedHashMap(read); val errs = ArrayList<String>()
        for ((k, text) in form) { val f = of(k) ?: continue; val (v, e) = value(f, text, read[k]); if (e != null) errs.add(e) else out[k] = v }
        return out to errs
    }
    /** کلیدهایی که با ذخیره عوض می‌شوند و Worker را دوباره می‌سازند. */
    fun redeploys(read: Map<String, Any?>, next: Map<String, Any?>) = BpbPanelApi.REDEPLOY.filter { Json.write(read[it]) != Json.write(next[it]) }
}
