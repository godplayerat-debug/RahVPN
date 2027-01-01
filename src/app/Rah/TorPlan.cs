using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Rah;

/// <summary>
/// 0.13.0-tor: «Tor» — tor.exe از Tor Expert Bundle 16.0.4 (tor 0.4.9.18، BSD-3) با پل‌های Snowflake، obfs4، meek یا پل دستی؛
/// lyrebird.exe (BSD-2 / GPL-3 نسخهٔ Tor Project) هر سه حمل‌کننده را دارد. sing-box ترافیک را به SocksPort همین tor می‌فرستد.
/// منطق بدون دیسک و شبکه است تا در tortest / tormutants آزموده شود.
/// </summary>
internal static class TorPlan
{
	internal const int Port = 10880;
	/// <summary>
	/// 0.13.0-test3: tor's control port (127.0.0.1 only, cookie auth). RahVPN counts the user streams this tor carried (STREAM events) to prove
	/// that the system traffic of the post-TUN data check really went through THIS tor process (TunCheck.Judge, TunPath.Tor).
	/// </summary>
	internal const int ControlPort = 10881;
	internal const string TransportKey = "tor.transport", BridgesKey = "tor.bridges", ExitKey = "tor.exit";

	/// <summary>گزینه‌های «پل Tor» (شناسه در methods.txt).</summary>
	internal static readonly Opt[] Transports =
	{
		new("snowflake", "Snowflake (پیشنهادی)", "پل Snowflake از راه WebRTC و دامنهٔ CDN؛ در ایران بیشتر از بقیه باز می‌ماند", "WebRTC پشت CDN؛ در ایران بیشتر باز است"),
		new("obfs4", "obfs4", "پل‌های داخلی obfs4 نسخهٔ Tor Browser؛ ترافیک شبیه داده‌ی تصادفی", "پل‌های داخلی obfs4"),
		new("meek", "meek (پشت CDN)", "پل meek پشت CDN77؛ کند ولی سخت بسته می‌شود", "پشت CDN77؛ کند ولی سخت بسته می‌شود"),
		new("auto", "خودکار (همهٔ پل‌های داخلی)", "Snowflake و obfs4 و meek با هم؛ Tor خودش راه باز را پیدا می‌کند", "همهٔ پل‌های داخلی با هم"),
		new("webtunnel", "WebTunnel (پل دستی)", "پل WebTunnel خودتان از bridges.torproject.org (در کادر پل دستی؛ شبیه HTTPS معمولی)", "پل WebTunnel در کادر پل دستی"),
		new("manual", "پل دستی", "پل‌هایی که خودتان از bridges.torproject.org یا @GetBridgesBot گرفته‌اید (هر خط یک پل)", "پل‌های خودتان؛ هر خط یک پل"),
	};
	/// <summary>Exit country options (owner 2027-01-01: changeable, incl. during connection via SETCONF+NEWNYM).
	/// "" = any non-Iran exit. IR is never offered (ExcludeExitNodes {ir} stays).</summary>
	internal static readonly Opt[] ExitCountries =
	{
		new("", "کشور خروجی: خودکار (غیرایرانی)", "Tor خودش سریع‌ترین خروجی غیرایرانی را پیدا می‌کند", "هر خروجی غیرایرانی"),
		new("DE", "آلمان", "خروجی Tor از آلمان", "خروجی آلمان"), new("NL", "هلند", "خروجی Tor از هلند", "خروجی هلند"),
		new("GB", "انگلستان", "خروجی Tor از انگلستان", "خروجی انگلستان"), new("FR", "فرانسه", "خروجی Tor از فرانسه", "خروجی فرانسه"),
		new("US", "آمریکا", "خروجی Tor از آمریکا", "خروجی آمریکا"), new("CA", "کانادا", "خروجی Tor از کانادا", "خروجی کانادا"),
		new("CH", "سوئیس", "خروجی Tor از سوئیس", "خروجی سوئیس"), new("SE", "سوئد", "خروجی Tor از سوئد", "خروجی سوئد"),
		new("JP", "ژاپن", "خروجی Tor از ژاپن", "خروجی ژاپن"),
	};
	internal static string NormalizeExit(string cc)
	{
		cc = (cc ?? "").Trim().ToUpperInvariant();
		foreach (var o in ExitCountries) if (o.Id == cc) return cc;
		return "";
	}
	/// <summary>Control-port line to change exit country live (then NEWNYM for fresh circuits).</summary>
	internal static string SetExitLine(string cc) => NormalizeExit(cc) == ""
		? "SETCONF ExitNodes=\r\n" : "SETCONF ExitNodes={" + NormalizeExit(cc).ToLowerInvariant() + "}\r\n";


	/// <summary>پل‌های داخلی pt_config.json همان Expert Bundle 16.0.4.</summary>
	internal static readonly Dictionary<string, string[]> BuiltIn = new()
	{
		["meek"] = new[] { "meek_lite 192.0.2.20:80 url=https://1603026938.rsc.cdn77.org front=www.phpmyadmin.net utls=HelloRandomizedALPN" },
		["obfs4"] = new[] {
			"obfs4 37.218.245.14:38224 D9A82D2F9C2F65A18407B1D2B764F130847F8B5D cert=bjRaMrr1BRiAW8IE9U5z27fQaYgOhX1UCmOpg2pFpoMvo6ZgQMzLsaTzzQNTlm7hNcb+Sg iat-mode=0",
			"obfs4 209.148.46.65:443 74FAD13168806246602538555B5521A0383A1875 cert=ssH+9rP8dG2NLDN2XuFw63hIO/9MNNinLmxQDpVa+7kTOa9/m+tGWT1SmSYpQ9uTBGa6Hw iat-mode=0",
			"obfs4 146.57.248.225:22 10A6CD36A537FCE513A322361547444B393989F0 cert=K1gDtDAIcUfeLqbstggjIw2rtgIKqdIhUlHp82XRqNSq/mtAjp1BIC9vHKJ2FAEpGssTPw iat-mode=0",
			"obfs4 45.145.95.6:27015 C5B7CD6946FF10C5B3E89691A7D3F2C122D2117C cert=TD7PbUO0/0k6xYHMPW3vJxICfkMZNdkRrb63Zhl5j9dW3iRGiCx0A7mPhe5T2EDzQ35+Zw iat-mode=0",
			"obfs4 51.222.13.177:80 5EDAC3B810E12B01F6FD8050D2FD3E277B289A08 cert=2uplIpLQ0q9+0qMFrK5pkaYRDOe460LL9WHBvatgkuRr/SL31wBOEupaMMJ6koRE6Ld0ew iat-mode=0",
			"obfs4 212.83.43.95:443 BFE712113A72899AD685764B211FACD30FF52C31 cert=ayq0XzCwhpdysn5o0EyDUbmSOx3X/oTEbzDMvczHOdBJKlvIdHHLJGkZARtT4dcBFArPPg iat-mode=1",
			"obfs4 212.83.43.74:443 39562501228A4D5E27FCA4C0C81A01EE23AE3EE4 cert=PBwr+S8JTVZo6MPdHnkTwXJPILWADLqfMGoVvhZClMq/Urndyd42BwX9YFJHZnBB3H0XCw iat-mode=1" },
		["snowflake"] = new[] {
			"snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 fingerprint=2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=https://1098762253.rsc.cdn77.org/ fronts=app.datapacket.com,www.datapacket.com ice=stun:stun.epygi.com:3478,stun:stun.uls.co.za:3478,stun:stun.voipgate.com:3478,stun:stun.mixvoip.com:3478,stun:stun.telnyx.com:3478,stun:stun.hot-chilli.net:3478,stun:stun.fitauto.ru:3478,stun:stun.m-online.net:3478 utls-imitate=hellorandomizedalpn",
			"snowflake 192.0.2.4:80 8838024498816A039FCBBAB14E6F40A0843051FA fingerprint=8838024498816A039FCBBAB14E6F40A0843051FA url=https://1098762253.rsc.cdn77.org/ fronts=app.datapacket.com,www.datapacket.com ice=stun:stun.epygi.com:3478,stun:stun.uls.co.za:3478,stun:stun.voipgate.com:3478,stun:stun.mixvoip.com:3478,stun:stun.telnyx.com:3478,stun:stun.hot-chilli.net:3478,stun:stun.fitauto.ru:3478,stun:stun.m-online.net:3478 utls-imitate=hellorandomizedalpn" },
	};

	static readonly string[] KnownPts = { "obfs4", "meek_lite", "snowflake", "webtunnel", "obfs3", "scramblesuit" };

	/// <summary>
	/// متن پل‌های دستی → فهرست پل‌های معتبر. «Bridge » ابتدای خط، خطوط خالی و # حذف؛ فقط حمل‌کنندهٔ شناخته‌شده یا IP:پورت ساده (پل vanilla).
	/// </summary>
	internal static List<string> ParseBridges(string text)
	{
		var l = new List<string>();
		foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
		{
			var s = raw.Trim();
			if (s.StartsWith("Bridge ", StringComparison.OrdinalIgnoreCase)) s = s.Substring(7).Trim();
			if (s.Length == 0 || s.StartsWith("#")) continue;
			var first = s.Split(' ')[0];
			if (first == "meek") s = "meek_lite" + s.Substring(4);
			first = s.Split(' ')[0];
			bool ok = KnownPts.Contains(first) ? s.Split(' ').Length >= 2 && HostPort(s.Split(' ')[1]) : HostPort(first);
			if (ok && !l.Contains(s)) l.Add(s);
		}
		return l;
	}

	static bool HostPort(string s)
	{
		int i = s.LastIndexOf(':'); if (i <= 0 || i == s.Length - 1) return false;
		if (!int.TryParse(s.Substring(i + 1), out int p) || p < 1 || p > 65535) return false;
		var h = s.Substring(0, i).Trim('[', ']');
		return System.Net.IPAddress.TryParse(h, out _);
	}

	/// <summary>پل‌های این اتصال؛ خالی = پل دستی بدون پل معتبر (خطای E170).</summary>
	internal static List<string> Bridges(string transport, string manual)
	{
		if (transport == "manual") return ParseBridges(manual);
		// 0.13.0-test5: WebTunnel bridges are per-user (BridgeDB/Moat); take the webtunnel lines of the manual box
		if (transport == "webtunnel") return ParseBridges(manual).Where(s => s.StartsWith("webtunnel ")).ToList();
		if (transport == "auto") return BuiltIn["snowflake"].Concat(BuiltIn["obfs4"]).Concat(BuiltIn["meek"]).ToList();
		return BuiltIn.TryGetValue(transport ?? "", out var b) ? b.ToList() : BuiltIn["snowflake"].ToList();
	}

	/// <summary>
	/// 0.13.0-test2: lyrebird path in ClientTransportPlugin, relative to tor.exe's folder (Proc starts tor with WorkingDirectory = engines\tor),
	/// unquoted and without spaces — exactly like Tor Browser's torrc-defaults («exec TorBrowser\Tor\PluggableTransports\lyrebird.exe»).
	/// REPRO (field log, Iran, «Tor: بوت 0٪» for 46–83 s): tor splits the ClientTransportPlugin value on whitespace and keeps quotes
	/// (config.c pt_parse_transport_line → smartlist_split_string; confline.c unescapes only a value that STARTS with a quote), so
	/// exec "C:/Users/…/lyrebird.exe" became argv[0] with literal quotes → the managed proxy never launched → bootstrap stuck at 0%.
	/// An absolute path cannot be used here either: a folder with a space (C:\Users\Ali Reza\…) would be split into two arguments.
	/// </summary>
	internal const string PtExec = @"pluggable_transports\lyrebird.exe";

	/// <summary>متن torrc. dataDir = DataDirectory؛ geo = پوشهٔ geoip (هر دو کل مقدار در گیومه — tor آن را باز می‌کند). lyrebird = PtExec نسبی.</summary>
	internal static string Torrc(List<string> bridges, string dataDir, string geoDir, int port = Port, int control = ControlPort, string exitCountry = "")
	{
		var sb = new StringBuilder();
		sb.Append("SocksPort 127.0.0.1:").Append(port).Append('\n');
		// 0.13.0-test3: control port for the stream counter (loopback only; the cookie file in DataDirectory, readable by this user only)
		sb.Append("ControlPort 127.0.0.1:").Append(control).Append("\nCookieAuthentication 1\n");
		sb.Append("DataDirectory ").Append(Q(dataDir)).Append('\n');
		if (geoDir != null)
		{
			sb.Append("GeoIPFile ").Append(Q(Path.Combine(geoDir, "geoip"))).Append('\n');
			sb.Append("GeoIPv6File ").Append(Q(Path.Combine(geoDir, "geoip6"))).Append('\n');
		}
		// Tor stability: AvoidDiskWrites 0 keeps the consensus/microdescriptor cache on disk (a rotated or restarted
		// tor then bootstraps from cache instead of refetching everything through a filtered bridge); entry guards
		// stay pinned; keepalives + fresh circuits keep a long-lived tunnel from dying on a stale circuit.
		sb.Append("AvoidDiskWrites 0\nUseEntryGuards 1\nKeepalivePeriod 30\nMaxCircuitDirtiness 300\nNewCircuitPeriod 30\nFetchDirInfoEarly 1\nUseMicrodescriptors 1\nSocksTimeout 90\nClientOnly 1\nLog notice stdout\n");
		// خروجی Tor هرگز ایران نیست
		sb.Append("ExcludeExitNodes {ir}\nStrictNodes 0\n");
		if (NormalizeExit(exitCountry) != "") sb.Append("ExitNodes {").Append(NormalizeExit(exitCountry).ToLowerInvariant()).Append("}\n");
		if (bridges.Count > 0)
		{
			sb.Append("UseBridges 1\n");
			var pts = bridges.Select(b => b.Split(' ')[0]).Where(KnownPts.Contains).Distinct().ToList();
			string ly = PtExec; // never Q(): quotes are not stripped on this line (see PtExec)
			var lyPts = pts.Where(p => p != "snowflake").ToList();
			if (lyPts.Count > 0) sb.Append("ClientTransportPlugin ").Append(string.Join(",", lyPts)).Append(" exec ").Append(ly).Append('\n');
			if (pts.Contains("snowflake")) sb.Append("ClientTransportPlugin snowflake exec ").Append(ly).Append('\n');
			foreach (var b in bridges) sb.Append("Bridge ").Append(b).Append('\n');
		}
		return sb.ToString();
	}

	static string Q(string p) => "\"" + (p ?? "").Replace("\\", "/") + "\"";

	// ───── Tor stability: stall rotation, trace-failure actions, soft recovery (pure; Engines.cs wires them) ─────
	/// <summary>Overall connect deadline for one Tor run (all bridge-window attempts share it).</summary>
	internal const int DeadlineSec = 175;
	/// <summary>No bootstrap progress for this long = the bridge window is stalled.</summary>
	internal const int StallNoProgressSec = 40;
	/// <summary>Still below <see cref="StallSlowPct"/> after this long in one attempt = stalled.</summary>
	internal const int StallSlowSec = 90, StallSlowPct = 50;
	/// <summary>Never rotate this close to the overall deadline: a fresh attempt could not finish anyway.</summary>
	internal const int StallDeadlineGuardSec = 25;
	/// <summary>Bridges per attempt (a rotating interleaved window of the full list).</summary>
	internal const int AttemptBridgeCount = 3;

	/// <summary>
	/// Is this attempt stalled and worth killing for the next bridge window? No progress for 40 s, or still
	/// under 50% after 90 s in the attempt — but never at 100% and never within 25 s of the overall deadline.
	/// </summary>
	internal static bool StallDue(double attemptElapsedSec, double sinceProgressSec, int pct, double overallElapsedSec, double deadlineSec = DeadlineSec)
	{
		if (pct >= 100) return false;
		if (deadlineSec - overallElapsedSec <= StallDeadlineGuardSec) return false;
		return sinceProgressSec >= StallNoProgressSec || (attemptElapsedSec >= StallSlowSec && pct < StallSlowPct);
	}

	/// <summary>
	/// The bridges of attempt <paramref name="attempt"/>: the full list interleaved round-robin by transport
	/// (snowflake, obfs4, meek, snowflake, …) so every window mixes transports, then a rotating window of
	/// <see cref="AttemptBridgeCount"/> (wrapping). Fewer bridges than the window = all of them, every attempt.
	/// </summary>
	internal static List<string> AttemptBridges(List<string> bridges, int attempt)
	{
		var all = bridges ?? new List<string>();
		if (all.Count == 0) return new List<string>();
		var groups = new List<List<string>>(); var byKey = new Dictionary<string, List<string>>();
		foreach (var b in all)
		{
			string key = b.Split(' ')[0];
			if (!byKey.TryGetValue(key, out var g)) { g = new List<string>(); byKey[key] = g; groups.Add(g); }
			g.Add(b);
		}
		var mixed = new List<string>();
		for (int i = 0; mixed.Count < all.Count; i++)
			foreach (var g in groups) if (i < g.Count) mixed.Add(g[i]);
		int n = mixed.Count, take = Math.Min(AttemptBridgeCount, n);
		if (n < AttemptBridgeCount) return mixed; // fewer than the window: all of them, same order, every attempt
		int start = ((attempt % n) + n) % n * AttemptBridgeCount % n;
		var r = new List<string>();
		for (int i = 0; i < take; i++) r.Add(mixed[(start + i) % n]);
		return r;
	}

	internal enum TraceAction { None, Newnym, Rotate }
	/// <summary>Bootstrap done but the trace probe keeps failing: 2 fails = fresh circuits (NEWNYM + DNS cache
	/// clear), 4 fails = rotate to the next bridge window. Anything else = keep probing this attempt.</summary>
	internal static TraceAction TraceFailAction(int fails)
		=> fails >= 4 ? TraceAction.Rotate : fails == 2 ? TraceAction.Newnym : TraceAction.None;

	/// <summary>Guard state deleted between attempts (a pinned dead guard must not poison the next window);
	/// the consensus/microdescriptor cache files are deliberately NOT here — they stay (AvoidDiskWrites 0).</summary>
	internal static readonly string[] GuardStateFiles = { "state" };

	/// <summary>Control-port signal lines (tor control-spec): fresh circuits / clear the DNS cache.</summary>
	internal const string NewnymLine = "SIGNAL NEWNYM\r\n", ClearDnsLine = "SIGNAL CLEARDNSCACHE\r\n";

	/// <summary>Persian log line for a stall/trace rotation to the next bridge window.</summary>
	internal static string RotateLog(int pct, int attempt)
		=> $"Tor: پل‌ها گیر کردند (بوت {Math.Max(0, pct)}٪)؛ با دستهٔ پل بعدی دوباره تلاش می‌شود (تلاش {attempt + 1})…";
	/// <summary>Persian log line for the soft E301 recovery (NEWNYM before any restart).</summary>
	internal const string SoftLog = "Tor: داده رد نمی‌کند؛ پیش از راه‌اندازی دوباره، مدار تازه درخواست شد (NEWNYM)…";

	/// <summary>
	/// 0.13.0-test2: سطر لاگ tor که می‌گوید پل (managed proxy / lyrebird) اجرا نشد یا بسته شد — بی‌درنگ خطا، نه ۱۷۵ ثانیه انتظار در «بوت 0٪».
	/// </summary>
	/// tor (transports.c): «Managed proxy at '…' failed at launch.» / «… failed the configuration protocol …». A PT's own relayed log line
	/// («Managed proxy "lyrebird": … failed …») is not a launch failure and is ignored.
	internal static bool PtFailed(string line) =>
		line != null && line.Contains("Managed proxy at '") && (line.Contains("' failed at launch") || line.Contains("' failed the configuration protocol"));

	/// <summary>درصد بوت از سطر لاگ tor («Bootstrapped 45% (...)»)؛ -1 = سطر بوت نیست.</summary>
	internal static int Bootstrap(string line)
	{
		if (line == null) return -1;
		int i = line.IndexOf("Bootstrapped ", StringComparison.Ordinal); if (i < 0) return -1;
		int j = i + 13, k = j; while (k < line.Length && char.IsDigit(line[k])) k++;
		return k > j && k < line.Length && line[k] == '%' && int.TryParse(line.Substring(j, k - j), out int v) && v <= 100 ? v : -1;
	}

	// ───── 0.13.0-test3: control port (stream counter) — tor control-spec.txt ─────
	/// <summary>tor writes the 32-byte auth cookie here (CookieAuthentication 1, default CookieAuthFile).</summary>
	internal static string CookieFile(string dataDir) => Path.Combine(dataDir ?? "", "control_auth_cookie");
	/// <summary>AUTHENTICATE with the cookie as hex; null = not a 32-byte cookie.</summary>
	internal static string AuthLine(byte[] cookie)
	{
		if (cookie == null || cookie.Length != 32) return null;
		var sb = new StringBuilder("AUTHENTICATE ");
		foreach (var b in cookie) sb.Append(b.ToString("X2"));
		return sb.Append("\r\n").ToString();
	}
	/// <summary>A final «250 OK» reply line (AUTHENTICATE / SETEVENTS).</summary>
	internal static bool ReplyOk(string line) => line != null && line.TrimEnd() == "250 OK";
	/// <summary>
	/// An async «650 STREAM &lt;id&gt; SUCCEEDED &lt;circ&gt; &lt;target&gt; …» event of a client stream (a SOCKS connection through this tor).
	/// tor's own directory streams (PURPOSE=DIR_FETCH / DIR_UPLOAD) are not counted; streams without a PURPOSE field are.
	/// </summary>
	internal static bool UserStreamSucceeded(string line)
	{
		if (line == null || !line.StartsWith("650 STREAM ", StringComparison.Ordinal)) return false;
		var w = line.TrimEnd().Split(' ');
		if (w.Length < 6 || w[3] != "SUCCEEDED") return false;
		var purpose = w.FirstOrDefault(x => x.StartsWith("PURPOSE=", StringComparison.Ordinal));
		return purpose == null || !purpose.Substring(8).StartsWith("DIR", StringComparison.Ordinal);
	}
}
