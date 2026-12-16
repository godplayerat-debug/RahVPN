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
        assertEquals(listOf("Auto", "Foreign", "WireGuard", "Masque", "Psiphon", "Gool", "Direct", "Outline", "Hybrid"), Mode.values().map { it.name })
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
}
