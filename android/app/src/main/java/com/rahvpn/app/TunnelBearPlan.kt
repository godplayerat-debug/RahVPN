package com.rahvpn.app

/** TunnelBear (owner 2027-01-01), Android mirror of TunnelBearPlan.cs: login inside RahVPN,
 * official OpenVPN bundle fetched at runtime, configs built locally. Password memory-only,
 * never stored/logged. Free 2GB/month (10GB censored regions incl. Iran), free server
 * automatic. GhostBear obfs4 secrets are not public — not claimed; OpenVPN 443 only. */
object TunnelBearPlan {
    const val TOKEN_URL = "https://api.tunnelbear.com/v2/token"
    const val SIGNUP_URL = "https://www.tunnelbear.com/account/signup/"
    const val BUNDLE_URL = "https://s3.amazonaws.com/tunnelbear/linux/openvpn.zip"
    const val PORT = 10896
    const val LOGIN_BUTTON = "ورود به حساب TunnelBear"
    const val SIGNUP_BUTTON = "ساخت حساب TunnelBear"
    const val DESC = "حساب رایگان: ماهی ۲ گیگابایت (در ایران تا ۱۰ گیگابایت). سرور رایگان خودکار است. رمز ذخیره و لاگ نمی‌شود."
    const val IRAN_NOTE = "اتصال مستقیم TunnelBear از ایران ممکن است بسته باشد؛ اگر وصل نشد اول با یک روش دیگر وصل شوید (زنجیره‌ای)."
    const val GHOST_NOTE = "GhostBear واقعی (obfs4) راز سرور می‌خواهد و عمومی نیست؛ اینجا OpenVPN روی پورت ۴۴۳ است."

    fun validEmail(e: String): Boolean = e.trim().contains("@") && !e.trim().contains(" ")

    fun loginBody(email: String, password: String): String =
        "{\"username\":" + jsonStr(email.trim()) + ",\"password\":" + jsonStr(password) +
            ",\"device\":\"\",\"grant_type\":\"password\"}"

    fun jsonStr(s: String): String = "\"" + s.replace("\\", "\\\\").replace("\"", "\\\"")
        .replace("\n", "\\n").replace("\r", "\\r") + "\""

    fun parseToken(json: String): String? {
        for (key in listOf("access_token", "token")) {
            val i = json.indexOf("\"$key\""); if (i < 0) continue
            val colon = json.indexOf(':', i); if (colon < 0) continue
            val q1 = json.indexOf('"', colon); if (q1 < 0) continue
            val q2 = json.indexOf('"', q1 + 1); if (q2 < 0) continue
            val v = json.substring(q1 + 1, q2)
            if (v.length > 8) return v
        }
        return null
    }

    fun errorText(status: Int): String = when (status) {
        401, 403 -> "ایمیل یا رمز TunnelBear درست نیست، یا حساب هنوز با ایمیل تأیید نشده است"
        429 -> "تلاش‌های ورود زیاد شد؛ چند دقیقه صبر کنید"
        else -> "ورود TunnelBear کامل نشد (کد $status)؛ اگر از ایران وصلید اول با یک روش دیگر وصل شوید"
    }

    fun buildOvpn(ovpn: String, ca: String?, cert: String?, key: String?, email: String, password: String): String? {
        if (ovpn.isEmpty() || ca.isNullOrEmpty()) return null
        val lines = mutableListOf<String>()
        var hasRemote = false
        for (raw in ovpn.replace("\r\n", "\n").split("\n")) {
            val l = raw.trim()
            if (l.isEmpty() || l.startsWith("#") || l.startsWith(";")) continue
            val head = l.split(' ', '\t')[0].lowercase()
            if (head in listOf("ca", "cert", "key", "auth-user-pass", "keysize", "ns-cert-type",
                    "dev", "persist-key", "persist-tun", "dhcp-option", "redirect-gateway", "verb", "comp-lzo")) continue
            if (head == "remote") hasRemote = true
            lines.add(l)
        }
        if (!hasRemote) return null
        if (lines.none { it.startsWith("client") }) lines.add(0, "client")
        if (lines.none { it.startsWith("proto") }) lines.add("proto udp")
        lines.add("<ca>\n${ca.trim()}\n</ca>")
        if (!cert.isNullOrEmpty()) lines.add("<cert>\n${cert.trim()}\n</cert>")
        if (!key.isNullOrEmpty()) lines.add("<key>\n${key.trim()}\n</key>")
        lines.add("<auth-user-pass>\n${email.trim()}\n$password\n</auth-user-pass>")
        return lines.joinToString("\n")
    }

    fun relayName(fileName: String): String {
        var n = fileName.replace('\\', '/').substringAfterLast('/')
        if (n.lowercase().endsWith(".ovpn")) n = n.dropLast(5)
        if (n.lowercase().startsWith("tunnelbear")) n = n.drop(10).trim(' ', '-', '_')
        return n.ifEmpty { "TunnelBear" }
    }
}
