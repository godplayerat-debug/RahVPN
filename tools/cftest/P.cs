// 0.12.0-cf stage 2 (user request 2026-12-21): «مسیر کلادفلر» — sites on Cloudflare via a clean Cloudflare edge IP + ByeDPI (rah-outline -mode cf,
// the «front»), everything else and every edge failure through the chosen manual method. Offered for every manual mode, never in Auto (unchanged)
// or Hybrid / the serverless Direct (built in); default off; a combined method is never titled «مستقیم». Each check fails without the part it
// covers: tools/cfmutants.ps1 mutates CfPlan.cs / Methods.cs / SingBoxConfig.cs (compiled) and Engines.cs / MainForm.cs (wiring, read as text;
// RAH_CF_SRC=«relative path=mutated copy» points a wiring check at the mutant).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rah
{
	/// <summary>Methods.cs needs only Paths.Root (methods.txt); the test never saves.</summary>
	internal static class Paths { internal static readonly string Root = Path.Combine(Path.GetTempPath(), "rahvpn-cftest"); }

	static class P
	{
		static int fail;
		static void Ok(string name, bool cond, string detail = "")
		{
			Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
			if (!cond) fail++;
		}
		static string Root()
		{
			for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
				if (File.Exists(Path.Combine(d.FullName, "src", "app", "Rah", "CfPlan.cs"))) return d.FullName;
			for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
				if (File.Exists(Path.Combine(d.FullName, "src", "app", "Rah", "CfPlan.cs"))) return d.FullName;
			throw new Exception("repo root not found");
		}
		/// <summary>Source text for the wiring checks; RAH_CF_SRC=«src/app/Rah/Engines.cs=/tmp/mutant.cs» (cfmutants) replaces one file.</summary>
		static string Src(string root, string rel)
		{
			var o = Environment.GetEnvironmentVariable("RAH_CF_SRC");
			if (!string.IsNullOrEmpty(o)) { int i = o.IndexOf('='); if (i > 0 && o.Substring(0, i) == rel) return File.ReadAllText(o.Substring(i + 1)).Replace("\r", ""); }
			return File.ReadAllText(Path.Combine(root, rel)).Replace("\r", "");
		}

		static int Main()
		{
			string root = Root();
			var manual = new[] { Mode.Foreign, Mode.WireGuard, Mode.Masque, Mode.Psiphon, Mode.Outline, Mode.Direct };

			// ── offered for every manual mode; never Auto (unchanged) or Hybrid (built in) ──
			foreach (Mode m in Enum.GetValues(typeof(Mode)))
				Ok($"offered {m}", CfPlan.Offered(m) == manual.Contains(m), CfPlan.Offered(m).ToString());
			Ok("keys per manual mode", CfPlan.Key(Mode.WireGuard) == "cf.wireguard" && CfPlan.Key(Mode.Masque) == "cf.masque" && CfPlan.Key(Mode.Psiphon) == "cf.psiphon"
				&& CfPlan.Key(Mode.Outline) == "cf.outline" && CfPlan.Key(Mode.Direct) == "cf.direct" && CfPlan.Key(Mode.Foreign) == "cf.foreign", string.Join(",", CfPlan.Keys));
			Ok("no key for Auto / Hybrid", CfPlan.Key(Mode.Auto) == null && CfPlan.Key(Mode.Hybrid) == null && CfPlan.Keys.Length == 6);

			// ── combined: only when turned on, never with the method's own built-in route ──
			foreach (var m in manual)
				Ok($"combined {m} on", CfPlan.Combined(m, CfPlan.On, false, false) && !CfPlan.Combined(m, CfPlan.Off, false, false) && !CfPlan.Combined(m, null, false, false));
			Ok("Auto never combined", !CfPlan.Combined(Mode.Auto, CfPlan.On, false, false));
			Ok("Hybrid never combined", !CfPlan.Combined(Mode.Hybrid, CfPlan.On, true, false) && !CfPlan.Combined(Mode.Hybrid, CfPlan.On, false, false));
			Ok("hybrid engine never combined", !CfPlan.Combined(Mode.Direct, CfPlan.On, true, false));
			Ok("serverless Direct (direct-pure) has it built in", !CfPlan.Combined(Mode.Direct, CfPlan.On, false, true) && CfPlan.Combined(Mode.Direct, CfPlan.On, false, false));
			Ok("runs: off in «only these through the tunnel»", CfPlan.Runs(Mode.WireGuard, CfPlan.On, false, false, false) && !CfPlan.Runs(Mode.WireGuard, CfPlan.On, false, false, true));
			Ok("runs: follows Combined", !CfPlan.Runs(Mode.WireGuard, CfPlan.Off, false, false, false) && !CfPlan.Runs(Mode.Auto, CfPlan.On, false, false, false) && !CfPlan.Runs(Mode.Direct, CfPlan.On, false, true, false));
			Ok("built in: Direct with exit «direct» only", CfPlan.BuiltIn(Mode.Direct, "direct") && !CfPlan.BuiltIn(Mode.Direct, "race") && !CfPlan.BuiltIn(Mode.Direct, "psiphon") && !CfPlan.BuiltIn(Mode.Outline, "direct"));

			// ── front lifecycle in StartTun ──
			Ok("step: not wanted, none running", CfPlan.FrontStep(false, false, false, 0, 10813) == CfPlan.Step.None);
			Ok("step: not wanted, running → stop", CfPlan.FrontStep(false, true, true, 10813, 10813) == CfPlan.Step.Stop);
			Ok("step: wanted, none → start", CfPlan.FrontStep(true, false, false, 0, 10813) == CfPlan.Step.Start);
			Ok("step: same method, alive → keep (recovery / TUN restart)", CfPlan.FrontStep(true, true, true, 10813, 10813) == CfPlan.Step.Keep);
			Ok("step: dead front → restart", CfPlan.FrontStep(true, true, false, 10813, 10813) == CfPlan.Step.Restart);
			Ok("step: next method (other port) → restart", CfPlan.FrontStep(true, true, true, 10813, 10819) == CfPlan.Step.Restart);
			Ok("config port only when up", CfPlan.ConfigPort(true) == CfPlan.FrontPort && CfPlan.ConfigPort(false) == 0);
			Ok("dead front = engine death", CfPlan.FrontDead(true, true) && !CfPlan.FrontDead(true, false) && !CfPlan.FrontDead(false, true));

			// ── fix (CI 50738275278, engine-kill gate: recovered after 12.2 s, limit 5 s): option off → the front is never touched or waited
			//    for; option on → a recovery waits at most a short bounded time for it (then the method alone), a normal connect its ReadyWaitMs ──
			Ok("off: no wait for the front (connect or recovery)", CfPlan.FrontWaitMs(false, false) == 0 && CfPlan.FrontWaitMs(false, true) == 0);
			Ok("off and none running: front not touched", !CfPlan.Touches(false, false));
			Ok("off but one running: touched (to stop it)", CfPlan.Touches(false, true) && CfPlan.Touches(true, false) && CfPlan.Touches(true, true));
			Ok("on, recovery: short bounded wait (<= 1.5 s, gate 5 s)", CfPlan.FrontWaitMs(true, true) > 0 && CfPlan.FrontWaitMs(true, true) <= 1500, CfPlan.FrontWaitMs(true, true).ToString());
			Ok("on, connect: the normal ready wait", CfPlan.FrontWaitMs(true, false) == CfPlan.ReadyWaitMs && CfPlan.ReadyWaitMs > CfPlan.FrontWaitMs(true, true));

			// ── title: combined suffix, never «مستقیم» ──
			Ok("title: combined", CfPlan.Title("WireGuard", true) == "WireGuard + مسیر کلادفلر", CfPlan.Title("WireGuard", true));
			Ok("title: not combined unchanged", CfPlan.Title("اتصال مستقیم (بدون سرور)", false) == "اتصال مستقیم (بدون سرور)" && CfPlan.Title("Psiphon", false) == "Psiphon");
			foreach (var t in new[] { "WireGuard", "MASQUE", "Psiphon", "WARP از داخل Psiphon", "اتصال با NAT64", "ByeDPI + Psiphon", "ByeDPI + NAT64", "Outline + Psiphon", "Outline (بدون سرور)", "اتصال مستقیم (بدون سرور)", "اتصال مستقیم" })
				Ok($"title never «مستقیم»: {t}", !CfPlan.Title(t, true).Contains("مستقیم") && CfPlan.Title(t, true).EndsWith(" + مسیر کلادفلر"), CfPlan.Title(t, true));

			// ── front args: -mode cf in front of the method's SOCKS, clean IPs per network ──
			string fa = CfPlan.FrontArgs(10819, @"C:\R\engines\ciadpi.exe", @"C:\U\RahVPN\id\cf-front", "wifi-abc");
			Ok("args: -mode cf", fa.StartsWith("-mode cf "), fa);
			Ok("args: listens on the front port", fa.Contains($"-listen 127.0.0.1:{CfPlan.FrontPort} "));
			Ok("args: falls back to the method's SOCKS", fa.Contains("-cf-fallback 127.0.0.1:10819 "));
			Ok("args: ByeDPI desync", fa.Contains(@"-ciadpi ""C:\R\engines\ciadpi.exe""") && fa.Contains("-direct-strategy auto"));
			Ok("args: clean IPs per network", fa.Contains(@"-cf-cache ""C:\U\RahVPN\id\cf-front\cf-wifi-abc.txt"""));
			Ok("args: no NAT64 / no Psiphon (serverless edge)", !fa.Contains("-nat64") && !fa.Contains("psiphon"));

			// ── ports / ranges = engine ──
			string eng = Src(root, "src/app/Rah/Engines.cs"), rp = File.ReadAllText(Path.Combine(root, "src/app/Rah/RoutePlan.cs"));
			Ok("front port + its ciadpi port free", !Regex.IsMatch(eng + rp, $@"\b({CfPlan.FrontPort}|{CfPlan.FrontPort + 1})\b"), CfPlan.FrontPort.ToString());
			string go = File.ReadAllText(Path.Combine(root, "src/outline/cloudflare.go"));
			var gm = Regex.Match(go, @"var cloudflareRanges = \[\]string\{(.*?)\n\}", RegexOptions.Singleline);
			var goRanges = Regex.Matches(gm.Groups[1].Value, "\"([^\"]+)\"").Select(x => x.Groups[1].Value).ToArray();
			Ok("ranges = engine's (src/outline/cloudflare.go)", goRanges.Length == 22 && goRanges.SequenceEqual(CfPlan.Ranges), $"{CfPlan.Ranges.Length} vs {goRanges.Length}");
			Ok("web ports 80/443 only", CfPlan.Ports.OrderBy(x => x).SequenceEqual(new[] { 80, 443 }));

			// ── settings: default off, per mode, saved ──
			Ok("default off", CfPlan.Keys.All(k => Methods.Route(k) == CfPlan.Off) && Methods.CfRoutes[0].Id == CfPlan.Off);
			Methods.Apply(new[] { "cf.wireguard=on", "cf.psiphon=off", "cf.auto=on", "cf.hybrid=on" });
			Ok("saved choice read back", Methods.Route("cf.wireguard") == CfPlan.On && Methods.Route("cf.psiphon") == CfPlan.Off && Methods.Route("cf.masque") == CfPlan.Off);
			var lines = Methods.Lines();
			Ok("saved to methods.txt", lines.Contains("cf.wireguard=on") && lines.Contains("cf.psiphon=off"), string.Join(" ", lines));
			Ok("no Auto / Hybrid key accepted", !lines.Any(l => l.StartsWith("cf.auto") || l.StartsWith("cf.hybrid")));
			Methods.Apply(new[] { "cf.masque=bogus" });
			Ok("bad value → off", Methods.Route("cf.masque") == CfPlan.Off);
			Ok("option titles never «مستقیم»", Methods.CfRoutes.All(o => !o.Title.Contains("مستقیم")));

			// ── sing-box: Cloudflare ranges (TCP 80/443) → front, after Iran/split rules; not in only-mode; off without a front ──
			SingBoxConfig.EngineDir = Path.Combine(root, "engines");
			var cfg = JsonDocument.Parse(SingBoxConfig.Build(10813, true, "VPN-Engine-v8.exe", null, new[] { "aparat.com" }, cfPort: CfPlan.FrontPort)).RootElement;
			var outs = cfg.GetProperty("outbounds").EnumerateArray().ToList();
			var cfo = outs.FirstOrDefault(o => o.GetProperty("tag").GetString() == "cf");
			Ok("cf outbound = front SOCKS", cfo.ValueKind == JsonValueKind.Object && cfo.GetProperty("type").GetString() == "socks" && cfo.GetProperty("server_port").GetInt32() == CfPlan.FrontPort);
			Ok("proxy outbound = method", outs.Any(o => o.GetProperty("tag").GetString() == "proxy" && o.GetProperty("server_port").GetInt32() == 10813));
			var rules = cfg.GetProperty("route").GetProperty("rules").EnumerateArray().ToList();
			int iCf = rules.FindIndex(r => r.TryGetProperty("outbound", out var o) && o.GetString() == "cf" && r.TryGetProperty("ip_cidr", out _));
			Ok("cf rule present", iCf >= 0);
			if (iCf >= 0)
			{
				var r = rules[iCf];
				Ok("cf rule: the Cloudflare ranges", r.GetProperty("ip_cidr").EnumerateArray().Select(x => x.GetString()).SequenceEqual(CfPlan.Ranges));
				Ok("cf rule: TCP only", r.TryGetProperty("network", out var n) && n.GetString() == "tcp");
				Ok("cf rule: ports 80/443", r.TryGetProperty("port", out var pt) && pt.EnumerateArray().Select(x => x.GetInt32()).OrderBy(x => x).SequenceEqual(new[] { 80, 443 }));
				int iSelf = rules.FindIndex(x => x.TryGetProperty("process_name", out var pn) && pn.ToString().Contains("VPN-Engine-v8.exe"));
				int iSplit = rules.FindIndex(x => x.TryGetProperty("domain_suffix", out var ds) && ds.ToString().Contains("aparat.com"));
				int iIr = rules.FindIndex(x => x.TryGetProperty("domain_suffix", out var ds) && ds.ToString().Contains("\"ir\""));
				Ok("cf rule after app/split/Iran rules", iSelf >= 0 && iSplit >= 0 && iIr >= 0 && iCf > iSelf && iCf > iSplit && iCf > iIr, $"self {iSelf} split {iSplit} ir {iIr} cf {iCf}");
			}
			// 0.12.0-cf-leak: IP checks / sanctioned services → the method (proxy), BEFORE the cf rule; the same list as the engine's front
			int iKeep = rules.FindIndex(x => x.TryGetProperty("domain_suffix", out var ds) && ds.ToString().Contains("\"chatgpt.com\""));
			Ok("cf leak: tunnel-only rule present", iKeep >= 0);
			if (iKeep >= 0)
			{
				var k = rules[iKeep];
				Ok("cf leak: tunnel-only rule → the method", k.TryGetProperty("outbound", out var ko) && ko.GetString() == "proxy");
				Ok("cf leak: tunnel-only rule = CfPlan.TunnelOnly", k.GetProperty("domain_suffix").EnumerateArray().Select(x => x.GetString()).SequenceEqual(CfPlan.TunnelOnly));
				Ok("cf leak: tunnel-only rule before the cf rule", iCf >= 0 && iKeep < iCf, $"keep {iKeep} cf {iCf}");
			}
			foreach (var h in new[] { "cloudflare.com", "icanhazip.com", "whatismyipaddress.com", "chatgpt.com", "openai.com", "claude.ai", "anthropic.com" })
				Ok($"cf leak: {h} kept on the method", CfPlan.TunnelOnly.Contains(h));
			{
				string goSrc = File.ReadAllText(Path.Combine(root, "src", "outline", "cloudflare.go")).Replace("\r", "");
				int a = goSrc.IndexOf("var cfTunnelOnlySuffixes = []string{"), b = a < 0 ? -1 : goSrc.IndexOf("\n}\n", a);
				var goList = a < 0 || b < 0 ? new List<string>() : Regex.Matches(goSrc.Substring(a, b - a), "\"([^\"]+)\"").Select(m => m.Groups[1].Value).ToList();
				Ok("cf leak: same list as the engine front (cloudflare.go)", goList.Count > 0 && goList.SequenceEqual(CfPlan.TunnelOnly), $"go {goList.Count} app {CfPlan.TunnelOnly.Length}");
			}
			Ok("no front → no tunnel-only rule", !SingBoxConfig.Build(10813, true, "VPN-Engine-v8.exe", cfPort: 0).Contains("chatgpt.com"));
			Ok("final = the method", cfg.GetProperty("route").GetProperty("final").GetString() == "proxy");
			string none = SingBoxConfig.Build(10813, true, "VPN-Engine-v8.exe", cfPort: 0);
			Ok("no front → no cf outbound / rule", !none.Contains("\"cf\""));
			string only = SingBoxConfig.Build(10813, true, "VPN-Engine-v8.exe", new[] { "chrome.exe" }, null, true, cfPort: CfPlan.FrontPort);
			Ok("only-mode → no cf rule (other apps stay direct)", !only.Contains("\"cf\""));

			// ── 0.12.0-cf-leak: the moment Cloudflare-hosted sites switch to the user's own address is logged ──
			const string stats = "ready=1 mode=cf selected=cf=1 conns=9 direct=0 warp=0 google=0 cf=3 mem=0 races=0 cfc=4 cfwarp=0 cfdirect=0 cfkeep=2 wins=direct:0,warp:0,google:0,cloudflare:4,tunnel:5";
			Ok("cf leak: stats cf= read", CfPlan.EdgeIps(stats) == 3 && CfPlan.EdgeIps("ready=1 mode=cf cf=0") == 0, CfPlan.EdgeIps(stats).ToString());
			Ok("cf leak: stats cfkeep= read", CfPlan.Field(stats, "cfkeep") == 2 && CfPlan.Field(stats, "cfc") == 4);
			Ok("cf leak: unknown stats → -1", CfPlan.EdgeIps(null) == -1 && CfPlan.EdgeIps("ready=1 mode=cf") == -1 && CfPlan.Field("cfkeep=x", "cfkeep") == -1);
			Ok("cf leak: «mode=cf» is not the cf= field", CfPlan.EdgeIps("ready=1 mode=cf") == -1);
			string on = CfPlan.EdgeNote(-1, 3, 2);
			Ok("cf leak: logged when the edge turns on", on != null && on.Contains("IP ایرانی خود شما") && on.Contains("3 IP"), on ?? "null");
			Ok("cf leak: logged when it turns on later", CfPlan.EdgeNote(0, 1, 0) != null);
			Ok("cf leak: not repeated while on", CfPlan.EdgeNote(3, 5, 9) == null);
			Ok("cf leak: nothing while still off / unread", CfPlan.EdgeNote(-1, 0, 0) == null && CfPlan.EdgeNote(0, 0, 0) == null && CfPlan.EdgeNote(3, -1, 0) == null);
			string off = CfPlan.EdgeNote(3, 0, 0);
			Ok("cf leak: logged when the edge is gone", off != null && off.Contains("تونل روش"), off ?? "null");
			Ok("cf leak: never says «مستقیم» for the method", !on.Contains("مستقیم") && !(off ?? "").Contains("مستقیم"));

			// ── app wiring (Engines.cs / MainForm.cs, read as text) ──
			Ok("wiring: connection mode kept", eng.Contains("connIrDirect = irDirect; connMode = mode;"));
			Ok("wiring: front decided per method", eng.Contains("bool cfWant = CfPlan.Runs(connMode, Methods.Route(CfPlan.Key(connMode)), c.Hybrid, c.Direct && c.Pure, onlySplit);"));
			Ok("wiring: only-mode passed", eng.Contains("bool onlySplit = Split.OnlyMode && Split.Active;"));
			Ok("wiring: front started before sing-box", eng.Contains("await EnsureFrontAsync(cfWant, c, CfPlan.FrontWaitMs(cfWant, recovery), log, ct, recovery);") && eng.IndexOf("EnsureFrontAsync(cfWant") < eng.IndexOf("File.WriteAllText(cfg, SingBoxConfig.Build("));
			Ok("wiring: option off → front not touched / waited for", eng.Contains("bool cfUp = CfPlan.Touches(cfWant, cfFront != null) && await EnsureFrontAsync("));
			Ok("wiring: recovery StartTun flagged", eng.Contains("return StartTunAsync(a, connIrDirect, log, ct, recovery: true);")
				&& eng.Contains("async Task StartTunAsync(Candidate c, bool irDirect, IProgress<string> log, CancellationToken ct, bool recovery = false)"));
			Ok("wiring: port-free wait bounded", eng.Contains("WaitPortFree(CfPlan.FrontPort, waitMs);"));
			Ok("wiring: ready wait bounded", eng.Contains("CfPlan.KeepWaiting(sw.ElapsedMilliseconds, spawned.ElapsedMilliseconds, waitMs, recovery, fr.Spoke)") && !eng.Contains("< CfPlan.ReadyWaitMs"));
			Ok("wiring: sing-box gets the front port", eng.Contains("cfPort: CfPlan.ConfigPort(cfUp))"));
			Ok("wiring: method marked combined", eng.Contains("c.CfFront = cfUp;"));
			Ok("wiring: front step", eng.Contains("switch (CfPlan.FrontStep(want, f != null, f != null && !f.Exited, cfFrontFor, c.Port))"));
			Ok("wiring: front args = method port", eng.Contains("cfFront = new Proc(exe, CfPlan.FrontArgs(c.Port, dpi, dir, BpbWarpScan.NetKey(NetWatch.UplinkId)), CfPlan.LogName);") && eng.Contains("cfFrontFor = c.Port;"));
			Ok("wiring: dead front = engine death", eng.Contains("if (CfPlan.FrontDead(fr != null, fr != null && fr.Exited)) return Err.EngineDied;"));
			Ok("wiring: front closed on disconnect", eng.Contains("if (fr != null) jobs.Add(Task.Run(() => fr.StopGracefully(TunTeardown.StopWaitMs)));") && eng.Contains("var fr = cfFront; cfFront = null; cfFrontFor = 0;"));
			Ok("wiring: title", eng.Contains("internal string Title => CfPlan.Title(BaseTitle, CfFront);"));
			Ok("wiring: front never blocks (not up → method alone)", eng.Contains("StopFront();\n\t\treturn false;\n\t}"));
			string mf = Src(root, "src/app/Rah/MainForm.cs");
			Ok("ui: row for manual modes", mf.Contains("cfShown = cfCombo != null && CfPlan.Offered(m);") && mf.Contains("if (cfCombo != null && cfShown) Row(cfLbl, cfCombo, cfDesc);"));
			Ok("ui: row label", mf.Contains("cfLbl = OL(\"مسیر کلادفلر\"); cfCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), Methods.CfRoutes);"));
			Ok("ui: choice saved per mode", mf.Contains("var key = CfPlan.Key((Mode)Math.Max(0, mode.SelectedIndex));") && mf.Contains("Methods.SetRoute(key, (cfCombo.SelectedItem as Opt)?.Id ?? CfPlan.Off);"));
			Ok("ui: shown choice = saved choice", mf.Contains("var cs = Methods.Find(Methods.CfRoutes, Methods.Route(CfPlan.Key(m)));"));
			Ok("ui: locked while connecting", mf.Contains("new Control[] { optBranch, optStrat, optDns, cfCombo }"));
			Ok("ui: log line at connect", mf.Contains("if (CfPlan.Offered((Mode)mi)) Log(\"مسیر کلادفلر: \""));

			Ok("ui: cf edge watched on healthy ticks", mf.Contains("_ = MeasurePing();\n\t\t\t\t_ = CfEdgeWatch(gen);"));
			Ok("ui: cf edge change logged", mf.Contains("if (CfPlan.EdgeNote(cfEdgeIps, now, CfPlan.Field(st?.Raw, \"cfkeep\")) is string line) Log(line);")
				&& mf.Contains("if (now >= 0) cfEdgeIps = now;") && mf.Contains("if (cfEdgeGen != gen) { cfEdgeGen = gen; cfEdgeIps = -1; }"));
			Ok("ui: front stats read on the front port", mf.Contains("OutlineStats.GetAsync(CfPlan.FrontPort, 1500, CancellationToken.None)") && eng.Contains("new OutlineStats { Raw = line.Trim() }"));
			Ok("ui: only for a combined method", mf.Contains("if (cfEdgeBusy || tunnel?.Active is not { CfFront: true }) return;"));

			// ── 0.12.0-cf-leak: front readiness from the spawn; a silent cold start gets longer; recovery stays bounded ──
			Ok("cold start: connect wait counts from the spawn", CfPlan.KeepWaiting(7000, 3000, CfPlan.ReadyWaitMs, false, true) && !CfPlan.KeepWaiting(7000, 4000, CfPlan.ReadyWaitMs, false, true));
			Ok("cold start: silent front gets ColdStartMs", CfPlan.KeepWaiting(9000, 6000, CfPlan.ReadyWaitMs, false, false) && !CfPlan.KeepWaiting(14000, CfPlan.ColdStartMs, CfPlan.ReadyWaitMs, false, false)
				&& CfPlan.ColdStartMs > CfPlan.ReadyWaitMs && CfPlan.ColdStartMs <= 12000);
			Ok("cold start: recovery stays bounded (total, never extended)", CfPlan.KeepWaiting(900, 100, CfPlan.RecoveryReadyWaitMs, true, false) && !CfPlan.KeepWaiting(1000, 200, CfPlan.RecoveryReadyWaitMs, true, false));
			Ok("wiring: front wait from the spawn with its output", eng.Contains("var spawned = Stopwatch.StartNew();") && eng.Contains("if (!CfPlan.KeepWaiting(sw.ElapsedMilliseconds, spawned.ElapsedMilliseconds, waitMs, recovery, fr.Spoke)) break;")
				&& eng.IndexOf("var spawned = Stopwatch.StartNew();") > eng.IndexOf("cfFront = new Proc(exe, CfPlan.FrontArgs("));
			Ok("wiring: Proc notes its first line", eng.Contains("void Write(string l) { if (l != null) { Spoke = true;"));

			Console.WriteLine(fail == 0 ? "ALL CF CHECKS OK" : $"{fail} FAILED");
			return fail == 0 ? 0 : 1;
		}
	}
}
