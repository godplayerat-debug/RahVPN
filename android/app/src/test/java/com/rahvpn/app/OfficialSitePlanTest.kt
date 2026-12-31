package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** مرورگر داخلی سایت رسمی: فهرست میزبان مجاز، راهنمای فارسی، موفقیت فینیکس، دانلود .conf. */
class OfficialSitePlanTest {
    private val proton = OfficialSitePlan.Site.Proton
    private val winds = OfficialSitePlan.Site.Windscribe
    private val fenix = OfficialSitePlan.Site.Fenix
    private val veilora = OfficialSitePlan.Site.Veilora
    private val windsSignup = OfficialSitePlan.Site.WindscribeSignup

    @Test fun sitesAndStartUrls() {
        assertEquals(proton, OfficialSitePlan.Site.of("proton"))
        assertEquals(winds, OfficialSitePlan.Site.of(" Windscribe "))
        assertEquals(fenix, OfficialSitePlan.Site.of("fenix"))
        assertEquals(null, OfficialSitePlan.Site.of("ghost"))
        assertEquals(veilora, OfficialSitePlan.Site.of("veilora"))
        assertEquals("https://my.veilora.net/", veilora.startUrl)
        assertEquals(null, veilora.source)
        // Windows GeneratorUrl parity (shared generator URLs, both platforms)
        assertEquals("https://account.protonvpn.com/downloads#wireguard-configuration", proton.startUrl)
        assertEquals("https://windscribe.com/myaccount/config-generator#wireguard", winds.startUrl)
        assertEquals(null, fenix.startUrl)   // از FenixNet.signInUrl (PKCE تازه) می‌آید
        assertEquals(WgConfigPlan.Source.Proton, proton.source)
        assertEquals(WgConfigPlan.Source.Windscribe, winds.source)
        assertEquals(null, fenix.source)
        // ساخت حساب رایگان Windscribe: صفحهٔ رسمی ثبت‌نام، بدون گرفتن کانفیگ (رمز فقط همان‌جا زده می‌شود)
        assertEquals(windsSignup, OfficialSitePlan.Site.of("windscribe-signup"))
        assertEquals("https://windscribe.com/signup", windsSignup.startUrl)
        assertEquals(null, windsSignup.source)
        assertTrue(OfficialSitePlan.allowed(windsSignup, "https://windscribe.com/signup"))
        assertTrue(OfficialSitePlan.allowed(windsSignup, "https://www.windscribe.com/myaccount"))
        assertFalse(OfficialSitePlan.allowed(windsSignup, "https://windscribe.com.evil.example/signup"))
        assertFalse(OfficialSitePlan.allowed(windsSignup, "http://windscribe.com/signup"))
        assertFalse(OfficialSitePlan.importableDownload(windsSignup, "https://windscribe.com/x.conf"))
        assertFalse(OfficialSitePlan.needsGeneratorRedirect(windsSignup, "https://windscribe.com/myaccount"))
        assertTrue(OfficialSitePlan.guide(windsSignup).joinToString(" ").contains("نمی‌بیند و ذخیره نمی‌کند"))
        assertTrue(OfficialSitePlan.guide(windsSignup).joinToString(" ").contains("ورود به Windscribe"))
    }

    @Test fun allowlistHttpsOnly() {
        assertTrue(OfficialSitePlan.allowed(proton, "https://account.protonvpn.com/downloads"))
        assertTrue(OfficialSitePlan.allowed(proton, "https://account.proton.me/login"))
        assertTrue(OfficialSitePlan.allowed(winds, "https://windscribe.com/getconfig/wireguard"))
        assertTrue(OfficialSitePlan.allowed(winds, "https://www.windscribe.com/login"))
        assertTrue(OfficialSitePlan.allowed(fenix, "https://accounts.firefox.com/authorization?x=1"))
        assertTrue(OfficialSitePlan.allowed(veilora, "https://my.veilora.net/dashboard"))
        assertTrue(OfficialSitePlan.allowed(veilora, "https://veilora.net/free-configs"))
        assertFalse(OfficialSitePlan.allowed(veilora, "https://veilora.net.evil.example/"))
        assertFalse(OfficialSitePlan.allowed(veilora, "http://my.veilora.net/"))
        assertFalse(OfficialSitePlan.allowed(veilora, "https://accounts.google.com/signin"))
        assertTrue(OfficialSitePlan.socialBlockedMessage(veilora).contains("ایمیل و رمز Veilora"))
        assertFalse(OfficialSitePlan.importableDownload(veilora, "https://sub.veilora.net/abc123"))
        assertFalse(OfficialSitePlan.allowed(fenix, "https://accounts.google.com/o/oauth2/v2/auth"))  // گوگل OAuth داخل WebView را مسدود می‌کند
        // بیرون از فهرست، http ساده و میزبان جعلیِ شبیه دامنه رد می‌شوند
        assertFalse(OfficialSitePlan.allowed(proton, "https://evil.example/downloads"))
        assertFalse(OfficialSitePlan.allowed(proton, "http://account.protonvpn.com/downloads"))
        assertFalse(OfficialSitePlan.allowed(winds, "https://windscribe.com.evil.example/"))
        assertFalse(OfficialSitePlan.allowed(fenix, "https://accounts.firefox.com.evil.example/"))
        // ورود با گوگل/اپل داخل برنامه ممکن نیست و پیام روشن می‌گیرد؛ کپچاها مجازند، کل www.google.com باز نیست
        assertFalse(OfficialSitePlan.allowed(winds, "https://accounts.google.com/signin/oauth/consent"))
        assertFalse(OfficialSitePlan.allowed(winds, "https://myaccount.google.com/"))
        assertFalse(OfficialSitePlan.allowed(winds, "https://appleid.apple.com/auth/authorize"))
        assertTrue(OfficialSitePlan.socialBlocked("https://accounts.google.com/signin/oauth/consent"))
        assertTrue(OfficialSitePlan.socialBlocked("https://appleid.apple.com/auth/authorize"))
        assertFalse(OfficialSitePlan.socialBlocked("https://windscribe.com/login"))
        assertTrue(OfficialSitePlan.blockedMessage(winds, "https://accounts.google.com/x")
            .contains("ورود با گوگل/اپل داخل برنامه ممکن نیست"))
        assertTrue(OfficialSitePlan.blockedMessage(winds, "https://accounts.google.com/x").contains("مرورگر خارجی"))
        assertFalse(OfficialSitePlan.socialBlockedMessage(winds).contains("وارد کردن از فایل"))
        assertFalse(OfficialSitePlan.socialBlockedMessage(proton).contains("وارد کردن از فایل"))
        assertTrue(OfficialSitePlan.readyMessage(proton, 2).contains("آمادهٔ اتصال"))
        // multi-download: banner + return, OpenVPN named, guide warns server-list buttons
        assertTrue(OfficialSitePlan.bannerText(proton, 2, 5).contains("2 سرور"))
        assertTrue(OfficialSitePlan.bannerText(proton, 2, 5).contains("باز هم بگیرید"))
        assertTrue(OfficialSitePlan.RETURN_BUTTON.contains("برگشت"))
        assertTrue(OfficialSitePlan.openVpnMessage(proton).contains("OpenVPN"))
        assertTrue(OfficialSitePlan.openVpnMessage(proton).contains("WireGuard configuration"))
        assertTrue(OfficialSitePlan.guide(proton).joinToString(" ").contains("CA-FREE"))
        assertTrue(OfficialSitePlan.guide(proton).joinToString(" ").contains("پنجره بسته نمی‌شود"))
        assertTrue(OfficialSitePlan.WIREGUARD_SCROLL_JS.contains("wireguard configuration"))
        assertTrue(OfficialSitePlan.configFailedMessage("x").contains(OfficialSitePlan.CREATE_DOWNLOAD_HINT))
        assertTrue(OfficialSitePlan.CREATE_DOWNLOAD_HINT.contains("Create") && OfficialSitePlan.CREATE_DOWNLOAD_HINT.contains("Download"))
        assertFalse(OfficialSitePlan.configFailedMessage("x").contains("دستی"))
        assertTrue(OfficialSitePlan.allowed(winds, "https://www.google.com/recaptcha/api2/anchor"))
        assertTrue(OfficialSitePlan.allowed(winds, "https://newassets.hcaptcha.com/captcha/v1/abc"))
        assertTrue(OfficialSitePlan.allowed(winds, "https://challenges.cloudflare.com/cdn-cgi/challenge-platform/x"))
        assertTrue(OfficialSitePlan.allowed(proton, "https://hcaptcha.com/1/api.js"))
        assertFalse(OfficialSitePlan.allowed(winds, "https://www.google.com/search"))
        assertFalse(OfficialSitePlan.allowed(winds, "https://evil-hcaptcha.com/"))
        assertTrue(OfficialSitePlan.blockedMessage(winds, "https://example.com/x").contains("مرورگر خارجی"))
        assertFalse(OfficialSitePlan.allowed(proton, "https://windscribe.com/"))
        assertFalse(OfficialSitePlan.allowed(proton, null))
        assertFalse(OfficialSitePlan.allowed(proton, "not a url"))
        assertEquals("account.protonvpn.com", OfficialSitePlan.hostOf("https://Account.ProtonVPN.com/downloads"))
        assertEquals(null, OfficialSitePlan.hostOf("http://account.protonvpn.com/"))
    }

    @Test fun generatorRedirectAfterLoginHome() {
        // field 588ccb3: login lands on account Home, generator never opens, nothing to capture
        assertTrue(OfficialSitePlan.needsGeneratorRedirect(proton, "https://account.protonvpn.com/"))
        assertTrue(OfficialSitePlan.needsGeneratorRedirect(proton, "https://account.proton.me/u/0"))
        assertTrue(OfficialSitePlan.needsGeneratorRedirect(proton, "https://account.protonvpn.com/u/0/home"))
        assertTrue(OfficialSitePlan.needsGeneratorRedirect(winds, "https://windscribe.com/myaccount"))
        assertFalse(OfficialSitePlan.needsGeneratorRedirect(proton, "https://account.protonvpn.com/downloads#wireguard-configuration"))
        assertFalse(OfficialSitePlan.needsGeneratorRedirect(proton, "https://account.proton.me/login"))
        assertFalse(OfficialSitePlan.needsGeneratorRedirect(proton, "https://hcaptcha.com/"))
        assertFalse(OfficialSitePlan.needsGeneratorRedirect(proton, "https://evil.example/"))
        assertFalse(OfficialSitePlan.needsGeneratorRedirect(fenix, "https://accounts.firefox.com/"))
        assertTrue(OfficialSitePlan.isGeneratorPage(proton, "https://account.protonvpn.com/downloads"))
        assertTrue(OfficialSitePlan.isGeneratorPage(winds, "https://windscribe.com/myaccount/config-generator#wireguard"))
        assertFalse(OfficialSitePlan.isGeneratorPage(proton, "https://account.protonvpn.com/"))
    }

    @Test fun captureLogFiveFieldsRedacted() {
        assertEquals("wg capture path=https name='x.conf' mime='text/plain' code=200 host=account.protonvpn.com",
            OfficialSitePlan.captureLog("https", "x.conf", "text/plain", 200, "account.protonvpn.com"))
        assertEquals("wg capture path=blob name='na' mime='na' code=na host=na",
            OfficialSitePlan.captureLog("blob", null, null, null, null))
    }

    @Test fun newWindowUsesNavigationAllowlist() {
        assertEquals(OfficialSitePlan.NewWindowAction.LoadHere,
            OfficialSitePlan.newWindowAction(proton, "https://account.protonvpn.com/downloads"))
        assertEquals(OfficialSitePlan.NewWindowAction.LoadHere,
            OfficialSitePlan.newWindowAction(winds, "https://hcaptcha.com/1/api.js"))
        assertEquals(OfficialSitePlan.NewWindowAction.BlockExternal,
            OfficialSitePlan.newWindowAction(proton, "https://evil.example/x"))
        assertEquals(OfficialSitePlan.NewWindowAction.BlockExternal,
            OfficialSitePlan.newWindowAction(winds, "https://accounts.google.com/signin"))
        assertEquals(OfficialSitePlan.NewWindowAction.Ignore,
            OfficialSitePlan.newWindowAction(proton, "blob:https://account.protonvpn.com/abc"))
        assertEquals(OfficialSitePlan.NewWindowAction.Ignore,
            OfficialSitePlan.newWindowAction(proton, "http://account.protonvpn.com/downloads"))
    }

    @Test fun guideAndSteps() {
        for (site in OfficialSitePlan.Site.values()) {
            assertEquals(3, OfficialSitePlan.guide(site).size)
            assertTrue(OfficialSitePlan.guide(site).all { it.isNotBlank() })
        }
        assertTrue(OfficialSitePlan.DIRECT_NOTE.contains("مرورگر خارجی"))
        assertTrue(OfficialSitePlan.guide(winds).any { it.contains("حساب پولی") && it.contains("حسابتان رایگان") })
        assertTrue(OfficialSitePlan.guide(proton).any { it.contains("اضافه می‌شود") || it.contains("برگردید") })
        assertEquals(0, OfficialSitePlan.stepFor(proton, "https://account.proton.me/login"))
        assertEquals(1, OfficialSitePlan.stepFor(proton, "https://account.protonvpn.com/downloads"))
        assertEquals(1, OfficialSitePlan.stepFor(winds, "https://windscribe.com/myaccount/config-generator#wireguard"))
        assertEquals(1, OfficialSitePlan.stepFor(winds, "https://windscribe.com/getconfig/wireguard")) // old saved page still step 1
        assertTrue(OfficialSitePlan.guide(proton)[1].contains("Create") && OfficialSitePlan.guide(proton)[1].contains("Download"))
        assertTrue(OfficialSitePlan.guide(winds)[1].contains("Create") && OfficialSitePlan.guide(winds)[1].contains("Download"))
        assertEquals(0, OfficialSitePlan.stepFor(winds, "https://windscribe.com/login"))
        assertEquals(0, OfficialSitePlan.stepFor(veilora, "https://my.veilora.net/login"))
        assertEquals(1, OfficialSitePlan.stepFor(veilora, "https://my.veilora.net/dashboard"))
        assertTrue(OfficialSitePlan.guide(veilora).any { it.contains("لینک اشتراک خودش گرفته می‌شود") })
        assertTrue(OfficialSitePlan.guide(veilora).none { it.contains("وارد کنید") || it.contains("کپی کنید") })
    }

    @Test fun pageErrorSurfacesMainFrameOnly() {
        assertTrue(OfficialSitePlan.surfacePageError(true))
        assertFalse(OfficialSitePlan.surfacePageError(false))
        assertFalse(OfficialSitePlan.surfacePageError(true, 200))
        assertTrue(OfficialSitePlan.surfacePageError(true, 403))
        assertFalse(OfficialSitePlan.surfacePageError(false, 403))
        assertTrue(OfficialSitePlan.pageErrorMessage(proton, OfficialSitePlan.PageErrorKind.Network)
            .contains("مرورگر خارجی"))
        assertTrue(OfficialSitePlan.pageErrorMessage(winds, OfficialSitePlan.PageErrorKind.Http, 403).contains("403"))
        assertTrue(OfficialSitePlan.pageErrorMessage(proton, OfficialSitePlan.PageErrorKind.Ssl).contains("گواهی"))
    }

    @Test fun fenixSuccessDetection() {
        assertTrue(OfficialSitePlan.isFenixSuccess(
            "https://accounts.firefox.com/oauth/success/abc123?code=CODE&state=STATE"))
        assertFalse(OfficialSitePlan.isFenixSuccess(
            "https://accounts.firefox.com/oauth/success/abc123?code=CODE"))            // بدون state
        assertFalse(OfficialSitePlan.isFenixSuccess(
            "https://accounts.firefox.com/oauth/success/abc123?state=STATE"))          // بدون code
        assertFalse(OfficialSitePlan.isFenixSuccess(
            "https://accounts.firefox.com/authorization?code=CODE&state=STATE"))       // مسیر اشتباه
        assertFalse(OfficialSitePlan.isFenixSuccess(
            "https://evil.example/oauth/success/abc123?code=CODE&state=STATE"))        // میزبان اشتباه
        assertFalse(OfficialSitePlan.isFenixSuccess(null))
        assertEquals(2, OfficialSitePlan.stepFor(fenix,
            "https://accounts.firefox.com/oauth/success/abc123?code=C&state=S"))
    }

    @Test fun downloadRedirectStaysOnOfficialHost() {
        assertTrue(OfficialSitePlan.isDownloadRedirect(302))
        assertFalse(OfficialSitePlan.isDownloadRedirect(200))
        assertEquals("https://account.protonvpn.com/api/vpn/config",
            OfficialSitePlan.redirectTarget(proton, "https://account.protonvpn.com/downloads", "/api/vpn/config"))
        assertEquals("https://account.proton.me/x.conf",
            OfficialSitePlan.redirectTarget(proton, "https://account.protonvpn.com/a", "https://account.proton.me/x.conf"))
        assertNull(OfficialSitePlan.redirectTarget(proton, "https://account.protonvpn.com/a", "https://evil.example/x.conf"))
        assertNull(OfficialSitePlan.redirectTarget(proton, "https://account.protonvpn.com/a", "https://hcaptcha.com/x.conf"))
        assertNull(OfficialSitePlan.redirectTarget(proton, "https://account.protonvpn.com/a", "http://account.protonvpn.com/x.conf"))
        assertNull(OfficialSitePlan.redirectTarget(proton, "https://account.protonvpn.com/a", "//evil.example/x.conf"))
        assertNull(OfficialSitePlan.redirectTarget(proton, "https://account.protonvpn.com/a", null))
        assertNull(OfficialSitePlan.redirectTarget(winds, "https://windscribe.com/a", "  "))
    }

    @Test fun downloadGateIsHostOnlyParseDecides() {
        // Windows parity: allowlisted host + size + parse decide; name/MIME are logged, never the gate
        assertTrue(OfficialSitePlan.importableDownload(proton, "https://account.protonvpn.com/api/vpn/config"))
        assertTrue(OfficialSitePlan.importableDownload(winds, "https://windscribe.com/myaccount/config-generator"))
        assertTrue(OfficialSitePlan.importableDownload(proton, "https://account.protonvpn.com/app.apk")) // parse rejects it later
        assertFalse(OfficialSitePlan.importableDownload(proton, "https://evil.example/x.conf"))
        assertFalse(OfficialSitePlan.importableDownload(fenix, "https://accounts.firefox.com/x.conf"))
        assertFalse(OfficialSitePlan.importableDownload(veilora, "https://my.veilora.net/x.conf"))
        assertEquals(null, OfficialSitePlan.downloadRejectReason(proton, "https://account.protonvpn.com/x"))
        assertEquals("host-not-official:evil.example", OfficialSitePlan.downloadRejectReason(proton, "https://evil.example/x.conf"))
        // Captcha hosts may render in the sign-in page but must never feed a config import (D1).
        assertTrue(OfficialSitePlan.allowed(proton, "https://hcaptcha.com/1/api.js"))
        assertFalse(OfficialSitePlan.importableDownload(proton, "https://hcaptcha.com/x.conf"))
        assertFalse(OfficialSitePlan.importableDownload(winds, "https://challenges.cloudflare.com/x.conf"))
        assertFalse(OfficialSitePlan.importableDownload(proton, "https://www.google.com/recaptcha/x.conf"))
        assertFalse(OfficialSitePlan.officialHost(proton, "https://hcaptcha.com/"))
        assertTrue(OfficialSitePlan.officialHost(proton, "https://account.protonvpn.com/downloads"))
        assertEquals("host-not-official:hcaptcha.com", OfficialSitePlan.downloadRejectReason(proton, "https://hcaptcha.com/x.conf"))
        assertEquals("not-a-wg-site", OfficialSitePlan.downloadRejectReason(fenix, "https://accounts.firefox.com/x.conf"))
        assertEquals("proton-DE.conf", OfficialSitePlan.fileNameOf(
            "https://account.protonvpn.com/api", "attachment; filename=\"proton-DE.conf\""))
        assertEquals("NL.conf", OfficialSitePlan.fileNameOf("https://windscribe.com/a/NL.conf?x=1", null))
    }

    /** Windscribe ساده: ورود داخل راه، ساخت حساب رایگان در صفحهٔ رسمی، سازندهٔ کانفیگ فقط پولی. */
    @Test fun windscribeFreeIsInAppLoginPaidIsGenerator() {
        assertEquals("ورود به Windscribe", OfficialSitePlan.WINDS_FREE_BUTTON)
        val d = OfficialSitePlan.WINDS_FREE_DESC
        assertTrue(d.contains("۲ گیگابایت") && d.contains("۱۰ گیگابایت"))
        assertTrue(d.contains("رمز ذخیره نمی‌شود"))
        assertFalse(d.contains("برنامهٔ رسمی"))
        assertTrue(OfficialSitePlan.WINDS_SIGNUP_BUTTON.contains("ساخت حساب رایگان"))
        assertTrue(OfficialSitePlan.WINDS_SIGNUP_DESC.contains("نمی‌بیند و ذخیره نمی‌کند"))
        assertTrue(OfficialSitePlan.WINDS_PAID_BUTTON.contains("حساب پولی"))
        assertTrue(OfficialSitePlan.WINDS_PAID_DESC.contains("برای حساب رایگان قفل است"))
        assertTrue(OfficialSitePlan.guide(winds)[0].contains("قفل Pro"))
        assertTrue(OfficialSitePlan.guide(winds)[0].contains("ورود به Windscribe"))
    }

    @Test fun blobCaptureParsesHookResult() {
        // evaluateJavascript returns the JSON string quoted once more
        val inner = "{\"name\":\"proton-DE.conf\",\"text\":\"[Interface]\\nPrivateKey = x\\n\"}"
        val quoted = "\"" + inner.replace("\\", "\\\\").replace("\"", "\\\"") + "\""
        val cap = OfficialSitePlan.blobCapture(quoted)
        assertEquals("proton-DE.conf", cap?.first)
        assertTrue(cap!!.second.contains("[Interface]"))
        assertNull(OfficialSitePlan.blobCapture("null"))
        assertNull(OfficialSitePlan.blobCapture(null))
        assertNull(OfficialSitePlan.blobCapture("\"not json\""))
        val big = "x".repeat(ModeUiPlan.MAX_IMPORT_BYTES + 1)
        val bigInner = "{\"name\":\"a.conf\",\"text\":\"" + big + "\"}"
        assertNull(OfficialSitePlan.blobCapture("\"" + bigInner.replace("\"", "\\\"") + "\""))
        assertTrue(OfficialSitePlan.BLOB_HOOK_JS.contains("createObjectURL"))
        assertTrue(OfficialSitePlan.BLOB_HOOK_JS.contains("262144"))
        assertTrue(OfficialSitePlan.BLOB_HOOK_JS.contains("else fetch(href).then"))            // map-miss fallback
        assertTrue(OfficialSitePlan.BLOB_HOOK_JS.contains("HTMLAnchorElement.prototype.click = function")) // detached anchor
        assertTrue(OfficialSitePlan.BLOB_HOOK_JS.contains("__rahWgMiss"))
        // poll peeks, never clears: a failed parse must not lose the capture
        assertFalse(OfficialSitePlan.BLOB_POLL_JS.contains("__rahWgConf=null"))
        assertTrue(OfficialSitePlan.BLOB_CLEAR_JS.contains("__rahWgConf=null"))
        val missInner = "{\"miss\":\"blob-map-miss-fetch-failed\"}"
        assertEquals("blob-map-miss-fetch-failed",
            OfficialSitePlan.blobMiss("\"" + missInner.replace("\"", "\\\"") + "\""))
        assertNull(OfficialSitePlan.blobMiss("null"))
    }
}
