package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.DataInputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import kotlin.concurrent.thread

/** ایران‌مستقیم اندروید: در حالت پیش‌فرض (بدون جداسازی دستی) دامنه‌های ایرانی باید مستقیم بروند. */
class SplitTest {
    private val none = SplitConfig(false, emptyList(), emptyList())

    @Test fun irDirectDefaultSendsIranianDomainsDirect() {
        assertTrue(Split.isDirect("www.aparat.com", none, true))
        assertTrue(Split.isDirect("filimo.com", none, true))
        assertTrue(Split.isDirect("my.irancell.ir", none, true))
        assertTrue(Split.isDirect("example.xn--mgba3a4f16a", none, true))
        assertFalse(Split.isDirect("www.google.com", none, true))
        assertFalse(Split.isDirect("notaparat.com", none, true))
        assertFalse(Split.isDirect(null, none, true))
    }

    @Test fun irDirectOffKeepsIranianDomainsInTunnel() {
        assertFalse(Split.isDirect("www.aparat.com", none, false))
        assertFalse(Split.isDirect("example.ir", none, false))
    }

    @Test fun explicitSelectionBeatsIrDirect() {
        val onlyAparat = SplitConfig(true, emptyList(), listOf("aparat.com"))
        assertFalse(Split.isDirect("www.aparat.com", onlyAparat, true))   // کاربر صریحاً تونل خواسته
        assertTrue(Split.isDirect("www.google.com", onlyAparat, true))    // انتخاب‌نشده در only مستقیم
        val bypassGoogle = SplitConfig(false, emptyList(), listOf("google.com"))
        assertTrue(Split.isDirect("www.google.com", bypassGoogle, false))
        assertTrue(Split.isDirect(null, onlyAparat, true))
    }

    // 2026-12-29 item 4 (owner): aparat / filimo / irancell direct in every method incl. Ghostunnel / Fenix — the front proxy decision has no method input
    @Test fun iranDirectFrontProxyForEveryMethod() {
        assertTrue(Split.domainProxyNeeded(false, 0, 0, true))
        assertTrue(Split.domainProxyNeeded(true, 0, 0, true))
        assertFalse(Split.domainProxyNeeded(false, 0, 0, false))
        assertTrue(Split.domainProxyNeeded(true, 0, 2, false))
        assertFalse(Split.domainProxyNeeded(true, 1, 2, true))   // only selected apps: their traffic only
        for (h in listOf("aparat.com", "www.aparat.com", "filimo.com", "irancell.ir", "my.irancell.ir", "mtnirancell.ir", "www.digikala.com"))
            assertTrue(h, Split.isDirect(h, none, true))
        assertTrue(Split.IRAN_DOMAINS.containsAll(listOf("aparat.com", "filimo.com", "irancell.ir")))
        assertFalse("radiojavan is filtered inside Iran, never direct", Split.isDirect("www.radiojavan.com", none, true))
        assertFalse(Split.isDirect("www.google.com", none, true))
    }

    // Tor stability: Tor forces MapDNS + SplitProxy (domain names, not IP literals / UDP DNS Tor cannot carry),
    // even with irDirect off and no split domains — «these apps only» included (smoke SPLIT_APP_ONLY with a
    // Tor winner); in that mode isDirect tunnels everything from the allowed apps, so nothing leaks direct.
    @Test fun torForcesDomainProxy() {
        assertTrue(Split.domainProxyNeeded(false, 0, 0, false, tor = true))
        assertTrue(Split.domainProxyNeeded(true, 0, 0, false, tor = true))
        assertTrue(Split.domainProxyNeeded(true, 0, 0, true, tor = true))
        assertTrue(Split.domainProxyNeeded(true, 1, 0, false, tor = true))    // only selected apps (Tor winner)
        assertTrue(Split.domainProxyNeeded(true, 1, 2, true, tor = true))
        assertFalse(Split.domainProxyNeeded(true, 1, 0, false, tor = false))  // non-Tor app-only: no front proxy
        assertFalse(Split.domainProxyNeeded(false, 0, 0, false, tor = false))
        assertFalse(Split.domainProxyNeeded(true, 0, 0, false))               // default tor = false
        val appOnly = SplitConfig(true, listOf("com.android.shell"), emptyList())
        assertFalse(Split.isDirect("www.cloudflare.com", appOnly, true))      // allowed app: tunnels, never direct
        assertFalse(Split.isDirect(null, appOnly, true))                      // raw IP from allowed app: tunnels
        assertTrue(Split.isDirect("www.aparat.com", appOnly, true))           // irDirect still applies
        assertFalse(Split.isDirect("www.aparat.com", appOnly, false))
        val appOnlySites = SplitConfig(true, listOf("com.android.shell"), listOf("google.com"))
        assertFalse(Split.isDirect("www.google.com", appOnlySites, false))    // domain list not applied with apps
        assertFalse(Split.isDirect("www.cloudflare.com", appOnlySites, false))
    }

    // ── P0 SplitProxy: upstream handshake cap, failed-socket cleanup, udpDropped, DNS off the relay ──

    private fun socksGreeting(c: Socket) {
        val o = c.getOutputStream(); val i = DataInputStream(c.getInputStream())
        o.write(byteArrayOf(5, 1, 0)); o.flush()
        val g = ByteArray(2); i.readFully(g); assertEquals(0, g[1].toInt())
    }
    private fun readReply(c: Socket): ByteArray {
        val i = DataInputStream(c.getInputStream())
        val h = ByteArray(4); i.readFully(h)
        val addr = when (h[3].toInt()) {
            1 -> ByteArray(4).also { i.readFully(it) }
            3 -> { val n = i.readUnsignedByte(); ByteArray(n).also { i.readFully(it) } }
            else -> ByteArray(16).also { i.readFully(it) }
        }
        val port = ByteArray(2); i.readFully(port)
        return h + addr + port
    }
    private fun waitUntil(ms: Long, cond: () -> Boolean): Boolean {
        val end = System.currentTimeMillis() + ms
        while (System.currentTimeMillis() < end) { if (cond()) return true; Thread.sleep(25) }
        return cond()
    }

    @Test fun upstreamHandshakeTimeoutAndCleanupWiring() {
        assertEquals(30_000, SplitProxy.UPSTREAM_HANDSHAKE_TIMEOUT_MS)
        val src = (java.io.File("src/main/java/com/rahvpn/app/Split.kt").takeIf { it.exists() }
            ?: java.io.File("app/src/main/java/com/rahvpn/app/Split.kt")).readText()
        assertTrue(src.contains("u.soTimeout = UPSTREAM_HANDSHAKE_TIMEOUT_MS"))
        assertTrue(src.contains("catch (e: Exception) { q(u); open.remove(u); throw e }"))
        // DNS resolve for direct UDP runs on the pool, not in the relay loop
        val iDns = src.indexOf("                                pool.execute {")   // the DNS offload, not the accept loop
        assertTrue(iDns > 0 && src.indexOf("cache.getOrPut(host) { InetAddress.getByName(host) }", iDns) > iDns)
        assertTrue(src.contains("val udpDropped = AtomicLong(0)"))
    }

    @Test fun failedUpstreamHandshakeCleansSocket() {
        // fake engine SOCKS that rejects the greeting auth: upstream() must close+untrack its socket
        val upstream = ServerSocket(0, 50, InetAddress.getByName("127.0.0.1"))
        thread(isDaemon = true) {
            try {
                val u = upstream.accept(); val i = DataInputStream(u.getInputStream())
                val g = ByteArray(3); i.readFully(g)
                u.getOutputStream().write(byteArrayOf(5, 0xFF.toByte())); u.getOutputStream().flush()
                Thread.sleep(200); u.close()
            } catch (_: Exception) { }
        }
        val proxy = SplitProxy(upstream.localPort, none, false).start()
        try {
            Socket("127.0.0.1", proxy.port).use { c ->
                c.soTimeout = 5000; socksGreeting(c)
                val host = "example.com".toByteArray(Charsets.US_ASCII)
                c.getOutputStream().write(byteArrayOf(5, 1, 0, 3, host.size.toByte()) + host + byteArrayOf(0, 80)); c.getOutputStream().flush()
                val rep = readReply(c)
                assertTrue("connect must fail, rep=" + rep[1], rep[1].toInt() != 0)
            }
            val openField = SplitProxy::class.java.getDeclaredField("open").apply { isAccessible = true }
            val open = openField.get(proxy) as Set<*>
            assertTrue("failed upstream socket leaked in open: $open", waitUntil(3000) { open.isEmpty() })
        } finally { proxy.close(); upstream.close() }
    }

    @Test fun udpDroppedCountedAndDnsOffRelay() {
        // fake engine: TCP SOCKS for UDP ASSOCIATE + its UDP relay socket
        val upUdp = DatagramSocket(InetSocketAddress(InetAddress.getByName("127.0.0.1"), 0))
        val upstream = ServerSocket(0, 50, InetAddress.getByName("127.0.0.1"))
        thread(isDaemon = true) {
            try {
                val u = upstream.accept(); val i = DataInputStream(u.getInputStream()); val o = u.getOutputStream()
                val g = ByteArray(3); i.readFully(g); o.write(byteArrayOf(5, 0)); o.flush()
                val h = ByteArray(4); i.readFully(h); i.readFully(ByteArray(4)); i.readFully(ByteArray(2))
                o.write(byteArrayOf(5, 0, 0, 1, 127, 0, 0, 1, (upUdp.localPort shr 8).toByte(), upUdp.localPort.toByte())); o.flush()
                while (i.read() >= 0) { }   // keep the control connection open
            } catch (_: Exception) { }
        }
        val directUdp = DatagramSocket(0)   // wildcard: localhost may resolve to ::1 or 127.0.0.1
        thread(isDaemon = true) {   // direct target: echo with a marker
            val buf = ByteArray(2048)
            try { while (true) { val p = DatagramPacket(buf, buf.size); directUdp.receive(p)
                directUdp.send(DatagramPacket("yo".toByteArray(), 2, p.socketAddress)) } } catch (_: Exception) { }
        }
        val cfg = SplitConfig(false, emptyList(), listOf("localhost", "rah-test.invalid"))
        val proxy = SplitProxy(upstream.localPort, cfg, false).start()
        val ctrl = Socket("127.0.0.1", proxy.port); ctrl.soTimeout = 5000
        val client = DatagramSocket(InetSocketAddress(InetAddress.getByName("127.0.0.1"), 0))
        try {
            socksGreeting(ctrl)
            ctrl.getOutputStream().write(byteArrayOf(5, 3, 0, 1, 0, 0, 0, 0, 0, 0)); ctrl.getOutputStream().flush()
            val rep = readReply(ctrl); assertEquals(0, rep[1].toInt())
            val relayPort = ((rep[rep.size - 2].toInt() and 0xff) shl 8) or (rep[rep.size - 1].toInt() and 0xff)
            val relay = InetSocketAddress(InetAddress.getByName("127.0.0.1"), relayPort)
            fun udpPacket(frag: Int, host: String, port: Int, payload: String): ByteArray {
                val hb = host.toByteArray(Charsets.US_ASCII)
                return byteArrayOf(0, 0, frag.toByte(), 3, hb.size.toByte()) + hb +
                    byteArrayOf((port shr 8).toByte(), port.toByte()) + payload.toByteArray()
            }
            // fragmented packet: dropped and counted, relay stays alive
            val frag = udpPacket(1, "localhost", directUdp.localPort, "x")
            client.send(DatagramPacket(frag, frag.size, relay))
            assertTrue("frag drop not counted", waitUntil(3000) { proxy.udpDropped.get() >= 1 })
            // direct domain packet: DNS (localhost) resolves off the relay, reply comes back with its header
            val direct = udpPacket(0, "localhost", directUdp.localPort, "hi")
            client.send(DatagramPacket(direct, direct.size, relay))
            client.soTimeout = 5000
            val rbuf = ByteArray(2048); val rp = DatagramPacket(rbuf, rbuf.size); client.receive(rp)
            assertTrue(String(rbuf, 0, rp.length).endsWith("yo"))
            // unresolvable direct domain: dropped+counted, and the relay keeps forwarding tunnel packets meanwhile
            val bad = udpPacket(0, "rah-test.invalid", 53, "q")
            client.send(DatagramPacket(bad, bad.size, relay))
            val tun = udpPacket(0, "example.com", 443, "tun")
            client.send(DatagramPacket(tun, tun.size, relay))
            upUdp.soTimeout = 5000
            val ubuf = ByteArray(2048); val up = DatagramPacket(ubuf, ubuf.size); upUdp.receive(up)
            assertTrue("tunnel packet must reach the engine relay", String(ubuf, 0, up.length).endsWith("tun"))
            assertTrue("DNS failure drop not counted: " + proxy.udpDropped.get(),
                waitUntil(20000) { proxy.udpDropped.get() >= 2 })
        } finally { client.close(); ctrl.close(); proxy.close(); upstream.close(); upUdp.close(); directUdp.close() }
    }

    /** axis4: alive tracks the accept thread; after close() the watchdog must see the proxy dead. */
    @Test fun splitProxyAliveFollowsAcceptThread() {
        val upstream = ServerSocket(0, 50, InetAddress.getByName("127.0.0.1"))
        val proxy = SplitProxy(upstream.localPort, none, false).start()
        try {
            assertTrue(waitUntil(3000) { proxy.alive })
            val src = (java.io.File("src/main/java/com/rahvpn/app/Split.kt").takeIf { it.exists() }
                ?: java.io.File("app/src/main/java/com/rahvpn/app/Split.kt")).readText()
            assertTrue(src.contains("acceptThread?.isAlive == true"))
        } finally { proxy.close(); upstream.close() }
        assertFalse(proxy.alive)
    }
}
