package com.rahvpn.app

import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/** MLM-like manual stability settings (own implementation; Windows StabilityPlan.cs parity).
 * Scan = how many candidates / how verified; obfuscation = junk before handshake;
 * retry = try other profiles on failure; keepalive default randomized 8-12s (mean 10).
 * xray WireGuard only accepts fixed keepAlive: engine gets jitter floor, watchdog probe
 * interval is jittered at app level instead — documented, not faked. */
object StabilityPlan {
    class ScanMode(val id: String, val title: String, val hint: String, val poolPercent: Int,
                   val topPercent: Int, val extraSamples: Int, val probeGapMs: Int, val requireRealData: Boolean)
    val SCAN_MODES = arrayOf(
        ScanMode("turbo", "توربو", "سریع‌ترین، با کمترین تعداد کاندید", 25, 50, 0, 3, false),
        ScanMode("balanced", "متعادل", "انتخاب معمول", 100, 100, 0, 3, false),
        ScanMode("thorough", "کامل", "مقصدهای خیلی بیشتری را امتحان می‌کند، طولانی‌تر است", 300, 200, 1, 3, false),
        ScanMode("stealth", "مخفی", "کم‌سروصداترین کاوش، برای شبکه‌هایی که دقیق نگاه می‌کنند", 50, 50, 0, 25, false),
        ScanMode("ironclad", "مطمئن", "هر گزینه را با عبور دادن دادهٔ واقعی می‌آزماید، نه فقط با دست‌دهی", 200, 200, 2, 3, true),
    )
    const val DEFAULT_SCAN = "thorough"
    fun scan(id: String?) = SCAN_MODES.firstOrNull { it.id == id } ?: SCAN_MODES.first { it.id == DEFAULT_SCAN }
    fun scalePool(base: Int, scanId: String?) = max(1, (base * scan(scanId).poolPercent / 100.0).roundToInt())
    fun scaleTop(base: Int, scanId: String?) = max(1, (base * scan(scanId).topPercent / 100.0).roundToInt())

    class Obfuscation(val id: String, val title: String, val hint: String, val junkPackets: Int, val noiseCount: Int)
    val OBFUSCATIONS = arrayOf(
        Obfuscation("balanced", "متعادل", "بسته‌های جعلی، به اندازه", 2, 5),
        Obfuscation("off", "خاموش", "بدون بستهٔ اضافه؛ سریع‌ترین", 0, 0),
        Obfuscation("light", "سبک", "کمترین سربار", 1, 2),
        Obfuscation("aggressive", "تهاجمی", "برای شبکه‌های سخت‌گیر (GFW)", 6, 10),
    )
    const val DEFAULT_OBFUSCATION = "aggressive"
    fun obf(id: String?) = OBFUSCATIONS.firstOrNull { it.id == id } ?: OBFUSCATIONS.first { it.id == DEFAULT_OBFUSCATION }
    fun fragmentFor(id: String?) = obf(id).id != "off"
    fun retryOrder(chosen: String?, retry: Boolean): List<String> =
        if (!retry) listOf(obf(chosen).id)
        else listOf(obf(chosen).id) + listOf("aggressive", "balanced", "light", "off").filter { it != obf(chosen).id }

    const val JITTER_MIN_SEC = 8
    const val JITTER_MAX_SEC = 12
    const val DEFAULT_FIXED_SEC = 10
    fun clampFixed(sec: Int) = max(1, min(3600, sec))
    /** One randomized keepalive interval in [8,12] seconds (uniform, mean 10). */
    fun validRange(from: Int, to: Int) = from >= 1 && to <= 3600 && from <= to
    fun normalizeRange(from: Int, to: Int): Pair<Int, Int> {
        val f = clampFixed(from); val t = clampFixed(to); return if (f <= t) f to t else t to f
    }
    /** Random interval between «از» and «تا» seconds; equal = fixed interval. */
    fun jitterSeconds(rng: () -> Double, from: Int = JITTER_MIN_SEC, to: Int = JITTER_MAX_SEC): Double {
        val (f, t) = normalizeRange(from, to)
        if (f == t) return f.toDouble()
        val r = max(0.0, min(0.999999, rng()))
        return f + r * (t - f)
    }
    fun engineFixedSeconds(enabled: Boolean, from: Int, to: Int) =
        if (!enabled) 0 else normalizeRange(from, to).first
    fun probeIntervalMs(baseMs: Int, jitter: Boolean, rng: () -> Double): Int =
        if (!jitter) baseMs else max(500, (baseMs * (0.8 + 0.4 * max(0.0, min(0.999999, rng())))).roundToInt())
}
