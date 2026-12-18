using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>
/// 0.11.5-test (درخواست کاربر ۲۰۲۶-۱۲-۱۷ ۱۷:۵۴): تا وقتی VPN واقعاً وصل نشده، اینترنت سیستم قطع نشود.
/// قبلاً: بلافاصله بعد از مسابقه کارت TUN (sing-box) بالا می‌آمد و ترافیک کل سیستم وارد آن می‌شد، و آزمون عبور ترافیک تا ۲۵ تا ۶۰ ثانیه
/// طول می‌کشید؛ اگر تونل خراب بود، کامپیوتر در همهٔ آن مدت اینترنت نداشت.
/// حالا برای هر نامزد به ترتیب (برنده، بعد نفرهای بعدی مسابقه):
///   ۱) آزمون سرتاسری از داخل SOCKS همان روش، بدون TUN (HTTPS واقعی به نام دامنه؛ DNS را خود موتور حل می‌کند). رد = TUN اصلاً بالا نمی‌آید.
///   ۲) TUN بالا می‌آید و آزمون عبور ترافیک سیستم حداکثر PostTunMaxMs (۸ ثانیه).
///   ۳) رد = TUN همان لحظه پایین می‌آید (اینترنت مستقیم برمی‌گردد) و بعد نامزد بعدی.
/// بدون kill switch: اگر هیچ نامزدی نماند، TUN پایین است و اینترنت مستقیم کار می‌کند.
/// منطق ترتیب محض است (کارها تزریق می‌شوند) و در tools/racetest آزمون می‌شود.
/// </summary>
internal sealed class TunGate<TCand, TResult> where TResult : class
{
	internal const int PostTunMaxMs = 8000, PreVerifyMs = 6000;
	/// <summary>آزمون از داخل SOCKS روش (بدون TUN).</summary>
	internal Func<TCand, CancellationToken, Task<bool>> PreVerify;
	/// <summary>بالا آوردن TUN برای این روش (خطا = استثنا؛ TUN در آن صورت هم پایین آورده می‌شود).</summary>
	internal Func<TCand, CancellationToken, Task> StartTun;
	/// <summary>آزمون عبور ترافیک سیستم از TUN با مهلت داده‌شده؛ null = رد.</summary>
	internal Func<TCand, int, CancellationToken, Task<TResult>> PostVerify;
	/// <summary>پایین آوردن فوری TUN (موتور روش زنده می‌ماند).</summary>
	internal Func<Task> StopTun;
	/// <summary>کنار گذاشتن روشی که رد شد (بستن موتورش).</summary>
	internal Action<TCand> Drop;
	internal Action<string> Log;
	/// <summary>چرا آخرین نامزد رد شد (برای پیام خطا).</summary>
	internal string LastWhy;
	/// <summary>
	/// 0.11.6 (درخواست کاربر): همین که TUN برای نامزدی بالا آمد (آزمون SOCKS آن قبول شده)، رابط «متصل» نشان می‌دهد؛ منتظر آزمون
	/// عبور داده نمی‌ماند. اگر آن آزمون رد شد و نامزد دیگری مانده، OnSwitch صدا زده می‌شود.
	/// </summary>
	internal Action<TCand> OnTunUp, OnSwitch;
	/// <summary>
	/// 0.11.6 fix (مورد ۶، «Connected» ~۵ ثانیه دیرتر از لاگ در ترکیبی): کار بعد از اعلام «متصل» و پیش از آزمون عبور داده. قبلاً صبر
	/// برای IP واقعی پیش از تونل (تا ۳ ثانیه) داخل StartTun بود، پس OnTunUp هم تا ۳ ثانیه بعد از بالا آمدن TUN صدا زده می‌شد.
	/// </summary>
	internal Func<TCand, CancellationToken, Task> AfterTunUp;
	/// <summary>
	/// 0.11.6: آخرین نامزدی که آزمون SOCKS و بالا آمدن TUN را گذراند ولی آزمون عبور داده بعد از TUN را نه، بالا می‌ماند
	/// (رابط: «متصل ولی داده رد نمی‌کند» و پایش پیوسته/ترمیم خودکار). false = رفتار 0.11.5 (TUN پایین، شکست).
	/// </summary>
	internal bool KeepLast;
	/// <summary>نامزد آخر بدون عبور داده بالا ماند (KeepLast).</summary>
	internal bool KeptWithoutData;

	internal async Task<(TCand Cand, TResult Result)> RunAsync(IList<TCand> ranked, int postTunMs, CancellationToken ct)
	{
		int window = Math.Min(postTunMs, PostTunMaxMs);
		for (int i = 0; i < ranked.Count; i++)
		{
			ct.ThrowIfCancellationRequested();
			var c = ranked[i]; LastWhy = null;
			var sw = Stopwatch.StartNew();
			bool pre;
			try { pre = await PreVerify(c, ct).ConfigureAwait(false); }
			catch (OperationCanceledException) { throw; }
			catch { pre = false; }
			if (!pre)
			{
				LastWhy = $"{c}: آزمون از داخل SOCKS (پیش از TUN) رد شد";
				Log?.Invoke($"✗ {c}: آزمون سرتاسری از داخل خود روش ({sw.ElapsedMilliseconds / 1000.0:0.0} ثانیه) جواب نداد؛ TUN بالا نیامد و اینترنت مستقیم دست‌نخورده ماند" + (i + 1 < ranked.Count ? " → نامزد بعدی" : ""));
				Drop?.Invoke(c);
				continue;
			}
			Log?.Invoke($"✓ {c}: آزمون سرتاسری از داخل خود روش ({sw.ElapsedMilliseconds / 1000.0:0.0} ثانیه) — حالا TUN");
			TResult r = null; bool tunUp = false;
			try
			{
				await StartTun(c, ct).ConfigureAwait(false);
				tunUp = true;
				try { OnTunUp?.Invoke(c); } catch { }
				if (AfterTunUp != null) await AfterTunUp(c, ct).ConfigureAwait(false);
				r = await PostVerify(c, window, ct).ConfigureAwait(false);
			}
			catch (Exception ex) when (!(ex is OperationCanceledException) || !ct.IsCancellationRequested)
			{
				LastWhy = $"{c}: {ex.Message}";
				if (i + 1 >= ranked.Count) { await StopTun().ConfigureAwait(false); throw; }
			}
			if (r != null) return (c, r);
			if (KeepLast && tunUp && i + 1 >= ranked.Count && !ct.IsCancellationRequested)
			{
				KeptWithoutData = true;
				LastWhy ??= $"{c}: ترافیک سیستم از TUN رد نشد";
				Log?.Invoke($"⚠ {c}: آزمون عبور ترافیک سیستم در {window / 1000} ثانیه رد شد؛ تونل بالا می‌ماند («متصل ولی داده رد نمی‌کند») و پایش/ترمیم خودکار ادامه می‌دهد");
				return (c, null);
			}
			if (tunUp && i + 1 < ranked.Count) try { OnSwitch?.Invoke(c); } catch { }
			// رد: TUN همین حالا پایین می‌آید تا اینترنت مستقیم برگردد، بعد نامزد بعدی
			await StopTun().ConfigureAwait(false);
			LastWhy ??= $"{c}: ترافیک سیستم از TUN رد نشد";
			Log?.Invoke($"✗ {c}: ترافیک سیستم در {window / 1000} ثانیه از TUN رد نشد؛ TUN پایین آمد و اینترنت مستقیم برگشت" + (i + 1 < ranked.Count ? " → نامزد بعدی" : ""));
			Drop?.Invoke(c);
		}
		return (default, null);
	}
}
