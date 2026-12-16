using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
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

	/// <summary>اجرای سنجش‌ها (حداکثر حدود ۳ ثانیه) و برگرداندن یک خط لاگ.</summary>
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
			IPAddress gw = null, local = null;
			if (up != null)
			{
				var ip = up.GetIPProperties();
				gw = ip.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a?.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
				local = ip.UnicastAddresses.Select(u => u.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254."));
			}
			var tGw = gw == null ? Task.FromResult<long?>(null) : PingAsync(gw, 1500);
			var tDom = local == null ? Task.FromResult<long?>(null) : TcpAsync(new IPEndPoint(IPAddress.Parse("178.22.122.100"), 53), local, 2500);
			var tDom2 = local == null ? Task.FromResult<long?>(null) : TcpAsync(new IPEndPoint(IPAddress.Parse("185.51.200.2"), 53), local, 2500);
			var tEng = enginePort <= 0 ? Task.FromResult<long?>(null) : TcpAsync(new IPEndPoint(IPAddress.Loopback, enginePort), null, 1500);
			await Task.WhenAll(tGw, tDom, tDom2, tEng);
			bool? gwOk = gw == null ? null : tGw.Result != null;
			bool? domOk = local == null ? null : (tDom.Result != null || tDom2.Result != null);
			bool? engOk = enginePort <= 0 ? null : tEng.Result != null;
			string v = Verdict(up != null, gwOk, domOk, engOk);
			string Ms(long? m) => m == null ? "جواب نداد" : m + " ms";
			return $"عیب‌یابی E301: کارت {(up == null ? "فیزیکی پیدا نشد" : up.Name + " Up")}، دروازهٔ مودم {(gw == null ? "؟" : Ms(tGw.Result))}، "
				+ $"اینترنت داخلی بیرون از تونل {(local == null ? "؟" : Ms(tDom.Result ?? tDom2.Result))}، موتور روش {(enginePort <= 0 ? "؟" : Ms(tEng.Result))} → {Explain(v)}";
		}
		catch (Exception ex) { return "عیب‌یابی E301 انجام نشد: " + ex.GetType().Name; }
	}

	static async Task<long?> PingAsync(IPAddress a, int ms)
	{
		try
		{
			using var p = new Ping();
			var r = await p.SendPingAsync(a, ms);
			return r.Status == IPStatus.Success ? r.RoundtripTime : null;
		}
		catch { return null; }
	}

	/// <summary>اتصال TCP؛ با bind به آدرس کارت فیزیکی تا از تونل نرود.</summary>
	static async Task<long?> TcpAsync(IPEndPoint to, IPAddress bindLocal, int ms)
	{
		var sw = System.Diagnostics.Stopwatch.StartNew();
		using var s = new Socket(to.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
		try
		{
			if (bindLocal != null) s.Bind(new IPEndPoint(bindLocal, 0));
			var c = s.ConnectAsync(to);
			if (await Task.WhenAny(c, Task.Delay(ms)) != c || !s.Connected) return null;
			return sw.ElapsedMilliseconds;
		}
		catch { return null; }
	}
}
