// 0.12.2-pro-panels part 2 (owner request 2026-12-23 13:4x + the BPB-mode hang): the BPB connect path (Trace.Complete / BodyDone: the BPB worker
// never closes, ScanFloor, ScanWhy, the trace-or-204 check FreeProbe.BpbAsync, stage-2 tries), the fragment of BPB links, and the three pro
// features in BpbPro: chosen config + results, the config builder, the BPB panel settings API (fake panel shaped like BPB v5.1.1 in workerd).
// Each check fails without the part it covers: tools/promutants.ps1 (BpbPro.cs / TunCheck.cs / FreeConfig.cs compiled in, -p:ProSrc / TunSrc / FreeSrc).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Rah
{
	static partial class P
	{
		/// <summary>SOCKS5 server on 127.0.0.1 that answers CONNECT, then writes <paramref name="answer"/> (or nothing) once the request arrives and never closes (like a BPB worker).</summary>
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

		/// <summary>Fake BPB v5.1.1 panel API (shapes checked against the bundled worker.js in workerd).</summary>
		sealed class FakePanel
		{
			internal readonly List<BpbPanel.Req> Log = new();
			internal string Password = "Pw1aaaaaaaaaaa", Email = "me@example.com", Jwt = "eyJ.tok.1"; internal int Expire; internal int Logins;
			internal Dictionary<string, object> Settings;
			internal string NextSaveError; internal bool Down;
			internal FakePanel(string json) { Settings = (Dictionary<string, object>)BpbPanel.Json(json); }
			static BpbPanel.Resp R(int st, bool ok, string msg, string body = "null", List<string> cookies = null) =>
				new() { Status = st, Body = "{\"success\":" + (ok ? "true" : "false") + ",\"status\":" + st + ",\"message\":" + BpbPanel.J(msg) + ",\"body\":" + body + "}", SetCookie = cookies };
			internal BpbPanel.Io Io() => new()
			{
				Send = (q, ct) =>
				{
					lock (Log) Log.Add(q);
					if (Down) return Task.FromResult(new BpbPanel.Resp { Status = 0, Body = "timeout" });
					var path = new Uri(q.Url).AbsolutePath; string body = q.Body != null ? Encoding.UTF8.GetString(q.Body) : null;
					bool auth = q.Cookie == "jwtToken=" + Jwt && Expire-- <= 0;
					if (path.EndsWith("/login/authenticate") && q.Method == "POST")
					{
						var o = BpbPanel.Json(body ?? "");
						if (BpbPanel.Get(o, "username") as string == Email && BpbPanel.Get(o, "password") as string == Password && q.ContentType == "application/json")
						{ Logins++; Jwt = "eyJ.tok." + Logins; return Task.FromResult(R(200, true, "Successfully generated Auth token", "null", new List<string> { "jwtToken=" + Jwt + "; Path=/; HttpOnly; Secure; Max-Age=86400; SameSite=Strict" })); }
						return Task.FromResult(R(401, false, "Wrong Credentials."));
					}
					if (!auth) return Task.FromResult(R(401, false, "Unauthorized or expired session."));
					if (path.EndsWith("/panel/settings") && q.Method == "GET")
						return Task.FromResult(R(200, true, null, "{\"proxySettings\":" + BpbPro.ToJson(Settings) + ",\"isPassSet\":true}"));
					if (path.EndsWith("/panel/update-settings") && q.Method == "PUT")
					{
						if (NextSaveError != null) { var e = NextSaveError; NextSaveError = null; return Task.FromResult(R(400, false, "Validation Error", e)); }
						Settings = (Dictionary<string, object>)BpbPanel.Json(body); return Task.FromResult(R(200, true, ""));
					}
					if (path.EndsWith("/panel/reset-settings") && q.Method == "POST") return Task.FromResult(R(200, true, "ok"));
					if (path.EndsWith("/panel/update-warp") && q.Method == "POST") return Task.FromResult(R(200, true, "Warp configs updated successfully!"));
					if (path.EndsWith("/panel/reset-password") && q.Method == "POST")
					{ Password = BpbPanel.Get(BpbPanel.Json(body), "password") as string; return Task.FromResult(R(200, true, "Successfully logged in!", "null", new List<string> { "jwtToken=; Path=/; Secure; Expires=Thu, 01 Jan 1970 00:00:00 GMT" })); }
					return Task.FromResult(R(404, false, "not found"));
				},
			};
		}

		static async Task Pro2(string root)
		{
			Console.WriteLine("── BPB connect path: the worker never closes ──");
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
					Ok("REPRO field 13:32: engine check through a never-closing BPB worker answers at once (old: 7 s timeout → null → «اتصال کانفیگ BPB انتخاب‌شده» forever)", t != null && t.Loc == "DE" && t.Ip == "203.0.113.9" && sw.ElapsedMilliseconds < 2500, $"{why} {sw.ElapsedMilliseconds} ms");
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
					Ok("stage 2 trace through the same worker: loc", r.Ms >= 0 && r.Loc == "DE");
				}
				Ok("BPB pick floor: 10 → 15 s, 30 stays, 0 (no limit) and negatives unchanged", BpbPanel.ScanFloor(10) == 15 && BpbPanel.ScanFloor(30) == 30 && BpbPanel.ScanFloor(0) == 0 && BpbPanel.ScanFloor(-10) == -10 && BpbPanel.MinScanSec == 15);
				Ok("E139 detail in BPB words (never «کانفیگ رایگان»)", new[] { FreeConfig.FreeNoneReached, FreeConfig.FreeNoList, FreeConfig.FreeWrongExit, FreeConfig.FreeNoneWorked, "" }.All(c => BpbPanel.ScanWhy(c + "|x").Contains("BPB") && !BpbPanel.ScanWhy(c + "|x").Contains("رایگان"))
					&& BpbPanel.ScanWhy(FreeConfig.FreeNoneReached + "|x").Contains("دست‌دهی") && BpbPanel.ScanWhy(FreeConfig.FreeWrongExit + "|x").Contains("ایران") && BpbPanel.ScanWhy(FreeConfig.FreeNoList + "|x").Contains("ذخیره"));
			}

			Console.WriteLine("── BPB check: Cloudflare trace or the non-Cloudflare 204 ──");
			{
				using (var s = new FakeSocks(q => q.Contains("GET /generate_204 ") && q.Contains("Host: www.gstatic.com") ? Encoding.ASCII.GetBytes("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\n\r\n") : Http("404 Not Found", "x")))
					Ok("204 check through SOCKS: www.gstatic.com/generate_204 → ms (no close needed)", await FreeProbe.Gen204Async(s.Port, 3000, CancellationToken.None) >= 0);
				using (var s = new FakeSocks(_ => Http("200 OK", "hello")))
					Ok("204 check: any other status → -1", await FreeProbe.Gen204Async(s.Port, 3000, CancellationToken.None) < 0);
				Func<int, int, CancellationToken, Task<(int, string)>> Tr(int delay, bool ok) => async (p, m, c) => { await Task.Delay(delay, c); return ok ? (delay, "DE") : (-1, (string)null); };
				Func<int, int, CancellationToken, Task<int>> G(int delay, bool ok) => async (p, m, c) => { await Task.Delay(delay, c); return ok ? delay : -1; };
				var a1 = await FreeProbe.BpbAsync(Tr(50, true), G(10, true), 1, 3000, "CF", CancellationToken.None, 1000);
				Ok("trace answers (within the grace after the 204) → its exit country", a1.Ms == 50 && a1.Loc == "DE", $"{a1.Ms} {a1.Loc}");
				var sw = System.Diagnostics.Stopwatch.StartNew();
				var a2 = await FreeProbe.BpbAsync(Tr(5000, true), G(10, true), 1, 6000, "CF", CancellationToken.None, 300);
				Ok("only the 204 in time (proxy IP slow) → config works, exit = the worker (CF), after the grace only", a2.Ms == 10 && a2.Loc == "CF" && sw.ElapsedMilliseconds < 2000 && sw.ElapsedMilliseconds >= 250, $"{a2.Ms} {a2.Loc} {sw.ElapsedMilliseconds}");
				var a3 = await FreeProbe.BpbAsync(Tr(20, false), G(30, true), 1, 3000, "CF", CancellationToken.None, 300);
				Ok("trace fails, 204 ok → CF", a3.Ms == 30 && a3.Loc == "CF");
				var a4 = await FreeProbe.BpbAsync(Tr(20, false), G(30, false), 1, 3000, "CF", CancellationToken.None, 300);
				Ok("both fail → no answer", a4.Ms < 0);
				var a5 = await FreeProbe.BpbAsync(Tr(200, true), G(20, false), 1, 3000, "CF", CancellationToken.None, 50);
				Ok("204 fails, trace later → the trace", a5.Ms == 200 && a5.Loc == "DE");
				Ok("CF exit passes the non-Iranian exit rule", FreeConfig.ExitOk("", BpbPanel.WorkerLoc) && BpbPanel.WorkerLoc == "CF");

				// stage 2 keeps trying while the failures are quick (each retry of the worker may take another proxy IP)
				foreach (var (tries, want) in new[] { (6, 1), (3, 0) })
				{
					var dir = Tmp("tries"); int calls = 0;
					var sio = new FreeConfigScan.Io
					{
						Dir = dir, Get = (u, ms, ct) => Task.FromResult<string>(null), Handshake = (h, p, sni, ms, ct) => Task.FromResult(20), StartXray = (c, l) => null,
						Probe = (p, ms, ct) => Task.FromResult(Interlocked.Increment(ref calls) >= 5 ? (40, "DE") : (-1, (string)null)), Download = (p, ms, ct) => Task.FromResult((300000L, 500)),
					};
					var given = FreeConfig.ParseAll("vless://11111111-2222-4333-8444-555555555555@104.16.1.1:443?encryption=none&security=tls&sni=a.workers.dev&type=ws&host=a.workers.dev&path=%2Fx#1");
					var o = await FreeConfigScan.RunAsync(sio, "", FreeConfig.For(15, 0, false), CancellationToken.None, given, tries);
					Ok($"stage 2 with {tries} quick tries per config → {(want == 1 ? "passes on the 5th" : "fails")}", o.Ranked.Count == want, $"calls={calls} ranked={o.Ranked.Count}");
					if (tries == 6) Ok("pick outcome per config (ok + exit) for the rows", o.Tried.Count == 1 && o.Tried[0].Ms == 40 && o.Tried[0].Loc == "DE");
					else Ok("pick outcome per config (fail + reason)", o.Tried.Count == 1 && o.Tried[0].Ms < 0 && o.Tried[0].Why.Contains("Xray"));
				}
				{
					var dir = Tmp("tried");
					var sio = new FreeConfigScan.Io
					{
						Dir = dir, Get = (u, ms, ct) => Task.FromResult<string>(null), Handshake = (h, p, sni, ms, ct) => Task.FromResult(h.EndsWith(".1") ? 20 : -1), StartXray = (c, l) => null,
						Probe = (p, ms, ct) => Task.FromResult((-1, (string)null)), Download = (p, ms, ct) => Task.FromResult((0L, 0)),
					};
					var given = FreeConfig.ParseAll("vless://11111111-2222-4333-8444-555555555555@104.16.1.1:443?encryption=none&security=tls&sni=a.workers.dev&type=ws&host=a.workers.dev&path=%2Fx#1\nvless://11111111-2222-4333-8444-555555555555@104.16.1.2:443?encryption=none&security=tls&sni=a.workers.dev&type=ws&host=a.workers.dev&path=%2Fx#2");
					var o = await FreeConfigScan.RunAsync(sio, "", FreeConfig.For(15, 0, false), CancellationToken.None, given, 1);
					Ok("stage-1 failures reported with their reason", o.Tried.Any(t => t.Link.Host == "104.16.1.2" && t.Ms < 0 && t.Why.Contains("دست‌دهی")) && o.Tried.Any(t => t.Link.Host == "104.16.1.1" && t.Ms < 0));
				}
			}

			Console.WriteLine("── fragment of BPB links ──");
			{
				string l = "vless://11111111-2222-4333-8444-555555555555@104.16.1.1:443?encryption=none&type=ws&host=a.workers.dev&path=%2Fvl%2Fx&security=tls&sni=a.workers.dev&fragment=tlshello%2C100-200%2C1-1#f";
				var bp = FreeConfig.Parse(l, true); var free = FreeConfig.Parse(l);
				Ok("BPB list: fragment honoured", bp != null && bp.Fragment == "tlshello,100-200,1-1");
				Ok("«کانفیگ رایگان»: fragment ignored", free != null && free.Fragment == null && !free.Outbound.Contains("dialerProxy"));
				var ob = FreeConfig.OutboundOf(bp, "f-0");
				var arr = JsonDocument.Parse("[" + ob + "]").RootElement;
				Ok("xray: config dials through its own freedom «fragment» outbound", arr.GetArrayLength() == 2 && arr[0].GetProperty("streamSettings").GetProperty("sockopt").GetProperty("dialerProxy").GetString() == "frag-f-0"
					&& arr[1].GetProperty("tag").GetString() == "frag-f-0" && arr[1].GetProperty("protocol").GetString() == "freedom"
					&& arr[1].GetProperty("settings").GetProperty("fragment").GetProperty("packets").GetString() == "tlshello" && arr[1].GetProperty("settings").GetProperty("fragment").GetProperty("length").GetString() == "100-200"
					&& arr[1].GetProperty("settings").GetProperty("fragment").GetProperty("interval").GetString() == "1-1", ob);
				var eng = JsonDocument.Parse(FreeConfig.EngineConfig(new List<FreeConfig.Link> { bp, FreeConfig.Parse(l.Replace("104.16.1.1", "104.16.1.2"), true) }, 10898)).RootElement;
				var tags = eng.GetProperty("outbounds").EnumerateArray().Select(x => x.GetProperty("tag").GetString()).ToList();
				Ok("engine: fragment outbounds outside the balancer «f-» selector", tags.SequenceEqual(new[] { "f-0", "frag-f-0", "f-1", "frag-f-1" }) && !"frag-f-0".StartsWith("f-"), string.Join(",", tags));
				var scan = JsonDocument.Parse(FreeConfig.ScanConfig(new List<FreeConfig.Link> { bp }, 46100)).RootElement;
				Ok("scan: valid JSON with the fragment outbound", scan.GetProperty("outbounds").GetArrayLength() == 2);
				Ok("malformed fragment → link not used", FreeConfig.Parse(l.Replace("tlshello%2C100-200%2C1-1", "tlshello%2C100"), true) == null && FreeConfig.Parse(l.Replace("tlshello%2C100-200%2C1-1", "x%2C100-200%2C1-1"), true) == null
					&& FreeConfig.Parse(l.Replace("tlshello%2C100-200%2C1-1", "tlshello%2C200-100%2C1-1"), true) == null && FreeConfig.Parse(l.Replace("tlshello%2C100-200%2C1-1", "1-3%2C10%2C0"), true)?.Fragment == "1-3,10,0");
				var dir = Tmp("frag"); BpbPanel.AddConfigs(dir, l);
				Ok("saved BPB list loads with the fragment", BpbPanel.LoadConfigs(dir).Single().Fragment == "tlshello,100-200,1-1");
			}

			Console.WriteLine("── 1. chosen config, last results, rename, delete ──");
			{
				var dir = Tmp("choice");
				string a = "vless://11111111-2222-4333-8444-555555555555@104.16.1.1:443?encryption=none&type=ws&host=a.workers.dev&path=%2Fvl%2Fone%3Fed%3D2560&security=tls&sni=A.workers.dev#One";
				string b = "trojan://p%21ss@104.16.1.2:443?type=ws&host=a.workers.dev&path=%2Ftr%2Fone&security=tls&sni=a.workers.dev#Two";
				BpbPanel.AddConfigs(dir, a + "\n" + b);
				var links = BpbPanel.LoadConfigs(dir);
				Ok("nothing chosen → «خودکار»", BpbPro.LoadChosen(dir) == "" && BpbPro.Chosen(dir, links) == null);
				BpbPro.SaveChosen(dir, BpbPanel.ServerKey(links[1]));
				Ok("chosen saved as the ServerKey in chosen.txt", File.ReadAllText(BpbPro.ChosenFile(dir)).Trim() == BpbPanel.ServerKey(links[1]) && BpbPro.Chosen(dir, links)?.Name == "Two");
				BpbPanel.AddConfigs(dir, b.Replace("%2Ftr%2Fone", "%2Ftr%2Ftwo").Replace("#Two", "#Two"));
				Ok("the choice survives a re-fetch (BPB changes the ws path)", BpbPro.Chosen(dir, BpbPanel.LoadConfigs(dir))?.Raw.Contains("%2Ftr%2Ftwo") == true);
				BpbPro.SaveChosen(dir, "vless://gone"); Ok("a chosen key no longer in the list = «خودکار»", BpbPro.Chosen(dir, BpbPanel.LoadConfigs(dir)) == null);
				BpbPro.SaveChosen(dir, ""); Ok("«خودکار» clears the file", !File.Exists(BpbPro.ChosenFile(dir)) && BpbPro.LoadChosen(dir) == "");

				links = BpbPanel.LoadConfigs(dir);
				BpbPro.SaveResults(dir, new[] { new BpbPro.Result { Key = BpbPanel.ServerKey(links[0]), Ok = true, Ms = 812, At = 1798020000, Detail = "DE" }, new BpbPro.Result { Key = BpbPanel.ServerKey(links[1]), Ok = false, At = 1798020000, Detail = "از داخل Xray\tجواب\nنداد" } });
				var rs = BpbPro.LoadResults(dir);
				Ok("results.txt: key, ok|fail, ms, time, detail (no tabs / newlines inside)", rs.Count == 2 && rs[BpbPanel.ServerKey(links[0])].Ok && rs[BpbPanel.ServerKey(links[0])].Ms == 812 && !rs[BpbPanel.ServerKey(links[1])].Ok && rs[BpbPanel.ServerKey(links[1])].Detail == "از داخل Xray جواب نداد"
					&& File.ReadAllLines(BpbPro.ResultsFile(dir)).All(x => x.Split('\t').Length == 5));
				BpbPro.SaveResults(dir, new[] { new BpbPro.Result { Key = BpbPanel.ServerKey(links[1]), Ok = true, Ms = 90, At = 1798020600, Detail = "CF" } });
				rs = BpbPro.LoadResults(dir);
				Ok("a newer result replaces the old one of that config, others kept", rs.Count == 2 && rs[BpbPanel.ServerKey(links[1])].Ok && rs[BpbPanel.ServerKey(links[0])].Ms == 812);
				var off = TimeSpan.FromHours(3.5);
				Ok("row: name • proto address:port • ✓ exit ms (time)", BpbPro.RowText(links[0], rs[BpbPanel.ServerKey(links[0])], off) == "One • vless 104.16.1.1:443 • ✓ DE 812 ms (13:30)", BpbPro.RowText(links[0], rs[BpbPanel.ServerKey(links[0])], off));
				Ok("row: ✗ reason / «آزمون نشده»", BpbPro.RowText(links[1], new BpbPro.Result { Ok = false, Detail = "x y" }, off).EndsWith("• ✗ x y") && BpbPro.RowText(links[1], null, off).EndsWith("• آزمون نشده"));
				var so = new FreeConfigScan.Outcome(); so.Tried.Add((links[0], 120, "NL", null)); so.Tried.Add((links[1], -1, null, "دست‌دهی TCP/TLS جواب نداد"));
				var fr = BpbPro.FromScan(so, 1798021000);
				Ok("a pick writes ok + exit / fail + reason for every config it tried", fr.Count == 2 && fr[0].Ok && fr[0].Detail == "NL" && fr[0].Ms == 120 && !fr[1].Ok && fr[1].Detail.Contains("دست‌دهی") && fr.All(x => x.At == 1798021000) && fr[0].Key == BpbPanel.ServerKey(links[0]));

				BpbPro.SaveChosen(dir, BpbPanel.ServerKey(links[1]));
				Ok("rename rewrites #name (escaped), the server stays", BpbPro.Rename(dir, BpbPanel.ServerKey(links[1]), "سرور من #2") && BpbPanel.LoadConfigs(dir)[1].Name == "سرور من #2" && BpbPanel.LoadConfigs(dir)[1].Raw.EndsWith("#" + Uri.EscapeDataString("سرور من #2"))
					&& BpbPanel.ServerKey(BpbPanel.LoadConfigs(dir)[1]) == BpbPanel.ServerKey(links[1]) && BpbPro.Chosen(dir, BpbPanel.LoadConfigs(dir)) != null);
				Ok("rename of an unknown config → false", !BpbPro.Rename(dir, "nope", "x"));
				Ok("delete removes the config, its result and the choice", BpbPro.Delete(dir, BpbPanel.ServerKey(links[1])) && BpbPanel.LoadConfigs(dir).Count == 1 && BpbPro.LoadChosen(dir) == "" && !BpbPro.LoadResults(dir).ContainsKey(BpbPanel.ServerKey(links[1])) && BpbPro.LoadResults(dir).Count == 1);
				Ok("delete of an unknown config → false", !BpbPro.Delete(dir, "nope"));
			}

			Console.WriteLine("── 2. config builder ──");
			{
				var p = new BpbPanel.Panel { Host = "rah-bpb-x.sub.workers.dev", Path = "P1", Email = "me@example.com", Password = "Pw1aaaaaaaaaaa", Uuid = "2e7b1c4a-9f3d-4e2a-8b1c-0d9e8f7a6b5c", TrPass = "Tr0j!@n pass" };
				var io = new BpbPanel.Io { Rand = n => n > 3 ? 3 : 0 };
				var d = BpbPro.Defaults(io, "vless", p, null, null);
				Ok("defaults: panel host as address / SNI / Host, 443 + TLS, BPB path /vl/<16>, ed 2560, chrome, http/1.1", d.Address == p.Host && d.Sni == p.Host && d.Host == p.Host && d.Port == 443 && d.Tls && Regex.IsMatch(d.Path, "^/vl/[A-Za-z0-9]{16}$") && d.Ed == 2560 && d.Fp == "chrome" && d.Alpn == "http/1.1" && d.Cred == p.Uuid);
				Ok("trojan path /tr/…", BpbPro.RandomPath(io, "trojan").StartsWith("/tr/") && BpbPro.RandomPath(io, "vless").StartsWith("/vl/"));
				var set = new Dictionary<string, object> { ["vlUUID"] = "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee", ["trPass"] = "fromSettings", ["fingerprint"] = "firefox" };
				var sv = FreeConfig.ParseAll("trojan://from%40link@1.2.3.4:443?type=ws&host=h&security=tls#x");
				Ok("credential: panel settings first, then panel.txt, then a saved link", BpbPro.Credential("vless", set, p, sv) == "aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee" && BpbPro.Credential("trojan", null, p, sv) == "Tr0j!@n pass"
					&& BpbPro.Credential("trojan", null, new BpbPanel.Panel(), sv) == "from@link" && BpbPro.Credential("vless", null, null, sv) == null && BpbPro.Defaults(io, "vless", p, set, null).Fp == "firefox");
				var (l1, w1) = BpbPro.Build(d);
				Ok("vless link in BPB format", w1 == null && l1 == "vless://2e7b1c4a-9f3d-4e2a-8b1c-0d9e8f7a6b5c@rah-bpb-x.sub.workers.dev:443?encryption=none&type=ws&host=rah-bpb-x.sub.workers.dev&path=" + Uri.EscapeDataString(d.Path + "?ed=2560") + "&security=tls&sni=rah-bpb-x.sub.workers.dev&fp=chrome&alpn=http%2F1.1#RahVPN%20BPB", l1 ?? w1);
				var pl = FreeConfig.Parse(l1, true); var ob = JsonDocument.Parse(pl.Outbound).RootElement.GetProperty("streamSettings");
				Ok("…and xray reads it: ws path with early data, host, TLS sni / fp / alpn", ob.GetProperty("wsSettings").GetProperty("path").GetString() == d.Path + "?ed=2560" && ob.GetProperty("wsSettings").GetProperty("host").GetString() == p.Host
					&& ob.GetProperty("tlsSettings").GetProperty("serverName").GetString() == p.Host && ob.GetProperty("tlsSettings").GetProperty("fingerprint").GetString() == "chrome" && ob.GetProperty("tlsSettings").GetProperty("alpn")[0].GetString() == "http/1.1");
				var t = BpbPro.Defaults(io, "trojan", p, null, null); t.Port = 8080; t.Tls = false; t.Ed = 0; t.Address = "104.18.2.3"; t.Name = "تست ۱"; t.Fragment = true; t.FragPackets = "1-3"; t.FragLength = "10-20"; t.FragInterval = "2";
				var (l2, w2) = BpbPro.Build(t);
				Ok("trojan, no TLS on 8080, no early data, escaped password and name, fragment", w2 == null && l2.StartsWith("trojan://" + Uri.EscapeDataString("Tr0j!@n pass") + "@104.18.2.3:8080?type=ws&host=") && l2.Contains("&security=none") && !l2.Contains("sni=") && !l2.Contains("ed%3D") && !l2.Contains("encryption")
					&& l2.Contains("&fragment=1-3%2C10-20%2C2") && l2.EndsWith("#" + Uri.EscapeDataString("تست ۱")) && FreeConfig.Parse(l2, true)?.Fragment == "1-3,10-20,2" && JsonDocument.Parse("[" + FreeConfig.OutboundOf(FreeConfig.Parse(l2, true), "s") + "]").RootElement[0].GetProperty("settings").GetProperty("servers")[0].GetProperty("password").GetString() == "Tr0j!@n pass", l2 ?? w2);
				var v6 = BpbPro.Defaults(io, "vless", p, null, null); v6.Address = "2606:4700::1"; v6.Fp = ""; v6.Alpn = "h2,http/1.1"; v6.Insecure = true; v6.Sni = "";
				var (l3, w3) = BpbPro.Build(v6);
				Ok("IPv6 in [ ], fingerprint none, ALPN h2,http/1.1, allowInsecure, empty SNI → Host", w3 == null && l3.Contains("@[2606:4700::1]:443?") && !l3.Contains("&fp=") && l3.Contains("&alpn=h2%2Chttp%2F1.1") && l3.Contains("&allowInsecure=1") && l3.Contains("&sni=rah-bpb-x.sub.workers.dev") && FreeConfig.Parse(l3, true)?.Host == "2606:4700::1", l3 ?? w3);
				Ok("TLS by port: Cloudflare HTTP ports off, HTTPS and other numbers on", !BpbPro.TlsFor(80) && !BpbPro.TlsFor(2095) && BpbPro.TlsFor(443) && BpbPro.TlsFor(2053) && BpbPro.TlsFor(12345));
				BpbPro.Spec M(Action<BpbPro.Spec> f) { var s = BpbPro.Defaults(io, "vless", p, null, null); f(s); return s; }
				var bad = new (string, BpbPro.Spec)[] {
					("protocol", M(s => s.Proto = "vmess")), ("no uuid", M(s => s.Cred = "")), ("bad uuid", M(s => s.Cred = "not-a-uuid")), ("address", M(s => s.Address = "a b")), ("empty address", M(s => s.Address = "")),
					("port 0", M(s => s.Port = 0)), ("port 70000", M(s => s.Port = 70000)), ("host", M(s => s.Host = "")), ("host space", M(s => s.Host = "a b.com")), ("sni", M(s => s.Sni = "a/b")),
					("path", M(s => s.Path = "vl/x")), ("path space", M(s => s.Path = "/vl /x")), ("ed", M(s => s.Ed = -1)), ("ed big", M(s => s.Ed = 20000)), ("fp", M(s => s.Fp = "opera")), ("alpn", M(s => s.Alpn = "h3")),
					("frag packets", M(s => { s.Fragment = true; s.FragPackets = "x"; })), ("frag length", M(s => { s.Fragment = true; s.FragLength = "200-100"; })), ("frag interval", M(s => { s.Fragment = true; s.FragInterval = "a"; })) };
				foreach (var (what, s) in bad) { var (l, w) = BpbPro.Build(s); Ok("builder refuses " + what + " → E148", l == null && w != null && w.StartsWith("E148|"), w ?? l); }
				Ok("bad fragment values named as the fragment", new[] { M(s => { s.Fragment = true; s.FragPackets = "x"; }), M(s => { s.Fragment = true; s.FragLength = "200-100"; }), M(s => { s.Fragment = true; s.FragInterval = "a"; }) }.All(x => BpbPro.Build(x).Why?.Contains("فرگمنت") == true)
					&& BpbPro.Build(M(s => { s.Fragment = false; s.FragPackets = "x"; })).Why == null);
				Ok("port outside 1–65535 named as the port", BpbPro.Build(M(s => s.Port = 0)).Why?.Contains("پورت") == true && BpbPro.Build(M(s => s.Port = 65536)).Why?.Contains("پورت") == true && BpbPro.Build(M(s => s.Port = 65535)).Why == null);
				var ok2 = M(s => { s.Path = "/vl/x?ed=1024"; s.Ed = 2560; });
				Ok("early data already in the path is kept", BpbPro.Build(ok2).Link?.Contains(Uri.EscapeDataString("/vl/x?ed=1024") + "&") == true);
				var dir = Tmp("build"); var (l4, _) = BpbPro.Build(d);
				var (a4, t4) = BpbPanel.AddConfigs(dir, l4); var (a5, t5) = BpbPanel.AddConfigs(dir, l4.Replace("#RahVPN%20BPB", "#again"));
				Ok("saved into the BPB list; the same settings again replace it", a4 == 1 && t4 == 1 && a5 == 0 && t5 == 1);
			}

			Console.WriteLine("── 3. BPB panel settings API (fake BPB v5.1.1 panel) ──");
			{
				string json = File.ReadAllText(Path.Combine(root, "tools/protest/bpb-settings-5.1.1.json"));
				var real = (Dictionary<string, object>)BpbPanel.Json(json);
				var p = new BpbPanel.Panel { Host = "rah-bpb-x.sub.workers.dev", Path = "Sec_path-1", Email = "Me@Example.com", Password = "Pw1aaaaaaaaaaa", Uuid = "u", TrPass = "t" };
				Ok("api base = https://<host>/<secure path>", BpbPro.Base(p) == "https://rah-bpb-x.sub.workers.dev/Sec_path-1");
				var fp = new FakePanel(json); var io = fp.Io();
				var (s, why) = await BpbPro.LoginAsync(io, p, CancellationToken.None);
				var lg = fp.Log[0]; var lb = JsonDocument.Parse(Encoding.UTF8.GetString(lg.Body)).RootElement;
				Ok("login: POST login/authenticate JSON {username = e-mail lower-case, password}", s != null && lg.Method == "POST" && lg.Url == "https://rah-bpb-x.sub.workers.dev/Sec_path-1/login/authenticate" && lb.GetProperty("username").GetString() == "me@example.com" && lb.GetProperty("password").GetString() == p.Password && lg.ContentType == "application/json", why ?? "");
				Ok("login: session = the jwtToken cookie", s?.Cookie == "jwtToken=" + fp.Jwt);
				Ok("jwtToken from Set-Cookie (cleared one ignored)", BpbPro.JwtOf(new[] { "a=b", "jwtToken=abc.def; Path=/" }) == "abc.def" && BpbPro.JwtOf(new[] { "jwtToken=; Path=/" }) == null && BpbPro.JwtOf(null) == null);
				var (s2, w2) = await BpbPro.LoginAsync(io, new BpbPanel.Panel { Host = p.Host, Path = p.Path, Email = p.Email, Password = "wrong" }, CancellationToken.None);
				Ok("wrong password → E146 (Wrong Credentials)", s2 == null && w2.StartsWith("E146|") && w2.Contains("Wrong Credentials"), w2 ?? "");
				fp.Down = true; var (s3, w3) = await BpbPro.LoginAsync(io, p, CancellationToken.None); fp.Down = false;
				Ok("panel not reached → E146 saying so", s3 == null && w3.StartsWith("E146|") && w3.Contains("جواب نداد"));
				Ok("no saved panel → E146 without a request", (await BpbPro.LoginAsync(io, null, CancellationToken.None)).Why.StartsWith("E146|"));
				int n0 = fp.Log.Count;
				var (d, gw) = await BpbPro.GetSettingsAsync(io, p, s, CancellationToken.None);
				Ok("read: GET panel/settings with the cookie → proxySettings", d != null && fp.Log[n0].Method == "GET" && fp.Log[n0].Url.EndsWith("/panel/settings") && fp.Log[n0].Cookie == s.Cookie && d.Count == real.Count && d["remoteDNS"] as string == "https://8.8.8.8/dns-query", gw ?? "");
				var form = BpbPro.Fields.Select(f => f.Key).ToList();
				var missing = real.Keys.Where(k => !form.Contains(k) && !BpbPro.Derived.Contains(k)).ToList();
				Ok("form covers every proxy setting of BPB v5.1.1 (only the derived ones left out)", missing.Count == 0 && form.Distinct().Count() == form.Count && form.All(real.ContainsKey), string.Join(",", missing));
				d["cleanIPs"] = new List<object> { "1.2.3.4", "www.speedtest.net" }; d["fingerprint"] = "firefox"; d["ports"] = new List<object> { 443.0, 8443.0, 80.0 }; d["futureKey"] = "keep me";
				n0 = fp.Log.Count;
				var sw = await BpbPro.SaveSettingsAsync(io, p, s, d, CancellationToken.None);
				var put = fp.Log[n0]; var pb = JsonDocument.Parse(Encoding.UTF8.GetString(put.Body)).RootElement;
				Ok("save: PUT panel/update-settings JSON with the edits", sw == null && put.Method == "PUT" && put.Url.EndsWith("/panel/update-settings") && put.ContentType == "application/json" && pb.GetProperty("fingerprint").GetString() == "firefox"
					&& pb.GetProperty("cleanIPs").GetArrayLength() == 2 && pb.GetProperty("ports")[2].GetInt32() == 80 && pb.GetProperty("ports")[2].GetRawText() == "80", sw ?? "");
				Ok("save: derived keys not sent, unknown keys sent back unchanged", BpbPro.Derived.All(k => !pb.TryGetProperty(k, out _)) && pb.GetProperty("futureKey").GetString() == "keep me" && pb.EnumerateObject().Count() == real.Count - BpbPro.Derived.Length + 1);
				fp.NextSaveError = "[{\"field\":\"Ports\",\"message\":[\"At least one TLS port should be selected.\"]},{\"field\":\"Remote DNS\",\"message\":[\"Invalid DoH,\",\"Please enter a valid URL.\"]}]";
				var sv = await BpbPro.SaveSettingsAsync(io, p, s, d, CancellationToken.None);
				Ok("validation error → E147 «field: messages»", sv == "E147|Ports: At least one TLS port should be selected.؛ Remote DNS: Invalid DoH, Please enter a valid URL.", sv ?? "");
				fp.Expire = 1; int logins = fp.Logins;
				var (d2, w4) = await BpbPro.GetSettingsAsync(io, p, s, CancellationToken.None);
				Ok("expired session (401) → logs in again once and retries", d2 != null && fp.Logins == logins + 1 && s.Cookie == "jwtToken=" + fp.Jwt, w4 ?? "");
				Ok("reset settings / renew Warp: POST", await BpbPro.ResetSettingsAsync(io, p, s, CancellationToken.None) == null && fp.Log.Last().Url.EndsWith("/panel/reset-settings") && fp.Log.Last().Method == "POST"
					&& await BpbPro.UpdateWarpAsync(io, p, s, CancellationToken.None) == null && fp.Log.Last().Url.EndsWith("/panel/update-warp"));
				Ok("password rule = BPB page (≥ 8, upper + lower + digit, not the old one)", BpbPro.PasswordWhy("Abcdefg1", "x") == null && BpbPro.PasswordWhy("Abcdef1", "x") != null && BpbPro.PasswordWhy("abcdefg1", "x") != null
					&& BpbPro.PasswordWhy("ABCDEFG1", "x") != null && BpbPro.PasswordWhy("Abcdefgh", "x") != null && BpbPro.PasswordWhy("Abcdefg1", "Abcdefg1") != null && BpbPro.PasswordWhy("Abc defg1", "x") != null);
				n0 = fp.Log.Count;
				Ok("bad new password refused before any request", (await BpbPro.ResetPasswordAsync(io, p, s, "short", CancellationToken.None)).StartsWith("E147|") && fp.Log.Count == n0);
				var pw = await BpbPro.ResetPasswordAsync(io, p, s, "NewPass123x", CancellationToken.None);
				Ok("password: POST panel/reset-password {password}", pw == null && fp.Password == "NewPass123x" && fp.Log.Last().Url.EndsWith("/panel/reset-password"), pw ?? "");
				var ap = BpbPro.Applied(p, new Dictionary<string, object> { ["securePath"] = "NewPath-2", ["vlUUID"] = "nu", ["trPass"] = "nt" });
				Ok("after save: new secure path / UUID / Trojan password kept (new panel + subscription URL)", ap.Path == "NewPath-2" && ap.Uuid == "nu" && ap.TrPass == "nt" && ap.SubUrl.Contains("/NewPath-2/sub/") && ap.Host == p.Host && ap.Password == p.Password && BpbPro.Applied(p, new Dictionary<string, object>()).Path == p.Path);
				var dir = Tmp("panel2"); BpbPanel.SavePanel(dir, ap);
				var back = BpbPanel.LoadPanel(dir);
				Ok("panel.txt keeps uuid / trpass", back.Uuid == "nu" && back.TrPass == "nt" && File.ReadAllLines(BpbPanel.PanelFile(dir)).Contains("uuid=nu"));

				// form values
				BpbPro.Field Fk(string k) => BpbPro.Fields.First(f => f.Key == k);
				Ok("form: lines ↔ list", BpbPro.ToText(real["cleanIPs"], BpbPro.Kind.Lines) == "www.speedtest.net" && BpbPro.FromText(Fk("cleanIPs"), " a \n\n b\r\n").Value is List<object> li && li.Count == 2 && (string)li[1] == "b");
				Ok("form: ports ↔ numbers (bad one refused)", BpbPro.ToText(new List<object> { 443.0, 2053.0 }, BpbPro.Kind.IntList) == "443, 2053" && BpbPro.FromText(Fk("ports"), "443, 8443 80").Value is List<object> pl && pl.Count == 3 && (double)pl[2] == 80.0
					&& BpbPro.FromText(Fk("ports"), "443, x").Why != null && BpbPro.FromText(Fk("ports"), "70000").Why != null);
				Ok("form: number / bool / choice", BpbPro.ToText(30.0, BpbPro.Kind.Int) == "30" && (double)BpbPro.FromText(Fk("bestPingInterval"), "45").Value == 45.0 && BpbPro.FromText(Fk("bestPingInterval"), "4x").Why != null
					&& (bool)BpbPro.FromText(Fk("enableIPv6"), "1").Value && !(bool)BpbPro.FromText(Fk("enableIPv6"), "0").Value && BpbPro.ToText(true, BpbPro.Kind.Bool) == "1"
					&& BpbPro.FromText(Fk("logLevel"), "debug").Value as string == "debug" && BpbPro.FromText(Fk("logLevel"), "loud").Why != null);
				var nz = BpbPro.FromText(Fk("xrayUdpNoises"), "rand 50-100 1-5 5\nhex abcd 10 2");
				Ok("form: UDP noises «type packet delay count» ↔ objects", BpbPro.ToText(real["xrayUdpNoises"], BpbPro.Kind.Noises) == "rand 50-100 1-5 5" && nz.Value is List<object> nl && nl.Count == 2
					&& BpbPanel.Get(nl[1], "type") as string == "hex" && (double)BpbPanel.Get(nl[1], "count") == 2.0 && BpbPro.FromText(Fk("xrayUdpNoises"), "bad 1 2").Why != null && BpbPro.FromText(Fk("xrayUdpNoises"), "bad 1 2 3").Why != null && BpbPro.FromText(Fk("xrayUdpNoises"), "rand 1 2 0").Why != null);
				Ok("JSON writer round-trips the real settings", BpbPro.ToJson(BpbPanel.Json(BpbPro.ToJson(real))) == BpbPro.ToJson(real) && BpbPro.ToJson(new Dictionary<string, object> { ["a"] = "x\"y", ["n"] = 1.5, ["i"] = 3.0, ["b"] = false, ["z"] = null }) == "{\"a\":\"x\\\"y\",\"n\":1.5,\"i\":3,\"b\":false,\"z\":null}");
			}

			Console.WriteLine("── pro features: app wiring (text) ──");
			{
				string eng = Src(root, "src/app/Rah/Engines.cs"), pp = Src(root, "src/app/Rah/ProPanels.cs"), dl = Src(root, "src/app/Rah/ProDialogs.cs"), err = Src(root, "src/app/Rah/Errors.cs");
				Ok("engine: a chosen config connects alone, no pick", eng.Contains("var chosen = BpbPro.Chosen(dir, links);") && eng.Contains("use = new List<FreeConfig.Link> { chosen };"));
				Ok("engine: a chosen config that never answers → E139, no fallback", eng.Contains("if (chosen != null && ++misses >= BpbPanel.ChosenMisses && sw.Elapsed.TotalSeconds >= BpbPanel.ChosenWaitSec)") && eng.Contains("Why = Err.Note(BpbPanel.NoneWorked, BpbPanel.ChosenFailed); return false;"));
				Ok("engine: every pick writes the rows' last results", eng.Contains("BpbPro.SaveResults(dir, BpbPro.FromScan(o, io.Now()));"));
				Ok("engine: stage 2 = the BPB probe (204 decides, trace adds the exit, failure codes), the engine check = trace or 204", eng.Contains("io.Probe = (port, ms, ct) => FreeProbe.BpbProbeAsync(port, ms, BpbPanel.WorkerLoc, ct);") && eng.Contains("var io = RealBpbIo(dir);") && eng.Contains("var t = await BpbCheckAsync(Port, 7000, ct);")
					&& eng.Contains("var r = await FreeProbe.BpbAsync(async (p, m, c) => { var t = await ProbeTraceAsync(p, m, c);") && eng.Contains("FreeProbe.Gen204Async, port, ms, BpbPanel.WorkerLoc, ct);"));
				Ok("engine: slow proxy IP said in the log", eng.Contains("if (t.Loc == BpbPanel.WorkerLoc) FreeLog?.Report(BpbPanel.ProxyIpSlow);"));
				Ok("engine: «آزمون» = the same pick on one config, result saved", eng.Contains("internal static async Task<BpbPro.Result> TestBpbAsync(FreeConfig.Link link, CancellationToken ct)") && eng.Contains("ct, new[] { link }, BpbPanel.ProbeTries);") && eng.Contains("BpbPro.SaveResults(dir, new[] { mine });"));
				Ok("panels: «انتخاب کانفیگ» list with «خودکار» first + choose / test / rename / delete", pp.Contains("cfgList.Items.Add((chosen == null ? \"● \" : \"○ \") + BpbPro.AutoTitle);") && pp.Contains("BpbPro.SaveChosen(Dir, l == null ? \"\" : BpbPanel.ServerKey(l));")
					&& pp.Contains("var r = await Candidate.TestBpbAsync(l, CancellationToken.None);") && pp.Contains("BpbPro.Rename(Dir, BpbPanel.ServerKey(l), n)") && pp.Contains("BpbPro.Delete(Dir, BpbPanel.ServerKey(l))"));
				Ok("panels: «ساخت کانفیگ» and «تنظیمات پنل BPB» open their dialogs", pp.Contains("new BuilderForm(log, AfterChange, SettingsForm.Last)") && pp.Contains("new SettingsForm(log, AfterChange)"));
				Ok("builder dialog: build → save into the BPB list / copy", dl.Contains("var (link, why) = BpbPro.Build(Spec());") && dl.Contains("var (added, total) = BpbPanel.AddConfigs(PanelsPage.Dir, link);") && dl.Contains("Clipboard.SetText(l)"));
				Ok("settings dialog: login → read → save → panel.txt + re-fetch", dl.Contains("BpbPro.LoginAsync(BpbPanel.RealIo(), panel, CancellationToken.None)") && dl.Contains("BpbPro.GetSettingsAsync(BpbPanel.RealIo(), panel, session, CancellationToken.None)")
					&& dl.Contains("BpbPro.SaveSettingsAsync(BpbPanel.RealIo(), panel, session, edited, CancellationToken.None)") && dl.Contains("panel = BpbPro.Applied(panel, now);") && dl.Contains("BpbPanel.FetchSubAsync(BpbPanel.RealIo(), PanelsPage.Dir, panel.SubUrl, CancellationToken.None)"));
				Ok("settings dialog: reset (asks first), Warp, password (saved), open in browser", dl.Contains("if (!ProUi.Confirm(this, \"همهٔ تنظیمات پنل BPB به پیش‌فرض برگردد؟\")) return;") && dl.Contains("BpbPro.UpdateWarpAsync(") && dl.Contains("panel.Password = pw; BpbPanel.SavePanel(PanelsPage.Dir, panel);") && dl.Contains("System.Diagnostics.Process.Start(panel.Url)"));
				Ok("errors E146–E148 with Persian text", new[] { "BpbLoginFailed", "BpbSaveFailed", "BpbBuildBad" }.All(k => err.Contains("[" + k + "] = \"")) && BpbPro.LoginFailed == "E146" && BpbPro.SaveFailed == "E147" && BpbPro.BuildBad == "E148");
			}
		}
	}
}
