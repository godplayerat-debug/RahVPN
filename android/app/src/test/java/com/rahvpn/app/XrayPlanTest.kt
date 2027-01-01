package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** XrayPlan (XrayEngine.kt): the config every ported xray mode runs on Android. */
class XrayPlanTest {
    private val ob = """{"protocol":"vless","tag":"out","settings":{}}"""

    @Test fun directConfigHasSocksUdpInboundAndTheOutbound() {
        val c = XrayPlan.config(ob, 10885)!!
        assertTrue(c.contains("\"listen\":\"127.0.0.1\",\"port\":10885,\"protocol\":\"socks\""))
        assertTrue(c.contains("\"udp\":true"))
        assertTrue(c.contains("\"outbounds\":[$ob]"))
        assertFalse(c.contains("\"tag\": \"uplink\"") or contains("\"tag\":\"uplink\""))
        assertTrue(c.contains("\"queryStrategy\":\"UseIPv4\""))
        assertTrue(c.contains("\"bufferSize\":512"))   // speed S1: ARM64 default is 4 KB
        assertTrue(c.contains("\"connIdle\":600"))
    }

    @Test fun uplinkDialsTheOutboundThroughLocalSocks() {
        val c = XrayPlan.config(ob, 10885, 10886)!!
        assertTrue(c.contains("{\"proxySettings\":{\"tag\":\"uplink\",\"transportLayer\":true},\"protocol\":\"vless\""))
        assertTrue(c.contains("\"tag\":\"uplink\",\"settings\":{\"servers\":[{\"address\":\"127.0.0.1\",\"port\":10886}]}"))
    }

    @Test fun badInputIsRefused() {
        assertNull(XrayPlan.config(null, 10885))
        assertNull(XrayPlan.config("not json", 10885))
        assertNull(XrayPlan.config(ob, 0))
        assertNull(XrayPlan.config(ob, 70000))
        assertNull(XrayPlan.config(ob, 10885, 10885))
    }

    @Test fun argvRunsLibxrayWithTheConfig() {
        assertEquals(listOf("/data/app/lib/libxray.so", "run", "-c", "/files/xray/x.json"), XrayPlan.argv("/data/app/lib", "/files/xray/x.json"))
    }

    @Test fun geoRulesAreDetected() {
        assertTrue(XrayPlan.usesGeo("""{"routing":{"rules":[{"ip":["geoip:ir"]}]}}"""))
        assertTrue(XrayPlan.usesGeo("""{"domain":["geosite:category-ir"]}"""))
        assertFalse(XrayPlan.usesGeo(XrayPlan.config(ob, 10885)!!))
    }

    @Test fun traceJudge() {
        assertEquals(XrayPlan.Probe.Wait, XrayPlan.judge(null))
        assertEquals(XrayPlan.Probe.Iran, XrayPlan.judge(Trace("1.1.1.1", "ir", "IKA", "off")))
        assertEquals(XrayPlan.Probe.Done, XrayPlan.judge(Trace("1.1.1.1", "DE", "FRA", "off")))
        // explicit free.list=iran only: Iran exit is the chosen exit
        assertEquals(XrayPlan.Probe.Done, XrayPlan.judge(Trace("1.1.1.1", "IR", "IKA", "off"), allowIran = true))
    }
}
