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
import android.net.TrafficStats
import android.net.Uri
import android.net.VpnService
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.Process
import android.os.SystemClock
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.AdapterView
import android.widget.ArrayAdapter
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Spinner
import android.widget.TextView

class MainActivity : Activity() {
    companion object {
        /** 0.11.6a: وضعیت قرمز «متصل ولی داده رد نمی‌کند» (مثل ویندوز 0.11.6) */
        const val NO_DATA_TEXT = "متصل ولی داده رد نمی‌کند"
        val BG = Color.rgb(11, 18, 34); val CARD = Color.rgb(24, 34, 54); val FG = Color.rgb(226, 232, 240); val DIM = Color.rgb(148, 163, 184)
        val GREEN = Color.rgb(34, 197, 94); val RED = Color.rgb(239, 68, 68); val AMBER = Color.rgb(245, 158, 11); val BLUE = Color.rgb(59, 130, 246)
        val MODES = arrayOf("خودکار — بهترین روش", "خروجی غیرایرانی (NAT64 / Psiphon)", "WireGuard — سریع", "MASQUE — پایدار", "Psiphon",
            "Gool (WARP در WARP)", "اتصال مستقیم (ByeDPI، بدون سرور)", "Outline (بدون سرور: NAT64 / Psiphon)", "Hybrid (گوگل از مسیر گوگل؛ بقیه مستقیم ‖ WARP)",
            "کانفیگ رایگان (سرورهای عمومی؛ مستقیم نیست)",
            "کانفیگ‌های BPB (پنل خودتان روی کلادفلر)")   // 0.12.2: فقط با «گزینه‌های حرفه‌ای» (ProSections.modeCount)
        /** نام کوتاه هر حالت روی تراشه‌ها (به ترتیب Mode). */
        val CHIPS = arrayOf(Glyph.Auto to "خودکار", Glyph.Nat64 to "NAT64", Glyph.WireGuard to "WireGuard", Glyph.Masque to "MASQUE", Glyph.Psiphon to "Psiphon",
            Glyph.Gool to "Gool", Glyph.Direct to "مستقیم", Glyph.Outline to "Outline", Glyph.Hybrid to "Hybrid", Glyph.Free to "کانفیگ رایگان") +
            arrayOf(Glyph.Bpb to BpbPanel.MODE_TITLE)   // 0.12.2: «کانفیگ‌های BPB» (فقط با «گزینه‌های حرفه‌ای»)
        /** توضیح حالت Hybrid زیر تراشه‌ها (HybridNote ویندوز). */
        /** 0.12.0: توضیح حالت «کانفیگ رایگان» زیر تراشه‌ها (هرگز «مستقیم»؛ سرورهای عمومی دیگران؛ انتساب فهرست). */
        const val FREE_NOTE = "سرورهای عمومی دیگران (فهرست 0xRadikal/Free-v2ray-Configs، MIT)؛ مستقیم نیست. بهترین با چند پشتیبان گرم وصل می‌شود."
        const val HYBRID_NOTE = "گوگل/یوتیوب: مستقیم به IP تمیز گوگل. بقیه: مستقیم و WARP هم‌زمان؛ برنده تا پایان اتصال می‌ماند."
        /** کشورهای خروجی Psiphon (همان فهرست MainForm.cs)؛ کد خالی = خودکار */
        val REGIONS = arrayOf(
            "" to "کشور: خودکار", "DE" to "آلمان", "NL" to "هلند", "GB" to "انگلستان", "FR" to "فرانسه", "US" to "آمریکا", "CA" to "کانادا",
            "SE" to "سوئد", "FI" to "فنلاند", "NO" to "نروژ", "DK" to "دانمارک", "CH" to "سوئیس", "AT" to "اتریش", "BE" to "بلژیک",
            "IE" to "ایرلند", "ES" to "اسپانیا", "IT" to "ایتالیا", "PL" to "لهستان", "CZ" to "چک", "RO" to "رومانی", "RS" to "صربستان",
            "LT" to "لیتوانی", "JP" to "ژاپن", "SG" to "سنگاپور", "IN" to "هند", "ID" to "اندونزی", "AU" to "استرالیا")
        /** کشورهای Psiphon برای بخش‌های «راه خروج» (اولی = خودکار، هر کشوری). */
        val REGION_OPTS = REGIONS.map { (cc, n) -> if (cc.isEmpty()) Opt("", "🌐 خودکار (هر کشوری)", "Psiphon هر کشوری را که زودتر وصل شد برمی‌دارد")
            else Opt(cc, "${flag(cc)} $n ($cc)", "") }.toTypedArray()
        fun regionName(code: String) = REGIONS.firstOrNull { it.first == code }?.second ?: code
        /** پرچم کشور با ایموجی (کد دوحرفی ISO) — به‌جای فایل‌های پرچم ویندوز. */
        fun flag(cc: String?): String {
            if (cc == null || cc.length != 2 || !cc.all { it in 'A'..'Z' || it in 'a'..'z' }) return ""
            return cc.uppercase(java.util.Locale.US).map { String(Character.toChars(0x1F1E6 + (it - 'A'))) }.joinToString("")
        }
        fun countryName(cc: String?): String = if (cc.isNullOrEmpty()) "—" else
            REGIONS.firstOrNull { it.first.equals(cc, true) }?.second ?: java.util.Locale("", cc).getDisplayCountry(java.util.Locale("fa")).ifEmpty { cc }

        /** سرعت به شکل خوانا: «78.4 Mb/s» یا «512 kb/s» (ارقام لاتین مثل طرح). */
        fun speed(bytesPerSec: Long): String {
            val bits = bytesPerSec * 8.0
            return if (bits >= 1_000_000) String.format(java.util.Locale.US, "%.1f Mb/s", bits / 1_000_000) else String.format(java.util.Locale.US, "%d kb/s", (bits / 1000).toLong())
        }
        fun clock(sec: Long) = String.format(java.util.Locale.US, "%02d:%02d:%02d", sec / 3600, (sec / 60) % 60, sec % 60)
    }

    private lateinit var banner: TextView; private lateinit var orb: OrbButton
    private lateinit var status: TextView; private lateinit var sub: TextView
    private val chips = ArrayList<ModeChip>(); private var modeIdx = 0
    private lateinit var region: Spinner; private lateinit var v6warn: TextView; private lateinit var splitLine: TextView
    private lateinit var optBox: LinearLayout; private lateinit var modeNote: TextView
    private lateinit var downVal: TextView; private lateinit var upVal: TextView; private lateinit var pingVal: TextView
    private lateinit var exitVal: TextView; private lateinit var exitTitle: TextView; private lateinit var timeVal: TextView; private lateinit var errLine: TextView
    private lateinit var bell: BellView; private var lastUnread = -1
    private lateinit var logView: TextView; private lateinit var logScroll: ScrollView
    private lateinit var pages: Array<View>; private lateinit var navs: Array<NavIcon>; private var tab = 0
    private var bannerUrl: String? = null
    private val refresh: () -> Unit = { render() }
    /** 0.12.2: «گزینه‌های حرفه‌ای» (پیش‌فرض خاموش = دقیقاً 0.12.0). */
    private val pro get() = App.prefs(this).getBoolean(BpbPanel.PRO_KEY, ProSections.DEFAULT)
    private lateinit var sectionBar: LinearLayout; private lateinit var sectionTabs: Array<NavIcon>; private lateinit var sectionLabels: Array<TextView>
    private lateinit var panelsBox: LinearLayout
    @Volatile private var panelBusy = false; private var panelStatus: String? = null; private var panelStatusBad = false
    private var tokenInput: android.widget.EditText? = null
    private var emailInput: android.widget.EditText? = null   // 0.12.2: ایمیل حساب کلادفلر کنار توکن (نام کاربری پنل)
    // 0.12.2 pro features: نشست و تنظیمات خوانده‌شدهٔ پنل BPB (فقط در حافظه)
    private var bpbSession: BpbPanelApi.Session? = null; private var bpbSettings: LinkedHashMap<String, Any?>? = null
    @Volatile private var bpbTesting: String? = null

    // شمارندهٔ سرعت و زمان اتصال (هر ثانیه)
    private val ui = Handler(Looper.getMainLooper())
    private var lastRx = -1L; private var lastTx = -1L; private var lastT = 0L; private var onSince = 0L
    private val tick = object : Runnable { override fun run() { sampleSpeed(); renderSub(); ui.postDelayed(this, 1000) } }

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()
    private fun tv(text: String, sp: Float, color: Int, bold: Boolean = false) = TextView(this).apply {
        this.text = text; textSize = sp; setTextColor(color); if (bold) typeface = Typeface.DEFAULT_BOLD
    }
    private fun card() = Neon.glass(this, 16)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.statusBarColor = Neon.BG_TOP; window.navigationBarColor = Neon.BG_BOTTOM
        modeIdx = ProSections.modeIndex(App.prefs(this).getInt("mode", 0), pro)   // 0.12.2: BPB با «حرفه‌ای» خاموش → «خودکار»

        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; background = Neon.bg(); layoutDirection = View.LAYOUT_DIRECTION_RTL
        }

        // سربرگ: لوگو + «rah vpn»، زنگولهٔ اعلان‌ها
        val head = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setPadding(dp(20), dp(14), dp(16), dp(4)) }
        val logo = ImageView(this).apply {
            setImageResource(R.drawable.rah_logo); scaleType = ImageView.ScaleType.FIT_CENTER; contentDescription = "rah vpn"
            background = Neon.glass(this@MainActivity, 12, Color.argb(16, 255, 255, 255)); setPadding(dp(4), dp(4), dp(4), dp(4))
        }
        head.addView(logo, LinearLayout.LayoutParams(dp(46), dp(46)))
        val titles = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; gravity = Gravity.RIGHT; setPadding(dp(12), 0, dp(12), 0) }
        val title = GradientText(this, "rah vpn", 24f)
        titles.addView(title, LinearLayout.LayoutParams(-2, -2))
        titles.addView(tv("v$VERSION", 11f, DIM).apply { textDirection = View.TEXT_DIRECTION_LTR })
        head.addView(titles, LinearLayout.LayoutParams(0, -2, 1f))
        bell = BellView(this).apply { contentDescription = "notifications"; setOnClickListener { openNotes() } }
        head.addView(bell, LinearLayout.LayoutParams(dp(36), dp(36)))
        root.addView(head, LinearLayout.LayoutParams(-1, -2))

        banner = tv("", 13f, AMBER, true).apply {
            gravity = Gravity.CENTER; visibility = View.GONE; setPadding(dp(12), dp(8), dp(12), dp(8))
            background = Neon.glass(this@MainActivity, 12, Color.argb(30, 245, 158, 11), Color.argb(90, 245, 158, 11))
        }
        banner.setOnClickListener { if (Updater.offer != null && !r_deprecated()) askUpdate() else bannerUrl?.let { open(it) } }
        root.addView(banner, LinearLayout.LayoutParams(-1, -2).apply { setMargins(dp(20), dp(6), dp(20), 0) })

        // 0.12.2: بخش‌های «اتصال» / «پنل‌ها» (فقط با «گزینه‌های حرفه‌ای»): آیکن هر بخش یا کشیدن چپ/راست روی صفحه
        sectionBar = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; gravity = Gravity.CENTER; visibility = View.GONE }
        sectionTabs = arrayOf(NavIcon(this, NavIcon.HOME), NavIcon(this, NavIcon.PANELS))
        sectionLabels = arrayOf(tv(ProSections.HOME_TAB, 13f, DIM, true), tv(ProSections.PANELS_TAB, 13f, DIM, true))
        for (k in 0..1) {
            val target = if (k == 0) ProSections.HOME else ProSections.PANELS
            val t = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER; isClickable = true; contentDescription = "section ${if (k == 0) "home" else "panels"}"
                background = Neon.glass(this@MainActivity, 18, Color.argb(14, 255, 255, 255)); setPadding(dp(6), 0, dp(14), 0); setOnClickListener { show(target) } }
            sectionTabs[k].setOnClickListener { show(target) }
            t.addView(sectionTabs[k], LinearLayout.LayoutParams(dp(44), dp(36))); t.addView(sectionLabels[k], LinearLayout.LayoutParams(-2, -2))
            sectionBar.addView(t, LinearLayout.LayoutParams(0, dp(40), 1f).apply { marginStart = dp(4); marginEnd = dp(4) })
        }
        root.addView(sectionBar, LinearLayout.LayoutParams(-1, -2).apply { setMargins(dp(16), dp(6), dp(16), 0) })

        val content = SwipeFrame(this).apply {
            minPx = dp(64).toFloat(); enabledNow = { pro && (tab == ProSections.HOME || tab == ProSections.PANELS) }
            onSwipe = { dx, dy -> val to = ProSections.swipe(pro, tab, dx, dy, minPx); if (to != tab) show(to) }
        }
        pages = arrayOf(homePage(), logPage(), settingsPage(), panelsPage())
        for (p in pages) content.addView(p, FrameLayout.LayoutParams(-1, -1))
        root.addView(content, LinearLayout.LayoutParams(-1, 0, 1f))

        // نوار پایین: خانه، گزارش، تنظیمات
        val nav = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL
            background = Neon.glass(this@MainActivity, 22, Color.argb(22, 255, 255, 255)); setPadding(dp(8), 0, dp(8), 0)
        }
        navs = arrayOf(NavIcon(this, NavIcon.HOME), NavIcon(this, NavIcon.STATS), NavIcon(this, NavIcon.SETTINGS))
        navs.forEachIndexed { i, n -> n.setOnClickListener { show(i) }; nav.addView(n, LinearLayout.LayoutParams(0, dp(56), 1f)) }
        root.addView(nav, LinearLayout.LayoutParams(-1, dp(58)).apply { setMargins(dp(16), dp(6), dp(16), dp(12)) })

        setContentView(root)
        show(0)
        updateMode()
        if (Build.VERSION.SDK_INT >= 33) requestPermissions(arrayOf("android.permission.POST_NOTIFICATIONS"), 2)
        handleIntent(intent)
    }

    /** صفحهٔ اصلی: گوی، وضعیت، تراشهٔ روش‌ها، کارت‌های سرعت. */
    private fun homePage(): View {
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(0, dp(4), 0, dp(12)) }

        // اندازهٔ گوی با صفحه تنظیم می‌شود تا در گوشی‌های کوچک هم کارت‌های سرعت دیده شوند
        val dm = resources.displayMetrics
        val orbPx = minOf(dp(250), (dm.widthPixels * 0.64f).toInt(), (dm.heightPixels * 0.31f).toInt())
        orb = OrbButton(this).apply { contentDescription = "connect"; setOnClickListener { toggle() } }
        col.addView(FrameLayout(this).apply { addView(orb, FrameLayout.LayoutParams(orbPx, orbPx, Gravity.CENTER)) },
            LinearLayout.LayoutParams(-1, orbPx + dp(6)).apply { topMargin = dp(2) })

        status = tv("قطع", 30f, FG, true).apply { gravity = Gravity.CENTER }
        sub = tv("روی دکمه بزنید", 13.5f, DIM).apply { gravity = Gravity.CENTER; textDirection = View.TEXT_DIRECTION_ANY_RTL; setPadding(dp(20), dp(2), dp(20), 0) }
        col.addView(status, LinearLayout.LayoutParams(-1, -2)); col.addView(sub, LinearLayout.LayoutParams(-1, -2))
        errLine = tv("", 12f, Neon.RED).apply { gravity = Gravity.CENTER; textDirection = View.TEXT_DIRECTION_ANY_RTL; setPadding(dp(20), dp(2), dp(20), 0); visibility = View.GONE }
        col.addView(errLine, LinearLayout.LayoutParams(-1, -2))

        // تراشه‌های روش اتصال: سه ردیف (۵ + ۴ + «کانفیگ رایگان» پهن، مثل ردیف دوم پهن ویندوز)؛ عرض هر تراشه از صفحه، حداکثر ۷۶dp
        val chipW = minOf(dp(76), (dm.widthPixels - dp(24)) / 5 - dp(6))
        for (rowIdx in 0..2) {
            val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; gravity = Gravity.CENTER_HORIZONTAL; setPadding(dp(12), 0, dp(12), 0) }
            val range = if (rowIdx == 0) 0 until 5 else if (rowIdx == 1) 5 until 9 else 9 until CHIPS.size
            for (i in range) {
                val (g, name) = CHIPS[i]
                val c = ModeChip(this, g, name).apply { setOnClickListener { if (State.status == State.S.Off) selectMode(i, true) }
                    if (i >= ProSections.modeCount(false)) visibility = if (pro) View.VISIBLE else View.GONE }   // 0.12.2: «کانفیگ‌های BPB» فقط با «حرفه‌ای»
                // 0.12.0: «کانفیگ رایگان» برچسب بلند دارد → تراشهٔ دوبرابر پهن و کوتاه‌تر
                chips.add(c); row.addView(c, LinearLayout.LayoutParams(if (rowIdx == 2) chipW * 2 + dp(6) else chipW, dp(if (rowIdx == 2) 64 else 76)).apply { marginStart = dp(3); marginEnd = dp(3) })
            }
            col.addView(row, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(if (rowIdx == 0) 14 else 6) })
        }

        // کشور سایفون، هشدار IPv6، خلاصهٔ جداسازی
        val opts = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(20), 0, dp(20), 0) }
        region = spinner(REGIONS.map { if (it.first.isEmpty()) "🌐 " + it.second else "${flag(it.first)} ${it.second} (${it.first})" }.toTypedArray()).apply {
            background = card(); setPadding(dp(12), dp(4), dp(12), dp(4))
            val saved = App.prefs(this@MainActivity).getString("psiphonRegion", "") ?: ""
            setSelection(REGIONS.indexOfFirst { it.first == saved }.coerceAtLeast(0))
            onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
                override fun onItemSelected(a: AdapterView<*>?, v: View?, pos: Int, id: Long) { App.prefs(this@MainActivity).edit().putString("psiphonRegion", REGIONS[pos].first).apply() }
                override fun onNothingSelected(a: AdapterView<*>?) {}
            }
        }
        opts.addView(region, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(12) })
        v6warn = tv("⚠ این اینترنت IPv6 عمومی ندارد؛ روش NAT64 احتمالاً وصل نمی‌شود.", 12f, AMBER).apply { visibility = View.GONE; textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(8), 0, 0) }
        opts.addView(v6warn, LinearLayout.LayoutParams(-1, -2))
        // گزینه‌های Outline / اتصال مستقیم (شاخه، راهبرد، DNS) و توضیح حالت (IPv6 / Hybrid)
        optBox = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = View.GONE }
        opts.addView(optBox, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(10) })
        modeNote = tv("", 12f, AMBER).apply { visibility = View.GONE; textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(8), 0, 0) }
        opts.addView(modeNote, LinearLayout.LayoutParams(-1, -2))
        splitLine = tv("", 12f, Neon.SKY).apply { visibility = View.GONE; textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(8), 0, 0); setOnClickListener { openSplit() } }
        opts.addView(splitLine, LinearLayout.LayoutParams(-1, -2))
        col.addView(opts, LinearLayout.LayoutParams(-1, -2))

        // کارت‌های سرعت
        val stats = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(16), 0, dp(16), 0) }
        downVal = statCard(stats, "دانلود", ArrowBadge(this, false)); upVal = statCard(stats, "آپلود", ArrowBadge(this, true)); pingVal = statCard(stats, "تاخیر", null)
        col.addView(stats, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(18) })
        // خروجی (پرچم، کشور، IP) و مدت اتصال
        val info = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(16), 0, dp(16), 0) }
        exitVal = statCard(info, "خروجی", null); exitTitle = (exitVal.parent as LinearLayout).getChildAt(0) as TextView
        timeVal = statCard(info, "مدت اتصال", null)
        col.addView(info, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })

        return ScrollView(this).apply { isFillViewport = true; isVerticalScrollBarEnabled = false; addView(col) }
    }

    private fun statCard(parent: LinearLayout, label: String, badge: View?): TextView {
        val c = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; background = card(); setPadding(dp(12), dp(10), dp(10), dp(10)) }
        val texts = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        texts.addView(tv(label, 12f, DIM))
        val v = tv("—", 14f, FG, true).apply { textDirection = View.TEXT_DIRECTION_ANY_RTL; gravity = Gravity.START; maxLines = 1; ellipsize = android.text.TextUtils.TruncateAt.END }
        texts.addView(v, LinearLayout.LayoutParams(-1, -2))
        c.addView(texts, LinearLayout.LayoutParams(0, -2, 1f))
        if (badge != null) c.addView(badge, LinearLayout.LayoutParams(dp(28), dp(28)))
        parent.addView(c, LinearLayout.LayoutParams(0, -2, 1f).apply { marginStart = dp(4); marginEnd = dp(4) })
        return v
    }

    /** صفحهٔ گزارش اتصال. */
    private fun logPage(): View {
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(8), dp(16), dp(4)) }
        col.addView(tv("گزارش اتصال", 18f, FG, true).apply { setPadding(dp(4), 0, dp(4), dp(8)) })
        logView = tv("", 11.5f, DIM).apply { setPadding(dp(12), dp(10), dp(12), dp(10)); textDirection = View.TEXT_DIRECTION_ANY_RTL; setTextIsSelectable(true) }
        logScroll = ScrollView(this).apply { background = card(); addView(logView) }
        col.addView(logScroll, LinearLayout.LayoutParams(-1, 0, 1f))
        return col
    }

    /** صفحهٔ تنظیمات. */
    private fun settingsPage(): View {
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(8), dp(16), dp(4)) }
        col.addView(tv("تنظیمات", 18f, FG, true).apply { setPadding(dp(4), 0, dp(4), dp(8)) })
        fun row(title: String, hint: String, onClick: (() -> Unit)?) {
            val r = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; background = card(); setPadding(dp(16), dp(14), dp(16), dp(14)) }
            r.addView(tv(title, 15f, FG, true).apply { textDirection = View.TEXT_DIRECTION_RTL })
            if (hint.isNotEmpty()) r.addView(tv(hint, 12f, DIM).apply { textDirection = View.TEXT_DIRECTION_ANY_RTL; setPadding(0, dp(3), 0, 0) })
            if (onClick != null) { r.isClickable = true; r.setOnClickListener { onClick() } }
            col.addView(r, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(10) })
        }
        val irOn = { App.prefs(this).getBoolean("irDirect", true) }
        var irRow: TextView? = null
        row("سایت‌ها و IPهای ایرانی مستقیم (بدون تونل)", if (irOn()) "روشن" else "خاموش") {
            val v = !irOn(); App.prefs(this).edit().putBoolean("irDirect", v).apply()
            irRow?.text = if (v) "روشن" else "خاموش"
            State.log(if (v) "سایت‌های ایرانی مستقیم می‌روند (دامنه‌های ایرانی + IPهای ایران)" else "همهٔ سایت‌ها از تونل می‌روند")
            if (State.status == State.S.On) { State.log("اعمال روی اتصال فعلی…"); RahVpnService.reconnect(this) }
        }
        irRow = ((col.getChildAt(col.childCount - 1) as LinearLayout).getChildAt(1) as TextView).apply { setTextColor(Neon.SKY) }
        // 0.11.6a: «مهلت اتصال» (همان گزینه‌های ویندوز: خودکار / ۳۰ / ۶۰ / ۹۰ / ۱۲۰ / ۱۸۰ ثانیه)؛ از اتصال بعدی
        var waitRow: TextView? = null
        row("مهلت اتصال", ConnectWait.title(ConnectWait.valid(App.prefs(this).getInt("connectWait", ConnectWait.DEFAULT)))) {
            val cur = ConnectWait.valid(App.prefs(this).getInt("connectWait", ConnectWait.DEFAULT))
            val items = ConnectWait.OPTIONS.map { ConnectWait.menuTitle(it) }.toTypedArray()   // 0.12.0-conn-time: «پیش‌فرض: …»
            android.app.AlertDialog.Builder(this).setTitle("مهلت اتصال").setSingleChoiceItems(items, ConnectWait.OPTIONS.indexOf(cur)) { d, i ->
                val v = ConnectWait.OPTIONS[i]; App.prefs(this).edit().putInt("connectWait", v).apply()
                waitRow?.text = ConnectWait.title(v); State.log("مهلت اتصال: " + ConnectWait.title(v) + " (از اتصال بعدی)"); d.dismiss()
            }.show()
        }
        waitRow = ((col.getChildAt(col.childCount - 1) as LinearLayout).getChildAt(1) as TextView).apply { setTextColor(Neon.SKY) }
        // 0.11.9: «زمان اسکن» (۱۰ / ۲۰ / ۳۰ ثانیه / بدون محدودیت) و «نوع اتصال» (سریع / کامل) — همان گزینه‌های ویندوز؛ از اتصال بعدی
        var scanRow: TextView? = null
        row("زمان اسکن", ScanLevel.of(App.prefs(this).getInt("scanSec", ScanLevel.DEFAULT)).title) {
            val cur = ScanLevel.valid(App.prefs(this).getInt("scanSec", ScanLevel.DEFAULT))
            val items = ScanLevel.OPTIONS.map { SettingLabel.of(ScanLevel.of(it).title, it == ScanLevel.DEFAULT) }.toTypedArray()
            android.app.AlertDialog.Builder(this).setTitle("زمان اسکن").setSingleChoiceItems(items, ScanLevel.OPTIONS.indexOf(cur)) { d, i ->
                val v = ScanLevel.OPTIONS[i]; App.prefs(this).edit().putInt("scanSec", v).apply()
                scanRow?.text = ScanLevel.of(v).title; State.log("زمان اسکن: " + ScanLevel.of(v).title + " (از اتصال بعدی)"); d.dismiss()
            }.show()
        }
        scanRow = ((col.getChildAt(col.childCount - 1) as LinearLayout).getChildAt(1) as TextView).apply { setTextColor(Neon.SKY) }
        var kindRow: TextView? = null
        // 0.12.0-conn-time: نبود کلید = پیش‌فرض تازه (اسکن کامل)؛ مقدار ذخیره‌شده دست نمی‌خورد
        row("نوع اتصال", ScanKind.title(ScanKind.parse(App.prefs(this).getString("scanKind", null)))) {
            val cur = ScanKind.parse(App.prefs(this).getString("scanKind", null))
            val items = ScanKind.OPTIONS.map { ScanKind.menuTitle(it) }.toTypedArray()
            android.app.AlertDialog.Builder(this).setTitle("نوع اتصال").setSingleChoiceItems(items, if (cur) 1 else 0) { d, i ->
                val v = ScanKind.OPTIONS[i]; App.prefs(this).edit().putString("scanKind", ScanKind.format(v)).apply()
                kindRow?.text = ScanKind.title(v); State.log("نوع اتصال: " + ScanKind.title(v) + " (از اتصال بعدی)"); d.dismiss()
            }.show()
        }
        kindRow = ((col.getChildAt(col.childCount - 1) as LinearLayout).getChildAt(1) as TextView).apply { setTextColor(Neon.SKY) }
        // 0.12.2: «گزینه‌های حرفه‌ای» (پیش‌فرض خاموش) — روشن: بخش «پنل‌ها» و حالت «کانفیگ‌های BPB»
        var proRow: TextView? = null
        row(ProSections.SWITCH_TITLE, ProSections.SWITCH_HINT) { setPro(!pro); proRow?.text = if (pro) "روشن" else "خاموش" }
        proRow = tv(if (pro) "روشن" else "خاموش", 12f, Neon.SKY).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(3), 0, 0) }
        (col.getChildAt(col.childCount - 1) as LinearLayout).addView(proRow)
        // 0.11.6a: «ترمیم اینترنت سیستم» (پورت ویندوز، به اندازهٔ اجازهٔ اندروید)
        row("ترمیم اینترنت سیستم", "اگر بعد از قطع، اینترنت گوشی یا VPNهای دیگر مختل شدند") { RahVpnService.repair(this); show(1) }
        row("جداسازی تونل", "برنامه‌ها و سایت‌هایی که مستقیم یا فقط از تونل بروند") { openSplit() }
        row("اعلان‌ها", "خبرها و پیام‌های برنامه") { openNotes() }
        row("کانال تلگرام", "اخبار و نسخه‌های جدید") { open(TELEGRAM) }
        row("کپی گزارش عیب‌یابی", "برای فرستادن به ما در تلگرام") { copyReport() }
        row("ارسال گزارش عیب‌یابی", "اشتراک گزارش با تلگرام یا هر برنامهٔ دیگر") { shareReport() }
        row("درباره و مجوزها", "نسخهٔ $VERSION (${BuildConfig.GIT_SHA}) • مجوز نرم‌افزارها و موتورهای همراه برنامه") { openLicenses() }
        return ScrollView(this).apply { isVerticalScrollBarEnabled = false; addView(col) }
    }

    // ───────────── 0.12.2: «گزینه‌های حرفه‌ای» و بخش «پنل‌ها» ─────────────

    /** روشن/خاموش کردن «گزینه‌های حرفه‌ای»: تراشهٔ «کانفیگ‌های BPB»، نوار بخش‌ها؛ خاموش با حالت BPB → «خودکار» (ذخیره دست نمی‌خورد). */
    private fun setPro(on: Boolean) {
        App.prefs(this).edit().putBoolean(BpbPanel.PRO_KEY, on).apply()
        State.log(ProSections.SWITCH_TITLE + ": " + if (on) "روشن (بخش «پنل‌ها» و حالت «کانفیگ‌های BPB»)" else "خاموش")
        chips.forEachIndexed { j, c -> if (j >= ProSections.modeCount(false)) c.visibility = if (on) View.VISIBLE else View.GONE }
        selectMode(ProSections.modeIndex(App.prefs(this).getInt("mode", 0), on), false)
        show(if (!on && tab == ProSections.PANELS) ProSections.HOME else tab)
    }

    private fun panelsPage(): View {
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(16), dp(8), dp(16), dp(12)) }
        col.addView(tv(ProSections.PANELS_TAB, 18f, FG, true).apply { setPadding(dp(4), 0, dp(4), dp(8)) })
        panelsBox = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        col.addView(panelsBox, LinearLayout.LayoutParams(-1, -2))
        return ScrollView(this).apply { isVerticalScrollBarEnabled = false; addView(col) }
    }

    private fun pill(text: String, accent: Boolean = false, onClick: () -> Unit) = tv(text, 13.5f, if (accent) Color.WHITE else Neon.SKY, true).apply {
        gravity = Gravity.CENTER; setPadding(dp(14), dp(9), dp(14), dp(9)); isClickable = true
        background = Neon.glass(this@MainActivity, 14, if (accent) Neon.alpha(Neon.CYAN, 90) else Neon.alpha(Neon.CYAN, 24), Neon.alpha(Neon.CYAN, 120))
        setOnClickListener { if (!panelBusy) onClick() }
    }
    private fun copy(label: String, text: String) {
        getSystemService(android.content.ClipboardManager::class.java).setPrimaryClip(android.content.ClipData.newPlainText(label, text))
        android.widget.Toast.makeText(this, "کپی شد", android.widget.Toast.LENGTH_SHORT).show()
    }
    private fun panelStatus(text: String?, bad: Boolean = false) { panelStatus = text; panelStatusBad = bad; if (::panelsBox.isInitialized) renderPanels() }
    private fun proxyPort(): Int? = if (State.status == State.S.On) State.socksPort else null

    /** «پنل‌ها»: ۱) توکن API کلادفلر ۲) «ساخت پنل BPB» / نشانی و رمز پنل ۳) «افزودن کانفیگ BPB». */
    private fun renderPanels() {
        if (!::panelsBox.isInitialized) return
        panelsBox.removeAllViews()
        val p = App.prefs(this)
        val token = p.getString(BpbPanel.TOKEN_KEY, null); val email = p.getString(BpbPanel.EMAIL_KEY, null); val account = p.getString(BpbPanel.ACCOUNT_KEY, null)
        val accepted = !token.isNullOrEmpty() && !email.isNullOrEmpty() && !account.isNullOrEmpty()
        fun box(): LinearLayout = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; background = card(); setPadding(dp(16), dp(14), dp(16), dp(14)) }
            .also { panelsBox.addView(it, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(10) }) }
        fun line(b: LinearLayout, t: String, sp: Float = 12f, c: Int = DIM, bold: Boolean = false, ltr: Boolean = false) =
            b.addView(tv(t, sp, c, bold).apply { textDirection = if (ltr) View.TEXT_DIRECTION_LTR else View.TEXT_DIRECTION_ANY_RTL; setPadding(0, dp(3), 0, 0); setTextIsSelectable(ltr) }, LinearLayout.LayoutParams(-1, -2))
        fun buttons(b: LinearLayout, vararg v: View) {
            val r = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; layoutDirection = View.LAYOUT_DIRECTION_RTL }
            v.forEach { r.addView(it, LinearLayout.LayoutParams(-2, -2).apply { marginEnd = dp(8) }) }
            b.addView(r, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        }
        // ۱) توکن
        val t = box()
        line(t, "توکن API کلادفلر", 15f, FG, true)
        line(t, BpbPanel.TOKEN_HINT)
        if (!accepted) {
            val e = android.widget.EditText(this).apply {
                hint = "Cloudflare API Token"; setSingleLine(true); textDirection = View.TEXT_DIRECTION_LTR; setTextColor(FG); setHintTextColor(DIM); textSize = 13f
                inputType = android.text.InputType.TYPE_CLASS_TEXT or android.text.InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD or android.text.InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
                setText(tokenInput?.text?.toString() ?: "")
            }
            tokenInput = e
            t.addView(e, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(6) })
            line(t, BpbPanel.EMAIL_LABEL)
            val em = android.widget.EditText(this).apply {
                hint = BpbPanel.EMAIL_HINT; setSingleLine(true); textDirection = View.TEXT_DIRECTION_LTR; setTextColor(FG); setHintTextColor(DIM); textSize = 13f
                inputType = android.text.InputType.TYPE_CLASS_TEXT or android.text.InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS or android.text.InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
                setText(emailInput?.text?.toString() ?: email ?: "")
            }
            emailInput = em
            t.addView(em, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(2) })
            buttons(t, pill("بررسی توکن", true) { verifyToken(e.text.toString(), em.text.toString()) }, pill("ساخت توکن در کلادفلر") { open(BpbPanel.tokenUrl()) })
        } else {
            line(t, "حساب کلادفلر پذیرفته شد: $email", 13.5f, Neon.GREEN, true)
            buttons(t, pill("حذف توکن") { confirm("حذف توکن", "توکن و حساب کلادفلر از این گوشی پاک شود؟ (پنل ساخته‌شده و کانفیگ‌ها می‌مانند)") {
                App.prefs(this).edit().remove(BpbPanel.TOKEN_KEY).remove(BpbPanel.ACCOUNT_KEY).remove(BpbPanel.EMAIL_KEY).apply(); panelStatus(null) } })
        }
        // ۲) پنل BPB
        val panel = BpbPanel.Panel.from { p.getString(it, null) }
        if (accepted || panel != null) {
            val b = box()
            if (panel != null) {
                line(b, "پنل BPB ساخته شد", 15f, FG, true)
                line(b, "نشانی پنل"); line(b, panel.panelUrl, 12.5f, FG, false, true)
                buttons(b, pill("کپی") { copy("BPB", panel.panelUrl) }, pill("باز کردن پنل") { open(panel.panelUrl) })
                line(b, "نام کاربری"); line(b, panel.email, 12.5f, FG, false, true)
                line(b, "رمز پنل"); line(b, panel.password, 13f, FG, true, true)
                buttons(b, pill("کپی") { copy("BPB", panel.password) })
                line(b, "نشانی اشتراک"); line(b, panel.subUrl, 12f, FG, false, true)
                buttons(b, pill("کپی") { copy("BPB", panel.subUrl) })
            } else line(b, "پنل BPB (bia-pain-bache/BPB-Worker-Panel ${BpbPanel.VERSION}، GPL-3.0) روی حساب کلادفلر خودتان", 13f, FG, true)
            line(b, BpbPanel.TOKEN_NOTE, 11.5f, Neon.AMBER)
            if (accepted) buttons(b, pill("ساخت پنل BPB", panel == null) { if (panel == null) deployPanel() else confirm("ساخت پنل BPB", "یک پنل تازه ساخته شود؟ پنل قبلی روی حساب کلادفلر می‌ماند.") { deployPanel() } })
        }
        // ۳) کانفیگ‌ها: افزودن + «انتخاب کانفیگ» (خودکار یا یکی؛ آخرین نتیجهٔ هر کدام) — لمس ردیف = اتصال / آزمون / تغییر نام / کپی / حذف
        val c = box()
        val stored = p.getString(BpbPanel.CONFIGS_KEY, "")
        val links = BpbConfigs.links(stored); val n = links.size
        line(c, "افزودن کانفیگ BPB", 15f, FG, true)
        line(c, "$n کانفیگ ذخیره شده • حالت «${BpbPanel.MODE_TITLE}» روی صفحهٔ «${ProSections.HOME_TAB}»")
        buttons(c, pill("دریافت از پنل") { fetchConfigs() }, pill("چسباندن کانفیگ") { pasteConfigs() }, pill("ساخت کانفیگ") { openBuilder() })
        if (n > 0) {
            val chosenKey = p.getString(BpbChoice.CHOSEN_KEY, "") ?: ""
            val chosen = BpbChoice.chosen(stored, chosenKey)
            val res = BpbChoice.results(p.getString(BpbChoice.RESULTS_KEY, ""))
            val fmt = java.text.SimpleDateFormat("HH:mm", java.util.Locale.US)
            val hhmm = { u: Long -> fmt.format(java.util.Date(u * 1000)) }
            line(c, "انتخاب کانفیگ", 14f, FG, true)
            fun row(text: String, on: Boolean, desc: String = "", click: () -> Unit) {
                val r = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; isClickable = true; setPadding(dp(10), dp(8), dp(10), dp(8))
                    background = Neon.glass(this@MainActivity, 12, if (on) Neon.alpha(Neon.CYAN, 34) else CARD, if (on) Neon.CYAN else Neon.GLASS_BORDER)
                    setOnClickListener { if (!panelBusy) click() } }
                r.addView(tv((if (on) "● " else "○ ") + text, 12.5f, if (on) Neon.SKY else FG, on).apply { textDirection = View.TEXT_DIRECTION_ANY_RTL }, LinearLayout.LayoutParams(-1, -2))
                if (desc.isNotEmpty()) r.addView(tv(desc, 11f, DIM).apply { textDirection = View.TEXT_DIRECTION_ANY_RTL }, LinearLayout.LayoutParams(-1, -2))
                c.addView(r, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(6) })
            }
            row(BpbChoice.AUTO, chosen == null, "بهترین کانفیگ با آزمون مرحله‌ای + ۳ پشتیبان گرم") { choose("") }
            for (l in links) { val k = BpbChoice.serverKey(l.raw)
                row(BpbChoice.row(l, res[k], hhmm), chosen?.key == l.key, if (bpbTesting == k) "در حال آزمون…" else "") { configMenu(l) } }
            buttons(c, pill("پاک کردن همهٔ کانفیگ‌های BPB") { clearConfigs() })
        }
        // ۴) تنظیمات پنل BPB (API خود پنل)
        if (panel != null) {
            val s = box()
            line(s, "تنظیمات پنل BPB", 15f, FG, true)
            line(s, "همهٔ تنظیمات صفحهٔ وب پنل (Proxy IP، IP تمیز، پورت‌ها، پروتکل‌ها، DNS، فرگمنت، WARP، مسیریابی…) از داخل برنامه؛ ورود با ایمیل حساب و رمز پنل")
            if (bpbSettings == null) buttons(s, pill("ورود به پنل", true) { loadSettings() }, pill("باز کردن پنل در مرورگر") { open(panel.panelUrl) })
            else {
                line(s, "وارد پنل شدید؛ تنظیمات دریافت شد (${bpbSettings!!.size} مورد)", 12.5f, Neon.GREEN)
                buttons(s, pill("تنظیمات پنل BPB", true) { openSettings() }, pill("دریافت تنظیمات") { loadSettings() })
                buttons(s, pill("تغییر رمز پنل") { changePassword() }, pill("تازه‌سازی حساب‌های Warp") { panelPost("update-warp", "حساب‌های Warp تازه شدند") })
                buttons(s, pill("بازگردانی تنظیمات پیش‌فرض") { confirm("بازگردانی تنظیمات پیش‌فرض", "همهٔ تنظیمات پنل BPB به پیش‌فرض برگردد؟") { panelPost("reset-settings", "تنظیمات پیش‌فرض شد") } },
                    pill("باز کردن پنل در مرورگر") { open(panel.panelUrl) })
            }
        }
        panelStatus?.let { s -> panelsBox.addView(tv(s, 12.5f, if (panelStatusBad) Neon.RED else Neon.SKY).apply { textDirection = View.TEXT_DIRECTION_ANY_RTL; setPadding(dp(6), dp(2), dp(6), dp(6)) }, 0) }
    }

    private fun confirm(title: String, msg: String, yes: () -> Unit) {
        if (!isFinishing) AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle(title).setMessage(msg)
            .setPositiveButton("بله") { _, _ -> yes() }.setNegativeButton("نه", null).show()
    }
    private fun bg(work: () -> Unit) { panelBusy = true; Thread { try { work() } catch (e: Exception) { ui.post { panelStatus(e.message ?: "خطا", true) } } finally { panelBusy = false } }.start() }

    private fun verifyToken(raw: String, rawEmail: String) {
        val token = raw.trim()
        panelStatus("بررسی توکن…")
        bg {
            val r = BpbCloud.verify(NetHttp(proxyPort()), token, rawEmail)
            ui.post {
                val v = r.value
                if (v == null) { val f = r.fail!!; State.log(Err.note(f.code, f.detail)); panelStatus(f.toString(), true); return@post }
                if (v.prefilled) emailInput?.setText(v.email)
                fun save(a: BpbPanel.Account) {
                    App.prefs(this).edit().putString(BpbPanel.TOKEN_KEY, token).putString(BpbPanel.ACCOUNT_KEY, a.id).putString(BpbPanel.EMAIL_KEY, v.email).apply()
                    tokenInput = null; emailInput = null; State.log("حساب کلادفلر پذیرفته شد: ${v.email} (${a.name})"); panelStatus("حساب کلادفلر پذیرفته شد: ${v.email}")
                }
                if (v.accounts.size == 1) save(v.accounts[0])
                else pick("حساب کلادفلر", v.accounts.map { Opt(it.id, it.name, it.id) }.toTypedArray(), "") { id -> save(v.accounts.first { it.id == id }) }
            }
        }
    }

    private fun deployPanel() {
        val p = App.prefs(this)
        val token = p.getString(BpbPanel.TOKEN_KEY, null) ?: return; val account = p.getString(BpbPanel.ACCOUNT_KEY, null) ?: return
        val email = p.getString(BpbPanel.EMAIL_KEY, null) ?: return
        panelStatus("در حال ساخت پنل BPB… (اسکریپت BPB)")
        bg {
            val worker = try { assets.open(BpbPanel.WORKER_ASSET).use { it.readBytes() } } catch (_: Exception) { null }
            val r = BpbCloud.deploy(NetHttp(proxyPort(), 60_000), token, account, email, worker) { s -> ui.post { panelStatus("در حال ساخت پنل BPB… ($s)") } }
            val panel = r.value
            ui.post {
                if (panel == null) { val f = r.fail!!; State.log(Err.note(f.code, f.detail)); panelStatus(f.toString(), true); return@post }
                App.prefs(this).edit().apply { panel.toMap().forEach { (k, v) -> putString(BpbPanel.PANEL_PREFIX + k, v) } }.apply()
                State.log("پنل BPB ساخته شد: ${panel.panelUrl}")
                panelStatus("پنل BPB ساخته شد — دریافت کانفیگ‌های آن… (زیردامنهٔ تازه گاهی ۱ تا ۵ دقیقه طول می‌کشد)")
                autoFetch(panel.subUrl)
            }
        }
    }

    /** بعد از ساختن پنل: چند بار (۱۰ ثانیه، بعد هر ۳۰ ثانیه، حداکثر ۵ بار) اشتراک را بخوان و کانفیگ‌ها را اضافه کن. */
    private fun autoFetch(url: String) = Thread {
        for (k in 0 until 5) {
            Thread.sleep(if (k == 0) 10_000L else 30_000L)
            val r = BpbCloud.fetchSub(NetHttp(proxyPort()), url)
            val v = r.value
            if (v != null) { ui.post { addConfigs(v, url) }; return@Thread }
            if (k == 4) ui.post { val f = r.fail!!; State.log(Err.note(f.code, f.detail)); panelStatus("پنل BPB ساخته شد؛ کانفیگ‌ها هنوز دریافت نشدند — چند دقیقهٔ دیگر «دریافت از پنل» را بزنید", true) }
        }
    }.start()

    private fun addConfigs(text: String?, fromUrl: String? = null) {
        val p = App.prefs(this)
        val m = BpbConfigs.merge(p.getString(BpbPanel.CONFIGS_KEY, ""), text)   // همان سرور (ServerKey) جای لینک قبلی‌اش
        p.edit().putString(BpbPanel.CONFIGS_KEY, m.stored).apply()
        State.log("${BpbPanel.MODE_TITLE}: " + BpbConfigs.addedText(m))
        panelStatus(BpbConfigs.addedText(m), m.added == 0 && m.total == 0)
        updateMode()
    }

    /** «افزودن کانفیگ BPB» از ردیف حالت: دریافت از پنل / چسباندن / پاک کردن. */
    private fun addBpbMenu() = pick("افزودن کانفیگ BPB", arrayOf(Opt("fetch", "دریافت از پنل", "نشانی اشتراک پنل BPB خودتان"), Opt("paste", "چسباندن کانفیگ", "لینک‌های vless:// trojan:// vmess:// ss:// یا base64"),
        Opt("clear", "پاک کردن همهٔ کانفیگ‌های BPB", "")), "") { id -> when (id) { "fetch" -> fetchConfigs(); "paste" -> pasteConfigs(); else -> clearConfigs() } }

    private fun input(title: String, hint: String, initial: String, multi: Boolean, ok: (String) -> Unit) {
        val e = android.widget.EditText(this).apply { this.hint = hint; setText(initial); textDirection = View.TEXT_DIRECTION_LTR; textSize = 13f
            if (multi) { minLines = 4; maxLines = 10; gravity = Gravity.TOP or Gravity.START } else setSingleLine(true) }
        val f = FrameLayout(this).apply { setPadding(dp(18), dp(8), dp(18), 0); addView(e) }
        if (!isFinishing) AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle(title).setView(f)
            .setPositiveButton("افزودن") { _, _ -> ok(e.text.toString()) }.setNegativeButton("بستن", null).show()
    }

    private fun fetchConfigs() {
        val panel = BpbPanel.Panel.from { App.prefs(this).getString(it, null) }
        input("دریافت از پنل", "https://…/sub/raw?app=xray", panel?.subUrl ?: "", false) { url ->
            panelStatus("دریافت از پنل…")
            bg {
                val r = BpbCloud.fetchSub(NetHttp(proxyPort()), url)
                val v = r.value; val f = r.fail
                ui.post { if (v != null) addConfigs(v, url) else if (f != null) { State.log(Err.note(f.code, f.detail)); panelStatus(f.toString(), true) } }
            }
        }
    }
    private fun pasteConfigs() = input("چسباندن کانفیگ", "vless://… trojan://… (هر خط یک لینک، یا base64)", "", true) { addConfigs(it) }
    private fun clearConfigs() = confirm("پاک کردن همهٔ کانفیگ‌های BPB", "همهٔ کانفیگ‌های ذخیره‌شدهٔ «${BpbPanel.MODE_TITLE}» پاک شوند؟") {
        App.prefs(this).edit().remove(BpbPanel.CONFIGS_KEY).apply(); State.log("همهٔ کانفیگ‌های BPB پاک شدند"); panelStatus(null); updateMode() }

    // ───────────── 0.12.2 pro features: انتخاب کانفیگ، سازندهٔ کانفیگ، تنظیمات پنل BPB ─────────────

    private fun choose(key: String) {
        App.prefs(this).edit().putString(BpbChoice.CHOSEN_KEY, key).apply()
        State.log("${BpbPanel.MODE_TITLE}: " + if (key == "") BpbChoice.AUTO else "اتصال با کانفیگ انتخاب‌شده")
        panelStatus(if (key == "") BpbChoice.AUTO else "کانفیگ انتخاب شد؛ حالت «${BpbPanel.MODE_TITLE}» فقط با همین وصل می‌شود")
    }

    private fun configMenu(l: FreeConfig.Link) {
        val k = BpbChoice.serverKey(l.raw)
        pick(BpbChoice.nameOf(l), arrayOf(Opt("use", "اتصال با این کانفیگ", "${l.proto} ${l.host}:${l.port}"), Opt("test", "آزمون", "دست‌دهی + درخواست واقعی از داخل Xray (دست‌کم ${BpbPanel.MIN_SCAN_SEC} ثانیه)"),
            Opt("rename", "تغییر نام", ""), Opt("copy", "کپی لینک", ""), Opt("delete", "حذف", "")), "") { id ->
            val p = App.prefs(this)
            when (id) {
                "use" -> choose(k)
                "test" -> testConfig(l)
                "copy" -> copy("BPB", l.raw)
                "rename" -> input("تغییر نام", "نام کانفیگ", BpbChoice.nameOf(l), false) { nm ->
                    if (nm.isNotBlank()) { p.edit().putString(BpbPanel.CONFIGS_KEY, BpbChoice.rename(p.getString(BpbPanel.CONFIGS_KEY, ""), k, nm)).apply(); panelStatus(null) } }
                "delete" -> confirm("حذف", "این کانفیگ حذف شود؟") {
                    val e = p.edit().putString(BpbPanel.CONFIGS_KEY, BpbChoice.delete(p.getString(BpbPanel.CONFIGS_KEY, ""), k))
                    if (p.getString(BpbChoice.CHOSEN_KEY, "") == k) e.putString(BpbChoice.CHOSEN_KEY, "")
                    e.apply(); panelStatus(null); updateMode() }
            }
        }
    }

    private fun testConfig(l: FreeConfig.Link) {
        if (State.status == State.S.Connecting) { panelStatus("هنگام اتصال آزمون نمی‌شود؛ بعد از اتصال یا قطع دوباره بزنید", true); return }
        bpbTesting = BpbChoice.serverKey(l.raw); panelStatus("آزمون «${BpbChoice.nameOf(l)}»…")
        bg {
            val r = try { BpbTester.test(this, l) { isFinishing } } finally { bpbTesting = null }
            ui.post { panelStatus(if (r.ok) "✓ ${BpbChoice.nameOf(l)}: خروجی ${r.detail} در ${r.ms} ms" else "✗ ${BpbChoice.nameOf(l)}: ${r.detail}", !r.ok) }
        }
    }

    /** فرم کوچک: برچسب + خانه (متن / عدد / چندخطی) یا کلید روشن‌خاموش یا فهرست. */
    private inner class Form {
        val box = LinearLayout(this@MainActivity).apply { orientation = LinearLayout.VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(18), dp(6), dp(18), dp(6)) }
        val get = LinkedHashMap<String, () -> String>()
        fun header(t: String) = box.addView(tv(t, 14f, Neon.SKY, true).apply { setPadding(0, dp(12), 0, dp(2)) })
        private fun label(t: String) = box.addView(tv(t, 12f, DIM).apply { setPadding(0, dp(6), 0, 0); textDirection = View.TEXT_DIRECTION_ANY_RTL })
        fun text(key: String, t: String, v: String, multi: Boolean = false, number: Boolean = false) {
            label(t)
            val e = android.widget.EditText(this@MainActivity).apply { setText(v); textDirection = View.TEXT_DIRECTION_LTR; setTextColor(FG); textSize = 13f
                inputType = if (number) android.text.InputType.TYPE_CLASS_NUMBER else android.text.InputType.TYPE_CLASS_TEXT or android.text.InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS or
                    (if (multi) android.text.InputType.TYPE_TEXT_FLAG_MULTI_LINE else 0)
                if (multi) { minLines = 2; maxLines = 8; gravity = Gravity.TOP or Gravity.START } else setSingleLine(true) }
            box.addView(e, LinearLayout.LayoutParams(-1, -2)); get[key] = { e.text.toString() }
        }
        fun bool(key: String, t: String, v: Boolean) {
            val sw = android.widget.Switch(this@MainActivity).apply { text = t; isChecked = v; setTextColor(FG); textSize = 13f; setPadding(0, dp(6), 0, dp(6)) }
            box.addView(sw, LinearLayout.LayoutParams(-1, -2)); get[key] = { if (sw.isChecked) "1" else "0" }
        }
        fun choice(key: String, t: String, opts: List<String>, v: String) {
            label(t)
            val all = if (v in opts || v.isEmpty()) opts else opts + v
            val sp = spinner(all.toTypedArray()).apply { setSelection(maxOf(0, all.indexOf(v))) }
            box.addView(sp, LinearLayout.LayoutParams(-1, -2)); get[key] = { all[sp.selectedItemPosition.coerceIn(0, all.size - 1)] }
        }
        fun values() = get.mapValues { it.value() }
        fun dialog(title: String) = AlertDialog.Builder(this@MainActivity, android.R.style.Theme_Material_Dialog_Alert).setTitle(title).setView(ScrollView(this@MainActivity).apply { addView(box) })
    }

    /** «ساخت کانفیگ»: پیش‌فرض‌ها از پنل (میزبان، UUID / رمز Trojan از تنظیمات یا پنل یا کانفیگ‌های ذخیره‌شده). */
    private fun openBuilder() {
        val p = App.prefs(this)
        val panel = BpbPanel.Panel.from { p.getString(it, null) }
        val stored = p.getString(BpbPanel.CONFIGS_KEY, "")
        val host = panel?.host ?: BpbConfigs.links(stored).firstOrNull()?.tlsSni?.lowercase() ?: ""
        val r = java.security.SecureRandom()
        val f = Form()
        f.choice("proto", "پروتکل", listOf("vless", "trojan"), "vless")
        f.text("address", "نشانی (IP تمیز یا دامنه)", host)
        f.text("port", "پورت (TLS: ${BpbBuilder.TLS_PORTS.joinToString(" ")} • بدون TLS: ${BpbBuilder.PLAIN_PORTS.joinToString(" ")})", "443", number = true)
        f.choice("tls", "TLS", listOf("خودکار (از پورت)", "روشن", "خاموش"), "خودکار (از پورت)")
        f.text("sni", "SNI", host); f.text("host", "Host", host)
        f.text("path", "مسیر ws (خالی = /vl/… یا /tr/… تصادفی)", "")
        f.text("ed", "Early data (۰ = خاموش)", BpbBuilder.EARLY_DATA.toString(), number = true)
        f.choice("fp", "اثر انگشت", BpbBuilder.FINGERPRINTS, "chrome")
        f.choice("alpn", "ALPN", BpbBuilder.ALPNS, "http/1.1")
        f.bool("insecure", "allowInsecure", false)
        f.bool("frag", "فرگمنت", false)
        f.choice("fragPackets", "فرگمنت — بسته‌ها", FreeConfig.FRAG_PACKETS, "tlshello")
        f.text("fragLength", "فرگمنت — طول", "100-200"); f.text("fragInterval", "فرگمنت — فاصله", "1-1")
        f.text("name", "نام کانفیگ", "")
        fun spec(): BpbBuilder.Spec {
            val v = f.values(); val proto = v["proto"] ?: "vless"; val port = v["port"]?.trim()?.toIntOrNull() ?: -1
            return BpbBuilder.Spec(proto, BpbBuilder.credFor(proto, bpbSettings, panel, stored), v["address"] ?: "", port,
                when (v["tls"]) { "روشن" -> true; "خاموش" -> false; else -> BpbBuilder.tlsFor(port) }, v["sni"] ?: "", v["host"] ?: "",
                (v["path"] ?: "").trim().ifEmpty { BpbBuilder.randomPath(proto, r) }, v["ed"]?.trim()?.toIntOrNull() ?: -1, v["fp"] ?: "chrome", v["alpn"] ?: "http/1.1",
                v["insecure"] == "1", v["frag"] == "1", v["fragPackets"] ?: "tlshello", (v["fragLength"] ?: "").trim(), (v["fragInterval"] ?: "").trim(), v["name"] ?: "")
        }
        fun built(ok: (String) -> Unit) { val o = BpbBuilder.build(spec())
            if (o.link != null) ok(o.link) else { State.log(Err.note(Err.BpbBuildFailed, o.why)); panelStatus("[${Err.BpbBuildFailed}] ${Err.title(Err.BpbBuildFailed)} — ${o.why}", true) } }
        if (isFinishing) return
        f.dialog("ساخت کانفیگ").setPositiveButton("ذخیره در کانفیگ‌های BPB") { _, _ -> built { addConfigs(it) } }
            .setNeutralButton("کپی لینک") { _, _ -> built { copy("BPB", it) } }.setNegativeButton("بستن", null).show()
    }

    private fun panelSession(): BpbPanelApi.Session? {
        val p = App.prefs(this)
        val panel = BpbPanel.Panel.from { p.getString(it, null) } ?: return null
        val base = BpbPanelApi.base(panel)
        bpbSession?.takeIf { it.base == base }?.let { return it }
        return BpbPanelApi.Session(NetHttp(proxyPort()), base, panel.email, panel.password).also { bpbSession = it }
    }
    private fun <T> fail(o: BpbPanelApi.Out<T>) { State.log(Err.note(o.code ?: Err.BpbLoginFailed, o.detail)); panelStatus(o.toString(), true) }

    /** «ورود به پنل» / «دریافت تنظیمات»: GET panel/settings. */
    private fun loadSettings(then: (() -> Unit)? = null) {
        val s = panelSession() ?: return
        panelStatus("ورود به پنل…")
        bg {
            val r = s.run { BpbPanelApi.read(NetHttp(proxyPort()), s.base, it) }
            ui.post { if (r.value == null) fail(r) else { bpbSettings = r.value; storeCreds(r.value); panelStatus("تنظیمات پنل BPB دریافت شد"); then?.invoke() } }
        }
    }
    /** UUID / رمز Trojan تنظیمات در پنل ذخیره‌شده (برای سازندهٔ کانفیگ). */
    private fun storeCreds(s: Map<String, Any?>) {
        val p = App.prefs(this); val panel = BpbPanel.Panel.from { p.getString(it, null) } ?: return
        val n = BpbPanelApi.updatedPanel(panel, s)
        p.edit().apply { n.toMap().forEach { (k, v) -> putString(BpbPanel.PANEL_PREFIX + k, v) } }.apply()
    }

    private fun openSettings() {
        val read = bpbSettings ?: return loadSettings { openSettings() }
        val f = Form()
        for (sec in BpbFields.SECTIONS) {
            val fs = BpbFields.ALL.filter { it.section == sec && read.containsKey(it.key) }
            if (fs.isEmpty()) continue
            f.header("── $sec")
            for (x in fs) { val v = BpbFields.text(x, read[x.key])
                when (x.type) {
                    BpbFields.T.BOOL -> f.bool(x.key, x.label, v == "1")
                    BpbFields.T.CHOICE -> f.choice(x.key, x.label, x.options, v)
                    BpbFields.T.INT -> f.text(x.key, x.label, v, number = true)
                    BpbFields.T.TEXT -> f.text(x.key, x.label, v)
                    else -> f.text(x.key, x.label + (if (x.type == BpbFields.T.NOISES) " (هر خط: type packet delay count)" else " (هر خط یکی)"), v, multi = true)
                } }
        }
        if (isFinishing) return
        f.dialog("تنظیمات پنل BPB").setPositiveButton("ذخیرهٔ تنظیمات") { _, _ ->
            val (next, errs) = BpbFields.apply(read, f.values())
            if (errs.isNotEmpty()) { panelStatus("[${Err.BpbSaveFailed}] ${Err.title(Err.BpbSaveFailed)} — " + errs.joinToString("\n"), true); return@setPositiveButton }
            val rd = BpbFields.redeploys(read, next)
            if (rd.isEmpty()) saveSettings(next)
            else confirm("ذخیرهٔ تنظیمات", "با تغییر ${rd.joinToString("، ") { BpbFields.label(it) }} پنل خودش را دوباره روی کلادفلر می‌سازد" +
                (if ("securePath" in rd) " و نشانی پنل و اشتراک عوض می‌شود" else "") + ". ادامه؟") { saveSettings(next) }
        }.setNegativeButton("بستن", null).show()
    }

    private fun saveSettings(next: LinkedHashMap<String, Any?>) {
        val s = panelSession() ?: return
        panelStatus("ذخیرهٔ تنظیمات…")
        bg {
            val r = s.run { BpbPanelApi.save(NetHttp(proxyPort()), s.base, it, next) }
            if (!r.ok) { ui.post { fail(r) }; return@bg }
            ui.post { bpbSettings = next; storeCreds(next); bpbSession = null }
            refetchAfterPanelChange("تنظیمات ذخیره شد")
        }
    }

    private fun panelPost(what: String, done: String) {
        val s = panelSession() ?: return
        panelStatus("در حال انجام…")
        bg {
            val r = s.run { BpbPanelApi.post(NetHttp(proxyPort()), s.base, it, what) }
            if (!r.ok) { ui.post { fail(r) }; return@bg }
            if (what == "reset-settings") { ui.post { bpbSettings = null; bpbSession = null }; refetchAfterPanelChange(done, reload = true) }
            else ui.post { panelStatus(done) }
        }
    }

    /** بعد از ذخیره / پیش‌فرض: (دوباره خواندن تنظیمات) و دریافت دوبارهٔ اشتراک از نشانی (شاید تازهٔ) پنل؛ Worker گاهی چند ثانیه برای ساخت دوباره لازم دارد. */
    private fun refetchAfterPanelChange(done: String, reload: Boolean = false) {
        if (reload) {
            val s = panelSession()
            val rr = s?.run { BpbPanelApi.read(NetHttp(proxyPort()), s.base, it) }
            rr?.value?.let { v -> ui.post { bpbSettings = v; storeCreds(v) } }
        }
        Thread.sleep(1500)
        val panel = BpbPanel.Panel.from { App.prefs(this).getString(it, null) } ?: return
        for (k in 0 until 4) {
            val f = BpbCloud.fetchSub(NetHttp(proxyPort()), panel.subUrl)
            val v = f.value
            if (v != null) { ui.post { val p = App.prefs(this); val m = BpbConfigs.merge(p.getString(BpbPanel.CONFIGS_KEY, ""), v)
                p.edit().putString(BpbPanel.CONFIGS_KEY, m.stored).apply(); updateMode()
                State.log("$done؛ کانفیگ‌ها دوباره دریافت شدند (${m.total})"); panelStatus("تنظیمات ذخیره شد؛ کانفیگ‌ها دوباره دریافت شدند (${m.total})") }; return }
            Thread.sleep(5000)
        }
        ui.post { panelStatus("$done؛ کانفیگ‌ها هنوز دریافت نشدند — چند لحظهٔ دیگر «دریافت از پنل» را بزنید", true) }
    }

    private fun changePassword() {
        val panel = BpbPanel.Panel.from { App.prefs(this).getString(it, null) } ?: return
        input("تغییر رمز پنل", "دست‌کم ۸ نویسه، حرف بزرگ + کوچک + رقم", "", false) { np ->
            BpbPanelApi.passwordWhy(np, panel.password)?.let { panelStatus("[${Err.BpbSaveFailed}] $it", true); return@input }
            val s = panelSession() ?: return@input
            panelStatus("تغییر رمز پنل…")
            bg {
                val r = s.run { BpbPanelApi.password(NetHttp(proxyPort()), s.base, it, panel.email, np, panel.password) }
                ui.post {
                    if (!r.ok) { fail(r); return@post }
                    val p = App.prefs(this); p.edit().putString(BpbPanel.PANEL_PREFIX + "password", np).apply()
                    s.newPassword(np); State.log("رمز پنل BPB عوض شد"); panelStatus("رمز پنل عوض شد")
                }
            }
        }
    }

    /** گزارش عیب‌یابی (DiagReport ویندوز). */
    private fun diagReport(): String {
        val s = Split.load(this); val m = MODES[modeIdx]
        val logs = synchronized(State.logs) { State.logs.takeLast(40).joinToString("\n") }
        return "RahVPN Android $VERSION+${BuildConfig.GIT_SHA} • Android ${Build.VERSION.RELEASE} (API ${Build.VERSION.SDK_INT}) • ${Build.SUPPORTED_ABIS.firstOrNull()} • " +
            java.text.SimpleDateFormat("yyyy-MM-dd HH:mm", java.util.Locale.US).format(java.util.Date()) + "\n" +
            "حالت: $m • ایران مستقیم: ${App.prefs(this).getBoolean("irDirect", true)} • جداسازی: ${s.apps.size} برنامه/${s.domains.size} سایت • IPv6: ${Candidate.hasIPv6(this)}\n" +
            "— کدهای خطا —\n${Err.report()}\n— لاگ برنامه —\n$logs"
    }
    private fun copyReport() {
        val cm = getSystemService(android.content.ClipboardManager::class.java)
        cm.setPrimaryClip(android.content.ClipData.newPlainText("RahVPN", diagReport()))
        State.log("گزارش عیب‌یابی کپی شد؛ در تلگرام برای ما بفرستید.")
        android.widget.Toast.makeText(this, "گزارش کپی شد", android.widget.Toast.LENGTH_SHORT).show()
    }
    private fun shareReport() {
        try { startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, diagReport()), "گزارش عیب‌یابی")) } catch (_: Exception) { }
    }

    private fun show(i0: Int) {
        val i = ProSections.page(i0, pro)
        tab = i
        pages.forEachIndexed { j, p -> p.visibility = if (j == i) View.VISIBLE else View.GONE }
        navs.forEachIndexed { j, n -> n.active = j == (if (i == ProSections.PANELS) ProSections.HOME else i) }
        // 0.12.2: نوار بخش‌ها فقط با «حرفه‌ای» و فقط روی «اتصال» / «پنل‌ها»
        if (::sectionBar.isInitialized) {
            sectionBar.visibility = if (pro && (i == ProSections.HOME || i == ProSections.PANELS)) View.VISIBLE else View.GONE
            sectionTabs.forEachIndexed { k, n -> n.active = (k == 1) == (i == ProSections.PANELS); sectionLabels[k].setTextColor(if (n.active) Neon.SKY else DIM) }
        }
        if (i == ProSections.PANELS) renderPanels()
        android.util.Log.i("RahVPN", "RAH_PAGE page=$i pro=$pro modes=${chips.count { it.visibility == View.VISIBLE }}")   // 0.12.2: smoke test
        if (i == 1) logScroll.post { logScroll.fullScroll(View.FOCUS_DOWN) }
    }

    private fun spinner(items: Array<String>) = Spinner(this).apply {
        setPopupBackgroundDrawable(ColorDrawable(CARD))
        adapter = object : ArrayAdapter<String>(this@MainActivity, android.R.layout.simple_spinner_item, items) {
            override fun getView(p: Int, v: View?, g: ViewGroup) = (super.getView(p, v, g) as TextView).apply {
                setTextColor(FG); textSize = 14f; textDirection = View.TEXT_DIRECTION_RTL
                isSingleLine = false; maxLines = 2; ellipsize = null; setHorizontallyScrolling(false) }
            override fun getDropDownView(p: Int, v: View?, g: ViewGroup) = (super.getDropDownView(p, v, g) as TextView).apply {
                setTextColor(FG); textSize = 15f; setPadding(dp(14), dp(12), dp(14), dp(12)); textDirection = View.TEXT_DIRECTION_RTL
                isSingleLine = false; maxLines = 2; ellipsize = null; setHorizontallyScrolling(false) }
        }
    }

    private fun selectMode(i: Int, save: Boolean) {
        modeIdx = i.coerceIn(0, ProSections.modeCount(pro) - 1)
        if (save) App.prefs(this).edit().putInt("mode", modeIdx).apply()
        updateMode()
    }

    /** انتخاب کشور فقط در حالت Psiphon؛ هشدار IPv6 فقط در حالت NAT64؛ گزینه‌ها و توضیح Outline / مستقیم / Hybrid (UpdateRegion ویندوز). */
    private fun updateMode() {
        if (!::region.isInitialized || !::v6warn.isInitialized) return
        chips.forEachIndexed { j, c -> c.chosen = j == modeIdx }
        val m = Mode.values()[modeIdx]
        region.visibility = if (m == Mode.Psiphon) View.VISIBLE else View.GONE
        val v6 = Candidate.hasIPv6(this)
        v6warn.visibility = if (m == Mode.Foreign && !v6) View.VISIBLE else View.GONE
        val rah = m == Mode.Outline || m == Mode.Direct
        buildOpts(m)
        modeNote.visibility = if (rah || m == Mode.Hybrid) View.VISIBLE else View.GONE
        if (m == Mode.Hybrid) modeNote.text = HYBRID_NOTE
        if (m == Mode.Free) { modeNote.visibility = View.VISIBLE; modeNote.text = FREE_NOTE }
        else if (m == Mode.Bpb) { modeNote.visibility = View.VISIBLE; modeNote.text = BpbPanel.MODE_NOTE }
        else if (rah) {
            val o = App.methodOpts(this)
            val br = if (m == Mode.Direct) o.directBranch else o.outlineBranch
            modeNote.text = if (v6) (if (br == "psiphon") "IPv6 دارید؛ Psiphon از داخل راهبرد و دروازهٔ NAT64 وصل می‌شود." else "IPv6 دارید: شاخهٔ NAT64 (خروج از دروازهٔ خارجی، بدون سرور) هم مسابقه می‌دهد.")
                else (if (br == "nat64") "⚠ اینترنت شما IPv6 ندارد؛ «فقط NAT64» اجرا نمی‌شود. «Psiphon» یا «هر دو» را انتخاب کنید." else "اینترنت شما IPv6 ندارد؛ فقط شاخهٔ Psiphon (از داخل راهبرد عبور) اجرا می‌شود.")
        }
    }

    /**
     * زیر تراشهٔ حالت: بخش‌های «راه خروج / اتصال WARP» (Routes.sections) و، وقتی Psiphon انتخاب شده، کشور Psiphon؛
     * بعد گزینه‌های Outline (راهبرد TLS، DNS) یا اتصال مستقیم (راهبرد ByeDPI). هر ردیف با توضیح یک‌خطی.
     */
    private fun buildOpts(m: Mode) {
        optBox.removeAllViews()
        val secs = Routes.sections(m)
        if (secs.isEmpty() && m != Mode.Free && m != Mode.Bpb) { optBox.visibility = View.GONE; return }
        optBox.visibility = View.VISIBLE
        val o = App.methodOpts(this)
        fun row(label: String, list: Array<Opt>, cur: String, set: (MethodOpts, String) -> MethodOpts) {
            val sel = Methods.find(list, cur)
            val r = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; background = card(); setPadding(dp(14), dp(10), dp(14), dp(10)); isClickable = true }
            val top = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
            top.addView(tv(label, 12f, DIM, true), LinearLayout.LayoutParams(-2, -2))
            top.addView(tv(sel.title, 14f, FG, true).apply { gravity = Gravity.START; textDirection = View.TEXT_DIRECTION_RTL; setPaddingRelative(dp(10), 0, dp(6), 0) }, LinearLayout.LayoutParams(0, -2, 1f))
            top.addView(tv("▾", 14f, Neon.SKY), LinearLayout.LayoutParams(-2, -2))
            r.addView(top, LinearLayout.LayoutParams(-1, -2))
            if (sel.desc.isNotEmpty()) r.addView(tv(sel.desc, 11f, DIM).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(3), 0, 0) }, LinearLayout.LayoutParams(-1, -2))
            r.setOnClickListener {
                if (State.status != State.S.Off) return@setOnClickListener
                pick(label, list, sel.id) { id -> App.saveMethodOpts(this, set(App.methodOpts(this), id)); updateMode() }
            }
            optBox.addView(r, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(6) })
        }
        for (sec in secs) {
            row(sec.title, sec.options, o.pick(sec.key)) { x, id -> x.with(sec.key, id) }
            val rk = sec.regionKey ?: continue
            if (o.pick(sec.key) == "psiphon") row("کشور Psiphon", REGION_OPTS, o.route[rk] ?: "") { x, id -> x.with(rk, id) }
        }
        // 0.12.0 (free-route ویندوز): کشور «کانفیگ رایگان» در حالت خودش و در هر حالتی که راه خروجش کانفیگ رایگان است
        if (Routes.usesFree(m, o)) row("کشور کانفیگ", FreeConfig.OPTIONS, FreeConfig.country(o.route[Routes.FREE_COUNTRY_KEY])) { x, id -> x.with(Routes.FREE_COUNTRY_KEY, id) }
        // 0.12.2: «کانفیگ‌های BPB» — شمار کانفیگ‌های ذخیره‌شده؛ زدن = «افزودن کانفیگ BPB» (دریافت از پنل / چسباندن / پاک کردن)
        if (m == Mode.Bpb) {
            val n = BpbConfigs.count(App.prefs(this).getString(BpbPanel.CONFIGS_KEY, ""))
            val bpbOpts = arrayOf(Opt("n", "$n کانفیگ ذخیره شده", "از پنل BPB خودتان در بخش «پنل‌ها»، یا چسباندن لینک‌ها"))
            row("افزودن کانفیگ BPB", bpbOpts, "n") { x, _ -> x }
            optBox.getChildAt(optBox.childCount - 1).setOnClickListener { if (State.status == State.S.Off) addBpbMenu() }
        }
        when (m) {
            Mode.Direct -> row("راهبرد ByeDPI", Methods.DIRECT_STRATEGIES, o.directStrategy) { x, id -> x.copy(directStrategy = id) }
            Mode.Outline -> {
                row("راهبرد TLS", Methods.OUTLINE_TLS, o.outlineTls) { x, id -> x.copy(outlineTls = id) }
                row("DNS", Methods.OUTLINE_DNS, o.outlineDns) { x, id -> x.copy(outlineDns = id) }
            }
            else -> {}
        }
    }

    /** فهرست گزینه‌ها با عنوان و توضیح هر کدام (کومبوی OptCombo ویندوز). */
    private fun pick(title: String, list: Array<Opt>, cur: String, done: (String) -> Unit) {
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(12), dp(8), dp(12), dp(8)) }
        var dlg: AlertDialog? = null
        for (o in list) {
            val chosen = o.id == cur
            val c = LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL; setPadding(dp(12), dp(10), dp(12), dp(10)); isClickable = true
                background = Neon.glass(this@MainActivity, 12, if (chosen) Neon.alpha(Neon.CYAN, 34) else CARD, if (chosen) Neon.CYAN else Neon.GLASS_BORDER)
            }
            c.addView(tv(o.title, 14f, if (chosen) Neon.SKY else FG, true).apply { textDirection = View.TEXT_DIRECTION_RTL }, LinearLayout.LayoutParams(-1, -2))
            if (o.desc.isNotEmpty()) c.addView(tv(o.desc, 11.5f, DIM).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(2), 0, 0) }, LinearLayout.LayoutParams(-1, -2))
            c.setOnClickListener { dlg?.dismiss(); if (!chosen) done(o.id) }
            box.addView(c, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(6) })
        }
        if (isFinishing) return
        dlg = AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle(title).setView(ScrollView(this).apply { addView(box) })
            .setNegativeButton("بستن", null).show()
        dlg?.window?.decorView?.layoutDirection = View.LAYOUT_DIRECTION_RTL
    }

    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); setIntent(intent); handleIntent(intent) }

    /** برای تست خودکار: am start ... --ez autoconnect true [--ei mode N] [--es region XX] | --ez disconnect true */
    private fun handleIntent(i: Intent?) {
        if (i == null) return
        if (i.hasExtra("pro")) setPro(i.getBooleanExtra("pro", false))   // 0.12.2 تست خودکار: --ez pro true|false
        if (i.hasExtra("mode")) selectMode(ProSections.modeIndex(i.getIntExtra("mode", 0), pro), true)
        if (i.hasExtra("region")) {   // تست خودکار: --es region DE
            val code = i.getStringExtra("region") ?: ""
            val idx = REGIONS.indexOfFirst { it.first == code }.coerceAtLeast(0)
            region.setSelection(idx); App.prefs(this).edit().putString("psiphonRegion", REGIONS[idx].first).commit()
        }
        // برای اسکرین‌شات خودکار: --ez open_split true [--es tab sites] | --ez show_menu true | --ei page N
        if (i.hasExtra("page")) show(ProSections.page(i.getIntExtra("page", 0), pro))   // 0.12.2: «پنل‌ها» (3) فقط با «حرفه‌ای»
        if (i.getBooleanExtra("open_split", false)) { i.removeExtra("open_split"); openSplit(i.getStringExtra("tab")) }
        if (i.getBooleanExtra("show_menu", false)) { i.removeExtra("show_menu"); show(2) }
        if (i.getBooleanExtra("open_notifs", false)) { i.removeExtra("open_notifs"); bell.post { openNotes() } }
        if (i.getBooleanExtra("disconnect", false)) { i.removeExtra("disconnect"); RahVpnService.stop(this) }
        if (i.getBooleanExtra("autoconnect", false) && State.status == State.S.Off) { i.removeExtra("autoconnect"); connect() }
    }

    override fun onResume() { super.onResume(); State.listen(refresh); render(); lastRx = -1; ui.removeCallbacks(tick); ui.post(tick) }
    override fun onPause() { ui.removeCallbacks(tick); State.unlisten(refresh); super.onPause() }

    private fun toggle() { if (State.status == State.S.Off) connect() else RahVpnService.stop(this) }

    private fun connect() {
        if (State.remote?.deprecated == true) return
        val p = VpnService.prepare(this)
        if (p != null) startActivityForResult(p, 1) else RahVpnService.start(this, Mode.values()[modeIdx])
    }

    @Deprecated("Activity API")
    override fun onActivityResult(req: Int, res: Int, data: Intent?) {
        super.onActivityResult(req, res, data)
        if (req == 1 && res == RESULT_OK) RahVpnService.start(this, Mode.values()[modeIdx])
        else if (req == 1) State.log("مجوز VPN داده نشد")
    }

    private fun openSplit(tab: String? = null) = startActivity(Intent(this, SplitActivity::class.java).putExtra("tab", tab ?: "apps"))

    private fun renderSplit() {
        val s = Split.load(this)
        splitLine.visibility = if (s.active) View.VISIBLE else View.GONE
        if (s.active) splitLine.text = "جداسازی تونل: ${s.apps.size} برنامه، ${s.domains.size} سایت — " + if (s.only) "فقط این‌ها از تونل" else "این‌ها مستقیم"
    }

    private fun open(u: String) { try { startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(u))) } catch (_: Exception) { } }

    /** سرعت لحظه‌ای ترافیک این برنامه (موتورها و تونل زیر همین شناسهٔ کاربری اجرا می‌شوند). */
    private fun sampleSpeed() {
        if (!::downVal.isInitialized) return
        if (State.status != State.S.On) { downVal.text = "—"; upVal.text = "—"; pingVal.text = "—"; exitVal.text = "—"; exitTitle.text = "خروجی"; timeVal.text = "00:00:00"; lastRx = -1; return }
        pingVal.text = Latency.format(State.ping)
        exitVal.text = "${flag(State.exitLoc)} ${countryName(State.exitLoc)}".trim(); exitTitle.text = State.exitIp ?: "خروجی"
        if (onSince > 0) timeVal.text = clock((SystemClock.elapsedRealtime() - onSince) / 1000)
        val uid = Process.myUid(); val rx = TrafficStats.getUidRxBytes(uid); val tx = TrafficStats.getUidTxBytes(uid); val t = SystemClock.elapsedRealtime()
        if (rx < 0 || tx < 0) { downVal.text = "—"; upVal.text = "—"; return }
        if (lastRx >= 0 && t > lastT) {
            val dt = (t - lastT) / 1000.0
            downVal.text = speed(((rx - lastRx).coerceAtLeast(0) / dt).toLong()); upVal.text = speed(((tx - lastTx).coerceAtLeast(0) / dt).toLong())
        }
        lastRx = rx; lastTx = tx; lastT = t
    }

    /** خط زیر وضعیت: روش برنده و زمان اتصال، یا پیام جاری. */
    private fun renderSub() {
        if (!::sub.isInitialized) return
        sub.text = if (State.status == State.S.On && State.title.isNotEmpty()) "${State.title} · ${clock((SystemClock.elapsedRealtime() - onSince) / 1000)}" else State.info
    }

    private fun render() {
        when (State.status) {
            State.S.Off -> { orb.state = OrbButton.St.Off; status.text = "قطع"; status.setTextColor(FG); onSince = 0 }
            State.S.Connecting -> { orb.state = OrbButton.St.Connecting; status.text = "در حال اتصال…"; status.setTextColor(Neon.AMBER); onSince = 0 }
            State.S.NoNetwork -> { orb.state = OrbButton.St.Connecting; status.text = "منتظر شبکه"; status.setTextColor(Neon.RED); onSince = 0 }
            State.S.On -> { orb.state = OrbButton.St.On; if (State.noData) { status.text = NO_DATA_TEXT; status.setTextColor(Neon.RED) } else { status.text = "متصل"; status.setTextColor(Neon.SKY) }; if (onSince == 0L) onSince = SystemClock.elapsedRealtime() }
        }
        renderSub()
        val err = State.error
        errLine.visibility = if (err != null && State.status == State.S.Off) View.VISIBLE else View.GONE
        errLine.text = err ?: ""
        val idle = State.status == State.S.Off
        chips.forEach { it.isEnabled = idle }; region.isEnabled = idle
        renderSplit()
        logView.text = synchronized(State.logs) { if (State.logs.isEmpty()) "هنوز گزارشی نیست؛ بعد از اتصال اینجا پر می‌شود." else State.logs.joinToString("\n") }
        if (tab == 1) logScroll.post { logScroll.fullScroll(View.FOCUS_DOWN) }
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
    /**
     * 0.12.0: «درباره و مجوزها» — متن مجوز همهٔ نرم‌افزارها و موتورهای همراه برنامه (assets/licenses، فهرست در Licenses.FILES):
     * Aether AGPL-3.0، Psiphon GPL-3.0، Xray MPL-2.0، warpscout MIT، hev-socks5-tunnel MIT، Outline SDK Apache-2.0، ByeDPI MIT،
     * BPB-Warp-Scanner GPL-3.0، SenPaiScanner MIT، Free-v2ray-Configs MIT، Vazirmatn OFL و خود راه VPN GPL-3.0.
     */
    private fun openLicenses() {
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(12), dp(8), dp(12), dp(8)) }
        box.addView(tv("راه VPN نسخهٔ $VERSION — نرم‌افزار آزاد (GPL-3.0)، کد منبع: github.com/godplayerat-debug/RahVPN\nهر موتور همراه برنامه بدون تغییر و با مجوز خودش است:", 12.5f, DIM).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, 0, 0, dp(8)) })
        var dlg: AlertDialog? = null
        for ((file, title) in Licenses.FILES) {
            val c = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(12), dp(10), dp(12), dp(10)); isClickable = true; background = Neon.glass(this@MainActivity, 12, CARD, Neon.GLASS_BORDER) }
            c.addView(tv(title, 13.5f, FG, true).apply { textDirection = View.TEXT_DIRECTION_ANY_RTL }, LinearLayout.LayoutParams(-1, -2))
            c.addView(tv(file, 11f, DIM).apply { textDirection = View.TEXT_DIRECTION_LTR }, LinearLayout.LayoutParams(-1, -2))
            c.setOnClickListener { showLicense(file, title) }
            box.addView(c, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(6) })
        }
        if (isFinishing) return
        dlg = AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle("درباره و مجوزها").setView(ScrollView(this).apply { addView(box) })
            .setNegativeButton("بستن", null).show()
        dlg?.window?.decorView?.layoutDirection = View.LAYOUT_DIRECTION_RTL
    }
    private fun showLicense(file: String, title: String) {
        val text = try { assets.open("licenses/$file").bufferedReader().use { r -> val b = CharArray(Licenses.SHOW_MAX); val n = r.read(b); val more = r.read() >= 0
            String(b, 0, maxOf(0, n)) + if (more) "\n\n… (ادامه در assets/licenses/$file داخل APK)" else "" } } catch (e: Exception) { "پیدا نشد: $file" }
        val t = TextView(this).apply { this.text = text; textSize = 11f; setTextColor(FG); setPadding(dp(14), dp(10), dp(14), dp(10)); textDirection = View.TEXT_DIRECTION_LTR; setTextIsSelectable(true) }
        AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle(title).setView(ScrollView(this).apply { addView(t) }).setNegativeButton("بستن", null).show()
    }

    private fun openNotes() {
        val list = State.notes
        App.markSeen(this, list.map { it.seenKey })
        renderBell()
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(14), dp(8), dp(14), dp(8)) }
        if (list.isEmpty()) box.addView(tv("اعلانی نیست", 14f, DIM).apply { gravity = Gravity.CENTER; setPadding(0, dp(16), 0, dp(16)) }, LinearLayout.LayoutParams(-1, -2))
        for (n in list) {
            val c = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; background = Neon.glass(this@MainActivity, 12, CARD); setPadding(dp(12), dp(10), dp(12), dp(10)) }
            c.addView(tv(n.title, 15f, FG, true).apply { textDirection = View.TEXT_DIRECTION_RTL }, LinearLayout.LayoutParams(-1, -2))
            if (!n.date.isNullOrEmpty()) c.addView(tv(n.date, 11f, DIM).apply { textDirection = View.TEXT_DIRECTION_RTL }, LinearLayout.LayoutParams(-1, -2))
            if (n.message.isNotEmpty()) c.addView(tv(n.message, 13f, FG).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(4), 0, 0) }, LinearLayout.LayoutParams(-1, -2))
            n.url?.let { u -> c.addView(tv("باز کردن لینک", 13f, Neon.SKY, true).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(6), 0, dp(2)); setOnClickListener { open(u) } }, LinearLayout.LayoutParams(-1, -2)) }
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
                orb.isEnabled = false; showBanner("این نسخه منسوخ شده؛ برای دریافت نسخهٔ جدید بزنید", r.download)
                sub.text = r.deprecatedMsg ?: "این نسخه دیگر پشتیبانی نمی‌شود."
                if (!App.seen(this, "dep-$VERSION")) dialog("rah vpn", (r.deprecatedMsg ?: "این نسخه منسوخ شده است.") + "\n\n" + r.download)
                return
            }
            Updater.offer != null -> if (!Updater.busy) showBanner("نسخهٔ جدید ${Updater.offer!!.release.version} آمد — به‌روزرسانی", Updater.offer!!.release.htmlUrl)
            Remote.isNewer(r.latest) -> showBanner("نسخهٔ جدید ${r.latest} آمد — دانلود", r.download)
        }
        r.pendingMessage?.let { r.pendingMessage = null; dialog("rah vpn", it) }
    }

    private fun r_deprecated() = State.remote?.deprecated == true

    /** 0.11.2a: changelog + confirm → permission for installing → download/verify on a background thread (progress on the banner) → system installer. */
    private fun askUpdate() {
        val p = Updater.offer ?: return
        if (Updater.busy || isFinishing) return
        val mb = p.asset.size / 1048576
        AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle("به‌روزرسانی به ${p.release.version}")
            .setMessage(UpdatePlan.changelog(p.release.body) + "\n\nدانلود ($mb مگابایت، ${p.abi})، بررسی امضا و نصب؟ هنگام نصب اتصال قطع می‌شود.")
            .setPositiveButton("به‌روزرسانی") { _, _ ->
                if (!Updater.canInstall(this)) {
                    dialog("rah vpn", "برای نصب، اجازهٔ «نصب برنامه‌های ناشناس» را برای راه روشن کنید و دوباره روی نوار به‌روزرسانی بزنید.")
                    try { startActivity(Updater.unknownSourcesIntent(this)) } catch (_: Exception) { }
                    return@setPositiveButton
                }
                val app = applicationContext
                Thread {
                    val err = Updater.run(app, p) { pc -> ui.post { banner.text = "دانلود نسخهٔ ${p.release.version}… $pc٪" } }
                    ui.post {
                        banner.text = "نسخهٔ جدید ${p.release.version} آمد — به‌روزرسانی"
                        if (err != null) AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle("rah vpn").setMessage("$err. صفحهٔ دانلود باز شود؟")
                            .setPositiveButton("باز کن") { _, _ -> open(p.release.htmlUrl ?: Remote.RELEASES_PAGE) }.setNegativeButton("نه", null).show()
                    }
                }.start()
            }.setNegativeButton("بعداً", null).show()
    }

    private fun showBanner(text: String, url: String?) { banner.text = text; bannerUrl = url; banner.visibility = View.VISIBLE }
    private fun dialog(title: String, msg: String) {
        if (!isFinishing) AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle(title).setMessage(msg).setPositiveButton("باشه", null).show()
    }
}

/** متن با گرادیان فیروزه‌ای روشن (عنوان «rah vpn»). */
class GradientText(c: Context, text: String, sp: Float) : TextView(c) {
    init {
        this.text = text; textSize = sp; typeface = Typeface.create("sans-serif-medium", Typeface.BOLD)
        setTextColor(Neon.SKY); textDirection = View.TEXT_DIRECTION_LTR; letterSpacing = 0.02f
    }
    override fun onSizeChanged(w: Int, h: Int, ow: Int, oh: Int) {
        super.onSizeChanged(w, h, ow, oh)
        paint.shader = LinearGradient(0f, 0f, w.toFloat(), 0f, intArrayOf(Neon.CYAN, Neon.SKY, Color.rgb(196, 181, 253)), null, Shader.TileMode.CLAMP)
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

/**
 * 0.12.2: کشیدن افقی بین «اتصال» و «پنل‌ها» (بدون androidx؛ ViewPager-مانند). حرکت افقی‌تر از عمودی بیش از دو برابر touchSlop را از
 * فرزندان (ScrollView، تراشه‌ها) می‌گیرد و در پایان onSwipe(dx, dy) — تصمیم با ProSections.swipe.
 */
class SwipeFrame(c: Context) : FrameLayout(c) {
    var enabledNow: () -> Boolean = { false }
    var onSwipe: ((Float, Float) -> Unit)? = null
    var minPx = 160f
    private var x0 = 0f; private var y0 = 0f; private var taken = false
    private val slop = android.view.ViewConfiguration.get(c).scaledTouchSlop
    override fun onInterceptTouchEvent(e: android.view.MotionEvent): Boolean {
        if (!enabledNow()) return false
        when (e.actionMasked) {
            android.view.MotionEvent.ACTION_DOWN -> { x0 = e.x; y0 = e.y; taken = false }
            android.view.MotionEvent.ACTION_MOVE -> { val dx = e.x - x0; val dy = e.y - y0
                if (Math.abs(dx) > slop * 2 && Math.abs(dx) > 1.5f * Math.abs(dy)) { taken = true; return true } }
        }
        return false
    }
    override fun onTouchEvent(e: android.view.MotionEvent): Boolean {
        if (!enabledNow()) return false
        when (e.actionMasked) {
            android.view.MotionEvent.ACTION_DOWN -> { x0 = e.x; y0 = e.y; taken = true }
            android.view.MotionEvent.ACTION_UP -> { if (taken) onSwipe?.invoke(e.x - x0, e.y - y0); taken = false }
            android.view.MotionEvent.ACTION_CANCEL -> taken = false
        }
        return true
    }
}
