using System;
using System.Collections.Generic;
using System.Linq;

namespace Rah;

/// <summary>
/// 0.12.0-nat64gw (user request 2026-12-21): «دروازهٔ NAT64» — a per-mode choice of the public NAT64 gateway's COUNTRY for every method that
/// can leave through NAT64 (Non-Iranian exit, WireGuard, MASQUE, Outline, Direct with its NAT64/Psiphon branches, Hybrid's WARP and
/// upstream). Default «خودکار (سریع‌ترین)» = the behaviour before (all gateways race, the fastest wins — which from Iran was always Finland).
/// A chosen country runs that country's gateways first; when all of them fail (or sit out) the method falls back to Auto and says so in the
/// log — never silently. NAT64 is a public server of someone else: never labelled «مستقیم».
/// Field data (PC, Iran, 2026-12-21 09:53-10:08, build 2b0ce7c): WARP/MASQUE over the nat64.net de and uk gateways answered 0 of 13-14
/// endpoints in every run, only fi worked → the WARP/MASQUE pool now has the other operators of Methods.Nat64Book too (more than one per
/// country), and a gateway that answered 0 in a scan on this network sits out the races for <see cref="SitOut.CooldownSec"/> (per family:
/// WireGuard / MASQUE, keyed like the scan keys «wg-nat64-&lt;id&gt;» / «masque-nat64-&lt;id&gt;»).
/// Pure logic (no WinForms, no disk) so tools/nat64test can check it.
/// </summary>
internal static class Nat64Plan
{
	internal const string Auto = "auto";

	/// <summary>Countries in picker order (code → Persian name). Only those that exist in a method's gateway list are offered.</summary>
	internal static readonly (string Cc, string Name)[] Countries = { ("de", "آلمان"), ("fi", "فنلاند"), ("uk", "انگلستان"), ("us", "آمریکا") };

	/// <summary>
	/// WARP / MASQUE over NAT64 gateways (RFC 6052 /96 prefixes). Id = scan key / method name suffix («wg-nat64-de2»), country = id without
	/// trailing digits. The first three are the pool before 0.12.0-nat64gw (same ids, so caches stay valid); the rest are the other operators
	/// of Methods.Nat64Book (rah-outline's book) so each country has more than one operator.
	/// </summary>
	internal static readonly (string Id, string Prefix, string Operator)[] Pool =
	{
		("de", "2a01:4f8:c2c:123f:64::", "nat64.net، Hetzner نورنبرگ"),
		("fi", "2a01:4f9:c010:3f02:64::", "nat64.net، Hetzner هلسینکی"),
		("uk", "2a00:1098:2b::", "nat64.net، Mythic Beasts لندن"),
		("de2", "2001:67c:2960:6464::", "level66، آلمان"),
		("fi2", "2001:67c:2b0:db32:0:1::", "Trex، تامپره"),
		("uk2", "2a00:1098:2c:1::", "nat64.net، Mythic Beasts"),
		("us", "2602:fc59:b0:64::", "ZTVI، فرمونت"),
	};

	/// <summary>Country of a gateway id or rah-outline book name: «de2» → de, «nat64net-uk2» → uk, «level66-de» → de.</summary>
	internal static string CountryOf(string id)
	{
		if (string.IsNullOrEmpty(id)) return null;
		var s = id.Substring(id.LastIndexOf('-') + 1).ToLowerInvariant();
		return s.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
	}
	internal static string CountryName(string cc) => Countries.FirstOrDefault(c => c.Cc == cc).Name ?? cc;

	/// <summary>Countries that actually exist in a gateway list, in picker order.</summary>
	internal static string[] CountriesIn(IEnumerable<string> gatewayIds)
	{
		var have = new HashSet<string>((gatewayIds ?? Enumerable.Empty<string>()).Select(CountryOf));
		return Countries.Where(c => have.Contains(c.Cc)).Select(c => c.Cc).ToArray();
	}

	/// <summary>Modes that leave through NAT64 somewhere (never Auto: unchanged; never Psiphon: no NAT64 path).</summary>
	internal static bool Offered(Mode m) => m is Mode.Foreign or Mode.WireGuard or Mode.Masque or Mode.Outline or Mode.Direct or Mode.Hybrid;
	/// <summary>Settings key of the choice for mode m (methods.txt «nat64.&lt;mode&gt;»), null when not offered.</summary>
	internal static string Key(Mode m) => Offered(m) ? "nat64." + m.ToString().ToLowerInvariant() : null;
	internal static readonly string[] Keys = Enum.GetValues(typeof(Mode)).Cast<Mode>().Where(Offered).Select(Key).ToArray();

	/// <summary>Gateway ids a mode can use: WARP/MASQUE pool, rah-outline's book (Outline/Direct), or both (Hybrid: WARP + upstream).</summary>
	internal static IEnumerable<string> GatewaysOf(Mode m, IEnumerable<string> bookNames)
		=> m is Mode.Outline or Mode.Direct ? bookNames
			: m == Mode.Hybrid ? Pool.Select(p => p.Id).Concat(bookNames ?? Enumerable.Empty<string>())
			: m is Mode.Foreign or Mode.WireGuard or Mode.Masque ? Pool.Select(p => p.Id) : Enumerable.Empty<string>();

	/// <summary>Picker options: Auto first (default), then the countries this mode's gateways really cover.</summary>
	/// <remarks>(id, title, description, short) — Methods.Nat64Gateways turns them into combo options (no WinForms / Opt dependency here).</remarks>
	internal static (string Id, string Title, string Desc, string Short)[] Options(IEnumerable<string> countries) =>
		new[] { (Auto, "خودکار (سریع‌ترین)", "همهٔ دروازه‌های عمومی NAT64 با هم؛ سریع‌ترین می‌ماند (مثل قبل)", "همهٔ دروازه‌ها؛ سریع‌ترین") }
			.Concat(countries.Select(cc => (cc, CountryName(cc), $"خروج از دروازه‌های عمومی NAT64 {CountryName(cc)} (مستقیم نیست)؛ اگر هیچ‌کدام جواب نداد، خودکار و در لاگ گفته می‌شود",
				$"دروازه‌های {CountryName(cc)}؛ شکست → خودکار"))).ToArray();

	/// <summary>The country to honour: the saved choice if this mode's gateways cover it, else null (= Auto).</summary>
	internal static string Choice(string saved, IEnumerable<string> countries)
		=> !string.IsNullOrEmpty(saved) && saved != Auto && countries != null && countries.Contains(saved) ? saved : null;

	/// <summary>rah-outline flag of the choice (engine: chosen country first, the rest only when it fails, logged).</summary>
	internal static string RahArg(string cc) => string.IsNullOrEmpty(cc) ? "" : " -nat64-country " + cc;

	// ── WARP / MASQUE over NAT64 plan ──
	/// <summary>Start delay of the other countries' gateways when the chosen country has not connected (Auto fallback).</summary>
	internal const int FallbackSec = 20;

	/// <summary>SOCKS port of a WARP/MASQUE-over-NAT64 engine: WireGuard 10900+i, MASQUE 10920+i per pool gateway (10830.. would reach the Outline
	/// ports 10840+; port+10 stays clear of every other NAT64 engine).</summary>
	internal const int PortBase = 10900;
	internal static int PortOf(string id, bool wg)
	{
		int i = Array.FindIndex(Pool, p => p.Id == id);
		return i < 0 ? -1 : PortBase + i + (wg ? 0 : 20);
	}

	/// <summary>What one family (WireGuard or MASQUE) runs over NAT64 in this race.</summary>
	internal sealed class Pick
	{
		internal List<(string Cc, string Prefix)> Primary = new List<(string, string)>(), Fallback = new List<(string, string)>();
		/// <summary>The chosen country that is honoured (null = Auto).</summary>
		internal string Country;
		/// <summary>A country was chosen but none of its gateways can run → Auto.</summary>
		internal bool FellBack;
		/// <summary>Gateways left out because they answered 0 on this network (sit-out).</summary>
		internal List<string> SatOut = new List<string>();
		internal bool AllSatOut;
		internal IEnumerable<(string Cc, string Prefix)> All => Primary.Concat(Fallback);
	}

	/// <summary>
	/// Gateways of one family for this race: the pool minus the ones sitting out (all sitting out → all run, never nothing); with a country,
	/// that country's gateways first and the rest as the delayed Auto fallback; a country with no runnable gateway → Auto (FellBack).
	/// </summary>
	internal static Pick Choose(IList<(string Cc, string Prefix)> pool, ICollection<string> sitOutIds, string country)
	{
		var p = new Pick();
		var live = pool.Where(g => sitOutIds == null || !sitOutIds.Contains(g.Cc)).ToList();
		p.SatOut = pool.Where(g => !live.Contains(g)).Select(g => g.Cc).ToList();
		if (live.Count == 0) { live = pool.ToList(); p.AllSatOut = p.SatOut.Count > 0; p.SatOut.Clear(); }
		if (string.IsNullOrEmpty(country)) { p.Primary = live; return p; }
		var mine = live.Where(g => CountryOf(g.Cc) == country).ToList();
		if (mine.Count == 0) { p.Primary = live; p.FellBack = true; return p; }
		p.Country = country; p.Primary = mine; p.Fallback = live.Where(g => !mine.Contains(g)).ToList();
		return p;
	}

	/// <summary>Round robin over countries (first appearance order): «de, de2, fi, uk» → «de, fi, uk, de2» (Hybrid has three WARP slots).</summary>
	internal static List<(string Cc, string Prefix)> Spread(IEnumerable<(string Cc, string Prefix)> gws)
	{
		var groups = gws.GroupBy(g => CountryOf(g.Cc)).Select(g => g.ToList()).ToList();
		var l = new List<(string, string)>();
		for (int i = 0; groups.Any(g => i < g.Count); i++) foreach (var g in groups) if (i < g.Count) l.Add(g[i]);
		return l;
	}

	/// <summary>Sit-out ids of one family from the active sit-out keys («wg-nat64-de» → de for WireGuard).</summary>
	internal static HashSet<string> IdsOf(IEnumerable<string> keys, bool wg)
	{
		string pre = wg ? "wg-nat64-" : "masque-nat64-";
		return new HashSet<string>((keys ?? Enumerable.Empty<string>()).Where(k => k.StartsWith(pre)).Select(k => k.Substring(pre.Length)));
	}

	/// <summary>Log line of the delayed Auto fallback (shown when those engines start).</summary>
	internal static string FallbackNote(string country, bool wg)
		=> $"دروازهٔ NAT64 {CountryName(country)} ({(wg ? "WireGuard" : "MASQUE")}) در {FallbackSec} ثانیه وصل نشد → خودکار (سریع‌ترین): دروازه‌های دیگر هم امتحان می‌شوند";

	/// <summary>Plain log lines about this race's NAT64 plan (choice honoured / fell back / sit-out). Never «مستقیم».</summary>
	internal static List<string> Lines(string family, string chosen, Pick p)
	{
		var l = new List<string>();
		if (p == null) return l;
		if (p.SatOut.Count > 0)
			l.Add($"دروازه‌های NAT64 ({family}) که در اسکن این شبکه ۰ جواب دادند {SitOut.CooldownSec / 60:0} دقیقه کنارند: " + string.Join("، ", p.SatOut));
		if (p.AllSatOut) l.Add($"همهٔ دروازه‌های NAT64 ({family}) روی این شبکه ۰ جواب داده بودند → همه دوباره امتحان می‌شوند");
		if (!string.IsNullOrEmpty(chosen) && chosen != Auto)
			l.Add(p.FellBack
				? $"⚠ دروازهٔ NAT64 {CountryName(chosen)} ({family}): هیچ دروازهٔ {CountryName(chosen)} قابل اجرا نیست → خودکار (سریع‌ترین): " + string.Join("، ", p.Primary.Select(g => g.Cc))
				: $"دروازهٔ NAT64 ({family}): {CountryName(chosen)} — " + string.Join("، ", p.Primary.Select(g => g.Cc)) + (p.Fallback.Count > 0 ? $"؛ اگر تا {FallbackSec} ثانیه وصل نشد خودکار: " + string.Join("، ", p.Fallback.Select(g => g.Cc)) : ""));
		return l;
	}

	/// <summary>Log/notice when rah-outline fell back from the chosen country (stats n64fb=1) to the fastest other gateway.</summary>
	internal static string EngineFallbackLine(string country, string gw)
		=> $"دروازهٔ NAT64 {CountryName(country)} جواب نداد → خودکار (سریع‌ترین): {gw} (NAT64 عمومی؛ مستقیم نیست)";

	/// <summary>
	/// 0.12.0-nat64gw: a gateway whose scan answered 0 on this network sits out the next races of its family for CooldownSec (same rule as
	/// the E203 / route-cut sit-out: per network, unknown uplink = same network; all out → all run, see Choose). Any answer ends it.
	/// </summary>
	internal sealed class SitOut
	{
		internal const double CooldownSec = 600;
		internal static readonly SitOut Shared = new SitOut();
		readonly Dictionary<string, (TimeSpan At, string Uplink)> outs = new Dictionary<string, (TimeSpan, string)>();
		readonly object gate = new object();

		/// <summary>Scan result of key («wg-nat64-de» / «masque-nat64-de2»): scanned endpoints and how many answered. Returns true when it now sits out.</summary>
		internal bool Report(string key, int scanned, int answered, string uplink, TimeSpan now)
		{
			if (string.IsNullOrEmpty(key) || !key.Contains("nat64-")) return false;
			lock (gate)
			{
				if (answered > 0) { outs.Remove(key); return false; }
				if (scanned <= 0) return false;
				outs[key] = (now, uplink); return true;
			}
		}
		internal HashSet<string> Active(string uplink, TimeSpan now)
		{
			var r = new HashSet<string>();
			lock (gate)
			{
				foreach (var k in outs.Where(kv => now - kv.Value.At >= TimeSpan.FromSeconds(CooldownSec)).Select(kv => kv.Key).ToList()) outs.Remove(k);
				foreach (var kv in outs) if (kv.Value.Uplink == null || uplink == null || kv.Value.Uplink == uplink) r.Add(kv.Key);
			}
			return r;
		}
		internal void Clear() { lock (gate) outs.Clear(); }
	}
}
