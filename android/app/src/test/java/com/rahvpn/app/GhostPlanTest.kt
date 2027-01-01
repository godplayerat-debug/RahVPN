package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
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
        assertEquals(listOf("auto", "wireguard", "reality-direct"),
            GhostPlan.TRANSPORT_OPTIONS.map { it.id })
        assertEquals("REALITY مستقیم (بدون واسط)", GhostPlan.TRANSPORT_OPTIONS.last().title)
        assertEquals(listOf("reality", "hysteria2", "wireguard"), GhostPlan.TRANSPORT_ORDER)
    }

    @Test fun normalizeAndOrder() {
        assertEquals("auto", GhostPlan.normalizeTransport(null)); assertEquals("auto", GhostPlan.normalizeTransport("  "))
        assertEquals("auto", GhostPlan.normalizeTransport("bogus"))
        assertEquals("auto", GhostPlan.normalizeTransport("hysteria2"))   // attempt-order only, not a preference option
        assertEquals("reality-direct", GhostPlan.normalizeTransport(" Reality-Direct "))
        assertEquals("wireguard", GhostPlan.normalizeTransport("WIREGUARD"))
        // 2026-12-29 item 5: hysteria2 (no xray core) is never attempted
        assertEquals(listOf("reality", "wireguard"), GhostPlan.transportOrderFor("auto"))
        assertEquals(listOf("reality", "wireguard"), GhostPlan.transportOrderFor(null))
        assertFalse(GhostPlan.buildable("hysteria2")); assertTrue(GhostPlan.buildable("reality"))
        assertEquals(listOf("reality"), GhostPlan.transportOrderFor("reality-direct"))
        assertEquals("auto", GhostPlan.normalizeTransport("amneziawg")); assertEquals(listOf("reality", "wireguard"), GhostPlan.transportOrderFor("amneziawg")); assertFalse(GhostPlan.buildable("amneziawg"))
    }

    @Test fun directAndUplink() {
        assertTrue(GhostPlan.isDirect("reality-direct")); assertTrue(GhostPlan.isDirect(" REALITY-DIRECT "))
        assertFalse(GhostPlan.isDirect("reality")); assertFalse(GhostPlan.isDirect("auto")); assertFalse(GhostPlan.isDirect(null))
        // REALITY-direct: only tunnel data is direct; API still rides the intermediate
        // (API is filtered directly in Iran — direct API died before any tunnel, 2026-12-28)
        assertEquals(10808, GhostPlan.apiUplinkFor("reality-direct", 10808))
        assertEquals(0, GhostPlan.tunnelUplinkFor("reality-direct", 10808))
        assertEquals(10808, GhostPlan.apiUplinkFor("auto", 10808)); assertEquals(10808, GhostPlan.tunnelUplinkFor("auto", 10808))
        assertEquals(10808, GhostPlan.apiUplinkFor(null, 10808)); assertEquals(10808, GhostPlan.tunnelUplinkFor(null, 10808))
        assertEquals(0, GhostPlan.apiUplinkFor("reality-direct", 0)); assertEquals(0, GhostPlan.tunnelUplinkFor("auto", 0))
        // uplink-ready wait failed: REALITY-direct tries the API direct once (Windows parity,
        // field 2026-12-30), other modes fail E191 with the API never called
        assertEquals(10808, GhostPlan.apiUplinkAfterWait("reality-direct", 10808, ready = true))
        assertEquals(0, GhostPlan.apiUplinkAfterWait("reality-direct", 10808, ready = false))
        assertEquals(-1, GhostPlan.apiUplinkAfterWait("auto", 10808, ready = false))
        assertEquals(-1, GhostPlan.apiUplinkAfterWait("reality", 10808, ready = false))
        assertEquals(10808, GhostPlan.apiUplinkAfterWait("auto", 10808, ready = true))
        assertEquals(0, GhostPlan.apiUplinkAfterWait("auto", 0, ready = false))
        // parallel race direct vs intermediate
        assertEquals(0, GhostPlan.apiRaceWinner(10897, directOk = true, uplinkOk = false, directFirst = true))
        assertEquals(10897, GhostPlan.apiRaceWinner(10897, directOk = false, uplinkOk = true, directFirst = false))
        assertEquals(0, GhostPlan.apiRaceWinner(10897, directOk = true, uplinkOk = true, directFirst = true))
        assertEquals(10897, GhostPlan.apiRaceWinner(10897, directOk = true, uplinkOk = true, directFirst = false))
        assertEquals(-1, GhostPlan.apiRaceWinner(10897, directOk = false, uplinkOk = false, directFirst = true))
        // cached server list fallback: fresh wins, cache only when fresh is empty
        val fresh = GhostPlan.parseServers(serversJson)
        assertEquals(fresh.map { it.id }, GhostPlan.chooseServers(fresh, null).map { it.id })
        assertEquals(fresh.map { it.id }, GhostPlan.chooseServers(emptyList(), serversJson).map { it.id })
        assertTrue(GhostPlan.chooseServers(emptyList(), null).isEmpty())
        assertTrue(GhostPlan.chooseServers(emptyList(), "{").isEmpty())
        // E191 text names the path actually used
        assertTrue(GhostPlan.apiDownText(direct = true, hasUplink = true).contains("از داخل واسط"))
        assertTrue(GhostPlan.apiDownText(direct = true, hasUplink = true).contains("تونل REALITY مستقیم"))
        assertTrue(GhostPlan.apiDownText(direct = true, hasUplink = false).contains("مستقیم جواب نداد"))
        assertFalse(GhostPlan.apiDownText(direct = true, hasUplink = false).contains("از داخل واسط جواب نداد"))
        assertTrue(GhostPlan.apiDownText(direct = false, hasUplink = true).contains("از داخل واسط"))
        // E191 uplink-ready: bounded growing backoff, precise not-ready text (API never called)
        assertEquals(4, GhostPlan.UPLINK_WAIT_DELAYS_MS.size); assertEquals(0, GhostPlan.UPLINK_WAIT_DELAYS_MS[0])
        assertTrue(GhostPlan.UPLINK_WAIT_DELAYS_MS.toList().zipWithNext().all { (a, b) -> b > a })
        assertTrue(GhostPlan.UPLINK_WAIT_DELAYS_MS.sum() +
            GhostPlan.UPLINK_WAIT_DELAYS_MS.size * GhostPlan.UPLINK_PROBE_TIMEOUT_MS <= GhostPlan.UPLINK_WAIT_BUDGET_MS)
        // field 2026-12-30: server probe must not be shorter than the uplink probe on the same slow path (0/3 measured)
        assertEquals(4000, GhostPlan.UPLINK_PROBE_TIMEOUT_MS); assertEquals(20000, GhostPlan.UPLINK_WAIT_BUDGET_MS)
        assertTrue(GhostPlan.PROBE_TIMEOUT_MS >= GhostPlan.UPLINK_PROBE_TIMEOUT_MS)
        assertTrue(GhostPlan.PROBE_BUDGET_MS >= GhostPlan.PROBE_TIMEOUT_MS && GhostPlan.PROBE_BUDGET_MS <= 5000)
        assertFalse(GhostPlan.probeWaitDone(0, 3, 3000, -1)); assertFalse(GhostPlan.probeWaitDone(1, 3, 3000, 2900))
        assertTrue(GhostPlan.probeWaitDone(1, 3, 3900, 2900)); assertTrue(GhostPlan.probeWaitDone(3, 3, 500, 400))
        assertTrue(GhostPlan.probeWaitDone(0, 3, GhostPlan.PROBE_BUDGET_MS.toLong(), -1))
        assertEquals(45000, GhostPlan.CONNECT_BUDGET_MS)
        assertTrue(GhostPlan.connectAttemptAllowed(44999)); assertFalse(GhostPlan.connectAttemptAllowed(45000))
        val notReady = GhostPlan.uplinkNotReadyText(10886, 4, 13500)
        assertTrue(notReady.contains("10886")); assertTrue(notReady.contains("API"))
        assertNotEquals(GhostPlan.apiDownText(direct = false, hasUplink = true), notReady)
    }

    @Test fun parseServers() {
        val l = GhostPlan.parseServers(serversJson)
        assertEquals(listOf(1, 2, 3, 9), l.map { it.id })   // not-allowed, unavailable, id 0, no-transport, amneziawg-only dropped
        assertEquals(listOf("hysteria2"), l[3].transports)
        assertEquals(100, l[3].load); assertEquals("JP", l[3].cc)   // missing load defaults, cc uppercased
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
        // Windows semantics: no AU REALITY → least-loaded REALITY elsewhere
        assertEquals(1, GhostPlan.pick(l, "AU")?.server?.id); assertEquals("reality", GhostPlan.pick(l, "AU")?.transport)
        // unknown country behaves like that fallback, not like an error
        assertEquals(1, GhostPlan.pick(l, "XX")?.server?.id)
    }

    @Test fun pickAutoNearestRegionNotSydney() {
        fun srv(id: Int, load: Int, cc: String) =
            GhostPlan.Server(id, load, cc, cc, "", listOf("reality"))
        val l = listOf(srv(1, 1, "AU"), srv(2, 50, "DE"), srv(3, 90, "TR"), srv(4, 5, "US"))
        assertEquals(3, GhostPlan.pick(l, "")?.server?.id)        // خودکار: نزدیک‌ترین منطقه (TR) حتی با بار بیشتر
        assertEquals(3, GhostPlan.pick(l, null)?.server?.id)
        assertEquals(3, GhostPlan.pick(l, "FAST")?.server?.id)    // بدون اندازه‌گیری: منطقه بعد بار (fallback)
        assertEquals(2, GhostPlan.pick(l.filter { it.cc != "TR" }, "")?.server?.id)  // بعد اروپا، نه AU/US
        assertEquals(4, GhostPlan.pick(l.filter { it.cc == "AU" || it.cc == "US" }, "")?.server?.id) // نبود نزدیک‌تر → آمریکا قبل اقیانوسیه
        assertEquals(1, GhostPlan.pick(l, "AU")?.server?.id)      // انتخاب صریح کشور دست نخورده
        assertEquals(3, GhostPlan.pick(l, "XX")?.server?.id)      // fallback کشور ناموجود هم نزدیک‌ترین
        assertEquals(0, GhostPlan.regionRank("tr")); assertEquals(1, GhostPlan.regionRank("DE"))
        assertEquals(4, GhostPlan.regionRank("AU")); assertEquals(4, GhostPlan.regionRank(null))
    }

    @Test fun pickAutoFastestBeatsLeastLoad() {
        fun srv(id: Int, load: Int, cc: String, ms: Int?) =
            GhostPlan.Server(id, load, cc, cc, "", listOf("reality"), latencyMs = ms)
        // same region: fastest measured wins over least-loaded (owner: servers are low-load already)
        val l = listOf(srv(1, 1, "TR", 800), srv(2, 90, "TR", 300), srv(3, 5, "DE", 50), srv(4, 1, "AU", 10))
        assertEquals(4, GhostPlan.pick(l, "")?.server?.id)         // auto: measured latency first — far AU 10ms beats near TR 300ms
        assertEquals(4, GhostPlan.pick(l, "FAST")?.server?.id)     // FAST: fastest anywhere, region ignored
        assertEquals(2, GhostPlan.pick(l, "TR")?.server?.id)       // explicit country: fastest inside it
        // probe failed everywhere (all unmeasured): load fallback inside nearest region
        val unmeasured = listOf(srv(1, 40, "TR", null), srv(2, 5, "TR", null), srv(3, 1, "DE", null))
        assertEquals(2, GhostPlan.pick(unmeasured, "")?.server?.id)
        assertEquals(2, GhostPlan.pick(unmeasured, "FAST")?.server?.id)   // unmeasured FAST: region, then load
        // measured beats unmeasured in the same region even when unmeasured is least-loaded
        val mixed = listOf(srv(1, 1, "TR", null), srv(2, 90, "TR", 900))
        assertEquals(2, GhostPlan.pick(mixed, "")?.server?.id)
        // candidates: ordered + bounded for probing
        assertEquals(listOf(4, 3, 2), GhostPlan.candidates(l, "", "auto", 3).map { it.server.id })
        // latency tie: nearest region wins; then load
        val tie = listOf(srv(1, 1, "AU", 100), srv(2, 90, "TR", 100), srv(3, 5, "DE", 100))
        assertEquals(2, GhostPlan.pick(tie, "")?.server?.id)
        assertEquals(listOf(2, 3, 1), GhostPlan.candidates(tie, "", "auto", 3).map { it.server.id })
        // probe set spreads across regions (cap 6): one per region before a second from any
        val many = listOf(srv(1, 1, "TR", null), srv(2, 2, "TR", null), srv(3, 3, "DE", null),
            srv(4, 4, "SG", null), srv(5, 5, "US", null), srv(6, 6, "AU", null), srv(7, 7, "DE", null))
        assertEquals(listOf(1, 3, 4, 5, 6, 2), GhostPlan.probeCandidates(many, "", "auto", 6).map { it.server.id })
        assertEquals(listOf(1, 2), GhostPlan.probeCandidates(many, "TR", "auto", 6).map { it.server.id })
        assertEquals(listOf(4, 3, 2, 1), GhostPlan.candidates(l, "FAST", "auto", 6).map { it.server.id })
        assertTrue(GhostPlan.candidates(l, "", "auto", 0).isEmpty())
        // latency/host parsed when the API provides them, absent = unmeasured/no host
        val parsed = GhostPlan.parseServers(
            """{"data":[{"id":7,"load":3,"name":"tr1","city":"Istanbul","country":{"code":"TR"},
               "allowed":true,"available":true,"latency_ms":123,"host":"tr1.example:443",
               "transports":[{"protocol":"reality","available":true}]}]}""")
        assertEquals(123, parsed[0].apiLatencyMs); assertNull(parsed[0].latencyMs); assertEquals("tr1.example", parsed[0].host)
        assertNull(GhostPlan.parseServers(serversJson)[0].apiLatencyMs)
        assertEquals("", GhostPlan.parseServers(serversJson)[0].host)
        // UI labels say fastest, not least-load
        val opts = GhostPlan.countryOptions(null)
        assertEquals("سریع‌ترین", opts[1].title)
        assertTrue(opts[0].desc.contains("سریع‌ترین")); assertFalse(opts[0].desc.contains("کم‌بار"))
        assertFalse(opts[1].desc.contains("کمترین بار"))
    }

    @Test fun pickTransportPref() {
        val l = GhostPlan.parseServers(serversJson)
        assertEquals(1, GhostPlan.pick(l, "", "wireguard")?.server?.id)          // auto: nearest region (DE) before SG, load is only a tiebreak
        assertEquals(1, GhostPlan.pick(l, "DE", "wireguard")?.server?.id)
        assertEquals(1, GhostPlan.pick(l, "AU", "amneziawg")?.server?.id) // removed mask pref normalizes to auto
        assertEquals(1, GhostPlan.pick(l, "", "reality-direct")?.server?.id)
        assertEquals("reality", GhostPlan.pick(l, "SG", "reality-direct")?.transport)
        assertEquals(3, GhostPlan.pick(l, "SG", "reality-direct")?.server?.id)
        assertEquals(2, GhostPlan.pick(l.filter { it.id == 2 }, "", "reality")?.server?.id)
        assertNull(GhostPlan.pick(l.filter { it.id == 2 }, "", "reality-direct"))
        assertNull(GhostPlan.pick(emptyList(), "")); assertNull(GhostPlan.pick(null, ""))
    }

    @Test fun countriesAndOptions() {
        val cs = GhostPlan.countries(serversJson)
        assertEquals(listOf("DE" to "Berlin", "JP" to "Tokyo", "SG" to "Singapore"), cs)
        assertTrue(GhostPlan.countriesOf(null).isEmpty())
        assertTrue(GhostPlan.countriesOf(listOf(GhostPlan.Server(1, 1, "x", "USA", "NYC", listOf("reality")))).isEmpty())
        assertTrue(GhostPlan.countriesOf(listOf(GhostPlan.Server(1, 1, "x", "12", "Nowhere", listOf("reality")))).isEmpty())
        assertEquals(listOf("", "FAST", "DE"), GhostPlan.countryOptions(listOf("12" to "X", "de" to "Berlin", "DE" to "Munich")).map { it.id })

        val dflt = GhostPlan.countryOptions(null)
        assertEquals(listOf("", "FAST"), dflt.map { it.id })        // 2026-12-29 item 5: no invented SG/AU before a list was read
        assertEquals(listOf("", "FAST"), GhostPlan.countryOptions(emptyList()).map { it.id })
        assertEquals("خودکار (پیشنهادی)", dflt[0].title)

        val opts = GhostPlan.countryOptions(cs)
        assertEquals(listOf("", "FAST", "DE", "JP", "SG"), opts.map { it.id })
        assertEquals("DE — Berlin", opts[2].title); assertEquals("فقط سرورهای Ghostunnel در DE", opts[2].desc)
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

    // ── 2026-12-29 owner items 5 + 7 ──
    private fun srv(id: Int, cc: String, vararg t: String, ms: Int? = null) = GhostPlan.Server(id, id, "s$id", cc, "", t.toList(), ms)

    @Test fun nextPickNeverRepeatsATriedPair() {
        // REPRO: the old loop kept servers with any untried transport and picked the preference transport again → reality on #1 four times
        val l = listOf(srv(1, "DE", "reality", "wireguard"), srv(2, "NL", "reality"), srv(3, "TR", "wireguard"))
        val tried = HashSet<String>(); val order = ArrayList<String>()
        repeat(4) { val p = GhostPlan.nextPick(l, "", "auto", tried) ?: return@repeat; val k = GhostPlan.tryKey(p.server, p.transport); assertTrue(k, tried.add(k)); order.add(k) }
        assertEquals(4, order.size); assertEquals(order.size, order.toSet().size)
        assertEquals("reality", order[0].substringAfter(':')); assertEquals("reality", order[1].substringAfter(':'))   // every REALITY server first
        assertEquals(3, GhostPlan.nextPick(l, "", "reality", setOf("1:reality", "2:reality"))?.server?.id)
        assertNull(GhostPlan.nextPick(l, "", "reality-direct", setOf("1:reality", "2:reality")))
    }

    @Test fun nextPickSkipsDeadServersUntilNothingElse() {
        val l = listOf(srv(1, "TR", "reality", ms = 10), srv(2, "DE", "reality", ms = 50))
        val dead = GhostPlan.DeadServers(); dead.mark(1, 1000)
        assertEquals(2, GhostPlan.nextPick(l, "", "auto", emptySet()) { dead.isDead(it, 1100) }?.server?.id)   // the dead fastest is skipped
        assertEquals(1, GhostPlan.nextPick(l, "", "auto", setOf("2:reality")) { dead.isDead(it, 1100) }?.server?.id) // only the dead one left
        assertEquals(1, GhostPlan.nextPick(l, "", "auto", emptySet()) { dead.isDead(it, 1000 + GhostPlan.DEAD_SEC) }?.server?.id) // expired
        assertEquals(600L, GhostPlan.DEAD_SEC)
        dead.mark(0, 1); assertFalse(dead.isDead(0, 1))
    }

    @Test fun hostFromRealityTransportAndQuotaStore() {
        val l = GhostPlan.parseServers("""{"data":[{"id":7,"load":3,"name":"tr1","country":{"code":"TR"},"allowed":true,"available":true,
            "transports":[{"protocol":"wireguard","endpoint":"9.9.9.9:51820"},{"protocol":"reality","available":true,"address":"tr1.example.net","port":443}]},
            {"id":8,"load":3,"name":"de1","country":{"code":"DE"},"allowed":true,"available":true,"transports":[{"protocol":"wireguard","endpoint":"[2001:db8::1]:51820"}]}]}""")
        assertEquals("tr1.example.net", l[0].host); assertEquals("2001:db8::1", l[1].host)
        assertEquals(Triple(5L, 10L, 99L), GhostPlan.parseQuotaStore(GhostPlan.quotaStoreText(5, 10, 99)))
        assertNull(GhostPlan.parseQuotaStore(null)); assertNull(GhostPlan.parseQuotaStore("1 0 3")); assertNull(GhostPlan.parseQuotaStore("x y z"))
        assertEquals(GhostPlan.quotaText("""{"limits":{"monthly_data_bytes":10737418240},"usage":{"data_used_bytes":2684354560}}"""), GhostPlan.quotaTextOf(2684354560, 10737418240))
    }

    @Test fun fixedUplinkE191FallsThroughOnceProbeStagesNamed() {
        assertTrue(GhostPlan.fallThroughFixedUplink("E191", false))
        assertFalse(GhostPlan.fallThroughFixedUplink("E191", true))
        assertFalse(GhostPlan.fallThroughFixedUplink("E188", false))
        assertFalse(GhostPlan.fallThroughFixedUplink(null, false))
        assertTrue(GhostPlan.probeStageText("socks").contains("SOCKS"))
        assertTrue(GhostPlan.probeStageText("timeout").contains("blackhole"))
        assertTrue(GhostPlan.probeStageText("reset").contains("reset"))
        assertTrue(GhostPlan.probeStageText("tls").contains("TLS"))
    }
}
