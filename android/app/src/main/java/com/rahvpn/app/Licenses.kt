package com.rahvpn.app

/**
 * 0.12.0: مجوز هر نرم‌افزار / موتور همراه APK (پرونده‌ها در assets/licenses؛ «درباره و مجوزها» در تنظیمات). LicensesTest بررسی می‌کند که
 * هر پرونده وجود دارد و هر موتور jniLibs (libaether، libpsiphon، libxray، libwarpscout، libhev-socks5-tunnel، librahoutline، libciadpi) مجوزش را دارد.
 */
object Licenses {
    const val SHOW_MAX = 200_000
    val FILES = listOf(
        "SOURCES.md" to "منبع و نسخهٔ دقیق هر جزء",
        "RahVPN.LICENSE-GPL-3.0.txt" to "راه VPN — GPL-3.0",
        "aether.LICENSE-AGPL-3.0.txt" to "Aether v2.4.0 (libaether.so) — AGPL-3.0",
        "aether.THIRD-PARTY-NOTICES.txt" to "Aether — اعلان‌های شخص ثالث",
        "psiphon-tunnel-core.LICENSE-GPL-3.0.txt" to "psiphon-tunnel-core (libpsiphon.so) — GPL-3.0",
        "psiphon-tunnel-core.THIRD-PARTY-NOTICES.txt" to "psiphon-tunnel-core — اعلان‌های شخص ثالث",
        "xray.LICENSE-MPL-2.0.txt" to "Xray-core v25.5.16 (libxray.so) — MPL-2.0",
        "warpscout.LICENSE-MIT.txt" to "warpscout v0.19.0 (libwarpscout.so) — MIT",
        "warpscout.NOTICE.md" to "warpscout — یادداشت استفاده",
        "hev-socks5-tunnel.LICENSE-MIT.txt" to "hev-socks5-tunnel 2.20.0 (libhev-socks5-tunnel.so) — MIT",
        "rah-outline.Outline-SDK.LICENSE-Apache-2.0.txt" to "Outline SDK در rah-outline (librahoutline.so) — Apache-2.0",
        "ciadpi.ByeDPI.LICENSE-MIT.txt" to "ByeDPI (libciadpi.so) — MIT",
        "BPB-Warp-Scanner.LICENSE-GPL-3.0.txt" to "BPB-Warp-Scanner (روش اسکن WireGuard) — GPL-3.0",
        "BPB-Warp-Scanner.NOTICE.md" to "BPB-Warp-Scanner — یادداشت پورت",
        "SenPaiScanner.LICENSE-MIT.txt" to "SenPaiScanner (اسکن IP تمیز گوگل/کلادفلر) — MIT",
        "SenPaiScanner.NOTICE.md" to "SenPaiScanner — یادداشت پورت",
        "Free-v2ray-Configs.LICENSE-MIT.txt" to "Free-v2ray-Configs (فهرست «کانفیگ رایگان») — MIT",
        "Free-v2ray-Configs.NOTICE.md" to "Free-v2ray-Configs — یادداشت استفاده",
        "opera-proxy.LICENSE-MIT.txt" to "opera-proxy v1.33.0 (libopera.so، راه خروج «Opera») — MIT",
        "opera-proxy.NOTICE.md" to "opera-proxy — یادداشت استفاده",
        "Vazirmatn-font.LICENSE-OFL-1.1.txt" to "قلم وزیرمتن (نسخهٔ ویندوز) — OFL-1.1")
    /** موتور jniLibs → پرونده‌های مجوزش. */
    val ENGINES = mapOf(
        "libaether.so" to listOf("aether.LICENSE-AGPL-3.0.txt"), "libpsiphon.so" to listOf("psiphon-tunnel-core.LICENSE-GPL-3.0.txt"),
        "libxray.so" to listOf("xray.LICENSE-MPL-2.0.txt"), "libwarpscout.so" to listOf("warpscout.LICENSE-MIT.txt"),
        "libhev-socks5-tunnel.so" to listOf("hev-socks5-tunnel.LICENSE-MIT.txt"),
        "librahoutline.so" to listOf("RahVPN.LICENSE-GPL-3.0.txt", "rah-outline.Outline-SDK.LICENSE-Apache-2.0.txt", "SenPaiScanner.LICENSE-MIT.txt"),
        "libciadpi.so" to listOf("ciadpi.ByeDPI.LICENSE-MIT.txt"),
        "libopera.so" to listOf("opera-proxy.LICENSE-MIT.txt", "opera-proxy.NOTICE.md"))   // 0.12.1-opera
}
