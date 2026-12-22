package com.rahvpn.app

/**
 * 0.12.1-opera (درخواست مالک ۲۰۲۶-۱۲-۲۲؛ همان OperaPlan ویندوز): «Opera» راه خروج دستی و غیرایرانی — دقیقاً هر جا «کانفیگ رایگان» راه
 * خروج است: «راه خروج» Outline / اتصال مستقیم، «اتصال WARP» حالت WireGuard / MASQUE، بخش WARP و «بخش اتصال مستقیم» Hybrid. هرگز در خودکار.
 * موتور: opera-proxy (Alexey71/opera-proxy v1.33.0، MIT؛ انشعاب Snawoot/opera-proxy) — پراکسی رایگان SurfEasy اپرا را به‌صورت SOCKS5 محلی
 * (-socks-mode) می‌دهد. همیشه از داخل SOCKS خود روش انتخابی شماره می‌گیرد (-proxy socks5://127.0.0.1:<روش>): ثبت‌نام API، فهرست سرورها
 * و هر اتصال از داخل WARP / راه عبور rah-outline می‌رود؛ فیلتر هیچ اتصال Opera را نمی‌بیند. -bootstrap-dns= (خالی) DoH خودش را
 * (که مستقیم به 1.1.1.3 / 8.8.8.8 می‌رفت) خاموش می‌کند؛ نام API را خود روش resolve می‌کند (SOCKS5 با نام میزبان).
 * آزمون مالک: EU از داخل SOCKS دیگر حدود ۶۰ ثانیه → مهلت آمادگی سخاوتمندانه (START_SEC).
 */
object OperaPlan {
    const val ID = "opera"
    /** نام فایل موتور در jniLibs (lib<name>.so تا نصب‌کننده آن را در nativeLibraryDir بگذارد). */
    const val LIB = "libopera.so"
    const val REPO = "Alexey71/opera-proxy"; const val VERSION = "1.33.0"
    /** کلید تنظیم منطقهٔ Opera (یکی برای همهٔ راه‌های خروج Opera؛ مثل free.country). */
    const val KEY = "opera.region"
    const val DEFAULT_REGION = "EU"
    /** سه منطقهٔ Opera (opera-proxy -country): اروپا (پیش‌فرض)، آسیا، آمریکا. */
    val REGIONS = arrayOf(
        Opt("EU", "اروپا (پیش‌فرض)", "سرورهای Opera در اروپا؛ معمولاً نزدیک‌ترین و سریع‌ترین"),
        Opt("AS", "آسیا", "سرورهای Opera در آسیا"),
        Opt("AM", "آمریکا", "سرورهای Opera در قارهٔ آمریکا"))
    /** منطقهٔ ذخیره‌شده → یکی از REGIONS (هر چیز دیگر = EU). */
    fun region(saved: String?): String { val c = (saved ?: "").trim().uppercase(); return if (REGIONS.any { it.id == c }) c else DEFAULT_REGION }
    fun title(code: String?): String { val c = region(code); return REGIONS.first { it.id == c }.title }

    /** پورت SOCKS خود Opera برای هر راه خروج (همان ویندوز) و راه عبور rah-outline زیر آن (ciadpi روی +1). WARP زیر Opera همان موتور معمولی است. */
    const val OUTLINE_PORT = 10932; const val DIRECT_PORT = 10934; const val WARP_PORT = 10936; const val HYBRID_WARP_PORT = 10938; const val HYBRID_UP_PORT = 10940
    const val OUTLINE_VIA = 10942; const val DIRECT_VIA = 10944; const val HYBRID_UP_VIA = 10948
    const val INIT_RETRY_SEC = 3
    /** آرگومان‌های opera-proxy: SOCKS روی port، هر اتصال بیرونی از داخل SOCKS روش روی via. */
    fun args(port: Int, via: Int, region: String?): List<String> = listOf("-country", region(region), "-socks-mode", "-bind-address", "127.0.0.1:$port",
        "-proxy", "socks5://127.0.0.1:$via", "-bootstrap-dns=", "-init-retry-interval", "${INIT_RETRY_SEC}s", "-verbosity", "20")
    /** پورتی که opera-proxy از آن می‌گذرد (-proxy)؛ ۰ = هیچ (اتصال مستقیم Opera — هرگز ساخته نمی‌شود). */
    fun viaOf(args: List<String>): Int { val i = args.indexOf("-proxy"); return if (i < 0 || i + 1 >= args.size) 0 else args[i + 1].substringAfter("socks5://127.0.0.1:", "").toIntOrNull() ?: 0 }

    /** ثانیه‌هایی که Opera بعد از بالا آمدن روشش فرصت دارد (ثبت‌نام + فهرست سرورها + انتخاب سرور از داخل همان روش). */
    const val START_SEC = 150
    /** مهلت مسابقه وقتی راه خروج دستی این حالت Opera است (اول روش، بعد شروع ~۶۰ ثانیه‌ای Opera). */
    const val EXTRA_SEC = 150

    /** آیا راه خروج دستی این حالت Opera است؟ */
    fun chosen(m: Mode, o: MethodOpts): Boolean = when (m) {
        Mode.Outline -> o.outlineBranch == ID
        Mode.Direct -> o.directBranch == ID
        Mode.WireGuard -> o.pick("wg.route") == ID
        Mode.Masque -> o.pick("masque.route") == ID
        Mode.Hybrid -> o.pick("hybrid.warp") == ID || o.pick("hybrid.direct") == ID
        else -> false
    }
    fun extraSec(m: Mode, o: MethodOpts) = if (chosen(m, o)) EXTRA_SEC else 0

    /** خروجی Opera باید کشور شناخته‌شدهٔ غیرایرانی باشد (Opera سرور ایرانی ندارد؛ IR = نشتی روش). */
    fun exitOk(loc: String?): Boolean { val l = (loc ?: "").trim().uppercase(); return l.length == 2 && l != "XX" && l != "T1" && l != "IR" }

    /** عنوان روش با Opera روی آن («WireGuard + Opera»)؛ هرگز «مستقیم». */
    fun titleOver(under: String?) = (if (under.isNullOrEmpty()) "روش" else under) + " + Opera"

    /** یک روش با Opera روی آن: opera-proxy روی port که از SOCKS روش زیر (under.port) می‌گذرد. */
    fun over(name: String, port: Int, under: Spec) = Spec(Spec.Kind.Opera, name, "", port, under = under)

    const val ERR_NO_START = "E134"; const val ERR_WRONG_EXIT = "E135"; const val ERR_EXITED = "E136"
}
