package com.rahvpn.app

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.graphics.Color
import android.graphics.Typeface
import android.os.Bundle
import android.text.InputFilter
import android.view.View
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Spinner
import android.widget.TextView
import android.widget.Toast

/**
 * «مرورگرها» (owner item 3) on Android: profile list + create/delete in the main process. Opening a profile
 * starts BrowserWindowActivity in the dedicated :browser process (own WebView data directory = identity,
 * own ProxyController). One browser window at a time on Android: the proxy override and the data-directory
 * suffix are per-process, so a second profile opens only after the first window closes (its process exits).
 */
class BrowserActivity : Activity() {
    private lateinit var col: LinearLayout
    private lateinit var status: TextView
    private var profiles: List<BrowserProfile> = emptyList()

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()
    private fun tv(text: String, sp: Float, color: Int, bold: Boolean = false) = TextView(this).apply {
        this.text = text; textSize = sp; setTextColor(color); if (bold) typeface = Typeface.DEFAULT_BOLD
        textDirection = View.TEXT_DIRECTION_RTL
    }
    private fun btn(text: String, onClick: () -> Unit) = Button(this).apply {
        this.text = text; textSize = 14f; setTextColor(Portal.FG); isAllCaps = false
        background = Portal.glass(this@BrowserActivity, 14, Color.argb(70, 56, 189, 248), Color.argb(120, 103, 232, 249))
        setPadding(dp(12), dp(10), dp(12), dp(10)); setOnClickListener { onClick() }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.statusBarColor = Portal.BG_TOP; window.navigationBarColor = Portal.BG_BOTTOM
        col = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(14), dp(16), dp(16))
            background = Portal.bg(); layoutDirection = View.LAYOUT_DIRECTION_RTL
        }
        col.addView(tv("مرورگر امن جدا", 21f, Portal.FG, true))
        col.addView(tv("هر مرورگر روش و هویت جدا دارد و فقط از همان روش باز می‌شود؛ " +
            "اگر روشش بیفتد، مرورگر خودش بسته می‌شود تا هیچ صفحه‌ای مستقیم باز نشود.",
            13f, Portal.DIM).apply { setPadding(0, dp(4), 0, dp(12)) })
        status = tv("", 13f, Color.rgb(245, 158, 11)).apply { setPadding(0, dp(8), 0, dp(8)) }
        setContentView(ScrollView(this).apply { addView(col) })
        rebuild()
    }

    override fun onResume() { super.onResume(); rebuild() }

    private fun rebuild() {
        // keep the header (first two children), rebuild the rest
        while (col.childCount > 2) col.removeViewAt(2)
        val (list, problems) = BrowserStore.load(this)
        profiles = list
        if (profiles.isEmpty())
            col.addView(tv("هنوز مرورگری نساخته‌اید. پایین همین صفحه یکی بسازید؛ مثلاً «تور» برای شروع حساب نمی‌خواهد.",
                14f, Portal.DIM).apply { setPadding(dp(4), dp(4), dp(4), dp(10)) })
        for (p in profiles) {
            val m = BrowserPlan.methodOf(p.method)
            val ready = BrowserStore.notReadyReason(this, p)
            val card = LinearLayout(this).apply {
                orientation = LinearLayout.VERTICAL
                background = Portal.glass(this@BrowserActivity, 18); setPadding(dp(16), dp(14), dp(16), dp(14))
            }
            card.addView(tv(p.name, 16f, Portal.FG, true))
            card.addView(tv("روش این مرورگر: " + (m?.title ?: p.method) +
                (if (p.country.length == 2) " — کشور " + p.country else "") +
                (if (ready.isNotEmpty()) "\n" + ready else ""), 13f, Portal.LILAC))
            val row = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
            // owner rule: only the open button of an unconfigured account method greys, reason shown above
            row.addView(btn("باز کردن") { open(p) }.apply { isEnabled = ready.isEmpty() },
                LinearLayout.LayoutParams(0, -2, 1f))
            row.addView(btn("عوض کردن روش") { changeMethod(p) }, LinearLayout.LayoutParams(0, -2, 1f))
            row.addView(btn("حذف") { confirmDelete(p) },
                LinearLayout.LayoutParams(0, -2, 1f))
            card.addView(row)
            col.addView(card, LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(10) })
        }
        col.addView(status)
        if (problems.isNotEmpty()) status.text = problems.joinToString("\n")

        col.addView(tv("ساختن مرورگر تازه", 16f, Portal.CYAN, true)
            .apply { setPadding(dp(4), dp(18), dp(4), dp(2)) })
        col.addView(tv("روش مرورگر بعداً فقط با تأیید شما عوض می‌شود.",
            12f, Portal.DIM).apply { setPadding(dp(4), 0, dp(4), dp(10)) })
        val nameBox = EditText(this).apply {
            hint = "نام مرورگر (مثلاً: کاری)"; setTextColor(Portal.FG); setHintTextColor(Portal.DIM); textSize = 15f
            background = Portal.glass(this@BrowserActivity, 14); setPadding(dp(12), dp(10), dp(12), dp(10))
        }
        col.addView(nameBox)
        col.addView(tv("روش اتصال این مرورگر", 13f, Portal.DIM, true)
            .apply { setPadding(dp(4), dp(12), dp(4), dp(4)) })
        val methodBox = Spinner(this).apply {
            adapter = ArrayAdapter(this@BrowserActivity, android.R.layout.simple_spinner_dropdown_item,
                BrowserPlan.METHODS.map { it.title })
            setSelection(3) // Tor: no account needed
        }
        col.addView(methodBox)
        val countryBox = EditText(this).apply {
            hint = "کشور سرور، دوحرفی مثل DE (خالی = خودکار)"
            setTextColor(Portal.FG); setHintTextColor(Portal.DIM); textSize = 15f
            background = Portal.glass(this@BrowserActivity, 14); setPadding(dp(12), dp(10), dp(12), dp(10))
            filters = arrayOf(InputFilter.LengthFilter(2), InputFilter.AllCaps())
        }
        col.addView(countryBox)
        methodBox.onItemSelectedListener = object : android.widget.AdapterView.OnItemSelectedListener {
            override fun onItemSelected(p0: android.widget.AdapterView<*>?, v: View?, i: Int, id: Long) {
                val can = BrowserPlan.countryLockable(BrowserPlan.METHODS[i].id)
                countryBox.isEnabled = can
                if (!can) countryBox.setText("")
            }
            override fun onNothingSelected(p0: android.widget.AdapterView<*>?) {}
        }
        col.addView(btn("ساختن مرورگر") {
            val m = BrowserPlan.METHODS[methodBox.selectedItemPosition]
            val name = nameBox.text.toString().trim()
                .ifEmpty { m.title + " " + (profiles.size + 1) }
            val (p, why) = BrowserStore.create(this, name, m.id, countryBox.text.toString().trim())
            if (p == null) status.text = why
            else {
                State.log("مرورگر «" + p.name + "» ساخته شد (روش قفل‌شده: " + m.title +
                    (if (p.country.length == 2) "، کشور " + p.country else "") + ")")
                status.text = "مرورگر «" + p.name + "» ساخته شد."
                rebuild()
            }
        })
        col.addView(tv("نکته‌های مهم", 13f, Portal.CYAN, true)
            .apply { setPadding(dp(4), dp(18), dp(4), dp(4)) })
        col.addView(tv(BrowserPlan.unprovenNotes.joinToString("\n") { "• $it" }, 12f, Portal.DIM)
            .apply { setPadding(dp(4), 0, dp(4), 0) })
    }

    private fun open(p: BrowserProfile) {
        val ready = BrowserStore.notReadyReason(this, p)
        if (ready.isNotEmpty()) { status.text = ready; return }
        startActivity(Intent(this, BrowserWindowActivity::class.java)
            .putExtra(BrowserWindowActivity.EXTRA_ID, p.id))
    }

    private fun changeMethod(p: BrowserProfile) {
        val titles = BrowserPlan.METHODS.map { it.title }.toTypedArray()
        AlertDialog.Builder(this).setTitle("روش تازهٔ مرورگر «" + p.name + "»").setItems(titles) { _, i ->
            val m = BrowserPlan.METHODS[i]
            if (m.id == p.method) { status.text = "همین روش فعلی است."; return@setItems }
            AlertDialog.Builder(this).setTitle("تأیید عوض کردن روش مرورگر")
                .setMessage("روش مرورگر «" + p.name + "» به «" + m.title + "» عوض شود؟\nهویت و کوکی‌هایش می‌مانند.")
                .setPositiveButton("بله، عوض کن") { _, _ ->
                    val (ok, why) = BrowserStore.changeMethod(this, p, m.id)
                    status.text = if (ok) "روش مرورگر «" + p.name + "» به " + m.title + " عوض شد." else why
                    if (ok) State.log(status.text.toString()); rebuild()
                }.setNegativeButton("نه", null).show()
        }.setNegativeButton("لغو", null).show()
    }
    private fun confirmDelete(p: BrowserProfile) {
        AlertDialog.Builder(this)
            .setTitle("حذف مرورگر")
            .setMessage("مرورگر «" + p.name + "» و همهٔ داده‌هایش (کوکی، تاریخچه و ورودها) حذف شود؟")
            .setPositiveButton("حذف") { _, _ ->
                val (ok, why) = BrowserStore.delete(this, p)
                status.text = if (ok) "مرورگر «" + p.name + "» حذف شد." else why
                if (ok) State.log("مرورگر «" + p.name + "» و هویتش حذف شد")
                Toast.makeText(this, status.text, Toast.LENGTH_SHORT).show()
                rebuild()
            }
            .setNegativeButton("نه", null)
            .show()
    }
}
