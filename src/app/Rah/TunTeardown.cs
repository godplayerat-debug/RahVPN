using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.11.6 — قطع سریع و تمیز، و اتصال مطمئن درست بعد از قطع (گزارش کاربر ۲۰۲۶-۱۲-۱۷، مورد ۱).
/// علت‌ها (در کد 0.11.5):
///   ۱) آزمون اینترنت مستقیم (NetFix.Probe) با Task.WaitAll منتظر «همهٔ» چهار مقصد می‌ماند؛ در ایران همیشه یکی (1.1.1.1:443)
///      بسته یا کند است، پس هر آزمون حتی با اینترنت سالم ۴ ثانیه طول می‌کشید — بعد از هر قطع حداقل یک بار، و در انتظار شبکه
///      پیش از هر مسابقه هم. حالا اولین جواب موفق کافی است (AnyTrueAsync).
///   ۲) بعد از هر قطع، حتی وقتی sing-box کارت TUN را خودش برداشته بود، دو PowerShell (مسیرها/NRPT، و Disable-NetAdapter +
///      pnputil /remove-device روی هر کارت RahVPN حتی پنهان/در حال حذف) و چهار netsh (flushdns، پاک کردن destination cache و
///      ARP cache کارت فیزیکی) اجرا می‌شد: چند ثانیه «در حال قطع» و پاک شدن ARP/مسیرهای کارت واقعی = چند ثانیه اینترنت سیستم
///      بعد از قطع. pnputil روی کارت Wintunی که خودِ درایور در حال حذفش است، دستگاه را در حالت «در انتظار حذف» نگه می‌داشت.
///   ۳) sing-box بعدی (اتصال فوری بعد از قطع، یا نامزد بعدی TunGate) کارتی با همان نام «RahVPN» (و همان GUID که sing-box از نام
///      می‌سازد) می‌ساخت، در حالی که کارت قبلی هنوز کامل حذف نشده بود: ساختن کارت شکست می‌خورد یا کارت بدون مسیر/DNS درست بالا
///      می‌آمد → «وصل نشد» پشت‌سرهم یا قطع اینترنت سیستم با اتصال تازه، تا برنامه بسته شود و کمی صبر شود.
/// حالا: (الف) قطع موازی (sing-box با Ctrl+C و حداکثر StopWaitMs، موتورها هم‌زمان)، (ب) پاک‌سازی سنگین فقط اگر بعد از GraceMs
/// هنوز کارت/مسیری مانده (Decide)، (ج) هر TUN تازه نامی می‌گیرد که الان در سیستم نیست (PickName: RahVPN / RahVPN2) و پیش از
/// اجرای sing-box تا GoneWaitMs صبر می‌شود تا کارت هم‌نام قبلی واقعاً رفته باشد.
/// منطق محض، آزمون در tools/stabtest.
/// </summary>
internal static class TunTeardown
{
	internal static readonly string[] Names = { "RahVPN", "RahVPN2" };
	/// <summary>صبر برای خروج مؤدبانهٔ sing-box بعد از Ctrl+C (قبلاً ۸ ثانیه)، بعد بستن اجباری.</summary>
	internal const int StopWaitMs = 3000;
	/// <summary>بعد از بسته شدن sing-box، کارت Wintun ناهم‌زمان حذف می‌شود؛ تا این مدت فقط صبر (بدون PowerShell/pnputil).</summary>
	internal const int GraceMs = 4000;
	/// <summary>پیش از ساختن TUN تازه: حداکثر صبر تا کارت هم‌نام قبلی رفته باشد.</summary>
	internal const int GoneWaitMs = 5000;
	/// <summary>هر آزمون اینترنت مستقیم: سقف کل (اولین جواب موفق زودتر برمی‌گرداند).</summary>
	internal const int ProbeCapMs = 4500;

	internal enum Step { Done, Wait, HeavyCleanup, DnsCleanup }

	/// <summary>بعد از بستن sing-box: کارتی مانده؟ هنوز در مهلت حذف خود درایور هستیم؟</summary>
	/// <param name="forcedStop">
	/// 0.11.6 fix (مورد ۵، ویدیو ۲۰۲۶-۱۲-۱۸): sing-box به Ctrl+C جواب نداد و کشته شد (معمولاً همان تونل گیرکردهٔ E301 در اتصال دوبارهٔ
	/// خودکار). کارت Wintun با مرگ پردازش می‌رود، ولی پاک‌سازی DNS/مسیر که sing-box هنگام خروج مؤدبانه انجام می‌دهد انجام نشده؛ قبلاً
	/// «کارت رفت» = Done و مسابقهٔ تازه شروع می‌شد → Chrome حدود ۲۴ ثانیه DNS_PROBE_FINISHED_NO_INTERNET با لینک فیزیکی سالم.
	/// حالا: DnsCleanup (مسیرها، NRPT، کش DNS) پیش از ادامه، و پیش از مسابقهٔ تازه <see cref="WaitReadyAsync"/>.
	/// </param>
	internal static Step Decide(bool adapterPresent, bool routesLeft, bool singBoxAlive, int sinceStopMs, bool forcedStop = false)
	{
		if (!adapterPresent && !routesLeft) return forcedStop ? Step.DnsCleanup : Step.Done;
		if (singBoxAlive || sinceStopMs < GraceMs) return Step.Wait;
		return Step.HeavyCleanup;
	}

	/// <summary>
	/// نام کارت TUN تازه: نامی از Names که الان هیچ کارتی (حتی در حال حذف) با آن نیست؛ اگر هر دو هستند، نامی غیر از آخرین نام
	/// استفاده‌شده (کارت قدیمی‌تر زودتر رفته است).
	/// </summary>
	internal static string PickName(IEnumerable<string> present, string last)
	{
		var p = new HashSet<string>(present ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
		var free = Names.Where(n => !p.Contains(n)).ToList();
		if (free.Count > 0) return free.FirstOrDefault(n => !string.Equals(n, last, StringComparison.OrdinalIgnoreCase)) ?? free[0];
		return Names.FirstOrDefault(n => !string.Equals(n, last, StringComparison.OrdinalIgnoreCase)) ?? Names[0];
	}

	/// <summary>آیا این نام کارت مال ماست (RahVPN، RahVPN2، …)؟</summary>
	internal static bool IsOurName(string n) => n != null && n.StartsWith("RahVPN", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// اولین نتیجهٔ true از چند آزمون هم‌زمان (بقیه منتظر نمی‌مانند)؛ false وقتی همه false شدند یا capMs گذشت.
	/// باگ 0.11.5: Task.WaitAll(tasks, 6000) + Any → همیشه منتظر کندترین/بسته‌ترین مقصد.
	/// </summary>
	internal static async Task<bool> AnyTrueAsync(IEnumerable<Task<bool>> probes, int capMs)
	{
		var left = probes.ToList();
		var cap = Task.Delay(capMs);
		while (left.Count > 0)
		{
			var done = await Task.WhenAny(left.Cast<Task>().Append(cap)).ConfigureAwait(false);
			if (done == cap) return false;
			var t = (Task<bool>)done; left.Remove(t);
			if (t.Status == TaskStatus.RanToCompletion && t.Result) return true;
		}
		return false;
	}

	/// <summary>0.11.6 fix (مورد ۵): سقف صبر برای DNS/اینترنت مستقیم سیستم پیش از مسابقهٔ اتصال دوبارهٔ خودکار.</summary>
	internal const int ReadyBeforeRaceMs = 10000, ReadyGapMs = 700;

	/// <summary>
	/// 0.11.6 fix (مورد ۵): پیش از مسابقهٔ تازهٔ اتصال دوبارهٔ خودکار، تا DNS سیستم و یک مقصد مستقیم جواب بدهند صبر می‌شود (اولین
	/// جواب کافی؛ سقف capMs). true = آماده. قبلاً مسابقه بلافاصله بعد از قطع شروع می‌شد، حتی وقتی DNS سیستم هنوز برنگشته بود.
	/// </summary>
	internal static async Task<bool> WaitReadyAsync(Func<bool> ready, int capMs, int gapMs, CancellationToken ct)
	{
		var sw = System.Diagnostics.Stopwatch.StartNew();
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			bool ok = false;
			try { ok = await Task.Run(ready, ct).ConfigureAwait(false); } catch (OperationCanceledException) { throw; } catch { }
			if (ok) return true;
			int left = capMs - (int)sw.ElapsedMilliseconds;
			if (left <= 0) return false;
			await Task.Delay(Math.Min(gapMs, left), ct).ConfigureAwait(false);
		}
	}

	/// <summary>نسخهٔ هم‌زمان (برای کدهای غیر async پاک‌سازی).</summary>
	internal static bool AnyTrue(IEnumerable<Func<bool>> probes, int capMs)
		=> AnyTrueAsync(probes.Select(f => Task.Run(() => { try { return f(); } catch { return false; } })), capMs).GetAwaiter().GetResult();
}

/// <summary>
/// 2026-12-29 (CI 52452382557 / 52470649920, field «first round 0/2»): with stack "system" on Windows, traffic from the TUN reaches sing-box
/// as an INBOUND connection on the new RahVPN adapter. Every TUN is a fresh adapter (rotating name), which Windows puts in the Public /
/// unidentified firewall profile, so that inbound is dropped until network identification settles: 0/6 answers for the whole 25 s data
/// check (even 1.1.1.1 by IP), «connected» only after 20–40 s, engine-kill gate 18–26 s. One inbound allow rule for OUR sing-box.exe,
/// all profiles, created once (and re-created when the path changed). Pure logic here; netsh runs in Tunnel.
/// </summary>
internal static class SingBoxFirewall
{
	internal const string RuleName = "RahVPN sing-box TUN";
	internal static string ShowArgs => $"advfirewall firewall show rule name=\"{RuleName}\" verbose";
	internal static string DeleteArgs => $"advfirewall firewall delete rule name=\"{RuleName}\"";
	internal static string AddArgs(string exe) => $"advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow program=\"{exe}\" enable=yes profile=any";
	/// <summary>true = the rule for this exe is missing (netsh show printed no rule, or one for another path).</summary>
	internal static bool Needed(string showOutput, string exe) =>
		string.IsNullOrEmpty(showOutput) || showOutput.IndexOf(RuleName, StringComparison.OrdinalIgnoreCase) < 0 || showOutput.IndexOf(exe, StringComparison.OrdinalIgnoreCase) < 0;
}
