using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Rah;

/// <summary>
/// 0.13.0-test5: «Ghostunnel» — خروجی غیرایرانی با واسط، مثل Psiphon/NAT64/کانفیگ رایگان. API رسمی Ghostunnel
/// (https://api.ghostunnel.com/v1) در ایران مستقیم فیلتر است؛ پس هم فراخوانی API و هم اتصال نهایی از داخل
/// یک روش واسط موجود (WARP/Psiphon/کانفیگ رایگان/فنیکس) می‌رود. منطق محض این‌جاست؛ شبکه/دیسک در GhostNet.
/// رمز هرگز ذخیره/لاگ نمی‌شود؛ توکن‌ها DPAPI. کلید WireGuard هر جلسه روی دستگاه ساخته می‌شود.
/// </summary>
internal static class GhostPlan
{
	internal const int Port = 10885;
	internal const string Api = "https://api.ghostunnel.com";
	internal const string CountryKey = "ghost.country";
	internal const string TransportKey = "ghost.transport";
	/// <summary>Stable method id for Hark's MethodCatalog.</summary>
	internal const string Id = "ghost";
	/// <summary>Country picks: "" = auto (least-loaded server anywhere), "FAST" = same by load, else a country code from the server list.</summary>
	internal const string AutoPick = "", FastestPick = "FAST";
	/// <summary>Transport preference options (ghost.transport); auto = TransportOrder.</summary>
	internal static readonly Opt[] TransportOptions =
	{
		new("auto", "خودکار (پیشنهادی)", "REALITY، بعد AmneziaWG و WireGuard؛ اولی که وصل شد", "REALITY ← AmneziaWG ← WireGuard"),
		new("reality", "فقط REALITY", "VLESS+REALITY روی TCP/443؛ برای شبکهٔ ایران بهترین", "فقط REALITY (TCP/443)"),
		new("amneziawg", "فقط AmneziaWG", "WireGuard مبهم‌سازی‌شده روی UDP", "فقط AmneziaWG (UDP)"),
		new("wireguard", "فقط WireGuard", "WireGuard ساده روی UDP", "فقط WireGuard (UDP)"),
		new(DirectReality, "REALITY مستقیم (بدون واسط)", "VLESS+REALITY روی TCP/443 مستقیم از اینترنت خودتان؛ API و تونل بدون WARP/سایفون/فینیکس", "REALITY مستقیم، بدون واسط"),
	};
	/// <summary>0.13.0 (owner 2026-12-27): REALITY straight from the user's own network, no uplink (API + tunnel dialed directly).</summary>
	internal const string DirectReality = "reality-direct";
	internal static bool IsDirect(string pref) => NormalizeTransport(pref) == DirectReality;
	/// <summary>SOCKS uplink port the Ghostunnel API + tunnel go through; 0 = direct (REALITY مستقیم).</summary>
	internal static int UplinkFor(string pref, int uplinkPort) => IsDirect(pref) ? 0 : uplinkPort;
	internal static string NormalizeTransport(string v) => TransportOptions.Any(o => o.Id == (v ?? "").Trim().ToLowerInvariant()) ? (v ?? "").Trim().ToLowerInvariant() : "auto";
	internal static string[] TransportOrderFor(string pref)
	{
		pref = NormalizeTransport(pref);
		return pref == "auto" ? TransportOrder : pref == DirectReality ? new[] { "reality" } : new[] { pref };
	}
	internal const string SignInButton = "ورود به حساب Ghostunnel";
	internal const string LoginNeeded = "E187", Quota = "E188", DeviceLimit = "E189", NoServer = "E190",
		ApiDown = "E191", TransportDown = "E192", Premium = "E193", TwoFactor = "E194";

	internal static string Text(string code) => code switch
	{
		LoginNeeded => "ورود به حساب Ghostunnel لازم است (یا ورود منقضی شده)",
		Quota => "سهمیهٔ ماهانهٔ Ghostunnel تمام شده است (رایگان: ۱۰ گیگابایت)",
		DeviceLimit => "همهٔ اتصال‌های پلن Ghostunnel در حال استفاده‌اند",
		NoServer => "سرور Ghostunnel در دسترس نیست",
		ApiDown => "API ‏Ghostunnel از داخل واسط جواب نداد (فیلتر یا واسط قطع است)",
		TransportDown => "اتصال Ghostunnel برقرار نشد",
		Premium => "این لوکیشن Ghostunnel پولی است",
		TwoFactor => "کد تأیید دومرحله‌ای Ghostunnel لازم است",
		_ => "سرور Ghostunnel جواب درست نداد",
	};

	/// <summary>کد خطای API (فیلد code) + وضعیت HTTP → کد E18x ما.</summary>
	internal static string StatusError(int status, string apiCode) => apiCode switch
	{
		"invalid_credentials" or "invalid_token" or "refresh_token_reused" or "device_required" => LoginNeeded,
		"two_factor_required" or "two_factor_invalid" => TwoFactor,
		"data_limit" => Quota,
		"device_limit" => DeviceLimit,
		"premium_location" => Premium,
		"no_server_available" or "connect_failed" or "unsupported_transport" => NoServer,
		_ => status == 401 || status == 403 ? LoginNeeded : status == 429 ? Quota : ApiDown,
	};

	static Dictionary<string, object> Obj(object o) => o as Dictionary<string, object>;
	/// <summary>فیلد اختیاری بدون KeyNotFoundException (پاسخ API ممکن است device/country/limits نداشته باشد).</summary>
	static object Get(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) ? v : null;
	static List<object> Arr(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) && v is List<object> l ? l : new List<object>();
	static string S(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) ? v as string : null;
	static bool B(object o, string k, bool dflt = false) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) && v is bool b ? b : dflt;
	static double? N(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) && v is double d ? d : null;
	static object Root(string json) { try { return MiniJson.Parse((json ?? "").Trim()); } catch { return null; } }
	static string J(string v)
	{
		var sb = new StringBuilder("\"");
		foreach (var ch in v ?? "") { if (ch == '"' || ch == '\\') sb.Append('\\').Append(ch); else if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4")); else sb.Append(ch); }
		return sb.Append('"').ToString();
	}
	internal static string ApiCode(string json)
	{
		var r = Root(json);
		return S(r, "code") ?? S(Get(r, "error"), "code") ?? S(Get(r, "data"), "code");
	}
	/// <summary>راهنمای ورود ناموفق: حساب ساخته‌شده با Google ممکن است رمز نداشته باشد.</summary>
	internal const string GoogleHint = "اگر حساب Ghostunnel را با Google ساخته‌اید، ممکن است رمز نداشته باشد؛ با واسط غیرایرانی وارد سایت Ghostunnel شوید و برای حساب رمز بگذارید، بعد اینجا با همان ایمیل و رمز وارد شوید.";
	/// <summary>متن خطای ورود از پاسخ API (کد + راهنمای Google برای invalid_credentials).</summary>
	internal static string SignInError(int status, string json)
	{
		var code = StatusError(status, ApiCode(json));
		string msg = ApiMessage(json);
		return Text(code) + (msg != null ? " (" + msg + ")" : "") + (ApiCode(json) == "invalid_credentials" ? " — ایمیل و رمز را بررسی کنید. " + GoogleHint : "");
	}
	/// <summary>پیام سرور در پاسخ خطا (بدون اطلاعات حساس)؛ null = نیست.</summary>
	internal static string ApiMessage(string json)
	{
		var m = S(Root(json), "message");
		return string.IsNullOrWhiteSpace(m) ? null : m.Trim().Substring(0, Math.Min(120, m.Trim().Length));
	}
	/// <summary>uuid دستگاه از پاسخ ثبت دستگاه (مستقیم یا داخل data)؛ null = نیست.</summary>
	internal static string DeviceUuid(string json)
	{
		var r = Root(json);
		return S(r, "uuid") ?? S(Get(r, "data"), "uuid") ?? S(Get(r, "device"), "uuid");
	}

	// ── درخواست‌ها ──
	internal static string AuthBody(string email, string password, string otp = null) =>
		"{\"email\":" + J((email ?? "").Trim().ToLowerInvariant()) + ",\"password\":" + J(password) + (string.IsNullOrWhiteSpace(otp) ? "" : ",\"otp_code\":" + J(otp.Trim())) + "}";
	internal static string DeviceBody(string version) =>
		"{\"name\":\"RahVPN\",\"platform\":\"windows\",\"app_version\":" + J(version) + "}";
	internal static string RefreshBody(string refresh) => "{\"token\":" + J(refresh) + "}";
	internal static string TunnelBody(int serverId, string transport, string publicKey) =>
		"{\"server_id\":" + serverId + ",\"transport\":" + J(transport) + ",\"name\":\"RahVPN\""
		+ (string.IsNullOrEmpty(publicKey) ? "" : ",\"public_key\":" + J(publicKey)) + "}";

	internal sealed class Tokens { internal string Access, Refresh, Device; }
	internal static Tokens ParseTokens(string json, string oldRefresh = null)
	{
		var r = Root(json); var d = Get(r, "data");
		var a = S(r, "access_token") ?? S(d, "access_token");
		if (string.IsNullOrWhiteSpace(a)) return null;
		var rf = S(r, "refresh_token") ?? S(d, "refresh_token");
		return new Tokens { Access = a.Trim(), Refresh = string.IsNullOrWhiteSpace(rf) ? oldRefresh : rf.Trim(), Device = S(Get(r, "device"), "uuid") ?? S(Get(d, "device"), "uuid") };
	}
	internal static string StoreText(Tokens t) => "{\"access\":" + J(t.Access) + ",\"refresh\":" + J(t.Refresh) + ",\"device\":" + J(t.Device) + "}";
	internal static Tokens ParseStore(string text)
	{
		var r = Root(text); var a = S(r, "access");
		return string.IsNullOrEmpty(a) ? null : new Tokens { Access = a, Refresh = S(r, "refresh"), Device = S(r, "device") };
	}
	/// <summary>انقضای JWT (exp)؛ null = نامعلوم.</summary>
	internal static long? JwtExp(string jwt)
	{
		try
		{
			var p = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
			p = p.PadRight(p.Length + (4 - p.Length % 4) % 4, '=');
			var e = N(Root(Encoding.UTF8.GetString(Convert.FromBase64String(p))), "exp");
			return e.HasValue ? (long)e.Value : null;
		}
		catch { return null; }
	}
	internal static bool AccessDue(string access, long now) { var e = JwtExp(access); return !e.HasValue || e.Value - 120 <= now; }

	// ── سرورها ──
	internal sealed class Server { internal int Id, Load; internal string Name, Cc, City; internal List<string> Transports = new(); }
	/// <summary>ترتیب تلاش ما برای شبکهٔ ایران: REALITY (TCP/443) ← Hysteria2 (UDP/443) ← AmneziaWG ← WireGuard.</summary>
	internal static readonly string[] TransportOrder = { "reality", "hysteria2", "amneziawg", "wireguard" };
	internal static List<Server> ParseServers(string json)
	{
		var l = new List<Server>();
		foreach (var s in Arr(Root(json), "data"))
		{
			if (!B(s, "allowed") || !B(s, "available")) continue;
			var srv = new Server
			{
				Id = (int)(N(s, "id") ?? 0), Load = (int)(N(s, "load") ?? 100),
				Name = S(s, "name") ?? "", City = S(s, "city") ?? "", Cc = (S(Get(s, "country"), "code") ?? "").ToUpperInvariant(),
			};
			foreach (var t in Arr(s, "transports"))
			{
				var p = S(t, "protocol");
				if (p != null && TransportOrder.Contains(p) && B(t, "available", true) && !srv.Transports.Contains(p)) srv.Transports.Add(p);
			}
			if (srv.Id > 0 && srv.Transports.Count > 0) l.Add(srv);
		}
		return l;
	}
	/// <summary>بهترین (سرور، پروتکل): کشور انتخابی اول (خالی/FAST = کم‌بارترین هرجا)، بعد کم‌بارترین، پروتکل به ترتیب ترجیح کاربر.</summary>
	internal static (Server Srv, string Transport) Pick(List<Server> l, string cc, string transportPref = "auto")
	{
		if (l == null || l.Count == 0) return (null, null);
		cc = (cc ?? "").Trim().ToUpperInvariant();
		bool any = cc.Length == 0 || cc == FastestPick;
		foreach (var t in TransportOrderFor(transportPref))
		{
			var c = l.Where(s => s.Transports.Contains(t)).OrderBy(s => any || s.Cc == cc ? 0 : 1).ThenBy(s => s.Load).FirstOrDefault();
			if (c != null) return (c, t);
		}
		return (null, null);
	}
	/// <summary>کشورهای فهرست سرورها (کد + نام شهر نمونه)، مرتب؛ برای انتخاب‌گر کشور و MethodCatalog هارک.</summary>
	internal static List<(string Cc, string City)> Countries(string json) => CountriesOf(ParseServers(json));
	internal static List<(string Cc, string City)> CountriesOf(List<Server> l) =>
		(l ?? new List<Server>()).Where(s => s.Cc.Length == 2).GroupBy(s => s.Cc)
			.Select(g => (g.Key, g.OrderBy(s => s.Load).First().City)).OrderBy(x => x.Key).ToList();
	/// <summary>گزینه‌های کشور: خودکار، سریع‌ترین، بعد هر کشور فهرست سرورها (SG/AU پیش‌فرض تا وقتی فهرست نیامده).</summary>
	internal static Opt[] CountryOptions(List<(string Cc, string City)> countries)
	{
		var list = new List<Opt>
		{
			new(AutoPick, "خودکار (پیشنهادی)", "کم‌بارترین سرور Ghostunnel در هر کشوری", "کم‌بارترین سرور، هر کشور"),
			new(FastestPick, "سریع‌ترین (کم‌بارترین)", "سروری با کمترین بار در فهرست Ghostunnel", "کمترین بار در فهرست"),
		};
		var cs = countries != null && countries.Count > 0 ? countries : new List<(string, string)> { ("SG", "Singapore"), ("AU", "Australia") };
		foreach (var (cc, city) in cs) list.Add(new Opt(cc, cc + (string.IsNullOrEmpty(city) ? "" : " — " + city), "فقط سرورهای Ghostunnel در " + cc, "فقط " + cc));
		return list.ToArray();
	}

	// ── اشتراک/سهمیه ──
	/// <summary>سهمیهٔ مصرف‌شده/کل (بایت) از پاسخ اشتراک؛ null = نامعلوم. برای MethodCatalog هارک.</summary>
	internal static (long Used, long Total)? QuotaValues(string json)
	{
		var r = Root(json); var lim = Get(r, "limits"); var use = Get(r, "usage");
		var max = N(lim, "monthly_data_bytes"); var used = N(use, "data_used_bytes");
		if (!max.HasValue || max.Value <= 0) return null;
		return ((long)Math.Max(0, used ?? 0), (long)max.Value);
	}
	internal static string QuotaText(string json)
	{
		var q = QuotaValues(json); if (q == null) return null;
		double left = Math.Max(0, q.Value.Total - q.Value.Used) / 1073741824.0;
		return $"{left:0.#} از {q.Value.Total / 1073741824.0:0.#} گیگابایت Ghostunnel مانده (مصرف {q.Value.Used / 1073741824.0:0.#} گیگابایت)";
	}

	// ── تونل ساخته‌شده → پیکربندی xray (SOCKS محلی ← Ghostunnel از داخل واسط) ──
	internal sealed class Tunnel { internal string Uuid, Transport, ServerName, ConfigJson; }
	internal static Tunnel ParseTunnel(string json)
	{
		var r = Root(json); var cfg = Get(r, "config");
		if (cfg == null) return null;
		return new Tunnel { Uuid = S(r, "uuid"), Transport = S(r, "transport"), ServerName = S(Get(r, "server"), "name"), ConfigJson = json };
	}
	/// <summary>خروجی xray برای REALITY از config پاسخ API؛ null = ناقص.</summary>
	internal static string RealityOutbound(string tunnelJson)
	{
		var c = Get(Root(tunnelJson), "config"); var re = Get(c, "reality");
		string addr = S(c, "address"), id = S(c, "id"); int port = (int)(N(c, "port") ?? 443);
		if (string.IsNullOrEmpty(addr) || string.IsNullOrEmpty(id) || re == null) return null;
		return "{\"protocol\":\"vless\",\"tag\":\"ghost\",\"settings\":{\"vnext\":[{\"address\":" + J(addr) + ",\"port\":" + port
			+ ",\"users\":[{\"id\":" + J(id) + ",\"encryption\":\"none\",\"flow\":" + J(S(c, "flow") ?? "xtls-rprx-vision") + "}]}]},"
			+ "\"streamSettings\":{\"network\":\"tcp\",\"security\":\"reality\",\"realitySettings\":{\"serverName\":" + J(S(re, "serverName"))
			+ ",\"fingerprint\":" + J(S(re, "fingerprint") ?? "chrome") + ",\"publicKey\":" + J(S(re, "publicKey"))
			+ ",\"shortId\":" + J(S(re, "shortId") ?? "") + "}}}";
	}
	/// <summary>خروجی xray برای WireGuard/AmneziaWG از config پاسخ API + کلید خصوصی دستگاه؛ null = ناقص.</summary>
	internal static string WireGuardOutbound(string tunnelJson, string privateKey)
	{
		var c = Get(Root(tunnelJson), "config"); var iface = Get(c, "interface"); var peer = Get(c, "peer");
		string addr = S(iface, "address"), ep = S(peer, "endpoint"), pub = S(peer, "public_key");
		if (string.IsNullOrEmpty(addr) || string.IsNullOrEmpty(ep) || string.IsNullOrEmpty(pub) || string.IsNullOrEmpty(privateKey)) return null;
		int ci = ep.LastIndexOf(':'); if (ci <= 0 || !int.TryParse(ep.Substring(ci + 1), out int port)) return null;
		string host = ep.Substring(0, ci).Trim('[', ']');
		return "{\"protocol\":\"wireguard\",\"tag\":\"ghost\",\"settings\":{\"secretKey\":" + J(privateKey)
			+ ",\"address\":[" + J(addr) + "],\"peers\":[{\"publicKey\":" + J(pub) + ",\"endpoint\":" + J(host + ":" + port)
			+ ",\"keepAlive\":21}],\"mtu\":1280}}";
	}
	/// <summary>
	/// نشانی IPv4 همتای Ghostunnel (REALITY: config.address؛ WireGuard: config.peer.endpoint) به شکل «x/32» برای
	/// route_exclude_address کارت TUN؛ null = نام دامنه/IPv6/نامعتبر. همتا از داخل واسط شماره گرفته می‌شود، ولی بسته‌های
	/// UDP آن (WireGuard) اگر تطبیق پردازهٔ sing-box را از دست بدهند وارد TUN خودشان می‌شوند و حلقه می‌سازند؛ /32 آن را
	/// از اول بیرون از TUN نگه می‌دارد.
	/// </summary>
	internal static string PeerExclude(string tunnelJson)
	{
		var c = Get(Root(tunnelJson), "config");
		string host = S(c, "address");
		if (string.IsNullOrEmpty(host))
		{
			string ep = S(Get(c, "peer"), "endpoint") ?? "";
			int ci = ep.LastIndexOf(':');
			host = ci > 0 ? ep.Substring(0, ci).Trim('[', ']') : ep.Trim('[', ']');
		}
		if (!System.Net.IPAddress.TryParse((host ?? "").Trim(), out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return null;
		var b = ip.GetAddressBytes();
		if (b[0] == 0 || b[0] == 127) return null;
		return ip + "/32";
	}
	/// <summary>پیکربندی کامل xray: SOCKS روی Port ← خروجی Ghostunnel که از داخل واسط (SOCKS بالادست) شماره می‌گیرد.</summary>
	internal static string XrayConfig(string outbound, int uplinkPort, int port = Port)
	{
		if (string.IsNullOrEmpty(outbound)) return null;
		string via = uplinkPort > 0
			? "{\"proxySettings\":{\"tag\":\"uplink\",\"transportLayer\":true}," + outbound.Substring(1) : outbound;
		return "{\n  \"log\": { \"loglevel\": \"warning\" },\n"
			+ "  \"dns\": { \"servers\": [ \"https://1.1.1.1/dns-query\" ], \"queryStrategy\": \"UseIPv4\" },\n"
			+ $"  \"inbounds\": [ {{ \"listen\": \"127.0.0.1\", \"port\": {port}, \"protocol\": \"socks\", \"settings\": {{ \"udp\": true, \"auth\": \"noauth\" }} }} ],\n"
			+ "  \"outbounds\": [ " + via
			+ (uplinkPort > 0 ? ", { \"protocol\": \"socks\", \"tag\": \"uplink\", \"settings\": { \"servers\": [ { \"address\": \"127.0.0.1\", \"port\": " + uplinkPort + " } ] } }" : "")
			+ " ]\n}\n";
	}

	// ── کلید WireGuard (X25519) روی دستگاه ──
	/// <summary>جفت‌کلید تازهٔ WireGuard (base64). کلید خصوصی هرگز از دستگاه بیرون نمی‌رود.</summary>
	internal static (string Priv, string Pub) NewKeyPair()
	{
		var k = new byte[32];
		using (var r = RandomNumberGenerator.Create()) r.GetBytes(k);
		k[0] &= 248; k[31] &= 127; k[31] |= 64;
		return (Convert.ToBase64String(k), Convert.ToBase64String(X25519(k, BasePoint())));
	}
	static byte[] BasePoint() { var b = new byte[32]; b[0] = 9; return b; }
	/// <summary>X25519 (RFC 7748) با نردبان مونتگومری و BigInteger؛ فقط برای ساخت کلید عمومی.</summary>
	internal static byte[] X25519(byte[] scalar, byte[] uBytes)
	{
		var p = (BigInteger.One << 255) - 19;
		BigInteger Mod(BigInteger x) { x %= p; return x.Sign < 0 ? x + p : x; }
		BigInteger FromBytes(byte[] b) { var t = new byte[33]; Array.Copy(b, t, 32); t[32] = 0; return new BigInteger(t); }
		var k = (byte[])scalar.Clone(); k[0] &= 248; k[31] &= 127; k[31] |= 64;
		var x1 = Mod(FromBytes(uBytes) & ((BigInteger.One << 255) - 1));
		BigInteger x2 = 1, z2 = 0, x3 = x1, z3 = 1; int swap = 0;
		var a24 = new BigInteger(121665);
		for (int t = 254; t >= 0; t--)
		{
			int bit = (k[t >> 3] >> (t & 7)) & 1; swap ^= bit;
			if (swap == 1) { (x2, x3) = (x3, x2); (z2, z3) = (z3, z2); }
			swap = bit;
			var A = Mod(x2 + z2); var AA = Mod(A * A); var B = Mod(x2 - z2); var BB = Mod(B * B);
			var E = Mod(AA - BB); var C = Mod(x3 + z3); var D = Mod(x3 - z3);
			var DA = Mod(D * A); var CB = Mod(C * B);
			x3 = Mod((DA + CB) * (DA + CB));
			z3 = Mod(x1 * Mod((DA - CB) * (DA - CB)));
			x2 = Mod(AA * BB);
			z2 = Mod(E * Mod(AA + Mod(a24 * E)));
		}
		if (swap == 1) { (x2, x3) = (x3, x2); (z2, z3) = (z3, z2); }
		var res = Mod(x2 * BigInteger.ModPow(z2, p - 2, p));
		var outB = res.ToByteArray(); var r32 = new byte[32];
		Array.Copy(outB, r32, Math.Min(32, outB.Length));
		return r32;
	}
	internal static bool ValidKey(string b64)
	{
		try { return b64 != null && Convert.FromBase64String(b64).Length == 32; } catch { return false; }
	}
}
