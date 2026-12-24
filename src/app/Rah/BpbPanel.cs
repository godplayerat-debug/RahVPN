using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.12.2-pro-panels: «گزینه‌های حرفه‌ای» → «پنل‌ها». Cloudflare API token (verify, accounts, email), deploy of the bundled BPB-Worker-Panel
/// v5.1.1 worker (GPL-3.0) to the user's own account (workers.dev subdomain, KV namespace «kv», script with the BPB-Wizard v3 settings block,
/// subdomain on, panel password in KV), and the saved «کانفیگ‌های BPB» list used by Mode.Bpb. Every outside effect goes through <see cref="Io"/>
/// (real one in <see cref="RealIo"/>, fakes in tools/protest). Shared decisions: docs/HANDOFF-pro-panels-0.12.2.md.
/// </summary>
internal static class BpbPanel
{
	// ── pins / constants ────────────────────────────────────────────────────────────────────────────────────────────────────────────
	internal const string Repo = "bia-pain-bache/BPB-Worker-Panel", Release = "v5.1.1";
	internal const string ScriptSha256 = "5f411c31573542a609d5172a3d2230cd8c84e709166e68dfe7211504d7634598";
	internal const int ScriptBytes = 404293;
	internal const string ResourceName = "Rah.bpb.worker.js";
	internal const string Api = "https://api.cloudflare.com/client/v4";
	/// <summary>Error codes (Windows E134–E139; Android uses E140–E145).</summary>
	internal const string TokenBad = "E134", AccountBad = "E135", DeployFailed = "E136", SubFailed = "E137", NoConfigs = "E138", NoneWorked = "E139";
	/// <summary>Own xray port of Mode.Bpb (FreeConfig.EnginePort 10890, free-route 10892/10894 are taken).</summary>
	internal const int EnginePort = 10898;
	/// <summary>0.12.2-pro-panels: first SOCKS port of the BPB stage-2 scan (FreeConfigScan.Io.ScanBase) — apart from the free-config scan
	/// (FreeConfig.ScanBasePort 46100 + its moved ranges up to 46100 + 5 × 64 + 48), so the two never answer each other's probes.</summary>
	internal const int ScanBasePort = 46600;
	internal const string ModeTitle = "کانفیگ‌های BPB";
	/// <summary>0.12.2-pro-panels: least «زمان اسکن» / «مهلت اتصال» (seconds) of the BPB pick; 0 (= no limit) stays 0.</summary>
	internal const int MinScanSec = 15;
	internal static int ScanFloor(int sec) => sec > 0 ? Math.Max(sec, MinScanSec) : sec;
	/// <summary>0.12.2-pro-panels: stage-2 tries per BPB config (a quick refusal = the worker's proxy-IP retry failed; the next try may get another proxy IP).</summary>
	internal const int ProbeTries = 6;
	/// <summary>0.12.2-pro-panels: exit shown when only the non-Cloudflare check answered through a BPB config (the worker's own Cloudflare egress, never Iran).</summary>
	internal const string WorkerLoc = "CF";
	/// <summary>0.12.2-pro-panels: a config chosen by hand fails (E139, no fallback) after this many engine checks without an answer and at least ChosenWaitSec.</summary>
	internal const int ChosenMisses = 3, ChosenWaitSec = 25;
	/// <summary>0.12.2-pro-panels: logged when the engine answered only the non-Cloudflare check (sites behind Cloudflare go through the panel's proxy IP).</summary>
	internal const string ProxyIpSlow = "⚠ کانفیگ BPB وصل است ولی سایت‌های پشت کلادفلر از راه Proxy IP پنل جواب ندادند؛ در «پنل‌ها» → «تنظیمات پنل BPB» → Proxy IP دیگری بگذارید";
	internal const string ChosenFailed = "کانفیگ انتخاب‌شده جواب نداد (در ردیف «کانفیگ BPB» صفحهٔ اتصال کانفیگ دیگری یا «خودکار (بهترین)» را انتخاب کنید)";
	/// <summary>0.12.2-pro-panels: detail of E139 from FreeConfigScan's «code|detail», in BPB words (never «کانفیگ رایگان»).</summary>
	internal static string ScanWhy(string why)
	{
		var code = (why ?? "").Split('|')[0];
		return code == FreeConfig.FreeNoneReached ? "هیچ نشانی کانفیگ‌های BPB از اینترنت شما جواب نداد (دست‌دهی TLS)"
			: code == FreeConfig.FreeNoList ? "کانفیگ BPB معتبری ذخیره نشده"
			: code == FreeConfig.FreeWrongExit ? "خروجی کانفیگ‌های BPB ایران بود"
			: "هیچ کانفیگ BPB از داخل Xray درخواست واقعی را در مهلت جواب نداد";
	}
	internal const string ModeName = "کانفیگ‌های BPB (پنل خودتان روی کلادفلر)";
	internal const string ModeNote = "کانفیگ‌های پنل BPB خودتان (روی حساب کلادفلر شما)؛ مستقیم نیست.";
	internal const string ProTitle = "گزینه‌های حرفه‌ای";
	internal const string ProHint = "بخش «پنل‌ها» و حالت «کانفیگ‌های BPB» (پیش‌فرض: خاموش)";
	internal const string PanelsTitle = "پنل‌ها", MainTitle = "اتصال";
	internal const string TokenNote = "توکن کلادفلر داخل اسکریپت پنل ذخیره می‌شود (روش خود BPB)";
	/// <summary>Token permissions (BPB-Wizard keys) for the «ساخت توکن در کلادفلر» link.</summary>
	internal static readonly string[] Permissions = { "workers_scripts:edit", "workers_kv_storage:edit" };
	/// <summary>E135 text when the e-mail typed next to the token is missing / not an e-mail (account-owned cfut_ tokens cannot read /user → 9109).</summary>
	internal const string EmailMissing = "ایمیل حساب Cloudflare را وارد کنید (کنار توکن؛ همان نام کاربری پنل BPB)";

	internal static string TokenUrl()
	{
		var js = "[" + string.Join(",", Permissions.Select(p => { var kv = p.Split(':'); return "{\"key\":\"" + kv[0] + "\",\"type\":\"" + kv[1] + "\"}"; })) + "]";
		return "https://dash.cloudflare.com/profile/api-tokens?permissionGroupKeys=" + Uri.EscapeDataString(js) + "&accountId=*&zoneId=all&name=RahVPN-BPB";
	}

	// ── «گزینه‌های حرفه‌ای» switch (pro.txt: pro.enabled=1; default off) ─────────────────────────────────────────────────────────────
	internal static string ProFile(string root) => Path.Combine(root, "pro.txt");
	internal static bool LoadPro(string root)
	{
		try { return File.Exists(ProFile(root)) && File.ReadAllLines(ProFile(root)).Any(l => l.Trim() == "pro.enabled=1"); } catch { return false; }
	}
	internal static void SavePro(string root, bool on)
	{
		try { Directory.CreateDirectory(root); File.WriteAllText(ProFile(root), "pro.enabled=" + (on ? "1" : "0") + "\n"); } catch { }
	}
	/// <summary>Mode shown for a saved index: BPB only with the switch on (else «خودکار»); anything unknown → «خودکار».</summary>
	internal static Mode Effective(int saved, bool pro, int modeCount)
	{
		if (saved == (int)Mode.Bpb) return pro ? Mode.Bpb : Mode.Auto;
		return saved >= 0 && saved < modeCount ? (Mode)saved : Mode.Auto;
	}

	// ── IO ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
	internal sealed class Req { internal string Method, Url, ContentType, Token, Cookie; internal byte[] Body; }
	/// <summary>SetCookie: the Set-Cookie headers (BPB panel login).</summary>
	internal sealed class Resp { internal int Status; internal string Body; internal List<string> SetCookie; }
	internal sealed class Io
	{
		/// <summary>One HTTP request → response (Status 0 = network failure).</summary>
		internal Func<Req, CancellationToken, Task<Resp>> Send;
		/// <summary>Random int in [0, n).</summary>
		internal Func<int, int> Rand = RandomInt;
		internal Func<DateTime> UtcNow = () => DateTime.UtcNow;
	}
	internal static int RandomInt(int n)
	{
		if (n <= 1) return 0;
		var b = new byte[4];
		using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
		return (int)(BitConverter.ToUInt32(b, 0) % (uint)n);
	}

	internal static Io RealIo() => new Io
	{
		Send = async (q, ct) =>
		{
			try
			{
				using var h = new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { UseProxy = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(60) };
				h.DefaultRequestHeaders.UserAgent.ParseAdd("RahVPN/" + MainForm.Version);
				using var m = new System.Net.Http.HttpRequestMessage(new System.Net.Http.HttpMethod(q.Method), q.Url);
				if (q.Token != null) m.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", q.Token);
				if (q.Cookie != null) m.Headers.TryAddWithoutValidation("Cookie", q.Cookie); // 0.12.2-pro-panels: BPB panel session (jwtToken)
				if (q.Body != null)
				{
					var c = new System.Net.Http.ByteArrayContent(q.Body);
					c.Headers.TryAddWithoutValidation("Content-Type", q.ContentType ?? "application/json");
					m.Content = c;
				}
				using var r = await h.SendAsync(m, ct).ConfigureAwait(false);
				return new Resp { Status = (int)r.StatusCode, Body = await r.Content.ReadAsStringAsync().ConfigureAwait(false), SetCookie = r.Headers.TryGetValues("Set-Cookie", out var sc) ? sc.ToList() : null };
			}
			catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
			catch (Exception e) { return new Resp { Status = 0, Body = e.Message }; }
		},
	};

	// ── tiny JSON reader (Dictionary / List / string / double / bool / null) ─────────────────────────────────────────────────────────
	internal static object Json(string s)
	{
		int i = 0;
		try { var v = Val(s, ref i); return v; } catch { return null; }
	}
	static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
	static object Val(string s, ref int i)
	{
		Ws(s, ref i);
		char c = s[i];
		if (c == '{')
		{
			var d = new Dictionary<string, object>(); i++; Ws(s, ref i);
			if (s[i] == '}') { i++; return d; }
			while (true)
			{
				Ws(s, ref i); var k = Str(s, ref i); Ws(s, ref i);
				if (s[i] != ':') throw new FormatException(); i++;
				d[k] = Val(s, ref i); Ws(s, ref i);
				if (s[i] == ',') { i++; continue; }
				if (s[i] == '}') { i++; return d; }
				throw new FormatException();
			}
		}
		if (c == '[')
		{
			var l = new List<object>(); i++; Ws(s, ref i);
			if (s[i] == ']') { i++; return l; }
			while (true)
			{
				l.Add(Val(s, ref i)); Ws(s, ref i);
				if (s[i] == ',') { i++; continue; }
				if (s[i] == ']') { i++; return l; }
				throw new FormatException();
			}
		}
		if (c == '"') return Str(s, ref i);
		if (s.Substring(i).StartsWith("true")) { i += 4; return true; }
		if (s.Substring(i).StartsWith("false")) { i += 5; return false; }
		if (s.Substring(i).StartsWith("null")) { i += 4; return null; }
		int st = i;
		while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
		if (i == st) throw new FormatException();
		return double.Parse(s.Substring(st, i - st), CultureInfo.InvariantCulture);
	}
	static string Str(string s, ref int i)
	{
		if (s[i] != '"') throw new FormatException();
		i++; var sb = new StringBuilder();
		while (s[i] != '"')
		{
			char c = s[i++];
			if (c != '\\') { sb.Append(c); continue; }
			char e = s[i++];
			switch (e)
			{
				case 'n': sb.Append('\n'); break;
				case 't': sb.Append('\t'); break;
				case 'r': sb.Append('\r'); break;
				case 'b': sb.Append('\b'); break;
				case 'f': sb.Append('\f'); break;
				case 'u': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber)); i += 4; break;
				default: sb.Append(e); break;
			}
		}
		i++;
		return sb.ToString();
	}
	internal static object Get(object o, params string[] path)
	{
		foreach (var k in path) { if (o is Dictionary<string, object> d && d.TryGetValue(k, out var v)) o = v; else return null; }
		return o;
	}
	/// <summary>JSON string literal.</summary>
	internal static string J(string s)
	{
		var sb = new StringBuilder("\"");
		foreach (var ch in s ?? "")
		{
			if (ch == '"') sb.Append("\\\"");
			else if (ch == '\\') sb.Append("\\\\");
			else if (ch < 0x20) sb.Append("\\u" + ((int)ch).ToString("x4"));
			else sb.Append(ch);
		}
		return sb.Append('"').ToString();
	}

	// ── Cloudflare API ──────────────────────────────────────────────────────────────────────────────────────────────────────────────
	internal sealed class Reply { internal bool Ok; internal object Result; internal string Error; internal int Status; }
	/// <summary>One API call: {success, errors[], result} → Reply (Error = «code: message» of Cloudflare, or the HTTP failure).</summary>
	internal static async Task<Reply> Call(Io io, string token, string method, string path, string json, CancellationToken ct, byte[] raw = null, string ctype = null)
	{
		var r = await io.Send(new Req { Method = method, Url = Api + path, Token = token, Body = raw ?? (json != null ? Encoding.UTF8.GetBytes(json) : null), ContentType = ctype ?? (json != null ? "application/json" : null) }, ct).ConfigureAwait(false);
		if (r == null || r.Status == 0) return new Reply { Error = "اتصال به api.cloudflare.com ممکن نشد" + (r?.Body is string b && b != "" ? " (" + b + ")" : "") };
		var o = Json(r.Body ?? "");
		bool ok = Get(o, "success") is bool s && s && r.Status >= 200 && r.Status < 300;
		string err = null;
		if (!ok)
		{
			if (Get(o, "errors") is List<object> es && es.Count > 0)
				err = string.Join("؛ ", es.Select(e => (Get(e, "code") is double c ? ((int)c).ToString(CultureInfo.InvariantCulture) + ": " : "") + (Get(e, "message") as string ?? "")));
			else err = "HTTP " + r.Status;
		}
		return new Reply { Ok = ok, Result = Get(o, "result"), Error = err, Status = r.Status };
	}

	internal sealed class Account { internal string Id, Name; public override string ToString() => Name + " (" + Id + ")"; }
	internal sealed class Verified { internal List<Account> Accounts = new(); internal string Email; internal bool Prefilled; internal string Why; internal bool Ok => Why == null; }

	/// <summary>«بررسی توکن»: /user/tokens/verify (active) → /accounts (≥ 1); email (= BPB panel username) is the one the user typed next to the
	/// token. GET /user is called ONLY to prefill an empty email field and its failure never blocks (account-owned cfut_ tokens get 9109 there).
	/// Why = «code|detail».</summary>
	internal static async Task<Verified> VerifyAsync(Io io, string token, string email, CancellationToken ct)
	{
		var v = new Verified();
		token = (token ?? "").Trim();
		if (token.Length < 20) { v.Why = TokenBad + "|توکن کوتاه یا خالی است"; return v; }
		var t = await Call(io, token, "GET", "/user/tokens/verify", null, ct).ConfigureAwait(false);
		if (!t.Ok || Get(t.Result, "status") as string != "active") { v.Why = TokenBad + "|" + (t.Error ?? "توکن فعال نیست (" + (Get(t.Result, "status") as string ?? "?") + ")"); return v; }
		var a = await Call(io, token, "GET", "/accounts", null, ct).ConfigureAwait(false);
		if (a.Ok && a.Result is List<object> l)
			foreach (var x in l) if (Get(x, "id") is string id && id != "") v.Accounts.Add(new Account { Id = id, Name = Get(x, "name") as string ?? id });
		if (v.Accounts.Count == 0) { v.Why = AccountBad + "|" + (a.Error ?? "این توکن به هیچ حساب کلادفلری دسترسی ندارد"); return v; }
		v.Email = (email ?? "").Trim().ToLowerInvariant();
		if (v.Email == "")
		{
			var u = await Call(io, token, "GET", "/user", null, ct).ConfigureAwait(false);   // optional prefill only
			if (u.Ok) { v.Email = (Get(u.Result, "email") as string ?? "").Trim().ToLowerInvariant(); v.Prefilled = v.Email != ""; }
		}
		if (!IsEmail(v.Email)) { v.Why = AccountBad + "|" + EmailMissing; v.Prefilled = false; return v; }
		return v;
	}

	/// <summary>Looks like an e-mail: one «@» with text before it, a dot after it (not right after «@», not last), no spaces.</summary>
	internal static bool IsEmail(string s)
	{
		s ??= "";
		int at = s.IndexOf('@'), dot = s.LastIndexOf('.');
		return at > 0 && at == s.LastIndexOf('@') && dot > at + 1 && dot < s.Length - 1 && !s.Any(char.IsWhiteSpace);
	}

	// ── generators ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────
	internal const string PassChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789!@$&*_-+;:,.";
	internal const string PathChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
	internal const string NameChars = "abcdefghijklmnopqrstuvwxyz0123456789";
	internal const string PanelPassChars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";
	internal static string Rnd(Io io, string chars, int min, int max)
	{
		int n = min + io.Rand(max - min + 1);
		var sb = new StringBuilder(n);
		for (int i = 0; i < n; i++) sb.Append(chars[io.Rand(chars.Length)]);
		return sb.ToString();
	}
	/// <summary>Random UUID v4 (BPB checks the version nibble 4 and variant 8–b).</summary>
	internal static string Uuid4(Io io)
	{
		const string hx = "0123456789abcdef";
		var c = new char[32];
		for (int i = 0; i < 32; i++) c[i] = hx[io.Rand(16)];
		c[12] = '4'; c[16] = hx[8 + io.Rand(4)];
		var s = new string(c);
		return s.Substring(0, 8) + "-" + s.Substring(8, 4) + "-" + s.Substring(12, 4) + "-" + s.Substring(16, 4) + "-" + s.Substring(20);
	}
	internal static string WorkerName(Io io) => "rah-bpb-" + Rnd(io, NameChars, 8, 8);
	internal static string NewSubdomain(Io io) => "rah" + Rnd(io, NameChars, 12, 12);
	/// <summary>Panel login password: 14 chars with at least one upper, one lower, one digit.</summary>
	internal static string PanelPassword(Io io)
	{
		while (true)
		{
			var p = Rnd(io, PanelPassChars, 14, 14);
			if (p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit)) return p;
		}
	}

	// ── script ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
	internal sealed class Settings { internal string AccId, Email, Token, Uuid, TrPass, Path, Domain; }
	internal static string SettingsJson(Settings s) =>
		"{\"accID\":" + J(s.AccId) + ",\"accEmail\":" + J(s.Email) + ",\"apiToken\":" + J(s.Token) + ",\"vlUUID\":" + J(s.Uuid) + ",\"trPass\":" + J(s.TrPass)
		+ ",\"securePath\":" + J(s.Path) + ",\"proxyIpMode\":\"proxyip\",\"proxyIPs\":[],\"prefixes\":[],\"fallback\":\"\",\"dohUrl\":\"\",\"mainDomain\":" + J(s.Domain) + "}";
	/// <summary>BPB-Wizard v3 format: comment lines, junk vars (vary the script hash), the settings block, then worker.js unchanged.</summary>
	internal static string BuildScript(Io io, string worker, Settings s)
	{
		var sb = new StringBuilder();
		sb.Append("// ").Append(s.Email).Append('\n');
		sb.Append("// ").Append(io.UtcNow().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append(" UTC\n");
		sb.Append("// @ts-nocheck\n");
		int n = 50 + io.Rand(101);
		for (int i = 0; i < n; i++) sb.Append("let __v_").Append(Rnd(io, NameChars, 8, 12)).Append('_').Append(i).Append(" = ").Append(io.Rand(100000)).Append(";\n");
		sb.Append("const EMBEDED_SETTINGS = ").Append(SettingsJson(s)).Append(';');
		sb.Append(worker);
		return sb.ToString();
	}
	internal static string Metadata(string kvId, DateTime utc) =>
		"{\"main_module\":\"worker.js\",\"compatibility_date\":" + J(utc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
		+ ",\"compatibility_flags\":[\"nodejs_compat\"],\"bindings\":[{\"type\":\"kv_namespace\",\"name\":\"kv\",\"namespace_id\":" + J(kvId) + "}]}";
	internal static byte[] Multipart(string boundary, string metadata, string script)
	{
		var sb = new StringBuilder();
		sb.Append("--").Append(boundary).Append("\r\nContent-Disposition: form-data; name=\"metadata\"; filename=\"metadata.json\"\r\nContent-Type: application/json\r\n\r\n").Append(metadata).Append("\r\n");
		sb.Append("--").Append(boundary).Append("\r\nContent-Disposition: form-data; name=\"worker.js\"; filename=\"worker.js\"\r\nContent-Type: application/javascript+module\r\n\r\n").Append(script).Append("\r\n");
		sb.Append("--").Append(boundary).Append("--\r\n");
		return Encoding.UTF8.GetBytes(sb.ToString());
	}
	/// <summary>The bundled worker.js (EmbeddedResource), null when missing or its sha256 is not the pin.</summary>
	internal static string BundledWorker()
	{
		try
		{
			using var st = typeof(BpbPanel).Assembly.GetManifestResourceStream(ResourceName);
			if (st == null) return null;
			using var ms = new MemoryStream(); st.CopyTo(ms);
			return Checked(ms.ToArray());
		}
		catch { return null; }
	}
	/// <summary>The script text only when its bytes are the pinned release.</summary>
	internal static string Checked(byte[] b) => PinOk(b) ? Encoding.UTF8.GetString(b) : null;
	internal static bool PinOk(byte[] b)
	{
		using var sha = SHA256.Create();
		return b != null && b.Length == ScriptBytes && string.Concat(sha.ComputeHash(b).Select(x => x.ToString("x2"))) == ScriptSha256;
	}

	// ── panel ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
	internal sealed class Panel
	{
		internal string Name, Account, Email, Host, Path, Password, Kv, Created;
		/// <summary>0.12.2-pro-panels: VLESS UUID / Trojan password of the deployed panel (config builder); empty for panels saved before.</summary>
		internal string Uuid = "", TrPass = "";
		internal string Url => "https://" + Host + "/" + Uri.EscapeDataString(Path) + "/panel";
		internal string SubUrl => "https://" + Host + "/" + Uri.EscapeDataString(Path) + "/sub/raw?app=xray";
		internal string[] Lines() => new[] { "name=" + Name, "account=" + Account, "email=" + Email, "host=" + Host, "path=" + Path, "password=" + Password, "kv=" + Kv, "created=" + Created, "uuid=" + Uuid, "trpass=" + TrPass };
		internal static Panel From(IEnumerable<string> lines)
		{
			var d = KeyValues(lines);
			string G(string k) => d.TryGetValue(k, out var v) ? v : "";
			var p = new Panel { Name = G("name"), Account = G("account"), Email = G("email"), Host = G("host"), Path = G("path"), Password = G("password"), Kv = G("kv"), Created = G("created"), Uuid = G("uuid"), TrPass = G("trpass") };
			return p.Host == "" || p.Path == "" ? null : p;
		}
	}
	internal static Dictionary<string, string> KeyValues(IEnumerable<string> lines)
	{
		var d = new Dictionary<string, string>();
		foreach (var l in lines ?? new string[0]) { int e = l.IndexOf('='); if (e > 0) d[l.Substring(0, e).Trim()] = l.Substring(e + 1).Trim(); }
		return d;
	}

	internal sealed class Deployed { internal Panel Panel; internal string Why; internal List<string> Steps = new(); }
	/// <summary>«ساخت پنل BPB»: subdomain (existing or new) → KV namespace → script upload with the KV binding → workers.dev on → panel password in KV.</summary>
	internal static async Task<Deployed> DeployAsync(Io io, string token, Account acc, string email, string worker, Action<string> step, CancellationToken ct)
	{
		var d = new Deployed();
		void S(string s) { d.Steps.Add(s); step?.Invoke(s); }
		string Fail(string what, string err) => d.Why = DeployFailed + "|" + what + ": " + (err ?? "?");
		if (string.IsNullOrEmpty(worker)) { Fail("اسکریپت", "worker.js همراه برنامه پیدا نشد یا sha256 آن درست نیست"); return d; }
		string a = "/accounts/" + acc.Id;
		// 1) workers.dev subdomain
		S("زیردامنهٔ workers.dev");
		var sub = await Call(io, token, "GET", a + "/workers/subdomain", null, ct).ConfigureAwait(false);
		string sd = sub.Ok ? Get(sub.Result, "subdomain") as string : null;
		if (string.IsNullOrEmpty(sd))
		{
			var mk = await Call(io, token, "PUT", a + "/workers/subdomain", "{\"subdomain\":" + J(NewSubdomain(io)) + "}", ct).ConfigureAwait(false);
			sd = mk.Ok ? Get(mk.Result, "subdomain") as string : null;
			if (string.IsNullOrEmpty(sd)) { Fail("زیردامنهٔ workers.dev", mk.Error ?? sub.Error); return d; }
		}
		string name = WorkerName(io), host = name + "." + sd + ".workers.dev";
		// 2) KV namespace (binding «kv»)
		S("فضای KV");
		var kv = await Call(io, token, "POST", a + "/storage/kv/namespaces", "{\"title\":" + J(name + "-kv") + "}", ct).ConfigureAwait(false);
		string kvId = kv.Ok ? Get(kv.Result, "id") as string : null;
		if (string.IsNullOrEmpty(kvId)) { Fail("فضای KV", kv.Error); return d; }
		// 3) script
		S("بارگذاری اسکریپت");
		var set = new Settings { AccId = acc.Id, Email = email, Token = token, Uuid = Uuid4(io), TrPass = Rnd(io, PassChars, 16, 32), Path = Rnd(io, PathChars, 16, 32), Domain = host };
		string boundary = "----RahBpb" + Rnd(io, NameChars, 16, 16);
		var up = await Call(io, token, "PUT", a + "/workers/scripts/" + name, null, ct, Multipart(boundary, Metadata(kvId, io.UtcNow()), BuildScript(io, worker, set)), "multipart/form-data; boundary=" + boundary).ConfigureAwait(false);
		if (!up.Ok) { Fail("بارگذاری اسکریپت", up.Error); return d; }
		// 4) workers.dev route on
		S("روشن کردن workers.dev");
		var on = await Call(io, token, "POST", a + "/workers/scripts/" + name + "/subdomain", "{\"enabled\":true}", ct).ConfigureAwait(false);
		if (!on.Ok) { Fail("روشن کردن workers.dev", on.Error); return d; }
		// 5) panel password (BPB reads KV «pwd»; username = account email)
		S("رمز پنل");
		string pw = PanelPassword(io);
		var pr = await Call(io, token, "PUT", a + "/storage/kv/namespaces/" + kvId + "/values/pwd", null, ct, Encoding.UTF8.GetBytes(pw), "text/plain").ConfigureAwait(false);
		if (!pr.Ok) { Fail("رمز پنل", pr.Error); return d; }
		d.Panel = new Panel { Name = name, Account = acc.Id, Email = email, Host = host, Path = set.Path, Password = pw, Kv = kvId, Created = io.UtcNow().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC", Uuid = set.Uuid, TrPass = set.TrPass };
		return d;
	}

	// ── store (…\RahVPN\id\bpb) ──────────────────────────────────────────────────────────────────────────────────────────────────────
	internal static string Dir(string root) => Path.Combine(root, "id", "bpb");
	internal static string PanelFile(string dir) => Path.Combine(dir, "panel.txt");
	internal static string CfFile(string dir) => Path.Combine(dir, "cf.txt");
	internal static string ConfigsFile(string dir) => Path.Combine(dir, "configs.txt");
	internal static void SavePanel(string dir, Panel p) { Directory.CreateDirectory(dir); File.WriteAllLines(PanelFile(dir), p.Lines(), new UTF8Encoding(false)); }
	internal static Panel LoadPanel(string dir) { try { return File.Exists(PanelFile(dir)) ? Panel.From(File.ReadAllLines(PanelFile(dir))) : null; } catch { return null; } }
	internal static void SaveCf(string dir, string token, string account, string email)
	{
		Directory.CreateDirectory(dir);
		File.WriteAllLines(CfFile(dir), new[] { "cf.token=" + token, "cf.account=" + account, "cf.email=" + email }, new UTF8Encoding(false));
	}
	internal static (string Token, string Account, string Email) LoadCf(string dir)
	{
		try
		{
			if (!File.Exists(CfFile(dir))) return (null, null, null);
			var d = KeyValues(File.ReadAllLines(CfFile(dir)));
			string G(string k) => d.TryGetValue(k, out var v) && v != "" ? v : null;
			return (G("cf.token"), G("cf.account"), G("cf.email"));
		}
		catch { return (null, null, null); }
	}
	internal static void ForgetCf(string dir) { try { File.Delete(CfFile(dir)); } catch { } }

	/// <summary>Saved BPB configs (one supported link per line, file order).</summary>
	internal static List<FreeConfig.Link> LoadConfigs(string dir)
	{
		try { return File.Exists(ConfigsFile(dir)) ? FreeConfig.ParseAll(File.ReadAllText(ConfigsFile(dir)), bpbFragment: true) : new List<FreeConfig.Link>(); } catch { return new List<FreeConfig.Link>(); }
	}
	/// <summary>
	/// Same server = same key: the link without its #name and without «path» (BPB gives every config a fresh random ws path on each
	/// subscription fetch), query sorted, sni lower-case (BPB randomises its case). A re-fetch updates those configs instead of adding copies.
	/// </summary>
	internal static string ServerKey(FreeConfig.Link l)
	{
		var raw = l.Raw ?? ""; int h = raw.IndexOf('#'); if (h >= 0) raw = raw.Substring(0, h);
		int q = raw.IndexOf('?'); if (q < 0) return raw;
		var ps = raw.Substring(q + 1).Split('&').Where(x => x != "" && !x.StartsWith("path=", StringComparison.OrdinalIgnoreCase))
			.Select(x => x.StartsWith("sni=", StringComparison.OrdinalIgnoreCase) ? x.ToLowerInvariant() : x).OrderBy(x => x, StringComparer.Ordinal);
		return raw.Substring(0, q) + "?" + string.Join("&", ps);
	}
	/// <summary>Adds every supported link of a pasted text / subscription body (plain or base64); the same server again (ServerKey) replaces its old link.</summary>
	internal static (int Added, int Total) AddConfigs(string dir, string text)
	{
		var have = LoadConfigs(dir); var at = new Dictionary<string, int>();
		for (int i = 0; i < have.Count; i++) at[ServerKey(have[i])] = i;
		int added = 0; bool changed = false;
		foreach (var l in FreeConfig.ParseAll(text))
		{
			var k = ServerKey(l);
			if (at.TryGetValue(k, out int i)) { if (have[i].Raw != l.Raw) { have[i] = l; changed = true; } continue; }
			at[k] = have.Count; have.Add(l); added++; changed = true;
		}
		if (changed) { Directory.CreateDirectory(dir); File.WriteAllLines(ConfigsFile(dir), have.Select(l => l.Raw), new UTF8Encoding(false)); }
		return (added, have.Count);
	}
	internal static void ClearConfigs(string dir) { try { File.Delete(ConfigsFile(dir)); } catch { } }
	internal static string AddedText(int added, int total) => added > 0 ? $"{added} کانفیگ تازه اضافه شد (مجموع {total})" : $"کانفیگ تازه‌ای پیدا نشد (مجموع {total})";

	/// <summary>«دریافت از پنل»: GET the subscription (the saved panel's or a URL the user gives) and add its links.</summary>
	internal static async Task<(int Added, int Total, string Why)> FetchSubAsync(Io io, string dir, string url, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(url) || !url.Trim().StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return (0, LoadConfigs(dir).Count, SubFailed + "|نشانی اشتراک باید با https:// شروع شود");
		var r = await io.Send(new Req { Method = "GET", Url = url.Trim() }, ct).ConfigureAwait(false);
		if (r == null || r.Status < 200 || r.Status >= 300) return (0, LoadConfigs(dir).Count, SubFailed + "|" + (r == null || r.Status == 0 ? "پنل جواب نداد" : "HTTP " + r.Status) + " (پنل تازه ممکن است تا چند دقیقه در دسترس نباشد)");
		if (FreeConfig.ParseAll(r.Body).Count == 0) return (0, LoadConfigs(dir).Count, SubFailed + "|در پاسخ پنل کانفیگ پشتیبانی‌شده‌ای نبود");
		var (a, t) = AddConfigs(dir, r.Body);
		return (a, t, null);
	}
}
