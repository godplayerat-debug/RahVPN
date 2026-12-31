package com.rahvpn.app

import android.content.Context
import java.io.IOException
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.Socket
import java.net.URL
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/**
 * Network / disk side of «VPN فایرفاکس» (FenixPlan is the pure part), ported from Windows
 * src/app/Rah/FenixNet.cs.
 *
 * Sign-in happens in the user's own browser: [signInUrl] builds Mozilla's page (password, sign-up
 * or «Continue with Google» — Google refuses embedded WebViews), the UI opens it once, and the
 * user pastes the success-page address back into [completeSignIn] (OAuth code + PKCE, traded at
 * oauth.accounts.firefox.com, then Guardian /api/v1/fpn). No password ever reaches the app.
 * Only the OAuth access + refresh tokens are kept, in [SecureStore] (AndroidKeyStore AES-GCM,
 * the DPAPI equivalent), never logged.
 *
 * Every call here is BLOCKING network/disk work: call from a background thread, never the UI
 * thread. Failures that return null also set [lastErrorCode]/[lastError] for the UI/log.
 */
object FenixNet {
    /** Local SOCKS port the xray config listens on (FenixPlan.PORT). */
    const val PORT = FenixPlan.PORT

    private const val KEY_ACCOUNTS = "fenix.accounts"
    private const val KEY_PENDING = "fenix.pending"
    private const val KEY_SERVER_CACHE = "fenix.serverlist"

    /** Last quota line Guardian sent with a proxy pass (X-Quota-*); null = none yet this run. */
    @Volatile var lastQuota: String? = null
        private set
    /** Why the last null-returning call failed: an E18x code and a Persian line. */
    @Volatile var lastErrorCode: String? = null
        private set
    @Volatile var lastError: String? = null
        private set
    /** Title of the server the last [xrayConfigOrNull] picked, e.g. "Firefox VPN Germany (DE)". */
    @Volatile var lastTitle: String? = null
        private set
    /** Expiry (unix sec) of the pass in the last built config; renewal loop reads it. Never the pass itself. */
    @Volatile var lastPassExpiry: Long? = null
        private set

    /** Debug 5b: corrupt/unreadable accounts store is not "signed out" (Windows LastStoreError parity). */
    @Volatile var lastStoreError: String? = null
        private set

    private val lock = Any()
    private fun nowSec() = System.currentTimeMillis() / 1000
    private fun fail(code: String, detail: String? = null): String {
        lastErrorCode = code
        lastError = "[$code] " + (detail ?: FenixPlan.text(code))
        return lastError!!
    }

    // ── accounts (disk) ──
    fun signedIn(ctx: Context): Boolean = loadAccounts(SecureStore(ctx)).active != null

    /** همهٔ حساب‌های موزیلا (برچسب + سهمیهٔ هرکدام) برای رابط کاربری. */
    fun accounts(ctx: Context): List<FenixPlan.Account> = loadAccounts(SecureStore(ctx)).list

    fun activeAccount(ctx: Context): FenixPlan.Account? = loadAccounts(SecureStore(ctx)).active

    /** حساب فعال را عوض می‌کند؛ false = چنین حسابی نیست. */
    fun switchAccount(ctx: Context, id: String): Boolean {
        val store = SecureStore(ctx)
        synchronized(lock) {
            val acc = loadAccounts(store)
            if (acc.list.none { it.id == id }) return false
            acc.activeId = id; return saveAccounts(store, acc)
        }
    }

    /** یک حساب را حذف می‌کند (توکن‌هایش پاک می‌شوند). */
    fun removeAccount(ctx: Context, id: String): Boolean {
        val store = SecureStore(ctx)
        synchronized(lock) {
            val acc = loadAccounts(store)
            val ok = FenixPlan.remove(acc, id)
            return ok && saveAccounts(store, acc)
        }
    }

    /** خروج از حساب فعال (بقیهٔ حساب‌ها می‌مانند). */
    fun signOut(ctx: Context) {
        val store = SecureStore(ctx)
        synchronized(lock) {
            val acc = loadAccounts(store)
            if (lastStoreError != null) { store.remove(KEY_ACCOUNTS); lastStoreError = null } // explicit sign-out recovers a corrupt store
            else {
                val a = acc.active
                if (a != null && FenixPlan.remove(acc, a.id)) saveAccounts(store, acc)
            }
            store.remove(KEY_PENDING)
        }
        lastQuota = null
    }

    fun loadAccounts(store: KeyValueStore): FenixPlan.Accounts {
        return try {
            val raw = store.get(KEY_ACCOUNTS)
            val acc = FenixPlan.parseAccounts(raw)
            // saveAccounts removes the key when empty, so an existing value parsing to zero is corrupt, not absent
            lastStoreError = if (store.isCorrupt(KEY_ACCOUNTS) || (raw != null && acc.list.isEmpty()))
                "ذخیره‌گاه حساب‌های فایرفاکس خوانا نیست؛ دست نخورد" else null // debug 5b
            acc
        } catch (e: Exception) {
            lastStoreError = "ذخیره‌گاه حساب‌های فایرفاکس خوانا نیست (" + e.javaClass.simpleName + ")؛ دست نخورد"
            FenixPlan.Accounts()
        }
    }

    /** Debug 5b: false = existing store is corrupt/unreadable and was left untouched (never overwritten). */
    fun saveAccounts(store: KeyValueStore, acc: FenixPlan.Accounts): Boolean {
        loadAccounts(store) // re-check the on-disk store
        if (lastStoreError != null) return false // debug 5b: corrupt fenix store kept untouched
        if (acc.list.isEmpty()) store.remove(KEY_ACCOUNTS)
        else store.put(KEY_ACCOUNTS, FenixPlan.accountsText(acc))
        return true
    }

    // ── country pick (fenix.country: "mozilla" / "fastest" / a country code) ──
    fun country(ctx: Context): String =
        FenixPlan.normalizeCountry(App.prefs(ctx).getString(FenixPlan.COUNTRY_KEY, null))

    fun setCountry(ctx: Context, pick: String?) {
        App.prefs(ctx).edit().putString(FenixPlan.COUNTRY_KEY, FenixPlan.normalizeCountry(pick)).apply()
    }

    // ── sign-in (browser + pasted success-page address) ──
    /** A pending sign-in: PKCE verifier + OAuth state + when it started (unix seconds). */
    class Pending(val state: String, val verifier: String, val atSec: Long)

    fun newPending(nowSec: Long): Pending = Pending(FenixPlan.state(), FenixPlan.verifier(), nowSec)

    /** Mozilla sign-in page for this pending attempt (open it once in the default browser). */
    fun authUrlFor(p: Pending): String = FenixPlan.authUrl(p.state, FenixPlan.challenge(p.verifier))

    /** Still inside the owner's 15-minute sign-in window? */
    fun pendingFresh(p: Pending, nowSec: Long): Boolean =
        nowSec >= p.atSec && nowSec - p.atSec <= FenixPlan.SIGN_IN_TIMEOUT_SEC

    fun pendingText(p: Pending): String = p.state + "\t" + p.verifier + "\t" + p.atSec

    fun parsePending(text: String?): Pending? {
        val f = (text ?: "").split('\t')
        if (f.size != 3 || f[0].isEmpty() || f[1].isEmpty()) return null
        val at = f[2].toLongOrNull() ?: return null
        return Pending(f[0], f[1], at)
    }

    /**
     * Start a sign-in: stores a fresh verifier/state (replacing any older attempt) and returns
     * Mozilla's sign-in URL for the UI to open in the browser. The whole sign-in may take
     * [FenixPlan.SIGN_IN_TIMEOUT_SEC] (15 minutes).
     */
    fun signInUrl(ctx: Context): String {
        val p = newPending(nowSec())
        synchronized(lock) { SecureStore(ctx).put(KEY_PENDING, pendingText(p)) }
        return authUrlFor(p)
    }

    /**
     * Finish a sign-in with what the user pasted (the success-page address, or the raw code).
     * Null = signed in (tokens stored encrypted, free allowance switched on, quota read when
     * Guardian cooperates); otherwise a Persian error line. Blocking network work.
     */
    fun completeSignIn(ctx: Context, pasted: String): String? {
        val store = SecureStore(ctx)
        val pending = synchronized(lock) { parsePending(store.get(KEY_PENDING)) }
            ?: return "ورود شروع نشده است؛ اول «ورود» را بزنید تا صفحهٔ موزیلا باز شود"
        if (!pendingFresh(pending, nowSec()))
            return "مهلت ورود (${FenixPlan.SIGN_IN_TIMEOUT_TEXT}) تمام شده؛ دوباره «ورود» را بزنید"
        val redirected = FenixPlan.parseRedirect(pasted, pending.state, pasted = true)
            ?: return "نشانی صفحهٔ موفقیت موزیلا را کامل از نوار مرورگر کپی و اینجا پیست کنید"
        if (redirected.error != null) return redirected.error
        val code = redirected.code ?: return "کد ورود در نشانی پیست‌شده نیست"
        return try {
            val r = send("POST", FenixPlan.TOKEN_URL, FenixPlan.codeBody(code, pending.verifier), null)
            if (r.status != 200) return "توکن OAuth موزیلا دریافت نشد: " + FenixPlan.fxaText(r.status, FenixPlan.errno(r.body))
            if (!FenixPlan.vpnScope(r.body)) return fail(FenixPlan.NOT_ENTITLED, "موزیلا دسترسی VPN را به این ورود نداد")
            val tok = FenixPlan.parseOAuth(r.body, nowSec()) ?: return "پاسخ OAuth موزیلا توکن نداشت"
            var email: String? = null
            try {
                val p = send("GET", FenixPlan.PROFILE_URL, null, tok.access)
                if (p.status == 200) email = FenixPlan.profileEmail(p.body)
            } catch (_: Exception) { /* label falls back to «حساب N» */ }
            val saved = synchronized(lock) {
                val acc = loadAccounts(store)
                FenixPlan.upsert(acc, FenixPlan.accountLabel(email, acc.list.size), tok)
                val ok = saveAccounts(store, acc)
                if (ok) store.remove(KEY_PENDING)
                ok
            }
            if (!saved) return (lastStoreError ?: "ذخیره‌گاه حساب‌های فایرفاکس خوانا نیست") +
                " — اول از حساب فایرفاکس «خروج» بزنید تا ذخیره‌گاه خراب پاک شود، بعد دوباره وارد شوید"
            // Guardian: switch the free allowance on (harmless when already on), then read the quota.
            // A failure here does not undo the sign-in; it is reported via lastError like Windows logs it.
            try {
                val a = send("POST", FenixPlan.FPN + "/activate", null, tok.access)
                if (a.status != 200) fail(FenixPlan.statusError(a.status) ?: FenixPlan.SERVER_ERR)
            } catch (e: CheckNeeded) {
                fail(FenixPlan.BROWSER_CHECK, FenixPlan.checkText(e.host))
            } catch (_: Exception) { /* quota read below reports the real state */ }
            val passToken = pass(ctx, null)
            if (passToken == null && lastError == null) fail(FenixPlan.SERVER_ERR)
            null
        } catch (e: CheckNeeded) {
            fail(FenixPlan.BROWSER_CHECK, FenixPlan.checkText(e.host))
        } catch (_: Exception) {
            fail(FenixPlan.SERVER_ERR, "حساب موزیلا / Guardian جواب نداد")
        }
    }

    // ── quota ──
    /** Stored quota line of the active account ("X از Y گیگابایت مانده"); null = never read / signed out. */
    fun quotaText(ctx: Context): String? {
        val a = activeAccount(ctx) ?: return null
        return if (a.quotaAt > 0) a.quotaLine else lastQuota
    }

    /**
     * Re-read the active account's quota from Guardian (one proxy pass; the X-Quota-* headers
     * carry the numbers). Returns the fresh quota line; null = failure ([lastError] says why)
     * or Guardian sent no quota headers.
     * Blocking network work.
     */
    fun refreshQuota(ctx: Context): String? {
        val a = activeAccount(ctx) ?: run { fail(FenixPlan.LOGIN_NEEDED); return null }
        return if (pass(ctx, a.id) != null) quotaText(ctx) else null
    }

    /** Re-read every account's quota; returns label → quota line (null line = that read failed). */
    fun refreshAllQuotas(ctx: Context): List<Pair<String, String?>> =
        accounts(ctx).map { a ->
            val line = if (pass(ctx, a.id) != null)
                accounts(ctx).firstOrNull { it.id == a.id }?.quotaLine else null
            a.label to line
        }

    // ── connect ──
    /**
     * Whole xray config for connecting: refresh the access token if due → Guardian proxy pass →
     * Fastly server list (cached copy when the fetch fails) → server by the fenix.country pick
     * ("fastest" measures TCP latency per country first) → SOCKS on [port] → Mozilla HTTPS proxy.
     * Null on failure, with [lastErrorCode]/[lastError] set; [lastTitle] names the picked server.
     * Contains the proxy pass: hand it to the engine, never to a log. Blocking network work.
     */
    fun xrayConfigOrNull(ctx: Context, port: Int = PORT, countryOverride: String? = null): String? =
        xrayConfigWithExpiry(ctx, port, countryOverride)?.first

    /** field1 stability: config + ITS pass expiry together — a shared lastPassExpiry let another candidate's
     *  build/renewal move this candidate's renewal clock (pass expired under a live tunnel). */
    fun xrayConfigWithExpiry(ctx: Context, port: Int = PORT, countryOverride: String? = null): Pair<String, Long?>? {
        lastErrorCode = null; lastError = null
        val pass = pass(ctx, null) ?: return null
        lastPassExpiry = FenixPlan.expiry(pass)
        val servers = servers(ctx)
        if (servers.isEmpty()) { fail(FenixPlan.NO_SERVER); return null }
        // «مرورگرها»: a locked country (or "" = Mozilla pick) overrides the saved pick, never writes it.
        val pick = if (countryOverride == null) country(ctx)
            else if (countryOverride.length == 2) countryOverride else FenixPlan.MOZILLA_PICK
        val latency = if (pick == FenixPlan.FASTEST_PICK) latencies(servers) else null
        val sv = FenixPlan.pick(servers, pick, latency) ?: run { fail(FenixPlan.NO_SERVER); return null }
        lastTitle = "Firefox VPN " + sv.name + " (" + sv.cc + ")"
        return FenixPlan.xrayConfig(sv, pass, port) to FenixPlan.expiry(pass)
    }

    /** Full Mozilla country codes known so far (cached server list, no network): the UI list is never truncated
     *  to the hardcoded fallback once a list was ever fetched. Empty = cold start, fallback applies. */
    fun knownCountries(ctx: Context): List<String> = try {
        FenixPlan.countries(FenixPlan.parseServers(App.prefs(ctx).getString(KEY_SERVER_CACHE, null))).map { it.cc }
    } catch (_: Exception) { emptyList() }

    /** Fastly servers from Firefox's Remote Settings (cached copy when the fetch fails). */
    fun servers(ctx: Context): List<FenixPlan.Server> {
        try {
            val c = open(FenixPlan.SERVER_LIST, 15)
            c.setRequestProperty("User-Agent", "RahVPN/" + VERSION)
            val js = readBody(c)
            if (c.responseCode == 200) {
                val l = FenixPlan.parseServers(js)
                if (l.isNotEmpty()) {
                    App.prefs(ctx).edit().putString(KEY_SERVER_CACHE, js).apply()
                    return l
                }
            }
        } catch (_: Exception) { /* fall through to the cache */ }
        return try {
            FenixPlan.parseServers(App.prefs(ctx).getString(KEY_SERVER_CACHE, null))
        } catch (_: Exception) { emptyList() }
    }

    /** TCP connect latency to one server per country (for "fastest"); host → milliseconds. */
    fun latencies(servers: List<FenixPlan.Server>): Map<String, Int> {
        // axis2: measure REC too (countries() omits it, so "fastest" could never pick it)
        val targets = FenixPlan.countries(servers) +
            servers.filter { it.cc == "REC" && FenixPlan.countries(servers).none { t -> t.host == it.host } }
        if (targets.isEmpty()) return emptyMap()
        val out = HashMap<String, Int>()
        val pool = Executors.newFixedThreadPool(minOf(16, targets.size))
        val done = CountDownLatch(targets.size)
        for (sv in targets) pool.execute {
            val t0 = System.nanoTime()
            try {
                Socket().use { s ->
                    s.connect(InetSocketAddress(sv.host, sv.port), 3000)
                    synchronized(out) { out[sv.host] = ((System.nanoTime() - t0) / 1_000_000).toInt() }
                }
            } catch (_: Exception) { /* unreachable country: no measurement, pick falls back */ }
            done.countDown()
        }
        try { done.await(4, TimeUnit.SECONDS) } catch (_: InterruptedException) { Thread.currentThread().interrupt() }
        pool.shutdownNow()
        return out
    }

    // ── token / pass plumbing (Windows AccessAsync / PassAsync) ──
    /** A valid FxA access token (refreshed 2 minutes before expiry, or now when [force]); null + [lastError] on failure. */
    private fun access(ctx: Context, force: Boolean, accountId: String?): String? {
        val store = SecureStore(ctx)
        val acc = loadAccounts(store)
        val a = (if (accountId == null) acc.active else acc.list.firstOrNull { it.id == accountId })
            ?: run { fail(FenixPlan.LOGIN_NEEDED); return null }
        val s = a.tok
        if (!force && !FenixPlan.accessDue(s.exp, nowSec())) return s.access
        if (s.refresh.isNullOrEmpty()) { removeAccount(ctx, a.id); fail(FenixPlan.LOGIN_NEEDED); return null }
        val r = try {
            send("POST", FenixPlan.TOKEN_URL, FenixPlan.refreshBody(s.refresh, s.client), null)
        } catch (e: CheckNeeded) { fail(FenixPlan.BROWSER_CHECK, FenixPlan.checkText(e.host)); return null }
          catch (_: Exception) { fail(FenixPlan.SERVER_ERR); return null }
        if (FenixPlan.refreshSignedOut(r.status)) { removeAccount(ctx, a.id); fail(FenixPlan.LOGIN_NEEDED); return null }
        if (r.status != 200) { fail(FenixPlan.SERVER_ERR); return null }
        val n = FenixPlan.parseOAuth(r.body, nowSec(), s.refresh, s.client)
            ?: run { fail(FenixPlan.SERVER_ERR); return null }
        synchronized(lock) {
            val fresh = loadAccounts(store)
            fresh.list.firstOrNull { it.id == a.id }?.let { it.tok = n; saveAccounts(store, fresh) }
        }
        return n.access
    }

    /**
     * A fresh proxy pass (GET /api/v1/fpn/token). A rejected access token (401/403) is refreshed
     * once (403: the free allowance is switched on again too); still 401 → signed out (E180),
     * 403 → E181, 429 → E182 (quota), 406 twice → E186. Never opens a browser page.
     * Also refreshes the stored quota of that account from the X-Quota-* headers.
     */
    private fun pass(ctx: Context, accountId: String?): String? {
        var access = access(ctx, false, accountId) ?: return null
        var attempt = 0
        while (true) {
            val r = try {
                send("GET", FenixPlan.FPN + "/token", null, access)
            } catch (e: CheckNeeded) { fail(FenixPlan.BROWSER_CHECK, FenixPlan.checkText(e.host)); return null }
              catch (_: Exception) { fail(FenixPlan.SERVER_ERR); return null }
            if (FenixPlan.rejected(r.status) && attempt == 0) {
                attempt++
                access = access(ctx, true, accountId) ?: return null
                if (r.status == 403) try {
                    send("POST", FenixPlan.FPN + "/activate", null, access)
                } catch (e: CheckNeeded) { fail(FenixPlan.BROWSER_CHECK, FenixPlan.checkText(e.host)); return null }
                  catch (_: Exception) { /* the retry below reports the real state */ }
                continue
            }
            if (r.status == 200) {
                val limit = header(r.headers, "X-Quota-Limit")
                val remaining = header(r.headers, "X-Quota-Remaining")
                lastQuota = FenixPlan.quotaText(limit, remaining) ?: lastQuota
                val ql = limit?.toLongOrNull(); val qr = remaining?.toLongOrNull()
                if (ql != null && qr != null) synchronized(lock) {
                    val store = SecureStore(ctx)
                    val acc = loadAccounts(store)
                    val a = if (accountId == null) acc.active else acc.list.firstOrNull { it.id == accountId }
                    if (a != null) { a.quotaLimit = ql; a.quotaRemaining = qr; a.quotaAt = nowSec(); saveAccounts(store, acc) }
                }
                val pass = FenixPlan.passToken(r.body)
                if (pass == null) fail(FenixPlan.SERVER_ERR)
                return pass
            }
            val err = FenixPlan.statusError(r.status) ?: FenixPlan.SERVER_ERR
            if (r.status == 401) {
                val a = if (accountId == null) activeAccount(ctx) else accounts(ctx).firstOrNull { it.id == accountId }
                if (a != null) removeAccount(ctx, a.id)
            }
            fail(err)
            return null
        }
    }

    // ── HTTPS (control plane only; the tunnel itself is xray's) ──
    class Resp(val status: Int, val body: String, val headers: Map<String, String>)

    /** Case-insensitive header lookup over a flattened header map. */
    fun header(headers: Map<String, String>, name: String): String? =
        headers.entries.firstOrNull { it.key.equals(name, ignoreCase = true) }?.value

    /** Mozilla's CDN answered 406 (not-a-browser check) at this host, also with the second agent. */
    private class CheckNeeded(val host: String) : IOException(host)

    /**
     * One control-plane call (OAuth token host, profile, or Guardian) with the control-plane agent
     * ([FenixPlan.API_AGENT], never a browser «Mozilla/5.0» one). A 406 is tried once more with
     * [FenixPlan.ALT_AGENT]; a second 406 → [CheckNeeded] (E186). No browser is opened.
     * Direct connection (Proxy.NO_PROXY): sign-in/quota ride whatever tunnel the system has.
     */
    private fun send(method: String, url: String, body: String?, bearer: String?): Resp {
        var attempt = 0
        while (true) {
            val c = open(url, 25)
            c.requestMethod = method
            c.setRequestProperty("User-Agent", if (attempt == 0) FenixPlan.API_AGENT else FenixPlan.ALT_AGENT)
            c.setRequestProperty("Accept", "application/json")
            if (bearer != null) c.setRequestProperty("Authorization", "Bearer " + bearer)
            if (body != null || method == "POST") {
                c.doOutput = true
                c.setRequestProperty("Content-Type", "application/json")
                val bytes = (body ?: "").toByteArray(Charsets.UTF_8)
                c.setFixedLengthStreamingMode(bytes.size)
                c.outputStream.use { it.write(bytes) }
            }
            val status = c.responseCode
            val text = readBody(c)
            val headers = HashMap<String, String>()
            for ((k, v) in c.headerFields) if (k != null && v.isNotEmpty()) headers[k] = v[0]
            c.disconnect()
            if (FenixPlan.retryAfterCheck(status, attempt)) { attempt++; continue }
            if (status == 406) throw CheckNeeded(URL(url).host)
            return Resp(status, text, headers)
        }
    }

    private fun open(url: String, timeoutSec: Int): HttpURLConnection {
        val c = URL(url).openConnection(Proxy.NO_PROXY) as HttpURLConnection
        c.connectTimeout = timeoutSec * 1000
        c.readTimeout = timeoutSec * 1000
        c.useCaches = false
        return c
    }

    private fun readBody(c: HttpURLConnection): String {
        val stream = try { c.inputStream } catch (_: Exception) { c.errorStream } ?: return ""
        return stream.use { it.readBytes().toString(Charsets.UTF_8) }
    }
}
