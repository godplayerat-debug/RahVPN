package com.rahvpn.app

import android.content.Context
import java.io.File

/**
 * 0.13.0-android (Hark, engines side): xray for the ported modes (Firefox VPN, Ghostunnel, free configs, Windscribe/Proton).
 * CI ships Xray-core v25.5.16 (XTLS release zips, sha256-pinned in .github/workflows/android.yml) as jniLibs/<abi>/libxray.so,
 * started as `libxray.so run -c <json>` like the other engines. Same config shape as Windows GhostPlan.XrayConfig.
 */
object XrayPlan {
    const val LIB = "libxray.so"

    /** Local SOCKS5 (UDP on) on [port] → [outbound]; with [uplinkPort] > 0 the outbound is dialed through a local SOCKS uplink. null = bad input. */
    fun config(outbound: String?, port: Int, uplinkPort: Int = 0): String? {
        val o = outbound?.trim() ?: return null
        if (!o.startsWith("{") || !o.endsWith("}") || port !in 1..65535 || uplinkPort !in 0..65535 || uplinkPort == port) return null
        val via = if (uplinkPort > 0) "{\"proxySettings\":{\"tag\":\"uplink\",\"transportLayer\":true}," + o.substring(1) else o
        val up = if (uplinkPort > 0) ",{\"protocol\":\"socks\",\"tag\":\"uplink\",\"settings\":{\"servers\":[{\"address\":\"127.0.0.1\",\"port\":$uplinkPort}]}}" else ""
        return "{\"log\":{\"loglevel\":\"warning\"}," + FreeConfigPlan.XRAY_POLICY +
            "\"dns\":{\"servers\":[\"https://1.1.1.1/dns-query\"],\"queryStrategy\":\"UseIPv4\"}," +
            "\"inbounds\":[{\"listen\":\"127.0.0.1\",\"port\":$port,\"protocol\":\"socks\",\"settings\":{\"udp\":true,\"auth\":\"noauth\"}}]," +
            "\"outbounds\":[$via$up]}"
    }

    fun argv(libDir: String, cfgPath: String) = listOf(File(libDir, LIB).path, "run", "-c", cfgPath)

    /** No geoip.dat/geosite.dat ship on Android, so a config with geo rules would make xray exit at start. */
    fun usesGeo(cfg: String) = cfg.contains("geoip:") || cfg.contains("geosite:")

    /** Result of one trace through the SOCKS port: done (foreign exit), wait (no answer yet), or Iran (count; 3 = give up). */
    enum class Probe { Done, Wait, Iran }
    fun judge(t: Trace?, allowIran: Boolean = false): Probe = when {
        t == null -> Probe.Wait
        t.loc.equals("IR", ignoreCase = true) && !allowIran -> Probe.Iran
        else -> Probe.Done
    }
}

/** One xray process for one config; [run] waits for a real non-Iranian trace through [port] (as Engines.cs does for Fenix/Ghostunnel). */
class XrayRunner(private val ctx: Context, val name: String, val port: Int, private val config: String) {
    @Volatile var proc: Proc? = null; private set
    @Volatile var trace: Trace? = null; private set
    @Volatile var why: String? = null; private set

    fun run(deadlineSec: Int, cancelled: () -> Boolean, allowIran: Boolean = false): Boolean {
        if (XrayPlan.usesGeo(config)) { why = "[${Err.EngineMissing}] xray: geoip/geosite rules need geo files that Android does not ship"; return false }
        val lib = File(ctx.applicationInfo.nativeLibraryDir, XrayPlan.LIB)
        if (!lib.exists()) { why = "[${Err.EngineMissing}] ${XrayPlan.LIB} is missing from the APK"; return false }
        val dir = File(ctx.filesDir, "xray").apply { mkdirs() }
        val cfg = File(dir, "xray-$name.json"); cfg.writeText(config)
        val logs = File(ctx.filesDir, "logs").apply { mkdirs() }
        val p = Proc(XrayPlan.argv(ctx.applicationInfo.nativeLibraryDir, cfg.path), dir, File(logs, "xray-$name.log"), false, "xray-$name")
        proc = p
        val t0 = System.currentTimeMillis(); var iran = 0
        while ((System.currentTimeMillis() - t0) / 1000 < deadlineSec) {
            if (cancelled()) { why = "[${Err.Cancelled}] cancelled"; dispose(); return false }
            try { Thread.sleep(700) } catch (_: InterruptedException) { dispose(); return false }
            if (p.exited) { why = "[${Err.EngineExited}] xray ($name) exited, code ${p.exitCode} (log xray-$name.log)"; return false }
            val t = Trace.viaSocks(port, 7000)
            when (XrayPlan.judge(t, allowIran)) {
                XrayPlan.Probe.Wait -> continue
                XrayPlan.Probe.Iran -> if (++iran >= 3) { why = "[${Err.ExitIran}] xray ($name) exit was Iran"; dispose(); return false }
                XrayPlan.Probe.Done -> { trace = t; return true }
            }
        }
        why = "[${Err.Timeout}] xray ($name): no answer in $deadlineSec s"; dispose(); return false
    }

    fun dispose() { val p = proc ?: return; try { p.process.destroy() } catch (_: Exception) { } }

    /** Dispose and wait (bounded) for exit so a replacement can bind the same SOCKS port (Fenix renewal swap). */
    fun disposeAndWait(timeoutMs: Long = 3000) {
        val p = proc ?: return; dispose()
        val end = System.currentTimeMillis() + timeoutMs
        while (!p.exited && System.currentTimeMillis() < end) try { Thread.sleep(50) } catch (_: InterruptedException) { break }
    }
}


/** sing-box ≥1.14 (libsingbox.so, CI-pinned): OpenVPN client endpoint for Proton/Windscribe/VPN Gate. */
class SingBoxRunner(private val ctx: Context, val name: String, val port: Int, private val config: String) {
    @Volatile var proc: Proc? = null; private set
    @Volatile var trace: Trace? = null; private set
    @Volatile var why: String? = null; private set

    fun run(deadlineSec: Int, cancelled: () -> Boolean): Boolean {
        val lib = File(ctx.applicationInfo.nativeLibraryDir, "libsingbox.so")
        if (!lib.exists()) { why = "[${Err.EngineMissing}] libsingbox.so is missing from the APK"; return false }
        val dir = File(ctx.filesDir, "singbox").apply { mkdirs() }
        val cfg = File(dir, "singbox-$name.json"); cfg.writeText(config)
        val logs = File(ctx.filesDir, "logs").apply { mkdirs() }
        val p = Proc(listOf(lib.path, "run", "-c", cfg.path), dir, File(logs, "singbox-$name.log"), false, "singbox-$name")
        proc = p
        val t0 = System.currentTimeMillis(); var iran = 0
        while ((System.currentTimeMillis() - t0) / 1000 < deadlineSec) {
            if (cancelled()) { why = "[${Err.Cancelled}] cancelled"; dispose(); return false }
            try { Thread.sleep(700) } catch (_: InterruptedException) { dispose(); return false }
            if (p.exited) { why = "[${Err.EngineExited}] sing-box ($name) exited, code ${p.exitCode} (log singbox-$name.log)"; return false }
            val t = Trace.viaSocks(port, 7000)
            when (XrayPlan.judge(t)) {
                XrayPlan.Probe.Wait -> continue
                XrayPlan.Probe.Iran -> if (++iran >= 3) { why = "[${Err.ExitIran}] sing-box ($name) exit was Iran"; dispose(); return false }
                XrayPlan.Probe.Done -> { trace = t; return true }
            }
        }
        why = "[${Err.Timeout}] sing-box ($name): no answer in $deadlineSec s"; dispose(); return false
    }

    fun dispose() { val p = proc ?: return; try { p.process.destroy() } catch (_: Exception) { } }
}
