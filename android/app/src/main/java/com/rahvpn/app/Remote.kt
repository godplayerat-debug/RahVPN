package com.rahvpn.app

import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.URL

/** ارتباط با گیت‌هاب و ورکر — همان قالب configs.json و heartbeat نسخهٔ ویندوز (Remote.cs). */
object Remote {
    const val OWNER = "godplayerat-debug"; const val REPO = "my-configs"
    const val DEFAULT_WORKER = "https://rahvpn-stats.godplayerat.workers.dev"
    private val manifestUrls = listOf(
        "https://raw.githubusercontent.com/$OWNER/$REPO/main/configs.json",
        "https://cdn.jsdelivr.net/gh/$OWNER/$REPO@main/configs.json")
    private const val RELEASE_API = "https://api.github.com/repos/$OWNER/$REPO/releases/latest"
    const val RELEASES_PAGE = "https://github.com/$OWNER/$REPO/releases/latest"

    class Info {
        var workerUrl: String? = null; var latest: String? = null; var download: String? = null
        var deprecatedMsg: String? = null; var changelog: String? = null; var deprecated = false
        var annId: String? = null; var annTitle: String? = null; var annMsg: String? = null; var annUrl: String? = null
        var cmdId: String? = null; var cmdAction: String? = null; var cmdMsg: String? = null
        @Volatile var pendingMessage: String? = null
    }

    /** وقتی وصل است، درخواست‌ها از SOCKS موتور برنده می‌روند (خود برنامه از تونل مستثناست). */
    private fun open(u: String): HttpURLConnection {
        val p = State.socksPort
        return (if (p != null) URL(u).openConnection(Proxy(Proxy.Type.SOCKS, InetSocketAddress("127.0.0.1", p))) else URL(u).openConnection()) as HttpURLConnection
    }

    private fun get(u: String): String {
        val c = open(u)
        c.connectTimeout = 12000; c.readTimeout = 12000; c.setRequestProperty("User-Agent", "RahVPN-Android/$VERSION")
        try { return c.inputStream.bufferedReader().readText() } finally { c.disconnect() }
    }

    fun check(): Info {
        val i = Info()
        var m: String? = null
        for (u in manifestUrls) { try { m = get(u + "?t=" + System.currentTimeMillis()); if (!m.isNullOrBlank()) break } catch (_: Exception) { } }
        if (!m.isNullOrBlank()) {
            i.workerUrl = str(m, "workerUrl"); i.latest = str(m, "latestVersion"); i.download = str(m, "downloadUrl")
            i.deprecatedMsg = str(m, "deprecatedMessage")
            val min = str(m, "minSupportedVersion")
            i.deprecated = (min != null && cmp(VERSION, min) < 0) ||
                (Regex("\"deprecatedVersions\"\\s*:\\s*\\[([^\\]]*)\\]").find(m)?.groupValues?.get(1)?.contains("\"$VERSION\"") == true)
            obj(m, "announcement")?.let { i.annId = str(it, "id"); i.annTitle = str(it, "title"); i.annMsg = str(it, "message"); i.annUrl = str(it, "url") }
            obj(m, "command")?.let { i.cmdId = str(it, "id"); i.cmdAction = str(it, "action"); i.cmdMsg = str(it, "message") }
        }
        try {
            val r = get(RELEASE_API)
            val tag = str(r, "tag_name")?.trimStart('v', 'V')
            if (tag != null && (i.latest == null || cmp(tag, i.latest!!) > 0)) i.latest = tag
            i.changelog = str(r, "body")
            if (i.download == null) i.download = Regex("\"browser_download_url\"\\s*:\\s*\"([^\"]+\\.apk)\"").find(r)?.groupValues?.get(1) ?: str(r, "html_url")
        } catch (_: Exception) { }
        if (i.download == null) i.download = RELEASES_PAGE
        if (i.workerUrl.isNullOrEmpty()) i.workerUrl = DEFAULT_WORKER
        return i
    }

    fun isNewer(v: String?) = v != null && cmp(v, VERSION) > 0

    /** heartbeat هم‌قالب نسخهٔ ویندوز: POST {worker}/api/v1/heartbeat */
    fun heartbeat(worker: String, clientId: String, connected: Boolean, protocol: String?) {
        if (!worker.startsWith("https://")) return
        val json = "{\"clientId\":\"$clientId\",\"state\":\"${if (connected) "connected" else "online"}\",\"protocol\":\"${protocol ?: ""}\"," +
            "\"version\":\"$VERSION\",\"sentAt\":${System.currentTimeMillis() / 1000}}"
        val c = open(worker.trimEnd('/') + "/api/v1/heartbeat")
        try {
            c.requestMethod = "POST"; c.doOutput = true; c.connectTimeout = 12000; c.readTimeout = 12000
            c.setRequestProperty("Content-Type", "application/json; charset=utf-8"); c.setRequestProperty("User-Agent", "RahVPN-Android/$VERSION")
            c.outputStream.use { it.write(json.toByteArray()) }
            c.responseCode
        } finally { c.disconnect() }
    }

    fun cmp(a: String, b: String): Int {
        fun p(s: String) = (Regex("\\d+").findAll(s).take(4).map { it.value.toInt() }.toList() + listOf(0, 0, 0, 0)).take(4)
        val x = p(a); val y = p(b)
        for (k in 0 until 4) if (x[k] != y[k]) return x[k].compareTo(y[k])
        return 0
    }

    private fun str(json: String, key: String): String? {
        val mt = Regex("\"" + key + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"").find(json) ?: return null
        return mt.groupValues[1].replace("\\n", "\n").replace("\\r", "").replace("\\\"", "\"").replace("\\/", "/").replace("\\\\", "\\")
    }
    private fun obj(json: String, key: String) = Regex("\"" + key + "\"\\s*:\\s*\\{([^{}]*)\\}").find(json)?.groupValues?.get(1)
}
