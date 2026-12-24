using System;
using System.IO;
using System.Linq;

namespace Rah;

/// <summary>
/// 0.12.2-pro-panels: «گزینه‌های حرفه‌ای» switch (pro.txt: pro.enabled=1; default off) → the «پنل‌ها» section (MainForm icon tabs).
/// 0.12.3: moved out of the removed BPB panel code; BPB is gone, so the switch now only shows the «پنل‌ها» section.
/// Also the one-time clean-up of what 0.12.2 saved for BPB (<see cref="CleanLegacyBpb"/>). Pure file IO (tools/protest).
/// </summary>
internal static class ProSwitch
{
	internal const string Title = "گزینه‌های حرفه‌ای";
	internal const string Hint = "بخش «پنل‌ها» (پیش‌فرض: خاموش)";
	internal static string File_(string root) => Path.Combine(root, "pro.txt");
	internal static bool Load(string root)
	{
		try { return File.Exists(File_(root)) && File.ReadAllLines(File_(root)).Any(l => l.Trim() == "pro.enabled=1"); } catch { return false; }
	}
	internal static void Save(string root, bool on)
	{
		try { Directory.CreateDirectory(root); File.WriteAllText(File_(root), "pro.enabled=" + (on ? "1" : "0") + "\n"); } catch { }
	}

	/// <summary>
	/// 0.12.3: mode index saved by an older build → the mode to show. 0.12.2 had «کانفیگ‌های BPB» = 9 (removed); it and anything unknown
	/// (negative, past the list, not a number) → «خودکار». Never throws.
	/// </summary>
	internal const int LegacyBpbMode = 9;
	internal static Mode SavedMode(string saved, int modeCount)
	{
		if (!int.TryParse((saved ?? "").Trim(), out int i)) return Mode.Auto;
		if (i == LegacyBpbMode) return Mode.Auto;
		return i >= 0 && i < modeCount && Enum.IsDefined(typeof(Mode), i) ? (Mode)i : Mode.Auto;
	}

	/// <summary>
	/// 0.12.3: what 0.12.2 saved for BPB, deleted once at start-up (safe on upgrade, never throws): id\bpb (Cloudflare token + e-mail, panel
	/// address / password, saved BPB configs, chosen config, test results, its xray configs), bpb-warp (BPB-Warp-Scanner caches + WARP
	/// registration) and the xray-bpb.json the WireGuard methods wrote under id\&lt;method&gt;. Returns the paths it removed (for one log line).
	/// </summary>
	internal static string[] CleanLegacyBpb(string root)
	{
		var gone = new System.Collections.Generic.List<string>();
		void Dir(string d) { try { if (Directory.Exists(d)) { Directory.Delete(d, true); gone.Add(d); } } catch { } }
		Dir(Path.Combine(root, "id", "bpb"));
		Dir(Path.Combine(root, "bpb-warp"));
		try
		{
			var id = Path.Combine(root, "id");
			if (Directory.Exists(id))
				foreach (var d in Directory.GetDirectories(id))
				{
					var f = Path.Combine(d, "xray-bpb.json");
					try { if (File.Exists(f)) { File.Delete(f); gone.Add(f); } } catch { }
				}
		}
		catch { }
		return gone.ToArray();
	}
}
