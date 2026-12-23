package com.rahvpn.app

import java.net.URLEncoder
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Random
import java.util.UUID

/**
 * 0.12.2 (درخواست مالک ۲۰۲۶-۱۲-۲۲، «Shared decisions» در docs/HANDOFF-pro-panels-0.12.2.md): «گزینه‌های حرفه‌ای» → بخش «پنل‌ها».
 * پنل BPB (bia-pain-bache/BPB-Worker-Panel v5.1.1، GPL-3.0 — assets/licenses/BPB-Worker-Panel.*) با توکن API کلادفلر خود کاربر روی
 * حساب خودش ساخته می‌شود (مثل BPB-Wizard v3: تنظیمات به شکل پیشوند `const EMBEDED_SETTINGS = …;` در اسکریپت)، و حالت دستی
 * «کانفیگ‌های BPB» کانفیگ‌های همان پنل (یا چسبانده‌شده) را با انتخاب مرحله‌ای «کانفیگ رایگان» وصل می‌کند.
 * منطق محض (بدون شبکه و دیسک) — آزمون BpbPanelTest؛ شبکهٔ واقعی فقط در [NetHttp].
 */
object BpbPanel {
    // ── کدهای خطا (ترتیب E134–E139 ویندوز) ──
    const val TOKEN_BAD = "E140"; const val ACCOUNT_BAD = "E141"; const val DEPLOY_FAILED = "E142"
    const val SUB_FAILED = "E143"; const val NO_CONFIGS = "E144"; const val NONE_WORKED = "E145"

    // ── پین BPB ──
    const val REPO = "bia-pain-bache/BPB-Worker-Panel"; const val VERSION = "v5.1.1"
    const val WORKER_ASSET = "bpb/worker.js"; const val WORKER_SIZE = 404293L
    const val WORKER_SHA256 = "5f411c31573542a609d5172a3d2230cd8c84e709166e68dfe7211504d7634598"
    const val WORKER_URL = "https://github.com/$REPO/releases/download/$VERSION/worker.js"

    // ── تنظیمات (SharedPreferences «rah») ──
    const val PRO_KEY = "pro.enabled"
    const val CONFIGS_KEY = "bpb.configs"
    const val TOKEN_KEY = "cf.token"; const val ACCOUNT_KEY = "cf.account"; const val EMAIL_KEY = "cf.email"
    const val PANEL_PREFIX = "bpb.panel."
    val PANEL_KEYS = listOf("name", "account", "email", "host", "path", "password", "kv", "created", "uuid", "trpass")

    /** پورت SOCKS موتور xray حالت «کانفیگ‌های BPB» (جدا از کانفیگ رایگان 10890). */
    const val ENGINE_PORT = 10898
    const val MODE_TITLE = "کانفیگ‌های BPB"
    const val MODE_NOTE = "کانفیگ‌های پنل BPB خودتان (روی حساب کلادفلر شما)؛ مستقیم نیست."
    const val CONNECTING = "کانفیگ‌های BPB: آزمون کانفیگ‌های پنل شما…"
    const val TOKEN_NOTE = "توکن کلادفلر داخل اسکریپت پنل ذخیره می‌شود (روش خود BPB)"

    /** 0.12.2 (BpbPanel.MinScanSec / ScanFloor ویندوز): انتخاب BPB دست‌کم ۱۵ ثانیه «زمان اسکن» / «مهلت اتصال» دارد؛ ۰ / منفی دست نمی‌خورد. */
    const val MIN_SCAN_SEC = 15
    /** 0.12.2 (BpbPanel.ProbeTries ویندوز): تلاش‌های مرحلهٔ ۲ برای هر کانفیگ BPB (کانفیگ رایگان ۳). */
    const val PROBE_TRIES = 6
    /** 0.12.2 (WorkerLoc ویندوز): فقط 204 غیرکلادفلری جواب داد = خروجی خود Worker روی کلادفلر (Proxy IP پنل کند / مرده). */
    const val WORKER_LOC = "CF"
    /** 0.12.2 (ChosenMisses / ChosenWaitSec ویندوز): کانفیگ انتخاب‌شده بعد از این‌قدر بررسی بی‌جواب و دست‌کم این‌قدر ثانیه → E145. */
    const val CHOSEN_MISSES = 3; const val CHOSEN_WAIT_SEC = 25
    const val PROXY_IP_SLOW = "⚠ کانفیگ BPB وصل است ولی سایت‌های پشت کلادفلر از راه Proxy IP پنل جواب ندادند؛ در «پنل‌ها» → «تنظیمات پنل BPB» → Proxy IP دیگری بگذارید"
    fun scanFloor(sec: Int) = if (sec > 0) maxOf(sec, MIN_SCAN_SEC) else sec
    /** 0.12.2 (BpbPanel.ScanWhy ویندوز): توضیح E144 / E145 از «کد|توضیح» FreeConfigScan به زبان BPB (هرگز «کانفیگ رایگان»). */
    fun scanWhy(why: String?): String {
        val p = (why ?: "").split('|', limit = 2); val d = p.getOrNull(1)?.trim() ?: ""
        if (p[0] == NO_CONFIGS) return if (d != "" && !d.contains("رایگان")) d else "کانفیگ BPB معتبری ذخیره نشده"
        if (d != "" && !d.contains("رایگان")) return d
        return "هیچ کانفیگ BPB از داخل Xray درخواست واقعی را در مهلت جواب نداد"
    }

    // ── توکن ──
    const val API = "https://api.cloudflare.com/client/v4"
    /**
     * دسترسی‌های لازم: Workers Scripts و Workers KV (ویرایش)؛ مثل ویندوز بدون Account Settings (‏/accounts برای توکن حساب‌محور بدون آن هم کار می‌کند). 0.12.2 (تصمیم مالک ۲۰۲۶-۱۲-۲۳): بدون User Details —
     * توکن‌های حساب‌محور کلادفلر (cfut_…) آن را نمی‌گیرند و GET /user با 9109 رد می‌شود؛ ایمیل را کاربر کنار توکن می‌نویسد.
     */
    val PERMISSIONS = listOf("workers_scripts" to "edit", "workers_kv_storage" to "edit")
    fun tokenUrl(): String {
        val perms = PERMISSIONS.joinToString(",", "[", "]") { (k, t) -> "{\"key\":\"$k\",\"type\":\"$t\"}" }
        fun e(s: String) = URLEncoder.encode(s, "UTF-8")
        return "https://dash.cloudflare.com/profile/api-tokens?permissionGroupKeys=${e(perms)}&accountId=${e("*")}&zoneId=all&name=RahVPN-BPB"
    }
    /** توکن ظاهراً درست؟ (فقط نویسه‌های قابل چاپ ASCII بدون فاصله، ۲۰ تا ۲۰۰ نویسه) — توکن خراب هرگز به شبکه نمی‌رود. */
    fun tokenLooksOk(t: String?): Boolean { val s = t?.trim() ?: return false; return s.length in 20..200 && s.all { it in '!'..'~' } }

    // ── ایمیل (0.12.2: کاربر کنار توکن می‌نویسد؛ BPB v5.1.1 آن را فقط نام کاربری ورود پنل می‌کند) ──
    const val EMAIL_HINT = "ایمیل حساب Cloudflare"
    const val EMAIL_LABEL = "ایمیل حساب Cloudflare (نام کاربری پنل BPB)"
    const val EMAIL_MISSING = "ایمیل حساب Cloudflare را وارد کنید (کنار توکن؛ همان نام کاربری پنل BPB)"
    const val TOKEN_HINT = "توکن با دسترسی Workers Scripts و Workers KV (ویرایش)؛ ایمیل حساب کلادفلر را هم کنار توکن وارد کنید"
    /** ایمیل‌مانند؟ چیزی پیش از @، و بعد از @ نقطه‌ای که پس از آن هم چیزی هست؛ بدون فاصله و نویسهٔ کنترلی، حداکثر ۲۵۴ نویسه. */
    fun emailOk(e: String?): Boolean {
        val s = e?.trim() ?: return false
        val at = s.indexOf('@'); val dot = s.lastIndexOf('.')
        return s.length <= 254 && at > 0 && at == s.lastIndexOf('@') && dot > at + 1 && dot < s.length - 1 && s.none { it <= ' ' || it == '"' || it == '\\' }
    }
    fun normEmail(e: String?) = e?.trim()?.lowercase().orEmpty()

    // ── سازنده‌ها ──
    const val LOWER_DIGITS = "abcdefghijklmnopqrstuvwxyz0123456789"
    const val ALNUM = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789"
    const val TR_CHARS = ALNUM + "!@\$&*_-+;:,."
    const val PATH_CHARS = ALNUM + "-_"
    fun rand(r: Random, chars: String, min: Int, max: Int = min): String {
        val n = min + if (max > min) r.nextInt(max - min + 1) else 0
        return String(CharArray(n) { chars[r.nextInt(chars.length)] })
    }
    fun workerName(r: Random) = "rah-bpb-" + rand(r, LOWER_DIGITS, 8)
    fun newSubdomain(r: Random) = "rah" + rand(r, LOWER_DIGITS, 12)
    fun trPass(r: Random) = rand(r, TR_CHARS, 16, 32)
    fun securePath(r: Random) = rand(r, PATH_CHARS, 16, 32)
    fun vlUuid(r: Random): String { val b = ByteArray(16).also { r.nextBytes(it) }
        b[6] = (b[6].toInt() and 0x0f or 0x40).toByte(); b[8] = (b[8].toInt() and 0x3f or 0x80).toByte()
        val h = b.joinToString("") { "%02x".format(it) }
        return "${h.substring(0, 8)}-${h.substring(8, 12)}-${h.substring(12, 16)}-${h.substring(16, 20)}-${h.substring(20)}" }
    /** رمز پنل: ۱۴ نویسهٔ A-Za-z0-9 با دست‌کم یک حرف بزرگ، یک حرف کوچک و یک رقم. */
    fun panelPassword(r: Random): String {
        while (true) { val p = rand(r, ALNUM, 14); if (p.any { it.isUpperCase() } && p.any { it.isLowerCase() } && p.any { it.isDigit() }) return p }
    }
    /** ۵۰ تا ۱۵۰ خط متغیر بی‌اثر (مثل BPB-Wizard، تا هش اسکریپت هر پنل فرق کند). */
    fun junk(r: Random): String { val n = 50 + r.nextInt(101); val tag = rand(r, LOWER_DIGITS, 6)
        return (0 until n).joinToString("\n") { "let __v_${tag}_$it = ${r.nextInt(1_000_000)};" } }

    // ── اسکریپت ──
    fun esc(s: String) = buildString { for (c in s) when (c) { '"' -> append("\\\""); '\\' -> append("\\\\"); '\n' -> append("\\n"); '\r' -> append("\\r"); '\t' -> append("\\t")
        else -> if (c < ' ') append("\\u%04x".format(c.code)) else append(c) } }
    class Settings(val accId: String, val accEmail: String, val apiToken: String, val vlUuid: String, val trPass: String, val securePath: String, val mainDomain: String)
    /** EMBEDED_SETTINGS به همان ترتیب کلیدهای BPB-Wizard (internal/script.go). */
    fun settingsJson(s: Settings) = "{\"accID\":\"${esc(s.accId)}\",\"accEmail\":\"${esc(s.accEmail)}\",\"apiToken\":\"${esc(s.apiToken)}\",\"vlUUID\":\"${esc(s.vlUuid)}\"," +
        "\"trPass\":\"${esc(s.trPass)}\",\"securePath\":\"${esc(s.securePath)}\",\"proxyIpMode\":\"proxyip\",\"proxyIPs\":[],\"prefixes\":[],\"fallback\":\"\",\"dohUrl\":\"\"," +
        "\"mainDomain\":\"${esc(s.mainDomain)}\"}"
    fun buildScript(email: String, utc: String, junk: String, settings: Settings, worker: String) =
        "// $email\n// $utc\n// @ts-nocheck\n$junk\nconst EMBEDED_SETTINGS = ${settingsJson(settings)};$worker"
    fun metadata(kvId: String, utcDate: String) =
        "{\"main_module\":\"worker.js\",\"compatibility_date\":\"$utcDate\",\"compatibility_flags\":[\"nodejs_compat\"],\"bindings\":[{\"type\":\"kv_namespace\",\"name\":\"kv\",\"namespace_id\":\"${esc(kvId)}\"}]}"
    fun multipart(boundary: String, metadata: String, script: String): ByteArray {
        val b = java.io.ByteArrayOutputStream()
        fun w(s: String) = b.write(s.toByteArray(Charsets.UTF_8))
        w("--$boundary\r\nContent-Disposition: form-data; name=\"metadata\"; filename=\"metadata.json\"\r\nContent-Type: application/json\r\n\r\n$metadata\r\n")
        w("--$boundary\r\nContent-Disposition: form-data; name=\"worker.js\"; filename=\"worker.js\"\r\nContent-Type: application/javascript+module\r\n\r\n")
        w(script); w("\r\n--$boundary--\r\n")
        return b.toByteArray()
    }
    fun sha256(b: ByteArray) = MessageDigest.getInstance("SHA-256").digest(b).joinToString("") { "%02x".format(it) }
    /** فایل همراه APK همان پین است؟ (اندازه + sha256) — پنل هرگز با اسکریپت دیگری ساخته نمی‌شود. */
    fun workerOk(b: ByteArray?) = b != null && b.size.toLong() == WORKER_SIZE && sha256(b) == WORKER_SHA256

    // ── پاسخ‌های کلادفلر: {success, errors[{code,message}], result} ──
    class Reply(val ok: Boolean, val result: Any?, val error: String)
    fun reply(http: Int, body: String?): Reply {
        val o = MiniJson.parse(body) as? Map<*, *>
        val ok = http in 200..299 && o?.get("success") == true
        val errs = (o?.get("errors") as? List<*>)?.mapNotNull { e -> (e as? Map<*, *>)?.let { m -> listOfNotNull(numStr(m["code"]), m["message"] as? String).joinToString(": ") } }?.filter { it.isNotEmpty() } ?: emptyList()
        val err = if (ok) "" else if (errs.isNotEmpty()) errs.joinToString("؛ ") else if (http < 0) "اینترنت / api.cloudflare.com در دسترس نبود" else "HTTP $http"
        return Reply(ok, o?.get("result"), err)
    }
    private fun numStr(v: Any?): String? = when (v) { null -> null; is Double -> if (v == Math.floor(v)) v.toLong().toString() else v.toString(); else -> v.toString() }

    // ── پنل ذخیره‌شده ──
    /** 0.12.2 pro features: uuid / trpass (کلیدهای تازه؛ سازندهٔ کانفیگ) — پنل‌های قدیمی‌تر خالی دارند. */
    class Panel(val name: String, val account: String, val email: String, val host: String, val path: String, val password: String, val kv: String, val created: String,
                val uuid: String = "", val trPass: String = "") {
        val panelUrl get() = "https://$host/$path/panel"
        val subUrl get() = "https://$host/$path/sub/raw?app=xray"
        fun toMap() = mapOf("name" to name, "account" to account, "email" to email, "host" to host, "path" to path, "password" to password, "kv" to kv, "created" to created,
            "uuid" to uuid, "trpass" to trPass)
        fun copy(path: String = this.path, password: String = this.password, uuid: String = this.uuid, trPass: String = this.trPass) =
            Panel(name, account, email, host, path, password, kv, created, uuid, trPass)
        companion object {
            fun from(get: (String) -> String?): Panel? {
                val v = PANEL_KEYS.associateWith { (get(PANEL_PREFIX + it) ?: "").trim() }
                if (v["host"].isNullOrEmpty() || v["path"].isNullOrEmpty() || v["password"].isNullOrEmpty()) return null
                return Panel(v["name"]!!, v["account"]!!, v["email"]!!, v["host"]!!, v["path"]!!, v["password"]!!, v["kv"]!!, v["created"]!!, v["uuid"]!!, v["trpass"]!!)
            }
        }
    }
    class Account(val id: String, val name: String)
}

/**
 * 0.12.2: کانفیگ‌های ذخیره‌شدهٔ حالت «کانفیگ‌های BPB» (prefs bpb.configs، یک لینک در هر خط). هر لینک با همان پارسر «کانفیگ رایگان»
 * خوانده می‌شود (vless / trojan / vmess / ss، متن ساده یا base64)؛ تکراری‌ها با FreeConfig.keyOf کنار می‌روند؛ خط پشتیبانی‌نشده نادیده.
 */
object BpbConfigs {
    class Merge(val stored: String, val added: Int, val total: Int)
    /** 0.12.2: فرگمنت لینک‌های سازندهٔ کانفیگ فقط در همین فهرست اجرا می‌شود. */
    fun links(stored: String?): List<FreeConfig.Link> = FreeConfig.parseAll(stored, true)
    fun count(stored: String?) = links(stored).size
    /**
     * همان AddConfigs ویندوز: هر لینک پشتیبانی‌شده اضافه می‌شود؛ همان سرور (BpbChoice.serverKey: بدون #نام و path=، چون BPB در هر دریافت
     * فقط path تصادفی تازه می‌دهد) لینک قبلی‌اش را سر جای خودش جایگزین می‌کند به‌جای انباشته شدن.
     */
    fun merge(stored: String?, incoming: String?): Merge {
        val have = ArrayList(links(stored).map { it.raw }); val at = HashMap<String, Int>()
        have.forEachIndexed { i, r -> at[BpbChoice.serverKey(r)] = i }
        var added = 0
        for (l in FreeConfig.parseAll(incoming, true)) {
            val k = BpbChoice.serverKey(l.raw)
            val i = at[k]
            if (i != null) { have[i] = l.raw; continue }
            at[k] = have.size; have.add(l.raw); added++
        }
        return Merge(have.joinToString("\n"), added, have.size)
    }
    fun hostOf(url: String?): String? = try { java.net.URI(url?.trim()).host } catch (_: Exception) { null }
    fun addedText(m: Merge) = if (m.added > 0) "${m.added} کانفیگ تازه اضافه شد (مجموع ${m.total})" else "کانفیگ تازه‌ای پیدا نشد (مجموع ${m.total})"
}

/**
 * 0.12.2: گفت‌وگو با API کلادفلر (بررسی توکن، ساخت پنل BPB) و دریافت اشتراک پنل. هر اثر شبکه از [Http] می‌گذرد (نسخهٔ واقعی [NetHttp]؛
 * آزمون‌ها سرور ساختگی می‌دهند). پاسخ ناموفق → کد E140–E143 با نام مرحله و پیام خود کلادفلر.
 */
object BpbCloud {
    interface Http {
        /** code ‎-1 = شبکه / DNS / TLS ناموفق. */
        fun call(method: String, url: String, token: String?, body: ByteArray?, contentType: String?): Pair<Int, String?>
    }
    class Fail(val code: String, val detail: String) { override fun toString() = "[$code] ${Err.title(code)} — $detail" }
    /** [prefilled] = ایمیل از GET /user آمد (کاربر چیزی ننوشته بود). */
    class Verified(val email: String, val accounts: List<BpbPanel.Account>, val prefilled: Boolean = false)
    class Out<T>(val value: T?, val fail: Fail?)

    private fun get(h: Http, path: String, t: String) = h.call("GET", BpbPanel.API + path, t, null, null).let { BpbPanel.reply(it.first, it.second) }
    private fun send(h: Http, m: String, path: String, t: String, json: String) =
        h.call(m, BpbPanel.API + path, t, json.toByteArray(Charsets.UTF_8), "application/json").let { BpbPanel.reply(it.first, it.second) }

    /**
     * /user/tokens/verify (status active) → /accounts (دست‌کم یکی) → ایمیل حساب = نام کاربری پنل. 0.12.2: ایمیل را کاربر کنار توکن می‌نویسد
     * ([email])؛ GET /user فقط وقتی خانهٔ ایمیل خالی است برای پرکردنش خوانده می‌شود و شکستش (مثلاً 9109 برای توکن cfut_) هیچ‌وقت جلوی کار را
     * نمی‌گیرد — فقط همان خطای «ایمیل را وارد کنید» (E141). ایمیل نوشته‌شدهٔ نادرست پیش از هر درخواست شبکه رد می‌شود.
     */
    fun verify(h: Http, token: String, email: String?): Out<Verified> {
        val t = token.trim()
        if (!BpbPanel.tokenLooksOk(t)) return Out(null, Fail(BpbPanel.TOKEN_BAD, "توکن خالی یا نادرست است"))
        var mail = BpbPanel.normEmail(email)
        if (mail.isNotEmpty() && !BpbPanel.emailOk(mail)) return Out(null, Fail(BpbPanel.ACCOUNT_BAD, "${BpbPanel.EMAIL_MISSING} (نشانی ایمیل درست نیست)"))
        val v = get(h, "/user/tokens/verify", t)
        val st = (v.result as? Map<*, *>)?.get("status") as? String
        if (!v.ok || st != "active") return Out(null, Fail(BpbPanel.TOKEN_BAD, if (v.ok) "وضعیت توکن: ${st ?: "نامعلوم"}" else v.error))
        val a = get(h, "/accounts?per_page=50", t)
        val accs = (a.result as? List<*>)?.mapNotNull { (it as? Map<*, *>)?.let { m -> (m["id"] as? String)?.takeIf { id -> id.isNotEmpty() }?.let { id -> BpbPanel.Account(id, (m["name"] as? String) ?: id) } } } ?: emptyList()
        if (!a.ok || accs.isEmpty()) return Out(null, Fail(BpbPanel.ACCOUNT_BAD, if (a.ok) "این توکن به هیچ حساب کلادفلری دسترسی ندارد" else a.error))
        val prefilled = mail.isEmpty()
        if (prefilled) mail = userEmail(h, t).orEmpty()
        if (!BpbPanel.emailOk(mail)) return Out(null, Fail(BpbPanel.ACCOUNT_BAD, BpbPanel.EMAIL_MISSING))
        return Out(Verified(mail, accs, prefilled), null)
    }

    /** فقط برای پرکردن خانهٔ خالی ایمیل: GET /user → ایمیل (کوچک‌شده) یا null (هر شکستی، از جمله 9109). */
    fun userEmail(h: Http, token: String): String? {
        val u = get(h, "/user", token.trim())
        return BpbPanel.normEmail((u.result as? Map<*, *>)?.get("email") as? String).takeIf { u.ok && BpbPanel.emailOk(it) }
    }

    /**
     * ساخت پنل BPB روی حساب [account]: ۱) زیردامنهٔ workers.dev (اگر نیست ساخته می‌شود) ۲) فضای KV ۳) بارگذاری اسکریپت (multipart، اتصال
     * KV با نام kv، nodejs_compat) ۴) فعال کردن workers.dev ۵) رمز پنل در KV (pwd). [worker] = بایت‌های assets/bpb/worker.js (باید همان پین باشد).
     */
    fun deploy(h: Http, token: String, account: String, email: String, worker: ByteArray?, r: Random = SecureRandom(), nowMs: Long = System.currentTimeMillis(),
               step: (String) -> Unit = {}): Out<BpbPanel.Panel> {
        val t = token.trim(); val a = account
        fun fail(s: String, e: String) = Out<BpbPanel.Panel>(null, Fail(BpbPanel.DEPLOY_FAILED, "$s: $e"))
        if (!BpbPanel.workerOk(worker)) return fail("اسکریپت BPB", "فایل همراه برنامه با پین ${BpbPanel.VERSION} (sha256) یکی نیست")
        val utc = java.text.SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss'Z'", java.util.Locale.US).apply { timeZone = java.util.TimeZone.getTimeZone("UTC") }.format(java.util.Date(nowMs))
        // ۱) workers.dev
        var s = "زیردامنهٔ workers.dev"; step(s)
        var sub = ((get(h, "/accounts/$a/workers/subdomain", t).takeIf { it.ok }?.result as? Map<*, *>)?.get("subdomain") as? String)?.trim().orEmpty()
        if (sub.isEmpty()) {
            val c = send(h, "PUT", "/accounts/$a/workers/subdomain", t, "{\"subdomain\":\"${BpbPanel.newSubdomain(r)}\"}")
            sub = ((c.result as? Map<*, *>)?.get("subdomain") as? String)?.trim().orEmpty()
            if (!c.ok || sub.isEmpty()) return fail(s, c.error.ifEmpty { "زیردامنه ساخته نشد" })
        }
        val name = BpbPanel.workerName(r); val host = "$name.$sub.workers.dev"
        // ۲) KV
        s = "فضای KV"; step(s)
        val kv = send(h, "POST", "/accounts/$a/storage/kv/namespaces", t, "{\"title\":\"$name-kv\"}")
        val kvId = ((kv.result as? Map<*, *>)?.get("id") as? String).orEmpty()
        if (!kv.ok || kvId.isEmpty()) return fail(s, kv.error.ifEmpty { "شناسهٔ KV برنگشت" })
        // ۳) اسکریپت
        s = "بارگذاری اسکریپت"; step(s)
        val settings = BpbPanel.Settings(a, email, t, BpbPanel.vlUuid(r), BpbPanel.trPass(r), BpbPanel.securePath(r), host)
        val script = BpbPanel.buildScript(email, utc, BpbPanel.junk(r), settings, String(worker!!, Charsets.UTF_8))
        val boundary = "----RahVPN" + BpbPanel.rand(r, BpbPanel.ALNUM, 24)
        val up = h.call("PUT", BpbPanel.API + "/accounts/$a/workers/scripts/$name", t,
            BpbPanel.multipart(boundary, BpbPanel.metadata(kvId, utc.substring(0, 10)), script), "multipart/form-data; boundary=$boundary").let { BpbPanel.reply(it.first, it.second) }
        if (!up.ok) return fail(s, up.error)
        // ۴) workers.dev روشن
        s = "فعال کردن workers.dev"; step(s)
        val en = send(h, "POST", "/accounts/$a/workers/scripts/$name/subdomain", t, "{\"enabled\":true}")
        if (!en.ok) return fail(s, en.error)
        // ۵) رمز پنل (نام کاربری = ایمیل حساب)
        s = "رمز پنل"; step(s)
        val pass = BpbPanel.panelPassword(r)
        val pw = h.call("PUT", BpbPanel.API + "/accounts/$a/storage/kv/namespaces/$kvId/values/pwd", t, pass.toByteArray(Charsets.UTF_8), "text/plain").let { BpbPanel.reply(it.first, it.second) }
        if (!pw.ok) return fail(s, pw.error)
        return Out(BpbPanel.Panel(name, a, email, host, settings.securePath, pass, kvId, utc, settings.vlUuid, settings.trPass), null)
    }

    /** اشتراک پنل (یا هر نشانی که کاربر داد) → متن لینک‌ها؛ هیچ لینک پشتیبانی‌شده → E143. */
    fun fetchSub(h: Http, url: String): Out<String> {
        val u = url.trim()
        if (!(u.startsWith("https://") || u.startsWith("http://"))) return Out(null, Fail(BpbPanel.SUB_FAILED, "نشانی اشتراک باید با https:// شروع شود"))
        val (code, body) = h.call("GET", u, null, null, null)
        if (code !in 200..299 || body == null) return Out(null, Fail(BpbPanel.SUB_FAILED, if (code < 0) "پنل در دسترس نبود (زیردامنهٔ تازهٔ workers.dev گاهی ۱ تا ۵ دقیقه طول می‌کشد)" else "HTTP $code"))
        if (FreeConfig.parseAll(body).isEmpty()) return Out(null, Fail(BpbPanel.SUB_FAILED, "در پاسخ پنل کانفیگ vless / trojan پیدا نشد"))
        return Out(body, null)
    }
}

/** 0.12.2: HTTP واقعی؛ وقتی وصلیم از SOCKS همان روش (proxyPort) می‌رود، چون خود برنامه بیرون از تونل است. */
class NetHttp(private val proxyPort: Int? = null, private val timeoutMs: Int = 30_000) : BpbCloud.Http, BpbPanelApi.Web {
    /** 0.12.2 pro features: API پنل BPB (کوکی jwtToken، بدنهٔ JSON، Set-Cookie‌ها). */
    override fun call(method: String, url: String, cookie: String?, json: String?): BpbPanelApi.Resp = try {
        val u = java.net.URL(url)
        val c = (if (proxyPort != null) u.openConnection(java.net.Proxy(java.net.Proxy.Type.SOCKS, java.net.InetSocketAddress("127.0.0.1", proxyPort))) else u.openConnection()) as java.net.HttpURLConnection
        try {
            c.requestMethod = method; c.connectTimeout = timeoutMs; c.readTimeout = timeoutMs; c.instanceFollowRedirects = false
            c.setRequestProperty("User-Agent", "RahVPN/$VERSION"); c.setRequestProperty("Accept", "application/json, text/plain, */*")
            if (cookie != null) c.setRequestProperty("Cookie", cookie)
            if (json != null) { val b = json.toByteArray(Charsets.UTF_8); c.doOutput = true; c.setRequestProperty("Content-Type", "application/json"); c.setFixedLengthStreamingMode(b.size); c.outputStream.use { it.write(b) } }
            val code = c.responseCode
            val cookies = c.headerFields.entries.filter { it.key?.equals("Set-Cookie", true) == true }.flatMap { it.value }
            val s = (if (code >= 400) c.errorStream else c.inputStream)?.use { it.readBytes().toString(Charsets.UTF_8) }
            BpbPanelApi.Resp(code, s, cookies)
        } finally { c.disconnect() }
    } catch (_: Exception) { BpbPanelApi.Resp(-1, null) }

    override fun call(method: String, url: String, token: String?, body: ByteArray?, contentType: String?): Pair<Int, String?> = try {
        val u = java.net.URL(url)
        val c = (if (proxyPort != null) u.openConnection(java.net.Proxy(java.net.Proxy.Type.SOCKS, java.net.InetSocketAddress("127.0.0.1", proxyPort))) else u.openConnection()) as java.net.HttpURLConnection
        try {
            c.requestMethod = method; c.connectTimeout = timeoutMs; c.readTimeout = timeoutMs; c.instanceFollowRedirects = true
            c.setRequestProperty("User-Agent", "RahVPN/$VERSION"); c.setRequestProperty("Accept", "application/json, text/plain, */*")
            if (token != null) c.setRequestProperty("Authorization", "Bearer $token")
            if (body != null) { c.doOutput = true; c.setRequestProperty("Content-Type", contentType ?: "application/octet-stream"); c.setFixedLengthStreamingMode(body.size); c.outputStream.use { it.write(body) } }
            val code = c.responseCode
            val s = (if (code >= 400) c.errorStream else c.inputStream)?.use { it.readBytes().toString(Charsets.UTF_8) }
            code to s
        } finally { c.disconnect() }
    } catch (_: Exception) { -1 to null }
}

/**
 * 0.12.2: «گزینه‌های حرفه‌ای» (prefs pro.enabled، پیش‌فرض خاموش). خاموش = دقیقاً 0.12.0: سه صفحه، ده حالت، حالت ذخیره‌شدهٔ BPB → «خودکار».
 * روشن = بخش «پنل‌ها» کنار «اتصال» (کشیدن چپ/راست یا زدن آیکن بخش) و حالت «کانفیگ‌های BPB».
 */
object ProSections {
    const val HOME = 0; const val LOG = 1; const val SETTINGS = 2; const val PANELS = 3
    const val SWITCH_TITLE = "گزینه‌های حرفه‌ای"
    const val SWITCH_HINT = "بخش «پنل‌ها» و حالت «کانفیگ‌های BPB» (پیش‌فرض: خاموش)"
    const val HOME_TAB = "اتصال"; const val PANELS_TAB = "پنل‌ها"
    const val DEFAULT = false
    fun pages(pro: Boolean) = if (pro) listOf(HOME, LOG, SETTINGS, PANELS) else listOf(HOME, LOG, SETTINGS)
    /** تعداد حالت‌های قابل انتخاب: خاموش = ۱۰ حالت 0.12.0 (بدون BPB). */
    fun modeCount(pro: Boolean) = if (pro) Mode.values().size else Mode.Bpb.ordinal
    /** حالت ذخیره‌شده → اندیس قابل انتخاب؛ BPB با «گزینه‌های حرفه‌ای» خاموش (یا هر اندیس نامعتبر) = «خودکار». */
    fun modeIndex(saved: Int, pro: Boolean) = if (saved in 0 until modeCount(pro)) saved else 0
    fun mode(saved: Int, pro: Boolean): Mode = Mode.values()[modeIndex(saved, pro)]
    /** صفحه‌ای که با دکمهٔ «page» (تست خودکار) باز می‌شود؛ «پنل‌ها» فقط وقتی روشن است. */
    fun page(req: Int, pro: Boolean) = if (req in pages(pro)) req else HOME
    /**
     * کشیدن افقی بین «اتصال» و «پنل‌ها» (چیدمان راست‌به‌چپ: «اتصال» راست، «پنل‌ها» چپ؛ مثل ViewPager در RTL): انگشت به راست → «پنل‌ها»،
     * به چپ → «اتصال». dx/dy = جابه‌جایی انگشت (px)؛ کمتر از minPx یا بیشتر عمودی → همان صفحه.
     */
    fun swipe(pro: Boolean, cur: Int, dx: Float, dy: Float, minPx: Float): Int {
        if (!pro || (cur != HOME && cur != PANELS)) return cur
        if (Math.abs(dx) < minPx || Math.abs(dx) < 1.5f * Math.abs(dy)) return cur
        return if (dx > 0) PANELS else HOME
    }
}

/**
 * 0.12.2 (= Windows TunCheck BPB, HANDOFF shared decision 16:00): بررسی عبور دادهٔ TUN برای «کانفیگ‌های BPB». trace کلادفلر از راه BPB فقط با
 * Proxy IP پنل جواب می‌دهد (کند یا از کار افتاده)، پس وقتی trace نیامد یک 204 غیرکلادفلری هم قبول است: اول با نام از شبکهٔ VPN
 * (= DNS داخل تونل هم جواب داد)، بعد از SOCKS موتور (همان مسیر hev، وقتی bind به شبکهٔ VPN ممکن نیست). خروجی = «CF» (خود Worker).
 */
object BpbVerify {
    const val URL204 = "http://www.gstatic.com/generate_204"
    const val BY_NAME = "BPB: 204 by name via VPN network (DNS through the tunnel)"; const val VIA_SOCKS = "BPB: VPN up + hev running + SOCKS 204"
    /** نشانی تأیید یا null؛ byName فقط وقتی شبکهٔ VPN در دسترس است، socks فقط وقتی hev و موتور بالا هستند. */
    fun how(byName: () -> Boolean, socks: () -> Boolean): String? = if (byName()) BY_NAME else if (socks()) VIA_SOCKS else null
    /** trace جایگزین: trace موتور اگر IP داشت، وگرنه خروجی «CF» بی‌IP. */
    fun trace(engine: Trace?): Trace = engine?.takeIf { it.ip.isNotEmpty() } ?: Trace("", BpbPanel.WORKER_LOC, "", "off")
}
