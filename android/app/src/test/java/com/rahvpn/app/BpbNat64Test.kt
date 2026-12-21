package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.util.Random
import java.util.concurrent.atomic.AtomicInteger

/**
 * 0.12.0 Android scanners, WireGuard over NAT64 → BPB-Warp-Scanner (port of Windows a97d4e6, tools/bpbtest NAT64 part): BPB's endpoint
 * space inside each gateway's /96, which methods (wg-nat64-<cc>, hybrid-wg-nat64; not MASQUE / Psiphon / plain), the shared count and
 * wait, round robin, own port ranges, runtime with a fake xray (one xray for all gateways, ranking + cache per gateway, forget one
 * gateway, rescan only the uncached, no IPv6 → no scan, fresh → all), and the wiring in Engines.kt.
 */
class BpbNat64Test {
    private fun src(n: String): String {
        val rel = "src/main/java/com/rahvpn/app/$n"
        return listOf(File(rel), File("app/$rel"), File("android/app/$rel")).first { it.exists() }.readText()
    }
    private val regJson = """{"id":"x","config":{"client_id":"AQID","peers":[{"public_key":"bmXOC+F1FxEMF9dyiK2H5/1SUtzH0JuVo51h2wPfgyo=","endpoint":{"v4":"162.159.192.1:0"}}],"interface":{"addresses":{"v4":"172.16.0.2","v6":"2606:4700:110:8a36:df92:102a:9602:fa18"}}}}"""
    private val de = "2a01:4f8:c2c:123f:64::"; private val fi = "2a01:4f9:c010:3f02:64::"

    @Test fun endpointsInsideTheGateway() {
        val l = BpbWarp.generateNat64(de, 200, Random(3))
        assertEquals(200, l.size); assertEquals(200, l.toSet().size)
        for (e in l) {
            val m = Regex("^\\[(.+)\\]:(\\d+)$").find(e)!!
            val b = BpbWarp.parseV6(m.groupValues[1])!!
            val p = BpbWarp.parseV6(de)!!
            for (i in 0 until 12) assertEquals(e, p[i], b[i])                       // inside the gateway's /96
            val v4 = (12 until 16).joinToString(".") { b[it].toString() } + "."
            assertTrue(e, BpbWarp.V4_PREFIXES.any { v4.startsWith(it) })            // BPB's IPv4 space embedded
            assertTrue(e, m.groupValues[2].toInt() in BpbWarp.PORTS)
        }
    }

    @Test fun plan() {
        assertEquals("de", BpbPlan.nat64Cc("wg-nat64-de", "--wg --peer [${de}a29f:c001]:2408"))
        assertEquals("fi", BpbPlan.nat64Cc("wg-nat64-fi", "--wg --peer [${fi}a29f:c001]:2408"))
        assertEquals("de", BpbPlan.nat64Cc("hybrid-wg-nat64", "--wg --peer [${de}a29f:c001]:2408"))
        assertNull("MASQUE over NAT64 is warpscout's", BpbPlan.nat64Cc("masque-nat64-de", "--masque --h2 --peer [${de}a29f:c601]:443"))
        assertNull("plain WireGuard", BpbPlan.nat64Cc("wg", "--wg")); assertNull("WARP+Psiphon", BpbPlan.nat64Cc("wg-nat64-de", "--wg --psiphon"))
        assertNull("only the WireGuard-over-NAT64 methods by name", BpbPlan.nat64Cc("wg-psiphon", "--wg --peer [${de}a29f:c001]:2408"))
        assertNull("unknown gateway", BpbPlan.nat64Cc("wg-nat64-xx", "--wg --peer [2001:db8::a29f:c001]:2408"))
        // every WireGuard-over-NAT64 method the Plan builds (Auto with IPv6, WireGuard «on NAT64», Hybrid «on NAT64» and auto+IPv6) is covered
        val autoV6 = Plan.specs(Mode.Auto, true, null, MethodOpts()).filter { it.name.startsWith("wg-nat64-") }
        assertTrue(autoV6.isNotEmpty()); for (s in autoV6) assertNotNull(s.name, BpbPlan.nat64Cc(s.name, s.args))
        val o = MethodOpts().with("wg.route", "nat64")
        val wgN = Plan.specs(Mode.WireGuard, true, null, o).filter { it.name.startsWith("wg-nat64-") }
        assertEquals(Methods.NAT64_PREFIXES.size, wgN.size); assertEquals(Methods.NAT64_PREFIXES.map { it.first }, wgN.map { BpbPlan.nat64Cc(it.name, it.args) })
        val h = Plan.hybrid(true, MethodOpts()).warps.filter { BpbPlan.nat64Cc(it.name, it.args) != null }.map { it.name }
        assertEquals(listOf("hybrid-wg-nat64"), h)
        // shared count (Windows Nat64Count: 33 each at 30 s for 3 gateways, at least 5) and a wait that covers BPB's schedule
        assertEquals(33, BpbPlan.nat64Count(30, 3)); assertEquals(333, BpbPlan.nat64Count(0, 3)); assertEquals(13, BpbPlan.nat64Count(10, 3)); assertEquals(5, BpbPlan.nat64Count(10, 20))
        assertTrue(BpbPlan.nat64WaitMs(30, 3) >= BpbWarp.startMs(99, BpbWarp.RETRIES_POOR - 1) + BpbWarp.PROBE_TIMEOUT_MS)
        assertEquals(listOf("de" to "a", "fi" to "x", "de" to "b", "fi" to "y", "de" to "c"), BpbPlan.interleave(listOf("de" to listOf("a", "b", "c"), "fi" to listOf("x", "y"))))
        // own port ranges: the NAT64 scan runs beside the plain one
        for (b in BpbScan.NAT64_BASES) for (p in BpbScan.PLAIN_BASES) assertTrue("$b vs $p", b + 1000 <= p || p + 1000 <= b)
        assertEquals("wifi-x-nat64-de", BpbScan.nat64NetKey("wifi-x", "de"))
    }

    private fun tmp() = java.nio.file.Files.createTempDirectory("bpb64").toFile()

    @Test fun runtime() {
        val regCalls = AtomicInteger()
        val reg = FakeHttp { _, _, _ -> regCalls.incrementAndGet(); 200 to regJson }
        val net = FakeHttp { _, _, _ -> 204 to "" }
        val configs = ArrayList<String>()
        // endpoint i (interleaved de, fi, de, fi, …): de answers fast on odd de slots, fi never answers
        val fx = BpbTest.FakeXray { i -> if (i % 2 == 1) -1 else if (i % 4 == 0) 20 else 0 }
        val old = BpbScan.start
        try {
            BpbScan.start = { argv, _ -> configs.add(File(argv[3]).readText()); fx.start(argv) }
            val dir = tmp(); val xray = File(dir, "libxray.so").apply { writeText("") }.path
            val regUrl = "http://127.0.0.1:${reg.port}/reg"; val netUrl = "http://127.0.0.1:${net.port}/generate_204"
            val gws = listOf("de" to de, "fi" to fi)
            // no IPv6 → nothing scanned (NAT64 needs IPv6)
            val n = BpbScan.runNat64(dir, xray, "wifi-a", gws, 4, false, false, regUrl, netUrl)
            assertEquals(0, fx.starts.get()); assertTrue(n.byCc.isEmpty()); assertTrue(n.lines.joinToString().contains("no IPv6"))
            val o = BpbScan.runNat64(dir, xray, "wifi-a", gws, 4, false, true, regUrl, netUrl)
            assertEquals("one xray for all gateways", 1, fx.starts.get()); assertEquals(1, regCalls.get())
            val cfg = configs.last()
            val eps = Regex("\"endpoint\":\"([^\"]+)\"").findAll(cfg).map { it.groupValues[1] }.toList()
            assertEquals(8, eps.size)
            assertTrue("interleaved de/fi $eps", eps.filterIndexed { i, _ -> i % 2 == 0 }.all { it.startsWith("[2a01:4f8:c2c:123f:64:") } && eps.filterIndexed { i, _ -> i % 2 == 1 }.all { it.startsWith("[2a01:4f9:c010:3f02:64:") })
            assertTrue("own port range", BpbScan.NAT64_BASES.any { cfg.contains("\"port\":$it,") })
            val d = o.forCc("de")!!; assertNull("fi answered nothing", o.forCc("fi"))
            assertEquals(2, d.ranked.size); assertTrue(d.ranked.all { it.endpoint.startsWith("[2a01:4f8:") })
            assertEquals("wifi-a-nat64-de", d.netKey); assertNotNull(d.account)
            // cache per gateway: de cached, fi not → only fi is scanned again
            val c = BpbScan.runNat64(dir, xray, "wifi-a", gws, 4, false, true, regUrl, netUrl)
            assertTrue(c.forCc("de")!!.fromCache); assertEquals(2, fx.starts.get())
            val only = Regex("\"endpoint\":\"([^\"]+)\"").findAll(configs.last()).map { it.groupValues[1] }.toList()
            assertTrue("only the uncached gateway $only", only.size == 4 && only.all { it.startsWith("[2a01:4f9:") })
            // forget one gateway → it scans again; the other stays cached
            assertTrue(BpbScan.forget(dir, "wifi-a-nat64-de"))
            assertNull(BpbScan.cached(dir, "wifi-a-nat64-de"))
            // fresh (after a failed race) → every gateway
            BpbScan.runNat64(dir, xray, "wifi-a", gws, 4, true, true, regUrl, netUrl)
            assertEquals(3, fx.starts.get()); assertEquals(8, Regex("\"endpoint\":").findAll(configs.last()).count())
            // engine config on a NAT64 endpoint: IPv6 literal endpoints, the same noise
            val ec = BpbWarp.engineConfig(d.endpoints, d.account!!, 10830)
            assertTrue(ec.contains("\"endpoint\":\"" + d.endpoints[0] + "\"") && ec.contains("\"dialerProxy\":\"udp-noise\""))
            System.getenv("RAH_BPB_CFGOUT")?.takeIf { it.isNotEmpty() }?.let { out ->
                File(out).mkdirs(); File(out, "nat64-scan.json").writeText(cfg); File(out, "nat64-engine.json").writeText(ec)
            }
        } finally { BpbScan.start = old; reg.stop(); net.stop() }
    }

    @Test fun wiring() {
        val e = src("Engines.kt")
        assertTrue("candidate knows its NAT64 gateway", e.contains("val bpbNat64Cc: String? = if (spec.kind == Spec.Kind.Aether) BpbPlan.nat64Cc(name, spec.args) else null"))
        assertTrue("prepareBpb takes the gateway's NAT64 result", e.contains("val f: java.util.concurrent.Future<*>? = if (cc != null) bpbNat64 else bpb") &&
            e.contains("val o = if (cc != null) (r as? BpbScan.Nat64Outcome)?.forCc(cc) else r as? BpbScan.Outcome") &&
            e.contains("if (f == null || !(bpbEligible || cc != null) || onBpb || peerDropped) return"))
        assertTrue("NAT64 wait", e.contains("if (cc != null) BpbPlan.nat64WaitMs(scanTotalSec, bpbNat64Gateways) else BpbPlan.waitMs(scanTotalSec)"))
        assertTrue("race starts the NAT64 BPB scan", e.contains("startBpbNat64(ctx, everyone, totalSec, log, cancelled)\n") &&
            e.contains("BpbScan.runNat64(dir, xray, key, gws, per, fresh, v6, cancelled = cancelled)") && e.contains("val per = BpbPlan.nat64Count(totalSec, gws.size)"))
        assertTrue("only the gateways of this race's methods", e.contains("val ccs = everyone.mapNotNull { it.bpbNat64Cc }.distinct()") && e.contains("Methods.NAT64_PREFIXES.filter { it.first in ccs }"))
        assertTrue("scans reset per race", e.contains("bpb = null; bpbNat64 = null; ws = null; scanTotalSec = totalSec"))
        assertTrue("IPv6 of this race", e.contains("val fresh = freshScan; val v6 = lastV6"))
        // the NAT64 scan only starts after IPv6 detection (lastV6 is set before startScans)
        assertTrue(Regex("lastV6 = v6[\\s\\S]*startScans\\(ctx, all, budget.level.totalSec, log, cancelled\\)").containsMatchIn(e))
    }
}
