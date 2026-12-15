// v0.11.0 Pass 5: the app's TUN verification (TunVerify, net48 like the app) run for real through the sing-box TUN of
// tools/tunsmoke.ps1, with the real rah-outline engine behind it (its stats port gives the connection counter).
//   tunverify nat64     the direct-nat64 winner path of the user's log: Engine path, NAT64 on, race exit = a gateway pool IP that
//                       differs from what the tunnel shows, real IP unknown. Exit 0 = accepted.
//   tunverify legacy    the bc1021d check, copied: one target (cloudflare trace by name), default HttpClient (system proxy/WPAD),
//                       baseline stats read once, same Judge rules. Exit 0 = accepted.
//   tunverify hybrid    v0.12.0: the hybrid winner path (TunPath.Hybrid, engine stats on 10860); exit may be the runner's own IP
//                       (Direct won), a WARP IP, or only generate_204 via the Google route. Exit 0 = accepted.
//   tunverify hybrid-as-warp  the same tunnel judged like a WARP tunnel (what a hybrid without its own judgement would get).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah { static class V {
	static long Stats(int port)
	{
		try
		{
			using var c = new TcpClient(); c.Connect("127.0.0.1", port); var s = c.GetStream(); s.ReadTimeout = 3000;
			s.Write(new byte[] { 5, 1, 0 }, 0, 3); var b = new byte[512]; s.Read(b, 0, 2);
			var h = Encoding.ASCII.GetBytes("rah-stats.invalid"); var req = new List<byte> { 5, 1, 0, 3, (byte)h.Length }; req.AddRange(h); req.AddRange(new byte[] { 0, 1 });
			s.Write(req.ToArray(), 0, req.Count);
			var sb = new StringBuilder(); int n; while ((n = s.Read(b, 0, b.Length)) > 0) sb.Append(Encoding.ASCII.GetString(b, 0, n));
			var m = System.Text.RegularExpressions.Regex.Match(sb.ToString(), @"conns=(\d+)");
			return m.Success ? long.Parse(m.Groups[1].Value) : -1;
		}
		catch { return -1; }
	}
	static Trace T(string ip, string loc) => Trace.Parse($"fl=1\nip={ip}\nloc={loc}\ncolo=FRA\nwarp=off\n");

	static async Task<int> Legacy(int port, int windowMs)
	{
		var race = T("185.10.20.30", "DE");
		var sw = Stopwatch.StartNew(); string why = "no attempt"; Trace last = null;
		long oc0 = Stats(port), oc1 = oc0;
		while (sw.ElapsedMilliseconds < windowMs)
		{
			last = null;
			try
			{
				using var h = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMilliseconds(8000) };
				h.DefaultRequestHeaders.ConnectionClose = true;
				last = Trace.Parse(await h.GetStringAsync("http://www.cloudflare.com/cdn-cgi/trace?r=" + Environment.TickCount));
			}
			catch { }
			oc1 = Stats(port);
			// Judge of bc1021d for the NAT64 engine path (before unknown)
			why = last == null ? "no answer" : oc0 < 0 || oc1 < 0 ? "stats unreadable" : oc1 <= oc0 ? "engine idle"
				: string.Equals(last.Loc, "IR", StringComparison.OrdinalIgnoreCase) ? "IR exit" : last.Ip.Contains(":") ? "own IPv6" : null;
			if (why == null) break;
			await Task.Delay(1500);
		}
		Console.WriteLine($"LEGACY {(why == null ? "ACCEPTED" : "REJECTED: " + why)} after {sw.ElapsedMilliseconds} ms; exit {last?.Ip}/{last?.Loc}; conns {oc0}->{oc1}");
		return why == null ? 0 : 1;
	}

	static async Task<int> Main(string[] a)
	{
		string mode = a.Length > 0 ? a[0] : "nat64"; int port = 10850;
		int window = a.Length > 1 ? int.Parse(a[1]) * 1000 : 55000;
		if (mode == "legacy") return await Legacy(port, window);
		bool hy = mode.StartsWith("hybrid");
		if (hy) port = 10860;
		var v = hy
			? new TunVerify
			{
				Path = mode == "hybrid" ? TunPath.Hybrid : TunPath.Warp, Foreign = false, Nat64 = false, Race = Trace.Parse("fl=1\nip=104.28.0.9\nloc=IR\ncolo=IKA\nwarp=on\n"), Before = null,
				Conns = mode == "hybrid" ? (_ => Task.Run(() => Stats(port))) : null, WindowMs = window,
			}
			: new TunVerify
			{
				Path = TunPath.Engine, Foreign = true, Nat64 = true, Race = T("185.10.20.30", "DE"), Before = null,
				Conns = _ => Task.Run(() => Stats(port)), WindowMs = window,
			};
		var sw = Stopwatch.StartNew();
		var got = await v.RunAsync(CancellationToken.None);
		Console.WriteLine($"NEW {(got != null ? "ACCEPTED" : "REJECTED: " + v.Why)} after {sw.ElapsedMilliseconds} ms; exit {got?.Ip}/{got?.Loc}; {v.Summary()}");
		return got != null ? 0 : 1;
	}
} }
