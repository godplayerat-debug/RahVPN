package com.rahvpn.app

import java.util.Locale
import kotlin.math.max

/**
 * Ghostunnel («ghost») pure logic, ported from Windows src/app/Rah/GhostPlan.cs (same ids, keys, option
 * texts and pick/quota semantics; Android [Opt] has no short-text field, so that 4th Windows string is
 * dropped). No Android API, network, disk or credentials here — sign-in/tunnel wiring lives elsewhere.
 * The API and tunnel normally go through an existing uplink method; "reality-direct" dials directly.
 */
object GhostPlan {
    /** Stable method id (Windows GhostPlan.Id). */
    const val ID = "ghost"
    const val COUNTRY_KEY = "ghost.country"
    const val TRANSPORT_KEY = "ghost.transport"

    /** Country picks: "" = auto (least-loaded server anywhere), "FAST" = same by load, else a country code. */
    const val AUTO_PICK = ""
    const val FASTEST_PICK = "FAST"

    /** REALITY straight from the user's own network, no uplink (API + tunnel dialed directly). */
    const val DIRECT_REALITY = "reality-direct"

    /** Transport preference options (ghost.transport); auto = [TRANSPORT_ORDER]. */
    val TRANSPORT_OPTIONS = arrayOf(
        Opt("auto", "خودکار (پیشنهادی)", "REALITY، بعد AmneziaWG و WireGuard؛ اولی که وصل شد"),
        Opt("reality", "فقط REALITY", "VLESS+REALITY روی TCP/443؛ برای شبکهٔ ایران بهترین"),
        Opt("amneziawg", "فقط AmneziaWG", "WireGuard مبهم‌سازی‌شده روی UDP"),
        Opt("wireguard", "فقط WireGuard", "WireGuard ساده روی UDP"),
        Opt(DIRECT_REALITY, "REALITY مستقیم (بدون واسط)", "VLESS+REALITY روی TCP/443 مستقیم از اینترنت خودتان؛ API و تونل بدون WARP/سایفون/فینیکس"))

    /** Attempt order for Iran's network: REALITY (TCP/443) ← Hysteria2 (UDP/443) ← AmneziaWG ← WireGuard. */
    val TRANSPORT_ORDER = listOf("reality", "hysteria2", "amneziawg", "wireguard")

    fun normalizeTransport(v: String?): String {
        val t = (v ?: "").trim().lowercase(Locale.ROOT)
        return if (TRANSPORT_OPTIONS.any { it.id == t }) t else "auto"
    }

    fun transportOrderFor(pref: String?): List<String> = when (val p = normalizeTransport(pref)) {
        "auto" -> TRANSPORT_ORDER
        DIRECT_REALITY -> listOf("reality")
        else -> listOf(p)
    }

    fun isDirect(pref: String?): Boolean = normalizeTransport(pref) == DIRECT_REALITY

    /** SOCKS uplink port the Ghostunnel API + tunnel go through; 0 = direct (REALITY مستقیم). */
    fun uplinkFor(pref: String?, uplinkPort: Int): Int = if (isDirect(pref)) 0 else uplinkPort

    // ── servers ──
    class Server(val id: Int, val load: Int, val name: String, val cc: String, val city: String, val transports: List<String>)
    class Pick(val server: Server, val transport: String)

    @Suppress("UNCHECKED_CAST")
    private fun obj(o: Any?): Map<String, Any?>? = o as? Map<String, Any?>
    private fun get(o: Any?, k: String): Any? = obj(o)?.get(k)
    private fun arr(o: Any?, k: String): List<Any?> = get(o, k) as? List<Any?> ?: emptyList()
    private fun str(o: Any?, k: String): String? = get(o, k) as? String
    private fun bool(o: Any?, k: String, dflt: Boolean = false): Boolean = get(o, k) as? Boolean ?: dflt
    private fun num(o: Any?, k: String): Double? = get(o, k) as? Double
    private fun root(json: String?): Any? = MiniJson.parse((json ?: "").trim())

    /** Server list from the API response: only allowed+available servers with a known, available transport. */
    fun parseServers(json: String?): List<Server> {
        val out = ArrayList<Server>()
        for (s in arr(root(json), "data")) {
            if (!bool(s, "allowed") || !bool(s, "available")) continue
            val transports = ArrayList<String>()
            for (t in arr(s, "transports")) {
                val p = str(t, "protocol")
                if (p != null && p in TRANSPORT_ORDER && bool(t, "available", true) && p !in transports) transports.add(p)
            }
            val srv = Server(
                id = (num(s, "id") ?: 0.0).toInt(), load = (num(s, "load") ?: 100.0).toInt(),
                name = str(s, "name") ?: "", cc = (str(get(s, "country"), "code") ?: "").uppercase(Locale.ROOT),
                city = str(s, "city") ?: "", transports = transports)
            if (srv.id > 0 && srv.transports.isNotEmpty()) out.add(srv)
        }
        return out
    }

    /**
     * Best (server, transport): transport preference first (outer loop), then chosen-country servers
     * before others ("" / "FAST" = anywhere), then least load. Like Windows, a chosen country with no
     * server for a transport falls back to the least-loaded server elsewhere for that same transport
     * before the next transport is tried. Null when nothing matches.
     */
    fun pick(servers: List<Server>?, cc: String?, transportPref: String? = "auto"): Pick? {
        if (servers.isNullOrEmpty()) return null
        val want = (cc ?: "").trim().uppercase(Locale.ROOT)
        val any = want.isEmpty() || want == FASTEST_PICK
        for (t in transportOrderFor(transportPref)) {
            val c = servers.filter { t in it.transports }
                .sortedWith(compareBy<Server> { if (any || it.cc == want) 0 else 1 }.thenBy { it.load })
                .firstOrNull()
            if (c != null) return Pick(c, t)
        }
        return null
    }

    /** Countries in the server list (code + a sample city: the least-loaded server's), sorted by code. */
    fun countries(json: String?): List<Pair<String, String>> = countriesOf(parseServers(json))

    fun countriesOf(servers: List<Server>?): List<Pair<String, String>> =
        (servers ?: emptyList()).filter { it.cc.length == 2 }.groupBy { it.cc }
            .map { (cc, g) -> cc to g.minByOrNull { it.load }!!.city }
            .sortedBy { it.first }

    /** Country options: auto, fastest, then each listed country (SG/AU defaults until a list arrives). */
    fun countryOptions(countries: List<Pair<String, String>>?): Array<Opt> {
        val list = arrayListOf(
            Opt(AUTO_PICK, "خودکار (پیشنهادی)", "کم‌بارترین سرور Ghostunnel در هر کشوری"),
            Opt(FASTEST_PICK, "سریع‌ترین (کم‌بارترین)", "سروری با کمترین بار در فهرست Ghostunnel"))
        val cs = if (!countries.isNullOrEmpty()) countries else listOf("SG" to "Singapore", "AU" to "Australia")
        for ((cc, city) in cs)
            list.add(Opt(cc, cc + if (city.isEmpty()) "" else " — $city", "فقط سرورهای Ghostunnel در $cc"))
        return list.toTypedArray()
    }

    // ── subscription / quota ──
    /** Quota (used, total) in bytes from the subscription response; null = unknown. */
    fun quotaValues(json: String?): Pair<Long, Long>? {
        val r = root(json)
        val maxBytes = num(get(r, "limits"), "monthly_data_bytes")
        val used = num(get(r, "usage"), "data_used_bytes")
        if (maxBytes == null || maxBytes <= 0) return null
        return max(0.0, used ?: 0.0).toLong() to maxBytes.toLong()
    }

    fun quotaText(json: String?): String? {
        val q = quotaValues(json) ?: return null
        val gib = 1073741824.0
        val left = max(0L, q.second - q.first) / gib
        return "${fmt(left)} از ${fmt(q.second / gib)} گیگابایت Ghostunnel مانده (مصرف ${fmt(q.first / gib)} گیگابایت)"
    }

    /** Windows "{0:0.#}": at most one decimal, no trailing ".0". */
    private fun fmt(v: Double): String {
        val s = String.format(Locale.US, "%.1f", v)
        return if (s.endsWith(".0")) s.dropLast(2) else s
    }
}
