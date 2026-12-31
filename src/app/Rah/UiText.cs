using System;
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
		Mode.Direct => "اتصال مستقیم (ByeDPI): یافتن راهبرد عبور…",
		Mode.Foreign => "روش‌های خروجی غیرایرانی هم‌زمان امتحان می‌شوند…",
		Mode.Free => "کانفیگ رایگان: دریافت فهرست و آزمون سرورها…",
		Mode.SmartAi => "هوشمند AI: یافتن IP تمیز برای سرویس‌های AI…",
		Mode.Tor => "Tor: راه‌اندازی پل و ساخت مدار…", // 0.13.0-tor
		Mode.Fenix => "VPN فایرفاکس: دریافت بلیت از موزیلا…", // 0.13.0-fenix
		Mode.Ghostunnel => "Ghostunnel: اتصال واسط و ساخت تونل…",
		Mode.Windscribe => "Windscribe: اتصال با کانفیگ WireGuard…", // batch 2
		Mode.Proton => "Proton VPN: اتصال با کانفیگ WireGuard…",
		Mode.Veilora => "Veilora: دریافت اشتراک و اتصال…",
		_ => "همهٔ روش‌ها هم‌زمان امتحان می‌شوند…",
	};

	/// <summary>
	/// 0.11.6 fix (مورد ۵): LRI/PDI (U+2066/U+2069) را GDI در Label وین‌فرمز نمی‌شناسد و جعبهٔ «LRI»/«PDI» می‌کشد (رندر offscreen روی
	/// کامپیوتر کاربر با DrawToBitmap، tools/uitest) و ترتیب هم درست نمی‌شد. حالا هر تکهٔ لاتین/عدد بین دو RLM (U+200F، نویسهٔ قوی
	/// راست‌به‌چپ بی‌پهنا که Uniscribe از قدیم می‌شناسد) می‌رود: جداکننده‌ها و فاصله‌های بین تکه‌ها راست‌به‌چپ می‌مانند و عدد کنار
	/// کلمهٔ فارسی خودش («۱۸ ثانیه») به نام لاتین قبلی نمی‌چسبد.
	/// </summary>
	internal const char Rlm = '\u200F';
	static readonly Regex Latin = new Regex(@"[A-Za-z0-9](?:[A-Za-z0-9.:_/+\-]|[ ](?=[A-Za-z0-9(]))*(?:\([A-Za-z0-9 .:_/+\-]*\))?", RegexOptions.CultureInvariant);

	/// <summary>هر تکهٔ لاتین/عدد داخل متن فارسی بین دو RLM. متنی که قبلاً جداسازی شده دست نمی‌خورد.</summary>
	internal static string Isolate(string s)
	{
		if (string.IsNullOrEmpty(s) || s.IndexOf(Rlm) >= 0) return s;
		return Latin.Replace(s, x => Rlm + x.Value + Rlm);
	}

	/// <summary>0.11.6 fix (مورد ۶): وضعیت رابط و ظاهر نشان وضعیت/دکمه — جدا از فرم تا آزمون واحد داشته باشد.</summary>
	internal enum State { Off, Connecting, On, Reconnecting, Stopping, NoNetwork, OnNoData, Verifying }
	internal enum Tone { Neutral, Amber, Green, Red }
	internal const string NoDataBadge = "● متصل ولی داده رد نمی‌کند";
	/// <summary>
	/// نشان وضعیت و متن دکمه. قبلاً حالت بیکار «● قطع» قرمز بود — همان کلمهٔ دکمهٔ «قطع» در حالت متصل و با رنگ هشدار؛ حالا
	/// «● وصل نیست» خاکستری. قرمز فقط برای «متصل ولی داده رد نمی‌کند». «منتظر شبکه» هم دیگر «قطع» قرمز نیست.
	/// </summary>
	internal static (string Badge, Tone Tone, string Button) Look(State s) => s switch
	{
		State.Connecting => ("● در حال اتصال", Tone.Amber, "لغو"),
		State.Reconnecting => ("● اتصال دوباره", Tone.Amber, "لغو"),
		State.Stopping => ("● در حال قطع", Tone.Neutral, "صبر کنید"),
		State.NoNetwork => ("● منتظر شبکه", Tone.Amber, "لغو"),
		State.On => ("● متصل", Tone.Green, "قطع"),
		State.OnNoData => (NoDataBadge, Tone.Red, "قطع"),
		State.Verifying => ("● آزمون عبور داده", Tone.Amber, "قطع"),
		_ => ("● وصل نیست", Tone.Neutral, "اتصال"),
	};
	/// <summary>
	/// کارت خروجی، مدت اتصال و سرعت در این حالت می‌مانند؟ 0.11.6 fix (مورد ۶): «در حال قطع» هم نگه می‌دارد — قبلاً همان لحظهٔ کلیک
	/// قطع «— / 00:00:00» می‌شد در حالی که تونل هنوز بسته نشده بود؛ حالا تا پایان پاک‌سازی (حالت «وصل نیست»).
	/// </summary>
	/// <summary>
	/// 0.13.0 owner decision (2026-12-29, both platforms): «متصل» as soon as the tunnel is up, also for a tunnel kept without a passed data
	/// check (TunGate.KeepLast / StartedNoData); a failed data check then turns it red «وصل، بدون داده» (LinkHealth.ShowNoData).
	/// Verifying is no longer entered on connect.
	/// </summary>
	internal static State AfterTunnel(bool startedNoData) => State.On;
	/// <summary>0.13.0 owner (2026-12-29, field log TUN up 18:10:42 → «connected» 13 s later): green «متصل» the moment the TUN is up (TunGate.OnTunUp),
	/// while the data check runs behind it; a failed check switches to the next method (amber) or keeps it red «وصل، بدون داده».</summary>
	internal static State OnTunUp() => State.On;
	/// <summary>Data lost: red «connected but no data» only after a verified On; still unverified stays Verifying.</summary>
	internal static State OnDataLoss(State cur) => cur == State.Verifying ? State.Verifying : State.OnNoData;
	/// <summary>Counts as connected (orbit/sun look, timer): On and OnNoData only, never before a passed data check.</summary>
	internal static bool ShowsConnected(State s) => s == State.On || s == State.OnNoData;
	internal static bool KeepsStats(State s) => s == State.On || s == State.OnNoData || s == State.Stopping;

	/// <summary>
	/// 0.11.6 fix (مورد ۶): در حالت ترکیبی کارت خروجی فقط خروجی WARP را نشان می‌داد، ولی گوگل/یوتیوب مستقیم (بی‌سرور، IP خود کاربر)
	/// می‌روند. یک خط کوچک زیر کشور.
	/// </summary>
	internal static string ExitNote(bool hybrid) => hybrid ? "گوگل/یوتیوب: مستقیم" : null;

	/// <summary>
	/// 0.11.6 fix (مورد ۶): پرچم در دایرهٔ کوچک با برش «cover» از وسط تصویر بریده می‌شد؛ در پرچم‌های صلیب نوردیک (فنلاند و…) صلیب
	/// سمت چپ است، پس دایره نوار عمودی آبی را لبهٔ چپ نشان می‌داد و پرچم «بریده از چپ» دیده می‌شد. مرکز برش = مرکز صلیب.
	/// </summary>
	internal static float FlagFocusX(string cc) => cc?.ToLowerInvariant() switch
	{
		"fi" or "se" or "no" or "dk" or "is" or "ax" or "fo" => 0.37f,
		_ => 0.5f,
	};

	/// <summary>
	/// 0.11.6 fix (مورد ۱): گزینه‌های ترکیبی (WARP از داخل Psiphon + کشور + بخش مستقیم) از پنجره بیرون می‌زد و نوار پیمایش ویندوز
	/// می‌آمد. وقتی محتوا از ارتفاع در دسترس بلندتر است، دکمهٔ اتصال تا MaxSqueeze پیکسل کوچک‌تر می‌شود (همه‌چیز زیر آن بالا می‌آید)
	/// تا روی صفحهٔ ۸۶۴ (ناحیهٔ کاری ۸۱۶) بدون پیمایش جا شود؛ صفحه‌های کوچک‌تر پیمایش (نوار تیره، سمت چپ، نشان وضعیت ثابت) دارند.
	/// </summary>
	internal const int MaxSqueeze = 56;
	internal static int Squeeze(int need, int avail) => need <= avail ? 0 : Math.Min(MaxSqueeze, need - avail);

	/// <summary>
	/// 0.11.6 fix (مورد ۳): «نمایش جزئیات» پنجرهٔ جدا کنار برنامه باز می‌کرد (در 0.11.3 کاربر: پنجرهٔ «راه — جزئیات» در [852,15]-[1312,815]
	/// باز بود، سمت راست پنجرهٔ اصلی) که ضبط صفحهٔ «فقط این پنجره» (Game Bar) آن را نمی‌گیرد و پشت/کنار پنجره‌های دیگر گم می‌شد —
	/// کلیک فقط متن پیوند را عوض می‌کرد. حالا گزارش داخل خود پنجره (سمت چپ، پنجره پهن‌تر می‌شود). این تابع جای پنجرهٔ پهن‌شده را
	/// در ناحیهٔ کاری همان صفحه می‌دهد: محتوای اصلی سر جایش می‌ماند (پنجره به چپ باز می‌شود) مگر جا نباشد؛ هیچ‌وقت بیرون صفحه نیست.
	/// </summary>
	internal static int DockLeft(int left, int width, int extra, int waLeft, int waRight)
	{
		int x = left - extra, w = width + extra;
		if (x + w > waRight) x = waRight - w;
		if (x < waLeft) x = waLeft;
		return x;
	}
	/// <summary>بستن گزارش: محتوای اصلی همان‌جا که دیده می‌شد می‌ماند (لبهٔ راست ثابت)، داخل ناحیهٔ کاری.</summary>
	internal static int UndockLeft(int left, int width, int extra, int waLeft, int waRight)
	{
		int x = left + extra, w = width - extra;
		if (x + w > waRight) x = waRight - w;
		if (x < waLeft) x = waLeft;
		return x;
	}
}
