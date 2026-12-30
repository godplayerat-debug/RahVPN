package com.rahvpn.app

import java.net.URI
import java.net.URLDecoder
import java.util.Locale
import kotlin.math.max

/**
 * Veilora («veilora») pure logic, mirroring GhostPlan/FreeConfigPlan: no Android API, network, disk or
 * credentials here, so VeiloraPlanTest runs on the JVM. Sign-in is the OFFICIAL site (my.veilora.net) inside
 * the app like Proton/Windscribe/Fenix — the user signs in once there, the app captures the personal
 * subscription link the dashboard itself shows (sub.veilora.net/<id>) and stores it encrypted; there is no
 * manual import UI and no private login/session API impersonation. The subscription is then fetched with
 * that link and its VLESS+XHTTP+Reality servers (plus CDN-named variants) connect through xray.
 */
object VeiloraPlan {
    /** Stable method id. */
    const val ID = "veilora"
    const val SITE_URL = "https://my.veilora.net/"
    const val SITE_HOST = "my.veilora.net"
    const val SUB_HOST = "sub.veilora.net"
    /** Local SOCKS port of the Veilora xray engine (next free after Proton 10892). */
    const val PORT = 10893
    const val COUNTRY_KEY = "veilora.country"
    const val SERVER_KEY = "veilora.server"
    const val CDN_KEY = "veilora.cdn"

    /** Country/server picks: "" = auto, "FAST" = fastest measured, else a country code (Ghost parity). */
    const val AUTO_PICK = ""
    const val FASTEST_PICK = "FAST"
    /** Warm backups next to the pick in the xray balancer (FreeConfig parity). */
    const val BACKUPS = 3

    // ── subscription link capture ──
    /**
     * A captured link is only ever the dashboard's own subscription URL: https on sub.veilora.net with a
     * personal-id path, or the same under my.veilora.net/sub|subscription/. Anything else (marketing pages,
     * look-alike hosts, plain http, a bare host with no id) is rejected, so a stray page link can never
     * become the stored credential. The link itself is a secret: stored in SecureStore, never logged.
     */
    fun isSubscriptionLink(url: String?): Boolean {
        val u = try { URI((url ?: "").trim()) } catch (_: Exception) { return false }
        if (!u.scheme.equals("https", true)) return false
        if (u.userInfo != null) return false
        val host = u.host?.lowercase(Locale.ROOT) ?: return false
        val path = u.path ?: return false
        val token = when (host) {
            SUB_HOST -> path.removePrefix("/")
            SITE_HOST -> when {
                path.startsWith("/sub/") -> path.removePrefix("/sub/")
                path.startsWith("/subscription/") -> path.removePrefix("/subscription/")
                else -> return false
            }
            else -> return false
        }
        // personal id: one opaque token (extra path segments / a query are allowed, whitespace never is)
        return token.isNotEmpty() && token.none { it.isWhitespace() } &&
            token.substringBefore('/').length >= 4
    }

    private val LINK_RE = Regex(
        """https://(?:sub\.veilora\.net/[^\s"'<>\\)\]]+|my\.veilora\.net/(?:sub|subscription)/[^\s"'<>\\)\]]+)""",
        RegexOption.IGNORE_CASE)

    /** First valid subscription link inside [text] (a page URL, a redirect target, dashboard HTML), or null. */
    fun findSubscriptionLink(text: String?): String? {
        if (text.isNullOrEmpty()) return null
        fun scan(t: String): String? {
            for (m in LINK_RE.findAll(t)) {
                val cand = m.value.trimEnd('.', ',', ';', ':', '!', '?')
                if (isSubscriptionLink(cand)) return cand
            }
            return null
        }
        scan(text)?.let { return it }
        // a link carried URL-encoded inside another URL's query still counts
        if (text.contains("%"))
            return scan(try { URLDecoder.decode(text, "UTF-8") } catch (_: Exception) { text })
        return null
    }

    /**
     * The ONLY page inspection Veilora does, run on my.veilora.net after sign-in: return the subscription
     * link the dashboard itself displays, nothing else. It reads no form field, no password, no token and
     * installs no JS interface — the match is the same link the user would copy by hand, captured so they
     * never have to. (Proton/Windscribe/Fenix need no such scan: their capture is a download / success URL.)
     */
    const val CAPTURE_JS =
        "(function(){try{var h=document.documentElement.innerHTML||'';" +
            "var m=h.match(/https:\\/\\/(?:sub\\.veilora\\.net\\/[^\\s\"'<>\\\\)\\]]+|my\\.veilora\\.net\\/(?:sub|subscription)\\/[^\\s\"'<>\\\\)\\]]+)/i);" +
            "return m?m[0]:'';}catch(e){return '';}})()"

    /** evaluateJavascript hands back a JSON string literal (or "null"); unwrap it to the raw link text. */
    fun captureResult(jsValue: String?): String? {
        var s = (jsValue ?: "").trim()
        if (s.isEmpty() || s == "null") return null
        if (s.length >= 2 && s.first() == '"' && s.last() == '"')
            s = s.substring(1, s.length - 1).replace("\\/", "/").replace("\\\"", "\"").replace("\\\\", "\\")
        return findSubscriptionLink(s)
    }

    // ── subscription servers ──
    /** One Veilora server from the subscription. [link] carries the xray outbound (secret: never logged). */
    class Server(val name: String, val country: String?, val cdn: Boolean,
                 val link: FreeConfigPlan.Link, var latencyMs: Int? = null) {
        val key: String get() = link.key
        val host: String get() = link.host
        val port: Int get() = link.port
        /** Display title without secrets: "Frankfurt (DE) • CDN". */
        val title: String get() = name.ifEmpty { country ?: "Veilora" } +
            (country?.let { " ($it)" } ?: "") + if (cdn) " • CDN" else ""
    }

    /** CDN variant? A cdn/cloudflare token in the server name, host or SNI (the dashboard's CDN Mode nodes). */
    fun isCdn(name: String?, host: String?, sni: String?): Boolean {
        val t = listOf(name ?: "", host ?: "", sni ?: "").joinToString(" ").lowercase(Locale.ROOT)
        if ("cloudflare" in t) return true
        return Regex("""(^|[^a-z])cdn([^a-z]|$)""").containsMatchIn(t)
    }

    private val EXTRA_CITIES = mapOf(
        "nuremberg" to "DE", "nürnberg" to "DE", "nuernberg" to "DE", "dusseldorf" to "DE",
        "düsseldorf" to "DE", "hamburg" to "DE", "stuttgart" to "DE", "bucharest" to "RO",
        "krakow" to "PL", "gdansk" to "PL", "prague" to "CZ", "brno" to "CZ", "bratislava" to "SK",
        "budapest" to "HU", "zagreb" to "HR", "belgrade" to "RS", "athens" to "GR", "thessaloniki" to "GR",
        "helsinki" to "FI", "tallinn" to "EE", "riga" to "LV", "vilnius" to "LT", "reykjavik" to "IS",
        "dublin" to "IE", "lisbon" to "PT", "madrid" to "ES", "barcelona" to "ES", "milan" to "IT",
        "rome" to "IT", "oslo" to "NO", "copenhagen" to "DK", "amsterdam" to "NL", "brussels" to "BE",
        "zurich" to "CH", "geneva" to "CH", "vienna" to "AT", "paris" to "FR", "marseille" to "FR",
        "london" to "GB", "manchester" to "GB", "stockholm" to "SE", "gothenburg" to "SE",
        "frankfurt" to "DE", "berlin" to "DE", "munich" to "DE", "sofia" to "BG", "varna" to "BG")

    /** Flag emoji (regional indicators) at the start of a server name → country code, else null. */
    fun flagCountry(name: String?): String? {
        val s = name ?: return null
        val cps = ArrayList<Int>()
        var i = 0
        while (i < s.length && cps.size < 2) {
            val cp = Character.codePointAt(s, i)
            if (cp in 0x1F1E6..0x1F1FF) cps.add(cp) else if (cps.isNotEmpty()) break
            i += Character.charCount(cp)
        }
        if (cps.size != 2) return null
        val cc = cps.map { ('A'.code + (it - 0x1F1E6)).toChar() }.joinToString("")
        return WgConfigPlan.countryCode(cc)
    }

    /** Country of a server: flag emoji first, then city/country words in the name, then the host. */
    fun countryOf(name: String?, host: String?): String? {
        flagCountry(name)?.let { return it }
        val tokens = (name ?: "").lowercase(Locale.ROOT).split(Regex("[^a-zà-ÿ]+")).filter { it.isNotEmpty() }
        for (t in tokens) EXTRA_CITIES[t]?.let { return it }
        return WgConfigPlan.countryOf(null, name, emptyList(), host)
    }

    private fun queryOf(raw: String): Map<String, String> {
        val body = raw.substringBefore('#')
        val q = body.indexOf('?')
        if (q < 0) return emptyMap()
        val d = HashMap<String, String>()
        for (kv in body.substring(q + 1).split('&')) {
            if (kv.isEmpty()) continue
            val e = kv.indexOf('=')
            val k = (if (e < 0) kv else kv.substring(0, e)).lowercase(Locale.ROOT)
            val v = if (e < 0) "" else kv.substring(e + 1)
            d[k] = try { URLDecoder.decode(v, "UTF-8") } catch (_: Exception) { v }
        }
        return d
    }

    /**
     * Is this subscription node a Veilora node we can connect? VLESS+XHTTP+Reality is the product; a
     * CDN-named VLESS node over TLS/Reality (Cloudflare-routed ws/xhttp) is its CDN variant. Everything
     * else in a subscription (other protocols, plain tcp without Reality, junk) is ignored, never dialed.
     */
    fun isVeiloraNode(link: FreeConfigPlan.Link): Boolean {
        if (link.proto != "vless") return false
        val q = queryOf(link.raw)
        val type = (q["type"] ?: "tcp").lowercase(Locale.ROOT)
        val sec = (q["security"] ?: "none").lowercase(Locale.ROOT)
        if ((type == "xhttp" || type == "splithttp") && sec == "reality") return true
        return isCdn(link.name, link.host, link.tlsSni) && (sec == "tls" || sec == "reality")
    }

    /** Subscription body (plain lines or one base64 blob, FreeConfigPlan.parseAll) → Veilora servers, deduped. */
    fun parseServers(body: String?): List<Server> =
        FreeConfigPlan.parseAll(body).filter { isVeiloraNode(it) }.map { l ->
            Server(l.name.trim(), countryOf(l.name, l.host), isCdn(l.name, l.host, l.tlsSni), l)
        }

    // ── CDN preference ──
    /** CDN Mode preference: auto (measured latency first; cdn-named preferred among unmeasured/tied,
     *  because a direct node that cannot even be probed is likely filtered), on (CDN first), off (direct first). */
    val CDN_OPTIONS = arrayOf(
        Opt("auto", "خودکار (پیشنهادی)", "سریع‌ترین سرور اندازه‌گیری‌شده؛ اگر مستقیم جواب نداد، سرور CDN (از راه Cloudflare) جلو می‌افتد"),
        Opt("on", "روشن — همیشه CDN", "اول سرورهای CDN (از راه Cloudflare)؛ برای فیلترینگ سنگین، معمولاً کندتر از مستقیم"),
        Opt("off", "خاموش — مستقیم", "اول سرورهای مستقیم؛ CDN فقط پشتیبان آخر است"))

    fun normalizeCdn(v: String?): String {
        val t = (v ?: "").trim().lowercase(Locale.ROOT)
        return if (CDN_OPTIONS.any { it.id == t }) t else "auto"
    }

    /** The subscription carries both direct and CDN variants → a CDN toggle is meaningful in the UI. */
    fun hasCdnVariants(servers: List<Server>?): Boolean =
        !servers.isNullOrEmpty() && servers.any { it.cdn } && servers.any { !it.cdn }

    /** CDN sort rank under a preference (lower first). Auto prefers cdn-named, off prefers direct. */
    fun cdnRank(cdn: Boolean, pref: String?): Int = when (normalizeCdn(pref)) {
        "off" -> if (cdn) 1 else 0
        else -> if (cdn) 0 else 1   // auto + on: cdn-named preferred (latency still sorts first in auto)
    }

    // ── pick / candidates ──
    /**
     * Ordered connect candidates: the explicitly picked server first, then the picked country's servers,
     * then the rest — inside each group measured latency first (unmeasured last), CDN preference next,
     * nearest region to Iran next (GhostPlan.regionRank). Fallback groups stay in the list (balancer
     * backups / next attempt), an explicit pick is never a dead end. Dead/tried servers sink to the end.
     */
    fun candidates(servers: List<Server>?, countryPick: String?, serverPick: String?,
                   cdnPref: String? = "auto", dead: ((String) -> Boolean)? = null,
                   limit: Int = 1 + BACKUPS): List<Server> {
        if (servers.isNullOrEmpty() || limit <= 0) return emptyList()
        val wantCc = WgConfigPlan.normalizePick(countryPick)
        val anyCc = wantCc.isEmpty() || wantCc == FASTEST_PICK
        val wantName = (serverPick ?: "").trim()
        fun group(s: Server): Int = when {
            wantName.isNotEmpty() && s.name.equals(wantName, true) -> 0
            anyCc || s.country == wantCc -> 1
            else -> 2
        }
        return servers.sortedWith(
            compareBy<Server> { if (dead?.invoke(it.key) == true) 1 else 0 }
                .thenBy { group(it) }
                // CDN "on" is an explicit user choice: it outranks latency; auto/off keep latency first
                .thenBy { if (normalizeCdn(cdnPref) == "on") cdnRank(it.cdn, cdnPref) else 0 }
                .thenBy { it.latencyMs ?: Int.MAX_VALUE }
                .thenBy { cdnRank(it.cdn, cdnPref) }
                .thenBy { GhostPlan.regionRank(it.country) }
                .thenBy { it.name.lowercase(Locale.ROOT) })
            .take(limit)
    }

    fun pick(servers: List<Server>?, countryPick: String?, serverPick: String?,
             cdnPref: String? = "auto", dead: ((String) -> Boolean)? = null): Server? =
        candidates(servers, countryPick, serverPick, cdnPref, dead, 1).firstOrNull()

    /** Servers whose tunnel failed (no data): sunk by [candidates] for [DEAD_SEC]. Thread-safe. */
    class DeadServers {
        private val at = HashMap<String, Long>()
        @Synchronized fun mark(key: String, nowSec: Long) { if (key.isNotEmpty()) at[key] = nowSec }
        @Synchronized fun isDead(key: String, nowSec: Long): Boolean =
            at[key]?.let { nowSec - it < DEAD_SEC } ?: false
        @Synchronized fun clear() = at.clear()
    }
    const val DEAD_SEC = 600L

    /** Countries in the server list, sorted by code (unknown-country servers contribute none). */
    fun countriesOf(servers: List<Server>?): List<String> =
        (servers ?: emptyList()).mapNotNull { it.country }.distinct().sorted()

    /** Country options: auto, fastest, then each listed country; a saved pick never disappears. */
    fun countryOptions(servers: List<Server>?, saved: String?, nameOf: (String) -> String): Array<Opt> =
        countryOptionsFromCodes(countriesOf(servers), saved, nameOf)

    /** Same options from stored country codes (before the first fetch of a run). */
    fun countryOptionsFromCodes(known: List<String?>, saved: String?, nameOf: (String) -> String): Array<Opt> {
        val cur = WgConfigPlan.normalizePick(saved)
        val codes = (known.mapNotNull { WgConfigPlan.countryCode(it) } +
            listOfNotNull(cur.takeIf { it.length == 2 })).distinct().sorted()
        val list = arrayListOf(
            Opt(AUTO_PICK, "خودکار (پیشنهادی)", "سریع‌ترین سرور Veilora با اندازه‌گیری واقعی اتصال"),
            Opt(FASTEST_PICK, "سریع‌ترین", "کمترین تأخیر اندازه‌گیری‌شده میان سرورهای Veilora"))
        for (cc in codes) list.add(Opt(cc, "${nameOf(cc)} ($cc)", "فقط سرورهای Veilora در ${nameOf(cc)}"))
        return list.toTypedArray()
    }

    /** Server options: auto (country/latency pick) + every known server by name; a saved pick never disappears. */
    fun serverOptions(servers: List<Server>?, saved: String?): Array<Opt> =
        serverNameOptions((servers ?: emptyList()).map { it.name to it.title }, saved)

    /** Same options from stored (name, title) pairs (before the first fetch of a run). */
    fun serverNameOptions(known: List<Pair<String, String>>, saved: String?): Array<Opt> {
        val pairs = known.filter { it.first.isNotBlank() }.distinctBy { it.first }
        val cur = (saved ?: "").trim()
        val all = if (cur.isNotEmpty() && pairs.none { it.first.equals(cur, true) }) pairs + (cur to cur) else pairs
        val list = arrayListOf(Opt("", "خودکار (پیشنهادی)", "بهترین سرور بر اساس کشور انتخابی و تأخیر اندازه‌گیری‌شده"))
        for ((n, title) in all)
            list.add(Opt(n, title, "همین سرور Veilora اول امتحان می‌شود؛ بقیه پشتیبان‌اند"))
        return list.toTypedArray()
    }

    // ── quota (subscription-userinfo header) ──
    /** Quota from the subscription response header: used = upload+download; total 0 = unlimited/unknown. */
    class Quota(val used: Long, val total: Long, val expireSec: Long) {
        val exhausted: Boolean get() = total > 0 && used >= total
    }

    /** "upload=..; download=..; total=..; expire=.." (any order/spacing/case); null = no usable header. */
    fun parseUserinfo(header: String?): Quota? {
        if (header.isNullOrBlank()) return null
        var up: Long? = null; var down: Long? = null; var total: Long? = null; var expire = 0L
        for (part in header.split(';')) {
            val e = part.indexOf('='); if (e <= 0) continue
            val k = part.substring(0, e).trim().lowercase(Locale.ROOT)
            val v = part.substring(e + 1).trim().toLongOrNull() ?: continue
            when (k) {
                "upload" -> up = v; "download" -> down = v; "total" -> total = v; "expire" -> expire = v
            }
        }
        if (up == null && down == null && total == null) return null
        return Quota(max(0L, up ?: 0L) + max(0L, down ?: 0L), max(0L, total ?: 0L), expire)
    }

    fun quotaText(q: Quota?): String? {
        if (q == null) return null
        if (q.total <= 0) return "سهمیهٔ Veilora نامحدود است (مصرف ${fmt(q.used / GIB)} گیگابایت)"
        val left = max(0L, q.total - q.used) / GIB
        return "${fmt(left)} از ${fmt(q.total / GIB)} گیگابایت Veilora مانده (مصرف ${fmt(q.used / GIB)} گیگابایت)"
    }

    /** Stored quota "used total expire unixSec" (no secrets), so the line survives a restart (Ghost parity). */
    fun quotaStoreText(q: Quota, atSec: Long): String = "${q.used} ${q.total} ${q.expireSec} $atSec"
    fun parseQuotaStore(text: String?): Quota? {
        val f = (text ?: "").trim().split(' ')
        if (f.size != 4) return null
        val u = f[0].toLongOrNull() ?: return null
        val t = f[1].toLongOrNull() ?: return null
        val e = f[2].toLongOrNull() ?: return null
        f[3].toLongOrNull() ?: return null
        return if (u >= 0 && t >= 0) Quota(u, t, e) else null
    }

    private const val GIB = 1073741824.0
    private fun fmt(v: Double): String {
        val s = String.format(Locale.US, "%.1f", v)
        return if (s.endsWith(".0")) s.dropLast(2) else s
    }

    // ── error mapping ──
    /**
     * Subscription fetch HTTP status → our E21x code. 401/403/404 = the captured link is dead/rotated
     * (E211, sign in again on the official site); 402/429 = quota (E212); anything else = transport (E214).
     */
    fun statusError(status: Int): String = when (status) {
        401, 403, 404 -> Err.VeiloraNoLink
        402, 429 -> Err.VeiloraQuota
        else -> Err.VeiloraTransport
    }
}
