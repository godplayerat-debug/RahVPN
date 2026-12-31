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
	/// <summary>2026-12-29 (item 5): the last quota survives a restart (id\ghost\quota.txt, «used total unixSec», no secrets).</summary>
	static string QuotaFile => Path.Combine(Dir, "quota.txt");
	static string lastQuota; static (long Used, long Total)? lastQuotaValues; static bool quotaLoaded;
	internal static string LastQuota { get { LoadQuota(); return lastQuota; } set { lastQuota = value; } }
	/// <summary>آخرین سهمیه (مصرف/کل بایت) و کشورهای فهرست سرورها؛ برای رابط و MethodCatalog هارک.</summary>
	internal static (long Used, long Total)? LastQuotaValues
	{
		get { LoadQuota(); return lastQuotaValues; }
		set { lastQuotaValues = value; quotaLoaded = true; if (value != null) SaveQuota(value.Value.Used, value.Value.Total); }
	}
	static void LoadQuota()
	{
		if (quotaLoaded) return; quotaLoaded = true;
		try
		{
			string t; lock (fileLock) t = File.Exists(QuotaFile) ? File.ReadAllText(QuotaFile) : null;
			var q = GhostPlan.ParseQuotaStore(t);
			if (q != null) { lastQuotaValues = (q.Value.Used, q.Value.Total); lastQuota ??= GhostPlan.QuotaTextOf(q.Value.Used, q.Value.Total); }
		}
		catch { }
	}
	static void SaveQuota(long used, long total)
	{
		try { lock (fileLock) { Directory.CreateDirectory(Dir); File.WriteAllText(QuotaFile, GhostPlan.QuotaStoreText(used, total, DateTimeOffset.UtcNow.ToUnixTimeSeconds())); } } catch { }
	}
	internal static System.Collections.Generic.List<(string Cc, string City)> LastCountries;
	/// <summary>2026-12-29 (item 5: only SG/AU while disconnected): this run's list, else the countries of the cached server list; empty = never read.</summary>
	internal static System.Collections.Generic.List<(string Cc, string City)> KnownCountries()
	{
		if (LastCountries != null && LastCountries.Count > 0) return LastCountries;
		var cs = GhostPlan.Countries(LoadServerCache());
		if (cs.Count > 0) LastCountries = cs;
		return cs;
	}
	/// <summary>Items 5 / 7: servers whose tunnel failed this session (10 min), and the server the last ConnectAsync built.</summary>
	internal static readonly GhostPlan.DeadServers Dead = new GhostPlan.DeadServers();
	internal static int LastServerId;
	internal static void MarkDead(int id, string why, IProgress<string> log)
	{
		if (id <= 0) return;
		Dead.Mark(id, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
		log?.Report($"Ghostunnel: سرور {id} ({why}) تا ۱۰ دقیقه دوباره انتخاب نمی‌شود؛ سرور بعدی");
	}
	/// <summary>Batch 3 (Android d72f5f2 KEY_SERVERS): last good /v1/servers body (no secrets: public server list), used only when the API cannot be
	/// reached (REALITY-direct with no intermediate, transient failure).</summary>
	static string ServersFile => Path.Combine(Dir, "servers.json");
	internal static string LoadServerCache()
	{
		try { lock (fileLock) return File.Exists(ServersFile) ? File.ReadAllText(ServersFile, Encoding.UTF8) : null; }
		catch { return null; }
	}
	static void SaveServerCache(string body)
	{
		try { lock (fileLock) { Directory.CreateDirectory(Dir); File.WriteAllText(ServersFile, body, new UTF8Encoding(false)); } } catch { }
	}

	internal static string LastStoreError; // debug 5b
	internal static volatile string LastErrorDetail; // debug 5b: last store/save failure detail for the log
	// corrupt/unreadable token store is not "signed out"
	static GhostPlan.Tokens Load()
	{
		try
		{
			lock (fileLock)
			{
				if (!File.Exists(TokenFile)) { LastStoreError = null; return null; }
				var t = GhostPlan.ParseStore(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(TokenFile), Entropy, DataProtectionScope.CurrentUser)));
				LastStoreError = t == null ? "ذخیره‌گاه توکن Ghostunnel خوانا نیست؛ دست نخورد" : null;
				return t;
			}
		}
		catch (Exception e) { LastStoreError = "ذخیره‌گاه توکن Ghostunnel خوانا نیست (" + e.GetType().Name + ")؛ دست نخورد"; return null; }
	}
	/// <summary>Debug 5b: false = existing store is corrupt/unreadable and was left untouched (never overwritten).</summary>
	static bool Save(GhostPlan.Tokens t)
	{
		lock (fileLock)
		{
			Load(); // re-check the on-disk store under the same lock (Monitor is reentrant)
			if (LastStoreError != null) return false; // debug 5b: corrupt ghost store kept untouched
			Directory.CreateDirectory(Dir);
			File.WriteAllBytes(TokenFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(GhostPlan.StoreText(t)), Entropy, DataProtectionScope.CurrentUser));
			return true;
		}
	}
	internal static void SignOut() { lock (fileLock) { try { File.Delete(TokenFile); } catch { } try { File.Delete(QuotaFile); } catch { } } LastStoreError = null; lastQuota = null; lastQuotaValues = null; }

	// ── HTTPS روی SOCKS5 واسط (یا مستقیم وقتی uplinkPort=0) ──
	internal static async Task<(int St, string Body)> CallAsync(string method, string path, string body, string bearer, int uplinkPort, CancellationToken ct)
	{
		var uri = new Uri(GhostPlan.Api + path);
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(TimeSpan.FromSeconds(30));
		var t = cts.Token;
		TcpClient tcp = new TcpClient();
		using var reg = t.Register(() => { try { tcp.Close(); } catch { } }); // debug P1: cancel/timeout must close socket, else dial/TLS hang past 30s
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
			return GhostPlan.ParseHttp(ms.ToArray()); // batch 3: parsed as bytes (chunk sizes are byte counts), decoded once
		}
		finally { tcp.Dispose(); }
	}
	/// <summary>TCP to host:port through the uplink SOCKS5 (hand-rolled: net48 has no SOCKS proxy), or directly when uplinkPort = 0.</summary>
	internal static async Task DialAsync(TcpClient tcp, string hostName, int port, int uplinkPort, CancellationToken t) // internal: VeilNet fetches its subscription through the same uplink SOCKS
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
	internal static async Task<int> ProbeMsAsync(string host, int port, int uplinkPort, int timeoutMs, CancellationToken ct) =>
		(await ProbeStageAsync(host, port, uplinkPort, timeoutMs, ct)).Ms;
	/// <summary>Probe with its failure stage (socks/tls/timeout/reset/other) so the log says where it died, never a bare -1.</summary>
	internal static async Task<(int Ms, string Stage)> ProbeStageAsync(string host, int port, int uplinkPort, int timeoutMs, CancellationToken ct)
	{
		if (string.IsNullOrEmpty(host) || port <= 0 || port > 65535) return (-1, "other");
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(Math.Max(100, timeoutMs));
		var sw = System.Diagnostics.Stopwatch.StartNew();
		var tcp = new TcpClient();
		using var reg = cts.Token.Register(() => { try { tcp.Close(); } catch { } });
		string stage = uplinkPort > 0 ? "socks" : "tls";
		try
		{
			await DialAsync(tcp, host, port, uplinkPort, cts.Token);
			stage = "tls";
			using var ssl = new SslStream(tcp.GetStream(), false, (a, b, c, d) => true);
			try { await ssl.AuthenticateAsClientAsync(host); }
			catch (System.Security.Authentication.AuthenticationException) when (!cts.IsCancellationRequested) { }
			if (cts.IsCancellationRequested) return (-1, "timeout");
			return (Math.Max(1, (int)sw.ElapsedMilliseconds), "ok");
		}
		catch (Exception e)
		{
			if (cts.IsCancellationRequested && !ct.IsCancellationRequested) return (-1, "timeout");
			var se = e as SocketException ?? e.InnerException as SocketException;
			if (se != null && (se.SocketErrorCode == SocketError.ConnectionReset || se.SocketErrorCode == SocketError.ConnectionAborted)) return (-1, "reset");
			if (se != null && se.SocketErrorCode == SocketError.TimedOut) return (-1, "timeout");
			if (e is IOException && (e.Message ?? "").StartsWith("socks")) return (-1, "socks");
			return (-1, stage);
		}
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
		using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct); budget.CancelAfter(GhostPlan.ProbeBudgetMs);
		var failStages = new System.Collections.Concurrent.ConcurrentBag<string>();
		var jobs = cands.ConvertAll(srv => Task.Run(async () => { var (ms, stage) = await ProbeStageAsync(srv.Host, 443, uplinkPort, GhostPlan.ProbeTimeoutMs, budget.Token); if (ms >= 0) srv.LatencyMs = ms; else failStages.Add(stage); }));
		var sw = System.Diagnostics.Stopwatch.StartNew(); long firstMs = -1;
		while (true)
		{
			int measured = cands.FindAll(s => s.LatencyMs != null).Count;
			if (measured > 0 && firstMs < 0) firstMs = sw.ElapsedMilliseconds;
			if (GhostPlan.ProbeWaitDone(measured, cands.Count, sw.ElapsedMilliseconds, firstMs)) break;
			try { await Task.Delay(100, ct); } catch { break; }
		}
		try { budget.Cancel(); } catch { }
		try { await Task.WhenAll(jobs); } catch { }
		int got = cands.FindAll(s => s.LatencyMs != null).Count;
		log?.Report($"Ghostunnel: تأخیر {got} از {cands.Count} سرور اندازه‌گیری شد (پیش از ساخت تونل)" +
			(failStages.Count > 0 ? "؛ پروب‌های ناموفق: " + string.Join("، ", failStages) : ""));
	}

	/// <summary>
	/// P1 (E191 uplink-ready): wait until the intermediate SOCKS actually carries data to the API host (TCP+TLS probe through
	/// it, GhostPlan.UplinkWaitDelaysMs backoff) BEFORE any API call. (true, null) = ready (or no uplink: direct/cached path,
	/// unchanged); (false, text) = never ready within the bounded budget — the caller fails with that precise E191 detail and
	/// no API call (token refresh included) was made. Cancellation still propagates.
	/// </summary>
	internal static async Task<(bool Ready, string Why)> WaitUplinkReadyAsync(int uplinkPort, IProgress<string> log, CancellationToken ct)
	{
		if (uplinkPort <= 0) return (true, null);
		string host = new Uri(GhostPlan.Api).Host;
		var sw = System.Diagnostics.Stopwatch.StartNew();
		for (int i = 0; i < GhostPlan.UplinkWaitDelaysMs.Length; i++)
		{
			if (GhostPlan.UplinkWaitDelaysMs[i] > 0) await Task.Delay(GhostPlan.UplinkWaitDelaysMs[i], ct);
			var (probeMs, probeStage) = await ProbeStageAsync(host, 443, uplinkPort, GhostPlan.UplinkProbeTimeoutMs, ct);
			if (probeMs >= 0)
			{
				if (i > 0) log?.Report($"Ghostunnel: واسط پس از {i + 1} تلاش آماده شد ({sw.Elapsed.TotalSeconds:0.0} ثانیه)؛ API از داخل واسط…");
				return (true, null);
			}
			ct.ThrowIfCancellationRequested();
			log?.Report($"Ghostunnel: پروب واسط ناموفق stage={probeStage} ({GhostPlan.ProbeStageText(probeStage)}) تلاش {i + 1} از {GhostPlan.UplinkWaitDelaysMs.Length}" + (i + 1 < GhostPlan.UplinkWaitDelaysMs.Length ? "؛ دوباره…" : ""));
		}
		return (false, GhostPlan.UplinkNotReadyText(uplinkPort, GhostPlan.UplinkWaitDelaysMs.Length, sw.ElapsedMilliseconds));
	}

	/// <summary>Race direct API probe vs intermediate readiness in parallel; first proven path wins.
	/// Returns (uplinkPortToUse: 0=direct, whyWhenNeither). No serial 19.6 s wait.</summary>
	internal static async Task<(int Up, string Why)> RaceApiUplinkAsync(int uplinkPort, IProgress<string> log, CancellationToken ct)
	{
		if (uplinkPort <= 0) return (0, null);
		string host = new Uri(GhostPlan.Api).Host;
		using var raceCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		var directTask = Task.Run(async () =>
		{
			try
			{
				var (ms, stage) = await ProbeStageAsync(host, 443, 0, GhostPlan.UplinkProbeTimeoutMs, raceCts.Token);
				return (Ok: ms >= 0, Stage: stage);
			}
			catch { return (Ok: false, Stage: "other"); }
		});
		var uplinkTask = Task.Run(async () =>
		{
			try { return await WaitUplinkReadyAsync(uplinkPort, log, raceCts.Token); }
			catch { return (Ready: false, Why: (string)null); }
		});
		var first = await Task.WhenAny(directTask, uplinkTask);
		bool directFirst = first == directTask;
		bool directOk = false, uplinkOk = false; string why = null;
		if (directFirst)
		{
			directOk = (await directTask).Ok;
			if (directOk) { raceCts.Cancel(); log?.Report("Ghostunnel: API مستقیم زودتر جواب داد؛ بدون واسط ادامه می‌دهیم (مسابقهٔ موازی)"); return (GhostPlan.ApiRaceWinner(uplinkPort, true, false, true), null); }
			(uplinkOk, why) = await uplinkTask;
		}
		else
		{
			(uplinkOk, why) = await uplinkTask;
			if (uplinkOk) { raceCts.Cancel(); log?.Report("Ghostunnel: واسط API زودتر آماده شد؛ API از داخل واسط (مسابقهٔ موازی)"); return (GhostPlan.ApiRaceWinner(uplinkPort, false, true, false), null); }
			directOk = (await directTask).Ok;
			if (directOk) log?.Report("Ghostunnel: واسط آماده نشد ولی API مستقیم جواب داد؛ بدون واسط ادامه می‌دهیم");
		}
		int winner = GhostPlan.ApiRaceWinner(uplinkPort, directOk, uplinkOk, directFirst);
		return (winner, winner < 0 ? why : null);
	}

	static async Task<int> ReadN(NetworkStream s, byte[] buf, int count, CancellationToken t)
	{
		int got = 0;
		while (got < count) { int n = await s.ReadAsync(buf, got, count - got, t); if (n == 0) break; got += n; }
		return got;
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
			if (!Save(dev)) return LastStoreError + " — اول از حساب Ghostunnel «خروج» بزنید تا ذخیره‌گاه خراب پاک شود، بعد دوباره وارد شوید";
			log?.Report("Ghostunnel: دستگاه ثبت و توکن‌ها رمزگذاری‌شده ذخیره شد؛ «اتصال» را بزنید");
			return null;
		}
		catch (Exception e) when (!(e is OperationCanceledException))
		{
			return Err.Note(GhostPlan.ApiDown, GhostPlan.Text(GhostPlan.ApiDown) + " — اول RahVPN یا یک VPN با خروجی غیرایرانی را وصل کنید (" + GhostPlan.ExceptionText(e) + ")");
		}
	}

	static async Task<GhostPlan.Tokens> FreshAsync(int uplinkPort, CancellationToken ct)
	{
		try { return await FreshCoreAsync(uplinkPort, ct); }
		catch (Exception e) when (!(e is OperationCanceledException)) { LastErrorDetail = GhostPlan.ExceptionText(e); return Load(); } // never NRE the connect path
	}
	static async Task<GhostPlan.Tokens> FreshCoreAsync(int uplinkPort, CancellationToken ct)
	{
		var s = Load(); if (s == null) return null;
		if (!GhostPlan.AccessDue(s.Access, DateTimeOffset.UtcNow.ToUnixTimeSeconds())) return s;
		if (string.IsNullOrEmpty(s.Refresh)) { SignOut(); return null; }
		var (st, b) = await CallAsync("POST", "/v1/tokens/refresh", GhostPlan.RefreshBody(s.Refresh), null, uplinkPort, ct);
		var n = GhostPlan.ParseTokens(b);
		if (st != 200 || n == null) { if (st == 401) SignOut(); return null; }
		n.Device = s.Device; if (!Save(n)) LastErrorDetail = LastStoreError; return n;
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
			if (st == 200) { var cs = GhostPlan.Countries(b); if (cs.Count > 0) { LastCountries = cs; if (GhostPlan.ParseServers(b).Count > 0) SaveServerCache(b); } }
		}
		catch (Exception e) when (!(e is OperationCanceledException)) { }
		return KnownCountries();
	}

	/// <summary>
	/// ساخت تونل Ghostunnel: توکن تازه ← سرورها ← بهترین (پروتکل، سرور) ← POST تونل ← پیکربندی xray. خروجی: (پیکربندی، عنوان) یا (null، کد خطا).
	/// Batch 3 (Android d72f5f2): API calls always ride the intermediate (apiUplink = GhostPlan.ApiUplinkFor), the tunnel data is dialed through
	/// GhostPlan.TunnelUplinkFor (0 in REALITY-direct). The cached server list is used only when the fresh one cannot be fetched. Quota is read in
	/// the background (with no intermediate it would only stall the connect on a filtered call). The log carries the full exception text
	/// (GhostPlan.ExceptionText), never a bare type name.
	/// </summary>
	internal static async Task<(string Cfg, string Title, string Code, string PeerExclude)> ConnectAsync(int uplinkPort, IProgress<string> log, CancellationToken ct, int port = GhostPlan.Port, string countryOverride = null)
	{
		string pref = Methods.GhostTransport;
		var connectSw = System.Diagnostics.Stopwatch.StartNew();
		// Regression 0800b7a field: the 45 s budget must NOT cover the pre-API phases (uplink wait up to ~19.5 s +
		// token + server list + probe on slow Irancell) — it cancelled healthy direct/REALITY-direct connects mid-call.
		// The budget caps only the tunnel-create attempt loop below (the warp-via-ghost stall it was added for).
		var bct = ct;
		bool direct = GhostPlan.IsDirect(pref);
		int apiUp = GhostPlan.ApiUplinkFor(pref, uplinkPort), tunUp = GhostPlan.TunnelUplinkFor(pref, uplinkPort);
		try
		{
			if (!SignedIn) return (null, null, GhostPlan.LoginNeeded, null);
			// Parallel race from the start: direct API vs intermediate (field 2026-12-31: fixed
			// 10897/ByeDPI always burned 4 tries/19.6 s serially before direct was tried).
			var (raceUp, uplinkWhy) = await RaceApiUplinkAsync(apiUp, log, ct);
			if (raceUp < 0 && direct && apiUp > 0) { log?.Report("⚠ Ghostunnel: نه API مستقیم نه واسط جواب داد (" + uplinkWhy + ")؛ با فهرست ذخیره‌شده ادامه می‌دهیم"); raceUp = 0; }
			if (raceUp < 0) { log?.Report("⚠ Ghostunnel: " + Err.Note(GhostPlan.ApiDown, uplinkWhy)); return (null, null, GhostPlan.ApiDown, null); }
			apiUp = raceUp;
			var tok = await FreshAsync(apiUp, ct);
			if (tok == null) return (null, null, GhostPlan.LoginNeeded, null);
			// Batch 3 (Android d72f5f2): the fresh list first; the cached one only when the API cannot be reached (REALITY-direct with no intermediate,
			// filtered / timed-out call) — the log then says which path failed and the full exception, never a bare type name
			string cached = LoadServerCache();
			log?.Report(apiUp > 0 ? "Ghostunnel: فهرست سرورها از داخل واسط…" : "Ghostunnel: فهرست سرورها (بدون واسط)…");
			int sst; string sb;
			try
			{
				(sst, sb) = await CallAsync("GET", "/v1/servers?country=IR", null, tok.Access, apiUp, ct);
				if (sst == 401) { tok = await FreshAsync(apiUp, ct); if (tok != null) (sst, sb) = await CallAsync("GET", "/v1/servers?country=IR", null, tok.Access, apiUp, ct); }
			}
			catch (Exception e) when (!(e is OperationCanceledException))
			{
				if (GhostPlan.ParseServers(cached).Count == 0) { log?.Report("⚠ Ghostunnel: " + Err.Note(GhostPlan.ApiDown, GhostPlan.ApiDownText(direct, apiUp > 0) + " (" + GhostPlan.ExceptionText(e) + ")")); return (null, null, GhostPlan.ApiDown, null); }
				log?.Report("⚠ Ghostunnel: فهرست تازهٔ سرورها نیامد (" + GhostPlan.ExceptionText(e) + ")؛ فهرست ذخیره‌شده به کار می‌رود");
				(sst, sb) = (0, null);
			}
			var freshList = sst == 200 ? GhostPlan.ParseServers(sb) : new System.Collections.Generic.List<GhostPlan.Server>();
			var servers = GhostPlan.ChooseServers(freshList, cached);
			if (freshList.Count > 0) SaveServerCache(sb);
			else if (servers.Count > 0 && sb != null) log?.Report("⚠ Ghostunnel: فهرست تازهٔ سرورها نیامد (HTTP " + sst + ")؛ فهرست ذخیره‌شده به کار می‌رود");
			if (servers.Count == 0)
			{
				var code = sst == 200 ? GhostPlan.NoServer : GhostPlan.StatusError(sst, GhostPlan.ApiCode(sb));
				if (code == GhostPlan.ApiDown) log?.Report("⚠ Ghostunnel: " + Err.Note(code, GhostPlan.ApiDownText(direct, apiUp > 0) + " (HTTP " + sst + ")"));
				return (null, null, code, null);
			}
			LastCountries = GhostPlan.CountriesOf(servers);
			if (tok == null) return (null, null, GhostPlan.LoginNeeded, null);
			// quota only informs the log/UI: read in the background, never on the connect path (batch 3 connect-time audit)
			var qTok = tok.Access;
			_ = Task.Run(async () =>
			{
				try
				{
					var (qst, qb) = await CallAsync("GET", "/v1/subscription", null, qTok, apiUp, ct);
					if (qst == 200) { LastQuota = GhostPlan.QuotaText(qb); LastQuotaValues = GhostPlan.QuotaValues(qb); if (LastQuota != null) log?.Report("Ghostunnel: " + LastQuota); }
				}
				catch { }
			});
			// Batch 1 (Android parity): fastest = measured latency first, then nearest region, load last — measured before any tunnel, on the path
			// the tunnel data will take (direct in REALITY-direct)
			log?.Report($"Ghostunnel: مرحلهٔ پروب پینگ ({connectSw.ElapsedMilliseconds / 1000} ثانیه از شروع)…");
			await ProbeHostsAsync(servers, countryOverride ?? Methods.GhostCountry, pref, tunUp, log, ct);
			using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
			budgetCts.CancelAfter(GhostPlan.ConnectBudgetMs);
			bct = budgetCts.Token;
			var loopSw = System.Diagnostics.Stopwatch.StartNew();
			var tried = new System.Collections.Generic.HashSet<string>();
			long nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
			LastServerId = 0;
			for (int attempt = 0; attempt < 4; attempt++)
			{
				if (!GhostPlan.ConnectAttemptAllowed(loopSw.ElapsedMilliseconds)) { log?.Report($"⚠ Ghostunnel: بودجهٔ کلی اتصال ({GhostPlan.ConnectBudgetMs / 1000} ثانیه) تمام شد؛ تلاش تازه شروع نمی‌شود"); break; }
				// items 5 / 7: next untried pair, servers that failed this session last (was: the same server/transport four times)
				var (srv, transport) = GhostPlan.NextPick(servers, countryOverride ?? Methods.GhostCountry, pref, tried, id => Dead.IsDead(id, nowSec));
				if (srv == null) break;
				tried.Add(GhostPlan.TryKey(srv, transport));
				if (Dead.IsDead(srv.Id, nowSec)) log?.Report($"Ghostunnel: سرور سالم دیگری نماند؛ دوباره {srv.Name} (چند دقیقه پیش ناموفق بود)");
				string priv = null, pub = null;
				if (transport == "wireguard") { (priv, pub) = GhostPlan.NewKeyPair(); }
				log?.Report($"Ghostunnel: ساخت تونل {transport} روی {srv.Name} ({srv.Cc}) (تلاش {attempt + 1}، {connectSw.ElapsedMilliseconds / 1000} ثانیه از شروع) " + (tunUp > 0 ? "از داخل واسط…" : apiUp > 0 ? "مستقیم (API از واسط)…" : "مستقیم…"));
				var (tst, tb) = await CallAsync("POST", "/v1/tunnels", GhostPlan.TunnelBody(srv.Id, transport, pub), tok.Access, apiUp, bct);
				if (tst != 201)
				{
					var code = GhostPlan.StatusError(tst, GhostPlan.ApiCode(tb));
					log?.Report("⚠ Ghostunnel: " + Err.Note(code, GhostPlan.Text(code) + $" ({transport} روی {srv.Name})"));
					if (code == GhostPlan.Quota || code == GhostPlan.DeviceLimit || code == GhostPlan.LoginNeeded) return (null, null, code, null);
					if (code == GhostPlan.NoServer) Dead.Mark(srv.Id, nowSec);
					continue;
				}
				string outbound = transport == "reality" ? GhostPlan.RealityOutbound(tb)
					: transport == "hysteria2" ? null // xray هستهٔ Hysteria ندارد؛ در این نسخه رد می‌شود و پروتکل بعدی امتحان می‌شود
					: GhostPlan.WireGuardOutbound(tb, priv);
				if (outbound == null) { log?.Report($"⚠ Ghostunnel: پروتکل {transport} در این نسخه پشتیبانی نمی‌شود؛ بعدی…"); continue; }
				var cfg = GhostPlan.XrayConfig(outbound, tunUp, port);
				if (cfg != null) LastServerId = srv.Id;
				if (cfg != null) return (cfg, $"Ghostunnel {srv.Name} ({srv.Cc}) • {transport}" + (srv.LatencyMs != null ? $" • پینگ واقعی {srv.LatencyMs}ms" : " • پینگ واقعی اندازه‌گیری نشد"), null, GhostPlan.PeerExclude(tb));
			}
			return (null, null, GhostPlan.TransportDown, null);
		}
		catch (OperationCanceledException) when (!ct.IsCancellationRequested)
		{
			log?.Report($"⚠ Ghostunnel: بودجهٔ کلی اتصال ({GhostPlan.ConnectBudgetMs / 1000} ثانیه) تمام شد");
			return (null, null, GhostPlan.TransportDown, null);
		}
		catch (Exception e) when (!(e is OperationCanceledException))
		{
			log?.Report("⚠ Ghostunnel: " + Err.Note(GhostPlan.ApiDown, GhostPlan.ApiDownText(direct, apiUp > 0) + " (" + GhostPlan.ExceptionText(e) + ")"));
			return (null, null, GhostPlan.ApiDown, null);
		}
	}
}
