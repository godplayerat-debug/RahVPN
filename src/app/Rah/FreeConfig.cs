using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Rah;

/// <summary>
/// 0.12.0-free-configs (owner's request 2026-12-21): manual method «کانفیگ رایگان» (Windows). Public per-country subscription lists of
/// 0xRadikal/Free-v2ray-Configs (folder Countries/, MIT — licenses/Free-v2ray-Configs-*) are fetched (raw GitHub, jsDelivr mirror,
/// disk cache), their vless / vmess / trojan / ss links become Xray outbounds, and a staged pick (FreeConfigScan) finds the best:
/// 1) TCP/TLS handshake on many at once, 2) a real HTTP request through Xray with an exit-country check, 3) a 256 KB download on the
/// top few. The best connects with 2–3 warm backups in the same xray (leastLoad balancer + observatory). Not in Auto; never «مستقیم»
/// (third-party servers). Pure logic (no disk, no network) so tools/freetest can check it.
/// </summary>
internal static class FreeConfig
{
	/// <summary>Error codes (Err uses these; kept here so tools/freetest needs no Errors.cs).</summary>
	internal const string FreeNoList = "E130", FreeNoneReached = "E131", FreeNoneWorked = "E132", FreeWrongExit = "E133";
	internal const string Repo = "0xRadikal/Free-v2ray-Configs", Branch = "main";
	/// <summary>Settings key (methods.txt) of the chosen country; empty = «خودکار».</summary>
	internal const string Key = "free.country";
	/// <summary>SOCKS port of the connection engine (xray). Free: 10880 = Tor, 10812-10866 taken.</summary>
	internal const int EnginePort = 10890;
	/// <summary>First SOCKS port of the stage-2 scan xray (one inbound per config).</summary>
	internal const int ScanBasePort = 46100;
	/// <summary>Warm backups next to the best in the connection engine.</summary>
	internal const int Backups = 3;
	/// <summary>Stage-1 pool cap (the US list has ~1400 configs) and handshakes in flight at once.</summary>
	internal const int PoolCap = 300, Stage1Parallel = 48;
	/// <summary>Exit-country check of stage 2: Cloudflare's trace through the config (loc=).</summary>
	internal const string ProbeHost = "www.cloudflare.com", ProbePath = "/cdn-cgi/trace";
	/// <summary>Engine balancer: observatory probe (alive / RTT of the best and its backups).</summary>
	internal const string ObserveUrl = "https://www.gstatic.com/generate_204", ObserveInterval = "60s";
	/// <summary>speed S1: xray policy for EVERY engine config (all builders reference this). Without it xray on
	/// Android ARM64 defaults bufferSize to 4 KB per request (UDP writes discarded when full) vs 512 KB on
	/// Windows — the Android speed cap; connIdle 600 (300 killed idle conns at 5 min), handshake 8 (4 killed
	/// slow setups on a loaded Iran link). Ends with a comma: insert right after the log object.</summary>
	internal const string XrayPolicy = "\"policy\":{\"levels\":{\"0\":{\"handshake\":8,\"connIdle\":600,\"uplinkOnly\":2,\"downlinkOnly\":5,\"bufferSize\":512}}},";
	/// <summary>A cached list younger than this is used at once (refreshed in the background); older → fetched first, cache on failure.</summary>
	internal static readonly TimeSpan CacheFresh = TimeSpan.FromMinutes(30);
	/// <summary>Success history: entries unseen this long are dropped; a success counts as «previously working» this long.</summary>
	internal static readonly TimeSpan HistoryKeep = TimeSpan.FromDays(30), HistoryRecent = TimeSpan.FromDays(7);

	/// <summary>Countries/ files of the source (code, file, Persian name), by config count. Iran is left out (no use as an exit).</summary>
	internal static readonly (string Code, string File, string Name)[] Countries =
	{
		("US", "United_States", "آمریکا"), ("GB", "United_Kingdom", "انگلستان"), ("DE", "Germany", "آلمان"), ("CA", "Canada", "کانادا"),
		("NL", "The_Netherlands", "هلند"), ("FR", "France", "فرانسه"), ("JP", "Japan", "ژاپن"), ("BE", "Belgium", "بلژیک"),
		("CH", "Switzerland", "سوئیس"), ("SG", "Singapore", "سنگاپور"), ("IT", "Italy", "ایتالیا"), ("SE", "Sweden", "سوئد"),
		("ES", "Spain", "اسپانیا"), ("HK", "Hong_Kong", "هنگ‌کنگ"), ("TR", "Turkey", "ترکیه"), ("AT", "Austria", "اتریش"),
		("KR", "South_Korea", "کرهٔ جنوبی"), ("PL", "Poland", "لهستان"), ("FI", "Finland", "فنلاند"), ("AU", "Australia", "استرالیا"),
		("KZ", "Kazakhstan", "قزاقستان"), ("IN", "India", "هند"), ("SK", "Slovakia", "اسلواکی"), ("LU", "Luxembourg", "لوکزامبورگ"),
		("LV", "Latvia", "لتونی"), ("TM", "Turkmenistan", "ترکمنستان"), ("MX", "Mexico", "مکزیک"), ("NP", "Nepal", "نپال"),
		("RO", "Romania", "رومانی"), ("BG", "Bulgaria", "بلغارستان"), ("IS", "Iceland", "ایسلند"), ("MD", "Moldova", "مولداوی"),
		("NO", "Norway", "نروژ"), ("TJ", "Tajikistan", "تاجیکستان"), ("AR", "Argentina", "آرژانتین"), ("BR", "Brazil", "برزیل"),
		("EG", "Egypt", "مصر"), ("NZ", "New_Zealand", "نیوزیلند"), ("UA", "Ukraine", "اوکراین"), ("ID", "Indonesia", "اندونزی"),
		("IE", "Ireland", "ایرلند"), ("IL", "Israel", "اسرائیل"), ("LT", "Lithuania", "لیتوانی"), ("TW", "Taiwan", "تایوان"),
		("ZA", "South_Africa", "آفریقای جنوبی"), ("PH", "Philippines", "فیلیپین"), ("PT", "Portugal", "پرتغال"), ("RS", "Serbia", "صربستان"),
		("CZ", "Czechia", "چک"), ("HR", "Croatia", "کرواسی"), ("HU", "Hungary", "مجارستان"), ("VN", "Vietnam", "ویتنام"),
		("CO", "Colombia", "کلمبیا"), ("DK", "Denmark", "دانمارک"), ("EE", "Estonia", "استونی"), ("NG", "Nigeria", "نیجریه"),
		("PE", "Peru", "پرو"), ("BY", "Belarus", "بلاروس"), ("KH", "Cambodia", "کامبوج"), ("LK", "Sri_Lanka", "سریلانکا"),
		("ME", "Montenegro", "مونته‌نگرو"), ("MY", "Malaysia", "مالزی"), ("AE", "United_Arab_Emirates", "امارات"), ("GR", "Greece", "یونان"),
		("MM", "Myanmar", "میانمار"), ("TH", "Thailand", "تایلند"),
	};
	/// <summary>
	/// «خودکار»: all 66 country lists of the source (batch 1, Android parity e2ec35d FreeConfigPlan.AUTO_CODES; was 8 near ones), sampled
	/// equally (Interleave, round-robin) so no country starves the PoolCap; any non-Iranian exit counts.
	/// </summary>
	internal static readonly string[] AutoCodes = Countries.Select(c => c.Code).ToArray();
	/// <summary>Connections per list host at once while «خودکار» fetches 66 lists (net48 default is 2 per host; Android fetches 12 at once).</summary>
	internal const int FetchParallel = 12;

	/// <summary>
	/// Equal sampling across country lists: round-robin (one from each list in list order, then the next round), duplicates dropped, at most
	/// cap. Before batch 1 the lists were concatenated and the first PoolCap taken, so the first big list took the whole pool and the last
	/// countries were never tested. Same as Android FreeConfigPlan.interleave.
	/// </summary>
	internal static List<Link> Interleave(IList<List<Link>> lists, int cap = PoolCap)
	{
		var r = new List<Link>();
		if (cap <= 0 || lists == null) return r;
		var seen = new HashSet<string>(); var seenHostPort = new HashSet<string>();
		// axis3: a cursor per list — a duplicate (key / host:port already taken by an earlier country) refills from the
		// same list in the same round instead of eating that country's round-robin slot
		var at = new int[lists.Count];
		while (r.Count < cap)
		{
			bool any = false;
			for (int i = 0; i < lists.Count; i++)
			{
				var l = lists[i]; if (l == null) continue;
				while (at[i] < l.Count)
				{
					any = true;
					var link = l[at[i]++];
					// Android parity: one server under several configs/names takes one pool slot (host:port dedupe)
					if (seen.Add(link.Key) && seenHostPort.Add(link.Host.ToLowerInvariant() + ":" + link.Port)) { r.Add(link); break; }
				}
				if (r.Count >= cap) return r;
			}
			if (!any) break;
		}
		return r;
	}

	/// <summary>Fetch size cap of one list body (TGParse mixed is ~2.5 MB base64; a bigger body is not a config list we scan).</summary>
	internal const int MaxListBytes = 3_000_000;
	internal static bool ListSizeOk(int bytes) => bytes > 0 && bytes <= MaxListBytes;

	/// <summary>
	/// Extra global sources for «خودکار» only (a chosen country keeps its own list): public subscription lists, plain or base64,
	/// vless/trojan/vmess/ss parsed, the rest skipped. Epodonios/v2ray-configs Sub1 (now Ebylavista/v2ray-configs, GPL-3.0,
	/// ~500 plain links) and Surfboardv2ray/TGParse splitted/mixed (base64, ~7.5k links, updated daily; no licence file —
	/// fetched at runtime like the country lists, never bundled). Raw GitHub first, jsDelivr mirror after (Iran filtering).
	/// </summary>
	internal static readonly (string Id, string[] Urls)[] GlobalSources =
	{
		("global-epodonios", new[] {
			"https://raw.githubusercontent.com/Ebylavista/v2ray-configs/main/Sub1.txt",
			"https://cdn.jsdelivr.net/gh/Ebylavista/v2ray-configs@main/Sub1.txt",
			"https://fastly.jsdelivr.net/gh/Ebylavista/v2ray-configs@main/Sub1.txt",
			"https://gcore.jsdelivr.net/gh/Ebylavista/v2ray-configs@main/Sub1.txt" }),
		("global-tgparse", new[] {
			"https://raw.githubusercontent.com/Surfboardv2ray/TGParse/main/splitted/mixed",
			"https://cdn.jsdelivr.net/gh/Surfboardv2ray/TGParse@main/splitted/mixed",
			"https://fastly.jsdelivr.net/gh/Surfboardv2ray/TGParse@main/splitted/mixed",
			"https://gcore.jsdelivr.net/gh/Surfboardv2ray/TGParse@main/splitted/mixed" }),
	};

	/// <summary>
	/// Pool weighting for «خودکار»: country lists keep 3/4 of the order, the global lists 1/4 (3 country : 1 global, round-robin
	/// inside each side, key + host:port dedupe across both). Global-only would flood the pool with untested-exit configs;
	/// country-only was the single-source failure this fixes. Either side fills the rest when the other runs out.
	/// </summary>
	internal static List<Link> MergeWeighted(IList<List<Link>> country, IList<List<Link>> global, int cap = PoolCap)
	{
		var a = Interleave(country, int.MaxValue); var b = Interleave(global, int.MaxValue);
		var r = new List<Link>(); var seen = new HashSet<string>(); var seenHostPort = new HashSet<string>();
		int ia = 0, ib = 0;
		bool Take(List<Link> src, ref int i)
		{
			while (i < src.Count)
			{
				var l = src[i++];
				if (seen.Add(l.Key) && seenHostPort.Add(l.Host.ToLowerInvariant() + ":" + l.Port)) { r.Add(l); return true; }
			}
			return false;
		}
		while (r.Count < cap && (ia < a.Count || ib < b.Count))
		{
			bool any = false;
			for (int k = 0; k < 3 && r.Count < cap; k++) any |= Take(a, ref ia);
			if (r.Count < cap) any |= Take(b, ref ib);
			if (!any) break;
		}
		return r;
	}

	/// <summary>Valid saved country (upper case) or "" = «خودکار».</summary>
	internal static string Country(string saved)
	{
		var c = (saved ?? "").Trim().ToUpperInvariant();
		return Countries.Any(x => x.Code == c) ? c : "";
	}
	/// <summary>Countries/ files fetched for a choice: the country's file, or the AutoCodes files for «خودکار».</summary>
	internal static string[] FilesFor(string country)
	{
		var c = Country(country);
		return c == "" ? AutoCodes.Select(a => Countries.First(x => x.Code == a).File).ToArray() : new[] { Countries.First(x => x.Code == c).File };
	}
	/// <summary>Download URLs of a Countries/ file, in order: raw GitHub, then the jsDelivr mirror (raw GitHub is often filtered in Iran).</summary>
	internal static string[] Urls(string file) => new[]
	{
		$"https://raw.githubusercontent.com/{Repo}/{Branch}/Countries/{file}.txt",
		$"https://cdn.jsdelivr.net/gh/{Repo}@{Branch}/Countries/{file}.txt",
		// 0.12.0-free-route (field log 2026-12-22, AE / GR: «0 کانفیگ از 1 فهرست (هیچ)» → E130 with no cache): two more jsDelivr fronts
		$"https://fastly.jsdelivr.net/gh/{Repo}@{Branch}/Countries/{file}.txt",
		$"https://gcore.jsdelivr.net/gh/{Repo}@{Branch}/Countries/{file}.txt",
	};
	// ── hub settings (0xradikal.github.io/Free-v2ray-Configs/#hub) ────────────────────────────────────────────────────────────────
	/// <summary>methods.txt keys of the hub settings (country stays <see cref="Key"/>).</summary>
	internal const string ListKey = "free.list", ProtocolKey = "free.protocol", FormatKey = "free.format", MirrorKey = "free.mirror";
	/// <summary>free.list ids: «country» = the existing Countries/ behaviour (default); the rest are hub lists
	/// (&lt;list&gt;/configs.txt, top100 = top100.txt). «meta» is the hub's AI/Meta list, «google» its Google list.</summary>
	internal static readonly string[] HubLists = { "country", "verified", "fast", "secure", "iran", "meta", "google", "all", "heavy", "light", "top100" };
	/// <summary>free.protocol ids. The parser supports vless/vmess/trojan/shadowsocks; hysteria2/socks lists exist in the hub
	/// (protocols/) but their links cannot become Xray outbounds here — an honest empty result, never a silent substitution.</summary>
	internal static readonly string[] HubProtocols = { "all", "vless", "vmess", "trojan", "shadowsocks", "socks" };
	/// <summary>free.format ids: plain links or the hub's base64 subscription file (ParseAll decodes either).</summary>
	internal static readonly string[] HubFormats = { "plain", "base64" };
	/// <summary>free.mirror ids: auto = raw GitHub raced with the jsDelivr fronts; raw / jsdelivr = only that side.</summary>
	internal static readonly string[] HubMirrors = { "auto", "raw", "jsdelivr" };

	/// <summary>Normalized hub settings (unknown saved values fall back to the defaults: country / all / plain / auto).</summary>
	internal sealed class HubSettings
	{
		internal string List = "country", Protocol = "all", Format = "plain", Mirror = "auto";
		internal bool IsCountry => List == "country";
		internal bool ProtocolSupported => FreeConfig.ProtocolSupported(Protocol);
		/// <summary>One log/UI line naming every choice (honest about what will be fetched).</summary>
		internal string Describe() => $"فهرست {List} • پروتکل {Protocol} • قالب {Format} • آینه {Mirror}";
	}
	static string PickId(string saved, string[] ids, string def)
	{
		var v = (saved ?? "").Trim().ToLowerInvariant();
		return ids.Contains(v) ? v : def;
	}
	internal static string HubList(string saved) => PickId(saved, HubLists, "country");
	internal static string HubProtocol(string saved) => (saved ?? "").Trim().ToLowerInvariant() == "hysteria2" ? "hysteria2" : PickId(saved, HubProtocols, "all");
	internal static string HubFormat(string saved) => PickId(saved, HubFormats, "plain");
	internal static string HubMirror(string saved) => PickId(saved, HubMirrors, "auto");
	internal static HubSettings Hub(string list, string protocol, string format, string mirror)
		=> new HubSettings { List = HubList(list), Protocol = HubProtocol(protocol), Format = HubFormat(format), Mirror = HubMirror(mirror) };
	/// <summary>Can links of this protocol become Xray outbounds here? («all» = no filter.)</summary>
	internal static bool ProtocolSupported(string protocol)
		=> new[] { "all", "vless", "vmess", "trojan", "shadowsocks", "socks" }.Contains(HubProtocol(protocol));
	/// <summary>Persian note for an unsupported protocol choice, else null.</summary>
	internal static string ProtocolNote(string protocol)
		=> ProtocolSupported(protocol) ? null
			: $"پروتکل {HubProtocol(protocol)} در فهرست هست ولی این نسخه آن را به خروجی Xray تبدیل نمی‌کند؛ نتیجه خالی است (پروتکل دیگری انتخاب کنید)";

	/// <summary>Repo path of a hub list file, or null for «country» (Countries/ files). top100 has no base64 variant in the hub.</summary>
	internal static string HubPath(string list, string format)
	{
		var l = HubList(list);
		if (l == "country") return null;
		if (l == "top100") return "top100.txt";
		return l + "/" + (HubFormat(format) == "base64" ? "configs_base64.txt" : "configs.txt");
	}
	/// <summary>Repo path of a protocols/ file (also fetched when free.protocol != all), or null for «all».</summary>
	internal static string ProtocolPath(string protocol, string format)
	{
		var p = HubProtocol(protocol);
		return p == "all" ? null : "protocols/" + p + (HubFormat(format) == "base64" ? "_base64" : "") + ".txt";
	}
	/// <summary>Download URLs of one repo path honouring free.mirror: auto = raw GitHub, then the jsDelivr fronts (raced);
	/// raw = raw GitHub only; jsdelivr = the jsDelivr fronts only.</summary>
	internal static string[] MirrorUrls(string path, string mirror)
	{
		string raw = $"https://raw.githubusercontent.com/{Repo}/{Branch}/{path}";
		string[] js = {
			$"https://cdn.jsdelivr.net/gh/{Repo}@{Branch}/{path}",
			$"https://fastly.jsdelivr.net/gh/{Repo}@{Branch}/{path}",
			$"https://gcore.jsdelivr.net/gh/{Repo}@{Branch}/{path}" };
		return HubMirror(mirror) == "raw" ? new[] { raw } : HubMirror(mirror) == "jsdelivr" ? js : new[] { raw }.Concat(js).ToArray();
	}
	/// <summary>Hub list URLs (empty for «country»).</summary>
	internal static string[] HubUrls(string list, string format, string mirror)
		=> HubPath(list, format) is string p ? MirrorUrls(p, mirror) : new string[0];
	/// <summary>protocols/&lt;p&gt; URLs (empty for «all»).</summary>
	internal static string[] ProtocolUrls(string protocol, string format, string mirror)
		=> ProtocolPath(protocol, format) is string p ? MirrorUrls(p, mirror) : new string[0];
	/// <summary>Countries/ file URLs honouring free.mirror («auto» = the existing <see cref="Urls(string)"/> order).</summary>
	internal static string[] CountryUrls(string file, string mirror)
		=> HubMirror(mirror) == "auto" ? Urls(file) : MirrorUrls($"Countries/{file}.txt", mirror);
	/// <summary>Cache-file id of a hub/protocol source (format included: plain and base64 bodies never share a cache).</summary>
	internal static string HubCacheId(string list, string format) => "hub-" + HubList(list) + "-" + HubFormat(format);
	internal static string ProtocolCacheId(string protocol, string format) => "hub-proto-" + HubProtocol(protocol) + "-" + HubFormat(format);

	/// <summary>Keep only links of the chosen protocol (Proto names: vless/vmess/trojan/shadowsocks). «all» = unchanged;
	/// hysteria2/socks = honestly empty (the parser cannot build their outbounds).</summary>
	internal static List<Link> FilterProtocol(IEnumerable<Link> links, string protocol)
	{
		var p = HubProtocol(protocol);
		if (p == "all") return (links ?? Enumerable.Empty<Link>()).ToList();
		if (!ProtocolSupported(p)) return new List<Link>();
		return (links ?? Enumerable.Empty<Link>()).Where(l => l != null && l.Proto == p).ToList();
	}

	/// <summary>Country token of a config name («DE 🇩🇪 | …», «[NL] …»): a known two-letter code, else "".</summary>
	internal static string CountryToken(string name)
	{
		if (string.IsNullOrEmpty(name)) return "";
		var codes = new HashSet<string>(Countries.Select(c => c.Code));
		foreach (var tok in name.Split(new[] { ' ', '|', '[', ']', '(', ')', '-', '_', '/', ':', '#', ',' }, StringSplitOptions.RemoveEmptyEntries))
			if (tok.Length == 2 && tok == tok.ToUpperInvariant() && codes.Contains(tok) && tok.Any(char.IsLetter)) return tok;
		return "";
	}
	/// <summary>
	/// Equal sampling inside ONE hub list: group by protocol (and by the name's country token when present), then round-robin
	/// across the groups (Interleave) so a list dominated by one protocol/country cannot fill the whole pool with it.
	/// Group order = first appearance in the list.
	/// </summary>
	internal static List<Link> GroupInterleave(IEnumerable<Link> links, int cap = PoolCap)
	{
		var groups = new List<List<Link>>(); var at = new Dictionary<string, int>();
		foreach (var l in links ?? Enumerable.Empty<Link>())
		{
			if (l == null) continue;
			string k = l.Proto + "|" + CountryToken(l.Name);
			if (!at.TryGetValue(k, out int i)) { i = groups.Count; at[k] = i; groups.Add(new List<Link>()); }
			groups[i].Add(l);
		}
		return Interleave(groups, cap);
	}
	/// <summary>
	/// Weighted round-robin across source lists: each round takes up to weights[i] fresh links from list i (a duplicate
	/// refills from the same list), key + host:port dedupe across all. SmartAi uses meta&gt;google&gt;secure&gt;verified.
	/// </summary>
	internal static List<Link> MergeWeightedLists(IList<List<Link>> lists, IList<int> weights, int cap = PoolCap)
	{
		var r = new List<Link>();
		if (cap <= 0 || lists == null) return r;
		var seen = new HashSet<string>(); var seenHostPort = new HashSet<string>();
		var at = new int[lists.Count];
		while (r.Count < cap)
		{
			bool any = false;
			for (int i = 0; i < lists.Count && r.Count < cap; i++)
			{
				var l = lists[i]; if (l == null) continue;
				int w = weights != null && i < weights.Count ? Math.Max(0, weights[i]) : 1;
				for (int k = 0; k < w && r.Count < cap;)
				{
					if (at[i] >= l.Count) break;
					any = true;
					var link = l[at[i]++];
					if (seen.Add(link.Key) && seenHostPort.Add(link.Host.ToLowerInvariant() + ":" + link.Port)) { r.Add(link); k++; }
				}
			}
			if (!any) break;
		}
		return r;
	}

	/// <summary>Start of each mirror after the first (ms): the mirror is raced, not waited for until raw GitHub times out.</summary>
	internal const int MirrorStaggerMs = 1500;
	/// <summary>0.12.0-free-route: a list with no cache at all gets at least this long (nothing can be picked without it), then keeps loading
	/// in the background (NoCacheBackgroundMs) so the next connection has it.</summary>
	internal const int NoCacheFetchMs = 9000, NoCacheBackgroundMs = 25000;
	/// <summary>Combo item text.</summary>
	internal static string Title(string code) => Country(code) is var c && c == "" ? "خودکار (پیشنهادی)" : $"{Countries.First(x => x.Code == c).Name} ({c})";
	/// <summary>Is the exit acceptable? Chosen country: exactly it. «خودکار»: any known non-Iranian exit.</summary>
	internal static bool ExitOk(string country, string loc)
	{
		loc = (loc ?? "").Trim().ToUpperInvariant();
		if (loc.Length != 2 || loc == "XX" || loc == "T1") return false;
		var c = Country(country);
		return c == "" ? loc != "IR" : loc == c;
	}

	// ── links ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
	internal sealed class Link
	{
		internal string Proto, Host, Raw, Key, Name, Outbound; internal int Port;
		/// <summary>Which list this copy came from (hub id «meta»/«google»/…, «country», «global», «protocol»); "" until tagged by the pick.
		/// SmartAi scoring/failover reads it (meta/google first); the same server in several lists keeps its highest-priority tag.</summary>
		internal string Source = "";
		/// <summary>TLS / REALITY in front (stage 1 does a TLS handshake with this SNI); null = plain TCP.</summary>
		internal string TlsSni;
	}

	/// <summary>Stable id of a config: first 16 hex chars of SHA-1 of the link without its #name (the same server under another name = same id).</summary>
	internal static string KeyOf(string link)
	{
		var s = (link ?? "").Trim(); int h = s.IndexOf('#'); if (h >= 0) s = s.Substring(0, h);
		using var sha = SHA1.Create();
		var b = sha.ComputeHash(Encoding.UTF8.GetBytes(s));
		var sb = new StringBuilder(); for (int i = 0; i < 8; i++) sb.Append(b[i].ToString("x2"));
		return sb.ToString();
	}

	/// <summary>Every supported link of a subscription text, duplicates removed, in file order (comments / unsupported lines skipped).</summary>
	internal static List<Link> ParseAll(string text)
	{
		var r = new List<Link>(); var seen = new HashSet<string>();
		if (string.IsNullOrEmpty(text)) return r;
		var t = text.Trim();
		// a whole base64 subscription (common format) → decode first
		if (!t.Contains("://") && TryB64(string.Concat(t.Where(ch => !char.IsWhiteSpace(ch)))) is string dec && dec.Contains("://")) text = dec;
		foreach (var raw in text.Split('\n'))
		{
			var l = Parse(raw);
			if (l != null && seen.Add(l.Key)) r.Add(l);
			// axis3: a mixed list (plain links + a base64 chunk, whitespace inside the base64) — decode the chunk too
			else if (l == null && !raw.Contains("://") && TryB64(string.Concat(raw.Where(ch => !char.IsWhiteSpace(ch)))) is string sub && sub.Contains("://"))
				foreach (var x in ParseAll(sub)) if (seen.Add(x.Key)) r.Add(x);
		}
		return r;
	}

	/// <summary>One link → Link with its Xray outbound (tag "TAG"), or null when unsupported / malformed.</summary>
	internal static Link Parse(string line)
	{
		var s = (line ?? "").Trim();
		if (s.Length == 0 || s.StartsWith("#")) return null;
		try
		{
			Link l = s.StartsWith("vless://", StringComparison.OrdinalIgnoreCase) ? Vless(s, "vless")
				: s.StartsWith("trojan://", StringComparison.OrdinalIgnoreCase) ? Vless(s, "trojan")
				: s.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase) ? Vmess(s)
				: s.StartsWith("ss://", StringComparison.OrdinalIgnoreCase) ? Ss(s)
				: s.StartsWith("socks://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase) ? Socks(s)
				: null;
			if (l == null || string.IsNullOrEmpty(l.Host) || l.Port <= 0 || l.Port > 65535) return null;
			l.Raw = s; l.Key = KeyOf(s);
			return l;
		}
		catch { return null; }
	}

	static string Name(string s) { int h = s.IndexOf('#'); return h >= 0 ? Uri.UnescapeDataString(s.Substring(h + 1)) : ""; }
	static string NoName(string s) { int h = s.IndexOf('#'); return h >= 0 ? s.Substring(0, h) : s; }

	static Dictionary<string, string> Query(string q)
	{
		var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var kv in (q ?? "").Split('&'))
		{
			if (kv.Length == 0) continue; int e = kv.IndexOf('=');
			string k = e < 0 ? kv : kv.Substring(0, e), v = e < 0 ? "" : kv.Substring(e + 1);
			try { v = Uri.UnescapeDataString(v.Replace('+', ' ')); } catch { }
			d[k] = v;
		}
		return d;
	}

	/// <summary>host:port with [v6] support → (host, port).</summary>
	static (string Host, int Port) HostPort(string hp)
	{
		hp = hp.Trim().TrimEnd('/');
		int c = hp.LastIndexOf(':'); if (c <= 0) return (null, 0);
		var h = hp.Substring(0, c).Trim('[', ']');
		return int.TryParse(hp.Substring(c + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int p) ? (h, p) : (null, 0);
	}

	/// <summary>vless://uuid@host:port?… and trojan://password@host:port?… (same query parameters).</summary>
	static Link Vless(string s, string proto)
	{
		var body = NoName(s).Substring(proto.Length + 3);
		int q = body.IndexOf('?'); string main = q >= 0 ? body.Substring(0, q) : body, query = q >= 0 ? body.Substring(q + 1) : "";
		int at = main.LastIndexOf('@'); if (at <= 0) return null;
		var cred = Uri.UnescapeDataString(main.Substring(0, at));
		var (host, port) = HostPort(main.Substring(at + 1));
		if (host == null || cred.Length == 0) return null;
		var p = Query(query);
		string sec = G(p, "security", proto == "trojan" ? "tls" : "none").ToLowerInvariant();
		if (sec != "none" && sec != "tls" && sec != "reality") return null;
		if (proto == "vless" && G(p, "encryption", "none") != "none") return null; // VLESS encryption (ML-KEM) not in this Xray build
		string ins = G(p, "allowInsecure", G(p, "insecure", "0"));
		var stream = Stream(G(p, "type", "tcp"), G(p, "path", ""), G(p, "host", ""), G(p, "serviceName", ""), G(p, "mode", ""), G(p, "headerType", ""),
			sec, G(p, "sni", G(p, "peer", "")), G(p, "fp", ""), G(p, "alpn", ""), G(p, "pbk", ""), G(p, "sid", ""), G(p, "spx", ""),
			ins == "1" || ins.Equals("true", StringComparison.OrdinalIgnoreCase), host, out string sni);
		if (stream == null) return null;
		string flow = G(p, "flow", "");
		if (flow != "" && flow != "xtls-rprx-vision" && flow != "xtls-rprx-vision-udp443") return null;
		string settings = proto == "vless"
			? "{\"vnext\":[{\"address\":" + J(host) + ",\"port\":" + port + ",\"users\":[{\"id\":" + J(cred) + ",\"encryption\":\"none\"" + (flow != "" ? ",\"flow\":" + J(flow) : "") + "}]}]}"
			: "{\"servers\":[{\"address\":" + J(host) + ",\"port\":" + port + ",\"password\":" + J(cred) + "}]}";
		return new Link { Proto = proto, Host = host, Port = port, Name = Name(s), TlsSni = sni,
			Outbound = "{\"protocol\":\"" + proto + "\",\"settings\":" + settings + ",\"streamSettings\":" + stream + ",\"tag\":\"TAG\"}" };
	}

	/// <summary>vmess://base64(JSON v2rayN format).</summary>
	static Link Vmess(string s)
	{
		var js = TryB64(NoName(s).Substring(8));
		if (js == null) return null;
		var d = FlatJson(js);
		if (d == null) return null;
		string host = G(d, "add", ""), id = G(d, "id", "");
		if (!int.TryParse(G(d, "port", ""), NumberStyles.None, CultureInfo.InvariantCulture, out int port) || host == "" || id == "") return null;
		string tls = G(d, "tls", "").Trim().ToLowerInvariant(); string sec = tls == "tls" ? "tls" : tls == "reality" ? "reality" : "none";
		var stream = Stream(G(d, "net", "tcp"), G(d, "path", ""), G(d, "host", ""), G(d, "path", ""), G(d, "mode", ""), G(d, "type", ""),
			sec, G(d, "sni", ""), G(d, "fp", ""), G(d, "alpn", ""), G(d, "pbk", ""), G(d, "sid", ""), G(d, "spx", ""), false, host, out string sni);
		if (stream == null) return null;
		int.TryParse(G(d, "aid", "0"), out int aid); if (aid < 0) aid = 0;
		string scy = G(d, "scy", "auto").Trim().ToLowerInvariant(); if (!new[] { "auto", "aes-128-gcm", "chacha20-poly1305", "none", "zero" }.Contains(scy)) scy = "auto";
		return new Link { Proto = "vmess", Host = host, Port = port, Name = G(d, "ps", ""), TlsSni = sni,
			Outbound = "{\"protocol\":\"vmess\",\"settings\":{\"vnext\":[{\"address\":" + J(host) + ",\"port\":" + port + ",\"users\":[{\"id\":" + J(id)
				+ ",\"alterId\":" + aid + ",\"security\":" + J(scy) + "}]}]},\"streamSettings\":" + stream + ",\"tag\":\"TAG\"}" };
	}

	/// <summary>Shadowsocks ciphers this Xray build supports.</summary>
	internal static readonly string[] SsCiphers = { "aes-128-gcm", "aes-256-gcm", "chacha20-poly1305", "chacha20-ietf-poly1305", "xchacha20-poly1305", "xchacha20-ietf-poly1305",
		"2022-blake3-aes-128-gcm", "2022-blake3-aes-256-gcm", "2022-blake3-chacha20-poly1305", "none", "plain" };

	/// <summary>ss://base64(method:password)@host:port (SIP002) or ss://base64(method:password@host:port); plugins not supported.</summary>
	static Link Ss(string s)
	{
		var body = NoName(s).Substring(5);
		int q = body.IndexOf('?');
		if (q >= 0) { var p = Query(body.Substring(q + 1)); if (p.ContainsKey("plugin") && p["plugin"] != "") return null; body = body.Substring(0, q); }
		body = body.TrimEnd('/');
		string userinfo, hp;
		int at = body.LastIndexOf('@');
		if (at > 0) { userinfo = Uri.UnescapeDataString(body.Substring(0, at)); hp = body.Substring(at + 1); if (!userinfo.Contains(":")) userinfo = TryB64(userinfo); }
		else { var all = TryB64(body); if (all == null) return null; int a2 = all.LastIndexOf('@'); if (a2 <= 0) return null; userinfo = all.Substring(0, a2); hp = all.Substring(a2 + 1); }
		if (userinfo == null) return null;
		int c = userinfo.IndexOf(':'); if (c <= 0) return null;
		string method = userinfo.Substring(0, c).ToLowerInvariant(), pass = userinfo.Substring(c + 1);
		if (!SsCiphers.Contains(method)) return null;
		var (host, port) = HostPort(hp);
		if (host == null) return null;
		return new Link { Proto = "shadowsocks", Host = host, Port = port, Name = Name(s), TlsSni = null,
			Outbound = "{\"protocol\":\"shadowsocks\",\"settings\":{\"servers\":[{\"address\":" + J(host) + ",\"port\":" + port + ",\"method\":" + J(method)
				+ ",\"password\":" + J(pass) + "}]},\"tag\":\"TAG\"}" };
	}

	static Link Socks(string s)
	{
		var body = NoName(s); body = body.Substring(body.IndexOf("://", StringComparison.Ordinal) + 3);
		int q = body.IndexOf('?'); if (q >= 0) body = body.Substring(0, q);
		body = body.TrimEnd('/'); string user = null, pass = null, hp = body;
		int at = body.LastIndexOf('@');
		if (at > 0) { string ui = body.Substring(0, at); hp = body.Substring(at + 1); int c = ui.IndexOf(':'); user = Uri.UnescapeDataString(c >= 0 ? ui.Substring(0, c) : ui); pass = c >= 0 ? Uri.UnescapeDataString(ui.Substring(c + 1)) : ""; }
		var (host, port) = HostPort(hp); if (host == null) return null;
		string users = user == null ? "" : ",\"users\":[{\"user\":" + J(user) + ",\"pass\":" + J(pass ?? "") + "}]";
		return new Link { Proto = "socks", Host = host, Port = port, Name = Name(s), TlsSni = null,
			Outbound = "{\"protocol\":\"socks\",\"settings\":{\"servers\":[{\"address\":" + J(host) + ",\"port\":" + port + users + "}]},\"tag\":\"TAG\"}" };
	}

	/// <summary>Xray streamSettings for a transport + security, or null when unsupported (kcp, quic, h2, unknown). sni = TLS SNI for stage 1.</summary>
	static string Stream(string net, string path, string host, string service, string mode, string header, string sec, string sni, string fp, string alpn,
		string pbk, string sid, string spx, bool insecure, string address, out string tlsSni)
	{
		tlsSni = null;
		net = (net ?? "tcp").ToLowerInvariant(); if (net == "" || net == "raw") net = "tcp";
		if (net == "splithttp") net = "xhttp";
		// axis3: sanitize optional fields instead of passing them through — one invalid fp/alpn/mode in the shared
		// stage-2 scan config must not be able to poison the whole xray; the link itself is kept
		mode = (mode ?? "").Trim().ToLowerInvariant(); if (net == "xhttp" && mode != "auto" && mode != "packet-up" && mode != "stream-up" && mode != "stream-one") mode = "auto";
		fp = (fp ?? "").Trim().ToLowerInvariant();
		string[] fps = { "chrome", "firefox", "safari", "ios", "android", "edge", "360", "qq", "random", "randomized", "chrome_psk", "chrome_psk_shuffle", "chrome_padding_psk_shuffle", "chrome_pq", "chrome_pq_psk" };
		if (!fps.Contains(fp)) fp = "";
		alpn = string.Join(",", (alpn ?? "").Split(',').Select(a => a.Trim().ToLowerInvariant()).Where(a => a == "h2" || a == "http/1.1" || a == "h3"));
		var sb = new StringBuilder("{\"network\":\"" + net + "\"");
		switch (net)
		{
			case "tcp":
				if ((header ?? "").ToLowerInvariant() == "http")
					sb.Append(",\"tcpSettings\":{\"header\":{\"type\":\"http\",\"request\":{\"path\":[" + J(path == "" ? "/" : path) + "]"
						+ (host != "" ? ",\"headers\":{\"Host\":[" + string.Join(",", host.Split(',').Select(h => J(h.Trim()))) + "]}" : "") + "}}}");
				else if (!string.IsNullOrEmpty(header) && header != "none") return null;
				break;
			case "ws": sb.Append(",\"wsSettings\":{\"path\":" + J(path == "" ? "/" : path) + (host != "" ? ",\"host\":" + J(host) : "") + "}"); break;
			case "httpupgrade": sb.Append(",\"httpupgradeSettings\":{\"path\":" + J(path == "" ? "/" : path) + (host != "" ? ",\"host\":" + J(host) : "") + "}"); break;
			case "xhttp": sb.Append(",\"xhttpSettings\":{\"path\":" + J(path == "" ? "/" : path) + (host != "" ? ",\"host\":" + J(host) : "") + ",\"mode\":" + J(mode == "" ? "auto" : mode) + "}"); break;
			case "grpc": sb.Append(",\"grpcSettings\":{\"serviceName\":" + J(service ?? "") + (mode == "multi" ? ",\"multiMode\":true" : "") + "}"); break;
			default: return null;
		}
		string server = sni != "" ? sni : host != "" && net != "grpc" ? host.Split(',')[0].Trim() : address;
		if (sec == "tls")
		{
			sb.Append(",\"security\":\"tls\",\"tlsSettings\":{\"serverName\":" + J(server) + (insecure ? ",\"allowInsecure\":true" : "")
				+ (fp != "" ? ",\"fingerprint\":" + J(fp) : "")
				+ (alpn != "" ? ",\"alpn\":[" + string.Join(",", alpn.Split(',').Select(a => J(a.Trim())).Where(a => a != "\"\"")) + "]" : "") + "}");
			tlsSni = server;
		}
		else if (sec == "reality")
		{
			if (pbk == "") return null;
			sb.Append(",\"security\":\"reality\",\"realitySettings\":{\"serverName\":" + J(server) + ",\"fingerprint\":" + J(fp == "" ? "chrome" : fp)
				+ ",\"publicKey\":" + J(pbk) + ",\"shortId\":" + J(sid) + (spx != "" ? ",\"spiderX\":" + J(spx) : "") + "}");
			tlsSni = server;
		}
		sb.Append("}");
		return sb.ToString();
	}

	static string G(Dictionary<string, string> d, string k, string def) => d.TryGetValue(k, out var v) && v != null ? v : def;

	/// <summary>Standard or URL-safe base64 with or without padding → UTF-8 text, null if not base64.</summary>
	internal static string TryB64(string s)
	{
		if (string.IsNullOrEmpty(s)) return null;
		s = s.Trim().Replace('-', '+').Replace('_', '/');
		if (s.Any(ch => !(char.IsLetterOrDigit(ch) && ch < 128 || ch == '+' || ch == '/' || ch == '='))) return null;
		s = s.TrimEnd('='); s += new string('=', (4 - s.Length % 4) % 4);
		try { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); } catch { return null; }
	}

	/// <summary>Flat JSON object (string / number / bool values) → dictionary; enough for vmess links. null if not an object.</summary>
	internal static Dictionary<string, string> FlatJson(string js)
	{
		var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		int i = 0; js = js.Trim();
		if (js.Length < 2 || js[0] != '{') return null;
		i = 1;
		while (i < js.Length)
		{
			Skip(js, ref i); if (i >= js.Length) return null;
			if (js[i] == '}') return d;
			if (js[i] == ',') { i++; continue; }
			var k = Str(js, ref i); if (k == null) return null;
			Skip(js, ref i); if (i >= js.Length || js[i] != ':') return null; i++; Skip(js, ref i);
			if (i >= js.Length) return null;
			string v;
			if (js[i] == '"') v = Str(js, ref i);
			else { int st = i; while (i < js.Length && js[i] != ',' && js[i] != '}') i++; v = js.Substring(st, i - st).Trim(); if (v == "null") v = ""; }
			if (v == null) return null;
			d[k] = v;
		}
		return null;
	}
	static void Skip(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
	static string Str(string s, ref int i)
	{
		if (s[i] != '"') return null; i++;
		var sb = new StringBuilder();
		while (i < s.Length && s[i] != '"')
		{
			if (s[i] == '\\' && i + 1 < s.Length)
			{
				char e = s[++i];
				if (e == 'u' && i + 4 < s.Length) { sb.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; }
				else sb.Append(e == 'n' ? '\n' : e == 't' ? '\t' : e == 'r' ? '\r' : e == 'b' ? '\b' : e == 'f' ? '\f' : e);
			}
			else sb.Append(s[i]);
			i++;
		}
		i++;
		return sb.ToString();
	}

	/// <summary>JSON string literal.</summary>
	internal static string J(string s)
	{
		var sb = new StringBuilder("\"");
		foreach (var ch in s ?? "")
			sb.Append(ch == '"' ? "\\\"" : ch == '\\' ? "\\\\" : ch < 0x20 ? "\\u" + ((int)ch).ToString("x4") : ch.ToString());
		return sb.Append('"').ToString();
	}

	internal static string OutboundOf(Link l, string tag) => l.Outbound.Replace("\"tag\":\"TAG\"", "\"tag\":" + J(tag));

	/// <summary>Stage-2 scan xray: one SOCKS inbound per config (port basePort+i) routed to its own outbound «s-i»; DNS via DoH (speed S1: plain UDP is poisoned/blocked in Iran).</summary>
	internal static string ScanConfig(IList<Link> links, int basePort)
	{
		var sb = new StringBuilder("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"}," + XrayPolicy + "\"dns\":{\"servers\":[\"https://1.1.1.1/dns-query\",\"https://8.8.8.8/dns-query\",\"1.1.1.1\"],\"queryStrategy\":\"UseIPv4\"},\"inbounds\":[");
		sb.Append(string.Join(",", links.Select((l, i) => "{\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":" + (basePort + i) + ",\"settings\":{\"udp\":false},\"tag\":\"in-" + i + "\"}")));
		sb.Append("],\"outbounds\":[").Append(string.Join(",", links.Select((l, i) => OutboundOf(l, "s-" + i))));
		sb.Append("],\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[");
		sb.Append(string.Join(",", links.Select((l, i) => "{\"type\":\"field\",\"inboundTag\":[\"in-" + i + "\"],\"outboundTag\":\"s-" + i + "\"}")));
		sb.Append("]}}");
		return sb.ToString();
	}

	/// <summary>
	/// Connection engine: SOCKS on port → balancer over the best (f-0) and up to Backups warm backups (f-1…). leastLoad with expected 1 and
	/// costs 1, 16, 64, 256 (Xray weighs RTT × √cost; speed S1): the best carries traffic while it is alive and not more than 4× slower than a backup (no exit-IP flapping on RTT noise);
	/// the observatory probes all of them every ObserveInterval, so a dead best is replaced by the next backup at once. f-0 is also the
	/// fallback before the first probe.
	/// </summary>
	/// <param name="dialVia">0.12.0-free-route: SOCKS port every free server is dialed through (ByeDPI «کانفیگ رایگان» exit:
	/// rah-outline's bypass), 0 = straight from the user's internet. xray proxySettings with transportLayer keeps each config's own TLS / transport.</param>
	internal static string EngineConfig(IList<Link> ranked, int port, int dialVia = 0)
	{
		var use = ranked.Take(1 + Backups).ToList();
		var sb = new StringBuilder("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"}," + XrayPolicy + "\"dns\":{\"servers\":[\"https://1.1.1.1/dns-query\",\"https://8.8.8.8/dns-query\",\"1.1.1.1\"],\"queryStrategy\":\"UseIPv4\"},");
		sb.Append("\"inbounds\":[{\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":" + port + ",\"settings\":{\"udp\":true},\"tag\":\"socks-in\"}],");
		sb.Append("\"outbounds\":[").Append(string.Join(",", use.Select((l, i) => Via(OutboundOf(l, "f-" + i), dialVia))));
		if (dialVia > 0) sb.Append(",{\"protocol\":\"socks\",\"settings\":{\"servers\":[{\"address\":\"127.0.0.1\",\"port\":" + dialVia + "}]},\"tag\":\"" + ViaTag + "\"}");
		sb.Append("],");
		sb.Append("\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[{\"type\":\"field\",\"inboundTag\":[\"socks-in\"],\"balancerTag\":\"free\"}],");
		sb.Append("\"balancers\":[{\"tag\":\"free\",\"selector\":[\"f-\"],\"fallbackTag\":\"f-0\",\"strategy\":{\"type\":\"leastLoad\",\"settings\":{\"expected\":1,\"costs\":[");
		sb.Append(string.Join(",", use.Select((l, i) => "{\"regexp\":false,\"match\":\"f-" + i + "\",\"value\":" + Cost(i) + "}")));
		sb.Append("]}}}]},");
		sb.Append("\"observatory\":{\"subjectSelector\":[\"f-\"],\"probeUrl\":" + J(ObserveUrl) + ",\"probeInterval\":" + J(ObserveInterval) + ",\"enableConcurrency\":true}}");
		return sb.ToString();
	}
	/// <summary>0.12.0-free-route: tag of the SOCKS outbound the free servers are dialed through (not matched by the balancer's «f-» selector).</summary>
	internal const string ViaTag = "via";
	internal static string Via(string outbound, int dialVia) => dialVia <= 0 || string.IsNullOrEmpty(outbound) || outbound[0] != '{' ? outbound
		: "{\"proxySettings\":{\"tag\":\"" + ViaTag + "\",\"transportLayer\":true}," + outbound.Substring(1);
	/// <summary>Balancer cost of rank i (Xray weighs RTT × √cost → 1×, 4×, 8×, 16×; speed S1, was 1/4/9/16).</summary>
	internal static int Cost(int rank) => rank == 0 ? 1 : 16 << ((rank - 1) * 2);

	// ── budget ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
	internal sealed class Budget
	{
		internal int TotalMs, FetchMs, Stage2Count, Stage3Count; internal bool Full, RequireRealData;
		/// <summary>Split of the time left after fetching: stage 1 ¼, stage 2 ½, stage 3 ¼.</summary>
		internal (int S1, int S2, int S3) Split(int leftMs) { leftMs = Math.Max(1500, leftMs); return (leftMs / 4, leftMs / 2, leftMs - leftMs / 4 - leftMs / 2); }
	}
	/// <summary>Room kept after the pick for starting the engine xray and the race's own trace check.</summary>
	internal const int EngineRoomMs = 3000;
	/// <summary>
	/// Time and sizes of the pick from the user's settings: «زمان اسکن» (0 = unlimited → 45 s), a chosen «مهلت اتصال» (seconds &gt; 0) caps it,
	/// minus EngineRoomMs; at least 6 s. Fetching gets at most 30 % of it (8 s cap). Stage 2 tests more configs with a longer scan time;
	/// «اسکن کامل» measures 5 in stage 3, «اسکن سریع» 3.
	/// </summary>
	internal static Budget For(int scanSec, int connectSec, bool full)
	{
		int t = scanSec > 0 ? scanSec : 45;
		if (connectSec > 0 && connectSec < t) t = connectSec;
		int ms = Math.Max(6000, t * 1000 - EngineRoomMs);
		var scanMode = StabilityPlan.Scan(StabilityPlan.CurrentScan);
		return new Budget
		{
			TotalMs = ms, Full = full, FetchMs = Math.Min(8000, ms * 3 / 10),
			Stage2Count = (t <= 0 ? 48 : t >= 30 ? 32 : t >= 20 ? 20 : 12) * (scanMode.RequireRealData ? 2 : 1),
			Stage3Count = full ? 5 : 3, RequireRealData = scanMode.RequireRealData,
		};
	}

	// ── success history ────────────────────────────────────────────────────────────────────────────────────────────────────────────
	internal sealed class Hist { internal int Ok, Fail; internal long LastOk, LastSeen; }
	/// <summary>history.txt lines «key ok fail lastOk lastSeen» (unix seconds) → map; bad lines skipped.</summary>
	internal static Dictionary<string, Hist> LoadHistory(IEnumerable<string> lines)
	{
		var d = new Dictionary<string, Hist>();
		foreach (var line in lines ?? new string[0])
		{
			var p = (line ?? "").Trim().Split(' ');
			if (p.Length == 5 && int.TryParse(p[1], out int ok) && int.TryParse(p[2], out int f) && long.TryParse(p[3], out long lo) && long.TryParse(p[4], out long ls))
				d[p[0]] = new Hist { Ok = ok, Fail = f, LastOk = lo, LastSeen = ls };
		}
		return d;
	}
	internal static string[] SaveHistory(Dictionary<string, Hist> d, long now)
		=> d.Where(kv => now - kv.Value.LastSeen <= (long)HistoryKeep.TotalSeconds).OrderByDescending(kv => kv.Value.LastSeen).Take(3000)
			.Select(kv => $"{kv.Key} {kv.Value.Ok} {kv.Value.Fail} {kv.Value.LastOk} {kv.Value.LastSeen}").ToArray();
	/// <summary>Record one stage-2 outcome (worked = real HTTP request through it with an acceptable exit). Counts are capped at 20.</summary>
	internal static void Record(Dictionary<string, Hist> d, string key, bool worked, long now)
	{
		if (!d.TryGetValue(key, out var h)) d[key] = h = new Hist();
		if (worked) { h.Ok = Math.Min(20, h.Ok + 1); h.Fail = Math.Max(0, h.Fail - 1); h.LastOk = now; }
		else h.Fail = Math.Min(20, h.Fail + 1);
		h.LastSeen = now;
	}
	/// <summary>Bonus (ms) of a config that worked recently: 100 ms per net success (ok − fail), at most 300; none if it has not worked within HistoryRecent.</summary>
	internal static int Bonus(Dictionary<string, Hist> d, string key, long now)
		=> d != null && d.TryGetValue(key, out var h) && h.LastOk > 0 && now - h.LastOk <= (long)HistoryRecent.TotalSeconds ? Math.Max(0, Math.Min(300, 100 * (h.Ok - h.Fail))) : 0;

	// ── ranking ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
	/// <summary>Stage-2 order: configs that reached stage 1, previously working first (bonus), then by handshake time.</summary>
	internal static List<T> Stage2Order<T>(IEnumerable<T> reached, Func<T, int> handshakeMs, Func<T, int> bonus, int count)
		=> reached.Where(x => handshakeMs(x) >= 0).OrderByDescending(bonus).ThenBy(handshakeMs).Take(count).ToList();
	/// <summary>
	/// Final score (lower is better): real request delay + the 256 KB download time extrapolated from the measured
	/// throughput (capped at 6 s; a partial download therefore ranks far behind a finished one) − history bonus.
	/// Zero bytes delivered = 7 s, worse than any measured partial (unmeasured configs rank behind all, in the caller).
	/// </summary>
	internal static double Score(int delayMs, long bytes, int dlMs, int bonus)
	{
		double dl = bytes > 0 && dlMs > 0 ? Math.Min(6000, Math.Max(dlMs, (double)RaceJudge.BwBytes * dlMs / bytes)) : 7000;
		return delayMs + dl - bonus;
	}
}
