package com.rahvpn.app

import android.content.Context
import java.net.HttpURLConnection
import java.net.URL
import java.util.Base64

/**
 * Network/disk side of the Proton in-app account (ProtonPlan is pure). Password only in the SRP
 * computation: never sent, stored or logged. Session tokens + Ed25519 seed in SecureStore
 * (AndroidKeyStore AES-GCM). Calls ride the connected method's SOCKS when one is up (the app is
 * excluded from the TUN and the API may be filtered directly). Blocking: background thread only.
 */
object ProtonNet {
    private const val KEY_SESSION = "proton.session"
    private const val MAX_BODY_BYTES = 8 * 1024 * 1024
    @Volatile var lastError: String? = null
        private set
    @Volatile var lastStoreError: String? = null
        private set
    @Volatile var lastSyncCount: Int = 0
        private set
    private val lock = Any()
    private fun nowSec() = System.currentTimeMillis() / 1000
    private fun fail(msg: String): String { lastError = msg; return msg }

    fun session(ctx: Context): ProtonPlan.Stored? = load(SecureStore(ctx))
    fun signedIn(ctx: Context): Boolean = session(ctx) != null
    fun load(store: KeyValueStore): ProtonPlan.Stored? {
        return try {
            val raw = store.get(KEY_SESSION)
            val s = ProtonPlan.parseStored(raw)
            lastStoreError = if (store.isCorrupt(KEY_SESSION) || (raw != null && s == null))
                "ذخیره‌گاه نشست Proton خوانا نیست؛ دست نخورد" else null
            s
        } catch (e: Exception) {
            lastStoreError = "ذخیره‌گاه نشست Proton خوانا نیست (" + e.javaClass.simpleName + ")؛ دست نخورد"
            null
        }
    }
    fun save(store: KeyValueStore, s: ProtonPlan.Stored): Boolean {
        load(store)
        if (lastStoreError != null) return false
        store.put(KEY_SESSION, ProtonPlan.storedText(s))
        return true
    }
    fun signOut(ctx: Context) {
        synchronized(lock) { SecureStore(ctx).remove(KEY_SESSION) }
        lastStoreError = null; lastError = null
    }

    class Resp(val status: Int, val body: String)
    private fun call(method: String, path: String, json: String?, sess: ProtonPlan.Stored?, uplinkPort: Int): Resp {
        val c = URL(ProtonPlan.API + path).openConnection(GhostNet.proxyFor(uplinkPort)) as HttpURLConnection
        c.connectTimeout = 20_000; c.readTimeout = 20_000; c.useCaches = false
        c.instanceFollowRedirects = false
        c.requestMethod = method
        c.setRequestProperty("Accept", "application/vnd.protonmail.v1+json")
        c.setRequestProperty("x-pm-appversion", ProtonPlan.APP_VERSION)
        c.setRequestProperty("User-Agent", ProtonPlan.USER_AGENT)
        if (sess != null) {
            c.setRequestProperty("Authorization", "Bearer " + sess.accessToken)
            c.setRequestProperty("x-pm-uid", sess.uid)
        }
        if (json != null) {
            c.doOutput = true
            c.setRequestProperty("Content-Type", "application/json")
            val bytes = json.toByteArray(Charsets.UTF_8)
            c.setFixedLengthStreamingMode(bytes.size)
            c.outputStream.use { it.write(bytes) }
        }
        val status = c.responseCode
        val stream = try { c.inputStream } catch (_: Exception) { c.errorStream }
        val text = stream?.use { input ->
            val buf = ByteArray(MAX_BODY_BYTES); var n = 0
            while (n < buf.size) { val r = input.read(buf, n, buf.size - n); if (r < 0) break; n += r }
            String(buf, 0, n, Charsets.UTF_8)
        } ?: ""
        c.disconnect()
        return Resp(status, text)
    }
    private fun netError(e: Exception, uplink: Int) = "به Proton نرسیدیم (" + GhostNet.exceptionText(e) + ")" +
        if (uplink == 0) "؛ اگر فیلتر است اول یک روش دیگر را وصل کنید، بعد وارد شوید" else ""

    /** SRP login (+TOTP) then sync. Null = ready; else Persian error. */
    fun login(ctx: Context, username: String, password: String, code2fa: String?): String? {
        val uplink = GhostNet.effectiveUplink(0, State.socksPort)
        return try {
            val infoResp = call("POST", "/core/v4/auth/info", ProtonPlan.authInfoBody(username), null, uplink)
            val info = ProtonPlan.parseAuthInfo(infoResp.body, username)
            if (!info.ok) return fail(ProtonPlan.errorText(if (info.error != 0) info.error else ProtonPlan.code(infoResp.body)))
            val proofs = ProtonPlan.generateProofs(info, password)
                ?: return fail("ورود Proton کامل نشد؛ دوباره تلاش کنید")
            val authResp = call("POST", "/core/v4/auth",
                ProtonPlan.authBody(info.username!!, proofs.clientEphemeral, proofs.clientProof, info.srpSession!!), null, uplink)
            val sess = ProtonPlan.parseSession(authResp.body)
            if (!sess.ok) return fail(ProtonPlan.errorText(if (sess.error != 0) sess.error else ProtonPlan.code(authResp.body)))
            if (sess.serverProof != null && sess.serverProof != proofs.expectedServerProof)
                return fail("پاسخ سرور Proton معتبر نبود؛ ورود متوقف شد")
            val stored = ProtonPlan.Stored(info.username, sess.uid!!, sess.accessToken!!,
                sess.refreshToken ?: "", session(ctx)?.edSeed ?: "", 0)
            if (sess.needTwoFa || sess.needFido) {
                if (code2fa.isNullOrBlank()) return fail(
                    if (sess.needFido && !sess.needTwoFa) "حساب Proton کلید امنیتی (FIDO2) می‌خواهد که در راه پشتیبانی نمی‌شود"
                    else "کد دومرحله‌ای Proton را هم وارد کنید")
                val tf = call("POST", "/core/v4/auth/2fa", ProtonPlan.twoFaBody(code2fa), stored, uplink)
                val c = ProtonPlan.code(tf.body)
                if (c != 0 && c != 1000) return fail("کد دومرحله‌ای Proton درست نبود ($c)")
            }
            if (stored.edSeed.isEmpty())
                stored.edSeed = Base64.getEncoder().encodeToString(ProtonPlan.randomBytes(32))
            if (!synchronized(lock) { save(SecureStore(ctx), stored) })
                return fail((lastStoreError ?: "ذخیره‌گاه نشست Proton خوانا نیست") +
                    " — اول از حساب Proton «خروج» بزنید، بعد دوباره وارد شوید")
            State.log("Proton: وارد شدید (${stored.username})؛ رمز ذخیره نشد")
            val err = sync(ctx)
            if (err != null) State.log("Proton: ورود شد ولی گرفتن سرورها نشد: $err")
            err
        } catch (e: Exception) { fail(netError(e, uplink)) }
    }

    private fun refresh(ctx: Context, stored: ProtonPlan.Stored, uplink: Int): Boolean {
        if (stored.refreshToken.isEmpty()) return false
        return try {
            val r = call("POST", "/auth/v4/refresh", ProtonPlan.refreshBody(stored.refreshToken), stored, uplink)
            val sess = ProtonPlan.parseSession(r.body)
            if (!sess.ok) return false
            stored.accessToken = sess.accessToken!!
            if (!sess.refreshToken.isNullOrEmpty()) stored.refreshToken = sess.refreshToken
            if (!sess.uid.isNullOrEmpty()) stored.uid = sess.uid
            synchronized(lock) { save(SecureStore(ctx), stored) }
            true
        } catch (_: Exception) { false }
    }

    /** Logicals + certificate + configs into WgStore (merge: official-site downloads kept). */
    fun sync(ctx: Context): String? {
        val stored = session(ctx) ?: return fail(lastStoreError ?: "اول وارد حساب Proton شوید")
        val uplink = GhostNet.effectiveUplink(0, State.socksPort)
        return try {
            var r = call("GET", "/vpn/v1/logicals", null, stored, uplink)
            if (r.status == 401 && refresh(ctx, stored, uplink))
                r = call("GET", "/vpn/v1/logicals", null, stored, uplink)
            val c = ProtonPlan.code(r.body)
            if (c != 0 && c != 1000) return fail(ProtonPlan.errorText(c))
            val logicals = ProtonPlan.parseLogicals(r.body)
            var picks = ProtonPlan.picks(logicals, 0)
            if (picks.isEmpty()) picks = ProtonPlan.picks(logicals, 99)
            if (picks.isEmpty()) return fail("فهرست سرورهای Proton برای این حساب خالی آمد؛ کمی بعد «تازه‌کردن سرورها» را بزنید")
            var seed = try { Base64.getDecoder().decode(stored.edSeed) } catch (_: Exception) { ByteArray(0) }
            if (seed.size != 32) {
                seed = ProtonPlan.randomBytes(32)
                stored.edSeed = Base64.getEncoder().encodeToString(seed)
            }
            val cert = call("POST", "/vpn/v1/certificate",
                ProtonPlan.certificateBody(ProtonPlan.publicKeyPem(seed), "RahVPN"), stored, uplink)
            val cc = ProtonPlan.code(cert.body)
            if (cc != 0 && cc != 1000) return fail("ثبت کلید در Proton نشد: " + ProtonPlan.errorText(cc))
            stored.certExpiresAt = ProtonPlan.parseCertExpiry(cert.body)
            synchronized(lock) { save(SecureStore(ctx), stored) }
            val imports = ProtonPlan.imports(picks, ProtonPlan.wgPrivateKey(seed), nowSec(), stored.certExpiresAt)
            val total = WgStore.addImportsDetailed(ctx, WgConfigPlan.Source.Proton, imports)
            if (total < 0) return fail("ذخیره‌گاه کانفیگ Proton خوانا نیست و دست نخورد")
            lastSyncCount = imports.size; lastError = null
            State.log("Proton: ${imports.size} سرور آماده شد (مجموع آماده: $total)؛ «اتصال» را بزنید")
            null
        } catch (e: Exception) { fail(netError(e, uplink)) }
    }
}
