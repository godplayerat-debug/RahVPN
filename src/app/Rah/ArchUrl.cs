using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Rah;

/// <summary>
/// v0.11.1: دکمهٔ دانلود اعلان/بنر نسخهٔ مناسب همین کامپیوتر را می‌گیرد. لینک فایل همه‌کاره «RahVPN-x.y.z-Windows.zip» یا
/// لینکی با جای‌خالی «{arch}» به فایل x64 یا arm64 ریلیس گیت‌هاب تبدیل می‌شود؛ هر لینک دیگری دست‌نخورده می‌ماند.
/// </summary>
internal static class ArchUrl
{
	/// <summary>معماری واقعی ویندوز (برنامهٔ x64 روی ARM64 با شبیه‌ساز هم arm64 گزارش می‌شود).</summary>
	internal static string Current => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";

	internal static string For(string url) => For(url, Current);

	internal static string For(string url, string arch)
	{
		if (string.IsNullOrEmpty(url)) return url;
		if (url.Contains("{arch}")) return url.Replace("{arch}", arch);
		// فقط دارایی ریلیس گیت‌هاب: .../releases/download/<tag>/RahVPN-<ver>-Windows.zip
		var m = Regex.Match(url, @"^(https://github\.com/[^/]+/[^/]+/releases/download/[^/]+/RahVPN-[0-9][^/]*?-Windows)\.zip$");
		return m.Success ? m.Groups[1].Value + "-" + arch + ".zip" : url;
	}
}
