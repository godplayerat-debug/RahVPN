package com.rahvpn.app

import android.app.Application
import android.content.Context
import android.os.Handler
import android.os.Looper
import android.util.Log
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.UUID
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/** 0.11.2: from build.gradle (was a hand-written constant that drifted: "0.11.0" in the 0.11.1 build). */
val VERSION: String = BuildConfig.VERSION_NAME
const val TELEGRAM = "https://t.me/rahvpnconnect"

/** وضعیت مشترک بین سرویس VPN و صفحه (یک پروسه). */
object State {
    enum class S { Off, Connecting, On, NoData, NoNetwork }
    @Volatile var status = S.Off
    @Volatile var title = ""        // عنوان روش برنده
    @Volatile var winner: String? = null
    @Volatile var socksPort: Int? = null
    @Volatile var info = "روی دکمه بزنید"
    @Volatile var remote: Remote.Info? = null
    /** آخرین خطای اتصال (با کد Exxx) برای خط قرمز صفحهٔ اصلی؛ null = بدون خطا */
    @Volatile var error: String? = null
    /** تاخیر از داخل تونل (ms؛ ‎-1 = نامعلوم)، IP و کشور خروجی */
    @Volatile var ping = -1
    @Volatile var exitIp: String? = null
    @Volatile var exitLoc: String? = null
    /** v0.10.6: اعلان‌ها (آخرین فهرست خوانده‌شده از configs.json؛ اگر اینترنت نبود فهرست قبلی می‌ماند) */
    @Volatile var notes: List<Remote.Note> = emptyList()
    @Volatile var notesFromTest = false   // قلاب تست CI فهرست را گذاشته؛ چک گیت‌هاب آن را عوض نمی‌کند
    val logs = ArrayList<String>()
    private val main = Handler(Looper.getMainLooper())
    private val listeners = LinkedHashSet<() -> Unit>()

    fun listen(l: () -> Unit) { listeners.add(l) }
    fun unlisten(l: () -> Unit) { listeners.remove(l) }
    fun changed() = main.post { listeners.toList().forEach { it() } }

    fun log(m: String) {
        Log.i("RahVPN", m)
        synchronized(logs) {
            logs.add(SimpleDateFormat("HH:mm:ss", Locale.US).format(Date()) + "  " + m)
            if (logs.size > 200) logs.removeAt(0)
        }
        try { Err.logDir?.let { d -> d.mkdirs(); java.io.File(d, "app.log").appendText(SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.US).format(Date()) + "  " + m + "\n") } } catch (_: Exception) { }
        changed()
    }

    fun set(s: S, info: String, title: String = "", winner: String? = null) {
        status = s; this.info = info; this.title = title; this.winner = winner; changed()
    }
}

/** هر ورود + هر ۱ ساعت چک گیت‌هاب، هر ۱۰ دقیقه heartbeat (همان Remote.cs). */
class App : Application() {
    private val bg = Executors.newSingleThreadScheduledExecutor()

    override fun onCreate() {
        super.onCreate()
        // «مرورگرها»: the :browser process must not run main-process init — killStale would kill the main
        // connection's engines (same uid) and telemetry/heartbeat belong to the main process only.
        if (processName().endsWith(":browser")) return
        Err.logDir = java.io.File(filesDir, "logs").apply { val f = java.io.File(this, "app.log"); if (f.length() > 1_000_000) f.delete() }
        // 0.11.2: every error code → telemetry queue (TelClient → /api/v2/events, batched, deduped, offline file); crash handler
        TelClient.init(this)
        Err.reporter = { code, detail -> TelClient.mode = MainActivity.MODES.getOrElse(savedMode(this)) { "" }; TelClient.report(code, detail) }
        // موتورهای جامانده از اجرای قبلی (کرش/بستن اجباری): پروسهٔ تازهٔ برنامه یعنی هیچ تونلی زنده نیست
        bg.execute { val k = Candidate.killStale(this); if (k > 0) State.log(Err.note(Err.StraysKilled, "$k پردازش (بعد از کرش قبلی)")) }
        bg.scheduleWithFixedDelay({ checkRemote() }, 0, 1, TimeUnit.HOURS)
        bg.scheduleWithFixedDelay({ beat() }, 5, 600, TimeUnit.SECONDS)
        bg.scheduleWithFixedDelay({ try { TelClient.tick(State.remote?.workerUrl ?: Remote.DEFAULT_WORKER) } catch (_: Exception) { } }, 20, 60, TimeUnit.SECONDS)
    }

    private fun processName(): String = try {
        if (android.os.Build.VERSION.SDK_INT >= 28) android.app.Application.getProcessName()
        else java.io.File("/proc/self/cmdline").readText().trim('\u0000', ' ', '\n')
    } catch (_: Exception) { "" }

    fun beat() = try {
        Remote.heartbeat(State.remote?.workerUrl ?: Remote.DEFAULT_WORKER, clientId(this), State.status == State.S.On, State.winner)
    } catch (e: Exception) { Log.w("RahVPN", "heartbeat: $e") }

    private fun checkRemote() {
        try {
            val r = Remote.check(); State.remote = r
            if (r.manifestOk && !State.notesFromTest) State.notes = r.notes
            if (Remote.isNewer(r.latest) && !seen(this, "v" + r.latest)) State.log("نسخهٔ جدید ${r.latest}: ${r.changelog?.lineSequence()?.firstOrNull() ?: ""}")
            if (r.cmdId != null && !seen(this, "c:" + r.cmdId)) {
                State.log("دستور از سرور: ${r.cmdAction}")
                when (r.cmdAction) {
                    "disconnect" -> RahVpnService.stop(this)
                    "reconnect" -> if (State.status != State.S.Off) RahVpnService.reconnect(this)
                    "message" -> r.pendingMessage = r.cmdMsg
                }
            }
            if (r.deprecated) RahVpnService.stop(this)
            // 0.11.2a: in-app update offer (RahVPN repo, android-v releases, APK for this device's ABIs)
            if (!Updater.busy) try { Updater.check(); Updater.offer?.let { if (!seen(this, "u" + it.release.version)) State.log("به‌روزرسانی ${it.release.version} آماده است (${it.asset.name})") } } catch (_: Exception) { }
            State.changed()
        } catch (e: Exception) { Log.w("RahVPN", "remote: $e") }
    }

    companion object {
        fun prefs(c: Context) = c.getSharedPreferences("rah", Context.MODE_PRIVATE)
        // MLM stability settings (main settings, all methods/routes)
        fun stabilityScan(c: Context) = StabilityPlan.scan(try { prefs(c).getString("stability.scan", null) } catch (_: Exception) { null }).id
        fun stabilityObf(c: Context) = StabilityPlan.obf(try { prefs(c).getString("stability.obf", null) } catch (_: Exception) { null }).id
        fun stabilityRetry(c: Context) = prefs(c).getBoolean("stability.retry", true)
        fun keepaliveOn(c: Context) = prefs(c).getBoolean("stability.keepalive", true)
        fun keepaliveFrom(c: Context) = StabilityPlan.clampFixed(prefs(c).getInt("stability.keepaliveFrom", StabilityPlan.JITTER_MIN_SEC))
        fun keepaliveTo(c: Context) = StabilityPlan.clampFixed(prefs(c).getInt("stability.keepaliveTo", StabilityPlan.JITTER_MAX_SEC))
        fun keepaliveJitter(c: Context) = keepaliveFrom(c) < keepaliveTo(c)
        fun engineKeepalive(c: Context) = StabilityPlan.engineFixedSeconds(keepaliveOn(c), keepaliveFrom(c), keepaliveTo(c))
        /** اولویت دستی (smartai.priority): پیش‌فرض هوش مصنوعی؛ کاربر می‌تواند کانفیگ رایگان یا بدون مزیت را انتخاب کند. */
        fun smartAiPriority(c: Context) = SmartAiPlan.normalizePriority(
            try { prefs(c).getString(SmartAiPlan.PRIORITY_KEY, null) } catch (_: Exception) { null })
        /** سبک خودکار (auto.style): current پیش‌فرض، best = بهترین واقعی بدون تقلب. */
        fun autoStyle(c: Context) = Plan.normalizeAutoStyle(
            try { prefs(c).getString(Plan.AUTO_STYLE_KEY, null) } catch (_: Exception) { null })
        /** Stored mode index, migrated once from the pre-Outline-removal numbering (Plan.migrateModeIndex; old Outline -> Auto). */
        fun savedMode(c: Context): Int {
            val p = prefs(c)
            val cur = try { p.getInt("mode", 0) } catch (_: Exception) { 0 }
            if (p.getBoolean("modeNoOutline", false)) {
                // Veilora deferred / out-of-range saved index -> Auto; SmartAi (last, appended) stays valid
                val v = Plan.validModeIndex(cur)
                if (v != cur) p.edit().putInt("mode", v).apply()
                return v
            }
            val m = Plan.validModeIndex(Plan.migrateModeIndex(cur))
            p.edit().putInt("mode", m).putBoolean("modeNoOutline", true).apply()
            return m
        }
        /** تنظیمات اتصال مستقیم (methods.txt ویندوز). */
        fun methodOpts(c: Context): MethodOpts {
            val p = prefs(c)
            // تنظیمات خراب/قدیمی با نوع اشتباه نباید ساخت بخش روش را کرش کند (ClassCastException)
            fun str(k: String): String? = try { p.getString(k, null) } catch (_: Exception) { null }
            return MethodOpts(Methods.find(Methods.BRANCHES, str("direct.branch")).id,
                Methods.find(Methods.DIRECT_STRATEGIES, str("direct.strategy")).id,
                Routes.ALL.flatMap { s -> listOfNotNull(s.key, s.regionKey) }.distinct().mapNotNull { k -> str(k)?.let { k to it } }.toMap(),
                smartAiPriority(c), autoStyle(c))
        }
        fun saveMethodOpts(c: Context, o: MethodOpts) {
            // old Outline keys (outline.branch/tls/dns/region) are dropped on the next save
            prefs(c).edit().putString("direct.branch", o.directBranch).putString("direct.strategy", o.directStrategy)
                .remove("outline.branch").remove("outline.tls").remove("outline.dns").remove("outline.region")
                .apply { o.route.forEach { (k, v) -> if (k != "direct.branch") putString(k, v) } }.apply()
        }
        fun clientId(c: Context): String {
            val p = prefs(c); p.getString("clientId", null)?.let { return it }
            val id = UUID.randomUUID().toString().replace("-", ""); p.edit().putString("clientId", id).apply(); return id
        }
        /** v0.10.6: آیا این کلید (اعلان) خوانده شده؟ (بدون علامت زدن) */
        fun isSeen(c: Context, key: String) = key in (try { prefs(c).getStringSet("seen", emptySet()) } catch (_: Exception) { null } ?: emptySet())
        /** علامت «خوانده شد» برای چند کلید با هم (باز کردن فهرست اعلان‌ها) */
        fun markSeen(c: Context, keys: Collection<String>) {
            val p = prefs(c); val s = p.getStringSet("seen", emptySet())!!
            if (!s.containsAll(keys)) p.edit().putStringSet("seen", HashSet(s) + keys).commit()
        }
        /** هر اعلان/دستور فقط یک بار (بین اجراها هم) نمایش/اجرا می‌شود. */
        fun seen(c: Context, key: String): Boolean {
            val p = prefs(c); val s = p.getStringSet("seen", emptySet())!!
            if (key in s) return true
            p.edit().putStringSet("seen", s + key).apply(); return false
        }
    }
}
