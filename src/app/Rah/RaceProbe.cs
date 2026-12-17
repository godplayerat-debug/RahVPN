using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.11.4-test: سنجش‌های مسابقه از داخل SOCKS هر روش (همان مسیری که sing-box بعداً استفاده می‌کند).
/// پینگ (مرحلهٔ ۱): اتصال تازه به 1.1.1.1:80 از داخل روش و زمان تا اولین بایت پاسخ یک HEAD کوچک — مستقل از اینکه موتور
///   CONNECT را زود تأیید کند یا بعد از اتصال واقعی (پس هیچ موتوری با تأیید محلی «پینگ صفر» نمی‌گیرد). کمترینِ چند نمونه.
/// آزمون تأخیر (مرحلهٔ ۲): درخواست‌های پشت‌سرهم HTTPS به generate_204 روی یک اتصال TLS نگه‌داشته؛ هر درخواست بی‌جواب ‎-1
///   و اتصال تازه. زمان ساخت اتصال/TLS جزو نمونه‌ها نیست ولی شکستش نمونهٔ بی‌جواب است.
/// </summary>
internal static class RaceProbe
{
	internal const string PingHost = "1.1.1.1", DelayHost = "www.gstatic.com", DelayPath = "/generate_204";

	/// <summary>اتصال SOCKS5 (بدون احراز هویت) به host:port از داخل پروکسی محلی. خطا = استثنا.</summary>
	internal static async Task<NetworkStream> SocksAsync(TcpClient c, int socksPort, string host, int port)
	{
		await c.ConnectAsync("127.0.0.1", socksPort).ConfigureAwait(false);
		c.NoDelay = true;
		var s = c.GetStream(); var b = new byte[300];
		await s.WriteAsync(new byte[] { 5, 1, 0 }, 0, 3).ConfigureAwait(false);
		if (await ReadN(s, b, 2) < 2 || b[1] != 0) throw new IOException("socks auth");
		var req = new List<byte> { 5, 1, 0 };
		if (System.Net.IPAddress.TryParse(host, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork) { req.Add(1); req.AddRange(ip.GetAddressBytes()); }
		else { var h = Encoding.ASCII.GetBytes(host); req.Add(3); req.Add((byte)h.Length); req.AddRange(h); }
		req.Add((byte)(port >> 8)); req.Add((byte)port);
		await s.WriteAsync(req.ToArray(), 0, req.Count).ConfigureAwait(false);
		if (await ReadN(s, b, 4) < 4 || b[1] != 0) throw new IOException("socks connect");
		int rest = b[3] == 1 ? 6 : b[3] == 4 ? 18 : -1;
		if (rest < 0) { if (await ReadN(s, b, 1) < 1) throw new IOException("socks reply"); rest = b[0] + 2; }
		if (await ReadN(s, b, rest) < rest) throw new IOException("socks reply");
		return s;
	}

	static async Task<int> ReadN(Stream s, byte[] b, int n)
	{
		int got = 0, r;
		while (got < n && (r = await s.ReadAsync(b, got, n - got).ConfigureAwait(false)) > 0) got += r;
		return got;
	}

	/// <summary>یک نمونهٔ پینگ (میلی‌ثانیه) یا ‎-1.</summary>
	internal static async Task<int> PingOnceAsync(int socksPort, int timeoutMs, CancellationToken ct, string host = PingHost, int port = 80)
	{
		using var c = new TcpClient();
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(timeoutMs);
		using var reg = cts.Token.Register(() => { try { c.Close(); } catch { } });
		try
		{
			var sw = Stopwatch.StartNew();
			var s = await SocksAsync(c, socksPort, host, port).ConfigureAwait(false);
			var req = Encoding.ASCII.GetBytes($"HEAD / HTTP/1.1\r\nHost: {host}\r\nConnection: close\r\n\r\n");
			await s.WriteAsync(req, 0, req.Length).ConfigureAwait(false);
			var b = new byte[1];
			if (await s.ReadAsync(b, 0, 1).ConfigureAwait(false) < 1) return -1;
			return (int)sw.ElapsedMilliseconds;
		}
		catch { return -1; }
	}

	/// <summary>پینگ مرحلهٔ ۱: کمترینِ چند نمونهٔ پشت‌سرهم.</summary>
	internal static async Task<int> PingAsync(int socksPort, CancellationToken ct, int samples = 3, int timeoutMs = 1500, string host = PingHost, int port = 80)
	{
		var got = new List<int>();
		for (int i = 0; i < samples && !ct.IsCancellationRequested; i++)
		{
			int ms = await PingOnceAsync(socksPort, timeoutMs, ct, host, port).ConfigureAwait(false);
			got.Add(ms);
			if (ms < 0 && i >= 1 && got.TrueForAll(x => x < 0)) break; // دو بار بی‌جواب: بقیه هم احتمالاً همین‌اند
		}
		return RaceJudge.BestPing(got);
	}

	/// <summary>
	/// آزمون تأخیر مرحلهٔ ۲ تا durationMs: نمونه‌ها (میلی‌ثانیه یا ‎-1). tls=false فقط برای آزمون واحد (سرور محلی HTTP).
	/// </summary>
	internal static async Task<List<int>> DelayTestAsync(int socksPort, int durationMs, CancellationToken ct,
		string host = DelayHost, int port = 443, bool tls = true, string path = DelayPath, int requestTimeoutMs = 2000, int gapMs = 120)
	{
		var samples = new List<int>();
		var total = Stopwatch.StartNew();
		TcpClient c = null; Stream s = null; var buf = new byte[4096];
		var req = Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: {host}\r\nUser-Agent: RahVPN\r\nConnection: keep-alive\r\n\r\n");
		void Drop() { try { s?.Dispose(); } catch { } try { c?.Close(); } catch { } s = null; c = null; }
		try
		{
			while (total.ElapsedMilliseconds < durationMs && !ct.IsCancellationRequested)
			{
				int left = (int)(durationMs - total.ElapsedMilliseconds);
				int budget = Math.Min(requestTimeoutMs, Math.Max(1, left));
				using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
				cts.CancelAfter(s == null ? budget * 2 : budget); // ساخت اتصال + TLS مهلت دوبرابر دارد
				var cc = c;
				using var reg = cts.Token.Register(() => { try { (c ?? cc)?.Close(); } catch { } });
				try
				{
					if (s == null)
					{
						c = new TcpClient();
						var ns = await SocksAsync(c, socksPort, host, port).ConfigureAwait(false);
						if (tls)
						{
							var ssl = new SslStream(ns, false);
							await ssl.AuthenticateAsClientAsync(host, null, (SslProtocols)3072 | (SslProtocols)12288, false).ConfigureAwait(false); // TLS 1.2 | 1.3
							s = ssl;
						}
						else s = ns;
					}
					if (total.ElapsedMilliseconds >= durationMs) break;
					var sw = Stopwatch.StartNew();
					await s.WriteAsync(req, 0, req.Length).ConfigureAwait(false);
					if (!await ReadResponseAsync(s, buf).ConfigureAwait(false)) throw new IOException("bad response");
					samples.Add((int)sw.ElapsedMilliseconds);
				}
				catch
				{
					if (ct.IsCancellationRequested) break;
					// مهلت کل تمام شده و این درخواست نیمه‌کاره بود: نمونه حساب نمی‌شود
					if (total.ElapsedMilliseconds >= durationMs && samples.Count > 0) break;
					samples.Add(-1); Drop();
				}
				if (gapMs > 0 && total.ElapsedMilliseconds + gapMs < durationMs) { try { await Task.Delay(gapMs, ct).ConfigureAwait(false); } catch { break; } }
			}
		}
		finally { Drop(); }
		return samples;
	}

	/// <summary>خواندن یک پاسخ HTTP/1.1 کامل (سربرگ + بدنه با Content-Length؛ 204 بدون بدنه). true اگر کد 2xx.</summary>
	static async Task<bool> ReadResponseAsync(Stream s, byte[] buf)
	{
		var head = new StringBuilder(); int n; string text;
		while (true)
		{
			n = await s.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false);
			if (n <= 0) return false;
			head.Append(Encoding.ASCII.GetString(buf, 0, n));
			text = head.ToString();
			if (text.IndexOf("\r\n\r\n", StringComparison.Ordinal) >= 0) break;
			if (head.Length > 32768) return false;
		}
		int e = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
		string hdr = text.Substring(0, e);
		if (!hdr.StartsWith("HTTP/1.")) return false;
		var parts = hdr.Split(' ');
		if (parts.Length < 2 || !int.TryParse(parts[1], out int code)) return false;
		long len = 0;
		foreach (var line in hdr.Split(new[] { "\r\n" }, StringSplitOptions.None))
			if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) long.TryParse(line.Substring(15).Trim(), out len);
		long have = text.Length - (e + 4);
		while (have < len && code != 204)
		{
			n = await s.ReadAsync(buf, 0, (int)Math.Min(buf.Length, len - have)).ConfigureAwait(false);
			if (n <= 0) return false;
			have += n;
		}
		return code >= 200 && code < 300;
	}
}
