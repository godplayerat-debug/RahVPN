// 0.12.2-pro-panels part 4 (owner field log 2026-12-23 18:10–18:28, Windows 0.12.2+0b4965a): «کانفیگ‌های BPB» stage 1 8/8 then stage 2 0/8 → E139 with
// no reason in the log (2e8a579 had 8/8 on the same panel; no stage-2 code changed in between), and an «اتصال» that was silent for 15 min and then
// ended in E102 (the PC slept). Covered here: the stage-2 failure reasons (FreeProbe.Fail / WhyText / WhySummary, log line + «انتخاب کانفیگ» row),
// FreeProbe.BpbProbeAsync (the non-Cloudflare 204 is enough; the Cloudflare trace only adds the exit country), the BPB scan's own port range +
// FreeConfig.PickScanBase, BPB downloads without Cloudflare hosts (RaceProbe.BpbBwTargets), SuspendWatch, and the stamped log (MainForm.LogAt).
// Mutants: tools/promutants.ps1 (FreeConfigScan.cs / FreeConfig.cs / BpbPanel.cs / RaceProbe.cs / RaceJudge.cs compiled in; Engines.cs / MainForm.cs text).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah
{
	static partial class P
	{
		/// <summary>How a fake SOCKS5 server misbehaves (one per stage-2 failure reason).</summary>
		enum Bad { RefuseMethod, RefuseConnect, CloseAfterConnect, Silent, Status403, Only204, Only204Late }

		/// <summary>SOCKS5 server on 127.0.0.1 that fails in one way (<see cref="Bad"/>); never closes unless the way says so.</summary>
		sealed class BadSocks : IDisposable
		{
			readonly TcpListener l = new(IPAddress.Loopback, 0); readonly List<TcpClient> keep = new(); internal int Port; internal int Requests;
			internal BadSocks(Bad how, int lateMs = 0)
			{
				l.Start(); Port = ((IPEndPoint)l.LocalEndpoint).Port;
				_ = Task.Run(async () =>
				{
					while (true)
					{
						TcpClient c; try { c = await l.AcceptTcpClientAsync(); } catch { return; }
						lock (keep) keep.Add(c);
						_ = Task.Run(async () =>
						{
							try
							{
								var s = c.GetStream(); var b = new byte[4096];
								int n = 0; while (n < 3) { int k = await s.ReadAsync(b, n, b.Length - n); if (k <= 0) return; n += k; }
								if (how == Bad.RefuseMethod) { await s.WriteAsync(new byte[] { 5, 0xFF }); await Task.Delay(-1); }
								await s.WriteAsync(new byte[] { 5, 0 });
								n = 0; while (n < 5) { int k = await s.ReadAsync(b, n, b.Length - n); if (k <= 0) return; n += k; }
								int need = b[3] == 3 ? 5 + b[4] + 2 : b[3] == 1 ? 10 : 22;
								while (n < need) { int k = await s.ReadAsync(b, n, need - n); if (k <= 0) return; n += k; }
								if (how == Bad.RefuseConnect) { await s.WriteAsync(new byte[] { 5, 5, 0, 1, 0, 0, 0, 0, 0, 0 }); await Task.Delay(-1); }
								await s.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 80 });
								if (how == Bad.CloseAfterConnect) { c.Close(); return; }
								var req = new StringBuilder();
								while (!req.ToString().Contains("\r\n\r\n")) { int k = await s.ReadAsync(b, 0, b.Length); if (k <= 0) return; req.Append(Encoding.ASCII.GetString(b, 0, k)); }
								Interlocked.Increment(ref Requests);
								bool is204 = req.ToString().Contains("GET /generate_204 ") && req.ToString().Contains("Host: www.gstatic.com");
								if (how == Bad.Status403) await s.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\nContent-Length: 5\r\n\r\nnope!"));
								else if ((how == Bad.Only204 || how == Bad.Only204Late) && is204)
								{
									if (how == Bad.Only204Late) await Task.Delay(lateMs);
									await s.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\n\r\n"));
								}
								await Task.Delay(-1); // like a BPB worker: never closes (Silent: never answers either)
							}
							catch { }
						});
					}
				});
			}
			public void Dispose() { try { l.Stop(); } catch { } lock (keep) foreach (var c in keep) try { c.Close(); } catch { } }
		}
		static int DeadPort() { var t = new TcpListener(IPAddress.Loopback, 0); t.Start(); int p = ((IPEndPoint)t.LocalEndpoint).Port; t.Stop(); return p; }
		const string OneBpb = "vless://11111111-2222-4333-8444-555555555555@104.16.1.1:443?encryption=none&security=tls&sni=a.workers.dev&type=ws&host=a.workers.dev&path=%2Fvl%2Fx#1";

		static async Task Pro4(string root)
		{
			Console.WriteLine("── stage 2: why a probe got no answer (field log 18:26, 0/8 without a reason) ──");
			{
				async Task<string> TraceWhy(Bad? how, int ms = 1500)
				{
					if (how == null) return (await FreeProbe.TraceAsync(DeadPort(), 5000, CancellationToken.None)).Loc; // Windows retries a refused local connect for ~2 s
					using var s = new BadSocks(how.Value);
					var r = await FreeProbe.TraceAsync(s.Port, ms, CancellationToken.None);
					return r.Ms < 0 ? r.Loc : "answered " + r.Loc;
				}
				var socks = await TraceWhy(null);
				Ok("nothing listens on the scan port → «socks» (Xray of the scan not there / port of another program)", socks == "!socks" && FreeProbe.WhyText(socks).Contains("پورت محلی"), socks ?? "null");
				var m = await TraceWhy(Bad.RefuseMethod);
				Ok("SOCKS method refused → «xray»", m == "!xray" && FreeProbe.WhyText(m).Contains("رد کرد"), m ?? "null");
				var rc = await TraceWhy(Bad.RefuseConnect);
				Ok("SOCKS CONNECT refused → «xray»", rc == "!xray", rc ?? "null");
				var cl = await TraceWhy(Bad.CloseAfterConnect);
				Ok("server side closed without an answer (wrong UUID / path, worker blocked) → «closed»", cl == "!closed" && FreeProbe.WhyText(cl).Contains("بی‌جواب بست"), cl ?? "null");
				var sw = System.Diagnostics.Stopwatch.StartNew();
				var si = await TraceWhy(Bad.Silent, 1200);
				Ok("no answer in time (dead proxy IP, filtered route) → «timeout», within the time given", si == "!timeout" && FreeProbe.WhyText(si).Contains("مهلت") && sw.ElapsedMilliseconds < 3000, $"{si} {sw.ElapsedMilliseconds} ms");
				sw.Restart();
				var st = await TraceWhy(Bad.Status403, 2500);
				Ok("HTTP 403 from a worker that keeps the socket open → «http 403» at once, not a timeout", st == "!http 403" && FreeProbe.WhyText(st).Contains("HTTP 403") && sw.ElapsedMilliseconds < 1500, $"{st} {sw.ElapsedMilliseconds} ms");
				using (var s = new BadSocks(Bad.Status403))
				{
					var g = await FreeProbe.Gen204WhyAsync(s.Port, 1500, CancellationToken.None);
					Ok("204 check: another status → «http NNN»", g.Ms < 0 && g.Why == "http 403", g.Why ?? "null");
				}
				using (var s = new BadSocks(Bad.Silent))
				{
					using var outer = new CancellationTokenSource(600);
					var g = await FreeProbe.Gen204WhyAsync(s.Port, 5000, outer.Token);
					Ok("cut by the stage's own deadline → «timeout» (never «closed»)", g.Ms < 0 && g.Why == "timeout", g.Why ?? "null");
				}
				Ok("WhyText: not a failure code → null", FreeProbe.WhyText(null) == null && FreeProbe.WhyText("DE") == null && FreeProbe.WhyText("!") == null && FreeProbe.Fail("x") == "!x" && FreeProbe.IsFail("!x") && !FreeProbe.IsFail("CF"));
				var both = FreeProbe.WhyText("!204:timeout|trace:closed");
				Ok("WhyText: 204 side and trace side named", both == "204 گوگل: در مهلت جوابی نیامد؛ trace کلادفلر: سرور اتصال را بی‌جواب بست", both ?? "null");
				var sum = FreeConfigScan.WhySummary(new[] { "!timeout", "!closed", "!timeout", null, "DE" });
				Ok("WhySummary: counted, most frequent first, a missing code = «بی‌جواب»", sum == "2× در مهلت جوابی نیامد، 1× بی‌جواب، 1× سرور اتصال را بی‌جواب بست", sum ?? "null");
				Ok("WhySummary: nothing → null", FreeConfigScan.WhySummary(new string[0]) == null && FreeConfigScan.WhySummary(null) == null);
			}

			Console.WriteLine("── BPB stage-2 probe: the non-Cloudflare 204 decides ──");
			{
				using (var s = new BadSocks(Bad.Only204))
				{
					var sw = System.Diagnostics.Stopwatch.StartNew();
					var r = await FreeProbe.BpbProbeAsync(s.Port, 4000, BpbPanel.WorkerLoc, CancellationToken.None);
					Ok("REPRO 18:26: 204 answers, the Cloudflare trace never does (proxy IP dead) → passes with the worker's exit «CF»", r.Ms >= 0 && r.Loc == "CF" && sw.ElapsedMilliseconds < 4000, $"{r.Ms} {r.Loc} {sw.ElapsedMilliseconds} ms");
				}
				using (var s = new FakeSocks(q => q.Contains("GET /generate_204 ") ? Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\n\r\n") : Http("200 OK", TraceBody)))
				{
					var r = await FreeProbe.BpbProbeAsync(s.Port, 4000, BpbPanel.WorkerLoc, CancellationToken.None);
					Ok("both answer → the trace's exit country", r.Ms >= 0 && r.Loc == "DE", $"{r.Ms} {r.Loc}");
				}
				using (var s = new BadSocks(Bad.Silent))
				{
					var r = await FreeProbe.BpbProbeAsync(s.Port, 1200, BpbPanel.WorkerLoc, CancellationToken.None);
					Ok("neither answers → failure code with both sides", r.Ms < 0 && r.Loc == "!204:timeout|trace:timeout", r.Loc ?? "null");
				}
				{
					var r = await FreeProbe.BpbProbeAsync(DeadPort(), 5000, BpbPanel.WorkerLoc, CancellationToken.None);
					Ok("scan port dead → «socks» on both sides", r.Ms < 0 && r.Loc == "!204:socks|trace:socks", r.Loc ?? "null");
				}
				using (var s = new BadSocks(Bad.Status403))
				{
					var r = await FreeProbe.BpbProbeAsync(s.Port, 1500, BpbPanel.WorkerLoc, CancellationToken.None);
					Ok("worker answers 403 to both → «http 403» named", r.Ms < 0 && FreeProbe.WhyText(r.Loc) == "204 گوگل: جواب HTTP 403؛ trace کلادفلر: جواب HTTP 403", r.Loc ?? "null");
				}
			}

			Console.WriteLine("── stage 2 through the real probe: reason in the log line and the «انتخاب کانفیگ» row ──");
			foreach (var (how, want) in new (Bad?, string)[] { (Bad.CloseAfterConnect, "سرور اتصال را بی‌جواب بست"), (Bad.Status403, "جواب HTTP 403"), (null, "Xray اسکن روی پورت محلی در دسترس نبود") })
			{
				BadSocks s = how != null ? new BadSocks(how.Value) : null;
				try
				{
					int port = s?.Port ?? DeadPort(); var probed = new List<int>();
					var sio = new FreeConfigScan.Io
					{
						Dir = Tmp("why"), Get = (u, ms, ct) => Task.FromResult<string>(null), Handshake = (h, p, sni, ms, ct) => Task.FromResult(20), StartXray = (c, l) => null,
						Probe = (p, ms, ct) => { lock (probed) probed.Add(p); return FreeProbe.BpbProbeAsync(p, Math.Min(ms, how == null ? 5000 : 1200), BpbPanel.WorkerLoc, ct); },
						Download = (p, ms, ct) => Task.FromResult((0L, 0)), ScanBase = port, PortFree = _ => true,
					};
					var o = await FreeConfigScan.RunAsync(sio, "", FreeConfig.For(15, 0, false), CancellationToken.None, FreeConfig.ParseAll(OneBpb), 2);
					var line = o.Lines.FirstOrDefault(x => x.Contains("علت جواب نگرفتن مرحلهٔ ۲")) ?? "";
					Ok($"{how?.ToString() ?? "no scan xray"}: log «علت جواب نگرفتن مرحلهٔ ۲: 1× …{want}»", line.Contains("1× ") && line.Contains(want), line);
					Ok($"{how?.ToString() ?? "no scan xray"}: row reason «از داخل Xray جواب نداد (… {want})»", o.Tried.Count == 1 && o.Tried[0].Ms < 0 && o.Tried[0].Why.StartsWith("از داخل Xray جواب نداد (") && o.Tried[0].Why.Contains(want), o.Tried.FirstOrDefault().Why ?? "");
					Ok($"{how?.ToString() ?? "no scan xray"}: probes went to the scan's own port", probed.Count > 0 && probed.All(p => p == port), string.Join(",", probed));
				}
				finally { s?.Dispose(); }
			}
			{
				// stage 2 ended early with enough configs: the probes cut then are not failures
				int calls = 0;
				var sio = new FreeConfigScan.Io
				{
					Dir = Tmp("why"), Get = (u, ms, ct) => Task.FromResult<string>(null), Handshake = (h, p, sni, ms, ct) => Task.FromResult(20), StartXray = (c, l) => null, PortFree = _ => true,
					Probe = async (p, ms, ct) =>
					{
						Interlocked.Increment(ref calls);
						if (p - FreeConfig.ScanBasePort < 4) return (30, "DE");
						try { await Task.Delay(-1, ct); } catch { }
						return (-1, FreeProbe.Fail("timeout"));
					},
					Download = (p, ms, ct) => Task.FromResult((300000L, 400)),
				};
				var links = FreeConfig.ParseAll(string.Join("\n", Enumerable.Range(1, 6).Select(k => OneBpb.Replace("104.16.1.1", "104.16.1." + k).Replace("#1", "#" + k))));
				var o = await FreeConfigScan.RunAsync(sio, "", FreeConfig.For(15, 0, false), CancellationToken.None, links, 1);
				Ok("early stop with 4 good configs: no «علت…» line for the probes cut then", o.Ranked.Count >= 1 && !o.Lines.Any(x => x.Contains("علت جواب نگرفتن")), string.Join(" | ", o.Lines));
			}

			Console.WriteLine("── scan ports: BPB apart from the free configs; a busy range moves up ──");
			{
				Ok("PickScanBase: all free → the wanted base", FreeConfig.PickScanBase(46600, 8, _ => true) == 46600);
				Ok("PickScanBase: one busy port in the range → next range up", FreeConfig.PickScanBase(46600, 8, p => p != 46607) == 46600 + FreeConfig.ScanRangeStep);
				Ok("PickScanBase: a busy port just after the range does not matter", FreeConfig.PickScanBase(46600, 8, p => p != 46608) == 46600);
				Ok("PickScanBase: two ranges busy → the third", FreeConfig.PickScanBase(46100, 4, p => p >= 46100 + 2 * FreeConfig.ScanRangeStep) == 46100 + 2 * FreeConfig.ScanRangeStep);
				Ok("PickScanBase: nothing free → the wanted base (xray reports the bind error)", FreeConfig.PickScanBase(46100, 4, _ => false) == 46100);
				Ok("PickScanBase: count 0 still checks the first port", FreeConfig.PickScanBase(46100, 0, p => p != 46100) == 46100 + FreeConfig.ScanRangeStep);
				Ok("PickScanBase: null check = all free", FreeConfig.PickScanBase(46100, 4, null) == 46100);
				// every port a scan of up to 48 configs (FreeConfig.For: Stage2Count ≤ 48) can take, moved ranges included
				IEnumerable<int> All(int b) => Enumerable.Range(0, FreeConfig.ScanRangeTries).SelectMany(k => Enumerable.Range(b + k * FreeConfig.ScanRangeStep, 48));
				var fr = new HashSet<int>(All(FreeConfig.ScanBasePort)); var bp = new HashSet<int>(All(BpbPanel.ScanBasePort));
				Ok("BPB scan ports never overlap the free-config scan's (moved ranges included)", BpbPanel.ScanBasePort != FreeConfig.ScanBasePort && !fr.Overlaps(bp), $"{BpbPanel.ScanBasePort} vs {FreeConfig.ScanBasePort}");
				Ok("scan ports clear of the engine / route ports", !fr.Concat(bp).Any(p => new[] { FreeConfig.EnginePort, BpbPanel.EnginePort, 10892, 10894 }.Contains(p)) && bp.Max() < 65535);
				Ok("a range step holds the largest stage 2", FreeConfig.ScanRangeStep >= 48 && FreeConfig.For(0, 0, true).Stage2Count <= 48);
				Ok("real port check: a held port is busy, a released one free", ((Func<bool>)(() => { var t = new TcpListener(IPAddress.Loopback, 0); t.Start(); int p = ((IPEndPoint)t.LocalEndpoint).Port; bool busy = !FreeConfig.PortFreeNow(p); t.Stop(); return busy && FreeConfig.PortFreeNow(p); }))());

				// the scan uses the picked base for its xray config, probes and downloads, and says so when it moved
				var probed = new List<int>(); var dls = new List<int>(); string cfgText = null;
				var sio = new FreeConfigScan.Io
				{
					Dir = Tmp("ports"), Get = (u, ms, ct) => Task.FromResult<string>(null), Handshake = (h, p, sni, ms, ct) => Task.FromResult(20),
					StartXray = (c, l) => { cfgText = File.ReadAllText(c); return null; }, ScanBase = BpbPanel.ScanBasePort, PortFree = p => p != BpbPanel.ScanBasePort,
					Probe = (p, ms, ct) => { lock (probed) probed.Add(p); return Task.FromResult((30, "DE")); },
					Download = (p, ms, ct) => { lock (dls) dls.Add(p); return Task.FromResult((300000L, 400)); },
				};
				var o = await FreeConfigScan.RunAsync(sio, "", FreeConfig.For(15, 0, false), CancellationToken.None, FreeConfig.ParseAll(OneBpb), 1);
				int moved = BpbPanel.ScanBasePort + FreeConfig.ScanRangeStep;
				Ok("busy BPB scan port → scan xray config on the next range", cfgText != null && cfgText.Contains("\"port\":" + moved) && !cfgText.Contains("\"port\":" + BpbPanel.ScanBasePort + ","), cfgText ?? "null");
				Ok("busy BPB scan port → probes and the download on the next range", probed.Count > 0 && probed.All(p => p == moved) && dls.Count > 0 && dls.All(p => p == moved), string.Join(",", probed) + " / " + string.Join(",", dls));
				Ok("busy scan port said in the log", o.Lines.Any(x => x.Contains($"پورت‌های اسکن {BpbPanel.ScanBasePort}… گرفته بود؛ اسکن روی {moved}…")), string.Join(" | ", o.Lines));
				var sio2 = new FreeConfigScan.Io
				{
					Dir = Tmp("ports"), Get = (u, ms, ct) => Task.FromResult<string>(null), Handshake = (h, p, sni, ms, ct) => Task.FromResult(20), StartXray = (c, l) => null, PortFree = _ => true,
					Probe = (p, ms, ct) => { lock (probed) probed.Add(p); return Task.FromResult((30, "DE")); }, Download = (p, ms, ct) => Task.FromResult((300000L, 400)),
				};
				probed.Clear();
				var o2 = await FreeConfigScan.RunAsync(sio2, "", FreeConfig.For(15, 0, false), CancellationToken.None, FreeConfig.ParseAll(OneBpb), 1);
				Ok("free-config scan keeps its own base 46100 (unchanged)", new FreeConfigScan.Io().ScanBase == FreeConfig.ScanBasePort && FreeConfig.ScanBasePort == 46100 && probed.All(p => p == 46100) && !o2.Lines.Any(x => x.Contains("پورت‌های اسکن")));
			}

			Console.WriteLine("── BPB downloads: no Cloudflare host ──");
			{
				Ok("BpbBwTargets: no Cloudflare host, still a target", RaceProbe.BpbBwTargets.Length >= 2 && RaceProbe.BpbBwTargets.All(t => !t.Host.Contains("cloudflare", StringComparison.OrdinalIgnoreCase)), string.Join(",", RaceProbe.BpbBwTargets.Select(t => t.Host)));
				Ok("BwTargetsFor: BPB → BpbBwTargets, others → the 0.11.5 list (speed.cloudflare.com first, unchanged)", RaceProbe.BwTargetsFor(true) == RaceProbe.BpbBwTargets && RaceProbe.BwTargetsFor(false) == RaceProbe.BwTargets && RaceProbe.BwTargets[0].Host == "speed.cloudflare.com" && RaceProbe.BwTargets.Length == RaceProbe.BpbBwTargets.Length + 1);
			}

			Console.WriteLine("── SuspendWatch: the PC slept during «اتصال» (field log 18:10, 15 min silent then E102) ──");
			{
				var (b0, u0) = (SuspendWatch.Biased, SuspendWatch.Unbiased);
				try
				{
					long bt = 1_000_000, ut = 500_000;
					SuspendWatch.Biased = () => bt; SuspendWatch.Unbiased = () => ut;
					var w = new SuspendWatch();
					Ok("awake: nothing to say", w.SuspendedMs == 0 && w.NewSleepNote() == null);
					bt += 2000; ut += 2000;
					Ok("both clocks run: still nothing", w.SuspendedMs == 0 && w.NewSleepNote() == null);
					bt += 3000;
					Ok("3 s asleep: below the note threshold", w.SuspendedMs == 3000 && w.NewSleepNote() == null && SuspendWatch.NoteMs == 5000);
					bt += 904_000;
					var n1 = w.NewSleepNote();
					Ok("907 s asleep → one note with the seconds", n1 != null && n1.Contains("حدود 907 ثانیه") && n1.Contains("خواب"), n1 ?? "null");
					Ok("the same sleep is said once", w.NewSleepNote() == null);
					bt += 10_000;
					var n2 = w.NewSleepNote();
					Ok("a new sleep ≥ 5 s → a new note with the total", n2 != null && n2.Contains("حدود 917 ثانیه"), n2 ?? "null");
					var w2 = new SuspendWatch(); ut += 60_000;
					Ok("unbiased clock ahead (no sleep) → never negative", w2.SuspendedMs == 0 && w2.NewSleepNote() == null, w2.SuspendedMs.ToString());
					Ok("note text", SuspendWatch.Note(12_345) == "⚠ رایانه حدود 12 ثانیه در خواب (Sleep) یا تعلیق بود؛ زمان اتصال در آن مدت گذشت — بعد از بیدار شدن «اتصال» را دوباره بزنید");
				}
				finally { SuspendWatch.Biased = b0; SuspendWatch.Unbiased = u0; }
				var real = new SuspendWatch(); Thread.Sleep(50);
				Ok("real clocks (off Windows: the same clock) → no sleep", real.SuspendedMs < 1000 && real.NewSleepNote() == null, real.SuspendedMs.ToString());
			}

			Console.WriteLine("── app wiring (text): BPB io, race, sleep note, stamped log ──");
			{
				string eng = Src(root, "src/app/Rah/Engines.cs"), mf = Src(root, "src/app/Rah/MainForm.cs");
				Ok("engine: BPB scan on its own port range", eng.Contains("\t\tvar io = RealFreeIo(dir);\n") && eng.Contains("\t\tio.ScanBase = BpbPanel.ScanBasePort;\n"));
				Ok("engine: BPB stage-3 download without Cloudflare hosts", eng.Contains("io.Download = (port, ms, ct) => RaceProbe.BandwidthAsync(port, ms, ct, targets: RaceProbe.BwTargetsFor(true));"));
				Ok("engine: race phase 2 bandwidth of a BPB candidate without Cloudflare hosts", eng.Contains("var b = await RaceProbe.BandwidthAsync(byEntry[e].Port, bMs, hard.Token, targets: RaceProbe.BwTargetsFor(byEntry[e].BpbConfigs));"));
				Ok("engine: free configs keep the plain trace probe and the 0.11.5 download", eng.Contains("Probe = (port, ms, ct) => FreeProbe.TraceAsync(port, ms, ct),\n\t\tDownload = (port, ms, ct) => RaceProbe.BandwidthAsync(port, ms, ct),"));
				Ok("engine: the race watches for sleep and says it in the log", eng.Contains("var sleepWatch = new SuspendWatch();") && eng.Contains("if (sleepWatch.NewSleepNote() is string slept) log.Report(slept);\n\t\t\t\tif (left <= TimeSpan.Zero)"));
				Ok("ui: a log line keeps the time it was reported", mf.Contains("void Log(string m) => LogAt(m, DateTime.Now);") && mf.Contains("BeginInvoke(new Action(() => LogAt(m, at)))") && mf.Contains("logBox.AppendText($\"{at:HH:mm:ss}  {m}\\r\\n\");") && mf.Contains("File.AppendAllText(Path.Combine(Paths.Logs, \"app.log\"), $\"{at:yyyy-MM-dd HH:mm:ss}  {m}\\r\\n\");"));
				Ok("ui: engine / connect logs stamped on the reporting thread (no Progress<string>(Log) left)", mf.Contains("public void Report(string m) => f.LogAt(m, DateTime.Now);") && !mf.Contains("new Progress<string>(Log)")
					&& mf.Contains("var progress = LogProgress();") && mf.Contains("var lg = LogProgress();") && mf.Contains("var log = LogProgress();") && mf.Contains("t.Teardown(LogProgress(), r)") && mf.Contains("NetFix.Cleanup(true, LogProgress())"));
			}
		}
	}
}
