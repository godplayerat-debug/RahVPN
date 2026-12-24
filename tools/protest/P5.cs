// 0.12.2-ui round, kept in 0.12.3 without BPB (owner requests 2026-12-24): each mode runs its own saved exit, the «✓ … وصل شد» place text
// without empty fields («CF، ،»), and the manual connect that waits for the internet right after a disconnect (Q1). The «کانفیگ BPB» picker and
// the «کانفیگ‌های BPB» exits of that round are removed (P.cs checks they are gone). Each check fails without the part it covers:
// tools/promutants.ps1 mutates Methods.cs / RaceProbe.cs (compiled in) and Engines.cs / MainForm.cs (read as text).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Rah
{
	static partial class P
	{
		static Task Pro5(string root)
		{
			Console.WriteLine("── exits: each mode runs its own saved exit ──");
			{
				string ob = Methods.OutlineBranch, db = Methods.DirectBranch;
				try
				{
					Methods.Apply(new[] { "outline.branch=psiphon", "direct.branch=nat64" });
					Ok("exit: Outline runs outline.branch, Direct runs direct.branch (never the other's)", Methods.Branch(false) == "psiphon" && Methods.Branch(true) == "nat64", Methods.Branch(false) + " / " + Methods.Branch(true));
					Methods.Apply(new[] { "outline.branch=bogus" });
					Ok("exit: unknown saved value → first option", Methods.OutlineBranch == Methods.Branches[0].Id && Methods.Branch(false) == Methods.Branches[0].Id);
				}
				finally { Methods.OutlineBranch = ob; Methods.DirectBranch = db; }
				string eng = Src(root, "src/app/Rah/Engines.cs");
				Ok("engine: the mode's exit comes from Methods.Branch", eng.Contains("string sel = Methods.Branch(method == \"direct\");") && !eng.Contains("string sel = method == \"outline\" ? Methods.OutlineBranch : Methods.DirectBranch;"));
				Ok("engine: no «-bpb» branch / exit left", !eng.Contains("\"outline-bpb\"") && !eng.Contains("\"direct-bpb\"") && !eng.Contains("BpbConfigs"));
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
