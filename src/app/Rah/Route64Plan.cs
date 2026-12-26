using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Rah;

/// <summary>
/// route64 (manager.route64.org): خروجی IPv6 رایگان با WireGuard. اتصال مستقیم روی شبکهٔ مالک دست‌دهی نگرفت،
/// پس مثل Ghostunnel از داخل یک واسط وصل می‌شود — با این تفاوت که واسط فقط باید UDP رد کند (WARP/کانفیگ رایگان؛
/// Psiphon و VPN فایرفاکس TCP-only‌اند و دست‌دهی WireGuard از آن‌ها رد نمی‌شود) و خروجی واسط می‌تواند ایران باشد،
/// چون خروجی نهایی IPv6 خود route64 است. route64 فقط IPv6 می‌دهد: IPv4 یا از واسط می‌رود یا بسته می‌شود
/// (انتخاب کاربر، route64.ipv4) و هرگز مستقیم از اینترنت کاربر نمی‌رود. منطق محض این‌جاست؛ دیسک/شبکه در Route64Net.
/// کلید خصوصی فقط DPAPI می‌ماند و هرگز لاگ نمی‌شود.
/// </summary>
internal static class Route64Plan
{
	internal const int Port = 10889;
	internal const string ManagerUrl = "https://manager.route64.org";
	internal const string ImportButton = "ورود به route64";
	internal const string Ipv4Key = "route64.ipv4";
	internal const string Ipv4Uplink = "uplink", Ipv4Block = "block";
	internal const string NoConfig = "E195", BadConfig = "E196", NoUplink = "E197", Handshake = "E198", Leak = "E199";

	internal static string Text(string code) => code switch
	{
		NoConfig => "کانفیگ route64 وارد نشده است",
		BadConfig => "کانفیگ route64 درست نیست",
		NoUplink => "هیچ واسطی برای رسیدن به route64 وصل نشد",
		Handshake => "دست‌دهی WireGuard با route64 از داخل واسط انجام نشد",
		Leak => "آزمون نشتی route64 رد شد",
		_ => "اتصال route64 برقرار نشد",
	};

	/// <summary>IPv4 در این روش چه شود: از واسط (پیش‌فرض) یا بسته (فقط IPv6).</summary>
	internal static readonly Opt[] Ipv4Options =
	{
		new(Ipv4Uplink, "IPv4 از واسط", "سایت‌های IPv6 از route64 و سایت‌های فقط-IPv4 از واسط (WARP/کانفیگ رایگان) می‌روند؛ هیچ‌چیز مستقیم از اینترنت شما نمی‌رود", "IPv6 از route64؛ IPv4 از واسط"),
		new(Ipv4Block, "IPv4 بسته (فقط IPv6)", "فقط IPv6 از route64 می‌رود و IPv4 کاملاً بسته است؛ سایت‌های فقط-IPv4 باز نمی‌شوند", "فقط IPv6؛ IPv4 بسته است"),
	};
	internal static string Ipv4Mode(string v) => v == Ipv4Block ? Ipv4Block : Ipv4Uplink;

	internal sealed class Config
	{
		internal string PrivateKey, PublicKey, PresharedKey, EndpointHost;
		internal int EndpointPort, Mtu, KeepAlive;
		internal readonly List<string> Addresses = new(); // IPv6 با پیشوند، مثل 2a11:...::2/64
		internal readonly List<string> Dns = new();
		internal readonly List<string> Warnings = new(); // فارسی، بدون کلید
		internal string Endpoint => (EndpointHost.Contains(":") ? "[" + EndpointHost + "]" : EndpointHost) + ":" + EndpointPort;
		/// <summary>خلاصهٔ بی‌کلید برای لاگ/رابط: آدرس IPv6 و مقصد.</summary>
		internal string Summary => "آدرس IPv6 ‏" + string.Join("، ", Addresses) + " • مقصد " + Endpoint;
	}

	static bool ValidKey(string b64)
	{
		try { return b64 != null && Convert.FromBase64String(b64.Trim()).Length == 32; } catch { return false; }
	}
	static string NormIp(string s)
	{
		return IPAddress.TryParse((s ?? "").Trim().Trim('[', ']'), out var ip) ? ip.ToString() : null;
	}
	/// <summary>IPv6 عمومی (2000::/3)؟ آدرس route64 باید چنین باشد؛ ULA/loopback خروجی اینترنت نیست.</summary>
	internal static bool GlobalV6(string s)
	{
		if (!IPAddress.TryParse((s ?? "").Trim().Trim('[', ']'), out var ip) || ip.AddressFamily != AddressFamily.InterNetworkV6) return false;
		return (ip.GetAddressBytes()[0] & 0xE0) == 0x20;
	}

	/// <summary>
	/// کانفیگ WireGuard دانلودشده از manager.route64.org (‎.conf) → Config؛ خطا = متن فارسی دقیق (بدون کلید).
	/// فقط یک [Peer]؛ AllowedIPs باید همهٔ IPv6 را بپوشاند (‎::/0 یا ‎::/1+8000::/1) وگرنه خروجی ناقص است و رد می‌شود.
	/// دستورهای PostUp/Table و مانند آن هرگز اجرا نمی‌شوند (هشدار فارسی).
	/// </summary>
	internal static (Config Cfg, string Error) Parse(string text)
	{
		var c = new Config();
		string section = null;
		int peers = 0;
		var allowed = new List<string>();
		foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
		{
			var line = raw.Trim().TrimStart('﻿');
			if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
			if (line.StartsWith("[") && line.EndsWith("]"))
			{
				section = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant();
				if (section == "peer" && ++peers > 1) return (null, "کانفیگ بیش از یک [Peer] دارد؛ کانفیگ route64 فقط یک سرور دارد");
				continue;
			}
			int eq = line.IndexOf('=');
			if (eq <= 0) return (null, "سطر نامفهوم در کانفیگ: «" + line.Substring(0, Math.Min(40, line.Length)) + "»");
			string key = line.Substring(0, eq).Trim().ToLowerInvariant(), val = line.Substring(eq + 1).Trim();
			int hash = val.IndexOf('#'); if (hash >= 0) val = val.Substring(0, hash).Trim();
			if (section == "interface")
			{
				switch (key)
				{
					case "privatekey": c.PrivateKey = val; break;
					case "address":
						foreach (var a in val.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
						{
							var parts = a.Split('/');
							string ip = NormIp(parts[0]);
							if (ip == null) return (null, "Address در کانفیگ معتبر نیست: «" + a + "»");
							if (!ip.Contains(":")) { c.Warnings.Add("آدرس IPv4 کانفیگ استفاده نمی‌شود (route64 فقط IPv6 می‌دهد)"); continue; }
							if (!GlobalV6(ip)) return (null, "Address ‏IPv6 کانفیگ عمومی نیست: «" + a + "»");
							int pre = parts.Length > 1 && int.TryParse(parts[1], out int p) ? p : 128;
							if (pre < 0 || pre > 128) return (null, "پیشوند Address معتبر نیست: «" + a + "»");
							c.Addresses.Add(ip + "/" + pre);
						}
						break;
					case "dns":
						foreach (var d in val.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
							if (NormIp(d) is string nd) c.Dns.Add(nd);
						break;
					case "mtu": int.TryParse(val, out c.Mtu); break;
					case "listenport": break;
					default: c.Warnings.Add("گزینهٔ «" + key + "» در [Interface] نادیده گرفته شد (اجرا نمی‌شود)"); break;
				}
			}
			else if (section == "peer")
			{
				switch (key)
				{
					case "publickey": c.PublicKey = val; break;
					case "presharedkey": c.PresharedKey = val; break;
					case "allowedips": allowed.AddRange(val.Split(',').Select(x => x.Trim().ToLowerInvariant()).Where(x => x.Length > 0)); break;
					case "endpoint":
						var ep = ParseEndpoint(val);
						if (ep == null) return (null, "Endpoint در کانفیگ معتبر نیست: «" + val + "»");
						c.EndpointHost = ep.Value.Host; c.EndpointPort = ep.Value.Port;
						break;
					case "persistentkeepalive": int.TryParse(val, out c.KeepAlive); break;
					default: c.Warnings.Add("گزینهٔ «" + key + "» در [Peer] نادیده گرفته شد"); break;
				}
			}
			else return (null, "کانفیگ باید با [Interface] و [Peer] شروع شود (از manager.route64.org دانلود کنید)");
		}
		if (!ValidKey(c.PrivateKey)) return (null, "PrivateKey در [Interface] نیست یا معتبر نیست (کلید WireGuard سی‌ودوبایتی)");
		if (!ValidKey(c.PublicKey)) return (null, "PublicKey در [Peer] نیست یا معتبر نیست");
		if (c.PresharedKey != null && !ValidKey(c.PresharedKey)) return (null, "PresharedKey معتبر نیست");
		if (c.Addresses.Count == 0) return (null, "Address ‏IPv6 عمومی در [Interface] نیست؛ این کانفیگ route64 نیست");
		if (c.EndpointHost == null) return (null, "Endpoint در [Peer] نیست");
		bool allV6 = allowed.Contains("::/0") || (allowed.Contains("::/1") && allowed.Contains("8000::/1"));
		if (!allV6) return (null, "AllowedIPs همهٔ IPv6 را نمی‌پوشاند (باید ::/0 یا ::/1, 8000::/1 باشد)؛ خروجی ناقص می‌شود");
		if (allowed.Any(a => a == "0.0.0.0/0")) c.Warnings.Add("AllowedIPs شامل IPv4 است ولی route64 فقط IPv6 می‌دهد؛ IPv4 از واسط می‌رود یا بسته است");
		if (!IPAddress.TryParse(c.EndpointHost, out _)) c.Warnings.Add("Endpoint نام دامنه است؛ کانفیگ با IP مقصد مطمئن‌تر است (در manager همان را بگیرید)");
		// زنجیره‌ای داخل واسط: MTU کوچک‌تر تا بستهٔ داخلی + سربار WireGuard بیرونی تکه‌تکه نشود
		c.Mtu = 1240;
		c.KeepAlive = c.KeepAlive <= 0 ? 15 : Math.Max(10, Math.Min(25, c.KeepAlive));
		return (c, null);
	}

	/// <summary>host:port یا [v6]:port؛ null = نامعتبر.</summary>
	internal static (string Host, int Port)? ParseEndpoint(string v)
	{
		v = (v ?? "").Trim();
		string host; int port;
		if (v.StartsWith("["))
		{
			int close = v.IndexOf(']');
			if (close <= 1 || close + 1 >= v.Length || v[close + 1] != ':' || !int.TryParse(v.Substring(close + 2), out port)) return null;
			host = NormIp(v.Substring(1, close - 1));
			if (host == null || !host.Contains(":")) return null;
		}
		else
		{
			int colon = v.LastIndexOf(':');
			if (colon <= 0 || !int.TryParse(v.Substring(colon + 1), out port)) return null;
			host = v.Substring(0, colon).Trim();
			if (host.Length == 0 || host.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '.' || ch == '-' || ch == ':'))) return null;
			host = NormIp(host) ?? host.ToLowerInvariant();
		}
		return port >= 1 && port <= 65535 ? (host, port) : ((string, int)?)null;
	}

	/// <summary>xray فقط آدرس میزبان می‌پذیرد (/128 برای IPv6)؛ پیشوند کانفیگ route64 (مثل /64) باید حذف شود وگرنه xray اصلاً بالا نمی‌آید.</summary>
	internal static string HostAddress(string a) => NormIp((a ?? "").Split('/')[0]) + "/128";

	static string J(string v)
	{
		var sb = new StringBuilder("\"");
		foreach (var ch in v ?? "") { if (ch == '"' || ch == '\\') sb.Append('\\').Append(ch); else if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4")); else sb.Append(ch); }
		return sb.Append('"').ToString();
	}

	/// <summary>
	/// پیکربندی xray: SOCKS محلی ← مسیریابی بر اساس خانوادهٔ IP مقصد: IPv6 به WireGuard ‏route64 (که خودش از داخل
	/// SOCKS واسط شماره می‌گیرد، proxySettings)، IPv4 به واسط یا blackhole. DNS خود xray از داخل route64 می‌رود
	/// (برچسب dns) تا نام‌ها بیرون تونل حل نشوند؛ در حالت «IPv4 بسته» فقط AAAA پرسیده می‌شود.
	/// خروجی پیش‌فرض (اولی) route64 است: مقصد نامعلوم هرگز مستقیم نمی‌رود (fail-closed).
	/// </summary>
	internal static string XrayConfig(Config c, int uplinkPort, string ipv4Mode, int port = Port)
	{
		if (c == null || uplinkPort <= 0) return null;
		bool block = Ipv4Mode(ipv4Mode) == Ipv4Block;
		var dns = c.Dns.Where(d => d.Contains(":")).Take(2).ToList();
		if (dns.Count == 0) dns = new List<string> { "2606:4700:4700::1111", "2001:4860:4860::8888" };
		return "{\n  \"log\": { \"loglevel\": \"warning\", \"access\": \"none\" },\n"
			+ "  \"dns\": { \"servers\": [" + string.Join(", ", dns.Select(J)) + "], \"tag\": \"dns\", \"queryStrategy\": \"" + (block ? "UseIPv6" : "UseIP") + "\" },\n"
			+ $"  \"inbounds\": [ {{ \"listen\": \"127.0.0.1\", \"port\": {port}, \"protocol\": \"socks\", \"tag\": \"socks-in\", \"settings\": {{ \"udp\": true, \"auth\": \"noauth\" }}, \"sniffing\": {{ \"enabled\": true, \"destOverride\": [\"http\", \"tls\", \"quic\"], \"routeOnly\": true }} }} ],\n"
			+ "  \"outbounds\": [\n"
			+ "    { \"protocol\": \"wireguard\", \"tag\": \"route64\", \"proxySettings\": { \"tag\": \"uplink\", \"transportLayer\": true }, \"settings\": { \"secretKey\": " + J(c.PrivateKey)
			+ ", \"address\": [" + string.Join(", ", c.Addresses.Select(a => J(HostAddress(a)))) + "], \"mtu\": " + c.Mtu + ", \"noKernelTun\": true, \"domainStrategy\": \"ForceIPv6\""
			+ ", \"peers\": [{ \"publicKey\": " + J(c.PublicKey) + (c.PresharedKey != null ? ", \"preSharedKey\": " + J(c.PresharedKey) : "")
			+ ", \"endpoint\": " + J(c.Endpoint) + ", \"keepAlive\": " + c.KeepAlive + ", \"allowedIPs\": [\"::/0\"] }] } },\n"
			+ "    { \"protocol\": \"socks\", \"tag\": \"uplink\", \"settings\": { \"servers\": [{ \"address\": \"127.0.0.1\", \"port\": " + uplinkPort + " }] } },\n"
			+ "    { \"protocol\": \"blackhole\", \"tag\": \"block\" }\n  ],\n"
			+ "  \"routing\": { \"domainStrategy\": \"IPIfNonMatch\", \"rules\": [\n"
			+ "    { \"type\": \"field\", \"inboundTag\": [\"dns\"], \"outboundTag\": \"route64\" },\n"
			+ "    { \"type\": \"field\", \"ip\": [\"::/0\"], \"outboundTag\": \"route64\" },\n"
			+ "    { \"type\": \"field\", \"ip\": [\"0.0.0.0/0\"], \"outboundTag\": \"" + (block ? "block" : "uplink") + "\" }\n  ] }\n}\n";
	}

	/// <summary>
	/// داوری آزمون نشتی (محض): خروجی IPv6 باید دقیقاً یکی از آدرس‌های route64 باشد (NAT در کار نیست؛ آدرس مسیریابی‌شده است).
	/// IPv4: در حالت «بسته» نباید خروجی داشته باشد؛ در حالت «از واسط» نباید IP واقعی کاربر (homeIp، پیش از تونل) باشد.
	/// </summary>
	internal static (bool Ok, string Fa) LeakVerdict(string v6Exit, string v4Exit, Config c, string homeIp, string ipv4Mode)
	{
		string v6 = NormIp(v6Exit), v4 = NormIp(v4Exit);
		if (v6 == null || !v6.Contains(":")) return (false, "خروجی IPv6 دیده نشد (دست‌دهی route64 هنوز کامل نیست)");
		if (c == null || !c.Addresses.Any(a => NormIp(a.Split('/')[0]) == v6))
			return (false, "خروجی IPv6 ‏" + v6 + " با آدرس route64 یکی نیست — نشتی یا تونل دیگری در میان است");
		if (Ipv4Mode(ipv4Mode) == Ipv4Block)
			return v4 == null
				? (true, "آزمون نشتی ✓ خروجی IPv6 ‏" + v6 + " (route64) و IPv4 بسته است")
				: (false, "IPv4 بسته بود ولی خروجی IPv4 ‏" + v4 + " دیده شد — نشتی");
		if (v4 == null) return (false, "خروجی IPv6 درست است ولی IPv4 از واسط جواب نداد");
		if (v4.Contains(":")) return (false, "آزمون IPv4 خروجی IPv6 داد: " + v4);
		if (!string.IsNullOrEmpty(homeIp) && NormIp(homeIp) == v4)
			return (false, "خروجی IPv4 همان IP واقعی شماست (" + v4 + ") — از واسط نرفته است");
		return (true, "آزمون نشتی ✓ خروجی IPv6 ‏" + v6 + " (route64) و IPv4 ‏" + v4 + " (از واسط، نه IP واقعی شما)");
	}

	// ── ورود و ساخت خودکار تونل در manager (مالک: کاربر فقط حساب+رمز می‌دهد، مثل فایرفاکس) ──
	// API عمومی برای ساخت تونل نیست؛ مدیر Django/allauth است: فرم ورود /account/login/ (csrfmiddlewaretoken+login+password)
	// و فرم‌های وب Tunnelbroker. برنامه همان فرم‌ها را خودش پر می‌کند؛ وارد کردن دستی فقط پشتیبان است.
	// امنیت: هر نشانی (ریدایرکت، پیوند، action فرم) پیش از درخواست باید HTTPS و خود manager.route64.org باشد؛
	// رمز هرگز به میزبان دیگر یا http نمی‌رود. خطاها از هم جدا هستند: 403 ≠ رمز اشتباه ≠ 429 ≠ TLS ≠ مهلت.
	internal const string LoginButton = "ورود به route64 و ساخت خودکار تونل";
	internal const string LoginUrl = ManagerUrl + "/account/login/";
	internal const string Origin = ManagerUrl; // Origin درخواست‌های POST فرم مدیر
	internal const int MaxRedirects = 5;

	/// <summary>رمز فقط روی HTTPS و فقط به خود manager می‌رود؛ ریدایرکت به http یا میزبان دیگر = توقف پیش از POST رمز.</summary>
	internal static bool IsHttpsManager(string url) =>
		Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host == "manager.route64.org"
		&& u.Port == 443 && string.IsNullOrEmpty(u.UserInfo);
	internal const string NotHttps = "ورود route64 متوقف شد: صفحهٔ ورود روی HTTPS امن manager.route64.org نیست؛ رمز فرستاده نشد";
	internal const string BadFormAction = "ورود route64 متوقف شد: مقصد فرم روی HTTPS امن manager.route64.org نیست؛ رمز فرستاده نشد";
	internal const string TlsError = "گواهی امن (TLS) manager.route64.org تأیید نشد؛ رمز فرستاده نشد. اول یک روش دیگر را وصل کنید و دوباره بزنید";
	internal const string TimeoutError = "مهلت رسیدن به manager.route64.org تمام شد (پاسخی نیامد)؛ اول یک روش دیگر را وصل کنید و دوباره بزنید";
	internal const string CancelledError = "ورود route64 لغو شد";
	internal const string ForbiddenError = "manager.route64.org درخواست را رد کرد (403)؛ این خطای نام کاربری/رمز نیست — بررسی امنیتی یا CSRF مدیر است. اول یک روش دیگر را وصل کنید، یا یک بار در مرورگر وارد manager شوید و دوباره بزنید";
	internal const string RateLimitError = "manager.route64.org فعلاً درخواست‌های ورود را محدود کرده است (429)؛ چند دقیقه صبر کنید و دوباره بزنید";
	internal const string LoginFailedError = "ورود route64 رد شد؛ نام کاربری/رمز را چک کنید (اگر حساب ندارید، اول در manager.route64.org بسازید)";
	internal const string TwoFactorError = "حساب route64 کد دومرحله‌ای (2FA) می‌خواهد؛ یک بار در مرورگر در manager.route64.org وارد شوید و کد را بزنید، یا وارد کردن دستی کانفیگ پایین همین پنجره را استفاده کنید";
	internal const string ConfirmEmailError = "ایمیل حساب route64 هنوز تأیید نشده است؛ پیوند تأیید را از ایمیل‌تان باز کنید و بعد دوباره بزنید";
	internal const string TooManyRedirectsError = "manager.route64.org بیش از حد ریدایرکت کرد؛ ورود route64 متوقف شد و رمز به مقصد نامعلوم فرستاده نشد";

	/// <summary>خطای HTTP صفحه‌های مدیر (غیر از داوری ورود): 403 و 429 جدا از بقیه‌اند؛ null = صفحه سالم است.</summary>
	internal static string HttpPageError(int status) => status switch
	{
		403 => ForbiddenError,
		429 => RateLimitError,
		>= 400 => "manager.route64.org پاسخ خطا داد (HTTP " + status + ")؛ اول یک روش دیگر را وصل کنید و دوباره بزنید",
		_ => null,
	};

	/// <summary>خطای TLS/گواهی از متن زنجیرهٔ استثنا جدا می‌شود تا با «سایت باز نشد» یکی نشود.</summary>
	internal static bool IsTlsFailure(string chain) => chain != null &&
		(chain.IndexOf("AuthenticationException", StringComparison.OrdinalIgnoreCase) >= 0
		|| chain.IndexOf("TrustFailure", StringComparison.OrdinalIgnoreCase) >= 0
		|| chain.IndexOf("SecureChannelFailure", StringComparison.OrdinalIgnoreCase) >= 0
		|| chain.IndexOf("certificate", StringComparison.OrdinalIgnoreCase) >= 0
		|| chain.IndexOf("SSL", StringComparison.OrdinalIgnoreCase) >= 0
		|| chain.IndexOf("TLS", StringComparison.OrdinalIgnoreCase) >= 0);

	/// <summary>
	/// خطای TLS از خود استثنا و زنجیرهٔ داخلی‌اش: AuthenticationException یا WebException با وضعیت
	/// TrustFailure/SecureChannelFailure (در net48 خطای گواهی HttpClient همین‌طور بالا می‌آید).
	/// </summary>
	internal static bool IsTlsFailure(Exception ex)
	{
		for (var e = ex; e != null; e = e.InnerException)
		{
			if (e is System.Security.Authentication.AuthenticationException) return true;
			if (e is WebException we && (we.Status == WebExceptionStatus.TrustFailure || we.Status == WebExceptionStatus.SecureChannelFailure)) return true;
			if (e is AggregateException agg && agg.InnerExceptions.Any(IsTlsFailure)) return true;
		}
		return false;
	}

	/// <summary>تمام شدن مهلت (نه لغو کاربر): TimeoutException، WebException.Timeout یا لغو داخلی HttpClient.</summary>
	internal static bool IsTimeout(Exception ex)
	{
		for (var e = ex; e != null; e = e.InnerException)
		{
			if (e is TimeoutException) return true;
			if (e is WebException we && we.Status == WebExceptionStatus.Timeout) return true;
			if (e is SocketException se && se.SocketErrorCode == SocketError.TimedOut) return true;
			if (e is AggregateException agg && agg.InnerExceptions.Any(IsTimeout)) return true;
		}
		return ex is OperationCanceledException; // لغو کاربر پیش از این جدا می‌شود؛ لغو باقی‌مانده مهلت HttpClient است
	}

	// ── خواندن فرم‌های HTML مدیر ──
	static string Attr(string tag, string name)
	{
		var m = System.Text.RegularExpressions.Regex.Match(tag ?? "", "(?:^|\\s)" + name + "\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s>]+))", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
		if (!m.Success) return null;
		string v = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value;
		return System.Net.WebUtility.HtmlDecode(v);
	}
	static bool HasAttr(string tag, string name) =>
		System.Text.RegularExpressions.Regex.IsMatch(tag ?? "", "(?:^|\\s)" + name + "(?:\\s*=|\\s|>|/>)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
	static List<string> InputTags(string html) =>
		System.Text.RegularExpressions.Regex.Matches(html ?? "", "<input\\b[^>]*>", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
			.Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).ToList();

	/// <summary>فرم‌های صفحه: (برچسب آغازین فرم، بدنه). صفحهٔ بی‌فرم = یک فرم ضمنی با کل صفحه (قطعه‌های آزمایشی).</summary>
	static List<(string Tag, string Body)> Forms(string html)
	{
		var l = new List<(string, string)>();
		foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html ?? "", "<form\\b([^>]*)>(.*?)</form\\s*>", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
			l.Add(("<form" + m.Groups[1].Value + ">", m.Groups[2].Value));
		if (l.Count == 0 && (html ?? "").IndexOf("<input", StringComparison.OrdinalIgnoreCase) >= 0) l.Add(("", html));
		return l;
	}

	internal static string Csrf(string html)
	{
		foreach (var tag in InputTags(html))
			if (string.Equals(Attr(tag, "name"), "csrfmiddlewaretoken", StringComparison.OrdinalIgnoreCase))
				return Attr(tag, "value");
		return null;
	}

	/// <summary>شناسهٔ مرورگر مدیر: اسکریپت صفحه آن را در data-browser-id می‌گذارد و فرم ورود در bid_ls می‌فرستد.</summary>
	internal static string BrowserId(string html)
	{
		var m = System.Text.RegularExpressions.Regex.Match(html ?? "", "data-browser-id\\s*=\\s*(?:\"([^\"]+)\"|'([^']+)')", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
		return m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) : null;
	}

	/// <summary>فرم ورود = فرمی که فیلد رمز دارد (نه فرم جست‌وجو/خروج/ورود اجتماعی کنار صفحه).</summary>
	static (string Tag, string Body)? LoginFormTag(string html)
	{
		var forms = Forms(html);
		foreach (var f in forms)
			if (InputTags(f.Body).Any(t => string.Equals(Attr(t, "type"), "password", StringComparison.OrdinalIgnoreCase)
				|| string.Equals(Attr(t, "name"), "password", StringComparison.OrdinalIgnoreCase))) return f;
		foreach (var f in forms)
			if (InputTags(f.Body).Any(t => string.Equals(Attr(t, "name"), "login", StringComparison.OrdinalIgnoreCase))) return f;
		return forms.Count > 0 ? forms[0] : ((string, string)?)null;
	}

	/// <summary>
	/// فیلدهای POST ورود allauth از خود صفحه: csrfmiddlewaretoken و hiddenهای همان فرم، bid_ls از
	/// data-browser-id (یا مقدار آمادهٔ خود فیلد)، login، password و remember. رمز فقط همین‌جا می‌نشیند.
	/// </summary>
	internal static Dictionary<string, string> LoginForm(string html, string user, string password)
	{
		var d = new Dictionary<string, string>();
		var form = LoginFormTag(html);
		string body = form?.Body ?? "";
		string remember = null;
		foreach (var tag in InputTags(body))
		{
			string name = Attr(tag, "name"); if (name == null || HasAttr(tag, "disabled")) continue;
			string type = (Attr(tag, "type") ?? "text").ToLowerInvariant();
			if (type == "hidden" && !d.ContainsKey(name)) d[name] = Attr(tag, "value") ?? "";
			else if (string.Equals(name, "remember", StringComparison.OrdinalIgnoreCase)) remember = Attr(tag, "value") ?? "on";
		}
		string csrf = Csrf(body); if (csrf != null) d["csrfmiddlewaretoken"] = csrf;
		string bid = d.TryGetValue("bid_ls", out var ready) && ready.Length > 0 ? ready : BrowserId(html);
		if (bid != null) d["bid_ls"] = bid;
		else if (InputTags(body).Any(t => string.Equals(Attr(t, "name"), "bid_ls", StringComparison.OrdinalIgnoreCase))) d["bid_ls"] = "";
		d["login"] = (user ?? "").Trim();
		d["password"] = password ?? "";
		d["remember"] = string.IsNullOrEmpty(remember) ? "on" : remember;
		return d;
	}

	/// <summary>نشانی نسبی/مطلق نسبت به صفحهٔ فعلی → فقط اگر HTTPS و خود manager باشد؛ وگرنه null (توقف پیش از درخواست).</summary>
	internal static string ResolveManager(string baseUrl, string href)
	{
		if (string.IsNullOrWhiteSpace(href)) return IsHttpsManager(baseUrl) ? baseUrl : null;
		if (!Uri.TryCreate(IsHttpsManager(baseUrl) ? new Uri(baseUrl) : new Uri(ManagerUrl + "/"), href.Trim(), out var u)) return null;
		return IsHttpsManager(u.ToString()) ? u.ToString() : null;
	}

	static bool IsTunnelPath(string url)
	{
		if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return false;
		return u.AbsolutePath.Split('/').Any(s => s.IndexOf("tunnel", StringComparison.OrdinalIgnoreCase) >= 0
			|| string.Equals(s, "tb", StringComparison.OrdinalIgnoreCase));
	}

	/// <summary>
	/// مقصد POST فرم ورود: action خود فرم، فقط HTTPS و خود manager و مسیر ورود (یا خود صفحهٔ فعلی)؛
	/// action خالی = همان صفحه. null = مقصد نامعتبر و رمز فرستاده نمی‌شود.
	/// </summary>
	internal static string LoginAction(string html, string baseUrl)
	{
		var form = LoginFormTag(html);
		string action = form == null ? null : Attr(form.Value.Tag, "action");
		string url = ResolveManager(baseUrl, action);
		if (url == null) return null;
		return url == baseUrl || new Uri(url).AbsolutePath.IndexOf("login", StringComparison.OrdinalIgnoreCase) >= 0 ? url : null;
	}

	/// <summary>
	/// داوری پاسخ ورود: null = وارد شدیم. 429 و 403 جدا، بعد کد دومرحله‌ای و تأیید ایمیل (از نشانی/صفحه)،
	/// بعد errorlist/alert-danger خود Django و ماندن روی صفحهٔ ورود = نام کاربری/رمز رد شد.
	/// </summary>
	internal static string LoginVerdict(int status, string url, string html)
	{
		if (status == 429) return RateLimitError;
		if (status == 403) return ForbiddenError;
		string u = (url ?? "").ToLowerInvariant(), h = html ?? "";
		string hl = h.ToLowerInvariant();
		if (u.Contains("confirm-email") || u.Contains("email-confirmation") || u.Contains("verify-email")
			|| hl.Contains("verify your email") || hl.Contains("confirm your email") || hl.Contains("email verification"))
			return ConfirmEmailError;
		if (u.Contains("mfa") || u.Contains("two-factor") || u.Contains("2fa") || u.Contains("verify-code") || u.Contains("confirm-login-code")
			|| hl.Contains("authenticator code") || hl.Contains("two-factor authentication") || hl.Contains("کد دومرحله"))
			return TwoFactorError;
		if (status >= 400) return HttpPageError(status);
		if (hl.Contains("errorlist") || hl.Contains("alert-danger")) return LoginFailedError;
		if (u.Contains("/account/login")) return LoginFailedError;
		if (InputTags(h).Any(t => string.Equals(Attr(t, "name"), "password", StringComparison.OrdinalIgnoreCase))
			&& InputTags(h).Any(t => string.Equals(Attr(t, "name"), "login", StringComparison.OrdinalIgnoreCase)))
			return LoginFailedError;
		return null;
	}

	/// <summary>پیوندهای صفحه (href + متن) برای پیدا کردن Tunnelbroker / Add / Show Config بدون حدس مسیر ثابت.</summary>
	internal static List<(string Href, string Text)> Links(string html)
	{
		var l = new List<(string, string)>();
		foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html ?? "", "<a\\b[^>]*href\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)')[^>]*>(.*?)</a\\s*>", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
		{
			string href = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
			string t = System.Text.RegularExpressions.Regex.Replace(m.Groups[3].Value, "<[^>]+>", " ").Trim();
			l.Add((System.Net.WebUtility.HtmlDecode(href), System.Net.WebUtility.HtmlDecode(t)));
		}
		return l;
	}

	/// <summary>
	/// پیوند تونل از صفحه: فقط هم‌میزبان manager روی HTTPS و فقط پیوند تونل (مسیر tunnel/tb یا متن tunnel)؛
	/// پیوند بیرونی، http، حساب/خروج/ورود هرگز برگردانده نمی‌شود. سوزن چندکلمه‌ای = همهٔ کلمه‌ها در href+متن.
	/// </summary>
	internal static string FindLink(string html, params string[] needles)
	{
		foreach (var x in Links(html))
		{
			string url = ResolveManager(LoginUrl, x.Href);
			if (url == null) continue;
			string path = new Uri(url).AbsolutePath.ToLowerInvariant();
			if (path.Contains("/account/") || path.Contains("logout") || path.Contains("login")) continue;
			if (!IsTunnelPath(url) && (x.Href + " " + x.Text).IndexOf("tunnel", StringComparison.OrdinalIgnoreCase) < 0) continue;
			string hay = (x.Href + " " + x.Text).ToLowerInvariant();
			if (needles.Any(n => n.ToLowerInvariant().Split(' ').Where(w => w.Length > 0).All(w => hay.Contains(w)))) return x.Href;
		}
		return null;
	}

	/// <summary>متن کانفیگ WireGuard از صفحهٔ مدیر (Show Config)؛ null = نیست. برچسب‌های HTML و &amp; پاک می‌شوند.</summary>
	internal static string ExtractConfig(string html)
	{
		string t = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(html ?? "", "<br\\s*/?>|</p>|</div>|</pre>|</code>", "\n", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
		t = System.Text.RegularExpressions.Regex.Replace(t, "<[^>]+>", "");
		int i = t.IndexOf("[Interface]", StringComparison.OrdinalIgnoreCase);
		if (i < 0) return null;
		string c = t.Substring(i);
		int j = c.IndexOf("[Peer]", StringComparison.OrdinalIgnoreCase);
		if (j < 0) return null;
		// تا پایان خط‌های کلید/مقدار بعد از [Peer]
		var lines = c.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
		var keep = new List<string>(); bool peer = false;
		foreach (var ln in lines)
		{
			if (ln.StartsWith("[")) { keep.Add(ln); peer = ln.IndexOf("Peer", StringComparison.OrdinalIgnoreCase) >= 0; continue; }
			if (System.Text.RegularExpressions.Regex.IsMatch(ln, "^[A-Za-z]+\\s*=")) keep.Add(ln);
			else if (peer && keep.Count > 3) break;
		}
		string text = string.Join("\n", keep);
		return Parse(text).Cfg != null ? text : null;
	}

	/// <summary>فرم ساخت تونل = فرمی با action هم‌میزبانِ تونل یا فیلد endpoint/type/location؛ فرم‌های دیگر صفحه نادیده گرفته می‌شوند.</summary>
	static (string Tag, string Body)? TunnelFormTag(string html, string baseUrl)
	{
		(string, string)? best = null; int bestScore = -1;
		foreach (var f in Forms(html))
		{
			string action = Attr(f.Tag, "action");
			string url = ResolveManager(baseUrl ?? LoginUrl, action);
			if (!string.IsNullOrWhiteSpace(action) && url == null) continue; // action بیرونی/http: این فرم ما نیست
			string names = string.Join(" ", InputTags(f.Body).Select(t => (Attr(t, "name") ?? "").ToLowerInvariant()));
			names += " " + string.Join(" ", System.Text.RegularExpressions.Regex.Matches(f.Body, "<select\\b[^>]*>", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
				.Cast<System.Text.RegularExpressions.Match>().Select(m => (Attr(m.Value, "name") ?? "").ToLowerInvariant()));
			int score = (url != null && IsTunnelPath(url) ? 4 : 0)
				+ (names.Contains("endpoint") || names.Contains("remote") ? 4 : 0)
				+ (names.Contains("tunnel") ? 2 : 0)
				+ (names.Contains("location") || names.Contains("region") || names.Contains("server") ? 1 : 0);
			if (score > bestScore) { bestScore = score; best = f; }
		}
		return bestScore > 0 ? best : ((string, string)?)null;
	}

	/// <summary>مقصد POST فرم ساخت تونل: فقط HTTPS، خود manager و مسیر تونل (یا خود صفحهٔ ساخت)؛ وگرنه null.</summary>
	internal static string TunnelAction(string html, string baseUrl)
	{
		var form = TunnelFormTag(html, baseUrl);
		if (form == null) return null;
		string url = ResolveManager(baseUrl, Attr(form.Value.Tag, "action"));
		if (url == null) return null;
		return url == baseUrl || IsTunnelPath(url) ? url : null;
	}

	static bool IsEndpointField(string name)
	{
		string n = name.ToLowerInvariant();
		return n.Contains("endpoint") || n.Contains("remote")
			|| n == "ipv4" || n.Contains("ipv4_endpoint") || n.Contains("ipv4_address") || n.Contains("client_ipv4");
	}

	/// <summary>
	/// فیلدهای فرم ساخت تونل، همان‌طور که مرورگر می‌فرستاد: فقط فیلدهای خود فرم تونل (نه جست‌وجو/خروج)،
	/// checkbox/radio فقط اگر checked باشند (پیش‌فرض صفحه)، select با WireGuard/Frankfurt یا گزینهٔ selected،
	/// و endpoint فقط اگر خالی باشد با IP خروجی واسط پر می‌شود — مقدار آمادهٔ فیلد ipv4 هرگز بازنویسی نمی‌شود.
	/// </summary>
	internal static Dictionary<string, string> TunnelForm(string html, string endpointIp)
	{
		var d = new Dictionary<string, string>();
		var form = TunnelFormTag(html, LoginUrl);
		if (form == null) return d;
		string body = form.Value.Body;
		bool epOk = IPAddress.TryParse((endpointIp ?? "").Trim(), out var ep) && ep.AddressFamily == AddressFamily.InterNetwork;
		foreach (var tag in InputTags(body))
		{
			string name = Attr(tag, "name"); if (name == null || HasAttr(tag, "disabled")) continue;
			string type = (Attr(tag, "type") ?? "text").ToLowerInvariant();
			if (type == "submit" || type == "button" || type == "image" || type == "reset" || type == "file" || type == "password") continue;
			if (type == "checkbox" || type == "radio")
			{
				if (!HasAttr(tag, "checked") || d.ContainsKey(name)) continue;
				d[name] = Attr(tag, "value") ?? "on";
				continue;
			}
			if (d.ContainsKey(name)) continue;
			string v = Attr(tag, "value") ?? "";
			if (v.Length == 0 && epOk && IsEndpointField(name)) v = ep.ToString();
			d[name] = v;
		}
		foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(body, "<select\\b([^>]*)>(.*?)</select\\s*>", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
		{
			string tag = "<select" + m.Groups[1].Value + ">";
			string name = Attr(tag, "name"); if (name == null || HasAttr(tag, "disabled") || d.ContainsKey(name)) continue;
			var opts = System.Text.RegularExpressions.Regex.Matches(m.Groups[2].Value, "<option\\b([^>]*)>(.*?)</option\\s*>", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase)
				.Cast<System.Text.RegularExpressions.Match>()
				.Select(o => (Tag: "<option" + o.Groups[1].Value + ">", Text: System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(o.Groups[2].Value, "<[^>]+>", "").Trim())))
				.Where(o => !HasAttr(o.Tag, "disabled"))
				.Select(o => (V: Attr(o.Tag, "value") ?? o.Text, o.Text, Sel: HasAttr(o.Tag, "selected"))).ToList();
			if (opts.Count == 0) continue;
			string n = name.ToLowerInvariant();
			(string V, string Text, bool Sel) pick = (null, null, false);
			if (n.Contains("type") || n.Contains("protocol") || n.Contains("kind"))
				pick = opts.FirstOrDefault(o => o.Text.IndexOf("wireguard", StringComparison.OrdinalIgnoreCase) >= 0 || o.V.IndexOf("wireguard", StringComparison.OrdinalIgnoreCase) >= 0);
			else if (n.Contains("location") || n.Contains("region") || n.Contains("server") || n.Contains("city") || n.Contains("country") || n.Contains("datacenter") || n.Contains("site"))
				pick = opts.FirstOrDefault(o => o.Text.IndexOf("frankfurt", StringComparison.OrdinalIgnoreCase) >= 0
					|| string.Equals(o.V, "fra", StringComparison.OrdinalIgnoreCase) || o.V.StartsWith("fra", StringComparison.OrdinalIgnoreCase));
			if (pick.V == null) pick = opts.FirstOrDefault(o => o.Sel);
			if (pick.V == null) pick = opts.FirstOrDefault(o => o.V.Length > 0);
			d[name] = pick.V ?? opts[0].V;
		}
		foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(body, "<textarea\\b([^>]*)>(.*?)</textarea\\s*>", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
		{
			string tag = "<textarea" + m.Groups[1].Value + ">";
			string name = Attr(tag, "name"); if (name == null || HasAttr(tag, "disabled") || d.ContainsKey(name)) continue;
			d[name] = System.Net.WebUtility.HtmlDecode(m.Groups[2].Value).Trim();
		}
		return d;
	}

	/// <summary>فرم برگشتی خطا دارد؟ (errorlist/alert-danger خود Django روی فرم ساخت تونل)</summary>
	internal static bool FormHasError(string html) =>
		(html ?? "").IndexOf("errorlist", StringComparison.OrdinalIgnoreCase) >= 0
		|| (html ?? "").IndexOf("alert-danger", StringComparison.OrdinalIgnoreCase) >= 0;
}
