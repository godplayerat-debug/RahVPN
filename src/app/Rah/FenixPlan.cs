using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Rah;

/// <summary>
/// 0.13.0-fenix: «VPN فایرفاکس» — همان VPN رایگان داخل فایرفاکس (IP Protection؛ Fenix روی اندروید). منبع:
/// mozilla-firefox/firefox toolkit/components/ipprotection (MPL-2.0). مسیر: ورود به حساب موزیلا (Guardian، vpn.mozilla.org)
/// → «بلیت پروکسی» (GET /api/v1/fpn/token، JWT کوتاه‌عمر) → پروکسی HTTPS CONNECT روی سرورهای Fastly (*.fastly-masque.net:2499)
/// با Proxy-Authorization: Bearer. xray.exe همان بلیت را روی SOCKS محلی (Port) می‌گذارد و sing-box مثل بقیهٔ روش‌ها به آن وصل می‌شود.
/// منطق بدون شبکه و دیسک است (fenixtest / fenixmutants).
/// </summary>
internal static class FenixPlan
{
	internal const int Port = 10884;
	// 0.13.0-test2: REPRO «ERR_NAME_NOT_RESOLVED» on sign-in — vpn.mozilla.com is NXDOMAIN; Guardian (Mozilla VPN client, Firefox IP Protection) is vpn.mozilla.org
	internal const string Guardian = "https://vpn.mozilla.org";
	internal const string ServerList = "https://firefox.settings.services.mozilla.com/v1/buckets/main/collections/vpn-serverlist/records";
	internal const string CountryKey = "fenix.country";

	/// <summary>هشدار پیش از ثبت‌نام/ورود (درخواست مالک).</summary>
	internal const string SignInWarning =
		"پیش از ثبت‌نام یا ورود به حساب موزیلا، یک VPN با خروجی غیرایرانی روشن کنید.\n" +
		"موزیلا این سرویس را در ایران ارائه نمی‌دهد؛ ثبت‌نام یا ورود با IP ایران رد می‌شود.\n" +
		"بعد از ورود، آن VPN را خاموش کنید و «اتصال» را بزنید.";

	// کدهای خطا (Err.cs همین‌ها را برمی‌گرداند)
	internal const string LoginNeeded = "E180", NotEntitled = "E181", Quota = "E182", Region = "E183", ServerErr = "E184", NoServer = "E185";

	/// <summary>وضعیت HTTP پاسخ بلیت → کد خطا (مثل GuardianClient.toError)؛ null = بلیت صادر شد.</summary>
	internal static string StatusError(int status) => status switch
	{
		200 => null,
		401 => LoginNeeded,
		403 => NotEntitled,
		429 => Quota,
		451 => Region,
		_ => status >= 500 && status <= 599 ? ServerErr : ServerErr,
	};

	/// <summary>متن فارسی هر کد.</summary>
	internal static string Text(string code) => code switch
	{
		LoginNeeded => "ورود به حساب موزیلا لازم است (یا ورود منقضی شده)",
		NotEntitled => "این حساب موزیلا هنوز اجازهٔ VPN فایرفاکس ندارد",
		Quota => "سهمیهٔ ماهانهٔ VPN فایرفاکس تمام شده است",
		Region => "موزیلا VPN فایرفاکس را در این کشور ارائه نمی‌دهد (451)",
		NoServer => "فهرست سرورهای VPN فایرفاکس دریافت نشد",
		_ => "سرور موزیلا جواب درست نداد",
	};

	internal sealed class Server { internal string Cc, Name, Host; internal int Port; }

	static Dictionary<string, object> Obj(object o) => o as Dictionary<string, object>;
	static List<object> Arr(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) && v is List<object> l ? l : new List<object>();
	static string S(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) ? v as string : null;
	static bool B(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) && v is bool b && b;
	static double? N(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) && v is double d ? d : null;
	static object Root(string json) { try { return MiniJson.Parse((json ?? "").Trim()); } catch { return null; } }

	/// <summary>
	/// فهرست Remote Settings «vpn-serverlist» → سرورهای قابل استفاده (قرنطینه‌شده و «locked» کنار؛ locked فقط برای اشتراک پولی است).
	/// </summary>
	internal static List<Server> ParseServers(string json)
	{
		var l = new List<Server>();
		var root = Root(json);
		foreach (var c in Arr(root, "data"))
		{
			if (B(c, "locked")) continue;
			string cc = S(c, "code") ?? "", name = S(c, "name") ?? cc;
			foreach (var city in Arr(c, "cities"))
				foreach (var s in Arr(city, "servers"))
				{
					if (B(s, "quarantined")) continue;
					string h = S(s, "hostname");
					if (string.IsNullOrEmpty(h) || !Regex.IsMatch(h, @"^[a-z0-9.-]+$")) continue;
					int port = (int)(N(s, "port") ?? 443); if (port < 1 || port > 65535) continue;
					l.Add(new Server { Cc = cc.ToUpperInvariant(), Name = name, Host = h, Port = port });
				}
		}
		return l;
	}

	/// <summary>سرور کشور انتخابی (خالی = اولی)؛ null = هیچ.</summary>
	internal static Server Pick(List<Server> l, string cc)
	{
		if (l == null || l.Count == 0) return null;
		cc = (cc ?? "").Trim().ToUpperInvariant();
		return (cc.Length > 0 ? l.FirstOrDefault(s => s.Cc == cc) : null) ?? l[0];
	}

	/// <summary>بلیت پروکسی (JWT) از پاسخ /api/v1/fpn/token؛ null = نامعتبر.</summary>
	internal static string PassToken(string json)
	{
		var t = S(Root(json), "token");
		return t != null && t.Split('.').Length == 3 && Regex.IsMatch(t, @"^[A-Za-z0-9_\-\.]+$") ? t : null;
	}

	/// <summary>زمان انقضای JWT (exp)؛ null = نامعلوم.</summary>
	internal static DateTimeOffset? Expiry(string jwt)
	{
		try
		{
			var p = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
			p = p.PadRight(p.Length + (4 - p.Length % 4) % 4, '=');
			var exp = N(Root(Encoding.UTF8.GetString(Convert.FromBase64String(p))), "exp");
			return exp.HasValue ? DateTimeOffset.FromUnixTimeSeconds((long)exp.Value) : null;
		}
		catch { return null; }
	}

	/// <summary>بلیت باید از الان نو شود؟ (۵ دقیقه پیش از انقضا)</summary>
	internal static bool RenewDue(DateTimeOffset? exp, DateTimeOffset now) => !exp.HasValue || exp.Value - now < TimeSpan.FromMinutes(5);

	static string J(string v) => "\"" + (v ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

	/// <summary>پیکربندی xray: SOCKS محلی → پروکسی HTTPS موزیلا با Bearer.</summary>
	internal static string XrayConfig(Server s, string pass, int port = Port) =>
		"{\n  \"log\": { \"loglevel\": \"warning\" },\n" +
		$"  \"inbounds\": [ {{ \"listen\": \"127.0.0.1\", \"port\": {port}, \"protocol\": \"socks\", \"settings\": {{ \"udp\": false, \"auth\": \"noauth\" }} }} ],\n" +
		$"  \"outbounds\": [ {{ \"protocol\": \"http\", \"tag\": \"fenix\", \"settings\": {{ \"servers\": [ {{ \"address\": {J(s.Host)}, \"port\": {s.Port} }} ], " +
		$"\"headers\": {{ \"Proxy-Authorization\": {J("Bearer " + pass)} }} }}, " +
		$"\"streamSettings\": {{ \"security\": \"tls\", \"tlsSettings\": {{ \"serverName\": {J(s.Host)}, \"alpn\": [ \"http/1.1\" ] }} }} }} ]\n}}\n";

	// ورود: همان روش برنامهٔ ویندوز Mozilla VPN (mozilla-mobile/mozilla-vpn-client): PKCE + بازگشت به localhost
	internal static string Verifier()
	{
		var b = new byte[32]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
		return B64Url(b);
	}
	internal static string Challenge(string verifier)
	{
		using var h = SHA256.Create();
		return B64Url(h.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
	}
	internal static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
	internal static string LoginUrl(string challenge, int port) =>
		$"{Guardian}/api/v2/vpn/login/windows?code_challenge={Uri.EscapeDataString(challenge)}&code_challenge_method=S256&port={port}&user_agent=RahVPN";
	internal static string VerifyUrl => Guardian + "/api/v2/vpn/login/verify";
	internal static string VerifyBody(string code, string verifier) => "{\"code\":" + J(code) + ",\"code_verifier\":" + J(verifier) + "}";
	/// <summary>کد بازگشتی از نشانی localhost («/?code=...»)؛ null = خطا/نبود.</summary>
	internal static string CodeFromQuery(string pathAndQuery)
	{
		var m = Regex.Match(pathAndQuery ?? "", @"[?&]code=([A-Za-z0-9_\-\.%]+)");
		return m.Success ? Uri.UnescapeDataString(m.Groups[1].Value) : null;
	}
	/// <summary>توکن حساب از پاسخ /login/verify.</summary>
	internal static string AccountToken(string json)
	{
		var t = S(Root(json), "token"); return string.IsNullOrWhiteSpace(t) ? null : t.Trim();
	}
}
