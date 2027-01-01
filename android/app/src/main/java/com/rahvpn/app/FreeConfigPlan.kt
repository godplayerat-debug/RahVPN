package com.rahvpn.app

import java.net.URLDecoder
import java.security.MessageDigest
import java.util.Base64

/**
 * کانفیگ رایگان خودکار اندروید — پورت منطق خالص Windows (FreeConfig.cs):
 * فهرست عمومی هر کشور از 0xRadikal/Free-v2ray-Configs (پوشهٔ Countries، MIT)
 * از raw GitHub و آینه‌های jsDelivr گرفته می‌شود و لینک‌های vless/vmess/trojan/ss
 * به outbound ایکس‌ری تبدیل می‌شوند. بدون شبکه/دیسک تا FreeConfigPlanTest روی JVM اجرا شود.
 * دریافت و اسکن با FreeConfigNet است. سرورها شخص ثالث‌اند؛ هرگز «مستقیم» حساب نمی‌شود.
 */
object FreeConfigPlan {
    const val REPO = "0xRadikal/Free-v2ray-Configs"
    const val BRANCH = "main"
    /** کلید تنظیم کشور انتخاب‌شده؛ خالی = خودکار (همان free.country ویندوز). */
    const val KEY = "free.country"
    /** کلیدهای هاب 0xRadikal (همان کلیدهای ویندوز): فهرست، پروتکل، قالب و آینه. */
    const val KEY_LIST = "free.list"
    const val KEY_PROTOCOL = "free.protocol"
    const val KEY_FORMAT = "free.format"
    const val KEY_MIRROR = "free.mirror"
    const val ENGINE_PORT = 10890
    const val SCAN_BASE_PORT = 46100
    const val BACKUPS = 3
    const val POOL_CAP = 300
    const val STAGE1_PARALLEL = 48
    const val STAGE2_COUNT = 32
    const val CACHE_FRESH_SEC = 30 * 60L
    const val MIRROR_STAGGER_MS = 1500
    const val NO_CACHE_FETCH_MS = 9000
    // سرعت (تست میدانی: ۴۶ ثانیه برای ۲۰۷۶ کانفیگ/۶۵ فهرست): در خودکار منتظر همهٔ فهرست‌ها نمی‌مانیم
    const val FETCH_ENOUGH_LISTS = 20
    const val FETCH_WAIT_MS = 12_000L
    // مرحلهٔ ۳ (throughput، هم‌ویندوز): دانلود BW_BYTES از داخل SOCKS اسکن برای STAGE3_COUNT تای برترِ trace
    const val BW_BYTES = 256_000L
    const val STAGE3_COUNT = 5
    const val STAGE3_MS = 7_000
    const val STAGE1_ENOUGH = 64
    const val STAGE1_WAIT_MS = 8_000L
    /** DNS رمزشدهٔ ایکس‌ری اسکن/موتور؛ DNS سادهٔ شبکه در ایران جعلی/کند است. */
    const val DNS_JSON = "{\"servers\":[\"https://1.1.1.1/dns-query\",\"https://8.8.8.8/dns-query\",\"1.1.1.1\"],\"queryStrategy\":\"UseIPv4\"}"
    const val OBSERVE_URL = "https://www.gstatic.com/generate_204"
    const val OBSERVE_INTERVAL = "60s"   // speed S1: was 10 s (4 full TLS probes forever); watchdog covers death
    /** Windows FreeConfig.XrayPolicy parity (speed S1): without it xray on ARM64 defaults bufferSize to
     *  4 KB per request (UDP discarded when full) vs 512 KB on Windows — the Android speed cap. */
    const val XRAY_POLICY = "\"policy\":{\"levels\":{\"0\":{\"handshake\":8,\"connIdle\":600,\"uplinkOnly\":2,\"downlinkOnly\":5,\"bufferSize\":512}}},"

    data class Country(val code: String, val file: String, val name: String)

    /** فایل‌های Countries/ منبع (کد، فایل، نام فارسی) — همان فهرست ویندوز؛ ایران نیست (خروجی به درد نمی‌خورد). */
    val COUNTRIES = listOf(
        Country("US", "United_States", "آمریکا"), Country("GB", "United_Kingdom", "انگلستان"),
        Country("DE", "Germany", "آلمان"), Country("CA", "Canada", "کانادا"),
        Country("NL", "The_Netherlands", "هلند"), Country("FR", "France", "فرانسه"),
        Country("JP", "Japan", "ژاپن"), Country("BE", "Belgium", "بلژیک"),
        Country("CH", "Switzerland", "سوئیس"), Country("SG", "Singapore", "سنگاپور"),
        Country("IT", "Italy", "ایتالیا"), Country("SE", "Sweden", "سوئد"),
        Country("ES", "Spain", "اسپانیا"), Country("HK", "Hong_Kong", "هنگ‌کنگ"),
        Country("TR", "Turkey", "ترکیه"), Country("AT", "Austria", "اتریش"),
        Country("KR", "South_Korea", "کرهٔ جنوبی"), Country("PL", "Poland", "لهستان"),
        Country("FI", "Finland", "فنلاند"), Country("AU", "Australia", "استرالیا"),
        Country("KZ", "Kazakhstan", "قزاقستان"), Country("IN", "India", "هند"),
        Country("SK", "Slovakia", "اسلواکی"), Country("LU", "Luxembourg", "لوکزامبورگ"),
        Country("LV", "Latvia", "لتونی"), Country("TM", "Turkmenistan", "ترکمنستان"),
        Country("MX", "Mexico", "مکزیک"), Country("NP", "Nepal", "نپال"),
        Country("RO", "Romania", "رومانی"), Country("BG", "Bulgaria", "بلغارستان"),
        Country("IS", "Iceland", "ایسلند"), Country("MD", "Moldova", "مولداوی"),
        Country("NO", "Norway", "نروژ"), Country("TJ", "Tajikistan", "تاجیکستان"),
        Country("AR", "Argentina", "آرژانتین"), Country("BR", "Brazil", "برزیل"),
        Country("EG", "Egypt", "مصر"), Country("NZ", "New_Zealand", "نیوزیلند"),
        Country("UA", "Ukraine", "اوکراین"), Country("ID", "Indonesia", "اندونزی"),
        Country("IE", "Ireland", "ایرلند"), Country("IL", "Israel", "اسرائیل"),
        Country("LT", "Lithuania", "لیتوانی"), Country("TW", "Taiwan", "تایوان"),
        Country("ZA", "South_Africa", "آفریقای جنوبی"), Country("PH", "Philippines", "فیلیپین"),
        Country("PT", "Portugal", "پرتغال"), Country("RS", "Serbia", "صربستان"),
        Country("CZ", "Czechia", "چک"), Country("HR", "Croatia", "کرواسی"),
        Country("HU", "Hungary", "مجارستان"), Country("VN", "Vietnam", "ویتنام"),
        Country("CO", "Colombia", "کلمبیا"), Country("DK", "Denmark", "دانمارک"),
        Country("EE", "Estonia", "استونی"), Country("NG", "Nigeria", "نیجریه"),
        Country("PE", "Peru", "پرو"), Country("BY", "Belarus", "بلاروس"),
        Country("KH", "Cambodia", "کامبوج"), Country("LK", "Sri_Lanka", "سریلانکا"),
        Country("ME", "Montenegro", "مونته‌نگرو"), Country("MY", "Malaysia", "مالزی"),
        Country("AE", "United_Arab_Emirates", "امارات"), Country("GR", "Greece", "یونان"),
        Country("MM", "Myanmar", "میانمار"), Country("TH", "Thailand", "تایلند"))

    /** «خودکار»: همهٔ ۶۶ فهرست کشوری منبع؛ نمونه‌برداری مساوی (interleave) تا سقف ۳۰۰ هیچ کشوری را گرسنه نگذارد. */
    val AUTO_CODES = COUNTRIES.map { it.code }

    /** کشور ذخیره‌شدهٔ معتبر (بزرگ) یا "" = خودکار. */
    fun country(saved: String?): String {
        val c = (saved ?: "").trim().uppercase()
        return if (COUNTRIES.any { it.code == c }) c else ""
    }

    /** فایل‌های Countries/ برای یک انتخاب: فایل همان کشور، یا فایل‌های خودکار. */
    fun filesFor(saved: String?): List<String> {
        val c = country(saved)
        return if (c == "") AUTO_CODES.map { a -> COUNTRIES.first { it.code == a }.file }
        else listOf(COUNTRIES.first { it.code == c }.file)
    }

    /**
     * نمونه‌برداری مساوی بین فهرست کشورها: نوبت‌گردان (round-robin) — از هر فهرست یکی، بعد دور بعد —
     * با حذف تکراری و سقف [cap]. قبلاً فهرست‌ها پشت سر هم چیده و ۳۰۰ تای اول برداشته می‌شد،
     * پس کشور بزرگ اول (GB) همه را می‌گرفت و کشورهای آخر اصلاً تست نمی‌شدند.
     */
    fun interleave(lists: List<List<Link>>, cap: Int = POOL_CAP): List<Link> {
        if (cap <= 0) return emptyList()
        val seen = HashSet<String>(); val seenHostPort = HashSet<String>()
        val out = ArrayList<Link>(minOf(cap, lists.sumOf { it.size }))
        var i = 0
        while (out.size < cap) {
            var any = false
            for (l in lists) {
                if (i < l.size) {
                    any = true
                    val link = l[i]
                    // یک سرور با چند کانفیگ/نام نباید چند جای استخر اسکن را بگیرد
                    if (seen.add(link.key) && seenHostPort.add(link.host.lowercase() + ":" + link.port)) { out.add(link); if (out.size >= cap) return out }
                }
            }
            if (!any) break
            i++
        }
        return out
    }

    /** سقف اندازهٔ بدنهٔ یک فهرست (TGParse mixed حدود ۲٫۵MB base64 و فهرست heavy/all هاب بزرگ‌تر است؛ بزرگ‌تر از این فهرست کانفیگ نیست). */
    const val MAX_LIST_BYTES = 6_000_000
    fun listSizeOk(bytes: Int): Boolean = bytes in 1..MAX_LIST_BYTES

    /**
     * منابع سراسری اضافه فقط برای «خودکار» (کشور انتخاب‌شده فهرست خودش را دارد): اشتراک‌های عمومی، ساده یا base64،
     * فقط vless/trojan/vmess/ss خوانده می‌شود. Epodonios Sub1 (حالا Ebylavista/v2ray-configs، GPL-3.0) و
     * Surfboardv2ray/TGParse splitted/mixed (base64، روزانه تازه؛ بدون فایل مجوز — مثل فهرست کشورها هنگام اجرا گرفته می‌شود، داخل برنامه نیست).
     */
    val GLOBAL_SOURCES: List<Pair<String, List<String>>> = listOf(
        "global-epodonios" to listOf(
            "https://raw.githubusercontent.com/Ebylavista/v2ray-configs/main/Sub1.txt",
            "https://cdn.jsdelivr.net/gh/Ebylavista/v2ray-configs@main/Sub1.txt",
            "https://fastly.jsdelivr.net/gh/Ebylavista/v2ray-configs@main/Sub1.txt"),
        "global-tgparse" to listOf(
            "https://raw.githubusercontent.com/Surfboardv2ray/TGParse/main/splitted/mixed",
            "https://cdn.jsdelivr.net/gh/Surfboardv2ray/TGParse@main/splitted/mixed",
            "https://fastly.jsdelivr.net/gh/Surfboardv2ray/TGParse@main/splitted/mixed"))

    /** وزن استخر خودکار: ۳ کشوری : ۱ سراسری (داخل هر طرف نوبت‌گردان، حذف تکراری کلید+host:port بین دو طرف). */
    fun mergeWeighted(country: List<List<Link>>, global: List<List<Link>>, cap: Int = POOL_CAP): List<Link> {
        val a = interleave(country, Int.MAX_VALUE); val b = interleave(global, Int.MAX_VALUE)
        val out = ArrayList<Link>(); val seen = HashSet<String>(); val seenHostPort = HashSet<String>()
        var ia = 0; var ib = 0
        fun take(src: List<Link>, fromB: Boolean): Boolean {
            while ((if (fromB) ib else ia) < src.size) {
                val l = if (fromB) src[ib++] else src[ia++]
                if (seen.add(l.key) && seenHostPort.add(l.host.lowercase() + ":" + l.port)) { out.add(l); return true }
            }
            return false
        }
        while (out.size < cap && (ia < a.size || ib < b.size)) {
            var any = false
            repeat(3) { if (out.size < cap) any = take(a, false) || any }
            if (out.size < cap) any = take(b, true) || any
            if (!any) break
        }
        return out
    }

    // ───── هاب 0xRadikal: فهرست/پروتکل/قالب/آینه (همان تنظیمات ویندوز) ─────
    /** فهرست‌های هاب؛ «country» پیش‌فرض است (رفتار قبلی: Countries/<File>.txt + کشور انتخابی). */
    val LISTS = arrayOf(
        Opt("country", "کشوری (پیش‌فرض)", "فهرست کشور انتخاب‌شده از پوشهٔ Countries؛ خودکار = همهٔ کشورها"),
        Opt("verified", "تأییدشده (verified)", "کانفیگ‌های بررسی‌شدهٔ هاب"),
        Opt("fast", "سریع (fast)", "سریع‌ترین کانفیگ‌های هاب"),
        Opt("secure", "امن (secure)", "کانفیگ‌های امن‌تر هاب"),
        Opt("iran", "ایران (iran)", "خروجی ایران؛ برای سایت‌های ایرانی، نه رفع تحریم"),
        Opt("meta", "متا / Muse ‏(meta)", "کانفیگ‌های مناسب Muse و متا"),
        Opt("google", "گوگل (google)", "کانفیگ‌های مناسب سرویس‌های گوگل"),
        Opt("all", "همه (all)", "همهٔ کانفیگ‌های هاب"),
        Opt("heavy", "سنگین (heavy)", "فهرست بزرگ هاب؛ دریافت و اسکن کندتر"),
        Opt("light", "سبک (light)", "فهرست کوچک و سریع هاب"),
        Opt("top100", "صد برتر (top100)", "صد کانفیگ برتر هاب"))
    val PROTOCOLS = arrayOf(
        Opt("all", "همهٔ پروتکل‌ها", "VLESS و VMess و Trojan و Shadowsocks با هم"),
        Opt("vless", "VLESS", "فقط VLESS (فایل protocols/vless هم گرفته می‌شود)"),
        Opt("vmess", "VMess", "فقط VMess (فایل protocols/vmess هم گرفته می‌شود)"),
        Opt("trojan", "Trojan", "فقط Trojan (فایل protocols/trojan هم گرفته می‌شود)"),
        Opt("shadowsocks", "Shadowsocks", "فقط Shadowsocks (فایل protocols/shadowsocks هم گرفته می‌شود)"),
        Opt("socks", "SOCKS", "فقط کانفیگ‌های SOCKS (اجرا می‌شوند)"))
    val FORMATS = arrayOf(
        Opt("plain", "متن ساده (plain)", "هر خط یک لینک کانفیگ"),
        Opt("base64", "Base64", "همان فهرست با قالب base64 (top100 فقط متن ساده دارد)"))
    val MIRRORS = arrayOf(
        Opt("auto", "خودکار (پیشنهادی)", "raw گیت‌هاب و آینه‌های jsDelivr با هم مسابقه می‌دهند"),
        Opt("raw", "فقط raw گیت‌هاب", "فقط raw.githubusercontent.com"),
        Opt("jsdelivr", "فقط jsDelivr", "فقط آینه‌های jsDelivr (raw در ایران اغلب فیلتر است)"))

    fun listId(saved: String?): String =
        LISTS.firstOrNull { it.id == (saved ?: "").trim().lowercase() }?.id ?: "country"
    fun protocolId(saved: String?): String {
        val v = (saved ?: "").trim().lowercase()
        return if (v == "hysteria2") "hysteria2" else PROTOCOLS.firstOrNull { it.id == v }?.id ?: "all"
    }
    fun formatId(saved: String?): String =
        FORMATS.firstOrNull { it.id == (saved ?: "").trim().lowercase() }?.id ?: "plain"
    fun mirrorId(saved: String?): String =
        MIRRORS.firstOrNull { it.id == (saved ?: "").trim().lowercase() }?.id ?: "auto"

    /** پروتکل خواندنی با پارسر فعلی؟ hysteria2/socks صادقانه پشتیبانی نمی‌شوند (نه فیلتر ساختگی). */
    fun protocolSupported(protocol: String?): Boolean =
        protocolId(protocol) in listOf("all", "vless", "vmess", "trojan", "shadowsocks", "socks")

    /** تنظیمات هاب خوانده‌شده از prefs (کلیدهای free.* ویندوز) با پیش‌فرض‌های امن. */
    data class HubSettings(val list: String = "country", val protocol: String = "all",
                           val format: String = "plain", val mirror: String = "auto",
                           val country: String = "") {
        val supported: Boolean get() = protocolSupported(protocol)
    }
    fun hubSettings(list: String?, protocol: String?, format: String?, mirror: String?, countrySaved: String?) =
        HubSettings(listId(list), protocolId(protocol), formatId(format), mirrorId(mirror), country(countrySaved))

    /** مسیر فایل یک فهرست هاب در مخزن؛ null = فهرست کشوری (Countries/) است. top100 قالب base64 ندارد. */
    fun hubPath(list: String?, format: String?): String? = when (val l = listId(list)) {
        "country" -> null
        "top100" -> "top100.txt"
        else -> "$l/" + if (formatId(format) == "base64") "configs_base64.txt" else "configs.txt"
    }
    /** مسیر فایل پروتکل هاب؛ null = همهٔ پروتکل‌ها (فایل جدا لازم نیست). */
    fun protocolPath(protocol: String?, format: String?): String? {
        val p = protocolId(protocol)
        if (p == "all") return null
        return "protocols/$p" + if (formatId(format) == "base64") "_base64.txt" else ".txt"
    }
    fun countryPath(file: String) = "Countries/$file.txt"

    /** نشانی‌های یک مسیر مخزن با آینهٔ انتخابی: auto = raw بعد jsDelivrها؛ raw/jsdelivr فقط همان‌ها. */
    fun urlsForPath(path: String, mirror: String?): List<String> {
        val raw = listOf("https://raw.githubusercontent.com/$REPO/$BRANCH/$path")
        val cdn = listOf(
            "https://cdn.jsdelivr.net/gh/$REPO@$BRANCH/$path",
            "https://fastly.jsdelivr.net/gh/$REPO@$BRANCH/$path",
            "https://gcore.jsdelivr.net/gh/$REPO@$BRANCH/$path")
        return when (mirrorId(mirror)) { "raw" -> raw; "jsdelivr" -> cdn; else -> raw + cdn }
    }

    /** نشانی‌های دانلود یک فایل کشوری به ترتیب: raw GitHub، بعد آینه‌های jsDelivr (raw در ایران اغلب فیلتر است). */
    fun urls(file: String) = urlsForPath(countryPath(file), "auto")

    /** یک منبع دریافت: شناسهٔ کش، مسیر مخزن و نشانی‌های آینه. */
    data class HubSource(val id: String, val path: String, val urls: List<String>)
    private fun hubSource(id: String, path: String, mirror: String) =
        HubSource(id, path, urlsForPath(path, mirror))

    /**
     * منابع یک تنظیم هاب: کشوری = فایل(های) Countries؛ هاب = یک فایل فهرست؛
     * پروتکل خاص (!= all) همیشه فایل protocols/<p> را هم اضافه می‌کند تا فیلتر گرسنه نماند.
     */
    fun sourcesFor(s: HubSettings): List<HubSource> {
        val out = ArrayList<HubSource>()
        val hub = hubPath(s.list, s.format)
        if (hub == null) for (f in filesFor(s.country)) out.add(hubSource(f, countryPath(f), s.mirror))
        else out.add(hubSource("hub-${s.list}-${s.format}", hub, s.mirror))
        protocolPath(s.protocol, s.format)?.let {
            out.add(hubSource("hub-protocol-${s.protocol}-${s.format}", it, s.mirror)) }
        return out
    }

    /**
     * منابع «کانفیگ رایگان هوشمند» به ترتیب اولویت meta > google > secure > verified (فایل پروتکل جدا
     * اضافه نمی‌شود تا چرخش اول داخل فهرست‌های AI بماند؛ پروتکل فقط روی لینک‌ها فیلتر می‌شود).
     */
    fun smartAiSources(format: String?, mirror: String?): List<HubSource> =
        SmartAiPlan.SOURCES.map { l ->
            hubSource("hub-$l-${formatId(format)}", hubPath(l, format)!!, mirrorId(mirror)) }

    /** فیلتر پروتکل روی لینک‌های خوانده‌شده؛ پروتکل پشتیبانی‌نشده صادقانه خالی برمی‌گرداند. */
    fun filterProtocol(links: List<Link>, protocol: String?): List<Link> {
        val p = protocolId(protocol)
        return when {
            p == "all" -> links
            !protocolSupported(p) -> emptyList()
            else -> links.filter { it.proto == p }
        }
    }

    /** کشور از نام کانفیگ: پرچم ایموجی یا کد دوحرفی بزرگ در نام؛ "" = نامعلوم. */
    fun nameCountry(name: String?): String {
        val n = name ?: ""
        var i = 0
        while (i + 1 < n.length) {
            val a = n.codePointAt(i); val b = n.codePointAt(i + Character.charCount(a))
            if (a in 0x1F1E6..0x1F1FF && b in 0x1F1E6..0x1F1FF)
                return "" + ('A' + (a - 0x1F1E6)) + ('A' + (b - 0x1F1E6))
            i += Character.charCount(a)
        }
        for (tok in n.uppercase().split(Regex("[^A-Z]+")))
            if (tok.length == 2 && COUNTRIES.any { it.code == tok }) return tok
        return ""
    }

    /**
     * نمونه‌برداری مساوی فهرست هاب: گروه‌بندی بر اساس پروتکل + کشورِ نام، بعد نوبت‌گردان
     * بین گروه‌ها (مثل کشورها) تا پروتکل/کشور پرتعدادِ اول فایل همهٔ استخر را نگیرد.
     */
    fun groupedInterleave(links: List<Link>, cap: Int = POOL_CAP): List<Link> {
        val groups = LinkedHashMap<String, MutableList<Link>>()
        for (l in links) groups.getOrPut(l.proto + "|" + nameCountry(l.name)) { ArrayList() }.add(l)
        return interleave(groups.values.toList(), cap)
    }

    /**
     * نمونه‌برداری وزنی بین منابع (کانفیگ رایگان هوشمند: meta > google > secure > verified):
     * هر دور از هر منبع به اندازهٔ وزنش برداشته می‌شود؛ حذف تکراری کلید+host:port بین منابع.
     */
    fun weightedInterleave(lists: List<List<Link>>, weights: List<Int>, cap: Int = POOL_CAP): List<Link> {
        if (cap <= 0) return emptyList()
        val idx = IntArray(lists.size)
        val seen = HashSet<String>(); val seenHostPort = HashSet<String>()
        val out = ArrayList<Link>(minOf(cap, lists.sumOf { it.size }))
        while (out.size < cap) {
            var any = false
            for (s in lists.indices) {
                var take = maxOf(1, weights.getOrElse(s) { 1 })
                while (take > 0 && idx[s] < lists[s].size && out.size < cap) {
                    val l = lists[s][idx[s]++]; any = true; take--
                    if (seen.add(l.key) && seenHostPort.add(l.host.lowercase() + ":" + l.port)) out.add(l)
                }
            }
            if (!any) break
        }
        return out
    }

    /** عنوان فارسی تنظیم هاب برای لاگ/صفحه. */
    fun hubTitle(s: HubSettings): String {
        val base = if (s.list == "country") title(s.country)
            else LISTS.first { it.id == s.list }.title
        return base + if (s.protocol == "all") "" else " • ${s.protocol}"
    }

    /** خروجی قابل قبول برای تنظیم هاب: فهرست iran خروجی ایران می‌خواهد؛ کشوری همان قانون قبلی؛ بقیه غیرایرانی. */
    fun exitOkFor(s: HubSettings, loc: String?): Boolean {
        val l = (loc ?: "").trim().uppercase()
        if (s.list == "iran") return l == "IR"
        return if (s.list == "country") exitOk(s.country, l) else exitOk("", l)
    }

    fun title(code: String?): String {
        val c = country(code)
        return if (c == "") "خودکار (پیشنهادی)" else "${COUNTRIES.first { it.code == c }.name} ($c)"
    }

    /** خروجی قابل قبول؟ کشور انتخاب‌شده: دقیقاً همان؛ خودکار: هر خروجی غیرایرانی شناخته‌شده. */
    fun exitOk(saved: String?, loc: String?): Boolean {
        val l = (loc ?: "").trim().uppercase()
        if (l.length != 2 || l == "XX" || l == "T1") return false
        val c = country(saved)
        return if (c == "") l != "IR" else l == c
    }

    /**
     * دریافت فهرست‌ها تمام‌شده حساب شود؟ کشور صریح: صبر کامل تا همهٔ فایل‌ها (یکی است).
     * خودکار: با ۲۰ فهرست رسیده یا ۱۲ ثانیه، اسکن شروع می‌شود؛ بقیه در پس‌زمینه کش می‌شوند.
     */
    fun fetchDone(explicitCountry: Boolean, listsReady: Int, listsTotal: Int, elapsedMs: Long): Boolean =
        listsReady >= listsTotal || !explicitCountry && (listsReady >= FETCH_ENOUGH_LISTS || elapsedMs >= FETCH_WAIT_MS)

    /** مرحلهٔ ۱ (دست‌دهی) زود تمام شود: ۶۴ دست‌دهی موفق یا ۸ ثانیه کافی است؛ منتظر کندترین‌ها نمی‌مانیم. */
    fun stage1Done(handshakes: Int, completed: Int, total: Int, elapsedMs: Long): Boolean =
        completed >= total || handshakes >= STAGE1_ENOUGH || elapsedMs >= STAGE1_WAIT_MS

    /** موج‌های مرحلهٔ ۲: اول ۳۲ تای برتر؛ اگر همه شکست خوردند، ۳۲ تای بعدی (نه شروع از صفر). */
    fun stage2Waves(sortedCount: Int): List<IntRange> {
        if (sortedCount <= 0) return emptyList()
        val first = 0 until minOf(STAGE2_COUNT, sortedCount)
        return if (sortedCount > STAGE2_COUNT) listOf(first, STAGE2_COUNT until minOf(2 * STAGE2_COUNT, sortedCount))
               else listOf(first)
    }

    // ───── لینک‌ها ─────
    class Link(val proto: String, val host: String, val port: Int, val raw: String,
               val key: String, val name: String, val outbound: String, val tlsSni: String?)

    /** شناسهٔ پایدار کانفیگ: ۱۶ نویسهٔ اول هگز SHA-1 لینک بدون #نام. */
    fun keyOf(link: String?): String {
        var s = (link ?: "").trim()
        val h = s.indexOf('#'); if (h >= 0) s = s.substring(0, h)
        val b = MessageDigest.getInstance("SHA-1").digest(s.toByteArray(Charsets.UTF_8))
        return b.take(8).joinToString("") { "%02x".format(it) }
    }

    /** همهٔ لینک‌های پشتیبانی‌شدهٔ متن اشتراک، بدون تکراری، به ترتیب فایل. */
    fun parseAll(text: String?): List<Link> {
        if (text.isNullOrEmpty()) return emptyList()
        var t = text
        val trimmed = t.trim()
        if (!trimmed.contains("://")) {
            val dec = tryB64(trimmed.replace("\r", "").replace("\n", ""))
            if (dec != null && dec.contains("://")) t = dec
        }
        val seen = HashSet<String>(); val r = ArrayList<Link>()
        for (raw in t.split('\n')) {
            val l = parse(raw) ?: continue
            if (seen.add(l.key)) r.add(l)
        }
        return r
    }

    /** یک لینک → Link با outbound ایکس‌ری (tag «TAG»)، یا null اگر پشتیبانی نمی‌شود/خراب است. */
    fun parse(line: String?): Link? {
        val s = (line ?: "").trim()
        if (s.isEmpty() || s.startsWith("#")) return null
        return try {
            val l = when {
                s.startsWith("vless://", true) -> vless(s, "vless")
                s.startsWith("trojan://", true) -> vless(s, "trojan")
                s.startsWith("vmess://", true) -> vmess(s)
                s.startsWith("ss://", true) -> ss(s)
                s.startsWith("socks://", true) || s.startsWith("socks5://", true) -> socks(s)
                else -> null
            } ?: return null
            if (l.host.isEmpty() || l.port !in 1..65535) null else l
        } catch (_: Exception) { null }
    }

    private fun nameOf(s: String): String {
        val h = s.indexOf('#')
        return if (h >= 0) try { URLDecoder.decode(s.substring(h + 1), "UTF-8") } catch (_: Exception) { s.substring(h + 1) } else ""
    }
    private fun noName(s: String): String { val h = s.indexOf('#'); return if (h >= 0) s.substring(0, h) else s }

    private fun query(q: String): Map<String, String> {
        val d = HashMap<String, String>()
        for (kv in q.split('&')) {
            if (kv.isEmpty()) continue
            val e = kv.indexOf('=')
            val k = (if (e < 0) kv else kv.substring(0, e)).lowercase()
            var v = if (e < 0) "" else kv.substring(e + 1)
            v = try { URLDecoder.decode(v, "UTF-8") } catch (_: Exception) { v }
            d[k] = v
        }
        return d
    }

    private fun hostPort(hp: String): Pair<String, Int>? {
        val t = hp.trim().trimEnd('/')
        val c = t.lastIndexOf(':'); if (c <= 0) return null
        val h = t.substring(0, c).trim('[', ']')
        val p = t.substring(c + 1).toIntOrNull() ?: return null
        return h to p
    }

    private fun vless(s: String, proto: String): Link? {
        val body = noName(s).substring(proto.length + 3)
        val q = body.indexOf('?')
        val main = if (q >= 0) body.substring(0, q) else body
        val p = query(if (q >= 0) body.substring(q + 1) else "")
        val at = main.lastIndexOf('@'); if (at <= 0) return null
        val cred = try { URLDecoder.decode(main.substring(0, at), "UTF-8") } catch (_: Exception) { main.substring(0, at) }
        val (host, port) = hostPort(main.substring(at + 1)) ?: return null
        if (cred.isEmpty()) return null
        fun g(k: String, def: String) = p[k.lowercase()] ?: def
        val sec = g("security", if (proto == "trojan") "tls" else "none").lowercase()
        if (sec !in listOf("none", "tls", "reality")) return null
        if (proto == "vless" && g("encryption", "none") != "none") return null
        val (stream, sni) = stream(g("type", "tcp"), g("path", ""), g("host", ""), g("serviceName", ""),
            g("mode", ""), g("headerType", ""), sec, g("sni", g("peer", "")), g("fp", ""), g("alpn", ""),
            g("pbk", ""), g("sid", ""), g("spx", ""), g("allowInsecure", g("insecure", "0")) == "1", host) ?: return null
        val flow = g("flow", "")
        if (flow !in listOf("", "xtls-rprx-vision", "xtls-rprx-vision-udp443")) return null
        val settings = if (proto == "vless")
            "{\"vnext\":[{\"address\":${j(host)},\"port\":$port,\"users\":[{\"id\":${j(cred)},\"encryption\":\"none\"" +
                (if (flow != "") ",\"flow\":${j(flow)}" else "") + "}]}]}"
        else "{\"servers\":[{\"address\":${j(host)},\"port\":$port,\"password\":${j(cred)}}]}"
        return Link(proto, host, port, s, keyOf(s), nameOf(s),
            "{\"protocol\":\"$proto\",\"settings\":$settings,\"streamSettings\":$stream,\"tag\":\"TAG\"}", sni)
    }

    private fun vmess(s: String): Link? {
        val js = tryB64(noName(s).substring(8)) ?: return null
        val d = flatJson(js) ?: return null
        fun g(k: String, def: String) = d[k.lowercase()] ?: def
        val host = g("add", ""); val id = g("id", "")
        val port = g("port", "").toIntOrNull() ?: return null
        if (host.isEmpty() || id.isEmpty()) return null
        val tls = g("tls", "").lowercase()
        val sec = if (tls == "tls") "tls" else if (tls == "reality") "reality" else "none"
        val (stream, sni) = stream(g("net", "tcp"), g("path", ""), g("host", ""), g("path", ""),
            g("mode", ""), g("type", ""), sec, g("sni", ""), g("fp", ""), g("alpn", ""),
            g("pbk", ""), g("sid", ""), g("spx", ""), false, host) ?: return null
        val aid = g("aid", "0").toIntOrNull() ?: 0
        val scy = g("scy", "auto").ifEmpty { "auto" }
        return Link("vmess", host, port, s, keyOf(s), g("ps", ""),
            "{\"protocol\":\"vmess\",\"settings\":{\"vnext\":[{\"address\":${j(host)},\"port\":$port,\"users\":[{\"id\":${j(id)},\"alterId\":$aid,\"security\":${j(scy)}}]}]},\"streamSettings\":$stream,\"tag\":\"TAG\"}", sni)
    }

    val SS_CIPHERS = listOf("aes-128-gcm", "aes-256-gcm", "chacha20-poly1305", "chacha20-ietf-poly1305",
        "xchacha20-poly1305", "xchacha20-ietf-poly1305", "2022-blake3-aes-128-gcm",
        "2022-blake3-aes-256-gcm", "2022-blake3-chacha20-poly1305", "none", "plain")

    private fun ss(s: String): Link? {
        var body = noName(s).substring(5)
        val q = body.indexOf('?')
        if (q >= 0) {
            val p = query(body.substring(q + 1))
            if (!p["plugin"].isNullOrEmpty()) return null
            body = body.substring(0, q)
        }
        body = body.trimEnd('/')
        val at = body.lastIndexOf('@')
        val userinfo: String; val hp: String
        if (at > 0) {
            var u = try { URLDecoder.decode(body.substring(0, at), "UTF-8") } catch (_: Exception) { body.substring(0, at) }
            if (!u.contains(":")) u = tryB64(u) ?: return null
            userinfo = u; hp = body.substring(at + 1)
        } else {
            val all = tryB64(body) ?: return null
            val a2 = all.lastIndexOf('@'); if (a2 <= 0) return null
            userinfo = all.substring(0, a2); hp = all.substring(a2 + 1)
        }
        val c = userinfo.indexOf(':'); if (c <= 0) return null
        val method = userinfo.substring(0, c).lowercase(); val pass = userinfo.substring(c + 1)
        if (method !in SS_CIPHERS) return null
        val (host, port) = hostPort(hp) ?: return null
        return Link("shadowsocks", host, port, s, keyOf(s), nameOf(s),
            "{\"protocol\":\"shadowsocks\",\"settings\":{\"servers\":[{\"address\":${j(host)},\"port\":$port,\"method\":${j(method)},\"password\":${j(pass)}}]},\"tag\":\"TAG\"}", null)
    }

    private fun socks(s: String): Link? {
        var body = noName(s).substringAfter("://")
        val q = body.indexOf('?'); if (q >= 0) body = body.substring(0, q)
        body = body.trimEnd('/')
        val at = body.lastIndexOf('@')
        var user = ""; var pass = ""; val hp: String
        if (at > 0) {
            val u = try { URLDecoder.decode(body.substring(0, at), "UTF-8") } catch (_: Exception) { body.substring(0, at) }
            val c = u.indexOf(':'); user = if (c >= 0) u.substring(0, c) else u; pass = if (c >= 0) u.substring(c + 1) else ""
            hp = body.substring(at + 1)
        } else hp = body
        val (host, port) = hostPort(hp) ?: return null
        val users = if (user.isEmpty()) "" else ",\"users\":[{\"user\":${j(user)},\"pass\":${j(pass)}}]"
        return Link("socks", host, port, s, keyOf(s), nameOf(s),
            "{\"protocol\":\"socks\",\"settings\":{\"servers\":[{\"address\":${j(host)},\"port\":$port$users}]},\"tag\":\"TAG\"}", null)
    }

    /** streamSettings ایکس‌ری یا null اگر پشتیبانی نمی‌شود؛ دومین خروجی SNI مرحلهٔ ۱ است. */
    private fun stream(net0: String, path: String, host: String, service: String, mode: String, header: String,
                       sec: String, sni: String, fp: String, alpn: String, pbk: String, sid: String, spx: String,
                       insecure: Boolean, address: String): Pair<String, String?>? {
        var net = net0.lowercase(); if (net == "" || net == "raw") net = "tcp"
        if (net == "splithttp") net = "xhttp"
        val sb = StringBuilder("{\"network\":${j(net)}")
        when (net) {
            "tcp" -> {
                if (header.lowercase() == "http")
                    sb.append(",\"tcpSettings\":{\"header\":{\"type\":\"http\",\"request\":{\"path\":[${j(path.ifEmpty { "/" })}]" +
                        (if (host != "") ",\"headers\":{\"Host\":[${host.split(',').joinToString(",") { j(it.trim()) }}]}" else "") + "}}}")
                else if (header.isNotEmpty() && header != "none") return null
            }
            "ws" -> sb.append(",\"wsSettings\":{\"path\":${j(path.ifEmpty { "/" })}" + (if (host != "") ",\"host\":${j(host)}" else "") + "}")
            "httpupgrade" -> sb.append(",\"httpupgradeSettings\":{\"path\":${j(path.ifEmpty { "/" })}" + (if (host != "") ",\"host\":${j(host)}" else "") + "}")
            "xhttp" -> sb.append(",\"xhttpSettings\":{\"path\":${j(path.ifEmpty { "/" })}" + (if (host != "") ",\"host\":${j(host)}" else "") + ",\"mode\":${j(mode.ifEmpty { "auto" })}}")
            "grpc" -> sb.append(",\"grpcSettings\":{\"serviceName\":${j(service)}" + (if (mode == "multi") ",\"multiMode\":true" else "") + "}")
            else -> return null
        }
        val server = when {
            sni != "" -> sni
            host != "" && net != "grpc" -> host.split(',')[0].trim()
            else -> address
        }
        var tlsSni: String? = null
        if (sec == "tls") {
            sb.append(",\"security\":\"tls\",\"tlsSettings\":{\"serverName\":${j(server)}" +
                (if (insecure) ",\"allowInsecure\":true" else "") +
                (if (fp != "") ",\"fingerprint\":${j(fp)}" else "") +
                (if (alpn != "") ",\"alpn\":[${alpn.split(',').map { it.trim() }.filter { it.isNotEmpty() }.joinToString(",") { j(it) }}]" else "") + "}")
            tlsSni = server
        } else if (sec == "reality") {
            if (pbk.isEmpty()) return null
            sb.append(",\"security\":\"reality\",\"realitySettings\":{\"serverName\":${j(server)},\"fingerprint\":${j(fp.ifEmpty { "chrome" })},\"publicKey\":${j(pbk)},\"shortId\":${j(sid)}" +
                (if (spx != "") ",\"spiderX\":${j(spx)}" else "") + "}")
            tlsSni = server
        }
        sb.append("}")
        return sb.toString() to tlsSni
    }

    /** base64 استاندارد یا URL-safe با/بدون padding → متن UTF-8؛ null اگر base64 نیست. */
    fun tryB64(s0: String?): String? {
        if (s0.isNullOrEmpty()) return null
        var s = s0.trim().replace('-', '+').replace('_', '/')
        if (s.any { !(it.isLetterOrDigit() && it.code < 128 || it == '+' || it == '/' || it == '=') }) return null
        s = s.trimEnd('='); s += "=".repeat((4 - s.length % 4) % 4)
        return try { String(Base64.getDecoder().decode(s), Charsets.UTF_8) } catch (_: Exception) { null }
    }

    /** شیء JSON تخت (مقدار رشته/عدد/بولین) → نقشه؛ برای لینک vmess کافی است. */
    fun flatJson(js0: String): Map<String, String>? {
        val js = js0.trim()
        if (js.length < 2 || js[0] != '{') return null
        val d = HashMap<String, String>()
        var i = 1
        fun skip() { while (i < js.length && js[i].isWhitespace()) i++ }
        fun str(): String? {
            if (i >= js.length || js[i] != '"') return null
            i++; val sb = StringBuilder()
            while (i < js.length && js[i] != '"') {
                if (js[i] == '\\' && i + 1 < js.length) {
                    val e = js[++i]
                    when (e) {
                        'u' -> if (i + 4 < js.length) { sb.append(js.substring(i + 1, i + 5).toIntOrNull(16)?.toChar() ?: '?'); i += 4 } else sb.append('u')
                        'n' -> sb.append('\n'); 't' -> sb.append('\t'); 'r' -> sb.append('\r')
                        'b' -> sb.append('\b'); 'f' -> sb.append('\u000C'); else -> sb.append(e)
                    }
                } else sb.append(js[i])
                i++
            }
            i++; return sb.toString()
        }
        while (i < js.length) {
            skip(); if (i >= js.length) return null
            if (js[i] == '}') return d
            if (js[i] == ',') { i++; continue }
            val k = str() ?: return null
            skip(); if (i >= js.length || js[i] != ':') return null
            i++; skip(); if (i >= js.length) return null
            val v: String = if (js[i] == '"') str() ?: return null
            else { val st = i; while (i < js.length && js[i] != ',' && js[i] != '}') i++; js.substring(st, i).trim().let { if (it == "null") "" else it } }
            d[k.lowercase()] = v
        }
        return null
    }

    /** رشتهٔ JSON. */
    fun j(s: String?): String {
        val sb = StringBuilder("\"")
        for (ch in s ?: "") sb.append(when (ch) {
            '"' -> "\\\""; '\\' -> "\\\\"
            else -> if (ch.code < 0x20) "\\u%04x".format(ch.code) else ch.toString()
        })
        return sb.append('"').toString()
    }

    fun outboundOf(l: Link, tag: String) = l.outbound.replace("\"tag\":\"TAG\"", "\"tag\":${j(tag)}")

    /** ایکس‌ری اسکن مرحلهٔ ۲: برای هر کانفیگ یک SOCKS ورودی (basePort+i) به outbound خودش. */
    fun scanConfig(links: List<Link>, basePort: Int): String {
        val sb = StringBuilder("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"}," + XRAY_POLICY + "\"dns\":" + DNS_JSON + ",\"inbounds\":[")
        sb.append(links.mapIndexed { i, _ -> "{\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":${basePort + i},\"settings\":{\"udp\":false},\"tag\":\"in-$i\"}" }.joinToString(","))
        sb.append("],\"outbounds\":[").append(links.mapIndexed { i, l -> outboundOf(l, "s-$i") }.joinToString(","))
        sb.append("],\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[")
        sb.append(links.mapIndexed { i, _ -> "{\"type\":\"field\",\"inboundTag\":[\"in-$i\"],\"outboundTag\":\"s-$i\"}" }.joinToString(","))
        sb.append("]}}")
        return sb.toString()
    }

    /**
     * امتیاز نهایی (کمتر بهتر، همان FreeConfig.Score ویندوز): تأخیر trace + زمان معادل دانلود کامل BW_BYTES با سرعت
     * اندازه‌گیری‌شده (سقف ۶ ثانیه)؛ دانلود صفر = ۷ ثانیه (بدترینِ اندازه‌گیری‌شده‌ها). پس ۸KB در ۵۰۰ms خیلی عقب‌تر از ۲۵۰KB در ۵۰۰ms است —
     * قبلاً اندروید اصلاً throughput نمی‌سنجید و کانفیگِ سریع‌جواب‌ولی‌کُند برنده می‌شد.
     */
    fun score(delayMs: Int, bytes: Long, dlMs: Int): Double {
        val dl = if (bytes > 0 && dlMs > 0)
            minOf(6000.0, maxOf(dlMs.toDouble(), BW_BYTES.toDouble() * dlMs / bytes)) else 7000.0
        return delayMs + dl
    }

    /** امتیاز با امکان «اندازه‌گیری‌نشده» (بیرون از STAGE3_COUNT برتر): مثل ویندوز همیشه پشت اندازه‌گیری‌شده‌ها. */
    fun rankScore(delayMs: Int, bytes: Long?, dlMs: Int): Double =
        if (bytes == null) 1_000_000.0 + delayMs else score(delayMs, bytes, dlMs)

    /** هزینهٔ balancer رتبهٔ i (ایکس‌ری RTT × √cost را می‌سنجد → ۱×،۲×،۳×،۴×). */
    fun cost(rank: Int) = if (rank == 0) 1 else 16 shl ((rank - 1) * 2)   // speed S1: 1/16/64/256, backup needs >=4x RTT

    /** Windows FreeConfig.ViaTag: SOCKS outbound the free servers are dialed through (not matched by the balancer's "f-" selector). */
    const val VIA_TAG = "via"
    /** Windows FreeConfig.Via: proxySettings transportLayer keeps each config's own TLS/transport. */
    fun via(outbound: String, dialVia: Int): String =
        if (dialVia <= 0 || outbound.isEmpty() || outbound[0] != '{') outbound
        else "{\"proxySettings\":{\"tag\":\"$VIA_TAG\",\"transportLayer\":true}," + outbound.substring(1)

    /**
     * موتور اتصال: SOCKS روی port → balancer روی بهترین (f-0) و پشتیبان‌های گرم.
     * [dialVia] > 0 (Windows 0.12.0-free-route): every free server is dialed through that SOCKS port
     * (Direct «کانفیگ رایگان» exit: rah-outline's ByeDPI bypass), 0 = the user's own internet.
     */
    fun engineConfig(ranked: List<Link>, port: Int, dialVia: Int = 0): String {
        val use = ranked.take(1 + BACKUPS)
        val sb = StringBuilder("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"}," + XRAY_POLICY + "\"dns\":" + DNS_JSON + ",")
        sb.append("\"inbounds\":[{\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":$port,\"settings\":{\"udp\":true},\"tag\":\"socks-in\"}],")
        sb.append("\"outbounds\":[").append(use.mapIndexed { i, l -> via(outboundOf(l, "f-$i"), dialVia) }.joinToString(","))
        if (dialVia > 0) sb.append(",{\"protocol\":\"socks\",\"settings\":{\"servers\":[{\"address\":\"127.0.0.1\",\"port\":$dialVia}]},\"tag\":\"$VIA_TAG\"}")
        sb.append("],")
        sb.append("\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[{\"type\":\"field\",\"inboundTag\":[\"socks-in\"],\"balancerTag\":\"free\"}],")
        sb.append("\"balancers\":[{\"tag\":\"free\",\"selector\":[\"f-\"],\"fallbackTag\":\"f-0\",\"strategy\":{\"type\":\"leastLoad\",\"settings\":{\"expected\":1,\"costs\":[")
        sb.append(use.mapIndexed { i, _ -> "{\"regexp\":false,\"match\":\"f-$i\",\"value\":${cost(i)}}" }.joinToString(","))
        sb.append("]}}}]},")
        sb.append("\"observatory\":{\"subjectSelector\":[\"f-\"],\"probeUrl\":${j(OBSERVE_URL)},\"probeInterval\":${j(OBSERVE_INTERVAL)},\"enableConcurrency\":true}}")
        return sb.toString()
    }
}
