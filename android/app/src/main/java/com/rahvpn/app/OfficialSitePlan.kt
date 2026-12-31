package com.rahvpn.app

import java.net.URI

/**
 * مرورگر داخلی سایت رسمی (Proton / Windscribe / فینیکس / Veilora) — منطق خالص، بدون اندروید و شبکه
 * تا OfficialSitePlanTest روی JVM اجرا شود. قانون مالک: کاربر با حساب خودش در سایت رسمی
 * وارد می‌شود؛ برنامه رمز را نمی‌بیند، نمی‌خواند و ذخیره نمی‌کند (نه JS interface، نه خواندن
 * DOM، نه جعل User-Agent). برنامه فقط: میزبان را نشان می‌دهد، راهنمای فارسی می‌دهد،
 * فایل .confای را که خود کاربر روی دانلودش زده وارد می‌کند و نشانی موفقیت OAuth فینیکس
 * را می‌بیند و خودش برمی‌گردد.
 *
 * نکتهٔ مسیریابی: خود برنامه از تونل مستثناست، پس این صفحه مستقیم می‌رود، نه از تونل؛
 * اگر سایت مستقیم باز نشد، دکمهٔ «مرورگر خارجی» (که از تونل می‌رود) راه پشتیبان است.
 */
object OfficialSitePlan {
    enum class Site(val id: String, val title: String, val startUrl: String?, val source: WgConfigPlan.Source?) {
        Proton("proton", "Proton VPN", "https://account.protonvpn.com/downloads#wireguard-configuration", WgConfigPlan.Source.Proton), // Windows GeneratorUrl parity
        Windscribe("windscribe", "Windscribe", "https://windscribe.com/myaccount/config-generator#wireguard", WgConfigPlan.Source.Windscribe), // Windows GeneratorUrl parity
        /** نشانی شروع فینیکس از FenixNet.signInUrl می‌آید (PKCE تازه)؛ این‌جا ثابت نیست. */
        Fenix("fenix", "Firefox VPN (فینیکس)", null, null),
        /** Veilora: داشبورد رسمی؛ لینک اشتراکی که خودش نشان می‌دهد خودکار گرفته می‌شود (VeiloraPlan). */
        Veilora("veilora", "Veilora", VeiloraPlan.SITE_URL, null);

        companion object { fun of(id: String?): Site? = values().firstOrNull { it.id == (id ?: "").trim().lowercase() } }
    }

    /**
     * میزبان‌های مجاز هر سایت (خودش و زیردامنه‌هایش) + میزبان‌های کپچا.
     * accounts.google.com عمداً مجاز نیست: گوگل ورود OAuth داخل WebView را مسدود می‌کند
     * (disallowed_useragent) و اجازه‌دادنش کاربر را وسط کد تأیید گیر می‌اندازد؛ به‌جای آن
     * پیام روشن [socialBlockedMessage] می‌آید. User-Agent هم جعل نمی‌شود.
     */
    private val HOSTS = mapOf(
        Site.Proton to listOf("protonvpn.com", "proton.me"),
        Site.Windscribe to listOf("windscribe.com"),
        Site.Fenix to listOf("accounts.firefox.com", "accounts.mozilla.org"),
        // veilora.net و زیردامنه‌هایش (my/sub)؛ لینک اشتراک پیش از بازشدن گرفته می‌شود، لود نمی‌شود
        Site.Veilora to listOf("veilora.net"))
    /** کپچای صفحهٔ ورود/کد: فقط همین میزبان‌ها، نه وبِ باز. */
    private val CAPTCHA_HOSTS = listOf("hcaptcha.com", "challenges.cloudflare.com")

    fun hostOf(url: String?): String? = try {
        val u = URI((url ?: "").trim())
        if (!u.scheme.equals("https", true)) null else u.host?.lowercase()
    } catch (_: Exception) { null }

    /** فقط https و فقط میزبان‌های خود سرویس (و گوگل برای ورود اجتماعی) داخل برنامه باز می‌شود. */
    /** Only the service's own hosts (no captcha): gate for importing a config. */
    fun officialHost(site: Site, url: String?): Boolean {
        val h = hostOf(url) ?: return false
        return HOSTS[site].orEmpty().any { h == it || h.endsWith(".$it") }
    }

    fun allowed(site: Site, url: String?): Boolean {
        val h = hostOf(url) ?: return false
        if (officialHost(site, url)) return true
        if (CAPTCHA_HOSTS.any { h == it || h.endsWith(".$it") }) return true
        // چالش reCAPTCHA گوگل وسط ورود اجتماعی روی www.google.com/recaptcha می‌رود؛ فقط همان مسیر، نه کل گوگل
        val path = try { URI((url ?: "").trim()).path ?: "" } catch (_: Exception) { "" }
        return h == "www.google.com" && path.startsWith("/recaptcha")
    }

    /** Is this the provider's WireGuard config generator page itself? */
    fun isGeneratorPage(site: Site, url: String?): Boolean {
        val p = (try { URI((url ?: "").trim()).path ?: "" } catch (_: Exception) { "" }).trimEnd('/').lowercase()
        return when (site) {
            Site.Proton -> p == "/downloads"
            Site.Windscribe -> p == "/myaccount/config-generator" || p == "/getconfig/wireguard"
            else -> false
        }
    }

    /**
     * Field 2026-12-31 (588ccb3): sign-in drops the generator return URL and lands on the
     * account Home page, where no download exists to capture. True only for an official-host
     * account-home landing (never login/captcha/generator), so the activity can navigate
     * itself once to the generator after sign-in. SPA route changes count too.
     */
    fun needsGeneratorRedirect(site: Site, url: String?): Boolean {
        if (site.source == null || !officialHost(site, url) || isGeneratorPage(site, url)) return false
        val p = (try { URI((url ?: "").trim()).path ?: "" } catch (_: Exception) { "" }).trimEnd('/').lowercase()
        return p in setOf("", "/home", "/account", "/dashboard", "/myaccount") ||
            Regex("^/u/[0-9]+(/(home|account|dashboard))?$").matches(p)
    }

    /** Redacted five-field capture log (path, filename, MIME, HTTP code, final host).
     *  Never config content, cookies, query strings or secrets; unknown fields are "na". */
    fun captureLog(path: String?, name: String?, mime: String?, code: Int?, host: String?): String {
        fun clean(v: String?) = v?.replace("'", "")?.replace("\r", " ")?.replace("\n", " ")?.trim()
            ?.takeIf { it.isNotEmpty() } ?: "na"
        return "wg capture path=${clean(path)} name='${clean(name)}' mime='${clean(mime)}' " +
            "code=${code?.toString() ?: "na"} host=${clean(host)}"
    }

    /** New-window (target=_blank / window.open) decision: same allowlist as navigation, never a second WebView. */
    enum class NewWindowAction { LoadHere, BlockExternal, Ignore }
    fun newWindowAction(site: Site, url: String?): NewWindowAction = when {
        allowed(site, url) -> NewWindowAction.LoadHere
        hostOf(url) != null -> NewWindowAction.BlockExternal
        else -> NewWindowAction.Ignore
    }

    /** ورود اجتماعی (گوگل/اپل) داخل WebView از طرف خودشان مسدود است؛ این نشانی‌ها پیام مخصوص می‌گیرند. */
    fun socialBlocked(url: String?): Boolean {
        val h = hostOf(url) ?: return false
        return h == "accounts.google.com" || h.endsWith(".accounts.google.com") ||
            h == "appleid.apple.com" || h.endsWith(".appleid.apple.com")
    }

    /** پیام روشن ورود اجتماعی؛ روی خط راهنمای صفحه هم می‌نشیند، نه فقط toast. */
    fun socialBlockedMessage(site: Site): String = when (site) {
        Site.Windscribe -> "ورود با گوگل/اپل داخل برنامه ممکن نیست (خودشان اجازه نمی‌دهند). با ایمیل/نام کاربری و رمز Windscribe همین‌جا وارد شوید؛ اگر حسابتان فقط با گوگل ساخته شده، «مرورگر خارجی» را بزنید و آن‌جا برای حسابتان رمز بگذارید، بعد همین‌جا با آن رمز وارد شوید تا کانفیگ خودش گرفته شود."
        Site.Proton -> "ورود با گوگل/اپل داخل برنامه ممکن نیست (خودشان اجازه نمی‌دهند). با ایمیل/نام کاربری و رمز Proton همین‌جا وارد شوید؛ اگر حسابتان فقط با گوگل ساخته شده، «مرورگر خارجی» را بزنید و آن‌جا برای حسابتان رمز بگذارید، بعد همین‌جا با آن رمز وارد شوید تا کانفیگ خودش گرفته شود."
        Site.Fenix -> "ورود با گوگل داخل برنامه ممکن نیست (گوگل اجازه نمی‌دهد). با ایمیل و رمز حساب فایرفاکس وارد شوید، یا در مرورگر خودتان وارد شوید و نشانی صفحهٔ موفقیت را بچسبانید."
        Site.Veilora -> "ورود با گوگل/تلگرام داخل برنامه ممکن نیست (خودشان اجازه نمی‌دهند). با ایمیل و رمز Veilora همین‌جا وارد شوید؛ اگر حسابتان فقط با گوگل ساخته شده، «مرورگر خارجی» را بزنید و آن‌جا برای حسابتان رمز بگذارید، بعد همین‌جا با آن رمز وارد شوید تا لینک اشتراک خودش گرفته شود."
    }

    /** نشانی مسدودشده بن‌بست نیست: پیام فارسی + پیشنهاد مرورگر خارجی (که از تونل می‌رود). */
    fun blockedMessage(site: Site, url: String?): String =
        if (socialBlocked(url)) socialBlockedMessage(site)
        else "این نشانی (${hostOf(url) ?: "نامشخص"}) بیرون از سایت رسمی ${site.title} است و داخل راه باز نمی‌شود؛ " +
            "«مرورگر خارجی» را بزنید تا همان صفحه از تونل باز شود"

    /** Main-frame load failure surface: subresource errors stay silent, HTTP < 400 is not an error page. */
    enum class PageErrorKind { Network, Http, Ssl }
    fun surfacePageError(isForMainFrame: Boolean, httpStatus: Int? = null): Boolean =
        isForMainFrame && (httpStatus == null || httpStatus >= 400)
    fun pageErrorMessage(site: Site, kind: PageErrorKind, code: Int? = null): String {
        val why = when (kind) {
            PageErrorKind.Network -> "صفحهٔ رسمی ${site.title} باز نشد (شبکه/فیلتر مستقیم)"
            PageErrorKind.Http -> "سایت رسمی ${site.title} جواب ${code ?: "?"} داد"
            PageErrorKind.Ssl -> "گواهی امنیتی سایت رسمی ${site.title} معتبر نبود و صفحه باز نشد"
        }
        return "$why؛ این صفحه مستقیم می‌رود، «مرورگر خارجی» را بزنید تا از تونل باز شود، یا همین‌جا دوباره تلاش کنید"
    }

    /** راهنمای گام‌به‌گام فارسی بالای صفحه؛ گام جاری از نشانی حدس زده می‌شود. */
    fun guide(site: Site): List<String> = when (site) {
        Site.Proton -> listOf(
            "۱) با ایمیل/نام کاربری و رمز Proton وارد شوید (حساب ندارید؟ همان‌جا بسازید؛ ورود با گوگل داخل برنامه ممکن نیست).",
            "۲) فقط در بخش WireGuard configuration کشور/سرور را انتخاب کنید، اول «Create/ساخت» و بعد «Download/دانلود» را بزنید. دکمه‌های Download فهرست سرورها (مثل CA-FREE) کانفیگ OpenVPN هستند و به درد این روش نمی‌خورند.",
            "۳) هر دانلود خودش به راه اضافه می‌شود و پنجره بسته نمی‌شود؛ چند کانفیگ پشت سر هم بگیرید، بعد با دکمهٔ برگشت یا بستن پنجره برگردید.")
        Site.Windscribe -> listOf(
            "۱) این صفحه فقط برای حساب پولی (Pro/Build-A-Plan) است؛ اگر قفل Pro را می‌بینید حسابتان رایگان است، برگردید و «مسیر رایگان رسمی» را بزنید. با ایمیل/نام کاربری و رمز Windscribe وارد شوید (ورود با گوگل داخل برنامه ممکن نیست).",
            "۲) کشور و سرور را انتخاب کنید، اول «Create/ساخت» و بعد «Download/دانلود» کانفیگ WireGuard را بزنید. (سازندهٔ کانفیگ Windscribe فقط برای حساب پولی است؛ حساب رایگان کانفیگ نمی‌دهد و این روش با آن کار نمی‌کند؛ برای رایگان از تنظیمات «مسیر رایگان رسمی» را بزنید.)",
            "۳) هر دانلود خودش به راه اضافه می‌شود و پنجره بسته نمی‌شود؛ چند کانفیگ پشت سر هم بگیرید، بعد با دکمهٔ برگشت یا بستن پنجره برگردید.")
        Site.Fenix -> listOf(
            "۱) با ایمیل و رمز حساب فایرفاکس وارد شوید (ورود با گوگل داخل برنامه ممکن نیست).",
            "۲) ورود که تمام شد، خودکار به راه برمی‌گردید؛ چیزی را کپی نکنید.",
            "۳) بعد فقط «اتصال» را بزنید. مهلت ورود ۱۵ دقیقه است.")
        Site.Veilora -> listOf(
            "۱) با ایمیل و رمز Veilora وارد شوید (حساب ندارید؟ همان‌جا با ایمیل بسازید؛ رایگان است و کارت نمی‌خواهد).",
            "۲) داشبورد که باز شد، لینک اشتراک خودش گرفته می‌شود و برمی‌گردید؛ چیزی را کپی یا وارد نکنید.",
            "۳) بعد فقط «اتصال» را بزنید؛ کشور، سرور و حالت CDN از تنظیمات Veilora در راه انتخاب می‌شود.")
    }

    /**
     * مسیر رایگان رسمی Windscribe (تحقیق ۲۰۲۶-۱۲-۳۰ از راهنمای خود Windscribe): سازندهٔ کانفیگ
     * WireGuard/OpenVPN فقط برای حساب پولی (Pro/Build-A-Plan) است و پروکسی میزبانی‌شدهٔ رسمی برای
     * کلاینت ثالث وجود ندارد (SOCKS5 مستقل در ۲۰۲۲ بسته شد؛ Proxy Gateway فقط روی دستگاه خود کاربر
     * و روی تونل اپ رسمی است). پس رایگان فقط داخل محصول رسمی خودشان است: اپ اندروید/دسکتاپ و افزونهٔ
     * مرورگر (پروکسی فقط برای همان مرورگر) — بدون حساب ۲ گیگابایت/ماه، با تأیید ایمیل ۱۰ گیگابایت.
     * راه این مسیر را جعل نمی‌کند: نه API خصوصی، نه نشست/رمز کاربر، نه تونل خودش؛ فقط اپ رسمی را
     * باز می‌کند یا کاربر را به فروشگاه/صفحهٔ دانلود رسمی می‌برد و اتصال را خود اپ رسمی می‌سازد.
     */
    const val WINDS_PACKAGE = "com.windscribe.vpn"
    const val WINDS_PLAY_URL = "https://play.google.com/store/apps/details?id=com.windscribe.vpn"
    const val WINDS_DOWNLOAD_URL = "https://windscribe.com/download"
    enum class WindsFreeRoute { OpenOfficialApp, InstallOfficialApp }
    fun windsFreeRoute(installed: Boolean): WindsFreeRoute =
        if (installed) WindsFreeRoute.OpenOfficialApp else WindsFreeRoute.InstallOfficialApp
    /** Field 2026-12-31: free account landed on locked Pro generator; ask plan before opening it. */
    enum class WindsPlan { Free, Paid, Cancel }
    fun windsPlanChoice(choice: String?): WindsPlan = when (choice) {
        "free" -> WindsPlan.Free; "paid" -> WindsPlan.Paid; else -> WindsPlan.Cancel }
    const val WINDS_PLAN_TITLE = "حساب Windscribe شما چیست؟"
    const val WINDS_PLAN_TEXT =
        "سازندهٔ کانفیگ Windscribe فقط برای حساب پولی (Pro یا Build-A-Plan) است و برای حساب رایگان قفل است.\n\n" +
        "رایگان: برنامهٔ رسمی Windscribe باز می‌شود و همان‌جا وصل می‌شوید (بدون حساب ۲ گیگابایت، با تأیید ایمیل ۱۰ گیگابایت در ماه).\n" +
        "پولی: سازندهٔ کانفیگ سایت رسمی باز می‌شود تا کانفیگ داخل راه گرفته شود."
    const val WINDS_SITE_BUTTON = "Windscribe: رایگان یا پولی؟ (کانفیگ فقط Pro/Build-A-Plan)"
    fun windsFreeButton(installed: Boolean): String =
        if (installed) "باز کردن برنامهٔ رسمی Windscribe (رایگان)" else "نصب برنامهٔ رسمی Windscribe (رایگان)"
    const val WINDS_FREE_DESC =
        "رایگان فقط در برنامهٔ رسمی Windscribe است: بدون حساب ۲ گیگابایت در ماه، با تأیید ایمیل ۱۰ گیگابایت. " +
        "سازندهٔ کانفیگ فقط برای حساب پولی است و پروکسی رسمی برای برنامهٔ دیگر وجود ندارد؛ راه رمز یا نشست شما را نمی‌بیند " +
        "و برای این مسیر تونل خودش را بالا نمی‌آورد. اندروید فقط یک VPN فعال دارد: اول اتصال راه را قطع کنید، بعد در برنامهٔ رسمی وصل شوید."

    /** پیام آماده‌اتصال بعد از گرفتن خودکار کانفیگ؛ پنجره باز می‌ماند برای دانلود بیشتر. */
    fun readyMessage(site: Site, total: Int): String =
        "کانفیگ ${site.title} خودش گرفته و اضافه شد؛ حالا $total کانفیگ آمادهٔ اتصال است؛ می‌توانید باز هم دانلود کنید یا به راه برگردید"
    const val RETURN_BUTTON = "برگشت به راه (کانفیگ‌ها آماده‌اند)"
    /** بنر کوچک بعد از اولین دانلود موفق؛ پنجره برای دانلود بیشتر باز می‌ماند. */
    fun bannerText(site: Site, addedThisWindow: Int, total: Int): String =
        "✓ $addedThisWindow کانفیگ ${site.title} دانلود و به راه اضافه شد (مجموع آماده: $total). می‌توانید باز هم دانلود کنید، یا برگردید."
    fun ovpnSavedMessage(site: Site, total: Int): String =
        "کانفیگ OpenVPN ${site.title} گرفته و ذخیره شد (مجموع OpenVPN: $total)؛ اتصال OpenVPN با برنامهٔ رسمی OpenVPN انجام می‌شود و نام کاربری/رمز OpenVPN حساب را همان‌جا می‌خواهد. برای اتصال داخل راه از بخش WireGuard configuration کانفیگ WireGuard بگیرید؛ پنجره باز می‌ماند و می‌توانید باز هم دانلود کنید"
    fun openVpnMessage(site: Site): String =
        "این دانلود کانفیگ OpenVPN بود، نه WireGuard (دکمه‌های Download فهرست سرورها) و اضافه نشد؛ در بخش WireGuard configuration سایت ${site.title} $CREATE_DOWNLOAD_HINT؛ پنجره باز می‌ماند"
    /** اسکرول به بخش WireGuard configuration (صفحهٔ Proton روی فهرست OpenVPN باز می‌شود)؛ فقط اسکرول. */
    const val WIREGUARD_SCROLL_JS =
        "(()=>{const els=[...document.querySelectorAll('h1,h2,h3,section,div')];" +
        "const el=els.find(e=>/wireguard configuration/i.test(e.textContent||'')&&(e.textContent||'').length<400)" +
        "||document.getElementById('wireguard-configuration');" +
        "if(el){el.scrollIntoView({block:'start'});return 'wg'}return 'miss'})()"

    /** خطای گرفتن کانفیگ: راه بعدی فقط زدن دوبارهٔ دانلود در همان سایت رسمی است، نه وارد کردن دستی. */
    fun configFailedMessage(why: String?): String =
        "گرفتن کانفیگ نشد: $why؛ در همان سایت رسمی دوباره اول «Create/ساخت» و بعد «Download/دانلود» را بزنید"
    const val CREATE_DOWNLOAD_HINT = "اول «Create/ساخت» و بعد «Download/دانلود» را بزنید"

    const val DIRECT_NOTE =
        "این صفحه داخل راه مستقیم باز می‌شود (از تونل نمی‌رود). اگر باز نشد، «مرورگر خارجی» را بزنید؛ آن از تونل می‌رود. ورود با گوگل داخل برنامه ممکن نیست."

    /** گام جاری راهنما از روی نشانی (۰ = ورود، ۱ = دانلود/پایان)؛ فقط برای برجسته‌کردن متن است. */
    fun stepFor(site: Site, url: String?): Int {
        val u = (url ?: "").lowercase()
        return when (site) {
            Site.Proton -> if ("download" in u) 1 else 0
            Site.Windscribe -> if ("config-generator" in u || "getconfig" in u) 1 else 0
            Site.Fenix -> if (isFenixSuccess(url)) 2 else 0
            Site.Veilora -> if (VeiloraPlan.isSubscriptionLink(url) ||
                (url ?: "").lowercase().let { "dashboard" in it || "subscription" in it }) 1 else 0
        }
    }

    /**
     * نشانی موفقیت OAuth موزیلا با code و state؟ فقط دیده می‌شود تا completeSignIn خودش
     * صدا زده شود؛ کد هرگز لاگ نمی‌شود. بررسی کامل (state، کلاینت) با FenixPlan است.
     */
    fun isFenixSuccess(url: String?): Boolean {
        val u = (url ?: "").trim()
        if (hostOf(u) != "accounts.firefox.com") return false
        val path = try { URI(u).path ?: "" } catch (_: Exception) { return false }
        if (!path.startsWith("/oauth/success/")) return false
        val q = try { URI(u).rawQuery ?: "" } catch (_: Exception) { return false }
        val params = q.split('&').map { it.substringBefore('=') }
        return "code" in params && "state" in params
    }

    /** نام فایل از Content-Disposition یا نشانی؛ فقط برای تشخیص .conf و کشور از نام فایل. */
    fun fileNameOf(url: String?, contentDisposition: String?): String {
        val cd = contentDisposition ?: ""
        val m = Regex("""filename\*?=(?:UTF-8'')?"?([^";]+)"?""", RegexOption.IGNORE_CASE).find(cd)
        if (m != null) return m.groupValues[1].trim().substringAfterLast('/')
        val path = try { URI((url ?: "").trim()).path ?: "" } catch (_: Exception) { "" }
        return path.substringAfterLast('/')
    }

    /**
     * Proton generator may build the .conf client-side: blob/data download bypasses the download
     * listener (Windows BlobHookJs parity). Hook only forwards text of a download link the user
     * clicks (size-capped); no passwords, no page scraping, no JS interface.
     */
    const val BLOB_HOOK_JS = """(() => {
      if (window.__rahWgHook) return; window.__rahWgHook = true;
      const mk = URL.createObjectURL.bind(URL), blobs = {};
      URL.createObjectURL = b => { const u = mk(b); try { blobs[u] = b; } catch (e) {} return u; };
      const send = (nm, txt) => { if (txt && txt.length <= 262144) window.__rahWgConf = {name: nm, text: txt}; else window.__rahWgMiss = txt ? 'too-large' : 'empty'; };
      const miss = r => { window.__rahWgMiss = r; };
      const grab = (href, nm) => {
        if (!href) return false;
        if (href.startsWith('blob:')) {
          const b = blobs[href];
          if (b) { if (b.size <= 262144) b.text().then(t => send(nm, t)).catch(() => miss('blob-read-failed')); else miss('too-large'); }
          else fetch(href).then(r => r.text()).then(t => send(nm, t)).catch(() => miss('blob-map-miss-fetch-failed'));
          return true;
        }
        if (href.startsWith('data:')) {
          try {
            const comma = href.indexOf(','), meta = href.slice(5, comma), body = href.slice(comma + 1);
            send(nm, meta.endsWith(';base64') ? new TextDecoder().decode(Uint8Array.from(atob(body), c => c.charCodeAt(0))) : decodeURIComponent(body));
          } catch (e) { miss('data-decode-failed'); }
          return true;
        }
        return false;
      };
      document.addEventListener('click', ev => {
        const t = ev.target;
        const a = t && t.closest ? t.closest('a[download], a[href^="blob:"], a[href^="data:"]') : null;
        if (a) grab(a.getAttribute('href') || '', a.getAttribute('download') || '');
      }, true);
      const anchorClick = HTMLAnchorElement.prototype.click;
      HTMLAnchorElement.prototype.click = function () {
        if (grab(this.getAttribute('href') || this.href || '', this.getAttribute('download') || '')) return;
        return anchorClick.call(this);
      };
      const open0 = window.open;
      window.open = function (url) {
        if (typeof url === 'string' && grab(url, '')) return null;
        return open0.apply(window, arguments);
      };
    })();"""

    /** Peek, never clear: a failed parse/save must not lose the capture (the activity clears it only after a verified save). */
    const val BLOB_POLL_JS = "(()=>{const v=window.__rahWgConf||null;if(v)return JSON.stringify(v);const m=window.__rahWgMiss||null;return m?JSON.stringify({miss:m}):null})()"
    const val BLOB_CLEAR_JS = "window.__rahWgConf=null;window.__rahWgMiss=null"

    /** evaluateJavascript result of BLOB_POLL_JS → (file name, config text); null = nothing captured. */
    fun blobCapture(jsValue: String?): Pair<String, String>? {
        val raw = (jsValue ?: "").trim()
        if (raw.isEmpty() || raw == "null") return null
        val inner = try { MiniJson.parse(raw) as? String } catch (_: Exception) { null } ?: return null
        val obj = try { MiniJson.parse(inner) as? Map<*, *> } catch (_: Exception) { null } ?: return null
        val text = obj["text"] as? String ?: return null
        if (text.isEmpty() || text.toByteArray(Charsets.UTF_8).size > ModeUiPlan.MAX_IMPORT_BYTES) return null
        return ((obj["name"] as? String) ?: "") to text
    }

    /** Blob/data capture miss reason reported by the hook (map miss, decode failure, too large); null = no miss. */
    fun blobMiss(jsValue: String?): String? {
        val raw = (jsValue ?: "").trim()
        if (raw.isEmpty() || raw == "null") return null
        val inner = try { MiniJson.parse(raw) as? String } catch (_: Exception) { null } ?: return null
        val obj = try { MiniJson.parse(inner) as? Map<*, *> } catch (_: Exception) { null } ?: return null
        return obj["miss"] as? String
    }

    /**
     * Download gate (Windows parity): allowlisted host + size cap + WireGuard parse decide.
     * File name and MIME are logged by the caller, never a gate — generators serve .conf
     * downloads with odd names/types and the old name/MIME gate dropped real configs.
     */
    fun importableDownload(site: Site, url: String?): Boolean =
        site.source != null && officialHost(site, url)
    /** Why a download was refused (stage log); null = importable. */
    fun downloadRejectReason(site: Site, url: String?): String? = when {
        site.source == null -> "not-a-wg-site"
        !officialHost(site, url) -> "host-not-official:" + (hostOf(url) ?: "?")
        else -> null
    }

    /** Download redirect hop: resolved against the current URL, kept only on the service's own https hosts. */
    fun isDownloadRedirect(status: Int): Boolean = status in setOf(301, 302, 303, 307, 308)
    fun redirectTarget(site: Site, currentUrl: String?, location: String?): String? {
        val loc = (location ?: "").trim(); if (loc.isEmpty()) return null
        val resolved = try { URI((currentUrl ?: "").trim()).resolve(loc).toString() } catch (_: Exception) { return null }
        return resolved.takeIf { officialHost(site, it) }
    }
}
