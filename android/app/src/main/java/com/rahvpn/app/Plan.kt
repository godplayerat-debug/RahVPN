package com.rahvpn.app

/**
 * حالت‌های اتصال. ترتیب ثابت است (اندیس در تنظیمات و تست CI ذخیره می‌شود)؛ حالت تازه فقط به آخر اضافه شود.
 * Gool (WARP در WARP) فقط در اندروید حالت جدا دارد؛ در ویندوز فقط عضو «خودکار» است.
 */
enum class Mode { Auto, Foreign, WireGuard, Masque, Psiphon, Gool, Direct, Outline, Hybrid }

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

/** انتخاب‌های کاربر برای Outline / اتصال مستقیم. */
data class MethodOpts(val outlineBranch: String = "race", val directBranch: String = "race", val outlineTls: String = "auto",
                      val outlineDns: String = "auto", val directStrategy: String = "auto")

/**
 * یک روش در مسابقه (بدون وابستگی به اندروید تا آزمون واحد داشته باشد).
 * kind: aether (یک پروسهٔ aether)، rah (rah-outline با شاخهٔ nat64 یا psiphon)، hybrid.
 */
data class Spec(val kind: Kind, val name: String, val args: String, val port: Int, val delay: Int = 0,
                val helperPort: Int = 0, val engineArgs: String = "") {
    enum class Kind { Aether, Rah, Hybrid }
    val psiphon get() = name.contains("psiphon")
    val nat64 get() = kind == Kind.Rah && !psiphon || kind == Kind.Aether && name.contains("nat64")
    /** خروجی غیرایرانی؟ (ویندوز: Psiphon || Nat64؛ روش‌های بدون سرور همیشه؛ gool/mim «WARP روی WARP» خروجی ایران دارند) */
    val foreign get() = when (kind) { Kind.Aether -> psiphon || nat64; Kind.Rah -> true; Kind.Hybrid -> false }
}

/** کاندیداهای هر حالت — ترجمهٔ مستقیم Candidate.For در Engines.cs ویندوز (v0.12.0). */
object Plan {
    /** مهلت مسابقه (ثانیه) برای هر حالت، همان ویندوز. */
    fun deadline(m: Mode) = when (m) { Mode.Outline, Mode.Direct -> 180; Mode.Hybrid -> 150; else -> 90 }

    fun specs(m: Mode, v6: Boolean, region: String?, o: MethodOpts = MethodOpts(), hasPsiphon: Boolean = true): List<Spec> {
        val l = ArrayList<Spec>()
        if (m == Mode.Hybrid) { l.add(Spec(Spec.Kind.Hybrid, "hybrid", "", 10860, helperPort = 10860)); return l }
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
        a(arrayOf(auto, Mode.WireGuard), "wg", "--wg", 10813)
        a(arrayOf(auto, Mode.Masque), "masque", "--masque --h2", 10812)
        a(arrayOf(auto, Mode.Masque), "masque-h3", "--masque", 10818, if (m == auto) 5 else 0)
        // Outline و اتصال مستقیم (ByeDPI)، هر کدام با دو شاخه: NAT64 (فقط با IPv6) و Psiphon از داخل راهبرد
        if (m == auto || m == Mode.Outline || m == Mode.Direct) {
            fun r(method: String, branch: String, port: Int, helperPort: Int) {
                val mine = m == auto || (m == Mode.Outline && method == "outline") || (m == Mode.Direct && method == "direct")
                if (!mine) return
                val sel = if (m == auto) "race" else if (method == "outline") o.outlineBranch else o.directBranch
                if (branch == "nat64" && (!v6 || sel == "psiphon")) return
                if (branch == "psiphon" && (sel == "nat64" || !hasPsiphon)) return
                val ea = if (method == "direct") "-direct-strategy " + (if (m == auto) "auto" else o.directStrategy)
                    else if (m == auto) "-tls auto -dns auto" else "-tls ${o.outlineTls} -dns ${o.outlineDns}"
                l.add(Spec(Spec.Kind.Rah, "$method-$branch", "", port, helperPort = helperPort, engineArgs = ea))
            }
            r("outline", "nat64", 10840, 10840)
            r("outline", "psiphon", 10844, 10842)
            r("direct", "nat64", 10850, 10850)   // ciadpi روی 10851
            r("direct", "psiphon", 10854, 10852) // ciadpi روی 10853
        }
        if (hasPsiphon) {
            val pr = if (m == Mode.Psiphon && !region.isNullOrEmpty()) " --psiphon-region $region" else ""
            // خروجی واقعاً خارجی: aether → warp → psiphon؛ در «خروجی غیرایرانی» هم (اگر NAT64 وصل نشد)
            a(arrayOf(auto, fo, Mode.Psiphon), "warp-psiphon", "--masque --h2 --psiphon$pr", 10816)
            a(arrayOf(auto, fo, Mode.Psiphon), "wg-psiphon", "--wg --psiphon$pr", 10819)
            a(arrayOf(auto, Mode.Psiphon), "psiphon", "--psiphon-only$pr", 10817)
            a(arrayOf(auto, Mode.Psiphon), "psiphon-cdn", "--psiphon-only --psiphon-mode cdn$pr", 10820)
        }
        return l
    }
}
