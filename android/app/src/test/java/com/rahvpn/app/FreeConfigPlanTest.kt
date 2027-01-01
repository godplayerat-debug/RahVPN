package com.rahvpn.app

import org.junit.Assert.*
import org.junit.Test

/** کانفیگ رایگان خودکار: فهرست کشور، نشانی آینه‌ها، تجزیهٔ لینک‌ها و کانفیگ ایکس‌ری (پورت FreeConfig.cs). */
class FreeConfigPlanTest {

    @Test fun countriesAndFiles() {
        assertEquals(66, FreeConfigPlan.COUNTRIES.size)
        assertFalse(FreeConfigPlan.COUNTRIES.any { it.code == "IR" })
        assertEquals("DE", FreeConfigPlan.country(" de "))
        assertEquals("", FreeConfigPlan.country("XX"))
        assertEquals("", FreeConfigPlan.country(null))
        assertEquals(listOf("Germany"), FreeConfigPlan.filesFor("DE"))
        assertEquals(66, FreeConfigPlan.AUTO_CODES.size)   // خودکار = همهٔ کشورها، نه فقط ۸ تای اول
        assertEquals(FreeConfigPlan.COUNTRIES.map { it.code }, FreeConfigPlan.AUTO_CODES)
        assertEquals(66, FreeConfigPlan.filesFor("").size)
        assertTrue(FreeConfigPlan.filesFor("").contains("Finland"))
        assertTrue(FreeConfigPlan.filesFor("").contains("Canada"))
        assertTrue(FreeConfigPlan.filesFor("junk").contains("Germany"))
        assertTrue(FreeConfigPlan.title("").contains("خودکار"))
        assertTrue(FreeConfigPlan.title("DE").contains("آلمان"))
    }

    @Test fun interleaveEqualSampling() {
        fun links(tag: String, n: Int) = (0 until n).map {
            FreeConfigPlan.parse("vless://u@$tag$it.example:443")!! }
        val big = links("gb", 300); val nl = links("nl", 3); val fi = links("fi", 3)
        val pool = FreeConfigPlan.interleave(listOf(big, nl, fi))
        assertEquals(300, pool.size)                        // سقف همان ۳۰۰
        assertTrue(pool.containsAll(nl)); assertTrue(pool.containsAll(fi))  // کشورهای کوچک گرسنه نمی‌مانند
        assertEquals(294, pool.count { it in big })
        // دور اول: از هر کشور یکی، به ترتیب فهرست‌ها
        val first = FreeConfigPlan.interleave(listOf(big, nl, fi), 3)
        assertEquals(listOf(big[0], nl[0], fi[0]), first)
        // تکراری بین کشورها یک بار؛ سقف صفر/منفی خالی؛ فهرست خالی امن
        assertEquals(3, FreeConfigPlan.interleave(listOf(nl, nl), 10).size)
        assertTrue(FreeConfigPlan.interleave(listOf(big), 0).isEmpty())
        assertTrue(FreeConfigPlan.interleave(emptyList()).isEmpty())
        assertEquals(6, FreeConfigPlan.interleave(listOf(nl, fi), Int.MAX_VALUE).size)
    }

    @Test fun mergeWeightedGlobalsAndCap() {
        fun links(tag: String, n: Int) = (0 until n).map { FreeConfigPlan.parse("vless://u@$tag$it.example:443")!! }
        val merged = FreeConfigPlan.mergeWeighted(listOf(links("c", 30)), listOf(links("g", 30)), 40)
        assertEquals(40, merged.size)
        assertEquals(10, merged.count { it.host.startsWith("g") })   // 3 country : 1 global
        assertTrue(merged[3].host.startsWith("g"))
        assertEquals(2, FreeConfigPlan.GLOBAL_SOURCES.size)
        assertTrue(FreeConfigPlan.GLOBAL_SOURCES[0].second[0].contains("Ebylavista/v2ray-configs/main/Sub1.txt"))
        assertTrue(FreeConfigPlan.GLOBAL_SOURCES[1].second[0].contains("Surfboardv2ray/TGParse/main/splitted/mixed"))
        assertTrue(FreeConfigPlan.GLOBAL_SOURCES.all { it.second.size >= 3 && it.second.any { u -> u.contains("jsdelivr") } })
        assertTrue(FreeConfigPlan.listSizeOk(FreeConfigPlan.MAX_LIST_BYTES))
        assertFalse(FreeConfigPlan.listSizeOk(FreeConfigPlan.MAX_LIST_BYTES + 1))
        assertFalse(FreeConfigPlan.listSizeOk(0))
        assertEquals(6_000_000, FreeConfigPlan.MAX_LIST_BYTES)   // heavy/all hub lists are bigger than TGParse
    }

    @Test fun mirrorUrlsOrder() {
        val u = FreeConfigPlan.urls("Germany")
        assertEquals(4, u.size)
        assertTrue(u[0].startsWith("https://raw.githubusercontent.com/0xRadikal/Free-v2ray-Configs/main/Countries/Germany.txt"))
        assertTrue(u[1].contains("cdn.jsdelivr.net/gh/0xRadikal/Free-v2ray-Configs@main/Countries/Germany.txt"))
        assertTrue(u[2].contains("fastly.jsdelivr.net"))
        assertTrue(u[3].contains("gcore.jsdelivr.net"))
    }

    /** هاب 0xRadikal: کلیدها/پیش‌فرض‌ها، مسیرها، آینه‌ها، فایل پروتکل و منابع کانفیگ رایگان هوشمند. */
    @Test fun hubSettingsPathsAndMirrors() {
        assertEquals("free.list", FreeConfigPlan.KEY_LIST)
        assertEquals("free.protocol", FreeConfigPlan.KEY_PROTOCOL)
        assertEquals("free.format", FreeConfigPlan.KEY_FORMAT)
        assertEquals("free.mirror", FreeConfigPlan.KEY_MIRROR)
        assertEquals(listOf("country", "verified", "fast", "secure", "iran", "meta", "google", "all", "heavy", "light", "top100"),
            FreeConfigPlan.LISTS.map { it.id })
        assertEquals(listOf("all", "vless", "vmess", "trojan", "shadowsocks", "socks"),
            FreeConfigPlan.PROTOCOLS.map { it.id })
        // defaults + invalid values fall back, never crash
        val d = FreeConfigPlan.hubSettings(null, null, null, null, null)
        assertEquals(FreeConfigPlan.HubSettings("country", "all", "plain", "auto", ""), d)
        assertEquals(d, FreeConfigPlan.hubSettings("junk", "junk", "junk", "junk", "XX"))
        assertEquals("meta", FreeConfigPlan.listId(" META "))
        // hub paths: plain/base64, top100 plain-only, country = Countries/, protocol file
        assertEquals("verified/configs.txt", FreeConfigPlan.hubPath("verified", "plain"))
        assertEquals("meta/configs_base64.txt", FreeConfigPlan.hubPath("meta", "base64"))
        assertEquals("google/configs.txt", FreeConfigPlan.hubPath("google", "plain"))
        assertEquals("top100.txt", FreeConfigPlan.hubPath("top100", "base64"))
        assertEquals(null, FreeConfigPlan.hubPath("country", "plain"))
        assertEquals("protocols/vless.txt", FreeConfigPlan.protocolPath("vless", "plain"))
        assertEquals("protocols/shadowsocks_base64.txt", FreeConfigPlan.protocolPath("shadowsocks", "base64"))
        assertEquals(null, FreeConfigPlan.protocolPath("all", "plain"))
        // mirrors: auto = raw + jsDelivr, raw/jsdelivr only theirs
        val auto = FreeConfigPlan.urlsForPath("meta/configs.txt", "auto")
        assertEquals(4, auto.size)
        assertTrue(auto[0].startsWith("https://raw.githubusercontent.com/0xRadikal/Free-v2ray-Configs/main/meta/configs.txt"))
        assertTrue(auto[1].contains("cdn.jsdelivr.net/gh/0xRadikal/Free-v2ray-Configs@main/meta/configs.txt"))
        assertEquals(listOf(auto[0]), FreeConfigPlan.urlsForPath("meta/configs.txt", "raw"))
        assertEquals(auto.drop(1), FreeConfigPlan.urlsForPath("meta/configs.txt", "jsdelivr"))
        assertEquals(auto.map { it.replace("meta/configs.txt", "Countries/Germany.txt") }, FreeConfigPlan.urls("Germany"))
        // sources: country explicit = one file; hub + protocol = list file + protocol file
        assertEquals(listOf("Countries/Germany.txt"),
            FreeConfigPlan.sourcesFor(FreeConfigPlan.hubSettings("country", "all", "plain", "auto", "DE")).map { it.path })
        assertEquals(listOf("secure/configs.txt", "protocols/trojan.txt"),
            FreeConfigPlan.sourcesFor(FreeConfigPlan.hubSettings("secure", "trojan", "plain", "raw", "")).map { it.path })
        assertEquals(66, FreeConfigPlan.sourcesFor(d).size)
        assertEquals(67, FreeConfigPlan.sourcesFor(FreeConfigPlan.hubSettings("country", "vless", "plain", "auto", "")).size)
        // SmartAi sources in priority order, no protocol file (failover stays inside AI lists)
        assertEquals(listOf("meta/configs.txt", "google/configs.txt", "secure/configs.txt", "verified/configs.txt"),
            FreeConfigPlan.smartAiSources("plain", "auto").map { it.path })
        // exit rules per list
        assertTrue(FreeConfigPlan.exitOkFor(FreeConfigPlan.hubSettings("iran", "all", "plain", "auto", ""), "IR"))
        assertFalse(FreeConfigPlan.exitOkFor(FreeConfigPlan.hubSettings("iran", "all", "plain", "auto", ""), "DE"))
        assertTrue(FreeConfigPlan.exitOkFor(FreeConfigPlan.hubSettings("meta", "all", "plain", "auto", "DE"), "NL"))
        assertFalse(FreeConfigPlan.exitOkFor(FreeConfigPlan.hubSettings("meta", "all", "plain", "auto", ""), "IR"))
    }

    /** فیلتر پروتکل صادقانه + نمونه‌برداری مساوی هاب (گروه پروتکل/کشور) و وزنی کانفیگ رایگان هوشمند. */
    @Test fun hubProtocolFilterAndSampling() {
        val links = FreeConfigPlan.parseAll(
            "vless://u@a.example:443#DE-1\ntrojan://p@b.example:443#NL-1\n" +
            "ss://YWVzLTI1Ni1nY206cGFzcw==@1.2.3.4:8388#ss\nvless://u@c.example:443#DE-2\n")
        assertEquals(4, FreeConfigPlan.filterProtocol(links, "all").size)
        assertEquals(2, FreeConfigPlan.filterProtocol(links, "vless").size)
        assertEquals(1, FreeConfigPlan.filterProtocol(links, "shadowsocks").size)
        assertTrue(FreeConfigPlan.filterProtocol(links, "hysteria2").isEmpty())   // unsupported: honest empty
        assertTrue(FreeConfigPlan.filterProtocol(links, "socks").isEmpty())
        assertFalse(FreeConfigPlan.protocolSupported("hysteria2"))
        assertTrue(FreeConfigPlan.protocolSupported("socks"))
        assertTrue(FreeConfigPlan.hubSettings("meta", "socks", "plain", "auto", "").supported)
        assertFalse(FreeConfigPlan.hubSettings("meta", "hysteria2", "plain", "auto", "").supported)
        assertTrue(FreeConfigPlan.protocolSupported("vless"))
        // name country: flag emoji and bare code
        assertEquals("DE", FreeConfigPlan.nameCountry("🇩🇪 Frankfurt"))
        assertEquals("NL", FreeConfigPlan.nameCountry("NL-1 fast"))
        assertEquals("", FreeConfigPlan.nameCountry("fast server"))
        // grouped interleave: first round takes one per protocol|country group
        val grouped = FreeConfigPlan.groupedInterleave(links, 3)
        assertEquals(3, grouped.size)
        assertEquals(3, grouped.map { it.proto + FreeConfigPlan.nameCountry(it.name) }.toSet().size)
        // weighted: meta(4) > google(3) > secure(2) > verified(1) share of the pool
        fun src(tag: String, n: Int) = (0 until n).map { FreeConfigPlan.parse("vless://u@$tag$it.example:443")!! }
        val pool = FreeConfigPlan.weightedInterleave(
            listOf(src("meta", 40), src("google", 40), src("secure", 40), src("verified", 40)),
            listOf(4, 3, 2, 1), 100)
        assertEquals(100, pool.size)
        assertEquals(40, pool.count { it.host.startsWith("meta") })
        assertEquals(30, pool.count { it.host.startsWith("google") })
        assertEquals(20, pool.count { it.host.startsWith("secure") })
        assertEquals(10, pool.count { it.host.startsWith("verified") })
        assertTrue(pool[0].host.startsWith("meta"))
    }

    @Test fun exitOkRules() {
        assertTrue(FreeConfigPlan.exitOk("", "DE"))
        assertFalse(FreeConfigPlan.exitOk("", "IR"))
        assertFalse(FreeConfigPlan.exitOk("", "T1"))
        assertFalse(FreeConfigPlan.exitOk("", "XX"))
        assertFalse(FreeConfigPlan.exitOk("", null))
        assertTrue(FreeConfigPlan.exitOk("DE", "de"))
        assertFalse(FreeConfigPlan.exitOk("DE", "NL"))
    }

    @Test fun parseVlessRealityAndTrojanWs() {
        val v = FreeConfigPlan.parse(
            "vless://11111111-2222-3333-4444-555555555555@example.com:443?security=reality&pbk=PUBKEY&sid=ab&sni=www.microsoft.com&flow=xtls-rprx-vision&type=tcp#DE-1")!!
        assertEquals("vless", v.proto); assertEquals("example.com", v.host); assertEquals(443, v.port)
        assertEquals("www.microsoft.com", v.tlsSni)
        assertTrue(v.outbound.contains("\"realitySettings\""))
        assertTrue(v.outbound.contains("\"flow\":\"xtls-rprx-vision\""))
        val t = FreeConfigPlan.parse("trojan://secret@host.example:8443?security=tls&type=ws&path=%2Fws&host=cdn.example#x")!!
        assertEquals("trojan", t.proto)
        assertTrue(t.outbound.contains("\"wsSettings\""))
        assertTrue(t.outbound.contains("\"password\":\"secret\""))
        // بدون pbk واقعیت رد است؛ جریان ناشناخته رد است
        assertNull(FreeConfigPlan.parse("vless://u@h.example:443?security=reality"))
        assertNull(FreeConfigPlan.parse("vless://u@h.example:443?flow=bad"))
        assertNull(FreeConfigPlan.parse("hysteria2://u@h.example:443"))
    }

    @Test fun parseSsAndVmessAndDedupe() {
        val ss = FreeConfigPlan.parse("ss://YWVzLTI1Ni1nY206cGFzcw==@1.2.3.4:8388#ss1")!!
        assertEquals("shadowsocks", ss.proto); assertEquals("1.2.3.4", ss.host)
        assertTrue(ss.outbound.contains("\"method\":\"aes-256-gcm\""))
        assertNull(FreeConfigPlan.parse("ss://YWVzLTI1Ni1nY206cGFzcw==@1.2.3.4:8388?plugin=obfs"))
        val vmessJson = "{\"v\":\"2\",\"ps\":\"vm1\",\"add\":\"vm.example\",\"port\":\"443\",\"id\":\"uuid-1\",\"aid\":\"0\",\"net\":\"ws\",\"path\":\"/p\",\"host\":\"h.example\",\"tls\":\"tls\"}"
        val b64 = java.util.Base64.getEncoder().encodeToString(vmessJson.toByteArray())
        val vm = FreeConfigPlan.parse("vmess://$b64")!!
        assertEquals("vmess", vm.proto); assertEquals("vm.example", vm.host)
        assertTrue(vm.outbound.contains("\"wsSettings\""))
        val all = FreeConfigPlan.parseAll(
            "# comment\nvless://u@a.example:443#one\nvless://u@a.example:443#two\nbad line\ntrojan://p@b.example:443\n")
        assertEquals(2, all.size)
        // کل اشتراک base64 هم باز می‌شود
        val sub = java.util.Base64.getEncoder().encodeToString("vless://u@a.example:443\n".toByteArray())
        assertEquals(1, FreeConfigPlan.parseAll(sub).size)
    }

    @Test fun scanAndEngineConfigShape() {
        val links = FreeConfigPlan.parseAll("vless://u@a.example:443\ntrojan://p@b.example:8443\nss://YWVzLTI1Ni1nY206cGFzcw==@1.2.3.4:8388\nvless://u@c.example:443\nvless://u@d.example:443\n")
        assertEquals(5, links.size)
        val scan = FreeConfigPlan.scanConfig(links.take(2), FreeConfigPlan.SCAN_BASE_PORT)
        assertTrue(scan.contains("\"port\":46100")); assertTrue(scan.contains("\"port\":46101"))
        assertTrue(scan.contains("\"outboundTag\":\"s-1\""))
        val eng = FreeConfigPlan.engineConfig(links, FreeConfigPlan.ENGINE_PORT)
        assertTrue(eng.contains("\"port\":10890"))
        assertTrue(eng.contains("\"balancerTag\":\"free\""))
        assertTrue(eng.contains("\"fallbackTag\":\"f-0\""))
        assertTrue(eng.contains("\"tag\":\"f-3\""))
        assertFalse(eng.contains("\"tag\":\"f-4\""))   // بهترین + ۳ پشتیبان
        assertEquals(1, FreeConfigPlan.cost(0)); assertEquals(16, FreeConfigPlan.cost(1))
        assertEquals(64, FreeConfigPlan.cost(2)); assertEquals(256, FreeConfigPlan.cost(3))   // speed S1
        // speed S1: policy buffer512 in scan+engine, no sniffing, observatory 60 s
        assertTrue(scan.contains("\"bufferSize\":512")); assertTrue(eng.contains("\"bufferSize\":512"))
        assertTrue(eng.contains("\"connIdle\":600")); assertFalse(eng.contains("sniffing"))
        assertTrue(eng.contains("\"probeInterval\":\"60s\""))
        assertFalse(FreeConfigPlan.outboundOf(links[0], "f-0").contains("\"TAG\""))
        // DNS رمزشده (DoH) در اسکن و موتور، نه DNS سادهٔ شبکه
        assertTrue(scan.contains("https://1.1.1.1/dns-query")); assertTrue(eng.contains("https://8.8.8.8/dns-query"))
        // debug5a: Direct free exit dials every free server through rah-outline (Windows EngineConfig dialVia)
        assertFalse(eng.contains("proxySettings"))   // dialVia = 0: own internet, unchanged
        val via = FreeConfigPlan.engineConfig(links, 10858, dialVia = 10878)
        assertTrue(via.contains("\"port\":10858"))
        assertEquals(4, via.split("proxySettings").size - 1)   // best + 3 backups, each via the helper
        assertTrue(via.contains("{\"proxySettings\":{\"tag\":\"via\",\"transportLayer\":true},\"protocol\""))
        assertTrue(via.contains("{\"protocol\":\"socks\",\"settings\":{\"servers\":[{\"address\":\"127.0.0.1\",\"port\":10878}]},\"tag\":\"via\"}"))
        assertEquals("x", FreeConfigPlan.via("x", 10878))   // non-object outbound untouched (Windows Via)
        assertEquals("{\"a\":1}", FreeConfigPlan.via("{\"a\":1}", 0))
    }

    /** سرعت: سقف انتظار دریافت/مرحلهٔ ۱، موج دوم مرحلهٔ ۲، حذف تکراری host:port در استخر. */
    @Test fun speedCapsWavesAndHostPortDedupe() {
        // خودکار: ۲۰ فهرست یا ۱۲ ثانیه کافی است؛ کشور صریح صبر کامل
        assertFalse(FreeConfigPlan.fetchDone(false, 19, 66, 11_999))
        assertTrue(FreeConfigPlan.fetchDone(false, 20, 66, 0))
        assertTrue(FreeConfigPlan.fetchDone(false, 3, 66, 12_000))
        assertFalse(FreeConfigPlan.fetchDone(true, 0, 1, 60_000))
        assertTrue(FreeConfigPlan.fetchDone(true, 1, 1, 0))
        // مرحلهٔ ۱: ۶۴ دست‌دهی یا ۸ ثانیه
        assertFalse(FreeConfigPlan.stage1Done(63, 100, 300, 7_999))
        assertTrue(FreeConfigPlan.stage1Done(64, 100, 300, 0))
        assertTrue(FreeConfigPlan.stage1Done(2, 100, 300, 8_000))
        assertTrue(FreeConfigPlan.stage1Done(0, 300, 300, 0))
        // موج‌های مرحلهٔ ۲
        assertEquals(emptyList<IntRange>(), FreeConfigPlan.stage2Waves(0))
        assertEquals(listOf(0 until 10), FreeConfigPlan.stage2Waves(10))
        assertEquals(listOf(0 until 32, 32 until 64), FreeConfigPlan.stage2Waves(64))
        assertEquals(listOf(0 until 32, 32 until 40), FreeConfigPlan.stage2Waves(40))
        // یک host:port با چند کانفیگ فقط یک جای استخر می‌گیرد
        val dup = FreeConfigPlan.parseAll(
            "vless://u1@same.example:443#a\nvless://u2@same.example:443#b\ntrojan://p@same.example:443#c\nvless://u@other.example:443#d\n")
        assertEquals(4, dup.size)
        val pool = FreeConfigPlan.interleave(listOf(dup), 10)
        assertEquals(2, pool.size)
        assertEquals(setOf("same.example", "other.example"), pool.map { it.host }.toSet())
    }

    /** مرحلهٔ ۳ throughput (هم‌ویندوز): ۸KB جزئی خیلی عقب‌تر از ۲۵۰KB؛ اندازه‌گیری‌نشده پشت همه؛ سقف ۶ ثانیه. */
    @Test fun throughputScore() {
        assertEquals(256_000L, FreeConfigPlan.BW_BYTES); assertEquals(5, FreeConfigPlan.STAGE3_COUNT)
        assertTrue(FreeConfigPlan.score(200, 8_000, 500) > FreeConfigPlan.score(200, 250_000, 500))
        assertTrue(FreeConfigPlan.score(300, 256_000, 800) < FreeConfigPlan.score(250, 100_000, 3000))
        assertEquals(1100.0, FreeConfigPlan.score(300, 256_000, 800), 0.001)
        assertTrue(FreeConfigPlan.score(200, 0, 0) > FreeConfigPlan.score(200, 100_000, 3000))
        assertEquals(6200.0, FreeConfigPlan.score(200, 1_000, 60_000), 0.001)   // سقف ۶ ثانیه
        assertTrue(FreeConfigPlan.rankScore(100, null, 0) > FreeConfigPlan.rankScore(5000, 256_000, 5000))
        assertEquals(FreeConfigPlan.score(200, 8_000, 500), FreeConfigPlan.rankScore(200, 8_000, 500), 0.001)
    }
}
