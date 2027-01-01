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
import java.util.concurrent.Executors
import java.util.concurrent.RejectedExecutionException
import java.util.concurrent.locks.ReentrantLock
import kotlin.concurrent.thread
import kotlin.concurrent.withLock

/**
 * سرویس VPN: مسابقهٔ روش‌های Aether، سپس TUN سراسری (IPv4 + IPv6) → hev-socks5-tunnel → SOCKS برنده.
 * خود برنامه (و پروسه‌های aether) با addDisallowedApplication از تونل مستثنا هستند.
 * 0.13.0 kill switch holder: once a TUN is up and the user still wants the connection, the TUN is held fail-closed
 * through engine death, the reconnect race and a failed race (KillSwitchPlan) — foreign traffic never goes direct
 * with the real IP, Iran stays direct, and only a user stop / system revoke opens traffic.
 */
class RahVpnService : VpnService() {
    private var tun: ParcelFileDescriptor? = null
    private var active: Candidate? = null
    private var hevRunning = false
    private var proxy: SplitProxy? = null
    @Volatile private var gen = 0
    /** 0.11.2: false after the user pressed stop/cancel (or a coded failure); a teardown while true and with no recent code = silent drop (E310). */
    @Volatile private var userWanted = false   // هر اتصال/قطع یک نسل جدید؛ کارهای نسل قبلی لغو می‌شوند
    /** 0.13.0: pre-connect exit IP of a foreign VPN that was already up (ForeignVpnPlan.splitBaseline); null = none/unknown. Never the real IP. */
    @Volatile private var foreignExitIp: String? = null
    /** P0 lifecycle: onStartCommand/onRevoke/onDestroy run on the main thread, but teardown is heavy
     *  (hev stop, proxy/TUN close, engine stopGracefully up to seconds, killStale) — it must never block
     *  main (ANR / frozen UI). Every lifecycle intent is queued in order on this single-thread executor;
     *  the connect race itself still runs on its own thread, started only after the queued teardown. */
    private val life = Executors.newSingleThreadExecutor { r -> Thread(r, "vpn-life").apply { isDaemon = true } }
    /** Serializes whole teardowns (life thread vs fail() on the connect thread): capture is under the
     *  service monitor, the heavy closing outside it, but two teardowns never interleave their heavy parts. */
    private val teardownLock = ReentrantLock()

    private fun postLife(block: () -> Unit) {
        try {
            life.execute { try { block() } catch (e: Throwable) { State.log("lifecycle: " + e.javaClass.simpleName + ": " + (e.message ?: "")) } }
        } catch (_: RejectedExecutionException) {
            // executor shut down in onDestroy: a late teardown still has to run (never leak engines/TUN),
            // even if that last-resort path is the calling thread
            try { block() } catch (_: Throwable) { }
        }
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_STOP -> {
                userWanted = false; autoAttempts = 0; lastAutoAt = 0   // stop the watchdog/retry at once; the heavy teardown queues on life
                postLife { // stop
                    userWanted = false; autoAttempts = 0; lastAutoAt = 0
                    if (State.status == State.S.Connecting || State.status == State.S.NoNetwork) { State.log(Err.note(Err.Cancelled, "توسط کاربر (دکمهٔ لغو)")); teardown("لغو شد") }
                    else teardown("قطع شد")
                    stopForegroundCompat(); stopSelf(startId)   // startId: a CONNECT delivered after this STOP must not be stopped by it
                }
                return START_NOT_STICKY
            }
            ACTION_CONNECT, ACTION_RECONNECT -> {
                foreground("در حال اتصال…")   // startForegroundService deadline: foreground on main, teardown+race queued on life
                val manual = intent.action == ACTION_CONNECT
                val mode = Plan.effectiveMode(Mode.values().getOrElse(intent.getIntExtra(EXTRA_MODE, App.savedMode(this))) { Mode.Auto })
                postLife { // connect
                    if (manual) { autoAttempts = 0; lastAutoAt = 0 }   // اتصال دستی کاربر = بودجهٔ تازه
                    foreground("در حال اتصال…")
                    // kill switch holder: a reconnect / method switch while a TUN is up holds it blocking through the race
                    val hold = KillSwitchPlan.hold(tun != null, userWanted = true)
                    userWanted = false; teardown(null, keepTun = hold)
                    if (hold) State.log("kill switch: TUN نگه داشته شد (ترافیک خارجی بسته، ایران مستقیم)؛ مسابقه زیر آن انجام می‌شود")
                    val my = synchronized(this) { userWanted = true; ++gen }
                    thread(name = "connect") { try { connect(mode, my) } catch (e: Throwable) { if (my == gen) fail(my, Err.note(Err.Unexpected, "connect: " + e.javaClass.simpleName + ": " + (e.message ?: ""))) } }
                }
            }
        }
        return START_NOT_STICKY
    }

    private fun connect(mode: Mode, my: Int) {
        // سقف ۴ دقیقه برای همین تلاش (E502) — جدا از لغو کاربر؛ در تلاش دوبارهٔ زیر TUN نگه‌داشته‌شده تازه می‌شود
        var t0 = System.currentTimeMillis()
        val timedOut = { System.currentTimeMillis() - t0 > 240_000 }
        val cancelled = { my != gen || timedOut() }
        // kill switch holder: a TUN held from the previous connection stays blocking through this race
        val holding = KillSwitchPlan.hold(tun != null, userWanted)
        State.error = null
        if (!waitForNetwork(my)) return
        State.set(State.S.Connecting, if (holding) "kill switch: تونل نگه داشته شده؛ همهٔ روش‌ها هم‌زمان امتحان می‌شوند…" else "همهٔ روش‌ها هم‌زمان امتحان می‌شوند…")
        State.log("نسخهٔ برنامه: $VERSION+${BuildConfig.GIT_SHA} • اندروید ${Build.VERSION.RELEASE} • ${Build.SUPPORTED_ABIS.firstOrNull()}")
        // 0.13.0 foreign VPN already up (ExpressVPN/Firefox VPN…): name it before the race and keep its exit as the foreign
        // baseline, separate from the real IP. The race may dial through it; RahVPN's TUN revokes it (one VpnService rule),
        // so a method that only worked through it will show NoData instead of a false «connected» on its exit.
        foreignExitIp = null
        // under the hold our own TUN is the VPN network: the foreign-VPN detector must not report ourselves
        if (!holding) NetWatch.foreignVpn(this)?.let { fv ->
            State.log("⚠ VPN خارجی ($fv) از قبل فعال است؛ خروجی پیش از اتصال از آن است، نه IP واقعی شما — با بالا آمدن RahVPN آن VPN قطع می‌شود؛ برای نتیجهٔ درست اول آن را ببندید")
            val bl = NetWatch.foreignBaseline()
            foreignExitIp = ForeignVpnPlan.splitBaseline(bl?.ip?.takeIf { it.isNotEmpty() }, fv).second
            State.log("خروجی پایهٔ VPN خارجی: ${bl?.loc ?: "؟"}/${bl?.colo ?: "؟"}" + if (foreignExitIp == null) " (سنجیده نشد)" else "")
        }
        // killStale داخل Candidate.race انجام و لاگ می‌شود؛ این‌جا تکرار نمی‌شود
        val region = if (mode == Mode.Psiphon) App.prefs(this).getString("psiphonRegion", "")?.takeIf { it.isNotEmpty() } else null
        if (region != null) State.log("کشور سایفون: ${MainActivity.regionName(region)}")
        val opts = App.methodOpts(this)
        when (mode) {
            Mode.Direct -> State.log("اتصال مستقیم (ByeDPI): شاخه ${Methods.find(Methods.BRANCHES, opts.directBranch).title} • راهبرد ${Methods.find(Methods.DIRECT_STRATEGIES, opts.directStrategy).title}")
            Mode.Hybrid -> State.log("حالت Hybrid: گوگل/یوتیوب از IPهای تمیز لبهٔ گوگل با شکستن TLS (بدون سرور)؛ بقیه برای هر سرویس مسابقهٔ «مستقیم» و WARP — برنده تا پایان این اتصال به خاطر سپرده می‌شود")
            else -> {}
        }
        // v0.11.0: راه خروج دستی هر حالت در لاگ (برای گزارش عیب‌یابی)
        for (sec in Routes.sections(mode)) {
            val o = Methods.find(sec.options, opts.pick(sec.key))
            State.log("${sec.title}: ${o.title}" + if (o.id == "psiphon" || o.id == "race" || o.id == "auto") " • کشور Psiphon: " + (opts.region(sec.regionKey)?.let { MainActivity.regionName(it) } ?: "خودکار") else "")
        }
        var picked: Candidate? = null
        var split = Split.load(this)
        while (true) {
            val raced = Candidate.race(this, mode, region, opts, { State.log(it) }, cancelled)
            if (my != gen) { raced?.dispose(); return }
            if (raced == null || timedOut()) {
                raced?.dispose(); Candidate.freshScan = true
                val msg = if (timedOut()) Err.note(Err.Timeout, "۴ دقیقه")
                    else "[${Err.RaceFailed}] هیچ روشی وصل نشد. لاگ‌ها: ${File(filesDir, "logs").path}"
                // kill switch holder: a failed race under the held TUN retries under it (fast budget, then slow
                // retry in fail()); traffic never opens between attempts. No held TUN = the old fail-to-Off.
                if (holding && autoAttempts < 3) {
                    autoAttempts++; lastAutoAt = System.currentTimeMillis()
                    State.log("$msg — kill switch: TUN مسدود می‌ماند؛ تلاش دوباره تا ۶۰ ثانیه دیگر (تلاش $autoAttempts از ۳)…")
                    State.set(State.S.NoData, "kill switch: تونل نگه داشته شده، داده رد نمی‌کند")
                    foreground("kill switch: ترافیک خارجی بسته است")
                    var waited = 0L
                    while (my == gen && waited < 60_000) { Thread.sleep(1000); waited += 1000 }
                    if (my != gen) return
                    t0 = System.currentTimeMillis()
                    continue
                }
                fail(my, msg); return
            }
            picked = raced
            break
        }
        val winner = picked!!
        split = Split.load(this)
        // P0: TUN prepare outside the monitor — Builder, Iran routes, split apps, Iran-domain load,
        // SplitProxy start and the hev config write are slow (file/asset/socket work) and used to hold
        // synchronized(this) for all of it, so a teardown capture (stop/revoke) queued behind the whole
        // prepare. Only the atomic swap stays under the monitor: generation check + establish() +
        // hev stop/start, so a teardown either captures the new TUN/hev or fences this install by gen.
        var preparedProxy: SplitProxy? = null
        var oldProxyToClose: SplitProxy? = null
        var installError: Exception? = null
        var installCancelled = false
        try {
            if (cancelled()) { winner.dispose(); return }
            State.log("برنده: ${winner.name} (${winner.title}) — راه‌اندازی تونل سراسری…")
            val b = Builder()
                .setSession(getString(R.string.app_name)).setMtu(1500).setBlocking(false)
                .setConfigureIntent(PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE))
            // 0.11.1: فقط IPv4 (TunPlan): IPv6 نه وارد تونل می‌شود نه نشت می‌کند (اندروید خانوادهٔ بدون آدرس در VPN را مسدود می‌کند)
            for ((a, l) in TunPlan.ADDRESSES) b.addAddress(a, l)
            for ((a, l) in TunPlan.ROUTES6) b.addRoute(a, l)
            val irDirect = App.prefs(this).getBoolean("irDirect", true)
            IranRoutes.apply(this, b, irDirect)
            NetWatch.uplink(this)?.let { b.setUnderlyingNetworks(arrayOf(it)) }
            val domainSplit = applySplit(b, split, irDirect, winner.spec.kind == Spec.Kind.Tor) // Tor forces MapDNS + SplitProxy (domain names, not IP literals)
            // با جداسازی سایت‌ها یا ایران‌مستقیم، DNS به MapDNS داخل hev می‌رود تا نام دامنه به پراکسی جلویی برسد
            // (وگرنه .ir و aparat.com/filimo.com فقط با IP مستقیم می‌رفتند و DNS تونلی CDN خارجی می‌داد)
            b.addDnsServer(if (domainSplit) Split.MAPDNS_ADDR else "1.1.1.1")
            if (domainSplit) preparedProxy = SplitProxy(winner.port, split, irDirect, Split.loadIranDomains(this)).start()
            val socksPort = preparedProxy?.port ?: winner.port
            val cfg = File(cacheDir, "hev.yml")
            cfg.writeText("tunnel:\n  mtu: 1500\nsocks5:\n  port: $socksPort\n  address: 127.0.0.1\n  udp: 'udp'\n" +
                (if (domainSplit) Split.hevMapDns() else "") + "misc:\n  task-stack-size: 81920\n  log-level: warn\n")
            synchronized(this) {
                if (cancelled()) installCancelled = true
                else {
                    active = winner
                    // kill switch holder swap: establish() replaces the held TUN; between it and the hev restart the new
                    // TUN blackholes (fail-closed), and the old fd/proxy close only after the new TUN exists. If establish
                    // throws, the held TUN is untouched and keeps blocking (preparedProxy is closed outside below).
                    val oldTun = tun; val oldProxy = proxy
                    val fd = b.establish() ?: throw Exception("مجوز VPN داده نشده")
                    tun = fd
                    if (hevRunning) { try { TProxyService.TProxyStopService() } catch (_: Throwable) { }; hevRunning = false }
                    if (oldTun != null && oldTun !== fd) try { oldTun.close() } catch (_: Exception) { }
                    proxy = preparedProxy; preparedProxy = null   // ownership moves to the service fields (teardown captures it)
                    oldProxyToClose = oldProxy
                    if (!TProxyService.TProxyStartService(cfg.path, fd.fd)) throw Exception("hev-socks5-tunnel اجرا نشد")
                    hevRunning = true
                    android.util.Log.i("RahVPN", "RAH_SPLIT_ACTIVE active=${split.active} only=${split.only} apps=${split.apps.size} domains=${split.domains.size} domainProxy=$domainSplit socks=$socksPort")
                }
            }
        } catch (e: Exception) { installError = e }
        oldProxyToClose?.close()   // heavy socket close outside the monitor (the new proxy is already installed)
        if (installCancelled) { preparedProxy?.close(); winner.dispose(); return }
        if (installError != null) {
            preparedProxy?.close()
            // prepare failed before the swap: winner was never installed as active, dispose it here
            // (swap failures keep active == winner and fail()'s teardown stops it with the TUN)
            if (synchronized(this) { active !== winner }) winner.dispose()
            fail(my, "تونل ساخته نشد: ${installError.message}"); return
        }
        // تصمیم کاربر: «متصل» به‌محض بالا آمدن TUN؛ آزمون داده بعدش اگر رد شد NoData قرمز
        // (تونل بالا می‌ماند و نگهبان با برگشت داده دوباره On می‌کند).
        // Generation check + «On» under the monitor: a teardown capture (gen++ under the same monitor)
        // either happened before (no stale On) or happens after (its Off at the end wins).
        val w = winner
        val stillMine = synchronized(this) {
            if (my != gen) false else {
                State.socksPort = w.port
                State.exitIp = w.trace?.ip; State.exitLoc = w.trace?.loc; State.ping = -1
                State.set(State.S.On, "روش ${w.name} • ${w.tookMs / 1000} ثانیه", w.title, w.name)
                true
            }
        }
        if (!stillMine) return
        foreground("متصل • ${w.title}")
        State.log("بررسی عبور ترافیک از تونل…")
        val t = verifyTunnel(w, my, split)
        if (my != gen) return
        Candidate.freshScan = t == null
        if (t != null) { State.exitIp = t.ip; State.exitLoc = t.loc }
        if (Plan.initialLink(t != null) == Plan.Link.NoData) {
            GhostNet.markDead(w.ghostServerId, "آزمون داده داخل تونل رد شد") // items 5 / 7: the next reconnect takes another Ghostunnel server
            VeiloraNet.markDead(w.veiloraServerKey, "آزمون داده داخل تونل رد شد")
            State.set(State.S.NoData, "وصل، ولی داده رد نمی‌کند — روش ${w.name}", w.title, w.name)
            foreground("وصل، ولی داده رد نمی‌کند • ${w.title}")
            State.log(Err.note(Err.NoSystemTraffic, "روش ${w.name}") + " — تونل بالا می‌ماند؛ نگهبان ادامه می‌دهد")
        } else {
            State.set(State.S.On, "روش ${w.name} • ${w.tookMs / 1000} ثانیه • IP ${t!!.ip} (${t.loc})", w.title, w.name)
        }
        // 0.11.2 telemetry: session start, slow connect (E316)
        TelClient.mode = mode.name; TelClient.session.connected(System.currentTimeMillis() / 1000); TelClient.latency.reset()
        val connectSec = (System.currentTimeMillis() - t0) / 1000.0
        Telemetry.slowConnectCode(connectSec)?.let { TelClient.report(it, null, (connectSec * 1000).toLong()) }
        TelClient.q.flushSoon()
        if (t != null) State.log("متصل: ${w.title} از طریق ${w.name} — خروجی ${t.loc}/${t.colo}" + if (w.outline) (if (w.nat64Active) " (NAT64، دروازهٔ ${w.gateway})" else "") else " warp=${t.warp}")
        if (w.hybrid) State.log("مسیرهای حالت Hybrid " + hybridLine(w))
        android.util.Log.i("RahVPN", "RAH_CONNECTED method=${w.name} ip=${t?.ip} loc=${t?.loc} colo=${t?.colo} warp=${t?.warp}")
        if (t != null) foreground("متصل • ${w.title} • ${t.loc}")
        thread(isDaemon = true) { (application as App).beat() }
        thread(isDaemon = true) { val ms = Latency.measure(w.port); TelClient.latency.sample(ms)?.let { TelClient.report(it, null, -1, ms.toLong()) }; if (my == gen) { State.ping = ms; State.changed(); State.log(if (ms >= 0) "تاخیر از داخل تونل: ${Latency.format(ms)}" else "تاخیر از داخل تونل: جواب نداد") } }
        watchNetwork(my, w)
        // نگهبان (هر ۵ ثانیه، Watchdog ویندوز): ۱) موتور زنده است؟ ۲) درخواست واقعی از تونل برای پینگ و وضعیت.
        // مرگ پایدار داده/موتور خودش دوباره مسابقه می‌دهد (Plan.autoReconnect: حداکثر ۳ تلاش، فاصلهٔ ۶۰ ثانیه)؛
        // کاربر لازم نیست دستی قطع/وصل کند. اتصال سالمِ بالای ۱۰ دقیقه بودجه را تازه می‌کند.
        var dead = 0; var dropNoted = false; var dropAt = 0L; var deadEngine = 0
        var lastBudgetReset = System.currentTimeMillis()
        var lastStats = try { TProxyService.TProxyGetStats() } catch (_: Throwable) { null }
        var idleCycles = 0; var proofFails = 0; var lastRttMs = -1
        var probeSkips = 0; var okCycles = 0; var trafficMoved = false   // speed S2
        val recentOk = ArrayDeque<Boolean>()   // axis4: flap window for Escalation.reconnectStreak
        while (my == gen) {
            Thread.sleep(StabilityPlan.probeIntervalMs(Escalation.watchdogIntervalMs(trafficMoved, dead), App.keepaliveOn(this) && App.keepaliveJitter(this)) { Math.random() }.toLong())
            // Hybrid: موتور WARP بسته‌شده دوباره اجرا می‌شود (اتصال نمی‌افتد؛ تا برگشتن WARP سایت‌ها با مستقیم می‌روند)
            if (w.hybrid) for (n in w.respawnDeadWarps()) State.log(Err.note(Err.HybridWarpDown, "موتور WARP ($n) بسته شده بود؛ دوباره اجرا شد"))
            if (my != gen) return
            // field1 stability: budget refills after every healthy 10 min (was once per connection, then terminal)
            if (dead == 0 && System.currentTimeMillis() - lastBudgetReset > 600_000) { lastBudgetReset = System.currentTimeMillis(); autoAttempts = 0 }
            // field1 stability: in-tunnel proof — SOCKS trace bypasses TUN/hev/SplitProxy and stayed green while
            // the user path was dead. TUN rx traffic must move; after ~30 s idle a system probe is triggered
            // through the TUN and its traffic must move the hev counters (2 failed proofs = no data).
            val statsNow = try { TProxyService.TProxyGetStats() } catch (_: Throwable) { null }
            trafficMoved = Plan.tunTrafficMoved(lastStats, statsNow)
            val trafficAlive = Escalation.trafficProvesAlive(lastStats, statsNow, dead, probeSkips)   // speed S2
            if (trafficMoved) { idleCycles = 0; proofFails = 0 } else idleCycles++
            lastStats = statsNow
            if (idleCycles >= Escalation.PROOF_IDLE_CYCLES && proofFails < 2) {   // axis4: statsNow==null (hev stats blind) also proofs — and fails
                val before = statsNow
                try {
                    val cm = getSystemService(ConnectivityManager::class.java)
                    @Suppress("DEPRECATION")
                    cm.allNetworks.firstOrNull { cm.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true }
                        ?.let { cm.reportNetworkConnectivity(it, false) }
                } catch (_: Exception) { }
                var moved = false; val proofEnd = System.currentTimeMillis() + 3000
                while (my == gen && System.currentTimeMillis() < proofEnd) {
                    Thread.sleep(500)
                    val after = try { TProxyService.TProxyGetStats() } catch (_: Throwable) { null }
                    if (Plan.tunTrafficMoved(before, after)) { moved = true; lastStats = after; break }
                }
                if (moved) { idleCycles = 0; proofFails = 0 } else {
                    proofFails++; idleCycles = 0
                    State.log("نگهبان: ترافیک TUN حرکت نکرد (اثبات $proofFails از ۲) — مسیر کاربر بررسی می‌شود، نه فقط SOCKS موتور")
                }
            }
            val okData = if (trafficAlive) { probeSkips++; Escalation.watchdogDataOk(true, proxy?.alive ?: true, proofFails) }
                else { probeSkips = 0; Escalation.watchdogDataOk(probeTunnel(w, split, Escalation.probeTimeoutMs(lastRttMs)) != null, proxy?.alive ?: true, proofFails) }
            recentOk.addLast(okData); while (recentOk.size > Escalation.WINDOW_CYCLES) recentOk.removeFirst()
            if (my != gen) return
            // قطع فقط با دو بررسی پیاپیِ «موتور مرده + داده رد نمی‌شود»؛ یک نمونهٔ لحظه‌ای اتصال سالم را نمی‌بندد
            deadEngine = Plan.deadEngineStreak(deadEngine, w.engineAlive, okData)
            if (deadEngine >= 2) {
                GhostNet.markDead(w.ghostServerId, "موتور مرد و داده رد نشد")
                VeiloraNet.markDead(w.veiloraServerKey, "موتور مرد و داده رد نشد")
                if (tryAutoReconnect(mode, my, 6, Err.note(Err.EngineDied, w.name))) return
                // kill switch holder: budget spent is not a disconnect — TUN stays blocking, slow retry (fail())
                fail(my, Err.note(Err.EngineDied, w.name)); return
            }
            if (okData) {
                if (State.status == State.S.NoData) {
                    State.set(State.S.On, "روش ${w.name} • IP ${State.exitIp ?: ""} (${State.exitLoc ?: ""})", w.title, w.name)
                    foreground("متصل • ${w.title} • ${State.exitLoc ?: ""}")
                }
                if (dropNoted) {
                    State.log("تونل دوباره داده رد می‌کند ✓ (قطعی حدود ${(System.currentTimeMillis() - dropAt) / 1000} ثانیه)")
                    val stall = (System.currentTimeMillis() - dropAt) / 1000.0 // 0.11.2: E311 with the stall length
                    Telemetry.stallCode(stall)?.let { TelClient.report(it, null, (stall * 1000).toLong()) }
                }
                dead = 0; dropNoted = false
                if (++okCycles % 3 == 1) {   // speed S2: latency burst at most every 3rd ok cycle
                    val ms = Latency.measure(w.port); if (ms > 0) lastRttMs = ms   // axis4: feeds probeTimeoutMs
                    TelClient.latency.sample(ms)?.let { TelClient.report(it, null, -1, ms.toLong()) }
                    if (my == gen) { State.ping = ms; State.changed() }
                }
                continue
            }
            State.ping = -1; State.changed()
            val (streak, link) = Plan.linkAfter(dead, false); dead = streak
            if (link == Plan.Link.NoData && State.status == State.S.On) {
                State.set(State.S.NoData, "وصل، ولی داده رد نمی‌کند — روش ${w.name}", w.title, w.name)
                foreground("وصل، ولی داده رد نمی‌کند • ${w.title}")
            }
            if (dead >= 3 && !dropNoted) {
                dropNoted = true; dropAt = System.currentTimeMillis() - 10_000
                GhostNet.markDead(w.ghostServerId, "E301: تونل داده رد نمی‌کند")
                VeiloraNet.markDead(w.veiloraServerKey, "E301: تونل داده رد نمی‌کند")
                State.log(Err.note(Err.DeadTunnel, "روش ${w.name}") + " — اگر برنگردد، راه خودش دوباره مسابقه می‌دهد")
                DropDiag.start(this, w.port) { State.log(it) }
                // Tor stability, soft E301: fresh circuits (NEWNYM) once per episode, before the reconnect
                // streak (6 fails) can trigger a fresh race; the watchdog probes decide if it healed.
                if (w.spec.kind == Spec.Kind.Tor) w.softTorRecover()
                thread(isDaemon = true) { if (!TelClient.dnsWorks()) TelClient.report(TelCodes.DnsFail, "system resolver via VPN, 3 s") } // 0.11.2: E314
            }
            if (tryAutoReconnect(mode, my, Escalation.reconnectStreak(dead, recentOk.toList()), Err.note(Err.DeadTunnel, "روش ${w.name}"))) return
        }
    }

    /**
     * یک پروب دادهٔ واقعی. خود برنامه از TUN مستثناست (موتورها حلقه نزنند) و bind سوکت
     * به شبکهٔ VPN برایش EPERM می‌دهد (CI 52452382540: هر ۸ روش «متصل» نشدند)، پس fetch
     * مستقیم از شبکهٔ VPN ممکن نیست. اثبات TUN در بررسی اول: trace سالم از SOCKS موتور
     * + hev در حال اجرا + حرکت شمارندهٔ پکت hev (ترافیک برنامه‌های دیگر/پروب سیستمی از
     * TUN گذشته). نگهبان هر ۵ ثانیه: trace SOCKS + زنده بودن hev (شمارنده در سکوت حرکت
     * نمی‌کند). در جداسازی عمدیِ میزبان trace، همان مسیر SOCKS ملاک است.
     */
    private fun probeTunnel(w: Candidate, split: SplitConfig, timeoutMs: Int, statsBefore: LongArray? = null): Trace? {
        val netTrace = !split.active || (!split.only && !split.matches("www.cloudflare.com"))
        if (!hevRunning || !w.engineAlive) return null
        if (try { !TProxyService.TProxyIsRunning() } catch (_: Throwable) { false }) return null
        val px = proxy
        val t = Trace.viaSocks(Plan.verifyTracePort(w.port, px?.port), timeoutMs)
        val accepted = t != null && w.spec.tunAccepted(t.ip, t.loc, t.isWarp, w.trace?.ip, foreignExitIp, w.iranExitAllowed)
        val moved = statsBefore == null ||
            Plan.tunTrafficMoved(statsBefore, try { TProxyService.TProxyGetStats() } catch (_: Throwable) { null })
        return if (Plan.tunProofAccepted(netTrace = netTrace, viaVpnNetwork = moved, traceAccepted = accepted)) t else null
    }

    private fun verifyTunnel(w: Candidate, my: Int, split: SplitConfig): Trace? {
        // Tor post-TUN window 55 s (slow circuits; Windows TunCheck.WindowMs(Tor)); Psiphon 60 s
        val end = System.currentTimeMillis() + if (w.psiphon) 60_000 else if (w.outline || w.spec.kind == Spec.Kind.Tor) 55_000 else 25_000
        val statsBefore = try { TProxyService.TProxyGetStats() } catch (_: Throwable) { null }
        // پروب اعتبارسنجی سیستمی از داخل TUN می‌رود و شمارندهٔ hev را حرکت می‌دهد
        try {
            val cm = getSystemService(ConnectivityManager::class.java)
            @Suppress("DEPRECATION")
            cm.allNetworks.firstOrNull { cm.getNetworkCapabilities(it)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true }
                ?.let { cm.reportNetworkConnectivity(it, false) }
        } catch (_: Exception) { }
        // 0.13.0 owner: overlapping probes (one every second, 8 s each, first accepted wins), not one 8 s probe + 1.5 s pause at a time
        val t = Plan.firstSuccess(end - System.currentTimeMillis(), alive = { my == gen }) { probeTunnel(w, split, 8000, statsBefore) }
        if (t != null && my == gen) {
            android.util.Log.i("RahVPN", "RAH_VERIFY ip=${t.ip} winnerIp=${w.trace?.ip} loc=${t.loc} warp=${t.warp}")
            State.log("تونل تأیید شد (trace سالم + ترافیک واقعی از TUN)")
            return t
        }
        State.log("آزمون عبور داده از TUN جواب نداد؛ وضعیت NoData قرمز می‌شود")
        return null
    }

    /**
     * جداسازی برنامه‌ها روی Builder. خود برنامه (و پروسه‌های موتور با همان UID) همیشه بیرون از تونل می‌ماند تا موتور حلقه نزند:
     *  - bypass: addDisallowedApplication(خودم + انتخاب‌شده‌ها)
     *  - only: addAllowedApplication(انتخاب‌شده‌ها) — خودم در فهرست نیست پس خودکار بیرون است.
     * خروجی: آیا جداسازی سایت‌ها (MapDNS + SplitProxy) لازم است.
     */
    private fun applySplit(b: Builder, s: SplitConfig, irDirect: Boolean, tor: Boolean = false): Boolean {
        if (!s.active) { b.addDisallowedApplication(packageName); return Split.domainProxyNeeded(false, 0, 0, irDirect, tor) }
        var allowed = 0
        if (s.only && s.apps.isNotEmpty()) {
            for (p in s.apps) if (p != packageName) try { b.addAllowedApplication(p); allowed++ } catch (e: Exception) { State.log("جداسازی: برنامهٔ $p نصب نیست؛ رد شد") }
        }
        if (allowed == 0) {
            b.addDisallowedApplication(packageName)
            if (!s.only) for (p in s.apps) if (p != packageName) try { b.addDisallowedApplication(p) } catch (e: Exception) { State.log("جداسازی: برنامهٔ $p نصب نیست؛ رد شد") }
        }
        // در حالت only با برنامهٔ انتخاب‌شده، فقط ترافیک همان برنامه‌ها وارد VPN می‌شود و فهرست سایت‌ها روی اندروید اعمال نمی‌شود
        val dom = Split.domainProxyNeeded(true, allowed, s.domains.size, irDirect, tor)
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
    private fun watchNetwork(my: Int, w: Candidate) {
        val cm = getSystemService(ConnectivityManager::class.java)
        val req = android.net.NetworkRequest.Builder().addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build()
        val cb = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(n: android.net.Network) {
                if (my != gen) return
                try { setUnderlyingNetworks(arrayOf(n)) } catch (_: Exception) { }
                State.log("شبکه وصل شد (${NetWatch.uplinkName(this@RahVpnService) ?: "?"})")
            }
            override fun onLost(n: android.net.Network) {
                if (my != gen || NetWatch.uplink(this@RahVpnService) != null) return
                State.log(Err.note(Err.NetLost, "روش ${w.name}") + " — تونل دست‌نخورده ماند؛ اگر بعد از برگشت شبکه کار نکرد، «قطع» و بعد «اتصال» را بزنید")
            }
        }
        try { cm.registerNetworkCallback(req, cb); netCb = cb } catch (_: Exception) { }
    }
    private var netCb: ConnectivityManager.NetworkCallback? = null

    /**
     * اتصال دوبارهٔ خودکار نگهبان از همان مسیر اتصال موجود (ACTION_RECONNECT = teardown + مسابقهٔ تازه)،
     * با نگهبان Plan.autoReconnect. true یعنی نسل تازه شروع شد و حلقهٔ نگهبان باید تمام شود.
     */
    private fun tryAutoReconnect(mode: Mode, my: Int, deadStreak: Int, why: String): Boolean {
        if (my != gen || !userWanted) return false
        val now = System.currentTimeMillis()
        val since = if (lastAutoAt == 0L) Long.MAX_VALUE / 2 else now - lastAutoAt
        // kill switch holder: after the fast budget, one slow retry every HOLD_RETRY_MS under the held TUN
        if (!KillSwitchPlan.retryDue(deadStreak, autoAttempts, since)) return false
        autoAttempts = KillSwitchPlan.nextAttempts(autoAttempts, since); lastAutoAt = now
        Candidate.freshScan = true   // axis4: the winner just died — do not quick-reconnect to the same endpoint
        State.log("$why — اتصال دوبارهٔ خودکار زیر TUN نگه‌داشته‌شده (تلاش $autoAttempts از ۳)…")
        reconnect(this, mode)
        return true
    }

    private fun fail(my: Int, msg: String) {
        if (my != gen) return
        State.log("خطا: $msg")
        State.error = if (msg.length > 90) msg.substring(0, 90) + "…" else msg
        // kill switch holder: with a TUN up the failure stays fail-closed (NoData, foreign closed, Iran direct)
        // and a slow retry races again under the held TUN; only the user stop opens traffic. No TUN = old Off path.
        if (KillSwitchPlan.afterFail(KillSwitchPlan.hold(tun != null, userWanted)) == KillSwitchPlan.AfterFail.KeepHolding) {
            State.set(State.S.NoData, "kill switch: تونل نگه داشته شده، داده رد نمی‌کند")
            foreground("kill switch: ترافیک خارجی بسته است")
            State.log("kill switch: TUN مسدود می‌ماند (ترافیک خارجی بسته، ایران مستقیم)؛ تلاش خودکار بعدی تا ${KillSwitchPlan.HOLD_RETRY_MS / 60000} دقیقه دیگر — برای باز شدن اینترنت «قطع» را بزنید")
            val mode = Plan.effectiveMode(Mode.values().getOrElse(App.savedMode(this)) { Mode.Auto })
            thread(isDaemon = true, name = "killswitch-retry") {
                var waited = 0L
                while (my == gen && userWanted && waited < KillSwitchPlan.HOLD_RETRY_MS) { Thread.sleep(1000); waited += 1000 }
                if (my == gen && userWanted && tun != null) { autoAttempts = 0; lastAutoAt = 0; reconnect(this, mode) }
            }
            return
        }
        userWanted = false
        // expectedGen fence: if a newer lifecycle intent already tore this generation down (or started
        // the next one), this stale fail must not tear down / stop the new connection
        if (!teardown(null, expectedGen = my)) return
        postLife { // fail-off: ordered with lifecycle intents; a queued CONNECT (gen moved on) wins over this Off/stop
            if (gen == my + 1) { State.set(State.S.Off, "وصل نشد"); stopForegroundCompat(); stopSelf() }
        }
    }

    /** What one teardown captured under the monitor; the heavy closing runs outside it. */
    private class TeardownCap(val cb: ConnectivityManager.NetworkCallback?, val hev: Boolean,
                              val proxy: SplitProxy?, val tun: ParcelFileDescriptor?,
                              val active: Candidate?, val wanted: Boolean)

    /**
     * keepTun (kill switch holder): the TUN, hev and SplitProxy stay up blocking (foreign → the dead engine,
     * Iran direct) while the old candidate/engines are cleaned for the next race under it. Full teardown
     * (user stop / revoke / destroy) is the only path that opens traffic.
     * P0: capture-under-monitor, heavy-outside — gen++ and field capture/nulling are atomic under
     * synchronized(this) (so a TUN install either lands before the capture and is closed here, or sees
     * the new generation and never installs), while hev stop / proxy+TUN close / stopGracefully /
     * killStale run outside the monitor so they block neither main nor a TUN prepare. teardownLock
     * serializes whole teardowns against each other. expectedGen != null fences a stale fail():
     * returns false (nothing touched) if that generation is already gone.
     */
    private fun teardown(msg: String?, why: String = "teardown", keepTun: Boolean = false, expectedGen: Int? = null): Boolean {
        teardownLock.withLock {
            val cap = synchronized(this) {
                if (expectedGen != null && expectedGen != gen) return false
                gen++
                val c = TeardownCap(netCb, if (keepTun) false else hevRunning,
                    if (keepTun) null else proxy, if (keepTun) null else tun, active, userWanted)
                netCb = null; active = null
                if (!keepTun) { hevRunning = false; proxy = null; tun = null }
                State.socksPort = null; State.ping = -1; State.exitIp = null; State.exitLoc = null; foreignExitIp = null
                c
            }
            if (!keepTun) {
                val nowS = System.currentTimeMillis() / 1000; val up = TelClient.session.connectedFor(nowS)
                TelClient.session.ended(cap.wanted, nowS)?.let { TelClient.report(it, why, if (up >= 0) up * 1000 else -1) }
            }
            cap.cb?.let { try { getSystemService(ConnectivityManager::class.java).unregisterNetworkCallback(it) } catch (_: Exception) { } }
            if (!keepTun) {
                if (cap.hev) try { TProxyService.TProxyStopService() } catch (_: Throwable) { }
                cap.proxy?.close()
                try { cap.tun?.close() } catch (_: Exception) { }
            }
            cap.active?.stopGracefully()
            // هر موتور جامانده (حتی از نسل قبلی که هنوز در مسابقه بود) — تا اتصال دوباره پورت/پوشهٔ قفل‌شده نبیند
            val n = Candidate.killStale(this)
            android.util.Log.i("RahVPN", "RAH_TEARDOWN stale_killed=$n")
            if (msg != null) {
                // پیام کددار (مثلاً E303) در خط قرمز می‌آید؛ زیر وضعیت فقط «قطع شد»
                if (msg.startsWith("[E")) { State.error = if (msg.length > 90) msg.substring(0, 90) + "…" else msg; State.set(State.S.Off, "قطع شد") } else State.set(State.S.Off, msg)
                State.log(msg)
            }
            return true
        }
    }

    /** وضعیت مسیرهای موتور Hybrid برای لاگ. */
    private fun hybridLine(c: Candidate): String {
        val st = OutlineStats.get(c.helperPort, 3000) ?: c.hybridStats ?: return "(وضعیت موتور خوانده نشد)"
        fun b(v: Int) = if (v < 0) "?" else if (v == 1) "✓" else "✗"
        return "(مستقیم ${b(st.hDirect)}، WARP ${b(st.hWarp)}، IP تمیز گوگل ${if (st.hGoogle < 0) "?" else st.hGoogle.toString()}، سرویس‌های به‌خاطرسپرده ${if (st.mem < 0) "?" else st.mem.toString()}" +
            (if (st.wins.isEmpty()) "" else "، برنده‌ها ${st.wins}") + ")"
    }

    // 0.11.2: another VPN took over / the system destroyed the service while connected → E310 (no error code otherwise)
    // P0: both run on main — the heavy teardown queues on life, never on main
    override fun onRevoke() {
        userWanted = false
        postLife { // revoke
            teardown("قطع شد (مجوز VPN گرفته شد)", "revoked"); userWanted = false; stopForegroundCompat(); stopSelf()
        }
    }
    override fun onDestroy() {
        userWanted = false
        // always teardown (even mid-race with no TUN/active yet): gen++ fences the connect thread so it
        // can never establish a TUN on a destroyed service; killStale clears its engines
        postLife { // destroy
            teardown(if (tun != null || active != null) "قطع شد" else null, "service destroyed"); userWanted = false
        }
        life.shutdown()   // queued tasks still run; a later postLife falls back to running its teardown directly
        super.onDestroy()
    }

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
        const val EXTRA_MODE = "mode"
        /** بودجهٔ اتصال دوبارهٔ خودکار نگهبان؛ با اتصال/قطع دستی کاربر صفر می‌شود و بین نسل‌ها می‌ماند. */
        @Volatile var autoAttempts = 0
        @Volatile var lastAutoAt = 0L

        private fun send(c: Context, action: String, mode: Mode? = null) {
            val i = Intent(c, RahVpnService::class.java).setAction(action)
            if (mode != null) i.putExtra(EXTRA_MODE, mode.ordinal)
            if (Build.VERSION.SDK_INT >= 26 && action != ACTION_STOP) c.startForegroundService(i) else c.startService(i)
        }
        fun start(c: Context, mode: Mode) = send(c, ACTION_CONNECT, mode)
        fun reconnect(c: Context, mode: Mode? = null) = send(c, ACTION_RECONNECT, mode)
        fun stop(c: Context) { if (State.status != State.S.Off) send(c, ACTION_STOP) }
    }
}
