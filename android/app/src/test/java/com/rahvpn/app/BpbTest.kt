package com.rahvpn.app

import com.sun.net.httpserver.HttpServer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.util.Collections
import java.util.Random
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread

/**
 * 0.12.0 Android scanners, WARP WireGuard → BPB-Warp-Scanner (port of Windows tools/bpbtest, 76c5c52): BPB constants and Iran noise,
 * endpoint generation, network rule 3/5/7, registration parse, X25519, Xray scan/engine configs, scoring and rank, plan (which methods,
 * waits, fallback), cache; runtime with a fake xray (loopback HTTP proxies: silent, 503 and 204 endpoints), fake registration API and
 * fake generate_204; wiring in Engines.kt / RahVpnService.kt / the Android workflow.
 */
class BpbTest {
    private fun src(n: String): String {
        val rel = "src/main/java/com/rahvpn/app/$n"
        return listOf(File(rel), File("app/$rel"), File("android/app/$rel")).first { it.exists() }.readText()
    }
    private fun repo(rel: String): File = listOf(File(rel), File("../$rel"), File("../../$rel")).first { it.exists() }

    @Test fun bpbConstants() {
        assertEquals(54, BpbWarp.PORTS.size); assertEquals(14, BpbWarp.V4_PREFIXES.size)
        assertTrue(BpbWarp.PORTS.contains(2408) && BpbWarp.PORTS.contains(1701) && BpbWarp.PORTS.contains(4500) && BpbWarp.PORTS.first() == 500 && BpbWarp.PORTS.last() == 8886)
        assertTrue(BpbWarp.V4_PREFIXES.contains("8.47.69.") && BpbWarp.V4_PREFIXES.contains("188.114.96.") && BpbWarp.V4_PREFIXES.contains("162.159.195."))
        assertEquals("rand", BpbWarp.NOISE_TYPE); assertEquals("50-100", BpbWarp.NOISE_PACKET); assertEquals("1-5", BpbWarp.NOISE_DELAY); assertEquals(5, BpbWarp.NOISE_COUNT)
        assertEquals(2000, BpbWarp.PROBE_TIMEOUT_MS); assertEquals(100, BpbWarp.ENDPOINT_STAGGER_MS); assertEquals(200, BpbWarp.RETRY_STAGGER_MS)
        assertEquals("www.gstatic.com", BpbWarp.PROBE_HOST); assertEquals("/generate_204", BpbWarp.PROBE_PATH)
        assertEquals(100, BpbWarp.NET_TEST_COUNT); assertEquals(5, BpbWarp.NET_TEST_CONCURRENCY)
        assertEquals("https://api.cloudflareclient.com/v0a4005/reg", BpbWarp.REG_URL); assertEquals("insomnia/8.6.1", BpbWarp.REG_USER_AGENT)
        assertEquals(1280, BpbWarp.MTU); assertEquals(5, BpbWarp.KEEP_ALIVE)
        assertEquals(40, BpbWarp.countFor(10)); assertEquals(70, BpbWarp.countFor(20)); assertEquals(100, BpbWarp.countFor(30)); assertEquals(1000, BpbWarp.countFor(0))
    }

    @Test fun generation() {
        val l = BpbWarp.generate(300, Random(1))
        assertEquals(300, l.size); assertEquals(300, l.toSet().size)
        for (e in l) {
            val c = e.lastIndexOf(':'); val ip = e.substring(0, c); val port = e.substring(c + 1).toInt()
            assertTrue(e, BpbWarp.V4_PREFIXES.any { ip.startsWith(it) } && ip.substringAfterLast('.').toInt() in 0..255)
            assertTrue(e, port in BpbWarp.PORTS)
        }
        assertTrue("random prefixes", l.map { it.substring(0, it.lastIndexOf('.')) }.toSet().size >= 10)
        assertEquals("2a01:4f8:c2c:123f:64:0:a29f:c001", BpbWarp.embed("2a01:4f8:c2c:123f:64::", "162.159.192.1"))
        assertEquals("2001:67c:2960:6464::bc72:6001", BpbWarp.embed("2001:67c:2960:6464::", "188.114.96.1"))
    }

    @Test fun networkRule() {
        assertEquals(3, BpbWarp.network(List(100) { 40L }).retries)
        assertEquals("good", BpbWarp.network(List(100) { 40L }).verdict)
        assertEquals(5, BpbWarp.network(List(100) { 120L }).retries)                         // median ≥ 100
        assertEquals(7, BpbWarp.network(List(100) { 250L }).retries)                         // median ≥ 200
        assertEquals(5, BpbWarp.network(List(94) { 40L } + List(6) { -1L }).retries)         // loss 6 %
        assertEquals(7, BpbWarp.network(List(89) { 40L } + List(11) { -1L }).retries)        // loss 11 %
        assertEquals(3, BpbWarp.network(List(100) { -1L }).retries)                          // unreachable → BPB fallback
        assertEquals("fallback", BpbWarp.network(List(100) { -1L }).verdict)
        // jitter = mean gap of the SORTED latencies: alternating 20/80 sorted is one 60 ms gap over 99 → 0.6 ms (good); unsorted would be 60
        assertEquals(3, BpbWarp.network(List(100) { if (it % 2 == 0) 20L else 80L }).retries)
        // sorted gaps averaging 6 ms → moderate, 12 ms → poor (median kept under 100)
        assertEquals(5, BpbWarp.network(List(10) { 10L + it * 6 }).retries)
        assertEquals(7, BpbWarp.network(List(8) { 5L + it * 12 }).retries)
        val s = BpbWarp.network(listOf(10L, 30L, 20L, -1L)); assertEquals(20L, s.median); assertEquals(25.0, s.loss, 0.01); assertEquals(10.0, s.jitter, 0.01)
    }

    @Test fun x25519() {
        fun hex(s: String) = ByteArray(s.length / 2) { s.substring(2 * it, 2 * it + 2).toInt(16).toByte() }
        fun hx(b: ByteArray) = b.joinToString("") { "%02x".format(it) }
        // RFC 7748 §6.1
        assertEquals("8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a", hx(X25519.publicKey(hex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a"))))
        assertEquals("de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f", hx(X25519.publicKey(hex("5dab087e624a8a4b79e17f8b83800ee66f3bb1292618b6fd1c2f8b27ff88e0eb"))))
        val c = X25519.clamp(ByteArray(32) { 0xff.toByte() }); assertEquals(0xf8, c[0].toInt() and 0xff); assertEquals(0x7f, c[31].toInt() and 0xff)
        assertEquals("AQID", B64.encode(byteArrayOf(1, 2, 3))); assertEquals("AQI=", B64.encode(byteArrayOf(1, 2)))
        assertEquals(listOf(1, 2, 3), B64.decode("AQID")!!.map { it.toInt() }); assertEquals(listOf(250, 1), B64.decode("+gE=")!!.map { it.toInt() and 0xff })
    }

    private val regJson = """{"id":"x","config":{"client_id":"AQID","peers":[{"public_key":"bmXOC+F1FxEMF9dyiK2H5/1SUtzH0JuVo51h2wPfgyo=","endpoint":{"v4":"162.159.192.1:0","v6":"[2606:4700:d0::a29f:c001]:0","host":"engage.cloudflareclient.com:2408"}}],"interface":{"addresses":{"v4":"172.16.0.2","v6":"2606:4700:110:8a36:df92:102a:9602:fa18"}},"services":{"http_proxy":"172.16.0.1:2480"}}}"""

    @Test fun registration() {
        val a = BpbWarp.parseReg(regJson, "cHJpdg==")!!
        assertEquals("bmXOC+F1FxEMF9dyiK2H5/1SUtzH0JuVo51h2wPfgyo=", a.peerPublicKey)
        assertEquals("2606:4700:110:8a36:df92:102a:9602:fa18", a.v6)   // the interface v6, not the peer endpoint v6
        assertEquals(listOf(1, 2, 3), a.reserved.toList())
        assertNull(BpbWarp.parseReg("{\"error\":1}", "k"))
        val b = BpbWarp.Account.load(a.save())!!; assertEquals(a.v6, b.v6); assertEquals("AQID", b.clientId)
        val body = BpbWarp.regBody("PUB", 0L)
        assertTrue(body.contains("\"tos\":\"1970-01-01T00:00:00.000Z\"") && body.contains("\"type\":\"Android\"") && body.contains("\"model\":\"PC\"") && body.contains("\"key\":\"PUB\"") && body.contains("\"warp_enabled\":true"))
    }

    @Test fun xrayConfigs() {
        val a = BpbWarp.parseReg(regJson, "cHJpdg==")!!
        val sc = BpbWarp.scanConfig(listOf("188.114.96.7:2408", "8.6.112.9:500"), a, true, 31080)
        assertTrue(sc.contains("\"port\":31080,\"tag\":\"http-in-1\"") && sc.contains("\"port\":31081,\"tag\":\"http-in-2\""))
        assertTrue(sc.contains("\"inboundTag\":[\"http-in-2\"],\"outboundTag\":\"proxy-2\""))
        assertEquals(5, Regex("\\{\"type\":\"rand\",\"packet\":\"50-100\",\"delay\":\"1-5\"\\}").findAll(sc).count())
        assertEquals(2, Regex("\"dialerProxy\":\"udp-noise\"").findAll(sc).count())
        assertTrue(sc.contains("\"mtu\":1280") && sc.contains("\"keepAlive\":5") && sc.contains("\"reserved\":[1,2,3]") && sc.contains("\"address\":[\"172.16.0.2/32\",\"2606:4700:110:8a36:df92:102a:9602:fa18/128\"]"))
        assertTrue(sc.contains("\"servers\":[\"8.8.8.8\"]") && sc.contains("\"queryStrategy\":\"UseIPv4\""))
        val ec = BpbWarp.engineConfig(listOf("a:1", "b:2", "c:3", "d:4"), a, 10813)
        assertTrue(ec.contains("\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":10813,\"settings\":{\"udp\":true}"))
        assertTrue(ec.contains("\"endpoint\":\"c:3\"") && !ec.contains("\"endpoint\":\"d:4\""))   // best 3
        assertTrue(ec.contains("\"strategy\":{\"type\":\"leastPing\"}") && ec.contains("\"probeInterval\":\"30s\"") && ec.contains("\"servers\":[\"1.1.1.1\"]"))
        assertEquals(3, Regex("\"dialerProxy\":\"udp-noise\"").findAll(ec).count()); assertTrue(ec.contains("\"noises\":["))
        // CI: the generated configs are checked by the real xray («xray run -test», android.yml)
        System.getenv("RAH_BPB_CFGOUT")?.takeIf { it.isNotEmpty() }?.let { d ->
            File(d).mkdirs(); File(d, "scan.json").writeText(BpbWarp.scanConfig(BpbWarp.generate(100, Random(2)), a, true, 31080)); File(d, "engine.json").writeText(ec)
        }
    }

    @Test fun scoring() {
        assertNull(BpbWarp.score("x", listOf(-1L, -1L, -1L)))
        val r = BpbWarp.score("x", listOf(100L, -1L, 50L))!!; assertEquals(75L, r.latency); assertEquals(33.3, r.loss, 0.1)
        val ranked = BpbWarp.rank(listOf(BpbWarp.Result("slow", 90, 0.0), null, BpbWarp.Result("fast", 20, 66.0), BpbWarp.Result("mid", 50, 0.0)))
        assertEquals(listOf("fast", "mid", "slow"), ranked.map { it.endpoint })   // latency only, loss not ranked
        assertEquals(0, BpbWarp.startMs(0, 0)); assertEquals(500, BpbWarp.startMs(3, 1)); assertEquals(1200, BpbWarp.startMs(10, 1))
        assertTrue(BpbWarp.is204("HTTP/1.1 204 No Content")); assertFalse(BpbWarp.is204("HTTP/1.1 200 OK")); assertFalse(BpbWarp.is204("HTTP/1.1 2040"))
        assertEquals("HEAD http://www.gstatic.com/generate_204 HTTP/1.1\r\nHost: www.gstatic.com\r\nUser-Agent: Go-http-client/1.1\r\nConnection: close\r\n\r\n",
            String(BpbWarp.proxyHead("www.gstatic.com", "/generate_204")))
    }

    @Test fun plan() {
        assertTrue(BpbPlan.eligible("wg", "--wg")); assertTrue(BpbPlan.eligible("hybrid-wg", "--wg"))
        assertFalse(BpbPlan.eligible("wg-psiphon", "--wg --psiphon")); assertFalse(BpbPlan.eligible("masque", "--masque --h2"))
        assertFalse(BpbPlan.eligible("gool-classic", "--gool-classic")); assertFalse(BpbPlan.eligible("wg-nat64-de", "--wg --peer [2a01:4f8:c2c:123f:64::a29f:c001]:2408"))
        // every WireGuard method the Plan builds for Auto / WireGuard mode / Hybrid
        val auto = Plan.specs(Mode.Auto, false, null, MethodOpts()).filter { BpbPlan.eligible(it.name, it.args) }.map { it.name }
        assertEquals(listOf("wg"), auto)
        assertEquals(listOf("wg"), Plan.specs(Mode.WireGuard, false, null, MethodOpts()).filter { BpbPlan.eligible(it.name, it.args) }.map { it.name })
        assertEquals(listOf("hybrid-wg"), Plan.hybrid(false, MethodOpts()).warps.filter { BpbPlan.eligible(it.name, it.args) }.map { it.name })
        assertEquals(25_000, BpbPlan.waitMs(30)); assertEquals(115_000, BpbPlan.waitMs(0))
        assertEquals(3, BpbPlan.fallbackSec(10)); assertEquals(5, BpbPlan.fallbackSec(20)); assertEquals(8, BpbPlan.fallbackSec(30)); assertEquals(12, BpbPlan.fallbackSec(0))
        assertEquals("--gool-classic --wiw-outer 1.2.3.4:500", BpbPlan.wiwOuter("gool-classic", "--gool-classic", "1.2.3.4:500"))
        assertNull(BpbPlan.wiwOuter("gool", "--gool", "1.2.3.4:500")); assertNull(BpbPlan.wiwOuter("gool-classic", "--gool-classic --wiw-outer x:1", "1.2.3.4:500"))
        assertEquals("wifi-wlan0-192-168-1-1", ScanNet.key("wifi", "wlan0", "192.168.1.1", null))
        assertEquals("cell-43211", ScanNet.key("cell", "rmnet0", null, "43211")); assertEquals("default", ScanNet.key(null, null, null, null))
        assertEquals("wifi-wlan0-fe80--1-wlan0", ScanNet.key("wifi", "wlan0", "fe80::1%wlan0", null))
    }

    @Test fun cache() {
        val a = BpbWarp.parseReg(regJson, "cHJpdg==")!!
        val rs = List(12) { BpbWarp.Result("188.114.96.$it:2408", 10L + it, 0.0) }
        val t = BpbScan.formatCache(a, rs, 1000)
        val o = BpbScan.parseCache(t, 1000 + 3600)!!
        assertEquals(BpbScan.CACHE_KEEP, o.ranked.size); assertEquals("188.114.96.0:2408", o.ranked[0].endpoint); assertTrue(o.fromCache && o.usable)
        assertNull("older than 7 days", BpbScan.parseCache(t, 1000 + 8L * 86400))
        assertNotNull(BpbScan.parseCache(t, 1000 + 6L * 86400))
        assertEquals("Wi-Fi123", BpbScan.netKey("Wi-Fi:123/"))
    }

    // ── runtime with fakes ──

    /** Fake generate_204 / registration API. */
    private fun http(handler: (com.sun.net.httpserver.HttpExchange) -> Unit): HttpServer =
        HttpServer.create(InetSocketAddress("127.0.0.1", 0), 50).apply { createContext("/") { ex -> try { handler(ex) } catch (_: Exception) { } finally { ex.close() } }; executor = java.util.concurrent.Executors.newCachedThreadPool(); start() }

    private class FakeXray(val behaviour: (Int) -> Int) {
        val starts = AtomicInteger(); val hits = ConcurrentHashMap<Int, AtomicInteger>(); val first = ConcurrentHashMap<Int, Long>()
        @Volatile var t0 = 0L
        /** behaviour(i): -1 silent, 0 = 503, else 204 after that many ms */
        fun start(argv: List<String>): AutoCloseable {
            starts.incrementAndGet()
            val cfg = File(argv[3]).readText()
            val ports = Regex("\"port\":(\\d+),\"tag\":\"http-in-(\\d+)\"").findAll(cfg).map { it.groupValues[1].toInt() to it.groupValues[2].toInt() - 1 }.toList()
            val socks = ports.map { (p, i) -> ServerSocket(p, 50, java.net.InetAddress.getByName("127.0.0.1")) to i }
            t0 = System.currentTimeMillis()
            val stop = java.util.concurrent.atomic.AtomicBoolean(false)
            for ((ss, i) in socks) thread(isDaemon = true) {
                while (!stop.get()) {
                    val s = try { ss.accept() } catch (_: Exception) { break }
                    first.putIfAbsent(i, System.currentTimeMillis() - t0)
                    hits.getOrPut(i) { AtomicInteger() }.incrementAndGet()
                    thread(isDaemon = true) {
                        try {
                            s.use { c ->
                                val req = ByteArray(512); c.getInputStream().read(req)
                                if (!String(req).startsWith("HEAD http://www.gstatic.com/generate_204 HTTP/1.1")) return@thread
                                val b = behaviour(i)
                                if (b < 0) { Thread.sleep(3000); return@thread }
                                if (b == 0) { c.getOutputStream().write("HTTP/1.1 503 Service Unavailable\r\n\r\n".toByteArray()); return@thread }
                                Thread.sleep(b.toLong()); c.getOutputStream().write("HTTP/1.1 204 No Content\r\n\r\n".toByteArray())
                            }
                        } catch (_: Exception) { }
                    }
                }
            }
            return AutoCloseable { stop.set(true); socks.forEach { try { it.first.close() } catch (_: Exception) { } } }
        }
    }

    private fun tmp() = java.nio.file.Files.createTempDirectory("bpb").toFile()

    @Test fun runtimeScan() {
        val regCalls = AtomicInteger(); val netCalls = AtomicInteger()
        val reg = http { ex -> regCalls.incrementAndGet(); val b = regJson.toByteArray(); ex.sendResponseHeaders(200, b.size.toLong()); ex.responseBody.write(b) }
        val net = http { ex -> netCalls.incrementAndGet(); ex.sendResponseHeaders(204, -1) }
        // endpoint i: 0,4 silent; 1,5 503; 2,6 204 after 300 ms; 3,7 204 after 20 ms
        val fx = FakeXray { i -> when (i % 4) { 0 -> -1; 1 -> 0; 2 -> 300; else -> 20 } }
        val old = BpbScan.start
        try {
            BpbScan.start = { argv, _ -> fx.start(argv) }
            val dir = tmp(); val xray = File(dir, "libxray.so").apply { writeText("") }.path
            val regUrl = "http://127.0.0.1:${reg.address.port}/reg"; val netUrl = "http://127.0.0.1:${net.address.port}/generate_204"
            val o = BpbScan.run(dir, xray, "wifi-test", 8, false, regUrl, netUrl)
            assertEquals(1, fx.starts.get()); assertEquals(1, regCalls.get()); assertTrue("network test ran", netCalls.get() >= 20)
            assertTrue(o.lines.joinToString("\n"), o.usable && !o.fromCache)
            assertEquals("only 204 endpoints rank", 4, o.ranked.size)
            assertTrue("ranked by real delay", o.ranked[0].latency < 200 && o.ranked[1].latency < 200 && o.ranked[2].latency >= 250 && o.ranked[3].latency >= 250)
            val tries = fx.hits[3]!!.get(); assertTrue("tries from the network test (3, or 5 on a loaded machine): $tries", tries == 3 || tries == 5)
            assertTrue("silent endpoints tried too", (fx.hits[4]?.get() ?: 0) == tries)
            // BPB's stagger: endpoint i starts ~ i × 100 ms after endpoint 0
            assertTrue("stagger ${fx.first}", fx.first[7]!! - fx.first[1]!! >= 500)
            // cache hit: no xray, no registration
            val c = BpbScan.run(dir, xray, "wifi-test", 8, false, regUrl, netUrl)
            assertTrue(c.fromCache); assertEquals(1, fx.starts.get()); assertEquals(1, regCalls.get()); assertEquals(o.ranked[0].endpoint, c.ranked[0].endpoint)
            // another network → scans
            BpbScan.run(dir, xray, "cell-43211", 4, false, regUrl, netUrl); assertEquals(2, fx.starts.get())
            // fresh (after a failed race) → scans again, new registration
            BpbScan.run(dir, xray, "wifi-test", 4, true, regUrl, netUrl); assertEquals(3, fx.starts.get()); assertEquals(3, regCalls.get())
            // forget → scans again
            assertTrue(BpbScan.forget(dir, "wifi-test")); assertFalse(BpbScan.forget(dir, "wifi-test"))
            assertNull(BpbScan.cached(dir, "wifi-test"))
            // registration API down → the last registration is used, the scan still runs
            reg.stop(0)
            val f = BpbScan.run(dir, xray, "wifi-test", 4, false, regUrl, netUrl)
            assertEquals(4, fx.starts.get()); assertTrue(f.lines.joinToString().contains("last registration")); assertNotNull(f.account)
            // no xray binary → no scan, the engine scans by itself
            val n = BpbScan.run(tmp(), File(dir, "missing.so").path, "x", 4, false, regUrl, netUrl)
            assertFalse(n.usable); assertEquals(4, fx.starts.get()); assertTrue(n.lines[0].contains("xray missing"))
        } finally { BpbScan.start = old; try { reg.stop(0) } catch (_: Exception) { }; net.stop(0) }
    }

    @Test fun runtimeProbe() {
        // the real-delay probe counts only a 204 through the proxy, within 2 s
        fun serve(resp: String?, delay: Long): Int {
            val ss = ServerSocket(0, 5, java.net.InetAddress.getByName("127.0.0.1"))
            thread(isDaemon = true) { try { ss.accept().use { c -> c.getInputStream().read(ByteArray(512)); Thread.sleep(delay); if (resp != null) c.getOutputStream().write(resp.toByteArray()) } } catch (_: Exception) { } finally { ss.close() } }
            return ss.localPort
        }
        assertTrue(BpbScan.probe(serve("HTTP/1.1 204 No Content\r\n\r\n", 10)) >= 0)
        assertEquals(-1L, BpbScan.probe(serve("HTTP/1.1 200 OK\r\n\r\n", 10)))
        assertEquals(-1L, BpbScan.probe(serve("HTTP/1.1 204 No Content\r\n\r\n", 2500)))
        assertEquals(-1L, BpbScan.probe(serve(null, 10)))
    }

    @Test fun wiring() {
        val e = src("Engines.kt")
        assertTrue("race starts the scans before the engines", Regex("startScans\\(ctx, all, budget.level.totalSec, log, cancelled\\)\\s*\\n\\s*// 0.11.6a[^\\n]*\\n\\s*StartPlan.delays").containsMatchIn(e))
        assertTrue("BPB scan for eligible methods incl. hybrid warps", e.contains("val everyone = all.flatMap { listOf(it) + it.warpsC }") && e.contains("if (everyone.none { it.bpbEligible }) return"))
        assertTrue("scan with this network's key and the race's fresh flag", e.contains("BpbScan.run(dir, xray, key, n, fresh, cancelled = cancelled)") && e.contains("val key = NetWatch.scanNetKey(ctx); val fresh = freshScan; val n = BpbWarp.countFor(totalSec)"))
        assertTrue("xray from nativeLibraryDir", e.contains("val xray = \"\${ctx.applicationInfo.nativeLibraryDir}/libxray.so\"") && e.contains("val xray = \"\$lib/libxray.so\""))
        assertTrue("aether methods wait for BPB, fallback clock from xray start", e.contains("prepareBpb(); if (onBpb) t0 = System.currentTimeMillis()   // 0.12.0"))
        assertTrue("engine = xray with the BPB engine config", e.contains("argv = listOf(xray, \"run\", \"-c\", cfg.path); onBpb = true") && e.contains("BpbWarp.engineConfig(o.endpoints, o.account!!, port)"))
        assertTrue("fallback when no data", e.contains("{ dropPeerIfDue((System.currentTimeMillis() - t0) / 1000.0); continue }"))
        assertTrue("fallback when xray exits", e.contains("if (proc!!.exited && onBpb && dropPeerIfDue(Double.MAX_VALUE)) continue"))
        assertTrue("fallback forgets the network's cache", e.contains("if (onBpb) { onBpb = false; val k = scanCacheKey; if (k != null) thread(isDaemon = true) { BpbScan.forget(bpbDir(ctx), k) } }"))
        assertTrue("fallback back to aether argv", e.contains("argv = fb\n") && e.contains("argvFallback = argv\n"))
        assertTrue("hybrid WARP engines prepare BPB", e.contains("w.prepareBpb(); w.spawn()") && e.contains("w.dropPeerIfDue(fb.toDouble())"))
        assertTrue("gool-classic outer hop from the cached BPB best", e.contains("all.filter { it.useWiwOuter(best.endpoint) }"))
        val s = src("RahVpnService.kt")
        assertTrue("route cut forgets BPB endpoints", Regex("if \\(w.forgetScanned\\(\\)\\)[^\\n]*\\n\\s*Candidate.freshScan = true; autoReconnect\\(this, mode\\)").containsMatchIn(s))
        assertTrue("no data forgets BPB endpoints", Regex("GaveUp -> \\{[\\s\\S]{0,300}?w.forgetScanned\\(\\)").containsMatchIn(s))
        val d = src("Diag.kt"); assertTrue(d.contains("fun scanNetKey(ctx: Context)") && d.contains("ScanNet.key("))
    }

    @Test fun shippedXray() {
        val y = repo(".github/workflows/android.yml").readText()
        assertTrue("xray built from bia-pain-bache/Xray-core v25.5.16 (BPB-Warp-Scanner's xray), pinned commit", y.contains("bia-pain-bache/Xray-core") && y.contains("e31dfe0921af80f8e3ffffc685624d12dc2ee194"))
        assertTrue("xray for every ABI", y.contains("-o \"\$GITHUB_WORKSPACE/android/app/src/main/jniLibs/\$2/libxray.so\"") && y.contains("\"arm armeabi-v7a armv7a-linux-androideabi24\""))
        assertTrue("xray -test on the generated configs", y.contains("RAH_BPB_CFGOUT") && y.contains("run -test -c"))
        assertTrue("licences in the APK", y.contains("BPB-Warp-Scanner-LICENSE.txt") && y.contains("xray-LICENSE-MPL-2.0.txt"))
        assertTrue(repo("licenses/BPB-Warp-Scanner-LICENSE.txt").readText().contains("GNU GENERAL PUBLIC LICENSE"))
        assertTrue(repo("licenses/BPB-Warp-Scanner-NOTICE.md").readText().contains("e03a4d6"))
        val g = repo("android/app/build.gradle.kts").readText(); assertTrue("xray kept unstripped and extracted", g.contains("\"**/libxray.so\""))
    }
}
