package com.rahvpn.app

import android.content.Context
import android.net.VpnService

/**
 * «سایت‌ها و IPهای ایرانی مستقیم» (irDirect ویندوز، پیش‌فرض روشن): IPهای ایران (geoip-ir، همان engines/geoip-ir.srs ویندوز که CI به
 * assets/ir-cidr.txt تبدیل می‌کند) و شبکه‌های محلی (ip_is_private در sing-box ویندوز) وارد تونل نمی‌شوند.
 * روی اندروید ۱۳+ با excludeRoute، پیش از آن با مسیرهای مکمل (همهٔ IPv4 منهای این بازه‌ها).
 * جداسازی دامنه‌های ایرانی (.ir) روی پراکسی جلویی وقتی جداسازی سایت‌ها فعال است اعمال می‌شود (Split.matches).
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
        // 0.11.10 VALIDATED fix: route budget (RoutePlan) — the full list made LinkProperties too big for binder
        val api33 = android.os.Build.VERSION.SDK_INT >= 33
        val p = RoutePlan.plan(PRIVATE.map { Cidr.parse(it) }, ir.map { Cidr.parse(it) }, api33)
        if (api33) {
            b.addRoute("0.0.0.0", 0)
            for ((a, l) in p.excluded) b.excludeRoute(android.net.IpPrefix(java.net.InetAddress.getByName(Cidr.str(a)), l))
        } else {
            for ((a, l) in p.routes) b.addRoute(Cidr.str(a), l)
        }
        android.util.Log.i("RahVPN", "RAH_ROUTES api33=$api33 entries=${p.entries} max=${RoutePlan.MAX_ROUTES} irKept=${p.irKept}/${p.irTotal} irCover=${"%.3f".format(p.irCover)}")
        State.log(if (irDirect) "سایت‌ها و IPهای ایرانی مستقیم می‌روند (${p.irKept} از ${p.irTotal} بازهٔ IP ایران، ${(p.irCover * 100).toInt()}٪ نشانی‌ها + شبکهٔ محلی)" else "همهٔ IPها از تونل می‌روند (جز شبکهٔ محلی)")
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

    /** بازه‌ها ادغام‌شده، به کمترین تعداد بلوک هم‌تراز (بدون هم‌پوشانی). */
    fun minimal(excl: List<Pair<Long, Int>>): List<Pair<Long, Int>> {
        val iv = excl.map { it.first to it.first + size(it.second) }.sortedBy { it.first }
        val merged = ArrayList<LongArray>()
        for ((s, e) in iv) { val last = merged.lastOrNull(); if (last != null && s <= last[1]) last[1] = maxOf(last[1], e) else merged.add(longArrayOf(s, e)) }
        val out = ArrayList<Pair<Long, Int>>()
        for (m in merged) cover(m[0], m[1], out)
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

/**
 * 0.11.10 VALIDATED fix (owner: «connected, no internet» / «!» while RahVPN carries data).
 * Root cause: every Iranian range (~1.7–2.3k) went into the VPN LinkProperties — as excludeRoute «throw» routes on Android 13+,
 * as the complement (~8k routes) before. ConnectivityService could not hand that LinkProperties to NetworkMonitor
 * (TransactionTooLargeException in notifyNetworkConnected: 321 KB on API 36, 1.3 MB on API 30), so NetworkMonitor never started on
 * the VPN network, the VPN never became VALIDATED and Android, Google apps and the Wi-Fi icon showed «no internet».
 * Fix: at most MAX_ROUTES route entries. Private ranges are always excluded; Iranian blocks are kept largest first while the budget
 * allows; the rest of Iran goes through the tunnel (works, only not direct). Nothing outside the given ranges is ever excluded.
 */
object RoutePlan {
    /** ≈140–160 bytes per route in the parcel → ~48 KB, far under the binder limit. */
    const val MAX_ROUTES = 300

    class Plan(val routes: List<Pair<Long, Int>>, val excluded: List<Pair<Long, Int>>, val entries: Int,
               val irKept: Int, val irTotal: Int, val irCover: Double)

    private fun sz(l: Int) = 1L shl (32 - l)

    /** api33 = excludeRoute (entries = 1 default route + exclusions); else complement routes (entries = routes). */
    fun plan(priv: List<Pair<Long, Int>>, ir: List<Pair<Long, Int>>, api33: Boolean, max: Int = MAX_ROUTES): Plan {
        val irMin = Cidr.minimal(ir)
        val ranked = irMin.sortedWith(compareBy<Pair<Long, Int>> { it.second }.thenBy { it.first })
        fun build(k: Int): Plan {
            val ex = Cidr.minimal(priv + ranked.take(k))
            return if (api33) {
                val e = IranRoutes.excludable(ex.map { "${Cidr.str(it.first)}/${it.second}" })
                Plan(listOf(0L to 0), e, 1 + e.size, k, irMin.size, 0.0)
            } else { val r = Cidr.complement(ex); Plan(r, ex, r.size, k, irMin.size, 0.0) }
        }
        var lo = 0; var hi = ranked.size
        while (lo < hi) { val mid = (lo + hi + 1) / 2; if (build(mid).entries <= max) lo = mid else hi = mid - 1 }
        var k = lo; var p = build(k)
        while (k > 0 && p.entries > max) { k--; p = build(k) }
        val all = irMin.sumOf { sz(it.second) }
        val cov = if (all == 0L) 1.0 else ranked.take(k).sumOf { sz(it.second) }.toDouble() / all
        return Plan(p.routes, p.excluded, p.entries, k, irMin.size, cov)
    }
}
