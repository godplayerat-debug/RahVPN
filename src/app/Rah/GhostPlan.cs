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
	/// <summary>Country picks: "" = auto and "FAST" = fastest measured first, then nearest region to Iran, load last (Android parity, owner 2026-12-28); else a country code (fastest inside it).</summary>
	internal const string AutoPick = "", FastestPick = "FAST";
	/// <summary>Transport preference options (ghost.transport); auto = TransportOrder.</summary>
	internal static readonly Opt[] TransportOptions =
	{
		new("auto", "خودکار (پیشنهادی)", "REALITY، بعد WireGuard؛ اولی که وصل شد", "REALITY ← WireGuard"),
		new("reality", "فقط REALITY", "VLESS+REALITY روی TCP/443؛ برای شبکهٔ ایران بهترین", "فقط REALITY (TCP/443)"),
		new("wireguard", "فقط WireGuard", "WireGuard ساده روی UDP", "فقط WireGuard (UDP)"),
		new(DirectReality, "REALITY مستقیم (بدون واسط)", "VLESS+REALITY روی TCP/443 مستقیم از اینترنت خودتان؛ فقط دادهٔ تونل مستقیم است و API از واسط می‌رود", "REALITY مستقیم (API از واسط)"),
	};
	/// <summary>0.13.0 (owner 2026-12-27): REALITY tunnel straight from the user's own network. Batch 3 (Android d72f5f2): only the tunnel DATA is
	/// direct; the API still rides an intermediate (it is filtered directly in Iran: field log 2026-12-28 11:26 «REALITY مستقیم، بدون واسط» →
	/// SocketException → E191, while Auto via the fenix intermediate connected in 9 s).</summary>
	internal const string DirectReality = "reality-direct";
	internal static bool IsDirect(string pref) => NormalizeTransport(pref) == DirectReality;
	/// <summary>SOCKS uplink port for Ghostunnel API calls: always the intermediate when there is one, REALITY-direct included. 0 = no uplink.</summary>
	internal static int ApiUplinkFor(string pref, int uplinkPort) => uplinkPort;
	/// <summary>SOCKS uplink port the tunnel data is dialed through; 0 = direct (REALITY مستقیم).</summary>
	internal static int TunnelUplinkFor(string pref, int uplinkPort) => IsDirect(pref) ? 0 : uplinkPort;
	/// <summary>REALITY-direct: the intermediate is only needed for the API calls, so the built tunnel does not depend on it (Windows keeps it
	/// only while it carries the tunnel data).</summary>
	internal static bool KeepUplinkAfterBuild(string pref) => !IsDirect(pref);
	/// <summary>Server list to use: the fresh API list when it arrived, else the cached list (no intermediate in direct mode, or a transient API failure).</summary>
	internal static List<Server> ChooseServers(List<Server> fresh, string cachedJson) => fresh != null && fresh.Count > 0 ? fresh : ParseServers(cachedJson);
	/// <summary>
	/// P1 (E191 uplink-ready): before the first API call through an intermediate, prove the uplink SOCKS actually carries data
	/// (TCP+TLS to the API host through it — a SOCKS inbound can answer CONNECT before its outbound dials). Retry with growing
	/// backoff; the whole wait is bounded (delays + one probe timeout per attempt &lt;= UplinkWaitBudgetMs) and a failure is
	/// reported as «uplink not ready, API never called», never as a bare API-down after a 30 s call timeout.
	/// </summary>
	internal static readonly int[] UplinkWaitDelaysMs = { 0, 500, 1000, 2000 };
	// Field 2026-12-30 (Irancell, fenix ZA exit): a 2.5 s TLS probe through the just-started intermediate timed out twice and only the
	// 3rd attempt passed (8.7 s); earlier the same shape failed all 4 (E191). The path RTT alone eats 2.5 s, so one attempt gets 4 s —
	// success then usually lands on attempt 1-2, earlier than fail+retry; the bounded total grows accordingly (delays 3.5 s + 4x4 s).
	internal const int UplinkProbeTimeoutMs = 4000, UplinkWaitBudgetMs = 20000;
	/// <summary>Precise E191 detail when the intermediate never became ready: port, attempts, elapsed, and that no API call was made.</summary>
	internal static string UplinkNotReadyText(int port, int attempts, long elapsedMs) =>
		$"واسط Ghostunnel (پورت {port}) پس از {attempts} تلاش در {elapsedMs / 1000.0:0.0} ثانیه آماده نشد؛ API اصلاً صدا زده نشد (موتور واسط بالا نیامده یا داده رد نمی‌کند)";
	/// <summary>Fixed direct-ghost uplink (10897) failed with E191: fall through ONCE to the normal uplink race
	/// (Fenix/Free/Psiphon/WARP) instead of returning — the ByeDPI helper may not carry the API while another uplink does.
	/// Only E191 (API/uplink down), never quota/login/transport failures, never when cancelled.</summary>
	internal static bool FallThroughFixedUplink(string code, bool cancelled) => code == ApiDown && !cancelled;
	/// <summary>Field 2026-12-31: fixed intermediate (10897/ByeDPI) always timed out 4 tries/19.6 s
	/// before direct API was tried serially. Race them from the start: first path that proves
	/// TCP+TLS to the API host wins. Returns uplink port to use (0 = direct), -1 = neither.</summary>
	internal static int ApiRaceWinner(int uplinkPort, bool directOk, bool uplinkOk, bool directFirst) =>
		directOk && uplinkOk ? (directFirst ? 0 : uplinkPort) : directOk ? 0 : uplinkOk ? uplinkPort : -1;
	/// <summary>Probe failure stage for the log: socks / tls / timeout / reset / other (never a bare -1).</summary>
	internal static string ProbeStageText(string stage) => stage switch
	{
		"socks" => "SOCKS واسط جواب نداد", "tls" => "TLS کامل نشد", "timeout" => "مهلت تمام شد (blackhole)",
		"reset" => "اتصال reset شد", _ => "خطای دیگر",
	};
	/// <summary>E191 text for the path actually used, so the log never claims an uplink that was not there.</summary>
	internal static string ApiDownText(bool direct, bool hasUplink) =>
		direct && hasUplink ? "API ‏Ghostunnel از داخل واسط جواب نداد (تونل REALITY مستقیم است؛ واسط API قطع یا فیلتر است)"
		: direct ? "API ‏Ghostunnel مستقیم جواب نداد (در ایران فیلتر است و واسطی برای API وصل نشد)"
		: !hasUplink ? "API ‏Ghostunnel مستقیم جواب نداد (فیلتر است؛ اول RahVPN یا یک VPN با خروجی غیرایرانی را وصل کنید)"
		: "API ‏Ghostunnel از داخل واسط جواب نداد (فیلتر یا واسط قطع است)";
	/// <summary>
	/// Batch 3 (field 284043c, Ghostunnel Auto: one E301 with ~8 s outage that healed by itself; cause not provable from the log): the E301 line says
	/// which intermediate carries the tunnel, whether its engine is alive, and — when it was restarted for a new Fenix pass within ChainSwapRecentSec —
	/// how long ago. "" = no intermediate (REALITY-direct / other methods).
	/// </summary>
	internal const int ChainSwapRecentSec = 120;
	internal static string ChainNote(string upName, bool upAlive, double? swapAgoSec)
	{
		if (string.IsNullOrEmpty(upName)) return "";
		var s = " • واسط " + upName + (upAlive ? ": موتور زنده" : ": موتور بسته شده");
		if (swapAgoSec.HasValue && swapAgoSec.Value >= 0 && swapAgoSec.Value <= ChainSwapRecentSec)
			s += $"، {swapAgoSec.Value:0} ثانیه پیش برای بلیت تازهٔ فایرفاکس دوباره اجرا شد";
		return s;
	}
	/// <summary>Full exception for the log: type + message (+ the first inner exception), never the bare type ("SocketException" taught us).</summary>
	internal static string ExceptionText(Exception e)
	{
		if (e == null) return "";
		static string One(Exception x) { var m = (x.Message ?? "").Replace("\r", " ").Replace("\n", " ").Trim(); return x.GetType().Name + (m.Length > 0 ? ": " + (m.Length > 200 ? m.Substring(0, 200) : m) : ""); }
		var s = One(e);
		var inner = e.InnerException;
		if (inner != null && inner.Message != e.Message) s += " ← " + One(inner);
		if (e is System.Net.Sockets.SocketException se) s += " (" + se.SocketErrorCode + ")";
		else if (inner is System.Net.Sockets.SocketException ise) s += " (" + ise.SocketErrorCode + ")";
		return s;
	}
	/// <summary>
	/// Batch 3: HTTP/1.1 response bytes (chunked or not) → (status, UTF-8 body). Chunk sizes are BYTE counts, so the body is cut and joined as bytes
	/// and decoded once at the end (was GhostNet.ParseHttp on the decoded string: chunks cut by chars, which corrupted multi-byte UTF-8 — Persian /
	/// emoji city names — and could throw on a short last chunk). Chunk extensions («;name=value») are ignored; a bad / zero size ends the body.
	/// </summary>
	internal static (int St, string Body) ParseHttp(byte[] raw)
	{
		if (raw == null || raw.Length == 0) return (0, "");
		int he = Find(raw, 0, 13, 10, 13, 10);
		if (he < 0) return (0, "");
		string head = Encoding.ASCII.GetString(raw, 0, he);
		int sp = head.IndexOf(' ');
		if (sp < 0 || head.Length < sp + 4 || !int.TryParse(head.Substring(sp + 1, 3), out int st)) return (0, "");
		int bs = he + 4;
		if (!head.ToLowerInvariant().Contains("transfer-encoding: chunked")) return (st, Encoding.UTF8.GetString(raw, bs, raw.Length - bs));
		var body = new System.IO.MemoryStream();
		int i = bs;
		while (i < raw.Length)
		{
			int eol = Find(raw, i, 13, 10); if (eol < 0) break;
			string size = Encoding.ASCII.GetString(raw, i, eol - i); int semi = size.IndexOf(';'); if (semi >= 0) size = size.Substring(0, semi);
			if (!int.TryParse(size.Trim(), System.Globalization.NumberStyles.HexNumber, null, out int len) || len <= 0) break;
			int from = eol + 2, n = Math.Min(len, raw.Length - from);
			if (n <= 0) break;
			body.Write(raw, from, n);
			i = from + len + 2;
		}
		return (st, Encoding.UTF8.GetString(body.ToArray()));
	}
	static int Find(byte[] a, int from, params byte[] pat)
	{
		for (int i = Math.Max(0, from); i + pat.Length <= a.Length; i++)
		{
			int k = 0; while (k < pat.Length && a[i + k] == pat[k]) k++;
			if (k == pat.Length) return i;
		}
		return -1;
	}
	internal static string NormalizeTransport(string v) => TransportOptions.Any(o => o.Id == (v ?? "").Trim().ToLowerInvariant()) ? (v ?? "").Trim().ToLowerInvariant() : "auto";
	internal static string[] TransportOrderFor(string pref)
	{
		pref = NormalizeTransport(pref);
		return pref == "auto" ? TransportOrder.Where(Buildable).ToArray() : pref == DirectReality ? new[] { "reality" } : Buildable(pref) ? new[] { pref } : Array.Empty<string>();
	}
	/// <summary>
	/// 2026-12-29 (owner item 5): transports this build can turn into an engine config. hysteria2 cannot be built: the bundled Xray-core
	/// (Windows and Android) has no Hysteria2 outbound, and sing-box here only runs the TUN; so it is never requested from the API (each
	/// POST /v1/tunnels costs a device slot) — it was asked for and then dropped («پشتیبانی نمی‌شود»), wasting an attempt.
	/// 2026-12-30 owner: the AmneziaWG (mask) option is removed entirely — upstream Xray-core has no AmneziaWG outbound, so it
	/// could never connect; a stored amneziawg pref normalizes to auto.
	/// </summary>
	internal static bool Buildable(string transport) => transport == "reality" || transport == "wireguard";
	internal const string SignInButton = "ورود به حساب Ghostunnel";
	internal const string LoginNeeded = "E187", Quota = "E188", DeviceLimit = "E189", NoServer = "E190",
		ApiDown = "E191", TransportDown = "E192", Premium = "E193", TwoFactor = "E194";

	internal static string Text(string code) => code switch
	{
		LoginNeeded => "ورود به حساب Ghostunnel لازم است (یا ورود منقضی شده)",
		Quota => "سهمیهٔ ماهانهٔ Ghostunnel تمام شده است (رایگان: ۱۰ گیگابایت)",
		DeviceLimit => "همهٔ اتصال‌های پلن Ghostunnel در حال استفاده‌اند",
		NoServer => "سرور Ghostunnel در دسترس نیست",
		ApiDown => "API ‏Ghostunnel جواب نداد (فیلتر یا واسط قطع است)",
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
	/// <summary>LatencyMs: measured connect time when known (API field or GhostNet probe), null = unmeasured. Host: probe target when the API lists one ("" = none).</summary>
	internal sealed class Server { internal int Id, Load; internal string Name, Cc, City; internal List<string> Transports = new(); internal int? LatencyMs; internal int? ApiLatencyMs; internal string Host = ""; }
	/// <summary>ترتیب تلاش ما برای شبکهٔ ایران: REALITY (TCP/443) ← Hysteria2 (UDP/443) ← WireGuard.</summary>
	internal static readonly string[] TransportOrder = { "reality", "hysteria2", "wireguard" };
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
				ApiLatencyMs = LatencyOf(s), Host = HostOf(s),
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
	/// <summary>Latency the API may list for a server (first of latency_ms / latency / ping_ms / ping / rtt_ms, ≥ 0); null = unmeasured.</summary>
	static int? LatencyOf(object s)
	{
		foreach (var k in new[] { "latency_ms", "latency", "ping_ms", "ping", "rtt_ms" }) { var v = N(s, k); if (v.HasValue) return v.Value >= 0 ? (int)v.Value : null; }
		return null;
	}
	/// <summary>Probe target the API may list for a server (first non-empty of host / hostname / address / endpoint / ip, port and [] stripped); "" = none.</summary>
	static string HostOf(object s)
	{
		var h = HostField(s);
		if (h.Length > 0) return h;
		// 2026-12-29 (item 5, batch-1 open point): the live list puts the address inside transports[] — the REALITY one first (it is what the
		// probe measures: TCP/443), then any other transport's; without it «fastest» / REALITY-direct never measured anything
		foreach (var want in new[] { "reality", null })
			foreach (var t in Arr(s, "transports"))
			{
				if (want != null && S(t, "protocol") != want) continue;
				h = HostField(t); if (h.Length > 0) return h;
			}
		return "";
	}
	static string HostField(object s)
	{
		foreach (var k in new[] { "host", "hostname", "address", "endpoint", "ip", "server" })
		{
			var h = (S(s, k) ?? "").Trim(); if (h.Length == 0) continue;
			if (h.StartsWith("[")) { int e = h.IndexOf(']'); return e > 0 ? h.Substring(1, e - 1) : h.Trim('[', ']'); }
			int c = h.IndexOf(':'); if (c >= 0 && h.IndexOf(':', c + 1) < 0) h = h.Substring(0, c);
			return h.Trim('[', ']');
		}
		return "";
	}

	/// <summary>
	/// نزدیکی منطقه به ایران برای «خودکار»: ۰ خاورمیانه/قفقاز/آسیای مرکزی، ۱ اروپا، ۲ آسیای جنوبی/شرقی، ۳ قارهٔ آمریکا/آفریقا، ۴ اقیانوسیه و بقیه.
	/// لاگ میدانی: خودکار با معیار فقط بار، سیدنی (AU، ۴۳۹ms) را برداشت و بعد ~۱۰ دقیقه E301 شد. همان جدول اندروید (GhostPlan.regionRank).
	/// </summary>
	internal static int RegionRank(string cc) => (cc ?? "").Trim().ToUpperInvariant() switch
	{
		"TR" or "AE" or "QA" or "SA" or "KW" or "OM" or "BH" or "IL" or "EG" or "GE" or "AM" or "AZ"
			or "KZ" or "TM" or "TJ" or "UZ" or "KG" or "AF" or "IQ" or "JO" or "LB" or "CY" => 0,
		"DE" or "NL" or "FR" or "GB" or "CH" or "AT" or "BE" or "LU" or "PL" or "CZ" or "SK" or "HU"
			or "RO" or "BG" or "RS" or "HR" or "SI" or "BA" or "ME" or "MK" or "AL" or "GR" or "IT" or "ES"
			or "PT" or "IE" or "DK" or "SE" or "NO" or "FI" or "EE" or "LV" or "LT" or "UA" or "MD" or "BY"
			or "RU" or "MT" or "IS" => 1,
		"IN" or "PK" or "NP" or "LK" or "BD" or "SG" or "HK" or "JP" or "KR" or "TW" or "ID" or "MY"
			or "TH" or "VN" or "PH" or "CN" or "KH" or "MM" => 2,
		"US" or "CA" or "MX" or "BR" or "AR" or "CO" or "PE" or "CL" or "ZA" or "NG" or "KE" => 3,
		_ => 4,
	};

	/// <summary>
	/// Ordered candidates for the first transport (preference order) that has any server: chosen-country servers before others
	/// ("" / FAST = anywhere), then fastest measured latency first (unmeasured last), nearest region to Iran breaks latency ties,
	/// load last (nothing measured → all tie on latency, so region then load decides). Android GhostPlan.candidates.
	/// </summary>
	internal static List<(Server Srv, string Transport)> Candidates(List<Server> l, string cc, string transportPref = "auto", int limit = ProbeCount)
	{
		var r = new List<(Server, string)>();
		if (l == null || l.Count == 0 || limit <= 0) return r;
		cc = (cc ?? "").Trim().ToUpperInvariant();
		bool any = cc.Length == 0 || cc == FastestPick;
		foreach (var t in TransportOrderFor(transportPref))
		{
			var c = l.Where(s => s.Transports.Contains(t)).OrderBy(s => any || s.Cc == cc ? 0 : 1)
				.ThenBy(s => s.LatencyMs ?? int.MaxValue).ThenBy(s => RegionRank(s.Cc)).ThenBy(s => s.Load).Take(limit).ToList();
			if (c.Count > 0) { foreach (var s in c) r.Add((s, t)); return r; }
		}
		return r;
	}

	/// <summary>Servers measured before any tunnel exists (GhostNet.ProbeHostsAsync): at most this many, each within ProbeTimeoutMs, all within ProbeBudgetMs.</summary>
	// Field 2026-12-30: 0 of 3 servers measured — the probe (1.5 s, through the intermediate) was shorter than the uplink-readiness
	// probe (2.5 s) that had just barely passed on the same path, plus the extra hop to the server. Probe gets 4 s (same as uplink),
	// budget 4.5 s, but waiting stops ProbeGraceMs after the first measurement so a dead/slow server cannot hold the connect.
	internal const int ProbeCount = 6, ProbeTimeoutMs = 4000, ProbeBudgetMs = 4500, ProbeGraceMs = 1000;
	/// <summary>Stop waiting for server probes: all measured, or first measurement + grace elapsed, or budget elapsed. firstMs &lt; 0 = none yet.</summary>
	internal static bool ProbeWaitDone(int measured, int total, long elapsedMs, long firstMs) =>
		total <= 0 || measured >= total || elapsedMs >= ProbeBudgetMs || (measured > 0 && firstMs >= 0 && elapsedMs - firstMs >= ProbeGraceMs);
	/// <summary>Overall Ghost connect wall-clock budget (field 2026-12-30 warp-via-ghost ~70 s stall: 4 tunnel attempts x 30 s
	/// per-call timeout, no total cap). Per-call deadlines are unchanged (slow networks); only the total is capped, checked
	/// before each attempt and enforced with a linked token.</summary>
	internal const int ConnectBudgetMs = 45000;
	internal static bool ConnectAttemptAllowed(long elapsedMs) => elapsedMs < ConnectBudgetMs;

	/// <summary>
	/// Bounded probe set spread across regions, so measured-latency-first can find a far-but-fast server: already-measured servers first,
	/// then round-robin by region rank (nearest first), load order inside a region. Explicit country = only that country's servers;
	/// elsewhere only when the chosen country has none at all (matches Pick). Android GhostPlan.probeCandidates (d72f5f2).
	/// </summary>
	internal static List<(Server Srv, string Transport)> ProbeCandidates(List<Server> l, string cc, string transportPref = "auto", int limit = ProbeCount)
	{
		var r = new List<(Server, string)>();
		if (l == null || l.Count == 0 || limit <= 0) return r;
		var want = (cc ?? "").Trim().ToUpperInvariant();
		if (want.Length > 0 && want != FastestPick)
		{
			var inside = Candidates(l, cc, transportPref, l.Count).Where(x => x.Srv.Cc == want).Take(limit).ToList();
			return inside.Count > 0 ? inside : Candidates(l, cc, transportPref, limit);
		}
		foreach (var t in TransportOrderFor(transportPref))
		{
			var pool = l.Where(s => s.Transports.Contains(t)).ToList();
			if (pool.Count == 0) continue;
			var outL = pool.Where(s => s.LatencyMs != null).OrderBy(s => s.LatencyMs).ThenBy(s => RegionRank(s.Cc)).ThenBy(s => s.Load).ToList();
			var byRegion = pool.Where(s => s.LatencyMs == null).GroupBy(s => RegionRank(s.Cc)).OrderBy(g => g.Key)
				.Select(g => new Queue<Server>(g.OrderBy(s => s.Load))).ToList();
			while (outL.Count < limit && byRegion.Any(q => q.Count > 0))
				foreach (var q in byRegion) if (q.Count > 0 && outL.Count < limit) outL.Add(q.Dequeue());
			foreach (var s in outL.Take(limit)) r.Add((s, t));
			return r;
		}
		return r;
	}

	/// <summary>
	/// بهترین (سرور، پروتکل) = اولین Candidates: پروتکل به ترتیب ترجیح کاربر؛ کشور انتخابی اول (اگر آن کشور برای این پروتکل سروری ندارد،
	/// سریع‌ترین جای دیگر با همان پروتکل، پیش از پروتکل بعدی)؛ بعد کمترین تأخیر اندازه‌گیری‌شده، نزدیک‌ترین منطقه، بار آخر.
	/// </summary>
	internal static (Server Srv, string Transport) Pick(List<Server> l, string cc, string transportPref = "auto")
	{
		var c = Candidates(l, cc, transportPref, 1);
		return c.Count > 0 ? c[0] : (null, null);
	}
	/// <summary>
	/// 2026-12-29 (owner items 5 + 7, field: the same failed server was retried 4 times): the next (server, transport) to try = the first in
	/// Pick order whose pair was not tried in this connect and whose server did not fail recently (DeadServers); servers that failed recently
	/// only when nothing else is left. The old loop filtered servers by «has any untried transport» and then picked the preference-order
	/// transport again, so a server with reality + wireguard got reality four times.
	/// </summary>
	internal static (Server Srv, string Transport) NextPick(List<Server> l, string cc, string transportPref, ICollection<string> tried, Func<int, bool> dead = null)
	{
		if (l == null || l.Count == 0) return (null, null);
		tried ??= new List<string>();
		foreach (bool allowDead in new[] { false, true })
		{
			if (allowDead && dead == null) break;
			foreach (var t in TransportOrderFor(transportPref))
			{
				var pool = l.Where(x => x.Transports.Contains(t) && !tried.Contains(TryKey(x, t)) && (allowDead || dead == null || !dead(x.Id))).ToList();
				var c = Candidates(pool, cc, t, 1);
				if (c.Count > 0) return c[0];
			}
		}
		return (null, null);
	}
	internal static string TryKey(Server s, string transport) => s.Id + ":" + transport;
	/// <summary>Servers whose tunnel failed (build error, no data, engine died): skipped for DeadSec by NextPick (items 5 / 7). Thread-safe.</summary>
	internal sealed class DeadServers
	{
		internal const long DeadSec = 600;
		readonly Dictionary<int, long> at = new();
		internal void Mark(int id, long nowSec) { if (id <= 0) return; lock (at) at[id] = nowSec; }
		internal bool IsDead(int id, long nowSec) { lock (at) return at.TryGetValue(id, out var t) && nowSec - t < DeadSec; }
		internal void Clear() { lock (at) at.Clear(); }
	}

	/// <summary>کشورهای فهرست سرورها (کد + نام شهر نمونه)، مرتب؛ برای انتخاب‌گر کشور و MethodCatalog هارک.</summary>
	internal static List<(string Cc, string City)> Countries(string json) => CountriesOf(ParseServers(json));
	internal static List<(string Cc, string City)> CountriesOf(List<Server> l) =>
		(l ?? new List<Server>()).Where(s => s.Cc.Length == 2).GroupBy(s => s.Cc)
			.Select(g => (g.Key, g.OrderBy(s => s.Load).First().City)).OrderBy(x => x.Key).ToList();
	/// <summary>گزینه‌های کشور: خودکار، سریع‌ترین، بعد هر کشور فهرست سرورها (آخرین فهرست ذخیره‌شده وقتی وصل نیستید).</summary>
	internal static Opt[] CountryOptions(List<(string Cc, string City)> countries)
	{
		var list = new List<Opt>
		{
			new(AutoPick, "خودکار (پیشنهادی)", "سریع‌ترین سرور با اندازه‌گیری واقعی اتصال؛ در تساوی نزدیک‌ترین منطقه به ایران، بار آخر", "سریع‌ترین، بعد نزدیک‌ترین منطقه"),
			new(FastestPick, "سریع‌ترین", "سریع‌ترین سرور با اندازه‌گیری واقعی اتصال، در هر کشوری", "سریع‌ترین، هر کشور"),
		};
		// 2026-12-29 (item 5): no invented SG/AU list while disconnected — the caller passes the cached server list's countries (GhostNet.KnownCountries)
		var cs = countries ?? new List<(string, string)>();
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
	/// <summary>2026-12-29 (item 5: quota was lost on restart): the last read quota on disk (no secrets) — "used total unixSec".</summary>
	internal static string QuotaStoreText(long used, long total, long atSec) => used + " " + total + " " + atSec;
	internal static (long Used, long Total, long At)? ParseQuotaStore(string text)
	{
		var f = (text ?? "").Trim().Split(' ');
		if (f.Length != 3 || !long.TryParse(f[0], out var u) || !long.TryParse(f[1], out var t) || !long.TryParse(f[2], out var a) || t <= 0 || u < 0) return null;
		return (u, t, a);
	}
	internal static string QuotaTextOf(long used, long total)
	{
		double left = Math.Max(0, total - used) / 1073741824.0;
		return $"{left:0.#} از {total / 1073741824.0:0.#} گیگابایت Ghostunnel مانده (مصرف {used / 1073741824.0:0.#} گیگابایت)";
	}
	internal static string QuotaText(string json)
	{
		var q = QuotaValues(json); if (q == null) return null;
		return QuotaTextOf(q.Value.Used, q.Value.Total);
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
	/// <summary>خروجی xray برای WireGuard از config پاسخ API + کلید خصوصی دستگاه؛ null = ناقص.</summary>
	internal static string WireGuardOutbound(string tunnelJson, string privateKey)
	{
		var c = Get(Root(tunnelJson), "config"); var iface = Get(c, "interface"); var peer = Get(c, "peer");
		string addr = S(iface, "address"), ep = S(peer, "endpoint"), pub = S(peer, "public_key");
		if (string.IsNullOrEmpty(addr) || string.IsNullOrEmpty(ep) || string.IsNullOrEmpty(pub) || string.IsNullOrEmpty(privateKey)) return null;
		int ci = ep.LastIndexOf(':'); if (ci <= 0 || !int.TryParse(ep.Substring(ci + 1), out int port)) return null;
		string host = ep.Substring(0, ci).Trim('[', ']');
		return "{\"protocol\":\"wireguard\",\"tag\":\"ghost\",\"settings\":{\"secretKey\":" + J(privateKey)
			+ ",\"address\":[" + J(addr) + "],\"peers\":[{\"publicKey\":" + J(pub) + ",\"endpoint\":" + J(host + ":" + port)
			+ ",\"keepAlive\":" + StabilityPlan.EngineFixedSeconds(StabilityPlan.CurrentKeepaliveOn, StabilityPlan.CurrentKeepaliveFrom, StabilityPlan.CurrentKeepaliveTo) + "}],\"mtu\":1280}}";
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
			+ "  " + FreeConfig.XrayPolicy + "\n"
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
