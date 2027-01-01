using System;

namespace Rah;

/// <summary>
/// 0.11.6 — پایش پیوستهٔ عبور داده و ترمیم سریع (درخواست کاربر ۲۰۲۶-۱۲-۱۷، موارد ۳ و ۴).
/// قبلاً: نگهبان هر ۵ ثانیه آزمون می‌کرد، بعد از سه شکست پشت‌سرهم (حدود ۲۰ ثانیه) فقط در لاگ می‌نوشت و هیچ ترمیمی نمی‌کرد
/// (اتصال دوبارهٔ خودکار حذف شده بود)؛ اگر موتور بعد از ضعیف شدن شبکه گیر می‌کرد، تونل تا قطع/وصل دستی یا تا تلاش‌های
/// کند خود موتور (backoff ده‌ها ثانیه‌ای) داده رد نمی‌کرد، و رابط همچنان «متصل» سبز نشان می‌داد.
/// حالا:
///   • وضعیت داده: بعد از NoDataAfterFails آزمون ناموفق پشت‌سرهم «متصل ولی داده رد نمی‌کند» (دکمهٔ قرمز)؛ با اولین آزمون موفق
///     همان لحظه به حالت عادی برمی‌گردد.
///   • فاصلهٔ آزمون: عادی OkIntervalMs، در وضعیت بد BadIntervalMs (برگشت داده سریع دیده شود).
///   • ترمیم (فقط وقتی شبکهٔ فیزیکی بالاست): بعد از RestartAfterSec بی‌داده، اجرای دوبارهٔ موتور روش (TUN و sing-box می‌مانند؛
///     اتصال‌های گیرکرده بسته می‌شوند و موتور با نشانی قبلی سریع وصل می‌شود)، حداکثر MaxRestarts بار با فاصلهٔ RestartGapSec؛
///     بعد از ReconnectAfterSec بی‌داده، مسابقهٔ تازه (حداکثر MaxAutoReconnects بار در AutoReconnectWindowSec).
///   • برگشت شبکه بعد از قطع/تعویض: اگر آزمون بعدی هنوز رد شد، موتور بی‌درنگ دوباره اجرا می‌شود (بدون انتظار RestartAfterSec).
/// منطق محض (زمان تزریق می‌شود)، آزمون در tools/tuntest.
/// </summary>
internal sealed class LinkHealth
{
	internal const int OkIntervalMs = 15000, // speed S2: was 4000 (fresh TLS probe burst every 4 s competed with user traffic, esp. upload) BadIntervalMs = 1500, OkProbeTimeoutMs = 4000, BadProbeTimeoutMs = 3000;
	/// <summary>
	/// 0.13.0-test2 stability (owner 2026-12-25; telemetry 0.12.x–0.13.0w: E312 «no data» restarts after 3 s, E313 «recovery CapReached»):
	/// a short stall is NOT repaired any more — the engine usually recovers by itself (0.10.6 behaviour: only watch). An automatic action
	/// needs a long, confirmed outage: RestartAfterSec (30 s) of failed probes AND no tunnel traffic AND the physical network up; one engine
	/// restart per outage (in place, the TUN stays: MainForm stall recovery), a fresh race only after ReconnectAfterSec. How many automatic
	/// actions may run is decided by ONE limiter for everything (engine death, stall, fresh race): <see cref="Budget"/> (RecoveryBudget).
	/// Before: RestartAfterSec 6, two restarts 10 s apart, reconnect at 28 s, its own reconnect cap + a second cap in EngineRecovery.
	/// </summary>
	internal const int NoDataAfterFails = 2, MaxRestarts = 1, MaxAutoReconnects = RecoveryBudget.Max;
	internal const double RestartAfterSec = 30, RestartGapSec = 30, ReconnectAfterSec = 75, AutoReconnectWindowSec = RecoveryBudget.WindowSec;
	/// <summary>The one limiter of automatic actions (shared with MainForm's engine recovery).</summary>
	internal readonly RecoveryBudget Budget;

	internal enum Act { None, ShowNoData, ShowOk, RestartEngine, Reconnect }

	/// <summary>
	/// 0.11.6 fix (اسپیدتست ۲۰۲۶-۱۲-۱۸، مورد ۱): E301 کاذب زیر بار upload — در ۱۰ از ۱۳ اسپیدتست E301 حین upload یا تا ۱۵ ثانیه بعدش
	/// آمد (تاخیر زیر بار ۲٫۵ تا ۵٫۳ ثانیه، بیشتر از مهلت ۳–۴ ثانیهٔ آزمون). حالا:
	///   • ترافیک واقعی تونل (بایت‌های کارت TUN از Tick، <see cref="Traffic"/>) دیده می‌شود: آزمون ناموفقی که در پنجره‌اش حداقل
	///     <see cref="AliveBytes"/> بایت از تونل رد شده «ناموفق» شمرده نمی‌شود (داده رد می‌شود؛ فقط آزمون در صف مانده)؛ پس «بی‌داده» فقط
	///     با NoDataAfterFails شکست پشت‌سرهم و پنجره‌های بی‌ترافیک. سقف MaxActiveOverrides پشت‌سرهم: ترافیک مستقیم ایران (که هم از
	///     TUN می‌گذرد) تونل خارجی مرده را برای همیشه پنهان نکند.
	///   • لینک پر (<see cref="Busy"/>): مهلت آزمون BusyProbeTimeoutMs.
	/// </summary>
	internal const long AliveBytes = 128 * 1024, BusyBytesPerSec = 128 * 1024;
	internal const int BusyProbeTimeoutMs = 9000, MaxActiveOverrides = 6;
	long rxWin, txWin; double rate; int overrides;

	/// <summary>بایت‌های کارت TUN از آخرین فراخوانی (هر ثانیه از Tick).</summary>
	internal void Traffic(long dRx, long dTx, double secs)
	{
		dRx = Math.Max(0, dRx); dTx = Math.Max(0, dTx);
		rxWin += dRx; txWin += dTx;
		if (secs > 0.2) rate = (dRx + dTx) / secs;
	}
	/// <summary>لینک پر است (upload/download سنگین): آزمون مهلت بیشتری می‌گیرد.</summary>
	internal bool Busy => rate >= BusyBytesPerSec;
	/// <summary>speed S2: user traffic in the window already proves the tunnel; a fresh probe then only
	/// competes with it (upload 0.12 vs download 19.21 field). Skip is capped (MaxActiveOverrides in a row,
	/// never while noData/failing) so Iran-direct TUN traffic cannot hide a dead foreign tunnel for ever;
	/// after the cap a real probe runs and resets the count via Probe(trafficProof: false).</summary>
	internal bool TrafficProvesAlive => Math.Max(rxWin, txWin) >= AliveBytes;
	int probeSkips;
	internal bool SkipProbeForTraffic()
	{
		if (!TrafficProvesAlive || noData || fails > 0 || probeSkips >= MaxActiveOverrides) return false;
		probeSkips++; return true;
	}

	bool noData, netWasDown, unproven; int flapCount; int fails, restarts; TimeSpan? badSince; TimeSpan lastRestart = TimeSpan.FromDays(-1);
	/// <summary>0.13.0-test2: last probe window in which data (≥ AliveBytes) passed the tunnel — the outage clock never starts before it.</summary>
	TimeSpan? lastTraffic;

	/// <param name="startNoData">TUN بالا آمد ولی آزمون پس از TUN رد شد (اتصال با وضعیت «داده رد نمی‌کند» شروع می‌شود)</param>
	internal LinkHealth(bool startNoData = false, TimeSpan? now = null, RecoveryBudget budget = null)
	{
		Budget = budget ?? new RecoveryBudget();
		if (startNoData) { noData = true; fails = NoDataAfterFails; badSince = now ?? TimeSpan.Zero; }
	}

	/// <summary>تونل تازه (بعد از هر اتصال یا اتصال دوبارهٔ خودکار): وضعیت داده از نو، ولی شمارش اتصال‌های دوبارهٔ خودکار می‌ماند.</summary>
	internal void Begin(bool startNoData, TimeSpan now, double engineSetupSec = 0)
	{
		SetupSec = engineSetupSec > 0 ? engineSetupSec : 0;
		noData = startNoData; unproven = startNoData; fails = startNoData ? NoDataAfterFails : 0; badSince = startNoData ? now : (TimeSpan?)null;
		restarts = 0; flapCount = 0; netWasDown = false; lastRestart = TimeSpan.FromDays(-1); routeCut = false; CutReconnect = false; lastTraffic = null;
		overrides = 0; probeSkips = 0; rxWin = txWin = 0; rate = 0; rttMs = -1; // per-connection reset: stale overrides/rtt/busy must not leak
	}

	/// <summary>
	/// 0.11.9 fix (E301 میدانی ۲۰۲۶-۱۲-۱۹، خودکار، wg-nat64-fi): عیب‌یابی E301 (DropDiag) گفت «اینترنت داخلی و موتور سالم‌اند؛ مسیر خارج
	/// (فیلتر یا سرور روش) قطع است»، ولی نگهبان باز دو بار همان موتور را دوباره اجرا کرد (۱۳ و ۲۷ ثانیه بعد، TUN بالا، دانلود 8 Kb/s، آپلود 0)
	/// و تازه بعد از ReconnectAfterSec مسابقهٔ تازه داد. اجرای دوبارهٔ موتور مسیرِ فیلترشده را درست نمی‌کند. حالا:
	///   • <see cref="RouteCut"/>: داوری Route برای همین قطعی از MainForm (وقتی DropDiag تمام شد) می‌رسد؛ از آن به بعد هیچ اجرای دوبارهٔ
	///     همان موتور نیست و به محض RestartAfterSec بی‌داده (و فاصلهٔ RestartGap بعد از ترمیم قبلی، برای موتورهای کند مثل Psiphon) Act.Reconnect؛
	///     سقف AutoReconnectAllowed همان است (اگر پر است، رفتار قبلی: ترمیم سریع تنها کار ممکن).
	///   • داوری‌های WiFi/Isp/Engine/Unknown به LinkHealth نمی‌رسند (رفتار قبلی).
	///   • برگشت داده، قطع/تعویض شبکه یا تونل تازه داوری را پاک می‌کند (داوری کهنه برای شبکهٔ دیگر نیست).
	///   • <see cref="CutReconnect"/>: آخرین Act.Reconnect به‌خاطر مسیر قطع بود (MainForm آن روش را در مسابقهٔ بعد کنار می‌گذارد، RouteCuts).
	/// </summary>
	bool routeCut;
	internal bool RouteCutKnown => routeCut;
	internal bool CutReconnect { get; private set; }
	internal Act RouteCut(TimeSpan now)
	{
		if (!noData && fails == 0) return Act.None; // داده در این فاصله برگشت: داوری کهنه
		routeCut = true;
		return CutDue(now) ? TakeCutReconnect(now) : Act.None;
	}
	bool CutDue(TimeSpan now) => routeCut && badSince.HasValue && Quiet(now) >= TimeSpan.FromSeconds(RestartAfterSec)
		&& now - lastRestart >= TimeSpan.FromSeconds(RestartGap); // 0.13.0-test2: the cap is taken in TakeCutReconnect (one shared RecoveryBudget)
	Act TakeCutReconnect(TimeSpan now)
	{
		if (!TakeAutoReconnect(now) && (Quiet(now) < TimeSpan.FromSeconds(ReconnectAfterSec) || !OverBudgetDue(now))) return Act.None; if (!AutoReconnectAllowed(now)) lastOverBudget = now;
		badSince = now; restarts = 0; CutReconnect = true;
		return Act.Reconnect;
	}
	/// <summary>0.13.0-test2: confirmed outage length — failed probes AND no tunnel traffic since (the later of the two clocks).</summary>
	TimeSpan Quiet(TimeSpan now)
	{
		if (!badSince.HasValue) return TimeSpan.Zero;
		var from = lastTraffic.HasValue && lastTraffic.Value > badSince.Value ? lastTraffic.Value : badSince.Value;
		return now - from;
	}

	/// <summary>
	/// 0.11.6 fix (field 2026-12-18, psiphon-nl / warp-via-psiphon / wg-psiphon): موتورهای Psiphon دوباره‌وصل‌شدن را 10-46 ثانیه
	/// طول می‌دهند؛ ترمیم دوم ۱۰ ثانیه بعد از اولی همان دوباره‌وصل‌شدن را می‌کشت و تونل تا اتصال دوبارهٔ خودکار (63-105 ثانیه) مرده می‌ماند.
	/// فاصلهٔ ترمیم‌ها و اتصال دوبارهٔ خودکار بعد از ترمیم = دست‌کم ۱٫۵ برابر زمان اتصال همین موتور + ۵ ثانیه (سقف MaxSetupGapSec).
	/// </summary>
	internal double SetupSec { get; private set; }
	internal const double MaxSetupGapSec = 60;
	internal double RestartGap => Math.Max(RestartGapSec, SetupSec > 0 ? Math.Min(MaxSetupGapSec, 1.5 * SetupSec + 5) : 0);

	internal bool NoData => noData;
	/// <summary>0.13.0 owner decision (both platforms): «connected» as soon as the tunnel is up; red «no data» only after a data check really failed
	/// (a tunnel kept without a passed check is not shown red before its first probe, nor while its traffic still flows).</summary>
	internal bool ShowNoData => noData && !unproven;
	internal int Fails => fails;
	internal int Restarts => restarts;
	/// <summary>فاصله تا آزمون بعدی.</summary>
	internal int NextDelayMs => noData || fails > 0 ? BadIntervalMs : OkIntervalMs;
	/// <summary>مهلت آزمون بعدی (در وضعیت بد کوتاه‌تر تا برگشت داده زودتر دیده شود).</summary>
	internal int ProbeTimeoutMs => Math.Max(Busy ? BusyProbeTimeoutMs : noData || fails > 0 ? BadProbeTimeoutMs : OkProbeTimeoutMs, RttProbeTimeoutMs);

	/// <summary>
	/// 0.11.6 fix (Psiphon field test 2026-12-18): each watchdog probe is a fresh connection through the tunnel (DNS, TCP via the engine,
	/// TLS, request ≈ 4 round trips). On a high-RTT exit (Psiphon US/LAX, in-tunnel latency 1.3 s) that takes 4.5-7.5 s, so with the fixed
	/// 3-4 s timeout a slow but working Psiphon tunnel failed every probe → E301 «no data» → engine restart (Psiphon re-establishes for
	/// 10-20 s, often on another server) → real stalls. The timeout now also covers RttFactor × the measured in-tunnel latency + 1 s
	/// (capped at MaxProbeTimeoutMs), so only a tunnel that really carries nothing is declared dead.
	/// </summary>
	internal const int RttFactor = 5, RttSlackMs = 1000, MaxProbeTimeoutMs = 15000;
	int rttMs = -1;
	/// <summary>Latest in-tunnel latency (ms, from Latency.MeasureAsync); a failed measurement (&lt;0) keeps the previous value.</summary>
	internal void Rtt(int ms) { if (ms > 0) rttMs = ms; }
	internal int RttProbeTimeoutMs => rttMs > 0 ? Math.Min(MaxProbeTimeoutMs, RttFactor * rttMs + RttSlackMs) : 0;

	/// <summary>شبکهٔ فیزیکی قطع یا عوض شد / برگشت.</summary>
	internal void NetChanged(bool up) { if (!up) { netWasDown = true; routeCut = false; } }
	internal void NetReturned() { netWasDown = true; routeCut = false; }
	internal const double NetReturnGraceSec = 15;
	TimeSpan lastOverBudget = TimeSpan.FromDays(-1); bool OverBudgetDue(TimeSpan now) => now - lastOverBudget >= TimeSpan.FromSeconds(RecoveryBudget.WindowSec);

	/// <summary>
	/// نتیجهٔ یک آزمون عبور داده. netUp: کارت فیزیکی مسیر پیش‌فرض بالاست. خروجی: یک کار برای رابط/تونل.
	/// ترتیب اولویت در یک آزمون ناموفق: اتصال دوباره > اجرای دوبارهٔ موتور > نمایش «داده رد نمی‌کند».
	/// 0.12.0-test fast stall detection: <paramref name="sentAt"/> = when the probe was sent. A probe that timed out after 3-4 s proves the
	/// tunnel carried nothing since it was SENT, so the stall is counted from then (was: from the moment its timeout fired, which added one
	/// whole probe timeout to every stall: engine repair at ~13 s after the stall began, now ~8.5 s). Against false positives the repair
	/// (and the fresh race) still needs «no data» = <see cref="NoDataAfterFails"/> consecutive failed probes without tunnel traffic, so one
	/// long probe (busy link, 9 s timeout) never repairs on its own.
	/// </summary>
	internal Act Probe(bool ok, TimeSpan now, bool netUp, TimeSpan? sentAt = null, bool trafficProof = false)
	{
		if (!trafficProof) probeSkips = 0; // speed S2: a real probe re-arms the traffic-skip cap
		bool active = Math.Max(rxWin, txWin) >= AliveBytes;
		rxWin = txWin = 0;
		// field1 stability: TUN traffic includes Iran-direct; once the override budget is spent it must stop
		// pushing the outage clock, or Quiet() never grows and restart/reconnect never fire (dead 10-40 min).
		if (active && overrides < MaxActiveOverrides) lastTraffic = now;
		if (ok)
		{
			flapCount = 0;
			bool was = noData;
			noData = false; fails = 0; badSince = null; restarts = 0; netWasDown = false; overrides = 0; routeCut = false;
			return was ? Act.ShowOk : Act.None;
		}
		// داده در همین پنجره از تونل رد شد: آزمون ناموفق شمرده نمی‌شود (زمان بی‌داده هم از نو)
		if (active && netUp && overrides < MaxActiveOverrides)
		{
			overrides++;
			if (!noData) { fails = 0; badSince = null; } else badSince = now;
			return Act.None;
		}
		fails++; unproven = false;
		badSince ??= sentAt.HasValue && sentAt.Value < now ? sentAt.Value : now;
		bool show = false;
		if (!noData && fails >= NoDataAfterFails) { noData = true; show = true; }
		if (!netUp) { netWasDown = true; routeCut = false; return show ? Act.ShowNoData : Act.None; }
		// 0.13.0-test2: network back but the tunnel still silent → the outage is counted from now (network up); no instant engine restart
		// (was: restart on the first failed probe after the network came back — aether redials by itself within seconds)
		if (netWasDown) { netWasDown = false; double q = Quiet(now).TotalSeconds; lastTraffic = null; flapCount++; badSince = now - TimeSpan.FromSeconds(Math.Min(Math.Min(RestartAfterSec, NetReturnGraceSec * flapCount), q + NetReturnGraceSec * (flapCount - 1))); } // flap must not zero outage clock
		var bad = Quiet(now);
		// 0.11.9: مسیر خارج قطع است (DropDiag Route) → بدون ترمیم بی‌فایدهٔ همان موتور، مسابقهٔ تازه
		if (routeCut)
		{
			if (CutDue(now)) return TakeCutReconnect(now);
			return show ? Act.ShowNoData : Act.None;
		}
		if (!noData) return show ? Act.ShowNoData : Act.None; // one quiet failure is never a stall (sentAt may make «bad» long at once)
		if (bad >= TimeSpan.FromSeconds(ReconnectAfterSec) && now - lastRestart >= TimeSpan.FromSeconds(RestartGap) && (AutoReconnectAllowed(now) || OverBudgetDue(now)))
		{
			if (!TakeAutoReconnect(now)) lastOverBudget = now; badSince = now; restarts = 0; CutReconnect = false;
			return Act.Reconnect;
		}
		if (bad >= TimeSpan.FromSeconds(RestartAfterSec) && restarts < MaxRestarts && now - lastRestart >= TimeSpan.FromSeconds(RestartGap) && (AutoReconnectAllowed(now) || bad >= TimeSpan.FromSeconds(ReconnectAfterSec)))
		{
			restarts++; lastRestart = now;
			return Act.RestartEngine;
		}
		return show ? Act.ShowNoData : Act.None;
	}

	/// <summary>سقف کارهای خودکار (0.13.0-test2: همان یک RecoveryBudget برای مرگ موتور، ترمیم و مسابقهٔ تازه).</summary>
	internal bool AutoReconnectAllowed(TimeSpan now) => Budget.Count(now) < RecoveryBudget.Max;
	/// <summary>یک کار خودکار (مسابقهٔ تازه) از همان سقف مشترک برداشته می‌شود؛ false اگر سقف پر است.</summary>
	internal bool TakeAutoReconnect(TimeSpan now) => Budget.TryTake(now, out _);

	/// <summary>
	/// تأخیر تلاش بعدی وقتی اتصال دوبارهٔ خودکار وصل نشد (شبکهٔ ضعیف): کوتاه و با سقف کم (۲، ۴، ۸، بعد همیشه ۱۰ ثانیه)؛
	/// قبلاً اصلاً تلاش دوباره نبود.
	/// </summary>
	internal static int RetryDelayMs(int attempt) => attempt <= 0 ? 2000 : Math.Min(10000, 2000 << Math.Min(attempt, 3));
}

/// <summary>
/// 0.11.6 fix (مورد ۴، ویدیو ۲۰۲۶-۱۲-۱۸): سرعت بالا/پایین یکسان (مثلاً 2.7/2.7 Mb/s) در پنجره‌های E301. علت: پشتهٔ «system» sing-box هر
/// بایت برنامه را دو بار از کارت TUN می‌گذراند (بستهٔ برنامه وارد TUN، نسخهٔ بازنویسی‌شده دوباره از TUN به شنوندهٔ خود sing-box؛ برای
/// جواب هم همین)، پس شمارنده‌های ارسال و دریافت TUN هر دو ≈ بالا + پایین‌اند و جهت ندارند. Tick آن‌ها را جدا با کارت فیزیکی سقف
/// می‌زد؛ وقتی ترافیک تونل از هر دو جهت کارت فیزیکی کمتر بود (تونل بی‌داده، ترافیک دیگر روی کارت)، هر دو عدد همان مجموع TUN می‌شد.
/// حالا TUN فقط «مجموع» است و جهت از کارت فیزیکی: اگر مجموع ≥ فیزیکی، همان اعداد فیزیکی؛ وگرنه هر دو جهت به نسبت مجموع کوچک می‌شوند.
/// 0.11.6 fix (field test 2026-12-18, upload): the meter showed 0 during an upload that was really leaving the Wi-Fi at 300-400 KB/s.
/// The app wrote the whole 15 MB into the TUN within ~3 s (sing-box / engine socket buffers take it at local speed), then the engine
/// drained it to the network for ~20 s while the TUN counters stayed almost still (only ACKs), so «TUN total caps the physical bytes»
/// gave 0. Now TUN bytes that the physical adapter has not carried yet are kept as a backlog (credit) and paid out against the
/// physical bytes of the next seconds; the credit is capped (MaxCredit) and expires CreditLifeSec after it was last topped up, so
/// traffic outside the tunnel is still not shown for long. Instance per connection (MainForm.meter, reset at connect/disconnect).
/// </summary>
internal sealed class SpeedMeter
{
	internal const long MaxCredit = 64L << 20;
	internal const double CreditLifeSec = 45;
	long credit; double sinceTopUp;
	internal long Credit => credit;

	/// <summary>Stateless one-tick split (no backlog), kept for callers and tests of the per-tick rule.</summary>
	internal static (long Down, long Up) Split(long dTunRx, long dTunTx, long dPhysRx, long dPhysTx, bool capByPhys)
		=> new SpeedMeter().Next(dTunRx, dTunTx, dPhysRx, dPhysTx, capByPhys, 1.0);

	/// <param name="capByPhys">کارت فیزیکی موقع اتصال شناخته شد و شمارنده‌هایش خوانده شد</param>
	internal (long Down, long Up) Next(long dTunRx, long dTunTx, long dPhysRx, long dPhysTx, bool capByPhys, double secs)
	{
		dTunRx = Math.Max(0, dTunRx); dTunTx = Math.Max(0, dTunTx);
		if (!capByPhys) return (dTunRx, dTunTx);
		dPhysRx = Math.Max(0, dPhysRx); dPhysTx = Math.Max(0, dPhysTx);
		sinceTopUp += Math.Max(0, secs);
		if (sinceTopUp > CreditLifeSec) credit = 0;
		long tun = Math.Max(dTunRx, dTunTx), phys = dPhysRx + dPhysTx;
		long total = tun + credit; // this tick's tunnel bytes plus what the TUN took earlier and the network has not carried yet
		if (total <= 0) return (0, 0);
		if (phys <= 0) { TopUp(tun); return (0, 0); }
		if (total >= phys)
		{
			long rest = total - phys;            // more went into the tunnel than left the adapter: buffered, pay it out later
			if (tun > phys) TopUp(tun - phys); else credit = Math.Min(credit, rest);
			return (dPhysRx, dPhysTx);
		}
		credit = 0;
		double k = (double)total / phys;
		return ((long)(dPhysRx * k), (long)(dPhysTx * k));
	}

	void TopUp(long bytes)
	{
		if (bytes <= 0) return;
		credit = Math.Min(MaxCredit, credit + bytes); sinceTopUp = 0;
	}

	internal void Reset() { credit = 0; sinceTopUp = 0; }
}

/// <summary>
/// 0.11.6 — تنظیم موتور aether برای برگشت سریع بعد از افت شبکه (مورد ۴) و سربار کمتر هر اتصال (مورد ۷). متغیرهای محیطی رسمی
/// aether 2.4.0 (aether --help). پیش‌فرض‌های aether برای سرور/دسک‌تاپ پایدار است، نه شبکهٔ ضعیف ایران:
///   • MASQUE روی HTTP/2: keepalive هر ۱۵ ثانیه و ۲۰ ثانیه مهلت جواب → اتصال مرده تا ۳۵ ثانیه دیده نمی‌شد (تونل «وصل» ولی بی‌داده)؛
///     حالا ۵ + ۸ = ۱۳ ثانیه.
///   • WireGuard: ۱۰ ثانیه سکوت تا «مرده» → ۸؛ فاصلهٔ اتصال دوباره بعد از افت ۲ → ۱ ثانیه.
///   • AETHER_ROUTE_SNIFF: aether برای قواعد مسیر خودش (که راه استفاده نمی‌کند) تا ۴۰۰ میلی‌ثانیه منتظر اولین بایت هر اتصال
///     می‌ماند؛ sing-box خودش sniff می‌کند. خاموش = بدون تأخیر اضافه برای پروتکل‌هایی که اول سرور حرف می‌زند.
/// </summary>
internal static class EngineTune
{
	internal static readonly (string Key, string Value)[] AetherEnv =
	{
		// 0.13.0-test2: keepalive / dead-detection back to aether's own defaults (MASQUE 15 + 20 s, WireGuard stale 10 s, redial 2 s).
		// REPRO 0.11.6–0.13.0: 5 + 8 s / 8 s / 1 s declared lossy, high-RTT Iranian links dead and redialled them over and over (micro-drops
		// that the watchdog turned into full resets). Written out explicitly so an older aether default can't drift; only the sniff stays off.
		("AETHER_MASQUE_H2_KEEPALIVE_SECS", "15"), ("AETHER_MASQUE_H2_KEEPALIVE_TIMEOUT_SECS", "20"),
		("AETHER_WG_STALE_SECS", "10"), ("AETHER_MASQUE_RECONNECT_SECS", "2"), ("AETHER_WG_RECONNECT_SECS", "2"),
		("AETHER_ROUTE_SNIFF", "0"),
	};
	/// <summary>حداکثر زمان تا دیده شدن اتصال مردهٔ MASQUE/HTTP2 (keepalive + مهلت جواب).</summary>
	internal static int MasqueDeadDetectSec => Get("AETHER_MASQUE_H2_KEEPALIVE_SECS", 15) + Get("AETHER_MASQUE_H2_KEEPALIVE_TIMEOUT_SECS", 20);
	internal static int Get(string key, int def) { foreach (var (k, v) in AetherEnv) if (k == key && int.TryParse(v, out int x)) return x; return def; }
}

/// <summary>
/// The ONE cap of automatic actions (0.13.0-test2: engine-death recovery, stall restart and fresh race / auto-reconnect all take from the
/// same budget — before, EngineRecovery's budget and LinkHealth's reconnect queue limited the same outage twice, so a failed recovery
/// fell through to a reconnect and the two caps together allowed 6 interruptions per 5 min plus «CapReached» disconnects):
/// <see cref="Max"/> per rolling <see cref="WindowSec"/>, growing backoff only for a crash loop (<see cref="QuietSec"/>).
/// </summary>
internal sealed class RecoveryBudget
{
	internal const int Max = 3;
	internal const double WindowSec = 300;
	/// <summary>Wait before the n-th recovery inside the window (0.12.0-test fast recovery: first two at once, the third after 3 s; was 0/3/10 s) — only inside <see cref="QuietSec"/> of the previous one.</summary>
	internal static readonly int[] WaitMs = { 0, 0, 3000 };
	/// <summary>
	/// 0.12.0-e203c: the growing wait is a crash-loop guard, so it applies only when the previous recovery was less than QuietSec ago (the
	/// engine died again soon after it was repaired). A recovery after a healthy spell starts at once (cap unchanged: 3 per 5 min).
	/// </summary>
	internal const double QuietSec = 60;
	readonly System.Collections.Generic.Queue<TimeSpan> taken = new System.Collections.Generic.Queue<TimeSpan>();
	TimeSpan? last;

	internal int Count(TimeSpan now)
	{
		while (taken.Count > 0 && now - taken.Peek() >= TimeSpan.FromSeconds(WindowSec)) taken.Dequeue();
		return taken.Count;
	}
	internal bool TryTake(TimeSpan now, out int waitMs)
	{
		int n = Count(now);
		waitMs = 0;
		if (n >= Max) return false;
		waitMs = last.HasValue && now - last.Value < TimeSpan.FromSeconds(QuietSec) ? WaitMs[Math.Min(n, WaitMs.Length - 1)] : 0;
		taken.Enqueue(now); last = now;
		return true;
	}
}

/// <summary>
/// 2026-12-30 (Opus P0 item 1, grace only): no watchdog data probe for TunGraceMs after the TUN comes up —
/// routes/DNS may not be installed yet, so an immediate probe can fail on a healthy tunnel and count toward a
/// false E301. Scoped to the connection generation that owns the watchdog, so a stale timestamp from a
/// previous connection never gates a new one. Engine-death checks in the watchdog still run during grace.
/// </summary>
internal static class WatchdogPolicy
{
	internal const int TunGraceMs = 3000;
	internal static bool InTunGrace(int readyGen, int currentGen, double msSinceReady, int graceMs = TunGraceMs)
		=> readyGen >= 0 && readyGen == currentGen && msSinceReady >= 0 && msSinceReady < graceMs;
}
