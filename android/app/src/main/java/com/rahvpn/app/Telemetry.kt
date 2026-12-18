package com.rahvpn.app

/**
 * 0.11.2 Android telemetry — same rules and JSON as Windows Telemetry.cs (0.11.7):
 * every problem is queued (dedupe 10 min, ≤60 new/h, cap 200, batch 25, backoff 1..60 min, offline file) and sent to
 * POST {worker}/api/v2/events. Pure Kotlin (no Android/org.json) so TelemetryTest runs on the JVM.
 * Hidden build id: VERSION + "a" (e.g. "0.11.2a"), sent only to the worker, never shown in the UI.
 */
object TelCodes {
    const val SilentDrop = "E310"; const val Stall = "E311"; const val EngineRestart = "E312"; const val WatchdogReconnect = "E313"
    const val DnsFail = "E314"; const val SlowSpeed = "E315"; const val SlowConnect = "E316"; const val HighLatency = "E317"
    const val UpdateCheck = "E601"; const val UpdateNoAsset = "E602"; const val UpdateDownload = "E603"; const val UpdateVerify = "E604"; const val UpdateInstall = "E605"
    const val TelemetryDropped = "E701"; const val Crash = "E902"; const val UiException = "E903"
}

object BuildId {
    const val WINDOWS = 'w'; const val ANDROID = 'a'
    fun forVersion(version: String?, platform: Char): String {
        var v = (version ?: "0").trim()
        if (v.isNotEmpty() && (v.last() == 'w' || v.last() == 'a')) v = v.dropLast(1)
        return v + platform
    }
    fun platformOf(build: String?): String? = when {
        build.isNullOrEmpty() -> null; build.endsWith("w") -> "windows"; build.endsWith("a") -> "android"; else -> null
    }
}

class TelEvent(
    var code: String, var engine: String? = null, var mode: String? = null, var country: String? = null, var detail: String? = null,
    var durMs: Long = -1, var value: Long = -1, var firstAt: Long = 0, var lastAt: Long = 0, var count: Int = 1
) {
    val key get() = "$code|$engine|$mode|$country"
}

class TelMeta(val installId: String, val build: String, val platform: String, val os: String, val osVersion: String, val arch: String, var net: String)

class TelQueue {
    companion object {
        const val MAX_EVENTS = 200; const val MAX_NEW_PER_HOUR = 60; const val BATCH_MAX = 25; const val DEDUPE_SEC = 600
        const val FLUSH_AFTER_SEC = 600; const val FLUSH_AT_COUNT = 10; const val MAX_BACKOFF_SEC = 3600L

        fun line(e: TelEvent) = listOf(e.code, e.engine ?: "", e.mode ?: "", e.country ?: "", esc(e.detail), e.durMs.toString(), e.value.toString(),
            e.firstAt.toString(), e.lastAt.toString(), e.count.toString()).joinToString("\t")
        private fun esc(s: String?) = (s ?: "").replace("\\", "\\\\").replace("\t", "\\t").replace("\n", "\\n").replace("\r", "")
        private fun unesc(s: String): String {
            val sb = StringBuilder(); var i = 0
            while (i < s.length) {
                if (s[i] == '\\' && i + 1 < s.length) { val c = s[++i]; sb.append(if (c == 't') '\t' else if (c == 'n') '\n' else c) } else sb.append(s[i])
                i++
            }
            return sb.toString()
        }
    }

    private val pending = ArrayList<TelEvent>()
    private val hour = ArrayDeque<Long>()
    private var inFlight: List<TelEvent>? = null
    private var dropped = 0; private var fails = 0; private var nextTry = 0L; private var flushNow = false

    val count get() = synchronized(pending) { pending.size }
    val droppedCount get() = synchronized(pending) { dropped }
    val nextTryAt get() = synchronized(pending) { nextTry }

    fun add(e: TelEvent, now: Long): Boolean {
        if (e.code.isEmpty()) return false
        e.detail = Telemetry.sanitize(e.detail)
        e.engine = Telemetry.token(e.engine, 32); e.mode = Telemetry.token(e.mode, 24); e.country = Telemetry.token(e.country, 4)?.uppercase()
        if (e.firstAt <= 0) e.firstAt = now
        if (e.lastAt <= 0) e.lastAt = e.firstAt
        synchronized(pending) {
            val same = pending.firstOrNull { it.key == e.key && now - it.firstAt < DEDUPE_SEC }
            if (same != null) {
                same.count += maxOf(1, e.count); same.lastAt = maxOf(same.lastAt, e.lastAt)
                same.durMs = maxOf(same.durMs, e.durMs); if (e.value >= 0) same.value = e.value
                return false
            }
            while (hour.isNotEmpty() && now - hour.first() >= 3600) hour.removeFirst()
            if (hour.size >= MAX_NEW_PER_HOUR) { dropped++; return false }
            if (pending.size >= MAX_EVENTS) { pending.removeAt(0); dropped++ }
            hour.addLast(now)
            pending.add(e)
            if (e.code == TelCodes.Crash || e.code == TelCodes.UiException) flushNow = true
            return true
        }
    }

    fun flushSoon() = synchronized(pending) { flushNow = true }

    fun due(now: Long): Boolean = synchronized(pending) {
        if (inFlight != null || (pending.isEmpty() && dropped == 0) || now < nextTry) return false
        if (flushNow || pending.size >= FLUSH_AT_COUNT) return true
        return pending.isNotEmpty() && now - pending[0].firstAt >= FLUSH_AFTER_SEC
    }

    fun takeBatch(now: Long): List<TelEvent>? = synchronized(pending) {
        if (inFlight != null) return null
        if (dropped > 0) { pending.add(TelEvent(TelCodes.TelemetryDropped, firstAt = now, lastAt = now, count = dropped)); dropped = 0 }
        if (pending.isEmpty()) return null
        val b = pending.take(BATCH_MAX)
        repeat(b.size) { pending.removeAt(0) }
        inFlight = b
        return b
    }

    fun done(ok: Boolean, now: Long) = synchronized(pending) {
        val b = inFlight ?: return
        if (ok) { fails = 0; nextTry = 0; flushNow = pending.size >= FLUSH_AT_COUNT }
        else {
            pending.addAll(0, b)
            while (pending.size > MAX_EVENTS) { pending.removeAt(pending.size - 1); dropped++ }
            fails++; nextTry = now + minOf(MAX_BACKOFF_SEC, 60L shl minOf(fails - 1, 6))
        }
        inFlight = null
    }

    fun save(): String = synchronized(pending) {
        val sb = StringBuilder()
        if (dropped > 0) sb.append("#dropped\t").append(dropped).append('\n')
        for (e in (inFlight ?: emptyList()) + pending) sb.append(line(e)).append('\n')
        sb.toString()
    }

    fun load(text: String?, now: Long) {
        if (text.isNullOrEmpty()) return
        for (raw in text.split('\n')) {
            val f = raw.trimEnd('\r').split('\t')
            if (f.size == 2 && f[0] == "#dropped") { f[1].toIntOrNull()?.let { synchronized(pending) { dropped += it } }; continue }
            if (f.size < 10 || !Regex("^E\\d{3}$").matches(f[0])) continue
            fun n(s: String) = s.ifEmpty { null }
            val e = TelEvent(f[0], n(f[1]), n(f[2]), n(f[3]), n(unesc(f[4])), f[5].toLongOrNull() ?: -1, f[6].toLongOrNull() ?: -1,
                f[7].toLongOrNull() ?: -1, f[8].toLongOrNull() ?: -1, maxOf(1, f[9].toIntOrNull() ?: 1))
            if (now - e.firstAt > 7 * 86400) continue
            synchronized(pending) { if (pending.size >= MAX_EVENTS) dropped++ else pending.add(e) }
        }
    }
}

object Telemetry {
    const val STALL_MIN_SEC = 5.0; const val SLOW_KBPS = 64; const val HIGH_LATENCY_MS = 1500; const val HIGH_LATENCY_SAMPLES = 3
    const val SLOW_CONNECT_SEC = 30.0; const val SILENT_GAP_SEC = 15

    private val url = Regex("\\b[a-z][a-z0-9+.-]*://\\S+", RegexOption.IGNORE_CASE)
    private val mail = Regex("\\b[\\w.+-]+@[\\w-]+(\\.[\\w-]+)+\\b")
    private val ipv4 = Regex("\\b(\\d{1,3}\\.){3}\\d{1,3}(:\\d+)?\\b")
    private val ipv6 = Regex("\\[?\\b(?:[0-9a-f]{0,4}:){2,7}[0-9a-f]{0,4}\\b\\]?(:\\d+)?", RegexOption.IGNORE_CASE)
    private val host = Regex("\\b(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\\.)+(?:[a-z]{2,24})\\b", RegexOption.IGNORE_CASE)
    private val winPath = Regex("[a-z]:\\\\[^\\s\"'<>|]*", RegexOption.IGNORE_CASE)
    private val unixUser = Regex("/(?:home|Users|data/user|data/data|data/app|storage/emulated)/[^\\s\"']*")
    private val allowed = setOf("libaether.so", "libpsiphon.so", "librahoutline.so", "libciadpi.so", "libhev-socks5-tunnel.so", "app.log", "errors.log", "hev.yml")

    fun sanitize(input: String?): String? {
        if (input.isNullOrEmpty()) return null
        var s = input.replace('\r', ' ').replace('\n', ' ').replace('\t', ' ')
        s = url.replace(s, "<url>")
        s = mail.replace(s, "<mail>")
        s = winPath.replace(s, "<path>")
        s = unixUser.replace(s, "<path>")
        s = ipv4.replace(s, "<ip>")
        s = ipv6.replace(s) { m -> if (m.value.count { it == ':' } >= 2 && m.value.any { it.isDigit() }) "<ip>" else m.value }
        s = host.replace(s) { m -> if (m.value.lowercase() in allowed) m.value else "<host>" }
        s = Regex("\\s{2,}").replace(s, " ").trim()
        return if (s.length > 120) s.substring(0, 120) else s
    }

    fun token(s: String?, max: Int): String? {
        if (s.isNullOrEmpty()) return null
        val t = s.replace(Regex("[^A-Za-z0-9._-]"), "")
        if (t.isEmpty()) return null
        return if (t.length > max) t.substring(0, max) else t
    }

    fun stallCode(sec: Double) = if (sec >= STALL_MIN_SEC) TelCodes.Stall else null
    fun slowConnectCode(sec: Double) = if (sec >= SLOW_CONNECT_SEC) TelCodes.SlowConnect else null
    fun slowSpeedCode(kbps: Double) = if (kbps > 0 && kbps < SLOW_KBPS) TelCodes.SlowSpeed else null

    fun json(m: TelMeta, events: List<TelEvent>, sentAt: Long): String {
        val sb = StringBuilder("{\"v\":2")
        fun s(k: String, v: String?) { sb.append(",\"").append(k).append("\":"); if (v == null) sb.append("null") else sb.append('"').append(j(v)).append('"') }
        s("installId", m.installId); s("build", m.build); s("platform", m.platform); s("os", m.os); s("osVersion", m.osVersion); s("arch", m.arch); s("net", m.net)
        sb.append(",\"sentAt\":").append(sentAt).append(",\"events\":[")
        events.forEachIndexed { i, e ->
            if (i > 0) sb.append(',')
            sb.append("{\"code\":\"").append(j(e.code)).append('"')
            e.engine?.let { sb.append(",\"engine\":\"").append(j(it)).append('"') }
            e.mode?.let { sb.append(",\"mode\":\"").append(j(it)).append('"') }
            e.country?.let { sb.append(",\"country\":\"").append(j(it)).append('"') }
            if (e.durMs >= 0) sb.append(",\"durMs\":").append(e.durMs)
            if (e.value >= 0) sb.append(",\"value\":").append(e.value)
            e.detail?.let { sb.append(",\"detail\":\"").append(j(it)).append('"') }
            sb.append(",\"at\":").append(e.firstAt).append(",\"last\":").append(e.lastAt).append(",\"count\":").append(e.count).append('}')
        }
        return sb.append("]}").toString()
    }

    private fun j(s: String): String {
        val sb = StringBuilder()
        for (c in s) when {
            c == '"' || c == '\\' -> sb.append('\\').append(c)
            c < ' ' -> sb.append(String.format("\\u%04x", c.code))
            else -> sb.append(c)
        }
        return sb.toString()
    }
}

/** E310: connection ended while the user still wanted it and no error code explains it (last 15 s). */
class SessionWatch {
    private var lastCodeAt = Long.MIN_VALUE / 2; private var connectedAt = -1L
    fun connected(now: Long) { connectedAt = now }
    fun noted(code: String, now: Long) { if (code != TelCodes.SilentDrop) lastCodeAt = now }
    fun connectedFor(now: Long) = if (connectedAt < 0) -1 else now - connectedAt
    fun ended(userWanted: Boolean, now: Long): String? {
        val wasUp = connectedAt >= 0; connectedAt = -1
        return if (wasUp && userWanted && now - lastCodeAt > Telemetry.SILENT_GAP_SEC) TelCodes.SilentDrop else null
    }
}

/** E317: warm latency ≥1500 ms three samples in a row → one report per streak. */
class LatencyWatch {
    private var streak = 0; private var reported = false
    fun sample(ms: Int): String? {
        if (ms <= 0) return null
        if (ms < Telemetry.HIGH_LATENCY_MS) { streak = 0; reported = false; return null }
        if (++streak >= Telemetry.HIGH_LATENCY_SAMPLES && !reported) { reported = true; return TelCodes.HighLatency }
        return null
    }
    fun reset() { streak = 0; reported = false }
}
