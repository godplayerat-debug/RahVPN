using System;
using System.Collections.Generic;
using System.Linq;

namespace Rah;

/// <summary>One candidate free exit for «clean exit» scoring (pure data; the caller fills it from probes/settings).</summary>
internal sealed class ExitCandidate
{
	internal string Id;            // stable identity of this exit (server/config id); may be empty (method+country then identify it)
	internal string Method;        // method id («fenix», «tor», «free», «wireguard», …), free text, case-insensitive
	internal string Country;       // exit country code («DE»); empty/invalid = unknown (not verified non-IR)
	internal int LatencyMs;        // measured round trip; ≤0 = not measured
	internal bool CaptchaFlagged;  // a site showed a captcha / block page on this exit
	internal long FlaggedAtUnix;   // when it was flagged (unix seconds); 0 = unknown (flag never expires on its own)
	internal long LastUsedUnix;    // last time this exit carried traffic (unix seconds); 0 = never
	internal int QuotaLeftPct;     // remaining quota 0–100; &lt;0 = unknown / no quota

	internal ExitCandidate(string id, string method, string country, int latencyMs, bool captchaFlagged,
		long lastUsedUnix, int quotaLeftPct, long flaggedAtUnix = 0)
	{
		Id = id; Method = method; Country = country; LatencyMs = latencyMs; CaptchaFlagged = captchaFlagged;
		LastUsedUnix = lastUsedUnix; QuotaLeftPct = quotaLeftPct; FlaggedAtUnix = flaggedAtUnix;
	}
}

/// <summary>Per-site stickiness verdict (see CleanExitPlan.Stick).</summary>
internal enum StickDecision { Keep, PickNew, RotateCaptcha, RotateDead, RotateQuota, RotateIran }

/// <summary>
/// «Clean exit» scoring for the free methods (pure logic, no WinForms/IO, deterministic for a given «now»):
/// Rank() orders candidate exits preferring a verified non-IR exit, then not captcha-flagged, then low latency,
/// remaining quota and freshness. Tiers dominate every within-tier bonus, so a fast flagged exit never beats a
/// slower clean one and an IR exit is always last (kept in the list only as a last resort):
///   1 known non-IR, clean   2 unknown country, clean   3 known non-IR, captcha-flagged
///   4 unknown+flagged, or quota exhausted (0%)          5 IR (any state)
/// Within a tier: latency ≤50 ms → 400, ≥2000 ms → 0 (unmeasured → 120, i.e. worse than a measured slow-ish exit
/// but better than a measured ≥~1400 ms one); quota → up to 300 (unknown → 120, like 40%); not used for 24 h (or
/// never) → 100 freshness, just used → 0 (spreads load/captcha risk over exits); a small method bonus (≤50) for
/// exits that are usually cleaner (Mozilla/Fastly, MASQUE/WireGuard) over shared ones (free configs, Tor).
/// A captcha flag expires after FlaggedCooldownSec when its time is known (then a small probation penalty applies);
/// with no flag time it never expires. Stick() keeps a site on its current exit for the whole session — changing
/// IP mid-session breaks logins and invites captchas — unless that exit is flagged, dead, out of quota or IR;
/// latency alone never rotates a live session. Rotate() picks the best other exit after a flag/death.
/// </summary>
internal static class CleanExitPlan
{
	internal const long FlaggedCooldownSec = 6 * 3600;   // a captcha flag with a known time cools down after 6 h
	internal const long FreshWindowSec = 24 * 3600;      // freshness bonus is full after a day unused

	/// <summary>Exit country code, upper-cased; null when unknown/invalid.</summary>
	internal static string CountryOf(ExitCandidate c) => c == null ? null : DiagPlan.Country(c.Country);
	internal static bool IsIran(ExitCandidate c) => CountryOf(c) == "IR";
	/// <summary>Verified non-IR exit (country known and not IR).</summary>
	internal static bool IsForeign(ExitCandidate c) { string cc = CountryOf(c); return cc != null && cc != "IR"; }
	internal static bool QuotaExhausted(ExitCandidate c) => c != null && c.QuotaLeftPct == 0;

	/// <summary>Flagged right now: flagged, and either no flag time is known or the cooldown has not passed yet.</summary>
	internal static bool FlaggedNow(ExitCandidate c, long nowUnix)
	{
		if (c == null || !c.CaptchaFlagged) return false;
		if (c.FlaggedAtUnix <= 0 || nowUnix <= 0) return true;
		return nowUnix - c.FlaggedAtUnix < FlaggedCooldownSec;
	}

	/// <summary>Usable as an automatic clean pick: verified non-IR, not flagged, quota not exhausted.</summary>
	internal static bool Eligible(ExitCandidate c, long nowUnix)
		=> IsForeign(c) && !FlaggedNow(c, nowUnix) && !QuotaExhausted(c);

	/// <summary>Ranking tier 1 (best) … 5 (IR, last resort). Null candidate → 5.</summary>
	internal static int Tier(ExitCandidate c, long nowUnix)
	{
		if (c == null || IsIran(c)) return 5;
		int t = IsForeign(c) ? (FlaggedNow(c, nowUnix) ? 3 : 1) : (FlaggedNow(c, nowUnix) ? 4 : 2);
		if (QuotaExhausted(c) && t < 4) t = 4;
		return t;
	}

	/// <summary>Small method bonus (0–50): dedicated/cleaner exits over heavily shared ones. Unknown method → 0.</summary>
	internal static int MethodBonus(string method)
	{
		switch ((method ?? "").Trim().ToLowerInvariant())
		{
			case "fenix": case "mozilla": return 50;
			case "masque": return 40;
			case "wireguard": case "wg": case "warp": return 35;
			case "psiphon": return 25;
			case "outline": return 20;
			case "hybrid": return 15;
			case "free": return 5;
			case "tor": return 0;
			case "direct": return -50;   // the user's own (Iranian) address — never a clean exit
			default: return 0;
		}
	}

	/// <summary>
	/// Deterministic score (higher = better). Tier gaps (100000) exceed the whole within-tier range (≤850), so
	/// Score order always agrees with Tier order. Null candidate → int.MinValue/2.
	/// </summary>
	internal static int Score(ExitCandidate c, long nowUnix)
	{
		if (c == null) return int.MinValue / 2;
		int latency = c.LatencyMs <= 0 ? 120
			: c.LatencyMs <= 50 ? 400
			: c.LatencyMs >= 2000 ? 0
			: 400 - (c.LatencyMs - 50) * 400 / 1950;
		int quota = c.QuotaLeftPct < 0 ? 120 : Math.Min(100, c.QuotaLeftPct) * 300 / 100;
		int fresh;
		if (c.LastUsedUnix <= 0) fresh = 100;
		else if (nowUnix <= 0) fresh = 50;
		else
		{
			long age = nowUnix - c.LastUsedUnix;
			fresh = age <= 0 ? 0 : age >= FreshWindowSec ? 100 : (int)(age * 100 / FreshWindowSec);
		}
		int probation = c.CaptchaFlagged && !FlaggedNow(c, nowUnix) ? -30 : 0;   // flag cooled down: usable, watched
		return (6 - Tier(c, nowUnix)) * 100000 + latency + quota + fresh + MethodBonus(c.Method) + probation;
	}

	/// <summary>
	/// Candidates best-first. Nulls are dropped; ties break deterministically (latency, country, method, id), so
	/// the same set in any input order ranks the same. Null input → empty list. The input list is not modified.
	/// </summary>
	internal static List<ExitCandidate> Rank(IEnumerable<ExitCandidate> candidates, long nowUnix)
	{
		if (candidates == null) return new List<ExitCandidate>();
		return candidates.Where(c => c != null)
			.OrderByDescending(c => Score(c, nowUnix))
			.ThenBy(c => c.LatencyMs <= 0 ? int.MaxValue : c.LatencyMs)
			.ThenBy(c => CountryOf(c) ?? "~~", StringComparer.Ordinal)
			.ThenBy(c => (c.Method ?? "").ToLowerInvariant(), StringComparer.Ordinal)
			.ThenBy(c => c.Id ?? "", StringComparer.Ordinal)
			.ToList();
	}

	/// <summary>Best candidate, or null when there is none. With requireEligible, only an Eligible() exit qualifies.</summary>
	internal static ExitCandidate Pick(IEnumerable<ExitCandidate> candidates, long nowUnix, bool requireEligible = false)
	{
		var ranked = Rank(candidates, nowUnix);
		return requireEligible ? ranked.FirstOrDefault(c => Eligible(c, nowUnix)) : ranked.FirstOrDefault();
	}

	/// <summary>Same exit? By id when both have one, else by method+country (case-insensitive).</summary>
	internal static bool SameExit(ExitCandidate a, ExitCandidate b)
	{
		if (a == null || b == null) return false;
		if (!string.IsNullOrEmpty(a.Id) && !string.IsNullOrEmpty(b.Id))
			return string.Equals(a.Id, b.Id, StringComparison.Ordinal);
		return string.Equals((a.Method ?? "").Trim(), (b.Method ?? "").Trim(), StringComparison.OrdinalIgnoreCase)
			&& string.Equals(CountryOf(a) ?? "", CountryOf(b) ?? "", StringComparison.Ordinal);
	}

	/// <summary>
	/// The exit to rotate to when <paramref name="current"/> is flagged/dead: the best eligible other exit; when no
	/// eligible alternative exists, the best other exit anyway (a flagged exit beats no connection); null when
	/// current is the only candidate. With no current exit this is just Pick().
	/// </summary>
	internal static ExitCandidate Rotate(IEnumerable<ExitCandidate> candidates, ExitCandidate current, long nowUnix)
	{
		var others = Rank(candidates, nowUnix).Where(c => !SameExit(c, current)).ToList();
		return others.FirstOrDefault(c => Eligible(c, nowUnix)) ?? others.FirstOrDefault();
	}

	/// <summary>
	/// Stickiness key of a site: its host, lower-cased, «www.» and port/path/scheme stripped
	/// («https://www.Example.com:8443/login» → «example.com»); other subdomains stay distinct. Null when the input
	/// names no site (empty, free text, a bare word that is not a host).
	/// </summary>
	internal static string SiteKey(string site)
	{
		if (string.IsNullOrWhiteSpace(site)) return null;
		string s = site.Trim();
		if (s.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0) return null;
		if (!s.Contains("://")) s = "https://" + s;
		if (!Uri.TryCreate(s, UriKind.Absolute, out Uri u) || string.IsNullOrEmpty(u.Host)) return null;
		string host = u.Host.TrimEnd('.').ToLowerInvariant();
		if (host.StartsWith("www.")) host = host.Substring(4);
		if (host.Length == 0 || (host.IndexOf('.') < 0 && host != "localhost")) return null;
		return host;
	}

	/// <summary>
	/// Keep this site's session on its current exit? Keep unless the exit is dead, IR, captcha-flagged now, or out
	/// of quota (checked in that order); an unknown-country exit already carrying the session is kept (rotating
	/// mid-session is worse). No site / no current exit → PickNew. Latency is deliberately not an input.
	/// </summary>
	internal static StickDecision Stick(string site, ExitCandidate current, bool alive, long nowUnix)
	{
		if (SiteKey(site) == null || current == null) return StickDecision.PickNew;
		if (!alive) return StickDecision.RotateDead;
		if (IsIran(current)) return StickDecision.RotateIran;
		if (FlaggedNow(current, nowUnix)) return StickDecision.RotateCaptcha;
		if (QuotaExhausted(current)) return StickDecision.RotateQuota;
		return StickDecision.Keep;
	}

	internal static bool ShouldKeep(string site, ExitCandidate current, bool alive, long nowUnix)
		=> Stick(site, current, alive, nowUnix) == StickDecision.Keep;

	/// <summary>Persian reason for a stickiness verdict (for the log/UI).</summary>
	internal static string ReasonFa(StickDecision d)
	{
		switch (d)
		{
			case StickDecision.Keep: return "همان خروجی برای این سایت می‌ماند";
			case StickDecision.PickNew: return "برای این سایت خروجی تازه انتخاب می‌شود";
			case StickDecision.RotateCaptcha: return "این خروجی کپچا گرفته؛ خروجی عوض می‌شود";
			case StickDecision.RotateDead: return "این خروجی از کار افتاده؛ خروجی عوض می‌شود";
			case StickDecision.RotateQuota: return "سهمیهٔ این خروجی تمام شده؛ خروجی عوض می‌شود";
			case StickDecision.RotateIran: return "خروجی ایران است؛ خروجی عوض می‌شود";
			default: return DiagPlan.UnknownFa;
		}
	}

	/// <summary>Short Persian explanation of a candidate's standing (for the log/UI). Null → «نامشخص».</summary>
	internal static string ExplainFa(ExitCandidate c, long nowUnix)
	{
		if (c == null) return DiagPlan.UnknownFa;
		var parts = new List<string>();
		string cc = CountryOf(c);
		parts.Add(cc == null ? "کشور خروجی نامشخص است" : cc == "IR" ? "خروجی ایران است" : "خروجی غیرایرانی (" + cc + ")");
		if (FlaggedNow(c, nowUnix)) parts.Add("کپچا گرفته است");
		else if (c.CaptchaFlagged) parts.Add("کپچای قبلی سرد شده است");
		parts.Add(c.LatencyMs <= 0 ? "تاخیر اندازه‌گیری نشده" : "تاخیر " + c.LatencyMs + " میلی‌ثانیه");
		if (c.QuotaLeftPct == 0) parts.Add("سهمیه تمام شده است");
		else if (c.QuotaLeftPct > 0) parts.Add("سهمیهٔ مانده " + Math.Min(100, c.QuotaLeftPct) + "٪");
		return string.Join("، ", parts);
	}
}
