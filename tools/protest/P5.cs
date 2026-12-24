// 0.12.2-ui round (owner requests 2026-12-24 08:09–08:17, Windows): the «کانفیگ BPB» picker on the connect page (like «کشور کانفیگ» of
// «کانفیگ رایگان»), «کانفیگ‌های BPB» as a manual exit in every «راه خروج» list where NAT64 / Psiphon / «کانفیگ رایگان» are (only with «گزینه‌های
// حرفه‌ای», never in «خودکار»), the «✓ … وصل شد» place text without empty fields («CF، ،»), and the manual connect that waits for the internet
// right after a disconnect (Q1). Each check fails without the part it covers: tools/promutants.ps1 mutates BpbPro.cs / Methods.cs / RoutePlan.cs /
// RaceProbe.cs (compiled in) and Engines.cs / MainForm.cs / ProPanels.cs (read as text).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Rah
{
	static partial class P
	{
		static FreeConfig.Link L5(string line) => FreeConfig.Parse(line, true);

		static Task Pro5(string root)
		{
			Console.WriteLine("── UI round 1: «کانفیگ BPB» picker on the connect page ──");
			{
				var a = L5("vless://11111111-1111-4111-8111-111111111111@104.16.1.1:443?security=tls&sni=a.workers.dev&type=ws&host=a.workers.dev&path=%2Fp#One");
				var b = L5("trojan://pw@[2606:4700::1]:8443?security=tls&sni=b.workers.dev&type=ws&host=b.workers.dev#Two");
				var c = L5("vless://11111111-1111-4111-8111-111111111111@104.16.1.3:2053?security=tls&sni=c.workers.dev&type=ws&host=c.workers.dev#");
				Ok("picker: test links parse", a != null && b != null && c != null);
				var none = BpbPro.PickItems(new List<FreeConfig.Link>(), null, TimeSpan.Zero);
				Ok("picker: no saved config → only «خودکار (بهترین)» with the hint where to add them", none.Count == 1 && none[0].Key == "" && none[0].Title == "خودکار (بهترین)"
					&& none[0].Desc == BpbPro.PickNone && BpbPro.PickNone.Contains("«پنل‌ها»") && BpbPro.PickItems(null, null, TimeSpan.Zero).Count == 1);
				var res = new Dictionary<string, BpbPro.Result>
				{
					[BpbPanel.ServerKey(a)] = new BpbPro.Result { Key = BpbPanel.ServerKey(a), Ok = true, Ms = 420, At = 1_800_000_000, Detail = "DE" },
					[BpbPanel.ServerKey(b)] = new BpbPro.Result { Key = BpbPanel.ServerKey(b), Ok = false, At = 1_800_000_000, Detail = "از داخل Xray جواب نداد" },
				};
				var it = BpbPro.PickItems(new[] { a, b, c }, res, TimeSpan.FromHours(3.5));
				Ok("picker: «خودکار» first, then every saved config in list order", it.Count == 4 && it[0].Key == "" && it[1].Key == BpbPanel.ServerKey(a) && it[2].Key == BpbPanel.ServerKey(b) && it[3].Key == BpbPanel.ServerKey(c),
					string.Join(" | ", it.Select(x => x.Key)));
				Ok("picker: «خودکار» says how many are tested", it[0].Desc == "همهٔ 3 کانفیگ آزمون می‌شوند و بهترین وصل می‌شود (+ پشتیبان‌ها)", it[0].Desc);
				Ok("picker: row title = «{n}. {proto} {address}:{port}» left-to-right (U+200E first), IPv6 in [ ]", it[1].Title == "\u200E1. vless 104.16.1.1:443" && it[2].Title == "\u200E2. trojan [2606:4700::1]:8443"
					&& it[3].Title == "\u200E3. vless 104.16.1.3:2053", it[2].Title);
				Ok("picker: second line = last result (ok: exit · ms · time; failed: reason; none: «آزمون نشده»)", it[1].Desc == "✓ DE · 420 ms · " + DateTimeOffset.FromUnixTimeSeconds(1_800_000_000).ToOffset(TimeSpan.FromHours(3.5)).ToString("HH:mm")
					&& it[2].Desc == "✗ از داخل Xray جواب نداد" && it[3].Desc == "آزمون نشده", it[1].Desc + " | " + it[2].Desc);
				Ok("picker: tone 1 ok / −1 failed / 0 not tested (auto 0)", it[0].Tone == 0 && it[1].Tone == 1 && it[2].Tone == -1 && it[3].Tone == 0);
				Ok("picker: tooltip = name + the whole link", it[1].Tip == "One\n" + a.Raw && it[3].Tip.StartsWith("بی‌نام\n"), it[3].Tip);
				Ok("picker: chosen config selected; unknown / empty / no choice → «خودکار»", BpbPro.PickIndex(it, BpbPanel.ServerKey(b)) == 2 && BpbPro.PickIndex(it, " " + BpbPanel.ServerKey(c) + " ") == 3
					&& BpbPro.PickIndex(it, "gone|1.2.3.4:1") == 0 && BpbPro.PickIndex(it, "") == 0 && BpbPro.PickIndex(it, null) == 0 && BpbPro.PickIndex(null, BpbPanel.ServerKey(a)) == 0);
				Ok("picker: change logged «از اتصال بعدی»", BpbPro.PickLog(null) == "کانفیگ‌های BPB: اتصال با خودکار (بهترین) (از اتصال بعدی)"
					&& BpbPro.PickLog(a) == "کانفیگ‌های BPB: اتصال با «One» (vless 104.16.1.1:443) (از اتصال بعدی)" && BpbPro.PickLog(c).Contains("«بی‌نام»"), BpbPro.PickLog(a));
				var fl = BpbPro.ChosenFailLog(a, "از داخل Xray جواب نداد");
				Ok("picker: a chosen config that fails says so and never falls back (like a chosen country)", fl == "✗ کانفیگ‌های BPB: کانفیگ انتخاب‌شده «One» (vless 104.16.1.1:443) جواب نداد (از داخل Xray جواب نداد)؛ به کانفیگ دیگری نمی‌رود (مثل انتخاب کشور). «خودکار (بهترین)» یا کانفیگ دیگری را انتخاب کنید."
					&& BpbPro.ChosenFailLog(c, " ").Contains("(vless 104.16.1.3:2053) جواب نداد؛ به کانفیگ دیگری نمی‌رود") && BpbPro.ChosenFailLog(c, null).Contains("«بی‌نام» (vless 104.16.1.3:2053) جواب نداد؛"), fl);
				Ok("E139 detail points at the connect page's «کانفیگ BPB» row", BpbPanel.ChosenFailed.Contains("«کانفیگ BPB»") && BpbPanel.ChosenFailed.Contains("خودکار (بهترین)"));
				// the same choice as «انتخاب کانفیگ» in «پنل‌ها»: id\bpb\chosen.txt
				var d = Tmp("pick5"); BpbPanel.AddConfigs(d, a.Raw + "\n" + b.Raw);
				BpbPro.SaveChosen(d, BpbPanel.ServerKey(b));
				var items = BpbPro.PickItems(BpbPanel.LoadConfigs(d), BpbPro.LoadResults(d), TimeSpan.Zero);
				Ok("picker: shows the choice saved from «پنل‌ها» (one file for both)", BpbPro.PickIndex(items, BpbPro.LoadChosen(d)) == 2 && BpbPro.Chosen(d, BpbPanel.LoadConfigs(d))?.Host == b.Host);

				string mf = Src(root, "src/app/Rah/MainForm.cs"), pp = Src(root, "src/app/Rah/ProPanels.cs"), eng = Src(root, "src/app/Rah/Engines.cs");
				Ok("ui: «کانفیگ BPB» row built like «کشور کانفیگ» (label, combo, hint)", mf.Contains("bpbLbl = OL(\"کانفیگ BPB\"); bpbCombo = OptCombo(") && mf.Contains("bpbCombo.SelectedIndexChanged += (s, e) => BpbPickChanged();"));
				Ok("ui: shown in «کانفیگ‌های BPB» and with a «کانفیگ‌های BPB» exit, only with «گزینه‌های حرفه‌ای»",
					mf.Contains("bool BpbPickOn(Mode m) => pro && (m == Mode.Bpb || RouteSlots(m).Any(x => Methods.Route(x.Route) == Methods.BpbRoute)\n\t\t|| (m == Mode.Outline && Methods.Branch(false) == Methods.BpbRoute) || (m == Mode.Direct && Methods.Branch(true) == Methods.BpbRoute));"));
				Ok("ui: row filled on every mode / exit change and laid out after the country row", mf.Contains("\t\t\tLoadBpbPick(m);\n\t\t}\n\t\tfinally { optLoading = was; }")
					&& mf.Contains("if (bpbCombo != null && bpbShown) Row(bpbLbl, bpbCombo, bpbDesc);") && mf.IndexOf("Row(freeLbl, freeCombo, freeDesc)") < mf.IndexOf("Row(bpbLbl, bpbCombo, bpbDesc)"));
				Ok("ui: no saved config → disabled with the hint; items = PickItems with the chosen one selected",
					mf.Contains("bpbCombo.Enabled = optsOn && links.Count > 0;") && mf.Contains("bpbItems = BpbPro.PickItems(links, BpbPro.LoadResults(dir), DateTimeOffset.Now.Offset);")
					&& mf.Contains("int i = BpbPro.PickIndex(bpbItems, BpbPro.LoadChosen(dir));") && mf.Contains("if (bpbCombo != null) bpbCombo.Enabled = on && bpbCount > 0;"));
				Ok("ui: a pick saves chosen.txt, logs it and refreshes «پنل‌ها»", mf.Contains("BpbPro.SaveChosen(dir, bpbItems[i].Key);") && mf.Contains("Log(BpbPro.PickLog(link));") && mf.Contains("panels?.Refresh2();"));
				Ok("ui: a load never saves (optLoading guard)", mf.Contains("if (optLoading || loading || bpbCombo == null) return;"));
				// 0.12.2-ui polish (gui shots 51530504359): the row was left on the form with body coordinates → 100 px too high over the mode chips /
				// «راه خروج», not scrolled, under the footer
				Ok("REPRO ui: the «کانفیگ BPB» row is moved into the scrolling body like every option row",
					mf.Contains("\t\tmove.AddRange(new Control[] { freeLbl, freeCombo, freeDesc });\n") && mf.Contains("\t\tmove.AddRange(new Control[] { bpbLbl, bpbCombo, bpbDesc });\n")
					&& mf.IndexOf("move.AddRange(new Control[] { bpbLbl, bpbCombo, bpbDesc });") < mf.IndexOf("foreach (var c in move)"));
				Ok("ui: a theme switch repaints the «کانفیگ BPB» row (combo, label, hint tone)",
					mf.Contains(".Concat(bpbCombo != null ? new[] { bpbCombo } : new ComboBox[0])) { c.BackColor = Theme.Surface; c.ForeColor = Theme.Fg; c.Invalidate(); }")
					&& mf.Contains("freeLbl, freeDesc, bpbLbl }) if (l != null) l.ForeColor = Theme.Dim;") && mf.Contains("if (bpbCombo != null && bpbShown && mode != null) LoadBpbPick((Mode)Math.Max(0, mode.SelectedIndex));"));
				Ok("ui: the connect log names the BPB config of this connection", mf.Contains("if (BpbPickOn((Mode)mi)) Log(BpbPickNote());"));
				Ok("«پنل‌ها»: a choice or a test there updates the connect page's row", pp.Contains("log(BpbPro.PickLog(l));\n\t\tAfterChange();") && pp.Contains("finally { SetBusy(false); ConfigsChanged?.Invoke(); }")
					&& mf.Contains("panels.ConfigsChanged += () => UiPost(UpdateRegion);"));
				Ok("engine: a chosen config that fails is logged with ChosenFailLog (no fallback)", eng.Contains("FreeLog?.Report(BpbPro.ChosenFailLog(chosen, \"از داخل Xray جواب نداد\")); // 0.12.2-ui: no fallback, said plainly\n\t\t\t\t\t\tWhy = Err.Note(BpbPanel.NoneWorked, BpbPanel.ChosenFailed); return false;"));
			}

			Console.WriteLine("── UI round 2: «کانفیگ‌های BPB» as a manual exit (like NAT64 / Psiphon / «کانفیگ رایگان»), pro switch only ──");
			{
				bool pro0 = Methods.Pro; string ob = Methods.OutlineBranch, db = Methods.DirectBranch;
				try
				{
					Methods.Pro = false;
					Ok("exit: switch off → the 0.12.0 lists exactly (no BPB option)", Methods.Shown(Methods.Branches) == Methods.Branches && Methods.Shown(Methods.DirectModeBranches) == Methods.DirectModeBranches
						&& Methods.Shown(Methods.WarpRoutes) == Methods.WarpRoutes && Methods.Shown(Methods.HybridDirectRoutes) == Methods.HybridDirectRoutes
						&& !Methods.Branches.Concat(Methods.DirectModeBranches).Concat(Methods.WarpRoutes).Concat(Methods.HybridDirectRoutes).Any(o => o.Id == Methods.BpbRoute));
					Methods.Pro = true;
					var lists = new[] { Methods.Branches, Methods.DirectModeBranches, Methods.WarpRoutes, Methods.HybridDirectRoutes };
					Ok("exit: switch on → every exit list ends with «کانفیگ‌های BPB» (after the same options)", lists.All(l => Methods.Shown(l).Length == l.Length + 1 && Methods.Shown(l).Last().Id == "bpb" && Methods.Shown(l).Take(l.Length).SequenceEqual(l)));
					Ok("exit: each list has its own honest title (never «مستقیم» alone)", Methods.Shown(Methods.Branches).Last() == Methods.BpbBranch && Methods.Shown(Methods.DirectModeBranches).Last() == Methods.BpbDirectBranch
						&& Methods.Shown(Methods.WarpRoutes).Last() == Methods.BpbWarp && Methods.Shown(Methods.HybridDirectRoutes).Last() == Methods.BpbHybridDirect
						&& new[] { Methods.BpbBranch, Methods.BpbDirectBranch, Methods.BpbWarp, Methods.BpbHybridDirect }.All(o => o.Title.Contains("BPB") && (o.Desc.Contains("مستقیم نیست") || o.Desc.Contains("خروجی WARP"))));
					Ok("exit: lists that hold no exit are left alone", Methods.All(Methods.OutlineTls) == Methods.OutlineTls && Methods.All(Methods.DirectStrategies) == Methods.DirectStrategies);
					Ok("exit: never «خودکار» — the first option of every list stays the automatic one", lists.All(l => Methods.Shown(l)[0].Id != "bpb"));
					// saved settings keep «bpb»; with the switch off it runs as the list's first option (methods.txt untouched)
					Methods.Apply(new[] { "outline.branch=bpb", "direct.branch=bpb", "wg.route=bpb", "hybrid.direct=bpb" });
					Ok("exit: «bpb» saved in methods.txt is read back", Methods.OutlineBranch == "bpb" && Methods.DirectBranch == "bpb" && Methods.Lines().Contains("outline.branch=bpb") && Methods.Lines().Contains("wg.route=bpb"));
					Ok("exit: switch on → it runs", Methods.Branch(false) == "bpb" && Methods.Branch(true) == "bpb" && Methods.Route("wg.route") == "bpb" && Methods.Route("hybrid.direct") == "bpb");
					// each mode reads its own saved exit (Outline ← outline.branch, Direct ← direct.branch; local promutants run: ui5-me-branch-swapped survived)
					Methods.Apply(new[] { "outline.branch=psiphon", "direct.branch=nat64" });
					Ok("exit: Outline runs outline.branch, Direct runs direct.branch (never the other's)", Methods.Branch(false) == "psiphon" && Methods.Branch(true) == "nat64", Methods.Branch(false) + " / " + Methods.Branch(true));
					Methods.Apply(new[] { "outline.branch=bpb", "direct.branch=bpb", "wg.route=bpb", "hybrid.direct=bpb" });
					Methods.Pro = false;
					Ok("exit: switch off → the list's first option runs, the saved value is kept", Methods.Branch(false) == Methods.Branches[0].Id && Methods.Branch(true) == Methods.DirectModeBranches[0].Id
						&& Methods.Route("wg.route") == Methods.WarpRoutes[0].Id && Methods.Route("hybrid.direct") == Methods.HybridDirectRoutes[0].Id && Methods.OutlineBranch == "bpb" && Methods.Lines().Contains("hybrid.direct=bpb"));
					Ok("exit: other saved exits unchanged by the switch", Methods.Effective(Methods.Branches, "psiphon") == "psiphon" && Methods.Effective(Methods.WarpRoutes, "free") == "free" && Methods.Effective(Methods.Branches, "nope") == Methods.Branches[0].Id);
					Methods.Apply(new[] { "outline.branch=bogus" });
					Ok("exit: unknown saved value → first option", Methods.OutlineBranch == Methods.Branches[0].Id);
				}
				finally { Methods.Pro = pro0; Methods.OutlineBranch = ob; Methods.DirectBranch = db; Methods.SetRoute("wg.route", ""); Methods.SetRoute("hybrid.direct", ""); }

				// route plan: own engines + ports, only when chosen
				var w = RoutePlan.Warp(true, "bpb", null, true, true, true);
				Ok("plan: WireGuard/MASQUE «WARP از داخل کانفیگ‌های BPB» = one aether MASQUE/H2 through the BPB xray", w.Count == 1 && w[0].Name == "warp-via-bpb" && w[0].Bpb && w[0].FreePort == RoutePlan.BpbWarpXrayPort
					&& w[0].Port == RoutePlan.BpbWarpPort && w[0].Args == "--masque --h2 --upstream socks5://127.0.0.1:" + RoutePlan.BpbWarpXrayPort && RoutePlan.Warp(false, "bpb", null, false, false, true)[0].Name == "warp-via-bpb",
					string.Join(",", w.Select(x => x.Name + " " + x.Args)));
				Ok("plan: no xray.exe → «خودکار» engines", RoutePlan.Warp(true, "bpb", null, false, false, false).All(x => x.FreePort == 0 && !x.Bpb) && RoutePlan.Warp(true, "bpb", null, false, false, false).Any(x => x.Name == "wg"));
				Ok("plan: «خودکار» / free never BPB", RoutePlan.Warp(true, "auto", null, true, true, true).All(x => !x.Bpb) && RoutePlan.Warp(true, "free", null, true, true, true).All(x => !x.Bpb && x.Name == "warp-via-free"));
				var hw = RoutePlan.HybridWarps("bpb", null, true, true, true);
				Ok("plan: hybrid WARP part through BPB (own xray port)", hw.Count == 1 && hw[0].Name == "hybrid-warp-via-bpb" && hw[0].Bpb && hw[0].Port == RoutePlan.HybridWarpPorts[0] && hw[0].FreePort == RoutePlan.HybridBpbWarpXrayPort);
				Ok("plan: hybrid WARP part, no xray → default engines", RoutePlan.HybridWarps("bpb", null, false, true, false).Select(x => x.Name).SequenceEqual(new[] { "hybrid-wg", "hybrid-masque" }));
				var hu = RoutePlan.HybridUpstream("bpb", null, true);
				Ok("plan: hybrid «مستقیم» part from BPB (xray is the upstream)", hu != null && hu.Name == "hybrid-up-bpb" && hu.Bpb && hu.Port == RoutePlan.HybridUpBpbPort && hu.FreePort == RoutePlan.HybridUpBpbPort);
				Ok("plan: hybrid label honest", RoutePlan.HybridDirectLabel("hybrid-up-bpb") == "کانفیگ‌های BPB (به‌جای مستقیم)" && RoutePlan.HybridDirectLabel("hybrid-up-free") == "کانفیگ رایگان (به‌جای مستقیم)");
				Ok("plan: Outline / Direct exit «bpb» = the BPB branch only; global «خودکار» never", RoutePlan.ModeBranches("outline", "bpb", false, true, true).SequenceEqual(new[] { "bpb" })
					&& RoutePlan.ModeBranches("direct", "bpb", false, true, true).SequenceEqual(new[] { "bpb" }) && !RoutePlan.ModeBranches("direct", "bpb", true, true, true).Contains("bpb") && !RoutePlan.RahBranches("race", false, true, true).Contains("bpb"));
				var bp = new[] { RoutePlan.BpbWarpPort, RoutePlan.BpbWarpXrayPort, RoutePlan.HybridBpbWarpXrayPort, RoutePlan.HybridUpBpbPort, 10900, 10901, 10902, 10903, 10904 };
				var used = new[] { 10812, 10813, 10816, 10817, 10818, 10819, 10820, 10821, 10822, 10824, 10840, 10842, 10844, 10846, 10848, 10850, 10852, 10854, 10856, 10858, 10860, 10862, 10864, 10866, 10868, 10870, 10872, 10874, 10876, 10878, 10879, 10880, 10881, 10890, 10916, 10917, 10918, 10919, 10926, 10892, 10894, 10898 };
				Ok("plan: BPB-exit ports unique and apart from every other engine / the free-config exits / the BPB mode", bp.Distinct().Count() == bp.Length && !bp.Intersect(used).Any() && RoutePlan.BpbId == Methods.BpbRoute,
					string.Join(",", bp.Intersect(used)));

				string eng = Src(root, "src/app/Rah/Engines.cs"), mf = Src(root, "src/app/Rah/MainForm.cs");
				Ok("engine: Outline / Direct BPB branches on their ports", eng.Contains("[\"outline-bpb\"] = (10900, 10901), [\"direct-bpb\"] = (10902, 10903) };"));
				Ok("engine: the mode's exit comes from Methods.Branch (pro switch honoured)", eng.Contains("string sel = Methods.Branch(method == \"direct\");") && !eng.Contains("string sel = method == \"outline\" ? Methods.OutlineBranch : Methods.DirectBranch;"));
				Ok("engine: no xray.exe → no BPB branch", eng.Contains("if ((branch == \"free\" || branch == \"bpb\") && !File.Exists(Paths.Engine(\"xray.exe\"))) continue;"));
				Ok("engine: a «-bpb» branch is an xray exit behind rah-outline running the saved BPB configs", eng.Contains("FreeBranch = name.EndsWith(\"-free\") || name.EndsWith(\"-bpb\");")
					&& eng.Contains("if (FreeBranch) FreeUp = new Candidate(true, name + \"-xray\", port, helperPort) { BpbConfigs = name.EndsWith(\"-bpb\") };"));
				Ok("engine: WARP / hybrid parts through BPB get a BPB xray", eng.Contains("if (it.FreePort > 0) c.FreeUp = new Candidate(true, it.Name + \"-xray\", it.FreePort) { BpbConfigs = it.Bpb };")
					&& eng.Contains(": up.FreePort > 0 ? new Candidate(true, up.Name, up.Port) { BpbConfigs = up.Bpb }"));
				Ok("engine: hybrid shares an xray only between the same kind (free + free, BPB + BPB)", eng.Contains("else if (warpFree != null && warpFree.BpbConfigs == up.Bpb) { upPort = warpFree.Port; up = null; freeShared = true; }"));
				Ok("engine: the exit runs its own pick (RunExitAsync → RunBpbAsync for BPB) everywhere a free exit ran", eng.Contains("internal Task<bool> RunExitAsync(CancellationToken ct) => BpbConfigs ? RunBpbAsync(ct) : RunFreeAsync(ct);")
					&& eng.Contains("freeFailed = !await FreeUp.RunExitAsync(ct);") && eng.Contains("if (!await FreeUp.RunExitAsync(ct)) { Why = FreeUp.Why") && eng.Contains("if (!await RunExitAsync(ct)) FreeLog?.Report(")
					&& !eng.Contains("FreeUp.RunFreeAsync(ct)"));
				Ok("engine: each exit xray writes its own config file and dials through its method", eng.Contains("var cfg = Path.Combine(dir, Name == \"bpb\" ? \"xray-bpb.json\" : $\"xray-{Name}.json\");") && eng.Contains("FreeConfig.EngineConfig(use, Port, freeDialVia)"));
				Ok("engine: a BPB exit gets the BPB TUN rules (DNS, check, ping, downloads); WARP through BPB keeps WARP's", eng.Contains("internal bool BpbExit => BpbConfigs || (FreeBranch && FreeUp?.BpbConfigs == true);")
					&& eng.Contains("remoteDns: c.BpbExit ?") && eng.Contains("c.Free || c.FreeBranch, c.BpbExit);") && eng.Contains("PingHostFor(c.BpbExit)") && eng.Contains("BwTargetsFor(byEntry[e].BpbExit)"));
				Ok("engine: titles name the exit («… + کانفیگ‌های BPB», «WARP از داخل کانفیگ‌های BPB»)", eng.Contains("FreeBranch ? \" + \" + FreeUp.ExitTitle") && eng.Contains("FreeUp != null ? \"WARP از داخل \" + FreeUp.ExitTitle")
					&& eng.Contains("internal string ExitTitle => BpbConfigs ? BpbPanel.ModeTitle : \"کانفیگ رایگان\";"));
				Ok("ui: exit lists = Methods.Shown, selection = the exit that runs", mf.Contains("Sel(optBranch, Methods.Shown(direct ? Methods.DirectModeBranches : Methods.Branches), Methods.Branch(direct));")
					&& mf.Contains("var opts = Methods.Shown(k == 1 ? Methods.HybridDirectRoutes : Methods.WarpRoutes);"));
				Ok("ui: the switch sets Methods.Pro and refreshes the lists", mf.Contains("pro = on; Methods.Pro = on;") && mf.Contains("UpdateRegion(); // 0.12.2-ui: exit lists gain / lose «کانفیگ‌های BPB»"));
				Ok("ui: an exit with no saved config is drawn dim with the hint", mf.Contains("bool off = o.Id == Methods.BpbRoute && bpbCount == 0;") && mf.Contains("off ? BpbPro.PickNone : o.Desc"));
				Ok("ui: own note for the BPB / free-config exits", mf.Contains(": br == Methods.BpbRoute ? $\"خروج از کانفیگ‌های پنل BPB خودتان از داخل {(dm ? \"ByeDPI\" : \"راهبرد عبور\")}؛ این راه مستقیم نیست."));
			}

			Console.WriteLine("── UI round 4: «✓ … وصل شد» without empty fields (field log: «(CF، ، ثانیهٔ 12.3 از «اتصال»)») ──");
			{
				Ok("where: REPRO exit without colo → «CF، ثانیهٔ …» (was «CF، ، ثانیهٔ …»)", RaceProbe.WhereText("CF", "", 12.34) == "CF، ثانیهٔ 12.3 از «اتصال»", RaceProbe.WhereText("CF", "", 12.34));
				Ok("where: both → «DE، FRA، ثانیهٔ …»", RaceProbe.WhereText("DE", "FRA", 3) == "DE، FRA، ثانیهٔ 3.0 از «اتصال»");
				Ok("where: none / blanks / nulls → only the second", RaceProbe.WhereText(null, " ", 0.05) == "ثانیهٔ 0.1 از «اتصال»" && RaceProbe.WhereText("", null, 1) == "ثانیهٔ 1.0 از «اتصال»");
				Ok("where: fields trimmed", RaceProbe.WhereText(" NL ", " AMS", 2) == "NL، AMS، ثانیهٔ 2.0 از «اتصال»");
				string eng = Src(root, "src/app/Rah/Engines.cs");
				Ok("engine: the race line uses WhereText", eng.Contains("وصل شد ({RaceProbe.WhereText(c.Trace.Loc, c.Trace.Colo, clock.Elapsed.TotalSeconds)})") && !eng.Contains("({c.Trace.Loc}، {c.Trace.Colo}، ثانیهٔ"));
			}

			Console.WriteLine("── Q1: a manual connect right after a disconnect waits for the internet (like the automatic reconnect) ──");
			{
				string eng = Src(root, "src/app/Rah/Engines.cs"), mf = Src(root, "src/app/Rah/MainForm.cs");
				Ok("engine: the end of every teardown is stamped", eng.Contains("\t\tEnsureClean(log);\n\t\tTunTeardown.StampTeardown(DateTime.UtcNow);"));
				Ok("ui: REPRO the connect flow waits after a recent teardown, before the race", mf.Contains("\t\t\tawait WaitForNetworkAsync(ct, force: false);\n\t\t\tif (TunTeardown.RecentTeardown(TunTeardown.LastTeardownAt, DateTime.UtcNow)) await WaitAfterTeardownAsync(ct); // 0.12.2-ui (Q1)\n\t\t\tif (!await ConnectOnce(auto, ct))"));
				Ok("ui: the wait is the automatic reconnect's (NetFix.Ready, bounded) and logged in Persian", mf.Contains("bool ready = await TunTeardown.WaitReadyAsync(NetFix.Ready, TunTeardown.ReadyBeforeRaceMs, TunTeardown.ReadyGapMs, ct);")
					&& mf.Contains("if (!ready) Log(Err.Note(Err.NetNotReady, $\"بعد از قطع قبلی، DNS سیستم تا") && mf.Contains("else if (sw.ElapsedMilliseconds >= TunTeardown.ReadyGapMs) Log($\"بعد از قطع قبلی: اینترنت سیستم در"));
				Ok("ui: no stage-1 retry added (the wait is the fix)", !mf.Contains("RetryStage1") && !eng.Contains("RetryStage1"));
			}
			return Task.CompletedTask;
		}
	}
}
