package com.rahvpn.app

import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * 0.11.6a: رفع‌های محض (Plan.kt / LinkHealth.kt) واقعاً در سرویس و مسابقه صدا زده می‌شوند (آزمون متن منبع، مثل tuntest ویندوز؛
 * سرویس و Candidate به اندروید وابسته‌اند و در JVM اجرا نمی‌شوند).
 */
class WiringTest {
    private fun src(n: String): String {
        val rel = "src/main/java/com/rahvpn/app/$n"
        val f = listOf(File(rel), File("app/$rel"), File("android/app/$rel")).first { it.exists() }
        return f.readText()
    }

    @Test fun serviceUsesFixes() {
        val s = src("RahVpnService.kt")
        assertTrue("VerifyRule", s.contains("val accepted = t != null && VerifyRule.accept(w.hybrid"))
        assertTrue("LinkHealth watchdog", s.contains("lh.probe(okData") && s.contains("Trace.viaSocks(w.port, to)"))
        assertTrue("RTT fed", s.contains("lh.rtt(ms)"))
        assertTrue("engine restart wired", s.contains("w.restartEngine()"))
        assertTrue("auto reconnect wired", s.contains("reconnect(this, mode)"))
        assertTrue("connect wait read", s.contains("getInt(\"connectWait\"") && s.contains("ConnectWait.attemptCap(mode, wait)"))
        assertTrue("connect wait passed to race", s.contains("cancelled, wait)"))
        assertTrue("repair action", s.contains("ACTION_REPAIR ->") && s.contains("RepairPlan.report("))
    }

    @Test fun raceUsesFixes() {
        val e = src("Engines.kt")
        assertTrue("waves applied", e.contains("StartPlan.delays(all.map { it.spec }).forEachIndexed { i, d -> all[i].startAfter(d) }"))
        assertTrue("ports free before start", e.contains("waitPortsFree(all.flatMap { it.localPorts })"))
        assertTrue("connect wait deadline", e.contains("ConnectWait.giveUpAt(mode, connectWait)"))
        assertTrue("Outline/Direct honour wave delay", Regex("private fun runRah\\(\\)[\\s\\S]{0,700}startDelay > 0").containsMatchIn(e))
        assertTrue("pure exit Iran accepted", e.contains("!hybrid && !pure && t.loc.equals(\"IR\""))
        assertTrue("pure without NAT64", e.contains("if (v6 && !spec.pure)"))
        assertTrue("psiphon dirs seeded before start", e.contains(".filter { it.seedPsiphon() }"))
        assertTrue("psiphon dir key", e.contains("id/\${PsiphonDirs.key(name)}/psiphon"))
    }

    @Test fun settingsHaveNewRows() {
        val m = src("MainActivity.kt")
        assertTrue(m.contains("row(\"مهلت اتصال\"") && m.contains("putInt(\"connectWait\""))
        assertTrue(m.contains("row(\"ترمیم اینترنت سیستم\"") && m.contains("RahVpnService.repair(this)"))
    }
}
