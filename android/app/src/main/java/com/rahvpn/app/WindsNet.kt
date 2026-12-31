package com.rahvpn.app

import android.content.Context
import java.net.HttpURLConnection
import java.net.Proxy
import java.net.URL

/**
 * Network / disk side of the Windscribe in-app account (WindsPlan is the pure logic).
 *
 * Like the official app: username/password (+ 2FA, + ASCII captcha when asked) go to
 * AuthToken/login once and the password is then forgotten — never stored, never logged.
 * Only the session token is kept, in [SecureStore] (AndroidKeyStore AES-GCM). A sync refreshes
 * the session (Session), reads Inventory/locations + Inventory/servers + PortMap, registers a
 * fresh on-device X25519 public key (WgConfigs/init — the private key never leaves the device),
 * builds WireGuard configs for every server the account is allowed to use and stores them via
 * [WgStore] so the existing Windscribe method connects with them; ServerCredentials +
 * ServerConfigs fill the OpenVPN fallback store the same way.
 *
 * Calls ride the currently connected method's SOCKS when one is up (the app itself is excluded
 * from the TUN, and api.windscribe.com may be filtered directly in Iran — sign in / sync while
 * another method is connected if direct fails). Every call here is BLOCKING: background thread
 * only. Failures set [lastErrorCode]/[lastError] for the UI/log, secrets never included.
 */
object WindsNet {
    private const val KEY_SESSION = "windscribe.session"
    private const val KEY_OVPN_CREDS = "windscribe.ovpncreds"
    private const val MAX_BODY_BYTES = 4 * 1024 * 1024
    /** Inventory/servers refresh is one call per allowed group; cap the sync's call count. */
    const val MAX_SERVER_GROUPS = 60

    @Volatile var lastErrorCode: String? = null
        private set
    @Volatile var lastError: String? = null
        private set
    /** Debug 5b: corrupt/unreadable session store is not "signed out". */
    @Volatile var lastStoreError: String? = null
        private set

    private val lock = Any()
    private fun nowSec() = System.currentTimeMillis() / 1000
    private fun fail(code: String, detail: String? = null): String {
        lastErrorCode = code
        lastError = "[$code] " + (detail ?: WindsPlan.text(code))
        return lastError!!
    }
    private fun clearError() { lastErrorCode = null; lastError = null }

    // ── session (disk) ──
    fun session(ctx: Context): WindsPlan.Session? = loadSession(SecureStore(ctx))
    fun signedIn(ctx: Context): Boolean = session(ctx) != null

    fun loadSession(store: KeyValueStore): WindsPlan.Session? {
        return try {
            val raw = store.get(KEY_SESSION)
            val s = WindsPlan.parseSessionStore(raw)
            lastStoreError = if (store.isCorrupt(KEY_SESSION) || (raw != null && s == null))
                "ذخیره‌گاه نشست Windscribe خوانا نیست؛ دست نخورد" else null // debug 5b: corrupt != absent
            s
        } catch (e: Exception) {
            lastStoreError = "ذخیره‌گاه نشست Windscribe خوانا نیست (" + e.javaClass.simpleName + ")؛ دست نخورد"
            null
        }
    }

    /** Debug 5b: false = existing store is corrupt/unreadable and was left untouched. */
    fun saveSession(store: KeyValueStore, s: WindsPlan.Session): Boolean {
        loadSession(store) // re-check the on-disk store
        if (lastStoreError != null) return false // debug 5b: corrupt winds session kept untouched
        store.put(KEY_SESSION, WindsPlan.sessionStoreText(s))
        return true
    }

    /**
     * Sign out: session + OpenVPN credentials/configs are deleted (explicit sign-out also
     * recovers a corrupt store). Built WireGuard configs stay until «حذف همهٔ کانفیگ‌ها» —
     * they are this device's key pair, not the account password.
     */
    fun signOut(ctx: Context) {
        synchronized(lock) {
            val store = SecureStore(ctx)
            store.remove(KEY_SESSION); store.remove(KEY_OVPN_CREDS)
        }
        WgStore.clearOvpn(ctx, WgConfigPlan.Source.Windscribe)
        lastStoreError = null; clearError()
    }

    fun ovpnCredentials(ctx: Context): WindsPlan.OvpnCredentials? =
        WindsPlan.parseCredentialsStore(SecureStore(ctx).get(KEY_OVPN_CREDS))

    // ── login ──
    /**
     * Sign in and, on success, sync servers/configs right away. Returns the plan outcome:
     * Ok (session saved; [lastError] may still hold a sync warning), NeedCaptcha (show the
     * ASCII art, ask again with the solution), NeedTwoFa, or Error. The password is used for
     * this one call and never stored or logged. Blocking network work.
     */
    fun login(ctx: Context, username: String, password: String, twoFa: String?,
              captchaSolution: String?, captchaId: String?): WindsPlan.Outcome {
        val uplink = GhostNet.effectiveUplink(0, State.socksPort)
        val outcome = try {
            val r = call("POST", "AuthToken/login",
                WindsPlan.loginForm(username, password, twoFa, captchaSolution, captchaId), null, uplink)
            WindsPlan.loginOutcome(r.status, r.body)
        } catch (e: Exception) {
            WindsPlan.Outcome(WindsPlan.OutcomeKind.Error, code = WindsPlan.API_DOWN,
                message = WindsPlan.text(WindsPlan.API_DOWN) + " (" + GhostNet.exceptionText(e) + ")" +
                    if (uplink == 0) " — اول یک روش با خروجی غیرایرانی را وصل کنید، بعد وارد شوید" else "")
        }
        if (outcome.kind != WindsPlan.OutcomeKind.Ok) {
            fail(outcome.code, outcome.message)
            return outcome
        }
        val saved = synchronized(lock) { saveSession(SecureStore(ctx), outcome.session!!) }
        if (!saved) {
            val msg = (lastStoreError ?: "ذخیره‌گاه نشست Windscribe خوانا نیست") +
                " — اول از حساب Windscribe «خروج» بزنید تا ذخیره‌گاه خراب پاک شود، بعد دوباره وارد شوید"
            fail(WindsPlan.LOGIN, msg)
            return WindsPlan.Outcome(WindsPlan.OutcomeKind.Error, code = WindsPlan.LOGIN, message = msg)
        }
        State.log("Windscribe: ورود انجام شد (حساب ${if (outcome.session!!.premium) "پولی" else "رایگان"})")
        // First sync right away so Connect is ready; a sync failure keeps the session and
        // surfaces as a warning the refresh row can retry, not as a failed login.
        val syncErr = sync(ctx)
        if (syncErr != null) State.log("Windscribe: ورود شد ولی گرفتن سرورها نشد: $syncErr")
        return outcome
    }

    // ── session refresh + sync ──
    /**
     * Refresh the stored session from the Session endpoint (traffic/premium/rotation).
     * Null = refreshed (or no session stored); otherwise a Persian error line. A 401 means the
     * session is dead: it is cleared locally so the UI asks for a fresh login. Blocking.
     */
    fun refreshSession(ctx: Context, uplinkPort: Int = GhostNet.effectiveUplink(0, State.socksPort)): String? {
        val cur = session(ctx) ?: return fail(WindsPlan.LOGIN)
        return try {
            val r = call("GET", "Session?" + WindsPlan.commonQuery(), null, cur.token, uplinkPort)
            if (r.status == 401 || r.status == 403) {
                synchronized(lock) { SecureStore(ctx).remove(KEY_SESSION) }
                return fail(WindsPlan.LOGIN, "نشست Windscribe منقضی شده؛ دوباره وارد شوید")
            }
            val fresh = if (r.status in 200..299 && WindsPlan.errorCode(r.body) == null)
                WindsPlan.parseSession(r.body, cur) else null
            if (fresh == null) {
                val code = WindsPlan.statusError(r.status, r.body)
                return fail(code, WindsPlan.text(code) +
                    (WindsPlan.errorMessage(r.body)?.let { " ($it)" } ?: ""))
            }
            synchronized(lock) { saveSession(SecureStore(ctx), fresh) }
            clearError(); null
        } catch (e: Exception) {
            fail(WindsPlan.API_DOWN, WindsPlan.text(WindsPlan.API_DOWN) +
                " (" + GhostNet.exceptionText(e) + ")")
        }
    }

    class SyncResult(val wgCount: Int, val ovpnCount: Int, val countries: List<String>, val quota: String?)

    /** Last successful sync summary for the account row; null = none this run. */
    @Volatile var lastSync: SyncResult? = null
        private set

    /**
     * Full sync: Session refresh → Inventory/locations → Inventory/servers (allowed groups,
     * capped) → PortMap → WgConfigs/init with a fresh on-device key pair → build + store
     * WireGuard configs for allowed servers (WgStore, replace) → ServerCredentials +
     * ServerConfigs OpenVPN fallback (best-effort: its failure is logged, not fatal).
     * Null = synced ([lastSync] says what landed); otherwise a Persian error line and the
     * previously stored configs are left untouched. Blocking network work.
     */
    fun sync(ctx: Context): String? {
        val uplink = GhostNet.effectiveUplink(0, State.socksPort)
        refreshSession(ctx, uplink)?.let { return it }
        val sess = session(ctx) ?: return fail(WindsPlan.LOGIN)
        return try {
            val locResp = call("GET", "Inventory/locations?" + WindsPlan.commonQuery(), null, sess.token, uplink)
            val locations = if (locResp.status in 200..299) WindsPlan.parseLocations(locResp.body) else emptyList()
            if (locations.isEmpty()) {
                val code = if (locResp.status in 200..299) WindsPlan.NO_SERVER
                    else WindsPlan.statusError(locResp.status, locResp.body)
                return fail(code, WindsPlan.text(code) +
                    (WindsPlan.errorMessage(locResp.body)?.let { " ($it)" } ?: ""))
            }
            val pick = WgStore.country(ctx, WgConfigPlan.Source.Windscribe)
            val allowed = WindsPlan.allowedGroups(locations, sess.premium, pick)
            if (allowed.isEmpty()) return fail(WindsPlan.NO_SERVER)

            // Fresh nodes per allowed group; a failed group falls back to the locations nodes.
            val serversByGroup = HashMap<Long, List<WindsPlan.Node>>()
            for ((_, group) in allowed.take(MAX_SERVER_GROUPS)) {
                if (group.id <= 0) continue
                try {
                    val r = call("GET", "Inventory/servers/" + group.id + "?" + WindsPlan.commonQuery(),
                        null, sess.token, uplink)
                    if (r.status in 200..299) {
                        val nodes = WindsPlan.parseServers(r.body)
                        if (nodes.isNotEmpty()) serversByGroup[group.id] = nodes
                    }
                } catch (_: Exception) { /* locations nodes below */ }
            }

            val portMap = try {
                val r = call("GET", "PortMap?" + WindsPlan.commonQuery(), null, sess.token, uplink)
                if (r.status in 200..299) WindsPlan.parsePortMap(r.body) else emptyMap()
            } catch (_: Exception) { emptyMap() }
            val wgPort = WindsPlan.wgPort(portMap)

            // On-device X25519: only the public key is registered, the private key stays here
            // and inside the encrypted config store.
            val (priv, pub) = GhostNet.newKeyPair()
            val initResp = call("POST", "WgConfigs/init", WindsPlan.wgInitForm(sess.token, pub), sess.token, uplink)
            val init = if (initResp.status in 200..299) WindsPlan.parseWgInit(initResp.body) else null
            if (init == null) {
                val code = if (initResp.status in 200..299) WindsPlan.CONFIG
                    else WindsPlan.statusError(initResp.status, initResp.body)
                return fail(code, WindsPlan.text(code) +
                    (WindsPlan.errorMessage(initResp.body)?.let { " ($it)" } ?: ""))
            }

            val imports = WindsPlan.buildWgImports(locations, serversByGroup, sess.premium, pick,
                priv, init, wgPort, nowSec())
            if (imports.isEmpty()) return fail(WindsPlan.NO_SERVER,
                "سرور مجاز Windscribe با کانفیگ سالم پیدا نشد")
            val stored = WgStore.saveImportsDetailed(ctx, WgConfigPlan.Source.Windscribe, imports)
            if (stored <= 0) return fail(WindsPlan.CONFIG,
                WgStore.lastStoreError ?: "ذخیرهٔ کانفیگ‌های Windscribe نشد")

            val ovpnCount = syncOpenVpn(ctx, sess, locations, portMap, uplink)
            val countries = WgStore.countries(ctx, WgConfigPlan.Source.Windscribe)
            lastSync = SyncResult(stored, ovpnCount, countries, WindsPlan.quotaText(session(ctx)))
            clearError()
            State.log("Windscribe: $stored کانفیگ WireGuard برای ${countries.size} کشور ذخیره شد" +
                (if (ovpnCount > 0) "، $ovpnCount کانفیگ OpenVPN" else "") +
                " (پورت WireGuard: $wgPort)")
            null
        } catch (e: Exception) {
            fail(WindsPlan.API_DOWN, WindsPlan.text(WindsPlan.API_DOWN) +
                " (" + GhostNet.exceptionText(e) + ")" +
                if (uplink == 0) " — اول یک روش با خروجی غیرایرانی را وصل کنید" else "")
        }
    }

    /**
     * ServerCredentials + ServerConfigs → OpenVPN store (one config per allowed country).
     * Best-effort: returns how many landed (0 = none; the WireGuard sync still counts).
     * Credentials are stored encrypted beside the session, never logged.
     */
    private fun syncOpenVpn(ctx: Context, sess: WindsPlan.Session, locations: List<WindsPlan.Location>,
                            portMap: Map<String, List<Int>>, uplink: Int): Int {
        return try {
            val credResp = call("POST", "ServerCredentials",
                WindsPlan.secureForm(sess.token), sess.token, uplink)
            val creds = if (credResp.status in 200..299) WindsPlan.parseCredentials(credResp.body) else null
            if (creds != null) synchronized(lock) {
                SecureStore(ctx).put(KEY_OVPN_CREDS, WindsPlan.credentialsStoreText(creds))
            }
            val port = WindsPlan.ovpnPort(portMap)
            val imports = ArrayList<WgConfigPlan.Import>()
            for ((loc, group) in WindsPlan.ovpnTargets(locations, sess.premium,
                WgStore.country(ctx, WgConfigPlan.Source.Windscribe))) {
                val host = WindsPlan.endpoints(group, null).firstOrNull()?.first ?: continue
                try {
                    val r = call("POST", "ServerConfigs",
                        WindsPlan.serverConfigForm(sess.token, host, port), sess.token, uplink)
                    val text = if (r.status in 200..299) WindsPlan.parseServerConfig(r.body) else null
                    if (text != null) imports.add(WgConfigPlan.Import(
                        text, "Windscribe ${loc.cc} ${group.city}".trim(), loc.cc, nowSec(), 0))
                } catch (_: Exception) { /* next country */ }
            }
            if (imports.isEmpty()) 0
            else WgStore.saveOvpnImports(ctx, WgConfigPlan.Source.Windscribe, imports).coerceAtLeast(0)
        } catch (e: Exception) {
            State.log("Windscribe: گرفتن کانفیگ OpenVPN نشد (${GhostNet.exceptionText(e)})؛ WireGuard سر جایش است")
            0
        }
    }

    // ── HTTPS via SOCKS uplink (or direct) ──
    class Resp(val status: Int, val body: String)

    /** SOCKS proxy for the connected method's uplink port; NO_PROXY when direct. */
    fun proxyFor(uplinkPort: Int): Proxy = GhostNet.proxyFor(uplinkPort)

    private fun call(method: String, path: String, formBody: String?, bearer: String?, uplinkPort: Int): Resp {
        val c = URL(WindsPlan.apiUrl(path)).openConnection(proxyFor(uplinkPort)) as HttpURLConnection
        c.connectTimeout = 20_000
        c.readTimeout = 20_000
        c.useCaches = false
        c.instanceFollowRedirects = false // a redirect off api.windscribe.com must not carry the Bearer token
        c.requestMethod = method
        c.setRequestProperty("Accept", "application/json")
        c.setRequestProperty("User-Agent", "RahVPN/" + VERSION)
        if (!bearer.isNullOrEmpty()) c.setRequestProperty("Authorization", "Bearer " + bearer)
        if (formBody != null) {
            c.doOutput = true
            c.setRequestProperty("Content-Type", "application/x-www-form-urlencoded")
            val bytes = formBody.toByteArray(Charsets.UTF_8)
            c.setFixedLengthStreamingMode(bytes.size)
            c.outputStream.use { it.write(bytes) }
        }
        val status = c.responseCode
        val stream = try { c.inputStream } catch (_: Exception) { c.errorStream }
        val text = stream?.use { input ->
            val buf = ByteArray(MAX_BODY_BYTES)
            var n = 0
            while (n < buf.size) {
                val r = input.read(buf, n, buf.size - n)
                if (r < 0) break
                n += r
            }
            String(buf, 0, n, Charsets.UTF_8)
        } ?: ""
        c.disconnect()
        return Resp(status, text)
    }
}
