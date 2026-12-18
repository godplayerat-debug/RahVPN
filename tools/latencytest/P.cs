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

	static string Root()
	{
		var d = new System.IO.DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
		while (d != null && !System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "src/app/Rah/MainForm.cs"))) d = d.Parent;
		return d?.FullName ?? ".";
	}
	static int Main()
	{
		// ── قالب نمایش ──
		// 0.11.6 fix: بی‌جواب = «جواب نداد» (قبلاً «—»، همان نمایش «هنوز سنجیده نشده»)
		Ok("REPRO format timeout = «جواب نداد», not a dash", Latency.Format(-1) == "جواب نداد" && Latency.NoAnswer != Latency.NotMeasured, Latency.Format(-1));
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
		Ok("gives up after two timeouts (first sample: setup grace)", sw.ElapsedMilliseconds < Latency.FirstSampleTimeoutMs + 700 + 1500, $"{sw.ElapsedMilliseconds} ms");
		// ── 0.11.6 fix (مورد ۳): اتصال تازه از داخل موتور (DNS + دروازهٔ NAT64 / Psiphon + TLS) بیشتر از مهلت هر نمونه طول می‌کشد ──
		// REPRO: قبلاً نمونهٔ اول timeout می‌شد، اتصال دور ریخته می‌شد، نمونهٔ دوم دوباره هزینهٔ اتصال تازه → همیشه «جواب نداد»
		conns = 0;
		int slow = Serve(2500, 120, 204, false, cts.Token);
		var sm = Latency.MeasureAsync(6, 2000, $"http://127.0.0.1:{slow}/generate_204").Result;
		Ok("REPRO slow connection setup (2.5 s > 2 s per-sample timeout) still yields the warm RTT", sm >= 100 && sm < 600, $"{sm} ms, connections {conns}");
		Ok("engine methods (direct/outline over NAT64/Psiphon) are measured over HTTPS (port 80 is Host-filtered, no SNI for the TLS strategies)",
			Latency.UrlFor(true).StartsWith("https://") && Latency.UrlFor(true).EndsWith("/generate_204") && Latency.UrlFor(false) == Latency.DefaultUrl);
		// 0.11.6 fix (مورد ۲): REPRO ترکیبی — 0.11.3/ff4c914 برای حالت ترکیبی (موتور rah-outline، Outline=true و Hybrid=true) هنوز HTTP:80 بود
		Ok("REPRO Hybrid latency probe is HTTPS too (was plain HTTP:80 — no SNI for the Google route, port 80 filtered)",
			Latency.UrlFor(true, true) == Latency.HttpsUrl && Latency.UrlFor(false, true) == Latency.HttpsUrl, Latency.UrlFor(true, true));
		Ok("engine methods HTTPS, aether methods (WireGuard/MASQUE/Psiphon) keep plain HTTP", Latency.UrlFor(true, false) == Latency.HttpsUrl && Latency.UrlFor(false, false) == Latency.DefaultUrl);
		{
			string mf = System.IO.File.ReadAllText(System.IO.Path.Combine(Root(), "src/app/Rah/MainForm.cs"));
			Ok("the app asks UrlFor with the hybrid flag (wiring)", mf.Contains("Latency.UrlFor(tunnel?.Active?.Outline == true, tunnel?.Active?.Hybrid == true)") && !mf.Contains("Hybrid: false })"));
		}
		// ── پاسخ خطا (مثلاً صفحهٔ مسدودی 403) عدد تاخیر نمی‌دهد ──
		int ep = Serve(0, 0, 403, false, cts.Token);
		Ok("error status -> -1", Latency.MeasureAsync(4, 1000, $"http://127.0.0.1:{ep}/generate_204").Result == -1);
		// ── بسته (اتصال رد شد) ──
		var dead = new TcpListener(IPAddress.Loopback, 0); dead.Start(); int dp = ((IPEndPoint)dead.LocalEndpoint).Port; dead.Stop();
		Ok("refused -> -1", Latency.MeasureAsync(5, 1000, $"http://127.0.0.1:{dp}/").Result == -1);
		// ── 0.11.6 fix (مورد ۴): بایت‌های آزمون دقیق شمرده و از شمارنده‌های TUN کم می‌شوند (به‌جای آستانهٔ اندازه) ──
		{
			long srvIn = 0, srvOut = 0; var done = new ManualResetEventSlim();
			var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int bp = ((IPEndPoint)l.LocalEndpoint).Port;
			_ = Task.Run(async () =>
			{
				using var c = await l.AcceptTcpClientAsync(); var st = c.GetStream(); var buf = new byte[4096]; var acc = new StringBuilder();
				for (int k = 0; k < 2; k++)
				{
					while (!acc.ToString().Contains("\r\n\r\n")) { int n = await st.ReadAsync(buf, 0, buf.Length); if (n <= 0) return; Interlocked.Add(ref srvIn, n); acc.Append(Encoding.ASCII.GetString(buf, 0, n)); }
					acc.Clear();
					var body = new string('x', 3000 + k * 5000);
					var resp = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: keep-alive\r\n\r\n{body}");
					await st.WriteAsync(resp, 0, resp.Length); Interlocked.Add(ref srvOut, resp.Length);
				}
				done.Set();
				await Task.Delay(500);
			});
			ProbeLedger.Reset();
			var pc = ProbeHttp.OpenAsync(new Uri($"http://127.0.0.1:{bp}/x"), CancellationToken.None).Result;
			var r1 = pc.GetAsync("/x", true, CancellationToken.None).Result; var r2 = pc.GetAsync("/y", true, CancellationToken.None).Result;
			done.Wait(3000);
			long payload = pc.Counter.BytesRead + pc.Counter.BytesWritten;
			Ok("REPRO probe payload counted exactly (both directions, keep-alive, two requests)", r1.Status == 200 && r2.Body.Length == 8000 && pc.Counter.BytesRead == Interlocked.Read(ref srvOut) && pc.Counter.BytesWritten == Interlocked.Read(ref srvIn),
				$"read {pc.Counter.BytesRead}/{srvOut}, written {pc.Counter.BytesWritten}/{srvIn}");
			long led = ProbeLedger.Take();
			long expect = ProbeLedger.OpenClose(false) + ProbeLedger.Wire(pc.Counter.BytesRead, false) + ProbeLedger.Wire(pc.Counter.BytesWritten, false);
			Ok("ledger = exact payload + packet headers (estimate: 40 B per 1460 B segment + ACKs) + TCP open/close", led == expect && led > payload && led < payload * 1.1 + 400, $"ledger {led}, expected {expect}, payload {payload}");
			Ok("ledger emptied by Take (each byte subtracted once)", ProbeLedger.Take() == 0);
			pc.Dispose(); l.Stop();
			// TUN ثانیهٔ بی‌کار با فقط آزمون‌ها: سرعت 0 (قبلاً چند Kb/s)؛ ترافیک کاربر + آزمون: فقط ترافیک کاربر
			Ok("REPRO idle tunnel with only the app's probes → speed 0 (was the probe bytes)", ProbeLedger.Exclude(14200, 14100, 14300) == (0L, 0L));
			Ok("user traffic keeps its bytes, probe bytes subtracted from both TUN counters", ProbeLedger.Exclude(520000, 515000, 20000) == (500000L, 495000L) && ProbeLedger.Exclude(-5, 10, 0) == (0L, 10L));
			string root = Root();
			string tc = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src/app/Rah/TunCheck.cs")), mf2 = System.IO.File.ReadAllText(System.IO.Path.Combine(root, "src/app/Rah/MainForm.cs"));
			Ok("wiring: in-tunnel probes (watchdog, exit refresh, post-TUN verify) go through the counting client", tc.Contains("await ProbeHttp.OnceAsync(u, timeoutMs, ct)") && !tc.Contains("new System.Net.Http.HttpClient(handler)"));
			Ok("wiring: the meter and LinkHealth get TUN bytes minus probe bytes", mf2.Contains("long probe = ProbeLedger.Take();") && mf2.Contains("ProbeLedger.Exclude(st.BytesReceived - lastRx, st.BytesSent - lastTx, probe)")
				&& mf2.IndexOf("meter.Next(tRx, tTx,") > mf2.IndexOf("ProbeLedger.Exclude(") && mf2.IndexOf("health.Traffic(Math.Max(tRx, dRx), Math.Max(tTx, dTx), secs);") > mf2.IndexOf("ProbeLedger.Exclude("));
		}
		// ── HTTPS واقعی با همان کلاینت (اطلاعاتی؛ شبکهٔ CI/کامپیوتر) ──
		try
		{
			var once = ProbeHttp.OnceAsync("https://www.gstatic.com/generate_204", 8000, CancellationToken.None).Result;
			Console.WriteLine($"INFO real HTTPS generate_204 via ProbeHttp: HTTP {once.Status}");
		}
		catch (Exception ex) { Console.WriteLine("INFO real HTTPS via ProbeHttp unavailable: " + ex.GetBaseException().GetType().Name); }
		Latency.Reset();
		cts.Cancel();
		Console.WriteLine(fail == 0 ? "LATENCY TEST OK" : $"LATENCY TEST FAILED ({fail})");
		return fail == 0 ? 0 : 1;
	}
} }
