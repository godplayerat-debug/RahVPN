package com.rahvpn.app

import java.net.InetSocketAddress
import java.net.Proxy
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** GhostNet pure parts: bodies, error mapping, tokens, tunnel → xray, X25519 (Windows GhostPlan). */
class GhostNetTest {
    private class MemStore : KeyValueStore {
        val m = HashMap<String, String>()
        val corrupt = HashSet<String>() // debug 5b: exists but unreadable (SecureStore decrypt failure)
        override fun put(key: String, value: String) { m[key] = value }
        override fun get(key: String): String? = if (key in corrupt) null else m[key]
        override fun remove(key: String) { m.remove(key); corrupt.remove(key) }
        override fun isCorrupt(key: String): Boolean = key in corrupt
    }

    private fun hex(b: ByteArray) = b.joinToString("") { "%02x".format(it) }
    private fun unhex(s: String) = ByteArray(s.length / 2) { s.substring(it * 2, it * 2 + 2).toInt(16).toByte() }

    @Test fun idsAndApi() {
        assertEquals(10885, GhostNet.PORT)
        assertEquals("https://api.ghostunnel.com", GhostNet.API)
        assertEquals("https://api.ghostunnel.com/v1/auth", GhostNet.apiUrl("/v1/auth"))
        assertEquals("https://api.ghostunnel.com/v1/auth", GhostNet.apiUrl("v1/auth"))
        assertEquals("E187", GhostNet.LOGIN_NEEDED); assertEquals("E188", GhostNet.QUOTA)
        assertEquals("E194", GhostNet.TWO_FACTOR)
    }

    @Test fun proxyForUplink() {
        val p = GhostNet.proxyFor(10808)
        assertEquals(Proxy.Type.SOCKS, p.type())
        assertEquals(InetSocketAddress("127.0.0.1", 10808), p.address())
        assertEquals(Proxy.NO_PROXY, GhostNet.proxyFor(0))       // direct / reality-direct
        assertEquals(Proxy.NO_PROXY, GhostNet.proxyFor(-1))
        assertEquals(Proxy.NO_PROXY, GhostNet.proxyFor(70000))
    }

    @Test fun probeAddressStaysUnresolved() {
        // remote DNS through the SOCKS uplink (Windows ATYP=domain): a locally resolved
        // (possibly filtered) address must not make a healthy uplink look not-ready
        // localhost resolves locally, so a resolving constructor would NOT stay unresolved:
        // this kills the ghost-probe-resolves-locally mutant (an .invalid host stays
        // unresolved either way and cannot tell the two apart)
        val a = GhostNet.probeAddress("localhost", 443)
        assertTrue(a.isUnresolved)
        assertEquals("localhost", a.hostString); assertEquals(443, a.port)
    }

    @Test fun effectiveUplinkUsesConnectedSocks() {
        assertEquals(10887, GhostNet.effectiveUplink(10887, 10808))  // واسط صریح اول
        assertEquals(10808, GhostNet.effectiveUplink(0, 10808))      // متصل NAT64: API از SOCKS همان اتصال
        assertEquals(0, GhostNet.effectiveUplink(0, null))
        assertEquals(0, GhostNet.effectiveUplink(0, 70000))
        assertEquals(10808, GhostNet.effectiveUplink(-1, 10808))
    }

    @Test fun exceptionTextFullMessage() {
        assertEquals("IllegalArgumentException: bad host",
            GhostNet.exceptionText(IllegalArgumentException("bad host")))
        assertEquals("IllegalStateException", GhostNet.exceptionText(IllegalStateException()))
        assertEquals("IllegalStateException", GhostNet.exceptionText(IllegalStateException("  ")))
        assertTrue(GhostNet.exceptionText(RuntimeException("x".repeat(300))).length < 230)
    }

    @Test fun authBody() {
        assertEquals("""{"email":"user@example.com","password":"s3cret"}""",
            GhostNet.authBody("  User@Example.COM ", "s3cret", null))
        assertEquals("""{"email":"user@example.com","password":"s3cret"}""",
            GhostNet.authBody("user@example.com", "s3cret", "  "))            // blank OTP omitted
        assertEquals("""{"email":"user@example.com","password":"s3cret","otp_code":"123456"}""",
            GhostNet.authBody("user@example.com", "s3cret", " 123456 "))
        // password is JSON-escaped, never mangled
        assertTrue(GhostNet.authBody("a@b.c", "p\"a\\ss", null).contains("p\\\"a\\\\ss"))
    }

    @Test fun otherBodies() {
        assertEquals("""{"name":"RahVPN","platform":"android","app_version":"0.13.0"}""",
            GhostNet.deviceBody("0.13.0"))
        assertEquals("""{"token":"refresh-1"}""", GhostNet.refreshBody("refresh-1"))
        assertEquals("""{"server_id":7,"transport":"reality","name":"RahVPN"}""",
            GhostNet.tunnelBody(7, "reality", null))                          // no key for REALITY
        assertEquals("""{"server_id":7,"transport":"wireguard","name":"RahVPN","public_key":"PUB="}""",
            GhostNet.tunnelBody(7, "wireguard", "PUB="))
        assertEquals("""{"server_id":7,"transport":"wireguard","name":"RahVPN"}""",
            GhostNet.tunnelBody(7, "wireguard", ""))
    }

    @Test fun statusErrorMapping() {
        assertEquals(GhostNet.LOGIN_NEEDED, GhostNet.statusError(400, "invalid_credentials"))
        assertEquals(GhostNet.LOGIN_NEEDED, GhostNet.statusError(401, "invalid_token"))
        assertEquals(GhostNet.LOGIN_NEEDED, GhostNet.statusError(401, "refresh_token_reused"))
        assertEquals(GhostNet.LOGIN_NEEDED, GhostNet.statusError(400, "device_required"))
        assertEquals(GhostNet.TWO_FACTOR, GhostNet.statusError(400, "two_factor_required"))
        assertEquals(GhostNet.TWO_FACTOR, GhostNet.statusError(400, "two_factor_invalid"))
        assertEquals(GhostNet.QUOTA, GhostNet.statusError(403, "data_limit"))
        assertEquals(GhostNet.DEVICE_LIMIT, GhostNet.statusError(403, "device_limit"))
        assertEquals(GhostNet.PREMIUM, GhostNet.statusError(403, "premium_location"))
        assertEquals(GhostNet.NO_SERVER, GhostNet.statusError(503, "no_server_available"))
        assertEquals(GhostNet.NO_SERVER, GhostNet.statusError(502, "connect_failed"))
        assertEquals(GhostNet.NO_SERVER, GhostNet.statusError(400, "unsupported_transport"))
        // unknown code: fall back to the HTTP status
        assertEquals(GhostNet.LOGIN_NEEDED, GhostNet.statusError(401, "whatever"))
        assertEquals(GhostNet.LOGIN_NEEDED, GhostNet.statusError(403, null))
        assertEquals(GhostNet.QUOTA, GhostNet.statusError(429, null))
        assertEquals(GhostNet.API_DOWN, GhostNet.statusError(500, null))
        assertEquals(GhostNet.API_DOWN, GhostNet.statusError(0, null))
    }

    @Test fun apiCodeAndMessage() {
        assertEquals("data_limit", GhostNet.apiCode("""{"code":"data_limit"}"""))
        assertEquals("data_limit", GhostNet.apiCode("""{"error":{"code":"data_limit"}}"""))
        assertEquals("data_limit", GhostNet.apiCode("""{"data":{"code":"data_limit"}}"""))
        assertNull(GhostNet.apiCode("{}")); assertNull(GhostNet.apiCode(null)); assertNull(GhostNet.apiCode("{"))
        assertEquals("slow down", GhostNet.apiMessage("""{"message":"  slow down  "}"""))
        assertNull(GhostNet.apiMessage("""{"message":"   "}""")); assertNull(GhostNet.apiMessage("{}"))
        assertEquals(120, GhostNet.apiMessage("{\"message\":\"" + "x".repeat(200) + "\"}")!!.length)
    }

    @Test fun signInErrorText() {
        val bad = GhostNet.signInError(400, """{"code":"invalid_credentials","message":"nope"}""")
        assertTrue(bad, bad.contains(GhostNet.text(GhostNet.LOGIN_NEEDED)))
        assertTrue(bad, bad.contains("(nope)"))
        assertTrue(bad, bad.contains(GhostNet.GOOGLE_HINT))       // Google-created accounts may have no password
        val two = GhostNet.signInError(400, """{"code":"two_factor_required"}""")
        assertEquals(GhostNet.text(GhostNet.TWO_FACTOR), two)
        assertFalse(two.contains(GhostNet.GOOGLE_HINT))
    }

    @Test fun parseTokensShapes() {
        val t = GhostNet.parseTokens("""{"access_token":" a1 ","refresh_token":"r1","device":{"uuid":"dev-1"}}""")!!
        assertEquals("a1", t.access); assertEquals("r1", t.refresh); assertEquals("dev-1", t.device)
        val nested = GhostNet.parseTokens("""{"data":{"access_token":"a2","refresh_token":"r2","device":{"uuid":"dev-2"}}}""")!!
        assertEquals("a2", nested.access); assertEquals("r2", nested.refresh); assertEquals("dev-2", nested.device)
        // refresh response without a new refresh token keeps the old one
        assertEquals("old", GhostNet.parseTokens("""{"access_token":"a3"}""", "old")!!.refresh)
        assertNull(GhostNet.parseTokens("""{"refresh_token":"r"}"""))
        assertNull(GhostNet.parseTokens("""{"access_token":"  "}"""))
        assertNull(GhostNet.parseTokens(null)); assertNull(GhostNet.parseTokens("{"))
    }

    @Test fun deviceUuidShapes() {
        assertEquals("u1", GhostNet.deviceUuid("""{"uuid":"u1"}"""))
        assertEquals("u2", GhostNet.deviceUuid("""{"data":{"uuid":"u2"}}"""))
        assertEquals("u3", GhostNet.deviceUuid("""{"device":{"uuid":"u3"}}"""))
        assertNull(GhostNet.deviceUuid("{}")); assertNull(GhostNet.deviceUuid(null))
    }

    @Test fun tokenStoreRoundtrip() {
        val store = MemStore()
        assertNull(GhostNet.loadTokens(store))
        GhostNet.saveTokens(store, GhostNet.Tokens("acc", "ref", "dev"))
        val back = GhostNet.loadTokens(store)!!
        assertEquals("acc", back.access); assertEquals("ref", back.refresh); assertEquals("dev", back.device)
        // the stored blob holds tokens only — no password field ever
        assertFalse(store.m.values.single().contains("password"))
        store.put("ghost.tokens", "garbage{{{")
        assertNull(GhostNet.loadTokens(store))
        assertTrue(GhostNet.lastStoreError != null)               // debug 5b: corrupt != absent, surfaced
        assertNull(GhostNet.parseStore("""{"refresh":"r"}"""))    // no access token = signed out
    }

    @Test fun corruptTokenStoreNotOverwritten() {
        val store = MemStore()
        store.put("ghost.tokens", "garbage{{{")
        assertFalse(GhostNet.saveTokens(store, GhostNet.Tokens("acc", "ref", "dev")))
        assertEquals("garbage{{{", store.m["ghost.tokens"])       // untouched
        assertTrue(GhostNet.lastStoreError != null)
        // unreadable (decrypt-failed) value: get() reads null like absent, isCorrupt says otherwise
        val store2 = MemStore(); store2.m["ghost.tokens"] = "enc:broken"; store2.corrupt.add("ghost.tokens")
        assertNull(GhostNet.loadTokens(store2)); assertTrue(GhostNet.lastStoreError != null)
        assertFalse(GhostNet.saveTokens(store2, GhostNet.Tokens("acc", "ref", "dev")))
        assertEquals("enc:broken", store2.m["ghost.tokens"])
        // absent store: no error, save works
        val store3 = MemStore()
        assertNull(GhostNet.loadTokens(store3)); assertNull(GhostNet.lastStoreError)
        assertTrue(GhostNet.saveTokens(store3, GhostNet.Tokens("acc", "ref", "dev")))
        assertNull(GhostNet.lastStoreError)
    }

    @Test fun jwtExpiryAndAccessDue() {
        // payload {"exp":2000000000} base64url, unsigned test JWT
        val jwt = "eyJhbGciOiJIUzI1NiJ9.eyJleHAiOjIwMDAwMDAwMDB9.signature"
        assertEquals(2_000_000_000L, GhostNet.jwtExp(jwt))
        assertFalse(GhostNet.accessDue(jwt, 2_000_000_000 - 121))
        assertTrue(GhostNet.accessDue(jwt, 2_000_000_000 - 120))   // refresh 2 minutes before expiry
        assertTrue(GhostNet.accessDue(jwt, 2_000_000_000))
        assertNull(GhostNet.jwtExp(null)); assertNull(GhostNet.jwtExp("not-a-jwt"))
        assertNull(GhostNet.jwtExp("a.!!!.c"))
        assertTrue(GhostNet.accessDue(null, 0))                    // unknown expiry = due
        assertTrue(GhostNet.accessDue("opaque-token", 0))
    }

    private val realityJson = """{"uuid":"t1","transport":"reality","config":{"address":"203.0.113.7","port":443,
        "id":"11111111-2222-3333-4444-555555555555","flow":"xtls-rprx-vision",
        "reality":{"serverName":"www.example.com","fingerprint":"chrome","publicKey":"PUBKEY","shortId":"ab12"}}}"""

    @Test fun realityOutbound() {
        val o = GhostNet.realityOutbound(realityJson)!!
        assertTrue(o, o.contains(""""protocol":"vless""""))
        assertTrue(o, o.contains(""""address":"203.0.113.7","port":443"""))
        assertTrue(o, o.contains(""""id":"11111111-2222-3333-4444-555555555555""""))
        assertTrue(o, o.contains(""""flow":"xtls-rprx-vision""""))
        assertTrue(o, o.contains(""""security":"reality""""))
        assertTrue(o, o.contains(""""serverName":"www.example.com""""))
        assertTrue(o, o.contains(""""publicKey":"PUBKEY""""))
        assertTrue(o, o.contains(""""shortId":"ab12""""))
        // defaults: port 443, vision flow, chrome fingerprint, empty shortId
        val d = GhostNet.realityOutbound(
            """{"config":{"address":"h.example","id":"x","reality":{"serverName":"s","publicKey":"k"}}}""")!!
        assertTrue(d, d.contains(""""port":443""")); assertTrue(d, d.contains("xtls-rprx-vision"))
        assertTrue(d, d.contains(""""fingerprint":"chrome"""")); assertTrue(d, d.contains(""""shortId":"""""))
        // incomplete responses are refused, never half-built
        assertNull(GhostNet.realityOutbound("""{"config":{"id":"x","reality":{}}}"""))
        assertNull(GhostNet.realityOutbound("""{"config":{"address":"h","reality":{}}}"""))
        assertNull(GhostNet.realityOutbound("""{"config":{"address":"h","id":"x"}}"""))
        assertNull(GhostNet.realityOutbound(null)); assertNull(GhostNet.realityOutbound("{}"))
    }

    private val wgJson = """{"uuid":"t2","transport":"wireguard","config":{
        "interface":{"address":"10.7.0.2/32"},
        "peer":{"endpoint":"198.51.100.9:51820","public_key":"PEERPUB="}}}"""

    @Test fun wireGuardOutbound() {
        val o = GhostNet.wireGuardOutbound(wgJson, "PRIVKEY=")!!
        assertTrue(o, o.contains(""""protocol":"wireguard""""))
        assertTrue(o, o.contains(""""secretKey":"PRIVKEY=""""))
        assertTrue(o, o.contains(""""address":["10.7.0.2/32"]"""))
        assertTrue(o, o.contains(""""publicKey":"PEERPUB=""""))
        assertTrue(o, o.contains(""""endpoint":"198.51.100.9:51820""""))
        assertTrue(o, o.contains(""""keepAlive":8""")); assertTrue(o, o.contains(""""mtu":1280"""))
        assertNull(GhostNet.wireGuardOutbound(wgJson, null))       // no on-device key, no outbound
        assertNull(GhostNet.wireGuardOutbound(wgJson, ""))
        assertNull(GhostNet.wireGuardOutbound("""{"config":{"interface":{"address":"10.0.0.2/32"},"peer":{"public_key":"k"}}}""", "p"))
        assertNull(GhostNet.wireGuardOutbound(
            """{"config":{"interface":{"address":"10.0.0.2/32"},"peer":{"endpoint":"hostonly","public_key":"k"}}}""", "p"))
        assertNull(GhostNet.wireGuardOutbound(null, "p"))
    }

    @Test fun peerExclude() {
        assertEquals("203.0.113.7/32", GhostNet.peerExclude(realityJson))
        assertEquals("198.51.100.9/32", GhostNet.peerExclude(wgJson))
        assertNull(GhostNet.peerExclude("""{"config":{"address":"sg1.example.com"}}"""))   // domain: nothing to exclude
        assertNull(GhostNet.peerExclude("""{"config":{"address":"127.0.0.1"}}"""))         // loopback never excluded
        assertNull(GhostNet.peerExclude("""{"config":{"address":"0.0.0.0"}}"""))
        assertNull(GhostNet.peerExclude("""{"config":{"address":"999.1.1.1"}}"""))
        assertNull(GhostNet.peerExclude("""{"config":{"address":"010.1.1.1"}}"""))
        assertNull(GhostNet.peerExclude("""{"config":{"peer":{"endpoint":"[2001:db8::1]:51820"}}}"""))
        assertNull(GhostNet.peerExclude(null)); assertNull(GhostNet.peerExclude("{}"))
    }

    @Test fun xrayConfigShapes() {
        val outbound = GhostNet.realityOutbound(realityJson)!!
        val via = GhostNet.xrayConfig(outbound, uplinkPort = 10808)!!
        assertTrue(via, via.contains(""""port": 10885"""))                                   // Ghost SOCKS port
        assertTrue(via, via.contains(""""proxySettings":{"tag":"uplink","transportLayer":true}"""))
        assertTrue(via, via.contains(""""protocol": "socks", "tag": "uplink""""))
        assertTrue(via, via.contains(""""port": 10808"""))
        val direct = GhostNet.xrayConfig(outbound, uplinkPort = 0)!!                        // reality-direct
        assertFalse(direct, direct.contains("\"tag\": \"uplink\"") or contains("\"tag\":\"uplink\""))
        assertTrue(direct, direct.contains(""""udp": true"""))
        assertNull(GhostNet.xrayConfig(null, 10808)); assertNull(GhostNet.xrayConfig("", 10808))
        assertNull(GhostNet.xrayConfig(outbound, 10885))                                    // uplink == listen port
        assertNull(GhostNet.xrayConfig(outbound, 0, port = 0))
    }

    @Test fun countriesCacheRoundtrip() {
        val cs = listOf("DE" to "Berlin", "SG" to "Singapore", "AU" to "")
        assertEquals(cs, GhostNet.decodeCountries(GhostNet.encodeCountries(cs)))
        assertTrue(GhostNet.decodeCountries(null).isEmpty())
        assertTrue(GhostNet.decodeCountries("").isEmpty())
        assertTrue(GhostNet.decodeCountries("garbage\nXX\nTOOLONG\tCity").isEmpty())
        assertEquals(listOf("DE" to "Berlin"), GhostNet.decodeCountries("DE\tBerlin\njunk"))
        assertTrue(GhostNet.decodeCountries("12\tCity\nXX\tCity").isEmpty())
        assertEquals(listOf("DE" to "Berlin"), GhostNet.decodeCountries("de\tBerlin\nDE\tMunich"))
    }

    @Test fun x25519Rfc7748Vector() {
        // RFC 7748 Alice: private key → public key over the base point
        val alicePriv = unhex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a")
        val base = ByteArray(32).also { it[0] = 9 }
        assertEquals("8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a",
            hex(GhostNet.x25519(alicePriv, base)))
        // clamping is applied inside, like WireGuard: unclamped scalar gives the same public key
        val raw = alicePriv.copyOf(); raw[0] = (raw[0].toInt() or 7).toByte(); raw[31] = (raw[31].toInt() and 63).toByte()
        assertEquals(hex(GhostNet.x25519(alicePriv, base)), hex(GhostNet.x25519(raw, base)))
    }

    @Test fun newKeyPairIsValidWireGuard() {
        val (priv, pub) = GhostNet.newKeyPair()
        assertEquals(44, priv.length); assertEquals(44, pub.length)
        assertTrue(GhostNet.validKey(priv)); assertTrue(GhostNet.validKey(pub))
        assertNotEquals(priv, pub)
        // the public key really is X25519(private, base point)
        val base = ByteArray(32).also { it[0] = 9 }
        assertEquals(pub, GhostNet.b64(GhostNet.x25519(GhostNet.b64Decode(priv), base)))
        val (priv2, _) = GhostNet.newKeyPair()
        assertNotEquals(priv, priv2)
        assertFalse(GhostNet.validKey(null)); assertFalse(GhostNet.validKey("short"))
        assertFalse(GhostNet.validKey("!".repeat(44)))
    }

    @Test fun base64Roundtrip() {
        assertEquals("", GhostNet.b64(ByteArray(0)))
        assertEquals("Zg==", GhostNet.b64("f".toByteArray()))
        assertEquals("Zm8=", GhostNet.b64("fo".toByteArray()))
        assertEquals("Zm9v", GhostNet.b64("foo".toByteArray()))
        assertEquals("Zm9vYg==", GhostNet.b64("foob".toByteArray()))
        val all = ByteArray(256) { it.toByte() }
        assertTrue(all.contentEquals(GhostNet.b64Decode(GhostNet.b64(all))))
        assertEquals("hello", String(GhostNet.b64UrlDecode("aGVsbG8"), Charsets.UTF_8))
    }
    @Test fun quotaOffConnectPathWiring() {
        val src = (java.io.File("src/main/java/com/rahvpn/app/GhostNet.kt").takeIf { it.exists() }
            ?: java.io.File("app/src/main/java/com/rahvpn/app/GhostNet.kt")).readText()
        assertTrue(src.contains("name = \"ghost-quota\""))
    }
}
