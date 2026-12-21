package com.rahvpn.app

import java.math.BigInteger
import java.util.Random

/**
 * Android port of the Windows 0.12.0-test BPB-Warp-Scanner scan (src/app/Rah/BpbWarp.cs on feature/bpb-scan, 76c5c52 + a97d4e6):
 * WARP WireGuard endpoint discovery from BPB-Warp-Scanner (https://github.com/bia-pain-bache/BPB-Warp-Scanner, v1.1.1, commit
 * e03a4d6, GPL-3.0, © bia-pain-bache; licence in licenses/BPB-Warp-Scanner-LICENSE.txt, shipped in the APK as
 * assets/licenses/). Pure logic (no Android, no network) — tested in BpbTest; the runtime is [BpbScan]. Faithful to BPB's
 * main.go / network.go / core.go / warp.go, with its Iran setting («Warp is totally blocked on my ISP» → noise on, default noise):
 *   • a NEW WARP registration per scan (api.cloudflareclient.com/v0a4005/reg, curve25519 key, reserved = client_id bytes);
 *   • endpoints = random IP from BPB's 14 Cloudflare /24s × random port from BPB's 54 ports (IPv4);
 *   • ONE Xray-core process: an HTTP inbound per endpoint → a WireGuard outbound (mtu 1280, keepAlive 5) dialed through a freedom
 *     «udp-noise» outbound: 5 × noise rand, packet 50-100 bytes, delay 1-5 ms (BPB Panel default v2ray noise);
 *   • REAL delay: HEAD http://www.gstatic.com/generate_204 through each endpoint's inbound (2 s, only 204), endpoints 100 ms apart,
 *     tries 200 ms apart; 3 / 5 / 7 tries from BPB's network test (100 × HEAD http://www.google.com/generate_204, 5 at once);
 *   • rank by average latency of the successful tries (loss shown, not ranked).
 * Deviation (same as Windows): the network test is capped at [NET_TEST_CAP_MS]; unfinished requests count as lost.
 */
object BpbWarp {
    // ── BPB main.go generateEndpoints() ──
    val PORTS = intArrayOf(
        500, 854, 859, 864, 878, 880, 890, 891, 894, 903,
        908, 928, 934, 939, 942, 943, 945, 946, 955, 968,
        987, 988, 1002, 1010, 1014, 1018, 1070, 1074, 1180, 1387,
        1701, 1843, 2371, 2408, 2506, 3138, 3476, 3581, 3854, 4177,
        4198, 4233, 4500, 5279, 5956, 7103, 7152, 7156, 7281, 7559, 8319, 8742, 8854, 8886)
    val V4_PREFIXES = arrayOf(
        "188.114.96.", "188.114.97.", "188.114.98.", "188.114.99.",
        "162.159.192.", "162.159.193.", "162.159.195.", "8.34.146.",
        "8.39.214.", "8.39.204.", "8.6.112.", "8.35.211.", "8.39.125.",
        "8.47.69.")

    // ── BPB scanConfig + «Warp is totally blocked on my ISP» (UseNoise = true, default noise) ──
    const val NOISE_TYPE = "rand"; const val NOISE_PACKET = "50-100"; const val NOISE_DELAY = "1-5"
    const val NOISE_COUNT = 5
    const val RETRIES_GOOD = 3; const val RETRIES_MODERATE = 5; const val RETRIES_POOR = 7
    const val RETRY_STAGGER_MS = 200; const val ENDPOINT_STAGGER_MS = 100
    const val PROBE_TIMEOUT_MS = 2000
    const val PROBE_HOST = "www.gstatic.com"; const val PROBE_PATH = "/generate_204"
    // ── BPB network.go checkNetworkStats() ──
    const val NET_TEST_HOST = "www.google.com"; const val NET_TEST_PATH = "/generate_204"
    const val NET_TEST_COUNT = 100; const val NET_TEST_CONCURRENCY = 5; const val NET_TEST_TIMEOUT_MS = 5000
    const val MODERATE_LATENCY_MS = 100L; const val POOR_LATENCY_MS = 200L
    const val ACCEPTABLE_LOSS = 5.0; const val HIGH_LOSS = 10.0; const val MODERATE_JITTER_MS = 5.0; const val HIGH_JITTER_MS = 10.0
    /** Our cap on BPB's network test (Windows: same). */
    const val NET_TEST_CAP_MS = 4000
    // ── BPB core.go buildWgOutbound() ──
    const val MTU = 1280; const val KEEP_ALIVE = 5
    const val V4_ADDRESS = "172.16.0.2/32"
    // ── BPB warp.go ──
    const val REG_URL = "https://api.cloudflareclient.com/v0a4005/reg"; const val REG_USER_AGENT = "insomnia/8.6.1"
    /** BPB scan modes: Quick 100, Normal 1000. */
    const val QUICK = 100; const val NORMAL = 1000
    const val NOISE_TAG = "udp-noise"
    /** Best-ping probe of the engine balancer (BPB Panel «Warp Best Ping», default 30 s). */
    const val BEST_PING_INTERVAL = "30s"
    /** How many scanned endpoints the connection engine gets (BPB Panel: several endpoints + «Best Ping» balancer). */
    const val ENGINE_ENDPOINTS = 3

    /** Endpoints per scan for «زمان اسکن»: BPB Quick 100 at 30 s, 70 at 20 s, 40 at 10 s, BPB Normal 1000 at «unlimited» (Windows CountFor). */
    fun countFor(totalSec: Int): Int = if (totalSec == 0) NORMAL else if (totalSec <= 10) 40 else if (totalSec <= 20) 70 else QUICK

    /** BPB generateEndpoints() (IPv4): unique «ip:port». */
    fun generate(count: Int, rnd: Random): List<String> {
        val l = ArrayList<String>(); val seen = HashSet<String>()
        while (l.size < count) {
            val e = V4_PREFIXES[rnd.nextInt(V4_PREFIXES.size)] + rnd.nextInt(256) + ":" + PORTS[rnd.nextInt(PORTS.size)]
            if (seen.add(e)) l.add(e)
        }
        return l
    }

    /** RFC 6052: IPv4 a.b.c.d inside a NAT64 /96 prefix → canonical «prefix:hhhh:hhhh» (lower case, :: compression). */
    fun embed(prefix: String, v4: String): String {
        val b = parseV6(prefix) ?: throw IllegalArgumentException(prefix)
        val a = v4.split('.').map { it.toInt() }
        require(a.size == 4 && a.all { it in 0..255 })
        for (i in 0 until 4) b[12 + i] = a[i]
        return formatV6(b)
    }

    /** WireGuard over NAT64 on BPB (Windows a97d4e6 GenerateNat64): BPB's IPv4 endpoints embedded in the gateway's /96 → «[v6]:port». */
    fun generateNat64(prefix: String, count: Int, rnd: Random): List<String> = generate(count, rnd).map { e ->
        val c = e.lastIndexOf(':'); "[" + embed(prefix, e.substring(0, c)) + "]:" + e.substring(c + 1)
    }

    internal fun parseV6(s: String): IntArray? {
        val t = s.trim().trim('[', ']')
        if (!t.contains(':')) return null
        val dbl = t.indexOf("::")
        fun groups(p: String): List<Int>? = if (p.isEmpty()) emptyList() else p.split(':').map { g -> if (g.isEmpty() || g.length > 4) return null; g.toIntOrNull(16) ?: return null }
        val g: List<Int> = if (dbl >= 0) {
            val head = groups(t.substring(0, dbl)) ?: return null; val tail = groups(t.substring(dbl + 2)) ?: return null
            if (head.size + tail.size > 7) return null
            head + List(8 - head.size - tail.size) { 0 } + tail
        } else groups(t) ?: return null
        if (g.size != 8) return null
        val b = IntArray(16); for (i in 0 until 8) { b[2 * i] = g[i] shr 8; b[2 * i + 1] = g[i] and 0xff }
        return b
    }

    internal fun formatV6(b: IntArray): String {
        val g = IntArray(8) { (b[2 * it] shl 8) or b[2 * it + 1] }
        var bs = -1; var bl = 0; var i = 0
        while (i < 8) { if (g[i] == 0) { var j = i; while (j < 8 && g[j] == 0) j++; if (j - i > bl && j - i >= 2) { bs = i; bl = j - i }; i = j } else i++ }
        if (bs < 0) return g.joinToString(":") { Integer.toHexString(it) }
        val h = (0 until bs).joinToString(":") { Integer.toHexString(g[it]) }
        val t = (bs + bl until 8).joinToString(":") { Integer.toHexString(g[it]) }
        return "$h::$t"
    }

    /** Network quality as BPB computes it (median of successes, loss %, «jitter» = mean gap of the SORTED latencies). */
    class NetStats(val median: Long, val loss: Double, val jitter: Double, val ok: Int, val total: Int, val retries: Int, val verdict: String)

    /** @param latencies one entry per request: ms, or -1 for a failure */
    fun network(latencies: List<Long>): NetStats {
        val ok = latencies.filter { it >= 0 }.sorted()
        if (ok.isEmpty()) return NetStats(0, 0.0, 0.0, 0, latencies.size, RETRIES_GOOD, "fallback")   // BPB: «Fallback to default scan settings»
        val median = ok[ok.size / 2]
        val loss = (latencies.size - ok.size).toDouble() / latencies.size * 100
        var jitter = 0.0
        if (ok.size > 1) { var tj = 0L; for (i in 0 until ok.size - 1) tj += Math.abs(ok[i + 1] - ok[i]); jitter = tj.toDouble() / (ok.size - 1) }
        val j = ok.size > 1
        return when {
            median >= POOR_LATENCY_MS || loss >= HIGH_LOSS || (j && jitter >= HIGH_JITTER_MS) -> NetStats(median, loss, jitter, ok.size, latencies.size, RETRIES_POOR, "slow/unstable")
            median >= MODERATE_LATENCY_MS || loss >= ACCEPTABLE_LOSS || (j && jitter >= MODERATE_JITTER_MS) -> NetStats(median, loss, jitter, ok.size, latencies.size, RETRIES_MODERATE, "moderate")
            else -> NetStats(median, loss, jitter, ok.size, latencies.size, RETRIES_GOOD, "good")
        }
    }

    /** A WARP registration (BPB WarpParams). */
    class Account(val privateKey: String?, val peerPublicKey: String?, val v6: String?, val clientId: String?) {
        val reserved: IntArray get() = if (clientId.isNullOrEmpty()) intArrayOf(0, 0, 0) else (B64.decode(clientId) ?: ByteArray(0)).map { it.toInt() and 0xff }.toIntArray()
        val valid get() = !privateKey.isNullOrEmpty() && !peerPublicKey.isNullOrEmpty() && !v6.isNullOrEmpty()
        fun save() = listOf("private_key=$privateKey", "peer_public_key=$peerPublicKey", "v6=$v6", "client_id=${clientId ?: ""}").joinToString("\n")
        companion object {
            fun load(text: String?): Account? {
                if (text.isNullOrEmpty()) return null
                val d = HashMap<String, String>()
                for (raw in text.split('\n')) { val l = raw.trim(); val k = l.indexOf('='); if (k > 0) d[l.substring(0, k)] = l.substring(k + 1) }
                val a = Account(d["private_key"], d["peer_public_key"], d["v6"], d["client_id"])
                return if (a.valid) a else null
            }
        }
    }

    /** BPB fetchWarpConfig() body (key = our public key; tos = now, UTC). */
    fun regBody(publicKey: String, utcMillis: Long): String {
        val f = java.text.SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss.SSS'Z'", java.util.Locale.US).apply { timeZone = java.util.TimeZone.getTimeZone("UTC") }
        return "{\"install_id\":\"\",\"fcm_token\":\"\",\"tos\":\"" + f.format(java.util.Date(utcMillis)) +
            "\",\"type\":\"Android\",\"model\":\"PC\",\"locale\":\"en_US\",\"warp_enabled\":true,\"key\":\"" + publicKey + "\"}"
    }

    private val RX_CID = Regex("\"config\"\\s*:\\s*\\{.*?\"client_id\"\\s*:\\s*\"([^\"]*)\"", RegexOption.DOT_MATCHES_ALL)
    private val RX_PEER = Regex("\"peers\"\\s*:\\s*\\[\\s*\\{[^\\[]*?\"public_key\"\\s*:\\s*\"([^\"]+)\"", RegexOption.DOT_MATCHES_ALL)
    private val RX_V6 = Regex("\"interface\"\\s*:\\s*\\{\\s*\"addresses\"\\s*:\\s*\\{[^}]*?\"v6\"\\s*:\\s*\"([^\"]+)\"", RegexOption.DOT_MATCHES_ALL)

    /** BPB extractWarpParams(): config.client_id, config.peers[0].public_key, config.interface.addresses.v6. */
    fun parseReg(json: String?, privateKey: String): Account? {
        if (json.isNullOrEmpty()) return null
        val a = Account(privateKey, RX_PEER.find(json)?.groupValues?.get(1), RX_V6.find(json)?.groupValues?.get(1), RX_CID.find(json)?.groupValues?.get(1) ?: "")
        return if (a.valid) a else null
    }

    private fun j(s: String?) = "\"" + (s ?: "").replace("\\", "\\\\").replace("\"", "\\\"") + "\""
    private fun noises() = "[" + List(NOISE_COUNT) { "{\"type\":" + j(NOISE_TYPE) + ",\"packet\":" + j(NOISE_PACKET) + ",\"delay\":" + j(NOISE_DELAY) + "}" }.joinToString(",") + "]"

    private fun wgOutbound(tag: String, endpoint: String, a: Account, noise: Boolean, forEngine: Boolean) =
        "{\"protocol\":\"wireguard\",\"tag\":" + j(tag) + ",\"settings\":{\"address\":[" + j(V4_ADDRESS) + "," + j(a.v6 + "/128") + "],\"mtu\":" + MTU +
            ",\"noKernelTun\":true,\"peers\":[{\"endpoint\":" + j(endpoint) + ",\"keepAlive\":" + KEEP_ALIVE + ",\"publicKey\":" + j(a.peerPublicKey) + "}]" +
            ",\"reserved\":[" + a.reserved.joinToString(",") + "],\"secretKey\":" + j(a.privateKey) + (if (forEngine) ",\"domainStrategy\":\"ForceIPv4v6\"" else "") + "}" +
            (if (noise) ",\"streamSettings\":{\"sockopt\":{\"dialerProxy\":\"$NOISE_TAG\"}}" else "") + "}"

    /**
     * BPB core.go buildConfig(): one Xray config for the whole scan. Inbound i = HTTP on 127.0.0.1:(basePort+i) → outbound proxy-(i+1)
     * = WireGuard to endpoint i through «udp-noise». DNS 8.8.8.8 direct (BPB). Logs: warnings only.
     */
    fun scanConfig(endpoints: List<String>, a: Account, noise: Boolean, basePort: Int, v4Only: Boolean = true): String {
        val sb = StringBuilder()
        sb.append("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"},\"dns\":{\"servers\":[\"8.8.8.8\"],\"tag\":\"dns\",\"queryStrategy\":")
            .append(j(if (v4Only) "UseIPv4" else "UseIP")).append("},\"inbounds\":[")
        sb.append(endpoints.indices.joinToString(",") { i -> "{\"protocol\":\"http\",\"listen\":\"127.0.0.1\",\"port\":" + (basePort + i) + ",\"tag\":\"http-in-" + (i + 1) + "\"}" })
        sb.append("],\"outbounds\":[{\"protocol\":\"freedom\",\"settings\":{},\"tag\":\"direct\"}")
        if (noise) sb.append(",{\"protocol\":\"freedom\",\"settings\":{\"noises\":").append(noises()).append("},\"tag\":\"$NOISE_TAG\"}")
        for (i in endpoints.indices) sb.append(",").append(wgOutbound("proxy-" + (i + 1), endpoints[i], a, noise, false))
        sb.append("],\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[{\"type\":\"field\",\"inboundTag\":[\"dns\"],\"outboundTag\":\"direct\"}")
        for (i in endpoints.indices) sb.append(",{\"type\":\"field\",\"inboundTag\":[\"http-in-" + (i + 1) + "\"],\"outboundTag\":\"proxy-" + (i + 1) + "\"}")
        sb.append("]}}")
        return sb.toString()
    }

    /**
     * The connection engine (BPB Panel «Warp Pro» Xray config with the scanned endpoints): SOCKS on 127.0.0.1:port → leastPing balancer
     * over WireGuard outbounds to the best [ENGINE_ENDPOINTS] endpoints, each through the same udp-noise; DNS 1.1.1.1 (BPB Panel warpRemoteDNS).
     */
    fun engineConfig(endpoints: List<String>, a: Account, socksPort: Int, noise: Boolean = true): String {
        val eps = endpoints.take(ENGINE_ENDPOINTS)
        val sb = StringBuilder()
        sb.append("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"},\"dns\":{\"servers\":[\"1.1.1.1\"],\"queryStrategy\":\"UseIP\"},")
        sb.append("\"inbounds\":[{\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":$socksPort,\"settings\":{\"udp\":true},\"tag\":\"socks-in\"}],")
        sb.append("\"outbounds\":[").append(eps.mapIndexed { i, e -> wgOutbound("proxy-" + (i + 1), e, a, noise, true) }.joinToString(","))
        if (noise) sb.append(",{\"protocol\":\"freedom\",\"settings\":{\"noises\":").append(noises()).append("},\"tag\":\"$NOISE_TAG\"}")
        sb.append("],\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[{\"type\":\"field\",\"inboundTag\":[\"socks-in\"],\"balancerTag\":\"best\"}],")
        sb.append("\"balancers\":[{\"tag\":\"best\",\"selector\":[\"proxy-\"],\"strategy\":{\"type\":\"leastPing\"},\"fallbackTag\":\"proxy-1\"}]},")
        sb.append("\"observatory\":{\"subjectSelector\":[\"proxy-\"],\"probeUrl\":\"https://www.gstatic.com/generate_204\",\"probeInterval\":\"$BEST_PING_INTERVAL\",\"enableConcurrency\":true}}")
        return sb.toString()
    }

    class Result(val endpoint: String, val latency: Long, val loss: Double)

    /** BPB scanEndpoints() per endpoint: average of the successful latencies and loss; null if every try failed. */
    fun score(endpoint: String, tries: List<Long>): Result? {
        val ok = tries.filter { it >= 0 }
        if (ok.isEmpty()) return null
        return Result(endpoint, ok.sum() / ok.size, (tries.size - ok.size).toDouble() / tries.size * 100)
    }

    /** BPB main(): sort by latency only (loss is shown, not ranked). */
    fun rank(rs: List<Result?>): List<Result> = rs.filterNotNull().sortedBy { it.latency }

    /** Start offset (ms) of try t of endpoint i, as BPB schedules them. */
    fun startMs(endpointIndex: Int, retry: Int) = endpointIndex * ENDPOINT_STAGGER_MS + retry * RETRY_STAGGER_MS

    /** Is the HTTP status line a 204 (BPB accepts only StatusNoContent)? */
    fun is204(statusLine: String?) = statusLine != null && Regex("^HTTP/1\\.[01] 204\\b").containsMatchIn(statusLine)

    /** The request BPB's Go client sends to an HTTP proxy for an http:// URL (absolute-form HEAD). */
    fun proxyHead(host: String, path: String): ByteArray =
        "HEAD http://$host$path HTTP/1.1\r\nHost: $host\r\nUser-Agent: Go-http-client/1.1\r\nConnection: close\r\n\r\n".toByteArray(Charsets.US_ASCII)
}

/** Which Android methods connect on BPB-Warp-Scanner endpoints (Windows BpbPlan; pure; BpbTest). */
object BpbPlan {
    /**
     * Plain WireGuard to Cloudflare over the user's own line: «wg» (Auto, WireGuard mode) and Hybrid's «hybrid-wg» (args exactly «--wg»).
     * Not: NAT64 ([nat64Cc]), WARP+Psiphon (UDP cannot ride Psiphon; aether chains it), gool/gool-classic (aether), MASQUE.
     */
    fun eligible(name: String, args: String) = (name == "wg" || name == "hybrid-wg") && args.trim() == "--wg"

    private val NAT64_PEER = Regex("^--wg --peer \\[([0-9a-fA-F:]+?)a29f:c001\\]:2408$")
    /**
     * NAT64 gateway (country code of Methods.NAT64_PREFIXES) of a WireGuard-over-NAT64 method on BPB endpoints: «wg-nat64-<cc>» and Hybrid's
     * «hybrid-wg-nat64», plain «--wg --peer [gateway]:2408». Null for anything else (MASQUE over NAT64 is warpscout's; WARP+Psiphon is aether's).
     */
    fun nat64Cc(name: String, args: String): String? {
        if (!(name.startsWith("wg-nat64-") || name == "hybrid-wg-nat64")) return null
        val m = NAT64_PEER.find(args.trim()) ?: return null
        val pre = m.groupValues[1]
        return Methods.NAT64_PREFIXES.firstOrNull { it.second.equals(pre, ignoreCase = true) }?.first
    }

    /** How long a WireGuard engine waits for the BPB scan: BPB's own schedule for that many endpoints + registration, network test, xray, last 7 tries. */
    fun waitMs(totalSec: Int) = BpbWarp.countFor(totalSec) * BpbWarp.ENDPOINT_STAGGER_MS + 15_000
    /** Endpoints per NAT64 gateway: BPB's count shared between the gateways (one xray), at least 5 each. */
    fun nat64Count(totalSec: Int, gateways: Int) = maxOf(5, BpbWarp.countFor(totalSec) / maxOf(1, gateways))
    fun nat64WaitMs(totalSec: Int, gateways: Int) = nat64Count(totalSec, gateways) * maxOf(1, gateways) * BpbWarp.ENDPOINT_STAGGER_MS + 15_000
    /** Round-robin over the gateways (each gets early slots in BPB's stagger), tagged with the gateway. */
    fun interleave(groups: List<Pair<String, List<String>>>): List<Pair<String, String>> {
        val l = ArrayList<Pair<String, String>>()
        val max = groups.maxOfOrNull { it.second.size } ?: 0
        for (i in 0 until max) for (g in groups) if (i < g.second.size) l.add(g.first to g.second[i])
        return l
    }

    /**
     * A scanned endpoint (BPB or warpscout) that has not connected this long after its engine started → the engine goes back to aether's own
     * scan and the network's cache of that scan is forgotten (Windows ScanLevel.PeerFallbackSec: 3 / 5 / 8 / 12 s for 10 / 20 / 30 s / unlimited).
     */
    fun fallbackSec(totalSec: Int) = when { totalSec == 0 -> 12; totalSec <= 10 -> 3; totalSec <= 20 -> 5; else -> 8 }

    /** «WARP in WARP» (gool-classic): its WireGuard outer hop takes the cached BPB best (Windows: --wiw-outer). Null = unchanged. */
    fun wiwOuter(name: String, args: String, best: String?): String? =
        if (name == "gool-classic" && best != null && args.split(" ").contains("--gool-classic") && !args.contains("--wiw-outer")) "$args --wiw-outer $best" else null
}

/** Curve25519 (RFC 7748 X25519) for the WARP registration key — the Android port of Windows WgHandshake.PublicKey. */
object X25519 {
    private val P: BigInteger = BigInteger.ONE.shiftLeft(255).subtract(BigInteger.valueOf(19))
    private val A24 = BigInteger.valueOf(121665)

    fun clamp(k: ByteArray): ByteArray { val c = k.copyOf(32); c[0] = (c[0].toInt() and 248).toByte(); c[31] = ((c[31].toInt() and 127) or 64).toByte(); return c }

    private fun le(b: ByteArray): BigInteger { val r = b.reversedArray(); return BigInteger(1, r) }
    private fun toLe(x: BigInteger): ByteArray {
        val be = x.toByteArray(); val out = ByteArray(32)
        for (i in 0 until 32) { val k = be.size - 1 - i; out[i] = if (k >= 0) be[k] else 0 }
        return out
    }

    fun scalarMult(scalar: ByteArray, u: ByteArray): ByteArray {
        val k = le(clamp(scalar))
        val uc = u.copyOf(32); uc[31] = (uc[31].toInt() and 127).toByte()
        val x1 = le(uc).mod(P)
        var x2 = BigInteger.ONE; var z2 = BigInteger.ZERO; var x3 = x1; var z3 = BigInteger.ONE
        var swap = 0
        for (t in 254 downTo 0) {
            val kt = if (k.testBit(t)) 1 else 0
            swap = swap xor kt
            if (swap == 1) { var tmp = x2; x2 = x3; x3 = tmp; tmp = z2; z2 = z3; z3 = tmp }
            swap = kt
            val a = x2.add(z2).mod(P); val aa = a.multiply(a).mod(P)
            val b = x2.subtract(z2).mod(P); val bb = b.multiply(b).mod(P)
            val e = aa.subtract(bb).mod(P)
            val c = x3.add(z3).mod(P); val d = x3.subtract(z3).mod(P)
            val da = d.multiply(a).mod(P); val cb = c.multiply(b).mod(P)
            x3 = da.add(cb).pow(2).mod(P)
            z3 = x1.multiply(da.subtract(cb).pow(2)).mod(P)
            x2 = aa.multiply(bb).mod(P)
            z2 = e.multiply(aa.add(A24.multiply(e))).mod(P)
        }
        if (swap == 1) { x2 = x3; z2 = z3 }
        return toLe(x2.multiply(z2.modPow(P.subtract(BigInteger.valueOf(2)), P)).mod(P))
    }

    fun publicKey(privateKey: ByteArray): ByteArray = scalarMult(privateKey, ByteArray(32).also { it[0] = 9 })
}

/** Base64 (standard alphabet, padded) — java.util.Base64 needs API 26 (minSdk is 24) and android.util.Base64 does not run in JVM unit tests. */
object B64 {
    private const val A = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"
    fun encode(b: ByteArray): String {
        val sb = StringBuilder(); var i = 0
        while (i < b.size) {
            val n = minOf(3, b.size - i)
            val v = ((b[i].toInt() and 0xff) shl 16) or (if (n > 1) (b[i + 1].toInt() and 0xff) shl 8 else 0) or (if (n > 2) b[i + 2].toInt() and 0xff else 0)
            sb.append(A[(v shr 18) and 63]).append(A[(v shr 12) and 63]).append(if (n > 1) A[(v shr 6) and 63] else '=').append(if (n > 2) A[v and 63] else '=')
            i += 3
        }
        return sb.toString()
    }
    fun decode(s: String): ByteArray? {
        val t = s.trim().trimEnd('=')
        val out = java.io.ByteArrayOutputStream(); var acc = 0; var bits = 0
        for (ch in t) { val v = A.indexOf(ch); if (v < 0) return null; acc = (acc shl 6) or v; bits += 6; if (bits >= 8) { bits -= 8; out.write((acc shr bits) and 0xff) } }
        return out.toByteArray()
    }
}

/** Per-network key of the scan caches (pure part of NetWatch.scanNetKey). */
object ScanNet {
    fun key(transport: String?, iface: String?, gateway: String?, operator: String?): String {
        val raw = when (transport) {
            null -> "default"
            "cell" -> "cell-" + (operator?.takeIf { it.isNotBlank() } ?: "unknown")
            else -> transport + "-" + (iface ?: "if") + "-" + (gateway ?: "nogw")
        }
        return BpbScan.netKey(raw.replace('.', '-').replace(':', '-').replace('%', '-'))
    }
}
