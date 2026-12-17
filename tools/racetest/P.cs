// 0.11.4-test: آزمون مسابقهٔ دو مرحله‌ای (RaceJudge + RaceProbe).
// REPRO: قبلاً اولین روشِ وصل‌شده برنده بود؛ این آزمون با آن منطق (و با جهش‌های tools/racemutants.ps1) شکست می‌خورد.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah { static class P {
	static int fail;
	static void Ok(string name, bool cond, string detail = "")
	{
		Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
		if (!cond) fail++;
	}
	static List<int> Rep(int ms, int n) => Enumerable.Repeat(ms, n).ToList();
	static TimeSpan S(double s) => TimeSpan.FromSeconds(s);

	/// <summary>سرور HTTP/1.1 محلی: هر پاسخ بعد از rttMs؛ silent = هرگز جواب نمی‌دهد.</summary>
	static int Http(int rttMs, bool silent, CancellationToken ct)
	{
		var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
		ct.Register(() => { try { l.Stop(); } catch { } });
		_ = Task.Run(async () =>
		{
			while (!ct.IsCancellationRequested)
			{
				TcpClient c; try { c = await l.AcceptTcpClientAsync(); } catch { return; }
				_ = Task.Run(async () =>
				{
					using var _c = c; var s = c.GetStream(); var buf = new byte[4096]; var acc = new StringBuilder();
					try
					{
						while (true)
						{
							int n = await s.ReadAsync(buf, 0, buf.Length); if (n <= 0) return;
							acc.Append(Encoding.ASCII.GetString(buf, 0, n));
							while (acc.ToString().Contains("\r\n\r\n"))
							{
								var all = acc.ToString(); int e = all.IndexOf("\r\n\r\n"); acc.Clear().Append(all.Substring(e + 4));
								if (silent) { await Task.Delay(-1, ct); return; }
								await Task.Delay(rttMs);
								var resp = Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nConnection: keep-alive\r\n\r\n");
								await s.WriteAsync(resp, 0, resp.Length);
							}
						}
					}
					catch { }
				});
			}
		});
		return ((IPEndPoint)l.LocalEndpoint).Port;
	}

	/// <summary>SOCKS5 ساختگی که CONNECT را فوراً تأیید می‌کند (مثل موتورهایی که قبل از اتصال واقعی جواب می‌دهند) و همه را به backend می‌برد.</summary>
	static int Socks(int backend, CancellationToken ct)
	{
		var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
		ct.Register(() => { try { l.Stop(); } catch { } });
		_ = Task.Run(async () =>
		{
			while (!ct.IsCancellationRequested)
			{
				TcpClient c; try { c = await l.AcceptTcpClientAsync(); } catch { return; }
				_ = Task.Run(async () =>
				{
					using var _c = c; var s = c.GetStream(); var b = new byte[300];
					try
					{
						await s.ReadAsync(b, 0, 3); await s.WriteAsync(new byte[] { 5, 0 }, 0, 2);
						int n = await s.ReadAsync(b, 0, 4); int rest = b[3] == 1 ? 6 : b[3] == 4 ? 18 : -1;
						if (rest < 0) { await s.ReadAsync(b, 0, 1); rest = b[0] + 2; }
						int got = 0; while (got < rest) got += await s.ReadAsync(b, 0, rest - got);
						await s.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 0 }, 0, 10);
						using var up = new TcpClient(); await up.ConnectAsync(IPAddress.Loopback, backend); var us = up.GetStream();
						var a = s.CopyToAsync(us); var z = us.CopyToAsync(s);
						await Task.WhenAny(a, z);
					}
					catch { }
				});
			}
		});
		return ((IPEndPoint)l.LocalEndpoint).Port;
	}

	static int Main()
	{
		// ── REPRO: اولین وصل‌شده کند است، سومی سریع؛ برنده باید سریع‌ترین باشد ──
		{
			var j = new RaceJudge(false);
			var slow = j.Connected("gool", false, S(1)); slow.Ping = 450;
			var fast = j.Connected("wg", false, S(6)); fast.Ping = 90;
			var mid = j.Connected("masque", false, S(7)); mid.Ping = 120;
			Ok("phase1 lasts 9 s even when one method connects at 1 s", j.Phase1End == S(9), j.Phase1End?.ToString());
			var f = j.PickFinalists();
			Ok("finalists = top 3 by ping", f.Count == 3 && f[0] == fast && f[1] == mid && f[2] == slow, string.Join(",", f.Select(e => e.Name)));
			j.Scored(slow, Rep(420, 12)); j.Scored(fast, Rep(110, 14)); j.Scored(mid, Rep(140, 13));
			var w = j.Winner(f);
			Ok("REPRO winner is the fastest, not the first connected", w == fast, w?.Name);
		}
		// ── یک بهترین برای هر خانواده (WireGuard: wg / wg-nat64 / wg-psiphon) ──
		{
			var j = new RaceJudge(false);
			var a = j.Connected("wg", false, S(2)); a.Ping = 300;
			var b = j.Connected("wg-nat64-de", true, S(3)); b.Ping = 80;
			var c = j.Connected("wg-psiphon", true, S(4)); c.Ping = 200;
			var d = j.Connected("masque-h3", false, S(5)); d.Ping = 250;
			var e = j.Connected("warp-psiphon", true, S(5)); e.Ping = 100;
			var g = j.Connected("psiphon-cdn", true, S(8)); g.Ping = 400;
			var h = j.Connected("direct-pure", false, S(8)); h.Ping = 500;
			var f = j.PickFinalists();
			Ok("family grouping", RaceJudge.Family("wg-nat64-de") == "WireGuard" && RaceJudge.Family("warp-psiphon") == "MASQUE" && RaceJudge.Family("gool-classic") == "Gool" && RaceJudge.Family("outline-psiphon") == "Outline");
			Ok("one best per family, then top 3", f.Count == 3 && f[0] == b && f[1] == e && f[2] == g, string.Join(",", f.Select(x => x.Name)));
		}
		// ── هیچ‌کس تا ۹ ثانیه وصل نشد: ۳ ثانیه بعد از اولی ──
		{
			var j = new RaceJudge(false);
			Ok("no phase1 end before any connect", j.Phase1End == null);
			j.Connected("psiphon", true, S(20));
			Ok("late first connect → +3 s", j.Phase1End == S(23), j.Phase1End?.ToString());
		}
		// ── پایداری: کم‌تأخیر ولی پرخطا می‌بازد ──
		{
			var j = new RaceJudge(false);
			var flaky = j.Connected("wg", false, S(1)); flaky.Ping = 50;
			var steady = j.Connected("masque", false, S(2)); steady.Ping = 70;
			var fl = new List<int> { 60, -1, 55, -1, -1, 58, -1, -1 };
			j.Scored(flaky, fl); j.Scored(steady, Rep(150, 10));
			Ok("flaky (<60% ok) is unstable", !flaky.Stable && steady.Stable);
			Ok("stable beats flaky", j.Winner(new List<RaceJudge.Entry> { flaky, steady }) == steady);
			double jit = RaceJudge.DelayScore(new List<int> { 100, 100, 100, 100, 100, 100, 100, 100, 100, 900 }, out _, out int med);
			double calm = RaceJudge.DelayScore(Rep(160, 10), out _, out _);
			Ok("jitter is penalised", med == 100 && jit > calm, $"jit={jit} calm={calm}");
			Ok("one lost request costs more than a few ms", RaceJudge.DelayScore(new List<int> { 100, 100, 100, 100, 100, 100, 100, 100, 100, -1 }, out _, out _) > RaceJudge.DelayScore(Rep(120, 10), out _, out _));
			Ok("no samples = unstable", double.IsPositiveInfinity(RaceJudge.DelayScore(new List<int>(), out _, out _)));
		}
		// ── همه ناپایدار: بهترین پینگ ──
		{
			var j = new RaceJudge(false);
			var a = j.Connected("wg", false, S(1)); a.Ping = 300;
			var b = j.Connected("masque", false, S(2)); b.Ping = 90;
			j.Scored(a, Rep(-1, 4)); j.Scored(b, Rep(-1, 4));
			Ok("all unstable → best ping", j.Winner(new List<RaceJudge.Entry> { a, b }) == b);
		}
		// ── خودکار: خروجی غیرایرانی تا ۱٫۵ برابر ──
		{
			var j = new RaceJudge(true);
			var ir = j.Connected("wg", false, S(1)); ir.Ping = 60;
			var fo = j.Connected("wg-psiphon", true, S(3)); fo.Ping = 200;
			Ok("auto: foreign variant competes as its own group", ir.Group != fo.Group);
			j.Scored(ir, Rep(100, 10)); j.Scored(fo, Rep(140, 10));
			Ok("auto: foreign within 1.5x wins", j.Winner(new List<RaceJudge.Entry> { ir, fo }) == fo);
			j.Scored(fo, Rep(400, 10));
			Ok("auto: foreign 4x slower loses", j.Winner(new List<RaceJudge.Entry> { ir, fo }) == ir);
			var k = new RaceJudge(false);
			var x = k.Connected("wg", false, S(1)); var y = k.Connected("wg-psiphon", true, S(2));
			k.Scored(x, Rep(100, 10)); k.Scored(y, Rep(140, 10));
			Ok("manual mode: no foreign bonus", k.Winner(new List<RaceJudge.Entry> { x, y }) == x);
		}
		// ── سنجش واقعی از داخل SOCKS ──
		using (var cts = new CancellationTokenSource())
		{
			var ct = cts.Token;
			int fastHttp = Http(30, false, ct), slowHttp = Http(300, false, ct), deadHttp = Http(0, true, ct);
			int fastS = Socks(fastHttp, ct), slowS = Socks(slowHttp, ct), deadS = Socks(deadHttp, ct);
			int pf = RaceProbe.PingAsync(fastS, ct).Result, ps = RaceProbe.PingAsync(slowS, ct).Result;
			Ok("ping waits for the real answer (instant SOCKS CONNECT ≠ 0 ms)", pf >= 25 && pf < 250, $"{pf} ms");
			Ok("ping ranks slow tunnel slower", ps >= 280 && ps > pf, $"{ps} ms");
			var sw = Stopwatch.StartNew();
			int pd = RaceProbe.PingAsync(deadS, ct, timeoutMs: 600).Result;
			Ok("silent tunnel ping = -1 within timeouts", pd == -1 && sw.ElapsedMilliseconds < 2500, $"{pd} in {sw.ElapsedMilliseconds} ms");
			sw.Restart();
			var df = RaceProbe.DelayTestAsync(fastS, 1500, ct, "test.local", 80, false, "/generate_204", 800, 20).Result;
			long took = sw.ElapsedMilliseconds;
			Ok("delay test samples the tunnel repeatedly", df.Count >= 5 && df.All(v => v >= 25 && v < 250), string.Join(",", df));
			Ok("delay test respects its duration", took < 1500 + 900, $"{took} ms");
			var dd = RaceProbe.DelayTestAsync(deadS, 1500, ct, "test.local", 80, false, "/generate_204", 400, 20).Result;
			Ok("silent tunnel = lost samples", dd.Count >= 1 && dd.All(v => v < 0), string.Join(",", dd));
			// کامل: کند زود وصل شد، سریع دیر؛ داور با سنجش واقعی سریع را برمی‌گزیند
			var j = new RaceJudge(false);
			var eSlow = j.Connected("gool", false, S(0.5)); eSlow.Ping = ps;
			var eFast = j.Connected("wg", false, S(7)); eFast.Ping = pf;
			var eDead = j.Connected("masque", false, S(8)); eDead.Ping = pd;
			var fin = j.PickFinalists();
			var t = fin.ToDictionary(e => e, e => RaceProbe.DelayTestAsync(e == eSlow ? slowS : e == eFast ? fastS : deadS, 1500, ct, "test.local", 80, false, "/generate_204", 800, 20));
			Task.WaitAll(t.Values.ToArray());
			foreach (var kv in t) j.Scored(kv.Key, kv.Value.Result);
			var w = j.Winner(fin);
			Ok("end-to-end: measured fastest wins over first connected", w == eFast, w?.Name);
			cts.Cancel();
		}
		Console.WriteLine(fail == 0 ? "ALL RACE TESTS PASSED" : $"{fail} FAILED");
		return fail == 0 ? 0 : 1;
	}
} }
