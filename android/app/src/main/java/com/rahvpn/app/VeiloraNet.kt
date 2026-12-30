package com.rahvpn.app

import android.content.Context
import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.Socket
import java.net.URL

/**
 * Network / disk side of Veilora (VeiloraPlan is the pure capture/parse/pick/quota logic), mirroring
 * GhostNet + FreeConfigNet. The only credential is the personal subscription link captured from the
 * official site inside the app (OfficialSiteActivity); it lives in [SecureStore] (AndroidKeyStore
 * AES-GCM) together with the last good subscription body (server UUIDs inside), and neither is ever
 * logged. No password is seen or stored and no private login API is called: sign-in happens on
 * my.veilora.net itself, this file only fetches the subscription the dashboard issued.
 *
 * Fetch route: direct first (the dashboard/subscription hosts are reachable from Iran — that is the
 * product), then through the currently connected method's SOCKS when one is up and direct failed.
 * A failed fetch falls back to the cached subscription body, so a filtered sub host does not kill a
 * connection whose servers still work. Every call here is BLOCKING: background thread only.
 * Failures that return null also set [lastErrorCode]/[lastError] for the UI/log.
 */
object VeiloraNet {
    const val PORT = VeiloraPlan.PORT

    private const val KEY_LINK = "veilora.link"
    private const val KEY_SUB = "veilora.sub"
    private const val KEY_QUOTA = "veilora.quota"
    private const val KEY_SERVERS = "veilora.servers"
    private const val MAX_SUB_BYTES = 512 * 1024
    private const val FETCH_TIMEOUT_MS = 15_000
    private const val PROBE_TIMEOUT_MS = 2_500
    private const val PROBE_BUDGET_MS = 3_500L
    private const val PROBE_MAX = 10

    /** Servers whose tunnel failed this session (10 min) and the top server of the last [connectConfig]. */
    val dead = VeiloraPlan.DeadServers()
    @Volatile var lastServerKey: String? = null
        private set
    @Volatile var lastTitle: String? = null
        private set
    @Volatile var lastQuota: String? = null
        private set
    @Volatile var lastQuotaValues: VeiloraPlan.Quota? = null
        private set
    /** Server names/countries/cdn flags from the last read subscription (no secrets; drives the UI options). */
    @Volatile var lastServers: List<VeiloraPlan.Server> = emptyList()
        private set
    @Volatile var lastErrorCode: String? = null
        private set
    @Volatile var lastError: String? = null
        private set

    private val lock = Any()
    private fun nowSec() = System.currentTimeMillis() / 1000
    private fun fail(code: String, detail: String? = null): String {
        lastErrorCode = code
        lastError = Err.note(code, detail)
        return lastError!!
    }

    // ── stored link (SecureStore; never logged) ──
    fun hasLink(ctx: Context): Boolean = loadLink(SecureStore(ctx)) != null
    /** Signed in = a subscription link was captured from the official site. */
    fun signedIn(ctx: Context): Boolean = hasLink(ctx)

    fun loadLink(store: KeyValueStore): String? =
        store.get(KEY_LINK)?.takeIf { VeiloraPlan.isSubscriptionLink(it) }

    /** Store a captured link; a different link drops the old cached subscription. False = not a Veilora link. */
    fun saveLink(ctx: Context, url: String?): Boolean {
        val link = VeiloraPlan.findSubscriptionLink(url) ?: return false
        synchronized(lock) {
            val store = SecureStore(ctx)
            if (loadLink(store) != link) {
                store.put(KEY_LINK, link)
                store.remove(KEY_SUB)
                App.prefs(ctx).edit().remove(KEY_SERVERS).remove(KEY_QUOTA).apply()
                lastServers = emptyList(); lastQuota = null; lastQuotaValues = null
            }
        }
        lastErrorCode = null; lastError = null
        return true
    }

    fun signOut(ctx: Context) {
        synchronized(lock) {
            val store = SecureStore(ctx)
            store.remove(KEY_LINK); store.remove(KEY_SUB)
            App.prefs(ctx).edit().remove(KEY_SERVERS).remove(KEY_QUOTA).apply()
        }
        dead.clear()
        lastServers = emptyList(); lastQuota = null; lastQuotaValues = null; lastTitle = null
    }

    // ── prefs: country / server / CDN ──
    fun country(ctx: Context): String =
        WgConfigPlan.normalizePick(try { App.prefs(ctx).getString(VeiloraPlan.COUNTRY_KEY, null) } catch (_: Exception) { null })
    fun setCountry(ctx: Context, pick: String?) {
        App.prefs(ctx).edit().putString(VeiloraPlan.COUNTRY_KEY,
            WgConfigPlan.normalizePick(pick)).apply()
    }
    fun server(ctx: Context): String =
        (try { App.prefs(ctx).getString(VeiloraPlan.SERVER_KEY, null) } catch (_: Exception) { null } ?: "").trim()
    fun setServer(ctx: Context, name: String?) {
        App.prefs(ctx).edit().putString(VeiloraPlan.SERVER_KEY, (name ?: "").trim()).apply()
    }
    fun cdn(ctx: Context): String =
        VeiloraPlan.normalizeCdn(try { App.prefs(ctx).getString(VeiloraPlan.CDN_KEY, null) } catch (_: Exception) { null })
    fun setCdn(ctx: Context, pref: String?) {
        App.prefs(ctx).edit().putString(VeiloraPlan.CDN_KEY, VeiloraPlan.normalizeCdn(pref)).apply()
    }

    // ── known servers / quota (survive restart; names+flags only, no secrets) ──
    /** "name\tCC\tcdn" lines — enough for the settings options before the next fetch. */
    fun encodeKnown(servers: List<VeiloraPlan.Server>): String = servers.joinToString("\n") { s ->
        s.name.replace('\t', ' ').replace('\n', ' ') + "\t" + (s.country ?: "") + "\t" + if (s.cdn) "1" else "0"
    }
    fun decodeKnown(text: String?): List<Pair<String, Pair<String?, Boolean>>> =
        (text ?: "").split('\n').mapNotNull { line ->
            val f = line.split('\t')
            if (f.size != 3 || f[0].isBlank()) null
            else f[0] to (WgConfigPlan.countryCode(f[1]) to (f[2] == "1"))
        }.distinctBy { it.first }

    /** Known (name, country, cdn) triples for the UI; this run's list first, else the stored one. */
    fun knownServers(ctx: Context): List<Triple<String, String?, Boolean>> {
        if (lastServers.isNotEmpty())
            return lastServers.map { Triple(it.name, it.country, it.cdn) }
        return decodeKnown(App.prefs(ctx).getString(KEY_SERVERS, null))
            .map { Triple(it.first, it.second.first, it.second.second) }
    }
    fun hasCdnVariants(ctx: Context): Boolean {
        val k = knownServers(ctx)
        return k.any { it.third } && k.any { !it.third }
    }
    fun savedQuota(ctx: Context): String? = lastQuota
        ?: VeiloraPlan.parseQuotaStore(App.prefs(ctx).getString(KEY_QUOTA, null))
            ?.also { lastQuotaValues = it }?.let { VeiloraPlan.quotaText(it).also { q -> lastQuota = q } }

    private fun keepQuota(ctx: Context, q: VeiloraPlan.Quota?) {
        if (q == null) return
        lastQuotaValues = q
        lastQuota = VeiloraPlan.quotaText(q)
        App.prefs(ctx).edit().putString(KEY_QUOTA, VeiloraPlan.quotaStoreText(q, nowSec())).apply()
    }
    private fun keepServers(ctx: Context, servers: List<VeiloraPlan.Server>) {
        if (servers.isEmpty()) return
        lastServers = servers
        App.prefs(ctx).edit().putString(KEY_SERVERS, encodeKnown(servers)).apply()
    }

    // ── subscription fetch ──
    class Sub(val servers: List<VeiloraPlan.Server>, val quota: VeiloraPlan.Quota?, val stale: Boolean)

    /** SOCKS proxy for a connected method's port; NO_PROXY when direct (0/invalid). GhostNet parity. */
    fun proxyFor(socksPort: Int): Proxy =
        if (socksPort in 1..65535) Proxy(Proxy.Type.SOCKS, InetSocketAddress("127.0.0.1", socksPort))
        else Proxy.NO_PROXY

    /** Header lookup that ignores case (subscription-userinfo arrives in any casing). Pure. */
    fun header(headers: Map<String, List<String>>?, name: String): String? =
        headers?.entries?.firstOrNull { it.key?.equals(name, ignoreCase = true) == true }
            ?.value?.firstOrNull()?.takeIf { it.isNotBlank() }

    private class Fetch(val status: Int, val body: String, val userinfo: String?)

    private fun fetchOnce(link: String, socksPort: Int): Fetch {
        val c = URL(link).openConnection(proxyFor(socksPort)) as HttpURLConnection
        c.connectTimeout = FETCH_TIMEOUT_MS; c.readTimeout = FETCH_TIMEOUT_MS
        c.useCaches = false; c.instanceFollowRedirects = true
        c.setRequestProperty("User-Agent", "RahVPN/" + VERSION)
        c.setRequestProperty("Accept", "*/*")
        try {
            val status = c.responseCode
            val userinfo = header(c.headerFields, "subscription-userinfo")
            if (status !in 200..299) return Fetch(status, "", userinfo)
            val out = ByteArrayOutputStream()
            c.inputStream.use { ins ->
                val buf = ByteArray(8192)
                while (true) {
                    val n = ins.read(buf); if (n < 0) break
                    out.write(buf, 0, n)
                    if (out.size() > MAX_SUB_BYTES) throw IllegalStateException("اشتراک Veilora بیش از حد بزرگ است")
                }
            }
            return Fetch(status, String(out.toByteArray(), Charsets.UTF_8), userinfo)
        } finally { c.disconnect() }
    }

    /**
     * Fetch + parse the subscription (direct, then via the connected method's SOCKS, then the cached
     * body). Null on failure with [lastErrorCode] set: E211 no/dead link, E212 quota exhausted,
     * E213 no Veilora server in the subscription, E214 transport. Blocking network work.
     */
    fun subscription(ctx: Context): Sub? {
        lastErrorCode = null; lastError = null
        val store = SecureStore(ctx)
        val link = loadLink(store) ?: run { fail(Err.VeiloraNoLink); return null }
        var httpStatus = 0; var netError: Exception? = null
        val routes = listOf(0) + listOfNotNull(State.socksPort?.takeIf { it in 1..65535 })
        for (route in routes.distinct()) {
            try {
                val f = fetchOnce(link, route)
                if (f.status in 200..299) {
                    val servers = VeiloraPlan.parseServers(f.body)
                    val quota = VeiloraPlan.parseUserinfo(f.userinfo)
                    keepQuota(ctx, quota)
                    if (servers.isEmpty()) { fail(Err.VeiloraNoServer); return null }
                    synchronized(lock) { store.put(KEY_SUB, f.body) }
                    keepServers(ctx, servers)
                    if (quota?.exhausted == true) {
                        fail(Err.VeiloraQuota, VeiloraPlan.quotaText(quota)); return null
                    }
                    return Sub(servers, quota, stale = false)
                }
                httpStatus = f.status
                // a dead link / exhausted quota will not heal through another route
                if (VeiloraPlan.statusError(f.status) != Err.VeiloraTransport) break
            } catch (e: Exception) { netError = e }
        }
        // cached body: the sub host may be filtered right now while the servers still work
        val cached = synchronized(lock) { store.get(KEY_SUB) }
        val cachedServers = VeiloraPlan.parseServers(cached)
        if (cachedServers.isNotEmpty()) {
            keepServers(ctx, cachedServers)
            State.log("Veilora: دریافت اشتراک نشد؛ فهرست سرور ذخیره‌شده استفاده می‌شود")
            return Sub(cachedServers, lastQuotaValues, stale = true)
        }
        val code = if (httpStatus != 0) VeiloraPlan.statusError(httpStatus) else Err.VeiloraTransport
        fail(code, when (code) {
            Err.VeiloraNoLink -> "لینک اشتراک Veilora جواب نداد (HTTP $httpStatus)؛ از تنظیمات دوباره وارد سایت رسمی شوید تا لینک تازه گرفته شود"
            Err.VeiloraQuota -> "اشتراک Veilora سهمیه ندارد (HTTP $httpStatus)"
            else -> "دریافت اشتراک Veilora نشد" +
                (if (httpStatus != 0) " (HTTP $httpStatus)" else "") +
                (netError?.let { " (${it.javaClass.simpleName})" } ?: "") +
                "؛ اینترنت یا فیلترینگ sub.veilora.net را بررسی کنید"
        })
        return null
    }

    /** Refresh servers + quota for the settings section. Null = ok (count in [lastServers]); else Persian error. */
    fun refresh(ctx: Context): String? {
        val sub = subscription(ctx) ?: return lastError
        State.log("Veilora: ${sub.servers.size} سرور در اشتراک" +
            (lastQuota?.let { " — $it" } ?: "") + if (sub.stale) " (فهرست ذخیره‌شده)" else "")
        return null
    }

    /** Current quota line; fetches the subscription when needed. Null = unknown ([lastError] says why). */
    fun quota(ctx: Context): String? {
        subscription(ctx) ?: return savedQuota(ctx)
        return lastQuota
    }

    // ── connect ──
    /** TCP connect time (ms) to host:port, direct; MAX = failed/timeout. Never creates a tunnel. */
    fun probeMs(host: String, port: Int, timeoutMs: Int = PROBE_TIMEOUT_MS): Int {
        if (host.isEmpty() || port !in 1..65535) return Int.MAX_VALUE
        val t0 = System.nanoTime()
        return try {
            Socket().use { it.connect(InetSocketAddress(host, port), timeoutMs) }
            ((System.nanoTime() - t0) / 1_000_000).toInt().coerceAtLeast(1)
        } catch (_: Exception) { Int.MAX_VALUE }
    }

    /**
     * Measure candidate servers in parallel (bounded: [PROBE_MAX] hosts, [PROBE_TIMEOUT_MS] each,
     * [PROBE_BUDGET_MS] join, stop 1 s after the first hit — GhostPlan probe rules); stamp latencyMs.
     * An unmeasured server is likely filtered on this network, which is exactly what the CDN
     * preference in VeiloraPlan.candidates then routes around.
     */
    fun probeServers(servers: List<VeiloraPlan.Server>) {
        val cands = servers.filter { it.latencyMs == null }.take(PROBE_MAX)
        if (cands.isEmpty()) return
        cands.forEach { srv ->
            Thread {
                val ms = probeMs(srv.host, srv.port)
                if (ms != Int.MAX_VALUE) srv.latencyMs = ms
            }.apply { isDaemon = true; start() }
        }
        val t0 = System.currentTimeMillis(); var firstMs = -1L
        while (true) {
            val measured = cands.count { it.latencyMs != null }
            val elapsed = System.currentTimeMillis() - t0
            if (measured > 0 && firstMs < 0) firstMs = elapsed
            if (measured >= cands.size || elapsed >= PROBE_BUDGET_MS ||
                (measured > 0 && firstMs >= 0 && elapsed - firstMs >= GhostPlan.PROBE_GRACE_MS)) break
            try { Thread.sleep(100) } catch (_: InterruptedException) { break }
        }
    }

    fun markDead(key: String?, why: String) {
        if (key.isNullOrEmpty()) return
        dead.mark(key, nowSec())
        State.log("Veilora: سرور انتخابی ($why) تا ۱۰ دقیقه در اولویت نیست؛ سرور بعدی جلو می‌افتد")
    }

    /**
     * Whole xray config for a Veilora connection: SOCKS on [port] → balancer over the ordered
     * candidates (best + warm backups, FreeConfigPlan.engineConfig), so a dead/filtered first server
     * falls over inside xray instead of failing the whole method. Null on failure ([lastError] set).
     * Contains server UUIDs: hand it to the engine, never to a log. Blocking network work.
     * [countryOverride] is a locked country (browser profiles); the saved pick is untouched.
     */
    fun connectConfig(ctx: Context, port: Int = PORT, countryOverride: String? = null): String? {
        val sub = subscription(ctx) ?: return null
        val cc = countryOverride ?: country(ctx)
        // probe in pick order so the bounded probe set covers the servers that can actually win
        val pre = VeiloraPlan.candidates(sub.servers, cc, server(ctx), cdn(ctx),
            { dead.isDead(it, nowSec()) }, limit = sub.servers.size)
        probeServers(pre)
        val ranked = VeiloraPlan.candidates(sub.servers, cc, server(ctx), cdn(ctx),
            { dead.isDead(it, nowSec()) })
        if (ranked.isEmpty()) { fail(Err.VeiloraNoServer); return null }
        val top = ranked.first()
        lastServerKey = top.key
        lastTitle = "Veilora " + top.title +
            (top.latencyMs?.let { " • ${it}ms" } ?: "") +
            if (ranked.size > 1) " (+${ranked.size - 1} پشتیبان)" else ""
        lastErrorCode = null; lastError = null
        return FreeConfigPlan.engineConfig(ranked.map { it.link }, port)
    }

    /** Persian ready line after capture (OfficialSitePlan.readyMessage parity). */
    fun readyMessage(servers: Int): String =
        "لینک اشتراک Veilora خودش گرفته شد؛ $servers سرور آمادهٔ اتصال است. فقط «اتصال» را بزنید"
}
