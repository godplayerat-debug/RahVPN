package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** بخش‌های ترجمه‌شده از ویندوز: بازه‌های IP، عیب‌یابی E301، نمایش تاخیر، وضعیت موتور، پرچم. */
class PortTest {
    private fun size(l: List<Pair<Long, Int>>) = l.sumOf { 1L shl (32 - it.second) }

    @Test fun complementOfOneRange() {
        val c = Cidr.complement(listOf(Cidr.parse("10.0.0.0/8")))
        assertEquals((1L shl 32) - (1L shl 24), size(c))
        assertFalse(c.any { Cidr.str(it.first) == "10.0.0.0" })
        assertEquals(listOf("0.0.0.0/5", "8.0.0.0/7", "11.0.0.0/8", "12.0.0.0/6", "16.0.0.0/4", "32.0.0.0/3", "64.0.0.0/2", "128.0.0.0/1"),
            c.map { "${Cidr.str(it.first)}/${it.second}" })
    }

    @Test fun complementOverlappingAndPrivate() {
        val ex = (IranRoutes.PRIVATE + listOf("2.144.0.0/14", "2.144.0.0/16", "5.0.0.0/8", "5.1.0.0/16")).map { Cidr.parse(it) }
        val c = Cidr.complement(ex)
        // هیچ بازهٔ خروجی با بازه‌های کنارگذاشته هم‌پوشانی ندارد و مجموع درست است
        fun inside(a: Long, e: Pair<Long, Int>) = a >= e.first && a < e.first + (1L shl (32 - e.second))
        for ((a, l) in c) for (e in ex) assertFalse(inside(a, e) || inside(e.first, a to l))
        val excluded = (1L shl 24) + (1L shl 20) + (1L shl 16) + (1L shl 16) + (1L shl 24) + (1L shl 18) + (1L shl 24)
        assertEquals((1L shl 32) - excluded, size(c))
        assertEquals("172.16.0.0", Cidr.str(Cidr.parse("172.19.5.1/12").first))
    }

    @Test fun dropDiagVerdict() {
        assertEquals(DropDiag.WIFI, DropDiag.verdict(false, null, null, true))
        assertEquals(DropDiag.WIFI, DropDiag.verdict(true, false, true, true))
        assertEquals(DropDiag.ISP, DropDiag.verdict(true, true, false, true))
        assertEquals(DropDiag.ENGINE, DropDiag.verdict(true, true, true, false))
        assertEquals(DropDiag.ROUTE, DropDiag.verdict(true, true, true, true))
        assertEquals(DropDiag.UNKNOWN, DropDiag.verdict(true, null, null, null))
    }

    @Test fun latencyFormat() {
        assertEquals("—", Latency.format(-1)); assertEquals("87 ms", Latency.format(87))
        assertEquals("1.5 s", Latency.format(1500)); assertEquals(">9.9 s", Latency.format(12000))
        assertEquals(40, Latency.best(listOf(-1, 90, 40))); assertEquals(-1, Latency.best(listOf(-1)))
    }

    @Test fun outlineStatsParse() {
        val s = OutlineStats.parse("ready=1 mode=hybrid gw=- conns=3 dns=x tls=y direct=1 warp=0 google=4 mem=2 wins=1/2/3")!!
        assertTrue(s.ready); assertEquals(1, s.hDirect); assertEquals(0, s.hWarp); assertEquals(4, s.hGoogle); assertEquals(2, s.mem); assertEquals(3L, s.conns)
        assertEquals(null, OutlineStats.parse("garbage"))
    }

    @Test fun flagEmoji() {
        assertEquals("\uD83C\uDDE9\uD83C\uDDEA", MainActivity.flag("DE")); assertEquals("", MainActivity.flag(null)); assertEquals("", MainActivity.flag("D1"))
    }
}
