package com.rahvpn.app

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** 0.11.10 (targetSdk 36, edge-to-edge on Android 15/16): root padding = own padding + bars/cutout, keyboard at the bottom. */
class EdgeToEdgeTest {
    @Test fun padding() {
        val base = intArrayOf(10, 20, 30, 40)
        // status bar 63, gesture nav 48, no cutout, no keyboard
        assertArrayEquals(intArrayOf(10, 83, 30, 88), EdgeToEdge.padding(base, intArrayOf(0, 63, 0, 48), intArrayOf(0, 0, 0, 0), 0))
        // landscape cutout on the left is larger than the (zero) bar there; punch-hole cutout taller than the status bar
        assertArrayEquals(intArrayOf(90, 100, 0, 48), EdgeToEdge.padding(IntArray(4), intArrayOf(0, 63, 0, 48), intArrayOf(90, 100, 0, 0), 0))
        // keyboard open: the bottom follows the keyboard, not the navigation bar
        assertArrayEquals(intArrayOf(0, 63, 0, 900), EdgeToEdge.padding(IntArray(4), intArrayOf(0, 63, 0, 48), IntArray(4), 900))
    }

    @Test fun clear() {
        assertTrue(EdgeToEdge.clear(63, 48, 2400, 63, 2352))
        assertFalse("header under the status bar", EdgeToEdge.clear(63, 48, 2400, 36, 2300))
        assertFalse("bottom bar under the navigation bar", EdgeToEdge.clear(63, 48, 2400, 70, 2380))
    }
}
