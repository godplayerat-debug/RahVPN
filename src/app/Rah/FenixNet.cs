using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.13.0-fenix: the network / disk side of «VPN فایرفاکس» (FenixPlan is the pure part).
/// 0.13.0-test3: the FREE Firefox VPN sign-in (Mozilla account password → emailed code → OAuth token with the VPN scope → Guardian /api/v1/fpn),
/// replacing the paid Mozilla VPN desktop flow. The password is used once to derive authPW (FenixPlan.AuthPw) and is never stored or logged;
/// only the OAuth access + refresh tokens are kept, DPAPI-protected (CurrentUser) in %LOCALAPPDATA%\RahVPN\id\fenix\fxa.bin, never logged.
/// </summary>
internal static class FenixNet
{
	internal static string Dir => Path.Combine(Paths.Root, "id", "fenix");
	static string TokenFile => Path.Combine(Dir, "fxa.bin");
	/// <summary>0.13.0-test2's paid-flow account token: useless for the free VPN, deleted on the next save / sign-out.</summary>
	static string OldTokenFile => Path.Combine(Dir, "account.bin");
	static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RahVPN-fenix-0.13.0");
	static readonly object fileLock = new object();

	internal static bool SignedIn => Load() != null;
	/// <summary>Last quota line Guardian sent with a proxy pass (X-Quota-*), for the log; null = none yet.</summary>
	internal static string LastQuota;

	static FenixPlan.Tokens Load()
	{
		try { lock (fileLock) return File.Exists(TokenFile) ? FenixPlan.ParseStore(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(TokenFile), Entropy, DataProtectionScope.CurrentUser))) : null; }
		catch { return null; }
	}
	static void Save(FenixPlan.Tokens t)
	{
		lock (fileLock)
		{
			Directory.CreateDirectory(Dir);
			File.WriteAllBytes(TokenFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(FenixPlan.StoreText(t)), Entropy, DataProtectionScope.CurrentUser));
			try { File.Delete(OldTokenFile); } catch { }
		}
	}
	internal static void SignOut() { lock (fileLock) { try { File.Delete(TokenFile); } catch { } try { File.Delete(OldTokenFile); } catch { } } }

	static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

	static HttpClient Http(int sec = 25) => new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = true }) { Timeout = TimeSpan.FromSeconds(sec) };

	/// <summary>Mozilla's CDN answered 406 (browser check) at this host.</summary>
	sealed class CheckNeeded : Exception { internal readonly string Host; internal CheckNeeded(string host) : base(host) => Host = host; }

	/// <summary>One control-plane call. FxA calls carry a Firefox identity (and Hawk when session != null), Guardian calls Mozilla VPN's and the bearer.</summary>
	static async Task<(int St, string Body, HttpResponseMessage R)> SendAsync(HttpMethod m, string url, string body, string session, string bearer, long skew, CancellationToken ct)
	{
		var u = new Uri(url);
		bool fxa = u.Host.EndsWith("firefox.com", StringComparison.OrdinalIgnoreCase);
		using var h = Http();
		using var q = new HttpRequestMessage(m, u);
		q.Headers.TryAddWithoutValidation("User-Agent", fxa ? FenixPlan.FxaAgent : FenixPlan.GuardianAgent);
		q.Headers.TryAddWithoutValidation("Accept", "application/json");
		if (body != null) q.Content = new StringContent(body, Encoding.UTF8, "application/json");
		else if (m == HttpMethod.Post) q.Content = new ByteArrayContent(new byte[0]);
		if (session != null)
		{
			var (id, key) = FenixPlan.HawkCreds(session);
			if (body != null) q.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json"); // no «; charset» — it is part of the Hawk payload hash
			q.Headers.TryAddWithoutValidation("Authorization", FenixPlan.HawkHeader(m.Method, u, id, key, "application/json", body, Now + skew, FenixPlan.Nonce()));
		}
		if (bearer != null) q.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
		var r = await h.SendAsync(q, ct);
		var text = await r.Content.ReadAsStringAsync();
		if ((int)r.StatusCode == 406) throw new CheckNeeded(u.Host);
		return ((int)r.StatusCode, text, r);
	}

	/// <summary>An FxA call with Hawk; one retry with the server's clock when the PC's clock is off (errno 111).</summary>
	static async Task<(int St, string Body)> FxaAsync(string path, string body, string session, CancellationToken ct)
	{
		var (st, b, r) = await SendAsync(HttpMethod.Post, FenixPlan.Fxa + path, body, session, null, 0, ct);
		if (session != null && st == 401 && FenixPlan.Errno(b) == 111)
		{
			long? server = FenixPlan.ServerTime(b) ?? (r.Headers.Date.HasValue ? r.Headers.Date.Value.ToUnixTimeSeconds() : (long?)null);
			if (server.HasValue) (st, b, r) = await SendAsync(HttpMethod.Post, FenixPlan.Fxa + path, body, session, null, server.Value - Now, ct);
		}
		return (st, b);
	}

	static void Open(string url) { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }
	static string CheckError(string host)
	{
		Open(host.EndsWith("firefox.com", StringComparison.OrdinalIgnoreCase) ? FenixPlan.AccountsUrl : "https://" + host + "/");
		return Err.Note(FenixPlan.BrowserCheck, FenixPlan.CheckText(host));
	}

	/// <summary>
	/// 0.13.0-test3: sign-in to the free Firefox VPN. askCode(note) shows the emailed-code dialog (null = cancelled). Every step writes a Persian
	/// log line; the whole sign-in may take FenixPlan.SignInTimeout (15 min). null = signed in.
	/// </summary>
	internal static async Task<string> SignInAsync(string email, string password, Func<string, Task<string>> askCode, IProgress<string> log, CancellationToken ct)
	{
		email = (email ?? "").Trim();
		if (email.Length == 0 || !email.Contains("@") || string.IsNullOrEmpty(password)) return "ایمیل و رمز عبور حساب موزیلا را وارد کنید";
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(FenixPlan.SignInTimeout);
		var t = cts.Token;
		try
		{
			log?.Report($"VPN فایرفاکس: درخواست ورود به حساب موزیلا فرستاده شد ({FenixPlan.SignInTimeoutText} مهلت)");
			string authPw = FenixPlan.AuthPw(email, password); password = null;
			var (st, b) = await FxaAsync("/account/login", FenixPlan.LoginBody(email, authPw, true), null, t);
			if (FenixPlan.RetryWithoutMethod(st, FenixPlan.Errno(b)))
			{
				log?.Report("VPN فایرفاکس: ورود دوباره بدون روش کد ایمیل (این حساب آن را نمی‌پذیرد)");
				(st, b) = await FxaAsync("/account/login", FenixPlan.LoginBody(email, authPw, false), null, t);
			}
			if (st != 200) return FenixPlan.FxaText(st, FenixPlan.Errno(b));
			var (session, verified) = FenixPlan.ParseLogin(b);
			if (session == null) return "پاسخ ورود موزیلا نشست نداشت";
			log?.Report("VPN فایرفاکس: رمز عبور پذیرفته شد" + (verified ? "" : "؛ منتظر کد ایمیل‌شده (موزیلا کد را به ایمیل شما فرستاد)…"));
			string note = "کدی که موزیلا به ایمیل شما فرستاد را وارد کنید";
			for (int tries = 0; !verified; tries++)
			{
				if (tries >= 5) return "کد ایمیل‌شده پنج بار درست نبود؛ دوباره «ورود» را بزنید";
				var code = await askCode(note);
				if (string.IsNullOrWhiteSpace(code)) return "ورود لغو شد (کد ایمیل وارد نشد)";
				log?.Report("VPN فایرفاکس: کد ایمیل فرستاده شد، منتظر تأیید موزیلا…");
				(st, b) = await FxaAsync("/session/verify_code", FenixPlan.CodeBody(code), session, t);
				if (st == 200) { verified = true; log?.Report("VPN فایرفاکس: کد ایمیل پذیرفته شد"); break; }
				int en = FenixPlan.Errno(b);
				if (!FenixPlan.BadCode(en)) return FenixPlan.FxaText(st, en);
				note = FenixPlan.FxaText(st, en) + " — دوباره وارد کنید";
				log?.Report("VPN فایرفاکس: " + FenixPlan.FxaText(st, en));
			}
			(st, b) = await FxaAsync("/oauth/token", FenixPlan.OAuthBody(), session, t);
			if (st != 200) return "توکن OAuth موزیلا دریافت نشد: " + FenixPlan.FxaText(st, FenixPlan.Errno(b));
			var tok = FenixPlan.ParseOAuth(b, Now);
			if (tok == null) return "پاسخ OAuth موزیلا توکن نداشت";
			Save(tok);
			log?.Report("VPN فایرفاکس: توکن OAuth (دسترسی VPN) دریافت و رمزگذاری‌شده ذخیره شد");
			// Guardian: switch the free allowance on (harmless when on), then one pass to read the quota
			var (ast, ab, _) = await SendAsync(HttpMethod.Post, FenixPlan.Fpn + "/activate", null, null, tok.Access, 0, t);
			if (ast == 200)
			{
				var s = FenixPlan.ParseStatus(ab);
				log?.Report("VPN فایرفاکس: سهمیهٔ رایگان فعال شد" + (s.MaxBytes.HasValue ? $" (سقف ماهانه {s.MaxBytes.Value / 1073741824.0:0.#} گیگابایت)" : "") + (s.Subscribed ? " — حساب اشتراک دارد" : ""));
			}
			else log?.Report($"⚠ VPN فایرفاکس: فعال‌سازی سهمیهٔ رایگان جواب {ast} داد — {Err.Note(FenixPlan.StatusError(ast) ?? FenixPlan.ServerErr, FenixPlan.Text(FenixPlan.StatusError(ast) ?? FenixPlan.ServerErr))}");
			var (pass, pcode) = await PassAsync(t, false);
			log?.Report(pass != null ? "VPN فایرفاکس: سهمیهٔ رایگان فعال است" + (LastQuota != null ? " — " + LastQuota : "") + "؛ VPN دیگر را خاموش کنید و «اتصال» را بزنید"
				: "⚠ VPN فایرفاکس: وارد شدید ولی بلیت پروکسی صادر نشد — " + Err.Note(pcode, FenixPlan.Text(pcode)));
			return null;
		}
		catch (CheckNeeded c) { return CheckError(c.Host); }
		catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return $"ورود در {FenixPlan.SignInTimeoutText} تمام نشد"; }
		catch (Exception e) when (!(e is OperationCanceledException)) { return Err.Note(FenixPlan.ServerErr, "حساب موزیلا / Guardian جواب نداد: " + e.GetType().Name); }
	}

	/// <summary>A valid FxA access token (refreshed 2 minutes before it expires, or now when force). (token, null) or (null, error code).</summary>
	static async Task<(string Access, string Code)> AccessAsync(bool force, CancellationToken ct)
	{
		var s = Load();
		if (s == null) return (null, FenixPlan.LoginNeeded);
		if (!force && !FenixPlan.AccessDue(s.Exp, Now)) return (s.Access, null);
		if (string.IsNullOrEmpty(s.Refresh)) { SignOut(); return (null, FenixPlan.LoginNeeded); }
		var (st, b) = await FxaAsync("/oauth/token", FenixPlan.RefreshBody(s.Refresh), null, ct);
		if (FenixPlan.RefreshSignedOut(st)) { SignOut(); return (null, FenixPlan.LoginNeeded); }
		if (st != 200) return (null, FenixPlan.ServerErr);
		var n = FenixPlan.ParseOAuth(b, Now, s.Refresh);
		if (n == null) return (null, FenixPlan.ServerErr);
		Save(n); return (n.Access, null);
	}

	/// <summary>
	/// A fresh proxy pass (GET /api/v1/fpn/token). A rejected access token (401/403) is refreshed once (403: the free allowance is switched on
	/// again too); still 401 → signed out (E180), 403 → E181, 429 → E182 (quota). interactive: a 406 opens the check page in the browser.
	/// </summary>
	internal static async Task<(string Pass, string Code)> PassAsync(CancellationToken ct, bool interactive = true)
	{
		try
		{
			var (access, code) = await AccessAsync(false, ct);
			if (access == null) return (null, code);
			for (int attempt = 0; ; attempt++)
			{
				var (st, b, r) = await SendAsync(HttpMethod.Get, FenixPlan.Fpn + "/token", null, null, access, 0, ct);
				if (FenixPlan.Rejected(st) && attempt == 0)
				{
					(access, code) = await AccessAsync(true, ct);
					if (access == null) return (null, code);
					if (st == 403) try { await SendAsync(HttpMethod.Post, FenixPlan.Fpn + "/activate", null, null, access, 0, ct); } catch (CheckNeeded) { throw; } catch (Exception e) when (!(e is OperationCanceledException)) { }
					continue;
				}
				if (st == 200)
				{
					string H(string k) => r.Headers.TryGetValues(k, out var v) ? v.FirstOrDefault() : null;
					LastQuota = FenixPlan.QuotaText(H("X-Quota-Limit"), H("X-Quota-Remaining")) ?? LastQuota;
					var pass = FenixPlan.PassToken(b);
					return pass != null ? (pass, null) : (null, FenixPlan.ServerErr);
				}
				var err = FenixPlan.StatusError(st) ?? FenixPlan.ServerErr;
				if (st == 401) SignOut();
				return (null, err);
			}
		}
		catch (CheckNeeded c) { if (interactive) CheckError(c.Host); return (null, FenixPlan.BrowserCheck); }
		catch (Exception e) when (!(e is OperationCanceledException)) { return (null, FenixPlan.ServerErr); }
	}

	/// <summary>Fastly servers from Firefox's Remote Settings (cached copy when the fetch fails).</summary>
	internal static async Task<List<FenixPlan.Server>> ServersAsync(CancellationToken ct)
	{
		var cache = Path.Combine(Dir, "serverlist.json");
		try
		{
			using var h = Http(15);
			h.DefaultRequestHeaders.UserAgent.ParseAdd("RahVPN/" + MainForm.Version);
			var js = await h.GetStringAsync(FenixPlan.ServerList);
			var l = FenixPlan.ParseServers(js);
			if (l.Count > 0) { Directory.CreateDirectory(Dir); File.WriteAllText(cache, js); return l; }
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { }
		try { return File.Exists(cache) ? FenixPlan.ParseServers(File.ReadAllText(cache)) : new List<FenixPlan.Server>(); } catch { return new List<FenixPlan.Server>(); }
	}
}
