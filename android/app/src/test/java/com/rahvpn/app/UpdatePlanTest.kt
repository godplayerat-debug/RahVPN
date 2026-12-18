package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** 0.11.2a in-app update (UpdatePlan.kt). Each block must fail with its feature removed (android/ci/updmutants.sh). */
class UpdatePlanTest {
    private val h1 = "71d77656b4739" + "0".repeat(51)
    private val h2 = "fe6a7ebcc9776" + "1".repeat(51)
    private val fixture = """[
 {"tag_name":"windows-v0.12.0","draft":false,"prerelease":false,"assets":[{"name":"RahVPN-0.12.0-Windows-x64.zip","size":5,"browser_download_url":"https://x/w.zip"}]},
 {"tag_name":"v0.12.0","draft":false,"prerelease":false,"assets":[{"name":"RahVPN-v0.12.0-arm64-v8a.apk","size":5,"browser_download_url":"https://x/g.apk"}]},
 {"tag_name":"android-v0.13.0","draft":true,"prerelease":false,"assets":[]},
 {"tag_name":"android-v0.12.5","draft":false,"prerelease":true,"assets":[]},
 {"tag_name":"android-v0.11.10","draft":false,"prerelease":false,"html_url":"https://github.com/r/android-v0.11.10","body":"## \u062a\u063a\u06cc\u06cc\u0631\u0627\u062a\r\n- fix \"E301\"\n",
  "assets":[{"name":"RahVPN-0.11.10-arm64-v8a.apk","size":21830773,"browser_download_url":"https://x/arm64.apk","digest":"sha256:$h1"},
            {"name":"RahVPN-0.11.10-armeabi-v7a.apk","size":21406979,"browser_download_url":"https://x/v7a.apk","digest":null},
            {"name":"RahVPN-0.11.10-x86_64.apk","size":23691106,"browser_download_url":"https://x/x86_64.apk"},
            {"name":"RahVPN-0.11.10-universal.apk","size":65204432,"browser_download_url":"https://x/u.apk","digest":"sha256:$h2"},
            {"name":"SHA256SUMS-Android.txt","size":375,"browser_download_url":"https://x/sums.txt"}]},
 {"tag_name":"android-v0.11.9","draft":false,"prerelease":false,"assets":[]}
]"""

    @Test fun versions() {
        assertTrue(UpdatePlan.compare("0.11.10", "0.11.9") > 0)
        assertEquals(0, UpdatePlan.compare("v0.11.2", "0.11.2a")); assertEquals(0, UpdatePlan.compare("0.11.2+abc", "0.11.2"))
        assertNull(UpdatePlan.parse("0.11.x")); assertNull(UpdatePlan.parse("۰.۱۱.۲")); assertNull(UpdatePlan.parse("1"))
    }

    @Test fun releasesAndNewest() {
        val rel = UpdatePlan.parseReleases(fixture)
        assertEquals(6, rel.size); assertEquals(5, rel[4].assets.size)
        assertEquals(h1, rel[4].assets[0].sha256); assertNull(rel[4].assets[1].sha256); assertEquals(21830773L, rel[4].assets[0].size)
        assertTrue(rel[4].body.startsWith("## تغییرات")); assertTrue(rel[4].body.contains("fix \"E301\""))
        assertEquals("android-v0.11.10", UpdatePlan.newest(rel, "0.11.2")?.tag)   // not draft 0.13.0, prerelease 0.12.5, windows 0.12.0, untagged v0.12.0
        assertNull(UpdatePlan.newest(rel, "0.11.10")); assertNull(UpdatePlan.newest(rel, "0.12.0"))
        assertEquals("0.11.11", UpdatePlan.newest(UpdatePlan.parseReleases(fixture.replace("android-v0.11.9", "android-v0.11.11")), "0.11.2")?.version)
        assertTrue(UpdatePlan.parseReleases("{\"message\":\"rate limit\"}").isEmpty()); assertTrue(UpdatePlan.parseReleases("[{").isEmpty())
    }

    @Test fun pickByAbi() {
        val r = UpdatePlan.newest(UpdatePlan.parseReleases(fixture), "0.11.2")!!
        assertEquals("RahVPN-0.11.10-arm64-v8a.apk", UpdatePlan.pick(r, listOf("arm64-v8a", "armeabi-v7a", "armeabi"))?.asset?.name)
        assertEquals("RahVPN-0.11.10-armeabi-v7a.apk", UpdatePlan.pick(r, listOf("armeabi-v7a", "armeabi"))?.asset?.name)
        assertEquals("RahVPN-0.11.10-x86_64.apk", UpdatePlan.pick(r, listOf("x86_64", "x86", "arm64-v8a"))?.asset?.name)
        val p = UpdatePlan.pick(r, listOf("x86"))   // no x86 APK → universal
        assertEquals("RahVPN-0.11.10-universal.apk", p?.asset?.name); assertEquals("universal", p?.abi)
        val noArm = UpdatePlan.Release(r.tag, "", null, false, false, r.assets.filter { !it.name.contains("arm64") })
        assertEquals("RahVPN-0.11.10-armeabi-v7a.apk", UpdatePlan.pick(noArm, listOf("arm64-v8a", "armeabi-v7a"))?.asset?.name)
        val nothing = UpdatePlan.Release(r.tag, "", null, false, false, r.assets.filter { it.name.contains("x86_64") })
        assertNull(UpdatePlan.pick(nothing, listOf("arm64-v8a", "armeabi-v7a")))   // E602
    }

    @Test fun shaSourcesAndVerify() {
        val sums = "$h1  RahVPN-0.11.10-arm64-v8a.apk\n$h2 *RahVPN-0.11.10-universal.apk\n"
        assertEquals(h1, UpdatePlan.fromSums(sums, "RahVPN-0.11.10-arm64-v8a.apk")); assertEquals(h2, UpdatePlan.fromSums(sums, "RahVPN-0.11.10-universal.apk"))
        assertNull(UpdatePlan.fromSums(sums, "RahVPN-0.11.10-x86_64.apk"))
        assertEquals(h1, UpdatePlan.expectedSha(h1, h1).first)
        val bad = UpdatePlan.expectedSha(h1, h2); assertNull(bad.first); assertNotNull(bad.second)
        assertEquals(h2, UpdatePlan.expectedSha(null, h2).first); assertEquals(h1, UpdatePlan.expectedSha(h1.uppercase(), null).first)
        assertNull(UpdatePlan.expectedSha(null, null).first)
        assertNull(UpdatePlan.verify(h1, 10, h1, 10)); assertNull(UpdatePlan.verify(h1.uppercase(), 10, h1, 0))
        assertNotNull(UpdatePlan.verify(h2, 10, h1, 10)); assertNotNull(UpdatePlan.verify(h1, 9, h1, 10)); assertNotNull(UpdatePlan.verify(h1, 10, null, 10))
    }

    @Test fun apkChecks() {
        val c = setOf("aa11"); assertNull(UpdatePlan.apkProblem("com.rahvpn.app", 1110, 1102, c, c))
        assertNotNull(UpdatePlan.apkProblem("com.evil.app", 1110, 1102, c, c))
        assertNotNull(UpdatePlan.apkProblem("com.rahvpn.app", 1102, 1102, c, c))   // same versionCode
        assertNotNull(UpdatePlan.apkProblem("com.rahvpn.app", 1101, 1102, c, c))   // downgrade
        assertNotNull(UpdatePlan.apkProblem("com.rahvpn.app", 1110, 1102, setOf("bb22"), c))   // other key
        assertNotNull(UpdatePlan.apkProblem("com.rahvpn.app", 1110, 1102, emptySet(), emptySet()))
    }

    @Test fun installStatus() {
        assertNull(UpdatePlan.installProblem(0, null)); assertNull(UpdatePlan.installProblem(-1, null))
        assertNotNull(UpdatePlan.installProblem(1, "failure")); assertNotNull(UpdatePlan.installProblem(4, "invalid"))
        assertEquals(12, UpdatePlan.changelog((1..40).joinToString("\n") { "line $it" }).split('\n').size); assertEquals("", UpdatePlan.changelog(null))
    }
}
