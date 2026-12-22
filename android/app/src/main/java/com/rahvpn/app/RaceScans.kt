package com.rahvpn.app

import java.io.File
import kotlin.concurrent.thread

/**
 * 0.12.0 اندروید (پورت بخش اسکن RaceAsync در Engines.cs ویندوز): اسکن‌های نشانی یک مسابقه — BPB-Warp-Scanner برای WireGuard ساده
 * (wg / hybrid-wg)، BPB روی NAT64 برای wg-nat64-<cc>، و warpscout برای MASQUE روی HTTP/2 (masque، masque-nat64-<cc>، hybrid-masque،
 * warp-psiphon، mim). قبلاً اندروید هیچ اسکن جدایی نداشت (aether --scan turbo). هر اسکنر نتیجه‌اش را به محض معلوم شدن روی یک
 * [ScanBoard] می‌گذارد؛ حداکثر ۲ اسکن تازه هم‌زمان ([ScanGate])؛ هر اسکن تازه تا ۶۵٪ زمان اسکن نشانی‌ها را به موتور می‌دهد ([ScanWindow]).
 * حافظهٔ همین شبکه هرگز منتظر نوبت نمی‌ماند. نبود libxray.so / libwarpscout.so یا شکست اسکن = موتور با اسکن خودش، مثل قبل.
 */
class RaceScans(val totalSec: Int, val hasXray: Boolean, val gate: ScanGate, private val startMs: Long) {
    val bpb = ScanBoard<BpbWarpScan.Outcome>()
    val nat64 = ScanBoard<BpbWarpScan.Outcome>()
    val ws = ScanBoard<WarpscoutScan.KeyResult>()
    @Volatile var bpbPlanned = false; @Volatile var nat64Planned = false; @Volatile var wsPlanned = false
    fun raceMs() = System.currentTimeMillis() - startMs

    /** صبر برای نتیجهٔ یک اسکنر: تا شروع نوبتش (یا رسیدن نتیجه) بی‌سقف، بعد تا waitMs (همان Gate.Started ویندوز). */
    private fun <T : Any> await(board: ScanBoard<T>, key: String, scanner: String, waitMs: Int, stop: () -> Boolean): T? {
        while (!stop() && !board.isSet(key) && !gate.isStarted(scanner)) Thread.sleep(50)
        return board.await(key, waitMs.toLong(), stop)
    }
    fun awaitBpb(stop: () -> Boolean) = if (!bpbPlanned) null else await(bpb, PLAIN, ScanGate.BPB, BpbPlan.waitMs(totalSec), stop)
    fun awaitNat64(cc: String, stop: () -> Boolean) = if (!nat64Planned) null else await(nat64, cc, ScanGate.BPB_NAT64, BpbPlan.nat64WaitMs(totalSec, Methods.NAT64_PREFIXES.size), stop)
    fun awaitWs(key: String, stop: () -> Boolean) = if (!wsPlanned) null else await(ws, key, ScanGate.WARPSCOUT, WarpscoutPlan.waitMs(totalSec), stop)

    companion object {
        const val PLAIN = "wg4"

        /** (نام، آرگومان) موتورهای aether نامزدها و موتورهای WARP حالت ترکیبی. */
        fun items(specs: List<Spec>): List<Pair<String, String>> = specs.flatMap { s -> listOf(s) + s.warps }.flatMap { listOfNotNull(it, it.under) }.filter { it.kind == Spec.Kind.Aether }.map { it.name to it.args }

        /** کدام اسکن‌ها برای این نامزدها لازم است: (BPB ساده؟، دروازه‌های BPB NAT64، کلیدهای warpscout). */
        fun needed(items: List<Pair<String, String>>): Triple<Boolean, List<String>, List<String>> = Triple(
            items.any { BpbPlan.eligible(it.first, it.second) },
            items.mapNotNull { BpbPlan.nat64Cc(it.first, it.second) }.distinct(),
            items.mapNotNull { WarpscoutPlan.key(it.first, it.second) }.distinct())

        /**
         * همهٔ اسکنرهای این مسابقه را برنامه‌ریزی (پیش از هر نوبت) و اجرا می‌کند؛ نتیجه‌ها روی تخته‌ها. lib = nativeLibraryDir، root = filesDir.
         */
        fun start(lib: String, root: File, mode: Mode, totalSec: Int, specs: List<Spec>, v6: Boolean, fresh: Boolean, uplink: String?,
                  log: (String) -> Unit, stop: () -> Boolean, startMs: Long): RaceScans {
            val xray = File(lib, "libxray.so"); val wsExe = File(lib, "libwarpscout.so")
            val gate = ScanGate()
            val r = RaceScans(totalSec, xray.exists(), gate, startMs)
            val (plain, n64, keys) = needed(items(specs))
            BpbWarpScan.dir = File(root, "bpb-warp"); WarpscoutScan.dir = File(root, "warpscout")
            WarpscoutScan.exe = if (wsExe.exists()) wsExe.path else null
            BpbWarpScan.start = { cfg, name -> procCloser(listOf(xray.path, "run", "-c", cfg.path), root, File(root, "logs/$name.log"), name) }
            val window = { ScanWindow.leftMs(totalSec, r.raceMs()) }
            fun turn(name: String): () -> AutoCloseable? = { gate.enter(name, stop) }
            fun lines(l: List<String>) = synchronized(l) { l.toList() }.forEach { log(it) }
            // ۱) برنامه‌ریزی همه پیش از هر نوبت (ترتیب حالت)
            if (plain) { r.bpbPlanned = true; gate.plan(ScanGate.BPB, ScanGate.priority(ScanGate.BPB, mode)) }
            val gws = Methods.NAT64_PREFIXES.filter { it.first in n64 }.map { it.first to it.second }
            if (gws.isNotEmpty()) { r.nat64Planned = true; gate.plan(ScanGate.BPB_NAT64, ScanGate.priority(ScanGate.BPB_NAT64, mode)) }
            val jobs = WarpscoutScan.jobs(keys, Methods.NAT64_PREFIXES.map { it.first to it.second })
            if (jobs.isNotEmpty()) { r.wsPlanned = true; gate.plan(ScanGate.WARPSCOUT, ScanGate.priority(ScanGate.WARPSCOUT, mode)) }
            // ۲) اجرا
            if (plain) thread(isDaemon = true, name = "scan-bpb") {
                try {
                    val o = BpbWarpScan.run(uplink, BpbWarp.countFor(totalSec), fresh, stop, r.hasXray, turn(ScanGate.BPB), window) { e -> r.bpb.set(PLAIN, e) }
                    r.bpb.set(PLAIN, o); lines(o.lines)
                } catch (_: Throwable) { } finally { gate.done(ScanGate.BPB); r.bpb.close() }
            }
            if (gws.isNotEmpty()) thread(isDaemon = true, name = "scan-bpb-nat64") {
                try {
                    val o = BpbWarpScan.runNat64(uplink, gws, BpbPlan.nat64Count(totalSec, gws.size), fresh, v6, stop, r.hasXray, turn(ScanGate.BPB_NAT64), { cc, x -> r.nat64.set(cc, x) }, window)
                    lines(o.lines)
                } catch (_: Throwable) { } finally { gate.done(ScanGate.BPB_NAT64); r.nat64.close() }
            }
            if (jobs.isNotEmpty()) thread(isDaemon = true, name = "scan-warpscout") {
                try {
                    val o = WarpscoutScan.scan(uplink, jobs, WarpscoutPlan.sampleFor(totalSec), WarpscoutPlan.scanCapMs(totalSec), fresh, v6, stop, turn(ScanGate.WARPSCOUT), { k -> r.ws.set(k.key, k) }, window)
                    lines(o.lines)
                } catch (_: Throwable) { } finally { gate.done(ScanGate.WARPSCOUT); r.ws.close() }
            }
            if (plain || gws.isNotEmpty() || jobs.isNotEmpty())
                log("اسکن نشانی‌ها: " + listOfNotNull(if (plain) "BPB-Warp-Scanner (WireGuard)" else null, if (gws.isNotEmpty()) "BPB روی NAT64 (${gws.joinToString(",") { it.first }})" else null,
                    if (jobs.isNotEmpty()) "warpscout (MASQUE: ${jobs.joinToString(",") { it.first }})" else null).joinToString("، ") +
                    " — حداکثر ${ScanGate.CAP} اسکن تازه هم‌زمان" + (ScanWindow.deliverByMs(totalSec)?.let { "، نشانی‌ها تا ثانیهٔ ${"%.1f".format(java.util.Locale.US, it / 1000.0)} به موتورها" } ?: ""))
            return r
        }

        /** یک پروسه (xray اسکن) که با close کامل بسته می‌شود. */
        fun procCloser(argv: List<String>, workDir: File, logFile: File, tag: String): AutoCloseable {
            logFile.parentFile?.mkdirs()
            val p = Proc(argv, workDir, logFile, false, tag)
            return AutoCloseable { try { Candidate.killAll(setOf(p.pid)) } catch (_: Throwable) { }; try { p.process.destroy() } catch (_: Throwable) { } }
        }
    }
}
