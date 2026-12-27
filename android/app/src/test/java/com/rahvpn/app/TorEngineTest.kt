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
