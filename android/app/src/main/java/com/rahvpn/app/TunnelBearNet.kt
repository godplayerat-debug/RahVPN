package com.rahvpn.app

import android.content.Context
import java.io.ByteArrayInputStream
import java.net.HttpURLConnection
import java.net.URL
import java.util.zip.ZipInputStream

/** TunnelBear network (Android): login check + official OpenVPN bundle → encrypted ovpn
 * store. Password memory-only for the session, never stored/logged. */
object TunnelBearNet {
    @Volatile var email: String? = null; private set

    fun signedIn(ctx: Context): Boolean =
        email != null && WgStore.ovpnImports(ctx, WgConfigPlan.Source.TunnelBear).isNotEmpty()

    fun loginAndFetch(ctx: Context, emailIn: String, password: String): Pair<Boolean, String> {
        if (!TunnelBearPlan.validEmail(emailIn)) return false to "ایمیل TunnelBear را درست وارد کنید"
        return try {
            val conn = URL(TunnelBearPlan.TOKEN_URL).openConnection() as HttpURLConnection
            conn.requestMethod = "POST"; conn.connectTimeout = 30000; conn.readTimeout = 30000
            conn.setRequestProperty("Content-Type", "application/json")
            conn.doOutput = true
            conn.outputStream.use { it.write(TunnelBearPlan.loginBody(emailIn, password).toByteArray()) }
            val status = conn.responseCode
            val text = try { conn.inputStream.bufferedReader().readText() }
                catch (_: Exception) { conn.errorStream?.bufferedReader()?.readText() ?: "" }
            if (status !in 200..299 || TunnelBearPlan.parseToken(text) == null)
                return false to TunnelBearPlan.errorText(status)
            val zip = URL(TunnelBearPlan.BUNDLE_URL).openStream().use { it.readBytes() }
            val imports = parseBundle(zip, emailIn, password)
            if (imports.isEmpty()) return false to "فهرست سرور TunnelBear خوانده نشد؛ دوباره تلاش کنید"
            WgStore.saveOvpnImports(ctx, WgConfigPlan.Source.TunnelBear, imports)
            email = emailIn.trim()
            true to "TunnelBear آماده است: ${imports.size} سرور. ${TunnelBearPlan.IRAN_NOTE}"
        } catch (_: Exception) {
            false to "به TunnelBear نرسیدیم؛ اگر از ایران وصلید اول با یک روش دیگر وصل شوید"
        }
    }

    fun parseBundle(zip: ByteArray, emailIn: String, password: String): List<WgConfigPlan.Import> {
        var ca: String? = null; var cert: String? = null; var key: String? = null
        val ovpns = mutableListOf<Pair<String, String>>()
        ZipInputStream(ByteArrayInputStream(zip)).use { zis ->
            var entry = zis.nextEntry
            while (entry != null) {
                val text = zis.readBytes().toString(Charsets.UTF_8)
                val name = entry.name.lowercase()
                when {
                    name.contains("cacertificate") -> ca = text
                    name.contains("usercertificate") -> cert = text
                    name.contains("privatekey") -> key = text
                    name.endsWith(".ovpn") -> ovpns.add(entry.name to text)
                }
                entry = zis.nextEntry
            }
        }
        val now = System.currentTimeMillis() / 1000
        return ovpns.mapNotNull { (name, text) ->
            TunnelBearPlan.buildOvpn(text, ca, cert, key, emailIn, password)
                ?.let { WgConfigPlan.Import(it, "tunnelbear-" + TunnelBearPlan.relayName(name), "", now) }
        }
    }

    fun signOut(ctx: Context) {
        email = null
        WgStore.saveOvpnImports(ctx, WgConfigPlan.Source.TunnelBear, emptyList())
    }
}
