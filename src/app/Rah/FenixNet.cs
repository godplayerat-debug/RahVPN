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
/// 0.13.0-test4: sign-in in the user's own browser — Mozilla's page (password, sign-up or «Continue with Google») opened ONCE, OAuth code + PKCE,
/// the code taken from the success-page address (FenixCodeForm), traded at oauth.accounts.firefox.com, then Guardian /api/v1/fpn.
/// No password ever reaches the app. Only the OAuth access + refresh tokens are kept, DPAPI-protected (CurrentUser) in
/// %LOCALAPPDATA%\RahVPN\id\fenix\fxa.bin, never logged.
/// </summary>
internal static class FenixNet
{
	internal static string Dir => Path.Combine(Paths.Root, "id", "fenix");
	static string TokenFile => Path.Combine(Dir, "fxa.bin");
	/// <summary>0.13.0-test2's paid-flow account token: useless for the free VPN, deleted on the next save / sign-out.</summary>
	static string OldTokenFile => Path.Combine(Dir, "account.bin");
	static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RahVPN-fenix-0.13.0");
	static readonly object fileLock = new object();

	internal static bool SignedIn => Load().Active != null;
	/// <summary>Last quota line Guardian sent with a proxy pass (X-Quota-*), for the log; null = none yet.</summary>
	internal static string LastQuota;
	/// <summary>همهٔ حساب‌های موزیلا (برچسب + سهمیهٔ هرکدام) برای رابط کاربری.</summary>
	internal static List<FenixPlan.Account> AccountList => Load().List;
	internal static string ActiveId => Load().Active?.Id;

	internal static string LastStoreError; // debug 5b: corrupt/unreadable accounts store is not "signed out"
	static FenixPlan.Accounts Load()
	{
		try
		{
			lock (fileLock)
			{
				if (!File.Exists(TokenFile)) { LastStoreError = null; return new FenixPlan.Accounts(); }
				var acc = FenixPlan.ParseAccounts(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(TokenFile), Entropy, DataProtectionScope.CurrentUser)));
				// Save deletes the file when empty, so an existing file parsing to zero accounts is corrupt, not absent
				LastStoreError = acc.List.Count == 0 ? "ذخیره‌گاه حساب‌های فایرفاکس خوانا نیست؛ دست نخورد" : null;
				return acc;
			}
		}
		catch (Exception e) { LastStoreError = "ذخیره‌گاه حساب‌های فایرفاکس خوانا نیست (" + e.GetType().Name + ")؛ دست نخورد"; return new FenixPlan.Accounts(); }
	}
	/// <summary>Debug 5b: false = existing store is corrupt/unreadable and was left untouched (never overwritten).</summary>
	static bool Save(FenixPlan.Accounts acc)
	{
		lock (fileLock)
		{
			Load(); // re-check the on-disk store under the same lock (Monitor is reentrant)
			if (LastStoreError != null) return false; // debug 5b: corrupt fenix store kept untouched
			Directory.CreateDirectory(Dir);
			if (acc.List.Count == 0) { try { File.Delete(TokenFile); } catch { } }
			else File.WriteAllBytes(TokenFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(FenixPlan.AccountsText(acc)), Entropy, DataProtectionScope.CurrentUser));
			try { File.Delete(OldTokenFile); } catch { }
			return true;
		}
	}
	/// <summary>حساب فعال را عوض می‌کند؛ false = چنین حسابی نیست.</summary>
	internal static bool SwitchAccount(string id)
	{
		var acc = Load(); if (!acc.List.Any(a => a.Id == id)) return false;
		acc.ActiveId = id; return Save(acc);
	}
	/// <summary>یک حساب را حذف می‌کند (توکن‌هایش پاک می‌شوند).</summary>
	internal static bool RemoveAccount(string id) { var acc = Load(); bool ok = FenixPlan.Remove(acc, id); return ok && Save(acc); }
	/// <summary>خروج از حساب فعال (بقیهٔ حساب‌ها می‌مانند).</summary>
	internal static void SignOut()
	{
		var acc = Load();
		if (LastStoreError != null) { lock (fileLock) { try { File.Delete(TokenFile); } catch { } } LastStoreError = null; return; } // explicit sign-out is the recovery path for a corrupt store
		var a = acc.Active; if (a != null && FenixPlan.Remove(acc, a.Id)) Save(acc);
	}

	static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

	static HttpClient Http(int sec = 25) => new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(sec) };

	/// <summary>Mozilla's CDN answered 406 (not-a-browser check) at this host, also with the second agent.</summary>
	sealed class CheckNeeded : Exception { internal readonly string Host; internal CheckNeeded(string host) : base(host) => Host = host; }

	/// <summary>
	/// One control-plane call (OAuth token host or Guardian) with the control-plane agent (FenixPlan.ApiAgent, never a browser «Mozilla/5.0» one).
	/// A 406 is tried once more with FenixPlan.AltAgent (FenixPlan.RetryAfterCheck); a second 406 → CheckNeeded (E186). No browser is opened.
	/// </summary>
	static async Task<(int St, string Body, HttpResponseMessage R)> SendAsync(HttpMethod m, string url, string body, string bearer, CancellationToken ct)
	{
		var u = new Uri(url);
		for (int attempt = 0; ; attempt++)
		{
			using var h = Http();
			using var q = new HttpRequestMessage(m, u);
			q.Headers.TryAddWithoutValidation("User-Agent", attempt == 0 ? FenixPlan.ApiAgent : FenixPlan.AltAgent);
			q.Headers.TryAddWithoutValidation("Accept", "application/json");
			if (body != null) q.Content = new StringContent(body, Encoding.UTF8, "application/json");
			else if (m == HttpMethod.Post) q.Content = new ByteArrayContent(new byte[0]);
			if (bearer != null) q.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
			var r = await h.SendAsync(q, ct);
			var text = await r.Content.ReadAsStringAsync();
			int st = (int)r.StatusCode;
			if (FenixPlan.RetryAfterCheck(st, attempt)) { r.Dispose(); continue; }
			if (st == 406) throw new CheckNeeded(u.Host);
			return (st, text, r);
		}
	}

	static string CheckError(string host) => Err.Note(FenixPlan.BrowserCheck, FenixPlan.CheckText(host));

	/// <summary>
	/// 0.13.0-test4: sign-in to the free Firefox VPN. The sign-in page opens once in the default browser; waitCode(state, deadline, open) shows the
	/// dialog that takes the code (FenixPlan.ParseRedirect) and returns it (null = cancelled / timed out); open() re-opens that same page, only when the user asks.
	/// Every step writes a Persian log line; the whole sign-in may take FenixPlan.SignInTimeout (15 min). null = signed in.
	/// </summary>
	internal static async Task<string> SignInAsync(Func<string, DateTime, Func<bool>, Task<string>> waitCode, IProgress<string> log, CancellationToken ct)
	{
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(FenixPlan.SignInTimeout);
		var t = cts.Token;
		var deadline = DateTime.UtcNow + FenixPlan.SignInTimeout;
		try
		{
			string state = FenixPlan.State(), verifier = FenixPlan.Verifier();
			string url = FenixPlan.AuthUrl(state, FenixPlan.Challenge(verifier));
			bool Open() { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); return true; } catch { return false; } }
			log?.Report(Open() ? $"VPN فایرفاکس: صفحهٔ ورود موزیلا در مرورگر باز شد ({FenixPlan.SignInTimeoutText} مهلت) — با رمز یا «Continue with Google» وارد شوید"
				: "⚠ VPN فایرفاکس: مرورگر باز نشد؛ نشانی ورود را از پنجرهٔ ورود کپی کنید");
			var code = await waitCode(state, deadline, Open);
			if (string.IsNullOrEmpty(code)) return t.IsCancellationRequested || DateTime.UtcNow >= deadline ? $"ورود در {FenixPlan.SignInTimeoutText} تمام نشد" : "ورود لغو شد";
			log?.Report("VPN فایرفاکس: کد ورود از صفحهٔ موزیلا دریافت شد؛ گرفتن توکن OAuth…");
			var (st, b, _) = await SendAsync(HttpMethod.Post, FenixPlan.TokenUrl, FenixPlan.CodeBody(code, verifier), null, t);
			if (st != 200) return "توکن OAuth موزیلا دریافت نشد: " + FenixPlan.FxaText(st, FenixPlan.Errno(b));
			if (!FenixPlan.VpnScope(b)) return Err.Note(FenixPlan.NotEntitled, "موزیلا دسترسی VPN را به این ورود نداد");
			var tok = FenixPlan.ParseOAuth(b, Now);
			if (tok == null) return "پاسخ OAuth موزیلا توکن نداشت";
			string email = null;
			try { var (pst, pb, _) = await SendAsync(HttpMethod.Get, FenixPlan.ProfileUrl, null, tok.Access, t); if (pst == 200) email = FenixPlan.ProfileEmail(pb); } catch (Exception e) when (!(e is OperationCanceledException)) { }
			var acc = Load(); var acct = FenixPlan.Upsert(acc, FenixPlan.AccountLabel(email, acc.List.Count), tok);
			if (!Save(acc)) return LastStoreError + " — اول از حساب فایرفاکس «خروج» بزنید تا ذخیره‌گاه خراب پاک شود، بعد دوباره وارد شوید";
			log?.Report("VPN فایرفاکس: توکن OAuth (دسترسی VPN) دریافت و رمزگذاری‌شده ذخیره شد — حساب: " + acct.Label);
			// Guardian: switch the free allowance on (harmless when on), then one pass to read the quota
			var (ast, ab, _) = await SendAsync(HttpMethod.Post, FenixPlan.Fpn + "/activate", null, tok.Access, t);
			if (ast == 200)
			{
				var s = FenixPlan.ParseStatus(ab);
				log?.Report("VPN فایرفاکس: سهمیهٔ رایگان فعال شد" + (s.MaxBytes.HasValue ? $" (سقف ماهانه {s.MaxBytes.Value / 1073741824.0:0.#} گیگابایت)" : "") + (s.Subscribed ? " — حساب اشتراک دارد" : ""));
			}
			else log?.Report($"⚠ VPN فایرفاکس: فعال‌سازی سهمیهٔ رایگان جواب {ast} داد — {Err.Note(FenixPlan.StatusError(ast) ?? FenixPlan.ServerErr, FenixPlan.Text(FenixPlan.StatusError(ast) ?? FenixPlan.ServerErr))}");
			var (pass, pcode) = await PassAsync(t);
			log?.Report(pass != null ? "VPN فایرفاکس: سهمیهٔ رایگان فعال است" + (LastQuota != null ? " — " + LastQuota : "") + "؛ VPN دیگر را خاموش کنید و «اتصال» را بزنید"
				: "⚠ VPN فایرفاکس: وارد شدید ولی بلیت پروکسی صادر نشد — " + Err.Note(pcode, FenixPlan.Text(pcode)));
			return null;
		}
		catch (CheckNeeded c) { return CheckError(c.Host); }
		catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return $"ورود در {FenixPlan.SignInTimeoutText} تمام نشد"; }
		catch (Exception e) when (!(e is OperationCanceledException)) { return Err.Note(FenixPlan.ServerErr, "حساب موزیلا / Guardian جواب نداد: " + e.GetType().Name); }
	}

	/// <summary>A valid FxA access token (refreshed 2 minutes before it expires, or now when force). (token, null) or (null, error code).</summary>
	static async Task<(string Access, string Code)> AccessAsync(bool force, CancellationToken ct, string accountId = null)
	{
		var acc = Load(); var a = accountId == null ? acc.Active : acc.List.FirstOrDefault(x => x.Id == accountId);
		if (a == null) return (null, FenixPlan.LoginNeeded);
		var s = a.Tok;
		if (!force && !FenixPlan.AccessDue(s.Exp, Now)) return (s.Access, null);
		if (string.IsNullOrEmpty(s.Refresh)) { RemoveAccount(a.Id); return (null, FenixPlan.LoginNeeded); }
		var (st, b, _) = await SendAsync(HttpMethod.Post, FenixPlan.TokenUrl, FenixPlan.RefreshBody(s.Refresh, s.Client), null, ct);
		if (FenixPlan.RefreshSignedOut(st)) { RemoveAccount(a.Id); return (null, FenixPlan.LoginNeeded); }
		if (st != 200) return (null, FenixPlan.ServerErr);
		var n = FenixPlan.ParseOAuth(b, Now, s.Refresh, s.Client);
		if (n == null) return (null, FenixPlan.ServerErr);
		a.Tok = n; if (!Save(acc)) LastErrorDetail = LastStoreError; return (n.Access, null);
	}

	/// <summary>سهمیهٔ همهٔ حساب‌ها را از Guardian می‌خواند و ذخیره می‌کند (برای هر حساب یک بلیت آزمایشی؛ دکمهٔ «به‌روزرسانی سهمیه‌ها» همیشه می‌خواند).</summary>
	internal static async Task RefreshQuotasAsync(IProgress<string> log, CancellationToken ct)
	{
		foreach (var a in Load().List) await RefreshOneQuotaAsync(a, log, ct);
	}
	/// <summary>سهمیهٔ حساب فعال را اگر کهنه باشد تازه می‌کند (اتصال/قطع؛ مصرفِ نشست قبلی، مثلاً Ghostunnel از داخل فینیکس، در عدد ذخیره‌شده نیست).</summary>
	internal static async Task RefreshQuotaAsync(IProgress<string> log, CancellationToken ct)
	{
		var a = Load().Active;
		if (a != null && FenixPlan.QuotaRefreshDue(a.QuotaAt, Now)) await RefreshOneQuotaAsync(a, log, ct);
	}
	static async Task RefreshOneQuotaAsync(FenixPlan.Account a, IProgress<string> log, CancellationToken ct)
	{
		var (pass, errCode) = await PassAsync(ct, a.Id);
		log?.Report(pass != null ? $"VPN فایرفاکس: سهمیهٔ {a.Label}: {Load().List.FirstOrDefault(x => x.Id == a.Id)?.QuotaLine}"
			: $"⚠ VPN فایرفاکس: سهمیهٔ {a.Label} خوانده نشد — {Err.Note(errCode, FenixPlan.Text(errCode))}");
	}

	/// <summary>Batch 3: full exception text of the last PassAsync network failure (E184), for the log (the renewal log line said only E184); null = none.</summary>
	internal static volatile string LastErrorDetail;
	/// <summary>
	/// A fresh proxy pass (GET /api/v1/fpn/token). A rejected access token (401/403) is refreshed once (403: the free allowance is switched on
	/// again too); still 401 → signed out (E180), 403 → E181, 429 → E182 (quota), 406 twice → E186. Never opens a browser page.
	/// </summary>
	internal static async Task<(string Pass, string Code)> PassAsync(CancellationToken ct, string accountId = null)
	{
		try
		{
			LastErrorDetail = null;
			var (access, code) = await AccessAsync(false, ct, accountId);
			if (access == null) return (null, code);
			for (int attempt = 0; ; attempt++)
			{
				var (st, b, r) = await SendAsync(HttpMethod.Get, FenixPlan.Fpn + "/token", null, access, ct);
				if (FenixPlan.Rejected(st) && attempt == 0)
				{
					(access, code) = await AccessAsync(true, ct, accountId);
					if (access == null) return (null, code);
					if (st == 403) try { await SendAsync(HttpMethod.Post, FenixPlan.Fpn + "/activate", null, access, ct); } catch (CheckNeeded) { throw; } catch (Exception e) when (!(e is OperationCanceledException)) { }
					continue;
				}
				if (st == 200)
				{
					string H(string k) => r.Headers.TryGetValues(k, out var v) ? v.FirstOrDefault() : null;
					LastQuota = FenixPlan.QuotaText(H("X-Quota-Limit"), H("X-Quota-Remaining")) ?? LastQuota;
					var acc = Load(); var a = accountId == null ? acc.Active : acc.List.FirstOrDefault(x => x.Id == accountId);
					if (a != null && long.TryParse(H("X-Quota-Limit"), out var ql) && long.TryParse(H("X-Quota-Remaining"), out var qr))
					{ a.QuotaLimit = ql; a.QuotaRemaining = qr; a.QuotaAt = Now; if (!Save(acc)) LastErrorDetail = LastStoreError; }
					var pass = FenixPlan.PassToken(b);
					return pass != null ? (pass, null) : (null, FenixPlan.ServerErr);
				}
				var err = FenixPlan.StatusError(st) ?? FenixPlan.ServerErr;
				if (st == 401) { var acc = Load(); var a = accountId == null ? acc.Active : acc.List.FirstOrDefault(x => x.Id == accountId); if (a != null) RemoveAccount(a.Id); }
				return (null, err);
			}
		}
		catch (CheckNeeded) { return (null, FenixPlan.BrowserCheck); }
		catch (Exception e) when (!(e is OperationCanceledException)) { LastErrorDetail = GhostPlan.ExceptionText(e); return (null, FenixPlan.ServerErr); }
	}

	/// <summary>Fastly servers from Firefox's Remote Settings (cached copy when the fetch fails).</summary>
	internal static async Task<List<FenixPlan.Server>> ServersAsync(CancellationToken ct)
	{
		var cache = Path.Combine(Dir, "serverlist.json");
		try
		{
			using var h = Http(15);
			h.DefaultRequestHeaders.UserAgent.ParseAdd("RahVPN/" + MainForm.Version);
			using var resp = await h.GetAsync(FenixPlan.ServerList, ct); resp.EnsureSuccessStatusCode(); var js = await resp.Content.ReadAsStringAsync(); // debug P1: was uncancellable (net48: GetAsync+ct)
			var l = FenixPlan.ParseServers(js);
			if (l.Count > 0) { Directory.CreateDirectory(Dir); File.WriteAllText(cache, js); return l; }
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { LastErrorDetail = GhostPlan.ExceptionText(e); }
		try { return File.Exists(cache) ? FenixPlan.ParseServers(File.ReadAllText(cache)) : new List<FenixPlan.Server>(); } catch { return new List<FenixPlan.Server>(); }
	}

	/// <summary>تأخیر TCP تا سرور هر کشور (برای «سریع‌ترین»)؛ میزبان → میلی‌ثانیه.</summary>
	internal static async Task<Dictionary<string, int>> LatenciesAsync(List<FenixPlan.Server> servers, CancellationToken ct)
	{
		var r = new Dictionary<string, int>();
		// axis2: measure the REC (Recommended) server too — Countries() omits it, so "fastest" could never pick it
		var targets = FenixPlan.Countries(servers);
		targets.AddRange(servers.Where(s => s.Cc == "REC" && targets.All(t => t.Host != s.Host)));
		var tasks = targets.Select(async srv =>
		{
			var sw = System.Diagnostics.Stopwatch.StartNew();
			try
			{
				using var c = new System.Net.Sockets.TcpClient();
				var connect = c.ConnectAsync(srv.Host, srv.Port);
				if (await Task.WhenAny(connect, Task.Delay(3000, ct)) == connect && c.Connected) { lock (r) r[srv.Host] = (int)sw.ElapsedMilliseconds; }
			}
			catch (Exception e) when (!(e is OperationCanceledException)) { }
		});
		await Task.WhenAll(tasks);
		return r;
	}
}
