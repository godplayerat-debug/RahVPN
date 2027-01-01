package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Base64

class VpnGatePlanTest {
    @Test fun parseAndEqualSampling() {
        val ovpn = "client\ndev tun\nproto udp\nremote 203.0.113.5 1194\n<ca>\n-----BEGIN CERTIFICATE-----\nMIIB\n-----END CERTIFICATE-----\n</ca>\n"
        val b64 = Base64.getEncoder().encodeToString(ovpn.toByteArray())
        val csv = "#HostName,IP,Score,Ping,Speed,CountryLong,CountryShort,NumVpnSessions,Uptime,TotalUsers,TotalTraffic,LogType,Operator,Message,OpenVPN_ConfigData_Base64\n" +
            "jp1,203.0.113.5,100,20,50000000,Japan,JP,10,1000,5,100,2weeks,op,,$b64\n" +
            "jp2,203.0.113.6,90,30,90000000,Japan,JP,3,1000,5,100,2weeks,op,,$b64\n" +
            "de1,203.0.113.7,80,40,70000000,Germany,DE,20,1000,5,100,2weeks,op,,$b64\n" +
            "ir1,203.0.113.8,80,5,99000000,Iran,IR,1,1000,5,100,2weeks,op,,$b64\nbad,row\n"
        val relays = VpnGatePlan.parse(csv)
        assertEquals(3, relays.size)
        val picks = VpnGatePlan.picks(relays, "", "", "speed", 3)
        assertEquals(3, picks.size); assertTrue(picks[0].country != picks[1].country)
        assertEquals("jp1", VpnGatePlan.picks(relays, "JP", "udp", "ping")[0].host)
        assertTrue(VpnGatePlan.WARNING.contains("داوطلبانه"))
    }
    @Test fun torExit() {
        assertEquals("DE", TorPlan.normalizeExit("de")); assertEquals("", TorPlan.normalizeExit("IR"))
        assertEquals("SETCONF ExitNodes={nl}\r\n", TorPlan.setExitLine("NL"))
        assertTrue(TorPlan.torrc(emptyList(), "d", null, "/lyre", exitCountry = "DE").contains("ExitNodes {de}"))
    }
}
