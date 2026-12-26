using System;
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
}
