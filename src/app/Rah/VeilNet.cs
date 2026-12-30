using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// Veilora network/disk (VeilPlan is the pure logic). The subscription link captured on the official site
/// (VeilForms) is a secret: DPAPI-protected in id\veilora\veil.bin, never logged, never in methods.txt.
/// Fetching it is a plain GET of the user's own link — direct first (it may ride a system VPN / the current
/// RahVPN connection), and when that fails the caller races the Ghostunnel-style intermediates and fetches
/// through the winner's SOCKS (uplinkPort &gt; 0, hand-rolled HTTPS over SOCKS5 like GhostNet, net48 has no
/// SOCKS proxy). The tunnel itself is always direct: xray dials the Veilora server from the user's network.
/// Quota (subscription-userinfo) and the known server names survive a restart (no secrets in either file).
/// </summary>
internal static class VeilNet
{
	internal static string Dir => Path.Combine(Paths.Root, "id", "veilora");
	static string LinkFile => Path.Combine(Dir, "veil.bin");
	static string QuotaFile => Path.Combine(Dir, "quota.txt");
	static string KnownFile => Path.Combine(Dir, "servers.txt");
	static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RahVPN-veilora-0.13.0");
	static readonly object fileLock = new object();
	static bool? hasLink;
	internal static bool HasSubscription { get { if (hasLink == null) hasLink = LoadLink() != null; return hasLink.Value; } }

	static string LoadLink()
	{
		try { lock (fileLock) return File.Exists(LinkFile) ? Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(LinkFile), Entropy, DataProtectionScope.CurrentUser)) : null; }
		catch { return null; }
	}
	/// <summary>Store a captured subscription link (validated again here); false = not a Veilora subscription URL.</summary>
	internal static bool SaveLink(string url)
	{
		if (!VeilPlan.IsSubscriptionUrl(url)) return false;
		lock (fileLock)
		{
			Directory.CreateDirectory(Dir);
			File.WriteAllBytes(LinkFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(url.Trim()), Entropy, DataProtectionScope.CurrentUser));
		}
		hasLink = true;
		return true;
	}
	internal static void Clear()
	{
		lock (fileLock)
		{
			try { File.Delete(LinkFile); } catch { }
			try { File.Delete(QuotaFile); } catch { }
			try { File.Delete(KnownFile); } catch { }
		}
		hasLink = false; lastQuota = null; lastQuotaInfo = null; quotaLoaded = true; known = null;
	}

	static string lastQuota; static VeilPlan.QuotaInfo lastQuotaInfo; static bool quotaLoaded;
	internal static string LastQuota { get { LoadQuota(); return lastQuota; } }
	static void LoadQuota()
	{
		if (quotaLoaded) return; quotaLoaded = true;
		try
		{
			string t; lock (fileLock) t = File.Exists(QuotaFile) ? File.ReadAllText(QuotaFile) : null;
			var q = VeilPlan.ParseQuotaStore(t);
			if (q != null) { lastQuotaInfo = q; lastQuota ??= VeilPlan.QuotaText(q, DateTimeOffset.UtcNow.ToUnixTimeSeconds()); }
		}
		catch { }
	}
	static void SaveQuota(VeilPlan.QuotaInfo q)
	{
		if (q == null) return;
		lastQuotaInfo = q; quotaLoaded = true;
		lastQuota = VeilPlan.QuotaText(q, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
		try { lock (fileLock) { Directory.CreateDirectory(Dir); File.WriteAllText(QuotaFile, VeilPlan.QuotaStoreText(q, DateTimeOffset.UtcNow.ToUnixTimeSeconds())); } } catch { }
	}

	static List<VeilPlan.Server> known;
	/// <summary>Server names/countries of the last fetched subscription (picker options while disconnected).</summary>
	internal static List<VeilPlan.Server> KnownServers()
	{
		if (known != null) return known;
		try { lock (fileLock) known = File.Exists(KnownFile) ? VeilPlan.ParseKnown(File.ReadAllLines(KnownFile, Encoding.UTF8)) : new List<VeilPlan.Server>(); }
		catch { known = new List<VeilPlan.Server>(); }
		return known;
	}
	static void SaveKnown(List<VeilPlan.Server> servers)
	{
		known = servers;
		try { lock (fileLock) { Directory.CreateDirectory(Dir); File.WriteAllLines(KnownFile, servers.Select(VeilPlan.KnownLine).ToArray(), new UTF8Encoding(false)); } } catch { }
	}

	/// <summary>
	/// One subscription GET (https only, ≤ 3 redirects — a panel may bounce to its CDN; the target is never logged),
	/// direct or through the uplink SOCKS. Returns (status, body, subscription-userinfo header); throws on transport
	/// failure. The request line carries the secret link, so nothing here is ever written to a log.
	/// </summary>
	static async Task<(int St, string Body, string Userinfo)> FetchAsync(string link, int uplinkPort, CancellationToken ct)
	{
		var uri = new Uri(link);
		for (int hop = 0; hop <= 3; hop++)
		{
			if (uri.Scheme != "https") throw new IOException("subscription redirect to non-https");
			using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
			cts.CancelAfter(TimeSpan.FromSeconds(uplinkPort > 0 ? 30 : 20));
			var t = cts.Token;
			var tcp = new TcpClient();
			try
			{
				await GhostNet.DialAsync(tcp, uri.Host, uri.Port, uplinkPort, t);
				using var ssl = new SslStream(tcp.GetStream(), false);
				await ssl.AuthenticateAsClientAsync(uri.Host);
				string req = "GET " + uri.PathAndQuery + " HTTP/1.1\r\nHost: " + uri.Host
					+ "\r\nAccept: text/plain\r\nUser-Agent: RahVPN/" + MainForm.Version + "\r\nConnection: close\r\n\r\n";
				var head = Encoding.ASCII.GetBytes(req);
				await ssl.WriteAsync(head, 0, head.Length, t);
				using var ms = new MemoryStream();
				var rb = new byte[8192]; int n;
				while ((n = await ssl.ReadAsync(rb, 0, rb.Length, t)) > 0)
				{
					ms.Write(rb, 0, n);
					if (ms.Length > 4 * 1024 * 1024) throw new IOException("subscription too large");
				}
				var raw = ms.ToArray();
				int he = IndexOfHeadEnd(raw);
				string headText = he > 0 ? Encoding.ASCII.GetString(raw, 0, he) : "";
				var (st, body) = GhostPlan.ParseHttp(raw); // byte-accurate chunked parsing, shared with Ghostunnel
				if (st >= 300 && st < 400 && VeilPlan.HeaderValue(headText, "Location") is string loc && loc.Length > 0)
				{
					uri = new Uri(uri, loc);
					continue;
				}
				return (st, body, VeilPlan.HeaderValue(headText, "subscription-userinfo"));
			}
			finally { tcp.Dispose(); }
		}
		throw new IOException("subscription redirect loop");
	}
	static int IndexOfHeadEnd(byte[] a)
	{
		for (int i = 0; i + 3 < a.Length; i++)
			if (a[i] == 13 && a[i + 1] == 10 && a[i + 2] == 13 && a[i + 3] == 10) return i;
		return -1;
	}

	/// <summary>Fetch + parse + quota/known-cache update. (servers, null) or (null, E21x code).</summary>
	static async Task<(List<VeilPlan.Server> Servers, string Code)> FetchServersAsync(int uplinkPort, IProgress<string> log, CancellationToken ct)
	{
		string link = LoadLink();
		if (link == null) return (null, VeilPlan.LoginNeeded);
		int st; string body, userinfo;
		try { (st, body, userinfo) = await FetchAsync(link, uplinkPort, ct); }
		catch (Exception e) when (!(e is OperationCanceledException))
		{
			log?.Report("⚠ Veilora: " + Err.Note(VeilPlan.FetchDown, VeilPlan.Text(VeilPlan.FetchDown) + " (" + GhostPlan.ExceptionText(e) + ")"));
			return (null, VeilPlan.FetchDown);
		}
		var quota = VeilPlan.ParseUserinfo(userinfo);
		if (quota != null) SaveQuota(quota);
		if (st != 200)
		{
			string code = VeilPlan.StatusError(st);
			log?.Report("⚠ Veilora: " + Err.Note(code, VeilPlan.Text(code) + " (HTTP " + st + ")"));
			return (null, code);
		}
		var servers = VeilPlan.ParseServers(body);
		if (servers.Count == 0)
		{
			log?.Report("⚠ Veilora: " + Err.Note(VeilPlan.NoServer, VeilPlan.Text(VeilPlan.NoServer)));
			return (null, VeilPlan.NoServer);
		}
		SaveKnown(servers);
		if (VeilPlan.QuotaGone(quota, DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
		{
			log?.Report("⚠ Veilora: " + Err.Note(VeilPlan.Quota, VeilPlan.Text(VeilPlan.Quota) + (LastQuota != null ? " — " + LastQuota : "")));
			return (null, VeilPlan.Quota);
		}
		return (servers, null);
	}

	/// <summary>Quota refresh for the settings row (direct fetch; also refreshes the known server list).</summary>
	internal static async Task<string> QuotaAsync(CancellationToken ct)
	{
		var (servers, code) = await FetchServersAsync(0, null, ct);
		if (servers == null && code != VeilPlan.Quota) return null;
		return LastQuota;
	}

	/// <summary>
	/// Build the Veilora xray config: fetch the subscription (through uplinkPort when &gt; 0), rank by the saved
	/// pick + CDN toggle, balancer config (VeilPlan.XrayConfig). (cfg, title, null, peerExcludes) or (null, null, E21x, null).
	/// </summary>
	internal static async Task<(string Cfg, string Title, string Code, string[] PeerExcludes)> ConnectAsync(int uplinkPort, IProgress<string> log, CancellationToken ct, int port = VeilPlan.Port)
	{
		log?.Report(uplinkPort > 0 ? "Veilora: دریافت اشتراک از داخل واسط…" : "Veilora: دریافت اشتراک…");
		var (servers, code) = await FetchServersAsync(uplinkPort, log, ct);
		if (servers == null) return (null, null, code, null);
		var ranked = VeilPlan.Ranked(servers, Methods.VeilPick, Methods.VeilCdn);
		var cfg = VeilPlan.XrayConfig(ranked, port);
		if (cfg == null) return (null, null, VeilPlan.NoServer, null);
		var top = ranked[0];
		int cdnCount = servers.Count(s => s.IsCdn);
		log?.Report($"Veilora: {servers.Count} سرور در اشتراک ({cdnCount} CDN)؛ انتخاب: {top.Name} ({(top.Cc.Length == 2 ? top.Cc : "??")})"
			+ (top.IsCdn ? " • CDN" : "") + (top.XhttpReality ? " • VLESS+XHTTP+Reality" : "")
			+ (Methods.VeilCdn && cdnCount == 0 ? "؛ سرور CDN در اشتراک نیست، حالت CDN اثری ندارد" : "")
			+ (LastQuota != null ? "؛ " + LastQuota : ""));
		string title = "Veilora " + top.Name + (top.Cc.Length == 2 ? " (" + top.Cc + ")" : "") + (top.IsCdn ? " • CDN" : "");
		return (cfg, title, null, VeilPlan.PeerExcludes(ranked));
	}
}
