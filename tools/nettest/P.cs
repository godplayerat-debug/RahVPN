// 0.12.1 (Windows): per-network memory and fast paths — «بهترین روش روی این شبکه» (NetMemory, item 6), the race trying it first (FastPath),
// fast resume after sleep / a network change (FastResume, item 4), the warm backup (WarmPlan + Tunnel.SwitchToWarmAsync, item 5) and the session
// data-usage counter (SessionUsage, item 7). Each check fails without the part it covers: tools/netmutants.ps1 compiles a mutated NetMemory.cs
// (-p:NetMemorySrc=copy) or swaps the app sources read as text (Engines.cs / MainForm.cs / NetWatch.cs / the workflow; RAH_NET_SRC=«rel=copy»).
// No network, no files outside a temp folder, no real clock (every time is passed in).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Rah
{
	static class P
	{
		static int fail;
		static void Ok(string name, bool cond, string detail = "")
		{
			Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
			if (!cond) fail++;
			// netmutants: a mutant is killed by its first failing check
			if (!cond && Environment.GetEnvironmentVariable("RAH_NET_STOPFIRST") == "1") { Console.WriteLine("STOP at first FAIL"); Environment.Exit(1); }
		}
		static string Root()
		{
			foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
				for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
					if (File.Exists(Path.Combine(d.FullName, "src", "app", "Rah", "NetMemory.cs"))) return d.FullName;
			throw new Exception("repo root not found");
		}
		static string Src(string root, string rel)
		{
			var o = Environment.GetEnvironmentVariable("RAH_NET_SRC");
			if (!string.IsNullOrEmpty(o)) { int i = o.IndexOf('='); if (i > 0 && o.Substring(0, i) == rel) return File.ReadAllText(o.Substring(i + 1)).Replace("\r", ""); }
			return File.ReadAllText(Path.Combine(root, rel)).Replace("\r", "");
		}
		/// <summary>Text between the first occurrence of <paramref name="from"/> and the next occurrence of <paramref name="to"/> after it ("" = not found).</summary>
		static string Between(string s, string from, string to)
		{
			int i = s.IndexOf(from, StringComparison.Ordinal); if (i < 0) return "";
			int j = s.IndexOf(to, i + from.Length, StringComparison.Ordinal); return j < 0 ? s.Substring(i) : s.Substring(i, j - i);
		}

		const long Day = 86400;
		static NetMemory.Book Book(params (string Name, int Ok, int FailRow, long LastOk)[] recs)
		{
			var b = new NetMemory.Book { Label = "Wi-Fi «Home»" };
			foreach (var r in recs) b.Recs.Add(new NetMemory.Rec { Name = r.Name, Title = r.Name.ToUpperInvariant(), Ok = r.Ok, FailRow = r.FailRow, LastOk = r.LastOk });
			return b;
		}
		static (string, bool, bool, bool) C(string name, bool psiphon = false, bool free = false, bool hybrid = false) => (name, psiphon, free, hybrid);

		static int Main()
		{
			long now = 1_800_000_000;

			Console.WriteLine("── NetMemory: which network ──");
			{
				string a = NetMemory.Key("{4D36E972-E325-11CE}", "Home"), b = NetMemory.Key("{4D36E972-E325-11CE}", "Office"), w = NetMemory.Key("{4D36E972-E325-11CE}", null);
				Ok("two Wi-Fi networks on one adapter are two networks; wired / mobile = the adapter alone", a != b && a != w && b != w && w == "4D36E972-E325-11CE", $"{a} {b} {w}");
				Ok("the same SSID on the same adapter is the same network (stable key)", a == NetMemory.Key("{4D36E972-E325-11CE}", "Home"));
				Ok("the SSID itself never lands in the file name (short hash)", !a.Contains("Home") && a.StartsWith("4D36E972-E325-11CE-w") && a.Length == "4D36E972-E325-11CE-w".Length + 8, a);
				string odd = NetMemory.Key("..\\x/y:z*?{a}", "Café «خانه»");
				Ok("key is file-safe (letters, digits, '-') whatever the adapter id / SSID", odd.All(c => char.IsLetterOrDigit(c) || c == '-') && odd.Length > 0, odd);
				Ok("no adapter id → «default»", NetMemory.Key(null, null) == "default" && NetMemory.Key("", null) == "default");
				Ok("very long adapter id is cut to 64 characters", NetMemory.Key(new string('a', 100), null).Length == 64);
				Ok("label: Wi-Fi with its SSID", NetMemory.Label("Wi-Fi", "Home") == "Wi-Fi «Home»", NetMemory.Label("Wi-Fi", "Home"));
				string lng = NetMemory.Label("Wi-Fi", "MyVeryLongNetworkName_5GHz_Ext");
				Ok("label: a long SSID is cut to 18 characters (17 + «…»)", lng == "Wi-Fi «MyVeryLongNetwork…»", lng);
				Ok("label: wired / mobile = the adapter name; nothing → «این شبکه»", NetMemory.Label(" Ethernet 2 ", null) == "Ethernet 2" && NetMemory.Label(null, null) == "این شبکه" && NetMemory.Label("  ", "") == "این شبکه");

				string netsh = "\r\nThere are 2 interfaces on the system:\r\n\r\n    Name                   : Wi-Fi 2\r\n    Description            : USB WLAN\r\n    State                  : connected\r\n    SSID                   : Guest\r\n    BSSID                  : 11:22:33:44:55:66\r\n\r\n"
					+ "    Name                   : Wi-Fi\r\n    Description            : Intel(R) Wi-Fi 6 AX201\r\n    State                  : connected\r\n    BSSID                  : aa:bb:cc:dd:ee:ff\r\n    SSID                   : Home: 5G\r\n    Radio type             : 802.11ax\r\n";
				Ok("SSID of the uplink adapter from «netsh wlan show interfaces» (its own block; «BSSID» is not «SSID»; a ':' in the SSID kept)", NetMemory.ParseSsid(netsh, "Wi-Fi") == "Home: 5G", NetMemory.ParseSsid(netsh, "Wi-Fi") ?? "null");
				Ok("the other adapter's block gives its own SSID", NetMemory.ParseSsid(netsh, "wi-fi 2") == "Guest", NetMemory.ParseSsid(netsh, "wi-fi 2") ?? "null");
				string fa = "    نام                    : Wi-Fi\n    وضعیت                  : متصل\n    SSID                   : خانه\n    BSSID                  : aa:bb\n";
				Ok("labels in the Windows language (only «SSID» itself is matched)", NetMemory.ParseSsid(fa, "Wi-Fi") == "خانه");
				Ok("adapter not in the output / not connected / no output → null", NetMemory.ParseSsid(netsh, "Ethernet") == null && NetMemory.ParseSsid("    Name : Wi-Fi\n    State : disconnected\n", "Wi-Fi") == null && NetMemory.ParseSsid(null, "Wi-Fi") == null && NetMemory.ParseSsid(netsh, null) == null);
			}

			Console.WriteLine("── NetMemory: the record ──");
			{
				var b = new NetMemory.Book();
				NetMemory.RecordOk(b, "wg", "WireGuard", now - 100);
				NetMemory.RecordOk(b, "wg", null, now);
				var r = b.Find("wg");
				Ok("a success is counted, the title kept, the time stamped", r != null && r.Ok == 2 && r.Title == "WireGuard" && r.LastOk == now, r == null ? "null" : $"{r.Ok} {r.Title} {r.LastOk}");
				NetMemory.RecordFail(b, "wg", now + 5); NetMemory.RecordFail(b, "wg", now + 6);
				Ok("failures in a row are counted with their time", r.FailRow == 2 && r.LastFail == now + 6, $"{r.FailRow} {r.LastFail}");
				NetMemory.RecordOk(b, "wg", null, now + 10);
				Ok("a success clears the failures in a row", r.FailRow == 0 && r.Ok == 3);
				NetMemory.RecordFail(b, "never-seen", now);
				Ok("a failure of a method never seen working here adds nothing", b.Find("never-seen") == null && b.Recs.Count == 1);
				NetMemory.RecordOk(b, null, "x", now); NetMemory.RecordOk(b, "", "x", now);
				Ok("no name → nothing recorded", b.Recs.Count == 1);

				var full = new NetMemory.Book();
				for (int i = 0; i < NetMemory.Keep; i++) NetMemory.RecordOk(full, "m" + i, null, now + i);
				NetMemory.RecordOk(full, "new", null, now + 100);
				Ok("at most 12 methods per network: the one not seen working for longest goes", NetMemory.Keep == 12 && full.Recs.Count == 12 && full.Find("m0") == null && full.Find("new") != null && full.Find("m1") != null, string.Join(",", full.Recs.Select(x => x.Name)));
				// the clock went back: the new record is the oldest by time, but the one just recorded is never the one dropped
				var back = new NetMemory.Book();
				for (int i = 0; i < NetMemory.Keep; i++) NetMemory.RecordOk(back, "m" + i, null, now + 1000 + i);
				NetMemory.RecordOk(back, "late", null, now);
				Ok("the method just recorded is never the one evicted (clock went back)", back.Find("late") != null && back.Recs.Count == NetMemory.Keep && back.Find("m0") == null, string.Join(",", back.Recs.Select(x => x.Name)));
			}

			Console.WriteLine("── NetMemory: file format ──");
			{
				var b = new NetMemory.Book { Label = "Wi-Fi «a|b»\nx" };
				NetMemory.RecordOk(b, "wg", "Wire|Guard", now); NetMemory.RecordOk(b, "masque4", "MASQUE", now - 50); NetMemory.RecordFail(b, "masque4", now - 10);
				string txt = NetMemory.Format(b);
				var p = NetMemory.Parse(txt);
				Ok("format → parse round trip (label, every field)", p.Label == "Wi-Fi «a/b» x" && p.Recs.Count == 2 && p.Find("wg").Title == "Wire/Guard" && p.Find("wg").Ok == 1 && p.Find("wg").LastOk == now
					&& p.Find("masque4").FailRow == 1 && p.Find("masque4").LastFail == now - 10 && p.Find("masque4").LastOk == now - 50, txt.Replace("\n", " ¶ "));
				Ok("'|' and line breaks in a label / title cannot break the file", txt.Split('\n').Length == 3 && txt.Split('\n').Skip(1).All(l => l.Split('|').Length == 7), txt.Replace("\n", " ¶ "));
				var bad = NetMemory.Parse("label=L\r\nm|wg|W|3|0|100|0\r\nm|wg|dup|9|0|200|0\r\nm||x|1|0|1|0\r\nm|neg|x|-1|0|1|0\r\nm|negf|x|1|-2|1|0\r\nm|nan|x|a|0|1|0\r\nm|short|x|1|0|1\r\nq|wg2|x|1|0|1|0\r\ngarbage");
				Ok("bad lines skipped (duplicate, empty name, negative counts, not a number, wrong field count, unknown tag); CRLF ok",
					bad.Label == "L" && bad.Recs.Count == 1 && bad.Find("wg").Title == "W" && bad.Find("wg").Ok == 3, string.Join(",", bad.Recs.Select(x => x.Name + ":" + x.Title)));
				Ok("empty / null text → empty book", NetMemory.Parse(null).Recs.Count == 0 && NetMemory.Parse("").Label == null);
				Ok("no label → no label line", !NetMemory.Format(new NetMemory.Book()).Contains("label="));

				string dir = Path.Combine(Path.GetTempPath(), "rah-nettest-" + Guid.NewGuid().ToString("N"));
				try
				{
					var u = NetMemory.Update(dir, "k1", "Wi-Fi «Home»", x => NetMemory.RecordOk(x, "wg", "WireGuard", now));
					NetMemory.Update(dir, "k1", null, x => NetMemory.RecordOk(x, "wg", null, now + 1));
					var l = NetMemory.Load(dir, "k1");
					Ok("saved per network in <dir>/best/<key>.txt; the label stays when the next update gives none", File.Exists(Path.Combine(dir, "best", "k1.txt")) && l.Label == "Wi-Fi «Home»" && l.Find("wg").Ok == 2,
						l.Label + " " + (l.Find("wg")?.Ok.ToString() ?? "null"));
					Ok("another network has its own file", NetMemory.Load(dir, "k2").Recs.Count == 0);
					Ok("a missing folder / unreadable file = empty book (only a hint)", NetMemory.Load(Path.Combine(dir, "nope"), "k1").Recs.Count == 0);
					Ok("the file has no BOM (plain UTF-8)", File.ReadAllBytes(Path.Combine(dir, "best", "k1.txt"))[0] == (byte)'l');
				}
				finally { try { Directory.Delete(dir, true); } catch { } }
			}

			Console.WriteLine("── NetMemory: «بهترین روش روی این شبکه» ──");
			{
				var b = Book(("wg", 50, 0, now - 2 * Day), ("masque4", 1, 0, now - 3600), ("gool", 9, 0, now - 3600));
				Ok("REPRO best = the usable method that worked here most recently (what this network allows today), not the one with most successes",
					NetMemory.Best(b, now) != null && NetMemory.Best(b, now).Name != "wg", NetMemory.Best(b, now)?.Name ?? "null");
				Ok("same time → more successes wins", NetMemory.Best(b, now)?.Name == "gool", NetMemory.Best(b, now)?.Name ?? "null");
				Ok("only the current mode's candidates (allowed)", NetMemory.Best(b, now, n => n.StartsWith("wg"))?.Name == "wg" && NetMemory.Best(b, now, n => false) == null);
				var old = Book(("wg", 50, 0, now - 15 * Day));
				Ok($"not seen working for {NetMemory.MaxAge.TotalDays:0} days → not «best» any more", NetMemory.Best(old, now) == null && NetMemory.Usable(Book(("wg", 1, 0, now - 13 * Day)).Recs[0], now));
				Ok("MaxAge is 14 days", NetMemory.MaxAge == TimeSpan.FromDays(14));
				var failing = Book(("wg", 50, NetMemory.MaxFailRow, now - 60), ("masque4", 1, 0, now - 7200));
				Ok($"{NetMemory.MaxFailRow} failures in a row → not «best» until it works again; the next one takes over", NetMemory.Best(failing, now)?.Name == "masque4" && NetMemory.MaxFailRow == 2
					&& NetMemory.Usable(Book(("wg", 1, 1, now)).Recs[0], now), NetMemory.Best(failing, now)?.Name ?? "null");
				Ok("a record that never worked here (ok=0) is never «best»", NetMemory.Best(Book(("wg", 0, 0, now - 10)), now) == null);
				Ok("a time far in the future (clock went back > 5 min) is not trusted; a few seconds ahead is", NetMemory.Best(Book(("wg", 3, 0, now + 3600)), now) == null && NetMemory.Usable(Book(("wg", 3, 0, now + 60)).Recs[0], now));
				Ok("null book / empty book → none", NetMemory.Best(null, now) == null && NetMemory.Best(new NetMemory.Book(), now) == null && NetMemory.Text(new NetMemory.Book(), now) == null);
				var one = Book(("wg", 3, 0, now - 60)); one.Recs[0].Title = "WireGuard";
				string t = NetMemory.Text(one, now);
				Ok("connect-screen text: two lines — the network, then method (name) • successes", t == "بهترین روش روی این شبکه (Wi-Fi «Home»)\nWireGuard (wg) • 3 بار موفق", t?.Replace("\n", " ¶ ") ?? "null");
				one.Label = null; one.Recs[0].Title = "wg";
				Ok("no label → «این شبکه»; title same as name → the name once", NetMemory.Text(one, now) == "بهترین روش روی این شبکه (این شبکه)\nwg • 3 بار موفق", NetMemory.Text(one, now)?.Replace("\n", " ¶ ") ?? "null");
			}

			Console.WriteLine("── FastPath: the race tries this network's best method first ──");
			{
				var best = new NetMemory.Rec { Name = "wg", Ok = 3 };
				var planned = new[] { C("masque4"), C("wg"), C("gool"), C("psiphon-nl", psiphon: true) };
				Ok("Auto / WireGuard / MASQUE / Direct / Outline: the best method, when it is one of this mode's candidates", FastPath.Pick(Mode.Auto, false, best, planned) == "wg" && FastPath.Pick(Mode.WireGuard, false, best, planned) == "wg"
					&& FastPath.Pick(Mode.Direct, false, best, planned) == "wg" && FastPath.Pick(Mode.Foreign, false, best, planned) == "wg");
				Ok("REPRO «اسکن کامل تا زمان تعیین‌شده»: no fast path (the user asked for a full comparison)", FastPath.Pick(Mode.Auto, true, best, planned) == null);
				Ok("«کانفیگ رایگان» / Psiphon / «ترکیبی» modes: no fast path", FastPath.Pick(Mode.Free, false, best, planned) == null && FastPath.Pick(Mode.Psiphon, false, best, planned) == null && FastPath.Pick(Mode.Hybrid, false, best, planned) == null);
				Ok("not a candidate of this mode → none", FastPath.Pick(Mode.Auto, false, new NetMemory.Rec { Name = "outline-x" }, planned) == null && FastPath.Pick(Mode.Auto, false, best, null) == null);
				Ok("never a Psiphon / free-config / hybrid engine as the fast pick (behaviour unchanged / manual only / one engine)",
					FastPath.Pick(Mode.Auto, false, new NetMemory.Rec { Name = "psiphon-nl" }, planned) == null
					&& FastPath.Pick(Mode.Auto, false, best, new[] { C("wg", free: true) }) == null && FastPath.Pick(Mode.Auto, false, best, new[] { C("wg", hybrid: true) }) == null);
				Ok("no best method → none", FastPath.Pick(Mode.Auto, false, null, planned) == null);
				Ok($"picked at once only when it is the FIRST to connect within {FastPath.WindowSec} s", FastPath.Takes("wg", "wg", true, 3.5) && FastPath.Takes("wg", "wg", true, FastPath.WindowSec)
					&& !FastPath.Takes("wg", "wg", true, FastPath.WindowSec + 0.1) && !FastPath.Takes("wg", "wg", false, 2) && !FastPath.Takes("wg", "masque4", true, 2) && !FastPath.Takes(null, "wg", true, 2));
				Ok("window is 12 s", FastPath.WindowSec == 12);
			}

			Console.WriteLine("── FastResume: after sleep / a network change ──");
			{
				Ok("resume while connected → probe at once; while connecting → the connect starts again; idle → nothing",
					FastResume.OnResume(true, false) == FastResume.Act.Probe && FastResume.OnResume(false, true) == FastResume.Act.RestartConnect && FastResume.OnResume(false, false) == FastResume.Act.None
					&& FastResume.OnResume(true, true) == FastResume.Act.Probe);
				Ok("REPRO a connect that failed after the PC slept ≥ 5 s during its race gets one more try", FastResume.RetryAfterSleep(5000, true, false) && FastResume.RetryAfterSleep(900_000, true, false));
				Ok("no retry: slept < 5 s, did not fail, or the user cancelled", !FastResume.RetryAfterSleep(4999, true, false) && !FastResume.RetryAfterSleep(60_000, false, false) && !FastResume.RetryAfterSleep(60_000, true, true));
				var t0 = new DateTime(2026, 12, 24, 8, 0, 0, DateTimeKind.Utc);
				Ok("within 30 s of the kick, same network → recover at once (warm backup, then the same method)", FastResume.OnFailedProbe(t0, t0.AddSeconds(2), "if1", "if1") == FastResume.Act.Recover
					&& FastResume.OnFailedProbe(t0, t0.AddSeconds(FastResume.WindowSec), "if1", "if1") == FastResume.Act.Recover);
				Ok("within the window on another network → a fresh connect", FastResume.OnFailedProbe(t0, t0.AddSeconds(3), "if1", "if2") == FastResume.Act.Reconnect);
				Ok("uplink unknown → recover (not a fresh connect)", FastResume.OnFailedProbe(t0, t0.AddSeconds(3), null, "if2") == FastResume.Act.Recover && FastResume.OnFailedProbe(t0, t0.AddSeconds(3), "if1", null) == FastResume.Act.Recover);
				Ok("no kick / after the window / clock before the kick → the normal watchdog (None)", FastResume.OnFailedProbe(null, t0, "a", "b") == FastResume.Act.None
					&& FastResume.OnFailedProbe(t0, t0.AddSeconds(FastResume.WindowSec + 1), "if1", "if2") == FastResume.Act.None && FastResume.OnFailedProbe(t0, t0.AddSeconds(-1), "if1", "if1") == FastResume.Act.None);
				Ok("window 30 s, sleep threshold 5 s", FastResume.WindowSec == 30 && FastResume.SleepRetryMs == 5000);
			}

			Console.WriteLine("── WarmPlan: the warm backup ──");
			{
				Func<string, string> id = s => s;
				Ok("a different method family first (a drop of the active family often hits its runner-up too)", WarmPlan.Pick(new[] { "wg-2", "masque4", "gool" }, id, s => true, "wg") == "masque4");
				Ok("same family only when nothing else is eligible", WarmPlan.Pick(new[] { "wg-2" }, id, s => true, "wg") == "wg-2");
				Ok("never the active method itself; ineligible ones skipped", WarmPlan.Pick(new[] { "wg", "masque4", "gool" }, id, s => s != "masque4", "wg") == "gool" && WarmPlan.Pick(new[] { "wg" }, id, s => true, "wg") == null);
				Ok("none / nulls → none", WarmPlan.Pick<string>(null, id, s => true, "wg") == null && WarmPlan.Pick(new string[] { null, null }, id, s => true, "wg") == null);
			}

			Console.WriteLine("── SessionUsage: data used this session ──");
			{
				var u = new SessionUsage();
				u.Add(1500, 300); u.Add(-5, -7); u.Add(2 * 1024 * 1024, 0);
				Ok("down / up add up; a negative delta (counter reset) is ignored", u.Down == 1500 + 2 * 1024 * 1024 && u.Up == 300, $"{u.Down} {u.Up}");
				u.Reset();
				Ok("a new session starts at zero", u.Down == 0 && u.Up == 0);
				var cases = new (long B, string S)[] { (0, "0 B"), (-3, "0 B"), (512, "512 B"), (1023, "1023 B"), (1024, "1 KB"), (87 * 1024, "87 KB"), (999 * 1024, "999 KB"), (1023 * 1024, "1.00 MB"),
					((long)(12.34 * 1024 * 1024), "12.3 MB"), ((long)(456.4 * 1024 * 1024), "456 MB"), ((long)(1.234 * (1L << 30)), "1.23 GB"), (345L << 30, "345 GB"), (3L << 40, "3.00 TB") };
				var bad = cases.Where(c => SessionUsage.Bytes(c.B) != c.S).Select(c => $"{c.B}→{SessionUsage.Bytes(c.B)} (want {c.S})").ToList();
				Ok("short sizes, 3 significant digits at most, invariant digits", bad.Count == 0, string.Join("; ", bad));
				var longest = cases.Select(c => SessionUsage.Bytes(c.B)).Max(s => s.Length);
				Ok("no size is longer than 7 characters (fits the half-width card)", longest <= 7, longest.ToString());
				u.Add(5 * 1024 * 1024, 300 * 1024);
				Ok("text «مصرف <down + up>» (one total: down / up both did not fit the card on the CI runner)", u.Text == "مصرف \u200E5.29 MB", u.Text);
				Ok("REPRO the size is one left-to-right run: an LRM right before it (with RLM marks around «99.9 MB» the CI shot showed «MB 99.9»)", u.Text.IndexOf('\u200E') == u.Text.IndexOf("5.29") - 1 && !u.Text.Contains("\u200F"));
			}

			Console.WriteLine("── wiring in the app ──");
			{
				string root = Root();
				string eng = Src(root, "src/app/Rah/Engines.cs"), mf = Src(root, "src/app/Rah/MainForm.cs"), nw = Src(root, "src/app/Rah/NetWatch.cs"), yml = Src(root, ".github/workflows/rahvpn.yml");
				string race = Between(eng, "internal async Task<Candidate> RaceAsync(", "internal async Task<Trace> ConnectAsync(");
				Ok("race: this network's best (NetMemory.Best among the race's candidates) → FastPath.Pick (full scan honoured) → started first",
					race.Contains("var best = NetMemory.Best(book, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), n => all.Any(c => c.Name == n));")
					&& race.Contains("fast = FastPath.Pick(mode, budget.Full, best,") && race.Contains("all.First(c => c.Name == fast).StartFirst(); FastTried = fast;")
					&& race.IndexOf("foreach (var c in all) c.StartAfter(starts[c.Name]);") < race.IndexOf(".StartFirst();"));
				Ok("race: the memory is per network (NetWatch.NetKey) and only when allowed (not on the retry after a failed fast pick)", race.Contains("NetMemory.Load(Paths.Root, NetWatch.NetKey)") && race.Contains("if (allowFast)"));
				Ok("race: the fast pick is taken when it connects first within the window, before phase 1 bookkeeping, and the others are stopped",
					race.Contains("if (FastPath.Takes(fast, c.Name, firstOne, clock.Elapsed.TotalSeconds))") && race.Contains("winner = c; fastWon = true; FastPicked = c.Name;")
					&& race.IndexOf("if (FastPath.Takes(") < race.IndexOf("var en = judge.Connected(") && race.Contains("if (fastWon) race.Cancel();"));
				Ok("race: sleep during the race is noted and kept (SuspendWatch → RaceSleptMs)", race.Contains("var sleepWatch = new SuspendWatch();") && race.Contains("RaceSleptMs = sleepWatch.SuspendedMs;"));
				string conn = Between(eng, "internal async Task<Trace> ConnectAsync(", "var last = lastV?.Last;");
				Ok("connect: a fast pick that fails its data checks → one full race without the fast path (no second fast path)",
					conn.Contains("if (round > 0 || FastPicked == null) break;") && conn.Contains("FastFailed = FastPicked;") && conn.Contains("winner = await RaceAsync(mode, log, ct, allowFast: false)"));
				Ok("connect: after a connect one unused finalist stays running as the warm backup (only when connected)", conn.Contains("if (connected) KeepWarm(unused, log);")
					&& conn.IndexOf("if (connected) KeepWarm(unused, log);") < conn.IndexOf("if (unused.Count > 0) _ = Task.Run(() => Cleanup.DisposeAll(unused, 15000));"));
				Ok("warm backup: never «ترکیبی» / «کانفیگ رایگان», engine alive; picked with WarmPlan", eng.Contains("internal static bool WarmEligible(Candidate c) => c != null && !c.Hybrid && !c.Free && !c.FreeBranch && c.EngineAlive;")
					&& eng.Contains("var w = WarmPlan.Pick(unused, x => x.Name, WarmEligible, active?.Name);"));
				string sw = Between(eng, "internal async Task<bool> SwitchToWarmAsync(", "internal async Task<Trace> ConnectAsync(");
				Ok("warm switch: its SOCKS first, then the TUN on it, then data through the TUN; failure → old method back, backup closed",
					sw.Contains("bool socks = w.EngineAlive && await RaceProbe.EndToEndAsync(w.Port,") && sw.Contains("await StartTunAsync(w, connIrDirect, log, ct, recovery: true);")
					&& sw.Contains("if (singBox != null && await TunPassesAsync(ct))") && sw.Contains("await Task.Run(() => StopTun(log)); active = old;") && sw.IndexOf("EndToEndAsync") < sw.IndexOf("StartTunAsync"));
				Ok("warm switch after an engine death: the TUN goes down first (normal internet at once); never a blocking StopTun on the UI thread",
					sw.Contains("if (downFirst) await Task.Run(() => StopTun(log));") && sw.IndexOf("if (downFirst) await Task.Run(() => StopTun(log));") < sw.IndexOf("EndToEndAsync")
					&& sw.Contains("if (!downFirst) await Task.Run(() => StopTun(log));") && !System.Text.RegularExpressions.Regex.IsMatch(sw, @"(^|[;{]\s*)StopTun\(log\);")
					&& mf.Contains("if (await TrySwitchWarm(\"موتور بسته شد\", downFirst: true)) return;") && mf.Contains("t.SwitchToWarmAsync(new Progress<string>(Log), cts.Token, downFirst)"));
				Ok("teardown closes the warm backup with the connection, and stamps the time (manual connect right after waits)", eng.Contains("var wb = warm; warm = null;") && eng.Contains("if (wb != null) jobs.Add(Task.Run(() => wb.StopGracefully()));")
					&& eng.Contains("TunTeardown.StampTeardown(DateTime.UtcNow);"));
				{
					string td = Between(eng, "	internal void Teardown(IProgress<string> log, bool repair)", "	/// <summary>");
					string cl = Between(mf, "	async Task ConnectLoop(bool auto, CancellationToken ct)", "	async Task WaitAfterTeardownAsync(");
					Ok("REPRO a connect with no earlier TUN never waits: Teardown stamps only when a TUN was there (a connect that failed before any TUN does not stamp)",
						td.Contains("bool tunWas = singBox != null || TunPresent();") && td.Contains("if (tunWas) TunTeardown.StampTeardown(DateTime.UtcNow);")
						&& td.IndexOf("bool tunWas = singBox != null || TunPresent();") < td.IndexOf("Dispose(log, repair);"));
					Ok("manual connect waits only after a recent teardown, and the wait is capped (ReadyBeforeRaceMs) and never stops the connect",
						cl.Contains("if (TunTeardown.RecentTeardown(TunTeardown.LastTeardownAt, DateTime.UtcNow)) await WaitAfterTeardownAsync(ct);")
						&& !System.Text.RegularExpressions.Regex.IsMatch(cl, @"(^|[;{]\s*)await WaitAfterTeardownAsync\(ct\);\s*\r?\n\s*retryAfterSleep = false;")
						&& mf.Contains("bool ready = await TunTeardown.WaitReadyAsync(NetFix.Ready, TunTeardown.ReadyBeforeRaceMs, TunTeardown.ReadyGapMs, ct);")
						&& Between(mf, "	async Task WaitAfterTeardownAsync(", "	/// <summary>").Contains("اتصال به هر حال شروع می‌شود") && !Between(mf, "	async Task WaitAfterTeardownAsync(", "	/// <summary>").Contains("throw"));
				}

				Ok("app: a connect records the winner for this network (a fast pick that failed counts as a failure)", mf.Contains("RecordNet(a, t0.FastFailed ?? (t0.FastTried != a.Name ? t0.FastTried : null));")
					&& mf.Contains("NetMemory.RecordOk(b, name, title, now);") && mf.Contains("if (fastFailed != null && fastFailed != name) NetMemory.RecordFail(b, fastFailed, now);"));
				Ok("app: «کانفیگ رایگان» / «ترکیبی» winners are never recorded as best", mf.Contains("if (a == null || a.Free || a.FreeBranch || a.Hybrid) { if (fastFailed != null) RecordNetFail(fastFailed); return; }"));
				Ok("app: a failed connect records the fast pick's failure", mf.Contains("if ((t0.FastTried ?? t0.FastFailed) is string ft) RecordNetFail(ft);"));
				Ok("app: the best method is shown only while disconnected, refreshed on every state change and when the Wi-Fi name is known",
					mf.Contains("if (shownState == State.Off)") && Between(mf, "	void SetState(State st", "	State shownState").Contains("ShowNetBest();") && mf.Contains("void OnSsidChanged() => UiPost(ShowNetBest);")
					&& mf.Contains("NetWatch.SsidChanged += OnSsidChanged;") && mf.Contains("NetWatch.SsidChanged -= OnSsidChanged;"));
				Ok("REPRO app: the best method is read once the window is shown (NetWatch.Start runs before the handle exists, its post is dropped; CI 51534436612 never showed it)",
					mf.Contains("Shown += (s, e) => ShowNetBest();"));
				Ok("app: the label is two lines high between the orb and the info line, and scrolls / squeezes with the method label",
					mf.Contains("internal const int NetBestTop = 298, NetBestHeight = 38, NetBestShift = 8;") && mf.Contains("Lbl(\"\", Theme.F(7.5f), Theme.Teal, 20, NetBestTop, W - 40, NetBestHeight)")
					&& mf.Contains("{ power, method, netBest, info, errLine, statsCard,") && mf.Contains("new Control[] { method, netBest, info, errLine, statsCard, infoCard, modeLbl }"));
				Ok("app: while the best method is shown the info / error line moves down (two lines need 38 px), back when hidden, kept through a relayout",
					Between(mf, "	void ShowNetBest()", "	void ShiftInfo()").Contains("netBest.Visible = netBestShown = text != null;") && Between(mf, "	void ShowNetBest()", "	void ShiftInfo()").Contains("ShiftInfo();")
					&& mf.Contains("int d = netBestShown ? NetBestShift : -NetBestShift;") && mf.Contains("info.Top += d; errLine.Top += d; infoShifted = netBestShown;")
					&& mf.Contains("infoShifted = false; ShiftInfo();") && 298 + 38 + 20 <= 356);
				Ok("app: wake from sleep handled (PowerModeChanged → OnResume; unsubscribed on close)", mf.Contains("Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerMode;") && mf.Contains("Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerMode;")
					&& mf.Contains("if (e.Mode == Microsoft.Win32.PowerModes.Resume) UiPost(OnResume);"));
				string res = Between(mf, "	void OnResume()", "	void OnSsidChanged()");
				Ok("app: resume while connected → probe within 300 ms + FastResume window; while connecting → connect again", res.Contains("resumeKickAt = DateTime.UtcNow; health.NetChanged(true);") && res.Contains("watch.Interval = 300;")
					&& res.Contains("_ = Exclusive(ct => ConnectLoop(true, ct));"));
				Ok("app: a network change also opens the FastResume window", mf.Contains("if (up) resumeKickAt = DateTime.UtcNow;"));
				Ok("app: first failed probe in the window acts at once (fresh connect on another network, else warm backup then the same method)",
					mf.Contains("var fr = FastResume.OnFailedProbe(resumeKickAt, DateTime.UtcNow, connUplink, NetWatch.UplinkId);") && mf.Contains("_ = AutoReconnect(\"شبکه عوض شد\"); return;")
					&& mf.Contains("if (await TrySwitchWarm(\"بعد از خواب / تغییر شبکه داده رد نشد\")) return;"));
				Ok("app: a connect that failed because the PC slept → one more try after the internet is back", mf.Contains("retryAfterSleep = FastResume.RetryAfterSleep(t0.RaceSleptMs,")
					&& Between(mf, "if (retryAfterSleep && wantConnected)", "wantConnected = false;").Contains("if (await ConnectOnce(true, ct)) return;"));
				Ok("app: a drop (no data / engine died) goes to the warm backup first, then the old recovery", mf.Contains("if (tunnel.HasWarm && await TrySwitchWarm(\"تونل داده رد نمی‌کند\")) return;")
					&& mf.Contains("if (tunnel.HasWarm) { Log(Err.Note(Err.EngineDied, tunnel.Active.Name)); if (await TrySwitchWarm(\"موتور بسته شد\", downFirst: true)) return; }")
					&& Between(mf, "async Task<bool> TrySwitchWarm(", "// ───").Contains("var job = t.SwitchToWarmAsync(new Progress<string>(Log), cts.Token, downFirst); recTask = job;"));
				Ok("app: a warm switch that worked is recorded for this network and resets the health monitor", Between(mf, "async Task<bool> TrySwitchWarm(", "// ───").Contains("TelClient.Engine = a.Name; RecordNet(a);")
					&& Between(mf, "async Task<bool> TrySwitchWarm(", "// ───").Contains("health.Begin(false, healthClock.Elapsed,"));
				Ok("app: data used this session — reset on «اتصال», counted with the speed meter, shown under «مدت اتصال», cleared with the stats",
					mf.Contains("wantConnected = true; usage.Reset();") && mf.Contains("usage.Add(dRx, dTx); stTime.Note = usage.Text;") && mf.Contains("stTime.Note = null;")
					&& !mf.Contains("UiText.Isolate(usage.Text)"));
				Ok("NetWatch: the Wi-Fi name is read again whenever the uplink changes (netsh, off the UI thread)", nw.Contains("if (ok) RefreshSsid(id, name); else ssid = null;") && nw.Contains("NetMemory.ParseSsid(outText, name)")
					&& nw.Contains("internal static string NetKey => NetMemory.Key(uplinkId, Ssid);"));
				Ok("CI: unit-net job runs nettest (net48 + net8) and netmutants, and the universal zip / report wait for it",
					yml.Contains("  unit-net:") && yml.Contains("./tools/suite/both.ps1 tools/nettest/nettest.csproj net-test.log") && yml.Contains("./tools/netmutants.ps1")
					&& Between(yml, "  windows-universal:", "runs-on:").Contains("unit-net") && Between(yml, "  suite-report:", "runs-on:").Contains("unit-net"));
			}

			Console.WriteLine(fail == 0 ? "ALL NET CHECKS OK" : $"{fail} NET CHECK(S) FAILED");
			return fail == 0 ? 0 : 1;
		}
	}
}
