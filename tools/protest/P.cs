// 0.12.2-pro-panels: «گزینه‌های حرفه‌ای» (default off) → «پنل‌ها», plus the free-config / TUN / race fixes made in the pro-panels rounds.
// 0.12.3 (owner order 2026-12-24): everything BPB removed from the Windows app — this test now also checks that nothing of it is left
// (sources, resource, mode, exits, CI), that what 0.12.2 saved for BPB is ignored / cleaned safely, and that the switch + «پنل‌ها» still work.
// Each check fails without the part it covers: tools/promutants.ps1 mutates ProSwitch.cs / Methods.cs / FreeConfigScan.cs / … (compiled in) and
// Engines.cs / MainForm.cs / ProPanels.cs / the workflow (read as text; RAH_PRO_SRC=«relative path=mutated copy»). No network is used.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Rah
{
	internal static class Paths { internal static readonly string Root = Path.Combine(Path.GetTempPath(), "rahvpn-protest"); }
	internal static class MainForm { internal const string Version = "0.12.3-test"; }

	static partial class P
	{
		static int fail;
		static void Ok(string name, bool cond, string detail = "")
		{
			Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
			if (!cond) fail++;
			if (!cond && Environment.GetEnvironmentVariable("RAH_PRO_STOPFIRST") == "1") { Console.WriteLine("STOP at first FAIL"); Environment.Exit(1); }
		}
		static string Root()
		{
			foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
				for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
					if (File.Exists(Path.Combine(d.FullName, "src", "app", "Rah", "Engines.cs"))) return d.FullName;
			throw new Exception("repo root not found");
		}
		static string Src(string root, string rel)
		{
			var o = Environment.GetEnvironmentVariable("RAH_PRO_SRC");
			if (!string.IsNullOrEmpty(o)) { int i = o.IndexOf('='); if (i > 0 && o.Substring(0, i) == rel) return File.ReadAllText(o.Substring(i + 1)).Replace("\r", ""); }
			return File.ReadAllText(Path.Combine(root, rel)).Replace("\r", "");
		}
		static string Tmp(string n) { var d = Path.Combine(Path.GetTempPath(), "rahvpn-protest-" + n + "-" + Guid.NewGuid().ToString("N").Substring(0, 6)); Directory.CreateDirectory(d); return d; }

		static async Task<int> Main()
		{
			string root = Root();

			Console.WriteLine("── «گزینه‌های حرفه‌ای» switch ──");
			var pr = Tmp("pro");
			Ok("default off (no file)", !ProSwitch.Load(pr));
			ProSwitch.Save(pr, true);
			Ok("on is saved as pro.enabled=1 and read back", ProSwitch.Load(pr) && File.ReadAllText(ProSwitch.File_(pr)).Trim() == "pro.enabled=1");
			ProSwitch.Save(pr, false);
			Ok("off is saved and read back", !ProSwitch.Load(pr) && File.ReadAllText(ProSwitch.File_(pr)).Trim() == "pro.enabled=0");
			File.WriteAllText(ProSwitch.File_(pr), "garbage\n"); Ok("unknown content = off", !ProSwitch.Load(pr));
			Ok("titles: switch «گزینه‌های حرفه‌ای», section «پنل‌ها» / «اتصال», hint without BPB", ProSwitch.Title == "گزینه‌های حرفه‌ای" && Src(root, "src/app/Rah/ProPanels.cs").Contains("internal const string Title = \"پنل‌ها\", MainTitle = \"اتصال\";")
				&& ProSwitch.Hint.Contains("پنل‌ها") && !ProSwitch.Hint.Contains("BPB"));

			Console.WriteLine("── 0.12.3: BPB removed — saved 0.12.2 data is ignored / cleaned safely ──");
			Ok("Mode: no BPB value any more (0–8 keep their meaning)", Enum.GetValues(typeof(Mode)).Length == 9 && (int)Mode.Free == 8 && (int)Mode.Hybrid == 7 && !Enum.GetNames(typeof(Mode)).Any(n => n.Contains("Bpb")));
			Ok("REPRO saved mode 9 (0.12.2 «کانفیگ‌های BPB») → «خودکار» (old Math.Min would give «کانفیگ رایگان»)", ProSwitch.SavedMode("9", 9) == Mode.Auto && ProSwitch.LegacyBpbMode == 9);
			Ok("saved modes 0–8 unchanged", Enumerable.Range(0, 9).All(i => ProSwitch.SavedMode(i.ToString(), 9) == (Mode)i) && ProSwitch.SavedMode(" 8 ", 9) == Mode.Free);
			Ok("unknown / garbage saved mode → «خودکار», never throws", ProSwitch.SavedMode("77", 9) == Mode.Auto && ProSwitch.SavedMode("-1", 9) == Mode.Auto && ProSwitch.SavedMode("x", 9) == Mode.Auto
				&& ProSwitch.SavedMode(null, 9) == Mode.Auto && ProSwitch.SavedMode("", 9) == Mode.Auto && ProSwitch.SavedMode("5", 4) == Mode.Auto);
			{
				var r = Tmp("legacy");
				Directory.CreateDirectory(Path.Combine(r, "id", "bpb", "test")); File.WriteAllText(Path.Combine(r, "id", "bpb", "cf.txt"), "token=secret\nemail=me@example.com\n");
				File.WriteAllText(Path.Combine(r, "id", "bpb", "configs.txt"), "vless://x@y:443\n");
				Directory.CreateDirectory(Path.Combine(r, "bpb-warp")); File.WriteAllText(Path.Combine(r, "bpb-warp", "net1.txt"), "x");
				Directory.CreateDirectory(Path.Combine(r, "id", "wg")); File.WriteAllText(Path.Combine(r, "id", "wg", "xray-bpb.json"), "{}"); File.WriteAllText(Path.Combine(r, "id", "wg", "aether.toml"), "keep");
				Directory.CreateDirectory(Path.Combine(r, "id", "free")); File.WriteAllText(Path.Combine(r, "id", "free", "history.txt"), "keep");
				File.WriteAllText(Path.Combine(r, "pro.txt"), "pro.enabled=1\n");
				var gone = ProSwitch.CleanLegacyBpb(r);
				Ok("REPRO clean-up: id\\bpb (Cloudflare token, panel, configs) and the BPB-Warp-Scanner caches are deleted", !Directory.Exists(Path.Combine(r, "id", "bpb")) && !Directory.Exists(Path.Combine(r, "bpb-warp")), string.Join(", ", gone));
				Ok("clean-up: the WireGuard method's xray-bpb.json goes, its other files stay", !File.Exists(Path.Combine(r, "id", "wg", "xray-bpb.json")) && File.ReadAllText(Path.Combine(r, "id", "wg", "aether.toml")) == "keep");
				Ok("clean-up: free configs, the switch and everything else untouched", File.ReadAllText(Path.Combine(r, "id", "free", "history.txt")) == "keep" && ProSwitch.Load(r));
				Ok("clean-up reports what it removed (one log line), then nothing the second time", gone.Length == 3 && ProSwitch.CleanLegacyBpb(r).Length == 0, gone.Length.ToString());
				Ok("clean-up of a missing / empty root never throws", ProSwitch.CleanLegacyBpb(Path.Combine(r, "nope")).Length == 0 && ProSwitch.CleanLegacyBpb(Tmp("empty")).Length == 0);
			}
			{
				// methods.txt saved by 0.12.2 with «کانفیگ‌های BPB» exits
				Methods.OutlineBranch = "race"; Methods.DirectBranch = "race";
				bool resave = Methods.Apply(new[] { "outline.branch=bpb", "direct.branch=bpb", "wg.route=bpb", "masque.route=psiphon", "hybrid.warp=bpb", "hybrid.direct=bpb", "scan.kind=full" });
				Ok("REPRO methods.txt: a saved BPB exit falls back to «خودکار» (Outline / Direct / WARP / hybrid)", Methods.Branch(false) == "race" && Methods.Branch(true) == "race"
					&& Methods.Route("wg.route") == "auto" && Methods.Route("hybrid.warp") == "auto" && Methods.Route("hybrid.direct") == "auto");
				Ok("methods.txt: the other saved choices are kept", Methods.Route("masque.route") == "psiphon" && Methods.FullScan);
				Ok("methods.txt: re-saved without «bpb» (clean on upgrade)", resave && !Methods.Lines().Any(l => l.EndsWith("=bpb")), string.Join(" ", Methods.Lines()));
				Ok("methods.txt: no BPB option in any list", new[] { Methods.Branches, Methods.DirectModeBranches, Methods.WarpRoutes, Methods.HybridDirectRoutes }.All(l => l.All(o => o.Id != "bpb" && !o.Title.Contains("BPB") && !o.Desc.Contains("BPB"))));
				bool plain = Methods.Apply(new[] { "outline.branch=psiphon", "wg.route=nat64" });
				Ok("methods.txt without BPB: no re-save, choices kept", !plain && Methods.Branch(false) == "psiphon" && Methods.Route("wg.route") == "nat64");
				Methods.SetRoute("masque.route", null); Methods.SetRoute("wg.route", null); Methods.OutlineBranch = "race";
			}

			Console.WriteLine("── 0.12.3: nothing BPB left in the app, its build or its package ──");
			{
				var rah = Path.Combine(root, "src", "app", "Rah");
				Ok("no BPB source files (panel, pro features, dialogs, BPB-Warp-Scanner)", !new[] { "BpbPanel.cs", "BpbPro.cs", "BpbWarp.cs", "BpbWarpScan.cs", "ProDialogs.cs" }.Any(f => File.Exists(Path.Combine(rah, f)))
					&& !File.Exists(Path.Combine(root, "src", "app", "bpb", "worker.js")));
				string csproj = Src(root, "src/app/RahVPN.csproj");
				Ok("no BPB worker.js resource; version 0.12.3", !csproj.Contains("worker.js") && !csproj.Contains("bpb") && csproj.Contains("<Version>0.12.3</Version>"));
				string all = string.Join("\n", Directory.GetFiles(rah, "*.cs").Select(f => Src(root, "src/app/Rah/" + Path.GetFileName(f))));
				foreach (var gone in new[] { "BpbPanel", "BpbPro", "BpbWarpScan", "BpbWarp.", "BpbPlan", "BpbExit", "BpbConfigs", "RunBpbAsync", "Mode.Bpb", "Methods.BpbRoute", "bpbCombo", "bpbChip", "PingHostFor", "BwTargetsFor", "BpbRemoteDns", "TunPath.Bpb", "BpbProbeAsync", "Cloudflare API token", "rah-bpb" })
					Ok($"app sources: «{gone}» gone", !all.Contains(gone));
				string eng = Src(root, "src/app/Rah/Engines.cs");
				Ok("engine: WireGuard endpoints from the app's own scan again (no BPB-Warp-Scanner block, «wg4» left for EndpointScan)", !eng.Contains("need.Remove(\"wg4\")") && !eng.Contains("wg-nat64-\" + cc") && eng.Contains("var scanTask = EndpointScan.RunAsync(need, RoutePlan.Nat64Prefixes, lv, ct);"));
				Ok("engine: WireGuard always on aether (no xray engine for it)", !eng.Contains("exe = \"xray.exe\"; OnBpb") && eng.Contains("string exe = \"aether.exe\";"));
				Ok("engine: Mode.Free still one xray candidate", eng.Contains("if (m == Mode.Free)\n\t\t{\n\t\t\tif (File.Exists(Paths.Engine(\"xray.exe\"))) l.Add(new Candidate(true));"));
				Ok("engine: free-config exits keep their ports; no BPB exit branch", eng.Contains("[\"outline-free\"] = (10848, 10876), [\"direct-free\"] = (10858, 10878) };") && !eng.Contains("-bpb"));
				string yml = Src(root, ".github/workflows/rahvpn.yml");
				Ok("CI: no BPB licence copies, no BPB test / mutant jobs", !yml.Contains("BPB-Worker-Panel") && !yml.Contains("BPB-Warp-Scanner") && !yml.Contains("bpbtest") && !yml.Contains("bpbmutants") && !yml.Contains("sb-bpb.json"));
				Ok("licences: no BPB licence / NOTICE files", !Directory.GetFiles(Path.Combine(root, "licenses")).Any(f => Path.GetFileName(f).StartsWith("BPB-")));
				Ok("CI: xray from upstream XTLS/Xray-core, not the BPB fork", !yml.Contains("bia-pain-bache") && yml.Contains("XTLS/Xray-core/releases/download/v25.5.16/Xray-windows-64.zip"));
			}

			Console.WriteLine("── app wiring (text) ──");
			{
				string mf = Src(root, "src/app/Rah/MainForm.cs"), pp = Src(root, "src/app/Rah/ProPanels.cs"), yml = Src(root, ".github/workflows/rahvpn.yml");
				Ok("ui: switch in the settings menu, default unchecked", mf.Contains("proItem = new ToolStripMenuItem(ProSwitch.Title) { CheckOnClick = true, Checked = false,") && mf.Contains("kindMenu, proItem, new ToolStripSeparator()"));
				Ok("ui: switch read before the saved mode", mf.Contains("SetPro(ProSwitch.Load(Paths.Root), false);\n\t\tLoadSettings();"));
				Ok("ui: off hides the tabs and leaves «پنل‌ها»", mf.Contains("tabMain.Visible = tabPanels.Visible = on;") && mf.Contains("\t\tif (!on) ShowSection(0);\n"));
				Ok("ui: switch saved only on a user click", mf.Contains("if (save) ProSwitch.Save(Paths.Root, on);"));
				Ok("ui: REPRO saved mode read through ProSwitch.SavedMode (9 → «خودکار»)", mf.Contains("mode.SelectedIndex = (int)ProSwitch.SavedMode(s[0], ModeNames.Length);") && !mf.Contains("Math.Min(int.Parse(s[0]), ModeNames.Length - 1)"));
				Ok("ui: old BPB data cleaned once at start-up (log line, off the UI thread)", mf.Contains("if (ProSwitch.CleanLegacyBpb(Paths.Root).Length > 0) ((IProgress<string>)lg).Report("));
				Ok("ui: 0.12.0 chip rows (two rows, nine chips)", mf.Contains("var r = k < 5 ? new Rectangle(18 + k * (c5 + 8), 530, c5, 34) : new Rectangle(18 + (k - 5) * (c4 + 8), 570, c4, 34);") && mf.Contains("int y = design[chips[chips.Length - 1]].Bottom + BodyTop - sq + 10;"));
				Ok("ui: tabs switch between the main body and «پنل‌ها»", mf.Contains("tabMain.Click += (s, e) => ShowSection(0); tabPanels.Click += (s, e) => ShowSection(1);") && mf.Contains("panels.Visible = section == 1;")
					&& mf.Contains("\t\tbody.Visible = section == 0;\n") && mf.Contains("section = pro ? k : 0;"));
				Ok("ui: «پنل‌ها» takes the body's place on resize", mf.Contains("if (panels != null) panels.Bounds = body.Bounds; // 0.12.2-pro-panels"));
				Ok("ui: diag report names the mode from the list", mf.Contains("sb.AppendLine($\"حالت: {mode.Items[Math.Max(0, mode.SelectedIndex)]} •") && !mf.Contains("ModeNames[Math.Max(0, mode.SelectedIndex)]"));
				Ok("panels: says plainly that it has no panel yet (no BPB step left)", pp.Contains("Head(Title, 12f);") && pp.Contains("var note = new Label { Text = EmptyNote,") && pp.Contains("internal const string EmptyNote = \"فعلاً پنلی در این بخش نیست") && !pp.Contains("BpbPanel.") && !pp.Contains("BPB\""));
				Ok("CI: unit-pro job gates the universal zip", yml.Contains("unit-pro:") && yml.Contains("./tools/promutants.ps1") && Regex.IsMatch(yml, "windows-universal:[^\\n]*\\n[^\\n]*\\n\\s*needs: \\[[^\\]]*unit-pro"));
				Ok("CI: 0.12.3 test build names", yml.Contains("RahVPN-0.12.3-test-Windows-x64.zip") && yml.Contains("-like '0.12.3*'") && !yml.Contains("RahVPN-0.12.2-test"));
			}

			await Pro2(root);
			await Pro3(root);
			await Pro4(root);
			await Pro5(root);
			Console.WriteLine(fail == 0 ? "ALL PRO CHECKS OK" : $"{fail} PRO CHECK(S) FAILED");
			return fail == 0 ? 0 : 1;
		}
	}
}
