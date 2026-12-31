using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// Windscribe network/disk side (WindscribePlan is the pure part). The user's password is used for the one
/// POST Session of the sign-in and then dropped by the caller: it is never stored and never logged (no log
/// line here ever carries a request body, a token, the session hash or a credential). What survives is the
/// session hash + the device id + our X25519 key pair, DPAPI-protected (CurrentUser) in
/// id\windscribe\session.bin. Fetched WireGuard configs go through WgStore (replacing only this route's own
/// ws-api- configs, never the paid generator's downloads) and OpenVPN configs through WgStore.AddOvpn.
/// </summary>
internal static class WindscribeNet
{
	internal static string Dir => Path.Combine(Paths.Root, "id", "windscribe");
	static string SessionFile => Path.Combine(Dir, "session.bin");
	static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RahVPN-windscribe-0.13.0");
	static readonly object fileLock = new object();

	internal static string LastStoreError; // corrupt/unreadable session store is not "signed out"
	static WindscribePlan.Stored Load()
	{
		try
		{
			lock (fileLock)
			{
				if (!File.Exists(SessionFile)) { LastStoreError = null; return null; }
				var s = WindscribePlan.ParseStored(Encoding.UTF8.GetString(
					ProtectedData.Unprotect(File.ReadAllBytes(SessionFile), Entropy, DataProtectionScope.CurrentUser)));
				LastStoreError = s == null ? "ذخیره‌گاه نشست Windscribe خوانا نیست؛ دست نخورد" : null;
				return s;
			}
		}
		catch (Exception e) { LastStoreError = "ذخیره‌گاه نشست Windscribe خوانا نیست (" + e.GetType().Name + ")؛ دست نخورد"; return null; }
	}
	/// <summary>False = the existing store is corrupt/unreadable and was left untouched (never overwritten).</summary>
	static bool Save(WindscribePlan.Stored s)
	{
		lock (fileLock)
		{
			Load();
			if (LastStoreError != null) return false;
			Directory.CreateDirectory(Dir);
			if (s == null) { try { File.Delete(SessionFile); } catch { } }
			else File.WriteAllBytes(SessionFile, ProtectedData.Protect(
				Encoding.UTF8.GetBytes(WindscribePlan.StoredText(s)), Entropy, DataProtectionScope.CurrentUser));
			return true;
		}
	}
	internal static bool SignedIn => Load() != null;
	internal static string Username => Load()?.Username;
	/// <summary>«حساب رایگان — … مانده» of the stored session, null when signed out.</summary>
	internal static string StatusLine
	{
		get
		{
			var s = Load(); if (s == null) return null;
			return WindscribePlan.QuotaText(new WindscribePlan.Session
			{ IsPremium = s.IsPremium, TrafficUsed = s.TrafficUsed, TrafficMax = s.TrafficMax });
		}
	}
	/// <summary>Forget the session locally (the configs stay; «حذف همهٔ کانفیگ‌ها» is the separate button).
	/// Explicit sign-out is also the recovery path for a corrupt store.</summary>
	internal static void SignOutLocal()
	{
		lock (fileLock)
		{
			try { File.Delete(SessionFile); } catch { }
			LastStoreError = null;
		}
	}

	static HttpClient Http() => new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = false })
	{ Timeout = TimeSpan.FromSeconds(30) };

	/// <summary>One API call. POST bodies are form-encoded; GET/DELETE carry the same pairs as the query
	/// (wsnet BaseRequest). Bearer = the session hash. Returns (status, body); throws on transport failure.
	/// Nothing about the request is logged here.</summary>
	static async Task<(int St, string Body)> SendAsync(HttpMethod method, string path, string form, string bearer, CancellationToken ct)
	{
		using var h = Http();
		string url = WindscribePlan.Api + path + (method == HttpMethod.Post ? "" : "?" + form);
		using var q = new HttpRequestMessage(method, url);
		q.Headers.TryAddWithoutValidation("Accept", "application/json");
		q.Headers.TryAddWithoutValidation("User-Agent", "RahVPN/" + MainForm.Version);
		if (bearer != null) q.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
		if (method == HttpMethod.Post)
			q.Content = new StringContent(form ?? "", Encoding.UTF8, "application/x-www-form-urlencoded");
		using var r = await h.SendAsync(q, ct);
		return ((int)r.StatusCode, await r.Content.ReadAsStringAsync());
	}
	static string NetError(Exception e) => "به Windscribe نرسیدیم (" + e.GetType().Name
		+ ")؛ اگر فیلتر است اول RahVPN را با روش دیگری مثل «خودکار» وصل کنید، بعد وارد شوید";

	/// <summary>POST AuthToken/login: the secure token + ASCII captcha for this username (WindscribeForms
	/// shows the art and takes the solution). (token, null) or (null, Persian error).</summary>
	internal static async Task<(WindscribePlan.AuthToken Token, string Error)> AuthTokenAsync(string username, CancellationToken ct)
	{
		try
		{
			var (st, body) = await SendAsync(HttpMethod.Post, "AuthToken/login", WindscribePlan.AuthTokenForm(username), null, ct);
			var t = WindscribePlan.ParseAuthToken(body);
			if (t.Error != 0) return (null, WindscribePlan.ErrorText(t.Error, body));
			if (!t.Ok) return (null, "Windscribe توکن ورود نداد (HTTP " + st + ")");
			if (t.SliderCaptcha) return (null, "Windscribe کپچای تصویری خواست که داخل راه نشان داده نمی‌شود؛ کمی بعد دوباره تلاش کنید");
			return (t, null);
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { return (null, NetError(e)); }
	}

	/// <summary>
	/// Sign in (POST Session) and fetch everything the method needs. The password arrives here, goes into the
	/// one login form and is not kept. Null = signed in and configs stored; otherwise a Persian error line.
	/// </summary>
	internal static async Task<string> LoginAndFetchAsync(string username, string password, string code2fa,
		string secureToken, string captchaSolution, IProgress<string> log, CancellationToken ct)
	{
		try
		{
			log?.Report("Windscribe: ورود به حساب…");
			var (st, body) = await SendAsync(HttpMethod.Post, "Session",
				WindscribePlan.LoginForm(username, password, code2fa, secureToken, captchaSolution), null, ct);
			password = null; // dropped as soon as the one login request is sent
			var sess = WindscribePlan.ParseSession(body);
			if (sess.Error != 0) return WindscribePlan.ErrorText(sess.Error, body);
			if (!sess.Ok || string.IsNullOrEmpty(sess.AuthHash)) return "ورود Windscribe کامل نشد (HTTP " + st + ")؛ دوباره تلاش کنید";
			var old = Load();
			bool sameUser = old != null && string.Equals(old.Username, sess.Username, StringComparison.OrdinalIgnoreCase);
			var stored = new WindscribePlan.Stored
			{
				AuthHash = sess.AuthHash, Username = sess.Username,
				DeviceId = sameUser && old.DeviceId.Length > 0 ? old.DeviceId : Guid.NewGuid().ToString(),
				WgPrivateKey = sameUser ? old.WgPrivateKey : "", WgPublicKey = sameUser ? old.WgPublicKey : "",
				IsPremium = sess.IsPremium, TrafficUsed = sess.TrafficUsed, TrafficMax = sess.TrafficMax,
			};
			if (!WgConfig.IsKey(stored.WgPrivateKey) || !WgConfig.IsKey(stored.WgPublicKey))
				(stored.WgPrivateKey, stored.WgPublicKey) = GhostPlan.NewKeyPair(); // X25519 on this device; private key never leaves it
			if (!Save(stored)) return LastStoreError + " — اول «خروج از حساب Windscribe» را بزنید تا ذخیره‌گاه خراب پاک شود، بعد دوباره وارد شوید";
			log?.Report("Windscribe: وارد شدید (" + stored.Username + " — " + WindscribePlan.QuotaText(sess) + ")؛ رمز ذخیره نشد، فقط نشست رمزگذاری‌شده ماند");
			return await FetchAllAsync(log, ct);
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { return NetError(e); }
	}

	/// <summary>
	/// With the stored session: GET Session (status/quota, a rotated hash is kept), Inventory/locations +
	/// Inventory/servers, PortMap, WgConfigs/init (1313 → once more with force_init=1), then WireGuard configs
	/// into WgStore and OpenVPN configs (ServerCredentials + ServerConfigs) into WgStore.AddOvpn.
	/// Null = configs stored; a dead session (701) signs out locally and says so.
	/// </summary>
	internal static async Task<string> FetchAllAsync(IProgress<string> log, CancellationToken ct)
	{
		var stored = Load();
		if (stored == null) return LastStoreError ?? "اول وارد حساب Windscribe شوید";
		try
		{
			var (sst, sbody) = await SendAsync(HttpMethod.Get, "Session", WindscribePlan.Form(), stored.AuthHash, ct);
			var sess = WindscribePlan.ParseSession(sbody);
			if (sess.Error == 701) { SignOutLocal(); return WindscribePlan.ErrorText(701); }
			if (sess.Ok)
			{
				stored.IsPremium = sess.IsPremium; stored.TrafficUsed = sess.TrafficUsed; stored.TrafficMax = sess.TrafficMax;
				if (!string.IsNullOrEmpty(sess.AuthHash)) stored.AuthHash = sess.AuthHash;
				Save(stored);
				log?.Report("Windscribe: " + WindscribePlan.QuotaText(sess));
			}
			else log?.Report("Windscribe: وضعیت حساب خوانده نشد (HTTP " + sst + ")؛ با اطلاعات قبلی ادامه می‌دهم");

			var (_, locBody) = await SendAsync(HttpMethod.Get, "Inventory/locations", WindscribePlan.Form(), stored.AuthHash, ct);
			var (_, srvBody) = await SendAsync(HttpMethod.Get, "Inventory/servers", WindscribePlan.Form(("backup", "0")), stored.AuthHash, ct);
			var locations = WindscribePlan.ParseLocations(locBody);
			var servers = WindscribePlan.ParseServers(srvBody);
			var picks = WindscribePlan.Picks(locations, servers, stored.IsPremium);
			if (picks.Count == 0)
				return "فهرست سرورهای Windscribe برای این حساب خالی آمد (مکان: " + locations.Count + "، سرور: " + servers.Count + ")؛ کمی بعد «تازه‌کردن کانفیگ‌ها» را بزنید";
			log?.Report("Windscribe: " + locations.Count + " مکان و " + servers.Count + " سرور؛ " + picks.Count + " مرکز داده برای این حساب قابل استفاده است");

			var (_, pmBody) = await SendAsync(HttpMethod.Get, "PortMap",
				WindscribePlan.Form(("version", WindscribePlan.PortMapVersion.ToString())), stored.AuthHash, ct);
			var portMap = WindscribePlan.ParsePortMap(pmBody);

			var (_, initBody) = await SendAsync(HttpMethod.Post, "WgConfigs/init",
				WindscribePlan.WgInitForm(stored.WgPublicKey, stored.DeviceId, false), stored.AuthHash, ct);
			var init = WindscribePlan.ParseWgInit(initBody);
			if (init.Error == 1313)
			{
				log?.Report("Windscribe: جای کلیدهای WireGuard پر است؛ قدیمی‌ترین کلید حذف و دوباره تلاش می‌شود");
				(_, initBody) = await SendAsync(HttpMethod.Post, "WgConfigs/init",
					WindscribePlan.WgInitForm(stored.WgPublicKey, stored.DeviceId, true), stored.AuthHash, ct);
				init = WindscribePlan.ParseWgInit(initBody);
			}
			if (init.Error == 701) { SignOutLocal(); return WindscribePlan.ErrorText(701); }
			if (!init.Ok) return "ثبت کلید WireGuard در Windscribe نشد: " + WindscribePlan.ErrorText(init.Error, initBody);

			long now = WgStore.Now;
			var wg = WindscribePlan.WgImports(picks, init, stored.WgPrivateKey, stored.WgPublicKey, portMap, now);
			if (wg.Count == 0) return "از سرورهای Windscribe کانفیگ WireGuard معتبری ساخته نشد؛ کمی بعد دوباره تلاش کنید";
			int total = WgStore.ReplaceNamed(WgConfig.Source.Windscribe, WindscribePlan.ApiNamePrefix, wg);
			if (total < 0) return "ذخیره‌گاه کانفیگ Windscribe خوانا نیست و دست نخورد؛ اول «حذف همهٔ کانفیگ‌ها» را بزنید، بعد دوباره وارد شوید";
			log?.Report("Windscribe: " + wg.Count + " کانفیگ WireGuard گرفته و ذخیره شد (مجموع آماده: " + total + ")؛ «اتصال» را بزنید");

			// OpenVPN side: credentials + template → .ovpn configs beside the WireGuard ones. A failure here
			// never undoes the WireGuard success above; it is said plainly in the log.
			try
			{
				var (_, credBody) = await SendAsync(HttpMethod.Get, "ServerCredentials",
					WindscribePlan.Form(("type", "openvpn")), stored.AuthHash, ct);
				var (ovpnUser, ovpnPass) = WindscribePlan.ParseServerCredentials(credBody);
				var (_, cfgBody) = await SendAsync(HttpMethod.Get, "ServerConfigs",
					WindscribePlan.Form(("ovpn_version", WindscribePlan.OvpnVersion)), stored.AuthHash, ct);
				string template = WindscribePlan.ParseServerConfigs(cfgBody);
				if (ovpnUser == null || template == null)
				{
					log?.Report("Windscribe: کانفیگ OpenVPN گرفته نشد (اعتبارنامه یا قالب نیامد)؛ کانفیگ‌های WireGuard آماده‌اند");
					return null;
				}
				int ovpnTotal = 0, ovpnAdded = 0;
				foreach (var imp in WindscribePlan.OvpnImports(picks, template, portMap, ovpnUser, ovpnPass, now))
				{
					int n = WgStore.AddOvpn(WgConfig.Source.Windscribe, imp);
					if (n > 0) { ovpnTotal = n; ovpnAdded++; }
				}
				log?.Report(ovpnAdded > 0
					? "Windscribe: " + ovpnAdded + " کانفیگ OpenVPN هم ذخیره شد (مجموع OpenVPN: " + ovpnTotal + ")؛ اتصال OpenVPN با برنامهٔ رسمی OpenVPN است"
					: "Windscribe: کانفیگ OpenVPN معتبری ساخته نشد؛ کانفیگ‌های WireGuard آماده‌اند");
			}
			catch (Exception e) when (!(e is OperationCanceledException))
			{ log?.Report("Windscribe: گرفتن کانفیگ OpenVPN نشد (" + e.GetType().Name + ")؛ کانفیگ‌های WireGuard آماده‌اند"); }
			return null;
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { return NetError(e); }
	}

	/// <summary>DELETE Session (best effort) + forget the stored session. Configs stay until deleted separately.</summary>
	internal static async Task SignOutAsync(IProgress<string> log, CancellationToken ct)
	{
		var stored = Load();
		if (stored != null)
		{
			try { await SendAsync(HttpMethod.Delete, "Session", WindscribePlan.Form(), stored.AuthHash, ct); }
			catch (Exception e) when (!(e is OperationCanceledException)) { log?.Report("Windscribe: بستن نشست روی سرور نشد (" + e.GetType().Name + ")؛ نشست محلی پاک شد"); }
		}
		SignOutLocal();
	}
}
