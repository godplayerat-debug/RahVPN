package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * 0.12.1-opera (درخواست مالک ۲۰۲۶-۱۲-۲۲؛ همان tools/operatest ویندوز): «Opera» راه خروج دستی غیرایرانی — فقط دستی (هرگز خودکار)، همیشه از
 * داخل SOCKS روش انتخابی، اروپا پیش‌فرض + آسیا / آمریکا، WARP / بخش WARP و «مستقیم» Hybrid / Outline / اتصال مستقیم، خروجی غیرایرانی،
 * مهلت مسابقه، تنظیم + ردیف رابط + سیم‌کشی موتور، مجوز. هر آزمون بدون بخش خودش شکست می‌خورد (android/ci/dbgmutants.txt، بخش 0.12.1-opera).
 */
class OperaTest {
    private val app = listOf(File("."), File("app"), File("android/app")).first { File(it, "src/main/AndroidManifest.xml").exists() }
    private fun src(n: String) = File(app, "src/main/java/com/rahvpn/app/$n").readText()
    private val workflow by lazy { listOf(File(app, "../../.github/workflows/android.yml"), File(".github/workflows/android.yml")).first { it.exists() }.readText() }
    private fun opts(vararg kv: Pair<String, String>) = kv.fold(MethodOpts()) { o, (k, v) -> o.with(k, v) }

    @Test fun regionsAndArgs() {
        assertEquals(listOf("EU", "AS", "AM"), OperaPlan.REGIONS.map { it.id })
        assertEquals("EU", OperaPlan.DEFAULT_REGION)
        assertEquals("EU", OperaPlan.region(null)); assertEquals("EU", OperaPlan.region("")); assertEquals("EU", OperaPlan.region("IR")); assertEquals("EU", OperaPlan.region("US"))
        assertEquals("AS", OperaPlan.region(" as ")); assertEquals("AM", OperaPlan.region("am"))
        assertTrue("EU is titled default", OperaPlan.title("EU").contains("پیش‌فرض"))
        val a = OperaPlan.args(10936, 10813, "as")
        assertEquals(listOf("-country", "AS"), a.subList(0, 2))
        assertTrue("SOCKS mode (hev needs SOCKS5)", "-socks-mode" in a)
        assertEquals("127.0.0.1:10936", a[a.indexOf("-bind-address") + 1])
        assertEquals("REPRO Opera never dials directly: always through the method's SOCKS", "socks5://127.0.0.1:10813", a[a.indexOf("-proxy") + 1])
        assertEquals(10813, OperaPlan.viaOf(a))
        assertTrue("REPRO its own DoH bootstrap (1.1.1.3 / 8.8.8.8 straight past the filter) is off", "-bootstrap-dns=" in a)
        assertEquals("3s", a[a.indexOf("-init-retry-interval") + 1])
        assertEquals("EU", OperaPlan.args(1, 2, "XX")[1])
        assertEquals(0, OperaPlan.viaOf(listOf("-socks-mode")))
    }

    @Test fun exitAndTimes() {
        assertTrue(OperaPlan.exitOk("NL") && OperaPlan.exitOk("us") && OperaPlan.exitOk("SG"))
        assertFalse("Iran = the method leaked", OperaPlan.exitOk("IR") || OperaPlan.exitOk("ir"))
        assertFalse("unknown exit", OperaPlan.exitOk("XX") || OperaPlan.exitOk("T1") || OperaPlan.exitOk("") || OperaPlan.exitOk(null) || OperaPlan.exitOk("NLD"))
        assertTrue("generous start (field: EU ~60 s through another SOCKS)", OperaPlan.START_SEC >= 120)
        assertTrue("race waits longer with Opera", OperaPlan.EXTRA_SEC >= 120)
        assertEquals("WireGuard + Opera", OperaPlan.titleOver("WireGuard"))
        assertFalse("never «مستقیم»", OperaPlan.titleOver("ByeDPI").contains("مستقیم"))
        assertEquals(listOf("E134", "E135", "E136"), listOf(Err.OperaNoStart, Err.OperaWrongExit, Err.OperaExited))
    }

    @Test fun options() {
        for (m in listOf(Mode.Outline, Mode.Direct, Mode.WireGuard, Mode.Masque, Mode.Hybrid))
            for (s in Routes.sections(m)) {
                assertEquals("$m ${s.key}: Opera right after «کانفیگ رایگان»", listOf(Routes.FREE, Routes.OPERA), s.options.map { it.id }.takeLast(2))
                assertTrue("$m ${s.key}: first option still «خودکار»", s.options[0].title.startsWith("خودکار"))
                val o = s.options.last()
                assertTrue("$m ${s.key}: Opera not titled «مستقیم» / «بدون سرور»", !o.title.startsWith("مستقیم") && !o.title.contains("بدون سرور") && o.title.contains("Opera"))
                assertTrue("$m ${s.key}: says it is not direct", o.desc.contains("مستقیم نیست"))
            }
        assertEquals("opera", Routes.OPERA); assertEquals("opera.region", Routes.OPERA_REGION_KEY)
        assertEquals("a saved Opera exit is read back", "opera", opts("wg.route" to "opera").pick("wg.route"))
    }

    @Test fun chosenOnlyManual() {
        val all = opts("outline.branch" to "opera", "direct.branch" to "opera", "wg.route" to "opera", "masque.route" to "opera", "hybrid.warp" to "opera", "hybrid.direct" to "opera")
        for (m in listOf(Mode.Outline, Mode.Direct, Mode.WireGuard, Mode.Masque, Mode.Hybrid)) assertTrue("$m", OperaPlan.chosen(m, all))
        for (m in listOf(Mode.Auto, Mode.Foreign, Mode.Psiphon, Mode.Gool, Mode.Free)) assertFalse("$m never", OperaPlan.chosen(m, all))
        assertTrue(OperaPlan.chosen(Mode.Hybrid, opts("hybrid.direct" to "opera")))
        assertFalse(OperaPlan.chosen(Mode.WireGuard, opts("masque.route" to "opera")))
        assertFalse(OperaPlan.chosen(Mode.Masque, opts("wg.route" to "opera")))
        assertTrue(OperaPlan.chosen(Mode.Masque, opts("masque.route" to "opera")))
        assertEquals(0, OperaPlan.extraSec(Mode.Auto, all)); assertEquals(OperaPlan.EXTRA_SEC, OperaPlan.extraSec(Mode.WireGuard, all))
        // REPRO: «خودکار» never races Opera, whatever the manual exits say
        for (v6 in listOf(true, false)) assertTrue(Plan.specs(Mode.Auto, v6, null, all).none { it.opera || it.under != null || it.name.contains("opera") })
        assertTrue(Plan.specs(Mode.Foreign, true, null, all).none { it.opera })
        assertTrue(Plan.specs(Mode.Psiphon, true, null, all).none { it.opera })
    }

    @Test fun warpUnderOpera() {
        val w = Plan.specs(Mode.WireGuard, true, null, opts("wg.route" to "opera")).single()
        assertTrue(w.opera); assertEquals("wg-opera", w.name); assertEquals(OperaPlan.WARP_PORT, w.port)
        val u = w.under!!
        assertEquals("the ordinary WireGuard engine (its BPB endpoints)", Triple(Spec.Kind.Aether, "wg", "--wg"), Triple(u.kind, u.name, u.args)); assertEquals(10813, u.port)
        assertTrue("BPB eligible", BpbPlan.eligible(u.name, u.args))
        val q = Plan.specs(Mode.Masque, false, null, opts("masque.route" to "opera")).single()
        assertEquals("masque-opera", q.name); assertEquals("--masque --h2", q.under!!.args); assertEquals(10812, q.under!!.port)
        assertNotNull("warpscout key", WarpscoutPlan.key(q.under!!.name, q.under!!.args))
        assertTrue("foreign (non-Iranian exit required)", w.foreign && q.foreign)
        // scans are planned for the engine under Opera
        assertTrue(RaceScans.items(listOf(w)).any { it.first == "wg" && it.second == "--wg" })
        assertTrue(RaceScans.items(listOf(q)).any { it.first == "masque" })
        // «خودکار» of the same mode never has Opera
        assertTrue(Plan.specs(Mode.WireGuard, true, null, MethodOpts()).none { it.opera })
    }

    @Test fun outlineDirectUnderOpera() {
        for ((m, key, port, via, method) in listOf(Quint(Mode.Outline, "outline.branch", OperaPlan.OUTLINE_PORT, OperaPlan.OUTLINE_VIA, "outline"),
                                                    Quint(Mode.Direct, "direct.branch", OperaPlan.DIRECT_PORT, OperaPlan.DIRECT_VIA, "direct"))) {
            val l = Plan.specs(m, true, null, opts(key to "opera"))
            val s = l.single()
            assertEquals("$method-opera", s.name); assertEquals(port, s.port); assertTrue(s.opera)
            val u = s.under!!
            assertEquals(Spec.Kind.Rah, u.kind); assertEquals("$method-opera-via", u.name); assertEquals(via, u.port); assertEquals(via, u.helperPort)
            assertTrue("bypass only", u.operaBranch && !u.nat64 && !u.psiphon && !u.pure)
        }
        assertEquals(listOf("opera"), Plan.rahBranches("direct", "opera", false, true, true))
        assertFalse("REPRO global Auto never gets the Opera branch", Plan.rahBranches("direct", "opera", true, true, true).contains("opera"))
        assertFalse(Plan.rahBranches("outline", "race", false, true, true).contains("opera"))
    }

    @Test fun hybridParts() {
        val h = Plan.hybrid(true, opts("hybrid.warp" to "opera", "hybrid.direct" to "opera"))
        val w = h.warps.single()
        assertEquals("hybrid-wg-opera", w.name); assertEquals(OperaPlan.HYBRID_WARP_PORT, w.port); assertEquals("hybrid-wg", w.under!!.name); assertEquals(10864, w.under!!.port)
        val up = h.upstream!!
        assertEquals("hybrid-up-opera", up.name); assertEquals(OperaPlan.HYBRID_UP_PORT, up.port)
        assertEquals("Opera through its own serverless ByeDPI bypass", "direct-hybrid-opera-via", up.under!!.name); assertEquals(OperaPlan.HYBRID_UP_VIA, up.under!!.helperPort)
        assertTrue(up.under!!.operaBranch && up.under!!.engineArgs.contains("-direct-strategy"))
        assertNull(Plan.hybrid(true, opts("hybrid.direct" to "opera")).warps.firstOrNull { it.opera })
    }

    @Test fun portsUnique() {
        val opera = listOf(OperaPlan.OUTLINE_PORT, OperaPlan.DIRECT_PORT, OperaPlan.WARP_PORT, OperaPlan.HYBRID_WARP_PORT, OperaPlan.HYBRID_UP_PORT,
            OperaPlan.OUTLINE_VIA, OperaPlan.DIRECT_VIA, OperaPlan.DIRECT_VIA + 1, OperaPlan.HYBRID_UP_VIA, OperaPlan.HYBRID_UP_VIA + 1)
        assertEquals(opera.size, opera.distinct().size)
        val others = mutableSetOf<Int>()
        fun add(s: Spec) { others += s.port; if ("--psiphon" in s.args.split(" ")) others += s.port + 10; if (s.reverse) others += s.port + 100; if (s.helperPort > 0) { others += s.helperPort; others += s.helperPort + 1 } }
        for (m in Mode.values()) for (s in Plan.specs(m, true, null, MethodOpts())) { add(s); s.warps.forEach { add(it) }; s.upstream?.let { add(it) } }
        for (k in listOf("nat64", "psiphon")) Plan.hybrid(true, MethodOpts().with("hybrid.warp", k).with("hybrid.direct", k)).let { h -> h.warps.forEach { add(it) }; h.upstream?.let { add(it) } }
        others += listOf(Plan.FREE_WARP_PORT, Plan.FREE_WARP_XRAY_PORT, Plan.HYBRID_FREE_WARP_XRAY_PORT, Plan.HYBRID_UP_FREE_PORT, Plan.FREE_OUTLINE_PORT, Plan.FREE_OUTLINE_HELPER, Plan.FREE_DIRECT_PORT, Plan.FREE_DIRECT_HELPER, FreeConfig.ENGINE_PORT, 10870, 10871, 10872)
        assertTrue("Opera ports collide: " + opera.intersect(others), opera.intersect(others).isEmpty())
    }

    @Test fun verifyRule() {
        // Opera = Psiphon rule (any non-Iranian exit) and its 60 s window
        assertTrue(VerifyRule.accept(false, false, false, true, "1.1.1.1", "2.2.2.2", "NL", false))
        assertFalse(VerifyRule.accept(false, false, false, true, "1.1.1.1", "2.2.2.2", "IR", false))
        assertTrue(src("RahVpnService.kt").contains("VerifyRule.windowMs(w.psiphon, w.outline && !w.freeBranch, w.free || w.freeBranch || w.opera)"))
    }

    @Test fun engineWiring() {
        val e = src("Engines.kt")
        assertTrue("Opera candidate is not «outline»", e.contains("val outline = spec.kind != Spec.Kind.Aether && spec.kind != Spec.Kind.Opera"))
        assertTrue("argv: libopera.so through the method's SOCKS", e.contains("Spec.Kind.Opera -> { argv = listOf(\"\$lib/\${OperaPlan.LIB}\") + OperaPlan.args(port, spec.under!!.port, operaRegion)"))
        assertTrue("run dispatch", e.contains("else if (opera) runOpera() else"))
        val r = e.substringAfter("private fun runOpera(): Boolean {").substringBefore("\n    }\n")
        assertTrue("REPRO the method connects BEFORE Opera starts", r.indexOf("if (!u.run())") in 1 until r.indexOf("if (!spawn()) return false"))
        assertTrue("start window", r.contains("OperaPlan.START_SEC * 1000L"))
        assertTrue("exit checked", r.contains("if (!OperaPlan.exitOk(t.loc))") && r.contains("Err.OperaWrongExit"))
        assertTrue("dead method under Opera fails it", r.contains("if (!u.engineAlive)"))
        assertTrue("opera-proxy exiting fails it", r.contains("Err.note(Err.OperaExited"))
        assertTrue("trace through Opera's own SOCKS", r.contains("Trace.viaSocks(port, 7000)"))
        assertTrue("bypass under Opera returns once ready", e.contains("if (spec.operaBranch) { stage = \"راه عبور آماده؛ Opera از داخل آن\""))
        assertTrue("engine alive = Opera and the method", e.contains("(under == null || under.engineAlive)"))
        assertTrue("restart: the method first", e.contains("under?.restartEngine(attempt)   // 0.12.1-opera"))
        assertTrue("ports", e.contains("under?.let { l.addAll(it.localPorts) }"))
        assertTrue("dispose", e.contains("freeUp?.dispose(); under?.dispose(); killTree()"))
        assertTrue("hybrid «مستقیم» from Opera", e.contains("if (opera) { under?.startBackground(); spawn(); return }"))
        assertTrue("hybrid WARP part under Opera spawned", e.contains("warps?.forEach { w -> w.under?.let { u -> thread(isDaemon = true, name = \"hybrid-warp-\${u.name}\") { u.prepareScans(); u.spawn() } } }"))
        assertTrue("dead WARP under Opera respawned", e.contains("warps?.flatMap { listOfNotNull(it.under, it) }?.forEach"))
        assertTrue("region of this race", e.contains("operaRegion = OperaPlan.region(opts.route[Routes.OPERA_REGION_KEY])"))
        assertTrue("race deadline + Opera", e.contains("budget.giveUpAtMs(mode) + OperaPlan.extraSec(mode, opts) * 1000L"))
        assertTrue("bypass under Opera has no NAT64", e.contains("!spec.freeBranch && !spec.operaBranch) listOf(\"-nat64\""))
        assertTrue("scans for the engine under Opera", src("RaceScans.kt").contains(".flatMap { listOfNotNull(it, it.under) }"))
    }

    @Test fun settingsAndUi() {
        val a = src("App.kt")
        assertTrue("region read from prefs", a.contains("Routes.FREE_COUNTRY_KEY + Routes.OPERA_REGION_KEY"))
        val m = src("MainActivity.kt")
        assertTrue("«منطقهٔ Opera» row whenever an exit is Opera", m.contains("if (OperaPlan.chosen(m, o)) row(\"منطقهٔ Opera\", OperaPlan.REGIONS, OperaPlan.region(o.route[Routes.OPERA_REGION_KEY])) { x, id -> x.with(Routes.OPERA_REGION_KEY, id) }"))
        assertEquals("AS", opts(Routes.OPERA_REGION_KEY to "AS").route[Routes.OPERA_REGION_KEY])
    }

    @Test fun licenceAndCi() {
        assertTrue(Licenses.ENGINES["libopera.so"] == listOf("opera-proxy.LICENSE-MIT.txt", "opera-proxy.NOTICE.md"))
        val lic = File(app, "src/main/assets/licenses/opera-proxy.LICENSE-MIT.txt").readText()
        assertTrue("MIT text", lic.contains("MIT License") && lic.contains("Snawoot"))
        val n = File(app, "src/main/assets/licenses/opera-proxy.NOTICE.md").readText()
        assertTrue("notice: source + version + how it is chained", n.contains("Alexey71/opera-proxy") && n.contains("v1.33.0") && n.contains("-proxy socks5://127.0.0.1"))
        assertTrue("CI: pinned arm64", workflow.contains("fo opera-proxy.android-arm64 arm64-v8a 9ea31f1d1d0bea072da30ae18bd2c29b18332e18d47ada2bcf63d3acf94b4e54"))
        assertTrue("CI: pinned armv7", workflow.contains("fo opera-proxy.android-arm armeabi-v7a b1f88cabc69edd10ce89a12183724b311b33a46c9e573a0c5f8641de83befb40"))
        assertTrue("CI: x86_64 from the pinned tag commit", workflow.contains("git checkout -q cb98a6d50f39dc6af13df446d6064aa083aefcf9") && workflow.contains("jniLibs/x86_64/libopera.so"))
        assertTrue("packaged as an executable", File(app, "build.gradle.kts").readText().contains("\"**/libopera.so\""))
    }

    private data class Quint(val a: Mode, val b: String, val c: Int, val d: Int, val e: String)
}
