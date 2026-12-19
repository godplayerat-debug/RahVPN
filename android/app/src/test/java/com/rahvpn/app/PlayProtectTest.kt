package com.rahvpn.app

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * 0.11.9 (Play Protect «برنامهٔ مضر» — کاهش هشدار، درخواست مالک): API 35 و قلاب تست CI فقط در ساخت debug.
 * آزمون متن ساخت/مانیفست (APKها را android/ci/apkmanifest.py در CI می‌سنجد).
 */
class PlayProtectTest {
    /** پرونده‌ای از ماژول app (پوشهٔ کاری آزمون: android/app در gradle، یا android یا ریشهٔ مخزن). */
    private fun f(rel: String) = listOf(File("."), File("app"), File("android/app")).first { File(it, "src/main/AndroidManifest.xml").exists() }.resolve(rel)

    @Test fun api35() {
        val g = f("build.gradle.kts").readText()
        assertTrue("compileSdk/targetSdk 35", g.contains("compileSdk = 35") && g.contains("targetSdk = 35"))
        val t = f("src/main/res/values-v35/themes.xml").readText()
        assertTrue("Android 15 edge-to-edge: same layout as before (opt-out), same theme name", t.contains("<style name=\"Rah\"") && t.contains("android:windowOptOutEdgeToEdgeEnforcement\">true<"))
        val m = f("src/main/AndroidManifest.xml").readText()
        assertTrue("VPN service keeps its foreground-service type", m.contains("android:foregroundServiceType=\"specialUse\"") && m.contains("PROPERTY_SPECIAL_USE_FGS_SUBTYPE"))
    }

    @Test fun testHookDebugOnly() {
        val main = f("src/main/AndroidManifest.xml").readText()
        assertFalse("release manifest has no exported test receiver", main.contains("android:name=\".TestHook\""))
        assertFalse("release manifest has no DUMP entry", main.contains("android.permission.DUMP"))
        assertFalse("TestHook class not in the release source set", f("src/main/java/com/rahvpn/app/App.kt").parentFile.resolve("TestHook.kt").exists())
        val dbg = f("src/debug/AndroidManifest.xml").readText()
        assertTrue("debug build keeps the DUMP-guarded hook for the emulator smoke test", dbg.contains("android:name=\".TestHook\"") && dbg.contains("android:permission=\"android.permission.DUMP\""))
        assertTrue(f("src/debug/java/com/rahvpn/app/TestHook.kt").exists())
        assertTrue("self-update permission kept (owner decides later)", main.contains("android.permission.REQUEST_INSTALL_PACKAGES"))
    }

    /** 0.11.9 fix (CI emulator, Android 11): every race crashed «race-drop» — NoSuchMethodError LinkedHashSet.reversed() in Candidate.killAll.
     *  compileSdk 35 = Java 21 SequencedCollection members (reversed/getFirst/getLast/removeFirst/removeLast/addFirst/addLast), which Kotlin
     *  prefers over the stdlib extensions; they exist only on Android 15+. The APK-level guard is apkmanifest.py (dex method refs). */
    @Test fun noApi35OnlyCollectionCalls() {
        val dir = f("src/main/java/com/rahvpn/app")
        val bad = dir.listFiles()!!.filter { it.name.endsWith(".kt") }.flatMap { kt -> kt.readLines().mapIndexedNotNull { i, l ->
            val code = l.substringBefore("//")
            if (Regex("""\.(reversed|getFirst|getLast)\(\)""").containsMatchIn(code)) "${kt.name}:${i + 1}: ${l.trim()}" else null } }
        assertTrue("Java 21-only collection calls (crash below Android 15): $bad", bad.isEmpty())
        val e = dir.resolve("Engines.kt").readText()
        assertTrue("killAll walks the process tree children-last with the stdlib view", e.contains("all.toList().asReversed().forEach {"))
    }
}
