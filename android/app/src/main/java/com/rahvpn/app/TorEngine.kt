package com.rahvpn.app

import android.content.Context
import java.io.BufferedReader
import java.io.File
import java.io.InputStreamReader
import java.net.InetSocketAddress
import java.net.Socket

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
              port: Int = TorPlan.PORT, control: Int = TorPlan.CONTROL_PORT, exitCountry: String = ""): String =
        TorPlan.torrc(bridges, dataDir, geoDir, lyrebirdPath(libDir), port, control, exitCountry)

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

    // ───── Tor stability (TorPlan pure logic, wired by TorRunner below) ─────
    fun stallDue(attemptElapsedSec: Double, sinceProgressSec: Double, pct: Int, overallElapsedSec: Double,
                 deadlineSec: Double = TorPlan.DEADLINE_SEC.toDouble()): Boolean =
        TorPlan.stallDue(attemptElapsedSec, sinceProgressSec, pct, overallElapsedSec, deadlineSec)

    fun attemptBridges(bridges: List<String>, attempt: Int): List<String> = TorPlan.attemptBridges(bridges, attempt)

    fun traceFailAction(fails: Int): TorPlan.TraceAction = TorPlan.traceFailAction(fails)

    /** Guard-state files deleted between attempts; the consensus cache stays (AvoidDiskWrites 0). */
    val guardStateFiles: List<String> get() = TorPlan.GUARD_STATE_FILES

    /**
     * One-shot control connection: cookie auth, then SIGNAL NEWNYM + SIGNAL CLEARDNSCACHE (fresh circuits).
     * True only when tor answered «250 OK» to all three. Never throws.
     */
    fun signalNewnym(controlPort: Int, cookiePath: String): Boolean = try {
        val auth = TorPlan.authLine(File(cookiePath).readBytes())
        if (auth == null) false else Socket().use { s ->
            s.soTimeout = 3000
            s.connect(InetSocketAddress("127.0.0.1", controlPort), 3000)
            val rd = BufferedReader(InputStreamReader(s.getInputStream(), Charsets.US_ASCII))
            val out = s.getOutputStream()
            fun cmd(line: String): Boolean {
                out.write(line.toByteArray(Charsets.US_ASCII)); out.flush()
                return TorPlan.replyOk(rd.readLine())
            }
            cmd(auth) && cmd(TorPlan.NEWNYM_LINE) && cmd(TorPlan.CLEAR_DNS_LINE)
        }
    } catch (_: Exception) { false }

    /** Live exit-country change + new identity on the running tor (SETCONF + NEWNYM). */
    fun signalLive(controlPort: Int, cookiePath: String, exitCountry: String): Boolean = try {
        val auth = TorPlan.authLine(File(cookiePath).readBytes())
        if (auth == null) false else Socket().use { s ->
            s.soTimeout = 3000
            s.connect(InetSocketAddress("127.0.0.1", controlPort), 3000)
            val rd = BufferedReader(InputStreamReader(s.getInputStream(), Charsets.US_ASCII))
            val out = s.getOutputStream()
            fun cmd(line: String): Boolean {
                out.write(line.toByteArray(Charsets.US_ASCII)); out.flush()
                return TorPlan.replyOk(rd.readLine())
            }
            cmd(auth) && cmd(TorPlan.setExitLine(exitCountry)) && cmd(TorPlan.NEWNYM_LINE) && cmd(TorPlan.CLEAR_DNS_LINE)
        }
    } catch (_: Exception) { false }
}

/** UI entry: new identity / live exit change for the main Tor connection. */
object TorEngine {
    fun newIdentity(ctx: Context): Boolean {
        val exit = App.prefs(ctx).getString(TorPlan.EXIT_KEY, "") ?: ""
        val cookie = TorPlan.cookieFile(File(ctx.filesDir, "tor/data").path)
        return TorEnginePlan.signalLive(TorPlan.CONTROL_PORT, cookie, exit)
    }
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
        val logs = File(ctx.filesDir, "logs").apply { mkdirs() }
        val logFile = File(logs, "$name.log")
        fun setStage(s: String) { stage = s; onStage(s) }
        setStage("Tor: راه‌اندازی پل")
        // Tor stability: attempts of a rotating 3-bridge interleaved window (TorPlan.attemptBridges) under the
        // SAME overall deadline. A stalled attempt (TorPlan.stallDue) or 4 trace failures is killed, its guard
        // state deleted (consensus cache kept: AvoidDiskWrites 0) and the next window starts.
        val t0 = System.currentTimeMillis(); var last = -1
        fun overallSec() = (System.currentTimeMillis() - t0) / 1000.0
        var attempt = 0
        while (overallSec() < deadlineSec) {
            val window = TorEnginePlan.attemptBridges(bridges, attempt)
            rc.writeText(TorEnginePlan.torrc(window, dataDir.path, geoDir?.path, libDir, port, port + 1, prefs.getString(TorPlan.EXIT_KEY, "") ?: ""))
            if (attempt > 0) setStage("Tor: تلاش ${attempt + 1} با دستهٔ پل بعدی")
            val p = try {
                Proc(TorEnginePlan.argv(libDir, rc.path), dir, logFile, false, name)
            } catch (e: Exception) { why = "[${Err.TorMissing}] tor did not start: ${e.message}"; return false }
            synchronized(this) { if (disposed) { killTree(p); return false }; proc = p }
            val attemptT0 = System.currentTimeMillis()
            var lastProgressAt = 0.0; var attemptLast = -1; var iran = 0; var traceFails = 0; var rotate = false
            fun attemptSec() = (System.currentTimeMillis() - attemptT0) / 1000.0
            while (overallSec() < deadlineSec) {
                if (cancelled() || disposed) { why = "[${Err.Cancelled}] cancelled"; dispose(); return false }
                try { Thread.sleep(1000) } catch (_: InterruptedException) { dispose(); return false }
                if (p.exited) { why = "[${Err.EngineExited}] tor exited, code ${p.exitCode} (log $name.log)"; return false }
                val scan = TorEnginePlan.scan(try { logFile.readLines() } catch (_: Exception) { emptyList() })
                if (scan.ptFailed) { why = "[${Err.TorBootstrap}] Tor bridge (lyrebird) failed to launch (log $name.log)"; dispose(); return false }
                if (scan.pct > attemptLast) { attemptLast = scan.pct; lastProgressAt = attemptSec() }
                if (scan.pct != last && scan.pct >= 0) { last = scan.pct; bootstrapPct = scan.pct; setStage("Tor: بوت ${scan.pct}٪") }
                if (!TorEnginePlan.bootstrapReady(scan.pct)) {
                    if (TorEnginePlan.stallDue(attemptSec(), attemptSec() - lastProgressAt, maxOf(0, scan.pct),
                            overallSec(), deadlineSec.toDouble())) { rotate = true; break }
                    continue
                }
                val t = Trace.viaSocks(port, 15000)
                when (TorEnginePlan.judge(t)) {
                    TorEnginePlan.Probe.Wait -> {
                        // Tor stability: 2 trace fails = NEWNYM + CLEARDNSCACHE, 4 = next bridge window
                        when (TorEnginePlan.traceFailAction(++traceFails)) {
                            TorPlan.TraceAction.Newnym -> {
                                setStage("Tor: آزمون خروجی جواب نداد؛ مدار تازه درخواست شد (NEWNYM)…")
                                State.log("Tor: آزمون خروجی جواب نداد؛ مدار تازه درخواست شد (NEWNYM)…")
                                if (!TorEnginePlan.signalNewnym(port + 1, cookiePath()))
                                    State.log("⚠ Tor: درخواست مدار تازه (NEWNYM) فرستاده نشد (درگاه کنترل وصل نیست)")
                            }
                            TorPlan.TraceAction.Rotate -> { rotate = true; break }
                            TorPlan.TraceAction.None -> {}
                        }
                    }
                    TorEnginePlan.Probe.Iran -> if (++iran >= 3) { why = "[${Err.ExitIran}] Tor exit was Iran"; dispose(); return false }
                    TorEnginePlan.Probe.Done -> { trace = t; return true }
                }
            }
            if (!rotate || deadlineSec - overallSec() <= TorPlan.STALL_DEADLINE_GUARD_SEC) break
            State.log(TorPlan.rotateLog(last, attempt))
            setStage("Tor: چرخش به دستهٔ پل بعدی…")
            killTree(p) // kill the stalled attempt (whole tree) before the next window
            synchronized(this) { if (proc === p) proc = null }
            for (f in TorEnginePlan.guardStateFiles) try { File(dataDir, f).delete() } catch (_: Exception) { }
            if (cancelled() || disposed) { why = "[${Err.Cancelled}] cancelled"; dispose(); return false }
            last = -1; attempt++
        }
        why = "[${Err.TorBootstrap}] Tor did not reach 100% bootstrap in $deadlineSec s (last: ${maxOf(0, last)}%) — try another bridge"
        dispose(); return false
    }

    /**
     * Tor stability, soft E301 recovery: the tunnel stopped carrying data but tor is alive — ask for fresh
     * circuits (NEWNYM + CLEARDNSCACHE) and probe the SOCKS trace again BEFORE any restart/reconnect.
     * True = data passes again. Blocking (watchdog thread); never throws.
     */
    fun softRecover(): Boolean {
        if (disposed || proc?.exited != false) return false
        State.log(TorPlan.SOFT_LOG)
        if (!TorEnginePlan.signalNewnym(port + 1, cookiePath())) {
            State.log("⚠ Tor: ترمیم نرم نشد؛ درگاه کنترل وصل نیست"); return false
        }
        repeat(3) {
            if (disposed) return false
            try { Thread.sleep(2000) } catch (_: InterruptedException) { return false }
            val t = Trace.viaSocks(port, 4000)
            if (t != null && !t.loc.equals("IR", ignoreCase = true)) {
                trace = t; State.log("Tor: مدار تازه جواب داد؛ داده دوباره رد می‌شود ✓"); return true
            }
        }
        State.log("Tor: مدار تازه هم جواب نداد؛ اتصال دوباره انجام می‌شود")
        return false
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
