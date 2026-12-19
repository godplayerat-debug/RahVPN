// 0.12.0-test: BPB-Warp-Scanner port (BpbWarp + BpbWarpScan + BpbPlan). Every check fails without the part it covers
// (mutants in tools/bpbmutants.ps1). Offline: a fake xray (loopback HTTP proxies with known delays), a fake WARP registration API
// and a fake generate_204 server. Live (optional): RAH_XRAY=<xray binary> runs a real BPB scan (real registration, real Xray,
// real noise) and, with RAH_OLDSCAN=1, the 0.11.9 handshake scan on the same line for a before/after time; RAH_BPB_CFGOUT=<dir>
// writes a scan and an engine config for «xray run -test».
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Rah {
	internal static class Paths { internal static readonly string Root = Path.Combine(Path.GetTempPath(), "rah-bpbtest-" + Guid.NewGuid().ToString("N")); }

static class P {
	static int fail;
	static void Ok(string name, bool cond, string detail = "")
	{
		Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
		if (!cond) fail++;
	}

	// A registration answer shaped like api.cloudflareclient.com v0a4005/reg (2026-12-19): peers[0].endpoint.v6 comes BEFORE interface.addresses.v6
	const string RegJson = "{\"id\":\"x\",\"type\":\"a\",\"model\":\"PC\",\"name\":\"\",\"key\":\"PUB\",\"account\":{\"id\":\"y\",\"license\":\"z\"},"
		+ "\"config\":{\"client_id\":\"i0ZV\",\"peers\":[{\"public_key\":\"bmXOC+F1FxEMF9dyiK2H5/1SUtzH0JuVo51h2wPfgyo=\",\"endpoint\":{\"v4\":\"162.159.192.7:0\",\"v6\":\"[2606:4700:d0::a29f:c007]:0\",\"host\":\"engage.cloudflareclient.com:2408\",\"ports\":[2408,500,1701,4500]}}],"
		+ "\"interface\":{\"addresses\":{\"v4\":\"172.16.0.2\",\"v6\":\"2606:4700:110:8a1c:1111:2222:3333:4444\"}},\"services\":{\"http_proxy\":\"172.16.0.1:2480\"}},"
		+ "\"token\":\"t\",\"warp_enabled\":true,\"policy\":{\"tunnel_protocol\":\"masque\"}}";

	static BpbWarp.Account Acc() => BpbWarp.ParseReg(RegJson, "6GZXUCm3sT6LwYbWlWbqFkqQyG3kIqgP5wN8yQb4xVk=");

	static void Pure()
	{
		// ── BPB constants (main.go / network.go / core.go / warp.go v1.1.1) ──
		Ok("bpb-ports", BpbWarp.Ports.Length == 54 && BpbWarp.Ports[0] == 500 && BpbWarp.Ports.Contains(2408) && BpbWarp.Ports.Contains(4500) && BpbWarp.Ports.Contains(1701) && BpbWarp.Ports.Last() == 8886, string.Join(",", BpbWarp.Ports.Take(5)));
		Ok("bpb-prefixes", BpbWarp.V4Prefixes.SequenceEqual(new[] { "188.114.96.", "188.114.97.", "188.114.98.", "188.114.99.", "162.159.192.", "162.159.193.", "162.159.195.", "8.34.146.", "8.39.214.", "8.39.204.", "8.6.112.", "8.35.211.", "8.39.125.", "8.47.69." }));
		Ok("iran-noise (BPB «Warp is totally blocked»: rand 50-100 B, 1-5 ms, ×5)", BpbWarp.NoiseType == "rand" && BpbWarp.NoisePacket == "50-100" && BpbWarp.NoiseDelay == "1-5" && BpbWarp.NoiseCount == 5);
		Ok("bpb-schedule", BpbWarp.EndpointStaggerMs == 100 && BpbWarp.RetryStaggerMs == 200 && BpbWarp.ProbeTimeoutMs == 2000 && BpbWarp.StartMs(3, 2) == 700);
		Ok("bpb-real-delay-url", BpbWarp.ProbeHost == "www.gstatic.com" && BpbWarp.ProbePath == "/generate_204");
		Ok("bpb-wg-params", BpbWarp.Mtu == 1280 && BpbWarp.KeepAlive == 5 && BpbWarp.V4Address == "172.16.0.2/32");
		Ok("bpb-quick-at-30s", BpbWarp.CountFor(ScanLevel.For(30)) == 100 && BpbWarp.CountFor(ScanLevel.For(0)) == 1000 && BpbWarp.CountFor(ScanLevel.For(10)) < 100);

		// ── generateEndpoints ──
		var g = BpbWarp.Generate(500, true, false, new Random(7));
		Ok("generate-count-unique", g.Count == 500 && g.Distinct().Count() == 500);
		Ok("generate-in-bpb-space", g.All(e => { int c = e.LastIndexOf(':'); var ip = e.Substring(0, c); int pr = int.Parse(e.Substring(c + 1)); return BpbWarp.V4Prefixes.Any(x => ip.StartsWith(x)) && BpbWarp.Ports.Contains(pr) && int.Parse(ip.Substring(ip.LastIndexOf('.') + 1)) <= 255; }));
		Ok("generate-uses-many-prefixes-ports", g.Select(e => e.Substring(0, e.LastIndexOf('.'))).Distinct().Count() >= 12 && g.Select(e => e.Substring(e.LastIndexOf(':'))).Distinct().Count() >= 40);
		var d = BpbWarp.Generate(10, true, true, new Random(1));
		Ok("generate-dual-half", d.Take(5).All(e => !e.StartsWith("[")) && d.Skip(5).All(e => e.StartsWith("[2606:4700:d")));

		// ── network quality → retries ──
		long[] Many(int okMs, int n, int fails) => Enumerable.Repeat((long)okMs, n).Concat(Enumerable.Repeat(-1L, fails)).ToArray();
		Ok("net-good-3", BpbWarp.Network(Many(40, 100, 0)).Retries == 3);
		Ok("net-moderate-latency-5", BpbWarp.Network(Many(120, 100, 0)).Retries == 5);
		Ok("net-moderate-loss-5", BpbWarp.Network(Many(40, 94, 6)).Retries == 5);
		Ok("net-poor-latency-7", BpbWarp.Network(Many(250, 100, 0)).Retries == 7);
		Ok("net-poor-loss-7", BpbWarp.Network(Many(40, 88, 12)).Retries == 7);
		var jit = Enumerable.Range(0, 100).Select(i => (long)(30 + i * 12)).ToArray(); // sorted gaps 12 ms → jitter 12 ≥ 10
		var jn = BpbWarp.Network(jit);
		Ok("net-jitter-sorted-gaps-7", Math.Abs(jn.Jitter - 12) < 0.01 && jn.Retries == 7, $"jitter {jn.Jitter}");
		var alt = Enumerable.Range(0, 100).Select(i => (long)(i % 2 == 0 ? 30 : 45)).ToArray(); // unsorted 30/45: BPB sorts first → jitter ~0.15, good
		var an = BpbWarp.Network(alt);
		Ok("net-jitter-on-sorted-not-arrival-order-3", an.Jitter < 1 && an.Retries == 3 && an.Median == 45, $"jitter {an.Jitter} retries {an.Retries}");
		Ok("net-unreachable-fallback-3", BpbWarp.Network(Many(0, 0, 100)).Retries == 3 && BpbWarp.Network(Many(0, 0, 100)).Verdict == "fallback");
		Ok("net-median-upper", BpbWarp.Network(new long[] { 10, 20, 300, 400 }).Median == 300); // Go: sorted[len/2]

		// ── registration ──
		var a = Acc();
		Ok("reg-interface-v6-not-peer-v6", a != null && a.V6 == "2606:4700:110:8a1c:1111:2222:3333:4444", a?.V6);
		Ok("reg-peer-key-reserved", a != null && a.PeerPublicKey.StartsWith("bmXOC+") && a.Reserved.SequenceEqual(new[] { 0x8b, 0x46, 0x55 }), a == null ? "" : string.Join(",", a.Reserved));
		var body = BpbWarp.RegBody("PUBKEY", new DateTime(2026, 12, 19, 13, 5, 1, 2, DateTimeKind.Utc));
		Ok("reg-body", body.Contains("\"key\":\"PUBKEY\"") && body.Contains("\"type\":\"Android\"") && body.Contains("\"model\":\"PC\"") && body.Contains("\"tos\":\"2026-12-19T13:05:01.002Z\"") && body.Contains("\"warp_enabled\":true"), body);
		Ok("account-save-load", BpbWarp.Account.Load(a.Save()) is BpbWarp.Account b && b.V6 == a.V6 && b.ClientId == a.ClientId && b.PrivateKey == a.PrivateKey);

		// ── Xray configs ──
		var eps = new List<string> { "188.114.96.1:2408", "8.6.112.9:500", "162.159.195.200:8886" };
		var sc = BpbWarp.ScanConfig(eps, a, true, 31080);
		Ok("scan-cfg-inbound-per-endpoint", Regex.Matches(sc, "\"protocol\":\"http\",\"listen\":\"127.0.0.1\",\"port\":3108[0-2]").Count == 3);
		Ok("scan-cfg-route-inbound-to-own-wg", sc.Contains("\"inboundTag\":[\"http-in-3\"],\"outboundTag\":\"proxy-3\"") && sc.Contains("\"tag\":\"proxy-3\",\"settings\":{\"address\":[\"172.16.0.2/32\",\"2606:4700:110:8a1c:1111:2222:3333:4444/128\"]"));
		Ok("scan-cfg-endpoint-order", sc.IndexOf("188.114.96.1:2408") < sc.IndexOf("8.6.112.9:500") && sc.IndexOf("8.6.112.9:500") < sc.IndexOf("162.159.195.200:8886"));
		Ok("scan-cfg-noise-5x", Regex.Matches(sc, "\\{\"type\":\"rand\",\"packet\":\"50-100\",\"delay\":\"1-5\"\\}").Count == 5 && sc.Contains("\"tag\":\"udp-noise\""));
		Ok("scan-cfg-wg-through-noise", Regex.Matches(sc, "\"dialerProxy\":\"udp-noise\"").Count == 3);
		Ok("scan-cfg-wg-params", Regex.Matches(sc, "\"mtu\":1280").Count == 3 && Regex.Matches(sc, "\"keepAlive\":5").Count == 3 && sc.Contains("\"reserved\":[139,70,85]") && sc.Contains("\"noKernelTun\":true"));
		var sn = BpbWarp.ScanConfig(eps, a, false, 31080);
		Ok("scan-cfg-no-noise-option", !sn.Contains("udp-noise"));
		var ec = BpbWarp.EngineConfig(new List<string> { "1.1.1.1:1", "2.2.2.2:2", "3.3.3.3:3", "4.4.4.4:4" }, a, 10813);
		Ok("engine-cfg-socks-port", ec.Contains("\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":10813"));
		Ok("engine-cfg-best3-balancer", ec.Contains("3.3.3.3:3") && !ec.Contains("4.4.4.4:4") && ec.Contains("\"balancerTag\":\"best\"") && ec.Contains("\"type\":\"leastPing\"") && ec.Contains("\"probeInterval\":\"30s\""));
		Ok("engine-cfg-same-noise", Regex.Matches(ec, "\"dialerProxy\":\"udp-noise\"").Count == 3 && Regex.Matches(ec, "\"packet\":\"50-100\"").Count == 5);
		Ok("engine-cfg-remote-dns", ec.Contains("\"servers\":[\"1.1.1.1\"]"));
		foreach (var cfg in new[] { sc, ec }) Ok("json-balanced", cfg.Count(c => c == '{') == cfg.Count(c => c == '}') && cfg.Count(c => c == '[') == cfg.Count(c => c == ']'));

		// ── scoring (BPB: avg of successes, loss %, sort by latency only) ──
		var s1 = BpbWarp.Score("a:1", new long[] { 100, -1, 200 });
		Ok("score-avg-loss", s1.Latency == 150 && Math.Abs(s1.Loss - 33.33) < 0.1);
		Ok("score-all-failed-null", BpbWarp.Score("b:1", new long[] { -1, -1, -1 }) == null);
		var rk = BpbWarp.Rank(new[] { s1, BpbWarp.Score("c:1", new long[] { 90, 90, 90 }), null, BpbWarp.Score("d:1", new long[] { 300, 300, 300 }) });
		Ok("rank-by-latency", rk.Select(r => r.Endpoint).SequenceEqual(new[] { "c:1", "a:1", "d:1" }));
		Ok("is204", BpbWarp.Is204("HTTP/1.1 204 No Content\r") && !BpbWarp.Is204("HTTP/1.1 200 OK") && !BpbWarp.Is204("HTTP/1.1 503 x") && !BpbWarp.Is204(null));
		Ok("proxy-head-absolute", Encoding.ASCII.GetString(BpbWarp.ProxyHead("www.gstatic.com", "/generate_204")).StartsWith("HEAD http://www.gstatic.com/generate_204 HTTP/1.1\r\nHost: www.gstatic.com\r\n"));

		// ── which methods run on BPB endpoints ──
		Ok("plan-wg", BpbPlan.Eligible("wg", "--wg") && BpbPlan.Eligible("hybrid-wg", "--wg"));
		Ok("plan-not-nat64-psiphon-gool-masque", !BpbPlan.Eligible("wg-nat64-fi", "--wg --peer [64:ff9b::a29f:c001]:2408") && !BpbPlan.Eligible("wg-psiphon", "--wg --psiphon") && !BpbPlan.Eligible("gool-classic", "--gool-classic") && !BpbPlan.Eligible("masque", "--masque --h2"));
		Ok("plan-wait-covers-scan", BpbPlan.WaitMs(ScanLevel.For(30)) >= 100 * 100 + 7 * 200 + 2000);

		// ── cache ──
		long now = 1_800_000_000;
		var text = BpbWarpScan.FormatCache(a, rk, now);
		var back = BpbWarpScan.ParseCache(text, now + 3600);
		Ok("cache-roundtrip", back != null && back.Ranked.Select(r => r.Endpoint).SequenceEqual(rk.Select(r => r.Endpoint)) && back.Account.V6 == a.V6 && back.FromCache);
		Ok("cache-expires-7d", BpbWarpScan.ParseCache(text, now + 8 * 86400) == null);
		Ok("cache-per-network-key", BpbWarpScan.NetKey("{4D36E972-E325}") == "4D36E972-E325" && BpbWarpScan.NetKey(null) == "default");
	}

	// ── fake xray: loopback HTTP proxies from the scan config the code wrote; delay by endpoint, some silent ──
	sealed class FakeXray : IDisposable
	{
		internal readonly List<TcpListener> L = new List<TcpListener>();
		internal readonly ConcurrentDictionary<int, ConcurrentBag<long>> Hits = new ConcurrentDictionary<int, ConcurrentBag<long>>();
		internal readonly Stopwatch Clock = Stopwatch.StartNew();
		internal readonly List<string> Eps; internal readonly List<int> Ports; internal static int Starts;
		readonly CancellationTokenSource cts = new CancellationTokenSource();
		/// <summary>-1 = silent (blocked), -2 = answers fast but not 204 (captive portal / block page), else 204 after that many ms.</summary>
		internal static int Delay(string ep) => Math.Abs(ep.GetHashCode() % 7) == 0 ? -1 : Math.Abs(ep.GetHashCode() % 7) == 1 ? -2 : 30 + Math.Abs(ep.GetHashCode() % 37) * 6;
		internal FakeXray(string args)
		{
			Starts++;
			var path = Regex.Match(args, "-c \"([^\"]+)\"").Groups[1].Value;
			var cfg = File.ReadAllText(path);
			Ports = Regex.Matches(cfg, "\"protocol\":\"http\",\"listen\":\"127.0.0.1\",\"port\":(\\d+)").Cast<Match>().Select(m => int.Parse(m.Groups[1].Value)).ToList();
			Eps = Regex.Matches(cfg, "\"endpoint\":\"([^\"]+)\"").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
			Ok("fake-xray-config-has-noise", cfg.Contains("\"dialerProxy\":\"udp-noise\"") && Regex.Matches(cfg, "\"packet\":\"50-100\"").Count == 5);
			for (int i = 0; i < Ports.Count; i++)
			{
				var l = new TcpListener(IPAddress.Loopback, Ports[i]); l.Start(); L.Add(l);
				int port = Ports[i]; string ep = Eps[i];
				_ = Task.Run(async () =>
				{
					while (!cts.IsCancellationRequested)
					{
						TcpClient c; try { c = await l.AcceptTcpClientAsync(); } catch { return; }
						long at = Clock.ElapsedMilliseconds;
						_ = Task.Run(async () =>
						{
							using (c)
							{
								var s = c.GetStream(); var buf = new byte[1024]; int n = 0;
								try { while (n < buf.Length) { int k = await s.ReadAsync(buf, n, buf.Length - n); if (k <= 0) break; n += k; if (Encoding.ASCII.GetString(buf, 0, n).Contains("\r\n\r\n")) break; } } catch { return; }
								var req = Encoding.ASCII.GetString(buf, 0, n);
								if (req.StartsWith("HEAD ")) Hits.GetOrAdd(port, _ => new ConcurrentBag<long>()).Add(at); // not xray-ready checks
								int d = Delay(ep);
								if (d == -2) { var x = Encoding.ASCII.GetBytes("HTTP/1.1 503 Service Unavailable\r\nConnection: close\r\n\r\n"); try { await s.WriteAsync(x, 0, x.Length); } catch { } return; }
								if (d < 0 || !req.StartsWith("HEAD http://www.gstatic.com/generate_204 ")) { try { await Task.Delay(3000, cts.Token); } catch { } return; }
								await Task.Delay(d);
								var r = Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nConnection: close\r\n\r\n");
								try { await s.WriteAsync(r, 0, r.Length); } catch { }
							}
						});
					}
				});
			}
		}
		public void Dispose() { cts.Cancel(); foreach (var l in L) try { l.Stop(); } catch { } }
	}

	/// <summary>Tiny HTTP server: every request gets (status, body) after delayMs.</summary>
	static (int Port, CancellationTokenSource Stop) Http(int status, string body, int delayMs)
	{
		var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var cts = new CancellationTokenSource();
		cts.Token.Register(() => { try { l.Stop(); } catch { } });
		_ = Task.Run(async () =>
		{
			while (!cts.IsCancellationRequested)
			{
				TcpClient c; try { c = await l.AcceptTcpClientAsync(); } catch { return; }
				_ = Task.Run(async () =>
				{
					using (c)
					{
						var s = c.GetStream(); var buf = new byte[8192]; int n = 0;
						try
						{
							while (true)
							{
								int k = await s.ReadAsync(buf, n, buf.Length - n); if (k <= 0) break; n += k;
								var t = Encoding.ASCII.GetString(buf, 0, n); int h = t.IndexOf("\r\n\r\n");
								if (h < 0) continue;
								var cl = Regex.Match(t, "Content-Length: (\\d+)", RegexOptions.IgnoreCase);
								if (!cl.Success || n - h - 4 >= int.Parse(cl.Groups[1].Value)) break;
							}
							await Task.Delay(delayMs);
							var b = Encoding.UTF8.GetBytes(body ?? "");
							var head = $"HTTP/1.1 {status} {(status == 204 ? "No Content" : "OK")}\r\nContent-Length: {(status == 204 ? 0 : b.Length)}\r\nConnection: close\r\n\r\n";
							var hb = Encoding.ASCII.GetBytes(head); await s.WriteAsync(hb, 0, hb.Length);
							if (status != 204) await s.WriteAsync(b, 0, b.Length);
						}
						catch { }
					}
				});
			}
		});
		return (((IPEndPoint)l.LocalEndpoint).Port, cts);
	}

	static async Task Runtime()
	{
		// test harness only: the fake xray answers on thread-pool tasks; net48's pool starts at #cores threads and adds ~1 per 0.5 s,
		// which delayed fake answers by hundreds of ms on a 2-core runner (CI c7bede9, net48: «run-best-is-fastest» 49 ms, pairs ≥ 40 ms apart out of order)
		ThreadPool.GetMinThreads(out int w0, out int io0); ThreadPool.SetMinThreads(Math.Max(w0, 128), Math.Max(io0, 128));
		Directory.CreateDirectory(Paths.Root);
		var xray = Path.Combine(Paths.Root, "xray.exe"); File.WriteAllText(xray, "fake");
		FakeXray last = null;
		BpbWarpScan.Start = (exe, args, name) => last = new FakeXray(args);
		var reg = Http(200, RegJson, 0); var net = Http(204, "", 0); var slow = Http(204, "", 150);
		string regUrl = $"http://127.0.0.1:{reg.Port}/v0a4005/reg", netUrl = $"http://127.0.0.1:{net.Port}/generate_204";

		// 1) fresh scan, good network → 3 tries per endpoint, BPB stagger, ranking by real delay, silent endpoints dropped
		var sw = Stopwatch.StartNew();
		var o = await BpbWarpScan.RunAsync(xray, "{net-A}", 20, false, CancellationToken.None, regUrl, netUrl);
		long took = sw.ElapsedMilliseconds;
		foreach (var line in o.Lines) Console.WriteLine("     " + line);
		Ok("run-new-registration", o.Account != null && o.Account.V6 == "2606:4700:110:8a1c:1111:2222:3333:4444" && o.Lines.Any(x => x.Contains("new WARP registration")));
		var want = last.Eps.Where(e => FakeXray.Delay(e) >= 0).OrderBy(FakeXray.Delay).ToList();
		Ok("run-answered-only", o.Ranked.Count == want.Count && o.Ranked.All(r => FakeXray.Delay(r.Endpoint) >= 0), $"{o.Ranked.Count} vs {want.Count}");
		// within one Windows timer tick (Task.Delay granularity ~15.6 ms; fake delays are 6 ms apart)
		Ok("run-best-is-fastest", o.Ranked.Count > 0 && FakeXray.Delay(o.Ranked[0].Endpoint) - FakeXray.Delay(want[0]) <= 16, $"{o.Ranked.FirstOrDefault()?.Endpoint} {o.Ranked.FirstOrDefault()?.Latency} ms (fake {FakeXray.Delay(o.Ranked.FirstOrDefault()?.Endpoint ?? "")} vs min {FakeXray.Delay(want[0])})");
		// rank respects real delay: every pair whose fake delays differ by ≥ 40 ms is in order
		bool ordered = true;
		for (int i = 0; i < o.Ranked.Count; i++) for (int j = i + 1; j < o.Ranked.Count; j++) if (FakeXray.Delay(o.Ranked[i].Endpoint) - FakeXray.Delay(o.Ranked[j].Endpoint) >= 40) ordered = false;
		Ok("run-ranked-by-real-delay", ordered);
		Ok("run-3-tries-good-net", last.Ports.All(p => last.Hits.TryGetValue(p, out var h) && h.Count == 3), string.Join(",", last.Ports.Take(5).Select(p => last.Hits.TryGetValue(p, out var h) ? h.Count : 0)));
		long first0 = last.Hits[last.Ports[0]].Min(), first19 = last.Hits[last.Ports[19]].Min();
		Ok("run-endpoint-stagger-100ms", first19 - first0 >= 19 * 100 - 60, $"{first19 - first0} ms");
		var h0 = last.Hits[last.Ports[0]].OrderBy(x => x).ToList();
		Ok("run-retry-stagger-200ms", h0.Count == 3 && h0[2] - h0[0] >= 400 - 60, string.Join(",", h0.Select(x => x - h0[0])));
		Ok("run-silent-timeout-2s", took < 19 * 100 + 2 * 200 + 2000 + 4000, $"{took} ms");
		Ok("run-cached", File.Exists(Path.Combine(Paths.Root, "bpb-warp", "net-A.txt")));

		// 2) same network again → cache, no xray, no registration
		int starts = FakeXray.Starts;
		var c = await BpbWarpScan.RunAsync(xray, "{net-A}", 20, false, CancellationToken.None, "http://127.0.0.1:1/none", netUrl);
		Ok("run-cache-no-scan", c.FromCache && FakeXray.Starts == starts && c.Ranked[0].Endpoint == o.Ranked[0].Endpoint && c.Ms < 1000);
		// 3) fresh=true (failed race) or another network → scans again
		var f = await BpbWarpScan.RunAsync(xray, "{net-A}", 10, true, CancellationToken.None, regUrl, netUrl);
		Ok("run-fresh-rescans", !f.FromCache && FakeXray.Starts == starts + 1);
		// 4) Forget (route cut / engine never connected) → next run scans
		Ok("forget", BpbWarpScan.Forget("{net-A}") && BpbWarpScan.Cached("{net-A}") == null);

		// 5) slow network (median 150 ms) → BPB «moderate» → 5 tries per endpoint
		var m = await BpbWarpScan.RunAsync(xray, "{net-B}", 6, false, CancellationToken.None, regUrl, $"http://127.0.0.1:{slow.Port}/generate_204");
		Ok("run-moderate-5-tries", last.Ports.All(p => last.Hits.TryGetValue(p, out var h) && h.Count == 5) && m.Lines[0].Contains("moderate"), m.Lines[0]);
		// 6) registration API down → last registration is reused, scan still runs
		var r2 = await BpbWarpScan.RunAsync(xray, "{net-C}", 6, false, CancellationToken.None, "http://127.0.0.1:1/down", netUrl);
		Ok("run-reg-fallback", r2.Account != null && r2.Lines[0].Contains("last registration") && r2.Scanned == 6);
		// 7) no xray → nothing, no throw
		var nx = await BpbWarpScan.RunAsync(Path.Combine(Paths.Root, "none.exe"), "{net-D}", 6, false, CancellationToken.None, regUrl, netUrl);
		Ok("run-no-xray", !nx.Usable);
		reg.Stop.Cancel(); net.Stop.Cancel(); slow.Stop.Cancel();
	}

	static async Task Live(string xr)
	{
		BpbWarpScan.Start = (exe, args, name) =>
		{
			var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
			p.OutputDataReceived += (s, e) => { }; p.ErrorDataReceived += (s, e) => { }; p.BeginOutputReadLine(); p.BeginErrorReadLine();
			return new K(p);
		};
		int n = int.TryParse(Environment.GetEnvironmentVariable("RAH_BPB_N"), out int x) ? x : 30;
		var o = await BpbWarpScan.RunAsync(xr, "live", n, true, CancellationToken.None);
		foreach (var l in o.Lines) Console.WriteLine("LIVE " + l);
		Console.WriteLine($"LIVE bpb: {o.Scanned} endpoints, {o.Ranked.Count} answered, {o.Ms} ms");
		if (Environment.GetEnvironmentVariable("RAH_OLDSCAN") == "1" && o.Account != null)
		{
			var id = Path.Combine(Paths.Root, "id", "wg"); Directory.CreateDirectory(id);
			File.WriteAllText(Path.Combine(id, "aether.toml"), $"wg_private_key = \"{o.Account.PrivateKey}\"\nwg_peer_public_key = \"{o.Account.PeerPublicKey}\"\nclient_id = \"{o.Account.ClientId}\"\n");
			foreach (int lvSec in new[] { 30, 0 })
			{
				var sw = Stopwatch.StartNew();
				var old = await EndpointScan.RunAsync(new HashSet<string> { "wg4" }, new (string, string)[0], ScanLevel.For(lvSec), CancellationToken.None);
				foreach (var l in old.Lines) Console.WriteLine($"LIVE old({lvSec}): " + l);
				Console.WriteLine($"LIVE old 0.11.9 handshake scan (level {lvSec}): {sw.ElapsedMilliseconds} ms, best {old.Picks.Get("wg4")}");
			}
		}
		if (Environment.GetEnvironmentVariable("RAH_LIVE_STRICT") == "1") Ok("live-found", o.Ranked.Count > 0);
	}
	sealed class K : IDisposable { readonly Process p; internal K(Process p) { this.p = p; } public void Dispose() { try { p.Kill(); p.WaitForExit(3000); } catch { } } }

	static string Root()
	{
		for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
			if (File.Exists(Path.Combine(d.FullName, "src/app/Rah/Engines.cs"))) return d.FullName;
		return null;
	}

	/// <summary>The app's wiring of the port (Engines.cs / MainForm.cs; same source-check style as stabtest/racetest).</summary>
	static void Wiring()
	{
		var r = Root(); if (r == null) { Ok("wiring: repo root found", false); return; }
		string eng = File.ReadAllText(Path.Combine(r, "src/app/Rah/Engines.cs")), mf = File.ReadAllText(Path.Combine(r, "src/app/Rah/MainForm.cs"));
		Ok("wiring: race replaces the handshake scan «wg4» with BPB when xray.exe exists", eng.Contains("if (need.Contains(\"wg4\") && File.Exists(Paths.Engine(\"xray.exe\")))") && eng.Contains("need.Remove(\"wg4\");")
			&& eng.Contains("Candidate.Bpb = Task.Run(() => BpbWarpScan.RunAsync(Paths.Engine(\"xray.exe\"), NetWatch.UplinkId, bpbCount, Candidate.FreshScan, ct));"));
		Ok("wiring: BPB task is set before the race candidates are built", eng.IndexOf("Candidate.Bpb = Task.Run(") > 0 && eng.IndexOf("Candidate.Bpb = Task.Run(") < eng.IndexOf("var all = Candidate.For(mode, v6);"));
		Ok("wiring: WireGuard waits for BPB before its engine starts (manual + auto)", Regex.IsMatch(eng, @"await PrepareBpbAsync\(ct\); if \(OnBpb\) sw\.Restart\(\);[^\n]*\r?\n\s*if \(!Spawn\(ct\)\) return false;"));
		Ok("wiring: hybrid-wg on BPB too", Regex.IsMatch(eng, @"if \(Hybrid\) await Task\.WhenAll\(warps\.Select\(async w => \{[^\n]*await w\.PrepareBpbAsync\(ct\); w\.Spawn\(ct\); \}\)\);")); // 0.12.0-test warpscout: each WARP engine prepares its own scan in parallel
		Ok("wiring: engine = xray with BpbWarp.EngineConfig on the method's own port", eng.Contains("BpbWarp.EngineConfig(o.Endpoints, o.Account, Port)") && eng.Contains("exe = \"xray.exe\"; OnBpb = true;"));
		Ok("wiring: BPB engine that never connects → aether own scan + network cache forgotten", eng.Contains("if (OnBpb) { OnBpb = false; exe = \"aether.exe\"; _ = Task.Run(() => BpbWarpScan.Forget(NetWatch.UplinkId)); }"));
		Ok("wiring: every (re)start uses the method's engine binary", !eng.Contains("new Proc(Paths.Engine(\"aether.exe\")") && eng.Contains("new Proc(Paths.Engine(w.exe), w.args"));
		Ok("wiring: route cut forgets the network's BPB endpoints", mf.Contains("if (a?.ScanKey == BpbPlan.ScanKey && a.ScanPeer != null)") && mf.Contains("BpbWarpScan.Forget(connUplink)"));
		Ok("wiring: stray xray from our engines folder is cleaned like the other engines", eng.Contains("\"ciadpi\", \"xray\""));
	}

	static int Main()
	{
		try
		{
			Pure();
			Wiring();
			Runtime().GetAwaiter().GetResult();
			var outDir = Environment.GetEnvironmentVariable("RAH_BPB_CFGOUT");
			if (!string.IsNullOrEmpty(outDir))
			{
				Directory.CreateDirectory(outDir);
				File.WriteAllText(Path.Combine(outDir, "bpb-scan.json"), BpbWarp.ScanConfig(BpbWarp.Generate(100, true, false, new Random(3)), Acc(), true, 31080));
				File.WriteAllText(Path.Combine(outDir, "bpb-engine.json"), BpbWarp.EngineConfig(BpbWarp.Generate(3, true, false, new Random(4)), Acc(), 10813));
				Console.WriteLine("configs written to " + outDir);
			}
			var xr = Environment.GetEnvironmentVariable("RAH_XRAY");
			if (!string.IsNullOrEmpty(xr)) Live(xr).GetAwaiter().GetResult();
		}
		catch (Exception ex) { Ok("no-exception", false, ex.ToString()); }
		finally { try { Directory.Delete(Paths.Root, true); } catch { } }
		Console.WriteLine(fail == 0 ? "ALL OK" : $"{fail} FAILED");
		return fail == 0 ? 0 : 1;
	}
}
}
