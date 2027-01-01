package com.rahvpn.app

import java.math.BigInteger
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64

/**
 * Proton in-app account (owner, 2027-01-01): like Windscribe, sign in inside RahVPN and the method
 * is ready — no manual config download. Proton has no public third-party API; this speaks the
 * official clients' internal API (vpn-api.proton.me): SRP login (password never sent, never stored,
 * never logged), optional TOTP 2FA, session refresh, logicals, WireGuard certificate registration
 * for an on-device Ed25519 key (WireGuard private key derived locally). Signup is Proton's official
 * page inside the app; then this login makes the method hot. Official-site multi-download stays as
 * fallback. Pure logic (MiniJson, no Android API) so ProtonPlanTest runs on the JVM.
 * SRP variant (ProtonMail/go-srp): g=2, little-endian, expandHash=SHA512(data||0..3),
 * k=expandHash(g||N) mod N, u=expandHash(A||B), x=expandHash(bcrypt$2y$10$(pw,salt+"proton")||N),
 * M1=expandHash(A||B||S), M2=expandHash(A||M1||S). Server proof verified by the caller.
 */
object ProtonPlan {
    const val API = "https://vpn-api.proton.me"
    const val APP_VERSION = "linux-vpn-gui@6.1.2+x86-64"
    const val USER_AGENT = "ProtonVPN/6.1.2 (Linux; ubuntu/26.04)"
    const val API_NAME_PREFIX = "proton-api-"
    const val MAX_CONFIGS = 80
    const val WG_PORT = 51820
    const val LOGIN_BUTTON = "ورود به Proton"
    const val SIGNUP_BUTTON = "ساخت حساب رایگان Proton"
    const val LOGIN_DESC = "نام کاربری و رمزتان را همین‌جا بزنید تا سرورهای حسابتان خودشان گرفته شوند؛ بعد فقط «اتصال» را می‌زنید. رمز ذخیره نمی‌شود و کانفیگی دانلود نمی‌کنید. اگر ورود مستقیم جواب نداد، اول یک روش دیگر را وصل کنید و بعد وارد شوید."
    const val SIGNUP_DESC = "حساب ندارید؟ همین‌جا در صفحهٔ رسمی Proton بسازید؛ بعد برگردید و «ورود به Proton» را بزنید تا روش خودش آماده شود."

    private fun obj(o: Any?): Map<*, *>? = o as? Map<*, *>
    private fun arr(o: Any?, k: String): List<*> = (obj(o)?.get(k) as? List<*>) ?: emptyList<Any>()
    private fun sub(o: Any?, k: String): Map<*, *>? = obj(obj(o)?.get(k))
    private fun s(o: Any?, k: String): String? = obj(o)?.get(k) as? String
    private fun n(o: Any?, k: String): Double? = (obj(o)?.get(k) as? Number)?.toDouble()
    private fun root(json: String?): Any? = try { MiniJson.parse((json ?: "").trim()) } catch (_: Exception) { null }
    fun code(json: String?): Int = (n(root(json), "Code") ?: 0.0).toInt()
    private fun j(v: String?): String = "\"" + (v ?: "").replace("\\", "\\\\").replace("\"", "\\\"")
        .replace("\n", "\\n").replace("\r", "") + "\""

    fun errorText(code: Int): String = when (code) {
        8002 -> "نام کاربری یا رمز Proton درست نیست"
        9001 -> "Proton تأیید انسانی (کپچا) خواست؛ یک بار در صفحهٔ رسمی Proton وارد شوید یا کمی بعد دوباره تلاش کنید"
        5003, 5005 -> "نسخهٔ کلاینت Proton در راه قدیمی شده است؛ راه را به‌روز کنید"
        9100 -> "برای گرفتن سرورهای Proton ورود دومرحله‌ای لازم است"
        10013 -> "حساب Proton رمز دوم (صندوق پستی) می‌خواهد؛ این حالت در راه پشتیبانی نمی‌شود"
        else -> "Proton جواب درستی نداد" + if (code > 0) " (کد $code)" else ""
    }

    fun authInfoBody(username: String) = "{\"Username\":${j(username.trim())}}"
    fun authBody(username: String, clientEphemeral: String, clientProof: String, srpSession: String) =
        "{\"Username\":${j(username)},\"ClientEphemeral\":${j(clientEphemeral)},\"ClientProof\":${j(clientProof)},\"SRPSession\":${j(srpSession)}}"
    fun twoFaBody(code: String) = "{\"TwoFactorCode\":${j(code.trim())}}"
    fun refreshBody(refreshToken: String) =
        "{\"ResponseType\":\"token\",\"GrantType\":\"refresh_token\",\"RefreshToken\":${j(refreshToken)},\"RedirectURI\":\"http://protonmail.ch\"}"
    fun certificateBody(publicKeyPem: String, deviceName: String) =
        "{\"ClientPublicKey\":${j(publicKeyPem)},\"ClientPublicKeyMode\":\"EC\",\"Mode\":\"persistent\",\"DeviceName\":${j(deviceName)}," +
            "\"Duration\":\"365 days\",\"Features\":{\"NetShieldLevel\":0,\"RandomNAT\":false,\"PortForwarding\":false,\"SplitTCP\":true}}"

    class AuthInfo(val version: Int, val error: Int, val modulus: String?, val serverEphemeral: String?,
                   val salt: String?, val srpSession: String?, val username: String) {
        val ok get() = error == 0 && modulus != null && serverEphemeral != null && salt != null && srpSession != null
    }
    fun parseAuthInfo(json: String?, username: String): AuthInfo {
        val r = root(json); val c = (n(r, "Code") ?: 0.0).toInt()
        if (c != 0 && c != 1000) return AuthInfo(4, c, null, null, null, null, username.trim())
        return AuthInfo((n(r, "Version") ?: 4.0).toInt(), 0, s(r, "Modulus"), s(r, "ServerEphemeral"),
            s(r, "Salt"), s(r, "SRPSession"), s(r, "Username") ?: username.trim())
    }
    fun modulusBytes(modulus: String?): ByteArray? {
        if (modulus.isNullOrBlank()) return null
        for (line in modulus.split('\n')) {
            val t = line.trim(); if (t.length < 100) continue
            try { val b = Base64.getDecoder().decode(t); if (b.size >= 128) return b } catch (_: Exception) { }
        }
        return try { Base64.getDecoder().decode(modulus.trim()) } catch (_: Exception) { null }
    }
    fun expandHash(data: ByteArray): ByteArray {
        val out = ByteArray(256); val sha = MessageDigest.getInstance("SHA-512")
        for (i in 0..3) { sha.reset(); sha.update(data); sha.update(i.toByte()); sha.digest().copyInto(out, i * 64) }
        return out
    }
    private val BCRYPT_ALPHABET = "./ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789"
    fun bcryptSaltEncode(salt16: ByteArray): String {
        val sb = StringBuilder(); var off = 0
        while (off < salt16.size) {
            var c1 = salt16[off++].toInt() and 0xff; sb.append(BCRYPT_ALPHABET[(c1 shr 2) and 0x3f]); c1 = (c1 and 0x03) shl 4
            if (off >= salt16.size) { sb.append(BCRYPT_ALPHABET[c1 and 0x3f]); break }
            var c2 = salt16[off++].toInt() and 0xff; c1 = c1 or ((c2 shr 4) and 0x0f); sb.append(BCRYPT_ALPHABET[c1 and 0x3f]); c1 = (c2 and 0x0f) shl 2
            if (off >= salt16.size) { sb.append(BCRYPT_ALPHABET[c1 and 0x3f]); break }
            c2 = salt16[off++].toInt() and 0xff; c1 = c1 or ((c2 shr 6) and 0x03)
            sb.append(BCRYPT_ALPHABET[c1 and 0x3f]); sb.append(BCRYPT_ALPHABET[c2 and 0x3f])
        }
        return sb.toString()
    }
    /** Proton password hash x: expandHash(bcrypt$2y$10$ || modulusLE). jBCrypt speaks $2a$; same
     *  EksBlowfish output, prefix rewritten to $2y$ as go-srp feeds it into expandHash. */
    fun hashPassword(password: String, rawSalt: ByteArray, modulusLe: ByteArray): ByteArray {
        val saltFull = rawSalt + "proton".toByteArray(Charsets.US_ASCII)
        val salt16 = saltFull.copyOf(16)
        val hashed = org.mindrot.jbcrypt.BCrypt.hashpw(password, "\$2a\$10\$" + bcryptSaltEncode(salt16))
            .replaceFirst("\$2a\$", "\$2y\$")
        return expandHash(hashed.toByteArray(Charsets.US_ASCII) + modulusLe)
    }
    private fun fromLe(b: ByteArray): BigInteger {
        val t = ByteArray(b.size + 1); b.copyInto(t); return BigInteger(t.reversedArray())
    }
    private fun toLe(v: BigInteger, len: Int): ByteArray {
        val be = v.toByteArray(); val r = ByteArray(len)
        for (i in 0 until minOf(len, be.size)) r[i] = be[be.size - 1 - i]
        return r
    }
    class Proofs(val clientEphemeral: String, val clientProof: String, val expectedServerProof: String)
    fun generateProofs(info: AuthInfo, password: String, secretA: ByteArray? = null): Proofs? {
        val modulusLe = modulusBytes(info.modulus) ?: return null
        val salt: ByteArray; val serverEph: ByteArray
        try {
            salt = Base64.getDecoder().decode(info.salt); serverEph = Base64.getDecoder().decode(info.serverEphemeral)
        } catch (_: Exception) { return null }
        val len = modulusLe.size
        val n = fromLe(modulusLe); val g = BigInteger.valueOf(2)
        val x = fromLe(hashPassword(password, salt, modulusLe))
        val a = fromLe(secretA ?: randomBytes(32)).mod(n - BigInteger.ONE)
            .let { if (it <= BigInteger.ONE) it + BigInteger.valueOf(2) else it }
        val bigA = g.modPow(a, n)
        val aLe = toLe(bigA, len); val bLe = toLe(fromLe(serverEph), len); val gLe = toLe(g, len)
        val k = fromLe(expandHash(gLe + modulusLe)).mod(n)
        val u = fromLe(expandHash(aLe + bLe))
        val v = g.modPow(x, n)
        var bMinusKv = (fromLe(serverEph) - k * v).mod(n); if (bMinusKv.signum() < 0) bMinusKv += n
        val sVal = bMinusKv.modPow((a + u * x).mod(n - BigInteger.ONE), n)
        val sLe = toLe(sVal, len)
        val m1 = expandHash(aLe + bLe + sLe)
        val m2 = expandHash(aLe + m1 + sLe)
        val enc = Base64.getEncoder()
        return Proofs(enc.encodeToString(aLe), enc.encodeToString(m1), enc.encodeToString(m2))
    }
    fun randomBytes(n: Int): ByteArray = ByteArray(n).also { SecureRandom().nextBytes(it) }

    class Session(val uid: String?, val accessToken: String?, val refreshToken: String?,
                  val serverProof: String?, val error: Int, val twoFactor: Int) {
        val ok get() = error == 0 && !accessToken.isNullOrEmpty() && !uid.isNullOrEmpty()
        val needTwoFa get() = (twoFactor and 1) != 0
        val needFido get() = (twoFactor and 2) != 0
    }
    fun parseSession(json: String?): Session {
        val r = root(json); val c = (n(r, "Code") ?: 0.0).toInt()
        if (c != 0 && c != 1000) return Session(null, null, null, null, c, 0)
        return Session(s(r, "UID"), s(r, "AccessToken"), s(r, "RefreshToken"), s(r, "ServerProof"), 0,
            (n(sub(r, "2FA"), "Enabled") ?: 0.0).toInt())
    }
    class Stored(var username: String = "", var uid: String = "", var accessToken: String = "",
                 var refreshToken: String = "", var edSeed: String = "", var certExpiresAt: Long = 0)
    fun storedText(s: Stored) = "{\"username\":${j(s.username)},\"uid\":${j(s.uid)},\"access\":${j(s.accessToken)}," +
        "\"refresh\":${j(s.refreshToken)},\"seed\":${j(s.edSeed)},\"certExp\":${s.certExpiresAt}}"
    fun parseStored(json: String?): Stored? {
        val r = root(json); if (obj(r) == null) return null
        val s = Stored(s(r, "username") ?: "", s(r, "uid") ?: "", s(r, "access") ?: "",
            s(r, "refresh") ?: "", s(r, "seed") ?: "", (n(r, "certExp") ?: 0.0).toLong())
        return if (s.uid.isNotEmpty() && s.accessToken.isNotEmpty()) s else null
    }

    // ── Ed25519 → WireGuard ──
    private val P: BigInteger get() = BigInteger.ONE.shiftLeft(255) - BigInteger.valueOf(19)
    private fun modP(x: BigInteger): BigInteger { val r = x.mod(P); return if (r.signum() < 0) r + P else r }
    fun edPublicKey(seed: ByteArray): ByteArray {
        val h = MessageDigest.getInstance("SHA-512").digest(seed)
        val aBytes = h.copyOf(32); aBytes[0] = (aBytes[0].toInt() and 248).toByte()
        aBytes[31] = ((aBytes[31].toInt() and 63) or 64).toByte()
        val a = fromLe(aBytes); val p = P
        val d = modP(BigInteger.valueOf(-121665) * BigInteger.valueOf(121666).modPow(p - BigInteger.valueOf(2), p))
        val by = modP(BigInteger.valueOf(4) * BigInteger.valueOf(5).modPow(p - BigInteger.valueOf(2), p))
        val xx = modP((by * by - BigInteger.ONE) * modP(d * by * by + BigInteger.ONE).modPow(p - BigInteger.valueOf(2), p))
        var bx = xx.modPow((p + BigInteger.valueOf(3)) / BigInteger.valueOf(8), p)
        if (modP(bx * bx - xx) != BigInteger.ZERO)
            bx = modP(bx * BigInteger.valueOf(2).modPow((p - BigInteger.ONE) / BigInteger.valueOf(4), p))
        if (bx.testBit(0)) bx = p - bx
        var rx = BigInteger.ZERO; var ry = BigInteger.ONE; var qx = bx; var qy = by
        fun add(x1: BigInteger, y1: BigInteger, x2: BigInteger, y2: BigInteger): Pair<BigInteger, BigInteger> {
            val t = modP(d * x1 * x2 * y1 * y2)
            val x = modP((x1 * y2 + y1 * x2) * modP(BigInteger.ONE + t).modPow(p - BigInteger.valueOf(2), p))
            val y = modP((y1 * y2 + x1 * x2) * modP(BigInteger.ONE - t).modPow(p - BigInteger.valueOf(2), p))
            return x to y
        }
        for (i in 0 until 256) {
            if (a.testBit(i)) { val r = add(rx, ry, qx, qy); rx = r.first; ry = r.second }
            val q = add(qx, qy, qx, qy); qx = q.first; qy = q.second
        }
        val out = toLe(ry, 32)
        if (rx.testBit(0)) out[31] = (out[31].toInt() or 0x80).toByte()
        return out
    }
    fun wgPrivateKey(seed: ByteArray): String {
        val h = MessageDigest.getInstance("SHA-512").digest(seed)
        val k = h.copyOf(32); k[0] = (k[0].toInt() and 248).toByte()
        k[31] = ((k[31].toInt() and 127) or 64).toByte()
        return Base64.getEncoder().encodeToString(k)
    }
    fun publicKeyPem(seed: ByteArray): String {
        val prefix = byteArrayOf(0x30, 0x2a, 0x30, 0x05, 0x06, 0x03, 0x2b, 0x65, 0x70, 0x03, 0x21, 0x00)
        return "-----BEGIN PUBLIC KEY-----\n" + Base64.getEncoder().encodeToString(prefix + edPublicKey(seed)) +
            "\n-----END PUBLIC KEY-----"
    }
    fun parseCertExpiry(json: String?): Long = (n(root(json), "ExpirationTime") ?: 0.0).toLong()

    class Logical(val name: String, val exitCountry: String, val domain: String, val entryIp: String,
                  val serverPublicKey: String, val tier: Int, val status: Int, val load: Int, val score: Double)
    fun parseLogicals(json: String?): List<Logical> {
        val list = ArrayList<Logical>()
        for (item in arr(root(json), "LogicalServers")) {
            val servers = arr(item, "Servers")
            val first = servers.firstOrNull { ((n(it, "Status") ?: 1.0).toInt()) == 1 } ?: servers.firstOrNull() ?: continue
            list.add(Logical(s(item, "Name") ?: "", (s(item, "ExitCountry") ?: "").uppercase(),
                s(first, "Domain") ?: s(item, "Domain") ?: "", s(first, "EntryIP") ?: "",
                s(first, "X25519PublicKey") ?: "", (n(item, "Tier") ?: 0.0).toInt(),
                (n(item, "Status") ?: 0.0).toInt(), (n(item, "Load") ?: 0.0).toInt(), n(item, "Score") ?: 0.0))
        }
        return list
    }
    fun picks(all: List<Logical>, accountTier: Int): List<Logical> =
        all.filter { it.status == 1 && it.tier <= accountTier && it.serverPublicKey.isNotEmpty() &&
                (it.domain.isNotEmpty() || it.entryIp.isNotEmpty()) && WgConfigPlan.countryCode(it.exitCountry) != null }
            .groupBy { it.name }.map { (_, g) -> g.minByOrNull { it.score }!! }
            .sortedWith(compareBy({ it.score }, { it.load })).take(MAX_CONFIGS)
    fun imports(picks: List<Logical>, wgPrivateKey: String, now: Long, expiresAt: Long): List<WgConfigPlan.Import> =
        picks.map { l ->
            val host = if (l.domain.isNotEmpty()) l.domain else l.entryIp
            val text = "[Interface]\nPrivateKey = $wgPrivateKey\nAddress = 10.2.0.2/32\nDNS = 10.2.0.1\n" +
                "[Peer]\nPublicKey = ${l.serverPublicKey}\nAllowedIPs = 0.0.0.0/0, ::/0\nEndpoint = $host:$WG_PORT\n" +
                "PersistentKeepalive = 25\n"
            WgConfigPlan.Import(text, API_NAME_PREFIX + l.exitCountry + "-" + l.name.replace(" ", "-"),
                l.exitCountry, now, expiresAt)
        }
    fun validUsername(u: String?): Boolean = !u.isNullOrBlank() && u.trim().length >= 3 && !u.contains(" ")
}
