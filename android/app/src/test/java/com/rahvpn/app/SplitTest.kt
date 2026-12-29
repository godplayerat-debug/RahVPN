package com.rahvpn.app

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** ایران‌مستقیم اندروید: در حالت پیش‌فرض (بدون جداسازی دستی) دامنه‌های ایرانی باید مستقیم بروند. */
class SplitTest {
    private val none = SplitConfig(false, emptyList(), emptyList())

    @Test fun irDirectDefaultSendsIranianDomainsDirect() {
        assertTrue(Split.isDirect("www.aparat.com", none, true))
        assertTrue(Split.isDirect("filimo.com", none, true))
        assertTrue(Split.isDirect("my.irancell.ir", none, true))
        assertTrue(Split.isDirect("example.xn--mgba3a4f16a", none, true))
        assertFalse(Split.isDirect("www.google.com", none, true))
        assertFalse(Split.isDirect("notaparat.com", none, true))
        assertFalse(Split.isDirect(null, none, true))
    }

    @Test fun irDirectOffKeepsIranianDomainsInTunnel() {
        assertFalse(Split.isDirect("www.aparat.com", none, false))
        assertFalse(Split.isDirect("example.ir", none, false))
    }

    @Test fun explicitSelectionBeatsIrDirect() {
        val onlyAparat = SplitConfig(true, emptyList(), listOf("aparat.com"))
        assertFalse(Split.isDirect("www.aparat.com", onlyAparat, true))   // کاربر صریحاً تونل خواسته
        assertTrue(Split.isDirect("www.google.com", onlyAparat, true))    // انتخاب‌نشده در only مستقیم
        val bypassGoogle = SplitConfig(false, emptyList(), listOf("google.com"))
        assertTrue(Split.isDirect("www.google.com", bypassGoogle, false))
        assertTrue(Split.isDirect(null, onlyAparat, true))
    }

    // 2026-12-29 item 4 (owner): aparat / filimo / irancell direct in every method incl. Ghostunnel / Fenix — the front proxy decision has no method input
    @Test fun iranDirectFrontProxyForEveryMethod() {
        assertTrue(Split.domainProxyNeeded(false, 0, 0, true))
        assertTrue(Split.domainProxyNeeded(true, 0, 0, true))
        assertFalse(Split.domainProxyNeeded(false, 0, 0, false))
        assertTrue(Split.domainProxyNeeded(true, 0, 2, false))
        assertFalse(Split.domainProxyNeeded(true, 1, 2, true))   // only selected apps: their traffic only
        for (h in listOf("aparat.com", "www.aparat.com", "filimo.com", "irancell.ir", "my.irancell.ir", "mtnirancell.ir", "www.digikala.com"))
            assertTrue(h, Split.isDirect(h, none, true))
        assertTrue(Split.IRAN_DOMAINS.containsAll(listOf("aparat.com", "filimo.com", "irancell.ir")))
        assertFalse("radiojavan is filtered inside Iran, never direct", Split.isDirect("www.radiojavan.com", none, true))
        assertFalse(Split.isDirect("www.google.com", none, true))
    }
}
