package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread
import kotlin.random.Random

/**
 * 0.12.0 اندروید: BPB-Warp-Scanner (پورت BpbWarp.cs / BpbWarpScan.cs ویندوز، tools/bpbtest) — ثابت‌های BPB، نشانی‌ها و NAT64، کیفیت شبکه
 * ۳/۵/۷، پارس ثبت‌نام، X25519 (بردارهای RFC 7748)، پیکربندی‌های اسکن / موتور (RAH_XRAY_CFGOUT → CI «xray run -test»)، پنجرهٔ اسکن
 * (fit / early / partial)، حافظهٔ هر شبکه، BpbPlan، و اجرای واقعی اسکن با سرورهای جعلی ثبت‌نام / آزمون شبکه / xray (probePortFor).
 */
class BpbWarpTest {
    private fun out(name: String, cfg: String) { System.getenv("RAH_XRAY_CFGOUT")?.let { d -> File(d).mkdirs(); File(d, name).writeText(cfg) } }
    private fun hex(s: String) = ByteArray(s.length / 2) { s.substring(it * 2, it * 2 + 2).toInt(16).toByte() }
    private fun hexOf(b: ByteArray) = b.joinToString("") { "%02x".format(it.toInt() and 0xff) }
    private val acc = BpbWarp.Account("cHJpdmF0ZWtleXByaXZhdGVrZXlwcml2YXRla2V5MDA=", "bmFyZWFwdWJsaWNrZXlwdWJsaWNrZXlwdWJsaWNrZXk=", "2606:4700:110:8a36::1", "AQID")
    private fun tmp() = kotlin.io.path.createTempDirectory("bpb").toFile()

    @Test fun constantsAreBpbs() {
        assertEquals(54, BpbWarp.PORTS.size); assertEquals(54, BpbWarp.PORTS.distinct().size)
        assertTrue(BpbWarp.PORTS.first() == 500 && BpbWarp.PORTS.last() == 8886 && 2408 in BpbWarp.PORTS && 4500 in BpbWarp.PORTS)
        assertEquals(14, BpbWarp.V4_PREFIXES.size)
        assertTrue(BpbWarp.V4_PREFIXES.all { it.endsWith(".") && it.count { c -> c == '.' } == 3 } && "162.159.192." in BpbWarp.V4_PREFIXES && "8.47.69." in BpbWarp.V4_PREFIXES)
        assertEquals(listOf("rand", "50-100", "1-5"), listOf(BpbWarp.NOISE_TYPE, BpbWarp.NOISE_PACKET, BpbWarp.NOISE_DELAY)); assertEquals(5, BpbWarp.NOISE_COUNT)
        assertEquals(listOf(3, 5, 7), listOf(BpbWarp.RETRIES_GOOD, BpbWarp.RETRIES_MODERATE, BpbWarp.RETRIES_POOR))
        assertEquals(listOf(200, 100, 2000), listOf(BpbWarp.RETRY_STAGGER_MS, BpbWarp.ENDPOINT_STAGGER_MS, BpbWarp.PROBE_TIMEOUT_MS))
        assertEquals(listOf(1280, 5), listOf(BpbWarp.MTU, BpbWarp.KEEP_ALIVE))
        assertEquals("https://api.cloudflareclient.com/v0a4005/reg", BpbWarp.REG_URL)
        assertEquals(listOf(40, 40, 70, 70, 100, 1000), listOf(BpbWarp.countFor(5), BpbWarp.countFor(10), BpbWarp.countFor(15), BpbWarp.countFor(20), BpbWarp.countFor(30), BpbWarp.countFor(0)))
        assertEquals(listOf(0, 100, 200, 500), listOf(BpbWarp.startMs(0, 0), BpbWarp.startMs(1, 0), BpbWarp.startMs(0, 1), BpbWarp.startMs(1, 2)))
    }

    @Test fun generateAndNat64() {
        val l = BpbWarp.generate(3000, Random(7))
        assertEquals(3000, l.size); assertEquals("unique (3000 of 14×256×54 would repeat ~23 times at random)", 3000, l.toSet().size)
        for (e in l) {
            val ip = e.substringBeforeLast(':'); val port = e.substringAfterLast(':').toInt()
            assertTrue(e, BpbWarp.V4_PREFIXES.any { ip.startsWith(it) } && ip.substringAfterLast('.').toInt() in 0..255 && port in BpbWarp.PORTS)
        }
        assertEquals("same seed = same list", BpbWarp.generate(20, Random(3)), BpbWarp.generate(20, Random(3)))
        assertEquals("2a01:4f8:c2c:123f:64::bc72:6007", BpbWarp.embed("2a01:4f8:c2c:123f:64::", "188.114.96.7"))
        assertEquals("2a00:1098:2b::a29f:c0ff", BpbWarp.embed("2a00:1098:2b::", "162.159.192.255"))
        val n = BpbWarp.generateNat64("2a00:1098:2b::", 30, Random(9))
        assertEquals(30, n.size)
        assertTrue(n.all { Regex("^\\[2a00:1098:2b::[0-9a-f]{1,4}:[0-9a-f]{1,4}]:\\d+$").matches(it) && it.substringAfterLast(':').toInt() in BpbWarp.PORTS })
        assertEquals("NAT64 embeds the same BPB IPv4 space", BpbWarp.generate(30, Random(9)).map { e -> "[" + BpbWarp.embed("2a00:1098:2b::", e.substringBeforeLast(':')) + "]:" + e.substringAfterLast(':') }, n)
    }

    @Test fun networkQuality357() {
        val good = BpbWarp.network(List(100) { 50L })
        assertEquals(listOf(3, 100, 50), listOf(good.retries, good.ok, good.median.toInt())); assertEquals("good", good.verdict); assertEquals(0.0, good.loss, 0.0)
        val moderate = BpbWarp.network(List(100) { 150L })
        assertEquals(5, moderate.retries); assertEquals("moderate", moderate.verdict)
        val poor = BpbWarp.network(List(100) { 250L })
        assertEquals(7, poor.retries); assertEquals("slow/unstable", poor.verdict)
        val lossy5 = BpbWarp.network(List(95) { 50L } + List(5) { -1L })
        assertEquals("5 % loss = moderate", 5, lossy5.retries); assertEquals(5.0, lossy5.loss, 1e-9)
        val lossy10 = BpbWarp.network(List(90) { 50L } + List(10) { -1L })
        assertEquals("10 % loss = poor", 7, lossy10.retries)
        val jitter = BpbWarp.network(listOf(40L, 60L))
        assertEquals("median of sorted ok", 60L, jitter.median); assertEquals(20.0, jitter.jitter, 1e-9); assertEquals("jitter ≥ 10 = poor", 7, jitter.retries)
        assertEquals("jitter 5..10 = moderate", 5, BpbWarp.network(listOf(40L, 46L)).retries)
        assertEquals("one sample: no jitter", 3, BpbWarp.network(listOf(40L)).retries)
        val none = BpbWarp.network(List(10) { -1L })
        assertTrue("no answer → fallback with BPB's default tries", none.ok == 0 && none.retries == 3 && none.verdict == "fallback" && none.total == 10)
    }

    @Test fun accountAndRegistration() {
        assertEquals(listOf(1, 2, 3), acc.reserved)
        assertEquals(listOf(0, 0, 0), BpbWarp.Account("a", "b", "c", "").reserved)
        assertEquals(listOf(0, 0, 0), BpbWarp.Account("a", "b", "c", "!!notbase64!!").reserved)
        val back = BpbWarp.Account.load(acc.save())!!
        assertEquals(listOf(acc.privateKey, acc.peerPublicKey, acc.v6, acc.clientId), listOf(back.privateKey, back.peerPublicKey, back.v6, back.clientId))
        assertNull(BpbWarp.Account.load("private_key=x\nv6=y")); assertNull(BpbWarp.Account.load(null))
        assertEquals("{\"install_id\":\"\",\"fcm_token\":\"\",\"tos\":\"1970-01-02T03:04:05.006Z\",\"type\":\"Android\",\"model\":\"PC\",\"locale\":\"en_US\",\"warp_enabled\":true,\"key\":\"PUB\"}",
            BpbWarp.regBody("PUB", 86400_000L + 3 * 3600_000L + 4 * 60_000L + 5_006L))
        val reg = "{\"id\":\"x\",\"config\":{\"client_id\":\"AQID\",\"peers\":[{\"public_key\":\"PEER\",\"endpoint\":{\"host\":\"engage.cloudflareclient.com:2408\"}}],\"interface\":{\"addresses\":{\"v4\":\"172.16.0.2\",\"v6\":\"2606:4700::1\"}}}}"
        val a = BpbWarp.parseReg(reg, "PRIV")!!
        assertEquals(listOf("PRIV", "PEER", "2606:4700::1", "AQID"), listOf(a.privateKey, a.peerPublicKey, a.v6, a.clientId))
        assertNull("no peer", BpbWarp.parseReg(reg.replace("\"public_key\":\"PEER\",", ""), "PRIV"))
        assertNull("no v6", BpbWarp.parseReg(reg.replace(",\"v6\":\"2606:4700::1\"", ""), "PRIV"))
        assertNull(BpbWarp.parseReg("not json", "PRIV")); assertNull(BpbWarp.parseReg(null, "PRIV"))
    }

    @Test fun x25519Rfc7748() {
        // RFC 7748 §5.2 vector 1 and §6.1 Diffie-Hellman
        assertEquals("c3da55379de9c6908e94ea4df28d084f32eccf03491c71f754b4075577a28552",
            hexOf(X25519.mul(hex("a546e36bf0527c9d3b16154b82465edd62144c0ac1fc5a18506a2244ba449ac4"), hex("e6db6867583030db3594c1a424b15f7c726624ec26b3353b10a903a6d0ab1c4c"))))
        val aPriv = hex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a"); val bPriv = hex("5dab087e624a8a4b79e17f8b83800ee66f3bb1292618b6fd1c2f8b27ff88e0eb")
        val aPub = X25519.publicKey(aPriv); val bPub = X25519.publicKey(bPriv)
        assertEquals("8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a", hexOf(aPub))
        assertEquals("de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f", hexOf(bPub))
        assertEquals("4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742", hexOf(X25519.mul(aPriv, bPub)))
        assertEquals("4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742", hexOf(X25519.mul(bPriv, aPub)))
        val k = X25519.newPrivate()
        assertTrue("clamped", (k[0].toInt() and 7) == 0 && (k[31].toInt() and 0x80) == 0 && (k[31].toInt() and 0x40) != 0 && k.size == 32)
    }

    @Test fun scanAndEngineConfigs() {
        val eps = listOf("162.159.192.10:2408", "188.114.96.7:500", "8.6.112.1:4500", "8.47.69.9:8886")
        val scan = BpbWarp.scanConfig(eps, acc, true, 31080)
        out("bpb-scan.json", scan)
        val s = MiniJson.parse(scan) as Map<*, *>
        val ins = s["inbounds"] as List<*>; val outs = s["outbounds"] as List<*>
        assertEquals(eps.size, ins.size)
        assertEquals(listOf(31080.0, 31081.0, 31082.0, 31083.0), ins.map { (it as Map<*, *>)["port"] })
        assertTrue(ins.all { (it as Map<*, *>)["protocol"] == "http" && it["listen"] == "127.0.0.1" })
        assertEquals("direct + udp-noise + one WireGuard per endpoint", 2 + eps.size, outs.size)
        val noise = outs.map { it as Map<*, *> }.first { it["tag"] == BpbWarp.NOISE_TAG }
        val ns = (noise["settings"] as Map<*, *>)["noises"] as List<*>
        assertTrue("5 × rand 50-100 B, 1-5 ms", ns.size == 5 && ns.all { (it as Map<*, *>)["type"] == "rand" && it["packet"] == "50-100" && it["delay"] == "1-5" })
        val wg = outs.map { it as Map<*, *> }.filter { it["protocol"] == "wireguard" }
        assertEquals(eps, wg.map { (((it["settings"] as Map<*, *>)["peers"] as List<*>)[0] as Map<*, *>)["endpoint"] })
        val w0 = wg[0]["settings"] as Map<*, *>
        assertTrue(w0["mtu"] == 1280.0 && w0["reserved"] == listOf(1.0, 2.0, 3.0) && w0["secretKey"] == acc.privateKey && (w0["address"] as List<*>).contains("2606:4700:110:8a36::1/128"))
        assertTrue("every WireGuard dials through the noise", wg.all { ((it["streamSettings"] as Map<*, *>)["sockopt"] as Map<*, *>)["dialerProxy"] == BpbWarp.NOISE_TAG })
        val rules = ((s["routing"] as Map<*, *>)["rules"] as List<*>).map { it as Map<*, *> }
        assertTrue("inbound i → proxy-(i+1)", eps.indices.all { i -> rules.any { r -> r["inboundTag"] == listOf("http-in-${i + 1}") && r["outboundTag"] == "proxy-${i + 1}" } })
        assertFalse("no noise when off", BpbWarp.scanConfig(eps, acc, false, 31080).contains(BpbWarp.NOISE_TAG))

        val eng = BpbWarp.engineConfig(eps, acc, 10815)
        out("bpb-engine.json", eng)
        val e = MiniJson.parse(eng) as Map<*, *>
        val ein = (e["inbounds"] as List<*>).single() as Map<*, *>
        assertTrue(ein["protocol"] == "socks" && ein["port"] == 10815.0 && ein["listen"] == "127.0.0.1")
        val ewg = (e["outbounds"] as List<*>).map { it as Map<*, *> }.filter { it["protocol"] == "wireguard" }
        assertEquals("best 3 endpoints only", eps.take(3), ewg.map { (((it["settings"] as Map<*, *>)["peers"] as List<*>)[0] as Map<*, *>)["endpoint"] })
        assertTrue("engine WireGuard resolves both families", ewg.all { (it["settings"] as Map<*, *>)["domainStrategy"] == "ForceIPv4v6" })
        val bal = (((e["routing"] as Map<*, *>)["balancers"] as List<*>)[0] as Map<*, *>)
        assertTrue("leastPing balancer", (bal["strategy"] as Map<*, *>)["type"] == "leastPing" && bal["fallbackTag"] == "proxy-1" && bal["selector"] == listOf("proxy-"))
        assertTrue("observatory", (e["observatory"] as Map<*, *>)["probeInterval"] == "30s")
        assertTrue(eng.contains("\"dialerProxy\":\"udp-noise\""))
        val nat = BpbWarp.engineConfig(BpbWarp.generateNat64("2a01:4f9:c010:3f02:64::", 3, Random(1)), acc, 10816)
        out("bpb-nat64-engine.json", nat)
        assertTrue(nat.contains("\"endpoint\":\"[2a01:4f9:c010:3f02:64::"))
        out("bpb-nat64-scan.json", BpbWarp.scanConfig(BpbWarp.generateNat64("2a00:1098:2b::", 4, Random(2)), acc, true, 33080))
    }

    @Test fun scoreRankWindow() {
        val r = BpbWarp.score("a:1", listOf(100L, -1L, 200L, -1L))!!
        assertEquals(150L, r.latency); assertEquals(50.0, r.loss, 1e-9)
        assertNull(BpbWarp.score("a:1", listOf(-1L, -1L)))
        assertEquals("rank by latency only", listOf("c", "a"), BpbWarp.rank(listOf(BpbWarp.Result("a", 90, 0.0), null, BpbWarp.Result("c", 80, 66.0))).map { it.endpoint })
        // 0.12.0-scan-window
        assertEquals(4000, BpbWarp.netCapFor(null)); assertEquals(1000, BpbWarp.netCapFor(2000)); assertEquals(1550, BpbWarp.netCapFor(6200)); assertEquals(4000, BpbWarp.netCapFor(60000))
        assertEquals(5000, BpbWarp.regTimeoutFor(null)); assertEquals(1500, BpbWarp.regTimeoutFor(2000)); assertEquals(2170, BpbWarp.regTimeoutFor(6200)); assertEquals(5000, BpbWarp.regTimeoutFor(60000))
        assertEquals(100 to 3, BpbWarp.fit(100, 3, null))
        assertEquals("count shrinks first", 39 to 3, BpbWarp.fit(100, 3, 6200))
        assertEquals(40 to 7, BpbWarp.fit(40, 7, 100000))
        assertEquals("then tries (not below 2), at least 8 endpoints", 8 to 2, BpbWarp.fit(100, 3, 2500))
        assertEquals("tries drop to reach 8 endpoints", 8 to 3, BpbWarp.fit(100, 7, 3100))
        assertEquals("fewer asked than 8", 5 to 2, BpbWarp.fit(5, 3, 2500))
        assertTrue(BpbWarp.earlyReady(3, false) && !BpbWarp.earlyReady(2, false) && BpbWarp.earlyReady(1, true) && !BpbWarp.earlyReady(0, true))
        val P = BpbWarp.PENDING
        val part = BpbWarp.partial(listOf("a", "b", "c"), listOf(longArrayOf(50, P, P), longArrayOf(P, P, P), longArrayOf(-1, 30, P)))
        assertEquals("pending tries are not losses", listOf("c", "a"), part.map { it.endpoint }); assertEquals(0.0, part[1].loss, 0.0); assertEquals(50.0, part[0].loss, 1e-9)
        assertTrue(BpbWarp.is204("HTTP/1.1 204 No Content") && BpbWarp.is204("HTTP/1.0 204") && !BpbWarp.is204("HTTP/1.1 200 OK") && !BpbWarp.is204("HTTP/1.1 2040") && !BpbWarp.is204(null))
        assertEquals("HEAD http://www.gstatic.com/generate_204 HTTP/1.1\r\nHost: www.gstatic.com\r\nUser-Agent: Go-http-client/1.1\r\nConnection: close\r\n\r\n",
            String(BpbWarp.proxyHead(BpbWarp.PROBE_HOST, BpbWarp.PROBE_PATH), Charsets.US_ASCII))
    }

    @Test fun bpbPlan() {
        assertTrue(BpbPlan.eligible("wg", "--wg") && BpbPlan.eligible("hybrid-wg", " --wg ") && !BpbPlan.eligible("wg", "--wg --psiphon") && !BpbPlan.eligible("wg-psiphon", "--wg") && !BpbPlan.eligible("masque", "--wg"))
        assertEquals(40 * 100 + 15000, BpbPlan.waitMs(10)); assertEquals(1000 * 100 + 15000, BpbPlan.waitMs(0))
        assertEquals("de", BpbPlan.nat64Cc("wg-nat64-de", "--wg --peer [2a01:4f8:c2c:123f:64::a29f:c001]:2408"))
        assertEquals("fi", BpbPlan.nat64Cc("hybrid-wg-nat64-fi", "--wg --peer [x]:1"))
        assertNull(BpbPlan.nat64Cc("wg-nat64-de", "--wg --peer [x]:1 --psiphon")); assertNull(BpbPlan.nat64Cc("masque-nat64-de", "--masque --peer [x]:1"))
        assertNull(BpbPlan.nat64Cc("wg-nat64-de", "--wg")); assertNull(BpbPlan.nat64Cc("wg-nat64-de", "--wg --peer [x]:1 --masque"))
        assertEquals(listOf(13, 5, 333), listOf(BpbPlan.nat64Count(10, 3), BpbPlan.nat64Count(10, 20), BpbPlan.nat64Count(0, 3)))
        assertEquals(13 * 3 * 100 + 15000, BpbPlan.nat64WaitMs(10, 3))
        assertEquals(listOf("de" to "1", "fi" to "a", "de" to "2", "fi" to "b", "de" to "3"), BpbPlan.interleave(listOf("de" to listOf("1", "2", "3"), "fi" to listOf("a", "b"))))
        assertEquals(ScanGate.BPB, "bpb"); assertEquals("bpb-wg4", BpbPlan.SCAN_KEY)
    }

    @Test fun cachePerNetwork() {
        val ranked = listOf(BpbWarp.Result("1.1.1.1:2408", 80, 0.0), BpbWarp.Result("2.2.2.2:500", 95, 33.3))
        val text = BpbWarpScan.formatCache(acc, ranked, 1000)
        assertTrue(text.contains("ep=1.1.1.1:2408|80|0.0") && text.contains("ep=2.2.2.2:500|95|33.3") && text.contains("at=1000"))
        val o = BpbWarpScan.parseCache(text, 1000 + 3600)!!
        assertTrue(o.fromCache && o.usable && o.endpoints == listOf("1.1.1.1:2408", "2.2.2.2:500") && o.account!!.clientId == "AQID")
        assertNull("older than 7 days", BpbWarpScan.parseCache(text, 1000 + 7 * 86400 + 1))
        assertNotNull(BpbWarpScan.parseCache(text, 1000 + 7 * 86400))
        assertNull("no endpoints", BpbWarpScan.parseCache(BpbWarpScan.formatCache(acc, emptyList(), 1000), 1001))
        assertEquals("keeps 10", 10, BpbWarpScan.formatCache(acc, List(15) { BpbWarp.Result("1.1.1.$it:500", it.toLong(), 0.0) }, 1).split('\n').count { it.startsWith("ep=") })
        assertEquals("default", BpbWarpScan.netKey(null)); assertEquals("wifiab12", BpbWarpScan.netKey("wifi:ab/12")); assertEquals("wifi-1", BpbWarpScan.netKey("wifi-1")); assertEquals("wifiab12-nat64-de", BpbWarpScan.nat64NetKey("wifi:ab/12", "de"))
        val old = BpbWarpScan.dir
        try {
            BpbWarpScan.dir = tmp()
            File(BpbWarpScan.dir, "wifi1.txt").writeText(BpbWarpScan.formatCache(acc, ranked, System.currentTimeMillis() / 1000))
            File(BpbWarpScan.dir, "wifi1-nat64-de.txt").writeText(BpbWarpScan.formatCache(acc, ranked, System.currentTimeMillis() / 1000))
            assertNotNull(BpbWarpScan.cached("wifi1")); assertNull("other network", BpbWarpScan.cached("wifi2")); assertNotNull(BpbWarpScan.cached("wifi1", "de"))
            assertTrue(BpbWarpScan.forget("wifi1")); assertNull(BpbWarpScan.cached("wifi1")); assertFalse(BpbWarpScan.forget("wifi1"))
            assertNotNull("NAT64 cache is separate", BpbWarpScan.cached("wifi1", "de"))
            assertTrue(BpbWarpScan.forget("wifi1", "de")); assertNull(BpbWarpScan.cached("wifi1", "de"))
        } finally { BpbWarpScan.dir = old }
    }

    // ── اجرای واقعی با سرورهای جعلی ──
    private class Srv(val answer: (String) -> String) : AutoCloseable {
        val ss = ServerSocket(0, 200, java.net.InetAddress.getByName("127.0.0.1")); val port get() = ss.localPort; val hits = AtomicInteger()
        init { thread(isDaemon = true) { while (!ss.isClosed) { val c = try { ss.accept() } catch (_: Exception) { break }
            thread(isDaemon = true) { try { c.use { s -> s.soTimeout = 3000; val i = s.getInputStream(); val buf = StringBuilder()
                while (!buf.contains("\r\n\r\n")) { val b = i.read(); if (b < 0) break; buf.append(b.toChar()) }
                val cl = Regex("(?i)content-length:\\s*(\\d+)").find(buf)?.groupValues?.get(1)?.toInt() ?: 0
                val body = ByteArray(cl); var n = 0; while (n < cl) { val k = i.read(body, n, cl - n); if (k <= 0) break; n += k }
                hits.incrementAndGet(); s.getOutputStream().write(answer(buf.toString() + String(body)).toByteArray()); s.getOutputStream().flush() } } catch (_: Exception) { } } } } }
        override fun close() = ss.close()
    }
    private fun deadPort() = ServerSocket(0).use { it.localPort }

    @Test(timeout = 60_000) fun runWithFakeServers() {
        val regBody = AtomicInteger()
        val reg = Srv { req -> if (req.startsWith("POST ") && req.contains("\"warp_enabled\":true")) regBody.incrementAndGet()
            val j = "{\"config\":{\"client_id\":\"AQID\",\"peers\":[{\"public_key\":\"PEER\"}],\"interface\":{\"addresses\":{\"v6\":\"2606:4700::9\"}}}}"
            "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: ${j.length}\r\nConnection: close\r\n\r\n$j" }
        val ok204 = Srv { "HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n" }
        val ok200 = Srv { "HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n" }
        val dead = deadPort()
        val saved = listOf(BpbWarpScan.dir, BpbWarpScan.start, BpbWarpScan.regUrl, BpbWarpScan.netUrl, BpbWarpScan.probePortFor)
        val starts = AtomicInteger(); var base = -1; var allGood = false; var cfgText = ""
        try {
            BpbWarpScan.dir = tmp()
            BpbWarpScan.regUrl = "http://127.0.0.1:${reg.port}/v0a4005/reg"
            BpbWarpScan.netUrl = "http://127.0.0.1:${ok204.port}/generate_204"
            BpbWarpScan.start = { cfg, _ -> starts.incrementAndGet(); cfgText = cfg.readText(); AutoCloseable { } }
            // inbound i: even → answers 204, odd → answers 200 (a captive page, not a WARP tunnel)
            BpbWarpScan.probePortFor = { p -> if (base < 0) base = p; if (allGood || (p - base) % 2 == 0) ok204.port else ok200.port }
            val early = ArrayList<BpbWarpScan.Outcome>()
            val o = BpbWarpScan.run("wifi-test", 8, true, { false }, true, null, { 6000 }) { e -> synchronized(early) { early.add(e) } }
            assertEquals("one fresh WARP registration (POST with our key)", 1, regBody.get())
            assertTrue("100 network-test requests", ok204.hits.get() >= 100)
            assertEquals(1, starts.get())
            assertEquals(8, o.scanned)
            assertTrue("fresh registration used", o.account!!.peerPublicKey == "PEER" && o.account!!.v6 == "2606:4700::9")
            assertEquals("only endpoints that answered 204 are ranked", 4, o.ranked.size)
            val eps = Regex("\"endpoint\":\"([^\"]+)\"").findAll(cfgText).map { it.groupValues[1] }.toList()
            assertEquals(8, eps.size)
            assertEquals(eps.filterIndexed { i, _ -> i % 2 == 0 }.toSet(), o.endpoints.toSet())
            assertTrue("no loss on answering endpoints", o.ranked.all { it.loss == 0.0 })
            assertTrue(o.lines.any { it.contains("network good") && it.contains("3 tries per endpoint") && it.contains("new WARP registration") })
            assertTrue("scan window: partial ranking reached the engine early", early.size == 1 && early[0].early && early[0].ranked.size >= BpbWarp.EARLY_ENDPOINTS)
            // cache: same network → no scan, no registration
            val c = BpbWarpScan.run("wifi-test", 8, false, { false })
            assertTrue(c.fromCache && c.endpoints == o.endpoints && starts.get() == 1 && regBody.get() == 1)
            // registration API down → last registration
            BpbWarpScan.regUrl = "http://127.0.0.1:$dead/reg"
            val o2 = BpbWarpScan.run("wifi-other", 8, true, { false })
            assertTrue("last registration reused", o2.account?.peerPublicKey == "PEER" && o2.lines.any { it.contains("last registration") })
            // no xray → nothing, engine scans by itself
            assertFalse(BpbWarpScan.run("wifi-3", 8, true, { false }, hasXray = false).usable)
            // NAT64: per gateway, own cache, no IPv6 → none
            base = -1; allGood = true
            val gw = listOf("de" to "2a01:4f8:c2c:123f:64::", "uk" to "2a00:1098:2b::")
            assertTrue(BpbWarpScan.runNat64("wifi-test", gw, 4, true, false, { false }).byCc.isEmpty())
            BpbWarpScan.regUrl = "http://127.0.0.1:${reg.port}/v0a4005/reg"
            val seen = ArrayList<String>()
            val n = BpbWarpScan.runNat64("wifi-test", gw, 4, true, true, { false }, onGateway = { cc, _ -> synchronized(seen) { seen.add(cc) } })
            assertTrue(n.forCc("de") != null && n.forCc("uk") != null && seen.containsAll(listOf("de", "uk")))
            assertTrue(n.forCc("de")!!.endpoints.all { it.startsWith("[2a01:4f8:c2c:123f:64::") } && n.forCc("uk")!!.endpoints.all { it.startsWith("[2a00:1098:2b::") })
            assertNotNull(BpbWarpScan.cached("wifi-test", "de")); assertNotNull(BpbWarpScan.cached("wifi-test", "uk"))
        } finally {
            reg.close(); ok204.close(); ok200.close()
            @Suppress("UNCHECKED_CAST") run { BpbWarpScan.dir = saved[0] as File; BpbWarpScan.start = saved[1] as (File, String) -> AutoCloseable; BpbWarpScan.regUrl = saved[2] as String
                BpbWarpScan.netUrl = saved[3] as String?; BpbWarpScan.probePortFor = saved[4] as ((Int) -> Int)? }
        }
    }
}
