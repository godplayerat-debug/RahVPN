using System;
using System.Collections.Generic;
using System.Linq;

namespace Rah;

/// <summary>
/// «کانفیگ رایگان هوشمند» (Mode.SmartAi): a clean, empty IP suitable for AI services, picked from the free-config hub with the
/// site's own AI lists first — «meta» (AI/Meta) &gt; «google» &gt; «secure» &gt; «verified» (weighted sampling, score
/// bonus, and failover stays inside meta/google before falling back). The AI advantage is the manual-settings
/// default (smartai.priority=ai), not a lock: «free» gives the Auto/Foreign head start to «کانفیگ رایگان»
/// instead, and «none» removes the AI advantage entirely (equal sampling, no source bonus, no AI-first
/// failover, no head start). Pure logic: AI-probe classification from an
/// HTTP status + body, the clean-IP score and the failover order. The probe itself (HTTPS through the engine SOCKS)
/// lives in Engines/RaceProbe; the staged validation (handshake → real request + exit country → download) is the
/// existing FreeConfigScan, unchanged.
/// </summary>
internal static class SmartAiPlan
{
	/// <summary>SOCKS port of the SmartAi engine xray (10890 = Free; both race in Auto, so they must not collide).</summary>
	internal const int Port = 10896;
	/// <summary>First SOCKS port of the SmartAi stage-2 scan xray (Free uses 46100).</summary>
	internal const int ScanBasePort = 46200;
	/// <summary>Hub lists of the method, best first. free.list is ignored here: the AI lists always lead.</summary>
	internal static readonly string[] AiLists = { "meta", "google", "secure", "verified" };
	/// <summary>Sampling weights of AiLists (meta 4 : google 3 : secure 2 : verified 1 per round).</summary>
	internal static readonly int[] AiWeights = { 4, 3, 2, 1 };
	/// <summary>How many ranked candidates the failover may rotate through (head + backups) before giving up.</summary>
	internal const int MaxAttempts = 8;
	/// <summary>Manual-settings key of the priority choice (methods.txt / Android prefs, same key).</summary>
	internal const string PriorityKey = "smartai.priority";
	/// <summary>Priority ids: ai = «کانفیگ رایگان هوشمند» first (default), free = «کانفیگ رایگان» gets the
	/// Auto/Foreign head start instead, none = no AI advantage anywhere.</summary>
	internal const string PriorityAi = "ai", PriorityFree = "free", PriorityNone = "none";
	/// <summary>Saved priority → a known id; anything unknown/missing is the AI default.</summary>
	internal static string NormalizePriority(string priority) => (priority ?? "").Trim().ToLowerInvariant() switch
	{
		PriorityFree => PriorityFree,
		PriorityNone => PriorityNone,
		_ => PriorityAi,
	};
	/// <summary>Does «کانفیگ رایگان هوشمند» keep its advantage (source priority + Auto/Foreign head start)?</summary>
	internal static bool AiAdvantage(string priority) => NormalizePriority(priority) == PriorityAi;

	/// <summary>Is this source one of the site's AI lists (meta/google)? Failover exhausts these before secure/verified/other.</summary>
	internal static bool IsAiSource(string source) => source == "meta" || source == "google";
	/// <summary>Score bonus of a source: meta &gt; google &gt; secure &gt; verified &gt; anything else.
	/// priority=none removes the bonus entirely (no AI advantage).</summary>
	internal static int SourceBonus(string source, string priority = PriorityAi)
		=> NormalizePriority(priority) == PriorityNone ? 0 : source switch
	{
		"meta" => 400,
		"google" => 300,
		"secure" => 150,
		"verified" => 75,
		_ => 0,
	};
	/// <summary>Sampling weight of a source (0 = not an AI-method source; priority=none = equal weights).</summary>
	internal static int SourceWeight(string source, string priority = PriorityAi)
	{
		int i = Array.IndexOf(AiLists, source ?? "");
		if (i < 0) return 0;
		return NormalizePriority(priority) == PriorityNone ? 1 : AiWeights[i];
	}

	/// <summary>What an AI endpoint answered through this exit IP.</summary>
	internal enum AiClass { Ok, Unknown, Waitlist, Captcha, Geo, Blocked }
	/// <summary>Failover rank of a class (lower = try earlier): proven-ok, then unprobed, then soft refusals, then hard ones.</summary>
	internal static int ClassRank(AiClass c) => c switch
	{
		AiClass.Ok => 0,
		AiClass.Unknown => 1,
		AiClass.Waitlist => 2,
		AiClass.Captcha => 3,
		AiClass.Geo => 4,
		_ => 5, // Blocked
	};
	/// <summary>Persian label of a class for the log.</summary>
	internal static string ClassText(AiClass c) => c switch
	{
		AiClass.Ok => "AI سالم",
		AiClass.Waitlist => "AI در صف انتظار",
		AiClass.Captcha => "AI کپچا خواست",
		AiClass.Geo => "AI برای این کشور بسته است",
		AiClass.Blocked => "AI این IP را بست",
		_ => "AI نامشخص",
	};
	/// <summary>A class that means «rotate to the next ranked backup» (captcha / geo / blocked).</summary>
	internal static bool ShouldRotate(AiClass c) => c == AiClass.Captcha || c == AiClass.Geo || c == AiClass.Blocked;

	/// <summary>AI endpoints probed through the picked exit (name, host, path). Public home pages only — no account, no API.</summary>
	internal static readonly (string Name, string Host, string Path)[] Endpoints =
	{
		("Muse", "muse.ai", "/"),
		("ChatGPT", "chatgpt.com", "/"),
		("Claude", "claude.ai", "/"),
		("Gemini", "gemini.google.com", "/"),
	};

	static bool Has(string body, params string[] markers)
		=> body != null && markers.Any(m => body.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0);

	/// <summary>
	/// Classify one AI probe answer. Geo/captcha markers win over the status (a 200 «not available in your country»
	/// page is still geo); weak captcha words (a captcha script on a normal page) count only on a non-2xx/3xx answer;
	/// 403/429/451 without markers = blocked; a probe that never answered (status 0, 5xx) is Unknown, never a verdict
	/// on the IP.
	/// </summary>
	internal static AiClass Classify(int status, string body)
	{
		if (Has(body, "not available in your country", "not available in your region", "unsupported_country",
				"unsupported country", "country is not supported", "region is not supported",
				"service is not available in your", "not available in your location", "geographic restriction"))
			return AiClass.Geo;
		if (Has(body, "verify you are human", "are you a robot", "unusual traffic", "automated queries",
				"complete the security check", "checking your browser", "just a moment"))
			return AiClass.Captcha;
		if (status >= 200 && status < 400)
		{
			if (Has(body, "join the waitlist", "join waitlist", "you are on the waitlist", "on the waitlist"))
				return AiClass.Waitlist;
			return AiClass.Ok;
		}
		if (Has(body, "captcha", "turnstile", "hcaptcha", "recaptcha", "challenge-platform", "cf-chl"))
			return AiClass.Captcha;
		if (Has(body, "join the waitlist", "join waitlist", "waitlist")) return AiClass.Waitlist;
		if (status == 403 || status == 429 || status == 451 || Has(body, "access denied", "you have been blocked", "request blocked"))
			return AiClass.Blocked;
		return AiClass.Unknown;
	}
	/// <summary>Several endpoints through one exit: a hard refusal anywhere is the verdict (that service is unusable
	/// from this IP); else one Ok is enough; else the softest known answer.</summary>
	internal static AiClass Aggregate(IEnumerable<AiClass> classes)
	{
		var l = (classes ?? Enumerable.Empty<AiClass>()).ToList();
		if (l.Count == 0) return AiClass.Unknown;
		var hard = l.Where(ShouldRotate).OrderBy(ClassRank).ToList();
		if (hard.Count > 0) return hard[0];
		if (l.Contains(AiClass.Ok)) return AiClass.Ok;
		return l.OrderBy(ClassRank).First();
	}

	/// <summary>Exit-country tier for AI services: 2 = broadly supported, 1 = other foreign, 0 = Iran/unknown.</summary>
	internal static int CountryTier(string loc)
	{
		loc = (loc ?? "").Trim().ToUpperInvariant();
		if (loc.Length != 2 || loc == "IR" || loc == "XX" || loc == "T1") return 0;
		return new[] { "US", "GB", "DE", "NL", "CA", "FR", "CH", "SE", "NO", "DK", "FI", "IE", "AU", "NZ", "JP", "SG", "KR", "ES", "IT", "BE", "AT", "LU" }
			.Contains(loc) ? 2 : 1;
	}
	/// <summary>Protocol bonus: TLS-fronted vless/trojan look most like ordinary HTTPS; vmess next; shadowsocks last.</summary>
	internal static int ProtocolBonus(string proto) => proto switch
	{
		"vless" or "trojan" => 50,
		"vmess" => 25,
		_ => 0,
	};
	/// <summary>
	/// Clean-IP score (higher = cleaner/better): AI verdict first (ok +1000, captcha/geo/blocked heavily negative),
	/// then the source bonus (meta &gt; google &gt; secure &gt; verified), exit-country tier, protocol and the success
	/// history, minus latency (capped) and a slow/failed download. downloadScore is FreeConfig.Score's download part
	/// (ms-like, lower better; 0 = unmeasured).
	/// </summary>
	internal static int CleanScore(string source, string loc, string proto, int delayMs, int historyBonus, AiClass ai, double downloadScore = 0, string priority = PriorityAi)
	{
		int aiScore = ai switch
		{
			AiClass.Ok => 1000,
			AiClass.Waitlist => -200,
			AiClass.Captcha => -800,
			AiClass.Geo or AiClass.Blocked => -1200,
			_ => 0, // Unknown: no verdict yet
		};
		int latency = delayMs > 0 ? Math.Min(delayMs, 2000) / 10 : 200;
		int dl = downloadScore > 0 ? (int)Math.Min(6000, downloadScore) / 20 : 0;
		return aiScore + SourceBonus(source, priority) + CountryTier(loc) * 100 + ProtocolBonus(proto)
			+ Math.Max(0, Math.Min(300, historyBonus)) - latency - dl;
	}
	/// <summary>One honest log line for a ranked candidate: score + why.</summary>
	internal static string Reason(string source, string loc, string proto, int score, AiClass ai)
		=> $"امتیاز IP تمیز {score} (منبع {(string.IsNullOrEmpty(source) ? "?" : source)} • خروجی {(string.IsNullOrEmpty(loc) ? "?" : loc)} • {proto} • {ClassText(ai)})";

	/// <summary>One ranked candidate with everything the failover order needs.</summary>
	internal sealed class Cand
	{
		internal FreeConfig.Link Link; internal string Loc; internal int Score; internal AiClass Ai = AiClass.Unknown;
		internal string Source => Link?.Source ?? "";
	}
	/// <summary>
	/// Failover order: the site's AI lists (meta/google) first — a blocked meta rotates to the next meta/google, not
	/// to secure/verified — then by AI verdict, then by clean-IP score. Stable for equal keys.
	/// </summary>
	internal static List<Cand> FailoverOrder(IEnumerable<Cand> cands, string priority = PriorityAi)
		=> (cands ?? Enumerable.Empty<Cand>())
			.Select((c, i) => (c, i))
			.OrderBy(x => NormalizePriority(priority) != PriorityNone && IsAiSource(x.c.Source) ? 0 : 1)
			.ThenBy(x => ClassRank(x.c.Ai))
			.ThenByDescending(x => x.c.Score)
			.ThenBy(x => x.i)
			.Select(x => x.c).ToList();
}
