// v0.11.0: آزمون واحد «تاخیر» (Latency): قالب نمایش، انتخاب نمونه، و اینکه اندازه‌گیری رفت‌وبرگشت روی اتصال گرم است
// (نه زمان ساخت اتصال تازه / DNS)، بی‌جواب = «—» در مهلت، و پاسخ خطا عدد نمی‌دهد.
using System;
using System.Diagnostics;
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

	/// <summary>سرور HTTP/1.1 کوچک: هر اتصال تازه یک‌بار setupMs تأخیر دارد (شبیه DNS + اتصال تازهٔ موتور از دروازه)، بعد هر درخواست rttMs.</summary>
	static int conns;
	static int Serve(int setupMs, int rttMs, int status, bool silent, CancellationToken ct)
	{
		var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
		_ = Task.Run(async () =>
		{
			ct.Register(() => l.Stop());
			while (!ct.IsCancellationRequested)
			{
				TcpClient c; try { c = await l.AcceptTcpClientAsync(); } catch { return; }
				Interlocked.Increment(ref conns);
				_ = Task.Run(async () =>
				{
					using var _c = c; var s = c.GetStream(); var buf = new byte[4096]; bool first = true; var acc = new StringBuilder();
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
								await Task.Delay(first ? setupMs + rttMs : rttMs); first = false;
								var resp = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} X\r\nContent-Length: 0\r\nConnection: keep-alive\r\n\r\n");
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

	static int Main()
	{
		// ── قالب نمایش ──
		Ok("format timeout", Latency.Format(-1) == "—", Latency.Format(-1));
		Ok("format 0", Latency.Format(0) == "0 ms");
		Ok("format 87", Latency.Format(87) == "87 ms");
		Ok("format 999", Latency.Format(999) == "999 ms");
		Ok("format 1000", Latency.Format(1000) == "1.0 s", Latency.Format(1000));
		Ok("format 2345", Latency.Format(2345) == "2.3 s", Latency.Format(2345));
		Ok("format huge", Latency.Format(18000) == ">9.9 s", Latency.Format(18000));
		// ── انتخاب نمونه ──
		Ok("best min", Latency.Best(new[] { 900, 210, 230 }) == 210);
		Ok("best skips failures", Latency.Best(new[] { -1, 300, -1 }) == 300);
		Ok("best none", Latency.Best(new[] { -1, -1 }) == -1 && Latency.Best(new int[0]) == -1);

		using var cts = new CancellationTokenSource();
		// ── اتصال تازه گران (۸۰۰ms)، رفت‌وبرگشت ۱۰۰ms: نتیجه باید ≈۱۰۰ باشد، نه ۹۰۰ (رفتار قبلی) ──
		conns = 0;
		int port = Serve(800, 100, 204, false, cts.Token);
		var ms = Latency.MeasureAsync(1, 3000, $"http://127.0.0.1:{port}/generate_204").Result;
		Ok("warm RTT, not connection setup", ms >= 90 && ms < 400, $"{ms} ms, connections {conns}");
		Ok("keep-alive: one connection for all samples", conns == 1, $"connections {conns}");
		// تیک بعدی همان اتصال (همان gen): بدون هزینهٔ اتصال تازه
		var ms2 = Latency.MeasureAsync(1, 3000, $"http://127.0.0.1:{port}/generate_204", 1).Result;
		Ok("next tick reuses the warm connection", ms2 >= 90 && ms2 < 400 && conns == 1, $"{ms2} ms, connections {conns}");
		// اتصال تازه (gen دیگر) کلاینت را عوض می‌کند
		Latency.MeasureAsync(2, 3000, $"http://127.0.0.1:{port}/generate_204", 1).Wait();
		Ok("new connection generation drops the old client", conns == 2, $"connections {conns}");
		// ── بی‌جواب: ‎-1 («—») و در مهلت، نه عدد بزرگ ──
		int sp = Serve(0, 0, 204, true, cts.Token);
		var sw = Stopwatch.StartNew();
		var t = Latency.MeasureAsync(3, 700, $"http://127.0.0.1:{sp}/generate_204").Result;
		Ok("silent server -> -1", t == -1, $"{t}");
		Ok("gives up after two timeouts", sw.ElapsedMilliseconds < 2500, $"{sw.ElapsedMilliseconds} ms");
		// ── پاسخ خطا (مثلاً صفحهٔ مسدودی 403) عدد تاخیر نمی‌دهد ──
		int ep = Serve(0, 0, 403, false, cts.Token);
		Ok("error status -> -1", Latency.MeasureAsync(4, 1000, $"http://127.0.0.1:{ep}/generate_204").Result == -1);
		// ── بسته (اتصال رد شد) ──
		var dead = new TcpListener(IPAddress.Loopback, 0); dead.Start(); int dp = ((IPEndPoint)dead.LocalEndpoint).Port; dead.Stop();
		Ok("refused -> -1", Latency.MeasureAsync(5, 1000, $"http://127.0.0.1:{dp}/").Result == -1);
		Latency.Reset();
		cts.Cancel();
		Console.WriteLine(fail == 0 ? "LATENCY TEST OK" : $"LATENCY TEST FAILED ({fail})");
		return fail == 0 ? 0 : 1;
	}
} }
