using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Rah;

/// <summary>
/// «مرورگرها» (owner item 3, 2026-12-29) — pure plan, no WinForms/IO/network. A browser profile is created once with
/// a locked foreign-exit method (and country pick), its own identity directory and its own fixed fingerprint
/// (derived from a stored per-profile seed; never a uniform fingerprint). The method must come up and be verified
/// BEFORE any browser exists; without it there is no DNS, ping or data at all — the only outcomes are «open through
/// the profile method» or «stay closed / close now». There is deliberately no direct/system fallback anywhere in
/// this file: if the method drops, the browser stops. Even with a system VPN up, the final exit must be the
/// profile method's exit (the method tunnel rides inside it), proven by exit != baseline exit and country != IR.
///
/// ACTIVATED with a runtime leak gate: wiring (standalone per-profile engine + WebView2 window + UI) is on, but
/// every single launch must pass the in-app leak self-test on that device (dead-proxy navigation must fail,
/// live-proxy trace must show the method's foreign exit, WebRTC candidates must not expose the baseline) before
/// any user page loads; a failed or unrun self-test keeps the browser closed. What is still NOT proven is listed
/// honestly in <see cref="UnprovenNotes"/> — no field test on the owner's Irancell line yet.
/// Android mirror: BrowserPlan.kt (same ids, same fingerprint derivation, same verdicts).
/// </summary>
internal sealed class BrowserProfile
{
	internal readonly string Id;        // 16–32 lower-case hex, caller-generated; also the identity directory name
	internal readonly string Name;      // user label, 1–40 chars, no control characters
	internal readonly string Method;    // locked at creation (BrowserPlan.Methods id); changing it = a new profile
	internal readonly string Country;   // locked country pick ("" = method's own auto pick, else 2-letter code)
	internal readonly string Seed;      // 32 lower-case hex; the fixed fingerprint derives from this and only this
	internal readonly long CreatedUnix;

	internal BrowserProfile(string id, string name, string method, string country, string seed, long createdUnix)
	{ Id = id; Name = name; Method = method; Country = country; Seed = seed; CreatedUnix = createdUnix; }
}

/// <summary>One lockable browser method: stable id, Persian title, whether it needs a configured account/config first.</summary>
internal sealed class BrowserMethod
{
	internal readonly string Id, Title;
	internal readonly bool NeedsAccount;
	internal BrowserMethod(string id, string title, bool needsAccount) { Id = id; Title = title; NeedsAccount = needsAccount; }
}

/// <summary>Fixed per-profile fingerprint (same seed → same values forever; different seed → different identity).</summary>
internal sealed class BrowserFingerprint
{
	internal string UserAgent, Language, CanvasSeed;
	internal int HardwareConcurrency, DeviceMemoryGb, ScreenWidth, ScreenHeight;
}

/// <summary>Measured facts the caller supplies; the plan never probes anything itself.</summary>
internal sealed class BrowserFacts
{
	internal bool MethodConfigured = false;   // account/config present when the method needs one
	internal bool MethodUp = false;           // the profile method's engine is up (standalone, not the system TUN)
	internal bool ProxyListening = false;     // its local SOCKS5 proxy accepts connections on ProxyPort
	internal bool RemoteDns = false;          // the proxy resolves names itself (SOCKS5 hostname form); local DNS = leak
	internal int ProxyPort = 0;           // loopback port of that proxy
	internal string ExitIp = null;           // exit measured THROUGH the proxy; null/empty = probe failed
	internal string ExitCountry = null;      // its country code; null/empty = unknown
	internal string BaselineIp = null;       // exit without the profile proxy (real IP, or the system VPN's exit); may be null
	internal bool SystemVpnUp = false;        // a system VPN (ours or foreign) is up; final exit must still be the method's
}

internal enum BrowserAction { Open, KeepOpen, CloseNow, StayClosed }

internal sealed class BrowserVerdict
{
	internal readonly BrowserAction Action;
	internal readonly string ReasonFa;   // Persian reason when not Open/KeepOpen; "" otherwise
	internal BrowserVerdict(BrowserAction a, string reasonFa = "") { Action = a; ReasonFa = reasonFa; }
	internal bool Allowed => Action == BrowserAction.Open || Action == BrowserAction.KeepOpen;
}

internal static class BrowserPlan
{
	/// <summary>Wiring is active (engine + window + UI). Opening is still gated per launch by the runtime leak
	/// self-test (<see cref="JudgeLeakTest"/>); this flag alone never opens a browser.</summary>
	internal const bool ActivationProven = true;

	/// <summary>Every launch must pass the runtime leak self-test first; there is no setting to skip it.</summary>
	internal const bool LeakGateRequired = true;

	/// <summary>Overall open deadline (engine+leak gate): a hung engine must not hold the browser forever.</summary>
	internal const int OpenDeadlineSec = 240;

	/// <summary>Debug 5b: ms left of the OVERALL open deadline for one stage (engine AND leak gate share
	/// the same 240 s; a stage never gets a fresh budget). 0 = deadline spent, stage must not start.</summary>
	internal static long OpenStageTimeoutMs(long elapsedMs, long stageMs)
	{
		long left = OpenDeadlineSec * 1000L - Math.Max(0, elapsedMs);
		if (left <= 0 || stageMs <= 0) return 0;
		return Math.Min(left, stageMs);
	}

	/// <summary>Debug 5b: a profile store with any problem (corrupt/duplicate line, read error) must not be
	/// rewritten — saving the parsed subset would silently erase the corrupt lines. Corrupt != absent.</summary>
	internal static bool StoreWriteBlocked(System.Collections.Generic.ICollection<string> problems)
		=> problems != null && problems.Count > 0;

	/// <summary>What is still not proven (honest list; shown in the UI, never hidden).</summary>
	internal static readonly string[] UnprovenNotes =
	{
		"آزمون میدانی روی اینترنت ایران (ایرانسل) هنوز انجام نشده؛ تا آن روز «نشت صفر روی دستگاه کاربر» ادعا نمی‌شود و هر بار باز شدن، آزمون نشت داخل برنامه باید روی همان دستگاه قبول شود.",
		"نشتِ صرفِ DNS (بدون اتصال) از داخل دستگاه قابل مشاهده نیست؛ ساختار آن را می‌بندد (SOCKS5 با نام میزبان + کشتن حل نام محلی در ویندوز) ولی اثباتش سرور DNS کنترل‌شده می‌خواهد که نداریم.",
		"در اندروید WebRTC خاموش است (نه پروکسی‌شده) چون WebView کلید fail-closed برای UDP ندارد؛ سایت‌های نیازمند WebRTC در مرورگر اندروید کار نمی‌کنند.",
	};

	/// <summary>Methods a profile may lock: foreign exit only, one deterministic method (no auto/race/split).</summary>
	internal static readonly BrowserMethod[] Methods =
	{
		new("warp", "WARP (WireGuard)", false),
		new("masque", "WARP (MASQUE)", false),
		new("psiphon", "Psiphon", false),
		new("tor", "Tor", false),
		new("fenix", "VPN فایرفاکس", true),
		new("ghost", "Ghostunnel", true),
		new("windscribe", "Windscribe", true),
		new("proton", "Proton VPN", true),
		new("free", "کانفیگ رایگان", false),
	};

	/// <summary>Why a method id can never be locked (Iran/direct exit, split routing, or not one fixed method).</summary>
	internal static string RejectedMethodReason(string method)
	{
		switch ((method ?? "").Trim().ToLowerInvariant())
		{
			case "direct": case "hybrid":
				return "این روش خروجی ایران یا مسیر مستقیم دارد؛ مرورگر باید فقط از خروجی خارجی روش خودش برود";
			case "auto": case "foreign": case "gool":
				return "این گزینه یک روش ثابت نیست؛ هنگام ساخت مرورگر باید یک روش خارجی مشخص قفل شود";
			default:
				return Methods.Any(m => m.Id == (method ?? "").Trim().ToLowerInvariant()) ? null : "روش ناشناخته است";
		}
	}

	/// <summary>Methods whose exit country can be chosen at creation and then proven per launch. WARP/MASQUE take
	/// no country (Cloudflare picks, often IR for Iran — the gate then refuses) and Tor exits rotate (loc=T1), so a
	/// locked country for them would be a promise the app cannot keep.</summary>
	internal static bool CountryLockable(string method)
		=> new[] { "psiphon", "fenix", "ghost", "windscribe", "proton", "free" }
			.Contains((method ?? "").Trim().ToLowerInvariant());

	internal static BrowserMethod MethodOf(string method)
		=> Methods.FirstOrDefault(m => m.Id == (method ?? "").Trim().ToLowerInvariant());

	static bool Hex(string s, int min, int max)
		=> s != null && s.Length >= min && s.Length <= max && s.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));

	/// <summary>Create a profile or fail with a Persian reason. Method/country/seed are locked from this moment.</summary>
	internal static bool TryCreate(string id, string name, string method, string country, string seed, long createdUnix,
		out BrowserProfile profile, out string reasonFa)
	{
		profile = null;
		string m = (method ?? "").Trim().ToLowerInvariant();
		string cc = (country ?? "").Trim().ToUpperInvariant();
		string nm = (name ?? "").Trim();
		if (!Hex(id, 16, 32)) { reasonFa = "شناسهٔ مرورگر معتبر نیست"; return false; }
		if (nm.Length < 1 || nm.Length > 40 || nm.Any(char.IsControl)) { reasonFa = "نام مرورگر باید ۱ تا ۴۰ نویسه باشد"; return false; }
		if (RejectedMethodReason(m) != null) { reasonFa = RejectedMethodReason(m); return false; }
		if (cc.Length != 0 && !(cc.Length == 2 && cc.All(c => c >= 'A' && c <= 'Z') && cc != "IR"))
		{ reasonFa = "کشور خروج باید کد دوحرفی غیرایران باشد یا خالی (خودکارِ همان روش)"; return false; }
		if (cc.Length == 2 && !CountryLockable(m))
		{ reasonFa = "برای این روش کشور خروج قابل انتخاب/اثبات نیست (WARP و MASQUE کشور نمی‌گیرند و خروجی Tor چرخان است)؛ کشور را خالی بگذارید"; return false; }
		if (!Hex(seed, 32, 32)) { reasonFa = "بذر امضای مرورگر معتبر نیست"; return false; }
		if (createdUnix <= 0) { reasonFa = "زمان ساخت مرورگر معتبر نیست"; return false; }
		profile = new BrowserProfile(id, nm, m, cc, seed, createdUnix);
		reasonFa = "";
		return true;
	}

	/// <summary>Identity directory (relative; caller joins its root). Id is validated hex, so no path escape is possible.</summary>
	internal static string IdentityDir(BrowserProfile p) => p == null ? null : "browsers/" + p.Id;

	// ── fixed fingerprint: FNV-1a 64 over the seed + xorshift64* expansion (identical in BrowserPlan.kt) ──
	static ulong Hash(string s)
	{
		ulong h = 14695981039346656037UL;
		foreach (byte b in Encoding.UTF8.GetBytes(s ?? "")) { h ^= b; h *= 1099511628211UL; }
		return h;
	}
	sealed class Rng
	{
		ulong s;
		internal Rng(ulong seed) { s = seed == 0 ? 0x9E3779B97F4A7C15UL : seed; }
		internal ulong Next()
		{
			s ^= s >> 12; s ^= s << 25; s ^= s >> 27;
			return s * 2685821657736338717UL;
		}
		internal int Pick(int n) => (int)((Next() >> 11) % (ulong)n);
	}

	static readonly string[] UserAgents =
	{
		"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36",
		"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/128.0.0.0 Safari/537.36",
		"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36",
		"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
		"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/133.0.0.0 Safari/537.36",
	};
	static readonly string[] Languages =
	{
		"fa-IR,fa;q=0.9,en;q=0.8", "en-US,en;q=0.9", "en-GB,en;q=0.9",
		"de-DE,de;q=0.9,en;q=0.8", "fr-FR,fr;q=0.9,en;q=0.8", "tr-TR,tr;q=0.9,en;q=0.8",
	};
	static readonly int[] Cores = { 4, 6, 8, 12, 16 };
	static readonly int[] MemoryGb = { 4, 8, 8, 16 };
	static readonly (int W, int H)[] Screens = { (1366, 768), (1536, 864), (1920, 1080), (1440, 900), (1280, 720) };

	/// <summary>The profile's fixed fingerprint. Derived from its seed only — never from the method or the exit.</summary>
	internal static BrowserFingerprint Fingerprint(BrowserProfile p)
	{
		var r = new Rng(Hash("rah-browser-fp-v1:" + (p?.Seed ?? "")));
		var fp = new BrowserFingerprint
		{
			UserAgent = UserAgents[r.Pick(UserAgents.Length)],
			Language = Languages[r.Pick(Languages.Length)],
			HardwareConcurrency = Cores[r.Pick(Cores.Length)],
			DeviceMemoryGb = MemoryGb[r.Pick(MemoryGb.Length)],
		};
		var sc = Screens[r.Pick(Screens.Length)];
		fp.ScreenWidth = sc.W; fp.ScreenHeight = sc.H;
		fp.CanvasSeed = r.Next().ToString("x16");
		return fp;
	}

	/// <summary>Navigator-level fingerprint script (values come from the fingerprint only, never from user input).
	/// UA/language go through native WebView2 settings; screen size is a window-size hint, not spoofed.</summary>
	internal static string NavigatorScript(BrowserFingerprint fp)
	{
		if (fp == null) return "";
		string langs = string.Join(",", fp.Language.Split(',').Select(x => "'" + x.Split(';')[0].Trim() + "'"));
		return "Object.defineProperty(navigator,'hardwareConcurrency',{get:()=>" + fp.HardwareConcurrency + "});"
			+ "Object.defineProperty(navigator,'deviceMemory',{get:()=>" + fp.DeviceMemoryGb + "});"
			+ "Object.defineProperty(navigator,'languages',{get:()=>[" + langs + "]});";
	}

	// ── persistence: one strict line per profile; any tamper/corruption rejects the profile, never re-defaults it ──
	/// <summary>v1|id|method|country|seed|created|name(base64 utf8)|check8 — check covers every field before it.</summary>
	internal static string Serialize(BrowserProfile p)
	{
		if (p == null) return null;
		string body = string.Join("|", "v1", p.Id, p.Method, p.Country, p.Seed,
			p.CreatedUnix.ToString(), Convert.ToBase64String(Encoding.UTF8.GetBytes(p.Name)));
		return body + "|" + (Hash(body) & 0xffffffffUL).ToString("x8");
	}

	internal static bool TryParse(string line, out BrowserProfile profile, out string reasonFa)
	{
		profile = null;
		var f = (line ?? "").Trim().Split('|');
		if (f.Length != 8 || f[0] != "v1") { reasonFa = "پروفایل مرورگر خوانا نیست؛ باز نمی‌شود"; return false; }
		string body = string.Join("|", f.Take(7));
		if ((Hash(body) & 0xffffffffUL).ToString("x8") != f[7])
		{ reasonFa = "پروفایل مرورگر دست‌کاری یا خراب شده؛ باز نمی‌شود (روش قفل‌شده عوض نمی‌شود)"; return false; }
		string name;
		try { name = Encoding.UTF8.GetString(Convert.FromBase64String(f[6])); }
		catch { reasonFa = "نام مرورگر خوانا نیست؛ باز نمی‌شود"; return false; }
		if (!long.TryParse(f[5], out long created)) { reasonFa = "زمان ساخت مرورگر خوانا نیست"; return false; }
		return TryCreate(f[1], name, f[2], f[3], f[4], created, out profile, out reasonFa);
	}

	// ── fail-closed gate ──
	/// <summary>Engine ports already used by the main connection; a browser proxy must never share one.</summary>
	internal static readonly int[] ReservedPorts =
		{ 10808, 10809, 10810, 10811, 10812, 10813, 10814, 10815, 10816, 10817, 10818, 10880, 10884, 10885, 10889, 10890, 10891, 10892 };

	internal static bool PortUsable(int port) => port >= 1024 && port <= 65535 && !ReservedPorts.Contains(port);

	static string ExitProblem(BrowserProfile p, BrowserFacts f)
	{
		if (string.IsNullOrWhiteSpace(f.ExitIp)) return "خروجی روش مرورگر ثابت نشد؛ مرورگر باز نمی‌شود";
		string cc = (f.ExitCountry ?? "").Trim().ToUpperInvariant();
		if (cc.Length != 2) return "کشور خروجی روش مرورگر معلوم نیست؛ مرورگر باز نمی‌شود";
		if (cc == "IR") return "خروجی ایران است؛ یعنی ترافیک از روش مرورگر نرفته — مرورگر باز نمی‌شود";
		// Cloudflare marks Tor exits loc=T1 (not a country): foreign proof for Tor only, never for another method.
		if (cc == "T1" && p.Method != "tor") return "کشور خروجی روش مرورگر معلوم نیست؛ مرورگر باز نمی‌شود";
		if (p.Country.Length == 2 && cc != p.Country)
			return "خروجی از کشور قفل‌شدهٔ این مرورگر نیست؛ مرورگر باز نمی‌شود";
		if (!string.IsNullOrWhiteSpace(f.BaselineIp) && f.ExitIp.Trim() == f.BaselineIp.Trim())
			return f.SystemVpnUp
				? "خروجی همان خروجی VPN سیستم است، نه روش این مرورگر؛ مرورگر باز نمی‌شود"
				: "خروجی همان آی‌پی واقعی شماست؛ مرورگر باز نمی‌شود";
		return null;
	}

	/// <summary>May the browser be created at all? Only after its locked method is up, proxied, remote-DNS and
	/// exit-verified. Every failure is StayClosed — never direct, never the system route.</summary>
	internal static BrowserVerdict JudgeOpen(BrowserProfile p, BrowserFacts f)
	{
		if (p == null || f == null) return new BrowserVerdict(BrowserAction.StayClosed, "پروفایل مرورگر نیست");
		var m = MethodOf(p.Method);
		if (m == null) return new BrowserVerdict(BrowserAction.StayClosed, "روش قفل‌شدهٔ این مرورگر شناخته‌شده نیست");
		if (m.NeedsAccount && !f.MethodConfigured)
			return new BrowserVerdict(BrowserAction.StayClosed, "برای روش «" + m.Title + "» اول باید حساب/کانفیگ آماده باشد");
		if (!f.MethodUp) return new BrowserVerdict(BrowserAction.StayClosed, "روش این مرورگر هنوز بالا نیامده؛ مرورگر باز نمی‌شود");
		if (!PortUsable(f.ProxyPort)) return new BrowserVerdict(BrowserAction.StayClosed, "پورت پروکسی مرورگر معتبر نیست");
		if (!f.ProxyListening) return new BrowserVerdict(BrowserAction.StayClosed, "پروکسی روش مرورگر جواب نمی‌دهد؛ مرورگر باز نمی‌شود");
		if (!f.RemoteDns) return new BrowserVerdict(BrowserAction.StayClosed, "DNS باید داخل روش مرورگر حل شود، نه روی سیستم؛ مرورگر باز نمی‌شود");
		string exit = ExitProblem(p, f);
		if (exit != null) return new BrowserVerdict(BrowserAction.StayClosed, exit);
		return new BrowserVerdict(BrowserAction.Open);
	}

	/// <summary>While open: any method/proxy/exit failure closes the browser at once. No grace route, no fallback.</summary>
	internal static BrowserVerdict JudgeWhileOpen(BrowserProfile p, BrowserFacts f)
	{
		if (p == null || f == null) return new BrowserVerdict(BrowserAction.CloseNow, "پروفایل مرورگر نیست؛ بسته شد");
		if (!f.MethodUp || !f.ProxyListening)
			return new BrowserVerdict(BrowserAction.CloseNow, "روش این مرورگر افتاد؛ مرورگر بسته شد تا هیچ داده‌ای مستقیم نرود");
		if (!f.RemoteDns)
			return new BrowserVerdict(BrowserAction.CloseNow, "DNS از روش مرورگر بیرون رفت؛ مرورگر بسته شد");
		string exit = ExitProblem(p, f);
		if (exit != null) return new BrowserVerdict(BrowserAction.CloseNow, exit.Replace("باز نمی‌شود", "بسته شد"));
		return new BrowserVerdict(BrowserAction.KeepOpen);
	}

	/// <summary>Ordered launch steps actually permitted by the facts. «create-browser» appears only when JudgeOpen
	/// allows it, and always after the method is up and its exit is verified through the proxy.</summary>
	internal static string[] LaunchSteps(BrowserProfile p, BrowserFacts f)
	{
		var steps = new List<string> { "start-locked-method", "wait-proxy-listening", "probe-exit-through-proxy", "verify-foreign-exit" };
		if (JudgeOpen(p, f).Allowed) steps.Add("create-browser");
		return steps.ToArray();
	}

	/// <summary>Ordered delete steps: browser first, then its method, then the identity directory.</summary>
	internal static string[] DeleteSteps(BrowserProfile p)
		=> p == null ? Array.Empty<string>() : new[] { "close-browser", "stop-locked-method", "delete-identity-dir:" + IdentityDir(p) };

	// ── navigation: only http(s) to public hosts, and only while the gate says KeepOpen ──
	static bool PrivateHost(string host)
	{
		string h = (host ?? "").Trim().Trim('[', ']').ToLowerInvariant();
		if (h.Length == 0 || h == "localhost" || h.EndsWith(".local") || h.EndsWith(".lan") || h.EndsWith(".home")) return true;
		if (h.Contains(":"))
			return h == "::1" || h == "::" || h.StartsWith("fe8") || h.StartsWith("fe9") || h.StartsWith("fea") || h.StartsWith("feb")
				|| h.StartsWith("fc") || h.StartsWith("fd") || h.StartsWith("::ffff:127.") || h.StartsWith("::ffff:10.")
				|| h.StartsWith("::ffff:192.168.");
		var parts = h.Split('.');
		if (parts.Length == 4 && parts.All(x => int.TryParse(x, out int v) && v >= 0 && v <= 255))
		{
			int a = int.Parse(parts[0]), b = int.Parse(parts[1]);
			return a == 0 || a == 10 || a == 127 || (a == 172 && b >= 16 && b <= 31) || (a == 192 && b == 168)
				|| (a == 169 && b == 254) || (a == 100 && b >= 64 && b <= 127);
		}
		return false;
	}

	// ── external real browser (owner: don't build a browser; shared executable, identity = profile dir) ──
	/// <summary>Known shared browser executables, best first: Mullvad/LibreWolf/Firefox (profile isolation,
	/// resist-fingerprinting, SOCKS remote-DNS prefs), then ungoogled-chromium/Brave/Chromium/Chrome.
	/// Same binary for every identity; only the profile directory differs.</summary>
	internal static readonly string[] ExternalBrowserCandidates =
	{
		"Mozilla Firefox\\firefox.exe", "LibreWolf\\librewolf.exe", "Mullvad Browser\\Browser\\mullvadbrowser.exe",
		"ungoogled-chromium\\chrome.exe", "BraveSoftware\\Brave-Browser\\Application\\brave.exe",
		"Chromium\\Application\\chrome.exe", "Google\\Chrome\\Application\\chrome.exe",
	};
	internal static bool IsFirefoxFamily(string exe) =>
		(exe ?? "").ToLowerInvariant().Contains("firefox") || (exe ?? "").ToLowerInvariant().Contains("librewolf")
		|| (exe ?? "").ToLowerInvariant().Contains("mullvad");
	/// <summary>Launch args: separate profile dir per identity, locked SOCKS proxy (method port),
	/// no first-run/default-browser prompts, QUIC/WebRTC leaks off where the flag exists.</summary>
	internal static string ExternalBrowserArgs(string exe, string profileDir, int proxyPort, string url)
	{
		string u = NormalizeAddress(url);
		return IsFirefoxFamily(exe)
			? "-profile \"" + profileDir + "\" -no-remote \"" + u + "\""
			: "--user-data-dir=\"" + profileDir + "\" --proxy-server=\"socks5://127.0.0.1:" + proxyPort + "\""
			+ " --host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE 127.0.0.1\" --disable-quic"
			+ " --force-webrtc-ip-handling-policy=disable_non_proxied_udp --no-first-run --no-default-browser-check \"" + u + "\"";
	}
	/// <summary>Firefox-family locked prefs (user.js in the identity profile): SOCKS5 remote DNS,
	/// no direct fallback, WebRTC off, resist fingerprinting. Rewritten every launch so the
	/// locked method cannot be changed inside the browser.</summary>
	internal static string FirefoxUserJs(int proxyPort) =>
		"user_pref(\"network.proxy.type\", 1);\n"
		+ "user_pref(\"network.proxy.socks\", \"127.0.0.1\");\n"
		+ "user_pref(\"network.proxy.socks_port\", " + proxyPort + ");\n"
		+ "user_pref(\"network.proxy.socks_version\", 5);\n"
		+ "user_pref(\"network.proxy.socks_remote_dns\", true);\n"
		+ "user_pref(\"network.proxy.no_proxies_on\", \"\");\n"
		+ "user_pref(\"media.peerconnection.enabled\", false);\n"
		+ "user_pref(\"privacy.resistFingerprinting\", true);\n"
		+ "user_pref(\"network.trr.mode\", 5);\n";

	/// <summary>Address-bar normalization like a real browser: full URL kept, bare domain gets
	/// https, anything else (single word "g", spaces, no dot) is a web search — never https://g.</summary>
	internal const string HomeUrl = "https://duckduckgo.com/";
	internal static string NormalizeAddress(string text)
	{
		string u = (text ?? "").Trim();
		if (u.Length == 0) return HomeUrl;
		if (u.Contains("://")) return u;
		bool looksDomain = !u.Contains(" ") && u.Contains(".") && !u.StartsWith(".") && !u.EndsWith(".");
		return looksDomain ? "https://" + u : "https://duckduckgo.com/?q=" + Uri.EscapeDataString(u);
	}

	/// <summary>Top-level navigation verdict. about:blank is the only non-network page; everything else needs
	/// http(s) to a public host while the method is healthy. Credentials in the URL are refused.</summary>
	internal static BrowserVerdict JudgeNavigation(bool methodHealthy, string url)
	{
		string u = (url ?? "").Trim();
		if (u == "about:blank") return new BrowserVerdict(BrowserAction.KeepOpen);
		if (!methodHealthy)
			return new BrowserVerdict(BrowserAction.CloseNow, "روش این مرورگر سالم نیست؛ هیچ صفحه‌ای باز نمی‌شود");
		if (!Uri.TryCreate(u, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http"))
			return new BrowserVerdict(BrowserAction.StayClosed, "فقط نشانی http/https باز می‌شود");
		if (!string.IsNullOrEmpty(uri.UserInfo))
			return new BrowserVerdict(BrowserAction.StayClosed, "نشانی دارای نام کاربری/رمز باز نمی‌شود");
		if (PrivateHost(uri.Host))
			return new BrowserVerdict(BrowserAction.StayClosed, "نشانی محلی/خصوصی در این مرورگر باز نمی‌شود");
		return new BrowserVerdict(BrowserAction.KeepOpen);
	}

	// ── runtime leak self-test (runs on the device, every launch, before any user page) ──
	/// <summary>Measured leak facts from the real browser engine on this device.</summary>
	internal sealed class BrowserLeakFacts
	{
		internal bool DeadProxyFailed = false;   // navigation through a dead proxy port failed (no direct fallback)
		internal string LiveExitIp = null;       // trace ip loaded INSIDE the browser through the live proxy
		internal string LiveExitCountry = null;  // its loc
		internal string BaselineIp = null;       // exit without the profile proxy (may be null)
		internal bool WebRtcChecked = false;     // the candidate script actually ran and reported
		internal string[] WebRtcCandidates = null; // candidate strings ("" = none gathered)
		internal bool WebRtcApiRemoved = false;  // Android: RTCPeerConnection removed by document-start script
	}

	/// <summary>May user pages load? Only when the dead-proxy navigation failed closed, the in-browser trace shows
	/// the locked method's foreign exit (country rule as in JudgeOpen), and WebRTC exposed neither the baseline IP
	/// nor a raw host address. Any doubt = StayClosed.</summary>
	internal static BrowserVerdict JudgeLeakTest(BrowserProfile p, BrowserLeakFacts f)
	{
		if (p == null || f == null) return new BrowserVerdict(BrowserAction.StayClosed, "آزمون نشت اجرا نشده؛ مرورگر باز نمی‌شود");
		if (!f.DeadProxyFailed)
			return new BrowserVerdict(BrowserAction.StayClosed, "آزمون نشت رد شد: با پروکسی مرده صفحه باز شد، یعنی مسیر مستقیم وجود دارد؛ مرورگر باز نمی‌شود");
		var bf = new BrowserFacts { ExitIp = f.LiveExitIp, ExitCountry = f.LiveExitCountry, BaselineIp = f.BaselineIp };
		string exit = ExitProblem(p, bf);
		if (exit != null) return new BrowserVerdict(BrowserAction.StayClosed, "آزمون نشت رد شد: " + exit);
		if (!f.WebRtcChecked)
			return new BrowserVerdict(BrowserAction.StayClosed, "آزمون نشت WebRTC اجرا نشد؛ مرورگر باز نمی‌شود");
		foreach (string cand in f.WebRtcCandidates ?? Array.Empty<string>())
		{
			if (string.IsNullOrWhiteSpace(cand)) continue;
			if (!string.IsNullOrWhiteSpace(f.BaselineIp) && cand.Contains(f.BaselineIp.Trim()))
				return new BrowserVerdict(BrowserAction.StayClosed, "آزمون نشت رد شد: WebRTC آی‌پی واقعی/پایه را نشان داد؛ مرورگر باز نمی‌شود");
			// a raw host candidate (typ host with a literal IP, not an mDNS .local name) exposes the LAN address
			if (cand.Contains(" typ host") && !cand.Contains(".local"))
				return new BrowserVerdict(BrowserAction.StayClosed, "آزمون نشت رد شد: WebRTC نشانی محلی را نشان داد؛ مرورگر باز نمی‌شود");
		}
		return new BrowserVerdict(BrowserAction.Open);
	}

	/// <summary>WebRTC candidate probe script: gathers for ~2.5 s, then window.__rahLeak = JSON list of candidate
	/// strings. The caller polls it; no candidate at all is a pass (UDP blocked), a leaked address is not.</summary>
	internal static string WebRtcProbeScript =>
		"window.__rahLeak=null;(async()=>{try{const pc=new RTCPeerConnection({iceServers:[{urls:'stun:stun.cloudflare.com:3478'}]});"
		+ "const cs=[];pc.onicecandidate=e=>{if(e.candidate)cs.push(e.candidate.candidate)};"
		+ "pc.createDataChannel('x');await pc.setLocalDescription(await pc.createOffer());"
		+ "await new Promise(r=>setTimeout(r,2500));window.__rahLeak=JSON.stringify(cs);pc.close();}"
		+ "catch(e){window.__rahLeak=JSON.stringify(['error:'+e.name])}})();";

	/// <summary>IANA timezone for common exit countries (browser clock must match the exit, not Tehran). Null =
	/// unknown country: the caller must not invent one.</summary>
	internal static string TimezoneFor(string cc)
	{
		switch ((cc ?? "").Trim().ToUpperInvariant())
		{
			case "DE": return "Europe/Berlin"; case "NL": return "Europe/Amsterdam"; case "GB": return "Europe/London";
			case "FR": return "Europe/Paris"; case "FI": return "Europe/Helsinki"; case "SE": return "Europe/Stockholm";
			case "CH": return "Europe/Zurich"; case "AT": return "Europe/Vienna"; case "PL": return "Europe/Warsaw";
			case "CZ": return "Europe/Prague"; case "ES": return "Europe/Madrid"; case "IT": return "Europe/Rome";
			case "TR": return "Europe/Istanbul"; case "AE": return "Asia/Dubai"; case "SG": return "Asia/Singapore";
			case "JP": return "Asia/Tokyo"; case "KR": return "Asia/Seoul"; case "HK": return "Asia/Hong_Kong";
			case "IN": return "Asia/Kolkata"; case "AU": return "Australia/Sydney"; case "NZ": return "Pacific/Auckland";
			case "CA": return "America/Toronto"; case "US": return "America/New_York"; case "BR": return "America/Sao_Paulo";
			case "ZA": return "Africa/Johannesburg"; case "IL": return "Asia/Jerusalem"; case "RO": return "Europe/Bucharest";
			case "BG": return "Europe/Sofia"; case "HU": return "Europe/Budapest"; case "DK": return "Europe/Copenhagen";
			case "NO": return "Europe/Oslo"; case "IE": return "Europe/Dublin"; case "PT": return "Europe/Lisbon";
			default: return null;
		}
	}

	/// <summary>
	/// WebView2/Chromium arguments for one profile (CoreWebView2EnvironmentOptions.AdditionalBrowserArguments).
	/// SOCKS5 to the loopback proxy of the locked method; Chromium sends hostnames to a SOCKS5 proxy, and
	/// host-resolver-rules makes every local resolution fail so no DNS can leak around it. &lt;-loopback&gt; removes
	/// Chromium's implicit loopback bypass. QUIC (UDP) and non-proxied WebRTC UDP are off, DNS prefetch and
	/// hyperlink pings are off. Null when the port is unusable — the caller must then not create the browser.
	/// Whether WebView2 honours every flag is exactly what the runtime leak test must prove before activation.
	/// </summary>
	internal static string WebView2Args(int proxyPort)
	{
		if (!PortUsable(proxyPort)) return null;
		return "--proxy-server=\"socks5://127.0.0.1:" + proxyPort + "\""
			+ " --proxy-bypass-list=\"<-loopback>\""
			+ " --host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE 127.0.0.1\""
			+ " --disable-quic"
			+ " --force-webrtc-ip-handling-policy=disable_non_proxied_udp"
			+ " --webrtc-ip-handling-policy=disable_non_proxied_udp"
			+ " --dns-prefetch-disable"
			+ " --no-pings"
			+ " --disable-features=MediaRouter,OptimizationHints";
	}
}
