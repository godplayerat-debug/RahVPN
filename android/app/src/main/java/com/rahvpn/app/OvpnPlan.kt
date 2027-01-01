package com.rahvpn.app

/** In-app OpenVPN via sing-box ≥1.14 openvpn-client endpoint (Windows OvpnPlan.cs parity). */
object OvpnPlan {
    class Ovpn {
        var host: String? = null; var proto = "udp"; var port = 1194
        var ca: String? = null; var cert: String? = null; var key: String? = null
        var tlsAuth: String? = null; var tlsCrypt: String? = null; var tlsCryptV2: String? = null
        var user: String? = null; var pass: String? = null
        var cipher: String? = null; var auth: String? = null; var verifyName: String? = null
        var dataCiphers: String? = null; var keyDirection = -1
        val ok get() = !host.isNullOrEmpty() && !ca.isNullOrEmpty()
    }

    fun parse(text: String?): Ovpn? {
        if (!WgConfigPlan.looksOpenVpn(text)) return null
        val o = Ovpn(); var block: String? = null; val sb = StringBuilder()
        for (raw in text!!.replace("\r\n", "\n").split('\n')) {
            val line = raw.trim()
            if (block != null) {
                if (line == "</$block>") {
                    val v = sb.toString().trim()
                    when (block) {
                        "ca" -> o.ca = v; "cert" -> o.cert = v; "key" -> o.key = v
                        "tls-auth" -> o.tlsAuth = v; "tls-crypt" -> o.tlsCrypt = v; "tls-crypt-v2" -> o.tlsCryptV2 = v
                        "auth-user-pass" -> { val p = v.split('\n'); o.user = p[0].trim(); o.pass = if (p.size > 1) p[1].trim() else "" }
                    }
                    block = null; sb.clear()
                } else sb.append(line).append('\n')
                continue
            }
            if (line.startsWith("<") && line.endsWith(">") && !line.startsWith("</")) {
                block = line.substring(1, line.length - 1).lowercase(); continue
            }
            val f = line.split(Regex("\\s+")).filter { it.isNotEmpty() }
            if (f.isEmpty()) continue
            when (f[0].lowercase()) {
                "remote" -> {
                    if (f.size >= 2 && o.host == null) o.host = f[1]
                    if (f.size >= 3) f[2].toIntOrNull()?.let { if (it in 1..65535) o.port = it }
                    if (f.size >= 4) o.proto = if (f[3].lowercase().startsWith("tcp")) "tcp" else "udp"
                }
                "proto" -> if (f.size >= 2) o.proto = if (f[1].lowercase().startsWith("tcp")) "tcp" else "udp"
                "cipher" -> if (f.size >= 2) o.cipher = f[1]
                "data-ciphers" -> if (f.size >= 2) o.dataCiphers = f[1]
                "auth" -> if (f.size >= 2) o.auth = f[1]
                "key-direction" -> if (f.size >= 2) o.keyDirection = f[1].toIntOrNull() ?: -1
                "verify-x509-name" -> if (f.size >= 2) o.verifyName = f[1]
            }
        }
        return if (o.ok) o else null
    }

    private fun j(s: String): String = "\"" + s.replace("\\", "\\\\").replace("\"", "\\\"")
        .replace("\n", "\\n").replace("\r", "\\r").replace("\t", "\\t") + "\""
    private fun lines(pem: String?): String =
        "[" + (pem ?: "").split('\n').joinToString(",") { j(it.trimEnd('\r')) } + "]"

    fun singBoxConfig(o: Ovpn?, socksPort: Int): String? {
        if (o == null || !o.ok || socksPort !in 1..65535) return null
        val ep = StringBuilder()
        ep.append("{\"type\":\"openvpn-client\",\"tag\":\"ovpn\",\"mode\":\"tls\"")
        ep.append(",\"server\":").append(j(o.host!!)).append(",\"server_port\":").append(o.port)
        ep.append(",\"network\":").append(j(o.proto))
        if (!o.user.isNullOrEmpty()) ep.append(",\"username\":").append(j(o.user!!)).append(",\"password\":").append(j(o.pass ?: ""))
        ep.append(",\"tls\":{\"certificate\":").append(lines(o.ca))
        if (!o.cert.isNullOrEmpty() && !o.key.isNullOrEmpty())
            ep.append(",\"client_certificate\":").append(lines(o.cert)).append(",\"client_key\":").append(lines(o.key))
        if (!o.verifyName.isNullOrEmpty())
            ep.append(",\"server_name\":").append(j(o.verifyName!!)).append(",\"server_name_type\":\"name\"")
        val wrapType = when { o.tlsCryptV2 != null -> "tls_crypt_v2"; o.tlsCrypt != null -> "tls_crypt"; o.tlsAuth != null -> "tls_auth"; else -> null }
        val wrapKey = o.tlsCryptV2 ?: o.tlsCrypt ?: o.tlsAuth
        if (wrapType != null) {
            ep.append(",\"control_wrap\":{\"type\":").append(j(wrapType)).append(",\"key\":").append(lines(wrapKey))
            if (wrapType == "tls_auth" && o.keyDirection >= 0)
                ep.append(",\"direction\":").append(j(if (o.keyDirection == 0) "server" else "client"))
            ep.append('}')
        }
        ep.append('}')
        val ciphers = ArrayList<String>()
        o.dataCiphers?.split(':')?.let { ciphers.addAll(it) }
        o.cipher?.let { if (it !in ciphers) ciphers.add(it) }
        if (ciphers.isNotEmpty()) ep.append(",\"data_ciphers\":[").append(ciphers.joinToString(",") { j(it) }).append(']')
        o.auth?.let { ep.append(",\"auth\":").append(j(it)) }
        ep.append(",\"redirect_gateway\":true}")
        return "{\"log\":{\"level\":\"warn\"},\"dns\":{\"servers\":[{\"type\":\"udp\",\"tag\":\"dns-remote\",\"server\":\"1.1.1.1\",\"detour\":\"ovpn\"}],\"final\":\"dns-remote\"}," +
            "\"inbounds\":[{\"type\":\"socks\",\"tag\":\"socks-in\",\"listen\":\"127.0.0.1\",\"listen_port\":$socksPort}]," +
            "\"endpoints\":[$ep],\"outbounds\":[{\"type\":\"direct\",\"tag\":\"direct\"}]," +
            "\"route\":{\"final\":\"ovpn\",\"auto_detect_interface\":true}}"
    }
}
