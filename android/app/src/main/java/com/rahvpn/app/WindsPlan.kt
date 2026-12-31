package com.rahvpn.app

import java.net.URLEncoder
import java.security.MessageDigest
import java.util.Locale

/**
 * Windscribe in-app account (free and paid), pure logic only: no Android API, no network, no disk,
 * so WindsPlanTest runs on the JVM. Network/disk/UI live in WindsNet / MainActivity.
 *
 * Owner decision 2026-12-31 (supersedes the official-app-only free route of 66e5935): RahVPN acts
 * like the official Windscribe app for a free account — the user signs in inside RahVPN with their
 * own username/password (+ 2FA code and the ASCII captcha when Windscribe asks), the session is
 * kept in SecureStore, and WireGuard configs for the servers the account is allowed to use are
 * built on-device (X25519 key pair generated here, only the public key is sent) and stored through
 * WgStore, so the existing Windscribe method connects with them. The paid config-generator page
 * stays as the other route. The password is used for the login call only: never stored, never
 * logged ([redact] masks it and every token if a body ever reaches a log).
 *
 * API (api.windscribe.com, the official clients' API): form-encoded calls carrying
 * platform/app_version, the session as a Bearer token, and on the credential-issuing calls a
 * secure_token + secure_token_sig pair (sha256 of token + the public wsnet signature constant).
 * Response parsing is deliberately tolerant of field-spelling variants (data wrapper or root,
 * snake_case or camelCase, 1/0 or boolean): a shape the official client would accept must not
 * read as "no servers" here.
 */
object WindsPlan {
    const val API = "https://api.windscribe.com"
    const val PLATFORM = "android"
    /** A real official Android client version; the API gates on platform/app_version being present and sane. */
    const val APP_VERSION = "3.80.1575"

    // Error codes (Err.Winds* mirror these; E215-E220, after Veilora E210-E214)
    const val LOGIN = "E215"; const val CAPTCHA = "E216"; const val QUOTA = "E217"
    const val NO_SERVER = "E218"; const val API_DOWN = "E219"; const val CONFIG = "E220"

    fun text(code: String): String = when (code) {
        LOGIN -> "نام کاربری یا رمز Windscribe درست نیست (یا ورود منقضی شده)"
        CAPTCHA -> "Windscribe کد کپچا یا تأیید دومرحله‌ای می‌خواهد"
        QUOTA -> "سهمیهٔ ماهانهٔ Windscribe تمام شده یا درخواست‌ها زیاد شده است"
        NO_SERVER -> "سرور مجاز Windscribe برای این حساب پیدا نشد"
        API_DOWN -> "API ‏Windscribe جواب نداد (فیلتر یا واسط قطع است)"
        CONFIG -> "کانفیگ Windscribe ساخته نشد"
        else -> "سرور Windscribe جواب درست نداد"
    }

    /** Public wsnet client signature constant (open-source official clients); signs secure_token only. */
    private const val SIG_CONSTANT = "952b4412f002315aa50751032fcaab03"

    /** secure_token_sig = sha256 hex of (session token + signature constant). Never log either side. */
    fun secureTokenSig(token: String): String =
        MessageDigest.getInstance("SHA-256").digest((token + SIG_CONSTANT).toByteArray(Charsets.UTF_8))
            .joinToString("") { "%02x".format(it) }

    // ── endpoints / forms ──
    fun apiUrl(path: String): String = API + "/" + path.trimStart('/')

    private fun enc(v: String): String = URLEncoder.encode(v, "UTF-8")

    /** Form body from ordered pairs; null/blank values are dropped (an absent optional beats an empty one). */
    fun form(pairs: List<Pair<String, String?>>): String =
        pairs.filter { !it.second.isNullOrEmpty() }.joinToString("&") { enc(it.first) + "=" + enc(it.second!!) }

    private fun common(): List<Pair<String, String?>> =
        listOf("platform" to PLATFORM, "app_version" to APP_VERSION)

    /** Query string every GET carries (never the token: that rides the Authorization header only). */
    fun commonQuery(): String = form(common())

    /**
     * Login form. Username is trimmed but NOT lowercased (Windscribe usernames are case-sensitive
     * in the official client); password is sent exactly as typed. 2FA / captcha fields appear only
     * when the user actually entered them, and a captcha id the server issued is echoed back.
     */
    fun loginForm(username: String, password: String, twoFa: String?, captchaSolution: String?, captchaId: String?): String =
        form(listOf(
            "username" to username.trim(), "password" to password,
            "2fa_code" to twoFa?.trim()?.takeIf { it.isNotEmpty() },
            "captcha_solution" to captchaSolution?.trim()?.takeIf { it.isNotEmpty() },
            "captcha_id" to captchaId?.trim()?.takeIf { it.isNotEmpty() }) + common())

    /** Credential-issuing calls (WgConfigs/init, ServerCredentials, ServerConfigs): secure_token pair + extras. */
    fun secureForm(token: String, extra: List<Pair<String, String?>> = emptyList()): String =
        form(extra + listOf("secure_token" to token, "secure_token_sig" to secureTokenSig(token)) + common())

    fun wgInitForm(token: String, publicKey: String): String =
        secureForm(token, listOf("wg_pubkey" to publicKey))

    fun serverConfigForm(token: String, hostname: String, port: Int): String =
        secureForm(token, listOf("protocol" to "openvpn", "hostname" to hostname, "port" to port.toString()))

    /** Local validation before any network call; null = send it. Persian, shown in the dialog. */
    fun signInError(username: String, password: String, twoFa: String?, captchaSolution: String?, captchaRequired: Boolean): String? = when {
        username.trim().isEmpty() -> "نام کاربری Windscribe را وارد کنید (ایمیل نیست؛ همان نام کاربری حساب)"
        username.trim().any { it.isWhitespace() } -> "نام کاربری Windscribe فاصله ندارد؛ بررسی کنید"
        password.isEmpty() -> "رمز Windscribe را وارد کنید"
        !twoFa.isNullOrBlank() && (twoFa.trim().length !in 6..8 || !twoFa.trim().all { it in '0'..'9' }) ->
            "کد دومرحله‌ای باید ۶ تا ۸ رقم باشد"
        captchaRequired && captchaSolution.isNullOrBlank() -> "حروف کپچا را وارد کنید"
        else -> null
    }

    // ── session ──
    class Session(
        val token: String, val username: String, val userId: Long, val premium: Boolean,
        val trafficUsed: Long, val trafficMax: Long, val locHash: String, val locRev: Long
    )

    /** Session from a login / Session-refresh body; [old] fills fields a refresh omits (token included). */
    fun parseSession(json: String?, old: Session? = null): Session? {
        val d = dataOf(json) ?: return null
        val token = strAny(d, "session_auth_hash", "sessionAuthHash", "auth_token", "token") ?: old?.token
        if (token.isNullOrEmpty()) return null
        return Session(
            token = token,
            username = strAny(d, "username", "user_name") ?: old?.username ?: "",
            userId = numAny(d, "user_id", "userId")?.toLong() ?: old?.userId ?: 0,
            premium = boolAny(d, "is_premium", "isPremium", "premium") ?: old?.premium ?: false,
            trafficUsed = numAny(d, "traffic_used", "trafficUsed")?.toLong() ?: old?.trafficUsed ?: 0,
            trafficMax = numAny(d, "traffic_max", "trafficMax")?.toLong() ?: old?.trafficMax ?: 0,
            locHash = strAny(d, "loc_hash", "locHash") ?: old?.locHash ?: "",
            locRev = numAny(d, "loc_rev", "locRev")?.toLong() ?: old?.locRev ?: 0)
    }

    /** Stored session (SecureStore value). The token is the only secret in it; no password, ever. */
    fun sessionStoreText(s: Session): String =
        "{\"token\":" + j(s.token) + ",\"username\":" + j(s.username) + ",\"user_id\":" + s.userId +
            ",\"premium\":" + s.premium + ",\"traffic_used\":" + s.trafficUsed +
            ",\"traffic_max\":" + s.trafficMax + ",\"loc_hash\":" + j(s.locHash) + ",\"loc_rev\":" + s.locRev + "}"

    fun parseSessionStore(text: String?): Session? {
        val r = root(text); val t = strAny(r, "token")
        if (t.isNullOrEmpty()) return null
        return Session(t, strAny(r, "username") ?: "", numAny(r, "user_id")?.toLong() ?: 0,
            boolAny(r, "premium") ?: false, numAny(r, "traffic_used")?.toLong() ?: 0,
            numAny(r, "traffic_max")?.toLong() ?: 0, strAny(r, "loc_hash") ?: "",
            numAny(r, "loc_rev")?.toLong() ?: 0)
    }

    /** Quota line for the account row; null = the server gave no traffic numbers yet. */
    fun quotaText(s: Session?): String? {
        if (s == null) return null
        if (s.trafficMax <= 0) return if (s.premium) "حساب پولی Windscribe — بدون سقف ترافیک" else null
        val gib = 1073741824.0
        val left = maxOf(0L, s.trafficMax - s.trafficUsed) / gib
        return "${fmt(left)} از ${fmt(s.trafficMax / gib)} گیگابایت Windscribe مانده" +
            (if (s.premium) " (پولی)" else " (رایگان)")
    }
    private fun fmt(v: Double): String {
        val s = String.format(Locale.US, "%.1f", v)
        return if (s.endsWith(".0")) s.dropLast(2) else s
    }

    fun accountLine(s: Session?): String =
        if (s == null) "وارد حساب Windscribe نشده‌اید"
        else "حساب Windscribe: ${s.username.ifEmpty { "—" }}" + if (s.premium) " (پولی)" else " (رایگان)"

    // ── login outcome / errors ──
    enum class OutcomeKind { Ok, NeedCaptcha, NeedTwoFa, Error }
    class Outcome(val kind: OutcomeKind, val session: Session? = null, val captcha: String? = null,
                  val captchaId: String? = null, val code: String = API_DOWN, val message: String = "")

    /**
     * Login response → outcome. A captcha challenge is recognised by the ASCII art field itself
     * (any spelling) or a captcha message; 2FA by its message — numeric error codes alone are
     * never the only trigger, they drift between API revisions.
     */
    fun loginOutcome(status: Int, json: String?): Outcome {
        val session = if (status in 200..299) parseSession(json) else null
        if (session != null) return Outcome(OutcomeKind.Ok, session = session)
        val captcha = captchaOf(json)
        val msg = errorMessage(json)
        val low = (msg ?: "").lowercase(Locale.ROOT)
        if (!captcha.isNullOrEmpty() || "captcha" in low)
            return Outcome(OutcomeKind.NeedCaptcha, captcha = captcha, captchaId = captchaIdOf(json),
                code = CAPTCHA, message = "Windscribe کپچا خواست؛ حروف تصویر متنی را وارد کنید و دوباره ورود را بزنید")
        if ("2fa" in low || "two-factor" in low || "two factor" in low || "authenticator" in low ||
            "verification code" in low)
            return Outcome(OutcomeKind.NeedTwoFa, code = CAPTCHA,
                message = "کد تأیید دومرحله‌ای Windscribe لازم است؛ کد برنامهٔ احراز هویت را وارد کنید")
        val code = statusError(status, json)
        return Outcome(OutcomeKind.Error, code = code,
            message = text(code) + (msg?.let { " ($it)" } ?: ""))
    }

    /** ASCII captcha art from any of the spellings the API has used; null = none issued. */
    fun captchaOf(json: String?): String? {
        for (o in listOf(root(json), dataOf(json), get(root(json), "error")))
            strRawAny(o, "captcha", "captcha_ascii", "ascii_captcha", "captcha_text", "captchaAscii")
                ?.takeIf { it.isNotBlank() }?.let { return it }
        return null
    }
    fun captchaIdOf(json: String?): String? {
        for (o in listOf(root(json), dataOf(json), get(root(json), "error")))
            strAny(o, "captcha_id", "captchaId", "captcha_token")?.let { return it }
        return null
    }

    /** Server error message (trimmed, capped, secrets masked); null = none. */
    fun errorMessage(json: String?): String? {
        for (o in listOf(root(json), get(root(json), "error"), dataOf(json))) {
            val m = strAny(o, "errorMessage", "error_message", "errorDescription", "message")?.trim()
            if (!m.isNullOrEmpty()) return redact(m).take(160)
        }
        return null
    }
    fun errorCode(json: String?): Long? {
        for (o in listOf(root(json), get(root(json), "error"), dataOf(json)))
            numAny(o, "errorCode", "error_code", "code")?.let { return it.toLong() }
        return null
    }

    /** HTTP status + body → our E21x code for non-login calls (and login's plain errors). */
    fun statusError(status: Int, json: String?): String {
        val low = (errorMessage(json) ?: "").lowercase(Locale.ROOT)
        return when {
            status == 401 || status == 403 -> LOGIN
            status == 429 -> QUOTA
            "captcha" in low || "2fa" in low || "two-factor" in low -> CAPTCHA
            "traffic" in low || "quota" in low || "limit" in low -> QUOTA
            "invalid" in low && ("username" in low || "password" in low || "credentials" in low) -> LOGIN
            else -> API_DOWN
        }
    }

    // ── locations / servers ──
    class Node(val hostname: String, val ips: List<String>, val weight: Int, val health: Int, val wgPubkey: String?)
    class Group(val id: Long, val city: String, val nick: String, val premiumOnly: Boolean,
                val wgPubkey: String?, val nodes: List<Node>)
    class Location(val id: Long, val name: String, val cc: String, val premiumOnly: Boolean, val groups: List<Group>)

    fun parseLocations(json: String?): List<Location> {
        val out = ArrayList<Location>()
        for (l in dataList(json)) {
            val cc = WgConfigPlan.countryCode(strAny(l, "country_code", "countryCode", "short_name", "code"))
                ?: continue
            val groups = ArrayList<Group>()
            for (g in arr(l, "groups")) {
                val gid = numAny(g, "id")?.toLong() ?: 0
                groups.add(Group(gid, strAny(g, "city") ?: "", strAny(g, "nick", "name") ?: "",
                    boolAny(g, "premium_only", "premiumOnly") ?: false,
                    strAny(g, "wg_pubkey", "wgPubkey", "wg_public_key"),
                    arr(g, "nodes").mapNotNull { parseNode(it) }))
            }
            if (groups.isNotEmpty())
                out.add(Location(numAny(l, "id")?.toLong() ?: 0, strAny(l, "name") ?: cc, cc,
                    boolAny(l, "premium_only", "premiumOnly") ?: false, groups))
        }
        return out
    }

    /** Inventory/servers/{groupId} body → that group's nodes (fresh IPs/health). */
    fun parseServers(json: String?): List<Node> = dataList(json).mapNotNull { parseNode(it) }

    private fun parseNode(o: Any?): Node? {
        val host = strAny(o, "hostname", "host")?.trim()?.lowercase(Locale.ROOT) ?: ""
        val ips = listOf("ip", "ip2", "ip3").mapNotNull { strAny(o, it)?.trim() }
            .filter { WgConfigPlan.isIp(it) }.distinct()
        if (host.isEmpty() && ips.isEmpty()) return null
        if (host.isNotEmpty() && WgConfigPlan.endpointOf("$host:443") == null && ips.isEmpty()) return null
        return Node(host, ips,
            numAny(o, "weight", "load")?.toInt() ?: 100,
            numAny(o, "health")?.toInt() ?: -1,
            strAny(o, "wg_pubkey", "wgPubkey", "wg_public_key"))
    }

    /**
     * Groups this account may actually use: premium-only locations/groups are out for a free
     * account (never silently built — the handshake would be refused), IR is never an exit.
     * The user's saved country pick comes first so a capped sync still covers it, then CC/city.
     */
    fun allowedGroups(locations: List<Location>, premium: Boolean, pick: String?): List<Pair<Location, Group>> {
        val want = WgConfigPlan.normalizePick(pick)
        return locations.filter { it.cc != "IR" && (premium || !it.premiumOnly) }
            .flatMap { l -> l.groups.filter { premium || !it.premiumOnly }.map { l to it } }
            .sortedWith(compareBy({ if (want.length == 2 && it.first.cc == want) 0 else 1 },
                { it.first.cc }, { it.second.city }))
    }

    /**
     * Endpoint variants for one group, best node first: lowest weight (load), healthiest on ties;
     * a node the API reports health 0 for is down and skipped (unknown health -1 is kept).
     * Up to two distinct endpoints (hostname, then an alternate IP / next node) so the engine
     * has a warm backup inside the same city. Each entry: (endpointHost, peerPublicKey).
     */
    fun endpoints(group: Group, servers: List<Node>?): List<Pair<String, String>> {
        val nodes = (if (!servers.isNullOrEmpty()) servers else group.nodes)
            .filter { it.health != 0 }
            .sortedWith(compareBy<Node> { it.weight }.thenByDescending { it.health })
        val out = ArrayList<Pair<String, String>>()
        for (n in nodes) {
            val pub = listOf(n.wgPubkey, group.wgPubkey).firstOrNull { WgConfigPlan.isKey(it) } ?: continue
            val hosts = (listOf(n.hostname).filter { it.isNotEmpty() } + n.ips).distinct()
            for (h in hosts) {
                if (WgConfigPlan.endpointOf("$h:443") == null) continue
                if (out.none { it.first == h }) out.add(h to pub)
                if (out.size >= 2) return out
            }
        }
        return out
    }

    // ── PortMap ──
    /** Protocol (lowercase) → ports, from PortMap's [{protocol, ports}] list (or a map spelling). */
    fun parsePortMap(json: String?): Map<String, List<Int>> {
        val out = LinkedHashMap<String, List<Int>>()
        for (e in dataList(json)) {
            val proto = strAny(e, "protocol", "name")?.lowercase(Locale.ROOT) ?: continue
            val ports = arr(e, "ports").mapNotNull { (it as? Double)?.toInt() }
                .filter { it in 1..65535 }.distinct()
            if (ports.isNotEmpty()) out[proto] = ports
        }
        if (out.isEmpty()) {
            val d = dataOf(json)
            for ((k, v) in obj(d).orEmpty()) {
                val ports = (v as? List<*>)?.mapNotNull { (it as? Double)?.toInt() }
                    ?.filter { it in 1..65535 }?.distinct().orEmpty()
                if (ports.isNotEmpty()) out[k.lowercase(Locale.ROOT)] = ports
            }
        }
        return out
    }

    /** Port choice on a filtered network: 443 first, then the other well-known holes, else first listed. */
    fun pickPort(ports: List<Int>?, fallback: Int = 443): Int {
        if (ports.isNullOrEmpty()) return fallback
        for (want in listOf(443, 80, 53, 123, 1194)) if (want in ports) return want
        return ports.first()
    }
    fun wgPort(map: Map<String, List<Int>>): Int =
        pickPort(map["wireguard"] ?: map["wg"] ?: map["udp"])
    fun ovpnPort(map: Map<String, List<Int>>): Int =
        pickPort(map["udp"] ?: map["openvpn"] ?: map["openvpn_udp"])

    // ── WgConfigs/init + config building ──
    class WgInit(val addresses: List<String>, val dns: List<String>, val presharedKey: String?)

    /**
     * WgConfigs/init body → interface addresses/DNS for the on-device key pair. Structured paths
     * first (config.Interface.Address …), then the flat wg_address spelling; a bare IP gains its
     * host prefix. Null = nothing usable (the sync must fail loudly, not build a broken config).
     */
    fun parseWgInit(json: String?): WgInit? {
        val d = dataOf(json) ?: return null
        val cfg = get(d, "config")
        val iface = get(cfg, "Interface") ?: get(d, "Interface") ?: get(cfg, "interface")
        val addrText = listOf(
            strAny(iface, "Address", "address"), strAny(d, "wg_address", "address", "interface_address"),
            strAny(cfg, "address", "wg_address")).firstOrNull { !it.isNullOrBlank() }
        val addresses = splitList(addrText).mapNotNull { normalizeAddress(it) }.distinct()
        if (addresses.isEmpty()) return null
        val dnsText = listOf(strAny(iface, "DNS", "dns"), strAny(d, "wg_dns", "dns"),
            strAny(cfg, "dns", "wg_dns")).firstOrNull { !it.isNullOrBlank() }
        val dns = splitList(dnsText).filter { WgConfigPlan.isIp(it) }.distinct()
        val peer = get(cfg, "Peer") ?: get(d, "Peer")
        val psk = listOf(strAny(peer, "PresharedKey", "preshared_key"),
            strAny(d, "wg_psk", "preshared_key", "psk"), strAny(cfg, "psk", "preshared_key"))
            .firstOrNull { WgConfigPlan.isKey(it) }
        return WgInit(addresses, dns, psk)
    }

    private fun splitList(s: String?): List<String> =
        (s ?: "").split(',', ' ', ';').map { it.trim() }.filter { it.isNotEmpty() }

    /** "100.64.0.2" → "100.64.0.2/32", "fd00::2" → "fd00::2/128", a real CIDR stays; junk → null. */
    fun normalizeAddress(s: String): String? {
        val v = s.trim()
        if (WgConfigPlan.isCidr(v)) return v
        return when {
            WgConfigPlan.isIpv4(v) -> "$v/32"
            WgConfigPlan.isIpv6(v) -> "$v/128"
            else -> null
        }
    }

    /**
     * One WireGuard .conf text for an allowed server, in exactly the shape WgConfigPlan.parse
     * accepts (full tunnel, single peer, no scripts). The private key is the on-device one;
     * only its public half was ever sent to WgConfigs/init.
     */
    fun wgConfigText(privateKey: String, init: WgInit, endpointHost: String, port: Int,
                     peerPubkey: String, cc: String, city: String): String? {
        if (!WgConfigPlan.isKey(privateKey) || !WgConfigPlan.isKey(peerPubkey)) return null
        if (init.addresses.isEmpty() || port !in 1..65535) return null
        if (WgConfigPlan.endpointOf("$endpointHost:$port") == null) return null
        val hasV6 = init.addresses.any { WgConfigPlan.isIpv6(it.substringBefore('/')) }
        val sb = StringBuilder()
        sb.append("# Windscribe ").append(cc).append(' ').append(city.replace('\n', ' ')).append('\n')
        sb.append("[Interface]\nPrivateKey = ").append(privateKey).append('\n')
        sb.append("Address = ").append(init.addresses.joinToString(", ")).append('\n')
        if (init.dns.isNotEmpty()) sb.append("DNS = ").append(init.dns.joinToString(", ")).append('\n')
        sb.append("MTU = 1280\n[Peer]\nPublicKey = ").append(peerPubkey).append('\n')
        if (init.presharedKey != null) sb.append("PresharedKey = ").append(init.presharedKey).append('\n')
        sb.append("AllowedIPs = 0.0.0.0/0").append(if (hasV6) ", ::/0" else "").append('\n')
        sb.append("Endpoint = ").append(endpointHost).append(':').append(port).append('\n')
        sb.append("PersistentKeepalive = 25\n")
        return sb.toString()
    }

    /**
     * Every usable WireGuard import for the allowed groups (best endpoints per group, capped),
     * each one re-checked through WgConfigPlan.parse so nothing unusable reaches WgStore.
     * [serversByGroup] carries the Inventory/servers refresh; a missing group falls back to the
     * nodes embedded in Inventory/locations.
     */
    fun buildWgImports(locations: List<Location>, serversByGroup: Map<Long, List<Node>>,
                       premium: Boolean, pick: String?, privateKey: String, init: WgInit,
                       port: Int, fetchedAtSec: Long, cap: Int = 120): List<WgConfigPlan.Import> {
        val out = ArrayList<WgConfigPlan.Import>()
        for ((loc, group) in allowedGroups(locations, premium, pick)) {
            for ((host, pub) in endpoints(group, serversByGroup[group.id])) {
                val name = "Windscribe ${loc.cc} ${group.city}".trim()
                val text = wgConfigText(privateKey, init, host, port, pub, loc.cc, group.city) ?: continue
                val imp = WgConfigPlan.Import(text, name, loc.cc, fetchedAtSec, 0)
                if (WgConfigPlan.parse(text, WgConfigPlan.Source.Windscribe, name, loc.cc, fetchedAtSec).ok)
                    out.add(imp)
                if (out.size >= cap) return out
            }
        }
        return out
    }

    // ── ServerCredentials / ServerConfigs (OpenVPN) ──
    class OvpnCredentials(val username: String, val password: String)

    /** OpenVPN username/password the account was issued (stored encrypted, never logged). */
    fun parseCredentials(json: String?): OvpnCredentials? {
        val d = dataOf(json) ?: return null
        val u = strAny(d, "username", "user_name"); val p = strAny(d, "password")
        return if (!u.isNullOrEmpty() && !p.isNullOrEmpty()) OvpnCredentials(u, p) else null
    }
    fun credentialsStoreText(c: OvpnCredentials): String =
        "{\"username\":" + j(c.username) + ",\"password\":" + j(c.password) + "}"
    fun parseCredentialsStore(text: String?): OvpnCredentials? {
        val r = root(text); val u = strAny(r, "username"); val p = strAny(r, "password")
        return if (!u.isNullOrEmpty() && !p.isNullOrEmpty()) OvpnCredentials(u, p) else null
    }

    /** ServerConfigs body → the .ovpn text, only when it really is an OpenVPN client config. */
    fun parseServerConfig(json: String?): String? {
        val d = dataOf(json)
        val text = (d as? String) ?: strRawAny(d, "config", "openvpn", "ovpn", "file")
            ?: strAny(root(json), "config")
        return text?.takeIf { WgConfigPlan.looksOpenVpn(it) }
    }

    /**
     * OpenVPN targets: one best group per allowed country (the .ovpn store is the fallback handed
     * to the official OpenVPN app, so one per country is plenty), capped.
     */
    fun ovpnTargets(locations: List<Location>, premium: Boolean, pick: String?,
                    cap: Int = 15): List<Pair<Location, Group>> {
        val seen = HashSet<String>(); val out = ArrayList<Pair<Location, Group>>()
        for (lg in allowedGroups(locations, premium, pick)) {
            if (!seen.add(lg.first.cc)) continue
            out.add(lg)
            if (out.size >= cap) break
        }
        return out
    }

    // ── redaction ──
    private val SECRET_FORM = Regex("""(?i)\b(password|session_auth_hash|secure_token|secure_token_sig|captcha_solution|2fa_code)=[^&\s"']*""")
    private val SECRET_JSON = Regex("""(?i)("(?:password|session_auth_hash|secure_token|secure_token_sig|captcha_solution|2fa_code|token)"\s*:\s*")[^"]*(")""")

    /** Anything that might reach a log, with the password and every token masked. */
    fun redact(text: String?): String {
        if (text.isNullOrEmpty()) return ""
        var s = SECRET_FORM.replace(text) { it.groupValues[1] + "=***" }
        s = SECRET_JSON.replace(s) { it.groupValues[1] + "***" + it.groupValues[2] }
        return WgConfigPlan.redact(s)
    }

    // ── small pure helpers (MiniJson-backed; org.json is absent in JVM unit tests) ──
    @Suppress("UNCHECKED_CAST")
    private fun obj(o: Any?): Map<String, Any?>? = o as? Map<String, Any?>
    private fun get(o: Any?, k: String): Any? = obj(o)?.get(k)
    private fun arr(o: Any?, k: String): List<Any?> = get(o, k) as? List<Any?> ?: emptyList()
    private fun root(json: String?): Any? = MiniJson.parse((json ?: "").trim())
    /** The "data" payload when wrapped, else the root itself. */
    private fun dataOf(json: String?): Any? {
        val r = root(json)
        return get(r, "data") ?: r
    }
    private fun dataList(json: String?): List<Any?> {
        val d = dataOf(json)
        return (d as? List<Any?>) ?: arr(d, "locations").ifEmpty { arr(d, "servers") }
    }
    private fun strAny(o: Any?, vararg keys: String): String? {
        for (k in keys) (get(o, k) as? String)?.trim()?.takeIf { it.isNotEmpty() }?.let { return it }
        return null
    }
    /** Like [strAny] but untrimmed: ASCII captcha art is whitespace-significant. */
    private fun strRawAny(o: Any?, vararg keys: String): String? {
        for (k in keys) (get(o, k) as? String)?.takeIf { it.isNotEmpty() }?.let { return it }
        return null
    }
    private fun numAny(o: Any?, vararg keys: String): Double? {
        for (k in keys) {
            (get(o, k) as? Double)?.let { return it }
            (get(o, k) as? String)?.trim()?.toDoubleOrNull()?.let { return it }
        }
        return null
    }
    private fun boolAny(o: Any?, vararg keys: String): Boolean? {
        for (k in keys) when (val v = get(o, k)) {
            is Boolean -> return v
            is Double -> return v != 0.0
            is String -> when (v.trim().lowercase(Locale.ROOT)) {
                "1", "true", "yes" -> return true
                "0", "false", "no" -> return false
            }
        }
        return null
    }
    /** JSON string literal (null → ""). */
    fun j(v: String?): String {
        val sb = StringBuilder("\"")
        for (ch in v ?: "") when {
            ch == '"' || ch == '\\' -> sb.append('\\').append(ch)
            ch < ' ' -> sb.append("\\u").append(String.format(Locale.ROOT, "%04x", ch.code))
            else -> sb.append(ch)
        }
        return sb.append('"').toString()
    }
}
