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

	/// <summary>Title shown for a combined method («WireGuard + مسیر کلادفلر»); never «مستقیم».</summary>
	internal static string Title(string methodTitle) => methodTitle + " + مسیر کلادفلر";
}
