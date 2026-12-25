using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Rah;

/// <summary>
/// گزارش تشخیصیِ قابل اشتراک (pure logic, no WinForms/IO, so a tools/*test project can check it on net8 and net48):
/// Redact() masks what must never leave the user's machine in a shared log — IPv4/IPv6 addresses, e-mail, tokens/keys
/// (Bearer, PrivateKey=, password=, long base64/hex, JWT, PEM blocks), home paths/usernames and UUIDs — while keeping
/// what makes the log useful: error codes (E###), timestamps, method/country names, ports and CIDR prefix lengths.
/// A public IP becomes «[آی‌پی]», or «[آی‌پی-DE]» when the caller knows the exit country (country-ish placeholder);
/// a private/loopback/CGNAT address becomes «[آی‌پی محلی]» (it says "local network", never which one).
/// Redact is deterministic and idempotent: Redact(Redact(x)) == Redact(x). Null/empty in → "" out.
/// Known trade-offs (safe side): a dotted quad that is really a version («1.2.3.4») is masked like an IP, and a long
/// hex string (≥32) is masked even when it is only a checksum/fingerprint — pass the short build sha («0.13.0+abc1234»),
/// not a full sha256, in the version field. Host names are kept (they name the service, not the user).
/// </summary>
internal static class DiagPlan
{
	internal const string IpMark = "[آی‌پی]", LocalIpMark = "[آی‌پی محلی]", MailMark = "[ایمیل]",
		SecretMark = "[حذف شد]", KeyMark = "[کلید حذف شد]", UserMark = "[کاربر]", IdMark = "[شناسه حذف شد]",
		UnknownFa = "نامشخص", NoneFa = "ندارد";
	internal const string ShareNote = "پیش از فرستادن، یک بار خودتان هم نگاه کنید؛ اگر چیزی شخصی دیدید، حذفش کنید.";

	/// <summary>«DE» → «[آی‌پی-DE]»; anything that is not a 2-letter country code → «[آی‌پی]».</summary>
	internal static string IpMarkFor(string country)
	{
		string cc = Country(country);
		return cc == null ? IpMark : "[آی‌پی-" + cc + "]";
	}

	/// <summary>A 2-letter country code, upper-cased; null for anything else (empty, «IRN», «I1», …).</summary>
	internal static string Country(string country)
	{
		if (string.IsNullOrEmpty(country)) return null;
		string c = country.Trim();
		if (c.Length != 2 || !char.IsLetter(c[0]) || !char.IsLetter(c[1])) return null;
		return c.ToUpperInvariant();
	}

	static readonly Regex Pem = new(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----.*?-----END [A-Z0-9 ]*PRIVATE KEY-----",
		RegexOptions.Singleline | RegexOptions.CultureInvariant);
	static readonly Regex CookieLine = new(@"(?im)^(\s*(?:set-)?cookie\s*:).*$", RegexOptions.CultureInvariant);
	static readonly Regex AuthHeader = new(@"(?i)\b(authorization|proxy-authorization)(\s*:\s*)(?:bearer|basic|digest|token)?\s*(?!\[حذف شد\])\S+",
		RegexOptions.CultureInvariant);
	static readonly Regex Bearer = new(@"(?i)\b(bearer|basic)\s+(?!\[حذف شد\])[A-Za-z0-9._~+/=-]{8,}", RegexOptions.CultureInvariant);
	// key=value / key: value / "key": "value" for secret-bearing keys (the value may be quoted).
	static readonly Regex SecretKv = new(
		@"(?i)\b(privatekey|private_key|presharedkey|preshared_key|password|passwd|passphrase|pwd|access_token|refresh_token|id_token|token|api[_-]?key|apikey|client_secret|secret|code_verifier|session|credential|cert)\b([""']?\s*[:=]\s*)(?:\[حذف شد\]|\[کاربر\]|""[^""]*""|'[^']*'|[^\s,;""']+)",
		RegexOptions.CultureInvariant);
	// A bare «key=»/«code=» is only a secret when the value is long (short values are settings, e.g. «code=200»).
	static readonly Regex LongKv = new(@"(?i)\b(key|code|auth)([""']?\s*[:=]\s*)(?:\[حذف شد\]|""[^""]{16,}""|'[^']{16,}'|[^\s,;""']{16,})",
		RegexOptions.CultureInvariant);
	static readonly Regex UserKv = new(@"(?i)\b(username|user_name|login|user)\b([""']?\s*[:=]\s*)(?:\[حذف شد\]|\[کاربر\]|""[^""]*""|'[^']*'|[^\s,;""']+)",
		RegexOptions.CultureInvariant);
	static readonly Regex UrlCred = new(@"(://)[^/@\s:]+(?::[^/@\s]*)?@", RegexOptions.CultureInvariant);
	static readonly Regex Mail = new(@"\b[\w.+-]+@[\w-]+(\.[\w-]+)+\b", RegexOptions.CultureInvariant);
	static readonly Regex Uuid = new(@"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b",
		RegexOptions.CultureInvariant);
	// C:\Users\<name>\… — the name may contain spaces when a backslash follows it («Ali Reza\AppData»).
	static readonly Regex WinHome = new(@"(?i)([a-z]:\\(?:users|documents and settings)\\)(?:[^\\/""/'\r\n]+?(?=\\)|[^\\/\s""']+)",
		RegexOptions.CultureInvariant);
	static readonly Regex Unc = new(@"\\\\[^\\/\s""']+(?=\\)", RegexOptions.CultureInvariant);
	static readonly Regex UnixHome = new(@"(?<=^|[\s""'(=:])(/(?:home|Users)/)[^/\s""']+", RegexOptions.CultureInvariant);
	static readonly Regex Mac = new(@"(?<![0-9a-fA-F:-])(?:[0-9a-fA-F]{2}[:-]){5}[0-9a-fA-F]{2}(?![0-9a-fA-F:-])",
		RegexOptions.CultureInvariant);
	static readonly Regex Ipv6Bracket = new(@"\[([0-9a-fA-F:.%][0-9a-fA-F:.%_-]*)\](?::(\d{1,5}))?", RegexOptions.CultureInvariant);
	static readonly Regex Ipv6Bare = new(@"(?<![0-9a-fA-F:.])((?:[0-9a-fA-F]{0,4}:){2,7}(?:[0-9a-fA-F]{0,4}|\d{1,3}(?:\.\d{1,3}){3})(?:%[A-Za-z0-9._-]+)?)(?![0-9a-fA-F:.])",
		RegexOptions.CultureInvariant);
	static readonly Regex Ipv4 = new(@"(?<![0-9.])(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(/\d{1,2})?(?::(\d{1,5}))?(?![0-9.])",
		RegexOptions.CultureInvariant);
	static readonly Regex Jwt = new(@"\beyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\b", RegexOptions.CultureInvariant);
	static readonly Regex LongHex = new(@"\b[0-9a-fA-F]{32,}\b", RegexOptions.CultureInvariant);
	static readonly Regex LongB64 = new(@"(?<![A-Za-z0-9+/=_-])[A-Za-z0-9+/=_-]{32,}(?![A-Za-z0-9+/=_-])",
		RegexOptions.CultureInvariant);

	/// <summary>Mask a log text for sharing. <paramref name="exitCountry"/> (optional, e.g. «DE») tags public IPs.</summary>
	internal static string Redact(string text, string exitCountry = null)
	{
		if (string.IsNullOrEmpty(text)) return "";
		string pub = IpMarkFor(exitCountry);
		string s = text;
		s = Pem.Replace(s, KeyMark);
		s = CookieLine.Replace(s, "$1 " + SecretMark);
		s = AuthHeader.Replace(s, "$1$2" + SecretMark);
		s = Bearer.Replace(s, "$1 " + SecretMark);
		s = SecretKv.Replace(s, "$1$2" + SecretMark);
		s = LongKv.Replace(s, "$1$2" + SecretMark);
		s = UserKv.Replace(s, "$1$2" + UserMark);
		s = UrlCred.Replace(s, "$1" + UserMark + "@");
		s = Mail.Replace(s, MailMark);
		s = Uuid.Replace(s, IdMark);
		s = WinHome.Replace(s, "$1" + UserMark);
		s = Unc.Replace(s, @"\\[سرور]");
		s = UnixHome.Replace(s, "$1" + UserMark);
		s = Mac.Replace(s, "[مک حذف شد]");
		s = Ipv6Bracket.Replace(s, m => IsIpv6(m.Groups[1].Value, out bool local)
			? (local ? LocalIpMark : pub) + (m.Groups[2].Success ? ":" + m.Groups[2].Value : "") : m.Value);
		s = Ipv6Bare.Replace(s, m => IsIpv6(m.Groups[1].Value, out bool local) ? (local ? LocalIpMark : pub) : m.Value);
		s = Ipv4.Replace(s, m =>
		{
			int[] o = { int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value) };
			if (o.Any(x => x > 255)) return m.Value;                       // «999.1.1.1» is not an address
			if (m.Groups[5].Success && int.Parse(m.Groups[5].Value.Substring(1)) > 32) return m.Value;
			bool local = o[0] == 10 || o[0] == 127 || o[0] == 0
				|| (o[0] == 172 && o[1] >= 16 && o[1] <= 31) || (o[0] == 192 && o[1] == 168)
				|| (o[0] == 169 && o[1] == 254) || (o[0] == 100 && o[1] >= 64 && o[1] <= 127);   // private/loopback/link-local/CGNAT
			return (local ? LocalIpMark : pub) + m.Groups[5].Value + (m.Groups[6].Success ? ":" + m.Groups[6].Value : "");
		});
		s = Jwt.Replace(s, SecretMark);
		s = LongHex.Replace(s, SecretMark);
		s = LongB64.Replace(s, m => LooksLikeToken(m.Value) ? SecretMark : m.Value);
		return s;
	}

	/// <summary>
	/// A long base64/base64url string is treated as a token/key when it mixes letters and digits and either mixes case
	/// or carries base64 punctuation (+/=). A long lower-case slug («some-very-long-setting-name-2») is kept.
	/// </summary>
	static bool LooksLikeToken(string t)
	{
		bool digit = t.Any(char.IsDigit), upper = t.Any(char.IsUpper), lower = t.Any(char.IsLower);
		return digit && (upper || lower) && ((upper && lower) || t.IndexOfAny(new[] { '+', '/', '=' }) >= 0);
	}

	/// <summary>
	/// Strict-enough IPv6 check so times («12:34:56») and MACs are not masked as addresses: either a «::» compression
	/// or the full 8 groups (6 + an embedded IPv4 tail). <paramref name="local"/> = loopback/unspecified/link-local/ULA.
	/// </summary>
	static bool IsIpv6(string a, out bool local)
	{
		local = false;
		if (string.IsNullOrEmpty(a)) return false;
		int pct = a.IndexOf('%'); if (pct >= 0) a = a.Substring(0, pct);          // zone id («fe80::1%eth0»)
		bool v4Tail = false;
		int lastColon = a.LastIndexOf(':');
		if (lastColon >= 0 && a.IndexOf('.', lastColon) > lastColon)
		{
			var tail = a.Substring(lastColon + 1).Split('.');
			if (tail.Length != 4 || tail.Any(p => !int.TryParse(p, out int v) || v < 0 || v > 255 || p.Length == 0)) return false;
			v4Tail = true; a = a.Substring(0, lastColon + 1) + "0";               // the tail counts as two groups
		}
		int dc = a.IndexOf("::", StringComparison.Ordinal);
		if (dc >= 0 && a.IndexOf("::", dc + 2, StringComparison.Ordinal) >= 0) return false;
		var groups = a.Split(':').Where(g => g.Length > 0).ToArray();
		if (groups.Any(g => g.Length > 4 || g.Any(c => !Uri.IsHexDigit(c)))) return false;
		int count = groups.Length + (v4Tail ? 1 : 0);
		if (dc >= 0 ? count > 7 : count != 8) return false;
		string first = groups.Length > 0 ? groups[0].ToLowerInvariant() : "";
		local = a == "::" || a == "::1"
			|| first.StartsWith("fe8") || first.StartsWith("fe9") || first.StartsWith("fea") || first.StartsWith("feb")  // fe80::/10
			|| first.StartsWith("fc") || first.StartsWith("fd");                                                        // fc00::/7
		return true;
	}

	static readonly Regex ErrorCode = new(@"\bE\d{3}\b", RegexOptions.CultureInvariant);

	/// <summary>Error codes (E###) in a text, first-seen order, de-duplicated, at most 50.</summary>
	internal static List<string> ErrorCodesIn(string text)
	{
		var seen = new List<string>();
		if (string.IsNullOrEmpty(text)) return seen;
		foreach (Match m in ErrorCode.Matches(text))
			if (!seen.Contains(m.Value)) { seen.Add(m.Value); if (seen.Count >= 50) break; }
		return seen;
	}

	/// <summary>One header field: first line only, redacted, length-capped; empty → «نامشخص».</summary>
	static string Field(string s, string country = null)
	{
		if (string.IsNullOrWhiteSpace(s)) return UnknownFa;
		string one = s.Split('\n')[0].TrimEnd('\r').Trim();
		one = Redact(one, country).Trim();
		if (one.Length > 80) one = one.Substring(0, 80).TrimEnd() + "…";
		return one.Length == 0 ? UnknownFa : one;
	}

	/// <summary>
	/// Persian diagnostics header (pure): version, mode, method, exit country, error codes. Every field is redacted
	/// and single-lined, so a hostile/buggy field cannot smuggle a secret or extra header lines into the report.
	/// Error codes are filtered to E###, de-duplicated, at most 20; none → «ندارد».
	/// </summary>
	internal static string Header(string version, string mode, string method, string exitCountry, IEnumerable<string> errorCodes)
	{
		var codes = (errorCodes ?? Enumerable.Empty<string>())
			.Where(c => c != null && Regex.IsMatch(c.Trim(), @"^E\d{3}$")).Select(c => c.Trim())
			.Distinct().Take(20).ToList();
		return string.Join("\n", new[]
		{
			"گزارش تشخیصی راه‌وی‌پی‌ان",
			"نسخه: " + Field(version),
			"حالت: " + Field(mode, exitCountry),
			"روش: " + Field(method, exitCountry),
			"کشور خروجی: " + (Country(exitCountry) ?? UnknownFa),
			"کدهای خطا: " + (codes.Count == 0 ? NoneFa : string.Join("، ", codes)),
		});
	}

	/// <summary>Header with the error codes taken from the log text itself.</summary>
	internal static string HeaderFromLog(string version, string mode, string method, string exitCountry, string logText)
		=> Header(version, mode, method, exitCountry, ErrorCodesIn(logText));

	/// <summary>Full shareable report: header + redacted log + the «check it yourself» note. Pure and deterministic.</summary>
	internal static string Report(string version, string mode, string method, string exitCountry,
		IEnumerable<string> errorCodes, string logText)
	{
		string log = Redact(logText, exitCountry).TrimEnd();
		return Header(version, mode, method, exitCountry, errorCodes)
			+ "\n\nلاگ (اطلاعات شخصی و کلیدها حذف شده‌اند):\n"
			+ (log.Length == 0 ? "(لاگی ثبت نشده است)" : log)
			+ "\n\n" + ShareNote;
	}

	/// <summary>Full report with the error codes taken from the log text itself.</summary>
	internal static string Report(string version, string mode, string method, string exitCountry, string logText)
		=> Report(version, mode, method, exitCountry, ErrorCodesIn(logText), logText);
}
