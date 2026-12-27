package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** Ghostunnel pure logic (GhostPlan.kt), ported from Windows GhostPlan.cs. */
class GhostPlanTest {
    private val serversJson = """{"data":[
 {"id":1,"load":10,"name":"de1","city":"Berlin","country":{"code":"DE"},"allowed":true,"available":true,
  "transports":[{"protocol":"reality","available":true},{"protocol":"wireguard","available":true}]},
 {"id":2,"load":5,"name":"sg1","city":"Singapore","country":{"code":"SG"},"allowed":true,"available":true,
  "transports":[{"protocol":"wireguard","available":true}]},
 {"id":3,"load":20,"name":"sg2","city":"Singapore 2","country":{"code":"SG"},"allowed":true,"available":true,
  "transports":[{"protocol":"reality","available":true}]},
 {"id":4,"load":1,"name":"nl1","city":"Amsterdam","country":{"code":"NL"},"allowed":false,"available":true,
  "transports":[{"protocol":"reality","available":true}]},
 {"id":5,"load":2,"name":"fr1","city":"Paris","country":{"code":"FR"},"allowed":true,"available":false,
  "transports":[{"protocol":"reality","available":true}]},
 {"id":6,"load":30,"name":"au1","city":"Sydney","country":{"code":"AU"},"allowed":true,"available":true,
  "transports":[{"protocol":"openvpn","available":true},{"protocol":"reality","available":false},
                {"protocol":"amneziawg"},{"protocol":"amneziawg","available":true}]},
 {"id":0,"load":1,"name":"zero","city":"Nowhere","country":{"code":"DE"},"allowed":true,"available":true,
  "transports":[{"protocol":"reality","available":true}]},
 {"id":8,"load":1,"name":"none","city":"Nowhere","country":{"code":"DE"},"allowed":true,"available":true,"transports":[]},
 {"id":9,"name":"jp1","city":"Tokyo","country":{"code":"jp"},"allowed":true,"available":true,
  "transports":[{"protocol":"hysteria2","available":true}]}
]}"""

    @Test fun idsAndKeys() {
        assertEquals("ghost", GhostPlan.ID)
        assertEquals("ghost.country", GhostPlan.COUNTRY_KEY); assertEquals("ghost.transport", GhostPlan.TRANSPORT_KEY)
        assertEquals("", GhostPlan.AUTO_PICK); assertEquals("FAST", GhostPlan.FASTEST_PICK)
        assertEquals("reality-direct", GhostPlan.DIRECT_REALITY)
    }

    @Test fun transportOptions() {
        assertEquals(listOf("auto", "reality", "amneziawg", "wireguard", "reality-direct"),
            GhostPlan.TRANSPORT_OPTIONS.map { it.id })
        assertEquals("REALITY مستقیم (بدون واسط)", GhostPlan.TRANSPORT_OPTIONS.last().title)
        assertEquals(listOf("reality", "hysteria2", "amneziawg", "wireguard"), GhostPlan.TRANSPORT_ORDER)
    }

    @Test fun normalizeAndOrder() {
        assertEquals("auto", GhostPlan.normalizeTransport(null)); assertEquals("auto", GhostPlan.normalizeTransport("  "))
        assertEquals("auto", GhostPlan.normalizeTransport("bogus"))
        assertEquals("auto", GhostPlan.normalizeTransport("hysteria2"))   // attempt-order only, not a preference option
        assertEquals("reality-direct", GhostPlan.normalizeTransport(" Reality-Direct "))
        assertEquals("wireguard", GhostPlan.normalizeTransport("WIREGUARD"))
        assertEquals(GhostPlan.TRANSPORT_ORDER, GhostPlan.transportOrderFor("auto"))
        assertEquals(GhostPlan.TRANSPORT_ORDER, GhostPlan.transportOrderFor(null))
        assertEquals(listOf("reality"), GhostPlan.transportOrderFor("reality-direct"))
        assertEquals(listOf("amneziawg"), GhostPlan.transportOrderFor("amneziawg"))
    }

    @Test fun directAndUplink() {
        assertTrue(GhostPlan.isDirect("reality-direct")); assertTrue(GhostPlan.isDirect(" REALITY-DIRECT "))
        assertFalse(GhostPlan.isDirect("reality")); assertFalse(GhostPlan.isDirect("auto")); assertFalse(GhostPlan.isDirect(null))
        assertEquals(0, GhostPlan.uplinkFor("reality-direct", 10808))
        assertEquals(10808, GhostPlan.uplinkFor("auto", 10808)); assertEquals(10808, GhostPlan.uplinkFor(null, 10808))
        assertEquals(0, GhostPlan.uplinkFor("auto", 0))
    }

    @Test fun parseServers() {
        val l = GhostPlan.parseServers(serversJson)
        assertEquals(listOf(1, 2, 3, 6, 9), l.map { it.id })   // not-allowed, unavailable, id 0, no-transport dropped
        assertEquals(listOf("amneziawg"), l[3].transports)     // unknown + unavailable dropped, duplicate merged, missing "available" = true
        assertEquals(100, l[4].load); assertEquals("JP", l[4].cc)   // missing load defaults, cc uppercased
        assertEquals("Berlin", l[0].city); assertEquals(listOf("reality", "wireguard"), l[0].transports)
        assertTrue(GhostPlan.parseServers(null).isEmpty()); assertTrue(GhostPlan.parseServers("{").isEmpty())
        assertTrue(GhostPlan.parseServers("{}").isEmpty()); assertTrue(GhostPlan.parseServers("""{"data":{}}""").isEmpty())
    }

    @Test fun pickAutoFastestCountry() {
        val l = GhostPlan.parseServers(serversJson)
        // transport preference is the outer loop: REALITY (load 10) beats WireGuard-only SG (load 5)
        assertEquals(1, GhostPlan.pick(l, "")?.server?.id); assertEquals("reality", GhostPlan.pick(l, "")?.transport)
        assertEquals(1, GhostPlan.pick(l, "FAST")?.server?.id); assertEquals(1, GhostPlan.pick(l, null)?.server?.id)
        // chosen country beats lower load elsewhere
        assertEquals(3, GhostPlan.pick(l, "sg")?.server?.id); assertEquals(3, GhostPlan.pick(l, " SG ")?.server?.id)
        // Windows semantics: no AU REALITY → least-loaded REALITY elsewhere, before trying AU AmneziaWG
        assertEquals(1, GhostPlan.pick(l, "AU")?.server?.id); assertEquals("reality", GhostPlan.pick(l, "AU")?.transport)
        // unknown country behaves like that fallback, not like an error
        assertEquals(1, GhostPlan.pick(l, "XX")?.server?.id)
    }

    @Test fun pickTransportPref() {
        val l = GhostPlan.parseServers(serversJson)
        assertEquals(2, GhostPlan.pick(l, "", "wireguard")?.server?.id)          // least-loaded WireGuard
        assertEquals(1, GhostPlan.pick(l, "DE", "wireguard")?.server?.id)
        assertEquals(6, GhostPlan.pick(l, "AU", "amneziawg")?.server?.id)
        assertEquals(1, GhostPlan.pick(l, "", "reality-direct")?.server?.id)
        assertEquals("reality", GhostPlan.pick(l, "SG", "reality-direct")?.transport)
        assertEquals(3, GhostPlan.pick(l, "SG", "reality-direct")?.server?.id)
        assertNull(GhostPlan.pick(l.filter { it.id == 2 }, "", "reality"))      // no server for the only transport
        assertNull(GhostPlan.pick(emptyList(), "")); assertNull(GhostPlan.pick(null, ""))
    }

    @Test fun countriesAndOptions() {
        val cs = GhostPlan.countries(serversJson)
        assertEquals(listOf("AU" to "Sydney", "DE" to "Berlin", "JP" to "Tokyo", "SG" to "Singapore"), cs)
        assertTrue(GhostPlan.countriesOf(null).isEmpty())
        assertTrue(GhostPlan.countriesOf(listOf(GhostPlan.Server(1, 1, "x", "USA", "NYC", listOf("reality")))).isEmpty())

        val dflt = GhostPlan.countryOptions(null)
        assertEquals(listOf("", "FAST", "SG", "AU"), dflt.map { it.id })        // SG/AU until a server list arrives
        assertEquals(listOf("", "FAST", "SG", "AU"), GhostPlan.countryOptions(emptyList()).map { it.id })
        assertEquals("خودکار (پیشنهادی)", dflt[0].title); assertEquals("SG — Singapore", dflt[2].title)

        val opts = GhostPlan.countryOptions(cs)
        assertEquals(listOf("", "FAST", "AU", "DE", "JP", "SG"), opts.map { it.id })
        assertEquals("DE — Berlin", opts[3].title); assertEquals("فقط سرورهای Ghostunnel در DE", opts[3].desc)
        assertEquals("FR", GhostPlan.countryOptions(listOf("FR" to "")).last().title)   // no city → bare code
    }

    @Test fun quotaValues() {
        val q = GhostPlan.quotaValues("""{"limits":{"monthly_data_bytes":10737418240},"usage":{"data_used_bytes":2684354560}}""")
        assertEquals(2684354560L to 10737418240L, q)
        assertEquals(0L to 100L, GhostPlan.quotaValues("""{"limits":{"monthly_data_bytes":100}}"""))            // no usage yet
        assertEquals(0L to 100L, GhostPlan.quotaValues("""{"limits":{"monthly_data_bytes":100},"usage":{"data_used_bytes":-5}}"""))
        assertNull(GhostPlan.quotaValues("""{"limits":{"monthly_data_bytes":0},"usage":{"data_used_bytes":1}}"""))
        assertNull(GhostPlan.quotaValues("""{"usage":{"data_used_bytes":1}}"""))
        assertNull(GhostPlan.quotaValues(null)); assertNull(GhostPlan.quotaValues("{")); assertNull(GhostPlan.quotaValues("{}"))
    }

    @Test fun quotaText() {
        assertEquals("7.5 از 10 گیگابایت Ghostunnel مانده (مصرف 2.5 گیگابایت)",
            GhostPlan.quotaText("""{"limits":{"monthly_data_bytes":10737418240},"usage":{"data_used_bytes":2684354560}}"""))
        assertEquals("0 از 10 گیگابایت Ghostunnel مانده (مصرف 12 گیگابایت)",   // over-used: left clamps at 0
            GhostPlan.quotaText("""{"limits":{"monthly_data_bytes":10737418240},"usage":{"data_used_bytes":12884901888}}"""))
        assertNull(GhostPlan.quotaText("{}"))
    }
}
