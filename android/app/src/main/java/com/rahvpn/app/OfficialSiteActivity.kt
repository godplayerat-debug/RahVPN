package com.rahvpn.app

import android.app.Activity
import android.content.Intent
import android.graphics.Color
import android.graphics.Typeface
import android.net.Uri
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.Message
import android.view.Gravity
import android.view.View
import android.webkit.CookieManager
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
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
    private lateinit var banner: LinearLayout
    private lateinit var bannerText: TextView
    private var addedThisWindow = 0
    private var lastImportedSig: String? = null
    private val storeLock = Any()
    private var startUrl: String = ""
    @Volatile private var done = false
    private val ui = Handler(Looper.getMainLooper())
    /** Veilora: داشبورد SPA است و لینک اشتراک بعد از لود صفحه می‌آید؛ چند بار با فاصله جست‌وجو می‌شود. */
    private var captureTries = 0
    private var docStartHook = false
    private var mainFrameError = false   // error guide must survive the onPageFinished that follows it
    private var lastFailedCapture: String? = null
    private var lastMiss: String? = null
    private var generatorReached = false
    private var generatorRedirected = false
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
        if (site == OfficialSitePlan.Site.WindscribeSignup && android.os.Build.VERSION.SDK_INT >= 28) {
            try { WebView.setDataDirectorySuffix("signup-" + System.nanoTime()) } catch (_: Exception) { }
        }
        startUrl = intent.getStringExtra(EXTRA_URL)?.takeIf { it.isNotEmpty() } ?: site.startUrl ?: run { finish(); return }
        window.statusBarColor = Portal.BG_TOP; window.navigationBarColor = Portal.BG_BOTTOM

        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; background = Portal.bg(); layoutDirection = View.LAYOUT_DIRECTION_RTL
        }
        // نوار راهنما: عنوان + میزبان واقعی + گام‌ها + یادداشت مستقیم/مرورگر خارجی
        val bar = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(12), dp(16), dp(10)) }
        bar.addView(tv(if (site == OfficialSitePlan.Site.WindscribeSignup) "ساخت حساب رایگان Windscribe"
            else "سایت رسمی ${site.title}", 17f, Portal.FG, true), LinearLayout.LayoutParams(-1, -2))
        hostLine = tv(OfficialSitePlan.hostOf(startUrl) ?: "", 12f, Portal.CYAN).apply { textDirection = View.TEXT_DIRECTION_LTR }
        bar.addView(hostLine, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(2) })
        guideLine = tv(guideText(0), 12.5f, Portal.DIM).apply {
            setPadding(dp(12), dp(10), dp(12), dp(10))
            background = Portal.glass(this@OfficialSiteActivity, 16)
        }
        bar.addView(guideLine, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        bar.addView(tv(OfficialSitePlan.DIRECT_NOTE, 11.5f, Portal.AMBER).apply { setPadding(0, dp(6), 0, 0) },
            LinearLayout.LayoutParams(-1, -2))
        val buttons = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; setPadding(0, dp(8), 0, 0) }
        fun btn(label: String, onClick: () -> Unit) = tv(label, 13f, Portal.LILAC, true).apply {
            gravity = Gravity.CENTER; isClickable = true; background = Portal.glass(this@OfficialSiteActivity, 14)
            setPadding(dp(12), dp(10), dp(12), dp(10)); setOnClickListener { onClick() }
        }
        if (site != OfficialSitePlan.Site.WindscribeSignup) buttons.addView(btn("مرورگر خارجی") { openExternal(web.url ?: startUrl) },
            LinearLayout.LayoutParams(0, -2, 1f).apply { marginEnd = dp(6) })
        buttons.addView(btn("برگشت به راه") { finish() }, LinearLayout.LayoutParams(0, -2, 1f))
        bar.addView(buttons, LinearLayout.LayoutParams(-1, -2))
        // بنر کوچک بعد از اولین دانلود موفق: noticeable ولی غیرمزاحم؛ پنجره برای دانلود بیشتر باز می‌ماند
        bannerText = tv("", 13f, Portal.FG, true)
        banner = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; visibility = View.GONE
            background = Portal.glass(this@OfficialSiteActivity, 12); setPadding(dp(12), dp(10), dp(12), dp(10))
        }
        banner.addView(bannerText, LinearLayout.LayoutParams(-1, -2))
        banner.addView(btn(OfficialSitePlan.RETURN_BUTTON) { finish() },
            LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        bar.addView(banner, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        root.addView(bar, LinearLayout.LayoutParams(-1, -2))

        web = WebView(this)
        with(web.settings) {
            javaScriptEnabled = true
            domStorageEnabled = true
            @Suppress("DEPRECATION") databaseEnabled = true
            allowFileAccess = false
            allowContentAccess = false
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            setSupportMultipleWindows(true)   // target=_blank reaches onCreateWindow below instead of dying silently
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

            override fun onPageStarted(view: WebView, url: String, favicon: android.graphics.Bitmap?) {
                mainFrameError = false
            }

            override fun doUpdateVisitedHistory(view: WebView, url: String, isReload: Boolean) {
                maybeRedirectToGenerator(url)   // SPA sign-in route change: onPageFinished may not fire
            }

            override fun onPageFinished(view: WebView, url: String) {
                val path = try { java.net.URI(url).path ?: "?" } catch (_: Exception) { "?" }
                State.log("${site.title}: ناوبری سایت رسمی تمام شد host=${OfficialSitePlan.hostOf(url) ?: "?"} path=$path ok=true")
                maybeRedirectToGenerator(url)
                if (site.source != null && OfficialSitePlan.isGeneratorPage(site, url))
                    web.evaluateJavascript(OfficialSitePlan.WIREGUARD_SCROLL_JS, null)
                hostLine.text = OfficialSitePlan.hostOf(url) ?: url
                if (!mainFrameError && !OfficialSitePlan.socialBlocked(url)) {
                    guideLine.setTextColor(Portal.DIM)
                    guideLine.text = guideText(OfficialSitePlan.stepFor(site, url))
                }
                if (site == OfficialSitePlan.Site.Fenix && OfficialSitePlan.isFenixSuccess(url)) completeFenix(url)
                if (site.source != null && OfficialSitePlan.allowed(site, url)) {
                    // blob/data .conf hook (Proton generator); document-start when supported, else inject now; poll for the captured text
                    if (!docStartHook) web.evaluateJavascript(OfficialSitePlan.BLOB_HOOK_JS, null)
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

            override fun onReceivedError(view: WebView, request: WebResourceRequest, error: android.webkit.WebResourceError) {
                if (OfficialSitePlan.surfacePageError(request.isForMainFrame)) {
                    State.log("${site.title}: ناوبری سایت رسمی نشد host=${OfficialSitePlan.hostOf(request.url.toString()) ?: "?"} ok=false (${error.errorCode})")
                    showPageError(OfficialSitePlan.PageErrorKind.Network, error.errorCode)
                }
            }

            override fun onReceivedHttpError(view: WebView, request: WebResourceRequest, errorResponse: WebResourceResponse) {
                if (OfficialSitePlan.surfacePageError(request.isForMainFrame, errorResponse.statusCode)) {
                    State.log("${site.title}: ناوبری سایت رسمی نشد host=${OfficialSitePlan.hostOf(request.url.toString()) ?: "?"} ok=false (http ${errorResponse.statusCode})")
                    showPageError(OfficialSitePlan.PageErrorKind.Http, errorResponse.statusCode)
                }
            }

            override fun onReceivedSslError(view: WebView, handler: android.webkit.SslErrorHandler, error: android.net.http.SslError) {
                handler.cancel()   // never proceed past a bad certificate
                State.log("${site.title}: ناوبری سایت رسمی نشد host=${OfficialSitePlan.hostOf(error.url) ?: "?"} ok=false (ssl ${error.primaryError})")
                showPageError(OfficialSitePlan.PageErrorKind.Ssl, error.primaryError)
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
        web.webChromeClient = object : WebChromeClient() {
            override fun onCreateWindow(view: WebView, isDialog: Boolean, isUserGesture: Boolean, resultMsg: Message): Boolean {
                if (!isUserGesture) return false
                val child = WebView(this@OfficialSiteActivity)
                child.webViewClient = object : WebViewClient() {
                    override fun shouldOverrideUrlLoading(v: WebView, request: WebResourceRequest): Boolean {
                        val url = request.url.toString()
                        val action = OfficialSitePlan.newWindowAction(site, url)
                        State.log("${site.title}: پنجرهٔ جدید host=${OfficialSitePlan.hostOf(url) ?: "?"} action=$action")
                        when (action) {
                            OfficialSitePlan.NewWindowAction.LoadHere -> when {
                                site == OfficialSitePlan.Site.Fenix && OfficialSitePlan.isFenixSuccess(url) -> completeFenix(url)
                                site == OfficialSitePlan.Site.Veilora && VeiloraPlan.findSubscriptionLink(url) != null ->
                                    captureVeilora(VeiloraPlan.findSubscriptionLink(url)!!)
                                else -> web.loadUrl(url)
                            }
                            OfficialSitePlan.NewWindowAction.BlockExternal -> {
                                if (OfficialSitePlan.socialBlocked(url)) {
                                    guideLine.text = OfficialSitePlan.socialBlockedMessage(site)
                                    guideLine.setTextColor(Portal.AMBER)
                                }
                                android.app.AlertDialog.Builder(this@OfficialSiteActivity)
                                    .setMessage(OfficialSitePlan.blockedMessage(site, url))
                                    .setPositiveButton("مرورگر خارجی") { _, _ -> openExternal(url) }
                                    .setNegativeButton("ماندن همین‌جا", null).show()
                            }
                            OfficialSitePlan.NewWindowAction.Ignore -> Unit
                        }
                        ui.post { child.destroy() }
                        return true
                    }
                }
                val transport = resultMsg.obj as WebView.WebViewTransport
                transport.webView = child
                resultMsg.sendToTarget()
                return true
            }
        }
        web.setDownloadListener { url, userAgent, contentDisposition, mime, _ ->
            val name = OfficialSitePlan.fileNameOf(url, contentDisposition)
            State.log("${site.title}: " + OfficialSitePlan.captureLog(
                if (url.startsWith("blob:")) "blob" else if (url.startsWith("data:")) "data" else "https",
                name, mime, null, OfficialSitePlan.hostOf(url)))
            if (site == OfficialSitePlan.Site.Veilora && VeiloraPlan.findSubscriptionLink(url) != null)
                captureVeilora(VeiloraPlan.findSubscriptionLink(url)!!)
            else if (OfficialSitePlan.importableDownload(site, url))
                downloadConfig(url, userAgent, name, mime)
            else {
                State.log("${site.title}: دانلود رد شد reason=${OfficialSitePlan.downloadRejectReason(site, url)} name='$name' mime='${mime ?: ""}'")
                toast(if (site == OfficialSitePlan.Site.WindscribeSignup)
                    "این دانلود داخل راه باز نمی‌شود؛ ساخت حساب را همین‌جا تمام کنید و برگردید"
                    else "فقط سرور WireGuard از سایت رسمی خودش گرفته می‌شود؛ ${OfficialSitePlan.CREATE_DOWNLOAD_HINT}")
            }
        }
        root.addView(web, LinearLayout.LayoutParams(-1, 0, 1f))
        setContentView(root)
        if (site.source != null && WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)) {
            // hook before any page script (onPageFinished injection missed early createObjectURL calls)
            WebViewCompat.addDocumentStartJavaScript(web, OfficialSitePlan.BLOB_HOOK_JS, setOf("*"))
            docStartHook = true
        }
        State.log("${site.title}: سایت رسمی باز شد host=${OfficialSitePlan.hostOf(startUrl) ?: "?"} docStartHook=$docStartHook" +
            if (site.source != null) "؛ در سازندهٔ کانفیگ WireGuard ${OfficialSitePlan.CREATE_DOWNLOAD_HINT}" else "") // نشانی/رمز ساخت حساب هرگز لاگ نمی‌شود
        web.loadUrl(startUrl)
    }

    /** Sign-in landed on account Home instead of the generator: go there ourselves, once,
     *  and never again after the generator was reached (the user may browse Home afterwards). */
    private fun maybeRedirectToGenerator(url: String) {
        if (site.source == null || done) return
        if (OfficialSitePlan.isGeneratorPage(site, url)) { generatorReached = true; return }
        if (generatorReached || generatorRedirected || !OfficialSitePlan.needsGeneratorRedirect(site, url)) return
        generatorRedirected = true
        val path = try { java.net.URI(url).path ?: "?" } catch (_: Exception) { "?" }
        State.log("${site.title}: ورود تمام شد ولی صفحهٔ خانهٔ حساب آمد (host=${OfficialSitePlan.hostOf(url) ?: "?"} path=$path)؛ خودکار به سازندهٔ کانفیگ WireGuard می‌روم")
        toast("ورود انجام شد؛ در حال رفتن به سازندهٔ کانفیگ WireGuard…")
        web.loadUrl(startUrl)
    }

    private fun showBanner(total: Int) {
        addedThisWindow++
        bannerText.text = OfficialSitePlan.bannerText(site, addedThisWindow, total)
        banner.visibility = View.VISIBLE
        State.log("${site.title}: wg multi-download added=$addedThisWindow total=$total؛ پنجره باز می‌ماند")
    }

    private fun guideText(step: Int): String =
        OfficialSitePlan.guide(site).mapIndexed { i, g -> if (i == step) "◀ $g" else g }.joinToString("\n")

    private fun toast(t: String) { Toast.makeText(this, t, Toast.LENGTH_LONG).show() }

    private fun showPageError(kind: OfficialSitePlan.PageErrorKind, code: Int?) {
        mainFrameError = true
        guideLine.text = OfficialSitePlan.pageErrorMessage(site, kind, code)
        guideLine.setTextColor(Portal.AMBER)
    }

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

    /** Blob/data .conf captured by the hook: validate + store + auto-return only on total > 0 (same path as download).
     *  The capture stays in the page until a verified save clears it; a failed parse/save keeps it (logged once). */
    private fun scanForBlobConf() {
        if (done || !::web.isInitialized) return
        if (!OfficialSitePlan.officialHost(site, web.url)) return
        web.evaluateJavascript(OfficialSitePlan.BLOB_POLL_JS) { v ->
            OfficialSitePlan.blobMiss(v)?.let { miss ->
                if (miss != lastMiss) {
                    lastMiss = miss
                    State.log("${site.title}: wg blob miss reason=$miss؛ کانفیگ گرفته نشد، دوباره ${OfficialSitePlan.CREATE_DOWNLOAD_HINT}")
                    toast("کانفیگ گرفته نشد ($miss)؛ دوباره ${OfficialSitePlan.CREATE_DOWNLOAD_HINT}")
                }
                return@evaluateJavascript
            }
            val cap = OfficialSitePlan.blobCapture(v) ?: return@evaluateJavascript
            if (done) return@evaluateJavascript
            val sig = cap.first + "|" + cap.second.length + "|" + cap.second.hashCode()
            if (sig == lastFailedCapture || sig == lastImportedSig) return@evaluateJavascript   // same capture already handled; next download replaces it
            val source = site.source ?: return@evaluateJavascript
            State.log("${site.title}: " + OfficialSitePlan.captureLog("blob", cap.first, null, null,
                OfficialSitePlan.hostOf(web.url)) + " chars=${cap.second.length}")
            if (WgConfigPlan.looksOpenVpn(cap.second)) {
                lastImportedSig = sig
                val app2 = applicationContext
                Thread {
                    val ov = synchronized(storeLock) { WgStore.addOvpn(app2, source, WgConfigPlan.Import(cap.second, cap.first, fetchedAtSec = System.currentTimeMillis() / 1000)) }
                    ui.post {
                        if (ov > 0) { State.log("${site.title}: ovpn saved total=$ov " + (WgConfigPlan.parseOvpn(cap.second, cap.first)?.let { WgConfigPlan.ovpnSummary(it) } ?: "")); toast(OfficialSitePlan.ovpnSavedMessage(site, ov)); showBanner(ov) }
                        else toast(OfficialSitePlan.openVpnMessage(site))
                    }
                }.start()
                return@evaluateJavascript
            }
            val parsed = WgConfigPlan.parse(cap.second, source, cap.first, "")
            if (!parsed.ok) {
                lastFailedCapture = sig
                State.log("${site.title}: wg blob parse problem: ${parsed.problems.joinToString(", ")}؛ دوباره ${OfficialSitePlan.CREATE_DOWNLOAD_HINT}")
                toast("این فایل کانفیگ WireGuard نیست؛ دوباره ${OfficialSitePlan.CREATE_DOWNLOAD_HINT}")
                return@evaluateJavascript
            }
            val app = applicationContext
            Thread {
                var msg: String? = null; var total = 0
                try {
                    total = synchronized(storeLock) { WgStore.addImportsDetailed(app, source, listOf(WgConfigPlan.Import(cap.second, cap.first, fetchedAtSec = System.currentTimeMillis() / 1000))) }
                    if (total < 0) throw IllegalStateException(WgStore.lastStoreError ?: "ذخیره‌گاه کانفیگ خوانا نیست")
                    msg = OfficialSitePlan.readyMessage(site, total)
                } catch (e: Exception) { msg = OfficialSitePlan.configFailedMessage(e.message) }
                ui.post {
                    State.log("${site.title}: wg save total=$total")
                    if (total > 0) {
                        lastImportedSig = sig
                        web.evaluateJavascript(OfficialSitePlan.BLOB_CLEAR_JS, null)
                        State.log("کانفیگ WireGuard از سایت رسمی ${site.title} وارد شد؛ پنجره برای دانلود بیشتر باز می‌ماند")
                        toast(msg!!); showBanner(total)
                    } else { lastFailedCapture = sig; State.log("${site.title}: wg save failed total=$total؛ capture kept"); toast(msg!!) }
                }
            }.start()
        }
    }

    /**
     * فایل .confای که کاربر خودش روی دانلود زده، با کوکی همان نشست سایت رسمی و سقف اندازه
     * گرفته، با WgConfigPlan بررسی و در WgStore ذخیره می‌شود؛ بعد خودکار برمی‌گردیم.
     * متن کانفیگ و کلیدها هرگز لاگ نمی‌شوند.
     */
    private fun downloadConfig(url: String, userAgent: String?, fileName: String, mime: String? = null) {
        val source = site.source ?: return
        toast("در حال گرفتن کانفیگ…")
        val app = applicationContext
        Thread {
            var msg: String? = null; var ok = false; var okTotal = 0
            try {
                var current = url
                var hops = 0
                while (true) {
                    if (!OfficialSitePlan.officialHost(site, current))
                        throw IllegalStateException("دانلود به میزبان غیررسمی رفت (${OfficialSitePlan.hostOf(current) ?: "?"}) و گرفته نشد")
                    val c = URL(current).openConnection() as HttpURLConnection
                    c.connectTimeout = 20_000; c.readTimeout = 20_000
                    c.instanceFollowRedirects = false   // every hop is rechecked against officialHost below
                    CookieManager.getInstance().getCookie(current)?.let { c.setRequestProperty("Cookie", it) }
                    if (!userAgent.isNullOrEmpty()) c.setRequestProperty("User-Agent", userAgent)
                    try {
                        val code = c.responseCode
                        if (OfficialSitePlan.isDownloadRedirect(code)) {
                            val next = OfficialSitePlan.redirectTarget(site, current, c.getHeaderField("Location"))
                                ?: throw IllegalStateException("redirect دانلود به میزبان غیررسمی رفت و گرفته نشد")
                            if (++hops > 5) throw IllegalStateException("redirect دانلود بیش از حد شد")
                            State.log("${site.title}: wg download redirect hop=$hops host=${OfficialSitePlan.hostOf(next) ?: "?"}")
                            current = next
                        } else {
                            if (code !in 200..299) throw IllegalStateException("سایت رسمی جواب $code داد")
                            State.log("${site.title}: " + OfficialSitePlan.captureLog("https", fileName, mime, code,
                                OfficialSitePlan.hostOf(current)) + " hops=$hops")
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
                            if (WgConfigPlan.looksOpenVpn(text)) {
                                val ov = synchronized(storeLock) { WgStore.addOvpn(app, source, WgConfigPlan.Import(text, fileName, fetchedAtSec = System.currentTimeMillis() / 1000)) }
                                if (ov <= 0) throw IllegalStateException(OfficialSitePlan.openVpnMessage(site))
                                State.log("${site.title}: ovpn saved total=$ov " + (WgConfigPlan.parseOvpn(text, fileName)?.let { WgConfigPlan.ovpnSummary(it) } ?: ""))
                                ok = true; okTotal = ov; msg = OfficialSitePlan.ovpnSavedMessage(site, ov)
                                break
                            }
                            val imp = WgConfigPlan.Import(text, fileName, fetchedAtSec = System.currentTimeMillis() / 1000)
                            val parsed = WgConfigPlan.parse(text, source, fileName, "")
                            if (!parsed.ok) {
                                State.log("${site.title}: wg download parse problem: ${parsed.problems.joinToString(", ")}")
                                throw IllegalStateException("این فایل کانفیگ WireGuard معتبر نبود (${parsed.problems.firstOrNull() ?: "?"})")
                            }
                            val total = synchronized(storeLock) { WgStore.addImportsDetailed(app, source, listOf(imp)) }
                            State.log("${site.title}: wg save total=$total")
                            if (total < 0) throw IllegalStateException(WgStore.lastStoreError ?: "ذخیره‌گاه کانفیگ خوانا نیست")
                            if (total == 0) throw IllegalStateException("هیچ کانفیگ قابل استفاده‌ای ذخیره نشد")
                            ok = true; okTotal = total; msg = OfficialSitePlan.readyMessage(site, total)
                            break
                        }
                    } finally { c.disconnect() }
                }
            } catch (e: Exception) { msg = if (e.message?.contains("OpenVPN") == true) e.message else OfficialSitePlan.configFailedMessage(e.message) }
            ui.post {
                if (ok) { State.log("کانفیگ WireGuard از سایت رسمی ${site.title} وارد شد؛ پنجره برای دانلود بیشتر باز می‌ماند"); toast(msg!!); showBanner(okTotal) }
                else {
                    State.log("${site.title}: wg download failed: $msg"); toast(msg!!)
                    if (msg?.contains("OpenVPN") == true) web.evaluateJavascript(OfficialSitePlan.WIREGUARD_SCROLL_JS, null)
                }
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
