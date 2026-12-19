package com.rahvpn.app

import android.os.Build
import android.util.Log
import android.view.View
import android.view.WindowInsets

/**
 * 0.11.10 (Play Protect: targetSdk 36). Android 15+ draws a targetSdk-35+ app edge-to-edge (behind the status bar, the navigation
 * bar and the display cutout) and Android 16 ignores the opt-out (windowOptOutEdgeToEdgeEnforcement) for targetSdk 36. The UI is built
 * in code, so the root of each screen is padded by the system-bar / cutout / keyboard insets: same layout as before (content between
 * the bars, the dark background behind them). Below Android 15 nothing changes (the window is not edge-to-edge there).
 */
object EdgeToEdge {
    /** Padding (left, top, right, bottom) for the root: its own padding + (system bars ∪ display cutout), and the keyboard at the
     *  bottom (adjustResize no longer resizes an edge-to-edge window). Pure, so EdgeToEdgeTest runs on the JVM. */
    fun padding(base: IntArray, bars: IntArray, cutout: IntArray, imeBottom: Int): IntArray =
        IntArray(4) { maxOf(bars[it], cutout[it]) }.also { it[3] = maxOf(it[3], imeBottom) }.mapIndexed { i, v -> base[i] + v }.toIntArray()

    /** Content clear of the bars: first child's top at/below the status bar, last child's bottom at/above the navigation bar
     *  (screen coordinates). Used by the RAH_INSETS log line that android/ci/insets.sh checks on the API 36 emulator. */
    fun clear(topInset: Int, bottomInset: Int, screenH: Int, firstTop: Int, lastBottom: Int): Boolean =
        firstTop >= topInset && lastBottom <= screenH - bottomInset

    fun apply(root: View) {
        if (Build.VERSION.SDK_INT < 35) return
        val base = intArrayOf(root.paddingLeft, root.paddingTop, root.paddingRight, root.paddingBottom)
        root.setOnApplyWindowInsetsListener { v, ins ->
            val b = ins.getInsets(WindowInsets.Type.systemBars()); val c = ins.getInsets(WindowInsets.Type.displayCutout())
            val p = padding(base, intArrayOf(b.left, b.top, b.right, b.bottom), intArrayOf(c.left, c.top, c.right, c.bottom), ins.getInsets(WindowInsets.Type.ime()).bottom)
            v.setPadding(p[0], p[1], p[2], p[3])
            WindowInsets.CONSUMED
        }
        root.requestApplyInsets()
    }

    /** One log line per screen after layout: «RAH_INSETS where=main sdk=36 top=.. bottom=.. h=.. first=.. last=.. clear=true». */
    fun report(where: String, root: View, first: View, last: View) {
        root.post {
            try {
                val ins = root.rootWindowInsets ?: return@post
                val (top, bottom) = if (Build.VERSION.SDK_INT >= 30) ins.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout()).let { it.top to it.bottom }
                    else @Suppress("DEPRECATION") (ins.systemWindowInsetTop to ins.systemWindowInsetBottom)
                val h = root.rootView.height
                val a = IntArray(2); first.getLocationOnScreen(a); val f = a[1]
                last.getLocationOnScreen(a); val l = a[1] + last.height
                Log.i("RahVPN", "RAH_INSETS where=$where sdk=${Build.VERSION.SDK_INT} top=$top bottom=$bottom h=$h first=$f last=$l clear=${clear(top, bottom, h, f, l)}")
            } catch (e: Exception) { Log.i("RahVPN", "RAH_INSETS where=$where error=$e") }
        }
    }
}
