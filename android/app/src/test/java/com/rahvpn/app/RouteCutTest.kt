package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * 0.11.9 fix (پورت بلوک «E301 route cut» از tools/stabtest و tools/racetest ویندوز، 54d2e05): وقتی عیب‌یابی E301 می‌گوید
 * «اینترنت داخلی و موتور سالم‌اند؛ مسیر خارج قطع است» (ROUTE)، نگهبان همان موتور را بی‌فایده دوباره اجرا نمی‌کند، به محض ۶ ثانیه بی‌داده
 * مسابقهٔ تازه می‌دهد و آن روش ۱۰ دقیقه روی همان شبکه کنار می‌رود. زمان‌ها میلی‌ثانیه.
 */
class RouteCutTest {
    private fun s(sec: Double) = (sec * 1000).toLong()

    /** آزمون‌ها هر ۱٫۵ ثانیه، همه ناموفق؛ داوری در verdictAt (منفی = هیچ). خروجی: «Act@t,…» و لحظهٔ Reconnect. */
    private fun seq(h: LinkHealth, verdictAt: Double, until: Double, from: Double = 0.0): Pair<String, Double> {
        val log = ArrayList<String>(); var recAt = -1.0; var fed = verdictAt < 0
        var t = from
        while (t <= until + 1e-9) {
            if (!fed && t >= verdictAt) {
                fed = true
                val v = h.routeCut(s(verdictAt)); if (v != LinkHealth.Act.None) log.add("$v@$verdictAt")
                if (v == LinkHealth.Act.Reconnect) { recAt = verdictAt; break }
            }
            val a = h.probe(false, s(t), true)
            if (a == LinkHealth.Act.RestartEngine || a == LinkHealth.Act.Reconnect) log.add("$a@$t")
            if (a == LinkHealth.Act.Reconnect) { recAt = t; break }
            t += 1.5
        }
        return log.joinToString(",") to recAt
    }

    @Test fun watchdogRouteCut() {
        val (old, oldRec) = seq(LinkHealth(), -1.0, 40.0)
        val h1 = LinkHealth()
        val (nw, rec1) = seq(h1, 5.0, 40.0)
        assertTrue("REPRO route cut: old watchdog restarts the same engine twice before a fresh race (~28 s): $old",
            old.split(',').count { it.startsWith("RestartEngine") } == 2 && oldRec >= LinkHealth.RECONNECT_AFTER_SEC)
        assertTrue("REPRO route cut: ROUTE verdict → fresh race as soon as the tunnel was 6 s without data, no engine restart: $nw",
            !nw.contains("RestartEngine") && rec1 >= LinkHealth.RESTART_AFTER_SEC && rec1 <= LinkHealth.RESTART_AFTER_SEC + 1.5 && h1.cutReconnect)
        val h3 = LinkHealth(); var t = 0.0; while (t <= 4.5) { h3.probe(false, s(t), true); t += 1.5 }
        assertEquals("routeCut itself returns Reconnect when already due", LinkHealth.Act.Reconnect, h3.routeCut(s(6.5))); assertTrue(h3.cutReconnect)
        // slow engine (Psiphon, setup 17 s → gap 30.5 s): one restart already ran; no second restart, no cut of the re-establish
        val h4 = LinkHealth(); h4.begin(true, s(0.0), 17.0)
        val (p4, rec4) = seq(h4, 9.0, 60.0, 1.5)
        assertTrue("route cut respects the restart gap of slow engines: $p4 rec=$rec4",
            p4.split(',').count { it.startsWith("RestartEngine") } == 1 && rec4 >= 6 + h4.restartGap - 1.5 && rec4 < 6 + h4.restartGap + 1.6)
        // auto-reconnect cap full: old behaviour (quick repair is the only repair left)
        val hist = ReconnectLog(); val h5 = LinkHealth(history = hist)
        for (i in 0 until LinkHealth.MAX_AUTO_RECONNECTS) h5.takeAutoReconnect(s(i.toDouble()))
        h5.begin(true, s(10.0))
        assertEquals(LinkHealth.Act.None, h5.routeCut(s(17.0)))
        assertEquals("cap full: quick repair as before", LinkHealth.Act.RestartEngine, h5.probe(false, s(17.5), true))
        val h6 = LinkHealth(); h6.probe(false, s(0.0), true); h6.probe(false, s(1.5), true); h6.probe(true, s(3.0), true)
        assertTrue("stale verdict (data already back) ignored", h6.routeCut(s(4.0)) == LinkHealth.Act.None && !h6.routeCutKnown)
        val h7 = LinkHealth(); h7.probe(false, s(0.0), true); h7.probe(false, s(1.5), true); h7.routeCut(s(3.0)); h7.probe(true, s(4.0), true)
        assertTrue("data back clears the verdict", seq(h7, -1.0, 40.0, 5.0).first.startsWith("RestartEngine"))
        val h8 = LinkHealth(); h8.probe(false, s(0.0), true); h8.probe(false, s(1.5), true); h8.routeCut(s(4.0)); h8.netChanged(false)
        val s8 = seq(h8, -1.0, 30.0, 6.0).first
        assertTrue("network change clears the verdict: $s8", s8.startsWith("RestartEngine@6.0,RestartEngine@") && !s8.split(',')[1].startsWith("Reconnect"))
        val h9 = LinkHealth(); val (s9, rec9) = seq(h9, -1.0, 40.0)
        assertTrue("no ROUTE verdict: unchanged sequence, not flagged", s9 == old && !h9.cutReconnect && rec9 == oldRec)
        val t10 = LinkHealth(); t10.probe(false, s(0.0), true); t10.probe(false, s(1.5), true); t10.routeCut(s(4.0)); t10.begin(false, s(10.0))
        assertTrue("a new tunnel starts without the old verdict", !t10.routeCutKnown && !t10.cutReconnect)
        val hn = LinkHealth(); hn.probe(false, s(0.0), true); hn.probe(false, s(1.5), true); hn.routeCut(s(3.0))
        assertEquals("network down clears it too", LinkHealth.Act.None, hn.probe(false, s(4.5), false)); assertFalse(hn.routeCutKnown)
    }

    @Test fun raceExclusion() {
        val auto = listOf("gool", "mim", "wg-nat64-de", "masque-nat64-de", "wg-nat64-fi", "masque-nat64-fi", "wg", "masque", "wg-psiphon", "psiphon")
        val book = RouteCuts()
        book.cut("wg-nat64-fi", "wifi-1", s(100.0))
        val f = RouteCuts.filter(auto, { it }, book.active("wifi-1", s(110.0)))
        fun race(names: List<String>): String {
            val j = RaceJudge(true)
            for (n in names) j.connected(n, n.contains("nat64") || n.contains("psiphon"), s(1.0)).ping = if (n == "wg-nat64-fi") 40 else if (n.startsWith("wg-nat64")) 90 else 150
            return j.pingWinner(j.pickFinalists())!!.name
        }
        assertEquals("REPRO: old race (all methods) picks the dead wg-nat64-fi again", "wg-nat64-fi", race(auto))
        assertTrue("REPRO: the reconnect race does not run wg-nat64-fi", "wg-nat64-fi" !in f.kept && race(f.kept) != "wg-nat64-fi" && f.skipped == listOf("wg-nat64-fi") && !f.allCut)
        assertTrue("only the cut method is left out", f.kept.size == auto.size - 1 && "wg-nat64-de" in f.kept && "masque-nat64-fi" in f.kept)
        assertTrue("cooldown 10 minutes", RouteCuts.COOLDOWN_SEC == 600L && "wg-nat64-fi" in book.active("wifi-1", s(100.0 + 599)) && "wg-nat64-fi" !in book.active("wifi-1", s(100.0 + 600)))
        val b2 = RouteCuts(); b2.cut("wg-nat64-fi", "wifi-1", 0)
        assertTrue("other network: not left out; unknown uplink = same network", "wg-nat64-fi" !in b2.active("mobile-2", s(5.0)) && "wg-nat64-fi" in b2.active(null, s(5.0)))
        val b3 = RouteCuts(); val only = listOf("wg-nat64-de", "wg-nat64-fi", "wg-nat64-uk"); only.forEach { b3.cut(it, null, 0) }
        val f3 = RouteCuts.filter(only, { it }, b3.active(null, s(1.0)))
        assertTrue("REPRO every method was cut → all run again", f3.kept == only && f3.allCut && f3.skipped.isEmpty())
        val f4 = RouteCuts.filter(listOf("hybrid"), { it }, setOf("hybrid"))
        assertTrue("single fixed method: no exclusion", f4.kept == listOf("hybrid") && f4.skipped.isEmpty() && !f4.allCut)
        val f5 = RouteCuts.filter(auto, { it }, emptySet())
        assertTrue("nothing cut → unchanged", f5.kept == auto && f5.skipped.isEmpty() && !f5.allCut)
        val b6 = RouteCuts(); b6.cut("wg", "w", 0); b6.clear()
        assertTrue(b6.active("w", s(1.0)).isEmpty())
    }

    @Test fun dropDiagVerdict() {
        val field = "عیب‌یابی E301: شبکه wlan0 وصل، دروازهٔ مودم 2 ms، اینترنت داخلی بیرون از تونل 43 ms، موتور روش 0 ms → " + DropDiag.explain(DropDiag.ROUTE)
        assertEquals("field line → ROUTE", DropDiag.ROUTE, DropDiag.verdictOf(field))
        for (v in listOf(DropDiag.WIFI, DropDiag.ISP, DropDiag.ENGINE, DropDiag.ROUTE)) assertEquals(v, DropDiag.verdictOf("x → " + DropDiag.explain(v)))
        assertEquals(DropDiag.UNKNOWN, DropDiag.verdictOf("عیب‌یابی E301: بیش از 4 ثانیه طول کشید و رها شد"))
        assertEquals(DropDiag.UNKNOWN, DropDiag.verdictOf(null))
        val got = java.util.concurrent.LinkedBlockingQueue<String>(); val lines = java.util.concurrent.LinkedBlockingQueue<String>()
        assertTrue(DropDiag.start(null, 1, { lines.put(it) }, run = { field }, verdict = { got.put(it) }))
        assertEquals("verdict delivered after the log line", DropDiag.ROUTE, got.poll(3, java.util.concurrent.TimeUnit.SECONDS)); assertEquals(field, lines.poll(1, java.util.concurrent.TimeUnit.SECONDS))
        Thread.sleep(100)
        assertTrue(DropDiag.start(null, 1, { }, run = { Thread.sleep(2000); field }, capMs = 200, verdict = { got.put(it) }))
        assertEquals("abandoned diagnosis → UNKNOWN", DropDiag.UNKNOWN, got.poll(3, java.util.concurrent.TimeUnit.SECONDS))
    }

    private fun src(n: String): String {
        val rel = "src/main/java/com/rahvpn/app/$n"
        return listOf(File(rel), File("app/$rel"), File("android/app/$rel")).first { it.exists() }.readText()
    }

    @Test fun wiring() {
        val s = src("RahVpnService.kt")
        assertTrue("verdict reaches the watchdog with its generation", s.contains("verdict = { v -> if (v == DropDiag.ROUTE && my == gen) { routeVerdict = my;"))
        assertTrue("applied on the watchdog thread", s.contains("if (routeVerdict == my) {") && s.contains("if (lh.routeCut(System.currentTimeMillis()) == LinkHealth.Act.Reconnect) { cutReconnect(w, mode, my, lh); return }"))
        assertTrue("every watchdog Reconnect checks cutReconnect", s.contains("if (lh.cutReconnect) { cutReconnect(w, mode, my, lh); return }"))
        assertTrue("method left out unless the race had one method", s.contains("if (Candidate.lastRaceSize > 1) {") && s.contains("RouteCuts.shared.cut(w.name, NetWatch.uplinkId(this), RouteCuts.now())") && s.contains("autoReconnect(this, mode)"))
        val e = src("Engines.kt")
        val iFor = e.indexOf("var all = forMode(ctx, mode, region, opts, v6)"); val iFilter = e.indexOf("RouteCuts.filter(all, { it.name }, RouteCuts.shared.active(NetWatch.uplinkId(ctx), RouteCuts.now()))")
        val iRun = e.indexOf("all.forEach { c -> thread(isDaemon = true, name = \"cand-\${c.name}\")")
        assertTrue("race filters before any engine starts ($iFor $iFilter $iRun)", iFor > 0 && iFilter > iFor && iRun > iFilter && e.contains("lastRaceSize = all.size"))
        // the filtered list is what the race runs (Windows: «all = RouteCuts.Filter(…)» in one statement; here f.kept is assigned back)
        val iKept = e.indexOf("all = f.kept", iFilter)
        assertTrue("race runs the kept candidates, not the unfiltered list ($iFilter $iKept $iRun)", iKept > iFilter && iKept < iRun)
    }
}
