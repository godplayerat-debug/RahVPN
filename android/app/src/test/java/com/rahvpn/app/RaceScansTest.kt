package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.util.Collections

/**
 * 0.12.0 اندروید (پورت بخش اسکن RaceAsync ویندوز): کدام اسکن برای کدام حالت، برنامه‌ریزی همه پیش از نوبت، حافظهٔ همین شبکه بی‌اسکن و
 * بی‌نوبت، نبود libxray / libwarpscout = موتور با اسکن خودش؛ و سیم‌کشی در مسابقه و Candidate (prepareScans پیش از spawn، موتور xray
 * روی نشانی‌های BPB، aether با --peer warpscout، انتظار Outline / مستقیم برای پایان اسکن‌ها).
 */
class RaceScansTest {
    private fun src(n: String): String { val rel = "src/main/java/com/rahvpn/app/$n"; return listOf(File(rel), File("app/$rel"), File("android/app/$rel")).first { it.exists() }.readText() }
    private fun needed(m: Mode, v6: Boolean) = RaceScans.needed(RaceScans.items(Plan.specs(m, v6, null)))

    @Test fun scansPerMode() {
        val auto = needed(Mode.Auto, true)
        assertTrue("Auto: BPB for wg", auto.first)
        assertEquals("Auto: BPB NAT64 for every wg-nat64 gateway", listOf("de", "fi", "uk"), auto.second)
        assertEquals("Auto: warpscout for masque and every masque-nat64", setOf("masque4", "masque-nat64-de", "masque-nat64-fi", "masque-nat64-uk"), auto.third.toSet())
        assertEquals(Triple(true, emptyList<String>(), emptyList<String>()), needed(Mode.WireGuard, false))
        val mq = needed(Mode.Masque, false)
        assertTrue("Masque: warpscout only", !mq.first && mq.second.isEmpty() && mq.third == listOf("masque4"))
        val hy = needed(Mode.Hybrid, true)
        assertTrue("Hybrid WARP engines: hybrid-wg → BPB, hybrid-masque → warpscout", hy.first && hy.third == listOf("masque4"))
        assertTrue("Hybrid WARP engines are items", RaceScans.items(Plan.specs(Mode.Hybrid, true, null)).any { it.first == "hybrid-wg" })
        for (m in listOf(Mode.Direct, Mode.Outline, Mode.Free)) assertEquals("$m: no scan", Triple(false, emptyList<String>(), emptyList<String>()), needed(m, true))
        assertTrue("QUIC MASQUE never", RaceScans.items(Plan.specs(Mode.Masque, false, null)).filter { it.second.trim() == "--masque" }.all { WarpscoutPlan.key(it.first, it.second) == null })
    }

    @Test(timeout = 30_000) fun startPlansCachesAndFallsBack() {
        val saved = listOf(BpbWarpScan.dir, BpbWarpScan.start, WarpscoutScan.dir, WarpscoutScan.exe)
        val root = kotlin.io.path.createTempDirectory("rs").toFile(); val lib = File(root, "lib").apply { mkdirs() }
        val log = Collections.synchronizedList(ArrayList<String>())
        try {
            // this network's last scans: BPB and warpscout masque4
            val now = System.currentTimeMillis() / 1000
            val acc = BpbWarp.Account("cHJpdg==", "cGVlcg==", "2606:4700::1", "AQID")
            File(root, "bpb-warp").mkdirs(); File(root, "bpb-warp/wifi1.txt").writeText(BpbWarpScan.formatCache(acc, listOf(BpbWarp.Result("162.159.192.1:2408", 70, 0.0)), now))
            File(root, "warpscout").mkdirs(); File(root, "warpscout/wifi1.txt").writeText("masque4|162.159.198.1:443|$now\n")
            val specs = Plan.specs(Mode.Auto, false, null)
            val r = RaceScans.start(lib.path, root, Mode.Auto, 10, specs, false, false, "wifi1", { log.add(it) }, { false }, System.currentTimeMillis())
            assertTrue(r.bpbPlanned && r.wsPlanned && !r.nat64Planned); assertFalse("no libxray.so", r.hasXray)
            val b = r.awaitBpb { false }
            assertNotNull(b); assertTrue("cache: no scan, no xray needed", b!!.fromCache && b.endpoints == listOf("162.159.192.1:2408"))
            val w = r.awaitWs("masque4") { false }
            assertTrue("warpscout cache without the binary", w != null && w.fromCache && w.best == "162.159.198.1:443")
            assertNull("NAT64 not planned (no IPv6 methods)", r.awaitNat64("de") { false })
            assertTrue(log.any { it.startsWith("اسکن نشانی‌ها: BPB-Warp-Scanner (WireGuard)") && it.contains("warpscout (MASQUE: masque4)") && it.contains("حداکثر 2 اسکن تازه هم‌زمان") && it.contains("ثانیهٔ 6.2") })
            // fresh scan on another network without the binaries → nothing (engines scan by themselves), never hangs
            log.clear()
            val r2 = RaceScans.start(lib.path, root, Mode.Auto, 10, specs, false, true, "wifi2", { log.add(it) }, { false }, System.currentTimeMillis())
            val b2 = r2.awaitBpb { false }
            assertTrue("BPB without libxray.so: not usable", b2 == null || !b2.usable)
            assertNull("warpscout without libwarpscout.so: none", r2.awaitWs("masque4") { false })
            val end = System.currentTimeMillis() + 5000; while (log.none { it.contains("libxray.so missing") } && System.currentTimeMillis() < end) Thread.sleep(20)
            assertTrue(log.any { it.contains("libxray.so missing") }); assertTrue(log.any { it.contains("libwarpscout.so missing") })
            // Direct: nothing planned, nothing logged
            val r3 = RaceScans.start(lib.path, root, Mode.Direct, 10, Plan.specs(Mode.Direct, true, null), true, false, "wifi1", { log.add("D:$it") }, { false }, System.currentTimeMillis())
            assertTrue(!r3.bpbPlanned && !r3.wsPlanned && !r3.nat64Planned && log.none { it.startsWith("D:") })
            assertNull(r3.awaitBpb { false }); assertNull(r3.awaitWs("masque4") { false })
        } finally {
            @Suppress("UNCHECKED_CAST") run { BpbWarpScan.dir = saved[0] as File; BpbWarpScan.start = saved[1] as (File, String) -> AutoCloseable; WarpscoutScan.dir = saved[2] as File; WarpscoutScan.exe = saved[3] as String? }
        }
    }

    @Test fun wiredIntoRaceAndCandidate() {
        val e = src("Engines.kt")
        assertTrue("race starts the scans before the candidates", Regex("scans = RaceScans\\.start\\([^\\n]+\\n[\\s\\S]{0,600}?all\\.forEach \\{ c -> thread").containsMatchIn(e))
        assertTrue("a fresh race (freshScan) scans afresh", e.contains("all.map { it.spec }, v6, freshScan, raceUplink, log, cancelled, start)"))
        assertTrue("scanned endpoint before the engine starts", Regex("prepareScans\\(\\)\\s*\\n\\s*if \\(cancelled\\) return false\\s*\\n\\s*if \\(!spawn\\(\\)\\) return false").containsMatchIn(e))
        assertTrue("Hybrid WARP engines too", e.contains("w.prepareScans(); w.spawn()"))
        assertTrue("WireGuard on BPB = xray engine (best 3, balancer)", e.contains("cfg.writeText(BpbWarp.engineConfig(o.endpoints, acc, port))") && e.contains("argv = listOf(\"\$lib/libxray.so\", \"run\", \"-c\", cfg.path); onBpb = true"))
        assertTrue("MASQUE on warpscout = aether --peer/--masque-sni", e.contains("WarpscoutPlan.engineArgs(name, spec.args, k, it.best, it.sni)") && e.contains("argv = b(inj); onWs = true"))
        assertTrue("NAT64 per gateway", e.contains("if (bpbNat64Cc != null) sc.awaitNat64(bpbNat64Cc, stop) else sc.awaitBpb(stop)"))
        assertTrue("Outline / Direct strategy search waits for the scans (not Hybrid)", e.contains("if (!hybrid && g != null) { stage = \"منتظر پایان اسکن نشانی‌ها\"; g.quiet(ScanGate.QUIET_MAX_MS) { cancelled }"))
        val rs = src("RaceScans.kt")
        val planAt = rs.indexOf("gate.plan(ScanGate.BPB,"); val runAt = rs.indexOf("thread(isDaemon = true, name = \"scan-bpb\")")
        assertTrue("every scanner planned before any takes its turn", planAt in 1 until runAt && rs.indexOf("gate.plan(ScanGate.WARPSCOUT") in 1 until runAt && rs.indexOf("gate.plan(ScanGate.BPB_NAT64") in 1 until runAt)
        assertTrue("each scanner releases its slot and closes its board", rs.contains("finally { gate.done(ScanGate.BPB); r.bpb.close() }") && rs.contains("finally { gate.done(ScanGate.WARPSCOUT); r.ws.close() }") && rs.contains("finally { gate.done(ScanGate.BPB_NAT64); r.nat64.close() }"))
        assertTrue("engine wait counted from the scanner's turn", rs.contains("while (!stop() && !board.isSet(key) && !gate.isStarted(scanner)) Thread.sleep(50)"))
    }
}
