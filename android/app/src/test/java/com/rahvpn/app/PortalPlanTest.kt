package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import kotlin.math.abs

/** 0.13.0 Android «پورتال» (گزینهٔ ۴): حساب حلقه‌ها (موتانت: android/ci/uimutants.sh). */
class PortalPlanTest {
    @Test fun outerRingSpinsInThirtySeconds() {
        assertEquals(30_000L, PortalPlan.SPIN_MS)
        // ربع دور حلقهٔ بیرونی در ۷٫۵ ثانیه = +۹۰ درجه
        assertEquals(90.0, PortalPlan.ringAngleDeg(0, 7_500, false) - PortalPlan.ringAngleDeg(0, 0, false), 1e-9)
        // دور کامل به جای اول برمی‌گردد
        assertEquals(PortalPlan.ringAngleDeg(0, 0, false), PortalPlan.ringAngleDeg(0, 30_000, false), 1e-9)
    }

    @Test fun ringsCounterRotateAndInnerAreFaster() {
        // حلقهٔ فرد خلاف جهت حلقهٔ زوج می‌چرخد
        assertTrue(PortalPlan.ringAngleDeg(1, 7_500, false) < PortalPlan.ringAngleDeg(1, 0, false))
        assertTrue(PortalPlan.ringAngleDeg(2, 7_500, false) > PortalPlan.ringAngleDeg(2, 0, false))
        // حلقهٔ درونی در همان زمان زاویهٔ بیشتری می‌رود
        val outer = abs(PortalPlan.ringAngleDeg(0, 7_500, false) - PortalPlan.ringAngleDeg(0, 0, false))
        val inner = abs(PortalPlan.ringAngleDeg(4, 7_500, false) - PortalPlan.ringAngleDeg(4, 0, false))
        assertTrue(inner > outer)
    }

    @Test fun reducedMotionFreezesRings() {
        for (ring in 0..4) {
            assertEquals(PortalPlan.ringAngleDeg(ring, 0, false), PortalPlan.ringAngleDeg(ring, 23_000, true), 1e-9)
        }
    }

    @Test fun ringRadiiShrinkToCore() {
        assertEquals(1.0, PortalPlan.ringRadius(0), 1e-9)
        assertEquals(0.84, PortalPlan.ringRadius(1), 1e-9)
        assertEquals(0.36, PortalPlan.ringRadius(4), 1e-9)
        for (ring in 1..4) assertTrue(PortalPlan.ringRadius(ring) < PortalPlan.ringRadius(ring - 1))
        // بیرون بازه هم به نزدیک‌ترین حلقه می‌چسبد
        assertEquals(PortalPlan.ringRadius(4), PortalPlan.ringRadius(9), 1e-9)
    }

    @Test fun outerRingHasMostSegments() {
        assertEquals(60, PortalPlan.ringSegments(0))
        assertEquals(16, PortalPlan.ringSegments(4))
        for (ring in 1..4) assertTrue(PortalPlan.ringSegments(ring) < PortalPlan.ringSegments(ring - 1))
    }

    @Test fun chosenChipIsBigger() {
        assertTrue(PortalPlan.chipRadiusDp(true) > PortalPlan.chipRadiusDp(false))
        assertEquals(30, PortalPlan.chipRadiusDp(true))
        assertEquals(26, PortalPlan.chipRadiusDp(false))
    }

    @Test fun stageAndPortalStayReadable() {
        assertEquals(280, PortalPlan.stageHeightDp(400))    // صفحهٔ کوچک: کف
        assertEquals(360, PortalPlan.stageHeightDp(1200))   // صفحهٔ بزرگ: سقف
        assertTrue(PortalPlan.stageHeightDp(800) in 280..360)
        assertEquals(250, PortalPlan.portalDp(200))
        assertEquals(335, PortalPlan.portalDp(500))
        assertTrue(PortalPlan.portalDp(320) in 250..335)
    }

    @Test fun fourteenDistinctMethodColors() {
        val colors = (0 until 14).map { PortalPlan.methodColor(it) }
        assertEquals(14, colors.toSet().size)
        assertTrue(colors.all { (it ushr 24) == 0xFF })   // همه مات
    }

    @Test fun particlesAreDeterministicAndInside() {
        for (seed in 1..60) {
            val (x, y) = PortalPlan.particle(seed)
            assertTrue(x in 0.0..1.0 && y in 0.0..1.0)
            assertEquals(x, PortalPlan.particle(seed).first, 0.0)
            assertTrue(abs(x - y) > 0.0 || seed == 0)
        }
    }
}
