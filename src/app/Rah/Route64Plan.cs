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
	internal const string LoginButton = "ورود به route64 و ساخت خودکار تونل";
	internal static string Csrf(string html)
	{
		var m = System.Text.RegularExpressions.Regex.Match(html ?? "", "name=[\"']csrfmiddlewaretoken[\"'][^>]*value=[\"']([^\"']+)[\"']|value=[\"']([^\"']+)[\"'][^>]*name=[\"']csrfmiddlewaretoken[\"']");
		return m.Success ? (m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : m.Groups[2].Value) : null;
	}
	/// <summary>پیوندهای صفحه (href + متن) برای پیدا کردن Tunnelbroker / Add / Show Config بدون حدس مسیر ثابت.</summary>
	internal static List<(string Href, string Text)> Links(string html)
	{
		var l = new List<(string, string)>();
		foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html ?? "", "<a[^>]+href=[\"']([^\"']+)[\"'][^>]*>(.*?)</a>", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
		{
			string t = System.Text.RegularExpressions.Regex.Replace(m.Groups[2].Value, "<[^>]+>", " ").Trim();
			l.Add((System.Net.WebUtility.HtmlDecode(m.Groups[1].Value), System.Net.WebUtility.HtmlDecode(t)));
		}
		return l;
	}
	internal static string FindLink(string html, params string[] needles) =>
		Links(html).FirstOrDefault(x => needles.Any(n => (x.Href + " " + x.Text).IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0)).Href;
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
	/// <summary>فیلدهای فرم ساخت تونل: انتخاب WireGuard و Frankfurt (یا اولین شهر)، endpoint = IP خروجی واسط.</summary>
	internal static Dictionary<string, string> TunnelForm(string html, string endpointIp)
	{
		var d = new Dictionary<string, string>();
		string csrf = Csrf(html); if (csrf != null) d["csrfmiddlewaretoken"] = csrf;
		foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html ?? "", "<input[^>]+>", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
		{
			string tag = m.Value;
			string name = Attr(tag, "name"); if (name == null || d.ContainsKey(name)) continue;
			string type = (Attr(tag, "type") ?? "text").ToLowerInvariant();
			if (type == "submit" || type == "button" || type == "checkbox" || type == "radio" || type == "file") continue;
			string v = Attr(tag, "value") ?? "";
			if (name.IndexOf("endpoint", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("remote", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("ipv4", StringComparison.OrdinalIgnoreCase) >= 0) v = endpointIp ?? v;
			d[name] = v;
		}
		foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html ?? "", "<select[^>]*name=[\"']([^\"']+)[\"'][^>]*>(.*?)</select>", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
		{
			var opts = System.Text.RegularExpressions.Regex.Matches(m.Groups[2].Value, "<option[^>]*value=[\"']([^\"']*)[\"'][^>]*>(.*?)</option>", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.IgnoreCase)
				.Cast<System.Text.RegularExpressions.Match>().Select(o => (V: o.Groups[1].Value, T: System.Text.RegularExpressions.Regex.Replace(o.Groups[2].Value, "<[^>]+>", "").Trim())).Where(o => o.V.Length > 0).ToList();
			if (opts.Count == 0) continue;
			var pick = opts.FirstOrDefault(o => o.T.IndexOf("wireguard", StringComparison.OrdinalIgnoreCase) >= 0 || o.V.IndexOf("wireguard", StringComparison.OrdinalIgnoreCase) >= 0);
			if (pick.V == null) pick = opts.FirstOrDefault(o => o.T.IndexOf("frankfurt", StringComparison.OrdinalIgnoreCase) >= 0 || o.V.IndexOf("fra", StringComparison.OrdinalIgnoreCase) >= 0);
			d[m.Groups[1].Value] = pick.V ?? opts[0].V;
		}
		return d;
	}
	static string Attr(string tag, string name)
	{
		var m = System.Text.RegularExpressions.Regex.Match(tag, name + "=[\"']([^\"']*)[\"']", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
		return m.Success ? System.Net.WebUtility.HtmlDecode(m.Groups[1].Value) : null;
	}
}
