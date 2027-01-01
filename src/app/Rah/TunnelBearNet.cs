using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>TunnelBear network: login check against its client API, official OpenVPN bundle
/// fetched at runtime and turned into stored OpenVPN imports (DPAPI via WgStore). The account
/// password lives only in this process's memory (session), never on disk or in logs; the
/// built configs contain it as OpenVPN auth, so they are stored only in the encrypted store
/// and cleared on sign-out.</summary>
internal static class TunnelBearNet
{
	static string _email; // session only
	internal static string Email => _email;
	internal static bool SignedIn => !string.IsNullOrEmpty(_email)
		&& WgStore.OvpnCount(WgConfig.Source.TunnelBear) > 0;

	static HttpClient Client() => new HttpClient(new HttpClientHandler { UseProxy = false })
	{ Timeout = TimeSpan.FromSeconds(30) };

	internal static async Task<(bool Ok, string Message)> LoginAndFetchAsync(
		string email, string password, IProgress<string> log, CancellationToken ct)
	{
		if (!TunnelBearPlan.ValidEmail(email)) return (false, "ایمیل TunnelBear را درست وارد کنید");
		try
		{
			using var http = Client();
			using var body = new StringContent(TunnelBearPlan.LoginBody(email, password), Encoding.UTF8, "application/json");
			using var resp = await http.PostAsync(TunnelBearPlan.TokenUrl, body, ct);
			string text = await resp.Content.ReadAsStringAsync();
			if (!resp.IsSuccessStatusCode || TunnelBearPlan.ParseToken(text) == null)
				return (false, TunnelBearPlan.ErrorText((int)resp.StatusCode));
			log?.Report("TunnelBear: ورود درست بود؛ فهرست سرورها گرفته می‌شود…");
			byte[] zip = await http.GetByteArrayAsync(TunnelBearPlan.BundleUrl);
			var imports = ParseBundle(zip, email, password);
			if (imports.Count == 0) return (false, "فهرست سرور TunnelBear خوانده نشد؛ دوباره تلاش کنید");
			WgStore.ReplaceOvpnImports(WgConfig.Source.TunnelBear, imports);
			_email = email.Trim();
			return (true, "TunnelBear آماده است: " + imports.Count + " سرور. " + TunnelBearPlan.IranNote);
		}
		catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException)
		{
			return (false, "به TunnelBear نرسیدیم؛ اگر از ایران وصلید اول با یک روش دیگر وصل شوید و دوباره بزنید");
		}
	}

	internal static List<WgConfig.Import> ParseBundle(byte[] zip, string email, string password)
	{
		var list = new List<WgConfig.Import>();
		string ca = null, cert = null, key = null;
		var ovpns = new List<(string Name, string Text)>();
		using var ms = new MemoryStream(zip);
		using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
		foreach (var entry in archive.Entries)
		{
			if (entry.Length == 0 || entry.Length > 1024 * 1024) continue;
			using var reader = new StreamReader(entry.Open());
			string text = reader.ReadToEnd();
			string name = entry.Name.ToLowerInvariant();
			if (name.Contains("cacertificate")) ca = text;
			else if (name.Contains("usercertificate")) cert = text;
			else if (name.Contains("privatekey")) key = text;
			else if (name.EndsWith(".ovpn")) ovpns.Add((entry.Name, text));
		}
		foreach (var (name, text) in ovpns)
		{
			string built = TunnelBearPlan.BuildOvpn(text, ca, cert, key, email, password);
			if (built != null)
				list.Add(new WgConfig.Import(built, "tunnelbear-" + TunnelBearPlan.RelayName(name), "", DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
		}
		return list;
	}

	internal static void SignOut()
	{
		_email = null;
		WgStore.ReplaceOvpnImports(WgConfig.Source.TunnelBear, new List<WgConfig.Import>());
	}
}
