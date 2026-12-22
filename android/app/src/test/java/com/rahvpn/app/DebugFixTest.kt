package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** 0.11.6a android-debug: هر آزمون REPRO یک باگ است (بدون رفع شکست می‌خورد؛ android/ci/dbgmutants.sh). */
class DebugFixTest {
    private fun names(m: Mode, v6: Boolean = false, o: MethodOpts = MethodOpts()) = Plan.specs(m, v6, null, o).map { it.name }

    // ── «اتصال مستقیم» با راه خروج «مستقیم (بدون سرور)» = واقعاً بدون سرور (07d1fd2)؛ 0.11.9: باقی گزینه‌ها برگشتند (exit-prefs 55ee3f3) ──
    @Test fun directModeIsServerless() {
        for (v6 in listOf(false, true)) {
            val l = Plan.specs(Mode.Direct, v6, null, MethodOpts(directBranch = "direct"))
            assertEquals(listOf("direct-pure"), l.map { it.name })
            assertFalse(l[0].foreign); assertFalse(l[0].nat64); assertFalse(l[0].psiphon); assertTrue(l[0].pure)
            // «خودکار» (پیش‌فرض) همیشه مستقیم بی‌سرور را هم دارد
            assertEquals("direct-pure", Plan.specs(Mode.Direct, v6, null, MethodOpts(directBranch = "race")).first().name)
        }
    }
    @Test fun outlineRaceHasPureBranch() {
        assertEquals(listOf("outline-pure", "outline-nat64", "outline-psiphon"), names(Mode.Outline, true))
        assertEquals(listOf("outline-pure"), names(Mode.Outline, true, MethodOpts(outlineBranch = "direct")))
        assertEquals(10846, Plan.specs(Mode.Outline, false, null).first { it.name == "outline-pure" }.port)
    }
    @Test fun autoKeepsNat64AndPsiphonVariantsButNoPure() {
        val a = names(Mode.Auto, true)
        assertTrue("direct-nat64" in a && "direct-psiphon" in a && "outline-nat64" in a && "outline-psiphon" in a)
        assertFalse(a.any { it.endsWith("-pure") })
    }
    @Test fun directExitOptionsRestored() {
        // 0.11.9 (exit-prefs ویندوز Methods.DirectModeBranches): چهار گزینه، اولی (پیش‌فرض) «خودکار»، برچسب‌های صادق
        val d = Routes.sections(Mode.Direct).single()
        // 0.12.0 (free-route ویندوز، درخواست مالک ۲۰۲۶-۱۲-۲۲): پنجمین گزینه «از راه کانفیگ رایگان (با سرور)» — هرگز «مستقیم»
        // 0.12.1-opera (درخواست مالک ۲۰۲۶-۱۲-۲۲): ششمین گزینه «از راه Opera (با سرور)» — هرگز «مستقیم»
        assertEquals(listOf("race", "direct", "psiphon", "nat64", "free", "opera"), d.options.map { it.id })
        assertEquals(listOf("خودکار (پیشنهادی)", "مستقیم (بدون سرور)", "از راه Psiphon (با سرور)", "از راه NAT64 (دروازهٔ عمومی)", "از راه کانفیگ رایگان (با سرور)", "از راه Opera (با سرور)"), d.options.map { it.title })
        assertEquals("direct.region", d.regionKey)
        assertEquals("race", MethodOpts().directBranch)
        assertTrue(d.options.drop(1).none { it.title.contains("خودکار") } && !d.options[2].title.contains("بدون سرور") && !d.options[3].title.contains("بدون سرور") && !d.options[4].title.contains("مستقیم") && !d.options[5].title.contains("مستقیم"))
        assertEquals(listOf("race", "direct", "psiphon", "nat64", "free", "opera"), Routes.sections(Mode.Outline).single().options.map { it.id })
    }

    // ── موج‌های شروع «خودکار» (پورت 6f0d008) ──
    @Test fun autoStartsInWaves() {
        val s = Plan.specs(Mode.Auto, true, null)
        assertTrue(s.size >= 8)
        val d = StartPlan.delays(s); val by = s.map { it.name }.zip(d).toMap()
        assertEquals(0, by["psiphon"]); assertEquals(0, by["wg"]); assertEquals(0, by["masque"])
        assertTrue("at most 5 engines at second 0", d.count { it == 0 } <= 5)
        assertEquals(5, by["wg-nat64-de"]); assertEquals(5, by["warp-psiphon"]); assertEquals(5, by["wg-psiphon"])
        for (n in listOf("outline-nat64", "outline-psiphon", "direct-nat64", "direct-psiphon", "gool", "mim", "gool-classic", "psiphon-cdn")) assertEquals(n, 10, by[n])
        assertEquals(10, by["masque-h3"])   // تأخیر خود روش (۵) کمتر از موج نیست، موج بیشتر است
    }
    @Test fun ownDelayKeptAndManualNotStaggered() {
        val w = Plan.specs(Mode.WireGuard, true, null)
        assertEquals(w.map { it.delay }, StartPlan.delays(w))     // حالت دستی: مثل قبل
        val big = (1..9).map { Spec(Spec.Kind.Aether, "wg-nat64-x$it", "--wg", 10900 + it) } + Spec(Spec.Kind.Aether, "psiphon", "--psiphon-only", 10817, 20)
        assertEquals(20, StartPlan.delays(big).last())             // تأخیر خود روش کمتر نمی‌شود
        val noFast = (1..9).map { Spec(Spec.Kind.Aether, "gool$it", "--gool", 10900 + it) }
        assertTrue(StartPlan.delays(noFast).all { it == 0 })       // موج ۰ خالی: همه با هم (بی موج بیکار)
    }

    // ── «مهلت اتصال» (پورت ConnectWait ویندوز) ──
    @Test fun connectWaitSetting() {
        // 0.12.0 (conn-time ویندوز): + ۱۰ و ۱۵ ثانیه و «خودکار (حداقل ۱۰ ثانیه)» (‎-10) که پیش‌فرض است
        assertEquals(listOf(-10, 0, 10, 15, 30, 60, 90, 120, 180), ConnectWait.OPTIONS.toList())
        assertEquals(-10, ConnectWait.valid(45)); assertEquals(60, ConnectWait.valid(60)); assertEquals(0, ConnectWait.valid(0))
        assertEquals(90, ConnectWait.giveUpAt(Mode.Auto, -10)); assertEquals(240, ConnectWait.attemptCap(Mode.Auto, -10))
        assertEquals(90, ConnectWait.giveUpAt(Mode.Auto, 0)); assertEquals(180, ConnectWait.giveUpAt(Mode.Direct, 0)); assertEquals(150, ConnectWait.giveUpAt(Mode.Hybrid, 0))
        assertEquals(30, ConnectWait.giveUpAt(Mode.Outline, 30)); assertEquals(120, ConnectWait.giveUpAt(Mode.Auto, 120))
        assertEquals(240, ConnectWait.attemptCap(Mode.Auto, 30)); assertEquals(270, ConnectWait.attemptCap(Mode.Auto, 180))
    }

    // ── تأیید تونل: Psiphon بعد از TUN به سرور دیگری وصل شد (IP دیگر) ──
    @Test fun verifyAcceptsPsiphonReconnectedElsewhere() {
        assertTrue(VerifyRule.accept(false, true, false, true, "1.2.3.4", "5.6.7.8", "DE", false))
        assertTrue(VerifyRule.accept(false, true, true, true, "1.2.3.4", "5.6.7.8", "NL", false))   // outline-psiphon
        assertFalse(VerifyRule.accept(false, true, false, true, "1.2.3.4", "5.6.7.8", "IR", false))  // خروجی ایران: نه
        assertTrue(VerifyRule.accept(false, false, true, false, "2.2.2.2", "2.2.2.2", "IR", false))  // direct-pure: همان IP
        assertFalse(VerifyRule.accept(false, false, true, false, "2.2.2.2", "3.3.3.3", "IR", false))
        assertTrue(VerifyRule.accept(false, false, false, false, "9.9.9.9", "8.8.8.8", "US", true))   // WARP
        assertFalse(VerifyRule.accept(false, false, false, false, "9.9.9.9", "8.8.8.8", "US", false))
        assertTrue(VerifyRule.accept(true, false, true, false, "x", "y", "IR", false))
    }

    // ── پورت‌های جامانده (E108) ──
    @Test fun waitPortsFreeWaitsForRelease() {
        var calls = 0
        val busy = Ports.waitFree(listOf(1, 2), 2000, 10) { p -> calls++; p == 1 || calls > 6 }
        assertEquals(emptyList<Int>(), busy)
        assertEquals(listOf(2), Ports.waitFree(listOf(1, 2), 100, 10) { it == 1 })
        val s = java.net.ServerSocket(0, 1, java.net.InetAddress.getByName("127.0.0.1"))
        s.use { assertFalse(Ports.free(it.localPort)); assertEquals(listOf(it.localPort), Ports.waitFree(listOf(it.localPort), 300, 50)) }
    }

    // ── ترمیم اینترنت سیستم ──
    @Test fun repairReport() {
        val ok = RepairPlan.report(2, emptyList(), false, true, true)
        assertTrue(ok[0].startsWith("[E404]")); assertTrue(ok.last().contains("✓"))
        val bad = RepairPlan.report(0, listOf(10817), true, false, true)
        assertTrue(bad[0].startsWith("[E108]")); assertTrue(bad.any { it.contains("VPN") }); assertTrue(bad.last().startsWith("[E402]"))
        assertTrue(RepairPlan.report(0, emptyList(), false, false, false).last().contains("Wi-Fi"))
        for (p in listOf(10817, 10846, 10856, 10857, 10860, 10872, 10826, 10921)) assertTrue("$p", p in RepairPlan.PORTS)
    }

    // ── نگهبان (LinkHealth ویندوز) ──
    private fun s(x: Double) = (x * 1000).toLong()
    @Test fun probeTimeoutFollowsRtt() {
        val h = LinkHealth()
        assertEquals(4000, h.probeTimeoutMs)
        h.rtt(1300); assertEquals(7500, h.probeTimeoutMs)     // Psiphon ۱٫۳ ثانیه: ۴ ثانیهٔ ثابت قبلی E301 کاذب می‌داد
        h.rtt(-1); assertEquals(7500, h.probeTimeoutMs)
        h.rtt(5000); assertEquals(15000, h.probeTimeoutMs)
        val b = LinkHealth(); b.traffic(200_000, 0, 1.0); assertEquals(9000, b.probeTimeoutMs)
    }
    @Test fun deadTunnelIsRepaired() {
        val h = LinkHealth(); h.begin(false, 0)
        assertEquals(LinkHealth.Act.None, h.probe(false, s(0.0), true))
        assertEquals(LinkHealth.Act.ShowNoData, h.probe(false, s(1.5), true))
        assertEquals(LinkHealth.Act.RestartEngine, h.probe(false, s(6.0), true))
        assertEquals(LinkHealth.Act.None, h.probe(false, s(10.0), true))           // فاصلهٔ ۱۰ ثانیه
        assertEquals(LinkHealth.Act.RestartEngine, h.probe(false, s(16.0), true))
        assertEquals(LinkHealth.Act.None, h.probe(false, s(22.0), true))           // سقف ۲ بار
        assertEquals(LinkHealth.Act.Reconnect, h.probe(false, s(28.0), true))
        assertEquals(LinkHealth.Act.ShowOk, h.probe(true, s(30.0), true))
    }
    @Test fun psiphonRestartGapFollowsSetupTime() {
        val h = LinkHealth(); h.begin(false, 0, 30.0)     // Psiphon ۳۰ ثانیه برای وصل شدن
        assertEquals(50.0, h.restartGap, 0.01)
        h.probe(false, s(0.0), true); h.probe(false, s(1.5), true)
        assertEquals(LinkHealth.Act.RestartEngine, h.probe(false, s(6.0), true))
        assertEquals(LinkHealth.Act.None, h.probe(false, s(20.0), true))
        assertEquals(LinkHealth.Act.None, h.probe(false, s(40.0), true))   // ۲۸ ثانیه گذشته ولی فاصله ۵۰ ثانیه
        assertEquals(LinkHealth.Act.Reconnect, h.probe(false, s(57.0), true))
    }
    @Test fun trafficHidesFailedProbeAndNetDownWaits() {
        val h = LinkHealth(); h.begin(false, 0)
        h.traffic(200_000, 1000, 1.0)
        assertEquals(LinkHealth.Act.None, h.probe(false, s(0.0), true)); assertEquals(0, h.failCount)
        h.probe(false, s(1.0), false); h.probe(false, s(2.0), false)
        assertTrue(h.isNoData)
        assertEquals(LinkHealth.Act.None, h.probe(false, s(40.0), false))          // شبکه قطع: نه ترمیم نه مسابقه
        assertEquals(LinkHealth.Act.RestartEngine, h.probe(false, s(41.0), true))  // شبکه برگشت: فوراً موتور
    }
    @Test fun autoReconnectCapped() {
        val h = LinkHealth()
        assertTrue(h.takeAutoReconnect(0)); assertTrue(h.takeAutoReconnect(s(1.0))); assertTrue(h.takeAutoReconnect(s(2.0)))
        assertFalse(h.takeAutoReconnect(s(3.0))); assertTrue(h.autoReconnectAllowed(s(302.0)))
        assertEquals(listOf(2000, 4000, 8000, 10000, 10000), (0..4).map { LinkHealth.retryDelayMs(it) })
    }

    // ── Psiphon: پوشهٔ داده مشترک/گرم (اولین اتصال هر روش Psiphon از صفر فهرست سرور می‌گرفت) ──
    @Test fun psiphonDirsSharedAndSeeded() {
        assertEquals("warp-via-psiphon", PsiphonDirs.key("hybrid-warp-via-psiphon")); assertEquals("psiphon", PsiphonDirs.key("hybrid-up-psiphon"))
        assertEquals("wg-psiphon", PsiphonDirs.key("wg-psiphon"))
        val root = kotlin.io.path.createTempDirectory("rahid").toFile()
        try {
            assertEquals(null, PsiphonDirs.seedSource(root, "psiphon-cdn"))
            java.io.File(root, "psiphon/psiphon/ds").mkdirs(); java.io.File(root, "psiphon/psiphon/ds/psiphon.boltdb").writeText("servers")
            val src = PsiphonDirs.seedSource(root, "psiphon-cdn")!!
            val to = java.io.File(root, "psiphon-cdn/psiphon")
            assertTrue(PsiphonDirs.seed(src, to)); assertEquals("servers", java.io.File(to, "ds/psiphon.boltdb").readText())
            java.io.File(to, "ds/psiphon.boltdb").writeText("own")
            assertFalse(PsiphonDirs.seed(src, to)); assertEquals("own", java.io.File(to, "ds/psiphon.boltdb").readText())   // پوشهٔ موجود دست نمی‌خورد
            assertEquals("psiphon-cdn", PsiphonDirs.seedSource(root, "psiphon")!!.parentFile.name)                          // «psiphon» خودش از دیگری
        } finally { root.deleteRecursively() }
    }

    // ── 0.11.6a دور ۲ (پورت پایداری ویندوز 0.11.6) ──
    /** REPRO: هر اتصال دوبارهٔ خودکار LinkHealth تازه می‌سازد؛ سقف ۳ بار در ۵ دقیقه باید بین آن‌ها بماند (قبلاً هر ~۳۰ ثانیه بی‌پایان). */
    @Test fun autoReconnectCapSurvivesNewConnection() {
        val log = ReconnectLog()
        fun deadFor(start: Long): LinkHealth.Act {
            val h = LinkHealth(history = log); h.begin(true, start)   // اتصال تازه که بی‌داده شروع شد
            var last = LinkHealth.Act.None
            var t = start
            while (t <= start + s(40.0)) { val a = h.probe(false, t, true); if (a == LinkHealth.Act.Reconnect) return a; last = a; t += s(1.5) }
            return last
        }
        assertEquals(LinkHealth.Act.Reconnect, deadFor(0))
        assertEquals(LinkHealth.Act.Reconnect, deadFor(s(60.0)))
        assertEquals(LinkHealth.Act.Reconnect, deadFor(s(120.0)))
        assertTrue(deadFor(s(180.0)) != LinkHealth.Act.Reconnect)          // چهارمی در ۵ دقیقه: نه
        assertEquals(LinkHealth.Act.Reconnect, deadFor(s(320.0)))          // بعد از پنجره دوباره مجاز
        log.clear(); assertTrue(LinkHealth(history = log).autoReconnectAllowed(s(321.0)))
        assertEquals(6, LinkHealth.AUTO_RECONNECT_TRIES)
    }

    /** REPRO: خارجیِ دیررس فقط با تأخیر ≤ ۲ × بهترین + ۲۰۰ ms (ویندوز RaceJudge.ForeignClose)؛ خارجی = خروجی واقعی. */
    @Test fun foreignPreferenceTwoXPlus200() {
        assertTrue(ForeignPref.close(400, 100)); assertFalse(ForeignPref.close(401, 100))
        assertTrue(ForeignPref.close(1500, -1)); assertFalse(ForeignPref.close(-1, 100))
        assertTrue(ForeignPref.close(320, 60)); assertFalse(ForeignPref.close(1500, 60))  // Psiphon ۱٫۵ ث در برابر WARP ۶۰ ms
        assertTrue(ForeignPref.isForeign(false, "DE")); assertFalse(ForeignPref.isForeign(true, "IR"))
        assertTrue(ForeignPref.isForeign(true, "")); assertFalse(ForeignPref.isForeign(false, null))
    }

    /** REPRO: بستن موتورها رشتهٔ صدازننده (رشتهٔ اصلی سرویس = «قطع») را نگه نمی‌دارد و drain تا پایانش صبر می‌کند. */
    @Test fun disposerIsAsyncAndDrains() {
        val d = Disposer(); val done = java.util.concurrent.atomic.AtomicInteger(0)
        val t0 = System.nanoTime()
        d.post { Thread.sleep(400); done.incrementAndGet() }
        d.post { done.incrementAndGet() }
        assertTrue("post blocked", (System.nanoTime() - t0) / 1_000_000 < 150)
        assertEquals(0, done.get())
        assertTrue(d.drain(3000)); assertEquals(2, done.get()); assertEquals(0, d.pending)
        d.post { Thread.sleep(1000) }
        assertFalse(d.drain(100))                                          // سقف انتظار رعایت می‌شود
    }

    /** REPRO: موتور بسته‌شده تا ۳ بار در ۵ دقیقه دوباره اجرا می‌شود (قبلاً همان بار اول کل اتصال با E303 بسته می‌شد). */
    @Test fun deadEngineRespawnBudget() {
        val b = RespawnBudget()
        assertTrue(b.take(0)); assertTrue(b.take(s(10.0))); assertTrue(b.take(s(20.0)))
        assertFalse(b.take(s(30.0)))
        assertTrue(b.take(s(331.0)))
    }

    /** REPRO (ورکر: اندروید ۰ بار E102 در ۷۲ ساعت): شکست نهایی مسابقه با خلاصهٔ علت هر روش گزارش می‌شود. */
    @Test fun raceFailureSummary() {
        assertEquals("Auto: wg E120, psiphon ?, masque E502", RaceSummary.line("Auto", listOf("wg" to "[E120] دروازه", "psiphon" to null, "masque" to "[E502]")))
        assertEquals("E110", RaceSummary.codeOf("[E110] Outline: هیچ راهبردی")); assertEquals("?", RaceSummary.codeOf("موتور بسته شد"))
        assertEquals(240, RaceSummary.line("Auto", (1..50).map { "wg-nat64-fi$it" to "[E121]" }).length)
    }
}
