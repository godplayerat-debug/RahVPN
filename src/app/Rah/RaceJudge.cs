using System;
using System.Collections.Generic;
using System.Linq;

namespace Rah;

/// <summary>
/// 0.11.5-test: بودجهٔ زمانی مسابقه (درخواست کاربر ۲۰۲۶-۱۲-۱۷): از «اتصال» تا انتخاب روش حداکثر ۱۰/۲۰/۳۰ ثانیه (تنظیم «زمان اسکن»)
/// یا بدون سقف کلی، در همهٔ حالت‌ها (خودکار و هر روش دستی). همهٔ اعداد از جدول ScanLevel (ScanPlan.cs) می‌آیند:
///   ۰ تا Scan: اسکن نشانی‌ها (EndpointScan) هم‌زمان با تشخیص IPv6؛
///   تا پایان مرحلهٔ ۱: روش‌ها وصل می‌شوند و همان لحظه پینگ می‌خورند (حداقل MinPhase1، LateGrace بعد از اولین اتصال، حداکثر Phase1Cap)؛
///   بعد از باقی‌ماندهٔ بودجه: صبر پینگ‌های نیمه‌تمام، آزمون تأخیر HTTPS، آزمون پهنای باند؛ نیم ثانیهٔ آخر برای انتخاب.
///   هیچ روشی تا سقف وصل نشد = شکست (E102). «بدون محدودیت»: بدون سقف کلی، ولی هر مرحله مهلت خودش را دارد و لغو همیشه کار می‌کند.
/// این کلاس هیچ شبکه یا پردازشی ندارد (قابل آزمون در tools/racetest).
/// </summary>
internal sealed class RaceBudget
{
	internal readonly ScanLevel Level;
	/// <summary>0.11.6: «مهلت اتصال» انتخابی کاربر (ثانیه؛ ۰ = خودکار: ۹۰ / ترکیبی ۱۵۰ / رفع فیلتر ۱۸۰). جدول ConnectWait.</summary>
	internal readonly int ConnectWaitSec;
	/// <summary>0.11.6 exit-prefs (درخواست کاربر): «نوع اتصال» = اسکن کامل تا زمان تعیین‌شده (true؛ 0.12.0-conn-time: پیش‌فرض) یا اسکن سریع و اتصال سریع (false). جدول ScanKind.</summary>
	internal readonly bool Full;
	internal RaceBudget(ScanLevel level, int connectWaitSec = 0, bool full = false) { Level = level ?? ScanLevel.For(ScanLevel.Default); ConnectWaitSec = ConnectWait.Valid(connectWaitSec); Full = full; }
	internal static RaceBudget Of(int seconds, int connectWaitSec = 0, bool full = false) => new RaceBudget(ScanLevel.For(seconds), connectWaitSec, full);
	/// <summary>اسکن کامل: جای مرحلهٔ ۲ کامل (صبر پینگ + آزمون تأخیر + پهنای باند) پیش از سقف کل نگه داشته می‌شود.</summary>
	internal TimeSpan Phase2Room => PingWait + MaxDelay + MaxBandwidth;
	/// <summary>اسکن کامل بدون سقف کلی («بدون محدودیت»): مرحلهٔ ۱ تا وقتی همهٔ روش‌ها تمام شوند، حداکثر این مدت بعد از اولین اتصال.</summary>
	internal static readonly TimeSpan FullUnlimitedWait = TimeSpan.FromSeconds(60);
	/// <summary>نامزدهای مرحلهٔ ۲: اسکن سریع از جدول؛ اسکن کامل حداقل ۵ (همهٔ خانواده‌های وصل‌شده سنجیده می‌شوند، نه فقط سه تا).</summary>
	/// <remarks>
	/// 0.13.0-test2 (owner 2026-12-25; E316 «connect &gt; 30 s» 15 % of 0.12.0w → 35 % of 0.13.0w events): quick scan (the default again) =
	/// first good method wins at once — one finalist, no phase 2. Full scan compares at most <see cref="FullFinalists"/> (was 5) and phase 2
	/// measures them one at a time (Engines: speed tests no longer run on every finalist at once over the same weak link).
	/// </remarks>
	internal int Finalists => Full ? Math.Min(Math.Max(Level.Finalists, 2), FullFinalists) : 1;
	internal const int FullFinalists = 3;
	static TimeSpan Legacy(Mode mode) => TimeSpan.FromSeconds(mode == Mode.Direct || mode == Mode.Tor ? 180 : mode == Mode.Ghostunnel ? 210 : mode == Mode.Hybrid ? 150 : 90); // Ghostunnel: واسط + تونل زنجیره‌ای

	/// <summary>سقف سخت از «اتصال» تا انتخاب روش؛ null = بدون محدودیت.</summary>
	internal TimeSpan? Total => Level.TotalSec > 0 ? TimeSpan.FromSeconds(Level.TotalSec) : (TimeSpan?)null;
	internal static readonly TimeSpan Reserve = TimeSpan.FromMilliseconds(500);
	internal TimeSpan Scan => TimeSpan.FromMilliseconds(Level.ScanMs);
	internal TimeSpan DetectV6 => TimeSpan.FromMilliseconds(Math.Min(2700, Level.ScanMs));
	internal TimeSpan MinPhase1 => TimeSpan.FromSeconds(Level.MinPhase1Sec);
	internal TimeSpan LateGrace => TimeSpan.FromSeconds(Level.LateGraceSec);
	internal TimeSpan Phase1Cap => TimeSpan.FromSeconds(Level.Phase1CapSec);
	internal TimeSpan PingWait => TimeSpan.FromSeconds(Level.PingWaitSec);
	internal TimeSpan MaxDelay => TimeSpan.FromSeconds(Level.DelaySec);
	internal TimeSpan MaxBandwidth => TimeSpan.FromSeconds(Level.BandwidthSec);
	internal TimeSpan MinPhase2 => TimeSpan.FromSeconds(Level.MinPhase2Sec);

	/// <summary>آخرین لحظه‌ای که وصل شدن هنوز پذیرفته می‌شود. بدون محدودیت: مهلت قدیمی هر حالت (۹۰ / ترکیبی ۱۵۰ / رفع فیلتر ۱۸۰ ثانیه).</summary>
	internal TimeSpan ConnectDeadline(Mode mode) => Total.HasValue ? Total.Value - Reserve
		: ConnectWaitSec > 0 ? TimeSpan.FromSeconds(ConnectWaitSec) : Legacy(mode);

	/// <summary>
	/// 0.11.5-test (رفع E102 روی اینترنت کند): اگر تا سقف بودجه هیچ روشی وصل نشده بود، مسابقه شکست نمی‌خورد؛ تا مهلت قدیمی هر حالت
	/// (۹۰ / ترکیبی ۱۵۰ / رفع فیلتر ۱۸۰ ثانیه) منتظر «اولین» اتصال می‌ماند و همان را بی‌درنگ (بدون مرحلهٔ ۲) انتخاب می‌کند.
	/// بودجه سقف «انتخاب بهترین» است، نه سقف «وصل شدن». قبلاً روی اینترنت کند (دست‌دهی TLS شش ثانیه) سه بار پشت‌سرهم E102.
	/// </summary>
	/// <remarks>
	/// 0.11.6 (درخواست کاربر): «مهلت اتصال» دوباره دست کاربر است. اگر انتخاب کرده (۳۰ / ۶۰ / ۹۰ / ۱۲۰ / ۱۸۰ ثانیه)، همان سقف
	/// وصل شدن است (هرگز کوتاه‌تر از زمان اسکن نمی‌شود)؛ «خودکار» = رفتار 0.11.5 (مهلت قدیمی هر حالت).
	/// </remarks>
	internal TimeSpan GiveUpAt(Mode mode, bool slowExtras = false)
	{
		var sel = ConnectDeadline(mode);
		// debug5c (Android Plan.raceDeadline parity): Auto/Foreign racing a ready Fenix/Ghost gets the
		// 150 s absolute race deadline, not Auto's 90 s — 90 s cancelled a healthy slow Ghost/Fenix
		// mid-API. A connect wait the user chose themselves still caps it.
		var legacy = ConnectWaitSec > 0 ? TimeSpan.FromSeconds(ConnectWaitSec)
			: slowExtras && (mode == Mode.Auto || mode == Mode.Foreign) ? TimeSpan.FromSeconds(Math.Max(Legacy(mode).TotalSeconds, 150))
			: Legacy(mode);
		return legacy > sel ? legacy : sel;
	}
	/// <summary>debug5c: a wave delay is absolute from the race start — a queued candidate that only
	/// starts after its wave second waits nothing more (the delay used to restart at its own start).</summary>
	internal static double WaveWaitSec(int delaySec, double elapsedSec) => Math.Max(0, delaySec - Math.Max(0, elapsedSec));
	/// <summary>debug5c: final-stage cap of a candidate whose API stage already took elapsedSec: at
	/// least baseSec from its start, else roomSec more, never past capSec (the Free final-stage rule;
	/// a slow-but-healthy API must not squeeze the final tunnel test to nothing).</summary>
	internal static double FinalCapSec(double elapsedSec, double baseSec, double roomSec = 30, double capSec = 150) =>
		Math.Min(capSec, Math.Max(baseSec, Math.Max(0, elapsedSec) + roomSec));
	/// <summary>0.11.6: سقف کل یک تلاش (مسابقه + TUN): مهلت اتصال + ۹۰ ثانیه برای آزمون‌ها و TUN، حداقل ۴ دقیقهٔ قبلی.</summary>
	internal TimeSpan AttemptCap(Mode mode) { var c = GiveUpAt(mode) + TimeSpan.FromSeconds(90); return c > TimeSpan.FromMinutes(4) ? c : TimeSpan.FromMinutes(4); }

	/// <summary>
	/// 0.12.0-conn-time (field log 2026-12-21 14:33, «اسکن کامل تا زمان تعیین‌شده» + ۱۰ ثانیه: «انتخاب … در ثانیهٔ 6.5»): the earliest moment
	/// (from «اتصال») the pick may be made. Full scan with a scan time: the scan time itself (Total − Reserve), not earlier — before, phase 1
	/// ended at Total − Reserve − Phase2Room and with one family connected (no phase 2) the pick was made right there, 3.5 s early.
	/// «خودکار (حداقل ۱۰ ثانیه)» (ConnectWait.AutoMin10): at least second 10. Zero = no floor (quick scan, old «خودکار», a chosen wait).
	/// </summary>
	internal TimeSpan PickNotBefore
	{
		get
		{
			// 0.13.0-test2: no pick floor in quick scan (first good method wins at once); the scan-time floor only for a chosen full scan
			var t = TimeSpan.Zero;
			if (Full && Total.HasValue) { var s = Total.Value - Reserve; if (s > t) t = s; }
			return t;
		}
	}
	/// <summary>
	/// 0.12.0-conn-time: how long the pick still waits at now. Nothing connected before the floor (slow internet: the first connect, and so
	/// now, is past PickNotBefore) = no wait, the first connected method is picked at once (unchanged E102 rule).
	/// </summary>
	internal TimeSpan HoldBeforePick(TimeSpan now) => now >= PickNotBefore ? TimeSpan.Zero : PickNotBefore - now;
	/// <summary>0.12.0-conn-time: room kept after phase 1 before the pick floor: a full phase 2 when two families connected, else the ping wait.</summary>
	internal TimeSpan RoomAfterPhase1(int groups) => groups >= 2 ? Phase2Room : PingWait;

	/// <summary>پایان مرحلهٔ ۱ (نسبت به «اتصال») وقتی اولین روش در first وصل شد؛ groups = تعداد خانواده‌های وصل‌شده تا این لحظه.</summary>
	internal TimeSpan Phase1End(TimeSpan first, int groups = 1)
	{
		var floor = PickNotBefore - RoomAfterPhase1(groups); // 0.12.0-conn-time: methods keep trying until just before the pick floor
		if (Full)
		{
			// اسکن کامل: روش‌ها تا نزدیک پایان «زمان اسکن» فرصت وصل شدن دارند (نه فقط LateGrace بعد از اولی)؛ بعد مرحلهٔ ۲ کامل و انتخاب
			var fe = Total.HasValue ? Total.Value - Reserve - Phase2Room : first + FullUnlimitedWait;
			// 0.12.0-conn-time: the pick floor is the scan time here; one family so far = no phase 2 to make room for, so the others keep
			// trying until the ping wait before the scan time (floor = PickNotBefore − PingWait); two families = room for a full phase 2
			if (fe < floor) fe = floor;
			if (fe < first) fe = first;
			return fe;
		}
		// 0.13.0-test2: quick scan = first good method wins immediately (no late grace, no minimum phase 1, no cap, no floor; the old
		// first + LateGrace / MinPhase1 / Phase1Cap / hard-cap clamps were unreachable after this rule and are gone)
		return first;
	}

	internal readonly struct Plan
	{
		internal readonly TimeSpan PingWait, Delay, Bandwidth;
		internal Plan(TimeSpan p, TimeSpan d, TimeSpan b) { PingWait = p; Delay = d; Bandwidth = b; }
		internal bool Phase2 => Delay > TimeSpan.Zero;
		internal TimeSpan Sum => PingWait + Delay + Bandwidth;
	}

	/// <summary>تقسیم باقی‌ماندهٔ بودجه بعد از مرحلهٔ ۱ (t1 = لحظهٔ پایان مرحلهٔ ۱).
	/// Ping rule: a single connected entry waits 0 for ping (nothing to compare; the old wait only delayed the pick and
	/// logged a misleading «اندازه‌گیری نشد»); with 2+ entries the ping wait has a floor of PingWaitSec even when the scan
	/// budget is already spent, so the comparison is measured, not arbitrary (bounded: at most PingWaitSec past the cap).</summary>
	internal Plan After(TimeSpan t1, int finalists, int entries = -1)
	{
		if (entries < 0) entries = finalists;
		var left = Left(t1);
		if (entries < 2) return new Plan(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);
		var ping = PingWait;
		var rest = left - ping;
		if (finalists < 2 || rest < MinPhase2) return new Plan(ping, TimeSpan.Zero, TimeSpan.Zero);
		var delay = TimeSpan.FromMilliseconds(Math.Min(MaxDelay.TotalMilliseconds, rest.TotalMilliseconds * 0.45));
		var bw = rest - delay; if (bw > MaxBandwidth) bw = MaxBandwidth;
		return new Plan(ping, delay, bw);
	}

	/// <summary>زمان باقی‌مانده تا سقف سخت از لحظهٔ elapsed (منفی نمی‌شود)؛ بدون محدودیت = بی‌نهایت (TimeSpan.MaxValue).</summary>
	/// <summary>Hard-token floor for the ping wait: multi-entry races keep at least PingWaitSec even past the cap.</summary>
	internal TimeSpan HardLeft(TimeSpan elapsed, int entries)
	{
		var l = Left(elapsed);
		return entries >= 2 && l < PingWait ? PingWait : l;
	}
	internal TimeSpan Left(TimeSpan elapsed)
	{
		if (!Total.HasValue) return TimeSpan.MaxValue;
		var l = Total.Value - Reserve - elapsed; return l < TimeSpan.Zero ? TimeSpan.Zero : l;
	}
}

/// <summary>
/// 0.11.6 exit-prefs (درخواست کاربر ۲۰۲۶-۱۲-۱۹): تنظیم «نوع اتصال» کنار «زمان اسکن» و «مهلت اتصال». کلید scan.kind در methods.txt.
///   quick = «اسکن سریع و اتصال سریع»: رفتار قبلی (مرحلهٔ ۱ چند ثانیه بعد از اولین اتصال تمام می‌شود)؛
///   full = «اسکن کامل تا زمان تعیین‌شده»: همهٔ روش‌ها تا پایان زمان اسکن فرصت دارند و بیشتر نامزد سنجیده می‌شود، بعد بهترین
///   (0.12.0-conn-time: انتخاب هرگز پیش از زمان اسکن نیست — RaceBudget.PickNotBefore).
/// 0.12.0-conn-time (درخواست کاربر ۲۰۲۶-۱۲-۲۱): پیش‌فرض full. مقدار ذخیره‌شده (quick یا full) دست نمی‌خورد؛ فقط نصب تازه یا کلید نبودن
/// پیش‌فرض تازه را می‌گیرد. مقدار نامعتبر = پیش‌فرض.
/// </summary>
internal static class ScanKind
{
	internal const string Quick = "quick", FullId = "full";
	/// <summary>0.13.0-test2: quick scan is the default again (0.12.0-conn-time made full scan the default → every connect ≥ 30 s).</summary>
	internal const bool Default = false;
	internal static bool Parse(string v)
	{
		var t = (v ?? "").Trim();
		if (string.Equals(t, FullId, StringComparison.OrdinalIgnoreCase)) return true;
		if (string.Equals(t, Quick, StringComparison.OrdinalIgnoreCase)) return false;
		return Default;
	}
	internal static string Format(bool full) => full ? FullId : Quick;
	internal static string Title(bool full) => full ? "اسکن کامل تا زمان تعیین‌شده" : "اسکن سریع و اتصال سریع";
	/// <summary>0.12.0-conn-time: menu label («پیش‌فرض: …» on the default).</summary>
	internal static string MenuTitle(bool full) => SettingLabel.Of(Title(full), full == Default);
}

/// <summary>0.12.0-conn-time (درخواست کاربر): گزینهٔ پیش‌فرض هر تنظیم در منو با پیشوند «پیش‌فرض:» نشان داده می‌شود.</summary>
internal static class SettingLabel
{
	internal const string DefaultPrefix = "پیش‌فرض: ";
	internal static string Of(string title, bool isDefault) => isDefault ? DefaultPrefix + title : title;
}

/// <summary>
/// 0.11.6: گزینه‌های تنظیم «مهلت اتصال» (حداکثر انتظار برای وصل شدن اولین روش). ۰ = خودکار (۹۰ / ترکیبی ۱۵۰ / رفع فیلتر ۱۸۰).
/// 0.12.0-conn-time (درخواست کاربر ۲۰۲۶-۱۲-۲۱): + ۱۰ و ۱۵ ثانیه؛ + «خودکار (حداقل ۱۰ ثانیه)» (AutoMin10 = ‎-10 در methods.txt): همان سقف‌های
/// خودکار، ولی انتخاب روش هرگز پیش از ثانیهٔ ۱۰ نیست (RaceBudget.PickNotBefore). پیش‌فرض تازه AutoMin10؛ مقدار ذخیره‌شده دست نمی‌خورد.
/// نسخه‌های قدیمی ‎-10 را نامعتبر می‌خوانند و «خودکار» می‌گیرند (سازگار رو به عقب).
/// </summary>
internal static class ConnectWait
{
	internal const int Auto = 0, AutoMin10 = -10;
	/// <summary>0.13.0-test2: «خودکار» again; the 10 s pick floor (AutoMin10) is gone — a saved ‎-10 reads as «خودکار».</summary>
	internal const int Default = Auto;
	internal static readonly int[] Options = { Auto, 10, 15, 30, 60, 90, 120, 180 };
	internal static int Valid(int s) => s == AutoMin10 ? Auto : Array.IndexOf(Options, s) >= 0 ? s : Default;
	/// <summary>Seconds before which no method is picked: none any more (0.13.0-test2 removed the 10 s floor).</summary>
	internal static int MinPickSec(int s) => 0;
	internal static string Title(int s) => s == AutoMin10 ? "خودکار (حداقل ۱۰ ثانیه)" : s <= 0 ? "خودکار (۹۰ / ترکیبی ۱۵۰ / رفع فیلتر ۱۸۰ ثانیه)" : s + " ثانیه";
	/// <summary>0.12.0-conn-time: menu label («پیش‌فرض: …» on the default).</summary>
	internal static string MenuTitle(int s) => SettingLabel.Of(Title(s), s == Default);
}

/// <summary>
/// داور مسابقهٔ روش‌ها (0.11.4: دو مرحله‌ای؛ 0.11.5: با پهنای باند و بودجهٔ ۳۰ ثانیه).
///   مرحلهٔ ۱: هر روشی که وصل شد پینگ می‌خورد و برای هر خانواده (WireGuard، MASQUE، Gool، Psiphon، اتصال مستقیم…)
///     فقط بهترینِ پینگ می‌ماند؛ سه تای اول نامزد می‌شوند.
///   مرحلهٔ ۲: نامزدها هم‌زمان آزمون تأخیر HTTPS و بعد دانلود ۲۵۶ کیلوبایت از داخل همان روش.
///     امتیاز = میانه + نصف نوسان + جریمهٔ گم‌شدن (فقط با ≥۸ نمونه) + جریمهٔ پهنای باند. کمترین امتیاز برنده است؛
///     اختلاف کمتر از ۱۰٪ = مساوی → روش WARP، بعد زودتر وصل‌شده.
/// </summary>
/// <summary>
/// «خودکار» دو گزینه دارد (auto.style): current (پیش‌فرض، رفتار فعلی: خروجی خارجی ترجیح دارد — ForeignClose
/// ۲ برابر + ۲۰۰، جای نامزد خارجی در مرحلهٔ ۲ و حاشیهٔ سایفون مستقیم) و best («بهترین واقعی، بدون تقلب»:
/// هیچ ترجیح خروجی خارجی و هیچ هندیکپی نیست؛ کمترین امتیاز/پینگ اندازه‌گیری‌شده برنده است، حتی اگر
/// خروجی‌اش ایران باشد). فقط حالت خودکار؛ «رفع فیلتر» با راه خروج خودکار رفتار فعلی را نگه می‌دارد.
/// </summary>
internal static class AutoStyle
{
	internal const string Key = "auto.style";
	internal const string Current = "current", Best = "best";
	internal static string Normalize(string style) => string.Equals((style ?? "").Trim(), Best, StringComparison.OrdinalIgnoreCase) ? Best : Current;
	internal static bool TrulyBest(string style) => Normalize(style) == Best;
}

internal sealed class RaceJudge
{
	/// <summary>حداقل نسبت درخواست‌های موفق مرحلهٔ ۲ تا روش «پایدار» حساب شود.</summary>
	internal const double MinSuccess = 0.6;
	/// <summary>جریمهٔ درخواست بی‌جواب فقط وقتی نمونه‌ها کافی است؛ با ۴ نمونه یک درخواست گیرکرده ۲۵۰ امتیاز نمی‌گیرد (اجرای ۴، 0.11.4).</summary>
	internal const int MinSamplesForLoss = 8;
	/// <summary>
	/// حالت خودکار: خروجی غیرایرانی (رفع تحریم) برنده است اگر امتیازش حداکثر «ضریب × بهترین + حاشیه» باشد.
	/// 0.11.6 (گزارش کاربر ۲۰۲۶-۱۲-۱۷): با ۱٫۵ برابر، WireGuard با خروجی ایران (پینگ ۶۰) تقریباً همیشه از Psiphon/WARP+Psiphon
	/// (پینگ ۲۰۰ تا ۳۰۰) می‌برد. حالا ۲ برابر + ۲۰۰ میلی‌ثانیه؛ یعنی خروجی خارجی‌ای که «معقولانه نزدیک» است انتخاب می‌شود.
	/// </summary>
	internal const double ForeignTolerance = 2.0, ForeignSlackMs = 200;
	/// <summary>آیا خروجی خارجی در محدودهٔ ترجیح است (امتیاز یا پینگ)؟</summary>
	internal static bool ForeignClose(double foreign, double best) => !double.IsInfinity(foreign) && foreign >= 0 && best >= 0 && foreign <= best * ForeignTolerance + ForeignSlackMs;
	/// <summary>
	/// 0.11.6: «خارجی» از خروجی واقعی (loc آزمون trace) وقتی معلوم است: WARP معمولی که برای کاربر خروجی آلمان داد خارجی است و
	/// Psiphon/NAT64ای که ایران نشان داد نه؛ loc نامعلوم = برچسب روش.
	/// </summary>
	internal static bool IsForeignExit(bool methodForeign, string loc)
	{
		if (string.IsNullOrWhiteSpace(loc)) return methodForeign;
		return !string.Equals(loc.Trim(), "IR", StringComparison.OrdinalIgnoreCase);
	}
	/// <summary>
	/// 0.11.6 exit-prefs (درخواست کاربر ۲۰۲۶-۱۲-۱۹): «سایفون مستقیم» (direct-psiphon: Psiphon از داخل راهبرد عبور ByeDPI) ناپایدار است؛
	/// پینگ و امتیازش در رتبه‌بندی ۱٫۵ برابر + ۳۰۰ میلی‌ثانیه حساب می‌شود تا فقط وقتی واضحاً بهتر است برنده شود (ترجیح خروجی خارجی هم با همین عدد جریمه‌شده).
	/// </summary>
	internal const double UnstableFactor = 1.5, UnstableSlackMs = 300;
	internal static bool Unstable(string name) => string.Equals((name ?? "").Trim(), "direct-psiphon", StringComparison.OrdinalIgnoreCase);
	internal static double Demote(string name, double v) => Unstable(name) && v >= 0 && !double.IsInfinity(v) ? v * UnstableFactor + UnstableSlackMs : v;
	/// <summary>
	/// 0.11.9 (درخواست کاربر ۲۰۲۶-۱۲-۱۹: «سایفون مستقیم در مرحلهٔ دوم کمتر برنده شود»): در مرحلهٔ ۲ «سایفون مستقیم» فقط وقتی برنده
	/// می‌شود که امتیاز خامش دست‌کم ۶۰٪ بهتر (کمتر) از بهترین نامزد پایدارِ دیگر باشد: امتیاز ≤ (۱ − ۰٫۶۰) × بهترینِ دیگر. اگر تنها
	/// نامزد پایدار باشد باز هم انتخاب می‌شود (کاربر بی‌اتصال نمی‌ماند). جای جریمهٔ ۱٫۵ برابر + ۳۰۰ روی امتیاز مرحلهٔ ۲ را می‌گیرد
	/// (آن جریمه فقط در رتبه‌بندی پینگ مرحلهٔ ۱ می‌ماند). فقط در انتخاب خودکار؛ اگر کاربر «راه خروج» را «از راه Psiphon (با سرور)»
	/// گذاشته باشد اعمال نمی‌شود (PsiphonHandicap).
	/// </summary>
	internal const double PsiphonPhase2Margin = 0.60; // 0.11.9b: ۶۰٪ → ۶۰٪ (درخواست کاربر: برتری سایفون ۱٫۵ برابر کمتر)
	/// <summary>آیا امتیاز مرحلهٔ ۲ سایفون مستقیم با حاشیهٔ ۶۰٪ از بهترین نامزد دیگر بهتر است؟</summary>
	internal static bool PsiphonBeatsByMargin(double psiphonScore, double bestOther) => psiphonScore <= bestOther * (1 - PsiphonPhase2Margin);
	/// <summary>حاشیهٔ ۶۰٪ کی اعمال می‌شود: همه‌جا جز «اتصال مستقیم» با «راه خروج» = «از راه Psiphon (با سرور)» (انتخاب صریح کاربر).
	/// در «خودکار» راه خروج ذخیره‌شده نادیده است (RoutePlan.RahBranches)، پس آنجا هم اعمال می‌شود.</summary>
	internal static bool PsiphonHandicap(Mode mode, string directBranch, string autoStyle = AutoStyle.Current)
		=> !(mode == Mode.Direct && directBranch == "psiphon") && !(mode == Mode.Auto && AutoStyle.TrulyBest(autoStyle));
	/// <summary>0.11.6 exit-prefs: خانواده‌هایی که خروجی خارجی‌شان بر خروجی ایرانِ همان خانواده ترجیح دارد (۲ برابر + ۲۰۰، همان ForeignClose).</summary>
	internal static readonly string[] ForeignFirstFamilies = { "Direct" };
	/// <summary>
	/// 0.11.6 exit-prefs (درخواست کاربر): ترجیح خروجی خارجی در «خودکار» و در حالت «اتصال مستقیم» با راه خروج «خودکار» (race) —
	/// آنجا مستقیم بی‌سرور، NAT64 و Psiphon با هم مسابقه می‌دهند و خروجی خارجی ترجیح دارد.
	/// </summary>
	internal static bool PrefersForeign(Mode mode, string directBranch, string autoStyle = AutoStyle.Current)
		=> (mode == Mode.Auto && !AutoStyle.TrulyBest(autoStyle)) || (mode == Mode.Direct && (string.IsNullOrEmpty(directBranch) || directBranch == "race"));
	/// <summary>اختلاف کمتر از این نسبت = مساوی.</summary>
	internal const double TieTolerance = 1.10;
	/// <summary>حجم آزمون پهنای باند و وزن/سقف جریمهٔ آن (میلی‌ثانیهٔ لازم برای ۲۵۶ کیلوبایت × وزن).</summary>
	internal const int BwBytes = 256000;
	/// <summary>0.13.0-test2: bandwidth time of one finalist when the downloads run one after another (at least 1 s each).</summary>
	internal static int BwSliceMs(int bandwidthMs, int finalists) => Math.Max(1000, bandwidthMs / Math.Max(1, finalists));
	internal const double BwWeight = 0.25, BwMaxPenalty = 3000;

	internal sealed class Entry
	{
		internal string Name, Group; internal bool Foreign, Warp;
		internal TimeSpan ConnectedAt; internal int Ping = -1;
		internal double Score = double.PositiveInfinity, DelayPart = double.PositiveInfinity, BwPart; internal int Ok, Total, Median = -1;
		/// <summary>آزمون پهنای باند: بایت دریافتی و مدت (میلی‌ثانیه)؛ ‎-1 = اجرا نشد.</summary>
		internal long BwBytesGot = -1; internal int BwMs = -1;
		internal double KBps => BwBytesGot > 0 && BwMs > 0 ? BwBytesGot / 1.024 / BwMs : 0;
		internal bool Stable => !double.IsPositiveInfinity(Score);
	}

	readonly bool preferForeign, psiphonHandicap, trulyBest;
	internal readonly RaceBudget Budget;
	readonly List<Entry> entries = new List<Entry>();
	internal IReadOnlyList<Entry> Entries => entries;
	/// <summary>سایفون مستقیمی که در آخرین Winner با وجود امتیاز بهتر، به‌خاطر حاشیهٔ ۶۰٪ کنار رفت (برای لاگ)؛ null = هیچ.</summary>
	internal Entry PsiphonHeldBack { get; private set; }
	/// <param name="psiphonHandicap">حاشیهٔ ۶۰٪ مرحلهٔ ۲ برای سایفون مستقیم (PsiphonHandicap(mode, راه خروج))</param>
	/// <param name="trulyBest">«بهترین واقعی، بدون تقلب»: ترجیح خارجی و هندیکپ سایفون خاموش و تساوی ۱۰٪/WARP هم نیست؛ فقط اندازه‌گیری</param>
	internal RaceJudge(bool preferForeign, RaceBudget budget = null, bool psiphonHandicap = true, bool trulyBest = false)
	{
		this.trulyBest = trulyBest;
		this.preferForeign = preferForeign && !trulyBest;
		this.psiphonHandicap = psiphonHandicap && !trulyBest;
		Budget = budget ?? RaceBudget.Of(ScanLevel.Default);
	}

	/// <summary>خانوادهٔ روش از نام نامزد (wg-nat64-de ← WireGuard، warp-psiphon ← MASQUE، …). در حالت خودکار نسخه‌های با
	/// خروجی غیرایرانی جدا رقابت می‌کنند تا بهترین رفع‌تحریم کنار بهترین سریع‌ترین بماند.</summary>
	internal static string Family(string name)
	{
		string n = (name ?? "").ToLowerInvariant();
		if (n.StartsWith("wg")) return "WireGuard";
		if (n.StartsWith("masque") || n.StartsWith("warp-")) return "MASQUE";
		if (n.StartsWith("gool")) return "Gool";
		if (n.StartsWith("mim")) return "MIM";
		if (n.StartsWith("psiphon")) return "Psiphon";
		if (n.StartsWith("direct")) return "Direct";
		if (n.StartsWith("hybrid")) return "Hybrid";
		int i = n.IndexOf('-'); return i > 0 ? n.Substring(0, i) : n;
	}

	internal Entry Connected(string name, bool foreign, TimeSpan at, bool warp = false)
	{
		var e = new Entry { Name = name, Foreign = foreign, Warp = warp, ConnectedAt = at, Group = Family(name) + (preferForeign && foreign ? "+exit" : "") };
		entries.Add(e); return e;
	}

	/// <summary>پایان مرحلهٔ ۱ نسبت به «اتصال»؛ null = هنوز هیچ روشی وصل نشده (انتظار تا سقف بودجه).</summary>
	internal TimeSpan? Phase1End => entries.Count == 0 ? (TimeSpan?)null : Budget.Phase1End(entries.Min(e => e.ConnectedAt), entries.Select(e => e.Group).Distinct().Count());

	/// <summary>کمترین نمونهٔ معتبر پینگ (≥0)؛ ‎-1 اگر هیچ.</summary>
	internal static int BestPing(IEnumerable<int> samples)
	{
		var ok = samples.Where(x => x >= 0).ToList();
		return ok.Count == 0 ? -1 : ok.Min();
	}

	/// <summary>
	/// 0.12.0-throttle (log 10:08:27 «پینگ: masque-nat64-fi جواب نداد», then it won): the method connected after the scan-time cap, so
	/// the ping wait was 0 and its ping was still in flight — not measured, not «no answer». Ping of an unfinished probe = PingNotMeasured
	/// (sorts like an unknown ping, as before); the log says it was not measured.
	/// </summary>
	internal const int PingNotMeasured = -2;
	internal const string PingNotMeasuredText = "اندازه‌گیری نشد (وقت مرحلهٔ ۱ تمام بود)";
	internal static int PingResult(bool finished, int value) => value >= 0 ? value : finished ? value : PingNotMeasured; // partial sample counts
	/// <summary>Log text of a phase-1 ping; null = the usual latency text (Latency.Format).</summary>
	internal static string PingText(int ping) => ping == PingNotMeasured ? PingNotMeasuredText : null;

	int PingKey(Entry e) => e.Ping < 0 ? int.MaxValue : trulyBest ? e.Ping : (int)Demote(e.Name, e.Ping);

	/// <summary>
	/// مرحلهٔ ۱: بهترینِ پینگ هر خانواده، بعد سه تای اول (پینگ نامعلوم آخر صف؛ تساوی ← زودتر وصل‌شده).
	/// 0.11.6: در خودکار اگر هیچ نامزدی خروجی خارجی ندارد ولی روشی با خروجی خارجی وصل شده، بهترینِ آن جای آخرین نامزد را می‌گیرد؛
	/// قبلاً روش‌های خارجی (پینگ بالاتر) اصلاً به مرحلهٔ ۲ نمی‌رسیدند و ترجیح خارجی هرگز اعمال نمی‌شد.
	/// </summary>
	internal List<Entry> PickFinalists(int n = -1)
	{
		var best = entries.GroupBy(e => e.Group)
			.Select(g => g.OrderBy(PingKey).ThenBy(e => e.ConnectedAt).First())
			.OrderBy(PingKey).ThenBy(e => e.ConnectedAt).ToList();
		// 0.11.6 exit-prefs (مورد ۵): در Direct، خروجی خارجیِ همان خانواده اگر تا ۲ برابر + ۲۰۰ پینگ خروجی ایرانش باشد جای آن را
		// می‌گیرد (نسخهٔ ایرانی دیگر نامزد نمی‌شود)؛ قبلاً هر دو جدا رقابت می‌کردند و نسخهٔ ایرانیِ سریع‌تر جای نامزد را پر می‌کرد
		if (preferForeign)
			foreach (var fam in ForeignFirstFamilies)
			{
				var ir = best.FirstOrDefault(e => e.Group == fam); var fx = best.FirstOrDefault(e => e.Group == fam + "+exit");
				if (ir != null && fx != null && fx.Ping >= 0 && (ir.Ping < 0 || ForeignClose(PingKey(fx), PingKey(ir)))) best.Remove(ir);
			}
		int k = n < 0 ? Budget.Finalists : n;
		var top = best.Take(k).ToList();
		if (preferForeign && k > 0 && top.Count == k && !top.Any(e => e.Foreign))
		{
			var f = best.Skip(k).FirstOrDefault(e => e.Foreign);
			if (f != null) top[k - 1] = f;
		}
		return top;
	}

	/// <summary>
	/// 0.11.6: انتخاب بدون مرحلهٔ ۲ (یک نامزد، یا وقت نماند) و «همه ناپایدار»: بهترین پینگ، با همان ترجیح خارجی در خودکار.
	/// قبلاً در این مسیر همیشه اولی (کمترین پینگ) انتخاب می‌شد.
	/// </summary>
	internal Entry PingWinner(IList<Entry> finalists)
	{
		if (finalists == null || finalists.Count == 0) return null;
		var byPing = finalists.OrderBy(PingKey).ThenBy(e => e.ConnectedAt).ToList();
		var top = byPing[0];
		if (preferForeign && !top.Foreign)
		{
			var f = byPing.FirstOrDefault(e => e.Foreign && e.Ping >= 0);
			if (f != null && (top.Ping < 0 || ForeignClose(PingKey(f), PingKey(top)))) return f;
		}
		return top;
	}

	/// <summary>امتیاز تأخیر مرحلهٔ ۲ از نمونه‌ها (میلی‌ثانیه، ‎-1 = بی‌جواب). بی‌نهایت = ناپایدار یا بی‌نمونه.</summary>
	internal static double DelayScore(IList<int> samples, out int ok, out int median)
	{
		ok = 0; median = -1;
		if (samples == null || samples.Count == 0) return double.PositiveInfinity;
		var good = samples.Where(x => x >= 0).OrderBy(x => x).ToList();
		ok = good.Count;
		double success = (double)good.Count / samples.Count;
		if (good.Count == 0 || success < MinSuccess) return double.PositiveInfinity;
		median = good[(good.Count - 1) / 2];
		double mean = good.Average(), sd = Math.Sqrt(good.Sum(x => (x - mean) * (x - mean)) / good.Count);
		double loss = samples.Count >= MinSamplesForLoss ? (1 - success) * 1000 : 0;
		return median + 0.5 * sd + loss;
	}

	/// <summary>
	/// جریمهٔ پهنای باند: میلی‌ثانیهٔ لازم برای ۲۵۶ کیلوبایت با سرعت اندازه‌گیری‌شده × ۰٫۲۵، حداکثر ۳۰۰۰.
	/// ۱ مگابایت بر ثانیه ≈ +۶۲، ۱۰۰ کیلوبایت ≈ +۶۲۵، ۸ کیلوبایت (Psiphon هلند اجرای ۴) = +۳۰۰۰. bytes&lt;0 = آزمون اجرا نشد (بی‌جریمه).
	/// </summary>
	internal static double BandwidthPenalty(long bytes, int ms)
	{
		if (bytes < 0) return 0;
		if (bytes == 0 || ms <= 0) return BwMaxPenalty;
		double msFor = BwBytes * (double)ms / bytes;
		return Math.Min(BwMaxPenalty, msFor * BwWeight);
	}

	internal void Scored(Entry e, IList<int> samples, long bwBytes = -1, int bwMs = -1)
	{
		e.DelayPart = DelayScore(samples, out e.Ok, out e.Median);
		e.Total = samples?.Count ?? 0;
		e.BwBytesGot = bwBytes; e.BwMs = bwMs;
		e.BwPart = BandwidthPenalty(bwBytes, bwMs);
		e.Score = e.DelayPart + e.BwPart; // 0.11.9: امتیاز خام؛ سایفون مستقیم در Winner با حاشیهٔ ۶۰٪ سنجیده می‌شود
	}

	/// <summary>
	/// برندهٔ نهایی از نامزدها: کمترین امتیاز؛ تا ۱۰٪ بدتر از آن مساوی است و از میان مساوی‌ها روش WARP، بعد زودتر وصل‌شده برنده است.
	/// در حالت خودکار بهترین خروجی غیرایرانیِ پایدار برنده است اگر حداکثر ۲ برابر + ۲۰۰ باشد (ForeignClose). هیچ نامزد پایدار: بهترینِ پینگ.
	/// 0.11.9: سایفون مستقیم پیش از همهٔ این قاعده‌ها کنار می‌رود مگر ۶۰٪ بهتر از بهترین نامزد پایدار دیگر باشد (یا تنها نامزد پایدار)؛
	/// پس نه با قاعدهٔ تساوی و نه با ترجیح خروجی خارجی دوباره برنده نمی‌شود.
	/// </summary>
	internal Entry Winner(IList<Entry> finalists)
	{
		PsiphonHeldBack = null;
		if (finalists == null || finalists.Count == 0) return null;
		var stable = finalists.Where(e => e.Stable).OrderBy(e => e.Score).ThenBy(PingKey).ToList();
		if (stable.Count == 0) return PingWinner(finalists);
		if (psiphonHandicap)
		{
			var other = stable.FirstOrDefault(e => !Unstable(e.Name)); // بهترین نامزد پایدارِ غیرسایفون‌مستقیم (stable مرتب است)
			if (other != null)
			{
				PsiphonHeldBack = stable.FirstOrDefault(e => Unstable(e.Name) && !PsiphonBeatsByMargin(e.Score, other.Score) && e.Score < other.Score);
				stable = stable.Where(e => !Unstable(e.Name) || PsiphonBeatsByMargin(e.Score, other.Score)).ToList();
			}
		}
		var top = stable[0];
		var best = trulyBest ? top // بدون تقلب: کمترین امتیاز، حتی خروجی ایران؛ نه تساوی ۱۰٪ نه ترجیح WARP
			: stable.Where(e => e.Score <= top.Score * TieTolerance)
				.OrderByDescending(e => e.Warp).ThenBy(e => e.ConnectedAt).First();
		if (preferForeign && !best.Foreign)
		{
			var f = stable.FirstOrDefault(e => e.Foreign);
			if (f != null && ForeignClose(f.Score, top.Score)) return f;
		}
		return best;
	}
}

/// <summary>
/// 0.11.9 fix (E301 میدانی ۲۰۲۶-۱۲-۱۹، خودکار): wg-nat64-fi برنده شد، بعد مسیرش به آن نشانی فیلتر شد (DropDiag: «مسیر خارج قطع است»).
/// مسابقهٔ اتصال دوبارهٔ خودکار همان روش‌ها را دوباره اجرا می‌کرد و می‌توانست همان روش/نشانی مرده را دوباره انتخاب کند (در مسابقه وصل
/// می‌شود — دست‌دهی و آزمون کوتاه از فیلتر رد می‌شوند — و بعد از TUN باز داده رد نمی‌کند). حالا:
///   • روشی که با داوری Route قطع شد (MainForm، LinkHealth.CutReconnect) تا <see cref="CooldownSec"/> (۱۰ دقیقه) و روی همان شبکهٔ
///     فیزیکی (uplink) در مسابقه اجرا نمی‌شود؛ شبکهٔ دیگر (مثلاً از Wi-Fi به اینترنت همراه) = بدون کنارگذاری.
///   • اگر همهٔ روش‌های این مسابقه کنار گذاشته شده‌اند، همه اجرا می‌شوند (کاربر هرگز بی‌اتصال نمی‌ماند).
///   • مسابقهٔ تک‌روشی (روش ثابت انتخابی کاربر بی‌جایگزین، مثل ترکیبی): هیچ کنارگذاری.
/// منطق محض (زمان تزریق می‌شود)؛ آزمون در tools/racetest.
/// </summary>
internal sealed class RouteCuts
{
	/// <summary>0.13.0-test2: a benched method sits out 90 s (was 10 min: one failed data check took the method that usually works away for 10 min).</summary>
	internal const double CooldownSec = 90;
	internal static readonly RouteCuts Shared = new RouteCuts();
	static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
	/// <summary>ساعت یکنواخت برنامه برای <see cref="Shared"/> (نه DateTime).</summary>
	internal static TimeSpan Now => clock.Elapsed;

	readonly Dictionary<string, (TimeSpan At, string Uplink)> cuts = new Dictionary<string, (TimeSpan, string)>();
	readonly object gate = new object();

	/// <summary>روش name روی شبکهٔ uplink با داوری Route قطع شد.</summary>
	internal void Cut(string name, string uplink, TimeSpan now)
	{
		if (string.IsNullOrEmpty(name)) return;
		lock (gate) cuts[name] = (now, uplink);
	}

	/// <summary>روش‌هایی که هنوز در مهلت کنارگذاری‌اند، برای این شبکه (uplink نامعلوم در هر طرف = همان شبکه).</summary>
	internal HashSet<string> Active(string uplink, TimeSpan now)
	{
		var r = new HashSet<string>();
		lock (gate)
		{
			foreach (var k in cuts.Where(kv => now - kv.Value.At >= TimeSpan.FromSeconds(CooldownSec)).Select(kv => kv.Key).ToList()) cuts.Remove(k);
			foreach (var kv in cuts)
				if (kv.Value.Uplink == null || uplink == null || kv.Value.Uplink == uplink) r.Add(kv.Key);
		}
		return r;
	}

	internal void Clear() { lock (gate) cuts.Clear(); }

	/// <summary>
	/// نامزدهای این مسابقه بدون روش‌های کنارگذاشته. skipped = نام‌های کنارگذاشته (خالی اگر چیزی کنار نرفت)؛
	/// allCut = همه کنارگذاشته بودند و همه اجرا می‌شوند. فهرست تک‌روشی (یا خالی) دست نمی‌خورد.
	/// </summary>
	internal static List<T> Filter<T>(IList<T> all, Func<T, string> name, ICollection<string> cut, out List<string> skipped, out bool allCut)
	{
		skipped = new List<string>(); allCut = false;
		if (all == null) return new List<T>();
		if (all.Count <= 1 || cut == null || cut.Count == 0) return all.ToList();
		var keep = all.Where(c => !cut.Contains(name(c))).ToList();
		if (keep.Count == all.Count) return keep;
		if (keep.Count == 0) { allCut = true; return all.ToList(); }
		skipped = all.Where(c => cut.Contains(name(c))).Select(name).ToList();
		return keep;
	}
}

/// <summary>
/// 0.13.0-test2 (owner's log: wg passed its in-engine test, failed the TUN data check ONCE → benched 10 min and its saved endpoints wiped
/// from disk; the next connect rescanned and picked a worse method). A method's saved endpoints for a network are forgotten only after
/// <see cref="Need"/> failures (data check or route cut) of that method on that network within <see cref="WindowSec"/>; a success clears
/// its count. Pure (clock injected), tested in tools/racetest.
/// </summary>
internal sealed class CacheStrikes
{
	internal const int Need = 2;
	internal const double WindowSec = 1800;
	internal static readonly CacheStrikes Shared = new CacheStrikes();
	readonly Dictionary<string, (int N, TimeSpan At)> hits = new Dictionary<string, (int, TimeSpan)>();
	readonly object gate = new object();
	static string K(string name, string uplink) => (uplink ?? "") + "|" + (name ?? "");

	/// <summary>One failure of name on uplink; true = forget its saved endpoints now (the count starts again).</summary>
	internal bool Hit(string name, string uplink, TimeSpan now)
	{
		if (string.IsNullOrEmpty(name)) return false;
		lock (gate)
		{
			var k = K(name, uplink);
			int n = hits.TryGetValue(k, out var h) && now - h.At < TimeSpan.FromSeconds(WindowSec) ? h.N + 1 : 1;
			if (n >= Need) { hits.Remove(k); return true; }
			hits[k] = (n, now);
			return false;
		}
	}
	/// <summary>name carried data on uplink: its failures are forgiven.</summary>
	internal void Ok(string name, string uplink) { lock (gate) hits.Remove(K(name, uplink)); }
	internal int Count(string name, string uplink) { lock (gate) return hits.TryGetValue(K(name, uplink), out var h) ? h.N : 0; }
}

/// <summary>
/// 0.13.0-test2 (owner 2026-12-25, audit C1: 15–21 engines + 3 scanners at once on a weak link; field log 92a058c9: WireGuard handshakes
/// 95 ms → 6.5 s under that load, E102). Auto mode runs at most <see cref="MaxConcurrent"/> methods at once: the methods that connected on
/// THIS network before come first (most wins, then most recent), then the race's own order; the rest wait in a queue and start one by one
/// as running methods fail. Wins are kept per network (id/method-wins.txt). Pure ranking (no disk), tested in tools/racetest.
/// </summary>
internal static class MethodHistory
{
	internal const int MaxConcurrent = 6, Keep = 40;
	/// <summary>axis6 E120: seconds between queued-method starts while nobody has connected. A WARP engine with a blocked
	/// gateway never exits (aether retries), so a queue that only advances on failure starves: in a failing Auto race the
	/// queued methods would never run at all. One queued method per interval bounds the extra load the cap exists to avoid.</summary>
	internal const int QueueAgeSec = 15;
	internal static bool QueueDue(double elapsedSec, double nextAtSec, int entries, int queued)
		=> queued > 0 && entries == 0 && elapsedSec >= nextAtSec;

	/// <summary>Order names by this network's wins (count desc, last win desc), the rest in their given order; stable.</summary>
	internal static List<string> Rank(IList<string> names, IEnumerable<string> lines, string uplink)
	{
		var wins = Parse(lines, uplink);
		return names.Select((n, i) => (n, i)).OrderByDescending(x => wins.TryGetValue(x.n, out var w) ? w.N : 0)
			.ThenByDescending(x => wins.TryGetValue(x.n, out var w) ? w.Last : 0).ThenBy(x => x.i).Select(x => x.n).ToList();
	}

	/// <summary>Split a ranked list into the ones started now and the queue (Auto only; other modes run all).</summary>
	internal static (List<T> Now, List<T> Queue) Split<T>(IList<T> ranked, bool cap)
	{
		if (!cap || ranked.Count <= MaxConcurrent) return (ranked.ToList(), new List<T>());
		return (ranked.Take(MaxConcurrent).ToList(), ranked.Skip(MaxConcurrent).ToList());
	}

	/// <summary>Lines «uplink|name|wins|unixLast»; returns this network's wins.</summary>
	internal static Dictionary<string, (int N, long Last)> Parse(IEnumerable<string> lines, string uplink)
	{
		var d = new Dictionary<string, (int, long)>();
		foreach (var l in lines ?? Enumerable.Empty<string>())
		{
			var p = (l ?? "").Split('|');
			if (p.Length != 4 || p[0] != (uplink ?? "") || !int.TryParse(p[2], out int n) || !long.TryParse(p[3], out long t)) continue;
			d[p[1]] = (n, t);
		}
		return d;
	}

	/// <summary>The file lines after name won on uplink at unix time t (newest entries kept, at most Keep lines).</summary>
	internal static List<string> Won(IEnumerable<string> lines, string uplink, string name, long t)
	{
		var all = (lines ?? Enumerable.Empty<string>()).Where(l => (l ?? "").Split('|').Length == 4).ToList();
		var key = (uplink ?? "") + "|" + name + "|";
		var old = all.FirstOrDefault(l => l.StartsWith(key, StringComparison.Ordinal));
		int n = old != null && int.TryParse(old.Split('|')[2], out int x) ? x + 1 : 1;
		all.Remove(old);
		all.Add(key + n + "|" + t);
		return all.Skip(Math.Max(0, all.Count - Keep)).ToList();
	}
}
/// <summary>
/// debug5c (Android Plan.specs parity): the 0.13 methods that also race in «خودکار» / «خروجی غیرایرانی»
/// on Windows — Fenix and Ghostunnel only when signed in (account-required, same readiness as the
/// connect gate; an unconfigured one never starts its uplink race), «کانفیگ رایگان» always (it fetches
/// its own list), all only with xray.exe present. Wave delays are Android's (Ghost +10 s, Free +12 s,
/// so their fetch/scan does not press the fast methods). Tor / Windscribe / Proton stay manual-only,
/// Veilora stays hidden. Manual priority (smartai.priority, SmartAiPlan): by default «ai» — «کانفیگ رایگان
/// هوشمند» starts at once (the AI advantage) and Free keeps its +12 s wave; «free» gives that head start to
/// Free instead (SmartAi back to +14 s); «none» = no AI advantage, both keep their waves (Free +12, SmartAi
/// +14) so the two free-config picks do not press each other. Pure: Candidate.For wires the names to candidates.
/// </summary>
internal static class AutoRace
{
	internal static List<(string Name, int Delay)> Extras(bool fenixSignedIn, bool ghostSignedIn, bool hasXray, string priority = "ai")
	{
		var l = new List<(string, int)>();
		if (!hasXray) return l;
		if (fenixSignedIn) l.Add(("fenix", 0));
		if (ghostSignedIn) l.Add(("ghost", 10));
		l.Add(("free", priority == "free" ? 0 : 12));
		l.Add(("smartai", priority == "free" || priority == "none" ? 14 : 0)); // «کانفیگ رایگان هوشمند» (clean IP for AI; meta/google first)
		return l;
	}
}
