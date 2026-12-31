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
///   ۲) TUN بالا می‌آید و آزمون عبور ترافیک سیستم حداکثر <see cref="PostTun.WindowMs"/> (0.12.0-e203: ۱۲ تا ۲۰ ثانیه بسته به نوع و سرعت روش؛ قبلاً ثابت ۸ ثانیه).
///   ۳) رد = TUN همان لحظه پایین می‌آید (اینترنت مستقیم برمی‌گردد) و بعد نامزد بعدی.
/// بدون kill switch: اگر هیچ نامزدی نماند، TUN پایین است و اینترنت مستقیم کار می‌کند.
/// منطق ترتیب محض است (کارها تزریق می‌شوند) و در tools/racetest آزمون می‌شود.
/// </summary>
internal sealed class TunGate<TCand, TResult> where TResult : class
{
	internal const int PostTunMaxMs = PostTun.MaxMs, PreVerifyMs = 6000;
	/// <summary>
	/// 0.12.0-e203: floor of the post-TUN data-check window for this candidate's method type (<see cref="PostTun.FloorMs"/>); null = the
	/// base window. The window itself also grows with the time the method's own SOCKS test took (<see cref="PostTun.WindowMs"/>).
	/// </summary>
	internal Func<TCand, int> FloorMs;
	/// <summary>0.12.0-e203: the TUN came up for this candidate but its data check failed (not a SOCKS-test failure) → demote it.</summary>
	internal Action<TCand> OnDataFail;
	/// <summary>0.12.0-e203: did any candidate get a TUN (so the data check ran), and the window the last data check had (for the E203 text).</summary>
	internal bool AnyTunUp; internal int LastWindowMs;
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
	/// 0.11.6: OnTunUp right when the TUN is up (SOCKS test passed); 0.12.0-test: the UI shows «tunnel up, checking data…» there, not
	/// «connected» (see OnConnected). If the data check fails and another candidate is left, OnSwitch.
	/// </summary>
	internal Action<TCand> OnTunUp, OnSwitch;
	/// <summary>
	/// 0.11.6 fix (مورد ۶، «Connected» ~۵ ثانیه دیرتر از لاگ در ترکیبی): کار بعد از اعلام «متصل» و پیش از آزمون عبور داده. قبلاً صبر
	/// برای IP واقعی پیش از تونل (تا ۳ ثانیه) داخل StartTun بود، پس OnTunUp هم تا ۳ ثانیه بعد از بالا آمدن TUN صدا زده می‌شد.
	/// </summary>
	internal Func<TCand, CancellationToken, Task> AfterTunUp;
	/// <summary>
	/// 0.12.0-test (stability rule, user request 2026-12-20): «connected» only after the in-tunnel data check passed. OnTunUp now only
	/// tells the UI «tunnel up, checking data…»; OnConnected fires after PostVerify succeeded. KeepLast (0.11.6: the last candidate stayed up
	/// without data, «connected but no data») is removed: a TUN that carries nothing is torn down at once, so the PC keeps normal internet.
	/// </summary>
	internal Action<TCand> OnConnected;
	/// <summary>
	/// 0.13.0-test2 (C2, E203 2.4 % → 9.5 % of events when KeepLast was removed in 29536b22c): the LAST candidate whose own SOCKS test passed
	/// but whose in-tunnel check did not answer in its window is kept up instead of being torn down («connected, no data»; the watchdog
	/// decides later). Returns the result to report, or null = do not keep (e.g. a leak). Never used while another candidate is left.
	/// </summary>
	internal Func<TCand, TResult> KeepLast;
	/// <summary>The returned candidate was kept by <see cref="KeepLast"/> (its data check had failed).</summary>
	internal bool KeptWithoutData;

	internal async Task<(TCand Cand, TResult Result)> RunAsync(IList<TCand> ranked, int postTunMs, CancellationToken ct)
	{
		int cap = Math.Min(postTunMs, PostTunMaxMs); AnyTunUp = false; LastWindowMs = 0; KeptWithoutData = false;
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
			long preMs = sw.ElapsedMilliseconds;
			int window = LastWindowMs = Math.Min(PostTun.WindowMs(FloorMs?.Invoke(c) ?? 0, preMs), cap);
			Log?.Invoke($"✓ {c}: آزمون سرتاسری از داخل خود روش ({preMs / 1000.0:0.0} ثانیه) — حالا TUN (آزمون داده تا {window / 1000.0:0.#} ثانیه)");
			TResult r = null; bool tunUp = false;
			try
			{
				await StartTun(c, ct).ConfigureAwait(false);
				tunUp = AnyTunUp = true;
				try { OnTunUp?.Invoke(c); } catch { }
				if (AfterTunUp != null) await AfterTunUp(c, ct).ConfigureAwait(false);
				r = await PostVerify(c, window, ct).ConfigureAwait(false);
			}
			catch (Exception ex) when (!(ex is OperationCanceledException) || !ct.IsCancellationRequested)
			{
				LastWhy = $"{c}: {ex.Message}";
				if (i + 1 >= ranked.Count) { await StopTun().ConfigureAwait(false); throw; }
			}
			if (r != null) { try { OnConnected?.Invoke(c); } catch { } return (c, r); }
			if (tunUp && i + 1 >= ranked.Count && KeepLast != null)
			{
				TResult k = null; try { k = KeepLast(c); } catch { }
				if (k != null)
				{
					KeptWithoutData = true;
					Log?.Invoke($"⚠ {c}: ترافیک سیستم در {window / 1000.0:0.#} ثانیه از TUN جواب نداد، ولی آخرین روش است و آزمون خودش رد شد → TUN می‌ماند («متصل، داده رد نمی‌کند»؛ نگهبان ادامه می‌دهد)");
					try { OnConnected?.Invoke(c); } catch { }
					return (c, k);
				}
			}
			if (tunUp) try { OnDataFail?.Invoke(c); } catch { }
			if (tunUp && i + 1 < ranked.Count) try { OnSwitch?.Invoke(c); } catch { }
			// رد: TUN همین حالا پایین می‌آید تا اینترنت مستقیم برگردد، بعد نامزد بعدی
			await StopTun().ConfigureAwait(false);
			LastWhy ??= $"{c}: ترافیک سیستم از TUN رد نشد";
			Log?.Invoke($"✗ {c}: ترافیک سیستم در {window / 1000.0:0.#} ثانیه از TUN رد نشد؛ TUN پایین آمد و اینترنت مستقیم برگشت" + (i + 1 < ranked.Count ? " → نامزد بعدی" : ""));
			Drop?.Invoke(c);
		}
		return (default, null);
	}
}

/// <summary>
/// 0.12.0-e203 (user bug on 0.12.0: after several connects the TUN never comes up, E203 «close other proxies», survives a reboot).
/// Field log (PC, 2026-12-20 11:12–11:49): every method (wg, wg-psiphon, psiphon, psiphon-nl, masque-nat64-fi, wg-nat64-fi) passed its own
/// SOCKS test in 0.4–1.8 s, then the in-tunnel check ran exactly one round in its fixed 8 s window: system DNS through the tunnel (sing-box,
/// DoH via the engine, 10 s exchange timeout) had not answered yet → E203, while the BPB network test measured 65–96 % loss on that line.
/// The 8 s window was shorter than one sing-box DNS timeout, so a slow or lossy path could never pass. Now:
///   • window = max(type floor, 3 × own SOCKS-test time + 4 s), between <see cref="BaseMs"/> (12 s, above the 10 s DNS timeout) and
///     <see cref="MaxMs"/> (20 s); Direct engine and Hybrid floor 15 s, anything over Psiphon 20 s. A working tunnel still passes at its
///     first answer (2–3 s in the same log), so only a failing tunnel waits longer — with normal internet back right after.
///   • the E203 text says what failed: a timeout is not blamed on other proxies; only a leak (exit = your own IP / Iran) is.
/// Pure (no I/O); tested in tools/racetest, mutants in tools/racemutants.ps1.
/// </summary>
internal static class PostTun
{
	/// <summary>0.13.0-test2: 25 s data-check window, 60 s over Psiphon (0.10.6's windows; was 12–20 s). A working tunnel still passes at its first answer.</summary>
	internal const int BaseMs = 25000, EngineFloorMs = 25000, PsiphonFloorMs = 60000, TorFloorMs = 55000, MaxMs = 60000;
	/// <summary>Per measured second of the method's own SOCKS test, three seconds of data-check window, plus a fixed slack.</summary>
	internal const int PreFactor = 3, PreSlackMs = 4000;

	/// <summary>Floor by method type: Psiphon (any method over Psiphon) 60 s, Tor 55 s (slow circuits; the
	/// TunCheck.WindowMs(Tor) cap is also 55 s), Direct engine or Hybrid the engine floor, others the base.</summary>
	internal static int FloorMs(bool psiphon, bool engineOrHybrid, bool tor = false)
		=> psiphon ? PsiphonFloorMs : tor ? TorFloorMs : engineOrHybrid ? EngineFloorMs : BaseMs;

	/// <summary>Post-TUN data-check window for a method with this floor whose own SOCKS test took preMs.</summary>
	internal static int WindowMs(int floorMs, long preMs)
	{
		long w = Math.Max(BaseMs, floorMs);
		if (preMs > 0) w = Math.Max(w, preMs * PreFactor + PreSlackMs);
		return (int)Math.Min(w, MaxMs);
	}

	internal const string HintNoTun = "هیچ روشی از داخل موتور خودش به اینترنت آزاد نرسید (فیلتر یا شبکه)؛ نشانهٔ VPN/پروکسی دیگر نیست";
	internal const string HintLeak = "ترافیک از کنار تونل رفت (خروجی IP خود شما یا ایران بود)؛ اگر VPN/پروکسی دیگری روشن است آن را ببندید";
	/// <summary>
	/// First part of the E203 detail (the part the short error banner shows). tunUp = a TUN came up and its data check ran;
	/// leak = the check's last verdict was the exit criterion (traffic went around the tunnel).
	/// </summary>
	internal static string E203Hint(bool tunUp, bool leak, int windowMs)
		=> !tunUp ? HintNoTun
		: leak ? HintLeak
		: $"آزمون داده داخل تونل در {windowMs / 1000.0:0.#} ثانیه جواب نگرفت (شبکهٔ کند/پرافت یا روش کند)؛ نشانهٔ VPN/پروکسی دیگر نیست؛ اتصال بعدی دوباره اسکن می‌کند و روش دیگری را می‌آزماید";
}
