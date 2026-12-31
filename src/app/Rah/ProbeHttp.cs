using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.11.6 fix (مورد ۴): ترافیک آزمون‌های خود برنامه از سرعت‌سنج و پایش سلامت کم می‌شود — با شمارش بایت، نه آستانهٔ اندازه.
/// قبلاً آزمون‌های داخل تونل (نگهبان هر ۱٫۵–۴ ثانیه دو درخواست HTTPS با اتصال تازه، سنجش تاخیر، خواندن خروجی) با HttpClient
/// فرستاده می‌شدند که روی .NET Framework 4.8 به سوکت و جریانش دسترسی نمی‌دهد؛ بایت‌هایشان در شمارنده‌های کارت TUN با ترافیک کاربر
/// یکی بود و فقط آستانه‌ها (AliveBytes ۱۲۸ KB) آنها را «کوچک» فرض می‌کردند — سرعت‌سنج در تونل بی‌کار هم چند Kb/s نشان می‌داد.
/// حالا همهٔ این آزمون‌ها از این کلاینت کوچک HTTP/1.1 (TCP + TLS خودمان) می‌روند و هر بایتی که روی اتصال TCP رفت و آمد (شامل
/// دست‌دادن TLS، سرآیندها و بدنه) دقیق شمرده می‌شود (<see cref="CountingStream"/>). سرآیند IP/TCP هر بسته را برنامه نمی‌بیند (ویندوز
/// بسته‌بندی می‌کند)، پس آن بخش برآورد است: <see cref="ProbeLedger.Wire"/> (۴۰ بایت IPv4/۶۰ IPv6 برای هر بستهٔ ۱۴۶۰ بایتی، تأیید هر دو
/// بسته، دست‌دادن و بستن TCP). یعنی محتوای آزمون دقیق، سربار بسته‌ها تخمینی (چند درصد کل).
/// </summary>
internal static class ProbeLedger
{
	internal const int Mss = 1460, Hdr4 = 40, Hdr6 = 60, OpenClosePackets = 7;
	static long pending;
	/// <summary>بایت‌های آزمون (هر دو جهت) که هنوز از شمارنده‌ها کم نشده‌اند.</summary>
	internal static long Pending => Interlocked.Read(ref pending);
	internal static void Add(long n) { if (n > 0) Interlocked.Add(ref pending, n); }
	/// <summary>هر ثانیه از Tick: همهٔ بایت‌های آزمونِ از آخرین بار، و صفر کردن.</summary>
	internal static long Take() => Interlocked.Exchange(ref pending, 0);
	internal static void Reset() => Interlocked.Exchange(ref pending, 0);

	/// <summary>
	/// بایت روی کارت برای payloadBytes بایت محتوای TCP در یک جهت: محتوا + سرآیند هر بسته + بستهٔ تأیید (ACK) جهت مقابل برای هر دو بسته.
	/// </summary>
	internal static long Wire(long payloadBytes, bool v6)
	{
		if (payloadBytes <= 0) return 0;
		int h = v6 ? Hdr6 : Hdr4;
		long segs = (payloadBytes + Mss - 1) / Mss, acks = (segs + 1) / 2;
		return payloadBytes + segs * h + acks * h;
	}
	/// <summary>باز و بسته کردن یک اتصال TCP (SYN، SYN-ACK، ACK، دو FIN و دو ACK).</summary>
	internal static long OpenClose(bool v6) => OpenClosePackets * (v6 ? Hdr6 : Hdr4) + 3 * 12; // گزینه‌های SYN (MSS/WS/SACK)

	/// <summary>
	/// بایت‌های کارت TUN منهای بایت آزمون‌های خود برنامه. با پشتهٔ system در sing-box هر دو شمارندهٔ TUN ≈ مجموع دو جهت‌اند
	/// (SpeedMeter)، پس مجموع آزمون از هر دو کم می‌شود.
	/// </summary>
	internal static (long Rx, long Tx) Exclude(long dTunRx, long dTunTx, long probe)
	{
		probe = Math.Max(0, probe);
		return (Math.Max(0, dTunRx - probe), Math.Max(0, dTunTx - probe));
	}
}

/// <summary>جریانی که هر بایت خوانده/نوشته‌شده را می‌شمارد و (اگر Ledger=true) به ProbeLedger می‌دهد.</summary>
internal sealed class CountingStream : Stream
{
	readonly Stream inner; readonly bool v6, ledger;
	long read, written;
	internal CountingStream(Stream inner, bool v6, bool ledger = true) { this.inner = inner; this.v6 = v6; this.ledger = ledger; }
	internal long BytesRead => Interlocked.Read(ref read);
	internal long BytesWritten => Interlocked.Read(ref written);
	// محتوا همان لحظه به دفتر می‌رود (در همان ثانیه‌ای که کارت TUN آن را می‌شمارد)؛ سرآیند بسته‌ها با Settle بر اساس مجموع (نه هر Read کوچک)
	void Count(ref long field, int n) { if (n <= 0) return; Interlocked.Add(ref field, n); if (ledger) ProbeLedger.Add(n); }
	long overheadAdded;
	/// <summary>سربار سرآیند بسته‌ها برای مجموع تا این لحظه (بخشی که هنوز به دفتر نرفته).</summary>
	internal void Settle()
	{
		if (!ledger) return;
		long r = BytesRead, w = BytesWritten, o = ProbeLedger.Wire(r, v6) - r + ProbeLedger.Wire(w, v6) - w;
		long add = o - Interlocked.Exchange(ref overheadAdded, o);
		ProbeLedger.Add(add);
	}
	public override int Read(byte[] b, int o, int c) { int n = inner.Read(b, o, c); Count(ref read, n); return n; }
	public override async Task<int> ReadAsync(byte[] b, int o, int c, CancellationToken ct) { int n = await inner.ReadAsync(b, o, c, ct).ConfigureAwait(false); Count(ref read, n); return n; }
	public override void Write(byte[] b, int o, int c) { inner.Write(b, o, c); Count(ref written, c); }
	public override async Task WriteAsync(byte[] b, int o, int c, CancellationToken ct) { await inner.WriteAsync(b, o, c, ct).ConfigureAwait(false); Count(ref written, c); }
	// SslStream روی .NET Framework از Begin/End استفاده می‌کند؛ پیاده‌سازی پایه آنها را به Read/Write بالا می‌برد (شمرده می‌شوند)
	public override void Flush() => inner.Flush();
	public override Task FlushAsync(CancellationToken ct) => inner.FlushAsync(ct);
	public override bool CanRead => inner.CanRead;
	public override bool CanWrite => inner.CanWrite;
	public override bool CanSeek => false;
	public override long Length => throw new NotSupportedException();
	public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
	public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
	public override void SetLength(long v) => throw new NotSupportedException();
	protected override void Dispose(bool d) { if (d) inner.Dispose(); base.Dispose(d); }
}

/// <summary>
/// کلاینت کوچک HTTP/1.1 برای آزمون‌های داخل تونل: بدون پروکسی سیستم (مثل قبل)، DNS سیستم، TLS با SNI، keep-alive اختیاری،
/// بدنه با Content-Length یا chunked. هر اتصال جریان شمارنده دارد (ProbeLedger).
/// </summary>
internal sealed class ProbeHttp : IDisposable
{
	readonly TcpClient tcp; readonly Stream stream; internal readonly CountingStream Counter; readonly bool v6;
	internal readonly string Host; internal readonly int Port; internal readonly bool Tls;
	bool closed;
	ProbeHttp(TcpClient t, Stream s, CountingStream c, string host, int port, bool tls, bool v6) { tcp = t; stream = s; Counter = c; Host = host; Port = port; Tls = tls; this.v6 = v6; }
	internal bool Usable => !closed && tcp.Connected;

	internal static async Task<ProbeHttp> OpenAsync(Uri u, CancellationToken ct, bool ledger = true)
	{
		bool tls = u.Scheme == Uri.UriSchemeHttps; int port = u.Port > 0 ? u.Port : tls ? 443 : 80;
		// DNS has no cancellation in net48: race it against ct so a resolver hanging on a dead TUN cannot hang the probe
		IPAddress[] addrs;
		if (IPAddress.TryParse(u.DnsSafeHost, out var ip)) addrs = new[] { ip };
		else
		{
			var dns = Dns.GetHostAddressesAsync(u.DnsSafeHost);
			var done = await Task.WhenAny(dns, Task.Delay(Timeout.Infinite, ct)).ConfigureAwait(false);
			if (done != dns) throw new OperationCanceledException(ct);
			addrs = await dns.ConfigureAwait(false);
		}
		ct.ThrowIfCancellationRequested();
		Exception last = null;
		foreach (var a in addrs)
		{
			var t = new TcpClient(a.AddressFamily) { NoDelay = true };
			try
			{
				using (ct.Register(() => { try { t.Close(); } catch { } }))
					await t.ConnectAsync(a, port).ConfigureAwait(false);
				ct.ThrowIfCancellationRequested();
				bool v6 = a.AddressFamily == AddressFamily.InterNetworkV6;
				if (ledger) ProbeLedger.Add(ProbeLedger.OpenClose(v6));
				var cs = new CountingStream(t.GetStream(), v6, ledger);
				Stream s = cs;
				if (tls)
				{
					var ssl = new SslStream(cs, false);
					using (ct.Register(() => { try { t.Close(); } catch { } }))
						await ssl.AuthenticateAsClientAsync(u.DnsSafeHost, null, System.Security.Authentication.SslProtocols.None, false).ConfigureAwait(false);
					ct.ThrowIfCancellationRequested();
					s = ssl;
				}
				return new ProbeHttp(t, s, cs, u.DnsSafeHost, port, tls, v6);
			}
			catch (Exception ex) { last = ex; try { t.Close(); } catch { } if (ct.IsCancellationRequested) throw new OperationCanceledException(ct); }
		}
		throw last ?? new SocketException((int)SocketError.HostNotFound);
	}

	/// <summary>یک GET. بدنه برگردانده می‌شود (حداکثر maxBody بایت نگه داشته می‌شود، بقیه خوانده و دور ریخته می‌شود).</summary>
	internal async Task<(int Status, string Body)> GetAsync(string pathAndQuery, bool keepAlive, CancellationToken ct, int maxBody = 64 * 1024)
	{
		using var reg = ct.Register(() => { try { tcp.Close(); } catch { } closed = true; });
		try
		{
			string hostHdr = (Tls && Port == 443) || (!Tls && Port == 80) ? Host : Host + ":" + Port;
			var req = Encoding.ASCII.GetBytes($"GET {pathAndQuery} HTTP/1.1\r\nHost: {hostHdr}\r\nUser-Agent: RahVPN\r\nAccept: */*\r\nConnection: {(keepAlive ? "keep-alive" : "close")}\r\n\r\n");
			await stream.WriteAsync(req, 0, req.Length, ct).ConfigureAwait(false);
			await stream.FlushAsync(ct).ConfigureAwait(false);
			var head = await ReadHeadAsync(ct).ConfigureAwait(false);
			string[] lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
			var sl = lines[0].Split(' ');
			if (sl.Length < 2 || !sl[0].StartsWith("HTTP/") || !int.TryParse(sl[1], out int status)) throw new IOException("bad status line");
			long len = -1; bool chunked = false, close = !keepAlive || sl[0] == "HTTP/1.0";
			for (int i = 1; i < lines.Length; i++)
			{
				int c = lines[i].IndexOf(':'); if (c <= 0) continue;
				string k = lines[i].Substring(0, c).Trim(), v = lines[i].Substring(c + 1).Trim();
				if (k.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) long.TryParse(v, out len);
				else if (k.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) && v.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0) chunked = true;
				else if (k.Equals("Connection", StringComparison.OrdinalIgnoreCase) && v.Equals("close", StringComparison.OrdinalIgnoreCase)) close = true;
			}
			var body = new MemoryStream();
			if (status == 204 || status == 304 || (status >= 100 && status < 200)) { }
			else if (chunked)
			{
				while (true)
				{
					string sz = await ReadLineAsync(ct).ConfigureAwait(false);
					int semi = sz.IndexOf(';'); if (semi >= 0) sz = sz.Substring(0, semi);
					long n = Convert.ToInt64(sz.Trim(), 16);
					if (n == 0) { while ((await ReadLineAsync(ct).ConfigureAwait(false)).Length > 0) { } break; }
					await CopyAsync(body, n, maxBody, ct).ConfigureAwait(false);
					await ReadLineAsync(ct).ConfigureAwait(false);
				}
			}
			else if (len >= 0) await CopyAsync(body, len, maxBody, ct).ConfigureAwait(false);
			else { await CopyAsync(body, long.MaxValue, maxBody, ct).ConfigureAwait(false); close = true; }
			Counter.Settle();
			if (close) Dispose();
			return (status, Encoding.UTF8.GetString(body.ToArray()));
		}
		catch { Dispose(); if (ct.IsCancellationRequested) throw new OperationCanceledException(ct); throw; }
	}

	readonly byte[] buf = new byte[8192]; int bufPos, bufLen;
	async Task<int> FillAsync(CancellationToken ct)
	{
		if (bufPos < bufLen) return bufLen - bufPos;
		bufPos = 0; bufLen = await stream.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false);
		if (bufLen <= 0) throw new IOException("connection closed");
		return bufLen;
	}
	async Task<string> ReadHeadAsync(CancellationToken ct)
	{
		var sb = new StringBuilder();
		while (true)
		{
			string l = await ReadLineAsync(ct).ConfigureAwait(false);
			if (l.Length == 0) { if (sb.Length == 0) continue; return sb.ToString(); }
			if (sb.Length > 0) sb.Append("\r\n");
			sb.Append(l);
			if (sb.Length > 64 * 1024) throw new IOException("header too long");
		}
	}
	async Task<string> ReadLineAsync(CancellationToken ct)
	{
		var sb = new StringBuilder();
		while (true)
		{
			await FillAsync(ct).ConfigureAwait(false);
			while (bufPos < bufLen)
			{
				char ch = (char)buf[bufPos++];
				if (ch == '\n') { if (sb.Length > 0 && sb[sb.Length - 1] == '\r') sb.Length--; return sb.ToString(); }
				sb.Append(ch);
				if (sb.Length > 16 * 1024) throw new IOException("line too long");
			}
		}
	}
	async Task CopyAsync(MemoryStream to, long n, int max, CancellationToken ct)
	{
		while (n > 0)
		{
			int have;
			try { have = await FillAsync(ct).ConfigureAwait(false); }
			catch (IOException) when (n == long.MaxValue) { return; } // بدون طول: تا بسته شدن اتصال
			int k = (int)Math.Min(have, n);
			if (to.Length < max) to.Write(buf, bufPos, (int)Math.Min(k, max - to.Length));
			bufPos += k; if (n != long.MaxValue) n -= k;
		}
	}

	public void Dispose() { Counter.Settle(); closed = true; try { stream.Dispose(); } catch { } try { tcp.Close(); } catch { } }

	/// <summary>یک درخواست کامل با اتصال تازه (Connection: close) و مهلت کل.</summary>
	internal static async Task<(int Status, string Body)> OnceAsync(string url, int timeoutMs, CancellationToken ct)
	{
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(Math.Max(500, timeoutMs));
		var u = new Uri(url);
		using var c = await OpenAsync(u, cts.Token).ConfigureAwait(false);
		return await c.GetAsync(u.PathAndQuery, false, cts.Token).ConfigureAwait(false);
	}
}
