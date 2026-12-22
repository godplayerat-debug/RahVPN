package com.rahvpn.app

/**
 * حالت‌های اتصال. ترتیب ثابت است (اندیس در تنظیمات و تست CI ذخیره می‌شود)؛ حالت تازه فقط به آخر اضافه شود.
 * Gool (WARP در WARP) فقط در اندروید حالت جدا دارد؛ در ویندوز فقط عضو «خودکار» است.
 */
enum class Mode { Auto, Foreign, WireGuard, Masque, Psiphon, Gool, Direct, Outline, Hybrid,
    /** 0.12.0 (پورت 0.12.0-free-configs ویندوز): «کانفیگ رایگان» — فقط دستی، هرگز در خودکار؛ به آخر اضافه شد تا اندیس‌های ذخیره‌شده بمانند. */
    Free }

/** یک گزینهٔ قابل انتخاب: شناسهٔ ثابت (برای موتور و تنظیمات)، عنوان فارسی و توضیح یک‌خطی (هم‌منطق Methods.cs). */
class Opt(val id: String, val title: String, val desc: String)

/** تنظیمات Outline و اتصال مستقیم (ByeDPI) — همان شناسه‌ها و متن‌های Methods.cs ویندوز. */
object Methods {
    val BRANCHES = arrayOf(
        Opt("race", "هر دو هم‌زمان (مسابقه)", "شاخهٔ Psiphon و شاخهٔ NAT64 با هم شروع می‌شوند؛ اولی که واقعاً وصل شد می‌ماند"),
        Opt("nat64", "فقط NAT64", "بدون سرور: با IPv6 از دروازهٔ عمومی NAT64 خارج می‌شوید (بدون IPv6 اجرا نمی‌شود)"),
        Opt("psiphon", "فقط Psiphon", "Psiphon از داخل همین راهبرد عبور (و با IPv6 از NAT64) به سرورهایش وصل می‌شود"))

    val DIRECT_STRATEGIES = arrayOf(
        Opt("auto", "خودکار (پیشنهادی)", "برای هر سایت ترکیب‌ها را یکی‌یکی امتحان می‌کند و راهِ جواب‌داده را به خاطر می‌سپارد"),
        Opt("tlsrec", "دو رکورد TLS پیش از حرف آخر SNI", "ClientHello در دو رکورد TLS فرستاده می‌شود؛ برش درست قبل از آخرین حرف نام سایت"),
        Opt("split1", "برش بعد از حرف اول SNI", "بستهٔ TCP درست بعد از اولین حرف نام سایت دو تکه می‌شود"),
        Opt("splitrec", "برش بسته + رکورد TLS", "برش TCP بعد از حرف اول به‌علاوهٔ برش رکورد TLS داخل نام سایت"),
        Opt("disorder", "جابه‌جایی ترتیب (disorder)", "تکهٔ اول با TTL کوتاه می‌رود و بعد از بقیه می‌رسد؛ فیلتر ترتیب را گم می‌کند"),
        Opt("oob", "بایت خارج از باند (OOB)", "یک بایت اضافی با پرچم URG وسط نام سایت؛ سرور آن را دور می‌اندازد، فیلتر نه"),
        Opt("snisplit", "برش بسته وسط SNI", "بستهٔ TCP درست وسط نام سایت دو تکه می‌شود"),
        Opt("multisplit", "چندبرشی", "نام سایت در چند بستهٔ TCP کوچک پخش می‌شود"),
        Opt("dns", "فقط DNS رمزشده (DoH)", "بدون دستکاری بسته؛ فقط DNS رمزشده تا جواب جعلی فیلتر دور زده شود"))

    val OUTLINE_TLS = arrayOf(
        Opt("auto", "جستجوی خودکار (پیشنهادی)", "همهٔ ترکیب‌های DNS رمزشده و تکه‌تکه کردن TLS را هم‌زمان امتحان و بهترین را انتخاب می‌کند"),
        Opt("tlsfrag:1", "تکه‌تکه کردن رکورد TLS", "ClientHello بعد از بایت اول به دو رکورد TLS شکسته می‌شود"),
        Opt("split:1", "برش بستهٔ TCP", "اولین بستهٔ TCP بعد از بایت اول دو تکه می‌شود"),
        Opt("split:2,20*5", "چندبرشی TCP", "ClientHello در بیست تکهٔ پنج‌بایتی فرستاده می‌شود"),
        Opt("disorder:0|split:1", "جابه‌جایی ترتیب (disorder)", "تکهٔ اول با TTL یک می‌رود و دوباره فرستاده می‌شود"),
        Opt("tlsfrag:1|split:2", "رکورد TLS + برش TCP", "هر دو روش با هم"),
        Opt("none", "بدون تکه‌تکه کردن", "فقط DNS رمزشده (و NAT64)؛ برای شبکه‌هایی که فقط DNS را فیلتر می‌کنند"))

    val OUTLINE_DNS = arrayOf(
        Opt("auto", "جستجوی خودکار (پیشنهادی)", "چند DoH/DoT از اپراتورهای مختلف مسابقه می‌دهند؛ اولی که جواب درست داد انتخاب می‌شود"),
        Opt("https:8.8.8.8", "DoH گوگل (8.8.8.8)", "DNS روی HTTPS به آدرس IP، بدون نام قابل فیلتر"),
        Opt("https:9.9.9.9", "DoH Quad9 (9.9.9.9)", "DNS روی HTTPS؛ اپراتور غیر از کلادفلر"),
        Opt("https:1.1.1.1", "DoH کلادفلر (1.1.1.1)", "DNS روی HTTPS؛ کلادفلر در ایران ممکن است کند شده باشد"),
        Opt("https:dns.adguard-dns.com@94.140.14.14:443", "DoH AdGuard", "DNS روی HTTPS از اپراتوری دیگر"),
        Opt("tls:8.8.8.8", "DoT گوگل (پورت 853)", "DNS روی TLS"),
        Opt("tcp:8.8.8.8:53", "DNS روی TCP", "بدون رمز؛ فقط وقتی فیلتر فقط UDP را دستکاری می‌کند"))

    /** دفتر دروازه‌های عمومی NAT64 برای rah-outline (همان Nat64Book ویندوز). */
    val NAT64_BOOK = arrayOf(
        "level66-de" to "2001:67c:2960:6464::", "trex-fi" to "2001:67c:2b0:db32:0:1::", "nat64net-uk" to "2a00:1098:2b::",
        "nat64net-uk2" to "2a00:1098:2c:1::", "nat64net-de" to "2a01:4f8:c2c:123f:64::", "nat64net-fi" to "2a01:4f9:c010:3f02:64::",
        "ztvi-us" to "2602:fc59:b0:64::")
    val nat64Arg get() = NAT64_BOOK.joinToString(",") { "${it.first}=${it.second}" }

    /** پیشوندهای /96 سرویس عمومی NAT64 برای روش‌های WARP روی NAT64 (Candidate.Nat64Prefixes ویندوز). */
    val NAT64_PREFIXES = arrayOf("de" to "2a01:4f8:c2c:123f:64::", "fi" to "2a01:4f9:c010:3f02:64::", "uk" to "2a00:1098:2b::")

    fun find(l: Array<Opt>, id: String?) = l.firstOrNull { it.id == id } ?: l[0]
}

/**
 * v0.11.0: «راه خروج» دستی هر حالت. هر بخش یک کلید ثابت (همان کلید تنظیمات)، عنوان، گزینه‌ها و — اگر گزینهٔ Psiphon دارد —
 * کلید کشور Psiphon. بخش تازه (مثلاً بخش سوم Hybrid برای گوگل) فقط یک سطر به [sections] اضافه می‌کند.
 */
class RouteSection(val key: String, val title: String, val options: Array<Opt>, val regionKey: String? = null)

object Routes {
    /** 0.12.0 (پورت Methods.FreeRoute ویندوز): شناسهٔ راه خروج «کانفیگ رایگان» در همهٔ فهرست‌های دستی؛ هرگز در «خودکار». */
    const val FREE = "free"
    /** کلید کشور «کانفیگ رایگان» (همان ویندوز free.country). */
    const val FREE_COUNTRY_KEY = FreeConfig.KEY
    /** 0.12.0-free-route: آیا راه خروج این حالت «کانفیگ رایگان» است (ردیف کشور کانفیگ نشان داده می‌شود)؟ */
    fun usesFree(m: Mode, o: MethodOpts) = m == Mode.Free || sections(m).any { o.pick(it.key) == FREE }
    /** 0.12.1-opera (همان Methods.OperaRoute ویندوز): شناسهٔ راه خروج «Opera» در همان فهرست‌های دستی؛ هرگز در «خودکار». Opera همیشه از داخل روش انتخابی وصل می‌شود. */
    const val OPERA = OperaPlan.ID
    /** کلید منطقهٔ Opera (همان ویندوز opera.region). */
    const val OPERA_REGION_KEY = OperaPlan.KEY
    /** Outline و اتصال مستقیم: شناسه‌ها همان شاخه‌های قدیمی (race/psiphon/nat64) تا تنظیمات ذخیره‌شده بماند. */
    val EXIT = arrayOf(
        Opt("race", "خودکار (پیشنهادی)", "مستقیم واقعی (بدون سرور)، Psiphon و (با IPv6) NAT64 هم‌زمان؛ اولی که واقعاً وصل شد می‌ماند"),
        Opt("direct", "مستقیم (بدون سرور)", "فقط اینترنت خود شما با همین راهبرد عبور؛ بدون NAT64 و بدون Psiphon (خروجی ایران)"),
        Opt("psiphon", "Psiphon", "خروج با Psiphon از داخل همین راهبرد عبور؛ کشور خروج را پایین‌تر انتخاب کنید"),
        Opt("nat64", "NAT64", "خروج از دروازهٔ عمومی NAT64 (سرور عمومی دیگران؛ مستقیم نیست) — فقط با اینترنت IPv6"),
        // 0.12.0 (پورت 0.12.0-free-route ویندوز، درخواست مالک ۲۰۲۶-۱۲-۲۲): «کانفیگ رایگان» مثل Psiphon / NAT64 — xray با کانفیگ انتخاب‌شده از داخل همین موتور
        Opt(FREE, "کانفیگ رایگان", "خروج از سرورهای عمومی «کانفیگ رایگان» که از داخل همین راهبرد عبور وصل می‌شوند (مستقیم نیست)؛ کشور در حالت «کانفیگ رایگان»"),
        // 0.12.1-opera (درخواست مالک ۲۰۲۶-۱۲-۲۲): «Opera» مثل «کانفیگ رایگان» — opera-proxy از داخل راه عبور همین موتور به پراکسی رایگان Opera وصل می‌شود
        Opt(OPERA, "Opera", "خروج از سرورهای رایگان Opera که از داخل همین راهبرد عبور وصل می‌شوند (مستقیم نیست)؛ منطقه پایین‌تر"))
    /**
     * 0.11.9 (پورت 0.11.6 exit-prefs ویندوز، Methods.DirectModeBranches — درخواست کاربر ۲۰۲۶-۱۲-۱۹): «راه خروج» حالت «اتصال مستقیم»
     * دوباره چهار گزینه با برچسب صادق و پیش‌فرض «خودکار» (مستقیم بی‌سرور، Psiphon و با IPv6 NAT64 با هم؛ خروجی خارجی ترجیح دارد).
     * 0.11.6a (پورت 07d1fd2) آن را به «فقط مستقیم» کوتاه کرده بود؛ ویندوز همان را در 55ee3f3 برگرداند.
     */
    val DIRECT_EXIT = arrayOf(
        Opt("race", "خودکار (پیشنهادی)", "مستقیم بی‌سرور، Psiphon و (با IPv6) NAT64 با هم سنجیده می‌شوند؛ خروجی خارجی ترجیح دارد"),
        Opt("direct", "مستقیم (بدون سرور)", "فقط اینترنت خود شما با همین راهبرد عبور؛ بدون NAT64 و بدون Psiphon (خروجی ایران)"),
        Opt("psiphon", "از راه Psiphon (با سرور)", "عبور با همین راهبرد و خروج از سرورهای Psiphon (مستقیم نیست)؛ کشور خروج را پایین‌تر انتخاب کنید"),
        Opt("nat64", "از راه NAT64 (دروازهٔ عمومی)", "خروج از دروازهٔ عمومی NAT64 (سرور عمومی دیگران؛ مستقیم نیست) — فقط با اینترنت IPv6"),
        Opt(FREE, "از راه کانفیگ رایگان (با سرور)", "خروج از سرورهای عمومی «کانفیگ رایگان» که از داخل ByeDPI وصل می‌شوند (مستقیم نیست)؛ کشور در حالت «کانفیگ رایگان»"),
        Opt(OPERA, "از راه Opera (با سرور)", "خروج از سرورهای رایگان Opera که از داخل ByeDPI وصل می‌شوند (مستقیم نیست)؛ منطقه پایین‌تر"))
    /** WireGuard / MASQUE / بخش WARP حالت Hybrid: WARP از چه راهی وصل شود. */
    val WARP = arrayOf(
        Opt("auto", "خودکار (پیشنهادی)", "WARP مستقیم، WARP روی NAT64 (با IPv6) و WARP از داخل Psiphon هم‌زمان؛ اولی که وصل شد می‌ماند"),
        Opt("direct", "WARP مستقیم", "اتصال معمولی به دروازه‌های WARP کلادفلر روی IPv4"),
        Opt("nat64", "WARP روی NAT64", "دروازهٔ WARP از راه IPv6 و دروازهٔ عمومی NAT64 (فقط با اینترنت IPv6)"),
        Opt("psiphon", "WARP از داخل Psiphon", "اول Psiphon وصل می‌شود و WARP (MASQUE روی HTTP/2) از داخل آن؛ خروجی WARP است"),
        Opt(FREE, "WARP از داخل کانفیگ رایگان", "اول «کانفیگ رایگان» وصل می‌شود و WARP (MASQUE روی HTTP/2) از داخل آن؛ خروجی WARP است"),
        Opt(OPERA, "Opera از داخل WARP", "اول WARP وصل می‌شود و Opera از داخل آن؛ خروجی سرور Opera است (مستقیم نیست؛ منطقه پایین‌تر)"))
    /** بخش «اتصال مستقیم» حالت Hybrid. */
    val HYBRID_DIRECT = arrayOf(
        Opt("auto", "خودکار (پیشنهادی)", "مثل قبل: اتصال مستقیم واقعی با ByeDPI، بدون هیچ سروری"),
        Opt("direct", "مستقیم (ByeDPI)", "فقط اتصال مستقیم خود شما با شکستن TLS؛ بدون سرور"),
        Opt("nat64", "روی NAT64", "سهم «مستقیم» از دروازهٔ عمومی NAT64 خارج می‌شود (فقط با اینترنت IPv6)"),
        Opt("psiphon", "از داخل Psiphon", "سهم «مستقیم» از Psiphon می‌رود؛ کشور خروج را پایین‌تر انتخاب کنید"),
        Opt(FREE, "از داخل کانفیگ رایگان", "این سهم دیگر مستقیم نیست: از سرورهای عمومی «کانفیگ رایگان» می‌رود (کشور در حالت «کانفیگ رایگان»)"),
        Opt(OPERA, "از راه Opera", "این سهم دیگر مستقیم نیست: از سرورهای Opera می‌رود که از داخل ByeDPI وصل می‌شوند (منطقه پایین‌تر)"))

    fun sections(m: Mode): List<RouteSection> = when (m) {
        Mode.Outline -> listOf(RouteSection("outline.branch", "راه خروج", EXIT, "outline.region"))
        Mode.Direct -> listOf(RouteSection("direct.branch", "راه خروج", DIRECT_EXIT, "direct.region"))
        Mode.WireGuard -> listOf(RouteSection("wg.route", "اتصال WARP", WARP, "wg.region"))
        Mode.Masque -> listOf(RouteSection("masque.route", "اتصال WARP", WARP, "masque.region"))
        Mode.Hybrid -> listOf(RouteSection("hybrid.warp", "اتصال WARP", WARP, "hybrid.warpRegion"),
            RouteSection("hybrid.direct", "بخش اتصال مستقیم", HYBRID_DIRECT, "hybrid.directRegion"))
        else -> emptyList()
    }
    /** همهٔ کلیدها (برای خواندن از تنظیمات). */
    val ALL: List<RouteSection> get() = Mode.values().flatMap { sections(it) }
}

/** انتخاب‌های کاربر برای Outline / اتصال مستقیم و راه خروج دستی هر حالت (route: کلید بخش → شناسه، کلید کشور → کد کشور). */
data class MethodOpts(val outlineBranch: String = "race", val directBranch: String = "race", val outlineTls: String = "auto",
                      val outlineDns: String = "auto", val directStrategy: String = "auto", val route: Map<String, String> = emptyMap()) {
    /** گزینهٔ یک بخش (پیش‌فرض: اولی = خودکار). */
    fun pick(key: String): String = when (key) { "outline.branch" -> outlineBranch; "direct.branch" -> directBranch
        else -> Routes.ALL.firstOrNull { it.key == key }?.let { s -> Methods.find(s.options, route[key]).id } ?: "auto" }
    /** کشور Psiphon یک بخش؛ null = خودکار (هر کشوری). */
    fun region(key: String?): String? = key?.let { route[it] }?.takeIf { it.isNotEmpty() }
    fun with(key: String, id: String): MethodOpts = when (key) { "outline.branch" -> copy(outlineBranch = id); "direct.branch" -> copy(directBranch = id)
        else -> copy(route = route + (key to id)) }
}

/**
 * یک روش در مسابقه (بدون وابستگی به اندروید تا آزمون واحد داشته باشد).
 * kind: aether (یک پروسهٔ aether)، rah (rah-outline با شاخهٔ nat64 یا psiphon)، hybrid.
 */
data class Spec(val kind: Kind, val name: String, val args: String, val port: Int, val delay: Int = 0,
                val helperPort: Int = 0, val engineArgs: String = "", val region: String? = null,
                val warps: List<Spec> = emptyList(), val upstream: Spec? = null,
                /** 0.12.0-free-route: پورت SOCKS xray «کانفیگ رایگان» که این aether از آن می‌گذرد (--upstream)؛ ۰ = هیچ. Hybrid: پورت بالادست مشترک. */
                val freePort: Int = 0,
                /** 0.12.1-opera: روش زیر Opera (Kind.Opera): opera-proxy روی port از SOCKS همین روش (under.port) شماره می‌گیرد. */
                val under: Spec? = null) {
    /** Xray (0.12.0): «کانفیگ رایگان» — یک پروسهٔ libxray.so با کانفیگ انتخاب‌شده و پشتیبان‌های گرم. Opera (0.12.1): libopera.so روی روش under. */
    enum class Kind { Aether, Rah, Hybrid, Xray, Opera }
    /** 0.12.1-opera: راه خروج Opera (opera-proxy روی روش under). */
    val opera get() = kind == Kind.Opera
    /** 0.12.1-opera: راه عبور rah-outline زیر Opera («…-opera-via»): آماده = تمام (بی NAT64، بی آزمون خروجی خودش). */
    val operaBranch get() = kind == Kind.Rah && name.endsWith("-opera-via")
    /** 0.12.0-free-route: شاخهٔ Outline / مستقیم با خروج «کانفیگ رایگان» (xray روی port که از rah-outline روی helperPort می‌گذرد). */
    val freeBranch get() = kind == Kind.Rah && name.endsWith("-free")
    val psiphon get() = name.contains("psiphon")
    /** 0.11.6a: مستقیمِ واقعی (outline-pure / direct-pure): بدون NAT64 و بدون Psiphon، خروجی = اینترنت خود کاربر. */
    val pure get() = kind == Kind.Rah && name.endsWith("-pure")
    /** WARP از داخل Psiphon (aether --psiphon-reverse): خروجی WARP است، نه Psiphon. */
    val reverse get() = "--psiphon-reverse" in args.split(" ")
    val nat64 get() = kind == Kind.Rah && !psiphon && !pure && !freeBranch && !operaBranch || kind == Kind.Aether && name.contains("nat64")
    /** خروجی غیرایرانی؟ (ویندوز: Psiphon || Nat64؛ روش‌های بدون سرور همیشه؛ gool/mim «WARP روی WARP» خروجی ایران دارند) */
    val foreign get() = when (kind) { Kind.Opera -> true; Kind.Aether -> psiphon || nat64; Kind.Rah -> !pure; Kind.Hybrid -> false; Kind.Xray -> true }   // کانفیگ رایگان: فقط خروجی غیرایرانیِ تأییدشده (FreeConfig.exitOk)
}

/** کاندیداهای هر حالت — ترجمهٔ مستقیم Candidate.For در Engines.cs ویندوز (v0.12.0). */
object Plan {
    const val FREE = Routes.FREE
    const val OPERA = Routes.OPERA   // 0.12.1-opera
    /** 0.12.0-free-route (پورت‌های RoutePlan ویندوز): WARP از داخل کانفیگ رایگان (aether 10824 روی xray 10892؛ ترکیبی aether 10864 روی xray 10894)،
     * بخش «مستقیم» ترکیبی از کانفیگ رایگان (xray 10874)، راه خروج Outline / مستقیم (xray 10848 / 10858 از داخل rah-outline 10876 / 10878). */
    const val FREE_WARP_PORT = 10824; const val FREE_WARP_XRAY_PORT = 10892; const val HYBRID_FREE_WARP_XRAY_PORT = 10894; const val HYBRID_UP_FREE_PORT = 10874
    const val FREE_OUTLINE_PORT = 10848; const val FREE_OUTLINE_HELPER = 10876; const val FREE_DIRECT_PORT = 10858; const val FREE_DIRECT_HELPER = 10878
    /** 0.12.0-free-route: آرگومان aether برای WARP از داخل کانفیگ رایگان (MASQUE روی HTTP/2 روی TCP است، پس هر کانفیگی آن را می‌برد). */
    fun freeUpstream(xrayPort: Int) = "--masque --h2 --upstream socks5://127.0.0.1:$xrayPort"
    /** 0.11.9 (PsiphonPlan ویندوز b8917b7): میدانی ۲۰۲۶-۱۲-۱۸ — خروج تصادفی Psiphon (US) ۱٫۱ تا ۱٫۶ ثانیه تا کلادفلر، هلند ۰٫۴۵ ثانیه. */
    const val PSIPHON_NEAR_REGION = "NL"; const val PSIPHON_NEAR_NAME = "psiphon-nl"; const val PSIPHON_NEAR_PORT = 10822
    /** مهلت مسابقه (ثانیه) برای هر حالت، همان ویندوز. */
    fun deadline(m: Mode) = when (m) { Mode.Outline, Mode.Direct -> 180; Mode.Hybrid -> 150; else -> 90 }

    fun specs(m: Mode, v6: Boolean, region: String?, o: MethodOpts = MethodOpts(), hasPsiphon: Boolean = true): List<Spec> {
        val l = ArrayList<Spec>()
        // 0.12.0 (پورت 0.12.0-free-configs ویندوز): «کانفیگ رایگان» یک روش دستی است (هرگز در خودکار / خروجی غیرایرانی)
        if (m == Mode.Free) { l.add(Spec(Spec.Kind.Xray, "free", "", FreeConfig.ENGINE_PORT)); return l }
        if (m == Mode.Hybrid) { l.add(hybrid(v6, o, hasPsiphon)); return l }
        fun a(ms: Array<Mode>, n: String, args: String, port: Int, d: Int = 0) { if (m in ms) l.add(Spec(Spec.Kind.Aether, n, args, port, d)) }
        val auto = Mode.Auto; val fo = Mode.Foreign
        // فقط رفع فیلتر (خروجی معمولاً ایران)؛ در «خروجی غیرایرانی» اجرا نمی‌شوند (v0.10.6 ویندوز). Gool: حالت جدای اندروید.
        a(arrayOf(auto, Mode.Gool), "gool", "--gool", 10811)
        a(arrayOf(auto, Mode.Gool), "mim", "--mim --h2", 10814)
        a(arrayOf(auto, Mode.Gool), "gool-classic", "--gool-classic", 10815)
        var np = 10830
        val n64 = if (m == auto && !v6) arrayOf(fo) else arrayOf(auto, fo)   // در خودکار فقط وقتی IPv6 هست
        for ((cc, pre) in Methods.NAT64_PREFIXES) {
            a(n64, "wg-nat64-$cc", "--wg --peer [${pre}a29f:c001]:2408", np++)          // 162.159.192.1:2408
            a(n64, "masque-nat64-$cc", "--masque --h2 --peer [${pre}a29f:c601]:443", np++) // 162.159.198.1:443
        }
        if (m == Mode.WireGuard || m == Mode.Masque) { warpMode(l, m, v6, o, hasPsiphon); return l }
        a(arrayOf(auto), "wg", "--wg", 10813)
        a(arrayOf(auto), "masque", "--masque --h2", 10812)
        a(arrayOf(auto), "masque-h3", "--masque", 10818, 5)
        // Outline و اتصال مستقیم (ByeDPI)، هر کدام با دو شاخه: NAT64 (فقط با IPv6) و Psiphon از داخل راهبرد
        if (m == auto || m == Mode.Outline || m == Mode.Direct) {
            fun r(method: String, branch: String, port: Int, helperPort: Int) {
                val mine = m == auto || (m == Mode.Outline && method == "outline") || (m == Mode.Direct && method == "direct")
                if (!mine) return
                val sel = if (method == "outline") o.outlineBranch else o.directBranch
                if (branch !in rahBranches(method, sel, m == auto, v6, hasPsiphon)) return
                val ea = if (method == "direct") "-direct-strategy " + (if (m == auto) "auto" else o.directStrategy)
                    else if (m == auto) "-tls auto -dns auto" else "-tls ${o.outlineTls} -dns ${o.outlineDns}"
                val rg = if (branch == "psiphon" && m != auto && sel == "psiphon") o.region(if (method == "outline") "outline.region" else "direct.region") else null
                // 0.12.1-opera: Opera از داخل راه عبور همین موتور — rah-outline (بی NAT64، بی Psiphon) روی helperPort، opera-proxy روی port
                if (branch == OPERA) { l.add(OperaPlan.over("$method-$branch", port, Spec(Spec.Kind.Rah, "$method-opera-via", "", helperPort, helperPort = helperPort, engineArgs = ea))); return }
                l.add(Spec(Spec.Kind.Rah, "$method-$branch", "", port, helperPort = helperPort, engineArgs = ea, region = rg))
            }
            // 0.12.0-free-route: xray روی port (کانفیگ رایگان) که از راه عبور rah-outline روی helperPort شماره می‌گیرد (ciadpi روی helper+1)
            r("outline", FREE, FREE_OUTLINE_PORT, FREE_OUTLINE_HELPER)
            r("direct", FREE, FREE_DIRECT_PORT, FREE_DIRECT_HELPER)
            r("outline", OPERA, OperaPlan.OUTLINE_PORT, OperaPlan.OUTLINE_VIA)   // 0.12.1-opera
            r("direct", OPERA, OperaPlan.DIRECT_PORT, OperaPlan.DIRECT_VIA)
            r("outline", "pure", 10846, 10846)
            r("outline", "nat64", 10840, 10840)
            r("outline", "psiphon", 10844, 10842)
            r("direct", "pure", 10856, 10856)    // ciadpi روی 10857
            r("direct", "nat64", 10850, 10850)   // ciadpi روی 10851
            r("direct", "psiphon", 10854, 10852) // ciadpi روی 10853
        }
        if (hasPsiphon) {
            val pr = if (m == Mode.Psiphon && !region.isNullOrEmpty()) " --psiphon-region $region" else ""
            // خروجی واقعاً خارجی: aether → warp → psiphon؛ در «خروجی غیرایرانی» هم (اگر NAT64 وصل نشد)
            a(arrayOf(auto, fo, Mode.Psiphon), "warp-psiphon", "--masque --h2 --psiphon$pr", 10816)
            a(arrayOf(auto, fo, Mode.Psiphon), "wg-psiphon", "--wg --psiphon$pr", 10819)
            a(arrayOf(auto, Mode.Psiphon), "psiphon", "--psiphon-only$pr", 10817)
            // 0.11.9 (پورت PsiphonPlan ویندوز b8917b7): بی کشور انتخابی، یک Psiphon دوم با خروج نزدیک (هلند) با خروج تصادفی مسابقه می‌دهد؛
            // هر دو در خانوادهٔ Psiphon‌اند، پس مرحلهٔ ۱ کم‌تأخیرتر را نگه می‌دارد. کشور انتخابی = فقط یک نامزد.
            if (pr.isEmpty()) a(arrayOf(auto, Mode.Psiphon), PSIPHON_NEAR_NAME, "--psiphon-only --psiphon-region $PSIPHON_NEAR_REGION", PSIPHON_NEAR_PORT)
            a(arrayOf(auto, Mode.Psiphon), "psiphon-cdn", "--psiphon-only --psiphon-mode cdn$pr", 10820)
        }
        return l
    }

    /**
     * 0.11.6a (پورت RoutePlan.RahBranches/ModeBranches ویندوز 07d1fd2): شاخه‌های هر روش rah-outline.
     * خودکار: NAT64 (با IPv6) و Psiphon مثل قبل. Outline و (0.11.9، exit-prefs) «اتصال مستقیم»: race = pure + NAT64 (با IPv6) + Psiphon،
     * direct = pure، psiphon / nat64 = همان شاخه.
     */
    fun rahBranches(method: String, sel: String, autoMode: Boolean, v6: Boolean, hasPsiphon: Boolean): List<String> {
        // 0.12.0-free-route: فقط شاخهٔ کانفیگ رایگان (از داخل راه عبور همین موتور)؛ هرگز در خودکار
        if (!autoMode && sel == FREE) return listOf(FREE)
        if (!autoMode && sel == OPERA) return listOf(OPERA)   // 0.12.1-opera: فقط شاخهٔ Opera (از داخل راه عبور همین موتور)؛ هرگز در خودکار
        val s = if (autoMode) "legacy" else if (sel != "direct" && sel != "psiphon" && sel != "nat64") "race" else sel
        val l = ArrayList<String>()
        if (s == "race" || s == "direct") l.add("pure")
        if (v6 && (s == "race" || s == "nat64" || s == "legacy")) l.add("nat64")
        if (hasPsiphon && (s == "race" || s == "psiphon" || s == "legacy")) l.add("psiphon")
        return l
    }

    /** 0.11.9 (RaceJudge.PrefersForeign ویندوز): ترجیح خروجی خارجی (رفع تحریم) در انتخاب نهایی مسابقه — «خودکار» و (exit-prefs) «اتصال مستقیم» با راه خروج «خودکار». */
    fun prefersForeign(m: Mode, directBranch: String?): Boolean = m == Mode.Auto || (m == Mode.Direct && (directBranch.isNullOrEmpty() || directBranch == "race"))

    /** پیشوند NAT64 → نشانی دروازهٔ WARP (WireGuard 162.159.192.1:2408، MASQUE 162.159.198.1:443). */
    fun warpNat64Peer(prefix: String, wg: Boolean) = if (wg) "[${prefix}a29f:c001]:2408" else "[${prefix}a29f:c601]:443"

    /**
     * v0.11.0: حالت WireGuard / MASQUE با «اتصال WARP» دستی. قبلاً فقط WARP مستقیم روی IPv4 بود؛ روی گوشی واقعی (اینترنت همراه با IPv6)
     * دروازه‌های IPv4 جواب نمی‌دادند و این حالت‌ها هرگز وصل نمی‌شدند، در حالی که خودکار با wg-nat64 وصل شد. «خودکار» حالا NAT64
     * (با IPv6) و WARP از داخل Psiphon را هم مسابقه می‌دهد.
     */
    private fun warpMode(l: MutableList<Spec>, m: Mode, v6: Boolean, o: MethodOpts, hasPsiphon: Boolean) {
        val wg = m == Mode.WireGuard
        val sel = o.pick(if (wg) "wg.route" else "masque.route")
        val region = o.region(if (wg) "wg.region" else "masque.region")
        // 0.12.0-free-route: «WARP از داخل کانفیگ رایگان» — فقط وقتی انتخاب شده (هرگز در خودکار)
        if (sel == FREE) { l.add(Spec(Spec.Kind.Aether, "warp-via-free", freeUpstream(FREE_WARP_XRAY_PORT), FREE_WARP_PORT, freePort = FREE_WARP_XRAY_PORT)); return }
        // 0.12.1-opera: «Opera از داخل WARP» — موتور WARP معمولی همین حالت (WireGuard / MASQUE روی HTTP/2) و Opera روی آن
        if (sel == OPERA) { l.add(if (wg) OperaPlan.over("wg-opera", OperaPlan.WARP_PORT, Spec(Spec.Kind.Aether, "wg", "--wg", 10813))
                                  else OperaPlan.over("masque-opera", OperaPlan.WARP_PORT, Spec(Spec.Kind.Aether, "masque", "--masque --h2", 10812))); return }
        if (sel == "auto" || sel == "direct") {
            if (wg) l.add(Spec(Spec.Kind.Aether, "wg", "--wg", 10813))
            else { l.add(Spec(Spec.Kind.Aether, "masque", "--masque --h2", 10812)); l.add(Spec(Spec.Kind.Aether, "masque-h3", "--masque", 10818)) }
        }
        if (sel == "nat64" || sel == "auto" && v6) {
            var np = 10830
            for ((cc, pre) in Methods.NAT64_PREFIXES)
                l.add(if (wg) Spec(Spec.Kind.Aether, "wg-nat64-$cc", "--wg --peer ${warpNat64Peer(pre, true)}", np++)
                      else Spec(Spec.Kind.Aether, "masque-nat64-$cc", "--masque --h2 --peer ${warpNat64Peer(pre, false)}", np++))
        }
        // WireGuard روی UDP است و Psiphon فقط TCP می‌برد؛ پس WARP از داخل Psiphon همیشه MASQUE روی HTTP/2 است
        if ((sel == "psiphon" || sel == "auto") && hasPsiphon)
            l.add(Spec(Spec.Kind.Aether, "warp-via-psiphon", "--masque --h2 --psiphon-reverse", 10821, if (sel == "auto") 5 else 0,
                region = if (sel == "psiphon") region else null))   // کشور فقط وقتی کاربر خودش Psiphon را انتخاب کرده (انتخاب‌گر فقط همان‌جا دیده می‌شود)
    }

    /** موتورهای WARP و بالادست «مستقیم» حالت Hybrid بر اساس دو بخش تنظیمات (بخش سوم بعداً همین‌جا). */
    fun hybrid(v6: Boolean, o: MethodOpts, hasPsiphon: Boolean = true): Spec {
        val ports = intArrayOf(10864, 10866, 10868)
        val warps = ArrayList<Spec>()
        when (val w = o.pick("hybrid.warp")) {
            "nat64" -> { warps.add(Spec(Spec.Kind.Aether, "hybrid-wg-nat64", "--wg --peer ${warpNat64Peer(Methods.NAT64_PREFIXES[0].second, true)}", ports[0]))
                         warps.add(Spec(Spec.Kind.Aether, "hybrid-masque-nat64", "--masque --h2 --peer ${warpNat64Peer(Methods.NAT64_PREFIXES[1].second, false)}", ports[1])) }
            "psiphon" -> warps.add(Spec(Spec.Kind.Aether, "hybrid-warp-via-psiphon", "--masque --h2 --psiphon-reverse", ports[0], region = o.region("hybrid.warpRegion")))
            FREE -> warps.add(Spec(Spec.Kind.Aether, "hybrid-warp-via-free", freeUpstream(HYBRID_FREE_WARP_XRAY_PORT), ports[0], freePort = HYBRID_FREE_WARP_XRAY_PORT))   // 0.12.0-free-route
            // 0.12.1-opera: بخش WARP = Opera از داخل یک WireGuard (نشانی‌های BPB خودش)؛ موتور Hybrid به Opera شماره می‌گیرد
            OPERA -> warps.add(OperaPlan.over("hybrid-wg-opera", OperaPlan.HYBRID_WARP_PORT, Spec(Spec.Kind.Aether, "hybrid-wg", "--wg", ports[0])))
            else -> {   // auto / direct: دو موتور مثل قبل؛ خودکار با IPv6 یک WireGuard روی NAT64 هم اضافه می‌کند
                warps.add(Spec(Spec.Kind.Aether, "hybrid-wg", "--wg", ports[0])); warps.add(Spec(Spec.Kind.Aether, "hybrid-masque", "--masque --h2", ports[1]))
                if (w == "auto" && v6) warps.add(Spec(Spec.Kind.Aether, "hybrid-wg-nat64", "--wg --peer ${warpNat64Peer(Methods.NAT64_PREFIXES[0].second, true)}", ports[2]))
            }
        }
        val up = when (o.pick("hybrid.direct")) {
            "nat64" -> Spec(Spec.Kind.Rah, "hybrid-up-nat64", "", 10870, helperPort = 10870, engineArgs = "-tls auto -dns auto")
            "psiphon" -> if (hasPsiphon) Spec(Spec.Kind.Aether, "hybrid-up-psiphon", "--psiphon-only", 10872, region = o.region("hybrid.directRegion")) else null
            // 0.12.0-free-route: خود xray بالادست است؛ وقتی بخش WARP هم کانفیگ رایگان است، همان xray هر دو را می‌برد (یک انتخاب)
            FREE -> if (warps.any { it.freePort > 0 }) null else Spec(Spec.Kind.Xray, "hybrid-up-free", "", HYBRID_UP_FREE_PORT)
            // 0.12.1-opera: opera-proxy از داخل یک راه عبور ByeDPI بی‌سرور خودش (rah-outline -mode direct) بالادست بخش «مستقیم» است
            OPERA -> OperaPlan.over("hybrid-up-opera", OperaPlan.HYBRID_UP_PORT, Spec(Spec.Kind.Rah, "direct-hybrid-opera-via", "", OperaPlan.HYBRID_UP_VIA, helperPort = OperaPlan.HYBRID_UP_VIA, engineArgs = "-direct-strategy auto"))
            else -> null
        }
        val shared = if (o.pick("hybrid.direct") == FREE && up == null) warps.firstOrNull { it.freePort > 0 }?.freePort ?: 0 else 0
        return Spec(Spec.Kind.Hybrid, "hybrid", "", 10860, helperPort = 10860, warps = warps, upstream = up, freePort = shared)
    }

    /**
     * چرا یک موتور WARP (aether) در مهلت وصل نشد، از لاگ خودش. aether با دروازهٔ بسته خارج نمی‌شود و هر ۳۰ ثانیه دوباره
     * امتحان می‌کند؛ بدون این، حالت MASQUE روی گوشی فقط «وصل نشد» می‌گفت.
     */
    fun warpDiag(log: List<String>): Pair<String, String>? {
        val t = log.joinToString("\n")
        fun has(vararg k: String) = k.any { t.contains(it) }
        return when {
            has("socks5 server listening") -> Err.WarpNoData to "تونل بالا آمد ولی درخواست آزمون (cdn-cgi/trace) از داخلش جواب نداد"
            has("tunnel startup timed out", "no longer responds", "handshake did not complete", "connect-ip status: 4", "connect-ip status: 5") ->
                Err.WarpTunnelBlocked to (log.lastOrNull { it.contains("[-]") }?.substringAfter("[-]")?.trim()?.take(120) ?: "")
            has("identity ready", "loaded existing") -> Err.WarpNoGateway to (log.lastOrNull { it.contains("scan mode=") }?.substringAfter("[*]")?.trim()?.take(120) ?: "")
            has("enrolling", "provisioning", "registering") -> Err.WarpRegister to (log.lastOrNull { it.contains("[-]") || it.contains("error", true) }?.trim()?.takeLast(120) ?: "")
            else -> null
        }
    }
}

/**
 * 0.11.6a (پورت StartPlan ویندوز، 6f0d008 — رفع E102 «خودکار» زیر بار): در خودکار ۱۲ تا ۲۰ موتور در یک ثانیه شروع می‌شدند؛ روی گوشی
 * (CPU و حافظهٔ کمتر از PC) اسکن هم‌زمان همهٔ موتورهای WARP، سه Psiphon و جستجوی راهبرد Outline/مستقیم همدیگر را کند می‌کنند و
 * دست‌دهی‌ها از مهلت می‌گذرند. موج ۰ (همان لحظه): Psiphon ساده و WireGuard/MASQUE ساده (aether نشانی آخرین اتصال موفق را دارد —
 * معادل «نشانی اسکن‌شده» ویندوز، که اندروید اسکن جدا ندارد). موج ۱ (+۵ ث): بقیهٔ WARPها (NAT64، WARP+Psiphon).
 * موج ۲ (+۱۰ ث): سنگین‌ها: Outline/مستقیم (جستجوی راهبرد)، WARP در WARP، psiphon-cdn، MASQUE روی QUIC.
 * حالت‌های دستی (کمتر از ۸ روش) مثل قبل همه با هم. تأخیر خود روش کمتر نمی‌شود.
 */
object StartPlan {
    const val MIN_TO_STAGGER = 8
    const val WAVE_SEC = 5

    fun wave(s: Spec): Int {
        val n = s.name
        if (s.kind != Spec.Kind.Aether) return 2
        if (n == "psiphon" || n == Plan.PSIPHON_NEAR_NAME || n == "wg" || n == "masque") return 0
        if (n.startsWith("gool") || n == "mim" || n == "psiphon-cdn" || n == "masque-h3") return 2
        return 1
    }

    /** تأخیر شروع هر روش (ثانیه از شروع مسابقه)، به ترتیب ورودی. */
    fun delays(specs: List<Spec>): List<Int> {
        val stagger = specs.size >= MIN_TO_STAGGER && specs.any { wave(it) == 0 }
        return specs.map { if (stagger) maxOf(it.delay, wave(it) * WAVE_SEC) else it.delay }
    }
}

/**
 * 0.11.6a (پورت ConnectWait/RaceBudget ویندوز 0.11.6): تنظیم «مهلت اتصال» — حداکثر انتظار برای وصل شدن اولین روش.
 * ۰ = خودکار (۹۰ / ترکیبی ۱۵۰ / Outline و مستقیم ۱۸۰ ثانیه). سقف کل یک تلاش = مهلت + ۹۰ ثانیه، حداقل ۴ دقیقه.
 */
object ConnectWait {
    /**
     * 0.12.0 (پورت 0.12.0-conn-time ویندوز، درخواست کاربر ۲۰۲۶-۱۲-۲۱): + ۱۰ و ۱۵ ثانیه؛ + «خودکار (حداقل ۱۰ ثانیه)» (AUTO_MIN10 = ‎-10):
     * همان سقف‌های خودکار، ولی انتخاب روش هرگز پیش از ثانیهٔ ۱۰ نیست (RaceBudget.pickNotBeforeMs). پیش‌فرض تازه AUTO_MIN10؛ مقدار
     * ذخیره‌شده دست نمی‌خورد.
     */
    const val AUTO = 0; const val AUTO_MIN10 = -10
    const val DEFAULT = AUTO_MIN10
    const val MIN_PICK = 10
    val OPTIONS = intArrayOf(AUTO_MIN10, AUTO, 10, 15, 30, 60, 90, 120, 180)
    fun valid(s: Int) = if (s in OPTIONS) s else DEFAULT
    /** ثانیه‌ای که پیش از آن هیچ روشی انتخاب نمی‌شود (فقط «خودکار (حداقل ۱۰ ثانیه)»). */
    fun minPickSec(s: Int) = if (s == AUTO_MIN10) MIN_PICK else 0
    fun title(s: Int) = if (s == AUTO_MIN10) "خودکار (حداقل ۱۰ ثانیه)" else if (s <= 0) "خودکار (۹۰ / ترکیبی ۱۵۰ / Outline و مستقیم ۱۸۰ ثانیه)" else "$s ثانیه"
    /** 0.12.0-conn-time: برچسب منو («پیش‌فرض: …» روی گزینهٔ پیش‌فرض). */
    fun menuTitle(s: Int) = SettingLabel.of(title(s), s == DEFAULT)
    /** آخرین لحظهٔ پذیرش اولین اتصال (ثانیه از شروع مسابقه). */
    fun giveUpAt(m: Mode, sel: Int): Int = valid(sel).let { if (it > 0) it else Plan.deadline(m) }
    /** سقف کل تلاش (مسابقه + تونل)، ثانیه. */
    fun attemptCap(m: Mode, sel: Int): Int = maxOf(240, giveUpAt(m, sel) + 90)
}

/**
 * 0.11.6a: آیا trace پس از بالا آمدن TUN تونل را تأیید می‌کند؟ قبلاً برای Psiphon/Outline IP باید دقیقاً همان IP برندهٔ مسابقه
 * می‌بود؛ Psiphon بعد از عوض شدن مسیرهای گوشی (TUN بالا می‌آید) اغلب دوباره وصل می‌شود، گاهی به سرور دیگر → IP دیگر → تا ۶۰ ثانیه
 * انتظار و بعد E203، در حالی که تونل سالم بود (اتصال «دیر یا هرگز»). trace از شبکهٔ VPN یا SOCKS موتور همیشه از موتور می‌گذرد،
 * پس برای روش با خروجی غیرایرانی کافی است خروجی ایران نباشد. روش‌های با خروجی ایران (مستقیم واقعی، WARP) مثل قبل.
 */
object VerifyRule {
    /**
     * 0.12.0 (پورت TunCheck.PathFor/WindowMs ویندوز 0.12.0-free-route، گزارش میدانی ۲۰۲۶-۱۲-۲۲: «کانفیگ رایگان» NL/FR، ۲۴ از ۲۴ جواب، باز
     * E203 کاذب): xray کانفیگ رایگان بین بهترین و ۳ پشتیبان گرم تقسیم می‌کند، پس ترافیک گوشی ممکن است از پشتیبان (IP دیگری از همان کشور)
     * برود — قاعدهٔ Psiphon (هر خروجی غیرایرانی) و پنجرهٔ ۶۰ ثانیه، نه «دقیقاً IP مسابقه». free = کانفیگ رایگان یا راه خروج کانفیگ رایگان.
     */
    fun windowMs(psiphon: Boolean, engine: Boolean, free: Boolean): Long = if (psiphon || free) 60_000 else if (engine) 55_000 else 25_000

    fun accept(hybrid: Boolean, psiphon: Boolean, outline: Boolean, foreign: Boolean, winnerIp: String?, ip: String, loc: String, warp: Boolean): Boolean {
        if (hybrid) return true
        val ir = loc.equals("IR", ignoreCase = true)
        if (foreign) return !ir && ip.isNotEmpty()
        return ip == winnerIp || (!psiphon && !outline && warp)
    }
}

/**
 * 0.11.6a: گزارش «ترمیم اینترنت سیستم» (منطق محض برای آزمون). کدها همان ویندوز: E404 موتورهای جامانده، E108 پورت هنوز بسته،
 * E402 اینترنت مستقیم بعد از پاک‌سازی برنگشت. کارهایی که ویندوز می‌کند و اندروید اجازه نمی‌دهد (ری‌استارت کارت شبکه، پاک کردن
 * مسیرها/NRPT/کش DNS/ARP، پروکسی WinHTTP) به کاربر گفته می‌شود (حالت هواپیما یا خاموش/روشن Wi-Fi).
 */
object RepairPlan {
    const val PROBES = 3; const val PROBE_GAP_MS = 2000L
    /** همهٔ پورت‌های محلی موتورها (Plan.specs، Hybrid، ciadpi، پورت‌های داخلی زنجیره‌ای Psiphon). */
    val PORTS: List<Int> = (listOf(10811, 10812, 10813, 10814, 10815, 10816, 10817, 10818, 10819, 10820, 10821, 10822, 10826, 10829, 10917, 10921) +
        (10830..10835) + listOf(10840, 10842, 10844, 10846, 10850, 10851, 10852, 10853, 10854, 10856, 10857) +
        listOf(10860, 10861, 10862, 10864, 10866, 10868, 10870, 10872) +
        // 0.12.0: کانفیگ رایگان و راه‌های خروج آن (xray، rah-outline، ciadpi)
        listOf(10824, 10848, 10858, 10874, 10876, 10878, 10879, 10890, 10892, 10894)).distinct()

    fun report(strays: Int, busyPorts: List<Int>, vpnStillUp: Boolean, directOk: Boolean, uplink: Boolean): List<String> {
        val l = ArrayList<String>()
        if (strays > 0) l.add(Err.note(Err.StraysKilled, "$strays پردازش"))
        if (busyPorts.isNotEmpty()) l.add(Err.note(Err.PortsBusy, "پورت‌های ${busyPorts.joinToString(",")} هنوز دست برنامهٔ دیگری است"))
        if (vpnStillUp) l.add("⚠ یک VPN دیگر (یا «VPN همیشه روشن» برنامهٔ دیگر) هنوز فعال است؛ از تنظیمات گوشی خاموشش کنید")
        l.add(when {
            directOk -> "ترمیم شبکه انجام شد؛ اینترنت مستقیم کار می‌کند ✓"
            !uplink -> Err.note(Err.NetNotRestored, "Wi-Fi/داده وصل نیست") + " — Wi-Fi یا داده را روشن کنید"
            else -> Err.note(Err.NetNotRestored, "ترمیم دستی") + " — اندروید اجازهٔ ری‌استارت کارت شبکه را به برنامه نمی‌دهد: حالت هواپیما را یک بار روشن و خاموش کنید"
        })
        return l
    }
}

/**
 * 0.11.6a (پورت WaitPortsFreeAsync ویندوز، E108): پورت‌های روش‌ها تا ۵ ثانیه باید آزاد شوند. قبلاً بلافاصله بعد از قطع/لغو، موتوری که
 * هنوز بسته نشده بود پورت را نگه می‌داشت، موتور تازه روی همان پورت bind نمی‌کرد و همان لحظه «موتور بسته شد» (E103) — یکی از علت‌های
 * «گاهی وصل می‌شود، گاهی نه» در اتصال پشت‌سرهم. خروجی: پورت‌هایی که هنوز بسته‌اند.
 */
object Ports {
    fun waitFree(ports: List<Int>, maxMs: Long = 5000, stepMs: Long = 250, free: (Int) -> Boolean = ::free): List<Int> {
        val end = System.currentTimeMillis() + maxMs
        var busy = ports.distinct().filter { !free(it) }
        while (busy.isNotEmpty() && System.currentTimeMillis() < end) { Thread.sleep(stepMs); busy = busy.filter { !free(it) } }
        return busy
    }
    fun free(p: Int): Boolean = try {
        java.net.ServerSocket().use { it.reuseAddress = true; it.bind(java.net.InetSocketAddress("127.0.0.1", p)) }; true
    } catch (_: Exception) { false }
}

/**
 * 0.11.6a (پورت RoutePlan.PsiphonDirKey + SeedPsiphon ویندوز): پوشهٔ دادهٔ Psiphon (فهرست سرورها و اعتبارها). روی اندروید هر روش پوشهٔ
 * جدا داشت (psiphon، psiphon-cdn، warp-psiphon، wg-psiphon، outline-psiphon، direct-psiphon، hybrid-…)، پس اولین بار هر کدام
 * فهرست سرور را از صفر می‌گرفت (ده‌ها ثانیه؛ «اولین اتصال دیر، دومی زود»). حالا: Hybrid با همتای حالت جدای خود پوشهٔ مشترک دارد
 * (هرگز هم‌زمان اجرا نمی‌شوند) و پوشه‌ای که هنوز نیست پیش از اجرای موتورها از گرم‌ترین پوشهٔ موجود کپی می‌شود.
 */
object PsiphonDirs {
    fun key(name: String) = when (name) { "hybrid-warp-via-psiphon" -> "warp-via-psiphon"; "hybrid-up-psiphon" -> "psiphon"; else -> name }

    /** پوشهٔ گرم برای کپی: اول «psiphon»، بعد تازه‌ترین پوشهٔ غیرخالی. null = هیچ. */
    fun seedSource(idRoot: java.io.File, except: String): java.io.File? {
        fun ok(f: java.io.File) = f.isDirectory && (f.listFiles()?.isNotEmpty() == true)
        val main = java.io.File(idRoot, "psiphon/psiphon")
        if (except != "psiphon" && ok(main)) return main
        return idRoot.listFiles()?.filter { it.name != except }?.map { java.io.File(it, "psiphon") }?.filter { ok(it) }?.maxByOrNull { it.lastModified() }
    }

    /** to هنوز نیست: کپی کامل from (فقط وقتی هیچ موتوری اجرا نمی‌شود — قبل از مسابقه، بعد از killStale). true اگر کپی شد. */
    fun seed(from: java.io.File?, to: java.io.File): Boolean {
        if (from == null || to.exists() || !from.isDirectory) return false
        return try { from.copyRecursively(to, overwrite = false); true } catch (_: Exception) { to.deleteRecursively(); false }
    }
}

/**
 * 0.11.6a (پورت RaceJudge.ForeignClose ویندوز 0.11.6، تأیید مالک ۲۰۲۶-۱۲-۱۸): در خودکار خروجی خارجی (رفع تحریم) برنده است اگر
 * تأخیرش حداکثر ۲ × بهترین + ۲۰۰ میلی‌ثانیه باشد. «خارجی» از خروجی واقعی (loc آزمون trace) وقتی معلوم است: WARP ساده‌ای که خروجی
 * آلمان داد خارجی است و NAT64/Psiphonی که ایران نشان داد نه؛ loc نامعلوم = برچسب روش.
 * قبلاً روی اندروید هر خارجی‌ای که در مهلت فرصت می‌رسید برنده بود، حتی با تأخیر چند برابر (مثلاً Psiphon ۱۵۰۰ ms در برابر WARP ۶۰ ms).
 */
object ForeignPref {
    const val TOLERANCE = 2.0; const val SLACK_MS = 200
    fun isForeign(label: Boolean, loc: String?): Boolean = if (loc.isNullOrEmpty()) label else !loc.equals("IR", ignoreCase = true)
    /** آیا خارجی با تأخیر foreignMs در محدودهٔ ترجیح نسبت به بهترین (bestMs) است؟ ‎-1 = بی‌جواب. */
    fun close(foreignMs: Int, bestMs: Int): Boolean = foreignMs >= 0 && (bestMs < 0 || foreignMs <= bestMs * TOLERANCE + SLACK_MS)
}

/**
 * 0.11.6a fix «قطع کند / اتصال دوبارهٔ بلافاصله گیر»: بستن موتورها (SIGINT به Direct/Hybrid و انتظار تا ۴ ثانیه، kill و انتظار تا ۳ ثانیه
 * برای هر پروسه، دو دور اسکن /proc) روی رشتهٔ اصلی سرویس انجام می‌شد؛ «قطع» تا چند ثانیه گیر می‌کرد (و گاهی ANR)، و «اتصال» بعدی
 * پشت همان کار منتظر می‌ماند. حالا TUN و hev همان لحظه بسته می‌شوند و «قطع» نشان داده می‌شود؛ بستن موتورها در یک صف تک‌رشته‌ای
 * انجام می‌شود و هر مسابقهٔ تازه پیش از شروع منتظر خالی شدن صف می‌ماند (drain) — تا بستن کهنه موتورهای تازه را نکشد.
 */
class Disposer {
    private val ex = java.util.concurrent.Executors.newSingleThreadExecutor { r -> Thread(r, "rah-dispose").apply { isDaemon = true } }
    @Volatile var pending = 0; private set
    fun post(job: () -> Unit) {
        synchronized(this) { pending++ }
        ex.execute { try { job() } catch (_: Throwable) { } finally { synchronized(this) { pending-- } } }
    }
    /** صبر تا همهٔ کارهای قبلی تمام شوند (حداکثر maxMs). true = صف خالی شد. */
    fun drain(maxMs: Long): Boolean {
        val f = java.util.concurrent.FutureTask<Unit> { }
        ex.execute(f)
        return try { f.get(maxMs, java.util.concurrent.TimeUnit.MILLISECONDS); true } catch (_: Exception) { false }
    }
}

/**
 * 0.11.6a fix (آمار ورکر ۲۰۲۶-۱۲-۱۸: اندروید ۰ بار E102 در ۷۲ ساعت با وجود کاربران «فقط آنلاین»): شکست نهایی مسابقه («هیچ روشی وصل نشد»)
 * با رشتهٔ خام "[E102] …" ساخته می‌شد نه Err.note، پس هرگز به ورکر نمی‌رسید؛ فقط خطای تک‌تک روش‌ها (E110، E120، …) می‌رسید که از
 * شکست کاربر قابل تشخیص نیست. حالا یک E102 با حالت و خلاصهٔ علت هر روش ثبت می‌شود.
 */
object RaceSummary {
    private val code = Regex("\\[(E\\d{3})]")
    fun codeOf(why: String?): String = why?.let { code.find(it)?.groupValues?.get(1) } ?: "?"
    /** «Auto: wg E120, psiphon ?, …» (سقف ۲۴۰ نویسه). */
    fun line(mode: String, results: List<Pair<String, String?>>): String {
        val s = "$mode: " + results.joinToString(", ") { (n, why) -> "$n ${codeOf(why)}" }
        return if (s.length > 240) s.substring(0, 239) + "…" else s
    }
}
