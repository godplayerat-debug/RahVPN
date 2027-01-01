using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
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
	static volatile string uplinkId, uplinkName, uplinkKey; static volatile int changeGen; internal static int ChangeGen => changeGen;
	static Timer debounce;
	static readonly object gate = new object();
	static TaskCompletionSource<bool> next = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

	internal static bool Online => online;
	static volatile bool everOnline;
	/// <summary>
	/// «قطعیِ مطمئن»: یک بار کارت مسیر پیش‌فرض دیده شده و الان نیست. برای سیستم‌هایی که کارتشان تشخیص داده نمی‌شود
	/// (مثلاً حالت‌های خاص PPPoE) هرگز true نمی‌شود، تا برنامه بی‌دلیل قطع یا منتظر نماند.
	/// </summary>
	internal static bool Down => everOnline && !Online;
	/// <summary>Re-evaluate, then «not certainly down»: online, or no physical uplink was ever seen (Down is then false by design).</summary>
	internal static bool EvaluateNotDown(bool raise = true) => Evaluate(raise) || !Down;
	internal static string UplinkId => uplinkId;
	internal static string UplinkName => uplinkName;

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
		var (ok, id, name, key) = Uplink();
		bool changed;
		TaskCompletionSource<bool> fire = null;
		lock (gate)
		{
			changed = ok != online || (ok && key != uplinkKey);
			online = ok; uplinkId = ok ? id : null; uplinkName = ok ? name : null; uplinkKey = ok ? key : null;
			if (ok) everOnline = true;
			if (changed) { changeGen++; fire = next; next = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously); }
		}
		if (changed)
		{
			fire.TrySetResult(ok);
			try { Changed?.Invoke(ok, id); } catch { } // always raise: raise:false used to consume transition silently
		}
		return ok;
	}

	/// <summary>منتظر تغییر بعدی وضعیت شبکه (یا حداکثر maxMs برای بررسی دوره‌ای).</summary>
	internal static async Task WaitChangeAsync(int maxMs, CancellationToken ct, int sinceGen = -1)
	{
		if (sinceGen >= 0 && changeGen != sinceGen) return;
		Task t; lock (gate) t = next.Task;
		await Task.WhenAny(t, Task.Delay(maxMs, ct));
		ct.ThrowIfCancellationRequested();
	}

	internal static bool IsOurs(NetworkInterface n) =>
		n.Name.StartsWith("RahVPN", StringComparison.OrdinalIgnoreCase) || (n.Description ?? "").IndexOf("RahVPN", StringComparison.OrdinalIgnoreCase) >= 0;

	// A usable address: not loopback, not IPv4 link-local (169.254/16, DHCP failed). Single definition for ForeignVpnName and Uplinks.
	static bool HasAddress(IPInterfaceProperties ip) =>
		ip.UnicastAddresses.Any(u => !IPAddress.IsLoopback(u.Address) && !(u.Address.AddressFamily == AddressFamily.InterNetwork && u.Address.ToString().StartsWith("169.254.")));
	static bool HasAddress(NetworkInterface n)
	{
		try { return HasAddress(n.GetIPProperties()); }
		catch { return false; }
	}


	// Interface indexes carrying an IPv4 default or split-default (0.0.0.0/1 + 128.0.0.0/1) route.
	// A mesh adapter (Tailscale/ZeroTier) without an exit node has only its CGNAT /10 route, so it is
	// absent here and ForeignVpn does not warn about it; with an exit node it is present and does warn.
	[DllImport("iphlpapi.dll")] static extern int GetIpForwardTable(IntPtr table, ref int size, bool sort);
	static System.Collections.Generic.HashSet<int> InternetRouteIfIndexes()
	{
		var set = new System.Collections.Generic.HashSet<int>();
		int size = 0; GetIpForwardTable(IntPtr.Zero, ref size, false);
		if (size <= 0) return set;
		IntPtr buf = Marshal.AllocHGlobal(size);
		try
		{
			if (GetIpForwardTable(buf, ref size, false) != 0) return set;
			int count = Marshal.ReadInt32(buf);
			for (int i = 0; i < count; i++)
			{
				IntPtr row = buf + 4 + i * 56; // MIB_IPFORWARDROW: 14 DWORDs
				uint dest = (uint)Marshal.ReadInt32(row), mask = (uint)Marshal.ReadInt32(row + 4);
				int ifIndex = Marshal.ReadInt32(row + 16);
				int bits = 0; for (uint m = mask; m != 0; m &= m - 1) bits++;
				if (bits <= 1 && (dest == 0 || dest == 0x00000080)) set.Add(ifIndex); // 0.0.0.0/0|/1, 128.0.0.0/1 (network order)
			}
		}
		catch { }
		finally { Marshal.FreeHGlobal(buf); }
		return set;
	}
	static bool RoutesInternet(NetworkInterface n, System.Collections.Generic.HashSet<int> ifs)
	{
		try { var v4 = n.GetIPProperties().GetIPv4Properties(); return v4 != null && ifs.Contains(v4.Index); }
		catch { return false; }
	}

	/// <summary>
	/// 0.13.0: name of a foreign VPN adapter that is already up (ExpressVPN, Mozilla/Firefox VPN, WireGuard, OpenVPN, …), or null.
	/// RahVPN's own TUN never counts (ForeignVpn). Read before connecting so the pre-tunnel baseline exit is attributed to that
	/// VPN, not to the user's real IP; the foreign VPN itself is never touched.
	/// </summary>
	internal static string ForeignVpnName()
	{
		try
		{
			var ifs = InternetRouteIfIndexes();
			return ForeignVpn.Detect(NetworkInterface.GetAllNetworkInterfaces().Select(n => new ForeignVpn.Adapter
			{
				Name = n.Name, Description = n.Description, Type = n.NetworkInterfaceType.ToString(),
				Up = n.OperationalStatus == OperationalStatus.Up, HasAddress = HasAddress(n), RoutesInternet = RoutesInternet(n, ifs),
			}));
		}
		catch { return null; }
	}

	/// <summary>کارت‌های فیزیکی‌ای که مسیر پیش‌فرض (gateway) و آدرس معتبر دارند و Up هستند؛ کارت تونل خودمان حساب نمی‌شود.</summary>
	static System.Collections.Generic.IEnumerable<NetworkInterface> Uplinks()
	{
		var ifs = InternetRouteIfIndexes(); var found = new System.Collections.Generic.List<NetworkInterface>();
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
				bool addr = HasAddress(ip);
				// 0.13.0: a foreign VPN adapter is not the physical uplink — picking it poisoned the per-network scan caches and the uplink id
				ok = gw && addr && !ForeignVpn.HasMarker(n.Name, n.Description); // a known VPN/mesh adapter is never the physical uplink, routing or not
			}
			catch { ok = false; }
			if (ok) found.Add(n);
		}
		return found.OrderByDescending(n => RoutesInternet(n, ifs)); // internet-route adapter first, not arbitrary virtual
	}

	internal static (bool Ok, string Id, string Name, string Key) Uplink()
	{
		try
		{
			var n = Uplinks().FirstOrDefault(); if (n == null) return (false, null, null, null);
			var ip = n.GetIPProperties(); string addr = ip.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
			string gw = ip.GatewayAddresses.FirstOrDefault(g => g.Address != null && g.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
			return (true, n.Id, n.Name, n.Id + "|" + addr + "|" + gw);
		}
		catch { return (true, null, null, null); } // در صورت خطای API، فرض «آنلاین» تا نگهبان تصمیم بگیرد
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
