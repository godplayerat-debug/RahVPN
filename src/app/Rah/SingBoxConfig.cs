using System.Linq;

namespace Rah;

/// <summary>IPv6 هم وارد TUN می‌شود و رد می‌شود تا IP ایرانی نشت نکند.
/// پیکربندی sing-box 1.12+ : TUN سراسری → SOCKS موتور برنده؛ .ir و شبکهٔ محلی مستقیم.</summary>
internal static class SingBoxConfig
{
	/// <summary>پوشهٔ قواعد ایران (geoip-ir.srs و geosite-ir.srs از Chocolate4U/Iran-sing-box-rules)؛ null یعنی فقط پسوند .ir</summary>
	internal static string RuleDir;
	static string Esc(string p) => p.Replace("\\", "/").Replace("\"", "");

	/// <summary>
	/// 0.12.0-e203b fix: the engines RahVPN itself runs (all from its own «engines» folder, Paths.Engines). sing-box sends them straight out
	/// (outside the TUN) by FULL PATH, never by bare name: «process_name: xray.exe» also matched other apps' xray.exe / sing-box.exe
	/// (e.g. MLM VPN's xray on 127.0.0.1:20809), so their traffic bypassed RahVPN's tunnel.
	/// </summary>
	internal static readonly string[] OwnEngines = { "aether.exe", "sing-box.exe", "psiphon-tunnel-core.exe", "rah-outline.exe", "ciadpi.exe", "xray.exe", "warpscout.exe" };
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
	/// <summary>
	/// 0.12.2-pro-panels (owner field log 15:47, «کانفیگ‌های BPB»: TUN up, then 0/3 answers and «DNS نه» → E203, with exit CF and with exit DE):
	/// the system's DNS went to «dns-remote» = DoH to 1.1.1.1 through the method's SOCKS. Through a BPB worker that never works: a Worker cannot
	/// open a socket to a Cloudflare IP, BPB re-sends the connection to its proxy IP (another server: TLS for 1.1.1.1 fails there —
	/// AuthenticationException / timeout in the field log; offline repro in workerd with the bundled worker.js v5.1.1: «1.1.1.1:443» refused →
	/// retry «bpb.yousef.isegaro.com:443»), so no name resolved inside the tunnel. The BPB engine's remote DNS is Google's DoH on 8.8.8.8 —
	/// not Cloudflare, so the worker dials it itself (same check for «8.8.8.8:443» in workerd: dialed directly).
	/// </summary>
	internal const string BpbRemoteDns = "8.8.8.8", RemoteDns = "1.1.1.1";
	/// <summary>
	/// 0.12.2-pro-panels: the server names an xray method dials (BPB: «*.workers.dev», a clean domain such as www.speedtest.net; free configs:
	/// any domain) → a DNS rule to «dns-engine» (the uplink's resolver, outside the TUN). xray resolves them through Windows' DNS client (the
	/// query leaves from svchost, not from xray.exe, so the own-engine rule does not catch it): without this rule the lookup went into the
	/// TUN → dns-remote → through xray itself (a loop once the cached answer expires). IP addresses need nothing (xray.exe is outside the TUN).
	/// Lower-cased, no IPs, no duplicates, only DNS-name characters; null when none.
	/// </summary>
	internal static string[] ServerDomains(System.Collections.Generic.IEnumerable<string> hosts)
	{
		var l = new System.Collections.Generic.List<string>();
		foreach (var h0 in hosts ?? new string[0])
		{
			var h = (h0 ?? "").Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();
			if (h.Length == 0 || h.Length > 253 || System.Net.IPAddress.TryParse(h, out _) || !h.Contains(".")) continue;
			if (h.Any(ch => !(ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9' || ch == '-' || ch == '.' || ch == '_'))) continue;
			if (!l.Contains(h)) l.Add(h);
		}
		return l.Count > 0 ? l.ToArray() : null;
	}

	/// <param name="remoteDns">0.12.2-pro-panels: server of «dns-remote» (through the method); null = 1.1.1.1 (BPB: <see cref="BpbRemoteDns"/>).</param>
	/// <param name="engineHosts">0.12.2-pro-panels: server names of the method's own engine, resolved outside the TUN (<see cref="ServerDomains"/>).</param>
	/// <param name="excludeRoutes">v0.11.0: پیشوندهایی که وارد TUN نمی‌شوند (/96 دروازه‌های NAT64: اتصال IPv6 خود موتور به دروازه).</param>
	internal static string Build(int socksPort, bool irDirect, string selfExe = "VPN-Engine-v8.exe", string[] apps = null, string[] doms = null, bool onlyMode = false,
		bool dnsViaProxyUdp = false, string[] excludeRoutes = null, int hybridGooglePort = 0, string tunName = "RahVPN", string engineDns = null, bool udpOk = true, int cfPort = 0,
		string remoteDns = null, string[] engineHosts = null)
	{
		engineDns = PickEngineDns(new[] { engineDns });
		string ir = "[\"ir\", \"xn--mgba3a4f16a\"]";
		// v0.10.6: سایت‌های ایرانی با دامنهٔ .com/.net (دیجی‌کالا، آپارات، اسنپ، بانک‌ها…) و IPهای ایران هم مستقیم
		string geoip = RuleDir != null ? System.IO.Path.Combine(RuleDir, "geoip-ir.srs") : null;
		string geosite = RuleDir != null ? System.IO.Path.Combine(RuleDir, "geosite-ir.srs") : null;
		bool hasIp = irDirect && geoip != null && System.IO.File.Exists(geoip);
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
		string irDns = irDirect ? $"{{ \"domain_suffix\": {ir}, \"server\": \"dns-direct\" }}" + (hasSite ? ", { \"rule_set\": \"geosite-ir\", \"server\": \"dns-direct\" }" : "") : "";
		string irRoute = irDirect ? $",\n      {{ \"domain_suffix\": {ir}, \"outbound\": \"direct\" }}"
			+ (hasSite ? ",\n      { \"rule_set\": \"geosite-ir\", \"outbound\": \"direct\" }" : "")
			+ (hasIp ? ",\n      { \"rule_set\": \"geoip-ir\", \"outbound\": \"direct\" }" : "") : "";
		// جداسازی تونل: خود برنامه همیشه از تونل می‌رود تا بررسی خروجی درست بماند
		apps ??= new string[0]; doms ??= new string[0];
		string J(string[] l) => "[" + string.Join(", ", l.Select(x => "\"" + x.Replace("\\", "").Replace("\"", "") + "\"")) + "]";
		string self = "\"" + selfExe + "\"";
		bool only = onlyMode && (apps.Length > 0 || doms.Length > 0);
		string splitOut = only ? "proxy" : "direct", splitDns = only ? "dns-remote" : "dns-direct";
		string splitDnsRules = "", splitRoute = "";
		if (apps.Length > 0) { splitDnsRules += $", {{ \"process_name\": {J(apps)}, \"server\": \"{splitDns}\" }}"; splitRoute += $",\n      {{ \"process_name\": {J(apps)}, \"outbound\": \"{splitOut}\" }}"; }
		if (doms.Length > 0) { splitDnsRules += $", {{ \"domain_suffix\": {J(doms)}, \"server\": \"{splitDns}\" }}"; splitRoute += $",\n      {{ \"domain_suffix\": {J(doms)}, \"outbound\": \"{splitOut}\" }}"; }
		string rdns = string.IsNullOrEmpty(remoteDns) ? RemoteDns : remoteDns;
		string remoteDnsSrv = dnsViaProxyUdp
			? $"{{ \"type\": \"udp\", \"tag\": \"dns-remote\", \"server\": \"{rdns}\", \"detour\": \"proxy\" }}"
			: $"{{ \"type\": \"https\", \"tag\": \"dns-remote\", \"server\": \"{rdns}\", \"detour\": \"proxy\" }}";
		var hosts = ServerDomains(engineHosts);
		string hostDns = hosts != null ? $", {{ \"domain\": {J(hosts)}, \"server\": \"dns-engine\" }}" : "";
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
		return $$"""
{
  "log": { "level": "warn", "timestamp": true },
  "dns": {
    "servers": [
      {{remoteDnsSrv}},
      { "type": "udp", "tag": "dns-direct", "server": "178.22.122.100", "detour": "direct-dns" },
      { "type": "udp", "tag": "dns-engine", "server": "{{engineDns}}", "detour": "direct-dns" },
      { "type": "local", "tag": "dns-local" }
    ],
    "rules": [{ {{procs}}, "server": "dns-engine" }{{hostDns}}{{selfDns}}{{splitDnsRules}}{{(irDns.Length > 0 ? ", " + irDns : "")}}],
    "final": "{{(only ? "dns-direct" : "dns-remote")}}",
    "strategy": "ipv4_only"
  },
  "inbounds": [
    { "type": "tun", "tag": "tun-in", "interface_name": "{{tunName}}", "address": ["172.19.0.1/30", "fdfe:dcba:9876::1/126"], "mtu": {{TunMtu}},
      "auto_route": true, "strict_route": true, "stack": "system"{{exclude}} }
  ],
  "outbounds": [
    { "type": "socks", "tag": "proxy", "server": "127.0.0.1", "server_port": {{socksPort}} },
    { "type": "direct", "tag": "direct" },
    { "type": "direct", "tag": "direct-dns", "connect_timeout": "5s" }{{googleOut}}{{cfOut}}
  ],
  "route": {
    "rules": [
      { "action": "sniff" },
      { "type": "logical", "mode": "and", "rules": [{ {{procs}}, "network": "tcp", "port": 53 }, { "ip_is_private": true, "invert": true }], "outbound": "direct" },
      { "protocol": "dns", "action": "hijack-dns" },
      { {{procs}}, "outbound": "direct" },
      { "process_name": [{{self}}], "outbound": "proxy" },
      { "ip_cidr": ["224.0.0.0/3", "255.255.255.255/32"], "action": "reject" },
      { "ip_version": 6, "action": "reject" },
      { "ip_is_private": true, "outbound": "direct" }{{foreignRoute}}{{splitRoute}}{{irRoute}}{{googleRoute}}{{cfKeep}}{{cfRoute}}{{udpReject}}
    ],
    "final": "{{(only ? "direct" : "proxy")}}",
    "auto_detect_interface": true{{ruleSets}},
    "default_domain_resolver": "dns-local"
  }
}
""";
	}
}
