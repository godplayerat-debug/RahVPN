package com.rahvpn.app

import java.util.Locale
import kotlin.math.max

/**
 * Ghostunnel («ghost») pure logic, ported from Windows src/app/Rah/GhostPlan.cs (same ids, keys, option
 * texts and pick/quota semantics; Android [Opt] has no short-text field, so that 4th Windows string is
 * dropped). No Android API, network, disk or credentials here — sign-in/tunnel wiring lives elsewhere.
 * The API always goes through an existing uplink method when one is available (it is filtered
 * directly in Iran); "reality-direct" dials only the tunnel data directly.
 */
object GhostPlan {
    /** Stable method id (Windows GhostPlan.Id). */
    const val ID = "ghost"
    const val COUNTRY_KEY = "ghost.country"
    const val TRANSPORT_KEY = "ghost.transport"

    /** Country picks: "" = auto and "FAST" = fastest measured first, then nearest region, load last (Windows parity, owner 2026-12-28); else a country code (fastest inside it). */
    const val AUTO_PICK = ""
    const val FASTEST_PICK = "FAST"

    /** REALITY tunnel straight from the user's own network; API still rides the uplink. */
    const val DIRECT_REALITY = "reality-direct"

    /** Transport preference options (ghost.transport); auto = [TRANSPORT_ORDER]. */
    val TRANSPORT_OPTIONS = arrayOf(
        Opt("auto", "خودکار (پیشنهادی)", "REALITY، بعد WireGuard؛ اولی که وصل شد"),
        Opt("reality", "فقط REALITY", "VLESS+REALITY روی TCP/443؛ برای شبکهٔ ایران بهترین"),
        Opt("wireguard", "فقط WireGuard", "WireGuard ساده روی UDP"),
        Opt(DIRECT_REALITY, "REALITY مستقیم (بدون واسط)", "VLESS+REALITY روی TCP/443 مستقیم از اینترنت خودتان؛ فقط دادهٔ تونل مستقیم است و API از واسط می‌رود"))

    /** Attempt order for Iran's network: REALITY (TCP/443) ← Hysteria2 (UDP/443) ← WireGuard. */
    val TRANSPORT_ORDER = listOf("reality", "hysteria2", "wireguard")

    fun normalizeTransport(v: String?): String {
        val t = (v ?: "").trim().lowercase(Locale.ROOT)
        return if (TRANSPORT_OPTIONS.any { it.id == t }) t else "auto"
    }

    /**
     * 2026-12-29 (owner item 5, Windows parity): transports this build can turn into an engine config. hysteria2 cannot be built — the
     * bundled Xray-core has no Hysteria2 outbound — so it is never requested from the API (each POST /v1/tunnels costs a device slot).
     */
    fun buildable(transport: String): Boolean = transport == "reality" || transport == "wireguard" // amneziawg option removed entirely (owner 2026-12-30): no AWG outbound in bundled xray

    fun transportOrderFor(pref: String?): List<String> = when (val p = normalizeTransport(pref)) {
        "auto" -> TRANSPORT_ORDER.filter { buildable(it) }
        DIRECT_REALITY -> listOf("reality")
        else -> if (buildable(p)) listOf(p) else emptyList()
    }

    fun isDirect(pref: String?): Boolean = normalizeTransport(pref) == DIRECT_REALITY

    /** SOCKS uplink port for Ghostunnel API calls: always the intermediate when available,
     *  even in REALITY-direct mode — the API is filtered directly in Iran, so direct API
     *  calls die before any tunnel exists (owner field log 2026-12-28). 0 = no uplink. */
    fun apiUplinkFor(pref: String?, uplinkPort: Int): Int = uplinkPort

    /** SOCKS uplink port the tunnel data is dialed through; 0 = direct (REALITY مستقیم). */
    fun tunnelUplinkFor(pref: String?, uplinkPort: Int): Int = if (isDirect(pref)) 0 else uplinkPort

    /**
     * API uplink to use after the uplink-ready wait (Windows GhostNet.ConnectAsync parity,
     * field 2026-12-30): ready (or no uplink) = [uplinkPort] unchanged; not ready in
     * REALITY-direct = 0 (try the API direct once — it may ride a system VPN / another
     * route, and the tunnel data is direct anyway) instead of failing E191 before any
     * API call; not ready otherwise = -1 (fail E191, API never called).
     */
    /** Parallel race direct API vs intermediate (field: fixed intermediate always timed out
     *  serially before direct). First proven path wins; -1 = neither. */
    fun apiRaceWinner(uplinkPort: Int, directOk: Boolean, uplinkOk: Boolean, directFirst: Boolean): Int = when {
        directOk && uplinkOk -> if (directFirst) 0 else uplinkPort
        directOk -> 0
        uplinkOk -> uplinkPort
        else -> -1
    }
    fun apiUplinkAfterWait(pref: String?, uplinkPort: Int, ready: Boolean): Int = when {
        ready || uplinkPort <= 0 -> uplinkPort
        isDirect(pref) -> 0
        else -> -1
    }

    /** Server list to use: the fresh API list when it arrived, else the cached list
     *  (direct mode with no intermediate, or a transient API failure). */
    fun chooseServers(fresh: List<Server>, cachedJson: String?): List<Server> = if (fresh.isNotEmpty()) fresh else parseServers(cachedJson)

    /**
     * P1 (E191 uplink-ready, Windows parity): before the first API call through an intermediate, prove the uplink SOCKS
     * actually carries data (TCP+TLS to the API host through it). Retry with growing backoff, bounded by
     * [UPLINK_WAIT_BUDGET_MS]; failure = «uplink not ready, API never called», not a bare API-down after a 30 s timeout.
     */
    val UPLINK_WAIT_DELAYS_MS = intArrayOf(0, 500, 1000, 2000)
    // Field 2026-12-30 (Windows parity): 2.5s TLS probe through a just-started intermediate timed out repeatedly on Irancell;
    // one attempt gets 4s, bounded total 20s (delays 3.5s + 4x4s).
    const val UPLINK_PROBE_TIMEOUT_MS = 4000
    const val UPLINK_WAIT_BUDGET_MS = 20000
    // Server ping probe (field: 0/3 measured at 1.5s through the intermediate): 4s each, 4.5s budget, stop 1s after first hit.
    const val PROBE_TIMEOUT_MS = 4000
    const val PROBE_BUDGET_MS = 4500
    const val PROBE_GRACE_MS = 1000
    fun probeWaitDone(measured: Int, total: Int, elapsedMs: Long, firstMs: Long): Boolean =
        total <= 0 || measured >= total || elapsedMs >= PROBE_BUDGET_MS || (measured > 0 && firstMs >= 0 && elapsedMs - firstMs >= PROBE_GRACE_MS)
    // Overall Ghost connect budget (Windows parity, field warp-via-ghost ~70s stall): per-call 30s unchanged, total capped.
    const val CONNECT_BUDGET_MS = 45000
    fun connectAttemptAllowed(elapsedMs: Long): Boolean = elapsedMs < CONNECT_BUDGET_MS

    /** Precise E191 detail when the intermediate never became ready: port, attempts, elapsed, no API call made. */
    fun uplinkNotReadyText(port: Int, attempts: Int, elapsedMs: Long): String =
        "واسط Ghostunnel (پورت $port) پس از $attempts تلاش در " + "%.1f".format(java.util.Locale.ROOT, elapsedMs / 1000.0) +
            " ثانیه آماده نشد؛ API اصلاً صدا زده نشد (موتور واسط بالا نیامده یا داده رد نمی‌کند)"

    const val API_DOWN = "E191"
    /** Fixed direct-ghost uplink (10897) E191: fall through ONCE to the uplink race (Windows parity). */
    fun fallThroughFixedUplink(code: String?, cancelled: Boolean): Boolean = code == API_DOWN && !cancelled
    /** Probe failure stage for the log: socks / tls / timeout / reset / other. */
    fun probeStageText(stage: String): String = when (stage) {
        "socks" -> "SOCKS واسط جواب نداد"; "tls" -> "TLS کامل نشد"; "timeout" -> "مهلت تمام شد (blackhole)"
        "reset" -> "اتصال reset شد"; else -> "خطای دیگر"
    }
    /** E191 text for the mode actually used, so the log never claims an uplink that was not there. */
    fun apiDownText(direct: Boolean, hasUplink: Boolean): String = when {
        direct && hasUplink -> "API ‏Ghostunnel از داخل واسط جواب نداد (تونل REALITY مستقیم است؛ واسط API قطع یا فیلتر است)"
        direct -> "API ‏Ghostunnel مستقیم جواب نداد (در ایران فیلتر است و واسطی برای API وصل نشد)"
        else -> "API ‏Ghostunnel از داخل واسط جواب نداد (فیلتر یا واسط قطع است)"
    }

    // ── servers ──
    /** [latencyMs]: measured connect time when known (API field or GhostNet probe); null = unmeasured. [host]: probe target when the API lists one. */
    class Server(val id: Int, val load: Int, val name: String, val cc: String, val city: String, val transports: List<String>,
                 var latencyMs: Int? = null, val apiLatencyMs: Int? = null, val host: String = "")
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
                city = str(s, "city") ?: "", transports = transports,
                apiLatencyMs = listOf("latency_ms", "latency", "ping_ms", "ping", "rtt_ms")
                    .firstNotNullOfOrNull { num(s, it) }?.toInt()?.takeIf { it >= 0 },
                host = hostOf(s))
            if (srv.id > 0 && srv.transports.isNotEmpty()) out.add(srv)
        }
        return out
    }

    /** Probe target: a server-level address field, else (item 5, batch-1 open point) the REALITY transport's address, else any transport's. */
    private fun hostOf(s: Any?): String {
        hostField(s).let { if (it.isNotEmpty()) return it }
        for (want in listOf("reality", null))
            for (t in arr(s, "transports")) {
                if (want != null && str(t, "protocol") != want) continue
                hostField(t).let { if (it.isNotEmpty()) return it }
            }
        return ""
    }
    private fun hostField(s: Any?): String {
        val h = listOf("host", "hostname", "address", "endpoint", "ip", "server")
            .firstNotNullOfOrNull { str(s, it)?.trim()?.takeIf { v -> v.isNotEmpty() } } ?: return ""
        if (h.startsWith("[")) return h.substringAfter('[').substringBefore(']')
        return (if (h.count { it == ':' } == 1) h.substringBefore(':') else h).trim('[', ']')
    }

    /**
     * نزدیکی منطقه به ایران برای «خودکار»: ۰ خاورمیانه/قفقاز/آسیای مرکزی، ۱ اروپا،
     * ۲ آسیای جنوبی/شرقی، ۳ قارهٔ آمریکا/آفریقا، ۴ اقیانوسیه و بقیه. لاگ میدانی: خودکار با
     * معیار فقط بار، سیدنی (AU، ۴۳۹ms) را برداشت و بعد ~۱۰ دقیقه E301 شد.
     */
    fun regionRank(cc: String?): Int = when ((cc ?: "").trim().uppercase(Locale.ROOT)) {
        "TR", "AE", "QA", "SA", "KW", "OM", "BH", "IL", "EG", "GE", "AM", "AZ",
        "KZ", "TM", "TJ", "UZ", "KG", "AF", "IQ", "JO", "LB", "CY" -> 0
        "DE", "NL", "FR", "GB", "CH", "AT", "BE", "LU", "PL", "CZ", "SK", "HU",
        "RO", "BG", "RS", "HR", "SI", "BA", "ME", "MK", "AL", "GR", "IT", "ES",
        "PT", "IE", "DK", "SE", "NO", "FI", "EE", "LV", "LT", "UA", "MD", "BY",
        "RU", "MT", "IS" -> 1
        "IN", "PK", "NP", "LK", "BD", "SG", "HK", "JP", "KR", "TW", "ID", "MY",
        "TH", "VN", "PH", "CN", "KH", "MM" -> 2
        "US", "CA", "MX", "BR", "AR", "CO", "PE", "CL", "ZA", "NG", "KE" -> 3
        else -> 4
    }

    /**
     * Ordered candidates for the first transport (preference order) that has any server:
     * chosen-country servers before others, then fastest measured latency first (unmeasured
     * last), nearest region to Iran breaks latency ties, load last (fallback when nothing
     * was measured: unmeasured all tie, so region then load decides).
     */
    fun candidates(servers: List<Server>?, cc: String?, transportPref: String? = "auto", limit: Int = 6): List<Pick> {
        if (servers.isNullOrEmpty() || limit <= 0) return emptyList()
        val want = (cc ?: "").trim().uppercase(Locale.ROOT)
        val any = want.isEmpty() || want == FASTEST_PICK
        for (t in transportOrderFor(transportPref)) {
            val c = servers.filter { t in it.transports }
                .sortedWith(compareBy<Server> { if (any || it.cc == want) 0 else 1 }
                    .thenBy { it.latencyMs ?: Int.MAX_VALUE }
                    .thenBy { regionRank(it.cc) }
                    .thenBy { it.load })
            if (c.isNotEmpty()) return c.take(limit).map { Pick(it, t) }
        }
        return emptyList()
    }

    /**
     * Bounded probe set (default 6) spread across regions, so measured-latency-first can
     * actually find a far-but-fast server: round-robin by region rank (nearest first),
     * load order inside a region, already-measured servers first. Explicit country =
     * only that country's servers (probing others would waste the probe budget and could
     * pick a country the user did not choose); fallback elsewhere only when the chosen
     * country has no server at all, matching [pick].
     */
    fun probeCandidates(servers: List<Server>?, cc: String?, transportPref: String? = "auto", limit: Int = 6): List<Pick> {
        if (servers.isNullOrEmpty() || limit <= 0) return emptyList()
        val want = (cc ?: "").trim().uppercase(Locale.ROOT)
        if (want.isNotEmpty() && want != FASTEST_PICK) {
            val inside = candidates(servers, cc, transportPref, servers.size)
                .filter { it.server.cc == want }.take(limit)
            return if (inside.isNotEmpty()) inside else candidates(servers, cc, transportPref, limit)
        }
        for (t in transportOrderFor(transportPref)) {
            val pool = servers.filter { t in it.transports }
            if (pool.isEmpty()) continue
            val measured = pool.filter { it.latencyMs != null }
                .sortedWith(compareBy<Server> { it.latencyMs }.thenBy { regionRank(it.cc) }.thenBy { it.load })
            val byRegion = pool.filter { it.latencyMs == null }.groupBy { regionRank(it.cc) }
                .toSortedMap().values.map { g -> g.sortedBy { it.load }.toMutableList() }
            val out = measured.toMutableList()
            while (out.size < limit && byRegion.any { it.isNotEmpty() })
                for (g in byRegion) { if (g.isNotEmpty() && out.size < limit) out.add(g.removeAt(0)) }
            return out.take(limit).map { Pick(it, t) }
        }
        return emptyList()
    }

    /**
     * Best (server, transport) = first of [candidates]. A chosen country with no server for a
     * transport falls back to the fastest-measured server elsewhere for that same transport
     * before the next transport is tried. Null when nothing matches.
     */
    fun pick(servers: List<Server>?, cc: String?, transportPref: String? = "auto"): Pick? =
        candidates(servers, cc, transportPref, 1).firstOrNull()

    /**
     * 2026-12-29 (owner items 5 + 7, field: the same failed server was retried 4 times): next (server, transport) = first in [pick] order
     * whose pair is not in [tried] and whose server did not fail recently ([dead]); recently failed servers only when nothing else is left.
     */
    fun nextPick(servers: List<Server>?, cc: String?, transportPref: String?, tried: Set<String>, dead: ((Int) -> Boolean)? = null): Pick? {
        if (servers.isNullOrEmpty()) return null
        for (allowDead in listOf(false, true)) {
            if (allowDead && dead == null) break
            for (t in transportOrderFor(transportPref)) {
                val pool = servers.filter { t in it.transports && tryKey(it, t) !in tried && (allowDead || dead == null || !dead(it.id)) }
                candidates(pool, cc, t, 1).firstOrNull()?.let { return it }
            }
        }
        return null
    }
    fun tryKey(s: Server, transport: String): String = "${s.id}:$transport"

    /** Servers whose tunnel failed (build error, no data): skipped for [DEAD_SEC] by [nextPick]. Thread-safe. */
    class DeadServers {
        private val at = HashMap<Int, Long>()
        @Synchronized fun mark(id: Int, nowSec: Long) { if (id > 0) at[id] = nowSec }
        @Synchronized fun isDead(id: Int, nowSec: Long): Boolean = at[id]?.let { nowSec - it < DEAD_SEC } ?: false
        @Synchronized fun clear() = at.clear()
    }
    const val DEAD_SEC = 600L

    /** Countries in the server list (code + a sample city: the least-loaded server's), sorted by code. */
    fun countries(json: String?): List<Pair<String, String>> = countriesOf(parseServers(json))

    fun countriesOf(servers: List<Server>?): List<Pair<String, String>> =
        (servers ?: emptyList()).mapNotNull { srv -> WgConfigPlan.countryCode(srv.cc)?.let { it to srv } }
            .groupBy({ it.first }, { it.second })
            .map { (cc, g) -> cc to g.minByOrNull { it.load }!!.city }
            .sortedBy { it.first }

    /** Country options: auto, fastest, then each listed country (the cached list while disconnected; none before the first read). */
    fun countryOptions(countries: List<Pair<String, String>>?): Array<Opt> {
        val list = arrayListOf(
            Opt(AUTO_PICK, "خودکار (پیشنهادی)", "سریع‌ترین سرور با اندازه‌گیری واقعی اتصال؛ در تساوی نزدیک‌ترین منطقه به ایران، بار آخر"),
            Opt(FASTEST_PICK, "سریع‌ترین", "سریع‌ترین سرور با اندازه‌گیری واقعی اتصال، در هر کشوری"))
        val clean = (countries ?: emptyList()).mapNotNull { (cc, city) -> WgConfigPlan.countryCode(cc)?.let { it to city } }
            .distinctBy { it.first }
        // 2026-12-29 (item 5): no invented SG/AU while disconnected — callers pass the cached list (GhostNet.knownCountries)
        for ((cc, city) in clean)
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
        return quotaTextOf(q.first, q.second)
    }
    fun quotaTextOf(used: Long, total: Long): String {
        val gib = 1073741824.0
        val left = max(0L, total - used) / gib
        return "${fmt(left)} از ${fmt(total / gib)} گیگابایت Ghostunnel مانده (مصرف ${fmt(used / gib)} گیگابایت)"
    }
    /** 2026-12-29 (item 5: quota lost on restart): stored quota "used total unixSec" (no secrets). */
    fun quotaStoreText(used: Long, total: Long, atSec: Long): String = "$used $total $atSec"
    fun parseQuotaStore(text: String?): Triple<Long, Long, Long>? {
        val f = (text ?: "").trim().split(' ')
        if (f.size != 3) return null
        val u = f[0].toLongOrNull() ?: return null; val t = f[1].toLongOrNull() ?: return null; val a = f[2].toLongOrNull() ?: return null
        return if (t > 0 && u >= 0) Triple(u, t, a) else null
    }

    /** Windows "{0:0.#}": at most one decimal, no trailing ".0". */
    private fun fmt(v: Double): String {
        val s = String.format(Locale.US, "%.1f", v)
        return if (s.endsWith(".0")) s.dropLast(2) else s
    }
}
