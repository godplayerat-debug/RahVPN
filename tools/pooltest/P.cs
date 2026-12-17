// 0.11.5-test: آزمون رفع E102 (PoolTune). REPRO میدانی ۲۰۲۶-۱۲-۱۷: خودکار ۲۰ موتور هم‌زمان اجرا می‌کند و در .NET Framework خواندن خروجی
// هر موتور (stdout/stderr) یک نخ thread pool را مسدود نگه می‌دارد؛ حلقهٔ بررسی روش‌ها (Task.Delay هر ۱٫۵ ثانیه) تا ثانیهٔ ۴۶ حتی یک بار
// اجرا نشد و مسابقهٔ ۳۰ ثانیه‌ای با E102 تمام شد در حالی که موتورها وصل بودند. این آزمون همان بار را می‌سازد (نخ‌های مسدود به تعداد
// جریان‌های خروجی ۲۰+ موتور، و روی ویندوز پردازش‌های واقعی با خروجی هدایت‌شده) و می‌سنجد که ۲۰ حلقهٔ «بررسی روش» در مهلت مسابقه
// واقعاً اجرا شوند. بدون PoolTune.Ensure شکست می‌خورد (جهش در tools/poolmutants.ps1).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Rah { static class P {
	static int fail;
	static void Ok(string name, bool cond, string detail = "")
	{
		Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
		if (!cond) fail++;
	}

	/// <summary>
	/// شبیه حلقهٔ Candidate.RunAsync: n حلقهٔ هم‌زمان، هر کدام Task.Delay(stepMs) و یک کار کوچک؛ تعداد دورهای هر حلقه در windowMs
	/// و بیشترین تأخیر یک Task.Delay نسبت به مقدار خواسته‌شده.
	/// </summary>
	static (int MinRounds, int MaxLateMs) Loops(int n, int stepMs, int windowMs)
	{
		var rounds = new int[n]; int maxLate = 0; var all = Stopwatch.StartNew();
		var tasks = Enumerable.Range(0, n).Select(i => Task.Run(async () =>
		{
			while (all.ElapsedMilliseconds < windowMs)
			{
				var sw = Stopwatch.StartNew();
				await Task.Delay(stepMs);
				int late = (int)sw.ElapsedMilliseconds - stepMs;
				InterlockedMax(ref maxLate, late);
				Interlocked.Increment(ref rounds[i]);
			}
		})).ToArray();
		Task.WaitAll(tasks, windowMs + 60000);
		return (rounds.Min(), maxLate);
	}
	static void InterlockedMax(ref int t, int v) { int c; while (v > (c = Volatile.Read(ref t)) && Interlocked.CompareExchange(ref t, v, c) != c) { } }

	static int Main()
	{
		ThreadPool.GetMinThreads(out int w0, out int io0);
		Console.WriteLine($"cores {Environment.ProcessorCount}, pool min before {w0}/{io0}, {RuntimeInformation.FrameworkDescription}");

		// ── منطق محض ──
		Ok("needed threads cover 2 per engine + headroom", PoolTune.Needed(20) >= 20 * 2 + 32 && PoolTune.Needed(60) >= 60 * 2 + 32);
		Ok("never below 128", PoolTune.Needed(0) >= 128);

		// ── رفع: همان کاری که برنامه پیش از اجرای موتورها می‌کند ──
		int engines = 24; // خودکار: ۲۰ روش + rah-outline/ciadpi/psiphon
		int got = PoolTune.Ensure(engines);
		ThreadPool.GetMinThreads(out int w1, out int io1);
		Ok("Ensure raises the minimum worker threads", w1 >= PoolTune.Needed(engines) && got == w1, $"{w0} -> {w1}");
		Ok("Ensure never lowers it", PoolTune.Ensure(1) >= w1);

		// ── بار واقعی: نخ‌های مسدود به تعداد جریان‌های خروجی موتورها ──
		int blocked = engines * PoolTune.PerEngine + 2 * Environment.ProcessorCount;
		using var release = new ManualResetEvent(false);
		int started = 0;
		for (int i = 0; i < blocked; i++) ThreadPool.QueueUserWorkItem(_ => { Interlocked.Increment(ref started); release.WaitOne(); });
		var procs = new List<Process>();
		if (Environment.OSVersion.Platform == PlatformID.Win32NT)
		{
			// پردازش‌های واقعی با خروجی هدایت‌شده (مثل Proc موتورها): ping هر ثانیه یک خط می‌نویسد، بقیهٔ زمان خواندن مسدود است
			for (int i = 0; i < 20; i++)
			{
				var p = new Process { StartInfo = new ProcessStartInfo("ping", "-n 40 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true } };
				p.OutputDataReceived += (s, e) => { }; p.ErrorDataReceived += (s, e) => { };
				try { p.Start(); p.StandardInput.Close(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); procs.Add(p); } catch { }
			}
		}
		var (minRounds, maxLate) = Loops(20, 1500, 9000);
		Console.WriteLine($"blocked work items started {Volatile.Read(ref started)}/{blocked}, engine-like processes {procs.Count}");
		// مسابقهٔ ۳۰ ثانیه‌ای: هر روش باید در ۹ ثانیه دست‌کم ۴ بار بررسی شود (قبلاً صفر بار تا ثانیهٔ ۴۶)
		Ok("REPRO E102: every method's check loop runs on time while 20+ engines hold pool threads", minRounds >= 4, $"min rounds {minRounds} in 9 s (step 1.5 s)");
		Ok("REPRO E102: no race timer is late by more than 1 s", maxLate < 1000, $"max late {maxLate} ms");
		release.Set();
		foreach (var p in procs) { try { if (!p.HasExited) p.Kill(); p.Dispose(); } catch { } }
		Console.WriteLine(fail == 0 ? "ALL POOL TESTS PASSED" : $"{fail} POOL TEST(S) FAILED");
		return fail == 0 ? 0 : 1;
	}
} }
