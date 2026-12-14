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
    @Volatile private var gen = 0   // هر اتصال/قطع یک نسل جدید؛ کارهای نسل قبلی لغو می‌شوند

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        when (intent?.action) {
            ACTION_STOP -> { teardown("قطع شد"); stopForegroundCompat(); stopSelf(); return START_NOT_STICKY }
            ACTION_CONNECT, ACTION_RECONNECT -> {
                foreground("در حال اتصال…")
                val mode = Mode.values().getOrElse(intent.getIntExtra(EXTRA_MODE, App.prefs(this).getInt("mode", 0))) { Mode.Auto }
                teardown(null)
                val my = ++gen
                thread(name = "connect") { connect(mode, my) }
            }
        }
        return START_NOT_STICKY
    }

    private fun connect(mode: Mode, my: Int) {
        val cancelled = { my != gen }
        State.set(State.S.Connecting, "همهٔ روش‌ها هم‌زمان امتحان می‌شوند…")
        Candidate.killStale(this)
        val region = if (mode == Mode.Psiphon) App.prefs(this).getString("psiphonRegion", "")?.takeIf { it.isNotEmpty() } else null
        if (region != null) State.log("کشور سایفون: ${MainActivity.regionName(region)}")
        val w = Candidate.race(this, mode, region, { State.log(it) }, cancelled)
        if (cancelled()) { w?.dispose(); return }
        if (w == null) { fail(my, "هیچ روشی وصل نشد. لاگ‌ها: ${File(filesDir, "logs").path}"); return }
        val split = Split.load(this)
        synchronized(this) {
            if (cancelled()) { w.dispose(); return }
            active = w
            State.log("برنده: ${w.name} (${w.title}) — راه‌اندازی تونل سراسری…")
            try {
                val b = Builder()
                    .setSession(getString(R.string.app_name)).setMtu(1500).setBlocking(false)
                    .addAddress("172.19.0.1", 30).addAddress("fdfe:dcba:9876::1", 126)
                    .addRoute("0.0.0.0", 0).addRoute("::", 0)   // IPv6 هم وارد تونل می‌شود تا IP ایرانی نشت نکند
                    .setConfigureIntent(PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE))
                val domainSplit = applySplit(b, split)
                // با جداسازی سایت‌ها، DNS به MapDNS داخل hev می‌رود تا نام دامنه به پراکسی جلویی برسد
                b.addDnsServer(if (domainSplit) Split.MAPDNS_ADDR else "1.1.1.1")
                val fd = b.establish() ?: throw Exception("مجوز VPN داده نشده")
                tun = fd
                var socksPort = w.port
                if (domainSplit) { val p = SplitProxy(w.port, split).start(); proxy = p; socksPort = p.port }
                val cfg = File(cacheDir, "hev.yml")
                cfg.writeText("tunnel:\n  mtu: 1500\nsocks5:\n  port: $socksPort\n  address: 127.0.0.1\n  udp: 'udp'\n" +
                    (if (domainSplit) Split.hevMapDns() else "") + "misc:\n  task-stack-size: 81920\n  log-level: warn\n")
                if (!TProxyService.TProxyStartService(cfg.path, fd.fd)) throw Exception("hev-socks5-tunnel اجرا نشد")
                hevRunning = true
                android.util.Log.i("RahVPN", "RAH_SPLIT_ACTIVE active=${split.active} only=${split.only} apps=${split.apps.size} domains=${split.domains.size} domainProxy=$domainSplit socks=$socksPort")
            } catch (e: Exception) { fail(my, "تونل ساخته نشد: ${e.message}"); return }
        }
        // تا وقتی ترافیک واقعاً از تونل نرود «متصل» اعلام نمی‌شود (جلوگیری از نشتی)
        State.log("بررسی عبور ترافیک از تونل…")
        val t = verifyTunnel(w, my, split)
        if (my != gen) return
        if (t == null) { fail(my, "ترافیک از تونل عبور نکرد"); return }
        State.socksPort = w.port
        State.set(State.S.On, "روش ${w.name} • ${w.tookMs / 1000} ثانیه • IP ${t?.ip} (${t?.loc})", w.title, w.name)
        State.log("متصل: ${w.title} از طریق ${w.name} — خروجی ${t?.loc}/${t?.colo} warp=${t?.warp}")
        android.util.Log.i("RahVPN", "RAH_CONNECTED method=${w.name} ip=${t?.ip} loc=${t?.loc} colo=${t?.colo} warp=${t?.warp}")
        foreground("متصل • ${w.title} • ${t?.loc ?: ""}")
        thread(isDaemon = true) { (application as App).beat() }
        // نگهبان: اگر موتور برنده بسته شد، تونل بسته و «قطع» نشان داده می‌شود؛ اتصال دوبارهٔ خودکار حذف شده (کاربر خودش «اتصال» را می‌زند)
        while (my == gen) {
            Thread.sleep(3000)
            if (my == gen && w.exited) {
                synchronized(this) { if (my != gen) return; teardown("اتصال افتاد؛ برای اتصال دوباره «اتصال» را بزنید") }
                stopForegroundCompat(); stopSelf(); return
            }
        }
    }

    /**
     * trace مستقیم از داخل شبکهٔ VPN؛ باید IP آن با IP برندهٔ مسابقه یکی باشد (یا برای روش غیر Psiphon، warp=on).
     * برنامه خودش از VPN مستثناست (تا aether حلقه نزند)، پس اگر اندروید اجازهٔ bind به شبکهٔ VPN ندهد (EPERM)،
     * بالا بودن شبکهٔ VPN + hev و یک trace تازه از همان SOCKSی که hev به آن وصل است ملاک است.
     */
    private fun verifyTunnel(w: Candidate, my: Int, split: SplitConfig): Trace? {
        // در حالت «فقط موارد انتخاب‌شده» (یا اگر خود cloudflare.com مستقیم باشد) trace از شبکهٔ VPN ممکن است عمداً مستقیم برود؛
        // پس فقط مسیر SOCKS موتور (همانی که hev/پراکسی جلویی به آن وصل است) ملاک است.
        val netTrace = !split.active || (!split.only && !split.matches("www.cloudflare.com"))
        val cm = getSystemService(ConnectivityManager::class.java)
        val end = System.currentTimeMillis() + if (w.psiphon) 60_000 else 25_000   // Psiphon بعد از عوض شدن مسیرها دوباره وصل می‌شود
        var last: Trace? = null
        // v0.11.0: Outline بدون NAT64 همان IP کاربر را دارد؛ عبور ترافیک از موتور با شمارندهٔ اتصال‌هایش ثابت می‌شود
        val oc0 = if (w.outline) OutlineStats.get(w.port)?.conns ?: -1L else 0L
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
            if (t == null && (vpn != null || !netTrace) && hevRunning && !w.exited) {
                // با پراکسی جلویی (حالت bypass) trace از همان پراکسی می‌گذرد تا مسیر hev → پراکسی → موتور هم سنجیده شود
                val px = proxy; val viaProxy = px != null && netTrace
                t = Trace.viaSocks(if (viaProxy) px!!.port else w.port, 8000)
                if (t != null) how = "VPN up + hev running + SOCKS trace" + (if (viaProxy) " via split proxy" else "") + " (app excluded from VPN)"
            }
            last = t
            val okOutline = !w.outline || (t != null && t.ip == w.trace?.ip && (OutlineStats.get(w.port)?.conns ?: -1L) > oc0)
            if (t != null && okOutline && (t.ip == w.trace?.ip || (!w.psiphon && !w.outline && t.isWarp)) && !(w.foreign && t.loc.equals("IR", true))) {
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

    private fun fail(my: Int, msg: String) {
        if (my != gen) return
        State.log("خطا: $msg")
        teardown(null)
        State.set(State.S.Off, "وصل نشد")
        stopForegroundCompat(); stopSelf()
    }

    @Synchronized private fun teardown(msg: String?) {
        gen++
        State.socksPort = null
        if (hevRunning) { try { TProxyService.TProxyStopService() } catch (_: Throwable) { }; hevRunning = false }
        proxy?.close(); proxy = null
        try { tun?.close() } catch (_: Exception) { }
        tun = null
        active?.dispose(); active = null
        // هر موتور جامانده (حتی از نسل قبلی که هنوز در مسابقه بود) — تا اتصال دوباره پورت/پوشهٔ قفل‌شده نبیند
        val n = Candidate.killStale(this)
        android.util.Log.i("RahVPN", "RAH_TEARDOWN stale_killed=$n")
        if (msg != null) { State.set(State.S.Off, msg); State.log(msg) }
    }

    override fun onRevoke() { teardown("قطع شد (مجوز VPN گرفته شد)"); stopForegroundCompat(); stopSelf() }
    override fun onDestroy() { if (tun != null || active != null) teardown("قطع شد"); super.onDestroy() }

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
