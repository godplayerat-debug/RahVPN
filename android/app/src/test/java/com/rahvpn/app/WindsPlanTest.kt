package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Windscribe in-app account pure logic (WindsPlan.kt): forms, session, captcha/2FA outcomes,
 * allowed-server filtering, PortMap, WgConfigs/init, config building, OpenVPN store shapes.
 * All keys/tokens below are format-valid fakes, never real.
 */
class WindsPlanTest {
    private val priv = "A".repeat(43) + "="
    private val pub = "B".repeat(43) + "="
    private val pub2 = "C".repeat(43) + "="
    private val psk = "D".repeat(43) + "="

    private val loginJson = """{"data":{"session_auth_hash":"tok-abc","username":"dra_user","user_id":42,
        "is_premium":0,"traffic_used":1073741824,"traffic_max":10737418240,"loc_hash":"lh","loc_rev":7}}"""

    private val locationsJson = """{"data":[
      {"id":1,"name":"Canada","country_code":"CA","premium_only":0,"groups":[
        {"id":11,"city":"Toronto","nick":"The 6","premium_only":0,"wg_pubkey":"$pub","nodes":[
          {"hostname":"ca-tor-001.example.net","ip":"192.0.2.1","ip2":"192.0.2.2","weight":50,"health":90},
          {"hostname":"ca-tor-002.example.net","ip":"192.0.2.3","weight":10,"health":0},
          {"hostname":"ca-tor-003.example.net","ip":"192.0.2.4","weight":20,"health":80}]}]},
      {"id":2,"name":"Germany","country_code":"DE","premium_only":0,"groups":[
        {"id":21,"city":"Frankfurt","premium_only":0,"wg_pubkey":"$pub2","nodes":[
          {"hostname":"de-fra-001.example.net","ip":"192.0.2.10","weight":30,"health":70}]}]},
      {"id":3,"name":"United States","country_code":"US","premium_only":1,"groups":[
        {"id":31,"city":"Chicago","premium_only":0,"wg_pubkey":"$pub","nodes":[
          {"hostname":"us-chi-001.example.net","ip":"192.0.2.20","weight":5,"health":99}]}]},
      {"id":4,"name":"United Kingdom","country_code":"GB","premium_only":0,"groups":[
        {"id":41,"city":"London","premium_only":1,"wg_pubkey":"$pub","nodes":[
          {"hostname":"gb-lon-001.example.net","ip":"192.0.2.30","weight":5,"health":99}]}]},
      {"id":5,"name":"Iran","country_code":"IR","premium_only":0,"groups":[
        {"id":51,"city":"Tehran","premium_only":0,"wg_pubkey":"$pub","nodes":[
          {"hostname":"ir-teh-001.example.net","ip":"192.0.2.40","weight":1,"health":99}]}]}
    ]}"""

    @Test fun apiAndForms() {
        assertEquals("https://api.windscribe.com", WindsPlan.API)
        assertEquals("https://api.windscribe.com/AuthToken/login", WindsPlan.apiUrl("AuthToken/login"))
        assertEquals("https://api.windscribe.com/Session", WindsPlan.apiUrl("/Session"))
        assertEquals("platform=android&app_version=" + WindsPlan.APP_VERSION, WindsPlan.commonQuery())
        // username trimmed, case kept; password form-encoded exactly; blank optionals omitted
        val f = WindsPlan.loginForm("  Dra_User ", "p@ss word&=", " ", null, null)
        assertTrue(f.startsWith("username=Dra_User&password=p%40ss+word%26%3D"))
        assertFalse(f.contains("2fa_code")); assertFalse(f.contains("captcha"))
        assertTrue(f.contains("platform=android&app_version="))
        val f2 = WindsPlan.loginForm("u", "p", " 123456 ", " ab3 ", " cid ")
        assertTrue(f2.contains("2fa_code=123456"))
        assertTrue(f2.contains("captcha_solution=ab3"))
        assertTrue(f2.contains("captcha_id=cid"))
        // secure form: token + 64-hex signature, never the password
        val sf = WindsPlan.wgInitForm("tok-abc", pub)
        assertTrue(sf.contains("wg_pubkey=" + "B".repeat(43) + "%3D"))
        assertTrue(sf.contains("secure_token=tok-abc"))
        assertTrue(Regex("secure_token_sig=[0-9a-f]{64}").containsMatchIn(sf))
        assertFalse(sf.contains("password"))
        val sc = WindsPlan.serverConfigForm("tok-abc", "ca-tor-001.example.net", 443)
        assertTrue(sc.contains("protocol=openvpn&hostname=ca-tor-001.example.net&port=443"))
        assertTrue(sc.contains("secure_token_sig="))
    }

    @Test fun secureTokenSigShape() {
        val a = WindsPlan.secureTokenSig("tok-abc")
        assertEquals(64, a.length)
        assertTrue(a.all { it in '0'..'9' || it in 'a'..'f' })
        assertEquals(a, WindsPlan.secureTokenSig("tok-abc"))       // deterministic
        assertNotEquals(a, WindsPlan.secureTokenSig("tok-abd"))    // token-sensitive
        assertNotEquals(a, WindsPlan.secureTokenSig(""))           // constant alone is not the sig
    }

    @Test fun signInValidation() {
        assertNotNull(WindsPlan.signInError(" ", "p", null, null, false))
        assertNotNull(WindsPlan.signInError("a b", "p", null, null, false))
        assertNotNull(WindsPlan.signInError("u", "", null, null, false))
        assertNotNull(WindsPlan.signInError("u", "p", "12345", null, false))
        assertNotNull(WindsPlan.signInError("u", "p", "12345a", null, false))
        assertNotNull(WindsPlan.signInError("u", "p", null, " ", true))
        assertNull(WindsPlan.signInError("u", "p", null, null, false))
        assertNull(WindsPlan.signInError("u", "p", "123456", "ab3", true))
        assertNull(WindsPlan.signInError("u", "p", "", "", false))
    }

    @Test fun sessionParseStoreQuota() {
        val s = WindsPlan.parseSession(loginJson)!!
        assertEquals("tok-abc", s.token); assertEquals("dra_user", s.username)
        assertEquals(42L, s.userId); assertFalse(s.premium)
        assertEquals(10737418240L, s.trafficMax); assertEquals(7L, s.locRev)
        // refresh merge: omitted fields (token included) survive, given fields win
        val r = WindsPlan.parseSession(
            """{"data":{"traffic_used":2147483648,"is_premium":1}}""", s)!!
        assertEquals("tok-abc", r.token); assertEquals("dra_user", r.username)
        assertTrue(r.premium); assertEquals(2147483648L, r.trafficUsed)
        // rotated token wins
        assertEquals("tok-new", WindsPlan.parseSession(
            """{"data":{"session_auth_hash":"tok-new"}}""", s)!!.token)
        assertNull(WindsPlan.parseSession("""{"errorCode":701,"errorMessage":"bad"}"""))
        assertNull(WindsPlan.parseSession(null)); assertNull(WindsPlan.parseSession("junk"))
        // store roundtrip (no password field anywhere)
        val stored = WindsPlan.sessionStoreText(s)
        assertFalse(stored.contains("password"))
        val back = WindsPlan.parseSessionStore(stored)!!
        assertEquals(s.token, back.token); assertEquals(s.username, back.username)
        assertEquals(s.trafficMax, back.trafficMax); assertEquals(s.premium, back.premium)
        assertNull(WindsPlan.parseSessionStore("""{"username":"u"}"""))
        assertNull(WindsPlan.parseSessionStore(null))
        // quota / account lines
        assertTrue(WindsPlan.quotaText(s)!!.contains("9 از 10 گیگابایت"))
        assertTrue(WindsPlan.quotaText(s)!!.contains("رایگان"))
        assertTrue(WindsPlan.accountLine(s).contains("dra_user"))
        assertTrue(WindsPlan.accountLine(null).contains("نشده"))
        val prem = WindsPlan.Session("t", "u", 1, true, 0, -1, "", 0)
        assertTrue(WindsPlan.quotaText(prem)!!.contains("بدون سقف"))
        assertNull(WindsPlan.quotaText(WindsPlan.Session("t", "u", 1, false, 0, 0, "", 0)))
        assertNull(WindsPlan.quotaText(null))
    }

    @Test fun loginOutcomes() {
        val ok = WindsPlan.loginOutcome(200, loginJson)
        assertEquals(WindsPlan.OutcomeKind.Ok, ok.kind)
        assertEquals("tok-abc", ok.session!!.token)
        // ASCII captcha issued in the body (any spelling) + id echoed later
        val cap = WindsPlan.loginOutcome(403,
            """{"errorCode":706,"errorMessage":"captcha required","captcha":"##  ##\n ## ##","captcha_id":"c1"}""")
        assertEquals(WindsPlan.OutcomeKind.NeedCaptcha, cap.kind)
        assertTrue(cap.captcha!!.contains("##  ##")); assertTrue(cap.captcha!!.contains("\n"))
        assertEquals("c1", cap.captchaId); assertEquals(WindsPlan.CAPTCHA, cap.code)
        val cap2 = WindsPlan.loginOutcome(403,
            """{"data":{"ascii_captcha":"@@ @@\n @@@@"},"errorMessage":"slow down"}""")
        assertEquals(WindsPlan.OutcomeKind.NeedCaptcha, cap2.kind)
        assertTrue(cap2.captcha!!.contains("@@"))
        // 2FA by message, captcha wins over 2FA when both are present
        val two = WindsPlan.loginOutcome(403,
            """{"errorCode":703,"errorMessage":"2FA code required"}""")
        assertEquals(WindsPlan.OutcomeKind.NeedTwoFa, two.kind)
        val both = WindsPlan.loginOutcome(403,
            """{"errorMessage":"captcha and 2fa required","captcha":"##"}""")
        assertEquals(WindsPlan.OutcomeKind.NeedCaptcha, both.kind)
        // plain errors map to E21x and keep the (redacted) server message
        val bad = WindsPlan.loginOutcome(401,
            """{"errorCode":701,"errorMessage":"Invalid username or password"}""")
        assertEquals(WindsPlan.OutcomeKind.Error, bad.kind)
        assertEquals(WindsPlan.LOGIN, bad.code)
        assertTrue(bad.message.contains("Invalid username"))
        assertEquals(WindsPlan.QUOTA, WindsPlan.loginOutcome(429, "{}").code)
        assertEquals(WindsPlan.API_DOWN, WindsPlan.loginOutcome(500, "junk").code)
        // a 200 without a session is not a login
        assertEquals(WindsPlan.OutcomeKind.Error, WindsPlan.loginOutcome(200, "{}").kind)
    }

    @Test fun errorMappingAndRedact() {
        assertEquals(WindsPlan.LOGIN, WindsPlan.statusError(401, "{}"))
        assertEquals(WindsPlan.LOGIN, WindsPlan.statusError(403, "{}"))
        assertEquals(WindsPlan.QUOTA, WindsPlan.statusError(429, "{}"))
        assertEquals(WindsPlan.API_DOWN, WindsPlan.statusError(502, "junk"))
        assertEquals(701L, WindsPlan.errorCode("""{"errorCode":701}"""))
        assertNull(WindsPlan.errorCode("{}"))
        val m = WindsPlan.errorMessage(
            """{"errorMessage":"bad password=hunter2 token"}""")!!
        assertFalse(m.contains("hunter2"))
        val r = WindsPlan.redact(
            "username=u&password=hunter2&secure_token=tok&secure_token_sig=abc&captcha_solution=xy&2fa_code=123456")
        assertFalse(r.contains("hunter2")); assertFalse(r.contains("secure_token=tok"))
        assertFalse(r.contains("abc")); assertFalse(r.contains("123456"))
        assertTrue(r.contains("username=u"))
        val rj = WindsPlan.redact("""{"session_auth_hash":"tok-abc","password":"hunter2"}""")
        assertFalse(rj.contains("tok-abc")); assertFalse(rj.contains("hunter2"))
        assertEquals("", WindsPlan.redact(null))
    }

    @Test fun locationsAndAllowedGroups() {
        val locs = WindsPlan.parseLocations(locationsJson)
        assertEquals(5, locs.size)
        assertEquals("CA", locs[0].cc); assertEquals("Toronto", locs[0].groups[0].city)
        assertEquals(3, locs[0].groups[0].nodes.size)
        // free account: premium location (US), premium group (GB) and IR are all out
        val free = WindsPlan.allowedGroups(locs, premium = false, pick = "")
        assertEquals(listOf("CA", "DE"), free.map { it.first.cc })
        // premium account: US/GB in, IR still never an exit
        val prem = WindsPlan.allowedGroups(locs, premium = true, pick = "")
        assertEquals(listOf("CA", "DE", "GB", "US"), prem.map { it.first.cc })
        // saved country pick first (capped sync still covers it)
        val picked = WindsPlan.allowedGroups(locs, premium = false, pick = "DE")
        assertEquals("DE", picked.first().first.cc)
        assertEquals(emptyList<Any>(), WindsPlan.parseLocations("junk"))
        assertEquals(emptyList<Any>(), WindsPlan.parseLocations("""{"data":[]}"""))
        // unknown country code / groupless locations are dropped, not invented
        assertTrue(WindsPlan.parseLocations(
            """{"data":[{"name":"Nowhere","country_code":"XX","groups":[{"id":1,"city":"X"}]}]}""").isEmpty())
    }

    @Test fun endpointsBestNodeFirst() {
        val locs = WindsPlan.parseLocations(locationsJson)
        val ca = locs.first { it.cc == "CA" }.groups[0]
        // weight 10 node is health 0 (down, skipped); weight 20 beats weight 50;
        // two endpoint variants: best hostname, then its IP
        val eps = WindsPlan.endpoints(ca, null)
        assertEquals(2, eps.size)
        assertEquals("ca-tor-003.example.net", eps[0].first)
        assertEquals("192.0.2.4", eps[1].first)
        assertEquals(pub, eps[0].second)
        // Inventory/servers refresh overrides the embedded nodes
        val fresh = WindsPlan.parseServers(
            """{"data":[{"hostname":"ca-tor-009.example.net","ip":"192.0.2.9","weight":1,"health":99}]}""")
        assertEquals(1, fresh.size)
        assertEquals("ca-tor-009.example.net", WindsPlan.endpoints(ca, fresh)[0].first)
        // empty refresh falls back to embedded nodes
        assertEquals("ca-tor-003.example.net",
            WindsPlan.endpoints(ca, WindsPlan.parseServers("""{"data":[]}"""))[0].first)
        // node pubkey beats group pubkey; a bad node pubkey falls back to the group's
        val withKey = WindsPlan.parseServers(
            """{"data":[{"hostname":"h.example.net","weight":1,"health":50,"wg_pubkey":"$pub2"}]}""")
        assertEquals(pub2, WindsPlan.endpoints(ca, withKey)[0].second)
        val badKey = WindsPlan.parseServers(
            """{"data":[{"hostname":"h.example.net","weight":1,"health":50,"wg_pubkey":"junk"}]}""")
        assertEquals(pub, WindsPlan.endpoints(ca, badKey)[0].second)
        // no usable node / no key at all → no endpoints (never a guessed server)
        val dead = WindsPlan.parseServers(
            """{"data":[{"hostname":"h.example.net","weight":1,"health":0}]}""")
        assertTrue(WindsPlan.endpoints(ca, dead).isEmpty())
    }

    @Test fun portMapPick() {
        val map = WindsPlan.parsePortMap("""{"data":[
            {"protocol":"UDP","ports":[1194,443,80]},{"protocol":"TCP","ports":[443,80]},
            {"protocol":"WireGuard","ports":[51820,443]},{"protocol":"IKEv2","ports":[500,4500]}]}""")
        assertEquals(443, WindsPlan.wgPort(map))     // 443 first on a filtered network
        assertEquals(443, WindsPlan.ovpnPort(map))
        assertEquals(80, WindsPlan.pickPort(listOf(1194, 80)))
        assertEquals(53, WindsPlan.pickPort(listOf(1194, 53, 123)))
        assertEquals(51820, WindsPlan.pickPort(listOf(51820)))
        assertEquals(443, WindsPlan.pickPort(emptyList()))
        assertEquals(443, WindsPlan.wgPort(emptyMap()))
        assertTrue(WindsPlan.parsePortMap("junk").isEmpty())
        // map spelling also parses
        assertEquals(443, WindsPlan.wgPort(
            WindsPlan.parsePortMap("""{"data":{"wireguard":[1194,443]}}""")))
    }

    @Test fun wgInitParse() {
        val structured = WindsPlan.parseWgInit(
            """{"data":{"config":{"Interface":{"Address":"100.64.0.2/32, fd00::2/128","DNS":"10.255.255.1"},
               "Peer":{"PresharedKey":"$psk"}}}}""")!!
        assertEquals(listOf("100.64.0.2/32", "fd00::2/128"), structured.addresses)
        assertEquals(listOf("10.255.255.1"), structured.dns)
        assertEquals(psk, structured.presharedKey)
        val flat = WindsPlan.parseWgInit(
            """{"data":{"wg_address":"100.64.0.3","wg_dns":"10.255.255.1, 1.1.1.1"}}""")!!
        assertEquals(listOf("100.64.0.3/32"), flat.addresses)   // bare IP gains host prefix
        assertEquals(2, flat.dns.size); assertNull(flat.presharedKey)
        assertEquals("fd00::9/128", WindsPlan.normalizeAddress("fd00::9"))
        assertEquals("100.64.0.2/32", WindsPlan.normalizeAddress("100.64.0.2/32"))
        assertNull(WindsPlan.normalizeAddress("not-an-ip"))
        assertNull(WindsPlan.parseWgInit("""{"data":{}}"""))
        assertNull(WindsPlan.parseWgInit("junk"))
        assertNull(WindsPlan.parseWgInit("""{"errorCode":1,"errorMessage":"no"}"""))
    }

    @Test fun wgConfigBuild() {
        val init = WindsPlan.WgInit(listOf("100.64.0.2/32"), listOf("10.255.255.1"), null)
        val text = WindsPlan.wgConfigText(priv, init, "de-fra-001.example.net", 443, pub2, "DE", "Frankfurt")!!
        val parsed = WgConfigPlan.parse(text, WgConfigPlan.Source.Windscribe, "Windscribe DE Frankfurt", "DE")
        assertTrue(parsed.problems.toString(), parsed.ok)
        assertEquals("DE", parsed.config!!.country)
        assertEquals("de-fra-001.example.net", parsed.config!!.endpointHost)
        assertEquals(443, parsed.config!!.endpointPort)
        // IPv6 interface address → ::/0 too, or WgConfigPlan would refuse the config
        val init6 = WindsPlan.WgInit(listOf("100.64.0.2/32", "fd00::2/128"), emptyList(), psk)
        val text6 = WindsPlan.wgConfigText(priv, init6, "192.0.2.10", 443, pub2, "DE", "Frankfurt")!!
        assertTrue(text6.contains("AllowedIPs = 0.0.0.0/0, ::/0"))
        assertTrue(text6.contains("PresharedKey = $psk"))
        assertTrue(WgConfigPlan.parse(text6, WgConfigPlan.Source.Windscribe).ok)
        // junk in → null out, never a half-built config
        assertNull(WindsPlan.wgConfigText("junk", init, "h.example.net", 443, pub2, "DE", "X"))
        assertNull(WindsPlan.wgConfigText(priv, init, "h.example.net", 0, pub2, "DE", "X"))
        assertNull(WindsPlan.wgConfigText(priv, init, "bad host!", 443, pub2, "DE", "X"))
        assertNull(WindsPlan.wgConfigText(priv, WindsPlan.WgInit(emptyList(), emptyList(), null),
            "h.example.net", 443, pub2, "DE", "X"))
    }

    @Test fun buildWgImportsAllowedOnly() {
        val locs = WindsPlan.parseLocations(locationsJson)
        val init = WindsPlan.WgInit(listOf("100.64.0.2/32"), listOf("10.255.255.1"), null)
        val free = WindsPlan.buildWgImports(locs, emptyMap(), premium = false, pick = "",
            priv, init, 443, fetchedAtSec = 1000)
        // CA (2 endpoint variants) + DE (hostname + IP); US/GB premium and IR never built for free
        assertEquals(4, free.size)
        assertEquals(setOf("CA", "DE"), free.map { it.country }.toSet())
        assertTrue(free.all { it.fetchedAtSec == 1000L })
        assertTrue(free.all {
            WgConfigPlan.parse(it.text, WgConfigPlan.Source.Windscribe, it.name, it.country).ok })
        assertTrue(free.none { it.text.contains("us-chi") || it.text.contains("gb-lon") ||
            it.text.contains("ir-teh") })
        val prem = WindsPlan.buildWgImports(locs, emptyMap(), premium = true, pick = "",
            priv, init, 443, fetchedAtSec = 1000)
        assertEquals(setOf("CA", "DE", "GB", "US"), prem.map { it.country }.toSet())
        // cap honoured, picked country first under the cap
        val capped = WindsPlan.buildWgImports(locs, emptyMap(), premium = false, pick = "DE",
            priv, init, 443, fetchedAtSec = 1000, cap = 1)
        assertEquals(1, capped.size); assertEquals("DE", capped[0].country)
    }

    @Test fun openVpnShapes() {
        val creds = WindsPlan.parseCredentials(
            """{"data":{"username":"ovpn_user","password":"ovpn-pass"}}""")!!
        assertEquals("ovpn_user", creds.username)
        val back = WindsPlan.parseCredentialsStore(WindsPlan.credentialsStoreText(creds))!!
        assertEquals("ovpn-pass", back.password)
        assertNull(WindsPlan.parseCredentials("""{"data":{"username":"u"}}"""))
        assertNull(WindsPlan.parseCredentialsStore("junk"))
        val ovpn = "client\ndev tun\nproto udp\nremote ca-tor-001.example.net 443\nauth-user-pass\n<ca>\nx\n</ca>\n"
        val body = "{\"data\":{\"config\":" + WindsPlan.j(ovpn) + "}}"
        assertEquals(ovpn, WindsPlan.parseServerConfig(body))
        assertNull(WindsPlan.parseServerConfig("""{"data":{"config":"[Interface]\nPrivateKey = x"}}"""))
        assertNull(WindsPlan.parseServerConfig("junk"))
        // one OpenVPN target per allowed country, free vs premium
        val locs = WindsPlan.parseLocations(locationsJson)
        assertEquals(listOf("CA", "DE"),
            WindsPlan.ovpnTargets(locs, premium = false, pick = "").map { it.first.cc })
        assertEquals(listOf("CA", "DE", "GB", "US"),
            WindsPlan.ovpnTargets(locs, premium = true, pick = "").map { it.first.cc })
        // two groups in one country still yield one OpenVPN target for it
        val twoCa = WindsPlan.parseLocations("""{"data":[{"id":1,"name":"Canada","country_code":"CA",
            "premium_only":0,"groups":[
              {"id":11,"city":"Toronto","premium_only":0,"wg_pubkey":"$pub","nodes":[
                {"hostname":"ca-tor-001.example.net","weight":1,"health":90}]},
              {"id":12,"city":"Vancouver","premium_only":0,"wg_pubkey":"$pub","nodes":[
                {"hostname":"ca-van-001.example.net","weight":1,"health":90}]}]}]}""")
        assertEquals(1, WindsPlan.ovpnTargets(twoCa, premium = false, pick = "").size)
    }
}
