// 0.12.2-pro-panels part 2, kept in 0.12.3 without BPB: the engine check through a proxy that never closes its connection (Trace.Complete /
// BodyDone), the non-Cloudflare 204 check through SOCKS (FreeProbe.Gen204Async), stage-2 tries per config and the per-config outcome of the
// free-config pick (FreeConfigScan.Outcome.Tried). Each check fails without the part it covers: tools/promutants.ps1 (TunCheck.cs /
// FreeConfigScan.cs compiled in, -p:TunSrc / FreeScanSrc).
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
		/// <summary>SOCKS5 server on 127.0.0.1 that answers CONNECT, then writes <paramref name="answer"/> (or nothing) once the request arrives and never closes.</summary>
		sealed class FakeSocks : IDisposable
		{
			readonly TcpListener l = new(IPAddress.Loopback, 0); readonly List<TcpClient> keep = new(); internal int Port; internal string Seen = "";
			internal FakeSocks(Func<string, byte[]> answer, int delayMs = 0)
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
								await ReadAtLeast(s, b, 3); await s.WriteAsync(new byte[] { 5, 0 });
								int n = await ReadAtLeast(s, b, 5); int need = b[3] == 3 ? 5 + b[4] + 2 : b[3] == 1 ? 10 : 22;
								while (n < need) n += await s.ReadAsync(b, n, need - n);
								await s.WriteAsync(new byte[] { 5, 0, 0, 1, 127, 0, 0, 1, 0, 80 });
								var req = new StringBuilder();
								while (!req.ToString().Contains("\r\n\r\n")) { int k = await s.ReadAsync(b, 0, b.Length); if (k <= 0) return; req.Append(Encoding.ASCII.GetString(b, 0, k)); }
								lock (this) Seen += req.ToString();
								if (delayMs > 0) await Task.Delay(delayMs);
								var a = answer(req.ToString()); if (a != null) await s.WriteAsync(a);
								await Task.Delay(-1); // never closes
							}
							catch { }
						});
					}
				});
			}
			static async Task<int> ReadAtLeast(NetworkStream s, byte[] b, int n) { int got = 0; while (got < n) { int k = await s.ReadAsync(b, got, b.Length - got); if (k <= 0) break; got += k; } return got; }
			public void Dispose() { try { l.Stop(); } catch { } lock (keep) foreach (var c in keep) try { c.Close(); } catch { } }
		}
		const string TraceBody = "fl=1\nh=www.cloudflare.com\nip=203.0.113.9\nts=1\nvisit_scheme=http\nuag=RahVPN\ncolo=FRA\nsliver=none\nhttp=http/1.1\nloc=DE\ntls=off\nsni=off\nwarp=off\ngateway=off\nrbi=off\nkex=none\n";
		static byte[] Http(string status, string body, bool length = true, bool chunked = false) => Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/plain\r\n"
			+ (chunked ? "Transfer-Encoding: chunked\r\n\r\n" + body.Length.ToString("x") + "\r\n" + body + "\r\n0\r\n\r\n" : (length ? $"Content-Length: {body.Length}\r\n" : "") + "Connection: close\r\n\r\n" + body));

		/// <summary>A free-config link (vless ws + TLS) on host <paramref name="host"/>.</summary>
		static string FreeLink(string host, string name = "1") => $"vless://11111111-2222-4333-8444-555555555555@{host}:443?encryption=none&security=tls&sni=a.example.com&type=ws&host=a.example.com&path=%2Fx#{name}";
		/// <summary>Scan io whose list fetch returns <paramref name="links"/> (every Countries/ file, cached in a fresh folder).</summary>
		static FreeConfigScan.Io ScanIo(string links) => new FreeConfigScan.Io
		{
			Dir = Tmp("scan"), Get = (u, ms, ct) => Task.FromResult(links), Handshake = (h, p, sni, ms, ct) => Task.FromResult(20), StartXray = (c, l) => null,
			Probe = (p, ms, ct) => Task.FromResult((-1, (string)null)), Download = (p, ms, ct) => Task.FromResult((300000L, 400)), PortFree = _ => true,
		};

		static async Task Pro2(string root)
		{
			Console.WriteLine("── engine check through a proxy that never closes ──");
			{
				string full = Encoding.ASCII.GetString(Http("200 OK", TraceBody));
				Ok("Trace.Complete: Content-Length reached", Trace.Complete(full) && !Trace.Complete(full.Substring(0, full.Length - 3)) && !Trace.Complete("HTTP/1.1 200 OK\r\nContent-Length: 5\r\n"));
				string ch = Encoding.ASCII.GetString(Http("200 OK", TraceBody, chunked: true));
				Ok("Trace.Complete: last chunk of a chunked body", Trace.Complete(ch) && !Trace.Complete(ch.Substring(0, ch.Length - 5)));
				Ok("Trace.Complete: no length → only the close ends it", !Trace.Complete(Encoding.ASCII.GetString(Http("200 OK", TraceBody, length: false))) && !Trace.Complete(null));
				Ok("Trace.BodyDone: the warp= line ended", Trace.BodyDone("HTTP/1.1 200 OK\r\n\r\n" + TraceBody) && !Trace.BodyDone("HTTP/1.1 200 OK\r\n\r\nip=1\nwarp=of"));
				using (var s = new FakeSocks(_ => Http("200 OK", TraceBody)))
				{
					var sw = System.Diagnostics.Stopwatch.StartNew();
					var (t, why) = await Trace.ProbeAsync(s.Port, 5000, CancellationToken.None);
					Ok("engine check through a never-closing proxy answers at once (not after the whole timeout)", t != null && t.Loc == "DE" && t.Ip == "203.0.113.9" && sw.ElapsedMilliseconds < 2500, $"{why} {sw.ElapsedMilliseconds} ms");
				}
				using (var s = new FakeSocks(_ => Http("200 OK", TraceBody, length: false)))
				{
					var (t, why) = await Trace.ProbeAsync(s.Port, 1500, CancellationToken.None);
					Ok("no Content-Length, never closed: a whole trace still counts when the time runs out", t != null && t.Loc == "DE", why ?? "");
				}
				using (var s = new FakeSocks(_ => Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n\r\nip=1.2.3.4\nloc=DE\nwar")))
				{
					var (t, why) = await Trace.ProbeAsync(s.Port, 1200, CancellationToken.None);
					Ok("a cut trace (warp= line not ended) is not an answer", t == null && why.Contains("timeout"), why ?? "");
				}
				using (var s = new FakeSocks(_ => Http("200 OK", TraceBody)))
				{
					var r = await FreeProbe.TraceAsync(s.Port, 3000, CancellationToken.None);
					Ok("stage 2 trace through the same proxy: loc", r.Ms >= 0 && r.Loc == "DE");
				}
			}

			Console.WriteLine("── the non-Cloudflare 204 check through SOCKS ──");
			{
				using (var s = new FakeSocks(q => q.Contains("GET /generate_204 ") && q.Contains("Host: www.gstatic.com") ? Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\n\r\n") : Http("404 Not Found", "x")))
					Ok("204 check through SOCKS: www.gstatic.com/generate_204 → ms (no close needed)", await FreeProbe.Gen204Async(s.Port, 3000, CancellationToken.None) >= 0);
				using (var s = new FakeSocks(_ => Http("200 OK", "hello")))
					Ok("204 check: any other status → -1", await FreeProbe.Gen204Async(s.Port, 3000, CancellationToken.None) < 0);
			}

			Console.WriteLine("── free-config pick: tries per config, outcome per config ──");
			{
				// stage 2 keeps trying while the failures are quick
				foreach (var (tries, want) in new[] { (6, 1), (3, 0) })
				{
					int calls = 0;
					var sio = ScanIo(FreeLink("104.16.1.1"));
					sio.Probe = (p, ms, ct) => Task.FromResult(Interlocked.Increment(ref calls) >= 5 ? (40, "DE") : (-1, (string)null));
					var o = await FreeConfigScan.RunAsync(sio, "", FreeConfig.For(15, 0, false), CancellationToken.None, tries);
					Ok($"stage 2 with {tries} quick tries per config → {(want == 1 ? "passes on the 5th" : "fails")}", o.Ranked.Count == want, $"calls={calls} ranked={o.Ranked.Count} {string.Join(" | ", o.Lines)}");
					if (tries == 6) Ok("outcome per config (ok + exit)", o.Tried.Count == 1 && o.Tried[0].Ms == 40 && o.Tried[0].Loc == "DE");
					else Ok("outcome per config (fail + reason)", o.Tried.Count == 1 && o.Tried[0].Ms < 0 && o.Tried[0].Why.Contains("Xray"));
				}
				{
					var sio = ScanIo(FreeLink("104.16.1.1", "1") + "\n" + FreeLink("104.16.1.2", "2"));
					sio.Handshake = (h, p, sni, ms, ct) => Task.FromResult(h.EndsWith(".1") ? 20 : -1);
					var o = await FreeConfigScan.RunAsync(sio, "", FreeConfig.For(15, 0, false), CancellationToken.None, 1);
					Ok("stage-1 failures reported with their reason", o.Tried.Any(t => t.Link.Host == "104.16.1.2" && t.Ms < 0 && t.Why.Contains("دست‌دهی")) && o.Tried.Any(t => t.Link.Host == "104.16.1.1" && t.Ms < 0),
						string.Join(" | ", o.Tried.Select(t => t.Link.Host + " " + t.Ms + " " + t.Why)));
				}
			}
		}
	}
}
