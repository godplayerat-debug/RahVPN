package com.rahvpn.app

import java.io.ByteArrayOutputStream
import java.io.File
import java.net.InetSocketAddress
import java.net.Socket
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread

/**
 * 0.12.0 اندروید (پورت FreeConfigScan.cs ویندوز): دریافت + انتخاب مرحله‌ای «کانفیگ رایگان». هر اثر بیرونی از [Io] می‌گذرد (نسخهٔ واقعی
 * در [FreeIo]، جعلی در FreeConfigTest)، پس مراحل، بودجهٔ زمان، برگشت به حافظه و سابقه بدون شبکه آزمون می‌شوند.
 */
object FreeConfigScan {
    interface Io {
        /** GET url → متن، یا null در هر شکست / غیر ۲۰۰ / پایان مهلت. stop() = لغو. */
        fun get(url: String, timeoutMs: Int, stop: () -> Boolean): String?
        /** اتصال TCP (sni == null) یا TCP + دست‌دهی TLS با این SNI → ms، ‎-1 در شکست. */
        fun handshake(host: String, port: Int, sni: String?, timeoutMs: Int, stop: () -> Boolean): Int
        /** اجرای xray با یک فایل پیکربندی (نام لاگ) → چیزی که با close آن را می‌بندد. */
        fun startXray(cfg: File, log: String): AutoCloseable
        /** درخواست واقعی HTTP (trace کلادفلر) از داخل یک پورت SOCKS → (ms، loc) یا (‎-1، null). */
        fun probe(port: Int, timeoutMs: Int, stop: () -> Boolean): Pair<Int, String?>
        /** دانلود ۲۵۶ KB از داخل یک پورت SOCKS در ms → (بایت، ms). */
        fun download(port: Int, ms: Int, stop: () -> Boolean): Pair<Long, Int>
        fun now(): Long = System.currentTimeMillis() / 1000
        /** پوشهٔ حافظهٔ فهرست‌ها، history.txt و پیکربندی اسکن (files/id/free). */
        val dir: File
    }

    class Outcome {
        val lines = ArrayList<String>()
        var ranked: List<FreeConfig.Link> = emptyList()
        /** شکست: «کد|توضیح» (E130–E133). */
        var why: String? = null
        var parsed = 0; var reached = 0; var tested = 0; var verified = 0; var wrongExit = 0; var measured = 0
        var fromCache = false; var exitLoc: String? = null
        /** 0.12.2 (فقط Own / کانفیگ‌های BPB): نتیجهٔ هر کانفیگ آزموده (ok + ms + کشور خروج، یا شکست + دلیل) برای bpb.results. */
        val tried = ArrayList<Tried>()
    }
    class Tried(val link: FreeConfig.Link, val ok: Boolean, val ms: Int, val detail: String)
    private fun why(code: String, detail: String) = "$code|$detail"

    fun cacheFile(dir: File, file: String) = File(dir, "list-$file.txt")
    fun historyFile(dir: File) = File(dir, "history.txt")
    private fun usable(t: String?) = t != null && FreeConfig.parseAll(t).isNotEmpty()
    private fun save(f: File, t: String) { try { f.parentFile?.mkdirs(); f.writeText(t) } catch (_: Exception) { } }

    /**
     * یک فایل Countries/: حافظهٔ تازه (< CACHE_FRESH) همان لحظه (و پشت صحنه تازه می‌شود)؛ وگرنه raw GitHub و آینه‌ها (مسابقه‌ای)، اولین
     * متن با لینک برنده و ذخیره؛ چیزی نرسید → حافظهٔ هر سنی. 0.12.0-free-route: بدون هیچ حافظه دست‌کم NO_CACHE_FETCH_MS و بعد پشت صحنه.
     * خروجی (متن، منبع: net | cache | stale-cache | null).
     */
    fun fetch(io: Io, file: String, timeoutMs: Int, stop: () -> Boolean): Pair<String?, String?> {
        val cf = cacheFile(io.dir, file)
        var cached: String? = null; var age = Long.MAX_VALUE
        try { if (cf.exists()) { cached = cf.readText(); age = io.now() - cf.lastModified() / 1000 } } catch (_: Exception) { }
        if (usable(cached) && age >= 0 && age < FreeConfig.CACHE_FRESH_SEC) {
            thread(isDaemon = true, name = "free-refresh") { try { val t = race(io, file, 15000) { false }; if (usable(t)) save(cf, t!!) } catch (_: Exception) { } }
            return cached to "cache"
        }
        val none = !usable(cached)
        val got = race(io, file, if (none) maxOf(timeoutMs, FreeConfig.NO_CACHE_FETCH_MS) else timeoutMs, stop)
        if (usable(got)) { save(cf, got!!); return got to "net" }
        if (none) thread(isDaemon = true, name = "free-refill") { try { val t = race(io, file, FreeConfig.NO_CACHE_BACKGROUND_MS) { false }; if (usable(t)) save(cf, t!!) } catch (_: Exception) { } }
        return if (usable(cached)) cached to "stale-cache" else null to null
    }

    /** آینه‌ها مسابقه می‌دهند: هر کدام MIRROR_STAGGER_MS بعد از قبلی (یا همان لحظه که قبلی شکست خورد)؛ اولین متن با لینک برنده است. */
    fun race(io: Io, file: String, timeoutMs: Int, stop: () -> Boolean): String? {
        val urls = FreeConfig.urls(file)
        val t0 = System.currentTimeMillis(); val end = t0 + maxOf(500, timeoutMs)
        val stagger = minOf(FreeConfig.MIRROR_STAGGER_MS, maxOf(200, timeoutMs / 3))
        val done = AtomicBoolean(false); val result = arrayOfNulls<String>(1)
        val finished = Array(urls.size) { CountDownLatch(1) }
        val all = CountDownLatch(urls.size); val won = CountDownLatch(1)
        val halt = { done.get() || stop() || System.currentTimeMillis() >= end }
        for (i in urls.indices) thread(isDaemon = true, name = "free-get") {
            try {
                if (i > 0) finished[i - 1].await(stagger.toLong(), TimeUnit.MILLISECONDS)
                if (!halt()) {
                    val body = io.get(urls[i], maxOf(300, (end - System.currentTimeMillis()).toInt()), halt)
                    if (body != null && FreeConfig.parseAll(body).isNotEmpty() && done.compareAndSet(false, true)) { result[0] = body; won.countDown() }
                }
            } catch (_: Exception) { } finally { finished[i].countDown(); all.countDown(); if (all.count == 0L) won.countDown() }
        }
        while (!stop() && System.currentTimeMillis() < end) { if (won.await(100, TimeUnit.MILLISECONDS)) break }
        done.set(true)
        return result[0]
    }

    /** کل انتخاب: فهرست‌ها → مرحلهٔ ۱ → ۲ → ۳ → کانفیگ‌های رتبه‌بندی‌شده (بهترین اول) برای FreeConfig.engineConfig. */
    /**
     * 0.12.2 (کانفیگ‌های BPB): کانفیگ‌های خود کاربر به‌جای فهرست‌های عمومی — بدون دریافت، همان انتخاب مرحله‌ای، کدهای خطای خودش
     * (E144 / E145)، هر خروجی غیرایرانی. null = «کانفیگ رایگان» مثل 0.12.0.
     */
    class Own(val links: List<FreeConfig.Link>, val title: String, val noList: String, val noneReached: String, val noneWorked: String, val tries: Int = 3)

    fun pick(io: Io, country: String?, b: FreeConfig.Budget, own: Own? = null, stop: () -> Boolean): Outcome {
        val o = Outcome(); val t0 = System.currentTimeMillis(); fun el() = (System.currentTimeMillis() - t0).toInt()
        val now = io.now()
        io.dir.mkdirs()
        val hist = try { if (historyFile(io.dir).exists()) FreeConfig.loadHistory(historyFile(io.dir).readLines()) else HashMap() } catch (_: Exception) { HashMap() }
        val cc = if (own != null) "" else FreeConfig.country(country)
        // ── فهرست‌ها ──
        val files = if (own != null) emptyList() else FreeConfig.filesFor(cc)
        val fetched = arrayOfNulls<Pair<String?, String?>>(files.size)
        files.indices.map { i -> thread(isDaemon = true, name = "free-fetch") { fetched[i] = try { fetch(io, files[i], b.fetchMs, stop) } catch (_: Exception) { null to null } } }.forEach { it.join() }
        val links = ArrayList<FreeConfig.Link>(); val keys = HashSet<String>()
        for (f in fetched) for (l in FreeConfig.parseAll(f?.first)) if (keys.add(l.key)) links.add(l)
        if (own != null) for (l in own.links) if (keys.add(l.key)) links.add(l)
        o.fromCache = fetched.any { it?.second == "stale-cache" }
        o.parsed = links.size
        val src = fetched.mapNotNull { it?.second }.distinct().joinToString("، ") { if (it == "net") "اینترنت" else if (it == "cache") "حافظه (تازه)" else "حافظهٔ قدیمی (دریافت نشد)" }
        if (own != null) o.lines.add("${own.title}: ${links.size} کانفیگ ذخیره‌شده")
        else o.lines.add("کانفیگ رایگان (${FreeConfig.title(cc)}): ${links.size} کانفیگ از ${files.size} فهرست (${if (src == "") "هیچ" else src}) در ${"%.1f".format(java.util.Locale.US, el() / 1000.0)} ثانیه")
        if (links.isEmpty() && own != null) { o.why = why(own.noList, "هنوز کانفیگی اضافه نشده؛ در «پنل‌ها» یا ردیف «افزودن کانفیگ BPB» اضافه کنید"); return o }
        if (links.isEmpty()) { o.why = why(FreeConfig.FREE_NO_LIST, "فهرست کانفیگ‌ها دریافت نشد و حافظه‌ای هم نبود"); return o }
        val pool = links.withIndex().sortedWith(compareByDescending<IndexedValue<FreeConfig.Link>> { FreeConfig.bonus(hist, it.value.key, now) }.thenBy { it.index })
            .take(FreeConfig.POOL_CAP).map { it.value }
        val (s1, s2, _) = b.split(b.totalMs - el())

        // ── مرحلهٔ ۱: دست‌دهی TCP / TLS، هم‌زمان ──
        val hs = ConcurrentHashMap<FreeConfig.Link, Int>()
        run {
            val end = System.currentTimeMillis() + s1; val cut = AtomicBoolean(false); val reached = AtomicInteger()
            val halt = { cut.get() || stop() || System.currentTimeMillis() >= end }
            val ex = Executors.newFixedThreadPool(FreeConfig.STAGE1_PARALLEL) { r -> Thread(r, "free-hs").apply { isDaemon = true } }
            val left = CountDownLatch(pool.size)
            for (l in pool) ex.execute {
                try {
                    if (!halt()) {
                        val ms = io.handshake(l.host, l.port, l.tlsSni, minOf(3000, s1), halt)
                        hs[l] = ms
                        // «اسکن سریع»: به اندازهٔ مرحلهٔ ۲ جواب رسید → مرحلهٔ ۱ همین حالا تمام
                        if (ms >= 0 && reached.incrementAndGet() >= b.stage2Count && !b.full) cut.set(true)
                    }
                } catch (_: Exception) { } finally { left.countDown() }
            }
            while (!halt() && !left.await(50, TimeUnit.MILLISECONDS)) { }
            cut.set(true); ex.shutdownNow()
            left.await(maxOf(0, end - System.currentTimeMillis()).coerceAtMost(300), TimeUnit.MILLISECONDS)
        }
        if (stop()) return o
        val hsSnap = HashMap(hs)
        o.reached = hsSnap.values.count { it >= 0 }
        if (own != null) for ((l, ms) in hsSnap) if (ms < 0) o.tried.add(Tried(l, false, -1, "دست‌دهی TCP/TLS جواب نداد"))
        o.lines.add("مرحلهٔ ۱ (دست‌دهی TCP/TLS): ${o.reached} از ${hsSnap.size} جواب دادند (${pool.size} در صف، ${"%.1f".format(java.util.Locale.US, s1 / 1000.0)} ثانیه)")
        val order = FreeConfig.stage2Order(hsSnap.keys, { hsSnap[it] ?: -1 }, { FreeConfig.bonus(hist, it.key, now) }, b.stage2Count)
        if (order.isEmpty()) { o.why = if (own != null) why(own.noneReached, "هیچ کدام از ${links.size} کانفیگ از اینترنت شما جواب نداد") else why(FreeConfig.FREE_NONE_REACHED, "هیچ سرور کانفیگ رایگانی از اینترنت شما جواب نداد"); saveHist(io, hist, now); return o }

        // ── مرحلهٔ ۲: درخواست واقعی HTTP از داخل xray، بررسی کشور خروج ──
        val cfg = File(io.dir, "xray-scan.json")
        cfg.writeText(FreeConfig.scanConfig(order, FreeConfig.SCAN_BASE_PORT))
        val res2 = Array<Pair<Int, String?>>(order.size) { -1 to null }
        var scan: AutoCloseable? = null
        try {
            scan = io.startXray(cfg, "xray-free-scan")
            val s2End = System.currentTimeMillis() + s2
            val verified = AtomicInteger(); val cut = AtomicBoolean(false)
            val halt = { cut.get() || stop() || System.currentTimeMillis() >= s2End }
            val left = CountDownLatch(order.size)
            for (i in order.indices) thread(isDaemon = true, name = "free-probe") {
                try {
                    var tr = 0
                    while (tr < (own?.tries ?: 3) && !halt()) {
                        val ts = System.currentTimeMillis()
                        val r = io.probe(FreeConfig.SCAN_BASE_PORT + i, maxOf(500, (s2End - System.currentTimeMillis()).toInt()), halt)
                        if (r.first >= 0) { res2[i] = r; break }
                        // رد سریع معمولاً یعنی xray هنوز بالا نیامده: کمی بعد دوباره؛ شکست کند یعنی خود کانفیگ
                        if (System.currentTimeMillis() - ts > 1500) break
                        val w = System.currentTimeMillis() + 400; while (!halt() && System.currentTimeMillis() < w) Thread.sleep(20)
                        tr++
                    }
                    if (res2[i].first >= 0 && FreeConfig.exitOk(cc, res2[i].second) && verified.incrementAndGet() >= 1 + FreeConfig.BACKUPS && !b.full) cut.set(true)
                } catch (_: Exception) { } finally { left.countDown() }
            }
            while (!halt() && !left.await(50, TimeUnit.MILLISECONDS)) { }
            cut.set(true)
            if (stop()) return o
            val ok = ArrayList<Int>()
            val snap = res2.copyOf()
            for (i in order.indices) {
                val r = snap[i]
                val good = r.first >= 0 && FreeConfig.exitOk(cc, r.second)
                if (r.first >= 0) o.tested++
                if (r.first >= 0 && !good) o.wrongExit++
                // فقط جواب واقعی سابقه را عوض می‌کند (کانفیگی که در وقت باقی‌مانده نرسید «شکست» نیست)
                if (r.first >= 0 || (hsSnap[order[i]] ?: -1) >= 0 && b.full) FreeConfig.record(hist, order[i].key, good, now)
                if (good) ok.add(i)
            }
            if (own != null) for (i in order.indices) {
                val r = snap[i]
                if (r.first >= 0) o.tried.add(Tried(order[i], FreeConfig.exitOk(cc, r.second), r.first, if (FreeConfig.exitOk(cc, r.second)) (r.second ?: "") else "خروجی ${r.second ?: "?"}"))
                else if (ok.size < 1 + FreeConfig.BACKUPS || b.full) o.tried.add(Tried(order[i], false, -1, "از داخل Xray جواب نداد"))
            }
            o.verified = ok.size
            o.lines.add("مرحلهٔ ۲ (درخواست واقعی از داخل Xray + کشور خروج): ${ok.size} از ${order.size} قبول" + (if (o.wrongExit > 0) "، ${o.wrongExit} با خروجی کشور دیگر رد شد" else "") +
                " (${"%.1f".format(java.util.Locale.US, s2 / 1000.0)} ثانیه)")
            if (ok.isEmpty()) {
                o.why = if (o.wrongExit > 0 && cc != "") why(FreeConfig.FREE_WRONG_EXIT, "کانفیگ‌هایی که کار کردند خروجی ${FreeConfig.title(cc)} نداشتند؛ «خودکار» یا کشور دیگری را امتحان کنید")
                    else if (own != null) why(own.noneWorked, "هیچ کانفیگی از داخل Xray درخواست واقعی را جواب نداد")
                    else why(FreeConfig.FREE_NONE_WORKED, "هیچ کانفیگ رایگانی از داخل Xray درخواست واقعی را جواب نداد")
                return o
            }
            // ── مرحلهٔ ۳: دانلود ۲۵۶ KB روی چند تای اول ──
            val top = ok.sortedBy { snap[it].first - FreeConfig.bonus(hist, order[it].key, now) }.take(b.stage3Count)
            val s3ms = maxOf(1000, b.totalMs - el())
            val dl = ConcurrentHashMap<Int, Pair<Long, Int>>()
            val s3End = System.currentTimeMillis() + s3ms
            val halt3 = { stop() || System.currentTimeMillis() >= s3End }
            top.map { i -> thread(isDaemon = true, name = "free-dl") { try { dl[i] = io.download(FreeConfig.SCAN_BASE_PORT + i, s3ms, halt3) } catch (_: Exception) { } } }
                .forEach { it.join(maxOf(1, s3End - System.currentTimeMillis()) + 200) }
            if (stop()) return o
            val dls = HashMap(dl)
            o.measured = dls.values.count { it.first > 0 }
            fun sc(i: Int): Double = dls[i]?.let { d -> FreeConfig.score(snap[i].first, d.first, d.second, FreeConfig.bonus(hist, order[i].key, now)) }
                ?: (1e6 + snap[i].first - FreeConfig.bonus(hist, order[i].key, now))
            val ranked = ok.sortedBy { sc(it) }
            o.ranked = ranked.map { order[it] }
            o.exitLoc = snap[ranked[0]].second
            o.lines.add("مرحلهٔ ۳ (دانلود ${RaceJudge.BW_BYTES / 1000} کیلوبایت): " + top.joinToString("، ") { i -> "${order[i].proto} ${order[i].host} ${snap[i].second} ${snap[i].first} ms" +
                (dls[i]?.takeIf { it.first > 0 }?.let { d -> " ${d.first / 1000} KB/${"%.1f".format(java.util.Locale.US, d.second / 1000.0)}s" } ?: " دانلود نشد") })
            o.lines.add("بهترین: ${o.ranked[0].proto} ${o.ranked[0].host}:${o.ranked[0].port} (خروجی ${o.exitLoc}) + ${minOf(FreeConfig.BACKUPS, o.ranked.size - 1)} پشتیبان گرم؛ انتخاب در ${"%.1f".format(java.util.Locale.US, el() / 1000.0)} ثانیه")
            return o
        } finally {
            try { scan?.close() } catch (_: Exception) { }
            saveHist(io, hist, now)
        }
    }

    private fun saveHist(io: Io, hist: Map<String, FreeConfig.Hist>, now: Long) { try { historyFile(io.dir).writeText(FreeConfig.saveHistory(hist, now).joinToString("\n")) } catch (_: Exception) { } }
}

/** 0.12.0 اندروید: دست‌دهی مرحلهٔ ۱ و درخواست واقعی مرحلهٔ ۲ (FreeProbe ویندوز). */
object FreeProbe {
    /** اتصال TCP، یا TCP + دست‌دهی TLS با SNI کانفیگ (گواهی بررسی نمی‌شود؛ هشدار TLS = جواب داد). */
    fun handshake(host: String, port: Int, sni: String?, timeoutMs: Int): Int {
        val t0 = System.currentTimeMillis()
        return try {
            Socket().use { s ->
                s.connect(InetSocketAddress(host, port), maxOf(300, timeoutMs)); s.soTimeout = maxOf(300, timeoutMs)
                if (sni == null) return (System.currentTimeMillis() - t0).toInt()
                val ctx = javax.net.ssl.SSLContext.getInstance("TLS")
                ctx.init(null, arrayOf<javax.net.ssl.TrustManager>(object : javax.net.ssl.X509TrustManager {
                    override fun checkClientTrusted(c: Array<java.security.cert.X509Certificate>?, a: String?) {}
                    override fun checkServerTrusted(c: Array<java.security.cert.X509Certificate>?, a: String?) {}
                    override fun getAcceptedIssuers(): Array<java.security.cert.X509Certificate> = arrayOf() }), null)
                val ssl = ctx.socketFactory.createSocket(s, sni, port, false) as javax.net.ssl.SSLSocket
                try {
                    val p = ssl.sslParameters; p.serverNames = listOf(javax.net.ssl.SNIHostName(sni)); ssl.sslParameters = p
                } catch (_: Exception) { }
                try { ssl.startHandshake() } catch (e: javax.net.ssl.SSLException) { if (System.currentTimeMillis() - t0 >= timeoutMs) return -1 }
                (System.currentTimeMillis() - t0).toInt()
            }
        } catch (_: Exception) { -1 }
    }

    /**
     * 0.12.2 (FreeProbe.Gen204Async ویندوز): بررسی غیرکلادفلری از داخل SOCKS — GET http://www.gstatic.com/generate_204 → ms وقتی جواب «204»،
     * وگرنه ‎-1. از داخل Worker پنل BPB مقصد کلادفلری (trace) فقط از راه Proxy IP پنل می‌رسد؛ این یکی نشان می‌دهد خود کانفیگ کار می‌کند.
     */
    const val GEN204_HOST = "www.gstatic.com"; const val GEN204_PATH = "/generate_204"
    fun gen204(port: Int, timeoutMs: Int): Int {
        val t0 = System.currentTimeMillis()
        return try {
            Socket().use { s ->
                s.soTimeout = maxOf(300, timeoutMs)
                s.connect(InetSocketAddress("127.0.0.1", port), maxOf(300, timeoutMs))
                val o = s.getOutputStream(); val i = java.io.DataInputStream(s.getInputStream()); val b = ByteArray(1024)
                o.write(byteArrayOf(5, 1, 0)); i.readFully(b, 0, 2); if (b[1].toInt() != 0) return -1
                val host = GEN204_HOST.toByteArray()
                o.write(byteArrayOf(5, 1, 0, 3, host.size.toByte()) + host + byteArrayOf(0, 80))
                i.readFully(b, 0, 4); if (b[1].toInt() != 0) return -1
                val rest = when (b[3].toInt()) { 1 -> 6; 4 -> 18; 3 -> { i.readFully(b, 0, 1); (b[0].toInt() and 0xff) + 2 }; else -> return -1 }
                i.readFully(b, 0, rest)
                o.write("GET $GEN204_PATH HTTP/1.1\r\nHost: $GEN204_HOST\r\nUser-Agent: RahVPN\r\nConnection: close\r\n\r\n".toByteArray())
                val sb = StringBuilder()
                while (sb.length < 4096 && System.currentTimeMillis() - t0 < timeoutMs) {
                    val n = i.read(b); if (n <= 0) break; sb.append(String(b, 0, n, Charsets.US_ASCII))
                    val e = sb.indexOf("\r\n"); if (e > 0) return if (sb.substring(0, e).split(' ').getOrNull(1) == "204") (System.currentTimeMillis() - t0).toInt() else -1
                }
                -1
            }
        } catch (_: Exception) { -1 }
    }

    private val pool = Executors.newCachedThreadPool { r -> Thread(r, "bpb-check").apply { isDaemon = true } }
    /**
     * 0.12.2 (FreeProbe.BpbAsync ویندوز): بررسی یک کانفیگ BPB (مرحلهٔ ۲ و موتور): trace کلادفلر (کشور خروج) و 204 غیرکلادفلری هم‌زمان. trace اگر
     * جواب دهد برنده است؛ 204 تنها بعد از حداکثر [graceMs] انتظار برای trace قبول است با خروجی [workerLoc] (خروجی کلادفلری خود Worker).
     */
    fun bpb(trace: (Int, Int) -> Pair<Int, String?>, g204: (Int, Int) -> Int, port: Int, timeoutMs: Int, workerLoc: String, graceMs: Int = 2500): Pair<Int, String?> {
        val t0 = System.currentTimeMillis()
        val t = java.util.concurrent.CompletableFuture.supplyAsync({ try { trace(port, timeoutMs) } catch (_: Exception) { -1 to null } }, pool)
        val g = java.util.concurrent.CompletableFuture.supplyAsync({ try { g204(port, timeoutMs) } catch (_: Exception) { -1 } }, pool)
        val cap = timeoutMs.toLong() + 1500
        return try {
            java.util.concurrent.CompletableFuture.anyOf(t, g).get(cap, TimeUnit.MILLISECONDS)
            if (t.isDone && t.get().first >= 0) return t.get()
            val ms = g.get(maxOf(1L, cap - (System.currentTimeMillis() - t0)), TimeUnit.MILLISECONDS)
            if (ms < 0) return t.get(maxOf(1L, cap - (System.currentTimeMillis() - t0)), TimeUnit.MILLISECONDS)
            val left = maxOf(0, minOf(graceMs, timeoutMs - (System.currentTimeMillis() - t0).toInt()))
            val tr = try { t.get(left.toLong(), TimeUnit.MILLISECONDS) } catch (_: java.util.concurrent.TimeoutException) { null }
            if (tr != null && tr.first >= 0) tr else ms to workerLoc
        } catch (_: Exception) { -1 to null }
    }

    /** کشور یک trace وقتی سطر «loc=XX» آن تمام شده، وگرنه null. */
    fun locOf(body: String): String? {
        val i = body.indexOf("\nloc="); if (i < 0) return null
        val e = body.indexOf('\n', i + 5); if (e < 0) return null
        return body.substring(i + 5, e).trim().ifEmpty { null }
    }

    /** درخواست واقعی (trace کلادفلر) از داخل پورت SOCKS → (ms تا سطر loc، loc)؛ با تمام شدن سطر loc خواندن تمام می‌شود. */
    fun trace(port: Int, timeoutMs: Int): Pair<Int, String?> {
        val t0 = System.currentTimeMillis()
        return try {
            Socket().use { s ->
                s.soTimeout = maxOf(300, timeoutMs)
                s.connect(InetSocketAddress("127.0.0.1", port), maxOf(300, timeoutMs))
                val o = s.getOutputStream(); val i = java.io.DataInputStream(s.getInputStream()); val b = ByteArray(4096)
                o.write(byteArrayOf(5, 1, 0)); i.readFully(b, 0, 2); if (b[1].toInt() != 0) return -1 to null
                val host = FreeConfig.PROBE_HOST.toByteArray()
                o.write(byteArrayOf(5, 1, 0, 3, host.size.toByte()) + host + byteArrayOf(0, 80))
                i.readFully(b, 0, 4); if (b[1].toInt() != 0) return -1 to null
                val rest = when (b[3].toInt()) { 1 -> 6; 4 -> 18; 3 -> { i.readFully(b, 0, 1); (b[0].toInt() and 0xff) + 2 }; else -> return -1 to null }
                i.readFully(b, 0, rest)
                o.write("GET ${FreeConfig.PROBE_PATH} HTTP/1.1\r\nHost: ${FreeConfig.PROBE_HOST}\r\nUser-Agent: RahVPN\r\nConnection: close\r\n\r\n".toByteArray())
                val sb = ByteArrayOutputStream()
                while (sb.size() < 8192 && System.currentTimeMillis() - t0 < timeoutMs) {
                    val n = i.read(b); if (n <= 0) break; sb.write(b, 0, n)
                    locOf(sb.toString("US-ASCII"))?.let { return (System.currentTimeMillis() - t0).toInt() to it }
                }
                -1 to null
            }
        } catch (_: Exception) { -1 to null }
    }
}
