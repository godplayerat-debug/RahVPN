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
	/// <summary>SOCKS port of the connection engine (xray). Free: 10880 = Cloudflare front, 10812-10866 taken.</summary>
	internal const int EnginePort = 10890;
	/// <summary>First SOCKS port of the stage-2 scan xray (one inbound per config).</summary>
	internal const int ScanBasePort = 46100;
	/// <summary>
	/// 0.12.2-pro-panels: first port of a stage-2 scan: <paramref name="want"/> when all <paramref name="count"/> ports are free, else the next
	/// range up (steps of ScanRangeStep, ScanRangeTries times); <paramref name="want"/> again when none is free (xray then reports the bind error).
	/// </summary>
	internal static int PickScanBase(int want, int count, Func<int, bool> free)
	{
		for (int k = 0; k < ScanRangeTries; k++)
		{
			int b = want + k * ScanRangeStep;
			if (Enumerable.Range(b, Math.Max(1, count)).All(p => free == null || free(p))) return b;
		}
		return want;
	}
	internal const int ScanRangeStep = 64, ScanRangeTries = 6;
	/// <summary>Real check: can 127.0.0.1:port be bound now (exclusive)?</summary>
	internal static bool PortFreeNow(int port)
	{
		try { var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port) { ExclusiveAddressUse = true }; l.Start(); l.Stop(); return true; }
		catch { return false; }
	}
	/// <summary>Warm backups next to the best in the connection engine.</summary>
	internal const int Backups = 3;
	/// <summary>Stage-1 pool cap (the US list has ~1400 configs) and handshakes in flight at once.</summary>
	internal const int PoolCap = 300, Stage1Parallel = 48;
	/// <summary>Exit-country check of stage 2: Cloudflare's trace through the config (loc=).</summary>
	internal const string ProbeHost = "www.cloudflare.com", ProbePath = "/cdn-cgi/trace";
	/// <summary>Engine balancer: observatory probe (alive / RTT of the best and its backups).</summary>
	internal const string ObserveUrl = "https://www.gstatic.com/generate_204", ObserveInterval = "10s";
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
	/// <summary>«خودکار»: lists of these countries together (big, near Iran, not the 385 KB US list); any non-Iranian exit counts.</summary>
	internal static readonly string[] AutoCodes = { "DE", "NL", "GB", "FR", "SE", "FI", "CH", "CA" };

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
		/// <summary>TLS / REALITY in front (stage 1 does a TLS handshake with this SNI); null = plain TCP.</summary>
		internal string TlsSni;
		/// <summary>0.12.2-pro-panels: «packets,length,interval» of a BPB link's fragment= (only links of the BPB list), else null.</summary>
		internal string Fragment;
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
	internal static List<Link> ParseAll(string text) => ParseAll(text, false);
	internal static List<Link> ParseAll(string text, bool bpbFragment)
	{
		var r = new List<Link>(); var seen = new HashSet<string>();
		if (string.IsNullOrEmpty(text)) return r;
		var t = text.Trim();
		// a whole base64 subscription (common format) → decode first
		if (!t.Contains("://") && TryB64(t.Replace("\r", "").Replace("\n", "")) is string dec && dec.Contains("://")) text = dec;
		foreach (var raw in text.Split('\n'))
		{
			var l = Parse(raw, bpbFragment);
			if (l != null && seen.Add(l.Key)) r.Add(l);
		}
		return r;
	}

	/// <summary>One link → Link with its Xray outbound (tag "TAG"), or null when unsupported / malformed.</summary>
	/// <param name="bpbFragment">0.12.2-pro-panels: honour «fragment=packets,length,interval» (the «کانفیگ‌های BPB» list and the config builder only).</param>
	internal static Link Parse(string line) => Parse(line, false);
	internal static Link Parse(string line, bool bpbFragment)
	{
		var s = (line ?? "").Trim();
		if (s.Length == 0 || s.StartsWith("#")) return null;
		try
		{
			Link l = s.StartsWith("vless://", StringComparison.OrdinalIgnoreCase) ? Vless(s, "vless", bpbFragment)
				: s.StartsWith("trojan://", StringComparison.OrdinalIgnoreCase) ? Vless(s, "trojan", bpbFragment)
				: s.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase) ? Vmess(s)
				: s.StartsWith("ss://", StringComparison.OrdinalIgnoreCase) ? Ss(s)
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
	static Link Vless(string s, string proto, bool bpbFragment = false)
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
		var stream = Stream(G(p, "type", "tcp"), G(p, "path", ""), G(p, "host", ""), G(p, "serviceName", ""), G(p, "mode", ""), G(p, "headerType", ""),
			sec, G(p, "sni", G(p, "peer", "")), G(p, "fp", ""), G(p, "alpn", ""), G(p, "pbk", ""), G(p, "sid", ""), G(p, "spx", ""),
			G(p, "allowInsecure", G(p, "insecure", "0")) == "1", host, out string sni);
		if (stream == null) return null;
		string flow = G(p, "flow", "");
		if (flow != "" && flow != "xtls-rprx-vision" && flow != "xtls-rprx-vision-udp443") return null;
		// 0.12.2-pro-panels: BPB fragment (Xray freedom «fragment» reached through sockopt.dialerProxy); a malformed value → the link is not used
		string frag = null;
		if (bpbFragment && G(p, "fragment", "") != "")
		{
			frag = FragmentOf(G(p, "fragment", ""));
			if (frag == null) return null;
			stream = stream.Substring(0, stream.Length - 1) + ",\"sockopt\":{\"dialerProxy\":\"frag-TAG\"}}";
		}
		string settings = proto == "vless"
			? "{\"vnext\":[{\"address\":" + J(host) + ",\"port\":" + port + ",\"users\":[{\"id\":" + J(cred) + ",\"encryption\":\"none\"" + (flow != "" ? ",\"flow\":" + J(flow) : "") + "}]}]}"
			: "{\"servers\":[{\"address\":" + J(host) + ",\"port\":" + port + ",\"password\":" + J(cred) + "}]}";
		return new Link { Proto = proto, Host = host, Port = port, Name = Name(s), TlsSni = sni, Fragment = frag,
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
		string tls = G(d, "tls", "").ToLowerInvariant(); string sec = tls == "tls" ? "tls" : tls == "reality" ? "reality" : "none";
		var stream = Stream(G(d, "net", "tcp"), G(d, "path", ""), G(d, "host", ""), G(d, "path", ""), G(d, "mode", ""), G(d, "type", ""),
			sec, G(d, "sni", ""), G(d, "fp", ""), G(d, "alpn", ""), G(d, "pbk", ""), G(d, "sid", ""), G(d, "spx", ""), false, host, out string sni);
		if (stream == null) return null;
		int.TryParse(G(d, "aid", "0"), out int aid);
		string scy = G(d, "scy", "auto"); if (scy == "") scy = "auto";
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

	/// <summary>Xray streamSettings for a transport + security, or null when unsupported (kcp, quic, h2, unknown). sni = TLS SNI for stage 1.</summary>
	static string Stream(string net, string path, string host, string service, string mode, string header, string sec, string sni, string fp, string alpn,
		string pbk, string sid, string spx, bool insecure, string address, out string tlsSni)
	{
		tlsSni = null;
		net = (net ?? "tcp").ToLowerInvariant(); if (net == "" || net == "raw") net = "tcp";
		if (net == "splithttp") net = "xhttp";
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

	internal static string OutboundOf(Link l, string tag)
	{
		var o = l.Outbound.Replace("\"tag\":\"TAG\"", "\"tag\":" + J(tag));
		if (l.Fragment == null) return o;
		// 0.12.2-pro-panels: the fragment outbound «frag-<tag>» (never matched by the «f-» / «s-» selectors) the config dials through
		var f = l.Fragment.Split(',');
		return o.Replace("\"dialerProxy\":\"frag-TAG\"", "\"dialerProxy\":" + J("frag-" + tag))
			+ ",{\"protocol\":\"freedom\",\"settings\":{\"fragment\":{\"packets\":" + J(f[0]) + ",\"length\":" + J(f[1]) + ",\"interval\":" + J(f[2]) + "}},\"tag\":" + J("frag-" + tag) + "}";
	}
	/// <summary>0.12.2-pro-panels: BPB «fragment=» value «packets,length,interval» (packets tlshello or n-m; length / interval n or n-m) normalised, else null.</summary>
	internal static string FragmentOf(string v)
	{
		var p = (v ?? "").Split(',').Select(x => x.Trim()).ToArray();
		if (p.Length != 3) return null;
		bool range(string x, int min) { var a = x.Split('-'); if (a.Length > 2) return false; int lo = 0, hi = 0; return int.TryParse(a[0], NumberStyles.None, CultureInfo.InvariantCulture, out lo) && (a.Length == 1 || int.TryParse(a[1], NumberStyles.None, CultureInfo.InvariantCulture, out hi)) && lo >= min && (a.Length == 1 || hi >= lo); }
		if (p[0] != "tlshello" && !range(p[0], 1)) return null;
		if (!range(p[1], 1) || !range(p[2], 0)) return null;
		return string.Join(",", p);
	}

	/// <summary>Stage-2 scan xray: one SOCKS inbound per config (port basePort+i) routed to its own outbound «s-i»; DNS via 1.1.1.1.</summary>
	internal static string ScanConfig(IList<Link> links, int basePort)
	{
		var sb = new StringBuilder("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"},\"dns\":{\"servers\":[\"1.1.1.1\",\"8.8.8.8\"]},\"inbounds\":[");
		sb.Append(string.Join(",", links.Select((l, i) => "{\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":" + (basePort + i) + ",\"settings\":{\"udp\":false},\"tag\":\"in-" + i + "\"}")));
		sb.Append("],\"outbounds\":[").Append(string.Join(",", links.Select((l, i) => OutboundOf(l, "s-" + i))));
		sb.Append("],\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[");
		sb.Append(string.Join(",", links.Select((l, i) => "{\"type\":\"field\",\"inboundTag\":[\"in-" + i + "\"],\"outboundTag\":\"s-" + i + "\"}")));
		sb.Append("]}}");
		return sb.ToString();
	}

	/// <summary>
	/// Connection engine: SOCKS on port → balancer over the best (f-0) and up to Backups warm backups (f-1…). leastLoad with expected 1 and
	/// costs 1, 4, 9, 16 (Xray weighs RTT × √cost): the best carries traffic while it is alive and not more than 2× slower than a backup;
	/// the observatory probes all of them every ObserveInterval, so a dead best is replaced by the next backup at once. f-0 is also the
	/// fallback before the first probe.
	/// </summary>
	/// <param name="dialVia">0.12.0-free-route: SOCKS port every free server is dialed through (Outline / ByeDPI «کانفیگ رایگان» exit:
	/// rah-outline's bypass), 0 = straight from the user's internet. xray proxySettings with transportLayer keeps each config's own TLS / transport.</param>
	internal static string EngineConfig(IList<Link> ranked, int port, int dialVia = 0)
	{
		var use = ranked.Take(1 + Backups).ToList();
		var sb = new StringBuilder("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"},\"dns\":{\"servers\":[\"1.1.1.1\",\"8.8.8.8\"]},");
		sb.Append("\"inbounds\":[{\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":" + port + ",\"settings\":{\"udp\":true},\"sniffing\":{\"enabled\":true,\"destOverride\":[\"http\",\"tls\"],\"routeOnly\":true},\"tag\":\"socks-in\"}],");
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
	/// <summary>0.12.2-pro-panels: the server hosts the engine xray dials (the same best + warm backups as EngineConfig), for the TUN's DNS bypass.</summary>
	internal static string[] EngineHosts(IList<Link> ranked) => (ranked ?? new List<Link>()).Take(1 + Backups).Select(l => l.Host).Where(h => !string.IsNullOrEmpty(h)).Distinct().ToArray();
	/// <summary>0.12.0-free-route: tag of the SOCKS outbound the free servers are dialed through (not matched by the balancer's «f-» selector).</summary>
	internal const string ViaTag = "via";
	internal static string Via(string outbound, int dialVia) => dialVia <= 0 || string.IsNullOrEmpty(outbound) || outbound[0] != '{' ? outbound
		: "{\"proxySettings\":{\"tag\":\"" + ViaTag + "\",\"transportLayer\":true}," + outbound.Substring(1);
	/// <summary>Balancer cost of rank i (Xray weighs RTT × √cost → 1×, 2×, 3×, 4×).</summary>
	internal static int Cost(int rank) => (rank + 1) * (rank + 1);

	// ── budget ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
	internal sealed class Budget
	{
		internal int TotalMs, FetchMs, Stage2Count, Stage3Count; internal bool Full;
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
		return new Budget
		{
			TotalMs = ms, Full = full, FetchMs = Math.Min(8000, ms * 3 / 10),
			Stage2Count = scanSec <= 0 ? 48 : scanSec >= 30 ? 32 : scanSec >= 20 ? 20 : 12,
			Stage3Count = full ? 5 : 3,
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
	/// Final score (lower is better): real request delay + time the 256 KB download took (or 3 s when it did not finish / was not run) −
	/// history bonus. Download measured = it counts; a config that never finished it ranks after one that did at the same delay.
	/// </summary>
	internal static double Score(int delayMs, long bytes, int dlMs, int bonus)
	{
		double dl = bytes >= RaceJudge.BwBytes && dlMs > 0 ? dlMs : 3000 + (bytes > 0 ? 0 : 1000);
		return delayMs + dl - bonus;
	}
}
