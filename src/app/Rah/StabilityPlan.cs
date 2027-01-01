using System;
using System.Collections.Generic;
using System.Linq;

namespace Rah;

/// <summary>
/// MLM-like manual stability settings (own implementation, semantics equivalent to MLM VPN):
/// scan mode controls how many candidates are tried and how they are verified; obfuscation
/// profile controls junk/padding before the handshake; retry tries the other profiles when
/// the chosen one fails; keepalive defaults to a randomized 8-12 s interval (mean 10, Iran)
/// so the idle pattern is not a regular 1 s / fixed pulse. Engines that only accept a fixed
/// PersistentKeepalive (xray WireGuard) get the fixed floor value and the app-level watchdog
/// probe interval is jittered instead — documented, not faked.
/// </summary>
internal static class StabilityPlan
{
	// Live user values (Methods.Load/Apply syncs these; defaults = کامل + تهاجمی + jitter 8-12)
	internal static string CurrentScan = DefaultScan, CurrentObf = DefaultObfuscation;
	internal static bool CurrentRetry = true, CurrentKeepaliveOn = true;
	internal static int CurrentKeepaliveFrom = JitterMinSec, CurrentKeepaliveTo = JitterMaxSec;
	internal static bool CurrentKeepaliveJitter => CurrentKeepaliveFrom < CurrentKeepaliveTo;
	internal sealed class ScanMode
	{
		internal readonly string Id, Title, Hint;
		internal readonly int PoolPercent, TopPercent, ExtraSamples, ProbeGapMs;
		internal readonly bool RequireRealData;
		internal ScanMode(string id, string title, string hint, int pool, int top, int extra, int gap, bool real)
		{ Id = id; Title = title; Hint = hint; PoolPercent = pool; TopPercent = top; ExtraSamples = extra; ProbeGapMs = gap; RequireRealData = real; }
	}
	internal static readonly ScanMode[] ScanModes =
	{
		new("turbo", "توربو", "سریع‌ترین، با کمترین تعداد کاندید", 25, 50, 0, 3, false),
		new("balanced", "متعادل", "انتخاب معمول", 100, 100, 0, 3, false),
		new("thorough", "کامل", "مقصدهای خیلی بیشتری را امتحان می‌کند، طولانی‌تر است", 300, 200, 1, 3, false),
		new("stealth", "مخفی", "کم‌سروصداترین کاوش، برای شبکه‌هایی که دقیق نگاه می‌کنند", 50, 50, 0, 25, false),
		new("ironclad", "مطمئن", "هر گزینه را با عبور دادن دادهٔ واقعی می‌آزماید، نه فقط با دست‌دهی", 200, 200, 2, 3, true),
	};
	internal const string DefaultScan = "thorough";
	internal static ScanMode Scan(string id) => ScanModes.FirstOrDefault(m => m.Id == id) ?? ScanModes.First(m => m.Id == DefaultScan);
	internal static int ScalePool(int baseCount, string scanId) => Math.Max(1, (int)Math.Round(baseCount * Scan(scanId).PoolPercent / 100.0));
	internal static int ScaleTop(int baseCount, string scanId) => Math.Max(1, (int)Math.Round(baseCount * Scan(scanId).TopPercent / 100.0));

	internal sealed class Obfuscation
	{
		internal readonly string Id, Title, Hint;
		internal readonly int JunkPackets, NoiseCount;
		internal Obfuscation(string id, string title, string hint, int junk, int noise)
		{ Id = id; Title = title; Hint = hint; JunkPackets = junk; NoiseCount = noise; }
	}
	internal static readonly Obfuscation[] Obfuscations =
	{
		new("balanced", "متعادل", "بسته‌های جعلی، به اندازه — پیش‌فرض MLM", 2, 5),
		new("off", "خاموش", "بدون بستهٔ اضافه؛ سریع‌ترین", 0, 0),
		new("light", "سبک", "کمترین سربار", 1, 2),
		new("aggressive", "تهاجمی", "برای شبکه‌های سخت‌گیر (GFW)", 6, 10),
	};
	internal const string DefaultObfuscation = "aggressive";
	internal static Obfuscation Obf(string id) => Obfuscations.FirstOrDefault(o => o.Id == id) ?? Obfuscations.First(o => o.Id == DefaultObfuscation);
	/// <summary>Retry order when «تلاش خودکار با پروفایل‌های دیگر» is on: chosen first, then the rest strongest-first.</summary>
	internal static string[] RetryOrder(string chosen, bool retry) =>
		!retry ? new[] { Obf(chosen).Id }
		: new[] { Obf(chosen).Id }.Concat(new[] { "aggressive", "balanced", "light", "off" }.Where(x => x != Obf(chosen).Id)).ToArray();

	internal static bool FragmentFor(string id) => Obf(id).Id != "off";
	// Keepalive: default jitter 8-12 s (mean 10). Manual fixed seconds include 1.
	internal const int JitterMinSec = 8, JitterMaxSec = 12, DefaultFixedSec = 10;
	internal static int ClampFixed(int sec) => Math.Max(1, Math.Min(3600, sec));
	/// <summary>One randomized keepalive interval in [8,12] seconds (uniform, mean 10). rng.NextDouble in [0,1).</summary>
	internal static bool ValidRange(int from, int to) => from >= 1 && to <= 3600 && from <= to;
	internal static (int From, int To) NormalizeRange(int from, int to)
	{ from = ClampFixed(from); to = ClampFixed(to); return from <= to ? (from, to) : (to, from); }
	/// <summary>Random interval between «از» and «تا» seconds; equal = fixed interval.</summary>
	internal static double JitterSeconds(Func<double> rng, int from = JitterMinSec, int to = JitterMaxSec)
	{
		var (f, t) = NormalizeRange(from, to);
		if (f == t) return f;
		double r = rng == null ? 0.5 : Math.Max(0, Math.Min(0.999999, rng()));
		return f + r * (t - f);
	}
	/// <summary>Fixed value handed to engines that only accept PersistentKeepalive: the jitter floor,
	/// so the NAT mapping is never left longer than the jitter range; app probe jitter breaks regularity.</summary>
	internal static int EngineFixedSeconds(bool enabled, int from, int to) =>
		!enabled ? 0 : NormalizeRange(from, to).From; // floor: NAT never left longer than «از»
	/// <summary>App-level watchdog probe interval (ms) with the same jitter idea around the base interval.</summary>
	internal static int ProbeIntervalMs(int baseMs, bool jitter, Func<double> rng) =>
		!jitter ? baseMs : Math.Max(500, (int)Math.Round(baseMs * (0.8 + 0.4 * Math.Max(0, Math.Min(0.999999, rng == null ? 0.5 : rng())))));
}
