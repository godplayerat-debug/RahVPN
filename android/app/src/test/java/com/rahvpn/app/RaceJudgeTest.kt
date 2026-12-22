package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import kotlin.concurrent.thread

/**
 * 0.11.9 اندروید: مسابقهٔ دو مرحله‌ای (پورت tools/racetest/P.cs ویندوز، همان اعداد و همان REPROها).
 * REPRO: قبلاً روی اندروید اولین روش وصل‌شده برنده بود (با چند ثانیه فرصت به خروجی‌های خارجی)؛ این آزمون با آن منطق شکست می‌خورد.
 * زمان‌ها میلی‌ثانیه از «اتصال».
 */
class RaceJudgeTest {
    private fun rep(ms: Int, n: Int) = List(n) { ms }
    private fun s(sec: Double) = (sec * 1000).toLong()

    @Test fun reproFastestNotFirstConnected() {
        val j = RaceJudge(false)
        val slow = j.connected("gool", false, s(1.0)).apply { ping = 450 }
        val fast = j.connected("wg", false, s(6.0)).apply { ping = 90 }
        val mid = j.connected("masque", false, s(7.0)).apply { ping = 120 }
        assertEquals("phase1 lasts 9 s even when one method connects at 1 s", s(9.0), j.phase1EndMs)
        val f = j.pickFinalists()
        assertEquals("finalists = top 3 by ping", listOf(fast, mid, slow), f)
        j.scored(slow, rep(420, 12)); j.scored(fast, rep(110, 14)); j.scored(mid, rep(140, 13))
        assertTrue("REPRO winner is the fastest, not the first connected", j.winner(f) === fast)
    }

    @Test fun onePerFamily() {
        val j = RaceJudge(false)
        j.connected("wg", false, s(2.0)).ping = 300
        val b = j.connected("wg-nat64-de", true, s(3.0)).apply { ping = 80 }
        j.connected("wg-psiphon", true, s(4.0)).ping = 200
        j.connected("masque-h3", false, s(5.0)).ping = 250
        val e = j.connected("warp-psiphon", true, s(5.0)).apply { ping = 100 }
        val g = j.connected("psiphon-cdn", true, s(8.0)).apply { ping = 400 }
        j.connected("direct-pure", false, s(8.0)).ping = 500
        assertTrue(RaceJudge.family("wg-nat64-de") == "WireGuard" && RaceJudge.family("warp-psiphon") == "MASQUE" && RaceJudge.family("gool-classic") == "Gool" && RaceJudge.family("outline-psiphon") == "Outline")
        assertEquals("one best per family, then top 3", listOf(b, e, g), j.pickFinalists())
    }

    @Test fun phase1Timing() {
        val j = RaceJudge(false)
        assertNull("no phase1 end before any connect", j.phase1EndMs)
        j.connected("psiphon", true, s(12.0))
        assertEquals("late first connect → +3 s", s(15.0), j.phase1EndMs)
        val j2 = RaceJudge(false); j2.connected("psiphon", true, s(20.0))
        assertEquals("30 s budget: first connect after the 18 s phase-1 cap ends phase 1 at once", s(20.0), j2.phase1EndMs)
    }

    @Test fun stabilityAndScore() {
        val j = RaceJudge(false)
        val flaky = j.connected("wg", false, s(1.0)).apply { ping = 50 }
        val steady = j.connected("masque", false, s(2.0)).apply { ping = 70 }
        j.scored(flaky, listOf(60, -1, 55, -1, -1, 58, -1, -1)); j.scored(steady, rep(150, 10))
        assertTrue("flaky (<60% ok) is unstable", !flaky.stable && steady.stable)
        assertTrue("stable beats flaky", j.winner(listOf(flaky, steady)) === steady)
        val jit = RaceJudge.delayScore(listOf(100, 100, 100, 100, 100, 100, 100, 100, 100, 900))
        val calm = RaceJudge.delayScore(rep(160, 10))
        assertTrue("jitter is penalised", jit.median == 100 && jit.score > calm.score)
        assertTrue("one lost request costs more than a few ms", RaceJudge.delayScore(listOf(100, 100, 100, 100, 100, 100, 100, 100, 100, -1)).score > RaceJudge.delayScore(rep(120, 10)).score)
        assertTrue("no samples = unstable", RaceJudge.delayScore(emptyList()).score.isInfinite())
        // REPRO run 4 (0.11.4): one stalled request out of 4 is not a 250-point loss
        val k = RaceJudge(false)
        val wg = k.connected("wg-nat64-fi", true, s(3.0)).apply { ping = 268 }
        val ps = k.connected("psiphon", true, s(9.0)).apply { ping = 392 }
        k.scored(wg, listOf(159, 158, 161, -1)); k.scored(ps, rep(197, 11))
        assertTrue("one stalled of 4: no loss penalty", wg.score < 200 && k.winner(listOf(wg, ps)) === wg)
        assertTrue("loss still counts with >= 8 samples", RaceJudge.delayScore(listOf(100, 100, 100, 100, 100, 100, 100, -1)).score > 200)
    }

    @Test fun allUnstableBestPing() {
        val j = RaceJudge(false)
        val a = j.connected("wg", false, s(1.0)).apply { ping = 300 }
        val b = j.connected("masque", false, s(2.0)).apply { ping = 90 }
        j.scored(a, rep(-1, 4)); j.scored(b, rep(-1, 4))
        assertTrue(j.winner(listOf(a, b)) === b)
    }

    @Test fun foreignPreference() {
        val j = RaceJudge(true)
        val ir = j.connected("wg", false, s(1.0)).apply { ping = 60 }
        val fo = j.connected("wg-psiphon", true, s(3.0)).apply { ping = 200 }
        assertTrue("foreign variant competes as its own group", ir.group != fo.group)
        j.scored(ir, rep(100, 10)); j.scored(fo, rep(140, 10))
        assertTrue("auto: close foreign wins", j.winner(listOf(ir, fo)) === fo)
        j.scored(fo, rep(500, 10))
        assertTrue("auto: foreign 5x slower loses", j.winner(listOf(ir, fo)) === ir)
        val k = RaceJudge(false)
        val x = k.connected("wg", false, s(1.0)); val y = k.connected("wg-psiphon", true, s(2.0))
        k.scored(x, rep(100, 10)); k.scored(y, rep(140, 10))
        assertTrue("manual: no foreign bonus", k.winner(listOf(x, y)) === x)
        // REPRO 0.11.6: WireGuard IR (90) vs WARP+Psiphon DE (220): 2x+200 → foreign
        val m = RaceJudge(true)
        val ir2 = m.connected("wg", false, s(1.0)).apply { ping = 60 }
        val fo2 = m.connected("warp-psiphon", true, s(4.0)).apply { ping = 210 }
        m.scored(ir2, rep(90, 10), 256000, 300); m.scored(fo2, rep(220, 10), 256000, 600)
        assertTrue("REPRO 0.11.6: a reasonably close foreign exit beats a faster Iranian one", m.winner(listOf(ir2, fo2)) === fo2)
        // the best foreign always reaches phase 2 in auto
        val q = RaceJudge(true)
        val a = q.connected("wg", false, s(1.0)).apply { ping = 50 }
        val b = q.connected("masque", false, s(1.5)).apply { ping = 70 }
        q.connected("gool", false, s(2.0)).ping = 80
        val d = q.connected("psiphon", true, s(5.0)).apply { ping = 240 }
        val f = q.pickFinalists()
        assertTrue("best foreign reaches phase 2", f.size == 3 && d in f && a in f && b in f)
        val n = RaceJudge(false)
        val a2 = n.connected("wg", false, s(1.0)).apply { ping = 50 }; n.connected("masque", false, s(1.0)).ping = 70
        n.connected("gool", false, s(1.0)).ping = 80; val d2 = n.connected("psiphon", true, s(1.0)).apply { ping = 240 }
        assertFalse("manual mode: finalists by ping only", d2 in n.pickFinalists())
        assertTrue("pick without phase 2 still prefers a close foreign exit", q.pingWinner(listOf(a, d)) === d)
        val far = q.connected("psiphon-cdn", true, s(6.0)).apply { ping = 900 }
        assertTrue("a far foreign exit does not win", q.pingWinner(listOf(a, far)) === a)
        assertTrue("manual: best ping", n.pingWinner(listOf(a2, d2)) === a2)
        assertTrue("foreign from the real exit", ForeignPref.isForeign(false, "DE") && !ForeignPref.isForeign(true, "IR") && ForeignPref.isForeign(true, null) && !ForeignPref.isForeign(false, ""))
        assertTrue("2x+200", RaceJudge.foreignClose(400.0, 100.0) && !RaceJudge.foreignClose(401.0, 100.0) && !RaceJudge.foreignClose(Double.POSITIVE_INFINITY, 100.0))
    }

    @Test fun bandwidthAndTie() {
        val j = RaceJudge(false)
        val ps = j.connected("psiphon", true, s(2.0)).apply { ping = 150 }
        val wg = j.connected("wg", false, s(4.0)).apply { ping = 200 }
        j.scored(ps, rep(120, 14), 8L * 1024 * 4, 4000); j.scored(wg, rep(160, 14), 256000, 250)
        assertTrue("REPRO run 4 bandwidth: near-zero-bandwidth tunnel loses", j.winner(listOf(ps, wg)) === wg)
        assertTrue("bandwidth penalty scale", RaceJudge.bandwidthPenalty(256000, 250) < 100 && RaceJudge.bandwidthPenalty(0, 4000) == RaceJudge.BW_MAX_PENALTY && RaceJudge.bandwidthPenalty(-1, -1) == 0.0)
        val t = RaceJudge(false)
        val p2 = t.connected("psiphon", true, s(1.0), warp = false); val w2 = t.connected("wg", false, s(3.0), warp = true)
        t.scored(p2, rep(100, 12)); t.scored(w2, rep(108, 12))
        assertTrue("near-tie: WARP preferred", t.winner(listOf(p2, w2)) === w2)
        val k = RaceJudge(false)
        val a = k.connected("masque", false, s(5.0), true); val b = k.connected("wg", false, s(2.0), true)
        k.scored(a, rep(100, 12)); k.scored(b, rep(105, 12))
        assertTrue("near-tie: first connected preferred", k.winner(listOf(a, b)) === b)
        k.scored(b, rep(130, 12))
        assertTrue("not a tie (>10%): faster wins", k.winner(listOf(a, b)) === a)
    }

    @Test fun budgetNeverExceeded() {
        for (T in intArrayOf(10, 20, 30)) {
            val b = RaceBudget.of(T)
            var t = 0L
            while (t <= T * 1000 - 500) {
                for (f in 1..4) {
                    val e = b.phase1EndMs(t); val pl = b.after(e, f)
                    assertTrue("$T s: t=$t f=$f end=${e + pl.sumMs}", e + pl.sumMs <= T * 1000 - 500 && e >= t)
                }
                t += 50
            }
            assertTrue("$T s: connect deadline within the cap in every mode", Mode.values().all { b.connectDeadlineMs(it) <= T * 1000 - 500 })
            val mid = b.after(b.phase1EndMs((T * 150).toLong()), 3)
            assertTrue("$T s: early connect leaves time for delay + bandwidth", mid.phase2 && mid.delayMs >= 1000 && mid.bandwidthMs >= 1000)
            assertEquals(0L, b.leftMs(s(T + 5.0)))
            // REPRO E102: nothing at the cap is not a failure; first connect after it is picked at once
            assertTrue("$T s GiveUpAt = old per-mode waits", b.giveUpAtMs(Mode.Auto) == s(90.0) && b.giveUpAtMs(Mode.Hybrid) == s(150.0) && b.giveUpAtMs(Mode.Outline) == s(180.0) && b.giveUpAtMs(Mode.Direct) == s(180.0))
            val late = s(T + 7.0); val pe = b.phase1EndMs(late); val lp = b.after(pe, 3)
            assertTrue("$T s: late first connect ends phase 1 at once, no phase 2", pe == late && !lp.phase2 && lp.sumMs == 0L)
            assertTrue("phase1 cap inside total", b.phase1CapMs <= b.totalMs!! - RaceBudget.RESERVE_MS)
            // phase 2 only when the rest after the ping wait is at least MinPhase2 (no 0.2 s «tests»)
            val tight = b.after(T * 1000L - 500 - b.pingWaitMs - b.minPhase2Ms + 100, 3)
            assertTrue("$T s: too little left → no phase 2", !tight.phase2 && tight.delayMs == 0L && tight.bandwidthMs == 0L)
            assertTrue("$T s: one finalist → no phase 2", !b.after(0, 1).phase2)
        }
        val u = RaceBudget.of(0)
        assertTrue("unlimited: no overall cap", u.totalMs == null && u.leftMs(s(500.0)) == Long.MAX_VALUE)
        assertTrue("unlimited: old per-mode connect timeouts", u.connectDeadlineMs(Mode.Auto) == s(90.0) && u.connectDeadlineMs(Mode.Outline) == s(180.0) && u.connectDeadlineMs(Mode.Hybrid) == s(150.0))
        val pl = u.after(u.phase1EndMs(s(50.0)), 4)
        assertTrue("unlimited: every step has its own timeout", u.phase1EndMs(s(50.0)) == s(50.0) && pl.phase2 && pl.delayMs <= 6000 && pl.bandwidthMs <= 8000 && pl.pingWaitMs <= 2000)
        assertEquals(4, u.level.finalists)
        // 0.11.6 connect wait
        assertEquals("chosen connect wait 60 s caps auto", s(60.0), RaceBudget.of(30, 60).giveUpAtMs(Mode.Auto))
        assertEquals("connect wait 30 caps hybrid", s(30.0), RaceBudget.of(10, 30).giveUpAtMs(Mode.Hybrid))
        assertEquals(s(180.0), RaceBudget.of(10, 180).giveUpAtMs(Mode.Auto))
        assertTrue(RaceBudget.of(0, 60).giveUpAtMs(Mode.Auto) == s(60.0) && RaceBudget.of(0, 60).connectDeadlineMs(Mode.Auto) == s(60.0))
        assertEquals("invalid connect wait → default (0.12.0: «خودکار (حداقل ۱۰ ثانیه)»)", ConnectWait.AUTO_MIN10, RaceBudget.of(30, 7).connectWaitSec)
        assertTrue("scan level table", ScanLevel.of(10).finalists == 2 && ScanLevel.of(20).minPhase1Sec == 6.0 && ScanLevel.of(31).totalSec == 30 && ScanLevel.valid(15) == 30 && ScanLevel.valid(0) == 0)
    }

    @Test fun scanKindFull() {
        // 0.12.0 (conn-time ویندوز): پیش‌فرض اسکن کامل؛ «quick» ذخیره‌شده دست نمی‌خورد؛ نبود کلید / نامعتبر = پیش‌فرض
        assertTrue(ScanKind.DEFAULT && ScanKind.parse("full") && ScanKind.parse(" FULL ") && !ScanKind.parse("quick") && ScanKind.parse(null) && ScanKind.parse("x") && ScanKind.parse(ScanKind.format(true)) && !ScanKind.parse(ScanKind.format(false)))
        assertTrue(ScanKind.title(true) == "اسکن کامل تا زمان تعیین‌شده" && ScanKind.title(false) == "اسکن سریع و اتصال سریع")
        val quick = RaceBudget.of(30); val full = RaceBudget.of(30, 0, true)
        assertTrue("quick: 3 s after the first, min 9 s", quick.phase1EndMs(s(5.0)) == s(9.0) && quick.phase1EndMs(s(8.0)) == s(11.0))
        // 0.12.0-conn-time: دو خانواده = جای مرحلهٔ ۲ کامل پیش از زمان اسکن (20.5 ث)؛ یک خانواده = تا انتظار پینگ پیش از زمان اسکن (28 ث)
        assertEquals("REPRO full: phase 1 until total minus a full phase 2 (20.5 s)", s(20.5), full.phase1EndMs(s(5.0), 2))
        assertEquals("conn-time full, one family: until the ping wait before the scan time", s(28.0), full.phase1EndMs(s(5.0), 1))
        for (T in intArrayOf(10, 20, 30)) {
            val b = RaceBudget.of(T, 0, true)
            for (first in doubleArrayOf(0.5, 2.0, 5.0, 8.0)) {
                if (first >= T) continue
                val t1 = b.phase1EndMs(s(first), 2); val plan = b.after(t1, b.finalists)
                assertTrue("full $T/$first", t1 >= RaceBudget.of(T).phase1EndMs(s(first)) && t1 + plan.sumMs <= T * 1000 - 500 + 1 && (first * 1000 > t1 - 10 || plan.phase2))
            }
        }
        assertEquals("full unlimited: 60 s after the first", s(65.0), RaceBudget.of(0, 0, true).phase1EndMs(s(5.0)))
        assertTrue("full: 5 finalists, quick 3", full.finalists == 5 && quick.finalists == 3)
        val j = RaceJudge(false, full)
        for ((n, p) in listOf("wg" to 50, "masque" to 60, "gool" to 70, "psiphon" to 200, "direct-pure" to 80, "outline-pure" to 90)) j.connected(n, false, s(1.0)).ping = p
        assertEquals(5, j.pickFinalists().size)
    }

    // ── سنجش‌ها از داخل SOCKS ساختگی (CONNECT را فوراً تأیید می‌کند) به سرور HTTP محلی ──
    private fun server(handler: (Socket) -> Unit): ServerSocket {
        val ss = ServerSocket(0, 50, InetAddress.getLoopbackAddress())
        thread(isDaemon = true) { while (!ss.isClosed) { val c = try { ss.accept() } catch (_: Exception) { break }; thread(isDaemon = true) { try { c.use { handler(it) } } catch (_: Exception) { } } } }
        return ss
    }
    private fun readHead(i: java.io.InputStream): Boolean { var st = 0; while (true) { val b = i.read(); if (b < 0) return false; st = if (b == '\r'.code && st % 2 == 0 || b == '\n'.code && st % 2 == 1) st + 1 else 0; if (st == 4) return true } }
    private fun http(rttMs: Long, silent: Boolean) = server { c -> val i = c.getInputStream(); val o = c.getOutputStream()
        while (readHead(i)) { if (silent) { Thread.sleep(60_000); return@server }; Thread.sleep(rttMs); o.write("HTTP/1.1 204 No Content\r\nConnection: keep-alive\r\n\r\n".toByteArray()); o.flush() } }
    private fun bulk(bytes: Int, perSec: Int) = server { c -> if (!readHead(c.getInputStream())) return@server
        val o = c.getOutputStream(); o.write("HTTP/1.1 200 OK\r\nContent-Length: $bytes\r\nConnection: close\r\n\r\n".toByteArray())
        val chunk = maxOf(512, perSec / 20); var sent = 0; while (sent < bytes) { val k = minOf(chunk, bytes - sent); o.write(ByteArray(k)); o.flush(); sent += k; Thread.sleep(50) } }
    private fun socks(backend: Int) = server { c -> val i = c.getInputStream(); val o = c.getOutputStream(); val b = ByteArray(300)
        i.read(b, 0, 3); o.write(byteArrayOf(5, 0)); var n = 0; while (n < 4) n += i.read(b, n, 4 - n)
        var rest = when (b[3].toInt()) { 1 -> 6; 4 -> 18; else -> -1 }; if (rest < 0) { i.read(b, 0, 1); rest = b[0] + 2 }
        var g = 0; while (g < rest) g += i.read(b, g, rest - g)
        o.write(byteArrayOf(5, 0, 0, 1, 127, 0, 0, 1, 0, 0))
        Socket(InetAddress.getLoopbackAddress(), backend).use { up -> val t = thread(isDaemon = true) { try { up.getInputStream().copyTo(o) } catch (_: Exception) { } }; try { i.copyTo(up.getOutputStream()) } catch (_: Exception) { }; t.join(2000) } }

    @Test fun probesThroughSocks() {
        val h = http(80, false); val sp = socks(h.localPort)
        val p = RaceProbe.ping(sp.localPort, host = "127.0.0.1", port = 80)
        assertTrue("ping measures the backend answer, not the instant SOCKS reply ($p ms)", p >= 75)
        val d = RaceProbe.delayTest(sp.localPort, 1200, host = "x.test", tls = false, path = "/")
        assertTrue("delay test: keep-alive samples ≈ 80 ms ($d)", d.size >= 4 && d.all { it in 75..400 })
        val silent = http(0, true); val sp2 = socks(silent.localPort)
        val ds = RaceProbe.delayTest(sp2.localPort, 1500, host = "x.test", tls = false, path = "/", requestTimeoutMs = 400)
        assertTrue("silent backend: samples are -1 ($ds)", ds.isNotEmpty() && ds.all { it == -1 } && RaceJudge.delayScore(ds).score.isInfinite())
        val fast = bulk(256000, 2_000_000); val sf = socks(fast.localPort)
        val (fb, fms) = RaceProbe.bandwidth(sf.localPort, 3000, targets = listOf("x.test" to "/"), port = 80, tls = false)
        assertTrue("bandwidth: full 256 KB from a fast backend ($fb in $fms ms)", fb == 256000L && fms in 1..2500)
        val slow = bulk(256000, 20_000); val ssl = socks(slow.localPort)
        val (sb, sms) = RaceProbe.bandwidth(ssl.localPort, 1500, targets = listOf("x.test" to "/"), port = 80, tls = false)
        assertTrue("bandwidth: slow backend gives a partial count within the time limit ($sb in $sms ms)", sb in 1..100_000 && sms <= 2200)
        assertTrue("slow tunnel scores worse", RaceJudge.bandwidthPenalty(sb, sms) > RaceJudge.bandwidthPenalty(fb, fms))
        listOf(h, sp, silent, sp2, fast, sf, slow, ssl).forEach { it.close() }
    }

    private fun src(n: String): String {
        val rel = "src/main/java/com/rahvpn/app/$n"
        return listOf(File(rel), File("app/$rel"), File("android/app/$rel")).first { it.exists() }.readText()
    }

    /** مسابقهٔ اپ واقعاً از داور دو مرحله‌ای استفاده می‌کند (آزمون متن منبع؛ Candidate به اندروید وابسته است). */
    @Test fun raceWiring() {
        val e = src("Engines.kt")
        assertTrue("budget from settings", e.contains("val budget = RaceBudget(ScanLevel.of(scanSec), connectWait, fullScan)"))
        assertTrue("judge built", e.contains("val judge = RaceJudge(Plan.prefersForeign(mode, opts.directBranch), budget, RaceJudge.psiphonHandicap(mode, opts.directBranch))"))
        assertTrue("connect = judge entry by real exit + ping", e.contains("judge.connected(c.name, ForeignPref.isForeign(c.foreign, c.trace?.loc), el(), c.trace?.isWarp == true)") && e.contains("RaceProbe.ping(port, cancelled)"))
        assertTrue("phase 1 end from the judge", e.contains("val until = if (p1 != null && p1 < deadline) p1 else deadline"))
        assertTrue("no first-connected-wins", !e.contains("winner = c") && !e.contains("graceEnd"))
        assertTrue("finalists + phase 2", e.contains("val finalists = judge.pickFinalists()") && e.contains("RaceProbe.delayTest(p, dMs, stop) to RaceProbe.bandwidth(p, bMs, stop)") && e.contains("val w = judge.winner(finalists)!!"))
        assertTrue("no phase 2 → ping winner, only for one finalist or no time", e.contains("val pw = judge.pingWinner(finalists)!!") && e.contains("if (finalists.size == 1 || !plan.phase2) {"))
        assertTrue("give-up deadline", e.contains("val deadline = budget.giveUpAtMs(mode) + OperaPlan.extraSec(mode, opts) * 1000L; val selectBy = budget.connectDeadlineMs(mode)"))
        val s = src("RahVpnService.kt")
        assertTrue("settings passed to the race", s.contains("getInt(\"scanSec\", ScanLevel.DEFAULT)") && s.contains("ScanKind.parse(App.prefs(this).getString(\"scanKind\"") && s.contains("cancelled, wait, scanSec, fullScan)"))
        val m = src("MainActivity.kt")
        assertTrue("settings rows", m.contains("row(\"زمان اسکن\"") && m.contains("putInt(\"scanSec\", v)") && m.contains("row(\"نوع اتصال\"") && m.contains("putString(\"scanKind\", ScanKind.format(v))"))
    }

    // ── 0.11.6 exit-prefs (مورد ۵): در Direct و Outline خروجی خارجیِ همان خانواده بر خروجی ایران ترجیح دارد (۲ برابر + ۲۰۰) ──
    @Test fun familyForeignFirst() {
        val j = RaceJudge(true)
        val pure = j.connected("direct-pure", false, s(1.0)).apply { ping = 40 }
        val n64 = j.connected("direct-nat64", true, s(3.0)).apply { ping = 120 }
        j.connected("wg", false, s(1.0)).ping = 50; j.connected("masque", false, s(1.0)).ping = 55
        val f = j.pickFinalists(3)
        assertTrue("REPRO exit-prefs: Direct family sends its foreign exit, not the faster Iranian one, to phase 2", n64 in f && pure !in f)
        val k = RaceJudge(true)
        val op = k.connected("outline-pure", false, s(1.0)).apply { ping = 40 }; val ops = k.connected("outline-psiphon", true, s(4.0)).apply { ping = 250 }
        val kf = k.pickFinalists(3)
        assertTrue("REPRO exit-prefs: same for Outline", ops in kf && op !in kf)
        val m = RaceJudge(true)
        val mp = m.connected("direct-pure", false, s(1.0)).apply { ping = 40 }; m.connected("direct-nat64", true, s(3.0)).ping = 400
        assertTrue("a far foreign sibling (> 2x+200) does not push out the Iranian one", mp in m.pickFinalists(3))
        val q = RaceJudge(false)
        val qp = q.connected("direct-pure", false, s(1.0)).apply { ping = 40 }; q.connected("direct-nat64", true, s(3.0)).ping = 120
        assertTrue("no foreign preference: both stay (by ping)", qp in q.pickFinalists(3))
    }

    // ── 0.11.6 exit-prefs (مورد ۱): «راه خروج» خودکار در حالت مستقیم = همه با هم و ترجیح خروجی خارجی ──
    @Test fun directAutoPrefersForeign() {
        assertTrue("Auto always; Direct «خودکار» (race / unset); not Direct «مستقیم»/Psiphon or other modes",
            Plan.prefersForeign(Mode.Auto, "direct") && Plan.prefersForeign(Mode.Direct, "race") && Plan.prefersForeign(Mode.Direct, null) && Plan.prefersForeign(Mode.Direct, "")
                && !Plan.prefersForeign(Mode.Direct, "direct") && !Plan.prefersForeign(Mode.Direct, "psiphon") && !Plan.prefersForeign(Mode.Outline, "race") && !Plan.prefersForeign(Mode.WireGuard, "race"))
        val j = RaceJudge(Plan.prefersForeign(Mode.Direct, "race"))
        val pure = j.connected("direct-pure", false, s(1.0)).apply { ping = 40 }
        val n64 = j.connected("direct-nat64", true, s(3.0)).apply { ping = 110 }
        val f = j.pickFinalists()
        j.scored(pure, rep(80, 10)); j.scored(n64, rep(200, 10))
        assertTrue("REPRO exit-prefs: Direct «خودکار» picks the foreign exit (NAT64) over the faster Iranian one",
            j.winner(listOf(pure, n64)) === n64 && j.pingWinner(listOf(pure, n64)) === n64 && n64 in f)
        val a = src("App.kt")
        assertTrue("saved exit read from the real options (Methods.BRANCHES had no «direct»)", a.contains("Methods.find(Routes.EXIT, p.getString(\"outline.branch\", null)).id, Methods.find(Routes.DIRECT_EXIT, p.getString(\"direct.branch\", null)).id"))
    }

    // ── 0.11.6 exit-prefs (مورد ۲): «سایفون مستقیم» در مرحلهٔ ۱ با پینگ جریمه‌شده (۱٫۵ برابر + ۳۰۰) رتبه می‌گیرد ──
    @Test fun directPsiphonDemotedInPhase1() {
        assertTrue("only direct-psiphon is demoted", RaceJudge.unstable("direct-psiphon") && !RaceJudge.unstable("outline-psiphon") && !RaceJudge.unstable("psiphon") && !RaceJudge.unstable("direct-pure"))
        assertTrue("1.5x + 300; unknown/infinite untouched", RaceJudge.demote("direct-psiphon", 100.0) == 450.0 && RaceJudge.demote("wg", 100.0) == 100.0 && RaceJudge.demote("direct-psiphon", -1.0) == -1.0 && RaceJudge.demote("direct-psiphon", Double.POSITIVE_INFINITY).isInfinite())
        val k = RaceJudge(true)
        k.connected("wg", false, s(1.0)).ping = 60; k.connected("masque", false, s(1.0)).ping = 70
        val c = k.connected("direct-psiphon", true, s(2.0)).apply { ping = 90 }; val d = k.connected("psiphon", true, s(4.0)).apply { ping = 200 }
        val f = k.pickFinalists(3)
        assertTrue("REPRO exit-prefs: phase 1 ranks direct-psiphon by its demoted ping", d in f && c !in f)
        assertTrue("pick without phase 2: demoted too", k.pingWinner(listOf(c, d)) === d)
    }

    // ── 0.11.9 (0.11.9b): مرحلهٔ ۲ — «سایفون مستقیم» فقط با امتیاز دست‌کم ۶۰٪ بهتر از بهترین نامزد پایدار دیگر ──
    @Test fun directPsiphonPhase2Margin() {
        assertEquals(0.60, RaceJudge.PSIPHON_PHASE2_MARGIN, 0.0)
        val j = RaceJudge(true)
        val dp = j.connected("direct-psiphon", true, s(2.0)).apply { ping = 120 }
        val wg = j.connected("wg", false, s(1.0)).apply { ping = 60 }
        val ms = j.connected("masque", false, s(1.5)).apply { ping = 70 }
        val fin = listOf(dp, wg, ms)
        j.scored(wg, rep(200, 10)); j.scored(ms, rep(260, 10))
        j.scored(dp, rep(140, 10))   // ۳۰٪ بهتر
        assertTrue("phase-2 score is the raw score", dp.score == 140.0 && wg.score == 200.0)
        assertTrue("REPRO 0.11.9: 30% better loses (not rescued by the foreign preference)", j.winner(fin) === wg && j.psiphonHeldBack === dp)
        j.scored(dp, rep(100, 10))
        assertTrue("REPRO 0.11.9b: 50% better (won under the old 40% margin) now loses", j.winner(fin) === wg && j.psiphonHeldBack === dp)
        j.scored(dp, rep(60, 10))
        assertTrue("70% better wins", j.winner(fin) === dp && j.psiphonHeldBack == null)
        j.scored(dp, rep(80, 10))
        assertTrue("exactly 60% better wins", j.winner(fin) === dp)
        j.scored(dp, rep(85, 10))
        assertTrue("57.5% better loses", j.winner(fin) === wg)
        j.scored(dp, rep(400, 10)); j.scored(wg, rep(-1, 10)); j.scored(ms, emptyList(), 0, 2000)
        assertTrue("only healthy finalist is chosen", j.winner(fin) === dp && j.psiphonHeldBack == null)
        j.scored(ms, rep(500, 10)); j.scored(dp, rep(190, 10))
        assertTrue("margin vs the best healthy other (62% better than masque 500) wins", j.winner(fin) === dp)
        j.scored(dp, rep(280, 10))
        assertTrue("44% better → held back", j.winner(fin) === ms && j.psiphonHeldBack === dp)
        assertTrue("handicap only in automatic choice", !RaceJudge.psiphonHandicap(Mode.Direct, "psiphon") && RaceJudge.psiphonHandicap(Mode.Direct, "race") && RaceJudge.psiphonHandicap(Mode.Direct, null)
            && RaceJudge.psiphonHandicap(Mode.Auto, "psiphon") && RaceJudge.psiphonHandicap(Mode.Auto, "race") && RaceJudge.psiphonHandicap(Mode.Outline, "psiphon"))
        val u = RaceJudge(Plan.prefersForeign(Mode.Direct, "psiphon"), RaceBudget(), RaceJudge.psiphonHandicap(Mode.Direct, "psiphon"))
        val udp = u.connected("direct-psiphon", true, s(2.0)); val uo = u.connected("direct-pure", false, s(1.0))
        u.scored(udp, rep(140, 10)); u.scored(uo, rep(200, 10))
        assertTrue("user picked «از راه Psiphon (با سرور)»: no margin (30% better still wins)", u.winner(listOf(udp, uo)) === udp && u.psiphonHeldBack == null)
        val e = src("Engines.kt")
        assertTrue("app passes the handicap and logs the held-back method", e.contains("RaceJudge.psiphonHandicap(mode, opts.directBranch))") && e.contains("judge.psiphonHeldBack?.let { log("))
    }

    /**
     * سقف سخت (racetest ویندوز «hard cap guard»): سطری که حداقل/سقف مرحلهٔ ۱ آن از سقف کل بیشتر است (ویرایش آیندهٔ جدول) باز هم مرحلهٔ ۱ را
     * از Total − Reserve جلوتر نمی‌برد. (جهش phase1-no-hard-cap روی جدول فعلی زنده می‌ماند؛ این آزمون آن را می‌کشد.)
     */
    @Test fun phase1HardCapGuard() {
        val odd = RaceBudget(ScanLevel(10, 12.0, 3.0, 20.0, 2, 0.5, 1.2, 1.3, 0.8, "odd"))
        var t = 0L
        while (t <= 9500) { val e = odd.phase1EndMs(t); assertTrue("t=$t end=$e", e <= 9500 + 1 && e >= t - 1); t += 50 }
        assertTrue("every scan level keeps its phase-1 cap inside its total", intArrayOf(10, 20, 30).all { RaceBudget.of(it).phase1CapMs <= RaceBudget.of(it).totalMs!! - RaceBudget.RESERVE_MS })
    }
}
