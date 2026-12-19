package com.rahvpn.app

import android.app.Activity
import android.content.Intent
import android.content.pm.PackageManager
import android.content.res.ColorStateList
import android.graphics.Typeface
import android.graphics.drawable.Drawable
import android.graphics.drawable.GradientDrawable
import android.os.Bundle
import android.text.Editable
import android.text.TextWatcher
import android.view.Gravity
import android.view.KeyEvent
import android.view.View
import android.view.ViewGroup
import android.view.inputmethod.EditorInfo
import android.widget.BaseAdapter
import android.widget.CheckBox
import android.widget.EditText
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ListView
import android.widget.RadioButton
import android.widget.RadioGroup
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import com.rahvpn.app.MainActivity.Companion.AMBER
import com.rahvpn.app.MainActivity.Companion.BG
import com.rahvpn.app.MainActivity.Companion.BLUE
import com.rahvpn.app.MainActivity.Companion.CARD
import com.rahvpn.app.MainActivity.Companion.DIM
import com.rahvpn.app.MainActivity.Companion.FG
import com.rahvpn.app.MainActivity.Companion.RED
import java.util.Locale
import kotlin.concurrent.thread

/** صفحهٔ «جداسازی تونل (برنامه‌ها و سایت‌ها)» — هم‌طراحی با SplitForm ویندوز 0.10.5. */
class SplitActivity : Activity() {
    private class AppInfo(val pkg: String, val label: String, val icon: Drawable?, val internet: Boolean, val installed: Boolean)
    private sealed class Row {
        class Header(val text: String, val color: Int) : Row()
        class Item(val app: AppInfo, val reason: String?) : Row()
    }

    private var only = false
    private val apps = LinkedHashSet<String>()
    private val doms = ArrayList<String>()
    private var all: List<AppInfo> = emptyList()
    private var loaded = false
    private var rows: List<Row> = emptyList()

    private lateinit var search: EditText; private lateinit var list: ListView; private lateinit var adapter: RowAdapter
    private lateinit var appsPane: View; private lateinit var sitesPane: View
    private lateinit var tabApps: TextView; private lateinit var tabSites: TextView
    private lateinit var domBox: LinearLayout; private lateinit var domIn: EditText; private lateinit var warn: TextView

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()
    private fun tv(text: String, sp: Float, color: Int, bold: Boolean = false) = TextView(this).apply {
        this.text = text; textSize = sp; setTextColor(color); if (bold) typeface = Typeface.DEFAULT_BOLD; textDirection = View.TEXT_DIRECTION_RTL
    }
    private fun round(color: Int, r: Int = 10) = GradientDrawable().apply { setColor(color); cornerRadius = dp(r).toFloat() }
    private fun button(text: String, color: Int = CARD, fg: Int = FG) = tv(text, 14f, fg, true).apply {
        gravity = Gravity.CENTER; background = round(color); setPadding(dp(12), dp(10), dp(12), dp(10)); isClickable = true
    }
    private fun edit(hint: String) = EditText(this).apply {
        this.hint = hint; setTextColor(FG); setHintTextColor(DIM); textSize = 14f; background = round(CARD)
        setPadding(dp(12), dp(10), dp(12), dp(10)); isSingleLine = true; textDirection = View.TEXT_DIRECTION_ANY_RTL
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val s = Split.load(this)
        only = s.only; apps.addAll(s.apps); doms.addAll(s.domains)

        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; setBackgroundColor(BG); setPadding(dp(16), dp(14), dp(16), dp(10))
            layoutDirection = View.LAYOUT_DIRECTION_RTL
        }
        root.addView(tv("جداسازی تونل", 22f, FG, true))
        root.addView(tv("برنامه‌ها و سایت‌هایی که مستقیم (بدون تونل) یا فقط از تونل بروند", 12f, DIM), LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(6) })

        val rg = RadioGroup(this).apply { orientation = RadioGroup.VERTICAL }
        val rBypass = radio("موارد انتخاب‌شده مستقیم بروند (بدون تونل)", 1)
        val rOnly = radio("فقط موارد انتخاب‌شده از تونل بروند (بقیه مستقیم)", 2)
        rg.addView(rBypass); rg.addView(rOnly)
        rg.check(if (only) 2 else 1)
        rg.setOnCheckedChangeListener { _, id -> only = id == 2; updateWarn() }
        root.addView(rg, LinearLayout.LayoutParams(-1, -2))

        val tabs = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; background = round(CARD, 12); setPadding(dp(4), dp(4), dp(4), dp(4)) }
        tabApps = tv("برنامه‌ها", 15f, FG, true).apply { gravity = Gravity.CENTER; setPadding(0, dp(8), 0, dp(8)); setOnClickListener { showTab(false) } }
        tabSites = tv("سایت‌ها", 15f, FG, true).apply { gravity = Gravity.CENTER; setPadding(0, dp(8), 0, dp(8)); setOnClickListener { showTab(true) } }
        tabs.addView(tabApps, LinearLayout.LayoutParams(0, -2, 1f)); tabs.addView(tabSites, LinearLayout.LayoutParams(0, -2, 1f))
        root.addView(tabs, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })

        warn = tv("⚠ روی اندروید در حالت «فقط موارد انتخاب‌شده»، اگر برنامه‌ای انتخاب شود فقط همان برنامه‌ها وارد تونل می‌شوند و فهرست سایت‌ها اعمال نمی‌شود. برای مسیر‌دهی سایت‌ها، برنامه‌ها را خالی بگذارید.", 12f, AMBER)
        root.addView(warn, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(6) })

        // ── برنامه‌ها ──
        val ap = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        search = edit("جستجوی برنامه…")
        search.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun onTextChanged(s: CharSequence?, a: Int, b: Int, c: Int) {}
            override fun afterTextChanged(e: Editable?) { rebuild() }
        })
        ap.addView(search, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        adapter = RowAdapter()
        list = ListView(this).apply { divider = android.graphics.drawable.ColorDrawable(android.graphics.Color.TRANSPARENT); dividerHeight = dp(4); this.adapter = this@SplitActivity.adapter; isVerticalScrollBarEnabled = true }
        list.setOnItemClickListener { _, _, pos, _ -> (rows.getOrNull(pos) as? Row.Item)?.let { toggle(it.app.pkg) } }
        ap.addView(list, LinearLayout.LayoutParams(-1, 0, 1f).apply { topMargin = dp(6) })
        appsPane = ap

        // ── سایت‌ها ──
        val sp = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        val inRow = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL }
        domIn = edit("مثلاً aparat.com یا لینک کامل سایت").apply {
            imeOptions = EditorInfo.IME_ACTION_DONE; inputType = android.text.InputType.TYPE_CLASS_TEXT or android.text.InputType.TYPE_TEXT_VARIATION_URI
            setOnEditorActionListener { _, a, ev -> if (a == EditorInfo.IME_ACTION_DONE || ev?.keyCode == KeyEvent.KEYCODE_ENTER) { addDomain(); true } else false }
        }
        inRow.addView(domIn, LinearLayout.LayoutParams(0, -2, 1f))
        inRow.addView(button("افزودن", BLUE, android.graphics.Color.WHITE).apply { setOnClickListener { addDomain() } }, LinearLayout.LayoutParams(-2, -2).apply { marginStart = dp(8) })
        sp.addView(inRow, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        sp.addView(tv("زیردامنه‌ها هم شامل می‌شوند (aparat.com ← www.aparat.com و …). افزودن سریع:", 12f, DIM), LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        for ((title, ds) in Split.PRESETS) {
            sp.addView(button("+ $title").apply {
                setOnClickListener { for (d in ds) if (d !in doms) doms.add(d); fillDomains(); updateWarn() }
            }, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(6) })
        }
        domBox = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; background = round(CARD); setPadding(dp(10), dp(4), dp(10), dp(4)) }
        sp.addView(domBox, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(10) })
        sp.addView(tv("نکته: جداسازی سایت‌ها برای اتصال‌های TCP و UDP با DNS معمولی گوشی کار می‌کند؛ اگر «DNS خصوصی» گوشی یا DNS امن مرورگر روشن باشد، سایت‌ها از هم تشخیص داده نمی‌شوند (همه از تونل می‌روند).", 11f, DIM),
            LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        sitesPane = ScrollView(this).apply { addView(sp); isFillViewport = true }

        val content = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        content.addView(appsPane, LinearLayout.LayoutParams(-1, -1)); content.addView(sitesPane, LinearLayout.LayoutParams(-1, -1))
        root.addView(content, LinearLayout.LayoutParams(-1, 0, 1f))

        // ── پایین ──
        root.addView(tv("تغییرات در اتصال بعدی اعمال می‌شود؛ اگر الان وصل هستید، با ذخیره خودکار دوباره وصل می‌شود.", 11f, DIM), LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        val bottom = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        bottom.addView(button("ذخیره", BLUE, android.graphics.Color.WHITE).apply { setOnClickListener { save() } }, LinearLayout.LayoutParams(0, -2, 1f))
        bottom.addView(button("انصراف").apply { setOnClickListener { finish() } }, LinearLayout.LayoutParams(0, -2, 1f).apply { marginStart = dp(10) })
        root.addView(bottom, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        setContentView(root)
        // 0.11.10 targetSdk 36: edge-to-edge on Android 15/16 (also the keyboard: adjustResize no longer resizes) — EdgeToEdge.kt
        EdgeToEdge.apply(root); EdgeToEdge.report("split", root, root.getChildAt(0), bottom)

        showTab(intent?.getStringExtra("tab") == "sites")
        fillDomains(); updateWarn(); rebuild()
        loadApps()
    }

    private fun radio(text: String, id: Int) = RadioButton(this).apply {
        this.id = id; this.text = text; setTextColor(FG); textSize = 14f; buttonTintList = ColorStateList.valueOf(BLUE)
        textDirection = View.TEXT_DIRECTION_RTL; setPadding(dp(6), dp(4), dp(6), dp(4))
    }

    private fun showTab(sites: Boolean) {
        appsPane.visibility = if (sites) View.GONE else View.VISIBLE
        sitesPane.visibility = if (sites) View.VISIBLE else View.GONE
        tabApps.background = if (!sites) round(BLUE, 9) else null; tabSites.background = if (sites) round(BLUE, 9) else null
        tabApps.text = "برنامه‌ها" + if (apps.isNotEmpty()) " (${apps.size})" else ""
        tabSites.text = "سایت‌ها" + if (doms.isNotEmpty()) " (${doms.size})" else ""
    }
    private fun updateWarn() {
        warn.visibility = if (only && apps.isNotEmpty() && doms.isNotEmpty()) View.VISIBLE else View.GONE
        showTab(sitesPane.visibility == View.VISIBLE)
    }

    @Suppress("DEPRECATION")
    private fun loadApps() = thread(isDaemon = true, name = "apps") {
        val pm = packageManager
        val res = try { pm.queryIntentActivities(Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER), 0) } catch (_: Exception) { emptyList() }
        val seen = HashSet<String>(); val out = ArrayList<AppInfo>()
        for (r in res) {
            val ai = r.activityInfo?.applicationInfo ?: continue
            if (ai.packageName == packageName || !seen.add(ai.packageName)) continue
            val label = try { ai.loadLabel(pm).toString() } catch (_: Exception) { ai.packageName }
            val icon = try { ai.loadIcon(pm) } catch (_: Exception) { null }
            out.add(AppInfo(ai.packageName, label, icon, pm.checkPermission(android.Manifest.permission.INTERNET, ai.packageName) == PackageManager.PERMISSION_GRANTED, true))
        }
        // انتخاب‌شده‌هایی که آیکون لانچر ندارند (مثلاً سرویس‌ها) ولی نصب‌اند
        for (pkg in apps.toList()) if (pkg !in seen) try {
            val ai = pm.getApplicationInfo(pkg, 0); seen.add(pkg)
            out.add(AppInfo(pkg, ai.loadLabel(pm).toString(), ai.loadIcon(pm), pm.checkPermission(android.Manifest.permission.INTERNET, pkg) == PackageManager.PERMISSION_GRANTED, true))
        } catch (_: Exception) { }
        runOnUiThread { all = out; loaded = true; rebuild() }
    }

    /** پیشنهادها (فقط نصب‌شده‌ها) + همهٔ برنامه‌ها: انتخاب‌شده‌ها بالا، بعد برنامه‌های دارای مجوز اینترنت، بعد بقیه */
    private fun rebuild() {
        val q = search.text.toString().trim().lowercase(Locale.ROOT)
        fun hit(a: AppInfo) = q.isEmpty() || a.label.lowercase(Locale.ROOT).contains(q) || a.pkg.lowercase(Locale.ROOT).contains(q)
        val known = all.associateBy { it.pkg }
        val missing = apps.filter { it !in known }.map { AppInfo(it, it, null, true, false) }
        val r = ArrayList<Row>()
        if (!loaded) r.add(Row.Header("در حال خواندن برنامه‌های نصب‌شده…", DIM))
        else {
            val sugg = all.mapNotNull { a -> Split.suggestionFor(a.pkg)?.let { a to it } }.filter { hit(it.first) }.sortedBy { it.first.label.lowercase(Locale.ROOT) }
            r.add(Row.Header("پیشنهاد هوشمند (روی گوشی شما نصب است)", AMBER))
            if (sugg.isEmpty()) r.add(Row.Header("— برنامهٔ پیشنهادی پیدا نشد —", DIM))
            sugg.forEach { r.add(Row.Item(it.first, it.second)) }
            r.add(Row.Header("همهٔ برنامه‌ها (انتخاب‌شده‌ها و برنامه‌های اینترنتی بالاتر)", DIM))
            (missing + all).filter { hit(it) }
                .sortedWith(compareBy<AppInfo>({ it.pkg !in apps }, { !it.internet }, { it.label.lowercase(Locale.ROOT) }))
                .forEach { r.add(Row.Item(it, null)) }
        }
        rows = r; adapter.notifyDataSetChanged()
    }

    private fun toggle(pkg: String) { if (!apps.remove(pkg)) apps.add(pkg); rebuild(); updateWarn() }

    private fun addDomain() {
        val d = Split.normalizeDomain(domIn.text.toString())
        if (d == null) { domIn.background = round(android.graphics.Color.rgb(80, 30, 30)); return }
        domIn.background = round(CARD)
        if (d !in doms) doms.add(d)
        domIn.setText(""); fillDomains(); updateWarn()
    }

    private fun fillDomains() {
        domBox.removeAllViews()
        if (doms.isEmpty()) { domBox.addView(tv("— هنوز سایتی اضافه نشده —", 13f, DIM).apply { setPadding(0, dp(10), 0, dp(10)) }); return }
        for (d in doms.toList()) {
            val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setPadding(0, dp(4), 0, dp(4)) }
            row.addView(tv(d, 14f, FG).apply { textDirection = View.TEXT_DIRECTION_LTR; gravity = Gravity.START }, LinearLayout.LayoutParams(0, -2, 1f))
            row.addView(tv("✕", 16f, RED, true).apply {
                setPadding(dp(12), dp(4), dp(12), dp(4)); contentDescription = "حذف $d"
                setOnClickListener { doms.remove(d); fillDomains(); updateWarn() }
            })
            domBox.addView(row, LinearLayout.LayoutParams(-1, -2))
        }
        if (doms.size > 1) domBox.addView(tv("پاک کردن همه", 13f, RED).apply {
            gravity = Gravity.CENTER; setPadding(0, dp(8), 0, dp(8)); setOnClickListener { doms.clear(); fillDomains(); updateWarn() }
        }, LinearLayout.LayoutParams(-1, -2))
    }

    private fun save() {
        Split.save(this, SplitConfig(only, apps.toList(), doms.toList()))
        val on = State.status != State.S.Off
        State.log("تنظیمات جداسازی ذخیره شد: ${apps.size} برنامه، ${doms.size} سایت، " + if (only) "فقط انتخاب‌شده‌ها از تونل" else "انتخاب‌شده‌ها مستقیم")
        if (on) RahVpnService.reconnect(this)
        Toast.makeText(this, if (on) "ذخیره شد؛ دوباره وصل می‌شود…" else "ذخیره شد؛ در اتصال بعدی اعمال می‌شود", Toast.LENGTH_SHORT).show()
        finish()
    }

    private inner class RowAdapter : BaseAdapter() {
        override fun getCount() = rows.size
        override fun getItem(p: Int) = rows[p]
        override fun getItemId(p: Int) = p.toLong()
        override fun getViewTypeCount() = 2
        override fun getItemViewType(p: Int) = if (rows[p] is Row.Header) 0 else 1
        override fun isEnabled(p: Int) = rows[p] is Row.Item
        override fun areAllItemsEnabled() = false

        override fun getView(p: Int, v: View?, parent: ViewGroup): View = when (val r = rows[p]) {
            is Row.Header -> ((v as? TextView) ?: tv("", 13f, DIM, true).apply { setPadding(dp(4), dp(12), dp(4), dp(6)) }).apply { text = r.text; setTextColor(r.color) }
            is Row.Item -> {
                val h = (v?.tag as? Holder) ?: Holder()
                val a = r.app; val sel = a.pkg in apps
                h.icon.setImageDrawable(a.icon ?: getDrawable(android.R.drawable.sym_def_app_icon))
                h.label.text = a.label + if (!a.installed) " (نصب نیست)" else ""
                h.label.setTextColor(if (sel) BLUE else if (a.internet) FG else DIM)
                h.pkg.text = a.pkg + if (!a.internet && a.installed) " • بدون اینترنت" else ""
                h.reason.text = r.reason ?: ""; h.reason.visibility = if (r.reason != null) View.VISIBLE else View.GONE
                h.check.isChecked = sel
                h.root
            }
        }
    }

    private inner class Holder {
        val root = LinearLayout(this@SplitActivity).apply {
            orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL; setPadding(dp(8), dp(6), dp(8), dp(6))
            background = round(CARD, 8); layoutDirection = View.LAYOUT_DIRECTION_RTL
        }
        val icon = ImageView(this@SplitActivity)
        val label = tv("", 15f, FG, true).apply { isSingleLine = true; ellipsize = android.text.TextUtils.TruncateAt.END }
        val pkg = tv("", 11f, DIM).apply { isSingleLine = true; textDirection = View.TEXT_DIRECTION_LTR; gravity = Gravity.END; ellipsize = android.text.TextUtils.TruncateAt.MIDDLE }
        val reason = tv("", 11f, AMBER)
        val check = CheckBox(this@SplitActivity).apply { isClickable = false; isFocusable = false; buttonTintList = ColorStateList.valueOf(BLUE) }
        init {
            root.addView(icon, LinearLayout.LayoutParams(dp(36), dp(36)))
            val texts = LinearLayout(this@SplitActivity).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(10), 0, dp(10), 0) }
            texts.addView(label, LinearLayout.LayoutParams(-1, -2)); texts.addView(pkg, LinearLayout.LayoutParams(-1, -2)); texts.addView(reason, LinearLayout.LayoutParams(-1, -2))
            root.addView(texts, LinearLayout.LayoutParams(0, -2, 1f))
            root.addView(check)
            root.layoutParams = android.widget.AbsListView.LayoutParams(-1, -2)
            root.tag = this
        }
    }
}
