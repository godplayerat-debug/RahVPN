using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Rah;

/// <summary>
/// 0.12.0-test: WARP WireGuard endpoint discovery ported from BPB-Warp-Scanner
/// (https://github.com/bia-pain-bache/BPB-Warp-Scanner, v1.1.1, commit e03a4d6, GPL-3.0, © bia-pain-bache; see
/// licenses/BPB-Warp-Scanner-LICENSE.txt). This file is the pure logic (no network), tested in tools/bpbtest; the runtime is
/// <see cref="BpbWarpScan"/>. Faithful to BPB's main.go / network.go / core.go / warp.go:
///   • a NEW WARP registration per scan (api.cloudflareclient.com/v0a4005/reg, curve25519 key, reserved = client_id bytes);
///   • endpoints = random IP from BPB's 14 Cloudflare /24s × random port from BPB's 54 ports (IPv4; BPB's IPv6 /48s kept);
///   • ONE Xray-core process: an HTTP inbound per endpoint → a WireGuard outbound (mtu 1280, keepAlive 5) dialed through a
///     freedom «udp-noise» outbound — BPB's answer to «Warp is totally blocked on my ISP» (Iran): 5 × noise type rand,
///     packet 50-100 bytes, delay 1-5 ms (the BPB Panel default v2ray noise, which the BPB README says to use);
///   • REAL delay test: HEAD http://www.gstatic.com/generate_204 through each endpoint's inbound (2 s timeout), endpoints started
///     100 ms apart, retries 200 ms apart; retries per endpoint 3 / 5 / 7 from BPB's network-quality test (100 × HEAD
///     http://www.google.com/generate_204, 5 at once: median ≥ 200 ms or loss ≥ 10 % or jitter ≥ 10 ms → 7; ≥ 100 / 5 % / 5 → 5);
///   • result = endpoints with ≥ 1 success, sorted by average latency of successes (loss reported), exactly like BPB.
/// Deviation (documented): BPB's network test has no overall cap; here it stops at <see cref="NetTestCapMs"/> and counts the
/// unfinished requests as lost (a line that slow is «poor» in BPB's own rule anyway).
/// </summary>
internal static class BpbWarp
{
	// ── BPB main.go generateEndpoints() ──
	internal static readonly int[] Ports = {
		500, 854, 859, 864, 878, 880, 890, 891, 894, 903,
		908, 928, 934, 939, 942, 943, 945, 946, 955, 968,
		987, 988, 1002, 1010, 1014, 1018, 1070, 1074, 1180, 1387,
		1701, 1843, 2371, 2408, 2506, 3138, 3476, 3581, 3854, 4177,
		4198, 4233, 4500, 5279, 5956, 7103, 7152, 7156, 7281, 7559, 8319, 8742, 8854, 8886 };
	internal static readonly string[] V4Prefixes = {
		"188.114.96.", "188.114.97.", "188.114.98.", "188.114.99.",
		"162.159.192.", "162.159.193.", "162.159.195.", "8.34.146.",
		"8.39.214.", "8.39.204.", "8.6.112.", "8.35.211.", "8.39.125.",
		"8.47.69." };
	internal static readonly string[] V6Prefixes = { "2606:4700:d0::", "2606:4700:d1::" };

	// ── BPB main.go scanConfig defaults + the «Warp is totally blocked on my ISP» choice (UseNoise = true, default noise) ──
	internal const string NoiseType = "rand", NoisePacket = "50-100", NoiseDelay = "1-5";
	internal static int NoiseCount => Math.Min(5, StabilityPlan.Obf(StabilityPlan.CurrentObf).NoiseCount);
	internal const int RetriesGood = 3, RetriesModerate = 5, RetriesPoor = 7;
	internal const int RetryStaggerMs = 200, EndpointStaggerMs = 100;
	internal const int ProbeTimeoutMs = 2000;
	internal const string ProbeHost = "www.gstatic.com", ProbePath = "/generate_204";
	// ── BPB network.go checkNetworkStats() ──
	internal const string NetTestHost = "www.google.com", NetTestPath = "/generate_204";
	internal const int NetTestCount = 100, NetTestConcurrency = 5, NetTestTimeoutMs = 5000;
	internal const int GoodLatencyMs = 50, ModerateLatencyMs = 100, PoorLatencyMs = 200;
	internal const double AcceptableLoss = 5.0, HighLoss = 10.0, ModerateJitterMs = 5.0, HighJitterMs = 10.0;
	/// <summary>Our cap on BPB's network test (see class remarks).</summary>
	internal const int NetTestCapMs = 4000;
	// ── BPB core.go buildWgOutbound() ──
	internal const int Mtu = 1280;
	internal static int KeepAlive => StabilityPlan.EngineFixedSeconds(StabilityPlan.CurrentKeepaliveOn, StabilityPlan.CurrentKeepaliveFrom, StabilityPlan.CurrentKeepaliveTo);
	internal const string V4Address = "172.16.0.2/32";
	// ── BPB warp.go ──
	internal const string RegUrl = "https://api.cloudflareclient.com/v0a4005/reg", RegUserAgent = "insomnia/8.6.1";
	/// <summary>BPB scan modes: Quick 100, Normal 1000, Deep 10000.</summary>
	internal const int Quick = 100, Normal = 1000, Deep = 10000;

	/// <summary>
	/// Endpoints per scan for our «scan time» setting (ScanLevel). BPB's own default is Quick (100); with BPB's 100 ms stagger
	/// 100 endpoints take ~10 s + retries, which fits the 30 s budget. 10 s / 20 s budgets scan fewer; «unlimited» = BPB Normal.
	/// </summary>
	internal static int CountFor(ScanLevel lv) => lv == null ? Quick : lv.TotalSec == 0 ? Normal : lv.TotalSec <= 10 ? 40 : lv.TotalSec <= 20 ? 70 : Quick;

	/// <summary>BPB generateEndpoints(): unique «ip:port», IPv4 first (half each in dual mode).</summary>
	internal static List<string> Generate(int count, bool v4, bool v6, Random rnd)
	{
		var l = new List<string>(); var seen = new HashSet<string>();
		int c4 = 0, c6 = 0;
		if (v4 && v6) { c4 = count / 2; c6 = count - c4; } else if (v4) c4 = count; else if (v6) c6 = count;
		while (l.Count < c4)
		{
			var e = V4Prefixes[rnd.Next(V4Prefixes.Length)] + rnd.Next(256) + ":" + Ports[rnd.Next(Ports.Length)];
			if (seen.Add(e)) l.Add(e);
		}
		while (l.Count < c4 + c6)
		{
			var e = "[" + V6Prefixes[rnd.Next(V6Prefixes.Length)] + string.Format(CultureInfo.InvariantCulture, "{0:x}:{1:x}:{2:x}:{3:x}", rnd.Next(65536), rnd.Next(65536), rnd.Next(65536), rnd.Next(65536))
				+ "]:" + Ports[rnd.Next(Ports.Length)];
			if (seen.Add(e)) l.Add(e);
		}
		return l;
	}

	/// <summary>
	/// 0.12.0-test (WireGuard over NAT64 on BPB): BPB's IPv4 endpoint space (same 14 /24s × 54 ports, same generator) with each IPv4
	/// embedded in one NAT64 gateway's /96 (RFC 6052, ScanPlan.Embed) → «[prefix::a.b.c.d]:port». The NAT64 gateway translates to the
	/// Cloudflare IPv4 endpoint, so what BPB measures (real delay through WireGuard + noise) is measured over that gateway.
	/// </summary>
	internal static List<string> GenerateNat64(string prefix, int count, Random rnd) =>
		Generate(count, true, false, rnd).Select(e =>
		{
			int c = e.LastIndexOf(':');
			return "[" + ScanPlan.Embed(prefix, IPAddress.Parse(e.Substring(0, c))) + "]:" + e.Substring(c + 1);
		}).ToList();

	/// <summary>Network quality as BPB computes it (median of successes, loss %, «jitter» = mean gap of the SORTED latencies).</summary>
	internal sealed class NetStats { internal long Median; internal double Loss, Jitter; internal int Ok, Total; internal int Retries; internal string Verdict; }

	/// <param name="latencies">one entry per request: ms, or -1 for a failure</param>
	internal static NetStats Network(IList<long> latencies)
	{
		var s = new NetStats { Total = latencies.Count, Retries = RetriesGood, Verdict = "fallback" };
		var ok = latencies.Where(x => x >= 0).OrderBy(x => x).ToList();
		s.Ok = ok.Count;
		if (ok.Count == 0) return s; // BPB: «Fallback to default scan settings»
		s.Median = ok[ok.Count / 2];
		s.Loss = (double)(s.Total - ok.Count) / s.Total * 100;
		if (ok.Count > 1)
		{
			long tj = 0; for (int i = 0; i < ok.Count - 1; i++) tj += Math.Abs(ok[i + 1] - ok[i]);
			s.Jitter = (double)tj / (ok.Count - 1);
		}
		bool j = ok.Count > 1;
		if (s.Median >= PoorLatencyMs || s.Loss >= HighLoss || (j && s.Jitter >= HighJitterMs)) { s.Retries = RetriesPoor; s.Verdict = "slow/unstable"; }
		else if (s.Median >= ModerateLatencyMs || s.Loss >= AcceptableLoss || (j && s.Jitter >= ModerateJitterMs)) { s.Retries = RetriesModerate; s.Verdict = "moderate"; }
		else s.Verdict = "good";
		return s;
	}

	/// <summary>A WARP registration (BPB WarpParams).</summary>
	internal sealed class Account
	{
		internal string PrivateKey, PeerPublicKey, V6, ClientId;
		internal int[] Reserved => string.IsNullOrEmpty(ClientId) ? new[] { 0, 0, 0 } : Convert.FromBase64String(ClientId).Select(b => (int)b).ToArray();
		internal bool Valid => !string.IsNullOrEmpty(PrivateKey) && !string.IsNullOrEmpty(PeerPublicKey) && !string.IsNullOrEmpty(V6);
		internal string Save() => string.Join("\n", "private_key=" + PrivateKey, "peer_public_key=" + PeerPublicKey, "v6=" + V6, "client_id=" + ClientId);
		internal static Account Load(string text)
		{
			if (string.IsNullOrEmpty(text)) return null;
			var d = text.Split('\n').Select(l => l.Trim()).Where(l => l.Contains("=")).ToDictionary(l => l.Substring(0, l.IndexOf('=')), l => l.Substring(l.IndexOf('=') + 1));
			string G(string k) => d.TryGetValue(k, out var v) ? v : null;
			var a = new Account { PrivateKey = G("private_key"), PeerPublicKey = G("peer_public_key"), V6 = G("v6"), ClientId = G("client_id") };
			return a.Valid ? a : null;
		}
	}

	/// <summary>BPB fetchWarpConfig() body (key = our public key; tos = now).</summary>
	internal static string RegBody(string publicKey, DateTime utc) =>
		"{\"install_id\":\"\",\"fcm_token\":\"\",\"tos\":\"" + utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)
		+ "\",\"type\":\"Android\",\"model\":\"PC\",\"locale\":\"en_US\",\"warp_enabled\":true,\"key\":\"" + publicKey + "\"}";

	/// <summary>BPB extractWarpParams(): config.client_id, config.peers[0].public_key, config.interface.addresses.v6 (+ "/128" when used).</summary>
	internal static Account ParseReg(string json, string privateKey)
	{
		if (string.IsNullOrEmpty(json)) return null;
		var cid = Regex.Match(json, "\"config\"\\s*:\\s*\\{.*?\"client_id\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.Singleline);
		var peer = Regex.Match(json, "\"peers\"\\s*:\\s*\\[\\s*\\{[^\\[]*?\"public_key\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Singleline);
		var v6 = Regex.Match(json, "\"interface\"\\s*:\\s*\\{\\s*\"addresses\"\\s*:\\s*\\{[^}]*?\"v6\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Singleline);
		var a = new Account { PrivateKey = privateKey, ClientId = cid.Success ? cid.Groups[1].Value : "", PeerPublicKey = peer.Success ? peer.Groups[1].Value : null, V6 = v6.Success ? v6.Groups[1].Value : null };
		return a.Valid ? a : null;
	}

	static string J(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
	static string Noises() => "[" + string.Join(",", Enumerable.Repeat("{\"type\":" + J(NoiseType) + ",\"packet\":" + J(NoisePacket) + ",\"delay\":" + J(NoiseDelay) + "}", NoiseCount)) + "]";
	internal const string NoiseTag = "udp-noise";

	static string WgOutbound(string tag, string endpoint, Account a, bool noise, bool forEngine) =>
		"{\"protocol\":\"wireguard\",\"tag\":" + J(tag) + ",\"settings\":{\"address\":[" + J(V4Address) + "," + J(a.V6 + "/128") + "],\"mtu\":" + Mtu
		+ ",\"noKernelTun\":true,\"peers\":[{\"endpoint\":" + J(endpoint) + ",\"keepAlive\":" + KeepAlive + ",\"publicKey\":" + J(a.PeerPublicKey) + "}]"
		+ ",\"reserved\":[" + string.Join(",", a.Reserved) + "],\"secretKey\":" + J(a.PrivateKey) + (forEngine ? ",\"domainStrategy\":\"ForceIPv4v6\"" : "") + "}"
		+ (noise ? ",\"streamSettings\":{\"sockopt\":{\"dialerProxy\":\"" + NoiseTag + "\"}}" : "") + "}";

	/// <summary>
	/// BPB core.go buildConfig(): one Xray config for the whole scan. Inbound i = HTTP on 127.0.0.1:(basePort+i) → outbound
	/// proxy-(i+1) = WireGuard to endpoint i through «udp-noise». DNS 8.8.8.8 direct (BPB). Logs: warnings only, no access log.
	/// </summary>
	internal static string ScanConfig(IList<string> endpoints, Account a, bool noise, int basePort, bool v4Only = true)
	{
		var sb = new StringBuilder();
		sb.Append("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"}," + "\"policy\":{\"levels\":{\"0\":{\"handshake\":8,\"connIdle\":600,\"uplinkOnly\":2,\"downlinkOnly\":5,\"bufferSize\":512}}}," + "\"dns\":{\"servers\":[\"8.8.8.8\"],\"tag\":\"dns\",\"queryStrategy\":")
		  .Append(J(v4Only ? "UseIPv4" : "UseIP")).Append("},\"inbounds\":[");
		sb.Append(string.Join(",", endpoints.Select((e, i) => "{\"protocol\":\"http\",\"listen\":\"127.0.0.1\",\"port\":" + (basePort + i) + ",\"tag\":\"http-in-" + (i + 1) + "\"}")));
		sb.Append("],\"outbounds\":[{\"protocol\":\"freedom\",\"settings\":{},\"tag\":\"direct\"}");
		if (noise) sb.Append(",{\"protocol\":\"freedom\",\"settings\":{\"noises\":").Append(Noises()).Append("},\"tag\":\"" + NoiseTag + "\"}");
		for (int i = 0; i < endpoints.Count; i++) sb.Append(",").Append(WgOutbound("proxy-" + (i + 1), endpoints[i], a, noise, false));
		sb.Append("],\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[{\"type\":\"field\",\"inboundTag\":[\"dns\"],\"outboundTag\":\"direct\"}");
		for (int i = 0; i < endpoints.Count; i++) sb.Append(",{\"type\":\"field\",\"inboundTag\":[\"http-in-" + (i + 1) + "\"],\"outboundTag\":\"proxy-" + (i + 1) + "\"}");
		sb.Append("]}}");
		return sb.ToString();
	}

	/// <summary>Best-ping probe of the engine balancer (BPB Panel «Warp Best Ping», default interval 30 s).</summary>
	internal const string BestPingInterval = "60s"; // speed S1: observatory 60 s like Free/Veil
	/// <summary>How many scanned endpoints the connection engine gets (BPB Panel: several endpoints + «Best Ping» balancer).</summary>
	internal const int EngineEndpoints = 3;

	/// <summary>
	/// The connection engine (what BPB Panel's «Warp Pro» Xray config does with the scanned endpoints): SOCKS on 127.0.0.1:port
	/// → leastPing balancer over WireGuard outbounds to the best endpoints, each through the same udp-noise; DNS 1.1.1.1 (BPB Panel
	/// warpRemoteDNS default) over the tunnel.
	/// </summary>
	internal static string EngineConfig(IList<string> endpoints, Account a, int socksPort, bool noise = true)
	{
		var eps = endpoints.Take(EngineEndpoints).ToList();
		var sb = new StringBuilder();
		sb.Append("{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"}," + "\"policy\":{\"levels\":{\"0\":{\"handshake\":8,\"connIdle\":600,\"uplinkOnly\":2,\"downlinkOnly\":5,\"bufferSize\":512}}}," + "\"dns\":{\"servers\":[\"1.1.1.1\"],\"queryStrategy\":\"UseIP\"},");
		sb.Append("\"inbounds\":[{\"protocol\":\"socks\",\"listen\":\"127.0.0.1\",\"port\":" + socksPort + ",\"settings\":{\"udp\":true},\"tag\":\"socks-in\"}],");
		sb.Append("\"outbounds\":[").Append(string.Join(",", eps.Select((e, i) => WgOutbound("proxy-" + (i + 1), e, a, noise, true))));
		if (noise) sb.Append(",{\"protocol\":\"freedom\",\"settings\":{\"noises\":").Append(Noises()).Append("},\"tag\":\"" + NoiseTag + "\"}");
		sb.Append("],\"routing\":{\"domainStrategy\":\"AsIs\",\"rules\":[{\"type\":\"field\",\"inboundTag\":[\"socks-in\"],\"balancerTag\":\"best\"}],");
		sb.Append("\"balancers\":[{\"tag\":\"best\",\"selector\":[\"proxy-\"],\"strategy\":{\"type\":\"leastPing\"},\"fallbackTag\":\"proxy-1\"}]},");
		sb.Append("\"observatory\":{\"subjectSelector\":[\"proxy-\"],\"probeUrl\":\"https://www.gstatic.com/generate_204\",\"probeInterval\":\"" + BestPingInterval + "\",\"enableConcurrency\":true}}");
		return sb.ToString();
	}

	internal sealed class Result { internal string Endpoint; internal double Loss; internal long Latency; }

	/// <summary>BPB scanEndpoints() per endpoint: average of successful latencies and loss; null if all failed.</summary>
	internal static Result Score(string endpoint, IList<long> tries)
	{
		var ok = tries.Where(x => x >= 0).ToList();
		if (ok.Count == 0) return null;
		return new Result { Endpoint = endpoint, Latency = ok.Sum() / ok.Count, Loss = (double)(tries.Count - ok.Count) / tries.Count * 100 };
	}

	/// <summary>BPB main(): sort.Slice by Latency only (loss is shown, not ranked).</summary>
	internal static List<Result> Rank(IEnumerable<Result> rs) => rs.Where(r => r != null).OrderBy(r => r.Latency * (1 + r.Loss / 100.0) + r.Loss * 4).ToList();

	/// <summary>Start offset (ms) of retry t of endpoint i, as BPB schedules them.</summary>
	internal static int StartMs(int endpointIndex, int retry) => endpointIndex * EndpointStaggerMs + retry * RetryStaggerMs;

	// ── 0.12.0-scan-window (field log 2026-12-21, scan time 10 s: BPB scans took 11–14 s, the pick is at 9.5 s) ──
	/// <summary>A try that has not finished yet (partial snapshots skip it; a finished failure is -1).</summary>
	internal const long Pending = long.MinValue;
	/// <summary>Endpoints answered before the scan hands them to the engine (the engine's best-ping balancer takes 3).</summary>
	internal const int EarlyEndpoints = EngineEndpoints;
	/// <summary>Fewest endpoints / tries a fitted scan keeps (BPB's network rule picks 3/5/7; a short window may go down to 2).</summary>
	internal const int MinFitCount = 8, MinFitRetries = 2;
	/// <summary>Assumed xray start-up inside the window (readiness is polled; typically 0.2–0.6 s).</summary>
	internal const int XrayStartMs = 500;
	/// <summary>Network-test cap inside a scan window: a quarter of it, 1–4 s (unlimited: <see cref="NetTestCapMs"/>).</summary>
	internal static int NetCapFor(int? windowMs) => windowMs == null ? NetTestCapMs : Math.Max(1000, Math.Min(NetTestCapMs, windowMs.Value / 4));
	/// <summary>Registration timeout inside a scan window: 35 % of it, 1.5–5 s (a slow API → last registration, as before).</summary>
	internal static int RegTimeoutFor(int? windowMs) => windowMs == null ? 5000 : Math.Max(1500, Math.Min(5000, windowMs.Value * 35 / 100));
	/// <summary>
	/// Endpoints and tries that finish on BPB's own schedule (endpoint i at i×100 ms, retry t at +t×200 ms, 2 s timeout) within probeMs:
	/// the count shrinks first, then the tries (never below <see cref="MinFitRetries"/>); never below <see cref="MinFitCount"/> endpoints
	/// (the deadline hands over what answered by then anyway). probeMs null = no window (BPB's count and tries unchanged).
	/// </summary>
	internal static (int Count, int Retries) Fit(int count, int retries, int? probeMs)
	{
		if (probeMs == null) return (count, retries);
		int Max(int r) => (probeMs.Value - ProbeTimeoutMs - (r - 1) * RetryStaggerMs) / EndpointStaggerMs + 1;
		int rr = retries, c = Max(rr);
		while (c < MinFitCount && rr > MinFitRetries) { rr--; c = Max(rr); }
		c = Math.Min(count, c);
		return (Math.Max(Math.Min(MinFitCount, count), c), rr);
	}
	/// <summary>Hand the endpoints to the engine now? <see cref="EarlyEndpoints"/> answered, or the window's deadline passed with one.</summary>
	internal static bool EarlyReady(int answered, bool pastDeadline) => answered >= EarlyEndpoints || pastDeadline && answered > 0;
	/// <summary>Ranking of the tries finished so far (<see cref="Pending"/> skipped): endpoints with ≥ 1 success by average latency.</summary>
	internal static List<Result> Partial(IList<string> eps, IList<long[]> tries) =>
		Rank(eps.Select((e, i) => Score(e, tries[i].Where(x => x != Pending).ToList())));

	/// <summary>Is the HTTP status line a 204 (BPB accepts only StatusNoContent)?</summary>
	internal static bool Is204(string statusLine) => statusLine != null && Regex.IsMatch(statusLine, @"^HTTP/1\.[01] 204\b");

	/// <summary>The request BPB's Go client sends to an HTTP proxy for an http:// URL (absolute-form HEAD).</summary>
	internal static byte[] ProxyHead(string host, string path) =>
		Encoding.ASCII.GetBytes("HEAD http://" + host + path + " HTTP/1.1\r\nHost: " + host + "\r\nUser-Agent: Go-http-client/1.1\r\nConnection: close\r\n\r\n");
}

/// <summary>0.12.0-test: which methods connect on BPB-Warp-Scanner endpoints (pure; tools/bpbtest).</summary>
internal static class BpbPlan
{
	/// <summary>scan-cache key of a method running on BPB endpoints (route cut → BpbWarpScan.Forget, not ScanPlan.Forget).</summary>
	internal const string ScanKey = "bpb-wg4";
	/// <summary>
	/// Plain WireGuard to Cloudflare over the user's own line: «wg» (Auto and manual WireGuard, route auto/direct) and Hybrid's
	/// «hybrid-wg». Not: NAT64 (its own BPB scan inside each gateway's /96: <see cref="Nat64Cc"/>), WARP+Psiphon (UDP cannot ride Psiphon; aether chains it), gool-classic
	/// (WARP-in-WARP stays aether; it gets the BPB best as --wiw-outer), MASQUE.
	/// </summary>
	internal static bool Eligible(string name, string args) => (name == "wg" || name == "hybrid-wg") && (args ?? "").Trim() == "--wg";
	/// <summary>How long a WireGuard engine waits for the BPB scan: BPB's own schedule for that many endpoints + registration,
	/// network test, xray start and the last 7 tries.</summary>
	internal static int WaitMs(ScanLevel lv) => BpbWarp.CountFor(lv) * BpbWarp.EndpointStaggerMs + 15000;

	// ── 0.12.0-test: WireGuard over NAT64 on BPB endpoints (endpoints embedded in each gateway's /96; one cache per network + gateway) ──
	static readonly Regex Nat64Name = new Regex(@"^(?:hybrid-)?wg-nat64-([a-z0-9]+)$");
	/// <summary>
	/// Gateway (country code) of a WireGuard-over-NAT64 method that connects on BPB endpoints: «wg-nat64-&lt;cc&gt;» (Auto, Non-Iranian
	/// exit, manual WireGuard «on NAT64», MASQUE-on-NAT64's WireGuard fallback) and Hybrid's «hybrid-wg-nat64-&lt;cc&gt;», all plain
	/// «--wg --peer [gateway]:port». Null for anything else (MASQUE over NAT64 is warpscout's; WARP+Psiphon is aether's).
	/// </summary>
	internal static string Nat64Cc(string name, string args)
	{
		var m = Nat64Name.Match(name ?? "");
		var a = (args ?? "").Trim();
		return m.Success && a.StartsWith("--wg --peer [") && !a.Contains("--psiphon") && !a.Contains("--masque") ? m.Groups[1].Value : null;
	}
	internal const string Nat64ScanKeyPrefix = "bpb-wg-nat64-";
	/// <summary>scan-cache key of a NAT64 method on BPB endpoints (route cut → BpbWarpScan.Forget(uplink, cc)).</summary>
	internal static string Nat64ScanKey(string cc) => Nat64ScanKeyPrefix + cc;
	internal static string Nat64CcOfScanKey(string scanKey) => scanKey != null && scanKey.StartsWith(Nat64ScanKeyPrefix) && scanKey.Length > Nat64ScanKeyPrefix.Length ? scanKey.Substring(Nat64ScanKeyPrefix.Length) : null;
	/// <summary>
	/// Endpoints per NAT64 gateway: BPB's count for this scan time shared between the gateways (one xray, BPB's 100 ms stagger over all
	/// of them, so the NAT64 scan takes as long as the plain one), at least 5 per gateway.
	/// </summary>
	internal static int Nat64Count(ScanLevel lv, int gateways) => Math.Max(5, BpbWarp.CountFor(lv) / Math.Max(1, gateways));
	/// <summary>How long a NAT64 WireGuard engine waits for its BPB scan (all gateways' endpoints on BPB's schedule + the same margin).</summary>
	internal static int Nat64WaitMs(ScanLevel lv, int gateways) => Nat64Count(lv, gateways) * Math.Max(1, gateways) * BpbWarp.EndpointStaggerMs + 15000;
	/// <summary>Round-robin order over the gateways (each gateway gets early slots in BPB's stagger), tagged with the gateway.</summary>
	internal static List<(string Cc, string Endpoint)> Interleave(IList<(string Cc, List<string> Eps)> groups)
	{
		var l = new List<(string, string)>();
		int max = groups.Count == 0 ? 0 : groups.Max(g => g.Eps.Count);
		for (int i = 0; i < max; i++) foreach (var g in groups) if (i < g.Eps.Count) l.Add((g.Cc, g.Eps[i]));
		return l;
	}
}
