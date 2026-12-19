package com.rahvpn.app

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.os.Build
import java.io.File
import java.util.concurrent.atomic.AtomicBoolean

/**
 * 0.11.2: Android side of the telemetry queue (Telemetry.kt): offline file (filesDir/telemetry-queue.txt), device facts,
 * batched POST {worker}/api/v2/events (through the winner's SOCKS while connected, like every other request). Not shown in the UI.
 */
object TelClient {
    val q = TelQueue()
    @Volatile private var file: File? = null
    @Volatile private var app: Context? = null
    @Volatile var mode: String? = null
    val session = SessionWatch()
    val latency = LatencyWatch()
    private val sending = AtomicBoolean(false)

    private fun now() = System.currentTimeMillis() / 1000

    fun init(c: Context) {
        app = c.applicationContext
        file = File(c.filesDir, "telemetry-queue.txt")
        try { file?.takeIf { it.exists() }?.let { q.load(it.readText(), now()) } } catch (_: Exception) { }
        q.flushSoon()
        // crash → E902 written synchronously, then the default handler (system dialog / process death)
        val prev = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { th, ex ->
            try { report(TelCodes.Crash, exceptionText(ex) + " thread=" + Telemetry.token(th.name, 16)) } catch (_: Throwable) { }
            prev?.uncaughtException(th, ex)
        }
    }

    fun report(code: String, detail: String? = null, durMs: Long = -1, value: Long = -1) {
        if (code == Err.Cancelled || !DataShare.on) return   // 0.11.10: switched off = nothing is queued
        session.noted(code, now())
        try {
            q.add(TelEvent(code, State.winner, mode, State.exitLoc, detail, durMs, value), now())
            save()
        } catch (_: Exception) { }
    }

    /** Exception type + first frame in our package (no messages: they may hold host names/paths; sanitize runs anyway). */
    fun exceptionText(ex: Throwable): String {
        var e: Throwable = ex
        while (e.cause != null && e.cause !== e && (e is java.lang.reflect.InvocationTargetException || e is RuntimeException && e.message?.startsWith("java.") == true)) e = e.cause!!
        val frame = e.stackTrace.firstOrNull { it.className.startsWith("com.rahvpn") }?.let { "${it.className.substringAfterLast('.')}.${it.methodName}:${it.lineNumber}" } ?: ""
        return "${e.javaClass.simpleName} $frame".trim()
    }

    @Synchronized private fun save() { try { file?.writeText(q.save()) } catch (_: Exception) { } }

    /** Every minute (App) and after connect: one batch when due. */
    fun tick(worker: String) {
        if (!DataShare.on || !worker.startsWith("https://")) return
        val n = now()
        if (!q.due(n) || !sending.compareAndSet(false, true)) return
        try {
            val batch = q.takeBatch(n) ?: return
            var ok = false
            try {
                val code = Remote.post(worker.trimEnd('/') + "/api/v2/events", Telemetry.json(meta(), batch, n))
                ok = code in 200..299 || code == 400
            } catch (_: Exception) { }
            q.done(ok, now()); save()
        } finally { sending.set(false) }
    }

    private var metaCache: TelMeta? = null
    fun meta(): TelMeta {
        val c = app
        val m = metaCache ?: TelMeta(c?.let { App.clientId(it) } ?: "unknown", BuildId.forVersion(VERSION, BuildId.ANDROID), "android", "Android",
            Build.VERSION.RELEASE ?: "?", Build.SUPPORTED_ABIS.firstOrNull() ?: "?", "other").also { metaCache = it }
        m.net = c?.let { netType(it) } ?: "other"
        return m
    }

    /** wifi | cellular | ethernet | other | none — the physical network under the VPN. */
    fun netType(c: Context): String = try {
        val cm = c.getSystemService(ConnectivityManager::class.java)
        @Suppress("DEPRECATION")
        val caps = cm.allNetworks.mapNotNull { cm.getNetworkCapabilities(it) }
            .filter { !it.hasTransport(NetworkCapabilities.TRANSPORT_VPN) && it.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET) }
        when {
            caps.isEmpty() -> "none"
            caps.any { it.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) } -> "wifi"
            caps.any { it.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) } -> "cellular"
            caps.any { it.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) } -> "ethernet"
            else -> "other"
        }
    } catch (_: Exception) { "other" }

    /** E314: name lookup through the VPN (system resolver) within 3 s. */
    fun dnsWorks(): Boolean {
        val r = java.util.concurrent.FutureTask { java.net.InetAddress.getAllByName("www.gstatic.com").isNotEmpty() }
        Thread(r).apply { isDaemon = true }.start()
        return try { r.get(3, java.util.concurrent.TimeUnit.SECONDS) } catch (_: Exception) { false }
    }
}
