using System.Linq;

namespace Rah;

/// <summary>IPv6 هم وارد TUN می‌شود و رد می‌شود تا IP ایرانی نشت نکند.
/// پیکربندی sing-box 1.12+ : TUN سراسری → SOCKS موتور برنده؛ .ir و شبکهٔ محلی مستقیم.</summary>
internal static class SingBoxConfig
{
	/// <summary>پوشهٔ قواعد ایران (geoip-ir.srs و geosite-ir.srs از Chocolate4U/Iran-sing-box-rules)؛ null یعنی فقط پسوند .ir</summary>
	internal static string RuleDir;
	static string Esc(string p) => p.Replace("\\", "/").Replace("\"", "");

	// 0.13.0-test2: Tor's own connections (bridges, snowflake broker / WebRTC via lyrebird) go direct, not back into the TUN that points at
	// tor's SOCKS (a loop once the TUN is up). They run from engines\tor and engines\tor\pluggable_transports (TorPlan.PtExec).
	internal static readonly string TorExe = System.IO.Path.Combine("tor", "tor.exe"), LyrebirdExe = System.IO.Path.Combine("tor", "pluggable_transports", "lyrebird.exe");
	/// <summary>
	/// 0.12.0-e203b fix: the engines RahVPN itself runs (all from its own «engines» folder, Paths.Engines). sing-box sends them straight out
	/// (outside the TUN) by FULL PATH, never by bare name: «process_name: xray.exe» also matched other apps' xray.exe / sing-box.exe
	/// (e.g. MLM VPN's xray on 127.0.0.1:20809), so their traffic bypassed RahVPN's tunnel.
	/// </summary>
	internal static readonly string[] OwnEngines = { "aether.exe", "sing-box.exe", "psiphon-tunnel-core.exe", "rah-outline.exe", "ciadpi.exe", "xray.exe", "warpscout.exe", TorExe, LyrebirdExe };
	/// <summary>Folder the engines run from; null = the app's own «engines» folder (same as Paths.Engines). Tests/cfgtest set it.</summary>
	internal static string EngineDir;
	/// <summary>Go regexp.QuoteMeta (sing-box compiles process_path_regex with Go's regexp).</summary>
	internal static string QuoteMeta(string s)
	{
		var b = new System.Text.StringBuilder(s.Length + 8);
		foreach (char c in s) { if ("\\.+*?()|[]{}^$".IndexOf(c) >= 0) b.Append('\\'); b.Append(c); }
		return b.ToString();
	}
	/// <summary>
	/// Whole-path, case-insensitive (Windows paths; any casing the process was started with) regex for one of our engines. The path is
	/// built from the real install folder at runtime, so spaces, Persian letters and regex characters in it ((1), +, [ ]) are literal.
	/// </summary>
	internal static string EnginePathRegex(string exe, string dir = null)
	{
		dir ??= EngineDir ?? System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "engines");
		return "(?i)^" + QuoteMeta(System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, exe))) + "$";
	}
	static string JStr(string v) => "\"" + v.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

	/// <summary>
	/// v0.12.0 (حالت ترکیبی): دامنه‌های گوگل که فقط از «مسیر گوگل» می‌روند — همان فهرست موتور (src/outline/hybrid.go، googleSuffixes؛
	/// CI این دو را با rah-outline -print-google-domains مقایسه می‌کند). google.de / google.co.uk … با GoogleCcRegex.
	/// </summary>
	internal static readonly string[] GoogleDomains =
	{
		"google.com", "googlevideo.com", "youtube.com", "youtu.be", "youtube-nocookie.com", "ytimg.com", "ggpht.com",
		"gstatic.com", "googleapis.com", "googleusercontent.com", "googlesyndication.com", "googleadservices.com",
		"googletagmanager.com", "google-analytics.com", "doubleclick.net", "gvt1.com", "gvt2.com", "gvt3.com", "withgoogle.com",
		"gmail.com", "googlemail.com", "blogger.com", "blogspot.com", "appspot.com", "android.com", "googledrive.com",
		"goo.gl", "g.co", "recaptcha.net", "1e100.net",
	};
	/// <summary>
	/// 0.11.6 exit-prefs (درخواست کاربر ۲۰۲۶-۱۲-۱۹): سرویس‌های تحریمی گوگل (گوگل‌پلی، فایربیس، جمنای، دانلودهای توسعه‌دهنده…) در حالت
	/// ترکیبی فقط از WARP؛ هرگز IP ایران، هیچ مسیر دیگر و بی‌برگشت به مستقیم. همان فهرست موتور (src/outline/hybrid.go،
	/// googleForeignExitSuffixes؛ CI با rah-outline -print-foreign-exit-domains مقایسه می‌کند). قاعدهٔ sing-box این دامنه‌ها را پیش از
	/// قاعده‌های «سایت‌های ایرانی مستقیم» (geoip/geosite ایران) و جداسازی دامنه به proxy (موتور ترکیبی) می‌فرستد؛ موتور آنها را فقط روی WARP
	/// می‌برد و اگر WARP نبود اتصال را می‌بندد.
	/// </summary>
	/// <summary>
	/// 2026-12-29 owner (Iran routing with the kill switch on): Iranian services on non-.ir domains that always go direct with «سایت‌های ایرانی
	/// مستقیم», also without geosite-ir.srs and in the fake-IP (Fenix / Ghostunnel) and kill-switch configs — aparat / filimo first (they refuse
	/// foreign IPs). Irancell (irancell.ir, mtnirancell.ir) is .ir. Same list as Android Split.IRAN_DOMAINS (non-.ir part); radiojavan.com is
	/// not Iranian-hosted (filtered inside Iran) and stays out.
	/// </summary>
	internal static readonly string[] IranDirectDomains =
	{
		"aparat.com", "filimo.com", "digikala.com", "telewebion.com", "varzesh3.com", "torob.com", "sheypoor.com", "digiato.com",
		"tasnimnews.com", "eghtesadnews.com", "e-estekhdam.com", "snapptrip.com", "flightio.com", "upera.tv", "tamasha.com",
		"zarinpal.com", "irkish.com", "skyroom.online", "maktabkhooneh.org", "faradars.org", "namava.ir", "irancell.ir", "mtnirancell.ir",
	};
	internal static readonly string[] ForeignExitDomains =
	{
		"play.google.com", "play.googleapis.com", "play-fe.googleapis.com", "playatoms-pa.googleapis.com",
		"android.clients.google.com", "android.apis.google.com", "payments.google.com", "pay.google.com", "firebase.google.com",
		"firebaseinstallations.googleapis.com", "firebaseremoteconfig.googleapis.com", "firebasestorage.googleapis.com",
		"firestore.googleapis.com", "firebaseio.com", "firebaseapp.com", "crashlytics.com", "gemini.google.com", "bard.google.com",
		"aistudio.google.com", "generativelanguage.googleapis.com", "notebooklm.google.com", "labs.google", "ai.google.dev",
		"developer.android.com", "developers.google.com", "source.android.com", "android.googlesource.com", "dl.google.com",
		"dl-ssl.google.com", "maven.google.com", "cloud.google.com", "console.cloud.google.com", "colab.research.google.com",
		"firebaselogging-pa.googleapis.com", "firebaseappcheck.googleapis.com", "firebasedynamiclinks.googleapis.com",
		"identitytoolkit.googleapis.com", "securetoken.googleapis.com", "alkalimakersuite-pa.clients6.google.com",
		"makersuite.google.com", "dl.l.google.com", "edgedl.me.gvt1.com",
	};
	/// <summary>
	/// 0.11.6: DNS خود موتورها (aether، psiphon، rah-outline) بعد از بالا آمدن TUN. قبلاً همیشه UDP به 1.1.1.1 (مستقیم) بود که در ایران
	/// اغلب دستکاری/مسدود است؛ موتوری که پیش از TUN با DNS شبکهٔ کاربر وصل شده بود، بعد از TUN برای اتصال دوباره (افت شبکه، تعویض
	/// سرور Psiphon، دامنه‌های CDN) نام‌ها را حل نمی‌کرد و تا قطع/وصل دستی گیر می‌کرد. حالا همان DNS شبکهٔ فیزیکی (اولین IPv4 معتبر)،
	/// و فقط اگر نبود 1.1.1.1.
	/// </summary>
	internal static string PickEngineDns(System.Collections.Generic.IEnumerable<string> candidates)
	{
		foreach (var c in candidates ?? new string[0])
		{
			if (string.IsNullOrWhiteSpace(c) || !System.Net.IPAddress.TryParse(c.Trim(), out var ip)) continue;
			if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) continue;
			var b = ip.GetAddressBytes();
			if (b[0] == 127 || b[0] == 0 || (b[0] == 169 && b[1] == 254) || (b[0] == 172 && b[1] == 19)) continue; // loopback، نامعتبر، کارت TUN خودمان
			return ip.ToString();
		}
		return "1.1.1.1";
	}

	/// <summary>
	/// 0.11.6 (مورد ۷، سرعت): MTU کارت TUN = پیش‌فرض خود sing-box (۹۰۰۰). با پشتهٔ «system» هر بسته دو بار از Wintun و ترجمهٔ NAT
	/// sing-box می‌گذرد؛ با ۱۴۰۰ (مقدار قبلی) برای همان داده حدود شش برابر بسته و CPU بیشتر لازم بود. TCP در sing-box تمام می‌شود و
	/// اندازهٔ بستهٔ بیرون از کارت فیزیکی و موتور تعیین می‌شود، پس MTU بزرگ‌تر بیرون از سیستم دیده نمی‌شود.
	/// </summary>
	internal const int TunMtu = 9000;

	internal const string GoogleCcRegex = "(^|\\\\.)google\\\\.(com?\\\\.)?[a-z]{2,3}$";

	/// <summary>
	/// 0.12.0-scan-window (field log 2026-12-21: wg-nat64-fi passed its in-method end-to-end test, then the TUN data test got 0/3, DNS too):
	/// the IPv6 endpoints an engine itself dials (aether «--peer [v6]:port» / «--mim-outer», xray's BPB endpoints over NAT64) stay OUTSIDE
	/// the TUN as /128 routes (route_exclude_address). Before, only Outline's NAT64 had its /96s excluded; xray/aether relied on the
	/// process_path rule alone, and an IPv6 packet whose process lookup missed (UDP on Windows) hit «ip_version 6 → reject» — WireGuard's
	/// own packets died inside the tunnel they carry. nat64Prefix: the method's gateway /96, used only when no literal endpoint is known.
	/// </summary>
	internal static string[] EngineV6Bypass(string engineArgs, System.Collections.Generic.IEnumerable<string> endpoints, string nat64Prefix = null)
	{
		var l = new System.Collections.Generic.List<string>();
		void Add(string host)
		{
			if (!System.Net.IPAddress.TryParse((host ?? "").Trim('[', ']'), out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6) return;
			var r = ip.ToString() + "/128"; if (!l.Contains(r)) l.Add(r);
		}
		foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(engineArgs ?? "", @"\[([0-9A-Fa-f:.]+)\]:\d+")) Add(m.Groups[1].Value);
		foreach (var e in endpoints ?? new string[0])
		{
			var s = (e ?? "").Trim(); int c = s.LastIndexOf(':');
			if (s.StartsWith("[") && c > 0) Add(s.Substring(0, c));
		}
		if (l.Count == 0 && !string.IsNullOrEmpty(nat64Prefix) && System.Net.IPAddress.TryParse(nat64Prefix, out var pre) && pre.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
			l.Add(pre + "/96");
		return l.ToArray();
	}
	/// <summary>
	/// 0.13.0-tunfix (CI 52520540992: every «wg» connect and the engine-kill recovery got 0/6 answers and no DNS through the TUN, while
	/// the same xray passed its own SOCKS test in 0.1 s; MASQUE-h2 (TCP), Hybrid, Direct and Psiphon passed at their first round): the
	/// IPv4 endpoints xray dials for WireGuard (BPB «162.159.192.83:8886», «8.39.204.95:3476») were not excluded from the TUN — only IPv6
	/// ones were (<see cref="EngineV6Bypass"/>). With auto_route + strict_route the WireGuard UDP of xray entered the very TUN it carries
	/// and relied on sing-box's process lookup, which misses UDP on Windows (same cause as the Windscribe/Proton peer /32 of batch 2), so
	/// WireGuard's own packets looped back into the dead tunnel. Now each public IPv4 endpoint a method's engine dials — the BPB endpoint
	/// list, and «--peer / --wiw-outer / --mim-outer a.b.c.d:port» in aether's arguments — is a /32 route_exclude_address. Only literals
	/// behind those flags / in the endpoint list: never «--bind 127.0.0.1:…», never a private, loopback, link-local, CGNAT or multicast IP.
	/// </summary>
	internal static string[] EngineV4Bypass(string engineArgs, System.Collections.Generic.IEnumerable<string> endpoints)
	{
		var l = new System.Collections.Generic.List<string>();
		void Add(string host)
		{
			if (!System.Net.IPAddress.TryParse((host ?? "").Trim('[', ']'), out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return;
			if (!PublicV4(ip.GetAddressBytes())) return;
			var r = ip + "/32"; if (!l.Contains(r)) l.Add(r);
		}
		foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(engineArgs ?? "", @"--(?:peer|wiw-outer|mim-outer)[ =]\[?(\d{1,3}(?:\.\d{1,3}){3})\]?:\d+")) Add(m.Groups[1].Value);
		foreach (var e in endpoints ?? new string[0])
		{
			var s = (e ?? "").Trim(); int c = s.LastIndexOf(':');
			if (c > 0 && s.IndexOf(':') == c) Add(s.Substring(0, c)); // «a.b.c.d:port» or «[a.b.c.d]:port» (one colon); IPv6 is EngineV6Bypass's
		}
		return l.ToArray();
	}
	/// <summary>0.13.0-tunfix: a public unicast IPv4 (not 0/8, 10/8, 100.64/10, 127/8, 169.254/16, 172.16/12, 192.168/16, 224/3).</summary>
	internal static bool PublicV4(byte[] b)
		=> b != null && b.Length == 4 && b[0] != 0 && b[0] != 10 && b[0] != 127 && b[0] < 224 && !(b[0] == 100 && b[1] >= 64 && b[1] < 128)
			&& !(b[0] == 169 && b[1] == 254) && !(b[0] == 172 && b[1] >= 16 && b[1] < 32) && !(b[0] == 192 && b[1] == 168);
	/// <summary>0.12.0-scan-window: union of route_exclude_address lists (order kept, no duplicates); null when empty.</summary>
	internal static string[] MergeExcludes(params string[][] lists)
	{
		var l = new System.Collections.Generic.List<string>();
		foreach (var x in lists ?? new string[0][]) foreach (var r in x ?? new string[0]) if (!string.IsNullOrEmpty(r) && !l.Contains(r)) l.Add(r);
		return l.Count > 0 ? l.ToArray() : null;
	}

	/// <param name="dnsViaProxyUdp">v0.11.0: DNS راه دور با UDP از داخل SOCKS به خود موتور rah-outline (شاخهٔ NAT64 روش‌های Outline/اتصال مستقیم):
	/// موتور با DoH مسابقه‌ای خودش (همان که در مسابقه جواب داد) جواب می‌دهد؛ برای aether همان DoH 1.1.1.1 از داخل پروکسی.</param>
	/// <param name="hybridGooglePort">v0.12.0 (حالت ترکیبی): پورت SOCKS «مسیر گوگل» موتور rah-outline؛ دامنه‌های گوگل با route rule به آن
	/// می‌روند و بقیه به proxy (مسابقهٔ مستقیم ‖ WARP داخل موتور). QUIC (UDP 443) رد می‌شود تا مرورگر بی‌درنگ به TCP برگردد. 0 = خاموش.</param>
	/// <param name="cfPort">0.12.0-cf: SOCKS port of the Cloudflare front (rah-outline -mode cf) of a method combined with «مسیر کلادفلر»; TCP 80/443 to
	/// Cloudflare's published ranges (CfPlan.Ranges) goes there (clean Cloudflare edge + ByeDPI, the method's tunnel on failure), the rest to proxy.
	/// After the own-engine / app / private / foreign-exit / split / Iran rules; not in «only these through the tunnel» (other apps stay direct). 0 = off.</param>
	/// <param name="excludeRoutes">v0.11.0: پیشوندهایی که وارد TUN نمی‌شوند (/96 دروازه‌های NAT64: اتصال IPv6 خود موتور به دروازه).</param>
	internal static string Build(int socksPort, bool irDirect, string selfExe = "VPN-Engine-v8.exe", string[] apps = null, string[] doms = null, bool onlyMode = false,
		bool dnsViaProxyUdp = false, string[] excludeRoutes = null, int hybridGooglePort = 0, string tunName = "RahVPN", string engineDns = null, bool udpOk = true, int cfPort = 0, bool killSwitch = false, bool domainProxy = false, string cacheFile = null)
	{
		engineDns = PickEngineDns(new[] { engineDns });
		string ir = "[\"ir\", \"xn--mgba3a4f16a\"" + string.Concat(IranDirectDomains.Select(d => ", \"" + d + "\"")) + "]";
		// v0.10.6: سایت‌های ایرانی با دامنهٔ .com/.net (دیجی‌کالا، آپارات، اسنپ، بانک‌ها…) و IPهای ایران هم مستقیم
		string geoip = RuleDir != null ? System.IO.Path.Combine(RuleDir, "geoip-ir.srs") : null;
		string geosite = RuleDir != null ? System.IO.Path.Combine(RuleDir, "geosite-ir.srs") : null;
		bool hasIp = false; // geoip-ir direct removed: IP-range direct leaked foreign CDN/rebinding; Iranian domains only
		bool hasSite = irDirect && geosite != null && System.IO.File.Exists(geosite);
		var sets = new System.Collections.Generic.List<string>();
		if (hasSite) sets.Add($"{{ \"type\": \"local\", \"tag\": \"geosite-ir\", \"format\": \"binary\", \"path\": \"{Esc(geosite)}\" }}");
		if (hasIp) sets.Add($"{{ \"type\": \"local\", \"tag\": \"geoip-ir\", \"format\": \"binary\", \"path\": \"{Esc(geoip)}\" }}");
		string ruleSets = sets.Count > 0 ? ",\n    \"rule_set\": [" + string.Join(", ", sets) + "]" : "";
		// v0.11.0: rah-outline.exe (Outline / اتصال مستقیم) و ciadpi.exe (ByeDPI) هم مستقیم می‌روند؛ وگرنه ترافیک خودشان دوباره وارد تونل می‌شد (حلقه)
		// 0.12.0-test fix: xray.exe (BPB WireGuard engine) and warpscout.exe (MASQUE scan; find-sni can outlive the race) go direct too —
		// without it, once the TUN is up their own packets to Cloudflare loop back into the tunnel they serve or measure
		// 0.12.0-e203b fix: matched by full path of OUR engines folder (process_path_regex), not by name — see OwnEngines
		string procs = "\"process_path_regex\": [" + string.Join(", ", OwnEngines.Select(e => JStr(EnginePathRegex(e)))) + "]";
		// 0.11.6 fix: rah-outline asks DNS over TCP 53 (8.8.8.8, 1.1.1.1, …) when DoH is blocked; «hijack-dns» came before the engine rule,
		// so after TUN up those queries were answered by sing-box (dns-engine = the ISP resolver: injected/timeouts) and Direct lost
		// YouTube/Google (field test 2026-12-18, 9792c05: youtube 0/3, google 1/3). Engines' TCP 53 to public resolvers now goes direct
		// before the hijack; private targets (the TUN's own DNS address) are still hijacked.
		// 2026-12-29 owner field report (Iranian sites did not open on Windows): the kill switch keeps Iran routing; only Iranian domains / IPs
		// go direct (domestic, no foreign identity), every other destination still has no direct escape. (was: the kill switch dropped ir-direct)
		string irDns = irDirect ? $"{{ \"domain_suffix\": {ir}, \"server\": \"dns-direct\" }}" + (hasSite ? ", { \"rule_set\": \"geosite-ir\", \"server\": \"dns-direct\" }" : "") : "";
		string irRoute = irDirect ? $",\n      {{ \"domain_suffix\": {ir}, \"outbound\": \"direct\" }}"
			+ (hasSite ? ",\n      { \"rule_set\": \"geosite-ir\", \"outbound\": \"direct\" }" : "")
			+ (hasIp ? ",\n      { \"rule_set\": \"geoip-ir\", \"outbound\": \"direct\" }" : "") : "";
		// جداسازی تونل: خود برنامه همیشه از تونل می‌رود تا بررسی خروجی درست بماند
		apps ??= new string[0]; doms ??= new string[0];
		string J(string[] l) => "[" + string.Join(", ", l.Select(x => "\"" + x.Replace("\\", "").Replace("\"", "") + "\"")) + "]";
		string self = "\"" + selfExe + "\"";
		bool only = !killSwitch && onlyMode && (apps.Length > 0 || doms.Length > 0);
		string splitOut = only ? "proxy" : "direct", splitDns = only ? "dns-remote" : "dns-direct";
		string splitDnsRules = "", splitRoute = "";
		if (apps.Length > 0) { splitDnsRules += $", {{ \"process_name\": {J(apps)}, \"server\": \"{splitDns}\" }}"; splitRoute += $",\n      {{ \"process_name\": {J(apps)}, \"outbound\": \"{splitOut}\" }}"; }
		if (doms.Length > 0) { splitDnsRules += $", {{ \"domain_suffix\": {J(doms)}, \"server\": \"{splitDns}\" }}"; splitRoute += $",\n      {{ \"domain_suffix\": {J(doms)}, \"outbound\": \"{splitOut}\" }}"; }
		// 0.13.0-test6 field fix (Fenix 0/6, E301 x3): Mozilla's Fastly HTTPS proxy accepts CONNECT by domain (the in-method trace
		// passed) but not by IP literal, which is what TUN traffic + DoH to 1.1.1.1 became after sing-box resolved names itself.
		// 0.13.0-test7 field fix (E201 + Ghost 0/6): bundled sing-box 1.14 removed sniff override_destination (unknown field,
		// TUN never came up), and Ghostunnel TUN died on DoH-through-proxy/IP-literal destinations while its domain trace passed.
		// domainProxy (Fenix + Ghostunnel) now uses fake-IP DNS: names get 198.18.x answers locally, sing-box maps them back
		// to the domain and hands the DOMAIN to the SOCKS engine (CONNECT by name / VLESS domain); DoH by name stays for the rest.
		// Fake-IP rule precedes the self-process dns-remote rule: RahVPN probes must get fake IPs too, else their DNS goes
		// DoH-through-proxy and Ghost 0/6 / Fenix probe timeouts (test8 field). But split-direct and .ir/IR DNS rules come
		// BEFORE fake-IP (colleague-3 review, Hark confirmed): the catch-all A rule otherwise fake-IPs Iranian/split domains
		// and forces them through the proxy. Only-mode split stays after fake-IP: those domains go through the proxy and need
		// the domain restored before routing (CONNECT/VLESS by name).
		// The fake-IP table persists in experimental.cache_file (store_fakeip, cacheFile = Paths.Root\id\sing-box-cache.db from
		// Engines) so a sing-box restart does not reassign a held fake IP to another name; rewrite_ttl 10 keeps clients re-asking
		// soon after the TUN drops. No 198.18 route rule: sing-box restores the domain before routing, so it never matched.
		string remoteDns = domainProxy
			? "{ \"type\": \"https\", \"tag\": \"dns-remote\", \"server\": \"one.one.one.one\", \"domain_resolver\": \"dns-direct\", \"detour\": \"proxy\" }"
			: dnsViaProxyUdp
			? "{ \"type\": \"udp\", \"tag\": \"dns-remote\", \"server\": \"1.1.1.1\", \"detour\": \"proxy\" }"
			: "{ \"type\": \"https\", \"tag\": \"dns-remote\", \"server\": \"1.1.1.1\", \"detour\": \"proxy\" }";
		string sniff = "{ \"action\": \"sniff\" }";
		string fakeServer = domainProxy ? ",\n      { \"type\": \"fakeip\", \"tag\": \"dns-fake\", \"inet4_range\": \"198.18.0.0/15\" }" : "";
		string fakeDnsRule = domainProxy ? ", { \"query_type\": [\"A\"], \"server\": \"dns-fake\", \"rewrite_ttl\": 10 }" : "";
		string experimental = domainProxy && !string.IsNullOrEmpty(cacheFile)
			? ",\n  \"experimental\": { \"cache_file\": { \"enabled\": true, \"path\": " + JStr(cacheFile) + ", \"store_fakeip\": true } }" : "";
		string exclude = excludeRoutes != null && excludeRoutes.Length > 0 ? ", \"route_exclude_address\": " + J(excludeRoutes) : "";
		string selfDns = $", {{ \"process_name\": [{self}], \"server\": \"dns-remote\" }}";
		bool hybrid = hybridGooglePort > 0;
		string googleOut = hybrid ? $",\n    {{ \"type\": \"socks\", \"tag\": \"google\", \"server\": \"127.0.0.1\", \"server_port\": {hybridGooglePort} }}" : "";
		// «فقط این‌ها از تونل» (جداسازی): بقیهٔ برنامه‌ها باید مستقیم بمانند، پس قاعدهٔ گوگل و رد QUIC سراسری نیست؛ ترافیک گوگلِ
		// برنامه‌های انتخاب‌شده به proxy می‌رسد و خود موتور آن را از روی نام سایت به مسیر گوگل می‌فرستد
		// 0.11.6 exit-prefs: سرویس‌های تحریمی گوگل پیش از هر قاعدهٔ «مستقیم» (ایران/جداسازی) به موتور ترکیبی (فقط WARP)
		string foreignRoute = hybrid && !only ? $",\n      {{ \"domain_suffix\": {J(ForeignExitDomains)}, \"outbound\": \"proxy\" }}" : "";
		string googleRoute = hybrid && !only
			? $",\n      {{ \"domain_suffix\": {J(GoogleDomains)}, \"domain_regex\": [\"{GoogleCcRegex}\"], \"outbound\": \"google\" }}"
				+ ",\n      { \"network\": \"udp\", \"port\": 443, \"action\": \"reject\" }"
			: "";
		// 0.11.6: خروجی فقط-TCP (Psiphon/Outline+Psiphon): UDP (QUIC، تماس‌ها) بی‌درنگ رد می‌شود تا برنامه‌ها همان لحظه به TCP برگردند؛
		// قبلاً هر اتصال QUIC تا مهلت خود برنامه در سیاه‌چاله می‌ماند (کندی یوتیوب/مرورگر روی Psiphon). UDP ایران/شبکهٔ محلی مستقیم می‌ماند.
		bool cf = cfPort > 0 && !only;
		string cfOut = cf ? $",\n    {{ \"type\": \"socks\", \"tag\": \"cf\", \"server\": \"127.0.0.1\", \"server_port\": {cfPort} }}" : "";
		string cfRoute = cf ? $",\n      {{ \"ip_cidr\": {J(CfPlan.Ranges)}, \"network\": \"tcp\", \"port\": [{string.Join(", ", CfPlan.Ports)}], \"outbound\": \"cf\" }}" : "";
		// 0.12.0-cf-leak: IP / leak checks and sanctioned services keep the method's exit even on Cloudflare (CfPlan.TunnelOnly), before the cf rule
		string cfKeep = cf ? $",\n      {{ \"domain_suffix\": {J(CfPlan.TunnelOnly)}, \"outbound\": \"proxy\" }}" : "";
		string udpReject = udpOk || only ? "" : ",\n      { \"network\": \"udp\", \"action\": \"reject\" }";
		// The direct outbound resolves names via dns-engine (the uplink resolver), never dns-local: the system resolver is this
		// TUN, so in domainProxy it would hand direct a fake 198.18.x address to dial outside the tunnel.
		// DNS predefined (every mode, after our engines' own dns-engine rule): HTTPS/SVCB answers carry IP hints + ECH keys that
		// would let a browser dial a real address and skip fake-IP / domain routing, so they get an empty NOERROR; the Firefox
		// DoH canary use-application-dns.net gets NXDOMAIN, which tells Firefox to keep using the system DNS (this TUN).
		string dnsTail = (only ? "" : splitDnsRules) + (irDns.Length > 0 ? ", " + irDns : "") + fakeDnsRule + selfDns + (only ? splitDnsRules : "");
		string dnsStrategy = "ipv4_only";
		string v6Reject = ",\n      { \"ip_version\": 6, \"action\": \"reject\" }";
		return $$"""
{
  "log": { "level": "{{(domainProxy ? "info" : "warn")}}", "timestamp": true },
  "dns": {
    "servers": [
      {{remoteDns}}{{fakeServer}},
      { "type": "udp", "tag": "dns-direct", "server": "178.22.122.100", "detour": "direct-dns" },
      { "type": "udp", "tag": "dns-engine", "server": "{{engineDns}}", "detour": "direct-dns" },
      { "type": "local", "tag": "dns-local" }
    ],
    "rules": [{ {{procs}}, "server": "dns-engine" }, { "domain": ["use-application-dns.net"], "action": "predefined", "rcode": "NXDOMAIN" }, { "query_type": ["HTTPS", "SVCB"], "action": "predefined", "rcode": "NOERROR" }{{dnsTail}}],
    "final": "{{(only ? "dns-direct" : "dns-remote")}}",
    "strategy": "{{dnsStrategy}}"
  },
  "inbounds": [
    { "type": "tun", "tag": "tun-in", "interface_name": "{{tunName}}", "address": ["172.19.0.1/30", "fdfe:dcba:9876::1/126"], "mtu": {{TunMtu}},
      "auto_route": true, "strict_route": true, "stack": "system"{{exclude}} }
  ],
  "outbounds": [
    { "type": "socks", "tag": "proxy", "server": "127.0.0.1", "server_port": {{socksPort}} },
    { "type": "direct", "tag": "direct", "domain_resolver": "dns-engine" },
    { "type": "direct", "tag": "direct-dns", "connect_timeout": "5s" }{{googleOut}}{{cfOut}}
  ],
  "route": {
    "rules": [
      {{sniff}},
      { "type": "logical", "mode": "and", "rules": [{ {{procs}}, "network": "tcp", "port": 53 }, { "ip_is_private": true, "invert": true }], "outbound": "direct" },
      { "protocol": "dns", "port": 53, "action": "hijack-dns" },
      { {{procs}}, "outbound": "direct" },
      { "process_name": [{{self}}], "outbound": "proxy" },
      { "ip_cidr": ["224.0.0.0/3", "255.255.255.255/32"], "action": "reject" }{{v6Reject}},
      { "ip_is_private": true, "outbound": "direct" }{{foreignRoute}}{{splitRoute}}{{irRoute}}{{googleRoute}}{{cfKeep}}{{cfRoute}}{{udpReject}}
    ],
    "final": "{{(only ? "direct" : "proxy")}}",
    "auto_detect_interface": true{{ruleSets}},
    "default_domain_resolver": "dns-local"
  }{{experimental}}
}
""";
	}
}
