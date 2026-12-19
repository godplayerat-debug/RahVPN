package com.rahvpn.app

import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.URL

/**
 * ارتباط با گیت‌هاب و ورکر — همان قالب configs.json و heartbeat نسخهٔ ویندوز (Remote.cs).
 *
 * v0.10.6 — اعلان‌ها (بخش اعلان‌ها، دکمهٔ زنگوله):
 *   "notifications": [
 *     { "id": "n1", "title": "...", "message": "...", "url": "https://... (اختیاری)", "date": "2026-12-14" } ]
 * "id" یکتا و ثابت باشد (شناسه‌های خوانده‌شده در SharedPreferences "seen" با پیشوند n: ذخیره می‌شوند)؛
 * "url" و "date" (yyyy-MM-dd) اختیاری‌اند؛ مرتب‌سازی: جدیدترین اول.
 * "announcement" قدیمی ({ "id", "title", "message", "url" }) هنوز کار می‌کند و یک اعلان حساب می‌شود (کلید خوانده‌شده: a:{id}).
 * اعلان‌ها دیگر با پنجرهٔ تک‌باره نشان داده نمی‌شوند؛ "command" با action=message مثل قبل است.
 */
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
        var manifestOk = false
        var notes: List<Note> = emptyList()
    }

    /** یک اعلان (از "notifications" یا "announcement" قدیمی)؛ seenKey کلید «خوانده شد» است. */
    data class Note(val id: String, val title: String, val message: String, val url: String?, val date: String?, val seenKey: String)

    /** وقتی وصل است، درخواست‌ها از SOCKS موتور برنده می‌روند (خود برنامه از تونل مستثناست). */
    private fun open(u: String): HttpURLConnection {
        val p = State.socksPort
        return (if (p != null) URL(u).openConnection(Proxy(Proxy.Type.SOCKS, InetSocketAddress("127.0.0.1", p))) else URL(u).openConnection()) as HttpURLConnection
    }

    /** 0.11.2a (Updater): same route as the other requests (winner's SOCKS when connected). */
    fun connection(u: String): HttpURLConnection = open(u)
    fun getText(u: String, timeoutMs: Int): String {
        val c = open(u)
        c.connectTimeout = timeoutMs; c.readTimeout = timeoutMs; c.setRequestProperty("User-Agent", "RahVPN-Android/$VERSION")
        c.setRequestProperty("Accept", "application/vnd.github+json")
        try { if (c.responseCode !in 200..299) throw java.io.IOException("HTTP ${c.responseCode}"); return c.inputStream.bufferedReader().readText() } finally { c.disconnect() }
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
            i.manifestOk = true
            i.notes = notesOf(m)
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

    /** همهٔ اعلان‌های یک configs.json (آرایهٔ "notifications" + "announcement" قدیمی)، جدیدترین اول. */
    fun notesOf(json: String): List<Note> {
        val list = ArrayList<Note>()
        val mt = Regex("\"notifications\"\\s*:\\s*\\[").find(json)
        if (mt != null) {
            var k = mt.range.last + 1; var depth = 0; var start = -1; var inStr = false
            scan@ while (k < json.length) {
                val c = json[k]
                if (inStr) { if (c == '\\') k++ else if (c == '"') inStr = false }
                else when (c) {
                    '"' -> inStr = true
                    '{' -> { if (depth++ == 0) start = k + 1 }
                    '}' -> { if (--depth == 0 && start >= 0) { addNote(list, json.substring(start, k), "n:"); start = -1 } }
                    ']' -> if (depth == 0) break@scan
                }
                k++
            }
        }
        obj(json, "announcement")?.let { addNote(list, it, "a:") }
        // جدیدترین اول؛ بدون تاریخ در آخر؛ ترتیب فایل برای تاریخ‌های برابر حفظ می‌شود (sortedByDescending پایدار است)
        return list.sortedByDescending { it.date ?: "" }
    }

    private fun addNote(list: MutableList<Note>, o: String, prefix: String) {
        val id = str(o, "id"); val title = str(o, "title"); val msg = str(o, "message")
        if (id.isNullOrBlank() || (title == null && msg == null) || list.any { it.seenKey == prefix + id }) return
        val url = str(o, "url")?.takeIf { it.startsWith("https://") || it.startsWith("http://") || it.startsWith("tg://") }
        list.add(Note(id, title ?: "اعلان راه", msg ?: "", url, str(o, "date"), prefix + id))
    }

    fun isNewer(v: String?) = v != null && cmp(v, VERSION) > 0

    /** heartbeat هم‌قالب نسخهٔ ویندوز: POST {worker}/api/v1/heartbeat */
    fun heartbeat(worker: String, clientId: String, connected: Boolean, protocol: String?) {
        if (!DataShare.on || !worker.startsWith("https://")) return   // 0.11.10: user switch «ارسال خودکار آمار و گزارش خطا»
        val json = "{\"clientId\":\"$clientId\",\"state\":\"${if (connected) "connected" else "online"}\",\"protocol\":\"${protocol ?: ""}\"," +
            "\"version\":\"${BuildId.forVersion(VERSION, BuildId.ANDROID)}\",\"sentAt\":${System.currentTimeMillis() / 1000}}" // 0.11.2: hidden build id (…a)
        val c = open(worker.trimEnd('/') + "/api/v1/heartbeat")
        try {
            c.requestMethod = "POST"; c.doOutput = true; c.connectTimeout = 12000; c.readTimeout = 12000
            c.setRequestProperty("Content-Type", "application/json; charset=utf-8"); c.setRequestProperty("User-Agent", "RahVPN-Android/$VERSION")
            c.outputStream.use { it.write(json.toByteArray()) }
            c.responseCode
        } finally { c.disconnect() }
    }

    /** گزارش کد خطا به ورکر: POST {worker}/api/v1/errors (بدون IP یا اطلاعات شخصی؛ فقط کد، نسخه، روش و جزئیات کوتاه) */
    fun reportError(worker: String, clientId: String, code: String, detail: String?, mode: String, method: String?) {
        if (!DataShare.on || !worker.startsWith("https://")) return
        fun e(x: String?) = (x ?: "").replace("\\", "/").replace("\"", "'").replace("\r", " ").replace("\n", " ")
        val d = e(detail).let { if (it.length > 160) it.substring(0, 160) else it }
        val json = "{\"clientId\":\"$clientId\",\"code\":\"${e(code)}\",\"detail\":\"$d\",\"mode\":\"${e(mode)}\",\"method\":\"${e(method)}\"," +
            "\"version\":\"$VERSION\",\"os\":\"Android ${e(android.os.Build.VERSION.RELEASE)}\",\"sentAt\":${System.currentTimeMillis() / 1000}}"
        val c = open(worker.trimEnd('/') + "/api/v1/errors")
        try {
            c.requestMethod = "POST"; c.doOutput = true; c.connectTimeout = 12000; c.readTimeout = 12000
            c.setRequestProperty("Content-Type", "application/json; charset=utf-8"); c.setRequestProperty("User-Agent", "RahVPN-Android/$VERSION")
            c.outputStream.use { it.write(json.toByteArray()) }
            c.responseCode
        } finally { c.disconnect() }
    }

    /** 0.11.2: POST a JSON body (telemetry); returns the HTTP status. */
    fun post(url: String, json: String): Int {
        val c = open(url)
        try {
            c.requestMethod = "POST"; c.doOutput = true; c.connectTimeout = 15000; c.readTimeout = 15000
            c.setRequestProperty("Content-Type", "application/json; charset=utf-8"); c.setRequestProperty("User-Agent", "RahVPN-Android/$VERSION")
            c.outputStream.use { it.write(json.toByteArray()) }
            return c.responseCode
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
        return unescape(mt.groupValues[1])
    }
    /** باز کردن رشتهٔ JSON (\\n، \\"، \\uXXXX، ...) */
    private fun unescape(v: String): String {
        val sb = StringBuilder(); var k = 0
        while (k < v.length) {
            val c = v[k]
            if (c != '\\' || k + 1 >= v.length) { sb.append(c); k++; continue }
            val e = v[k + 1]
            when (e) {
                'n' -> sb.append('\n')
                't' -> sb.append('\t')
                'r', 'b', 'f' -> {}
                'u' -> {
                    val code = if (k + 6 <= v.length) v.substring(k + 2, k + 6).toIntOrNull(16) else null
                    if (code != null) { sb.append(code.toChar()); k += 4 } else sb.append('u')
                }
                else -> sb.append(e)
            }
            k += 2
        }
        return sb.toString()
    }
    private fun obj(json: String, key: String) = Regex("\"" + key + "\"\\s*:\\s*\\{([^{}]*)\\}").find(json)?.groupValues?.get(1)
}
