package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** 0.13.0 Android: بخش تنظیمات روش‌های تازه (Tor/فینیکس/Ghostunnel/Windscribe/Proton/کانفیگ) — حساب خالص ModeUiPlan. */
class ModeUiPlanTest {
    @Test fun newModesHaveSectionsOldModesDoNot() {
        assertEquals(ModeUiPlan.Section.Tor, ModeUiPlan.sectionFor(Mode.Tor))
        assertEquals(ModeUiPlan.Section.Fenix, ModeUiPlan.sectionFor(Mode.Fenix))
        assertEquals(ModeUiPlan.Section.Ghost, ModeUiPlan.sectionFor(Mode.Ghost))
        assertEquals(ModeUiPlan.Section.Windscribe, ModeUiPlan.sectionFor(Mode.Windscribe))
        assertEquals(ModeUiPlan.Section.Proton, ModeUiPlan.sectionFor(Mode.Proton))
        assertEquals(ModeUiPlan.Section.Free, ModeUiPlan.sectionFor(Mode.FreeConfig))
        assertEquals(ModeUiPlan.Section.SmartAi, ModeUiPlan.sectionFor(Mode.SmartAi))
        // Veilora deferred: no settings section while hidden
        assertEquals(ModeUiPlan.Section.None, ModeUiPlan.sectionFor(Mode.Veilora))
        for (m in listOf(Mode.Auto, Mode.Foreign, Mode.WireGuard, Mode.Masque, Mode.Psiphon,
            Mode.Gool, Mode.Direct, Mode.Hybrid))
            assertEquals(m.name, ModeUiPlan.Section.None, ModeUiPlan.sectionFor(m))
    }

    @Test fun wgSourcesOnlyForImportedConfigModes() {
        assertEquals(WgConfigPlan.Source.Windscribe, ModeUiPlan.sourceFor(Mode.Windscribe))
        assertEquals(WgConfigPlan.Source.Proton, ModeUiPlan.sourceFor(Mode.Proton))
        assertEquals(WgConfigPlan.Source.Free, ModeUiPlan.sourceFor(Mode.FreeConfig))
        assertNull(ModeUiPlan.sourceFor(Mode.Tor))
        assertNull(ModeUiPlan.sourceFor(Mode.Fenix))
        assertNull(ModeUiPlan.sourceFor(Mode.Ghost))
        assertNull(ModeUiPlan.sourceFor(Mode.Veilora))
        assertNull(ModeUiPlan.sourceFor(Mode.SmartAi))
        assertNull(ModeUiPlan.sourceFor(Mode.Auto))
    }

    @Test fun manualBridgesOnlyForManualAndWebtunnel() {
        assertTrue(ModeUiPlan.needsManualBridges("manual"))
        assertTrue(ModeUiPlan.needsManualBridges("webtunnel"))
        assertFalse(ModeUiPlan.needsManualBridges("snowflake"))
        assertFalse(ModeUiPlan.needsManualBridges("obfs4"))
        assertFalse(ModeUiPlan.needsManualBridges("auto"))
        assertFalse(ModeUiPlan.needsManualBridges(null))
    }

    @Test fun bridgeLineWarnsOnlyWhenManualHasNone() {
        assertTrue(ModeUiPlan.bridgeLine("manual", "").startsWith("⚠"))
        assertTrue(ModeUiPlan.bridgeLine("webtunnel", "garbage line").startsWith("⚠"))
        assertFalse(ModeUiPlan.bridgeLine("snowflake", "").startsWith("⚠"))
        val one = "obfs4 37.218.245.14:38224 D9A82D2F9C2F65A18407B1D2B764F130847F8B5D cert=abc iat-mode=0"
        assertTrue(ModeUiPlan.bridgeLine("manual", one).startsWith("1 "))
        assertTrue(ModeUiPlan.bridgeLine("manual", "$one\n$one").startsWith("1 "))   // تکراری یک بار
    }

    @Test fun ghostFormValidation() {
        assertNull(ModeUiPlan.ghostSignInError("a@b.co", "secret", ""))
        assertNull(ModeUiPlan.ghostSignInError("a@b.co", "secret", "123 456"))
        assertNull(ModeUiPlan.ghostSignInError("a@b.co", "secret", null))
        assertTrue(ModeUiPlan.ghostSignInError("not-an-email", "secret", "")!!.contains("ایمیل"))
        assertTrue(ModeUiPlan.ghostSignInError("a@b", "secret", "")!!.contains("ایمیل"))
        assertTrue(ModeUiPlan.ghostSignInError("a b@c.co", "secret", "")!!.contains("ایمیل"))
        assertTrue(ModeUiPlan.ghostSignInError("a@b.co", "", "")!!.contains("رمز"))
        assertTrue(ModeUiPlan.ghostSignInError("a@b.co", null, "")!!.contains("رمز"))
        assertTrue(ModeUiPlan.ghostSignInError("a@b.co", "secret", "12345")!!.contains("دومرحله‌ای"))
        assertTrue(ModeUiPlan.ghostSignInError("a@b.co", "secret", "123456789")!!.contains("دومرحله‌ای"))
        assertTrue(ModeUiPlan.ghostSignInError("a@b.co", "secret", "abcdef")!!.contains("دومرحله‌ای"))
    }

    @Test fun fenixPasteAcceptsUrlOrBareCode() {
        assertNull(ModeUiPlan.fenixPasteError("https://accounts.firefox.com/oauth/success/x?code=abc123&state=y"))
        assertNull(ModeUiPlan.fenixPasteError("  abc12345  "))
        assertTrue(ModeUiPlan.fenixPasteError("") != null)
        assertTrue(ModeUiPlan.fenixPasteError(null) != null)
        assertTrue(ModeUiPlan.fenixPasteError("short") != null)
        assertTrue(ModeUiPlan.fenixPasteError("two words here") != null)
    }

    @Test fun configPasteNeedsInterfaceAndPeer() {
        assertNull(ModeUiPlan.configPasteError("[Interface]\nPrivateKey = x\n[Peer]\nPublicKey = y"))
        assertNull(ModeUiPlan.configPasteError("[interface]\n[peer]"))
        assertTrue(ModeUiPlan.configPasteError("[Interface]\nPrivateKey = x") != null)
        assertTrue(ModeUiPlan.configPasteError("hello") != null)
        assertTrue(ModeUiPlan.configPasteError("") != null)
        assertTrue(ModeUiPlan.configPasteError(null) != null)
    }

    @Test fun importSizeCap() {
        assertTrue(ModeUiPlan.importSizeOk(1))
        assertTrue(ModeUiPlan.importSizeOk(ModeUiPlan.MAX_IMPORT_BYTES))
        assertFalse(ModeUiPlan.importSizeOk(0))
        assertFalse(ModeUiPlan.importSizeOk(ModeUiPlan.MAX_IMPORT_BYTES + 1))
        assertEquals(256 * 1024, ModeUiPlan.MAX_IMPORT_BYTES)
    }

    @Test fun importSummaryCountsAndCountries() {
        assertTrue(ModeUiPlan.importSummary(0, emptyList()).contains("هنوز"))
        assertEquals("3 سرور آمادهٔ اتصال (DE، NL)", ModeUiPlan.importSummary(3, listOf("NL", "DE", "DE", null, "xx")))
        assertEquals("1 سرور آمادهٔ اتصال", ModeUiPlan.importSummary(1, listOf(null)))
    }

    @Test fun fenixCountryOptionsKeepSavedPick() {
        val opts = ModeUiPlan.fenixCountryOptions("DE") { it }
        assertEquals(FenixPlan.MOZILLA_PICK, opts[0].id)
        assertEquals(FenixPlan.FASTEST_PICK, opts[1].id)
        assertEquals(1, opts.count { it.id == "DE" })
        // کشور ذخیره‌شدهٔ بیرون از فهرست رایج هم گم نمی‌شود
        assertTrue(ModeUiPlan.fenixCountryOptions("NZ") { it }.any { it.id == "NZ" })
        // axis2: no invented cold-start countries (11 of the old hardcoded 17 are locked/absent
        // in the live Mozilla list); invalid saved = mozilla pick only, saved country kept
        val bad = ModeUiPlan.fenixCountryOptions("junk!") { it }
        assertEquals(2, bad.size)
        assertEquals(listOf("mozilla", "fastest", "DE"), opts.map { it.id })
        assertFalse(ModeUiPlan.fenixCountryOptions("mozilla") { it }.any { it.id == "NL" || it.id == "GB" })
        // field1: full Mozilla list when known — never truncated
        val known = listOf("US", "DE", "JP", "BR", "ZA", "IN", "KR", "MX", "AR", "CL", "CO", "PE", "PH", "ID", "MY", "SG", "TH", "VN", "TR", "PL")
        val full = ModeUiPlan.fenixCountryOptions("DE", known) { it }
        assertEquals(2 + known.size, full.size)
        assertTrue(full.any { it.id == "BR" } && full.any { it.id == "ZA" })
        // saved pick outside the known list is kept
        assertTrue(ModeUiPlan.fenixCountryOptions("NZ", known) { it }.any { it.id == "NZ" })
    }

    @Test fun ghostCountryOptionsKeepSavedPick() {
        val opts = ModeUiPlan.ghostCountryOptions("AU") { it }
        assertEquals(GhostPlan.AUTO_PICK, opts[0].id)
        assertEquals(GhostPlan.FASTEST_PICK, opts[1].id)
        assertEquals(1, opts.count { it.id == "AU" })
        assertTrue(ModeUiPlan.ghostCountryOptions("DE") { it }.any { it.id == "DE" })
        assertEquals(1, ModeUiPlan.ghostCountryOptions("FAST") { it }.count { it.id == "FAST" })
        // فهرست سرور خوانده‌شده جای پیش‌فرض‌ها را می‌گیرد
        val known = ModeUiPlan.ghostCountryOptions("", listOf("DE", "NL")) { it }
        assertEquals(listOf("", "FAST", "DE", "NL"), known.map { it.id })
        // رگرسیون کرش کانفیگ رایگان→Ghost: ورودی خراب سرور/کش/تنظیمات گزینهٔ جعلی یا تکراری نمی‌سازد
        val dirty = ModeUiPlan.ghostCountryOptions("XX", listOf("", "FAST", "de", "D1", "DEU", "DE", "DE")) { it }
        assertEquals(listOf("", "FAST", "DE"), dirty.map { it.id })
        assertEquals(listOf("", "FAST", "GB"), ModeUiPlan.ghostCountryOptions("uk", listOf("GB")) { it }.map { it.id })
    }

    @Test fun wgCountryOptionsFromImportedCountries() {
        val opts = ModeUiPlan.wgCountryOptions(listOf("NL", "DE", "DE", null, "xx"), "") { it }
        assertEquals(listOf("", "FAST", "DE", "NL"), opts.map { it.id })
        // انتخاب ذخیره‌شده حتی بدون کانفیگ آن کشور می‌ماند
        val kept = ModeUiPlan.wgCountryOptions(emptyList(), "FR") { it }
        assertEquals(listOf("", "FAST", "FR"), kept.map { it.id })
        // نام کشور در عنوان می‌آید
        assertTrue(ModeUiPlan.wgCountryOptions(listOf("DE"), "") { "آلمان" }.any { it.title.contains("آلمان") })
    }

    @Test fun accountAndQuotaLines() {
        assertEquals("حساب فایرفاکس: وارد نشده‌اید", ModeUiPlan.accountLine("فایرفاکس", false, "10 گیگ"))
        assertEquals("حساب Ghostunnel: وارد شده‌اید", ModeUiPlan.accountLine("Ghostunnel", true, null))
        assertEquals("حساب Ghostunnel: وارد شده‌اید — 2 گیگ مانده", ModeUiPlan.accountLine("Ghostunnel", true, "2 گیگ مانده"))
        assertEquals("حجم باقی‌مانده هنوز خوانده نشده", ModeUiPlan.quotaLine(null))
        assertEquals("حجم باقی‌مانده هنوز خوانده نشده", ModeUiPlan.quotaLine("  "))
        assertEquals("2 گیگ مانده", ModeUiPlan.quotaLine(" 2 گیگ مانده "))
    }

    @Test fun connectGateBlocksUnconfiguredAccountModes() {
        // بدون حساب/کانفیگ: دلیل فارسی، دکمه خاکستری؛ با حساب/کانفیگ: مجاز
        assertTrue(ModeUiPlan.connectGate(Mode.Fenix, false, true, 5)!!.contains("فایرفاکس"))
        assertEquals(null, ModeUiPlan.connectGate(Mode.Fenix, true, false, 0))
        assertTrue(ModeUiPlan.connectGate(Mode.Ghost, true, false, 5)!!.contains("Ghostunnel"))
        assertEquals(null, ModeUiPlan.connectGate(Mode.Ghost, false, true, 0))
        for (m in listOf(Mode.Windscribe, Mode.Proton)) {
            assertTrue(ModeUiPlan.connectGate(m, true, true, 0)!!.contains("پایین صفحه"))
            assertEquals(null, ModeUiPlan.connectGate(m, false, false, 1))
        }
        assertTrue(ModeUiPlan.connectGate(Mode.Windscribe, true, true, 0)!!.contains("حساب رایگان بسازید"))
        // کانفیگ رایگان خودکار گرفته می‌شود؛ بدون کانفیگ وارداتی هم دکمه فعال است
        assertEquals(null, ModeUiPlan.connectGate(Mode.FreeConfig, false, false, 0))
        assertEquals(null, ModeUiPlan.connectGate(Mode.SmartAi, false, false, 0))
        // Veilora deferred: gate stays closed with or without a captured link (cannot connect while hidden)
        assertTrue(ModeUiPlan.connectGate(Mode.Veilora, true, true, 5)!!.contains("Veilora"))
        assertTrue(ModeUiPlan.connectGate(Mode.Veilora, true, true, 5, veiloraHasLink = false)!!.contains("پایین صفحه"))
        assertTrue(ModeUiPlan.connectGate(Mode.Veilora, false, false, 0, veiloraHasLink = true)!!.contains("Veilora"))
        // روش‌های بدون حساب همیشه مجازند
        for (m in listOf(Mode.Auto, Mode.Foreign, Mode.WireGuard, Mode.Masque, Mode.Psiphon, Mode.Gool, Mode.Direct, Mode.Hybrid))
            assertEquals(null, ModeUiPlan.connectGate(m, false, false, 0))
        // Tor: پل داخلی مجاز؛ دستی/وب‌تونل بدون پل معتبر مسدود، با پل مجاز
        assertEquals(null, ModeUiPlan.connectGate(Mode.Tor, false, false, 0, "snowflake", ""))
        assertTrue(ModeUiPlan.connectGate(Mode.Tor, false, false, 0, "manual", "")!!.contains("پل"))
        assertTrue(ModeUiPlan.connectGate(Mode.Tor, false, false, 0, "webtunnel", "obfs4 1.2.3.4:443 ABC")!!.contains("پل"))
    }

    /** تراشه‌ها هرگز خاکستری نمی‌شوند: هنگام اتصال کلیک روش دیگر = سوییچ مستقیم (مثل ویندوز)؛ دروازه فقط دکمهٔ اتصال/سوییچ است. */
    @Test fun chipTapNeverGreyed() {
        assertEquals(ModeUiPlan.ChipTap.Select, ModeUiPlan.chipTap(off = true, same = false))
        assertEquals(ModeUiPlan.ChipTap.Switch, ModeUiPlan.chipTap(off = false, same = false))
        assertEquals(ModeUiPlan.ChipTap.Already, ModeUiPlan.chipTap(off = false, same = true))
        assertEquals(ModeUiPlan.ChipTap.Already, ModeUiPlan.chipTap(off = true, same = true))
    }

    /** تنظیمات/ورود هنگام اتصال باز است؛ فقط کار برگشت‌ناپذیر تأیید می‌خواهد. */
    @Test fun settingsUsableWhileConnected() {
        assertTrue(ModeUiPlan.settingsActionAllowed(connected = true, destructive = false, confirmed = false))
        assertTrue(ModeUiPlan.settingsActionAllowed(connected = false, destructive = false, confirmed = false))
        assertFalse(ModeUiPlan.settingsActionAllowed(connected = true, destructive = true, confirmed = false))
        assertTrue(ModeUiPlan.settingsActionAllowed(connected = true, destructive = true, confirmed = true))
    }

    /** ضربهٔ تند پشت‌سرهم فقط یکی مؤثر است؛ بعد از فاصلهٔ امن دوباره مجاز. */
    @Test fun rapidTapDebounced() {
        assertTrue(ModeUiPlan.tapAllowed(0, 10_000))
        assertFalse(ModeUiPlan.tapAllowed(10_000, 10_100))
        assertFalse(ModeUiPlan.tapAllowed(10_000, 10_799))
        assertTrue(ModeUiPlan.tapAllowed(10_000, 10_800))
    }

    // 2026-12-29 owner item 6: Ghostunnel country / protocol change while connected reconnects (was: next connect only)
    @Test fun ghostSettingChangeReconnectsLiveGhost() {
        assertTrue(ModeUiPlan.reconnectOnSetting(true, true))
        assertFalse(ModeUiPlan.reconnectOnSetting(false, true))
        assertFalse(ModeUiPlan.reconnectOnSetting(true, false))
        val src = (java.io.File("src/main/java/com/rahvpn/app/MainActivity.kt").takeIf { it.exists() } ?: java.io.File("app/src/main/java/com/rahvpn/app/MainActivity.kt")).readText()
        assertEquals(2, Regex("""updateMode\(\); ghostSettingChanged\(""").findAll(src).count())
        assertTrue(src.contains("if (!ModeUiPlan.reconnectOnSetting(live, uses))"))
    }
}
