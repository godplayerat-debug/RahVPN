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
		string dir = EnginesDirOf(Dir(exe), name);
		if (Same(dir, ours)) return Kind.Ours;
		if (!string.Equals(Name(dir), "engines", StringComparison.OrdinalIgnoreCase)) return Kind.Foreign;
		bool rah; try { rah = exists(Join(dir, Marker)); } catch { rah = false; }
		if (!rah) return Kind.Foreign;
		bool live; try { live = appLive(Dir(dir)); } catch { live = true; } // unsure → leave it alone
		return live ? Kind.LiveRah : Kind.OrphanRah;
	}

	/// <summary>
	/// 0.13.0-test2 (E404/E405 review, Tor): the Tor Expert Bundle runs tor.exe from engines\tor and lyrebird.exe from
	/// engines\tor\pluggable_transports. Their folder was compared to the engines folder as-is, so a stray tor / lyrebird (crash, dirty exit)
	/// was «foreign»: never killed, never counted, and it kept SOCKS port 10880 so the next Tor connect failed. Only these two names, only
	/// in exactly that layout, map to the engines folder; Tor Browser's own tor.exe (…\TorBrowser\Tor\tor.exe) stays foreign by the
	/// usual «engines» + marker rule.
	/// </summary>
	internal static string EnginesDirOf(string dir, string name)
	{
		if (string.Equals(name, "tor", StringComparison.OrdinalIgnoreCase) && string.Equals(Name(dir), TorDir, StringComparison.OrdinalIgnoreCase)) return Dir(dir);
		if (string.Equals(name, "lyrebird", StringComparison.OrdinalIgnoreCase) && string.Equals(Name(dir), PtDir, StringComparison.OrdinalIgnoreCase)
			&& string.Equals(Name(Dir(dir)), TorDir, StringComparison.OrdinalIgnoreCase)) return Dir(Dir(dir));
		return dir;
	}
	internal const string TorDir = "tor", PtDir = "pluggable_transports";

	/// <summary>
	/// 0.13.0-test2 (E405 false positives): what is still left of the last tunnel after the teardown grace. EnsureClean reported E405 on its
	/// FIRST look, while Wintun removes the RahVPN adapter asynchronously (TunTeardown.GraceMs) and dropped race engines were still being
	/// disposed in the background. Now: look again every stepMs up to graceMs, and longer (up to pendingCapMs) while our own tracked disposals
	/// are still running; null = clean. A failing check counts as «something left».
	/// </summary>
	internal static string Settle(Func<string> leftovers, Func<bool> pending, Action<int> sleep, int graceMs, int pendingCapMs, int stepMs)
	{
		string Look() { try { return leftovers(); } catch { return "?"; } }
		bool Busy() { try { return pending(); } catch { return false; } }
		string left = Look();
		for (int waited = 0; left != null && (waited < graceMs || (waited < pendingCapMs && Busy())); waited += stepMs)
		{
			sleep(stepMs);
			left = Look();
		}
		return left;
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
