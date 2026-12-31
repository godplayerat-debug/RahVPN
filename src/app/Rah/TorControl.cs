using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.13.0-test3: one control connection to the app's own tor (TorPlan.ControlPort, cookie auth) that counts the client streams it carried
/// («650 STREAM … SUCCEEDED», TorPlan.UserStreamSucceeded). The post-TUN data check reads the count right after the TUN came up and again
/// after each answer (TunVerify.Conns), like rah-outline's connection counter: an answer only counts as «through Tor» when this tor carried
/// a new stream. Streams = -1 while the connection is not (or no longer) authenticated.
/// </summary>
internal sealed class TorControl : IDisposable
{
	readonly TcpClient c = new TcpClient();
	long streams;
	volatile bool live;
	NetworkStream stream;
	readonly SemaphoreSlim writeLock = new SemaphoreSlim(1, 1);
	internal long Streams => live ? Interlocked.Read(ref streams) : -1;
	internal bool Live => live;

	/// <summary>
	/// Tor stability: send one control signal (TorPlan.NewnymLine / ClearDnsLine) on this authenticated
	/// connection. The «250 OK» reply is consumed by the read loop (not a stream event, so ignored there).
	/// False when the connection is not live or the write fails; never throws.
	/// </summary>
	internal async Task<bool> SignalAsync(string line, CancellationToken ct)
	{
		if (!live || stream == null || line == null) return false;
		try
		{
			await writeLock.WaitAsync(ct).ConfigureAwait(false);
			try
			{
				if (!live) return false;
				var b = Encoding.ASCII.GetBytes(line);
				await stream.WriteAsync(b, 0, b.Length, ct).ConfigureAwait(false);
				await stream.FlushAsync(ct).ConfigureAwait(false);
				return true;
			}
			finally { writeLock.Release(); }
		}
		catch { return false; }
	}

	/// <summary>Fresh circuits + clear Tor's DNS cache (trace-failure / soft E301 recovery).</summary>
	internal async Task<bool> NewnymAsync(CancellationToken ct)
		=> await SignalAsync(TorPlan.NewnymLine, ct).ConfigureAwait(false)
			&& await SignalAsync(TorPlan.ClearDnsLine, ct).ConfigureAwait(false);

	/// <summary>Connects, authenticates with the cookie and subscribes to STREAM events; null (and why) when any step fails.</summary>
	internal static async Task<(TorControl Ctl, string Why)> OpenAsync(int port, string cookieFile, int timeoutMs, CancellationToken ct)
	{
		byte[] cookie;
		try { cookie = File.ReadAllBytes(cookieFile); } catch (Exception e) { return (null, "cookie: " + e.GetType().Name); }
		var auth = TorPlan.AuthLine(cookie);
		if (auth == null) return (null, "cookie: " + cookie.Length + " bytes");
		var t = new TorControl();
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(timeoutMs);
		using var reg = cts.Token.Register(() => { if (!t.live) try { t.c.Close(); } catch { } });
		try
		{
			await t.c.ConnectAsync("127.0.0.1", port).ConfigureAwait(false);
			var s = t.c.GetStream(); t.stream = s;
			var rd = new StreamReader(s, Encoding.ASCII, false, 1024, true);
			async Task<string> Cmd(string line)
			{
				var b = Encoding.ASCII.GetBytes(line);
				await s.WriteAsync(b, 0, b.Length).ConfigureAwait(false);
				return await rd.ReadLineAsync().ConfigureAwait(false);
			}
			var a = await Cmd(auth).ConfigureAwait(false);
			if (!TorPlan.ReplyOk(a)) { t.Dispose(); return (null, "AUTHENTICATE: " + (a ?? "closed")); }
			var e2 = await Cmd("SETEVENTS STREAM\r\n").ConfigureAwait(false);
			if (!TorPlan.ReplyOk(e2)) { t.Dispose(); return (null, "SETEVENTS: " + (e2 ?? "closed")); }
			t.live = true;
			_ = Task.Run(() => t.ReadLoop(rd));
			return (t, null);
		}
		catch (Exception e)
		{
			t.Dispose();
			return (null, (cts.IsCancellationRequested && !ct.IsCancellationRequested ? "timeout" : e.GetType().Name));
		}
	}

	async Task ReadLoop(StreamReader rd)
	{
		try
		{
			string l;
			while ((l = await rd.ReadLineAsync().ConfigureAwait(false)) != null)
				if (TorPlan.UserStreamSucceeded(l)) Interlocked.Increment(ref streams);
		}
		catch { }
		live = false; // tor closed the control connection (or it was disposed): the count is unknown from here on
	}

	public void Dispose() { live = false; try { c.Close(); } catch { } }
}
