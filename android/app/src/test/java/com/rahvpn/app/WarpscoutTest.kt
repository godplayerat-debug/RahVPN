package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.util.concurrent.atomic.AtomicInteger

/**
 * 0.12.0 اندروید: warpscout (پورت Warpscout.cs / WarpscoutScan.cs ویندوز) — کلید هر روش، آرگومان‌های aether (--peer / --mim-outer +
 * --masque-sni)، آرگومان‌های register / scan / find-sni، پارس خروجی scan و رویدادهای stream، حافظهٔ هر شبکه، و اجرای اسکن با
 * WarpscoutScan.run جعلی (حافظه بی‌اسکن، تحویل زودهنگام، NAT64 بی IPv6، find-sni وقتی هیچ نشانی رد نشد).
 */
class WarpscoutTest {
    private fun tmp() = kotlin.io.path.createTempDirectory("ws").toFile()
    private val done = "{\"event\":\"done\",\"result\":{\"version\":1,\"proto\":\"masque-h2\",\"total\":14,\"working_count\":3,\"best\":\"162.159.198.2:443\"," +
        "\"working\":[{\"endpoint\":\"162.159.198.1:443\",\"tun_ping_ms\":120.0,\"loss_pct\":0.0},{\"endpoint\":\"162.159.198.2:443\",\"tun_ping_ms\":90.0,\"loss_pct\":0.0,\"node\":\"FRA\"}," +
        "{\"endpoint\":\"162.159.198.3:443\",\"torn\":true}],\"torn\":[{\"endpoint\":\"162.159.198.3:443\"}]}}"
    private fun ev(ep: String, ping: Double, torn: Boolean = false) = "{\"event\":\"endpoint\",\"endpoint\":{\"endpoint\":\"$ep\",\"tun_ping_ms\":$ping${if (torn) ",\"torn\":true" else ""}}}"

    @Test fun keys() {
        assertEquals("masque4", WarpscoutPlan.key("masque", "--masque --h2"))
        assertEquals("masque4", WarpscoutPlan.key("hybrid-masque", "--masque --h2 --scan turbo"))
        assertEquals("masque4", WarpscoutPlan.key("warp-psiphon", "--masque --h2 --psiphon --psiphon-country DE"))
        assertEquals("masque4", WarpscoutPlan.key("mim", "--mim --h2"))
        assertEquals("masque-nat64-de", WarpscoutPlan.key("masque-nat64-de", "--masque --h2 --peer [2a01:4f8:c2c:123f:64::a29f:c001]:443"))
        assertNull("QUIC MASQUE", WarpscoutPlan.key("masque", "--masque"))
        assertNull("mim with its own outer", WarpscoutPlan.key("mim", "--mim --h2 --mim-outer 1.2.3.4:443"))
        assertNull("fixed peer without NAT64", WarpscoutPlan.key("masque", "--masque --h2 --peer 1.2.3.4:443"))
        assertNull("NAT64 without peer", WarpscoutPlan.key("masque-nat64-de", "--masque --h2"))
        assertNull("WARP inside Psiphon", WarpscoutPlan.key("psiphon-warp", "--masque --h2 --psiphon-reverse"))
        assertNull(WarpscoutPlan.key("x", "--masque --h2 --psiphon-only")); assertNull("WARP via free config", WarpscoutPlan.key("warp-free", "--masque --h2 --upstream socks5://127.0.0.1:10892"))
        assertNull("WireGuard", WarpscoutPlan.key("wg", "--wg")); assertNull(WarpscoutPlan.key("gool", "--gool --masque --h2")); assertNull(WarpscoutPlan.key("x", ""))
        assertTrue(WarpscoutPlan.isKey("masque4") && WarpscoutPlan.isKey("masque-nat64-fi") && !WarpscoutPlan.isKey("masque6") && !WarpscoutPlan.isKey(null))
        assertEquals("warpscout-masque4", WarpscoutPlan.scanKey("masque4"))
    }

    @Test fun engineArgs() {
        assertEquals("--masque --h2 --peer 1.2.3.4:443 --masque-sni www.cloudflare.com", WarpscoutPlan.engineArgs("masque", "--masque --h2", "masque4", "1.2.3.4:443", "www.cloudflare.com"))
        assertEquals("NAT64: peer replaced", "--masque --h2 --peer [2a01::a29f:c702]:443 --masque-sni a.example.com",
            WarpscoutPlan.engineArgs("masque-nat64-de", "--masque --h2 --peer [2a01::a29f:c001]:443", "masque-nat64-de", "[2a01::a29f:c702]:443", "a.example.com"))
        assertEquals("mim: outer hop", "--mim --h2 --mim-outer 1.2.3.4:443 --masque-sni www.cloudflare.com", WarpscoutPlan.engineArgs("mim", "--mim --h2", "masque4", "1.2.3.4:443", "www.cloudflare.com"))
        assertNull("bad endpoint", WarpscoutPlan.engineArgs("masque", "--masque --h2", "masque4", "1.2.3.400:443", "www.cloudflare.com"))
        assertNull("bad sni", WarpscoutPlan.engineArgs("masque", "--masque --h2", "masque4", "1.2.3.4:443", "bad sni"))
        assertNull("other key", WarpscoutPlan.engineArgs("masque", "--masque --h2", "masque-nat64-de", "1.2.3.4:443", "www.cloudflare.com"))
        assertNull("already has an SNI", WarpscoutPlan.engineArgs("masque", "--masque --h2 --masque-sni x.com", "masque4", "1.2.3.4:443", "www.cloudflare.com"))
        assertNull(WarpscoutPlan.engineArgs("masque", "--masque --h2", "masque4", null, "www.cloudflare.com"))
        assertTrue(WarpscoutPlan.validEndpoint("[2a01:4f8::1]:443") && WarpscoutPlan.validEndpoint("1.2.3.4:1") && !WarpscoutPlan.validEndpoint("1.2.3.4:0") && !WarpscoutPlan.validEndpoint("1.2.3.4:70000") && !WarpscoutPlan.validEndpoint("host:443") && !WarpscoutPlan.validEndpoint(""))
        assertTrue(WarpscoutPlan.validSni("www.cloudflare.com") && !WarpscoutPlan.validSni("localhost") && !WarpscoutPlan.validSni("-a.com") && !WarpscoutPlan.validSni(null))
    }

    @Test fun argsAndTiming() {
        assertEquals(listOf("register", "-a", "/d/a.json"), WarpscoutPlan.registerArgs("/d/a.json"))
        assertEquals(listOf("scan", "-p", "masque-h2", "-P", "-stream-json", "-no-report", "-a", "/d/a.json", "-masque-sni", "www.cloudflare.com", "-masque-attempts", "3", "-t", "2", "-jt", "14", "-n", "2"),
            WarpscoutPlan.scanArgs("/d/a.json", "www.cloudflare.com", 2))
        assertEquals(listOf("-target", "2a00:1098:2b::a29f:c600/120,2a00:1098:2b::a29f:c700/120", "-n", "1"),
            WarpscoutPlan.scanArgs("a", "s.com", 1, WarpscoutPlan.nat64Targets("2a00:1098:2b::")).takeLast(4))
        assertEquals(listOf("find-sni", "-p", "masque-h2", "-plain", "-a", "a"), WarpscoutPlan.findSniArgs("a"))
        assertEquals("www.cloudflare.com", WarpscoutPlan.DEFAULT_SNI)
        assertEquals(listOf(1, 1, 2, 5), listOf(WarpscoutPlan.sampleFor(10), WarpscoutPlan.sampleFor(20), WarpscoutPlan.sampleFor(30), WarpscoutPlan.sampleFor(0)))
        assertEquals(listOf(14, 28), listOf(WarpscoutPlan.targets(1), WarpscoutPlan.targets(2)))
        assertEquals(5000 + 8000 + 2000, WarpscoutPlan.waitMs(10)); assertEquals(5000 + 2 * 8000 + 2000, WarpscoutPlan.waitMs(30)); assertEquals(WarpscoutPlan.waitMs(30) + 30000, WarpscoutPlan.scanCapMs(30))
        assertEquals("0.19.0", WarpscoutPlan.VERSION); assertTrue(WarpscoutPlan.COMMIT.startsWith("2ffee8f"))
    }

    @Test fun parseOutputs() {
        val r = WarpscoutPlan.parseScan("noise\n" + ev("162.159.198.1:443", 120.0) + "\n" + done + "\n")!!
        assertEquals(listOf("masque-h2", 14, 3, 1), listOf(r.proto, r.total, r.workingCount, r.tornCount))
        assertEquals("best first, torn never", listOf("162.159.198.2:443", "162.159.198.1:443"), r.ranked)
        assertEquals("plain -json too", r.ranked, WarpscoutPlan.parseScan("log line\n" + done.substringAfter("\"result\":").dropLast(1))!!.ranked)
        assertNull("other schema version", WarpscoutPlan.parseScan(done.replace("\"version\":1", "\"version\":2")))
        assertNull(WarpscoutPlan.parseScan("")); assertNull(WarpscoutPlan.parseScan("no json"))
        assertEquals(listOf("162.159.198.1:443"), WarpscoutPlan.parseScan(done.replace("\"best\":\"162.159.198.2:443\"", "\"best\":\"9.9.9.9:1\"").replace("{\"endpoint\":\"162.159.198.2:443\",\"tun_ping_ms\":90.0,\"loss_pct\":0.0,\"node\":\"FRA\"},", ""))!!.ranked)
        val e = WarpscoutPlan.parseEndpointEvent(ev("1.2.3.4:443", 80.5))!!
        assertTrue(e.endpoint == "1.2.3.4:443" && e.tunPingMs == 80.5 && !e.torn)
        assertNull(WarpscoutPlan.parseEndpointEvent(done)); assertNull(WarpscoutPlan.parseEndpointEvent("{\"event\":\"progress\",\"endpoint\":\"1.2.3.4:443\"}")); assertNull(WarpscoutPlan.parseEndpointEvent(ev("bad", 1.0)))
        assertEquals("early: by tunnel ping, torn out", listOf("2.2.2.2:1", "1.1.1.1:1", "3.3.3.3:1"),
            WarpscoutPlan.earlyRanked(listOf(WarpscoutPlan.Ep("1.1.1.1:1", 100.0), WarpscoutPlan.Ep("2.2.2.2:1", 50.0), WarpscoutPlan.Ep("4.4.4.4:1", 10.0, torn = true), WarpscoutPlan.Ep("3.3.3.3:1"))))
        assertTrue(WarpscoutPlan.earlyReady(3, false) && !WarpscoutPlan.earlyReady(2, false) && WarpscoutPlan.earlyReady(1, true) && !WarpscoutPlan.earlyReady(0, true))
        assertEquals("a.example.com", WarpscoutPlan.parseFindSni("\u001b[32mfound\u001b[0m\n  warpscout scan -proto masque-h2 -masque-sni a.example.com\n"))
        assertEquals("no -masque-sni = warpscout's default", WarpscoutPlan.WARPSCOUT_DEFAULT_SNI, WarpscoutPlan.parseFindSni("warpscout scan -proto masque-h2"))
        assertNull(WarpscoutPlan.parseFindSni("nothing found")); assertNull(WarpscoutPlan.parseFindSni("warpscout scan -proto masque-h2 -masque-sni bad_sni"))
    }

    @Test fun cacheAndJobs() {
        val c = WarpscoutScan.parseCache("sni=a.example.com\nmasque4|1.2.3.4:443|100\nmasque-nat64-de|[2a01::1]:443|200\nbad|1.2.3.4:443|1\nmasque4|nope|1\n")
        assertEquals("a.example.com", c.sni); assertEquals(2, c.rows.size)
        assertEquals(listOf("1.2.3.4:443"), WarpscoutScan.fresh(c, "masque4", 100 + 7 * 86400))
        assertTrue("older than 7 days", WarpscoutScan.fresh(c, "masque4", 101 + 7 * 86400).isEmpty())
        WarpscoutScan.put(c, "masque4", List(12) { "1.1.1.$it:443" }, 500)
        assertEquals("keeps 10 per key", 10, c.rows.count { it.first == "masque4" })
        val back = WarpscoutScan.parseCache(WarpscoutScan.formatCache(c))
        assertTrue(back.sni == "a.example.com" && back.rows.size == 11)
        assertEquals(listOf("masque-nat64-de" to "2a01:4f8:c2c:123f:64::a29f:c600/120,2a01:4f8:c2c:123f:64::a29f:c700/120", "masque4" to null),
            WarpscoutScan.jobs(listOf("masque4", "masque-nat64-de", "masque4", "masque-nat64-xx", "wg"), Methods.NAT64_PREFIXES.map { it.first to it.second }))
    }

    @Test(timeout = 30_000) fun scanWithFakeRun() {
        val saved = Triple(WarpscoutScan.dir, WarpscoutScan.exe, WarpscoutScan.run)
        val calls = ArrayList<List<String>>(); val scans = AtomicInteger()
        try {
            WarpscoutScan.dir = tmp(); WarpscoutScan.exe = "/fake/libwarpscout.so"
            var masqueOut = done
            WarpscoutScan.run = { argv, _, _, onLine ->
                synchronized(calls) { calls.add(argv) }
                when (argv[0]) {
                    "register" -> { File(argv[2]).writeText("{}"); WarpscoutScan.Exec(0) }
                    "scan" -> { scans.incrementAndGet()
                        if (argv.contains("-target")) WarpscoutScan.Exec(1, "", "no route", false)
                        else { for (i in 1..3) onLine?.invoke(ev("162.159.198.$i:443", 100.0 - i)); WarpscoutScan.Exec(0, masqueOut) } }
                    "find-sni" -> WarpscoutScan.Exec(0, "warpscout scan -proto masque-h2 -masque-sni found.example.com\n")
                    else -> WarpscoutScan.Exec()
                }
            }
            val got = ArrayList<WarpscoutScan.KeyResult>()
            val jobs = WarpscoutScan.jobs(listOf("masque4", "masque-nat64-de"), Methods.NAT64_PREFIXES.map { it.first to it.second })
            // no IPv6: NAT64 job not run
            val o = WarpscoutScan.scan("wifi-1", jobs, 2, 10000, false, false, { false }, null, { k -> synchronized(got) { got.add(k) } }, { 5000 })
            assertTrue("registered once", WarpscoutScan.accountFile.exists() && calls.count { it[0] == "register" } == 1)
            assertTrue(o.lines.any { it.contains("no IPv6") }); assertNull(o.forKey("masque-nat64-de"))
            assertEquals(listOf("162.159.198.2:443", "162.159.198.1:443"), o.forKey("masque4")!!.ranked)
            assertTrue("early delivery from stream events (≥3 passed), not again at the end", got.size == 1 && got[0].ranked == listOf("162.159.198.3:443", "162.159.198.2:443", "162.159.198.1:443"))
            val scanArgv = calls.first { it[0] == "scan" }
            assertTrue(scanArgv.containsAll(listOf("-P", "-stream-json", "-masque-sni", "www.cloudflare.com", "-n", "2")))
            // cache: no new scan
            got.clear()
            val o2 = WarpscoutScan.scan("wifi-1", jobs.filter { it.first == "masque4" }, 2, 10000, false, true, { false }, null, { k -> got.add(k) })
            assertTrue(o2.forKey("masque4")!!.fromCache && scans.get() == 1 && got.single().fromCache)
            assertEquals("www.cloudflare.com", WarpscoutScan.sniFor("wifi-1"))
            assertTrue(WarpscoutScan.forget("wifi-1", "masque4")); assertFalse(WarpscoutScan.forget("wifi-1", "masque4"))
            // nothing passed → find-sni in the background; next connect uses its SNI
            masqueOut = done.replace("\"working\":[", "\"working\":[],\"x\":[").replace("\"best\":\"162.159.198.2:443\"", "\"best\":null")
            val o3 = WarpscoutScan.scan("wifi-1", jobs.filter { it.first == "masque4" }, 2, 10000, true, true, { false })
            assertNull(o3.forKey("masque4")); assertNotNull(o3.sniSearch); o3.sniSearch!!.join(5000)
            assertEquals("found.example.com", WarpscoutScan.sniFor("wifi-1"))
            // NAT64 with IPv6: -target, failure = no result (engine scans by itself)
            val o4 = WarpscoutScan.scan("wifi-2", jobs.filter { it.first != "masque4" }, 2, 10000, true, true, { false })
            assertTrue(calls.any { it[0] == "scan" && it.contains("-target") && it.contains("-n") && it[it.indexOf("-n") + 1] == "1" })
            assertNull(o4.forKey("masque-nat64-de")); assertTrue(o4.lines.any { it.contains("no result") })
            // no binary → engines scan by themselves
            WarpscoutScan.exe = null
            assertTrue(WarpscoutScan.scan("wifi-3", jobs, 2, 1000, true, true, { false }).lines.any { it.contains("libwarpscout.so missing") })
        } finally { WarpscoutScan.dir = saved.first; WarpscoutScan.exe = saved.second; WarpscoutScan.run = saved.third }
    }
}
