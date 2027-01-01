using System;
using System.Collections.Generic;
using System.Linq;

namespace Rah;

/// <summary>TunnelBear (owner 2027-01-01): login inside RahVPN, official OpenVPN config bundle
/// fetched at runtime (never embedded), configs built locally with inline CA/cert/key and the
/// account email/password as OpenVPN auth. Password is kept in memory only for the session —
/// never stored or logged; after restart the user signs in again. Free plan: 2GB/month,
/// 10GB in censored regions (Iran) per TunnelBear's Bandwidth Program; free server is
/// automatic (no country choice) — RahVPN picks the first working relay, it does not bypass
/// the plan restriction. GhostBear (obfs4) needs per-server secrets that are not public, so
/// it is NOT claimed; OpenVPN UDP/TCP 443 is the honest transport. Direct connections from
/// Iran are reported blocked, so the method may need another RahVPN method first (chain).</summary>
internal static class TunnelBearPlan
{
	internal const string Api = "https://api.tunnelbear.com";
	internal const string TokenUrl = Api + "/v2/token";
	internal const string SignupUrl = "https://www.tunnelbear.com/account/signup/";
	internal const string BundleUrl = "https://s3.amazonaws.com/tunnelbear/linux/openvpn.zip";
	internal const int Port = 10896;
	internal const string LoginButton = "ورود به حساب TunnelBear";
	internal const string SignupButton = "ساخت حساب TunnelBear";
	internal const string Desc = "حساب رایگان: ماهی ۲ گیگابایت (در ایران با برنامهٔ Bandwidth تا ۱۰ گیگابایت). سرور برای حساب رایگان خودکار است. رمز ذخیره و لاگ نمی‌شود؛ بعد از بستن برنامه دوباره وارد شوید.";
	internal const string IranNote = "اتصال مستقیم TunnelBear از ایران ممکن است بسته باشد؛ اگر وصل نشد اول با یک روش دیگر وصل شوید و بعد TunnelBear را بزنید (زنجیره‌ای).";
	internal const string GhostNote = "GhostBear واقعی (obfs4) راز سرور می‌خواهد و عمومی نیست؛ اینجا OpenVPN روی پورت ۴۴۳ است، نه GhostBear.";

	internal static bool ValidEmail(string e) =>
		!string.IsNullOrWhiteSpace(e) && e.Trim().Contains("@") && !e.Trim().Contains(" ");

	internal static string LoginBody(string email, string password) =>
		"{\"username\":" + JsonStr(email.Trim()) + ",\"password\":" + JsonStr(password) + ",\"device\":\"\",\"grant_type\":\"password\"}";

	internal static string JsonStr(string s) => "\"" + (s ?? "")
		.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r") + "\"";

	/// <summary>Token response → access token or null. Field names from published audits.</summary>
	internal static string ParseToken(string json)
	{
		if (string.IsNullOrEmpty(json)) return null;
		foreach (var key in new[] { "access_token", "token" })
		{
			int i = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
			if (i < 0) continue;
			int colon = json.IndexOf(':', i); if (colon < 0) continue;
			int q1 = json.IndexOf('"', colon); if (q1 < 0) continue;
			int q2 = json.IndexOf('"', q1 + 1); if (q2 < 0) continue;
			string v = json.Substring(q1 + 1, q2 - q1 - 1);
			if (v.Length > 8) return v;
		}
		return null;
	}

	internal static string ErrorText(int status) => status switch
	{
		401 or 403 => "ایمیل یا رمز TunnelBear درست نیست، یا حساب هنوز با ایمیل تأیید نشده است",
		429 => "تلاش‌های ورود زیاد شد؛ چند دقیقه صبر کنید و دوباره بزنید",
		_ => "ورود TunnelBear کامل نشد (کد " + status + ")؛ اگر از ایران وصلید اول با یک روش دیگر وصل شوید",
	};

	/// <summary>One .ovpn from the official bundle + shared CA/cert/key → self-contained config
	/// with inline blocks and auth. Null when the relay line or CA is missing.</summary>
	internal static string BuildOvpn(string ovpn, string ca, string cert, string key, string email, string password)
	{
		if (string.IsNullOrEmpty(ovpn) || string.IsNullOrEmpty(ca)) return null;
		var lines = new List<string>();
		bool hasRemote = false;
		foreach (var raw in ovpn.Replace("\r\n", "\n").Split('\n'))
		{
			string l = raw.Trim();
			if (l.Length == 0 || l.StartsWith("#") || l.StartsWith(";")) continue;
			string head = l.Split(' ', '\t')[0].ToLowerInvariant();
			if (head is "ca" or "cert" or "key" or "auth-user-pass" or "keysize" or "ns-cert-type"
				or "dev" or "persist-key" or "persist-tun" or "dhcp-option" or "redirect-gateway" or "verb" or "comp-lzo") continue;
			if (head == "remote") hasRemote = true;
			lines.Add(l);
		}
		if (!hasRemote) return null;
		if (!lines.Any(l => l.StartsWith("client"))) lines.Insert(0, "client");
		if (!lines.Any(l => l.StartsWith("proto"))) lines.Add("proto udp");
		lines.Add("<ca>\n" + ca.Trim() + "\n</ca>");
		if (!string.IsNullOrEmpty(cert)) lines.Add("<cert>\n" + cert.Trim() + "\n</cert>");
		if (!string.IsNullOrEmpty(key)) lines.Add("<key>\n" + key.Trim() + "\n</key>");
		lines.Add("<auth-user-pass>\n" + email.Trim() + "\n" + password + "\n</auth-user-pass>");
		return string.Join("\n", lines);
	}

	/// <summary>Bundle file name → display name (country), e.g. "TunnelBear Netherlands.ovpn".</summary>
	internal static string RelayName(string fileName)
	{
		string n = (fileName ?? "").Replace('\\', '/').Split('/').Last();
		if (n.EndsWith(".ovpn", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 5);
		if (n.StartsWith("TunnelBear", StringComparison.OrdinalIgnoreCase)) n = n.Substring(10).Trim(' ', '-', '_');
		return n.Length == 0 ? "TunnelBear" : n;
	}
}
