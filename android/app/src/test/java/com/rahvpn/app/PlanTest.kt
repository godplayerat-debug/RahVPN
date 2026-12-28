package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** کاندیداهای هر حالت باید همان Candidate.For ویندوز (v0.12.0) باشند. */
class PlanTest {
    private fun names(m: Mode, v6: Boolean = false, o: MethodOpts = MethodOpts()) = Plan.specs(m, v6, null, o).map { it.name }

    @Test fun modeIndicesStable() {
        // smoke.sh و تنظیمات ذخیره‌شده اندیس‌ها را نگه می‌دارند؛ حالت تازه فقط به آخر
        assertEquals(listOf("Auto", "Foreign", "WireGuard", "Masque", "Psiphon", "Gool", "Direct", "Outline", "Hybrid", "Tor", "Fenix", "Ghost", "Windscribe", "Proton", "FreeConfig"), Mode.values().map { it.name })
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

    @Test fun directAndOutlineBranches() {
        assertEquals(listOf("direct-psiphon"), names(Mode.Direct))                       // بدون IPv6 فقط شاخهٔ Psiphon
        assertEquals(listOf("direct-nat64", "direct-psiphon"), names(Mode.Direct, v6 = true))
        assertEquals(listOf("outline-nat64"), names(Mode.Outline, true, MethodOpts(outlineBranch = "nat64")))
        assertEquals(emptyList<String>(), names(Mode.Outline, false, MethodOpts(outlineBranch = "nat64")))
        val d = Plan.specs(Mode.Direct, true, null, MethodOpts(directStrategy = "tlsrec"))
        assertTrue(d.all { it.engineArgs == "-direct-strategy tlsrec" && it.foreign })
        assertEquals(10852, d.first { it.name == "direct-psiphon" }.helperPort)
    }

    @Test fun hybridIsSingleEngine() {
        val h = Plan.specs(Mode.Hybrid, true, null)
        assertEquals(1, h.size); assertEquals(Spec.Kind.Hybrid, h[0].kind); assertFalse(h[0].foreign); assertEquals(10860, h[0].port)
        assertFalse("hybrid" in names(Mode.Auto, true))   // Hybrid در خودکار مسابقه نمی‌دهد
    }

    @Test fun autoRacesServerlessToo() {
        val a = names(Mode.Auto, v6 = true)
        assertTrue(listOf("outline-nat64", "outline-psiphon", "direct-nat64", "direct-psiphon", "gool", "wg", "psiphon").all { it in a })
        assertFalse(names(Mode.Auto).any { it.contains("nat64") })   // بدون IPv6 هیچ روش NAT64
    }

    @Test fun deadlines() {
        assertEquals(180, Plan.deadline(Mode.Direct)); assertEquals(180, Plan.deadline(Mode.Outline))
        assertEquals(150, Plan.deadline(Mode.Hybrid)); assertEquals(90, Plan.deadline(Mode.Gool))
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
        assertTrue(m.all { it.nat64 && it.args.startsWith("--masque --h2 --peer [") && it.args.endsWith(":443") })
        val p = Plan.specs(Mode.WireGuard, false, null, o("wg.route" to "psiphon", "wg.region" to "DE")).single()
        assertEquals("--masque --h2 --psiphon-reverse", p.args)   // WireGuard (UDP) از Psiphon (TCP) رد نمی‌شود → MASQUE h2
        assertTrue(p.reverse && p.psiphon && p.foreign); assertEquals("DE", p.region)
        // کشور فقط وقتی Psiphon انتخاب شده
        assertEquals(null, Plan.specs(Mode.WireGuard, false, null, o("wg.region" to "DE")).first { it.reverse }.region)
    }

    @Test fun outlineDirectExitChoices() {
        val op = Plan.specs(Mode.Outline, true, null, MethodOpts(outlineBranch = "psiphon", route = mapOf("outline.region" to "NL")))
        assertEquals(listOf("outline-psiphon"), op.map { it.name }); assertEquals("NL", op[0].region)
        val race = Plan.specs(Mode.Outline, true, null, MethodOpts(route = mapOf("outline.region" to "NL")))
        assertTrue(race.all { it.region == null })
        assertEquals(listOf("direct-nat64"), names(Mode.Direct, true, MethodOpts(directBranch = "nat64")))
        assertEquals(null, Plan.specs(Mode.Auto, true, null, MethodOpts(outlineBranch = "psiphon", route = mapOf("outline.region" to "NL"))).first { it.name == "outline-psiphon" }.region)
    }

    @Test fun hybridSections() {
        val d = Plan.hybrid(false, MethodOpts())
        assertEquals(listOf("hybrid-wg", "hybrid-masque"), d.warps.map { it.name }); assertEquals(null, d.upstream)   // پیش‌فرض = رفتار قبلی
        assertEquals(listOf(10864, 10866, 10868), Plan.hybrid(true, MethodOpts()).warps.map { it.port })               // خودکار + IPv6: WireGuard روی NAT64
        assertEquals(2, Plan.hybrid(true, o("hybrid.warp" to "direct")).warps.size)
        assertTrue(Plan.hybrid(false, o("hybrid.warp" to "nat64")).warps.all { it.nat64 && "--peer [" in it.args })
        val ps = Plan.hybrid(false, o("hybrid.warp" to "psiphon", "hybrid.warpRegion" to "SE")).warps.single()
        assertTrue(ps.reverse); assertEquals("SE", ps.region)
        val n = Plan.hybrid(true, o("hybrid.direct" to "nat64")).upstream!!
        assertEquals(Spec.Kind.Rah, n.kind); assertTrue(n.nat64); assertEquals(10870, n.port)
        val u = Plan.hybrid(true, o("hybrid.direct" to "psiphon", "hybrid.directRegion" to "DE")).upstream!!
        assertEquals("--psiphon-only", u.args); assertEquals("DE", u.region); assertEquals(10872, u.port)
        assertEquals(null, Plan.hybrid(true, o("hybrid.direct" to "direct")).upstream)
    }

    @Test fun sectionsAndPersistence() {
        assertEquals(listOf("hybrid.warp", "hybrid.direct"), Routes.sections(Mode.Hybrid).map { it.key })
        val keys = Routes.ALL.flatMap { listOfNotNull(it.key, it.regionKey) }
        assertEquals(keys.size, keys.toSet().size)
        assertTrue(Routes.sections(Mode.Auto).isEmpty() && Routes.sections(Mode.Psiphon).isEmpty())
        val x = MethodOpts().with("masque.route", "nat64").with("outline.branch", "psiphon").with("outline.region", "FR")
        assertEquals("nat64", x.pick("masque.route")); assertEquals("psiphon", x.outlineBranch); assertEquals("FR", x.region("outline.region"))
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
    }

    /** هر حالت ۰٫۱۳ یک کاندیدای تنها با موتور و پورت خودش دارد (پورت‌ها همان ویندوز) و خروجی‌اش خارجی است. */
    @Test fun portedDirectSpecs() {
        val want = listOf(
            Triple(Mode.Tor, Spec.Kind.Tor, 10880), Triple(Mode.Fenix, Spec.Kind.Fenix, 10884),
            Triple(Mode.Ghost, Spec.Kind.Ghost, 10885), Triple(Mode.Windscribe, Spec.Kind.Wg, 10891),
            Triple(Mode.Proton, Spec.Kind.Wg, 10892), Triple(Mode.FreeConfig, Spec.Kind.Wg, 10890))
        for ((m, kind, port) in want) {
            val s = Plan.specs(m, true, null).single()
            assertEquals(kind, s.kind); assertEquals(port, s.port); assertTrue(s.foreign); assertTrue(s.ported); assertFalse(s.nat64)
        }
        assertEquals("windscribe", Plan.specs(Mode.Windscribe, false, null).single().source)
        assertEquals("proton", Plan.specs(Mode.Proton, false, null).single().source)
        assertEquals("free", Plan.specs(Mode.FreeConfig, false, null).single().source)
        assertEquals(TorPlan.PORT, Plan.torSpec().port); assertEquals(FenixPlan.PORT, Plan.fenixSpec().port)
        assertEquals(90, Plan.deadline(Mode.Windscribe)); assertEquals(90, Plan.deadline(Mode.FreeConfig))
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
        // روش‌های قدیمی همان قانون قبلی: IP یکی قبول، IP متفاوت بدون warp رد، warp برای غیر Psiphon قبول
        val wg = Plan.specs(Mode.WireGuard, true, null).first()
        assertTrue(wg.tunAccepted("1.2.3.4", "DE", false, "1.2.3.4"))
        assertFalse(wg.tunAccepted("1.2.3.4", "DE", false, "5.6.7.8"))
        assertTrue(wg.tunAccepted("1.2.3.4", "DE", true, "5.6.7.8"))
    }

    /** خودکار/خارجی فقط روش ۰٫۱۳ تنظیم‌شده را مسابقه می‌دهند؛ Tor و Windscribe/Proton در خودکار نیستند. */
    @Test fun autoOnlyConfiguredPorted() {
        val plain = names(Mode.Auto, v6 = true)
        assertFalse(plain.any { it in listOf("fenix", "ghost", "free", "tor", "windscribe", "proton") })
        val cfg = setOf(Mode.Fenix, Mode.Ghost, Mode.FreeConfig, Mode.Windscribe, Mode.Tor)
        val a = Plan.specs(Mode.Auto, true, null, configured = cfg)
        assertTrue(a.map { it.name }.containsAll(listOf("fenix", "ghost", "free")))
        assertFalse(a.any { it.name in listOf("tor", "windscribe", "proton") })
        assertTrue(a.filter { it.ported }.all { it.foreign })
        val f = Plan.specs(Mode.Foreign, true, null, configured = cfg).map { it.name }
        assertTrue(f.containsAll(listOf("fenix", "ghost", "free")))
        // پورت هیچ دو کاندیدای خودکار (با helperها) یکی نیست و واسط‌های Ghost هم با آن‌ها برخورد نمی‌کنند
        val ports = a.flatMap { listOf(it.port) + if (it.helperPort > 0 && it.helperPort != it.port) listOf(it.helperPort) else emptyList() } +
            Plan.ghostUplinks().map { it.port }
        assertEquals(ports.size, ports.toSet().size)
        assertEquals(150, Plan.raceDeadline(Mode.Auto, a))
        assertEquals(90, Plan.raceDeadline(Mode.Auto, Plan.specs(Mode.Auto, true, null)))
    }

    /** واسط‌های Ghostunnel همان ویندوزند؛ فنیکسِ واسط پورت جدا دارد تا با فنیکس خودکار برخورد نکند. */
    @Test fun ghostUplinkSpecs() {
        val u = Plan.ghostUplinks()
        assertEquals(listOf("ghost-up-wg", "ghost-up-psiphon", "ghost-up-free", "ghost-up-fenix"), u.map { it.name })
        assertEquals(listOf(10886, 10887, 10888, 10889), u.map { it.port })
        assertEquals(Spec.Kind.Wg, u[2].kind); assertEquals("free", u[2].source)
        assertEquals(Spec.Kind.Fenix, u[3].kind); assertTrue(u[3].port != FenixPlan.PORT)
        assertEquals(listOf("ghost-up-wg", "ghost-up-free", "ghost-up-fenix"), Plan.ghostUplinks(hasPsiphon = false).map { it.name })
        assertEquals(175, Plan.runDeadlineSec(Plan.torSpec()))
        assertTrue(Plan.runDeadlineSec(Plan.ghostSpec()) > Plan.runDeadlineSec(Plan.portedSpec(Mode.FreeConfig)!!))
    }

    /** کدهای خطای ۰٫۱۳ همان ویندوزند و متن فارسی دارند (نه «خطا»ی پیش‌فرض). */
    @Test fun portedErrorCodes() {
        assertEquals(FenixPlan.LOGIN_NEEDED, Err.FenixLogin); assertEquals(FenixPlan.BROWSER_CHECK, Err.FenixCheck)
        assertEquals("E130", Err.FreeNoList); assertEquals("E170", Err.TorNoBridge)
        assertEquals("E187", Err.GhostLogin); assertEquals("E191", Err.GhostApiDown); assertEquals("E194", Err.GhostTwoFactor)
        for (c in listOf(Err.FreeNoList, Err.FreeWrongExit, Err.TorBootstrap, Err.FenixQuota, Err.GhostTransport))
            assertTrue(Err.title(c) != "خطا")
    }

    /** حالت‌های ۰٫۱۳ فقط به آخر اضافه شدند؛ اندیس ذخیره‌شدهٔ نه حالت قبلی عوض نمی‌شود. */
    @Test fun portedModesAppended() {
        assertEquals(15, Mode.values().size)
        assertEquals(0, Mode.Auto.ordinal); assertEquals(8, Mode.Hybrid.ordinal)
        assertEquals(9, Mode.Tor.ordinal); assertEquals(10, Mode.Fenix.ordinal); assertEquals(11, Mode.Ghost.ordinal)
        assertEquals(12, Mode.Windscribe.ordinal); assertEquals(13, Mode.Proton.ordinal); assertEquals(14, Mode.FreeConfig.ordinal)
        assertEquals(setOf(Mode.Tor, Mode.Fenix, Mode.Ghost, Mode.Windscribe, Mode.Proton, Mode.FreeConfig), Plan.PORTED)
        assertEquals(180, Plan.deadline(Mode.Tor)); assertEquals(150, Plan.deadline(Mode.Fenix)); assertEquals(150, Plan.deadline(Mode.Ghost))
    }

    /** تأخیر مصنوعی روش‌ها حذف شده و فرصت خروجی خارجی سقف ۱۰ ثانیه دارد (اتصال آماده دیر نمی‌شود). */
    @Test fun noArtificialSpecDelayAndGraceCap() {
        for (m in Mode.values()) for (s in Plan.specs(m, true, null)) assertEquals(0, s.delay)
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
}
