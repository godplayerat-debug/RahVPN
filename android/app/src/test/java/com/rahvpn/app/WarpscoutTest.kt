package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import java.io.File
import java.util.Collections
import kotlin.concurrent.thread

/**
 * 0.12.0 Android scanners, WARP MASQUE → warpscout v0.19.0 (port of Windows c7bede9, tools/wstest): warpscout settings and command lines,
 * which methods take an endpoint (and which never), the engine args (--peer / NAT64 --peer / --mim-outer + the proven --masque-sni),
 * JSON / find-sni parsing (torn endpoints never used, junk refused), cache per network + key, runtime with a fake warpscout (register
 * once, all keys at once, cache, fresh, forget, no IPv6, missing binary, failed registration, find-sni → next scan's SNI), the wiring in
 * Engines.kt / RahVpnService.kt and the Android workflow (warpscout built from the pinned source for every ABI, licences, flag check),
 * and the SenPai pin of the Hybrid engine (Windows 72345f5).
 */
class WarpscoutTest {
    private fun src(n: String): String {
        val rel = "src/main/java/com/rahvpn/app/$n"
        return listOf(File(rel), File("app/$rel"), File("android/app/$rel")).first { it.exists() }.readText()
    }
    private fun repo(rel: String): File = listOf(File(rel), File("../$rel"), File("../../$rel")).first { it.exists() }
    private val de = "2a01:4f8:c2c:123f:64::"; private val fi = "2a01:4f9:c010:3f02:64::"

    @Test fun settings() {
        assertEquals("0.19.0", WarpscoutPlan.VERSION); assertEquals("2ffee8fe30466cd08e3e4a840df8b4252ef9b287", WarpscoutPlan.COMMIT)
        assertEquals("libwarpscout.so", WarpscoutPlan.LIB); assertEquals("masque-h2", WarpscoutPlan.PROTO)
        assertEquals("www.cloudflare.com", WarpscoutPlan.DEFAULT_SNI)
        assertEquals(listOf("scan", "-p", "masque-h2", "-P", "-json", "-no-report", "-a", "acc.json", "-masque-sni", "www.cloudflare.com",
            "-masque-attempts", "3", "-t", "2", "-jt", "14", "-n", "2"), WarpscoutPlan.scanArgs("acc.json", "www.cloudflare.com", 2))
        assertEquals(listOf("scan", "-p", "masque-h2", "-P", "-json", "-no-report", "-a", "a", "-masque-sni", "x.example.com",
            "-masque-attempts", "3", "-t", "2", "-jt", "14", "-target", "${de}a29f:c600/120,${de}a29f:c700/120", "-n", "1"),
            WarpscoutPlan.scanArgs("a", "x.example.com", 1, WarpscoutPlan.nat64Targets(de)))
        assertEquals(listOf("register", "-a", "a"), WarpscoutPlan.registerArgs("a"))
        assertEquals(listOf("find-sni", "-p", "masque-h2", "-plain", "-a", "a"), WarpscoutPlan.findSniArgs("a"))
        assertEquals(1, WarpscoutPlan.sampleFor(10)); assertEquals(1, WarpscoutPlan.sampleFor(20)); assertEquals(2, WarpscoutPlan.sampleFor(30)); assertEquals(5, WarpscoutPlan.sampleFor(0))
        assertEquals(28, WarpscoutPlan.targets(2))
        assertEquals(5000 + 2 * 8000 + 2000, WarpscoutPlan.waitMs(30)); assertEquals(WarpscoutPlan.waitMs(0) + 30_000, WarpscoutPlan.scanCapMs(0))
        // CI: each command line's flags are checked against the real warpscout v0.19.0 help (android.yml «warpscout flags on the real binary»)
        System.getenv("RAH_WS_ARGS")?.takeIf { it.isNotEmpty() }?.let { d ->
            File(d).mkdirs()
            fun out(n: String, a: List<String>) = File(d, "$n.txt").writeText(a[0] + "\n" + a.drop(1).filter { it.startsWith("-") }.joinToString("\n") + "\n")
            out("scan", WarpscoutPlan.scanArgs("a", "www.cloudflare.com", 2, WarpscoutPlan.nat64Targets(de)))
            out("register", WarpscoutPlan.registerArgs("a")); out("find-sni", WarpscoutPlan.findSniArgs("a"))
        }
    }

    @Test fun whichMethods() {
        assertEquals("masque4", WarpscoutPlan.key("masque", "--masque --h2"))
        assertEquals("masque4", WarpscoutPlan.key("hybrid-masque", "--masque --h2"))
        assertEquals("masque4", WarpscoutPlan.key("warp-psiphon", "--masque --h2 --psiphon"))
        assertEquals("masque4", WarpscoutPlan.key("mim", "--mim --h2"))
        assertEquals("masque-nat64-de", WarpscoutPlan.key("masque-nat64-de", "--masque --h2 --peer [${de}a29f:c601]:443"))
        assertEquals("masque-nat64-fi", WarpscoutPlan.key("hybrid-masque-nat64", "--masque --h2 --peer [${fi}a29f:c601]:443"))
        assertNull("QUIC MASQUE", WarpscoutPlan.key("masque-h3", "--masque")); assertNull("gool", WarpscoutPlan.key("gool", "--gool"))
        assertNull("WireGuard", WarpscoutPlan.key("wg", "--wg")); assertNull("WARP from inside Psiphon", WarpscoutPlan.key("warp-via-psiphon", "--masque --h2 --psiphon-reverse"))
        assertNull("already given", WarpscoutPlan.key("masque", "--masque --h2 --masque-sni a.com")); assertNull(WarpscoutPlan.key("mim", "--mim --h2 --mim-outer 1.2.3.4:443"))
        assertNull("unknown gateway", WarpscoutPlan.key("masque-nat64-xx", "--masque --h2 --peer [2001:db8::a29f:c601]:443"))
        // every MASQUE-over-HTTP/2 method the Plan builds gets its key; nothing else does
        val all = (Mode.values().flatMap { m -> listOf(false, true).flatMap { v6 -> Plan.specs(m, v6, null, MethodOpts()) } } +
            Plan.hybrid(true, MethodOpts()).warps + Plan.hybrid(true, MethodOpts().with("hybrid.warp", "nat64")).warps).distinctBy { it.name + it.args }
        for (s in all) {
            val k = WarpscoutPlan.key(s.name, s.args)
            val h2 = s.kind == Spec.Kind.Aether && s.args.contains("--h2") && !s.args.contains("--psiphon-reverse")
            assertEquals("${s.name} ${s.args}", h2, k != null)
        }
        assertTrue(all.any { WarpscoutPlan.key(it.name, it.args) == "masque-nat64-de" })
    }

    @Test fun engineArgs() {
        assertEquals("--masque --h2 --peer 162.159.198.2:443 --masque-sni www.cloudflare.com", WarpscoutPlan.engineArgs("masque", "--masque --h2", "masque4", "162.159.198.2:443", "www.cloudflare.com"))
        assertEquals("--masque --h2 --psiphon --peer 162.159.198.2:8443 --masque-sni a.example.org", WarpscoutPlan.engineArgs("warp-psiphon", "--masque --h2 --psiphon", "masque4", "162.159.198.2:8443", "a.example.org"))
        assertEquals("--mim --h2 --mim-outer 162.159.199.9:443 --masque-sni www.cloudflare.com", WarpscoutPlan.engineArgs("mim", "--mim --h2", "masque4", "162.159.199.9:443", "www.cloudflare.com"))
        assertEquals("--masque --h2 --peer [${de}a29f:c605]:2053 --masque-sni www.cloudflare.com",
            WarpscoutPlan.engineArgs("masque-nat64-de", "--masque --h2 --peer [${de}a29f:c601]:443", "masque-nat64-de", "[${de}a29f:c605]:2053", "www.cloudflare.com"))
        assertNull("wrong key", WarpscoutPlan.engineArgs("masque", "--masque --h2", "masque-nat64-de", "1.2.3.4:443", "www.cloudflare.com"))
        assertNull("bad endpoint", WarpscoutPlan.engineArgs("masque", "--masque --h2", "masque4", "1.2.3.400:443", "www.cloudflare.com"))
        assertNull("flag injection", WarpscoutPlan.engineArgs("masque", "--masque --h2", "masque4", "1.2.3.4:443", "--psiphon"))
        assertNull("address as SNI", WarpscoutPlan.engineArgs("masque", "--masque --h2", "masque4", "1.2.3.4:443", "1.2.3.4"))
        assertTrue(WarpscoutPlan.validEndpoint("[2606:4700:103::2]:443")); assertFalse(WarpscoutPlan.validEndpoint("1.2.3.4:0")); assertFalse(WarpscoutPlan.validEndpoint("1.2.3.4"))
    }

    private fun scanJson(working: List<Triple<String, Double, Boolean>>, best: String?, total: Int = 28) =
        "{\"\$schema\":\"x\",\"version\":1,\"proto\":\"masque-h2\",\"total\":$total,\"working_count\":${working.count { !it.third }},\"best\":" + (best?.let { "\"$it\"" } ?: "null") +
            ",\"picks\":[],\"working\":[" + working.joinToString(",") { "{\"endpoint\":\"${it.first}\",\"tun_ping_ms\":${it.second},\"loss_pct\":0,\"node\":\"FRA\",\"torn\":${it.third}}" } +
            "],\"torn\":[" + working.filter { it.third }.joinToString(",") { "{\"endpoint\":\"${it.first}\",\"torn\":true}" } + "]}"

    @Test fun parsing() {
        val r = WarpscoutPlan.parseScan("progress line\n" + scanJson(listOf(Triple("162.159.198.1:443", 80.0, false), Triple("162.159.198.2:443", 40.0, true), Triple("162.159.199.3:8443", 60.0, false), Triple("bad", 1.0, false)), "162.159.199.3:8443"))!!
        assertEquals(listOf("162.159.199.3:8443", "162.159.198.1:443"), r.ranked)   // best first, torn never, junk dropped
        assertEquals(1, r.tornCount); assertEquals(28, r.total)
        assertNull(WarpscoutPlan.parseScan("{\"version\":2}")); assertNull(WarpscoutPlan.parseScan("not json")); assertNull(WarpscoutPlan.parseScan(""))
        assertEquals("Torn best is not used", listOf("162.159.198.1:443"), WarpscoutPlan.parseScan(scanJson(listOf(Triple("162.159.198.2:443", 1.0, true), Triple("162.159.198.1:443", 9.0, false)), "162.159.198.2:443"))!!.ranked)
        assertEquals("www.speedtest.net", WarpscoutPlan.parseFindSni("Searching...\n\u001b[36mwarpscout scan -proto masque-h2 -masque-sni www.speedtest.net\u001b[0m\n"))
        assertEquals("consumer-masque.cloudflareclient.com", WarpscoutPlan.parseFindSni("/data/app/lib/libwarpscout.so scan -proto masque-h2\n"))
        assertNull(WarpscoutPlan.parseFindSni("warpscout scan -proto masque-h2 -masque-sni --evil")); assertNull(WarpscoutPlan.parseFindSni("nothing found"))
    }

    @Test fun cacheAndJobs() {
        val c = WarpscoutScan.Cache()
        WarpscoutScan.put(c, "masque4", List(12) { "162.159.198.$it:443" }, 1000)
        WarpscoutScan.put(c, "masque-nat64-de", listOf("[${de}a29f:c601]:443"), 1000)
        c.sni = "a.example.org"
        val t = WarpscoutScan.formatCache(c)
        val p = WarpscoutScan.parseCache(t + "\njunk|x|1\nmasque4|1.2.3.4|5")
        assertEquals("a.example.org", p.sni); assertEquals(WarpscoutScan.CACHE_KEEP + 1, p.rows.size)
        assertEquals("162.159.198.0:443", WarpscoutScan.fresh(p, "masque4", 1000 + 3600)[0])
        assertTrue("older than 7 days", WarpscoutScan.fresh(p, "masque4", 1000 + 8L * 86400).isEmpty())
        WarpscoutScan.put(p, "masque4", listOf("162.159.199.1:443"), 2000)
        assertEquals(listOf("162.159.199.1:443"), WarpscoutScan.fresh(p, "masque4", 2000)); assertEquals(1, WarpscoutScan.fresh(p, "masque-nat64-de", 2000).size)
        assertNull(WarpscoutScan.parseCache("sni=--x").sni)
        assertEquals(listOf("masque-nat64-de" to "${de}a29f:c600/120,${de}a29f:c700/120", "masque4" to null),
            WarpscoutScan.jobs(listOf("masque4", "masque-nat64-de", "masque4", "masque-nat64-xx", "wg"), Methods.NAT64_PREFIXES))
    }

    /** Fake warpscout: register writes the account; scan answers per -target / SNI; find-sni names an SNI. */
    private class FakeWs(val scanOut: (List<String>) -> String, val regOk: Boolean = true, val sniOut: String = "") {
        val calls: MutableList<List<String>> = Collections.synchronizedList(ArrayList())
        fun exec(argv: List<String>, cap: Int, dir: File, cancelled: () -> Boolean = { false }): WarpscoutScan.Exec {
            calls.add(argv)
            val r = WarpscoutScan.Exec(); r.exit = 0
            when (argv[1]) {
                "register" -> if (regOk) File(argv[3]).writeText("{\"id\":\"x\"}") else { r.exit = 1; r.err = "register: api unreachable" }
                "scan" -> { Thread.sleep(100); r.out = scanOut(argv) }
                "find-sni" -> r.out = sniOut
            }
            return r
        }
        fun count(cmd: String) = synchronized(calls) { calls.count { it[1] == cmd } }
    }

    private fun tmp() = java.nio.file.Files.createTempDirectory("ws").toFile()
    private val good = scanJson(listOf(Triple("162.159.198.1:443", 80.0, false), Triple("162.159.198.2:443", 30.0, false)), "162.159.198.2:443")
    private val none = scanJson(emptyList(), null)

    @Test fun runtime() {
        val old = WarpscoutScan.exec
        try {
            val fw = FakeWs({ a -> if (a.contains("-target")) scanJson(listOf(Triple("[${de}a29f:c602]:443", 50.0, false)), null) else good })
            WarpscoutScan.exec = { a, c, d, x -> fw.exec(a, c, d, x) }
            val dir = tmp(); val exe = File(dir, "libwarpscout.so").apply { writeText("") }.path
            val jobs = WarpscoutScan.jobs(listOf("masque4", "masque-nat64-de"), Methods.NAT64_PREFIXES)
            val o = WarpscoutScan.run(exe, dir, "wifi-a", jobs, 2, 5000, false, true)
            assertEquals(1, fw.count("register")); assertEquals("one scan per key", 2, fw.count("scan"))
            assertEquals("162.159.198.2:443", o.forKey("masque4")!!.best); assertEquals("[${de}a29f:c602]:443", o.forKey("masque-nat64-de")!!.best)
            assertEquals("www.cloudflare.com", o.sni)
            val scan4 = fw.calls.first { it[1] == "scan" && !it.contains("-target") }
            assertEquals(listOf(exe) + WarpscoutPlan.scanArgs(File(dir, WarpscoutScan.ACCOUNT).path, "www.cloudflare.com", 2), scan4)
            val scan64 = fw.calls.first { it[1] == "scan" && it.contains("-target") }
            assertEquals("${de}a29f:c600/120,${de}a29f:c700/120", scan64[scan64.indexOf("-target") + 1]); assertEquals("1", scan64.last())
            // cache: no scan, no registration
            val c = WarpscoutScan.run(exe, dir, "wifi-a", jobs, 2, 5000, false, true)
            assertTrue(c.forKey("masque4")!!.fromCache); assertEquals(2, fw.count("scan")); assertEquals(1, fw.count("register"))
            // forget one key → only it scans again
            assertTrue(WarpscoutScan.forget(dir, "wifi-a", "masque4")); assertFalse(WarpscoutScan.forget(dir, "wifi-a", "masque4"))
            val f = WarpscoutScan.run(exe, dir, "wifi-a", jobs, 2, 5000, false, true)
            assertEquals(3, fw.count("scan")); assertTrue(f.forKey("masque-nat64-de")!!.fromCache); assertFalse(f.forKey("masque4")!!.fromCache)
            // fresh (after a failed race) → every key
            WarpscoutScan.run(exe, dir, "wifi-a", jobs, 2, 5000, true, true); assertEquals(5, fw.count("scan"))
            assertEquals("registered once (own account file reused)", 1, fw.count("register"))
            // no IPv6 → NAT64 not scanned
            val n = WarpscoutScan.run(exe, dir, "cell-1", jobs, 2, 5000, false, false)
            assertEquals(6, fw.count("scan")); assertNull(n.forKey("masque-nat64-de")); assertTrue(n.lines.joinToString().contains("no IPv6"))
            // binary missing → nothing runs
            val m = WarpscoutScan.run(File(dir, "nope.so").path, dir, "cell-2", jobs, 2, 5000, false, true)
            assertEquals(6, fw.count("scan")); assertTrue(m.keys.isEmpty()); assertTrue(m.lines.joinToString().contains("missing"))
        } finally { WarpscoutScan.exec = old }
    }

    @Test fun registrationFails() {
        val old = WarpscoutScan.exec
        try {
            val fw = FakeWs({ good }, regOk = false)
            WarpscoutScan.exec = { a, c, d, x -> fw.exec(a, c, d, x) }
            val dir = tmp(); val exe = File(dir, "libwarpscout.so").apply { writeText("") }.path
            val o = WarpscoutScan.run(exe, dir, "wifi-b", listOf("masque4" to null), 1, 5000, false, true)
            assertEquals(0, fw.count("scan")); assertNull(o.forKey("masque4")); assertTrue(o.lines.joinToString().contains("registration failed"))
            WarpscoutScan.run(exe, dir, "wifi-b", listOf("masque4" to null), 1, 5000, false, true); assertEquals("retried next connect", 2, fw.count("register"))
        } finally { WarpscoutScan.exec = old }
    }

    @Test fun findSni() {
        val old = WarpscoutScan.exec
        try {
            var out = none
            val fw = FakeWs({ out }, sniOut = "warpscout scan -proto masque-h2 -masque-sni www.speedtest.net\n")
            WarpscoutScan.exec = { a, c, d, x -> fw.exec(a, c, d, x) }
            val dir = tmp(); val exe = File(dir, "libwarpscout.so").apply { writeText("") }.path
            val o = WarpscoutScan.run(exe, dir, "wifi-c", listOf("masque4" to null), 1, 5000, false, true)
            assertNull(o.forKey("masque4")); assertNotNull("nothing passed → find-sni", o.sniSearch)
            o.sniSearch!!.join(5000)
            assertEquals(1, fw.count("find-sni")); assertEquals("www.speedtest.net", o.sniFound)
            assertEquals("www.speedtest.net", WarpscoutScan.sniFor(dir, "wifi-c"))
            out = good
            val n = WarpscoutScan.run(exe, dir, "wifi-c", listOf("masque4" to null), 1, 5000, false, true)
            val last = fw.calls.last { it[1] == "scan" }
            assertEquals("next scan uses the found SNI", "www.speedtest.net", last[last.indexOf("-masque-sni") + 1])
            assertEquals("www.speedtest.net", n.sni); assertNull("found something → no new search", n.sniSearch)
            assertEquals("other networks keep the default", WarpscoutPlan.DEFAULT_SNI, WarpscoutScan.sniFor(dir, "wifi-d"))
        } finally { WarpscoutScan.exec = old }
    }

    @Test fun wiring() {
        val e = src("Engines.kt")
        assertTrue("candidate key", e.contains("val wsKey: String? = if (spec.kind == Spec.Kind.Aether) WarpscoutPlan.key(name, spec.args) else null"))
        assertTrue("aether methods wait for warpscout before BPB; fallback clock from aether start",
            e.contains("prepareWarpscout(); if (onWs) t0 = System.currentTimeMillis()   // 0.12.0: MASQUE waits for warpscout; the fallback clock starts with aether\n            prepareBpb();"))
        assertTrue("engine args from the scan (endpoint + proven SNI), aether stays the engine",
            e.contains("WarpscoutPlan.engineArgs(name, spec.args, k, r.best, o.sni)") && e.contains("argv = b(inj); onWs = true; scanCacheKey = o.netKey"))
        assertTrue("waits at most WarpscoutPlan.waitMs", e.contains("waitFor(f, WarpscoutPlan.waitMs(scanTotalSec).toLong())"))
        assertTrue("no endpoint → aether's own scan", e.contains("if (o == null || r == null || inj == null) { notice = \"warpscout نشانی MASQUE نداد؛ MASQUE با اسکن خود موتور\"; return }"))
        assertTrue("fallback keeps the aether argv", Regex("argvFallback = argv\\n\\s*argv = b\\(inj\\)").containsMatchIn(e))
        assertTrue("fallback forgets the key on this network", e.contains("if (onWs) { onWs = false; val k = scanCacheKey; val wk = wsKey; if (k != null && wk != null) thread(isDaemon = true) { WarpscoutScan.forget(wsDir(ctx), k, wk) } }"))
        assertTrue("route cut / no data forget the key", e.contains("return onWs && wk != null && WarpscoutScan.forget(wsDir(ctx), k, wk)"))
        assertTrue("hybrid WARP engines prepare warpscout too", e.contains("w.prepareWarpscout(); w.prepareBpb(); w.spawn()") && e.contains("if (w.onBpb || w.onWs) {"))
        assertTrue("race starts warpscout with this network's key, fresh flag, IPv6", e.contains("startWarpscout(ctx, everyone, totalSec, log, cancelled)\n") &&
            e.contains("WarpscoutScan.run(exe, dir, key, jobs, sample, WarpscoutPlan.scanCapMs(totalSec), fresh, v6, cancelled)") &&
            e.contains("val jobs = WarpscoutScan.jobs(keys, Methods.NAT64_PREFIXES)") && e.contains("val sample = WarpscoutPlan.sampleFor(totalSec)"))
        assertTrue("warpscout from nativeLibraryDir", e.contains("val exe = \"\${ctx.applicationInfo.nativeLibraryDir}/\${WarpscoutPlan.LIB}\""))
        assertTrue("keys of every method incl. hybrid warps", e.contains("val keys = everyone.mapNotNull { it.wsKey }.distinct()"))
        val s = src("RahVpnService.kt")
        assertEquals("route cut and no data both forget the scanned endpoints", 2, Regex("if \\(w.forgetScanned\\(\\)\\)").findAll(s).count())
        assertFalse("never part of Direct: no warpscout / xray in the Rah (serverless) engine", Regex("helperArgv = listOf\\(\"\\\$lib/librahoutline.so\"[^\\n]*(warpscout|xray)").containsMatchIn(e))
    }

    @Test fun shipped() {
        val y = repo(".github/workflows/android.yml").readText()
        assertTrue("warpscout from the pinned source", y.contains("https://github.com/vernette/warpscout") && y.contains("git checkout -q 2ffee8fe30466cd08e3e4a840df8b4252ef9b287") && y.contains("= v0.19.0"))
        assertTrue("every ABI", y.contains("-o \"\$GITHUB_WORKSPACE/android/app/src/main/jniLibs/\$2/libwarpscout.so\" ."))
        assertTrue("APK must carry it", y.contains("for b in libxray.so libwarpscout.so"))
        assertTrue("flags checked on the real binary", y.contains("RAH_WS_ARGS=/tmp/wsargs") && y.contains("/tmp/warpscout-host \$cmd -h"))
        assertTrue("licences", y.contains("warpscout-LICENSE.txt") && y.contains("SenPaiScanner-LICENSE.txt") && y.contains("for l in warpscout-LICENSE.txt warpscout-NOTICE.md SenPaiScanner-LICENSE.txt SenPaiScanner-NOTICE.md"))
        assertTrue(repo("licenses/warpscout-LICENSE.txt").readText().contains("MIT License")); assertTrue(repo("licenses/warpscout-NOTICE.md").readText().contains("libwarpscout.so"))
        assertTrue("scanner mutants run in CI", y.contains("run: bash android/ci/scanmutants.sh"))
        val g = repo("android/app/build.gradle.kts").readText(); assertTrue("kept unstripped and extracted", g.contains("\"**/libwarpscout.so\""))
    }

    @Test fun senpaiPin() {
        val y = repo(".github/workflows/android.yml").readText()
        assertTrue("Hybrid engine pinned to 8c9792b (55ee3f3 + SenPai 72345f5)", y.contains("with: { ref: 8c9792bf2492875f286e92a3a40d304ac28a191b, path: desktop, sparse-checkout: src/outline }"))
        assertFalse("old pin gone", y.contains("ref: 55ee3f3dd0d12840cfb14c607087c612bb47bab8"))
        assertTrue("SenPai engine tests required", y.contains("go test -count=1 -run 'GoogleSenpai|TestGoogleScan|RouteFailover' .") &&
            !Regex("continue-on-error: true\\s*\\n\\s*timeout-minutes: 8\\s*\\n\\s*run: cd desktop/src/outline && go test -count=1 -run 'GoogleSenpai").containsMatchIn(y))
        val pin = repo("android/ci/enginepin.sh").readText()
        assertTrue("pin guard checks the SenPai probe", pin.contains("chk google.go   'func senpaiProbe'") && pin.contains("'func TestGoogleSenpai'"))
        assertTrue(repo("licenses/SenPaiScanner-LICENSE.txt").readText().contains("MIT")); assertTrue(repo("licenses/SenPaiScanner-NOTICE.md").readText().contains("8c9792b"))
    }

    /** Android 7.0/7.1 (minSdk 24): the scanners' processes must not use API-26 Process / ProcessBuilder calls (NoSuchMethodError there). */
    @Test fun api24Processes() {
        val dir = java.nio.file.Files.createTempDirectory("p24").toFile()
        val r = WarpscoutScan.runProcess(listOf("/bin/sh", "-c", "echo out; echo err 1>&2; exit 3"), 5000, dir)
        assertEquals(3, r.exit); assertEquals("out", r.out.trim()); assertEquals("stderr kept apart (JSON is on stdout)", "err", r.err.trim()); assertFalse(r.timedOut)
        val t0 = System.currentTimeMillis()
        val k = WarpscoutScan.runProcess(listOf("/bin/sh", "-c", "echo started; exec sleep 30"), 600, dir)
        assertTrue("killed at its cap", k.timedOut); assertTrue(System.currentTimeMillis() - t0 < 6000); assertTrue(k.out.contains("started"))
        // disconnect (race cancelled) kills warpscout at once: no scanner outlives the connection
        val stop = java.util.concurrent.atomic.AtomicBoolean(false); thread(isDaemon = true) { Thread.sleep(300); stop.set(true) }
        val t2 = System.currentTimeMillis()
        val c = WarpscoutScan.runProcess(listOf("/bin/sh", "-c", "exec sleep 30"), 20_000, dir) { stop.get() }
        assertTrue("cancelled → killed", c.cancelled && !c.timedOut && System.currentTimeMillis() - t2 < 5000)
        // run() hands the race's cancel to every warpscout process (register, scan, find-sni)
        val old = WarpscoutScan.exec
        try {
            val seen = java.util.concurrent.ConcurrentLinkedQueue<Boolean>()
            WarpscoutScan.exec = { a, _, d, x -> seen.add(x()); if (a[1] == "register") File(a[3]).writeText("{}"); WarpscoutScan.Exec().apply { exit = 0; out = good } }
            val exe = File(dir, "libwarpscout.so").apply { writeText("") }.path
            val gone = java.util.concurrent.atomic.AtomicInteger()
            WarpscoutScan.run(exe, dir, "wifi-z", listOf("masque4" to null), 1, 5000, false, true) { gone.incrementAndGet() > 2 }
            assertTrue("cancel reaches warpscout: $seen", seen.contains(true))
        } finally { WarpscoutScan.exec = old }
        val log = File(dir, "x.log"); val h = BpbScan.start(listOf("/bin/sh", "-c", "echo hello; echo err2 1>&2; exec sleep 30"), log)
        Thread.sleep(700); val t1 = System.currentTimeMillis(); h.close(); assertTrue("close kills", System.currentTimeMillis() - t1 < 4000)
        Thread.sleep(300); val lt = log.readText(); assertTrue(lt, lt.contains("hello") && lt.contains("err2"))
        val root = listOf(File("src/main/java"), File("app/src/main/java"), File("android/app/src/main/java")).first { it.exists() }
        val bad = Regex("""\.redirectOutput\(|\.redirectError\(|\.redirectInput\(|\.destroyForcibly\(|\.isAlive\b|\.waitFor\([^;\n]*TimeUnit""")
        for (f in root.walkTopDown().filter { it.extension == "kt" || it.extension == "java" }) f.readLines().forEachIndexed { i, l ->
            val code = l.substringBefore("//")
            if (!code.trim().startsWith("*") && bad.containsMatchIn(code)) fail("${f.name}:${i + 1} uses an API-26 process call: ${l.trim()}")
        }
    }
}
