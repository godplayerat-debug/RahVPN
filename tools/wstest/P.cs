// 0.12.0-test: warpscout MASQUE scan (WarpscoutPlan + WarpscoutScan + wiring). Every check fails without the part it covers
// (mutants in tools/wsmutants.ps1). Offline: warpscout itself is replaced by a fake runner (WarpscoutScan.Run) that records the
// command lines and answers with warpscout v0.19.0's own JSON (schema/warpscout-v1.schema.json) / find-sni output.
// Optional, with the real binary: RAH_WARPSCOUT=<warpscout(.exe)> checks that warpscout accepts our exact flags (no account → it
// must get past flag parsing, exit ≠ 2) and, with RAH_WS_LIVE=1, runs a real register + masque-h2 scan (informational LIVE lines).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Rah {
	internal static class Paths { internal static string Root = Path.Combine(Path.GetTempPath(), "rah-wstest-" + Guid.NewGuid().ToString("N")); }

static class P {
	static int fail;
	static void Ok(string name, bool cond, string detail = "")
	{
		Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
		if (!cond) fail++;
	}

	// warpscout v0.19.0 «scan -p masque-h2 -P -json» shape (json.go makeJSONResult): best, picks, working (best first), torn
	static string Doc(string best, IEnumerable<(string Ep, double? Tun, double? Loss, bool Torn)> working, int total, int tornCount = 0)
	{
		string E((string Ep, double? Tun, double? Loss, bool Torn) w)
		{
			var c = w.Ep.LastIndexOf(':');
			return "{\"endpoint\": \"" + w.Ep + "\", \"ip\": \"" + w.Ep.Substring(0, c).Trim('[', ']') + "\", \"port\": " + w.Ep.Substring(c + 1)
				+ ", \"seen_as\": \"DE\", \"node\": \"FRA\", \"node_city\": \"Frankfurt\", \"node_country\": \"DE\", \"ping_ms\": null, \"tun_ping_ms\": "
				+ (w.Tun.HasValue ? w.Tun.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null") + ", \"loss_pct\": "
				+ (w.Loss.HasValue ? w.Loss.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null") + ", \"speed_mbps\": null, \"measured\": true, \"torn\": " + (w.Torn ? "true" : "false") + "}";
		}
		var wl = working.ToList();
		var torn = Enumerable.Range(0, tornCount).Select(i => E(("162.159.199." + (200 + i) + ":443", 50, 100, true)));
		return "{\n  \"$schema\": \"https://raw.githubusercontent.com/vernette/warpscout/master/schema/warpscout-v1.schema.json\",\n  \"version\": 1,\n  \"proto\": \"masque-h2\",\n"
			+ $"  \"total\": {total},\n  \"working_count\": {wl.Count(x => !x.Torn)},\n  \"best\": " + (best == null ? "null" : "\"" + best + "\"") + ",\n"
			+ "  \"picks\": [" + string.Join(", ", wl.Take(1).Select(E)) + "],\n  \"working\": [" + string.Join(",\n    ", wl.Select(E)) + "],\n  \"torn\": [" + string.Join(", ", torn) + "]\n}\n";
	}
	static readonly string Good = Doc("162.159.199.17:8443", new[] { ("162.159.199.17:8443", (double?)42.4, (double?)0.0, false), ("162.159.198.5:443", 55.1, 0.0, false), ("162.159.198.9:4500", 61.0, 10.0, false) }, 28, 2);
	static readonly string None = Doc(null, new (string, double?, double?, bool)[0], 14);

	static void Pure()
	{
		// ── pinned release and the settings ──
		Ok("pinned warpscout v0.19.0 windows_amd64 (zip + exe sha256)", WarpscoutPlan.Version == "0.19.0" && WarpscoutPlan.ZipSha256 == "94116bf3a5f1a27e9c042693254b1461c90fb97e699bbc9649a730955343f804"
			&& WarpscoutPlan.ExeSha256 == "232597a2bb66c687b8a1ed60edf370fdf6cd996e3d932f7af45c71dc61d90703" && WarpscoutPlan.ZipUrl.EndsWith("/v0.19.0/warpscout_0.19.0_windows_amd64.zip"));
		string acc = @"C:\x\warpscout-account.json";
		var a = WarpscoutPlan.ScanArgs(acc, "www.cloudflare.com", 2);
		Ok("scan = masque-h2 (TCP), not QUIC masque", a.StartsWith("scan -p masque-h2 "), a);
		Ok("scan verifies inside the tunnel (-P: meta fetch + 10-echo burst, torn endpoints dropped)", Regex.IsMatch(a, @"(^| )-P( |$)"), a);
		Ok("scan output = streamed JSON (-stream-json), no report file", a.Contains(" -stream-json ") && !a.Contains(" -json ") && a.Contains(" -no-report "), a);
		Ok("own account file (-a, quoted)", a.Contains(" -a \"" + acc + "\""), a);
		Ok("warpscout defaults kept: 3 attempts (endpoints flap), 2 s timeout", a.Contains(" -masque-attempts 3 ") && a.Contains(" -t 2 "), a);
		Ok("one batch = find-sni round (2 addresses × 7 ports = -jt 14)", a.Contains(" -jt 14 ") && WarpscoutPlan.Jobs == 14, a);
		Ok("scan args exact", a == "scan -p masque-h2 -P -stream-json -no-report -a \"C:\\x\\warpscout-account.json\" -masque-sni www.cloudflare.com -masque-attempts 3 -t 2 -jt 14 -n 2", a);
		Ok("Iran: first SNI is aether's www.cloudflare.com, never *.cloudflareclient.com (Iran resets that ClientHello)", WarpscoutPlan.DefaultSni == "www.cloudflare.com" && !WarpscoutPlan.DefaultSni.EndsWith("cloudflareclient.com"));
		Ok("sample per scan time: 10 s → 1, 20 s → 1, 30 s → 2, unlimited → warpscout default 5", WarpscoutPlan.SampleFor(ScanLevel.For(10)) == 1 && WarpscoutPlan.SampleFor(ScanLevel.For(20)) == 1
			&& WarpscoutPlan.SampleFor(ScanLevel.For(30)) == 2 && WarpscoutPlan.SampleFor(ScanLevel.For(0)) == 5);
		Ok("endpoints per scan: 2 /24 × n × 7 ports", WarpscoutPlan.Targets(1) == 14 && WarpscoutPlan.Targets(5) == 70);
		Ok("engine wait covers the batches (30 s: 2 batches, unlimited: 5) and stays inside a 30 s race", WarpscoutPlan.WaitMs(ScanLevel.For(30)) >= 2 * WarpscoutPlan.BatchMs && WarpscoutPlan.WaitMs(ScanLevel.For(30)) <= 30000
			&& WarpscoutPlan.WaitMs(ScanLevel.For(0)) >= 5 * WarpscoutPlan.BatchMs && WarpscoutPlan.ScanCapMs(ScanLevel.For(30)) > WarpscoutPlan.WaitMs(ScanLevel.For(30)), $"{WarpscoutPlan.WaitMs(ScanLevel.For(30))} / {WarpscoutPlan.WaitMs(ScanLevel.For(0))}");
		Ok("register args", WarpscoutPlan.RegisterArgs(acc) == "register -a \"" + acc + "\"");
		Ok("find-sni for the TCP transport (an SNI does not carry over between QUIC and TCP)", WarpscoutPlan.FindSniArgs(acc) == "find-sni -p masque-h2 -plain -a \"" + acc + "\"");

		// ── NAT64: the two MASQUE /24s embedded in the gateway's /96 ──
		string pre = "2a01:4f8:c2c:123f:64::";
		var t = WarpscoutPlan.Nat64Targets(pre);
		var e198 = ScanPlan.Embed(pre, IPAddress.Parse("162.159.198.0")).ToString();
		var e199 = ScanPlan.Embed(pre, IPAddress.Parse("162.159.199.0")).ToString();
		var tp = t.Split(',');
		Ok("NAT64 targets = 162.159.198.0/24 and 162.159.199.0/24 inside the /96 (as /120)", tp.Length == 2 && tp.All(x => x.EndsWith("/120") && x.StartsWith(pre))
			&& IPAddress.Parse(tp[0].Split('/')[0]).ToString() == e198 && IPAddress.Parse(tp[1].Split('/')[0]).ToString() == e199, t + " vs " + e198);
		var an = WarpscoutPlan.ScanArgs(acc, "www.apple.com", 1, t);
		Ok("NAT64 scan = same scan with -target", an.Contains(" -target " + t + " ") && an.Contains(" -masque-sni www.apple.com ") && an.StartsWith("scan -p masque-h2 -P "), an);

		// ── parse warpscout's JSON ──
		var r = WarpscoutPlan.ParseScan(Good);
		Ok("parse: total / working / torn / best", r != null && r.Total == 28 && r.WorkingCount == 3 && r.TornCount == 2 && r.Best == "162.159.199.17:8443" && r.Working.Count == 3, r == null ? "null" : $"{r.Total} {r.WorkingCount} {r.TornCount} {r.Best}");
		Ok("parse: in-tunnel ping/loss per endpoint", r != null && Math.Abs(r.Working[0].TunPingMs - 42.4) < 0.01 && Math.Abs(r.Working[2].LossPct - 10) < 0.01 && r.Working[0].Node == "FRA");
		Ok("ranked = warpscout's best first, then its order", r != null && r.Ranked.SequenceEqual(new[] { "162.159.199.17:8443", "162.159.198.5:443", "162.159.198.9:4500" }), r == null ? "" : string.Join(",", r.Ranked));
		var bestSecond = WarpscoutPlan.ParseScan(Doc("162.159.198.5:443", new[] { ("162.159.199.17:8443", (double?)42.4, (double?)0.0, false), ("162.159.198.5:443", 40.0, 0.0, false) }, 14));
		Ok("ranked: warpscout's «best» (what -best/-conf pick) leads even when listed later", bestSecond != null && bestSecond.Ranked.SequenceEqual(new[] { "162.159.198.5:443", "162.159.199.17:8443" }), bestSecond == null ? "" : string.Join(",", bestSecond.Ranked));
		var withTorn = WarpscoutPlan.ParseScan(Doc("162.159.198.5:443", new[] { ("162.159.198.7:443", (double?)20.0, (double?)0.0, true), ("162.159.198.5:443", 30.0, 0.0, false) }, 14));
		Ok("a torn-down endpoint (cut mid-stream) is never given to the engine", withTorn != null && withTorn.Ranked.SequenceEqual(new[] { "162.159.198.5:443" }), withTorn == null ? "" : string.Join(",", withTorn.Ranked));
		var rn = WarpscoutPlan.ParseScan(None);
		Ok("parse: nothing passed → empty, total kept (find-sni trigger)", rn != null && rn.Total == 14 && rn.Ranked.Count == 0 && rn.Best == null);
		Ok("parse: stderr text before the JSON is skipped", WarpscoutPlan.ParseScan("Using cached WARP account from x\n\n" + Good)?.Best == "162.159.199.17:8443");
		Ok("parse: not a v1 document → null", WarpscoutPlan.ParseScan("") == null && WarpscoutPlan.ParseScan("no MASQUE endpoint passed data") == null && WarpscoutPlan.ParseScan(Good.Replace("\"version\": 1", "\"version\": 2")) == null);
		var v6doc = WarpscoutPlan.ParseScan(Doc("[2a01:4f8:c2c:123f:64::a29f:c611]:8443", new[] { ("[2a01:4f8:c2c:123f:64::a29f:c611]:8443", (double?)90.0, (double?)0.0, false) }, 14));
		Ok("parse: NAT64 (IPv6) endpoints", v6doc != null && v6doc.Ranked.SequenceEqual(new[] { "[2a01:4f8:c2c:123f:64::a29f:c611]:8443" }));

		// ── find-sni ──
		Ok("find-sni: «-masque-sni X» → X", WarpscoutPlan.ParseFindSni("Trying 5 SNIs\nwarpscout.exe scan -proto masque-h2 -masque-sni www.apple.com\n") == "www.apple.com");
		Ok("find-sni: no -masque-sni → warpscout's default won", WarpscoutPlan.ParseFindSni("warpscout.exe scan -proto masque-h2\r\n") == WarpscoutPlan.WarpscoutDefaultSni);
		Ok("find-sni: colours stripped", WarpscoutPlan.ParseFindSni("\u001b[36mwarpscout.exe scan -proto masque-h2 -masque-sni cdn.jsdelivr.net\u001b[0m\n") == "cdn.jsdelivr.net");
		Ok("find-sni: nothing printed → null", WarpscoutPlan.ParseFindSni("") == null && WarpscoutPlan.ParseFindSni("No SNI finished a scan - nothing to report.") == null);
		Ok("find-sni: the QUIC command is not ours", WarpscoutPlan.ParseFindSni("warpscout.exe scan -proto masque -masque-sni www.apple.com") == null);
		Ok("find-sni: no flag injection into aether args", WarpscoutPlan.ParseFindSni("x scan -proto masque-h2 -masque-sni a.com --peer 1.2.3.4:1") == null && WarpscoutPlan.ParseFindSni("x scan -proto masque-h2 -masque-sni 1.2.3.4") == null);
		Ok("SNI must be a domain", WarpscoutPlan.ValidSni("www.apple.com") && !WarpscoutPlan.ValidSni("1.2.3.4") && !WarpscoutPlan.ValidSni("--x") && !WarpscoutPlan.ValidSni("a b.com") && !WarpscoutPlan.ValidSni(""));

		// ── which methods take a warpscout endpoint ──
		Ok("keys: masque / hybrid-masque / warp-psiphon / mim → masque4", WarpscoutPlan.Key("masque", "--masque --h2") == "masque4" && WarpscoutPlan.Key("hybrid-masque", "--masque --h2") == "masque4"
			&& WarpscoutPlan.Key("warp-psiphon", "--masque --h2 --psiphon --psiphon-bin x") == "masque4" && WarpscoutPlan.Key("mim", "--mim --h2") == "masque4");
		var nat = RoutePlan.Warp(false, "nat64", null, true, false).First(x => x.Name == "masque-nat64-de");
		Ok("keys: MASQUE over NAT64 per gateway", WarpscoutPlan.Key(nat.Name, nat.Args) == "masque-nat64-de", nat.Args);
		Ok("keys: never QUIC (masque-h3, gool), WARP from inside Psiphon, WireGuard", WarpscoutPlan.Key("masque-h3", "--masque") == null && WarpscoutPlan.Key("gool", "--gool") == null
			&& WarpscoutPlan.Key("warp-via-psiphon", "--masque --h2 --psiphon-reverse") == null && WarpscoutPlan.Key("wg", "--wg") == null && WarpscoutPlan.Key("wg-nat64-de", "--wg --peer [::1]:2408") == null);

		// ── engine args: endpoint + the SNI the scan proved ──
		Ok("engine: masque → --peer + --masque-sni", WarpscoutPlan.EngineArgs("masque", "--masque --h2", "masque4", "162.159.199.17:8443", "www.apple.com") == "--masque --h2 --peer 162.159.199.17:8443 --masque-sni www.apple.com");
		Ok("engine: NAT64 fixed gateway peer replaced by the scanned one", WarpscoutPlan.EngineArgs(nat.Name, nat.Args, "masque-nat64-de", "[2a01:4f8:c2c:123f:64::a29f:c611]:8443", "www.cloudflare.com")
			== "--masque --h2 --peer " + ScanPlan.Ep.Parse("[2a01:4f8:c2c:123f:64::a29f:c611]:8443") + " --masque-sni www.cloudflare.com");
		Ok("engine: mim outer hop", WarpscoutPlan.EngineArgs("mim", "--mim --h2", "masque4", "162.159.198.5:443", "www.cloudflare.com") == "--mim --h2 --mim-outer 162.159.198.5:443 --masque-sni www.cloudflare.com");
		Ok("engine: no SNI that is not a domain, no endpoint that is not ip:port", WarpscoutPlan.EngineArgs("masque", "--masque --h2", "masque4", "162.159.198.5:443", "1.1.1.1") == null
			&& WarpscoutPlan.EngineArgs("masque", "--masque --h2", "masque4", "nope", "www.apple.com") == null);
		Ok("engine: WARP from inside Psiphon never", WarpscoutPlan.EngineArgs("warp-via-psiphon", "--masque --h2 --psiphon-reverse", "masque4", "162.159.198.5:443", "www.apple.com") == null);

		// ── sing-box: the engines' own traffic stays outside the TUN — OUR engines only, by full path ──
		// 0.12.0-e203b REPRO (user's PC): «process_name: xray.exe» also sent MLM VPN's own xray.exe (127.0.0.1:20809) around RahVPN's tunnel.
		string ownDir = @"C:\Users\علی رضایی\Desktop\RahVPN 0.12.0 (1)+[x]\engines";
		SingBoxConfig.EngineDir = ownDir;
		string sb = SingBoxConfig.Build(10812, true);
		string sbOnly = SingBoxConfig.Build(10812, true, "VPN-Engine-v8.exe", new[] { "chrome.exe" }, null, true);
		SingBoxConfig.EngineDir = null;
		string mlm = @"C:\Program Files\MLM VPN\core\xray.exe";
		Ok("REPRO: another app's xray.exe (MLM VPN) is NOT sent around RahVPN's tunnel (route, DNS, TCP 53)", !Excluded(sb, mlm, RouteDirect) && !Excluded(sb, mlm, DnsEngine) && !Excluded(sb, mlm, Tcp53Direct) && !Excluded(sbOnly, mlm, RouteDirect),
			string.Join(" ", Matchers(sb).Select(x => x.Key + "=" + x.Vals.Count)));
		Ok("REPRO: xray.exe (BPB WireGuard engine) from our engines folder goes direct, not back into the TUN", Excluded(sb, ownDir + "\\xray.exe", RouteDirect));
		Ok("warpscout.exe (scan / find-sni running after TUN up) goes direct", Excluded(sb, ownDir + "\\warpscout.exe", RouteDirect));
		var miss = new List<string>();
		foreach (var e in SingBoxConfig.OwnEngines)
		{
			string own = ownDir + "\\" + e, other = @"C:\Program Files\Other VPN\" + e;
			foreach (var (cfg, tail) in new[] { (sb, RouteDirect), (sb, DnsEngine), (sb, Tcp53Direct), (sbOnly, RouteDirect), (sbOnly, Tcp53Direct) })
			{
				if (!Excluded(cfg, own, tail)) miss.Add("own " + e + tail);
				if (Excluded(cfg, other, tail)) miss.Add("other " + e + tail);
			}
		}
		Ok("every engine (aether, sing-box, psiphon-tunnel-core, rah-outline, ciadpi, xray, warpscout): ours direct by full path (route, DNS, TCP 53, «only» mode too), same name elsewhere not",
			SingBoxConfig.OwnEngines.Length == 7 && miss.Count == 0, string.Join("; ", miss));
		Ok("no rule matches an engine by bare name", !Regex.IsMatch(sb + sbOnly, "\"process_name\": \\[[^\\]]*\"(aether|sing-box|psiphon-tunnel-core|rah-outline|ciadpi|xray|warpscout)\\.exe\""));
		Ok("path match ignores case (Windows; the casing the process was started with)", Excluded(sb, ownDir.ToUpperInvariant() + "\\XRAY.EXE", RouteDirect) && Excluded(sb, @"c:\users\علی رضایی\desktop\rahvpn 0.12.0 (1)+[x]\engines\Xray.exe", RouteDirect));
		Ok("whole path: a file next to / under a folder named like our engine is not us", !Excluded(sb, ownDir + "\\xray.exe.old\\xray.exe", RouteDirect) && !Excluded(sb, ownDir + "\\xray.exe.bak", RouteDirect));
		Ok("regex characters in the install folder are literal ((1), +, [x], .)", !Excluded(sb, @"C:\Users\علی رضایی\Desktop\RahVPN 0.12.0 1x\engines\xray.exe", RouteDirect)
			&& !Excluded(sb, @"C:\Users\علی رضایی\Desktop\RahVPN 0x12x0 (1)+[x]\engines\xray.exe", RouteDirect));
		Ok("default folder = the app's own engines folder (Paths.Engines = <exe dir>\\engines)", Excluded(SingBoxConfig.Build(10812, true), Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engines", "xray.exe"), RouteDirect)
			&& !Excluded(SingBoxConfig.Build(10812, true), Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "xray.exe"), RouteDirect));
		Ok("regex = Go regexp.QuoteMeta of the path (what sing-box compiles)", SingBoxConfig.QuoteMeta(@"C:\a b\(1)+[x]{2}^$|*?.exe") == @"C:\\a b\\\(1\)\+\[x\]\{2\}\^\$\|\*\?\.exe");
	}

	const string RouteDirect = ", \"outbound\": \"direct\" }", DnsEngine = ", \"server\": \"dns-engine\" }", Tcp53Direct = ", \"network\": \"tcp\", \"port\": 53 }";

	/// <summary>Every process matcher in a sing-box config: «"process_name"|"process_path_regex": [json strings]» + the text right after it.</summary>
	static List<(string Key, List<string> Vals, string After)> Matchers(string sb)
	{
		var l = new List<(string, List<string>, string)>();
		foreach (Match m in Regex.Matches(sb, "\"(process_name|process_path_regex)\": \\["))
		{
			int i = m.Index + m.Length; var vals = new List<string>();
			while (i < sb.Length && sb[i] != ']')
			{
				if (sb[i] != '"') { i++; continue; }
				var v = new System.Text.StringBuilder(); i++;
				while (sb[i] != '"') { if (sb[i] == '\\') { i++; v.Append(sb[i] == 'n' ? '\n' : sb[i]); } else v.Append(sb[i]); i++; }
				i++; vals.Add(v.ToString());
			}
			l.Add((m.Groups[1].Value, vals, sb.Substring(i + 1, Math.Min(60, sb.Length - i - 1))));
		}
		return l;
	}

	/// <summary>Would sing-box apply the rule that ends with <paramref name="tail"/> to a process running from <paramref name="exePath"/>?
	/// process_name = file name; process_path_regex = Go regexp on the full path (same syntax as .NET for what QuoteMeta emits).</summary>
	static bool Excluded(string sb, string exePath, string tail)
	{
		foreach (var (key, vals, after) in Matchers(sb))
		{
			if (!after.StartsWith(tail)) continue;
			foreach (var v in vals)
			{
				if (key == "process_name" && string.Equals(v, Path.GetFileName(exePath), StringComparison.OrdinalIgnoreCase)) return true;
				if (key == "process_path_regex") { try { if (Regex.IsMatch(exePath, v)) return true; } catch (ArgumentException) { } }
			}
		}
		return false;
	}

	static string Root()
	{
		for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
			if (File.Exists(Path.Combine(d.FullName, "src/app/Rah/Engines.cs"))) return d.FullName;
		return null;
	}

	/// <summary>The app's wiring (Engines.cs / MainForm.cs; same source-check style as bpbtest/stabtest).</summary>
	/// <summary>
	/// 0.12.0-scan-window B (field log 2026-12-21: wg-nat64-fi in-method test OK, then TUN 0/3 and no DNS): the IPv6 endpoints our engines
	/// dial over NAT64 stay outside the TUN as /128 route_exclude_address. REPRO: before, only Outline NAT64 excluded anything, so the
	/// TUN config of wg-nat64 (xray) / masque-nat64 (aether) had no route_exclude_address at all.
	/// </summary>
	// ── 0.12.0-scan-window: warpscout -stream-json (json.go jsonStreamEmitter: progress / endpoint / done events, one per line) ──
	static string EvLine(string ep, double tun, bool torn) { var c = ep.LastIndexOf(':');
		return "{\"event\":\"endpoint\",\"endpoint\":{\"endpoint\":\"" + ep + "\",\"ip\":\"" + ep.Substring(0, c).Trim('[', ']') + "\",\"port\":" + ep.Substring(c + 1)
			+ ",\"seen_as\":\"DE\",\"node\":\"FRA\",\"node_city\":null,\"node_country\":null,\"ping_ms\":null,\"tun_ping_ms\":" + tun.ToString(System.Globalization.CultureInfo.InvariantCulture)
			+ ",\"loss_pct\":0,\"speed_mbps\":null,\"measured\":true,\"torn\":" + (torn ? "true" : "false") + "}}"; }
	static string Progress(int done, int total) => "{\"event\":\"progress\",\"phase\":\"tunnels\",\"done\":" + done + ",\"total\":" + total + "}";
	static string Done(string doc) => "{\"event\":\"done\",\"result\":" + doc.Replace("\n", " ") + "}";

	static void Stream()
	{
		var st = string.Join("\n", Progress(0, 28), EvLine("162.159.198.5:443", 55.1, false), Progress(1, 28), Done(Good)) + "\n";
		var r = WarpscoutPlan.ParseScan(st);
		Ok("stream: the «done» event's result is the scan result", r != null && r.Best == "162.159.199.17:8443" && r.Total == 28 && r.Ranked.SequenceEqual(new[] { "162.159.199.17:8443", "162.159.198.5:443", "162.159.198.9:4500" }), r == null ? "null" : string.Join(",", r.Ranked));
		Ok("stream: plain -json document still parsed", WarpscoutPlan.ParseScan(Good)?.Best == "162.159.199.17:8443");
		var e = WarpscoutPlan.ParseEndpointEvent(EvLine("[2a01:4f9:c010:3f02:64:0:a29f:c711]:8443", 169, false));
		Ok("stream: endpoint event parsed as it comes", e != null && e.Endpoint == "[2a01:4f9:c010:3f02:64:0:a29f:c711]:8443" && e.TunPingMs == 169 && !e.Torn);
		Ok("stream: torn flag kept", WarpscoutPlan.ParseEndpointEvent(EvLine("162.159.198.9:4500", 40, true))?.Torn == true);
		Ok("stream: progress / done / junk are not endpoints", WarpscoutPlan.ParseEndpointEvent(Progress(3, 14)) == null && WarpscoutPlan.ParseEndpointEvent(Done(Good)) == null && WarpscoutPlan.ParseEndpointEvent("Phase 2: verifying") == null
			&& WarpscoutPlan.ParseEndpointEvent(EvLine("162.159.198.5:443", 55, false).Replace("\"event\":\"endpoint\"", "\"event\":\"speed\"")) == null); // another event carrying an endpoint is not a pass
		Ok("stream: early rule (3 passed, or the deadline with 1)", WarpscoutPlan.EarlyReady(3, false) && !WarpscoutPlan.EarlyReady(2, false) && WarpscoutPlan.EarlyReady(1, true) && !WarpscoutPlan.EarlyReady(0, true));
		var er = WarpscoutPlan.EarlyRanked(new[] { WarpscoutPlan.ParseEndpointEvent(EvLine("162.159.198.5:443", 300, false)), WarpscoutPlan.ParseEndpointEvent(EvLine("162.159.198.9:4500", 40, true)), WarpscoutPlan.ParseEndpointEvent(EvLine("162.159.199.3:8443", 117, false)) });
		Ok("stream: early order = in-tunnel ping, torn never", er.SequenceEqual(new[] { "162.159.199.3:8443", "162.159.198.5:443" }), string.Join(",", er));
	}

	/// <summary>REPRO (field log 2026-12-21, 10 s: masque4 117 ms arrived after the pick): before, nothing reached the engine until warpscout exited.</summary>
	static async Task StreamRuntime(string exe)
	{
		var v4 = new List<(string, string)> { ("masque4", null) };
		var f = new Fake();
		f.Answer = args => args.StartsWith("scan ") ? Ok0(Good) : Ok0("");
		f.Stream = args => !args.StartsWith("scan ") ? null : new List<(int, string)> { (30, Progress(0, 28)), (20, EvLine("162.159.198.5:443", 300, false)), (20, EvLine("162.159.199.3:8443", 117, false)), (20, EvLine("162.159.198.9:4500", 40, true)), (20, EvLine("162.159.199.17:8443", 42.4, false)), (1500, Progress(28, 28)) };
		WarpscoutScan.Run = f.Run;
		var got = new List<(WarpscoutScan.KeyResult K, long Ms)>(); var sw = System.Diagnostics.Stopwatch.StartNew();
		var o = await WarpscoutScan.RunAsync(exe, "net-S1", v4, 2, 60000, true, Task.FromResult(true), CancellationToken.None, null, k => { lock (got) got.Add((k, sw.ElapsedMilliseconds)); }, () => 6000);
		long took = sw.ElapsedMilliseconds;
		Ok("stream run: 3 proven endpoints go to the engine at once, long before warpscout exits", got.Count == 1 && got[0].Ms < 1000 && took >= 1500 && got[0].K.Ranked.SequenceEqual(new[] { "162.159.199.17:8443", "162.159.199.3:8443", "162.159.198.5:443" }) && got[0].K.Sni == "www.cloudflare.com",
			got.Count == 0 ? "none" : $"{got.Count}× first at {got[0].Ms} ms ({string.Join(",", got[0].K.Ranked)}), run {took} ms");
		Ok("stream run: the full result still fills the cache", o.For("masque4")?.Best == "162.159.199.17:8443" && WarpscoutScan.ParseCache(File.ReadAllText(Path.Combine(Paths.Root, "warpscout", "net-S1.txt"))).Rows.Count == 3 && o.Lines.Any(l => l.Contains("to the engine now")));
		// deadline: only one endpoint passed by the window's end → it goes over then
		got.Clear(); sw.Restart();
		f.Stream = args => new List<(int, string)> { (20, EvLine("162.159.199.3:8443", 117, false)), (20, EvLine("162.159.198.9:4500", 40, true)), (1500, Progress(14, 14)) };
		await WarpscoutScan.RunAsync(exe, "net-S2", v4, 2, 60000, true, Task.FromResult(true), CancellationToken.None, null, k => { lock (got) got.Add((k, sw.ElapsedMilliseconds)); }, () => 400);
		Ok("stream run: at the window's deadline the one proven endpoint goes over", got.Count == 1 && got[0].Ms >= 350 && got[0].Ms < 1200 && got[0].K.Ranked.SequenceEqual(new[] { "162.159.199.3:8443" }),
			got.Count == 0 ? "none" : $"{got[0].Ms} ms {string.Join(",", got[0].K.Ranked)}");
		// no window (unlimited scan time): unchanged — the engine gets the whole scan's result when warpscout exits
		got.Clear(); sw.Restart();
		f.Stream = args => new List<(int, string)> { (20, EvLine("162.159.198.5:443", 300, false)), (20, EvLine("162.159.199.3:8443", 117, false)), (20, EvLine("162.159.199.17:8443", 42.4, false)), (800, Progress(28, 28)) };
		await WarpscoutScan.RunAsync(exe, "net-S3", v4, 2, 60000, true, Task.FromResult(true), CancellationToken.None, null, k => { lock (got) got.Add((k, sw.ElapsedMilliseconds)); });
		Ok("stream run: no window → one hand-over, the full result, at the end", got.Count == 1 && got[0].Ms >= 800 && got[0].K.Ranked.Count == 3 && got[0].K.Best == "162.159.199.17:8443", got.Count == 0 ? "none" : $"{got.Count}× {got[0].Ms} ms");
		f.Stream = null;
	}

	static void V6Bypass()
	{
		const string fi = "2a01:4f9:c010:3f02:64::";
		var bpb = new[] { "[2a01:4f9:c010:3f02:64:0:82f:457a]:2371", "[2a01:4f9:c010:3f02:64:0:823:d34c]:946", "162.159.192.1:2408" };
		var x = SingBoxConfig.EngineV6Bypass("run -c \"C:\\x\\xray-bpb.json\"", bpb, fi);
		Ok("v6 bypass: xray's BPB NAT64 endpoints as /128 (IPv4 ones not)", x.SequenceEqual(new[] { "2a01:4f9:c010:3f02:64:0:82f:457a/128", "2a01:4f9:c010:3f02:64:0:823:d34c/128" }), string.Join(",", x));
		var a = SingBoxConfig.EngineV6Bypass("--masque --h2 --peer [2a01:4f9:c010:3f02:64:0:a29f:c68f]:443 --masque-sni www.cloudflare.com --bind 127.0.0.1:10831", null, fi);
		Ok("v6 bypass: aether --peer [v6]:port as /128", a.SequenceEqual(new[] { "2a01:4f9:c010:3f02:64:0:a29f:c68f/128" }), string.Join(",", a));
		var n = SingBoxConfig.EngineV6Bypass("--wg --bind 127.0.0.1:10834", null, fi);
		Ok("v6 bypass: NAT64 method with no literal endpoint → its gateway /96", n.SequenceEqual(new[] { fi + "/96" }), string.Join(",", n));
		var v4 = SingBoxConfig.EngineV6Bypass("--wg --peer 162.159.192.1:2408 --mim-outer [162.159.198.1]:443", new[] { "188.114.98.97:8886", "[8.6.112.180]:939" }, null);
		Ok("v6 bypass: IPv4 method → nothing", v4.Length == 0, string.Join(",", v4));
		var m = SingBoxConfig.MergeExcludes(new[] { "2001:67c:2960:6464::/96" }, x, a, x);
		Ok("v6 bypass: merged with the Outline /96 list, no duplicates", m != null && m.Length == 4 && m[0] == "2001:67c:2960:6464::/96" && m.Distinct().Count() == 4);
		Ok("v6 bypass: nothing to exclude → null (no route_exclude_address key)", SingBoxConfig.MergeExcludes(null, new string[0]) == null);
		var cfg = SingBoxConfig.Build(10834, true, "VPN-Engine-v8.exe", excludeRoutes: SingBoxConfig.MergeExcludes(null, x));
		Ok("v6 bypass: TUN config of wg-nat64 carries the /128s in route_exclude_address", cfg.Contains("\"route_exclude_address\": [\"2a01:4f9:c010:3f02:64:0:82f:457a/128\", \"2a01:4f9:c010:3f02:64:0:823:d34c/128\"]"), cfg.Length.ToString());
	}

	static void Wiring()
	{
		var r = Root(); if (r == null) { Ok("wiring: repo root found", false); return; }
		string eng = File.ReadAllText(Path.Combine(r, "src/app/Rah/Engines.cs")), mf = File.ReadAllText(Path.Combine(r, "src/app/Rah/MainForm.cs"));
		Ok("wiring: our TCP+TLS MASQUE scan replaced by warpscout when warpscout.exe exists", eng.Contains("var wsKeys = need.Where(WarpscoutPlan.IsKey).ToList();")
			&& eng.Contains("if (wsKeys.Count > 0 && File.Exists(Paths.Engine(WarpscoutPlan.Exe)))") && eng.Contains("foreach (var k in wsKeys) need.Remove(k);"));
		Ok("wiring: warpscout task set before EndpointScan and before the race candidates are built", eng.IndexOf("Candidate.Ws = Task.Run(") > 0 && eng.IndexOf("Candidate.Ws = Task.Run(") < eng.IndexOf("var scanTask = EndpointScan.RunAsync(need")
			&& eng.IndexOf("Candidate.Ws = Task.Run(") < eng.IndexOf("var all = Candidate.For(mode, v6);") && eng.Contains("Candidate.Ws = null;"));
		Ok("wiring: scan uses the level's sample, cap, fresh-scan flag and the IPv6 detection", eng.Contains("WarpscoutScan.RunAsync(Paths.Engine(WarpscoutPlan.Exe), wsNet, wsJobs, wsSample, WarpscoutPlan.ScanCapMs(lv), wsFresh, v6Task, ct, Turn(ScanGate.Warpscout),")); // 0.12.0-throttle: + its ScanGate turn
		Ok("wiring: warpscout processes die with the app (job object)", eng.Contains("WarpscoutScan.Adopt = p => Job.Add(p);"));
		Ok("wiring: MASQUE waits for warpscout before its engine starts (manual + auto)", Regex.IsMatch(eng, @"await PrepareWarpscoutAsync\(ct\); if \(OnWs\) sw\.Restart\(\);[^\n]*\r?\n\s*await PrepareBpbAsync\(ct\);[^\n]*\r?\n\s*if \(!Spawn\(ct\)\) return false;"));
		Ok("wiring: hybrid-masque on warpscout too", Regex.IsMatch(eng, @"if \(Hybrid\) await Task\.WhenAll\(warps\.Select\(async w => \{ await w\.PrepareWarpscoutAsync\(ct\);"));
		Ok("wiring: engine stays aether with the scanned endpoint + SNI", eng.Contains("var inj = r == null ? null : WarpscoutPlan.EngineArgs(Name, rawArgs, WsKey, r.Best, r.Sni);") && eng.Contains("args = build(inj); OnWs = true;"));
		Ok("wiring: method key from WarpscoutPlan.Key", eng.Contains("WsKey = WarpscoutPlan.Key(name, args);"));
		Ok("wiring: endpoint that never connects → aether own scan + key forgotten for the network", eng.Contains("if (OnWs) { OnWs = false; string wk = WsKey; _ = Task.Run(() => WarpscoutScan.Forget(NetWatch.UplinkId, wk)); }"));
		Ok("wiring: route cut forgets the key's warpscout endpoints", mf.Contains("WarpscoutPlan.KeyOfScanKey(a?.ScanKey) is string wsKey && a.ScanPeer != null") && mf.Contains("WarpscoutScan.Forget(connUplink, wsKey)"));
		Ok("wiring: stray warpscout from our engines folder is cleaned like the other engines", eng.Contains("\"xray\", \"warpscout\" };"));
	}

	// ── runtime with a fake warpscout ──
	sealed class Fake
	{
		internal readonly List<string> Calls = new List<string>(); internal readonly List<int> Caps = new List<int>();
		internal Func<string, WarpscoutScan.Exec> Answer;
		/// <summary>0.12.0-scan-window: optional stream — lines sent to onLine (each after its delay ms) before the run returns.</summary>
		internal Func<string, List<(int Ms, string Line)>> Stream;
		internal async Task<WarpscoutScan.Exec> Run(string exe, string args, int cap, CancellationToken ct, Action<string> onLine)
		{
			lock (Calls) { Calls.Add(args); Caps.Add(cap); }
			var st = Stream?.Invoke(args);
			if (st != null) foreach (var (ms, line) in st) { await Task.Delay(ms); onLine?.Invoke(line); }
			return Answer(args);
		}
		internal int Count(string prefix) { lock (Calls) return Calls.Count(c => c.StartsWith(prefix)); }
	}
	static WarpscoutScan.Exec Ok0(string o) => new WarpscoutScan.Exec { Exit = 0, Out = o };

	static async Task Runtime()
	{
		string exe = Path.Combine(Paths.Root, "engines", "warpscout.exe");
		Directory.CreateDirectory(Path.GetDirectoryName(exe)); File.WriteAllText(exe, "fake");
		var jobs = WarpscoutScan.Jobs(new[] { "masque4", "masque-nat64-de" }, RoutePlan.Nat64Prefixes);
		Ok("jobs: IPv4 pools + NAT64 de with its embedded /24s", jobs.Count == 2 && jobs[0].Key == "masque-nat64-de" && jobs[0].Targets == WarpscoutPlan.Nat64Targets("2a01:4f8:c2c:123f:64::") && jobs[1].Key == "masque4" && jobs[1].Targets == null);
		var v4 = new List<(string, string)> { ("masque4", null) };
		var f = new Fake();
		f.Answer = args =>
		{
			if (args.StartsWith("register ")) { Directory.CreateDirectory(Path.GetDirectoryName(WarpscoutScan.AccountFile)); File.WriteAllText(WarpscoutScan.AccountFile, "{}"); return Ok0(""); }
			if (args.StartsWith("scan ")) return args.Contains(" -target ") ? Ok0(Doc("[2a01:4f8:c2c:123f:64::a29f:c611]:8443", new[] { ("[2a01:4f8:c2c:123f:64::a29f:c611]:8443", (double?)90.0, (double?)0.0, false) }, 14)) : Ok0(Good);
			return Ok0("");
		};
		WarpscoutScan.Run = f.Run;
		int cap = WarpscoutPlan.ScanCapMs(ScanLevel.For(30));

		var o = await WarpscoutScan.RunAsync(exe, "net-A", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		Ok("run: registers once (no account yet), then scans", f.Count("register ") == 1 && f.Count("scan ") == 1 && f.Calls[0].StartsWith("register ") && File.Exists(WarpscoutScan.AccountFile), string.Join(" | ", f.Calls));
		Ok("run: scan with our account, aether's SNI and the level's sample", f.Calls.Last() == WarpscoutPlan.ScanArgs(WarpscoutScan.AccountFile, "www.cloudflare.com", 2), f.Calls.Last());
		Ok("run: the scan is killed at its cap", f.Caps.Last() == cap);
		Ok("run: best endpoint for masque4", o.For("masque4")?.Best == "162.159.199.17:8443" && o.Sni == "www.cloudflare.com" && !o.For("masque4").FromCache);
		Ok("run: log line names warpscout, SNI and results", o.Lines.Any(l => l.Contains("warpscout masque4 (masque-h2, SNI www.cloudflare.com, -P): 28 endpoints, 3 passed data, 2 torn down → best 162.159.199.17:8443 42 ms")), string.Join(" | ", o.Lines));

		f.Calls.Clear();
		var o2 = await WarpscoutScan.RunAsync(exe, "net-A", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		Ok("cache: same network → no warpscout at all, same endpoints", f.Calls.Count == 0 && o2.For("masque4")?.FromCache == true && o2.For("masque4").Ranked.SequenceEqual(new[] { "162.159.199.17:8443", "162.159.198.5:443", "162.159.198.9:4500" }), string.Join(" | ", f.Calls));
		var o3 = await WarpscoutScan.RunAsync(exe, "net-B", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		Ok("cache: per network (another uplink scans)", f.Count("scan ") == 1 && f.Count("register ") == 0 && o3.For("masque4") != null);
		f.Calls.Clear();
		await WarpscoutScan.RunAsync(exe, "net-A", v4, 2, cap, true, Task.FromResult(true), CancellationToken.None);
		Ok("fresh scan (after a failed race) ignores the cache", f.Count("scan ") == 1);
		f.Calls.Clear();
		Ok("forget: the key's endpoints are dropped", WarpscoutScan.Forget("net-A", "masque4") && !WarpscoutScan.Forget("net-A", "masque4"));
		await WarpscoutScan.RunAsync(exe, "net-A", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		Ok("forget: next connect scans that key again", f.Count("scan ") == 1);
		var raw = File.ReadAllText(Path.Combine(Paths.Root, "warpscout", "net-A.txt"));
		var c = WarpscoutScan.ParseCache(raw);
		Ok("cache file round-trip", WarpscoutScan.FormatCache(c) == raw.Trim() && c.Rows.Count == 3 && c.Rows.All(x => x.Key == "masque4"), raw);
		var old = WarpscoutScan.ParseCache("masque4|162.159.198.5:443|" + (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 8 * 86400));
		Ok("cache: older than 7 days is not used", WarpscoutScan.Fresh(old, "masque4", DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Count == 0);

		// NAT64 with and without IPv6
		f.Calls.Clear();
		var oN = await WarpscoutScan.RunAsync(exe, "net-C", jobs, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		Ok("NAT64: scanned through the gateway with -target (one round) next to the IPv4 scan", f.Count("scan ") == 2 && f.Calls.Any(x => x == WarpscoutPlan.ScanArgs(WarpscoutScan.AccountFile, "www.cloudflare.com", WarpscoutPlan.Nat64Sample, WarpscoutPlan.Nat64Targets("2a01:4f8:c2c:123f:64::")))
			&& oN.For("masque-nat64-de")?.Best == "[2a01:4f8:c2c:123f:64::a29f:c611]:8443", string.Join(" | ", f.Calls));
		f.Calls.Clear();
		var oNo = await WarpscoutScan.RunAsync(exe, "net-D", jobs, 2, cap, false, Task.FromResult(false), CancellationToken.None);
		Ok("NAT64: no IPv6 → not scanned (IPv4 still is)", f.Count("scan ") == 1 && !f.Calls.Any(x => x.Contains("-target")) && oNo.For("masque-nat64-de") == null && oNo.For("masque4") != null);

		// nothing passes with aether's SNI → find-sni in the background → next connect uses its SNI
		f.Calls.Clear();
		f.Answer = args => args.StartsWith("scan ") ? new WarpscoutScan.Exec { Exit = 1, Out = None, Err = "no MASQUE endpoint passed data - this network blocks it, try -p awg\n" }
			: args.StartsWith("find-sni ") ? Ok0("warpscout.exe scan -proto masque-h2 -masque-sni www.apple.com\n") : Ok0("");
		var oF = await WarpscoutScan.RunAsync(exe, "net-E", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		string found = oF.SniSearch == null ? null : await oF.SniSearch;
		Ok("blocked SNI: no endpoint for the engine", oF.For("masque4") == null && oF.Lines.Any(l => l.Contains("0 passed data")));
		Ok("blocked SNI: find-sni -p masque-h2 runs (README «If nothing works», MASQUE step)", f.Count("find-sni ") == 1 && found == "www.apple.com" && f.Calls.Contains(WarpscoutPlan.FindSniArgs(WarpscoutScan.AccountFile)), string.Join(" | ", f.Calls));
		Ok("blocked SNI: the found SNI is kept for this network only", WarpscoutScan.SniFor("net-E") == "www.apple.com" && WarpscoutScan.SniFor("net-A") == "www.cloudflare.com");
		f.Calls.Clear();
		f.Answer = args => args.StartsWith("scan ") ? Ok0(Good) : Ok0("");
		var oG = await WarpscoutScan.RunAsync(exe, "net-E", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		Ok("next connect scans with the found SNI and hands it to the engine", f.Calls.Count == 1 && f.Calls[0].Contains(" -masque-sni www.apple.com ") && oG.Sni == "www.apple.com" && oG.For("masque4") != null, string.Join(" | ", f.Calls));
		f.Calls.Clear();
		var oG2 = await WarpscoutScan.RunAsync(exe, "net-E", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		Ok("cached endpoints keep the SNI they were proved with", f.Calls.Count == 0 && oG2.Sni == "www.apple.com" && oG2.For("masque4")?.FromCache == true);

		// endpoints proved with the old SNI are not handed to the engine with the new one
		f.Calls.Clear();
		f.Answer = args => args.StartsWith("scan ") ? (args.Contains(" -target ") ? Ok0(Doc("[2a01:4f8:c2c:123f:64::a29f:c611]:8443", new[] { ("[2a01:4f8:c2c:123f:64::a29f:c611]:8443", (double?)90.0, (double?)0.0, false) }, 14)) : Ok0(None))
			: args.StartsWith("find-sni ") ? Ok0("warpscout.exe scan -proto masque-h2 -masque-sni www.microsoft.com\n") : Ok0("");
		var oH = await WarpscoutScan.RunAsync(exe, "net-H", jobs, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		if (oH.SniSearch != null) await oH.SniSearch;
		f.Calls.Clear();
		f.Answer = args => args.StartsWith("scan ") ? Ok0(args.Contains(" -target ") ? Doc("[2a01:4f8:c2c:123f:64::a29f:c622]:443", new[] { ("[2a01:4f8:c2c:123f:64::a29f:c622]:443", (double?)80.0, (double?)0.0, false) }, 14) : Good) : Ok0("");
		var oH2 = await WarpscoutScan.RunAsync(exe, "net-H", jobs, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		Ok("new SNI → endpoints cached with the old SNI are scanned again with it", oH.For("masque-nat64-de") != null && f.Count("scan ") == 2 && f.Calls.All(x => x.Contains(" -masque-sni www.microsoft.com "))
			&& oH2.For("masque-nat64-de")?.Best == "[2a01:4f8:c2c:123f:64::a29f:c622]:443" && oH2.Sni == "www.microsoft.com", string.Join(" | ", f.Calls));

		// ── 0.12.1 (owner field logs: masque-nat64-de / -uk / masque4 «0 passed» every time, find-sni never finds one): per-network dead-key memory ──
		{
			long now0 = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
			f.Calls.Clear();
			f.Answer = args => args.StartsWith("scan ") ? new WarpscoutScan.Exec { Exit = 1, Out = None, Err = "no MASQUE endpoint passed data\n" } : args.StartsWith("find-sni ") ? Ok0("no SNI found\n") : Ok0("");
			var z1 = await WarpscoutScan.RunAsync(exe, "net-Z", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
			string zs = z1.SniSearch == null ? "none" : await z1.SniSearch;
			var cz1 = WarpscoutScan.ParseCache(File.ReadAllText(Path.Combine(Paths.Root, "warpscout", "net-Z.txt")));
			Ok("dead: first 0-passed scan is remembered (1), the key is still scanned", f.Count("scan ") == 1 && z1.Skipped.Count == 0 && cz1.Dead.TryGetValue("masque4", out var d1) && d1.Zeros == 1 && Math.Abs(d1.At - now0) < 60, string.Join(" | ", f.Calls));
			Ok("dead: find-sni ran once and found nothing → remembered for this network", f.Count("find-sni ") == 1 && zs == null && cz1.NoSniAt > 0 && !WarpscoutScan.SniSearchAllowed(cz1, now0 + 5), zs ?? "null");
			f.Calls.Clear();
			var z2 = await WarpscoutScan.RunAsync(exe, "net-Z", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
			var cz2 = WarpscoutScan.ParseCache(File.ReadAllText(Path.Combine(Paths.Root, "warpscout", "net-Z.txt")));
			Ok("dead: REPRO second 0-passed scan → count 2; find-sni NOT run again on this network", f.Count("scan ") == 1 && f.Count("find-sni ") == 0 && z2.SniSearch == null && cz2.Dead["masque4"].Zeros == 2
				&& z2.Lines.Any(l => l.Contains("find-sni already found nothing on this network")), string.Join(" | ", z2.Lines));
			f.Calls.Clear(); var handed = new List<WarpscoutScan.KeyResult>();
			var z3 = await WarpscoutScan.RunAsync(exe, "net-Z", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None, onKey: kr => handed.Add(kr));
			Ok("dead: REPRO third connect → no warpscout at all (the scan never answered here), key skipped", f.Calls.Count == 0 && z3.Skipped.SequenceEqual(new[] { "masque4" }) && z3.For("masque4") == null
				&& z3.Lines.Any(l => l.StartsWith("warpscout masque4: skipped — 0 passed in the last 2 scans on this network")), string.Join(" | ", z3.Lines));
			Ok("dead: the engine is told at once (empty result → its own scan, no wait for the scanner)", handed.Count == 1 && handed[0].Key == "masque4" && handed[0].Ranked.Count == 0);
			var z3f = await WarpscoutScan.RunAsync(exe, "net-Z", v4, 2, cap, true, Task.FromResult(true), CancellationToken.None);
			Ok("dead: a fresh scan (after a failed race) still skips the dead key", f.Calls.Count == 0 && z3f.Skipped.Contains("masque4"));
			var y = await WarpscoutScan.RunAsync(exe, "net-Y", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
			if (y.SniSearch != null) await y.SniSearch; // its background find-sni must end before the next one (CI 51545831877: one at a time → the later test got none)
			Ok("dead: per network — another network scans the same key", f.Count("scan ") == 1 && y.Skipped.Count == 0);
			// a scan with no result (crash / cut JSON) is not «0 passed»
			f.Calls.Clear(); f.Answer = args => new WarpscoutScan.Exec { Exit = -1, TimedOut = true, Out = "{\"version\": 1, \"tot" };
			await WarpscoutScan.RunAsync(exe, "net-X", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
			await WarpscoutScan.RunAsync(exe, "net-X", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
			var cx = WarpscoutScan.ParseCache(File.Exists(Path.Combine(Paths.Root, "warpscout", "net-X.txt")) ? File.ReadAllText(Path.Combine(Paths.Root, "warpscout", "net-X.txt")) : "");
			Ok("dead: a scan with no result never counts as 0 passed", f.Count("scan ") == 2 && cx.Dead.Count == 0);
			// a passing scan clears the mark: zero, pass, zero → 1 (scanned again next time)
			f.Answer = args => args.StartsWith("scan ") ? new WarpscoutScan.Exec { Exit = 1, Out = None } : Ok0("");
			var w0 = await WarpscoutScan.RunAsync(exe, "net-W", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
			if (w0.SniSearch != null) await w0.SniSearch;
			f.Answer = args => args.StartsWith("scan ") ? Ok0(Good) : Ok0("");
			await WarpscoutScan.RunAsync(exe, "net-W", v4, 2, cap, true, Task.FromResult(true), CancellationToken.None);
			var cw = WarpscoutScan.ParseCache(File.ReadAllText(Path.Combine(Paths.Root, "warpscout", "net-W.txt")));
			Ok("dead: a scan that passes clears the mark", cw.Dead.Count == 0 && cw.Rows.Count > 0);
			// NAT64 de dead while the IPv4 key keeps working (owner: nat64-fi works, de / uk never)
			var jde = WarpscoutScan.Jobs(new[] { "masque4", "masque-nat64-de" }, RoutePlan.Nat64Prefixes);
			f.Answer = args => args.StartsWith("scan ") ? (args.Contains(" -target ") ? new WarpscoutScan.Exec { Exit = 1, Out = None } : Ok0(Good)) : Ok0("");
			f.Calls.Clear();
			await WarpscoutScan.RunAsync(exe, "net-V", jde, 2, cap, false, Task.FromResult(true), CancellationToken.None);
			await WarpscoutScan.RunAsync(exe, "net-V", jde, 2, cap, true, Task.FromResult(true), CancellationToken.None);
			f.Calls.Clear();
			var v3 = await WarpscoutScan.RunAsync(exe, "net-V", jde, 2, cap, true, Task.FromResult(true), CancellationToken.None);
			Ok("dead: NAT64 de skipped after two 0-passed scans while masque4 is still scanned", v3.Skipped.SequenceEqual(new[] { "masque-nat64-de" }) && f.Count("scan ") == 1 && !f.Calls.Any(x => x.Contains(" -target ")) && v3.For("masque4") != null, string.Join(" | ", f.Calls));
			// a new SNI for the network (find-sni found one) clears every dead mark: the keys are tried again with it
			f.Answer = args => args.StartsWith("scan ") ? new WarpscoutScan.Exec { Exit = 1, Out = None } : args.StartsWith("find-sni ") ? Ok0("warpscout.exe scan -proto masque-h2 -masque-sni www.apple.com\n") : Ok0("");
			var u1 = await WarpscoutScan.RunAsync(exe, "net-U", jde, 2, cap, false, Task.FromResult(true), CancellationToken.None);
			string us = u1.SniSearch == null ? null : await u1.SniSearch;
			var cu = WarpscoutScan.ParseCache(File.ReadAllText(Path.Combine(Paths.Root, "warpscout", "net-U.txt")));
			Ok("dead: a new SNI clears the marks (and the find-sni failure)", us == "www.apple.com" && cu.Sni == "www.apple.com" && cu.Dead.Count == 0 && cu.NoSniAt == 0, (us ?? "null") + " " + WarpscoutScan.FormatCache(cu));
			// pure rules
			var pc = new WarpscoutScan.Cache();
			WarpscoutScan.MarkZero(pc, "masque4", 1000);
			Ok("rule: one zero is not dead", !WarpscoutScan.IsDead(pc, "masque4", 1001) && WarpscoutScan.DeadAfter == 2);
			WarpscoutScan.MarkZero(pc, "masque4", 2000);
			long age = (long)WarpscoutScan.DeadMaxAge.TotalSeconds;
			Ok("rule: two zeros in a row → dead until DeadMaxAge (3 days) after the last", WarpscoutScan.IsDead(pc, "masque4", 2001) && WarpscoutScan.IsDead(pc, "masque4", 2000 + age - 1) && !WarpscoutScan.IsDead(pc, "masque4", 2000 + age) && age == 3 * 86400);
			Ok("rule: other keys / null cache are not dead", !WarpscoutScan.IsDead(pc, "masque-nat64-fi", 2001) && !WarpscoutScan.IsDead(null, "masque4", 2001) && !WarpscoutScan.IsDead(pc, null, 2001));
			var pe = new WarpscoutScan.Cache(); WarpscoutScan.MarkZero(pe, "masque4", 1000); WarpscoutScan.MarkZero(pe, "masque4", 1000 + age);
			Ok("rule: a zero after the memory expired starts again at 1", pe.Dead["masque4"].Zeros == 1 && pe.Dead["masque4"].At == 1000 + age);
			WarpscoutScan.MarkPassed(pc, "masque4");
			Ok("rule: passed clears", !pc.Dead.ContainsKey("masque4"));
			var ps = new WarpscoutScan.Cache { NoSniAt = 5000 };
			Ok("rule: find-sni allowed with no failure, not within 3 days of one, again after", WarpscoutScan.SniSearchAllowed(new WarpscoutScan.Cache(), 5000) && WarpscoutScan.SniSearchAllowed(null, 5000)
				&& !WarpscoutScan.SniSearchAllowed(ps, 5001) && !WarpscoutScan.SniSearchAllowed(ps, 5000 + age - 1) && WarpscoutScan.SniSearchAllowed(ps, 5000 + age));
			var rt = new WarpscoutScan.Cache { Sni = "www.apple.com", NoSniAt = 77 }; rt.Dead["masque-nat64-uk"] = (3, 99); rt.Dead["masque4"] = (2, 98); rt.Rows.Add(("masque-nat64-fi", "[2a01::1]:443", 55));
			var txt = WarpscoutScan.FormatCache(rt); var back = WarpscoutScan.ParseCache(txt);
			Ok("cache: dead / nosni lines round-trip", txt == "sni=www.apple.com\nnosni=77\ndead=masque-nat64-uk|3|99\ndead=masque4|2|98\nmasque-nat64-fi|[2a01::1]:443|55"
				&& back.NoSniAt == 77 && back.Dead["masque-nat64-uk"] == (3, 99L) && back.Dead["masque4"] == (2, 98L) && back.Rows.Count == 1 && back.Sni == "www.apple.com", txt);
			var bad = WarpscoutScan.ParseCache("dead=wg4|2|9\ndead=masque4|0|9\ndead=masque4|x|9\nnosni=abc");
			Ok("cache: bad dead / nosni lines ignored", bad.Dead.Count == 0 && bad.NoSniAt == 0);
		}

		// failures never block: no account, garbage output, no exe
		f.Calls.Clear();
		File.Delete(WarpscoutScan.AccountFile);
		f.Answer = args => new WarpscoutScan.Exec { Exit = 1, Err = "registration failed: blocked\n" };
		var oR = await WarpscoutScan.RunAsync(exe, "net-F", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		Ok("registration fails → no scan, no endpoint, retried next connect", f.Count("register ") == 1 && f.Count("scan ") == 0 && oR.For("masque4") == null && oR.Lines.Any(l => l.Contains("registration failed")));
		f.Answer = args => { if (args.StartsWith("register ")) { File.WriteAllText(WarpscoutScan.AccountFile, "{}"); return Ok0(""); } return new WarpscoutScan.Exec { Exit = -1, TimedOut = true, Out = "{\"version\": 1, \"tot" }; };
		var oT = await WarpscoutScan.RunAsync(exe, "net-F", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		Ok("scan killed at its cap / cut JSON → no endpoint", oT.For("masque4") == null && oT.Lines.Any(l => l.Contains("killed at its cap")));
		f.Calls.Clear();
		var oX = await WarpscoutScan.RunAsync(Path.Combine(Paths.Root, "nope.exe"), "net-G", v4, 2, cap, false, Task.FromResult(true), CancellationToken.None);
		Ok("no warpscout.exe → nothing run", f.Calls.Count == 0 && oX.For("masque4") == null);
		await StreamRuntime(exe);
	}

	/// <summary>The real binary: our flags must be accepted (flag errors exit 2 before the account is read).</summary>
	static async Task Real(string exe, Func<string, string, int, CancellationToken, Action<string>, Task<WarpscoutScan.Exec>> run)
	{
		WarpscoutScan.Run = run;
		try { File.Delete(WarpscoutScan.AccountFile); } catch { }
		string missing = Path.Combine(Paths.Root, "no-account.json");
		foreach (var (what, args) in new[] { ("scan", WarpscoutPlan.ScanArgs(missing, WarpscoutPlan.DefaultSni, 2)), ("scan NAT64", WarpscoutPlan.ScanArgs(missing, "www.apple.com", 1, WarpscoutPlan.Nat64Targets("2a01:4f8:c2c:123f:64::"))), ("find-sni", WarpscoutPlan.FindSniArgs(missing)) })
		{
			var r = await WarpscoutScan.Run(exe, args, 20000, CancellationToken.None, null);
			Ok($"real warpscout accepts our {what} flags", r.Exit != 2 && r.Err.Contains("no WARP account"), $"exit {r.Exit}: {r.Err.Trim()}");
		}
		var bad = await WarpscoutScan.Run(exe, "scan -p masque-h2 -no-such-flag", 20000, CancellationToken.None, null);
		Ok("real warpscout rejects an unknown flag with exit 2 (so the check above means something)", bad.Exit == 2, $"exit {bad.Exit}");
		var ver = await WarpscoutScan.Run(exe, "version", 20000, CancellationToken.None, null);
		Ok("real warpscout is v0.19.0", ver.Out.Trim() == "0.19.0", ver.Out.Trim());
		if (Environment.GetEnvironmentVariable("RAH_WS_LIVE") != "1") return;
		var sw = System.Diagnostics.Stopwatch.StartNew();
		var o = await WarpscoutScan.RunAsync(exe, "live", WarpscoutScan.Jobs(new[] { "masque4" }, RoutePlan.Nat64Prefixes), WarpscoutPlan.SampleFor(ScanLevel.For(30)), WarpscoutPlan.ScanCapMs(ScanLevel.For(30)), true, Task.FromResult(false), CancellationToken.None);
		foreach (var l in o.Lines) Console.WriteLine("LIVE " + l);
		Console.WriteLine($"LIVE warpscout masque4: {(o.For("masque4") != null ? "best " + o.For("masque4").Best + " → aether " + WarpscoutPlan.EngineArgs("masque", "--masque --h2", "masque4", o.For("masque4").Best, o.Sni) : "none")} — {sw.ElapsedMilliseconds} ms");
		if (o.SniSearch != null) { var s = await o.SniSearch; Console.WriteLine("LIVE find-sni: " + (s ?? "none")); }
	}

	static int Main()
	{
		try
		{
			var realRun = WarpscoutScan.Run;
			Pure();
			V6Bypass();
			Stream();
			Wiring();
			Runtime().GetAwaiter().GetResult();
			var ws = Environment.GetEnvironmentVariable("RAH_WARPSCOUT");
			if (!string.IsNullOrEmpty(ws)) Real(ws, realRun).GetAwaiter().GetResult();
		}
		catch (Exception ex) { Ok("no-exception", false, ex.ToString()); }
		finally { try { Directory.Delete(Paths.Root, true); } catch { } }
		Console.WriteLine(fail == 0 ? "ALL OK" : $"{fail} FAILED");
		return fail == 0 ? 0 : 1;
	}
}
}
