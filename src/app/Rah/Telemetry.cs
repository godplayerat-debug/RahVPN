using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Rah;

/// <summary>
/// 0.11.7 telemetry: every problem (error codes, silent disconnects, stalls, engine restarts, watchdog reconnects, DNS failures,
/// slow speed/latency, slow connects, crashes, update failures) is queued and sent to the stats worker in batches
/// (POST {worker}/api/v2/events). Pure logic only (no WinForms/IO) so tools/teltest can test it on net8 and net48.
/// No personal data: no IPs, no domains/URLs, no user paths, no e-mail (Sanitize), only an anonymous random install id.
/// The hidden build id (BuildId: "0.11.7w" on Windows, "0.11.7a" on Android) is sent only to the worker, never shown in the UI.
/// </summary>
/// <summary>0.11.7 error codes (also in Err, Errors.cs; Android Errors.kt has the same numbers).</summary>
internal static class TelCodes
{
	internal const string
		SilentDrop    = "E310", // connection ended with no error code (user still wanted it)
		Stall         = "E311", // tunnel passed no data for ≥5 s, then recovered (durMs = stall length)
		EngineRestart = "E312", // watchdog restarted the winning engine (TUN kept)
		WatchdogReconnect = "E313", // watchdog started a fresh race (auto reconnect)
		DnsFail       = "E314", // name lookup through the tunnel failed while the tunnel had no data
		SlowSpeed     = "E315", // winner's download probe below 64 KB/s (value = KB/s)
		SlowConnect   = "E316", // connect took ≥30 s (durMs)
		HighLatency   = "E317", // warm latency ≥1500 ms three times in a row (value = ms)
		UpdateCheck   = "E601", // update check (GitHub releases) failed
		UpdateNoAsset = "E602", // newer release has no build for this CPU architecture
		UpdateDownload= "E603", // update download failed
		UpdateVerify  = "E604", // update failed verification (sha256/size/package)
		UpdateInstall = "E605", // update install failed (replace/restart or Android installer)
		TelemetryDropped = "E701", // events dropped (queue full or rate limit); count = how many
		Crash         = "E902", // unhandled exception (crash)
		UiException   = "E903"; // exception on the UI thread (app kept running)
}

internal static class BuildId
{
	internal const char Windows = 'w', Android = 'a';
	/// <summary>"0.11.7" + 'w' → "0.11.7w" (a suffix already present is not doubled).</summary>
	internal static string For(string version, char platform)
	{
		string v = (version ?? "0").Trim();
		if (v.Length > 0 && (v[v.Length - 1] == 'w' || v[v.Length - 1] == 'a')) v = v.Substring(0, v.Length - 1);
		return v + platform;
	}
	/// <summary>"0.11.7w" → "windows", "0.11.7a" → "android", otherwise null (old clients).</summary>
	internal static string PlatformOf(string build) =>
		string.IsNullOrEmpty(build) ? null : build.EndsWith("w") ? "windows" : build.EndsWith("a") ? "android" : null;
}

internal sealed class TelEvent
{
	internal string Code, Engine, Mode, Country, Detail;
	internal long DurMs = -1, Value = -1;   // duration of the problem; value = KB/s or ms for slow/latency events
	internal long FirstAt, LastAt;          // unix seconds
	internal int Count = 1;
	internal string Key => Code + "|" + Engine + "|" + Mode + "|" + Country;
}

/// <summary>Anonymous device/app facts sent once per batch.</summary>
internal sealed class TelMeta
{
	internal string InstallId, Build, Platform, Os, OsVersion, Arch, Net;
}

internal sealed class TelQueue
{
	internal const int MaxEvents = 200;        // queue cap (offline); oldest dropped first
	internal const int MaxNewPerHour = 60;     // rate limit for distinct new events per install
	internal const int BatchMax = 25;          // events per POST
	internal const int DedupeSec = 600;        // same code+engine+mode+country within 10 min → one event with count
	internal const int FlushAfterSec = 600;    // send at the latest 10 min after the oldest event
	internal const int FlushAtCount = 10;      // or as soon as 10 events wait
	internal const int MaxBackoffSec = 3600;

	readonly List<TelEvent> pending = new();
	readonly Queue<long> hour = new();
	List<TelEvent> inFlight;
	int dropped, fails;
	long nextTry;
	bool flushNow;

	internal int Count { get { lock (pending) return pending.Count; } }
	internal int Dropped { get { lock (pending) return dropped; } }
	internal long NextTry { get { lock (pending) return nextTry; } }

	/// <summary>Queue an event. Returns true when it is a new entry, false when merged into a repeat or dropped.</summary>
	internal bool Add(TelEvent e, long now)
	{
		if (e == null || string.IsNullOrEmpty(e.Code)) return false;
		e.Detail = Telemetry.Sanitize(e.Detail);
		e.Engine = Telemetry.Token(e.Engine, 32); e.Mode = Telemetry.Token(e.Mode, 24); e.Country = Telemetry.Token(e.Country, 4)?.ToUpperInvariant();
		if (e.FirstAt <= 0) e.FirstAt = now;
		if (e.LastAt <= 0) e.LastAt = e.FirstAt;
		lock (pending)
		{
			var same = pending.FirstOrDefault(p => p.Key == e.Key && now - p.FirstAt < DedupeSec);
			if (same != null)
			{
				same.Count += Math.Max(1, e.Count); same.LastAt = Math.Max(same.LastAt, e.LastAt);
				same.DurMs = Math.Max(same.DurMs, e.DurMs); same.Value = e.Value >= 0 ? e.Value : same.Value;
				return false;
			}
			while (hour.Count > 0 && now - hour.Peek() >= 3600) hour.Dequeue();
			if (hour.Count >= MaxNewPerHour) { dropped++; return false; }
			if (pending.Count >= MaxEvents) { pending.RemoveAt(0); dropped++; }
			hour.Enqueue(now);
			pending.Add(e);
			if (e.Code == TelCodes.Crash || e.Code == TelCodes.UiException) flushNow = true;
			return true;
		}
	}

	/// <summary>Ask for a send at the next tick (app start, connect, update failure).</summary>
	internal void FlushSoon() { lock (pending) flushNow = true; }

	internal bool Due(long now)
	{
		lock (pending)
		{
			if (inFlight != null || pending.Count == 0 && dropped == 0 || now < nextTry) return false;
			if (flushNow || pending.Count >= FlushAtCount) return true;
			return pending.Count > 0 && now - pending[0].FirstAt >= FlushAfterSec;
		}
	}

	/// <summary>Take up to BatchMax events for one POST (dropped events are reported as one E701 with a count).</summary>
	internal List<TelEvent> TakeBatch(long now)
	{
		lock (pending)
		{
			if (inFlight != null) return null;
			if (dropped > 0) { pending.Add(new TelEvent { Code = TelCodes.TelemetryDropped, FirstAt = now, LastAt = now, Count = dropped }); dropped = 0; }
			if (pending.Count == 0) return null;
			inFlight = pending.Take(BatchMax).ToList();
			pending.RemoveRange(0, inFlight.Count);
			return inFlight;
		}
	}

	/// <summary>Result of the POST: ok → forget the batch; failure → back to the front, exponential backoff (1, 2, 4 … 60 min).</summary>
	internal void Done(bool ok, long now)
	{
		lock (pending)
		{
			if (inFlight == null) return;
			if (ok) { fails = 0; nextTry = 0; flushNow = pending.Count >= FlushAtCount; }
			else
			{
				pending.InsertRange(0, inFlight);
				while (pending.Count > MaxEvents) { pending.RemoveAt(pending.Count - 1); dropped++; }
				fails++; nextTry = now + Math.Min(MaxBackoffSec, 60L << Math.Min(fails - 1, 6));
			}
			inFlight = null;
		}
	}

	// ── persistence (offline queue survives app restarts and crashes) — one event per line, tab separated, escaped ──
	internal string Save()
	{
		lock (pending)
		{
			var all = (inFlight ?? new List<TelEvent>()).Concat(pending);
			var sb = new StringBuilder();
			if (dropped > 0) sb.Append("#dropped\t").Append(dropped).Append('\n');
			foreach (var e in all) sb.Append(Line(e)).Append('\n');
			return sb.ToString();
		}
	}

	internal static string Line(TelEvent e) => string.Join("\t", new[] { e.Code, e.Engine, e.Mode, e.Country, Esc(e.Detail),
		e.DurMs.ToString(CultureInfo.InvariantCulture), e.Value.ToString(CultureInfo.InvariantCulture), e.FirstAt.ToString(CultureInfo.InvariantCulture),
		e.LastAt.ToString(CultureInfo.InvariantCulture), e.Count.ToString(CultureInfo.InvariantCulture) }.Select(x => x ?? ""));

	internal void Load(string text, long now)
	{
		if (string.IsNullOrEmpty(text)) return;
		foreach (var raw in text.Split('\n'))
		{
			var f = raw.TrimEnd('\r').Split('\t');
			if (f.Length == 2 && f[0] == "#dropped") { if (int.TryParse(f[1], out int d)) lock (pending) dropped += d; continue; }
			if (f.Length < 10 || !Regex.IsMatch(f[0], "^E\\d{3}$")) continue;
			long L(string s) => long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : -1;
			var e = new TelEvent { Code = f[0], Engine = N(f[1]), Mode = N(f[2]), Country = N(f[3]), Detail = N(Unesc(f[4])), DurMs = L(f[5]), Value = L(f[6]),
				FirstAt = L(f[7]), LastAt = L(f[8]), Count = (int)Math.Max(1, L(f[9])) };
			if (now - e.FirstAt > 7 * 86400) continue; // older than a week: not worth sending
			lock (pending) { if (pending.Count >= MaxEvents) { dropped++; continue; } pending.Add(e); }
		}
	}
	static string N(string s) => string.IsNullOrEmpty(s) ? null : s;
	static string Esc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "");
	static string Unesc(string s)
	{
		var sb = new StringBuilder();
		for (int i = 0; i < s.Length; i++)
		{
			if (s[i] == '\\' && i + 1 < s.Length) { char c = s[++i]; sb.Append(c == 't' ? '\t' : c == 'n' ? '\n' : c); }
			else sb.Append(s[i]);
		}
		return sb.ToString();
	}
}

internal static class Telemetry
{
	internal const double StallMinSec = 5;          // «no data» shorter than this is noise
	internal const int SlowKBps = 64;               // race bandwidth probe below this → E315
	internal const int HighLatencyMs = 1500;        // warm round trip above this → E317
	internal const int HighLatencySamples = 3;      //   … this many samples in a row
	internal const double SlowConnectSec = 30;      // a connect that took longer → E316
	internal const int SilentGapSec = 15;           // a drop with no error code in the last 15 s is «silent» (E310)

	static readonly Regex Url = new(@"\b[a-z][a-z0-9+.-]*://\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
	static readonly Regex Mail = new(@"\b[\w.+-]+@[\w-]+(\.[\w-]+)+\b", RegexOptions.CultureInvariant);
	static readonly Regex Ipv4 = new(@"\b(\d{1,3}\.){3}\d{1,3}(:\d+)?\b", RegexOptions.CultureInvariant);
	static readonly Regex Ipv6 = new(@"\[?\b(?:[0-9a-f]{0,4}:){2,7}[0-9a-f]{0,4}\b\]?(:\d+)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
	static readonly Regex Host = new(@"\b(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+(?:[a-z]{2,24})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
	static readonly Regex WinPath = new(@"[a-z]:\\[^\s""'<>|]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
	static readonly Regex UnixUser = new(@"/(?:home|Users|data/user|data/data|storage/emulated)/[^\s""']*", RegexOptions.CultureInvariant);
	// names of our own engines/files that look like hosts but are not personal (kept for diagnostics)
	static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase)
	{ "sing-box.exe", "aether.exe", "rah-outline.exe", "ciadpi.exe", "psiphon-tunnel-core.exe", "sing-box.log", "errors.log", "app.log", "wintun.dll", "VPN-Engine-v8.exe" };

	/// <summary>Remove anything personal from a detail string: URLs, e-mail, IPv4/IPv6 (with ports), host names, user paths. Max 120 chars.</summary>
	internal static string Sanitize(string s)
	{
		if (string.IsNullOrEmpty(s)) return null;
		s = s.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
		s = Url.Replace(s, "<url>");
		s = Mail.Replace(s, "<mail>");
		s = WinPath.Replace(s, "<path>");
		s = UnixUser.Replace(s, "<path>");
		s = Ipv4.Replace(s, "<ip>");
		s = Ipv6.Replace(s, m => m.Value.Count(c => c == ':') >= 2 && m.Value.Any(char.IsDigit) ? "<ip>" : m.Value);
		s = Host.Replace(s, m => Allowed.Contains(m.Value) ? m.Value : "<host>");
		s = Regex.Replace(s, @"\s{2,}", " ").Trim();
		return s.Length > 120 ? s.Substring(0, 120) : s;
	}

	/// <summary>A short identifier (engine name, mode, country): letters/digits/-_. only.</summary>
	internal static string Token(string s, int max)
	{
		if (string.IsNullOrEmpty(s)) return null;
		var t = Regex.Replace(s, @"[^A-Za-z0-9._-]", "");
		if (t.Length == 0) return null;
		return t.Length > max ? t.Substring(0, max) : t;
	}

	internal static string StallCode(double sec) => sec >= StallMinSec ? TelCodes.Stall : null;
	internal static string SlowConnectCode(double sec) => sec >= SlowConnectSec ? TelCodes.SlowConnect : null;
	/// <summary>Race bandwidth probe result of the winner (KB/s; ≤0 = not measured).</summary>
	internal static string SlowSpeedCode(double kbps) => kbps > 0 && kbps < SlowKBps ? TelCodes.SlowSpeed : null;

	/// <summary>JSON body for POST /api/v2/events.</summary>
	internal static string Json(TelMeta m, IEnumerable<TelEvent> events, long sentAt)
	{
		var sb = new StringBuilder("{\"v\":2");
		void S(string k, string v) { sb.Append(",\"").Append(k).Append("\":"); if (v == null) sb.Append("null"); else sb.Append('"').Append(J(v)).Append('"'); }
		S("installId", m.InstallId); S("build", m.Build); S("platform", m.Platform); S("os", m.Os); S("osVersion", m.OsVersion); S("arch", m.Arch); S("net", m.Net);
		sb.Append(",\"sentAt\":").Append(sentAt.ToString(CultureInfo.InvariantCulture)).Append(",\"events\":[");
		bool first = true;
		foreach (var e in events)
		{
			if (!first) sb.Append(','); first = false;
			sb.Append("{\"code\":\"").Append(J(e.Code)).Append('"');
			if (e.Engine != null) sb.Append(",\"engine\":\"").Append(J(e.Engine)).Append('"');
			if (e.Mode != null) sb.Append(",\"mode\":\"").Append(J(e.Mode)).Append('"');
			if (e.Country != null) sb.Append(",\"country\":\"").Append(J(e.Country)).Append('"');
			if (e.DurMs >= 0) sb.Append(",\"durMs\":").Append(e.DurMs.ToString(CultureInfo.InvariantCulture));
			if (e.Value >= 0) sb.Append(",\"value\":").Append(e.Value.ToString(CultureInfo.InvariantCulture));
			if (e.Detail != null) sb.Append(",\"detail\":\"").Append(J(e.Detail)).Append('"');
			sb.Append(",\"at\":").Append(e.FirstAt.ToString(CultureInfo.InvariantCulture)).Append(",\"last\":").Append(e.LastAt.ToString(CultureInfo.InvariantCulture))
				.Append(",\"count\":").Append(e.Count.ToString(CultureInfo.InvariantCulture)).Append('}');
		}
		return sb.Append("]}").ToString();
	}

	static string J(string s)
	{
		var sb = new StringBuilder();
		foreach (char c in s)
		{
			if (c == '"' || c == '\\') sb.Append('\\').Append(c);
			else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
			else sb.Append(c);
		}
		return sb.ToString();
	}
}

/// <summary>
/// Silent-disconnect detection: a connection that ends while the user still wants it, with no error code noted in the
/// last SilentGapSec seconds, is reported as E310 (nothing else would explain it in the stats).
/// </summary>
internal sealed class SessionWatch
{
	long lastCodeAt = long.MinValue / 2, connectedAt = -1;
	internal void Connected(long now) => connectedAt = now;
	internal void Noted(string code, long now) { if (code != TelCodes.SilentDrop) lastCodeAt = now; }
	internal long ConnectedFor(long now) => connectedAt < 0 ? -1 : now - connectedAt;
	/// <summary>The connection ended. Returns E310 when it was silent, otherwise null. Resets the session.</summary>
	internal string Ended(bool userWanted, long now)
	{
		bool wasUp = connectedAt >= 0; connectedAt = -1;
		return wasUp && userWanted && now - lastCodeAt > Telemetry.SilentGapSec ? TelCodes.SilentDrop : null;
	}
}

/// <summary>E317: warm latency above HighLatencyMs for HighLatencySamples samples in a row → one report per streak.</summary>
internal sealed class LatencyWatch
{
	int streak; bool reported;
	internal string Sample(int ms)
	{
		if (ms <= 0) return null;
		if (ms < Telemetry.HighLatencyMs) { streak = 0; reported = false; return null; }
		if (++streak >= Telemetry.HighLatencySamples && !reported) { reported = true; return TelCodes.HighLatency; }
		return null;
	}
	internal void Reset() { streak = 0; reported = false; }
}
