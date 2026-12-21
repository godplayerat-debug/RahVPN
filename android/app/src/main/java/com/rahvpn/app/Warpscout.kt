package com.rahvpn.app

/**
 * Android port of the Windows 0.12.0-test MASQUE scan (src/app/Rah/Warpscout.cs on feature/bpb-scan, c7bede9): WARP MASQUE (HTTP/2) endpoints
 * from **warpscout** (https://github.com/vernette/warpscout, v0.19.0, commit 2ffee8fe30466cd08e3e4a840df8b4252ef9b287, MIT, © 2026 Nikita S.;
 * licence in licenses/warpscout-LICENSE.txt, shipped in the APK as assets/licenses/). Replaces aether's own MASQUE scan («--scan turbo»:
 * which never proved that CONNECT-IP works or that data passes). Pure logic (JSON via UpdatePlan's MiniJson) — tested in WarpscoutTest; the runtime is [WarpscoutScan].
 * warpscout settings, all from its README / docs/en/masque.md / source at v0.19.0 (same as Windows):
 *   • `register` once into our own account file (`-a`);
 *   • `scan -p masque-h2`: CONNECT-IP over TCP+TLS/HTTP2 (pools 162.159.198.0/24 + 162.159.199.0/24 × the 7 MASQUE ports);
 *   • `-P` (tun-ping): every endpoint must carry a real request and a 10-echo in-tunnel burst; DPI-torn endpoints are never «working»;
 *   • `-masque-attempts 3`, `-t 2`, `-jt 14` (one batch = 2 addresses × 7 ports);
 *   • `-masque-sni`: aether's own MASQUE SNI [DEFAULT_SNI] first (warpscout's default ends in cloudflareclient.com, which Iran resets);
 *     when nothing passes, `find-sni -p masque-h2` searches an SNI for this network and the next scan uses it. The tunnel (aether) is
 *     always given the SAME SNI the scan proved (`--masque-sni`);
 *   • `-json -no-report`; NAT64: the two MASQUE /24s embedded in each gateway's /96 with `-target`.
 * The tunnel stays on aether (--masque --h2 --peer / --mim-outer + --masque-sni); warpscout only finds and proves the endpoint.
 */
object WarpscoutPlan {
    const val VERSION = "0.19.0"; const val COMMIT = "2ffee8fe30466cd08e3e4a840df8b4252ef9b287"
    /** warpscout built for Android in CI (GOOS=android + NDK), shipped as a «library» so it lands in nativeLibraryDir and can run. */
    const val LIB = "libwarpscout.so"
    const val PROTO = "masque-h2"
    /** aether's MASQUE SNI default (consts.rs DEFAULT_MASQUE_SNI) — not warpscout's, which Iran resets. */
    const val DEFAULT_SNI = "www.cloudflare.com"
    /** warpscout's own default SNI; find-sni prints no -masque-sni when it wins. */
    const val WARPSCOUT_DEFAULT_SNI = "consumer-masque.cloudflareclient.com"
    const val TIMEOUT_SEC = 2; const val ATTEMPTS = 3; const val JOBS = 14
    /** Sampled addresses per /24 in the NAT64 scans: one find-sni-sized round (2 addresses × 7 ports) per gateway. */
    const val NAT64_SAMPLE = 1
    /** The MASQUE /24s embedded in a NAT64 /96: 162.159.198.0 = a29f:c600, 162.159.199.0 = a29f:c700. */
    val NAT64_EMBEDDED = arrayOf("a29f:c600/120", "a29f:c700/120")
    const val BATCH_MS = 8000
    const val REGISTER_CAP_MS = 45_000; const val FIND_SNI_CAP_MS = 150_000

    /** Sampled addresses per /24 (-n): 10 s / 20 s → 1, 30 s → 2, unlimited → warpscout's default 5. */
    fun sampleFor(totalSec: Int) = if (totalSec == 0) 5 else if (totalSec <= 20) 1 else 2
    fun targets(sample: Int) = 2 * sample * 7
    /** How long a MASQUE engine waits for this race's warpscout result: registration/start + its batches. */
    fun waitMs(totalSec: Int) = 5000 + (targets(sampleFor(totalSec)) + JOBS - 1) / JOBS * BATCH_MS + 2000
    /** A scan process is killed after this (it may outlive the engine's wait and still fill the cache for next time). */
    fun scanCapMs(totalSec: Int) = waitMs(totalSec) + 30_000

    fun isKey(key: String?) = key != null && (key == "masque4" || key.startsWith("masque-nat64-"))

    private val NAT64_PEER = Regex("--peer \\[([0-9a-fA-F:]+?)a29f:c601\\]:443")
    /**
     * Which warpscout key an aether method takes (null = none): every method whose MASQUE-over-HTTP/2 hop gets a scanned endpoint —
     * «masque», «hybrid-masque», «warp-psiphon» (WARP then Psiphon) and «mim» (outer hop) → masque4; «masque-nat64-<cc>» and
     * «hybrid-masque-nat64» → masque-nat64-<cc>. Not: QUIC (masque-h3, gool), WARP from inside Psiphon, WireGuard.
     */
    fun key(name: String, args: String): String? {
        val a = args.split(" ").filter { it.isNotEmpty() }
        if ("--psiphon-reverse" in a || "--psiphon-only" in a || "--masque-sni" in a) return null
        if ("--mim" in a) return if ("--h2" in a && "--mim-outer" !in a) "masque4" else null
        if ("--gool" in a || "--gool-classic" in a || "--wg" in a) return null
        if ("--masque" !in a || "--h2" !in a) return null
        if ("--peer" !in a) return "masque4"
        val m = NAT64_PEER.find(args) ?: return null
        val cc = Methods.NAT64_PREFIXES.firstOrNull { it.second.equals(m.groupValues[1], ignoreCase = true) }?.first ?: return null
        return "masque-nat64-$cc"
    }

    fun registerArgs(account: String) = listOf("register", "-a", account)
    /** @param targets null = warpscout's built-in masque-h2 pools; else a -target list (NAT64) */
    fun scanArgs(account: String, sni: String, sample: Int, targets: String? = null): List<String> =
        listOf("scan", "-p", PROTO, "-P", "-json", "-no-report", "-a", account, "-masque-sni", sni, "-masque-attempts", "$ATTEMPTS", "-t", "$TIMEOUT_SEC", "-jt", "$JOBS") +
            (if (targets != null) listOf("-target", targets) else emptyList()) + listOf("-n", "$sample")
    fun findSniArgs(account: String) = listOf("find-sni", "-p", PROTO, "-plain", "-a", account)
    fun nat64Targets(prefix: String) = NAT64_EMBEDDED.joinToString(",") { prefix + it }

    private val DOMAIN = Regex("^(?=.{1,253}$)([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\\.)+[A-Za-z]{2,63}$")
    /** A name aether's --masque-sni takes (a domain; never an address, never anything that could add a flag). */
    fun validSni(s: String?) = !s.isNullOrEmpty() && DOMAIN.matches(s)

    private val EP4 = Regex("^(\\d{1,3})\\.(\\d{1,3})\\.(\\d{1,3})\\.(\\d{1,3}):(\\d{1,5})$")
    private val EP6 = Regex("^\\[([0-9a-fA-F:.]+)\\]:(\\d{1,5})$")
    /** «a.b.c.d:port» or «[v6]:port» with a real address and port (Windows ScanPlan.Ep.Parse). */
    fun validEndpoint(s: String?): Boolean {
        val t = (s ?: "").trim()
        EP4.matchEntire(t)?.let { m -> return (1..4).all { (m.groupValues[it].toIntOrNull() ?: 999) in 0..255 } && (m.groupValues[5].toIntOrNull() ?: 0) in 1..65535 }
        EP6.matchEntire(t)?.let { m -> return BpbWarp.parseV6(m.groupValues[1]) != null && (m.groupValues[2].toIntOrNull() ?: 0) in 1..65535 }
        return false
    }

    /** find-sni's stdout: the ready command «warpscout scan -proto masque-h2 [-masque-sni X]». No -masque-sni = warpscout's default won. */
    fun parseFindSni(stdout: String?): String? {
        if (stdout.isNullOrEmpty()) return null
        val clean = stdout.replace(Regex("\u001b\\[[0-9;]*[A-Za-z]"), "")
        val rx = Regex("\\bscan -proto " + Regex.escape(PROTO) + "(?: -masque-sni (\\S+))?$")
        for (line in clean.split('\n').map { it.trim() }.asReversed()) {
            val m = rx.find(line) ?: continue
            val sni = m.groups[1]?.value ?: WARPSCOUT_DEFAULT_SNI
            return if (validSni(sni)) sni else null
        }
        return null
    }

    class Ep(val endpoint: String, val tunPingMs: Double, val lossPct: Double, val node: String?, val torn: Boolean) {
        override fun toString() = endpoint + (if (tunPingMs >= 0) " ${"%.0f".format(java.util.Locale.US, tunPingMs)} ms" else "") +
            (if (lossPct >= 0) "/${"%.0f".format(java.util.Locale.US, lossPct)}%" else "") + (node?.let { " $it" } ?: "")
    }
    class ScanResult(val proto: String?, val total: Int, val workingCount: Int, val best: String?, val working: List<Ep>, val tornCount: Int) {
        /** Endpoints for the engine, best first: «best», then the rest of «working» in warpscout's order (torn never). */
        val ranked: List<String> get() {
            val l = ArrayList<String>()
            if (best != null && working.any { it.endpoint == best && !it.torn }) l.add(best)
            for (w in working) if (!w.torn && w.endpoint !in l) l.add(w.endpoint)
            return l
        }
    }

    /** scan -json (schema/warpscout-v1.schema.json «result», version 1). null = not that document. */
    fun parseScan(json: String?): ScanResult? {
        if (json.isNullOrBlank()) return null
        val i = json.indexOf('{'); if (i < 0) return null
        val root = try { MiniJson.parse(json.substring(i)) } catch (_: Exception) { return null }
        val d = root as? Map<*, *> ?: return null
        if ((d["version"] as? Double) != 1.0) return null
        val working = ArrayList<Ep>()
        (d["working"] as? List<*>)?.forEach { o ->
            val m = o as? Map<*, *> ?: return@forEach
            val ep = m["endpoint"] as? String ?: return@forEach
            if (!validEndpoint(ep)) return@forEach
            working.add(Ep(ep, (m["tun_ping_ms"] as? Double) ?: -1.0, (m["loss_pct"] as? Double) ?: -1.0, m["node"] as? String, m["torn"] as? Boolean ?: false))
        }
        val best = (d["best"] as? String)?.takeIf { validEndpoint(it) }
        return ScanResult(d["proto"] as? String, (d["total"] as? Double)?.toInt() ?: 0, (d["working_count"] as? Double)?.toInt() ?: 0, best, working, (d["torn"] as? List<*>)?.size ?: 0)
    }

    /**
     * aether args (Spec.args) of a method on a warpscout endpoint: «--peer EP» added (masque, hybrid-masque, warp-psiphon), the NAT64 --peer
     * replaced (masque-nat64-<cc>, hybrid-masque-nat64), mim's outer hop «--mim-outer EP»; then the SNI the scan proved (--masque-sni).
     * null = this method takes no endpoint (or the endpoint / SNI is not valid).
     */
    fun engineArgs(name: String, args: String, key: String?, endpoint: String?, sni: String?): String? {
        if (key == null || key != key(name, args) || !validEndpoint(endpoint) || !validSni(sni)) return null
        val a = args.trim()
        val inj = when {
            a.split(" ").contains("--mim") -> "$a --mim-outer $endpoint"
            key.startsWith("masque-nat64-") -> NAT64_PEER.replaceFirst(a, "--peer " + Regex.escapeReplacement(endpoint!!))
            else -> "$a --peer $endpoint"
        }
        return "$inj --masque-sni $sni"
    }
}
