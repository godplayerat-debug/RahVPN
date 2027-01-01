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
/// 0.11.4-test (0.11.5: + آزمون پهنای باند): سنجش‌های مسابقه از داخل SOCKS هر روش (همان مسیری که sing-box بعداً استفاده می‌کند).
/// پینگ (مرحلهٔ ۱): اتصال تازه به 1.1.1.1:80 از داخل روش و زمان تا اولین بایت پاسخ یک HEAD کوچک — مستقل از اینکه موتور
///   CONNECT را زود تأیید کند یا بعد از اتصال واقعی (پس هیچ موتوری با تأیید محلی «پینگ صفر» نمی‌گیرد). کمترینِ چند نمونه.
/// آزمون تأخیر (مرحلهٔ ۲): درخواست‌های پشت‌سرهم HTTPS به generate_204 روی یک اتصال TLS نگه‌داشته؛ هر درخواست بی‌جواب ‎-1
///   و اتصال تازه. زمان ساخت اتصال/TLS جزو نمونه‌ها نیست ولی شکستش نمونهٔ بی‌جواب است.
/// </summary>
internal static class RaceProbe
{
	internal const string PingHost = "www.gstatic.com", DelayHost = "www.gstatic.com", DelayPath = "/generate_204"; // domain+HTTPS: IP-literal/HTTP never answered via Fenix/Ghost/Tor/ByeDPI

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
	internal sealed class PingProbe { internal volatile int Best = -1; internal Task<int> Task; }
	internal static PingProbe StartPing(int socksPort, CancellationToken ct) { var h = new PingProbe(); h.Task = PingAsync(socksPort, ct, onSample: ms => { if (ms >= 0 && (h.Best < 0 || ms < h.Best)) h.Best = ms; }); return h; }
	internal static async Task<int> PingAsync(int socksPort, CancellationToken ct, int samples = 3, int timeoutMs = 2500, string host = PingHost, int port = 443, Action<int> onSample = null)
	{ var got = await DelayTestAsync(socksPort, samples * timeoutMs, ct, host, port, tls: port == 443, requestTimeoutMs: timeoutMs, gapMs: 0, maxSamples: samples, onSample: onSample).ConfigureAwait(false); return RaceJudge.BestPing(got); }

	/// <summary>
	/// آزمون تأخیر مرحلهٔ ۲ تا durationMs: نمونه‌ها (میلی‌ثانیه یا ‎-1). tls=false فقط برای آزمون واحد (سرور محلی HTTP).
	/// </summary>
	internal static async Task<List<int>> DelayTestAsync(int socksPort, int durationMs, CancellationToken ct,
		string host = DelayHost, int port = 443, bool tls = true, string path = DelayPath, int requestTimeoutMs = 2000, int gapMs = 120, bool stopOnFirst = false, int maxSamples = 0, Action<int> onSample = null)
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
					samples.Add((int)sw.ElapsedMilliseconds); onSample?.Invoke(samples[samples.Count - 1]); if (maxSamples > 0 && samples.Count >= maxSamples) break;
					if (stopOnFirst) break;
				}
				catch
				{
					if (ct.IsCancellationRequested) break;
					// مهلت کل تمام شده و این درخواست نیمه‌کاره بود: نمونه حساب نمی‌شود
					if (total.ElapsedMilliseconds >= durationMs && samples.Count > 0) break;
					samples.Add(-1); onSample?.Invoke(-1); Drop(); if (maxSamples > 0 && samples.Count >= maxSamples) break;
				}
				if (gapMs > 0 && total.ElapsedMilliseconds + gapMs < durationMs) { try { await Task.Delay(gapMs, ct).ConfigureAwait(false); } catch { break; } }
			}
		}
		finally { Drop(); }
		return samples;
	}

	/// <summary>0.11.5: مقصدهای آزمون سرتاسری پیش از TUN (HTTPS با نام دامنه؛ DNS را خود موتور از داخل تونل حل می‌کند).</summary>
	internal static readonly (string Host, string Path)[] EndToEndTargets = { ("www.gstatic.com", "/generate_204"), ("cp.cloudflare.com", "/generate_204"), ("www.msftconnecttest.com", "/connecttest.txt") };

	/// <summary>
	/// 0.11.5-test: آزمون سرتاسری از داخل SOCKS روش پیش از بالا آوردن TUN: چند مقصد هم‌زمان، هر کدام یک درخواست HTTPS کامل به نام دامنه
	/// (پس DNS هم از داخل موتور)؛ یکی کافی است. تا timeoutMs. targets/port/tls فقط برای آزمون واحد.
	/// </summary>
	internal static async Task<bool> EndToEndAsync(int socksPort, int timeoutMs, CancellationToken ct, (string Host, string Path)[] targets = null, int port = 443, bool tls = true)
	{
		targets ??= EndToEndTargets;
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(timeoutMs);
		var tasks = new List<Task<List<int>>>();
		foreach (var (h, p) in targets)
			tasks.Add(DelayTestAsync(socksPort, timeoutMs, cts.Token, h, port, tls, p, timeoutMs, 0, stopOnFirst: true));
		while (tasks.Count > 0)
		{
			var done = await Task.WhenAny(tasks).ConfigureAwait(false);
			tasks.Remove(done);
			if (done.Status == TaskStatus.RanToCompletion && done.Result.Exists(x => x >= 0)) { cts.Cancel(); return true; }
		}
		return false;
	}

	/// <summary>0.11.5: مقصدهای آزمون پهنای باند (۲۵۶ کیلوبایت)؛ اگر اولی از داخل روش بسته بود، بعدی.</summary>
	internal static readonly (string Host, string Path)[] BwTargets =
	{
		("speed.cloudflare.com", "/__down?bytes=" + RaceJudge.BwBytes),
		("proof.ovh.net", "/files/1Mb.dat"),
		("speedtest.tele2.net", "/1MB.zip"),
	};

	/// <summary>
	/// 0.11.5-test: آزمون پهنای باند از داخل SOCKS روش: دانلود تا maxBytes بایت در حداکثر durationMs. خروجی (بایت دریافتی بدنه،
	/// میلی‌ثانیه از اولین بایت درخواست). اگر مقصدی وصل نشد یا خطای HTTP داد (مثلاً از داخل روش بسته بود)، مقصد بعدی تا وقتی مهلت هست.
	/// targets/tls فقط برای آزمون واحد عوض می‌شوند. (0, ms) = هیچ داده‌ای نرسید.
	/// </summary>
	internal static async Task<(long Bytes, int Ms)> BandwidthAsync(int socksPort, int durationMs, CancellationToken ct,
		int maxBytes = RaceJudge.BwBytes, (string Host, string Path)[] targets = null, int port = 443, bool tls = true)
	{
		targets ??= BwTargets;
		var total = Stopwatch.StartNew();
		long best = 0; int bestMs = durationMs;
		foreach (var (host, path) in targets)
		{
			int left = durationMs - (int)total.ElapsedMilliseconds;
			if (left < 300 || ct.IsCancellationRequested) break;
			using var c = new TcpClient();
			using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
			cts.CancelAfter(left);
			using var reg = cts.Token.Register(() => { try { c.Close(); } catch { } });
			long got = 0; var sw = Stopwatch.StartNew(); bool headerOk = false;
			try
			{
				Stream s = await SocksAsync(c, socksPort, host, port).ConfigureAwait(false);
				if (tls)
				{
					var ssl = new SslStream(s, false, (a, b, d, e) => true);
					await ssl.AuthenticateAsClientAsync(host, null, (SslProtocols)3072 | (SslProtocols)12288, false).ConfigureAwait(false);
					s = ssl;
				}
				var req = Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: {host}\r\nUser-Agent: RahVPN\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n");
				sw.Restart();
				await s.WriteAsync(req, 0, req.Length).ConfigureAwait(false);
				var buf = new byte[16384]; var head = new StringBuilder(); int n;
				while ((n = await s.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
				{
					if (!headerOk)
					{
						head.Append(Encoding.ASCII.GetString(buf, 0, n));
						var t = head.ToString(); int e = t.IndexOf("\r\n\r\n", StringComparison.Ordinal);
						if (e < 0) { if (head.Length > 32768) break; continue; }
						var parts = t.Split(' ');
						if (parts.Length < 2 || !parts[1].StartsWith("2")) break; // 4xx/5xx: مقصد بعدی
						headerOk = true;
						got = Encoding.ASCII.GetByteCount(t) - (e + 4);
					}
					else got += n;
					if (got >= maxBytes) break;
				}
			}
			catch { }
			int ms = (int)sw.ElapsedMilliseconds;
			if (got > 0 && (best == 0 || got * (long)bestMs > best * (long)Math.Max(1, ms))) { best = got; bestMs = Math.Max(1, ms); }
			if (got >= maxBytes || (headerOk && got > 0)) break; // داده رسید: همین مقصد معیار است (کند بودن مقصد بعدی را آزمون نمی‌کند)
		}
		return (Math.Min(best, maxBytes), best > 0 ? bestMs : (int)total.ElapsedMilliseconds);
	}

	/// <summary>
	/// «کانفیگ رایگان هوشمند»: one HTTPS GET through a SOCKS port (hand-rolled SOCKS5 + TLS with certificate validation — net48
	/// HttpClient has no SOCKS proxy) → (status, body capped at 64 KB, ms); (0, "", ms) when it never answered.
	/// A browser-like UA, because the question is what a browser would see from this exit IP (captcha/geo pages).
	/// </summary>
	internal static async Task<(int Status, string Body, int Ms)> HttpsGetViaSocksAsync(int socksPort, string host, string path, int timeoutMs, CancellationToken ct)
	{
		var sw = Stopwatch.StartNew();
		using var c = new TcpClient();
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(Math.Max(500, timeoutMs));
		using var reg = cts.Token.Register(() => { try { c.Close(); } catch { } });
		try
		{
			Stream s = await SocksAsync(c, socksPort, host, 443).ConfigureAwait(false);
			var ssl = new SslStream(s, false);
			await ssl.AuthenticateAsClientAsync(host, null, (SslProtocols)3072 | (SslProtocols)12288, false).ConfigureAwait(false);
			s = ssl;
			var req = Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: {host}\r\nUser-Agent: Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36\r\nAccept: text/html\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n");
			await s.WriteAsync(req, 0, req.Length).ConfigureAwait(false);
			var body = new MemoryStream(); var buf = new byte[16384]; int n;
			while (body.Length < 65536 && (n = await s.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
				body.Write(buf, 0, (int)Math.Min(n, 65536 - body.Length));
			string text = Encoding.UTF8.GetString(body.ToArray());
			int e = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
			var parts = (e >= 0 ? text.Substring(0, e) : text).Split(' ');
			int status = parts.Length >= 2 && int.TryParse(parts[1], out int st) ? st : 0;
			return (status, e >= 0 ? text.Substring(e + 4) : text, (int)sw.ElapsedMilliseconds);
		}
		catch { return (0, "", (int)sw.ElapsedMilliseconds); }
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
