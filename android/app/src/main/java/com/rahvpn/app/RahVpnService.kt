package com.rahvpn.app

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.VpnService
import android.os.Build
import android.os.ParcelFileDescriptor
import hev.htproxy.TProxyService
import java.io.File
import kotlin.concurrent.thread

/**
 * سرویس VPN: مسابقهٔ روش‌های Aether، سپس TUN سراسری (IPv4 + IPv6) → hev-socks5-tunnel → SOCKS برنده.
 * خود برنامه (و پروسه‌های aether) با addDisallowedApplication از تونل مستثنا هستند.
 */
class RahVpnService : VpnService() {
    /** 0.11.11: نسل، TUN، hev و موتور در کل پروسه یکی‌اند (TunGate، نه هر نمونهٔ سرویس) — قطع/اتصال سریع دو نمونه می‌ساخت. */
    private val gen: Int get() = gate.gen
    private val hevRunning: Boolean get() = gate.pumpUp

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        starting = false
        when (intent?.action) {
            ACTION_STOP -> {
                val st0 = android.os.SystemClock.elapsedRealtime()
                userWanted = false
                if (State.status == State.S.Connecting || State.status == State.S.NoNetwork) { State.log(Err.note(Err.Cancelled, "توسط کاربر (دکمهٔ لغو)")); teardown("لغو شد") }
                else teardown("قطع شد")
                android.util.Log.i("RahVPN", "RAH_STOP_DONE ms=${android.os.SystemClock.elapsedRealtime() - st0} tuns=${gate.openTuns}")
                // 0.11.11: stopSelfResult(startId), نه stopSelf(): اگر «اتصال» تازه پشت همین «قطع» رسیده، سرویس (و کار آن) نابود نمی‌شود
                stopForegroundCompat(); stopSelfResult(startId); return START_NOT_STICKY
            }
            ACTION_REPAIR -> {
                // 0.11.6a: «ترمیم اینترنت سیستم» — مثل ویندوز داخل همان جریان تکی (هر اتصال/مسابقهٔ در جریان لغو می‌شود)
                foreground("ترمیم اینترنت…")
                userWanted = false
                teardown(if (State.status == State.S.Off) null else "قطع شد (ترمیم)")
                val my = gen
                thread(name = "repair") {
                    try { gate.exclusive(my) { repair(my) } } finally { if (my == gen) { stopForegroundCompat(); stopSelf() } }
                }
            }
            ACTION_CONNECT, ACTION_RECONNECT -> {
                foreground("در حال اتصال…")
                val mode = Mode.values().getOrElse(intent.getIntExtra(EXTRA_MODE, App.prefs(this).getInt("mode", 0))) { Mode.Auto }
                // 0.11.6a: فقط اتصال دوبارهٔ خودکار نگهبان سابقهٔ «۳ بار در ۵ دقیقه» را نگه می‌دارد؛ هر اتصال کاربر از صفر
                val auto = intent.getBooleanExtra(EXTRA_AUTO, false)
                if (!auto) reconnects.clear()
                if (!auto) recoveries.clear()   // 0.11.11: سقف ترمیم EngineDown هم
                userWanted = false; teardown(null); userWanted = true
                // 0.11.11: یک نسل مشترک؛ کار اتصال تا پایان کامل کار نسل قبلی (مسابقه/نگهبان/بستن تونل) صبر می‌کند (TunGate.exclusive)
                val my = gate.begin().let { (g, old) -> if (old != null) disposeEngine(old); g }
                State.set(State.S.Connecting, "در حال اتصال…")
                thread(name = "connect") {
                    gate.exclusive(my, onTimeout = { State.log("کار اتصال قبلی بیش از ۶۰ ثانیه تمام نشد"); android.util.Log.i("RahVPN", "RAH_SERIAL_TIMEOUT") }) { connect(mode, my, auto) }
                }
            }
        }
        return START_NOT_STICKY
    }

    private fun connect(mode: Mode, my: Int, auto: Boolean = false, attempt: Int = 0) {
        // 0.11.6a fix: بستن موتورهای اتصال قبلی (صف Disposer) پیش از هر مسابقه تمام شده باشد — نه روی رشتهٔ اصلی (قطع سریع)
        if (!disposer.drain(15_000)) State.log("بستن موتورهای قبلی بیش از ۱۵ ثانیه طول کشید؛ مسابقه به هر حال شروع می‌شود")
        if (my != gen) return
        // سقف همین تلاش (E502) — جدا از لغو کاربر؛ 0.11.6a: مهلت اتصال + ۹۰ ثانیه، حداقل ۴ دقیقه (ConnectWait، مثل ویندوز)
        val t0 = System.currentTimeMillis()
        val wait = ConnectWait.valid(App.prefs(this).getInt("connectWait", ConnectWait.DEFAULT))
        val capMs = ConnectWait.attemptCap(mode, wait) * 1000L
        val timedOut = { System.currentTimeMillis() - t0 > capMs }
        val cancelled = { my != gen || timedOut() }
        State.error = null
        if (!waitForNetwork(my)) return
        State.set(State.S.Connecting, "همهٔ روش‌ها هم‌زمان امتحان می‌شوند…")
        State.log("نسخهٔ برنامه: $VERSION+${BuildConfig.GIT_SHA} • اندروید ${Build.VERSION.RELEASE} • ${Build.SUPPORTED_ABIS.firstOrNull()}")
        Candidate.killStale(this)
        val region = if (mode == Mode.Psiphon) App.prefs(this).getString("psiphonRegion", "")?.takeIf { it.isNotEmpty() } else null
        if (region != null) State.log("کشور سایفون: ${MainActivity.regionName(region)}")
        val opts = App.methodOpts(this)
        when (mode) {
            Mode.Outline -> State.log("Outline: راه خروج ${Methods.find(Routes.EXIT, opts.outlineBranch).title} • TLS ${Methods.find(Methods.OUTLINE_TLS, opts.outlineTls).title} • DNS ${Methods.find(Methods.OUTLINE_DNS, opts.outlineDns).title}")
            Mode.Direct -> State.log("اتصال مستقیم (ByeDPI): راه خروج ${Methods.find(Routes.DIRECT_EXIT, opts.directBranch).title} • راهبرد ${Methods.find(Methods.DIRECT_STRATEGIES, opts.directStrategy).title}")
            Mode.Hybrid -> State.log("حالت Hybrid: گوگل/یوتیوب از IPهای تمیز لبهٔ گوگل با شکستن TLS (بدون سرور)؛ بقیه برای هر سرویس مسابقهٔ «مستقیم» و WARP — برنده تا پایان این اتصال به خاطر سپرده می‌شود")
            else -> {}
        }
        // v0.11.0: راه خروج دستی هر حالت در لاگ (برای گزارش عیب‌یابی)
        for (sec in Routes.sections(mode)) {
            val o = Methods.find(sec.options, opts.pick(sec.key))
            State.log("${sec.title}: ${o.title}" + if (o.id == "psiphon" || o.id == "race" || o.id == "auto") " • کشور Psiphon: " + (opts.region(sec.regionKey)?.let { MainActivity.regionName(it) } ?: "خودکار") else "")
        }
        // 0.11.9: «زمان اسکن» و «نوع اتصال» (پورت ویندوز 0.11.5 / 0.11.6 exit-prefs)؛ بودجه و مسابقهٔ دو مرحله‌ای در Candidate.race
        val scanSec = ScanLevel.valid(App.prefs(this).getInt("scanSec", ScanLevel.DEFAULT))
        val fullScan = ScanKind.parse(App.prefs(this).getString("scanKind", ScanKind.QUICK))
        val w = Candidate.race(this, mode, region, opts, { State.log(it) }, cancelled, wait, scanSec, fullScan)
        if (my == gen && timedOut()) { w?.dispose(); Candidate.freshScan = true; if (!retryAuto(mode, my, auto, attempt)) fail(my, Err.note(Err.Timeout, "${capMs / 1000} ثانیه")); return }
        if (cancelled()) { w?.dispose(); return }
        if (w == null) { Candidate.freshScan = true; if (!retryAuto(mode, my, auto, attempt)) fail(my, Err.note(Err.RaceFailed, Candidate.lastFailure ?: mode.name) + " • لاگ‌ها: ${File(filesDir, "logs").path}"); return }
        val split = Split.load(this)
        if (cancelled()) { w.dispose(); return }
        if (!gate.adopt(my, w)) { w.dispose(); return }
        State.log("برنده: ${w.name} (${w.title}) — راه‌اندازی تونل سراسری…")
        try { if (!buildTun(w, split, my)) return } catch (e: Exception) { fail(my, "تونل ساخته نشد: ${e.message}"); return }
        // 0.11.11 (BIG BUG): «متصل» فقط بعد از عبور داده از داخل تونل (قبلاً «connected-first»: متصل همان لحظهٔ TUN). تا آن لحظه «در حال
        // اتصال». اگر داده رد نشد TUN همان لحظه برداشته می‌شود (اینترنت عادی گوشی) و قانون «موتور از کار افتاد» (EngineDown) موتور را
        // بیرون از تونل ترمیم می‌کند؛ هرگز TUN بدون موتور سالم نمی‌ماند.
        State.socksPort = w.port; State.ping = -1; State.noData = false
        State.set(State.S.Connecting, "روش ${w.name} • تونل بالا • بررسی عبور داده…", w.title, w.name)
        foreground("در حال اتصال • بررسی عبور داده…")
        android.util.Log.i("RahVPN", "RAH_TUN_UP method=${w.name} after_ms=${System.currentTimeMillis() - t0}")
        State.log("بررسی عبور ترافیک از تونل…")
        val first = verifyTunnel(w, my, split)
        if (my != gen) return
        val t: Trace = first ?: run {
            State.log(Err.note(Err.NoSystemTraffic, "روش ${w.name}") + " — تونل برداشته شد (اینترنت عادی)؛ ترمیم موتور بیرون از تونل")
            android.util.Log.i("RahVPN", "RAH_NODATA method=${w.name}")
            when (engineDown(w, split, my, "داده رد نکرد")) {
                EngineDown.Result.Recovered -> lastVerified
                EngineDown.Result.Cancelled -> null
                EngineDown.Result.GaveUp -> {
                    // 0.12.0 scanners: BPB endpoints whose tunnel passed no data are forgotten for this network (next connect scans again)
                    if (w.forgetScanned()) State.log("${w.name}: نشانی‌های اسکن‌شدهٔ این شبکه (BPB-Warp-Scanner / warpscout) کنار رفت")
                    Candidate.freshScan = true; w.dispose()
                    if (!retryAuto(mode, my, auto, attempt)) fail(my, Err.note(Err.NoSystemTraffic, "روش ${w.name}") + " • لاگ‌ها: ${File(filesDir, "logs").path}")
                    null
                }
            }
        } ?: return
        if (my != gen) return
        val connectSec = (System.currentTimeMillis() - t0) / 1000.0
        // 0.11.2 telemetry: session start (0.11.11: بعد از تأیید داده)
        TelClient.mode = mode.name; TelClient.session.connected(System.currentTimeMillis() / 1000); TelClient.latency.reset()
        Candidate.freshScan = false
        State.exitIp = t.ip; State.exitLoc = t.loc
        State.set(State.S.On, "روش ${w.name} • ${w.tookMs / 1000} ثانیه • IP ${t.ip} (${t.loc})", w.title, w.name)
        // slow connect (E316)
        Telemetry.slowConnectCode(connectSec)?.let { TelClient.report(it, null, (connectSec * 1000).toLong()) }
        State.log("متصل: ${w.title} از طریق ${w.name} — خروجی ${t.loc}/${t.colo}" + if (w.outline) (if (w.nat64Active) " (NAT64، دروازهٔ ${w.gateway})" else "") else " warp=${t.warp}")
        android.util.Log.i("RahVPN", "RAH_CONNECTED method=${w.name} ip=${t.ip} loc=${t.loc} colo=${t.colo} warp=${t.warp}")
        foreground("متصل • ${w.title} • ${t.loc}")
        TelClient.q.flushSoon()
        if (w.hybrid) State.log("مسیرهای حالت Hybrid " + hybridLine(w))
        thread(isDaemon = true) { (application as App).beat() }
        val pingTls = Latency.tlsFor(w.outline, w.hybrid)   // 0.11.9: روش‌های موتور rah-outline با HTTPS (ff4c914)
        thread(isDaemon = true) { val ms = Latency.measure(w.port, tls = pingTls); TelClient.latency.sample(ms)?.let { TelClient.report(it, null, -1, ms.toLong()) }; if (my == gen) { State.ping = ms; State.changed(); State.log(if (ms >= 0) "تاخیر از داخل تونل: ${Latency.format(ms)}" else "تاخیر از داخل تونل: جواب نداد") } }
        // 0.11.6a: نگهبان = LinkHealth ویندوز (مهلت آزمون بر اساس تأخیر تونل، ترافیک TUN، اجرای دوبارهٔ موتور، مسابقهٔ تازه).
        // سابقهٔ اتصال دوبارهٔ خودکار مشترک (reconnects) تا سقف ۳ بار در ۵ دقیقه واقعاً بین اتصال‌ها بماند.
        // 0.11.11: موتور بسته‌شده یا گیرکرده → TUN همان لحظه برداشته، ترمیم بیرون از تونل (EngineDown، سقف ۳ در ۵ دقیقه).
        val lh = LinkHealth(history = reconnects); lh.begin(false, System.currentTimeMillis(), w.tookMs / 1000.0)
        watchNetwork(my, w, lh)
        // 0.11.11 (fast recovery): engine exit → TUN removed on the exit-watch thread within milliseconds, watchdog woken at once
        watch = { p -> if (my == gen && !w.engineAlive) fastDrop(w, my, p) }
        var lastStats = tunBytes(); var lastStatsAt = System.currentTimeMillis()
        var dropAt = 0L
        /** 0.11.11: ترمیم تمام شد (داده از داخل تونل تأیید شد) → «متصل» و نگهبان از صفر. */
        fun recovered() {
            val x = lastVerified
            lh.begin(false, System.currentTimeMillis(), w.tookMs / 1000.0)
            State.noData = false; lastStats = tunBytes(); lastStatsAt = System.currentTimeMillis()
            if (x != null) { State.exitIp = x.ip; State.exitLoc = x.loc }
            State.set(State.S.On, "روش ${w.name} • ترمیم شد • IP ${State.exitIp} (${State.exitLoc})", w.title, w.name)
            foreground("متصل • ${w.title} • ${State.exitLoc ?: ""}")
            State.log("تونل دوباره داده رد می‌کند ✓ (ترمیم موتور بیرون از تونل؛ قطعی حدود ${(System.currentTimeMillis() - dropAt) / 1000} ثانیه)")
            android.util.Log.i("RahVPN", "RAH_CONNECTED method=${w.name} ip=${State.exitIp} loc=${State.exitLoc} recovered=1")
        }
        /** 0.11.11: موتور گیر کرد/داده رد نمی‌کند → EngineDown؛ true = ادامهٔ نگهبان، false = کار این نسل تمام است. */
        fun stalled(why: String): Boolean {
            if (dropAt == 0L) dropAt = System.currentTimeMillis()
            when (engineDown(w, split, my, why)) {
                EngineDown.Result.Recovered -> { recovered(); dropAt = 0L; return true }
                EngineDown.Result.Cancelled -> return false
                EngineDown.Result.GaveUp -> {
                    if (my != gen) return false
                    if (routeVerdict == my || lh.routeCutKnown) { cutReconnect(w, mode, my, lh); return false }
                    if (lh.takeAutoReconnect(System.currentTimeMillis())) {
                        State.log(Err.note(Err.WatchdogReconnect, "${w.name} ترمیم نشد") + " → مسابقهٔ تازه")
                        Candidate.freshScan = true; autoReconnect(this, mode); return false
                    }
                    if (teardown(Err.note(Err.DeadTunnel, w.name) + " → ترمیم نشد، اتصال قطع شد؛ برای اتصال دوباره «اتصال» را بزنید", only = my, wanted = false)) { stopForegroundCompat(); stopSelf() }
                    return false
                }
            }
        }
        while (my == gen) {
            synchronized(wake) { wake.wait(lh.nextDelayMs.toLong()) }   // 0.11.6a: برگشت/تعویض شبکه نگهبان را همان لحظه بیدار می‌کند
            if (my == gen && !w.engineAlive) {
                // 0.11.11: موتور بسته شد → TUN همان لحظه برداشته می‌شود (اینترنت عادی)، موتور بیرون از تونل دوباره اجرا، SOCKS و بعد TUN
                // بررسی می‌شوند (EngineDown)، حداکثر ۳ ترمیم در ۵ دقیقه با فاصلهٔ رو به افزایش؛ بیشتر → قطع تمیز (E303)
                State.log(Err.note(Err.EngineDied, w.name) + " → تونل برداشته شد (اینترنت عادی)؛ اجرای دوبارهٔ موتور بیرون از تونل")
                if (dropAt == 0L) dropAt = System.currentTimeMillis()
                when (engineDown(w, split, my, "بسته شد")) {
                    EngineDown.Result.Recovered -> { recovered(); dropAt = 0L; continue }
                    EngineDown.Result.Cancelled -> return
                    EngineDown.Result.GaveUp -> {
                        if (teardown(Err.note(Err.EngineDied, w.name) + " → اتصال قطع شد؛ برای اتصال دوباره «اتصال» را بزنید", only = my, wanted = false)) { stopForegroundCompat(); stopSelf() }
                        return
                    }
                }
            }
            // Hybrid: موتور WARP بسته‌شده دوباره اجرا می‌شود (اتصال نمی‌افتد؛ تا برگشتن WARP سایت‌ها با مستقیم می‌روند)
            if (w.hybrid) for (n in w.respawnDeadWarps()) State.log(Err.note(Err.HybridWarpDown, "موتور WARP ($n) بسته شده بود؛ دوباره اجرا شد"))
            if (my != gen) return
            // 0.11.9: داوری ROUTE (حتی اگر هنگام آزمون/اجرای دوبارهٔ موتور رسید) همین‌جا روی همان رشتهٔ نگهبان اعمال می‌شود
            if (routeVerdict == my) {
                routeVerdict = 0
                if (lh.routeCut(System.currentTimeMillis()) == LinkHealth.Act.Reconnect) { cutReconnect(w, mode, my, lh); return }
                if (lh.routeCutKnown) State.log("مسیر خارج ${w.name} قطع است → اجرای دوبارهٔ همان موتور انجام نمی‌شود؛ مسابقهٔ تازه بعد از ${LinkHealth.RESTART_AFTER_SEC.toInt()} ثانیه بی‌داده")
            }
            val st = tunBytes(); val nowT = System.currentTimeMillis()
            val ls = lastStats
            if (st != null && ls != null) lh.traffic(st.first - ls.first, st.second - ls.second, (nowT - lastStatsAt) / 1000.0)
            lastStats = st; lastStatsAt = nowT
            val to = lh.probeTimeoutMs
            val okData = Trace.viaSocks(w.port, to) != null || Latency.measure(w.port, to, pingTls, firstMs = to) >= 0   // آزمون سلامت: مهلت خودش، نه ۶ ثانیه
            if (my != gen) return
            val netUp = NetWatch.uplink(this) != null
            val wasNoData = lh.isNoData
            when (lh.probe(okData, System.currentTimeMillis(), netUp)) {
                LinkHealth.Act.ShowNoData -> {
                    dropAt = System.currentTimeMillis()
                    State.ping = -1
                    State.log(Err.note(Err.DeadTunnel, "روش ${w.name}") + " — موتور گیر کرده: تونل برداشته می‌شود (اینترنت عادی) و موتور بیرون از تونل ترمیم می‌شود")
                    // 0.11.9: داوری عیب‌یابی به نگهبان می‌رسد؛ ROUTE (مسیر خارج قطع) → بی ترمیم بی‌فایده، مسابقهٔ تازه بدون همان روش
                    DropDiag.start(this, w.port, { State.log(it) }, verdict = { v -> if (v == DropDiag.ROUTE && my == gen) { routeVerdict = my; synchronized(wake) { wake.notifyAll() } } })
                    thread(isDaemon = true) { if (!TelClient.dnsWorks()) TelClient.report(TelCodes.DnsFail, "system resolver via VPN, 3 s") } // 0.11.2: E314
                    if (!stalled("داده رد نمی‌کند")) return
                    continue
                }
                LinkHealth.Act.ShowOk -> {
                    State.noData = false
                    State.set(State.S.On, "روش ${w.name} • داده دوباره رد می‌شود", w.title, w.name)
                    State.log("تونل دوباره داده رد می‌کند ✓ (قطعی حدود ${(System.currentTimeMillis() - dropAt) / 1000} ثانیه)")
                    val stall = (System.currentTimeMillis() - dropAt) / 1000.0 // 0.11.2: E311 with the stall length
                    Telemetry.stallCode(stall)?.let { TelClient.report(it, null, (stall * 1000).toLong()) }
                }
                LinkHealth.Act.RestartEngine -> {
                    // 0.11.11: اجرای دوبارهٔ موتور هرگز با TUN بالا نیست (TUN بی‌موتور = اینترنت گوشی مرده) → EngineDown
                    State.log(Err.note(Err.EngineRestart, "${w.name} — ${lh.restartCount} از ${LinkHealth.MAX_RESTARTS}") + " (تونل برداشته می‌شود، ترمیم بیرون از تونل)")
                    if (!stalled("گیر کرد")) return
                    continue
                }
                LinkHealth.Act.Reconnect -> {
                    if (lh.cutReconnect) { cutReconnect(w, mode, my, lh); return }
                    State.log(Err.note(Err.WatchdogReconnect, "${w.name} حدود ${LinkHealth.RECONNECT_AFTER_SEC.toInt()} ثانیه داده رد نکرد") + " → مسابقهٔ تازه")
                    if (my == gen) { Candidate.freshScan = true; autoReconnect(this, mode) }
                    return
                }
                LinkHealth.Act.None -> {}
            }
            if (!okData) { if (!wasNoData && lh.isNoData) dropAt = System.currentTimeMillis(); State.ping = -1; State.changed(); continue }
            // 0.11.9 (ff4c914): تاخیر جدا از آزمون سلامت و بدون انتظار نگهبان (نمونهٔ اول HTTPS تا ۶ ثانیه مهلت دارد)
            if (!pinging) {
                pinging = true
                val tmo = maxOf(3000, lh.probeTimeoutMs)
                thread(isDaemon = true, name = "ping") {
                    try {
                        val ms = Latency.measure(w.port, tmo, pingTls)
                        if (my == gen) { lh.rtt(ms); TelClient.latency.sample(ms)?.let { TelClient.report(it, null, -1, ms.toLong()) }; State.ping = ms; State.changed() }
                    } finally { pinging = false }
                }
            }
        }
    }

    /**
     * 0.11.11: TUN سراسری برای موتور w از دروازهٔ مشترک (TunGate.install): نسل کهنه هیچ TUNی باز نمی‌کند، TUN قبلی اول بسته می‌شود و
     * اگر hev بالا نیامد TUN همان لحظه بسته می‌شود. false = نسل عوض شد (لغو).
     */
    private fun buildTun(w: Candidate, split: SplitConfig, my: Int): Boolean {
        var domainSplit = false
        val fd = gate.install(my, open = {
            val b = Builder()
                .setSession(getString(R.string.app_name)).setMtu(1500).setBlocking(false)
                .setConfigureIntent(PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE))
            // 0.11.1: فقط IPv4 (TunPlan): IPv6 نه وارد تونل می‌شود نه نشت می‌کند (اندروید خانوادهٔ بدون آدرس در VPN را مسدود می‌کند)
            for ((a, l) in TunPlan.ADDRESSES) b.addAddress(a, l)
            for ((a, l) in TunPlan.ROUTES6) b.addRoute(a, l)
            IranRoutes.apply(this, b, App.prefs(this).getBoolean("irDirect", true))
            NetWatch.uplink(this)?.let { b.setUnderlyingNetworks(arrayOf(it)) }
            domainSplit = applySplit(b, split)
            // با جداسازی سایت‌ها، DNS به MapDNS داخل hev می‌رود تا نام دامنه به پراکسی جلویی برسد
            b.addDnsServer(if (domainSplit) Split.MAPDNS_ADDR else "1.1.1.1")
            b.establish() ?: throw Exception("مجوز VPN داده نشده")
        }, startPump = { fd ->
            var socksPort = w.port
            if (domainSplit) { val p = SplitProxy(w.port, split, App.prefs(this).getBoolean("irDirect", true)).start(); proxy = p; socksPort = p.port }
            val cfg = File(cacheDir, "hev.yml")
            cfg.writeText("tunnel:\n  mtu: 1500\nsocks5:\n  port: $socksPort\n  address: 127.0.0.1\n  udp: 'udp'\n" +
                (if (domainSplit) Split.hevMapDns() else "") + "misc:\n  task-stack-size: 81920\n  log-level: warn\n")
            val ok = TProxyService.TProxyStartService(cfg.path, fd.fd)
            if (!ok) { proxy?.close(); proxy = null; throw Exception("hev-socks5-tunnel اجرا نشد") }
            true
        }) ?: return false
        android.util.Log.i("RahVPN", "RAH_SPLIT_ACTIVE active=${split.active} only=${split.only} apps=${split.apps.size} domains=${split.domains.size} domainProxy=$domainSplit socks=${proxy?.port ?: w.port} tuns=${gate.openTuns} fd=${fd.fd}")
        return true
    }

    /** صبر تا ms یا تا عوض شدن نسل (قطع/اتصال تازه نگهبان را همان لحظه بیدار می‌کند). */
    private fun sleepWake(my: Int, ms: Long) {
        val end = System.currentTimeMillis() + ms
        while (my == gen) { val left = end - System.currentTimeMillis(); if (left <= 0) break; synchronized(wake) { wake.wait(minOf(left, 1000L)) } }
    }

    @Volatile private var downAt = 0L
    @Volatile private var fastDownAt = 0L
    /**
     * 0.11.11 (fast recovery): called by Proc.onExit (exit-watch thread) when the winner engine exits — the TUN fd is closed right here
     * (normal internet in milliseconds), then the watchdog is woken to run EngineDown. Logs RAH_TUN_DOWN fast=1 ms=<exit→closed>.
     */
    private fun fastDrop(w: Candidate, my: Int, p: Proc) {
        val had = gate.hasTun
        if (gate.dropTun(my) && had) {
            val now = android.os.SystemClock.elapsedRealtime(); fastDownAt = now
            State.ping = -1; State.noData = false
            State.set(State.S.Connecting, "موتور ${w.name} بسته شد • تونل برداشته شد (اینترنت عادی) • ترمیم…", w.title, w.name)
            android.util.Log.i("RahVPN", "RAH_TUN_DOWN method=${w.name} why=exit fast=1 ms=${if (p.exitedAt > 0) now - p.exitedAt else -1} tuns=${gate.openTuns}")
        }
        synchronized(wake) { wake.notifyAll() }
    }

    /** آخرین trace تأییدشده از داخل تونل در ترمیم EngineDown. */
    @Volatile private var lastVerified: Trace? = null

    /**
     * 0.11.11 قانون «موتور از کار افتاد / گیر کرد» (EngineDown، منطق محض در TunSession.kt): TUN همان لحظه برداشته (اینترنت عادی گوشی)،
     * موتور بیرون از تونل دوباره اجرا، داده از SOCKS خود موتور، سپس TUN تازه و داده از داخل آن؛ سقف recoveries (۳ در ۵ دقیقه، فاصلهٔ ۱/۲/۴ ثانیه).
     */
    private fun engineDown(w: Candidate, split: SplitConfig, my: Int, why: String): EngineDown.Result {
        lastVerified = null
        if (fastDownAt > 0) { downAt = fastDownAt; fastDownAt = 0 } else downAt = 0
        val ops = object : EngineDown.Ops {
            override fun cancelled() = my != gen
            override fun dropTun() {
                val had = gate.hasTun
                if (!gate.dropTun(my) || !had) return
                downAt = android.os.SystemClock.elapsedRealtime()
                State.ping = -1; State.noData = false
                State.set(State.S.Connecting, "موتور ${w.name} $why • تونل برداشته شد (اینترنت عادی) • ترمیم…", w.title, w.name)
                foreground("ترمیم موتور… (اینترنت عادی گوشی)")
                android.util.Log.i("RahVPN", "RAH_TUN_DOWN method=${w.name} why=$why tuns=${gate.openTuns}")
            }
            override fun waitNetwork(): Boolean { while (my == gen && NetWatch.uplink(this@RahVpnService) == null) sleepWake(my, 1000); return my == gen }
            override fun sleep(ms: Long): Boolean { sleepWake(my, ms); return my == gen }
            override fun restartEngine(attempt: Int): Boolean {
                State.log(Err.note(Err.EngineRestart, "${w.name} — ترمیم ${recoveries.used(System.currentTimeMillis())} از ${RecoveryBudget.MAX} در ۵ دقیقه") + " (بیرون از تونل)")
                android.util.Log.i("RahVPN", "RAH_ENGINE_RESPAWN method=${w.name} attempt=$attempt reuse_last=${attempt == 0}")
                return my == gen && w.restartEngine(reuseLast = attempt == 0)
            }
            override fun socksOk(): Boolean {
                // 0.11.11 (fast recovery): tight probes (2 s timeout, every 200 ms) — the engine's SOCKS answers as soon as it is up
                val end = System.currentTimeMillis() + if (w.psiphon) 45_000 else if (w.outline) 30_000 else 20_000
                while (my == gen && System.currentTimeMillis() < end) { if (w.engineAlive && Trace.viaSocks(w.port, FAST_PROBE_MS) != null) return true; sleepWake(my, FAST_POLL_MS) }
                return false
            }
            override fun rebuildTun(): Boolean = try { my == gen && buildTun(w, split, my) } catch (e: Exception) { State.log("تونل ساخته نشد: ${e.message}"); false }
            override fun tunOk(): Boolean {
                State.set(State.S.Connecting, "روش ${w.name} • تونل دوباره بالا • بررسی عبور داده…", w.title, w.name)
                val x = verifyTunnel(w, my, split, fast = true); lastVerified = x; return x != null
            }
            override fun connected() { android.util.Log.i("RahVPN", "RAH_RECOVERED method=${w.name} ms=${if (downAt > 0) android.os.SystemClock.elapsedRealtime() - downAt else -1}") }
            override fun log(s: String) { State.log(s) }
        }
        val r = EngineDown.recover(ops, recoveries) { System.currentTimeMillis() }
        android.util.Log.i("RahVPN", "RAH_ENGINE_DOWN method=${w.name} why=$why result=$r tuns=${gate.openTuns}")
        return r
    }

    /** بستن موتور بیرون از رشتهٔ اصلی (صف Disposer) + هر موتور جامانده. */
    private fun disposeEngine(a: Candidate?) {
        val ctx = applicationContext
        disposer.post {
            a?.stopGracefully()
            val n = Candidate.killStale(ctx)
            android.util.Log.i("RahVPN", "RAH_TEARDOWN stale_killed=$n")
        }
    }

    /**
     * 0.11.6a (AutoReconnect ویندوز): اتصال دوبارهٔ خودکاری که وصل نشد (شبکهٔ ضعیف) قطع نمی‌شود؛ تا LinkHealth.AUTO_RECONNECT_TRIES تلاش
     * با فاصلهٔ ۲، ۴، ۸، ۱۰ ثانیه، مگر کاربر قطع/لغو کند. false = تلاش دیگری نیست (خطا نشان داده شود).
     */
    private fun retryAuto(mode: Mode, my: Int, auto: Boolean, attempt: Int): Boolean {
        if (!auto || my != gen || !userWanted || attempt + 1 >= LinkHealth.AUTO_RECONNECT_TRIES) return false
        val d = LinkHealth.retryDelayMs(attempt)
        State.set(State.S.Connecting, "وصل نشد؛ تلاش دوباره تا ${d / 1000} ثانیه دیگر (اتصال دوبارهٔ خودکار ${attempt + 2} از ${LinkHealth.AUTO_RECONNECT_TRIES})")
        State.log("اتصال دوبارهٔ خودکار وصل نشد؛ تلاش ${attempt + 2} بعد از ${d / 1000} ثانیه")
        val end = System.currentTimeMillis() + d
        while (my == gen && System.currentTimeMillis() < end) Thread.sleep(100)
        if (my != gen) return true
        connect(mode, my, true, attempt + 1)
        return true
    }
    /** 0.11.9: نسل اتصالی که DropDiag برایش داوری ROUTE داد (۰ = هیچ)؛ نگهبان همان نسل آن را اعمال می‌کند. */
    @Volatile private var routeVerdict = 0
    /** 0.11.9: یک سنجش تاخیر در جریان (نگهبان منتظرش نمی‌ماند). */
    @Volatile private var pinging = false

    /**
     * 0.11.9 fix (پورت MainForm.NoDataReconnect ویندوز 54d2e05): اتصال دوبارهٔ ناشی از «مسیر خارج قطع است» — روش برنده ۱۰ دقیقه روی همین
     * شبکه از مسابقه کنار می‌رود (RouteCuts)، مگر مسابقهٔ قبلی تک‌روشی بوده (روش ثابت بی‌جایگزین)، و همان لحظه مسابقهٔ تازه.
     */
    private fun cutReconnect(w: Candidate, mode: Mode, my: Int, lh: LinkHealth) {
        if (my != gen) return
        if (Candidate.lastRaceSize > 1) {
            RouteCuts.shared.cut(w.name, NetWatch.uplinkId(this), RouteCuts.now())
            State.log(Err.note(Err.WatchdogReconnect, "${w.name}") + " — مسیر خارج قطع است → بدون ترمیم بی‌فایده، مسابقهٔ تازه بدون ${w.name} (${RouteCuts.COOLDOWN_SEC / 60} دقیقه)")
        } else State.log(Err.note(Err.WatchdogReconnect, "${w.name}") + " — مسیر خارج قطع است → مسابقهٔ تازه (روش ثابت، کنار گذاشته نمی‌شود)")
        android.util.Log.i("RahVPN", "RAH_ROUTE_CUT method=${w.name} excluded=${Candidate.lastRaceSize > 1} restarts=${lh.restartCount}")
        // 0.12.0 scanners (Windows MainForm, 76c5c52): a route cut on BPB endpoints forgets this network's BPB cache (next connect scans again)
        if (w.forgetScanned()) State.log("${w.name}: نشانی‌های اسکن‌شدهٔ این شبکه (BPB-Warp-Scanner / warpscout) کنار رفت؛ اتصال بعدی دوباره اسکن می‌کند")
        Candidate.freshScan = true; autoReconnect(this, mode)
    }

    /** بایت‌های دریافت/ارسال TUN از hev (برای LinkHealth)؛ null اگر در دسترس نیست. */
    private fun tunBytes(): Pair<Long, Long>? = try {
        if (!hevRunning) null else TProxyService.TProxyGetStats()?.let { a -> if (a.size >= 4) a[1] to a[3] else null }
    } catch (_: Throwable) { null }

    /**
     * trace مستقیم از داخل شبکهٔ VPN؛ باید IP آن با IP برندهٔ مسابقه یکی باشد (یا برای روش غیر Psiphon، warp=on).
     * برنامه خودش از VPN مستثناست (تا aether حلقه نزند)، پس اگر اندروید اجازهٔ bind به شبکهٔ VPN ندهد (EPERM)،
     * بالا بودن شبکهٔ VPN + hev و یک trace تازه از همان SOCKSی که hev به آن وصل است ملاک است.
     */
    private fun verifyTunnel(w: Candidate, my: Int, split: SplitConfig, fast: Boolean = false): Trace? {
        // 0.11.11 (fast recovery): after EngineDown the engine SOCKS is already proven → short timeouts, poll every 150 ms
        val httpMs = if (fast) FAST_PROBE_MS + 500 else 8000; val gapMs = if (fast) 150L else 1500L
        // در حالت «فقط موارد انتخاب‌شده» (یا اگر خود cloudflare.com مستقیم باشد) trace از شبکهٔ VPN ممکن است عمداً مستقیم برود؛
        // پس فقط مسیر SOCKS موتور (همانی که hev/پراکسی جلویی به آن وصل است) ملاک است.
        val netTrace = !split.active || (!split.only && !split.matches("www.cloudflare.com"))
        val cm = getSystemService(ConnectivityManager::class.java)
        // Psiphon بعد از عوض شدن مسیرها دوباره وصل می‌شود؛ موتور بدون سرور: اولین اتصال‌ها از ciadpi و دروازه کندترند
        val end = System.currentTimeMillis() + if (w.psiphon) 60_000 else if (w.outline) 55_000 else 25_000
        var last: Trace? = null
        while (System.currentTimeMillis() < end && my == gen) {
            @Suppress("DEPRECATION")
            val vpn = cm.allNetworks.firstOrNull { cm.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true }
            var how = ""; var t: Trace? = null
            // 0.11.10 VALIDATED fix: no socket bind to the VPN network — the app is always excluded from its own VPN
            // (applySplit), so Android refuses it (EPERM, «vpn-network trace» in every connect). The SOCKS trace below is the check.
            if ((vpn != null || !netTrace) && hevRunning && w.engineAlive) {
                // با پراکسی جلویی (حالت bypass) trace از همان پراکسی می‌گذرد تا مسیر hev → پراکسی → موتور هم سنجیده شود
                val px = proxy; val viaProxy = px != null && netTrace
                t = Trace.viaSocks(if (viaProxy) px!!.port else w.port, httpMs)
                if (t != null) how = "VPN up + hev running + SOCKS trace" + (if (viaProxy) " via split proxy" else "") + " (app excluded from VPN)"
            }
            last = t
            // Hybrid: هر سرویس جدا بین مستقیم و WARP مسابقه می‌دهد؛ جواب گرفتن کافی است (خروجی ایران هم رفع فیلتر است)
            val accepted = t != null && VerifyRule.accept(w.hybrid, w.psiphon, w.outline, w.foreign, w.trace?.ip, t.ip, t.loc, t.isWarp)
            if (t != null && accepted) {
                android.util.Log.i("RahVPN", "RAH_VERIFY how=$how ip=${t.ip} winnerIp=${w.trace?.ip} loc=${t.loc} warp=${t.warp}")
                State.log("تونل تأیید شد ($how)")
                return t
            }
            Thread.sleep(gapMs)
        }
        State.log("خروجی آخر: ${last?.ip} ${last?.loc}/${last?.colo} warp=${last?.warp}، IP برنده ${w.trace?.ip}")
        return null
    }

    /**
     * جداسازی برنامه‌ها روی Builder. خود برنامه (و پروسه‌های موتور با همان UID) همیشه بیرون از تونل می‌ماند تا موتور حلقه نزند:
     *  - bypass: addDisallowedApplication(خودم + انتخاب‌شده‌ها)
     *  - only: addAllowedApplication(انتخاب‌شده‌ها) — خودم در فهرست نیست پس خودکار بیرون است.
     * خروجی: آیا جداسازی سایت‌ها (MapDNS + SplitProxy) لازم است.
     */
    private fun applySplit(b: Builder, s: SplitConfig): Boolean {
        if (!s.active) { b.addDisallowedApplication(packageName); return false }
        var allowed = 0
        if (s.only && s.apps.isNotEmpty()) {
            for (p in s.apps) if (p != packageName) try { b.addAllowedApplication(p); allowed++ } catch (e: Exception) { State.log("جداسازی: برنامهٔ $p نصب نیست؛ رد شد") }
        }
        if (allowed == 0) {
            b.addDisallowedApplication(packageName)
            if (!s.only) for (p in s.apps) if (p != packageName) try { b.addDisallowedApplication(p) } catch (e: Exception) { State.log("جداسازی: برنامهٔ $p نصب نیست؛ رد شد") }
        }
        // در حالت only با برنامهٔ انتخاب‌شده، فقط ترافیک همان برنامه‌ها وارد VPN می‌شود و فهرست سایت‌ها روی اندروید اعمال نمی‌شود
        val dom = s.domains.isNotEmpty() && allowed == 0
        State.log("جداسازی تونل: " + (if (s.only) "فقط موارد انتخاب‌شده از تونل" else "موارد انتخاب‌شده مستقیم") +
            " • ${s.apps.size} برنامه • ${if (dom) s.domains.size else 0} سایت" + if (s.only && allowed > 0 && s.domains.isNotEmpty()) " (سایت‌ها در این حالت با برنامهٔ انتخاب‌شده اعمال نمی‌شوند)" else "")
        return dom
    }

    /**
     * اگر شبکهٔ فیزیکی (Wi-Fi/داده) نیست «قطع — منتظر شبکه» نشان داده می‌شود و تا برگشت شبکه هیچ مسابقه‌ای شروع نمی‌شود
     * (WaitForNetworkAsync ویندوز)؛ بعد از برگشت، صبر تا اینترنت واقعاً آماده شود (DNS + یک مقصد خارجی، دو بار پشت‌سرهم؛ حداکثر ۳۰ ثانیه).
     */
    private fun waitForNetwork(my: Int): Boolean {
        if (NetWatch.uplink(this) != null) return true
        State.set(State.S.NoNetwork, "اتصال شبکه قطع است؛ با برگشت Wi-Fi/داده خودکار وصل می‌شود")
        while (my == gen && NetWatch.uplink(this) == null) Thread.sleep(1000)
        if (my != gen) return false
        val end = System.currentTimeMillis() + 30_000; var ok = 0; var noted = false
        while (my == gen && System.currentTimeMillis() < end) {
            if (NetWatch.ready(this)) { if (++ok >= 2) break } else { ok = 0; if (!noted) { noted = true; State.log(Err.note(Err.NetNotReady, "صبر برای DHCP/DNS قبل از مسابقه")) } }
            Thread.sleep(1500)
        }
        if (my != gen) return false
        State.log("شبکه برگشت ✓ — یک مسابقهٔ تازه")
        return true
    }

    /** شبکهٔ فیزیکی: فقط گزارش در لاگ (قطع یا عوض شدن Wi-Fi/داده تونل را خودکار نمی‌بندد)؛ شبکهٔ زیرین VPN به‌روز می‌شود. */
    private fun watchNetwork(my: Int, w: Candidate, lh: LinkHealth) {
        val cm = getSystemService(ConnectivityManager::class.java)
        val req = android.net.NetworkRequest.Builder().addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build()
        val cb = object : ConnectivityManager.NetworkCallback() {
            private var first = true
            override fun onAvailable(n: android.net.Network) {
                if (my != gen) return
                try { setUnderlyingNetworks(arrayOf(n)) } catch (_: Exception) { }
                // اولین onAvailable همان شبکهٔ فعلی هنگام ثبت است؛ بعدی‌ها = برگشت یا تعویض شبکه
                if (first) { first = false; return }
                State.log("شبکه وصل شد (${NetWatch.uplinkName(this@RahVpnService) ?: "?"}) — بررسی فوری تونل")
                synchronized(wake) { wake.notifyAll() }
            }
            override fun onLost(n: android.net.Network) {
                if (my != gen) return
                // 0.11.6a: قطع/تعویض شبکه → اولین آزمون ناموفق بعد از برگشت، موتور را همان لحظه دوباره اجرا می‌کند (سوکت‌های شبکهٔ قبلی مرده‌اند)
                lh.netChanged(false)
                if (NetWatch.uplink(this@RahVpnService) != null) return
                State.log(Err.note(Err.NetLost, "روش ${w.name}") + " — تونل می‌ماند؛ با برگشت شبکه ترمیم خودکار انجام می‌شود")
            }
        }
        try { cm.registerNetworkCallback(req, cb); netCb = cb } catch (_: Exception) { }
    }

    private fun fail(my: Int, msg: String) {
        if (my != gen) return
        userWanted = false
        android.util.Log.i("RahVPN", "RAH_FAILED ${msg.take(120)}")
        State.log("خطا: $msg")
        if (!teardown(null, only = my)) return
        State.error = if (msg.length > 90) msg.substring(0, 90) + "…" else msg
        State.set(State.S.Off, "وصل نشد")
        stopForegroundCompat(); stopSelf()
    }

    /**
     * قطع/لغو: نسل تازه، TUN + hev + پراکسی بسته (TunGate، هر نمونهٔ سرویس همان را می‌بندد)، موتورها در صف Disposer.
     * only = فقط اگر نسل هنوز همین است (کار پس‌زمینه)؛ wanted = مقدار تازهٔ userWanted پیش از گزارش. false = نسل عوض شده بود.
     */
    private fun teardown(msg: String?, why: String = "teardown", only: Int? = null, wanted: Boolean? = null): Boolean {
        val (done, a) = gate.cancelIf(only)
        if (!done) return false
        if (wanted != null) userWanted = wanted
        val nowS = System.currentTimeMillis() / 1000; val up = TelClient.session.connectedFor(nowS)
        TelClient.session.ended(userWanted, nowS)?.let { TelClient.report(it, why, if (up >= 0) up * 1000 else -1) }
        State.socksPort = null; State.ping = -1; State.exitIp = null; State.exitLoc = null
        netCb?.let { try { getSystemService(ConnectivityManager::class.java).unregisterNetworkCallback(it) } catch (_: Exception) { } }; netCb = null
        State.noData = false; watch = null
        synchronized(wake) { wake.notifyAll() }
        android.util.Log.i("RahVPN", "RAH_TEARDOWN_TUN tuns=${gate.openTuns} gen=${gate.gen}")
        // 0.11.6a fix: بستن موتورها در صف Disposer (نه رشتهٔ اصلی) — «قطع» همان لحظه؛ مسابقهٔ بعدی با drain منتظر می‌ماند.
        // هر موتور جامانده (حتی از نسل قبلی که هنوز در مسابقه بود) — تا اتصال دوباره پورت/پوشهٔ قفل‌شده نبیند
        disposeEngine(a)
        if (msg != null) {
            // پیام کددار (مثلاً E303) در خط قرمز می‌آید؛ زیر وضعیت فقط «قطع شد»
            if (msg.startsWith("[E")) { State.error = if (msg.length > 90) msg.substring(0, 90) + "…" else msg; State.set(State.S.Off, "قطع شد") } else State.set(State.S.Off, msg)
            State.log(msg)
        }
        return true
    }

    /**
     * 0.11.6a: «ترمیم اینترنت سیستم» (NetFix.Cleanup(full) ویندوز، به اندازهٔ اجازهٔ اندروید). اندروید به برنامه اجازهٔ دست زدن به
     * مسیرها/DNS/کارت شبکهٔ سیستم را نمی‌دهد؛ این‌ها با بسته شدن TUN خود سیستم برمی‌گردند. پس: TUN و hev و موتورها بسته (بالا)،
     * موتورهای جامانده (E404)، پورت‌ها آزاد (E108)، حافظهٔ «آخرین نشانی موفق» موتورها کنار (اسکن تازه)، فایل پیکربندی hev،
     * و آزمون اینترنت مستقیم (DNS + مقصد خارجی) تا ۳ بار؛ اگر برنگشت E402 + راهنمای کاری که فقط کاربر می‌تواند (حالت هواپیما).
     */
    private fun repair(my: Int) {
        State.log("ترمیم شبکه: موتورهای جامانده، پورت‌ها، حافظهٔ نشانی‌ها، تونل…")
        disposer.drain(15_000)
        val k = Candidate.killStale(this)
        val busy = Candidate.waitPortsFree(RepairPlan.PORTS)
        Candidate.freshScan = true
        try { java.io.File(cacheDir, "hev.yml").delete() } catch (_: Exception) { }
        val cm = getSystemService(ConnectivityManager::class.java)
        @Suppress("DEPRECATION")
        val otherVpn = cm.allNetworks.any { cm.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true }
        var ok = false
        for (i in 0 until RepairPlan.PROBES) { if (my != gen) return; if (NetWatch.ready(this)) { ok = true; break }; Thread.sleep(RepairPlan.PROBE_GAP_MS) }
        if (my != gen) return
        for (line in RepairPlan.report(k, busy, otherVpn, ok, NetWatch.uplink(this) != null)) State.log(line)
    }

    /** وضعیت مسیرهای موتور Hybrid برای لاگ. */
    private fun hybridLine(c: Candidate): String {
        val st = OutlineStats.get(c.helperPort, 3000) ?: c.hybridStats ?: return "(وضعیت موتور خوانده نشد)"
        fun b(v: Int) = if (v < 0) "?" else if (v == 1) "✓" else "✗"
        return "(مستقیم ${b(st.hDirect)}، WARP ${b(st.hWarp)}، IP تمیز گوگل ${if (st.hGoogle < 0) "?" else st.hGoogle.toString()}، سرویس‌های به‌خاطرسپرده ${if (st.mem < 0) "?" else st.mem.toString()}" +
            (if (st.wins.isEmpty()) "" else "، برنده‌ها ${st.wins}") + ")"
    }

    // 0.11.2: another VPN took over / the system destroyed the service while connected → E310 (no error code otherwise)
    override fun onRevoke() { teardown("قطع شد (مجوز VPN گرفته شد)", "revoked"); userWanted = false; stopForegroundCompat(); stopSelf() }
    // 0.11.11: سرویس نابود شد (stopSelfResult یعنی اتصال تازه‌ای در صف نیست) → هر TUN، موتور یا کار اتصال در جریان بسته/لغو می‌شود؛
    // قبلاً فقط اگر tun/active همین نمونه پر بود، پس کار اتصالِ در حال مسابقه بعد از نابودی سرویس TUN بی‌صاحب می‌ساخت.
    override fun onDestroy() { if (gate.hasTun || gate.activeEngine != null || gate.busy) teardown("قطع شد", "service destroyed"); userWanted = false; super.onDestroy() }

    private fun foreground(text: String) {
        val nm = getSystemService(NotificationManager::class.java)
        if (Build.VERSION.SDK_INT >= 26) nm.createNotificationChannel(NotificationChannel("vpn", getString(R.string.app_name), NotificationManager.IMPORTANCE_LOW))
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val stop = PendingIntent.getService(this, 1, Intent(this, RahVpnService::class.java).setAction(ACTION_STOP), PendingIntent.FLAG_IMMUTABLE)
        @Suppress("DEPRECATION")
        val nb = if (Build.VERSION.SDK_INT >= 26) Notification.Builder(this, "vpn") else Notification.Builder(this)
        val n = nb.setContentTitle("راه VPN").setContentText(text).setSmallIcon(android.R.drawable.ic_lock_lock)
            .setContentIntent(open).setOngoing(true)
            .addAction(Notification.Action.Builder(null, "قطع", stop).build()).build()
        if (Build.VERSION.SDK_INT >= 34) startForeground(1, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE) else startForeground(1, n)
    }

    @Suppress("DEPRECATION")
    private fun stopForegroundCompat() { if (Build.VERSION.SDK_INT >= 24) stopForeground(STOP_FOREGROUND_REMOVE) else stopForeground(true) }

    companion object {
        const val ACTION_CONNECT = "com.rahvpn.app.CONNECT"
        const val ACTION_RECONNECT = "com.rahvpn.app.RECONNECT"
        const val ACTION_STOP = "com.rahvpn.app.STOP"
        const val ACTION_REPAIR = "com.rahvpn.app.REPAIR"
        const val EXTRA_MODE = "mode"
        const val EXTRA_AUTO = "auto"
        /** 0.11.6a: سابقهٔ اتصال دوبارهٔ خودکار، مشترک بین اتصال‌ها (سقف ۳ بار در ۵ دقیقه). */
        val reconnects = ReconnectLog()
        /** 0.11.6a: صف تک‌رشته‌ای بستن موتورها (قطع سریع، بدون کشتن موتورهای مسابقهٔ بعدی). */
        val disposer = Disposer()
        /** 0.11.11: سقف ترمیم «موتور از کار افتاد» (۳ در ۵ دقیقه)، مشترک بین اتصال‌های خودکار؛ اتصال کاربر از صفر. */
        val recoveries = RecoveryBudget()
        /** 0.11.11 (BIG BUG): پراکسی جلویی جداسازی سایت‌ها — یکی در کل پروسه، با پمپ TunGate بسته می‌شود. */
        @Volatile private var proxy: SplitProxy? = null
        /**
         * 0.11.11 (BIG BUG): یک نسل / TUN / hev / موتور در کل پروسه (نه هر نمونهٔ سرویس). stopPump = hev + پراکسی جلویی.
         * TestHook (فقط debug) با RAH_STATE تعداد TUNهای باز را برای آزمون شبیه‌ساز گزارش می‌کند.
         */
        val gate = TunGate<ParcelFileDescriptor, Candidate> {
            try { TProxyService.TProxyStopService() } catch (_: Throwable) { }
            proxy?.close(); proxy = null
        }
        /** 0.11.11 (fast recovery): tight data-check timeout / poll gap during EngineDown. */
        const val FAST_PROBE_MS = 2000; const val FAST_POLL_MS = 200L
        /** 0.11.11: the current connection's engine-exit watch (Proc.onExit → fastDrop). */
        @Volatile private var watch: ((Proc) -> Unit)? = null
        init { Proc.onExit = { p -> watch?.invoke(p) } }
        /** نگهبان این نسل را بیدار می‌کند (مشترک: قطع از نمونهٔ دیگر سرویس هم بیدارش می‌کند). */
        private val wake = java.lang.Object()
        @Volatile private var netCb: ConnectivityManager.NetworkCallback? = null
        /** 0.11.2: false after the user pressed stop/cancel (or a coded failure); a teardown while true and with no recent code = silent drop (E310). */
        @Volatile private var userWanted = false

        /**
         * 0.11.11: «اتصال» فرستاده شده ولی سرویس هنوز آن را نگرفته (State هنوز Off). قبلاً «قطع» در این فاصله نادیده گرفته می‌شد
         * (stop فقط اگر State != Off) و ضربهٔ دوم دکمه یک «اتصال» دوم می‌شد → دو مسیر شروع هم‌زمان.
         */
        @Volatile var starting = false
        private fun send(c: Context, action: String, mode: Mode? = null) {
            if (action != ACTION_STOP) starting = true
            val i = Intent(c, RahVpnService::class.java).setAction(action)
            if (mode != null) i.putExtra(EXTRA_MODE, mode.ordinal)
            if (Build.VERSION.SDK_INT >= 26 && action != ACTION_STOP) c.startForegroundService(i) else c.startService(i)
        }
        fun start(c: Context, mode: Mode) = send(c, ACTION_CONNECT, mode)
        fun reconnect(c: Context, mode: Mode? = null) = send(c, ACTION_RECONNECT, mode)
        /** نگهبان: اتصال دوبارهٔ خودکار (سابقهٔ سقف می‌ماند؛ اگر وصل نشد تلاش دوباره با فاصلهٔ کوتاه). */
        fun autoReconnect(c: Context, mode: Mode) {
            starting = true
            val i = Intent(c, RahVpnService::class.java).setAction(ACTION_RECONNECT).putExtra(EXTRA_MODE, mode.ordinal).putExtra(EXTRA_AUTO, true)
            if (Build.VERSION.SDK_INT >= 26) c.startForegroundService(i) else c.startService(i)
        }
        fun repair(c: Context) = send(c, ACTION_REPAIR)
        fun stop(c: Context) { if (State.status != State.S.Off || starting) send(c, ACTION_STOP) }
        /** 0.11.11: دکمه — خاموش و بی «اتصال» در راه = اتصال؛ وگرنه قطع (ضربهٔ سریع دوم هرگز اتصال دوم نیست). */
        fun idle(): Boolean = State.status == State.S.Off && !starting
    }
}
