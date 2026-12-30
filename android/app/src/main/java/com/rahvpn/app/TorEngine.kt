package com.rahvpn.app

import android.content.Context
import java.io.File

/**
 * 0.13.0-android: tor + lyrebird for the Tor mode (bridges from [TorPlan], same torrc as Windows RunTorAsync).
 * CI ships pinned Maven artifacts (sha256 in .github/workflows/android.yml) as jniLibs/<abi>/libtor.so
 * (info.guardianproject:tor-android:0.4.9.18.1) and liblyrebird.so (org.briarproject:lyrebird-android:0.6.2),
 * plus the aar's res/raw geoip/geoip6 as assets/tor/geoip{,6}; both binaries are executables run from
 * nativeLibraryDir like the other engines. Error codes E170-E172 match Windows Errors.cs (Tor).
 */
object TorEnginePlan {
    const val LIB_TOR = "libtor.so"
    const val LIB_LYREBIRD = "liblyrebird.so"
    const val GEOIP_ASSET = "tor/geoip"
    const val GEOIP6_ASSET = "tor/geoip6"
    // Sizes inside tor-android 0.4.9.18.1; a size mismatch on disk means a stale/partial copy -> extract again.
    const val GEOIP_SIZE = 9955331L
    const val GEOIP6_SIZE = 16784893L

    fun argv(libDir: String, torrcPath: String) = listOf(File(libDir, LIB_TOR).path, "-f", torrcPath)

    fun lyrebirdPath(libDir: String) = File(libDir, LIB_LYREBIRD).path

    /** Bridges for this run; null = manual/webtunnel chosen but no valid bridge (E170, as Windows). */
    fun bridges(transport: String?, manual: String?): List<String>? =
        TorPlan.bridges(transport, manual).takeIf { it.isNotEmpty() }

    fun torrc(bridges: List<String>, dataDir: String, geoDir: String?, libDir: String,
              port: Int = TorPlan.PORT, control: Int = TorPlan.CONTROL_PORT): String =
        TorPlan.torrc(bridges, dataDir, geoDir, lyrebirdPath(libDir), port, control)

    /** Trace is only attempted once bootstrap is complete; before that the SOCKS port answers nothing useful. */
    fun bootstrapReady(pct: Int) = pct >= 100

    enum class Probe { Done, Wait, Iran }
    fun judge(t: Trace?): Probe = when {
        t == null -> Probe.Wait
        t.loc.equals("IR", ignoreCase = true) -> Probe.Iran
        else -> Probe.Done
    }

    /** One pass over the tor log: highest bootstrap % seen (-1 = none yet) and whether lyrebird failed to launch. */
    class Scan(val pct: Int, val ptFailed: Boolean)
    fun scan(lines: Iterable<String>): Scan {
        var pct = -1; var pt = false
        for (ln in lines) {
            val b = TorPlan.bootstrap(ln); if (b > pct) pct = b
            if (TorPlan.ptFailed(ln)) pt = true
        }
        return Scan(pct, pt)
    }

    fun needsExtract(onDiskSize: Long, assetSize: Long) = onDiskSize != assetSize
}

/**
 * One tor process on [TorPlan.PORT] (10880): torrc via [TorPlan], wait for Bootstrapped 100%, then a real
 * non-Iranian trace through the SOCKS port (ExcludeExitNodes {ir} in the torrc, trace proves it).
 * [dispose] kills tor and its lyrebird children (the whole tree, incl. orphans).
 */
class TorRunner(
    private val ctx: Context,
    private val transport: String? = null,
    private val manualBridges: String? = null,
    // «مرورگرها»: a browser profile's tor runs on its own SOCKS/control ports with its own data directory.
    val port: Int = TorPlan.PORT,
    val name: String = "tor",
    private val dirName: String = "tor",
) {
    @Volatile var proc: Proc? = null; private set
    @Volatile var trace: Trace? = null; private set
    @Volatile var why: String? = null; private set
    @Volatile var stage: String? = null; private set
    @Volatile var bootstrapPct: Int = -1; private set
    @Volatile private var disposed = false

    /** DataDirectory of this run (control_auth_cookie lives here, for the TUN stream counter). */
    val dataDir: File get() = File(ctx.filesDir, "$dirName/data")
    fun cookiePath(): String = TorPlan.cookieFile(dataDir.path)

    fun run(deadlineSec: Int = 175, cancelled: () -> Boolean = { false }, onStage: (String) -> Unit = {}): Boolean {
        val libDir = ctx.applicationInfo.nativeLibraryDir
        val tor = File(libDir, TorEnginePlan.LIB_TOR); val lyre = File(libDir, TorEnginePlan.LIB_LYREBIRD)
        if (!tor.exists() || !lyre.exists()) {
            why = "[${Err.TorMissing}] ${TorEnginePlan.LIB_TOR} / ${TorEnginePlan.LIB_LYREBIRD} is missing from the APK"; return false
        }
        // TorRunner(ctx) reads the transport/manual bridges from settings, as Candidate.runTor expects.
        val prefs = App.prefs(ctx)
        val bridges = TorEnginePlan.bridges(
            transport ?: prefs.getString(TorPlan.TRANSPORT_KEY, null),
            manualBridges ?: prefs.getString(TorPlan.BRIDGES_KEY, null))
        if (bridges == null) { why = "[${Err.TorNoBridge}] manual bridges chosen but no valid bridge line"; return false }
        val dir = File(ctx.filesDir, dirName).apply { mkdirs() }
        dataDir.mkdirs()
        val geoDir = extractGeoip(dir)
        val rc = File(dir, "torrc")
        rc.writeText(TorEnginePlan.torrc(bridges, dataDir.path, geoDir?.path, libDir, port, port + 1))
        val logs = File(ctx.filesDir, "logs").apply { mkdirs() }
        val logFile = File(logs, "$name.log")
        fun setStage(s: String) { stage = s; onStage(s) }
        setStage("Tor: starting bridge")
        val p = try {
            Proc(TorEnginePlan.argv(libDir, rc.path), dir, logFile, false, name)
        } catch (e: Exception) { why = "[${Err.TorMissing}] tor did not start: ${e.message}"; return false }
        synchronized(this) { if (disposed) { killTree(p); return false }; proc = p }
        val t0 = System.currentTimeMillis(); var iran = 0; var last = -1
        while ((System.currentTimeMillis() - t0) / 1000 < deadlineSec) {
            if (cancelled() || disposed) { why = "[${Err.Cancelled}] cancelled"; dispose(); return false }
            try { Thread.sleep(1000) } catch (_: InterruptedException) { dispose(); return false }
            if (p.exited) { why = "[${Err.EngineExited}] tor exited, code ${p.exitCode} (log $name.log)"; return false }
            val scan = TorEnginePlan.scan(try { logFile.readLines() } catch (_: Exception) { emptyList() })
            if (scan.ptFailed) { why = "[${Err.TorBootstrap}] Tor bridge (lyrebird) failed to launch (log $name.log)"; dispose(); return false }
            if (scan.pct != last && scan.pct >= 0) { last = scan.pct; bootstrapPct = scan.pct; setStage("Tor: bootstrap ${scan.pct}%") }
            if (!TorEnginePlan.bootstrapReady(scan.pct)) continue
            val t = Trace.viaSocks(port, 15000)
            when (TorEnginePlan.judge(t)) {
                TorEnginePlan.Probe.Wait -> continue
                TorEnginePlan.Probe.Iran -> if (++iran >= 3) { why = "[${Err.ExitIran}] Tor exit was Iran"; dispose(); return false }
                TorEnginePlan.Probe.Done -> { trace = t; return true }
            }
        }
        why = "[${Err.TorBootstrap}] Tor did not reach 100% bootstrap in $deadlineSec s (last: ${maxOf(0, last)}%) — try another bridge"
        dispose(); return false
    }

    /**
     * assets/tor/geoip{,6} (from the tor-android aar, copied by CI) -> filesDir/tor/geo/, re-extracted when the
     * on-disk size differs from the pinned artifact. Null when the assets are absent: tor still runs, only
     * ExcludeExitNodes {ir} loses its geo data (the trace check still rejects an Iranian exit).
     */
    private fun extractGeoip(dir: File): File? {
        val geo = File(dir, "geo").apply { mkdirs() }
        val want = listOf(
            TorEnginePlan.GEOIP_ASSET to TorEnginePlan.GEOIP_SIZE,
            TorEnginePlan.GEOIP6_ASSET to TorEnginePlan.GEOIP6_SIZE)
        for ((asset, size) in want) {
            val out = File(geo, asset.substringAfterLast('/'))
            if (!TorEnginePlan.needsExtract(if (out.exists()) out.length() else -1L, size)) continue
            try {
                val tmp = File(geo, out.name + ".tmp")
                ctx.assets.open(asset).use { input -> tmp.outputStream().use { input.copyTo(it) } }
                if (tmp.length() != size || !tmp.renameTo(out)) { tmp.delete(); return null }
            } catch (_: Exception) { return null }
        }
        return geo
    }

    /** Kill tor and every lyrebird it spawned, including orphans reparented after tor died. */
    fun dispose() {
        val p: Proc?
        synchronized(this) { disposed = true; p = proc }
        killTree(p)
    }

    private fun killTree(p: Proc?) {
        val roots = HashSet<Int>()
        p?.pid?.takeIf { it > 0 }?.let { roots.add(it) }
        // Only THIS tor's tree: its own torrc path in the cmdline. Killing every tor/lyrebird would kill the
        // main connection's Tor when a browser profile closes (and the reverse).
        val ownTorrc = File(ctx.filesDir, "$dirName/torrc").path
        Candidate.procTable().forEach { (pid, e) -> if (e.cmd.contains(ownTorrc)) roots.add(pid) }
        Candidate.killAll(roots)
        if (p != null) {
            try { p.process.destroy() } catch (_: Exception) { }
            val end = System.currentTimeMillis() + 3000
            while (!p.exited && System.currentTimeMillis() < end) Thread.sleep(50)
        }
    }
}
