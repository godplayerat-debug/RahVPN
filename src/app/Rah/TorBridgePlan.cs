using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Rah;

/// <summary>
/// 0.13.0: پل‌های Tor و WebTunnel — تجزیه و اعتبارسنجی سخت‌گیرانهٔ خط پل (webtunnel با url=/ver=، obfs4 با cert=، snowflake، meek_lite، پل ساده)،
/// برنامهٔ درخواست BridgeDB/Moat (circumvention API: settings/defaults/builtin — فقط URL و بدنهٔ JSON، بدون شبکه)، ترتیب ترجیح حمل‌کننده‌ها،
/// سطرهای torrc پل‌ها و متن‌های فارسی لاگ. منطق خالص است (بدون دیسک و شبکه) تا در fenixtortest آزموده شود؛ سیم‌کشی در Engines/TorPlan با والد است.
/// lyrebird.exe باندل (Expert Bundle 16.0.4) هر چهار حمل‌کنندهٔ webtunnel/obfs4/snowflake/meek_lite را دارد؛ obfs3/scramblesuit قدیمی‌اند و lyrebird نداردشان.
/// </summary>
internal static class TorBridgePlan
{
	// کدهای خطا (Err.cs همین‌ها را برمی‌گرداند؛ E170–E172 در TorPlan/Errors موجودند)
	internal const string InvalidBridge = "E173"; // خط پل واردشده/دریافتی نامعتبر است (url/cert/اثرانگشت/آدرس)
	internal const string BridgeFetch = "E174";   // دریافت پل تازه از BridgeDB/Moat ناموفق بود (شبکه/HTTP/پاسخ بی‌پل)

	/// <summary>متن فارسی هر کد.</summary>
	internal static string Text(string code) => code switch
	{
		InvalidBridge => "خط پل Tor نامعتبر است",
		BridgeFetch => "دریافت پل تازه از BridgeDB ناموفق بود",
		_ => "خطای پل Tor",
	};

	/// <summary>
	/// ترتیب ترجیح برای ایران: webtunnel (شبیه HTTPS معمولی با URL محرمانه و دامنهٔ خصوصی، عمومی نیست) ← snowflake (WebRTC پشت CDN) ←
	/// obfs4 (دادهٔ تصادفی ولی IP پل قابل بستن است) ← meek_lite (پشت CDN ولی کند) ← پل ساده (بدون پنهان‌سازی).
	/// </summary>
	internal static readonly string[] Preference = { "webtunnel", "snowflake", "obfs4", "meek_lite", "vanilla" };

	/// <summary>حمل‌کننده‌هایی که lyrebird باندل اجرا می‌کند؛ obfs3/scramblesuit فقط تجزیه می‌شوند و در torrc نمی‌آیند.</summary>
	internal static readonly string[] Lyrebird = { "webtunnel", "obfs4", "snowflake", "meek_lite" };

	static readonly string[] Known = { "webtunnel", "obfs4", "snowflake", "meek_lite", "obfs3", "scramblesuit" };

	internal sealed class Bridge
	{
		internal string Transport;   // webtunnel/obfs4/snowflake/meek_lite/obfs3/scramblesuit/vanilla
		internal string Address;     // «IP:پورت» همان‌طور که در خط آمده (IPv6 با کروشه)
		internal string Host;        // IP بدون کروشه
		internal int Port;
		internal string Fingerprint; // ۴۰ رقم هگز با حروف بزرگ، یا null اگر در خط نبود
		internal List<KeyValuePair<string, string>> Args = new(); // به ترتیب خط، کلید با حروف کوچک
		internal string Line;        // خط نرمال‌شده (بدون «Bridge ») برای torrc
		internal string Arg(string k) { foreach (var a in Args) if (a.Key == k) return a.Value; return null; }
		internal bool Supported => Transport == "vanilla" || Lyrebird.Contains(Transport);
	}

	internal sealed class Report
	{
		internal List<Bridge> Bridges = new();
		internal int Rejected;                 // خط‌های غیرخالی نامعتبر
		internal int Duplicates;               // خط‌های معتبر تکراری
		internal List<string> Reasons = new(); // کد دلیل هر رد (بدون خود خط؛ url= webtunnel محرمانه است و نباید لاگ شود)
	}

	/// <summary>جای حمل‌کننده در Preference؛ ناشناخته = آخر.</summary>
	internal static int Rank(string transport)
	{
		int i = Array.IndexOf(Preference, Norm(transport));
		return i >= 0 ? i : Preference.Length;
	}

	/// <summary>نام حمل‌کنندهٔ نرمال: meek→meek_lite، حروف کوچک؛ null/خالی → vanilla.</summary>
	internal static string Norm(string transport)
	{
		var t = (transport ?? "").Trim().ToLowerInvariant();
		return t.Length == 0 ? "vanilla" : t == "meek" ? "meek_lite" : t;
	}

	/// <summary>مرتب‌سازی پایدار پل‌ها بر اساس Preference (ترتیب سرور داخل هر حمل‌کننده حفظ می‌شود).</summary>
	internal static List<Bridge> Sorted(IEnumerable<Bridge> bridges) =>
		(bridges ?? Enumerable.Empty<Bridge>()).OrderBy(b => Rank(b.Transport)).ToList();

	/// <summary>بهترین حمل‌کنندهٔ موجود در فهرست؛ خالی → null.</summary>
	internal static string BestTransport(IEnumerable<Bridge> bridges)
	{
		var s = Sorted(bridges);
		return s.Count > 0 ? s[0].Transport : null;
	}

	/// <summary>زنجیرهٔ تلاش: از حمل‌کنندهٔ انتخابی شروع می‌شود و بقیهٔ Preference را به ترتیب می‌آورد (برای fallback وقتی پل کار نکرد).</summary>
	internal static List<string> OrderFrom(string start)
	{
		int i = Array.IndexOf(Preference, Norm(start));
		if (i < 0) return Preference.ToList();
		return Preference.Skip(i).Concat(Preference.Take(i)).ToList();
	}

	/// <summary>حمل‌کنندهٔ بعدیِ امتحان‌نشده در زنجیرهٔ OrderFrom؛ همه امتحان شده‌اند → null.</summary>
	internal static string NextAfter(string start, IEnumerable<string> tried)
	{
		var done = new HashSet<string>((tried ?? Enumerable.Empty<string>()).Select(Norm));
		return OrderFrom(start).FirstOrDefault(t => !done.Contains(t));
	}

	// ───── تجزیه و اعتبارسنجی خط پل ─────

	/// <summary>
	/// یک خط پل → Bridge. «Bridge » ابتدای خط اختیاری است؛ meek به meek_lite نرمال می‌شود.
	/// سخت‌گیرانه‌تر از TorPlan.ParseBridges: اثرانگشت اگر هست باید ۴۰ هگز باشد، webtunnel/snowflake/meek_lite باید url=https داشته باشند،
	/// obfs4 باید cert= داشته باشد. why = کد دلیل رد (empty/transport/address/port/fingerprint/arg/url/ver/cert/iat-mode/ice/front).
	/// </summary>
	internal static bool TryParse(string raw, out Bridge bridge, out string why)
	{
		bridge = null; why = null;
		var s = (raw ?? "").Trim();
		if (s.StartsWith("Bridge ", StringComparison.OrdinalIgnoreCase)) s = s.Substring(7).Trim();
		if (s.Length == 0 || s.StartsWith("#")) { why = "empty"; return false; }
		var w = s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
		int i = 0;
		string transport = "vanilla";
		if (Known.Contains(Norm(w[0])) || Norm(w[0]) == "meek_lite") { transport = Norm(w[0]); i = 1; }
		else if (!LooksLikeAddress(w[0])) { why = "transport"; return false; }
		if (i >= w.Length || !ParseAddress(w[i], out string host, out int port, out why)) { why = why ?? "address"; return false; }
		var b = new Bridge { Transport = transport, Address = w[i], Host = host, Port = port };
		i++;
		if (i < w.Length && !w[i].Contains("="))
		{
			if (!IsFingerprint(w[i])) { why = "fingerprint"; return false; }
			b.Fingerprint = w[i].ToUpperInvariant(); i++;
		}
		for (; i < w.Length; i++)
		{
			int eq = w[i].IndexOf('=');
			if (eq <= 0 || eq == w[i].Length - 1) { why = "arg"; return false; }
			string k = w[i].Substring(0, eq).ToLowerInvariant(), v = w[i].Substring(eq + 1);
			if (!k.All(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-')) { why = "arg"; return false; }
			if (b.Arg(k) != null) { why = "arg"; return false; }
			b.Args.Add(new KeyValuePair<string, string>(k, v));
		}
		if (!ValidateArgs(b, out why)) return false;
		b.Line = (transport == "vanilla" ? "" : transport + " ") + b.Address
			+ (b.Fingerprint != null ? " " + b.Fingerprint : "")
			+ string.Concat(b.Args.Select(a => " " + a.Key + "=" + a.Value));
		bridge = b;
		return true;
	}

	static bool ValidateArgs(Bridge b, out string why)
	{
		why = null;
		string url = b.Arg("url");
		switch (b.Transport)
		{
			case "webtunnel":
				if (!HttpsUrl(url)) { why = "url"; return false; }
				string ver = b.Arg("ver");
				if (ver != null && !IsVersion(ver)) { why = "ver"; return false; }
				break;
			case "obfs4":
				if (!IsCert(b.Arg("cert"))) { why = "cert"; return false; }
				string iat = b.Arg("iat-mode");
				if (iat != null && iat != "0" && iat != "1" && iat != "2") { why = "iat-mode"; return false; }
				break;
			case "snowflake":
				if (!HttpsUrl(url)) { why = "url"; return false; }
				string fp = b.Arg("fingerprint");
				if (fp != null && (!IsFingerprint(fp) || (b.Fingerprint != null && !string.Equals(fp, b.Fingerprint, StringComparison.OrdinalIgnoreCase))))
				{ why = "fingerprint"; return false; }
				string ice = b.Arg("ice");
				if (ice != null && !ice.Split(',').All(x => x.StartsWith("stun:") || x.StartsWith("turn:") || x.StartsWith("turns:")))
				{ why = "ice"; return false; }
				if (!HostList(b.Arg("fronts")) || !HostList(b.Arg("front"))) { why = "front"; return false; }
				break;
			case "meek_lite":
				if (!HttpsUrl(url)) { why = "url"; return false; }
				if (!HostList(b.Arg("front"))) { why = "front"; return false; }
				break;
			case "vanilla":
				if (b.Args.Count > 0) { why = "arg"; return false; }
				break;
		}
		return true;
	}

	/// <summary>متن چندخطی (چسباندن کاربر یا پاسخ BridgeDB) → پل‌های معتبر یکتا + شمار ردشده‌ها. خط خالی/# شمرده نمی‌شود.</summary>
	internal static Report ParseAll(string text)
	{
		var r = new Report();
		var seen = new HashSet<string>(StringComparer.Ordinal);
		foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
		{
			if (TryParse(raw, out var b, out string why))
			{
				if (seen.Add(b.Line)) r.Bridges.Add(b); else r.Duplicates++;
			}
			else if (why != "empty") { r.Rejected++; r.Reasons.Add(why); }
		}
		return r;
	}

	static bool LooksLikeAddress(string s) => s.Contains(":") && (char.IsDigit(s[0]) || s[0] == '[');

	/// <summary>«IP:پورت» سخت‌گیرانه: IPv4 چهار عدد ۰–۲۵۵ بدون صفر پیشرو، IPv6 فقط با کروشه؛ نام دامنه قبول نیست (خط پل واقعی IP دارد).</summary>
	static bool ParseAddress(string s, out string host, out int port, out string why)
	{
		host = null; port = 0; why = "address";
		int i = s.LastIndexOf(':');
		if (i <= 0 || i == s.Length - 1) return false;
		if (!int.TryParse(s.Substring(i + 1), out port) || port < 1 || port > 65535) { why = "port"; return false; }
		string h = s.Substring(0, i);
		if (h.StartsWith("[") && h.EndsWith("]"))
		{
			h = h.Substring(1, h.Length - 2);
			if (!h.Contains(":") || !IPAddress.TryParse(h, out var ip6) || ip6.AddressFamily != AddressFamily.InterNetworkV6) return false;
		}
		else
		{
			var p = h.Split('.');
			if (p.Length != 4 || !p.All(x => x.Length >= 1 && x.Length <= 3 && x.All(char.IsDigit)
				&& (x.Length == 1 || x[0] != '0') && int.Parse(x) <= 255)) return false;
		}
		host = h; why = null;
		return true;
	}

	static bool IsFingerprint(string s) => s != null && s.Length == 40 && s.All(c =>
		(c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'));

	/// <summary>url= پل باید https با میزبان واقعی باشد؛ مسیر محرمانهٔ webtunnel مجاز است، userinfo و قطعه (#) نه.</summary>
	static bool HttpsUrl(string s) =>
		s != null && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == "https"
		&& u.Host.Length > 0 && u.UserInfo.Length == 0 && u.Fragment.Length == 0;

	static bool IsVersion(string s)
	{
		var p = (s ?? "").Split('.');
		return p.Length == 3 && p.All(x => x.Length > 0 && x.Length <= 4 && x.All(char.IsDigit));
	}

	/// <summary>cert= obfs4: base64 کامل (کلید عمومی؛ خط بریده‌شده در چت معمولاً همین‌جا لو می‌رود).</summary>
	static bool IsCert(string s) =>
		s != null && s.Length >= 40 && s.TrimEnd('=').All(c =>
			(c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '+' || c == '/');

	static bool HostList(string s) => s == null || s.Split(',').All(h =>
		h.Length > 0 && h.Contains(".") && h.All(c => char.IsLetterOrDigit(c) || c == '.' || c == '-'));

	// ───── BridgeDB / Moat (circumvention API) — فقط برنامهٔ درخواست، بدون شبکه ─────

	internal const string MoatBase = "https://bridges.torproject.org/moat/circumvention/";
	internal const string ContentType = "application/vnd.api+json";
	/// <summary>صفحهٔ دستی BridgeDB (کپچا) برای وقتی API در دسترس نیست؛ transport از Preference.</summary>
	internal const string BridgesPage = "https://bridges.torproject.org/bridges/?transport=";
	internal const string GetBridgesBot = "@GetBridgesBot"; // ربات تلگرام پل، وقتی سایت بسته است

	internal sealed class Request
	{
		internal string Method, Url, Body, Type; // Body/Type برای GET null است
	}

	/// <summary>کشور دوحرفی نرمال (ir)؛ نامعتبر → null (بدنه بدون کشور = تشخیص از IP درخواست).</summary>
	internal static string Country(string cc)
	{
		var c = (cc ?? "").Trim().ToLowerInvariant();
		return c.Length == 2 && c.All(x => x >= 'a' && x <= 'z') ? c : null;
	}

	/// <summary>حمل‌کننده‌های درخواستی Moat: فقط شناخته‌شده‌ها، یکتا، به ترتیب Preference؛ خالی → هر چهار حمل‌کنندهٔ lyrebird.</summary>
	internal static List<string> MoatTransports(IEnumerable<string> transports)
	{
		var want = new HashSet<string>((transports ?? Enumerable.Empty<string>()).Select(Norm));
		var l = Preference.Where(t => t != "vanilla" && want.Contains(t)).ToList();
		return l.Count > 0 ? l : Preference.Where(t => t != "vanilla").ToList();
	}

	static string SettingsBody(string country, IEnumerable<string> transports)
	{
		var sb = new StringBuilder("{");
		string cc = Country(country);
		if (cc != null) sb.Append("\"country\":").Append(JsonStr(cc)).Append(',');
		sb.Append("\"transports\":[").Append(string.Join(",", MoatTransports(transports).Select(JsonStr))).Append("]}");
		return sb.ToString();
	}

	/// <summary>POST moat/circumvention/settings — پل‌های پیشنهادی برای کشور (پاسخ: settings[].bridges.bridge_strings).</summary>
	internal static Request SettingsRequest(string country, IEnumerable<string> transports = null) =>
		new Request { Method = "POST", Url = MoatBase + "settings", Body = SettingsBody(country, transports), Type = ContentType };

	/// <summary>POST moat/circumvention/defaults — تنظیمات پیش‌فرض همان کشور.</summary>
	internal static Request DefaultsRequest(string country, IEnumerable<string> transports = null) =>
		new Request { Method = "POST", Url = MoatBase + "defaults", Body = SettingsBody(country, transports), Type = ContentType };

	/// <summary>GET moat/circumvention/builtin — پل‌های داخلی Tor Browser (پاسخ: {obfs4:[…], snowflake:[…], …}).</summary>
	internal static Request BuiltinRequest() => new Request { Method = "GET", Url = MoatBase + "builtin" };

	/// <summary>GET moat/circumvention/map — نقشهٔ سانسور کشورها (بدون خود پل‌ها).</summary>
	internal static Request MapRequest() => new Request { Method = "GET", Url = MoatBase + "map" };

	/// <summary>نشانی صفحهٔ کپچای BridgeDB برای یک حمل‌کننده (دستی)؛ ناشناخته → webtunnel.</summary>
	internal static string BridgesPageUrl(string transport)
	{
		string t = Norm(transport);
		return BridgesPage + (Lyrebird.Contains(t) ? t : "webtunnel");
	}

	/// <summary>وضعیت HTTP پاسخ Moat → کد خطا؛ 200 = null.</summary>
	internal static string StatusError(int status) => status == 200 ? null : BridgeFetch;

	/// <summary>پاسخ settings/defaults → پل‌های معتبر یکتا به ترتیب Preference. JSON خراب/بی‌پل → فهرست خالی (والد E174 می‌دهد).</summary>
	internal static List<Bridge> ParseSettings(string json)
	{
		var lines = new List<string>();
		var root = Obj(Root(json));
		foreach (var s in Arr(root, "settings"))
		{
			var bridges = Obj(Obj(s)?["bridges"]);
			foreach (var line in Arr(bridges, "bridge_strings"))
				if (line is string str) lines.Add(str);
		}
		return Sorted(ParseAll(string.Join("\n", lines)).Bridges);
	}

	/// <summary>خطاهای داخل پاسخ Moat (errors[].code/detail) برای لاگ؛ پاسخ سالم → خالی.</summary>
	internal static List<string> SettingsErrors(string json)
	{
		var l = new List<string>();
		foreach (var e in Arr(Obj(Root(json)), "errors"))
		{
			var o = Obj(e); if (o == null) continue;
			string code = o.TryGetValue("code", out var c) && c is double d ? ((int)d).ToString() : "?";
			string detail = o.TryGetValue("detail", out var v) ? v as string : null;
			l.Add(detail != null ? code + ": " + detail : code);
		}
		return l;
	}

	/// <summary>پاسخ builtin ({transport:[خط‌ها]}) → پل‌های معتبر یکتا به ترتیب Preference؛ کلید meek_azure هم خوانده می‌شود.</summary>
	internal static List<Bridge> ParseBuiltin(string json)
	{
		var lines = new List<string>();
		var root = Obj(Root(json));
		if (root != null)
			foreach (var kv in root)
				if (kv.Value is List<object> arr)
					foreach (var line in arr)
						if (line is string str) lines.Add(str);
		return Sorted(ParseAll(string.Join("\n", lines)).Bridges);
	}

	static object Root(string json) { try { return MiniJson.Parse((json ?? "").Trim()); } catch { return null; } }
	static Dictionary<string, object> Obj(object o) => o as Dictionary<string, object>;
	static List<object> Arr(Dictionary<string, object> o, string k) =>
		o != null && o.TryGetValue(k, out var v) && v is List<object> l ? l : new List<object>();

	internal static string JsonStr(string s)
	{
		var sb = new StringBuilder("\"");
		foreach (char c in s ?? "")
		{
			if (c == '"' || c == '\\') sb.Append('\\').Append(c);
			else if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
			else sb.Append(c);
		}
		return sb.Append('"').ToString();
	}

	// ───── torrc و لاگ فارسی ─────

	/// <summary>
	/// سطرهای پل برای torrc: UseBridges + ClientTransportPlugin (lyrebird، مسیر نسبی بدون گیومه مثل TorPlan.PtExec؛ snowflake سطر جدا،
	/// مثل TorPlan.Torrc) + Bridgeها به ترتیب Preference. پل پشتیبانی‌نشده (obfs3/scramblesuit) کنار گذاشته می‌شود؛ هیچ پل قابل‌استفاده‌ای → "".
	/// </summary>
	internal static string TorrcLines(IEnumerable<Bridge> bridges)
	{
		var usable = Sorted((bridges ?? Enumerable.Empty<Bridge>()).Where(b => b.Supported));
		if (usable.Count == 0) return "";
		var sb = new StringBuilder("UseBridges 1\n");
		var pts = usable.Select(b => b.Transport).Where(Lyrebird.Contains).Distinct().ToList();
		var lyPts = pts.Where(p => p != "snowflake").ToList();
		if (lyPts.Count > 0) sb.Append("ClientTransportPlugin ").Append(string.Join(",", lyPts)).Append(" exec ").Append(TorPlan.PtExec).Append('\n');
		if (pts.Contains("snowflake")) sb.Append("ClientTransportPlugin snowflake exec ").Append(TorPlan.PtExec).Append('\n');
		foreach (var b in usable) sb.Append("Bridge ").Append(b.Line).Append('\n');
		return sb.ToString();
	}

	/// <summary>پل‌های پشتیبانی‌نشدهٔ فهرست (برای لاگ/هشدار والد).</summary>
	internal static List<Bridge> Unsupported(IEnumerable<Bridge> bridges) =>
		(bridges ?? Enumerable.Empty<Bridge>()).Where(b => !b.Supported).ToList();

	/// <summary>
	/// شرح امن پل برای لاگ: هرگز url کامل webtunnel (مسیر محرمانه)، cert یا اثرانگشت نمی‌آید؛ فقط حمل‌کننده و میزبان/آدرس.
	/// </summary>
	internal static string Describe(Bridge b)
	{
		if (b == null) return "پل نامشخص";
		switch (b.Transport)
		{
			case "webtunnel": return "webtunnel " + UrlHost(b.Arg("url"));
			case "meek_lite": return "meek_lite " + (b.Arg("front") ?? UrlHost(b.Arg("url")));
			case "snowflake": return "snowflake";
			case "vanilla": return "پل ساده " + b.Address;
			default: return b.Transport + " " + b.Address;
		}
	}

	static string UrlHost(string url) =>
		url != null && Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "?";

	internal static string FetchLog(string country)
	{
		string cc = Country(country);
		return "Tor: درخواست پل تازه از BridgeDB" + (cc != null ? " (کشور: " + cc.ToUpperInvariant() + ")" : "") + "…";
	}
	internal static string FetchedLog(int count) => "Tor: " + count + " پل تازه از BridgeDB دریافت شد";
	internal static string InvalidLog(int count) => "Tor: " + count + " خط پل نامعتبر کنار گذاشته شد [" + InvalidBridge + "]";
	internal static string FetchFailedLog(int status) => status > 0
		? "Tor: دریافت پل از BridgeDB ناموفق بود (HTTP " + status + ") [" + BridgeFetch + "]"
		: "Tor: دریافت پل از BridgeDB ناموفق بود (شبکه) [" + BridgeFetch + "]";
	internal static string UsingLog(Bridge b) => "Tor: استفاده از پل " + Describe(b);
	internal static string FallbackLog(string from, string to) =>
		"Tor: پل " + Norm(from) + " کار نکرد؛ تلاش با " + Norm(to);
}
