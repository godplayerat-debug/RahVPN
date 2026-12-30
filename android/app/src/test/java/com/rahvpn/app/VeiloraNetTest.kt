package com.rahvpn.app

import java.net.InetSocketAddress
import java.net.Proxy
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** VeiloraNet pure parts: stored-link validation, header lookup, proxy, known-servers codec. */
class VeiloraNetTest {
    private class MemStore : KeyValueStore {
        val m = HashMap<String, String>()
        override fun put(key: String, value: String) { m[key] = value }
        override fun get(key: String): String? = m[key]
        override fun remove(key: String) { m.remove(key) }
    }

    @Test fun portMatchesPlan() {
        assertEquals(10893, VeiloraNet.PORT)
        assertEquals(Plan.VEILORA_PORT, VeiloraNet.PORT)
        assertEquals(VeiloraPlan.PORT, VeiloraNet.PORT)
    }

    @Test fun storedLinkMustBeSubscriptionLink() {
        val store = MemStore()
        assertNull(VeiloraNet.loadLink(store))
        store.put("veilora.link", "https://sub.veilora.net/personal-id-42")
        assertEquals("https://sub.veilora.net/personal-id-42", VeiloraNet.loadLink(store))
        // a corrupted / foreign value in the store never becomes a fetch target
        store.put("veilora.link", "https://evil.example/steal")
        assertNull(VeiloraNet.loadLink(store))
        store.put("veilora.link", "https://my.veilora.net/dashboard")
        assertNull(VeiloraNet.loadLink(store))
    }

    @Test fun headerLookupIgnoresCase() {
        val h = mapOf("Subscription-Userinfo" to listOf("upload=1; download=2; total=10"),
            "Content-Type" to listOf("text/plain"))
        assertEquals("upload=1; download=2; total=10", VeiloraNet.header(h, "subscription-userinfo"))
        assertEquals("upload=1; download=2; total=10", VeiloraNet.header(h, "SUBSCRIPTION-USERINFO"))
        assertNull(VeiloraNet.header(h, "x-missing"))
        assertNull(VeiloraNet.header(null, "subscription-userinfo"))
        assertNull(VeiloraNet.header(mapOf("subscription-userinfo" to listOf("  ")), "subscription-userinfo"))
    }

    @Test fun proxyForConnectedSocks() {
        val p = VeiloraNet.proxyFor(10813)
        assertEquals(Proxy.Type.SOCKS, p.type())
        assertEquals(InetSocketAddress("127.0.0.1", 10813), p.address())
        assertEquals(Proxy.NO_PROXY, VeiloraNet.proxyFor(0))
        assertEquals(Proxy.NO_PROXY, VeiloraNet.proxyFor(-1))
        assertEquals(Proxy.NO_PROXY, VeiloraNet.proxyFor(70000))
    }

    @Test fun knownServersCodecRoundtrip() {
        val body = listOf(
            "vless://11111111-2222-3333-4444-555555555555@de1.example.net:443?security=reality&type=xhttp&pbk=PUBKEY#Frankfurt",
            "vless://11111111-2222-3333-4444-555555555555@cdn.example.net:443?security=tls&type=ws&path=%2Fws#Frankfurt%20CDN"
        ).joinToString("\n")
        val servers = VeiloraPlan.parseServers(body)
        assertEquals(2, servers.size)
        val back = VeiloraNet.decodeKnown(VeiloraNet.encodeKnown(servers))
        assertEquals(2, back.size)
        assertEquals("Frankfurt", back[0].first); assertEquals("DE", back[0].second.first)
        assertFalse(back[0].second.second)
        assertEquals("Frankfurt CDN", back[1].first); assertTrue(back[1].second.second)
        // the codec carries names/flags only — no UUID, host or link can leak into prefs
        val encoded = VeiloraNet.encodeKnown(servers)
        assertFalse(encoded.contains("11111111"))
        assertFalse(encoded.contains("example.net"))
        assertFalse(encoded.contains("vless://"))
        assertTrue(VeiloraNet.decodeKnown(null).isEmpty())
        assertTrue(VeiloraNet.decodeKnown("garbage\n\t\t").isEmpty())
    }

    @Test fun readyMessageCountsServers() {
        assertTrue(VeiloraNet.readyMessage(5).contains("5 سرور"))
        assertTrue(VeiloraNet.readyMessage(5).contains("اتصال"))
    }
}
