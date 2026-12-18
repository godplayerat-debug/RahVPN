package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Test

/** 0.11.1: «با هر روشی گوگل پلی خطا می‌دهد و قطع می‌شود» — IPv6 تونل به موتورهای بی‌IPv6 می‌رسید. تونل باید فقط IPv4 باشد. */
class TunPlanTest {
    @Test fun tunnelIsIpv4Only() {
        assertFalse("no IPv6 address or route may be given to the TUN", TunPlan.hasIpv6())
        assertEquals(listOf("172.19.0.1" to 30), TunPlan.ADDRESSES)
    }
}
