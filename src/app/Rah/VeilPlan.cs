using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Rah;

/// <summary>
/// Veilora: the provider's OFFICIAL site (my.veilora.net) inside RahVPN (WebView2, VeilForms); the user signs in there
/// once with their own account and RahVPN captures the account's subscription link from that page by itself
/// (IsSubscriptionUrl — a veilora.net https URL whose path/query is a subscription endpoint). There is NO manual
/// import section and NO private API / impersonating sign-in: the only request RahVPN makes is a plain GET of the
/// user's own subscription link, whose VLESS+XHTTP+Reality servers (FreeConfig.ParseAll) become xray outbounds.
/// Pure logic here (no disk, no network); storage/fetch in VeilNet. The link is a secret: DPAPI at rest, never logged.
/// </summary>
internal static class VeilPlan
{
	internal const string Id = "veilora";
	/// <summary>SOCKS port of the Veilora xray (10895 was free; Ghost 10885, Free 10890, Windscribe 10891, Proton 10893).</summary>
	internal const int Port = 10895;
	internal const string Site = "https://my.veilora.net";
	internal const string PickKey = "veilora.pick", CdnKey = "veilora.cdn";
	internal const string SignInButton = "باز کردن سایت رسمی Veilora";
	/// <summary>Warm backups next to the pick in the same xray (FreeConfig.Backups idea).</summary>
	internal const int Backups = 3;
	// E195–E199 stay retired (route64); Veilora takes E210–E214.
	internal const string LoginNeeded = "E210", FetchDown = "E211", NoServer = "E212", Quota = "E213", TransportDown = "E214";

	internal static string Text(string code) => code switch
	{
		LoginNeeded => "اشتراک Veilora گرفته نشده است؛ از تنظیمات سایت رسمی را باز کنید و وارد شوید تا لینک اشتراک خودش گرفته شود",
		FetchDown => "اشتراک Veilora دریافت نشد (سایت فیلتر است یا واسط قطع است)",
		NoServer => "در اشتراک Veilora سرور VLESS قابل استفاده‌ای نیست",
		Quota => "سهمیهٔ Veilora تمام شده یا اشتراک منقضی شده است",
		TransportDown => "اتصال Veilora برقرار نشد",
		_ => "سرور Veilora جواب درست نداد",
	};
	/// <summary>Subscription GET status → our code (401/403 = link dead/revoked → sign in again; 429 = quota).</summary>
	internal static string StatusError(int status) =>
		status == 401 || status == 403 ? LoginNeeded : status == 429 ? Quota : FetchDown;

	// ── official site / subscription link ──
	static bool VeilHost(string h) => h == "veilora.net" || h.EndsWith(".veilora.net", StringComparison.Ordinal);
	/// <summary>May the in-app window show this URL? Only veilora.net over https (+ blob/data/about and the same captcha
	/// hosts as WgConfig.OfficialUrl); anything else opens in the user's own browser.</summary>
	internal static bool OfficialUrl(string url)
	{
		if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u)) return false;
		if (u.Scheme == "about" || u.Scheme == "blob" || u.Scheme == "data") return true;
		if (u.Scheme != "https") return false;
		string h = u.Host.ToLowerInvariant();
		if (VeilHost(h)) return true;
		if (h == "hcaptcha.com" || h.EndsWith(".hcaptcha.com", StringComparison.Ordinal)
			|| h == "challenges.cloudflare.com" || h.EndsWith(".challenges.cloudflare.com", StringComparison.Ordinal)) return true;
		return h == "www.google.com" && u.AbsolutePath.StartsWith("/recaptcha", StringComparison.Ordinal);
	}
	/// <summary>Google / Apple sign-in is blocked by Google / Apple inside embedded views (same rule as WgConfig); no UA spoofing.</summary>
	internal static bool SocialBlocked(string url) => WgConfig.SocialBlocked(url);
	internal const string SocialText =
		"ورود با گوگل/اپل داخل برنامه ممکن نیست (خودشان اجازه نمی‌دهند). با ایمیل و رمز Veilora همین‌جا وارد شوید؛ " +
		"اگر حسابتان فقط با گوگل ساخته شده، «مرورگر خارجی» را بزنید و آن‌جا برای حسابتان رمز بگذارید، بعد همین‌جا با آن رمز وارد شوید تا لینک اشتراک خودش گرفته شود.";
	internal static string SiteSteps =>
		"۱) در سایت رسمی Veilora (my.veilora.net) با حساب خودتان وارد شوید (اگر سایت باز نشد، اول RahVPN را با روش دیگری مثل «خودکار» وصل کنید).\n" +
		"۲) بعد از ورود، لینک اشتراک حسابتان را RahVPN خودش از همین صفحه می‌گیرد و این پنجره خودش بسته می‌شود؛ چیزی را کپی یا وارد نکنید.\n" +
		"۳) ورود با گوگل/اپل داخل برنامه ممکن نیست (خودشان اجازه نمی‌دهند)؛ با ایمیل و رمز وارد شوید یا «مرورگر خارجی» را بزنید.\n" +
		"رمز شما در RahVPN ذخیره نمی‌شود؛ فقط لینک اشتراک رمزگذاری‌شده روی همین کامپیوتر می‌ماند. بعد فقط «اتصال» را بزنید.";
	internal const string CapturedText = "Veilora: لینک اشتراک خودش گرفته و رمزگذاری‌شده ذخیره شد؛ فقط «اتصال» را بزنید";

	/// <summary>
	/// Is this the account's subscription link? https on veilora.net whose path has a sub/subscription segment (the
	/// usual panel shapes: /sub/&lt;token&gt;, /api/sub/…, /subscription/…) or whose query carries a token/key on such a
	/// path. Look-alike hosts (veilora.net.evil.example, notveilora.net), http and ordinary site pages → no. The token
	/// itself is never inspected beyond being present, and never logged.
	/// </summary>
	internal static bool IsSubscriptionUrl(string url)
	{
		if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u) || u.Scheme != "https") return false;
		if (!VeilHost(u.Host.ToLowerInvariant())) return false;
		string path = u.AbsolutePath.ToLowerInvariant();
		var seg = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
		bool subPath = seg.Any(s => s == "sub" || s == "subscription" || s == "subscribe" || s.StartsWith("sub-", StringComparison.Ordinal) || s.StartsWith("sub_", StringComparison.Ordinal));
		if (!subPath) return false;
		// a bare /sub page with nothing after it and no token query is a page, not the account link
		bool tail = seg.Length > 1 && seg.SkipWhile(s => s != "sub" && s != "subscription" && s != "subscribe").Skip(1).Any(s => s.Length >= 4);
		string q = (u.Query ?? "").ToLowerInvariant();
		bool tokenQuery = q.Contains("token=") || q.Contains("key=") || q.Contains("uuid=") || q.Contains("id=");
		return tail || tokenQuery;
	}

	// ── servers ──
	internal sealed class Server
	{
		internal FreeConfig.Link Link; internal string Name, Cc; internal bool IsCdn, XhttpReality;
		internal string Host => Link.Host; internal int Port_ => Link.Port;
	}
	/// <summary>Every usable VLESS server of a subscription body (plain or whole-base64, FreeConfig.ParseAll), in
	/// subscription order. Non-VLESS links are skipped; VLESS+XHTTP+Reality is flagged (it ranks first).</summary>
	internal static List<Server> ParseServers(string body)
	{
		var r = new List<Server>();
		foreach (var l in FreeConfig.ParseAll(body ?? ""))
		{
			if (l.Proto != "vless") continue;
			string name = CleanName(l.Name);
			r.Add(new Server
			{
				Link = l, Name = name, Cc = CountryOf(l.Name, l.Host), // raw remark: the flag emoji is the country
				IsCdn = IsCdnName(name) || IsCdnName(l.Host),
				XhttpReality = l.Outbound.Contains("\"network\":\"xhttp\"") && l.Outbound.Contains("\"security\":\"reality\""),
			});
		}
		return r;
	}
	/// <summary>Remark → display name: control chars and flag emoji out, capped (a remark is untrusted panel text).</summary>
	internal static string CleanName(string name)
	{
		var sb = new StringBuilder();
		foreach (char ch in name ?? "")
		{
			if (char.IsControl(ch)) continue;
			if (ch >= '\uD83C' && ch <= '\uD83E') continue; // surrogate halves of flags / pictographs (pair is dropped whole)
			if (char.IsSurrogate(ch)) continue;
			sb.Append(ch);
		}
		string s = Regex.Replace(sb.ToString(), @"\s+", " ").Trim(' ', '-', '|', '•', '·');
		return s.Length > 60 ? s.Substring(0, 60).Trim() : s;
	}
	/// <summary>A CDN variant: «cdn» as a word/part in the remark or host (cdn-de, DE CDN, de.cdn.…).</summary>
	internal static bool IsCdnName(string s) =>
		!string.IsNullOrEmpty(s) && Regex.IsMatch(s, @"(?i)(^|[^a-z])cdn([^a-z]|$)");
	/// <summary>Country of a server from its remark: flag emoji first, then an English country name, then a standalone
	/// uppercase two-letter code, then a host label that is exactly a code (de.…). "" = unknown. IR is kept (ranked out).</summary>
	internal static string CountryOf(string name, string host)
	{
		// flag emoji: two regional indicators U+1F1E6..U+1F1FF (surrogate pairs D83C DDE6..)
		string raw = name ?? "";
		for (int i = 0; i + 3 < raw.Length; i++)
			if (raw[i] == '\uD83C' && raw[i + 2] == '\uD83C'
				&& raw[i + 1] >= '\uDDE6' && raw[i + 1] <= '\uDDFF' && raw[i + 3] >= '\uDDE6' && raw[i + 3] <= '\uDDFF')
				return new string(new[] { (char)('A' + raw[i + 1] - '\uDDE6'), (char)('A' + raw[i + 3] - '\uDDE6') });
		string low = " " + Regex.Replace(raw.ToLowerInvariant(), @"[^a-z]+", " ") + " ";
		foreach (var (cc, words) in CountryWords)
			if (low.Contains(" " + words + " ")) return cc;
		foreach (Match m in Regex.Matches(raw, @"(?<![A-Za-z])([A-Z]{2})(?![A-Za-z])"))
		{
			string cc = m.Groups[1].Value;
			if (cc != "CD" && KnownCc(cc)) return cc; // «CDN» never matches (3 letters); CD itself is not a Veilora exit guess
		}
		foreach (var label in (host ?? "").ToLowerInvariant().Split('.'))
			if (label.Length == 2 && KnownCc(label.ToUpperInvariant())) return label.ToUpperInvariant();
		return "";
	}
	static bool KnownCc(string cc) => FreeConfig.Countries.Any(c => c.Code == cc) || cc == "IR" || cc == "UK";
	static readonly (string Cc, string Words)[] CountryWords =
	{
		("DE", "germany"), ("DE", "frankfurt"), ("NL", "netherlands"), ("NL", "amsterdam"), ("GB", "united kingdom"), ("GB", "england"), ("GB", "london"),
		("FR", "france"), ("FR", "paris"), ("US", "united states"), ("US", "usa"), ("US", "america"), ("CA", "canada"), ("CH", "switzerland"),
		("SE", "sweden"), ("FI", "finland"), ("NO", "norway"), ("DK", "denmark"), ("AT", "austria"), ("BE", "belgium"), ("ES", "spain"),
		("IT", "italy"), ("PL", "poland"), ("CZ", "czechia"), ("TR", "turkey"), ("AE", "uae"), ("AE", "dubai"), ("SG", "singapore"),
		("JP", "japan"), ("KR", "korea"), ("HK", "hong kong"), ("IN", "india"), ("AU", "australia"), ("RU", "russia"), ("UA", "ukraine"),
		("IR", "iran"), ("KZ", "kazakhstan"), ("AM", "armenia"), ("GE", "georgia"), ("AZ", "azerbaijan"),
	};

	/// <summary>Saved pick: "" = auto, "CC:DE" = that country first, "SRV:&lt;name&gt;" = that server first. Junk → auto.</summary>
	internal static string NormalizePick(string v)
	{
		v = (v ?? "").Trim();
		if (v.StartsWith("CC:", StringComparison.OrdinalIgnoreCase))
		{
			string cc = v.Substring(3).Trim().ToUpperInvariant();
			return cc.Length == 2 && cc.All(char.IsLetter) ? "CC:" + cc : "";
		}
		if (v.StartsWith("SRV:", StringComparison.OrdinalIgnoreCase))
		{
			string n = CleanName(v.Substring(4));
			return n.Length > 0 ? "SRV:" + n : "";
		}
		return "";
	}
	/// <summary>
	/// Connect order: the pick first (exact server, else its country, else auto), then CDN mode (on = CDN variants
	/// first, off = direct/non-CDN first; the other kind stays as warm backups), then VLESS+XHTTP+Reality, then
	/// nearest region to Iran (GhostPlan.RegionRank), then name. Iranian exits are dropped unless nothing else exists.
	/// </summary>
	internal static List<Server> Ranked(List<Server> servers, string pick, bool cdnOn)
	{
		var all = (servers ?? new List<Server>()).Where(s => s != null && s.Link != null).ToList();
		var foreign = all.Where(s => s.Cc != "IR").ToList();
		var pool = foreign.Count > 0 ? foreign : all;
		pick = NormalizePick(pick);
		int PickGroup(Server s) =>
			pick.StartsWith("SRV:") ? (string.Equals(s.Name, pick.Substring(4), StringComparison.OrdinalIgnoreCase) ? 0 : 1)
			: pick.StartsWith("CC:") ? (s.Cc == pick.Substring(3) ? 0 : 1) : 0;
		return pool.OrderBy(PickGroup)
			.ThenBy(s => cdnOn ? (s.IsCdn ? 0 : 1) : (s.IsCdn ? 1 : 0))
			.ThenBy(s => s.XhttpReality ? 0 : 1)
			.ThenBy(s => GhostPlan.RegionRank(s.Cc))
			.ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
			.ToList();
	}
	/// <summary>Picker options from the last known server list: auto, each country present, then each named server.</summary>
	internal static Opt[] PickOptions(List<Server> known, string saved)
	{
		var list = new List<Opt> { new("", "خودکار (پیشنهادی)", "بهترین سرور Veilora؛ نزدیک‌ترین منطقه به ایران اول", "خودکار؛ نزدیک‌ترین منطقه") };
		var ks = known ?? new List<Server>();
		foreach (var cc in ks.Select(s => s.Cc).Where(c => c.Length == 2).Distinct().OrderBy(c => c, StringComparer.Ordinal))
			list.Add(new Opt("CC:" + cc, "کشور " + cc, "اول سرورهای Veilora در " + cc, "فقط " + cc + " اول"));
		foreach (var s in ks.Where(s => s.Name.Length > 0).GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
			list.Add(new Opt("SRV:" + s.Name, s.Name + (s.IsCdn ? " (CDN)" : ""), "همین سرور اول؛ بقیه پشتیبان گرم", "همین سرور اول"));
		string cur = NormalizePick(saved);
		if (cur.Length > 0 && list.All(o => o.Id != cur)) list.Add(new Opt(cur, cur.Substring(4), "انتخاب ذخیره‌شده", "انتخاب ذخیره‌شده"));
		return list.ToArray();
	}
	/// <summary>Known-server cache line (name, cc, cdn — no link, no host): "name\tcc\tcdn".</summary>
	internal static string KnownLine(Server s) => (s.Name ?? "").Replace('\t', ' ') + "\t" + s.Cc + "\t" + (s.IsCdn ? "1" : "0");
	internal static List<Server> ParseKnown(IEnumerable<string> lines)
	{
		var r = new List<Server>();
		foreach (var line in lines ?? new string[0])
		{
			var f = (line ?? "").Split('\t');
			if (f.Length != 3 || f[0].Trim().Length == 0) continue;
			r.Add(new Server { Name = f[0].Trim(), Cc = f[1].Trim().ToUpperInvariant(), IsCdn = f[2].Trim() == "1" });
		}
		return r;
	}

	// ── quota (subscription-userinfo header) ──
	internal sealed class QuotaInfo { internal long Used, Total, Expire; }
	/// <summary>«upload=…; download=…; total=…; expire=…» → used/total/expire; null = header absent/unusable.</summary>
	internal static QuotaInfo ParseUserinfo(string header)
	{
		if (string.IsNullOrWhiteSpace(header)) return null;
		long up = 0, down = 0, total = 0, expire = 0; bool any = false;
		foreach (var part in header.Split(';'))
		{
			var kv = part.Split(new[] { '=' }, 2);
			if (kv.Length != 2 || !long.TryParse(kv[1].Trim(), out long v) || v < 0) continue;
			switch (kv[0].Trim().ToLowerInvariant())
			{
				case "upload": up = v; any = true; break;
				case "download": down = v; any = true; break;
				case "total": total = v; any = true; break;
				case "expire": expire = v; any = true; break;
			}
		}
		return any ? new QuotaInfo { Used = up + down, Total = total, Expire = expire } : null;
	}
	/// <summary>One header value from a raw HTTP head (case-insensitive); null = absent.</summary>
	internal static string HeaderValue(string head, string name)
	{
		foreach (var line in (head ?? "").Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
		{
			int c = line.IndexOf(':');
			if (c > 0 && string.Equals(line.Substring(0, c).Trim(), name, StringComparison.OrdinalIgnoreCase))
				return line.Substring(c + 1).Trim();
		}
		return null;
	}
	internal static bool QuotaGone(QuotaInfo q, long nowSec) =>
		q != null && ((q.Total > 0 && q.Used >= q.Total) || (q.Expire > 0 && q.Expire <= nowSec));
	/// <summary>Quota line like GhostPlan.QuotaTextOf: remaining of total, used, and the expiry date when known.</summary>
	internal static string QuotaText(QuotaInfo q, long nowSec)
	{
		if (q == null) return null;
		string exp = q.Expire > 0 ? "؛ انقضا " + DateTimeOffset.FromUnixTimeSeconds(q.Expire).UtcDateTime.ToString("yyyy-MM-dd") : "";
		if (q.Total <= 0) return $"سهمیهٔ Veilora نامحدود است (مصرف {q.Used / 1073741824.0:0.#} گیگابایت){exp}";
		double left = Math.Max(0, q.Total - q.Used) / 1073741824.0;
		return $"{left:0.#} از {q.Total / 1073741824.0:0.#} گیگابایت Veilora مانده (مصرف {q.Used / 1073741824.0:0.#} گیگابایت){exp}";
	}
	/// <summary>Last quota on disk (no secrets): "used total expire atSec".</summary>
	internal static string QuotaStoreText(QuotaInfo q, long atSec) => q.Used + " " + q.Total + " " + q.Expire + " " + atSec;
	internal static QuotaInfo ParseQuotaStore(string text)
	{
		var f = (text ?? "").Trim().Split(' ');
		if (f.Length != 4 || !long.TryParse(f[0], out var u) || !long.TryParse(f[1], out var t)
			|| !long.TryParse(f[2], out var e) || !long.TryParse(f[3], out _) || u < 0 || t < 0) return null;
		return new QuotaInfo { Used = u, Total = t, Expire = e };
	}

	// ── xray ──
	/// <summary>
	/// One server's xray outbound: FreeConfig's VLESS outbound, with the XHTTP «extra» object of the link injected
	/// into xhttpSettings (panels put padding/session settings there; FreeConfig ignores the parameter) and any
	/// xtls flow dropped on XHTTP (vision flow is TCP-only and xray refuses it on xhttp).
	/// </summary>
	internal static string Outbound(Server s, string tag)
	{
		if (s?.Link == null) return null;
		string o = FreeConfig.OutboundOf(s.Link, tag);
		if (o.Contains("\"network\":\"xhttp\""))
		{
			o = Regex.Replace(o, @",""flow"":""[^""]*""", "");
			string extra = ExtraOf(s.Link.Raw);
			if (extra != null) o = InjectExtra(o, extra);
		}
		return o;
	}
	/// <summary>The link's extra= JSON object (validated with MiniJson, size-capped); null = none/invalid.</summary>
	internal static string ExtraOf(string rawLink)
	{
		string s = rawLink ?? "";
		int q = s.IndexOf('?'); if (q < 0) return null;
		string query = s.Substring(q + 1); int h = query.IndexOf('#'); if (h >= 0) query = query.Substring(0, h);
		foreach (var kv in query.Split('&'))
		{
			int e = kv.IndexOf('=');
			if (e <= 0 || !string.Equals(kv.Substring(0, e), "extra", StringComparison.OrdinalIgnoreCase)) continue;
			string v;
			try { v = Uri.UnescapeDataString(kv.Substring(e + 1)); } catch { return null; }
			v = v.Trim();
			if (v.Length == 0 || v.Length > 4096 || v[0] != '{') return null;
			try { return MiniJson.Parse(v) is Dictionary<string, object> ? v : null; } catch { return null; }
		}
		return null;
	}
	static string InjectExtra(string outbound, string extra)
	{
		int i = outbound.IndexOf("\"xhttpSettings\":{", StringComparison.Ordinal);
		if (i < 0) return outbound;
		int start = i + "\"xhttpSettings\":".Length, depth = 0; bool str = false, esc = false;
		for (int k = start; k < outbound.Length; k++)
		{
			char ch = outbound[k];
			if (esc) { esc = false; continue; }
			if (ch == '\\' && str) { esc = true; continue; }
			if (ch == '"') str = !str;
			else if (!str && ch == '{') depth++;
			else if (!str && ch == '}' && --depth == 0)
				return outbound.Substring(0, k) + ",\"extra\":" + extra + outbound.Substring(k);
		}
		return outbound;
	}
	/// <summary>
	/// Connection engine: SOCKS on port → leastLoad balancer over the pick (v-0) and up to Backups warm backups,
	/// observatory-probed (FreeConfig.EngineConfig shape, tags v-*). DNS over DoH so xray never asks the
	/// TUN-hijacked system DNS for a server host name (GhostPlan.XrayConfig rule).
	/// </summary>
	internal static string XrayConfig(List<Server> ranked, int port = Port)
	{
		var use = (ranked ?? new List<Server>()).Take(1 + Backups).ToList();
		if (use.Count == 0 || port < 1 || port > 65535) return null;
		var sb = new StringBuilder("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"},");
		sb.Append("\"dns\":{\"servers\":[\"https://1.1.1.1/dns-query\"],\"queryStrategy\":\"UseIPv4\"},");
		sb.Append("\"inbounds\":[{\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":").Append(port)
			.Append(",\"settings\":{\"udp\":true,\"auth\":\"noauth\"},\"sniffing\":{\"enabled\":true,\"destOverride\":[\"http\",\"tls\"],\"routeOnly\":true},\"tag\":\"socks-in\"}],");
		sb.Append("\"outbounds\":[").Append(string.Join(",", use.Select((s, i) => Outbound(s, "v-" + i)))).Append("],");
		sb.Append("\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[{\"type\":\"field\",\"inboundTag\":[\"socks-in\"],\"balancerTag\":\"veil\"}],");
		sb.Append("\"balancers\":[{\"tag\":\"veil\",\"selector\":[\"v-\"],\"fallbackTag\":\"v-0\",\"strategy\":{\"type\":\"leastLoad\",\"settings\":{\"expected\":1,\"costs\":[");
		sb.Append(string.Join(",", use.Select((s, i) => "{\"regexp\":false,\"match\":\"v-" + i + "\",\"value\":" + FreeConfig.Cost(i) + "}")));
		sb.Append("]}}}]},");
		sb.Append("\"observatory\":{\"subjectSelector\":[\"v-\"],\"probeUrl\":").Append(FreeConfig.J(FreeConfig.ObserveUrl))
			.Append(",\"probeInterval\":").Append(FreeConfig.J(FreeConfig.ObserveInterval)).Append(",\"enableConcurrency\":true}}");
		return sb.ToString();
	}
	/// <summary>IPv4 server hosts as «x/32» route excludes (kept outside the TUN, GhostPlan.PeerExclude rule).</summary>
	internal static string[] PeerExcludes(List<Server> ranked) =>
		(ranked ?? new List<Server>()).Take(1 + Backups).Select(s => s.Host)
			.Where(h => System.Net.IPAddress.TryParse(h ?? "", out var ip)
				&& ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
				&& ip.GetAddressBytes()[0] != 0 && ip.GetAddressBytes()[0] != 127)
			.Select(h => h + "/32").Distinct().ToArray();
}
