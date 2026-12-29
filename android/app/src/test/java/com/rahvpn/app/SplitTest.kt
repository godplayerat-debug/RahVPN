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
}
