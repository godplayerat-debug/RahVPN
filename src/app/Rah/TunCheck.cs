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
	/// <summary>0.13.0-test2: the trace body has every field the app reads (ip, loc and a finished «warp=» line) — no need to wait for EOF.</summary>
	internal static bool Complete(string body)
	{
		if (body == null) return false;
		int w = body.IndexOf("\nwarp=", StringComparison.Ordinal);
		return w >= 0 && body.IndexOf('\n', w + 6) > 0 && body.IndexOf("\nloc=", StringComparison.Ordinal) >= 0 && Parse(body) != null;
	}

	/// <summary>درخواست HTTP واقعی از داخل SOCKS5 (همان مسیری که sing-box استفاده خواهد کرد).</summary>
	internal static async Task<Trace> ViaSocksAsync(int port, int timeoutMs, CancellationToken ct) => (await ProbeAsync(port, timeoutMs, ct).ConfigureAwait(false)).Trace;

	/// <summary>0.11.5: همان آزمون با علت شکست (برای لاگ E102: «موتور وصل بود ولی برنامه نفهمید»).</summary>
	internal static async Task<(Trace Trace, string Why)> ProbeAsync(int port, int timeoutMs, CancellationToken ct)
	{
		string stage = "connect";
		var sw = System.Diagnostics.Stopwatch.StartNew();
		using var c = new TcpClient();
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(timeoutMs);
		using var reg = cts.Token.Register(() => { try { c.Close(); } catch { } });
		try
		{
			await c.ConnectAsync("127.0.0.1", port);
			var s = c.GetStream();
			byte[] b = new byte[512];
			stage = "socks-hello";
			await s.WriteAsync(new byte[] { 5, 1, 0 }, 0, 3);
			if (await ReadN(s, b, 2) < 2 || b[1] != 0) return (null, $"{stage} rejected ({sw.ElapsedMilliseconds} ms)");
			byte[] host = Encoding.ASCII.GetBytes("www.cloudflare.com");
			var req = new List<byte> { 5, 1, 0, 3, (byte)host.Length }; req.AddRange(host); req.AddRange(new byte[] { 0, 80 });
			stage = "socks-connect";
			await s.WriteAsync(req.ToArray(), 0, req.Count);
			if (await ReadN(s, b, 4) < 4 || b[1] != 0) return (null, $"{stage} reply {b[1]} ({sw.ElapsedMilliseconds} ms)");
			int rest = b[3] == 1 ? 6 : b[3] == 4 ? 18 : -1;
			if (rest < 0) { if (await ReadN(s, b, 1) < 1) return (null, $"{stage} short ({sw.ElapsedMilliseconds} ms)"); rest = b[0] + 2; }
			if (await ReadN(s, b, rest) < rest) return (null, $"{stage} short ({sw.ElapsedMilliseconds} ms)");
			stage = "http";
			byte[] get = Encoding.ASCII.GetBytes("GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n");
			await s.WriteAsync(get, 0, get.Length);
			var sb = new StringBuilder(); int n;
			// 0.13.0-test2 REPRO (owner's free-config log: best shadowsocks config picked at 7 s, then «اتصال کانفیگ انتخاب‌شده» never
			// completed — this probe timed out every 7 s until E102 at 90 s): the trace body had arrived, but many free servers (and some
			// engines) pass the server's close on late or never, and this loop waited for EOF. The free-config scan's own probe stops at the
			// loc line (FreeProbe.TraceAsync), so the same config passed the scan and failed here. Now: stop as soon as the trace is complete.
			while (sb.Length < 8192 && (n = await s.ReadAsync(b, 0, b.Length)) > 0) { sb.Append(Encoding.ASCII.GetString(b, 0, n)); if (Complete(sb.ToString())) break; }
			var t = Parse(sb.ToString());
			if (t != null) return (t, null);
			var body = sb.ToString(); int nl = body.IndexOf('\n');
			return (null, $"http: {(body.Length == 0 ? "empty" : (nl > 0 ? body.Substring(0, nl) : body.Substring(0, Math.Min(60, body.Length))).Trim())} ({sw.ElapsedMilliseconds} ms)");
		}
		catch (Exception ex) { return (null, $"{stage}: {(cts.IsCancellationRequested && !ct.IsCancellationRequested ? "timeout" : ex.GetType().Name)} ({sw.ElapsedMilliseconds} ms)"); }
	}
	static async Task<int> ReadN(NetworkStream s, byte[] b, int n)
	{
		int got = 0, r;
		while (got < n && (r = await s.ReadAsync(b, got, n - got)) > 0) got += r;
		return got;
	}

	/// <summary>تست سراسری بدون پروکسی (از داخل TUN).</summary>
	/// <remarks>v0.11.0 (Pass 5): بدون پروکسی سیستم (UseProxy=false). قبلاً HttpClient پیش‌فرض در .NET Framework پروکسی/WPAD ویندوز را
	/// می‌خواند: اگر پروکسی‌ای از برنامهٔ دیگری مانده بود، آزمون و نگهبان به آن پروکسی می‌رفتند و تونل سالم «مرده» دیده می‌شد.</remarks>
	internal static async Task<Trace> DirectAsync(int timeoutMs, string url = "https://www.cloudflare.com/cdn-cgi/trace")
	{
		var p = await TunProbe.OneAsync(url, true, timeoutMs, CancellationToken.None);
		return p.Trace;
	}
}

/// <summary>مسیر ترافیک تونل تا اینترنت؛ هر مسیر خروجی متفاوتی دارد و آزمون عبور ترافیک سیستم باید همان را بسنجد.</summary>
internal enum TunPath
{
	/// <summary>aether (WARP/MASQUE یا NAT64 کلادفلر): IP خروجی همان IP مسابقه یا یک IP وارپ.</summary>
	Warp,
	/// <summary>Psiphon (مستقیم یا از داخل اتصال مستقیم): هر اتصال ممکن است از سرور دیگری خارج شود.</summary>
	Psiphon,
	/// <summary>v0.11.0: sing-box مستقیم به SOCKS موتور rah-outline (شاخهٔ NAT64 اتصال مستقیم).</summary>
	Engine,
	/// <summary>
	/// v0.12.0: حالت ترکیبی — sing-box به دو SOCKS موتور ترکیبی (مسیر گوگل و مسابقهٔ مستقیم ‖ WARP). هر اتصال ممکن است از راه دیگری
	/// برود: مستقیم (IP خود کاربر، ممکن است ایران)، WARP (IP وارپ، معمولاً هم‌منطقه) یا مسیر گوگل (generate_204 بدون اطلاعات خروجی).
	/// پس خروجی معیار نیست؛ اثبات عبور = شمارندهٔ اتصال موتور بعد از بالا آمدن TUN بالا رفته باشد + جواب واقعی.
	/// </summary>
	Hybrid,
	/// <summary>
	/// 0.13.0-test3: Tor — a fresh circuit (and exit) per destination, so the exit IP of a probe differs from the race IP although the traffic went
	/// through Tor (field log 0.13.0+0d9a69d: 26/30 answers, exit T1/TXL, still E203 «نه IP روش برنده بود نه وارپ»). Proof = a Tor-specific exit
	/// (Cloudflare marks Tor exits loc=T1, or the race IP itself) AND this tor's stream counter grew after the TUN came up; never Iran, never the
	/// user's own IP.
	/// </summary>
	Tor,
	/// <summary>0.13.0-test8 field: Fenix/Ghostunnel exit IP rotates per connection (Fastly/Ghost pool, DE/MUC 18/20 answers yet E203
	/// under the Warp rule «exactly race IP or warp=on»). Proof = foreign exit, never Iran, never the user's own IP.</summary>
	ForeignExit,
}

/// <summary>یک درخواست آزمون از داخل TUN.</summary>
internal sealed class Probe
{
	internal string Target;
	/// <summary>جواب واقعی گرفت (trace معتبر یا 204).</summary>
	internal bool Answered;
	/// <summary>مقصد با نام (نه IP) بود، پس DNS سیستم از داخل تونل هم جواب داده.</summary>
	internal bool ViaName;
	internal Trace Trace;
	/// <summary>علت بی‌جوابی (نام خطا، کد HTTP…).</summary>
	internal string Error;
}

/// <summary>
/// v0.11.0 (Pass 5): درخواست‌های آزمون تونل — بدون پروکسی سیستم (UseProxy=false، بدون WPAD)، بدون ریدایرکت، اتصال تازه.
/// چند مقصد مستقل: trace کلادفلر با نام، trace با IP (بدون DNS، HTTPS) و generate_204 گوگل (بدون اطلاعات خروجی).
/// </summary>
internal static class TunProbe
{
	// trace با IP روی HTTPS: نسخهٔ http آن روی 1.1.1.1 همیشه 301 به https می‌دهد (آزمون TUN واقعی ویندوز در CI)؛ گواهی 1.1.1.1 شامل خود IP است
	// v0.11.2: همهٔ مقصدها HTTPS. باگ (لاگ ایران): آزمون عبور ترافیک سیستم اغلب «www.cloudflare.com: HttpRequestException» و
	// «www.gstatic.com: timeout» می‌داد در حالی که تونل کار می‌کرد: HTTP ساده (پورت 80) بی‌SNI است، راهبردهای شکستن TLS
	// (ByeDPI، مسیر گوگل حالت ترکیبی) روی آن کاری نمی‌کنند و فیلتر Host در ایران اتصال را می‌بندد یا به صفحهٔ فیلتر می‌برد.
	// با HTTPS نام در SNI است و همان راهی را می‌رود که مرورگر می‌رود.
	internal static readonly string[] Targets = { "https://www.cloudflare.com/cdn-cgi/trace", "https://1.1.1.1/cdn-cgi/trace", "https://www.gstatic.com/generate_204" };
	/// <summary>
	/// مقصدهای آزمون بعد از TUN برای این روش. Fenix (پروکسی HTTPS موزیلا) CONNECT با IP لفظی را رد می‌کند و فقط نام دامنه
	/// می‌پذیرد، پس مقصد 1.1.1.1 برای آن حذف می‌شود (همیشه بی‌جواب بود و سهم پاسخ‌ها را خراب می‌کرد)؛ بقیه همان Targets.
	/// </summary>
	internal static string[] TargetsFor(bool domainProxy) => domainProxy ? Targets.Where(u => !IsIpHost(u)).ToArray() : Targets;
	/// <summary>نگهبان (هر ۵ ثانیه، PassesDataAsync): trace کلادفلر و generate_204 گوگل، هر دو HTTPS.</summary>
	internal static readonly string[] WatchTargets = { "https://www.cloudflare.com/cdn-cgi/trace", "https://www.gstatic.com/generate_204" };
	/// <summary>IP واقعی پیش از تونل (بدون تونل در ایران): HTTP و HTTPS هر دو، چون هر کدام ممکن است بسته باشد.</summary>
	internal static readonly string[] RealIpTargets = { "http://www.cloudflare.com/cdn-cgi/trace", "https://www.cloudflare.com/cdn-cgi/trace", "https://1.1.1.1/cdn-cgi/trace" };
	internal static bool IsTrace(string url) => url.IndexOf("/cdn-cgi/trace", StringComparison.OrdinalIgnoreCase) >= 0;
	internal static bool IsIpHost(string url)
	{
		try { return Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.HostNameType == UriHostNameType.IPv4 || u.HostNameType == UriHostNameType.IPv6); }
		catch { return false; }
	}
	internal static string Short(string url) { try { return new Uri(url).Host; } catch { return url; } }

	internal static async Task<Probe> OneAsync(string url, bool trace, int timeoutMs, CancellationToken ct)
	{
		var p = new Probe { Target = url, ViaName = !IsIpHost(url) };
		try
		{
			// 0.11.6 fix (مورد ۴): کلاینت شمارنده (ProbeHttp) به‌جای HttpClient — بایت‌های این آزمون از سرعت‌سنج و پایش سلامت کم می‌شود.
			// مثل قبل: اتصال تازه (Connection: close)، بدون پروکسی سیستم، بدون دنبال کردن redirect، مهلت کل timeoutMs.
			string u = url + (url.Contains("?") ? "&" : "?") + "r=" + Environment.TickCount;
			var (status, body) = await ProbeHttp.OnceAsync(u, timeoutMs, ct).ConfigureAwait(false);
			if (trace)
			{
				p.Trace = Trace.Parse(body);
				p.Answered = p.Trace != null;
				if (!p.Answered) p.Error = "HTTP " + status;
			}
			else
			{
				p.Answered = status == 204;
				if (!p.Answered) p.Error = "HTTP " + status;
			}
		}
		catch (Exception ex) { p.Error = ex is TaskCanceledException || ex is OperationCanceledException ? "timeout" : ex.GetType().Name; }
		return p;
	}

	/// <summary>IP واقعی پیش از تونل: دو trace مستقل (با نام و با IP) هم‌زمان؛ اولی که جواب داد.</summary>
	internal static async Task<Trace> RealIpAsync(int timeoutMs)
	{
		var l = RealIpTargets.Select(u => OneAsync(u, true, timeoutMs, CancellationToken.None)).ToList();
		while (l.Count > 0)
		{
			var d = await Task.WhenAny(l).ConfigureAwait(false); l.Remove(d);
			if (d.Result.Trace != null) return d.Result.Trace;
		}
		return null;
	}
}

/// <summary>
/// 0.13.0 (field: ExpressVPN / Firefox VPN already connected, undetected): a foreign VPN that is up before RahVPN connects.
/// Its exit was measured as the «real IP before the tunnel», so a bypass through it looked like a leak of the user's own IP
/// (wrong E203 blame / demotion), and a rotated foreign exit could pass the Psiphon/ForeignExit rule as if RahVPN carried it.
/// Pure adapter classification (name/description/type injected by NetWatch); RahVPN's own TUN is never foreign, a down or
/// address-less adapter is not active, PPPoE and the built-in Teredo/ISATAP pseudo-interfaces are not VPNs, and host-only
/// virtual adapters (VMware/VirtualBox/Hyper-V/WSL/Docker) are not either. Split-tunnel VPNs count too: the baseline probe
/// may or may not ride them, so the measured exit is never trusted as the real IP while one is up.
/// </summary>
internal static class ForeignVpn
{
	internal sealed class Adapter { internal string Name, Description, Type; internal bool Up, HasAddress, RoutesInternet; }

	static readonly string[] Markers = {
		"expressvpn", "lightway", "mozilla vpn", "firefox vpn", "mullvad", "protonvpn", "proton vpn", "nordlynx", "nordvpn",
		"surfshark", "windscribe", "cyberghost", "ipvanish", "hotspot shield", "tunnelbear", "vyprvpn", "astrill", "ivpn",
		"private internet access", "pia-", "airvpn", "hide.me", "purevpn", "keepsolid", "strongvpn", "torguard", "psiphon",
		"lantern", "outline-tap", "tailscale", "zerotier", "cloudflarewarp", "cloudflare warp", "wireguard", "openvpn",
		"tap-windows", "wintun", "tun/tap", "vpn adapter", "vpn tunnel",
	};
	// Persistent adapters (Tailscale/ZeroTier mesh, leftover Wintun/TAP) stay Up with an address even when
	// disconnected: name+Up+address alone is a false positive (field 2027-01-01: Tailscale inactive, warning
	// every connection, and the poisoned baseline then broke the connection itself). A foreign VPN only counts
	// when it actually routes internet traffic (default or split-default route, from NetWatch); a split-tunnel
	// VPN without such a route cannot carry the baseline probe, so trusting the baseline is correct.
	static readonly string[] Mesh = { "tailscale", "zerotier" };
	internal static bool IsMesh(string name, string description) => Has((name ?? "") + " " + (description ?? ""), Mesh);
	internal static bool HasMarker(string name, string description) => Has((name ?? "") + " " + (description ?? ""), Markers);
	static readonly string[] Never = {
		"rahvpn", "teredo", "isatap", "6to4", "ip-https", "vmware", "virtualbox", "hyper-v", "vethernet", "wsl", "docker",
		"bluetooth", "wan miniport (pppoe)", "wan miniport (network monitor)", "wan miniport (ipv6)", "wan miniport (ip)",
	};
	static bool Has(string s, string[] keys) => s != null && keys.Any(k => s.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);

	/// <summary>Is this adapter an active foreign VPN (not RahVPN's own TUN, not a physical/PPPoE/host-only adapter)?</summary>
	internal static bool IsForeign(string name, string description, string type, bool up, bool hasAddress, bool routesInternet = true)
	{
		if (!up || !hasAddress) return false;
		if (!routesInternet) return false;
		string both = (name ?? "") + " " + (description ?? "");
		if (Has(both, Never)) return false;
		// Windows built-in VPN clients: WAN Miniport (PPTP/L2TP/SSTP/IKEv2) — PPPoE above is the user's own line, not a VPN
		if (Has(both, new[] { "wan miniport (pptp)", "wan miniport (l2tp)", "wan miniport (sstp)", "wan miniport (ikev2)" })) return true;
		if (Has(both, Markers)) return true;
		// a generic up tunnel interface with an address (another app's TUN) — physical types (Ethernet/Wireless80211) never count alone
		return string.Equals(type, "Tunnel", StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>Name of the first active foreign VPN adapter, or null (none / only RahVPN's own).</summary>
	internal static string Detect(IEnumerable<Adapter> adapters)
	{
		if (adapters == null) return null;
		foreach (var a in adapters)
			if (a != null && IsForeign(a.Name, a.Description, a.Type, a.Up, a.HasAddress, a.RoutesInternet))
				return string.IsNullOrEmpty(a.Name) ? a.Description : a.Name;
		return null;
	}
}

/// <summary>
/// 0.13.0: the pre-tunnel baseline, split in two. With no foreign VPN the measured exit is the user's real IP
/// (<see cref="Real"/>). With one up, the same measurement is that VPN's exit (<see cref="ForeignExit"/>) and the real IP
/// stays unknown (null) — the two must never be conflated in <see cref="TunCheck.Judge"/>.
/// </summary>
internal sealed class Baseline
{
	internal Trace Real, ForeignExit;
	internal string ForeignName;
	internal static Baseline Of(Trace measured, string foreignName) => new Baseline
	{
		ForeignName = foreignName,
		Real = foreignName == null ? measured : null,
		ForeignExit = foreignName == null ? null : measured,
	};
}

/// <summary>
/// v0.11.0: داوری آزمون «ترافیک سیستم از تونل رد شد؟» (E203) — جدا و بدون شبکه تا آزمون واحد داشته باشد (tools/tuntest).
/// باگ 0.11.0 آزمایشی: برای شاخهٔ NAT64 شرط «IP خروجی دقیقاً همان IP مسابقه» بود؛ دروازهٔ NAT64 چند IPv4 خروجی دارد و موتور
/// در صورت خطا به دروازهٔ بعدی می‌رود، پس IP خروجی تونل می‌تواند با IP مسابقه فرق کند در حالی که ترافیک واقعاً رد می‌شود.
/// حالا برای NAT64: موتور بعد از بالا آمدن TUN اتصال تازه گرفته باشد + خروجی ایران نباشد + IP واقعی شما (یا IPv6 خودتان) نباشد.
/// Pass 5: اتصال مستقیم بدون NAT64 (خروج از IP خود کاربر، طراحیِ روش) قید «خروجی غیرایرانی/غیر از IP واقعی» ندارد و فقط
/// عبور از موتور را می‌خواهد؛ Psiphon وقتی IP واقعی نامعلوم است با هر خروجی غیرایرانی قبول است.
/// تونل خراب (نشتی یا بی‌جواب) همچنان رد می‌شود. هر علت با نام معیار شروع می‌شود تا لاگ بگوید کدام معیار رد کرد.
/// </summary>
internal static class TunCheck
{
	/// <summary>
	/// v0.11.2: مسیر آزمون عبور ترافیک برای روش برنده. باگ (لاگ ایران، WireGuard + «WARP از داخل Psiphon»): این روش چون نامش
	/// psiphon دارد مسیر Psiphon و پنجرهٔ ۶۰ ثانیه می‌گرفت، در حالی که خروجی‌اش WARP است (warp=on)؛ بعد از «✓ وصل شد» تا یک
	/// دقیقه بی‌خبر در «راه‌اندازی تونل سراسری…» می‌ماند. حالا WARP از داخل Psiphon = مسیر Warp با پنجرهٔ ۲۵ ثانیه.
	/// </summary>
	/// <remarks>0.12.0-free-route (field log 2026-12-22, «کانفیگ رایگان» NL/FR: 24/24 answers, exit NL, still E203 «خروجی نه IP روش برنده بود
	/// نه وارپ»): the free xray balances the best + 3 warm backups, so the system traffic may leave from a backup server (another IP of the same
	/// country) — the Psiphon rule (any exit that is not the user's own IP, not Iran) fits it, not «exactly the race IP».</remarks>
	internal static TunPath PathFor(bool hybrid, bool engineDirect, bool psiphon, bool reverse, bool free = false, bool tor = false, bool domainProxy = false)
		=> tor ? TunPath.Tor : domainProxy ? TunPath.ForeignExit : hybrid ? TunPath.Hybrid : engineDirect ? TunPath.Engine : (psiphon && !reverse) || free ? TunPath.Psiphon : TunPath.Warp;
	/// <summary>0.13.0-test3: Cloudflare's trace «loc» for a Tor exit node.</summary>
	internal const string TorExitLoc = "T1";
	/// <summary>Post-TUN data-check window: Psiphon 60 s; Engine/Hybrid/ForeignExit and Tor 55 s (Tor circuits
	/// are slow to build — 25 s judged a working Tor tunnel dead); everything else 25 s.</summary>
	internal static int WindowMs(TunPath p) => (p == TunPath.Psiphon ? 60 : p == TunPath.Engine || p == TunPath.Hybrid || p == TunPath.ForeignExit || p == TunPath.Tor ? 55 : 25) * 1000;

	internal const string CritAnswer = "معیار پاسخ", CritExit = "معیار خروجی", CritEngine = "معیار شمارندهٔ موتور", CritDns = "معیار DNS";

	/// <summary>null یعنی ترافیک واقعاً از تونل رد شد؛ وگرنه علت کوتاه فارسی (با نام معیار).</summary>
	/// <param name="race">نتیجهٔ آزمون همین روش در مسابقه (پیش از TUN)</param>
	/// <param name="before">IP واقعی کاربر پیش از تونل (ممکن است null باشد)</param>
	/// <param name="now">آزمون از داخل TUN (null = بی‌جواب)</param>
	/// <param name="nat64">شاخهٔ Engine با دروازهٔ NAT64 فعال</param>
	/// <param name="conns0">شمارندهٔ اتصال موتور rah-outline درست بعد از بالا آمدن TUN (فقط Engine؛ ‎-1 = نامعلوم)</param>
	/// <param name="conns1">همان شمارنده بعد از آزمون</param>
	internal static string Judge(TunPath path, bool foreign, bool nat64, Trace race, Trace before, Trace now, long conns0, long conns1, Trace foreignExit = null)
	{
		if (now == null) return CritAnswer + ": درخواست آزمون از داخل تونل جواب نگرفت";
		bool ownIp = (path == TunPath.Engine && !nat64) || path == TunPath.Hybrid; // اتصال مستقیم بدون NAT64 / حالت ترکیبی: خروجی می‌تواند IP خود کاربر باشد
		if (foreign && !ownIp && string.Equals(now.Loc, "IR", StringComparison.OrdinalIgnoreCase)) return CritExit + ": خروجی ایران بود (ترافیک از تونل نرفت)";
		// 0.13.0 foreign VPN: the exit is exactly the foreign VPN's pre-connect exit → traffic bypassed RahVPN's TUN and rode
		// that VPN; it is not the user's real IP and not proof RahVPN carried anything. Own-IP paths (Direct/Hybrid) are exempt:
		// their engine dials out through whatever route exists, so the foreign exit is their expected exit (counter proves it).
		// warp=on is exempt too: the foreign VPN may itself be the WARP app and share the WARP exit pool with the method.
		if (!ownIp && !now.IsWarp && foreignExit != null && !string.IsNullOrEmpty(foreignExit.Ip) && now.Ip == foreignExit.Ip)
			return CritExit + ": خروجی همان خروجی VPN خارجیِ پیش از اتصال بود (ترافیک از کنار تونل RahVPN رفت)";
		switch (path)
		{
			case TunPath.Hybrid:
				// v0.12.0: هر خروجی (IP خود شما با مستقیم، IP وارپ، حتی ایران) درست است؛ فقط عبور از موتور ترکیبی لازم است
				return EngineCheck(conns0, conns1);
			case TunPath.Engine:
				{
					var e = EngineCheck(conns0, conns1);
					if (e != null) return e;
					// بدون NAT64 خروجی همان IP خود کاربر است (در اینترنت همراه ممکن است از استخر CGNAT هر بار IP دیگری باشد)
					if (!nat64) return null;
					// NAT64: موتور مقصد IPv6 بومی را رد می‌کند؛ خروجی IPv6 یعنی IPv6 خودِ شما (نشتی)
					if (now.Ip != null && now.Ip.Contains(":")) return CritExit + ": خروجی IPv6 خودِ شما بود (ترافیک از موتور نگذشت)";
					if (before != null && !string.IsNullOrEmpty(before.Ip) && now.Ip == before.Ip) return CritExit + ": خروجی همان IP واقعی شما بود";
					return null; // IP دروازه (ممکن است با IP مسابقه فرق کند: چند IPv4 خروجی یا دروازهٔ دیگر)
				}
			case TunPath.Psiphon:
				// Psiphon هر بار ممکن است از سرور دیگری خارج شود (E203 کاذب در 0.10.6)؛ کافی است IP با IP واقعی فرق کند
				if (race != null && now.Ip == race.Ip) return null;
				if (before == null || string.IsNullOrEmpty(before.Ip)) return null; // IP واقعی نامعلوم؛ خروجی ایرانی بالاتر رد شد
				if (now.Ip != before.Ip) return null;
				return CritExit + ": خروجی همان IP واقعی شما بود (نه Psiphon)";
			case TunPath.ForeignExit:
				{
					// Colleague-3 review: «foreign and not you» alone also passes a stale/other foreign route. Require positive proof
					// THIS engine carried traffic after the TUN came up (its SOCKS connection counter grew, Engines.SocksConnsAsync),
					// and treat an unknown real IP as inconclusive unless the exit is exactly the race IP.
					if (before != null && !string.IsNullOrEmpty(before.Ip) && now.Ip == before.Ip) return CritExit + ": خروجی همان IP واقعی شما بود";
					bool raceIp = race != null && !string.IsNullOrEmpty(race.Ip) && now.Ip == race.Ip;
					if (!raceIp && (before == null || string.IsNullOrEmpty(before.Ip)) && (foreignExit == null || string.IsNullOrEmpty(foreignExit.Ip)) && !(conns1 > conns0 && conns0 >= 0)) return CritExit + ": IP واقعی نامعلوم است؛ خروجی قابل داوری نیست";
					// Field 5badc1d: Ghost/Free SOCKS worked, exit foreign, still E203 — the SOCKS-conn counter is
					// sampled from active TCP connections and short probes open/close between polls, so it vetoed
					// real data. A foreign exit differing from the known real/foreign baseline (or the exact race
					// IP) is already positive proof; the counter no longer vetoes it.
					return null;
				}
			case TunPath.Tor:
				{
					// 0.13.0-test3: never Iran and never the user's own IP (filters) …
					if (string.Equals(now.Loc, "IR", StringComparison.OrdinalIgnoreCase)) return CritExit + ": خروجی ایران بود (ترافیک از Tor نرفت)";
					if (before != null && !string.IsNullOrEmpty(before.Ip) && now.Ip == before.Ip) return CritExit + ": خروجی همان IP واقعی شما بود (نه Tor)";
					// … plus a positive Tor signal: a Tor exit (loc=T1) or the race's own Tor exit IP — another foreign path (stale WARP, another
					// proxy, a leftover tunnel) has neither
					bool t1 = string.Equals(now.Loc, TorExitLoc, StringComparison.OrdinalIgnoreCase);
					bool raceIp = race != null && !string.IsNullOrEmpty(race.Ip) && now.Ip == race.Ip;
					if (!t1 && !raceIp) return CritExit + ": خروجی نه گره خروجی Tor (T1) بود نه IP مسابقهٔ Tor";
					// … and THIS tor carried a new stream after the TUN came up (its control-port counter). Counter not available at all
					// (control port did not open): only a T1 exit is accepted, not the race IP alone.
					if (conns0 < 0 && conns1 < 0) return t1 ? null : CritEngine + ": شمارندهٔ جریان‌های Tor خوانده نشد";
					return EngineCheck(conns0, conns1);
				}
			default:
				if ((race != null && now.Ip == race.Ip) || now.IsWarp) return null;
				return CritExit + ": خروجی نه IP روش برنده بود نه وارپ";
		}
	}

	/// <summary>موتور rah-outline بعد از بالا آمدن TUN اتصال تازه رد کرده باشد.</summary>
	internal static string EngineCheck(long conns0, long conns1)
	{
		if (conns0 < 0 || conns1 < 0) return CritEngine + ": شمارندهٔ موتور خوانده نشد";
		if (conns1 <= conns0) return CritEngine + ": موتور هیچ اتصالی از تونل نگرفت (ترافیک از کنار تونل رفت)";
		return null;
	}

	/// <summary>
	/// Pass 5: داوری یک جواب از هر مقصد. trace → Judge. فقط 204 (بدون اطلاعات خروجی) → برای مسیر Engine کافی است اگر موتور
	/// اتصال تازه رد کرده باشد (اثبات عبور از موتور)؛ برای Psiphon/WARP نه (خروجی نامعلوم، منتظر trace می‌مانیم).
	/// جواب از مقصد IP (بدون DNS) فقط وقتی کافی است که DNS از داخل تونل هم یک بار جواب داده باشد.
	/// </summary>
	internal static string Accept(TunPath path, bool foreign, bool nat64, Trace race, Trace before, Probe p, bool dnsOk, long conns0, long conns1, Trace foreignExit = null)
	{
		if (p == null || !p.Answered) return CritAnswer + ": درخواست آزمون از داخل تونل جواب نگرفت";
		string w = p.Trace != null ? Judge(path, foreign, nat64, race, before, p.Trace, conns0, conns1, foreignExit)
			: path == TunPath.Engine || path == TunPath.Hybrid ? EngineCheck(conns0, conns1)
			: CritExit + ": جواب بدون اطلاعات خروجی (منتظر trace)";
		if (w != null) return w;
		if (!p.ViaName && !dnsOk) return CritDns + ": DNS سیستم از داخل تونل هنوز جواب نداده";
		return null;
	}
}

/// <summary>
/// v0.11.0 (Pass 5): آزمون عبور ترافیک سیستم بعد از بالا آمدن TUN، وابسته به روش و مقاوم:
/// هر دور همهٔ مقصدها هم‌زمان (با مهلت جدا) + یک جستجوی DNS سیستم؛ دورها تا پایان پنجره تکرار می‌شوند و اولین جواب واقعی
/// که داوری را بگذراند کافی است. شمارندهٔ پایهٔ موتور اگر بار اول خوانده نشد، دوباره خوانده می‌شود (قبلاً ‎-1 تا آخر پنجره
/// می‌ماند و تونل سالم حتماً E203 می‌گرفت). تونل مرده (هیچ جواب) یا نشتی همچنان رد می‌شود.
/// </summary>
internal sealed class TunVerify
{
	internal TunPath Path; internal bool Foreign, Nat64; internal Trace Race, Before;
	/// <summary>0.13.0: pre-connect exit of a foreign VPN that was already up (Baseline.ForeignExit); null = none. Never the real IP.</summary>
	internal Trace ForeignExit;
	/// <summary>شمارندهٔ اتصال موتور (فقط مسیر Engine؛ null برای بقیه).</summary>
	internal Func<CancellationToken, Task<long>> Conns;
	/// <summary>sing-box بسته شد؟ (پایان زودهنگام)</summary>
	internal Func<bool> Dead = () => false;
	/// <summary>جستجوی DNS سیستم (true = جواب داد).</summary>
	internal Func<int, Task<bool>> Dns = DefaultDns;
	internal string[] Targets = TunProbe.Targets;
	internal int WindowMs = 40000, TryMs = 10000, GapMs = 1000;
	/// <summary>v0.11.2: گزارش هر دور بعد از اولی (قبلاً تا پایان پنجره هیچ خطی در لاگ نمی‌آمد و اتصال «گیر» به نظر می‌رسید).</summary>
	internal Action<string> Progress; internal int ProgressEveryMs = 5000; long lastProgress = -1;

	// نتیجه برای لاگ/پیام E203
	internal Trace Last; internal long C0 = -1, C1 = -1; internal int Rounds, Answers, Sent; internal bool DnsOk; internal string Why;
	internal readonly Dictionary<string, string> LastError = new Dictionary<string, string>();
	/// <summary>Per-host answered/total across all rounds (the last round's error alone contradicted 18/20 in the test8 field log).</summary>
	internal readonly Dictionary<string, (int Answered, int Total)> HostCounts = new Dictionary<string, (int, int)>();
	internal string HostSummary() => string.Join("، ", HostCounts.Select(kv => $"{kv.Key}: {kv.Value.Answered}/{kv.Value.Total}" + (LastError.TryGetValue(kv.Key, out var e) && kv.Value.Answered < kv.Value.Total ? " (" + e + ")" : "")));
	/// <summary>Tor needs at least this many answered probes before «connected» (test8 field: accepted on 1 round, 1/3).</summary>
	internal const int MinAnswers = 2;
	internal int Accepted; readonly System.Collections.Generic.HashSet<Probe> acceptedProbes = new System.Collections.Generic.HashSet<Probe>();
	CancellationTokenSource probeCts;
	bool NoteAccepted(Probe p) { if (p != null && acceptedProbes.Add(p)) Accepted++; return Accepted >= MinAnswers; }

	internal static async Task<bool> DefaultDns(int timeoutMs)
	{
		try
		{
			var q = System.Net.Dns.GetHostAddressesAsync("www.google.com");
			return await Task.WhenAny(q, Task.Delay(timeoutMs)).ConfigureAwait(false) == q && q.Status == TaskStatus.RanToCompletion && q.Result.Length > 0;
		}
		catch { return false; }
	}

	async Task<long> ReadConns(CancellationToken ct)
	{
		try { return Conns == null ? 0 : await Conns(ct).ConfigureAwait(false); } catch (OperationCanceledException) { throw; } catch { return -1; }
	}

	async Task RefreshConns(CancellationToken ct)
	{
		long n = await ReadConns(ct).ConfigureAwait(false);
		if (C0 < 0) C0 = n; else if (n >= 0) C1 = n;
	}

	/// <summary>
	/// 0.13.0 (owner 2026-12-29, field log: TUN up 18:10:42, «connected» 13 s later): probe waves overlap. A new wave (every target + a system DNS
	/// lookup) starts every WaveMs while earlier waves are still in flight (at most MaxWaves at once), so one stalled round no longer holds the
	/// verdict for TryMs; the first answer that passes the judge wins. Each probe keeps its full TryMs timeout (slow Iranian networks) and the
	/// window is unchanged. A 204-only answer is still accepted only once the traces of its own wave are done and none showed a leak.
	/// </summary>
	internal int WaveMs = 1000, MaxWaves = 4;
	sealed class Wave { internal int Pending; internal Probe AnswerOnly, DnsWait; internal string ExitBad; internal bool Done; }

	/// <summary>trace خروجی (یا trace مسابقه وقتی فقط 204 جواب داد) اگر قبول شد؛ null اگر تا پایان پنجره قبول نشد (Why = علت).</summary>
	internal async Task<Trace> RunAsync(CancellationToken ct)
	{
		Accepted = 0; acceptedProbes.Clear(); probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		var sw = System.Diagnostics.Stopwatch.StartNew();
		if (Conns != null) C0 = C1 = await ReadConns(ct).ConfigureAwait(false);
		var pending = new Dictionary<Task<Probe>, Wave>();
		var waves = new List<Wave>();
		long nextWave = 0;
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			long now = sw.ElapsedMilliseconds;
			int live = waves.Count(w => !w.Done);
			if (now < WindowMs && now >= nextWave && live < Math.Max(1, MaxWaves))
			{
				if (Conns != null && C0 < 0) C0 = C1 = await ReadConns(ct).ConfigureAwait(false);
				Rounds++;
				if (Rounds > 1 && (lastProgress < 0 || now - lastProgress >= ProgressEveryMs)) try { lastProgress = now; Progress?.Invoke($"آزمون عبور ترافیک سیستم: دور {Rounds} ({now / 1000} از {WindowMs / 1000} ثانیه)؛ تا حالا جواب {Answers}/{Sent}" + (HostCounts.Count > 0 ? "؛ " + HostSummary() : "")); } catch { }
				int left = (int)(WindowMs - now);
				int tmo = Math.Max(1500, Math.Min(TryMs, left));
				var w = new Wave(); waves.Add(w);
				foreach (var u in Targets) { pending[TunProbe.OneAsync(u, TunProbe.IsTrace(u), tmo, probeCts.Token)] = w; w.Pending++; Sent++; }
				if (!DnsOk)
				{
					var dq = Dns(Math.Min(tmo, 5000));
					pending[dq.ContinueWith(t => new Probe { Target = DnsTarget, Answered = t.Status == TaskStatus.RanToCompletion && t.Result }, TaskScheduler.Default)] = w; w.Pending++;
				}
				nextWave = now + Math.Max(100, WaveMs);
				if (w.Pending == 0) w.Done = true;
			}
			if (pending.Count == 0)
			{
				if (sw.ElapsedMilliseconds >= WindowMs || Dead()) break;
				int wait = (int)Math.Max(1, Math.Min(Math.Max(GapMs, 1), nextWave - sw.ElapsedMilliseconds));
				await Task.Delay(wait, ct).ConfigureAwait(false);
				continue;
			}
			// Poll the engine counter while probes run: a SOCKS connection to this engine may open and close between answers
			// (ForeignExit proof), so sampling only after an answer would miss it. The tick also starts the next wave on time.
			var tick = Task.Delay(100, ct);
			var any = await Task.WhenAny(pending.Keys.Cast<Task>().Concat(new Task[] { tick })).ConfigureAwait(false);
			if (any == tick) { if (Conns != null) await RefreshConns(ct).ConfigureAwait(false); if (Dead()) break; continue; }
			var d = (Task<Probe>)any; var wv = pending[d]; pending.Remove(d); wv.Pending--;
			var p = d.Result;
			if (p.Target == DnsTarget)
			{
				if (p.Answered) DnsOk = true;
				if (DnsOk) { var r = Recheck(waves); if (r != null) return r; }
			}
			else
			{
				string host = TunProbe.Short(p.Target);
				HostCounts.TryGetValue(host, out var hc); HostCounts[host] = (hc.Answered + (p.Answered ? 1 : 0), hc.Total + 1);
				if (!p.Answered) LastError[host] = p.Error ?? "?";
				else
				{
					Answers++;
					if (p.Trace != null) Last = p.Trace;
					if (p.ViaName) DnsOk = true;
					if (Conns != null) await RefreshConns(ct).ConfigureAwait(false);
					// trace از مقصد IP که فقط منتظر DNS بود: حالا که جواب با نام (DNS) رسید، بی‌درنگ دوباره داوری می‌شود
					if (DnsOk) { var r = Recheck(waves); if (r != null) return r; }
					if (p.Trace == null) wv.AnswerOnly ??= p;
					else
					{
						Why = TunCheck.Accept(Path, Foreign, Nat64, Race, Before, p, DnsOk, C0, C1, ForeignExit);
						if (Why == null && NoteAccepted(p)) { probeCts?.Cancel(); return p.Trace; }
						if (Why == null) Why = TunCheck.CritAnswer + $": هنوز {Accepted}/{MinAnswers} جواب پذیرفته";
						if (Why.StartsWith(TunCheck.CritExit, StringComparison.Ordinal)) wv.ExitBad = Why;
						else if (Why.StartsWith(TunCheck.CritDns, StringComparison.Ordinal)) wv.DnsWait = p;
					}
				}
			}
			if (wv.Pending == 0 && !wv.Done)
			{
				wv.Done = true;
				// جواب بدون trace (204) در مسیر Engine فقط وقتی کافی است که trace همین دور نشتی نشان نداده باشد
				if (wv.AnswerOnly != null)
				{
					if (wv.ExitBad != null) Why = wv.ExitBad;
					else
					{
						if (Conns != null) await RefreshConns(ct).ConfigureAwait(false);
						Why = TunCheck.Accept(Path, Foreign, Nat64, Race, Before, wv.AnswerOnly, DnsOk, C0, C1, ForeignExit);
						if (Why == null && NoteAccepted(wv.AnswerOnly)) { probeCts.Cancel(); return Last ?? Race; }
						if (Why == null) Why = TunCheck.CritAnswer + $": هنوز {Accepted}/{MinAnswers} جواب پذیرفته";
					}
				}
				if (Answers == 0) Why = TunCheck.CritAnswer + ": هیچ مقصدی از داخل تونل جواب نداد" + (DnsOk ? " (DNS جواب داد، اتصال نه)" : " (DNS هم از داخل تونل جواب نداد)");
			}
			if (Dead()) break;
		}
		Why ??= TunCheck.CritAnswer + ": درخواست آزمون از داخل تونل جواب نگرفت";
		return null;
	}
	const string DnsTarget = "dns:system";

	/// <summary>DNS just got proven: a trace of any live wave that only waited for it is judged again at once.</summary>
	Trace Recheck(List<Wave> waves)
	{
		foreach (var w in waves)
		{
			if (w.DnsWait == null || w.ExitBad != null) continue;
			var p = w.DnsWait; w.DnsWait = null;
			Why = TunCheck.Accept(Path, Foreign, Nat64, Race, Before, p, DnsOk, C0, C1, ForeignExit);
			if (Why == null && NoteAccepted(p)) { probeCts?.Cancel(); return p.Trace; }
			if (Why == null) Why = TunCheck.CritAnswer + $": هنوز {Accepted}/{MinAnswers} جواب پذیرفته";
		}
		return null;
	}

	/// <summary>خلاصهٔ آزمون برای پیام E203 و لاگ: دورها، جواب‌ها، خطای هر مقصد، DNS، شمارندهٔ موتور.</summary>
	internal string Summary()
	{
		string errs = HostCounts.Count == 0 ? "" : "؛ " + HostSummary();
		return $"{Rounds} دور، جواب {Answers}/{Sent}، DNS {(DnsOk ? "بله" : "نه")}" + (Conns != null ? $"، اتصال‌های موتور {C0}→{C1}" : "") + errs;
	}
}
