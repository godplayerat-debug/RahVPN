using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// v0.12.0: عیب‌یابی E301 (تونل داده رد نمی‌کند). وقتی نگهبان E301 می‌دهد، بیرون از تونل می‌سنجد مشکل از کجاست:
/// ۱) کارت فیزیکی Up است؟ ۲) پینگ دروازهٔ مودم (Wi-Fi/کابل) ۳) اتصال TCP مستقیم به مقصد داخلی ایران، بسته به آدرس کارت فیزیکی
/// (بیرون از تونل) ۴) پورت محلی موتور گوش می‌دهد؟ ۵) پینگ دروازه در طول قطعی. Verdict بدون شبکه است تا آزمون واحد داشته باشد.
/// </summary>
internal static class DropDiag
{
	internal const string WiFi = "wifi", Isp = "isp", Route = "route", Engine = "engine", Unknown = "unknown";

	/// <summary>داوری: کدام لایه افتاده است.</summary>
	internal static string Verdict(bool uplinkUp, bool? gatewayOk, bool? domesticOk, bool? enginePortOk)
	{
		if (!uplinkUp || gatewayOk == false) return WiFi;           // مودم/Wi-Fi جواب نمی‌دهد → خط داخلی کاربر
		if (domesticOk == false) return Isp;                       // مودم جواب می‌دهد ولی اینترنت داخلی هم نه → خط اینترنت (ISP)
		if (enginePortOk == false) return Engine;                  // اینترنت داخلی سالم، موتور گوش نمی‌دهد → برنامه
		if (domesticOk == true && enginePortOk == true) return Route; // همه سالم، فقط مسیر خارج → فیلتر/سرور روش
		return Unknown;
	}

	internal static string Explain(string v) => v switch
	{
		WiFi => "مشکل از Wi-Fi/مودم (دروازهٔ شبکهٔ محلی جواب نمی‌دهد)",
		Isp => "مشکل از خط اینترنت (مودم جواب می‌دهد ولی اینترنت داخلی بیرون از تونل هم قطع است)",
		Engine => "مشکل از برنامه (اینترنت داخلی سالم است ولی موتور روش جواب نمی‌دهد)",
		Route => "اینترنت داخلی و موتور سالم‌اند؛ مسیر خارج (فیلتر یا سرور روش) قطع است",
		_ => "نامشخص",
	};

	/// <summary>
	/// 0.11.9: داوری از روی خط لاگ عیب‌یابی (خط با «→ {Explain}» تمام می‌شود). خط رهاشده/خطا/ناشناخته = Unknown.
	/// تا آزمون‌ها و run جعلی (Start(..., run)) همان امضای Func&lt;int, Task&lt;string&gt;&gt; را نگه دارند.
	/// </summary>
	internal static string VerdictOf(string line)
	{
		if (string.IsNullOrEmpty(line)) return Unknown;
		foreach (var v in new[] { WiFi, Isp, Engine, Route })
			if (line.EndsWith("→ " + Explain(v), StringComparison.Ordinal)) return v;
		return Unknown;
	}

	/// <summary>
	/// 0.11.6 fix (ویدیو/اسپیدتست ۲۰۲۶-۱۲-۱۸، مورد ۲): «اینترنت داخلی بیرون از تونل جواب نداد» کاذب بود. علت (روی همان ویندوز با
	/// تونل 0.11.3 بالا سنجیده شد): مقصدهای قبلی TCP پورت 53 (شکن 178.22.122.100 و 185.51.200.2) بودند و strict_route خود sing-box
	/// با فیلتر WFP هر DNS (پورت 53) بیرون از TUN را می‌بندد؛ اتصال bind‌شده به کارت Wi-Fi روی 53 همیشه timeout و روی 443 همان لحظه
	/// (۳۰ تا ۸۰ میلی‌ثانیه) وصل می‌شد. حالا مقصدهای داخلی HTTPS (443)، اتصال هم با bind به IP کارت فیزیکی و هم IP_UNICAST_IF
	/// (شمارهٔ کارت) تا از تونل نرود، مهلت ۳٫۵ ثانیه (لینک پر/upload)، و داوری با <see cref="Domestic"/>: «قطع» فقط وقتی همهٔ مقصدها
	/// واقعاً بی‌جواب ماندند؛ خطای محلی (bind/دسترسی) = نامعلوم، نه «خط اینترنت قطع است».
	/// </summary>
	internal static readonly (string Ip, int Port)[] DomesticTargets =
	{
		("178.22.122.100", 443), ("185.188.107.12", 443), ("92.42.50.130", 443), ("217.218.86.185", 443), ("5.106.4.1", 443),
	};
	internal const int DomesticTimeoutMs = 3500;

	/// <summary>نتیجهٔ یک اتصال TCP آزمون.</summary>
	internal enum Outcome { Ok, Refused, Timeout, Unreachable, LocalError }

	/// <summary>
	/// داوری اینترنت داخلی بیرون از تونل از روی نتیجهٔ چند مقصد: true اگر یکی وصل شد یا RST داد (سرور در دسترس است)؛
	/// false فقط اگر حداقل یکی واقعاً سنجیده شد و همه timeout/unreachable بودند؛ وگرنه (هیچ سنجش، فقط خطای محلی) null.
	/// </summary>
	internal static bool? Domestic(System.Collections.Generic.IEnumerable<Outcome> results)
	{
		bool measured = false;
		foreach (var r in results ?? new Outcome[0])
		{
			if (r == Outcome.Ok || r == Outcome.Refused) return true;
			if (r == Outcome.Timeout || r == Outcome.Unreachable) measured = true;
		}
		return measured ? false : (bool?)null;
	}

	/// <summary>سقف زمان کل عیب‌یابی؛ بعد از آن نتیجه رها می‌شود.</summary>
	internal const int CapMs = 6000;
	static int running;

	/// <summary>
	/// v0.12.0 fix (GUI test گیر کرد در 9d104df): عیب‌یابی هرگز رشتهٔ رابط کاربری/نگهبان را نگه نمی‌دارد.
	/// این متد فوراً برمی‌گردد؛ سنجش کامل روی ThreadPool با سقف کلی <see cref="CapMs"/> اجرا می‌شود و نتیجه بعداً با log نوشته می‌شود
	/// (Log در MainForm خودش با BeginInvoke به رشتهٔ UI می‌رود). حتی اگر بخش هم‌زمان سنجش‌ها (کارت شبکه، Bind/Dispose سوکت) قفل شود،
	/// رابط کاربری آزاد می‌ماند. هم‌زمان فقط یک عیب‌یابی.
	/// 0.11.9: verdict (اختیاری) بعد از خط لاگ، روی همان رشتهٔ ThreadPool، داوری را می‌گیرد (WiFi/Isp/Engine/Route/Unknown؛ رهاشده یا
	/// خطا = Unknown). گیرنده خودش به رشتهٔ UI می‌برد و نتیجهٔ اتصال قبلی را (connGen) نادیده می‌گیرد.
	/// </summary>
	internal static bool Start(int enginePort, Action<string> log, Func<int, Task<string>> run = null, int capMs = CapMs, Action<string> verdict = null)
	{
		if (log == null || Interlocked.Exchange(ref running, 1) == 1) return false;
		run ??= RunAsync;
		Task.Run(async () =>
		{
			try
			{
				var t = Task.Run(() => run(enginePort));
				var done = await Task.WhenAny(t, Task.Delay(capMs)).ConfigureAwait(false);
				string line = done == t ? await t.ConfigureAwait(false) : $"عیب‌یابی E301: بیش از {capMs / 1000.0:0.#} ثانیه طول کشید و رها شد";
				try { log(line); } catch { }
				try { verdict?.Invoke(done == t ? VerdictOf(line) : Unknown); } catch { }
			}
			catch (Exception ex) { try { log("عیب‌یابی E301 انجام نشد: " + ex.GetType().Name); } catch { } try { verdict?.Invoke(Unknown); } catch { } }
			finally { Volatile.Write(ref running, 0); }
		});
		return true;
	}

	/// <summary>اجرای سنجش‌ها (حداکثر حدود ۳ ثانیه) و برگرداندن یک خط لاگ. فقط از راه <see cref="Start"/> صدا زده شود.</summary>
	internal static async Task<string> RunAsync(int enginePort)
	{
		try
		{
			NetworkInterface up = null;
			try
			{
				up = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up
					&& n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
					&& n.Name.IndexOf("RahVPN", StringComparison.OrdinalIgnoreCase) < 0
					&& n.GetIPProperties().GatewayAddresses.Any(g => g.Address?.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)));
			}
			catch { }
			IPAddress gw = null, local = null; int ifIndex = -1;
			if (up != null)
			{
				var ip = up.GetIPProperties();
				gw = ip.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a?.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
				local = ip.UnicastAddresses.Select(u => u.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254."));
				try { ifIndex = ip.GetIPv4Properties()?.Index ?? -1; } catch { }
			}
			var tGw = gw == null ? Task.FromResult<long?>(null) : PingAsync(gw, 1500);
			var tDom = local == null ? new Task<(Outcome, long)>[0]
				: DomesticTargets.Select(t => TcpOutcomeAsync(new IPEndPoint(IPAddress.Parse(t.Ip), t.Port), local, ifIndex, DomesticTimeoutMs)).ToArray();
			var tEng = enginePort <= 0 ? Task.FromResult<long?>(null) : TcpAsync(new IPEndPoint(IPAddress.Loopback, enginePort), null, 1500);
			await Task.WhenAll(tDom.Cast<Task>().Concat(new Task[] { tGw, tEng })).ConfigureAwait(false);
			bool? gwOk = gw == null ? null : tGw.Result != null;
			bool? domOk = local == null ? null : Domestic(tDom.Select(t => t.Result.Item1));
			long? domMs = tDom.Where(t => t.Result.Item1 == Outcome.Ok).Select(t => (long?)t.Result.Item2).DefaultIfEmpty(null).Min();
			bool? engOk = enginePort <= 0 ? null : tEng.Result != null;
			string v = Verdict(up != null, gwOk, domOk, engOk);
			string Ms(long? m) => m == null ? "جواب نداد" : m + " ms";
			return $"عیب‌یابی E301: کارت {(up == null ? "فیزیکی پیدا نشد" : up.Name + " Up")}، دروازهٔ مودم {(gw == null ? "؟" : Ms(tGw.Result))}، "
				+ $"اینترنت داخلی بیرون از تونل {(local == null ? "؟" : domOk == null ? "نامعلوم" : domOk == true && domMs == null ? "در دسترس (RST)" : Ms(domMs))}، موتور روش {(enginePort <= 0 ? "؟" : Ms(tEng.Result))} → {Explain(v)}";
		}
		catch (Exception ex) { return "عیب‌یابی E301 انجام نشد: " + ex.GetType().Name; }
	}

	static async Task<long?> PingAsync(IPAddress a, int ms)
	{
		try
		{
			using var p = new Ping();
			var r = await p.SendPingAsync(a, ms).ConfigureAwait(false);
			return r.Status == IPStatus.Success ? r.RoundtripTime : null;
		}
		catch { return null; }
	}

	/// <summary>
	/// اتصال TCP بیرون از تونل: bind به IP کارت فیزیکی و IP_UNICAST_IF (گزینهٔ ۳۱، شمارهٔ کارت با ترتیب بایت شبکه) تا ویندوز آن را
	/// روی مسیر پیش‌فرض TUN نفرستد. نتیجه با نوع خطا (RST = سرور در دسترس).
	/// </summary>
	static async Task<(Outcome, long)> TcpOutcomeAsync(IPEndPoint to, IPAddress bindLocal, int ifIndex, int ms)
	{
		var sw = System.Diagnostics.Stopwatch.StartNew();
		Socket s;
		try { s = new Socket(to.AddressFamily, SocketType.Stream, ProtocolType.Tcp); } catch { return (Outcome.LocalError, 0); }
		using (s)
		{
			try
			{
				if (ifIndex > 0) try { s.SetSocketOption(SocketOptionLevel.IP, (SocketOptionName)31, IPAddress.HostToNetworkOrder(ifIndex)); } catch { }
				s.Bind(new IPEndPoint(bindLocal, 0));
			}
			catch { return (Outcome.LocalError, 0); }
			try
			{
				var c = Task.Factory.FromAsync(s.BeginConnect, s.EndConnect, to, null);
				if (await Task.WhenAny(c, Task.Delay(ms)).ConfigureAwait(false) != c) { _ = c.ContinueWith(x => { _ = x.Exception; }); return (Outcome.Timeout, sw.ElapsedMilliseconds); }
				await c.ConfigureAwait(false);
				return (s.Connected ? Outcome.Ok : Outcome.Timeout, sw.ElapsedMilliseconds);
			}
			catch (Exception ex)
			{
				var se = ex as SocketException ?? ex.InnerException as SocketException;
				return (Classify(se?.SocketErrorCode), sw.ElapsedMilliseconds);
			}
		}
	}

	/// <summary>کد خطای سوکت → نتیجه (برای آزمون واحد جدا).</summary>
	internal static Outcome Classify(SocketError? e) => e switch
	{
		SocketError.ConnectionRefused or SocketError.ConnectionReset => Outcome.Refused,
		SocketError.TimedOut => Outcome.Timeout,
		SocketError.NetworkUnreachable or SocketError.HostUnreachable or SocketError.NetworkDown or SocketError.HostDown => Outcome.Unreachable,
		_ => Outcome.LocalError,
	};

	/// <summary>اتصال TCP؛ با bind به آدرس کارت فیزیکی تا از تونل نرود.</summary>
	static async Task<long?> TcpAsync(IPEndPoint to, IPAddress bindLocal, int ms)
	{
		var sw = System.Diagnostics.Stopwatch.StartNew();
		using var s = new Socket(to.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
		try
		{
			if (bindLocal != null) s.Bind(new IPEndPoint(bindLocal, 0));
			var c = s.ConnectAsync(to);
			if (await Task.WhenAny(c, Task.Delay(ms)).ConfigureAwait(false) != c || !s.Connected) return null;
			return sw.ElapsedMilliseconds;
		}
		catch { return null; }
	}
}
