package com.rahvpn.app

/**
 * 0.11.10 (Play Protect / Mobile Unwanted Software: clear disclosure of what the app sends). The app sends, to the project's own
 * stats worker only: a heartbeat (random install id, connected or not, method, app version), error codes and the telemetry
 * queue (code, method, VPN exit country, Android version, CPU type, network kind, short sanitized detail). Never browsing data,
 * sites, phone/IP of the user, contacts or files. Settings → «ارسال خودکار آمار و گزارش خطا» turns all of it off (default on,
 * as before). Gate in each sender (Remote.heartbeat, Remote.reportError, TelClient.report, TelClient.tick).
 */
object DataShare {
    const val KEY = "dataShare"
    @Volatile var on = true

    /** Disclosure text shown under the setting (Persian UI). */
    const val DISCLOSURE = "ناشناس، فقط به سرور آمار خود راه: کد خطا، روش اتصال، کشور سرور خروجی، نسخهٔ برنامه و اندروید، نوع شبکه و یک شناسهٔ تصادفی نصب. " +
        "هیچ سایت، ترافیک، IP، شماره یا فایلی فرستاده نمی‌شود. خاموش = هیچ‌کدام فرستاده نمی‌شود."
}
