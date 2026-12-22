using System;
using System.Collections.Generic;
using System.Linq;

namespace Rah;

/// <summary>یک موتور aether (یا rah-outline برای بالادست NAT64) در برنامهٔ مسیر؛ بدون وابستگی به ویندوز تا آزمون واحد داشته باشد.</summary>
internal sealed class PlanItem
{
	internal readonly string Name, Args, Region; internal readonly int Port, Delay;
	internal PlanItem(string name, string args, int port, int delay = 0, string region = null) { Name = name; Args = args; Port = port; Delay = delay; Region = region; }
	/// <summary>v0.11.2: موتور جایگزین که فقط بعد از Delay ثانیه (اگر هنوز چیزی وصل نشده) شروع می‌شود؛ متن لاگ هنگام شروع.</summary>
	internal string Fallback;
	/// <summary>0.12.0-free-route: SOCKS port of the «کانفیگ رایگان» xray this aether dials through (--upstream), 0 = none.</summary>
	internal int FreePort;
	/// <summary>0.12.1-opera: SOCKS port of the opera-proxy put on top of this engine (it dials out through this engine's Port), 0 = none.
	/// The method's exit is then Opera; the TUN uses OperaPort.</summary>
	internal int OperaPort;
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
	/// <summary>
	/// 0.12.0-free-route (owner's request 2026-12-22): «کانفیگ رایگان» as a manual exit like Psiphon / NAT64. Ports: «WARP از داخل کانفیگ رایگان»
	/// (aether 10824 on the free xray 10892; in hybrid aether 10864 on xray 10894), hybrid «مستقیم» part from a free config (xray 10874),
	/// Outline / Direct exit through a free config (xray 10848 / 10858 dialing through rah-outline 10876 / 10878, its ciadpi on 10879).
	/// Never in «خودکار» (the pick fetches public lists and tests dozens of servers).
	/// </summary>
	internal const string FreeId = "free"; // = Methods.FreeRoute
	internal const int FreeWarpPort = 10824, FreeWarpXrayPort = 10892, HybridFreeWarpXrayPort = 10894, HybridUpFreePort = 10874;
	/// <summary>0.12.0-free-route: aether args of WARP through a free config (MASQUE over HTTP/2 is TCP, so any free config carries it).</summary>
	internal static string FreeUpstream(int xrayPort) => $"--masque --h2 --upstream socks5://127.0.0.1:{xrayPort}";
	internal static bool IsFreeUpstream(string args) => (" " + args + " ").Contains(" --upstream socks5://127.0.0.1:");
	/// <summary>
	/// 0.12.1-opera (owner's request 2026-12-22): «Opera» as a manual exit wherever «کانفیگ رایگان» is one — never in «خودکار». Unlike the
	/// free config (WARP inside it), Opera always runs INSIDE the chosen method: «اتصال WARP» = Opera through the ordinary WARP engine
	/// (wg 10813 / masque 10812 / hybrid-wg 10864), Outline / Direct = Opera through rah-outline's bypass. Opera's SOCKS ports (OperaPlan):
	/// WARP 10936, hybrid WARP part 10938. Without opera-proxy.exe the choice falls back to «خودکار».
	/// </summary>
	internal const string OperaId = "opera"; // = OperaPlan.Id = Methods.OperaRoute
	internal const int OperaWarpPort = 10936, OperaHybridWarpPort = 10938, OperaHybridUpPort = 10940; // = OperaPlan.WarpPort / HybridWarpPort / HybridUpPort
	/// <summary>v0.11.2: بعد از این مدت بی‌نتیجهٔ MASQUE روی NAT64، WireGuard روی NAT64 هم شروع می‌شود.</summary>
	internal const int MasqueNat64FallbackSec = 15;
	/// <summary>v0.11.2: «WARP از داخل Psiphon» با کشور Psiphon انتخابی اگر تا این مدت وصل نشد، Psiphon با کشور خودکار دوباره اجرا می‌شود.</summary>
	internal const int PinnedRegionFallbackSec = 25;

	/// <summary>
	/// v0.11.2 (لاگ ایران 0.11.1): «WARP از داخل Psiphon» با کشور GB در ترکیبی هرگز گرم نشد، همان مسیر با کشور خودکار در ۱۱ تا ۱۵ ثانیه
	/// وصل شد. در WARP از داخل Psiphon خروجی WARP است و کشور فقط پرش Psiphon را عوض می‌کند، پس بعد از PinnedRegionFallbackSec
	/// ثانیه بی‌نتیجه کشور کنار گذاشته می‌شود. فقط برای این مسیر (Reverse)؛ در Psiphon/Outline/مستقیم کشور همان خروجی انتخابی کاربر است.
	/// </summary>
	internal static bool DropPinnedRegion(bool reverse, bool hasRegion, bool alreadyDropped, bool connected, double elapsedSec)
		=> reverse && hasRegion && !alreadyDropped && !connected && elapsedSec >= PinnedRegionFallbackSec;

	/// <summary>آرگومان‌های aether بدون «--psiphon-region XX».</summary>
	internal static string WithoutRegion(string args) => args == null ? null
		: System.Text.RegularExpressions.Regex.Replace(args, @"\s--psiphon-region\s+\S+", "");
	internal static bool HasRegion(string args) => args != null && (" " + args + " ").Contains(" --psiphon-region ");

	/// <summary>
	/// v0.11.2: برچسب خروجی پس از اتصال. باگ (لاگ ایران): «اتصال مستقیم + Psiphon» خروجی را «DE/FRA (NAT64، دروازهٔ level66-de)»
	/// نشان می‌داد: شاخهٔ Psiphon برای رسیدن به سرور Psiphon از دروازهٔ NAT64 می‌گذرد (Nat64Active) و برچسب فقط Nat64Active را
	/// می‌دید، انگار خروجی دروازهٔ NAT64 است. خروجی واقعی کشور سرور Psiphon است؛ دروازه فقط راه رسیدن به آن.
	/// </summary>
	internal static string ExitNote(bool outline, bool psiphon, bool nat64Active, string gateway, string warp)
	{
		if (!outline) return $" warp={warp}";
		if (psiphon) return " (خروجی Psiphon" + (nat64Active ? $"؛ رسیدن به Psiphon از دروازهٔ NAT64 {gateway}" : "") + ")";
		return nat64Active ? $" (NAT64، دروازهٔ {gateway})" : "";
	}
	/// <summary>
	/// v0.11.2: نام سهم «مستقیم» حالت ترکیبی در وضعیت/لاگ. قانون: «مستقیم» فقط بدون سرور است؛ وقتی کاربر برای این سهم NAT64 یا Psiphon
	/// انتخاب کرده، قبلاً باز هم «مستقیم ✓» نشان داده می‌شد.
	/// </summary>
	internal static string HybridDirectLabel(string upstreamName) => upstreamName == null ? "مستقیم"
		: upstreamName.EndsWith("-opera") ? "Opera (به‌جای مستقیم)" // 0.12.1-opera
		: upstreamName.EndsWith("-nat64") ? "NAT64 (به‌جای مستقیم)" : upstreamName.EndsWith("-free") ? "کانفیگ رایگان (به‌جای مستقیم)" : "Psiphon (به‌جای مستقیم)";
	/// <summary>همان برای خط «✓ … وصل شد» مسابقه.</summary>
	internal static string RaceNote(bool outline, bool psiphon, bool nat64Active, string gateway)
		=> !outline ? "" : psiphon ? " — Psiphon از راهبرد عبور" + (nat64Active ? $" (رسیدن به Psiphon از دروازهٔ NAT64 {gateway})" : "")
			: nat64Active ? $" — NAT64 از دروازهٔ {gateway}" : "";
	internal static readonly int[] HybridWarpPorts = { 10864, 10866, 10868 };

	/// <summary>حالت WireGuard یا MASQUE با «اتصال WARP» انتخاب‌شده (auto | direct | nat64 | psiphon).</summary>
	internal static List<PlanItem> Warp(bool wg, string sel, string region, bool v6, bool hasPsiphon, bool hasFree = true, bool hasOpera = true)
	{
		var l = new List<PlanItem>();
		// 0.12.1-opera: «Opera از داخل WARP» — the ordinary WARP engine of this mode (WireGuard / MASQUE over HTTP/2), Opera on top of it
		if (sel == OperaId && hasOpera) { l.Add(wg ? new PlanItem("wg", "--wg", 10813) { OperaPort = OperaWarpPort } : new PlanItem("masque", "--masque --h2", 10812) { OperaPort = OperaWarpPort }); return l; }
		// 0.12.0-free-route: «WARP از داخل کانفیگ رایگان» — only when chosen (never in «خودکار»); without xray.exe → «خودکار»
		if (sel == FreeId && hasFree) { l.Add(new PlanItem("warp-via-free", FreeUpstream(FreeWarpXrayPort), FreeWarpPort) { FreePort = FreeWarpXrayPort }); return l; }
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
			// v0.11.2 (لاگ ایران 0.11.1): MASQUE روی NAT64 (de/fi/uk) در هیچ آزمونی وصل نشد، WireGuard روی NAT64 (fi) در ۱۲ ثانیه شد.
			// «MASQUE + روی NAT64» حالا اگر تا MasqueNat64FallbackSec ثانیه وصل نشد خودکار WireGuard روی همان دروازه‌ها را هم اجرا می‌کند.
			if (!wg && sel == "nat64")
			{
				int fp = 10833; // جدا از 10830..10832 تا با MASQUE هم‌زمان اجرا شود
				foreach (var (cc, pre) in Nat64Prefixes)
					l.Add(new PlanItem($"wg-nat64-{cc}", "--wg --peer " + WarpNat64Peer(pre, true), fp++, MasqueNat64FallbackSec)
					{ Fallback = $"MASQUE روی NAT64 تا {MasqueNat64FallbackSec} ثانیه پس از پایان اسکنش وصل نشد → جایگزین خودکار: WireGuard روی NAT64" });
			}
		}
		// WireGuard روی UDP است و Psiphon فقط TCP می‌برد؛ پس WARP از داخل Psiphon همیشه MASQUE روی HTTP/2 است.
		// کشور فقط وقتی کاربر خودش Psiphon را انتخاب کرده (انتخاب‌گر فقط همان‌جا دیده می‌شود).
		if ((sel == "psiphon" || sel == "auto") && hasPsiphon)
			l.Add(new PlanItem("warp-via-psiphon", "--masque --h2 --psiphon-reverse", ReversePort, sel == "auto" ? 5 : 0, sel == "psiphon" ? Blank(region) : null));
		return l;
	}

	/// <summary>
	/// موتورهای WARP حالت ترکیبی بر اساس بخش «اتصال WARP».
	/// باگ (لاگ ایران 0.11.1-test): «روی NAT64» فقط WireGuard روی دروازهٔ de و MASQUE روی NAT64 را اجرا می‌کرد؛ MASQUE روی NAT64 در
	/// هیچ آزمونی جواب نداد و de هم نه، پس WARP (و چون DNS بخش مستقیم هم به WARP تکیه دارد، کل حالت) تا لغو گرم نمی‌شد. حالا مثل
	/// حالت WireGuard هر سه دروازهٔ NAT64 با WireGuard (که روی fi در ۲ تا ۶ ثانیه وصل شد) هم‌زمان اجرا می‌شوند.
	/// </summary>
	internal static List<PlanItem> HybridWarps(string sel, string region, bool v6, bool hasPsiphon, bool hasFree = true, bool hasOpera = true)
	{
		var p = HybridWarpPorts; var l = new List<PlanItem>();
		string WgN64(int i) => "--wg --peer " + WarpNat64Peer(Nat64Prefixes[i].Prefix, true);
		switch (sel)
		{
			case "nat64":
				for (int i = 0; i < Nat64Prefixes.Length && i < p.Length; i++) l.Add(new PlanItem($"hybrid-wg-nat64-{Nat64Prefixes[i].Cc}", WgN64(i), p[i]));
				break;
			case "psiphon":
				if (hasPsiphon) { l.Add(new PlanItem("hybrid-warp-via-psiphon", "--masque --h2 --psiphon-reverse", p[0], 0, Blank(region))); break; }
				goto default;
			case FreeId: // 0.12.0-free-route
				if (hasFree) { l.Add(new PlanItem("hybrid-warp-via-free", FreeUpstream(HybridFreeWarpXrayPort), p[0]) { FreePort = HybridFreeWarpXrayPort }); break; }
				goto default;
			case OperaId: // 0.12.1-opera: the hybrid's WARP part = Opera through one WireGuard engine (its own BPB endpoints); the hybrid engine dials Opera
				if (hasOpera) { l.Add(new PlanItem("hybrid-wg", "--wg", p[0]) { OperaPort = OperaHybridWarpPort }); break; }
				goto default;
			default: // auto / direct: دو موتور مثل قبل؛ خودکار با IPv6 یک WireGuard روی NAT64 (fi) هم اضافه می‌کند
				l.Add(new PlanItem("hybrid-wg", "--wg", p[0])); l.Add(new PlanItem("hybrid-masque", "--masque --h2", p[1]));
				if (sel != "direct" && v6) l.Add(new PlanItem("hybrid-wg-nat64-fi", WgN64(1), p[2]));
				break;
		}
		return l;
	}

	/// <summary>
	/// شاخه‌های Outline / اتصال مستقیم بر اساس «راه خروج» (race | direct | psiphon | nat64): pure = بدون سرور واقعی (فقط راهبرد عبور روی
	/// اینترنت خود کاربر، بدون NAT64 و Psiphon)، nat64، psiphon. باگ (گزارش کاربر 0.11.1-test): حالت «اتصال مستقیم» هیچ گزینهٔ مستقیمِ
	/// واقعی نداشت و همیشه فقط direct-nat64 و direct-psiphon اجرا می‌شد. حالت خودکار (Auto) مثل قبل فقط nat64 و psiphon.
	/// </summary>
	internal static List<string> RahBranches(string sel, bool autoMode, bool v6, bool hasPsiphon)
	{
		var l = new List<string>();
		if (autoMode) sel = "legacy";
		else if (sel == FreeId) { l.Add("free"); return l; } // 0.12.0-free-route: only the free-config branch (through this engine's bypass)
		else if (sel == OperaId) { l.Add(OperaId); return l; } // 0.12.1-opera: only the Opera branch (Opera through this engine's bypass)
		else if (sel != "direct" && sel != "psiphon" && sel != "nat64") sel = "race";
		if (sel == "race" || sel == "direct") l.Add("pure");
		if (v6 && (sel == "race" || sel == "nat64" || sel == "legacy")) l.Add("nat64");
		if (hasPsiphon && (sel == "race" || sel == "psiphon" || sel == "legacy")) l.Add("psiphon");
		return l;
	}

	/// <summary>
	/// 0.11.6 fix (مورد ۶، گزارش ۲۰۲۶-۱۲-۱۸): شاخه‌های هر روش rah-outline در هر حالت. حالت «اتصال مستقیم» فقط مستقیمِ واقعی (pure،
	/// ByeDPI روی اینترنت خود کاربر، بدون هیچ سرور) است؛ قبلاً با «راه خروج» خودکار (پیش‌فرض race) direct-nat64 و direct-psiphon هم
	/// مسابقه می‌دادند و روش برنده «اتصال مستقیم + NAT64» با خروجی خارجی نشان داده می‌شد. NAT64/Psiphon در حالت‌های خودشان
	/// (Outline، خروجی غیرایرانی، Psiphon) و در «خودکار» (direct-nat64 / direct-psiphon مثل قبل) می‌مانند.
	/// </summary>
	/// <remarks>0.11.6 exit-prefs (درخواست کاربر ۲۰۲۶-۱۲-۱۹): گزینه‌های «راه خروج» حالت مستقیم برگشتند؛ همان انتخاب کاربر اجرا می‌شود
	/// (پیش‌فرض «خودکار» = مستقیم بی‌سرور + NAT64 + Psiphon با ترجیح خروجی خارجی). روش با سرور «ByeDPI» نامیده می‌شود، نه «اتصال مستقیم».</remarks>
	internal static List<string> ModeBranches(string method, string sel, bool autoMode, bool v6, bool hasPsiphon)
		=> RahBranches(sel, autoMode, v6, hasPsiphon);

	/// <summary>بالادست بخش «اتصال مستقیم» حالت ترکیبی؛ null = اتصال مستقیم واقعی (ByeDPI روی اینترنت خود کاربر، بدون سرور).</summary>
	internal static PlanItem HybridUpstream(string sel, string region, bool hasPsiphon) => sel switch
	{
		"nat64" => new PlanItem("hybrid-up-nat64", "-tls auto -dns auto", HybridUpNat64Port),
		"psiphon" when hasPsiphon => new PlanItem("hybrid-up-psiphon", "--psiphon-only", HybridUpPsiphonPort, 0, Blank(region)),
		FreeId => new PlanItem("hybrid-up-free", "", HybridUpFreePort) { FreePort = HybridUpFreePort }, // 0.12.0-free-route: xray itself is the upstream
		// 0.12.1-opera: Opera through a serverless ByeDPI bypass of its own (rah-outline -mode direct on 10948) is the «مستقیم» part's upstream (10940)
		OperaId => new PlanItem("hybrid-up-opera", "", OperaHybridUpPort) { OperaPort = OperaHybridUpPort },
		_ => null,
	};

	/// <summary>
	/// پوشهٔ داده‌های Psiphon (فهرست سرورها) برای یک موتور aether. باگ (لاگ ایران): «WARP از داخل Psiphon» در حالت ترکیبی پوشهٔ تازهٔ
	/// hybrid-warp-via-psiphon داشت و هر بار Psiphon از صفر فهرست سرور می‌گرفت (۴۷ تا ۶۸ ثانیه بی‌نتیجه)، در حالی که همان مسیر در
	/// WireGuard/MASQUE بعد از اولین بار در ۵ تا ۱۷ ثانیه وصل شد. این دو هیچ‌وقت هم‌زمان اجرا نمی‌شوند، پس پوشه مشترک است.
	/// </summary>
	internal static string PsiphonDirKey(string name) => name switch
	{
		"hybrid-warp-via-psiphon" => "warp-via-psiphon",
		"hybrid-up-psiphon" => "psiphon",
		_ => name,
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
