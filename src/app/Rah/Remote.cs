using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// ارتباط با گیت‌هاب و ورکر:
///  • هر ورود + هر ۱ ساعت: آخرین ریلیس گیت‌هاب + فایل دستورات (configs.json)
///  • هر ۱۰ دقیقه: heartbeat به ورکر (state = online | connected)
/// قالب configs.json:
/// { "workerUrl": "https://x.workers.dev", "latestVersion": "0.9.1", "minSupportedVersion": "0.9.0",
///   "deprecatedVersions": ["0.8.0"], "deprecatedMessage": "...", "downloadUrl": "https://...",
///   "announcement": { "id": "a1", "title": "...", "message": "...", "url": "https://..." },
///   "command": { "id": "c1", "action": "disconnect|reconnect|message", "message": "..." } }
/// </summary>
internal static class Remote
{
	internal const string Owner = "godplayerat-debug", Repo = "my-configs";
	internal const string DefaultWorker = "https://rahvpn-stats.godplayerat.workers.dev"; // اگر configs.json ورکر نداد
	static readonly string[] ManifestUrls =
	{
		$"https://raw.githubusercontent.com/{Owner}/{Repo}/main/configs.json",
		$"https://cdn.jsdelivr.net/gh/{Owner}/{Repo}@main/configs.json",
	};
	const string ReleaseApi = "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/latest";
	internal const string ReleasesPage = "https://github.com/" + Owner + "/" + Repo + "/releases/latest";

	static readonly HttpClient http = MakeClient();
	static HttpClient MakeClient()
	{
		System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
		var h = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
		h.DefaultRequestHeaders.UserAgent.ParseAdd("RahVPN/" + MainForm.Version);
		return h;
	}

	internal sealed class Info
	{
		internal string WorkerUrl, Latest, Download, DeprecatedMsg, Changelog;
		internal bool Deprecated;
		internal string AnnId, AnnTitle, AnnMsg, AnnUrl;
		internal string CmdId, CmdAction, CmdMsg;
	}

	internal static async Task<Info> CheckAsync()
	{
		var i = new Info();
		string m = null;
		foreach (var u in ManifestUrls)
		{
			try { m = await http.GetStringAsync(u + "?t=" + DateTime.UtcNow.Ticks); if (!string.IsNullOrWhiteSpace(m)) break; } catch { }
		}
		if (!string.IsNullOrWhiteSpace(m))
		{
			i.WorkerUrl = Str(m, "workerUrl");
			i.Latest = Str(m, "latestVersion");
			i.Download = Str(m, "downloadUrl");
			i.DeprecatedMsg = Str(m, "deprecatedMessage");
			string min = Str(m, "minSupportedVersion");
			i.Deprecated = (min != null && Cmp(MainForm.Version, min) < 0)
				|| Regex.Match(m, "\"deprecatedVersions\"\\s*:\\s*\\[([^\\]]*)\\]").Groups[1].Value.Contains("\"" + MainForm.Version + "\"");
			string ann = Obj(m, "announcement"), cmd = Obj(m, "command");
			if (ann != null) { i.AnnId = Str(ann, "id"); i.AnnTitle = Str(ann, "title"); i.AnnMsg = Str(ann, "message"); i.AnnUrl = Str(ann, "url"); }
			if (cmd != null) { i.CmdId = Str(cmd, "id"); i.CmdAction = Str(cmd, "action"); i.CmdMsg = Str(cmd, "message"); }
		}
		try
		{
			string r = await http.GetStringAsync(ReleaseApi);
			string tag = Str(r, "tag_name")?.TrimStart('v', 'V');
			if (tag != null && (i.Latest == null || Cmp(tag, i.Latest) > 0)) i.Latest = tag;
			i.Changelog = Str(r, "body");
			i.Download ??= Regex.Match(r, "\"browser_download_url\"\\s*:\\s*\"([^\"]+\\.zip)\"").Groups[1].Value is { Length: > 0 } z ? z : Str(r, "html_url");
		}
		catch { }
		i.Download ??= ReleasesPage;
		if (string.IsNullOrEmpty(i.WorkerUrl) && DefaultWorker.StartsWith("https://")) i.WorkerUrl = DefaultWorker;
		return i;
	}

	internal static bool IsNewer(string v) => v != null && Cmp(v, MainForm.Version) > 0;

	/// <summary>heartbeat هم‌قالب نسخه‌های قبلی: POST {worker}/api/v1/heartbeat</summary>
	internal static async Task HeartbeatAsync(string worker, bool connected, string protocol)
	{
		if (string.IsNullOrEmpty(worker) || !worker.StartsWith("https://")) return;
		string json = $"{{\"clientId\":\"{ClientId()}\",\"state\":\"{(connected ? "connected" : "online")}\",\"protocol\":\"{protocol ?? ""}\",\"version\":\"{MainForm.Version}\",\"sentAt\":{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}}}";
		try { using var r = await http.PostAsync(worker.TrimEnd('/') + "/api/v1/heartbeat", new StringContent(json, Encoding.UTF8, "application/json")); } catch { }
	}

	/// <summary>گزارش کد خطا به ورکر: POST {worker}/api/v1/errors (بدون IP یا اطلاعات شخصی؛ فقط کد، نسخه، روش و جزئیات کوتاه)</summary>
	internal static async Task ReportErrorAsync(string worker, string code, string detail, string mode, string method)
	{
		if (string.IsNullOrEmpty(worker) || !worker.StartsWith("https://")) return;
		static string E(string x) => (x ?? "").Replace("\\", "/").Replace("\"", "'").Replace("\r", " ").Replace("\n", " ");
		string d = E(detail); if (d.Length > 160) d = d.Substring(0, 160);
		string json = $"{{\"clientId\":\"{ClientId()}\",\"code\":\"{E(code)}\",\"detail\":\"{d}\",\"mode\":\"{E(mode)}\",\"method\":\"{E(method)}\",\"version\":\"{MainForm.Version}\",\"os\":\"{E(Environment.OSVersion.VersionString)}\",\"sentAt\":{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}}}";
		try { using var r = await http.PostAsync(worker.TrimEnd('/') + "/api/v1/errors", new StringContent(json, Encoding.UTF8, "application/json")); } catch { }
	}

	static string ClientId()
	{
		string f = Path.Combine(Paths.Root, "client-id");
		try { if (File.Exists(f)) return File.ReadAllText(f).Trim(); Directory.CreateDirectory(Paths.Root); string id = Guid.NewGuid().ToString("N"); File.WriteAllText(f, id); return id; }
		catch { return "unknown"; }
	}

	internal static int Cmp(string a, string b)
	{
		static int[] P(string s) => Regex.Matches(s ?? "", "\\d+").Cast<Match>().Take(4).Select(x => int.Parse(x.Value)).Concat(new int[4]).Take(4).ToArray();
		var x = P(a); var y = P(b);
		for (int k = 0; k < 4; k++) if (x[k] != y[k]) return x[k].CompareTo(y[k]);
		return 0;
	}

	static string Str(string json, string key)
	{
		var mt = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"");
		return mt.Success ? Regex.Unescape(mt.Groups[1].Value) : null;
	}
	static string Obj(string json, string key)
	{
		var mt = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\\{([^{}]*)\\}");
		return mt.Success ? mt.Groups[1].Value : null;
	}
}
