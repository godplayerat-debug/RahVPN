using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.11.7: Windows in-app update — IO/network side of UpdatePlan.cs. Flow: CheckAsync (GitHub releases list of the RahVPN repo,
/// newest windows-vX.Y.Z newer than this build) → the banner offers it → user confirms with the changelog → disconnect →
/// DownloadAndStageAsync (%LOCALAPPDATA%\RahVPN\update: zip, sha256 + size against the release digest / SHA256SUMS, safe unzip,
/// new VPN-Engine-v8.exe FileVersion = target, every exe runnable on this CPU) → StartHelper (.cmd waits for our PID, backup,
/// copy, relaunch, result file) → the app closes. Next start: ReportLastResult → E605 when it did not land.
/// Errors: E601 check, E602 no build for this CPU, E603 download, E604 verification, E605 install. Nothing here runs without a click.
/// </summary>
internal static class UpdateClient
{
	const string ReleasesApi = "https://api.github.com/repos/godplayerat-debug/RahVPN/releases?per_page=30";
	static string Dir => Path.Combine(Paths.Root, "update");
	static string ResultFile => Path.Combine(Dir, "result.txt");
	static readonly HttpClient http = MakeClient();
	static HttpClient MakeClient()
	{
		System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
		var h = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
		h.DefaultRequestHeaders.UserAgent.ParseAdd("RahVPN/" + MainForm.Version);
		return h;
	}

	/// <summary>The real Windows CPU (an x64 app on ARM64 sees Arm64 here); "x86" on 32-bit Windows.</summary>
	internal static string OsArch => System.Runtime.InteropServices.RuntimeInformation.OSArchitecture switch
	{
		System.Runtime.InteropServices.Architecture.Arm64 => "arm64",
		System.Runtime.InteropServices.Architecture.X64 => "x64",
		_ => "x86",
	};

	internal sealed class Offer { internal UpdatePlan.Release Release; internal UpdatePlan.Pick Pick; internal string Problem, Code; }

	/// <summary>Newest Windows release newer than this build, with the asset for this CPU. null = nothing newer.
	/// Offer with Code E602 = newer release without a build for this CPU; E601 = the check failed (reported, offer is null).</summary>
	internal static async Task<Offer> CheckAsync()
	{
		string json;
		try
		{
			using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
			using var req = new HttpRequestMessage(HttpMethod.Get, ReleasesApi);
			req.Headers.Accept.ParseAdd("application/vnd.github+json");
			using var res = await http.SendAsync(req, cts.Token);
			json = await res.Content.ReadAsStringAsync();
			if (!res.IsSuccessStatusCode) throw new HttpRequestException("HTTP " + (int)res.StatusCode);
		}
		catch (Exception e) { Report(TelCodes.UpdateCheck, e.GetType().Name + ": " + e.Message); return null; }
		var r = UpdatePlan.Newest(UpdatePlan.ParseReleases(json), UpdatePlan.WindowsTagPrefix, MainForm.Version);
		if (r == null) return null;
		var pick = UpdatePlan.PickWindows(r, OsArch);
		if (pick == null) { Report(TelCodes.UpdateNoAsset, OsArch + " " + r.Version); return new Offer { Release = r, Code = TelCodes.UpdateNoAsset, Problem = "no build for " + OsArch }; }
		return new Offer { Release = r, Pick = pick };
	}

	/// <summary>Downloads, verifies and unpacks the update; returns the folder with the new app, or null after reporting E603/E604.</summary>
	internal static async Task<string> DownloadAndStageAsync(Offer o, IProgress<int> progress, CancellationToken ct)
	{
		var a = o.Pick.Asset;
		try { if (Directory.Exists(Dir)) foreach (var d in new[] { "new", "unzip" }) { var p = Path.Combine(Dir, d); if (Directory.Exists(p)) Directory.Delete(p, true); } } catch { }
		Directory.CreateDirectory(Dir);
		if (a.Size <= 0 || a.Size > UpdatePlan.MaxZipBytes) { Report(TelCodes.UpdateVerify, "size " + a.Size); return null; }
		// expected hash: GitHub digest and/or SHA256SUMS-Windows.txt
		string sums = null; var sa = UpdatePlan.SumsAsset(o.Release, "Windows");
		if (sa != null) try { using var c = new CancellationTokenSource(TimeSpan.FromSeconds(30)); sums = await (await http.GetAsync(sa.Url, c.Token)).Content.ReadAsStringAsync(); } catch { }
		string expected = UpdatePlan.ExpectedSha(a.Sha256, UpdatePlan.FromSums(sums, a.Name), out var why);
		if (expected == null) { Report(TelCodes.UpdateVerify, why); return null; }
		string zip = Path.Combine(Dir, a.Name);
		string actual; long got;
		try
		{
			// resumable: an interrupted download continues from the bytes already on disk (unstable lines)
			for (int attempt = 0; ; attempt++)
			{
				if (attempt > 25) throw new IOException("incomplete after 25 tries");
				long have = File.Exists(zip) ? new FileInfo(zip).Length : 0;
				if (have > a.Size) { File.Delete(zip); have = 0; }
				if (have == a.Size) break;
				try
				{
					using var req = new HttpRequestMessage(HttpMethod.Get, a.Url);
					if (have > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
					using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
					if (have > 0 && res.StatusCode != System.Net.HttpStatusCode.PartialContent) have = 0; // server ignored Range
					res.EnsureSuccessStatusCode();
					using var src = await res.Content.ReadAsStreamAsync();
					using var dst = new FileStream(zip, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write);
					var buf = new byte[81920]; int n; long done = have;
					while ((n = await ReadWithTimeout(src, buf, ct)) > 0)
					{
						await dst.WriteAsync(buf, 0, n, ct); done += n;
						progress?.Report((int)(done * 100 / a.Size));
					}
				}
				catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
				catch (Exception) when (attempt < 20) { await Task.Delay(Math.Min(30, 2 + attempt * 3) * 1000, ct); }
			}
			got = new FileInfo(zip).Length;
			using (var s = File.OpenRead(zip)) using (var sha = SHA256.Create()) actual = string.Concat(sha.ComputeHash(s).Select(b => b.ToString("x2")));
		}
		catch (OperationCanceledException) { Report(TelCodes.UpdateDownload, "cancelled"); return null; }
		catch (Exception e) { Report(TelCodes.UpdateDownload, e.GetType().Name + ": " + e.Message); return null; }
		var bad = UpdatePlan.Verify(actual, got, expected, a.Size);
		if (bad != null) { try { File.Delete(zip); } catch { } Report(TelCodes.UpdateVerify, bad); return null; }
		try
		{
			string unzip = Path.Combine(Dir, "unzip");
			using (var z = ZipFile.OpenRead(zip))
			{
				string root = UpdatePlan.AppRoot(z.Entries.Select(e => e.FullName), o.Pick.Universal, o.Pick.Arch);
				if (root == null) { Report(TelCodes.UpdateVerify, "zip layout"); return null; }
				string full = Path.GetFullPath(unzip) + Path.DirectorySeparatorChar;
				foreach (var e in z.Entries)
				{
					string n = e.FullName.Replace('\\', '/');
					if (!n.StartsWith(root, StringComparison.Ordinal) || n.EndsWith("/")) continue;
					string target = Path.GetFullPath(Path.Combine(unzip, n.Substring(root.Length)));
					if (!target.StartsWith(full, StringComparison.OrdinalIgnoreCase)) { Report(TelCodes.UpdateVerify, "zip path"); return null; }
					Directory.CreateDirectory(Path.GetDirectoryName(target));
					e.ExtractToFile(target, true);
				}
			}
			string exe = Path.Combine(unzip, UpdatePlan.ExeName);
			string fv = File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).ProductVersion : null;
			if (fv == null || UpdatePlan.Compare(fv, o.Release.Version) != 0) { Report(TelCodes.UpdateVerify, "exe version " + (fv ?? "missing") + " != " + o.Release.Version); return null; }
			foreach (var f in Directory.GetFiles(unzip, "*.exe", SearchOption.AllDirectories))
			{
				byte[] head = new byte[4096]; int n;
				using (var s = File.OpenRead(f)) n = s.Read(head, 0, head.Length);
				if (!UpdatePlan.Runs(UpdatePlan.PeMachine(head), OsArch)) { Report(TelCodes.UpdateVerify, "exe for wrong CPU: " + Path.GetFileName(f)); return null; }
			}
			return unzip;
		}
		catch (Exception e) { Report(TelCodes.UpdateVerify, "unzip " + e.GetType().Name); return null; }
	}

	static async Task<int> ReadWithTimeout(Stream s, byte[] buf, CancellationToken ct)
	{
		using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
		stall.CancelAfter(TimeSpan.FromSeconds(60)); // no byte for 60 s → retry with Range
		try { return await s.ReadAsync(buf, 0, buf.Length, stall.Token); }
		catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("stalled"); }
	}

	/// <summary>Writes and starts the helper; the caller then closes the app. false = could not start it (E605 reported).</summary>
	internal static bool StartHelper(string newDir, string version)
	{
		try
		{
			string app = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
			try { File.Delete(ResultFile); } catch { }
			string cmd = Path.Combine(Dir, "apply-update.cmd");
			File.WriteAllText(cmd, UpdatePlan.HelperScript(Process.GetCurrentProcess().Id, app, newDir, Path.Combine(Dir, "backup"), ResultFile, version), Encoding.ASCII);
			File.WriteAllText(Path.Combine(Dir, "pending.txt"), version);
			Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Dir });
			return true;
		}
		catch (Exception e) { try { File.Delete(Path.Combine(Dir, "pending.txt")); } catch { } Report(TelCodes.UpdateInstall, "helper " + e.GetType().Name); return false; }
	}

	/// <summary>App start: what the last update attempt left (E605 when it did not land). Returns a short Persian line for the log, or null.</summary>
	internal static string ReportLastResult()
	{
		try
		{
			string pending = Path.Combine(Dir, "pending.txt");
			if (!File.Exists(pending)) return null;
			string res = File.Exists(ResultFile) ? File.ReadAllText(ResultFile) : "fail no-result";
			File.Delete(pending);
			string bad = UpdatePlan.ResultProblem(res, MainForm.Version);
			if (bad == null) return "به‌روزرسانی به " + MainForm.Version + " انجام شد";
			Report(TelCodes.UpdateInstall, bad);
			return "به‌روزرسانی نصب نشد؛ نسخهٔ قبلی برگردانده شد";
		}
		catch { return null; }
	}

	static void Report(string code, string detail) { try { TelClient.Report(code, detail); } catch { } }
}
