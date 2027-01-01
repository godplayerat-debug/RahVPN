package com.rahvpn.app

import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Locale

/**
 * 0.13.0-fenix: «VPN فایرفاکس» — همان VPN رایگان داخل فایرفاکس (IP Protection؛ Fenix روی اندروید). منبع:
 * mozilla-firefox/firefox toolkit/components/ipprotection (MPL-2.0). مسیر: ورود به حساب موزیلا (Guardian، vpn.mozilla.org)
 * → «بلیت پروکسی» (GET /api/v1/fpn/token، JWT کوتاه‌عمر) → پروکسی HTTPS CONNECT روی سرورهای Fastly (*.fastly-masque.net:2499)
 * با Proxy-Authorization: Bearer. xray همان بلیت را روی SOCKS محلی (PORT) می‌گذارد و موتور مثل بقیهٔ روش‌ها به آن وصل می‌شود.
 * ترجمهٔ مستقیم FenixPlan.cs ویندوز؛ منطق خالص است (بدون شبکه، دیسک و API اندروید) تا FenixPlanTest روی JVM اجرا شود.
 * JSON با MiniJson (UpdatePlan.kt) خوانده می‌شود؛ org.json در تست واحد نیست و java.util.Base64 روی API<26 نیست، پس base64url دستی است.
 */
object FenixPlan {
    const val PORT = 10884
    // vpn.mozilla.com NXDOMAIN است؛ Guardian (Mozilla VPN client, Firefox IP Protection) روی vpn.mozilla.org است
    const val GUARDIAN = "https://vpn.mozilla.org"
    const val SERVER_LIST = "https://firefox.settings.services.mozilla.com/v1/buckets/main/collections/vpn-serverlist/records"
    const val COUNTRY_KEY = "fenix.country"

    /** هشدار پیش از ثبت‌نام/ورود (درخواست مالک). */
    const val SIGN_IN_WARNING =
        "پیش از ثبت‌نام یا ورود به حساب موزیلا، یک VPN با خروجی غیرایرانی روشن کنید.\n" +
        "موزیلا این سرویس را در ایران ارائه نمی‌دهد؛ ثبت‌نام یا ورود با IP ایران رد می‌شود.\n" +
        "بعد از ورود، آن VPN را خاموش کنید و «اتصال» را بزنید."

    // کدهای خطا
    const val LOGIN_NEEDED = "E180"
    const val NOT_ENTITLED = "E181"
    const val QUOTA = "E182"
    const val REGION = "E183"
    const val SERVER_ERR = "E184"
    const val NO_SERVER = "E185"
    /** E186: CDN موزیلا (Fastly) درخواست برنامه را به‌عنوان ربات رد کرد (HTTP 406). */
    const val BROWSER_CHECK = "E186"

    /** وضعیت HTTP پاسخ بلیت → کد خطا (مثل GuardianClient.toError)؛ null = بلیت صادر شد. */
    fun statusError(status: Int): String? = when (status) {
        200 -> null
        401 -> LOGIN_NEEDED
        403 -> NOT_ENTITLED
        429 -> QUOTA
        451 -> REGION
        406 -> BROWSER_CHECK
        else -> SERVER_ERR
    }

    /** متن فارسی هر کد. */
    fun text(code: String): String = when (code) {
        LOGIN_NEEDED -> "ورود به حساب موزیلا لازم است (یا ورود منقضی شده)"
        NOT_ENTITLED -> "این حساب موزیلا هنوز اجازهٔ VPN فایرفاکس ندارد"
        QUOTA -> "سهمیهٔ ماهانهٔ VPN فایرفاکس تمام شده است"
        REGION -> "موزیلا VPN فایرفاکس را در این کشور ارائه نمی‌دهد (451)"
        NO_SERVER -> "فهرست سرورهای VPN فایرفاکس دریافت نشد"
        BROWSER_CHECK -> "CDN موزیلا درخواست برنامه را به‌عنوان ربات رد کرد (406)"
        else -> "سرور موزیلا جواب درست نداد"
    }

    class Server(val cc: String, val name: String, val host: String, val port: Int)

    @Suppress("UNCHECKED_CAST")
    private fun obj(o: Any?) = o as? Map<String, Any?>
    private fun arr(o: Any?, k: String) = obj(o)?.get(k) as? List<Any?> ?: emptyList()
    private fun s(o: Any?, k: String) = obj(o)?.get(k) as? String
    private fun b(o: Any?, k: String) = obj(o)?.get(k) == true
    private fun n(o: Any?, k: String) = obj(o)?.get(k) as? Double
    private fun root(json: String?) = MiniJson.parse(json?.trim())

    /**
     * فهرست Remote Settings «vpn-serverlist» → سرورهای قابل استفاده (قرنطینه‌شده و «locked» کنار؛ locked فقط برای اشتراک پولی است).
     */
    fun parseServers(json: String?): List<Server> {
        val l = ArrayList<Server>()
        for (c in arr(root(json), "data")) {
            if (b(c, "locked")) continue
            val cc = s(c, "code") ?: ""
            val name = s(c, "name") ?: cc
            // axis2: "CatchAll Anycast" (code US, p.m1 host) is not a US location (see FenixPlan.cs)
            if (name.contains("Anycast", ignoreCase = true)) continue
            for (city in arr(c, "cities")) for (sv in arr(city, "servers")) {
                if (b(sv, "quarantined")) continue
                val h = s(sv, "hostname")
                if (h.isNullOrEmpty() || !Regex("^[a-z0-9.-]+$").matches(h)) continue
                val port = (n(sv, "port") ?: 443.0).toInt()
                if (port < 1 || port > 65535) continue
                l.add(Server(cc.uppercase(Locale.ROOT), name, h, port))
            }
        }
        return l
    }

    // ───── انتخاب کشور: «پیشنهاد موزیلا» (سرور REC خود موزیلا) / «سریع‌ترین» (کمترین تأخیر) / کد کشور ─────
    const val MOZILLA_PICK = "mozilla"
    const val FASTEST_PICK = "fastest"

    /** مقدار ذخیره‌شدهٔ انتخاب کشور → شکل درستش (خالی/نامعتبر = پیشنهاد موزیلا). */
    fun normalizeCountry(v: String?): String {
        val x = (v ?: "").trim().lowercase(Locale.ROOT)
        if (x == FASTEST_PICK) return FASTEST_PICK
        if (x.length == 2 && x.all { it in 'a'..'z' }) return x.uppercase(Locale.ROOT)
        return MOZILLA_PICK
    }

    /** کشورهای فهرست موزیلا (هر کشور یک بار، به ترتیب خود فهرست). */
    fun countries(l: List<Server>?): List<Server> {
        val seen = HashSet<String>(); val r = ArrayList<Server>()
        for (sv in l ?: emptyList()) if (sv.cc.length == 2 && seen.add(sv.cc)) r.add(sv)
        return r
    }

    /** عنوان فارسی انتخاب کشور. */
    fun countryTitle(choice: String?, name: String? = null): String = when (val c = normalizeCountry(choice)) {
        MOZILLA_PICK -> "پیشنهاد موزیلا"
        FASTEST_PICK -> "سریع‌ترین"
        else -> (if (name.isNullOrEmpty()) c else name) + " (" + c + ")"
    }

    /**
     * سرور بر اساس انتخاب کشور؛ null = هیچ سروری نیست. پیشنهاد موزیلا = سرور REC موزیلا اگر باشد، وگرنه اولین سرور؛
     * سریع‌ترین = کمترین تأخیر (latency: میزبان → میلی‌ثانیه؛ بدون اندازه‌گیری = پیشنهاد موزیلا)؛ کد کشور = اولین سرور آن کشور.
     */
    fun pick(l: List<Server>?, choice: String?, latency: Map<String, Int>? = null): Server? {
        if (l.isNullOrEmpty()) return null
        val c = normalizeCountry(choice)
        if (c == FASTEST_PICK && !latency.isNullOrEmpty()) {
            var best: Server? = null; var bestMs = Int.MAX_VALUE
            for (sv in l) {
                val ms = latency[sv.host]
                if (ms != null && ms >= 0 && ms < bestMs) { best = sv; bestMs = ms }
            }
            if (best != null) return best
        }
        return (if (c.length == 2) l.firstOrNull { it.cc == c } else null)
            ?: l.firstOrNull { it.cc == "REC" } ?: l[0]
    }

    /** بلیت پروکسی (JWT) از پاسخ /api/v1/fpn/token؛ null = نامعتبر. */
    fun passToken(json: String?): String? {
        val t = s(root(json), "token")
        return if (t != null && t.split('.').size == 3 && Regex("^[A-Za-z0-9_\\-.]+$").matches(t)) t else null
    }

    /** زمان انقضای JWT (exp، ثانیهٔ یونیکس)؛ null = نامعلوم. */
    fun expiry(jwt: String?): Long? = try {
        val p = jwt!!.split('.')[1]
        val exp = n(root(String(b64UrlDecode(p), Charsets.UTF_8)), "exp")
        exp?.toLong()
    } catch (_: Exception) { null }

    /** بلیت باید از الان نو شود؟ (۵ دقیقه پیش از انقضا؛ exp/now ثانیهٔ یونیکس) */
    fun renewDue(exp: Long?, now: Long) = exp == null || exp - now < 5 * 60

    /** Wait before next renewal check: 60s normally, 15s after a failed renewal (Windows RenewWaitMs). */
    const val RENEW_CHECK_MS = 60_000L; const val RENEW_RETRY_MS = 15_000L
    fun renewWaitMs(lastFailed: Boolean) = if (lastFailed) RENEW_RETRY_MS else RENEW_CHECK_MS

    private fun j(v: String?): String {
        val sb = StringBuilder("\"")
        for (ch in v ?: "") when {
            ch == '"' || ch == '\\' -> sb.append('\\').append(ch)
            ch < ' ' -> sb.append("\\u").append(String.format(Locale.ROOT, "%04x", ch.code))
            else -> sb.append(ch)
        }
        return sb.append('"').toString()
    }

    /**
     * پیکربندی xray: SOCKS محلی → پروکسی HTTPS موزیلا با Bearer (CONNECT روی دامنهٔ سرور، نه IP).
     * DNS: اول DoH با IP لفظی (https+local؛ بعد از TUN، DNS سیستم ربوده شده)، بعد localhost (حل‌کنندهٔ سیستم)؛ هر دو فقط IPv4.
     * sockopt.domainStrategy=UseIPv4 تا نام سرور پروکسی هم IPv4 حل شود.
     */
    fun xrayConfig(sv: Server, pass: String, port: Int = PORT): String =
        "{\n  \"log\": { \"loglevel\": \"warning\" },\n" +
        "  " + FreeConfigPlan.XRAY_POLICY + "\n" +
        "  \"dns\": { \"servers\": [ \"https+local://1.1.1.1/dns-query\", \"localhost\" ], \"queryStrategy\": \"UseIPv4\" },\n" +
        "  \"inbounds\": [ { \"listen\": \"127.0.0.1\", \"port\": $port, \"protocol\": \"socks\", \"settings\": { \"udp\": false, \"auth\": \"noauth\" } } ],\n" +
        "  \"outbounds\": [ { \"protocol\": \"http\", \"tag\": \"fenix\", \"settings\": { \"servers\": [ { \"address\": ${j(sv.host)}, \"port\": ${sv.port} } ], " +
        "\"headers\": { \"Proxy-Authorization\": ${j("Bearer " + pass)} } }, " +
        "\"streamSettings\": { \"security\": \"tls\", \"tlsSettings\": { \"serverName\": ${j(sv.host)}, \"alpn\": [ \"http/1.1\" ] }, \"sockopt\": { \"domainStrategy\": \"UseIPv4\" } } } ]\n}\n"

    // ───── ورود به VPN رایگان فایرفاکس در مرورگر خود کاربر (OAuth code + PKCE) ─────
    // صفحهٔ ورود یک بار در مرورگر پیش‌فرض باز می‌شود (ورود Google آنجا کار می‌کند؛ Google وب‌ویوی جاسازی‌شده را رد می‌کند) به‌عنوان
    // درخواست OAuth کلاینت عمومی Firefox for Android که تنها redirect آن صفحهٔ موفقیت خود موزیلاست. برنامه کد را از نشانی صفحهٔ
    // موفقیت که کاربر کپی/پیست می‌کند می‌گیرد و در oauth.accounts.firefox.com/v1/token عوض می‌کند. بعد Guardian /api/v1/fpn.
    // واقعیت‌ها (client id، redirect، scope، PKCE، میزبان توکن) از tututu-patch/firefox-vpn-proxy و FoxyVPN (MIT)؛ کدی کپی نشده.
    const val FPN = "$GUARDIAN/api/v1/fpn"
    /** تنها دکمهٔ ورود (مالک: ساده بماند). */
    const val SIGN_IN_BUTTON = "ورود با حساب فایرفاکس (یا Google)"
    /** کلاینت عمومی OAuth فایرفاکس اندروید (FxA «trusted»؛ redirect = صفحهٔ موفقیت موزیلا). کلاینت عمومی باید PKCE داشته باشد (errno 169). */
    const val CLIENT_ID = "a2270f727f45f648"
    const val SCOPE = "profile https://identity.mozilla.com/apps/vpn"
    const val REDIRECT = "https://accounts.firefox.com/oauth/success/$CLIENT_ID"
    const val AUTHORIZE_URL = "https://accounts.firefox.com/authorization"
    /** نقطهٔ توکن OAuth (کد و refresh). api.accounts.firefox.com/v1/oauth/token به عامل‌های «Mozilla…» 406 می‌دهد؛ این میزبان نه. */
    const val TOKEN_URL = "https://oauth.accounts.firefox.com/v1/token"
    /** توکن‌های قدیمی با کلاینت فایرفاکس دسکتاپ گرفته شده بودند؛ refresh باید کلاینت صاحب توکن را نام ببرد. */
    const val OLD_CLIENT_ID = "5882386c6d801776"
    /**
     * هویت صفحهٔ کنترل (همانی که پیکربندی زندهٔ FoxyVPN می‌فرستد؛ روی اندروید sys:android). هرگز عامل مرورگری «Mozilla/5.0 …» نه:
     * Fastly به عامل مرورگری بدون اثر انگشت TLS مرورگر 406 می‌دهد.
     */
    const val API_AGENT = "MozillaVPN/2.35.0 (sys:android; iap:false)"
    /** تلاش دوم بعد از 406: عاملی که نه موزیلا را نام می‌برد نه مرورگر را. */
    const val ALT_AGENT = "RahVPN/0.13.0 (Android)"
    /** عامل شبیه مرورگر (همانی که Fastly بررسی می‌کند): «Mozilla/» در ابتدا. */
    fun browserAgent(ua: String?) = (ua ?: "").trimStart().startsWith("Mozilla/", ignoreCase = true)
    /** رفتار 406: یک بار دیگر با ALT_AGENT (فقط تلاش 0)؛ بعد از آن E186. مرورگر برایش هرگز باز نمی‌شود. */
    fun retryAfterCheck(status: Int, attempt: Int) = status == 406 && attempt == 0
    /** درخواست مالک: کل ورود می‌تواند ۱۵ دقیقه طول بکشد. */
    const val SIGN_IN_TIMEOUT_SEC = 15L * 60
    const val SIGN_IN_TIMEOUT_TEXT = "۱۵ دقیقه"

    private const val B64 = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_"
    private fun b64Url(b: ByteArray): String {
        val sb = StringBuilder()
        var i = 0
        while (i + 3 <= b.size) {
            val v = (b[i].toInt() and 0xff shl 16) or (b[i + 1].toInt() and 0xff shl 8) or (b[i + 2].toInt() and 0xff)
            sb.append(B64[v shr 18]).append(B64[v shr 12 and 63]).append(B64[v shr 6 and 63]).append(B64[v and 63]); i += 3
        }
        when (b.size - i) {
            1 -> { val v = b[i].toInt() and 0xff; sb.append(B64[v shr 2]).append(B64[v shl 4 and 63]) }
            2 -> { val v = (b[i].toInt() and 0xff shl 8) or (b[i + 1].toInt() and 0xff)
                   sb.append(B64[v shr 10]).append(B64[v shr 4 and 63]).append(B64[v shl 2 and 63]) }
        }
        return sb.toString()
    }
    private fun b64UrlDecode(t: String): ByteArray {
        val clean = t.trimEnd('=')
        val out = ArrayList<Byte>(clean.length * 3 / 4)
        var acc = 0; var bits = 0
        for (ch in clean) {
            val v = B64.indexOf(ch); require(v >= 0) { "bad base64url" }
            acc = acc shl 6 or v; bits += 6
            if (bits >= 8) { bits -= 8; out.add((acc shr bits).toByte()) }
        }
        return ByteArray(out.size) { out[it] }
    }
    private val rng = SecureRandom()
    private fun random(n: Int) = ByteArray(n).also { rng.nextBytes(it) }
    fun hex(b: ByteArray): String {
        val sb = StringBuilder(b.size * 2)
        for (x in b) sb.append(String.format(Locale.ROOT, "%02x", x.toInt() and 0xff))
        return sb.toString()
    }
    /** PKCE code_verifier (RFC 7636): ۳۲ بایت تصادفی، base64url = ۴۳ نویسهٔ unreserved. */
    fun verifier() = b64Url(random(32))
    /** PKCE S256 code_challenge = base64url(sha256(ascii(verifier))). */
    fun challenge(verifier: String?) =
        b64Url(MessageDigest.getInstance("SHA-256").digest((verifier ?: "").toByteArray(Charsets.US_ASCII)))
    /** OAuth state: ۱۶ بایت تصادفی به‌صورت hex. */
    fun state() = hex(random(16))

    /** درصدگذاری مثل Uri.EscapeDataString ویندوز (فقط unreservedها می‌مانند). */
    private fun esc(v: String): String {
        val sb = StringBuilder()
        for (byte in v.toByteArray(Charsets.UTF_8)) {
            val c = byte.toInt() and 0xff
            if (c.toChar() in 'A'..'Z' || c.toChar() in 'a'..'z' || c.toChar() in '0'..'9' || c.toChar() in "-_.~") sb.append(c.toChar())
            else sb.append('%').append(String.format(Locale.ROOT, "%02X", c))
        }
        return sb.toString()
    }
    private fun unesc(v: String): String {
        val out = ArrayList<Byte>(v.length); var i = 0
        while (i < v.length) {
            if (v[i] == '%') { require(i + 2 < v.length); out.add(v.substring(i + 1, i + 3).toInt(16).toByte()); i += 3 }
            else { for (byte in v[i].toString().toByteArray(Charsets.UTF_8)) out.add(byte); i++ }
        }
        return String(ByteArray(out.size) { out[it] }, Charsets.UTF_8)
    }

    /** صفحهٔ ورود (یک بار در مرورگر پیش‌فرض باز می‌شود). صفحهٔ خود FxA ایمیل/رمز، ثبت‌نام و «Continue with Google» را می‌دهد. */
    fun authUrl(state: String?, challenge: String?): String =
        AUTHORIZE_URL + "?client_id=" + CLIENT_ID + "&scope=" + esc(SCOPE) + "&response_type=code&access_type=offline" +
        "&redirect_uri=" + esc(REDIRECT) + "&state=" + esc(state ?: "") +
        "&code_challenge=" + esc(challenge ?: "") + "&code_challenge_method=S256"

    private fun queryValue(query: String?, key: String): String? {
        for (part in (query ?: "").trimStart('?', '#').split('&', '#')) {
            val i = part.indexOf('=')
            if (i > 0 && part.substring(0, i) == key)
                return try { unesc(part.substring(i + 1).replace('+', ' ')) } catch (_: Exception) { null }
        }
        return null
    }

    class Redirected(val code: String? = null, val error: String? = null)

    /**
     * آنچه کاربر کپی/پیست کرده → کد مجوز. نشانی صفحهٔ موفقیت موزیلا (فقط accounts.firefox.com/oauth/success/<کلاینت ما>،
     * state باید مال ما باشد) یا — فقط وقتی دستی پیست شده، هرگز از پایش کلیپ‌بورد (هش آنجا کد نیست) — کد خام (۶۴ hex).
     * null = چیزی از ما نیست (منتظر بمان)؛ error یعنی صفحهٔ موفقیت/خطای ماست ولی قابل استفاده نیست.
     */
    fun parseRedirect(text: String?, state: String?, pasted: Boolean): Redirected? {
        val t = (text ?: "").trim().trim('"', '\'', '<', '>')
        if (t.isEmpty() || t.length > 4096) return null
        if (pasted && Regex("^[0-9a-fA-F]{64}$").matches(t)) return Redirected(code = t.lowercase(Locale.ROOT))
        val u = if (t.startsWith("accounts.firefox.com/", ignoreCase = true)) "https://$t" else t
        val schemeEnd = u.indexOf("://"); if (schemeEnd < 0) return null
        if (!u.substring(0, schemeEnd).equals("https", ignoreCase = true)) return null
        val rest = u.substring(schemeEnd + 3)
        val authEnd = rest.indexOfFirst { it == '/' || it == '?' || it == '#' }.let { if (it < 0) rest.length else it }
        val host = rest.substring(0, authEnd).substringAfterLast('@').substringBefore(':')
        if (!host.equals("accounts.firefox.com", ignoreCase = true)) return null
        val tail = rest.substring(authEnd)
        val path = tail.substringBefore('?').substringBefore('#')
        if (!path.trimEnd('/').equals("/oauth/success/$CLIENT_ID", ignoreCase = true)) return null
        val query = if ('?' in tail) tail.substringAfter('?').substringBefore('#') else ""
        val fragment = if ('#' in tail) tail.substringAfter('#') else ""
        val q = if (query.isNotEmpty()) query else fragment
        val err = queryValue(q, "error"); val st = queryValue(q, "state"); val code = queryValue(q, "code")
        if (!err.isNullOrEmpty()) return Redirected(error = "موزیلا ورود را نپذیرفت: $err")
        if (code.isNullOrEmpty()) return null
        if (st != state) return Redirected(error = "این نشانی مال ورود قبلی است؛ همین صفحهٔ تازه را در مرورگر کامل کنید")
        return if (Regex("^[0-9a-fA-F]{16,128}$").matches(code)) Redirected(code = code.lowercase(Locale.ROOT))
               else Redirected(error = "کد ورود موزیلا درست نیست")
    }

    /** کد → توکن‌ها (PKCE: verifier ثابت می‌کند همین برنامه کد را خواسته). */
    fun codeBody(code: String?, verifier: String?) =
        "{\"client_id\":" + j(CLIENT_ID) + ",\"grant_type\":\"authorization_code\",\"code\":" + j(code) + ",\"code_verifier\":" + j(verifier) + "}"
    fun refreshBody(refresh: String?, client: String?) =
        "{\"client_id\":" + j(if (client.isNullOrEmpty()) CLIENT_ID else client) + ",\"grant_type\":\"refresh_token\",\"refresh_token\":" + j(refresh) + ",\"scope\":" + j(SCOPE) + "}"

    /** بدنهٔ خطای FxA → errno ‏(-1 = نیست). */
    fun errno(json: String?) = (n(root(json), "errno") ?: -1.0).toInt()
    /** متن فارسی خطای OAuth ‏FxA (وضعیت + errno). */
    fun fxaText(status: Int, errno: Int): String = when (errno) {
        105 -> "کد ورود منقضی شده یا یک بار استفاده شده؛ دوباره «ورود» را بزنید"
        114 -> "موزیلا موقتاً تلاش‌ها را محدود کرده؛ کمی بعد دوباره امتحان کنید"
        else -> if (status == 406) text(BROWSER_CHECK)
                else "حساب موزیلا خطا داد (HTTP $status${if (errno >= 0) ", errno $errno" else ""})"
    }

    class Tokens(val access: String, val refresh: String?, val client: String?, val exp: Long)

    /** پاسخ /v1/token؛ null = توکن دسترسی نیست. expires_in نباشد → یک روز. پاسخ refresh بدون توکن تازه، قبلی را نگه می‌دارد. */
    fun parseOAuth(json: String?, now: Long, oldRefresh: String? = null, client: String? = CLIENT_ID): Tokens? {
        val r = root(json); val a = s(r, "access_token")
        if (a.isNullOrBlank()) return null
        val rf = s(r, "refresh_token"); val ei = n(r, "expires_in") ?: 0.0
        return Tokens(a.trim(), if (rf.isNullOrBlank()) oldRefresh else rf.trim(), client, now + if (ei > 0) ei.toLong() else 86400)
    }

    /** پاسخ scope ‏VPN را داده (نبودن فیلد «scope» علیهش حساب نمی‌شود). */
    fun vpnScope(json: String?): Boolean {
        val sc = s(root(json), "scope")
        return sc == null || "https://identity.mozilla.com/apps/vpn" in sc.split(' ')
    }
    /** توکن دسترسی باید refresh شود (۲ دقیقه پیش از انقضا؛ ثانیهٔ یونیکس). */
    fun accessDue(exp: Long, now: Long) = exp - 120 <= now
    /** refresh با 400/401/403 جواب داد = ورود ذخیره‌شده برای همیشه رفته (E180). */
    fun refreshSignedOut(status: Int) = status == 400 || status == 401 || status == 403
    /** Guardian توکن دسترسی را رد کرد (401/403): یک بار refresh و دوباره تلاش. */
    fun rejected(status: Int) = status == 401 || status == 403

    /** آنچه ذخیره می‌شود: توکن دسترسی + refresh + کلاینتش + انقضا. هرگز رمز عبور نیست. */
    fun storeText(t: Tokens) =
        "{\"access\":" + j(t.access) + ",\"refresh\":" + j(t.refresh) + ",\"client\":" + j(t.client ?: CLIENT_ID) + ",\"exp\":" + t.exp + "}"
    fun parseStore(text: String?): Tokens? {
        val r = root(text); val a = s(r, "access")
        return if (a.isNullOrEmpty()) null
               else Tokens(a, s(r, "refresh"), s(r, "client") ?: OLD_CLIENT_ID, (n(r, "exp") ?: 0.0).toLong())
    }

    // ───── چند حساب موزیلا: هر حساب توکن‌های خودش و سهمیهٔ خودش را دارد ─────
    class Account(var id: String, var label: String, var tok: Tokens) {
        var quotaLimit: Long? = null
        var quotaRemaining: Long? = null
        var quotaAt: Long = 0   // یونیکس؛ 0 = هنوز خوانده نشده
        val quotaLine: String get() = quotaText(quotaLimit?.toString(), quotaRemaining?.toString()) ?: "سهمیه خوانده نشده"
    }
    /** سهمیه کهنه است و باید دوباره از Guardian خوانده شود؟ (هرگز خوانده نشده، یا دست‌کم ۶۰ ثانیه گذشته — مصرف داخل نشست در سهمیهٔ ذخیره‌شده دیده نمی‌شود.) */
    fun quotaRefreshDue(quotaAt: Long, now: Long) = quotaAt <= 0 || now - quotaAt >= 60

    class Accounts {
        val list = ArrayList<Account>()
        var activeId: String? = null
        val active: Account? get() = list.firstOrNull { it.id == activeId } ?: list.firstOrNull()
    }
    /** برچسب حساب: ایمیل پروفایل موزیلا اگر باشد، وگرنه «حساب N». */
    fun accountLabel(email: String?, index: Int) =
        if (!email.isNullOrBlank() && "@" in email) email.trim() else "حساب " + (index + 1)
    /** ایمیل از پاسخ پروفایل FxA؛ null = نیست. */
    fun profileEmail(json: String?): String? {
        val e = s(root(json), "email")
        return if (e != null && "@" in e) e.trim() else null
    }
    const val PROFILE_URL = "https://profile.accounts.firefox.com/v1/profile"

    /** حساب تازه را اضافه/جایگزین می‌کند (همان برچسب = همان حساب، توکن‌ها تازه می‌شوند) و فعالش می‌کند. */
    fun upsert(acc: Accounts, label: String, tok: Tokens): Account {
        var a = acc.list.firstOrNull { it.label == label }
        if (a == null) { a = Account(hex(random(8)), label, tok); acc.list.add(a) }
        a.tok = tok; acc.activeId = a.id; return a
    }
    /** حذف حساب؛ اگر فعال بود، حساب بعدی فعال می‌شود. false = نبود. */
    fun remove(acc: Accounts, id: String?): Boolean {
        val i = acc.list.indexOfFirst { it.id == id }; if (i < 0) return false
        acc.list.removeAt(i)
        if (acc.activeId == id) acc.activeId = acc.list.firstOrNull()?.id
        return true
    }
    /** ذخیرهٔ همهٔ حساب‌ها. هرگز رمز عبور نیست. */
    fun accountsText(acc: Accounts): String =
        "{\"v\":2,\"active\":" + j(acc.activeId ?: "") + ",\"accounts\":[" + acc.list.joinToString(",") { a ->
            "{\"id\":" + j(a.id) + ",\"label\":" + j(a.label) + ",\"access\":" + j(a.tok.access) + ",\"refresh\":" + j(a.tok.refresh) +
            ",\"client\":" + j(a.tok.client ?: CLIENT_ID) + ",\"exp\":" + a.tok.exp +
            ",\"ql\":" + (a.quotaLimit?.toString() ?: "null") + ",\"qr\":" + (a.quotaRemaining?.toString() ?: "null") + ",\"qa\":" + a.quotaAt + "}"
        } + "]}"
    /** خواندن حساب‌ها؛ قالب قدیمی تک‌حسابی هم خوانده می‌شود (مهاجرت). */
    fun parseAccounts(text: String?): Accounts {
        val acc = Accounts(); val r = root(text) ?: return acc
        for (o in arr(r, "accounts")) {
            val a = s(o, "access"); if (a.isNullOrEmpty()) continue
            val acct = Account(
                s(o, "id") ?: hex(random(8)),
                s(o, "label") ?: accountLabel(null, acc.list.size),
                Tokens(a, s(o, "refresh"), s(o, "client") ?: OLD_CLIENT_ID, (n(o, "exp") ?: 0.0).toLong()))
            acct.quotaLimit = n(o, "ql")?.toLong()
            acct.quotaRemaining = n(o, "qr")?.toLong()
            acct.quotaAt = (n(o, "qa") ?: 0.0).toLong()
            acc.list.add(acct)
        }
        if (acc.list.isEmpty()) {
            val t = parseStore(text)
            if (t != null) acc.list.add(Account(hex(random(8)), accountLabel(null, 0), t))
        }
        acc.activeId = if (acc.list.any { it.id == s(r, "active") }) s(r, "active") else acc.list.firstOrNull()?.id
        return acc
    }

    class Status(val subscribed: Boolean, val limited: Boolean, val maxBytes: Long?)
    /** پاسخ /fpn/status (و /activate) → (subscribed, limited, maxBytes). */
    fun parseStatus(json: String?): Status {
        val r = root(json); val m = n(r, "maxBytes")
        return Status(b(r, "subscribed"), b(r, "limited_bandwidth"), if (m != null && m >= 0) m.toLong() else null)
    }
    /** خط فارسی سهمیه از X-Quota-Limit / X-Quota-Remaining (بایت)؛ null = هدرها نیستند. */
    fun quotaText(limit: String?, remaining: String?): String? {
        val lv = limit?.trim()?.toLongOrNull(); val rv = remaining?.trim()?.toLongOrNull()
        if (lv == null && rv == null) return null
        fun g(bytes: Long) = String.format(Locale.ROOT, "%.1f", bytes / 1073741824.0).removeSuffix(".0") + " گیگابایت"
        return if (lv != null && rv != null) "${g(rv)} از ${g(lv)} مانده"
               else if (lv != null) "سهمیه ${g(lv)}" else "${g(rv!!)} مانده"
    }
    /** متن E186 با میزبانی که رد کرد (صفحهٔ مرورگر باز نمی‌شود: بررسی ردشده در مرورگر به برنامه کمک نمی‌کند). */
    fun checkText(host: String) =
        "$host درخواست برنامه را نپذیرفت (HTTP 406، بررسی ربات Fastly) — سرور VPN خارجی را عوض کنید و دوباره امتحان کنید"
}
