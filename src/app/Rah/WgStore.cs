using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// Batch 2 (Android WgStore.kt parity): storage of the Windscribe / Proton VPN WireGuard configs (pure parsing, ranking and xray shapes
/// live in WgConfig). Configs contain private keys, so the raw texts are kept DPAPI-protected (CurrentUser) in
/// %LOCALAPPDATA%\RahVPN\id\wg\&lt;source&gt;.bin, one blob per source (WgConfig.EncodeImports, the same format as Android). Only configs that
/// WgConfig.Parse accepts are stored; Add returns how many usable configs are now stored so the UI can say when an import gave none.
/// No password is ever collected or stored: the official-site sign-in happens inside the provider's own page (WgSiteForm), whose cookies
/// stay in its WebView2 profile under id\wg\web-&lt;source&gt;.
/// </summary>
internal static class WgStore
{
	internal static string Dir => Path.Combine(Paths.Root, "id", "wg");
	static string FileOf(WgConfig.Source s) => Path.Combine(Dir, s.Id + ".bin");
	/// <summary>WebView2 profile (cookies of the user's own sign-in on the official site) of one source.</summary>
	internal static string WebDir(WgConfig.Source s) => Path.Combine(Dir, "web-" + s.Id);
	static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RahVPN-wg-0.13.0");
	static readonly object fileLock = new object();
	internal static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

	// small cache: the connect gate asks for the count on every settings refresh
	static readonly Dictionary<string, (DateTime At, long Len, List<WgConfig.Import> Imports)> cache = new();

	internal static string LastStoreError; // debug P1: corrupt/unreadable store is not "no configs"
	internal static List<WgConfig.Import> LoadImports(WgConfig.Source s)
	{
		try
		{
			lock (fileLock)
			{
				var f = new FileInfo(FileOf(s));
				if (!f.Exists) { cache.Remove(s.Id); LastStoreError = null; return new List<WgConfig.Import>(); }
				if (cache.TryGetValue(s.Id, out var c) && c.At == f.LastWriteTimeUtc && c.Len == f.Length) return c.Imports.ToList();
				var l = WgConfig.DecodeImports(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(f.FullName), Entropy, DataProtectionScope.CurrentUser)));
				// debug 5b: SaveImports deletes the file when empty, so an existing file decoding to zero is corrupt, not absent
				if (l.Count == 0) { cache.Remove(s.Id); LastStoreError = s.Id + ": corrupt"; return new List<WgConfig.Import>(); }
				LastStoreError = null;
				f.Refresh(); cache[s.Id] = (f.LastWriteTimeUtc, f.Length, l);
				return l.ToList();
			}
		}
		catch (Exception e) { LastStoreError = s.Id + ": " + e.GetType().Name; return new List<WgConfig.Import>(); } // debug P1: caller must not overwrite on error
	}

	static void SaveImports(WgConfig.Source s, List<WgConfig.Import> imports)
	{
		lock (fileLock)
		{
			cache.Remove(s.Id);
			if (imports.Count == 0) { try { File.Delete(FileOf(s)); } catch { } return; }
			Directory.CreateDirectory(Dir);
			File.WriteAllBytes(FileOf(s), ProtectedData.Protect(Encoding.UTF8.GetBytes(WgConfig.EncodeImports(imports)), Entropy, DataProtectionScope.CurrentUser));
		}
	}

	// ───── OpenVPN config store (same DPAPI blob format, separate file per source) ─────
	static string OvpnFileOf(WgConfig.Source s) => Path.Combine(Dir, s.Id + "-ovpn.bin");
	internal static List<WgConfig.Import> LoadOvpnImports(WgConfig.Source s)
	{
		try
		{
			lock (fileLock)
			{
				if (!File.Exists(OvpnFileOf(s))) return new List<WgConfig.Import>();
				return WgConfig.DecodeImports(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(OvpnFileOf(s)), Entropy, DataProtectionScope.CurrentUser)));
			}
		}
		catch { return new List<WgConfig.Import>(); }
	}
	/// <summary>Store one OpenVPN download (multi-download: same remote replaces, others accumulate). Returns total stored, -1 = not a usable .ovpn.</summary>
	internal static int AddOvpn(WgConfig.Source s, WgConfig.Import imp)
	{
		var parsed = WgConfig.ParseOvpn(imp.Text, imp.Name);
		if (parsed == null) return -1;
		lock (fileLock)
		{
			var list = LoadOvpnImports(s).Where(i => WgConfig.ParseOvpn(i.Text, i.Name)?.Id != parsed.Id).ToList();
			list.Add(imp);
			Directory.CreateDirectory(Dir);
			File.WriteAllBytes(OvpnFileOf(s), ProtectedData.Protect(Encoding.UTF8.GetBytes(WgConfig.EncodeImports(list)), Entropy, DataProtectionScope.CurrentUser));
			return list.Count;
		}
	}
	internal static int OvpnCount(WgConfig.Source s) => LoadOvpnImports(s).Count;
	/// <summary>Replace the whole OpenVPN set for a source (TunnelBear bundle refresh / sign-out clear).</summary>
	internal static void ReplaceOvpnImports(WgConfig.Source s, List<WgConfig.Import> imports)
	{
		lock (fileLock)
		{
			if (imports.Count == 0) { try { File.Delete(OvpnFileOf(s)); } catch { } return; }
			Directory.CreateDirectory(Dir);
			File.WriteAllBytes(OvpnFileOf(s), ProtectedData.Protect(Encoding.UTF8.GetBytes(WgConfig.EncodeImports(imports)), Entropy, DataProtectionScope.CurrentUser));
		}
	}

	/// <summary>
	/// Merge a batch into the stored set (a file / pasted text / one download from the official generator): the same server keeps the newest
	/// fetch, so a rotated key replaces the old one. Unusable texts are dropped, never repaired. Returns how many usable configs are now
	/// stored, or -1 when the batch itself had no usable config (nothing changed).
	/// </summary>
	internal static int Add(WgConfig.Source s, IEnumerable<WgConfig.Import> imports)
	{
		var ok = WgConfig.UsableImports(s, imports);
		if (ok.Count == 0) return -1;
		lock (fileLock)
		{
			LastStoreError = null; var existing = LoadImports(s);
			if (LastStoreError != null) return -2; // debug P1: unreadable store kept untouched, never merged-over
			var merged = WgConfig.MergeImports(s, existing, ok);
			SaveImports(s, merged);
			return merged.Count;
		}
	}

	/// <summary>
	/// Replace exactly the stored configs whose name starts with prefix (the Windscribe in-app login's ws-api-
	/// configs) with a fresh batch; every other config of the source (the paid generator's downloads) is kept.
	/// Returns how many usable configs are now stored, or -2 when the store is unreadable (kept untouched).
	/// </summary>
	internal static int ReplaceNamed(WgConfig.Source s, string prefix, IEnumerable<WgConfig.Import> imports)
	{
		lock (fileLock)
		{
			LastStoreError = null; var existing = LoadImports(s);
			if (LastStoreError != null) return -2;
			var kept = existing.Where(i => !(i.Name ?? "").StartsWith(prefix, StringComparison.Ordinal)).ToList();
			var merged = WgConfig.MergeImports(s, kept, imports);
			SaveImports(s, merged);
			return merged.Count;
		}
	}

	/// <summary>Every usable stored config of this source, in stored order. Empty = nothing imported yet.</summary>
	internal static List<WgConfig.Config> Configs(WgConfig.Source s) => WgConfig.ParseAll(LoadImports(s), s);
	/// <summary>How many usable configs are stored (the connect gate's wgCount).</summary>
	internal static int Count(WgConfig.Source s) => s == null ? 0 : Configs(s).Count;
	/// <summary>Forget every stored config of this source (the other source untouched).</summary>
	internal static void Clear(WgConfig.Source s) => SaveImports(s, new List<WgConfig.Import>());

	/// <summary>Saved pick of this source: "" (auto), "FAST", or a country code (methods.txt windscribe.country / proton.country).</summary>
	internal static string Country(WgConfig.Source s) => WgConfig.NormalizePick(s == WgConfig.Source.Windscribe ? Methods.WindscribeCountry : Methods.ProtonCountry);
	internal static void SetCountry(WgConfig.Source s, string pick)
	{
		string v = WgConfig.NormalizePick(pick);
		if (s == WgConfig.Source.Windscribe) Methods.WindscribeCountry = v; else Methods.ProtonCountry = v;
		Methods.Save();
	}

	/// <summary>
	/// The peer host as IPv4, resolved now (before the TUN, whose DNS hijack would otherwise answer xray), at most 4 s; an IPv4 literal is
	/// itself, null = an IPv6 literal / not resolved (xray then dials the name itself).
	/// </summary>
	internal static async Task<string> ResolveV4Async(string host, CancellationToken ct)
	{
		if (WgConfig.IsIpv4(host)) return host;
		if (string.IsNullOrEmpty(host) || WgConfig.IsIpv6(host)) return null;
		try
		{
			var t = Dns.GetHostAddressesAsync(host);
			if (await Task.WhenAny(t, Task.Delay(4000, ct)) != t) return null;
			return (await t).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)?.ToString();
		}
		catch { return null; }
	}
}
