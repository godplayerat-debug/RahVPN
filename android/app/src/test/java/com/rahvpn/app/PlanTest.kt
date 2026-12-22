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
        assertEquals(listOf("Auto", "Foreign", "WireGuard", "Masque", "Psiphon", "Gool", "Direct", "Outline", "Hybrid", "Free", "Bpb"), Mode.values().map { it.name })   // 0.12.0: Free = «کانفیگ رایگان» به آخر؛ 0.12.2: Bpb (فقط با «گزینه‌های حرفه‌ای»)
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
        // 0.11.9 (exit-prefs ویندوز 55ee3f3، جای 07d1fd2): «اتصال مستقیم» با راه خروج پیش‌فرض «خودکار» = مستقیم بی‌سرور + (با IPv6) NAT64 + Psiphon
        assertEquals(listOf("direct-pure", "direct-psiphon"), names(Mode.Direct))
        assertEquals(listOf("direct-pure", "direct-nat64", "direct-psiphon"), names(Mode.Direct, v6 = true))
        assertEquals(listOf("direct-pure"), names(Mode.Direct, true, MethodOpts(directBranch = "direct")))
        assertEquals(listOf("outline-nat64"), names(Mode.Outline, true, MethodOpts(outlineBranch = "nat64")))
        assertEquals(emptyList<String>(), names(Mode.Outline, false, MethodOpts(outlineBranch = "nat64")))
        val d = Plan.specs(Mode.Direct, true, null, MethodOpts(directBranch = "direct", directStrategy = "tlsrec"))
        assertTrue(d.all { it.engineArgs == "-direct-strategy tlsrec" && !it.foreign && it.pure && !it.nat64 && !it.psiphon })
        assertEquals(10856, d.single().helperPort)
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
        val dp = Plan.specs(Mode.Direct, true, null, MethodOpts(directBranch = "psiphon", route = mapOf("direct.region" to "DE")))
        assertEquals(listOf("direct-psiphon"), dp.map { it.name }); assertEquals("DE", dp[0].region)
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

    // ── 0.11.9 (پورت PsiphonPlan ویندوز b8917b7): Psiphon با خروج نزدیک (هلند) کنار Psiphon با خروج تصادفی ──
    @Test fun psiphonNearPair() {
        val a = Plan.specs(Mode.Auto, false, null)
        val nl = a.single { it.name == "psiphon-nl" }
        assertTrue("REPRO: Auto races a NL-exit Psiphon next to the random-exit one", a.any { it.name == "psiphon" } && nl.args == "--psiphon-only --psiphon-region NL" && nl.port == 10822 && nl.psiphon && nl.foreign)
        assertEquals("same Psiphon family (phase 1 keeps the faster)", RaceJudge.family("psiphon"), RaceJudge.family("psiphon-nl"))
        assertEquals(listOf("psiphon", "psiphon-nl"), Plan.specs(Mode.Psiphon, false, null).filter { it.name.startsWith("psiphon") && it.name != "psiphon-cdn" }.map { it.name })
        val chosen = Plan.specs(Mode.Psiphon, false, "DE")
        assertTrue("a chosen country gives exactly one plain Psiphon", chosen.none { it.name == "psiphon-nl" } && chosen.single { it.name == "psiphon" }.args.endsWith("--psiphon-region DE"))
        assertTrue("no Psiphon binary → no pair", Plan.specs(Mode.Auto, false, null, hasPsiphon = false).none { it.psiphon })
        assertEquals("starts in the first wave like plain Psiphon", 0, StartPlan.wave(nl))
        assertTrue("its port is freed/checked like the others", 10822 in RepairPlan.PORTS && Plan.specs(Mode.Auto, true, null).map { it.port }.let { it.size == it.toSet().size })
        assertTrue("no Psiphon pair in modes without plain Psiphon", listOf(Mode.WireGuard, Mode.Direct, Mode.Foreign, Mode.Hybrid).all { m -> Plan.specs(m, true, null).none { it.name == "psiphon-nl" } })
    }
}
