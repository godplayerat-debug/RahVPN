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
		406 => BrowserCheck,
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
		BrowserCheck => "موزیلا بررسی مرورگر خواست (406)",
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

	static string J(string v)
	{
		var sb = new StringBuilder("\"");
		foreach (var ch in v ?? "") { if (ch == '"' || ch == '\\') sb.Append('\\').Append(ch); else if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4")); else sb.Append(ch); }
		return sb.Append('"').ToString();
	}

	/// <summary>پیکربندی xray: SOCKS محلی → پروکسی HTTPS موزیلا با Bearer.</summary>
	internal static string XrayConfig(Server s, string pass, int port = Port) =>
		"{\n  \"log\": { \"loglevel\": \"warning\" },\n" +
		$"  \"inbounds\": [ {{ \"listen\": \"127.0.0.1\", \"port\": {port}, \"protocol\": \"socks\", \"settings\": {{ \"udp\": false, \"auth\": \"noauth\" }} }} ],\n" +
		$"  \"outbounds\": [ {{ \"protocol\": \"http\", \"tag\": \"fenix\", \"settings\": {{ \"servers\": [ {{ \"address\": {J(s.Host)}, \"port\": {s.Port} }} ], " +
		$"\"headers\": {{ \"Proxy-Authorization\": {J("Bearer " + pass)} }} }}, " +
		$"\"streamSettings\": {{ \"security\": \"tls\", \"tlsSettings\": {{ \"serverName\": {J(s.Host)}, \"alpn\": [ \"http/1.1\" ] }} }} }} ]\n}}\n";

	// ───── 0.13.0-test3: sign-in to the FREE Firefox VPN (Firefox's built-in VPN, «fpn») ─────
	// REPRO (owner, 0.13.0-test2): the old sign-in used Mozilla VPN's PAID desktop flow (the browser «login/windows» + «verify» endpoints of the Mozilla VPN client);
	// an account without a subscription is sent to Mozilla's subscribe page and never comes back to localhost → RahVPN waited 5 min in silence.
	// Now: Mozilla account (FxA) password sign-in → emailed code if asked → OAuth token with the VPN scope → Guardian /api/v1/fpn
	// (activate / status / token). Protocol facts (FxA onepw + Hawk + OAuth, Guardian fpn endpoints, client id) as used by FoxyVPN
	// (https://github.com/vauth/foxyvpn, MIT, © 2026 Vauth) and firefox-vpn-client (https://github.com/UjuiUjuMandan/firefox-vpn-client);
	// written here from that protocol, no code copied — see licenses/Tor-NOTICE.md (shipped as engines\tor\Tor.NOTICE.md).
	internal const string Fxa = "https://api.accounts.firefox.com/v1";
	internal const string Fpn = Guardian + "/api/v1/fpn";
	/// <summary>Mozilla VPN's OAuth client id (the VPN scope is granted to it).</summary>
	internal const string ClientId = "5882386c6d801776";
	internal const string Scope = "profile https://identity.mozilla.com/apps/vpn";
	internal const string SignupUrl = "https://accounts.firefox.com/signup", AccountsUrl = "https://accounts.firefox.com/";
	/// <summary>FxA wants a Firefox identity; Guardian wants Mozilla VPN's (what the reference clients send).</summary>
	internal const string FxaAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:146.0) Gecko/20100101 Firefox/146.0", GuardianAgent = "MozillaVPN/2.35.0 (sys:windows; iap:false)";
	/// <summary>E186: Mozilla's CDN (Fastly) asked for a browser check (HTTP 406).</summary>
	internal const string BrowserCheck = "E186";
	/// <summary>Owner's request (test3): the whole sign-in may take 15 minutes (was 5).</summary>
	internal static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(15);
	internal const string SignInTimeoutText = "۱۵ دقیقه";
	const string Proto = "identity.mozilla.com/picl/v1/";

	internal static byte[] Hmac(byte[] key, byte[] data) { using var h = new HMACSHA256(key); return h.ComputeHash(data); }
	/// <summary>HKDF-SHA256 (RFC 5869) with an empty salt (= 32 zero bytes).</summary>
	internal static byte[] Hkdf(byte[] ikm, string info, int length)
	{
		var prk = Hmac(new byte[32], ikm);
		var inf = Encoding.UTF8.GetBytes(info);
		var o = new byte[length]; var t = new byte[0];
		for (int done = 0, i = 1; done < length; i++)
		{
			var m = new byte[t.Length + inf.Length + 1];
			Buffer.BlockCopy(t, 0, m, 0, t.Length); Buffer.BlockCopy(inf, 0, m, t.Length, inf.Length); m[m.Length - 1] = (byte)i;
			t = Hmac(prk, m);
			int n = Math.Min(t.Length, length - done); Buffer.BlockCopy(t, 0, o, done, n); done += n;
		}
		return o;
	}
	/// <summary>PBKDF2-HMAC-SHA256 (RFC 8018).</summary>
	internal static byte[] Pbkdf2(byte[] password, byte[] salt, int rounds, int length)
	{
		using var mac = new HMACSHA256(password);
		var o = new byte[length];
		for (int block = 1, done = 0; done < length; block++)
		{
			var s1 = new byte[salt.Length + 4]; Buffer.BlockCopy(salt, 0, s1, 0, salt.Length);
			s1[salt.Length] = (byte)(block >> 24); s1[salt.Length + 1] = (byte)(block >> 16); s1[salt.Length + 2] = (byte)(block >> 8); s1[salt.Length + 3] = (byte)block;
			var u = mac.ComputeHash(s1); var t = (byte[])u.Clone();
			for (int r = 1; r < rounds; r++) { u = mac.ComputeHash(u); for (int k = 0; k < t.Length; k++) t[k] ^= u[k]; }
			int n = Math.Min(t.Length, length - done); Buffer.BlockCopy(t, 0, o, done, n); done += n;
		}
		return o;
	}
	internal static string Hex(byte[] b) { var sb = new StringBuilder(b.Length * 2); foreach (var x in b) sb.Append(x.ToString("x2")); return sb.ToString(); }
	/// <summary>Lower/upper-case hex → bytes; null = not hex.</summary>
	internal static byte[] Unhex(string h)
	{
		if (h == null || h.Length % 2 != 0 || !Regex.IsMatch(h, "^[0-9a-fA-F]*$")) return null;
		var b = new byte[h.Length / 2];
		for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.Substring(i * 2, 2), 16);
		return b;
	}

	/// <summary>FxA onepw: authPW = HKDF(PBKDF2(password, «quickStretch:»+email, 1000), «authPW») as hex. The password itself never leaves the PC.</summary>
	internal static string AuthPw(string email, string password)
	{
		var quick = Pbkdf2(Encoding.UTF8.GetBytes(password ?? ""), Encoding.UTF8.GetBytes(Proto + "quickStretch:" + (email ?? "")), 1000, 32);
		return Hex(Hkdf(quick, Proto + "authPW", 32));
	}
	/// <summary>Hawk credentials of an FxA session token: id = hex(first 32 bytes), key = last 32 bytes of HKDF(token, «sessionToken», 64).</summary>
	internal static (string Id, byte[] Key) HawkCreds(string sessionHex)
	{
		var t = Unhex(sessionHex); if (t == null || t.Length == 0) return (null, null);
		var x = Hkdf(t, Proto + "sessionToken", 64);
		var key = new byte[32]; Buffer.BlockCopy(x, 32, key, 0, 32);
		return (Hex(x.Take(32).ToArray()), key);
	}
	/// <summary>Hawk 1 payload hash: base64(sha256(«hawk.1.payload\n» + content type + «\n» + body + «\n»)).</summary>
	internal static string PayloadHash(string contentType, string body)
	{
		using var h = SHA256.Create();
		return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes("hawk.1.payload\n" + contentType + "\n" + (body ?? "") + "\n")));
	}
	/// <summary>Hawk 1 Authorization header. body null = no payload hash. ts / nonce given by the caller (tests use fixed ones).</summary>
	internal static string HawkHeader(string method, Uri url, string id, byte[] key, string contentType, string body, long ts, string nonce, string ext = null)
	{
		string hash = body == null ? "" : PayloadHash(contentType, body);
		string norm = "hawk.1.header\n" + ts + "\n" + nonce + "\n" + method.ToUpperInvariant() + "\n" + url.PathAndQuery + "\n" + url.Host.ToLowerInvariant() + "\n" + url.Port + "\n" + hash + "\n" + (ext ?? "") + "\n";
		string mac = Convert.ToBase64String(Hmac(key, Encoding.UTF8.GetBytes(norm)));
		return $"Hawk id=\"{id}\", ts=\"{ts}\", nonce=\"{nonce}\"" + (hash.Length > 0 ? $", hash=\"{hash}\"" : "") + (string.IsNullOrEmpty(ext) ? "" : $", ext=\"{ext}\"") + $", mac=\"{mac}\"";
	}
	internal static string Nonce() { var b = new byte[6]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

	internal static string LoginBody(string email, string authPw, bool emailCode) =>
		"{\"email\":" + J(email) + ",\"authPW\":" + J(authPw) + (emailCode ? ",\"verificationMethod\":\"email-2fa\"" : "") + "}";
	internal static string CodeBody(string code) => "{\"code\":" + J((code ?? "").Trim()) + "}";
	internal static string OAuthBody() => "{\"client_id\":" + J(ClientId) + ",\"grant_type\":\"fxa-credentials\",\"scope\":" + J(Scope) + ",\"access_type\":\"offline\"}";
	internal static string RefreshBody(string refresh) => "{\"client_id\":" + J(ClientId) + ",\"grant_type\":\"refresh_token\",\"refresh_token\":" + J(refresh) + ",\"scope\":" + J(Scope) + "}";

	/// <summary>/account/login answer: session token (hex) and whether the session is already verified; null session = bad answer.</summary>
	internal static (string Session, bool Verified) ParseLogin(string json)
	{
		var r = Root(json); var t = S(r, "sessionToken");
		return (t != null && Unhex(t) != null && t.Length >= 32 ? t : null, B(r, "verified"));
	}
	/// <summary>FxA error body → errno (-1 = none).</summary>
	internal static int Errno(string json) => (int)(N(Root(json), "errno") ?? -1);
	/// <summary>FxA's clock from an «invalid timestamp» (errno 111) answer («serverTime», unix seconds); null = none.</summary>
	internal static long? ServerTime(string json) { var v = N(Root(json), "serverTime"); return v.HasValue && v.Value > 1e9 ? (long)v.Value : null; }
	/// <summary>errno 107 «invalid parameter» on /account/login = the account cannot take verificationMethod: try again without it.</summary>
	internal static bool RetryWithoutMethod(int status, int errno) => status == 400 && errno == 107;
	/// <summary>Persian text of an FxA error (status + errno).</summary>
	internal static string FxaText(int status, int errno) => errno switch
	{
		102 => "این ایمیل حساب موزیلا ندارد — اول «ساخت حساب رایگان فایرفاکس» را بزنید",
		103 => "رمز عبور حساب موزیلا درست نیست",
		105 or 152 or 183 => "کد ایمیل‌شده درست نیست یا منقضی شده",
		114 or 125 => "موزیلا موقتاً تلاش‌ها را محدود کرده؛ کمی بعد دوباره امتحان کنید",
		120 => "ایمیل باید همان ایمیل ثبت‌نام (با همان حروف بزرگ و کوچک) باشد",
		_ => status == 406 ? "موزیلا بررسی مرورگر خواست" : $"حساب موزیلا خطا داد (HTTP {status}{(errno >= 0 ? ", errno " + errno : "")})",
	};
	/// <summary>Wrong emailed code → ask again (not the end of the sign-in).</summary>
	internal static bool BadCode(int errno) => errno == 105 || errno == 152 || errno == 183;

	internal sealed class Tokens { internal string Access, Refresh; internal long Exp; }
	/// <summary>/oauth/token answer; null = no access token. expires_in missing → one day. A refresh answer without a new refresh token keeps the old one.</summary>
	internal static Tokens ParseOAuth(string json, long now, string oldRefresh = null)
	{
		var r = Root(json); var a = S(r, "access_token");
		if (string.IsNullOrWhiteSpace(a)) return null;
		var rf = S(r, "refresh_token"); var ei = N(r, "expires_in") ?? 0;
		return new Tokens { Access = a.Trim(), Refresh = string.IsNullOrWhiteSpace(rf) ? oldRefresh : rf.Trim(), Exp = now + (ei > 0 ? (long)ei : 86400) };
	}
	/// <summary>The access token must be refreshed (2 minutes before it expires).</summary>
	internal static bool AccessDue(long exp, long now) => exp - 120 <= now;
	/// <summary>A refresh answered 400 / 401 / 403 = the stored sign-in is gone for good (E180).</summary>
	internal static bool RefreshSignedOut(int status) => status == 400 || status == 401 || status == 403;
	/// <summary>Guardian rejected the access token (401 / 403): refresh it once and try again.</summary>
	internal static bool Rejected(int status) => status == 401 || status == 403;

	/// <summary>What is stored (DPAPI): access + refresh token + expiry. Never the password.</summary>
	internal static string StoreText(Tokens t) => "{\"access\":" + J(t.Access) + ",\"refresh\":" + J(t.Refresh) + ",\"exp\":" + t.Exp + "}";
	internal static Tokens ParseStore(string text)
	{
		var r = Root(text); var a = S(r, "access");
		return string.IsNullOrEmpty(a) ? null : new Tokens { Access = a, Refresh = S(r, "refresh"), Exp = (long)(N(r, "exp") ?? 0) };
	}

	/// <summary>/fpn/status (and /activate) answer → (subscribed, limited, maxBytes).</summary>
	internal static (bool Subscribed, bool Limited, long? MaxBytes) ParseStatus(string json)
	{
		var r = Root(json); var m = N(r, "maxBytes");
		return (B(r, "subscribed"), B(r, "limited_bandwidth"), m.HasValue && m.Value >= 0 ? (long)m.Value : null);
	}
	/// <summary>Persian quota line from X-Quota-Limit / X-Quota-Remaining (bytes); null = no headers.</summary>
	internal static string QuotaText(string limit, string remaining)
	{
		bool l = long.TryParse(limit, out var lv), r = long.TryParse(remaining, out var rv);
		if (!l && !r) return null;
		string G(long b) => (b / 1073741824.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " گیگابایت";
		return l && r ? $"{G(rv)} از {G(lv)} مانده" : l ? $"سهمیه {G(lv)}" : $"{G(rv)} مانده";
	}
	/// <summary>Text of E186 with the host that asked for the browser check.</summary>
	internal static string CheckText(string host) => $"{host} بررسی مرورگر خواست (HTTP 406) — صفحهٔ {host} در مرورگر باز شد؛ آن را کامل باز کنید (با همان VPN خارجی) و دوباره «ورود» را بزنید";
}
