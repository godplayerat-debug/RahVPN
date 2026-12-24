// 0.12.2-pro-panels part 3, kept in 0.12.3 without BPB: the server names an xray method dials are resolved outside the TUN (no loop through
// xray itself), FreeConfig.EngineHosts, the TUN check's DNS rule for answers by IP, the «کانفیگ رایگان» label of the TUN check, and the
// themed scrolling of «پنل‌ها». Mutants: tools/promutants.ps1 (SingBoxConfig.cs -p:SbSrc, TunCheck.cs / FreeConfig.cs compiled in;
// Engines.cs / ProPanels.cs read as text).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Rah
{
	static partial class P
	{
		static Task Pro3(string root)
		{
			Console.WriteLine("── server names of the method's engine resolved outside the TUN ──");
			string eng = Src(root, "src/app/Rah/Engines.cs"), pp = Src(root, "src/app/Rah/ProPanels.cs");
			var hosts = new[] { "cfg1.example.org", "104.21.76.172", "www.speedtest.net", "[2606:4700::6810:84e5]", "CFG1.example.org." };
			string cfg = SingBoxConfig.Build(10890, true, "VPN-Engine-v8.exe", engineHosts: hosts);
			string defCfg = SingBoxConfig.Build(10801, true);
			var rules = JsonDocument.Parse(cfg).RootElement.GetProperty("dns").GetProperty("rules").EnumerateArray().ToList();
			var hostRule = rules.FirstOrDefault(r => r.TryGetProperty("domain", out _) && r.GetProperty("server").GetString() == "dns-engine");
			var dom = hostRule.ValueKind == JsonValueKind.Object ? hostRule.GetProperty("domain").EnumerateArray().Select(x => x.GetString()).ToList() : new List<string>();
			Ok("the engine's server names are resolved outside the TUN (dns-engine), not through xray itself (loop)", dom.SequenceEqual(new[] { "cfg1.example.org", "www.speedtest.net" }), string.Join(",", dom));
			Ok("server-name rule comes right after the own-engine rule (before the app / final dns-remote)", rules.Count > 1 && rules[1].TryGetProperty("domain", out _));
			Ok("ServerDomains: lower-case, trailing dot, no IPs / IPv6 / bare names / junk, no duplicates, null when none",
				SingBoxConfig.ServerDomains(new[] { "A.Example.COM.", "a.example.com", "1.2.3.4", "[::1]", "2606:4700::1", "localhost", "bad host.com", "x_y.example.org", "" })?.SequenceEqual(new[] { "a.example.com", "x_y.example.org" }) == true
				&& SingBoxConfig.ServerDomains(new[] { "Only.UPPER.Example.NET" })?.SequenceEqual(new[] { "only.upper.example.net" }) == true
				&& SingBoxConfig.ServerDomains(new[] { "1.2.3.4" }) == null && SingBoxConfig.ServerDomains(null) == null);
			Ok("no server names → no domain rule (default config unchanged)", !defCfg.Contains("\"domain\":") && SingBoxConfig.Build(10801, true, engineHosts: new[] { "1.2.3.4" }) == defCfg);
			Ok("system DNS of the TUN stays DoH 1.1.1.1 through the method", JsonDocument.Parse(defCfg).RootElement.GetProperty("dns").GetProperty("servers").EnumerateArray().Any(x => x.GetProperty("tag").GetString() == "dns-remote"
				&& x.GetProperty("server").GetString() == "1.1.1.1" && x.GetProperty("detour").GetString() == "proxy") && SingBoxConfig.RemoteDns == "1.1.1.1");
			var free = new List<FreeConfig.Link> { new() { Host = "a.example.com" }, new() { Host = "1.2.3.4" }, new() { Host = "a.example.com" }, new() { Host = "b.example.com" }, new() { Host = "c.example.com" }, new() { Host = "d.example.com" } };
			Ok("FreeConfig.EngineHosts = the hosts of the best + warm backups (the same links as EngineConfig)", FreeConfig.EngineHosts(free).SequenceEqual(new[] { "a.example.com", "1.2.3.4", "b.example.com" }) && FreeConfig.Backups == 3, string.Join(",", FreeConfig.EngineHosts(free)));
			Ok("engine: TUN gets the server names; set for free configs", eng.Contains("engineHosts: c.ServerHosts,") && eng.Contains("\t\t\tServerHosts = FreeConfig.EngineHosts(o.Ranked);"));

			Console.WriteLine("── system traffic check (TunVerify rules) ──");
			var before = new Trace { Ip = "5.1.2.3", Loc = "IR" }; var race = new Trace { Ip = "141.1.2.3", Loc = "DE" };
			var tr = new Trace { Ip = "141.1.2.3", Loc = "DE" };
			Ok("an answer by IP (no DNS through the tunnel yet) does not pass", (TunCheck.Accept(TunPath.Psiphon, true, false, race, before, new Probe { Target = "https://1.1.1.1/cdn-cgi/trace", Answered = true, ViaName = false, Trace = tr }, false, 0, 0) ?? "").StartsWith(TunCheck.CritDns));
			Ok("the same answer passes once DNS answered, or by name", TunCheck.Accept(TunPath.Psiphon, true, false, race, before, new Probe { Answered = true, ViaName = false, Trace = tr }, true, 0, 0) == null
				&& TunCheck.Accept(TunPath.Psiphon, true, false, race, before, new Probe { Answered = true, ViaName = true, Trace = tr }, false, 0, 0) == null);
			Ok("Psiphon path waits for a trace on a 204", (TunCheck.Accept(TunPath.Psiphon, true, false, race, before, new Probe { Answered = true, ViaName = true }, true, 0, 0) ?? "").StartsWith(TunCheck.CritExit));
			Ok("TUN check targets: the same 3 for every path (no BPB path)", Enum.GetValues(typeof(TunPath)).Cast<TunPath>().All(p => TunProbe.TargetsFor(p) == TunProbe.Targets) && TunProbe.Targets.Length == 3 && Enum.GetNames(typeof(TunPath)).Length == 4);
			Ok("log label: «کانفیگ رایگان» for the free-config xray, «Psiphon» / «Warp» otherwise", TunCheck.Label(TunPath.Psiphon, true) == "کانفیگ رایگان" && TunCheck.Label(TunPath.Psiphon) == "Psiphon" && TunCheck.Label(TunPath.Warp) == "Warp");
			Ok("engine: the TUN check line uses the label", eng.Contains("آزمون عبور ترافیک سیستم ({TunCheck.Label(path, c.Free)}") && eng.Contains("TunCheck.PathFor(c.Hybrid, engineDirect, c.Psiphon, c.Reverse, c.Free || c.FreeBranch);"));

			Console.WriteLine("── «پنل‌ها»: themed scrolling (text) ──");
			Ok("panels: the page scrolls in the themed ScrollBody (no native scrollbar)", pp.Contains("scroll = new ScrollBody {") && pp.Contains("AutoScroll = false") && !pp.Contains("AutoScroll = true")
				&& pp.Contains("internal const int RowWidth = PageWidth - 2 * PagePad - 16;"));
			Ok("panels: padding 8 + 8, rows clear of the themed thumb", pp.Contains("Padding = new Padding(PagePad, 6, PagePad, 12)") && pp.Contains("internal const int PagePad = 8;") && pp.Contains("internal const int PageWidth = MainFormWidth - 2;"));
			return Task.CompletedTask;
		}
	}
}
