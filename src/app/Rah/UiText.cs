using System.Text.RegularExpressions;

namespace Rah;

/// <summary>
/// 0.11.6 fix (مورد ۷، رابط): متن‌های وضعیت که به حالت و جهت متن بستگی دارند — جدا و بدون WinForms تا آزمون واحد داشته باشند (tools/stabtest).
/// </summary>
internal static class UiText
{
	/// <summary>
	/// متن «در حال اتصال» بر اساس حالت انتخاب‌شده. قبلاً برای همهٔ حالت‌ها «همهٔ روش‌ها هم‌زمان امتحان می‌شوند…» بود، حتی در «ترکیبی»
	/// که فقط یک موتور دارد و مسابقه‌ای در کار نیست.
	/// </summary>
	internal static string Connecting(Mode m) => m switch
	{
		Mode.Hybrid => "راه‌اندازی حالت ترکیبی (مسیر گوگل، مستقیم ‖ WARP)…",
		Mode.WireGuard => "اتصال WireGuard…",
		Mode.Masque => "اتصال MASQUE…",
		Mode.Psiphon => "اتصال Psiphon…",
		Mode.Outline => "Outline: یافتن راهبرد عبور…",
		Mode.Direct => "اتصال مستقیم (ByeDPI): یافتن راهبرد عبور…",
		Mode.Foreign => "روش‌های خروجی غیرایرانی هم‌زمان امتحان می‌شوند…",
		_ => "همهٔ روش‌ها هم‌زمان امتحان می‌شوند…",
	};

	internal const char Lri = '\u2066', Pdi = '\u2069';
	static readonly Regex Latin = new Regex(@"[A-Za-z0-9](?:[A-Za-z0-9.:_/+\-]|[ ](?=[A-Za-z0-9(]))*(?:\([A-Za-z0-9 .:_/+\-]*\))?", RegexOptions.CultureInvariant);

	/// <summary>
	/// هر تکهٔ لاتین/عدد (نام روش، کشور، عدد) داخل متن فارسی بین LRI و PDI می‌رود تا ترتیب نمایش متن دوجهته به هم نریزد
	/// (مثلاً «outline-nat64 • تونل بالاست…» که خط تیره و نقطه‌ها جابه‌جا نشان داده می‌شدند). متنی که قبلاً جداسازی شده دست نمی‌خورد.
	/// </summary>
	internal static string Isolate(string s)
	{
		if (string.IsNullOrEmpty(s) || s.IndexOf(Lri) >= 0) return s;
		return Latin.Replace(s, x => Lri + x.Value + Pdi);
	}
}
