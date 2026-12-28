using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.13.0-test5: شبکه/دیسک «Ghostunnel» (GhostPlan منطق محض). API در ایران مستقیم فیلتر است: فراخوانی‌های
/// اتصال از داخل SOCKS روش واسط می‌روند (HTTPS روی SOCKS5 دستی، چون net48 پروکسی SOCKS ندارد).
/// ورود: وقتی RahVPN (هر روشی) وصل است یا VPN دیگری روشن است، درخواست از همان تونل می‌رود.
/// رمز هرگز ذخیره/لاگ نمی‌شود؛ فقط توکن‌ها DPAPI در id\ghost\ghost.bin.
/// </summary>
internal static class GhostNet
{
	internal static string Dir => Path.Combine(Paths.Root, "id", "ghost");
	static string TokenFile => Path.Combine(Dir, "ghost.bin");
	static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RahVPN-ghost-0.13.0");
	static readonly object fileLock = new object();
	internal static bool SignedIn => Load() != null;
	internal static string LastQuota;
	/// <summary>آخرین سهمیه (مصرف/کل بایت) و کشورهای فهرست سرورها؛ برای رابط و MethodCatalog هارک.</summary>
	internal static (long Used, long Total)? LastQuotaValues;
	internal static System.Collections.Generic.List<(string Cc, string City)> LastCountries;

	static GhostPlan.Tokens Load()
	{
		try { lock (fileLock) return File.Exists(TokenFile) ? GhostPlan.ParseStore(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(TokenFile), Entropy, DataProtectionScope.CurrentUser))) : null; }
		catch { return null; }
	}
	static void Save(GhostPlan.Tokens t)
	{
		lock (fileLock)
		{
			Directory.CreateDirectory(Dir);
			File.WriteAllBytes(TokenFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(GhostPlan.StoreText(t)), Entropy, DataProtectionScope.CurrentUser));
		}
	}
	internal static void SignOut() { lock (fileLock) { try { File.Delete(TokenFile); } catch { } } }

	// ── HTTPS روی SOCKS5 واسط (یا مستقیم وقتی uplinkPort=0) ──
	internal static async Task<(int St, string Body)> CallAsync(string method, string path, string body, string bearer, int uplinkPort, CancellationToken ct)
	{
		var uri = new Uri(GhostPlan.Api + path);
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(TimeSpan.FromSeconds(30));
		var t = cts.Token;
		TcpClient tcp = new TcpClient();
		try
		{
			await DialAsync(tcp, uri.Host, uri.Port, uplinkPort, t);
			using var ssl = new SslStream(tcp.GetStream(), false);
			await ssl.AuthenticateAsClientAsync(uri.Host);
			var sb = new StringBuilder();
			sb.Append(method).Append(' ').Append(uri.PathAndQuery).Append(" HTTP/1.1\r\nHost: ").Append(uri.Host)
				.Append("\r\nAccept: application/json\r\nUser-Agent: RahVPN/").Append(MainForm.Version)
				.Append("\r\nConnection: close\r\n");
			if (bearer != null) sb.Append("Authorization: Bearer ").Append(bearer).Append("\r\n");
			byte[] payload = body != null ? Encoding.UTF8.GetBytes(body) : new byte[0];
			if (method == "POST") sb.Append("Content-Type: application/json\r\nContent-Length: ").Append(payload.Length).Append("\r\n");
			sb.Append("\r\n");
			var head = Encoding.ASCII.GetBytes(sb.ToString());
			await ssl.WriteAsync(head, 0, head.Length, t);
			if (payload.Length > 0) await ssl.WriteAsync(payload, 0, payload.Length, t);
			using var ms = new MemoryStream();
			var rb = new byte[8192]; int n;
			while ((n = await ssl.ReadAsync(rb, 0, rb.Length, t)) > 0) ms.Write(rb, 0, n);
			return ParseHttp(Encoding.UTF8.GetString(ms.ToArray()));
		}
		finally { tcp.Dispose(); }
	}
	/// <summary>TCP to host:port through the uplink SOCKS5 (hand-rolled: net48 has no SOCKS proxy), or directly when uplinkPort = 0.</summary>
	static async Task DialAsync(TcpClient tcp, string hostName, int port, int uplinkPort, CancellationToken t)
	{
		if (uplinkPort > 0)
		{
			await tcp.ConnectAsync(IPAddress.Loopback, uplinkPort);
			var s = tcp.GetStream();
			await s.WriteAsync(new byte[] { 5, 1, 0 }, 0, 3, t);
			var buf = new byte[512];
			if (await ReadN(s, buf, 2, t) < 2 || buf[1] != 0) throw new IOException("socks auth");
			var host = Encoding.ASCII.GetBytes(hostName);
			var req = new byte[7 + host.Length];
			req[0] = 5; req[1] = 1; req[2] = 0; req[3] = 3; req[4] = (byte)host.Length;
			Array.Copy(host, 0, req, 5, host.Length);
			req[5 + host.Length] = (byte)(port >> 8); req[6 + host.Length] = (byte)port;
			await s.WriteAsync(req, 0, req.Length, t);
			if (await ReadN(s, buf, 4, t) < 4 || buf[1] != 0) throw new IOException("socks connect");
			// نشانی مقصد در پاسخ SOCKS: IPv4=۴ بایت، نام=۱ بایت طول + نام، IPv6=۱۶ بایت؛ بعد ۲ بایت پورت
			int addr = buf[3] == 1 ? 4 : buf[3] == 4 ? 16 : buf[3] == 3 ? -1 : throw new IOException("socks atyp");
			if (addr < 0) { if (await ReadN(s, buf, 1, t) < 1) throw new IOException("socks connect"); addr = buf[0]; }
			await ReadN(s, buf, addr + 2, t);
		}
		else await tcp.ConnectAsync(hostName, port);
	}

	/// <summary>
	/// Batch 1 (Android parity e2ec35d): connect time (ms) to a Ghostunnel server's REALITY address on host:port through the path the tunnel
	/// will take (uplink SOCKS, or direct when 0), BEFORE any tunnel exists (extra tunnels can hit device_limit). TCP + a TLS handshake: an
	/// xray/aether SOCKS inbound may answer CONNECT before it dials, so the TLS round trip is what reaches the server. A TLS error after the
	/// server answered (REALITY forwards an unknown SNI to its cover site) still counts as reached. -1 = failed / timeout.
	/// </summary>
	internal static async Task<int> ProbeMsAsync(string host, int port, int uplinkPort, int timeoutMs, CancellationToken ct)
	{
		if (string.IsNullOrEmpty(host) || port <= 0 || port > 65535) return -1;
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(Math.Max(100, timeoutMs));
		var sw = System.Diagnostics.Stopwatch.StartNew();
		var tcp = new TcpClient();
		using var reg = cts.Token.Register(() => { try { tcp.Close(); } catch { } });
		try
		{
			await DialAsync(tcp, host, port, uplinkPort, cts.Token);
			using var ssl = new SslStream(tcp.GetStream(), false, (a, b, c, d) => true);
			try { await ssl.AuthenticateAsClientAsync(host); }
			catch (System.Security.Authentication.AuthenticationException) when (!cts.IsCancellationRequested) { }
			if (cts.IsCancellationRequested) return -1;
			return Math.Max(1, (int)sw.ElapsedMilliseconds);
		}
		catch { return -1; }
		finally { tcp.Dispose(); }
	}

	/// <summary>
	/// Measures GhostPlan.ProbeCandidates (≤ ProbeCount, spread across regions) in parallel, each ≤ ProbeTimeoutMs, all ≤ ProbeBudgetMs, and
	/// stamps Server.LatencyMs for GhostPlan.Pick. A server without a listed address stays unmeasured (order falls back to region, then load).
	/// </summary>
	internal static async Task ProbeHostsAsync(System.Collections.Generic.List<GhostPlan.Server> servers, string cc, string transportPref, int uplinkPort, IProgress<string> log, CancellationToken ct)
	{
		var cands = GhostPlan.ProbeCandidates(servers, cc, transportPref).ConvertAll(x => x.Srv).FindAll(s => s.Host.Length > 0 && s.LatencyMs == null);
		if (cands.Count == 0) return;
		var jobs = cands.ConvertAll(srv => Task.Run(async () => { int ms = await ProbeMsAsync(srv.Host, 443, uplinkPort, GhostPlan.ProbeTimeoutMs, ct); if (ms >= 0) srv.LatencyMs = ms; }));
		await Task.WhenAny(Task.WhenAll(jobs), Task.Delay(GhostPlan.ProbeBudgetMs, ct));
		int got = cands.FindAll(s => s.LatencyMs != null).Count;
		log?.Report($"Ghostunnel: تأخیر {got} از {cands.Count} سرور اندازه‌گیری شد (پیش از ساخت تونل)");
	}

	static async Task<int> ReadN(NetworkStream s, byte[] buf, int count, CancellationToken t)
	{
		int got = 0;
		while (got < count) { int n = await s.ReadAsync(buf, got, count - got, t); if (n == 0) break; got += n; }
		return got;
	}
	/// <summary>پاسخ HTTP/1.1 (با chunked) → (وضعیت، بدنه). محض و قابل آزمون.</summary>
	internal static (int St, string Body) ParseHttp(string raw)
	{
		if (string.IsNullOrEmpty(raw)) return (0, "");
		int sp = raw.IndexOf(' '), he = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
		if (sp < 0 || he < 0 || !int.TryParse(raw.Substring(sp + 1, 3), out int st)) return (0, "");
		string head = raw.Substring(0, he).ToLowerInvariant(), body = raw.Substring(he + 4);
		if (head.Contains("transfer-encoding: chunked"))
		{
			var sb = new StringBuilder(); int i = 0;
			while (i < body.Length)
			{
				int eol = body.IndexOf("\r\n", i, StringComparison.Ordinal); if (eol < 0) break;
				if (!int.TryParse(body.Substring(i, eol - i).Trim(), System.Globalization.NumberStyles.HexNumber, null, out int len) || len <= 0) break;
				sb.Append(body, eol + 2, Math.Min(len, body.Length - eol - 2));
				i = eol + 2 + len + 2;
			}
			body = sb.ToString();
		}
		return (st, body);
	}

	/// <summary>ورود با ایمیل/رمز (رمز ذخیره نمی‌شود) + ثبت دستگاه؛ null = موفق، وگرنه متن خطای فارسی.</summary>
	internal static async Task<string> SignInAsync(string email, string password, string otp, IProgress<string> log, CancellationToken ct)
	{
		try
		{
			log?.Report("Ghostunnel: ورود به حساب…");
			var (st, b) = await CallAsync("POST", "/v1/auth", GhostPlan.AuthBody(email, password, otp), null, 0, ct);
			var tok = GhostPlan.ParseTokens(b);
			if (st != 200 || tok == null)
			{
				var code = GhostPlan.StatusError(st, GhostPlan.ApiCode(b));
				return Err.Note(code, GhostPlan.SignInError(st, b) + (code == GhostPlan.ApiDown ? " — اول RahVPN یا یک VPN با خروجی غیرایرانی را وصل کنید" : ""));
			}
			log?.Report("Ghostunnel: وارد شدید؛ ثبت این دستگاه…");
			var (dst, db) = await CallAsync("POST", "/v1/devices", GhostPlan.DeviceBody(MainForm.Version), tok.Access, 0, ct);
			var dev = GhostPlan.ParseTokens(db, tok.Refresh) ?? tok;
			dev.Device = GhostPlan.DeviceUuid(db) ?? dev.Device;
			if (dst != 201 && dst != 200) return Err.Note(GhostPlan.StatusError(dst, GhostPlan.ApiCode(db)), "ثبت دستگاه Ghostunnel انجام نشد (HTTP " + dst + ")");
			Save(dev);
			log?.Report("Ghostunnel: دستگاه ثبت و توکن‌ها رمزگذاری‌شده ذخیره شد؛ «اتصال» را بزنید");
			return null;
		}
		catch (Exception e) when (!(e is OperationCanceledException))
		{
			return Err.Note(GhostPlan.ApiDown, GhostPlan.Text(GhostPlan.ApiDown) + " — اول RahVPN یا یک VPN با خروجی غیرایرانی را وصل کنید (" + e.GetType().Name + ")");
		}
	}

	static async Task<GhostPlan.Tokens> FreshAsync(int uplinkPort, CancellationToken ct)
	{
		var s = Load(); if (s == null) return null;
		if (!GhostPlan.AccessDue(s.Access, DateTimeOffset.UtcNow.ToUnixTimeSeconds())) return s;
		if (string.IsNullOrEmpty(s.Refresh)) { SignOut(); return null; }
		var (st, b) = await CallAsync("POST", "/v1/tokens/refresh", GhostPlan.RefreshBody(s.Refresh), null, uplinkPort, ct);
		var n = GhostPlan.ParseTokens(b);
		if (st != 200 || n == null) { if (st == 401) SignOut(); return null; }
		n.Device = s.Device; Save(n); return n;
	}

	/// <summary>سهمیهٔ فعلی (مصرف/کل بایت + متن فارسی) از داخل واسط (uplinkPort=0 یعنی مستقیم/تونل سیستم)؛ null = نامعلوم/وارد نشده.</summary>
	internal static async Task<(long Used, long Total, string Text)?> QuotaAsync(int uplinkPort, CancellationToken ct)
	{
		try
		{
			var tok = await FreshAsync(uplinkPort, ct); if (tok == null) return null;
			var (st, b) = await CallAsync("GET", "/v1/subscription", null, tok.Access, uplinkPort, ct);
			if (st != 200) return null;
			LastQuota = GhostPlan.QuotaText(b); LastQuotaValues = GhostPlan.QuotaValues(b);
			return LastQuotaValues == null ? null : (LastQuotaValues.Value.Used, LastQuotaValues.Value.Total, LastQuota);
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { return null; }
	}
	/// <summary>کشورهای Ghostunnel از فهرست سرورها (از داخل واسط)؛ خالی = نامعلوم. نتیجه در LastCountries هم می‌ماند.</summary>
	internal static async Task<System.Collections.Generic.List<(string Cc, string City)>> CountriesAsync(int uplinkPort, CancellationToken ct)
	{
		try
		{
			var tok = await FreshAsync(uplinkPort, ct); if (tok == null) return LastCountries ?? new System.Collections.Generic.List<(string, string)>();
			var (st, b) = await CallAsync("GET", "/v1/servers?country=IR", null, tok.Access, uplinkPort, ct);
			if (st == 200) { var cs = GhostPlan.Countries(b); if (cs.Count > 0) LastCountries = cs; }
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { }
		return LastCountries ?? new System.Collections.Generic.List<(string, string)>();
	}

	/// <summary>
	/// ساخت تونل Ghostunnel از داخل واسط: توکن تازه ← سرورها ← بهترین (پروتکل، سرور) ← POST تونل ← پیکربندی xray.
	/// خروجی: (پیکربندی، عنوان) یا (null، کد خطا).
	/// </summary>
	internal static async Task<(string Cfg, string Title, string Code, string PeerExclude)> ConnectAsync(int uplinkPort, IProgress<string> log, CancellationToken ct, int port = GhostPlan.Port)
	{
		try
		{
			var tok = await FreshAsync(uplinkPort, ct);
			if (tok == null) return (null, null, GhostPlan.LoginNeeded, null);
			log?.Report("Ghostunnel: فهرست سرورها از داخل واسط…");
			var (sst, sb) = await CallAsync("GET", "/v1/servers?country=IR", null, tok.Access, uplinkPort, ct);
			if (sst == 401) { tok = await FreshAsync(uplinkPort, ct); if (tok != null) (sst, sb) = await CallAsync("GET", "/v1/servers?country=IR", null, tok.Access, uplinkPort, ct); }
			var servers = GhostPlan.ParseServers(sb);
			if (servers.Count > 0) LastCountries = GhostPlan.CountriesOf(servers);
			if (sst != 200 || servers.Count == 0) return (null, null, sst == 200 ? GhostPlan.NoServer : GhostPlan.StatusError(sst, GhostPlan.ApiCode(sb)), null);
			try
			{
				var (qst, qb) = await CallAsync("GET", "/v1/subscription", null, tok.Access, uplinkPort, ct);
				if (qst == 200) { LastQuota = GhostPlan.QuotaText(qb); LastQuotaValues = GhostPlan.QuotaValues(qb); if (LastQuota != null) log?.Report("Ghostunnel: " + LastQuota); }
			}
			catch (Exception e) when (!(e is OperationCanceledException)) { }
			// Batch 1 (Android parity): fastest = measured latency first, then nearest region, load last — measured before any tunnel
			await ProbeHostsAsync(servers, Methods.GhostCountry, Methods.GhostTransport, uplinkPort, log, ct);
			var tried = new System.Collections.Generic.HashSet<string>();
			for (int attempt = 0; attempt < 4; attempt++)
			{
				var pool = servers.FindAll(s => s.Transports.Exists(t => !tried.Contains(s.Id + ":" + t)));
				var (srv, transport) = GhostPlan.Pick(pool, Methods.GhostCountry, Methods.GhostTransport);
				if (srv == null) break;
				tried.Add(srv.Id + ":" + transport);
				string priv = null, pub = null;
				if (transport == "wireguard" || transport == "amneziawg") { (priv, pub) = GhostPlan.NewKeyPair(); }
				log?.Report($"Ghostunnel: ساخت تونل {transport} روی {srv.Name} ({srv.Cc}) " + (uplinkPort > 0 ? "از داخل واسط…" : "مستقیم…"));
				var (tst, tb) = await CallAsync("POST", "/v1/tunnels", GhostPlan.TunnelBody(srv.Id, transport, pub), tok.Access, uplinkPort, ct);
				if (tst != 201)
				{
					var code = GhostPlan.StatusError(tst, GhostPlan.ApiCode(tb));
					log?.Report("⚠ Ghostunnel: " + Err.Note(code, GhostPlan.Text(code) + $" ({transport})"));
					if (code == GhostPlan.Quota || code == GhostPlan.DeviceLimit || code == GhostPlan.LoginNeeded) return (null, null, code, null);
					continue;
				}
				var tun = GhostPlan.ParseTunnel(tb);
				string outbound = transport == "reality" ? GhostPlan.RealityOutbound(tb)
					: transport == "hysteria2" ? null // xray هستهٔ Hysteria ندارد؛ در این نسخه رد می‌شود و پروتکل بعدی امتحان می‌شود
					: GhostPlan.WireGuardOutbound(tb, priv);
				if (outbound == null) { log?.Report($"⚠ Ghostunnel: پروتکل {transport} در این نسخه پشتیبانی نمی‌شود؛ بعدی…"); continue; }
				var cfg = GhostPlan.XrayConfig(outbound, uplinkPort, port);
				if (cfg != null) return (cfg, $"Ghostunnel {srv.Name} ({srv.Cc}) • {transport}" + (srv.LatencyMs != null ? $" • {srv.LatencyMs}ms" : ""), null, GhostPlan.PeerExclude(tb));
			}
			return (null, null, GhostPlan.TransportDown, null);
		}
		catch (Exception e) when (!(e is OperationCanceledException))
		{
			log?.Report("⚠ Ghostunnel: " + e.GetType().Name);
			return (null, null, GhostPlan.ApiDown, null);
		}
	}
}
