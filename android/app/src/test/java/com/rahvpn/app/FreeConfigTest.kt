package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.util.Base64

/**
 * 0.12.0 اندروید: «کانفیگ رایگان» (پورت tools/freetest ویندوز) — پارس لینک‌ها، پیکربندی xray، بودجه، سابقه، انتخاب مرحله‌ای با شبکهٔ جعلی،
 * حافظه و آینه‌ها، و تصمیم‌های مالک (فقط دستی، هرگز «مستقیم»، راه خروج در همهٔ حالت‌های دستی، بدون ردیف «مسیر کلادفلر»).
 * RAH_XRAY_CFGOUT=dir: پیکربندی‌ها نوشته می‌شوند تا CI با xray واقعی «run -test» کند.
 */
class FreeConfigTest {
    private val vless = "vless://11111111-2222-3333-4444-555555555555@de1.example.com:443?security=tls&sni=de1.example.com&type=ws&path=%2Fws&host=de1.example.com&fp=chrome#DE%201"
    private val reality = "vless://11111111-2222-3333-4444-555555555555@1.2.3.4:443?security=reality&sni=www.microsoft.com&pbk=SbVKOEMjK0sIlbwg4akyBg5mL5KZwwB-ed4eEE7YnRc&sid=ab12&type=tcp&flow=xtls-rprx-vision#R"
    private val trojan = "trojan://p%40ss@tr.example.net:443?sni=tr.example.net&type=grpc&serviceName=gs#T"
    private val vmessJson = "{\"v\":\"2\",\"ps\":\"VM\",\"add\":\"vm.example.org\",\"port\":\"8443\",\"id\":\"aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee\",\"aid\":\"0\",\"net\":\"ws\",\"path\":\"/v\",\"host\":\"vm.example.org\",\"tls\":\"tls\",\"sni\":\"vm.example.org\"}"
    private val vmess = "vmess://" + Base64.getEncoder().encodeToString(vmessJson.toByteArray())
    private val ss = "ss://" + Base64.getEncoder().encodeToString("aes-256-gcm:secret".toByteArray()) + "@5.6.7.8:8388#SS"

    private fun out(name: String, cfg: String) { System.getenv("RAH_XRAY_CFGOUT")?.let { d -> File(d).mkdirs(); File(d, name).writeText(cfg) } }

    @Test fun parsesSupportedLinks() {
        val l = FreeConfig.parseAll(listOf(vless, reality, trojan, vmess, ss, "# comment", "hy2://x@y:1", "vless://bad").joinToString("\n"))
        assertEquals(listOf("vless", "vless", "trojan", "vmess", "shadowsocks"), l.map { it.proto })
        assertEquals("de1.example.com" to 443, l[0].host to l[0].port)
        assertTrue(l[0].outbound.contains("\"wsSettings\":{\"path\":\"/ws\",\"host\":\"de1.example.com\"}") && l[0].outbound.contains("\"fingerprint\":\"chrome\""))
        assertEquals("de1.example.com", l[0].tlsSni)
        assertTrue("reality", l[1].outbound.contains("\"security\":\"reality\"") && l[1].outbound.contains("\"publicKey\":\"SbVKOEMjK0sIlbwg4akyBg5mL5KZwwB-ed4eEE7YnRc\"") && l[1].outbound.contains("\"flow\":\"xtls-rprx-vision\""))
        assertTrue("trojan password unescaped, grpc", l[2].outbound.contains("\"password\":\"p@ss\"") && l[2].outbound.contains("\"grpcSettings\":{\"serviceName\":\"gs\"}"))
        assertTrue("vmess", l[3].host == "vm.example.org" && l[3].port == 8443 && l[3].outbound.contains("\"alterId\":0"))
        assertTrue("ss", l[4].host == "5.6.7.8" && l[4].outbound.contains("\"method\":\"aes-256-gcm\"") && l[4].tlsSni == null)
        // unsupported: ss plugin, kcp, vless encryption, unknown cipher
        assertNull(FreeConfig.parse("ss://" + Base64.getEncoder().encodeToString("aes-256-gcm:x".toByteArray()) + "@1.1.1.1:1?plugin=obfs"))
        assertNull(FreeConfig.parse("vless://u@h:1?type=kcp"))
        assertNull(FreeConfig.parse("vless://u@h:1?encryption=mlkem"))
        assertNull(FreeConfig.parse("ss://" + Base64.getEncoder().encodeToString("rc4:x".toByteArray()) + "@1.1.1.1:1"))
        // whole base64 subscription
        assertEquals(2, FreeConfig.parseAll(Base64.getEncoder().encodeToString("$vless\n$ss".toByteArray())).size)
        // same server under another name = same key (deduplicated)
        assertEquals(FreeConfig.keyOf("$vless"), FreeConfig.keyOf(vless.substringBefore('#') + "#other"))
        assertEquals(1, FreeConfig.parseAll("$vless\n${vless.substringBefore('#')}#again").size)
    }

    @Test fun countriesUrlsExit() {
        assertEquals("", FreeConfig.country("ir")); assertEquals("DE", FreeConfig.country(" de ")); assertEquals("", FreeConfig.country(null))
        assertTrue(FreeConfig.COUNTRIES.none { it.code == "IR" } && FreeConfig.COUNTRIES.size >= 60)
        assertEquals(FreeConfig.AUTO_CODES.size, FreeConfig.filesFor("").size); assertEquals(listOf("Germany"), FreeConfig.filesFor("DE"))
        // 0.12.0-free-route: raw GitHub + three jsDelivr mirrors
        val u = FreeConfig.urls("Germany")
        assertEquals(4, u.size)
        assertTrue(u[0].startsWith("https://raw.githubusercontent.com/0xRadikal/Free-v2ray-Configs/main/Countries/") && u.drop(1).map { java.net.URL(it).host } == listOf("cdn.jsdelivr.net", "fastly.jsdelivr.net", "gcore.jsdelivr.net"))
        assertTrue(FreeConfig.exitOk("DE", "de") && !FreeConfig.exitOk("DE", "NL") && FreeConfig.exitOk("", "NL") && !FreeConfig.exitOk("", "IR") && !FreeConfig.exitOk("", "XX") && !FreeConfig.exitOk("", ""))
        assertEquals("خودکار (پیشنهادی)", FreeConfig.title(""))
    }

    @Test fun xrayConfigs() {
        val l = FreeConfig.parseAll(listOf(vless, reality, trojan, vmess, ss).joinToString("\n"))
        val scan = FreeConfig.scanConfig(l, FreeConfig.SCAN_BASE_PORT)
        assertTrue(scan.contains("\"port\":46100") && scan.contains("\"port\":46104") && scan.contains("{\"type\":\"field\",\"inboundTag\":[\"in-4\"],\"outboundTag\":\"s-4\"}"))
        val e = FreeConfig.engineConfig(l, FreeConfig.ENGINE_PORT)
        assertTrue("best + 3 warm backups", e.contains("\"tag\":\"f-3\"") && !e.contains("\"tag\":\"f-4\""))
        assertTrue("leastLoad balancer with costs 1,4,9,16 + observatory", e.contains("\"leastLoad\"") && e.contains("\"match\":\"f-3\",\"value\":16") && e.contains("\"fallbackTag\":\"f-0\"") && e.contains("\"observatory\""))
        assertFalse("no dial-via without an exit", e.contains("proxySettings"))
        val via = FreeConfig.engineConfig(l, 10848, 10876)
        assertTrue("free exit: every server dialed through rah-outline", via.contains("{\"proxySettings\":{\"tag\":\"via\",\"transportLayer\":true},\"protocol\"") &&
            via.contains("\"servers\":[{\"address\":\"127.0.0.1\",\"port\":10876}]},\"tag\":\"via\"") && Regex("proxySettings").findAll(via).count() == 4)
        assertEquals(listOf(1, 4, 9, 16), (0..3).map { FreeConfig.cost(it) })
        out("free-scan.json", scan); out("free-engine.json", e); out("free-engine-via.json", via)
    }

    @Test fun budgetHistoryScore() {
        val b10 = FreeConfig.budgetFor(10, 0, false); val b30 = FreeConfig.budgetFor(30, -10, true); val un = FreeConfig.budgetFor(0, 0, false)
        assertTrue(b10.totalMs == 7000 && b10.stage2Count == 12 && b10.stage3Count == 3 && b10.fetchMs == 2100)
        assertTrue(b30.totalMs == 27000 && b30.stage2Count == 32 && b30.stage3Count == 5)
        assertTrue("unlimited = 45 s", un.totalMs == 42000 && un.stage2Count == 48 && un.fetchMs == 8000)
        assertEquals("a chosen connect wait caps it", 12000, FreeConfig.budgetFor(30, 15, false).totalMs)
        assertEquals("at least 6 s", 6000, FreeConfig.budgetFor(10, 5, false).totalMs)
        val h = HashMap<String, FreeConfig.Hist>(); val now = 1_000_000L
        FreeConfig.record(h, "a", true, now); FreeConfig.record(h, "a", true, now); FreeConfig.record(h, "b", false, now)
        assertEquals(200, FreeConfig.bonus(h, "a", now)); assertEquals(0, FreeConfig.bonus(h, "b", now))
        assertEquals("old success no bonus", 0, FreeConfig.bonus(h, "a", now + FreeConfig.HISTORY_RECENT_SEC + 1))
        val back = FreeConfig.loadHistory(FreeConfig.saveHistory(h, now))
        assertEquals(2, back["a"]!!.ok)
        assertTrue("dropped after 30 days", FreeConfig.saveHistory(h, now + FreeConfig.HISTORY_KEEP_SEC + 1).isEmpty())
        val ord = FreeConfig.stage2Order(listOf("x", "y", "z", "w"), mapOf("x" to 50, "y" to 20, "z" to -1, "w" to 90)::getValue, { if (it == "w") 300 else 0 }, 3)
        assertEquals("previously working first, then handshake", listOf("w", "y", "x"), ord)
        assertTrue(FreeConfig.score(100, 256_000, 800, 0) < FreeConfig.score(100, 1000, 800, 0) && FreeConfig.score(100, 1000, 1, 0) < FreeConfig.score(100, 0, 0, 0))
    }

    // ── انتخاب مرحله‌ای با شبکهٔ جعلی ──
    private class FakeIo(override val dir: File, val lists: Map<String, String?>, val getDelay: Map<String, Long> = emptyMap(), val reach: (String) -> Int = { 20 },
                         val probeOf: (Int) -> Pair<Int, String?>, val dlOf: (Int) -> Pair<Long, Int> = { 256_000L to 500 }) : FreeConfigScan.Io {
        var starts = 0; var gets = 0
        override fun get(url: String, timeoutMs: Int, stop: () -> Boolean): String? {
            synchronized(this) { gets++ }
            val d = getDelay.entries.firstOrNull { url.contains(it.key) }?.value ?: 0L
            val end = System.currentTimeMillis() + d; while (System.currentTimeMillis() < end) { if (stop()) return null; Thread.sleep(10) }
            if (d > timeoutMs) return null
            return lists.entries.firstOrNull { url.contains(it.key) }?.value
        }
        override fun handshake(host: String, port: Int, sni: String?, timeoutMs: Int, stop: () -> Boolean) = reach(host)
        override fun startXray(cfg: File, log: String): AutoCloseable { starts++; return AutoCloseable { } }
        override fun probe(port: Int, timeoutMs: Int, stop: () -> Boolean) = probeOf(port - FreeConfig.SCAN_BASE_PORT)
        override fun download(port: Int, ms: Int, stop: () -> Boolean) = dlOf(port - FreeConfig.SCAN_BASE_PORT)
    }
    private fun tmp() = createTempFile("free", "").let { it.delete(); it.mkdirs(); it }
    private fun list(n: Int, host: String = "h") = (1..n).joinToString("\n") { "ss://" + Base64.getEncoder().encodeToString("aes-128-gcm:p$it".toByteArray()) + "@$host$it.example:$it#n$it" }

    @Test fun pickBestWithBackups() {
        val d = tmp()
        // config i (in stage-2 order) answers in 100*(i+1) ms from DE; all download fine
        val io = FakeIo(d, mapOf("Germany" to list(8)), probeOf = { i -> (100 * (i + 1)) to "DE" })
        val o = FreeConfigScan.pick(io, "DE", FreeConfig.budgetFor(10, 0, false)) { false }
        assertNull(o.why)
        assertTrue("best + up to 3 backups ranked", o.ranked.size >= 4 && o.exitLoc == "DE" && io.starts == 1)
        assertTrue(o.lines.any { it.startsWith("کانفیگ رایگان (آلمان (DE)): 8 کانفیگ") } && o.lines.any { it.startsWith("بهترین:") })
        assertTrue("list cached", FreeConfigScan.cacheFile(d, "Germany").exists())
        assertTrue("history written", FreeConfigScan.historyFile(d).readText().isNotEmpty())
    }

    @Test fun wrongCountryNoneReachedNoList() {
        val d = tmp()
        val wrong = FreeConfigScan.pick(FakeIo(d, mapOf("Germany" to list(5)), probeOf = { 100 to "NL" }), "DE", FreeConfig.budgetFor(10, 0, false)) { false }
        assertTrue("E133 when the working ones leave from another country", wrong.why!!.startsWith(FreeConfig.FREE_WRONG_EXIT) && wrong.wrongExit == 5 && wrong.ranked.isEmpty())
        val auto = FreeConfigScan.pick(FakeIo(tmp(), FreeConfig.AUTO_CODES.associate { c -> FreeConfig.COUNTRIES.first { it.code == c }.file to list(1, c) }, probeOf = { 100 to "NL" }), "", FreeConfig.budgetFor(10, 0, false)) { false }
        assertNull("«خودکار»: any non-Iranian exit", auto.why)
        val unreached = FreeConfigScan.pick(FakeIo(tmp(), mapOf("Germany" to list(5)), reach = { -1 }, probeOf = { 100 to "DE" }), "DE", FreeConfig.budgetFor(10, 0, false)) { false }
        assertTrue(unreached.why!!.startsWith(FreeConfig.FREE_NONE_REACHED))
        val none = FreeConfigScan.pick(FakeIo(tmp(), emptyMap(), probeOf = { 100 to "DE" }), "DE", FreeConfig.budgetFor(10, 0, false)) { false }
        assertTrue(none.why!!.startsWith(FreeConfig.FREE_NO_LIST))
        val dead = FreeConfigScan.pick(FakeIo(tmp(), mapOf("Germany" to list(3)), probeOf = { -1 to null }), "DE", FreeConfig.budgetFor(10, 0, false)) { false }
        assertTrue(dead.why!!.startsWith(FreeConfig.FREE_NONE_WORKED))
    }

    @Test fun cacheAndMirrors() {
        val d = tmp()
        // stale cache (older than CACHE_FRESH) is used when every mirror fails
        val cf = FreeConfigScan.cacheFile(d, "Germany"); cf.writeText(list(3)); cf.setLastModified(System.currentTimeMillis() - 3_600_000)
        val io = FakeIo(d, emptyMap(), probeOf = { 0 to null })
        val (t, src) = FreeConfigScan.fetch(io, "Germany", 300) { false }
        assertEquals("stale-cache", src); assertEquals(3, FreeConfig.parseAll(t).size)
        // fresh cache = at once, no network wait
        cf.setLastModified(System.currentTimeMillis())
        val t0 = System.currentTimeMillis(); assertEquals("cache", FreeConfigScan.fetch(io, "Germany", 5000) { false }.second); assertTrue(System.currentTimeMillis() - t0 < 500)
        // REPRO 0.12.0-free-route (AE / GR, E130 with no cache): no cache → at least NO_CACHE_FETCH_MS even with a 2 s fetch budget
        val slow = FakeIo(tmp(), mapOf("raw.githubusercontent.com" to list(2)), getDelay = mapOf("raw.githubusercontent.com" to 2600L), probeOf = { 0 to null })
        val (t2, s2) = FreeConfigScan.fetch(slow, "Greece", 2000) { false }
        assertEquals("net", s2); assertEquals(2, FreeConfig.parseAll(t2).size)
        // a failed mirror hands over to the next one at once (not after the 1.5 s stagger)
        val handover = FakeIo(tmp(), mapOf("raw.githubusercontent.com" to null, "cdn.jsdelivr.net" to list(1)), probeOf = { 0 to null })
        val t3 = System.currentTimeMillis(); val r3 = FreeConfigScan.race(handover, "Greece", 9000) { false }
        assertNotNull(r3); assertTrue("handover at once: ${System.currentTimeMillis() - t3} ms", System.currentTimeMillis() - t3 < 1000)
    }

    /** تصمیم‌های مالک: فقط دستی، هرگز «مستقیم»، راه خروج در هر حالت دستی، هرگز در خودکار، بدون «مسیر کلادفلر». */
    @Test fun ownerRules() {
        val o = MethodOpts()
        assertEquals(listOf("free"), Plan.specs(Mode.Free, true, null, o).map { it.name })
        assertEquals(Spec.Kind.Xray, Plan.specs(Mode.Free, true, null, o).single().kind)
        assertTrue("free is foreign (Psiphon rule)", Plan.specs(Mode.Free, true, null, o).single().foreign)
        for (m in listOf(Mode.Auto, Mode.Foreign)) assertTrue("never in $m", Plan.specs(m, true, null, o).flatMap { listOf(it) + it.warps + listOfNotNull(it.upstream) }.none { it.kind == Spec.Kind.Xray || it.freePort > 0 || it.name.contains("free") })
        // … not even when every manual exit is set to «کانفیگ رایگان» (the saved choices stay when the user switches to Auto)
        val allFree = Routes.ALL.fold(o) { a, sec -> a.with(sec.key, Routes.FREE) }
        assertTrue(Routes.ALL.all { allFree.pick(it.key) == Routes.FREE })
        for (m in listOf(Mode.Auto, Mode.Foreign)) assertTrue("never in $m, even with every exit on free", Plan.specs(m, true, null, allFree).flatMap { listOf(it) + it.warps + listOfNotNull(it.upstream) }.none { it.kind == Spec.Kind.Xray || it.freePort > 0 || it.name.contains("free") })
        // every manual exit list has «کانفیگ رایگان», never titled «مستقیم», never the default
        for (m in listOf(Mode.WireGuard, Mode.Masque, Mode.Outline, Mode.Direct, Mode.Hybrid)) for (sec in Routes.sections(m)) {
            val f = sec.options.single { it.id == Routes.FREE }
            assertTrue("$m ${sec.key}: ${f.title}", f.title.contains("کانفیگ رایگان") && !f.title.contains("مستقیم") && sec.options[0].id != Routes.FREE)
        }
        val wg = Plan.specs(Mode.WireGuard, true, null, o.with("wg.route", "free")).single()
        assertTrue(wg.name == "warp-via-free" && wg.args == "--masque --h2 --upstream socks5://127.0.0.1:10892" && wg.port == 10824 && wg.freePort == 10892 && !wg.foreign)
        assertEquals("warp-via-free", Plan.specs(Mode.Masque, false, null, o.with("masque.route", "free")).single().name)
        val ol = Plan.specs(Mode.Outline, true, null, o.with("outline.branch", "free")).single()
        assertTrue(ol.name == "outline-free" && ol.port == 10848 && ol.helperPort == 10876 && ol.freeBranch && !ol.nat64 && ol.foreign)
        val di = Plan.specs(Mode.Direct, true, null, o.with("direct.branch", "free")).single()
        assertTrue(di.name == "direct-free" && di.port == 10858 && di.helperPort == 10878 && di.engineArgs.startsWith("-direct-strategy"))
        val hy = Plan.specs(Mode.Hybrid, true, null, o.with("hybrid.warp", "free").with("hybrid.direct", "free")).single()
        assertTrue("hybrid: one xray serves both parts", hy.warps.single().name == "hybrid-warp-via-free" && hy.upstream == null && hy.freePort == 10894)
        val hd = Plan.specs(Mode.Hybrid, true, null, o.with("hybrid.direct", "free")).single()
        assertTrue(hd.upstream!!.kind == Spec.Kind.Xray && hd.upstream!!.port == 10874 && hd.freePort == 0)
        assertTrue(Routes.usesFree(Mode.Free, o) && Routes.usesFree(Mode.Direct, o.with("direct.branch", "free")) && !Routes.usesFree(Mode.Direct, o))
        assertEquals("DE", o.with(Routes.FREE_COUNTRY_KEY, "DE").route[Routes.FREE_COUNTRY_KEY])
        // «مسیر کلادفلر» row removed by the owner: no section, no option, no UI text
        assertTrue(Routes.ALL.none { s -> s.title.contains("کلادفلر") || s.options.any { it.title.contains("مسیر کلادفلر") } })
        val ui = listOf(File("src/main/java/com/rahvpn/app/MainActivity.kt"), File("app/src/main/java/com/rahvpn/app/MainActivity.kt"), File("android/app/src/main/java/com/rahvpn/app/MainActivity.kt")).first { it.exists() }.readText()
        assertFalse(ui.contains("مسیر کلادفلر"))
        assertTrue("chip «کانفیگ رایگان», never «مستقیم»", ui.contains("Glyph.Free to \"کانفیگ رایگان\")") && ui.contains("row(\"کشور کانفیگ\", FreeConfig.OPTIONS"))
        assertTrue("ports free-able by repair", listOf(10824, 10848, 10858, 10874, 10876, 10878, 10879, 10890, 10892, 10894).all { it in RepairPlan.PORTS })
    }

    /** REPRO 0.12.0-free-route (گزارش میدانی: ۲۴ از ۲۴ جواب، خروجی NL، باز E203): پشتیبان گرم با IP دیگر = قاعدهٔ Psiphon، پنجرهٔ ۶۰ ث. */
    @Test fun verifyRuleForWarmBackups() {
        val f = Plan.specs(Mode.Free, false, null).single()
        assertTrue("backup IP of the same country accepted", VerifyRule.accept(false, f.psiphon, false, f.foreign, "1.1.1.1", "2.2.2.2", "NL", false))
        assertFalse("Iran exit still rejected", VerifyRule.accept(false, f.psiphon, false, f.foreign, "1.1.1.1", "2.2.2.2", "IR", false))
        val ob = Plan.specs(Mode.Outline, false, null, MethodOpts().with("outline.branch", "free")).single()
        assertTrue(VerifyRule.accept(false, ob.psiphon, true, ob.foreign, "1.1.1.1", "3.3.3.3", "DE", false))
        assertEquals(60_000L, VerifyRule.windowMs(false, false, true)); assertEquals(25_000L, VerifyRule.windowMs(false, false, false)); assertEquals(55_000L, VerifyRule.windowMs(false, true, false))
    }

    @Test fun wiring() {
        fun src(n: String) = listOf(File("src/main/java/com/rahvpn/app/$n"), File("app/src/main/java/com/rahvpn/app/$n"), File("android/app/src/main/java/com/rahvpn/app/$n")).first { it.exists() }.readText()
        val e = src("Engines.kt")
        assertTrue("free mode runs the pick", e.contains("fun run(): Boolean = if (free) runFree() else") && e.contains("FreeConfigScan.pick(FreeIo("))
        assertTrue("engine config with dial-via", e.contains("cfg.writeText(FreeConfig.engineConfig(o.ranked, port, freeDialVia, bpb))"))
        assertTrue("exit country checked after connect", e.contains("if (!FreeConfig.exitOk(cc, t.loc))"))
        assertTrue("WARP via free config picks the config first", e.contains("if (!prepareFree()) { why = freeUp.why"))
        assertTrue("Outline/Direct free exit after the bypass", e.contains("if (!fu.runFree()) { why = fu.why"))
        assertTrue("free branch without NAT64", e.contains("if (v6 && !spec.pure && !spec.freeBranch)"))
        assertTrue("hybrid shared upstream", e.contains("val upPort = spec.upstream?.port ?: spec.freePort.takeIf { it > 0 }"))
        val s = src("RahVpnService.kt")
        assertTrue("free = Psiphon window", s.contains("VerifyRule.windowMs(w.psiphon, w.outline && !w.freeBranch, w.free || w.freeBranch)"))
        val a = src("App.kt")
        assertTrue("country saved", a.contains("+ Routes.FREE_COUNTRY_KEY"))
    }
}
