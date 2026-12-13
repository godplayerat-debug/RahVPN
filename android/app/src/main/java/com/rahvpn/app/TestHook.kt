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
 */
class TestHook : BroadcastReceiver() {
    override fun onReceive(c: Context, i: Intent) {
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
