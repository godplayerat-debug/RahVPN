using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Rah;

/// <summary>
/// Windscribe in-app sign-in (owner, 2026-12-31): the FREE account signs in inside RahVPN with its own
/// username/password (+ optional 2FA and the ASCII captcha Windscribe itself serves), instead of being sent to
/// the official app — the paid config generator route stays as it was. Wire shapes are Windscribe's own public
/// client API (Windscribe/wsnet, GPL-2.0, and Windscribe/Desktop-App): POST AuthToken/login (captcha_type=ascii)
/// → data.token + data.captcha.ascii_art; POST Session (username/password/2fa_code/session_type_id=3 desktop/
/// secure_token/secure_token_sig/captcha_solution) → data.session_auth_hash; then Bearer session_auth_hash on
/// GET Session, Inventory/locations, Inventory/servers, PortMap, ServerCredentials, ServerConfigs and
/// POST WgConfigs/init. Every call is form-encoded (GET: query) with platform/app_version, empty values dropped,
/// exactly like wsnet BaseRequest. The password exists only in the login form string the caller sends once:
/// it is never stored, never logged and never put in any text this file builds for display. Only the session
/// hash (DPAPI, WindscribeNet) survives. Pure logic only (no network, no disk) so fenixtortest checks it.
/// </summary>
internal static class WindscribePlan
{
	internal const string Api = "https://api.windscribe.com/";
	internal const string Platform = "windows";
	internal const string AppVersion = "2.0.0";
	internal const string SessionTypeId = "3"; // wsnet: 3 = desktop
	internal const string OvpnVersion = "2.6.0";
	internal const int PortMapVersion = 6;
	/// <summary>WireGuard configs built per fetch (one per datacenter, best server first); OpenVPN ones are
	/// template-sized, so fewer.</summary>
	internal const int MaxWgConfigs = 80, MaxOvpnConfigs = 20;
	/// <summary>Name prefix of the configs this route owns in WgStore, so a refresh replaces exactly its own
	/// (the paid generator's downloads are never touched).</summary>
	internal const string ApiNamePrefix = "ws-api-";
	internal const string LoginButton = "ورود به Windscribe داخل RahVPN (رایگان)";
	internal const string LogoutButton = "خروج از حساب Windscribe";
	internal const string RefreshButton = "تازه‌کردن کانفیگ‌های Windscribe";

	// wsnet's public signature constant (Settings::signatureToken in the GPL wsnet source): the login's
	// secure_token_sig is sha256(secure_token + this). It identifies the client family, not the user.
	const string SignatureToken = "if_you_copy_this_you_might_die_a_painful_death";

	internal static string SecureTokenSig(string secureToken)
	{
		using var sha = SHA256.Create();
		return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes((secureToken ?? "") + SignatureToken)).Select(b => b.ToString("x2")));
	}

	/// <summary>application/x-www-form-urlencoded body/query: empty values dropped (wsnet BaseRequest),
	/// platform/app_version always last.</summary>
	internal static string Form(params (string K, string V)[] pairs)
	{
		var parts = new List<string>();
		foreach (var (k, v) in pairs ?? new (string, string)[0])
			if (!string.IsNullOrEmpty(v)) parts.Add(Uri.EscapeDataString(k) + "=" + Uri.EscapeDataString(v));
		parts.Add("platform=" + Platform);
		parts.Add("app_version=" + AppVersion);
		return string.Join("&", parts);
	}
	internal static string Url(string path, params (string K, string V)[] pairs) => Api + path + "?" + Form(pairs);

	/// <summary>POST AuthToken/login body: username + the ASCII captcha (the CLI client's shape; the slider
	/// captcha of the GUI client cannot be shown here).</summary>
	internal static string AuthTokenForm(string username) => Form(("username", (username ?? "").Trim()), ("captcha_type", "ascii"));
	/// <summary>POST Session body. The password is in this string and nowhere else; the caller sends it once
	/// and drops it. 2FA/captcha are dropped when empty, like wsnet.</summary>
	internal static string LoginForm(string username, string password, string code2fa, string secureToken, string captchaSolution) => Form(
		("username", (username ?? "").Trim()), ("password", password), ("2fa_code", (code2fa ?? "").Trim()),
		("session_type_id", SessionTypeId), ("secure_token", secureToken),
		("secure_token_sig", string.IsNullOrEmpty(secureToken) ? null : SecureTokenSig(secureToken)),
		("captcha_solution", (captchaSolution ?? "").Trim()));
	/// <summary>POST WgConfigs/init body: our X25519 public key (the private key never leaves the device);
	/// force_init=1 only after error 1313 (key slots full: delete the oldest registered key).</summary>
	internal static string WgInitForm(string publicKey, string deviceId, bool forceInit) => Form(
		("wg_pubkey", publicKey), ("device_id", deviceId), ("force_init", forceInit ? "1" : null));

	// ───── JSON helpers (MiniJson shapes: Dictionary/List/string/double/bool/null) ─────
	static Dictionary<string, object> Obj(object o) => o as Dictionary<string, object>;
	static List<object> Arr(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) && v is List<object> l ? l : new List<object>();
	static Dictionary<string, object> Sub(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) ? Obj(v) : null;
	static string S(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) ? v as string : null;
	static double? N(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) && v is double d ? d : (double?)null;
	static int I(object o, string k, int def = 0) => (int)(N(o, k) ?? def);
	static object Root(string json) { try { return MiniJson.Parse((json ?? "").Trim()); } catch { return null; } }
	/// <summary>errorCode of an API answer, 0 = none (success answers carry data instead).</summary>
	internal static int ErrorCode(string json) => I(Root(json), "errorCode");
	static string ErrorMessage(string json)
	{
		string m = S(Root(json), "errorMessage");
		if (string.IsNullOrWhiteSpace(m)) return null;
		m = WgConfig.Redact(m.Replace("\r", " ").Replace("\n", " ").Trim());
		return m.Length <= 160 ? m : m.Substring(0, 160);
	}

	/// <summary>Persian line for an API errorCode (wsnet SessionStatus / AuthToken / WgConfigsInit codes).</summary>
	internal static string ErrorText(int code, string json = null) => code switch
	{
		502 => "نام کاربری Windscribe پیدا نشد",
		701 => "نشست Windscribe دیگر معتبر نیست؛ دوباره وارد شوید",
		702 => "نام کاربری یا رمز Windscribe درست نیست",
		703 or 706 => ErrorMessage(json) ?? "حساب Windscribe غیرفعال یا بسته شده است",
		707 => "Windscribe موقتاً محدود کرده است؛ کمی بعد دوباره تلاش کنید",
		708 => "توکن امنیتی ورود منقضی شده است؛ کپچای تازه بگیرید و دوباره وارد شوید",
		1310 => "Windscribe نتوانست کلید WireGuard بسازد؛ دوباره تلاش کنید",
		1313 => "جای کلیدهای WireGuard حساب پر است",
		1340 => "کد دومرحله‌ای Windscribe لازم است",
		1341 => "کد دومرحله‌ای Windscribe درست نیست",
		_ => "Windscribe جواب درستی نداد" + (code > 0 ? " (کد " + code + ")" : ""),
	};

	// ───── AuthToken / captcha ─────
	internal sealed class AuthToken
	{
		internal string Token, AsciiArt; internal int Error; internal bool CaptchaRequired, SliderCaptcha;
		internal bool Ok => Error == 0 && !string.IsNullOrEmpty(Token);
	}
	/// <summary>AuthToken/login answer: data.token, plus data.captcha.ascii_art when a captcha is required
	/// (a background/slider captcha instead means the ASCII shape was not honoured — said plainly, not guessed).</summary>
	internal static AuthToken ParseAuthToken(string json)
	{
		var root = Root(json); int err = I(root, "errorCode");
		if (err != 0) return new AuthToken { Error = err };
		var data = Sub(root, "data");
		var t = new AuthToken { Token = S(data, "token") };
		var cap = Sub(data, "captcha");
		if (cap != null)
		{
			t.CaptchaRequired = true;
			t.AsciiArt = S(cap, "ascii_art");
			t.SliderCaptcha = string.IsNullOrEmpty(t.AsciiArt);
		}
		return t;
	}

	// ───── Session ─────
	internal sealed class Session
	{
		internal string AuthHash, Username; internal bool IsPremium; internal long TrafficUsed, TrafficMax;
		internal int Status, Error; internal string ErrorJson;
		internal bool Ok => Error == 0 && !string.IsNullOrEmpty(Username);
	}
	/// <summary>POST/GET Session answer (wsnet SessionStatus required fields). session_auth_hash is present on
	/// login; a plain GET may omit it, so Ok only needs the account fields.</summary>
	internal static Session ParseSession(string json)
	{
		var root = Root(json); int err = I(root, "errorCode");
		if (err != 0) return new Session { Error = err, ErrorJson = json };
		var d = Sub(root, "data");
		if (d == null || S(d, "username") == null || N(d, "is_premium") == null) return new Session { Error = -1, ErrorJson = json };
		return new Session
		{
			AuthHash = S(d, "session_auth_hash"), Username = S(d, "username"),
			IsPremium = I(d, "is_premium") == 1, Status = I(d, "status"),
			TrafficUsed = (long)(N(d, "traffic_used") ?? 0), TrafficMax = (long)(N(d, "traffic_max") ?? 0),
		};
	}
	/// <summary>«حساب رایگان/پولی — x گیگابایت از y مانده» (traffic_max -1/0 = نامحدود/نامعلوم).</summary>
	internal static string QuotaText(Session s)
	{
		if (s == null) return null;
		string plan = s.IsPremium ? "حساب پولی" : "حساب رایگان";
		if (s.TrafficMax <= 0) return plan;
		double left = Math.Max(0, s.TrafficMax - s.TrafficUsed) / 1073741824.0;
		double max = s.TrafficMax / 1073741824.0;
		return plan + " — " + left.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)
			+ " گیگابایت از " + max.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " مانده";
	}

	// ───── Inventory ─────
	internal sealed class Datacenter
	{
		internal int Id, Status, P2p; internal bool Premium;
		internal string City, Nick, Iata, WgPubkey, WgEndpoint, OvpnX509;
	}
	internal sealed class Location
	{
		internal int Id; internal string Name, CountryCode, ShortName; internal List<Datacenter> Datacenters = new();
	}
	internal sealed class Server
	{
		internal int Id, DcId, Weight, NetLoad; internal string Host, Ip, Ip2, Ip3; internal bool ForceDisconnect;
		internal string IpFor(string use) => use == "ip2" ? Ip2 : use == "ip3" ? Ip3 : use == "hostname" ? Host : Ip;
	}
	/// <summary>Inventory/locations (wsnet InventoryParser::parseLocations): a datacenter missing a required
	/// field is skipped, never half-used.</summary>
	internal static List<Location> ParseLocations(string json)
	{
		var outp = new List<Location>();
		foreach (var lv in Arr(Sub(Root(json), "data"), "locations"))
		{
			if (Obj(lv) == null || N(lv, "id") == null || S(lv, "name") == null || S(lv, "country_code") == null) continue;
			var loc = new Location { Id = I(lv, "id"), Name = S(lv, "name"), CountryCode = S(lv, "country_code"), ShortName = S(lv, "short_name") ?? "" };
			foreach (var dv in Arr(lv, "datacenters"))
			{
				if (Obj(dv) == null || N(dv, "id") == null || S(dv, "city") == null || S(dv, "wg_pubkey") == null
					|| S(dv, "wg_endpoint") == null || S(dv, "ovpn_x509") == null || N(dv, "premium") == null) continue;
				loc.Datacenters.Add(new Datacenter
				{
					Id = I(dv, "id"), City = S(dv, "city"), Nick = S(dv, "nick") ?? "", Iata = S(dv, "iata") ?? "",
					Status = I(dv, "status"), P2p = I(dv, "p2p"), Premium = I(dv, "premium") != 0,
					WgPubkey = S(dv, "wg_pubkey"), WgEndpoint = S(dv, "wg_endpoint"), OvpnX509 = S(dv, "ovpn_x509"),
				});
			}
			if (loc.Datacenters.Count > 0) outp.Add(loc);
		}
		return outp;
	}
	/// <summary>Inventory/servers (wsnet parseServers): id/host/ip/ip2/dc_id required; ip3 may be null.</summary>
	internal static List<Server> ParseServers(string json)
	{
		var outp = new List<Server>();
		foreach (var sv in Arr(Sub(Root(json), "data"), "servers"))
		{
			if (Obj(sv) == null || N(sv, "id") == null || S(sv, "host") == null || S(sv, "ip") == null
				|| S(sv, "ip2") == null || N(sv, "dc_id") == null) continue;
			outp.Add(new Server
			{
				Id = I(sv, "id"), Host = S(sv, "host"), Ip = S(sv, "ip"), Ip2 = S(sv, "ip2"), Ip3 = S(sv, "ip3") ?? "",
				DcId = I(sv, "dc_id"), Weight = I(sv, "weight"), NetLoad = I(sv, "net_load"), ForceDisconnect = I(sv, "fd") == 1,
			});
		}
		return outp;
	}

	// ───── PortMap ─────
	internal sealed class PortItem { internal string Heading, Use; internal List<int> Ports = new(); }
	/// <summary>PortMap answer: data.portmap[] {heading, use, ports[]} (ports as strings or numbers).</summary>
	internal static List<PortItem> ParsePortMap(string json)
	{
		var outp = new List<PortItem>();
		foreach (var pv in Arr(Sub(Root(json), "data"), "portmap"))
		{
			if (Obj(pv) == null || S(pv, "heading") == null) continue;
			var item = new PortItem { Heading = S(pv, "heading"), Use = S(pv, "use") ?? "ip" };
			foreach (var p in Arr(pv, "ports"))
			{
				int port = p is double d ? (int)d : int.TryParse(p as string, out int n) ? n : 0;
				if (port >= 1 && port <= 65535 && !item.Ports.Contains(port)) item.Ports.Add(port);
			}
			if (item.Ports.Count > 0) outp.Add(item);
		}
		return outp;
	}
	/// <summary>One protocol's port-map row (headings: WireGuard / UDP / TCP / Stealth / WStunnel / IKEv2).</summary>
	internal static PortItem PortFor(List<PortItem> map, string heading) =>
		(map ?? new List<PortItem>()).FirstOrDefault(x => string.Equals(x.Heading, heading, StringComparison.OrdinalIgnoreCase));
	/// <summary>Endpoint port for a heading: the first listed port, else the protocol default (443).</summary>
	internal static int PortOf(List<PortItem> map, string heading) => PortFor(map, heading)?.Ports.FirstOrDefault() is int p && p > 0 ? p : 443;

	// ───── WgConfigs/init ─────
	internal sealed class WgInit
	{
		internal string PresharedKey, AllowedIps, AllowedIpsV6; internal List<string> HashedCidr = new(), HashedCidrV6 = new();
		internal int Error;
		internal bool Ok => Error == 0 && WgConfig.IsKey(PresharedKey) && HashedCidr.Count > 0;
	}
	/// <summary>WgConfigs/init answer: data.config {PresharedKey, AllowedIPs, AllowedIPsV6?, HashedCIDR[],
	/// HashedCIDRv6[]?} (Desktop-App WgConfigsInit).</summary>
	internal static WgInit ParseWgInit(string json)
	{
		var root = Root(json); int err = I(root, "errorCode");
		if (err != 0) return new WgInit { Error = err };
		var c = Sub(Sub(root, "data"), "config");
		var w = new WgInit { PresharedKey = S(c, "PresharedKey"), AllowedIps = S(c, "AllowedIPs"), AllowedIpsV6 = S(c, "AllowedIPsV6") };
		foreach (var x in Arr(c, "HashedCIDR")) if (x is string s && s.Length > 0) w.HashedCidr.Add(s);
		foreach (var x in Arr(c, "HashedCIDRv6")) if (x is string s && s.Length > 0) w.HashedCidrV6.Add(s);
		return w;
	}
	/// <summary>Client tunnel IPv4 from HashedCIDR + our public key (Desktop-App generateClientAddress:
	/// network | (first 4 bytes of sha256(pubkey) as a big-endian u32, masked to the host bits)).</summary>
	internal static string ClientAddress(string cidr, string publicKeyB64)
	{
		var parts = (cidr ?? "").Split('/');
		if (parts.Length != 2 || !WgConfig.IsIpv4(parts[0]) || !int.TryParse(parts[1], out int prefix) || prefix < 0 || prefix > 32) return null;
		byte[] key;
		try { key = Convert.FromBase64String(publicKeyB64 ?? ""); } catch { return null; }
		if (key.Length != 32) return null;
		uint net = 0; foreach (var o in parts[0].Split('.')) net = (net << 8) | uint.Parse(o);
		uint hostMask = prefix == 0 ? 0xFFFFFFFFu : (1u << (32 - prefix)) - 1;
		using var sha = SHA256.Create();
		var h = sha.ComputeHash(key);
		uint hash = ((uint)h[0] << 24) | ((uint)h[1] << 16) | ((uint)h[2] << 8) | h[3];
		uint ip = (net & ~hostMask) | (hash & hostMask);
		return (ip >> 24) + "." + ((ip >> 16) & 255) + "." + ((ip >> 8) & 255) + "." + (ip & 255);
	}
	/// <summary>Client tunnel IPv6 from HashedCIDRv6 + our public key (Desktop-App generateClientIpv6Address:
	/// host bits filled from sha256(pubkey) bit by bit). Null = no usable v6 (the config then stays v4-only).</summary>
	internal static string ClientAddressV6(string cidr, string publicKeyB64)
	{
		var parts = (cidr ?? "").Split('/');
		if (parts.Length != 2 || !WgConfig.IsIpv6(parts[0]) || !int.TryParse(parts[1], out int prefix) || prefix < 0 || prefix > 128) return null;
		byte[] key;
		try { key = Convert.FromBase64String(publicKeyB64 ?? ""); } catch { return null; }
		if (key.Length != 32) return null;
		var addr = ExpandV6(parts[0]); if (addr == null) return null;
		using var sha = SHA256.Create();
		var hash = sha.ComputeHash(key);
		for (int i = prefix; i < 128; i++)
		{
			int hb = i - prefix;
			bool bit = hb < 256 && (hash[hb / 8] & (1 << (7 - hb % 8))) != 0;
			if (bit) addr[i / 8] |= (byte)(1 << (7 - i % 8)); else addr[i / 8] &= (byte)~(1 << (7 - i % 8));
		}
		var groups = new string[8];
		for (int g = 0; g < 8; g++) groups[g] = ((addr[g * 2] << 8) | addr[g * 2 + 1]).ToString("x");
		return string.Join(":", groups);
	}
	static byte[] ExpandV6(string s)
	{
		try
		{
			var halves = s.Split(new[] { "::" }, StringSplitOptions.None);
			if (halves.Length > 2) return null;
			var left = halves[0].Length == 0 ? new string[0] : halves[0].Split(':');
			var right = halves.Length == 2 && halves[1].Length > 0 ? halves[1].Split(':') : new string[0];
			if (halves.Length == 1 && left.Length != 8) return null;
			if (left.Length + right.Length > 8) return null;
			var groups = new List<string>(left);
			while (groups.Count + right.Length < 8) groups.Add("0");
			groups.AddRange(right);
			var b = new byte[16];
			for (int g = 0; g < 8; g++)
			{
				if (!int.TryParse(groups[g], System.Globalization.NumberStyles.HexNumber, null, out int v) || v < 0 || v > 65535) return null;
				b[g * 2] = (byte)(v >> 8); b[g * 2 + 1] = (byte)v;
			}
			return b;
		}
		catch { return null; }
	}

	/// <summary>One usable datacenter + its best server (lowest load, force-disconnect servers out).</summary>
	internal sealed class Pick
	{
		internal Location Loc; internal Datacenter Dc; internal Server Srv;
		internal string Name => ApiNamePrefix + (Loc.CountryCode ?? "").ToLowerInvariant() + "-" + Dc.Id + "-" + Srv.Id;
	}
	/// <summary>Datacenters this account may use, best first: free datacenters before premium ones for a free
	/// account (premium ones are dropped entirely then — they would never handshake), then lowest server load.
	/// Iranian exits are out (an IR exit is no exit).</summary>
	internal static List<Pick> Picks(List<Location> locations, List<Server> servers, bool isPremium)
	{
		var byDc = (servers ?? new List<Server>()).Where(s => !s.ForceDisconnect)
			.GroupBy(s => s.DcId).ToDictionary(g => g.Key, g => g.OrderBy(s => s.NetLoad).ThenBy(s => s.Id).First());
		var picks = new List<Pick>();
		foreach (var loc in locations ?? new List<Location>())
		{
			string cc = WgConfig.CountryCode(loc.CountryCode);
			if (cc == null || cc == "IR") continue;
			foreach (var dc in loc.Datacenters)
			{
				if (dc.Premium && !isPremium) continue;
				if (!WgConfig.IsKey(dc.WgPubkey)) continue;
				if (!byDc.TryGetValue(dc.Id, out var srv)) continue;
				picks.Add(new Pick { Loc = loc, Dc = dc, Srv = srv });
			}
		}
		return picks.OrderBy(p => p.Dc.Premium).ThenBy(p => p.Srv.NetLoad).ThenBy(p => p.Loc.CountryCode, StringComparer.Ordinal).ThenBy(p => p.Dc.Id).ToList();
	}

	/// <summary>
	/// WireGuard .conf texts for WgStore (one per pick, capped): our private key, the hashed client address
	/// (+ v6 when the init answer gave one), Windscribe DNS, the datacenter's wg_pubkey, the init preshared key,
	/// full-tunnel AllowedIPs and the endpoint IP the PortMap's WireGuard row selects (ip/ip2/ip3/hostname).
	/// A pick whose endpoint is not a usable host/IP, or whose text WgConfig.Parse refuses, is dropped here.
	/// </summary>
	internal static List<WgConfig.Import> WgImports(List<Pick> picks, WgInit init, string privateKey, string publicKey,
		List<PortItem> portMap, long fetchedAtSec)
	{
		var outp = new List<WgConfig.Import>();
		if (init == null || !init.Ok || !WgConfig.IsKey(privateKey)) return outp;
		string addr4 = ClientAddress(init.HashedCidr[0], publicKey);
		if (addr4 == null) return outp;
		string addr6 = init.HashedCidrV6.Count > 0 ? ClientAddressV6(init.HashedCidrV6[0], publicKey) : null;
		string address = addr4 + "/32" + (addr6 != null ? ", " + addr6 + "/128" : "");
		string allowed = "0.0.0.0/0" + (addr6 != null ? ", ::/0" : "");
		var wgRow = PortFor(portMap, "WireGuard");
		int port = PortOf(portMap, "WireGuard");
		foreach (var p in (picks ?? new List<Pick>()).Take(MaxWgConfigs))
		{
			string host = p.Srv.IpFor(wgRow?.Use ?? "ip");
			if (string.IsNullOrEmpty(host) || WgConfig.EndpointOf(host + ":" + port) == null) continue;
			string text = "[Interface]\nPrivateKey = " + privateKey + "\nAddress = " + address + "\nDNS = 10.255.255.1\n"
				+ "[Peer]\nPublicKey = " + p.Dc.WgPubkey + "\nPresharedKey = " + init.PresharedKey
				+ "\nAllowedIPs = " + allowed + "\nEndpoint = " + host + ":" + port + "\nPersistentKeepalive = 25\n";
			if (!WgConfig.Parse(text, WgConfig.Source.Windscribe, p.Name, p.Loc.CountryCode).Ok) continue;
			outp.Add(new WgConfig.Import(text, p.Name, p.Loc.CountryCode, fetchedAtSec));
		}
		return outp;
	}

	// ───── OpenVPN (ServerCredentials + ServerConfigs) ─────
	/// <summary>ServerCredentials answer: data.username/password, each base64 (Desktop-App ServerCredentials).
	/// These are the account's OpenVPN credentials, not the login password.</summary>
	internal static (string User, string Pass) ParseServerCredentials(string json)
	{
		var d = Sub(Root(json), "data");
		string Dec(string k)
		{
			string v = S(d, k); if (string.IsNullOrEmpty(v)) return null;
			try { return Encoding.UTF8.GetString(Convert.FromBase64String(v)); } catch { return null; }
		}
		var (u, p) = (Dec("username"), Dec("password"));
		return string.IsNullOrEmpty(u) || string.IsNullOrEmpty(p) ? (null, null) : (u, p);
	}
	/// <summary>ServerConfigs answer: the whole body is one base64 OpenVPN template (Desktop-App doConnect);
	/// null = not that shape.</summary>
	internal static string ParseServerConfigs(string body)
	{
		string b = (body ?? "").Trim();
		if (b.Length == 0 || b.Length > 512 * 1024) return null;
		try
		{
			string text = Encoding.UTF8.GetString(Convert.FromBase64String(b));
			return text.Contains("dev ") || text.Contains("client") ? text : null;
		}
		catch { return null; }
	}
	// Directives a server template must never carry into a config handed to the official OpenVPN app:
	// anything that runs a program, opens a management socket, or points at a local file.
	static readonly string[] OvpnDrop = { "script-security", "up", "down", "route-up", "route-pre-down", "ipchange",
		"plugin", "management", "auth-user-pass", "remote", "port", "proto", "verify-x509-name", "connect-timeout" };
	/// <summary>
	/// One .ovpn for WgStore.AddOvpn: the sanitised template + remote/port/proto for this pick (PortMap UDP row),
	/// verify-x509-name of the datacenter, and the OpenVPN credentials inline. Null when the result is not a
	/// usable OpenVPN config (WgConfig.ParseOvpn) or a credential would break out of its block.
	/// </summary>
	internal static string OvpnText(string template, Pick p, List<PortItem> portMap, string user, string pass)
	{
		if (string.IsNullOrEmpty(template) || p == null || string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass)) return null;
		if (user.IndexOfAny(new[] { '\r', '\n', '<', '>' }) >= 0 || pass.IndexOfAny(new[] { '\r', '\n', '<', '>' }) >= 0) return null;
		if (p.Dc.OvpnX509.IndexOfAny(new[] { '\r', '\n' }) >= 0) return null;
		var udp = PortFor(portMap, "UDP");
		string host = p.Srv.IpFor(udp?.Use ?? "ip");
		if (string.IsNullOrEmpty(host) || host.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0) return null;
		var sb = new StringBuilder();
		bool inBlock = false;
		foreach (var raw in template.Replace("\r\n", "\n").Split('\n'))
		{
			string line = raw.Trim();
			if (line.StartsWith("<") && line.EndsWith(">") && !line.StartsWith("</")) inBlock = true;
			if (!inBlock)
			{
				string head = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant() ?? "";
				if (OvpnDrop.Contains(head)) continue;
			}
			if (line.StartsWith("</")) inBlock = false;
			sb.Append(raw.TrimEnd()).Append('\n');
		}
		string text = sb.ToString();
		if (!Regex.IsMatch(text, @"(?m)^client\s*$")) text = "client\n" + text;
		if (!Regex.IsMatch(text, @"(?m)^dev\s+tun")) text += "dev tun\n";
		text += "remote " + host + "\nport " + PortOf(portMap, "UDP") + "\nproto udp\nconnect-timeout 30\n";
		if (!string.IsNullOrEmpty(p.Dc.OvpnX509)) text += "verify-x509-name " + p.Dc.OvpnX509 + " name\n";
		text += "<auth-user-pass>\n" + user + "\n" + pass + "\n</auth-user-pass>\n";
		return WgConfig.ParseOvpn(text, p.Name) != null ? text : null;
	}
	/// <summary>OpenVPN imports for WgStore.AddOvpn (capped; template-sized).</summary>
	internal static List<WgConfig.Import> OvpnImports(List<Pick> picks, string template, List<PortItem> portMap,
		string user, string pass, long fetchedAtSec)
	{
		var outp = new List<WgConfig.Import>();
		foreach (var p in (picks ?? new List<Pick>()).Take(MaxOvpnConfigs))
		{
			string text = OvpnText(template, p, portMap, user, pass);
			if (text != null) outp.Add(new WgConfig.Import(text, p.Name, p.Loc.CountryCode, fetchedAtSec));
		}
		return outp;
	}

	// ───── stored session (DPAPI blob content; never the password) ─────
	internal sealed class Stored
	{
		internal string AuthHash, Username, DeviceId, WgPrivateKey, WgPublicKey;
		internal bool IsPremium; internal long TrafficUsed, TrafficMax;
	}
	static string J(string s) => WgConfig.J(s ?? "");
	/// <summary>Session blob text. Deliberately no password field exists to fill.</summary>
	internal static string StoredText(Stored s) =>
		"{\"authHash\":" + J(s.AuthHash) + ",\"username\":" + J(s.Username) + ",\"deviceId\":" + J(s.DeviceId)
		+ ",\"wgPrivateKey\":" + J(s.WgPrivateKey) + ",\"wgPublicKey\":" + J(s.WgPublicKey)
		+ ",\"isPremium\":" + (s.IsPremium ? "1" : "0") + ",\"trafficUsed\":" + s.TrafficUsed + ",\"trafficMax\":" + s.TrafficMax + "}";
	internal static Stored ParseStored(string text)
	{
		var d = Obj(Root(text));
		if (d == null || string.IsNullOrEmpty(S(d, "authHash")) || string.IsNullOrEmpty(S(d, "username"))) return null;
		return new Stored
		{
			AuthHash = S(d, "authHash"), Username = S(d, "username"), DeviceId = S(d, "deviceId") ?? "",
			WgPrivateKey = S(d, "wgPrivateKey") ?? "", WgPublicKey = S(d, "wgPublicKey") ?? "",
			IsPremium = I(d, "isPremium") == 1, TrafficUsed = (long)(N(d, "trafficUsed") ?? 0), TrafficMax = (long)(N(d, "trafficMax") ?? 0),
		};
	}
	/// <summary>Username shape the form accepts (Windscribe usernames; an email is not one).</summary>
	internal static bool ValidUsername(string u) => !string.IsNullOrWhiteSpace(u)
		&& Regex.IsMatch(u.Trim(), @"^[A-Za-z0-9_.\-]{3,64}$");
}
