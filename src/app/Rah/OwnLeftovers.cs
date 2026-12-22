using System;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.12.0-proxy-conflict (owner report 2026-12-21: E203 «…اگر VPN/پروکسی دیگری روشن است آن را ببندید» and intermittent no-connect while no
/// other proxy ran; MLM VPN's xray on 127.0.0.1:20085/20808/20809, socksproxy.exe on 8123, Tailscale, warp-svc and a stale WinINET
/// ProxyServer with ProxyEnable=0 on the PC). RahVPN has no «foreign proxy» detector: the only text that says «close another VPN/proxy» is
/// <see cref="PostTun.HintLeak"/>, shown when the in-tunnel check's exit equals the «real IP before the tunnel» (or is Iran). It never reads
/// the WinINET proxy keys (ProxyEnable/ProxyServer), local listeners or other adapters. The false positive came from RahVPN's OWN leftovers:
///   • the «real IP before the tunnel» probe started at the very top of ConnectAsync — before the race's KillStrays/EnsureClean — so with a
///     leftover RahVPN TUN (previous session, crashed run, a reconnect whose teardown was not complete) it measured that old tunnel's exit.
///     The new tunnel of the same method (Psiphon, NAT64 gateway) exits from the same IP → «exit = your real IP» → leak → «close other proxy».
///   • KillStrays/CountOurs saw only engines from THIS install's engines folder (+ rah-outline). The owner runs builds from several folders
///     (C:\RahVPN-test\…); an orphan aether/sing-box/xray/psiphon from another RahVPN folder kept the fixed method ports (E108, engines cannot
///     bind → intermittent no-connect) and, for sing-box, the RahVPN TUN itself (E405 cleanup could not remove it).
/// Now an engine is RahVPN's own when it runs from our engines folder, or from another RahVPN engines folder (a folder named «engines» that
/// holds rah-outline.exe, which only RahVPN ships) whose app is no longer running. Everything else — MLM VPN's xray, socksproxy.exe,
/// Tailscale, warp-svc, any other sing-box — is foreign and never touched. Pure (paths and lookups injected); tests in tools/racetest,
/// mutants in tools/racemutants.ps1 ('own').
/// </summary>
internal static class OwnLeftovers
{
	internal enum Kind { Foreign, Ours, OrphanRah, LiveRah }

	/// <summary>File that marks a RahVPN engines folder (RahVPN's own Go engine; no other product ships it).</summary>
	internal const string Marker = "rah-outline.exe";

	static string Trim(string p) => (p ?? "").TrimEnd('\\', '/');
	/// <summary>Folder of a path, for both separators (the test runs on any OS).</summary>
	internal static string Dir(string p)
	{
		p = Trim(p); int i = Math.Max(p.LastIndexOf('\\'), p.LastIndexOf('/'));
		return i <= 0 ? "" : p.Substring(0, i);
	}
	internal static string Name(string p) { p = Trim(p); int i = Math.Max(p.LastIndexOf('\\'), p.LastIndexOf('/')); return i < 0 ? p : p.Substring(i + 1); }
	static string Join(string d, string n) => d + (d.Contains("\\") ? "\\" : "/") + n;
	static bool Same(string a, string b) => string.Equals(Trim(a), Trim(b), StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// Whose engine is this process? exe = its full path (null = unreadable), name = process name without .exe, ours = this install's engines
	/// folder, exists = file check, appLive = is a RahVPN app (not an engine) running from this install root right now.
	/// </summary>
	internal static Kind Classify(string exe, string name, string ours, Func<string, bool> exists, Func<string, bool> appLive)
	{
		// rah-outline is RahVPN's alone: any copy is ours (unchanged since v0.11.0)
		if (string.Equals(name, "rah-outline", StringComparison.OrdinalIgnoreCase)) return Kind.Ours;
		if (string.IsNullOrEmpty(exe)) return Kind.Foreign;
		string dir = Dir(exe);
		if (Same(dir, ours)) return Kind.Ours;
		if (!string.Equals(Name(dir), "engines", StringComparison.OrdinalIgnoreCase)) return Kind.Foreign;
		bool rah; try { rah = exists(Join(dir, Marker)); } catch { rah = false; }
		if (!rah) return Kind.Foreign;
		bool live; try { live = appLive(Dir(dir)); } catch { live = true; } // unsure → leave it alone
		return live ? Kind.LiveRah : Kind.OrphanRah;
	}

	/// <summary>Kill (and count as a leftover) only our engines and orphans of another RahVPN folder; never a foreign or live one.</summary>
	internal static bool Removable(Kind k) => k == Kind.Ours || k == Kind.OrphanRah;

	/// <summary>
	/// The «real IP before the tunnel» is measured only after RahVPN's own leftovers (TUN, routes, engines) are gone: leftovers() → cleanup()
	/// first, then measure(). Otherwise the probe can go through the previous RahVPN tunnel and its exit is later taken for «your real IP».
	/// </summary>
	internal static async Task<T> MeasureAfterCleanup<T>(Func<bool> leftovers, Action cleanup, Func<Task<T>> measure)
	{
		bool left; try { left = leftovers(); } catch { left = true; }
		if (left) try { cleanup(); } catch { }
		return await measure().ConfigureAwait(false);
	}
}
