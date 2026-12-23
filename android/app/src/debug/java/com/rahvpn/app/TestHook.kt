package com.rahvpn.app

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.util.Log

/**
 * قلاب تست خودکار جداسازی تونل (CI). فقط فرستنده‌ای که android.permission.DUMP دارد (adb shell / سیستم) می‌تواند آن را
 * صدا بزند؛ برنامه‌های عادی این مجوز را نمی‌گیرند. همان مسیر «ذخیره» صفحهٔ تنظیمات را اجرا می‌کند (ذخیره + اتصال دوباره اگر وصل است).
 *   am broadcast -n com.rahvpn.app/.TestHook -a com.rahvpn.app.TEST_SPLIT --es split_mode bypass|only --es split_apps a,b --es split_domains x.com,y.com
 *   am broadcast -n com.rahvpn.app/.TestHook -a com.rahvpn.app.TEST_SPLIT --ez clear true
 * v0.10.6 اعلان‌ها: یک configs.json آزمایشی (base64) به‌جای گیت‌هاب؛ --ez reset_seen true خوانده‌شده‌های اعلان را پاک می‌کند
 *   am broadcast -n com.rahvpn.app/.TestHook -a com.rahvpn.app.TEST_NOTIFS --es json_b64 <base64> [--ez reset_seen true]
 * 0.12.2: am broadcast -n com.rahvpn.app/.TestHook -a com.rahvpn.app.TEST_BPB --es links_b64 <base64> --ei chosen <i|-1>
 */
class TestHook : BroadcastReceiver() {
    override fun onReceive(c: Context, i: Intent) {
        if (i.action == "com.rahvpn.app.TEST_NOTIFS") {
            if (i.getBooleanExtra("reset_seen", false)) {
                val p = App.prefs(c); val s = p.getStringSet("seen", emptySet())!!
                p.edit().putStringSet("seen", s.filterNot { it.startsWith("n:") || it.startsWith("a:") }.toSet()).commit()
            }
            val json = String(android.util.Base64.decode(i.getStringExtra("json_b64") ?: "", android.util.Base64.DEFAULT), Charsets.UTF_8)
            State.notes = Remote.notesOf(json); State.notesFromTest = true; State.changed()
            Log.i("RahVPN", "RAH_NOTIFS_SET count=${State.notes.size} unread=${State.notes.count { !App.isSeen(c, it.seenKey) }}")
            return
        }
        // 0.12.2 pro features (smoke): کانفیگ‌های BPB آزمایشی (base64، هر خط یک لینک) و انتخاب یکی (اندیس؛ ‎-1 = خودکار)
        //   am broadcast -n com.rahvpn.app/.TestHook -a com.rahvpn.app.TEST_BPB --es links_b64 <base64> --ei chosen 0
        if (i.action == "com.rahvpn.app.TEST_BPB") {
            val links = String(android.util.Base64.decode(i.getStringExtra("links_b64") ?: "", android.util.Base64.DEFAULT), Charsets.UTF_8)
            val m = BpbConfigs.merge("", links); val l = BpbConfigs.links(m.stored); val k = i.getIntExtra("chosen", -1)
            App.prefs(c).edit().putString(BpbPanel.CONFIGS_KEY, m.stored).putString(BpbChoice.CHOSEN_KEY, l.getOrNull(k)?.let { BpbChoice.serverKey(it.raw) } ?: "").commit()
            Log.i("RahVPN", "RAH_BPB_SET configs=${m.total} chosen=${if (k in l.indices) k else -1}")
            return
        }
        if (i.action != "com.rahvpn.app.TEST_SPLIT") return
        fun csv(k: String) = (i.getStringExtra(k) ?: "").split(',').map { it.trim() }.filter { it.isNotEmpty() }
        val s = if (i.getBooleanExtra("clear", false)) SplitConfig(false, emptyList(), emptyList())
            else SplitConfig(i.getStringExtra("split_mode") == "only", csv("split_apps"), csv("split_domains").mapNotNull { Split.normalizeDomain(it) })
        Split.save(c, s)
        val reconnect = State.status != State.S.Off
        Log.i("RahVPN", "RAH_SPLIT_SET only=${s.only} apps=${s.apps} domains=${s.domains} reconnect=$reconnect")
        if (reconnect) RahVpnService.reconnect(c)
    }
}
