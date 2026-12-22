package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * 0.12.0 اندروید (پورت 0.12.0-conn-time و 0.12.0-throttle ویندوز): «خودکار (حداقل ۱۰ ثانیه)» پیش‌فرض مهلت اتصال، ۱۰ و ۱۵ ثانیه،
 * کف انتخاب (PickNotBefore / HoldBeforePick)، کف مرحلهٔ ۱، برچسب «پیش‌فرض:» در منوها، پینگ «اندازه‌گیری نشد» و ستون PeerFallbackSec.
 */
class ConnTimeTest {
    private fun src(n: String): String { val rel = "src/main/java/com/rahvpn/app/$n"; return listOf(File(rel), File("app/$rel"), File("android/app/$rel")).first { it.exists() }.readText() }

    @Test fun connectWaitAutoMin10() {
        assertEquals(-10, ConnectWait.AUTO_MIN10); assertEquals("new default", ConnectWait.AUTO_MIN10, ConnectWait.DEFAULT)
        assertTrue("+10 and 15 s", 10 in ConnectWait.OPTIONS && 15 in ConnectWait.OPTIONS && ConnectWait.OPTIONS[0] == ConnectWait.AUTO_MIN10)
        assertEquals(listOf(10, 0, 0, 0), listOf(ConnectWait.minPickSec(-10), ConnectWait.minPickSec(0), ConnectWait.minPickSec(10), ConnectWait.minPickSec(30)))
        assertEquals("خودکار (حداقل ۱۰ ثانیه)", ConnectWait.title(-10))
        assertEquals("خودکار (۹۰ / ترکیبی ۱۵۰ / Outline و مستقیم ۱۸۰ ثانیه)", ConnectWait.title(0))
        assertEquals("15 ثانیه", ConnectWait.title(15))
        assertEquals("same caps as «automatic»", ConnectWait.giveUpAt(Mode.Hybrid, 0), ConnectWait.giveUpAt(Mode.Hybrid, -10))
        assertEquals(10, ConnectWait.giveUpAt(Mode.Auto, 10))
    }

    @Test fun defaultLabels() {
        assertEquals("پیش‌فرض: ", SettingLabel.DEFAULT_PREFIX)
        assertEquals("پیش‌فرض: خودکار (حداقل ۱۰ ثانیه)", ConnectWait.menuTitle(-10))
        assertEquals("only the default is marked", "30 ثانیه", ConnectWait.menuTitle(30))
        assertEquals(ConnectWait.title(0), ConnectWait.menuTitle(0))
        assertEquals("پیش‌فرض: اسکن کامل تا زمان تعیین‌شده", ScanKind.menuTitle(true)); assertEquals("اسکن سریع و اتصال سریع", ScanKind.menuTitle(false))
        assertEquals("x", SettingLabel.of("x", false))
        val m = src("MainActivity.kt")
        assertTrue("connect-wait menu", m.contains("ConnectWait.OPTIONS.map { ConnectWait.menuTitle(it) }") && m.contains("getInt(\"connectWait\", ConnectWait.DEFAULT)"))
        assertTrue("scan-kind menu", m.contains("ScanKind.OPTIONS.map { ScanKind.menuTitle(it) }"))
        assertTrue("scan-time menu", m.contains("SettingLabel.of(ScanLevel.of(it).title, it == ScanLevel.DEFAULT)"))
        val s = src("RahVpnService.kt")
        assertTrue("service: missing key = new defaults", s.contains("getInt(\"connectWait\", ConnectWait.DEFAULT)") && s.contains("ScanKind.parse(App.prefs(this).getString(\"scanKind\", null))"))
    }

    @Test fun pickNotBefore() {
        val q10 = RaceBudget.of(10, ConnectWait.AUTO_MIN10)
        assertEquals("«automatic (min 10 s)»: never before second 10", 10_000L, q10.pickNotBeforeMs)
        assertEquals(3_500L, q10.holdBeforePickMs(6_500)); assertEquals("a first connect after the floor = at once", 0L, q10.holdBeforePickMs(12_000))
        assertEquals(0L, RaceBudget.of(10, ConnectWait.AUTO).pickNotBeforeMs); assertEquals(0L, RaceBudget.of(10, 30).pickNotBeforeMs)
        assertEquals("full scan: the scan time itself", 29_500L, RaceBudget.of(30, ConnectWait.AUTO, true).pickNotBeforeMs)
        assertEquals("REPRO 14:33 full + 10 s picked at 6.5 s", 9_500L, RaceBudget.of(10, ConnectWait.AUTO, true).pickNotBeforeMs)
        assertEquals("full + min 10: the later floor", 10_000L, RaceBudget.of(10, ConnectWait.AUTO_MIN10, true).pickNotBeforeMs)
        assertEquals("full + unlimited: no floor", 0L, RaceBudget.of(0, ConnectWait.AUTO, true).pickNotBeforeMs)
        // phase 1 lasts until the pick floor minus the room phase 2 needs
        assertEquals(500L, q10.roomAfterPhase1Ms(1)); assertEquals(3_000L, q10.roomAfterPhase1Ms(2))
        assertEquals("one family: until the ping wait before second 10 (capped by the scan time)", 9_500L, q10.phase1EndMs(500, 1))
        assertEquals("two families: full phase 2 before second 10", 7_000L, q10.phase1EndMs(500, 2))
        assertEquals("no floor: the old quick phase 1", 3_000L, RaceBudget.of(10, ConnectWait.AUTO).phase1EndMs(500, 2))
        val q30 = RaceBudget.of(30, ConnectWait.AUTO_MIN10)
        assertEquals("floor below the quick end changes nothing", 11_000L, q30.phase1EndMs(8_000, 2))
        val e = src("Engines.kt")
        assertTrue("race holds the pick", e.contains("val hold = budget.holdBeforePickMs(el())") && Regex("if \\(winner != null && hold > 0 && !cancelled\\(\\)\\)").containsMatchIn(e))
    }

    @Test fun pingNotMeasured() {
        assertEquals(-2, RaceJudge.PING_NOT_MEASURED)
        assertEquals(120, RaceJudge.pingResult(true, 120)); assertEquals(-1, RaceJudge.pingResult(true, -1))
        assertEquals("still running = not measured, not «no answer»", RaceJudge.PING_NOT_MEASURED, RaceJudge.pingResult(false, -1))
        assertEquals("اندازه‌گیری نشد (وقت مرحلهٔ ۱ تمام بود)", RaceJudge.pingText(RaceJudge.PING_NOT_MEASURED))
        assertNull(RaceJudge.pingText(-1)); assertNull(RaceJudge.pingText(80))
        val j = RaceJudge(false, RaceBudget.of(30))
        val late = j.connected("masque-nat64-fi", true, 100).apply { ping = RaceJudge.PING_NOT_MEASURED }
        val wg = j.connected("wg", false, 200).apply { ping = 150 }
        assertEquals("sorted like an unknown ping", listOf(wg, late), j.pickFinalists(2))
        assertEquals(wg, j.pingWinner(listOf(late, wg)))
        val e = src("Engines.kt")
        assertTrue(e.contains("e.ping = RaceJudge.pingResult(f.isDone,") && e.contains("RaceJudge.pingText(it.ping) ?: Latency.format(it.ping)"))
    }

    @Test fun peerFallbackColumn() {
        assertEquals(listOf(3, 5, 8, 12), listOf(10, 20, 30, 0).map { ScanLevel.of(it).peerFallbackSec })
        val e = src("Engines.kt")
        assertTrue("engine on a scanned endpoint falls back by the table", e.contains("elapsedSec < (scans?.let { ScanLevel.of(it.totalSec).peerFallbackSec } ?: 8)"))
        assertTrue("checked in the connect loop", e.contains("if (dropPeerIfDue((System.currentTimeMillis() - spawnedAt) / 1000.0))"))
        assertTrue("forgets that key on this network", e.contains("BpbWarpScan.forget(up, cc) else BpbWarpScan.forget(up)") && e.contains("WarpscoutScan.forget(up, wk)"))
        assertTrue("back to the engine's own scan", e.contains("argv = np; onBpb = false; onWs = false"))
    }
}
