package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** کاندیداهای هر حالت باید همان Candidate.For ویندوز (v0.12.0) باشند. */
class PlanTest {
    private fun names(m: Mode, v6: Boolean = false, o: MethodOpts = MethodOpts()) = Plan.specs(m, v6, null, o).map { it.name }

    @Test fun stabilitySettings() {
        assertEquals("thorough", StabilityPlan.DEFAULT_SCAN)
        assertEquals("aggressive", StabilityPlan.DEFAULT_OBFUSCATION)
        assertTrue(StabilityPlan.scalePool(100, "turbo") < StabilityPlan.scalePool(100, "balanced"))
        assertTrue(StabilityPlan.scalePool(100, "thorough") > StabilityPlan.scalePool(100, "balanced"))
        assertTrue(StabilityPlan.scan("ironclad").requireRealData)
        assertEquals(0, StabilityPlan.obf("off").junkPackets)
        assertTrue(StabilityPlan.obf("aggressive").junkPackets > StabilityPlan.obf("balanced").junkPackets)
        assertEquals(listOf("light"), StabilityPlan.retryOrder("light", false))
        assertEquals(4, StabilityPlan.retryOrder("light", true).size)
        // keepalive از/تا: default 8..12 random, equal = fixed, 1 allowed
        assertEquals(8.0, StabilityPlan.jitterSeconds({ 0.0 }, 8, 12), 0.001)
        assertEquals(10.0, StabilityPlan.jitterSeconds({ 0.5 }, 8, 12), 0.001)
        assertTrue(StabilityPlan.jitterSeconds({ 0.999999 }, 8, 12) < 12.01)
        assertEquals(1.0, StabilityPlan.jitterSeconds({ 0.9 }, 1, 1), 0.001)
        assertTrue(StabilityPlan.validRange(1, 1)); assertFalse(StabilityPlan.validRange(12, 8))
        assertEquals(8, StabilityPlan.engineFixedSeconds(true, 8, 12))
        assertEquals(0, StabilityPlan.engineFixedSeconds(false, 8, 12))
    }

    @Test fun escalationLadder() {
        assertEquals(Escalation.Stage.RestartOnce, Escalation.next(0, false))
        assertEquals(Escalation.Stage.FreshRace, Escalation.next(0, true))   // expired creds: no same-config restart
        assertEquals(Escalation.Stage.FreshRace, Escalation.next(1, false))
        assertEquals(2000L, Escalation.backoffMs(0)); assertEquals(60000L, Escalation.backoffMs(5))
        assertEquals(60000L, Escalation.backoffMs(100))
        assertTrue(Escalation.keepTrying(true, false)); assertFalse(Escalation.keepTrying(false, false))
        // watchdog: SOCKS green alone is not data when the TUN proof failed twice or the split proxy is dead
        assertTrue(Escalation.watchdogDataOk(true, true, 0))
        assertTrue(Escalation.watchdogDataOk(true, true, 1))
        assertFalse(Escalation.watchdogDataOk(true, true, 2))
        assertFalse(Escalation.watchdogDataOk(true, false, 0))
        assertFalse(Escalation.watchdogDataOk(false, true, 0))
        // speed S2: traffic-proves-alive (>=128 KB rx delta, capped, never while dead) + 15 s base while moving
        val st0 = longArrayOf(1, 100, 1, 100)
        assertTrue(Escalation.trafficProvesAlive(st0, longArrayOf(2, 200, 2, 100 + 128 * 1024), 0, 0))
        assertFalse(Escalation.trafficProvesAlive(st0, longArrayOf(2, 200, 2, 100 + 128 * 1024 - 1), 0, 0))
        assertFalse(Escalation.trafficProvesAlive(st0, longArrayOf(2, 200, 2, 999999), 1, 0))
        assertFalse(Escalation.trafficProvesAlive(st0, longArrayOf(2, 200, 2, 999999), 0, Escalation.MAX_TRAFFIC_SKIPS))
        assertFalse(Escalation.trafficProvesAlive(null, longArrayOf(2, 200, 2, 999999), 0, 0))
        assertEquals(15000, Escalation.watchdogIntervalMs(true, 0)); assertEquals(5000, Escalation.watchdogIntervalMs(false, 0))
        assertEquals(5000, Escalation.watchdogIntervalMs(true, 1))
        // axis4 flap window: 9 fails in last 12 = sustained death even with no 6-streak; 8 is not
        val flap = listOf(false, false, true, false, false, false, true, false, false, false, true, false)
        assertEquals(6, Escalation.reconnectStreak(1, flap))
        assertEquals(1, Escalation.reconnectStreak(1, flap.drop(1) + true))
        assertEquals(3, Escalation.reconnectStreak(3, listOf(true, true, true)))
        assertEquals(6, Escalation.reconnectStreak(6, listOf(true)))
        // axis4 RTT-scaled probe timeout (Windows LinkHealth parity): floor 4 s, cap 15 s
        assertEquals(4000, Escalation.probeTimeoutMs(-1))
        assertEquals(4000, Escalation.probeTimeoutMs(100))
        assertEquals(7500, Escalation.probeTimeoutMs(1300))
        assertEquals(15000, Escalation.probeTimeoutMs(10000))
        // axis4 wiring: watchdog uses the window, the RTT timeout, and proofs even when hev stats are blind
        val svc = (java.io.File("src/main/java/com/rahvpn/app/RahVpnService.kt").takeIf { it.exists() }
            ?: java.io.File("app/src/main/java/com/rahvpn/app/RahVpnService.kt")).readText()
        assertTrue(svc.contains("Escalation.reconnectStreak(dead, recentOk.toList())"))
        assertTrue(svc.contains("Escalation.probeTimeoutMs(lastRttMs)"))
        assertTrue(svc.contains("Escalation.trafficProvesAlive(lastStats, statsNow, dead, probeSkips)"))   // speed S2 wiring
        assertTrue(svc.contains("Escalation.watchdogIntervalMs(trafficMoved, dead)"))
        assertFalse(svc.contains("statsNow != null && idleCycles"))
        assertTrue(svc.contains("Candidate.freshScan = true   // axis4"))
    }

    @Test fun modeIndicesStable() {
        // smoke.sh و تنظیمات ذخیره‌شده اندیس‌ها را نگه می‌دارند؛ حالت تازه فقط به آخر
        assertEquals(listOf("Auto", "Foreign", "WireGuard", "Masque", "Psiphon", "Gool", "Direct", "Hybrid", "Tor", "Fenix", "Ghost", "Windscribe", "Proton", "FreeConfig", "Veilora", "SmartAi"), Mode.values().map { it.name })
        // saved-mode bounds: SmartAi (15) valid, Veilora hidden -> Auto, out-of-range -> Auto
        assertEquals(15, Plan.validModeIndex(15)); assertEquals(1, Plan.validModeIndex(14)) // Veilora hidden -> Foreign
        assertEquals(1, Plan.validModeIndex(16)); assertEquals(1, Plan.validModeIndex(-1))
        assertEquals(1, Plan.validModeIndex(0)); assertEquals(1, Plan.validModeIndex(5)) // Auto/Gool removed -> Foreign
        assertEquals(13, Plan.validModeIndex(13))
        // Outline removed: a stored old index migrates once (7 Outline -> Auto, 8..14 shift down, 0..6 unchanged)
        assertEquals(0, Plan.migrateModeIndex(7)); assertEquals(7, Plan.migrateModeIndex(8)); assertEquals(13, Plan.migrateModeIndex(14))
        assertEquals(6, Plan.migrateModeIndex(6)); assertEquals(0, Plan.migrateModeIndex(0))
    }

    /** باگ اندروید (قبل از 0.11.0): gool/mim/gool-classic در «خروجی غیرایرانی» بودند و خارجی حساب می‌شدند (ویندوز v0.10.6 آن‌ها را برداشت). */
    @Test fun foreignHasNoWarpInWarp() {
        val f = names(Mode.Foreign, v6 = true)
        assertFalse(f.any { it == "gool" || it == "mim" || it == "gool-classic" })
        assertTrue(Plan.specs(Mode.Auto, false, null).filter { it.name.startsWith("gool") || it.name == "mim" }.none { it.foreign })
    }

    /** باگ اندروید: «خروجی غیرایرانی» شاخه‌های WARP + Psiphon را نداشت (ویندوز دارد؛ وقتی NAT64 وصل نشد خروجی خارجی می‌دهند). */
    @Test fun foreignHasWarpPsiphon() {
        val f = names(Mode.Foreign)
        assertTrue("warp-psiphon" in f && "wg-psiphon" in f)
        assertFalse("psiphon" in f)
    }

    @Test fun goolMode() = assertEquals(listOf("gool", "mim", "gool-classic"), names(Mode.Gool))

    @Test fun directBranches() {
        assertEquals(listOf("direct-pure", "direct-psiphon"), names(Mode.Direct))          // pure بدون IPv6 هم هست
        assertEquals(listOf("direct-pure", "direct-nat64", "direct-psiphon"), names(Mode.Direct, v6 = true))
        assertEquals(listOf("direct-pure"), names(Mode.Direct, false, MethodOpts(directBranch = "direct")))
        assertFalse("direct-pure" in names(Mode.Auto, true))                              // Auto مثل ویندوز pure ندارد
        assertEquals(listOf("direct-nat64"), names(Mode.Direct, true, MethodOpts(directBranch = "nat64")))
        assertEquals(emptyList<String>(), names(Mode.Direct, false, MethodOpts(directBranch = "nat64")))
        val d = Plan.specs(Mode.Direct, true, null, MethodOpts(directStrategy = "tlsrec"))
        assertTrue(d.all { it.engineArgs == "-direct-strategy tlsrec" })
        assertTrue(d.filter { !it.pure }.all { it.foreign }); assertFalse(d.first { it.pure }.foreign)
        assertFalse(d.first { it.pure }.nat64); assertEquals(10856, d.first { it.pure }.port)
        // pure TUN: own IR exit accepted, foreign baseline exempt (own-exit method)
        val pure = d.first { it.pure }
        assertTrue(pure.tunAccepted("185.10.20.30", "IR", false, "185.10.20.30", "104.28.9.9"))
        assertFalse(pure.tunAccepted("104.28.9.9", "NL", false, "185.10.20.30", null))
        assertEquals(10852, d.first { it.name == "direct-psiphon" }.helperPort)
    }

    /** debug5a (1): «direct» pure (and free/ghost) must survive persistence — BRANCHES is the validation
     *  list in App.methodOpts and the UI list (Routes.EXIT); a missing id silently reverted to "race". */
    @Test fun directBranchSelectionPersists() {
        assertEquals(listOf("race", "direct", "psiphon", "nat64", "free", "ghost"), Methods.BRANCHES.map { it.id })
        assertEquals(Methods.BRANCHES.map { it.id }, Routes.EXIT.map { it.id })   // one list, no drift
        for (id in listOf("race", "direct", "psiphon", "nat64", "free", "ghost"))
            assertEquals(id, Methods.find(Methods.BRANCHES, id).id)   // saved value round-trips, never falls back
        assertEquals("race", Methods.find(Methods.BRANCHES, "bogus").id)
        assertEquals("race", Methods.find(Methods.BRANCHES, null).id)
        // every selectable exit actually builds its branch (no dead option)
        for (id in listOf("direct", "psiphon", "nat64", "free", "ghost"))
            assertEquals(1, Plan.specs(Mode.Direct, true, null, MethodOpts(directBranch = id)).size)
    }

    /** debug5a (2): Windows RaceJudge.PrefersForeign — Auto and Direct-race wait for a foreign exit;
     *  an explicit single exit never waits. Plus the pure branch's per-network -cf-cache file name. */
    @Test fun directRacePrefersForeignAndCfCache() {
        assertTrue(Plan.prefersForeign(Mode.Auto, "direct"))   // Auto ignores the saved exit (legacy branches)
        assertTrue(Plan.prefersForeign(Mode.Direct, "race"))
        assertTrue(Plan.prefersForeign(Mode.Direct, ""))
        assertTrue(Plan.prefersForeign(Mode.Direct, null))
        for (id in listOf("direct", "psiphon", "nat64", "free", "ghost"))
            assertFalse(Plan.prefersForeign(Mode.Direct, id))
        assertFalse(Plan.prefersForeign(Mode.Foreign, "race"))
        // auto style: default current; best = truly best, no foreign wait in Auto (Direct race unchanged)
        assertEquals("current", Plan.normalizeAutoStyle(null))
        assertEquals("current", Plan.normalizeAutoStyle("banana"))
        assertTrue(Plan.trulyBest(" BEST "))
        assertFalse(Plan.prefersForeign(Mode.Auto, "race", "best"))
        assertTrue(Plan.prefersForeign(Mode.Auto, "race", "current"))
        assertTrue(Plan.prefersForeign(Mode.Direct, "race", "best"))
        assertEquals(listOf("current", "best"), Plan.AUTO_STYLES.map { it.id })
        assertFalse(Plan.prefersForeign(Mode.Hybrid, "race"))
        // cf-cache: Windows BpbWarpScan.NetKey sanitising, default when unknown
        assertEquals("wlan0", Plan.cfNetKey("wlan0"))
        assertEquals("rmnetdata0", Plan.cfNetKey("rmnet_data0!")) // Windows NetKey drops _ and !
        assertEquals("default", Plan.cfNetKey(null)); assertEquals("default", Plan.cfNetKey(""))
        assertEquals("default", Plan.cfNetKey("!!!"))
        assertEquals(64, Plan.cfNetKey("a".repeat(100)).length)
        assertEquals("/id/direct-pure/cf-wlan0.txt", Plan.cfCacheFile("/id/direct-pure", "wlan0"))
        assertEquals("/id/direct-pure/cf-default.txt", Plan.cfCacheFile("/id/direct-pure", null))
        // wiring: pure helper gets -cf-cache, race waits via prefersForeign (Engines.kt source, like p1BudgetWiring)
        val src = (java.io.File("src/main/java/com/rahvpn/app/Engines.kt").takeIf { it.exists() }
            ?: java.io.File("app/src/main/java/com/rahvpn/app/Engines.kt")).readText()
        assertTrue(src.contains("if (spec.pure) listOf(\"-cf-cache\", Plan.cfCacheFile(id, NetWatch.uplinkId(ctx)))"))
        assertTrue(src.contains("!Plan.prefersForeign(mode, opts.directBranch, opts.autoStyle)"))
        assertFalse(src.contains("mode != Mode.Auto) winner = c"))
    }

    /** debug5a (3): Windows Direct free/ghost exits — only that branch, xray through the ByeDPI helper. */
    @Test fun directFreeGhostBranches() {
        val free = Plan.specs(Mode.Direct, true, null, MethodOpts(directBranch = "free")).single()
        assertEquals("direct-free", free.name); assertEquals(Spec.Kind.Rah, free.kind)
        assertEquals(10858, free.port); assertEquals(10878, free.helperPort)   // Windows ports
        assertTrue(free.freeBranch); assertFalse(free.ghostBranch); assertFalse(free.pure)
        assertTrue(free.foreign); assertFalse(free.nat64)   // exit is the free server, not NAT64
        val fu = free.upstream!!
        assertEquals(Spec.Kind.Wg, fu.kind); assertEquals("free", fu.source)
        assertEquals(10858, fu.port); assertEquals(10878, fu.helperPort)   // dialed through the helper
        val ghost = Plan.specs(Mode.Direct, false, null, MethodOpts(directBranch = "ghost")).single()
        assertEquals("direct-ghost", ghost.name); assertEquals(10859, ghost.port); assertEquals(10897, ghost.helperPort)
        assertTrue(ghost.ghostBranch); assertTrue(ghost.foreign); assertFalse(ghost.nat64)
        val gu = ghost.upstream!!
        assertEquals(Spec.Kind.Ghost, gu.kind); assertEquals(10859, gu.port); assertEquals(10897, gu.helperPort)
        // strategy choice reaches the helper like the other branches; Auto never races free/ghost branches
        assertEquals("-direct-strategy tlsrec",
            Plan.specs(Mode.Direct, true, null, MethodOpts(directBranch = "free", directStrategy = "tlsrec")).single().engineArgs)
        assertFalse(names(Mode.Auto, true).any { it == "direct-free" || it == "direct-ghost" })
        // TUN verdict: foreign exit required, exact winner IP (not the ported rotating-exit rule)
        assertTrue(free.tunAccepted("9.9.9.9", "NL", false, "9.9.9.9"))
        assertFalse(free.tunAccepted("9.9.9.9", "IR", false, "9.9.9.9"))
        assertFalse(ghost.tunAccepted("8.8.8.8", "NL", false, "9.9.9.9"))
        // wiring: helper-ready → upstream run, fixed ghost uplink, free dialVia (Engines.kt source)
        val src = (java.io.File("src/main/java/com/rahvpn/app/Engines.kt").takeIf { it.exists() }
            ?: java.io.File("app/src/main/java/com/rahvpn/app/Engines.kt")).readText()
        assertTrue(src.contains("if (spec.freeBranch || spec.ghostBranch)"))
        assertTrue(src.contains("val fixedUplink = spec.helperPort"))
        assertTrue(src.contains("FreeConfigPlan.engineConfig(ranked, port, dialVia)"))
        assertTrue(src.contains("!spec.freeBranch) listOf(\"-nat64\""))   // free helper: no NAT64 (Windows)
    }

    @Test fun hybridIsSingleEngine() {
        val h = Plan.specs(Mode.Hybrid, true, null)
        assertEquals(1, h.size); assertEquals(Spec.Kind.Hybrid, h[0].kind); assertFalse(h[0].foreign); assertEquals(10860, h[0].port)
        assertFalse("hybrid" in names(Mode.Auto, true))   // Hybrid در خودکار مسابقه نمی‌دهد
    }

    @Test fun autoRacesServerlessToo() {
        val a = names(Mode.Auto, v6 = true)
        assertTrue(listOf("direct-nat64", "direct-psiphon", "gool", "wg", "psiphon").all { it in a })
        assertFalse(a.any { it.startsWith("outline-") })   // Outline candidates removed from Auto
        assertFalse(names(Mode.Auto).any { it.contains("nat64") })   // بدون IPv6 هیچ روش NAT64
    }

    @Test fun deadlines() {
        assertEquals(180, Plan.deadline(Mode.Direct))
        assertEquals(150, Plan.deadline(Mode.Hybrid)); assertEquals(90, Plan.deadline(Mode.Gool))
        assertEquals(150, Plan.deadline(Mode.Masque)); assertEquals(150, Plan.deadline(Mode.Psiphon))   // تست میدانی: ۹۰ ثانیه برای این دو کم بود
        // Direct helper budgets: trace phase runs to the mode deadline (was capped at 150 even for Direct = 180)
        assertEquals(110, Plan.outlineReadyCapSec(false)); assertEquals(130, Plan.outlineReadyCapSec(true))
        assertEquals(180, Plan.outlineTraceCapSec(false)); assertEquals(150, Plan.outlineTraceCapSec(true))
        assertEquals(Plan.deadline(Mode.Direct), Plan.outlineTraceCapSec(false))
        assertEquals(Plan.deadline(Mode.Hybrid), Plan.outlineTraceCapSec(true))
        assertEquals(180, Plan.OUTLINE_PSIPHON_CAP_SEC)
    }

    // ── v0.11.0: راه خروج دستی هر حالت ──
    private fun o(vararg kv: Pair<String, String>) = MethodOpts(route = mapOf(*kv))

    /** باگ گوشی (Android 15): حالت MASQUE فقط دروازهٔ IPv4 را امتحان می‌کرد و هرگز وصل نمی‌شد؛ «خودکار» حالا NAT64 و WARP از داخل Psiphon را هم دارد. */
    @Test fun masqueAutoAlsoRacesNat64AndPsiphon() {
        val n = names(Mode.Masque, v6 = true)
        assertTrue(n.containsAll(listOf("masque", "masque-h3", "masque-nat64-de", "masque-nat64-fi", "masque-nat64-uk", "warp-via-psiphon")))
        assertFalse(names(Mode.Masque).any { it.contains("nat64") })   // بدون IPv6، NAT64 در خودکار نیست
        assertTrue("warp-via-psiphon" in names(Mode.WireGuard))
        assertTrue("wg-nat64-de" in names(Mode.WireGuard, v6 = true))
    }

    @Test fun warpRouteChoices() {
        assertEquals(listOf("wg"), names(Mode.WireGuard, true, o("wg.route" to "direct")))
        assertEquals(listOf("masque", "masque-h3"), names(Mode.Masque, true, o("masque.route" to "direct")))
        // انتخاب صریح NAT64 حتی بدون IPv6 اجرا می‌شود (هشدار E105 در لاگ)
        assertEquals(listOf("wg-nat64-de", "wg-nat64-fi", "wg-nat64-uk"), names(Mode.WireGuard, false, o("wg.route" to "nat64")))
        val m = Plan.specs(Mode.Masque, false, null, o("masque.route" to "nat64"))
        assertTrue(m.take(3).all { it.nat64 && it.args.startsWith("--masque --h2 --peer [") && it.args.endsWith(":443") })
        val p = Plan.specs(Mode.WireGuard, false, null, o("wg.route" to "psiphon", "wg.region" to "DE")).single()
        assertEquals("--masque --h2 --psiphon-reverse", p.args)   // WireGuard (UDP) از Psiphon (TCP) رد نمی‌شود → MASQUE h2
        assertTrue(p.reverse && p.psiphon && p.foreign); assertEquals("DE", p.region)
        // کشور فقط وقتی Psiphon انتخاب شده
        assertEquals(null, Plan.specs(Mode.WireGuard, false, null, o("wg.region" to "DE")).first { it.reverse }.region)
    }

    @Test fun directExitChoices() {
        val op = Plan.specs(Mode.Direct, true, null, MethodOpts(directBranch = "psiphon", route = mapOf("direct.region" to "NL")))
        assertEquals(listOf("direct-psiphon"), op.map { it.name }); assertEquals("NL", op[0].region)
        val race = Plan.specs(Mode.Direct, true, null, MethodOpts(route = mapOf("direct.region" to "NL")))
        assertTrue(race.all { it.region == null })
        assertEquals(listOf("direct-nat64"), names(Mode.Direct, true, MethodOpts(directBranch = "nat64")))
        assertEquals(null, Plan.specs(Mode.Auto, true, null, MethodOpts(directBranch = "psiphon", route = mapOf("direct.region" to "NL"))).first { it.name == "direct-psiphon" }.region)
    }

    @Test fun hybridSections() {
        val d = Plan.hybrid(false, MethodOpts())
        assertEquals(listOf("hybrid-wg", "hybrid-masque"), d.warps.map { it.name }); assertEquals(null, d.upstream)   // پیش‌فرض = رفتار قبلی
        assertEquals(listOf(10864, 10866, 10868), Plan.hybrid(true, MethodOpts()).warps.map { it.port })               // خودکار + IPv6: WireGuard روی NAT64
        assertEquals(2, Plan.hybrid(true, o("hybrid.warp" to "direct")).warps.size)
        // NAT64 هیبرید: هر سه دروازه WireGuard (MASQUE روی NAT64 وصل نمی‌شود)، پورت‌های 10864/66/68
        val hn = Plan.hybrid(false, o("hybrid.warp" to "nat64")).warps
        assertEquals(listOf("hybrid-wg-nat64-de", "hybrid-wg-nat64-fi", "hybrid-wg-nat64-uk"), hn.map { it.name })
        assertEquals(listOf(10864, 10866, 10868), hn.map { it.port })
        assertTrue(hn.all { it.nat64 && it.args.startsWith("--wg --peer [") && it.args.endsWith(":2408") })
        // خودکار+IPv6: همتای NAT64 از دروازهٔ fi است (سریع‌ترین در تست میدانی)
        val autoNat = Plan.hybrid(true, MethodOpts()).warps.first { it.name == "hybrid-wg-nat64" }
        assertTrue(autoNat.args.contains(Methods.NAT64_PREFIXES[1].second))
        val ps = Plan.hybrid(false, o("hybrid.warp" to "psiphon", "hybrid.warpRegion" to "SE")).warps.single()
        assertTrue(ps.reverse); assertEquals("SE", ps.region)
        val n = Plan.hybrid(true, o("hybrid.direct" to "nat64")).upstream!!
        assertEquals(Spec.Kind.Rah, n.kind); assertTrue(n.nat64); assertEquals(10870, n.port)
        assertEquals("-direct-strategy auto", n.engineArgs)   // Hybrid NAT64 upstream is Direct/ByeDPI, never -mode outline
        val u = Plan.hybrid(true, o("hybrid.direct" to "psiphon", "hybrid.directRegion" to "DE")).upstream!!
        assertEquals("--psiphon-only", u.args); assertEquals("DE", u.region); assertEquals(10872, u.port)
        assertEquals(null, Plan.hybrid(true, o("hybrid.direct" to "direct")).upstream)
    }

    @Test fun sectionsAndPersistence() {
        assertEquals(listOf("hybrid.warp", "hybrid.direct"), Routes.sections(Mode.Hybrid).map { it.key })
        val keys = Routes.ALL.flatMap { listOfNotNull(it.key, it.regionKey) }
        assertEquals(keys.size, keys.toSet().size)
        assertTrue(Routes.sections(Mode.Auto).isEmpty() && Routes.sections(Mode.Psiphon).isEmpty())
        val x = MethodOpts().with("masque.route", "nat64").with("direct.branch", "psiphon").with("direct.region", "FR")
        assertEquals("nat64", x.pick("masque.route")); assertEquals("psiphon", x.directBranch); assertEquals("FR", x.region("direct.region"))
        assertEquals("auto", MethodOpts().pick("wg.route")); assertEquals("auto", MethodOpts(route = mapOf("wg.route" to "bogus")).pick("wg.route"))
        assertEquals(null, MethodOpts(route = mapOf("wg.region" to "")).region("wg.region"))
    }

    /** لاگ واقعی aether 2.4.0 → کد خطا (aether با دروازهٔ بسته خارج نمی‌شود؛ علت باید از لاگ بیاید). */
    @Test fun warpDiagFromAetherLog() {
        val base = listOf("INFO  aether] [+] loaded existing masque identity from ./am.toml", "INFO  aether] [+] identity ready: device=x")
        assertEquals(Err.WarpTunnelBlocked, Plan.warpDiag(base + "INFO  aether] [-] MASQUE tunnel ended: other: [masque] tunnel startup timed out after 30s; reconnecting")?.first)
        assertEquals(Err.WarpNoGateway, Plan.warpDiag(base + "INFO  aether::prober] [*] scan mode=turbo ip=ipv4 candidates=2079 budget=45s")?.first)
        assertEquals(Err.WarpRegister, Plan.warpDiag(listOf("[+] no masque identity found; provisioning dedicated masque account", "[+] enrolling MASQUE key for device 1"))?.first)
        assertEquals(Err.WarpNoData, Plan.warpDiag(base + "[+] socks5 server listening on 127.0.0.1:10812")?.first)
        assertEquals(null, Plan.warpDiag(emptyList()))
        // axis6: identity with no scan line (fixed --peer NAT64 / quick-reconnect) must not claim a scan ran
        val noScan = Plan.warpDiag(base)
        assertEquals(Err.WarpNoGateway, noScan?.first); assertTrue(noScan!!.second.contains("scan-line=missing"))
    }

    /** هر حالت ۰٫۱۳ یک کاندیدای تنها با موتور و پورت خودش دارد (پورت‌ها همان ویندوز) و خروجی‌اش خارجی است. */
    @Test fun portedDirectSpecs() {
        val want = listOf(
            Triple(Mode.Tor, Spec.Kind.Tor, 10880), Triple(Mode.Fenix, Spec.Kind.Fenix, 10884),
            Triple(Mode.Ghost, Spec.Kind.Ghost, 10885), Triple(Mode.Windscribe, Spec.Kind.Wg, 10891),
            Triple(Mode.Proton, Spec.Kind.Wg, 10892), Triple(Mode.FreeConfig, Spec.Kind.Wg, 10890),
            Triple(Mode.SmartAi, Spec.Kind.SmartAi, 10894))
        for ((m, kind, port) in want) {
            val s = Plan.specs(m, true, null).single()
            assertEquals(kind, s.kind); assertEquals(port, s.port); assertTrue(s.foreign); assertTrue(s.ported); assertFalse(s.nat64)
        }
        assertEquals("windscribe", Plan.specs(Mode.Windscribe, false, null).single().source)
        assertEquals("proton", Plan.specs(Mode.Proton, false, null).single().source)
        assertEquals("free", Plan.specs(Mode.FreeConfig, false, null).single().source)
        assertEquals(TorPlan.PORT, Plan.torSpec().port); assertEquals(FenixPlan.PORT, Plan.fenixSpec().port)
        assertEquals(90, Plan.deadline(Mode.Windscribe)); assertEquals(90, Plan.deadline(Mode.FreeConfig))
        assertEquals(150, Plan.deadline(Mode.Veilora)); assertEquals(10893, Plan.VEILORA_PORT)
        assertEquals(150, Plan.deadline(Mode.SmartAi)); assertEquals(10894, Plan.SMARTAI_PORT)
        assertEquals("smartai", Plan.smartAiSpec().name)
        assertTrue(Mode.SmartAi in Plan.visibleModes())   // after hidden Veilora, still visible
        assertEquals("veilora", Plan.veiloraSpec().name)
        // Veilora deferred to a later version (owner 2026-12-30): code kept, method hidden and cannot connect
        assertFalse(VeiloraFeature.ENABLED)
        assertTrue(Plan.specs(Mode.Veilora, true, null).isEmpty())
        assertTrue(Plan.specs(Mode.Veilora, true, null, configured = setOf(Mode.Veilora)).isEmpty())
        assertFalse(Mode.Veilora in Plan.visibleModes())
        assertEquals(Mode.values().size - 3, Plan.visibleModes().size) // Auto + Gool + Veilora hidden
        assertFalse(Mode.Auto in Plan.visibleModes()); assertFalse(Mode.Gool in Plan.visibleModes())
        assertEquals(Mode.Foreign, Plan.effectiveMode(Mode.Veilora))
        assertEquals(Mode.Foreign, Plan.effectiveMode(Mode.Auto))
        assertEquals(Mode.Ghost, Plan.effectiveMode(Mode.Ghost))
        val vs = Plan.veiloraSpec(); assertEquals(Spec.Kind.Veilora, vs.kind); assertEquals(10893, vs.port)
        assertTrue(vs.foreign); assertTrue(vs.ported); assertFalse(vs.nat64)
    }

    /** حکم TUN: خروجی چرخان Tor/Fenix/Ghost/Wg با IP متفاوت از برنده قبول است؛ ایران و loc خالی رد است. */
    @Test fun portedTunVerdictForeignExit() {
        for (m in listOf(Mode.Tor, Mode.Fenix, Mode.Ghost, Mode.Proton)) {
            val s = Plan.specs(m, true, null).single()
            assertTrue(s.tunAccepted("185.220.101.24", "T1", false, "192.42.116.52"))
            assertFalse(s.tunAccepted("185.220.101.24", "IR", false, "192.42.116.52"))
            assertFalse(s.tunAccepted("185.220.101.24", "ir", false, "185.220.101.24"))
            assertFalse(s.tunAccepted("185.220.101.24", "", false, "185.220.101.24"))
        }
        // Veilora (deferred, spec kept): same rotating-exit TUN rule via veiloraSpec()
        val vs = Plan.veiloraSpec()
        assertTrue(vs.tunAccepted("185.220.101.24", "DE", false, "192.42.116.52"))
        assertFalse(vs.tunAccepted("185.220.101.24", "IR", false, "192.42.116.52"))
        // روش‌های قدیمی همان قانون قبلی: IP یکی قبول، IP متفاوت بدون warp رد، warp برای غیر Psiphon قبول
        val wg = Plan.specs(Mode.WireGuard, true, null).first()
        assertTrue(wg.tunAccepted("1.2.3.4", "DE", false, "1.2.3.4"))
        assertFalse(wg.tunAccepted("1.2.3.4", "DE", false, "5.6.7.8"))
        assertTrue(wg.tunAccepted("1.2.3.4", "DE", true, "5.6.7.8"))
    }

    /** خودکار/خارجی: فنیکس/Ghost فقط تنظیم‌شده؛ کانفیگ رایگان همیشه (خودش می‌گیرد)؛ Tor و Windscribe/Proton در خودکار نیستند. */
    @Test fun autoOnlyConfiguredPorted() {
        val plain = names(Mode.Auto, v6 = true)
        assertFalse(plain.any { it in listOf("fenix", "ghost", "tor", "windscribe", "proton", "veilora") })
        assertTrue("free" in plain)
        assertTrue("smartai" in plain)   // کانفیگ رایگان هوشمند مثل کانفیگ رایگان همیشه در خودکار هست
        assertTrue("free" in names(Mode.Foreign, v6 = true))
        assertTrue("smartai" in names(Mode.Foreign, v6 = true))
        val cfg = setOf(Mode.Fenix, Mode.Ghost, Mode.FreeConfig, Mode.Windscribe, Mode.Tor, Mode.Veilora)
        val a = Plan.specs(Mode.Auto, true, null, configured = cfg)
        assertTrue(a.map { it.name }.containsAll(listOf("fenix", "ghost", "free", "smartai")))
        // Veilora deferred: even configured (saved link) it never races in Auto/Foreign
        assertFalse(a.any { it.name in listOf("tor", "windscribe", "proton", "veilora") })
        assertTrue(a.filter { it.ported }.all { it.foreign })
        val f = Plan.specs(Mode.Foreign, true, null, configured = cfg).map { it.name }
        assertTrue(f.containsAll(listOf("fenix", "ghost", "free")))
        assertFalse("veilora" in f)
        // پورت هیچ دو کاندیدای خودکار (با helperها) یکی نیست و واسط‌های Ghost هم با آن‌ها برخورد نمی‌کنند
        val ports = a.flatMap { listOf(it.port) + if (it.helperPort > 0 && it.helperPort != it.port) listOf(it.helperPort) else emptyList() } +
            Plan.ghostUplinks().map { it.port }
        assertEquals(ports.size, ports.toSet().size)
        assertEquals(150, Plan.raceDeadline(Mode.Auto, a))
        assertEquals(90, Plan.raceDeadline(Mode.Auto, Plan.specs(Mode.Auto, true, null)))
        // debug5c: final stage inside the absolute budget (no fresh 210/30/22 s after the API/pick stage)
        assertEquals(60, Plan.finalStageSec(210, 10, capSec = 60))
        assertEquals(60, Plan.finalStageSec(210, 100, capSec = 60))
        assertEquals(10, Plan.finalStageSec(210, 205, capSec = 60))
        assertEquals(30, Plan.finalStageSec(85, 5, capSec = 30))
        assertEquals(25, Plan.finalStageSec(85, 60, capSec = 30))
        assertEquals(10, Plan.finalStageSec(85, 90, capSec = 30))
        assertEquals(22, Plan.finalStageSec(85, 0, capSec = 22))
    }

    /** واسط‌های Ghostunnel همان ویندوزند؛ فنیکسِ واسط پورت جدا دارد تا با فنیکس خودکار برخورد نکند. */
    @Test fun ghostUplinkSpecs() {
        val u = Plan.ghostUplinks()
        assertEquals(listOf("ghost-up-wg", "ghost-up-psiphon", "ghost-up-free", "ghost-up-fenix"), u.map { it.name })
        assertEquals(listOf(10886, 10887, 10888, 10889), u.map { it.port })
        assertEquals(Spec.Kind.Wg, u[2].kind); assertEquals("free", u[2].source)
        assertEquals(Spec.Kind.Fenix, u[3].kind); assertTrue(u[3].port != FenixPlan.PORT)
        assertEquals(10889, Plan.GHOST_FENIX_PORT); assertEquals(Plan.GHOST_FENIX_PORT, u[3].port)
        assertEquals(listOf("ghost-up-wg", "ghost-up-free", "ghost-up-fenix"), Plan.ghostUplinks(hasPsiphon = false).map { it.name })
        assertEquals(175, Plan.runDeadlineSec(Plan.torSpec()))
        assertTrue(Plan.runDeadlineSec(Plan.ghostSpec()) > Plan.runDeadlineSec(Plan.portedSpec(Mode.FreeConfig)!!))
    }

    /** کدهای خطای ۰٫۱۳ همان ویندوزند و متن فارسی دارند (نه «خطا»ی پیش‌فرض). */
    @Test fun portedErrorCodes() {
        assertEquals(FenixPlan.LOGIN_NEEDED, Err.FenixLogin); assertEquals(FenixPlan.BROWSER_CHECK, Err.FenixCheck)
        assertEquals("E110", Err.HelperNoStrategy); assertEquals("E111", Err.HelperNat64Down); assertEquals("E113", Err.HelperPort)   // renamed from Outline*, codes unchanged
        assertEquals("E130", Err.FreeNoList); assertEquals("E170", Err.TorNoBridge)
        assertEquals("E187", Err.GhostLogin); assertEquals("E191", Err.GhostApiDown); assertEquals("E194", Err.GhostTwoFactor)
        // Veilora E210-E214؛ E195-E199 بازنشسته‌اند و دوباره استفاده نمی‌شوند
        assertEquals("E210", Err.VeiloraLogin); assertEquals("E211", Err.VeiloraNoLink); assertEquals("E212", Err.VeiloraQuota)
        assertEquals("E213", Err.VeiloraNoServer); assertEquals("E214", Err.VeiloraTransport)
        for (c in listOf(Err.FreeNoList, Err.FreeWrongExit, Err.TorBootstrap, Err.FenixQuota, Err.GhostTransport,
            Err.VeiloraLogin, Err.VeiloraNoLink, Err.VeiloraQuota, Err.VeiloraNoServer, Err.VeiloraTransport))
            assertTrue(Err.title(c) != "خطا")
    }

    /** حالت‌های ۰٫۱۳ در آخرند؛ بعد از حذف Outline همهٔ اندیس‌های بعد از آن یکی کم شدند (مهاجرت در modeIndicesStable). */
    @Test fun portedModesAppended() {
        assertEquals(16, Mode.values().size)
        assertEquals(0, Mode.Auto.ordinal); assertEquals(6, Mode.Direct.ordinal); assertEquals(7, Mode.Hybrid.ordinal)
        assertEquals(8, Mode.Tor.ordinal); assertEquals(9, Mode.Fenix.ordinal); assertEquals(10, Mode.Ghost.ordinal)
        assertEquals(11, Mode.Windscribe.ordinal); assertEquals(12, Mode.Proton.ordinal); assertEquals(13, Mode.FreeConfig.ordinal)
        assertEquals(14, Mode.Veilora.ordinal); assertEquals(15, Mode.SmartAi.ordinal)
        assertEquals(setOf(Mode.Tor, Mode.Fenix, Mode.Ghost, Mode.Windscribe, Mode.Proton, Mode.FreeConfig, Mode.Veilora, Mode.SmartAi), Plan.PORTED)
        assertEquals(180, Plan.deadline(Mode.Tor)); assertEquals(150, Plan.deadline(Mode.Fenix)); assertEquals(150, Plan.deadline(Mode.Ghost))
    }

    /**
     * تأخیر موجی فقط در خودکار/خارجی: NAT64 سریع در موج صفر، روش‌های سنگین (زنجیرهٔ Psiphon،
     * Direct+Psiphon، Ghost، کانفیگ رایگان) دیرتر؛ حالت صریح بی‌تأخیر است (جز masque-h3
     * و پشتیبان WG مسیر NAT64 ماسک). فرصت خروجی خارجی سقف ۱۰ ثانیه دارد.
     */
    @Test fun waveStaggerAndGraceCap() {
        val auto = Plan.specs(Mode.Auto, true, null, configured = setOf(Mode.Ghost)).associateBy { it.name }
        for (n in listOf("wg-nat64-de", "wg-nat64-fi", "wg-nat64-uk", "direct-nat64", "wg", "gool"))
            assertEquals("$n wave0", 0, auto[n]!!.delay)
        assertEquals(5, auto["masque-h3"]!!.delay)
        assertEquals(8, auto["warp-psiphon"]!!.delay); assertEquals(8, auto["wg-psiphon"]!!.delay)
        assertEquals(6, auto["direct-psiphon"]!!.delay)
        // manual priority default ai: smartai head start (0), free keeps +12
        assertEquals(10, auto["ghost"]!!.delay); assertEquals(12, auto["free"]!!.delay); assertEquals(0, auto["smartai"]!!.delay)
        val fo = Plan.specs(Mode.Foreign, true, null).associateBy { it.name }
        assertEquals(0, fo["wg-nat64-fi"]!!.delay); assertEquals(8, fo["warp-psiphon"]!!.delay); assertEquals(12, fo["free"]!!.delay); assertEquals(0, fo["smartai"]!!.delay)
        // priority=free: free head start, smartai back to +16; priority=none: no advantage, both waves
        val pf = Plan.specs(Mode.Auto, true, null, MethodOpts(smartAiPriority = "free")).associateBy { it.name }
        assertEquals(0, pf["free"]!!.delay); assertEquals(16, pf["smartai"]!!.delay)
        val pn = Plan.specs(Mode.Auto, true, null, MethodOpts(smartAiPriority = "none")).associateBy { it.name }
        assertEquals(12, pn["free"]!!.delay); assertEquals(16, pn["smartai"]!!.delay)
        // حالت‌های صریح: هیچ تأخیری جز masque-h3 (+۵) و پشتیبان‌های WG مسیر NAT64 ماسک (+۱۵)
        for (m in listOf(Mode.Psiphon, Mode.Direct, Mode.Gool, Mode.Tor, Mode.Ghost, Mode.FreeConfig, Mode.SmartAi))
            for (sp in Plan.specs(m, true, null)) assertEquals("${m}/${sp.name}", 0, sp.delay)
        // WireGuard با مسیر خودکار: فقط warp-via-psiphon موج +۵ دارد
        for (sp in Plan.specs(Mode.WireGuard, true, null))
            assertEquals("WireGuard/${sp.name}", if (sp.name == "warp-via-psiphon") 5 else 0, sp.delay)
        assertEquals(5, Plan.specs(Mode.Masque, true, null).first { it.name == "masque-h3" }.delay)
        assertEquals(5, Plan.foreignGraceSec(0))
        assertEquals(5, Plan.foreignGraceSec(3_000))
        assertEquals(9, Plan.foreignGraceSec(6_000))
        assertEquals(10, Plan.foreignGraceSec(20_000))
        assertEquals(10, Plan.foreignGraceSec(90_000))
    }

    /** نگهبان: یک نمونهٔ مرگ موتور قطع نمی‌کند؛ دو پیاپیِ مرده+بی‌داده قطع می‌کند؛ دادهٔ سالم شمارنده را صفر می‌کند. */
    @Test fun deadEngineStreakNeedsTwoNoData() {
        assertEquals(1, Plan.deadEngineStreak(0, engineAlive = false, dataOk = false))
        assertEquals(2, Plan.deadEngineStreak(1, engineAlive = false, dataOk = false))
        assertEquals(0, Plan.deadEngineStreak(1, engineAlive = false, dataOk = true))
        assertEquals(0, Plan.deadEngineStreak(1, engineAlive = true, dataOk = false))
        assertEquals(0, Plan.deadEngineStreak(0, engineAlive = true, dataOk = true))
    }

    /** حکم TUN زنجیره‌های Psiphon: IP دقیق لازم نیست؛ کشور غیرایران (و برای reverse، warp=on) کافی است. */
    @Test fun psiphonChainTunVerdict() {
        val warpPsi = Plan.specs(Mode.Auto, true, null).first { it.name == "warp-psiphon" }
        assertTrue(warpPsi.tunAccepted("9.9.9.9", "DE", false, "1.1.1.1"))
        assertFalse(warpPsi.tunAccepted("9.9.9.9", "IR", true, "1.1.1.1"))
        assertFalse(warpPsi.tunAccepted("9.9.9.9", "", true, "1.1.1.1"))
        val directPsi = Plan.specs(Mode.Auto, true, null).first { it.name == "direct-psiphon" }
        assertTrue(directPsi.tunAccepted("9.9.9.9", "NL", false, "1.1.1.1"))
        assertFalse(directPsi.tunAccepted("9.9.9.9", "ir", false, "9.9.9.9"))
        // WARP از داخل Psiphon (reverse): بدون warp=on رد، با warp=on و خروجی خارجی قبول، ایران رد
        val rev = Plan.specs(Mode.WireGuard, false, null, o("wg.route" to "psiphon")).single()
        assertTrue(rev.reverse)
        assertTrue(rev.tunAccepted("9.9.9.9", "DE", true, "1.1.1.1"))
        assertFalse(rev.tunAccepted("9.9.9.9", "DE", false, "9.9.9.9"))
        assertFalse(rev.tunAccepted("9.9.9.9", "IR", true, "9.9.9.9"))
        assertFalse(rev.tunAccepted("9.9.9.9", "", true, "9.9.9.9"))
    }

    /** مسیر صریح NAT64 ماسک: پشتیبان WireGuard روی هر سه دروازه با تأخیر ۱۵ و پورت‌های 10833-35. */
    @Test fun masqueNat64RouteWgFallback() {
        val m = Plan.specs(Mode.Masque, false, null, o("masque.route" to "nat64"))
        assertEquals(listOf("masque-nat64-de", "masque-nat64-fi", "masque-nat64-uk", "wg-nat64-de", "wg-nat64-fi", "wg-nat64-uk"), m.map { it.name })
        assertEquals(listOf(10830, 10831, 10832, 10833, 10834, 10835), m.map { it.port })
        assertTrue(m.take(3).all { it.delay == 0 && it.args.startsWith("--masque") })
        assertTrue(m.drop(3).all { it.delay == 15 && it.args.startsWith("--wg --peer [") && it.args.endsWith(":2408") })
        // در «خودکار» ماسک پشتیبان WG نیست (wg-nat64 در خودکارِ کلی هست، این‌جا نه)
        assertFalse(names(Mode.Masque, v6 = true).any { it.startsWith("wg-nat64") })
        // warp-via-psiphon: در خودکار +۵، صریح بی‌تأخیر
        assertEquals(5, Plan.specs(Mode.Masque, true, null).first { it.name == "warp-via-psiphon" }.delay)
        assertEquals(0, Plan.specs(Mode.Masque, true, null, o("masque.route" to "psiphon")).single().delay)
    }

    /** کانفیگ Psiphon: DNS جایگزین + ConnectionWorkerPoolSize=30؛ پوشهٔ مشترک Hybrid؛ بذر psiphon-cdn؛ env موتور. */
    @Test fun psiphonConfigDirSeedEnv() {
        val j = Plan.psiphonConfigJson(listOf("1.1.1.1", "8.8.8.8", "1.1.1.1"))
        assertTrue(j.contains("\"ConnectionWorkerPoolSize\": 30"))
        assertTrue(j.contains("\"1.1.1.1\"") && j.contains("\"8.8.8.8\""))
        assertEquals(1, j.split("1.1.1.1").size - 1)   // تکراری حذف می‌شود
        assertEquals("warp-via-psiphon", Plan.psiphonDirKey("hybrid-warp-via-psiphon"))
        assertEquals("psiphon", Plan.psiphonDirKey("hybrid-up-psiphon"))
        assertEquals("psiphon-cdn", Plan.psiphonDirKey("psiphon-cdn"))
        assertEquals("warp-psiphon", Plan.psiphonDirKey("warp-psiphon"))
        assertTrue(Plan.shouldSeedPsiphon("psiphon-cdn", targetEmpty = true))
        assertFalse(Plan.shouldSeedPsiphon("psiphon-cdn", targetEmpty = false))
        assertFalse(Plan.shouldSeedPsiphon("psiphon", targetEmpty = true))
        assertEquals("0", Plan.ENGINE_ENV["AETHER_ROUTE_SNIFF"])
        assertEquals("20", Plan.ENGINE_ENV["AETHER_WG_ENDPOINT_COOLDOWN_SECS"])
    }

    /** دادهٔ تونل: یک پروب ناموفق هنوز متصل است، دو پیاپی «وصل ولی بدون داده»، یک موفق برگشت به متصل. */
    @Test fun linkHealthTwoFailsNoDataOneOkBack() {
        assertEquals(1 to Plan.Link.On, Plan.linkAfter(0, dataOk = false))
        assertEquals(2 to Plan.Link.NoData, Plan.linkAfter(1, dataOk = false))
        assertEquals(3 to Plan.Link.NoData, Plan.linkAfter(2, dataOk = false))
        assertEquals(0 to Plan.Link.On, Plan.linkAfter(2, dataOk = true))
        assertEquals(0 to Plan.Link.On, Plan.linkAfter(0, dataOk = true))
        assertEquals(Plan.Link.On, Plan.initialLink(dataOk = true))
        assertEquals(Plan.Link.NoData, Plan.initialLink(dataOk = false))
    }

    /** اثبات TUN: trace از SOCKS وقتی trace باید از شبکهٔ VPN برود قبول نیست؛ جداسازی عمدی استثناست. */
    @Test fun tunCheckFirstSuccessDoesNotWaitForStalledProbe() {
        // the first probe right after TUN up stalls for its whole timeout; the next one (started 1 s later) answers at once
        val n = java.util.concurrent.atomic.AtomicInteger()
        val t0 = System.currentTimeMillis()
        val r = Plan.firstSuccess(10_000L) { if (n.incrementAndGet() == 1) { Thread.sleep(6000); null } else "ok" }
        val ms = System.currentTimeMillis() - t0
        assertEquals("ok", r)
        assertTrue("accepted after ${ms} ms (must not wait for the stalled 6 s probe)", ms < 3000)
        assertEquals(1000L, Plan.PROBE_WAVE_MS)
        assertTrue(Plan.PROBE_MAX_IN_FLIGHT >= 2)
    }

    @Test fun tunCheckFirstSuccessGivesUpAfterWindow() {
        val n = java.util.concurrent.atomic.AtomicInteger()
        val t0 = System.currentTimeMillis()
        val r: String? = Plan.firstSuccess(1500L, 300L) { n.incrementAndGet(); null }
        assertEquals(null, r)
        assertTrue("several probes started (${n.get()})", n.get() >= 3)
        assertTrue(System.currentTimeMillis() - t0 < 3000)
        assertEquals(null, Plan.firstSuccess(5000L, alive = { false }) { "never" })
    }

    @Test fun tunProofNeedsVpnNetworkFetch() {
        assertTrue(Plan.tunProofAccepted(netTrace = true, viaVpnNetwork = true, traceAccepted = true))
        assertFalse(Plan.tunProofAccepted(netTrace = true, viaVpnNetwork = false, traceAccepted = true))
        assertFalse(Plan.tunProofAccepted(netTrace = true, viaVpnNetwork = true, traceAccepted = false))
        assertTrue(Plan.tunProofAccepted(netTrace = false, viaVpnNetwork = false, traceAccepted = true))
        assertFalse(Plan.tunProofAccepted(netTrace = false, viaVpnNetwork = false, traceAccepted = false))
    }

    /** حرکت شمارندهٔ hev یعنی پکت از TUN گذشته؛ نمونهٔ خالی/ثابت اثبات نیست. */
    @Test fun verifyTraceUsesEngineNotSplitProxy() {
        // CI 52470650048 SPLIT_SITES_ONLY: trace via the split front proxy went direct and reported the runner's own IP
        assertEquals(10844, Plan.verifyTracePort(10844, 40123))
        assertEquals(10844, Plan.verifyTracePort(10844, null))
    }

    @Test fun tunTrafficMovedNeedsCounterIncrease() {
        assertTrue(Plan.tunTrafficMoved(longArrayOf(1, 100, 1, 100), longArrayOf(2, 200, 2, 200)))
        assertFalse(Plan.tunTrafficMoved(longArrayOf(1, 100, 1, 100), longArrayOf(1, 100, 1, 100)))
        // ارسال تنها (tx بالا، rx ثابت) اثبات عبور داده نیست
        assertFalse(Plan.tunTrafficMoved(longArrayOf(1, 100, 1, 100), longArrayOf(9, 900, 1, 100)))
        assertFalse(Plan.tunTrafficMoved(null, longArrayOf(2, 200)))
        assertFalse(Plan.tunTrafficMoved(longArrayOf(1, 100), null))
        assertFalse(Plan.tunTrafficMoved(longArrayOf(), longArrayOf(2, 200)))
    }

    /** 0.13.0: VPN خارجیِ از قبل فعال (ExpressVPN/Firefox VPN) + جدا کردن خروجی پایه‌اش از IP واقعی. */
    @Test fun foreignVpnDetectorAndBaseline() {
        fun net(vpn: Boolean, internet: Boolean, iface: String?) = ForeignVpnPlan.Net(vpn, internet, iface)
        // physical Wi-Fi/cellular + a non-internet VPN never count; the active foreign VPN is named by its interface
        assertEquals(null, ForeignVpnPlan.detect(listOf(net(false, true, "wlan0"), net(false, true, "rmnet0"))))
        assertEquals(null, ForeignVpnPlan.detect(listOf(net(true, false, "tun0"), net(false, true, "wlan0"))))
        assertEquals("tun0", ForeignVpnPlan.detect(listOf(net(false, true, "wlan0"), net(true, true, "tun0"))))
        assertEquals("VPN", ForeignVpnPlan.detect(listOf(net(true, true, null))))
        assertEquals("VPN", ForeignVpnPlan.detect(listOf(net(true, true, ""))))
        assertEquals(null, ForeignVpnPlan.detect(emptyList()))
        // baseline split: measured exit is the real IP only with no foreign VPN up
        assertEquals("5.120.10.20" to null, ForeignVpnPlan.splitBaseline("5.120.10.20", null))
        assertEquals(null to "104.28.9.9", ForeignVpnPlan.splitBaseline("104.28.9.9", "tun0"))
        assertEquals(null to null, ForeignVpnPlan.splitBaseline(null, "tun0"))
        assertEquals(null to null, ForeignVpnPlan.splitBaseline(null, null))
        // TUN verdict: exit == foreign baseline is never proof for a foreign-exit method (was: any non-IR exit passed)
        val fx = "104.28.9.9"
        for (m in listOf(Mode.Tor, Mode.Fenix, Mode.Ghost, Mode.Proton, Mode.FreeConfig)) {
            val sp = Plan.specs(m, true, null).single()
            assertFalse(sp.tunAccepted(fx, "NL", false, "185.10.20.30", fx))
            assertFalse(sp.tunAccepted(fx, "NL", false, fx, fx))   // even when the race exit itself was the foreign exit
            assertTrue(sp.tunAccepted("185.10.20.99", "DE", false, "185.10.20.30", fx))
            assertTrue(sp.tunAccepted("185.10.20.99", "DE", false, "185.10.20.30", null))
        }
        val psi = Plan.specs(Mode.Auto, true, null).first { it.name == "direct-psiphon" }
        assertFalse(psi.tunAccepted(fx, "NL", false, "185.10.20.30", fx))
        assertTrue(psi.tunAccepted("185.10.20.99", "NL", false, "185.10.20.30", fx))
        val nat = Plan.specs(Mode.Auto, true, null).first { it.name == "direct-nat64" }
        assertFalse(nat.tunAccepted(fx, "NL", false, "185.10.20.30", fx))
        // own-exit methods are exempt: Hybrid/gool expected exit is the existing route
        val hyb = Plan.specs(Mode.Hybrid, true, null).single()
        assertTrue(hyb.tunAccepted(fx, "NL", false, fx, fx))
        val gool = Plan.specs(Mode.Gool, false, null).first { it.name == "gool" }
        assertEquals(gool.tunAccepted(fx, "NL", false, fx), gool.tunAccepted(fx, "NL", false, fx, fx))
    }

    /** نگهبان: اتصال دوبارهٔ خودکار فقط بعد از مرگ پایدار، با سقف تلاش و فاصلهٔ ضد حلقه. */
    @Test fun watchdogAutoReconnectBounds() {
        assertFalse(Plan.autoReconnect(5, 0, Long.MAX_VALUE / 2))     // هنوز مرگ پایدار نیست
        assertTrue(Plan.autoReconnect(6, 0, Long.MAX_VALUE / 2))
        assertTrue(Plan.autoReconnect(20, 2, 60_000))
        assertFalse(Plan.autoReconnect(20, 3, Long.MAX_VALUE / 2))    // سقف ۳ تلاش
        assertFalse(Plan.autoReconnect(20, 1, 59_999))                // فاصلهٔ ضد حلقه
    }

    /** kill switch holder: TUN held fail-closed through engine death / race / failed race; only user stop opens. */
    @Test fun killSwitchHoldDecisions() {
        assertTrue(KillSwitchPlan.hold(hasTun = true, userWanted = true))
        assertFalse(KillSwitchPlan.hold(hasTun = false, userWanted = true))   // never connected: nothing to hold
        assertFalse(KillSwitchPlan.hold(hasTun = true, userWanted = false))   // user stop opens deliberately
        assertEquals(KillSwitchPlan.AfterFail.KeepHolding, KillSwitchPlan.afterFail(holding = true))
        assertEquals(KillSwitchPlan.AfterFail.Teardown, KillSwitchPlan.afterFail(holding = false))
    }

    /** kill switch holder retry: fast budget first, then one slow retry every 5 min under the held TUN, for ever. */
    @Test fun killSwitchSlowRetry() {
        assertTrue(KillSwitchPlan.retryDue(6, 0, Long.MAX_VALUE / 2))          // fast budget (Plan.autoReconnect)
        assertFalse(KillSwitchPlan.retryDue(6, 3, 60_000))                     // budget spent, slow retry not due
        assertFalse(KillSwitchPlan.retryDue(6, 3, KillSwitchPlan.HOLD_RETRY_MS - 1))
        assertTrue(KillSwitchPlan.retryDue(6, 3, KillSwitchPlan.HOLD_RETRY_MS)) // slow retry due
        assertTrue(KillSwitchPlan.retryDue(20, 9, KillSwitchPlan.HOLD_RETRY_MS * 4)) // never gives up while holding
        assertFalse(KillSwitchPlan.retryDue(1, 3, KillSwitchPlan.HOLD_RETRY_MS * 4)) // one bad probe is not a death
        assertEquals(1, KillSwitchPlan.nextAttempts(3, KillSwitchPlan.HOLD_RETRY_MS)) // slow retry restarts fast budget
        assertEquals(2, KillSwitchPlan.nextAttempts(1, 60_000))
        assertEquals(300_000L, KillSwitchPlan.HOLD_RETRY_MS)
    }

    /** kill switch holder wiring: reconnect/race/fail keep the TUN; only stop/revoke tear it down. */
    @Test fun killSwitchServiceWiring() {
        val src = (java.io.File("src/main/java/com/rahvpn/app/RahVpnService.kt").takeIf { it.exists() }
            ?: java.io.File("app/src/main/java/com/rahvpn/app/RahVpnService.kt")).readText()
        assertTrue(src.contains("teardown(null, keepTun = hold)"))
        assertTrue(src.contains("if (!holding) NetWatch.foreignVpn(this)"))
        assertTrue(src.contains("KillSwitchPlan.AfterFail.KeepHolding"))
        assertTrue(src.contains("val oldTun = tun; val oldProxy = proxy"))
        assertTrue(src.indexOf("val fd = b.establish()") < src.indexOf("oldTun.close()"))
        assertTrue(src.contains("if (!keepTun) {"))
        // user stop is a full teardown (the deliberate way traffic opens)
        assertTrue(src.contains("else teardown(\"قطع شد\")"))
    }

    /** debug P1 wiring: trace absolute deadline, ghost direct drops uplink, coded why. */
    @Test fun p1BudgetWiring() {
        val src = (java.io.File("src/main/java/com/rahvpn/app/Engines.kt").takeIf { it.exists() }
            ?: java.io.File("app/src/main/java/com/rahvpn/app/Engines.kt")).readText()
        assertTrue(src.contains("arm(); val n = i.read(b)"))
        assertTrue(src.contains("if (direct && chainUp != null)"))
        assertTrue(src.contains("Plan.finalStageSec(Plan.runDeadlineSec(spec)")) // debug5c: floor inside finalStageSec
        assertTrue(src.contains("Err.note(Err.RaceFailed"))
        assertFalse(src.contains("why = e.message"))
    }

    /** P0 lifecycle: teardown off main (single-thread life executor), TUN prepare outside the monitor,
     *  teardown capture-under-monitor with the heavy closing outside it, serialized by teardownLock. */
    @Test fun lifecycleTeardownOffMainWiring() {
        val src = (java.io.File("src/main/java/com/rahvpn/app/RahVpnService.kt").takeIf { it.exists() }
            ?: java.io.File("app/src/main/java/com/rahvpn/app/RahVpnService.kt")).readText()
        assertTrue(src.contains("Executors.newSingleThreadExecutor"))
        assertTrue(src.contains("postLife { // stop"))
        assertTrue(src.contains("postLife { // connect"))
        assertTrue(src.contains("postLife { // revoke"))
        assertTrue(src.contains("postLife { // destroy"))
        assertTrue(src.contains("stopSelf(startId)"))
        // teardown: whole body serialized by teardownLock, capture under the monitor, heavy outside it
        val iTd = src.indexOf("private fun teardown(")
        val iLock = src.indexOf("teardownLock.withLock {", iTd)
        val iCap = src.indexOf("val cap = synchronized(this) {", iTd)
        val iHeavy = src.indexOf("cap.active?.stopGracefully()", iTd)
        assertTrue(iTd > 0 && iLock > iTd && iCap > iLock && iHeavy > iCap)
        assertTrue(src.indexOf("gen++", iCap) in (iCap + 1) until iHeavy)
        assertTrue(src.contains("if (expectedGen != null && expectedGen != gen) return false"))
        assertTrue(src.contains("teardown(null, expectedGen = my)"))
        // TUN prepare (Builder / Iran routes / SplitProxy start / hev config) before the monitor swap
        val iPrep = src.indexOf("val b = Builder()")
        val iSwap = src.indexOf("synchronized(this) {", iPrep)
        assertTrue(iPrep > 0 && iSwap > iPrep)
        assertFalse(src.substring(src.indexOf("State.log(\"برنده:"), iPrep).contains("synchronized(this)"))
        assertTrue(src.indexOf("IranRoutes.apply(this, b, irDirect)") in (iPrep + 1) until iSwap)
        assertTrue(src.indexOf("preparedProxy = SplitProxy(") in (iPrep + 1) until iSwap)
        assertTrue(src.indexOf("val fd = b.establish()") > iSwap)
        assertTrue(src.indexOf("if (cancelled()) installCancelled = true") > iSwap)
    }
}
