using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// پایش فوری شبکهٔ فیزیکی (v0.10.6).
/// باگ 0.10.6: با خاموش شدن Wi-Fi، برنامه تا ~۶۰ ثانیه «متصل» می‌ماند و ترافیک نشان می‌داد، چون فقط نگهبان ۱۰ ثانیه‌ای
/// (با سه آزمون ۷+۷ ثانیه‌ای) قطعی را می‌فهمید. حالا رویدادهای ویندوز (NetworkAvailabilityChanged / NetworkAddressChanged)
/// گرفته می‌شوند و وضعیت کارت فیزیکیِ مسیر پیش‌فرض (OperationalStatus + gateway) همان لحظه بررسی می‌شود.
/// کارت مجازی خود RahVPN (Wintun) و Loopback/Tunnel نادیده گرفته می‌شوند.
/// </summary>
internal static class NetWatch
{
	/// <summary>(آنلاین؟، شناسهٔ کارت مسیر پیش‌فرض) — روی thread pool صدا زده می‌شود.</summary>
	internal static event Action<bool, string> Changed;
	static volatile bool online = true;
	static volatile string uplinkId, uplinkName;
	static Timer debounce;
	static readonly object gate = new object();
	static TaskCompletionSource<bool> next = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

	internal static bool Online => online;
	static volatile bool everOnline;
	/// <summary>
	/// «قطعیِ مطمئن»: یک بار کارت مسیر پیش‌فرض دیده شده و الان نیست. برای سیستم‌هایی که کارتشان تشخیص داده نمی‌شود
	/// (مثلاً حالت‌های خاص PPPoE) هرگز true نمی‌شود، تا برنامه بی‌دلیل قطع یا منتظر نماند.
	/// </summary>
	internal static bool Down => everOnline && !online;
	internal static string UplinkId => uplinkId;
	internal static string UplinkName => uplinkName;

	// ── 0.12.1: which network this is (Wi-Fi SSID of the uplink adapter; null for wired / mobile) for «بهترین روش روی این شبکه» ──
	static volatile string ssid; static volatile string ssidFor;
	internal static string Ssid => ssidFor != null && ssidFor == uplinkId ? ssid : null;
	/// <summary>Key of this network in NetMemory (adapter + SSID hash).</summary>
	internal static string NetKey => NetMemory.Key(uplinkId, Ssid);
	/// <summary>What the user sees for this network.</summary>
	internal static string NetLabel => NetMemory.Label(uplinkName, Ssid);
	/// <summary>Raised (thread pool) when the SSID of the uplink is known / changed.</summary>
	internal static event Action SsidChanged;
	static System.Threading.Tasks.Task ssidTask = System.Threading.Tasks.Task.CompletedTask;
	internal static System.Threading.Tasks.Task SsidReady => ssidTask;
	static void RefreshSsid(string id, string name)
	{
		ssidTask = System.Threading.Tasks.Task.Run(() =>
		{
			string s = null;
			try
			{
				var n = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(x => x.Id == id);
				if (n != null && n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
				{
					var si = new System.Diagnostics.ProcessStartInfo("netsh", "wlan show interfaces") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }; // netsh writes in the console code page
					using var p = System.Diagnostics.Process.Start(si);
					var outText = p.StandardOutput.ReadToEnd(); p.WaitForExit(3000);
					s = NetMemory.ParseSsid(outText, name);
				}
			}
			catch { }
			ssid = s; ssidFor = id;
			try { SsidChanged?.Invoke(); } catch { }
		});
	}

	internal static void Start()
	{
		Evaluate(false);
		debounce = new Timer(_ => Evaluate(true), null, Timeout.Infinite, Timeout.Infinite);
		NetworkChange.NetworkAvailabilityChanged += (s, e) => Kick(e.IsAvailable ? 300 : 0);
		NetworkChange.NetworkAddressChanged += (s, e) => Kick(300);
	}

	// قطع شدن فوراً بررسی می‌شود؛ رویدادهای پشت‌سرهم (DHCP، IPv6، TUN) کمی جمع می‌شوند
	static void Kick(int ms) { try { debounce?.Change(ms, Timeout.Infinite); } catch { } }

	/// <summary>بررسی دوباره (از رویداد یا از نگهبان)؛ اگر وضعیت یا کارت عوض شده باشد Changed صدا زده می‌شود.</summary>
	internal static bool Evaluate(bool raise = true)
	{
		var (ok, id, name) = Uplink();
		bool changed;
		TaskCompletionSource<bool> fire = null;
		lock (gate)
		{
			changed = ok != online || (ok && id != uplinkId);
			online = ok; uplinkId = ok ? id : null; uplinkName = ok ? name : null;
			if (ok) everOnline = true;
			if (changed) { fire = next; next = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously); }
		}
		if (changed)
		{
			if (ok) RefreshSsid(id, name); else ssid = null; // 0.12.1: the Wi-Fi name of the new uplink (per-network best method)
			fire.TrySetResult(ok);
			if (raise) try { Changed?.Invoke(ok, id); } catch { }
		}
		return ok;
	}

	/// <summary>منتظر تغییر بعدی وضعیت شبکه (یا حداکثر maxMs برای بررسی دوره‌ای).</summary>
	internal static async Task WaitChangeAsync(int maxMs, CancellationToken ct)
	{
		Task t; lock (gate) t = next.Task;
		await Task.WhenAny(t, Task.Delay(maxMs, ct));
		ct.ThrowIfCancellationRequested();
	}

	internal static bool IsOurs(NetworkInterface n) =>
		n.Name.StartsWith("RahVPN", StringComparison.OrdinalIgnoreCase) || (n.Description ?? "").IndexOf("RahVPN", StringComparison.OrdinalIgnoreCase) >= 0;

	/// <summary>کارت‌های فیزیکی‌ای که مسیر پیش‌فرض (gateway) و آدرس معتبر دارند و Up هستند؛ کارت تونل خودمان حساب نمی‌شود.</summary>
	static System.Collections.Generic.IEnumerable<NetworkInterface> Uplinks()
	{
		foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
		{
			bool ok;
			try
			{
				if (n.OperationalStatus != OperationalStatus.Up || IsOurs(n)) continue;
				if (n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
				var ip = n.GetIPProperties();
				// PPPoE/موبایل (Ppp/Wwan) معمولاً gateway ندارند ولی مسیر پیش‌فرض‌اند
				bool p2p = n.NetworkInterfaceType is NetworkInterfaceType.Ppp or NetworkInterfaceType.Wwanpp or NetworkInterfaceType.Wwanpp2;
				bool gw = p2p || ip.GatewayAddresses.Any(g => g.Address != null && !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any)
					&& !(g.Address.AddressFamily == AddressFamily.InterNetwork && g.Address.GetAddressBytes()[0] == 0));
				bool addr = ip.UnicastAddresses.Any(u => !IPAddress.IsLoopback(u.Address) && !(u.Address.AddressFamily == AddressFamily.InterNetwork && u.Address.ToString().StartsWith("169.254.")));
				ok = gw && addr;
			}
			catch { ok = false; }
			if (ok) yield return n;
		}
	}

	internal static (bool Ok, string Id, string Name) Uplink()
	{
		try
		{
			var n = Uplinks().FirstOrDefault();
			return n == null ? (false, null, null) : (true, n.Id, n.Name);
		}
		catch { return (true, null, null); } // در صورت خطای API، فرض «آنلاین» تا نگهبان تصمیم بگیرد
	}

	/// <summary>آیا این کارت (مثلاً کارتی که موقع اتصال مسیر پیش‌فرض بود) هنوز یک مسیر بالا است؟</summary>
	internal static bool IsUp(string id)
	{
		try { return id == null || Uplinks().Any(n => n.Id == id); } catch { return true; }
	}

	/// <summary>جمع بایت‌های دریافتی/ارسالی کارت(های) فیزیکی بالا (برای سرعت واقعی)؛ false یعنی هیچ کارت فیزیکی بالا نیست.</summary>
	internal static bool UplinkBytes(out long rx, out long tx)
	{
		rx = tx = 0; bool any = false;
		try
		{
			foreach (var n in Uplinks())
			{
				var st = n.GetIPStatistics(); rx += st.BytesReceived; tx += st.BytesSent; any = true;
			}
		}
		catch { }
		return any;
	}
}
