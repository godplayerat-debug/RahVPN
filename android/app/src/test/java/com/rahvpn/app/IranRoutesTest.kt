package com.rahvpn.app

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** اندروید ۱۵ روی گوشی واقعی: excludeRoute(127.0.0.0/8) خطای «Bad address» داد و تونل ساخته نشد. */
class IranRoutesTest {
    @Test fun loopbackIsNeverPassedToExcludeRoute() {
        val ex = IranRoutes.excludable(IranRoutes.PRIVATE + listOf("2.144.0.0/14", "5.0.0.0/8"))
        assertFalse(ex.any { (a, _) -> (a shr 24) == 127L })
        assertTrue(ex.any { (a, l) -> Cidr.str(a) == "10.0.0.0" && l == 8 })
        assertTrue(ex.any { (a, l) -> Cidr.str(a) == "2.144.0.0" && l == 14 })
    }
}
