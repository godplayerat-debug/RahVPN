using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Rah;

/// <summary>
/// Batch 2 (Android parity, WgConfigPlan.kt + the pure part of WgStore.kt): Windscribe (Mode 11) / Proton VPN (Mode 12; Outline removed, was 12 / 13) as WireGuard methods.
/// Pure logic only (no network, no disk, no clock — times are unix seconds passed in) so tools/fenixtortest checks it on net8.
///
/// Sign-in rule (owner, 2026-12-27/28): the user signs in with their OWN account on the provider's OFFICIAL site, opened inside RahVPN
/// (WebView2, WgSiteForm); after that sign-in the user creates the account's WireGuard config with the provider's official web config
/// generator and RahVPN takes the downloaded .conf from that page, stores it and returns to the app ready to connect (item 2: there is
/// NO manual file/paste import section anywhere). There is deliberately NO private API, no SRP/password sign-in and no spoofed app
/// header anywhere: this file only parses, validates, ranks and redacts configs captured that way. Windscribe's free plan has NO config
/// generator (paid Pro / Build-A-Plan only, per Windscribe's own help) so a free Windscribe account cannot feed this method at all —
/// said plainly in the UI, never worked around with a private API. Proton's free plan can download configs, but Proton picks the
/// free server/country.
/// </summary>
internal static class WgConfig
{
	/// <summary>Refresh this long before a known expiry, so a config never dies mid-connection.</summary>
	internal const long RefreshLeadSec = 24L * 3600;
	/// <summary>No expiry known: a fetched/imported config older than this is due for a refresh anyway (keys rotate).</summary>
	internal const long MaxAgeSec = 30L * 24 * 3600;
	/// <summary>MTU when the config has none (GhostPlan/BpbWarp use 1280: safe on filtered/encapsulated paths).</summary>
	internal const int DefaultMtu = 1280;
	internal const int DefaultKeepAlive = 25;
	/// <summary>field1 stability: floor for PersistentKeepalive — a provider config with 0 (or tiny) let the NAT mapping die in 10-40 min; xray keepAlive is floored at 15 s.</summary>
	internal const int MinKeepAlive = 15;
	internal static int KeepAlive(int? sec) => StabilityPlan.EngineFixedSeconds(StabilityPlan.CurrentKeepaliveOn, StabilityPlan.CurrentKeepaliveFrom, StabilityPlan.CurrentKeepaliveTo); // user stability setting wins; xray fixed-only, jitter at app probe
	/// <summary>Country pick values, same as GhostPlan: "" = auto, "FAST" = fastest anywhere, else a country code.</summary>
	internal const string AutoPick = "", FastestPick = "FAST";
	/// <summary>Warm backups after the pick (FreeConfig.Backups idea): the engine tries 1 + Backups configs in order.</summary>
	internal const int Backups = 3;
	/// <summary>SOCKS ports of the two methods (Android uses 10891/10892; 10892 is FreeWarpXrayPort on Windows, so Proton takes 10893).</summary>
	internal const int WindscribePort = 10891, ProtonPort = 10893;
	/// <summary>Size cap of an imported / downloaded config (a real one is a few hundred bytes) — Android ModeUiPlan.MAX_IMPORT_BYTES.</summary>
	internal const int MaxImportBytes = 256 * 1024;

	internal sealed class Source
	{
		internal readonly string Id, Title, OfficialSite, GeneratorUrl, CountryKey, FreeNote;
		internal readonly Mode Mode; internal readonly int Port;
		/// <summary>Hosts (and their sub-domains) the in-app window may show; anything else opens in the user's own browser.</summary>
		internal readonly string[] Hosts;
		Source(string id, string title, Mode mode, int port, string site, string gen, string[] hosts, string freeNote)
		{ Id = id; Title = title; Mode = mode; Port = port; OfficialSite = site; GeneratorUrl = gen; Hosts = hosts; CountryKey = id + ".country"; FreeNote = freeNote; }
		internal static readonly Source Windscribe = new("windscribe", "Windscribe", Mode.Windscribe, WindscribePort, "https://windscribe.com",
			"https://windscribe.com/myaccount/config-generator#wireguard", new[] { "windscribe.com" },
			"حساب رایگان Windscribe سازندهٔ کانفیگ ندارد (فقط حساب پولی)؛ برای رایگان «مسیر رایگان رسمی» پایین را بزنید");
		internal static readonly Source Proton = new("proton", "Proton VPN", Mode.Proton, ProtonPort, "https://protonvpn.com",
			"https://account.protonvpn.com/downloads#wireguard-configuration", new[] { "protonvpn.com", "proton.me" },
			"حساب رایگان Proton هم کانفیگ می‌دهد ولی کشور سرور رایگان را خود Proton انتخاب می‌کند");
		internal static readonly Source[] All = { Windscribe, Proton };
		/// <summary>Method → its config source; null = this method has no WireGuard config (Android ModeUiPlan.sourceFor).</summary>
		internal static Source For(Mode m) => m == Mode.Windscribe ? Windscribe : m == Mode.Proton ? Proton : null;
		internal static Source Of(string id) => All.FirstOrDefault(s => s.Id == (id ?? "").Trim().ToLowerInvariant());
		public override string ToString() => Id;
	}

	/// <summary>Captcha hosts of the sign-in page (Android OfficialSitePlan.CAPTCHA_HOSTS parity — Windows lacked them, so a full-page
	/// human-verification step was cancelled and pushed to the external browser, where no config can be captured).</summary>
	static readonly string[] CaptchaHosts = { "hcaptcha.com", "challenges.cloudflare.com" };
	/// <summary>May the in-app official-site window show this https URL? Only the provider's own hosts (+ captcha); http, other hosts, look-alikes → no.</summary>
	internal static bool OfficialUrl(Source s, string url)
	{
		if (s == null || !Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u)) return false;
		if (u.Scheme == "about" || u.Scheme == "blob" || u.Scheme == "data") return true; // the generator's own blob/data download and about:blank
		if (u.Scheme != "https") return false;
		string h = u.Host.ToLowerInvariant();
		if (s.Hosts.Any(x => h == x || h.EndsWith("." + x, StringComparison.Ordinal))) return true;
		if (CaptchaHosts.Any(x => h == x || h.EndsWith("." + x, StringComparison.Ordinal))) return true;
		return h == "www.google.com" && u.AbsolutePath.StartsWith("/recaptcha", StringComparison.Ordinal); // reCAPTCHA challenge only, not Google
	}
	/// <summary>Is this the provider's WireGuard config generator page itself?</summary>
	internal static bool IsGeneratorPage(Source s, string url)
	{
		if (s == null || !Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u)) return false;
		string p = u.AbsolutePath.TrimEnd('/').ToLowerInvariant();
		return s == Source.Proton ? p == "/downloads"
			: p == "/myaccount/config-generator" || p == "/getconfig/wireguard";
	}
	/// <summary>Field 2026-12-31 (588ccb3): sign-in drops the generator return URL and lands on the
	/// account Home page, where no download exists to capture. True only for an official-host
	/// account-home landing (never login/captcha/generator), so the window can navigate itself
	/// once to GeneratorUrl after sign-in. SPA route changes count: callers hook SourceChanged too.</summary>
	internal static bool NeedsGeneratorRedirect(Source s, string url)
	{
		if (s == null || !OfficialUrl(s, url) || IsGeneratorPage(s, url)) return false;
		if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u)) return false;
		string h = u.Host.ToLowerInvariant();
		if (!s.Hosts.Any(x => h == x || h.EndsWith("." + x, StringComparison.Ordinal))) return false; // captcha hosts never redirect
		string p = u.AbsolutePath.TrimEnd('/').ToLowerInvariant();
		return p == "" || p == "/home" || p == "/account" || p == "/dashboard" || p == "/myaccount"
			|| Regex.IsMatch(p, "^/u/[0-9]+(/(home|account|dashboard))?$");
	}
	/// <summary>DownloadStarting size gate: null/0 = size unknown (blob/chunked generator downloads report no length) — let it land and
	/// judge the finished file with ImportSizeOk; only a known size over the cap is refused up front. (Was: 0 failed ImportSizeOk and the
	/// config download was cancelled before it started.)</summary>
	/// <summary>Redacted five-field capture log (path, filename, MIME, HTTP code, final host).
	/// Never config content, cookies, query strings or secrets; unknown fields are "na".</summary>
	internal static string CaptureLog(string path, string name, string mime, string code, string host)
	{
		static string Clean(string v) => string.IsNullOrWhiteSpace(v) ? "na"
			: v.Replace("'", "").Replace("\r", " ").Replace("\n", " ").Trim();
		return "wg capture path=" + Clean(path) + " name='" + Clean(name) + "' mime='" + Clean(mime)
			+ "' code=" + Clean(code) + " host=" + Clean(host);
	}
	internal static bool DownloadSizeOk(ulong? totalBytes) => !totalBytes.HasValue || totalBytes.Value == 0 || totalBytes.Value <= (ulong)MaxImportBytes;

	/// <summary>
	/// Official FREE Windscribe route (researched 2026-12-30 in Windscribe's own help): the WireGuard/OpenVPN
	/// config generator is paid-only (Pro / Build-A-Plan) and there is no hosted official proxy for a third-party
	/// client (standalone SOCKS5 was shut down in 2022; Proxy Gateway runs on the user's own machine on top of
	/// the official app's tunnel). Free therefore exists only inside Windscribe's own products: the desktop/mobile
	/// app and the browser extension (proxy for that browser only) — 2 GB/month with no account, 10 GB/month with
	/// a confirmed email. RahVPN never impersonates that client: no private API, no session/password, no tunnel of
	/// its own for this route; it only launches the installed official app or opens the official download page.
	/// Pure logic (candidate paths + pick) so fenixtortest covers it; MainForm does the actual launch.
	/// </summary>
	internal static class WindscribeFree
	{
		internal const string DownloadUrl = "https://windscribe.com/download";
		internal const string ChromeExtensionUrl = "https://chromewebstore.google.com/detail/free-vpn-for-chrome-vpn-e/hnmpcagpplmpfojmgmnngilcnanddlhb";
		internal const string ExtensionButton = "افزونهٔ رسمی مرورگر Windscribe (رایگان، فقط همان مرورگر)";
		internal const string ExtensionDesc = "افزونهٔ رسمی کروم فقط ترافیک همان مرورگر را می‌برد (بدون حساب ۲ گیگابایت، با تأیید ایمیل ۱۰ گیگابایت در ماه)؛ برای کل دستگاه برنامهٔ رسمی را وصل کنید.";
		internal const string Desc =
			"رایگان فقط در برنامهٔ رسمی Windscribe و افزونهٔ رسمی مرورگر است: بدون حساب ۲ گیگابایت در ماه، با تأیید ایمیل ۱۰ گیگابایت. " +
			"سازندهٔ کانفیگ فقط برای حساب پولی است و پروکسی رسمی برای برنامهٔ دیگر وجود ندارد؛ راه رمز یا نشست شما را نمی‌بیند و برای این مسیر تونل خودش را بالا نمی‌آورد. " +
			"افزونه فقط ترافیک همان مرورگر را می‌برد؛ برای کل دستگاه برنامهٔ رسمی را وصل کنید و اول اتصال راه را قطع کنید.";
		internal enum Route { OpenOfficialApp, DownloadOfficialApp }
		internal static Route RouteFor(string installedExe) => string.IsNullOrEmpty(installedExe) ? Route.DownloadOfficialApp : Route.OpenOfficialApp;
		internal static string Button(string installedExe) => RouteFor(installedExe) == Route.OpenOfficialApp
			? "باز کردن برنامهٔ رسمی Windscribe (رایگان)" : "دانلود برنامهٔ رسمی Windscribe (رایگان)";
		/// <summary>Where the official Windows app installs (per-machine Program Files, then per-user LocalAppData); empty roots skipped, duplicates removed, order kept.</summary>
		internal static string[] CandidatePaths(string programFiles, string programFilesX86, string localAppData)
		{
			var list = new List<string>();
			foreach (string root in new[] { programFiles, programFilesX86, localAppData })
			{
				if (string.IsNullOrWhiteSpace(root)) continue;
				string path = root.TrimEnd('\\', '/') + "\\Windscribe\\Windscribe.exe";
				if (!list.Contains(path)) list.Add(path);
			}
			return list.ToArray();
		}
		/// <summary>Extra install roots beyond CandidatePaths: per-user Programs folder and ProgramData.</summary>
		internal static string[] ExtraCandidatePaths(string localAppData, string programData)
		{
			var list = new List<string>();
			if (!string.IsNullOrWhiteSpace(localAppData)) list.Add(localAppData.TrimEnd('\\', '/') + "\\Programs\\Windscribe\\Windscribe.exe");
			if (!string.IsNullOrWhiteSpace(programData)) list.Add(programData.TrimEnd('\\', '/') + "\\Windscribe\\Windscribe.exe");
			return list.ToArray();
		}
		/// <summary>Registry App Paths value → exe path: quotes and trailing arguments stripped; only a .exe path counts, else null.</summary>
		internal static string RegistryExeClean(string value)
		{
			string v = (value ?? "").Trim();
			if (v.StartsWith("\"")) { int e = v.IndexOf('"', 1); if (e > 1) v = v.Substring(1, e - 1); }
			int x = v.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
			if (x < 0) return null;
			v = v.Substring(0, x + 4).Trim();
			return v.Length > 4 && v.Contains("\\") ? v : null; // full path only, never a bare name from cwd
		}
		/// <summary>First candidate that exists (exists injected: pure, testable); null = official app not installed.</summary>
		internal static string PickInstalled(string[] candidates, Func<string, bool> exists) =>
			(candidates ?? Array.Empty<string>()).FirstOrDefault(c => !string.IsNullOrEmpty(c) && exists != null && exists(c));
	}

	internal sealed class Peer
	{
		internal string PublicKey, PresharedKey, EndpointHost; internal List<string> AllowedIps; internal int EndpointPort; internal int? KeepAliveSec;
	}

	internal sealed class Config
	{
		internal Source Source; internal string Name, Country, PrivateKey; internal List<string> Addresses, Dns; internal int? Mtu;
		internal List<Peer> Peers; internal long FetchedAtSec, ExpiresAtSec;
		internal string EndpointHost => Peers.FirstOrDefault()?.EndpointHost ?? "";
		internal int EndpointPort => Peers.FirstOrDefault()?.EndpointPort ?? 0;
		string id;
		/// <summary>Stable, non-secret id (FreeConfig.KeyOf idea): source + endpoint + peer public key; 16 hex. Safe to log/store.</summary>
		internal string Id
		{
			get
			{
				if (id != null) return id;
				string s = Source.Id + "|" + EndpointHost.ToLowerInvariant() + ":" + EndpointPort + "|" + (Peers.FirstOrDefault()?.PublicKey ?? "");
				using var sha = SHA256.Create();
				return id = string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(s)).Take(8).Select(b => b.ToString("x2")));
			}
		}
	}

	/// <summary>Config is present when the text was structurally a config; it is usable only when Problems is empty.</summary>
	internal sealed class Result
	{
		internal Config Config; internal List<string> Problems;
		internal bool Ok => Config != null && Problems.Count == 0;
	}

	/// <summary>One fetched/imported file: its text plus what the fetch/import knew about it (file name, country, times).</summary>
	internal sealed class Import
	{
		internal readonly string Text, Name, Country; internal readonly long FetchedAtSec, ExpiresAtSec;
		internal Import(string text, string name = "", string country = "", long fetchedAtSec = 0, long expiresAtSec = 0)
		{ Text = text ?? ""; Name = name ?? ""; Country = country ?? ""; FetchedAtSec = fetchedAtSec; ExpiresAtSec = expiresAtSec; }
	}

	// ───── country ─────
	static readonly HashSet<string> Iso = new(("AD AE AF AG AI AL AM AO AQ AR AS AT AU AW AX AZ BA BB BD BE BF BG BH BI BJ BL BM BN BO BQ BR BS BT BV BW BY BZ " +
		"CA CC CD CF CG CH CI CK CL CM CN CO CR CU CV CW CX CY CZ DE DJ DK DM DO DZ EC EE EG EH ER ES ET FI FJ FK FM FO FR GA GB GD GE GF GG GH GI GL GM GN GP GQ GR GS GT GU GW GY " +
		"HK HM HN HR HT HU ID IE IL IM IN IO IQ IR IS IT JE JM JO JP KE KG KH KI KM KN KP KR KW KY KZ LA LB LC LI LK LR LS LT LU LV LY MA MC MD ME MF MG MH MK ML MM MN MO MP MQ MR MS MT MU MV MW MX MY MZ " +
		"NA NC NE NF NG NI NL NO NP NR NU NZ OM PA PE PF PG PH PK PL PM PN PR PS PT PW PY QA RE RO RS RU RW SA SB SC SD SE SG SH SI SJ SK SL SM SN SO SR SS ST SV SX SY SZ " +
		"TC TD TF TG TH TJ TK TL TM TN TO TR TT TV TW TZ UA UG UM US UY UZ VA VC VE VG VI VN VU WF WS YE YT ZA ZM ZW").Split(' '));
	/// <summary>Country names as they appear in file names / server names (provider wording).</summary>
	static readonly Dictionary<string, string> Names = new()
	{
		["germany"] = "DE", ["netherlands"] = "NL", ["holland"] = "NL", ["france"] = "FR", ["switzerland"] = "CH",
		["canada"] = "CA", ["japan"] = "JP", ["romania"] = "RO", ["norway"] = "NO", ["poland"] = "PL", ["finland"] = "FI",
		["sweden"] = "SE", ["spain"] = "ES", ["italy"] = "IT", ["austria"] = "AT", ["belgium"] = "BE", ["denmark"] = "DK",
		["ireland"] = "IE", ["iceland"] = "IS", ["czechia"] = "CZ", ["czech"] = "CZ", ["hungary"] = "HU", ["portugal"] = "PT",
		["greece"] = "GR", ["turkey"] = "TR", ["singapore"] = "SG", ["australia"] = "AU", ["korea"] = "KR", ["hongkong"] = "HK",
		["kingdom"] = "GB", ["britain"] = "GB", ["england"] = "GB", ["states"] = "US", ["america"] = "US", ["emirates"] = "AE",
		["zealand"] = "NZ", ["luxembourg"] = "LU", ["latvia"] = "LV", ["lithuania"] = "LT", ["estonia"] = "EE",
		["bulgaria"] = "BG", ["croatia"] = "HR", ["slovakia"] = "SK", ["slovenia"] = "SI", ["ukraine"] = "UA",
		["moldova"] = "MD", ["serbia"] = "RS", ["albania"] = "AL", ["mexico"] = "MX", ["brazil"] = "BR", ["india"] = "IN",
		["indonesia"] = "ID", ["philippines"] = "PH", ["thailand"] = "TH", ["vietnam"] = "VN", ["taiwan"] = "TW",
		["kazakhstan"] = "KZ", ["georgia"] = "GE", ["armenia"] = "AM", ["azerbaijan"] = "AZ",
	};
	/// <summary>City / airport tokens providers put in endpoint hosts and file names (fra, ams, zrh, …).</summary>
	static readonly Dictionary<string, string> Cities = new()
	{
		["frankfurt"] = "DE", ["berlin"] = "DE", ["munich"] = "DE", ["fra"] = "DE", ["ber"] = "DE", ["muc"] = "DE",
		["amsterdam"] = "NL", ["ams"] = "NL", ["zurich"] = "CH", ["zrh"] = "CH", ["paris"] = "FR", ["cdg"] = "FR",
		["london"] = "GB", ["lhr"] = "GB", ["lon"] = "GB", ["vienna"] = "AT", ["vie"] = "AT", ["brussels"] = "BE", ["bru"] = "BE",
		["copenhagen"] = "DK", ["cph"] = "DK", ["dublin"] = "IE", ["dub"] = "IE", ["helsinki"] = "FI", ["hel"] = "FI",
		["stockholm"] = "SE", ["sto"] = "SE", ["madrid"] = "ES", ["mad"] = "ES", ["milan"] = "IT", ["mil"] = "IT",
		["warsaw"] = "PL", ["waw"] = "PL", ["prague"] = "CZ", ["prg"] = "CZ", ["budapest"] = "HU", ["bud"] = "HU",
		["lisbon"] = "PT", ["lis"] = "PT", ["athens"] = "GR", ["ath"] = "GR", ["istanbul"] = "TR", ["ist"] = "TR",
		["oslo"] = "NO", ["osl"] = "NO", ["bucharest"] = "RO", ["otp"] = "RO", ["buc"] = "RO", ["riga"] = "LV", ["rix"] = "LV",
		["tallinn"] = "EE", ["tll"] = "EE", ["vilnius"] = "LT", ["vno"] = "LT", ["sofia"] = "BG", ["sof"] = "BG",
		["zagreb"] = "HR", ["zag"] = "HR", ["tokyo"] = "JP", ["nrt"] = "JP", ["tyo"] = "JP", ["osaka"] = "JP",
		["seoul"] = "KR", ["icn"] = "KR", ["sydney"] = "AU", ["syd"] = "AU", ["auckland"] = "NZ", ["akl"] = "NZ",
		["toronto"] = "CA", ["yyz"] = "CA", ["vancouver"] = "CA", ["yvr"] = "CA", ["montreal"] = "CA", ["yul"] = "CA",
		["chicago"] = "US", ["ord"] = "US", ["dallas"] = "US", ["dal"] = "US", ["miami"] = "US", ["mia"] = "US",
		["seattle"] = "US", ["sea"] = "US", ["denver"] = "US", ["den"] = "US", ["atlanta"] = "US", ["atl"] = "US",
		["singapore"] = "SG", ["sin"] = "SG",
	};

	/// <summary>A real country code in upper case ("UK" → "GB"), or null.</summary>
	internal static string CountryCode(string saved)
	{
		string c = (saved ?? "").Trim().ToUpperInvariant();
		string v = c == "UK" ? "GB" : c;
		return Iso.Contains(v) ? v : null;
	}

	/// <summary>Saved pick → "" (auto), "FAST", or a country code; anything else is auto.</summary>
	internal static string NormalizePick(string saved)
	{
		string c = (saved ?? "").Trim().ToUpperInvariant();
		return c == FastestPick ? FastestPick : CountryCode(c) ?? AutoPick;
	}

	static readonly Regex NonLetters = new("[^A-Za-z]+", RegexOptions.CultureInvariant);

	/// <summary>
	/// Country of a config, best evidence first: the fetch/import hint, then the file/server name, then config comments, then the endpoint
	/// host (labels like de-fra-…, city tokens; the TLD label is never read, so "….io" is not a country). A two-letter token in a name /
	/// comment counts only when written in upper case (DE, NL): "my-config" is not Malaysia.
	/// </summary>
	internal static string CountryOf(string hint, string name, IList<string> comments, string endpointHost)
	{
		var h = CountryCode(hint); if (h != null) return h;
		foreach (var text in new[] { name ?? "" }.Concat(comments ?? new string[0]))
		{
			var tokens = NonLetters.Split(text).Where(t => t.Length > 0).ToList();
			foreach (var t in tokens) if (Names.TryGetValue(t.ToLowerInvariant(), out var n)) return n; // names first: "MADE IN GERMANY" is DE
			foreach (var t in tokens) if (Cities.TryGetValue(t.ToLowerInvariant(), out var c)) return c;
			foreach (var t in tokens) if (t.Length == 2 && t == t.ToUpperInvariant() && CountryCode(t) is string cc) return cc;
		}
		string host = (endpointHost ?? "").Trim().Trim('[', ']');
		if (host.Length > 0 && !IsIp(host))
		{
			var labels = host.Split('.'); // last label is the TLD, never a country
			foreach (var t in labels.Take(Math.Max(0, labels.Length - 1)).SelectMany(l => l.Split('-', '_')).Where(t => t.Length > 0))
			{
				string bare = t.ToLowerInvariant().TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9'); // de1 / fra2 → de / fra
				if (bare.Length == 2 && CountryCode(bare) is string cc) return cc;
				if (Cities.TryGetValue(bare, out var c)) return c;
				if (Names.TryGetValue(bare, out var n)) return n;
			}
		}
		return null;
	}

	// ───── keys / addresses ─────
	/// <summary>A WireGuard key: base64 of exactly 32 bytes (44 chars, one '=' pad).</summary>
	internal static bool IsKey(string s)
	{
		if (s == null || s.Length != 44 || !s.EndsWith("=") || s[42] == '=') return false;
		for (int i = 0; i < 43; i++) if (B64(s[i]) < 0) return false;
		try { return Convert.FromBase64String(s).Length == 32; } catch { return false; }
	}
	static int B64(char c) => c >= 'A' && c <= 'Z' ? c - 'A' : c >= 'a' && c <= 'z' ? c - 'a' + 26 : c >= '0' && c <= '9' ? c - '0' + 52 : c == '+' ? 62 : c == '/' ? 63 : -1;

	internal static bool IsIpv4(string s)
	{
		var p = (s ?? "").Split('.'); if (p.Length != 4) return false;
		return p.All(x => x.Length > 0 && x.Length <= 3 && x.All(ch => ch >= '0' && ch <= '9') && (x.Length == 1 || x[0] != '0') && int.Parse(x) <= 255);
	}
	internal static bool IsIpv6(string s)
	{
		if (string.IsNullOrEmpty(s) || s.Count(ch => ch == ':') < 2) return false;
		var halves = s.Split(new[] { "::" }, StringSplitOptions.None); if (halves.Length > 2) return false;
		int groups = 0;
		foreach (var half in halves)
		{
			if (half.Length == 0) continue;
			foreach (var g in half.Split(':'))
			{
				if (g.Contains('.')) { if (!IsIpv4(g)) return false; groups += 2; }
				else { if (g.Length == 0 || g.Length > 4 || !g.All(Uri.IsHexDigit)) return false; groups++; }
			}
		}
		return halves.Length == 2 ? groups < 8 : groups == 8;
	}
	internal static bool IsIp(string s) => IsIpv4(s) || IsIpv6(s);

	/// <summary>"10.0.0.2/32" / "fd00::2/128" → true. A bare address (no prefix) is not a config address.</summary>
	internal static bool IsCidr(string s)
	{
		s ??= ""; int slash = s.LastIndexOf('/'); if (slash <= 0) return false;
		string addr = s.Substring(0, slash), prefix = s.Substring(slash + 1);
		if (prefix.Length == 0 || prefix.Length > 3 || !prefix.All(ch => ch >= '0' && ch <= '9')) return false;
		int n = int.Parse(prefix);
		return IsIpv4(addr) ? n <= 32 : IsIpv6(addr) && n <= 128;
	}

	/// <summary>0.0.0.0/0 (v6=false) or ::/0 in any spelling ("0.0.0.0/00", "0:0:0:0:0:0:0:0/0").</summary>
	static bool IsDefaultRoute(string cidr, bool v6)
	{
		if (!IsCidr(cidr) || int.Parse(cidr.Substring(cidr.LastIndexOf('/') + 1)) != 0) return false;
		string addr = cidr.Substring(0, cidr.LastIndexOf('/'));
		return v6 ? IsIpv6(addr) && addr.Replace(":", "").Trim('0').Length == 0 : addr == "0.0.0.0";
	}

	static bool IsHost(string s)
	{
		if (IsIp(s)) return true;
		if (string.IsNullOrEmpty(s) || s.Length > 253 || s.StartsWith(".") || s.EndsWith(".") || s.Contains("..")) return false;
		return s.Split('.').All(l => l.Length > 0 && l.Length <= 63 && !l.StartsWith("-") && !l.EndsWith("-")
			&& l.All(ch => ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z' || ch >= '0' && ch <= '9' || ch == '-'));
	}

	/// <summary>"host:port" / "[v6]:port" → (host, port), or null.</summary>
	internal static (string Host, int Port)? EndpointOf(string s)
	{
		string v = (s ?? "").Trim(); if (v.Length == 0) return null;
		string host, portText;
		if (v.StartsWith("["))
		{
			int close = v.IndexOf(']'); if (close <= 1 || close + 1 >= v.Length || v[close + 1] != ':') return null;
			host = v.Substring(1, close - 1); portText = v.Substring(close + 2);
			if (!IsIpv6(host)) return null;
		}
		else
		{
			int c = v.LastIndexOf(':'); if (c <= 0) return null;
			host = v.Substring(0, c); portText = v.Substring(c + 1);
			if (!IsHost(host)) return null;
		}
		if (portText.Length == 0 || portText.Length > 5 || !portText.All(ch => ch >= '0' && ch <= '9')) return null;
		int port = int.Parse(portText);
		return port >= 1 && port <= 65535 ? (host, port) : null;
	}

	// ───── parse / validate ─────
	static List<string> SplitList(string v) => v == null ? new List<string>() : v.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();

	/// <summary>
	/// Parse one .conf. Unknown keys are ignored (providers add their own), a repeated key in a section is a problem, and the result is usable
	/// only with no problems: a real key pair, interface addresses, DNS that are IPs, no Pre/PostUp scripts, one peer that is a full-tunnel
	/// exit (AllowedIPs covering 0.0.0.0/0, and ::/0 when the interface has an IPv6 address) — a split config would leak traffic outside the
	/// exit, so it is refused rather than silently used.
	/// </summary>
	internal static Result Parse(string text, Source source, string nameHint = "", string countryHint = "", long fetchedAtSec = 0, long expiresAtSec = 0)
	{
		var problems = new List<string>();
		if (string.IsNullOrWhiteSpace(text)) return new Result { Problems = new List<string> { "empty config" } };
		var sections = new List<(string Name, Dictionary<string, string> Keys)>();
		var comments = new List<string>();
		Dictionary<string, string> current = null;
		foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
		{
			string line = raw.Trim().TrimEnd('\r');
			if (line.Length == 0) continue;
			if (line.StartsWith("#") || line.StartsWith(";")) { comments.Add(line.Substring(1).Trim()); continue; }
			if (line.StartsWith("[") && line.EndsWith("]")) { current = new Dictionary<string, string>(); sections.Add((line.Substring(1, line.Length - 2).Trim().ToLowerInvariant(), current)); continue; }
			int eq = line.IndexOf('=');
			if (current == null || eq <= 0) { problems.Add("bad line: " + Cut(Redact(line), 60)); continue; }
			string key = line.Substring(0, eq).Trim().ToLowerInvariant(), value = line.Substring(eq + 1).Trim();
			int hash = value.IndexOf(" #"); if (hash >= 0) value = value.Substring(0, hash).Trim(); // inline comment
			if (current.ContainsKey(key)) problems.Add("duplicate " + key);
			current[key] = value;
		}
		var ifaces = sections.Where(x => x.Name == "interface").Select(x => x.Keys).ToList();
		var peerMaps = sections.Where(x => x.Name == "peer").Select(x => x.Keys).ToList();
		if (ifaces.Count != 1) problems.Add(ifaces.Count == 0 ? "no [Interface]" : "more than one [Interface]");
		if (peerMaps.Count == 0) problems.Add("no [Peer]");
		if (peerMaps.Count > 1) problems.Add("more than one [Peer]"); // provider configs are single-peer; xray routes everything through it
		if (ifaces.Count == 0 || peerMaps.Count == 0) return new Result { Problems = problems };
		var iface = ifaces[0];

		iface.TryGetValue("privatekey", out var privateKey); privateKey ??= "";
		if (!IsKey(privateKey)) problems.Add("bad PrivateKey");
		iface.TryGetValue("address", out var addrText); var addresses = SplitList(addrText);
		if (addresses.Count == 0) problems.Add("no Address");
		foreach (var a in addresses) if (!IsCidr(a)) problems.Add("bad Address " + a);
		iface.TryGetValue("dns", out var dnsText); var dns = SplitList(dnsText);
		foreach (var d in dns) if (!IsIp(d)) problems.Add("bad DNS " + d);
		int? mtu = null;
		if (iface.TryGetValue("mtu", out var mtuText)) { if (int.TryParse(mtuText, out int m) && m >= 576 && m <= 9000) mtu = m; else problems.Add("bad MTU " + mtuText); }
		foreach (var script in new[] { "preup", "postup", "predown", "postdown" })
			if (iface.ContainsKey(script)) problems.Add("script key " + script + " is not supported"); // an imported config must never run code
		if (iface.TryGetValue("listenport", out var listen) && (!int.TryParse(listen, out int lp) || lp < 0 || lp > 65535)) problems.Add("bad ListenPort " + listen);

		bool hasV6 = addresses.Any(a => IsIpv6(a.Split('/')[0]));
		var peers = new List<Peer>();
		foreach (var p in peerMaps)
		{
			p.TryGetValue("publickey", out var pub); pub ??= "";
			if (!IsKey(pub)) problems.Add("bad PublicKey");
			p.TryGetValue("presharedkey", out var psk);
			if (psk != null && !IsKey(psk)) problems.Add("bad PresharedKey");
			p.TryGetValue("allowedips", out var allowedText); var allowed = SplitList(allowedText);
			if (allowed.Count == 0) problems.Add("no AllowedIPs");
			foreach (var a in allowed) if (!IsCidr(a)) problems.Add("bad AllowedIPs " + a);
			if (allowed.Count > 0 && !allowed.Any(a => IsDefaultRoute(a, false))) problems.Add("AllowedIPs is not a full tunnel (no 0.0.0.0/0)");
			if (hasV6 && allowed.Count > 0 && !allowed.Any(a => IsDefaultRoute(a, true))) problems.Add("AllowedIPs is not a full tunnel (no ::/0)");
			p.TryGetValue("endpoint", out var epText);
			var ep = EndpointOf(epText);
			if (ep == null) problems.Add("bad Endpoint " + Cut(Redact(epText ?? ""), 60));
			int? ka = null;
			if (p.TryGetValue("persistentkeepalive", out var kaText)) { if (int.TryParse(kaText, out int k) && k >= 0 && k <= 3600) ka = k; else problems.Add("bad PersistentKeepalive " + kaText); }
			peers.Add(new Peer { PublicKey = pub, PresharedKey = psk, AllowedIps = allowed, EndpointHost = ep?.Host ?? "", EndpointPort = ep?.Port ?? 0, KeepAliveSec = ka });
		}
		string name = CleanName(nameHint); if (name.Length == 0) name = peers.FirstOrDefault()?.EndpointHost ?? "";
		var cfg = new Config
		{
			Source = source, Name = name, Country = CountryOf(countryHint, nameHint, comments, peers.FirstOrDefault()?.EndpointHost),
			PrivateKey = privateKey, Addresses = addresses, Dns = dns, Mtu = mtu, Peers = peers, FetchedAtSec = fetchedAtSec,
			ExpiresAtSec = expiresAtSec > 0 ? expiresAtSec : ExpiryOf(comments),
		};
		return new Result { Config = cfg, Problems = problems };
	}

	static string Cut(string s, int n) => s.Length <= n ? s : s.Substring(0, n);

	/// <summary>File name → display name: no folder, no .conf, no path separators left to confuse a log or a settings file.</summary>
	internal static string CleanName(string nameHint)
	{
		string s = nameHint ?? "";
		s = s.Substring(s.LastIndexOf('/') + 1); s = s.Substring(s.LastIndexOf('\\') + 1);
		if (s.EndsWith(".conf", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 5);
		return Cut(s.Trim(), 80);
	}

	/// <summary>Every usable config of a batch, duplicates removed by Config.Id (the newest fetch of the same server wins), in input order.</summary>
	internal static List<Config> ParseAll(IEnumerable<Import> imports, Source source)
	{
		var byId = new List<Config>();
		foreach (var imp in imports ?? new Import[0])
		{
			var r = Parse(imp.Text, source, imp.Name, imp.Country, imp.FetchedAtSec, imp.ExpiresAtSec);
			if (!r.Ok) continue;
			int i = byId.FindIndex(c => c.Id == r.Config.Id);
			if (i < 0) byId.Add(r.Config); else if (r.Config.FetchedAtSec >= byId[i].FetchedAtSec) byId[i] = r.Config;
		}
		return byId;
	}

	static readonly Regex Date = new(@"(20\d\d)-(\d\d)-(\d\d)", RegexOptions.CultureInvariant);
	/// <summary>"# Expires: 2027-01-31" / "# Valid until 2027-01-31" comment → that day 00:00 UTC in unix seconds, else 0.</summary>
	internal static long ExpiryOf(IEnumerable<string> comments)
	{
		foreach (var c in comments ?? new string[0])
		{
			string low = c.ToLowerInvariant();
			if (!low.Contains("expir") && !low.Contains("valid until") && !low.Contains("valid to")) continue;
			var m = Date.Match(c); if (!m.Success) continue;
			int y = int.Parse(m.Groups[1].Value), mo = int.Parse(m.Groups[2].Value), d = int.Parse(m.Groups[3].Value);
			if (mo < 1 || mo > 12 || d < 1 || d > DateTime.DaysInMonth(y, mo)) continue;
			return new DateTimeOffset(y, mo, d, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
		}
		return 0;
	}

	// ───── expiry / refresh ─────
	internal static bool Expired(Config c, long nowSec) => c.ExpiresAtSec > 0 && nowSec >= c.ExpiresAtSec;

	/// <summary>Time to get fresh configs from the official site (or a new import)? Expiry within the lead, no expiry and older than MaxAgeSec, or age unknown.</summary>
	internal static bool RefreshDue(Config c, long nowSec, long leadSec = RefreshLeadSec) =>
		c.ExpiresAtSec > 0 ? nowSec >= c.ExpiresAtSec - leadSec : c.FetchedAtSec > 0 ? nowSec - c.FetchedAtSec >= MaxAgeSec : true;
	internal static bool RefreshDue(IList<Config> configs, long nowSec) => configs == null || configs.Count == 0 || configs.Any(c => RefreshDue(c, nowSec));

	// ───── pick ─────
	/// <summary>
	/// Usable configs in connect order for a pick ("", "FAST", or a country code): expired and Iranian-exit configs are out (an IR exit is
	/// no exit), a chosen country is matched exactly — never silently replaced by another country — and measured configs (rttMs by Id)
	/// come first, fastest first; unmeasured ones keep input order after them. First = the pick, the next Backups = backups.
	/// </summary>
	internal static List<Config> Ranked(IList<Config> configs, string pick, IDictionary<string, int> rttMs = null, long nowSec = 0)
	{
		string want = NormalizePick(pick);
		return (configs ?? new Config[0])
			.Where(c => c.Peers.Count > 0 && c.Country != "IR" && (nowSec <= 0 || !Expired(c, nowSec)) && (want == AutoPick || want == FastestPick || c.Country == want))
			.Select((c, i) => (c, i))
			.OrderBy(x => rttMs != null && rttMs.TryGetValue(x.c.Id, out int ms) && ms >= 0 ? ms : int.MaxValue).ThenBy(x => x.i)
			.Select(x => x.c).ToList();
	}
	internal static Config Pick(IList<Config> configs, string pick, IDictionary<string, int> rttMs = null, long nowSec = 0) => Ranked(configs, pick, rttMs, nowSec).FirstOrDefault();

	/// <summary>Countries actually present (for the country picker beside the method), sorted; unknown-country configs add none.</summary>
	internal static List<string> Countries(IEnumerable<Config> configs) =>
		(configs ?? new Config[0]).Select(c => c.Country).Where(c => c != null && c != "IR").Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();

	// ───── UI texts (Android ModeUiPlan) ─────
	/// <summary>Pasted text must at least have [Interface] and [Peer]; the full check is Parse.</summary>
	internal static string PasteError(string text)
	{
		string s = (text ?? "").ToLowerInvariant();
		if (string.IsNullOrWhiteSpace(s)) return "متن کانفیگ WireGuard را بچسبانید";
		if (!s.Contains("[interface]") || !s.Contains("[peer]")) return "این متن کانفیگ WireGuard نیست (بخش [Interface] و [Peer] ندارد)";
		return null;
	}
	internal static bool ImportSizeOk(long bytes) => bytes >= 1 && bytes <= MaxImportBytes;

	/// <summary>Imported configs summary: count and countries (never a key or a server address).</summary>
	internal static string ImportSummary(int count, IEnumerable<string> countries)
	{
		if (count <= 0) return "هنوز کانفیگی گرفته نشده است؛ از سایت رسمی بگیرید";
		var cs = (countries ?? new string[0]).Select(CountryCode).Where(c => c != null).Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
		return count + " کانفیگ آمادهٔ اتصال" + (cs.Count == 0 ? "" : " (" + string.Join("، ", cs) + ")");
	}

	/// <summary>Country options: auto / fastest + the countries that really have a config; the saved pick always stays in the list.</summary>
	internal static Opt[] CountryOptions(IEnumerable<string> countries, string saved, Func<string, string> nameOf)
	{
		string cur = NormalizePick(saved);
		var codes = (countries ?? new string[0]).Select(CountryCode).Where(c => c != null).Concat(cur.Length == 2 ? new[] { cur } : new string[0])
			.Distinct().OrderBy(c => c, StringComparer.Ordinal).ToList();
		var list = new List<Opt>
		{
			new(AutoPick, "خودکار (پیشنهادی)", "بهترین کانفیگ گرفته‌شده، هر کشوری"),
			new(FastestPick, "سریع‌ترین", "کمترین تأخیر اندازه‌گیری‌شده میان کانفیگ‌ها"),
		};
		foreach (var cc in codes) { string n = nameOf?.Invoke(cc) ?? cc; list.Add(new Opt(cc, n + " (" + cc + ")", "فقط کانفیگ‌های " + n)); }
		return list.ToArray();
	}

	/// <summary>Button that opens the in-app official-site window (Android «باز کردن سایت رسمی …»).</summary>
	internal static string SiteButton(Source s) => s == Source.Windscribe
		? "Windscribe: رایگان یا پولی؟ (کانفیگ فقط Pro/Build-A-Plan)" : "باز کردن سایت رسمی " + s.Title;
	/// <summary>Field 2026-12-31: free Windscribe landed on the locked Pro generator. The site button must ask the plan
	/// first: free goes to the official app/extension route, only paid (Pro/Build-A-Plan) may open the generator.</summary>
	internal enum WindscribePlan { Free, Paid, Cancel }
	internal static WindscribePlan WindscribePlanChoice(string choice) => choice switch
	{ "free" => WindscribePlan.Free, "paid" => WindscribePlan.Paid, _ => WindscribePlan.Cancel };
	internal const string WindscribePlanTitle = "حساب Windscribe شما چیست؟";
	internal const string WindscribePlanText =
		"سازندهٔ کانفیگ Windscribe فقط برای حساب پولی (Pro یا Build-A-Plan) است و برای حساب رایگان قفل است.\n\n" +
		"رایگان: برنامهٔ رسمی Windscribe باز می‌شود و همان‌جا وصل می‌شوید (بدون حساب ۲ گیگابایت، با تأیید ایمیل ۱۰ گیگابایت در ماه).\n" +
		"پولی: سازندهٔ کانفیگ سایت رسمی باز می‌شود تا کانفیگ داخل RahVPN گرفته شود.";
	/// <summary>Steps shown in the official-site window: own account, provider generator, many downloads, window stays open.</summary>
	internal static string SiteSteps(Source s) =>
		"۱) در سایت رسمی " + s.Title + " با حساب خودتان وارد شوید (اگر سایت باز نشد، اول RahVPN را با روش دیگری مثل «خودکار» وصل کنید).\n" +
		"۲) فقط در بخش سازندهٔ کانفیگ WireGuard نام و پلتفرم و کشور/سرور را انتخاب کنید، " + CreateDownloadHint + "؛ هر دانلود خودش به RahVPN اضافه می‌شود و پنجره بسته نمی‌شود، می‌توانید چند کانفیگ پشت سر هم بگیرید." +
		(s == Source.Proton ? " دکمه‌های Download فهرست سرورها (مثل CA-FREE) کانفیگ OpenVPN هستند و به درد این روش نمی‌خورند؛ از بخش WireGuard configuration بگیرید." : "") + "\n" +
		"۳) " + s.FreeNote + (s == Source.Windscribe ? " اگر صفحهٔ قفل Pro را می‌بینید حسابتان رایگان است؛ این پنجره را ببندید و «مسیر رایگان رسمی» را بزنید." : "") + ". ورود با گوگل/اپل داخل برنامه ممکن نیست (خودشان اجازه نمی‌دهند)؛ با ایمیل و رمز وارد شوید یا «مرورگر خارجی» را بزنید.\n" +
		"بعد از اولین دانلود موفق نوار کوچکی بالای پنجره می‌آید: یا بیشتر دانلود کنید، یا با دکمهٔ برگشت/بستن پنجره با کانفیگ‌های آماده به RahVPN برگردید. رمز شما در RahVPN ذخیره نمی‌شود.";
	/// <summary>Google / Apple sign-in inside an embedded web view is blocked by Google/Apple themselves (Android OfficialSitePlan.socialBlocked parity); no UA is spoofed to get around it.</summary>
	internal static bool SocialBlocked(string url)
	{
		if (!Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u) || u.Scheme != "https") return false;
		string h = u.Host.ToLowerInvariant();
		return h == "accounts.google.com" || h.EndsWith(".accounts.google.com", StringComparison.Ordinal)
			|| h == "appleid.apple.com" || h.EndsWith(".appleid.apple.com", StringComparison.Ordinal);
	}
	/// <summary>Clear Persian line for a blocked Google/Apple sign-in: own email/password here, or the external-browser button (which cannot hand a config back, so sign-in there only helps if the account then has a password).</summary>
	internal static string SocialText(Source s) =>
		"ورود با گوگل/اپل داخل برنامه ممکن نیست (خودشان اجازه نمی‌دهند). با ایمیل/نام کاربری و رمز " + s.Title + " همین‌جا وارد شوید؛ " +
		"اگر حسابتان فقط با گوگل ساخته شده، «مرورگر خارجی» را بزنید و آن‌جا برای حسابتان رمز بگذارید، بعد همین‌جا با آن رمز وارد شوید تا کانفیگ خودش گرفته شود.";
	/// <summary>Log / status line after a captured or imported batch: n = WgStore.Add result (-1 = nothing usable in it).</summary>
	/// <summary>First Create, then Download — the one hint every guide/status/log line uses (field: users pressed Download before Create).</summary>
	internal const string CreateDownloadHint = "اول «Create/ساخت» و بعد «Download/دانلود» را بزنید";
	internal static string ImportedText(Source s, int n, string firstProblem = null) =>
		n == -2 ? s.Title + ": ذخیره‌گاه کانفیگ خوانا نیست و دست نخورد؛ کانفیگ گرفته‌شده ذخیره نشد — اول از تنظیمات «حذف همهٔ کانفیگ‌ها» را بزنید، بعد دوباره در سایت رسمی " + CreateDownloadHint
		: n < 0 && firstProblem == "openvpn-config" ? OpenVpnText(s)
		: n < 0 ? "این دانلود کانفیگ WireGuard معتبری نبود" + (string.IsNullOrEmpty(firstProblem) ? "" : " (" + firstProblem + ")") + "؛ دوباره در سازندهٔ کانفیگ " + CreateDownloadHint
			: s.Title + ": کانفیگ خودش گرفته و اضافه شد؛ حالا " + n + " کانفیگ آمادهٔ اتصال است؛ می‌توانید باز هم دانلود کنید یا به RahVPN برگردید";
	/// <summary>Field 2026-12-31: Proton server-list Download buttons serve OpenVPN configs (first line
	/// "client", then dev tun / remote …), not WireGuard — Parse said only "bad line: client". Detect that
	/// shape so the user is told to use the WireGuard configuration section instead of retrying blindly.
	/// A text with [Interface] is never OpenVPN here.</summary>
	internal static bool LooksOpenVpn(string text)
	{
		if (string.IsNullOrWhiteSpace(text)) return false;
		bool client = false, marker = false;
		foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
		{
			string line = raw.Trim().TrimEnd('\r').ToLowerInvariant();
			if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
			if (line == "[interface]") return false;
			if (line == "client") client = true;
			else if (line.StartsWith("dev tun") || line.StartsWith("dev tap") || line.StartsWith("remote ")
				|| line.StartsWith("proto ") || line == "<ca>" || line.StartsWith("auth-user-pass")) marker = true;
		}
		return client && marker;
	}
	internal static string OpenVpnText(Source s) =>
		"این دانلود کانفیگ OpenVPN بود، نه WireGuard (دکمه‌های Download فهرست سرورها) و اضافه نشد؛ در بخش WireGuard configuration سایت " + s.Title + " " + CreateDownloadHint + "؛ پنجره باز می‌ماند";
	/// <summary>Small banner after the first successful download (window stays open for more).</summary>
	internal const string ReturnButton = "برگشت به RahVPN (کانفیگ‌ها آماده‌اند)";
	/// <summary>Scroll the official page to its WireGuard configuration section (Proton Downloads
	/// opens on the OpenVPN server list; its Download buttons serve .ovpn, field 2026-12-31).
	/// Scroll only: reads no input, no password, no page content back.</summary>
	internal const string WireGuardScrollJs =
		"(()=>{const els=[...document.querySelectorAll('h1,h2,h3,section,div')];" +
		"const el=els.find(e=>/wireguard configuration/i.test(e.textContent||'')&&(e.textContent||'').length<400)" +
		"||document.getElementById('wireguard-configuration');" +
		"if(el){el.scrollIntoView({block:'start'});return 'wg'}return 'miss'})()";
	internal static string BannerText(Source s, int addedThisWindow, int total) =>
		"✓ " + addedThisWindow + " کانفیگ " + s.Title + " دانلود و به RahVPN اضافه شد (مجموع آماده: " + total + "). می‌توانید باز هم دانلود کنید، یا برگردید.";
	/// <summary>First problem of the first unusable text (log-safe: Parse problems never hold a key).</summary>
	internal static string FirstProblem(Source s, IEnumerable<Import> imports) =>
		(imports ?? new Import[0]).Any(i => LooksOpenVpn(i.Text)) ? "openvpn-config"
		: (imports ?? new Import[0]).Select(i => Parse(i.Text, s, i.Name)).Where(r => !r.Ok).Select(r => r.Problems.FirstOrDefault()).FirstOrDefault(p => p != null);

	// ───── OpenVPN configs (Proton/Windscribe server-list downloads, .ovpn) ─────
	/// <summary>Parsed OpenVPN client config: remote host/port, proto (udp/tcp), auth shape.
	/// RahVPN has no OpenVPN engine (xray/sing-box cannot speak it; Proton Stealth/WireGuard-TCP and
	/// IKEv2 likewise need the official client), so these configs are captured, stored encrypted and
	/// handed to the official OpenVPN app for connection — never silently dropped or misparsed as WG.</summary>
	internal sealed class OvpnConfig
	{
		internal string Name, RemoteHost, Proto; internal int RemotePort; internal bool AuthUserPass, HasCa;
		internal string Id => (RemoteHost ?? "").ToLowerInvariant() + ":" + RemotePort + "/" + Proto;
	}
	internal static OvpnConfig ParseOvpn(string text, string nameHint = "")
	{
		if (!LooksOpenVpn(text)) return null;
		var c = new OvpnConfig { Name = CleanName(nameHint), Proto = "udp", RemotePort = 1194 };
		foreach (var raw in text.TrimStart('\uFEFF').Split('\n'))
		{
			string line = raw.Trim().TrimEnd('\r');
			string low = line.ToLowerInvariant();
			if (low.StartsWith("remote ")) { var f = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries); if (f.Length >= 2) c.RemoteHost = f[1]; if (f.Length >= 3 && int.TryParse(f[2], out int rp) && rp >= 1 && rp <= 65535) c.RemotePort = rp; if (f.Length >= 4) c.Proto = f[3].ToLowerInvariant().StartsWith("tcp") ? "tcp" : "udp"; }
			else if (low.StartsWith("proto ")) c.Proto = low.Contains("tcp") ? "tcp" : "udp";
			else if (low.StartsWith("auth-user-pass")) c.AuthUserPass = true;
			else if (low == "<ca>") c.HasCa = true;
		}
		return string.IsNullOrEmpty(c.RemoteHost) ? null : c;
	}
	internal static string OvpnSavedText(Source s, int total) =>
		s.Title + ": کانفیگ OpenVPN گرفته و ذخیره شد (مجموع OpenVPN: " + total + ")؛ اتصال OpenVPN با برنامهٔ رسمی OpenVPN انجام می‌شود و نام کاربری/رمز OpenVPN حساب " + s.Title + " را همان‌جا می‌خواهد. برای اتصال داخل RahVPN از بخش WireGuard configuration کانفیگ WireGuard بگیرید؛ پنجره باز می‌ماند و می‌توانید باز هم دانلود کنید";
	internal static string OvpnSummary(OvpnConfig c) => "openvpn " + c.RemoteHost + ":" + c.RemotePort + "/" + c.Proto + " auth=" + (c.AuthUserPass ? "userpass" : "cert");

	// ───── redaction / log summary ─────
	static readonly Regex SecretLine = new(@"(?im)^(\s*(?:PrivateKey|PresharedKey|Password|Token|Secret)\s*=\s*).*$", RegexOptions.CultureInvariant);
	static readonly Regex SecretJson = new(@"(?i)(""(?:secretKey|privateKey|preSharedKey|presharedKey|password|token)""\s*:\s*"")[^""]*("")", RegexOptions.CultureInvariant);
	static readonly Regex BareKey = new(@"[A-Za-z0-9+/]{43}=", RegexOptions.CultureInvariant);
	static readonly Regex SecretQuery = new(@"(?i)([?&](?:token|password|secret|key)=)[^&\s""']*", RegexOptions.CultureInvariant);

	/// <summary>
	/// Anything that might reach a log, with secrets removed: PrivateKey/PresharedKey/password/token lines, the same fields in JSON (an xray
	/// config), token= in a URL, and any bare WireGuard-shaped key (43 base64 chars + '='). Endpoints, countries and error text survive.
	/// </summary>
	internal static string Redact(string text)
	{
		if (string.IsNullOrEmpty(text)) return "";
		string s = SecretLine.Replace(text, m => m.Groups[1].Value + "***");
		s = SecretJson.Replace(s, m => m.Groups[1].Value + "***" + m.Groups[2].Value);
		s = SecretQuery.Replace(s, m => m.Groups[1].Value + "***");
		return BareKey.Replace(s, "***");
	}

	/// <summary>One log-safe line about a config: no keys, no addresses of the user, just where it exits.</summary>
	internal static string Summary(Config c) =>
		c.Source.Id + " " + (c.Country ?? "??") + " " + c.EndpointHost + ":" + c.EndpointPort + " mtu=" + (c.Mtu ?? DefaultMtu) + " dns=" + c.Dns.Count + " id=" + c.Id;

	// ───── xray ─────
	/// <summary>JSON string literal.</summary>
	internal static string J(string s)
	{
		var sb = new StringBuilder("\"");
		foreach (char ch in s ?? "")
			sb.Append(ch == '"' ? "\\\"" : ch == '\\' ? "\\\\" : ch == '\n' ? "\\n" : ch == '\r' ? "\\r" : ch == '\t' ? "\\t" : ch < ' ' ? "\\u" + ((int)ch).ToString("x4") : ch.ToString());
		return sb.Append('"').ToString();
	}

	/// <summary>
	/// Xray WireGuard outbound for a validated config (BpbWarp.WgOutbound shape), or null when not usable. Contains the private key: hand it
	/// to the engine, never to a log (Redact masks it). endpointIp (Windows): the peer's IPv4 resolved before the TUN exists, used instead
	/// of the host name so xray never asks the TUN-hijacked system DNS. uplinkPort &gt; 0 dials the peer through that SOCKS port.
	/// </summary>
	internal static string XrayOutbound(Config c, string tag, int uplinkPort = 0, string endpointIp = null)
	{
		if (c == null || c.Peers.Count == 0 || !IsKey(c.PrivateKey) || c.Addresses.Count == 0) return null;
		if (c.Peers.Any(p => !IsKey(p.PublicKey) || p.EndpointPort < 1 || p.EndpointPort > 65535 || p.EndpointHost.Length == 0)) return null;
		string host0 = endpointIp != null && IsIpv4(endpointIp) ? endpointIp : null;
		string peers = string.Join(",", c.Peers.Select((p, i) =>
		{
			string h = i == 0 && host0 != null ? host0 : p.EndpointHost;
			string ep = IsIpv6(h) ? "[" + h + "]:" + p.EndpointPort : h + ":" + p.EndpointPort;
			return "{\"publicKey\":" + J(p.PublicKey) + (p.PresharedKey != null ? ",\"preSharedKey\":" + J(p.PresharedKey) : "")
				+ ",\"endpoint\":" + J(ep) + ",\"keepAlive\":" + KeepAlive(p.KeepAliveSec) + "}";
		}));
		string outbound = "{\"protocol\":\"wireguard\",\"tag\":" + J(tag) + ",\"settings\":{\"secretKey\":" + J(c.PrivateKey)
			+ ",\"address\":[" + string.Join(",", c.Addresses.Select(J)) + "]"
			+ ",\"peers\":[" + peers + "],\"mtu\":" + (c.Mtu ?? DefaultMtu) + ",\"noKernelTun\":true,\"domainStrategy\":\"ForceIPv4\"}}";
		return uplinkPort > 0 ? "{\"proxySettings\":{\"tag\":\"uplink\",\"transportLayer\":true}," + outbound.Substring(1) : outbound;
	}

	/// <summary>
	/// Whole engine config: SOCKS on port → the WireGuard outbound, DNS from the provider config when it has any (else 1.1.1.1), plus the
	/// uplink SOCKS outbound when uplinkPort &gt; 0. Null when the config or a port is unusable.
	/// </summary>
	internal static string XrayConfig(Config c, int port, int uplinkPort = 0, string endpointIp = null)
	{
		if (port < 1 || port > 65535 || uplinkPort < 0 || uplinkPort > 65535 || uplinkPort == port) return null;
		string outbound = XrayOutbound(c, c?.Source?.Id ?? "wg", uplinkPort, endpointIp);
		if (outbound == null) return null;
		var dns = c.Dns.Count > 0 ? c.Dns : new List<string> { "1.1.1.1" };
		return "{\"log\":{\"loglevel\":\"warning\",\"access\":\"none\"},"
			+ "\"dns\":{\"servers\":[" + string.Join(",", dns.Select(J)) + "],\"queryStrategy\":\"UseIPv4\"},"
			+ "\"inbounds\":[{\"listen\":\"127.0.0.1\",\"port\":" + port + ",\"protocol\":\"socks\",\"settings\":{\"udp\":true,\"auth\":\"noauth\"},\"tag\":\"socks-in\"}],"
			+ "\"outbounds\":[" + outbound
			+ (uplinkPort > 0 ? ",{\"protocol\":\"socks\",\"tag\":\"uplink\",\"settings\":{\"servers\":[{\"address\":\"127.0.0.1\",\"port\":" + uplinkPort + "}]}}" : "")
			+ "]}";
	}

	/// <summary>The peer's IPv4 as an «x/32» route kept outside the TUN (GhostPlan.PeerExclude idea); null for a host name / IPv6.</summary>
	internal static string PeerExclude(string ip) => IsIpv4(ip) ? ip + "/32" : null;

	// ───── store (Android WgStore pure core: usable imports only, newest fetch of a server wins, length-prefixed blob) ─────
	/// <summary>Only the imports Parse accepts, duplicates by config id removed (newest fetch wins; its first position is kept).</summary>
	internal static List<Import> UsableImports(Source source, IEnumerable<Import> imports)
	{
		var ids = new List<string>(); var outp = new List<Import>(); var at = new List<long>();
		foreach (var imp in imports ?? new Import[0])
		{
			var r = Parse(imp.Text, source, imp.Name, imp.Country, imp.FetchedAtSec, imp.ExpiresAtSec);
			if (!r.Ok) continue;
			int i = ids.IndexOf(r.Config.Id);
			if (i < 0) { ids.Add(r.Config.Id); outp.Add(imp); at.Add(imp.FetchedAtSec); }
			else if (imp.FetchedAtSec >= at[i]) { outp[i] = imp; at[i] = imp.FetchedAtSec; }
		}
		return outp;
	}
	/// <summary>old + new merged with the same rule (manual import / one generator download at a time).</summary>
	internal static List<Import> MergeImports(Source source, IEnumerable<Import> old, IEnumerable<Import> add) => UsableImports(source, (old ?? new Import[0]).Concat(add ?? new Import[0]));

	// RAHWG1\n<count>\n then per import: name\tcountry\tfetchedAt\texpiresAt\ttextLength\n<text>\n  (same as Android)
	internal static string EncodeImports(IList<Import> imports)
	{
		var sb = new StringBuilder("RAHWG1\n").Append(imports.Count).Append('\n');
		foreach (var imp in imports)
			sb.Append(Clean(imp.Name)).Append('\t').Append(Clean(imp.Country)).Append('\t').Append(imp.FetchedAtSec).Append('\t').Append(imp.ExpiresAtSec)
				.Append('\t').Append(imp.Text.Length).Append('\n').Append(imp.Text).Append('\n');
		return sb.ToString();
	}
	static string Clean(string v) => (v ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

	/// <summary>Inverse of EncodeImports; anything malformed reads as no imports, never a crash.</summary>
	internal static List<Import> DecodeImports(string blob)
	{
		var none = new List<Import>();
		if (string.IsNullOrEmpty(blob)) return none;
		int pos = 0;
		string Line() { if (pos >= blob.Length) return null; int e = blob.IndexOf('\n', pos); if (e < 0) return null; string s = blob.Substring(pos, e - pos); pos = e + 1; return s; }
		if (Line() != "RAHWG1") return none;
		if (!int.TryParse(Line(), out int count) || count < 0 || count > 10000) return none;
		var outp = new List<Import>(count);
		for (int k = 0; k < count; k++)
		{
			var head = Line(); if (head == null) return none;
			var f = head.Split('\t'); if (f.Length != 5) return none;
			if (!int.TryParse(f[4], out int len) || len < 0 || pos + len > blob.Length) return none;
			string text = blob.Substring(pos, len); pos += len;
			if (pos < blob.Length && blob[pos] == '\n') pos++;
			long.TryParse(f[2], out long fa); long.TryParse(f[3], out long ea);
			outp.Add(new Import(text, f[0], f[1], fa, ea));
		}
		return outp;
	}
}
