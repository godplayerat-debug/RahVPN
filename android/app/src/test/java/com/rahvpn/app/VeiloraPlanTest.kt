package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** Veilora pure logic: subscription-link capture, VLESS+XHTTP+Reality parse, CDN/country/server pick, quota. */
class VeiloraPlanTest {
    private fun node(name: String, host: String, type: String = "xhttp", sec: String = "reality",
                     extra: String = ""): String {
        val encName = java.net.URLEncoder.encode(name, "UTF-8").replace("+", "%20")
        val pbk = if (sec == "reality") "&pbk=PUBKEY&sid=ab12" else ""
        return "vless://11111111-2222-3333-4444-555555555555@$host:443?encryption=none&security=$sec" +
            "&type=$type&path=%2Fveil&host=$host&sni=www.microsoft.com&fp=chrome$pbk$extra#$encName"
    }
    private val frankfurt = node("Frankfurt", "de1.example.net")
    private val stockholm = node("Stockholm", "se1.example.net")
    private val london = node("London", "gb1.example.net")
    private val sofia = node("Sofia", "bg1.example.net")
    private val nuremberg = node("Nuremberg", "de2.example.net")
    private val cdnFrankfurt = node("Frankfurt CDN", "cdn-de.example.net", type = "ws", sec = "tls")
    private val sub = listOf(frankfurt, stockholm, london, sofia, nuremberg).joinToString("\n")

    @Test fun idsAndSite() {
        assertEquals("veilora", VeiloraPlan.ID)
        assertEquals("https://my.veilora.net/", VeiloraPlan.SITE_URL)
        assertEquals(10893, VeiloraPlan.PORT)
        assertEquals("veilora.country", VeiloraPlan.COUNTRY_KEY)
        assertEquals("veilora.server", VeiloraPlan.SERVER_KEY)
        assertEquals("veilora.cdn", VeiloraPlan.CDN_KEY)
    }

    @Test fun subscriptionLinkValidation() {
        assertTrue(VeiloraPlan.isSubscriptionLink("https://sub.veilora.net/abc123personal"))
        assertTrue(VeiloraPlan.isSubscriptionLink("https://sub.veilora.net/abc123?x=1"))
        assertTrue(VeiloraPlan.isSubscriptionLink("https://my.veilora.net/sub/abc123personal"))
        assertTrue(VeiloraPlan.isSubscriptionLink("https://my.veilora.net/subscription/abc123personal"))
        // look-alike hosts, plain http, bare host, marketing page, userinfo: never a stored credential
        assertFalse(VeiloraPlan.isSubscriptionLink("https://sub.veilora.net.evil.example/abc123"))
        assertFalse(VeiloraPlan.isSubscriptionLink("https://evilsub.veilora.net/abc123"))
        assertFalse(VeiloraPlan.isSubscriptionLink("http://sub.veilora.net/abc123personal"))
        assertFalse(VeiloraPlan.isSubscriptionLink("https://sub.veilora.net/"))
        assertFalse(VeiloraPlan.isSubscriptionLink("https://sub.veilora.net/ab"))
        assertFalse(VeiloraPlan.isSubscriptionLink("https://my.veilora.net/dashboard"))
        assertFalse(VeiloraPlan.isSubscriptionLink("https://veilora.net/free-configs"))
        assertFalse(VeiloraPlan.isSubscriptionLink("https://user@sub.veilora.net/abc123personal"))
        assertFalse(VeiloraPlan.isSubscriptionLink(null))
        assertFalse(VeiloraPlan.isSubscriptionLink("not a url"))
    }

    @Test fun captureFindsLinkInDashboardHtml() {
        val html = """<div class="sub"><input readonly value="https://sub.veilora.net/personal-id-42"></div>"""
        assertEquals("https://sub.veilora.net/personal-id-42", VeiloraPlan.findSubscriptionLink(html))
        assertEquals("https://sub.veilora.net/personal-id-42",
            VeiloraPlan.findSubscriptionLink("see https://sub.veilora.net/personal-id-42."))
        // URL-encoded inside a redirect query
        assertEquals("https://sub.veilora.net/personal-id-42", VeiloraPlan.findSubscriptionLink(
            "https://my.veilora.net/go?u=https%3A%2F%2Fsub.veilora.net%2Fpersonal-id-42"))
        assertNull(VeiloraPlan.findSubscriptionLink("<p>no link yet, sign in</p>"))
        assertNull(VeiloraPlan.findSubscriptionLink("https://sub.veilora.net.evil.example/abc123"))
        assertNull(VeiloraPlan.findSubscriptionLink(null))
        // evaluateJavascript result unwrapping
        assertEquals("https://sub.veilora.net/personal-id-42",
            VeiloraPlan.captureResult("\"https://sub.veilora.net/personal-id-42\""))
        assertEquals("https://sub.veilora.net/personal-id-42",
            VeiloraPlan.captureResult("\"https:\\/\\/sub.veilora.net\\/personal-id-42\""))
        assertNull(VeiloraPlan.captureResult("\"\""))
        assertNull(VeiloraPlan.captureResult("null"))
        assertNull(VeiloraPlan.captureResult(null))
    }

    /** The capture script reads ONLY the displayed subscription link: no field, password or token access. */
    @Test fun captureScriptIsNarrow() {
        val js = VeiloraPlan.CAPTURE_JS
        assertTrue(js.contains("sub"))
        assertTrue(js.contains("veilora"))
        assertFalse(js.contains("password", true))
        assertFalse(js.contains("input", true))
        assertFalse(js.contains(".value"))
        assertFalse(js.contains("localStorage"))
        assertFalse(js.contains("cookie", true))
    }

    @Test fun parseSubscriptionServers() {
        val servers = VeiloraPlan.parseServers(sub)
        assertEquals(5, servers.size)
        assertEquals(listOf("Frankfurt", "Stockholm", "London", "Sofia", "Nuremberg"), servers.map { it.name })
        assertEquals(listOf("DE", "SE", "GB", "BG", "DE"), servers.map { it.country })
        assertTrue(servers.none { it.cdn })
        assertTrue(servers.all { it.port == 443 })
        // xray outbound really is xhttp+reality
        assertTrue(servers[0].link.outbound.contains("\"xhttpSettings\""))
        assertTrue(servers[0].link.outbound.contains("\"realitySettings\""))
        // whole subscription base64-encoded parses the same
        val b64 = java.util.Base64.getEncoder().encodeToString(sub.toByteArray())
        assertEquals(5, VeiloraPlan.parseServers(b64).size)
        // duplicates collapse, garbage is ignored
        assertEquals(1, VeiloraPlan.parseServers("$frankfurt\n$frankfurt\ngarbage\n").size)
        assertTrue(VeiloraPlan.parseServers("").isEmpty())
        assertTrue(VeiloraPlan.parseServers(null).isEmpty())
        assertTrue(VeiloraPlan.parseServers("hello world").isEmpty())
    }

    @Test fun parseFiltersNonVeiloraNodes() {
        val tcpReality = node("TcpNode", "tcp.example.net", type = "tcp")
        val wsTlsPlain = node("WsNode", "ws.example.net", type = "ws", sec = "tls")
        val xhttpTls = node("XhttpTls", "xt.example.net", type = "xhttp", sec = "tls")
        val trojan = "trojan://secret@tr.example.net:443?security=tls&type=ws&path=%2Fws#Trojan"
        val servers = VeiloraPlan.parseServers(
            listOf(frankfurt, tcpReality, wsTlsPlain, xhttpTls, trojan, cdnFrankfurt).joinToString("\n"))
        // only VLESS+XHTTP+Reality and the CDN-named TLS variant survive
        assertEquals(listOf("Frankfurt", "Frankfurt CDN"), servers.map { it.name })
        assertFalse(servers[0].cdn); assertTrue(servers[1].cdn)
        assertEquals("DE", servers[1].country)
        // splithttp is xhttp's old name and counts
        val split = node("Split", "sp.example.net", type = "splithttp")
        assertEquals(1, VeiloraPlan.parseServers(split).size)
    }

    @Test fun countryFromFlagCityAndHost() {
        assertEquals("DE", VeiloraPlan.flagCountry("\uD83C\uDDE9\uD83C\uDDEA Frankfurt"))
        assertEquals("SE", VeiloraPlan.flagCountry("\uD83C\uDDF8\uD83C\uDDEA Stockholm"))
        assertNull(VeiloraPlan.flagCountry("Frankfurt"))
        assertEquals("DE", VeiloraPlan.countryOf("\uD83C\uDDE9\uD83C\uDDEA Whatever", "x.example.net"))
        assertEquals("DE", VeiloraPlan.countryOf("Nuremberg", "x.example.net"))
        assertEquals("BG", VeiloraPlan.countryOf("Sofia", "x.example.net"))
        assertEquals("GB", VeiloraPlan.countryOf("London", "x.example.net"))
        assertEquals("DE", VeiloraPlan.countryOf("Germany - Frankfurt", "x.example.net"))
    }

    @Test fun cdnDetection() {
        assertTrue(VeiloraPlan.isCdn("Frankfurt CDN", "de1.example.net", null))
        assertTrue(VeiloraPlan.isCdn("Frankfurt (CDN)", "de1.example.net", null))
        assertTrue(VeiloraPlan.isCdn("Frankfurt", "cdn-de.example.net", null))
        assertTrue(VeiloraPlan.isCdn("Frankfurt via Cloudflare", "de1.example.net", null))
        assertFalse(VeiloraPlan.isCdn("Frankfurt", "de1.example.net", "www.microsoft.com"))
        assertFalse(VeiloraPlan.isCdn("Cdna", "cdna.example.net", null))
        assertEquals("auto", VeiloraPlan.normalizeCdn(null))
        assertEquals("auto", VeiloraPlan.normalizeCdn("junk"))
        assertEquals("on", VeiloraPlan.normalizeCdn(" ON "))
        assertEquals("off", VeiloraPlan.normalizeCdn("off"))
        val mixed = VeiloraPlan.parseServers("$frankfurt\n$cdnFrankfurt")
        assertTrue(VeiloraPlan.hasCdnVariants(mixed))
        assertFalse(VeiloraPlan.hasCdnVariants(VeiloraPlan.parseServers(sub)))
        assertFalse(VeiloraPlan.hasCdnVariants(emptyList()))
        assertFalse(VeiloraPlan.hasCdnVariants(null))
    }

    @Test fun candidatesLatencyFirstCdnPreferredWhenUnmeasured() {
        val servers = VeiloraPlan.parseServers("$frankfurt\n$stockholm\n$cdnFrankfurt")
        // nothing measured: cdn-named preferred in auto (direct may be filtered), direct first when off
        assertEquals("Frankfurt CDN", VeiloraPlan.candidates(servers, "", "", "auto").first().name)
        assertEquals("Frankfurt", VeiloraPlan.candidates(servers, "", "", "off").first().name)
        // measured direct beats unmeasured CDN in auto (speed preserved when direct works)
        servers.first { it.name == "Frankfurt" }.latencyMs = 80
        assertEquals("Frankfurt", VeiloraPlan.candidates(servers, "", "", "auto").first().name)
        // CDN on is explicit: CDN first even when direct measured faster
        servers.first { it.cdn }.latencyMs = 300
        assertEquals("Frankfurt CDN", VeiloraPlan.candidates(servers, "", "", "on").first().name)
        assertEquals("Frankfurt", VeiloraPlan.candidates(servers, "", "", "auto").first().name)
        // limit = best + backups
        assertEquals(3, VeiloraPlan.candidates(servers, "", "", "auto").size)
        assertEquals(1 + VeiloraPlan.BACKUPS, VeiloraPlan.candidates(
            VeiloraPlan.parseServers(sub + "\n" + cdnFrankfurt), "", "", "auto").size)
        assertTrue(VeiloraPlan.candidates(emptyList(), "", "").isEmpty())
        assertTrue(VeiloraPlan.candidates(null, "", "").isEmpty())
    }

    @Test fun candidatesServerAndCountryPick() {
        val servers = VeiloraPlan.parseServers(sub)
        servers.forEach { it.latencyMs = 50 }
        // explicit server first, others stay as backups (never a dead end)
        val byServer = VeiloraPlan.candidates(servers, "", "Sofia", "auto", limit = 5)
        assertEquals("Sofia", byServer.first().name)
        assertEquals(5, byServer.size)
        // explicit country group before the rest
        val byCountry = VeiloraPlan.candidates(servers, "DE", "", "auto", limit = 5)
        assertEquals(setOf("Frankfurt", "Nuremberg"), byCountry.take(2).map { it.name }.toSet())
        // unknown country falls back to everyone, fastest first
        servers.first { it.name == "London" }.latencyMs = 10
        assertEquals("London", VeiloraPlan.pick(servers, "FR", "", "auto")!!.name)
        assertEquals("London", VeiloraPlan.pick(servers, "FAST", "", "auto")!!.name)
    }

    @Test fun deadServersSink() {
        val servers = VeiloraPlan.parseServers(sub)
        servers.forEach { it.latencyMs = 50 }
        val dead = VeiloraPlan.DeadServers()
        val fra = servers.first { it.name == "Frankfurt" }
        dead.mark(fra.key, 1_000)
        assertTrue(dead.isDead(fra.key, 1_000 + VeiloraPlan.DEAD_SEC - 1))
        assertFalse(dead.isDead(fra.key, 1_000 + VeiloraPlan.DEAD_SEC))
        val ranked = VeiloraPlan.candidates(servers, "", "Frankfurt", "auto",
            { dead.isDead(it, 1_100) }, limit = 5)
        assertEquals("Frankfurt", ranked.last().name)   // even the explicit pick sinks while dead
        dead.clear()
        assertFalse(dead.isDead(fra.key, 1_100))
    }

    @Test fun countryAndServerOptionsKeepSavedPick() {
        val servers = VeiloraPlan.parseServers(sub)
        val opts = VeiloraPlan.countryOptions(servers, "FR") { it }
        assertEquals(listOf("", "FAST", "BG", "DE", "FR", "GB", "SE"), opts.map { it.id })
        assertEquals(listOf("", "FAST", "DE", "NL"),
            VeiloraPlan.countryOptionsFromCodes(listOf("NL", "de", "junk", null), "") { it }.map { it.id })
        val sopts = VeiloraPlan.serverOptions(servers, "Gone Server")
        assertEquals("", sopts[0].id)
        assertTrue(sopts.any { it.id == "Frankfurt" })
        assertTrue(sopts.any { it.id == "Gone Server" })
        assertEquals(1, sopts.count { it.id == "Frankfurt" })
        val named = VeiloraPlan.serverNameOptions(listOf("Frankfurt" to "Frankfurt (DE)"), "Frankfurt")
        assertEquals(listOf("", "Frankfurt"), named.map { it.id })
    }

    @Test fun quotaFromUserinfoHeader() {
        val gib = 1073741824L
        val q = VeiloraPlan.parseUserinfo("upload=1073741824; download=2147483648; total=10737418240; expire=1893456000")!!
        assertEquals(3 * gib, q.used); assertEquals(10 * gib, q.total); assertEquals(1893456000L, q.expireSec)
        assertFalse(q.exhausted)
        assertTrue(VeiloraPlan.quotaText(q)!!.contains("7 از 10 گیگابایت Veilora مانده"))
        // any order / spacing / case
        val q2 = VeiloraPlan.parseUserinfo("TOTAL=100 ; Download=60;UPLOAD=40")!!
        assertEquals(100L, q2.used); assertTrue(q2.exhausted)
        // total 0 = unlimited
        val q3 = VeiloraPlan.parseUserinfo("upload=5; download=5; total=0")!!
        assertFalse(q3.exhausted)
        assertTrue(VeiloraPlan.quotaText(q3)!!.contains("نامحدود"))
        assertNull(VeiloraPlan.parseUserinfo(null))
        assertNull(VeiloraPlan.parseUserinfo(""))
        assertNull(VeiloraPlan.parseUserinfo("expire=123"))
        assertNull(VeiloraPlan.quotaText(null))
        // store roundtrip
        val back = VeiloraPlan.parseQuotaStore(VeiloraPlan.quotaStoreText(q, 1_700_000_000))!!
        assertEquals(q.used, back.used); assertEquals(q.total, back.total); assertEquals(q.expireSec, back.expireSec)
        assertNull(VeiloraPlan.parseQuotaStore("1 2 3"))
        assertNull(VeiloraPlan.parseQuotaStore("garbage"))
    }

    @Test fun statusErrorMapping() {
        assertEquals(Err.VeiloraNoLink, VeiloraPlan.statusError(401))
        assertEquals(Err.VeiloraNoLink, VeiloraPlan.statusError(403))
        assertEquals(Err.VeiloraNoLink, VeiloraPlan.statusError(404))
        assertEquals(Err.VeiloraQuota, VeiloraPlan.statusError(402))
        assertEquals(Err.VeiloraQuota, VeiloraPlan.statusError(429))
        assertEquals(Err.VeiloraTransport, VeiloraPlan.statusError(500))
        assertEquals(Err.VeiloraTransport, VeiloraPlan.statusError(0))
    }

    /** Engine config shape: SOCKS on the Veilora port → balancer over best + backups (FreeConfig parity). */
    @Test fun engineConfigBalancerShape() {
        val servers = VeiloraPlan.parseServers(sub)
        val ranked = VeiloraPlan.candidates(servers, "", "", "auto")
        val cfg = FreeConfigPlan.engineConfig(ranked.map { it.link }, VeiloraPlan.PORT)
        assertTrue(cfg.contains("\"port\":10893"))
        assertTrue(cfg.contains("\"balancerTag\":\"free\""))
        assertTrue(cfg.contains("\"xhttpSettings\""))
        assertTrue(cfg.contains("\"realitySettings\""))
        assertFalse(cfg.contains("\"tag\":\"TAG\""))
        assertFalse(cfg.contains("geoip:")); assertFalse(cfg.contains("geosite:"))
    }
}
