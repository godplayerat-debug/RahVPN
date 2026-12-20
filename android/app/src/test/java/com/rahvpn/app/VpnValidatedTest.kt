package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * 0.11.10 VALIDATED fix (owner: «connected, no internet» while RahVPN carries data). CI logcat on e745936: ConnectivityService
 * «TransactionTooLargeException ... notifyNetworkConnected» (321 KB API 36, 1.3 MB API 30) right after RAH_TUN_UP → NetworkMonitor
 * never ran on the VPN network → never VALIDATED. The VPN LinkProperties must stay small: ≤ RoutePlan.MAX_ROUTES route entries.
 */
class VpnValidatedTest {
    private fun src(n: String): String {
        val rel = "src/main/java/com/rahvpn/app/$n"
        return listOf(File(rel), File("app/$rel"), File("android/app/$rel")).first { it.exists() }.readText()
    }
    private fun sz(l: Int) = 1L shl (32 - l)
    private val priv = IranRoutes.PRIVATE.map { Cidr.parse(it) }

    /** ~2000 scattered ranges like geoip-ir (a few big blocks, many /22–/24), deterministic. */
    private fun fakeIran(): List<Pair<Long, Int>> {
        val out = ArrayList<Pair<Long, Int>>(); var x = 12345L
        fun rnd(): Long { x = (x * 6364136223846793005L + 1442695040888963407L); return (x ushr 33) }
        for (i in 0 until 2000) {
            val len = when (i % 50) { 0 -> 11 + (rnd() % 4).toInt(); in 1..8 -> 16 + (rnd() % 4).toInt(); else -> 20 + (rnd() % 5).toInt() }
            val a = (rnd() % (1L shl 32))
            val first = (a shr 24)
            if (first == 10L || first == 127L || first == 172L || first == 192L || first == 169L || first >= 224L || first == 0L) continue
            out.add(Cidr.parse("${Cidr.str(a)}/$len"))
        }
        return out
    }
    private fun inside(a: Long, e: Pair<Long, Int>) = a >= e.first && a < e.first + sz(e.second)

    @Test fun budgetIsSmall() {
        assertTrue("MAX_ROUTES must stay ≤ 300 (parcel ≈150 B/route)", RoutePlan.MAX_ROUTES in 50..300)
    }

    @Test fun routeEntriesWithinBudgetBothApis() {
        val ir = fakeIran()
        assertTrue(Cidr.minimal(ir).size > 1500)
        for (api33 in listOf(true, false)) {
            val p = RoutePlan.plan(priv, ir, api33)
            assertTrue("api33=$api33 entries=${p.entries}", p.entries <= RoutePlan.MAX_ROUTES)
            if (api33) assertEquals(1 + p.excluded.size, p.entries) else assertEquals(p.routes.size, p.entries)
            assertTrue("keeps Iranian blocks api33=$api33 kept=${p.irKept}", p.irKept >= if (api33) 200 else 30)
        }
    }

    @Test fun privateAlwaysDirectAndLargestIranFirst() {
        val ir = fakeIran()
        for (api33 in listOf(true, false)) {
            val p = RoutePlan.plan(priv, ir, api33)
            for (c in listOf("10.1.2.3", "172.19.0.2", "192.168.1.1", "169.254.1.1")) {
                val a = Cidr.parse("$c/32").first
                assertTrue("$c excluded api33=$api33", p.excluded.any { inside(a, it) })
                if (!api33) assertFalse("$c routed api33=$api33", p.routes.any { inside(a, it) })
            }
            // the biggest Iranian block is always direct
            val big = Cidr.minimal(ir).minByOrNull { it.second }!!
            assertTrue(p.excluded.any { inside(big.first, it) })
            assertTrue(p.irCover > 0.4)
        }
    }

    @Test fun neverExcludesForeignAddresses() {
        val ir = fakeIran(); val allowed = Cidr.minimal(priv + ir)
        for (api33 in listOf(true, false)) {
            val p = RoutePlan.plan(priv, ir, api33)
            for ((a, l) in p.excluded) assertTrue("${Cidr.str(a)}/$l", allowed.any { inside(a, it) && inside(a + sz(l) - 1, it) })
            if (!api33) {  // routes = everything not excluded (no hole outside the excluded set)
                val total = p.routes.sumOf { sz(it.second) } + p.excluded.sumOf { sz(it.second) }
                assertEquals(1L shl 32, total)
            }
        }
    }

    @Test fun smallListKeptWhole() {
        val ir = listOf("2.144.0.0/14", "5.0.0.0/8", "37.98.0.0/17").map { Cidr.parse(it) }
        val p = RoutePlan.plan(priv, ir, true)
        assertEquals(3, p.irKept); assertEquals(1.0, p.irCover, 1e-9)
    }

    @Test fun serviceUsesRoutePlan() {
        val s = src("IranRoutes.kt")
        val apply = s.substring(s.indexOf("fun apply(ctx: Context"), s.indexOf("object RoutePlan"))
        assertTrue(apply.contains("RoutePlan.plan(PRIVATE.map { Cidr.parse(it) }, ir.map { Cidr.parse(it) }, api33)"))
        assertTrue(apply.contains("for ((a, l) in p.excluded) b.excludeRoute"))
        assertTrue(apply.contains("for ((a, l) in p.routes) b.addRoute"))
        assertFalse(apply.contains("Cidr.complement(") || apply.contains("excludable(excl)"))
        assertTrue(src("RahVpnService.kt").contains("IranRoutes.apply(this, b,"))
    }

    @Test fun noBindToOwnVpnNetwork() {
        val s = src("RahVpnService.kt")
        assertFalse("EPERM: the app is excluded from its own VPN", s.contains("vpn.openConnection(") || s.contains("bindSocket(") || s.contains("bindProcessToNetwork("))
        assertTrue(s.contains("if ((vpn != null || !netTrace) && hevRunning && w.engineAlive) {"))
    }
}
