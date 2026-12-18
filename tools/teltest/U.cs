// 0.11.6 in-app update tests (UpdatePlan.cs): versions, release list, newest Windows release, asset by CPU, sha256 sources, verify,
// zip layout (incl. zip-slip), PE machine, helper swap with backup/rollback (real cmd.exe run on Windows), next-start result → E605.
// Mutants: tools/teltest/mutants.txt (src "upd").
using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Text; using Rah;
static partial class P
{
	const string Fixture = @"[
 {""tag_name"":""android-v0.12.0"",""draft"":false,""prerelease"":false,""body"":""a"",""assets"":[{""name"":""RahVPN-0.12.0-arm64-v8a.apk"",""size"":10,""browser_download_url"":""https://x/a.apk"",""digest"":""sha256:" + H1 + @"""}]},
 {""tag_name"":""windows-v0.13.0"",""draft"":true,""prerelease"":false,""assets"":[]},
 {""tag_name"":""windows-v0.12.5"",""draft"":false,""prerelease"":true,""assets"":[]},
 {""tag_name"":""windows-v0.11.10"",""draft"":false,""prerelease"":false,""body"":""## \u062a\u063a\u06cc\u06cc\u0631\u0627\u062a\r\n- fix \""E301\""\n"",""html_url"":""https://github.com/r/releases/tag/windows-v0.11.10"",
   ""assets"":[{""name"":""RahVPN-0.11.10-Windows-x64.zip"",""size"":53629459,""browser_download_url"":""https://github.com/r/x64.zip"",""digest"":""sha256:" + H1 + @"""},
             {""name"":""RahVPN-0.11.10-Windows-arm64.zip"",""size"":50426383,""browser_download_url"":""https://github.com/r/arm64.zip"",""digest"":null},
             {""name"":""RahVPN-0.11.10-Windows.zip"",""size"":101555935,""browser_download_url"":""https://github.com/r/u.zip"",""digest"":""sha256:" + H2 + @"""},
             {""name"":""SHA256SUMS-Windows.txt"",""size"":286,""browser_download_url"":""https://github.com/r/sums.txt""}]},
 {""tag_name"":""windows-v0.11.9"",""draft"":false,""prerelease"":false,""assets"":[{""name"":""RahVPN-0.11.9-Windows-x64.zip"",""size"":1,""browser_download_url"":""https://x/9.zip""}]},
 {""tag_name"":""linux-v0.12.0"",""draft"":false,""prerelease"":false,""assets"":[]}
]";
	const string H1 = "451b0f5c6c960f9a56262ba8ef4e3b0ddddcbbcb664fdca2908eda790e4ab46c", H2 = "dea232a3aa4f8b6e2b1436de39a4a140c7c35690e4251b943d6f24b842558852";

	static partial void More()
	{
		// versions (0.11.10 > 0.11.9 — a string compare would get this wrong)
		Check("upd version compare", UpdatePlan.Compare("0.11.10", "0.11.9") > 0 && UpdatePlan.Compare("v0.11.6", "0.11.6+abc") == 0 && UpdatePlan.Compare("0.11.6w", "0.11.6") == 0 && UpdatePlan.Compare("0.12", "0.11.99") > 0);
		Check("upd version junk", UpdatePlan.Parse("0.11.x") == null && UpdatePlan.Parse("۰.۱۱.۷") == null && UpdatePlan.Parse("") == null && UpdatePlan.Parse("1") == null);

		// release list
		var rel = UpdatePlan.ParseReleases(Fixture);
		Check("upd parse releases", rel.Count == 6 && rel[3].Assets.Count == 4 && rel[3].Assets[0].Sha256 == H1 && rel[3].Assets[1].Sha256 == null && rel[3].Assets[0].Size == 53629459, rel.Count.ToString());
		Check("upd parse body escapes", rel[3].Body.StartsWith("## تغییرات") && rel[3].Body.Contains("fix \"E301\""), rel[3].Body);
		var r = UpdatePlan.Newest(rel, UpdatePlan.WindowsTagPrefix, "0.11.6");
		Check("upd newest windows (skips draft, prerelease, android, linux)", r?.Tag == "windows-v0.11.10" && r.Version == "0.11.10", r?.Tag);
		Check("upd nothing newer", UpdatePlan.Newest(rel, UpdatePlan.WindowsTagPrefix, "0.11.10") == null && UpdatePlan.Newest(rel, UpdatePlan.WindowsTagPrefix, "0.12.0") == null);
		Check("upd newest not first", UpdatePlan.Newest(UpdatePlan.ParseReleases(Fixture.Replace("windows-v0.11.9", "windows-v0.11.11")), UpdatePlan.WindowsTagPrefix, "0.11.6")?.Version == "0.11.11");
		Check("upd bad json", UpdatePlan.ParseReleases("{\"message\":\"API rate limit\"}").Count == 0 && UpdatePlan.ParseReleases("[{").Count == 0);

		// asset by CPU
		var px = UpdatePlan.PickWindows(r, "x64");
		Check("upd x64 picks x64 zip", px?.Asset.Name == "RahVPN-0.11.10-Windows-x64.zip" && !px.Universal && px.Arch == "x64", px?.Asset.Name);
		var pa = UpdatePlan.PickWindows(r, "arm64");
		Check("upd arm64 picks arm64 zip", pa?.Asset.Name == "RahVPN-0.11.10-Windows-arm64.zip" && pa.Arch == "arm64", pa?.Asset.Name);
		var noX64 = new UpdatePlan.Release { Version = "0.11.10", Assets = r.Assets.Where(a => !a.Name.EndsWith("-x64.zip")).ToList() };
		var pu = UpdatePlan.PickWindows(noX64, "x64");
		Check("upd x64 falls back to universal", pu?.Asset.Name == "RahVPN-0.11.10-Windows.zip" && pu.Universal && pu.Arch == "x64", pu?.Asset.Name);
		Check("upd x64 never takes arm64", UpdatePlan.PickWindows(new UpdatePlan.Release { Version = "0.11.10", Assets = r.Assets.Where(a => a.Name.EndsWith("-arm64.zip")).ToList() }, "x64") == null);
		var noArm = new UpdatePlan.Release { Version = "0.11.10", Assets = r.Assets.Where(a => !a.Name.EndsWith("-arm64.zip")).ToList() };
		Check("upd arm64 falls back to x64", UpdatePlan.PickWindows(noArm, "arm64")?.Asset.Name == "RahVPN-0.11.10-Windows-x64.zip");
		var uniArm = UpdatePlan.PickWindows(new UpdatePlan.Release { Version = "0.11.10", Assets = r.Assets.Where(a => a.Name.EndsWith("-Windows.zip")).ToList() }, "arm64");
		Check("upd arm64 universal uses arm64 folder", uniArm != null && uniArm.Universal && uniArm.Arch == "arm64");
		Check("upd x86 has no build (E602)", UpdatePlan.PickWindows(r, "x86") == null && UpdatePlan.PickWindows(r, null) == null);

		// sha256 sources
		string sums = H1 + "  RahVPN-0.11.10-Windows-x64.zip\n" + H2 + " *RahVPN-0.11.10-Windows.zip\n";
		Check("upd sums parse", UpdatePlan.FromSums(sums, "RahVPN-0.11.10-Windows-x64.zip") == H1 && UpdatePlan.FromSums(sums, "RahVPN-0.11.10-Windows.zip") == H2 && UpdatePlan.FromSums(sums, "RahVPN-0.11.10-Windows-arm64.zip") == null);
		Check("upd sha both agree", UpdatePlan.ExpectedSha(H1, H1, out var p1) == H1 && p1 == null);
		Check("upd sha disagree → E604", UpdatePlan.ExpectedSha(H1, H2, out var p2) == null && p2 != null);
		Check("upd sha one source", UpdatePlan.ExpectedSha(null, H2, out _) == H2 && UpdatePlan.ExpectedSha(H1.ToUpperInvariant(), null, out _) == H1);
		Check("upd sha none → refuse", UpdatePlan.ExpectedSha(null, null, out var p3) == null && p3 != null);
		Check("upd verify ok", UpdatePlan.Verify(H1, 100, H1, 100) == null && UpdatePlan.Verify(H1.ToUpperInvariant(), 100, H1, 0) == null);
		Check("upd verify sha mismatch", UpdatePlan.Verify(H2, 100, H1, 100) != null);
		Check("upd verify size mismatch", UpdatePlan.Verify(H1, 99, H1, 100) != null);
		Check("upd verify needs hash", UpdatePlan.Verify(H1, 100, null, 100) != null);

		// zip layout
		var arch = new[] { "RahVPN-0.11.10/", "RahVPN-0.11.10/VPN-Engine-v8.exe", "RahVPN-0.11.10/engines/sing-box.exe" };
		Check("upd zip root", UpdatePlan.AppRoot(arch, false, "x64") == "RahVPN-0.11.10/");
		Check("upd zip root flat", UpdatePlan.AppRoot(new[] { "VPN-Engine-v8.exe", "engines/aether.exe" }, false, "x64") == "");
		var uni = new[] { "RahVPN-0.11.10-test-universal/RahVPN.cmd", "RahVPN-0.11.10-test-universal/x64/VPN-Engine-v8.exe", "RahVPN-0.11.10-test-universal/arm64/VPN-Engine-v8.exe" };
		Check("upd zip universal x64", UpdatePlan.AppRoot(uni, true, "x64") == "RahVPN-0.11.10-test-universal/x64/");
		Check("upd zip universal arm64", UpdatePlan.AppRoot(uni, true, "arm64") == "RahVPN-0.11.10-test-universal/arm64/");
		Check("upd zip slip refused", UpdatePlan.AppRoot(arch.Concat(new[] { "RahVPN-0.11.10/../../evil.exe" }), false, "x64") == null
			&& UpdatePlan.AppRoot(arch.Concat(new[] { "C:/Windows/evil.dll" }), false, "x64") == null && UpdatePlan.AppRoot(arch.Concat(new[] { "/etc/x" }), false, "x64") == null);
		Check("upd zip without app refused", UpdatePlan.AppRoot(new[] { "x/readme.txt" }, false, "x64") == null && UpdatePlan.AppRoot(new[] { "a/b/c/VPN-Engine-v8.exe" }, false, "x64") == null);
		Check("upd zip universal without arch folder", UpdatePlan.AppRoot(arch, true, "arm64") == null);

		// PE machine
		Check("upd pe x64", UpdatePlan.PeMachine(Pe(0x8664)) == UpdatePlan.MachineX64 && UpdatePlan.PeMachine(Pe(0xAA64)) == UpdatePlan.MachineArm64);
		var noSig = Pe(0x8664); noSig[0x81] = (byte)'X'; Check("upd pe needs PE signature", UpdatePlan.PeMachine(noSig) == 0);
		Check("upd pe junk", UpdatePlan.PeMachine(new byte[200]) == 0 && UpdatePlan.PeMachine(null) == 0 && UpdatePlan.PeMachine(Encoding.ASCII.GetBytes("MZ")) == 0);
		Check("upd pe runs on x64", UpdatePlan.Runs(UpdatePlan.MachineX64, "x64") && !UpdatePlan.Runs(UpdatePlan.MachineArm64, "x64"));
		Check("upd pe runs on arm64", UpdatePlan.Runs(UpdatePlan.MachineArm64, "arm64") && UpdatePlan.Runs(UpdatePlan.MachineX64, "arm64") && !UpdatePlan.Runs(0, "arm64"));
		string self = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
		if (File.Exists(self)) Check("upd pe real cmd.exe", UpdatePlan.PeMachine(File.ReadAllBytes(self).Take(4096).ToArray()) != 0);

		// next start → E605
		Check("upd result ok", UpdatePlan.ResultProblem("ok 0.11.10\r\n", "0.11.10") == null && UpdatePlan.ResultProblem("", "0.11.6") == null && UpdatePlan.ResultProblem(null, "0.11.6") == null);
		Check("upd result fail → E605", UpdatePlan.ResultProblem("fail copy", "0.11.6") != null);
		Check("upd result old version still running → E605", UpdatePlan.ResultProblem("ok 0.11.10", "0.11.6") != null);
		Check("upd changelog trimmed", UpdatePlan.Changelog(string.Join("\n", Enumerable.Range(1, 40).Select(i => "line " + i))).Split('\n').Length == 12 && UpdatePlan.Changelog(null) == "");

		// helper script text
		string hs = UpdatePlan.HelperScript(4242, @"C:\Apps\RahVPN", @"C:\u\new", @"C:\u\backup", @"C:\u\result.txt", "0.11.10");
		Check("upd helper waits for the app", hs.Contains("PID eq 4242") && hs.Contains("goto wait"));
		Check("upd helper backs up first", hs.IndexOf("\"C:\\u\\backup\" /MIR") > 0 && hs.IndexOf("\"C:\\u\\backup\" /MIR") < hs.IndexOf("\"C:\\u\\new\" \"C:\\Apps\\RahVPN\""));
		Check("upd helper keeps user files (no /MIR into app dir)", hs.Contains("xcopy \"C:\\u\\new\" \"C:\\Apps\\RahVPN\" /E ") && !hs.Contains("\"C:\\u\\new\" \"C:\\Apps\\RahVPN\" /MIR"));
		// REPRO (CI 50318507778 net8, 50329743097 net48): robocopy (even with /IS /IT) sometimes skips a same-size same-stamp file whose
		// content differs → the update copy and the rollback force every file with xcopy /Y (no date/size check, i.e. no /D)
		Check("upd helper copies every file (xcopy /Y, not robocopy)", hs.Contains("xcopy \"C:\\u\\new\" \"C:\\Apps\\RahVPN\" /E /I /Y ") && !hs.Contains("robocopy \"C:\\u\\new\"") && !hs.Contains("/D "));
		Check("upd helper copy retried then rollback", hs.Contains("if %t% geq 10 goto rollback") && hs.IndexOf(":copy") < hs.IndexOf("goto copy"));
		Check("upd helper rollback forces every file", hs.IndexOf("xcopy \"C:\\u\\backup\" \"C:\\Apps\\RahVPN\" /E /I /Y ") > hs.IndexOf(":rollback"));
		Check("upd helper rolls back", hs.Contains(":rollback") && hs.Contains("\"C:\\u\\backup\" \"C:\\Apps\\RahVPN\" /MIR"));
		// REPRO: Newest() accepts any tag whose part before + / - parses; that suffix must not reach cmd (injection / broken result → false E605)
		string evil = UpdatePlan.HelperScript(4242, @"C:\Apps\RahVPN", @"C:\u\new", @"C:\u\backup", @"C:\u\result.txt", @"0.11.10-x&echo pwned>C:\u\p.txt)");
		Check("upd helper only canonical version in script", evil.Contains("(echo ok 0.11.10)> ") && !evil.Contains("pwned") && !evil.Contains("&echo"));
		bool threw = false; try { UpdatePlan.HelperScript(1, "a", "b", "c", "d", "x&calc"); } catch (ArgumentException) { threw = true; }
		Check("upd helper refuses unparsable version", threw);

		// real run of the helper (Windows only: CI runner / PC)
		// tools/telmutants.ps1 sets RAH_TELMUT_KIND: a telemetry mutant never touches UpdatePlan (no real helper runs), an update mutant
		// skips only the 12 repeats (CI 50342719454: ~50 s per mutant × 63 mutants hit the 25 min step limit)
		if (Environment.GetEnvironmentVariable("RAH_TELMUT_KIND") == "tel") Console.WriteLine("skip upd helper run (telemetry mutant)");
		else if (Environment.OSVersion.Platform == PlatformID.Win32NT) HelperRun(); else Console.WriteLine("skip upd helper run (not Windows)");
	}

	static byte[] Pe(ushort machine)
	{
		var b = new byte[0x100]; b[0] = (byte)'M'; b[1] = (byte)'Z'; BitConverter.GetBytes(0x80).CopyTo(b, 0x3C);
		b[0x80] = (byte)'P'; b[0x81] = (byte)'E'; BitConverter.GetBytes(machine).CopyTo(b, 0x84); return b;
	}

	static void HelperRun()
	{
		string root = Path.Combine(Path.GetTempPath(), "rah-upd-" + Guid.NewGuid().ToString("N").Substring(0, 8));
		string whoami = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "whoami.exe");
		try
		{
			// success: new files land, the user's extra file stays, the backup holds the old app, result "ok 9.9.9"
			string app = Dir(root, "app"), nw = Dir(root, "new"), bk = Path.Combine(root, "backup"), res = Path.Combine(root, "result.txt");
			File.Copy(whoami, Path.Combine(app, UpdatePlan.ExeName)); File.WriteAllText(Path.Combine(app, "old.txt"), "old"); File.WriteAllText(Path.Combine(app, "split.txt"), "user");
			File.Copy(whoami, Path.Combine(nw, UpdatePlan.ExeName)); Directory.CreateDirectory(Path.Combine(nw, "engines")); File.WriteAllText(Path.Combine(nw, "engines", "x.txt"), "new"); File.WriteAllText(Path.Combine(nw, "old.txt"), "new");
			// REPRO: same size and the same time stamp as the installed file (what robocopy calls "same") — content still differs
			var stamp = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc); File.SetLastWriteTimeUtc(Path.Combine(app, "old.txt"), stamp); File.SetLastWriteTimeUtc(Path.Combine(nw, "old.txt"), stamp);
			int rc = RunHelper(UpdatePlan.HelperScript(WaitPid(), app, nw, bk, res, "9.9.9"), root);
			string got = File.Exists(res) ? File.ReadAllText(res).Trim() : "(none)";
			// REPRO repeat: robocopy skipped the same-stamp old.txt in ~1 of 15 runs on the CI runner; 12 more fresh runs of the success path
			int bad = 0; string firstBad = null;
			int reps = Environment.GetEnvironmentVariable("RAH_TELMUT_KIND") == "upd" ? 0 : 12;
			for (int i = 0; i < reps; i++)
			{
				string a2 = Dir(root, "r" + i + "a"), n2 = Dir(root, "r" + i + "n"), r2 = Path.Combine(root, "r" + i + ".txt");
				File.Copy(whoami, Path.Combine(a2, UpdatePlan.ExeName)); File.WriteAllText(Path.Combine(a2, "old.txt"), "old");
				File.Copy(whoami, Path.Combine(n2, UpdatePlan.ExeName)); File.WriteAllText(Path.Combine(n2, "old.txt"), "new");
				File.SetLastWriteTimeUtc(Path.Combine(a2, "old.txt"), stamp); File.SetLastWriteTimeUtc(Path.Combine(n2, "old.txt"), stamp);
				int rc2 = RunHelper(UpdatePlan.HelperScript(WaitPid(), a2, n2, Path.Combine(root, "r" + i + "b"), r2, "9.9.9"), root);
				if (rc2 != 0 || File.ReadAllText(Path.Combine(a2, "old.txt")) != "new") { bad++; firstBad ??= Diag(a2, n2); }
			}
			Check("upd helper run new files, 12 repeats", bad == 0, $"{bad}/{reps} left old content: {firstBad}");
			Check("upd helper run ok", rc == 0 && got == "ok 9.9.9", $"rc {rc} result «{got}»");
			Check("upd helper run new files", File.Exists(Path.Combine(app, "engines", "x.txt")) && File.ReadAllText(Path.Combine(app, "old.txt")) == "new", Diag(app, nw));
			Check("upd helper run user file kept", File.Exists(Path.Combine(app, "split.txt")));
			Check("upd helper run backup", File.Exists(Path.Combine(bk, "old.txt")) && File.ReadAllText(Path.Combine(bk, "old.txt")) == "old");
			Check("upd helper result → no E605", UpdatePlan.ResultProblem(got, "9.9.9") == null);

			// failure: the new folder is gone → rollback restores the old app, result "fail copy"
			string app2 = Dir(root, "app2"), bk2 = Path.Combine(root, "backup2"), res2 = Path.Combine(root, "result2.txt");
			File.Copy(whoami, Path.Combine(app2, UpdatePlan.ExeName)); File.WriteAllText(Path.Combine(app2, "old.txt"), "old");
			rc = RunHelper(UpdatePlan.HelperScript(WaitPid(), app2, Path.Combine(root, "missing"), bk2, res2, "9.9.9"), root);
			got = File.Exists(res2) ? File.ReadAllText(res2).Trim() : "(none)";
			Check("upd helper run failure rolls back", rc != 0 && got == "fail copy" && File.ReadAllText(Path.Combine(app2, "old.txt")) == "old" && File.Exists(Path.Combine(app2, UpdatePlan.ExeName)), $"rc {rc} result «{got}»");
			Check("upd helper failure → E605", UpdatePlan.ResultProblem(got, "0.11.6") != null);

			// REPRO on real cmd.exe: a tag suffix with & and ) must neither run a command nor break the result line
			string app3 = Dir(root, "app3"), nw3 = Dir(root, "new3"), bk3 = Path.Combine(root, "backup3"), res3 = Path.Combine(root, "result3.txt"), pw = Path.Combine(root, "pw.txt");
			File.Copy(whoami, Path.Combine(app3, UpdatePlan.ExeName)); File.Copy(whoami, Path.Combine(nw3, UpdatePlan.ExeName));
			rc = RunHelper(UpdatePlan.HelperScript(WaitPid(), app3, nw3, bk3, res3, "9.9.9-a&echo pwned>\"" + pw + "\")"), root);
			got = File.Exists(res3) ? File.ReadAllText(res3).Trim() : "(none)";
			Check("upd helper run odd tag: no command, result ok", rc == 0 && got == "ok 9.9.9" && !File.Exists(pw), $"rc {rc} result «{got}» pw {File.Exists(pw)}");
		}
		catch (Exception e) { Check("upd helper run", false, e.ToString()); }
		finally { try { Directory.Delete(root, true); } catch { } }
	}
	static string Diag(string app, string nw)
	{
		string one(string d) => string.Join("; ", Directory.GetFiles(d, "*", SearchOption.AllDirectories).Select(f => f.Substring(d.Length) + "=" + new FileInfo(f).Length + (f.EndsWith(".txt") ? "«" + File.ReadAllText(f) + "»" : "")));
		try { return "app[" + one(app) + "] new[" + one(nw) + "]"; } catch (Exception e) { return "diag " + e.Message; }
	}
	static string Dir(string root, string n) { var d = Path.Combine(root, n); Directory.CreateDirectory(d); return d; }
	/// <summary>A process that ends after ~2 s, standing in for the exiting app.</summary>
	static int WaitPid() => Process.Start(new ProcessStartInfo("ping", "-n 3 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }).Id;
	static int RunHelper(string script, string root)
	{
		string f = Path.Combine(root, "helper-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".cmd");
		File.WriteAllText(f, script, Encoding.ASCII);
		var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + f + "\"") { UseShellExecute = false, CreateNoWindow = true });
		if (!p.WaitForExit(90_000)) { try { p.Kill(); } catch { } return -1; }
		return p.ExitCode;
	}
}
