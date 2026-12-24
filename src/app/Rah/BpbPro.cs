using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.12.2-pro-panels (owner request 2026-12-23 13:4x, «پنل‌ها», only with «گزینه‌های حرفه‌ای»): 1) choosing the saved BPB config to connect with
/// (chosen.txt, last result per config in results.txt, rename / delete), 2) the in-app config builder («ساخت کانفیگ»: vless / trojan over ws with
/// any port, address, SNI, Host, path, early data, fingerprint, ALPN, fragment), 3) the BPB panel's own settings API (login, read, save, reset,
/// Warp renew, password). Every outside effect goes through <see cref="BpbPanel.Io"/>; tools/protest checks it against fakes, and the shapes
/// were checked against the bundled worker.js v5.1.1 running in workerd. Shared decisions: docs/HANDOFF-pro-panels-0.12.2.md.
/// </summary>
internal static class BpbPro
{
	/// <summary>Error codes (Windows E146–E148; Android uses E149–E151).</summary>
	internal const string LoginFailed = "E146", SaveFailed = "E147", BuildBad = "E148";
	internal const string AutoTitle = "خودکار (بهترین کانفیگ)", NotTested = "آزمون نشده";

	// ── 1. chosen config + last results ─────────────────────────────────────────────────────────────────────────────────────────────
	internal static string ChosenFile(string dir) => Path.Combine(dir, "chosen.txt");
	internal static string ResultsFile(string dir) => Path.Combine(dir, "results.txt");

	/// <summary>ServerKey of the chosen config, "" = «خودکار».</summary>
	internal static string LoadChosen(string dir)
	{
		try { return File.Exists(ChosenFile(dir)) ? (File.ReadAllText(ChosenFile(dir)).Split('\n')[0] ?? "").Trim() : ""; } catch { return ""; }
	}
	internal static void SaveChosen(string dir, string key)
	{
		try
		{
			if (string.IsNullOrWhiteSpace(key)) { File.Delete(ChosenFile(dir)); return; }
			Directory.CreateDirectory(dir); File.WriteAllText(ChosenFile(dir), key.Trim() + "\n", new UTF8Encoding(false));
		}
		catch { }
	}
	/// <summary>The chosen link among the saved ones (same server after a re-fetch), or null = «خودکار» (also when it is no longer in the list).</summary>
	internal static FreeConfig.Link Chosen(string dir, IList<FreeConfig.Link> links)
	{
		var k = LoadChosen(dir);
		return k == "" ? null : links.FirstOrDefault(l => BpbPanel.ServerKey(l) == k);
	}

	internal sealed class Result { internal string Key, Detail; internal bool Ok; internal int Ms; internal long At; }
	static string Clean(string s) => Regex.Replace(s ?? "", "[\t\r\n]+", " ").Trim();
	internal static Dictionary<string, Result> LoadResults(string dir)
	{
		var d = new Dictionary<string, Result>();
		try
		{
			if (!File.Exists(ResultsFile(dir))) return d;
			foreach (var line in File.ReadAllLines(ResultsFile(dir)))
			{
				var p = line.Split('\t');
				if (p.Length < 5 || p[0] == "" || (p[1] != "ok" && p[1] != "fail")) continue;
				int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms);
				long.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out long at);
				d[p[0]] = new Result { Key = p[0], Ok = p[1] == "ok", Ms = ms, At = at, Detail = p[4] };
			}
		}
		catch { }
		return d;
	}
	/// <summary>Writes these results over the old ones of the same configs (others kept).</summary>
	internal static void SaveResults(string dir, IEnumerable<Result> rs)
	{
		try
		{
			var d = LoadResults(dir);
			foreach (var r in rs) if (r?.Key != null && r.Key != "") d[r.Key] = r;
			Directory.CreateDirectory(dir);
			File.WriteAllLines(ResultsFile(dir), d.Values.Select(r => string.Join("\t", Clean(r.Key), r.Ok ? "ok" : "fail", r.Ms.ToString(CultureInfo.InvariantCulture),
				r.At.ToString(CultureInfo.InvariantCulture), Clean(r.Detail))), new UTF8Encoding(false));
		}
		catch { }
	}
	/// <summary>Results of one staged pick (FreeConfigScan.Outcome.Tried): ok with the exit for the configs that passed, fail with the reason for the rest tested.</summary>
	internal static List<Result> FromScan(FreeConfigScan.Outcome o, long now) =>
		o.Tried.Select(t => new Result { Key = BpbPanel.ServerKey(t.Link), Ok = t.Ms >= 0, Ms = Math.Max(0, t.Ms), At = now, Detail = t.Ms >= 0 ? t.Loc : t.Why }).ToList();

	/// <summary>Row of the saved list: «{name} • {proto} {address}:{port} • {last}».</summary>
	internal static string RowText(FreeConfig.Link l, Result r, TimeSpan utcOffset)
	{
		string name = string.IsNullOrWhiteSpace(l.Name) ? "بی‌نام" : l.Name.Trim();
		string last = r == null ? NotTested
			: r.Ok ? $"✓ {r.Detail} {r.Ms} ms ({DateTimeOffset.FromUnixTimeSeconds(r.At).ToOffset(utcOffset):HH:mm})"
			: $"✗ {r.Detail}";
		return $"{name} • {l.Proto} {l.Host}:{l.Port} • {last}";
	}

	/// <summary>
	/// 0.12.2-pro-panels (owner screenshot 15:5x: rows like «… ja3sax9x.godplayerat.workers.dev:443» and «IPv4 : 443 · vless…» cut on both sides):
	/// a short two-line row of «انتخاب کانفیگ». Top (left-to-right): «{n}. {proto} {address}:{port}» (IPv6 in [ ]); bottom: «✓ {exit} · {ms} ms · {HH:mm}»,
	/// «✗ {reason}» or «آزمون نشده». The name and the whole link go to the tooltip (<see cref="RowTip"/>).
	/// </summary>
	internal static (string Top, string Bottom) RowLines(int n, FreeConfig.Link l, Result r, TimeSpan utcOffset)
	{
		string host = (l.Host ?? "").Contains(":") ? "[" + l.Host + "]" : l.Host;
		string bottom = r == null ? NotTested
			: r.Ok ? $"✓ {r.Detail} · {r.Ms} ms · {DateTimeOffset.FromUnixTimeSeconds(r.At).ToOffset(utcOffset):HH:mm}"
			: $"✗ {r.Detail}";
		return ($"{n}. {l.Proto} {host}:{l.Port}", bottom);
	}
	// ── 0.12.2-ui: «کانفیگ BPB» picker on the connect page (owner request 2026-12-24, like the «کشور کانفیگ» picker of «کانفیگ رایگان») ──
	/// <summary>Title of the picker's first item (no chosen config: every saved config is tested and the best connects).</summary>
	internal const string PickAuto = "خودکار (بهترین)";
	/// <summary>Hint under the picker when nothing is saved (the picker is shown but disabled, only «خودکار»).</summary>
	internal const string PickNone = "هنوز کانفیگ BPB ذخیره نشده؛ از بخش «پنل‌ها» اضافه کنید";
	/// <summary>One picker item: Key = ServerKey ("" = «خودکار»), Title = «{n}. {proto} {address}:{port}» (left-to-right, starts with U+200E so the
	/// number stays at the left in the right-to-left list), Desc = last result («✓ {exit} · {ms} ms · {HH:mm}» / «✗ {reason}» / «آزمون نشده»),
	/// Tip = name + whole link, Tone = 1 ok, −1 failed, 0 not tested.</summary>
	internal sealed class PickItem { internal string Key, Title, Desc, Tip; internal int Tone; }
	/// <summary>«خودکار (بهترین)» then every saved config in list order with its last stage-2 result; same rows as «انتخاب کانفیگ» in «پنل‌ها».</summary>
	internal static List<PickItem> PickItems(IList<FreeConfig.Link> links, IDictionary<string, Result> results, TimeSpan utcOffset)
	{
		links ??= new List<FreeConfig.Link>();
		var l = new List<PickItem> { new PickItem { Key = "", Title = PickAuto,
			Desc = links.Count == 0 ? PickNone : $"همهٔ {links.Count} کانفیگ آزمون می‌شوند و بهترین وصل می‌شود (+ پشتیبان‌ها)", Tip = AutoTitle } };
		int n = 0;
		foreach (var k in links)
		{
			var key = BpbPanel.ServerKey(k);
			Result r = null; if (results != null) results.TryGetValue(key, out r);
			var (top, bottom) = RowLines(++n, k, r, utcOffset);
			l.Add(new PickItem { Key = key, Title = "\u200E" + top, Desc = bottom, Tip = RowTip(k), Tone = r == null ? 0 : r.Ok ? 1 : -1 });
		}
		return l;
	}
	/// <summary>Index of the chosen config among <see cref="PickItems"/> (0 = «خودکار», also for a chosen key no longer saved).</summary>
	internal static int PickIndex(IList<PickItem> items, string chosenKey)
	{
		if (string.IsNullOrWhiteSpace(chosenKey) || items == null) return 0;
		for (int i = 1; i < items.Count; i++) if (items[i].Key == chosenKey.Trim()) return i;
		return 0;
	}
	/// <summary>Log line of a picker change («از اتصال بعدی»).</summary>
	internal static string PickLog(FreeConfig.Link l) => $"{BpbPanel.ModeTitle}: اتصال با " + (l == null ? PickAuto
		: "«" + (string.IsNullOrWhiteSpace(l.Name) ? "بی‌نام" : l.Name.Trim()) + "» (" + l.Proto + " " + l.Host + ":" + l.Port + ")") + " (از اتصال بعدی)";
	/// <summary>
	/// Log line when the chosen config did not answer. Like the «کشور کانفیگ» picker of «کانفیگ رایگان» (a chosen country never falls back to another
	/// country), a chosen BPB config never falls back to the other saved configs: the connection ends with E139 and this line says so.
	/// </summary>
	internal static string ChosenFailLog(FreeConfig.Link l, string why) =>
		$"✗ {BpbPanel.ModeTitle}: کانفیگ انتخاب‌شده «{(string.IsNullOrWhiteSpace(l?.Name) ? "بی‌نام" : l.Name.Trim())}» ({l?.Proto} {l?.Host}:{l?.Port}) جواب نداد"
		+ (string.IsNullOrWhiteSpace(why) ? "" : $" ({why.Trim()})") + $"؛ به کانفیگ دیگری نمی‌رود (مثل انتخاب کشور). «{PickAuto}» یا کانفیگ دیگری را انتخاب کنید.";

	/// <summary>0.12.2-pro-panels: tooltip of a «انتخاب کانفیگ» row: the name, then the whole link.</summary>
	internal static string RowTip(FreeConfig.Link l) => (string.IsNullOrWhiteSpace(l.Name) ? "بی‌نام" : l.Name.Trim()) + "\n" + l.Raw;

	internal static void SaveConfigs(string dir, IEnumerable<FreeConfig.Link> links)
	{
		Directory.CreateDirectory(dir);
		File.WriteAllLines(BpbPanel.ConfigsFile(dir), links.Select(l => l.Raw), new UTF8Encoding(false));
	}
	/// <summary>«تغییر نام»: the link's #name rewritten (escaped); false when the config is not in the list.</summary>
	internal static bool Rename(string dir, string key, string name)
	{
		var all = BpbPanel.LoadConfigs(dir);
		int i = all.FindIndex(l => BpbPanel.ServerKey(l) == key);
		if (i < 0) return false;
		var raw = all[i].Raw; int h = raw.IndexOf('#'); if (h >= 0) raw = raw.Substring(0, h);
		var n = FreeConfig.Parse(raw + "#" + Uri.EscapeDataString(Clean(name)), true);
		if (n == null) return false;
		all[i] = n; SaveConfigs(dir, all);
		return true;
	}
	/// <summary>«حذف»: removes the config, its last result and the choice when it was the chosen one.</summary>
	internal static bool Delete(string dir, string key)
	{
		var all = BpbPanel.LoadConfigs(dir);
		int n = all.RemoveAll(l => BpbPanel.ServerKey(l) == key);
		if (n == 0) return false;
		SaveConfigs(dir, all);
		if (LoadChosen(dir) == key) SaveChosen(dir, "");
		try
		{
			var d = LoadResults(dir);
			if (d.Remove(key))
				File.WriteAllLines(ResultsFile(dir), d.Values.Select(r => string.Join("\t", r.Key, r.Ok ? "ok" : "fail", r.Ms.ToString(CultureInfo.InvariantCulture), r.At.ToString(CultureInfo.InvariantCulture), Clean(r.Detail))), new UTF8Encoding(false));
		}
		catch { }
		return true;
	}

	// ── 2. config builder («ساخت کانفیگ») ──────────────────────────────────────────────────────────────────────────────────────────
	internal static readonly int[] TlsPorts = { 443, 8443, 2053, 2083, 2087, 2096 }, PlainPorts = { 80, 8080, 8880, 2052, 2082, 2086, 2095 };
	internal static readonly string[] Fingerprints = { "chrome", "firefox", "safari", "ios", "android", "edge", "360", "qq", "random", "randomized", "" };
	internal static readonly string[] Alpns = { "http/1.1", "h2,http/1.1", "" };
	internal static readonly string[] FragPackets = { "tlshello", "1-1", "1-2", "1-3", "1-5" };
	/// <summary>TLS for a port: on for Cloudflare's HTTPS ports, off for its HTTP ports, on for any other number (the user can switch it).</summary>
	internal static bool TlsFor(int port) => !PlainPorts.Contains(port);

	internal sealed class Spec
	{
		internal string Proto = "vless", Cred = "", Address = "", Sni = "", Host = "", Path = "", Fp = "chrome", Alpn = "http/1.1", Name = "RahVPN BPB";
		internal int Port = 443, Ed = 2560; internal bool Tls = true, Insecure;
		internal bool Fragment; internal string FragPackets = "tlshello", FragLength = "100-200", FragInterval = "1-1";
	}
	internal const string PathChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
	/// <summary>BPB routes on the first path segment only: /vl/… = VLESS, /tr/… = Trojan.</summary>
	internal static string RandomPath(BpbPanel.Io io, string proto) => (proto == "trojan" ? "/tr/" : "/vl/") + BpbPanel.Rnd(io, PathChars, 16, 16);

	/// <summary>VLESS UUID / Trojan password of the panel: the logged-in settings, then panel.txt (uuid / trpass), then a saved BPB link of that protocol.</summary>
	internal static string Credential(string proto, Dictionary<string, object> settings, BpbPanel.Panel p, IEnumerable<FreeConfig.Link> saved)
	{
		string key = proto == "trojan" ? "trPass" : "vlUUID";
		if (settings != null && settings.TryGetValue(key, out var v) && v is string s && s != "") return s;
		var fromPanel = proto == "trojan" ? p?.TrPass : p?.Uuid;
		if (!string.IsNullOrEmpty(fromPanel)) return fromPanel;
		foreach (var l in saved ?? Enumerable.Empty<FreeConfig.Link>())
		{
			if (l.Proto != proto || l.Raw == null) continue;
			var body = l.Raw.Substring(l.Raw.IndexOf("://", StringComparison.Ordinal) + 3);
			int q = body.IndexOfAny(new[] { '?', '#' }); if (q >= 0) body = body.Substring(0, q);
			int at = body.LastIndexOf('@'); if (at <= 0) continue;
			try { return Uri.UnescapeDataString(body.Substring(0, at)); } catch { }
		}
		return null;
	}

	/// <summary>Builder defaults: panel host as address / SNI / Host, port 443 with TLS, a fresh BPB-style path, early data 2560, chrome, http/1.1.</summary>
	internal static Spec Defaults(BpbPanel.Io io, string proto, BpbPanel.Panel p, Dictionary<string, object> settings, IEnumerable<FreeConfig.Link> saved)
	{
		string host = p?.Host ?? "";
		return new Spec
		{
			Proto = proto, Cred = Credential(proto, settings, p, saved) ?? "", Address = host, Sni = host, Host = host, Path = RandomPath(io, proto),
			Fp = settings != null && settings.TryGetValue("fingerprint", out var f) && f is string fs && Fingerprints.Contains(fs) ? fs : "chrome",
		};
	}

	static readonly Regex UuidRe = new("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$");
	static readonly Regex HostRe = new("^[A-Za-z0-9]([A-Za-z0-9.-]*[A-Za-z0-9])?$");
	static readonly Regex RangeRe = new("^([0-9]{1,5})(-([0-9]{1,5}))?$");
	static bool Range(string s, int min)
	{
		var m = RangeRe.Match(s ?? ""); if (!m.Success) return false;
		int a = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), b = m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : a;
		return a >= min && b >= a;
	}
	static bool IsIp(string s) => System.Net.IPAddress.TryParse(s, out _);

	/// <summary>«ساخت کانفیگ» → (link, null) or (null, «E148|detail»). The link is the BPB subscription format; fragment only as «fragment=packets,length,interval».</summary>
	internal static (string Link, string Why) Build(Spec s)
	{
		string Bad(string d) => BuildBad + "|" + d;
		var proto = (s.Proto ?? "").Trim().ToLowerInvariant();
		if (proto != "vless" && proto != "trojan") return (null, Bad("پروتکل باید vless یا trojan باشد"));
		var cred = (s.Cred ?? "").Trim();
		if (cred == "") return (null, Bad(proto == "vless" ? "UUID پنل پیدا نشد؛ اول «ورود به پنل» یا «دریافت از پنل»" : "رمز Trojan پنل پیدا نشد؛ اول «ورود به پنل» یا «دریافت از پنل»"));
		if (proto == "vless" && !UuidRe.IsMatch(cred)) return (null, Bad("UUID نادرست است"));
		var addr = (s.Address ?? "").Trim();
		if (addr == "" || !(HostRe.IsMatch(addr) || IsIp(addr.Trim('[', ']')))) return (null, Bad("نشانی (IP تمیز یا دامنه) نادرست است"));
		if (s.Port < 1 || s.Port > 65535) return (null, Bad("پورت باید بین 1 و 65535 باشد"));
		var host = (s.Host ?? "").Trim();
		if (host == "" || !HostRe.IsMatch(host)) return (null, Bad("Host نادرست است (نشانی پنل workers.dev)"));
		var sni = (s.Sni ?? "").Trim();
		if (sni != "" && !HostRe.IsMatch(sni)) return (null, Bad("SNI نادرست است"));
		var path = (s.Path ?? "").Trim();
		if (!path.StartsWith("/") || path.Any(char.IsWhiteSpace) || path.Contains('#')) return (null, Bad("مسیر ws باید با / شروع شود و فاصله نداشته باشد"));
		if (s.Ed < 0 || s.Ed > 10000) return (null, Bad("Early data باید بین 0 و 10000 باشد"));
		var fp = (s.Fp ?? "").Trim().ToLowerInvariant();
		if (!Fingerprints.Contains(fp)) return (null, Bad("اثر انگشت نادرست است"));
		var alpn = (s.Alpn ?? "").Replace(" ", "");
		if (!Alpns.Contains(alpn)) return (null, Bad("ALPN نادرست است"));
		if (s.Fragment && (!FragPackets.Contains(s.FragPackets) || !Range(s.FragLength, 1) || !Range(s.FragInterval, 0)))
			return (null, Bad("مقدار فرگمنت نادرست است (بسته‌ها tlshello یا 1-3، طول مثل 100-200، تأخیر مثل 1-1)"));
		string E(string x) => Uri.EscapeDataString(x);
		string fullPath = path + (s.Ed > 0 && !Regex.IsMatch(path, "[?&]ed=") ? (path.Contains('?') ? "&" : "?") + "ed=" + s.Ed.ToString(CultureInfo.InvariantCulture) : "");
		var q = new StringBuilder();
		if (proto == "vless") q.Append("encryption=none&");
		q.Append("type=ws&host=").Append(E(host)).Append("&path=").Append(E(fullPath)).Append("&security=").Append(s.Tls ? "tls" : "none");
		if (s.Tls)
		{
			q.Append("&sni=").Append(E(sni == "" ? host : sni));
			if (fp != "") q.Append("&fp=").Append(fp);
			if (alpn != "") q.Append("&alpn=").Append(E(alpn));
			if (s.Insecure) q.Append("&allowInsecure=1");
		}
		if (s.Fragment) q.Append("&fragment=").Append(E(s.FragPackets + "," + s.FragLength + "," + s.FragInterval));
		string a = addr.Contains(':') ? "[" + addr.Trim('[', ']') + "]" : addr;
		string name = Clean(s.Name); if (name == "") name = "RahVPN BPB";
		var link = proto + "://" + E(cred) + "@" + a + ":" + s.Port.ToString(CultureInfo.InvariantCulture) + "?" + q + "#" + E(name);
		return FreeConfig.Parse(link, true) == null ? (null, Bad("کانفیگ ساخته‌شده خوانده نشد")) : (link, null);
	}

	// ── 3. BPB panel settings (the panel's own HTTP API) ─────────────────────────────────────────────────────────────────────────────
	internal sealed class Session { internal string Cookie; }
	internal static string Base(BpbPanel.Panel p) => "https://" + p.Host + "/" + Uri.EscapeDataString(p.Path);
	/// <summary>Keys the panel derives itself; the web page never sends them back.</summary>
	internal static readonly string[] Derived = { "remoteDnsHost", "upstreamParams", "chainProxyParams", "panelVersion" };

	internal sealed class Answer { internal int Status; internal bool Ok; internal string Message; internal object Body; internal List<string> Cookies = new(); }
	static async Task<Answer> Send(BpbPanel.Io io, string method, string url, string json, string cookie, CancellationToken ct)
	{
		var r = await io.Send(new BpbPanel.Req { Method = method, Url = url, Body = json != null ? Encoding.UTF8.GetBytes(json) : null, ContentType = json != null ? "application/json" : null, Cookie = cookie }, ct).ConfigureAwait(false);
		var a = new Answer { Status = r?.Status ?? 0 };
		if (r == null || r.Status == 0) { a.Message = "پنل جواب نداد" + (r?.Body is string b && b != "" ? " (" + b + ")" : ""); return a; }
		if (r.SetCookie != null) a.Cookies.AddRange(r.SetCookie);
		var o = BpbPanel.Json(r.Body ?? "");
		a.Ok = BpbPanel.Get(o, "success") is bool s && s && r.Status >= 200 && r.Status < 300;
		a.Message = BpbPanel.Get(o, "message") as string ?? (o == null ? "HTTP " + r.Status : "");
		a.Body = BpbPanel.Get(o, "body");
		return a;
	}
	/// <summary>jwtToken from Set-Cookie (empty value = cleared).</summary>
	internal static string JwtOf(IEnumerable<string> cookies)
	{
		foreach (var c in cookies ?? Enumerable.Empty<string>())
		{
			var m = Regex.Match(c ?? "", @"(?:^|[;,]\s*)jwtToken=([^;,\s]*)");
			if (m.Success && m.Groups[1].Value != "") return m.Groups[1].Value;
		}
		return null;
	}

	/// <summary>«ورود به پنل»: POST login/authenticate {username = e-mail (lower-case), password} → jwtToken cookie; failure «E146|detail».</summary>
	internal static async Task<(Session S, string Why)> LoginAsync(BpbPanel.Io io, BpbPanel.Panel p, CancellationToken ct)
	{
		if (p == null) return (null, LoginFailed + "|پنلی ذخیره نشده؛ اول «ساخت پنل BPB»");
		var a = await Send(io, "POST", Base(p) + "/login/authenticate", "{\"username\":" + BpbPanel.J((p.Email ?? "").Trim().ToLowerInvariant()) + ",\"password\":" + BpbPanel.J(p.Password ?? "") + "}", null, ct).ConfigureAwait(false);
		if (a.Status == 0) return (null, LoginFailed + "|" + a.Message + " (پنل تازه ممکن است تا چند دقیقه در دسترس نباشد)");
		if (a.Status == 401) return (null, LoginFailed + "|نام کاربری یا رمز پنل پذیرفته نشد (" + (a.Message == "" ? "401" : a.Message) + ")");
		var jwt = JwtOf(a.Cookies);
		if (!a.Ok || jwt == null) return (null, LoginFailed + "|" + (a.Message != "" ? a.Message : "HTTP " + a.Status));
		return (new Session { Cookie = "jwtToken=" + jwt }, null);
	}

	/// <summary>One call with the session; 401 (expired) → logs in again once.</summary>
	static async Task<Answer> Call(BpbPanel.Io io, BpbPanel.Panel p, Session s, string method, string path, string json, CancellationToken ct)
	{
		var a = await Send(io, method, Base(p) + path, json, s.Cookie, ct).ConfigureAwait(false);
		if (a.Status != 401) return a;
		var (s2, _) = await LoginAsync(io, p, ct).ConfigureAwait(false);
		if (s2 == null) return a;
		s.Cookie = s2.Cookie;
		return await Send(io, method, Base(p) + path, json, s.Cookie, ct).ConfigureAwait(false);
	}

	/// <summary>«دریافت تنظیمات»: GET panel/settings → body.proxySettings (all keys, unknown ones kept).</summary>
	internal static async Task<(Dictionary<string, object> Settings, string Why)> GetSettingsAsync(BpbPanel.Io io, BpbPanel.Panel p, Session s, CancellationToken ct)
	{
		var a = await Call(io, p, s, "GET", "/panel/settings", null, ct).ConfigureAwait(false);
		if (!a.Ok || BpbPanel.Get(a.Body, "proxySettings") is not Dictionary<string, object> d)
			return (null, LoginFailed + "|تنظیمات پنل خوانده نشد: " + (a.Message != "" ? a.Message : "HTTP " + a.Status));
		return (d, null);
	}

	/// <summary>«ذخیرهٔ تنظیمات»: PUT panel/update-settings with the settings as read and edited, without the derived keys. 400 → «field: messages».</summary>
	internal static async Task<string> SaveSettingsAsync(BpbPanel.Io io, BpbPanel.Panel p, Session s, Dictionary<string, object> settings, CancellationToken ct)
	{
		var send = settings.Where(kv => !Derived.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
		var a = await Call(io, p, s, "PUT", "/panel/update-settings", ToJson(send), ct).ConfigureAwait(false);
		if (a.Ok) return null;
		if (a.Body is List<object> errs && errs.Count > 0)
			return SaveFailed + "|" + string.Join("؛ ", errs.Select(e => (BpbPanel.Get(e, "field") as string ?? "?") + ": "
				+ string.Join(" ", (BpbPanel.Get(e, "message") as List<object> ?? new List<object>()).OfType<string>().Select(x => x.Trim()).Where(x => x != ""))));
		return SaveFailed + "|" + (a.Message != "" ? a.Message : "HTTP " + a.Status);
	}
	internal static async Task<string> ResetSettingsAsync(BpbPanel.Io io, BpbPanel.Panel p, Session s, CancellationToken ct)
	{
		var a = await Call(io, p, s, "POST", "/panel/reset-settings", null, ct).ConfigureAwait(false);
		return a.Ok ? null : SaveFailed + "|" + (a.Message != "" ? a.Message : "HTTP " + a.Status);
	}
	internal static async Task<string> UpdateWarpAsync(BpbPanel.Io io, BpbPanel.Panel p, Session s, CancellationToken ct)
	{
		var a = await Call(io, p, s, "POST", "/panel/update-warp", null, ct).ConfigureAwait(false);
		return a.Ok ? null : SaveFailed + "|" + (a.Message != "" ? a.Message : "HTTP " + a.Status);
	}
	/// <summary>BPB page rule: at least 8 characters with an upper-case letter, a lower-case letter and a digit, not the current one.</summary>
	internal static string PasswordWhy(string pw, string old)
	{
		pw ??= "";
		if (pw.Length < 8) return "رمز دست‌کم ۸ نویسه";
		if (!pw.Any(char.IsUpper) || !pw.Any(char.IsLower) || !pw.Any(char.IsDigit)) return "رمز باید حرف بزرگ، حرف کوچک و رقم داشته باشد";
		if (pw.Any(char.IsWhiteSpace)) return "رمز نباید فاصله داشته باشد";
		if (pw == old) return "رمز تازه با رمز فعلی یکی است";
		return null;
	}
	/// <summary>«تغییر رمز پنل»: POST panel/reset-password {password}; the panel clears the cookie → the new password is saved by the caller.</summary>
	internal static async Task<string> ResetPasswordAsync(BpbPanel.Io io, BpbPanel.Panel p, Session s, string pw, CancellationToken ct)
	{
		if (PasswordWhy(pw, p.Password) is string w) return SaveFailed + "|" + w;
		var a = await Call(io, p, s, "POST", "/panel/reset-password", "{\"password\":" + BpbPanel.J(pw) + "}", ct).ConfigureAwait(false);
		return a.Ok ? null : SaveFailed + "|" + (a.Message != "" ? a.Message : "HTTP " + a.Status);
	}
	/// <summary>After a successful save: the panel's new secure path / UUID / Trojan password into the saved panel (new path = new panel and subscription URL).</summary>
	internal static BpbPanel.Panel Applied(BpbPanel.Panel p, Dictionary<string, object> saved)
	{
		string G(string k, string old) => saved != null && saved.TryGetValue(k, out var v) && v is string s && s.Trim() != "" ? s.Trim() : old;
		return new BpbPanel.Panel { Name = p.Name, Account = p.Account, Email = p.Email, Host = p.Host, Password = p.Password, Kv = p.Kv, Created = p.Created,
			Path = G("securePath", p.Path), Uuid = G("vlUUID", p.Uuid), TrPass = G("trPass", p.TrPass) };
	}

	// ── settings form schema ──────────────────────────────────────────────────────────────────────────────────────────────────────────
	internal enum Kind { Text, Lines, Bool, Int, Choice, IntList, Noises }
	internal sealed class Field { internal string Key, Label, Section; internal Kind Kind; internal string[] Options; }
	static Field F(string sec, string key, string label, Kind k, params string[] opts) => new Field { Section = sec, Key = key, Label = label, Kind = k, Options = opts };
	const string Gen = "عمومی", Pip = "Proxy IP", Ech = "ECH", Cdn = "CDN اختصاصی", Frag = "فرگمنت", Subs = "اشتراک‌ها", Warp = "WARP", Route = "مسیریابی";
	/// <summary>Every BPB v5.1.1 proxy setting the panel page shows (Telegram bot settings left out).</summary>
	internal static readonly Field[] Fields =
	{
		F(Gen, "remoteDNS", "DNS راه دور", Kind.Text), F(Gen, "localDNS", "DNS محلی", Kind.Text), F(Gen, "antiSanctionDNS", "DNS ضد تحریم", Kind.Text),
		F(Gen, "fakeDNS", "Fake DNS", Kind.Bool), F(Gen, "enableIPv6", "IPv6", Kind.Bool), F(Gen, "allowLANConnection", "اتصال از شبکهٔ محلی", Kind.Bool),
		F(Gen, "logLevel", "سطح لاگ", Kind.Choice, "none", "warning", "error", "info", "debug"), F(Gen, "customDomain", "دامنهٔ اختصاصی", Kind.Text),
		F(Gen, "dohUrl", "DoH زیرین", Kind.Text), F(Gen, "securePath", "مسیر پنل و اشتراک", Kind.Text), F(Gen, "fallback", "دامنهٔ جایگزین (fallback)", Kind.Text),
		F(Gen, "protocols", "پروتکل‌ها", Kind.Choice, "vless,trojan", "vless", "trojan"), F(Gen, "vlUUID", "UUID پروتکل VLESS", Kind.Text), F(Gen, "trPass", "رمز Trojan", Kind.Text),
		F(Gen, "upstreamProxy", "پراکسی TCP بالادستی", Kind.Text), F(Gen, "chainProxy", "پراکسی زنجیره‌ای", Kind.Text), F(Gen, "cleanIPs", "IP / دامنهٔ تمیز", Kind.Lines),
		F(Gen, "fingerprint", "اثر انگشت TLS", Kind.Choice, "chrome", "firefox", "safari", "ios", "android", "edge", "360", "qq", "random", "randomized"),
		F(Gen, "bestPingInterval", "فاصلهٔ Best Ping (ثانیه)", Kind.Int), F(Gen, "enableTFO", "TCP Fast Open", Kind.Bool), F(Gen, "ports", "پورت‌ها", Kind.IntList),
		F(Pip, "proxyIpMode", "روش", Kind.Choice, "proxyip", "prefix"), F(Pip, "proxyIPs", "Proxy IP / دامنه", Kind.Lines), F(Pip, "prefixes", "پیشوندهای NAT64", Kind.Lines),
		F(Ech, "enableECH", "ECH", Kind.Bool), F(Ech, "echServerName", "نام سرور ECH", Kind.Text),
		F(Cdn, "customCdnAddrs", "نشانی‌ها", Kind.Lines), F(Cdn, "customCdnHost", "Host", Kind.Text), F(Cdn, "customCdnSni", "SNI", Kind.Text),
		F(Frag, "fragmentMode", "حالت", Kind.Choice, "custom", "low", "medium", "high", "severe"), F(Frag, "fragmentPackets", "بسته‌ها", Kind.Choice, "tlshello", "1-1", "1-2", "1-3", "1-5"),
		F(Frag, "fragmentLengthMin", "طول (کمینه)", Kind.Int), F(Frag, "fragmentLengthMax", "طول (بیشینه)", Kind.Int),
		F(Frag, "fragmentDelayMin", "تأخیر (کمینه)", Kind.Int), F(Frag, "fragmentDelayMax", "تأخیر (بیشینه)", Kind.Int),
		F(Frag, "fragmentMaxSplitMin", "بیشینهٔ تکه (کمینه)", Kind.Int), F(Frag, "fragmentMaxSplitMax", "بیشینهٔ تکه (بیشینه)", Kind.Int),
		F(Subs, "customSubs", "اشتراک‌های خام بیرونی", Kind.Lines), F(Subs, "customConfigs", "کانفیگ‌های تکی", Kind.Lines), F(Subs, "remoteSettings", "نشانی تنظیمات راه دور", Kind.Text),
		F(Warp, "warpRemoteDNS", "DNS راه دور WARP", Kind.Text), F(Warp, "warpEndpoints", "Endpointها", Kind.Lines), F(Warp, "warpBestPingInterval", "فاصلهٔ Best Ping WARP", Kind.Int),
		F(Warp, "warpReservedBytes", "Reserved Bytes", Kind.Bool), F(Warp, "xrayUdpNoises", "نویزهای UDP در Xray (هر خط: type packet delay count)", Kind.Noises),
		F(Warp, "knockerNoiseMode", "نویز MahsaNG — حالت", Kind.Choice, "none", "quic", "random", "hex"),
		F(Warp, "knockerNoiseCountMin", "نویز MahsaNG — تعداد (کمینه)", Kind.Int), F(Warp, "knockerNoiseCountMax", "نویز MahsaNG — تعداد (بیشینه)", Kind.Int),
		F(Warp, "knockerNoiseSizeMin", "نویز MahsaNG — اندازه (کمینه)", Kind.Int), F(Warp, "knockerNoiseSizeMax", "نویز MahsaNG — اندازه (بیشینه)", Kind.Int),
		F(Warp, "knockerNoiseDelayMin", "نویز MahsaNG — تأخیر (کمینه)", Kind.Int), F(Warp, "knockerNoiseDelayMax", "نویز MahsaNG — تأخیر (بیشینه)", Kind.Int),
		F(Warp, "amneziaNoiseCount", "نویز Amnezia — تعداد", Kind.Int), F(Warp, "amneziaNoiseSizeMin", "نویز Amnezia — اندازه (کمینه)", Kind.Int), F(Warp, "amneziaNoiseSizeMax", "نویز Amnezia — اندازه (بیشینه)", Kind.Int),
		F(Route, "bypassIran", "دور زدن ایران", Kind.Bool), F(Route, "bypassChina", "دور زدن چین", Kind.Bool), F(Route, "bypassRussia", "دور زدن روسیه", Kind.Bool),
		F(Route, "bypassOpenAi", "دور زدن ChatGPT", Kind.Bool), F(Route, "bypassGoogleAi", "دور زدن Google AI", Kind.Bool), F(Route, "bypassMicrosoft", "دور زدن Microsoft", Kind.Bool),
		F(Route, "bypassOracle", "دور زدن Oracle", Kind.Bool), F(Route, "bypassDocker", "دور زدن Docker", Kind.Bool), F(Route, "bypassAdobe", "دور زدن Adobe", Kind.Bool),
		F(Route, "bypassEpicGames", "دور زدن Epic Games", Kind.Bool), F(Route, "bypassIntel", "دور زدن Intel", Kind.Bool), F(Route, "bypassAmd", "دور زدن AMD", Kind.Bool),
		F(Route, "bypassNvidia", "دور زدن Nvidia", Kind.Bool), F(Route, "bypassAsus", "دور زدن Asus", Kind.Bool), F(Route, "bypassHp", "دور زدن HP", Kind.Bool),
		F(Route, "bypassLenovo", "دور زدن Lenovo", Kind.Bool), F(Route, "blockAds", "مسدود: تبلیغات", Kind.Bool), F(Route, "blockPorn", "مسدود: محتوای بزرگسال", Kind.Bool),
		F(Route, "blockUDP443", "مسدود: QUIC", Kind.Bool), F(Route, "blockMalware", "مسدود: بدافزار", Kind.Bool), F(Route, "blockPhishing", "مسدود: فیشینگ", Kind.Bool),
		F(Route, "blockCryptominers", "مسدود: استخراج رمزارز", Kind.Bool),
		F(Route, "customBypassRules", "IP / دامنهٔ مستقیم", Kind.Lines), F(Route, "customBlockRules", "IP / دامنهٔ مسدود", Kind.Lines), F(Route, "customBypassSanctionRules", "دامنه‌های ضد تحریم", Kind.Lines),
	};

	/// <summary>Value as the form shows it (lists one per line; noises «type packet delay count»).</summary>
	internal static string ToText(object v, Kind k)
	{
		switch (k)
		{
			case Kind.Bool: return v is bool b && b ? "1" : "0";
			case Kind.Int: return v is double d ? ((long)d).ToString(CultureInfo.InvariantCulture) : v?.ToString() ?? "";
			case Kind.Lines: return v is List<object> l ? string.Join("\n", l.Select(x => x?.ToString() ?? "")) : v as string ?? "";
			case Kind.IntList: return v is List<object> il ? string.Join(", ", il.Select(x => x is double dd ? ((long)dd).ToString(CultureInfo.InvariantCulture) : x?.ToString())) : "";
			case Kind.Noises:
				return v is List<object> nl ? string.Join("\n", nl.Select(n => string.Join(" ", new[] { "type", "packet", "delay", "count" }.Select(f => BpbPanel.Get(n, f) is double nd ? ((long)nd).ToString(CultureInfo.InvariantCulture) : BpbPanel.Get(n, f)?.ToString() ?? "")))) : "";
			default: return v as string ?? (v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture));
		}
	}
	/// <summary>Form text → JSON value of the field (null + why on a bad number / noise line / choice).</summary>
	internal static (object Value, string Why) FromText(Field f, string text)
	{
		text = (text ?? "").Replace("\r", "");
		IEnumerable<string> lines() => text.Split('\n').Select(x => x.Trim()).Where(x => x != "");
		switch (f.Kind)
		{
			case Kind.Bool: return (text.Trim() == "1" || text.Trim().Equals("true", StringComparison.OrdinalIgnoreCase), null);
			case Kind.Int:
				return long.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) && n >= 0 ? ((object)(double)n, null) : (null, f.Label + ": عدد نادرست");
			case Kind.Choice: return f.Options.Contains(text.Trim()) ? (text.Trim(), null) : (null, f.Label + ": گزینهٔ نادرست");
			case Kind.Lines: return (lines().Cast<object>().ToList(), null);
			case Kind.IntList:
				{
					var r = new List<object>();
					foreach (var p in text.Split(new[] { ',', '\n', ' ', '،' }, StringSplitOptions.RemoveEmptyEntries))
					{
						if (!int.TryParse(p.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) || port < 1 || port > 65535) return (null, f.Label + ": پورت نادرست «" + p.Trim() + "»");
						if (!r.Contains((double)port)) r.Add((double)port);
					}
					return (r, null);
				}
			case Kind.Noises:
				{
					var r = new List<object>();
					foreach (var line in lines())
					{
						var p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
						if (p.Length != 4 || !new[] { "rand", "base64", "hex", "array", "str" }.Contains(p[0]) || !int.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int c) || c < 1)
							return (null, f.Label + ": خط نادرست «" + line + "»");
						r.Add(new Dictionary<string, object> { ["type"] = p[0], ["packet"] = p[1], ["delay"] = p[2], ["count"] = (double)c });
					}
					return (r, null);
				}
			default: return (text.Trim(), null);
		}
	}

	/// <summary>JSON writer for the values BpbPanel.Json reads (objects keep their key order; whole numbers without a decimal point).</summary>
	internal static string ToJson(object v)
	{
		switch (v)
		{
			case null: return "null";
			case string s: return BpbPanel.J(s);
			case bool b: return b ? "true" : "false";
			case double d: return d.ToString("R", CultureInfo.InvariantCulture); // whole numbers without «.0» (30 → "30")
			case int i: return i.ToString(CultureInfo.InvariantCulture);
			case long l: return l.ToString(CultureInfo.InvariantCulture);
			case Dictionary<string, object> o: return "{" + string.Join(",", o.Select(kv => BpbPanel.J(kv.Key) + ":" + ToJson(kv.Value))) + "}";
			case System.Collections.IEnumerable e: return "[" + string.Join(",", e.Cast<object>().Select(ToJson)) + "]";
			default: return BpbPanel.J(Convert.ToString(v, CultureInfo.InvariantCulture));
		}
	}
}
