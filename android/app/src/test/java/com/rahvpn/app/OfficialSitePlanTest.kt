package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** مرورگر داخلی سایت رسمی: فهرست میزبان مجاز، راهنمای فارسی، موفقیت فینیکس، دانلود .conf. */
class OfficialSitePlanTest {
    private val proton = OfficialSitePlan.Site.Proton
    private val winds = OfficialSitePlan.Site.Windscribe
    private val fenix = OfficialSitePlan.Site.Fenix

    @Test fun sitesAndStartUrls() {
        assertEquals(proton, OfficialSitePlan.Site.of("proton"))
        assertEquals(winds, OfficialSitePlan.Site.of(" Windscribe "))
        assertEquals(fenix, OfficialSitePlan.Site.of("fenix"))
        assertEquals(null, OfficialSitePlan.Site.of("ghost"))
        assertTrue(proton.startUrl!!.startsWith("https://account.protonvpn.com/"))
        assertTrue(winds.startUrl!!.startsWith("https://windscribe.com/"))
        assertEquals(null, fenix.startUrl)   // از FenixNet.signInUrl (PKCE تازه) می‌آید
        assertEquals(WgConfigPlan.Source.Proton, proton.source)
        assertEquals(WgConfigPlan.Source.Windscribe, winds.source)
        assertEquals(null, fenix.source)
    }

    @Test fun allowlistHttpsOnly() {
        assertTrue(OfficialSitePlan.allowed(proton, "https://account.protonvpn.com/downloads"))
        assertTrue(OfficialSitePlan.allowed(proton, "https://account.proton.me/login"))
        assertTrue(OfficialSitePlan.allowed(winds, "https://windscribe.com/getconfig/wireguard"))
        assertTrue(OfficialSitePlan.allowed(winds, "https://www.windscribe.com/login"))
        assertTrue(OfficialSitePlan.allowed(fenix, "https://accounts.firefox.com/authorization?x=1"))
        assertTrue(OfficialSitePlan.allowed(fenix, "https://accounts.google.com/o/oauth2/v2/auth"))   // ورود با گوگل
        // بیرون از فهرست، http ساده و میزبان جعلیِ شبیه دامنه رد می‌شوند
        assertFalse(OfficialSitePlan.allowed(proton, "https://evil.example/downloads"))
        assertFalse(OfficialSitePlan.allowed(proton, "http://account.protonvpn.com/downloads"))
        assertFalse(OfficialSitePlan.allowed(winds, "https://windscribe.com.evil.example/"))
        assertFalse(OfficialSitePlan.allowed(fenix, "https://accounts.firefox.com.evil.example/"))
        assertFalse(OfficialSitePlan.allowed(proton, "https://windscribe.com/"))
        assertFalse(OfficialSitePlan.allowed(proton, null))
        assertFalse(OfficialSitePlan.allowed(proton, "not a url"))
        assertEquals("account.protonvpn.com", OfficialSitePlan.hostOf("https://Account.ProtonVPN.com/downloads"))
        assertEquals(null, OfficialSitePlan.hostOf("http://account.protonvpn.com/"))
    }

    @Test fun guideAndSteps() {
        for (site in OfficialSitePlan.Site.values()) {
            assertEquals(3, OfficialSitePlan.guide(site).size)
            assertTrue(OfficialSitePlan.guide(site).all { it.isNotBlank() })
        }
        assertTrue(OfficialSitePlan.DIRECT_NOTE.contains("مرورگر خارجی"))
        assertEquals(0, OfficialSitePlan.stepFor(proton, "https://account.proton.me/login"))
        assertEquals(1, OfficialSitePlan.stepFor(proton, "https://account.protonvpn.com/downloads"))
        assertEquals(1, OfficialSitePlan.stepFor(winds, "https://windscribe.com/getconfig/wireguard"))
        assertEquals(0, OfficialSitePlan.stepFor(winds, "https://windscribe.com/login"))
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

    @Test fun downloadImportableOnlyConf() {
        assertTrue(OfficialSitePlan.importableDownload(proton,
            "https://account.protonvpn.com/api/vpn/config", "attachment; filename=\"proton-DE.conf\"", "application/octet-stream"))
        assertTrue(OfficialSitePlan.importableDownload(winds,
            "https://windscribe.com/getconfig/wireguard/NL.conf", null, "text/plain"))
        assertFalse(OfficialSitePlan.importableDownload(proton,
            "https://account.protonvpn.com/app.apk", "attachment; filename=\"app.apk\"", "application/octet-stream"))
        assertFalse(OfficialSitePlan.importableDownload(proton,
            "https://evil.example/x.conf", "attachment; filename=\"x.conf\"", "text/plain"))
        assertFalse(OfficialSitePlan.importableDownload(fenix,
            "https://accounts.firefox.com/x.conf", "attachment; filename=\"x.conf\"", "text/plain"))
        assertFalse(OfficialSitePlan.importableDownload(winds,
            "https://windscribe.com/x.conf", "attachment; filename=\"x.conf\"", "text/html"))
        assertEquals("proton-DE.conf", OfficialSitePlan.fileNameOf(
            "https://account.protonvpn.com/api", "attachment; filename=\"proton-DE.conf\""))
        assertEquals("NL.conf", OfficialSitePlan.fileNameOf("https://windscribe.com/a/NL.conf?x=1", null))
    }
}
