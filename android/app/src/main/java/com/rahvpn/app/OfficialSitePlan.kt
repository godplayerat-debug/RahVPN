package com.rahvpn.app

import java.net.URI

/**
 * مرورگر داخلی سایت رسمی (Proton / Windscribe / فینیکس) — منطق خالص، بدون اندروید و شبکه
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
        Proton("proton", "Proton VPN", "https://account.protonvpn.com/downloads", WgConfigPlan.Source.Proton),
        Windscribe("windscribe", "Windscribe", "https://windscribe.com/getconfig/wireguard", WgConfigPlan.Source.Windscribe),
        /** نشانی شروع فینیکس از FenixNet.signInUrl می‌آید (PKCE تازه)؛ این‌جا ثابت نیست. */
        Fenix("fenix", "Firefox VPN (فینیکس)", null, null);

        companion object { fun of(id: String?): Site? = values().firstOrNull { it.id == (id ?: "").trim().lowercase() } }
    }

    /** میزبان‌های مجاز هر سایت (خودش و زیردامنه‌هایش). ورود با گوگل میزبان خودش را دارد. */
    private val HOSTS = mapOf(
        Site.Proton to listOf("protonvpn.com", "proton.me", "accounts.google.com"),
        Site.Windscribe to listOf("windscribe.com", "accounts.google.com"),
        Site.Fenix to listOf("accounts.firefox.com", "accounts.mozilla.org", "accounts.google.com"))

    fun hostOf(url: String?): String? = try {
        val u = URI((url ?: "").trim())
        if (!u.scheme.equals("https", true)) null else u.host?.lowercase()
    } catch (_: Exception) { null }

    /** فقط https و فقط میزبان‌های خود سرویس (و گوگل برای ورود اجتماعی) داخل برنامه باز می‌شود. */
    fun allowed(site: Site, url: String?): Boolean {
        val h = hostOf(url) ?: return false
        return HOSTS[site].orEmpty().any { h == it || h.endsWith(".$it") }
    }

    /** راهنمای گام‌به‌گام فارسی بالای صفحه؛ گام جاری از نشانی حدس زده می‌شود. */
    fun guide(site: Site): List<String> = when (site) {
        Site.Proton -> listOf(
            "۱) با حساب Proton خودتان وارد شوید (حساب ندارید؟ همان‌جا بسازید).",
            "۲) در بخش Downloads، WireGuard و کشور دلخواه را انتخاب و فایل .conf را دانلود کنید.",
            "۳) دانلود که زده شد، کانفیگ خودش وارد راه می‌شود و برمی‌گردید؛ بعد فقط «اتصال» را بزنید.")
        Site.Windscribe -> listOf(
            "۱) با حساب Windscribe خودتان وارد شوید (حساب ندارید؟ همان‌جا بسازید).",
            "۲) کشور و سرور را انتخاب و روی ساخت/دانلود کانفیگ WireGuard بزنید.",
            "۳) دانلود که زده شد، کانفیگ خودش وارد راه می‌شود و برمی‌گردید؛ بعد فقط «اتصال» را بزنید.")
        Site.Fenix -> listOf(
            "۱) با حساب فایرفاکس وارد شوید (رمز یا Continue with Google).",
            "۲) ورود که تمام شد، خودکار به راه برمی‌گردید؛ چیزی را کپی نکنید.",
            "۳) بعد فقط «اتصال» را بزنید. مهلت ورود ۱۵ دقیقه است.")
    }

    const val DIRECT_NOTE =
        "این صفحه داخل راه مستقیم باز می‌شود (از تونل نمی‌رود). اگر باز نشد یا ورود با گوگل گیر کرد، «مرورگر خارجی» را بزنید؛ آن از تونل می‌رود."

    /** گام جاری راهنما از روی نشانی (۰ = ورود، ۱ = دانلود/پایان)؛ فقط برای برجسته‌کردن متن است. */
    fun stepFor(site: Site, url: String?): Int {
        val u = (url ?: "").lowercase()
        return when (site) {
            Site.Proton -> if ("download" in u) 1 else 0
            Site.Windscribe -> if ("getconfig" in u) 1 else 0
            Site.Fenix -> if (isFenixSuccess(url)) 2 else 0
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
     * دانلودی که کاربر خودش زده قابل واردکردن است؟ فقط Proton/Windscribe، فقط .conf
     * (یا نوع محتوای متنی/باینری عمومی با نام .conf). هر دانلود دیگری داخل برنامه نمی‌آید.
     */
    fun importableDownload(site: Site, url: String?, contentDisposition: String?, mime: String?): Boolean {
        if (site.source == null) return false
        if (!allowed(site, url)) return false
        val name = fileNameOf(url, contentDisposition).lowercase()
        if (!name.endsWith(".conf")) return false
        val m = (mime ?: "").lowercase().substringBefore(';').trim()
        return m.isEmpty() || m in listOf("application/octet-stream", "text/plain", "application/x-wireguard-profile")
    }
}
