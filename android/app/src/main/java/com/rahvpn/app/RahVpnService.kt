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
import java.net.HttpURLConnection
import java.net.URL
import kotlin.concurrent.thread

/**
 * سرویس VPN: مسابقهٔ روش‌های Aether، سپس TUN سراسری (IPv4 + IPv6) → hev-socks5-tunnel → SOCKS برنده.
 * خود برنامه (و پروسه‌های aether) با addDisallowedApplication از تونل مستثنا هستند.
 */
class RahVpnService : VpnService() {
    private var tun: ParcelFileDescriptor? = null
    private var active: Candidate? = null
    private var hevRunning = false
    private var proxy: SplitProxy? = null
    @Volatile private var gen = 0
    /** 0.11.2: false after the user pressed stop/cancel (or a coded failure); a teardown while true and with no recent code = silent drop (E310). */
    @Volatile private var userWanted = false   // هر اتصال/قطع یک نسل جدید؛ کارهای نسل قبلی لغو می‌شوند

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_STOP -> {
                userWanted = false
                if (State.status == State.S.Connecting || State.status == State.S.NoNetwork) { State.log(Err.note(Err.Cancelled, "توسط کاربر (دکمهٔ لغو)")); teardown("لغو شد") }
                else teardown("قطع شد")
                stopForegroundCompat(); stopSelf(); return START_NOT_STICKY
            }
            ACTION_REPAIR -> {
                // 0.11.6a: «ترمیم اینترنت سیستم» — مثل ویندوز داخل همان جریان تکی (هر اتصال/مسابقهٔ در جریان لغو می‌شود)
                foreground("ترمیم اینترنت…")
                userWanted = false
                teardown(if (State.status == State.S.Off) null else "قطع شد (ترمیم)")
                val my = gen
                thread(name = "repair") {
                    try { repair(my) } finally { if (my == gen) { stopForegroundCompat(); stopSelf() } }
                }
            }
            ACTION_CONNECT, ACTION_RECONNECT -> {
                foreground("در حال اتصال…")
                // 0.12.2: «کانفیگ‌های BPB» فقط با «گزینه‌های حرفه‌ای» روشن؛ وگرنه «خودکار» (ProSections.mode)
                val mode = ProSections.mode(intent.getIntExtra(EXTRA_MODE, App.prefs(this).getInt("mode", 0)), App.prefs(this).getBoolean(BpbPanel.PRO_KEY, ProSections.DEFAULT))
                // 0.11.6a: فقط اتصال دوبارهٔ خودکار نگهبان سابقهٔ «۳ بار در ۵ دقیقه» را نگه می‌دارد؛ هر اتصال کاربر از صفر
                val auto = intent.getBooleanExtra(EXTRA_AUTO, false)
                if (!auto) { reconnects.clear(); recBudget = RecoveryBudget() }   // 0.12.0: سقف ترمیم موتور هم برای هر اتصال کاربر از صفر
                userWanted = false; teardown(null); userWanted = true
                val my = ++gen
                thread(name = "connect") { connect(mode, my, auto) }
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
        State.set(State.S.Connecting, if (mode == Mode.Free) "کانفیگ رایگان: دریافت فهرست و آزمون سرورها…" else if (mode == Mode.Bpb) BpbPanel.CONNECTING else "همهٔ روش‌ها هم‌زمان امتحان می‌شوند…")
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
            State.log("${sec.title}: ${o.title}" + if (o.id == "psiphon" || o.id == "race" || o.id == "auto") " • کشور Psiphon: " + (opts.region(sec.regionKey)?.let { MainActivity.regionName(it) } ?: "خودکار")
                else if (o.id == Routes.FREE) " • کشور کانفیگ: " + FreeConfig.title(opts.route[Routes.FREE_COUNTRY_KEY]) else "")
        }
        // 0.11.9: «زمان اسکن» و «نوع اتصال» (پورت ویندوز 0.11.5 / 0.11.6 exit-prefs)؛ بودجه و مسابقهٔ دو مرحله‌ای در Candidate.race
        val scanSec = ScanLevel.valid(App.prefs(this).getInt("scanSec", ScanLevel.DEFAULT))
        val fullScan = ScanKind.parse(App.prefs(this).getString("scanKind", null))   // 0.12.0-conn-time: نبود کلید = پیش‌فرض تازه (اسکن کامل)
        val w = Candidate.race(this, mode, region, opts, { State.log(it) }, cancelled, wait, scanSec, fullScan)
        if (my == gen && timedOut()) { w?.dispose(); Candidate.freshScan = true; if (!retryAuto(mode, my, auto, attempt)) fail(my, Err.note(Err.Timeout, "${capMs / 1000} ثانیه")); return }
        if (cancelled()) { w?.dispose(); return }
        if (w == null) { Candidate.freshScan = true; if (!retryAuto(mode, my, auto, attempt)) fail(my, Err.note(Err.RaceFailed, Candidate.lastFailure ?: mode.name) + " • لاگ‌ها: ${File(filesDir, "logs").path}"); return }
        val split = Split.load(this)
        synchronized(this) {
            if (cancelled()) { w.dispose(); return }
            active = w
            State.log("برنده: ${w.name} (${w.title})" + (w.peerNote?.let { " [$it]" } ?: "") + " — راه‌اندازی تونل سراسری…")
            try { bringTunUp(w, split) } catch (e: Exception) { fail(my, "تونل ساخته نشد: ${e.message}"); return }
        }
        afterTunUp(w, my, split, mode, t0)
    }

    /** TUN سراسری + hev (+ پراکسی جلویی جداسازی) برای SOCKS روش w؛ خطا = استثنا. 0.12.0: جدا تا ترمیم موتور (EngineRecovery) دوباره بالا بیاورد. */
    @Synchronized private fun bringTunUp(w: Candidate, split: SplitConfig) {
                val b = Builder()
                    .setSession(getString(R.string.app_name)).setMtu(1500).setBlocking(false)
                    .setConfigureIntent(PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE))
                // 0.11.1: فقط IPv4 (TunPlan): IPv6 نه وارد تونل می‌شود نه نشت می‌کند (اندروید خانوادهٔ بدون آدرس در VPN را مسدود می‌کند)
                for ((a, l) in TunPlan.ADDRESSES) b.addAddress(a, l)
                for ((a, l) in TunPlan.ROUTES6) b.addRoute(a, l)
                IranRoutes.apply(this, b, App.prefs(this).getBoolean("irDirect", true))
                NetWatch.uplink(this)?.let { b.setUnderlyingNetworks(arrayOf(it)) }
                val domainSplit = applySplit(b, split)
                // با جداسازی سایت‌ها، DNS به MapDNS داخل hev می‌رود تا نام دامنه به پراکسی جلویی برسد
                b.addDnsServer(if (domainSplit) Split.MAPDNS_ADDR else "1.1.1.1")
                val fd = b.establish() ?: throw Exception("مجوز VPN داده نشده")
                tun = fd
                var socksPort = w.port
                if (domainSplit) { val p = SplitProxy(w.port, split, App.prefs(this).getBoolean("irDirect", true)).start(); proxy = p; socksPort = p.port }
                val cfg = File(cacheDir, "hev.yml")
                cfg.writeText("tunnel:\n  mtu: 1500\nsocks5:\n  port: $socksPort\n  address: 127.0.0.1\n  udp: 'udp'\n" +
                    (if (domainSplit) Split.hevMapDns() else "") + "misc:\n  task-stack-size: 81920\n  log-level: warn\n")
                if (!TProxyService.TProxyStartService(cfg.path, fd.fd)) throw Exception("hev-socks5-tunnel اجرا نشد")
                hevRunning = true
                android.util.Log.i("RahVPN", "RAH_SPLIT_ACTIVE active=${split.active} only=${split.only} apps=${split.apps.size} domains=${split.domains.size} domainProxy=$domainSplit socks=$socksPort")
    }

    /** 0.12.0 (EngineRecovery): فقط TUN، hev و پراکسی جلویی پایین؛ موتور می‌ماند (اینترنت معمولی گوشی همان لحظه برمی‌گردد). */
    @Synchronized private fun bringTunDown() {
        if (hevRunning) { try { TProxyService.TProxyStopService() } catch (_: Throwable) { }; hevRunning = false }
        proxy?.close(); proxy = null
        try { tun?.close() } catch (_: Exception) { }
        tun = null
    }

    /** 0.12.0: سقف ترمیم موتور (۳ بار در ۵ دقیقه، RecoveryBudget)؛ هر اتصال کاربر از صفر. */
    private var recBudget = RecoveryBudget()

    /**
     * 0.12.0 (پورت EngineRecovery ویندوز، قاعدهٔ «هرگز TUN بدون موتور سالم»): موتوری که بسته شد (E303) یا گیر کرد (E301 → اجرای دوبارهٔ
     * موتور): TUN همان لحظه پایین (اینترنت معمولی)، موتور بیرون از تونل دوباره، داده باید از SOCKS خودش رد شود، بعد TUN برمی‌گردد و باید
     * داده رد کند. true = ترمیم شد؛ false = TUN پایین ماند (فراخواننده مسابقهٔ تازه یا قطع تمیز).
     */
    private fun recoverEngine(w: Candidate, my: Int, split: SplitConfig): Boolean {
        val r = EngineRecovery()
        r.stopTun = { bringTunDown(); State.socksPort = null; if (my == gen) State.set(State.S.Connecting, "موتور ${w.name} دوباره اجرا می‌شود (تونل پایین؛ اینترنت معمولی گوشی کار می‌کند)…", w.title, w.name) }
        r.restartEngine = { attempt -> synchronized(this) { if (my != gen || !w.restartEngine(attempt)) throw Exception("لغو شد") } }
        r.verifySocks = { ms -> Trace.viaSocks(w.port, ms.toInt()) != null }
        r.socksWaitMs = maxOf(15_000L, (LinkHealth.RESTART_GAP_SEC * 1000).toLong())
        r.startTun = { synchronized(this) { if (my != gen) throw Exception("لغو شد"); bringTunUp(w, split) }; State.socksPort = w.port }
        r.verifyTun = { verifyTunnel(w, my, split, RECOVERY_TUN_VERIFY_MS) != null }
        r.log = { State.log(it) }
        r.cancelled = { my != gen }
        r.giveUp = { routeVerdict == my }
        val o = r.run(recBudget, System.currentTimeMillis() / 1000.0)
        android.util.Log.i("RahVPN", "RAH_RECOVERY method=${w.name} outcome=$o")
        if (o == EngineRecovery.Outcome.Recovered && my == gen) {
            State.set(State.S.On, "روش ${w.name} • موتور دوباره اجرا شد ✓", w.title, w.name)
            State.log("ترمیم موتور ${w.name} انجام شد: موتور سالم، تونل دوباره بالا و داده رد می‌کند")
        }
        return o == EngineRecovery.Outcome.Recovered
    }

    private fun afterTunUp(w: Candidate, my: Int, split: SplitConfig, mode: Mode, t0: Long) {
        // 0.11.6a (Windows 0.11.6 «connected-first»): TUN بالا = «متصل» همان لحظه. همهٔ ترافیک گوشی (جز خود برنامه و موتورها) از این
        // لحظه وارد TUN می‌شود، پس نشتی ندارد. قبلاً «متصل» تا پایان بررسی عبور داده (تا ۶۰ ثانیه برای Psiphon) نشان داده نمی‌شد و اگر
        // بررسی جواب نمی‌داد کل اتصال با E203 بسته می‌شد — حالا «متصل ولی داده رد نمی‌کند» (قرمز) + پایش پیوسته و ترمیم خودکار.
        State.socksPort = w.port; State.ping = -1; State.noData = false
        State.set(State.S.On, "روش ${w.name} • ${w.tookMs / 1000} ثانیه • بررسی عبور داده…", w.title, w.name)
        foreground("متصل • ${w.title}")
        android.util.Log.i("RahVPN", "RAH_TUN_UP method=${w.name} after_ms=${System.currentTimeMillis() - t0}")
        // 0.11.2 telemetry: session start
        TelClient.mode = mode.name; TelClient.session.connected(System.currentTimeMillis() / 1000); TelClient.latency.reset()
        State.log("بررسی عبور ترافیک از تونل…")
        val t = verifyTunnel(w, my, split)
        if (my != gen) return
        val connectSec = (System.currentTimeMillis() - t0) / 1000.0
        if (t != null) {
            Candidate.freshScan = false
            State.exitIp = t.ip; State.exitLoc = t.loc
            State.set(State.S.On, "روش ${w.name} • ${w.tookMs / 1000} ثانیه • IP ${t.ip} (${t.loc})", w.title, w.name)
            // slow connect (E316)
            Telemetry.slowConnectCode(connectSec)?.let { TelClient.report(it, null, (connectSec * 1000).toLong()) }
            State.log("متصل: ${w.title} از طریق ${w.name} — خروجی ${t.loc}/${t.colo}" + if (w.outline) (if (w.nat64Active) " (NAT64، دروازهٔ ${w.gateway})" else "") else " warp=${t.warp}")
            android.util.Log.i("RahVPN", "RAH_CONNECTED method=${w.name} ip=${t.ip} loc=${t.loc} colo=${t.colo} warp=${t.warp}")
            foreground("متصل • ${w.title} • ${t.loc}")
        } else {
            Candidate.freshScan = true
            State.noData = true
            State.set(State.S.On, "روش ${w.name} • تونل بالاست ولی داده رد نمی‌کند", w.title, w.name)
            State.log(Err.note(Err.NoSystemTraffic, "روش ${w.name}") + " — «متصل ولی داده رد نمی‌کند»؛ پایش پیوسته و ترمیم خودکار (اتصال بسته نمی‌شود)")
            android.util.Log.i("RahVPN", "RAH_NODATA method=${w.name}")
        }
        TelClient.q.flushSoon()
        if (w.hybrid) State.log("مسیرهای حالت Hybrid " + hybridLine(w))
        thread(isDaemon = true) { (application as App).beat() }
        val pingTls = Latency.tlsFor(w.outline, w.hybrid)   // 0.11.9: روش‌های موتور rah-outline با HTTPS (ff4c914)
        if (t != null) thread(isDaemon = true) { val ms = Latency.measure(w.port, tls = pingTls); TelClient.latency.sample(ms)?.let { TelClient.report(it, null, -1, ms.toLong()) }; if (my == gen) { State.ping = ms; State.changed(); State.log(if (ms >= 0) "تاخیر از داخل تونل: ${Latency.format(ms)}" else "تاخیر از داخل تونل: جواب نداد") } }
        // 0.11.6a: نگهبان = LinkHealth ویندوز (مهلت آزمون بر اساس تأخیر تونل، ترافیک TUN، اجرای دوبارهٔ موتور، مسابقهٔ تازه).
        // سابقهٔ اتصال دوبارهٔ خودکار مشترک (reconnects) تا سقف ۳ بار در ۵ دقیقه واقعاً بین اتصال‌ها بماند.
        // موتور بسته‌شده (E303) مثل قبل تونل را تمیز می‌بندد.
        val lh = LinkHealth(history = reconnects); lh.begin(t == null, System.currentTimeMillis(), w.tookMs / 1000.0)
        var verified = t != null
        watchNetwork(my, w, lh)
        var lastStats = tunBytes(); var lastStatsAt = System.currentTimeMillis()
        var dropAt = if (t == null) System.currentTimeMillis() else 0L
        while (my == gen) {
            synchronized(wake) { wake.wait(lh.nextDelayMs.toLong()) }   // 0.11.6a: برگشت/تعویض شبکه نگهبان را همان لحظه بیدار می‌کند
            if (my == gen && !w.engineAlive) {
                // 0.12.0 (EngineRecovery ویندوز): موتور بسته‌شده → TUN همان لحظه پایین، موتور بیرون از تونل، داده از SOCKS، بعد TUN؛ حداکثر ۳ بار در ۵ دقیقه
                State.log(Err.note(Err.EngineDied, w.name) + " → ترمیم: تونل پایین، موتور دوباره، بعد تونل")
                android.util.Log.i("RahVPN", "RAH_ENGINE_RESPAWN method=${w.name}")
                if (recoverEngine(w, my, split)) { lastStats = tunBytes(); lastStatsAt = System.currentTimeMillis(); continue }
                if (my != gen) return
                if (userWanted && lh.autoReconnectAllowed(System.currentTimeMillis())) {
                    State.log(Err.note(Err.WatchdogReconnect, "${w.name} بعد از ترمیم برنگشت") + " → مسابقهٔ تازه (تونل پایین است؛ اینترنت معمولی)")
                    Candidate.freshScan = true; autoReconnect(this, mode); return
                }
                synchronized(this) { if (my != gen) return; userWanted = false; teardown(Err.note(Err.EngineDied, w.name) + " → اتصال قطع شد؛ برای اتصال دوباره «اتصال» را بزنید") }
                stopForegroundCompat(); stopSelf(); return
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
            if (st != null && lastStats != null) lh.traffic(st.first - lastStats.first, st.second - lastStats.second, (nowT - lastStatsAt) / 1000.0)
            lastStats = st; lastStatsAt = nowT
            val to = lh.probeTimeoutMs
            val sentAt = System.currentTimeMillis()   // 0.12.0: قطعی از لحظهٔ فرستادن آزمون شمرده می‌شود (LinkHealth.probe sentAt)
            val okData = Trace.viaSocks(w.port, to) != null || Latency.measure(w.port, to, pingTls, firstMs = to) >= 0   // آزمون سلامت: مهلت خودش، نه ۶ ثانیه
            if (my != gen) return
            val netUp = NetWatch.uplink(this) != null
            val wasNoData = lh.isNoData
            when (lh.probe(okData, System.currentTimeMillis(), netUp, sentAt)) {
                LinkHealth.Act.ShowNoData -> {
                    dropAt = System.currentTimeMillis()
                    State.ping = -1; State.noData = true
                    State.set(State.S.On, "روش ${w.name} • تونل بالاست ولی داده رد نمی‌کند", w.title, w.name)
                    State.log(Err.note(Err.DeadTunnel, "روش ${w.name}") + " — ترمیم خودکار: اجرای دوبارهٔ موتور بعد از ${LinkHealth.RESTART_AFTER_SEC.toInt()} ثانیه، مسابقهٔ تازه بعد از ${LinkHealth.RECONNECT_AFTER_SEC.toInt()} ثانیه")
                    // 0.11.9: داوری عیب‌یابی به نگهبان می‌رسد؛ ROUTE (مسیر خارج قطع) → بی ترمیم بی‌فایده، مسابقهٔ تازه بدون همان روش
                    DropDiag.start(this, w.port, { State.log(it) }, verdict = { v -> if (v == DropDiag.ROUTE && my == gen) { routeVerdict = my; synchronized(wake) { wake.notifyAll() } } })
                    thread(isDaemon = true) { if (!TelClient.dnsWorks()) TelClient.report(TelCodes.DnsFail, "system resolver via VPN, 3 s") } // 0.11.2: E314
                }
                LinkHealth.Act.ShowOk -> {
                    State.noData = false
                    State.set(State.S.On, "روش ${w.name} • داده دوباره رد می‌شود", w.title, w.name)
                    if (!verified) {
                        // اتصالی که بی‌داده شروع شد: خروجی (IP/کشور) حالا خوانده می‌شود (RefreshExit ویندوز)
                        verified = true; Candidate.freshScan = false
                        Trace.viaSocks(w.port, 5000)?.let { x -> State.exitIp = x.ip; State.exitLoc = x.loc; foreground("متصل • ${w.title} • ${x.loc}") }
                        android.util.Log.i("RahVPN", "RAH_CONNECTED method=${w.name} ip=${State.exitIp} loc=${State.exitLoc} late=1")
                    }
                    State.log("تونل دوباره داده رد می‌کند ✓ (قطعی حدود ${(System.currentTimeMillis() - dropAt) / 1000} ثانیه)")
                    val stall = (System.currentTimeMillis() - dropAt) / 1000.0 // 0.11.2: E311 with the stall length
                    Telemetry.stallCode(stall)?.let { TelClient.report(it, null, (stall * 1000).toLong()) }
                }
                LinkHealth.Act.RestartEngine -> {
                    // 0.12.0 (EngineRecovery ویندوز): گیر کردن موتور هم همان قاعده — هرگز TUN بدون موتور سالم
                    State.log(Err.note(Err.EngineRestart, "${w.name} — ${lh.restartCount} از ${LinkHealth.MAX_RESTARTS}") + " (تونل پایین تا موتور سالم برگردد)")
                    if (my == gen && !recoverEngine(w, my, split)) {
                        if (my != gen) return
                        State.log(Err.note(Err.WatchdogReconnect, "${w.name} بعد از ترمیم داده رد نکرد") + " → مسابقهٔ تازه (تونل پایین است؛ اینترنت معمولی)")
                        Candidate.freshScan = true; autoReconnect(this, mode); return
                    }
                    lastStats = tunBytes(); lastStatsAt = System.currentTimeMillis()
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
    private val wake = java.lang.Object()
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
    /** 0.12.2: GET http://www.gstatic.com/generate_204 با نام از شبکهٔ VPN (نام از DNS خود تونل) → 204. */
    private fun vpn204(vpn: android.net.Network): Boolean = try {
        val c = vpn.openConnection(URL(BpbVerify.URL204)) as HttpURLConnection
        c.connectTimeout = 8000; c.readTimeout = 8000; c.instanceFollowRedirects = false
        try { c.responseCode == 204 } finally { c.disconnect() }
    } catch (e: Exception) { android.util.Log.i("RahVPN", "vpn-network 204: $e"); false }

    private fun verifyTunnel(w: Candidate, my: Int, split: SplitConfig, windowMs: Long? = null): Trace? {
        // در حالت «فقط موارد انتخاب‌شده» (یا اگر خود cloudflare.com مستقیم باشد) trace از شبکهٔ VPN ممکن است عمداً مستقیم برود؛
        // پس فقط مسیر SOCKS موتور (همانی که hev/پراکسی جلویی به آن وصل است) ملاک است.
        val netTrace = !split.active || (!split.only && !split.matches("www.cloudflare.com"))
        val cm = getSystemService(ConnectivityManager::class.java)
        // Psiphon بعد از عوض شدن مسیرها دوباره وصل می‌شود؛ موتور بدون سرور: اولین اتصال‌ها از ciadpi و دروازه کندترند
        // 0.12.0 (TunCheck.PathFor ویندوز free-route): کانفیگ رایگان (balancer بهترین + ۳ پشتیبان) = قاعده و پنجرهٔ Psiphon
        val end = System.currentTimeMillis() + (windowMs ?: VerifyRule.windowMs(w.psiphon, w.outline && !w.freeBranch, w.free || w.freeBranch))
        var last: Trace? = null
        while (System.currentTimeMillis() < end && my == gen) {
            @Suppress("DEPRECATION")
            val vpn = cm.allNetworks.firstOrNull { cm.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true }
            var how = ""; var t: Trace? = null
            if (vpn != null && netTrace) {
                t = try {
                    val c = vpn.openConnection(URL("http://www.cloudflare.com/cdn-cgi/trace")) as HttpURLConnection
                    c.connectTimeout = 8000; c.readTimeout = 8000
                    try { Trace.parse(c.inputStream.bufferedReader().readText()) } finally { c.disconnect() }
                } catch (e: Exception) { android.util.Log.i("RahVPN", "vpn-network trace: $e"); null }
                if (t != null) how = "direct trace via VPN network"
            }
            if (t == null && (vpn != null || !netTrace) && hevRunning && w.engineAlive) {
                // با پراکسی جلویی (حالت bypass) trace از همان پراکسی می‌گذرد تا مسیر hev → پراکسی → موتور هم سنجیده شود
                val px = proxy; val viaProxy = px != null && netTrace
                t = Trace.viaSocks(if (viaProxy) px!!.port else w.port, 8000)
                if (t != null) how = "VPN up + hev running + SOCKS trace" + (if (viaProxy) " via split proxy" else "") + " (app excluded from VPN)"
            }
            if (t == null && w.bpb) {
                // 0.12.2 (Windows TunCheck BPB): trace از راه Proxy IP پنل کند/خراب است → 204 با نام (DNS تونل) یا از SOCKS موتور
                val how204 = BpbVerify.how({ vpn != null && netTrace && vpn204(vpn) }, { (vpn != null || !netTrace) && hevRunning && w.engineAlive && FreeProbe.gen204(w.port, 8000) >= 0 })
                if (how204 != null && my == gen) {
                    val bt = BpbVerify.trace(w.trace)
                    android.util.Log.i("RahVPN", "RAH_VERIFY how=$how204 ip=${bt.ip} winnerIp=${w.trace?.ip} loc=${bt.loc} warp=${bt.warp}")
                    State.log("تونل تأیید شد ($how204)")
                    return bt
                }
            }
            last = t
            // Hybrid: هر سرویس جدا بین مستقیم و WARP مسابقه می‌دهد؛ جواب گرفتن کافی است (خروجی ایران هم رفع فیلتر است)
            val accepted = t != null && VerifyRule.accept(w.hybrid, w.psiphon, w.outline, w.foreign, w.trace?.ip, t.ip, t.loc, t.isWarp)
            if (t != null && accepted) {
                android.util.Log.i("RahVPN", "RAH_VERIFY how=$how ip=${t.ip} winnerIp=${w.trace?.ip} loc=${t.loc} warp=${t.warp}")
                State.log("تونل تأیید شد ($how)")
                return t
            }
            Thread.sleep(1500)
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
    private var netCb: ConnectivityManager.NetworkCallback? = null

    private fun fail(my: Int, msg: String) {
        if (my != gen) return
        userWanted = false
        android.util.Log.i("RahVPN", "RAH_FAILED ${msg.take(120)}")
        State.log("خطا: $msg")
        teardown(null)
        State.error = if (msg.length > 90) msg.substring(0, 90) + "…" else msg
        State.set(State.S.Off, "وصل نشد")
        stopForegroundCompat(); stopSelf()
    }

    @Synchronized private fun teardown(msg: String?, why: String = "teardown") {
        gen++
        val nowS = System.currentTimeMillis() / 1000; val up = TelClient.session.connectedFor(nowS)
        TelClient.session.ended(userWanted, nowS)?.let { TelClient.report(it, why, if (up >= 0) up * 1000 else -1) }
        State.socksPort = null; State.ping = -1; State.exitIp = null; State.exitLoc = null
        netCb?.let { try { getSystemService(ConnectivityManager::class.java).unregisterNetworkCallback(it) } catch (_: Exception) { } }; netCb = null
        if (hevRunning) { try { TProxyService.TProxyStopService() } catch (_: Throwable) { }; hevRunning = false }
        proxy?.close(); proxy = null
        try { tun?.close() } catch (_: Exception) { }
        tun = null; State.noData = false
        synchronized(wake) { wake.notifyAll() }
        // 0.11.6a fix: بستن موتورها در صف Disposer (نه رشتهٔ اصلی) — «قطع» همان لحظه؛ مسابقهٔ بعدی با drain منتظر می‌ماند.
        // هر موتور جامانده (حتی از نسل قبلی که هنوز در مسابقه بود) — تا اتصال دوباره پورت/پوشهٔ قفل‌شده نبیند
        val a = active; active = null
        val ctx = applicationContext
        disposer.post {
            a?.stopGracefully()
            val n = Candidate.killStale(ctx)
            android.util.Log.i("RahVPN", "RAH_TEARDOWN stale_killed=$n")
        }
        if (msg != null) {
            // پیام کددار (مثلاً E303) در خط قرمز می‌آید؛ زیر وضعیت فقط «قطع شد»
            if (msg.startsWith("[E")) { State.error = if (msg.length > 90) msg.substring(0, 90) + "…" else msg; State.set(State.S.Off, "قطع شد") } else State.set(State.S.Off, msg)
            State.log(msg)
        }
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
    override fun onDestroy() { if (tun != null || active != null) teardown("قطع شد", "service destroyed"); userWanted = false; super.onDestroy() }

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
        /** 0.12.0: آزمون داده داخل TUN بعد از ترمیم موتور (TunVerify ویندوز ≤ ۸ ث). */
        const val RECOVERY_TUN_VERIFY_MS = 8_000L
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

        private fun send(c: Context, action: String, mode: Mode? = null) {
            val i = Intent(c, RahVpnService::class.java).setAction(action)
            if (mode != null) i.putExtra(EXTRA_MODE, mode.ordinal)
            if (Build.VERSION.SDK_INT >= 26 && action != ACTION_STOP) c.startForegroundService(i) else c.startService(i)
        }
        fun start(c: Context, mode: Mode) = send(c, ACTION_CONNECT, mode)
        fun reconnect(c: Context, mode: Mode? = null) = send(c, ACTION_RECONNECT, mode)
        /** نگهبان: اتصال دوبارهٔ خودکار (سابقهٔ سقف می‌ماند؛ اگر وصل نشد تلاش دوباره با فاصلهٔ کوتاه). */
        fun autoReconnect(c: Context, mode: Mode) {
            val i = Intent(c, RahVpnService::class.java).setAction(ACTION_RECONNECT).putExtra(EXTRA_MODE, mode.ordinal).putExtra(EXTRA_AUTO, true)
            if (Build.VERSION.SDK_INT >= 26) c.startForegroundService(i) else c.startService(i)
        }
        fun repair(c: Context) = send(c, ACTION_REPAIR)
        fun stop(c: Context) { if (State.status != State.S.Off) send(c, ACTION_STOP) }
    }
}
