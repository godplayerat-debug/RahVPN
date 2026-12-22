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
        // 0.12.0 (EngineRecovery ویندوز): اجرای دوبارهٔ موتور فقط با TUN پایین (recoverEngine)؛ شکست = مسابقهٔ تازه
        assertTrue("engine restart wired", Regex("Act\\.RestartEngine -> \\{[\\s\\S]{0,400}?if \\(my == gen && !recoverEngine\\(w, my, split\\)\\)").containsMatchIn(s))
        assertTrue("auto reconnect wired", s.contains("autoReconnect(this, mode)"))
        assertTrue("connect wait read", s.contains("getInt(\"connectWait\"") && s.contains("ConnectWait.attemptCap(mode, wait)"))
        assertTrue("connect wait passed to race", s.contains("cancelled, wait, scanSec, fullScan)"))
        assertTrue("repair action", s.contains("ACTION_REPAIR ->") && s.contains("RepairPlan.report("))
    }

    @Test fun raceUsesFixes() {
        val e = src("Engines.kt")
        assertTrue("waves applied", e.contains("StartPlan.delays(all.map { it.spec }).forEachIndexed { i, d -> all[i].startAfter(d) }"))
        assertTrue("ports free before start", e.contains("waitPortsFree(all.flatMap { it.localPorts })"))
        assertTrue("connect wait deadline", e.contains("val budget = RaceBudget(ScanLevel.of(scanSec), connectWait, fullScan)") && e.contains("val deadline = budget.giveUpAtMs(mode)"))
        assertTrue("Outline/Direct honour wave delay", Regex("private fun runRah\\(\\)[\\s\\S]{0,700}startDelay > 0").containsMatchIn(e))
        assertTrue("pure exit Iran accepted", e.contains("!hybrid && !pure && t.loc.equals(\"IR\""))
        assertTrue("pure without NAT64", e.contains("if (v6 && !spec.pure && !spec.freeBranch && !spec.operaBranch)"))
        assertTrue("psiphon dirs seeded before start", e.contains(".filter { it.seedPsiphon() }"))
        assertTrue("psiphon dir key", e.contains("id/\${PsiphonDirs.key(name)}/psiphon"))
    }

    @Test fun settingsHaveNewRows() {
        val m = src("MainActivity.kt")
        assertTrue(m.contains("row(\"مهلت اتصال\"") && m.contains("putInt(\"connectWait\""))
        assertTrue(m.contains("row(\"ترمیم اینترنت سیستم\"") && m.contains("RahVpnService.repair(this)"))
    }

    /** 0.11.6a دور ۲: پورت پایداری ویندوز 0.11.6 واقعاً در سرویس/مسابقه/صفحه به کار رفته است. */
    @Test fun stabilityPortWired() {
        val s = src("RahVpnService.kt")
        val tunUp = s.indexOf("RAH_TUN_UP"); val verify = s.indexOf("val t = verifyTunnel(w, my, split)")
        // 0.12.0: recoverEngine (just above afterTunUp) also sets On — look only inside afterTunUp, before RAH_TUN_UP
        val after = s.indexOf("private fun afterTunUp(")
        assertTrue("connected at TUN up, before verify", after in 1 until tunUp && tunUp in 1 until verify && s.substring(after, tunUp).contains("State.set(State.S.On"))
        assertTrue("verify failure keeps the tunnel (red no-data), no teardown", !s.contains("fail(my, Err.note(Err.NoSystemTraffic") && s.contains("lh.begin(t == null,"))
        assertTrue("red state set", s.contains("State.noData = true") && s.contains("State.noData = false"))
        assertTrue("shared reconnect history", s.contains("LinkHealth(history = reconnects)") && s.contains("if (!auto) { reconnects.clear(); recBudget = RecoveryBudget() }"))
        assertTrue("auto reconnect retries", s.split("if (!retryAuto(mode, my, auto, attempt)) fail(my,").size == 3 && s.contains("LinkHealth.retryDelayMs(attempt)"))
        assertTrue("engines closed off the main thread", Regex("disposer\\.post \\{\\s*a\\?\\.stopGracefully\\(\\)\\s*val n = Candidate\\.killStale").containsMatchIn(s))
        assertTrue("race waits for disposal", s.contains("if (!disposer.drain(15_000))"))
        assertTrue("net change wakes + restarts", s.contains("lh.netChanged(false)") && s.contains("wake.notifyAll()") && s.contains("wake.wait(lh.nextDelayMs"))
        assertTrue("dead engine recovered (TUN down first)", s.contains("if (recoverEngine(w, my, split)) {") && s.contains("r.restartEngine = { attempt -> synchronized(this) { if (my != gen || !w.restartEngine(attempt))"))
        val e = src("Engines.kt")
        assertTrue("foreign by real exit", e.contains("judge.connected(c.name, ForeignPref.isForeign(c.foreign, c.trace?.loc)"))
        // 0.11.9: the grace-window ForeignPref.close pick became the two-phase judge (RaceJudge.foreignClose, 2x+200; RaceJudgeTest)
        assertTrue("foreign 2x+200", src("RaceJudge.kt").contains("foreign <= best * FOREIGN_TOLERANCE + FOREIGN_SLACK_MS") && e.contains("val judge = RaceJudge(Plan.prefersForeign(mode, opts.directBranch), budget, RaceJudge.psiphonHandicap(mode, opts.directBranch))"))
        val m = src("MainActivity.kt")
        assertTrue("red no-data status", m.contains("if (State.noData) { status.text = NO_DATA_TEXT; status.setTextColor(Neon.RED) }"))
    }

    /** 0.11.6a: شکست نهایی (E102) از Err.note می‌گذرد تا به ورکر برسد؛ خلاصه از مسابقه. */
    @Test fun raceFailureReported() {
        assertTrue(src("RahVpnService.kt").contains("fail(my, Err.note(Err.RaceFailed, Candidate.lastFailure ?: mode.name)"))
        assertTrue(src("Engines.kt").contains("lastFailure = if (winner == null && !cancelled()) RaceSummary.line(mode.name, all.map"))
    }
}
