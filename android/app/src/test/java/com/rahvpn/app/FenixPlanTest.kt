package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** منطق خالص FenixPlan باید همان FenixPlan.cs ویندوز باشد (OAuth/PKCE، سهمیه، انتخاب کشور/سریع‌ترین، پیکربندی xray). */
class FenixPlanTest {
    private val serversJson = """{"data":[
        {"code":"de","name":"Germany","cities":[{"servers":[
            {"hostname":"de1.fastly-masque.net","port":2499},
            {"hostname":"de2.fastly-masque.net","port":2499,"quarantined":true},
            {"hostname":"BAD_HOST!.example","port":2499},
            {"hostname":"de3.fastly-masque.net","port":70000}]}]},
        {"code":"us","name":"United States","locked":true,"cities":[{"servers":[{"hostname":"us1.fastly-masque.net","port":2499}]}]},
        {"code":"nl","cities":[{"servers":[{"hostname":"nl1.fastly-masque.net"}]}]}
    ]}"""

    @Test fun parseServersSkipsLockedQuarantinedAndBad() {
        val l = FenixPlan.parseServers(serversJson)
        assertEquals(listOf("de1.fastly-masque.net", "nl1.fastly-masque.net"), l.map { it.host })
        assertEquals("DE", l[0].cc); assertEquals("Germany", l[0].name); assertEquals(2499, l[0].port)
        assertEquals("nl", l[1].name)          // نام نیست → کد کشور خام
        assertEquals(443, l[1].port)           // پورت نیست → 443
        assertTrue(FenixPlan.parseServers(null).isEmpty())
        assertTrue(FenixPlan.parseServers("not json").isEmpty())
        assertTrue(FenixPlan.parseServers("{}").isEmpty())
    }

    @Test fun normalizeAndTitle() {
        assertEquals("mozilla", FenixPlan.normalizeCountry(null))
        assertEquals("mozilla", FenixPlan.normalizeCountry(""))
        assertEquals("mozilla", FenixPlan.normalizeCountry("germany"))
        assertEquals("mozilla", FenixPlan.normalizeCountry("d1"))
        assertEquals("fastest", FenixPlan.normalizeCountry(" Fastest "))
        assertEquals("DE", FenixPlan.normalizeCountry("de"))
        assertEquals("پیشنهاد موزیلا", FenixPlan.countryTitle(null))
        assertEquals("سریع‌ترین", FenixPlan.countryTitle("fastest"))
        assertEquals("Germany (DE)", FenixPlan.countryTitle("de", "Germany"))
        assertEquals("DE (DE)", FenixPlan.countryTitle("de"))
    }

    @Test fun countriesDedupInMozillaOrder() {
        val l = FenixPlan.parseServers(serversJson) + FenixPlan.Server("DE", "Germany", "de9.fastly-masque.net", 2499)
        assertEquals(listOf("DE", "NL"), FenixPlan.countries(l).map { it.cc })
        assertTrue(FenixPlan.countries(null).isEmpty())
    }

    @Test fun pickMozillaCountryAndFallback() {
        val l = FenixPlan.parseServers(serversJson)
        assertEquals("de1.fastly-masque.net", FenixPlan.pick(l, "mozilla")?.host)
        assertEquals("nl1.fastly-masque.net", FenixPlan.pick(l, "nl")?.host)
        assertEquals("de1.fastly-masque.net", FenixPlan.pick(l, "fr")?.host)   // کشور نیست → پیشنهاد موزیلا
        assertEquals("de1.fastly-masque.net", FenixPlan.pick(l, null)?.host)
        assertNull(FenixPlan.pick(emptyList(), "de"))
        assertNull(FenixPlan.pick(null, "de"))
    }

    @Test fun pickFastestUsesLowestLatency() {
        val l = FenixPlan.parseServers(serversJson)
        val lat = mapOf("de1.fastly-masque.net" to 120, "nl1.fastly-masque.net" to 45)
        assertEquals("nl1.fastly-masque.net", FenixPlan.pick(l, "fastest", lat)?.host)
        // بدون اندازه‌گیری / اندازه‌گیری نامعتبر → پیشنهاد موزیلا
        assertEquals("de1.fastly-masque.net", FenixPlan.pick(l, "fastest")?.host)
        assertEquals("de1.fastly-masque.net", FenixPlan.pick(l, "fastest", emptyMap())?.host)
        assertEquals("de1.fastly-masque.net", FenixPlan.pick(l, "fastest", mapOf("nl1.fastly-masque.net" to -1))?.host)
        assertEquals("nl1.fastly-masque.net", FenixPlan.pick(l, "fastest", mapOf("nl1.fastly-masque.net" to 0))?.host)
    }

    @Test fun pickMozillaIsRecommendedAndAnycastIsNotUs() {
        // axis2: live-list shape — REC + CatchAll Anycast US duplicate before real US
        val live = """{"data":[
            {"code":"ZA","name":"South Africa","locked":false,"cities":[{"servers":[{"hostname":"faor73.m1.fastly-masque.net","port":2499}]}]},
            {"code":"US","name":"CatchAll Anycast","locked":false,"cities":[{"servers":[{"hostname":"p.m1.fastly-masque.net","port":2499}]}]},
            {"code":"REC","name":"Recomended Location","locked":false,"cities":[{"servers":[{"hostname":"p.m1.fastly-masque.net","port":2499}]}]},
            {"code":"US","name":"United States","locked":false,"cities":[{"servers":[{"hostname":"us.m1.fastly-masque.net","port":2499}]}]}]}"""
        val lv = FenixPlan.parseServers(live)
        assertEquals("REC", FenixPlan.pick(lv, "mozilla")?.cc)
        assertEquals("REC", FenixPlan.pick(lv, "fastest")?.cc)
        assertEquals("us.m1.fastly-masque.net", FenixPlan.pick(lv, "US")?.host)
        assertEquals("REC", FenixPlan.pick(lv, "NL")?.cc)
        assertEquals(listOf("ZA", "US"), FenixPlan.countries(lv).map { it.cc })
    }

    @Test fun statusErrorAndText() {
        assertNull(FenixPlan.statusError(200))
        assertEquals("E180", FenixPlan.statusError(401))
        assertEquals("E181", FenixPlan.statusError(403))
        assertEquals("E182", FenixPlan.statusError(429))
        assertEquals("E183", FenixPlan.statusError(451))
        assertEquals("E186", FenixPlan.statusError(406))
        assertEquals("E184", FenixPlan.statusError(500))
        assertEquals("E184", FenixPlan.statusError(404))
        assertTrue(FenixPlan.text("E182").contains("سهمیه"))
        assertTrue(FenixPlan.text("E185").contains("فهرست سرورها"))
        assertEquals("سرور موزیلا جواب درست نداد", FenixPlan.text("E184"))
        assertTrue(FenixPlan.checkText("vpn.mozilla.org").startsWith("vpn.mozilla.org "))
    }

    @Test fun passTokenValidation() {
        assertEquals("aaa.bbb.ccc", FenixPlan.passToken("""{"token":"aaa.bbb.ccc"}"""))
        assertNull(FenixPlan.passToken("""{"token":"aaa.bbb"}"""))
        assertNull(FenixPlan.passToken("""{"token":"aaa.bbb.ccc!"}"""))
        assertNull(FenixPlan.passToken("{}"))
        assertNull(FenixPlan.passToken(null))
    }

    @Test fun expiryAndRenewDue() {
        val jwt = "eyJhbGciOiJub25lIn0.eyJleHAiOjIwMDAwMDAwMDB9.sig"   // {"exp":2000000000}
        assertEquals(2000000000L, FenixPlan.expiry(jwt))
        assertNull(FenixPlan.expiry("not-a-jwt"))
        assertNull(FenixPlan.expiry(null))
        assertNull(FenixPlan.expiry("a.!!!.c"))
        assertTrue(FenixPlan.renewDue(null, 1000))
        assertTrue(FenixPlan.renewDue(1299, 1000))    // کمتر از ۵ دقیقه مانده
        assertFalse(FenixPlan.renewDue(1300, 1000))
        assertTrue(FenixPlan.renewDue(900, 1000))     // گذشته
        assertEquals(60_000L, FenixPlan.renewWaitMs(false))
        assertEquals(15_000L, FenixPlan.renewWaitMs(true))
    }

    @Test fun xrayConfigDomainConnectHttpsLocalDns() {
        val cfg = FenixPlan.xrayConfig(FenixPlan.Server("DE", "Germany", "de1.fastly-masque.net", 2499), "tok.en-1_2")
        assertTrue(cfg.contains("\"https+local://1.1.1.1/dns-query\""))
        assertTrue(cfg.contains("\"localhost\""))
        assertTrue(cfg.contains("\"queryStrategy\": \"UseIPv4\""))
        assertTrue(cfg.contains("\"domainStrategy\": \"UseIPv4\""))
        assertTrue(cfg.contains("\"protocol\": \"http\""))                       // CONNECT روی دامنه
        assertTrue(cfg.contains("\"address\": \"de1.fastly-masque.net\", \"port\": 2499"))
        assertTrue(cfg.contains("\"Proxy-Authorization\": \"Bearer tok.en-1_2\""))
        assertTrue(cfg.contains("\"serverName\": \"de1.fastly-masque.net\""))
        assertTrue(cfg.contains("\"alpn\": [ \"http/1.1\" ]"))
        assertTrue(cfg.contains("\"port\": 10884, \"protocol\": \"socks\""))
        assertNotNull(MiniJson.parse(cfg))                                       // JSON معتبر
        val custom = FenixPlan.xrayConfig(FenixPlan.Server("DE", "Germany", "h.example", 443), "a\"b\\c", 10999)
        assertTrue(custom.contains("\"port\": 10999"))
        assertTrue(custom.contains("Bearer a\\\"b\\\\c"))                        // فرار JSON
        assertNotNull(MiniJson.parse(custom))
    }

    @Test fun pkceVerifierChallengeState() {
        // بردار RFC 7636 پیوست B
        assertEquals("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            FenixPlan.challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"))
        val v = FenixPlan.verifier()
        assertEquals(43, v.length)
        assertTrue(Regex("^[A-Za-z0-9\\-_]+$").matches(v))
        assertEquals(43, FenixPlan.challenge(v).length)
        assertTrue(Regex("^[0-9a-f]{32}$").matches(FenixPlan.state()))
        assertEquals("00ff10", FenixPlan.hex(byteArrayOf(0, -1, 16)))
    }

    @Test fun authUrlExact() {
        assertEquals(
            "https://accounts.firefox.com/authorization?client_id=a2270f727f45f648" +
            "&scope=profile%20https%3A%2F%2Fidentity.mozilla.com%2Fapps%2Fvpn&response_type=code&access_type=offline" +
            "&redirect_uri=https%3A%2F%2Faccounts.firefox.com%2Foauth%2Fsuccess%2Fa2270f727f45f648" +
            "&state=abc123&code_challenge=chal-lenge_1&code_challenge_method=S256",
            FenixPlan.authUrl("abc123", "chal-lenge_1"))
        assertEquals("https://accounts.firefox.com/oauth/success/a2270f727f45f648", FenixPlan.REDIRECT)
        assertEquals(900L, FenixPlan.SIGN_IN_TIMEOUT_SEC)
    }

    @Test fun parseRedirectSuccessPage() {
        val st = "0123456789abcdef0123456789abcdef"
        val code = "a".repeat(64)
        val url = "https://accounts.firefox.com/oauth/success/${FenixPlan.CLIENT_ID}?code=$code&state=$st"
        assertEquals(code, FenixPlan.parseRedirect(url, st, pasted = false)?.code)
        assertEquals(code, FenixPlan.parseRedirect("  <$url>  ", st, pasted = false)?.code)
        assertEquals(code, FenixPlan.parseRedirect(url.removePrefix("https://"), st, pasted = false)?.code)
        assertEquals(code, FenixPlan.parseRedirect("$url#frag", st, pasted = false)?.code)
        // state مال ورود قبلی
        val old = FenixPlan.parseRedirect(url, "f".repeat(32), pasted = false)
        assertNull(old?.code); assertNotNull(old?.error)
        // خطای موزیلا
        val err = FenixPlan.parseRedirect(
            "https://accounts.firefox.com/oauth/success/${FenixPlan.CLIENT_ID}?error=access_denied&state=$st", st, false)
        assertTrue(err?.error?.contains("access_denied") == true)
        // کد نامعتبر
        assertNotNull(FenixPlan.parseRedirect(
            "https://accounts.firefox.com/oauth/success/${FenixPlan.CLIENT_ID}?code=xyz!&state=$st", st, false)?.error)
    }

    @Test fun parseRedirectRejectsForeignAndBareClipboard() {
        val st = "0123456789abcdef0123456789abcdef"
        val code = "b".repeat(64)
        assertNull(FenixPlan.parseRedirect("https://evil.example/oauth/success/${FenixPlan.CLIENT_ID}?code=$code&state=$st", st, false))
        assertNull(FenixPlan.parseRedirect("http://accounts.firefox.com/oauth/success/${FenixPlan.CLIENT_ID}?code=$code&state=$st", st, false))
        assertNull(FenixPlan.parseRedirect("https://accounts.firefox.com/oauth/success/otherclient?code=$code&state=$st", st, false))
        assertNull(FenixPlan.parseRedirect("hello world", st, false))
        assertNull(FenixPlan.parseRedirect("", st, true))
        assertNull(FenixPlan.parseRedirect(null, st, true))
        // کد خام فقط با پیست دستی، هرگز از کلیپ‌بورد
        assertNull(FenixPlan.parseRedirect(code, st, pasted = false))
        assertEquals(code, FenixPlan.parseRedirect(code.uppercase(), st, pasted = true)?.code)
    }

    @Test fun tokenBodies() {
        assertEquals(
            """{"client_id":"a2270f727f45f648","grant_type":"authorization_code","code":"c1","code_verifier":"v1"}""",
            FenixPlan.codeBody("c1", "v1"))
        assertEquals(
            """{"client_id":"a2270f727f45f648","grant_type":"refresh_token","refresh_token":"r1","scope":"profile https://identity.mozilla.com/apps/vpn"}""",
            FenixPlan.refreshBody("r1", null))
        assertTrue(FenixPlan.refreshBody("r1", FenixPlan.OLD_CLIENT_ID).contains("\"client_id\":\"5882386c6d801776\""))
    }

    @Test fun parseOAuthAndScope() {
        val t = FenixPlan.parseOAuth("""{"access_token":" a1 ","refresh_token":"r1","expires_in":3600}""", now = 1000)!!
        assertEquals("a1", t.access); assertEquals("r1", t.refresh)
        assertEquals(FenixPlan.CLIENT_ID, t.client); assertEquals(4600L, t.exp)
        // بدون expires_in → یک روز؛ بدون refresh تازه → قبلی می‌ماند
        val t2 = FenixPlan.parseOAuth("""{"access_token":"a2"}""", now = 1000, oldRefresh = "rold")!!
        assertEquals(1000L + 86400, t2.exp); assertEquals("rold", t2.refresh)
        assertNull(FenixPlan.parseOAuth("""{"refresh_token":"r"}""", 1000))
        assertNull(FenixPlan.parseOAuth("junk", 1000))
        assertTrue(FenixPlan.vpnScope("""{"scope":"profile https://identity.mozilla.com/apps/vpn"}"""))
        assertFalse(FenixPlan.vpnScope("""{"scope":"profile"}"""))
        assertTrue(FenixPlan.vpnScope("{}"))   // نبودن scope علیهش نیست
    }

    @Test fun tokenTimingAndRejection() {
        assertTrue(FenixPlan.accessDue(1120, 1000))
        assertFalse(FenixPlan.accessDue(1121, 1000))
        assertTrue(FenixPlan.refreshSignedOut(400) && FenixPlan.refreshSignedOut(401) && FenixPlan.refreshSignedOut(403))
        assertFalse(FenixPlan.refreshSignedOut(500))
        assertTrue(FenixPlan.rejected(401) && FenixPlan.rejected(403) && !FenixPlan.rejected(429))
        assertEquals(105, FenixPlan.errno("""{"errno":105}"""))
        assertEquals(-1, FenixPlan.errno("{}"))
        assertTrue(FenixPlan.fxaText(400, 105).contains("منقضی"))
        assertTrue(FenixPlan.fxaText(429, 114).contains("محدود"))
        assertEquals(FenixPlan.text("E186"), FenixPlan.fxaText(406, -1))
        assertTrue(FenixPlan.fxaText(500, 999).contains("HTTP 500, errno 999"))
    }

    @Test fun browserAgentAndRetry() {
        assertTrue(FenixPlan.browserAgent("Mozilla/5.0 (Android)"))
        assertTrue(FenixPlan.browserAgent("  mozilla/5.0"))
        assertFalse(FenixPlan.browserAgent(FenixPlan.API_AGENT))
        assertFalse(FenixPlan.browserAgent(null))
        assertTrue(FenixPlan.API_AGENT.contains("sys:android"))
        assertTrue(FenixPlan.retryAfterCheck(406, 0))
        assertFalse(FenixPlan.retryAfterCheck(406, 1))
        assertFalse(FenixPlan.retryAfterCheck(401, 0))
    }

    @Test fun storeRoundTripAndLegacyClient() {
        val t = FenixPlan.Tokens("a1", "r1", FenixPlan.CLIENT_ID, 12345)
        val back = FenixPlan.parseStore(FenixPlan.storeText(t))!!
        assertEquals("a1", back.access); assertEquals("r1", back.refresh)
        assertEquals(FenixPlan.CLIENT_ID, back.client); assertEquals(12345L, back.exp)
        // قالب قدیمی بدون client → کلاینت دسکتاپ
        assertEquals(FenixPlan.OLD_CLIENT_ID, FenixPlan.parseStore("""{"access":"a","refresh":"r","exp":1}""")?.client)
        assertNull(FenixPlan.parseStore("{}"))
        assertNull(FenixPlan.parseStore(null))
    }

    @Test fun accountsUpsertRemoveRoundTrip() {
        val acc = FenixPlan.Accounts()
        val a1 = FenixPlan.upsert(acc, "u@example.com", FenixPlan.Tokens("a1", "r1", FenixPlan.CLIENT_ID, 111))
        a1.quotaLimit = 5368709120; a1.quotaRemaining = 1610612736; a1.quotaAt = 999
        val a2 = FenixPlan.upsert(acc, "حساب 2", FenixPlan.Tokens("a2", null, null, 222))
        assertEquals(2, acc.list.size)
        assertEquals(a2.id, acc.active?.id)
        // همان برچسب = همان حساب، توکن تازه، فعال می‌شود
        val again = FenixPlan.upsert(acc, "u@example.com", FenixPlan.Tokens("a1b", "r1b", FenixPlan.CLIENT_ID, 333))
        assertEquals(a1.id, again.id); assertEquals(2, acc.list.size); assertEquals("a1b", acc.active?.tok?.access)

        val back = FenixPlan.parseAccounts(FenixPlan.accountsText(acc))
        assertEquals(2, back.list.size)
        assertEquals("u@example.com", back.active?.label)
        assertEquals(5368709120L, back.active?.quotaLimit)
        assertEquals(1610612736L, back.active?.quotaRemaining)
        assertEquals(999L, back.active?.quotaAt)
        assertEquals("1.5 گیگابایت از 5 گیگابایت مانده", back.active?.quotaLine)

        assertTrue(FenixPlan.remove(back, back.activeId))
        assertEquals("حساب 2", back.active?.label)   // حساب بعدی فعال می‌شود
        assertFalse(FenixPlan.remove(back, "nope"))
        assertTrue(FenixPlan.remove(back, back.activeId))
        assertNull(back.active)
    }

    @Test fun parseAccountsLegacySingle() {
        val acc = FenixPlan.parseAccounts("""{"access":"a","refresh":"r","exp":42}""")
        assertEquals(1, acc.list.size)
        assertEquals("حساب 1", acc.active?.label)
        assertEquals(FenixPlan.OLD_CLIENT_ID, acc.active?.tok?.client)
        assertEquals("سهمیه خوانده نشده", acc.active?.quotaLine)
        assertTrue(FenixPlan.parseAccounts(null).list.isEmpty())
        assertTrue(FenixPlan.parseAccounts("junk").list.isEmpty())
    }

    @Test fun accountLabelAndProfileEmail() {
        assertEquals("u@example.com", FenixPlan.accountLabel(" u@example.com ", 0))
        assertEquals("حساب 1", FenixPlan.accountLabel(null, 0))
        assertEquals("حساب 3", FenixPlan.accountLabel("no-at-sign", 2))
        assertEquals("u@example.com", FenixPlan.profileEmail("""{"email":" u@example.com "}"""))
        assertNull(FenixPlan.profileEmail("""{"email":"nope"}"""))
        assertNull(FenixPlan.profileEmail("{}"))
    }

    @Test fun parseStatusAndQuotaText() {
        val st = FenixPlan.parseStatus("""{"subscribed":true,"limited_bandwidth":true,"maxBytes":5368709120}""")
        assertTrue(st.subscribed); assertTrue(st.limited); assertEquals(5368709120L, st.maxBytes)
        val st2 = FenixPlan.parseStatus("""{"maxBytes":-5}""")
        assertFalse(st2.subscribed); assertFalse(st2.limited); assertNull(st2.maxBytes)
        assertNull(FenixPlan.parseStatus(null).maxBytes)

        assertEquals("1.5 گیگابایت از 5 گیگابایت مانده", FenixPlan.quotaText("5368709120", "1610612736"))
        assertEquals("سهمیه 5 گیگابایت", FenixPlan.quotaText("5368709120", null))
        assertEquals("0 گیگابایت مانده", FenixPlan.quotaText(null, "0"))
        assertNull(FenixPlan.quotaText(null, null))
        assertNull(FenixPlan.quotaText("abc", ""))
    }

    @Test fun quotaRefreshDueBoundaries() {
        assertTrue(FenixPlan.quotaRefreshDue(0, 1000))       // هرگز خوانده نشده
        assertFalse(FenixPlan.quotaRefreshDue(941, 1000))    // ۵۹ ثانیه
        assertTrue(FenixPlan.quotaRefreshDue(940, 1000))     // ۶۰ ثانیه
    }

    @Test fun constantsMatchWindows() {
        assertEquals(10884, FenixPlan.PORT)
        assertEquals("https://vpn.mozilla.org", FenixPlan.GUARDIAN)
        assertEquals("https://vpn.mozilla.org/api/v1/fpn", FenixPlan.FPN)
        assertEquals("fenix.country", FenixPlan.COUNTRY_KEY)
        assertEquals("https://oauth.accounts.firefox.com/v1/token", FenixPlan.TOKEN_URL)
        assertEquals("profile https://identity.mozilla.com/apps/vpn", FenixPlan.SCOPE)
        assertTrue(FenixPlan.SERVER_LIST.endsWith("vpn-serverlist/records"))
        assertTrue(FenixPlan.SIGN_IN_WARNING.contains("IP ایران"))
    }
}
