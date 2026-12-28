package com.rahvpn.app

import android.content.Context
import android.util.Log
import java.io.File
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URL
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Executors
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLSocketFactory
import kotlin.concurrent.thread

/**
 * دریافت و اسکن کانفیگ رایگان خودکار اندروید (پورت FreeConfigScan.cs ویندوز، بدون واسط —
 * ویندوز هم مستقیم از raw GitHub / آینه‌های jsDelivr می‌گیرد):
 * ۱) فهرست کشور (کش ۳۰ دقیقه‌ای؛ آینه‌ها با فاصلهٔ ۱٫۵ ثانیه مسابقه می‌دهند)
 * ۲) دست‌دهی TCP/TLS هم‌زمان روی حداکثر POOL_CAP کانفیگ
 * ۳) درخواست واقعی trace از داخل ایکس‌ری اسکن و بررسی کشور خروجی؛ بهترین + پشتیبان‌ها.
 * مرحلهٔ ۳ ویندوز (دانلود ۲۵۶KB) این‌جا نیست؛ رتبه با تأخیر trace است.
 */
object FreeConfigNet {
    @Volatile var lastError: String? = null; private set
    @Volatile var lastTitle: String? = null; private set

    private fun cacheDir(ctx: Context) = File(ctx.filesDir, "free").apply { mkdirs() }
    private fun usable(text: String?) = !text.isNullOrEmpty() && FreeConfigPlan.parseAll(text).isNotEmpty()

    /** یک فایل Countries/: کش تازه همان لحظه؛ وگرنه مسابقهٔ آینه‌ها؛ هیچ‌کدام نرسید → کش هر سنی. */
    private fun fetch(ctx: Context, file: String, timeoutMs: Int, cancelled: () -> Boolean): Pair<String?, String?> {
        val cf = File(cacheDir(ctx), "list-$file.txt")
        var cached: String? = null; var age = Long.MAX_VALUE
        try {
            if (cf.exists()) {
                cached = cf.readText()
                age = System.currentTimeMillis() / 1000 - cf.lastModified() / 1000
            }
        } catch (_: Exception) { }
        if (usable(cached) && age in 0 until FreeConfigPlan.CACHE_FRESH_SEC) return cached to "cache"
        val none = !usable(cached)
        val net = raceMirrors(file, if (none) maxOf(timeoutMs, FreeConfigPlan.NO_CACHE_FETCH_MS) else timeoutMs, cancelled)
        if (usable(net)) {
            try { cf.writeText(net!!) } catch (_: Exception) { }
            return net to "net"
        }
        return if (usable(cached)) cached to "stale-cache" else null to null
    }

    /** آینه‌ها مسابقه می‌دهند: هر کدام MIRROR_STAGGER_MS بعد از قبلی شروع می‌شود؛ اولین بدنهٔ دارای لینک برنده است. */
    private fun raceMirrors(file: String, timeoutMs: Int, cancelled: () -> Boolean): String? {
        val urls = FreeConfigPlan.urls(file)
        val stagger = minOf(FreeConfigPlan.MIRROR_STAGGER_MS, maxOf(200, timeoutMs / 3))
        val q = LinkedBlockingQueue<String>()
        urls.forEachIndexed { i, u ->
            thread(isDaemon = true, name = "free-mirror-$i") {
                try {
                    if (i > 0) Thread.sleep(stagger.toLong() * i)
                    if (cancelled()) return@thread
                    val body = httpGet(u, timeoutMs) ?: return@thread
                    if (usable(body)) q.put(body)
                } catch (_: Exception) { }
            }
        }
        val end = System.currentTimeMillis() + timeoutMs
        while (System.currentTimeMillis() < end && !cancelled()) {
            val left = end - System.currentTimeMillis()
            q.poll(minOf(left, 500).coerceAtLeast(1), TimeUnit.MILLISECONDS)?.let { return it }
        }
        return null
    }

    private fun httpGet(u: String, timeoutMs: Int): String? = try {
        val c = URL(u).openConnection() as HttpURLConnection
        c.connectTimeout = timeoutMs; c.readTimeout = timeoutMs
        c.setRequestProperty("User-Agent", "RahVPN")
        try {
            if (c.responseCode != 200) null
            else c.inputStream.bufferedReader().use { it.readText() }
        } finally { c.disconnect() }
    } catch (e: Exception) { Log.i("RahVPN", "free fetch $u: $e"); null }

    /** دست‌دهی مرحلهٔ ۱: TCP و اگر TLS/REALITY است دست‌دهی TLS با SNI؛ میلی‌ثانیه یا -1. */
    private fun handshake(l: FreeConfigPlan.Link, timeoutMs: Int): Int {
        val t0 = System.currentTimeMillis()
        return try {
            Socket().use { s ->
                s.connect(InetSocketAddress(l.host, l.port), timeoutMs)
                if (l.tlsSni != null) {
                    val ssl = (SSLSocketFactory.getDefault() as SSLSocketFactory)
                        .createSocket(s, l.tlsSni, l.port, true) as javax.net.ssl.SSLSocket
                    ssl.soTimeout = timeoutMs
                    ssl.startHandshake()
                    ssl.close()
                }
            }
            (System.currentTimeMillis() - t0).toInt()
        } catch (_: Exception) { -1 }
    }

    /**
     * بهترین کانفیگ‌های کشور انتخاب‌شده (بهترین + پشتیبان‌ها) یا null با lastError.
     * [stage] برای نمایش پیشرفت در لاگ مسابقه.
     */
    fun pick(ctx: Context, cancelled: () -> Boolean, stage: (String) -> Unit): List<FreeConfigPlan.Link>? {
        lastError = null; lastTitle = null
        val saved = App.prefs(ctx).getString(FreeConfigPlan.KEY, "") ?: ""
        val files = FreeConfigPlan.filesFor(saved)
        stage("کانفیگ رایگان: دریافت فهرست ${FreeConfigPlan.title(saved)}")
        // خودکار = هر ۶۶ فهرست؛ دریافت با هم‌زمانی محدود (۱۲) و ترتیب ثابت فایل‌ها تا
        // نمونه‌برداری مساوی بین کشورها ممکن شود (ترتیب رسیدن شبکه نباید برنده را تعیین کند).
        val fetched = arrayOfNulls<Pair<String?, String?>>(files.size)
        val readyLists = java.util.concurrent.atomic.AtomicInteger(0)
        val doneLists = java.util.concurrent.atomic.AtomicInteger(0)
        val fetchExec = Executors.newFixedThreadPool(minOf(12, files.size)) { r -> Thread(r, "free-fetch").apply { isDaemon = true } }
        files.forEachIndexed { i, f -> fetchExec.execute {
            try {
                val r = fetch(ctx, f, 8000, cancelled); fetched[i] = r
                if (r.first != null) readyLists.incrementAndGet()
            } finally { doneLists.incrementAndGet() } } }
        // خودکار: با ۲۰ فهرست یا ۱۲ ثانیه اسکن شروع می‌شود (قبلاً منتظر کندترین فهرست می‌ماندیم و ۴۶ ثانیه طول می‌کشید)؛
        // کشور صریح صبر کامل دارد. بقیهٔ دریافت‌ها در پس‌زمینه کش را تازه می‌کنند.
        val explicit = FreeConfigPlan.country(saved).isNotEmpty()
        val fetchT0 = System.currentTimeMillis()
        while (!cancelled() && doneLists.get() < files.size &&
            !FreeConfigPlan.fetchDone(explicit, readyLists.get(), files.size, System.currentTimeMillis() - fetchT0) &&
            System.currentTimeMillis() - fetchT0 < 60_000) Thread.sleep(200)
        fetchExec.shutdownNow()
        if (cancelled()) return null
        val texts = fetched.mapNotNull { it?.first }
        val sources = fetched.mapNotNull { it?.second }.toCollection(LinkedHashSet())
        val perCountry = texts.map { FreeConfigPlan.parseAll(it) }
        val all = FreeConfigPlan.interleave(perCountry, Int.MAX_VALUE)
        if (all.isEmpty()) {
            lastError = Err.note(Err.FreeNoList, "فهرست کانفیگ رایگان گرفته نشد (GitHub و آینه‌های jsDelivr جواب ندادند و کشی نیست)")
            return null
        }
        val srcFa = sources.joinToString("، ") { when (it) { "net" -> "اینترنت"; "cache" -> "حافظه (تازه)"; else -> "حافظهٔ قدیمی (دریافت نشد)" } }
        stage("کانفیگ رایگان: ${all.size} کانفیگ از ${texts.size} فهرست ($srcFa) — اسکن")
        // مرحلهٔ ۱: دست‌دهی هم‌زمان روی سقف POOL_CAP — all از قبل نوبت‌گردان بین کشورهاست،
        // پس ۳۰۰ تای اول سهم مساوی همهٔ کشورهاست، نه فقط فهرست‌های بزرگ اول.
        val pool = FreeConfigPlan.interleave(perCountry)
        val hs = ConcurrentHashMap<FreeConfigPlan.Link, Int>()
        val doneHs = java.util.concurrent.atomic.AtomicInteger(0)
        val exec = Executors.newFixedThreadPool(FreeConfigPlan.STAGE1_PARALLEL) { r -> Thread(r, "free-hs").apply { isDaemon = true } }
        pool.forEach { l ->
            exec.execute {
                try { if (!cancelled()) { val ms = handshake(l, 4000); if (ms >= 0) hs[l] = ms } }
                finally { doneHs.incrementAndGet() }
            }
        }
        // خروج زودهنگام: ۶۴ دست‌دهی موفق یا ۸ ثانیه کافی است؛ منتظر کندترین سرورها نمی‌مانیم
        val hsT0 = System.currentTimeMillis()
        while (!cancelled() && !FreeConfigPlan.stage1Done(hs.size, doneHs.get(), pool.size, System.currentTimeMillis() - hsT0) &&
            System.currentTimeMillis() - hsT0 < 30_000) Thread.sleep(150)
        exec.shutdownNow()
        if (cancelled()) return null
        val order = hs.entries.sortedBy { it.value }.map { it.key }.take(2 * FreeConfigPlan.STAGE2_COUNT)
        if (order.isEmpty()) {
            lastError = Err.note(Err.FreeNoneReached, "هیچ سرور کانفیگ رایگانی از اینترنت شما دسترس‌پذیر نبود")
            return null
        }
        // مرحلهٔ ۲: trace واقعی از داخل ایکس‌ری اسکن + کشور خروجی؛ موج اول ۳۲ تا، اگر همه شکست خوردند موج دوم ۳۲ تای بعدی
        var ranked: List<FreeConfigPlan.Link> = emptyList()
        for ((wave, range) in FreeConfigPlan.stage2Waves(order.size).withIndex()) {
            if (cancelled()) return null
            val slice = order.slice(range)
            stage("کانفیگ رایگان: آزمون واقعی ${slice.size} کانفیگ" + if (wave > 0) " (موج دوم)" else "")
            ranked = scanTrace(ctx, slice, saved, cancelled)
            if (ranked.isNotEmpty()) break
        }
        if (ranked.isEmpty()) {
            if (!cancelled()) lastError = Err.note(Err.FreeNoneWorked, "کانفیگ رایگان: هیچ‌کدام خروجی ${FreeConfigPlan.title(saved)} ندادند")
            return null
        }
        lastTitle = "کانفیگ رایگان ${FreeConfigPlan.title(saved)} (${all.size} کانفیگ، $srcFa)"
        return ranked
    }

    /** ایکس‌ری اسکن با یک ورودی برای هر کانفیگ؛ trace هر کدام موازی و رتبه با تأخیر. */
    private fun scanTrace(ctx: Context, order: List<FreeConfigPlan.Link>, saved: String,
                          cancelled: () -> Boolean): List<FreeConfigPlan.Link> {
        val cfg = FreeConfigPlan.scanConfig(order, FreeConfigPlan.SCAN_BASE_PORT)
        val dir = File(ctx.filesDir, "xray").apply { mkdirs() }
        val cfgFile = File(dir, "xray-free-scan.json"); cfgFile.writeText(cfg)
        val logs = File(ctx.filesDir, "logs").apply { mkdirs() }
        val lib = File(ctx.applicationInfo.nativeLibraryDir, XrayPlan.LIB)
        if (!lib.exists()) { lastError = Err.note(Err.EngineMissing, "${XrayPlan.LIB} در APK نیست"); return emptyList() }
        val p = Proc(XrayPlan.argv(ctx.applicationInfo.nativeLibraryDir, cfgFile.path), dir,
            File(logs, "xray-free-scan.log"), false, "xray-free-scan")
        try {
            Thread.sleep(900)
            val results = ConcurrentHashMap<FreeConfigPlan.Link, Int>()
            val exec = Executors.newFixedThreadPool(16)
            val latch = java.util.concurrent.CountDownLatch(order.size)
            order.forEachIndexed { i, l ->
                exec.execute {
                    try {
                        if (!cancelled()) {
                            val t0 = System.currentTimeMillis()
                            val t = Trace.viaSocks(FreeConfigPlan.SCAN_BASE_PORT + i, 7000)
                            if (t != null && FreeConfigPlan.exitOk(saved, t.loc))
                                results[l] = (System.currentTimeMillis() - t0).toInt()
                        }
                    } finally { latch.countDown() }
                }
            }
            latch.await(25, TimeUnit.SECONDS); exec.shutdownNow()
            return results.entries.sortedBy { it.value }.map { it.key }.take(1 + FreeConfigPlan.BACKUPS)
        } finally {
            try { p.process.destroy() } catch (_: Exception) { }
        }
    }
}
