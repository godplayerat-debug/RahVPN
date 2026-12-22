using System;
using System.Linq;

namespace Rah;

/// <summary>
/// 0.12.1-opera (owner's request 2026-12-22): «Opera» as a manual, non-Iranian exit — exactly where «کانفیگ رایگان» is an exit:
/// Outline / Direct «راه خروج», WireGuard / MASQUE «اتصال WARP», hybrid «اتصال WARP» and «بخش اتصال مستقیم». Never in «خودکار».
/// The engine is opera-proxy (Alexey71/opera-proxy v1.33.0, MIT; a fork of Snawoot/opera-proxy): it signs in to Opera's free
/// SurfEasy proxy service and serves it as a local SOCKS5 proxy (-socks-mode). It ALWAYS dials out through the chosen method's own
/// SOCKS (-proxy socks5://127.0.0.1:&lt;method&gt;): the API sign-in, the endpoint discovery and every proxied connection go inside
/// rah-outline's bypass / WARP, so the filter never sees an Opera connection. -bootstrap-dns= (empty) turns off its own DoH bootstrap
/// (which would dial 1.1.1.3 / 8.8.8.8 directly): the API name is resolved by the method (SOCKS5 with a host name).
/// Start-up through another SOCKS took ~60 s for EU in the owner's test → a generous ready window (<see cref="StartSec"/>).
/// </summary>
internal static class OperaPlan
{
	/// <summary>Id of the Opera exit in every manual route list (Methods.Branches / DirectModeBranches / WarpRoutes / HybridDirectRoutes).</summary>
	internal const string Id = "opera";
	internal const string Exe = "opera-proxy.exe";
	internal const string Repo = "Alexey71/opera-proxy", Version = "1.33.0";
	/// <summary>methods.txt key of the Opera region (one setting for every Opera exit, like free.country).</summary>
	internal const string RegionKey = "opera.region";
	internal const string DefaultRegion = "EU";
	/// <summary>Opera's three regions (opera-proxy -country): Europe (default), Asia, Americas.</summary>
	internal static readonly (string Code, string Title, string Desc)[] Regions =
	{
		("EU", "اروپا (پیش‌فرض)", "سرورهای Opera در اروپا؛ معمولاً نزدیک‌ترین و سریع‌ترین"),
		("AS", "آسیا", "سرورهای Opera در آسیا"),
		("AM", "آمریکا", "سرورهای Opera در قارهٔ آمریکا"),
	};
	/// <summary>Saved region → one of <see cref="Regions"/> (anything else = EU).</summary>
	internal static string Region(string saved)
	{
		var c = (saved ?? "").Trim().ToUpperInvariant();
		return Regions.Any(r => r.Code == c) ? c : DefaultRegion;
	}
	internal static string Title(string code) { var c = Region(code); return Regions.First(r => r.Code == c).Title; }

	/// <summary>
	/// Ports. Opera's SOCKS (what the TUN uses) per exit, and the method under it where it is not an existing engine port:
	/// Outline / Direct bypass (rah-outline, ciadpi on +1), hybrid «مستقیم» bypass. WARP under Opera is the ordinary «wg» (10813) /
	/// «masque» (10812) / «hybrid-wg» (10864) engine on its own port.
	/// </summary>
	internal const int OutlinePort = 10932, DirectPort = 10934, WarpPort = 10936, HybridWarpPort = 10938, HybridUpPort = 10940;
	internal const int OutlineVia = 10942, DirectVia = 10944, HybridUpVia = 10948;
	/// <summary>Every Opera port (WaitPortsFree, the hybrid's fixed port list).</summary>
	internal static readonly int[] AllPorts = { OutlinePort, DirectPort, WarpPort, HybridWarpPort, HybridUpPort, OutlineVia, DirectVia, DirectVia + 1, HybridUpVia, HybridUpVia + 1 };

	/// <summary>opera-proxy arguments: SOCKS on <paramref name="port"/>, every dial-out through the method's SOCKS on <paramref name="via"/>.</summary>
	internal static string Args(int port, int via, string region)
		=> $"-country {Region(region)} -socks-mode -bind-address 127.0.0.1:{port} -proxy socks5://127.0.0.1:{via} -bootstrap-dns= -init-retry-interval {InitRetrySec}s -verbosity 20";
	internal const int InitRetrySec = 3;
	/// <summary>SOCKS port opera-proxy dials through (its -proxy), 0 = none (a direct Opera connection — never built).</summary>
	internal static int ViaOf(string args)
	{
		const string k = "-proxy socks5://127.0.0.1:";
		int i = (args ?? "").IndexOf(k, StringComparison.Ordinal); if (i < 0) return 0;
		var rest = args.Substring(i + k.Length); int e = rest.IndexOf(' ');
		return int.TryParse(e < 0 ? rest : rest.Substring(0, e), out int p) ? p : 0;
	}

	/// <summary>Seconds Opera gets to answer through its method once the method is up (sign-in + discovery + server pick through it).</summary>
	internal const int StartSec = 150;
	/// <summary>Race deadline added when a manual exit of the mode is Opera (the method first, then Opera's ~60 s start).</summary>
	internal const int ExtraSec = 150;

	/// <summary>Is a manual exit of this mode Opera? (route = Methods.Route for the WARP / hybrid keys.)</summary>
	internal static bool Chosen(Mode m, string outlineBranch, string directBranch, Func<string, string> route) => m switch
	{
		Mode.Outline => outlineBranch == Id,
		Mode.Direct => directBranch == Id,
		Mode.WireGuard => route("wg.route") == Id,
		Mode.Masque => route("masque.route") == Id,
		Mode.Hybrid => route("hybrid.warp") == Id || route("hybrid.direct") == Id,
		_ => false,
	};
	internal static int ExtraFor(Mode m, string outlineBranch, string directBranch, Func<string, string> route) => Chosen(m, outlineBranch, directBranch, route) ? ExtraSec : 0;

	/// <summary>Opera's exit must be a known non-Iranian country (Opera never has Iranian servers; IR = the method leaked).</summary>
	internal static bool ExitOk(string loc)
	{
		var l = (loc ?? "").Trim().ToUpperInvariant();
		if (l.Length != 2 || l == "XX" || l == "T1") return false;
		return l != "IR";
	}

	/// <summary>Title of a method with Opera on top («WireGuard + Opera»); never «مستقیم».</summary>
	internal static string TitleOver(string under) => (string.IsNullOrEmpty(under) ? "روش" : under) + " + Opera";

	internal const string OperaNoStart = "E134", OperaWrongExit = "E135", OperaExited = "E136";
}
