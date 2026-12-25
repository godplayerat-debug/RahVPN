using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.10.7 (stable line): unit tests for the backports (pure logic in Policy.cs) plus wiring checks on the app source,
/// in the same style as tools/tuntest / tools/stabtest of the 0.11.x line. «REPRO» = the 0.10.6 behaviour the check guards against.
/// </summary>
static class P
{
	static int fail, pass;
	static void Ok(string name, bool ok, string detail = null)
	{
		if (ok) pass++; else fail++;
		Console.WriteLine((ok ? "  ok   " : "  FAIL ") + name + (detail != null ? $"  [{detail}]" : ""));
	}
	static bool Throws(Action a) { try { a(); return false; } catch { return true; } }

	static string FindRoot()
	{
		foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
			for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
				if (File.Exists(Path.Combine(d.FullName, "src", "app", "Rah", "MainForm.cs"))) return d.FullName;
		throw new Exception("repo root not found");
	}

	// the 0.10.6 Remote.Cmp, verbatim (REPRO only)
	static int OldCmp(string a, string b)
	{
		static int[] P(string s) => Regex.Matches(s ?? "", "\\d+").Cast<Match>().Take(4).Select(x => int.Parse(x.Value)).Concat(new int[4]).Take(4).ToArray();
		var x = P(a); var y = P(b);
		for (int k = 0; k < 4; k++) if (x[k] != y[k]) return x[k].CompareTo(y[k]);
		return 0;
	}

	// checkout on Windows may turn LF into CRLF; the wiring checks compare LF text
	static string Read(string root, string rel) => File.ReadAllText(Path.Combine(root, rel)).Replace("\r\n", "\n");

	static int Main()
	{
		Console.WriteLine("── 0ac2d143d: engine process handles released, stuck helpers killed ──");
		string root = FindRoot();
		string eng = Read(root, "src/app/Rah/Engines.cs");
		string mf = Read(root, "src/app/Rah/MainForm.cs");
		string rem = Read(root, "src/app/Rah/Remote.cs");
		string csproj = Read(root, "src/app/RahVPN.csproj");
		Ok("Proc.Dispose releases the Process handle and stops the async readers", eng.Contains("try { p.Dispose(); } catch { }") && eng.Contains("try { p.CancelOutputRead(); p.CancelErrorRead(); } catch { }"));
		Ok("NetFix.Run kills a helper that passed its timeout and drains stderr", eng.Contains("if (!k.WaitForExit(timeout)) { try { k.Kill(); } catch { } }") && eng.Contains("k.StandardError.ReadToEndAsync()"));

		Console.WriteLine("── 9c38605f8: timer handlers log exceptions instead of message boxes ──");
		Ok("REPRO watchdog/remote/heartbeat timers are no longer bare async lambdas",
			!mf.Contains("watch.Tick += async (s, e) => await Watchdog();") && !mf.Contains("remoteTimer.Tick += async (s, e) => await CheckRemote();") && !mf.Contains("beatTimer.Tick += async (s, e) => await Beat();"));
		Ok("all timers and Shown go through Guard()", mf.Contains("await Guard(\"نگهبان\", Watchdog)") && mf.Contains("remoteTimer.Tick += async (s, e) => await Guard(\"بررسی نسخه\", CheckRemote);")
			&& mf.Contains("beatTimer.Tick += async (s, e) => await Guard(\"heartbeat\", Beat);") && mf.Contains("await Guard(\"بررسی نسخه\", CheckRemote); await Guard(\"heartbeat\", Beat); };"));
		Ok("clock tick is wrapped", mf.Contains("clock.Tick += (s, e) => { try { Tick(); } catch (Exception ex)"));
		Ok("Guard logs E-Unexpected and never rethrows", Regex.IsMatch(mf, @"async Task Guard\(string what, Func<Task> f\)\s*\{\s*try \{ await f\(\); \}\s*catch \(Exception ex\) \{ Log\(Err\.Note\(Err\.Unexpected"));

		Console.WriteLine("── f4c5945d9: cancel→reconnect click not lost; version compare never throws; version from the build ──");
		Ok("REPRO click on a flow whose cancel was requested → queued connect (0.10.6: second «cancel», click lost)", FlowPolicy.Toggle(false, true, true, false) == FlowPolicy.ToggleAction.QueueConnect);
		Ok("REPRO click while disconnecting → queued connect (0.10.6: ignored)", FlowPolicy.Toggle(true, true, false, false) == FlowPolicy.ToggleAction.QueueConnect && FlowPolicy.Toggle(true, false, false, true) == FlowPolicy.ToggleAction.QueueConnect);
		Ok("click on a running connect → cancel", FlowPolicy.Toggle(false, true, false, false) == FlowPolicy.ToggleAction.Cancel);
		Ok("click while connected → disconnect; idle → connect", FlowPolicy.Toggle(false, false, false, true) == FlowPolicy.ToggleAction.Disconnect && FlowPolicy.Toggle(false, false, false, false) == FlowPolicy.ToggleAction.Connect);
		Ok("MainForm.Toggle uses FlowPolicy", mf.Contains("switch (FlowPolicy.Toggle(stopping, c0 != null, c0 != null && c0.IsCancellationRequested, tunnel != null))") && !mf.Contains("if (stopping) return;                                                        // در حال قطع"));
		Ok("REPRO old Cmp threw on Persian digits / huge numbers", Throws(() => OldCmp("۰.۱۲.۰", "0.10.6")) && Throws(() => OldCmp("0.99999999999.0", "0.10.6")));
		Ok("VersionCmp never throws (Persian/Arabic digits, huge, null, junk)", !Throws(() => { VersionCmp.Compare("۰.۱۲.۰", "0.10.7"); VersionCmp.Compare("٠.١٠.٨", null); VersionCmp.Compare("0.99999999999999999999.0", "x"); VersionCmp.Compare(null, null); }));
		Ok("VersionCmp orders correctly", VersionCmp.Compare("۰.۱۲.۰", "0.10.7") > 0 && VersionCmp.Compare("0.10.7", "0.10.6") > 0 && VersionCmp.Compare("0.10.7", "0.10.7+abc") == 0 && VersionCmp.Compare("windows-v0.10.6", "0.10.7") < 0);
		Ok("Remote.Cmp delegates to VersionCmp", rem.Contains("internal static int Cmp(string a, string b) => VersionCmp.Compare(a, b);") && !rem.Contains("int.Parse(x.Value)"));
		Ok("Plain/Short: version and version+7-char commit", VersionCmp.Plain("0.10.7+5882b30abcdef", "x") == "0.10.7" && VersionCmp.Short("0.10.7+5882b30abcdef", "x") == "0.10.7+5882b30"
			&& VersionCmp.Plain(null, "0.10.7") == "0.10.7" && VersionCmp.Short("0.10.7", "x") == "0.10.7" && VersionCmp.Plain("garbage", "0.10.7") == "0.10.7");
		Ok("MainForm.Version comes from the assembly (no hand-written const)", !mf.Contains("internal const string Version") && mf.Contains("VersionCmp.Plain(InfoVersion(), \"0.10.7\")"));
		Ok("window title and log show version+commit (Build)", mf.Contains("Text = \"راه VPN \" + Build;") && mf.Contains("Log(\"نسخهٔ برنامه: \" + Build);"));
		Ok("csproj version is 0.10.7", csproj.Contains("<Version>0.10.7</Version>"));

		Console.WriteLine("── stable channel: no auto-upgrade onto the 0.11+/0.12/0.13 beta line ──");
		Ok("0.12.0 / 0.13.0 / windows-v0.12.0 / Persian ۰.۱۲.۰ → log only, no banner", new[] { "0.12.0", "0.13.0", "windows-v0.12.0", "۰.۱۲.۰", "0.11.9" }.All(v => UpdatePolicy.For(v, "0.10.7") == UpdatePolicy.Offer.LogOnly));
		Ok("newer stable 0.10.8 → banner", UpdatePolicy.For("0.10.8", "0.10.7") == UpdatePolicy.Offer.Banner);
		Ok("same/older/none → nothing", UpdatePolicy.For("0.10.7", "0.10.7") == UpdatePolicy.Offer.None && UpdatePolicy.For("0.10.6", "0.10.7") == UpdatePolicy.Offer.None && UpdatePolicy.For(null, "0.10.7") == UpdatePolicy.Offer.None);
		Ok("CheckRemote banner gated by UpdatePolicy", mf.Contains("var offer = UpdatePolicy.For(r.Latest, Version);") && !mf.Contains("if (Remote.IsNewer(r.Latest))"));
		Ok("no in-app updater in the stable line", !File.Exists(Path.Combine(root, "src/app/Rah/UpdateClient.cs")) && !File.Exists(Path.Combine(root, "src/app/Rah/UpdatePlan.cs")) && !mf.Contains("UpdateClient"));

		Console.WriteLine("── 3fa4c41cc (idea): real IP measured only after our own leftovers are cleaned ──");
		{
			var order = new System.Collections.Generic.List<string>();
			string r = OwnLeftovers.MeasureAfterCleanup(() => { order.Add("check"); return true; }, () => order.Add("clean"), () => { order.Add("measure"); return Task.FromResult("ip"); }).GetAwaiter().GetResult();
			Ok("leftovers → cleanup first, then measure", r == "ip" && string.Join(",", order) == "check,clean,measure", string.Join(",", order));
			order.Clear();
			OwnLeftovers.MeasureAfterCleanup(() => false, () => order.Add("clean"), () => { order.Add("measure"); return Task.FromResult(1); }).GetAwaiter().GetResult();
			Ok("clean system → no cleanup, just measure", string.Join(",", order) == "measure");
			order.Clear();
			OwnLeftovers.MeasureAfterCleanup<int>(() => throw new Exception("x"), () => { order.Add("clean"); throw new Exception("y"); }, () => { order.Add("measure"); return Task.FromResult(1); }).GetAwaiter().GetResult();
			Ok("unsure → cleanup; cleanup failure never blocks the measurement", string.Join(",", order) == "clean,measure");
		}
		Ok("REPRO ConnectAsync no longer starts the real-IP probe before KillStrays/EnsureClean", !eng.Contains("var beforeTask = Trace.DirectAsync(6000);")
			&& eng.Contains("var beforeTask = OwnLeftovers.MeasureAfterCleanup(() => Leftovers() != null, () => { int k0 = Proc.KillStrays();") && eng.Contains("EnsureClean(log); }, () => Trace.DirectAsync(6000));"));
		{
			int iB = eng.IndexOf("var beforeTask = OwnLeftovers.MeasureAfterCleanup"), iR = eng.IndexOf("active = await RaceAsync(mode, log, ct)");
			Ok("…and before the race (same place as 0.10.6)", iB > 0 && iR > iB);
		}

		Console.WriteLine("── f727f260b: DNS/route cleanup after a force-killed sing-box (0.10.6 8 s stop wait kept) ──");
		Ok("sing-box Ctrl+C wait stays 8 s (0.11.6 had cut it to 3 s)", StopPolicy.SingBoxStopWaitMs == 8000 && eng.Contains("internal bool StopGracefully(int waitMs = StopPolicy.SingBoxStopWaitMs)"));
		Ok("REPRO force-killed sing-box, adapter already gone → cleanup still runs", StopPolicy.NeedsCleanup(false, true, false));
		Ok("nothing was running and no adapter → no cleanup; adapter left → cleanup", !StopPolicy.NeedsCleanup(false, false, false) && StopPolicy.NeedsCleanup(false, false, true) && StopPolicy.NeedsCleanup(true, false, false));
		Ok("StopGracefully reports a kill; Tunnel.Dispose records it", eng.Contains("graceful = p.WaitForExit(") && eng.Contains("bool forced = had && !singBox.StopGracefully(StopPolicy.SingBoxStopWaitMs);") && eng.Contains("if (!StopPolicy.NeedsCleanup(had, forced, TunPresent())) return;"));
		{
			int calls = 0; var sw = Stopwatch.StartNew();
			bool rdy = StopPolicy.WaitReadyAsync(() => ++calls >= 3, 5000, 50, CancellationToken.None).GetAwaiter().GetResult();
			Ok("ready gate returns as soon as system DNS answers", rdy && calls == 3 && sw.ElapsedMilliseconds < 1500, $"{calls} calls, {sw.ElapsedMilliseconds} ms");
			sw.Restart();
			bool never = StopPolicy.WaitReadyAsync(() => false, 600, 100, CancellationToken.None).GetAwaiter().GetResult();
			Ok("ready gate gives up at its cap (race still starts)", !never && sw.ElapsedMilliseconds < 1500, $"{sw.ElapsedMilliseconds} ms");
			Ok("ready gate: exceptions = not ready", !StopPolicy.WaitReadyAsync(() => throw new Exception("x"), 200, 50, CancellationToken.None).GetAwaiter().GetResult());
			using var cts = new CancellationTokenSource(); cts.Cancel();
			Ok("ready gate honours cancel", Throws(() => StopPolicy.WaitReadyAsync(() => false, 5000, 50, cts.Token).GetAwaiter().GetResult()));
			Ok("cap is 10 s", StopPolicy.ReadyAfterForcedStopMs == 10000);
		}
		{
			int iT = mf.IndexOf("if (tunnel != null) await TeardownAsync(quiet: true);"), iR = mf.IndexOf("await ReadyAfterForcedStopAsync(ct);"), iW = mf.IndexOf("await WaitForNetworkAsync(ct, force: false);\n\t\t\tif (!await ConnectOnce(auto, ct))");
			Ok("connect/reconnect waits for system DNS between teardown and the new race (only after a forced stop)", iT > 0 && iR > iT && iW > iR && mf.Contains("if (!lastStopForced) return;"), $"{iT} {iR} {iW}");
		}

		Console.WriteLine("── stable line scope: the 0.11+/0.12 race/recovery subsystem is not here ──");
		{
			string dir = Path.Combine(root, "src/app/Rah");
			var banned = new[] { "LinkHealth", "EngineRecovery", "RaceJudge", "ScanGate", "TunGate", "PoolTune", "TunTeardown" };
			var hits = Directory.GetFiles(dir, "*.cs").SelectMany(f => banned.Where(b => Path.GetFileNameWithoutExtension(f) == b || Regex.IsMatch(File.ReadAllText(f), "\\b" + b + "\\b")).Select(b => Path.GetFileName(f) + ":" + b)).ToList();
			Ok("no LinkHealth/EngineRecovery/RaceJudge/ScanGate/TunGate (nor PoolTune/TunTeardown) in src/app/Rah", hits.Count == 0, string.Join(" ", hits));
			// Quick's cross-thread hazard: 0.10.6 has no Process.Exited handler (engine death is polled by the UI-thread watchdog).
			// If one is ever added, a handler that touches WinForms must marshal with BeginInvoke.
			var exited = Directory.GetFiles(dir, "*.cs").Where(f => File.ReadAllText(f).Contains(".Exited +=")).Select(Path.GetFileName).ToList();
			Ok("no Process.Exited handlers (no cross-thread UI hazard)", exited.Count == 0 && !eng.Contains("EnableRaisingEvents"), string.Join(" ", exited));
			Ok("watchdog stays passive (no auto-reconnect on a stall)", !mf.Contains("AutoReconnect(") && mf.Contains("اتصال دوبارهٔ خودکار انجام نمی‌شود"));
		}

		Console.WriteLine($"passed {pass}, failed {fail}");
		Console.WriteLine(fail == 0 ? "STABLE TEST OK" : $"STABLE TEST FAILED ({fail})");
		return fail == 0 ? 0 : 1;
	}
}
