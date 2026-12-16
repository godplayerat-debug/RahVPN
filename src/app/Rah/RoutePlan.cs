using System;
using System.Collections.Generic;
using System.Linq;

namespace Rah;

/// <summary>یک موتور aether (یا rah-outline برای بالادست NAT64) در برنامهٔ مسیر؛ بدون وابستگی به ویندوز تا آزمون واحد داشته باشد.</summary>
internal sealed class PlanItem
{
	internal readonly string Name, Args, Region; internal readonly int Port, Delay;
	internal PlanItem(string name, string args, int port, int delay = 0, string region = null) { Name = name; Args = args; Port = port; Delay = delay; Region = region; }
	/// <summary>WARP از داخل Psiphon (aether --psiphon-reverse): خروجی WARP است، نه Psiphon.</summary>
	internal bool Reverse => IsReverse(Args);
	internal static bool IsReverse(string args) => (" " + args + " ").Contains(" --psiphon-reverse ");
	public override string ToString() => Name;
}

/// <summary>
/// v0.11.1 (از اندروید 2ad889b): «راه خروج» دستی هر حالت. WireGuard/MASQUE: اتصال WARP خودکار / مستقیم / روی NAT64 / از داخل Psiphon.
/// حالت ترکیبی: بخش WARP و بخش «اتصال مستقیم» (خودکار / مستقیم ByeDPI / روی NAT64 / از داخل Psiphon). کلیدها همان کلیدهای اندروید است.
/// باگ MASQUE (گوشی واقعی): فقط دروازه‌های IPv4 امتحان می‌شد که در ایران جواب نمی‌دادند؛ «خودکار» حالا NAT64 و Psiphon را هم مسابقه می‌دهد.
/// </summary>
internal static class RoutePlan
{
	/// <summary>پیشوندهای /96 سرویس عمومی NAT64 (https://v6tools.kasperd.dk/nat64handoff/service).</summary>
	internal static readonly (string Cc, string Prefix)[] Nat64Prefixes = { ("de", "2a01:4f8:c2c:123f:64::"), ("fi", "2a01:4f9:c010:3f02:64::"), ("uk", "2a00:1098:2b::") };

	/// <summary>پیشوند NAT64 → نشانی دروازهٔ WARP (WireGuard 162.159.192.1:2408، MASQUE 162.159.198.1:443).</summary>
	internal static string WarpNat64Peer(string prefix, bool wg) => wg ? $"[{prefix}a29f:c001]:2408" : $"[{prefix}a29f:c601]:443";

	internal const int ReversePort = 10821, HybridUpNat64Port = 10870, HybridUpPsiphonPort = 10872;
	internal static readonly int[] HybridWarpPorts = { 10864, 10866, 10868 };

	/// <summary>حالت WireGuard یا MASQUE با «اتصال WARP» انتخاب‌شده (auto | direct | nat64 | psiphon).</summary>
	internal static List<PlanItem> Warp(bool wg, string sel, string region, bool v6, bool hasPsiphon)
	{
		var l = new List<PlanItem>();
		if (sel != "direct" && sel != "nat64" && sel != "psiphon") sel = "auto";
		if (sel == "auto" || sel == "direct")
		{
			if (wg) l.Add(new PlanItem("wg", "--wg", 10813));
			else { l.Add(new PlanItem("masque", "--masque --h2", 10812)); l.Add(new PlanItem("masque-h3", "--masque", 10818)); }
		}
		// خودکار فقط با IPv6؛ انتخاب صریح NAT64 حتی بدون IPv6 اجرا می‌شود (هشدار E105 در لاگ)
		if (sel == "nat64" || sel == "auto" && v6)
		{
			int np = 10830;
			foreach (var (cc, pre) in Nat64Prefixes)
				l.Add(wg ? new PlanItem($"wg-nat64-{cc}", "--wg --peer " + WarpNat64Peer(pre, true), np++)
				         : new PlanItem($"masque-nat64-{cc}", "--masque --h2 --peer " + WarpNat64Peer(pre, false), np++));
		}
		// WireGuard روی UDP است و Psiphon فقط TCP می‌برد؛ پس WARP از داخل Psiphon همیشه MASQUE روی HTTP/2 است.
		// کشور فقط وقتی کاربر خودش Psiphon را انتخاب کرده (انتخاب‌گر فقط همان‌جا دیده می‌شود).
		if ((sel == "psiphon" || sel == "auto") && hasPsiphon)
			l.Add(new PlanItem("warp-via-psiphon", "--masque --h2 --psiphon-reverse", ReversePort, sel == "auto" ? 5 : 0, sel == "psiphon" ? Blank(region) : null));
		return l;
	}

	/// <summary>موتورهای WARP حالت ترکیبی بر اساس بخش «اتصال WARP».</summary>
	internal static List<PlanItem> HybridWarps(string sel, string region, bool v6, bool hasPsiphon)
	{
		var p = HybridWarpPorts; var l = new List<PlanItem>();
		string wgN64 = "--wg --peer " + WarpNat64Peer(Nat64Prefixes[0].Prefix, true), msN64 = "--masque --h2 --peer " + WarpNat64Peer(Nat64Prefixes[1].Prefix, false);
		switch (sel)
		{
			case "nat64": l.Add(new PlanItem("hybrid-wg-nat64", wgN64, p[0])); l.Add(new PlanItem("hybrid-masque-nat64", msN64, p[1])); break;
			case "psiphon":
				if (hasPsiphon) { l.Add(new PlanItem("hybrid-warp-via-psiphon", "--masque --h2 --psiphon-reverse", p[0], 0, Blank(region))); break; }
				goto default;
			default: // auto / direct: دو موتور مثل قبل؛ خودکار با IPv6 یک WireGuard روی NAT64 هم اضافه می‌کند
				l.Add(new PlanItem("hybrid-wg", "--wg", p[0])); l.Add(new PlanItem("hybrid-masque", "--masque --h2", p[1]));
				if (sel != "direct" && v6) l.Add(new PlanItem("hybrid-wg-nat64", wgN64, p[2]));
				break;
		}
		return l;
	}

	/// <summary>بالادست بخش «اتصال مستقیم» حالت ترکیبی؛ null = اتصال مستقیم واقعی (ByeDPI روی اینترنت خود کاربر، بدون سرور).</summary>
	internal static PlanItem HybridUpstream(string sel, string region, bool hasPsiphon) => sel switch
	{
		"nat64" => new PlanItem("hybrid-up-nat64", "-tls auto -dns auto", HybridUpNat64Port),
		"psiphon" when hasPsiphon => new PlanItem("hybrid-up-psiphon", "--psiphon-only", HybridUpPsiphonPort, 0, Blank(region)),
		_ => null,
	};

	static string Blank(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

	internal const string WarpRegister = "E119", WarpNoGateway = "E120", WarpTunnelBlocked = "E121", WarpNoData = "E122";

	/// <summary>
	/// چرا یک موتور WARP (aether) در مهلت وصل نشد، از لاگ خودش. aether با دروازهٔ بسته خارج نمی‌شود و هر ۳۰ ثانیه دوباره
	/// امتحان می‌کند؛ بدون این، WireGuard/MASQUE فقط «وصل نشد» می‌گفت. null = علت معلوم نیست.
	/// </summary>
	internal static (string Code, string Detail)? WarpDiag(IList<string> log)
	{
		if (log == null || log.Count == 0) return null;
		string t = string.Join("\n", log);
		bool Has(params string[] k) => k.Any(x => t.IndexOf(x, StringComparison.Ordinal) >= 0);
		string Last(Func<string, bool> f, Func<string, string> pick) { var s = log.LastOrDefault(f); return s == null ? "" : Cut(pick(s).Trim(), 120); }
		if (Has("socks5 server listening")) return (WarpNoData, "تونل بالا آمد ولی درخواست آزمون (cdn-cgi/trace) از داخلش جواب نداد");
		if (Has("tunnel startup timed out", "no longer responds", "handshake did not complete", "connect-ip status: 4", "connect-ip status: 5"))
			return (WarpTunnelBlocked, Last(x => x.Contains("[-]"), x => x.Substring(x.IndexOf("[-]", StringComparison.Ordinal) + 3)));
		if (Has("identity ready", "loaded existing"))
			return (WarpNoGateway, Last(x => x.Contains("scan mode="), x => x.Contains("[*]") ? x.Substring(x.IndexOf("[*]", StringComparison.Ordinal) + 3) : x));
		if (Has("enrolling", "provisioning", "registering"))
			return (WarpRegister, Last(x => x.Contains("[-]") || x.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0, x => x.Length > 120 ? x.Substring(x.Length - 120) : x));
		return null;
	}
	static string Cut(string s, int n) => s.Length > n ? s.Substring(0, n) : s;
}
