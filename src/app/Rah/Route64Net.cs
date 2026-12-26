using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// دیسک/شبکهٔ route64 (Route64Plan منطق محض): کانفیگ واردشده فقط DPAPI در id\route64\route64.bin می‌ماند
/// (کلید خصوصی داخل همان متن است و هرگز لاگ نمی‌شود)؛ فایل پیکربندی xray که کلید را دارد بعد از قطع پاک می‌شود.
/// آزمون نشتی: api6.ipify.org (فقط AAAA) و api4.ipify.org (فقط A) از داخل SOCKS همین روش.
/// </summary>
internal static class Route64Net
{
	internal static string Dir => Path.Combine(Paths.Root, "id", "route64");
	static string CfgFile => Path.Combine(Dir, "route64.bin");
	internal static string XrayFile => Path.Combine(Dir, "xray-route64.json");
	static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RahVPN-route64-0.13.0");
	static readonly object fileLock = new object();
	internal static bool HasConfig => Load() != null;

	internal static Route64Plan.Config Load()
	{
		try
		{
			lock (fileLock)
			{
				if (!File.Exists(CfgFile)) return null;
				var text = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(CfgFile), Entropy, DataProtectionScope.CurrentUser));
				return Route64Plan.Parse(text).Cfg;
			}
		}
		catch { return null; }
	}

	/// <summary>اعتبارسنجی + ذخیرهٔ رمزگذاری‌شده؛ null = موفق، وگرنه خطای فارسی (بدون کلید).</summary>
	internal static string Save(string text)
	{
		var (cfg, err) = Route64Plan.Parse(text);
		if (cfg == null) return err;
		lock (fileLock)
		{
			Directory.CreateDirectory(Dir);
			File.WriteAllBytes(CfgFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(text.Trim()), Entropy, DataProtectionScope.CurrentUser));
		}
		return null;
	}

	internal static void Clear()
	{
		lock (fileLock) { try { File.Delete(CfgFile); } catch { } }
		DeleteXray();
	}

	/// <summary>پیکربندی xray کلید خصوصی دارد؛ بعد از قطع/شکست پاک می‌شود تا روی دیسک نماند.</summary>
	internal static void DeleteXray() { try { File.Delete(XrayFile); } catch { } }

	/// <summary>یک درخواست HTTP از داخل SOCKS روش به میزبان داده‌شده؛ بدنه (IP خروجی) یا null.</summary>
	internal static async Task<string> ProbeAsync(int socksPort, string host, int timeoutMs, CancellationToken ct)
	{
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(timeoutMs);
		var t = cts.Token;
		using var tcp = new TcpClient();
		try
		{
			await tcp.ConnectAsync(IPAddress.Loopback, socksPort);
			var s = tcp.GetStream();
			await s.WriteAsync(new byte[] { 5, 1, 0 }, 0, 3, t);
			var buf = new byte[512];
			if (await ReadN(s, buf, 2, t) < 2 || buf[1] != 0) return null;
			var h = Encoding.ASCII.GetBytes(host);
			var req = new byte[7 + h.Length];
			req[0] = 5; req[1] = 1; req[2] = 0; req[3] = 3; req[4] = (byte)h.Length;
			Array.Copy(h, 0, req, 5, h.Length);
			req[5 + h.Length] = 0; req[6 + h.Length] = 80;
			await s.WriteAsync(req, 0, req.Length, t);
			if (await ReadN(s, buf, 4, t) < 4 || buf[1] != 0) return null;
			int addr = buf[3] == 1 ? 4 : buf[3] == 4 ? 16 : buf[3] == 3 ? -1 : -2;
			if (addr == -2) return null;
			if (addr < 0) { if (await ReadN(s, buf, 1, t) < 1) return null; addr = buf[0]; }
			if (await ReadN(s, buf, addr + 2, t) < addr + 2) return null;
			var get = Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: " + host + "\r\nConnection: close\r\n\r\n");
			await s.WriteAsync(get, 0, get.Length, t);
			using var ms = new MemoryStream();
			var rb = new byte[4096]; int n;
			while ((n = await s.ReadAsync(rb, 0, rb.Length, t)) > 0) { ms.Write(rb, 0, n); if (ms.Length > 8192) break; }
			var raw = Encoding.ASCII.GetString(ms.ToArray());
			int he = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
			if (he < 0) return null;
			var body = raw.Substring(he + 4).Trim().Split('\n')[0].Trim();
			return IPAddress.TryParse(body, out var ip) ? ip.ToString() : null;
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
		catch { return null; }
	}
	static async Task<int> ReadN(NetworkStream s, byte[] buf, int count, CancellationToken t)
	{
		int got = 0;
		while (got < count) { int n = await s.ReadAsync(buf, got, count - got, t); if (n == 0) break; got += n; }
		return got;
	}

	/// <summary>
	/// آزمون نشتی یک دور: اول خروجی IPv6 (api6، فقط AAAA — اگر route64 بالا نباشد جوابی نیست)، بعد IPv4 (api4، فقط A).
	/// خروجی: (قبول، متن فارسی، خروجی IPv6).
	/// </summary>
	internal static async Task<(bool Ok, string Fa, string V6)> LeakCheckAsync(int socksPort, Route64Plan.Config cfg, string homeIp, string ipv4Mode, CancellationToken ct)
	{
		string v6 = await ProbeAsync(socksPort, "api6.ipify.org", 8000, ct);
		if (v6 == null)
		{
			var (ok0, fa0) = Route64Plan.LeakVerdict(null, null, cfg, homeIp, ipv4Mode);
			return (ok0, fa0, null);
		}
		bool block = Route64Plan.Ipv4Mode(ipv4Mode) == Route64Plan.Ipv4Block;
		string v4 = await ProbeAsync(socksPort, "api4.ipify.org", block ? 4000 : 8000, ct);
		var (ok, fa) = Route64Plan.LeakVerdict(v6, v4, cfg, homeIp, ipv4Mode);
		return (ok, fa, v6);
	}

	/// <summary>
	/// ورود خودکار به manager.route64.org با حساب+رمز کاربر (رمز ذخیره/لاگ نمی‌شود)، ساخت تونل WireGuard اگر نبود،
	/// گرفتن کانفیگ و ذخیرهٔ DPAPI. از تونل سیستم می‌رود (اگر RahVPN وصل است از همان واسط). null = موفق.
	/// ریدایرکت دستی است (AllowAutoRedirect=false): حداکثر ۵ تا، هر کدام پیش از درخواست باید HTTPS و خود
	/// manager باشد؛ action فرم‌ها هم همین‌طور چک می‌شود تا رمز هرگز به http یا میزبان دیگر نرود.
	/// POSTها Referer صفحهٔ فرم و Origin خود manager را دارند (Django/allauth بدون این‌ها 403 می‌دهد).
	/// </summary>
	internal static async Task<string> SetupAsync(string user, string password, IProgress<string> log, CancellationToken ct)
	{
		if (string.IsNullOrWhiteSpace(user) || string.IsNullOrEmpty(password)) return "نام کاربری و رمز route64 را وارد کنید";
		try
		{
			using var handler = new System.Net.Http.HttpClientHandler { CookieContainer = new CookieContainer(), AllowAutoRedirect = false };
			using var http = new System.Net.Http.HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
			http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) RahVPN/0.13.0");
			http.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");

			// یک درخواست + دنبال‌کردن دستی ریدایرکت‌ها؛ Error = متن فارسی توقف (مقصد نامعتبر/ریدایرکت زیاد)
			async Task<(int Status, string Url, string Html, string Error)> Send(string method, string url, Dictionary<string, string> form, string referer)
			{
				string cur = Route64Plan.ResolveManager(Route64Plan.LoginUrl, url);
				if (cur == null) return (0, url, null, Route64Plan.NotHttps);
				string m = method; var body = form; string refer = referer;
				for (int hop = 0; ; hop++)
				{
					using var req = new System.Net.Http.HttpRequestMessage(new System.Net.Http.HttpMethod(m), cur);
					if (Route64Plan.IsHttpsManager(refer)) req.Headers.Referrer = new Uri(refer);
					if (m == "POST")
					{
						req.Headers.TryAddWithoutValidation("Origin", Route64Plan.Origin);
						req.Content = new System.Net.Http.FormUrlEncodedContent(body ?? new Dictionary<string, string>());
					}
					using var r = await http.SendAsync(req, ct);
					int status = (int)r.StatusCode;
					bool redirect = status == 301 || status == 302 || status == 303 || status == 307 || status == 308;
					string loc = r.Headers.Location?.ToString();
					if (!redirect || loc == null)
						return (status, cur, await r.Content.ReadAsStringAsync(), null);
					if (hop >= Route64Plan.MaxRedirects) return (status, cur, null, Route64Plan.TooManyRedirectsError);
					string next = Route64Plan.ResolveManager(cur, loc);
					if (next == null) return (status, cur, null, Route64Plan.NotHttps); // ریدایرکت به http/میزبان دیگر: بدن و رمز دنبالش نمی‌رود
					refer = cur; cur = next;
					if (status == 303 || ((status == 301 || status == 302) && m == "POST")) { m = "GET"; body = null; }
				}
			}
			async Task<(int Status, string Url, string Html, string Error)> Get(string url, string referer) => await Send("GET", url, null, referer);

			log?.Report("route64: ورود به حساب…");
			var login = await Get("/account/login/", Route64Plan.ManagerUrl + "/");
			if (login.Error != null) return login.Error;
			if (login.Status == 403 || login.Status == 429) return Route64Plan.LoginVerdict(login.Status, login.Url, login.Html);
			if (Route64Plan.HttpPageError(login.Status) is string loginPageErr) return loginPageErr;
			if (!Route64Plan.IsHttpsManager(login.Url)) return Route64Plan.NotHttps;
			string loginAction = Route64Plan.LoginAction(login.Html, login.Url);
			if (loginAction == null) return Route64Plan.BadFormAction;
			// رمز به صورت string در حافظه است (net48 پاک‌سازی قطعی ندارد)؛ ذخیره/لاگ نمی‌شود و فقط روی HTTPS خود manager می‌رود.
			var after = await Send("POST", loginAction, Route64Plan.LoginForm(login.Html, user, password), login.Url);
			if (after.Error != null) return after.Error;
			string verdict = Route64Plan.LoginVerdict(after.Status, after.Url, after.Html);
			if (verdict != null) return verdict;
			log?.Report("route64: وارد شدید؛ بررسی تونل‌ها…");
			string home = after.Html, lastUrl = after.Url;
			string listUrl = Route64Plan.FindLink(home, "tunnelbroker", "tunnels", "tunnel") ?? "/tunnelbroker/";
			var list = await Get(listUrl, lastUrl);
			if (list.Error != null) return list.Error;
			if (Route64Plan.HttpPageError(list.Status) is string listErr) return listErr;
			lastUrl = list.Url;
			string cfg = Route64Plan.ExtractConfig(list.Html);
			if (cfg == null)
			{
				string show = Route64Plan.FindLink(list.Html, "show config", "download config", "config", "download");
				if (show != null)
				{
					var shown = await Get(show, lastUrl);
					if (shown.Error == null && Route64Plan.HttpPageError(shown.Status) == null) { cfg = Route64Plan.ExtractConfig(shown.Html); lastUrl = shown.Url; }
				}
			}
			if (cfg == null)
			{
				log?.Report("route64: تونل آماده نیست؛ ساخت تونل WireGuard…");
				string addUrl = Route64Plan.FindLink(list.Html, "add tunnelbroker", "add tunnel", "add new tunnel", "new tunnel", "create tunnel")
					?? Route64Plan.FindLink(home, "add tunnelbroker", "add tunnel", "new tunnel", "create tunnel");
				if (addUrl == null) return "صفحهٔ ساخت تونل route64 پیدا نشد؛ وارد کردن دستی کانفیگ پایین همین پنجره هست";
				var add = await Get(addUrl, lastUrl);
				if (add.Error != null) return add.Error;
				if (Route64Plan.HttpPageError(add.Status) is string addErr) return addErr;
				string ep = null;
				try
				{
					using var ipHttp = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(10) };
					using var ipResp = await ipHttp.GetAsync("https://api4.ipify.org", ct);
					string seen = (await ipResp.Content.ReadAsStringAsync()).Trim();
					if (IPAddress.TryParse(seen, out var seenIp) && seenIp.AddressFamily == AddressFamily.InterNetwork) ep = seenIp.ToString();
				}
				catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
				catch { }
				var form = Route64Plan.TunnelForm(add.Html, ep);
				if (form.Count == 0 || !form.ContainsKey("csrfmiddlewaretoken"))
					return "فرم ساخت تونل route64 در صفحهٔ مدیر پیدا نشد؛ وارد کردن دستی کانفیگ پایین همین پنجره هست";
				string action = Route64Plan.TunnelAction(add.Html, add.Url);
				if (action == null) return Route64Plan.BadFormAction;
				var made = await Send("POST", action, form, add.Url);
				if (made.Error != null) return made.Error;
				if (Route64Plan.HttpPageError(made.Status) is string madeErr) return madeErr;
				cfg = Route64Plan.ExtractConfig(made.Html);
				if (cfg == null && Route64Plan.FormHasError(made.Html))
					return "ساخت تونل route64 از طرف مدیر رد شد (فرم خطا داد)؛ وارد کردن دستی کانفیگ پایین همین پنجره هست";
				if (cfg == null)
				{
					var list2 = await Get(listUrl, made.Url);
					if (list2.Error == null && Route64Plan.HttpPageError(list2.Status) == null)
					{
						cfg = Route64Plan.ExtractConfig(list2.Html);
						string show = Route64Plan.FindLink(list2.Html, "show config", "download config", "config", "download");
						if (cfg == null && show != null)
						{
							var shown = await Get(show, list2.Url);
							if (shown.Error == null && Route64Plan.HttpPageError(shown.Status) == null) cfg = Route64Plan.ExtractConfig(shown.Html);
						}
					}
				}
			}
			if (cfg == null) return "تونل ساخته شد ولی کانفیگ از صفحهٔ مدیر خوانده نشد؛ وارد کردن دستی کانفیگ پایین همین پنجره هست";
			string err = Save(cfg);
			if (err != null) return err;
			log?.Report("route64: تونل آماده و کانفیگ رمزگذاری‌شده ذخیره شد — «اتصال» را بزنید");
			return null;
		}
		catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
		catch (Exception ex)
		{
			if (Route64Plan.IsTlsFailure(ex)) return Route64Plan.TlsError;
			if (Route64Plan.IsTimeout(ex)) return Route64Plan.TimeoutError;
			return "رسیدن به manager.route64.org نشد (" + ex.GetType().Name + ")؛ اول یک روش دیگر را وصل کنید و دوباره بزنید";
		}
	}
}
