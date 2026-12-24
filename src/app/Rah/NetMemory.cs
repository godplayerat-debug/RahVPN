using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Rah;

/// <summary>
/// 0.12.1: «بهترین روش روی این شبکه» — per network (Wi-Fi SSID on its adapter, or the wired / mobile adapter itself) the methods that connected
/// and passed data there, how often, and when they last failed. Shown on the connect screen when disconnected (UI line <see cref="Text"/>), and
/// tried first by the race (<see cref="FastPath"/>). One small text file per network in %LOCALAPPDATA%\RahVPN\best\&lt;key&gt;.txt:
///   «label=&lt;what the user sees&gt;» then «m|name|title|ok|failsInARow|lastOkUnix|lastFailUnix» per method.
/// Pure (no app state): the app passes the folder and the clock; tools/nettest checks it.
/// </summary>
internal static class NetMemory
{
	internal sealed class Rec
	{
		internal string Name, Title; internal int Ok, FailRow; internal long LastOk, LastFail;
	}
	internal sealed class Book
	{
		internal string Label;
		internal readonly List<Rec> Recs = new List<Rec>();
		internal Rec Find(string name) => Recs.FirstOrDefault(r => r.Name == name);
	}

	/// <summary>A method not seen working here for this long is not «best» any more.</summary>
	internal static readonly TimeSpan MaxAge = TimeSpan.FromDays(14);
	/// <summary>Failures in a row (fast path not connected / data check failed) after which a method stops being «best» until it works again.</summary>
	internal const int MaxFailRow = 2;
	/// <summary>Most methods kept per network.</summary>
	internal const int Keep = 12;

	/// <summary>
	/// File-safe key of a network: the uplink adapter (same key as the scan caches, <see cref="WarpscoutScan.NetKey"/>) plus, for Wi-Fi, a short
	/// hash of the SSID (two Wi-Fi networks on one adapter are two networks; the SSID itself never lands in a file name).
	/// </summary>
	internal static string Key(string uplinkId, string ssid)
	{
		var k = new string((uplinkId ?? "").Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());
		k = k.Length == 0 ? "default" : k.Length > 64 ? k.Substring(0, 64) : k;
		if (string.IsNullOrEmpty(ssid)) return k;
		using var sha = SHA256.Create();
		var h = sha.ComputeHash(Encoding.UTF8.GetBytes(ssid));
		return k + "-w" + string.Concat(h.Take(4).Select(b => b.ToString("x2")));
	}

	/// <summary>What the user sees for the network: «Wi-Fi «SSID»» (SSID cut to 18 chars) or the adapter name.</summary>
	internal static string Label(string adapterName, string ssid)
	{
		if (!string.IsNullOrEmpty(ssid)) { var s = ssid.Length > 18 ? ssid.Substring(0, 17) + "…" : ssid; return $"Wi-Fi «{s}»"; }
		return string.IsNullOrWhiteSpace(adapterName) ? "این شبکه" : adapterName.Trim();
	}

	/// <summary>
	/// SSID of the given Wi-Fi adapter from «netsh wlan show interfaces» (one block per adapter; the line whose label is exactly «SSID», not
	/// «BSSID»; labels other than SSID may be in the Windows language). null = not Wi-Fi / not connected / not found.
	/// </summary>
	internal static string ParseSsid(string netsh, string adapterName)
	{
		if (string.IsNullOrEmpty(netsh) || string.IsNullOrEmpty(adapterName)) return null;
		foreach (var block in netsh.Replace("\r", "").Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries))
		{
			var kv = block.Split('\n').Select(l => { int i = l.IndexOf(':'); return i < 0 ? (K: l.Trim(), V: "") : (K: l.Substring(0, i).Trim(), V: l.Substring(i + 1).Trim()); }).ToList();
			if (!kv.Any(x => string.Equals(x.V, adapterName.Trim(), StringComparison.OrdinalIgnoreCase))) continue;
			var ssid = kv.FirstOrDefault(x => x.K == "SSID").V;
			return string.IsNullOrEmpty(ssid) ? null : ssid;
		}
		return null;
	}

	internal static Book Parse(string text)
	{
		var b = new Book();
		foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
		{
			var l = raw.Trim();
			if (l.StartsWith("label=")) { b.Label = l.Substring(6); continue; }
			var p = l.Split('|');
			if (p.Length != 7 || p[0] != "m" || p[1].Length == 0 || b.Find(p[1]) != null) continue;
			if (!int.TryParse(p[3], out int ok) || !int.TryParse(p[4], out int fr) || !long.TryParse(p[5], out long lo) || !long.TryParse(p[6], out long lf) || ok < 0 || fr < 0) continue;
			b.Recs.Add(new Rec { Name = p[1], Title = p[2], Ok = ok, FailRow = fr, LastOk = lo, LastFail = lf });
		}
		return b;
	}

	internal static string Format(Book b) =>
		string.Join("\n", (b.Label != null ? new[] { "label=" + Clean(b.Label) } : new string[0])
			.Concat(b.Recs.Select(r => $"m|{Clean(r.Name)}|{Clean(r.Title)}|{r.Ok}|{r.FailRow}|{r.LastOk}|{r.LastFail}")));
	static string Clean(string s) => (s ?? "").Replace("|", "/").Replace("\n", " ").Replace("\r", " ");

	/// <summary>The method connected and passed data on this network (the race winner, a warm switch, a recovery).</summary>
	internal static void RecordOk(Book b, string name, string title, long now)
	{
		if (string.IsNullOrEmpty(name)) return;
		var r = b.Find(name);
		if (r == null) { r = new Rec { Name = name }; b.Recs.Add(r); }
		r.Title = title ?? r.Title ?? name; r.Ok++; r.FailRow = 0; r.LastOk = now;
		if (b.Recs.Count > Keep) b.Recs.Remove(b.Recs.OrderBy(x => x.LastOk).First(x => x != r));
	}
	/// <summary>The method was tried first and did not connect / did not pass data.</summary>
	internal static void RecordFail(Book b, string name, long now)
	{
		var r = b.Find(name); if (r == null) return;
		r.FailRow++; r.LastFail = now;
	}

	/// <summary>Usable for «best»: worked here within <see cref="MaxAge"/> and not failed <see cref="MaxFailRow"/> times in a row since.</summary>
	internal static bool Usable(Rec r, long now) => r != null && r.Ok > 0 && r.FailRow < MaxFailRow && now - r.LastOk < (long)MaxAge.TotalSeconds && now >= r.LastOk - 300;

	/// <summary>
	/// The best method of this network: the usable one that worked most recently (the last winner is what this network allows today); a tie
	/// (same second) goes to the one with more successes. allowed = in the current mode's candidates (null = any).
	/// </summary>
	internal static Rec Best(Book b, long now, Func<string, bool> allowed = null) =>
		b?.Recs.Where(r => Usable(r, now) && (allowed == null || allowed(r.Name))).OrderByDescending(r => r.LastOk).ThenByDescending(r => r.Ok).FirstOrDefault();

	/// <summary>
	/// The connect-screen text, two lines (the label is two lines high so a long Wi-Fi name / method title is not cut):
	/// «بهترین روش روی این شبکه (Wi-Fi «Home»)» / «WireGuard (wg) • 3 بار موفق»; null = nothing to show.
	/// </summary>
	internal static string Text(Book b, long now)
	{
		var r = Best(b, now); if (r == null) return null;
		string t = string.IsNullOrEmpty(r.Title) || r.Title == r.Name ? r.Name : $"{r.Title} ({r.Name})";
		return $"بهترین روش روی این شبکه ({b.Label ?? "این شبکه"})\n{t} • {r.Ok} بار موفق";
	}

	// ── files ──
	static readonly object fileLock = new object();
	internal static string FileOf(string dir, string key) => Path.Combine(dir, "best", key + ".txt");
	internal static Book Load(string dir, string key)
	{
		lock (fileLock) { try { var f = FileOf(dir, key); return File.Exists(f) ? Parse(File.ReadAllText(f, Encoding.UTF8)) : new Book(); } catch { return new Book(); } }
	}
	/// <summary>Load, change, save (one lock; a failed write is ignored — it is only a hint).</summary>
	internal static Book Update(string dir, string key, string label, Action<Book> change)
	{
		lock (fileLock)
		{
			var b = Load(dir, key);
			if (label != null) b.Label = label;
			change?.Invoke(b);
			try { Directory.CreateDirectory(Path.Combine(dir, "best")); File.WriteAllText(FileOf(dir, key), Format(b), new UTF8Encoding(false)); } catch { }
			return b;
		}
	}
}

/// <summary>
/// 0.12.1: the race tries this network's best method first. It starts with no start delay; when it is the FIRST method to connect (its own
/// in-method check passed) within <see cref="WindowSec"/> of «اتصال», it is picked at once — no wait for phase 1 / phase 2 — and the other
/// methods are stopped. Otherwise the normal race goes on (the others were racing in parallel, nothing is lost). Not for «کانفیگ رایگان» (manual
/// only, its own pick), Psiphon (behaviour unchanged), «ترکیبی» (one engine) or «اسکن کامل تا زمان تعیین‌شده» (the user asked for a full
/// comparison), and only when the method is one of this mode's candidates. The default «خودکار (حداقل ۱۰ ثانیه)» pick floor does not hold the fast
/// pick back (the owner asked for a quick connect with the method this network already proved).
/// </summary>
internal static class FastPath
{
	internal const int WindowSec = 12;
	internal static string Pick(Mode mode, bool fullScan, NetMemory.Rec best, IEnumerable<(string Name, bool Psiphon, bool Free, bool Hybrid)> planned)
	{
		if (best == null || fullScan || mode == Mode.Free || mode == Mode.Psiphon || mode == Mode.Hybrid) return null;
		var c = (planned ?? Enumerable.Empty<(string, bool, bool, bool)>()).FirstOrDefault(p => p.Name == best.Name);
		if (c.Name == null || c.Psiphon || c.Free || c.Hybrid) return null;
		return c.Name;
	}
	/// <summary>Is this connect the fast pick? (the preferred method, first to connect, within the window)</summary>
	internal static bool Takes(string preferred, string connected, bool firstConnected, double raceSec) =>
		preferred != null && connected == preferred && firstConnected && raceSec <= WindowSec;
}

/// <summary>
/// 0.12.1 (field log: 15 minutes silent after the PC slept): what to do after a wake from sleep / a network change.
///   • resume while connected → probe the tunnel at once; resume while a connect is running → that connect is restarted (its clock counted the
///     sleep) with the network's best method first;
///   • within <see cref="WindowSec"/> of a resume / network change, the first failed probe acts at once (no 6 s / 28 s wait): same network →
///     the warm backup, else the same method restarted (engine recovery); another network → a fresh connect (its own best method first).
/// </summary>
internal static class FastResume
{
	internal enum Act { None, Probe, RestartConnect, Recover, Reconnect }
	internal const int WindowSec = 30;
	internal static Act OnResume(bool connected, bool connecting) => connected ? Act.Probe : connecting ? Act.RestartConnect : Act.None;
	/// <summary>A connect that failed (race / timeout / data check, not cancelled by the user) after the PC slept at least 5 s in its race gets one more try.</summary>
	internal static bool RetryAfterSleep(long sleptMs, bool failed, bool cancelled) => failed && !cancelled && sleptMs >= SleepRetryMs;
	internal const int SleepRetryMs = 5000;
	internal static Act OnFailedProbe(DateTime? kickAt, DateTime now, string connUplink, string uplinkNow)
	{
		if (!kickAt.HasValue || now < kickAt.Value || now - kickAt.Value > TimeSpan.FromSeconds(WindowSec)) return Act.None;
		return uplinkNow != null && connUplink != null && uplinkNow != connUplink ? Act.Reconnect : Act.Recover;
	}
}

/// <summary>
/// 0.12.1: the warm backup kept running after a connect — the best other finalist of the race (a different method family first), so a drop
/// switches to it at once with no new scan. Not «ترکیبی» / «کانفیگ رایگان» engines (their own backups / one engine).
/// </summary>
internal static class WarmPlan
{
	internal static T Pick<T>(IList<T> backups, Func<T, string> name, Func<T, bool> eligible, string activeName) where T : class
	{
		if (backups == null) return null;
		var ok = backups.Where(b => b != null && eligible(b) && name(b) != activeName).ToList();
		string fam = RaceJudge.Family(activeName ?? "");
		return ok.FirstOrDefault(b => RaceJudge.Family(name(b)) != fam) ?? ok.FirstOrDefault();
	}
}

/// <summary>0.12.1: data used in this connection session (down / up bytes as the speed meter counts them), shown under «مدت اتصال».</summary>
internal sealed class SessionUsage
{
	long down, up;
	internal long Down => down; internal long Up => up;
	internal void Add(long d, long u) { if (d > 0) down += d; if (u > 0) up += u; }
	internal void Reset() { down = up = 0; }
	/// <summary>Short sizes (the line sits under «مدت اتصال» in a half-width card): 3 significant digits at most — «512 B», «87 KB», «12.3 MB», «456 MB», «1.23 GB», «12.3 GB», «345 GB».</summary>
	internal static string Bytes(long b)
	{
		if (b < 1024) return $"{Math.Max(0, b)} B";
		double v = b; string[] u = { "KB", "MB", "GB", "TB" }; int i = -1;
		do { v /= 1024; i++; } while (v >= 999.5 && i < u.Length - 1);
		string n = v >= 99.95 ? v.ToString("0", CultureInfo.InvariantCulture) : v >= 9.995 || i == 0 ? v.ToString(i == 0 ? "0" : "0.0", CultureInfo.InvariantCulture) : v.ToString("0.00", CultureInfo.InvariantCulture);
		return n + " " + u[i];
	}
	/// <summary>
	/// «مصرف 12.3 MB» = down + up. One total: «مصرف ↓ 99.9 MB ↑ 99.9 MB» measured 134 px on the CI runner, the line under «مدت اتصال» has 122
	/// (CI 51534436612 uitest). An LRM (U+200E) right before the size makes «99.9 MB» one left-to-right run in the right-to-left line (with
	/// UiText.Isolate's RLM marks the number took the RTL side: «MB 99.9», seen in the CI shot) — so the form shows this text as it is.
	/// </summary>
	internal string Text => $"مصرف {Lrm}{Bytes(down + up)}";
	internal const char Lrm = '\u200E';
}
