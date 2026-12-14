package com.rahvpn.app

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.content.Intent
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.Typeface
import android.graphics.drawable.ColorDrawable
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.net.VpnService
import android.os.Build
import android.os.Bundle
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.AdapterView
import android.widget.ArrayAdapter
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Spinner
import android.widget.TextView

class MainActivity : Activity() {
    companion object {
        val BG = Color.rgb(15, 23, 42); val CARD = Color.rgb(30, 41, 59); val FG = Color.rgb(226, 232, 240); val DIM = Color.rgb(148, 163, 184)
        val GREEN = Color.rgb(34, 197, 94); val RED = Color.rgb(239, 68, 68); val AMBER = Color.rgb(245, 158, 11); val BLUE = Color.rgb(59, 130, 246)
        val MODES = arrayOf("خودکار (اولویت با خروجی غیرایرانی)", "اتصال با NAT64 (نیاز به IPv6)", "WireGuard (سریع)", "MASQUE (پایدار)", "Psiphon", "Outline (عبور از فیلتر DNS/SNI)")
        /** کشورهای خروجی Psiphon (همان فهرست MainForm.cs)؛ کد خالی = خودکار */
        val REGIONS = arrayOf(
            "" to "کشور: خودکار", "DE" to "آلمان", "NL" to "هلند", "GB" to "انگلستان", "FR" to "فرانسه", "US" to "آمریکا", "CA" to "کانادا",
            "SE" to "سوئد", "FI" to "فنلاند", "NO" to "نروژ", "DK" to "دانمارک", "CH" to "سوئیس", "AT" to "اتریش", "BE" to "بلژیک",
            "IE" to "ایرلند", "ES" to "اسپانیا", "IT" to "ایتالیا", "PL" to "لهستان", "CZ" to "چک", "RO" to "رومانی", "RS" to "صربستان",
            "LT" to "لیتوانی", "JP" to "ژاپن", "SG" to "سنگاپور", "IN" to "هند", "ID" to "اندونزی", "AU" to "استرالیا")
        fun regionName(code: String) = REGIONS.firstOrNull { it.first == code }?.second ?: code
    }

    private lateinit var badge: TextView; private lateinit var banner: TextView; private lateinit var power: PowerButton
    private lateinit var method: TextView; private lateinit var info: TextView; private lateinit var mode: Spinner
    private lateinit var region: Spinner; private lateinit var v6warn: TextView
    private lateinit var gear: TextView; private lateinit var splitLine: TextView
    private lateinit var bell: BellView; private var lastUnread = -1
    private lateinit var logView: TextView; private lateinit var logScroll: ScrollView
    private var bannerUrl: String? = null
    private val refresh: () -> Unit = { render() }

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()
    private fun tv(text: String, sp: Float, color: Int, bold: Boolean = false) = TextView(this).apply {
        this.text = text; textSize = sp; setTextColor(color); if (bold) typeface = Typeface.DEFAULT_BOLD
    }
    private fun card() = GradientDrawable().apply { setColor(CARD); cornerRadius = dp(12).toFloat() }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; setBackgroundColor(BG); setPadding(dp(20), dp(16), dp(20), dp(12))
            layoutDirection = View.LAYOUT_DIRECTION_RTL
        }
        // سربرگ: «راه» + نسخه، و نشان وضعیت
        val head = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
        val titles = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        titles.addView(tv("راه", 30f, FG, true)); titles.addView(tv("v$VERSION", 12f, DIM))
        head.addView(titles, LinearLayout.LayoutParams(0, -2, 1f))
        // v0.10.6: زنگولهٔ اعلان‌ها (کوچک؛ با اعلان خوانده‌نشده کمی بزرگ‌تر با دایرهٔ قرمز شمارنده)
        bell = BellView(this).apply { contentDescription = "notifications"; setOnClickListener { openNotes() } }
        head.addView(bell, LinearLayout.LayoutParams(dp(36), dp(36)).apply { marginEnd = dp(6) })
        badge = tv("● قطع", 15f, RED, true); head.addView(badge)
        gear = tv("⚙", 26f, DIM).apply {
            contentDescription = "settings"; setPadding(dp(14), dp(4), dp(2), dp(4)); setOnClickListener { showMenu() }
        }
        head.addView(gear)
        root.addView(head)

        banner = tv("", 13f, AMBER, true).apply { gravity = Gravity.CENTER; visibility = View.GONE; setPadding(0, dp(6), 0, dp(6)) }
        banner.setOnClickListener { bannerUrl?.let { open(it) } }
        root.addView(banner, LinearLayout.LayoutParams(-1, -2))

        power = PowerButton(this).apply { contentDescription = "connect"; setOnClickListener { toggle() } }
        root.addView(FrameLayout(this).apply { addView(power, FrameLayout.LayoutParams(dp(200), dp(200), Gravity.CENTER)) },
            LinearLayout.LayoutParams(-1, dp(220)).apply { topMargin = dp(8) })

        method = tv("", 18f, FG, true).apply { gravity = Gravity.CENTER }
        info = tv("روی دکمه بزنید", 13f, DIM).apply { gravity = Gravity.CENTER }
        root.addView(method, LinearLayout.LayoutParams(-1, -2)); root.addView(info, LinearLayout.LayoutParams(-1, -2))

        val panel = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; background = card(); setPadding(dp(14), dp(10), dp(14), dp(10)) }
        panel.addView(tv("حالت اتصال", 12f, DIM))
        mode = spinner(MODES).apply {
            setSelection(App.prefs(this@MainActivity).getInt("mode", 0).coerceIn(0, MODES.size - 1))
            onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
                override fun onItemSelected(a: AdapterView<*>?, v: View?, pos: Int, id: Long) { App.prefs(this@MainActivity).edit().putInt("mode", pos).apply(); updateMode() }
                override fun onNothingSelected(a: AdapterView<*>?) {}
            }
        }
        region = spinner(REGIONS.map { if (it.first.isEmpty()) it.second else "${it.second} (${it.first})" }.toTypedArray()).apply {
            val saved = App.prefs(this@MainActivity).getString("psiphonRegion", "") ?: ""
            setSelection(REGIONS.indexOfFirst { it.first == saved }.coerceAtLeast(0))
            onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
                override fun onItemSelected(a: AdapterView<*>?, v: View?, pos: Int, id: Long) { App.prefs(this@MainActivity).edit().putString("psiphonRegion", REGIONS[pos].first).apply() }
                override fun onNothingSelected(a: AdapterView<*>?) {}
            }
        }
        v6warn = tv("⚠ این اینترنت IPv6 عمومی ندارد؛ روش‌های NAT64 احتمالاً وصل نمی‌شوند.", 12f, AMBER).apply { visibility = View.GONE; textDirection = View.TEXT_DIRECTION_RTL }
        panel.addView(mode, LinearLayout.LayoutParams(-1, -2))
        panel.addView(region, LinearLayout.LayoutParams(-1, -2))
        panel.addView(v6warn, LinearLayout.LayoutParams(-1, -2))
        splitLine = tv("", 12f, BLUE).apply { visibility = View.GONE; textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(4), 0, 0); setOnClickListener { openSplit() } }
        panel.addView(splitLine, LinearLayout.LayoutParams(-1, -2))
        root.addView(panel, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(12) })

        logView = tv("", 11f, DIM).apply { setPadding(dp(10), dp(8), dp(10), dp(8)); textDirection = View.TEXT_DIRECTION_ANY_RTL }
        logScroll = ScrollView(this).apply { background = card(); addView(logView) }
        root.addView(logScroll, LinearLayout.LayoutParams(-1, 0, 1f).apply { topMargin = dp(12) })

        val about = tv("درباره ما (کانال تلگرام)", 14f, BLUE).apply { gravity = Gravity.CENTER; setPadding(0, dp(10), 0, dp(4)) }
        about.setOnClickListener { open(TELEGRAM) }
        root.addView(about, LinearLayout.LayoutParams(-1, -2))
        setContentView(root)

        updateMode()
        if (Build.VERSION.SDK_INT >= 33) requestPermissions(arrayOf("android.permission.POST_NOTIFICATIONS"), 2)
        handleIntent(intent)
    }

    private fun spinner(items: Array<String>) = Spinner(this).apply {
        setPopupBackgroundDrawable(ColorDrawable(CARD))
        adapter = object : ArrayAdapter<String>(this@MainActivity, android.R.layout.simple_spinner_item, items) {
            // متن بلند (مثل «خودکار (اولویت با خروجی غیرایرانی)») تا دو خط شکسته می‌شود و بریده نمی‌شود
            override fun getView(p: Int, v: View?, g: ViewGroup) = (super.getView(p, v, g) as TextView).apply {
                setTextColor(FG); textSize = 14f; textDirection = View.TEXT_DIRECTION_RTL
                isSingleLine = false; maxLines = 2; ellipsize = null; setHorizontallyScrolling(false) }
            override fun getDropDownView(p: Int, v: View?, g: ViewGroup) = (super.getDropDownView(p, v, g) as TextView).apply {
                setTextColor(FG); textSize = 15f; setPadding(dp(14), dp(12), dp(14), dp(12)); textDirection = View.TEXT_DIRECTION_RTL
                isSingleLine = false; maxLines = 2; ellipsize = null; setHorizontallyScrolling(false) }
        }
    }

    /** انتخاب کشور فقط در حالت Psiphon؛ هشدار IPv6 فقط در حالت NAT64. */
    private fun updateMode() {
        if (!::region.isInitialized || !::v6warn.isInitialized) return
        val m = Mode.values()[mode.selectedItemPosition]
        region.visibility = if (m == Mode.Psiphon) View.VISIBLE else View.GONE
        // v0.11.0: در حالت Outline همیشه توضیح: با IPv6 آی‌پی عوض می‌شود (NAT64)، بدون IPv6 فقط عبور از فیلتر
        val v6 = Candidate.hasIPv6(this)
        v6warn.text = if (m == Mode.Outline) (if (v6) "IPv6 دارید: ترافیک از دروازهٔ NAT64 خارجی می‌رود و IP شما عوض می‌شود (به‌علاوهٔ عبور از فیلتر DNS/SNI)."
            else "⚠ این اینترنت IPv6 ندارد: Outline فقط فیلتر DNS/SNI را دور می‌زند و IP شما عوض نمی‌شود.")
            else "⚠ این اینترنت IPv6 عمومی ندارد؛ روش‌های NAT64 احتمالاً وصل نمی‌شوند."
        v6warn.visibility = if ((m == Mode.Foreign && !v6) || m == Mode.Outline) View.VISIBLE else View.GONE
    }

    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); setIntent(intent); handleIntent(intent) }

    /** برای تست خودکار: am start ... --ez autoconnect true [--ei mode N] [--es region XX] | --ez disconnect true */
    private fun handleIntent(i: Intent?) {
        if (i == null) return
        if (i.hasExtra("mode")) mode.setSelection(i.getIntExtra("mode", 0).coerceIn(0, MODES.size - 1))
        if (i.hasExtra("region")) {   // تست خودکار: --es region DE
            val code = i.getStringExtra("region") ?: ""
            val idx = REGIONS.indexOfFirst { it.first == code }.coerceAtLeast(0)
            region.setSelection(idx); App.prefs(this).edit().putString("psiphonRegion", REGIONS[idx].first).commit()
        }
        // برای اسکرین‌شات خودکار: --ez open_split true [--es tab sites] | --ez show_menu true
        if (i.getBooleanExtra("open_split", false)) { i.removeExtra("open_split"); openSplit(i.getStringExtra("tab")) }
        if (i.getBooleanExtra("show_menu", false)) { i.removeExtra("show_menu"); gear.post { showMenu() } }
        if (i.getBooleanExtra("open_notifs", false)) { i.removeExtra("open_notifs"); bell.post { openNotes() } }
        if (i.getBooleanExtra("disconnect", false)) { i.removeExtra("disconnect"); RahVpnService.stop(this) }
        if (i.getBooleanExtra("autoconnect", false) && State.status == State.S.Off) { i.removeExtra("autoconnect"); connect() }
    }

    override fun onResume() { super.onResume(); State.listen(refresh); render() }
    override fun onPause() { State.unlisten(refresh); super.onPause() }

    private fun toggle() { if (State.status == State.S.Off) connect() else RahVpnService.stop(this) }

    private fun connect() {
        if (State.remote?.deprecated == true) return
        val p = VpnService.prepare(this)
        if (p != null) startActivityForResult(p, 1) else RahVpnService.start(this, Mode.values()[mode.selectedItemPosition])
    }

    @Deprecated("Activity API")
    override fun onActivityResult(req: Int, res: Int, data: Intent?) {
        super.onActivityResult(req, res, data)
        if (req == 1 && res == RESULT_OK) RahVpnService.start(this, Mode.values()[mode.selectedItemPosition])
        else if (req == 1) State.log("مجوز VPN داده نشد")
    }

    /** منوی تنظیمات (⚙) */
    private fun showMenu() {
        val m = android.widget.PopupMenu(this, gear)
        m.menu.add(0, 1, 0, "جداسازی تونل (برنامه‌ها و سایت‌ها)")
        m.setOnMenuItemClickListener { if (it.itemId == 1) openSplit(); true }
        m.show()
    }
    private fun openSplit(tab: String? = null) = startActivity(Intent(this, SplitActivity::class.java).putExtra("tab", tab ?: "apps"))

    private fun renderSplit() {
        val s = Split.load(this)
        splitLine.visibility = if (s.active) View.VISIBLE else View.GONE
        if (s.active) splitLine.text = "جداسازی تونل: ${s.apps.size} برنامه، ${s.domains.size} سایت — " + if (s.only) "فقط این‌ها از تونل" else "این‌ها مستقیم"
    }

    private fun open(u: String) { try { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(u))) } catch (_: Exception) { } }

    private fun render() {
        when (State.status) {
            State.S.Off -> { badge.text = "● قطع"; badge.setTextColor(RED); power.set("اتصال", RED) }
            State.S.Connecting -> { badge.text = "● در حال اتصال"; badge.setTextColor(AMBER); power.set("لغو", AMBER) }
            State.S.On -> { badge.text = "● متصل"; badge.setTextColor(GREEN); power.set("قطع", GREEN) }
        }
        method.text = if (State.status == State.S.On) State.title else ""
        info.text = State.info
        mode.isEnabled = State.status == State.S.Off; region.isEnabled = mode.isEnabled
        renderSplit()
        logView.text = synchronized(State.logs) { State.logs.joinToString("\n") }
        logScroll.post { logScroll.fullScroll(View.FOCUS_DOWN) }
        renderRemote()
        renderBell()
    }

    /** تعداد خوانده‌نشده روی زنگوله؛ اندازهٔ دکمه با آن عوض می‌شود. */
    private fun renderBell() {
        val n = State.notes.count { !App.isSeen(this, it.seenKey) }
        if (n == lastUnread) return
        lastUnread = n
        bell.unread = n
        bell.layoutParams = (bell.layoutParams as LinearLayout.LayoutParams).apply { val d = dp(if (n > 0) 42 else 36); width = d; height = d }
        bell.contentDescription = if (n > 0) "notifications $n" else "notifications"
        android.util.Log.i("RahVPN", "RAH_NOTIFS unread=$n total=${State.notes.size}")
    }

    /** فهرست اعلان‌ها (جدیدترین اول)؛ باز کردن = همه خوانده شد. */
    private fun openNotes() {
        val list = State.notes
        App.markSeen(this, list.map { it.seenKey })
        renderBell()
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(14), dp(8), dp(14), dp(8)) }
        if (list.isEmpty()) box.addView(tv("اعلانی نیست", 14f, DIM).apply { gravity = Gravity.CENTER; setPadding(0, dp(16), 0, dp(16)) }, LinearLayout.LayoutParams(-1, -2))
        for (n in list) {
            val c = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; background = card(); setPadding(dp(12), dp(10), dp(12), dp(10)) }
            c.addView(tv(n.title, 15f, FG, true).apply { textDirection = View.TEXT_DIRECTION_RTL }, LinearLayout.LayoutParams(-1, -2))
            if (!n.date.isNullOrEmpty()) c.addView(tv(n.date, 11f, DIM).apply { textDirection = View.TEXT_DIRECTION_RTL }, LinearLayout.LayoutParams(-1, -2))
            if (n.message.isNotEmpty()) c.addView(tv(n.message, 13f, FG).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(4), 0, 0) }, LinearLayout.LayoutParams(-1, -2))
            n.url?.let { u -> c.addView(tv("باز کردن لینک", 13f, BLUE, true).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(6), 0, dp(2)); setOnClickListener { open(u) } }, LinearLayout.LayoutParams(-1, -2)) }
            box.addView(c, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(8) })
        }
        val sv = ScrollView(this).apply { addView(box) }
        if (!isFinishing) AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle("اعلان‌ها").setView(sv)
            .setPositiveButton("بستن", null).show().window?.decorView?.layoutDirection = View.LAYOUT_DIRECTION_RTL
    }

    private fun renderRemote() {
        val r = State.remote ?: return
        when {
            r.deprecated -> {
                power.isEnabled = false; showBanner("این نسخه منسوخ شده؛ برای دریافت نسخهٔ جدید بزنید", r.download)
                info.text = r.deprecatedMsg ?: "این نسخه دیگر پشتیبانی نمی‌شود."
                if (!App.seen(this, "dep-$VERSION")) dialog("راه", (r.deprecatedMsg ?: "این نسخه منسوخ شده است.") + "\n\n" + r.download)
                return
            }
            Remote.isNewer(r.latest) -> showBanner("نسخهٔ جدید ${r.latest} آمد — دانلود", r.download)
        }
        // v0.10.6: announcement قدیمی دیگر پنجرهٔ تک‌باره یا نوار بالا ندارد؛ یکی از اعلان‌های بخش اعلان‌هاست (زنگوله)
        r.pendingMessage?.let { r.pendingMessage = null; dialog("راه", it) }
    }

    private fun showBanner(text: String, url: String?) { banner.text = text; bannerUrl = url; banner.visibility = View.VISIBLE }
    private fun dialog(title: String, msg: String) {
        if (!isFinishing) AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle(title).setMessage(msg).setPositiveButton("باشه", null).show()
    }
}

/** دکمهٔ گرد بزرگ با حلقهٔ رنگی و آیکون پاور (هم‌شکل نسخهٔ ویندوز). */
class PowerButton(c: Context) : View(c) {
    private var label = "اتصال"; private var ring = MainActivity.RED
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    init { isClickable = true; isFocusable = true }
    fun set(text: String, color: Int) { if (text != label || color != ring) { label = text; ring = color; invalidate() } }

    override fun onDraw(cv: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val d = resources.displayMetrics.density
        val r = RectF(6 * d, 6 * d, w - 6 * d, h - 6 * d)
        p.style = Paint.Style.FILL
        p.shader = LinearGradient(0f, r.top, 0f, r.bottom, Color.rgb(51, 65, 85), Color.rgb(30, 41, 59), Shader.TileMode.CLAMP)
        cv.drawOval(r, p); p.shader = null
        p.style = Paint.Style.STROKE; p.strokeWidth = 6 * d; p.color = ring; p.strokeCap = Paint.Cap.ROUND
        cv.drawOval(r, p)
        val cx = w / 2; val ir = 22 * d; val cy = h / 2 - 26 * d
        p.strokeWidth = 5 * d
        cv.drawArc(RectF(cx - ir, cy - ir, cx + ir, cy + ir), -60f, 300f, false, p)
        cv.drawLine(cx, cy - ir - 6 * d, cx, cy + 0 * d, p)
        p.style = Paint.Style.FILL; p.color = MainActivity.FG; p.textSize = 22 * d; p.textAlign = Paint.Align.CENTER; p.typeface = Typeface.DEFAULT_BOLD
        cv.drawText(label, cx, h / 2 + 42 * d, p)
    }
}

/** v0.10.6: دکمهٔ زنگوله؛ با اعلان خوانده‌نشده دایرهٔ قرمز با عدد (۹+ برای بیشتر از ۹). */
class BellView(c: Context) : View(c) {
    var unread = 0
        set(v) { field = v; invalidate() }
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)
    private val path = android.graphics.Path()
    init { isClickable = true; isFocusable = true }

    override fun onDraw(cv: Canvas) {
        val w = width.toFloat(); val h = height.toFloat(); val d = resources.displayMetrics.density
        val k = h / (36 * d) * d   // مقیاس نسبت به اندازهٔ عادی ۳۶dp
        val cx = w / 2; val cy = h / 2 + 2 * k
        p.style = Paint.Style.FILL; p.color = if (unread > 0) MainActivity.FG else MainActivity.DIM
        path.reset()
        path.arcTo(RectF(cx - 7 * k, cy - 11 * k, cx + 7 * k, cy + 3 * k), 180f, 180f, false)
        path.lineTo(cx + 7.5f * k, cy + 2 * k); path.lineTo(cx + 10 * k, cy + 5 * k); path.lineTo(cx - 10 * k, cy + 5 * k); path.lineTo(cx - 7.5f * k, cy + 2 * k)
        path.close()
        cv.drawPath(path, p)
        cv.drawCircle(cx, cy + 7.5f * k, 2.6f * k, p)
        cv.drawCircle(cx, cy - 12 * k, 1.8f * k, p)
        if (unread <= 0) return
        val t = if (unread > 9) "9+" else unread.toString()
        p.textSize = 10 * d; p.typeface = Typeface.DEFAULT_BOLD; p.textAlign = Paint.Align.CENTER
        val bh = 17 * d; val bw = maxOf(bh, p.measureText(t) + 8 * d)
        val r = RectF(w - bw, 0f, w, bh)   // گوشهٔ بالا
        p.color = MainActivity.BG; cv.drawRoundRect(RectF(r.left - 1.5f * d, r.top - 1.5f * d, r.right + 1.5f * d, r.bottom + 1.5f * d), bh, bh, p)
        p.color = MainActivity.RED; cv.drawRoundRect(r, bh / 2, bh / 2, p)
        p.color = Color.WHITE; cv.drawText(t, r.centerX(), r.centerY() - (p.descent() + p.ascent()) / 2, p)
    }
}
