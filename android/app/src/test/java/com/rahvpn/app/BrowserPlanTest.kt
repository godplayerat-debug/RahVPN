package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * «مرورگرها» (مورد ۳): روش خارجی قفل‌شده، هویت جدا، امضای ثابت متفاوت، روش قبل از مرورگر و
 * fail-closed در همهٔ راه‌های نشت (بدون روش هیچ DNS/داده‌ای، افتادن روش یعنی توقف، خروجی نهایی
 * روش پروفایل حتی با VPN سیستم). فعال‌سازی فقط پشت دروازهٔ آزمون نشت هر بار باز شدن است.
 */
class BrowserPlanTest {
    private fun make(method: String = "tor", country: String = "",
                     seed: String = "0123456789abcdef0123456789abcdef",
                     id: String = "a1b2c3d4e5f60718", name: String = "مرورگر یک"): BrowserProfile {
        val (p, why) = BrowserPlan.tryCreate(id, name, method, country, seed, 1767000000)
        assertTrue(why, p != null)
        return p!!
    }

    /** واقعیت سالم کامل: روش بالا، پروکسی جواب می‌دهد، DNS راه‌دور، خروجی خارجی ثابت‌شده ≠ پایه. */
    private fun good() = BrowserFacts(methodConfigured = true, methodUp = true, proxyListening = true,
        remoteDns = true, proxyPort = 10901, exitIp = "185.10.20.30", exitCountry = "DE",
        baselineIp = "5.200.1.1", systemVpnUp = false)

    @Test fun wiredBehindLeakGateUnprovenNamed() {
        assertTrue(BrowserPlan.ACTIVATION_PROVEN)
        assertTrue(BrowserPlan.LEAK_GATE_REQUIRED)
        assertEquals(240, BrowserPlan.OPEN_DEADLINE_SEC) // hung engine cannot hold browser forever
        // debug 5b: engine + leak gate share ONE 240s budget; a later stage gets only what is left
        assertEquals(240_000L, BrowserPlan.openStageTimeoutMs(0, 999_999))
        assertEquals(30_000L, BrowserPlan.openStageTimeoutMs(0, 30_000))
        assertEquals(10_000L, BrowserPlan.openStageTimeoutMs(230_000, 30_000)) // leak stage capped by remainder
        assertEquals(0L, BrowserPlan.openStageTimeoutMs(240_000, 30_000))
        assertEquals(0L, BrowserPlan.openStageTimeoutMs(300_000, 30_000))
        assertEquals(0L, BrowserPlan.openStageTimeoutMs(0, 0))
        // debug 5b: any store problem blocks rewriting the profile file (corrupt != absent)
        assertTrue(BrowserPlan.storeWriteBlocked(listOf("پروفایل مرورگر خوانا نیست")))
        assertFalse(BrowserPlan.storeWriteBlocked(emptyList()))
        assertFalse(BrowserPlan.storeWriteBlocked(null))
        // debug 5b wiring: BrowserStore create/delete refuse on problems; leak stage shares the deadline
        fun srcOf(name: String) = (java.io.File("src/main/java/com/rahvpn/app/$name").takeIf { it.exists() }
            ?: java.io.File("app/src/main/java/com/rahvpn/app/$name")).readText()
        val bs = srcOf("BrowserStore.kt"); val bw = srcOf("BrowserWindowActivity.kt")
        assertTrue(bs.contains("if (BrowserPlan.storeWriteBlocked(problems)) // debug 5b: corrupt store is not absent"))
        assertTrue(bs.contains("if (BrowserPlan.storeWriteBlocked(problems)) // debug 5b: deleting would rewrite"))
        assertTrue(bw.contains("val leak = leakTest(openStartMs) // debug 5b"))
        assertTrue(bw.contains("done.await(capMs(60_000).coerceAtLeast(1), TimeUnit.MILLISECONDS) // debug 5b"))
        assertTrue(BrowserPlan.unprovenNotes.size >= 3)
        assertTrue(BrowserPlan.unprovenNotes.all { it.length > 20 })
        // اثبات‌نشده‌ها نام برده شده‌اند، پنهان نشده‌اند
        assertTrue(BrowserPlan.unprovenNotes.any { it.contains("ایرانسل") })
        assertTrue(BrowserPlan.unprovenNotes.any { it.contains("DNS") })
        assertTrue(BrowserPlan.unprovenNotes.any { it.contains("WebRTC") })
    }

    @Test fun onlyForeignDeterministicMethodsLock() {
        for (m in listOf("warp", "masque", "psiphon", "tor", "fenix", "ghost", "windscribe", "proton", "free", "smartai"))
            assertTrue(m, BrowserPlan.tryCreate("a1b2c3d4e5f60718", "x", m, "",
                "0123456789abcdef0123456789abcdef", 1).first != null)
        for (m in listOf("direct", "outline", "hybrid", "auto", "foreign", "gool", "route64", "", null)) {
            val (p, why) = BrowserPlan.tryCreate("a1b2c3d4e5f60718", "x", m, "",
                "0123456789abcdef0123456789abcdef", 1)
            assertNull(m, p); assertTrue(m, why.isNotEmpty())
        }
        assertTrue(BrowserPlan.methodOf("fenix")!!.needsAccount)
        assertTrue(BrowserPlan.methodOf("ghost")!!.needsAccount)
        assertTrue(BrowserPlan.methodOf("windscribe")!!.needsAccount)
        assertTrue(BrowserPlan.methodOf("proton")!!.needsAccount)
        assertFalse(BrowserPlan.methodOf("tor")!!.needsAccount)
        assertFalse(BrowserPlan.methodOf("free")!!.needsAccount)
        assertFalse(BrowserPlan.methodOf("smartai")!!.needsAccount)
        assertEquals("کانفیگ رایگان هوشمند", BrowserPlan.methodOf("smartai")!!.title)
    }

    @Test fun profileValidationAndIdentityIsolation() {
        assertNull(BrowserPlan.tryCreate("../evil", "x", "tor", "",
            "0123456789abcdef0123456789abcdef", 1).first)
        assertNull(BrowserPlan.tryCreate("A1B2C3D4E5F60718", "x", "tor", "",
            "0123456789abcdef0123456789abcdef", 1).first)
        assertNull(BrowserPlan.tryCreate("a1b2c3d4e5f60718", " ", "tor", "",
            "0123456789abcdef0123456789abcdef", 1).first)
        assertNull(BrowserPlan.tryCreate("a1b2c3d4e5f60718", "x".repeat(41), "tor", "",
            "0123456789abcdef0123456789abcdef", 1).first)
        assertNull(BrowserPlan.tryCreate("a1b2c3d4e5f60718", "x", "psiphon", "IR",
            "0123456789abcdef0123456789abcdef", 1).first)
        assertNull(BrowserPlan.tryCreate("a1b2c3d4e5f60718", "x", "tor", "", "xyz", 1).first)
        val p1 = make(); val p2 = make(id = "0011223344556677",
            seed = "fedcba9876543210fedcba9876543210", name = "دو")
        assertEquals("browsers/a1b2c3d4e5f60718", BrowserPlan.identityDir(p1))
        assertEquals("browsers/0011223344556677", BrowserPlan.identityDir(p2))
        assertNotEquals(BrowserPlan.identityDir(p1), BrowserPlan.identityDir(p2))
    }

    @Test fun fingerprintFixedAndDistinctNeverUniform() {
        val p1 = make(); val p2 = make(id = "0011223344556677",
            seed = "fedcba9876543210fedcba9876543210", name = "دو")
        val f1 = BrowserPlan.fingerprint(p1); val f1b = BrowserPlan.fingerprint(make())
        val f2 = BrowserPlan.fingerprint(p2)
        assertEquals(f1.userAgent, f1b.userAgent); assertEquals(f1.language, f1b.language)
        assertEquals(f1.hardwareConcurrency, f1b.hardwareConcurrency)
        assertEquals(f1.deviceMemoryGb, f1b.deviceMemoryGb)
        assertEquals(f1.screenWidth, f1b.screenWidth); assertEquals(f1.canvasSeed, f1b.canvasSeed)
        assertNotEquals(f1.canvasSeed, f2.canvasSeed)
        assertTrue(f1.userAgent != f2.userAgent || f1.language != f2.language ||
            f1.hardwareConcurrency != f2.hardwareConcurrency || f1.screenWidth != f2.screenWidth)
        val identities = (0 until 40).map {
            BrowserPlan.fingerprint(make(seed = "%08x0123456789abcdef01234567".format(it))).canvasSeed
        }.distinct()
        assertEquals(40, identities.size)
        val script = BrowserPlan.navigatorScript(f1)
        assertTrue(script.contains("hardwareConcurrency"))
        assertTrue(script.contains(f1.hardwareConcurrency.toString()))
        assertTrue(script.contains("deviceMemory")); assertTrue(script.contains("languages"))
        assertFalse(script.contains(p1.name))
    }

    @Test fun persistenceRoundTripAndTamperRejected() {
        val p1 = make(); val line = BrowserPlan.serialize(p1)!!
        val (back, _) = BrowserPlan.tryParse(line)
        assertEquals(p1.id, back!!.id); assertEquals(p1.method, back.method)
        assertEquals(p1.seed, back.seed); assertEquals(p1.name, back.name)
        assertNull(BrowserPlan.tryParse(line.replace("|tor|", "|direct|")).first)
        assertNull(BrowserPlan.tryParse(line.replace("0123456789abcdef", "0123456789abcde0")).first)
        assertNull(BrowserPlan.tryParse("hello").first)
        assertNull(BrowserPlan.tryParse(null).first)
    }

    @Test fun openGateFailsClosed() {
        val p1 = make()
        assertEquals(BrowserAction.Open, BrowserPlan.judgeOpen(p1, good()).action)
        fun closed(name: String, spoil: (BrowserFacts) -> BrowserFacts) {
            val v = BrowserPlan.judgeOpen(p1, spoil(good()))
            assertEquals(name, BrowserAction.StayClosed, v.action)
            assertTrue(name, v.reasonFa.isNotEmpty())
        }
        closed("method down") { it.copy(methodUp = false) }
        closed("proxy not listening") { it.copy(proxyListening = false) }
        closed("local DNS") { it.copy(remoteDns = false) }
        closed("exit probe failed") { it.copy(exitIp = null) }
        closed("exit country unknown") { it.copy(exitCountry = "") }
        closed("exit is Iran") { it.copy(exitCountry = "IR") }
        closed("exit is real IP") { it.copy(exitIp = it.baselineIp) }
        closed("reserved engine port") { it.copy(proxyPort = 10880) }
        closed("privileged port") { it.copy(proxyPort = 443) }
        // VPN سیستم روشن: خروجی نهایی باید مال روش پروفایل باشد، نه VPN سیستم
        closed("exit is system VPN exit") { it.copy(systemVpnUp = true, exitIp = it.baselineIp) }
        assertTrue(BrowserPlan.judgeOpen(p1, good().copy(systemVpnUp = true)).allowed)
        // کشور قفل‌شده باید با خروجی ثابت‌شده یکی باشد
        val pDe = make(method = "psiphon", country = "DE")
        // کشور جایی قفل نمی‌شود که انتخاب/اثباتش ممکن نیست (warp/masque/tor)
        for (m in listOf("warp", "masque", "tor")) {
            val (p, why) = BrowserPlan.tryCreate("a1b2c3d4e5f60718", "x", m, "DE",
                "0123456789abcdef0123456789abcdef", 1)
            assertNull(m, p); assertTrue(m, why.isNotEmpty())
        }
        for (m in listOf("psiphon", "fenix", "ghost", "windscribe", "proton", "free", "smartai"))
            assertTrue(m, BrowserPlan.tryCreate("a1b2c3d4e5f60718", "x", m, "DE",
                "0123456789abcdef0123456789abcdef", 1).first != null)
        // خروجی Tor با loc=T1 فقط برای Tor اثبات خارجی است
        assertTrue(BrowserPlan.judgeOpen(p1, good().copy(exitCountry = "T1")).allowed)
        assertEquals(BrowserAction.StayClosed,
            BrowserPlan.judgeOpen(make(method = "psiphon"), good().copy(exitCountry = "T1")).action)
        assertTrue(BrowserPlan.judgeOpen(pDe, good()).allowed)
        assertEquals(BrowserAction.StayClosed,
            BrowserPlan.judgeOpen(pDe, good().copy(exitCountry = "NL")).action)
        // روش حسابی بدون حساب: خاکستری با دلیل
        val vNoAcc = BrowserPlan.judgeOpen(make(method = "fenix"), good().copy(methodConfigured = false))
        assertEquals(BrowserAction.StayClosed, vNoAcc.action)
        assertTrue(vNoAcc.reasonFa.contains("حساب"))
        assertEquals(BrowserAction.StayClosed, BrowserPlan.judgeOpen(null, good()).action)
        assertEquals(BrowserAction.StayClosed, BrowserPlan.judgeOpen(p1, null).action)
    }

    @Test fun dropWhileOpenStopsNeverLeaks() {
        val p1 = make()
        assertEquals(BrowserAction.KeepOpen, BrowserPlan.judgeWhileOpen(p1, good()).action)
        fun closes(name: String, spoil: (BrowserFacts) -> BrowserFacts) {
            val v = BrowserPlan.judgeWhileOpen(p1, spoil(good()))
            assertEquals(name, BrowserAction.CloseNow, v.action)
            assertTrue(name, v.reasonFa.isNotEmpty())
        }
        closes("method dropped") { it.copy(methodUp = false) }
        closes("proxy dropped") { it.copy(proxyListening = false) }
        closes("DNS went local") { it.copy(remoteDns = false) }
        closes("exit probe lost") { it.copy(exitIp = null) }
        closes("exit became Iran") { it.copy(exitCountry = "ir") }
        closes("exit became baseline") { it.copy(exitIp = it.baselineIp) }
    }

    @Test fun launchOrderBrowserLastOnlyWhenAllowed() {
        val p1 = make()
        val steps = BrowserPlan.launchSteps(p1, good())
        assertEquals("create-browser", steps.last())
        assertTrue(steps.indexOf("start-locked-method") < steps.indexOf("create-browser"))
        assertTrue(steps.indexOf("verify-foreign-exit") < steps.indexOf("create-browser"))
        assertFalse(BrowserPlan.launchSteps(p1, good().copy(methodUp = false)).contains("create-browser"))
        assertEquals(listOf("close-browser", "stop-locked-method",
            "delete-identity-dir:browsers/a1b2c3d4e5f60718"), BrowserPlan.deleteSteps(p1).toList())
    }

    @Test fun navigationOnlyPublicHttpWhileHealthy() {
        assertTrue(BrowserPlan.judgeNavigation(true, "https://example.com/x").allowed)
        assertTrue(BrowserPlan.normalizeAddress("g").startsWith("https://duckduckgo.com/?q=g"))
        assertEquals("https://example.com", BrowserPlan.normalizeAddress("example.com"))
        assertEquals("https://example.com/x", BrowserPlan.normalizeAddress("https://example.com/x"))
        assertEquals(BrowserPlan.HOME_URL, BrowserPlan.normalizeAddress(""))
        assertTrue(BrowserPlan.normalizeAddress("hello world").contains("q=hello"))
        assertTrue(BrowserPlan.judgeNavigation(false, "about:blank").allowed)
        for (u in listOf("https://127.0.0.1/admin", "http://localhost:8080/", "https://192.168.1.1/",
            "https://10.0.0.5/", "https://[::1]/", "https://printer.local/", "file:///etc/passwd",
            "javascript:alert(1)", "data:text/html,hi", "chrome://settings",
            "https://user:pass@example.com/", "ftp://example.com/", "", null))
            assertFalse(u, BrowserPlan.judgeNavigation(true, u).allowed)
        // proactive A: inet_aton numeric forms, *.localhost, mapped/NAT64 IPv6, special ranges
        for (u in listOf("https://127.1/", "https://10.1/", "https://192.168.1/", "https://0177.0.0.1/",
            "https://0x7f000001/", "https://2130706433/", "https://foo.localhost/", "https://localhost./",
            "https://[::ffff:7f00:1]/", "https://[::ffff:127.0.0.1]/", "https://[64:ff9b::a9fe:a9fe]/",
            "https://198.18.0.1/", "https://224.0.0.1/", "https://192.0.0.1/", "https://printer.internal/"))
            assertFalse(u, BrowserPlan.judgeNavigation(true, u).allowed)
        for (u in listOf("https://8.8.8.8/", "https://example.com/", "https://[2606:4700:4700::1111]/"))
            assertTrue(u, BrowserPlan.judgeNavigation(true, u).allowed)
        assertEquals(BrowserAction.CloseNow,
            BrowserPlan.judgeNavigation(false, "https://example.com/").action)
    }

    @Test fun leakTestVerdictFailsClosed() {
        val p1 = make()
        fun leakGood() = BrowserLeakFacts(deadProxyFailed = true, liveExitIp = "185.10.20.30",
            liveExitCountry = "DE", baselineIp = "5.200.1.1", webRtcChecked = true,
            webRtcCandidates = emptyArray())
        assertEquals(BrowserAction.Open, BrowserPlan.judgeLeakTest(p1, leakGood()).action)
        fun closed(name: String, f: BrowserLeakFacts) {
            val v = BrowserPlan.judgeLeakTest(p1, f)
            assertEquals(name, BrowserAction.StayClosed, v.action)
            assertTrue(name, v.reasonFa.isNotEmpty())
        }
        closed("dead proxy still loaded", BrowserLeakFacts(deadProxyFailed = false,
            liveExitIp = "185.10.20.30", liveExitCountry = "DE", baselineIp = "5.200.1.1",
            webRtcChecked = true, webRtcCandidates = emptyArray()))
        closed("live trace failed", BrowserLeakFacts(deadProxyFailed = true, liveExitIp = null,
            liveExitCountry = "DE", baselineIp = "5.200.1.1", webRtcChecked = true,
            webRtcCandidates = emptyArray()))
        closed("live exit Iran", BrowserLeakFacts(deadProxyFailed = true, liveExitIp = "185.10.20.30",
            liveExitCountry = "IR", baselineIp = "5.200.1.1", webRtcChecked = true,
            webRtcCandidates = emptyArray()))
        closed("live exit baseline", BrowserLeakFacts(deadProxyFailed = true, liveExitIp = "5.200.1.1",
            liveExitCountry = "DE", baselineIp = "5.200.1.1", webRtcChecked = true,
            webRtcCandidates = emptyArray()))
        closed("webrtc not checked", BrowserLeakFacts(deadProxyFailed = true, liveExitIp = "185.10.20.30",
            liveExitCountry = "DE", baselineIp = "5.200.1.1", webRtcChecked = false,
            webRtcCandidates = emptyArray()))
        closed("webrtc srflx baseline", BrowserLeakFacts(deadProxyFailed = true, liveExitIp = "185.10.20.30",
            liveExitCountry = "DE", baselineIp = "5.200.1.1", webRtcChecked = true,
            webRtcCandidates = arrayOf("candidate:1 1 udp 123 5.200.1.1 54321 typ srflx raddr 0.0.0.0 rport 0")))
        closed("webrtc raw host", BrowserLeakFacts(deadProxyFailed = true, liveExitIp = "185.10.20.30",
            liveExitCountry = "DE", baselineIp = "5.200.1.1", webRtcChecked = true,
            webRtcCandidates = arrayOf("candidate:2 1 udp 123 192.168.1.7 54321 typ host")))
        assertTrue(BrowserPlan.judgeLeakTest(p1, BrowserLeakFacts(deadProxyFailed = true,
            liveExitIp = "185.10.20.30", liveExitCountry = "DE", baselineIp = "5.200.1.1",
            webRtcChecked = true,
            webRtcCandidates = arrayOf("candidate:3 1 udp 123 abc.local 54321 typ host"))).allowed)
        assertEquals(BrowserAction.StayClosed, BrowserPlan.judgeLeakTest(p1, null).action)
        assertEquals(BrowserAction.StayClosed, BrowserPlan.judgeLeakTest(null, leakGood()).action)
        assertEquals("Europe/Berlin", BrowserPlan.timezoneFor("DE"))
        assertNull(BrowserPlan.timezoneFor("IR")); assertNull(BrowserPlan.timezoneFor(null))
        assertNull(BrowserPlan.timezoneFor("XX"))
        assertTrue(BrowserPlan.webRtcProbeScript.contains("RTCPeerConnection"))
        assertTrue(BrowserPlan.webRtcProbeScript.contains("__rahLeak"))
    }

    @Test fun searchEnginesSettingsSuggestionsParity() {
        assertEquals("duckduckgo", BrowserPlan.engineOf(null).id)
        assertEquals("duckduckgo", BrowserPlan.engineOf("nope").id)
        assertEquals("google", BrowserPlan.engineOf("GOOGLE").id)
        assertEquals("https://www.google.com/search?q=a%20b%26c",
            BrowserPlan.searchUrlFor("google", "a b&c", false))
        assertEquals("https://www.bing.com/images/search?q=x",
            BrowserPlan.searchUrlFor("bing", "x", true))
        assertEquals("https://search.brave.com/search?q=hello%20world",
            BrowserPlan.normalizeAddress("hello world", "brave"))
        assertEquals("https://example.com",
            BrowserPlan.normalizeAddress("example.com", "google", true)) // images never hijacks a domain
        for (e in BrowserPlan.SEARCH_ENGINES) {
            assertTrue(BrowserPlan.suggestUrlFor(e.id, "a b").startsWith("https://"))
            assertTrue(BrowserPlan.suggestUrlFor(e.id, "a b").contains("a%20b"))
        }
        val bs = BrowserPlan.parseSettings(
            "searchEngine=bing\nonlineSuggestions=1\ntextZoom=999\njunk line\nfoo=bar\n")
        assertEquals("bing", bs.searchEngineId); assertTrue(bs.onlineSuggestions)
        assertEquals(200, bs.textZoom); assertTrue(bs.showShortcuts); assertFalse(bs.faviconTiles)
        assertEquals("bing", BrowserPlan.parseSettings(BrowserPlan.serializeSettings(bs)).searchEngineId)
        assertFalse(BrowserPlan.parseSettings(null).onlineSuggestions)
        assertFalse(BrowserPlan.parseSettings(null).faviconTiles)
        assertEquals("duckduckgo", BrowserPlan.parseSettings("searchEngine=evil").searchEngineId)
        assertEquals(listOf("vpn free", "vpn چی"),
            BrowserPlan.parseSuggestions("[\"vpn\",[\"vpn free\",\"vpn \\u0686\\u06cc\"]]").toList())
        assertEquals(0, BrowserPlan.parseSuggestions("not json").size)
        assertEquals(0, BrowserPlan.parseSuggestions(null).size)
        assertEquals(0, BrowserPlan.parseSuggestions("[\"q\",[]]").size)
        assertEquals(listOf("https://example.com/", "https://example.org/x"),
            BrowserPlan.localSuggestions("example",
                arrayOf("https://example.com/\tExample", BrowserPlan.TRACE_URL),
                arrayOf("https://example.com/", "https://example.org/x")).toList())
        assertEquals("", BrowserPlan.parseRecord("https://a.com/")[1])
        assertEquals("https://a.com/\ttitlex", BrowserPlan.makeRecord("https://a.com/", "ti\ttle\nx"))
        assertEquals("T", BrowserPlan.parseRecord(BrowserPlan.makeRecord("https://a.com/", "T"))[1])
        assertEquals("f (3).zip",
            BrowserPlan.uniqueDownloadName("f.zip", listOf("f.zip", "f (2).zip")))
        assertEquals("download", BrowserPlan.uniqueDownloadName("", emptyList()))
        // proactive A: case-insensitive, separators/trailing dots/reserved names sanitized in the plan
        assertEquals("F (2).ZIP", BrowserPlan.uniqueDownloadName("F.ZIP", listOf("f.zip")))
        assertEquals("x", BrowserPlan.uniqueDownloadName("../x", emptyList()))
        assertEquals("file.zip", BrowserPlan.uniqueDownloadName("file.zip.", emptyList()))
        assertEquals("_CON", BrowserPlan.uniqueDownloadName("CON", emptyList()))
        assertEquals("download", BrowserPlan.uniqueDownloadName("...", emptyList()))
        val home = BrowserPlan.embeddedHomeHtml("هویت ۱", "Tor", "NL",
            arrayOf("https://example.com/\tExample"), emptyArray(),
            BrowserSettings(searchEngineId = "google"))
        assertTrue(home.contains("google.com/search") && home.contains("Example"))
        assertTrue(home.contains("class=tile") && !home.contains("favicon.ico"))
        assertFalse(home.contains("duckduckgo.com")); assertFalse(home.contains("cdn-cgi/trace"))
    }

    @Test fun androidParityTraceHomeNormalize() {
        // the two Android privacy regressions: trace must be blocked, home is internal + country-only
        assertFalse(BrowserPlan.judgeNavigation(true,
            "https://www.cloudflare.com/cdn-cgi/trace").allowed)
        assertFalse(BrowserPlan.judgeNavigation(true,
            "https://example.com/foo/cdn-cgi/trace/").allowed)
        assertFalse(BrowserPlan.isRecordableUrl("https://x.com/cdn-cgi/trace"))
        assertTrue(BrowserPlan.isRecordableUrl("https://example.com/"))
        assertEquals("about:rah-home", BrowserPlan.HOME_URL)
        assertEquals(BrowserPlan.HOME_URL, BrowserPlan.normalizeAddress(""))
        assertEquals(BrowserPlan.HOME_URL, BrowserPlan.normalizeAddress("about:blank"))
        assertEquals("https://example.com:8080/x",
            BrowserPlan.normalizeAddress("example.com:8080/x"))
        assertTrue(BrowserPlan.normalizeAddress("example..com").contains("q=example..com"))
        assertTrue(BrowserPlan.normalizeAddress("-x.com").contains("q=-x.com"))
        assertTrue(BrowserPlan.normalizeAddress("hello world", "google")
            .startsWith("https://www.google.com/search?q=hello"))
        assertEquals("file:///etc/passwd", BrowserPlan.normalizeAddress("file:///etc/passwd"))
        assertFalse(BrowserPlan.judgeNavigation(true,
            BrowserPlan.normalizeAddress("javascript:alert(1)")).allowed)
        assertEquals("", BrowserPlan.addressDisplay(BrowserPlan.TRACE_URL, false))
        assertEquals("خارجی", BrowserPlan.exitCountryDisplay("T1"))
        val home = BrowserPlan.embeddedHomeHtml("n", "Tor", "NL",
            arrayOf("https://example.com/"), emptyArray(), BrowserSettings())
        assertTrue(home.contains("NL") && !home.contains("cdn-cgi/trace"))
        assertTrue(home.contains("duckduckgo.com") && home.contains("onsubmit"))
    }

    @Test fun browserEngineSpecIsStandalonePerProfile() {
        val psiphon = BrowserPlan.tryCreate("a1b2c3d4e5f60718", "p", "psiphon", "DE", "0123456789abcdef0123456789abcdef", 1767000000).first!!
        val spec = Plan.browserSpec(psiphon, 10901)!!
        assertEquals(10901, spec.port)
        assertEquals("browser-a1b2c3d4e5f60718-psiphon", spec.name)
        assertEquals("DE", spec.region)
        val tor = BrowserPlan.tryCreate("b2c3d4e5f6071829", "t", "tor", "", "fedcba9876543210fedcba9876543210", 1767000000).first!!
        val torSpec = Plan.browserSpec(tor, 10921)!!
        assertEquals(Spec.Kind.Tor, torSpec.kind)
        assertEquals("browser-b2c3d4e5f6071829-tor", torSpec.name)
        assertNull(Plan.browserSpec(tor, 10880)) // reserved engine port
        val smart = BrowserPlan.tryCreate("c3d4e5f60718293a", "s", "smartai", "DE", "0123456789abcdef0123456789abcdef", 1767000000).first!!
        val smartSpec = Plan.browserSpec(smart, 10941)!!
        assertEquals(Spec.Kind.SmartAi, smartSpec.kind)
        assertEquals("browser-c3d4e5f60718293a-smartai", smartSpec.name)
        assertEquals("DE", smartSpec.region); assertEquals(10941, smartSpec.port)
        // ghost uplinks of a browser profile live on its own ports/names
        val ups = Plan.ghostUplinks(10931, "browser-x-up")
        assertEquals(listOf(10931, 10932, 10933, 10934), ups.map { it.port })
        assertTrue(ups.all { it.name.startsWith("browser-x-up-") })
        // main-connection uplinks unchanged
        assertEquals(listOf(10886, 10887, 10888, 10889), Plan.ghostUplinks().map { it.port })
    }

    private fun BrowserFacts.copy(methodConfigured: Boolean = this.methodConfigured,
        methodUp: Boolean = this.methodUp, proxyListening: Boolean = this.proxyListening,
        remoteDns: Boolean = this.remoteDns, proxyPort: Int = this.proxyPort,
        exitIp: String? = this.exitIp, exitCountry: String? = this.exitCountry,
        baselineIp: String? = this.baselineIp, systemVpnUp: Boolean = this.systemVpnUp) =
        BrowserFacts(methodConfigured, methodUp, proxyListening, remoteDns, proxyPort,
            exitIp, exitCountry, baselineIp, systemVpnUp)
}
