package com.rahvpn.app

import android.annotation.SuppressLint
import android.app.Activity
import android.content.Intent
import android.graphics.Color
import android.graphics.Typeface
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.KeyEvent
import android.view.View
import android.view.inputmethod.EditorInfo
import android.webkit.CookieManager
import android.webkit.DownloadListener
import android.webkit.GeolocationPermissions
import android.webkit.PermissionRequest
import android.webkit.ValueCallback
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import androidx.webkit.ProxyConfig
import androidx.webkit.ProxyController
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import java.io.File
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Proxy
import java.net.Socket
import java.net.URL
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread

/**
 * «مرورگرها» (owner item 3) window on Android, in the dedicated :browser process.
 *
 * Identity: WebView.setDataDirectorySuffix(profile id) before any WebView exists → this profile's own
 * cookies/cache/history/logins. Proxy: androidx.webkit ProxyController (process-global, which is exactly
 * right in this dedicated process) pointing at the profile engine's loopback SOCKS5; no DIRECT rule is ever
 * added. The locked method starts first as a standalone engine (Plan.browserSpec, no system TUN), its foreign
 * exit is verified through the proxy (BrowserPlan.judgeOpen), then the runtime leak self-test runs in the real
 * WebView (dead-proxy load must fail, in-browser trace must show the method exit, RTCPeerConnection must be
 * removed — WebView has no fail-closed WebRTC/UDP switch, so WebRTC is off, verified per launch). Only then
 * may a user page load. Method drop = blank page + engine stop, never direct. Closing kills this process so
 * the next profile starts with a clean suffix/proxy. One browser window at a time on Android.
 */
class BrowserWindowActivity : Activity() {
    companion object { const val EXTRA_ID = "profileId"; @Volatile var suffixSetFor: String? = null }

    private val ui = Handler(Looper.getMainLooper())
    private lateinit var profile: BrowserProfile
    private lateinit var status: TextView
    private lateinit var address: EditText
    private lateinit var container: LinearLayout
    private var web: WebView? = null
    @Volatile private var engine: Candidate? = null
    @Volatile private var port = 0
    @Volatile private var baselineIp: String? = null
    @Volatile private var healthy = false
    @Volatile private var exitCountry: String? = null
    @Volatile private var closing = false
    private var fileCallback: ValueCallback<Array<Uri>>? = null

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val id = intent.getStringExtra(EXTRA_ID) ?: run { finish(); return }
        val (list, _) = BrowserStore.load(this)
        profile = list.firstOrNull { it.id == id } ?: run { finish(); return }

        // identity first: the suffix must be set before any WebView / android.webkit call in this process
        if (Build.VERSION.SDK_INT >= 28) {
            val cur = suffixSetFor
            if (cur != null && cur != profile.id) {
                // process still holds another profile's identity: exit so the next open starts clean
                finish(); android.os.Process.killProcess(android.os.Process.myPid()); return
            }
            if (cur == null) try { WebView.setDataDirectorySuffix(profile.id); suffixSetFor = profile.id } catch (_: Exception) { }
        }

        window.statusBarColor = Portal.BG_TOP; window.navigationBarColor = Portal.BG_BOTTOM
        val m = BrowserPlan.methodOf(profile.method)
        title = profile.name + " — " + (m?.title ?: profile.method)
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; setBackgroundColor(Portal.BG_TOP)
        }
        val bar = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; setPadding(dp(8), dp(8), dp(8), 0) }
        address = EditText(this).apply {
            hint = "نشانی سایت یا جست‌وجو"; setTextColor(Portal.FG); setHintTextColor(Portal.DIM); textSize = 15f
            isEnabled = false; imeOptions = EditorInfo.IME_ACTION_GO
            setOnEditorActionListener { _, actionId, ev ->
                if (actionId == EditorInfo.IME_ACTION_GO || ev?.keyCode == KeyEvent.KEYCODE_ENTER) {
                    navigate(text.toString()); true
                } else false
            }
        }
        fun navBtn(label: String, act: () -> Unit) = Button(this).apply {
            text = label; setTextColor(Portal.FG); setBackgroundColor(Color.rgb(28, 35, 80))
            setOnClickListener { if (healthy) act() }
        }
        bar.addView(navBtn("›") { if (web?.canGoBack() == true) web?.goBack() })
        bar.addView(navBtn("‹") { if (web?.canGoForward() == true) web?.goForward() })
        bar.addView(navBtn("⟳") { web?.reload() })
        bar.addView(navBtn("⌂") { navigate(BrowserPlan.HOME_URL) })
        bar.addView(address, LinearLayout.LayoutParams(0, -2, 1f))
        bar.addView(Button(this).apply {
            text = "برو"; setTextColor(Portal.FG); setBackgroundColor(Color.rgb(28, 35, 80))
            setOnClickListener { navigate(address.text.toString()) }
        })
        root.addView(bar)
        status = TextView(this).apply {
            textSize = 13f; setTextColor(Color.rgb(245, 158, 11))
            textDirection = View.TEXT_DIRECTION_RTL; setPadding(dp(12), dp(6), dp(12), dp(6))
        }
        root.addView(status)
        container = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        root.addView(container, LinearLayout.LayoutParams(-1, 0, 1f))
        setContentView(root)

        thread(isDaemon = true, name = "browser-engine") { start() }
    }

    private fun say(text: String, bad: Boolean = false) {
        ui.post {
            if (closing) return@post
            status.text = text
            status.setTextColor(if (bad) Color.rgb(244, 63, 94) else Color.rgb(245, 158, 11))
        }
        android.util.Log.i("RahVPN", "مرورگر «" + profile.name + "»: " + text)
    }

    private fun start() {
        val openStartMs = System.currentTimeMillis() // debug 5b: ONE 240s deadline for engine + leak gate
        fun capMs(stageMs: Long) = BrowserPlan.openStageTimeoutMs(System.currentTimeMillis() - openStartMs, stageMs)
        try {
            if (Build.VERSION.SDK_INT < 28) {
                say("جداسازی هویت مرورگر به اندروید ۹ یا بالاتر نیاز دارد؛ مرورگر باز نمی‌شود", true); return
            }
            if (!WebViewFeature.isFeatureSupported(WebViewFeature.PROXY_OVERRIDE) ||
                !WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)) {
                say("WebView این دستگاه پروکسی جداگانهٔ مرورگر را پشتیبانی نمی‌کند؛ مرورگر باز نمی‌شود (به‌روزرسانی WebView لازم است)", true)
                return
            }
            port = BrowserStore.allocatePort()
            if (port == 0) { say("پورت آزاد برای موتور مرورگر پیدا نشد؛ مرورگر باز نمی‌شود", true); return }
            baselineIp = directTrace()?.ip
            val spec = Plan.browserSpec(profile, port)
                ?: run { say("روش قفل‌شدهٔ این مرورگر شناخته‌شده نیست؛ باز نمی‌شود", true); return }
            val c = Candidate(this, spec, Candidate.hasIPv6(this))
            c.countryOverride = profile.country
            c.uplinkBase = port + 10
            engine = c
            say("روش «" + (BrowserPlan.methodOf(profile.method)?.title ?: profile.method) +
                "» در حال بالا آمدن است؛ مرورگر هنوز ساخته نشده…")
            val stageThread = thread(isDaemon = true) {
                while (!closing && !healthy) {
                    c.stage?.let { s -> ui.post { if (!healthy && !closing) status.text = s + "…" } }
                    Thread.sleep(700)
                }
            }
            // overall open deadline: engine runs on its own thread; past the cap it is disposed, browser stays closed
            var up = false
            val engineThread = thread(isDaemon = true, name = "browser-engine") { up = try { c.run() } catch (_: Throwable) { false } }
            engineThread.join(capMs(BrowserPlan.OPEN_DEADLINE_SEC * 1000L).coerceAtLeast(1))
            if (engineThread.isAlive) {
                c.dispose(); engineThread.join(10_000)
                stageThread.interrupt()
                say("روش این مرورگر در ${BrowserPlan.OPEN_DEADLINE_SEC} ثانیه بالا نیامد — مرورگر باز نشد", true)
                shutdownEngine(); return
            }
            stageThread.interrupt()
            if (closing) return
            if (!up) {
                say("روش این مرورگر بالا نیامد" + (c.why?.let { ": $it" } ?: "") + " — مرورگر باز نشد", true)
                shutdownEngine(); return
            }
            val facts = facts(c.trace)
            val verdict = BrowserPlan.judgeOpen(profile, facts)
            if (!verdict.allowed) { say(verdict.reasonFa, true); shutdownEngine(); return }
            say("خروجی روش ثابت شد (" + facts.exitCountry + ")؛ آزمون نشت داخل مرورگر…")
            val leak = leakTest(openStartMs) // debug 5b: leak stage shares the same deadline, no fresh budget
            if (closing) return
            if (capMs(1) == 0L) {
                say("مرورگر در ${BrowserPlan.OPEN_DEADLINE_SEC} ثانیه (موتور + آزمون نشت) آماده نشد — باز نشد", true)
                shutdownEngine(); return
            }
            val leakVerdict = BrowserPlan.judgeLeakTest(profile, leak)
            if (!leakVerdict.allowed) { say(leakVerdict.reasonFa, true); shutdownEngine(); return }
            healthy = true
            exitCountry = leak.liveExitCountry
            ui.post {
                address.isEnabled = true
                showHome()
            }
            // country only in the status line too — never the raw exit IP
            say("متصل از روش «" + (BrowserPlan.methodOf(profile.method)?.title ?: profile.method) +
                "» — خروجی " + BrowserPlan.exitCountryDisplay(leak.liveExitCountry) + "؛ آزمون نشت قبول شد")
            watchdog()
        } catch (e: Exception) {
            say("مرورگر باز نشد: " + e.javaClass.simpleName + " — " + e.message, true)
            shutdownEngine()
        }
    }

    private fun facts(t: Trace?) = BrowserFacts(
        methodConfigured = BrowserStore.methodConfigured(this, profile),
        methodUp = engine?.engineAlive == true,
        proxyListening = listening(port),
        remoteDns = true, // SOCKS5 hostname form: the engine resolves names, never this phone
        proxyPort = port,
        exitIp = t?.ip, exitCountry = t?.loc, baselineIp = baselineIp,
        systemVpnUp = NetWatch.foreignVpn(this) != null,
    )

    private fun listening(p: Int): Boolean = try {
        Socket().use { it.connect(InetSocketAddress("127.0.0.1", p), 1500); true }
    } catch (_: Exception) { false }

    /** Baseline exit without the profile proxy (real IP, or a foreign VPN's exit when one is up). */
    private fun directTrace(): Trace? = try {
        val conn = URL("https://www.cloudflare.com/cdn-cgi/trace").openConnection() as HttpURLConnection
        conn.connectTimeout = 6000; conn.readTimeout = 6000
        conn.setRequestProperty("User-Agent", "RahVPN/" + VERSION)
        val body = conn.inputStream.bufferedReader().readText()
        conn.disconnect()
        Trace.parse(body)
    } catch (_: Exception) { null }

    /**
     * Runtime leak self-test in the real WebView: (1) proxy pointed at a dead port must fail to load the trace
     * page (no direct fallback), (2) proxy pointed at the profile engine must load it and show the method exit,
     * (3) RTCPeerConnection must be absent (removed by the document-start script).
     */
    private fun leakTest(openStartMs: Long): BrowserLeakFacts {
        fun capMs(stageMs: Long) = BrowserPlan.openStageTimeoutMs(System.currentTimeMillis() - openStartMs, stageMs) // debug 5b
        var deadFailed = false
        var liveIp: String? = null; var liveCc: String? = null
        var rtcChecked = false; var rtcRemoved = false
        val done = CountDownLatch(1)
        ui.post {
            val w = createWebView()
            web = w
            container.addView(w, LinearLayout.LayoutParams(-1, -1))
            thread(isDaemon = true, name = "browser-leak") {
                try {
                    // (1) dead proxy
                    setProxy(port + 19, openStartMs)
                    deadFailed = capMs(12_000) > 0 && loadAndWait(w, "https://www.cloudflare.com/cdn-cgi/trace", capMs(12_000)) != true
                    if (deadFailed && !closing && capMs(1) > 0) {
                        // (2) live proxy
                        setProxy(port, openStartMs)
                        if (capMs(30_000) > 0 && loadAndWait(w, "https://www.cloudflare.com/cdn-cgi/trace", capMs(30_000)) == true) {
                            val body = eval(w, "document.body ? document.body.innerText : ''", openStartMs)
                            val t = Trace.parse(unquote(body))
                            liveIp = t?.ip; liveCc = t?.loc
                        }
                        // (3) WebRTC API must be gone on this https page
                        val kind = unquote(eval(w, "typeof RTCPeerConnection", openStartMs))
                        rtcRemoved = kind == "undefined"
                        rtcChecked = rtcRemoved
                    }
                } finally { done.countDown() }
            }
        }
        done.await(capMs(60_000).coerceAtLeast(1), TimeUnit.MILLISECONDS) // debug 5b: capped by overall deadline
        return BrowserLeakFacts(deadProxyFailed = deadFailed, liveExitIp = liveIp, liveExitCountry = liveCc,
            baselineIp = baselineIp, webRtcChecked = rtcChecked, webRtcCandidates = emptyArray(),
            webRtcApiRemoved = rtcRemoved)
    }

    private fun setProxy(p: Int, openStartMs: Long) {
        val latch = CountDownLatch(1)
        val config = ProxyConfig.Builder().addProxyRule("socks5://127.0.0.1:$p").build()
        ProxyController.getInstance().setProxyOverride(config, { it.run() }) { latch.countDown() }
        latch.await(BrowserPlan.openStageTimeoutMs(System.currentTimeMillis() - openStartMs, 10_000).coerceAtLeast(1), TimeUnit.MILLISECONDS)
    }

    /** Load [url] on the UI thread, wait for finish/error. True = loaded, false = error, null = timeout. */
    @Volatile private var loadResult: Boolean? = null
    @Volatile private var loadLatch: CountDownLatch? = null

    private fun loadAndWait(w: WebView, url: String, timeoutMs: Long): Boolean? {
        loadResult = null
        val latch = CountDownLatch(1); loadLatch = latch
        ui.post { w.loadUrl(url) }
        latch.await(timeoutMs, TimeUnit.MILLISECONDS)
        return loadResult
    }

    private fun eval(w: WebView, script: String, openStartMs: Long): String {
        var out = ""
        val latch = CountDownLatch(1)
        ui.post {
            w.evaluateJavascript(script) { v -> out = v ?: ""; latch.countDown() }
        }
        latch.await(BrowserPlan.openStageTimeoutMs(System.currentTimeMillis() - openStartMs, 10_000).coerceAtLeast(1), TimeUnit.MILLISECONDS)
        return out
    }

    private fun unquote(json: String): String {
        val t = json.trim()
        if (t.isEmpty() || t == "null") return ""
        return try {
            org.json.JSONObject("{\"v\":$t}").getString("v")
        } catch (_: Exception) { t.trim('"') }
    }

    @SuppressLint("SetJavaScriptEnabled")
    private fun createWebView(): WebView {
        val fp = BrowserPlan.fingerprint(profile)
        val w = WebView(this)
        w.settings.apply {
            javaScriptEnabled = true
            domStorageEnabled = true
            databaseEnabled = true
            userAgentString = fp.userAgent
            setSupportMultipleWindows(true)
            javaScriptCanOpenWindowsAutomatically = true
            setGeolocationEnabled(false)
            mixedContentMode = WebSettings.MIXED_CONTENT_NEVER_ALLOW
            cacheMode = WebSettings.LOAD_DEFAULT
        }
        CookieManager.getInstance().setAcceptCookie(true)
        CookieManager.getInstance().setAcceptThirdPartyCookies(w, true)
        // fixed fingerprint + WebRTC removal, before any page script (document-start)
        val script = BrowserPlan.navigatorScript(fp) +
            "try{Object.defineProperty(window,'RTCPeerConnection',{value:undefined,configurable:false});}catch(e){}" +
            "try{Object.defineProperty(window,'webkitRTCPeerConnection',{value:undefined,configurable:false});}catch(e){}" +
            "try{if(navigator.mediaDevices){navigator.mediaDevices.getUserMedia=undefined;}}catch(e){}"
        WebViewCompat.addDocumentStartJavaScript(w, script, setOf("*"))
        w.webViewClient = object : WebViewClient() {
            override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                val url = request.url.toString()
                if (!healthy) return !(url == "about:blank" ||
                    url.startsWith("https://www.cloudflare.com/cdn-cgi/trace"))
                val v = BrowserPlan.judgeNavigation(true, url)
                // proactive A: subframe to a private host is blocked silently, not spammed via say().
                // Residual: POST navigations never reach shouldOverrideUrlLoading at all.
                if (!v.allowed) { if (request.isForMainFrame) say(v.reasonFa, true); return true }
                return false
            }
            override fun onPageFinished(view: WebView, url: String) {
                if (loadLatch != null && url.startsWith("https://www.cloudflare.com/cdn-cgi/trace")) {
                    // an error page also finishes: only a trace body counts, checked by the caller via innerText;
                    // here a finish with no error callback means the load itself succeeded
                    if (loadResult == null) loadResult = true
                    loadLatch?.countDown()
                }
                if (healthy) ui.post { address.setText(BrowserPlan.addressDisplay(url, url == "about:blank")) }
            }
            override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
                if (request.isForMainFrame && loadLatch != null) {
                    loadResult = false
                    loadLatch?.countDown()
                }
            }
        }
        w.webChromeClient = object : WebChromeClient() {
            override fun onCreateWindow(view: WebView?, isDialog: Boolean, isUserGesture: Boolean, msg: android.os.Message?): Boolean {
                if (!healthy) return false
                val child = createWebView()
                container.removeAllViews(); container.addView(child, LinearLayout.LayoutParams(-1, -1)); web = child
                (msg?.obj as? WebView.WebViewTransport)?.webView = child; msg?.sendToTarget(); return true
            }
            override fun onCloseWindow(window: WebView?) { window?.destroy() }
            override fun onPermissionRequest(request: PermissionRequest) = request.deny()
            override fun onGeolocationPermissionsShowPrompt(origin: String, callback: GeolocationPermissions.Callback) =
                callback.invoke(origin, false, false)
            override fun onShowFileChooser(view: WebView, callback: ValueCallback<Array<Uri>>,
                                           params: FileChooserParams): Boolean {
                fileCallback?.onReceiveValue(null)
                fileCallback = callback
                return try {
                    @Suppress("DEPRECATION")
                    startActivityForResult(params.createIntent(), 41); true
                } catch (_: Exception) { fileCallback = null; false }
            }
        }
        w.setDownloadListener(DownloadListener { url, userAgent, contentDisposition, mimeType, _ ->
            downloadThroughProxy(url, userAgent, contentDisposition, mimeType)
        })
        return w
    }

    /** Downloads go through the profile SOCKS proxy by hand — the system DownloadManager would bypass it.
     *  proactive A: judged like a navigation (private/trace/userinfo refused), redirects followed
     *  manually (<=5 hops, each target re-judged, cookies re-read per hop), non-2xx is failure,
     *  unique name (never overwrite), .part file renamed only when complete. */
    private fun downloadThroughProxy(url: String, userAgent: String?, disposition: String?, mime: String?) {
        if (!healthy) { say("دانلود بدون روش مرورگر انجام نمی‌شود", true); return }
        val v = BrowserPlan.judgeNavigation(true, url)
        if (!v.allowed) { say(v.reasonFa, true); return }
        thread(isDaemon = true, name = "browser-download") {
            var tmp: File? = null
            try {
                val raw = android.webkit.URLUtil.guessFileName(url, disposition, mime)
                    .replace(Regex("[^A-Za-z0-9._-]"), "_").trim('.').ifEmpty { "download" }
                val dir = File(filesDir, "browsers/" + profile.id + "/Downloads").apply { mkdirs() }
                val name = BrowserPlan.uniqueDownloadName(raw, dir.list()?.toSet())
                val proxy = Proxy(Proxy.Type.SOCKS, InetSocketAddress("127.0.0.1", port))
                var target = url
                var hops = 0
                while (true) {
                    val conn = URL(target).openConnection(proxy) as HttpURLConnection
                    conn.instanceFollowRedirects = false   // a redirect target must pass the judge too
                    conn.connectTimeout = 20_000; conn.readTimeout = 60_000
                    if (!userAgent.isNullOrEmpty()) conn.setRequestProperty("User-Agent", userAgent)
                    CookieManager.getInstance().getCookie(target)?.let { conn.setRequestProperty("Cookie", it) }
                    val code = conn.responseCode
                    if (code in 300..399) {
                        val loc = conn.getHeaderField("Location")
                        conn.disconnect()
                        val next = if (loc == null) null else try { URL(URL(target), loc).toString() } catch (_: Exception) { null }
                        if (next == null || ++hops > 5 || !BrowserPlan.judgeNavigation(true, next).allowed) {
                            say("دانلود به نشانی نامجاز هدایت شد", true); return@thread
                        }
                        target = next; continue
                    }
                    if (code !in 200..299) { conn.disconnect(); say("دانلود کامل نشد: HTTP $code", true); return@thread }
                    tmp = File(dir, "$name.part").apply { delete() }
                    val expected = conn.contentLengthLong
                    val copied = conn.inputStream.use { input -> tmp!!.outputStream().use { input.copyTo(it) } }
                    conn.disconnect()
                    if (expected >= 0 && copied != expected) {
                        tmp!!.delete(); say("دانلود کامل نشد", true); return@thread
                    }
                    if (!tmp!!.renameTo(File(dir, name))) { tmp!!.delete(); say("دانلود کامل نشد", true); return@thread }
                    tmp = null
                    say("دانلود در پوشهٔ هویت همین مرورگر ذخیره شد: $name")
                    return@thread
                }
            } catch (e: Exception) {
                tmp?.delete()
                say("دانلود کامل نشد: " + e.javaClass.simpleName, true)
            }
        }
    }

    /** Internal home: rendered by the host, never navigated to as a URL; country only, no exit IP. */
    private fun showHome() {
        if (!healthy) return
        address.setText("")
        web?.loadDataWithBaseURL("about:blank",
            BrowserPlan.embeddedHomeHtml(profile.name,
                BrowserPlan.methodOf(profile.method)?.title ?: profile.method,
                exitCountry, emptyArray(), emptyArray(), BrowserSettings()),
            "text/html", "utf-8", null)
    }

    private fun navigate(text: String) {
        if (!healthy) return
        val u = BrowserPlan.normalizeAddress(text)
        if (u == BrowserPlan.HOME_URL) { showHome(); return }
        val v = BrowserPlan.judgeNavigation(true, u)
        if (!v.allowed) { say(v.reasonFa, true); return }
        web?.loadUrl(u)
    }

    private fun watchdog() {
        thread(isDaemon = true, name = "browser-watchdog") {
            var tick = 0
            while (!closing && healthy) {
                Thread.sleep(1000)
                if (closing || !healthy) break
                if (engine?.engineAlive != true) {
                    failClosed("روش این مرورگر افتاد؛ مرورگر بسته شد تا هیچ داده‌ای مستقیم نرود"); break
                }
                if (++tick < 20) continue
                tick = 0
                val t = Trace.viaSocks(port, 7000)
                if (closing || !healthy) break
                val v = BrowserPlan.judgeWhileOpen(profile, facts(t))
                if (!v.allowed) { failClosed(v.reasonFa); break }
            }
        }
    }

    /** Fail closed: blank the page first, then stop the engine. No direct fallback, ever. */
    private fun failClosed(reason: String) {
        if (closing) return
        healthy = false
        ui.post {
            address.isEnabled = false
            try { web?.loadUrl("about:blank") } catch (_: Exception) { }
        }
        say(reason, true)
        shutdownEngine()
    }

    private fun shutdownEngine() {
        val e = engine; engine = null
        if (e != null) thread(isDaemon = true) { try { e.dispose() } catch (_: Exception) { } }
    }

    @Deprecated("Deprecated in Java")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        super.onActivityResult(requestCode, resultCode, data)
        if (requestCode == 41) {
            val result = if (resultCode == RESULT_OK && data?.data != null) arrayOf(data.data!!) else null
            fileCallback?.onReceiveValue(result)
            fileCallback = null
        }
    }

    @Deprecated("Deprecated in Java")
    override fun onBackPressed() {
        val w = web
        if (healthy && w != null && w.canGoBack()) w.goBack() else finish()
    }

    override fun onDestroy() {
        closing = true
        healthy = false
        shutdownEngine()
        try { web?.destroy() } catch (_: Exception) { }
        super.onDestroy()
        // exit this process: the next profile must start with its own data-directory suffix and proxy
        android.os.Process.killProcess(android.os.Process.myPid())
    }

    // startPage (exit-IP home) removed: showHome() renders embeddedHomeHtml, country only.
}
