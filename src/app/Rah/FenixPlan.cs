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
	/// <summary>Country list refresh age (min): showing the section again after this refetches the full Mozilla list.</summary>
	internal const int CountriesFreshMin = 10;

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
		BrowserCheck => "CDN موزیلا درخواست برنامه را به‌عنوان ربات رد کرد (406)",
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
			// axis2: "CatchAll Anycast" (code US, p.m1 host, old-version filter we ignore) is not a
			// US location — keeping it can make Pick("US") exit outside the US if record order flips.
			if (name.IndexOf("Anycast", StringComparison.OrdinalIgnoreCase) >= 0) continue;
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

	// ───── انتخاب کشور: «پیشنهاد موزیلا» (سرور REC خود موزیلا) / «سریع‌ترین» (کمترین تأخیر) / کد کشور ─────
	internal const string MozillaPick = "mozilla", FastestPick = "fastest";
	/// <summary>مقدار ذخیره‌شدهٔ انتخاب کشور → شکل درستش (خالی/نامعتبر = پیشنهاد موزیلا).</summary>
	internal static string NormalizeCountry(string v)
	{
		v = (v ?? "").Trim().ToLowerInvariant();
		if (v == FastestPick) return FastestPick;
		if (v.Length == 2 && v.All(c => c >= 'a' && c <= 'z')) return v.ToUpperInvariant();
		return MozillaPick;
	}
	/// <summary>کشورهای فهرست موزیلا (هر کشور یک بار، به ترتیب خود فهرست).</summary>
	internal static List<Server> Countries(List<Server> l)
	{
		var seen = new HashSet<string>(); var r = new List<Server>();
		foreach (var s in l ?? new List<Server>()) if (s.Cc.Length == 2 && seen.Add(s.Cc)) r.Add(s);
		return r;
	}
	/// <summary>عنوان فارسی انتخاب کشور.</summary>
	internal static string CountryTitle(string choice, string name = null) => NormalizeCountry(choice) switch
	{
		MozillaPick => "پیشنهاد موزیلا",
		FastestPick => "سریع‌ترین",
		var cc => (string.IsNullOrEmpty(name) ? cc : name) + " (" + cc + ")",
	};
	/// <summary>
	/// سرور بر اساس انتخاب کشور؛ null = هیچ سروری نیست. پیشنهاد موزیلا = سرور «Recommended» موزیلا (کد REC) اگر باشد، وگرنه اولین سرور؛
	/// سریع‌ترین = کمترین تأخیر (latency: میزبان → میلی‌ثانیه؛ بدون اندازه‌گیری = پیشنهاد موزیلا)؛ کد کشور = اولین سرور آن کشور.
	/// کشور ناموجود در فهرست آزاد هم به پیشنهاد موزیلا برمی‌گردد (رفتار فعلی، حالا REC به‌جای رکورد اول).
	/// </summary>
	internal static Server Pick(List<Server> l, string choice, IReadOnlyDictionary<string, int> latency = null)
	{
		if (l == null || l.Count == 0) return null;
		choice = NormalizeCountry(choice);
		if (choice == FastestPick && latency != null && latency.Count > 0)
		{
			Server best = null; int bestMs = int.MaxValue;
			foreach (var s in l) if (latency.TryGetValue(s.Host, out var ms) && ms >= 0 && ms < bestMs) { best = s; bestMs = ms; }
			if (best != null) return best;
		}
		return (choice.Length == 2 ? l.FirstOrDefault(s => s.Cc == choice) : null)
			?? l.FirstOrDefault(s => s.Cc == "REC") ?? l[0];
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
	/// <summary>
	/// Batch 3 (field: Ghostunnel through the Fenix intermediate went dark 15–20 min in; the renewal at 05:54 failed with E184 and the next try was a
	/// whole minute later, so the pass could run out under a live tunnel): wait before the next renewal check — RenewCheckMs normally,
	/// RenewRetryMs right after a failed renewal (≈ 20 tries inside the 5-minute RenewDue window instead of 5).
	/// </summary>
	internal const int RenewCheckMs = 60000, RenewRetryMs = 15000;
	internal static int RenewWaitMs(bool lastFailed) => lastFailed ? RenewRetryMs : RenewCheckMs;

	static string J(string v)
	{
		var sb = new StringBuilder("\"");
		foreach (var ch in v ?? "") { if (ch == '"' || ch == '\\') sb.Append('\\').Append(ch); else if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4")); else sb.Append(ch); }
		return sb.Append('"').ToString();
	}

	/// <summary>پیکربندی xray: SOCKS محلی → پروکسی HTTPS موزیلا با Bearer. DNS: اول DoH با IP لفظی (بعد از TUN، DNS سیستم
	/// ربوده شده)، بعد localhost (حل‌کنندهٔ سیستم؛ برای xray قانون sing-box آن را به dns-engine می‌فرستد)؛ هر دو فقط IPv4.</summary>
	internal static string XrayConfig(Server s, string pass, int port = Port) =>
		"{\n  \"log\": { \"loglevel\": \"warning\" },\n" +
		"  " + FreeConfig.XrayPolicy + "\n" +
		"  \"dns\": { \"servers\": [ \"https+local://1.1.1.1/dns-query\", \"localhost\" ], \"queryStrategy\": \"UseIPv4\" },\n" +
		$"  \"inbounds\": [ {{ \"listen\": \"127.0.0.1\", \"port\": {port}, \"protocol\": \"socks\", \"settings\": {{ \"udp\": false, \"auth\": \"noauth\" }} }} ],\n" +
		$"  \"outbounds\": [ {{ \"protocol\": \"http\", \"tag\": \"fenix\", \"settings\": {{ \"servers\": [ {{ \"address\": {J(s.Host)}, \"port\": {s.Port} }} ], " +
		$"\"headers\": {{ \"Proxy-Authorization\": {J("Bearer " + pass)} }} }}, " +
		$"\"streamSettings\": {{ \"security\": \"tls\", \"tlsSettings\": {{ \"serverName\": {J(s.Host)}, \"alpn\": [ \"http/1.1\" ] }}, \"sockopt\": {{ \"domainStrategy\": \"UseIPv4\" }} }} }} ]\n}}\n";

	// ───── 0.13.0-test4: sign-in to the FREE Firefox VPN in the user's own browser (OAuth code + PKCE) ─────
	// REPRO (owner, field test of test3 0.13.0+05e4ca5): «ورود» opened accounts.firefox.com in Chrome at once — Mozilla's CDN (Fastly) answers
	// HTTP 406 to POST api.accounts.firefox.com/v1/account/login from any non-browser HTTP client (checked 2026-12-25 with curl: 406 for every
	// User-Agent), so the in-app password sign-in can never work, and passing the check in Chrome does nothing for the app's HttpClient.
	// A Firefox account made with «Continue with Google» may have no password at all. Now: the sign-in page opens ONCE in the default browser
	// (Google sign-in works there; Google refuses embedded web views) as an OAuth authorization-code + PKCE request of Firefox for Android's
	// public client, whose only redirect is Mozilla's own success page (no loopback redirect is registered for any client that gets the VPN scope).
	// The app takes the code from the success-page address the user copies (clipboard watched while the dialog is open) or pastes, and trades it
	// at oauth.accounts.firefox.com/v1/token (no 406 there for non-browser clients). Then Guardian /api/v1/fpn activate / token as before.
	// Facts (client id, redirect, scope, PKCE, token host) from tututu-patch/firefox-vpn-proxy vpnclient/auth_browser.go and FoxyVPN
	// (https://github.com/vauth/foxyvpn, MIT, © 2026 Vauth) FoxyConfig endpoints; no code copied — see licenses/Tor-NOTICE.md.
	internal const string Fpn = Guardian + "/api/v1/fpn";
	/// <summary>The one sign-in button (owner: keep it simple).</summary>
	internal const string SignInButton = "ورود با حساب فایرفاکس (یا Google)";
	/// <summary>Firefox for Android's public OAuth client (FxA «trusted»; redirect = Mozilla's success page). Public clients must use PKCE (errno 169).</summary>
	internal const string ClientId = "a2270f727f45f648";
	internal const string Scope = "profile https://identity.mozilla.com/apps/vpn";
	internal const string Redirect = "https://accounts.firefox.com/oauth/success/" + ClientId;
	internal const string AuthorizeUrl = "https://accounts.firefox.com/authorization";
	/// <summary>OAuth token endpoint (code and refresh). api.accounts.firefox.com/v1/oauth/token answers 406 to «Mozilla…» agents; this host does not.</summary>
	internal const string TokenUrl = "https://oauth.accounts.firefox.com/v1/token";
	/// <summary>test3 tokens were asked for with Firefox desktop's client; a refresh must name the client the token belongs to.</summary>
	internal const string OldClientId = "5882386c6d801776";
	/// <summary>
	/// Control-plane identity (what FoxyVPN's live config sends). Never a browser «Mozilla/5.0 …» agent: Fastly answers a browser agent that has no
	/// browser TLS fingerprint with 406 (curl, 2026-12-25: vpn.mozilla.org /api/v1/fpn/* 406 with «Mozilla/5.0 Firefox/149.0», 401 with this one).
	/// </summary>
	internal const string ApiAgent = "MozillaVPN/2.35.0 (sys:windows; iap:false)";
	/// <summary>Second try after a 406: an agent that names neither Mozilla nor a browser.</summary>
	internal const string AltAgent = "RahVPN/0.13.0 (Windows)";
	/// <summary>A browser-looking agent (the kind Fastly checks): «Mozilla/» at the start.</summary>
	internal static bool BrowserAgent(string ua) => (ua ?? "").TrimStart().StartsWith("Mozilla/", StringComparison.OrdinalIgnoreCase);
	/// <summary>406 handling: try once more with AltAgent (attempt 0 only); after that E186. The browser is never opened for it.</summary>
	internal static bool RetryAfterCheck(int status, int attempt) => status == 406 && attempt == 0;
	/// <summary>E186: Mozilla's CDN (Fastly) refused the app's request as not-a-browser (HTTP 406).</summary>
	internal const string BrowserCheck = "E186";
	/// <summary>Owner's request (test3): the whole sign-in may take 15 minutes (was 5).</summary>
	internal static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(15);
	internal const string SignInTimeoutText = "۱۵ دقیقه";

	static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
	static byte[] Random(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
	internal static string Hex(byte[] b) { var sb = new StringBuilder(b.Length * 2); foreach (var x in b) sb.Append(x.ToString("x2")); return sb.ToString(); }
	/// <summary>PKCE code_verifier (RFC 7636): 32 random bytes, base64url = 43 unreserved characters.</summary>
	internal static string Verifier() => B64Url(Random(32));
	/// <summary>PKCE S256 code_challenge = base64url(sha256(ascii(verifier))).</summary>
	internal static string Challenge(string verifier) { using var h = SHA256.Create(); return B64Url(h.ComputeHash(Encoding.ASCII.GetBytes(verifier ?? ""))); }
	/// <summary>OAuth state: 16 random bytes as hex.</summary>
	internal static string State() => Hex(Random(16));

	/// <summary>The sign-in page (opened once in the default browser). FxA's own page offers e-mail/password, sign-up and «Continue with Google».</summary>
	internal static string AuthUrl(string state, string challenge) =>
		AuthorizeUrl + "?client_id=" + ClientId + "&scope=" + Uri.EscapeDataString(Scope) + "&response_type=code&access_type=offline" +
		"&redirect_uri=" + Uri.EscapeDataString(Redirect) + "&state=" + Uri.EscapeDataString(state ?? "") +
		"&code_challenge=" + Uri.EscapeDataString(challenge ?? "") + "&code_challenge_method=S256";

	static string QueryValue(string query, string key)
	{
		foreach (var part in (query ?? "").TrimStart('?', '#').Split('&', '#'))
		{
			int i = part.IndexOf('=');
			if (i > 0 && part.Substring(0, i) == key) { try { return Uri.UnescapeDataString(part.Substring(i + 1).Replace('+', ' ')); } catch { return null; } }
		}
		return null;
	}
	internal sealed class Redirected { internal string Code, Error; }
	/// <summary>
	/// What the user copied or pasted → the authorization code. Accepts Mozilla's success-page address (only accounts.firefox.com/oauth/success/&lt;our
	/// client&gt;, state must be ours) or — only when pasted by hand, never from the clipboard watch (a hash there is not a code) — the bare code
	/// (64 hex). null = nothing of ours (keep waiting: the clipboard holds something else);
	/// Error set = a success/error page of ours that cannot be used (wrong state = an old sign-in, or Mozilla's error=…).
	/// </summary>
	internal static Redirected ParseRedirect(string text, string state, bool pasted)
	{
		var t = (text ?? "").Trim().Trim('"', '\'', '<', '>');
		if (t.Length == 0 || t.Length > 4096) return null;
		if (pasted && Regex.IsMatch(t, "^[0-9a-fA-F]{64}$")) return new Redirected { Code = t.ToLowerInvariant() };
		if (!Uri.TryCreate(t.StartsWith("accounts.firefox.com/", StringComparison.OrdinalIgnoreCase) ? "https://" + t : t, UriKind.Absolute, out var u)) return null;
		if (u.Scheme != "https" || !u.Host.Equals("accounts.firefox.com", StringComparison.OrdinalIgnoreCase) || !u.AbsolutePath.TrimEnd('/').Equals("/oauth/success/" + ClientId, StringComparison.OrdinalIgnoreCase)) return null;
		string q = u.Query.Length > 1 ? u.Query : u.Fragment;
		var err = QueryValue(q, "error"); var st = QueryValue(q, "state"); var code = QueryValue(q, "code");
		if (!string.IsNullOrEmpty(err)) return new Redirected { Error = "موزیلا ورود را نپذیرفت: " + err };
		if (string.IsNullOrEmpty(code)) return null;
		if (st != state) return new Redirected { Error = "این نشانی مال ورود قبلی است؛ همین صفحهٔ تازه را در مرورگر کامل کنید" };
		return Regex.IsMatch(code, "^[0-9a-fA-F]{16,128}$") ? new Redirected { Code = code.ToLowerInvariant() } : new Redirected { Error = "کد ورود موزیلا درست نیست" };
	}

	/// <summary>Code → tokens (PKCE: the verifier proves this app asked for the code).</summary>
	internal static string CodeBody(string code, string verifier) =>
		"{\"client_id\":" + J(ClientId) + ",\"grant_type\":\"authorization_code\",\"code\":" + J(code) + ",\"code_verifier\":" + J(verifier) + "}";
	internal static string RefreshBody(string refresh, string client) =>
		"{\"client_id\":" + J(string.IsNullOrEmpty(client) ? ClientId : client) + ",\"grant_type\":\"refresh_token\",\"refresh_token\":" + J(refresh) + ",\"scope\":" + J(Scope) + "}";

	/// <summary>FxA error body → errno (-1 = none).</summary>
	internal static int Errno(string json) => (int)(N(Root(json), "errno") ?? -1);
	/// <summary>Persian text of an FxA OAuth error (status + errno).</summary>
	internal static string FxaText(int status, int errno) => errno switch
	{
		105 => "کد ورود منقضی شده یا یک بار استفاده شده؛ دوباره «ورود» را بزنید",
		114 => "موزیلا موقتاً تلاش‌ها را محدود کرده؛ کمی بعد دوباره امتحان کنید",
		_ => status == 406 ? Text(BrowserCheck) : $"حساب موزیلا خطا داد (HTTP {status}{(errno >= 0 ? ", errno " + errno : "")})",
	};

	internal sealed class Tokens { internal string Access, Refresh, Client; internal long Exp; }
	/// <summary>/v1/token answer; null = no access token. expires_in missing → one day. A refresh answer without a new refresh token keeps the old one.</summary>
	internal static Tokens ParseOAuth(string json, long now, string oldRefresh = null, string client = ClientId)
	{
		var r = Root(json); var a = S(r, "access_token");
		if (string.IsNullOrWhiteSpace(a)) return null;
		var rf = S(r, "refresh_token"); var ei = N(r, "expires_in") ?? 0;
		return new Tokens { Access = a.Trim(), Refresh = string.IsNullOrWhiteSpace(rf) ? oldRefresh : rf.Trim(), Client = client, Exp = now + (ei > 0 ? (long)ei : 86400) };
	}
	/// <summary>The answer granted the VPN scope (a missing «scope» field is not held against it).</summary>
	internal static bool VpnScope(string json)
	{
		var sc = S(Root(json), "scope");
		return sc == null || sc.Split(' ').Contains("https://identity.mozilla.com/apps/vpn");
	}
	/// <summary>The access token must be refreshed (2 minutes before it expires).</summary>
	internal static bool AccessDue(long exp, long now) => exp - 120 <= now;
	/// <summary>A refresh answered 400 / 401 / 403 = the stored sign-in is gone for good (E180).</summary>
	internal static bool RefreshSignedOut(int status) => status == 400 || status == 401 || status == 403;
	/// <summary>Guardian rejected the access token (401 / 403): refresh it once and try again.</summary>
	internal static bool Rejected(int status) => status == 401 || status == 403;

	/// <summary>What is stored (DPAPI): access + refresh token + its client + expiry. Never a password.</summary>
	internal static string StoreText(Tokens t) => "{\"access\":" + J(t.Access) + ",\"refresh\":" + J(t.Refresh) + ",\"client\":" + J(t.Client ?? ClientId) + ",\"exp\":" + t.Exp + "}";
	internal static Tokens ParseStore(string text)
	{
		var r = Root(text); var a = S(r, "access");
		return string.IsNullOrEmpty(a) ? null : new Tokens { Access = a, Refresh = S(r, "refresh"), Client = S(r, "client") ?? OldClientId, Exp = (long)(N(r, "exp") ?? 0) };
	}

	// ───── چند حساب موزیلا: هر حساب توکن‌های خودش (DPAPI در FenixNet) و سهمیهٔ خودش را دارد ─────
	internal sealed class Account
	{
		internal string Id, Label; internal Tokens Tok;
		internal long? QuotaLimit, QuotaRemaining; internal long QuotaAt; // unix; 0 = هنوز خوانده نشده
		internal string QuotaLine => QuotaText(QuotaLimit?.ToString(), QuotaRemaining?.ToString()) ?? "سهمیه خوانده نشده";
	}
	/// <summary>سهمیه کهنه است و باید دوباره از Guardian خوانده شود؟ (هرگز خوانده نشده، یا دست‌کم ۶۰ ثانیه از خواندنش گذشته — مصرفِ داخل نشست در سهمیهٔ ذخیره‌شده دیده نمی‌شود.)</summary>
	internal static bool QuotaRefreshDue(long quotaAt, long now) => quotaAt <= 0 || now - quotaAt >= 60;
	internal sealed class Accounts
	{
		internal readonly List<Account> List = new List<Account>();
		internal string ActiveId;
		internal Account Active => List.FirstOrDefault(a => a.Id == ActiveId) ?? List.FirstOrDefault();
	}
	/// <summary>برچسب حساب: ایمیل پروفایل موزیلا اگر باشد، وگرنه «حساب N».</summary>
	internal static string AccountLabel(string email, int index) =>
		!string.IsNullOrWhiteSpace(email) && email.Contains("@") ? email.Trim() : "حساب " + (index + 1);
	/// <summary>ایمیل از پاسخ پروفایل FxA؛ null = نیست.</summary>
	internal static string ProfileEmail(string json) { var e = S(Root(json), "email"); return e != null && e.Contains("@") ? e.Trim() : null; }
	internal const string ProfileUrl = "https://profile.accounts.firefox.com/v1/profile";
	/// <summary>حساب تازه را اضافه/جایگزین می‌کند (همان برچسب = همان حساب، توکن‌ها تازه می‌شوند) و فعالش می‌کند.</summary>
	internal static Account Upsert(Accounts acc, string label, Tokens tok)
	{
		var a = acc.List.FirstOrDefault(x => x.Label == label);
		if (a == null) { a = new Account { Id = Hex(Random(8)), Label = label }; acc.List.Add(a); }
		a.Tok = tok; acc.ActiveId = a.Id; return a;
	}
	/// <summary>حذف حساب؛ اگر فعال بود، حساب بعدی فعال می‌شود. false = نبود.</summary>
	internal static bool Remove(Accounts acc, string id)
	{
		int i = acc.List.FindIndex(a => a.Id == id); if (i < 0) return false;
		acc.List.RemoveAt(i);
		if (acc.ActiveId == id) acc.ActiveId = acc.List.FirstOrDefault()?.Id;
		return true;
	}
	/// <summary>ذخیرهٔ همهٔ حساب‌ها (DPAPI در FenixNet). هرگز رمز عبور نیست.</summary>
	internal static string AccountsText(Accounts acc) =>
		"{\"v\":2,\"active\":" + J(acc.ActiveId ?? "") + ",\"accounts\":[" + string.Join(",", acc.List.Select(a =>
			"{\"id\":" + J(a.Id) + ",\"label\":" + J(a.Label) + ",\"access\":" + J(a.Tok.Access) + ",\"refresh\":" + J(a.Tok.Refresh) +
			",\"client\":" + J(a.Tok.Client ?? ClientId) + ",\"exp\":" + a.Tok.Exp +
			",\"ql\":" + (a.QuotaLimit?.ToString() ?? "null") + ",\"qr\":" + (a.QuotaRemaining?.ToString() ?? "null") + ",\"qa\":" + a.QuotaAt + "}")) + "]}";
	/// <summary>خواندن حساب‌ها؛ قالب قدیمی تک‌حسابی هم خوانده می‌شود (مهاجرت).</summary>
	internal static Accounts ParseAccounts(string text)
	{
		var acc = new Accounts(); var r = Root(text);
		if (r == null) return acc;
		foreach (var o in Arr(r, "accounts"))
		{
			var a = S(o, "access"); if (string.IsNullOrEmpty(a)) continue;
			acc.List.Add(new Account
			{
				Id = S(o, "id") ?? Hex(Random(8)), Label = S(o, "label") ?? AccountLabel(null, acc.List.Count),
				Tok = new Tokens { Access = a, Refresh = S(o, "refresh"), Client = S(o, "client") ?? OldClientId, Exp = (long)(N(o, "exp") ?? 0) },
				QuotaLimit = N(o, "ql") is double ql ? (long)ql : null,
				QuotaRemaining = N(o, "qr") is double qr ? (long)qr : null,
				QuotaAt = (long)(N(o, "qa") ?? 0),
			});
		}
		if (acc.List.Count == 0)
		{
			var t = ParseStore(text);
			if (t != null) acc.List.Add(new Account { Id = Hex(Random(8)), Label = AccountLabel(null, 0), Tok = t });
		}
		acc.ActiveId = acc.List.Any(a => a.Id == S(r, "active")) ? S(r, "active") : acc.List.FirstOrDefault()?.Id;
		return acc;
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
		string G(long b) => (b / 1073741824.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " گیگابایت";
		// field 2027-01-01: 0.# rounded a partly-used quota to «50 از 50» in the log; two decimals + used amount
		return l && r ? $"{G(rv)} از {G(lv)} مانده (مصرف‌شده {G(Math.Max(0, lv - rv))})" : l ? $"سهمیه {G(lv)}" : $"{G(rv)} مانده";
	}
	/// <summary>Text of E186 with the host that refused (no browser page is opened: a check passed in the browser does not help the app).</summary>
	internal static string CheckText(string host) => $"{host} درخواست برنامه را نپذیرفت (HTTP 406، بررسی ربات Fastly) — سرور VPN خارجی را عوض کنید و دوباره امتحان کنید";
}
