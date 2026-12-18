package com.rahvpn.app

/**
 * 0.11.2a: in-app update, pure logic only (no Android API) so UpdatePlanTest runs on the JVM (mutants: android/ci/updmutants.sh).
 * Source: GitHub releases of godplayerat-debug/RahVPN (the list; releases/latest mixes platforms). Android tags android-vX.Y.Z,
 * draft/prerelease skipped. Assets RahVPN-X-<abi>.apk (arm64-v8a, armeabi-v7a, x86_64) and RahVPN-X-universal.apk. The device's
 * Build.SUPPORTED_ABIS order decides, then universal; nothing fits → E602. sha256 from the GitHub "digest" and/or SHA256SUMS-Android.txt
 * (both and different → E604). Before installing: package name, versionCode > installed, same signing certificates (Updater.kt).
 */
object UpdatePlan {
    const val TAG_PREFIX = "android-v"
    const val PACKAGE = "com.rahvpn.app"
    const val MAX_APK_BYTES = 200L * 1024 * 1024

    class Asset(val name: String, val url: String, val size: Long, val sha256: String?)
    class Release(val tag: String, val body: String, val htmlUrl: String?, val draft: Boolean, val prerelease: Boolean, val assets: List<Asset>) {
        val version: String get() = tag.removePrefix(TAG_PREFIX)
    }
    class Pick(val release: Release, val asset: Asset, val abi: String)

    // ───── versions ─────
    fun parse(v: String?): IntArray? {
        if (v.isNullOrBlank()) return null
        var s = v.trim().removePrefix("v").removePrefix("V")
        val cut = s.indexOfFirst { it == '+' || it == '-' || it == ' ' }; if (cut >= 0) s = s.substring(0, cut)
        if (s.endsWith("a") || s.endsWith("w")) s = s.dropLast(1)
        val p = s.split('.'); if (p.size < 2 || p.size > 4) return null
        val r = IntArray(4)
        for (i in p.indices) { if (p[i].isEmpty() || p[i].length > 6 || !p[i].all { it in '0'..'9' }) return null; r[i] = p[i].toInt() }
        return r
    }
    fun compare(a: String?, b: String?): Int {
        val x = parse(a) ?: IntArray(4); val y = parse(b) ?: IntArray(4)
        for (i in 0 until 4) if (x[i] != y[i]) return x[i].compareTo(y[i])
        return 0
    }

    // ───── release list ─────
    @Suppress("UNCHECKED_CAST")
    fun parseReleases(json: String?): List<Release> {
        val arr = MiniJson.parse(json) as? List<Any?> ?: return emptyList()
        return arr.mapNotNull { o ->
            val m = o as? Map<String, Any?> ?: return@mapNotNull null
            val assets = (m["assets"] as? List<Any?>).orEmpty().mapNotNull { a ->
                val x = a as? Map<String, Any?> ?: return@mapNotNull null
                val dg = x["digest"] as? String
                val sha = if (dg != null && dg.startsWith("sha256:", true) && isSha256(dg.substring(7))) dg.substring(7).lowercase() else null
                Asset(x["name"] as? String ?: "", x["browser_download_url"] as? String ?: "", ((x["size"] as? Double) ?: 0.0).toLong(), sha)
            }
            Release(m["tag_name"] as? String ?: "", m["body"] as? String ?: "", m["html_url"] as? String, m["draft"] == true, m["prerelease"] == true, assets)
        }
    }

    /** Newest published android-v release newer than [current]; null when none. */
    fun newest(releases: List<Release>, current: String): Release? {
        var best: Release? = null
        for (r in releases) {
            if (r.draft || r.prerelease || !r.tag.startsWith(TAG_PREFIX)) continue
            if (parse(r.version) == null || compare(r.version, current) <= 0) continue
            if (best == null || compare(r.version, best.version) > 0) best = r
        }
        return best
    }

    /** APK for this device: first ABI of Build.SUPPORTED_ABIS that has an APK, then universal; null → E602. */
    fun pick(r: Release?, abis: List<String>): Pick? {
        if (r == null) return null
        for (abi in abis + "universal") {
            val a = r.assets.firstOrNull { it.name == "RahVPN-${r.version}-$abi.apk" && it.url.isNotEmpty() } ?: continue
            return Pick(r, a, abi)
        }
        return null
    }

    fun sumsAsset(r: Release?): Asset? = r?.assets?.firstOrNull { it.name == "SHA256SUMS-Android.txt" }

    fun fromSums(sums: String?, file: String): String? {
        if (sums.isNullOrEmpty()) return null
        for (raw in sums.split('\n')) {
            val l = raw.trim(); val sp = l.indexOf(' '); if (sp != 64) continue
            val h = l.substring(0, 64); val n = l.substring(sp).trim().trimStart('*')
            if (n == file && isSha256(h)) return h.lowercase()
        }
        return null
    }

    /** Pair(hash, problem): both sources and different → (null, why); none → (null, why). */
    fun expectedSha(digest: String?, sums: String?): Pair<String?, String?> {
        if (digest != null && sums != null && !digest.equals(sums, true)) return null to "digest != SHA256SUMS"
        val h = (digest ?: sums)?.lowercase() ?: return null to "no sha256 published"
        return h to null
    }

    fun verify(actualSha: String?, actualSize: Long, expectedSha: String?, expectedSize: Long): String? {
        if (expectedSha == null) return "no sha256 to check"
        if (expectedSize > 0 && actualSize != expectedSize) return "size $actualSize != $expectedSize"
        if (!expectedSha.equals(actualSha, true)) return "sha256 mismatch"
        return null
    }

    /**
     * The downloaded APK may replace this app? null = yes, else why not (→ E604). Certificates are sha256 hex of each signer;
     * Android refuses another signer anyway, this only fails early with a clear code.
     */
    fun apkProblem(pkg: String?, apkCode: Long, installedCode: Long, apkCerts: Set<String>, installedCerts: Set<String>): String? {
        if (pkg != PACKAGE) return "package $pkg"
        if (apkCode <= installedCode) return "versionCode $apkCode <= $installedCode"
        if (apkCerts.isEmpty() || installedCerts.isEmpty()) return "no signing certificate"
        if (apkCerts != installedCerts) return "signed with another key"
        return null
    }

    /** PackageInstaller status → null when it is not a failure (0 = success, -1 = waiting for the user), else the E605 detail. */
    fun installProblem(status: Int, message: String?): String? = when (status) {
        0, -1 -> null
        3 -> "aborted by user"
        else -> "status $status ${message ?: ""}".trim()
    }

    fun changelog(body: String?): String {
        if (body.isNullOrBlank()) return ""
        val s = body.replace("\r", "").split('\n').map { it.trimEnd() }.filter { it.isNotEmpty() }.take(12).joinToString("\n")
        return if (s.length > 900) s.substring(0, 900) + "…" else s
    }

    fun isSha256(h: String?) = h != null && h.length == 64 && h.all { it in '0'..'9' || it in 'a'..'f' || it in 'A'..'F' }
}

/** Minimal JSON reader (objects → Map, arrays → List, numbers → Double); org.json is not available in JVM unit tests. */
object MiniJson {
    fun parse(s: String?): Any? = try { if (s == null) null else P(s).value() } catch (_: Exception) { null }
    private class P(val s: String) {
        var i = 0
        fun ws() { while (i < s.length && s[i].isWhitespace()) i++ }
        fun obj(): Map<String, Any?> {
            i++; val m = LinkedHashMap<String, Any?>(); ws()
            if (s[i] == '}') { i++; return m }
            while (true) {
                ws(); val k = value() as String; ws(); require(s[i++] == ':'); m[k] = value(); ws()
                if (s[i] == ',') { i++; continue }
                require(s[i++] == '}'); return m
            }
        }
        fun arr(): List<Any?> {
            i++; val l = ArrayList<Any?>(); ws()
            if (s[i] == ']') { i++; return l }
            while (true) {
                l.add(value()); ws()
                if (s[i] == ',') { i++; continue }
                require(s[i++] == ']'); return l
            }
        }
        fun value(): Any? {
            ws()
            return when (val c = s[i]) {
                '{' -> obj()
                '[' -> arr()
                '"' -> { i++; val b = StringBuilder()
                    while (s[i] != '"') {
                        if (s[i] == '\\') {
                            when (val e = s[++i]) {
                                'n' -> b.append('\n')
                                'r' -> b.append('\r')
                                't' -> b.append('\t')
                                'b' -> b.append('\b')
                                'f' -> b.append('\u000c')
                                'u' -> { b.append(s.substring(i + 1, i + 5).toInt(16).toChar()); i += 4 }
                                else -> b.append(e)
                            }
                            i++
                        } else b.append(s[i++])
                    }
                    i++; b.toString() }
                't' -> { require(s.startsWith("true", i)); i += 4; true }
                'f' -> { require(s.startsWith("false", i)); i += 5; false }
                'n' -> { require(s.startsWith("null", i)); i += 4; null }
                else -> { val st = i; while (i < s.length && s[i] in "+-0123456789.eE") i++; require(i > st) { "bad $c" }; s.substring(st, i).toDouble() }
            }
        }
    }
}
