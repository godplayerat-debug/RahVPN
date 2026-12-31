package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** «Tor» اندروید: همان موردهای TorPlan.cs ویندوز (tools/fenixtortest) با مسیر lyrebird اندرویدی. */
class TorPlanTest {
    private val ly = "/data/app/com.rahvpn.app/lib/arm64/liblyrebird.so"

    @Test fun portsAndKeys() {
        assertEquals(10880, TorPlan.PORT)
        assertEquals(10881, TorPlan.CONTROL_PORT)
        assertTrue(TorPlan.CONTROL_PORT != TorPlan.PORT)
        assertEquals("tor.transport", TorPlan.TRANSPORT_KEY)
        assertEquals("tor.bridges", TorPlan.BRIDGES_KEY)
    }

    @Test fun transportsOrderAndDefault() {
        assertEquals(listOf("snowflake", "obfs4", "meek", "auto", "webtunnel", "manual"),
            TorPlan.TRANSPORTS.map { it.id })
        assertEquals("snowflake", Methods.find(TorPlan.TRANSPORTS, null).id)
        assertEquals("manual", Methods.find(TorPlan.TRANSPORTS, "manual").id)
        assertTrue(TorPlan.TRANSPORTS.all { it.title.isNotEmpty() && it.desc.isNotEmpty() })
    }

    @Test fun builtInBridges() {
        val sf = TorPlan.bridges("snowflake", "")
        assertEquals(2, sf.size)
        assertEquals(2, sf.map { it.split(' ')[1] }.distinct().size)
        assertTrue(sf.all { it.startsWith("snowflake 192.0.2.") && it.contains("url=https://1098762253.rsc.cdn77.org/") })
        val ob = TorPlan.bridges("obfs4", "")
        assertEquals(7, ob.size)
        assertTrue(ob.all { it.startsWith("obfs4 ") && it.contains(" cert=") })
        assertTrue(TorPlan.bridges("meek", "").single()
            .startsWith("meek_lite 192.0.2.20:80 url=https://1603026938.rsc.cdn77.org"))
        // هر پل داخلی از فیلتر پل دستی هم سالم رد می‌شود
        assertEquals(10, TorPlan.parseBridges((sf + ob + TorPlan.bridges("meek", "")).joinToString("\n")).size)
    }

    @Test fun unknownTransportFallsBackToSnowflake() {
        val sf = TorPlan.bridges("snowflake", "")
        assertEquals(sf, TorPlan.bridges("xx", ""))
        assertEquals(sf, TorPlan.bridges(null, null))
        assertEquals(sf, TorPlan.bridges("", "obfs4 1.2.3.4:443 A cert=c"))
    }

    @Test fun parseManualBridges() {
        val man = TorPlan.parseBridges("# c\r\nBridge obfs4 1.2.3.4:443 ABCDEF cert=x iat-mode=0\n\n" +
            "meek 192.0.2.20:80 url=https://a front=b\n5.6.7.8:9001 FP\nbogus line\n" +
            "obfs4 1.2.3.4:443 ABCDEF cert=x iat-mode=0\nobfs4 999.1.1.1:443 X\n" +
            "webtunnel [2001:db8::1]:443 FP url=https://x\nobfs4 1.2.3.4:0 X")
        assertEquals(4, man.size)
        assertEquals("obfs4 1.2.3.4:443 ABCDEF cert=x iat-mode=0", man[0])
        assertTrue(man[1].startsWith("meek_lite 192.0.2.20:80"))
        assertEquals("5.6.7.8:9001 FP", man[2])
        assertTrue(man[3].startsWith("webtunnel [2001:db8::1]:443"))
    }

    @Test fun parseRejectsBadLines() {
        assertEquals(emptyList<String>(), TorPlan.parseBridges(null))
        assertEquals(emptyList<String>(), TorPlan.parseBridges("  \n# x\n"))
        // پورت بیرون بازه، میزبان غیر IP، حمل‌کنندهٔ ناشناخته و پل بدون نشانی
        assertEquals(emptyList<String>(), TorPlan.parseBridges(
            "obfs4 1.2.3.4:65536 X\nobfs4 example.com:443 X\nunknown 1.2.3.4:443 X\nobfs4\n1.2.3.4\n:443"))
        assertEquals(1, TorPlan.parseBridges("bridge obfs4 1.2.3.4:65535 X").size)   // Bridge کوچک و بزرگ یکی است
        assertEquals(1, TorPlan.parseBridges("[2001:db8::1]:9001 FP").size)          // پل vanilla روی IPv6
    }

    @Test fun autoAndWebtunnelAndManual() {
        val auto = TorPlan.bridges("auto", "")
        assertEquals(10, auto.size)
        assertEquals(TorPlan.bridges("snowflake", "") + TorPlan.bridges("obfs4", "") + TorPlan.bridges("meek", ""), auto)
        assertEquals(1, TorPlan.bridges("webtunnel",
            "webtunnel [2001:db8::1]:443 FP url=https://x\nobfs4 1.2.3.4:443 A cert=c").size)
        assertEquals(0, TorPlan.bridges("manual", "  \n# x\n").size)
        assertEquals(1, TorPlan.bridges("manual", "obfs4 1.2.3.4:443 A cert=c").size)
    }

    @Test fun torrcSnowflake() {
        val rc = TorPlan.torrc(TorPlan.bridges("snowflake", ""), "/data/data/com.rahvpn.app/files/tor", "/data/data/com.rahvpn.app/files/tor/geo", ly)
        assertTrue(rc.contains("SocksPort 127.0.0.1:10880\n"))
        assertTrue(rc.contains("ControlPort 127.0.0.1:10881\nCookieAuthentication 1\n"))
        assertTrue(rc.contains("DataDirectory \"/data/data/com.rahvpn.app/files/tor\"\n"))
        assertTrue(rc.contains("GeoIPFile \"/data/data/com.rahvpn.app/files/tor/geo/geoip\"\n"))
        assertTrue(rc.contains("GeoIPv6File \"/data/data/com.rahvpn.app/files/tor/geo/geoip6\"\n"))
        // Tor stability: consensus cache kept, guards pinned, keepalive/circuit/DNS tuning (Windows parity)
        assertTrue(rc.contains("AvoidDiskWrites 0\nUseEntryGuards 1\nKeepalivePeriod 30\nMaxCircuitDirtiness 300\n" +
            "NewCircuitPeriod 30\nFetchDirInfoEarly 1\nUseMicrodescriptors 1\nSocksTimeout 90\nClientOnly 1\nLog notice stdout\n"))
        assertFalse(rc.contains("AvoidDiskWrites 1"))
        assertTrue(rc.contains("ExcludeExitNodes {ir}\nStrictNodes 0\n"))
        assertTrue(rc.contains("UseBridges 1\n"))
        assertEquals(2, rc.split('\n').count { it.startsWith("Bridge snowflake ") })
        assertTrue(rc.contains("ClientTransportPlugin snowflake exec $ly\n"))
        assertFalse(rc.contains("ClientTransportPlugin obfs4"))
        assertEquals(1, rc.split('\n').count { it.startsWith("ClientTransportPlugin ") })
    }

    @Test fun torrcPluginLines() {
        // obfs4 و meek_lite در یک سطر، snowflake جدا؛ مسیر lyrebird بی‌گیومه و عیناً همان پارامتر
        val rc = TorPlan.torrc(TorPlan.bridges("obfs4", "") + TorPlan.bridges("meek", ""), "d", null, ly, port = 1234)
        assertTrue(rc.contains("ClientTransportPlugin obfs4,meek_lite exec $ly\n"))
        assertFalse(rc.contains("snowflake"))
        assertTrue(rc.contains("SocksPort 127.0.0.1:1234\n"))
        assertFalse(rc.contains("GeoIPFile"))
        val both = TorPlan.torrc(TorPlan.bridges("obfs4", "") + TorPlan.bridges("snowflake", ""), "d", null, ly)
        assertTrue(both.contains("ClientTransportPlugin obfs4 exec $ly\n"))
        assertTrue(both.contains("ClientTransportPlugin snowflake exec $ly\n"))
        for (l in both.split('\n').filter { it.startsWith("ClientTransportPlugin ") }) {
            val w = l.split(' ')
            assertEquals(4, w.size); assertEquals("exec", w[2]); assertEquals(ly, w[3])
            assertFalse(w[3].contains('"'))
        }
    }

    @Test fun torrcWithoutBridgesAndVanilla() {
        val rc = TorPlan.torrc(emptyList(), "d", null, ly)
        assertFalse(rc.contains("UseBridges"))
        assertFalse(rc.contains("ClientTransportPlugin"))
        assertFalse(rc.contains("Bridge "))
        // پل vanilla حمل‌کننده ندارد: UseBridges هست ولی سطر پلاگین نیست
        val vanilla = TorPlan.torrc(listOf("5.6.7.8:9001 FP"), "d", null, ly)
        assertTrue(vanilla.contains("UseBridges 1\nBridge 5.6.7.8:9001 FP\n"))
        assertFalse(vanilla.contains("ClientTransportPlugin"))
    }

    @Test fun torrcQuotingAndCustomControl() {
        val rc = TorPlan.torrc(emptyList(), "/data/user/0/com.rahvpn.app/files/my tor", "/geo dir/", ly, control = 9999)
        assertTrue(rc.contains("DataDirectory \"/data/user/0/com.rahvpn.app/files/my tor\"\n"))
        assertTrue(rc.contains("GeoIPFile \"/geo dir/geoip\"\n"))
        assertTrue(rc.contains("ControlPort 127.0.0.1:9999\n"))
    }

    @Test fun ptFailedLines() {
        assertTrue(TorPlan.ptFailed("Dec 25 [warn] Managed proxy at '$ly' failed at launch."))
        assertTrue(TorPlan.ptFailed("[warn] Managed proxy at '\"/x/liblyrebird.so\"' failed at launch."))
        assertTrue(TorPlan.ptFailed("[warn] Managed proxy at 'x' failed the configuration protocol and will be destroyed."))
        // لاگ خود پل خرابی اجرا نیست
        assertFalse(TorPlan.ptFailed("[notice] Managed proxy \"lyrebird\": snowflake: failed to connect to broker"))
        assertFalse(TorPlan.ptFailed("Bootstrapped 0% (starting): Starting"))
        assertFalse(TorPlan.ptFailed(null))
    }

    @Test fun bootstrapParse() {
        assertEquals(45, TorPlan.bootstrap("Dec 24 [notice] Bootstrapped 45% (requesting_descriptors): x"))
        assertEquals(100, TorPlan.bootstrap("Bootstrapped 100% (done): Done"))
        assertEquals(0, TorPlan.bootstrap("Bootstrapped 0% (starting): Starting"))
        assertEquals(-1, TorPlan.bootstrap("hello"))
        assertEquals(-1, TorPlan.bootstrap(null))
        assertEquals(-1, TorPlan.bootstrap("Bootstrapped x%"))
        assertEquals(-1, TorPlan.bootstrap("Bootstrapped 101%"))
        assertEquals(-1, TorPlan.bootstrap("Bootstrapped 45 (x)"))
    }

    @Test fun cookieAndAuthLine() {
        assertEquals("/data/tor/control_auth_cookie", TorPlan.cookieFile("/data/tor"))
        assertEquals("/data/tor/control_auth_cookie", TorPlan.cookieFile("/data/tor/"))
        assertEquals("control_auth_cookie", TorPlan.cookieFile(null))
        val ck = ByteArray(32) { (it * 7).toByte() }
        assertEquals("AUTHENTICATE 00070E151C232A31383F464D545B626970777E858C939AA1A8AFB6BDC4CBD2D9\r\n",
            TorPlan.authLine(ck))
        assertNull(TorPlan.authLine(ByteArray(31)))
        assertNull(TorPlan.authLine(ByteArray(33)))
        assertNull(TorPlan.authLine(null))
    }

    @Test fun replyOk() {
        assertTrue(TorPlan.replyOk("250 OK\r"))
        assertTrue(TorPlan.replyOk("250 OK"))
        assertFalse(TorPlan.replyOk("515 Authentication failed"))
        assertFalse(TorPlan.replyOk("250-OK"))
        assertFalse(TorPlan.replyOk(null))
    }

    @Test fun stallDueBoundaries() {
        // no progress 40 s
        assertFalse(TorPlan.stallDue(39.0, 39.0, 10, 39.0))
        assertTrue(TorPlan.stallDue(40.0, 40.0, 10, 40.0))
        assertTrue(TorPlan.stallDue(100.0, 40.0, 80, 100.0))
        // still under 50% after 90 s in the attempt
        assertFalse(TorPlan.stallDue(89.0, 5.0, 49, 89.0))
        assertTrue(TorPlan.stallDue(90.0, 5.0, 49, 90.0))
        assertFalse(TorPlan.stallDue(90.0, 5.0, 50, 90.0))
        assertFalse(TorPlan.stallDue(120.0, 5.0, 99, 120.0))
        // never at 100%, never within 25 s of the 175 s deadline
        assertFalse(TorPlan.stallDue(100.0, 100.0, 100, 100.0))
        assertTrue(TorPlan.stallDue(100.0, 100.0, 10, 149.0))
        assertFalse(TorPlan.stallDue(100.0, 100.0, 10, 150.0))
        assertFalse(TorPlan.stallDue(100.0, 100.0, 10, 174.0))
        assertEquals(175, TorPlan.DEADLINE_SEC)
        assertEquals(40, TorPlan.STALL_NO_PROGRESS_SEC)
        assertEquals(90, TorPlan.STALL_SLOW_SEC)
        assertEquals(50, TorPlan.STALL_SLOW_PCT)
        assertEquals(25, TorPlan.STALL_DEADLINE_GUARD_SEC)
    }

    @Test fun attemptBridgesInterleavedRotatingWindow() {
        val auto = TorPlan.bridges("auto", "")
        fun tr(l: List<String>) = l.map { it.split(' ')[0] }
        assertEquals(3, TorPlan.ATTEMPT_BRIDGE_COUNT)
        assertEquals(listOf("snowflake", "obfs4", "meek_lite"), tr(TorPlan.attemptBridges(auto, 0)))
        assertEquals(auto[0], TorPlan.attemptBridges(auto, 0)[0])
        assertEquals(auto[2], TorPlan.attemptBridges(auto, 0)[1])
        assertEquals(listOf("snowflake", "obfs4", "obfs4"), tr(TorPlan.attemptBridges(auto, 1)))
        assertEquals(auto[1], TorPlan.attemptBridges(auto, 1)[0])
        // window wraps at the end of the interleaved list
        assertEquals(listOf(auto[8], auto[0], auto[2]), TorPlan.attemptBridges(auto, 3))
        val ob = TorPlan.bridges("obfs4", "")
        assertEquals(ob.subList(3, 6), TorPlan.attemptBridges(ob, 1))
        // fewer bridges than the window: all of them, every attempt; empty stays empty
        val sf = TorPlan.bridges("snowflake", "")
        assertEquals(sf, TorPlan.attemptBridges(sf, 5))
        assertEquals(emptyList<String>(), TorPlan.attemptBridges(emptyList(), 0))
        assertEquals(emptyList<String>(), TorPlan.attemptBridges(null, 0))
    }

    @Test fun traceFailActionThresholds() {
        assertEquals(TorPlan.TraceAction.None, TorPlan.traceFailAction(0))
        assertEquals(TorPlan.TraceAction.None, TorPlan.traceFailAction(1))
        assertEquals(TorPlan.TraceAction.Newnym, TorPlan.traceFailAction(2))
        assertEquals(TorPlan.TraceAction.None, TorPlan.traceFailAction(3))
        assertEquals(TorPlan.TraceAction.Rotate, TorPlan.traceFailAction(4))
        assertEquals(TorPlan.TraceAction.Rotate, TorPlan.traceFailAction(9))
    }

    @Test fun guardStateAndSignalLinesAndLogs() {
        // only the guard state is deleted between attempts; the consensus cache stays
        assertEquals(listOf("state"), TorPlan.GUARD_STATE_FILES)
        assertEquals("SIGNAL NEWNYM\r\n", TorPlan.NEWNYM_LINE)
        assertEquals("SIGNAL CLEARDNSCACHE\r\n", TorPlan.CLEAR_DNS_LINE)
        assertTrue(TorPlan.rotateLog(45, 0).contains("پل‌ها گیر کردند (بوت 45٪)"))
        assertTrue(TorPlan.rotateLog(45, 0).contains("دستهٔ پل بعدی"))
        assertTrue(TorPlan.SOFT_LOG.contains("NEWNYM"))
        assertTrue(TorPlan.SOFT_LOG.contains("پیش از راه‌اندازی دوباره"))
    }

    @Test fun userStreamSucceeded() {
        assertTrue(TorPlan.userStreamSucceeded(
            "650 STREAM 41 SUCCEEDED 12 104.16.123.96:443 SOURCE_ADDR=127.0.0.1:50123 PURPOSE=USER"))
        assertTrue(TorPlan.userStreamSucceeded("650 STREAM 7 SUCCEEDED 3 www.cloudflare.com:443"))
        assertFalse(TorPlan.userStreamSucceeded("650 STREAM 9 SUCCEEDED 3 1.2.3.4:9001 PURPOSE=DIR_FETCH"))
        assertFalse(TorPlan.userStreamSucceeded("650 STREAM 9 SUCCEEDED 3 1.2.3.4:9001 PURPOSE=DIR_UPLOAD"))
        assertFalse(TorPlan.userStreamSucceeded("650 STREAM 41 NEW 0 104.16.123.96:443 PURPOSE=USER"))
        assertFalse(TorPlan.userStreamSucceeded("650 STREAM 41 CLOSED 12 104.16.123.96:443 REASON=DONE"))
        assertFalse(TorPlan.userStreamSucceeded("650 CIRC 5 BUILT"))
        assertFalse(TorPlan.userStreamSucceeded("250 OK"))
        assertFalse(TorPlan.userStreamSucceeded(null))
    }
}
