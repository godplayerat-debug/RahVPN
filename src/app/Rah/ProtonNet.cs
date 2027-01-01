using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// Proton network/disk side (ProtonPlan is pure). Password only in the SRP computation, never sent/stored/
/// logged. Session tokens + Ed25519 seed DPAPI-protected in id\proton\session.bin. Fetch: logicals →
/// certificate registration → configs into WgStore (replacing only proton-api- ones, downloads kept).
/// </summary>
internal static class ProtonNet
{
	internal static string Dir => Path.Combine(Paths.Root, "id", "proton");
	static string SessionFile => Path.Combine(Dir, "session.bin");
	static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RahVPN-proton-0.13.0");
	static readonly object fileLock = new object();
	internal static string LastStoreError;

	static ProtonPlan.Stored Load()
	{
		try
		{
			lock (fileLock)
			{
				if (!File.Exists(SessionFile)) { LastStoreError = null; return null; }
				var s = ProtonPlan.ParseStored(Encoding.UTF8.GetString(
					ProtectedData.Unprotect(File.ReadAllBytes(SessionFile), Entropy, DataProtectionScope.CurrentUser)));
				LastStoreError = s == null ? "ذخیره‌گاه نشست Proton خوانا نیست؛ دست نخورد" : null;
				return s;
			}
		}
		catch (Exception e) { LastStoreError = "ذخیره‌گاه نشست Proton خوانا نیست (" + e.GetType().Name + ")؛ دست نخورد"; return null; }
	}
	static bool Save(ProtonPlan.Stored s)
	{
		lock (fileLock)
		{
			Load(); if (LastStoreError != null) return false;
			Directory.CreateDirectory(Dir);
			if (s == null) { try { File.Delete(SessionFile); } catch { } }
			else File.WriteAllBytes(SessionFile, ProtectedData.Protect(
				Encoding.UTF8.GetBytes(ProtonPlan.StoredText(s)), Entropy, DataProtectionScope.CurrentUser));
			return true;
		}
	}
	internal static bool SignedIn => Load() != null;
	internal static string Username => Load()?.Username;
	internal static void SignOutLocal()
	{
		lock (fileLock) { try { File.Delete(SessionFile); } catch { } LastStoreError = null; }
	}

	static async Task<(int St, string Body)> SendAsync(HttpMethod method, string path, string json,
		ProtonPlan.Stored sess, CancellationToken ct)
	{
		using var h = new HttpClient(new HttpClientHandler { UseProxy = false, UseCookies = false })
		{ Timeout = TimeSpan.FromSeconds(30) };
		using var q = new HttpRequestMessage(method, ProtonPlan.Api + path);
		q.Headers.TryAddWithoutValidation("Accept", "application/vnd.protonmail.v1+json");
		q.Headers.TryAddWithoutValidation("x-pm-appversion", ProtonPlan.AppVersion);
		q.Headers.TryAddWithoutValidation("User-Agent", ProtonPlan.UserAgent);
		if (sess != null)
		{
			q.Headers.TryAddWithoutValidation("Authorization", "Bearer " + sess.AccessToken);
			q.Headers.TryAddWithoutValidation("x-pm-uid", sess.Uid);
		}
		if (json != null) q.Content = new StringContent(json, Encoding.UTF8, "application/json");
		using var r = await h.SendAsync(q, ct);
		return ((int)r.StatusCode, await r.Content.ReadAsStringAsync());
	}
	static string NetError(Exception e) => "به Proton نرسیدیم (" + e.GetType().Name +
		")؛ اگر فیلتر است اول RahVPN را با روش دیگری مثل «خودکار» وصل کنید، بعد وارد شوید";

	/// <summary>SRP login (+TOTP when given) then fetch servers. Null = ready; else Persian error.</summary>
	internal static async Task<string> LoginAndFetchAsync(string username, string password, string code2fa,
		IProgress<string> log, CancellationToken ct)
	{
		try
		{
			log?.Report("Proton: ورود به حساب…");
			var (_, infoBody) = await SendAsync(HttpMethod.Post, "/core/v4/auth/info",
				ProtonPlan.AuthInfoBody(username), null, ct);
			var info = ProtonPlan.ParseAuthInfo(infoBody, username);
			if (!info.Ok) return ProtonPlan.ErrorText(info.Error != 0 ? info.Error : ProtonPlan.Code(infoBody), infoBody);
			var proofs = ProtonPlan.GenerateProofs(info, password);
			password = null;
			if (proofs == null) return "ورود Proton کامل نشد؛ دوباره تلاش کنید";
			var (_, authBody) = await SendAsync(HttpMethod.Post, "/core/v4/auth",
				ProtonPlan.AuthBody(info.Username, proofs.ClientEphemeral, proofs.ClientProof, info.SrpSession), null, ct);
			var sess = ProtonPlan.ParseSession(authBody);
			if (!sess.Ok) return ProtonPlan.ErrorText(sess.Error != 0 ? sess.Error : ProtonPlan.Code(authBody), authBody);
			if (sess.ServerProof != null && sess.ServerProof != proofs.ExpectedServerProof)
				return "پاسخ سرور Proton معتبر نبود؛ ورود متوقف شد";
			var stored = new ProtonPlan.Stored
			{
				Username = info.Username, Uid = sess.Uid, AccessToken = sess.AccessToken,
				RefreshToken = sess.RefreshToken ?? "", EdSeed = Load()?.EdSeed ?? "",
			};
			if (sess.NeedTwoFa || sess.NeedFido)
			{
				if (string.IsNullOrWhiteSpace(code2fa))
					return sess.NeedFido && !sess.NeedTwoFa
						? "حساب Proton کلید امنیتی (FIDO2) می‌خواهد که در راه پشتیبانی نمی‌شود"
						: "کد دومرحله‌ای Proton را هم وارد کنید";
				var (_, tfBody) = await SendAsync(HttpMethod.Post, "/core/v4/auth/2fa",
					ProtonPlan.TwoFaBody(code2fa), stored, ct);
				int code = ProtonPlan.Code(tfBody);
				if (code != 0 && code != 1000) return "کد دومرحله‌ای Proton درست نبود (" + code + ")";
			}
			if (stored.EdSeed.Length == 0) stored.EdSeed = Convert.ToBase64String(ProtonPlan.RandomBytes(32));
			if (!Save(stored)) return LastStoreError + " — اول «خروج از حساب Proton» را بزنید، بعد دوباره وارد شوید";
			log?.Report("Proton: وارد شدید (" + stored.Username + ")؛ رمز ذخیره نشد، فقط نشست رمزگذاری‌شده ماند");
			return await FetchAllAsync(log, ct);
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { return NetError(e); }
	}

	static async Task<bool> RefreshAsync(ProtonPlan.Stored stored, CancellationToken ct)
	{
		if (string.IsNullOrEmpty(stored.RefreshToken)) return false;
		try
		{
			var (_, body) = await SendAsync(HttpMethod.Post, "/auth/v4/refresh",
				ProtonPlan.RefreshBody(stored.RefreshToken), stored, ct);
			var sess = ProtonPlan.ParseSession(body);
			if (!sess.Ok) return false;
			stored.AccessToken = sess.AccessToken;
			if (!string.IsNullOrEmpty(sess.RefreshToken)) stored.RefreshToken = sess.RefreshToken;
			if (!string.IsNullOrEmpty(sess.Uid)) stored.Uid = sess.Uid;
			Save(stored); return true;
		}
		catch { return false; }
	}

	/// <summary>Logicals + certificate + configs. Null = ready.</summary>
	internal static async Task<string> FetchAllAsync(IProgress<string> log, CancellationToken ct)
	{
		var stored = Load();
		if (stored == null) return LastStoreError ?? "اول وارد حساب Proton شوید";
		try
		{
			var (st, body) = await SendAsync(HttpMethod.Get, "/vpn/v1/logicals", null, stored, ct);
			if (st == 401 && await RefreshAsync(stored, ct))
				(st, body) = await SendAsync(HttpMethod.Get, "/vpn/v1/logicals", null, stored, ct);
			int code = ProtonPlan.Code(body);
			if (code != 0 && code != 1000) return ProtonPlan.ErrorText(code, body);
			var logicals = ProtonPlan.ParseLogicals(body);
			// Account tier unknown without extra call: free servers first; if none, allow all tiers the
			// server list returned (Proton enforces entitlement at connect/certificate time).
			var picks = ProtonPlan.Picks(logicals, 0);
			if (picks.Count == 0) picks = ProtonPlan.Picks(logicals, 99);
			if (picks.Count == 0) return "فهرست سرورهای Proton برای این حساب خالی آمد؛ کمی بعد «تازه‌کردن سرورها» را بزنید";
			log?.Report("Proton: " + logicals.Count + " سرور، " + picks.Count + " سرور قابل استفاده");

			byte[] seed;
			try { seed = Convert.FromBase64String(stored.EdSeed); } catch { seed = ProtonPlan.RandomBytes(32); stored.EdSeed = Convert.ToBase64String(seed); }
			if (seed.Length != 32) { seed = ProtonPlan.RandomBytes(32); stored.EdSeed = Convert.ToBase64String(seed); }
			var (_, certBody) = await SendAsync(HttpMethod.Post, "/vpn/v1/certificate",
				ProtonPlan.CertificateBody(ProtonPlan.PublicKeyPem(seed), "RahVPN"), stored, ct);
			code = ProtonPlan.Code(certBody);
			if (code != 0 && code != 1000) return "ثبت کلید در Proton نشد: " + ProtonPlan.ErrorText(code, certBody);
			stored.CertExpiresAt = ProtonPlan.ParseCertExpiry(certBody);
			Save(stored);
			long now = WgStore.Now;
			var imports = ProtonPlan.Imports(picks, ProtonPlan.WgPrivateKey(seed), now, stored.CertExpiresAt);
			int total = WgStore.ReplaceNamed(WgConfig.Source.Proton, ProtonPlan.ApiNamePrefix, imports);
			if (total < 0) return "ذخیره‌گاه کانفیگ Proton خوانا نیست و دست نخورد؛ اول «حذف همهٔ کانفیگ‌ها» را بزنید، بعد دوباره وارد شوید";
			log?.Report("Proton: " + imports.Count + " سرور آماده شد (مجموع آماده: " + total + ")؛ «اتصال» را بزنید");
			return null;
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { return NetError(e); }
	}
}
