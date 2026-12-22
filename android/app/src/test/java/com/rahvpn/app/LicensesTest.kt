package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * 0.12.0 اندروید: متن مجوز هر نرم‌افزار / موتور همراه APK در assets/licenses و «درباره و مجوزها» — هر پروندهٔ Licenses.FILES هست و
 * خالی نیست، هر پروندهٔ پوشه فهرست شده، و هر موتور jniLibs (آن‌چه CI در jniLibs می‌گذارد، و پوشهٔ jniLibs اگر ساخته شده) مجوزش را دارد.
 */
class LicensesTest {
    private val app = listOf(File("."), File("app"), File("android/app")).first { File(it, "src/main/AndroidManifest.xml").exists() }
    private val dir = File(app, "src/main/assets/licenses")
    private val workflow = listOf(File(app, "../../.github/workflows/android.yml"), File(".github/workflows/android.yml")).first { it.exists() }

    @Test fun everyFileListedAndPresent() {
        assertTrue(dir.isDirectory)
        for ((f, title) in Licenses.FILES) {
            val p = File(dir, f)
            assertTrue("missing $f", p.isFile && p.length() > 200)
            assertTrue("title $f", title.isNotBlank())
        }
        assertEquals("every licence file in the folder is shown", dir.list()!!.sorted(), Licenses.FILES.map { it.first }.sorted())
        assertEquals(Licenses.FILES.size, Licenses.FILES.map { it.first }.distinct().size)
        assertTrue(Licenses.FILES.first().first == "SOURCES.md" && Licenses.FILES.any { it.first == "RahVPN.LICENSE-GPL-3.0.txt" })
        assertTrue("GPL text", File(dir, "RahVPN.LICENSE-GPL-3.0.txt").readText().contains("GNU GENERAL PUBLIC LICENSE"))
        assertTrue("AGPL text", File(dir, "aether.LICENSE-AGPL-3.0.txt").readText().contains("GNU AFFERO GENERAL PUBLIC LICENSE"))
        assertTrue("MPL text", File(dir, "xray.LICENSE-MPL-2.0.txt").readText().contains("Mozilla Public License"))
        assertTrue("BPB attribution", File(dir, "BPB-Warp-Scanner.NOTICE.md").readText().contains("bia-pain-bache"))
    }

    @Test fun everyEngineHasItsLicence() {
        val listed = Licenses.FILES.map { it.first }.toSet()
        for ((so, files) in Licenses.ENGINES) for (f in files) assertTrue("$so → $f listed", f in listed)
        // engines CI puts into jniLibs (the folder itself only exists in the build job)
        val wf = workflow.readText()
        val ci = Regex("jniLibs/[^\\s\"/]+/(lib[a-z0-9_-]+\\.so)").findAll(wf).map { it.groupValues[1] }.toMutableSet()
        ci += Regex("(libhev-socks5-tunnel\\.so)").findAll(wf).map { it.groupValues[1] }
        assertTrue("CI engines found", ci.containsAll(listOf("libaether.so", "libpsiphon.so", "libxray.so", "libwarpscout.so", "librahoutline.so", "libciadpi.so", "libhev-socks5-tunnel.so")))
        for (so in ci) assertTrue("licence for $so", Licenses.ENGINES.containsKey(so))
        val gradle = File(app, "build.gradle.kts").readText()
        for (so in Regex("\\*\\*/(lib[a-z0-9_-]+\\.so)").findAll(gradle).map { it.groupValues[1] }) assertTrue("licence for $so (build.gradle)", Licenses.ENGINES.containsKey(so))
        File(app, "src/main/jniLibs").listFiles()?.forEach { abi -> abi.listFiles()?.forEach { so -> assertTrue("licence for ${abi.name}/${so.name}", Licenses.ENGINES.containsKey(so.name)) } }
        val sources = File(dir, "SOURCES.md").readText()
        for (so in Licenses.ENGINES.keys) assertTrue("SOURCES.md names $so", sources.contains(so))
        assertTrue(sources.contains("v25.5.16") && sources.contains("v0.19.0") && sources.contains("v2.4.0"))
    }

    @Test fun aboutDialog() {
        val m = File(app, "src/main/java/com/rahvpn/app/MainActivity.kt").readText()
        assertTrue("settings row", m.contains("row(\"درباره و مجوزها\"") && m.contains("{ openLicenses() }"))
        assertTrue("lists every file", m.contains("for ((file, title) in Licenses.FILES)") && m.contains("assets.open(\"licenses/\$file\")"))
        assertTrue(Licenses.SHOW_MAX >= 100_000)
    }
}
