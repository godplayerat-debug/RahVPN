package com.rahvpn.app

import java.math.BigInteger
import kotlin.random.Random

/**
 * 0.12.0 اندروید (پورت BpbWarp.cs ویندوز): یافتن نشانی‌های WireGuard وارپ به روش BPB-Warp-Scanner
 * (https://github.com/bia-pain-bache/BPB-Warp-Scanner، v1.1.1، commit e03a4d6، GPL-3.0، © bia-pain-bache؛ assets/licenses/BPB-Warp-Scanner.*).
 * منطق محض (بدون شبکه) — آزمون BpbWarpTest؛ اجرای واقعی BpbWarpScan. همان تنظیمات ویندوز / BPB:
 *  • ثبت‌نام تازهٔ WARP در هر اسکن (api.cloudflareclient.com/v0a4005/reg، کلید curve25519، reserved = بایت‌های client_id)؛
 *  • نشانی = IP تصادفی از ۱۴ ‎/24 کلادفلرِ BPB × پورت تصادفی از ۵۴ پورت BPB (IPv4)؛
 *  • یک پروسهٔ Xray: یک inbound HTTP برای هر نشانی → outbound WireGuard (mtu 1280، keepAlive 5) از داخل freedom «udp-noise»
 *    (جواب BPB به «WARP در ISP من کاملاً بسته است» = ایران): ۵ نویز rand، بستهٔ ۵۰–۱۰۰ بایت، تأخیر ۱–۵ ms؛
 *  • تأخیر واقعی: HEAD http://www.gstatic.com/generate_204 از داخل هر نشانی (۲ ث)، شروع نشانی‌ها ۱۰۰ ms از هم، تلاش‌ها ۲۰۰ ms؛
 *    تعداد تلاش ۳ / ۵ / ۷ از آزمون کیفیت شبکهٔ BPB؛ رتبه = میانگین تأخیر موفق‌ها.
 */
object BpbWarp {
    val PORTS = intArrayOf(500, 854, 859, 864, 878, 880, 890, 891, 894, 903, 908, 928, 934, 939, 942, 943, 945, 946, 955, 968,
        987, 988, 1002, 1010, 1014, 1018, 1070, 1074, 1180, 1387, 1701, 1843, 2371, 2408, 2506, 3138, 3476, 3581, 3854, 4177,
        4198, 4233, 4500, 5279, 5956, 7103, 7152, 7156, 7281, 7559, 8319, 8742, 8854, 8886)
    val V4_PREFIXES = arrayOf("188.114.96.", "188.114.97.", "188.114.98.", "188.114.99.", "162.159.192.", "162.159.193.", "162.159.195.", "8.34.146.",
        "8.39.214.", "8.39.204.", "8.6.112.", "8.35.211.", "8.39.125.", "8.47.69.")
    const val NOISE_TYPE = "rand"; const val NOISE_PACKET = "50-100"; const val NOISE_DELAY = "1-5"; const val NOISE_COUNT = 5
    const val RETRIES_GOOD = 3; const val RETRIES_MODERATE = 5; const val RETRIES_POOR = 7
    const val RETRY_STAGGER_MS = 200; const val ENDPOINT_STAGGER_MS = 100; const val PROBE_TIMEOUT_MS = 2000
    const val PROBE_HOST = "www.gstatic.com"; const val PROBE_PATH = "/generate_204"
    const val NET_TEST_HOST = "www.google.com"; const val NET_TEST_PATH = "/generate_204"
    const val NET_TEST_COUNT = 100; const val NET_TEST_CONCURRENCY = 5; const val NET_TEST_TIMEOUT_MS = 5000
    const val MODERATE_LATENCY_MS = 100; const val POOR_LATENCY_MS = 200
    const val ACCEPTABLE_LOSS = 5.0; const val HIGH_LOSS = 10.0; const val MODERATE_JITTER_MS = 5.0; const val HIGH_JITTER_MS = 10.0
    const val NET_TEST_CAP_MS = 4000
    const val MTU = 1280; const val KEEP_ALIVE = 5; const val V4_ADDRESS = "172.16.0.2/32"
    const val REG_URL = "https://api.cloudflareclient.com/v0a4005/reg"; const val REG_USER_AGENT = "insomnia/8.6.1"
    const val QUICK = 100; const val NORMAL = 1000
    const val NOISE_TAG = "udp-noise"
    const val BEST_PING_INTERVAL = "30s"; const val ENGINE_ENDPOINTS = 3

    /** نشانی‌ها برای «زمان اسکن»: ۱۰ ث → ۴۰، ۲۰ ث → ۷۰، ۳۰ ث → ۱۰۰ (BPB Quick)، بی‌محدودیت → ۱۰۰۰ (BPB Normal). */
    fun countFor(totalSec: Int) = if (totalSec == 0) NORMAL else if (totalSec <= 10) 40 else if (totalSec <= 20) 70 else QUICK

    /** generateEndpoints() در BPB: «ip:port» یکتا (IPv4). */
    fun generate(count: Int, rnd: Random): List<String> {
        val l = ArrayList<String>(); val seen = HashSet<String>()
        while (l.size < count) { val e = V4_PREFIXES[rnd.nextInt(V4_PREFIXES.size)] + rnd.nextInt(256) + ":" + PORTS[rnd.nextInt(PORTS.size)]; if (seen.add(e)) l.add(e) }
        return l
    }

    /** WireGuard روی NAT64: همان فضای IPv4 BPB که هر IP داخل ‎/96 یک دروازه جاسازی می‌شود (RFC 6052) → «[prefix::a.b.c.d]:port». */
    fun generateNat64(prefix: String, count: Int, rnd: Random): List<String> = generate(count, rnd).map { e ->
        val c = e.lastIndexOf(':'); "[" + embed(prefix, e.substring(0, c)) + "]:" + e.substring(c + 1)
    }
    /** IPv4 داخل پیشوند ‎/96 (چهار بایت آخر). */
    fun embed(prefix: String, v4: String): String {
        val b = v4.split('.').map { it.toInt() }
        return prefix + "%x:%x".format((b[0] shl 8) or b[1], (b[2] shl 8) or b[3])
    }

    class NetStats(var median: Long = 0, var loss: Double = 0.0, var jitter: Double = 0.0, var ok: Int = 0, var total: Int = 0, var retries: Int = RETRIES_GOOD, var verdict: String = "fallback")

    /** کیفیت شبکه مثل BPB (میانهٔ موفق‌ها، درصد گم‌شدن، «jitter» = میانگین فاصلهٔ تأخیرهای مرتب). latencies: ms یا ‎-1. */
    fun network(latencies: List<Long>): NetStats {
        val s = NetStats(total = latencies.size)
        val ok = latencies.filter { it >= 0 }.sorted()
        s.ok = ok.size
        if (ok.isEmpty()) return s
        s.median = ok[ok.size / 2]
        s.loss = (s.total - ok.size).toDouble() / s.total * 100
        if (ok.size > 1) { var tj = 0L; for (i in 0 until ok.size - 1) tj += Math.abs(ok[i + 1] - ok[i]); s.jitter = tj.toDouble() / (ok.size - 1) }
        val j = ok.size > 1
        if (s.median >= POOR_LATENCY_MS || s.loss >= HIGH_LOSS || (j && s.jitter >= HIGH_JITTER_MS)) { s.retries = RETRIES_POOR; s.verdict = "slow/unstable" }
        else if (s.median >= MODERATE_LATENCY_MS || s.loss >= ACCEPTABLE_LOSS || (j && s.jitter >= MODERATE_JITTER_MS)) { s.retries = RETRIES_MODERATE; s.verdict = "moderate" }
        else s.verdict = "good"
        return s
    }

    class Account(val privateKey: String?, val peerPublicKey: String?, val v6: String?, val clientId: String?) {
        val reserved: List<Int> get() = if (clientId.isNullOrEmpty()) listOf(0, 0, 0) else try { java.util.Base64.getDecoder().decode(clientId).map { it.toInt() and 0xff } } catch (_: Exception) { listOf(0, 0, 0) }
        val valid get() = !privateKey.isNullOrEmpty() && !peerPublicKey.isNullOrEmpty() && !v6.isNullOrEmpty()
        fun save() = listOf("private_key=$privateKey", "peer_public_key=$peerPublicKey", "v6=$v6", "client_id=${clientId ?: ""}").joinToString("\n")
        companion object {
            fun load(text: String?): Account? {
                if (text.isNullOrEmpty()) return null
                val d = text.split('\n').map { it.trim() }.filter { it.contains("=") }.associate { it.substringBefore('=') to it.substringAfter('=') }
                return Account(d["private_key"], d["peer_public_key"], d["v6"], d["client_id"]).takeIf { it.valid }
            }
        }
    }

    /** بدنهٔ fetchWarpConfig() در BPB (key = کلید عمومی ما؛ tos = اکنون، UTC). */
    fun regBody(publicKey: String, utcMs: Long): String {
        val f = java.text.SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss.SSS'Z'", java.util.Locale.US).apply { timeZone = java.util.TimeZone.getTimeZone("UTC") }
        return "{\"install_id\":\"\",\"fcm_token\":\"\",\"tos\":\"${f.format(java.util.Date(utcMs))}\",\"type\":\"Android\",\"model\":\"PC\",\"locale\":\"en_US\",\"warp_enabled\":true,\"key\":\"$publicKey\"}"
    }

    /** extractWarpParams() در BPB: config.client_id، config.peers[0].public_key، config.interface.addresses.v6. */
    fun parseReg(json: String?, privateKey: String): Account? {
        if (json.isNullOrEmpty()) return null
        val o = MiniJson.parse(json) as? Map<*, *> ?: return null
        val cfg = o["config"] as? Map<*, *> ?: return null
        val peer = ((cfg["peers"] as? List<*>)?.firstOrNull() as? Map<*, *>)?.get("public_key") as? String
        val v6 = (((cfg["interface"] as? Map<*, *>)?.get("addresses")) as? Map<*, *>)?.get("v6") as? String
        return Account(privateKey, peer, v6, cfg["client_id"] as? String ?: "").takeIf { it.valid }
    }

    private fun j(s: String?) = FreeConfig.j(s)
    private fun noises() = "[" + List(NOISE_COUNT) { "{\"type\":${j(NOISE_TYPE)},\"packet\":${j(NOISE_PACKET)},\"delay\":${j(NOISE_DELAY)}}" }.joinToString(",") + "]"

    private fun wgOutbound(tag: String, endpoint: String, a: Account, noise: Boolean, forEngine: Boolean) =
        "{\"protocol\":\"wireguard\",\"tag\":${j(tag)},\"settings\":{\"address\":[${j(V4_ADDRESS)},${j(a.v6 + "/128")}],\"mtu\":$MTU" +
            ",\"noKernelTun\":true,\"peers\":[{\"endpoint\":${j(endpoint)},\"keepAlive\":$KEEP_ALIVE,\"publicKey\":${j(a.peerPublicKey)}}]" +
            ",\"reserved\":[${a.reserved.joinToString(",")}],\"secretKey\":${j(a.privateKey)}" + (if (forEngine) ",\"domainStrategy\":\"ForceIPv4v6\"" else "") + "}" +
            (if (noise) ",\"streamSettings\":{\"sockopt\":{\"dialerProxy\":\"$NOISE_TAG\"}}" else "") + "}"

    /** buildConfig() در BPB: inbound i = HTTP روی 127.0.0.1:(basePort+i) → proxy-(i+1) = WireGuard به نشانی i از داخل udp-noise. */
    fun scanConfig(endpoints: List<String>, a: Account, noise: Boolean, basePort: Int): String {
        val sb = StringBuilder("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"},\"dns\":{\"servers\":[\"8.8.8.8\"],\"tag\":\"dns\",\"queryStrategy\":\"UseIPv4\"},\"inbounds\":[")
        sb.append(endpoints.indices.joinToString(",") { i -> "{\"protocol\":\"http\",\"listen\":\"127.0.0.1\",\"port\":${basePort + i},\"tag\":\"http-in-${i + 1}\"}" })
        sb.append("],\"outbounds\":[{\"protocol\":\"freedom\",\"settings\":{},\"tag\":\"direct\"}")
        if (noise) sb.append(",{\"protocol\":\"freedom\",\"settings\":{\"noises\":").append(noises()).append("},\"tag\":\"$NOISE_TAG\"}")
        for (i in endpoints.indices) sb.append(",").append(wgOutbound("proxy-${i + 1}", endpoints[i], a, noise, false))
        sb.append("],\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[{\"type\":\"field\",\"inboundTag\":[\"dns\"],\"outboundTag\":\"direct\"}")
        for (i in endpoints.indices) sb.append(",{\"type\":\"field\",\"inboundTag\":[\"http-in-${i + 1}\"],\"outboundTag\":\"proxy-${i + 1}\"}")
        sb.append("]}}")
        return sb.toString()
    }

    /** موتور اتصال (پیکربندی «Warp Pro» پنل BPB): SOCKS → balancer leastPing روی بهترین نشانی‌ها، هر کدام از داخل همان نویز؛ DNS 1.1.1.1. */
    fun engineConfig(endpoints: List<String>, a: Account, socksPort: Int, noise: Boolean = true): String {
        val eps = endpoints.take(ENGINE_ENDPOINTS)
        val sb = StringBuilder("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"},\"dns\":{\"servers\":[\"1.1.1.1\"],\"queryStrategy\":\"UseIP\"},")
        sb.append("\"inbounds\":[{\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":$socksPort,\"settings\":{\"udp\":true},\"tag\":\"socks-in\"}],")
        sb.append("\"outbounds\":[").append(eps.withIndex().joinToString(",") { (i, e) -> wgOutbound("proxy-${i + 1}", e, a, noise, true) })
        if (noise) sb.append(",{\"protocol\":\"freedom\",\"settings\":{\"noises\":").append(noises()).append("},\"tag\":\"$NOISE_TAG\"}")
        sb.append("],\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[{\"type\":\"field\",\"inboundTag\":[\"socks-in\"],\"balancerTag\":\"best\"}],")
        sb.append("\"balancers\":[{\"tag\":\"best\",\"selector\":[\"proxy-\"],\"strategy\":{\"type\":\"leastPing\"},\"fallbackTag\":\"proxy-1\"}]},")
        sb.append("\"observatory\":{\"subjectSelector\":[\"proxy-\"],\"probeUrl\":\"https://www.gstatic.com/generate_204\",\"probeInterval\":\"$BEST_PING_INTERVAL\",\"enableConcurrency\":true}}")
        return sb.toString()
    }

    class Result(val endpoint: String, val latency: Long, val loss: Double)
    fun score(endpoint: String, tries: List<Long>): Result? {
        val ok = tries.filter { it >= 0 }
        if (ok.isEmpty()) return null
        return Result(endpoint, ok.sum() / ok.size, (tries.size - ok.size).toDouble() / tries.size * 100)
    }
    /** BPB: فقط بر اساس تأخیر (گم‌شدن نشان داده می‌شود، رتبه نمی‌گیرد). */
    fun rank(rs: List<Result?>): List<Result> = rs.filterNotNull().sortedBy { it.latency }
    fun startMs(endpointIndex: Int, retry: Int) = endpointIndex * ENDPOINT_STAGGER_MS + retry * RETRY_STAGGER_MS

    // ── 0.12.0-scan-window ──
    const val PENDING = Long.MIN_VALUE
    const val EARLY_ENDPOINTS = ENGINE_ENDPOINTS
    const val MIN_FIT_COUNT = 8; const val MIN_FIT_RETRIES = 2; const val XRAY_START_MS = 500
    fun netCapFor(windowMs: Int?) = if (windowMs == null) NET_TEST_CAP_MS else maxOf(1000, minOf(NET_TEST_CAP_MS, windowMs / 4))
    fun regTimeoutFor(windowMs: Int?) = if (windowMs == null) 5000 else maxOf(1500, minOf(5000, windowMs * 35 / 100))
    /** نشانی‌ها و تلاش‌هایی که با برنامهٔ خود BPB در probeMs تمام می‌شوند؛ اول تعداد کم می‌شود، بعد تلاش‌ها (نه کمتر از ۲)؛ حداقل ۸ نشانی. */
    fun fit(count: Int, retries: Int, probeMs: Int?): Pair<Int, Int> {
        if (probeMs == null) return count to retries
        fun max(r: Int) = (probeMs - PROBE_TIMEOUT_MS - (r - 1) * RETRY_STAGGER_MS) / ENDPOINT_STAGGER_MS + 1
        var rr = retries; var c = max(rr)
        while (c < MIN_FIT_COUNT && rr > MIN_FIT_RETRIES) { rr--; c = max(rr) }
        c = minOf(count, c)
        return maxOf(minOf(MIN_FIT_COUNT, count), c) to rr
    }
    fun earlyReady(answered: Int, pastDeadline: Boolean) = answered >= EARLY_ENDPOINTS || pastDeadline && answered > 0
    fun partial(eps: List<String>, tries: List<LongArray>): List<Result> = rank(eps.indices.map { i -> score(eps[i], tries[i].filter { it != PENDING }) })
    fun is204(statusLine: String?) = statusLine != null && Regex("^HTTP/1\\.[01] 204\\b").containsMatchIn(statusLine)
    fun proxyHead(host: String, path: String) = "HEAD http://$host$path HTTP/1.1\r\nHost: $host\r\nUser-Agent: Go-http-client/1.1\r\nConnection: close\r\n\r\n".toByteArray(Charsets.US_ASCII)
}

/** 0.12.0 اندروید (BpbPlan ویندوز): کدام روش‌ها با نشانی‌های BPB-Warp-Scanner وصل می‌شوند (منطق محض). */
object BpbPlan {
    const val SCAN_KEY = "bpb-wg4"
    /** WireGuard ساده به کلادفلر روی خط خود کاربر: «wg» (خودکار و WireGuard دستی) و «hybrid-wg» حالت ترکیبی. */
    fun eligible(name: String, args: String) = (name == "wg" || name == "hybrid-wg") && args.trim() == "--wg"
    /** مدت انتظار موتور WireGuard برای اسکن BPB. */
    fun waitMs(totalSec: Int) = BpbWarp.countFor(totalSec) * BpbWarp.ENDPOINT_STAGGER_MS + 15000
    private val NAT64_NAME = Regex("^(?:hybrid-)?wg-nat64-([a-z0-9]+)$")
    /** دروازهٔ (کد کشور) روش WireGuard روی NAT64 که با نشانی‌های BPB وصل می‌شود؛ null برای بقیه. */
    fun nat64Cc(name: String, args: String): String? {
        val m = NAT64_NAME.find(name) ?: return null
        val a = args.trim()
        return if (a.startsWith("--wg --peer [") && !a.contains("--psiphon") && !a.contains("--masque")) m.groupValues[1] else null
    }
    fun nat64Count(totalSec: Int, gateways: Int) = maxOf(5, BpbWarp.countFor(totalSec) / maxOf(1, gateways))
    fun nat64WaitMs(totalSec: Int, gateways: Int) = nat64Count(totalSec, gateways) * maxOf(1, gateways) * BpbWarp.ENDPOINT_STAGGER_MS + 15000
    /** ترتیب نوبتی روی دروازه‌ها (هر دروازه در شروع‌های زود سهم دارد)، با برچسب دروازه. */
    fun interleave(groups: List<Pair<String, List<String>>>): List<Pair<String, String>> {
        val l = ArrayList<Pair<String, String>>()
        val max = groups.maxOfOrNull { it.second.size } ?: 0
        for (i in 0 until max) for (g in groups) if (i < g.second.size) l.add(g.first to g.second[i])
        return l
    }
}

/** X25519 (RFC 7748) برای کلید ثبت‌نام WARP — تنها یک ضرب در هر اسکن، پس BigInteger کافی است. */
object X25519 {
    private val P = BigInteger.ONE.shiftLeft(255).subtract(BigInteger.valueOf(19))
    private val A24 = BigInteger.valueOf(121665)
    /** کلید خصوصی تصادفی clamp شده (۳۲ بایت). */
    fun newPrivate(rnd: java.security.SecureRandom = java.security.SecureRandom()): ByteArray = ByteArray(32).also { rnd.nextBytes(it); clamp(it) }
    fun clamp(k: ByteArray) { k[0] = (k[0].toInt() and 248).toByte(); k[31] = ((k[31].toInt() and 127) or 64).toByte() }
    fun publicKey(priv: ByteArray): ByteArray { val u = ByteArray(32); u[0] = 9; return mul(priv, u) }
    private fun le(b: ByteArray) = BigInteger(1, b.reversedArray())
    private fun out(x: BigInteger): ByteArray { val r = ByteArray(32); val be = x.toByteArray(); for (i in 0 until 32) r[i] = if (i < be.size) be[be.size - 1 - i] else 0; return r }
    fun mul(scalar: ByteArray, uBytes: ByteArray): ByteArray {
        val k = scalar.copyOf(); clamp(k)
        val kn = le(k)
        val ub = uBytes.copyOf(); ub[31] = (ub[31].toInt() and 127).toByte()
        val x1 = le(ub).mod(P)
        var x2 = BigInteger.ONE; var z2 = BigInteger.ZERO; var x3 = x1; var z3 = BigInteger.ONE; var swap = 0
        for (t in 254 downTo 0) {
            val kt = if (kn.testBit(t)) 1 else 0
            swap = swap xor kt
            if (swap == 1) { val a = x2; x2 = x3; x3 = a; val b = z2; z2 = z3; z3 = b }
            swap = kt
            val a = x2.add(z2).mod(P); val aa = a.multiply(a).mod(P)
            val b = x2.subtract(z2).mod(P); val bb = b.multiply(b).mod(P)
            val e = aa.subtract(bb).mod(P)
            val c = x3.add(z3).mod(P); val d = x3.subtract(z3).mod(P)
            val da = d.multiply(a).mod(P); val cb = c.multiply(b).mod(P)
            x3 = da.add(cb).mod(P).let { it.multiply(it).mod(P) }
            z3 = x1.multiply(da.subtract(cb).mod(P).let { it.multiply(it).mod(P) }).mod(P)
            x2 = aa.multiply(bb).mod(P)
            z2 = e.multiply(aa.add(A24.multiply(e)).mod(P)).mod(P)
        }
        if (swap == 1) { x2 = x3; z2 = z3 }
        return out(x2.multiply(z2.modPow(P.subtract(BigInteger.valueOf(2)), P)).mod(P))
    }
}
