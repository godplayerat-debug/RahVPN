package com.rahvpn.app

import java.security.MessageDigest

/**
 * 0.13.0: Windscribe / Proton VPN / «کانفیگ رایگان» as WireGuard methods, pure logic only (no Android API, no network,
 * no disk) so WgConfigPlanTest runs on the JVM. Conventions follow Windows FreeConfig.cs / GhostPlan.cs: parse → validate
 * → pick (country or fastest) → xray outbound, problems as plain strings, secrets never in a log line.
 *
 * Sign-in rule (owner, 2026-12-27): the user signs in with their own account on the provider's OFFICIAL site, opened
 * inside RahVPN ([Source.officialSite]); after that sign-in the app fetches/downloads that account's WireGuard country
 * configs from the official site, and importing a .conf file by hand is only the fallback. There is deliberately NO
 * hidden sign-in here and nothing that impersonates the official app or collects a password: this file only parses,
 * validates, ranks and redacts configs that already arrived by one of those two routes. The network/UI side lives
 * elsewhere; everything here is a pure function of its inputs (times are unix seconds passed in, never read).
 */
object WgConfigPlan {
    /** Refresh this long before a known expiry, so a config never dies mid-connection. */
    const val REFRESH_LEAD_SEC = 24L * 3600
    /** No expiry known: a fetched/imported config older than this is due for a refresh anyway (keys rotate). */
    const val MAX_AGE_SEC = 30L * 24 * 3600
    /** MTU when the config has none (GhostPlan/BpbWarp use 1280: safe on filtered/encapsulated paths). */
    const val DEFAULT_MTU = 1280
    const val DEFAULT_KEEPALIVE = 25
    /** field1 stability: floor — provider keepalive 0 let the NAT mapping die in 10-40 min. */
    const val MIN_KEEPALIVE = 15
    fun keepAlive(sec: Int?): Int = StabilityPlan.engineFixedSeconds(true, StabilityPlan.JITTER_MIN_SEC, StabilityPlan.JITTER_MAX_SEC) // user setting applied by caller via keepAlive(sec, engineSec)
    fun keepAlive(sec: Int?, engineSec: Int): Int = engineSec
    /** Country pick values, same as GhostPlan: "" = auto, "FAST" = fastest anywhere, else a country code. */
    const val AUTO_PICK = ""
    const val FASTEST_PICK = "FAST"
    /** Warm backups next to the pick, like FreeConfig.Backups. */
    const val BACKUPS = 3

    enum class Source(val id: String, val officialSite: String?, val countryKey: String) {
        Windscribe("windscribe", "https://windscribe.com", "windscribe.country"),
        Proton("proton", "https://protonvpn.com", "proton.country"),
        /** «کانفیگ رایگان»: a WireGuard .conf the user got themselves; no account, no official site. */
        Free("free", null, "freewg.country");

        companion object {
            fun of(id: String?): Source = values().firstOrNull { it.id == (id ?: "").trim().lowercase() } ?: Free
        }
    }

    class Peer(
        val publicKey: String, val presharedKey: String?, val allowedIps: List<String>,
        val endpointHost: String, val endpointPort: Int, val keepAliveSec: Int?
    )

    class Config(
        val source: Source, val name: String, val country: String?,
        val privateKey: String, val addresses: List<String>, val dns: List<String>, val mtu: Int?,
        val peers: List<Peer>, val fetchedAtSec: Long, val expiresAtSec: Long
    ) {
        val endpointHost: String get() = peers.firstOrNull()?.endpointHost ?: ""
        val endpointPort: Int get() = peers.firstOrNull()?.endpointPort ?: 0
        /** Stable, non-secret id (FreeConfig.KeyOf idea): source + endpoint + peer public key. Safe to log/store. */
        val id: String by lazy {
            val s = source.id + "|" + endpointHost.lowercase() + ":" + endpointPort + "|" + (peers.firstOrNull()?.publicKey ?: "")
            MessageDigest.getInstance("SHA-256").digest(s.toByteArray(Charsets.UTF_8))
                .take(8).joinToString("") { "%02x".format(it) }
        }
    }

    /** [config] is present when the text was structurally a config; it is usable only when [problems] is empty. */
    class Result(val config: Config?, val problems: List<String>) {
        val ok: Boolean get() = config != null && problems.isEmpty()
    }

    /** One fetched/imported file: its text plus what the fetch/import knew about it (file name, country, times). */
    class Import(
        val text: String, val name: String = "", val country: String = "",
        val fetchedAtSec: Long = 0, val expiresAtSec: Long = 0
    )

    // ───── country ─────
    // ISO 3166-1 alpha-2, so a hint from the official fetch is accepted for any real country, not only FreeConfig's list.
    private val ISO = ("AD AE AF AG AI AL AM AO AQ AR AS AT AU AW AX AZ BA BB BD BE BF BG BH BI BJ BL BM BN BO BQ BR BS BT BV BW BY BZ " +
        "CA CC CD CF CG CH CI CK CL CM CN CO CR CU CV CW CX CY CZ DE DJ DK DM DO DZ EC EE EG EH ER ES ET FI FJ FK FM FO FR GA GB GD GE GF GG GH GI GL GM GN GP GQ GR GS GT GU GW GY " +
        "HK HM HN HR HT HU ID IE IL IM IN IO IQ IR IS IT JE JM JO JP KE KG KH KI KM KN KP KR KW KY KZ LA LB LC LI LK LR LS LT LU LV LY MA MC MD ME MF MG MH MK ML MM MN MO MP MQ MR MS MT MU MV MW MX MY MZ " +
        "NA NC NE NF NG NI NL NO NP NR NU NZ OM PA PE PF PG PH PK PL PM PN PR PS PT PW PY QA RE RO RS RU RW SA SB SC SD SE SG SH SI SJ SK SL SM SN SO SR SS ST SV SX SY SZ " +
        "TC TD TF TG TH TJ TK TL TM TN TO TR TT TV TW TZ UA UG UM US UY UZ VA VC VE VG VI VN VU WF WS YE YT ZA ZM ZW").split(' ').toSet()
    /** Country names as they appear in file names / server names (FreeConfig.Countries file names + provider wording). */
    private val NAMES = mapOf(
        "germany" to "DE", "netherlands" to "NL", "holland" to "NL", "france" to "FR", "switzerland" to "CH",
        "canada" to "CA", "japan" to "JP", "romania" to "RO", "norway" to "NO", "poland" to "PL", "finland" to "FI",
        "sweden" to "SE", "spain" to "ES", "italy" to "IT", "austria" to "AT", "belgium" to "BE", "denmark" to "DK",
        "ireland" to "IE", "iceland" to "IS", "czechia" to "CZ", "czech" to "CZ", "hungary" to "HU", "portugal" to "PT",
        "greece" to "GR", "turkey" to "TR", "singapore" to "SG", "australia" to "AU", "korea" to "KR", "hongkong" to "HK",
        "kingdom" to "GB", "britain" to "GB", "england" to "GB", "states" to "US", "america" to "US", "emirates" to "AE",
        "zealand" to "NZ", "luxembourg" to "LU", "latvia" to "LV", "lithuania" to "LT", "estonia" to "EE",
        "bulgaria" to "BG", "croatia" to "HR", "slovakia" to "SK", "slovenia" to "SI", "ukraine" to "UA",
        "moldova" to "MD", "serbia" to "RS", "albania" to "AL", "mexico" to "MX", "brazil" to "BR", "india" to "IN",
        "indonesia" to "ID", "philippines" to "PH", "thailand" to "TH", "vietnam" to "VN", "taiwan" to "TW",
        "kazakhstan" to "KZ", "georgia" to "GE", "armenia" to "AM", "azerbaijan" to "AZ"
    )
    /** City / airport tokens providers put in endpoint hosts and file names (fra, ams, zrh, …). */
    private val CITIES = mapOf(
        "frankfurt" to "DE", "berlin" to "DE", "munich" to "DE", "fra" to "DE", "ber" to "DE", "muc" to "DE",
        "amsterdam" to "NL", "ams" to "NL", "zurich" to "CH", "zrh" to "CH", "paris" to "FR", "cdg" to "FR",
        "london" to "GB", "lhr" to "GB", "lon" to "GB", "vienna" to "AT", "vie" to "AT", "brussels" to "BE", "bru" to "BE",
        "copenhagen" to "DK", "cph" to "DK", "dublin" to "IE", "dub" to "IE", "helsinki" to "FI", "hel" to "FI",
        "stockholm" to "SE", "sto" to "SE", "madrid" to "ES", "mad" to "ES", "milan" to "IT", "mil" to "IT",
        "warsaw" to "PL", "waw" to "PL", "prague" to "CZ", "prg" to "CZ", "budapest" to "HU", "bud" to "HU",
        "lisbon" to "PT", "lis" to "PT", "athens" to "GR", "ath" to "GR", "istanbul" to "TR", "ist" to "TR",
        "oslo" to "NO", "osl" to "NO", "bucharest" to "RO", "otp" to "RO", "buc" to "RO", "riga" to "LV", "rix" to "LV",
        "tallinn" to "EE", "tll" to "EE", "vilnius" to "LT", "vno" to "LT", "sofia" to "BG", "sof" to "BG",
        "zagreb" to "HR", "zag" to "HR", "tokyo" to "JP", "nrt" to "JP", "tyo" to "JP", "osaka" to "JP",
        "seoul" to "KR", "icn" to "KR", "sydney" to "AU", "syd" to "AU", "auckland" to "NZ", "akl" to "NZ",
        "toronto" to "CA", "yyz" to "CA", "vancouver" to "CA", "yvr" to "CA", "montreal" to "CA", "yul" to "CA",
        "chicago" to "US", "ord" to "US", "dallas" to "US", "dal" to "US", "miami" to "US", "mia" to "US",
        "seattle" to "US", "sea" to "US", "denver" to "US", "den" to "US", "atlanta" to "US", "atl" to "US",
        "singapore" to "SG", "sin" to "SG"
    )

    /** A real country code in upper case ("UK" → "GB", as in Plan's wg-nat64-uk), or null. */
    fun countryCode(saved: String?): String? {
        val c = (saved ?: "").trim().uppercase()
        val v = if (c == "UK") "GB" else c
        return if (v in ISO) v else null
    }

    /** Saved pick → "" (auto), "FAST", or a country code; anything else is auto (FreeConfig.Country / GhostPlan rule). */
    fun normalizePick(saved: String?): String {
        val c = (saved ?: "").trim().uppercase()
        return if (c == FASTEST_PICK) FASTEST_PICK else countryCode(c) ?: AUTO_PICK
    }

    /**
     * Country of a config, best evidence first: the fetch/import hint, then the file/server name, then config comments,
     * then the endpoint host (labels like de-fra-…, city tokens; the TLD label is never read, so "….io" is not a country).
     * A two-letter token in a name/comment counts only when written in upper case (DE, NL): "my-config" is not Malaysia.
     */
    fun countryOf(hint: String?, name: String?, comments: List<String>, endpointHost: String?): String? {
        countryCode(hint)?.let { return it }
        for (text in listOf(name ?: "") + comments) {
            val tokens = text.split(Regex("[^A-Za-z]+")).filter { it.isNotEmpty() }
            for (t in tokens) NAMES[t.lowercase()]?.let { return it }          // names first: "MADE IN GERMANY" is DE
            for (t in tokens) CITIES[t.lowercase()]?.let { return it }
            for (t in tokens) if (t.length == 2 && t == t.uppercase()) countryCode(t)?.let { return it }
        }
        val host = (endpointHost ?: "").trim().trim('[', ']')
        if (host.isNotEmpty() && !isIp(host)) {
            val labels = host.split('.').dropLast(1)                            // last label is the TLD, never a country
            val tokens = labels.flatMap { it.split('-', '_') }.filter { it.isNotEmpty() }
            for (t in tokens) {
                val bare = t.lowercase().trimEnd { it in '0'..'9' }             // de1 / fra2 → de / fra
                if (bare.length == 2) countryCode(bare)?.let { return it }
                CITIES[bare]?.let { return it }
                NAMES[bare]?.let { return it }
            }
        }
        return null
    }

    // ───── keys / addresses ─────
    /** A WireGuard key: base64 of exactly 32 bytes (44 chars, one '=' pad). Decoded by hand: java.util.Base64 is API 26+. */
    fun isKey(s: String?): Boolean {
        if (s == null || s.length != 44 || !s.endsWith("=") || s[42] == '=') return false
        var acc = 0; var bits = 0; var bytes = 0
        for (i in 0 until 43) {
            val v = b64Value(s[i]); if (v < 0) return false
            acc = (acc shl 6) or v; bits += 6
            if (bits >= 8) { bits -= 8; bytes++ }
        }
        return bytes == 32
    }
    private fun b64Value(c: Char): Int = when (c) {
        in 'A'..'Z' -> c - 'A'; in 'a'..'z' -> c - 'a' + 26; in '0'..'9' -> c - '0' + 52
        '+' -> 62; '/' -> 63; else -> -1
    }

    fun isIpv4(s: String): Boolean {
        val p = s.split('.'); if (p.size != 4) return false
        return p.all { it.isNotEmpty() && it.length <= 3 && it.all { c -> c in '0'..'9' } && (it.length == 1 || it[0] != '0') && it.toInt() <= 255 }
    }
    fun isIpv6(s: String): Boolean {
        if (s.isEmpty() || s.count { it == ':' } < 2) return false
        val halves = s.split("::"); if (halves.size > 2) return false
        var groups = 0
        for (half in halves) {
            if (half.isEmpty()) continue
            for (g in half.split(':')) {
                if (g.contains('.')) { if (!isIpv4(g)) return false; groups += 2 }
                else { if (g.isEmpty() || g.length > 4 || !g.all { it in '0'..'9' || it in 'a'..'f' || it in 'A'..'F' }) return false; groups++ }
            }
        }
        return if (halves.size == 2) groups < 8 else groups == 8
    }
    fun isIp(s: String) = isIpv4(s) || isIpv6(s)

    /** "10.0.0.2/32" / "fd00::2/128" → true. A bare address (no prefix) is not a config address. */
    fun isCidr(s: String): Boolean {
        val slash = s.lastIndexOf('/'); if (slash <= 0) return false
        val addr = s.substring(0, slash); val prefix = s.substring(slash + 1)
        if (prefix.isEmpty() || !prefix.all { it in '0'..'9' }) return false
        val n = prefix.toIntOrNull() ?: return false
        return if (isIpv4(addr)) n in 0..32 else if (isIpv6(addr)) n in 0..128 else false
    }

    /** 0.0.0.0/0 (v6=false) or ::/0 in any spelling ("0.0.0.0/00", "0:0:0:0:0:0:0:0/0"). */
    private fun isDefaultRoute(cidr: String, v6: Boolean): Boolean {
        if (!isCidr(cidr) || cidr.substringAfterLast('/').toInt() != 0) return false
        val addr = cidr.substringBeforeLast('/')
        return if (v6) isIpv6(addr) && addr.replace(":", "").trim('0').isEmpty() else addr == "0.0.0.0"
    }

    private fun isHost(s: String): Boolean {
        if (isIp(s)) return true
        if (s.isEmpty() || s.length > 253 || s.startsWith(".") || s.endsWith(".") || s.contains("..")) return false
        return s.split('.').all { l ->
            l.isNotEmpty() && l.length <= 63 && !l.startsWith("-") && !l.endsWith("-") &&
                l.all { it in 'a'..'z' || it in 'A'..'Z' || it in '0'..'9' || it == '-' }
        }
    }

    /** "host:port" / "[v6]:port" → (host, port), or null. */
    fun endpointOf(s: String?): Pair<String, Int>? {
        val v = (s ?: "").trim(); if (v.isEmpty()) return null
        val host: String; val portText: String
        if (v.startsWith("[")) {
            val close = v.indexOf(']'); if (close <= 1 || close + 1 >= v.length || v[close + 1] != ':') return null
            host = v.substring(1, close); portText = v.substring(close + 2)
            if (!isIpv6(host)) return null
        } else {
            val c = v.lastIndexOf(':'); if (c <= 0) return null
            host = v.substring(0, c); portText = v.substring(c + 1)
            if (!isHost(host)) return null
        }
        if (portText.isEmpty() || !portText.all { it in '0'..'9' }) return null
        val port = portText.toIntOrNull() ?: return null
        return if (port in 1..65535) host to port else null
    }

    /** Field 2026-12-31: Proton server-list Download serves OpenVPN (.ovpn, first line "client"),
     *  not WireGuard. Detect that shape; a text with [Interface] is never OpenVPN here. */
    fun looksOpenVpn(text: String?): Boolean {
        if (text.isNullOrBlank()) return false
        var client = false; var marker = false
        for (raw in text.removePrefix("\uFEFF").split('\n')) {
            val line = raw.trim().trimEnd('\r').lowercase()
            if (line.isEmpty() || line.startsWith("#") || line.startsWith(";")) continue
            if (line == "[interface]") return false
            if (line == "client") client = true
            else if (line.startsWith("dev tun") || line.startsWith("dev tap") || line.startsWith("remote ") ||
                line.startsWith("proto ") || line == "<ca>" || line.startsWith("auth-user-pass")) marker = true
        }
        return client && marker
    }

    /** Parsed OpenVPN client config (.ovpn server-list download). No OpenVPN engine in RahVPN
     *  (xray/sing-box cannot speak it; Stealth/WG-TCP/IKEv2 need the official client): captured,
     *  stored encrypted, handed to the official OpenVPN app — never misparsed as WireGuard. */
    class OvpnConfig(val name: String, val remoteHost: String, val remotePort: Int, val proto: String,
                     val authUserPass: Boolean, val hasCa: Boolean) {
        val id: String get() = remoteHost.lowercase() + ":" + remotePort + "/" + proto
    }
    fun parseOvpn(text: String?, nameHint: String = ""): OvpnConfig? {
        if (!looksOpenVpn(text)) return null
        var host: String? = null; var port = 1194; var proto = "udp"; var auth = false; var ca = false
        for (raw in text!!.removePrefix("\uFEFF").split('\n')) {
            val line = raw.trim().trimEnd('\r'); val low = line.lowercase()
            when {
                low.startsWith("remote ") -> {
                    val f = line.split(Regex("\\s+")).filter { it.isNotEmpty() }
                    if (f.size >= 2) host = f[1]
                    if (f.size >= 3) f[2].toIntOrNull()?.takeIf { it in 1..65535 }?.let { port = it }
                    if (f.size >= 4) proto = if (f[3].lowercase().startsWith("tcp")) "tcp" else "udp"
                }
                low.startsWith("proto ") -> proto = if (low.contains("tcp")) "tcp" else "udp"
                low.startsWith("auth-user-pass") -> auth = true
                low == "<ca>" -> ca = true
            }
        }
        val h = host ?: return null
        return OvpnConfig(cleanName(nameHint), h, port, proto, auth, ca)
    }
    fun ovpnSummary(c: OvpnConfig): String =
        "openvpn ${c.remoteHost}:${c.remotePort}/${c.proto} auth=" + if (c.authUserPass) "userpass" else "cert"

    // ───── parse / validate ─────
    /**
     * Parse one .conf. Unknown keys are ignored (providers add their own), a repeated key in a section is a problem,
     * and the result is usable only with no problems: a real key pair, interface addresses, DNS that are IPs, and every
     * peer a full-tunnel exit (AllowedIPs covering 0.0.0.0/0, and ::/0 when the interface has an IPv6 address) — a
     * split config would leak traffic outside the exit, so it is refused rather than silently used.
     */
    fun parse(text: String?, source: Source, nameHint: String = "", countryHint: String = "",
              fetchedAtSec: Long = 0, expiresAtSec: Long = 0): Result {
        val problems = ArrayList<String>()
        if (text.isNullOrBlank()) return Result(null, listOf("empty config"))
        val sections = ArrayList<Pair<String, LinkedHashMap<String, String>>>()
        val comments = ArrayList<String>()
        var current: LinkedHashMap<String, String>? = null
        for (rawLine in text.removePrefix("\uFEFF").split('\n')) {
            val line = rawLine.trim().trimEnd('\r')
            if (line.isEmpty()) continue
            if (line.startsWith("#") || line.startsWith(";")) { comments.add(line.drop(1).trim()); continue }
            if (line.startsWith("[") && line.endsWith("]")) {
                current = LinkedHashMap(); sections.add(line.substring(1, line.length - 1).trim().lowercase() to current); continue
            }
            val eq = line.indexOf('=')
            val section = current
            if (section == null || eq <= 0) { problems.add("bad line: " + redact(line).take(60)); continue }
            val key = line.substring(0, eq).trim().lowercase()
            var value = line.substring(eq + 1).trim()
            val hash = value.indexOf(" #"); if (hash >= 0) value = value.substring(0, hash).trim()   // inline comment
            if (section.put(key, value) != null) problems.add("duplicate $key")
        }
        val ifaces = sections.filter { it.first == "interface" }.map { it.second }
        val peerMaps = sections.filter { it.first == "peer" }.map { it.second }
        if (ifaces.size != 1) problems.add(if (ifaces.isEmpty()) "no [Interface]" else "more than one [Interface]")
        if (peerMaps.isEmpty()) problems.add("no [Peer]")
        if (peerMaps.size > 1) problems.add("more than one [Peer]")   // provider/free configs are single-peer; xray routes all via it
        if (ifaces.isEmpty() || peerMaps.isEmpty()) return Result(null, problems)
        val iface = ifaces[0]

        val privateKey = iface["privatekey"] ?: ""
        if (!isKey(privateKey)) problems.add("bad PrivateKey")
        val addresses = listOf(iface["address"]).filterNotNull().flatMap { it.split(',') }.map { it.trim() }.filter { it.isNotEmpty() }
        if (addresses.isEmpty()) problems.add("no Address")
        for (a in addresses) if (!isCidr(a)) problems.add("bad Address $a")
        val dns = listOf(iface["dns"]).filterNotNull().flatMap { it.split(',') }.map { it.trim() }.filter { it.isNotEmpty() }
        for (d in dns) if (!isIp(d)) problems.add("bad DNS $d")
        val mtuText = iface["mtu"]
        val mtu = mtuText?.toIntOrNull()
        if (mtuText != null && (mtu == null || mtu !in 576..9000)) problems.add("bad MTU $mtuText")
        for (script in listOf("preup", "postup", "predown", "postdown"))
            if (script in iface) problems.add("script key $script is not supported")   // an imported config must never run code
        val listen = iface["listenport"]
        if (listen != null && (listen.toIntOrNull() == null || listen.toInt() !in 0..65535)) problems.add("bad ListenPort $listen")

        val hasV6 = addresses.any { isIpv6(it.substringBefore('/')) }
        val peers = peerMaps.map { p ->
            val pub = p["publickey"] ?: ""
            if (!isKey(pub)) problems.add("bad PublicKey")
            val psk = p["presharedkey"]
            if (psk != null && !isKey(psk)) problems.add("bad PresharedKey")
            val allowed = listOf(p["allowedips"]).filterNotNull().flatMap { it.split(',') }.map { it.trim() }.filter { it.isNotEmpty() }
            if (allowed.isEmpty()) problems.add("no AllowedIPs")
            for (a in allowed) if (!isCidr(a)) problems.add("bad AllowedIPs $a")
            if (allowed.isNotEmpty() && allowed.none { isDefaultRoute(it, false) })
                problems.add("AllowedIPs is not a full tunnel (no 0.0.0.0/0)")
            if (hasV6 && allowed.isNotEmpty() && allowed.none { isDefaultRoute(it, true) })
                problems.add("AllowedIPs is not a full tunnel (no ::/0)")
            val ep = endpointOf(p["endpoint"])
            if (ep == null) problems.add("bad Endpoint " + redact(p["endpoint"] ?: "").take(60))
            val kaText = p["persistentkeepalive"]
            val ka = kaText?.toIntOrNull()
            if (kaText != null && (ka == null || ka !in 0..3600)) problems.add("bad PersistentKeepalive $kaText")
            Peer(pub, psk, allowed, ep?.first ?: "", ep?.second ?: 0, ka)
        }

        val name = cleanName(nameHint).ifEmpty { peers.firstOrNull()?.endpointHost ?: "" }
        val country = countryOf(countryHint, nameHint, comments, peers.firstOrNull()?.endpointHost)
        val expires = if (expiresAtSec > 0) expiresAtSec else expiryOf(comments)
        val config = Config(source, name, country, privateKey, addresses, dns, mtu, peers, fetchedAtSec, expires)
        return Result(config, problems)
    }

    /** File name → display name: no folder, no .conf, no path separators left to confuse a log or a settings file. */
    fun cleanName(nameHint: String?): String =
        (nameHint ?: "").substringAfterLast('/').substringAfterLast('\\')
            .removeSuffix(".conf").removeSuffix(".CONF").trim().take(80)

    /**
     * Every usable config of a fetch/import batch, duplicates removed by [Config.id] (the newest fetch of the same
     * server wins, so a rotated key replaces the old one), in input order. Unusable files are dropped, never repaired.
     */
    fun parseAll(imports: List<Import>, source: Source): List<Config> {
        val byId = LinkedHashMap<String, Config>()
        for (imp in imports) {
            val r = parse(imp.text, source, imp.name, imp.country, imp.fetchedAtSec, imp.expiresAtSec)
            val c = r.config ?: continue
            if (!r.ok) continue
            val old = byId[c.id]
            if (old == null || c.fetchedAtSec >= old.fetchedAtSec) byId[c.id] = c
        }
        return byId.values.toList()
    }

    /** "# Expires: 2027-01-31" / "# Valid until 2027-01-31" comment → that day 00:00 UTC in unix seconds, else 0. */
    fun expiryOf(comments: List<String>): Long {
        val date = Regex("""(20\d\d)-(\d\d)-(\d\d)""")
        for (c in comments) {
            val low = c.lowercase()
            if (!low.contains("expir") && !low.contains("valid until") && !low.contains("valid to")) continue
            val m = date.find(c) ?: continue
            val (y, mo, d) = m.destructured
            val days = daysFromCivil(y.toInt(), mo.toInt(), d.toInt()) ?: continue
            return days * 86400L
        }
        return 0
    }
    /** Days since 1970-01-01 (Howard Hinnant's civil algorithm); null for a date that does not exist. */
    private fun daysFromCivil(y0: Int, m: Int, d: Int): Long? {
        if (m !in 1..12 || d !in 1..31) return null
        val leap = (y0 % 4 == 0 && y0 % 100 != 0) || y0 % 400 == 0
        val monthDays = intArrayOf(31, if (leap) 29 else 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31)
        if (d > monthDays[m - 1]) return null
        val y = if (m <= 2) y0 - 1 else y0
        val era = Math.floorDiv(y, 400)
        val yoe = y - era * 400
        val mp = (m + 9) % 12
        val doy = (153 * mp + 2) / 5 + d - 1
        val doe = yoe * 365 + yoe / 4 - yoe / 100 + doy
        return era * 146097L + doe - 719468L
    }

    // ───── expiry / refresh ─────
    fun expired(c: Config, nowSec: Long): Boolean = c.expiresAtSec > 0 && nowSec >= c.expiresAtSec

    /**
     * Time to fetch fresh configs from the official site (or ask for a new import)? Yes when the expiry is within
     * [REFRESH_LEAD_SEC], when a config with no expiry is older than [MAX_AGE_SEC], and when its age is unknown
     * (fetchedAtSec 0 and no expiry: nothing proves it is still valid). A refresh-due config may still be used until
     * it actually expires; [expired] is the hard stop.
     */
    fun refreshDue(c: Config, nowSec: Long, leadSec: Long = REFRESH_LEAD_SEC): Boolean = when {
        c.expiresAtSec > 0 -> nowSec >= c.expiresAtSec - leadSec
        c.fetchedAtSec > 0 -> nowSec - c.fetchedAtSec >= MAX_AGE_SEC
        else -> true
    }
    /** Any config of the set due (or the set empty) → refresh the whole set; providers rotate country configs together. */
    fun refreshDue(configs: List<Config>, nowSec: Long): Boolean =
        configs.isEmpty() || configs.any { refreshDue(it, nowSec) }

    // ───── pick ─────
    /**
     * Usable configs in connect order for a pick ("", "FAST", or a country code): expired and Iranian-exit configs are
     * out (FreeConfig.ExitOk rule: an IR exit is no exit), a chosen country is matched exactly — never silently
     * replaced by another country — and measured configs ([rttMs] by [Config.id], handshake/probe ms from the caller)
     * come first, fastest first; unmeasured ones keep input order after them. First = the pick, next [BACKUPS] = warm
     * backups for the engine balancer, exactly like FreeConfig.EngineConfig.
     */
    fun ranked(configs: List<Config>, pick: String?, rttMs: Map<String, Int> = emptyMap(), nowSec: Long = 0): List<Config> {
        val want = normalizePick(pick)
        val usable = configs.filter { c ->
            c.peers.isNotEmpty() && c.country != "IR" && (nowSec <= 0 || !expired(c, nowSec)) &&
                (want == AUTO_PICK || want == FASTEST_PICK || c.country == want)
        }
        return usable.withIndex().sortedWith(compareBy(
            { rttMs[it.value.id]?.takeIf { ms -> ms >= 0 } ?: Int.MAX_VALUE },
            { it.index }
        )).map { it.value }
    }
    fun pick(configs: List<Config>, pick: String?, rttMs: Map<String, Int> = emptyMap(), nowSec: Long = 0): Config? =
        ranked(configs, pick, rttMs, nowSec).firstOrNull()

    /** Countries actually present (for the country picker beside the method), sorted; unknown-country configs add none. */
    fun countries(configs: List<Config>): List<String> =
        configs.mapNotNull { it.country }.filter { it != "IR" }.distinct().sorted()

    // ───── redaction / log summary ─────
    private val SECRET_LINE = Regex("""(?im)^(\s*(?:PrivateKey|PresharedKey|Password|Token|Secret)\s*=\s*).*$""")
    private val SECRET_JSON = Regex("""(?i)("(?:secretKey|privateKey|preSharedKey|presharedKey|password|token)"\s*:\s*")[^"]*(")""")
    private val BARE_KEY = Regex("""[A-Za-z0-9+/]{43}=""")
    private val SECRET_QUERY = Regex("""(?i)([?&](?:token|password|secret|key)=)[^&\s"']*""")

    /**
     * Anything that might reach a log, with secrets removed: PrivateKey/PresharedKey/password/token lines, the same
     * fields in JSON (an xray config), token= in a URL, and any bare WireGuard-shaped key (43 base64 chars + '='),
     * which also masks public keys — a log never needs one. Endpoints, countries and error text survive.
     */
    fun redact(text: String?): String {
        if (text.isNullOrEmpty()) return ""
        var s = SECRET_LINE.replace(text) { it.groupValues[1] + "***" }
        s = SECRET_JSON.replace(s) { it.groupValues[1] + "***" + it.groupValues[2] }
        s = SECRET_QUERY.replace(s) { it.groupValues[1] + "***" }
        s = BARE_KEY.replace(s, "***")
        return s
    }

    /** One log-safe line about a config: no keys, no addresses of the user, just where it exits. */
    fun summary(c: Config): String =
        c.source.id + " " + (c.country ?: "??") + " " + c.endpointHost + ":" + c.endpointPort +
            " mtu=" + (c.mtu ?: DEFAULT_MTU) + " dns=" + c.dns.size + " id=" + c.id

    // ───── xray ─────
    /** JSON string literal (FreeConfig.J). */
    fun j(s: String?): String {
        val sb = StringBuilder("\"")
        for (ch in s ?: "") sb.append(when (ch) {
            '"' -> "\\\""; '\\' -> "\\\\"; '\n' -> "\\n"; '\r' -> "\\r"; '\t' -> "\\t"
            else -> if (ch < ' ') "\\u%04x".format(ch.code) else ch.toString()
        })
        return sb.append('"').toString()
    }

    /**
     * Xray WireGuard outbound for a validated config (same shape as GhostPlan.WireGuardOutbound / BpbWarp.WgOutbound),
     * or null when the config is not usable. Contains the private key: hand it to the engine, never to a log
     * ([redact] masks it if it ever gets there). [uplinkPort] > 0 dials the peer through that SOCKS port — the
     * intermediate method (Psiphon/NAT64/free config) the provider sign-in and config fetch already used, since the
     * endpoint itself may be filtered — via proxySettings, like FreeConfig.Via.
     */
    fun xrayOutbound(c: Config?, tag: String, uplinkPort: Int = 0, engineKeepaliveSec: Int = StabilityPlan.JITTER_MIN_SEC): String? {
        if (c == null || c.peers.isEmpty() || !isKey(c.privateKey) || c.addresses.isEmpty()) return null
        if (c.peers.any { !isKey(it.publicKey) || it.endpointPort !in 1..65535 || it.endpointHost.isEmpty() }) return null
        val peers = c.peers.joinToString(",") { p ->
            "{\"publicKey\":" + j(p.publicKey) +
                (if (p.presharedKey != null) ",\"preSharedKey\":" + j(p.presharedKey) else "") +
                ",\"endpoint\":" + j(p.endpointHost + ":" + p.endpointPort) +
                ",\"keepAlive\":" + keepAlive(p.keepAliveSec, engineKeepaliveSec) + "}"
        }
        val outbound = "{\"protocol\":\"wireguard\",\"tag\":" + j(tag) + ",\"settings\":{\"secretKey\":" + j(c.privateKey) +
            ",\"address\":[" + c.addresses.joinToString(",") { j(it) } + "]" +
            ",\"peers\":[" + peers + "],\"mtu\":" + (c.mtu ?: DEFAULT_MTU) + ",\"noKernelTun\":true}}"
        return if (uplinkPort > 0)
            "{\"proxySettings\":{\"tag\":\"uplink\",\"transportLayer\":true}," + outbound.substring(1)
        else outbound
    }

    /**
     * Whole engine config: SOCKS on [port] → the WireGuard outbound (GhostPlan.XrayConfig shape), DNS from the
     * provider config when it has any (else 1.1.1.1), plus the uplink SOCKS outbound when [uplinkPort] > 0.
     * Null when the config or a port is unusable.
     */
    fun xrayConfig(c: Config?, port: Int, uplinkPort: Int = 0): String? {
        if (port !in 1..65535 || uplinkPort !in 0..65535 || uplinkPort == port) return null
        val outbound = xrayOutbound(c, c?.source?.id ?: "wg", uplinkPort) ?: return null
        val dns = c!!.dns.ifEmpty { listOf("1.1.1.1") }
        return "{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"}," +
            "\"dns\":{\"servers\":[" + dns.joinToString(",") { j(it) } + "],\"queryStrategy\":\"UseIPv4\"}," +
            "\"inbounds\":[{\"listen\":\"127.0.0.1\",\"port\":" + port + ",\"protocol\":\"socks\"," +
            "\"settings\":{\"udp\":true,\"auth\":\"noauth\"},\"tag\":\"socks-in\"}]," +
            "\"outbounds\":[" + outbound +
            (if (uplinkPort > 0) ",{\"protocol\":\"socks\",\"tag\":\"uplink\",\"settings\":{\"servers\":[{\"address\":\"127.0.0.1\",\"port\":" + uplinkPort + "}]}}" else "") +
            "]}"
    }
}
