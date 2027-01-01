package com.rahvpn.app

import android.content.Context
import java.math.BigInteger
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.Socket
import java.net.URL
import java.security.SecureRandom
import javax.net.ssl.SSLException
import javax.net.ssl.SSLSocketFactory
import java.util.Locale

/**
 * Network / disk side of «Ghostunnel» (GhostPlan is the pure pick/quota logic), ported from
 * Windows src/app/Rah/GhostNet.cs + the parts of GhostPlan.cs the Android GhostPlan does not
 * carry yet (API bodies, tokens, tunnel → xray, X25519 key pairs).
 *
 * The Ghostunnel API is filtered directly in Iran, so connect-time API calls always go through
 * the intermediate method's SOCKS uplink ([uplinkPort] > 0, via java.net.Proxy SOCKS — Android
 * needs no hand-rolled SOCKS like net48 did), even in [GhostPlan.DIRECT_REALITY] mode: only the
 * tunnel data is dialed directly there. uplinkPort = 0 means no intermediate could connect; API
 * calls then ride whatever system tunnel is up and the cached server list is the fallback.
 *
 * The password is used for the sign-in call only: never stored, never logged. Only the API
 * tokens are kept, in [SecureStore] (AndroidKeyStore AES-GCM, the DPAPI equivalent). The
 * WireGuard key pair is generated on-device per tunnel; the private key never leaves it.
 *
 * Every call here is BLOCKING network/disk work: call from a background thread, never the UI
 * thread. Failures that return null also set [lastErrorCode]/[lastError] for the UI/log.
 */
object GhostNet {
    /** Local SOCKS port the xray config listens on (Windows GhostPlan.Port). */
    const val PORT = 10885
    const val API = "https://api.ghostunnel.com"

    // Error codes (Windows GhostPlan; Android GhostPlan does not define them yet)
    const val LOGIN_NEEDED = "E187"
    const val QUOTA = "E188"
    const val DEVICE_LIMIT = "E189"
    const val NO_SERVER = "E190"
    const val API_DOWN = "E191"
    const val TRANSPORT_DOWN = "E192"
    const val PREMIUM = "E193"
    const val TWO_FACTOR = "E194"

    fun text(code: String): String = when (code) {
        LOGIN_NEEDED -> "ورود به حساب Ghostunnel لازم است (یا ورود منقضی شده)"
        QUOTA -> "سهمیهٔ ماهانهٔ Ghostunnel تمام شده است (رایگان: ۱۰ گیگابایت)"
        DEVICE_LIMIT -> "همهٔ اتصال‌های پلن Ghostunnel در حال استفاده‌اند"
        NO_SERVER -> "سرور Ghostunnel در دسترس نیست"
        API_DOWN -> "API ‏Ghostunnel جواب نداد (فیلتر یا واسط قطع است)"
        TRANSPORT_DOWN -> "اتصال Ghostunnel برقرار نشد"
        PREMIUM -> "این لوکیشن Ghostunnel پولی است"
        TWO_FACTOR -> "کد تأیید دومرحله‌ای Ghostunnel لازم است"
        else -> "سرور Ghostunnel جواب درست نداد"
    }

    /** API error code (the "code" field) + HTTP status → our E18x/E19x code. */
    fun statusError(status: Int, apiCode: String?): String = when (apiCode) {
        "invalid_credentials", "invalid_token", "refresh_token_reused", "device_required" -> LOGIN_NEEDED
        "two_factor_required", "two_factor_invalid" -> TWO_FACTOR
        "data_limit" -> QUOTA
        "device_limit" -> DEVICE_LIMIT
        "premium_location" -> PREMIUM
        "no_server_available", "connect_failed", "unsupported_transport" -> NO_SERVER
        else -> if (status == 401 || status == 403) LOGIN_NEEDED else if (status == 429) QUOTA else API_DOWN
    }

    private const val KEY_TOKENS = "ghost.tokens"
    private const val KEY_COUNTRIES = "ghost.countries"
    private const val KEY_SERVERS = "ghost.servers"
    private const val KEY_QUOTA = "ghost.quota"

    /** Items 5 / 7: servers whose tunnel failed this session (10 min) and the server the last [connectConfig] built. */
    val dead = GhostPlan.DeadServers()
    @Volatile var lastServerId = 0
    fun markDead(id: Int, why: String) {
        if (id <= 0) return
        dead.mark(id, nowSec())
        State.log("Ghostunnel: سرور $id ($why) تا ۱۰ دقیقه دوباره انتخاب نمی‌شود؛ سرور بعدی")
    }
    /** 2026-12-29 item 5: quota read once survives a restart (prefs, «used total unixSec»). */
    private fun keepQuota(ctx: Context, body: String?) {
        lastQuota = GhostPlan.quotaText(body)
        lastQuotaValues = GhostPlan.quotaValues(body)
        lastQuotaValues?.let { App.prefs(ctx).edit().putString(KEY_QUOTA, GhostPlan.quotaStoreText(it.first, it.second, nowSec())).apply() }
    }
    fun savedQuota(ctx: Context): String? = lastQuota ?: GhostPlan.parseQuotaStore(App.prefs(ctx).getString(KEY_QUOTA, null))
        ?.let { (u, t, _) -> lastQuotaValues = u to t; GhostPlan.quotaTextOf(u, t).also { q -> lastQuota = q } }
    /** 2026-12-29 item 5 (only SG/AU while disconnected): this run's list, else the cached one. */
    fun knownCountries(ctx: Context): List<Pair<String, String>> {
        if (lastCountries.isEmpty()) lastCountries = decodeCountries(App.prefs(ctx).getString(KEY_COUNTRIES, null))
        if (lastCountries.isEmpty()) lastCountries = GhostPlan.countries(App.prefs(ctx).getString(KEY_SERVERS, null))
        return lastCountries
    }

    /** Last quota line read from the subscription; null = none yet this run. */
    @Volatile var lastQuota: String? = null
        private set
    /** Last quota (used, total) in bytes; null = unknown. */
    @Volatile var lastQuotaValues: Pair<Long, Long>? = null
        private set
    /** Countries from the last server list read (code → sample city); empty = never read. */
    @Volatile var lastCountries: List<Pair<String, String>> = emptyList()
        private set
    /** Why the last null-returning call failed: an E18x/E19x code and a Persian line. */
    @Volatile var lastErrorCode: String? = null
        private set
    @Volatile var lastError: String? = null
        private set
    /** Title of the tunnel the last [connectConfig] built, e.g. "Ghostunnel sg1 (SG) • reality". */
    @Volatile var lastTitle: String? = null
        private set
    /** Peer IPv4 as "x/32" for TUN route exclusion (Windows PeerExclude); null = domain/IPv6/none. */
    @Volatile var lastPeerExclude: String? = null
        private set

    /** Debug 5b: corrupt/unreadable token store is not "signed out" (Windows LastStoreError parity). */
    @Volatile var lastStoreError: String? = null
        private set

    private val lock = Any()
    private fun nowSec() = System.currentTimeMillis() / 1000
    private fun fail(code: String, detail: String? = null): String {
        lastErrorCode = code
        lastError = "[$code] " + (detail ?: text(code))
        return lastError!!
    }

    /** Full exception for the log: type + message, never the type alone (ArgumentException taught us). */
    fun exceptionText(e: Exception): String =
        e.javaClass.simpleName + (e.message?.takeIf { it.isNotBlank() }?.let { ": " + it.take(200) } ?: "")

    // ── account (disk) ──
    fun signedIn(ctx: Context): Boolean = loadTokens(SecureStore(ctx)) != null

    fun signOut(ctx: Context) {
        synchronized(lock) { SecureStore(ctx).remove(KEY_TOKENS) } // explicit sign-out also recovers a corrupt store
        lastStoreError = null
        lastQuota = null; lastQuotaValues = null; App.prefs(ctx).edit().remove(KEY_QUOTA).apply()
    }

    class Tokens(val access: String, val refresh: String?, val device: String?)

    fun loadTokens(store: KeyValueStore): Tokens? {
        return try {
            val raw = store.get(KEY_TOKENS)
            val t = parseStore(raw)
            lastStoreError = if (store.isCorrupt(KEY_TOKENS) || (raw != null && t == null))
                "ذخیره‌گاه توکن Ghostunnel خوانا نیست؛ دست نخورد" else null // debug 5b: corrupt != absent
            t
        } catch (e: Exception) {
            lastStoreError = "ذخیره‌گاه توکن Ghostunnel خوانا نیست (" + e.javaClass.simpleName + ")؛ دست نخورد"
            null
        }
    }

    /** Debug 5b: false = existing store is corrupt/unreadable and was left untouched (never overwritten). */
    fun saveTokens(store: KeyValueStore, t: Tokens): Boolean {
        loadTokens(store) // re-check the on-disk store
        if (lastStoreError != null) return false // debug 5b: corrupt ghost store kept untouched
        store.put(KEY_TOKENS, storeText(t))
        return true
    }

    fun storeText(t: Tokens): String =
        "{\"access\":" + j(t.access) + ",\"refresh\":" + j(t.refresh) + ",\"device\":" + j(t.device) + "}"

    fun parseStore(text: String?): Tokens? {
        val r = root(text); val a = s(r, "access")
        return if (a.isNullOrEmpty()) null else Tokens(a, s(r, "refresh"), s(r, "device"))
    }

    // ── transport / country prefs (ghost.transport / ghost.country) ──
    fun transport(ctx: Context): String =
        GhostPlan.normalizeTransport(try { App.prefs(ctx).getString(GhostPlan.TRANSPORT_KEY, null) } catch (_: Exception) { null })

    fun setTransport(ctx: Context, pref: String?) {
        App.prefs(ctx).edit().putString(GhostPlan.TRANSPORT_KEY, GhostPlan.normalizeTransport(pref)).apply()
    }

    /** Saved country pick: "" (auto), "FAST", or a country code from the server list. */
    fun country(ctx: Context): String =
        WgConfigPlan.normalizePick(try { App.prefs(ctx).getString(GhostPlan.COUNTRY_KEY, null) } catch (_: Exception) { null })

    fun setCountry(ctx: Context, pick: String?) {
        App.prefs(ctx).edit()
            .putString(GhostPlan.COUNTRY_KEY, (pick ?: "").trim().uppercase(Locale.ROOT)).apply()
    }

    // ── sign-in ──
    /**
     * Sign in with email/password (+ OTP when two-factor is on) and register this device.
     * The password is sent once and never stored. [uplinkPort] > 0 sends the calls through that
     * SOCKS uplink; 0 = direct (rides the system tunnel — sign in while RahVPN or another
     * foreign-exit VPN is connected, the API is filtered directly in Iran).
     * Null = signed in; otherwise a Persian error line. Blocking network work.
     */
    fun signIn(ctx: Context, email: String, password: String, otp: String?, uplinkPort: Int = 0): String? {
        val uplink = effectiveUplink(uplinkPort, State.socksPort)
        return try {
            val r = call("POST", "/v1/auth", authBody(email, password, otp), null, uplink)
            val tok = parseTokens(r.body)
            if (r.status != 200 || tok == null) {
                val code = statusError(r.status, apiCode(r.body))
                return fail(code, signInError(r.status, r.body) +
                    if (code == API_DOWN && uplink == 0) " — اول RahVPN یا یک VPN با خروجی غیرایرانی را وصل کنید" else "")
            }
            val d = call("POST", "/v1/devices", deviceBody(VERSION), tok.access, uplink)
            val dev = parseTokens(d.body, tok.refresh) ?: tok
            val withDevice = Tokens(dev.access, dev.refresh, deviceUuid(d.body) ?: dev.device)
            if (d.status != 201 && d.status != 200)
                return fail(statusError(d.status, apiCode(d.body)),
                    "ثبت دستگاه Ghostunnel انجام نشد (HTTP " + d.status + ")")
            val saved = synchronized(lock) { saveTokens(SecureStore(ctx), withDevice) }
            if (!saved) return fail(LOGIN_NEEDED, (lastStoreError ?: "ذخیره‌گاه توکن Ghostunnel خوانا نیست") +
                " — اول از حساب Ghostunnel «خروج» بزنید تا ذخیره‌گاه خراب پاک شود، بعد دوباره وارد شوید")
            lastErrorCode = null; lastError = null
            null
        } catch (e: Exception) {
            fail(API_DOWN, text(API_DOWN) + " (" + exceptionText(e) + ")" +
                if (uplink == 0) " — اول RahVPN یا یک VPN با خروجی غیرایرانی را وصل کنید" else "")
        }
    }

    // ── quota / countries ──
    /**
     * Current quota line ("X از Y گیگابایت Ghostunnel مانده …") read through the uplink
     * (0 = direct/system tunnel); null = unknown / signed out ([lastError] says why when known).
     * Blocking network work.
     */
    fun quota(ctx: Context, uplinkPort: Int = 0): String? {
        quotaValues(ctx, uplinkPort) ?: return null
        return lastQuota
    }

    /** Current quota (used, total) in bytes; null = unknown / signed out. Blocking network work. */
    fun quotaValues(ctx: Context, uplinkPort: Int = 0): Pair<Long, Long>? {
        val uplink = effectiveUplink(uplinkPort, State.socksPort)
        return try {
            val tok = fresh(ctx, uplink) ?: return null
            val r = call("GET", "/v1/subscription", null, tok.access, uplink)
            if (r.status != 200) { fail(statusError(r.status, apiCode(r.body))); return null }
            keepQuota(ctx, r.body)
            lastQuotaValues
        } catch (e: Exception) { fail(API_DOWN, text(API_DOWN) + " (" + exceptionText(e) + ")"); null }
    }

    /**
     * Countries in the server list (code → sample city, sorted), read through the uplink and
     * cached on disk; on failure the cached list comes back (empty = never read successfully).
     * Blocking network work.
     */
    fun countries(ctx: Context, uplinkPort: Int = 0): List<Pair<String, String>> {
        val uplink = effectiveUplink(uplinkPort, State.socksPort)
        try {
            val tok = fresh(ctx, uplink)
            if (tok != null) {
                val r = call("GET", "/v1/servers?country=IR", null, tok.access, uplink)
                if (r.status == 200) {
                    val cs = GhostPlan.countries(r.body)
                    if (cs.isNotEmpty()) {
                        lastCountries = cs
                        App.prefs(ctx).edit().putString(KEY_COUNTRIES, encodeCountries(cs))
                            .putString(KEY_SERVERS, r.body).apply()
                    }
                }
            }
        } catch (_: Exception) { /* cached list below */ }
        return knownCountries(ctx)
    }

    fun encodeCountries(cs: List<Pair<String, String>>): String =
        cs.joinToString("\n") { it.first + "\t" + it.second.replace('\t', ' ').replace('\n', ' ') }

    fun decodeCountries(text: String?): List<Pair<String, String>> =
        (text ?: "").split('\n').mapNotNull { line ->
            val f = line.split('\t')
            val cc = if (f.size == 2) WgConfigPlan.countryCode(f[0]) else null
            if (cc != null) cc to f[1] else null
        }.distinctBy { it.first }

    // ── connect ──
    /**
     * Build a Ghostunnel tunnel and return the whole xray config (SOCKS on [port] → Ghostunnel,
     * dialed through the intermediate method's SOCKS [uplinkPort]; the reality-direct transport
     * pick dials only the tunnel data directly — API calls still ride [uplinkPort], and with
     * no uplink the cached server list is used). Fresh token → server list → best
     * (transport, server) by the ghost.transport / ghost.country picks → POST tunnel → outbound,
     * retrying the next transport/server up to 4 attempts (hysteria2 has no xray core: skipped).
     * Null on failure, with [lastErrorCode]/[lastError] set; [lastTitle]/[lastPeerExclude]/
     * [lastQuota] describe a success. Contains tunnel secrets: hand it to the engine, never to a
     * log. Blocking network work.
     */
    fun connectConfig(ctx: Context, uplinkPort: Int, port: Int = PORT, countryOverride: String? = null): String? {
        lastErrorCode = null; lastError = null
        val pref = transport(ctx)
        var uplink = GhostPlan.apiUplinkFor(pref, uplinkPort)       // API: intermediate when available
        val tunnelUplink = GhostPlan.tunnelUplinkFor(pref, uplinkPort) // data: direct in reality-direct
        return try {
            if (!signedIn(ctx)) { fail(LOGIN_NEEDED); return null }
            // Parallel race from the start: direct API vs intermediate, no serial wait
            var apiUp = raceApiUplink(uplink)
            if (apiUp < 0 && GhostPlan.isDirect(pref) && uplink > 0) {
                State.log("⚠ Ghostunnel: نه API مستقیم نه واسط جواب داد؛ با فهرست ذخیره‌شده ادامه می‌دهیم")
                apiUp = 0
            }
            if (apiUp < 0) return null   // lastError: precise E191
            uplink = apiUp
            var tok = fresh(ctx, uplink) ?: return null
            var r = try { call("GET", "/v1/servers?country=IR", null, tok.access, uplink) }
                    catch (e: Exception) {
                        val cached = GhostPlan.chooseServers(emptyList(),
                            App.prefs(ctx).getString(KEY_SERVERS, null))
                        if (cached.isEmpty()) {
                            fail(API_DOWN, GhostPlan.apiDownText(GhostPlan.isDirect(pref), uplink > 0) +
                                " (" + exceptionText(e) + ")")
                            return null
                        }
                        Resp(200, App.prefs(ctx).getString(KEY_SERVERS, null) ?: "")
                    }
            if (r.status == 401) {
                tok = fresh(ctx, uplink, force = true) ?: return null
                r = call("GET", "/v1/servers?country=IR", null, tok.access, uplink)
            }
            val freshServers = if (r.status == 200) GhostPlan.parseServers(r.body) else emptyList()
            val servers = GhostPlan.chooseServers(freshServers,
                App.prefs(ctx).getString(KEY_SERVERS, null))
            if (freshServers.isNotEmpty()) {
                lastCountries = GhostPlan.countriesOf(freshServers)
                App.prefs(ctx).edit().putString(KEY_COUNTRIES, encodeCountries(lastCountries))
                    .putString(KEY_SERVERS, r.body).apply()
            } else if (servers.isNotEmpty()) {
                lastCountries = GhostPlan.countriesOf(servers)
            }
            if (servers.isEmpty()) {
                fail(if (r.status == 200) NO_SERVER else statusError(r.status, apiCode(r.body)),
                    if (statusError(r.status, apiCode(r.body)) == API_DOWN)
                        GhostPlan.apiDownText(GhostPlan.isDirect(pref), uplink > 0) else null)
                return null
            }
            // debug P1: quota is informational — background like Windows, never on connect path (was up to 60s)
            val quotaTok = tok.access
            kotlin.concurrent.thread(isDaemon = true, name = "ghost-quota") {
                try { val q = call("GET", "/v1/subscription", null, quotaTok, uplink); if (q.status == 200) keepQuota(ctx, q.body) } catch (_: Exception) { }
            }

            // Fastest = measured latency first, region, load last (owner 2026-12-28, Windows
            // parity): TCP-connect probe to each candidate's REALITY address through the
            // uplink BEFORE any tunnel exists. Never create tunnels for measurement —
            // extra tunnels can hit Ghostunnel device_limit (Hark). No address in the
            // server list = unmeasured, ordering falls back to region then load.
            val pickCountry = countryOverride ?: country(ctx) // «مرورگرها»: locked country, saved pick untouched
            probeHosts(servers, pickCountry, transport(ctx), tunnelUplink) // probe the path the tunnel will take

            class Attempt(val cfg: String?, val ms: Int, val abort: Boolean, val title: String? = null, val peer: String? = null)
            fun attempt(pick: GhostPlan.Pick): Attempt {
                val srv = pick.server; val transport = pick.transport
                var priv: String? = null; var pub: String? = null
                if (transport == "wireguard") {
                    val kp = newKeyPair(); priv = kp.first; pub = kp.second
                }
                val t = call("POST", "/v1/tunnels", tunnelBody(srv.id, transport, pub), tok.access, uplink)
                if (t.status != 201) {
                    val code = statusError(t.status, apiCode(t.body))
                    fail(code, text(code) + " (" + transport + ")")
                    return Attempt(null, Int.MAX_VALUE, code == QUOTA || code == DEVICE_LIMIT || code == LOGIN_NEEDED)
                }
                val outbound = when (transport) {
                    "reality" -> realityOutbound(t.body)
                    "hysteria2" -> null   // xray has no Hysteria core; next transport is tried
                    else -> wireGuardOutbound(t.body, priv)
                }
                if (outbound == null) {
                    fail(TRANSPORT_DOWN, "پروتکل " + transport + " در این نسخه پشتیبانی نمی‌شود")
                    return Attempt(null, Int.MAX_VALUE, false)
                }
                val cfg = xrayConfig(outbound, tunnelUplink, port) ?: return Attempt(null, Int.MAX_VALUE, false)
                // Latency was measured pre-tunnel by probeHosts; MAX = unmeasured.
                val ms = srv.latencyMs ?: Int.MAX_VALUE
                lastErrorCode = null; lastError = null
                return Attempt(cfg, ms, false,
                    "Ghostunnel " + srv.name + " (" + srv.cc + ") • " + transport +
                        if (ms != Int.MAX_VALUE) " • " + ms + "ms" else "",
                    peerExclude(t.body))
            }

            // items 5 / 7: next untried (server, transport), servers that failed this session last (was: the same pair up to 4 times)
            val connectStart = System.currentTimeMillis() // budget caps attempt loop only, not pre-API phases (0800b7a regression)
            val tried = HashSet<String>()
            val now = nowSec(); lastServerId = 0
            repeat(4) {
                if (!GhostPlan.connectAttemptAllowed(System.currentTimeMillis() - connectStart)) {
                    State.log("⚠ Ghostunnel: بودجهٔ کلی اتصال (${GhostPlan.CONNECT_BUDGET_MS / 1000} ثانیه) تمام شد؛ تلاش تازه شروع نمی‌شود")
                    return@repeat
                }
                val pick = GhostPlan.nextPick(servers, pickCountry, transport(ctx), tried) { dead.isDead(it, now) } ?: return@repeat
                tried.add(GhostPlan.tryKey(pick.server, pick.transport))
                val a = attempt(pick)
                if (a.abort) return null
                if (a.cfg != null) { lastTitle = a.title; lastPeerExclude = a.peer; lastServerId = pick.server.id; return a.cfg }
                if (lastErrorCode == NO_SERVER) dead.mark(pick.server.id, now)
            }
            if (lastErrorCode == null) fail(TRANSPORT_DOWN)
            null
        } catch (e: Exception) {
            fail(API_DOWN, GhostPlan.apiDownText(GhostPlan.isDirect(pref), uplink > 0) +
                " (" + exceptionText(e) + ")")
            null
        }
    }

    /**
     * P1 (E191 uplink-ready, Windows WaitUplinkReadyAsync): wait until the intermediate SOCKS actually carries data to the
     * API host (TCP+TLS probe through it, [GhostPlan.UPLINK_WAIT_DELAYS_MS] backoff) BEFORE any API call. True = ready (or
     * no uplink: direct/cached path unchanged); false = never ready within the bounded budget, [lastError] holds the
     * precise E191 detail and no API call (token refresh included) was made. Blocking; background thread only.
     */
    /** Race direct API probe vs intermediate readiness in parallel; first proven path wins. */
    fun raceApiUplink(uplinkPort: Int): Int {
        if (uplinkPort <= 0) return 0
        val host = URL(API).host
        val directOk = java.util.concurrent.atomic.AtomicBoolean(false)
        val directDone = java.util.concurrent.CountDownLatch(1)
        val directThread = Thread {
            try {
                val (ms, _) = probeTlsStage(host, 443, 0, GhostPlan.UPLINK_PROBE_TIMEOUT_MS)
                directOk.set(ms != Int.MAX_VALUE)
            } catch (_: Exception) { }
            directDone.countDown()
        }.apply { isDaemon = true; start() }
        val uplinkOk = java.util.concurrent.atomic.AtomicBoolean(false)
        val uplinkDone = java.util.concurrent.CountDownLatch(1)
        Thread {
            try { uplinkOk.set(waitUplinkReady(uplinkPort)) } catch (_: Exception) { }
            uplinkDone.countDown()
        }.apply { isDaemon = true; start() }
        // First proven path wins; neither waits for the other's full budget
        while (true) {
            if (directDone.await(100, java.util.concurrent.TimeUnit.MILLISECONDS) && directOk.get()) {
                State.log("Ghostunnel: API مستقیم زودتر جواب داد؛ بدون واسط ادامه می‌دهیم (مسابقهٔ موازی)")
                return GhostPlan.apiRaceWinner(uplinkPort, true, false, true)
            }
            if (uplinkDone.count == 0L && uplinkOk.get()) {
                State.log("Ghostunnel: واسط API زودتر آماده شد؛ API از داخل واسط (مسابقهٔ موازی)")
                return GhostPlan.apiRaceWinner(uplinkPort, false, true, false)
            }
            if (directDone.count == 0L && uplinkDone.count == 0L) break
        }
        return GhostPlan.apiRaceWinner(uplinkPort, directOk.get(), uplinkOk.get(), false)
    }

    fun waitUplinkReady(uplinkPort: Int): Boolean {
        if (uplinkPort <= 0) return true
        val host = URL(API).host
        val t0 = System.currentTimeMillis()
        for ((i, delay) in GhostPlan.UPLINK_WAIT_DELAYS_MS.withIndex()) {
            if (delay > 0) try { Thread.sleep(delay.toLong()) } catch (_: InterruptedException) { Thread.currentThread().interrupt(); return false }
            val (probeMs, probeStage) = probeTlsStage(host, 443, uplinkPort, GhostPlan.UPLINK_PROBE_TIMEOUT_MS)
            if (probeMs != Int.MAX_VALUE) {
                if (i > 0) State.log("Ghostunnel: واسط پس از ${i + 1} تلاش آماده شد؛ API از داخل واسط…")
                return true
            }
            State.log("Ghostunnel: پروب واسط ناموفق stage=$probeStage (${GhostPlan.probeStageText(probeStage)}) تلاش ${i + 1} از ${GhostPlan.UPLINK_WAIT_DELAYS_MS.size}" +
                if (i + 1 < GhostPlan.UPLINK_WAIT_DELAYS_MS.size) "؛ دوباره…" else "")
        }
        fail(API_DOWN, GhostPlan.uplinkNotReadyText(uplinkPort, GhostPlan.UPLINK_WAIT_DELAYS_MS.size,
            System.currentTimeMillis() - t0))
        return false
    }

    /**
     * Probe target address, deliberately UNRESOLVED: through a SOCKS uplink the hostname
     * must reach the intermediate (remote DNS, Windows DialAsync ATYP=domain parity) —
     * a locally resolved address can be the filtered/poisoned answer in Iran and makes
     * a healthy uplink look not-ready (false E191 before any API call). Direct connect
     * resolves an unresolved address itself, so this is safe with uplinkPort = 0 too.
     */
    fun probeAddress(host: String, port: Int): InetSocketAddress = InetSocketAddress.createUnresolved(host, port)

    /** TCP+TLS reach time (ms) to host:port through the uplink SOCKS; MAX = failed/timeout. A TLS alert/cert error after
     *  the server answered still proves the uplink carried data (readiness only, nothing is sent). */
    fun probeTlsMs(host: String, port: Int, uplinkPort: Int, timeoutMs: Int): Int = probeTlsStage(host, port, uplinkPort, timeoutMs).first

    /** Probe with failure stage (socks/tls/timeout/reset/other) so the log says where it died (Windows parity). */
    fun probeTlsStage(host: String, port: Int, uplinkPort: Int, timeoutMs: Int): Pair<Int, String> {
        if (host.isEmpty() || port !in 1..65535) return Int.MAX_VALUE to "other"
        val t0 = System.nanoTime()
        var stage = if (uplinkPort > 0) "socks" else "tls"
        return try {
            Socket(proxyFor(uplinkPort)).use { s ->
                s.soTimeout = timeoutMs
                s.connect(probeAddress(host, port), timeoutMs)
                stage = "tls"
                val ssl = (SSLSocketFactory.getDefault() as SSLSocketFactory)
                    .createSocket(s, host, port, true) as javax.net.ssl.SSLSocket
                ssl.soTimeout = timeoutMs
                try { ssl.startHandshake() } catch (_: SSLException) { /* server answered: uplink carries data */ }
                ssl.close()
            }
            ((System.nanoTime() - t0) / 1_000_000).toInt().coerceAtLeast(1) to "ok"
        } catch (e: Exception) { Int.MAX_VALUE to probeFailStage(e, stage) }
    }

    fun probeFailStage(e: Exception, stage: String): String = when {
        e is java.net.SocketTimeoutException -> "timeout"
        e is java.net.ConnectException && (e.message ?: "").contains("reset", true) -> "reset"
        e is java.net.SocketException && (e.message ?: "").contains("reset", true) -> "reset"
        else -> stage
    }

    /** TCP connect time (ms) to host:port through the uplink SOCKS (0 = direct); MAX = failed/timeout. */
    fun probeMs(host: String, port: Int, uplinkPort: Int, timeoutMs: Int = GhostPlan.PROBE_TIMEOUT_MS): Int =
        probeStage(host, port, uplinkPort, timeoutMs).first

    fun probeStage(host: String, port: Int, uplinkPort: Int, timeoutMs: Int = GhostPlan.PROBE_TIMEOUT_MS): Pair<Int, String> {
        if (host.isEmpty() || port !in 1..65535) return Int.MAX_VALUE to "other"
        val t0 = System.nanoTime()
        val stage = if (uplinkPort > 0) "socks" else "tls"
        return try {
            Socket(proxyFor(uplinkPort)).use { it.connect(probeAddress(host, port), timeoutMs) }
            ((System.nanoTime() - t0) / 1_000_000).toInt().coerceAtLeast(1) to "ok"
        } catch (e: Exception) { Int.MAX_VALUE to probeFailStage(e, stage) }
    }

    /**
     * Measure candidate REALITY addresses (server-list host/address/endpoint/ip fields)
     * in parallel through the uplink, before any tunnel is created (bounded: 6 hosts
     * spread across regions, PROBE_TIMEOUT_MS each, PROBE_BUDGET_MS join, early stop after first hit + grace); stamp latencyMs.
     * No address in the list = no-op, ordering falls back to region then load.
     */
    fun probeHosts(servers: List<GhostPlan.Server>, cc: String, transportPref: String, uplink: Int) {
        val cands = GhostPlan.probeCandidates(servers, cc, transportPref, 6).map { it.server }
            .filter { it.host.isNotEmpty() && it.latencyMs == null }
        if (cands.isEmpty()) return
        val failStages = java.util.Collections.synchronizedList(ArrayList<String>())
        val threads = cands.map { srv ->
            Thread { val (ms, st) = probeStage(srv.host, 443, uplink); if (ms != Int.MAX_VALUE) srv.latencyMs = ms else failStages.add(st) }
                .apply { isDaemon = true; start() }
        }
        val t0 = System.currentTimeMillis(); var firstMs = -1L
        while (true) {
            val measured = cands.count { it.latencyMs != null }
            val elapsed = System.currentTimeMillis() - t0
            if (measured > 0 && firstMs < 0) firstMs = elapsed
            if (GhostPlan.probeWaitDone(measured, cands.size, elapsed, firstMs)) break
            try { Thread.sleep(100) } catch (_: InterruptedException) { break }
        }
        val measured = cands.count { it.latencyMs != null }
        State.log("Ghostunnel: تأخیر $measured از ${cands.size} سرور اندازه‌گیری شد (پیش از ساخت تونل)" +
            if (failStages.isNotEmpty()) "؛ پروب‌های ناموفق: " + failStages.joinToString("، ") else "")
    }

    /** Stored tokens with a fresh access token (refreshed 2 minutes before expiry); null = signed out / refresh failed. */
    private fun fresh(ctx: Context, uplinkPort: Int, force: Boolean = false): Tokens? {
        val store = SecureStore(ctx)
        val s = loadTokens(store) ?: run { fail(LOGIN_NEEDED); return null }
        if (!force && !accessDue(s.access, nowSec())) return s
        if (s.refresh.isNullOrEmpty()) { signOut(ctx); fail(LOGIN_NEEDED); return null }
        val r = try {
            call("POST", "/v1/tokens/refresh", refreshBody(s.refresh), null, uplinkPort)
        } catch (e: Exception) { fail(API_DOWN, text(API_DOWN) + " (" + exceptionText(e) + ")"); return null }
        val n = parseTokens(r.body)
        if (r.status != 200 || n == null) {
            if (r.status == 401) signOut(ctx)
            fail(statusError(r.status, apiCode(r.body)))
            return null
        }
        val kept = Tokens(n.access, n.refresh ?: s.refresh, s.device)
        synchronized(lock) { saveTokens(store, kept) }
        return kept
    }

    // ── HTTPS via SOCKS uplink (or direct) ──
    class Resp(val status: Int, val body: String)

    fun apiUrl(path: String): String = API + if (path.startsWith("/")) path else "/" + path

    /**
     * Uplink actually used for an API call: the explicit intermediate when given, else the
     * currently connected method's SOCKS ([State.socksPort]). The app itself is excluded
     * from the TUN, so a plain direct call while NAT64 is connected would NOT ride the
     * tunnel and the filtered API would fail with a misleading "connect first" message.
     */
    fun effectiveUplink(requested: Int, systemSocks: Int?): Int = when {
        requested in 1..65535 -> requested
        systemSocks != null && systemSocks in 1..65535 -> systemSocks
        else -> 0
    }

    /** SOCKS proxy for the intermediate method's uplink port; NO_PROXY when direct (0/invalid). */
    fun proxyFor(uplinkPort: Int): Proxy =
        if (uplinkPort in 1..65535) Proxy(Proxy.Type.SOCKS, InetSocketAddress("127.0.0.1", uplinkPort))
        else Proxy.NO_PROXY

    private fun call(method: String, path: String, body: String?, bearer: String?, uplinkPort: Int): Resp {
        val c = URL(apiUrl(path)).openConnection(proxyFor(uplinkPort)) as HttpURLConnection
        c.connectTimeout = 30_000
        c.readTimeout = 30_000
        c.useCaches = false
        c.requestMethod = method
        c.setRequestProperty("Accept", "application/json")
        c.setRequestProperty("User-Agent", "RahVPN/" + VERSION)
        if (bearer != null) c.setRequestProperty("Authorization", "Bearer " + bearer)
        if (body != null || method == "POST") {
            c.doOutput = true
            c.setRequestProperty("Content-Type", "application/json")
            val bytes = (body ?: "").toByteArray(Charsets.UTF_8)
            c.setFixedLengthStreamingMode(bytes.size)
            c.outputStream.use { it.write(bytes) }
        }
        val status = c.responseCode
        val stream = try { c.inputStream } catch (_: Exception) { c.errorStream }
        val text = stream?.use { it.readBytes().toString(Charsets.UTF_8) } ?: ""
        c.disconnect()
        return Resp(status, text)
    }

    // ── request bodies / response parsing (pure; Windows GhostPlan) ──
    fun authBody(email: String, password: String, otp: String? = null): String =
        "{\"email\":" + j(email.trim().lowercase(Locale.ROOT)) + ",\"password\":" + j(password) +
            (if (otp.isNullOrBlank()) "" else ",\"otp_code\":" + j(otp.trim())) + "}"

    fun deviceBody(version: String): String =
        "{\"name\":\"RahVPN\",\"platform\":\"android\",\"app_version\":" + j(version) + "}"

    fun refreshBody(refresh: String): String = "{\"token\":" + j(refresh) + "}"

    fun tunnelBody(serverId: Int, transport: String, publicKey: String?): String =
        "{\"server_id\":" + serverId + ",\"transport\":" + j(transport) + ",\"name\":\"RahVPN\"" +
            (if (publicKey.isNullOrEmpty()) "" else ",\"public_key\":" + j(publicKey)) + "}"

    fun parseTokens(json: String?, oldRefresh: String? = null): Tokens? {
        val r = root(json); val d = get(r, "data")
        val a = s(r, "access_token") ?: s(d, "access_token")
        if (a.isNullOrBlank()) return null
        val rf = s(r, "refresh_token") ?: s(d, "refresh_token")
        return Tokens(
            a.trim(),
            if (rf.isNullOrBlank()) oldRefresh else rf.trim(),
            s(get(r, "device"), "uuid") ?: s(get(d, "device"), "uuid")
        )
    }

    /** API error code from an error body ("code", nested under "error" or "data"); null = none. */
    fun apiCode(json: String?): String? {
        val r = root(json)
        return s(r, "code") ?: s(get(r, "error"), "code") ?: s(get(r, "data"), "code")
    }

    /** Server message from an error body (trimmed, capped); null = none. */
    fun apiMessage(json: String?): String? {
        val m = s(root(json), "message")?.trim()
        return if (m.isNullOrEmpty()) null else m.substring(0, minOf(120, m.length))
    }

    /** Device uuid from the device-registration response (direct, under "data", or under "device"). */
    fun deviceUuid(json: String?): String? {
        val r = root(json)
        return s(r, "uuid") ?: s(get(r, "data"), "uuid") ?: s(get(r, "device"), "uuid")
    }

    /** راهنمای ورود ناموفق: حساب ساخته‌شده با Google ممکن است رمز نداشته باشد. */
    const val GOOGLE_HINT = "اگر حساب Ghostunnel را با Google ساخته‌اید، ممکن است رمز نداشته باشد؛ با واسط غیرایرانی وارد سایت Ghostunnel شوید و برای حساب رمز بگذارید، بعد اینجا با همان ایمیل و رمز وارد شوید."

    /** Sign-in error line from the API response (code text + server message + Google hint). */
    fun signInError(status: Int, json: String?): String {
        val code = statusError(status, apiCode(json))
        val msg = apiMessage(json)
        return text(code) + (if (msg != null) " (" + msg + ")" else "") +
            (if (apiCode(json) == "invalid_credentials") " — ایمیل و رمز را بررسی کنید. " + GOOGLE_HINT else "")
    }

    /** JWT expiry (exp, unix seconds); null = unknown. */
    fun jwtExp(jwt: String?): Long? = try {
        val p = jwt!!.split('.')[1]
        val payload = String(b64UrlDecode(p), Charsets.UTF_8)
        (get(root(payload), "exp") as? Double)?.toLong()
    } catch (_: Exception) { null }

    /** Access token due a refresh? (2 minutes before expiry; unknown expiry = due.) */
    fun accessDue(access: String?, nowSec: Long): Boolean {
        val e = jwtExp(access)
        return e == null || e - 120 <= nowSec
    }

    // ── tunnel response → xray (pure; Windows GhostPlan) ──
    /** xray outbound for REALITY from the tunnel response config; null = incomplete. */
    fun realityOutbound(tunnelJson: String?): String? {
        val c = get(root(tunnelJson), "config"); val re = get(c, "reality")
        val addr = s(c, "address"); val id = s(c, "id")
        val port = (get(c, "port") as? Double)?.toInt() ?: 443
        if (addr.isNullOrEmpty() || id.isNullOrEmpty() || re == null) return null
        return "{\"protocol\":\"vless\",\"tag\":\"ghost\",\"settings\":{\"vnext\":[{\"address\":" + j(addr) +
            ",\"port\":" + port + ",\"users\":[{\"id\":" + j(id) + ",\"encryption\":\"none\",\"flow\":" +
            j(s(c, "flow") ?: "xtls-rprx-vision") + "}]}]}," +
            "\"streamSettings\":{\"network\":\"tcp\",\"security\":\"reality\",\"realitySettings\":{\"serverName\":" +
            j(s(re, "serverName")) + ",\"fingerprint\":" + j(s(re, "fingerprint") ?: "chrome") +
            ",\"publicKey\":" + j(s(re, "publicKey")) + ",\"shortId\":" + j(s(re, "shortId") ?: "") + "}}}"
    }

    /** xray outbound for WireGuard from the tunnel response + on-device private key; null = incomplete. */
    fun wireGuardOutbound(tunnelJson: String?, privateKey: String?): String? {
        val c = get(root(tunnelJson), "config")
        val iface = get(c, "interface"); val peer = get(c, "peer")
        val addr = s(iface, "address"); val ep = s(peer, "endpoint"); val pub = s(peer, "public_key")
        if (addr.isNullOrEmpty() || ep.isNullOrEmpty() || pub.isNullOrEmpty() || privateKey.isNullOrEmpty()) return null
        val ci = ep.lastIndexOf(':')
        if (ci <= 0) return null
        val port = ep.substring(ci + 1).toIntOrNull() ?: return null
        val host = ep.substring(0, ci).trim('[', ']')
        return "{\"protocol\":\"wireguard\",\"tag\":\"ghost\",\"settings\":{\"secretKey\":" + j(privateKey) +
            ",\"address\":[" + j(addr) + "],\"peers\":[{\"publicKey\":" + j(pub) + ",\"endpoint\":" +
            j(host + ":" + port) + ",\"keepAlive\":8}],\"mtu\":1280}}"
    }

    /**
     * Peer IPv4 (REALITY: config.address; WireGuard: config.peer.endpoint) as "x/32" for the TUN
     * route-exclude list; null = domain name / IPv6 / invalid / loopback. The peer is dialed
     * through the uplink, but its UDP packets must never enter our own TUN and loop.
     */
    fun peerExclude(tunnelJson: String?): String? {
        val c = get(root(tunnelJson), "config")
        var host = s(c, "address")
        if (host.isNullOrEmpty()) {
            val ep = s(get(c, "peer"), "endpoint") ?: ""
            val ci = ep.lastIndexOf(':')
            host = (if (ci > 0) ep.substring(0, ci) else ep).trim('[', ']')
        }
        val parts = (host ?: "").trim().split('.')
        if (parts.size != 4) return null
        val nums = parts.map { it.toIntOrNull() ?: return null }
        if (nums.any { it !in 0..255 } || nums[0] == 0 || nums[0] == 127) return null
        if (parts.any { it.length > 1 && it.startsWith("0") }) return null
        return nums.joinToString(".") + "/32"
    }

    /**
     * Whole xray config: SOCKS on [port] → the Ghostunnel outbound, dialed through the uplink
     * SOCKS when [uplinkPort] > 0 (proxySettings transportLayer, like Windows).
     */
    fun xrayConfig(outbound: String?, uplinkPort: Int, port: Int = PORT): String? {
        if (outbound.isNullOrEmpty() || port !in 1..65535 || uplinkPort !in 0..65535 || uplinkPort == port) return null
        val via = if (uplinkPort > 0)
            "{\"proxySettings\":{\"tag\":\"uplink\",\"transportLayer\":true}," + outbound.substring(1)
        else outbound
        return "{\n  \"log\": { \"loglevel\": \"warning\" },\n" +
            "  " + FreeConfigPlan.XRAY_POLICY + "\n" +
            "  \"dns\": { \"servers\": [ \"https://1.1.1.1/dns-query\" ], \"queryStrategy\": \"UseIPv4\" },\n" +
            "  \"inbounds\": [ { \"listen\": \"127.0.0.1\", \"port\": " + port +
            ", \"protocol\": \"socks\", \"settings\": { \"udp\": true, \"auth\": \"noauth\" } } ],\n" +
            "  \"outbounds\": [ " + via +
            (if (uplinkPort > 0)
                ", { \"protocol\": \"socks\", \"tag\": \"uplink\", \"settings\": { \"servers\": [ { \"address\": \"127.0.0.1\", \"port\": " + uplinkPort + " } ] } }"
            else "") +
            " ]\n}\n"
    }

    // ── WireGuard key pair (X25519) on-device ──
    /** Fresh WireGuard key pair (base64 private to public). The private key never leaves the device. */
    fun newKeyPair(): Pair<String, String> {
        val k = ByteArray(32)
        SecureRandom().nextBytes(k)
        k[0] = (k[0].toInt() and 248).toByte()
        k[31] = ((k[31].toInt() and 127) or 64).toByte()
        return b64(k) to b64(x25519(k, ByteArray(32).also { it[0] = 9 }))
    }

    /** X25519 (RFC 7748) Montgomery ladder with BigInteger; only for deriving the public key. */
    fun x25519(scalar: ByteArray, uBytes: ByteArray): ByteArray {
        val p = BigInteger.ONE.shiftLeft(255).subtract(BigInteger.valueOf(19))
        fun mod(x: BigInteger): BigInteger {
            val r = x.mod(p)
            return if (r.signum() < 0) r.add(p) else r
        }
        fun fromBytes(b: ByteArray): BigInteger {
            var v = BigInteger.ZERO
            for (i in 31 downTo 0) v = v.shiftLeft(8).or(BigInteger.valueOf(b[i].toLong() and 0xff))
            return v
        }
        val k = scalar.copyOf()
        k[0] = (k[0].toInt() and 248).toByte()
        k[31] = ((k[31].toInt() and 127) or 64).toByte()
        val x1 = mod(fromBytes(uBytes).and(BigInteger.ONE.shiftLeft(255).subtract(BigInteger.ONE)))
        var x2 = BigInteger.ONE; var z2 = BigInteger.ZERO
        var x3 = x1; var z3 = BigInteger.ONE
        var swap = 0
        val a24 = BigInteger.valueOf(121665)
        for (t in 254 downTo 0) {
            val bit = (k[t shr 3].toInt() shr (t and 7)) and 1
            swap = swap xor bit
            if (swap == 1) { val tx = x2; x2 = x3; x3 = tx; val tz = z2; z2 = z3; z3 = tz }
            swap = bit
            val a = mod(x2.add(z2)); val aa = mod(a.multiply(a))
            val b = mod(x2.subtract(z2)); val bb = mod(b.multiply(b))
            val e = mod(aa.subtract(bb))
            val c = mod(x3.add(z3)); val d = mod(x3.subtract(z3))
            val da = mod(d.multiply(a)); val cb = mod(c.multiply(b))
            x3 = mod(da.add(cb).let { it.multiply(it) })
            z3 = mod(x1.multiply(mod(da.subtract(cb).let { it.multiply(it) })))
            x2 = mod(aa.multiply(bb))
            z2 = mod(e.multiply(mod(aa.add(mod(a24.multiply(e))))))
        }
        if (swap == 1) { val tx = x2; x2 = x3; x3 = tx; val tz = z2; z2 = z3; z3 = tz }
        val res = mod(x2.multiply(z2.modPow(p.subtract(BigInteger.valueOf(2)), p)))
        val out = ByteArray(32)
        var v = res
        for (i in 0 until 32) {
            out[i] = v.and(BigInteger.valueOf(0xff)).toByte()
            v = v.shiftRight(8)
        }
        return out
    }

    /** A WireGuard key: base64 of exactly 32 bytes. */
    fun validKey(b64: String?): Boolean = try {
        b64 != null && b64Decode(b64).size == 32
    } catch (_: Exception) { false }

    // ── small pure helpers (MiniJson-backed; org.json is absent in JVM unit tests) ──
    @Suppress("UNCHECKED_CAST")
    private fun obj(o: Any?): Map<String, Any?>? = o as? Map<String, Any?>
    private fun get(o: Any?, k: String): Any? = obj(o)?.get(k)
    private fun s(o: Any?, k: String): String? = get(o, k) as? String
    private fun root(json: String?): Any? = MiniJson.parse((json ?: "").trim())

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

    private const val B64 = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"
    private const val B64URL = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_"

    /** Standard base64 with padding (java.util.Base64 is API 26+; minSdk is 24). */
    fun b64(b: ByteArray): String {
        val sb = StringBuilder()
        var i = 0
        while (i + 3 <= b.size) {
            val v = (b[i].toInt() and 0xff shl 16) or (b[i + 1].toInt() and 0xff shl 8) or (b[i + 2].toInt() and 0xff)
            sb.append(B64[v shr 18]).append(B64[v shr 12 and 63]).append(B64[v shr 6 and 63]).append(B64[v and 63])
            i += 3
        }
        when (b.size - i) {
            1 -> {
                val v = b[i].toInt() and 0xff
                sb.append(B64[v shr 2]).append(B64[v shl 4 and 63]).append("==")
            }
            2 -> {
                val v = (b[i].toInt() and 0xff shl 8) or (b[i + 1].toInt() and 0xff)
                sb.append(B64[v shr 10]).append(B64[v shr 4 and 63]).append(B64[v shl 2 and 63]).append('=')
            }
        }
        return sb.toString()
    }

    fun b64Decode(t: String): ByteArray = decodeWith(t, B64)
    fun b64UrlDecode(t: String): ByteArray = decodeWith(t, B64URL)

    private fun decodeWith(t: String, alphabet: String): ByteArray {
        val clean = t.trim().trimEnd('=')
        val out = ArrayList<Byte>(clean.length * 3 / 4)
        var acc = 0; var bits = 0
        for (ch in clean) {
            val v = alphabet.indexOf(ch)
            require(v >= 0) { "bad base64" }
            acc = acc shl 6 or v; bits += 6
            if (bits >= 8) { bits -= 8; out.add((acc shr bits).toByte()) }
        }
        return ByteArray(out.size) { out[it] }
    }
}
