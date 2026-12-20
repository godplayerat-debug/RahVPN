package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * 0.11.9 (Play Protect «برنامهٔ مضر» — کاهش هشدار، درخواست مالک): قلاب تست CI فقط در ساخت debug.
 * 0.11.10: API 36 + edge-to-edge، امضای v1+v2+v3، توضیح specialUse، بدون cleartext سراسری، com.android.shell فقط debug، بدون کد پویا.
 * آزمون متن ساخت/مانیفست (APKها را android/ci/apkmanifest.py در CI می‌سنجد).
 */
class PlayProtectTest {
    /** پرونده‌ای از ماژول app (پوشهٔ کاری آزمون: android/app در gradle، یا android یا ریشهٔ مخزن). */
    private fun f(rel: String) = listOf(File("."), File("app"), File("android/app")).first { File(it, "src/main/AndroidManifest.xml").exists() }.resolve(rel)

    /** 0.11.10: Google's target-API rule (new apps and updates: API 36 since 2026-08-31) and Play Protect's «built for an older
     *  version of Android» check. Android 16 ignores the edge-to-edge opt-out for targetSdk 36 → EdgeToEdge.apply on every screen. */
    @Test fun api36() {
        val g = f("build.gradle.kts").readText()
        assertTrue("compileSdk/targetSdk 36", g.contains("compileSdk = 36") && g.contains("targetSdk = 36"))
        val v35 = f("src/main/res/values-v35/themes.xml")
        assertFalse("no edge-to-edge opt-out (ignored for targetSdk 36; the insets are handled in code)",
            v35.exists() && v35.readText().contains("windowOptOutEdgeToEdgeEnforcement"))
        for (a in listOf("MainActivity.kt", "SplitActivity.kt")) {
            val t = f("src/main/java/com/rahvpn/app/$a").readText()
            assertTrue("$a pads its root by the system-bar / cutout / keyboard insets", Regex("""EdgeToEdge\.apply\(root\)""").containsMatchIn(t))
        }
        val e = f("src/main/java/com/rahvpn/app/EdgeToEdge.kt").readText()
        assertTrue("insets listener only where the window is edge-to-edge (Android 15+)", e.contains("if (Build.VERSION.SDK_INT < 35) return"))
        assertTrue("listener sets the padding and consumes the insets", e.contains("v.setPadding(p[0], p[1], p[2], p[3])") && e.contains("WindowInsets.CONSUMED"))
        val m = f("src/main/AndroidManifest.xml").readText()
        assertTrue("VPN service keeps its foreground-service type", m.contains("android:foregroundServiceType=\"specialUse\"") && m.contains("PROPERTY_SPECIAL_USE_FGS_SUBTYPE"))
    }

    /** 0.11.10: targetSdk 36 = predictive back on by default: onBackPressed()/KEYCODE_BACK are no longer delivered, so none may be relied on. */
    @Test fun noLegacyBackHandling() {
        val bad = f("src/main/java/com/rahvpn/app").listFiles()!!.filter { it.name.endsWith(".kt") }.filter {
            val t = it.readText(); t.contains("override fun onBackPressed") || Regex("""KEYCODE_BACK""").containsMatchIn(t) }.map { it.name }
        assertTrue("legacy back handling (ignored with targetSdk 36): $bad", bad.isEmpty())
    }

    /** 0.11.10: APK Signature Scheme v1 + v2 + v3 with the same release key (CI «Verify APK» checks apksigner on every APK). */
    @Test fun allSignatureSchemes() {
        val g = f("build.gradle.kts").readText()
        for (v in 1..3) assertTrue("enableV${v}Signing = true", g.contains("enableV${v}Signing = true"))
        assertEquals("one signing config = one release key (CI checks its certificate)", 1, Regex("""\bcreate\(""").findAll(g.substringAfter("signingConfigs {").substringBefore("buildTypes {")).count())
        val wf = listOf(File(".github"), File("../.github"), File("../../.github")).first { it.isDirectory }.resolve("workflows/android.yml").readText()
        assertTrue("CI re-signs release APKs v1+v2+v3 with apksigner (AGP drops v1 for minSdk 24)",
            Regex("""apksigner" sign .*--v1-signing-enabled true --v2-signing-enabled true --v3-signing-enabled true""", RegexOption.DOT_MATCHES_ALL).containsMatchIn(wf))
        assertTrue("v1 is only verified below API 24: the check verifies as for API 23", wf.contains("verify -v --print-certs --min-sdk-version 23 \"\$1\""))
        assertTrue("CI checks all three schemes on every APK", wf.contains("\"v1 scheme (JAR signing)\" \"v2 scheme (APK Signature Scheme v2)\" \"v3 scheme (APK Signature Scheme v3)\"") && Regex("""(?m)^\s+sigs \${'$'}A$""").containsMatchIn(wf))
        assertTrue("stable package name", g.contains("applicationId = \"com.rahvpn.app\"") && g.contains("namespace = \"com.rahvpn.app\""))
    }

    /** 0.11.10: the specialUse foreground service explains itself (free-form subtype reviewed by Google); a VPN service the system binds. */
    @Test fun vpnServiceDeclaration() {
        val m = f("src/main/AndroidManifest.xml").readText()
        val v = Regex("""PROPERTY_SPECIAL_USE_FGS_SUBTYPE"\s+android:value="([^"]*)"""").find(m)?.groupValues?.get(1) ?: ""
        assertTrue("subtype explains the use (was the bare «vpn»): $v", v.length >= 40 && v.contains("VpnService") && v.contains("user"))
        val svc = m.substring(m.indexOf("android:name=\".RahVpnService\""), m.indexOf("</service>"))
        assertTrue("only the system can bind the VPN service", svc.contains("android:permission=\"android.permission.BIND_VPN_SERVICE\"") && svc.contains("android:exported=\"false\""))
        assertTrue(svc.contains("<action android:name=\"android.net.VpnService\" />"))
        val k = f("src/main/java/com/rahvpn/app/RahVpnService.kt").readText()
        assertTrue("startForeground with the declared type on Android 14+", k.contains("startForeground(1, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE)"))
    }

    /** 0.11.10: no app-wide cleartext; only the hosts the sources really open over http:// (the tunnel trace) are allowed. */
    @Test fun cleartextOnlyForTrace() {
        val m = f("src/main/AndroidManifest.xml").readText()
        assertFalse("no usesCleartextTraffic=true", m.contains("usesCleartextTraffic=\"true\""))
        assertTrue(m.contains("android:networkSecurityConfig=\"@xml/network_security_config\""))
        val x = f("src/main/res/xml/network_security_config.xml").readText()
        assertTrue("base config refuses cleartext", Regex("""<base-config\s+cleartextTrafficPermitted="false"""").containsMatchIn(x))
        val allowed = Regex("""<domain[^>]*>([^<]+)</domain>""").findAll(x).map { it.groupValues[1].trim() }.toSet()
        val used = f("src/main/java/com/rahvpn/app").listFiles()!!.filter { it.name.endsWith(".kt") }.flatMap { kt ->
            Regex("""URL\("http://([^/":]+)""").findAll(kt.readText()).map { it.groupValues[1] }.toList() }.toSet()
        // VALIDATED fix: the http:// trace bound to the VPN network (EPERM) is gone → no cleartext host at all
        assertEquals("cleartext allowed exactly for the http:// hosts the app opens", used, allowed)
    }

    /** 0.11.10: release APK does not ask to see adb shell (only the split-tunnel emulator test needs it). */
    @Test fun shellVisibilityDebugOnly() {
        assertFalse(f("src/main/AndroidManifest.xml").readText().contains("com.android.shell"))
        assertTrue(f("src/debug/AndroidManifest.xml").readText().contains("<package android:name=\"com.android.shell\" />"))
    }

    /** 0.11.10 audit guard: no dynamic code loading; engines run only from nativeLibraryDir (installed, read-only, signed APK
     *  content), never copied into a writable directory or made executable there. */
    @Test fun noDynamicCodeNativeOnlyFromLibDir() {
        val srcs = (f("src/main/java").walkTopDown().filter { it.isFile && (it.name.endsWith(".kt") || it.name.endsWith(".java")) }).toList()
        val bad = srcs.flatMap { s -> listOf("DexClassLoader", "PathClassLoader", "InMemoryDexClassLoader", "DexFile", "setExecutable", "chmod", "System.load(", "createPackageContext")
            .filter { s.readText().contains(it) }.map { "${s.name}: $it" } }
        assertTrue("dynamic code / executables outside nativeLibraryDir: $bad", bad.isEmpty())
        val e = f("src/main/java/com/rahvpn/app/Engines.kt").readText()
        assertTrue(e.contains("private val lib = ctx.applicationInfo.nativeLibraryDir"))
        val starts = Regex("""listOf\("([^"]*)/lib[a-z]+\.so"""").findAll(e).map { it.groupValues[1] }.toSet()
        assertEquals("every engine argv[0] is \$lib/lib*.so", setOf("\$lib"), starts)
        val g = f("build.gradle.kts").readText()
        assertTrue("engines extracted to nativeLibraryDir", g.contains("useLegacyPackaging = true") && f("src/main/AndroidManifest.xml").readText().contains("android:extractNativeLibs=\"true\""))
        assertTrue("no obfuscation (readable open-source APK)", g.contains("isMinifyEnabled = false"))
    }

    /** 0.11.10: engine pid from the public Process.toString() («Process[pid=…»), not the private field (non-SDK interface). */
    @Test fun pidWithoutReflection() {
        val p = object : Process() {
            override fun getOutputStream() = java.io.ByteArrayOutputStream(); override fun getInputStream() = java.io.ByteArrayInputStream(ByteArray(0))
            override fun getErrorStream() = java.io.ByteArrayInputStream(ByteArray(0)); override fun waitFor() = 0; override fun exitValue() = 0
            override fun destroy() {}; override fun toString() = "Process[pid=4321, hasExited=false]"
        }
        assertEquals(4321, Candidate.pidOf(p))
        val exited = object : Process() {
            override fun getOutputStream() = java.io.ByteArrayOutputStream(); override fun getInputStream() = java.io.ByteArrayInputStream(ByteArray(0))
            override fun getErrorStream() = java.io.ByteArrayInputStream(ByteArray(0)); override fun waitFor() = 0; override fun exitValue() = 0
            override fun destroy() {}; override fun toString() = "Process[pid=77 ,hasExited=true, exitcode=0]"
        }
        assertEquals(77, Candidate.pidOf(exited))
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

    /** 0.11.10 (owner, 2026-12-19): the in-app updater only shows a «دانلود» button. Nothing is downloaded or installed before the
     *  user taps it; the hourly check reads only the release list. The APK is the one for this device's ABIs (Build.SUPPORTED_ABIS
     *  order, then universal: UpdatePlanTest.pickByAbi) and is installed only through the system installer, which asks the user. */
    @Test fun updaterOnlyOnTap() {
        val dir = f("src/main/java/com/rahvpn/app")
        val src = dir.listFiles()!!.filter { it.name.endsWith(".kt") }.associate { it.name to it.readText() }
        val runs = src.flatMap { (n, t) -> Regex("""Updater\.run\(""").findAll(t).map { n }.toList() }
        assertEquals("the download (Updater.run) starts from exactly one place: the dialog's «دانلود» button", listOf("MainActivity.kt"), runs)
        val main = src.getValue("MainActivity.kt")
        val ask = main.substringAfter("private fun askUpdate()").substringBefore("private fun showBanner(")
        val beforeTap = ask.substringBefore(".setPositiveButton(\"دانلود\") { _, _ ->", "<no download button>")
        assertTrue("the dialog's positive button is «دانلود»", ask.contains(".setPositiveButton(\"دانلود\") { _, _ ->"))
        assertFalse("nothing downloads before the tap", beforeTap == "<no download button>" || beforeTap.contains("Updater.run(") || beforeTap.contains("Thread"))
        assertTrue("download only inside the button's handler", ask.substringAfter(".setPositiveButton(\"دانلود\")").substringBefore(".setNegativeButton(").contains("Updater.run("))
        assertTrue("«later» closes the dialog without anything else", ask.contains(".setNegativeButton(\"بعداً\", null)"))
        val asks = Regex("""(?<!fun )askUpdate\(\)""").findAll(main).count()
        assertEquals("the dialog opens only when the user taps the banner", 1, asks)
        assertTrue(Regex("""banner\.setOnClickListener \{[^\n]*askUpdate\(\)""").containsMatchIn(main))
        for ((n, t) in src) if (n != "MainActivity.kt") assertFalse("$n does not open the update dialog", t.contains("askUpdate("))
        assertTrue("the banner offers a download", main.contains("آمد — دانلود\", Updater.offer!!.release.htmlUrl)"))
        val upd = src.getValue("Updater.kt")
        val check = upd.substringAfter("fun check() {").substringBefore("\n    }\n")
        assertFalse("the background check only reads the release list", Regex("""download\(|install\(|\brun\(|openWrite|connection\(""").containsMatchIn(check))
        assertTrue("the APK for this device's ABIs (SUPPORTED_ABIS order, then universal)", check.contains("UpdatePlan.pick(r, Build.SUPPORTED_ABIS.toList())"))
        val run = upd.substringAfter("fun run(c: Context, p: UpdatePlan.Pick, progress: (Int) -> Unit): String? {").substringBefore("\n    private fun download(")
        assertEquals("download() only from run()", 1, Regex("""\bdownload\(a\.url""").findAll(upd).count())
        assertEquals("install() only from run(), after the checks", 1, Regex("""\binstall\(c, f\)""").findAll(upd).count())
        assertTrue(run.contains("download(a.url") && run.indexOf("apkProblem(") in 0 until run.indexOf("install(c, f)"))
        val inst = upd.substringAfter("private fun install(c: Context, f: File) {")
        assertTrue("the system installer asks the user (USER_ACTION_REQUIRED)", inst.contains("setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_REQUIRED)"))
        assertFalse("never a silent install", upd.contains("USER_ACTION_NOT_REQUIRED") || upd.contains("INSTALL_REPLACE_EXISTING"))
        val rcv = upd.substringAfter("class UpdateReceiver")
        assertTrue("pending user action → the system's own confirm screen", Regex("""STATUS_PENDING_USER_ACTION\) \{\s+@Suppress\("DEPRECATION"\) val confirm = i\.getParcelableExtra<Intent>\(Intent\.EXTRA_INTENT\)\s+if \(confirm != null\) try \{ c\.startActivity\(confirm""").containsMatchIn(rcv))
        val m = f("src/main/AndroidManifest.xml").readText()
        assertFalse("no system-only silent install permission", m.contains("android.permission.INSTALL_PACKAGES\""))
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
