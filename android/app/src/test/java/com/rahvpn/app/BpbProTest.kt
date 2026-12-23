package com.rahvpn.app

import org.junit.Assert.*
import org.junit.Test
import java.io.File
import java.net.ServerSocket
import java.util.Base64
import java.util.Random
import kotlin.concurrent.thread

/**
 * 0.12.2 (final): BPB connect hang fix (Trace.complete / bodyDone / viaSocks against a SOCKS server that never closes, like BPB v5.1.1),
 * BPB pick floor + E144/E145 text, and the three pro features (config choice + results, config builder + fragment, BPB panel settings API).
 * RAH_XRAY_CFGOUT=dir: builder / fragment engine configs are written so CI runs the real xray «run -test» on them.
 */
class BpbProTest {
    private fun out(name: String, cfg: String) { System.getenv("RAH_XRAY_CFGOUT")?.let { d -> File(d).mkdirs(); File(d, name).writeText(cfg) } }
    private val host = "rah-bpb-abcd1234.rahxyz.workers.dev"
    private val uuid = "0e7c0d4a-1f5b-4d6c-9a3b-2f1e0d9c8b7a"
    private val r1 = "vless://$uuid@$host:443?encryption=none&host=$host&type=ws&security=tls&path=%2Fvl%2FRHccvJHGgsCGX2TTAC%3Fed%3D2560&sni=RAH-BPb-ABCd1234.raHxYZ.wORkerS.dev&fp=chrome&alpn=http%2F1.1#%F0%9F%92%A6%201.%20VLESS%20-%20Domain%20:%20443"
    private val r2 = "trojan://tr%3Apass!word_123@www.speedtest.net:443?host=$host&type=ws&security=tls&path=%2Ftr%2FnYFL6m9OCz923VrcU%3Fed%3D2560&sni=rAH-bPb-ABcD1234.rahxyz.wOrKers.DEv&fp=chrome&alpn=http%2F1.1#%F0%9F%92%A6%202.%20Trojan%20-%20Clean%20IP%20:%20443"
    private val trace = "fl=1\nh=www.cloudflare.com\nip=1.2.3.4\nts=1\nvisit_scheme=http\nuag=RahVPN\ncolo=FRA\nsliver=none\nhttp=http/1.1\nloc=DE\ntls=off\nsni=off\nwarp=off\ngateway=off\nrbi=off\nkex=none\n"
    private fun src(n: String) = listOf(File("src/main/java/com/rahvpn/app/$n"), File("app/src/main/java/com/rahvpn/app/$n"), File("android/app/src/main/java/com/rahvpn/app/$n")).first { it.exists() }.readText()

    // ───────────── connect hang fix ─────────────

    @Test fun traceComplete() {
        fun c(s: String) = Trace.complete(s.toByteArray(Charsets.ISO_8859_1))
        val hdr = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: ${trace.length}\r\n\r\n"
        assertTrue("Content-Length reached", c(hdr + trace))
        assertFalse("one byte short", c(hdr + trace.dropLast(1)))
        assertFalse("headers not finished", c("HTTP/1.1 200 OK\r\nContent-Length: 3"))
        assertTrue("case-insensitive header", c("HTTP/1.1 200 OK\r\ncontent-length: 3\r\n\r\nabc"))
        assertTrue("zero body", c("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\n\r\n"))
        assertTrue("chunked: last chunk", c("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nhello\r\n0\r\n\r\n"))
        assertTrue("chunked: empty", c("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n"))
        assertFalse("chunked: not yet", c("HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n5\r\nhello\r\n"))
        assertFalse("no length, not chunked = until close", c("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n$trace"))
        assertFalse("bad length ignored", c("HTTP/1.1 200 OK\r\nContent-Length: x\r\n\r\nabc"))
        assertTrue(Trace.bodyDone("HTTP/1.1 200 OK\r\n\r\n$trace"))
        assertFalse("warp= line not ended", Trace.bodyDone("x\nip=1\nwarp=of"))
        assertFalse("no warp line", Trace.bodyDone("x\nip=1\nloc=DE\n"))
        assertFalse("no ip", Trace.bodyDone("x\nloc=DE\nwarp=off\n"))
    }

    /** Fake SOCKS5 that answers the trace and NEVER closes (BPB v5.1.1 worker): viaSocks must return at once, not after the read timeout. */
    private fun neverClosingSocks(response: String, hold: Long = 20_000): Int {
        val ss = ServerSocket(0, 5, java.net.InetAddress.getByName("127.0.0.1"))
        thread(isDaemon = true) {
            ss.use { srv -> val s = srv.accept()
                val i = java.io.DataInputStream(s.getInputStream()); val o = s.getOutputStream(); val b = ByteArray(512)
                i.readFully(b, 0, 3); o.write(byteArrayOf(5, 0))
                i.readFully(b, 0, 5); i.readFully(b, 0, (b[4].toInt() and 0xff) + 2)
                o.write(byteArrayOf(5, 0, 0, 1, 0, 0, 0, 0, 0, 0))
                val req = StringBuilder(); while (!req.endsWith("\r\n\r\n")) req.append(i.read().toChar())
                o.write(response.toByteArray(Charsets.ISO_8859_1)); o.flush()
                Thread.sleep(hold); s.close() }
        }
        return ss.localPort
    }

    @Test fun viaSocksStopsAtCompleteResponse() {
        val port = neverClosingSocks("HTTP/1.1 200 OK\r\nContent-Length: ${trace.length}\r\nConnection: close\r\n\r\n$trace")
        val t0 = System.currentTimeMillis()
        val t = Trace.viaSocks(port, 7000)
        val ms = System.currentTimeMillis() - t0
        assertNotNull(t); assertEquals("DE", t!!.loc); assertEquals("1.2.3.4", t.ip)
        assertTrue("returned in $ms ms (old code: 7 s timeout → null)", ms < 3000)
    }

    @Test fun viaSocksTimeoutWithFullTraceCounts() {
        val port = neverClosingSocks("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n$trace")
        val t = Trace.viaSocks(port, 1200)
        assertNotNull("no Content-Length: the timeout after a full trace (warp= line) still counts", t); assertEquals("DE", t!!.loc)
        val half = neverClosingSocks("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\nfl=1\nip=1.2.3.4\nloc=DE\n")
        assertNull("partial trace = null", Trace.viaSocks(half, 1200))
    }

    @Test fun scanFloorAndWhy() {
        assertEquals(15, BpbPanel.MIN_SCAN_SEC)
        assertEquals(15, BpbPanel.scanFloor(10)); assertEquals(15, BpbPanel.scanFloor(1)); assertEquals(30, BpbPanel.scanFloor(30)); assertEquals(15, BpbPanel.scanFloor(15))
        assertEquals("0 = unlimited stays", 0, BpbPanel.scanFloor(0)); assertEquals(-10, BpbPanel.scanFloor(-10))
        assertEquals("کانفیگ BPB معتبری ذخیره نشده", BpbPanel.scanWhy("E144|"))
        assertEquals("custom E144 detail kept", "هنوز کانفیگی اضافه نشده", BpbPanel.scanWhy("E144|هنوز کانفیگی اضافه نشده"))
        assertEquals("هیچ کانفیگ BPB از داخل Xray درخواست واقعی را در مهلت جواب نداد", BpbPanel.scanWhy("E132|هیچ کانفیگ رایگانی از داخل Xray درخواست واقعی را جواب نداد"))
        assertEquals("هیچ کانفیگ BPB از داخل Xray درخواست واقعی را در مهلت جواب نداد", BpbPanel.scanWhy(null))
        assertEquals("هیچ کدام از 3 کانفیگ از اینترنت شما جواب نداد", BpbPanel.scanWhy("E145|هیچ کدام از 3 کانفیگ از اینترنت شما جواب نداد"))
        for (w in listOf("E144|", "E145|", "E132|کانفیگ رایگان", null, "E131|هیچ سرور کانفیگ رایگانی")) assertFalse("never Free wording: $w", BpbPanel.scanWhy(w).contains("رایگان"))
        val e = src("Engines.kt")
        assertTrue("floor applied to BPB only", e.contains("if (bpb) FreeConfig.budgetFor(BpbPanel.scanFloor(raceScanSec), BpbPanel.scanFloor(raceConnectWait), raceFull) else FreeConfig.budgetFor(raceScanSec, raceConnectWait, raceFull)"))
        assertTrue("BPB pick failure uses scanWhy + count", e.contains("BpbPanel.scanWhy(o.why) + if (c == Err.BpbNoConfigs) \"\" else \" (\${own!!.links.size} کانفیگ)\""))
        assertTrue("trace read stops at a complete response", e.contains("if (complete(out.toByteArray())) break") && e.contains("return if (bodyDone(got)) parse(got) else null"))
    }

    /** Fake SOCKS5 that answers the first HTTP request line with [status] (closes after [hold] ms). */
    private fun socksAnswer(status: String, delay: Long = 0, hold: Long = 3000): Int {
        val ss = ServerSocket(0, 5, java.net.InetAddress.getByName("127.0.0.1"))
        thread(isDaemon = true) {
            ss.use { srv -> val s = srv.accept()
                val i = java.io.DataInputStream(s.getInputStream()); val o = s.getOutputStream(); val b = ByteArray(512)
                i.readFully(b, 0, 3); o.write(byteArrayOf(5, 0)); i.readFully(b, 0, 5); i.readFully(b, 0, (b[4].toInt() and 0xff) + 2)
                o.write(byteArrayOf(5, 0, 0, 1, 0, 0, 0, 0, 0, 0))
                val req = StringBuilder(); while (!req.endsWith("\r\n\r\n")) req.append(i.read().toChar())
                assertTrue(req.startsWith("GET /generate_204 HTTP/1.1\r\nHost: www.gstatic.com\r\n"))
                Thread.sleep(delay); o.write("HTTP/1.1 $status\r\nContent-Length: 0\r\n\r\n".toByteArray()); o.flush(); Thread.sleep(hold); s.close() }
        }
        return ss.localPort
    }

    @Test fun gen204AndBpbCheck() {
        assertTrue(FreeProbe.gen204(socksAnswer("204 No Content"), 3000) >= 0)
        assertEquals("200 is not 204 (captive page / block page)", -1, FreeProbe.gen204(socksAnswer("200 OK"), 3000))
        assertEquals("nothing listening", -1, FreeProbe.gen204(ServerSocket(0).use { it.localPort }, 1000))
        fun tr(ms: Int, loc: String?, wait: Long) = { _: Int, _: Int -> Thread.sleep(wait); ms to loc }
        fun g(ms: Int, wait: Long) = { _: Int, _: Int -> Thread.sleep(wait); ms }
        assertEquals("trace answers → its exit", 50 to "DE", FreeProbe.bpb(tr(50, "DE", 50), g(10, 10), 1, 3000, "CF"))
        var t0 = System.currentTimeMillis()
        assertEquals("only 204 → worker exit «CF» after the grace", 10 to "CF", FreeProbe.bpb(tr(-1, null, 2900), g(10, 10), 1, 3000, "CF", 300))
        assertTrue("grace honoured (≈300 ms, not the trace's 2.9 s)", System.currentTimeMillis() - t0 < 1500)
        assertEquals("a trace within the grace still wins", 400 to "NL", FreeProbe.bpb(tr(400, "NL", 400), g(10, 10), 1, 3000, "CF", 1000))
        assertEquals("trace fails fast, 204 fine → CF", 30 to "CF", FreeProbe.bpb(tr(-1, null, 0), g(30, 30), 1, 3000, "CF"))
        assertEquals("both fail", -1, FreeProbe.bpb(tr(-1, null, 10), g(-1, 10), 1, 3000, "CF").first)
        t0 = System.currentTimeMillis()
        assertEquals("trace first even when 204 is slower", 20 to "FR", FreeProbe.bpb(tr(20, "FR", 20), g(5, 2000), 1, 3000, "CF"))
        assertTrue(System.currentTimeMillis() - t0 < 1500)
        assertTrue("«CF» passes the exit rule (any non-Iranian)", FreeConfig.exitOk("", BpbPanel.WORKER_LOC))
        assertEquals("CF", BpbPanel.WORKER_LOC); assertEquals(6, BpbPanel.PROBE_TRIES); assertEquals(3, BpbPanel.CHOSEN_MISSES); assertEquals(25, BpbPanel.CHOSEN_WAIT_SEC)
        assertEquals("⚠ کانفیگ BPB وصل است ولی سایت‌های پشت کلادفلر از راه Proxy IP پنل جواب ندادند؛ در «پنل‌ها» → «تنظیمات پنل BPB» → Proxy IP دیگری بگذارید", BpbPanel.PROXY_IP_SLOW)
        val e = src("Engines.kt")
        assertTrue("stage 2 of BPB = trace or 204", e.contains("if (bpb) FreeProbe.bpb(FreeProbe::trace, FreeProbe::gen204, port, timeoutMs, BpbPanel.WORKER_LOC) else FreeProbe.trace(port, timeoutMs)") &&
            e.contains("FreeIo(dir, xray.path, workDir, logs, bpb)"))
        assertTrue("engine check of BPB = trace or 204", e.contains("val t = (if (bpb) bpbCheck(port) else Trace.viaSocks(port, 7000))"))
        assertTrue("CF exit → proxy-IP warning", e.contains("if (bpb && t.loc == BpbPanel.WORKER_LOC) raceLog?.invoke(BpbPanel.PROXY_IP_SLOW)"))
        assertTrue("chosen config: E145 after 3 misses and ≥ 25 s", e.contains("if (chosen != null && ++misses >= BpbPanel.CHOSEN_MISSES && System.currentTimeMillis() - e0 >= BpbPanel.CHOSEN_WAIT_SEC * 1000L)"))
        assertTrue("6 stage-2 tries for BPB", e.contains("Err.BpbNoneWorked, Err.BpbNoneWorked, BpbPanel.PROBE_TRIES) else null"))
    }

    @Test fun stage2TriesPerConfig() {
        fun run(tries: Int): FreeConfigScan.Outcome {
            var n = 0
            val io = OwnIo(tmp(), probeOf = { _ -> if (++n <= 4) -1 to null else 100 to "DE" })
            return FreeConfigScan.pick(io, "", FreeConfig.budgetFor(15, 0, false), FreeConfigScan.Own(BpbConfigs.links(ss("one.example")), BpbPanel.MODE_TITLE, Err.BpbNoConfigs, Err.BpbNoneWorked, Err.BpbNoneWorked, tries)) { false }
        }
        assertTrue("4 quick failures then an answer: passes with 6 tries", run(6).ranked.isNotEmpty())
        assertTrue("…but not with Free's 3", run(3).ranked.isEmpty())
    }

    // ───────────── 1. choice / results / rename / delete ─────────────

    @Test fun serverKey() {
        val k1 = BpbChoice.serverKey(r1)
        assertFalse(k1.contains("path=")); assertFalse(k1.contains("#")); assertTrue(k1.contains("sni=rah-bpb-abcd1234.rahxyz.workers.dev"))
        assertEquals("new path + new sni case + new name = same server", k1, BpbChoice.serverKey(r1.replace("RHccvJHGgsCGX2TTAC", "zzz").replace("RAH-BPb", "rah-bpB").replace("#", "#n")))
        assertNotEquals("other port = other server", k1, BpbChoice.serverKey(r1.replace(":443?", ":8443?")))
        assertNotEquals("other fp = other server", k1, BpbChoice.serverKey(r1.replace("fp=chrome", "fp=firefox")))
        assertEquals("query order does not matter", BpbChoice.serverKey("vless://a@b:1?x=1&y=2#n"), BpbChoice.serverKey("vless://a@b:1?y=2&x=1"))
        assertEquals("no query", "ss://abc@h:1", BpbChoice.serverKey("ss://abc@h:1#name"))
    }

    @Test fun chosenResultsRenameDelete() {
        val stored = "$r1\n$r2"
        val k2 = BpbChoice.serverKey(r2)
        assertNull("empty = Auto", BpbChoice.chosen(stored, "")); assertNull(BpbChoice.chosen(stored, null))
        assertEquals(r2, BpbChoice.chosen(stored, k2)!!.raw)
        assertNull("a key no longer in the list counts as Auto", BpbChoice.chosen(r1, k2))
        assertEquals("survives a re-fetch (new path)", "trojan", BpbChoice.chosen(BpbConfigs.merge(stored, r2.replace("nYFL6m9OCz923VrcU", "NEW")).stored, k2)!!.proto)
        // results
        var res = BpbChoice.record("", listOf(BpbChoice.Res(k2, true, 812, 1_700_000_000, "DE")))
        res = BpbChoice.record(res, listOf(BpbChoice.Res(BpbChoice.serverKey(r1), false, -1, 1_700_000_100, "دست‌دهی\tTCP\nجواب نداد")))
        val m = BpbChoice.results(res)
        assertEquals(2, m.size); assertTrue(m[k2]!!.ok); assertEquals(812, m[k2]!!.ms); assertEquals("DE", m[k2]!!.detail)
        assertEquals("tabs/newlines cleaned", "دست‌دهی TCP جواب نداد", m[BpbChoice.serverKey(r1)]!!.detail)
        assertEquals("one line per key, newest replaces", 2, BpbChoice.record(res, listOf(BpbChoice.Res(k2, false, -1, 1, "x"))).lines().size)
        assertFalse(BpbChoice.results(BpbChoice.record(res, listOf(BpbChoice.Res(k2, false, -1, 1, "x"))))[k2]!!.ok)
        assertEquals("garbage lines ignored", 0, BpbChoice.results("a\tb\nk\tmaybe\t1\t2\tx\nk\tok\tx\t2\td").size)
        assertEquals("capped", BpbChoice.RESULTS_CAP, BpbChoice.record("", (1..400).map { BpbChoice.Res("k$it", true, it, 1, "DE") }).lines().size)
        // row text
        val l2 = BpbConfigs.links(r2)[0]
        val hh = { _: Long -> "13:45" }
        assertEquals("💦 2. Trojan - Clean IP : 443 • trojan www.speedtest.net:443 • ✓ DE 812 ms (13:45)", BpbChoice.row(l2, m[k2], hh))
        assertEquals("✗ x", BpbChoice.last(BpbChoice.Res(k2, false, -1, 1, "x"), hh)); assertEquals("آزمون نشده", BpbChoice.last(null, hh))
        // rename / delete
        val rn = BpbChoice.rename(stored, k2, "من / تست")
        assertEquals("من / تست", BpbChoice.nameOf(BpbConfigs.links(rn)[1])); assertEquals(k2, BpbChoice.serverKey(rn.lines()[1])); assertEquals(r1, rn.lines()[0])
        assertTrue(rn.lines()[1].endsWith("#%D9%85%D9%86%20%2F%20%D8%AA%D8%B3%D8%AA"))
        val del = BpbChoice.delete(stored, k2)
        assertEquals(listOf(r1), del.lines()); assertEquals("unknown key keeps all", stored, BpbChoice.delete(stored, "nope"))
        assertEquals("E145 text", "کانفیگ انتخاب‌شده جواب نداد", BpbChoice.CHOSEN_FAILED)
        assertEquals("خودکار (بهترین کانفیگ)", BpbChoice.AUTO); assertEquals("bpb.chosen", BpbChoice.CHOSEN_KEY); assertEquals("bpb.results", BpbChoice.RESULTS_KEY)
    }

    private class OwnIo(override val dir: File, val reach: (String) -> Int = { 20 }, val list: String? = null, val probeOf: (String) -> Pair<Int, String?>) : FreeConfigScan.Io {
        var order: List<String> = emptyList()
        override fun get(url: String, timeoutMs: Int, stop: () -> Boolean): String? = list
        override fun handshake(host: String, port: Int, sni: String?, timeoutMs: Int, stop: () -> Boolean) = reach(host)
        override fun startXray(cfg: File, log: String): AutoCloseable {
            order = Regex("\"address\":\"([^\"]+)\"").findAll(cfg.readText()).map { it.groupValues[1] }.toList(); return AutoCloseable { } }
        override fun probe(port: Int, timeoutMs: Int, stop: () -> Boolean) = probeOf(order[port - FreeConfig.SCAN_BASE_PORT])
        override fun download(port: Int, ms: Int, stop: () -> Boolean) = 256_000L to 500
    }
    private fun tmp() = createTempFile("bpbpro", "").let { it.delete(); it.mkdirs(); it }
    private fun own(links: List<FreeConfig.Link>) = FreeConfigScan.Own(links, BpbPanel.MODE_TITLE, Err.BpbNoConfigs, Err.BpbNoneWorked, Err.BpbNoneWorked)
    private fun ss(h: String) = "ss://" + Base64.getEncoder().encodeToString("aes-128-gcm:p$h".toByteArray()) + "@$h:8388#$h"

    @Test fun pickRecordsEveryTriedConfig() {
        val links = BpbConfigs.links(listOf("ok.example", "ir.example", "dead.example", "far.example").joinToString("\n") { ss(it) })
        val io = OwnIo(tmp(), reach = { if (it == "far.example") -1 else 20 }, probeOf = { h -> when (h) { "ok.example" -> 300 to "NL"; "ir.example" -> 200 to "IR"; else -> -1 to null } })
        val o = FreeConfigScan.pick(io, "", FreeConfig.budgetFor(8, 0, false), own(links)) { false }
        val t = o.tried.associateBy { it.link.host }
        assertEquals(4, t.size)
        assertTrue(t["ok.example"]!!.ok); assertEquals(300, t["ok.example"]!!.ms); assertEquals("NL", t["ok.example"]!!.detail)
        assertFalse(t["ir.example"]!!.ok); assertEquals("خروجی IR", t["ir.example"]!!.detail)
        assertFalse(t["dead.example"]!!.ok); assertTrue(t["dead.example"]!!.detail.contains("Xray"))
        assertFalse(t["far.example"]!!.ok); assertTrue(t["far.example"]!!.detail.contains("TCP/TLS"))
        val fio = OwnIo(tmp(), reach = { if (it == "far.example") -1 else 20 }, list = links.joinToString("\n") { it.raw },
            probeOf = { h -> when (h) { "ok.example" -> 300 to "NL"; "ir.example" -> 200 to "IR"; else -> -1 to null } })
        val free = FreeConfigScan.pick(fio, "", FreeConfig.budgetFor(8, 0, false), null) { false }
        assertTrue("the Free pick really ran stage 2", free.ranked.isNotEmpty() && free.tested > 0)
        assertTrue("«کانفیگ رایگان» records nothing", free.tried.isEmpty())
    }

    @Test fun engineWiring() {
        val e = src("Engines.kt")
        assertTrue("chosen = no pick, only that link", e.contains("val chosen = if (bpb) BpbChoice.chosen(bpbLinks, bpbChosen) else null") &&
            e.contains("val o = if (chosen != null) FreeConfigScan.Outcome().apply { ranked = listOf(chosen);") && e.contains("else FreeConfigScan.pick(FreeIo(dir, xray.path, workDir, logs, bpb), cc, budget, own) { cancelled }"))
        assertTrue("no silent fallback: E145 «کانفیگ انتخاب‌شده جواب نداد»", e.contains("why = if (chosen != null) Err.note(Err.BpbNoneWorked, BpbChoice.CHOSEN_FAILED)"))
        assertTrue("results recorded from every BPB pick", e.contains("if (bpb && o.tried.isNotEmpty()) BpbTester.record(ctx, o.tried)"))
        assertTrue("race reads bpb.chosen only for BPB", e.contains("bpbChosen = if (mode == Mode.Bpb) App.prefs(ctx).getString(BpbChoice.CHOSEN_KEY, \"\")"))
        assertTrue("single test = staged pick with given=[link] and the 15 s floor",
            e.contains("FreeConfig.budgetFor(BpbPanel.scanFloor(BpbPanel.MIN_SCAN_SEC), BpbPanel.scanFloor(BpbPanel.MIN_SCAN_SEC), false)") && e.contains("FreeConfigScan.Own(listOf(link), BpbPanel.MODE_TITLE"))
        val m = src("MainActivity.kt")
        for (t in listOf("انتخاب کانفیگ", "اتصال با این کانفیگ", "\"آزمون\"", "تغییر نام", "\"حذف\"", "ساخت کانفیگ", "پروتکل", "نشانی (IP تمیز یا دامنه)", "\"TLS\"", "\"SNI\"", "\"Host\"",
                "مسیر ws", "Early data", "اثر انگشت", "\"ALPN\"", "\"فرگمنت\"", "نام کانفیگ", "ذخیره در کانفیگ‌های BPB", "کپی لینک", "تنظیمات پنل BPB", "ورود به پنل", "دریافت تنظیمات",
                "ذخیرهٔ تنظیمات", "بازگردانی تنظیمات پیش‌فرض", "تغییر رمز پنل", "تازه‌سازی حساب‌های Warp", "باز کردن پنل در مرورگر", "تنظیمات ذخیره شد؛ کانفیگ‌ها دوباره دریافت شدند (\${m.total})"))
            assertTrue("UI string $t", m.contains(t))
        assertTrue("buttons wired", m.contains("pill(\"ساخت کانفیگ\") { openBuilder() }") && m.contains("pill(\"دریافت از پنل\") { fetchConfigs() }") &&
            m.contains("pill(\"ورود به پنل\", true) { loadSettings() }") && m.contains("pill(\"تنظیمات پنل BPB\", true) { openSettings() }") && m.contains("pill(\"تغییر رمز پنل\") { changePassword() }") &&
            m.contains("panelPost(\"update-warp\"") && m.contains("panelPost(\"reset-settings\"") && m.contains("\"test\" -> testConfig(l)") && m.contains("BpbTester.test(this, l)"))
        assertTrue("choice saved as ServerKey", m.contains("putString(BpbChoice.CHOSEN_KEY, key)") && m.contains("\"use\" -> choose(k)"))
        assertTrue("delete clears the chosen key", m.contains("if (p.getString(BpbChoice.CHOSEN_KEY, \"\") == k) e.putString(BpbChoice.CHOSEN_KEY, \"\")"))
        assertTrue("settings saved via the panel API + re-fetch", m.contains("BpbPanelApi.save(NetHttp(proxyPort()), s.base, it, next)") && m.contains("refetchAfterPanelChange(\"تنظیمات ذخیره شد\")"))
    }

    // ───────────── 2. builder + fragment ─────────────

    private val spec = BpbBuilder.Spec("vless", uuid, "104.16.1.2", 443, true, host, host, "/vl/AbCdEfGhIjKlMnOp", 2560, "chrome", "http/1.1", name = "my cfg")

    @Test fun builderLinks() {
        val v = BpbBuilder.build(spec)
        assertNull(v.why)
        assertEquals("vless://$uuid@104.16.1.2:443?encryption=none&type=ws&host=$host&path=%2Fvl%2FAbCdEfGhIjKlMnOp%3Fed%3D2560&security=tls&sni=$host&fp=chrome&alpn=http%2F1.1#my%20cfg", v.link)
        val l = FreeConfig.parse(v.link)!!
        assertTrue(l.outbound.contains("\"path\":\"/vl/AbCdEfGhIjKlMnOp?ed=2560\"") && l.outbound.contains("\"serverName\":\"$host\"") && l.outbound.contains("\"fingerprint\":\"chrome\"") && l.outbound.contains("\"alpn\":[\"http/1.1\"]"))
        val t = BpbBuilder.build(BpbBuilder.Spec("trojan", "tr:pass!word_123", "www.speedtest.net", 8443, true, host, host, "/tr/x", 0, "none", "none", true, name = ""))
        assertEquals("trojan://tr%3Apass%21word_123@www.speedtest.net:8443?type=ws&host=$host&path=%2Ftr%2Fx&security=tls&sni=$host&allowInsecure=1#RahVPN%20trojan%20www.speedtest.net%3A8443", t.link)
        assertTrue(FreeConfig.parse(t.link)!!.outbound.contains("\"password\":\"tr:pass!word_123\""))
        val plain = BpbBuilder.build(BpbBuilder.Spec("vless", uuid, "1.2.3.4", 80, false, "", host, "/vl/a", 2560, "chrome", "h2,http/1.1"))
        assertTrue(plain.link!!.contains("security=none") && !plain.link!!.contains("sni=") && !plain.link!!.contains("alpn="))
        assertNull(FreeConfig.parse(plain.link)!!.tlsSni)
        assertTrue("h2 alpn", BpbBuilder.build(BpbBuilder.Spec("vless", uuid, "1.2.3.4", 443, true, host, host, "/vl/a", 0, "chrome", "h2,http/1.1")).link!!.contains("alpn=h2%2Chttp%2F1.1"))
        val v6 = BpbBuilder.build(BpbBuilder.Spec("vless", uuid, "2606:4700::1", 443, true, host, host, "/vl/a"))
        assertTrue(v6.link!!.contains("@[2606:4700::1]:443?")); assertEquals("2606:4700::1", FreeConfig.parse(v6.link)!!.host)
        assertTrue("ed already in path", BpbBuilder.build(BpbBuilder.Spec("vless", uuid, "1.2.3.4", 443, true, host, host, "/vl/a?ed=1024")).link!!.contains("path=%2Fvl%2Fa%3Fed%3D1024&"))
        assertTrue(BpbBuilder.tlsFor(443) && BpbBuilder.tlsFor(2096) && BpbBuilder.tlsFor(12345)); assertFalse(BpbBuilder.tlsFor(80) || BpbBuilder.tlsFor(2095))
        val p = BpbBuilder.randomPath("vless", Random(1)); assertTrue(p.startsWith("/vl/") && p.length == 20); assertTrue(BpbBuilder.randomPath("trojan", Random(1)).startsWith("/tr/"))
    }

    @Test fun builderRejects() {
        fun bad(s: BpbBuilder.Spec, frag: String) { val o = BpbBuilder.build(s); assertNull(o.link); assertTrue("${o.why} ~ $frag", o.why!!.contains(frag)) }
        fun sp(proto: String = "vless", cred: String = uuid, addr: String = "1.2.3.4", port: Int = 443, tls: Boolean = true, sni: String = host, h: String = host, path: String = "/vl/a",
               ed: Int = 2560, fp: String = "chrome", alpn: String = "http/1.1", frag: Boolean = false, fp2: String = "tlshello", fl: String = "100-200", fi: String = "1-1") =
            BpbBuilder.Spec(proto, cred, addr, port, tls, sni, h, path, ed, fp, alpn, false, frag, fp2, fl, fi)
        bad(sp(proto = "vmess"), "پروتکل"); bad(sp(cred = ""), "UUID"); bad(sp(proto = "trojan", cred = ""), "Trojan"); bad(sp(cred = "not-a-uuid"), "UUID نادرست")
        bad(sp(addr = ""), "نشانی"); bad(sp(addr = "a b"), "نشانی"); bad(sp(addr = "-x.com"), "نشانی")
        bad(sp(port = 0), "پورت"); bad(sp(port = 65536), "پورت"); bad(sp(h = ""), "Host"); bad(sp(sni = "bad sni"), "SNI")
        bad(sp(path = "vl/a"), "مسیر"); bad(sp(path = "/vl /a"), "مسیر"); bad(sp(ed = -1), "Early"); bad(sp(ed = 70000), "Early")
        bad(sp(fp = "opera"), "اثر انگشت"); bad(sp(alpn = "h3"), "ALPN")
        bad(sp(frag = true, fp2 = "2-2"), "فرگمنت"); bad(sp(frag = true, fl = "200-100"), "فرگمنت"); bad(sp(frag = true, fi = "x"), "فرگمنت")
        assertNotNull("plain port: SNI not needed", BpbBuilder.build(sp(port = 80, tls = false, sni = "")).link)
        assertTrue("empty SNI → Host (Windows)", BpbBuilder.build(sp(sni = "")).link!!.contains("&sni=$host&"))
        assertEquals("E151", Err.BpbBuildFailed); assertEquals("ساخت کانفیگ ناموفق (مقدار نادرست)", Err.title("E151"))
    }

    @Test fun credSources() {
        val panel = BpbPanel.Panel("n", "a", "me@x.org", host, "p", "P", "kv", "c", "11111111-1111-4111-8111-111111111111", "panelTr")
        assertEquals("settings first", uuid, BpbBuilder.credFor("vless", mapOf("vlUUID" to uuid), panel, r1))
        assertEquals("then panel", "panelTr", BpbBuilder.credFor("trojan", emptyMap(), panel, r2))
        val old = BpbPanel.Panel("n", "a", "me@x.org", host, "p", "P", "kv", "c")
        assertEquals("then a saved link", "tr:pass!word_123", BpbBuilder.credFor("trojan", null, old, "$r1\n$r2"))
        assertEquals(uuid, BpbBuilder.credFor("vless", null, null, "$r2\n$r1"))
        assertEquals("none", "", BpbBuilder.credFor("trojan", null, null, r1))
        // panel keeps uuid / trpass (new keys)
        val m = panel.toMap(); assertEquals("panelTr", m["trpass"]); assertEquals("11111111-1111-4111-8111-111111111111", m["uuid"])
        val back = BpbPanel.Panel.from { k -> m[k.removePrefix(BpbPanel.PANEL_PREFIX)] }!!
        assertEquals("panelTr", back.trPass); assertEquals("old panels without the keys still load", "", BpbPanel.Panel.from { k -> old.toMap().filterKeys { it != "uuid" && it != "trpass" }[k.removePrefix(BpbPanel.PANEL_PREFIX)] }!!.uuid)
    }

    @Test fun fragmentOnlyInBpbList() {
        val link = BpbBuilder.build(BpbBuilder.Spec("vless", uuid, "104.16.1.2", 443, true, host, host, "/vl/a", 2560, "chrome", "http/1.1", false, true, "1-3", "10-20", "2-5", "frag")).link!!
        assertTrue("Windows query form: fragment=p%2Cl%2Ci", link.contains("&fragment=1-3%2C10-20%2C2-5#"))
        assertEquals(Triple("1-3", "10-20", "2-5"), FreeConfig.fragOf(link))
        val freeL = FreeConfig.parse(link)!!
        assertNull("«کانفیگ رایگان»: fragment= ignored", freeL.frag); assertFalse(freeL.outbound.contains("dialerProxy"))
        val l = BpbConfigs.links(link)[0]
        assertNotNull(l.frag)
        val ob = FreeConfig.outboundOf(l, "f-0")
        assertTrue(ob.contains("\"sockopt\":{\"dialerProxy\":\"frag-f-0\"}") && ob.contains("{\"protocol\":\"freedom\",\"settings\":{\"fragment\":{\"packets\":\"1-3\",\"length\":\"10-20\",\"interval\":\"2-5\"}},\"tag\":\"frag-f-0\"}"))
        assertFalse("frag tag never starts with the balancer selector «f-» (traffic would go direct)", FreeConfig.fragTag("f-0").startsWith("f-"))
        val eng = FreeConfig.engineConfig(BpbConfigs.links("$link\n$r1"), BpbPanel.ENGINE_PORT, 0, true)
        assertTrue(eng.contains("\"tag\":\"f-0\"") && eng.contains("\"tag\":\"frag-f-0\"") && eng.contains("\"tag\":\"f-1\"") && !eng.contains("frag-f-1"))
        assertNotNull("engine config is JSON", MiniJson.parse(eng)); assertNotNull(MiniJson.parse(FreeConfig.scanConfig(BpbConfigs.links(link), FreeConfig.SCAN_BASE_PORT)))
        assertEquals("via() never mixes with dialerProxy", ob, FreeConfig.via(ob, 1080))
        for (badFrag in listOf("tlshello,100-200", "x,1-1,1-1", "tlshello,200-100,1-1", "tlshello,a,1-1")) assertNull(badFrag, FreeConfig.fragOf("vless://a@b:1?fragment=$badFrag"))
        out("bpb-builder-frag.json", eng)
        out("bpb-builder-scan.json", FreeConfig.scanConfig(BpbConfigs.links("$link\n" + BpbBuilder.build(spec).link), FreeConfig.SCAN_BASE_PORT))
        out("bpb-builder-plain.json", FreeConfig.engineConfig(BpbConfigs.links(BpbBuilder.build(BpbBuilder.Spec("trojan", "pw", "1.2.3.4", 80, false, "", host, "/tr/a")).link), BpbPanel.ENGINE_PORT, 0, true))
    }

    /** 0.12.2 (Windows field test 2e8a579: BPB engine up, TUN traffic 0/3 + no DNS → E203): BPB trojan has no UDP at all, vless only UDP/53 →
     *  the BPB engine answers every port-53 query itself (xray «dns» outbound → DoH 8.8.8.8 through the balancer), other UDP → blackhole. */
    @Test fun bpbEngineDnsThroughTunnel() {
        val links = BpbConfigs.links("$r1\n" + BpbBuilder.build(BpbBuilder.Spec("trojan", "pw", "1.2.3.4", 443, true, "", host, "/tr/a")).link)
        val m = MiniJson.parse(FreeConfig.engineConfig(links, BpbPanel.ENGINE_PORT, 0, true)) as Map<*, *>
        val dns = m["dns"] as Map<*, *>
        assertEquals(listOf("https://8.8.8.8/dns-query"), dns["servers"]); assertEquals("dns-q", dns["tag"]); assertEquals("UseIPv4", dns["queryStrategy"])
        assertFalse("never Cloudflare DNS (a Worker cannot reach Cloudflare IPs)", FreeConfig.BPB_DOH.contains("1.1.1.1") || FreeConfig.BPB_DOH.contains("cloudflare"))
        val obs = (m["outbounds"] as List<*>).map { it as Map<*, *> }
        assertEquals("dns", obs.first { it["tag"] == "dns-out" }["protocol"]); assertEquals("blackhole", obs.first { it["tag"] == "block" }["protocol"])
        assertTrue("dns/block outbounds never match the balancer selector «f-»", obs.filter { (it["tag"] as String).startsWith("f-") }.all { it["protocol"] == "vless" || it["protocol"] == "trojan" })
        val rules = ((m["routing"] as Map<*, *>)["rules"] as List<*>).map { it as Map<*, *> }
        assertEquals(4, rules.size)
        assertEquals(listOf("socks-in"), rules[0]["inboundTag"]); assertEquals("53", rules[0]["port"]); assertEquals("dns-out", rules[0]["outboundTag"]); assertNull("TCP and UDP DNS", rules[0]["network"])
        assertEquals(listOf("dns-q"), rules[1]["inboundTag"]); assertEquals("DoH goes through the tunnel", "free", rules[1]["balancerTag"])
        assertEquals("udp", rules[2]["network"]); assertEquals("block", rules[2]["outboundTag"])
        assertEquals("free", rules[3]["balancerTag"]); assertNull(rules[3]["network"])
        // «کانفیگ رایگان» (real xray servers with UDP) unchanged
        val free = FreeConfig.engineConfig(links, BpbPanel.ENGINE_PORT)
        assertTrue(free.contains("\"dns\":{\"servers\":[\"1.1.1.1\",\"8.8.8.8\"]}") && !free.contains("dns-out") && !free.contains("blackhole") && !free.contains("dns-q"))
        assertEquals(1, ((MiniJson.parse(free) as Map<*, *>)["routing"] as Map<*, *>)["rules"].let { (it as List<*>).size })
        assertTrue("Engines passes bpb to the engine config", src("Engines.kt").contains("FreeConfig.engineConfig(o.ranked, port, freeDialVia, bpb)"))
        out("bpb-engine-dns.json", FreeConfig.engineConfig(links, BpbPanel.ENGINE_PORT, 0, true))
    }

    /** 0.12.2 (Windows TunCheck BPB): TUN check accepts a non-Cloudflare 204 when the Cloudflare trace (Proxy IP path) does not answer. */
    @Test fun bpbTunVerify204() {
        var socksCalled = false
        assertEquals(BpbVerify.BY_NAME, BpbVerify.how({ true }, { socksCalled = true; true })); assertFalse("by name first (proves DNS in the tunnel)", socksCalled)
        assertEquals(BpbVerify.VIA_SOCKS, BpbVerify.how({ false }, { true }))
        assertNull(BpbVerify.how({ false }, { false }))
        assertEquals("http://www.gstatic.com/generate_204", BpbVerify.URL204)
        val eng = Trace("9.8.7.6", "DE", "FRA", "off")
        assertSame(eng, BpbVerify.trace(eng))
        assertEquals("CF", BpbVerify.trace(Trace("", "CF", "", "off")).loc); assertEquals("", BpbVerify.trace(null).ip); assertEquals(BpbPanel.WORKER_LOC, BpbVerify.trace(null).loc)
        val v = src("RahVpnService.kt")
        assertTrue("wired in verifyTunnel after the trace attempts", v.contains("if (t == null && w.bpb) {") && v.indexOf("if (t == null && w.bpb) {") > v.indexOf("t = Trace.viaSocks(if (viaProxy) px!!.port else w.port, 8000)"))
        assertTrue(v.contains("BpbVerify.how({ vpn != null && netTrace && vpn204(vpn) }, { (vpn != null || !netTrace) && hevRunning && w.engineAlive && FreeProbe.gen204(w.port, 8000) >= 0 })"))
        assertTrue(v.contains("c.responseCode == 204") && v.contains("vpn.openConnection(URL(BpbVerify.URL204))") && v.contains("return bt"))
    }

    // ───────────── 3. BPB panel settings API ─────────────

    private val settingsJson = """{"success":true,"status":200,"message":"","body":{"proxySettings":{"remoteDNS":"https://8.8.8.8/dns-query","remoteDnsHost":{"isDomain":false,"host":"8.8.8.8","ipv4":[],"ipv6":[]},
        "localDNS":"8.8.8.8","fakeDNS":false,"logLevel":"warning","protocols":"vless,trojan","vlUUID":"$uuid","trPass":"tr:pass","securePath":"oldPath","proxyIpMode":"proxyip","proxyIPs":[],
        "cleanIPs":["www.speedtest.net"],"ports":[443],"fingerprint":"chrome","bestPingInterval":30,"fragmentLengthMin":100,"customSubs":[],
        "xrayUdpNoises":[{"type":"rand","packet":"50-100","delay":"1-5","count":5}],"upstreamParams":{"upstreamServer":"","upstreamPort":0},"chainProxyParams":{},
        "panelVersion":"5.1.1","futureKey":{"a":[1,2]},"bypassIran":false},"isPassSet":true}}"""

    private class FakeWeb(val routes: MutableMap<String, (String?, String?) -> BpbPanelApi.Resp>) : BpbPanelApi.Web {
        val calls = ArrayList<Triple<String, String?, String?>>()
        override fun call(method: String, url: String, cookie: String?, json: String?): BpbPanelApi.Resp {
            val k = "$method ${url.substringAfter("/oldPath")}"; calls.add(Triple(k, cookie, json))
            return routes[k]?.invoke(cookie, json) ?: BpbPanelApi.Resp(404, "{\"success\":false,\"message\":\"Not Found\"}")
        }
    }
    private val base = "https://$host/oldPath"
    private fun web(): FakeWeb {
        var jwt = "J1"
        return FakeWeb(mutableMapOf(
            "POST /login/authenticate" to { _, j -> val m = MiniJson.parse(j) as Map<*, *>
                if (m["username"] == "me@example.org" && m["password"] == "Pw1panelX") BpbPanelApi.Resp(200, "{\"success\":true,\"message\":\"Successfully generated Auth token\"}", listOf("jwtToken=$jwt; HttpOnly; Secure; Path=/; SameSite=Strict"))
                else BpbPanelApi.Resp(401, "{\"success\":false,\"status\":401,\"message\":\"Wrong Credentials.\"}") },
            "GET /panel/settings" to { c, _ -> if (c == "jwtToken=$jwt") BpbPanelApi.Resp(200, settingsJson) else BpbPanelApi.Resp(401, "{\"success\":false,\"message\":\"Unauthorized or expired session.\"}") },
            "PUT /panel/update-settings" to { c, j -> if (c != "jwtToken=$jwt") BpbPanelApi.Resp(401, "{}") else if ((MiniJson.parse(j) as Map<*, *>)["ports"] == listOf(70000.0))
                BpbPanelApi.Resp(400, "{\"success\":false,\"status\":400,\"message\":\"Validation Error\",\"body\":[{\"field\":\"ports\",\"message\":[\"Invalid port\",\"At least one TLS port\"]}]}") else BpbPanelApi.Resp(200, "{\"success\":true}") },
            "POST /panel/reset-settings" to { c, _ -> if (c == "jwtToken=$jwt") BpbPanelApi.Resp(200, "{\"success\":true}") else BpbPanelApi.Resp(401, "{}") },
            "POST /panel/update-warp" to { c, _ -> if (c == "jwtToken=$jwt") BpbPanelApi.Resp(200, "{\"success\":true}") else BpbPanelApi.Resp(401, "{}") },
            "POST /panel/reset-password" to { c, j -> if (c != "jwtToken=$jwt") BpbPanelApi.Resp(401, "{}") else { jwt = "J2"; assertEquals("me@example.org", (MiniJson.parse(j) as Map<*, *>)["username"])
                BpbPanelApi.Resp(200, "{\"success\":true}", listOf("jwtToken=; Path=/; Expires=Thu, 01 Jan 1970 00:00:00 GMT")) } }))
    }

    @Test fun panelApiLoginReadSave() {
        val w = web()
        assertEquals("https://$host/oldPath", BpbPanelApi.base(BpbPanel.Panel("n", "a", "e", host, "oldPath", "p", "k", "c")))
        val bad = BpbPanelApi.login(w, base, "me@example.org", "nope")
        assertEquals("E149", bad.code); assertTrue(bad.detail!!.contains("رمز پنل")); assertEquals("ورود به پنل BPB ناموفق", Err.title("E149"))
        val ok = BpbPanelApi.login(w, base, "  ME@Example.org ", "Pw1panelX")
        assertEquals("J1", ok.value); assertEquals("email lower-cased + trimmed (BPB compares lower-case)", "{\"username\":\"me@example.org\",\"password\":\"Pw1panelX\"}", w.calls.last().third)
        assertEquals("E149", BpbPanelApi.login(FakeWeb(mutableMapOf("POST /login/authenticate" to { _, _ -> BpbPanelApi.Resp(200, "{}") })), base, "me@example.org", "x").code)
        assertTrue(BpbPanelApi.login(FakeWeb(mutableMapOf()), base, "me@example.org", "x").detail!!.contains("404"))
        assertEquals("پنل در دسترس نبود", BpbPanelApi.login(object : BpbPanelApi.Web { override fun call(method: String, url: String, cookie: String?, json: String?) = BpbPanelApi.Resp(-1, null) }, base, "a@b.c", "x").detail)
        val r = BpbPanelApi.read(w, base, "J1").value!!
        assertEquals(uuid, r["vlUUID"]); assertEquals("key order kept", "remoteDNS", r.keys.first()); assertEquals("401", BpbPanelApi.read(w, base, "old").code)
        // save body: derived keys removed, unknown keys sent back unchanged, ints stay ints
        val body = BpbPanelApi.saveBody(r)
        for (k in BpbPanelApi.DERIVED) assertFalse(k, body.contains("\"$k\""))
        assertTrue(body.contains("\"futureKey\":{\"a\":[1,2]}") && body.contains("\"ports\":[443]") && body.contains("\"bestPingInterval\":30") && body.contains("\"count\":5") && body.contains("\"fakeDNS\":false"))
        assertTrue(BpbPanelApi.save(w, base, "J1", r).ok)
        val badPorts = LinkedHashMap(r).apply { put("ports", listOf(70000.0)) }
        val v = BpbPanelApi.save(w, base, "J1", badPorts)
        assertEquals("E150", v.code); assertEquals("پورت‌ها (ports): Invalid port، At least one TLS port", v.detail)
        // BPB v5.1.1 sends its English panel label as «field» (not the key): Persian label + that name once, unknown names once
        assertEquals("پورت‌ها (Ports): At least one TLS port should be selected.", BpbPanelApi.validation("{\"success\":false,\"status\":400,\"message\":\"Validation Error\",\"body\":[{\"field\":\"Ports\",\"message\":[\"At least one TLS port should be selected.\"]}]}"))
        assertEquals("IP / دامنهٔ تمیز (Clean IPs - Domains): Invalid IPs or Domains.\nNew Field: x", BpbPanelApi.validation("{\"body\":[{\"field\":\"Clean IPs - Domains\",\"message\":[\"Invalid IPs or Domains.\"]},{\"field\":\"New Field\",\"message\":\"x\"}]}"))
        for (n in listOf("Anti Sanction DNS", "Chain Proxy", "Clean IPs - Domains", "Custom CDN Addresses", "Custom CDN", "Custom Domain", "ECH Server Name", "External Raw subscriptions",
            "Fallback Domain", "Local DNS", "MahsaNG Noise", "NAT64 Prefixes", "Panel - Subscriptions Path", "Ports", "Proxy IPs - Domains", "Remote DNS", "Remote Settings URL",
            "Routing Custom Rules", "Routing Sanction Rules", "Underlying DoH URL", "Upstream Proxy", "Warp Endpoints", "Warp Remote DNS", "Xray Noise Delay", "Xray Noise Packet"))
            assertTrue("BPB field name $n has a Persian label", BpbFields.errLabel(n).endsWith(" ($n)") && BpbFields.errLabel(n) != "$n ($n)")
        assertEquals("ذخیرهٔ تنظیمات پنل BPB ناموفق", Err.title("E150"))
        assertTrue(BpbPanelApi.post(w, base, "J1", "reset-settings").ok); assertTrue(BpbPanelApi.post(w, base, "J1", "update-warp").ok)
        assertEquals("401", BpbPanelApi.post(w, base, "x", "update-warp").code)
        assertEquals(listOf("jwtToken=J1"), listOf(BpbPanelApi.jwt(listOf("a=b", "jwtToken=J1; Path=/"))).map { "jwtToken=$it" })
        assertNull("cleared cookie", BpbPanelApi.jwt(listOf("jwtToken=; Path=/")))
    }

    @Test fun sessionRelogsOnceAndPassword() {
        val w = web()
        val s = BpbPanelApi.Session(w, base, "me@example.org", "Pw1panelX")
        assertNotNull(s.run { BpbPanelApi.read(w, base, it) }.value); assertEquals("one login", 1, w.calls.count { it.first == "POST /login/authenticate" })
        assertNotNull(s.run { BpbPanelApi.read(w, base, it) }.value); assertEquals("cookie reused", 1, w.calls.count { it.first == "POST /login/authenticate" })
        // password rules (BPB page)
        assertNotNull(BpbPanelApi.passwordWhy("Ab1", null)); assertNotNull(BpbPanelApi.passwordWhy("abcdefg1", null)); assertNotNull(BpbPanelApi.passwordWhy("ABCDEFG1", null))
        assertNotNull(BpbPanelApi.passwordWhy("Abcdefgh", null)); assertNotNull(BpbPanelApi.passwordWhy("Pw1panelX", "Pw1panelX")); assertNotNull(BpbPanelApi.passwordWhy("Pw1 panelX", null))
        assertNull(BpbPanelApi.passwordWhy("Newpass12", "Pw1panelX"))
        assertEquals("rule checked before any request", "E150", BpbPanelApi.password(w, base, "J1", "me@example.org", "short", "Pw1panelX").code)
        assertTrue(s.run { BpbPanelApi.password(w, base, it, "me@example.org", "Newpass12", "Pw1panelX") }.ok)
        // the server rotated the session (J2): the old cookie gets 401 → one new login with the new password
        s.newPassword("Newpass12")
        val wl = w.routes["POST /login/authenticate"]!!
        w.routes["POST /login/authenticate"] = { c, j -> val m = MiniJson.parse(j) as Map<*, *>; if (m["password"] == "Newpass12") BpbPanelApi.Resp(200, "{}", listOf("jwtToken=J2")) else wl(c, j) }
        assertNotNull(s.run { BpbPanelApi.read(w, base, it) }.value); assertEquals("J2", s.jwt)
        // a stale cookie: 401 → login once → retry
        val s2 = BpbPanelApi.Session(w, base, "me@example.org", "Newpass12"); s2.jwt = "stale"
        assertNotNull(s2.run { BpbPanelApi.read(w, base, it) }.value)
        // wrong password: no loop
        val s3 = BpbPanelApi.Session(web(), base, "me@example.org", "wrong")
        assertEquals("E149", s3.run { BpbPanelApi.read(w, base, it) }.code)
        // always 401 → gives up after one re-login
        val always = FakeWeb(mutableMapOf("POST /login/authenticate" to { _, _ -> BpbPanelApi.Resp(200, "{}", listOf("jwtToken=Z")) }, "GET /panel/settings" to { _, _ -> BpbPanelApi.Resp(401, "{}") }))
        val s4 = BpbPanelApi.Session(always, base, "a@b.c", "x")
        assertEquals("E149", s4.run { BpbPanelApi.read(always, base, it) }.code); assertEquals(2, always.calls.count { it.first == "POST /login/authenticate" })
    }

    @Test fun settingsForm() {
        val r = BpbPanelApi.read(web(), base, "J1").value!!
        val keys = BpbFields.ALL.map { it.key }
        assertEquals("no duplicate keys", keys.size, keys.toSet().size)
        for (k in listOf("remoteDNS", "localDNS", "antiSanctionDNS", "fakeDNS", "enableIPv6", "allowLANConnection", "logLevel", "customDomain", "dohUrl", "securePath", "fallback", "protocols",
                "vlUUID", "trPass", "upstreamProxy", "chainProxy", "cleanIPs", "fingerprint", "bestPingInterval", "enableTFO", "ports", "proxyIpMode", "proxyIPs", "prefixes", "enableECH",
                "echServerName", "customCdnAddrs", "customCdnHost", "customCdnSni", "fragmentMode", "fragmentPackets", "fragmentLengthMin", "fragmentLengthMax", "fragmentDelayMin",
                "fragmentDelayMax", "fragmentMaxSplitMin", "fragmentMaxSplitMax", "customSubs", "customConfigs", "remoteSettings", "warpRemoteDNS", "warpEndpoints", "warpBestPingInterval",
                "warpReservedBytes", "xrayUdpNoises", "knockerNoiseMode", "knockerNoiseCountMin", "knockerNoiseCountMax", "knockerNoiseSizeMin", "knockerNoiseSizeMax", "knockerNoiseDelayMin",
                "knockerNoiseDelayMax", "amneziaNoiseCount", "amneziaNoiseSizeMin", "amneziaNoiseSizeMax", "bypassIran", "bypassChina", "bypassRussia", "bypassOpenAi", "bypassGoogleAi",
                "bypassMicrosoft", "bypassOracle", "bypassDocker", "bypassAdobe", "bypassEpicGames", "bypassIntel", "bypassAmd", "bypassNvidia", "bypassAsus", "bypassHp", "bypassLenovo",
                "blockAds", "blockPorn", "blockUDP443", "blockMalware", "blockPhishing", "blockCryptominers", "customBypassRules", "customBlockRules", "customBypassSanctionRules"))
            assertTrue("field $k", k in keys)
        for (d in BpbPanelApi.DERIVED) assertFalse("derived $d not editable", d in keys)
        assertEquals("DNS راه دور", BpbFields.label("remoteDNS")); assertEquals("futureKey", BpbFields.label("futureKey"))
        // the worker.js v5.1.1 defaults hold every field key
        val w = String(listOf(File("src/main/assets/bpb/worker.js"), File("app/src/main/assets/bpb/worker.js"), File("android/app/src/main/assets/bpb/worker.js")).first { it.exists() }.readBytes())
        for (k in keys) assertTrue("$k in BPB v5.1.1 settings", w.contains("$k:"))
        // text → value round trip
        val form = BpbFields.ALL.filter { r.containsKey(it.key) }.associate { it.key to BpbFields.text(it, r[it.key]) }
        assertEquals("1", BpbFields.text(BpbFields.of("bypassIran")!!, true)); assertEquals("443", form["ports"]); assertEquals("rand 50-100 1-5 5", form["xrayUdpNoises"]); assertEquals("30", form["bestPingInterval"])
        val (same, e0) = BpbFields.apply(r, form)
        assertTrue(e0.isEmpty()); assertEquals("unchanged form = unchanged body", BpbPanelApi.saveBody(r), BpbPanelApi.saveBody(same))
        assertTrue(BpbFields.redeploys(r, same).isEmpty())
        val edit = form.toMutableMap().apply { put("cleanIPs", "1.1.1.1\n  \nwww.x.com, 8.8.8.8"); put("ports", "443\n2053"); put("bypassIran", "1"); put("securePath", "newPath"); put("proxyIPs", "bpb.example.com")
            put("xrayUdpNoises", "rand 10-20 1-1 3\nhex abcd 2-3 1"); put("logLevel", "debug") }
        val (next, e1) = BpbFields.apply(r, edit)
        assertTrue(e1.isEmpty())
        assertEquals(listOf("1.1.1.1", "www.x.com", "8.8.8.8"), next["cleanIPs"]); assertEquals(listOf(443.0, 2053.0), next["ports"]); assertEquals(true, next["bypassIran"])
        assertEquals(mapOf("type" to "hex", "packet" to "abcd", "delay" to "2-3", "count" to 1.0), (next["xrayUdpNoises"] as List<*>)[1])
        assertEquals("unknown keys kept", r["futureKey"], next["futureKey"])
        assertEquals(listOf("securePath", "proxyIPs"), BpbFields.redeploys(r, next))
        val (_, e2) = BpbFields.apply(r, form + mapOf("ports" to "443\nabc", "bestPingInterval" to "x", "logLevel" to "loud", "xrayUdpNoises" to "rand 1"))
        assertEquals(4, e2.size)
        // after save: the stored panel follows the new path / uuid / trojan password
        val p = BpbPanelApi.updatedPanel(BpbPanel.Panel("n", "a", "e", host, "oldPath", "p", "k", "c"), next)
        assertEquals("https://$host/newPath/sub/raw?app=xray", p.subUrl); assertEquals(uuid, p.uuid); assertEquals("tr:pass", p.trPass)
        assertEquals("empty path keeps the old", "oldPath", BpbPanelApi.updatedPanel(BpbPanel.Panel("n", "a", "e", host, "oldPath", "p", "k", "c"), mapOf("securePath" to "")).path)
        assertEquals("{\"a\":1,\"b\":1.5,\"c\":[true,null,\"x\\\"y\"]}", Json.write(linkedMapOf("a" to 1.0, "b" to 1.5, "c" to listOf(true, null, "x\"y"))))
    }

    @Test fun errorCodesPro() {
        assertEquals(listOf("E149", "E150", "E151"), listOf(Err.BpbLoginFailed, Err.BpbSaveFailed, Err.BpbBuildFailed))
        for (c in 149..151) assertTrue("E$c titled", Err.title("E$c") != "خطا")
        assertEquals("[E149] ورود به پنل BPB ناموفق — x", BpbPanelApi.Out<Unit>(null, "E149", "x").toString())
    }
}
