package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** TorEnginePlan (TorEngine.kt): argv/torrc wiring, bootstrap gate, trace judge, geoip extraction rule. */
class TorEngineTest {
    private val lib = "/data/app/com.rahvpn.app/lib/arm64"

    @Test fun portAndLibNames() {
        assertEquals(10880, TorPlan.PORT)
        assertEquals("libtor.so", TorEnginePlan.LIB_TOR)
        assertEquals("liblyrebird.so", TorEnginePlan.LIB_LYREBIRD)
        assertEquals("$lib/liblyrebird.so", TorEnginePlan.lyrebirdPath(lib))
    }

    @Test fun argvRunsLibtorWithTorrc() {
        assertEquals(listOf("$lib/libtor.so", "-f", "/files/tor/torrc"),
            TorEnginePlan.argv(lib, "/files/tor/torrc"))
    }

    @Test fun bridgesNullWhenManualEmpty() {
        assertNull(TorEnginePlan.bridges("manual", "  \n# x\n"))
        assertNull(TorEnginePlan.bridges("webtunnel", "obfs4 1.2.3.4:443 A cert=c"))
        assertEquals(2, TorEnginePlan.bridges("snowflake", "")!!.size)
        assertEquals(1, TorEnginePlan.bridges("manual", "obfs4 1.2.3.4:443 A cert=c")!!.size)
    }

    @Test fun torrcUsesLyrebirdFromLibDirAndPort10880() {
        val rc = TorEnginePlan.torrc(TorPlan.bridges("snowflake", ""), "/files/tor/data", "/files/tor/geo", lib)
        assertTrue(rc.contains("SocksPort 127.0.0.1:10880\n"))
        assertTrue(rc.contains("ClientTransportPlugin snowflake exec $lib/liblyrebird.so\n"))
        assertFalse(rc.contains("exec $lib/libtor.so"))
        assertTrue(rc.contains("GeoIPFile \"/files/tor/geo/geoip\"\n"))
        assertTrue(rc.contains("ExcludeExitNodes {ir}\n"))
        // No geo dir (assets absent) -> no GeoIP lines, tor still starts.
        assertFalse(TorEnginePlan.torrc(TorPlan.bridges("snowflake", ""), "/d", null, lib).contains("GeoIPFile"))
    }

    @Test fun bootstrapGateIs100() {
        assertFalse(TorEnginePlan.bootstrapReady(-1))
        assertFalse(TorEnginePlan.bootstrapReady(0))
        assertFalse(TorEnginePlan.bootstrapReady(99))
        assertTrue(TorEnginePlan.bootstrapReady(100))
    }

    @Test fun scanTakesHighestPctAndPtFailure() {
        val s = TorEnginePlan.scan(listOf(
            "Bootstrapped 0% (starting): Starting",
            "Bootstrapped 45% (requesting_descriptors): x",
            "Bootstrapped 10% (conn_pt): y"))
        assertEquals(45, s.pct)
        assertFalse(s.ptFailed)
        val dead = TorEnginePlan.scan(listOf(
            "Bootstrapped 0% (starting): Starting",
            "[warn] Managed proxy at '$lib/liblyrebird.so' failed at launch."))
        assertEquals(0, dead.pct)
        assertTrue(dead.ptFailed)
        assertEquals(-1, TorEnginePlan.scan(emptyList()).pct)
        assertFalse(TorEnginePlan.scan(listOf("hello")).ptFailed)
    }

    @Test fun traceJudge() {
        assertEquals(TorEnginePlan.Probe.Wait, TorEnginePlan.judge(null))
        assertEquals(TorEnginePlan.Probe.Iran, TorEnginePlan.judge(Trace("1.1.1.1", "ir", "IKA", "off")))
        assertEquals(TorEnginePlan.Probe.Iran, TorEnginePlan.judge(Trace("1.1.1.1", "IR", "IKA", "off")))
        assertEquals(TorEnginePlan.Probe.Done, TorEnginePlan.judge(Trace("1.1.1.1", "DE", "FRA", "off")))
    }

    @Test fun torrcStabilityLines() {
        val rc = TorEnginePlan.torrc(TorPlan.bridges("snowflake", ""), "/files/tor/data", "/files/tor/geo", lib)
        assertTrue(rc.contains("AvoidDiskWrites 0\nUseEntryGuards 1\nKeepalivePeriod 30\nMaxCircuitDirtiness 300\n" +
            "NewCircuitPeriod 30\nFetchDirInfoEarly 1\nUseMicrodescriptors 1\nSocksTimeout 90\nClientOnly 1\n"))
        assertFalse(rc.contains("AvoidDiskWrites 1"))
    }

    @Test fun stabilityLogicDelegatesToTorPlan() {
        assertTrue(TorEnginePlan.stallDue(40.0, 40.0, 10, 40.0))
        assertFalse(TorEnginePlan.stallDue(39.0, 39.0, 10, 39.0))
        assertFalse(TorEnginePlan.stallDue(100.0, 100.0, 10, 150.0))   // within 25 s of the deadline
        val auto = TorPlan.bridges("auto", "")
        assertEquals(listOf("snowflake", "obfs4", "meek_lite"),
            TorEnginePlan.attemptBridges(auto, 0).map { it.split(' ')[0] })
        assertEquals(listOf(auto[8], auto[0], auto[2]), TorEnginePlan.attemptBridges(auto, 3))
        assertEquals(TorPlan.TraceAction.Newnym, TorEnginePlan.traceFailAction(2))
        assertEquals(TorPlan.TraceAction.Rotate, TorEnginePlan.traceFailAction(4))
        assertEquals(listOf("state"), TorEnginePlan.guardStateFiles)
    }

    @Test fun stabilityWiring() {
        fun src(name: String): String =
            (java.io.File("src/main/java/com/rahvpn/app/$name").takeIf { it.exists() }
                ?: java.io.File("app/src/main/java/com/rahvpn/app/$name")).readText()
        val eng = src("TorEngine.kt"); val svc = src("RahVpnService.kt"); val cand = src("Engines.kt")
        // stall/trace rotation under the same deadline, guard state deleted, consensus kept
        assertTrue(eng.contains("TorEnginePlan.attemptBridges(bridges, attempt)"))
        assertTrue(eng.contains("if (TorEnginePlan.stallDue(attemptSec(), attemptSec() - lastProgressAt, maxOf(0, scan.pct),"))
        assertTrue(eng.contains("overallSec(), deadlineSec.toDouble())) { rotate = true; break }"))
        assertFalse(eng.contains("false && TorEnginePlan.stallDue"))
        assertTrue(eng.contains("TorEnginePlan.traceFailAction(++traceFails)"))
        assertTrue(eng.contains("TorPlan.rotateLog(last, attempt)"))
        assertTrue(eng.contains("for (f in TorEnginePlan.guardStateFiles) try { File(dataDir, f).delete() }"))
        assertTrue(eng.contains("while (overallSec() < deadlineSec)"))
        // NEWNYM + CLEARDNSCACHE on the control port; soft E301 before reconnect
        assertTrue(eng.split("cmd(TorPlan.NEWNYM_LINE)").size >= 3) // signalNewnym + signalLive
        assertTrue(eng.contains("fun softRecover(): Boolean"))
        assertTrue(eng.contains("State.log(TorPlan.SOFT_LOG)"))
        assertTrue(eng.contains("TorEnginePlan.signalNewnym(port + 1, cookiePath())"))
        assertTrue(cand.contains("fun softTorRecover(): Boolean = tor?.softRecover()"))
        assertTrue(svc.contains("if (w.spec.kind == Spec.Kind.Tor) w.softTorRecover()"))
        // Tor forces MapDNS + SplitProxy; post-TUN window 55 s
        assertTrue(svc.contains("applySplit(b, split, irDirect, winner.spec.kind == Spec.Kind.Tor)"))
        assertTrue(svc.contains("Split.domainProxyNeeded(false, 0, 0, irDirect, tor)"))
        assertTrue(svc.contains("Split.domainProxyNeeded(true, allowed, s.domains.size, irDirect, tor)"))
        assertTrue(svc.contains("else if (w.outline || w.spec.kind == Spec.Kind.Tor) 55_000"))
    }

    @Test fun geoipAssetsAndExtractRule() {
        assertEquals("tor/geoip", TorEnginePlan.GEOIP_ASSET)
        assertEquals("tor/geoip6", TorEnginePlan.GEOIP6_ASSET)
        assertEquals(9955331L, TorEnginePlan.GEOIP_SIZE)
        assertEquals(16784893L, TorEnginePlan.GEOIP6_SIZE)
        assertFalse(TorEnginePlan.needsExtract(TorEnginePlan.GEOIP_SIZE, TorEnginePlan.GEOIP_SIZE))
        assertTrue(TorEnginePlan.needsExtract(-1L, TorEnginePlan.GEOIP_SIZE))       // missing
        assertTrue(TorEnginePlan.needsExtract(123L, TorEnginePlan.GEOIP_SIZE))      // partial/stale
    }
}
