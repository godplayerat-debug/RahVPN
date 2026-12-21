using System;
using System.Linq;

namespace Rah;

/// <summary>
/// 0.12.0-cf (user's decision 2026-12-21): «مسیر کلادفلر» as a MANUAL option combined with another method. Sites hosted on Cloudflare (destination
/// in Cloudflare's published ranges, TCP 80/443) go to a clean Cloudflare edge IP through ByeDPI with their own SNI (rah-outline -mode cf, the
/// «Cloudflare front»); everything else, and every edge failure, goes through the chosen method's tunnel. Offered for every manual mode
/// (WARP/WireGuard, MASQUE, Psiphon, Outline, Direct with its NAT64/Psiphon branches, foreign exit); NOT in Auto (unchanged) and not in Hybrid
/// or the serverless Direct branch, which have the route built in. A combined method is not «Direct» (only the serverless Direct is).
/// Pure logic (no WinForms, no disk) so tools/cftest can check it.
/// </summary>
internal static class CfPlan
{
	internal const string Off = "off", On = "on";
	/// <summary>SOCKS port of the Cloudflare front (its ciadpi listens on the next port). Free: 10812-10821, 10840-10866, 10870/10872 are taken.</summary>
	internal const int FrontPort = 10880;
	/// <summary>Cloudflare's published ranges (www.cloudflare.com/ips-v4 + ips-v6, 2026-12-19) — the same list as the engine
	/// (src/outline/cloudflare.go; CI compares it with rah-outline -print-cloudflare-ranges).</summary>
	internal static readonly string[] Ranges =
	{
		"173.245.48.0/20", "103.21.244.0/22", "103.22.200.0/22", "103.31.4.0/22", "141.101.64.0/18", "108.162.192.0/18",
		"190.93.240.0/20", "188.114.96.0/20", "197.234.240.0/22", "198.41.128.0/17", "162.158.0.0/15", "104.16.0.0/13",
		"104.24.0.0/14", "172.64.0.0/13", "131.0.72.0/22",
		"2400:cb00::/32", "2606:4700::/32", "2803:f800::/32", "2405:b500::/32", "2405:8100::/32", "2a06:98c0::/29", "2c0f:f248::/32",
	};
	/// <summary>Web ports the edge serves (sing-box sends only these to the front).</summary>
	internal static readonly int[] Ports = { 80, 443 };

	/// <summary>Manual modes that offer the combination (never Auto; Hybrid has the route built in).</summary>
	internal static bool Offered(Mode m) => m is Mode.Foreign or Mode.WireGuard or Mode.Masque or Mode.Psiphon or Mode.Outline or Mode.Direct;
	/// <summary>Settings key of the choice for mode m (methods.txt), null when not offered.</summary>
	internal static string Key(Mode m) => Offered(m) ? "cf." + m.ToString().ToLowerInvariant() : null;
	internal static readonly string[] Keys = Enum.GetValues(typeof(Mode)).Cast<Mode>().Where(Offered).Select(Key).ToArray();

	/// <summary>
	/// Does the connected method run combined with the Cloudflare front? Only when the user turned it on for this manual mode, and not for a
	/// method that already has the route inside its own engine (Hybrid, the serverless Direct branch).
	/// </summary>
	internal static bool Combined(Mode m, string choice, bool hybrid, bool pureDirect) => Offered(m) && choice == On && !hybrid && !pureDirect;

	/// <summary>Arguments of the front: rah-outline -mode cf with the chosen method's SOCKS as the fallback; its clean IPs per network.</summary>
	internal static string FrontArgs(int fallbackPort, string ciadpiExe, string dir, string netKey)
		=> $"-mode cf -listen 127.0.0.1:{FrontPort} -cf-fallback 127.0.0.1:{fallbackPort} -direct-strategy auto -ciadpi \"{ciadpiExe}\""
			+ $" -cache \"{dir}\\strategy\" -cf-cache \"{dir}\\cf-{netKey}.txt\"";

	/// <summary>Log name of the front (logs\cf-front.log) and its own folder under id\ (strategy memory + clean IPs per network).</summary>
	internal const string LogName = "cf-front";
	/// <summary>How long StartTun waits for the front's SOCKS port (it is ready at once; its scan runs in the background).</summary>
	internal const int ReadyWaitMs = 4000;
	/// <summary>
	/// Fix (CI 50738275278: engine-kill recovery 12.2 s, gate 5 s): in a recovery (EngineRecovery → StartTunForRecovery) the front gets at most
	/// this long (port free + SOCKS ready) before the TUN comes back; not up by then → the method alone until the next TUN start (logged).
	/// </summary>
	internal const int RecoveryReadyWaitMs = 1000;
	/// <summary>How long StartTun may wait for the front: 0 when it is not wanted (option off: never waited for), bounded in a recovery.</summary>
	internal static int FrontWaitMs(bool want, bool recovery) => !want ? 0 : recovery ? RecoveryReadyWaitMs : ReadyWaitMs;
	/// <summary>Does StartTun touch the front at all? Only when it is wanted or one is running (to stop it); option off and none running → no.</summary>
	internal static bool Touches(bool want, bool running) => want || running;

	/// <summary>
	/// Does the front run for this connected method? <see cref="Combined"/>, and not in split «only these through the tunnel»: there sing-box
	/// drops the Cloudflare rule (other apps stay direct), so a front would serve nothing.
	/// </summary>
	internal static bool Runs(Mode m, string choice, bool hybrid, bool pureDirect, bool onlySplit) => Combined(m, choice, hybrid, pureDirect) && !onlySplit;

	/// <summary>Direct mode with the exit «مستقیم (بدون سرور)»: the only branch is direct-pure, which has the route built in (the row changes nothing).</summary>
	internal static bool BuiltIn(Mode m, string directBranch) => m == Mode.Direct && directBranch == "direct";

	internal enum Step { None, Start, Keep, Restart, Stop }
	/// <summary>
	/// What StartTun does with the front for the method on fallbackPort: keep a live front of the same method (recovery, TUN restart), restart
	/// a dead one or one of another method (TunGate moved to the next method), stop it when this method does not want it.
	/// </summary>
	internal static Step FrontStep(bool want, bool running, bool alive, int runningFor, int fallbackPort)
		=> !want ? (running ? Step.Stop : Step.None)
			: !running ? Step.Start
			: alive && runningFor == fallbackPort ? Step.Keep : Step.Restart;

	/// <summary>Port sing-box sends Cloudflare's ranges to: the front only when it is up (a front that did not start → the method alone).</summary>
	internal static int ConfigPort(bool frontUp) => frontUp ? FrontPort : 0;

	/// <summary>A dead front of a combined connection is an engine death (ProcessHealth → recovery, which brings the front back in StartTun).</summary>
	internal static bool FrontDead(bool running, bool exited) => running && exited;

	/// <summary>Title shown for a method: combined → «WireGuard + مسیر کلادفلر»; never «مستقیم» (only the serverless Direct is Direct).</summary>
	internal static string Title(string methodTitle, bool combined)
	{
		if (!combined) return methodTitle;
		// defensive: a combined method's exit is the method's tunnel for everything but the edge, so «اتصال مستقیم» would be a false label
		methodTitle = (methodTitle ?? "").Replace("اتصال مستقیم", "ByeDPI").Replace("مستقیم", "ByeDPI");
		return methodTitle + " + مسیر کلادفلر";
	}

	/// <summary>Log line when the front came up for a method.</summary>
	internal static string UpLine(string method, int fallbackPort, double sec)
		=> $"مسیر کلادفلر روشن: سایت‌های پشت کلادفلر از IP تمیز کلادفلر + ByeDPI (بی‌سرور، پورت {FrontPort})؛ بقیه و هر شکست از {method} (پورت {fallbackPort})، {sec:0.0} ثانیه";
}
