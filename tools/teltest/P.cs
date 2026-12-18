// 0.11.7 telemetry tests (tools/teltest): hidden build id, queue dedupe/rate-limit/cap/batch/backoff/persistence, sanitizer (no IP/host/URL/path),
// silent-disconnect/stall/slow/latency detectors, JSON body. Every block must fail with its feature removed (tools/telmutants.ps1).
using System; using System.Collections.Generic; using System.IO; using System.Linq; using Rah;
static partial class P
{
	internal static int fails;
	internal static void Check(string name, bool ok, string info = "") { Console.WriteLine((ok ? "ok   " : "FAIL ") + name + (ok ? "" : "  " + info)); if (!ok) fails++; }
	static TelEvent E(string code, string eng = "wg", string detail = null) => new TelEvent { Code = code, Engine = eng, Mode = "Auto", Country = "fi", Detail = detail };
	static int Main(string[] args)
	{
		// 1. hidden build id
		Check("build id windows", BuildId.For("0.11.7", BuildId.Windows) == "0.11.7w");
		Check("build id android", BuildId.For("0.11.7", BuildId.Android) == "0.11.7a");
		Check("build id not doubled", BuildId.For("0.11.7w", 'w') == "0.11.7w");
		Check("platform of build", BuildId.PlatformOf("0.11.7w") == "windows" && BuildId.PlatformOf("0.11.7a") == "android" && BuildId.PlatformOf("0.11.6") == null);

		// 2. sanitizer: nothing personal leaves the device
		string raw = "gateway 162.159.192.1:2408 via [2606:4700:d0::a29f:c001]:443 host www.google.com url https://x.y/z?q=1 mail a.b@gmail.com path C:\\Users\\Artin\\AppData\\x.json /data/user/0/com.rahvpn.app/files /storage/emulated/0/Download/Sara-notes/cfg tail sing-box.exe ok";
		string s = Telemetry.Sanitize(raw);
		Check("sanitize ipv4", !s.Contains("162.159"), s);
		Check("sanitize ipv6", !s.Contains("2606:4700"), s);
		Check("sanitize host", !s.Contains("google"), s);
		Check("sanitize url", !s.Contains("x.y/z") && !s.Contains("q=1") && s.Contains("<url>"), s);
		Check("sanitize mail", !s.Contains("gmail") && !s.Contains("a.b@"), s);
		Check("sanitize win path", !s.Contains("Artin"), s);
		Check("sanitize android path", !s.Contains("com.rahvpn.app/files") && !s.Contains("Sara-notes") && !s.Contains("emulated"), s); // REPRO CI 50308532622: a path segment without a dot is only removed by UnixUser
		Check("sanitize keeps engine names", Telemetry.Sanitize("sing-box.exe exited code 1").Contains("sing-box.exe"));
		Check("sanitize keeps persian", Telemetry.Sanitize("روش wg-nat64 بسته شد") == "روش wg-nat64 بسته شد");
		Check("sanitize max 120", Telemetry.Sanitize(new string('x', 500)).Length == 120);
		Check("token strips", Telemetry.Token("wg nat64/<fi>", 32) == "wgnat64fi");

		// 3. dedupe: repeats within 10 min become one event with a count
		var q = new TelQueue(); long t = 1_000_000;
		for (int i = 0; i < 5; i++) q.Add(E("E301"), t + i * 60);
		Check("dedupe repeats", q.Count == 1);
		var b = q.TakeBatch(t + 300); Check("dedupe count", b != null && b[0].Count == 5 && b[0].LastAt == t + 240, b == null ? "null" : b[0].Count + "/" + b[0].LastAt);
		q.Done(true, t + 300);
		q.Add(E("E301"), t + 1000); q.Add(E("E301"), t + 1000 + TelQueue.DedupeSec + 1);
		Check("dedupe window ends", q.Count == 2);
		q.Add(E("E301", "masque"), t + 1001);
		Check("different engine not merged", q.Count == 3);

		// 4. rate limit + E701 for dropped events
		q = new TelQueue();
		for (int i = 0; i < TelQueue.MaxNewPerHour + 5; i++) q.Add(E("E" + (100 + i % 900).ToString("000"), "e" + i), t + i);
		Check("rate limit", q.Count == TelQueue.MaxNewPerHour && q.Dropped == 5, q.Count + "/" + q.Dropped);
		var all = new List<TelEvent>(); List<TelEvent> bb; long now = t + 100;
		while ((bb = q.TakeBatch(now)) != null) { Check("batch size cap", bb.Count <= TelQueue.BatchMax); all.AddRange(bb); q.Done(true, now); }
		var drop = all.FirstOrDefault(x => x.Code == TelCodes.TelemetryDropped);
		Check("dropped reported as E701", drop != null && drop.Count == 5);
		q.Add(E("E200"), t + 3700); Check("rate window slides", q.Count == 1);

		// 5. offline: failed POST → batch back in front, exponential backoff, nothing lost
		q = new TelQueue();
		for (int i = 0; i < 12; i++) q.Add(E("E3" + (10 + i).ToString("00")), t);
		Check("due at 10 events", q.Due(t));
		var b1 = q.TakeBatch(t); q.Done(false, t);
		Check("requeued after failure", q.Count == 12);
		Check("backoff 60s", q.NextTry == t + 60 && !q.Due(t + 59) && q.Due(t + 60), q.NextTry.ToString());
		q.TakeBatch(t + 60); q.Done(false, t + 60); Check("backoff doubles", q.NextTry == t + 60 + 120, q.NextTry.ToString());
		for (int i = 0; i < 20; i++) { q.TakeBatch(t); q.Done(false, t); }
		Check("backoff capped 1h", q.NextTry - t == TelQueue.MaxBackoffSec);
		var bt = q.TakeBatch(t + 99999); Check("order kept (oldest first)", bt[0].Code == "E310");
		q.Done(true, t + 99999); Check("success clears batch", q.Count == 0);

		// 6. flush timing
		q = new TelQueue(); q.Add(E("E301"), t);
		Check("single event waits", !q.Due(t + 10));
		Check("single event sent after 10 min", q.Due(t + TelQueue.FlushAfterSec));
		q = new TelQueue(); q.Add(E(TelCodes.Crash), t); Check("crash sent at once", q.Due(t));

		// 7. cap: offline queue never grows past MaxEvents
		q = new TelQueue();
		for (int h = 0; h < 10; h++) for (int i = 0; i < 60; i++) q.Add(E("E" + (100 + i).ToString("000"), "h" + h), t + h * 3600 + i);
		Check("queue cap", q.Count == TelQueue.MaxEvents && q.Dropped == 600 - TelQueue.MaxEvents, q.Count + "/" + q.Dropped);

		// 8. persistence round trip (crash-safe queue file)
		q = new TelQueue(); q.Add(new TelEvent { Code = "E902", Engine = "x", Detail = "NullReference\tat Foo\nbar", DurMs = 5, Value = 7 }, t); q.Add(E("E301"), t);
		var q2 = new TelQueue(); q2.Load(q.Save(), t + 10);
		var l = q2.TakeBatch(t + 10);
		Check("persist count", l.Count == 2);
		Check("persist fields", l[0].Code == "E902" && l[0].Detail == "NullReference at Foo bar" && l[0].DurMs == 5 && l[0].Value == 7, l[0].Detail);
		var q3 = new TelQueue(); q3.Load(q.Save(), t + 8 * 86400); Check("persist drops week-old", q3.Count == 0);
		var q5 = new TelQueue(); q5.Load(TelQueue.Line(new TelEvent { Code = "E901", Detail = "a\tb\nc\\d", FirstAt = t, LastAt = t }), t);
		var l5 = q5.TakeBatch(t); Check("line escape round trip", l5 != null && l5.Count == 1 && l5[0].Detail == "a\tb\nc\\d", l5 == null ? "null" : l5.Count + ":" + l5[0].Detail);
		var q4 = new TelQueue(); q4.Load("garbage\nE9\tbad\n", t); Check("persist ignores junk", q4.Count == 0);

		// 9. JSON body: hidden build id + device facts, no IP
		var m = new TelMeta { InstallId = "abc12345", Build = BuildId.For("0.11.7", 'w'), Platform = "windows", Os = "Windows", OsVersion = "10.0.22631", Arch = "x64", Net = "wifi" };
		q = new TelQueue(); q.Add(new TelEvent { Code = "E301", Engine = "wg", Mode = "Auto", Country = "fi", DurMs = 1234, Detail = "dead 1.2.3.4" }, t);
		string js = Telemetry.Json(m, q.TakeBatch(t), t);
		Check("json build", js.Contains("\"build\":\"0.11.7w\""), js);
		Check("json fields", js.Contains("\"osVersion\":\"10.0.22631\"") && js.Contains("\"arch\":\"x64\"") && js.Contains("\"net\":\"wifi\"") && js.Contains("\"country\":\"FI\"") && js.Contains("\"durMs\":1234"), js);
		Check("json no ip", !js.Contains("1.2.3.4"), js);
#if NET8_0_OR_GREATER
		try { System.Text.Json.JsonDocument.Parse(Telemetry.Json(m, new[] { new TelEvent { Code = "E901", Detail = "a\"b\\c\u0001", FirstAt = 1, LastAt = 1 } }, 1)); Check("json valid", true); }
		catch (Exception ex) { Check("json valid", false, ex.Message); }
#endif

		// 10. detectors
		var w = new SessionWatch();
		w.Connected(t); Check("silent drop", w.Ended(true, t + 100) == TelCodes.SilentDrop);
		w.Connected(t); w.Noted("E301", t + 90); Check("drop with code not silent", w.Ended(true, t + 100) == null);
		w = new SessionWatch(); w.Connected(t); Check("user disconnect not silent", w.Ended(false, t + 100) == null);
		Check("not connected not silent", w.Ended(true, t + 200) == null);
		Check("stall threshold", Telemetry.StallCode(4.9) == null && Telemetry.StallCode(5) == TelCodes.Stall);
		Check("slow speed", Telemetry.SlowSpeedCode(30) == TelCodes.SlowSpeed && Telemetry.SlowSpeedCode(500) == null && Telemetry.SlowSpeedCode(0) == null);
		Check("slow connect", Telemetry.SlowConnectCode(31) == TelCodes.SlowConnect && Telemetry.SlowConnectCode(8) == null);
		var lw = new LatencyWatch();
		Check("latency streak", lw.Sample(2000) == null && lw.Sample(2000) == null && lw.Sample(2000) == TelCodes.HighLatency && lw.Sample(2000) == null);
		lw.Sample(100); Check("latency streak resets", lw.Sample(2000) == null);

		// 11. the hidden id is never put on screen (UI shows the plain version)
		string form = FindUp("src/app/Rah/MainForm.cs");
		Check("MainForm.cs found", File.Exists(form), form);
		if (File.Exists(form))
		{
			var bad = File.ReadAllLines(form).Where(x => x.Contains("BuildId") && (x.Contains(".Text") || x.Contains("Lbl(") || x.Contains("Log(") || x.Contains("MessageBox"))).ToList();
			Check("build id not in UI", bad.Count == 0, string.Join(" | ", bad));
		}
		More();
		Console.WriteLine(fails == 0 ? "ALL OK" : $"{fails} FAILED");
		return fails == 0 ? 0 : 1;
	}
	static partial void More();
	internal static string FindUp(string rel)
	{
		foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
			for (var d = new DirectoryInfo(start); d != null; d = d.Parent) if (File.Exists(Path.Combine(d.FullName, rel))) return Path.Combine(d.FullName, rel);
		return rel;
	}
}
