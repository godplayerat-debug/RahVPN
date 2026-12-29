package com.rahvpn.app

import android.content.Context
import android.net.VpnService

/**
 * «سایت‌ها و IPهای ایرانی مستقیم» (irDirect ویندوز، پیش‌فرض روشن): IPهای ایران (geoip-ir، همان engines/geoip-ir.srs ویندوز که CI به
 * assets/ir-cidr.txt تبدیل می‌کند) و شبکه‌های محلی (ip_is_private در sing-box ویندوز) وارد تونل نمی‌شوند.
 * روی اندروید ۱۳+ با excludeRoute، پیش از آن با مسیرهای مکمل (همهٔ IPv4 منهای این بازه‌ها).
 * دامنه‌های ایرانی (.ir و فهرست Split.IRAN_DOMAINS) روی پراکسی جلویی همیشه با irDirect اعمال می‌شوند،
 * حتی بدون جداسازی دستی سایت‌ها (Split.isDirect)؛ DNS آن‌ها محلی حل می‌شود تا CDN ایرانی برگردد.
 */
object IranRoutes {
    val PRIVATE = listOf("10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "169.254.0.0/16", "127.0.0.0/8")

    fun load(ctx: Context): List<String> = try {
        ctx.assets.open("ir-cidr.txt").bufferedReader().readLines().map { it.trim() }.filter { it.isNotEmpty() && !it.startsWith("#") && !it.contains(':') }
    } catch (_: Exception) { emptyList() }

    /**
     * بازه‌هایی که به excludeRoute (اندروید ۱۳+) داده می‌شوند. VpnService.Builder برای آدرس loopback (127.0.0.0/8) خطای
     * «Bad address» می‌دهد و کل تونل ساخته نمی‌شود؛ loopback هیچ‌وقت از VPN رد نمی‌شود، پس کنار گذاشته می‌شود.
     */
    fun excludable(excl: List<String>): List<Pair<Long, Int>> =
        excl.map { Cidr.parse(it) }.filter { (a, l) -> !(l >= 8 && (a shr 24) == 127L) }

    fun apply(ctx: Context, b: VpnService.Builder, irDirect: Boolean) {
        val ir = if (irDirect) load(ctx) else emptyList()
        if (irDirect && ir.isEmpty()) State.log("⚠ فهرست IPهای ایران پیدا نشد؛ فقط شبکهٔ محلی مستقیم است")
        val excl = PRIVATE + ir
        if (android.os.Build.VERSION.SDK_INT >= 33) {
            b.addRoute("0.0.0.0", 0)
            for ((a, l) in excludable(excl)) b.excludeRoute(android.net.IpPrefix(java.net.InetAddress.getByName(Cidr.str(a)), l))
        } else {
            for ((a, l) in Cidr.complement(excl.map { Cidr.parse(it) })) b.addRoute(Cidr.str(a), l)
        }
        State.log(if (irDirect) "سایت‌ها و IPهای ایرانی مستقیم می‌روند (${ir.size} بازهٔ IP ایران + شبکهٔ محلی)" else "همهٔ IPها از تونل می‌روند (جز شبکهٔ محلی)")
    }
}

/**
 * 0.11.1: آدرس‌ها و مسیرهای IPv6 تونل. قبلاً fdfe:dcba:9876::1/126 و ::/0 به TUN داده می‌شد؛ اندروید شبکه را IPv6دار می‌دید،
 * DNS رکورد AAAA برمی‌گرداند و برنامه‌های گوگل (پلی، جی‌میل، یوتیوب) اول IPv6 را امتحان می‌کردند. ترافیک IPv6 از hev به SOCKS
 * موتورهایی می‌رفت که به IPv6 نمی‌رسند، پس اتصال گیر می‌کرد یا قطع می‌شد («گوگل پلی خطا می‌دهد و قطع می‌شود»).
 * حالا تونل فقط IPv4 است. اندروید ترافیک خانواده‌ای را که در VPN آدرس ندارد مسدود می‌کند (allowFamily صدا زده نمی‌شود)،
 * پس IP ایرانی نشت نمی‌کند و برنامه‌ها فوراً (ENETUNREACH) به IPv4 برمی‌گردند.
 */
object TunPlan {
    val ADDRESSES: List<Pair<String, Int>> = listOf("172.19.0.1" to 30)
    val ROUTES6: List<Pair<String, Int>> = emptyList()
    fun hasIpv6(): Boolean = ADDRESSES.any { ':' in it.first } || ROUTES6.isNotEmpty()
}

/** ریاضی بازه‌های IPv4 (بدون وابستگی به اندروید، برای آزمون واحد). */
object Cidr {
    fun parse(s: String): Pair<Long, Int> {
        val (ip, len) = s.split('/').let { it[0] to (it.getOrNull(1)?.toInt() ?: 32) }
        val a = ip.split('.').fold(0L) { acc, p -> (acc shl 8) or p.toLong() }
        return (a and mask(len)) to len
    }
    fun str(a: Long) = "${(a shr 24) and 255}.${(a shr 16) and 255}.${(a shr 8) and 255}.${a and 255}"
    private fun mask(len: Int) = if (len == 0) 0L else (0xFFFFFFFFL shl (32 - len)) and 0xFFFFFFFFL
    private fun size(len: Int) = 1L shl (32 - len)

    /** همهٔ IPv4 (0.0.0.0/0) منهای بازه‌های داده‌شده، به کمترین تعداد بازه. */
    fun complement(excl: List<Pair<Long, Int>>): List<Pair<Long, Int>> {
        // بازه‌ها به [شروع، پایان) مرتب و ادغام
        val iv = excl.map { it.first to it.first + size(it.second) }.sortedBy { it.first }
        val merged = ArrayList<LongArray>()
        for ((s, e) in iv) { val last = merged.lastOrNull(); if (last != null && s <= last[1]) last[1] = maxOf(last[1], e) else merged.add(longArrayOf(s, e)) }
        val out = ArrayList<Pair<Long, Int>>()
        var cur = 0L
        for (m in merged + listOf(longArrayOf(1L shl 32, 1L shl 32))) { cover(cur, m[0], out); cur = maxOf(cur, m[1]) }
        return out
    }

    /** بازهٔ [s، e) با بزرگ‌ترین بلوک‌های هم‌تراز. */
    private fun cover(s0: Long, e: Long, out: MutableList<Pair<Long, Int>>) {
        var s = s0
        while (s < e) {
            var len = 0
            while (len < 32 && ((s and (size(len) - 1)) != 0L || s + size(len) > e)) len++
            out.add(s to len); s += size(len)
        }
    }
}
