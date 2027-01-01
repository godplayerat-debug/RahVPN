package com.rahvpn.app

import android.content.Context
import android.util.Log
import java.io.File
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Proxy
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
 * ۳) درخواست واقعی trace از داخل ایکس‌ری اسکن و بررسی کشور خروجی؛
 * ۴) دانلود ۲۵۶KB (throughput) برای ۵ تای برتر و رتبهٔ نهایی با FreeConfigPlan.score (هم‌ویندوز).
 */
object FreeConfigNet {
    private val scanSlot = java.util.concurrent.atomic.AtomicInteger(0)
    @Volatile var lastError: String? = null; private set
    @Volatile var lastTitle: String? = null; private set

    private fun cacheDir(ctx: Context) = File(ctx.filesDir, "free").apply { mkdirs() }
    private fun usable(text: String?) = !text.isNullOrEmpty() && FreeConfigPlan.listSizeOk(text.toByteArray(Charsets.UTF_8).size) && FreeConfigPlan.parseAll(text).isNotEmpty()

    /** یک فایل Countries/: کش تازه همان لحظه؛ وگرنه مسابقهٔ آینه‌ها؛ هیچ‌کدام نرسید → کش هر سنی. */
    private fun fetch(ctx: Context, file: String, timeoutMs: Int, cancelled: () -> Boolean): Pair<String?, String?> =
        fetchUrls(ctx, file, FreeConfigPlan.urls(file), timeoutMs, cancelled)

    private fun fetchUrls(ctx: Context, file: String, urls: List<String>, timeoutMs: Int, cancelled: () -> Boolean): Pair<String?, String?> {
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
        val net = raceMirrors(urls, if (none) maxOf(timeoutMs, FreeConfigPlan.NO_CACHE_FETCH_MS) else timeoutMs, cancelled)
        if (usable(net)) {
            // کانفیگ رایگان و کانفیگ رایگان هوشمند در خودکار هم‌زمان یک کش را می‌نویسند؛ نوشتن اتمیک‌نما زیر قفل
            try { synchronized(this) { cf.writeText(net!!) } } catch (_: Exception) { }
            return net to "net"
        }
        return if (usable(cached)) cached to "stale-cache" else null to null
    }

    /** آینه‌ها مسابقه می‌دهند: هر کدام MIRROR_STAGGER_MS بعد از قبلی شروع می‌شود؛ اولین بدنهٔ دارای لینک برنده است. */
    private fun raceMirrors(urls: List<String>, timeoutMs: Int, cancelled: () -> Boolean): String? {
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
            else c.inputStream.use { input ->
                // fetch size cap: refuse while reading, never buffer an unbounded body
                val out = java.io.ByteArrayOutputStream(); val buf = ByteArray(65536)
                while (true) { val n = input.read(buf); if (n < 0) break; out.write(buf, 0, n)
                    if (out.size() > FreeConfigPlan.MAX_LIST_BYTES) return@use null }
                String(out.toByteArray(), Charsets.UTF_8)
            }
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
     * پروب AI از داخل یک SOCKS (اسکن یا موتور نهایی): صفحه‌های عمومی Muse/Claude/ChatGPT/Gemini
     * موازی خوانده و با SmartAiPlan.classify حکم داده می‌شود؛ بدنه هرگز لاگ نمی‌شود.
     */
    fun probeAi(socksPort: Int, cancelled: () -> Boolean): SmartAiPlan.Verdict {
        val byService = ConcurrentHashMap<String, SmartAiPlan.Verdict>()
        val exec = Executors.newFixedThreadPool(SmartAiPlan.PROBES.size) { r ->
            Thread(r, "smartai-probe").apply { isDaemon = true } }
        val latch = java.util.concurrent.CountDownLatch(SmartAiPlan.PROBES.size)
        for ((service, url) in SmartAiPlan.PROBES) exec.execute {
            try {
                if (!cancelled()) byService[service] = probeOne(socksPort, service, url)
            } finally { latch.countDown() }
        }
        latch.await(9, TimeUnit.SECONDS); exec.shutdownNow()
        return SmartAiPlan.aggregate(byService)
    }

    private fun probeOne(socksPort: Int, service: String, url: String): SmartAiPlan.Verdict = try {
        val proxy = Proxy(Proxy.Type.SOCKS, InetSocketAddress("127.0.0.1", socksPort))
        val c = URL(url).openConnection(proxy) as HttpURLConnection
        c.connectTimeout = 6000; c.readTimeout = 6000; c.useCaches = false
        c.instanceFollowRedirects = false
        c.setRequestProperty("User-Agent", "Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Mobile Safari/537.36")
        c.setRequestProperty("Accept-Language", "en-US,en;q=0.9")
        try {
            val status = c.responseCode
            val stream = if (status in 200..399) c.inputStream else c.errorStream
            val body = stream?.use { input ->
                val out = java.io.ByteArrayOutputStream(); val buf = ByteArray(8192)
                while (out.size() < 65536) {
                    val n = input.read(buf, 0, minOf(buf.size, 65536 - out.size()))
                    if (n <= 0) break; out.write(buf, 0, n)
                }
                String(out.toByteArray(), Charsets.UTF_8)
            } ?: ""
            SmartAiPlan.classify(service, status, body, c.getHeaderField("Location"))
        } finally { c.disconnect() }
    } catch (_: Exception) { SmartAiPlan.Verdict.Unknown }

    /**
     * بهترین کانفیگ‌های کشور انتخاب‌شده (بهترین + پشتیبان‌ها) یا null با lastError.
     * [stage] برای نمایش پیشرفت در لاگ مسابقه.
     * [smartAi] = «کانفیگ رایگان هوشمند»: منابع meta > google > secure > verified با نمونه‌برداری وزنی،
     * پاداش امتیاز منبع و پروب AI روی برترها (کشور/فهرست ذخیره‌شده نادیده گرفته می‌شود؛
     * پروتکل/قالب/آینهٔ هاب همچنان اعمال می‌شود).
     */
    fun pick(ctx: Context, cancelled: () -> Boolean, stage: (String) -> Unit,
             countryOverride: String? = null, smartAi: Boolean = false,
             priority: String = SmartAiPlan.PRIORITY_AI, budgetSec: Int = 0): List<FreeConfigPlan.Link>? {
        val deadline = System.currentTimeMillis() + (if (budgetSec > 0) budgetSec else Methods.scanSeconds(ctx).let { if (it == 0) 300 else it }) * 1000L
        val prio = SmartAiPlan.normalizePriority(priority)   // none = سهم/امتیاز برابر، بدون مزیت هوش مصنوعی
        lastError = null; lastTitle = null
        // «مرورگرها»: a locked country overrides the saved pick, never writes it.
        val prefs = App.prefs(ctx)
        fun pref(k: String) = try { prefs.getString(k, "") ?: "" } catch (_: Exception) { "" }
        val saved = countryOverride ?: pref(FreeConfigPlan.KEY)
        val hub = FreeConfigPlan.hubSettings(pref(FreeConfigPlan.KEY_LIST), pref(FreeConfigPlan.KEY_PROTOCOL),
            pref(FreeConfigPlan.KEY_FORMAT), pref(FreeConfigPlan.KEY_MIRROR), saved)
        if (!hub.supported) {
            // صادقانه: پارسر فعلی hysteria2/socks نمی‌خواند؛ فیلتر ساختگی یا جایگزینی خاموش نداریم
            lastError = Err.note(Err.FreeNoneWorked,
                "پروتکل ${hub.protocol} هنوز پشتیبانی نمی‌شود؛ از تنظیمات کانفیگ رایگان پروتکل دیگری انتخاب کنید")
            return null
        }
        val label = if (smartAi) "کانفیگ رایگان هوشمند" else "کانفیگ رایگان"
        stage("$label: دریافت فهرست " + if (smartAi) "meta > google > secure > verified" else FreeConfigPlan.hubTitle(hub))
        // منابع: کشوری خودکار = هر ۶۶ فهرست + سراسری‌ها؛ هاب = فایل فهرست (+ فایل پروتکل)؛
        // کانفیگ رایگان هوشمند = چهار فهرست AI به ترتیب اولویت. ترتیب ثابت منابع تا نمونه‌برداری
        // مساوی/وزنی ممکن شود (ترتیب رسیدن شبکه نباید برنده را تعیین کند).
        val countryAuto = !smartAi && hub.list == "country" && hub.country.isEmpty()
        val globals = if (countryAuto) FreeConfigPlan.GLOBAL_SOURCES else emptyList()
        val hubSources = if (smartAi) FreeConfigPlan.smartAiSources(hub.format, hub.mirror)
            else FreeConfigPlan.sourcesFor(hub)
        val fetched = arrayOfNulls<Pair<String?, String?>>(hubSources.size)
        val fetchedGlobal = arrayOfNulls<Pair<String?, String?>>(globals.size)
        val readyLists = java.util.concurrent.atomic.AtomicInteger(0)
        val doneLists = java.util.concurrent.atomic.AtomicInteger(0)
        val fetchExec = Executors.newFixedThreadPool(minOf(12, maxOf(1, hubSources.size))) { r -> Thread(r, "free-fetch").apply { isDaemon = true } }
        globals.forEachIndexed { i, (id, urls) -> fetchExec.execute {
            try { fetchedGlobal[i] = fetchUrls(ctx, id, urls, 8000, cancelled) } catch (_: Exception) { } } }
        hubSources.forEachIndexed { i, src -> fetchExec.execute {
            try {
                val r = fetchUrls(ctx, src.id, src.urls, 8000, cancelled); fetched[i] = r
                if (r.first != null) readyLists.incrementAndGet()
            } finally { doneLists.incrementAndGet() } } }
        // کشوری خودکار: با ۲۰ فهرست یا ۱۲ ثانیه اسکن شروع می‌شود؛ منبع(های) صریح هاب/کشور صبر کامل دارند.
        // کانفیگ رایگان هوشمند با رسیدن هر چهار فهرست یا ۱۲ ثانیه شروع می‌شود. بقیه در پس‌زمینه کش را تازه می‌کنند.
        val explicit = !smartAi && hubSources.size <= 2
        val fetchT0 = System.currentTimeMillis()
        while (!cancelled() && doneLists.get() < hubSources.size &&
            !FreeConfigPlan.fetchDone(explicit, readyLists.get(), hubSources.size, System.currentTimeMillis() - fetchT0) &&
            System.currentTimeMillis() < deadline) Thread.sleep(200)
        fetchExec.shutdownNow()
        if (cancelled()) return null
        val texts = fetched.mapNotNull { it?.first }
        val sources = fetched.mapNotNull { it?.second }.toCollection(LinkedHashSet())
        // فیلتر پروتکل روی لینک‌های خوانده‌شدهٔ هر منبع (کشوری/هاب/سراسری/AI)
        val perSource = hubSources.mapIndexed { i, _ ->
            FreeConfigPlan.filterProtocol(FreeConfigPlan.parseAll(fetched[i]?.first), hub.protocol) }
        val perGlobal = fetchedGlobal.mapNotNull { it?.first }
            .map { FreeConfigPlan.filterProtocol(FreeConfigPlan.parseAll(it), hub.protocol) }
        // منبع هر لینک برای پاداش کانفیگ رایگان هوشمند: بالاترین اولویت (meta اول) برنده است
        val sourceOf = HashMap<String, String>()
        if (smartAi) perSource.forEachIndexed { i, links ->
            for (l in links) sourceOf.putIfAbsent(l.key, SmartAiPlan.SOURCES[i]) }
        fun poolOf(cap: Int): List<FreeConfigPlan.Link> = when {
            smartAi -> FreeConfigPlan.weightedInterleave(
                perSource.map { FreeConfigPlan.groupedInterleave(it, Int.MAX_VALUE) },
                SmartAiPlan.SOURCES.map { SmartAiPlan.weightOf(it, prio) }, cap)
            hub.list == "country" -> {
                // فایل پروتکل (اگر هست) سمت «سراسری» وزن ۳:۱ می‌گیرد؛ کشورها نوبت‌گردان مساوی‌اند
                val proto = if (hub.protocol == "all") emptyList() else listOf(perSource.last())
                val countries = if (hub.protocol == "all") perSource else perSource.dropLast(1)
                FreeConfigPlan.mergeWeighted(countries, proto + perGlobal, cap)
            }
            else -> FreeConfigPlan.groupedInterleave(perSource.flatten(), cap)   // هاب: گروه پروتکل/کشورِ نام
        }
        val all = poolOf(Int.MAX_VALUE)
        if (all.isEmpty()) {
            lastError = Err.note(Err.FreeNoList, "فهرست $label گرفته نشد (GitHub و آینه‌های jsDelivr جواب ندادند و کشی نیست)" +
                if (hub.protocol == "all") "" else " یا کانفیگ ${hub.protocol} در فهرست نبود")
            return null
        }
        val srcFa = sources.joinToString("، ") { when (it) { "net" -> "اینترنت"; "cache" -> "حافظه (تازه)"; else -> "حافظهٔ قدیمی (دریافت نشد)" } }
        stage("$label: ${all.size} کانفیگ از ${texts.size + perGlobal.size} فهرست ($srcFa) — اسکن")
        // مرحلهٔ ۱: دست‌دهی هم‌زمان روی سقف POOL_CAP — pool از قبل نمونه‌برداری مساوی/وزنی شده است.
        val pool = poolOf(minOf(FreeConfigPlan.POOL_CAP, StabilityPlan.scalePool(FreeConfigPlan.POOL_CAP, App.stabilityScan(ctx))))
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
        // کانفیگ رایگان هوشمند: اولویت منبع در ورود به مرحلهٔ ۲ هم هست (meta با دست‌دهی کندتر هم جلو می‌افتد)
        val order = hs.entries.sortedBy {
            it.value - if (smartAi) (SmartAiPlan.bonusOf(sourceOf[it.key.key], prio) / 10).toInt() else 0
        }.map { it.key }
        if (order.isEmpty()) {
            lastError = Err.note(Err.FreeNoneReached, "هیچ سرور $label از اینترنت شما دسترس‌پذیر نبود")
            return null
        }
        // مرحلهٔ ۲: trace واقعی از داخل ایکس‌ری اسکن + کشور خروجی؛ موج اول ۳۲ تا، اگر همه شکست خوردند موج دوم ۳۲ تای بعدی
        var ranked: List<FreeConfigPlan.Link> = emptyList()
        val waveSize = FreeConfigPlan.STAGE2_COUNT * if (StabilityPlan.scan(App.stabilityScan(ctx)).requireRealData) 2 else 1
        for ((wave, range) in order.indices.chunked(waveSize).map { it.first()..it.last() }.withIndex()) {
            if (cancelled() || System.currentTimeMillis() >= deadline) break
            val slice = order.slice(range)
            stage("$label: آزمون واقعی ${slice.size} کانفیگ (موج ${wave + 1})")
            ranked = scanTrace(ctx, slice, hub, smartAi, sourceOf, cancelled, stage, prio, countryOverride)
            if (ranked.isNotEmpty()) break
        }
        if (ranked.isEmpty()) {
            if (!cancelled()) lastError = Err.note(Err.FreeNoneWorked,
                "$label: هیچ‌کدام خروجی " + (if (smartAi) "غیرایرانی" else FreeConfigPlan.hubTitle(hub)) + " ندادند")
            return null
        }
        lastTitle = if (smartAi) "کانفیگ رایگان هوشمند (${all.size} کانفیگ meta/google/secure/verified، $srcFa)"
            else "کانفیگ رایگان ${FreeConfigPlan.hubTitle(hub)} (${all.size} کانفیگ، $srcFa)"
        return ranked
    }

    /**
     * ایکس‌ری اسکن با یک ورودی برای هر کانفیگ؛ trace موازی، بعد دانلود ۲۵۶KB برای برترها و رتبه با throughput.
     * کانفیگ رایگان هوشمند پورت/فایل اسکن جدا دارد (در خودکار با کانفیگ رایگان هم‌زمان است) و روی برترها پروب AI می‌زند.
     */
    private fun scanTrace(ctx: Context, order: List<FreeConfigPlan.Link>, hub: FreeConfigPlan.HubSettings,
                          smartAi: Boolean, sourceOf: Map<String, String>,
                          cancelled: () -> Boolean, stage: (String) -> Unit,
                          priority: String = SmartAiPlan.PRIORITY_AI,
                          countryOverride: String? = null): List<FreeConfigPlan.Link> {
        val slot = (scanSlot.incrementAndGet() % 20 + 20) % 20
        val basePort = 46100 + slot * 64
        val scanName = (if (smartAi) "xray-smartai-scan-" else "xray-free-scan-") + slot
        val label = if (smartAi) "کانفیگ رایگان هوشمند" else "کانفیگ رایگان"
        val cfg = FreeConfigPlan.scanConfig(order, basePort)
        val dir = File(ctx.filesDir, "xray").apply { mkdirs() }
        val cfgFile = File(dir, "$scanName.json"); cfgFile.writeText(cfg)
        val logs = File(ctx.filesDir, "logs").apply { mkdirs() }
        val lib = File(ctx.applicationInfo.nativeLibraryDir, XrayPlan.LIB)
        if (!lib.exists()) { lastError = Err.note(Err.EngineMissing, "${XrayPlan.LIB} در APK نیست"); return emptyList() }
        val p = Proc(XrayPlan.argv(ctx.applicationInfo.nativeLibraryDir, cfgFile.path), dir,
            File(logs, "$scanName.log"), false, scanName)
        try {
            Thread.sleep(900)
            val results = ConcurrentHashMap<FreeConfigPlan.Link, Int>()
            val locs = ConcurrentHashMap<FreeConfigPlan.Link, String>()
            val exec = Executors.newFixedThreadPool(16)
            val latch = java.util.concurrent.CountDownLatch(order.size)
            order.forEachIndexed { i, l ->
                exec.execute {
                    try {
                        if (!cancelled()) {
                            val t0 = System.currentTimeMillis()
                            val t = Trace.viaSocks(basePort + i, 7000)
                            // مرورگر هوشمند: کشور قفل‌شدهٔ هویت باید ثابت شود؛ بدون آن هر خروجی خارجی قبول است
                            val exitOk = if (smartAi) FreeConfigPlan.exitOk(
                                countryOverride?.takeIf { it.length == 2 } ?: "", t?.loc)
                                else FreeConfigPlan.exitOkFor(hub, t?.loc)
                            if (t != null && exitOk) {
                                results[l] = (System.currentTimeMillis() - t0).toInt()
                                locs[l] = t.loc
                            }
                        }
                    } finally { latch.countDown() }
                }
            }
            latch.await(25, TimeUnit.SECONDS); exec.shutdownNow()
            if (results.isEmpty() || cancelled()) return emptyList()
            // مرحلهٔ ۳ throughput (هم‌ویندوز): ۵ تای برترِ trace هم‌زمان ۲۵۶KB از داخل همان SOCKS اسکن دانلود می‌کنند؛
            // رتبهٔ نهایی score است، نه فقط تأخیر trace (کانفیگ سریع‌جواب ولی کُند دیگر برنده نمی‌شود).
            val byDelay = results.entries.sortedBy { it.value }
            val iron = StabilityPlan.scan(App.stabilityScan(ctx)).requireRealData
            val top = if (iron) byDelay else byDelay.take(FreeConfigPlan.STAGE3_COUNT)
            stage("$label: سنجش سرعت دانلود ${top.size} کانفیگ برتر (۲۵۶ کیلوبایت)")
            val dl = ConcurrentHashMap<FreeConfigPlan.Link, Pair<Long, Int>>()
            val dlExec = Executors.newFixedThreadPool(top.size.coerceAtLeast(1)) { r -> Thread(r, "free-dl").apply { isDaemon = true } }
            val dlLatch = java.util.concurrent.CountDownLatch(top.size)
            for ((link, _) in top) {
                val i = order.indexOf(link)
                dlExec.execute {
                    try { if (!cancelled() && i >= 0) dl[link] = download(basePort + i, FreeConfigPlan.STAGE3_MS) }
                    finally { dlLatch.countDown() }
                }
            }
            dlLatch.await((FreeConfigPlan.STAGE3_MS + 2000).toLong(), TimeUnit.MILLISECONDS); dlExec.shutdownNow()
            stage("$label: مرحلهٔ ۳ (دانلود ۲۵۶ کیلوبایت): " + top.joinToString("، ") { (link, ms) ->
                val d = dl[link]
                "${link.proto} ${link.host} $ms ms" + if (d != null && d.first > 0)
                    " ${d.first / 1000} KB/${"%.1f".format(java.util.Locale.ROOT, d.second / 1000.0)}s" else " دانلود نشد"
            })
            if (iron && top.none { (dl[it.key]?.first ?: 0) > 0 }) { lastError = Err.note(Err.FreeNoneWorked, "$label: اسکن مطمئن — هیچ کانفیگی دادهٔ واقعی رد نکرد"); return emptyList() }
            val measured = if (iron) byDelay.filter { (dl[it.key]?.first ?: 0) > 0 } else byDelay
            if (!smartAi) return measured.sortedBy { (link, ms) ->
                val d = dl[link]; FreeConfigPlan.rankScore(ms, d?.first, d?.second ?: 0)
            }.map { it.key }.take(1 + FreeConfigPlan.BACKUPS)
            // کانفیگ رایگان هوشمند: پروب AI روی همان برترهای throughput از داخل SOCKS اسکن؛ رتبه با
            // SmartAiPlan.score (پاداش meta > google > secure > verified + حکم پروب) و
            // پشتیبان بیشتر برای چرخش هنگام کپچا/مسدودی در موتور نهایی.
            stage("کانفیگ رایگان هوشمند: پروب Muse/Claude/ChatGPT/Gemini روی ${top.size} خروجی برتر")
            val verdicts = ConcurrentHashMap<FreeConfigPlan.Link, SmartAiPlan.Verdict>()
            val aiExec = Executors.newFixedThreadPool(top.size.coerceAtLeast(1)) { r ->
                Thread(r, "smartai-scan").apply { isDaemon = true } }
            val aiLatch = java.util.concurrent.CountDownLatch(top.size)
            for ((link, _) in top) {
                val i = order.indexOf(link)
                aiExec.execute {
                    try { if (!cancelled() && i >= 0) verdicts[link] = probeAi(basePort + i, cancelled) }
                    finally { aiLatch.countDown() }
                }
            }
            aiLatch.await(12, TimeUnit.SECONDS); aiExec.shutdownNow()
            stage("کانفیگ رایگان هوشمند: حکم پروب: " + top.joinToString("، ") { (link, _) ->
                "${sourceOf[link.key] ?: "?"} ${link.host} ${SmartAiPlan.verdictFa(verdicts[link] ?: SmartAiPlan.Verdict.Unknown)}" })
            return measured.sortedBy { (link, ms) ->
                val d = dl[link]
                SmartAiPlan.score(FreeConfigPlan.score(ms, d?.first ?: 0, d?.second ?: 0),
                    sourceOf[link.key], verdicts[link] ?: SmartAiPlan.Verdict.Unknown, locs[link], priority)
            }.map { it.key }.take(1 + SmartAiPlan.BACKUPS)
        } finally {
            try { p.process.destroy() } catch (_: Exception) { }
        }
    }

    /**
     * دانلود تا BW_BYTES بایت از داخل SOCKS اسکن در حداکثر [timeoutMs] (همان RaceProbe.BandwidthAsync ویندوز):
     * مقصد اول speed.cloudflare.com؛ اگر داده‌ای نرسید مقصد بعدی تا وقتی مهلت هست. خروجی (بایت بدنه، میلی‌ثانیه).
     */
    private fun download(socksPort: Int, timeoutMs: Int): Pair<Long, Int> {
        val targets = listOf(
            "https://speed.cloudflare.com/__down?bytes=" + FreeConfigPlan.BW_BYTES,
            "https://proof.ovh.net/files/1Mb.dat",
            "https://speedtest.tele2.net/1MB.zip")
        val t0 = System.currentTimeMillis()
        var best = 0L; var bestMs = timeoutMs
        for (u in targets) {
            val left = timeoutMs - (System.currentTimeMillis() - t0).toInt()
            if (left < 300) break
            var got = 0L; val s0 = System.currentTimeMillis()
            try {
                val proxy = Proxy(Proxy.Type.SOCKS, InetSocketAddress("127.0.0.1", socksPort))
                val c = URL(u).openConnection(proxy) as HttpURLConnection
                c.connectTimeout = left; c.readTimeout = left; c.useCaches = false
                c.setRequestProperty("User-Agent", "RahVPN")
                c.setRequestProperty("Accept-Encoding", "identity")
                if (c.responseCode in 200..299) {
                    c.inputStream.use { input ->
                        val buf = ByteArray(16384)
                        while (got < FreeConfigPlan.BW_BYTES) {
                            val n = input.read(buf, 0, minOf(buf.size.toLong(), FreeConfigPlan.BW_BYTES - got).toInt())
                            if (n <= 0) break
                            got += n
                        }
                    }
                }
                c.disconnect()
            } catch (_: Exception) { /* مقصد بعدی */ }
            val ms = (System.currentTimeMillis() - s0).toInt().coerceAtLeast(1)
            if (got > 0 && (best == 0L || got * bestMs > best * ms)) { best = got; bestMs = ms }
            if (got >= FreeConfigPlan.BW_BYTES || got > 0) break   // داده رسید: همین مقصد معیار است
        }
        return minOf(best, FreeConfigPlan.BW_BYTES) to if (best > 0) bestMs else (System.currentTimeMillis() - t0).toInt()
    }
}
