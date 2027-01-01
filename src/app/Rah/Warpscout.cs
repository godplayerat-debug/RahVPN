using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Rah;

/// <summary>
/// 0.12.0-test: WARP MASQUE (HTTP/2) endpoints from **warpscout** (https://github.com/vernette/warpscout, v0.19.0, commit
/// 2ffee8fe30466cd08e3e4a840df8b4252ef9b287, MIT, © 2026 Nikita S.; see licenses/warpscout-LICENSE.txt). Replaces the app's own
/// MASQUE scan (EndpointScan «masque4» / «masque-nat64-&lt;cc&gt;»: TCP connect + one TLS handshake, which never proved that
/// CONNECT-IP works or that data passes). This file is the pure logic (no processes, no network), tested in tools/wstest; the
/// runtime is <see cref="WarpscoutScan"/>.
///
/// warpscout settings used, all from its README / docs/en/masque.md / source at v0.19.0:
///   • <c>register</c> once into our own account file (<c>-a</c>): it enrols a MASQUE device next to the WireGuard one.
///   • <c>scan -p masque-h2</c>: CONNECT-IP over TCP+TLS/HTTP2 — «on a filtering network masque-h2 is the interesting one: it has
///     real address pools, and TCP is filtered less often» (masque.md). Pools: the whole 162.159.198.0/24 and 162.159.199.0/24,
///     each address × the 7 MASQUE ports (443, 500, 1701, 4500, 4443, 8443, 8095).
///   • <c>-P</c> (tun-ping): every endpoint must carry a real request (meta fetch) and a 10-echo in-tunnel burst; endpoints DPI
///     tears down mid-stream («torn») are never «working» — the README's answer to «connects, then passes nothing».
///   • <c>-masque-attempts 3</c> (its default: «endpoints flap, so each is checked at least 3 times»), <c>-t 2</c> (default).
///   • <c>-jt 14</c>: one batch = 2 addresses × 7 ports, warpscout's own find-sni round size (masqueRoundTargets).
///   • <c>-masque-sni</c>: warpscout's own SNI default (consumer-masque.cloudflareclient.com) is what Iran's firewall resets
///     (Aether's --fragment help: «a firewall resets a whole ClientHello whose SNI ends in cloudflareclient.com, as Iran's does»),
///     so the scan starts with aether's own MASQUE SNI <see cref="DefaultSni"/>; when nothing passes, warpscout's documented DPI
///     tool <c>find-sni -p masque-h2</c> (docs/en/masque.md, README «If nothing works» step 4) searches an SNI for this network and
///     the next scan uses it. The tunnel (aether) is always given the SAME SNI the scan proved (<c>--masque-sni</c>).
///   • <c>-json -no-report</c>: machine output (schema/warpscout-v1.schema.json), no report file. («-table-off» from the plan is
///     a .conf option — «Table = off» — and does nothing for a scan, so it is not passed.)
///   • NAT64: warpscout dials any address given with <c>-target</c>; the two MASQUE /24s embedded in each NAT64 /96 prefix
///     (…:a29f:c600/120 and …:a29f:c700/120) are scanned exactly like the IPv4 pools, through the gateway.
/// The tunnel stays on aether (it has --masque --h2 --peer and --masque-sni); warpscout only finds and proves the endpoint.
/// </summary>
internal static class WarpscoutPlan
{
	internal const string Version = "0.19.0", Commit = "2ffee8fe30466cd08e3e4a840df8b4252ef9b287";
	internal const string ZipUrl = "https://github.com/vernette/warpscout/releases/download/v0.19.0/warpscout_0.19.0_windows_amd64.zip";
	internal const string ZipSha256 = "94116bf3a5f1a27e9c042693254b1461c90fb97e699bbc9649a730955343f804";
	internal const string ExeSha256 = "232597a2bb66c687b8a1ed60edf370fdf6cd996e3d932f7af45c71dc61d90703";
	internal const string Exe = "warpscout.exe";

	internal const string Proto = "masque-h2";
	/// <summary>aether's MASQUE SNI default (consts.rs DEFAULT_MASQUE_SNI) — not warpscout's, which Iran resets.</summary>
	internal const string DefaultSni = "www.cloudflare.com";
	/// <summary>warpscout's own default SNI (masque.go masqueDefaultSNI); find-sni prints no -masque-sni when it wins.</summary>
	internal const string WarpscoutDefaultSni = "consumer-masque.cloudflareclient.com";
	internal const int TimeoutSec = 2, Attempts = 3, Jobs = 14;
	/// <summary>A warpscout-proven endpoint (in-tunnel proof passed in the scan) gets a longer drop floor than a
	/// plain scanned peer: MASQUE handshake on Irancell can take well past PeerFallbackSec, and dropping it early
	/// threw away the one endpoint already proven to carry data. max(2x fallback, 12s).</summary>
	internal static int DropFloorSec(int peerFallbackSec) => Math.Max(peerFallbackSec * 2, 12);
	/// <summary>Sampled addresses per /24 in the NAT64 scans: one find-sni-sized round (2 addresses × 7 ports) per gateway.</summary>
	internal const int Nat64Sample = 1;
	/// <summary>The MASQUE /24s embedded in a NAT64 /96 prefix: 162.159.198.0 = a29f:c600, 162.159.199.0 = a29f:c700.</summary>
	internal static readonly string[] Nat64Embedded = { "a29f:c600/120", "a29f:c700/120" };

	/// <summary>
	/// Sampled addresses per /24 (-n) for each «scan time»: warpscout's default 5 (70 endpoints, 5 batches) when unlimited; fewer
	/// batches when the user capped the time (like BPB Quick/Normal). 10 s → 1 (14 endpoints), 20 s → 1, 30 s → 2, unlimited → 5.
	/// </summary>
	internal static int SampleFor(ScanLevel lv) => lv == null ? 2 : lv.TotalSec == 0 ? 5 : lv.TotalSec <= 20 ? 1 : 2;
	/// <summary>Endpoints one scan probes: 2 /24s × n addresses × 7 ports.</summary>
	internal static int Targets(int sample) => 2 * sample * 7;
	/// <summary>A batch: 3 attempts × 2 s for a dead endpoint; meta + 10 echoes (200 ms apart) for a live one.</summary>
	internal const int BatchMs = 8000;
	/// <summary>How long a MASQUE engine waits for this race's warpscout result: registration/start + its batches.</summary>
	internal static int WaitMs(ScanLevel lv) => 5000 + (Targets(SampleFor(lv)) + Jobs - 1) / Jobs * BatchMs + 2000;
	/// <summary>A scan process is killed after this (it may outlive the engine's wait and still fill the cache for next time).</summary>
	internal static int ScanCapMs(ScanLevel lv) => WaitMs(lv) + 30000;
	internal const int RegisterCapMs = 45000, FindSniCapMs = 150000;

	/// <summary>Scan keys warpscout serves (the same keys ScanPlan uses for MASQUE over HTTP/2).</summary>
	internal static bool IsKey(string key) => key != null && (key == "masque4" || key.StartsWith("masque-nat64-"));
	/// <summary>scan-cache key of a method running on a warpscout endpoint (route cut → WarpscoutScan.Forget).</summary>
	internal static string ScanKey(string key) => "warpscout-" + key;
	internal static string KeyOfScanKey(string scanKey) => scanKey != null && scanKey.StartsWith("warpscout-") ? scanKey.Substring("warpscout-".Length) : null;
	/// <summary>
	/// Which warpscout key a method takes (null = none): every aether method whose MASQUE-over-HTTP/2 hop gets a scanned endpoint —
	/// «masque», «masque-nat64-&lt;cc&gt;», «hybrid-masque», «warp-psiphon» (WARP then Psiphon) and «mim» (outer hop). Not: QUIC
	/// (masque-h3, gool), WARP from inside Psiphon (endpoint seen from Psiphon, not from the user's line), WireGuard.
	/// </summary>
	internal static string Key(string name, string args) { var k = ScanPlan.KeyOf(name, args); return IsKey(k) ? k : null; }

	internal static string Q(string path) => "\"" + path + "\"";
	internal static string RegisterArgs(string account) => "register -a " + Q(account);
	/// <param name="targets">null = warpscout's built-in masque-h2 pools; else a -target list (NAT64)</param>
	internal static string ScanArgs(string account, string sni, int sample, string targets = null)
	{
		var sb = new StringBuilder("scan -p " + Proto + " -P -stream-json -no-report -a " + Q(account)); // 0.12.0-scan-window: -stream-json (endpoints as they pass)
		sb.Append(" -masque-sni ").Append(sni).Append(" -masque-attempts ").Append(Attempts).Append(" -t ").Append(TimeoutSec).Append(" -jt ").Append(Jobs);
		if (targets != null) sb.Append(" -target ").Append(targets);
		sb.Append(" -n ").Append(sample);
		return sb.ToString();
	}
	internal static string FindSniArgs(string account) => "find-sni -p " + Proto + " -plain -a " + Q(account);

	/// <summary>-target of one NAT64 gateway: the two MASQUE /24s embedded in its /96 prefix.</summary>
	internal static string Nat64Targets(string prefix) => string.Join(",", Nat64Embedded.Select(e => prefix + e));

	static readonly Regex Domain = new Regex(@"^(?=.{1,253}$)([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}$");
	/// <summary>A name aether's --masque-sni takes (a domain; never an address, never anything that could add a flag).</summary>
	internal static bool ValidSni(string s) => !string.IsNullOrEmpty(s) && Domain.IsMatch(s);

	/// <summary>
	/// find-sni's stdout: the ready command «warpscout.exe scan -proto masque-h2 [-masque-sni X]» (findsni.go sniCommand; printed
	/// only when some SNI got working endpoints). No -masque-sni = warpscout's default won. null = nothing found.
	/// </summary>
	internal static string ParseFindSni(string stdout)
	{
		if (string.IsNullOrEmpty(stdout)) return null;
		var clean = Regex.Replace(stdout, @"\x1b\[[0-9;]*[A-Za-z]", "");
		foreach (var line in clean.Split('\n').Select(l => l.Trim()).Reverse())
		{
			var m = Regex.Match(line, @"\bscan -proto " + Regex.Escape(Proto) + @"(?: -masque-sni (\S+))?$");
			if (!m.Success) continue;
			var sni = m.Groups[1].Success ? m.Groups[1].Value : WarpscoutDefaultSni;
			return ValidSni(sni) ? sni : null;
		}
		return null;
	}

	internal sealed class Ep
	{
		internal string Endpoint; internal double TunPingMs = -1, LossPct = -1; internal string Node; internal bool Torn;
		public override string ToString() => Endpoint + (TunPingMs >= 0 ? $" {TunPingMs.ToString("0", CultureInfo.InvariantCulture)} ms" : "") + (LossPct >= 0 ? $"/{LossPct.ToString("0.#", CultureInfo.InvariantCulture)}%" : "") + (Node != null ? " " + Node : "");
	}
	internal sealed class ScanResult
	{
		internal string Proto; internal int Total, WorkingCount; internal string Best;
		internal List<Ep> Working = new List<Ep>();
		internal int TornCount;
		/// <summary>Endpoints for the engine, best first: «best» first, then the rest of «working» in warpscout's order (torn never).</summary>
		internal List<string> Ranked
		{
			get
			{
				var l = new List<string>();
				if (Best != null && Working.Any(w => w.Endpoint == Best && !w.Torn)) l.Add(Best);
				foreach (var w in Working) if (!w.Torn && !l.Contains(w.Endpoint)) l.Add(w.Endpoint);
				return l;
			}
		}
	}

	// ── 0.12.0-scan-window (field log 2026-12-21, scan time 10 s: warpscout 11–14 s, masque4 117 ms arrived after the pick at 9.5 s) ──
	/// <summary>Proven endpoints that make the scan hand over at once; fewer go over at the window's deadline (≥ 1).</summary>
	internal const int EarlyEndpoints = 3;
	internal static bool EarlyReady(int passed, bool pastDeadline) => passed >= EarlyEndpoints || pastDeadline && passed > 0;
	/// <summary>
	/// One line of <c>scan -stream-json</c> (json.go jsonStreamEmitter): an «endpoint» event = an endpoint that passed its tunnel check
	/// (meta + the -P burst; emitted when its probe ended, «torn» = DPI tore it down mid-burst). null = any other line.
	/// </summary>
	internal static Ep ParseEndpointEvent(string line)
	{
		if (string.IsNullOrWhiteSpace(line) || !line.Contains("\"endpoint\"")) return null;
		try
		{
			if (!(MiniJson.Parse(line.Trim()) is Dictionary<string, object> d) || !(d.TryGetValue("event", out var ev) && ev as string == "endpoint")
				|| !(d.TryGetValue("endpoint", out var eo) && eo is Dictionary<string, object> o)) return null;
			return EpOf(o);
		}
		catch { return null; }
	}
	/// <summary>Early hand-over order: passed (not torn) endpoints by in-tunnel ping (unmeasured last), arrival order on ties.</summary>
	internal static List<string> EarlyRanked(IEnumerable<Ep> passed) =>
		passed.Where(e => e != null && !e.Torn).Select((e, i) => (e, i)).OrderBy(x => x.e.TunPingMs < 0 ? double.MaxValue : x.e.TunPingMs).ThenBy(x => x.i).Select(x => x.e.Endpoint).Distinct().ToList();
	static Ep EpOf(Dictionary<string, object> o)
	{
		var e = new Ep { Endpoint = o.TryGetValue("endpoint", out var ep) ? ep as string : null };
		if (e.Endpoint == null || ScanPlan.Ep.Parse(e.Endpoint) == null) return null;
		if (o.TryGetValue("tun_ping_ms", out var tp) && tp is double tpd) e.TunPingMs = tpd;
		if (o.TryGetValue("loss_pct", out var lp) && lp is double lpd) e.LossPct = lpd;
		e.Node = o.TryGetValue("node", out var nd) ? nd as string : null;
		e.Torn = o.TryGetValue("torn", out var tn) && tn is bool tb && tb;
		return e;
	}

	/// <summary>
	/// scan -json (schema/warpscout-v1.schema.json «result», version 1), or the «done» event of scan -stream-json (its «result» is the
	/// same document). null = neither.
	/// </summary>
	internal static ScanResult ParseScan(string json)
	{
		if (string.IsNullOrWhiteSpace(json)) return null;
		object root = null;
		foreach (var line in json.Split('\n').Reverse()) // 0.12.0-scan-window: -stream-json → the last «done» event
		{
			if (!line.Contains("\"done\"")) continue;
			try { if (MiniJson.Parse(line.Trim()) is Dictionary<string, object> ev && ev.TryGetValue("event", out var en) && en as string == "done" && ev.TryGetValue("result", out var rs)) { root = rs; break; } } catch { }
		}
		if (root == null)
			try { int i = json.IndexOf('{'); if (i < 0) return null; root = MiniJson.Parse(json.Substring(i)); } catch { return null; }
		if (!(root is Dictionary<string, object> d) || !(d.TryGetValue("version", out var v) && v is double ver && ver == 1)) return null;
		var r = new ScanResult
		{
			Proto = d.TryGetValue("proto", out var p) ? p as string : null,
			Total = d.TryGetValue("total", out var t) && t is double td ? (int)td : 0,
			WorkingCount = d.TryGetValue("working_count", out var w) && w is double wd ? (int)wd : 0,
			Best = d.TryGetValue("best", out var b) ? b as string : null,
		};
		if (d.TryGetValue("working", out var wl) && wl is List<object> arr)
			foreach (var o in arr.OfType<Dictionary<string, object>>())
			{
				var e = EpOf(o);
				if (e != null) r.Working.Add(e);
			}
		if (d.TryGetValue("torn", out var tl) && tl is List<object> ta) r.TornCount = ta.Count;
		if (r.Best != null && ScanPlan.Ep.Parse(r.Best) == null) r.Best = null;
		return r;
	}

	/// <summary>
	/// aether args of a method on a warpscout endpoint: ScanPlan.Inject with this endpoint (--peer, NAT64 --peer replaced, mim
	/// --mim-outer) + the SNI the scan proved (--masque-sni). null = this method takes no endpoint (or the SNI is not a domain).
	/// </summary>
	internal static string EngineArgs(string name, string args, string key, string endpoint, string sni)
	{
		var ep = ScanPlan.Ep.Parse(endpoint);
		if (ep == null || !IsKey(key) || !ValidSni(sni) || (args ?? "").Contains("--masque-sni")) return null;
		var picks = new ScanPlan.Picks(); picks.Best[key] = ep;
		var inj = ScanPlan.Inject(name, args, picks);
		return inj == null ? null : inj + " --masque-sni " + sni;
	}
}

/// <summary>Just enough JSON for warpscout's documents (objects, arrays, strings, numbers, true/false/null). net48 has no System.Text.Json.</summary>
internal static class MiniJson
{
	internal static object Parse(string s) { int i = 0; var v = Value(s, ref i); Ws(s, ref i); return v; }
	static void Ws(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
	static object Value(string s, ref int i)
	{
		Ws(s, ref i);
		if (i >= s.Length) throw new FormatException("end");
		char c = s[i];
		if (c == '{')
		{
			var d = new Dictionary<string, object>(); i++; Ws(s, ref i);
			if (s[i] == '}') { i++; return d; }
			while (true)
			{
				Ws(s, ref i); var k = Str(s, ref i); Ws(s, ref i);
				if (s[i++] != ':') throw new FormatException(":");
				d[k] = Value(s, ref i); Ws(s, ref i);
				if (s[i] == ',') { i++; continue; }
				if (s[i] == '}') { i++; return d; }
				throw new FormatException("}");
			}
		}
		if (c == '[')
		{
			var l = new List<object>(); i++; Ws(s, ref i);
			if (s[i] == ']') { i++; return l; }
			while (true)
			{
				l.Add(Value(s, ref i)); Ws(s, ref i);
				if (s[i] == ',') { i++; continue; }
				if (s[i] == ']') { i++; return l; }
				throw new FormatException("]");
			}
		}
		if (c == '"') return Str(s, ref i);
		if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
		if (s.Length - i >= 5 && string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
		if (s.Length - i >= 4 && string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
		int st = i;
		while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
		if (i == st) throw new FormatException("value");
		return double.Parse(s.Substring(st, i - st), NumberStyles.Float, CultureInfo.InvariantCulture);
	}
	static string Str(string s, ref int i)
	{
		if (s[i] != '"') throw new FormatException("\"");
		i++; var sb = new StringBuilder();
		while (s[i] != '"')
		{
			if (s[i] == '\\')
			{
				i++; char e = s[i++];
				switch (e)
				{
					case 'n': sb.Append('\n'); break; case 't': sb.Append('\t'); break; case 'r': sb.Append('\r'); break;
					case 'b': sb.Append('\b'); break; case 'f': sb.Append('\f'); break;
					case 'u': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber)); i += 4; break;
					default: sb.Append(e); break;
				}
			}
			else sb.Append(s[i++]);
		}
		i++; return sb.ToString();
	}
}
