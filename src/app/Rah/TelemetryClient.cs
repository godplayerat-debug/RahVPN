using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.11.7: Windows side of the telemetry queue (Telemetry.cs): offline queue file, device facts, batched POST to
/// {worker}/api/v2/events. Context (engine, mode, exit country) is set by MainForm. Nothing here is shown in the UI.
/// </summary>
internal static class TelClient
{
	internal static readonly TelQueue Q = new();
	static string QueueFile => Path.Combine(Paths.Root, "telemetry-queue.txt");
	static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
	static int sending, inited;

	/// <summary>Current connection context (MainForm keeps it up to date).</summary>
	internal static volatile string Engine, Mode, Country;

	static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

	internal static void Init()
	{
		if (Interlocked.Exchange(ref inited, 1) != 0) return;
		try { if (File.Exists(QueueFile)) Q.Load(File.ReadAllText(QueueFile, Encoding.UTF8), Now); } catch { }
		Q.FlushSoon(); // whatever the last run left (e.g. a crash) goes out first
	}

	internal static void Report(string code, string detail = null, long durMs = -1, long value = -1, string engine = null)
	{
		if (string.IsNullOrEmpty(code) || code == Err.Cancelled) return;
		try
		{
			Q.Add(new TelEvent { Code = code, Detail = detail, DurMs = durMs, Value = value, Engine = engine ?? Engine, Mode = Mode, Country = Country }, Now);
			Save();
		}
		catch { }
	}

	/// <summary>Unhandled exception: written to the queue file synchronously (the process is about to die); sent at the next start.</summary>
	internal static void CrashSync(Exception ex)
	{
		try { Report(Err.Crash, ExceptionText(ex)); } catch { }
	}

	/// <summary>Exception type + the first frame of our own code (no messages: they can hold paths or host names; Sanitize runs anyway).</summary>
	internal static string ExceptionText(Exception ex)
	{
		if (ex == null) return "unknown";
		var inner = ex; while (inner.InnerException != null && inner is AggregateException or System.Reflection.TargetInvocationException) inner = inner.InnerException;
		string frame = (inner.StackTrace ?? "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Contains("Rah.")) ?? "";
		int i = frame.IndexOf(" in ", StringComparison.Ordinal); if (i > 0) frame = frame.Substring(0, i); // no source paths
		return (inner.GetType().Name + " " + frame).Trim();
	}

	static readonly object fileLock = new();
	static void Save()
	{
		lock (fileLock)
		{
			try { Directory.CreateDirectory(Paths.Root); File.WriteAllText(QueueFile, Q.Save(), Encoding.UTF8); } catch { }
		}
	}

	/// <summary>Called every minute and at start: sends one batch when the queue is due.</summary>
	internal static async Task TickAsync(string worker)
	{
		if (string.IsNullOrEmpty(worker) || !worker.StartsWith("https://")) return;
		long now = Now;
		if (!Q.Due(now) || Interlocked.Exchange(ref sending, 1) != 0) return;
		try
		{
			var batch = Q.TakeBatch(now);
			if (batch == null) return;
			bool ok = false;
			try
			{
				string body = Telemetry.Json(Meta(), batch, now);
				using var req = new HttpRequestMessage(HttpMethod.Post, worker.TrimEnd('/') + "/api/v2/events") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
				req.Headers.UserAgent.ParseAdd("RahVPN/" + MainForm.Version);
				using var r = await http.SendAsync(req);
				// 2xx = stored; 400 = the worker will never take this batch (do not retry forever)
				ok = r.IsSuccessStatusCode || (int)r.StatusCode == 400;
			}
			catch { }
			Q.Done(ok, Now);
			Save();
		}
		finally { Interlocked.Exchange(ref sending, 0); }
	}

	static TelMeta meta;
	internal static TelMeta Meta()
	{
		var m = meta ??= new TelMeta
		{
			InstallId = Remote.ClientId(),
			Build = BuildId.For(MainForm.Version, BuildId.Windows),
			Platform = "windows",
			Os = "Windows",
			OsVersion = OsVersion(),
			Arch = Program.OsIsArm64() ? "arm64" : Environment.Is64BitOperatingSystem ? "x64" : "x86",
		};
		m.Net = NetType();
		return m;
	}

	/// <summary>"10.0.22631.4602" (build + UBR from the registry; Environment.OSVersion lacks the update revision).</summary>
	static string OsVersion()
	{
		try
		{
			using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
			string build = k?.GetValue("CurrentBuildNumber") as string; object ubr = k?.GetValue("UBR");
			if (!string.IsNullOrEmpty(build)) return $"10.0.{build}" + (ubr is int u ? "." + u : "");
		}
		catch { }
		return Environment.OSVersion.Version.ToString();
	}

	/// <summary>wifi | ethernet | cellular | other | none — type of the physical uplink (our TUN and virtual adapters skipped).</summary>
	internal static string NetType()
	{
		try
		{
			var up = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up
				&& n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel
				&& !n.Description.StartsWith("Wintun", StringComparison.OrdinalIgnoreCase) && !n.Name.StartsWith("RahVPN", StringComparison.OrdinalIgnoreCase)
				&& n.GetIPProperties().GatewayAddresses.Count > 0).ToList();
			if (up.Count == 0) return "none";
			var t = up[0].NetworkInterfaceType;
			return t == NetworkInterfaceType.Wireless80211 ? "wifi"
				: t == NetworkInterfaceType.Ethernet || t == NetworkInterfaceType.GigabitEthernet || t == NetworkInterfaceType.FastEthernetT ? "ethernet"
				: t == NetworkInterfaceType.Wwanpp || t == NetworkInterfaceType.Wwanpp2 || t == NetworkInterfaceType.Ppp ? "cellular" : "other";
		}
		catch { return "other"; }
	}

	/// <summary>E314: a name lookup through the tunnel (system resolver → TUN) within 3 s.</summary>
	internal static async Task<bool> DnsWorksAsync()
	{
		try
		{
			var t = System.Net.Dns.GetHostAddressesAsync("www.gstatic.com");
			return await Task.WhenAny(t, Task.Delay(3000)) == t && t.Status == TaskStatus.RanToCompletion && t.Result.Length > 0;
		}
		catch { return false; }
	}
}
