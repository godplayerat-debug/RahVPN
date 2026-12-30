package com.rahvpn.app

import android.app.Activity
import android.content.Intent
import android.graphics.Color
import android.graphics.Typeface
import android.net.Uri
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.view.View
import android.webkit.CookieManager
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.URL

/**
 * مرورگر داخلی سایت رسمی Proton / Windscribe / فینیکس / Veilora: کاربر با حساب خودش در همان سایت
 * رسمی وارد می‌شود و راهنمای فارسی بالای صفحه گام‌ها را می‌گوید. برنامه رمز را نمی‌بیند:
 * نه JS interface و نه جعل User-Agent؛ برای Veilora فقط خود لینک اشتراکی که داشبورد نشان
 * می‌دهد با اسکریپت محدود VeiloraPlan.CAPTURE_JS از صفحه خوانده می‌شود (نه ورودی/رمز/کوکی).
 * فقط میزبان مجاز باز می‌شود، فایل
 * .confای که کاربر خودش دانلود زده با کوکی همان نشست گرفته و وارد می‌شود و نشانی موفقیت
 * فینیکس دیده و ورود خودش تمام می‌شود. خود برنامه از تونل مستثناست، پس این صفحه مستقیم
 * می‌رود؛ دکمهٔ «مرورگر خارجی» (از تونل) همیشه هست و وقتی VPN وصل است هم کار می‌کند.
 */
class OfficialSiteActivity : Activity() {
    companion object {
        const val EXTRA_SITE = "site"
        private const val CAPTURE_GAP_MS = 1_500L
        private const val CAPTURE_TRIES = 12   // ~۱۸ ثانیه اسکن داشبورد بعد از هر لود صفحه
        const val EXTRA_URL = "url"
        fun intent(c: android.content.Context, site: OfficialSitePlan.Site, url: String? = null): Intent =
            Intent(c, OfficialSiteActivity::class.java).putExtra(EXTRA_SITE, site.id).putExtra(EXTRA_URL, url)
    }

    private lateinit var site: OfficialSitePlan.Site
    private lateinit var web: WebView
    private lateinit var hostLine: TextView
    private lateinit var guideLine: TextView
    private var startUrl: String = ""
    @Volatile private var done = false
    private val ui = Handler(Looper.getMainLooper())
    /** Veilora: داشبورد SPA است و لینک اشتراک بعد از لود صفحه می‌آید؛ چند بار با فاصله جست‌وجو می‌شود. */
    private var captureTries = 0
    private val capturePoll = object : Runnable {
        override fun run() {
            if (done || isFinishing) return
            if (site.source != null) scanForBlobConf() else if (site == OfficialSitePlan.Site.Veilora) scanForVeiloraLink() else return
            if (site.source != null || ++captureTries < CAPTURE_TRIES) ui.postDelayed(this, CAPTURE_GAP_MS)
        }
    }

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()
    private fun tv(text: String, sp: Float, color: Int, bold: Boolean = false) = TextView(this).apply {
        this.text = text; textSize = sp; setTextColor(color); if (bold) typeface = Typeface.DEFAULT_BOLD
        textDirection = View.TEXT_DIRECTION_RTL
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        site = OfficialSitePlan.Site.of(intent.getStringExtra(EXTRA_SITE)) ?: run { finish(); return }
        startUrl = intent.getStringExtra(EXTRA_URL)?.takeIf { it.isNotEmpty() } ?: site.startUrl ?: run { finish(); return }
        window.statusBarColor = Portal.BG_TOP; window.navigationBarColor = Portal.BG_BOTTOM

        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; background = Portal.bg(); layoutDirection = View.LAYOUT_DIRECTION_RTL
        }
        // نوار راهنما: عنوان + میزبان واقعی + گام‌ها + یادداشت مستقیم/مرورگر خارجی
        val bar = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(12), dp(16), dp(10)) }
        bar.addView(tv("سایت رسمی ${site.title}", 16f, Portal.FG, true), LinearLayout.LayoutParams(-1, -2))
        hostLine = tv(OfficialSitePlan.hostOf(startUrl) ?: "", 12f, Portal.CYAN).apply { textDirection = View.TEXT_DIRECTION_LTR }
        bar.addView(hostLine, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(2) })
        guideLine = tv(guideText(0), 12.5f, Portal.DIM).apply { setPadding(0, dp(6), 0, 0) }
        bar.addView(guideLine, LinearLayout.LayoutParams(-1, -2))
        bar.addView(tv(OfficialSitePlan.DIRECT_NOTE, 11.5f, Portal.AMBER).apply { setPadding(0, dp(6), 0, 0) },
            LinearLayout.LayoutParams(-1, -2))
        val buttons = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; setPadding(0, dp(8), 0, 0) }
        fun btn(label: String, onClick: () -> Unit) = tv(label, 13f, Portal.LILAC, true).apply {
            gravity = Gravity.CENTER; isClickable = true; background = Portal.glass(this@OfficialSiteActivity, 12)
            setPadding(dp(12), dp(8), dp(12), dp(8)); setOnClickListener { onClick() }
        }
        buttons.addView(btn("مرورگر خارجی") { openExternal(web.url ?: startUrl) },
            LinearLayout.LayoutParams(0, -2, 1f).apply { marginEnd = dp(6) })
        buttons.addView(btn("برگشت به راه") { finish() }, LinearLayout.LayoutParams(0, -2, 1f))
        bar.addView(buttons, LinearLayout.LayoutParams(-1, -2))
        root.addView(bar, LinearLayout.LayoutParams(-1, -2))

        web = WebView(this)
        with(web.settings) {
            javaScriptEnabled = true
            domStorageEnabled = true
            @Suppress("DEPRECATION") databaseEnabled = true
            allowFileAccess = false
            allowContentAccess = false
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            // User-Agent پیش‌فرض خود WebView می‌ماند؛ جعل نمی‌شود
        }
        CookieManager.getInstance().setAcceptCookie(true)
        CookieManager.getInstance().setAcceptThirdPartyCookies(web, true)
        web.webViewClient = object : WebViewClient() {
            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                val url = request.url.toString()
                if (site == OfficialSitePlan.Site.Fenix && OfficialSitePlan.isFenixSuccess(url)) {
                    completeFenix(url); return true
                }
                // Veilora: خود لینک اشتراک باز نمی‌شود؛ همان‌جا گرفته و ذخیره می‌شود (لینک هرگز لاگ نمی‌شود)
                if (site == OfficialSitePlan.Site.Veilora) {
                    VeiloraPlan.findSubscriptionLink(url)?.let { captureVeilora(it); return true }
                }
                if (OfficialSitePlan.allowed(site, url)) return false
                // ورود اجتماعی: پیام روشن روی خط راهنما می‌ماند (نه فقط toast/دیالوگ گذرا) تا کاربر بداند راه بعدی چیست
                if (OfficialSitePlan.socialBlocked(url)) {
                    guideLine.text = OfficialSitePlan.socialBlockedMessage(site)
                    guideLine.setTextColor(Portal.AMBER)
                }
                // بیرون از فهرست مجاز داخل برنامه باز نمی‌شود و بن‌بست هم نیست: همان نشانی با مرورگر خارجی (از تونل) پیشنهاد می‌شود
                android.app.AlertDialog.Builder(this@OfficialSiteActivity)
                    .setMessage(OfficialSitePlan.blockedMessage(site, url))
                    .setPositiveButton("مرورگر خارجی") { _, _ -> openExternal(url) }
                    .setNegativeButton("ماندن همین‌جا", null).show()
                return true
            }

            override fun onPageFinished(view: WebView, url: String) {
                hostLine.text = OfficialSitePlan.hostOf(url) ?: url
                if (!OfficialSitePlan.socialBlocked(url)) {
                    guideLine.setTextColor(Portal.DIM)
                    guideLine.text = guideText(OfficialSitePlan.stepFor(site, url))
                }
                if (site == OfficialSitePlan.Site.Fenix && OfficialSitePlan.isFenixSuccess(url)) completeFenix(url)
                if (site.source != null && OfficialSitePlan.allowed(site, url)) {
                    // blob/data .conf hook (Proton generator); poll for the captured text
                    web.evaluateJavascript(OfficialSitePlan.BLOB_HOOK_JS, null)
                    captureTries = 0
                    ui.removeCallbacks(capturePoll)
                    ui.postDelayed(capturePoll, CAPTURE_GAP_MS)
                }
                if (site == OfficialSitePlan.Site.Veilora) {
                    VeiloraPlan.findSubscriptionLink(url)?.let { captureVeilora(it) }
                        ?: run {
                            // داشبورد بعد از ورود لینک را نشان می‌دهد؛ اسکن محدود و تکراری تا دیده شود
                            captureTries = 0
                            ui.removeCallbacks(capturePoll)
                            ui.postDelayed(capturePoll, CAPTURE_GAP_MS)
                        }
                }
            }

            /**
             * Veilora: اگر خود داشبورد برای نمایش وضعیت/QR به لینک اشتراک درخواست زد، همان درخواست
             * نشانهٔ لینک است؛ گرفته می‌شود و بدنه‌اش داخل WebView لود نمی‌شود (خودمان می‌گیریمش).
             * هیچ درخواست دیگری دست نمی‌خورد و هیچ API خصوصی‌ای صدا زده نمی‌شود.
             */
            override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): WebResourceResponse? {
                if (site == OfficialSitePlan.Site.Veilora && !done) {
                    val link = VeiloraPlan.findSubscriptionLink(request.url.toString())
                    if (link != null) {
                        ui.post { captureVeilora(link) }
                        return WebResourceResponse("text/plain", "utf-8", ByteArrayInputStream(ByteArray(0)))
                    }
                }
                return null
            }
        }
        web.setDownloadListener { url, userAgent, contentDisposition, mime, _ ->
            if (site == OfficialSitePlan.Site.Veilora && VeiloraPlan.findSubscriptionLink(url) != null)
                captureVeilora(VeiloraPlan.findSubscriptionLink(url)!!)
            else if (OfficialSitePlan.importableDownload(site, url, contentDisposition, mime))
                downloadConfig(url, userAgent, OfficialSitePlan.fileNameOf(url, contentDisposition))
            else toast("فقط کانفیگ WireGuard (.conf) از سایت رسمی خودش گرفته می‌شود")
        }
        root.addView(web, LinearLayout.LayoutParams(-1, 0, 1f))
        setContentView(root)
        web.loadUrl(startUrl)
    }

    private fun guideText(step: Int): String =
        OfficialSitePlan.guide(site).mapIndexed { i, g -> if (i == step) "◀ $g" else g }.joinToString("\n")

    private fun toast(t: String) { Toast.makeText(this, t, Toast.LENGTH_LONG).show() }

    private fun openExternal(url: String) {
        try { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url))) }
        catch (_: Exception) { toast("مرورگر خارجی پیدا نشد") }
    }

    /** Veilora: فقط لینک اشتراکی که داشبورد نشان می‌دهد از صفحه خوانده می‌شود (VeiloraPlan.CAPTURE_JS). */
    private fun scanForVeiloraLink() {
        if (done || !::web.isInitialized) return
        val host = OfficialSitePlan.hostOf(web.url)
        if (host != VeiloraPlan.SITE_HOST) return
        web.evaluateJavascript(VeiloraPlan.CAPTURE_JS) { v ->
            VeiloraPlan.captureResult(v)?.let { captureVeilora(it) }
        }
    }

    /**
     * لینک اشتراک گرفته‌شده ذخیره و با یک دریافت واقعی بررسی می‌شود؛ لینک مرده (E211) ذخیره نمی‌ماند
     * و کاربر روی همان سایت می‌ماند تا دوباره وارد شود. لینک هرگز لاگ نمی‌شود.
     */
    private fun captureVeilora(link: String) {
        if (done) return
        if (!VeiloraNet.saveLink(applicationContext, link)) return
        done = true
        ui.removeCallbacks(capturePoll)
        toast("لینک اشتراک Veilora گرفته شد؛ در حال بررسی سرورها…")
        val app = applicationContext
        Thread {
            val err = VeiloraNet.refresh(app)
            val code = VeiloraNet.lastErrorCode
            ui.post {
                when {
                    err == null -> {
                        State.log("ورود Veilora انجام شد؛ لینک اشتراک خودش گرفته شد")
                        toast(VeiloraNet.readyMessage(VeiloraNet.lastServers.size)); finish()
                    }
                    code == Err.VeiloraNoLink -> {
                        VeiloraNet.signOut(app); done = false
                        toast(err)
                    }
                    else -> {
                        // سهمیه/سرور/شبکه: لینک معتبر است و می‌ماند؛ اتصال همان خطا را با کدش نشان می‌دهد
                        State.log("ورود Veilora انجام شد؛ بررسی اشتراک: $err")
                        toast(err); finish()
                    }
                }
            }
        }.start()
    }

    /** ورود فینیکس با نشانی موفقیت دیده‌شده خودش تمام می‌شود؛ کد هرگز لاگ نمی‌شود. */
    private fun completeFenix(url: String) {
        if (done) return; done = true
        toast("ورود انجام شد؛ در حال برگشت به راه…")
        val app = applicationContext
        Thread {
            val err = try { FenixNet.completeSignIn(app, url) } catch (e: Exception) { e.message }
            ui.post {
                if (err == null) { State.log("ورود فینیکس از مرورگر داخلی انجام شد"); toast("ورود به حساب فایرفاکس انجام شد") }
                else { State.log("ورود فینیکس نشد: $err"); toast(err) }
                finish()
            }
        }.start()
    }

    /** Blob/data .conf captured by the hook: validate + store + auto-return (same path as download). */
    private fun scanForBlobConf() {
        if (done || !::web.isInitialized) return
        if (!OfficialSitePlan.allowed(site, web.url)) return
        web.evaluateJavascript(OfficialSitePlan.BLOB_POLL_JS) { v ->
            val cap = OfficialSitePlan.blobCapture(v) ?: return@evaluateJavascript
            if (done) return@evaluateJavascript
            val source = site.source ?: return@evaluateJavascript
            State.log("${site.title}: wg blob capture name='${cap.first}' chars=${cap.second.length}")
            if (!WgConfigPlan.parse(cap.second, source, cap.first, "").ok) {
                toast("این فایل کانفیگ WireGuard نیست"); return@evaluateJavascript
            }
            done = true
            val app = applicationContext
            Thread {
                var msg: String? = null; var ok = false
                try {
                    val total = WgStore.addImportsDetailed(app, source, listOf(WgConfigPlan.Import(cap.second, cap.first, fetchedAtSec = System.currentTimeMillis() / 1000)))
                    if (total < 0) throw IllegalStateException(WgStore.lastStoreError ?: "ذخیره‌گاه کانفیگ خوانا نیست")
                    ok = true; msg = OfficialSitePlan.readyMessage(site, total)
                } catch (e: Exception) { msg = OfficialSitePlan.configFailedMessage(e.message) }
                ui.post {
                    if (ok) { State.log("کانفیگ WireGuard از سایت رسمی ${site.title} وارد شد"); toast(msg!!); finish() }
                    else { done = false; toast(msg!!) }
                }
            }.start()
        }
    }

    /**
     * فایل .confای که کاربر خودش روی دانلود زده، با کوکی همان نشست سایت رسمی و سقف اندازه
     * گرفته، با WgConfigPlan بررسی و در WgStore ذخیره می‌شود؛ بعد خودکار برمی‌گردیم.
     * متن کانفیگ و کلیدها هرگز لاگ نمی‌شوند.
     */
    private fun downloadConfig(url: String, userAgent: String?, fileName: String) {
        if (done) return; done = true
        val source = site.source ?: return
        toast("در حال گرفتن کانفیگ…")
        val app = applicationContext
        Thread {
            var msg: String? = null; var ok = false
            try {
                val c = URL(url).openConnection() as HttpURLConnection
                c.connectTimeout = 20_000; c.readTimeout = 20_000
                c.instanceFollowRedirects = true
                CookieManager.getInstance().getCookie(url)?.let { c.setRequestProperty("Cookie", it) }
                if (!userAgent.isNullOrEmpty()) c.setRequestProperty("User-Agent", userAgent)
                try {
                    if (c.responseCode !in 200..299) throw IllegalStateException("سایت رسمی جواب ${c.responseCode} داد")
                    val out = ByteArrayOutputStream()
                    c.inputStream.use { ins ->
                        val buf = ByteArray(8192)
                        while (true) {
                            val n = ins.read(buf); if (n < 0) break
                            out.write(buf, 0, n)
                            if (out.size() > ModeUiPlan.MAX_IMPORT_BYTES) throw IllegalStateException("فایل کانفیگ بیش از حد بزرگ است")
                        }
                    }
                    val text = String(out.toByteArray(), Charsets.UTF_8)
                    val imp = WgConfigPlan.Import(text, fileName, fetchedAtSec = System.currentTimeMillis() / 1000)
                    if (!WgConfigPlan.parse(text, source, fileName, "").ok)
                        throw IllegalStateException("این فایل کانفیگ WireGuard معتبر نبود")
                    val total = WgStore.addImportsDetailed(app, source, listOf(imp))
                    if (total < 0) throw IllegalStateException(WgStore.lastStoreError ?: "ذخیره‌گاه کانفیگ خوانا نیست")
                    ok = true; msg = OfficialSitePlan.readyMessage(site, total)
                } finally { c.disconnect() }
            } catch (e: Exception) { msg = OfficialSitePlan.configFailedMessage(e.message) }
            ui.post {
                if (ok) { State.log("کانفیگ WireGuard از سایت رسمی ${site.title} وارد شد"); toast(msg!!); finish() }
                else { done = false; toast(msg!!) }
            }
        }.start()
    }

    @Deprecated("Activity API")
    override fun onBackPressed() {
        if (::web.isInitialized && web.canGoBack()) web.goBack() else super.onBackPressed()
    }

    override fun onDestroy() {
        ui.removeCallbacks(capturePoll)
        if (::web.isInitialized) { web.stopLoading(); web.destroy() }
        super.onDestroy()
    }

}
