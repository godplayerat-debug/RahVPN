using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>نتیجهٔ تست واقعی اینترنت (cdn-cgi/trace کلادفلر).</summary>
internal sealed class Trace
{
	internal string Ip, Loc, Colo, Warp;
	internal static Trace Parse(string body)
	{
		if (body == null || body.IndexOf("ip=", StringComparison.Ordinal) < 0) return null;
		var d = body.Split('\n').Select(l => l.Trim().Split(new[] { '=' }, 2)).Where(a => a.Length == 2).GroupBy(a => a[0]).ToDictionary(g => g.Key, g => g.First()[1]);
		string G(string k) => d.TryGetValue(k, out var v) ? v : "";
		return new Trace { Ip = G("ip"), Loc = G("loc"), Colo = G("colo"), Warp = G("warp") };
	}
	internal bool IsWarp => Warp == "on" || Warp == "plus";

	/// <summary>درخواست HTTP واقعی از داخل SOCKS5 (همان مسیری که sing-box استفاده خواهد کرد).</summary>
	internal static async Task<Trace> ViaSocksAsync(int port, int timeoutMs, CancellationToken ct)
	{
		using var c = new TcpClient();
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(timeoutMs);
		using var reg = cts.Token.Register(() => { try { c.Close(); } catch { } });
		try
		{
			await c.ConnectAsync("127.0.0.1", port);
			var s = c.GetStream();
			byte[] b = new byte[512];
			await s.WriteAsync(new byte[] { 5, 1, 0 }, 0, 3);
			if (await ReadN(s, b, 2) < 2 || b[1] != 0) return null;
			byte[] host = Encoding.ASCII.GetBytes("www.cloudflare.com");
			var req = new List<byte> { 5, 1, 0, 3, (byte)host.Length }; req.AddRange(host); req.AddRange(new byte[] { 0, 80 });
			await s.WriteAsync(req.ToArray(), 0, req.Count);
			if (await ReadN(s, b, 4) < 4 || b[1] != 0) return null;
			int rest = b[3] == 1 ? 6 : b[3] == 4 ? 18 : -1;
			if (rest < 0) { if (await ReadN(s, b, 1) < 1) return null; rest = b[0] + 2; }
			if (await ReadN(s, b, rest) < rest) return null;
			byte[] get = Encoding.ASCII.GetBytes("GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n");
			await s.WriteAsync(get, 0, get.Length);
			var sb = new StringBuilder(); int n;
			while (sb.Length < 8192 && (n = await s.ReadAsync(b, 0, b.Length)) > 0) sb.Append(Encoding.ASCII.GetString(b, 0, n));
			return Parse(sb.ToString());
		}
		catch { return null; }
	}
	static async Task<int> ReadN(NetworkStream s, byte[] b, int n)
	{
		int got = 0, r;
		while (got < n && (r = await s.ReadAsync(b, got, n - got)) > 0) got += r;
		return got;
	}

	/// <summary>تست سراسری بدون پروکسی (از داخل TUN).</summary>
	internal static async Task<Trace> DirectAsync(int timeoutMs)
	{
		try
		{
			// اتصال تازه (بدون استفادهٔ دوباره از اتصال قدیمیِ مستقیم)
			using var h = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
			h.DefaultRequestHeaders.ConnectionClose = true;
			return Parse(await h.GetStringAsync("http://www.cloudflare.com/cdn-cgi/trace?r=" + Environment.TickCount));
		}
		catch { return null; }
	}
}

/// <summary>مسیر ترافیک تونل تا اینترنت؛ هر مسیر خروجی متفاوتی دارد و آزمون عبور ترافیک سیستم باید همان را بسنجد.</summary>
internal enum TunPath
{
	/// <summary>aether (WARP/MASQUE یا NAT64 کلادفلر): IP خروجی همان IP مسابقه یا یک IP وارپ.</summary>
	Warp,
	/// <summary>Psiphon (مستقیم یا از داخل Outline/اتصال مستقیم): هر اتصال ممکن است از سرور دیگری خارج شود.</summary>
	Psiphon,
	/// <summary>v0.11.0: sing-box مستقیم به SOCKS موتور rah-outline (شاخهٔ NAT64 روش‌های Outline و اتصال مستقیم).</summary>
	Engine,
}

/// <summary>
/// v0.11.0: داوری آزمون «ترافیک سیستم از تونل رد شد؟» (E203) — جدا و بدون شبکه تا آزمون واحد داشته باشد (tools/tuntest).
/// باگ 0.11.0 آزمایشی: برای شاخهٔ NAT64 شرط «IP خروجی دقیقاً همان IP مسابقه» بود؛ دروازهٔ NAT64 چند IPv4 خروجی دارد و موتور
/// در صورت خطا به دروازهٔ بعدی می‌رود، پس IP خروجی تونل می‌تواند با IP مسابقه فرق کند در حالی که ترافیک واقعاً رد می‌شود.
/// حالا برای NAT64: موتور بعد از بالا آمدن TUN اتصال تازه گرفته باشد + خروجی ایران نباشد + IP واقعی شما (یا IPv6 خودتان) نباشد.
/// تونل خراب (نشتی یا بی‌جواب) همچنان رد می‌شود.
/// </summary>
internal static class TunCheck
{
	/// <summary>null یعنی ترافیک واقعاً از تونل رد شد؛ وگرنه علت کوتاه فارسی.</summary>
	/// <param name="race">نتیجهٔ آزمون همین روش در مسابقه (پیش از TUN)</param>
	/// <param name="before">IP واقعی کاربر پیش از تونل (ممکن است null باشد)</param>
	/// <param name="now">آزمون از داخل TUN (null = بی‌جواب)</param>
	/// <param name="nat64">شاخهٔ Engine با دروازهٔ NAT64 فعال</param>
	/// <param name="conns0">شمارندهٔ اتصال موتور rah-outline درست بعد از بالا آمدن TUN (فقط Engine؛ ‎-1 = نامعلوم)</param>
	/// <param name="conns1">همان شمارنده بعد از آزمون</param>
	internal static string Judge(TunPath path, bool foreign, bool nat64, Trace race, Trace before, Trace now, long conns0, long conns1)
	{
		if (now == null) return "درخواست آزمون از داخل تونل جواب نگرفت";
		if (foreign && string.Equals(now.Loc, "IR", StringComparison.OrdinalIgnoreCase)) return "خروجی ایران بود (ترافیک از تونل نرفت)";
		switch (path)
		{
			case TunPath.Engine:
				if (conns0 < 0 || conns1 < 0) return "شمارندهٔ موتور خوانده نشد";
				if (conns1 <= conns0) return "موتور هیچ اتصالی از تونل نگرفت (ترافیک از کنار تونل رفت)";
				if (!nat64) return race != null && now.Ip == race.Ip ? null : "IP خروجی با IP آزمون موتور فرق داشت";
				// NAT64: موتور مقصد IPv6 بومی را رد می‌کند؛ خروجی IPv6 یعنی IPv6 خودِ شما (نشتی)
				if (now.Ip != null && now.Ip.Contains(":")) return "خروجی IPv6 خودِ شما بود (ترافیک از موتور نگذشت)";
				if (before != null && !string.IsNullOrEmpty(before.Ip) && now.Ip == before.Ip) return "خروجی همان IP واقعی شما بود";
				return null; // IP دروازه (ممکن است با IP مسابقه فرق کند: چند IPv4 خروجی یا دروازهٔ دیگر)
			case TunPath.Psiphon:
				// Psiphon هر بار ممکن است از سرور دیگری خارج شود (E203 کاذب در 0.10.6)؛ کافی است IP با IP واقعی فرق کند
				if (race != null && now.Ip == race.Ip) return null;
				if (before != null && !string.IsNullOrEmpty(before.Ip) && now.Ip != before.Ip) return null;
				return "خروجی با Psiphon فرق داشت";
			default:
				if ((race != null && now.Ip == race.Ip) || now.IsWarp) return null;
				return "خروجی نه IP روش برنده بود نه وارپ";
		}
	}
}
