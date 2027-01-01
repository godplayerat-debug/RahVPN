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
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.AdapterView
import android.widget.ArrayAdapter
import android.widget.CheckBox
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.HorizontalScrollView
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Spinner
import android.widget.TextView
import android.widget.Toast

class MainActivity : Activity() {
    companion object {
        val BG = Color.rgb(4, 7, 24); val CARD = Color.rgb(13, 18, 44); val FG = Color.rgb(236, 254, 255); val DIM = Color.rgb(148, 184, 220)
        val GREEN = Color.rgb(52, 211, 153); val RED = Color.rgb(248, 113, 113); val AMBER = Color.rgb(245, 158, 11); val BLUE = Color.rgb(34, 211, 238)
        val MODES = arrayOf("خروجی غیرایرانی — سریع‌ترین روش واقعی", "خروجی غیرایرانی — سریع‌ترین روش واقعی", "سریع (WireGuard)", "پایدار (MASQUE)", "سایفون (Psiphon)",
            "دوتونله (Gool)", "بدون سرور — مستقیم (ByeDPI)", "ترکیبی (Hybrid)",
            "تور (Tor) — ناشناس‌تر، کندتر", "فایرفاکس (Firefox VPN)", "گوست (Ghostunnel)", "ویندسکرایب (Windscribe)", "پروتون (Proton VPN)", "سرور رایگان (کانفیگ)", "Veilora", "کانفیگ رایگان هوشمند — خروجی تمیز", "VPN Gate — سرور داوطلبانه", "TunnelBear — حساب رایگان")
        // MODES/CHIPS indices are Mode ordinals (saved mode); Veilora stays in the arrays but
        // Plan.visibleModes() hides its chip/settings row, SmartAi after it stays visible.
        /** نام کوتاه هر حالت روی تراشه‌ها (به ترتیب Mode). */
        val CHIPS = arrayOf(Glyph.Auto to "غیرایرانی", Glyph.Nat64 to "غیرایرانی", Glyph.WireGuard to "سریع", Glyph.Masque to "پایدار", Glyph.Psiphon to "سایفون",
            Glyph.Gool to "دوتونله", Glyph.Direct to "بدون سرور", Glyph.Hybrid to "ترکیبی",
            Glyph.Tor to "تور", Glyph.Fenix to "فایرفاکس", Glyph.Ghost to "گوست", Glyph.Windscribe to "Windscribe", Glyph.Proton to "Proton", Glyph.Free to "رایگان", Glyph.Veilora to "Veilora", Glyph.SmartAi to "هوشمند", Glyph.Free to "VPN Gate", Glyph.Free to "TunnelBear")
        /** توضیح حالت Hybrid زیر تراشه‌ها (HybridNote ویندوز). */
        const val HYBRID_NOTE = "ترکیبی: گوگل و یوتیوب از راه تمیز خودشان می‌روند؛ بقیهٔ سایت‌ها از سریع‌ترین راهی که جواب بدهد."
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

    private lateinit var banner: TextView; private lateinit var orb: PortalButton
    private lateinit var status: TextView; private lateinit var sub: TextView; private lateinit var methodLine: TextView
    private val chips = ArrayList<MethodChip>(); private var modeIdx = 0
    private val moreRows = ArrayList<View>(); private var moreShown = false
    private var lastTapMs = 0L   // debounce ضربهٔ تند روی تراشه/دکمهٔ اتصال (ModeUiPlan.tapAllowed)
    private lateinit var region: Spinner; private lateinit var v6warn: TextView; private lateinit var splitLine: TextView
    private lateinit var optBox: LinearLayout; private lateinit var modeNote: TextView
    private lateinit var downVal: TextView; private lateinit var upVal: TextView; private lateinit var pingVal: TextView
    private lateinit var exitVal: TextView; private lateinit var exitTitle: TextView; private lateinit var timeVal: TextView; private lateinit var errLine: TextView
    private lateinit var bell: BellView; private var lastUnread = -1
    private lateinit var logView: TextView; private lateinit var logScroll: ScrollView
    private lateinit var pages: Array<View>; private lateinit var navs: Array<NavIcon>; private var tab = 0
    private var bannerUrl: String? = null
    private val refresh: () -> Unit = { render() }
    // بخش‌های روش‌های تازه: سهمیهٔ خوانده‌شدهٔ Ghostunnel، کار پس‌زمینهٔ در حال انجام
    private var ghostQuota: String? = null; private var ghostQuotaTried = false
    private var fenixCountriesAt = 0L; private var fenixCountriesLoading = false
    private var veiloraQuota: String? = null; private var veiloraQuotaTried = false
    private var windsSyncTried = false
    private var busy = false
    private val settingHints = ArrayList<Pair<Mode, TextView>>()

    // شمارندهٔ سرعت و زمان اتصال (هر ثانیه)
    private val ui = Handler(Looper.getMainLooper())
    private var lastRx = -1L; private var lastTx = -1L; private var lastT = 0L; private var onSince = 0L
    private val tick = object : Runnable { override fun run() { sampleSpeed(); renderSub(); ui.postDelayed(this, 1000) } }

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()
    private fun tv(text: String, sp: Float, color: Int, bold: Boolean = false) = TextView(this).apply {
        this.text = text; textSize = sp; setTextColor(color); if (bold) typeface = Typeface.DEFAULT_BOLD
    }
    private fun card() = Portal.glass(this, 20)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.statusBarColor = Portal.BG_TOP; window.navigationBarColor = Portal.BG_BOTTOM
        modeIdx = Plan.effectiveMode(Mode.values().getOrElse(App.savedMode(this)) { Mode.Foreign }).ordinal.coerceIn(0, MODES.size - 1)

        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; background = Portal.bg(); layoutDirection = View.LAYOUT_DIRECTION_RTL
        }

        // سربرگ: لوگو + «rah vpn»، زنگولهٔ اعلان‌ها
        val head = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setPadding(dp(20), dp(14), dp(16), dp(4)) }
        val logo = ImageView(this).apply {
            setImageResource(R.drawable.rah_logo); scaleType = ImageView.ScaleType.FIT_CENTER; contentDescription = "rah vpn"
            background = Portal.glass(this@MainActivity, 14, Color.argb(30, 34, 211, 238), Color.argb(120, 34, 211, 238)); setPadding(dp(4), dp(4), dp(4), dp(4))
        }
        head.addView(logo, LinearLayout.LayoutParams(dp(46), dp(46)))
        val titles = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; gravity = Gravity.RIGHT; setPadding(dp(12), 0, dp(12), 0) }
        val title = GradientText(this, "راه‌وی‌پی‌ان", 24f)
        titles.addView(title, LinearLayout.LayoutParams(-2, -2))
        titles.addView(tv("RahVPN · v$VERSION", 11f, DIM).apply { textDirection = View.TEXT_DIRECTION_LTR })
        head.addView(titles, LinearLayout.LayoutParams(0, -2, 1f))
        bell = BellView(this).apply { contentDescription = "اعلان‌ها"; setOnClickListener { openNotes() } }
        head.addView(bell, LinearLayout.LayoutParams(dp(36), dp(36)))
        root.addView(head, LinearLayout.LayoutParams(-1, -2))

        banner = tv("", 13f, AMBER, true).apply {
            gravity = Gravity.CENTER; visibility = View.GONE; setPadding(dp(12), dp(8), dp(12), dp(8))
            background = Portal.glass(this@MainActivity, 12, Color.argb(30, 245, 158, 11), Color.argb(90, 245, 158, 11))
        }
        banner.setOnClickListener { if (Updater.offer != null && !r_deprecated()) askUpdate() else bannerUrl?.let { open(it) } }
        root.addView(banner, LinearLayout.LayoutParams(-1, -2).apply { setMargins(dp(20), dp(6), dp(20), 0) })

        val content = FrameLayout(this)
        pages = arrayOf(homePage(), logPage(), settingsPage())
        for (p in pages) content.addView(p, FrameLayout.LayoutParams(-1, -1))
        root.addView(content, LinearLayout.LayoutParams(-1, 0, 1f))

        // نوار پایین: خانه، گزارش، تنظیمات
        val nav = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL
            background = Portal.glass(this@MainActivity, 22, Color.argb(22, 255, 255, 255)); setPadding(dp(8), 0, dp(8), 0)
        }
        navs = arrayOf(NavIcon(this, NavIcon.HOME), NavIcon(this, NavIcon.STATS), NavIcon(this, NavIcon.SETTINGS))
        navs.forEachIndexed { i, n -> n.setOnClickListener { show(i) }; nav.addView(n, LinearLayout.LayoutParams(0, dp(62), 1f)) }
        root.addView(nav, LinearLayout.LayoutParams(-1, dp(64)).apply { setMargins(dp(16), dp(6), dp(16), dp(12)) })

        setContentView(root)
        show(0)
        updateMode()
        if (Build.VERSION.SDK_INT >= 33) requestPermissions(arrayOf("android.permission.POST_NOTIFICATIONS"), 2)
        handleIntent(intent)
    }

    /** صفحهٔ اصلی ۰٫۱۳ «پورتال» (گزینهٔ ۴ مالک): پورتال دکمهٔ اتصال، روش‌ها دایره‌های نئونی زیر آن. */
    private fun homePage(): View {
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(0, dp(4), 0, dp(12)) }

        val dm = resources.displayMetrics
        val stageH = PortalPlan.stageHeightDp((dm.heightPixels / dm.density).toInt())
        val reduced = App.prefs(this).getBoolean("reducedMotion", false)
        orb = PortalButton(this).apply {
            contentDescription = "اتصال"; reducedMotion = reduced; setOnClickListener { toggle() }
        }
        val stage = PortalStage(this)
        val portalPx = dp(PortalPlan.portalDp(stageH))
        stage.addView(orb, FrameLayout.LayoutParams(portalPx, portalPx))
        col.addView(stage, LinearLayout.LayoutParams(-1, dp(stageH)))

        status = tv("قطع است", 30f, FG, true).apply { gravity = Gravity.CENTER }
        sub = tv("برای اتصال، روی خورشید وسط صفحه بزنید", 13.5f, DIM).apply { gravity = Gravity.CENTER; textDirection = View.TEXT_DIRECTION_ANY_RTL; setPadding(dp(20), dp(2), dp(20), 0) }
        col.addView(status, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(2) }); col.addView(sub, LinearLayout.LayoutParams(-1, -2))
        errLine = tv("", 12f, Portal.RED).apply { gravity = Gravity.CENTER; textDirection = View.TEXT_DIRECTION_ANY_RTL; setPadding(dp(20), dp(2), dp(20), 0); visibility = View.GONE }
        col.addView(errLine, LinearLayout.LayoutParams(-1, -2))

        // روش اتصال: سربرگ + شبکهٔ دایره‌های نئونی (سه‌تا در هر ردیف، مثل طرح پورتال)
        val mHead = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setPadding(dp(20), dp(14), dp(20), dp(2)) }
        mHead.addView(tv("روش اتصال", 16f, FG, true).apply { textDirection = View.TEXT_DIRECTION_RTL }, LinearLayout.LayoutParams(0, -2, 1f))
        val chipModes = Plan.visibleModes().map { it.ordinal }
        mHead.addView(tv("«خروجی غیرایرانی» سریع‌ترین روش واقعی را خودش پیدا می‌کند", 11.5f, DIM).apply { textDirection = View.TEXT_DIRECTION_RTL }, LinearLayout.LayoutParams(-2, -2))
        col.addView(mHead, LinearLayout.LayoutParams(-1, -2))
        chipModes.chunked(3).forEachIndexed { rowNo, rowIdx ->
            val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(12), 0, dp(12), 0) }
            for (i in rowIdx) {
                val (g, name) = CHIPS[i]
                val c = MethodChip(this, g, name, i).apply { setOnClickListener {
                    val now = SystemClock.elapsedRealtime()
                    if (!ModeUiPlan.tapAllowed(lastTapMs, now)) return@setOnClickListener
                    lastTapMs = now
                    when (ModeUiPlan.chipTap(State.status == State.S.Off, i == modeIdx)) {
                        ModeUiPlan.ChipTap.Select -> selectMode(i, true)
                        ModeUiPlan.ChipTap.Switch -> switchMode(i)
                        ModeUiPlan.ChipTap.Already -> if (State.status != State.S.Off) toast("«${MODES[i]}» انتخاب شده است؛ تنظیماتش پایین همین صفحه است")
                    }
                } }
                chips.add(c); row.addView(c, LinearLayout.LayoutParams(0, dp(96), 1f))
            }
            repeat(3 - rowIdx.size) { row.addView(View(this), LinearLayout.LayoutParams(0, dp(96), 1f)) }
            // آماده‌ها اول؛ بقیه زیر «بیشتر» (owner 2027-01-01: only ready methods on the main page)
            if (rowNo >= 2) { row.visibility = View.GONE; moreRows.add(row) }
            col.addView(row, LinearLayout.LayoutParams(-1, -2))
        }
        val moreBtn = tv("بیشتر ▾", 13f, Portal.CYAN, true).apply {
            gravity = Gravity.CENTER; setPadding(dp(20), dp(6), dp(20), dp(6))
            setOnClickListener {
                moreShown = !moreShown
                moreRows.forEach { it.visibility = if (moreShown) View.VISIBLE else View.GONE }
                text = if (moreShown) "کمتر ▴" else "بیشتر ▾"
            }
        }
        col.addView(moreBtn, LinearLayout.LayoutParams(-1, -2))
        // روش انتخاب‌شده همیشه با نام کامل دیده می‌شود تا کاربر بین دایره‌ها گم نشود
        methodLine = tv("", 13.5f, Portal.CYAN, true).apply {
            gravity = Gravity.CENTER; textDirection = View.TEXT_DIRECTION_RTL; setPadding(dp(20), dp(4), dp(20), 0)
        }
        col.addView(methodLine, LinearLayout.LayoutParams(-1, -2))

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
        // گزینه‌های اتصال مستقیم (شاخه، راهبرد) و توضیح حالت (IPv6 / Hybrid)
        optBox = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; visibility = View.GONE }
        opts.addView(optBox, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(10) })
        modeNote = tv("", 12f, AMBER).apply { visibility = View.GONE; textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(8), 0, 0) }
        opts.addView(modeNote, LinearLayout.LayoutParams(-1, -2))
        splitLine = tv("", 12f, Portal.LILAC).apply { visibility = View.GONE; textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(8), 0, 0); setOnClickListener { openSplit() } }
        opts.addView(splitLine, LinearLayout.LayoutParams(-1, -2))
        col.addView(opts, LinearLayout.LayoutParams(-1, -2))

        // کارت‌های سرعت
        val stats = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(16), 0, dp(16), 0) }
        downVal = statCard(stats, "دریافت", ArrowBadge(this, false)); upVal = statCard(stats, "ارسال", ArrowBadge(this, true)); pingVal = statCard(stats, "تأخیر", null)
        col.addView(stats, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(18) })
        // خروجی (پرچم، کشور، IP) و مدت اتصال
        val info = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(16), 0, dp(16), 0) }
        exitVal = statCard(info, "کشور خروجی", null); exitTitle = (exitVal.parent as LinearLayout).getChildAt(0) as TextView
        timeVal = statCard(info, "مدت اتصال", null)
        col.addView(info, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })

        // ورود روشن به مرورگر امن جدا (لازم نیست در تنظیمات دنبالش بگردید)
        val browserRow = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; isClickable = true
            background = Portal.glass(this@MainActivity, 18, Color.argb(34, 168, 85, 247), Color.argb(110, 196, 181, 253))
            setPadding(dp(16), dp(13), dp(16), dp(13)); contentDescription = "مرورگر امن جدا"
            setOnClickListener { startActivity(Intent(this@MainActivity, BrowserActivity::class.java)) }
        }
        val browserTexts = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        browserTexts.addView(tv("مرورگر امن جدا", 15f, FG, true).apply { textDirection = View.TEXT_DIRECTION_RTL })
        browserTexts.addView(tv("هر مرورگر روش و هویت جدا دارد؛ بدون روشش هیچ صفحه‌ای باز نمی‌شود", 11.5f, DIM)
            .apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(2), 0, 0) })
        browserRow.addView(browserTexts, LinearLayout.LayoutParams(0, -2, 1f))
        browserRow.addView(tv("‹", 20f, Portal.LILAC, true))
        col.addView(browserRow, LinearLayout.LayoutParams(-1, -2).apply { setMargins(dp(16), dp(12), dp(16), 0) })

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
        col.addView(tv("گزارش اتصال", 18f, FG, true).apply { setPadding(dp(4), 0, dp(4), dp(2)) })
        col.addView(tv("اگر اتصال مشکل داشت، از «تنظیمات» همین گزارش را برای ما بفرستید.", 12f, DIM)
            .apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(dp(4), 0, dp(4), dp(8)) })
        logView = tv("", 11.5f, DIM).apply { setPadding(dp(12), dp(10), dp(12), dp(10)); textDirection = View.TEXT_DIRECTION_ANY_RTL; setTextIsSelectable(true) }
        logScroll = ScrollView(this).apply { background = card(); addView(logView) }
        col.addView(logScroll, LinearLayout.LayoutParams(-1, 0, 1f))
        return col
    }

    /** صفحهٔ تنظیمات: گروه‌بندی ساده — مرورگر، اتصال، حساب روش‌ها، پایداری، برنامه. */
    private fun settingsPage(): View {
        val col = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(8), dp(16), dp(16)) }
        col.addView(tv("تنظیمات", 20f, FG, true).apply { setPadding(dp(4), 0, dp(4), dp(4)) })
        fun section(title: String) {
            col.addView(tv(title, 13f, Portal.CYAN, true).apply {
                textDirection = View.TEXT_DIRECTION_RTL; setPadding(dp(6), dp(16), dp(6), dp(7))
            }, LinearLayout.LayoutParams(-1, -2))
        }
        fun row(title: String, hint: String, onClick: (() -> Unit)?) {
            val r = LinearLayout(this).apply {
                orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL
                background = card(); setPadding(dp(16), dp(13), dp(16), dp(13))
            }
            val texts = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
            texts.addView(tv(title, 15f, FG, true).apply { textDirection = View.TEXT_DIRECTION_RTL })
            if (hint.isNotEmpty()) texts.addView(tv(hint, 12f, DIM).apply { textDirection = View.TEXT_DIRECTION_ANY_RTL; setPadding(0, dp(3), 0, 0) })
            r.addView(texts, LinearLayout.LayoutParams(0, -2, 1f))
            if (onClick != null) {
                r.addView(tv("‹", 18f, Portal.LILAC, true))
                r.isClickable = true; r.setOnClickListener { onClick() }
            }
            col.addView(r, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(8) })
        }
        fun hintOfLastRow(): TextView =
            (((col.getChildAt(col.childCount - 1) as LinearLayout).getChildAt(0) as LinearLayout).getChildAt(1) as TextView)
                .apply { setTextColor(Portal.LILAC) }

        section("مرورگر")
        row("مرورگر امن جدا", "هر مرورگر روش و هویت جدا دارد؛ بدون روشش هیچ صفحه‌ای باز نمی‌شود") {
            startActivity(Intent(this, BrowserActivity::class.java))
        }

        section("اتصال")
        val irOn = { App.prefs(this).getBoolean("irDirect", true) }
        var irRow: TextView? = null
        row("سایت‌های ایرانی بدون تونل", if (irOn()) "روشن — سایت‌های ایرانی مستقیم باز می‌شوند" else "خاموش — همهٔ سایت‌ها از تونل می‌روند") {
            val v = !irOn(); App.prefs(this).edit().putBoolean("irDirect", v).apply()
            irRow?.text = if (v) "روشن — سایت‌های ایرانی مستقیم باز می‌شوند" else "خاموش — همهٔ سایت‌ها از تونل می‌روند"
            State.log(if (v) "سایت‌های ایرانی مستقیم می‌روند (دامنه‌های ایرانی + IPهای ایران)" else "همهٔ سایت‌ها از تونل می‌روند")
            if (State.status == State.S.On || State.status == State.S.NoData) { State.log("اعمال روی اتصال فعلی…"); RahVpnService.reconnect(this) }
        }
        irRow = hintOfLastRow()
        row("کدام برنامه‌ها از تونل بروند؟", "جداسازی تونل: برنامه‌ها و سایت‌های مستقیم یا فقط‌تونلی") { openSplit() }
        var prioRow: TextView? = null
        row("اولویت در خروجی غیرایرانی", Methods.find(SmartAiPlan.PRIORITIES, App.smartAiPriority(this)).title) {
            val ids = SmartAiPlan.PRIORITIES.map { it.id }
            val next = ids[(ids.indexOf(App.smartAiPriority(this)) + 1) % ids.size]
            App.prefs(this).edit().putString(SmartAiPlan.PRIORITY_KEY, next).apply()
            prioRow?.text = Methods.find(SmartAiPlan.PRIORITIES, next).title
            State.log("اولویت در خروجی غیرایرانی: " + Methods.find(SmartAiPlan.PRIORITIES, next).title + " (از اتصال بعدی)")
        }
        prioRow = hintOfLastRow()

        section("حساب روش‌ها")
        col.addView(tv("برای روش‌های حسابی، روی هر کدام بزنید تا ورود و تنظیماتش در خانه باز شود.",
            12f, DIM).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(dp(6), 0, dp(6), dp(8)) },
            LinearLayout.LayoutParams(-1, -2))
        for (m in listOf(Mode.Tor, Mode.Fenix, Mode.Ghost, Mode.Windscribe, Mode.Proton, Mode.FreeConfig, Mode.Veilora, Mode.SmartAi).filter { VeiloraFeature.ENABLED || it != Mode.Veilora }) {
            row(MODES[m.ordinal], modeHint(m)) {
                selectMode(m.ordinal, true)
                show(0)
            }
            settingHints.add(m to hintOfLastRow())
        }

        section("پایداری اتصال (پیشرفته)")
        col.addView(tv("اگر نمی‌دانید این‌ها چیست، دستشان نزنید؛ پیش‌فرض‌ها برای ایران تنظیم شده‌اند.",
            12f, DIM).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(dp(6), 0, dp(6), dp(8)) },
            LinearLayout.LayoutParams(-1, -2))
        fun cycleRow(title: String, hint: () -> String, onTap: () -> Unit) {
            var h: TextView? = null
            row(title, hint()) { onTap(); h?.text = hint() }
            h = hintOfLastRow()
        }
        cycleRow("جست‌وجوی سرور بهتر", { val m = StabilityPlan.scan(App.stabilityScan(this)); m.title + " — " + m.hint }) {
            val ids = StabilityPlan.SCAN_MODES.map { it.id }; val next = ids[(ids.indexOf(App.stabilityScan(this)) + 1) % ids.size]
            App.prefs(this).edit().putString("stability.scan", next).apply(); State.log("جست‌وجوی سرور بهتر: " + StabilityPlan.scan(next).title + " (از اتصال بعدی)")
        }
        cycleRow("پنهان‌کردن ترافیک", { val o = StabilityPlan.obf(App.stabilityObf(this)); o.title + " — " + o.hint }) {
            val ids = StabilityPlan.OBFUSCATIONS.map { it.id }; val next = ids[(ids.indexOf(App.stabilityObf(this)) + 1) % ids.size]
            App.prefs(this).edit().putString("stability.obf", next).apply(); State.log("پنهان‌کردن ترافیک: " + StabilityPlan.obf(next).title + " (از اتصال بعدی)")
        }
        cycleRow("اگر وصل نشد، راه‌های دیگر را امتحان کن", { if (App.stabilityRetry(this)) "روشن" else "خاموش" }) {
            App.prefs(this).edit().putBoolean("stability.retry", !App.stabilityRetry(this)).apply()
        }
        cycleRow("زمان اسکن", { Methods.scanSeconds(this).let { if (it == 0) "بدون سقف" else "$it ثانیه" } }) {
            val ids = listOf(10, 20, 30, 60, 0); val next = ids[(ids.indexOf(Methods.scanSeconds(this)) + 1) % ids.size]
            App.prefs(this).edit().putString(Methods.KEY_SCAN_SECONDS, next.toString()).apply(); State.log("زمان اسکن: " + if (next == 0) "بدون سقف" else "$next ثانیه")
        }
        cycleRow("زمان انتظار اتصال", { Methods.connectSeconds(this).let { if (it == 0) "بدون سقف" else "$it ثانیه" } }) {
            val ids = listOf(10, 20, 30, 60, 0); val next = ids[(ids.indexOf(Methods.connectSeconds(this)) + 1) % ids.size]
            App.prefs(this).edit().putString(Methods.KEY_CONNECT_SECONDS, next.toString()).apply(); State.log("زمان انتظار اتصال: " + if (next == 0) "بدون سقف" else "$next ثانیه")
        }
        cycleRow("نوع اسکن", { if (Methods.scanKind(this) == "quick") "سریع — اولین خوب" else "کامل — بهترین در زمان اسکن" }) {
            val next = if (Methods.scanKind(this) == "quick") "full" else "quick"
            App.prefs(this).edit().putString(Methods.KEY_SCAN_KIND, next).apply()
        }
        cycleRow("زنده نگه‌داشتن اتصال", { if (!App.keepaliveOn(this)) "خاموش" else "روشن — هر ${App.keepaliveFrom(this)} تا ${App.keepaliveTo(this)} ثانیه" + if (App.keepaliveFrom(this) == App.keepaliveTo(this)) " (ثابت)" else " (تصادفی)" }) {
            val fromBox = android.widget.EditText(this).apply { inputType = android.text.InputType.TYPE_CLASS_NUMBER; setText(App.keepaliveFrom(this@MainActivity).toString()); hint = "از (ثانیه)" }
            val toBox = android.widget.EditText(this).apply { inputType = android.text.InputType.TYPE_CLASS_NUMBER; setText(App.keepaliveTo(this@MainActivity).toString()); hint = "تا (ثانیه)" }
            val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; addView(fromBox); addView(toBox) }
            android.app.AlertDialog.Builder(this).setTitle("زنده نگه‌داشتن اتصال — برابر = ثابت؛ پیش‌فرض ۸ تا ۱۲").setView(box)
                .setPositiveButton("ذخیره") { _, _ ->
                    val from = fromBox.text.toString().toIntOrNull() ?: -1
                    val to = toBox.text.toString().toIntOrNull() ?: -1
                    if (!StabilityPlan.validRange(from, to)) State.log("زنده نگه‌داشتن اتصال: «از» باید کمتر یا برابر «تا» باشد")
                    else { App.prefs(this).edit().putBoolean("stability.keepalive", true).putInt("stability.keepaliveFrom", from).putInt("stability.keepaliveTo", to).apply()
                        State.log("زنده نگه‌داشتن اتصال: هر $from تا $to ثانیه (از اتصال بعدی)") }
                }.setNegativeButton("خاموش کردن") { _, _ -> App.prefs(this).edit().putBoolean("stability.keepalive", false).apply() }
                .setNeutralButton("لغو", null).show()
        }

        section("برنامه")
        val rmOn = { App.prefs(this).getBoolean("reducedMotion", false) }
        var rmRow: TextView? = null
        row("حرکت کمتر", if (rmOn()) "روشن — حلقه‌های دور خورشید نمی‌چرخند" else "خاموش — حلقه‌های دور خورشید آرام می‌چرخند") {
            val v = !rmOn(); App.prefs(this).edit().putBoolean("reducedMotion", v).apply()
            rmRow?.text = if (v) "روشن — حلقه‌های دور خورشید نمی‌چرخند" else "خاموش — حلقه‌های دور خورشید آرام می‌چرخند"
            if (::orb.isInitialized) orb.reducedMotion = v
        }
        rmRow = hintOfLastRow()
        row("اعلان‌ها", "خبرها و پیام‌های برنامه") { openNotes() }
        row("کانال تلگرام", "اخبار و نسخه‌های جدید") { open(TELEGRAM) }
        row("کپی گزارش مشکل", "برای فرستادن به ما در تلگرام") { copyReport() }
        row("فرستادن گزارش مشکل", "اشتراک گزارش با تلگرام یا هر برنامهٔ دیگر") { shareReport() }
        row("دربارهٔ راه", "نسخهٔ $VERSION (${BuildConfig.GIT_SHA})", null)
        return ScrollView(this).apply { isVerticalScrollBarEnabled = false; addView(col) }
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

    /** خلاصهٔ یک‌خطی روش تازه برای صفحهٔ تنظیمات (حساب/سهمیه/کانفیگ‌ها). */
    private fun modeHint(m: Mode): String = when (m) {
        Mode.Tor -> "پل: " + Methods.find(TorPlan.TRANSPORTS, pref(TorPlan.TRANSPORT_KEY)).title
        Mode.Fenix -> ModeUiPlan.accountLine("فایرفاکس", FenixNet.signedIn(this),
            if (FenixNet.signedIn(this)) FenixNet.quotaText(this) else null)
        Mode.Ghost -> ModeUiPlan.accountLine("Ghostunnel", GhostNet.signedIn(this), ghostQuota)
        Mode.Veilora -> ModeUiPlan.accountLine("Veilora", VeiloraNet.hasLink(this), veiloraQuota ?: VeiloraNet.savedQuota(this))
        Mode.SmartAi -> "خروجی تمیز برای Muse و بقیهٔ هوش مصنوعی‌ها؛ حساب لازم نیست"
        else -> ModeUiPlan.sourceFor(m)?.let { s ->
            val cs = WgStore.configs(this, s)
            ModeUiPlan.importSummary(cs.size, cs.map { it.country }) +
                (WgStore.ovpnCount(this, s).takeIf { it > 0 }?.let { " + $it فایل OpenVPN" } ?: "")
        } ?: ""
    }

    private fun show(i: Int) {
        tab = i
        pages.forEachIndexed { j, p -> p.visibility = if (j == i) View.VISIBLE else View.GONE }
        navs.forEachIndexed { j, n -> n.active = j == i }
        if (i == 1) logScroll.post { logScroll.fullScroll(View.FOCUS_DOWN) }
        if (i == 2) for ((m, hint) in settingHints) hint.text = modeHint(m)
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
        // Veilora deferred: a stale intent/deep-link pick of it becomes Auto, never the neighbouring method
        modeIdx = Plan.effectiveMode(Mode.values().getOrElse(i) { Mode.Auto }).ordinal.coerceIn(0, MODES.size - 1)
        if (save) App.prefs(this).edit().putInt("mode", modeIdx).putBoolean("modeNoOutline", true).apply()
        updateMode()
    }

    /** انتخاب کشور فقط در حالت Psiphon؛ هشدار IPv6 فقط در حالت NAT64؛ گزینه‌ها و توضیح مستقیم / Hybrid (UpdateRegion ویندوز). */
    private fun updateMode() {
        if (!::region.isInitialized || !::v6warn.isInitialized) return
        chips.forEach { c -> c.chosen = c.index == modeIdx; if (Build.VERSION.SDK_INT >= 30) c.stateDescription = if (c.index == modeIdx) "انتخاب‌شده" else "" }
        if (::methodLine.isInitialized) methodLine.text = "انتخاب شما: ${MODES[modeIdx]}"
        val m = Mode.values()[modeIdx]
        region.visibility = if (m == Mode.Psiphon) View.VISIBLE else View.GONE
        val v6 = Candidate.hasIPv6(this)
        v6warn.visibility = if (m == Mode.Foreign && !v6) View.VISIBLE else View.GONE
        val rah = m == Mode.Direct
        buildOpts(m)
        modeNote.visibility = if (rah || m == Mode.Hybrid) View.VISIBLE else View.GONE
        if (m == Mode.Hybrid) modeNote.text = HYBRID_NOTE
        else if (rah) {
            val o = App.methodOpts(this)
            val br = o.directBranch
            // Windows UpdateRegion note per chosen exit (a with-server exit is never called «مستقیم»)
            modeNote.text = when (br) {
                "direct" -> "اتصال مستقیم واقعی: فقط اینترنت خود شما با شکستن فیلتر؛ بی‌هیچ سروری."
                "race" -> "خودکار: مستقیم بی‌سرور، Psiphon و" + (if (v6) " NAT64" else " (با IPv6) NAT64") + " با هم سنجیده می‌شوند؛ خروجی خارجی ترجیح دارد."
                "psiphon" -> "خروج از سرورهای Psiphon؛ این راه مستقیم نیست. کشور خروج را پایین‌تر انتخاب کنید."
                "nat64" -> if (!v6) "⚠ اینترنت شما IPv6 ندارد؛ «NAT64» اجرا نمی‌شود. «خودکار» یا راه دیگری را انتخاب کنید." else "خروج از دروازهٔ عمومی NAT64؛ این راه مستقیم نیست."
                "free" -> "خروج از کانفیگ رایگان از داخل ByeDPI؛ این راه مستقیم نیست."
                else -> "خروج از Ghostunnel از داخل ByeDPI؛ این راه مستقیم نیست."
            }
        }
        if (::orb.isInitialized && ::status.isInitialized) render()   // دروازهٔ حساب/کانفیگ با روش تازه
    }

    /**
     * زیر تراشهٔ حالت: بخش‌های «راه خروج / اتصال WARP» (Routes.sections) و، وقتی Psiphon انتخاب شده، کشور Psiphon؛
     * بعد گزینهٔ اتصال مستقیم (راهبرد ByeDPI). هر ردیف با توضیح یک‌خطی.
     * روش‌های تازهٔ ۰٫۱۳ (Tor / فینیکس / Ghostunnel / Windscribe / Proton / کانفیگ رایگان) بخش حساب و تنظیمات خودشان را دارند.
     * ورود/سهمیه/ذخیرهٔ کانفیگ با FenixNet / GhostNet / WgStore است؛ این‌جا فقط نمایش و گرفتن ورودی کاربر.
     */
    private fun buildOpts(m: Mode) {
        // خطای ساخت بخش تنظیمات یک روش (مثلاً Ghost بعد از کانفیگ رایگان) نباید کل برنامه را بخواباند
        // و بخش نیمه‌ساخته هم نمی‌ماند: هرچه در این تلاش اضافه شد در catch برداشته می‌شود
        optBox.removeAllViews()
        try { buildOptsInner(m) } catch (e: Exception) {
            optBox.removeAllViews()
            optBox.visibility = View.VISIBLE
            State.log("ساخت تنظیمات روش ${MODES[modeIdx]} نشد: ${e.javaClass.simpleName}: ${e.message}\n" +
                e.stackTrace.take(6).joinToString("\n") { "  at $it" })
            infoRow("تنظیمات این روش باز نشد؛ روش دیگری را انتخاب کنید یا برنامه را دوباره باز کنید.", AMBER)
        }
    }

    private fun buildOptsInner(m: Mode) {
        val secs = Routes.sections(m)
        val section = ModeUiPlan.sectionFor(m)
        if (secs.isEmpty() && section == ModeUiPlan.Section.None) { optBox.visibility = View.GONE; return }
        optBox.visibility = View.VISIBLE
        val o = App.methodOpts(this)
        fun row(label: String, list: Array<Opt>, cur: String, set: (MethodOpts, String) -> MethodOpts) =
            optRow(label, list, cur) { id -> App.saveMethodOpts(this, set(App.methodOpts(this), id)); updateMode() }
        for (sec in secs) {
            row(sec.title, sec.options, o.pick(sec.key)) { x, id -> x.with(sec.key, id) }
            val rk = sec.regionKey ?: continue
            if (o.pick(sec.key) == "psiphon") row("کشور Psiphon", REGION_OPTS, o.route[rk] ?: "") { x, id -> x.with(rk, id) }
        }
        when (m) {
            Mode.Direct -> row("راهبرد ByeDPI", Methods.DIRECT_STRATEGIES, o.directStrategy) { x, id -> x.copy(directStrategy = id) }
            else -> {}
        }
        when (section) {
            ModeUiPlan.Section.Tor -> torSection()
            ModeUiPlan.Section.Fenix -> fenixSection()
            ModeUiPlan.Section.Ghost -> ghostSection()
            ModeUiPlan.Section.Windscribe -> wgSection(WgConfigPlan.Source.Windscribe, "ویندسکرایب")
            ModeUiPlan.Section.Proton -> wgSection(WgConfigPlan.Source.Proton, "پروتون")
            ModeUiPlan.Section.Free -> wgSection(WgConfigPlan.Source.Free, "رایگان")
            ModeUiPlan.Section.Veilora -> veiloraSection()
            ModeUiPlan.Section.SmartAi -> smartAiSection()
            ModeUiPlan.Section.VpnGate -> vpnGateSection()
            ModeUiPlan.Section.TunnelBear -> tunnelBearSection()
            ModeUiPlan.Section.None -> {}
        }
    }

    /** ردیف گزینه‌ای (برچسب + مقدار فعلی + توضیح)؛ هنگام اتصال هم باز است و انتخاب روی اتصال بعدی اعمال می‌شود. */
    private fun optRow(label: String, list: Array<Opt>, cur: String, onPick: (String) -> Unit) {
        val sel = Methods.find(list, cur)
        val r = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; background = card(); setPadding(dp(16), dp(12), dp(16), dp(12)); isClickable = true }
        val top = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
        top.addView(tv(label, 12f, DIM, true), LinearLayout.LayoutParams(-2, -2))
        top.addView(tv(sel.title, 14f, FG, true).apply { gravity = Gravity.START; textDirection = View.TEXT_DIRECTION_RTL; setPaddingRelative(dp(10), 0, dp(6), 0) }, LinearLayout.LayoutParams(0, -2, 1f))
        top.addView(tv("▾", 14f, Portal.LILAC), LinearLayout.LayoutParams(-2, -2))
        r.addView(top, LinearLayout.LayoutParams(-1, -2))
        if (sel.desc.isNotEmpty()) r.addView(tv(sel.desc, 11f, DIM).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(3), 0, 0) }, LinearLayout.LayoutParams(-1, -2))
        r.setOnClickListener { pick(label, list, sel.id, onPick) }
        optBox.addView(r, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(8) })
    }

    /** ردیف کنشی بخش‌های تازه (ورود، گرفتن کانفیگ، خروج از حساب…) با توضیح یک‌خطی. */
    private fun actionRow(title: String, desc: String, onClick: () -> Unit) {
        val r = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL
            background = card(); setPadding(dp(16), dp(12), dp(16), dp(12)); isClickable = true
        }
        val texts = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        texts.addView(tv(title, 14.5f, Portal.LILAC, true).apply { textDirection = View.TEXT_DIRECTION_RTL }, LinearLayout.LayoutParams(-1, -2))
        if (desc.isNotEmpty()) texts.addView(tv(desc, 11.5f, DIM).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(3), 0, 0) }, LinearLayout.LayoutParams(-1, -2))
        r.addView(texts, LinearLayout.LayoutParams(0, -2, 1f))
        r.addView(tv("‹", 18f, Portal.LILAC, true))
        r.setOnClickListener { onClick() }
        optBox.addView(r, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(8) })
    }

    /** خط اطلاعاتی داخل بخش (حساب، سهمیه، هشدار). */
    private fun infoRow(text: String, color: Int = DIM) {
        optBox.addView(tv(text, 12f, color).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(dp(4), dp(2), dp(4), dp(6)) },
            LinearLayout.LayoutParams(-1, -2))
    }

    private fun pref(key: String) = App.prefs(this).getString(key, null)
    private fun savePref(key: String, v: String) { App.prefs(this).edit().putString(key, v).apply() }
    private fun toast(t: String) { Toast.makeText(this, t, Toast.LENGTH_LONG).show() }


    /** کار شبکه‌ای/دیسکی روی نخ پس‌زمینه؛ نتیجه روی نخ اصلی. هم‌زمان فقط یکی. */
    private fun <T> bgValue(work: () -> T, done: (T?, String?) -> Unit) {
        if (busy) { toast("در حال انجام است؛ کمی صبر کنید"); return }
        busy = true
        Thread {
            var v: T? = null; var err: String? = null
            try { v = work() } catch (e: Exception) { err = e.message ?: "خطا" }
            ui.post { busy = false; if (!isFinishing && !isDestroyed) done(v, err) }
        }.start()
    }

    /** کادر ورودی متن لاتین (ایمیل/رمز/نشانی/کانفیگ/پل) با ظاهر پورتال. */
    private fun input(hint: String, multiline: Boolean = false, password: Boolean = false, initial: String = "") = EditText(this).apply {
        this.hint = hint; setText(initial); setTextColor(FG); setHintTextColor(DIM); textSize = 14f
        background = card(); setPadding(dp(12), dp(10), dp(12), dp(10))
        textDirection = View.TEXT_DIRECTION_LTR; gravity = Gravity.START or Gravity.CENTER_VERTICAL
        inputType = when {
            password -> InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD
            multiline -> InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_MULTI_LINE or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
            else -> InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS
        }
        if (multiline) { minLines = 4; maxLines = 8; gravity = Gravity.START or Gravity.TOP }
    }

    /**
     * فرم داخل دیالوگ راست‌چین: [fields] زیر هم، دکمهٔ تأیید با [onOk] (false = فرم بماند، مثل خطای بررسی).
     * [neutral] دکمهٔ سوم اختیاری (مثلاً «گرفتن پل») که فرم را نمی‌بندد.
     */
    private fun formDialog(title: String, note: String?, fields: List<View>, okText: String,
                           neutral: Pair<String, () -> Unit>? = null, onOk: () -> Boolean) {
        if (isFinishing) return
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(16), dp(8), dp(16), dp(4)) }
        if (!note.isNullOrEmpty()) box.addView(tv(note, 12.5f, DIM).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, 0, 0, dp(10)) }, LinearLayout.LayoutParams(-1, -2))
        for (f in fields) box.addView(f, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(8) })
        val b = AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle(title)
            .setView(ScrollView(this).apply { addView(box) })
            .setPositiveButton(okText, null).setNegativeButton("لغو", null)
        if (neutral != null) b.setNeutralButton(neutral.first, null)
        val dlg = b.show()
        dlg.window?.decorView?.layoutDirection = View.LAYOUT_DIRECTION_RTL
        dlg.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener { if (onOk()) dlg.dismiss() }
        if (neutral != null) dlg.getButton(AlertDialog.BUTTON_NEUTRAL).setOnClickListener { neutral.second() }
    }

    /** تأیید کار برگشت‌ناپذیر (خروج از حساب، حذف کانفیگ‌ها). */
    private fun confirm(title: String, msg: String, okText: String, onOk: () -> Unit) {
        if (isFinishing) return
        AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle(title).setMessage(msg)
            .setPositiveButton(okText) { _, _ -> onOk() }.setNegativeButton("لغو", null).show()
            .window?.decorView?.layoutDirection = View.LAYOUT_DIRECTION_RTL
    }

    // ───── بخش Tor: حمل‌کننده + پل دستی ─────
    private fun tunnelBearSection() {
        infoRow(TunnelBearPlan.DESC + " " + TunnelBearPlan.GHOST_NOTE)
        if (TunnelBearNet.signedIn(this)) {
            actionRow("حساب من: " + TunnelBearNet.email + " — خروج", TunnelBearPlan.IRAN_NOTE) {
                TunnelBearNet.signOut(this); toast("از TunnelBear خارج شدید"); updateMode()
            }
        } else {
            actionRow(TunnelBearPlan.LOGIN_BUTTON, "ایمیل و رمز حساب؛ سرورها خودشان آماده می‌شوند") {
                val emailF = input("email@example.com")
                val passF = input("رمز حساب", password = true)
                formDialog("ورود به TunnelBear", TunnelBearPlan.DESC, listOf(emailF, passF), "ورود") {
                    val email = emailF.text.toString(); val pass = passF.text.toString()
                    bgValue({ TunnelBearNet.loginAndFetch(this, email, pass) }) { r, _ ->
                        toast(r?.second ?: "ورود TunnelBear کامل نشد"); updateMode()
                    }
                    true
                }
            }
            actionRow(TunnelBearPlan.SIGNUP_BUTTON, "صفحهٔ رسمی TunnelBear؛ تأیید ایمیل لازم است") {
                open(TunnelBearPlan.SIGNUP_URL)
            }
        }
    }

    private fun vpnGateSection() {
        infoRow(VpnGatePlan.WARNING, AMBER)
        val vgCountries = (listOf(Opt("", "خودکار (همهٔ کشورها)", "نمونه‌برداری برابر از همهٔ کشورها")) +
            FreeConfigPlan.COUNTRIES.map { Opt(it.code, it.name, "فقط سرورهای " + it.name) }).toTypedArray()
        optRow("کشور خروجی", vgCountries, pref(VpnGatePlan.COUNTRY_KEY) ?: "") { id ->
            savePref(VpnGatePlan.COUNTRY_KEY, id); updateMode()
        }
        optRow("پروتکل VPN Gate", VpnGatePlan.PROTOS, pref(VpnGatePlan.PROTO_KEY) ?: "") { id ->
            savePref(VpnGatePlan.PROTO_KEY, id); updateMode()
        }
        optRow("مرتب‌سازی سرورها", VpnGatePlan.SORTS, pref(VpnGatePlan.SORT_KEY) ?: "speed") { id ->
            savePref(VpnGatePlan.SORT_KEY, id); updateMode()
        }
        infoRow("کشورها به‌صورت برابر نمونه‌برداری می‌شوند؛ سرعت/پینگ/تعداد کاربر هر سرور هنگام اتصال در گزارش می‌آید.")
    }

    private fun torSection() {
        val transport = Methods.find(TorPlan.TRANSPORTS, pref(TorPlan.TRANSPORT_KEY)).id
        optRow("راه پنهان تور (پل)", TorPlan.TRANSPORTS, transport) { id -> savePref(TorPlan.TRANSPORT_KEY, id); updateMode() }
        optRow("کشور خروجی Tor", TorPlan.EXIT_COUNTRIES, TorPlan.normalizeExit(pref(TorPlan.EXIT_KEY))) { id ->
            savePref(TorPlan.EXIT_KEY, TorPlan.normalizeExit(id))
            State.log("Tor: کشور خروجی " + Methods.find(TorPlan.EXIT_COUNTRIES, TorPlan.normalizeExit(id)).title + " (از اتصال بعدی؛ حین اتصال «هویت تازه» را بزنید)")
            updateMode()
        }
        actionRow("هویت تازه Tor", "مدارهای تازه مثل دکمهٔ New Identity در Tor Browser؛ اگر Tor وصل باشد همین حالا") {
            bgValue({ TorEngine.newIdentity(this) }) { ok, ex ->
                toast(if (ok == true) "هویت تازه Tor گرفته شد" else "Tor الان وصل نیست؛ هویت تازه از اتصال بعدی")
            }
        }
        val bridges = pref(TorPlan.BRIDGES_KEY) ?: ""
        actionRow("پل دستی (پیشرفته)", ModeUiPlan.bridgeLine(transport, bridges) +
            " — پل‌ها را از bridges.torproject.org یا ربات @GetBridgesBot بگیرید (هر خط یک پل)") {
            val f = input("obfs4 1.2.3.4:443 …", multiline = true, initial = bridges)
            formDialog("پل دستی (پیشرفته)", "هر خط یک پل؛ خط‌های نامعتبر نادیده گرفته می‌شوند.", listOf(f), "ذخیره",
                neutral = "گرفتن پل" to { open("https://bridges.torproject.org/") }) {
                val text = f.text.toString()
                savePref(TorPlan.BRIDGES_KEY, text)
                State.log("پل دستی Tor ذخیره شد: ${TorPlan.parseBridges(text).size} پل معتبر")
                updateMode(); true
            }
        }
    }

    // ───── بخش فینیکس: ورود با چسباندن نشانی، حساب‌ها، کشور، سهمیه ─────
    private fun fenixSection() {
        val signed = FenixNet.signedIn(this)
        val quota = if (signed) FenixNet.quotaText(this) else null
        infoRow(ModeUiPlan.accountLine("فایرفاکس", signed, quota), if (signed) GREEN else DIM)
        if (signed) {
            infoRow("حجم باقی‌مانده: ${ModeUiPlan.quotaLine(quota)}")
            val accounts = FenixNet.accounts(this)
            val activeId = FenixNet.activeAccount(this)?.id
            for (a in accounts) {
                val active = a.id == activeId
                actionRow((if (active) "● " else "○ ") + a.label, ModeUiPlan.quotaLine(a.quotaLine) +
                    if (active) " — حساب فعال" else " — برای فعال‌کردن یا حذف بزنید") {
                    val items = if (active) arrayOf("حذف این حساب") else arrayOf("فعال‌کردن این حساب", "حذف این حساب")
                    AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert).setTitle(a.label)
                        .setItems(items) { _, which ->
                            if (!active && which == 0) { FenixNet.switchAccount(this, a.id); State.log("حساب فایرفاکس فعال عوض شد: ${a.label}") }
                            else confirm("حذف حساب", "حساب «${a.label}» از برنامه حذف شود؟", "حذف") {
                                FenixNet.removeAccount(this, a.id); State.log("حساب فایرفاکس حذف شد: ${a.label}"); updateMode()
                            }
                            updateMode()
                        }.setNegativeButton("لغو", null).show()
                        .window?.decorView?.layoutDirection = View.LAYOUT_DIRECTION_RTL
                }
            }
        } else infoRow(FenixPlan.SIGN_IN_WARNING, AMBER)
        actionRow(if (signed) "افزودن حساب فایرفاکس دیگر" else FenixPlan.SIGN_IN_BUTTON,
            "صفحهٔ رسمی موزیلا داخل راه باز می‌شود و بعد از ورود خودکار برمی‌گردید. مهلت ورود: ${FenixPlan.SIGN_IN_TIMEOUT_TEXT}") {
            startActivity(OfficialSiteActivity.intent(this, OfficialSitePlan.Site.Fenix, FenixNet.signInUrl(this)))
            State.log("صفحهٔ رسمی ورود موزیلا داخل راه باز شد")
        }
        actionRow("ورود با نشانی صفحهٔ موفقیت (راه پشتیبان)", "فقط اگر با مرورگر خارجی وارد شدید: نشانی کامل صفحهٔ موفقیت موزیلا را این‌جا بچسبانید") {
            val f = input("https://accounts.firefox.com/oauth/success/…?code=…")
            formDialog("ورود فایرفاکس", null, listOf(f), "ورود") {
                val pasted = f.text.toString()
                ModeUiPlan.fenixPasteError(pasted)?.let { toast(it); return@formDialog false }
                bgValue({ FenixNet.completeSignIn(this, pasted) }) { err, ex ->
                    when {
                        ex != null -> toast("ورود فایرفاکس نشد: $ex")
                        err != null -> toast(err)
                        else -> { toast("ورود به حساب فایرفاکس انجام شد"); State.log("ورود فینیکس انجام شد") }
                    }
                    updateMode()
                }
                true
            }
        }
        if (signed) {
            actionRow("تازه‌کردن حجم باقی‌ماندهٔ فایرفاکس", ModeUiPlan.quotaLine(quota)) {
                bgValue({ FenixNet.refreshQuota(this) }) { q, ex ->
                    toast(when { ex != null -> "خواندن حجم باقی‌مانده نشد: $ex"
                        q == null -> FenixNet.lastError ?: "خواندن حجم باقی‌مانده نشد"
                        else -> ModeUiPlan.quotaLine(q) }); updateMode()
                }
            }
            actionRow("خروج از حساب فایرفاکس", "حساب فعال از برنامه حذف می‌شود") {
                confirm("خروج از حساب", "از حساب فعال فایرفاکس خارج شوید؟", "خروج") {
                    FenixNet.signOut(this); State.log("از حساب فایرفاکس خارج شدید"); updateMode()
                }
            }
        }
        // full Mozilla country list: cached codes now, background refresh when shown again after 10 min
        if (!fenixCountriesLoading && System.currentTimeMillis() - fenixCountriesAt > 600_000) {
            fenixCountriesLoading = true
            bgValue({ FenixNet.servers(this) }) { sv, _ ->
                fenixCountriesLoading = false
                // axis2: stamp only on success — a failed/empty refresh must retry on next show, not after 10 min
                if (!sv.isNullOrEmpty()) { fenixCountriesAt = System.currentTimeMillis(); State.log("VPN فایرفاکس: فهرست کامل کشورها (${FenixPlan.countries(sv).size} کشور) تازه شد"); updateMode() }
            }
        }
        optRow("کشور سرور فایرفاکس", ModeUiPlan.fenixCountryOptions(FenixNet.country(this), FenixNet.knownCountries(this)) { cc -> "${flag(cc)} ${countryName(cc)}" },
            FenixNet.country(this)) { id -> FenixNet.setCountry(this, id); updateMode() }
    }

    // ───── بخش Ghostunnel: ایمیل/رمز/کد دومرحله‌ای، کشور، پروتکل، سهمیه ─────
    private fun ghostSection() {
        val signed = GhostNet.signedIn(this)
        if (ghostQuota == null) ghostQuota = GhostNet.savedQuota(this) // item 5: the last read quota survives a restart
        if (signed && !ghostQuotaTried && !busy) {
            ghostQuotaTried = true
            bgValue({ GhostNet.quota(this) }) { q, _ -> ghostQuota = q; if (Mode.values()[modeIdx] == Mode.Ghost) updateMode() }
        }
        infoRow(ModeUiPlan.accountLine("Ghostunnel", signed, ghostQuota), if (signed) GREEN else DIM)
        if (signed) infoRow("حجم باقی‌مانده: ${ModeUiPlan.quotaLine(ghostQuota)}")
        else infoRow("ورود Ghostunnel از ایران مستقیم باز نمی‌شود؛ اول یک روش دیگر را وصل کنید، بعد وارد شوید. رمز ذخیره نمی‌شود.", AMBER)
        if (!signed) actionRow("ورود به حساب Ghostunnel", "ایمیل، رمز و کد دومرحله‌ای (اگر دارید)؛ هنگام اتصال با خروجی غیرایرانی هم می‌شود") {
            val email = input("email@example.com"); val pass = input("رمز", password = true); val otp = input("کد دومرحله‌ای (اگر دارید)")
            otp.inputType = InputType.TYPE_CLASS_NUMBER
            val show = CheckBox(this).apply {
                text = "نمایش رمز"; setTextColor(DIM); textSize = 13f
                setOnCheckedChangeListener { _, on ->
                    pass.inputType = InputType.TYPE_CLASS_TEXT or
                        if (on) InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD else InputType.TYPE_TEXT_VARIATION_PASSWORD
                }
            }
            formDialog("ورود به حساب Ghostunnel",
                "حساب ندارید؟ در سایت Ghostunnel، وقتی یک روش دیگر وصل است، بسازید. رمز فقط برای همین ورود استفاده می‌شود و ذخیره نمی‌شود.",
                listOf(email, pass, show, otp), "ورود") {
                val e = email.text.toString().trim(); val p = pass.text.toString(); val o = otp.text.toString().trim()
                ModeUiPlan.ghostSignInError(e, p, o)?.let { toast(it); return@formDialog false }
                bgValue({ GhostNet.signIn(this, e, p, o) }) { err, ex ->
                    when {
                        ex != null -> toast("ورود Ghostunnel نشد: $ex")
                        err != null -> toast(err)
                        else -> { ghostQuota = null; ghostQuotaTried = false; toast("ورود به Ghostunnel انجام شد"); State.log("ورود Ghostunnel انجام شد") }
                    }
                    updateMode()
                }
                true
            }
        } else {
            actionRow("تازه‌کردن حجم باقی‌ماندهٔ Ghostunnel", ModeUiPlan.quotaLine(ghostQuota)) {
                bgValue({ GhostNet.quota(this) }) { q, ex ->
                    if (q != null) ghostQuota = q
                    toast(when { ex != null -> "خواندن حجم باقی‌مانده نشد: $ex"
                        q == null -> GhostNet.lastError ?: "خواندن حجم باقی‌مانده نشد"
                        else -> ModeUiPlan.quotaLine(q) }); updateMode()
                }
            }
            actionRow("خروج از حساب Ghostunnel", "توکن‌های ذخیره‌شده حذف می‌شوند") {
                confirm("خروج از حساب", "از حساب Ghostunnel خارج شوید؟", "خروج") {
                    GhostNet.signOut(this); ghostQuota = null; ghostQuotaTried = false
                    State.log("از حساب Ghostunnel خارج شدید"); updateMode()
                }
            }
        }
        optRow("نوع اتصال Ghostunnel", GhostPlan.TRANSPORT_OPTIONS, GhostNet.transport(this)) { id -> GhostNet.setTransport(this, id); updateMode(); ghostSettingChanged("پروتکل " + id) }
        optRow("کشور سرور Ghostunnel", ModeUiPlan.ghostCountryOptions(GhostNet.country(this),
            GhostNet.knownCountries(this).map { it.first }) { cc -> "${flag(cc)} ${countryName(cc)}" },
            GhostNet.country(this)) { id -> GhostNet.setCountry(this, id); updateMode(); ghostSettingChanged("کشور " + id.ifEmpty { "خودکار" }) }
    }

    // ───── بخش Veilora: سایت رسمی (گرفتن خودکار لینک اشتراک) + سرور/کشور/CDN/سهمیه؛ هیچ وارد کردن دستی نیست ─────
    private fun veiloraSection() {
        val has = VeiloraNet.hasLink(this)
        if (veiloraQuota == null) veiloraQuota = VeiloraNet.savedQuota(this)
        if (has && !veiloraQuotaTried && !busy) {
            veiloraQuotaTried = true
            bgValue({ VeiloraNet.quota(this) }) { q, _ ->
                if (q != null) veiloraQuota = q
                if (Mode.values()[modeIdx] == Mode.Veilora) updateMode()
            }
        }
        infoRow(ModeUiPlan.accountLine("Veilora", has, veiloraQuota), if (has) GREEN else DIM)
        if (has) infoRow("حجم باقی‌مانده: ${ModeUiPlan.quotaLine(veiloraQuota)}")
        else infoRow("Veilora رایگان است (۱۰ گیگابایت در ماه) و کارت نمی‌خواهد؛ یک بار وارد شوید تا سرورها خودشان گرفته شوند.", AMBER)
        actionRow(if (has) "باز کردن سایت Veilora" else "ورود به Veilora و گرفتن سرورها",
            "سایت Veilora داخل راه باز می‌شود؛ با ایمیل و رمز وارد شوید و بقیه‌اش خودکار است. چیزی را کپی یا وارد نکنید") {
            startActivity(OfficialSiteActivity.intent(this, OfficialSitePlan.Site.Veilora))
            State.log("صفحهٔ رسمی Veilora داخل راه باز شد")
        }
        if (has) {
            actionRow("تازه‌کردن سرورها و حجم Veilora", ModeUiPlan.quotaLine(veiloraQuota)) {
                bgValue({ VeiloraNet.refresh(this) }) { err, ex ->
                    veiloraQuota = VeiloraNet.lastQuota ?: veiloraQuota
                    toast(when {
                        ex != null -> "خواندن اشتراک Veilora نشد: $ex"
                        err != null -> err
                        else -> "${VeiloraNet.lastServers.size} سرور Veilora — ${ModeUiPlan.quotaLine(veiloraQuota)}"
                    }); updateMode()
                }
            }
            actionRow("خروج از حساب Veilora", "لینک اشتراک و فهرست سرور ذخیره‌شده حذف می‌شوند") {
                confirm("خروج از حساب", "از حساب Veilora خارج شوید؟", "خروج") {
                    VeiloraNet.signOut(this); veiloraQuota = null; veiloraQuotaTried = false
                    State.log("از حساب Veilora خارج شدید"); updateMode()
                }
            }
        }
        val known = VeiloraNet.knownServers(this)
        optRow("سرور Veilora", VeiloraPlan.serverNameOptions(
            known.map { (n, cc, cdn) -> n to (n + (cc?.let { " ($it)" } ?: "") + if (cdn) " • CDN" else "") },
            VeiloraNet.server(this)),
            VeiloraNet.server(this)) { id -> VeiloraNet.setServer(this, id); updateMode(); veiloraSettingChanged("سرور " + id.ifEmpty { "خودکار" }) }
        optRow("کشور سرور Veilora",
            VeiloraPlan.countryOptionsFromCodes(known.map { it.second }, VeiloraNet.country(this)) { cc -> "${flag(cc)} ${countryName(cc)}" },
            VeiloraNet.country(this)) { id -> VeiloraNet.setCountry(this, id); updateMode(); veiloraSettingChanged("کشور " + id.ifEmpty { "خودکار" }) }
        // حالت CDN فقط وقتی اشتراک هر دو نوع سرور (مستقیم و CDN) را دارد کلید دارد؛
        // وگرنه سرور CDN-نام در خودکار خودش ترجیح داده می‌شود و کلید بی‌معناست
        if (VeiloraNet.hasCdnVariants(this)) {
            optRow("سرورهای CDN ‏Veilora", VeiloraPlan.CDN_OPTIONS, VeiloraNet.cdn(this)) { id ->
                VeiloraNet.setCdn(this, id); updateMode(); veiloraSettingChanged("حالت CDN " + id)
            }
        } else if (known.any { it.third }) {
            infoRow("سرورهای CDN در اشتراک شما هست و در حالت خودکار، وقتی مستقیم جواب ندهد، جلو می‌افتند. حالت CDN داشبورد Veilora هم از سایت رسمی روشن می‌شود.", DIM)
        } else if (has) {
            infoRow("حالت CDN از داشبورد سایت رسمی Veilora روشن می‌شود؛ بعد از روشن‌کردن، «به‌روزرسانی سرورها» را بزنید تا سرورهای CDN بیایند.", DIM)
        }
    }

    /** تغییر سرور/کشور/CDN هنگام اتصال Veilora، اتصال زنده را با تنظیم تازه دوباره وصل می‌کند (مثل Ghostunnel). */
    private fun veiloraSettingChanged(what: String) {
        val live = State.status != State.S.Off
        val uses = Mode.values()[modeIdx] == Mode.Veilora || State.title.contains("Veilora")
        if (!ModeUiPlan.reconnectOnSetting(live, uses)) { State.log("Veilora: $what (از اتصال بعدی)"); return }
        if (State.remote?.deprecated == true) return
        State.log("Veilora: $what — اتصال فعلی با تنظیم تازه دوباره وصل می‌شود")
        val p = VpnService.prepare(this)
        if (p != null) startActivityForResult(p, 1) else RahVpnService.start(this, Mode.values()[modeIdx])
    }

    /**
     * ردیف‌های هاب 0xRadikal کنار کشور کانفیگ رایگان (همان کلیدهای free.* ویندوز):
     * فهرست، کشور، پروتکل، قالب و آینه. کانفیگ رایگان هوشمند فهرست/کشور ندارد (meta>google>secure>verified ثابت است).
     */
    private fun freeHubRows(includeList: Boolean, includeCountry: Boolean) {
        if (includeList) optRow("منبع سرورها", FreeConfigPlan.LISTS,
            FreeConfigPlan.listId(pref(FreeConfigPlan.KEY_LIST))) { id ->
            savePref(FreeConfigPlan.KEY_LIST, id); updateMode() }
        if (includeCountry) {
            val opts = (listOf(Opt("", FreeConfigPlan.title(""), "فهرست چند کشور نزدیک با هم؛ بهترین خروجی غیرایرانی")) +
                FreeConfigPlan.COUNTRIES.map { Opt(it.code, "${flag(it.code)} ${it.name} (${it.code})", "فقط سرورهای ${it.name} (در فهرست «کشوری»)") }).toTypedArray()
            optRow("کشور سرور", opts, FreeConfigPlan.country(pref(FreeConfigPlan.KEY))) { id ->
                savePref(FreeConfigPlan.KEY, id); updateMode()
            }
        }
        optRow("نوع اتصال", FreeConfigPlan.PROTOCOLS,
            FreeConfigPlan.protocolId(pref(FreeConfigPlan.KEY_PROTOCOL))) { id ->
            savePref(FreeConfigPlan.KEY_PROTOCOL, id); updateMode() }
        optRow("قالب منبع (پیشرفته)", FreeConfigPlan.FORMATS,
            FreeConfigPlan.formatId(pref(FreeConfigPlan.KEY_FORMAT))) { id ->
            savePref(FreeConfigPlan.KEY_FORMAT, id); updateMode() }
        optRow("سرور دریافت فهرست (آینه)", FreeConfigPlan.MIRRORS,
            FreeConfigPlan.mirrorId(pref(FreeConfigPlan.KEY_MIRROR))) { id ->
            savePref(FreeConfigPlan.KEY_MIRROR, id); updateMode() }
    }

    // ───── بخش کانفیگ رایگان هوشمند: خروجی تمیز برای Muse و سرویس‌های AI ─────
    private fun smartAiSection() {
        infoRow("برای Muse و بقیهٔ هوش مصنوعی‌ها خروجی تمیز پیدا می‌کند و اگر یکی کپچا داد یا مسدود بود، خودش سراغ بعدی می‌رود. حساب لازم نیست؛ فقط «اتصال» را بزنید.", GREEN)
        optRow("اولویت در خروجی غیرایرانی", SmartAiPlan.PRIORITIES, App.smartAiPriority(this)) { id ->
            savePref(SmartAiPlan.PRIORITY_KEY, id); updateMode() }
        freeHubRows(includeList = false, includeCountry = false)
    }

    // ───── بخش Windscribe / Proton / سرور رایگان ─────
    // Windscribe: ورود داخل راه + ساخت حساب رایگان در صفحهٔ رسمی؛ سازندهٔ کانفیگ سایت
    // فقط برای حساب پولی است و به رایگان نشان داده نمی‌شود (بخش اضافی/قفل‌شده حذف شد).
    // Proton: ورود در سایت رسمی و گرفتن خودکار سرور. هیچ وارد کردن دستی‌ای نیست.
    private fun wgSection(source: WgConfigPlan.Source, service: String) {
        val configs = WgStore.configs(this, source)
        infoRow(ModeUiPlan.importSummary(configs.size, configs.map { it.country }),
            if (configs.isEmpty()) AMBER else GREEN)
        when (source) {
            WgConfigPlan.Source.Windscribe -> {
                windsAccountRows(configs.size)
                // فقط وقتی پولی‌بودن معلوم نیست یا حساب پولی است؛ رایگانِ واردشده این ردیف قفل‌شده را نمی‌بیند
                val sess = WindsNet.session(this)
                if (sess == null || sess.premium) actionRow(
                    OfficialSitePlan.WINDS_PAID_BUTTON, OfficialSitePlan.WINDS_PAID_DESC) {
                    startActivity(OfficialSiteActivity.intent(this, OfficialSitePlan.Site.Windscribe))
                }
            }
            WgConfigPlan.Source.Proton -> {
                protonAccountRows(configs.size)
                actionRow("راه پشتیبان: گرفتن کانفیگ از سایت Proton",
                    "اگر ورود داخل راه جواب نداد: سایت Proton داخل راه باز می‌شود؛ در بخش WireGuard configuration " +
                        "${OfficialSitePlan.CREATE_DOWNLOAD_HINT} تا سرور خودش به راه اضافه شود") {
                    startActivity(OfficialSiteActivity.intent(this, OfficialSitePlan.Site.Proton))
                }
            }
            WgConfigPlan.Source.TunnelBear -> tunnelBearSection()
            WgConfigPlan.Source.Free -> {
                infoRow("سرورها خودکار از فهرست‌های عمومی گرفته و آزموده می‌شوند؛ حساب لازم نیست، فقط «اتصال» را بزنید.", GREEN)
                freeHubRows(includeList = true, includeCountry = true)
            }
        }
        optRow("کشور سرور $service", ModeUiPlan.wgCountryOptions(configs.map { it.country }, WgStore.country(this, source)) { cc -> "${flag(cc)} ${countryName(cc)}" },
            WgStore.country(this, source)) { id -> WgStore.setCountry(this, source, id); updateMode() }
        if (configs.isNotEmpty()) actionRow("حذف سرورهای گرفته‌شدهٔ $service", "${configs.size} سرور گرفته‌شده حذف می‌شود؛ بعداً دوباره می‌توانید بگیرید") {
            confirm("حذف سرورها", "همهٔ سرورهای گرفته‌شدهٔ $service حذف شوند؟", "حذف") {
                WgStore.clear(this, source); WgStore.clearOvpn(this, source)
                State.log("سرورهای گرفته‌شدهٔ $service حذف شدند"); updateMode()
            }
        }
    }

    /** ردیف‌های حساب Windscribe: وضعیت/سهمیه، ورود داخل راه، به‌روزرسانی سرورها، خروج. */
    private fun windsAccountRows(configCount: Int) {
        val sess = WindsNet.session(this)
        infoRow(WindsPlan.accountLine(sess), if (sess != null) GREEN else DIM)
        WindsPlan.quotaText(sess)?.let { infoRow("حجم باقی‌مانده: $it") }
        WindsNet.lastStoreError?.let { infoRow(it, AMBER) }
        if (sess == null) {
            actionRow(OfficialSitePlan.WINDS_FREE_BUTTON, OfficialSitePlan.WINDS_FREE_DESC) { windsLoginDialog() }
            actionRow(OfficialSitePlan.WINDS_SIGNUP_BUTTON, OfficialSitePlan.WINDS_SIGNUP_DESC) {
                startActivity(OfficialSiteActivity.intent(this, OfficialSitePlan.Site.WindscribeSignup))
                State.log("صفحهٔ رسمی ساخت حساب Windscribe داخل راه باز شد")
            }
            return
        }
        // نشست هست ولی کانفیگی نیست/کهنه است: یک بار خودکار همگام شود (نشست هم تازه می‌شود)
        if (!windsSyncTried && !busy &&
            (configCount == 0 || WgStore.refreshDue(this, WgConfigPlan.Source.Windscribe))) {
            windsSyncTried = true
            bgValue({ WindsNet.sync(this) }) { err, ex ->
                if (err == null && ex == null) State.log("Windscribe: سرورها خودکار تازه شدند")
                else State.log("Windscribe: تازه‌سازی خودکار نشد: ${ex ?: err}")
                if (Mode.values()[modeIdx] == Mode.Windscribe) updateMode()
            }
        }
        val ovpn = WgStore.ovpnCount(this, WgConfigPlan.Source.Windscribe)
        actionRow("تازه‌کردن سرورهای Windscribe",
            "فهرست سرورهای حسابتان دوباره گرفته می‌شود" +
                if (ovpn > 0) " ($ovpn فایل OpenVPN پشتیبان هم ذخیره است)" else "") {
            bgValue({ WindsNet.sync(this) }) { err, ex ->
                toast(when {
                    ex != null -> "تازه‌کردن سرورها نشد: $ex"
                    err != null -> err
                    else -> "سرورهای Windscribe تازه شدند: ${WindsNet.lastSync?.wgCount ?: 0} سرور"
                }); updateMode()
            }
        }
        actionRow("خروج از حساب Windscribe", "ورودتان از راه حذف می‌شود؛ سرورهای گرفته‌شده تا «حذف سرورهای گرفته‌شده» می‌مانند") {
            confirm("خروج از حساب", "از حساب Windscribe خارج شوید؟", "خروج") {
                WindsNet.signOut(this); windsSyncTried = false
                State.log("از حساب Windscribe خارج شدید"); updateMode()
            }
        }
    }

    /** ردیف‌های حساب Proton: وضعیت، ورود داخل راه، ساخت حساب، تازه‌کردن، خروج. */
    private fun protonAccountRows(configCount: Int) {
        val sess = ProtonNet.session(this)
        infoRow(if (sess != null) "وارد شده‌اید: ${sess.username}" else "وارد نشده‌اید",
            if (sess != null) GREEN else DIM)
        ProtonNet.lastStoreError?.let { infoRow(it, AMBER) }
        if (sess == null) {
            actionRow(ProtonPlan.LOGIN_BUTTON, ProtonPlan.LOGIN_DESC) { protonLoginDialog() }
            actionRow(ProtonPlan.SIGNUP_BUTTON, ProtonPlan.SIGNUP_DESC) {
                startActivity(OfficialSiteActivity.intent(this, OfficialSitePlan.Site.ProtonSignup))
                State.log("صفحهٔ رسمی ساخت حساب Proton داخل راه باز شد")
            }
            return
        }
        actionRow("تازه‌کردن سرورهای Proton", "فهرست سرورهای حسابتان دوباره گرفته می‌شود") {
            bgValue({ ProtonNet.sync(this) }) { err, ex ->
                toast(when {
                    ex != null -> "تازه‌کردن سرورها نشد: $ex"
                    err != null -> err
                    else -> "سرورهای Proton تازه شدند: ${ProtonNet.lastSyncCount} سرور"
                }); updateMode()
            }
        }
        actionRow("خروج از حساب Proton", "ورودتان از راه حذف می‌شود؛ سرورهای گرفته‌شده می‌مانند") {
            confirm("خروج از حساب", "از حساب Proton خارج شوید؟", "خروج") {
                ProtonNet.signOut(this)
                State.log("از حساب Proton خارج شدید"); updateMode()
            }
        }
    }

    /** ورود Proton داخل راه (SRP): رمز فقط در همین کادر است، ذخیره و لاگ نمی‌شود. */
    private fun protonLoginDialog() {
        if (isFinishing) return
        val user = input("نام کاربری یا ایمیل Proton")
        val pass = input("رمز", password = true)
        val show = CheckBox(this).apply {
            text = "نمایش رمز"; setTextColor(DIM); textSize = 13f
            setOnCheckedChangeListener { _, on ->
                pass.inputType = InputType.TYPE_CLASS_TEXT or
                    if (on) InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD else InputType.TYPE_TEXT_VARIATION_PASSWORD
            }
        }
        val otp = input("کد دومرحله‌ای (اگر دارید)")
        otp.inputType = InputType.TYPE_CLASS_NUMBER
        val statusLine = tv("", 12.5f, AMBER).apply {
            textDirection = View.TEXT_DIRECTION_RTL; visibility = View.GONE
        }
        val box = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_RTL
            setPadding(dp(16), dp(8), dp(16), dp(4))
        }
        box.addView(tv(ProtonPlan.LOGIN_DESC, 12.5f, DIM).apply {
            textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, 0, 0, dp(10))
        }, LinearLayout.LayoutParams(-1, -2))
        for (f in listOf<View>(user, pass, show, otp, statusLine))
            box.addView(f, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(8) })
        val dlg = AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert)
            .setTitle("ورود به Proton")
            .setView(ScrollView(this).apply { addView(box) })
            .setPositiveButton("ورود", null).setNegativeButton("لغو", null)
            .setNeutralButton("ساخت حساب رایگان") { _, _ ->
                startActivity(OfficialSiteActivity.intent(this, OfficialSitePlan.Site.ProtonSignup))
            }.show()
        dlg.window?.decorView?.layoutDirection = View.LAYOUT_DIRECTION_RTL
        dlg.setOnDismissListener { pass.setText("") }
        dlg.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
            val u = user.text.toString(); val p = pass.text.toString(); val o = otp.text.toString()
            if (!ProtonPlan.validUsername(u) || p.isEmpty()) {
                statusLine.text = "نام کاربری و رمز را وارد کنید"; statusLine.visibility = View.VISIBLE
                return@setOnClickListener
            }
            if (busy) { toast("در حال انجام است؛ کمی صبر کنید"); return@setOnClickListener }
            statusLine.text = "در حال ورود و گرفتن سرورها…"; statusLine.visibility = View.VISIBLE
            bgValue({ ProtonNet.login(this, u, p, o) }) { err, ex ->
                when {
                    ex != null -> statusLine.text = "ورود Proton نشد: $ex"
                    err != null -> statusLine.text = err
                    else -> {
                        dlg.dismiss()
                        toast("وارد Proton شدید و سرورها گرفته شدند؛ حالا «اتصال» را بزنید")
                        updateMode()
                    }
                }
            }
        }
    }

    /**
     * ورود Windscribe داخل راه: نام کاربری/رمز (+ کد دومرحله‌ای و کپچای
     * متنی ASCII اگر Windscribe خواست). دیالوگ در چالش کپچا/دومرحله‌ای باز می‌ماند تا رمز
     * دوباره تایپ نشود؛ رمز فقط در همین کادر است، ذخیره و لاگ نمی‌شود و با بستن پاک می‌شود.
     */
    private fun windsLoginDialog() {
        if (isFinishing) return
        val user = input("نام کاربری Windscribe")
        val pass = input("رمز", password = true)
        val show = CheckBox(this).apply {
            text = "نمایش رمز"; setTextColor(DIM); textSize = 13f
            setOnCheckedChangeListener { _, on ->
                pass.inputType = InputType.TYPE_CLASS_TEXT or
                    if (on) InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD else InputType.TYPE_TEXT_VARIATION_PASSWORD
            }
        }
        val otp = input("کد دومرحله‌ای (اگر دارید)")
        otp.inputType = InputType.TYPE_CLASS_NUMBER
        val captchaArt = tv("", 10f, FG).apply {
            typeface = Typeface.MONOSPACE; textDirection = View.TEXT_DIRECTION_LTR
            setPadding(dp(8), dp(8), dp(8), dp(8))
        }
        val captchaScroll = HorizontalScrollView(this).apply {
            visibility = View.GONE; background = card(); addView(captchaArt)
        }
        val captchaInput = input("حروف کپچا").apply { visibility = View.GONE }
        val statusLine = tv("", 12.5f, AMBER).apply {
            textDirection = View.TEXT_DIRECTION_RTL; visibility = View.GONE
        }
        var captchaId: String? = null
        var captchaRequired = false
        val box = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_RTL
            setPadding(dp(16), dp(8), dp(16), dp(4))
        }
        box.addView(tv(OfficialSitePlan.WINDS_FREE_DESC, 12.5f, DIM).apply {
            textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, 0, 0, dp(10))
        }, LinearLayout.LayoutParams(-1, -2))
        for (f in listOf<View>(user, pass, show, otp, captchaScroll, captchaInput, statusLine))
            box.addView(f, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(8) })
        val dlg = AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert)
            .setTitle("ورود به Windscribe")
            .setView(ScrollView(this).apply { addView(box) })
            .setPositiveButton("ورود", null).setNegativeButton("لغو", null)
            .setNeutralButton("ساخت حساب رایگان") { _, _ ->
                startActivity(OfficialSiteActivity.intent(this, OfficialSitePlan.Site.WindscribeSignup))
            }.show()
        dlg.window?.decorView?.layoutDirection = View.LAYOUT_DIRECTION_RTL
        dlg.setOnDismissListener { pass.setText("") } // رمز با بستن دیالوگ پاک می‌شود
        dlg.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
            val u = user.text.toString(); val p = pass.text.toString()
            val o = otp.text.toString(); val cap = captchaInput.text.toString()
            WindsPlan.signInError(u, p, o, cap, captchaRequired)?.let {
                statusLine.text = it; statusLine.visibility = View.VISIBLE; return@setOnClickListener
            }
            if (busy) { toast("در حال انجام است؛ کمی صبر کنید"); return@setOnClickListener }
            statusLine.text = "در حال ورود و گرفتن سرورها…"; statusLine.visibility = View.VISIBLE
            bgValue({ WindsNet.login(this, u, p, o, cap, captchaId) }) { outcome, ex ->
                when {
                    ex != null -> statusLine.text = "ورود Windscribe نشد: $ex"
                    outcome == null -> statusLine.text = WindsNet.lastError ?: "ورود Windscribe نشد"
                    outcome.kind == WindsPlan.OutcomeKind.Ok -> {
                        dlg.dismiss(); windsSyncTried = true
                        toast(WindsNet.lastError?.let { "وارد شدید؛ گرفتن سرورها نشد، «تازه‌کردن سرورهای Windscribe» را بزنید" }
                            ?: "وارد Windscribe شدید و سرورها گرفته شدند؛ حالا «اتصال» را بزنید")
                        updateMode()
                    }
                    outcome.kind == WindsPlan.OutcomeKind.NeedCaptcha -> {
                        captchaRequired = true; captchaId = outcome.captchaId
                        captchaArt.text = outcome.captcha ?: ""
                        captchaScroll.visibility = if (outcome.captcha.isNullOrEmpty()) View.GONE else View.VISIBLE
                        captchaInput.visibility = View.VISIBLE; captchaInput.setText("")
                        statusLine.text = outcome.message; captchaInput.requestFocus()
                    }
                    outcome.kind == WindsPlan.OutcomeKind.NeedTwoFa -> {
                        statusLine.text = outcome.message; otp.requestFocus()
                    }
                    else -> statusLine.text = outcome.message
                }
            }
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
                background = Portal.glass(this@MainActivity, 12, if (chosen) Portal.alpha(Portal.CYAN, 34) else CARD, if (chosen) Portal.CYAN else Portal.GLASS_BORDER)
            }
            c.addView(tv((if (chosen) "✓ " else "") + o.title, 14f, if (chosen) Portal.LILAC else FG, true).apply { textDirection = View.TEXT_DIRECTION_RTL }, LinearLayout.LayoutParams(-1, -2))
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
        if (i.hasExtra("mode")) selectMode(i.getIntExtra("mode", 0), true)
        if (i.hasExtra("region")) {   // تست خودکار: --es region DE
            val code = i.getStringExtra("region") ?: ""
            val idx = REGIONS.indexOfFirst { it.first == code }.coerceAtLeast(0)
            region.setSelection(idx); App.prefs(this).edit().putString("psiphonRegion", REGIONS[idx].first).commit()
        }
        // برای اسکرین‌شات خودکار: --ez open_split true [--es tab sites] | --ez show_menu true | --ei page N
        if (i.hasExtra("page")) show(i.getIntExtra("page", 0).coerceIn(0, 2))
        if (i.getBooleanExtra("open_split", false)) { i.removeExtra("open_split"); openSplit(i.getStringExtra("tab")) }
        if (i.getBooleanExtra("show_menu", false)) { i.removeExtra("show_menu"); show(2) }
        if (i.getBooleanExtra("open_notifs", false)) { i.removeExtra("open_notifs"); bell.post { openNotes() } }
        if (i.getBooleanExtra("disconnect", false)) { i.removeExtra("disconnect"); RahVpnService.stop(this) }
        if (i.getBooleanExtra("autoconnect", false) && State.status == State.S.Off) { i.removeExtra("autoconnect"); connect() }
    }

    override fun onResume() { super.onResume(); State.listen(refresh); if (::optBox.isInitialized) updateMode(); render(); lastRx = -1; ui.removeCallbacks(tick); ui.post(tick) }
    override fun onPause() { ui.removeCallbacks(tick); State.unlisten(refresh); super.onPause() }

    private fun toggle() {
        val now = SystemClock.elapsedRealtime()
        if (!ModeUiPlan.tapAllowed(lastTapMs, now)) return
        lastTapMs = now
        if (State.status == State.S.Off) connect() else RahVpnService.stop(this)
    }

    /** دلیل خاکستری‌بودن دکمهٔ اتصال برای روش داده‌شده؛ null = اتصال مجاز (حساب/کانفیگ آماده است). */
    private fun connectGate(m: Mode = Mode.values()[modeIdx]): String? {
        val wg = ModeUiPlan.sourceFor(m)?.let { WgStore.configs(this, it).size + WgStore.ovpnImports(this, it).size } ?: 0
        return ModeUiPlan.connectGate(m, FenixNet.signedIn(this), GhostNet.signedIn(this), wg,
            pref(TorPlan.TRANSPORT_KEY), pref(TorPlan.BRIDGES_KEY), VeiloraNet.hasLink(this))
    }

    /**
     * سوییچ مستقیم روش هنگام اتصال (هم‌تراز ویندوز): کلیک تراشهٔ روش دیگر اتصال فعلی را
     * قطع و روش تازه را وصل می‌کند. دروازهٔ حساب/کانفیگ اول چک می‌شود؛ اگر روش تازه آماده
     * نیست هشدار فارسی می‌آید و اتصال فعلی دست نمی‌خورد. منوها در هر حال فعال می‌مانند.
     * ACTION_CONNECT در سرویس teardown نسل قبلی + مسابقهٔ تازه است، پس قطع و اتصال یکی است.
     */
    private fun switchMode(i: Int) {
        val m = Mode.values()[i]
        // روش حسابیِ آماده‌نشده هنگام اتصال: اتصال فعلی می‌ماند، دلیل گفته می‌شود و تنظیمات همان روش باز می‌شود تا کاربر همان‌جا وارد شود
        connectGate(m)?.let { selectMode(i, true); toast(it); return }
        if (State.remote?.deprecated == true) return
        selectMode(i, true)
        State.log("سوییچ مستقیم به روش «${MODES[i]}»…")
        val p = VpnService.prepare(this)
        if (p != null) startActivityForResult(p, 1) else RahVpnService.start(this, m)
    }

    /** Item 6: a Ghostunnel country / protocol change reconnects a live Ghostunnel connection with the new pick (ModeUiPlan.reconnectOnSetting). */
    private fun ghostSettingChanged(what: String) {
        val live = State.status != State.S.Off
        val uses = Mode.values()[modeIdx] == Mode.Ghost || State.title.contains("Ghostunnel")
        if (!ModeUiPlan.reconnectOnSetting(live, uses)) { State.log("Ghostunnel: $what (از اتصال بعدی)"); return }
        if (State.remote?.deprecated == true) return
        State.log("Ghostunnel: $what — اتصال فعلی با تنظیم تازه دوباره وصل می‌شود")
        val p = VpnService.prepare(this)
        if (p != null) startActivityForResult(p, 1) else RahVpnService.start(this, Mode.values()[modeIdx])
    }

    private fun connect() {
        connectGate()?.let { toast(it); render(); return }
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
        if (s.active) splitLine.text = "جداسازی تونل روشن است: ${s.apps.size} برنامه، ${s.domains.size} سایت — " + if (s.only) "فقط این‌ها از تونل می‌روند" else "این‌ها مستقیم می‌روند"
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
        sub.text = when {
            State.status == State.S.Off && connectGate() != null -> connectGate()!!
            State.status == State.S.On && State.title.isNotEmpty() -> "${State.title} · ${clock((SystemClock.elapsedRealtime() - onSince) / 1000)}"
            else -> State.info
        }
    }

    private fun render() {
        when (State.status) {
            State.S.Off -> { orb.state = PortalButton.St.Off; status.text = "قطع است"; status.setTextColor(FG); onSince = 0 }
            State.S.Connecting -> { orb.state = PortalButton.St.Connecting; status.text = "در حال اتصال…"; status.setTextColor(Portal.AMBER); onSince = 0 }
            State.S.NoNetwork -> { orb.state = PortalButton.St.Connecting; status.text = "منتظر شبکه"; status.setTextColor(Portal.RED); onSince = 0 }
            State.S.On -> { orb.state = PortalButton.St.On; status.text = "متصل"; status.setTextColor(Portal.CYAN); if (onSince == 0L) onSince = SystemClock.elapsedRealtime() }
            State.S.NoData -> { orb.state = PortalButton.St.NoData; status.text = "وصل، ولی داده رد نمی‌کند"; status.setTextColor(Portal.RED); onSince = 0 }
        }
        val gate = if (State.status == State.S.Off) connectGate() else null
        orb.isEnabled = gate == null
        orb.contentDescription = when {
            State.status == State.S.On || State.status == State.S.NoData || State.status == State.S.Connecting -> "قطع اتصال"
            gate != null -> gate
            else -> "اتصال"
        }
        if (gate != null && ::sub.isInitialized) sub.text = gate
        renderSub()
        val err = State.error
        errLine.visibility = if (err != null && State.status == State.S.Off) View.VISIBLE else View.GONE
        errLine.text = err ?: ""
        // تراشه‌ها و انتخاب کشور همیشه فعال‌اند (منوها هنگام اتصال هم در دسترس‌اند)؛ خاکستری فقط دکمهٔ اتصال است
        chips.forEach { it.isEnabled = true }; region.isEnabled = true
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
    private fun openNotes() {
        val list = State.notes
        App.markSeen(this, list.map { it.seenKey })
        renderBell()
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; layoutDirection = View.LAYOUT_DIRECTION_RTL; setPadding(dp(14), dp(8), dp(14), dp(8)) }
        if (list.isEmpty()) box.addView(tv("اعلانی نیست", 14f, DIM).apply { gravity = Gravity.CENTER; setPadding(0, dp(16), 0, dp(16)) }, LinearLayout.LayoutParams(-1, -2))
        for (n in list) {
            val c = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; background = Portal.glass(this@MainActivity, 12, CARD); setPadding(dp(12), dp(10), dp(12), dp(10)) }
            c.addView(tv(n.title, 15f, FG, true).apply { textDirection = View.TEXT_DIRECTION_RTL }, LinearLayout.LayoutParams(-1, -2))
            if (!n.date.isNullOrEmpty()) c.addView(tv(n.date, 11f, DIM).apply { textDirection = View.TEXT_DIRECTION_RTL }, LinearLayout.LayoutParams(-1, -2))
            if (n.message.isNotEmpty()) c.addView(tv(n.message, 13f, FG).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(4), 0, 0) }, LinearLayout.LayoutParams(-1, -2))
            n.url?.let { u -> c.addView(tv("باز کردن لینک", 13f, Portal.LILAC, true).apply { textDirection = View.TEXT_DIRECTION_RTL; setPadding(0, dp(6), 0, dp(2)); setOnClickListener { open(u) } }, LinearLayout.LayoutParams(-1, -2)) }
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
                if (State.status == State.S.Off) orb.isEnabled = false
                showBanner("این نسخه منسوخ شده؛ برای دریافت نسخهٔ جدید بزنید", r.download)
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

/** متن با گرادیان فیروزه‌ای/بنفش (عنوان «راه‌وی‌پی‌ان»). */
class GradientText(c: Context, text: String, sp: Float) : TextView(c) {
    init {
        this.text = text; textSize = sp; typeface = Typeface.create("sans-serif-medium", Typeface.BOLD)
        setTextColor(Portal.CYAN); textDirection = View.TEXT_DIRECTION_RTL; letterSpacing = 0f
    }
    override fun onSizeChanged(w: Int, h: Int, ow: Int, oh: Int) {
        super.onSizeChanged(w, h, ow, oh)
        paint.shader = LinearGradient(0f, 0f, w.toFloat(), 0f, intArrayOf(Portal.CYAN, Portal.VIOLET, Portal.PINK), null, Shader.TileMode.CLAMP)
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
