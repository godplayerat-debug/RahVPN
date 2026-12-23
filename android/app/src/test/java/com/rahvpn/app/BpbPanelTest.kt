package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.util.Base64
import java.util.Random

/**
 * 0.12.2 اندروید (Shared decisions در docs/HANDOFF-pro-panels-0.12.2.md): «گزینه‌های حرفه‌ای» → «پنل‌ها» و حالت «کانفیگ‌های BPB» —
 * پین BPB-Worker-Panel v5.1.1 (فایل همراه + sha256)، توکن و دسترسی‌ها، سازنده‌ها، اسکریپت با EMBEDED_SETTINGS، API کلادفلر با سرور جعلی
 * (بررسی توکن، ساخت پنل، اشتراک)، کانفیگ‌های ذخیره‌شده، بخش‌ها و کشیدن، حالت BPB (فقط دستی، E144/E145)، و سیم‌کشی UI/سرویس.
 * RAH_XRAY_CFGOUT=dir: پیکربندی موتور BPB نوشته می‌شود تا CI با xray واقعی «run -test» کند.
 */
class BpbPanelTest {
    private val app = listOf(File("."), File("app"), File("android/app")).first { File(it, "src/main/AndroidManifest.xml").exists() }
    private fun src(n: String) = File(app, "src/main/java/com/rahvpn/app/$n").readText()
    private fun out(name: String, cfg: String) { System.getenv("RAH_XRAY_CFGOUT")?.let { d -> File(d).mkdirs(); File(d, name).writeText(cfg) } }

    // نمونهٔ کانفیگ‌هایی که BPB v5 در /sub/raw?app=xray می‌دهد (vless/trojan روی ws+tls با IP تمیز کلادفلر)
    private val host = "rah-bpb-abcd1234.rahxyz.workers.dev"
    private val v1 = "vless://0e7c0d4a-1f5b-4d6c-9a3b-2f1e0d9c8b7a@104.16.1.2:443?encryption=none&security=tls&sni=$host&fp=chrome&alpn=http%2F1.1&type=ws&host=$host&path=%2FAbCdEf%3Fed%3D2560#%F0%9F%92%A6%201%20VL"
    private val v2 = "vless://0e7c0d4a-1f5b-4d6c-9a3b-2f1e0d9c8b7a@www.speedtest.net:8443?encryption=none&security=tls&sni=$host&fp=chrome&type=ws&host=$host&path=%2FAbCdEf#%F0%9F%92%A6%202%20VL"
    // دو خط واقعی از /sub/raw?app=xray همان worker.js پین‌شده (اجرای محلی با node، SNI با حروف درهم، path تصادفی)
    private val r1 = "vless://0e7c0d4a-1f5b-4d6c-9a3b-2f1e0d9c8b7a@rah-bpb-abcd1234.rahxyz.workers.dev:443?encryption=none&host=rah-bpb-abcd1234.rahxyz.workers.dev&type=ws&security=tls&path=%2Fvl%2FRHccvJHGgsCGX2TTAC%3Fed%3D2560&sni=RAH-BPb-ABCd1234.raHxYZ.wORkerS.dev&fp=chrome&alpn=http%2F1.1#%F0%9F%92%A6%201.%20VLESS%20-%20Domain%20:%20443"
    private val r2 = "trojan://tr%3Apass!word_123@www.speedtest.net:443?host=rah-bpb-abcd1234.rahxyz.workers.dev&type=ws&security=tls&path=%2Ftr%2FnYFL6m9OCz923VrcU%3Fed%3D2560&sni=rAH-bPb-ABcD1234.rahxyz.wOrKers.DEv&fp=chrome&alpn=http%2F1.1#%F0%9F%92%A6%202.%20Trojan%20-%20Clean%20IP%20:%20443"
    private val t1 = "trojan://p%40ss%3Aword@172.66.40.3:2053?security=tls&sni=$host&fp=chrome&alpn=http%2F1.1&type=ws&host=$host&path=%2FtrX#%F0%9F%92%A6%203%20TR"

    @Test fun workerPinBundledAndLicensed() {
        val w = File(app, "src/main/assets/" + BpbPanel.WORKER_ASSET).readBytes()
        assertEquals(BpbPanel.WORKER_SIZE, w.size.toLong())
        assertEquals("bundled worker.js = v5.1.1 pin", "5f411c31573542a609d5172a3d2230cd8c84e709166e68dfe7211504d7634598", BpbPanel.sha256(w))
        assertEquals(BpbPanel.WORKER_SHA256, BpbPanel.sha256(w))
        assertTrue(BpbPanel.workerOk(w))
        assertFalse("one changed byte is refused", BpbPanel.workerOk(w.copyOf().also { it[100] = (it[100] + 1).toByte() }))
        assertFalse(BpbPanel.workerOk(null)); assertFalse(BpbPanel.workerOk(w.copyOf(w.size - 1)))
        assertEquals("v5.1.1", BpbPanel.VERSION); assertTrue(BpbPanel.WORKER_URL.endsWith("/bia-pain-bache/BPB-Worker-Panel/releases/download/v5.1.1/worker.js"))
        val files = Licenses.FILES.map { it.first }
        assertTrue(files.containsAll(listOf("BPB-Worker-Panel.LICENSE-GPL-3.0.txt", "BPB-Worker-Panel.NOTICE.md")))
        val lic = File(app, "src/main/assets/licenses")
        assertTrue(File(lic, "BPB-Worker-Panel.LICENSE-GPL-3.0.txt").readText().contains("GNU GENERAL PUBLIC LICENSE"))
        assertTrue(File(lic, "BPB-Worker-Panel.NOTICE.md").readText().contains(BpbPanel.WORKER_SHA256))
        assertTrue(File(lic, "SOURCES.md").readText().contains("BPB-Worker-Panel v5.1.1"))
        assertTrue("worker.js prefix-able: an ES module with a default export", String(w).contains("export{Bo as default}") && String(w).contains("EMBEDED_SETTINGS"))
    }

    @Test fun tokenLinkAndShape() {
        val u = java.net.URLDecoder.decode(BpbPanel.tokenUrl(), "UTF-8")
        assertTrue(u.startsWith("https://dash.cloudflare.com/profile/api-tokens?permissionGroupKeys=["))
        for (k in listOf("{\"key\":\"workers_scripts\",\"type\":\"edit\"}", "{\"key\":\"workers_kv_storage\",\"type\":\"edit\"}"))
            assertTrue("permission $k", u.contains(k))
        assertTrue(u.contains("&accountId=*&zoneId=all&name=RahVPN-BPB"))
        assertEquals("0.12.2 = Windows BpbPanel.Permissions (no account_settings, no user_details)", 2, BpbPanel.PERMISSIONS.size)
        assertFalse(u.contains("account_settings"))
        assertFalse("0.12.2: account-owned (cfut_) tokens cannot carry User Details", u.contains("user_details"))
        assertTrue(BpbPanel.tokenLooksOk("  " + "a".repeat(40) + "\n"))
        assertFalse(BpbPanel.tokenLooksOk("")); assertFalse(BpbPanel.tokenLooksOk("short")); assertFalse(BpbPanel.tokenLooksOk("a".repeat(20) + " b".repeat(10)))
        assertFalse(BpbPanel.tokenLooksOk("ت".repeat(40)))
    }

    @Test fun generators() {
        for (seed in 1L..200L) {
            val r = Random(seed)
            assertTrue(Regex("^rah-bpb-[a-z0-9]{8}$").matches(BpbPanel.workerName(r)))
            assertTrue(Regex("^rah[a-z0-9]{12}$").matches(BpbPanel.newSubdomain(r)))
            assertTrue(Regex("^[A-Za-z0-9!@$&*_\\-+;:,.]{16,32}$").matches(BpbPanel.trPass(r)))
            assertTrue(Regex("^[A-Za-z0-9_-]{16,32}$").matches(BpbPanel.securePath(r)))
            assertTrue(Regex("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$").matches(BpbPanel.vlUuid(r)))
            val p = BpbPanel.panelPassword(r)
            assertTrue(p, p.length == 14 && p.all { it in BpbPanel.ALNUM } && p.any { it.isUpperCase() } && p.any { it.isLowerCase() } && p.any { it.isDigit() })
            val j = BpbPanel.junk(r).split("\n")
            assertTrue(j.size in 50..150 && j.all { Regex("^let __v_[a-z0-9]{6}_\\d+ = \\d+;$").matches(it) })
        }
        val lens = (1L..300L).map { BpbPanel.trPass(Random(it)).length }.toSet()
        assertTrue("16..32 both ends reachable", 16 in lens && 32 in lens)
        assertTrue("junk 50..150 (varies)", (1L..400L).map { BpbPanel.junk(Random(it)).split("\n").size }.let { it.min() < 55 && it.max() > 145 })
    }

    @Test fun scriptMetadataMultipart() {
        val s = BpbPanel.Settings("acc1", "me@x.org", "tok\"en", "u-u-i-d", "tr:p", "Sp-_1", host)
        val json = BpbPanel.settingsJson(s)
        val m = MiniJson.parse(json) as Map<*, *>
        assertEquals("BPB-Wizard key order", listOf("accID", "accEmail", "apiToken", "vlUUID", "trPass", "securePath", "proxyIpMode", "proxyIPs", "prefixes", "fallback", "dohUrl", "mainDomain"), m.keys.toList())
        assertEquals("tok\"en", m["apiToken"]); assertEquals("proxyip", m["proxyIpMode"]); assertEquals(emptyList<Any>(), m["proxyIPs"]); assertEquals(host, m["mainDomain"])
        val script = BpbPanel.buildScript("me@x.org", "2026-12-22T19:00:00Z", "let __v_a_0 = 1;", s, "WORKER")
        assertEquals("// me@x.org\n// 2026-12-22T19:00:00Z\n// @ts-nocheck\nlet __v_a_0 = 1;\nconst EMBEDED_SETTINGS = $json;WORKER", script)
        val meta = MiniJson.parse(BpbPanel.metadata("kv9", "2026-12-22")) as Map<*, *>
        assertEquals("worker.js", meta["main_module"]); assertEquals("2026-12-22", meta["compatibility_date"]); assertEquals(listOf("nodejs_compat"), meta["compatibility_flags"])
        assertEquals(listOf(mapOf("type" to "kv_namespace", "name" to "kv", "namespace_id" to "kv9")), meta["bindings"])
        val mp = String(BpbPanel.multipart("BND", "{\"a\":1}", "SCRIPT"), Charsets.UTF_8)
        assertTrue(mp.startsWith("--BND\r\nContent-Disposition: form-data; name=\"metadata\"") && mp.contains("Content-Type: application/json\r\n\r\n{\"a\":1}\r\n"))
        assertTrue(mp.contains("--BND\r\nContent-Disposition: form-data; name=\"worker.js\"; filename=\"worker.js\"\r\nContent-Type: application/javascript+module\r\n\r\nSCRIPT\r\n--BND--\r\n"))
    }

    @Test fun cloudflareReplies() {
        val ok = BpbPanel.reply(200, "{\"success\":true,\"errors\":[],\"result\":{\"id\":\"x\"}}")
        assertTrue(ok.ok); assertEquals("x", (ok.result as Map<*, *>)["id"])
        val bad = BpbPanel.reply(403, "{\"success\":false,\"errors\":[{\"code\":10000,\"message\":\"Authentication error\"}],\"result\":null}")
        assertFalse(bad.ok); assertEquals("10000: Authentication error", bad.error)
        assertFalse("success=false with HTTP 200", BpbPanel.reply(200, "{\"success\":false,\"errors\":[]}").ok)
        assertFalse("HTTP 500 with success=true", BpbPanel.reply(500, "{\"success\":true}").ok)
        assertEquals("HTTP 502", BpbPanel.reply(502, "<html>").error)
        assertTrue(BpbPanel.reply(-1, null).error.contains("api.cloudflare.com"))
    }

    /** سرور جعلی API کلادفلر: پاسخ هر «METHOD path» (بدون query)، و همهٔ درخواست‌ها به ترتیب. */
    private class FakeCf(val routes: MutableMap<String, Pair<Int, String>>) : BpbCloud.Http {
        val calls = ArrayList<String>(); val bodies = HashMap<String, ByteArray>(); val types = HashMap<String, String?>(); val tokens = ArrayList<String?>()
        override fun call(method: String, url: String, token: String?, body: ByteArray?, contentType: String?): Pair<Int, String?> {
            val path = url.removePrefix(BpbPanel.API).substringBefore('?'); val k = "$method $path"
            calls.add(k); tokens.add(token); body?.let { bodies[k] = it }; types[k] = contentType
            return routes[k] ?: routes.entries.firstOrNull { (path.startsWith(it.key.substringAfter(' ')) || url.startsWith(it.key.substringAfter(' '))) && it.key.startsWith("$method ") }?.value ?: (404 to "{\"success\":false,\"errors\":[{\"code\":7003,\"message\":\"No route\"}]}")
        }
    }
    private fun okJson(result: String) = 200 to "{\"success\":true,\"errors\":[],\"messages\":[],\"result\":$result}"
    private val token = "T0k3n_" + "x".repeat(34)
    private fun goodVerify() = mutableMapOf(
        "GET /user/tokens/verify" to okJson("{\"id\":\"t\",\"status\":\"active\"}"),
        "GET /accounts" to okJson("[{\"id\":\"acc1\",\"name\":\"Me\"},{\"id\":\"acc2\",\"name\":\"Work\"}]"),
        "GET /user" to okJson("{\"id\":\"u\",\"email\":\"Me@Example.ORG\"}"))

    private val e9109 = 403 to "{\"success\":false,\"errors\":[{\"code\":9109,\"message\":\"Unauthorized\"}]}"
    /** کلادفلر جعلی مثل توکن حساب‌محور cfut_ (زنده، ۲۰۲۶-۱۲-۲۳): verify فعال، /accounts درست، ولی GET /user → 9109. */
    private fun cfutVerify() = goodVerify().apply { put("GET /user", e9109) }

    @Test fun emailShape() {
        for (ok in listOf("me@example.org", "  A.B+c@sub.example.co\n", "x@y.io")) assertTrue(ok, BpbPanel.emailOk(ok))
        for (bad in listOf(null, "", "   ", "me", "me@", "@example.org", "me@example", "me@example.", "me@.org", "me@@example.org", "a@b@c.org", "m e@example.org", "me@exa mple.org", "me\"@x.org"))
            assertFalse("$bad", BpbPanel.emailOk(bad))
        assertEquals("me@example.org", BpbPanel.normEmail("  Me@Example.ORG \n")); assertEquals("", BpbPanel.normEmail(null))
        assertEquals("ایمیل حساب Cloudflare را وارد کنید (کنار توکن؛ همان نام کاربری پنل BPB)", BpbPanel.EMAIL_MISSING)
        assertEquals("ایمیل حساب Cloudflare (نام کاربری پنل BPB)", BpbPanel.EMAIL_LABEL)
    }

    @Test fun verifyToken() {
        // 0.12.2: توکن cfut_ (GET /user → 9109) + ایمیل نوشته‌شده → پذیرفته؛ /user اصلاً خوانده نمی‌شود
        val f = FakeCf(cfutVerify())
        val v = BpbCloud.verify(f, "  $token\n", "  Me@Example.ORG ")
        assertNull(v.fail); assertEquals("me@example.org", v.value!!.email); assertFalse(v.value!!.prefilled); assertEquals(listOf("acc1", "acc2"), v.value!!.accounts.map { it.id })
        assertEquals(listOf("GET /user/tokens/verify", "GET /accounts"), f.calls)
        assertTrue("Bearer token trimmed", f.tokens.all { it == token })
        // ایمیل نوشته‌شده بر ایمیل /user مقدم است (حتی وقتی /user کار می‌کند)
        val typed = BpbCloud.verify(FakeCf(goodVerify()), token, "typed@mail.example")
        assertEquals("typed@mail.example", typed.value!!.email); assertFalse(typed.value!!.prefilled)
        // خانهٔ خالی + /user کار می‌کند → پر می‌شود
        val f1 = FakeCf(goodVerify()); val pre = BpbCloud.verify(f1, token, "  ")
        assertNull(pre.fail); assertEquals("me@example.org", pre.value!!.email); assertTrue(pre.value!!.prefilled)
        assertEquals(listOf("GET /user/tokens/verify", "GET /accounts", "GET /user"), f1.calls)
        // خانهٔ خالی + 9109 / بی‌ایمیل / null → خطای ایمیل (E141)، نه خطای دسترسی
        for (routes in listOf(cfutVerify(), goodVerify().apply { put("GET /user", okJson("{\"id\":\"u\"}")) }, goodVerify().apply { put("GET /user", okJson("{\"id\":\"u\",\"email\":\"broken\"}")) })) {
            for (em in listOf<String?>(null, "", " \n")) {
                val miss = BpbCloud.verify(FakeCf(routes), token, em)
                assertNull(miss.value); assertEquals(BpbPanel.ACCOUNT_BAD, miss.fail!!.code); assertEquals(BpbPanel.EMAIL_MISSING, miss.fail!!.detail)
                assertFalse(miss.fail!!.detail.contains("User Details"))
            }
        }
        // ایمیل نادرست → E141 پیش از هر درخواست شبکه
        for (bad in listOf("me", "me@example", "@example.org", "me@exa mple.org")) {
            val fb = FakeCf(goodVerify()); val r = BpbCloud.verify(fb, token, bad)
            assertNull("$bad", r.value); assertEquals(BpbPanel.ACCOUNT_BAD, r.fail!!.code); assertTrue(r.fail!!.detail.startsWith("ایمیل حساب Cloudflare را وارد کنید"))
            assertTrue("$bad never sent", fb.calls.isEmpty())
        }
        val inactive = BpbCloud.verify(FakeCf(goodVerify().apply { put("GET /user/tokens/verify", okJson("{\"status\":\"disabled\"}")) }), token, "me@example.org")
        assertEquals(BpbPanel.TOKEN_BAD, inactive.fail!!.code)
        val rejected = BpbCloud.verify(FakeCf(goodVerify().apply { put("GET /user/tokens/verify", 401 to "{\"success\":false,\"errors\":[{\"code\":1000,\"message\":\"Invalid API Token\"}]}") }), token, "me@example.org")
        assertEquals(BpbPanel.TOKEN_BAD, rejected.fail!!.code); assertTrue(rejected.fail!!.detail.contains("Invalid API Token"))
        val noAcc = BpbCloud.verify(FakeCf(goodVerify().apply { put("GET /accounts", okJson("[]")) }), token, "me@example.org")
        assertEquals(BpbPanel.ACCOUNT_BAD, noAcc.fail!!.code); assertEquals("این توکن به هیچ حساب کلادفلری دسترسی ندارد", noAcc.fail!!.detail)
        val f2 = FakeCf(goodVerify()); val junk = BpbCloud.verify(f2, "bad token", "me@example.org")
        assertEquals(BpbPanel.TOKEN_BAD, junk.fail!!.code); assertTrue("never sent", f2.calls.isEmpty())
        assertNull(BpbCloud.userEmail(FakeCf(cfutVerify()), token)); assertEquals("me@example.org", BpbCloud.userEmail(FakeCf(goodVerify()), token))
    }

    private val worker by lazy { File(app, "src/main/assets/" + BpbPanel.WORKER_ASSET).readBytes() }
    private fun deployRoutes() = mutableMapOf(
        "GET /accounts/acc1/workers/subdomain" to okJson("{\"subdomain\":\"rahxyz\"}"),
        "POST /accounts/acc1/storage/kv/namespaces" to okJson("{\"id\":\"kv123\",\"title\":\"t\"}"),
        "PUT /accounts/acc1/workers/scripts/" to okJson("{\"id\":\"w\"}"),
        "POST /accounts/acc1/workers/scripts/" to okJson("{\"enabled\":true}"),
        "PUT /accounts/acc1/storage/kv/namespaces/kv123/values/pwd" to okJson("null"))

    @Test fun deployPanel() {
        val f = FakeCf(deployRoutes()); val steps = ArrayList<String>()
        val r = BpbCloud.deploy(f, token, "acc1", "me@example.org", worker, Random(7), 1_797_969_000_000L) { steps.add(it) }
        assertNull(r.fail?.toString(), r.fail)
        val p = r.value!!
        assertTrue(Regex("^rah-bpb-[a-z0-9]{8}$").matches(p.name)); assertEquals("${p.name}.rahxyz.workers.dev", p.host)
        assertEquals("https://${p.host}/${p.path}/panel", p.panelUrl); assertEquals("https://${p.host}/${p.path}/sub/raw?app=xray", p.subUrl)
        assertEquals("kv123", p.kv); assertEquals("me@example.org", p.email); assertEquals("acc1", p.account)
        val n = p.name
        assertEquals(listOf("GET /accounts/acc1/workers/subdomain", "POST /accounts/acc1/storage/kv/namespaces", "PUT /accounts/acc1/workers/scripts/$n",
            "POST /accounts/acc1/workers/scripts/$n/subdomain", "PUT /accounts/acc1/storage/kv/namespaces/kv123/values/pwd"), f.calls)
        assertEquals(listOf("زیردامنهٔ workers.dev", "فضای KV", "بارگذاری اسکریپت", "فعال کردن workers.dev", "رمز پنل"), steps)
        assertEquals("{\"title\":\"$n-kv\"}", String(f.bodies["POST /accounts/acc1/storage/kv/namespaces"]!!))
        assertEquals("{\"enabled\":true}", String(f.bodies["POST /accounts/acc1/workers/scripts/$n/subdomain"]!!))
        assertEquals("panel password is the KV «pwd»", p.password, String(f.bodies["PUT /accounts/acc1/storage/kv/namespaces/kv123/values/pwd"]!!))
        val up = String(f.bodies["PUT /accounts/acc1/workers/scripts/$n"]!!, Charsets.UTF_8)
        assertTrue(f.types["PUT /accounts/acc1/workers/scripts/$n"]!!.startsWith("multipart/form-data; boundary=----RahVPN"))
        assertTrue("metadata with KV binding", up.contains("\"bindings\":[{\"type\":\"kv_namespace\",\"name\":\"kv\",\"namespace_id\":\"kv123\"}]") && up.contains("\"compatibility_date\":\"2026-12-22\""))
        val sj = up.substringAfter("const EMBEDED_SETTINGS = ").substringBefore(";Object.assign(globalThis")
        val m = MiniJson.parse(sj) as Map<*, *>
        assertEquals(token, m["apiToken"]); assertEquals("acc1", m["accID"]); assertEquals("me@example.org", m["accEmail"]); assertEquals(p.host, m["mainDomain"]); assertEquals(p.path, m["securePath"])
        assertEquals("0.12.2 pro: panel keeps vlUUID (builder)", m["vlUUID"], p.uuid); assertEquals("…and trPass", m["trPass"], p.trPass); assertTrue(p.uuid.length == 36 && p.trPass.length >= 16)
        assertTrue("unmodified worker follows the settings", up.contains(";" + String(worker, Charsets.UTF_8) + "\r\n--"))
        assertTrue(up.contains("// me@example.org\n// 2026-12-22T") && up.contains("\n// @ts-nocheck\nlet __v_"))
        // no workers.dev subdomain yet → one is created
        val f2 = FakeCf(deployRoutes().apply { put("GET /accounts/acc1/workers/subdomain", 404 to "{\"success\":false,\"errors\":[{\"code\":10007,\"message\":\"not found\"}]}")
            put("PUT /accounts/acc1/workers/subdomain", okJson("{\"subdomain\":\"rahnew\"}")) })
        val r2 = BpbCloud.deploy(f2, token, "acc1", "me@example.org", worker, Random(8))
        assertTrue(r2.value!!.host.endsWith(".rahnew.workers.dev"))
        assertTrue(Regex("^\\{\"subdomain\":\"rah[a-z0-9]{12}\"\\}$").matches(String(f2.bodies["PUT /accounts/acc1/workers/subdomain"]!!)))
        // every failing step → E142 with the step and Cloudflare's message, and nothing after it
        for ((k, step) in listOf("POST /accounts/acc1/storage/kv/namespaces" to "فضای KV", "PUT /accounts/acc1/workers/scripts/" to "بارگذاری اسکریپت",
                "POST /accounts/acc1/workers/scripts/" to "فعال کردن workers.dev", "PUT /accounts/acc1/storage/kv/namespaces/kv123/values/pwd" to "رمز پنل")) {
            val fx = FakeCf(deployRoutes().apply { put(k, 400 to "{\"success\":false,\"errors\":[{\"code\":10021,\"message\":\"boom\"}]}") })
            val rx = BpbCloud.deploy(fx, token, "acc1", "me@example.org", worker, Random(9))
            assertNull(rx.value); assertEquals(BpbPanel.DEPLOY_FAILED, rx.fail!!.code); assertEquals("$step: 10021: boom", rx.fail!!.detail)
        }
        val fs = FakeCf(deployRoutes().apply { put("GET /accounts/acc1/workers/subdomain", okJson("{\"subdomain\":\"\"}")); put("PUT /accounts/acc1/workers/subdomain", 409 to "{\"success\":false,\"errors\":[{\"code\":10036,\"message\":\"taken\"}]}") })
        assertEquals("زیردامنهٔ workers.dev: 10036: taken", BpbCloud.deploy(fs, token, "acc1", "e@x", worker, Random(1)).fail!!.detail)
        // a different worker.js is never uploaded
        val fw = FakeCf(deployRoutes())
        val rw = BpbCloud.deploy(fw, token, "acc1", "e@x", "console.log(1)".toByteArray(), Random(1))
        assertEquals(BpbPanel.DEPLOY_FAILED, rw.fail!!.code); assertTrue(fw.calls.isEmpty())
        // saved panel round-trip (prefs keys bpb.panel.*)
        val prefs = p.toMap().mapKeys { BpbPanel.PANEL_PREFIX + it.key }
        assertEquals(BpbPanel.PANEL_KEYS.map { BpbPanel.PANEL_PREFIX + it }.toSet(), prefs.keys)
        val back = BpbPanel.Panel.from { prefs[it] }!!
        assertEquals(p.panelUrl, back.panelUrl); assertEquals(p.password, back.password)
        assertNull(BpbPanel.Panel.from { null })
    }

    @Test fun subscriptionAndSavedConfigs() {
        val b64 = Base64.getEncoder().encodeToString("$v1\n$v2\n$t1\n".toByteArray())
        val f = FakeCf(mutableMapOf("GET https://$host/p/sub/raw" to (200 to b64)))
        val r = BpbCloud.fetchSub(f, "https://$host/p/sub/raw?app=xray")
        assertEquals(b64, r.value); assertNull("no Cloudflare token sent to the panel", f.tokens.single())
        assertEquals(BpbPanel.SUB_FAILED, BpbCloud.fetchSub(FakeCf(mutableMapOf()), "https://$host/p/sub/raw").fail!!.code)
        assertEquals(BpbPanel.SUB_FAILED, BpbCloud.fetchSub(FakeCf(mutableMapOf("GET https://$host/x" to (200 to "<html>hello</html>"))), "https://$host/x").fail!!.code)
        assertEquals(BpbPanel.SUB_FAILED, BpbCloud.fetchSub(FakeCf(mutableMapOf()), "ftp://x").fail!!.code)
        val down = object : BpbCloud.Http { override fun call(method: String, url: String, token: String?, body: ByteArray?, contentType: String?) = -1 to null }
        assertTrue(BpbCloud.fetchSub(down, "https://$host/p").fail!!.detail.contains("۱ تا ۵ دقیقه"))

        val m1 = BpbConfigs.merge(null, b64)
        assertEquals(3, m1.added); assertEquals(3, m1.total); assertEquals("3 کانفیگ تازه اضافه شد (مجموع 3)", BpbConfigs.addedText(m1))
        val m2 = BpbConfigs.merge(m1.stored, "$v1\nhy2://x@y:1\nnot a link\n" + v2.replace("#", "#renamed-"))
        assertEquals("duplicates (also renamed) and unsupported lines ignored", 0, m2.added); assertEquals(3, m2.total)
        val ss = "ss://" + Base64.getEncoder().encodeToString("aes-128-gcm:pw".toByteArray()) + "@9.9.9.9:8388#s"
        val m3 = BpbConfigs.merge(m2.stored, ss)
        assertEquals(1, m3.added); assertEquals(4, m3.total); assertEquals(4, BpbConfigs.count(m3.stored)); assertEquals(4, m3.stored.lines().size)
        assertEquals(0, BpbConfigs.count("")); assertEquals(0, BpbConfigs.merge("", "nothing").total)
        // 0.12.2 (Windows AddConfigs): the same server (ServerKey = no #name, no path=) replaces its old link IN PLACE; BPB gives new random paths each fetch
        val real = BpbConfigs.merge(m3.stored, "$r1\n$r2")
        assertEquals(6, real.total); assertEquals(2, real.added)
        val again = BpbConfigs.merge(real.stored, "$r1\n" + r2.replace("nYFL6m9OCz923VrcU", "QQQQ") + "\n" + r1.replace("#", "#x"))
        assertEquals("new path / new name = same server → replaced, not added", 6, again.total); assertEquals(0, again.added)
        assertTrue(again.stored.contains("QQQQ")); assertFalse(again.stored.contains("nYFL6m9OCz923VrcU"))
        assertEquals("order kept", BpbConfigs.links(real.stored).map { BpbChoice.serverKey(it.raw) }, BpbConfigs.links(again.stored).map { BpbChoice.serverKey(it.raw) })
        assertEquals("empty answer keeps the old ones", 6, BpbConfigs.merge(real.stored, "").total)
        assertEquals("کانفیگ تازه‌ای پیدا نشد (مجموع 6)", BpbConfigs.addedText(again))
        assertNull(BpbConfigs.hostOf("not a url ::"))
        out("bpb-engine-real.json", FreeConfig.engineConfig(BpbConfigs.links(real.stored), BpbPanel.ENGINE_PORT, 0, true))
        // the engine config for these links must load in real xray (CI)
        val links = BpbConfigs.links(m3.stored)
        out("bpb-engine.json", FreeConfig.engineConfig(links, BpbPanel.ENGINE_PORT, 0, true))
        assertTrue(FreeConfig.engineConfig(links, BpbPanel.ENGINE_PORT).contains("\"port\": ${BpbPanel.ENGINE_PORT}") || FreeConfig.engineConfig(links, BpbPanel.ENGINE_PORT).contains("\"port\":${BpbPanel.ENGINE_PORT}"))
    }

    @Test fun sectionsAndSwipe() {
        assertFalse("default OFF", ProSections.DEFAULT)
        assertEquals(listOf(0, 1, 2), ProSections.pages(false)); assertEquals(listOf(0, 1, 2, 3), ProSections.pages(true))
        assertEquals("OFF = the ten 0.12.0 modes", 10, ProSections.modeCount(false)); assertEquals(11, ProSections.modeCount(true))
        assertEquals("saved BPB with OFF → Auto", 0, ProSections.modeIndex(Mode.Bpb.ordinal, false)); assertEquals(Mode.Auto, ProSections.mode(10, false))
        assertEquals(Mode.Bpb, ProSections.mode(10, true)); assertEquals(Mode.Free, ProSections.mode(9, false)); assertEquals(0, ProSections.modeIndex(-1, true)); assertEquals(0, ProSections.modeIndex(11, true))
        assertEquals(ProSections.HOME, ProSections.page(3, false)); assertEquals(ProSections.PANELS, ProSections.page(3, true)); assertEquals(2, ProSections.page(2, false))
        val H = ProSections.HOME; val P = ProSections.PANELS
        assertEquals("OFF: no swipe", H, ProSections.swipe(false, H, 400f, 0f, 100f))
        assertEquals("RTL: finger right → «پنل‌ها»", P, ProSections.swipe(true, H, 400f, 10f, 100f))
        assertEquals("finger left → «اتصال»", H, ProSections.swipe(true, P, -400f, 10f, 100f))
        assertEquals(P, ProSections.swipe(true, P, 400f, 0f, 100f)); assertEquals(H, ProSections.swipe(true, H, -400f, 0f, 100f))
        assertEquals("too short", H, ProSections.swipe(true, H, 99f, 0f, 100f))
        assertEquals("mostly vertical (scroll)", H, ProSections.swipe(true, H, 300f, 250f, 100f))
        assertEquals("log/settings pages never swipe", 1, ProSections.swipe(true, 1, 400f, 0f, 100f))
    }

    @Test fun bpbModeIsManualOnly() {
        assertEquals("Bpb appended after Free", listOf("Free", "Bpb"), Mode.values().map { it.name }.takeLast(2)); assertEquals(10, Mode.Bpb.ordinal)
        val s = Plan.specs(Mode.Bpb, true, null)
        assertEquals(1, s.size); assertEquals(Spec.Kind.Xray, s[0].kind); assertEquals("bpb", s[0].name); assertEquals(10898, s[0].port); assertEquals(BpbPanel.ENGINE_PORT, s[0].port)
        assertTrue("non-Iranian exit only", s[0].foreign); assertFalse(s[0].freeBranch)
        for (m in Mode.values().filter { it != Mode.Bpb }) for (v6 in listOf(true, false))
            assertFalse("never in $m", Plan.specs(m, v6, null).any { it.name == "bpb" || it.port == BpbPanel.ENGINE_PORT })
        assertTrue("own port", BpbPanel.ENGINE_PORT != FreeConfig.ENGINE_PORT)
        assertEquals("TUN check = Psiphon rule", 60_000L, VerifyRule.windowMs(false, false, true))
    }

    private class OwnIo(override val dir: File, val reach: (String) -> Int = { 20 }, val probeOf: (Int) -> Pair<Int, String?>) : FreeConfigScan.Io {
        var gets = 0; var starts = 0
        override fun get(url: String, timeoutMs: Int, stop: () -> Boolean): String? { gets++; return null }
        override fun handshake(host: String, port: Int, sni: String?, timeoutMs: Int, stop: () -> Boolean) = reach(host)
        override fun startXray(cfg: File, log: String): AutoCloseable { starts++; return AutoCloseable { } }
        override fun probe(port: Int, timeoutMs: Int, stop: () -> Boolean) = probeOf(port - FreeConfig.SCAN_BASE_PORT)
        override fun download(port: Int, ms: Int, stop: () -> Boolean) = 256_000L to 500
    }
    private fun tmp() = createTempFile("bpb", "").let { it.delete(); it.mkdirs(); it }
    private fun own(links: List<FreeConfig.Link>) = FreeConfigScan.Own(links, BpbPanel.MODE_TITLE, Err.BpbNoConfigs, Err.BpbNoneWorked, Err.BpbNoneWorked)
    private fun saved(n: Int) = BpbConfigs.links((1..n).joinToString("\n") { "ss://" + Base64.getEncoder().encodeToString("aes-128-gcm:p$it".toByteArray()) + "@b$it.example:$it#b$it" })

    @Test fun pickSavedConfigs() {
        val io = OwnIo(tmp(), probeOf = { i -> (100 * (i + 1)) to "NL" })
        val o = FreeConfigScan.pick(io, "DE", FreeConfig.budgetFor(10, 0, false), own(saved(6))) { false }
        assertNull(o.why); assertEquals("no public list fetched", 0, io.gets)
        assertTrue("any non-Iranian exit (country ignored), best + backups", o.ranked.size >= 4 && o.exitLoc == "NL")
        assertTrue(o.lines.first() == "کانفیگ‌های BPB: 6 کانفیگ ذخیره‌شده")
        val empty = FreeConfigScan.pick(OwnIo(tmp(), probeOf = { 100 to "NL" }), "", FreeConfig.budgetFor(10, 0, false), own(emptyList())) { false }
        assertTrue(empty.why!!.startsWith("E144|"))
        val unreached = FreeConfigScan.pick(OwnIo(tmp(), reach = { -1 }, probeOf = { 100 to "NL" }), "", FreeConfig.budgetFor(10, 0, false), own(saved(3))) { false }
        assertTrue(unreached.why!!.startsWith("E145|"))
        val iran = FreeConfigScan.pick(OwnIo(tmp(), probeOf = { 100 to "IR" }), "", FreeConfig.budgetFor(10, 0, false), own(saved(3))) { false }
        assertTrue("an Iranian exit is not accepted", iran.why!!.startsWith("E145|") && iran.ranked.isEmpty())
        val dead = FreeConfigScan.pick(OwnIo(tmp(), probeOf = { -1 to null }), "", FreeConfig.budgetFor(10, 0, false), own(saved(3))) { false }
        assertTrue(dead.why!!.startsWith("E145|"))
    }

    @Test fun errorCodes() {
        assertEquals(listOf("E140", "E141", "E142", "E143", "E144", "E145"), listOf(Err.BpbTokenBad, Err.BpbAccountBad, Err.BpbDeployFailed, Err.BpbSubFailed, Err.BpbNoConfigs, Err.BpbNoneWorked))
        assertEquals("توکن کلادفلر پذیرفته نشد", Err.title("E140")); assertEquals("ساخت پنل BPB ناموفق", Err.title("E142"))
        assertEquals("هیچ کانفیگ BPB ذخیره نشده", Err.title("E144")); assertEquals("هیچ کانفیگ BPB جواب نداد", Err.title("E145"))
        for (c in 140..145) assertTrue("E$c titled", Err.title("E$c") != "خطا")
        assertEquals("[E142] ساخت پنل BPB ناموفق — رمز پنل: x", BpbCloud.Fail("E142", "رمز پنل: x").toString())
    }

    @Test fun wiring() {
        val m = src("MainActivity.kt"); val s = src("RahVpnService.kt"); val e = src("Engines.kt")
        assertTrue("switch default OFF", m.contains("getBoolean(BpbPanel.PRO_KEY, ProSections.DEFAULT)") && s.contains("getBoolean(BpbPanel.PRO_KEY, ProSections.DEFAULT)"))
        assertTrue("settings row", m.contains("\n        row(ProSections.SWITCH_TITLE, ProSections.SWITCH_HINT) { setPro(!pro)"))
        assertEquals("گزینه‌های حرفه‌ای", ProSections.SWITCH_TITLE); assertEquals("بخش «پنل‌ها» و حالت «کانفیگ‌های BPB» (پیش‌فرض: خاموش)", ProSections.SWITCH_HINT)
        assertEquals("پنل‌ها", ProSections.PANELS_TAB); assertEquals("اتصال", ProSections.HOME_TAB); assertEquals("کانفیگ‌های BPB", BpbPanel.MODE_TITLE)
        assertTrue("saved mode respects the switch", m.contains("modeIdx = ProSections.modeIndex(App.prefs(this).getInt(\"mode\", 0), pro)") && m.contains("modeIdx = i.coerceIn(0, ProSections.modeCount(pro) - 1)"))
        assertTrue("service falls back to Auto", s.contains("val mode = ProSections.mode(intent.getIntExtra(EXTRA_MODE"))
        assertTrue("BPB chip hidden when OFF", m.contains("if (i >= ProSections.modeCount(false)) visibility = if (pro) View.VISIBLE else View.GONE"))
        assertTrue("BPB chip + mode name", m.contains("arrayOf(Glyph.Bpb to BpbPanel.MODE_TITLE)") && m.contains("\"کانفیگ‌های BPB (پنل خودتان روی کلادفلر)\")"))
        assertTrue("swipe + section icons", m.contains("val to = ProSections.swipe(pro, tab, dx, dy, minPx); if (to != tab) show(to)") && m.contains("setOnClickListener { show(target) }"))
        assertTrue("section bar only with pro", m.contains("sectionBar.visibility = if (pro && (i == ProSections.HOME || i == ProSections.PANELS)) View.VISIBLE else View.GONE"))
        assertTrue("panels page shown only with pro", m.contains("val i = ProSections.page(i0, pro)"))
        for (t in listOf("توکن API کلادفلر", "ساخت توکن در کلادفلر", "بررسی توکن", "حساب کلادفلر پذیرفته شد: \$email", "حذف توکن", "\"ساخت پنل BPB\"", "در حال ساخت پنل BPB… (\$s)",
                "پنل BPB ساخته شد", "نشانی پنل", "نام کاربری", "رمز پنل", "نشانی اشتراک", "\"کپی\"", "باز کردن پنل", "افزودن کانفیگ BPB", "دریافت از پنل", "چسباندن کانفیگ",
                "پاک کردن همهٔ کانفیگ‌های BPB", "line(t, BpbPanel.TOKEN_HINT)"))
            assertTrue("UI string $t", m.contains(t))
        assertFalse("0.12.2: no User Details in the help text", m.contains("User Details"))
        assertEquals("توکن با دسترسی Workers Scripts و Workers KV (ویرایش)؛ ایمیل حساب کلادفلر را هم کنار توکن وارد کنید", BpbPanel.TOKEN_HINT)
        assertFalse("no Account Settings in the help text (Windows)", m.contains("Account Settings") || BpbPanel.TOKEN_HINT.contains("Account Settings"))
        assertTrue("email field next to the token, typed email sent to verify", m.contains("hint = BpbPanel.EMAIL_HINT") && m.contains("line(t, BpbPanel.EMAIL_LABEL)") &&
            m.contains("verifyToken(e.text.toString(), em.text.toString())") && m.contains("BpbCloud.verify(NetHttp(proxyPort()), token, rawEmail)"))
        assertTrue("email stored as cf.email (= BPB panel username)", m.contains("putString(BpbPanel.EMAIL_KEY, v.email)") && BpbPanel.EMAIL_KEY == "cf.email")
        assertTrue(BpbPanel.TOKEN_NOTE == "توکن کلادفلر داخل اسکریپت پنل ذخیره می‌شود (روش خود BPB)" && m.contains("BpbPanel.TOKEN_NOTE"))
        assertTrue("deploy uses the bundled pinned worker", m.contains("assets.open(BpbPanel.WORKER_ASSET)") && m.contains("BpbCloud.deploy(NetHttp("))
        assertTrue("panel saved under bpb.panel.*", m.contains("putString(BpbPanel.PANEL_PREFIX + k, v)"))
        assertTrue("configs saved", m.contains("putString(BpbPanel.CONFIGS_KEY, m.stored)"))
        assertTrue("mode note + connecting text", m.contains("modeNote.text = BpbPanel.MODE_NOTE") && s.contains("else if (mode == Mode.Bpb) BpbPanel.CONNECTING"))
        assertTrue("engine: own links, own folder, any non-IR exit", e.contains("val own = if (bpb) FreeConfigScan.Own(BpbConfigs.links(bpbLinks)") && e.contains("cc, budget, own) { cancelled }") && e.contains("if (bpb) \"id/bpb\" else \"id/free\"") && e.contains("val cc = if (bpb) \"\" else FreeConfig.country(freeCountry)"))
        assertTrue("race loads the saved configs only for BPB", e.contains("bpbLinks = if (mode == Mode.Bpb) App.prefs(ctx).getString(BpbPanel.CONFIGS_KEY, \"\")"))
        assertTrue("candidate title", e.contains("bpb -> BpbPanel.MODE_TITLE"))
        assertTrue("connected → API / subscription through the tunnel's SOCKS", m.contains("if (State.status == State.S.On) State.socksPort else null"))
    }
}
