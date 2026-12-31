package com.rahvpn.app

import java.net.InetSocketAddress
import java.net.Proxy
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** WindsNet pure/disk parts: session store guard (debug 5b), proxy choice, error-code parity. */
class WindsNetTest {
    private class MemStore : KeyValueStore {
        val m = HashMap<String, String>()
        val corrupt = HashSet<String>()
        override fun put(key: String, value: String) { m[key] = value }
        override fun get(key: String): String? = if (key in corrupt) null else m[key]
        override fun remove(key: String) { m.remove(key); corrupt.remove(key) }
        override fun isCorrupt(key: String): Boolean = key in corrupt
    }

    private fun sess() = WindsPlan.Session("tok-abc", "dra_user", 42, false, 1, 10, "lh", 7)

    @Test fun errorCodesMatchErr() {
        assertEquals(Err.WindsLogin, WindsPlan.LOGIN)
        assertEquals(Err.WindsCaptcha, WindsPlan.CAPTCHA)
        assertEquals(Err.WindsQuota, WindsPlan.QUOTA)
        assertEquals(Err.WindsNoServer, WindsPlan.NO_SERVER)
        assertEquals(Err.WindsApiDown, WindsPlan.API_DOWN)
        assertEquals(Err.WindsConfig, WindsPlan.CONFIG)
        assertEquals("E215", WindsPlan.LOGIN); assertEquals("E220", WindsPlan.CONFIG)
        assertTrue(WindsNet.MAX_SERVER_GROUPS in 1..200)
    }

    @Test fun proxyForUplink() {
        val p = WindsNet.proxyFor(10808)
        assertEquals(Proxy.Type.SOCKS, p.type())
        assertEquals(InetSocketAddress("127.0.0.1", 10808), p.address())
        assertEquals(Proxy.NO_PROXY, WindsNet.proxyFor(0))
        assertEquals(Proxy.NO_PROXY, WindsNet.proxyFor(70000))
    }

    @Test fun sessionStoreRoundtripAndCorruptGuard() {
        val store = MemStore()
        assertNull(WindsNet.loadSession(store))
        assertNull(WindsNet.lastStoreError)
        assertTrue(WindsNet.saveSession(store, sess()))
        val back = WindsNet.loadSession(store)!!
        assertEquals("tok-abc", back.token); assertEquals("dra_user", back.username)
        // stored value holds the session token only — no password field ever
        assertTrue(store.m.values.none { it.contains("password") })
        // debug 5b: corrupt store reads as corrupt, not signed-out, and is never overwritten
        val bad = MemStore()
        bad.m["windscribe.session"] = "enc:unreadable"; bad.corrupt.add("windscribe.session")
        assertNull(WindsNet.loadSession(bad))
        assertNotNull(WindsNet.lastStoreError)
        assertFalse(WindsNet.saveSession(bad, sess()))
        assertEquals("enc:unreadable", bad.m["windscribe.session"])
        // garbage (decryptable but unparseable) is corrupt too
        val junk = MemStore(); junk.m["windscribe.session"] = "not json"
        assertNull(WindsNet.loadSession(junk))
        assertNotNull(WindsNet.lastStoreError)
        assertFalse(WindsNet.saveSession(junk, sess()))
    }

    @Test fun ovpnStoreReplaceKeepsOldOnEmptyOrCorrupt() {
        val store = MemStore()
        val src = WgConfigPlan.Source.Windscribe
        fun ovpn(host: String) = WgConfigPlan.Import(
            "client\ndev tun\nproto udp\nremote $host 443\nauth-user-pass\n<ca>\nx\n</ca>\n",
            "Windscribe CA Toronto", "CA", 1000, 0)
        assertEquals(1, WgStore.saveOvpnImports(store, src, listOf(ovpn("ca-tor-001.example.net"))))
        assertEquals(1, WgStore.ovpnImports(store, src).size)
        // a fetch batch with nothing usable keeps the working fallback, never erases it
        assertEquals(-1, WgStore.saveOvpnImports(store, src,
            listOf(WgConfigPlan.Import("[Interface]\nPrivateKey = x", "wg", "CA", 1000, 0))))
        assertEquals(1, WgStore.ovpnImports(store, src).size)
        // replace semantics: the new batch supersedes, duplicates by server collapse
        assertEquals(1, WgStore.saveOvpnImports(store, src,
            listOf(ovpn("ca-van-001.example.net"), ovpn("ca-van-001.example.net"))))
        assertTrue(WgStore.ovpnImports(store, src)[0].text.contains("ca-van-001"))
        // corrupt store is left untouched (debug 5b)
        val bad = MemStore()
        bad.m["wg.windscribe.ovpn"] = "enc:unreadable"; bad.corrupt.add("wg.windscribe.ovpn")
        assertEquals(-2, WgStore.saveOvpnImports(bad, src, listOf(ovpn("ca-tor-001.example.net"))))
        assertEquals("enc:unreadable", bad.m["wg.windscribe.ovpn"])
    }
}
