using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.13.0-fenix: the network / disk side of «VPN فایرفاکس» (FenixPlan is the pure part). The account token is kept DPAPI-protected
/// (CurrentUser) in %LOCALAPPDATA%\RahVPN\id\fenix\account.bin and never written to a log.
/// </summary>
internal static class FenixNet
{
	internal static string Dir => Path.Combine(Paths.Root, "id", "fenix");
	static string TokenFile => Path.Combine(Dir, "account.bin");
	static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RahVPN-fenix-0.13.0");

	internal static bool SignedIn => Token() != null;

	static string Token()
	{
		try { return File.Exists(TokenFile) ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(TokenFile), Entropy, DataProtectionScope.CurrentUser)) : null; }
		catch { return null; }
	}
	static void Save(string token)
	{
		Directory.CreateDirectory(Dir);
		File.WriteAllBytes(TokenFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Entropy, DataProtectionScope.CurrentUser));
	}
	internal static void SignOut() { try { File.Delete(TokenFile); } catch { } }

	static HttpClient Http(int sec = 20)
	{
		var h = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(sec) };
		h.DefaultRequestHeaders.UserAgent.ParseAdd("RahVPN/" + MainForm.Version);
		return h;
	}

	/// <summary>
	/// Mozilla sign-in in the system browser (PKCE, the Mozilla VPN Windows flow): local listener on 127.0.0.1 → browser to
	/// vpn.mozilla.org/api/v2/vpn/login/windows → redirect back with ?code= → POST /api/v2/vpn/login/verify → account token. null = OK.
	/// </summary>
	internal static async Task<string> SignInAsync(IProgress<string> log, CancellationToken ct)
	{
		int port;
		{ var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); l.Start(); port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); }
		var verifier = FenixPlan.Verifier();
		using var http = new HttpListener();
		http.Prefixes.Add($"http://localhost:{port}/"); http.Prefixes.Add($"http://127.0.0.1:{port}/");
		try { http.Start(); } catch (Exception e) { return "شنوندهٔ محلی ورود باز نشد: " + e.Message; }
		try { Process.Start(new ProcessStartInfo(FenixPlan.LoginUrl(FenixPlan.Challenge(verifier), port)) { UseShellExecute = true }); }
		catch (Exception e) { return "مرورگر باز نشد: " + e.Message; }
		log?.Report("VPN فایرفاکس: صفحهٔ ورود موزیلا در مرورگر باز شد (۵ دقیقه مهلت)");
		var getCtx = http.GetContextAsync();
		var done = await Task.WhenAny(getCtx, Task.Delay(TimeSpan.FromMinutes(5), ct));
		if (done != getCtx) return "ورود در ۵ دقیقه تمام نشد";
		var ctx = getCtx.Result;
		string code = FenixPlan.CodeFromQuery(ctx.Request.RawUrl);
		try
		{
			var page = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><body dir=rtl style='font-family:Tahoma;padding:40px'>" +
				(code != null ? "ورود انجام شد. به RahVPN برگردید (VPN دیگر را خاموش کنید و «اتصال» را بزنید)." : "ورود ناموفق بود؛ دوباره در RahVPN امتحان کنید.") + "</body>");
			ctx.Response.ContentType = "text/html; charset=utf-8"; ctx.Response.OutputStream.Write(page, 0, page.Length); ctx.Response.Close();
		}
		catch { }
		if (code == null) return "موزیلا کد ورود را برنگرداند";
		try
		{
			using var h = Http();
			using var r = await h.PostAsync(FenixPlan.VerifyUrl, new StringContent(FenixPlan.VerifyBody(code, verifier), Encoding.UTF8, "application/json"), ct);
			var body = await r.Content.ReadAsStringAsync();
			if ((int)r.StatusCode != 200) { var c = FenixPlan.StatusError((int)r.StatusCode); return Err.Note(c, FenixPlan.Text(c)) + $" (HTTP {(int)r.StatusCode})"; }
			var tok = FenixPlan.AccountToken(body);
			if (tok == null) return "پاسخ ورود موزیلا توکن نداشت";
			Save(tok); return null;
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { return Err.Note(FenixPlan.ServerErr, "Guardian جواب نداد: " + e.GetType().Name); }
	}

	/// <summary>A fresh proxy pass (GET /api/v1/fpn/token). (pass, null) or (null, error code).</summary>
	internal static async Task<(string Pass, string Code)> PassAsync(CancellationToken ct)
	{
		var tok = Token(); if (tok == null) return (null, FenixPlan.LoginNeeded);
		try
		{
			using var h = Http();
			using var q = new HttpRequestMessage(HttpMethod.Get, FenixPlan.Guardian + "/api/v1/fpn/token");
			q.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tok);
			using var r = await h.SendAsync(q, ct);
			int st = (int)r.StatusCode; var err = FenixPlan.StatusError(st);
			if (err != null) { if (st == 401) SignOut(); return (null, err); }
			var pass = FenixPlan.PassToken(await r.Content.ReadAsStringAsync());
			return pass != null ? (pass, null) : (null, FenixPlan.ServerErr);
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { return (null, FenixPlan.ServerErr); }
	}

	/// <summary>Fastly servers from Firefox's Remote Settings (cached copy when the fetch fails).</summary>
	internal static async Task<List<FenixPlan.Server>> ServersAsync(CancellationToken ct)
	{
		var cache = Path.Combine(Dir, "serverlist.json");
		try
		{
			using var h = Http(15);
			var js = await h.GetStringAsync(FenixPlan.ServerList);
			var l = FenixPlan.ParseServers(js);
			if (l.Count > 0) { Directory.CreateDirectory(Dir); File.WriteAllText(cache, js); return l; }
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { }
		try { return File.Exists(cache) ? FenixPlan.ParseServers(File.ReadAllText(cache)) : new List<FenixPlan.Server>(); } catch { return new List<FenixPlan.Server>(); }
	}
}
