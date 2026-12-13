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

const val VERSION = "0.10.5"
const val TELEGRAM = "https://t.me/rahvpnconnect"

/** وضعیت مشترک بین سرویس VPN و صفحه (یک پروسه). */
object State {
    enum class S { Off, Connecting, On }
    @Volatile var status = S.Off
    @Volatile var title = ""        // عنوان روش برنده
    @Volatile var winner: String? = null
    @Volatile var socksPort: Int? = null
    @Volatile var info = "روی دکمه بزنید"
    @Volatile var remote: Remote.Info? = null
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
        bg.scheduleWithFixedDelay({ checkRemote() }, 0, 1, TimeUnit.HOURS)
        bg.scheduleWithFixedDelay({ beat() }, 5, 600, TimeUnit.SECONDS)
    }

    fun beat() = try {
        Remote.heartbeat(State.remote?.workerUrl ?: Remote.DEFAULT_WORKER, clientId(this), State.status == State.S.On, State.winner)
    } catch (e: Exception) { Log.w("RahVPN", "heartbeat: $e") }

    private fun checkRemote() {
        try {
            val r = Remote.check(); State.remote = r
            if (r.cmdId != null && !seen(this, "c:" + r.cmdId)) {
                State.log("دستور از سرور: ${r.cmdAction}")
                when (r.cmdAction) {
                    "disconnect" -> RahVpnService.stop(this)
                    "reconnect" -> if (State.status != State.S.Off) RahVpnService.reconnect(this)
                    "message" -> r.pendingMessage = r.cmdMsg
                }
            }
            if (r.deprecated) RahVpnService.stop(this)
            State.changed()
        } catch (e: Exception) { Log.w("RahVPN", "remote: $e") }
    }

    companion object {
        fun prefs(c: Context) = c.getSharedPreferences("rah", Context.MODE_PRIVATE)
        fun clientId(c: Context): String {
            val p = prefs(c); p.getString("clientId", null)?.let { return it }
            val id = UUID.randomUUID().toString().replace("-", ""); p.edit().putString("clientId", id).apply(); return id
        }
        /** هر اعلان/دستور فقط یک بار (بین اجراها هم) نمایش/اجرا می‌شود. */
        fun seen(c: Context, key: String): Boolean {
            val p = prefs(c); val s = p.getStringSet("seen", emptySet())!!
            if (key in s) return true
            p.edit().putStringSet("seen", s + key).apply(); return false
        }
    }
}
