// 0.12.1-opera (owner's request 2026-12-22): «Opera» as a MANUAL non-Iranian exit (never in «خودکار»), exactly where «کانفیگ رایگان» is
// an exit: Outline / Direct «راه خروج», WireGuard / MASQUE «اتصال WARP», hybrid WARP part and hybrid «بخش اتصال مستقیم». Opera always
// connects INSIDE the chosen method (opera-proxy -proxy socks5://127.0.0.1:<method SOCKS>, -bootstrap-dns= off).
// Each check fails without the part it covers: tools/operamutants.ps1 mutates OperaProxy.cs / Methods.cs / RoutePlan.cs (compiled in) and
// Engines.cs / MainForm.cs / Errors.cs / the workflow (read as text; RAH_OPERA_SRC=«relative path=mutated copy»). No network, no engines.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Rah
{
	/// <summary>Methods.cs needs only Paths.Root (methods.txt); the test never saves.</summary>
	internal static class Paths { internal static readonly string Root = Path.Combine(Path.GetTempPath(), "rahvpn-operatest"); }

	static class P
	{
		static int fail;
		static void Ok(string name, bool cond, string detail = "")
		{
			Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
			if (!cond) fail++;
			if (!cond && Environment.GetEnvironmentVariable("RAH_OPERA_STOPFIRST") == "1") { Console.WriteLine("STOP at first FAIL"); Environment.Exit(1); }
		}
		static string Root()
		{
			foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
				for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
					if (File.Exists(Path.Combine(d.FullName, "src", "app", "Rah", "OperaProxy.cs"))) return d.FullName;
			throw new Exception("repo root not found");
		}
		static string Src(string root, string rel)
		{
			var o = Environment.GetEnvironmentVariable("RAH_OPERA_SRC");
			if (!string.IsNullOrEmpty(o)) { int i = o.IndexOf('='); if (i > 0 && o.Substring(0, i) == rel) return File.ReadAllText(o.Substring(i + 1)).Replace("\r", ""); }
			return File.ReadAllText(Path.Combine(root, rel)).Replace("\r", "");
		}
		/// <summary>Body of a method in a source text (from its signature to the next blank-line-free «\n\t}\n»).</summary>
		static string Body(string src, string sig)
		{
			int i = src.IndexOf(sig, StringComparison.Ordinal); if (i < 0) return "";
			int e = src.IndexOf("\n\t}\n", i, StringComparison.Ordinal); return e < 0 ? src.Substring(i) : src.Substring(i, e - i);
		}

		static int Main()
		{
			string root = Root();
			void Run(string n, Action a) { try { a(); } catch (Exception ex) { Ok($"{n}: no exception", false, ex.GetType().Name + ": " + ex.Message); } }
			Run("plan", Plan);
			Run("routes", Routes);
			Run("settings", Settings);
			Run("engine wiring", () => EngineWiring(root));
			Run("ui wiring", () => UiWiring(root));
			Run("ci", () => Ci(root));
			Console.WriteLine(fail == 0 ? "ALL OPERA CHECKS OK" : $"{fail} FAILED");
			return fail == 0 ? 0 : 1;
		}

		static string Route(Dictionary<string, string> d, string k) => d.TryGetValue(k, out var v) ? v : "auto";

		static void Plan()
		{
			Console.WriteLine("── OperaPlan ──");
			Ok("one id everywhere (OperaPlan / Methods / RoutePlan)", OperaPlan.Id == "opera" && Methods.OperaRoute == OperaPlan.Id && RoutePlan.OperaId == OperaPlan.Id);
			Ok("engine file + pinned upstream", OperaPlan.Exe == "opera-proxy.exe" && OperaPlan.Repo == "Alexey71/opera-proxy" && OperaPlan.Version == "1.33.0");
			Ok("regions EU (default, first), AS, AM", OperaPlan.Regions.Select(r => r.Code).SequenceEqual(new[] { "EU", "AS", "AM" }) && OperaPlan.DefaultRegion == "EU"
				&& OperaPlan.Regions[0].Title.Contains("پیش‌فرض") && OperaPlan.RegionKey == "opera.region");
			Ok("region: saved value read case-insensitively", OperaPlan.Region("as") == "AS" && OperaPlan.Region(" am ") == "AM" && OperaPlan.Region("EU") == "EU");
			Ok("region: anything else = EU", OperaPlan.Region(null) == "EU" && OperaPlan.Region("") == "EU" && OperaPlan.Region("IR") == "EU" && OperaPlan.Region("US") == "EU");
			Ok("region titles", OperaPlan.Title("AS") == "آسیا" && OperaPlan.Title("am") == "آمریکا" && OperaPlan.Title("zz") == OperaPlan.Regions[0].Title);

			string a = OperaPlan.Args(OperaPlan.WarpPort, 10813, "as");
			var tok = a.Split(' ');
			int Ix(string k) => Array.IndexOf(tok, k);
			Ok("args: region", Ix("-country") >= 0 && tok[Ix("-country") + 1] == "AS", a);
			Ok("args: SOCKS5 mode on the exit port (localhost only)", Ix("-socks-mode") >= 0 && Ix("-bind-address") >= 0 && tok[Ix("-bind-address") + 1] == "127.0.0.1:10936", a);
			Ok("args: every dial-out through the method's SOCKS", Ix("-proxy") >= 0 && tok[Ix("-proxy") + 1] == "socks5://127.0.0.1:10813" && OperaPlan.ViaOf(a) == 10813, a);
			Ok("args: own DoH bootstrap off (-bootstrap-dns= empty, never a direct resolver)", tok.Contains("-bootstrap-dns=") && !a.Contains("-bootstrap-dns=h") && !a.Contains("1.1.1") && !a.Contains("8.8.8"), a);
			Ok("args: fast init retry", Ix("-init-retry-interval") >= 0 && tok[Ix("-init-retry-interval") + 1] == OperaPlan.InitRetrySec + "s" && OperaPlan.InitRetrySec <= 5, a);
			Ok("args: invalid region → EU", OperaPlan.Args(1, 2, "xx").Contains("-country EU "));
			Ok("ViaOf: no -proxy = 0 (never built)", OperaPlan.ViaOf("-country EU -socks-mode") == 0 && OperaPlan.ViaOf(null) == 0 && OperaPlan.ViaOf(OperaPlan.Args(10932, 10942, "EU")) == 10942);

			int[] mine = { OperaPlan.OutlinePort, OperaPlan.DirectPort, OperaPlan.WarpPort, OperaPlan.HybridWarpPort, OperaPlan.HybridUpPort, OperaPlan.OutlineVia, OperaPlan.DirectVia, OperaPlan.HybridUpVia };
			Ok("ports: fixed values", OperaPlan.OutlinePort == 10932 && OperaPlan.DirectPort == 10934 && OperaPlan.WarpPort == 10936 && OperaPlan.HybridWarpPort == 10938
				&& OperaPlan.HybridUpPort == 10940 && OperaPlan.OutlineVia == 10942 && OperaPlan.DirectVia == 10944 && OperaPlan.HybridUpVia == 10948);
			Ok("ports: all distinct (+1 = ciadpi of a bypass)", mine.Concat(new[] { OperaPlan.DirectVia + 1, OperaPlan.HybridUpVia + 1, OperaPlan.OutlineVia + 1 }).Distinct().Count() == mine.Length + 3);
			Ok("ports: = RoutePlan's", RoutePlan.OperaWarpPort == OperaPlan.WarpPort && RoutePlan.OperaHybridWarpPort == OperaPlan.HybridWarpPort && RoutePlan.OperaHybridUpPort == OperaPlan.HybridUpPort);
			int[] others = { 10811, 10812, 10813, 10814, 10815, 10816, 10817, 10818, 10819, 10820, 10821, 10824, 10830, 10831, 10832, 10833, 10834, 10835, 10840, 10842, 10843, 10844, 10846, 10847,
				10848, 10850, 10852, 10853, 10854, 10856, 10857, 10858, 10864, 10866, 10868, 10870, 10871, 10872, 10874, 10876, 10877, 10878, 10879, 10890, 10892, 10894, 10950 };
			Ok("ports: no clash with any other engine port", !mine.Concat(new[] { OperaPlan.DirectVia + 1, OperaPlan.HybridUpVia + 1 }).Intersect(others).Any());
			Ok("ports: AllPorts frees every Opera port (+ the bypasses' ciadpi)", mine.All(p => OperaPlan.AllPorts.Contains(p)) && OperaPlan.AllPorts.Contains(OperaPlan.DirectVia + 1) && OperaPlan.AllPorts.Contains(OperaPlan.HybridUpVia + 1));

			Ok("timing: Opera gets ≥ 120 s after its method (~60 s start through a SOCKS)", OperaPlan.StartSec >= 120 && OperaPlan.StartSec <= 300);
			Ok("timing: race deadline +≥ 120 s when Opera is chosen", OperaPlan.ExtraSec >= 120 && OperaPlan.ExtraSec <= 300);

			var r = new Dictionary<string, string>();
			Func<string, string> R = k => Route(r, k);
			Ok("chosen: nothing chosen → no", !Enum.GetValues(typeof(Mode)).Cast<Mode>().Any(m => OperaPlan.Chosen(m, "race", "race", R)));
			Ok("chosen: Outline «راه خروج» = Opera", OperaPlan.Chosen(Mode.Outline, "opera", "race", R) && !OperaPlan.Chosen(Mode.Direct, "opera", "race", R));
			Ok("chosen: Direct «راه خروج» = Opera", OperaPlan.Chosen(Mode.Direct, "race", "opera", R) && !OperaPlan.Chosen(Mode.Outline, "race", "opera", R));
			r["wg.route"] = "opera";
			Ok("chosen: WireGuard «اتصال WARP» = Opera", OperaPlan.Chosen(Mode.WireGuard, "race", "race", R) && !OperaPlan.Chosen(Mode.Masque, "race", "race", R));
			r.Clear(); r["masque.route"] = "opera";
			Ok("chosen: MASQUE «اتصال WARP» = Opera", OperaPlan.Chosen(Mode.Masque, "race", "race", R) && !OperaPlan.Chosen(Mode.WireGuard, "race", "race", R));
			r.Clear(); r["hybrid.warp"] = "opera";
			Ok("chosen: hybrid WARP part = Opera", OperaPlan.Chosen(Mode.Hybrid, "race", "race", R));
			r.Clear(); r["hybrid.direct"] = "opera";
			Ok("chosen: hybrid «مستقیم» part = Opera", OperaPlan.Chosen(Mode.Hybrid, "race", "race", R));
			r["wg.route"] = "opera"; r["masque.route"] = "opera"; r["hybrid.warp"] = "opera";
			Ok("chosen: never in «خودکار» / خروجی غیرایرانی / Psiphon / کانفیگ رایگان", new[] { Mode.Auto, Mode.Foreign, Mode.Psiphon, Mode.Free }.All(m => !OperaPlan.Chosen(m, "opera", "opera", R)));
			Ok("extra: ExtraSec only when chosen", OperaPlan.ExtraFor(Mode.WireGuard, "race", "race", R) == OperaPlan.ExtraSec && OperaPlan.ExtraFor(Mode.Auto, "opera", "opera", R) == 0
				&& OperaPlan.ExtraFor(Mode.Outline, "race", "race", k => "auto") == 0);

			Ok("exit: known non-Iranian country", OperaPlan.ExitOk("DE") && OperaPlan.ExitOk("nl") && OperaPlan.ExitOk(" SG ") && OperaPlan.ExitOk("US"));
			Ok("exit: Iran refused (the method leaked)", !OperaPlan.ExitOk("IR") && !OperaPlan.ExitOk("ir"));
			Ok("exit: unknown refused", !OperaPlan.ExitOk(null) && !OperaPlan.ExitOk("") && !OperaPlan.ExitOk("XX") && !OperaPlan.ExitOk("T1") && !OperaPlan.ExitOk("DEU"));
			Ok("title: «<method> + Opera», never «مستقیم»", OperaPlan.TitleOver("WireGuard") == "WireGuard + Opera" && !OperaPlan.TitleOver("Outline").Contains("مستقیم") && OperaPlan.TitleOver(null).EndsWith(" + Opera"));
			Ok("error codes E134 / E135 / E136", OperaPlan.OperaNoStart == "E134" && OperaPlan.OperaWrongExit == "E135" && OperaPlan.OperaExited == "E136");
		}

		static void Routes()
		{
			Console.WriteLine("── RoutePlan ──");
			var wg = RoutePlan.Warp(true, "opera", null, false, true);
			Ok("WireGuard + Opera: the ordinary wg engine (10813) with Opera on 10936", wg.Count == 1 && wg[0].Name == "wg" && wg[0].Args == "--wg" && wg[0].Port == 10813 && wg[0].OperaPort == OperaPlan.WarpPort && wg[0].FreePort == 0,
				string.Join(",", wg.Select(x => $"{x.Name}:{x.Args}:{x.Port}:{x.OperaPort}")));
			var mq = RoutePlan.Warp(false, "opera", null, true, true);
			Ok("MASQUE + Opera: masque over HTTP/2 (10812) with Opera on 10936", mq.Count == 1 && mq[0].Name == "masque" && mq[0].Args == "--masque --h2" && mq[0].Port == 10812 && mq[0].OperaPort == OperaPlan.WarpPort,
				string.Join(",", mq.Select(x => $"{x.Name}:{x.Args}:{x.Port}:{x.OperaPort}")));
			var noOp = RoutePlan.Warp(true, "opera", null, false, true, true, false);
			Ok("no opera-proxy.exe → «خودکار»", noOp.Count > 1 && noOp.All(x => x.OperaPort == 0) && noOp.Select(x => x.Name).SequenceEqual(RoutePlan.Warp(true, "auto", null, false, true).Select(x => x.Name)));
			Ok("Opera never in any other WARP choice", new[] { "auto", "direct", "nat64", "psiphon", "free" }.All(s => RoutePlan.Warp(true, s, null, true, true).Concat(RoutePlan.Warp(false, s, null, true, true)).All(x => x.OperaPort == 0)));

			var hw = RoutePlan.HybridWarps("opera", null, true, true);
			Ok("hybrid WARP part = Opera: one hybrid-wg (10864) with Opera on 10938", hw.Count == 1 && hw[0].Name == "hybrid-wg" && hw[0].Args == "--wg" && hw[0].Port == 10864 && hw[0].OperaPort == OperaPlan.HybridWarpPort,
				string.Join(",", hw.Select(x => $"{x.Name}:{x.Port}:{x.OperaPort}")));
			var hwNo = RoutePlan.HybridWarps("opera", null, false, true, true, false);
			Ok("hybrid WARP: no opera-proxy.exe → «خودکار»", hwNo.Count == 2 && hwNo.All(x => x.OperaPort == 0));
			Ok("hybrid WARP: Opera never in other choices", new[] { "auto", "direct", "nat64", "psiphon", "free" }.All(s => RoutePlan.HybridWarps(s, null, true, true).All(x => x.OperaPort == 0)));

			var up = RoutePlan.HybridUpstream("opera", null, true);
			Ok("hybrid «مستقیم» part = Opera on 10940", up != null && up.Name == "hybrid-up-opera" && up.Port == OperaPlan.HybridUpPort && up.OperaPort == OperaPlan.HybridUpPort && up.FreePort == 0);
			Ok("hybrid «مستقیم»: other choices have no Opera", new[] { "auto", "direct", "nat64", "psiphon", "free" }.All(s => RoutePlan.HybridUpstream(s, null, true)?.OperaPort is null or 0));
			Ok("hybrid «مستقیم» label: «Opera (به‌جای مستقیم)»", RoutePlan.HybridDirectLabel("hybrid-up-opera") == "Opera (به‌جای مستقیم)" && RoutePlan.HybridDirectLabel(null) == "مستقیم");

			var ob = RoutePlan.RahBranches("opera", false, true, true);
			Ok("Outline / Direct «راه خروج» Opera = only the Opera branch", ob.SequenceEqual(new[] { "opera" }), string.Join(",", ob));
			Ok("same through ModeBranches (both methods)", RoutePlan.ModeBranches("outline", "opera", false, false, true).SequenceEqual(new[] { "opera" }) && RoutePlan.ModeBranches("direct", "opera", false, true, false).SequenceEqual(new[] { "opera" }));
			Ok("«خودکار» never races Opera", !RoutePlan.RahBranches("opera", true, true, true).Contains("opera") && !RoutePlan.RahBranches("race", false, true, true).Contains("opera")
				&& !RoutePlan.RahBranches("race", true, true, true).Contains("opera"));
		}

		static void Settings()
		{
			Console.WriteLine("── options + settings ──");
			foreach (var (n, l) in new[] { ("Branches", Methods.Branches), ("DirectModeBranches", Methods.DirectModeBranches), ("WarpRoutes", Methods.WarpRoutes), ("HybridDirectRoutes", Methods.HybridDirectRoutes) })
			{
				var o = l.FirstOrDefault(x => x.Id == "opera");
				Ok($"option «Opera» in {n} (not the default)", o != null && l[0].Id != "opera" && o.Title.Contains("Opera"));
				Ok($"{n}: Opera title never «مستقیم», says it is not direct", o != null && !o.Title.Contains("مستقیم") && o.Desc.Contains("مستقیم نیست") && o.Hint.Contains("Opera"));
			}
			Ok("WARP routes: Opera inside WARP (WARP first)", Methods.WarpRoutes.First(x => x.Id == "opera").Desc.Contains("اول WARP"));
			Ok("Outline/Direct: the old ids stay first (saved settings)", Methods.Branches.Take(5).Select(x => x.Id).SequenceEqual(new[] { "race", "direct", "psiphon", "nat64", "free" }));

			Ok("default region EU, written to methods.txt", Methods.OperaRegion == "EU" && Methods.OperaRegionKey == OperaPlan.RegionKey && Methods.Lines().Contains("opera.region=EU"));
			Methods.Apply(new[] { "opera.region=as" });
			Ok("saved region read back + written", Methods.OperaRegion == "AS" && Methods.Lines().Contains("opera.region=AS"));
			Methods.Apply(new[] { "opera.region=AM" }); bool am = Methods.OperaRegion == "AM";
			Methods.Apply(new[] { "opera.region=ir" });
			Ok("unknown saved region → EU", am && Methods.OperaRegion == "EU");
			Methods.Apply(new[] { "wg.route=opera", "masque.route=opera", "hybrid.warp=opera", "hybrid.direct=opera", "outline.branch=opera", "direct.branch=opera" });
			Ok("Opera choice saved per section (route keys + branches)", Methods.Route("wg.route") == "opera" && Methods.Route("masque.route") == "opera" && Methods.Route("hybrid.warp") == "opera"
				&& Methods.Route("hybrid.direct") == "opera" && Methods.OutlineBranch == "opera" && Methods.DirectBranch == "opera");
			Ok("chosen from the real settings", OperaPlan.Chosen(Mode.WireGuard, Methods.OutlineBranch, Methods.DirectBranch, Methods.Route) && !OperaPlan.Chosen(Mode.Auto, Methods.OutlineBranch, Methods.DirectBranch, Methods.Route));
			Methods.Apply(new[] { "wg.route=", "masque.route=", "hybrid.warp=", "hybrid.direct=", "outline.branch=race", "direct.branch=race", "opera.region=EU" });
		}

		static void EngineWiring(string root)
		{
			Console.WriteLine("── engine wiring (Engines.cs) ──");
			string eng = Src(root, "src/app/Rah/Engines.cs");
			Ok("engine name for cleanup", Regex.IsMatch(eng, "EngineNames = \\{[^}]*\"opera-proxy\""));
			Ok("Opera candidate: opera-proxy with the method's SOCKS + region setting", eng.Contains("Name = name; Port = port; Under = under; Opera = true; exe = OperaPlan.Exe;")
				&& eng.Contains("args = OperaPlan.Args(port, under.Port, Methods.OperaRegion);"));
			Ok("Opera candidate: only a non-Iranian exit counts (Foreign)", Body(eng, "Candidate(string name, int port, Candidate under)").Contains("Foreign = true;"));
			Ok("WARP plan items: Opera on top of the engine", eng.Contains("static Candidate OperaOver(PlanItem it, Candidate c) => it.OperaPort > 0 ? new Candidate(it.Name + \"-opera\", it.OperaPort, c) : c;")
				&& eng.Contains("return OperaOver(it, c);"));
			Ok("WARP modes: opera-proxy.exe presence passed to the plan", eng.Contains("File.Exists(Paths.Engine(\"xray.exe\")), File.Exists(Paths.Engine(OperaPlan.Exe))))"));
			Ok("hybrid: WARP part through the plan (hasOpera)", eng.Contains("hasOpera = File.Exists(Paths.Engine(OperaPlan.Exe));") && eng.Contains("RoutePlan.HybridWarps(Methods.Route(\"hybrid.warp\"), Methods.Region(\"hybrid.warpRegion\"), v6, hasPs, hasFree, hasOpera)"));
			Ok("hybrid «مستقیم»: Opera through its own serverless ByeDPI bypass (no NAT64, no Psiphon)", eng.Contains("upstream = hasOpera ? new Candidate(up.Name, up.OperaPort, new Candidate(\"direct-hybrid-opera-via\", OperaPlan.HybridUpVia, OperaPlan.HybridUpVia, false, \"-direct-strategy auto\", \"\")) : null;"));
			Ok("Outline / Direct: Opera through the method's bypass (no Psiphon args)", eng.Contains("l.Add(new Candidate($\"{method}-{branch}\", op.Port, new Candidate($\"{method}-opera-via\", op.Helper, op.Helper, v6, ea, \"\")));")
				&& eng.Contains("[\"outline-opera\"] = (OperaPlan.OutlinePort, OperaPlan.OutlineVia), [\"direct-opera\"] = (OperaPlan.DirectPort, OperaPlan.DirectVia)"));
			Ok("Outline / Direct: skipped without opera-proxy.exe", eng.Contains("if (!File.Exists(Paths.Engine(OperaPlan.Exe))) continue;"));
			Ok("bypass under Opera: no NAT64", eng.Contains("OperaBranch = name.EndsWith(\"-opera-via\"); if (OperaBranch) Nat64 = false;") && eng.Contains("!FreeBranch && !OperaBranch ? $\" -nat64"));
			Ok("bypass under Opera: ready = done (Opera checks the exit)", eng.Contains("if (OperaBranch) { Stage = \"راه عبور آماده؛ Opera از داخل آن\"; Took = sw.Elapsed; return true; }"));
			Ok("RunAsync → RunOperaAsync", eng.Contains("if (Opera) return await RunOperaAsync(ct);"));
			string run = Body(eng, "async Task<bool> RunOperaAsync(CancellationToken ct)");
			int iu = run.IndexOf("if (!await Under.RunAsync(ct))", StringComparison.Ordinal), isp = run.IndexOf("if (!Spawn(ct)) return false;", StringComparison.Ordinal);
			Ok("RunOperaAsync: the method connects first, then opera-proxy", iu > 0 && isp > iu);
			Ok("RunOperaAsync: StartSec window", run.Contains("while (ow.Elapsed.TotalSeconds < OperaPlan.StartSec)"));
			Ok("RunOperaAsync: trace through Opera's SOCKS", run.Contains("var t = await ProbeTraceAsync(Port, 7000, ct);"));
			Ok("RunOperaAsync: exit must be known non-Iranian, 3 strikes = E135", run.Contains("if (!OperaPlan.ExitOk(t.Loc))") && run.Contains("if (++bad >= 3) { Why = Err.Note(Err.OperaWrongExit,"));
			Ok("RunOperaAsync: opera-proxy exit = E136, method death = failure", run.Contains("if (proc.Exited) { Why = Err.Note(Err.OperaExited,") && run.Contains("if (!Under.EngineAlive)"));
			Ok("RunOperaAsync: timeout = E134", run.Contains("Why = Err.Note(Err.OperaNoStart, $\"Opera از داخل {Under.Name} در {OperaPlan.StartSec}"));
			Ok("engine alive only with the method under it", eng.Contains("&& (Under == null || Under.EngineAlive);"));
			Ok("restart / dispose / graceful stop include the method under Opera", eng.Contains("Under?.Restart(attempt);") && eng.Contains("Under?.Dispose();") && eng.Contains("Under?.StopGracefully();"));
			Ok("TCP only (opera-proxy SOCKS5 has no UDP)", Regex.IsMatch(eng, "internal bool UdpOk => [^;]*&& !Opera;"));
			Ok("TUN check: Psiphon rule (any non-IR exit, 60 s)", eng.Contains("TunCheck.PathFor(c.Hybrid, engineDirect, c.Psiphon, c.Reverse, c.Free || c.FreeBranch || c.Opera)")
				&& TunCheck.PathFor(false, false, false, false, true) == TunPath.Psiphon);
			Ok("race deadline + ExtraSec when Opera is chosen", eng.Contains("int operaExtra = OperaPlan.ExtraFor(mode, Methods.OutlineBranch, Methods.DirectBranch, Methods.Route);")
				&& eng.Contains("if (operaExtra > 0) { deadline += TimeSpan.FromSeconds(operaExtra);"));
			Ok("ports freed before start", eng.Contains("foreach (var c in all.Where(c => c.Hybrid || c.Opera)) ports.UnionWith(OperaPlan.AllPorts);")
				&& eng.Contains("foreach (var u in all.Where(c => c.Under != null).Select(c => c.Under))"));
			Ok("TUN IPv6 bypass: endpoints of the engine under Opera stay outside the TUN", eng.Contains(".SelectMany(c => c.Under != null ? new[] { c, c.Under } : new[] { c })) // 0.12.1-opera"));
			Ok("scans belong to the method under Opera", eng.Contains("if (Under != null) { await Under.PrepareWarpscoutAsync(ct); return; }") && eng.Contains("if (Under != null) { await Under.PrepareBpbAsync(ct); return; }"));
			Ok("hybrid: WARP engine under Opera spawned too", eng.Contains("w.Under?.Spawn(ct); w.Spawn(ct);") && eng.Contains("if (Opera) { Under.StartBackground(ct); Spawn(ct); return; }"));
			Ok("Outline / Direct with Opera need opera-proxy.exe (E-engine-missing)", eng.Contains("Methods.DirectBranch == OperaPlan.Id) && !File.Exists(Paths.Engine(OperaPlan.Exe)))") && eng.Contains("throw new RahException(Err.EngineMissing, OperaPlan.Exe);"));
			var title = Regex.Match(eng, "internal string BaseTitle => Free \\? \"[^\"]+\" : Opera \\? OperaPlan\\.TitleOver\\(");
			Ok("title «<method> + Opera»", title.Success);
			string err = Src(root, "src/app/Rah/Errors.cs");
			Ok("errors E134–E136 registered with Persian text", err.Contains("OperaNoStart      = OperaPlan.OperaNoStart") && err.Contains("[OperaNoStart] = \"Opera") && err.Contains("[OperaWrongExit] = \"") && err.Contains("[OperaExited] = \""));
		}

		static void UiWiring(string root)
		{
			Console.WriteLine("── ui wiring (MainForm.cs) ──");
			string mf = Src(root, "src/app/Rah/MainForm.cs");
			Ok("ui: «منطقهٔ Opera» row from OperaPlan.Regions", mf.Contains("operaLbl = OL(\"منطقهٔ Opera\"); operaCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), OperaRegions);")
				&& mf.Contains("OperaRegions = OperaPlan.Regions.Select(r => new Opt(r.Code, r.Title,"));
			Ok("ui: row only when a manual exit of the mode is Opera", mf.Contains("operaShown = operaCombo != null && OperaPlan.Chosen(m, Methods.OutlineBranch, Methods.DirectBranch, Methods.Route);")
				&& mf.Contains("if (operaCombo != null && operaShown) Row(operaLbl, operaCombo, operaDesc);"));
			Ok("ui: shown region = saved", mf.Contains("var os = Methods.Find(OperaRegions, OperaPlan.Region(Methods.OperaRegion));") && mf.Contains("operaCombo.SelectedItem = os;"));
			string ch = Body(mf, "void OperaChanged()");
			Ok("ui: region saved (methods.txt)", ch.Contains("Methods.OperaRegion = OperaPlan.Region((operaCombo.SelectedItem as Opt)?.Id);") && ch.Contains("Methods.Save();"));
			Ok("ui: region change hooked", mf.Contains("operaCombo.SelectedIndexChanged += (s, e) => OperaChanged();"));
			Ok("ui: locked while connecting", mf.Contains("if (operaCombo != null) operaCombo.Enabled = on;"));
			Ok("ui: attempt cap grows with ExtraSec", mf.Contains("int ox = OperaPlan.ExtraFor(om, Methods.OutlineBranch, Methods.DirectBranch, Methods.Route);")
				&& mf.Contains("if (ox > 0) cap.CancelAfter(RaceBudget.Of(Methods.ScanSeconds, Methods.ConnectSeconds).AttemptCap(om) + TimeSpan.FromSeconds(ox));"));
			Ok("ui: region named in the log", mf.Contains("o.Id == Methods.OperaRoute ? \" • منطقهٔ Opera: \" + OperaPlan.Title(Methods.OperaRegion)"));
			Ok("ui: never a «خودکار» chip for Opera (no Mode.Opera)", !Enum.GetNames(typeof(Mode)).Any(n => n.Contains("Opera")) && !mf.Contains("(\"Opera\", "));
		}

		static void Ci(string root)
		{
			Console.WriteLine("── workflow + licence ──");
			string yml = Src(root, ".github/workflows/rahvpn.yml");
			Ok("CI: x64 opera-proxy pinned", yml.Contains("opera-proxy/releases/download/v1.33.0/opera-proxy.windows-amd64.exe -OutFile engines/opera-proxy.exe")
				&& yml.Contains("Pin engines/opera-proxy.exe 7ac851f4836b5c94e73543e48cf0032987b86ac5c63f98952a81c5a05ddcaf4e"));
			Ok("CI: arm64 opera-proxy pinned", yml.Contains("opera-proxy.windows-arm64.exe -OutFile op.exe") && yml.Contains("Pin op.exe 418784e5e70b67ae5af4dba08233ecd54bb515ae4c7287f808b7b0179466053b"));
			Ok("CI: licence + NOTICE shipped and checked in the package", yml.Contains("Copy-Item licenses/opera-proxy-LICENSE.txt engines/opera-proxy.LICENSE-MIT.txt -Force")
				&& yml.Contains("'opera-proxy.exe','opera-proxy.LICENSE-MIT.txt','opera-proxy.NOTICE.md'"));
			Ok("CI: engine accepts the app's exact flags", yml.Contains("foreach ($k in '-socks-mode','-bind-address','-proxy','-bootstrap-dns','-init-retry-interval','-country')"));
			Ok("CI: operatest + mutants job gates the universal zip", yml.Contains("./tools/operamutants.ps1") && yml.Contains("unit-race, unit-opera, unit-stab, unit-cf, unit-free]   # the universal"));
			Ok("licence texts in the repo", File.Exists(Path.Combine(root, "licenses", "opera-proxy-LICENSE.txt")) && File.ReadAllText(Path.Combine(root, "licenses", "opera-proxy-LICENSE.txt")).Contains("MIT")
				&& File.Exists(Path.Combine(root, "licenses", "opera-proxy-NOTICE.md")));
		}
	}
}
