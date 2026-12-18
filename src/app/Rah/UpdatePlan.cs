using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Rah;

/// <summary>
/// 0.11.7: in-app update, pure logic only (no IO/UI) so tools/teltest tests it on net8 and net48 (mutants src key "upd").
/// Source: GitHub releases of godplayerat-debug/RahVPN (the list, not releases/latest, which mixes platforms). Windows tags are
/// windows-vX.Y.Z; draft/prerelease are skipped. Assets: RahVPN-X-Windows-x64.zip, -Windows-arm64.zip, -Windows.zip (universal,
/// x64/ + arm64/ folders). Each asset must carry a sha256 (GitHub "digest" and/or SHA256SUMS-Windows.txt; both present and
/// different = E604). The app (and the helper that swaps files) lives in UpdateClient.cs.
/// </summary>
internal static class UpdatePlan
{
	internal const string ExeName = "VPN-Engine-v8.exe";
	internal const string WindowsTagPrefix = "windows-v";
	internal const long MaxZipBytes = 400L * 1024 * 1024;

	internal sealed class Asset { internal string Name, Url, Sha256; internal long Size; }
	internal sealed class Release { internal string Tag, Version, Body, HtmlUrl; internal bool Draft, Prerelease; internal List<Asset> Assets = new(); }

	/// <summary>What to download: the release, the asset and whether it is the universal zip (then the app is in its arch folder).</summary>
	internal sealed class Pick { internal Release Release; internal Asset Asset; internal bool Universal; internal string Arch; }

	// ───── versions ─────
	/// <summary>The numeric part Parse reads ("v0.11.8-rc&amp;x" → "0.11.8"); null for null/empty.</summary>
	static string Core(string v)
	{
		if (string.IsNullOrEmpty(v)) return null;
		v = v.Trim(); if (v.StartsWith("v") || v.StartsWith("V")) v = v.Substring(1);
		int cut = v.IndexOfAny(new[] { '+', '-', ' ' }); if (cut >= 0) v = v.Substring(0, cut);
		if (v.Length > 0 && (v[v.Length - 1] == 'w' || v[v.Length - 1] == 'a')) v = v.Substring(0, v.Length - 1);
		return v;
	}

	/// <summary>Canonical version (digits and dots only) for text that goes into the helper .cmd; null when Parse rejects it.</summary>
	internal static string Canonical(string v) => Parse(v) == null ? null : Core(v);

	/// <summary>"0.11.7", "v0.11.7", "0.11.7+abc", "0.11.7w" → [0,11,7,0]; anything else → null.</summary>
	internal static int[] Parse(string v)
	{
		v = Core(v); if (v == null) return null;
		var p = v.Split('.'); if (p.Length < 2 || p.Length > 4) return null;
		var r = new int[4];
		for (int i = 0; i < p.Length; i++)
		{
			if (p[i].Length == 0 || p[i].Length > 6 || !p[i].All(c => c >= '0' && c <= '9')) return null;
			r[i] = int.Parse(p[i], CultureInfo.InvariantCulture);
		}
		return r;
	}

	internal static int Compare(string a, string b)
	{
		var x = Parse(a) ?? new int[4]; var y = Parse(b) ?? new int[4];
		for (int i = 0; i < 4; i++) if (x[i] != y[i]) return x[i].CompareTo(y[i]);
		return 0;
	}

	// ───── release list ─────
	internal static List<Release> ParseReleases(string json)
	{
		var list = new List<Release>();
		if (!(UpdJson.Parse(json) is List<object> arr)) return list;
		foreach (var o in arr.OfType<Dictionary<string, object>>())
		{
			var r = new Release { Tag = UpdJson.Str(o, "tag_name"), Body = UpdJson.Str(o, "body"), HtmlUrl = UpdJson.Str(o, "html_url"), Draft = UpdJson.Bool(o, "draft"), Prerelease = UpdJson.Bool(o, "prerelease") };
			if (o.TryGetValue("assets", out var a) && a is List<object> al)
				foreach (var x in al.OfType<Dictionary<string, object>>())
				{
					string dg = UpdJson.Str(x, "digest");
					r.Assets.Add(new Asset
					{
						Name = UpdJson.Str(x, "name"), Url = UpdJson.Str(x, "browser_download_url"), Size = (long)UpdJson.Num(x, "size"),
						Sha256 = dg != null && dg.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && IsSha256(dg.Substring(7)) ? dg.Substring(7).ToLowerInvariant() : null,
					});
				}
			list.Add(r);
		}
		return list;
	}

	/// <summary>Newest published release with this tag prefix that is newer than <paramref name="current"/>; null when none.</summary>
	internal static Release Newest(IEnumerable<Release> releases, string tagPrefix, string current)
	{
		Release best = null;
		foreach (var r in releases)
		{
			if (r.Draft || r.Prerelease || r.Tag == null || !r.Tag.StartsWith(tagPrefix, StringComparison.Ordinal)) continue;
			string v = r.Tag.Substring(tagPrefix.Length);
			if (Parse(v) == null || Compare(v, current) <= 0) continue;
			r.Version = v;
			if (best == null || Compare(v, best.Version) > 0) best = r;
		}
		return best;
	}

	// ───── asset choice by CPU ─────
	/// <summary>
	/// OS architecture → asset names in order. The x64 app runs on ARM64 Windows (emulation), so arm64 falls back to x64 and then
	/// the universal zip; x64 takes x64, then universal. There is no x86 build (app is x64): x86 → nothing (E602).
	/// </summary>
	internal static string[] WindowsOrder(string version, string osArch)
	{
		string b = "RahVPN-" + version + "-Windows";
		switch ((osArch ?? "").ToLowerInvariant())
		{
			case "arm64": return new[] { b + "-arm64.zip", b + "-x64.zip", b + ".zip" };
			case "x64": case "amd64": return new[] { b + "-x64.zip", b + ".zip" };
			default: return new string[0];
		}
	}

	/// <summary>Asset for this machine or null (→ E602). Universal = the -Windows.zip with x64/ and arm64/ folders.</summary>
	internal static Pick PickWindows(Release r, string osArch)
	{
		if (r == null) return null;
		foreach (var name in WindowsOrder(r.Version, osArch))
		{
			var a = r.Assets.FirstOrDefault(x => x.Name == name && !string.IsNullOrEmpty(x.Url));
			if (a == null) continue;
			bool uni = name.EndsWith("-Windows.zip", StringComparison.Ordinal);
			string arch = uni ? (osArch == "arm64" ? "arm64" : "x64") : (name.EndsWith("-arm64.zip", StringComparison.Ordinal) ? "arm64" : "x64");
			return new Pick { Release = r, Asset = a, Universal = uni, Arch = arch };
		}
		return null;
	}

	/// <summary>Name of the SHA256SUMS file asset of a release (Windows), or null.</summary>
	internal static Asset SumsAsset(Release r, string platform) => r?.Assets.FirstOrDefault(a => a.Name == "SHA256SUMS-" + platform + ".txt");

	/// <summary>sha256 for <paramref name="file"/> from a SHA256SUMS text ("hash  name" or "hash *name"); null when missing.</summary>
	internal static string FromSums(string sums, string file)
	{
		if (string.IsNullOrEmpty(sums)) return null;
		foreach (var raw in sums.Split('\n'))
		{
			var l = raw.Trim(); int sp = l.IndexOf(' '); if (sp != 64) continue;
			string h = l.Substring(0, 64), n = l.Substring(sp).Trim().TrimStart('*');
			if (n == file && IsSha256(h)) return h.ToLowerInvariant();
		}
		return null;
	}

	/// <summary>The hash the download must have. Both sources present and different → null with reason (E604); none → null.</summary>
	internal static string ExpectedSha(string digest, string sums, out string problem)
	{
		problem = null;
		if (digest != null && sums != null && !string.Equals(digest, sums, StringComparison.OrdinalIgnoreCase)) { problem = "digest != SHA256SUMS"; return null; }
		var h = digest ?? sums;
		if (h == null) problem = "no sha256 published";
		return h?.ToLowerInvariant();
	}

	/// <summary>null when the download is the published file, else what is wrong (→ E604).</summary>
	internal static string Verify(string actualSha, long actualSize, string expectedSha, long expectedSize)
	{
		if (expectedSha == null) return "no sha256 to check";
		if (expectedSize > 0 && actualSize != expectedSize) return "size " + actualSize + " != " + expectedSize;
		if (!string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase)) return "sha256 mismatch";
		return null;
	}

	internal static bool IsSha256(string h) => h != null && h.Length == 64 && h.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'));

	// ───── zip layout ─────
	/// <summary>
	/// Folder inside the zip that holds the app (ends with '/', may be ""), or null when the zip is not a RahVPN build for this
	/// arch or has an unsafe entry (absolute path, "..", drive letter) → E604. Arch zips: "RahVPN-X/VPN-Engine-v8.exe";
	/// universal: "RahVPN-X-universal/{x64|arm64}/VPN-Engine-v8.exe".
	/// </summary>
	internal static string AppRoot(IEnumerable<string> entries, bool universal, string arch)
	{
		var list = entries.Select(e => (e ?? "").Replace('\\', '/')).ToList();
		foreach (var e in list)
			if (e.StartsWith("/") || e.Contains(":") || e.Split('/').Any(s => s == "..")) return null;
		var exes = list.Where(e => e == ExeName || e.EndsWith("/" + ExeName, StringComparison.Ordinal)).ToList();
		foreach (var e in exes.OrderBy(e => e.Count(c => c == '/')))
		{
			string dir = e.Substring(0, e.Length - ExeName.Length);
			var parts = dir.TrimEnd('/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
			if (universal) { if (parts.Length >= 1 && parts[parts.Length - 1] == arch) return dir; }
			else if (parts.Length <= 1) return dir;
		}
		return null;
	}

	// ───── PE header ─────
	internal const ushort MachineX86 = 0x014c, MachineX64 = 0x8664, MachineArm64 = 0xAA64;

	/// <summary>Machine field of a PE file header, or 0 when it is not a PE file.</summary>
	internal static ushort PeMachine(byte[] head)
	{
		if (head == null || head.Length < 0x40 || head[0] != 'M' || head[1] != 'Z') return 0;
		int pe = BitConverter.ToInt32(head, 0x3C);
		if (pe < 0x40 || pe + 6 > head.Length || head[pe] != 'P' || head[pe + 1] != 'E' || head[pe + 2] != 0 || head[pe + 3] != 0) return 0;
		return BitConverter.ToUInt16(head, pe + 4);
	}

	/// <summary>Can Windows on <paramref name="osArch"/> run this machine type? (ARM64 runs x64 and x86 by emulation; x64 runs x86.)</summary>
	internal static bool Runs(ushort machine, string osArch)
	{
		switch (osArch)
		{
			case "x64": return machine == MachineX64 || machine == MachineX86;
			case "arm64": return machine == MachineArm64 || machine == MachineX64 || machine == MachineX86;
			default: return false;
		}
	}

	// ───── helper (swap with backup/rollback) ─────
	/// <summary>
	/// The .cmd that replaces the app after it exits: waits for our PID (max ~120 s), copies the app folder to a backup, copies the
	/// new files over it (xcopy /E /Y, every file forced, no mirror; settings and logs live in %LOCALAPPDATA%, untouched), checks the new exe exists, and starts
	/// it. On any failure it restores the backup, starts the old version and writes "fail …". Result file: "ok VERSION" / "fail STEP".
	/// Started from the elevated app, it inherits elevation, and so does the relaunched app.
	/// </summary>
	internal static string HelperScript(int pid, string appDir, string newDir, string backupDir, string resultFile, string version)
	{
		string q(string s) => "\"" + s.TrimEnd('\\') + "\"";
		// the tag suffix after + or - is not checked by Parse and may hold cmd metacharacters (& | > ) %): only digits and dots go in
		string ver = Canonical(version) ?? throw new ArgumentException("bad version for helper");
		var b = new StringBuilder();
		b.Append("@echo off\r\nsetlocal\r\n");
		b.Append("set /a n=0\r\n");
		b.Append(":wait\r\n");
		b.Append("tasklist /FI \"PID eq " + pid + "\" /NH | find \" " + pid + " \" >nul\r\n");
		b.Append("if errorlevel 1 goto gone\r\n");
		b.Append("set /a n+=1\r\nif %n% geq 120 ((echo fail wait)> " + q(resultFile) + " & exit /b 1)\r\n");
		b.Append("ping -n 2 127.0.0.1 >nul\r\ngoto wait\r\n");
		b.Append(":gone\r\n");
		b.Append("ping -n 2 127.0.0.1 >nul\r\n");
		b.Append("robocopy " + q(appDir) + " " + q(backupDir) + " /MIR /R:3 /W:1 /NFL /NDL /NJH /NJS /NP >nul\r\n");
		b.Append("if errorlevel 8 ((echo fail backup)> " + q(resultFile) + " & start \"\" " + q(appDir + "\\" + ExeName) + " & exit /b 1)\r\n");
		// The new files are copied with xcopy /Y, which overwrites every file unconditionally. robocopy decides by size + time stamp and,
		// even with /IS /IT, sometimes skipped a same-size same-stamp file whose content differs (CI 50318507778, 50329743097 and a
		// diag replica: 1 of 15 runs left old.txt "old", the robocopy log did not even list it). /E keeps the user's own files (no mirror).
		// A locked file (antivirus scan, the old exe still closing) is retried up to 10 times, 1 s apart, then the backup comes back.
		b.Append("if not exist " + q(newDir) + " goto rollback\r\n");
		b.Append("set /a t=0\r\n");
		b.Append(":copy\r\n");
		b.Append("xcopy " + q(newDir) + " " + q(appDir) + " /E /I /Y /H /R /K /Q >nul\r\n");
		b.Append("if not errorlevel 1 goto copied\r\n");
		b.Append("set /a t+=1\r\nif %t% geq 10 goto rollback\r\n");
		b.Append("ping -n 2 127.0.0.1 >nul\r\ngoto copy\r\n");
		b.Append(":copied\r\n");
		b.Append("if not exist " + q(appDir + "\\" + ExeName) + " goto rollback\r\n");
		b.Append("(echo ok " + ver + ")> " + q(resultFile) + "\r\n"); // "(…)>": defensive; " 7>" would be read as handle 7 (".7>" is not)
		b.Append("start \"\" " + q(appDir + "\\" + ExeName) + "\r\nexit /b 0\r\n");
		b.Append(":rollback\r\n");
		// /MIR removes files the failed update added; xcopy /Y then forces every backed-up file back (robocopy may skip "same" ones)
		b.Append("robocopy " + q(backupDir) + " " + q(appDir) + " /MIR /R:10 /W:1 /NFL /NDL /NJH /NJS /NP >nul\r\n");
		b.Append("xcopy " + q(backupDir) + " " + q(appDir) + " /E /I /Y /H /R /K /Q >nul\r\n");
		b.Append("(echo fail copy)> " + q(resultFile) + "\r\n");
		b.Append("start \"\" " + q(appDir + "\\" + ExeName) + "\r\nexit /b 1\r\n");
		return b.ToString();
	}

	/// <summary>
	/// Next start: what the helper left. Returns an E605 detail when the update did not land (helper failed, or it said ok but this
	/// process is not the new version), else null. Unknown/empty file → null.
	/// </summary>
	internal static string ResultProblem(string resultText, string runningVersion)
	{
		var t = (resultText ?? "").Trim();
		if (t.StartsWith("fail", StringComparison.Ordinal)) return "helper " + t;
		if (t.StartsWith("ok ", StringComparison.Ordinal))
		{
			string want = t.Substring(3).Trim();
			return Compare(want, runningVersion) == 0 ? null : "running " + runningVersion + " after update to " + want;
		}
		return null;
	}

	/// <summary>First lines of the release notes for the confirm dialog (max 12 lines / 900 chars).</summary>
	internal static string Changelog(string body)
	{
		if (string.IsNullOrWhiteSpace(body)) return "";
		var lines = body.Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).Take(12);
		var s = string.Join("\n", lines);
		return s.Length > 900 ? s.Substring(0, 900) + "…" : s;
	}
}

/// <summary>Minimal JSON reader (objects → Dictionary, arrays → List, numbers → double); enough for the GitHub releases list on net48.</summary>
internal static class UpdJson
{
	internal static object Parse(string s) { try { int i = 0; var v = Val(s, ref i); return v; } catch { return null; } }
	internal static string Str(Dictionary<string, object> o, string k) => o.TryGetValue(k, out var v) ? v as string : null;
	internal static bool Bool(Dictionary<string, object> o, string k) => o.TryGetValue(k, out var v) && v is bool b && b;
	internal static double Num(Dictionary<string, object> o, string k) => o.TryGetValue(k, out var v) && v is double d ? d : 0;
	static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
	static object Val(string s, ref int i)
	{
		Ws(s, ref i);
		char c = s[i];
		if (c == '{')
		{
			var d = new Dictionary<string, object>(); i++; Ws(s, ref i);
			if (s[i] == '}') { i++; return d; }
			while (true) { Ws(s, ref i); string k = (string)Val(s, ref i); Ws(s, ref i); if (s[i++] != ':') throw new FormatException(); d[k] = Val(s, ref i); Ws(s, ref i); if (s[i] == ',') { i++; continue; } if (s[i++] != '}') throw new FormatException(); return d; }
		}
		if (c == '[')
		{
			var l = new List<object>(); i++; Ws(s, ref i);
			if (s[i] == ']') { i++; return l; }
			while (true) { l.Add(Val(s, ref i)); Ws(s, ref i); if (s[i] == ',') { i++; continue; } if (s[i++] != ']') throw new FormatException(); return l; }
		}
		if (c == '"')
		{
			var b = new StringBuilder(); i++;
			while (s[i] != '"')
			{
				if (s[i] == '\\')
				{
					char e = s[++i];
					switch (e) { case 'n': b.Append('\n'); break; case 'r': b.Append('\r'); break; case 't': b.Append('\t'); break; case 'b': b.Append('\b'); break; case 'f': b.Append('\f'); break;
						case 'u': b.Append((char)Convert.ToInt32(s.Substring(i + 1, 4), 16)); i += 4; break; default: b.Append(e); break; }
					i++;
				}
				else b.Append(s[i++]);
			}
			i++; return b.ToString();
		}
		if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
		if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
		if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
		int st = i; while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
		if (st == i) throw new FormatException();
		return double.Parse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture);
	}
}
