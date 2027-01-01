using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah;

/// <summary>یک پروسهٔ موتور با لاگ فایل؛ با بسته شدن برنامه (حتی crash) به‌خاطر Job Object کشته می‌شود.</summary>
internal sealed class Proc : IDisposable
{
	readonly Process p;
	readonly StreamWriter log;
	internal Proc(string exe, string args, string name)
	{
		Directory.CreateDirectory(Paths.Logs);
		log = new StreamWriter(Path.Combine(Paths.Logs, name + ".log"), false, new UTF8Encoding(false)) { AutoFlush = true };
		log.WriteLine($"{exe} {args}\n----");
		// v0.10.6 (fix2): stdin هم همیشه یک لولهٔ بسته (EOF) است. قبلاً stdin موتورها «stdin خود برنامه» بود؛ بعد از اولین قطع
		// (AttachConsole/FreeConsole در StopGracefully) آن هندل کهنه/بازاستفاده‌شده بود و هر موتور بعدی ورودی نامعلوم می‌گرفت.
		var si = new ProcessStartInfo(exe, args) {
			UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
			WorkingDirectory = Path.GetDirectoryName(exe), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
		// aether پایه‌ای را که دو بار پشت‌سرهم زود قطع شده (مثلاً با خاموش شدن Wi-Fi) ۳۰۰ ثانیه از اسکن کنار می‌گذارد؛
		// بعد از برگشت شبکه همان پایه‌ها تنها راه‌های باز هستند، پس این مهلت کوتاه می‌شود.
		si.EnvironmentVariables["AETHER_WG_ENDPOINT_COOLDOWN_SECS"] = "20";
		// 0.11.6: برگشت سریع بعد از افت شبکه و بدون sniff اضافه (EngineTune)
		foreach (var (k, v) in EngineTune.AetherEnv) si.EnvironmentVariables[k] = v;
		p = new Process { StartInfo = si };
		// 0.12.0-test fast recovery: the exit is an event (the watchdog acts at once), not something the next 4 s watchdog poll finds
		p.EnableRaisingEvents = true;
		p.Exited += (s, e) => { try { AnyExited?.Invoke(name); } catch { } };
		p.OutputDataReceived += (s, e) => Write(e.Data);
		p.ErrorDataReceived += (s, e) => Write(e.Data);
		p.Start();
		Job.Add(p);
		try { p.StandardInput.Close(); } catch { }
		p.BeginOutputReadLine(); p.BeginErrorReadLine();
	}
	void Write(string l) { if (l != null) { Spoke = true; lock (log) try { log.WriteLine(l); } catch { } } }
	/// <summary>0.12.0-cf-leak: the process has written at least one line (stdout/stderr) — started, not a silent cold start.</summary>
	internal volatile bool Spoke;
	/// <summary>0.12.0-test: raised (on a pool thread) when any engine / sing-box process exits, also after our own stop; arg = log name.</summary>
	internal static event Action<string> AnyExited;
	internal bool Exited { get { try { return p.HasExited; } catch { return true; } } }
	internal int ExitCode { get { try { return p.HasExited ? p.ExitCode : 0; } catch { return -1; } } }
	/// <summary>0.13.0-diag: process id for the restart log line (-1 if unknown).</summary>
	internal int Pid { get { try { return p.Id; } catch { return -1; } } }
	/// <summary>
	/// بستن مؤدبانه با Ctrl+C تا sing-box مسیرها، DNS و آداپتور TUN را خودش پاک کند؛ بعد از ۸ ثانیه بستن اجباری.
	/// v0.10.6 (fix2) — ریشهٔ «بعد از اولین قطع، هیچ اتصالی وصل نمی‌شود تا برنامه بسته و باز شود»:
	/// قبلاً خود برنامه AttachConsole/SetConsoleCtrlHandler/FreeConsole را صدا می‌زد. AttachConsole هندل‌های استاندارد
	/// برنامه را روی کنسول sing-box می‌گذاشت و FreeConsole آن‌ها را برنمی‌گرداند؛ از آن به بعد هر پردازش تازه (موتورها،
	/// powershell پاک‌سازی) هندل stdin کهنه/بازاستفاده‌شده به ارث می‌برد و پرچم «نادیده گرفتن Ctrl+C» هم بین پردازش‌ها نشت می‌کرد.
	/// حالا Ctrl+C را یک نمونهٔ جدا و کوتاه‌عمر از همین exe (--ctrlc pid) می‌فرستد؛ وضعیت کنسول این پردازش هرگز عوض نمی‌شود.
	/// </summary>
	/// <returns>0.11.6 fix: true اگر خودش (پیش از بستن اجباری) بسته شد؛ false یعنی کشته شد و ممکن است DNS/مسیرهایش مانده باشد.</returns>
	internal bool StopGracefully(int waitMs = 8000)
	{
		bool graceful = false;
		try
		{
			if (p.HasExited) { Dispose(); return true; }
			var self = System.Windows.Forms.Application.ExecutablePath;
			var sw = Stopwatch.StartNew();
			using (var h = Process.Start(new ProcessStartInfo(self, "--ctrlc " + p.Id) { UseShellExecute = false, CreateNoWindow = true }))
				h?.WaitForExit(Math.Min(4000, waitMs));
			graceful = p.WaitForExit(Math.Max(500, waitMs - (int)sw.ElapsedMilliseconds));
		}
		catch { }
		Dispose();
		return graceful;
	}
	/// <summary>حالت کمکی exe: فرستادن Ctrl+C به کنسول پردازش pid (فقط از Program.Main صدا زده می‌شود).</summary>
	internal static int SendCtrlC(int pid)
	{
		FreeConsole();
		if (!AttachConsole((uint)pid)) return 1;
		SetConsoleCtrlHandler(IntPtr.Zero, true);
		bool ok = GenerateConsoleCtrlEvent(0, 0);
		return ok ? 0 : 2;
	}
	[DllImport("kernel32.dll")] static extern bool AttachConsole(uint pid);
	[DllImport("kernel32.dll")] static extern bool FreeConsole();
	[DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr h, bool add);
	[DllImport("kernel32.dll")] static extern bool GenerateConsoleCtrlEvent(uint ev, uint group);
	public void Dispose()
	{
		// کل درخت پردازش: psiphon-tunnel-core فرزند aether است و اگر زنده بماند قفل پوشهٔ دادهٔ Psiphon را نگه می‌دارد
		try { KillTree(p.Id); } catch { }
		try { if (!p.HasExited) p.Kill(); p.WaitForExit(3000); } catch { }
		// v0.11.2: هندل پردازش و خواندن خروجی هم آزاد می‌شود (قبلاً هر اتصال ۵ تا ۱۶ هندل Process باز جا می‌گذاشت تا GC)
		try { p.CancelOutputRead(); p.CancelErrorRead(); } catch { }
		try { p.Dispose(); } catch { }
		lock (log) try { log.Dispose(); } catch { }
	}
	internal static void KillTree(int pid)
	{
		try { using var k = Process.Start(new ProcessStartInfo("taskkill", $"/PID {pid} /T /F") { UseShellExecute = false, CreateNoWindow = true }); k.WaitForExit(5000); } catch { }
	}
	/// <summary>نام پردازش همهٔ موتورها (v0.11.0: rah-outline هم؛ «ترمیم اینترنت سیستم» و پاک‌سازی قبل از مسابقه آن را هم می‌بندند).</summary>
	internal static readonly string[] EngineNames = { "sing-box", "psiphon-tunnel-core", "aether", "rah-outline", "ciadpi", "xray", "warpscout", "tor", "lyrebird" }; // 0.12.0: xray = BPB WARP; warpscout = MASQUE scan
	/// <summary>تعداد موتورهای در حال اجرا از پوشهٔ engines ما.</summary>
	internal static int CountOurs()
	{
		int k = 0;
		foreach (var n in EngineNames)
			foreach (var x in Process.GetProcessesByName(n))
				try { if (OwnLeftovers.Removable(Whose(x, n))) k++; } catch { } finally { x.Dispose(); }
		return k;
	}
	/// <summary>پردازش‌های جامانده از اجرای قبلی (مثلاً بعد از کرش) که از پوشهٔ engines ما اجرا شده‌اند.</summary>
	internal static int KillStrays(bool keepSingBox = false)
	{
		int k = 0;
		foreach (var n in EngineNames)
		{
			if (keepSingBox && n == "sing-box") continue; // field1 stage-2 race: the blocker TUN stays up
			foreach (var x in Process.GetProcessesByName(n))
				// rah-outline فقط مال راه است: هر نسخهٔ جامانده (حتی از پوشهٔ نصب دیگر) بسته می‌شود؛ بقیه از پوشهٔ engines ما، یا (0.12.0-proxy-conflict)
				// از پوشهٔ engines یک نسخهٔ دیگر RahVPN که برنامه‌اش دیگر باز نیست. موتورهای برنامه‌های دیگر (xray‌ی MLM VPN و…) هرگز.
				try { if (OwnLeftovers.Removable(Whose(x, n))) { x.Kill(); x.WaitForExit(3000); k++; } } catch { } finally { x.Dispose(); }
		}
		return k;
	}
	/// <summary>0.12.0-proxy-conflict: whose engine this process is (OwnLeftovers.Classify with the real file system and process list).</summary>
	static OwnLeftovers.Kind Whose(Process x, string n)
	{
		string exe = null; try { exe = x.MainModule.FileName; } catch { }
		return OwnLeftovers.Classify(exe, n, Paths.Engines, File.Exists, AppLiveIn);
	}
	/// <summary>Is a RahVPN app (any process that is not one of the engines) running from this install root? This process counts.</summary>
	static bool AppLiveIn(string root)
	{
		foreach (var p in Process.GetProcesses())
			try
			{
				if (Array.IndexOf(EngineNames, p.ProcessName) >= 0) continue;
				string f; try { f = p.MainModule.FileName; } catch { continue; }
				if (string.Equals(OwnLeftovers.Dir(f), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return true;
			}
			finally { p.Dispose(); }
		return false;
	}
}

internal static class Paths
{
	internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RahVPN");
	internal static readonly string Logs = Path.Combine(Root, "logs");
	internal static readonly string Engines = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engines");
	internal static string Engine(string n) => Path.Combine(Engines, n);
}

/// <summary>یک روش اتصال Aether روی پورت مخصوص خودش.</summary>
internal sealed class Candidate : IDisposable
{
	internal readonly string Name; internal readonly int Port; internal readonly bool Psiphon, Nat64;
	/// <summary>خروجی غیرایرانی؟ برای اتصال مستقیم بعد از گزارش موتور تعیین می‌شود (NAT64 فعال = خارجی).</summary>
	internal bool Foreign;
	/// <summary>
	/// v0.11.0: روش بدون سرور با موتور rah-outline.exe — اتصال مستقیم (Direct = ByeDPI/ciadpi) و حالت ترکیبی.
	/// شاخه‌ها: «‎-nat64» (خروج از دروازهٔ عمومی NAT64) و «‎-psiphon» (aether --psiphon-only --upstream از داخل همین موتور).
	/// Outline (the method) is removed; the flag keeps the helper's name: Outline = runs on the rah-outline helper
	/// (-mode direct / hybrid / cf only — never -mode outline, no -tls/-dns/-strategy/-ss flags).
	/// </summary>
	internal readonly bool Outline, Direct;
	/// <summary>v0.11.1: شاخهٔ «مستقیمِ واقعی» اتصال مستقیم (بدون NAT64 و Psiphon).</summary>
	internal readonly bool Pure;
	/// <summary>
	/// v0.12.0: «حالت ترکیبی» — یک موتور rah-outline -mode hybrid (Outline=true برای مسیر مشترک موتور): دامنه‌های گوگل از
	/// «مسیر گوگل» (IP تمیز لبهٔ گوگل + شکستن TLS با ByeDPI، بدون سرور) و بقیه با مسابقهٔ هر اتصال بین مستقیم (ByeDPI، بدون NAT64
	/// و Psiphon) و WARP (موتورهای aether روی RoutePlan.HybridWarpPorts). حافظهٔ روش برندهٔ هر سرویس فقط داخل همان پردازش
	/// موتور است؛ قطع اتصال موتور را می‌بندد و حافظه پاک می‌شود.
	/// </summary>
	internal readonly bool Hybrid;
	/// <summary>0.12.0-free-configs: «کانفیگ رایگان» — xray with the picked public config (+ warm backups) on FreeConfig.EnginePort.</summary>
	internal readonly bool Free;
	/// <summary>«کانفیگ رایگان هوشمند» (Mode.SmartAi): the free engine, but the pick is meta&gt;google&gt;secure&gt;verified with
	/// clean-IP scoring and an AI probe + failover rotation (SmartAiPlan); own engine/scan ports (Free races beside it).</summary>
	internal readonly bool SmartAi;
	/// <summary>0.13.0-tor: «Tor» — tor.exe (Expert Bundle) with the chosen bridges, SOCKS on TorPlan.Port.</summary>
	internal readonly bool Tor;
	/// <summary>0.13.0-fenix: «VPN فایرفاکس» — xray: SOCKS on FenixPlan.Port → Mozilla's HTTPS proxy (Fastly) with the proxy pass.</summary>
	internal readonly bool Fenix;
	/// <summary>0.13.0-test5: «Ghostunnel» — خروجی غیرایرانی با واسط: اول یک روش واسط (WARP/Psiphon/کانفیگ رایگان/فنیکس) وصل می‌شود،
	/// بعد API و اتصال Ghostunnel از داخل همان واسط (xray روی GhostPlan.Port).</summary>
	internal readonly bool Ghost;
	/// <summary>Ghostunnel: IPv4 همتا به شکل «x/32» (GhostPlan.PeerExclude) تا بیرون از TUN بماند؛ null = نام دامنه/نامعلوم.</summary>
	internal string GhostPeerExclude;
	/// <summary>Batch 2 (Android parity): Windscribe / Proton VPN — xray with the user's own WireGuard config of this source (WgStore), SOCKS on Wg.Port; null = not this kind.</summary>
	internal readonly WgConfig.Source Wg;
	/// <summary>Batch 2: the connected WireGuard peer's IPv4 as «x/32» (WgConfig.PeerExclude), kept outside the TUN; null = unknown.</summary>
	internal string WgPeerExclude;
	/// <summary>Veilora — xray with the subscription's VLESS+XHTTP+Reality servers (VeilNet), SOCKS on VeilPlan.Port.</summary>
	internal readonly bool Veil;
	/// <summary>VPN Gate: sing-box openvpn-client endpoint with a volunteer relay config, SOCKS on VpnGatePort.</summary>
	internal readonly bool VpnGate;
	internal const int VpnGatePort = 10895;
	/// <summary>Veilora IPv4 server hosts as «x/32» (VeilPlan.PeerExcludes), kept outside the TUN; null = host names only.</summary>
	internal string[] VeilPeerExcludes;
	/// <summary>واسط روش زنجیره‌ای (Ghostunnel)؛ با برنده می‌ماند و با آن بسته می‌شود.</summary>
	Candidate chainUp;
	/// <summary>Batch 3: when this engine was last restarted in place for a renewed Fenix pass (UTC); null = never. Read by ChainNote for the E301 log.</summary>
	internal DateTime? EngineSwapAt;
	/// <summary>
	/// Batch 3 (field 284043c: Ghostunnel Auto via fenix / psiphon, one E301 with ~8 s outage that healed by itself): the E301 log line now says
	/// which intermediate carries the Ghostunnel tunnel, whether its engine is alive and whether it was just restarted for a new Fenix pass —
	/// so the next field log shows whether the intermediate caused the stall. "" when there is no intermediate (REALITY-direct, other methods).
	/// </summary>
	internal string ChainNote
	{
		get
		{
			var up = chainUp; if (up == null) return "";
			var swap = up.EngineSwapAt;
			return GhostPlan.ChainNote(up.Name, up.proc != null && !up.proc.Exited, swap.HasValue ? (DateTime.UtcNow - swap.Value).TotalSeconds : (double?)null);
		}
	}
	/// <summary>
	/// 0.12.0-free-route (owner's request 2026-12-22): «کانفیگ رایگان» as a manual exit like Psiphon / NAT64 — the xray (picked free config) this
	/// method needs first: WARP through it (aether --upstream), the hybrid «مستقیم» part from it, or the Direct exit through it
	/// (xray dialing through rah-outline's bypass). null = none.
	/// </summary>
	internal Candidate FreeUp;
	/// <summary>Ghostunnel xray this method needs first (WARP through Ghostunnel / hybrid «مستقیم» from Ghostunnel); null = none.</summary>
	internal Candidate GhostUp;
	/// <summary>Direct branch whose exit is Ghostunnel (xray on Port dialing through rah-outline on HelperPort).</summary>
	internal readonly bool GhostBranch;
	/// <summary>Fixed SOCKS uplink for a Ghostunnel xray (branch helper); 0 = race the usual uplinks.</summary>
	readonly int ghostUplinkPort;
	/// <summary>0.12.0-free-route: Direct branch whose exit is a free config (xray on Port dialing through rah-outline on HelperPort).</summary>
	internal readonly bool FreeBranch;
	/// <summary>0.12.0-free-route: SOCKS port the free servers are dialed through (FreeConfig.EngineConfig dialVia), 0 = the user's internet.</summary>
	readonly int freeDialVia;
	/// <summary>0.12.0-free-route: the system traffic goes into rah-outline itself (its connection counter proves it), not into aether / xray behind it.</summary>
	internal bool EngineDirect => Outline && !Psiphon && !FreeBranch && !GhostBranch;
	/// <summary>0.12.0-free-configs: the race log (set by RaceAsync) for the pick's stage lines.</summary>
	internal static IProgress<string> FreeLog;
	/// <summary>v0.12.0: پورت SOCKS «مسیر گوگل» موتور ترکیبی (sing-box دامنه‌های گوگل را به آن می‌فرستد).</summary>
	internal readonly int GooglePort;
	/// <summary>v0.12.0: موتورهای WARP حالت ترکیبی (از لحظهٔ اتصال باز و گرم).</summary>
	readonly Candidate[] warps;
	/// <summary>v0.11.1: بالادست بخش «اتصال مستقیم» حالت ترکیبی (NAT64 یا Psiphon به انتخاب کاربر)؛ null = مستقیم واقعی.</summary>
	readonly Candidate upstream;
	/// <summary>v0.11.2: نام سهم «مستقیم» حالت ترکیبی (NAT64/Psiphon «مستقیم» نامیده نمی‌شوند).</summary>
	internal string DirectLabel => RoutePlan.HybridDirectLabel(upstream?.Name);
	/// <summary>v0.11.1: WARP از داخل Psiphon (aether --psiphon-reverse): خروجی باید warp=on باشد.</summary>
	internal readonly bool Reverse;
	internal const int HybridPort = 10860, HybridGooglePort = 10862;
	/// <summary>v0.12.0: آخرین وضعیت مسیرهای موتور ترکیبی (direct/warp/google و حافظه) برای لاگ.</summary>
	internal volatile OutlineStats HybridStats;
	/// <summary>پورت SOCKS موتور rah-outline (در شاخهٔ NAT64 همان Port؛ در شاخهٔ Psiphon پورت بالادست aether).</summary>
	internal readonly int HelperPort;
	/// <summary>عنوان روش در لاگ/رابط («اتصال مستقیم» / «ByeDPI» / «حالت ترکیبی»).</summary>
	/// 0.11.6 fix (مورد ۶): ByeDPI با خروج از NAT64/Psiphon «اتصال مستقیم» نامیده نمی‌شود (قبلاً «اتصال مستقیم + NAT64» با خروجی خارجی).
	internal string MethodTitle => Hybrid ? "حالت ترکیبی" : Pure ? "اتصال مستقیم" : "ByeDPI";
	/// <summary>اتصال مستقیم: NAT64 واقعاً فعال شد (IP مقصد = دروازهٔ خارجی) و نام دروازه.</summary>
	internal volatile bool Nat64Active; internal volatile string Gateway;
	/// <summary>یادداشتی که مسابقه بعد از وصل شدن در لاگ می‌آورد (مثلاً E111/E112 برای اتصال مستقیم).</summary>
	internal volatile string Notice;
	/// <summary>نام فایل لاگ موتور این روش (بدون .log).</summary>
	internal string LogName => Outline && !Psiphon ? Name : "aether-" + Name;
	/// <summary>axis6 E120: this candidate's aether actually spawned in this race (its log is this race's, not a stale file).</summary>
	internal volatile bool Spawned;
	/// <summary>axis6 E120: engines whose aether log can carry E119-E122 — Hybrid's WARP sub-engines, else an aether candidate itself.</summary>
	internal Candidate[] WarpDiagTargets => warps ?? (rawArgs != null && !Outline ? new[] { this } : new Candidate[0]);
	string args; readonly string helperArgs; int delay;
	/// <summary>0.12.0-test: engine binary of this method (aether.exe, or xray.exe when it runs on BPB-Warp-Scanner endpoints).</summary>
	string exe = "aether.exe";
	/// <summary>0.12.0-test: this WireGuard method connects with BPB-Warp-Scanner results (BpbPlan.Eligible) while a scan/cache exists.</summary>
	internal readonly bool BpbEligible; internal volatile bool OnBpb;
	/// <summary>0.12.0-test: BPB result of this race (cache or scan), set by RaceAsync before the candidates start.</summary>
	internal static Task<BpbWarpScan.Outcome> Bpb;
	/// <summary>0.12.0-scan-window: the first BPB endpoints of this race — an early hand-over inside the scan window, else the whole scan.</summary>
	internal static Task<BpbWarpScan.Outcome> BpbFirst;
	/// <summary>0.12.0-test: NAT64 gateway of a WireGuard-over-NAT64 method that connects on BPB endpoints (BpbPlan.Nat64Cc), else null.</summary>
	internal readonly string BpbNat64Cc;
	/// <summary>0.12.0-test: BPB results of WireGuard over NAT64 for this race (per gateway; cache or scan), set by RaceAsync.</summary>
	internal static Task<BpbWarpScan.Nat64Outcome> BpbNat64;
	/// <summary>0.12.0-test: warpscout key of this method's MASQUE-over-HTTP/2 hop (WarpscoutPlan.Key; null = none) and whether it runs on a warpscout endpoint.</summary>
	internal readonly string WsKey; internal volatile bool OnWs;
	/// <summary>0.12.0-test: warpscout result of this race (cache or scan), set by RaceAsync before the candidates start.</summary>
	internal static Task<WarpscoutScan.Outcome> Ws;
	/// <summary>0.12.0-throttle: this race's scan gate (ScanGate) and the per-key results of warpscout / BPB NAT64 as soon as each is known.</summary>
	internal static ScanGate Gate; internal static ScanBoard<WarpscoutScan.KeyResult> WsBoard; internal static ScanBoard<BpbWarpScan.Outcome> Nat64Board;
	/// <summary>0.12.0-throttle: the race clock (seconds since «اتصال»), set by RaceAsync.</summary>
	internal static Stopwatch RaceClock;
	/// <summary>0.12.0-throttle: when this method's scan wait ended on the race clock (null = still waiting for its scan).</summary>
	internal double? ScanReadyAt;
	/// <summary>0.12.0-throttle: a delayed fallback's primaries (its clock starts when their scans are done), the cap of that wait, and whether it started.</summary>
	internal List<Candidate> Primaries; internal double FallbackCapSec = 60; internal volatile bool FallbackStarted;
	/// <summary>0.12.0-test: the constructor's arg builder (bind port, scan mode, configs), kept for args decided later (warpscout).</summary>
	readonly Func<string, string> build;
	/// <summary>v0.11.2: همان args بدون --psiphon-region (فقط WARP از داخل Psiphon با کشور انتخابی)؛ null = کشوری انتخاب نشده.</summary>
	readonly string argsAuto; volatile bool regionDropped;
	/// <summary>0.11.5-test: آرگومان‌ها بدون نشانی اسکن‌شده (جایگزین اگر با آن نشانی وصل نشد) و متن نشانی برای لاگ.</summary>
	string argsNoPeer; volatile bool peerDropped; internal string PeerNote; readonly string rawArgs;
	/// <summary>0.12.0-scan-window: the endpoints xray (BPB) dials for this method (its config file, not its args); null = none.</summary>
	string[] bpbEps;
	/// <summary>0.12.0-scan-window: NAT64 gateway /96 of a «(hybrid-)wg-nat64-cc» / «masque-nat64-cc» method, else null.</summary>
	internal static string Nat64PrefixOf(string name)
	{
		var m = System.Text.RegularExpressions.Regex.Match(name ?? "", @"^(?:hybrid-)?(?:wg|masque)-nat64-([a-z0-9]+)$");
		return m.Success ? RoutePlan.Nat64Prefixes.FirstOrDefault(g => g.Cc == m.Groups[1].Value).Prefix : null;
	}
	/// <summary>
	/// 0.12.0-scan-window (field log 2026-12-21, wg-nat64-fi: in-method test OK, TUN 0/3 + no DNS): IPv6 endpoints this method's engines
	/// dial (this one, hybrid's WARP engines, its upstream) as /128 route_exclude_address, so they never enter the TUN they carry.
	/// </summary>
	internal string[] V6Bypass()
	{
		var all = new List<string[]>();
		foreach (var x in new[] { this }.Concat(warps ?? new Candidate[0]).Concat(upstream != null ? new[] { upstream } : new Candidate[0]))
		{
			string a; string[] eps; lock (x.pl) { a = x.args; eps = x.bpbEps; }
			all.Add(SingBoxConfig.EngineV6Bypass(a, eps, Nat64PrefixOf(x.Name)));
		}
		return SingBoxConfig.MergeExcludes(all.ToArray()) ?? new string[0];
	}
	/// <summary>
	/// 0.13.0-tunfix (CI 52520540992: «wg» on BPB xray 0/6 through every TUN, engine-kill recovery 57 s): the public IPv4 endpoints this
	/// method's engines dial (xray's BPB WireGuard endpoints, aether «--peer / --wiw-outer / --mim-outer» literals; this one, hybrid's WARP
	/// engines, its upstream) as /32 route_exclude_address, so WireGuard's UDP never enters the TUN it carries (SingBoxConfig.EngineV4Bypass).
	/// </summary>
	internal string[] V4Bypass()
	{
		var all = new List<string[]>();
		foreach (var x in new[] { this }.Concat(warps ?? new Candidate[0]).Concat(upstream != null ? new[] { upstream } : new Candidate[0]))
		{
			string a; string[] eps; lock (x.pl) { a = x.args; eps = x.bpbEps; }
			all.Add(SingBoxConfig.EngineV4Bypass(a, eps));
		}
		return SingBoxConfig.MergeExcludes(all.ToArray()) ?? new string[0];
	}
	/// <summary>0.11.9: کلید scan-cache.txt و نشانی اسکن‌شده‌ای که موتور با آن اجرا شد (null اگر نشانی نگرفت یا به اسکن خودش برگشت).</summary>
	internal string ScanKey; ScanPlan.Ep scanEp; internal ScanPlan.Ep ScanPeer => peerDropped ? null : scanEp;
	/// <summary>0.11.5-test: (نام، آرگومان پیش از نشانی) موتورهای aether این روش برای ScanPlan.Needed (ترکیبی: موتورهای WARP و بالادست).</summary>
	internal IEnumerable<(string Name, string Args)> ScanItems =>
		(rawArgs != null ? new[] { (Name, rawArgs) } : new (string, string)[0])
			.Concat((warps ?? new Candidate[0]).SelectMany(w => w.ScanItems))
			.Concat(upstream?.ScanItems ?? Enumerable.Empty<(string, string)>());
	/// <summary>v0.11.2: موتور جایگزینِ تأخیری (مثل WireGuard روی NAT64 برای MASQUE روی NAT64): متن لاگ هنگام شروع.</summary>
	internal string FallbackNote; internal int Delay => delay;
	/// <summary>0.11.6: تأخیر شروع از StartPlan (موج‌های مسابقهٔ خودکار)؛ تأخیر خود روش کمتر نمی‌شود.</summary>
	internal void StartAfter(int sec) { if (sec > delay) { delay = sec; Stage = $"در صف شروع (ثانیهٔ {sec})"; } }
	Proc proc, helper; volatile bool disposed; readonly object pl = new object();
	// field1 stability: Fenix pass renewal is candidate-owned — the race token is cancelled at the pick, which used
	// to kill the renewal loop, so the pass expired 15-20 min into a live tunnel. Own CTS, cancelled only on Dispose.
	CancellationTokenSource fenixCts; volatile bool fenixRenewing;
	internal DateTimeOffset? FenixPassExp;
	/// <summary>Credentials already expired (Fenix pass past exp, here or in the chain intermediate): restarting the same config cannot heal.</summary>
	internal bool CredsExpired => (Fenix && FenixPassExp.HasValue && FenixPassExp.Value <= DateTimeOffset.UtcNow) || (chainUp?.CredsExpired ?? false);
	internal Trace Trace; internal string Why; internal volatile string Stage;
	internal TimeSpan Took;
	/// <summary>0.11.7: download probe of the race phase 2 (KB/s; 0 = not measured) for the slow-speed report E315.</summary>
	internal double RaceKBps;
	/// <summary>0.11.5: آزمون‌های trace از داخل SOCKS همین روش در مسابقه (تعداد و آخرین نتیجه با ثانیه) برای لاگ E102.</summary>
	internal volatile int Probes, ProbeStarts; internal volatile string LastProbe; internal double LoopAt = -1;
	readonly Stopwatch life = Stopwatch.StartNew(); internal double Age => life.Elapsed.TotalSeconds;
	/// <summary>نام روش (لاگ TunGate «✓ {c}» قبلاً «Rah.Candidate» چاپ می‌کرد).</summary>
	public override string ToString() => Name;
	internal async Task<Trace> ProbeTraceAsync(int port, int timeoutMs, CancellationToken ct)
	{
		ProbeStarts++;
		var (t, why) = await Trace.ProbeAsync(port, timeoutMs, ct);
		Probes++;
		LastProbe = $"t={life.Elapsed.TotalSeconds:0.0}s " + (t != null ? $"ok loc={t.Loc} warp={t.Warp}" : why);
		return t;
	}

	/// <summary>
	/// v0.11.0: سازندهٔ روش بدون سرور. name = direct-pure | direct-nat64 | direct-psiphon | direct-free | direct-ghost | hybrid-up-nat64.
	/// engineArgs: گزینهٔ راهبرد موتور (‎-direct-strategy)؛ psiphonArgs: --psiphon-bin/--psiphon-region برای aether.
	/// </summary>
	Candidate(string name, int port, int helperPort, bool v6, string engineArgs, string psiphonArgs)
	{
		Name = name; Port = port; HelperPort = helperPort;
		Outline = true; Direct = true; // every remaining branch of this ctor is Direct/ByeDPI (incl. hybrid-up-nat64)
		Psiphon = name.EndsWith("-psiphon"); Pure = name.EndsWith("-pure"); FreeBranch = name.EndsWith("-free"); GhostBranch = name.EndsWith("-ghost"); Nat64 = !Psiphon && !Pure && !FreeBranch && !GhostBranch;
		Foreign = !Pure; // مستقیمِ واقعی خروجی ایران (IP خود کاربر) دارد؛ رفع فیلتر است، نه تحریم
		string od = Path.Combine(Paths.Root, "id", name);
		Directory.CreateDirectory(od);
		// شاخهٔ NAT64: فقط از دروازه (بدون دروازه = شکست). شاخهٔ Psiphon: با IPv6 از دروازه اگر جواب داد، وگرنه مستقیم.
		// 0.12.0-free-route: the free-config branch only needs the bypass (its exit is the free server), no NAT64
		string n64 = v6 && !Pure && !FreeBranch ? $" -nat64 {Methods.Nat64Arg}" + (Nat64 ? " -nat64-fallback-direct=false" : "") : "";
		helperArgs = $"-mode direct -listen 127.0.0.1:{helperPort}{n64} -cache \"{od}\\strategy\" -find-timeout {Level.FindSec}s {engineArgs}"
			+ $" -ciadpi \"{Paths.Engine("ciadpi.exe")}\""
			// 0.12.0-cf: the truly serverless Direct (no NAT64, no Psiphon) has the Cloudflare route (CF-hosted sites → clean Cloudflare edge IP +
			// ByeDPI, Direct on failure); its clean IPs per network, like hybrid. The NAT64 / Psiphon branches are not Direct and get no -cf-cache.
			+ (Pure ? $" -cf-cache \"{od}\\cf-{BpbWarpScan.NetKey(NetWatch.UplinkId)}.txt\"" : "");
		if (FreeBranch) FreeUp = new Candidate(true, name + "-xray", port, helperPort);
		if (GhostBranch) GhostUp = new Candidate(name + "-xray", port, helperPort);
		if (Psiphon)
			args = $"--psiphon-only {psiphonArgs}{PsiphonTune(od)} --upstream socks5://127.0.0.1:{helperPort} --psiphon-dir \"{od}\\psiphon\" --bind 127.0.0.1:{port}"
				+ $" --scan turbo -4 --quick-reconnect --config \"{od}\\aether.toml\" --masque-config \"{od}\\aether-masque.toml\"";
	}

	/// <summary>v0.12.0: سازندهٔ حالت ترکیبی.</summary>
	Candidate(bool hybrid, bool v6, bool hasPs)
	{
		Name = "hybrid"; Port = HelperPort = HybridPort; GooglePort = HybridGooglePort;
		Outline = true; Hybrid = hybrid; Direct = false; Psiphon = false; Nat64 = false;
		Foreign = false; // مستقیم از IP خود کاربر و WARP با IP هم‌منطقه؛ رفع فیلتر است، نه تحریم
		string od = Path.Combine(Paths.Root, "id", Name);
		Directory.CreateDirectory(od);
		// v0.11.1: موتورهای WARP و بالادست «مستقیم» از تنظیمات (مثل اندروید 2ad889b)؛ قبلاً همیشه hybrid-wg + hybrid-masque
		bool hasFree = File.Exists(Paths.Engine("xray.exe"));
		warps = RoutePlan.HybridWarps(Methods.Route("hybrid.warp"), Methods.Region("hybrid.warpRegion"), v6, hasPs, hasFree).Select(Aether).ToArray();
		var up = RoutePlan.HybridUpstream(Methods.Route("hybrid.direct"), Methods.Region("hybrid.directRegion"), hasPs);
		// 0.12.0-free-route: «مستقیم» part from a free config — xray itself is the upstream; with WARP also through a free config, the same
		// xray serves both (one pick: two at once would share the scan ports)
		int upPort = 0;
		var warpFree = warps.FirstOrDefault(w => w.FreeUp != null)?.FreeUp;
		var warpGhost = warps.FirstOrDefault(w => w.GhostUp != null)?.GhostUp;
		if (up != null && up.FreePort > 0)
		{
			if (!hasFree) up = null;
			else if (warpFree != null) { upPort = warpFree.Port; up = null; freeShared = true; }
		}
		if (up != null && up.GhostPort > 0 && warpGhost != null) { upPort = warpGhost.Port; up = null; ghostShared = true; }
		if (up != null)
			upstream = up.Name.EndsWith("-nat64")
				? new Candidate(up.Name, up.Port, up.Port, v6, up.Args, "")
				: up.FreePort > 0 ? new Candidate(true, up.Name, up.Port)
				: up.GhostPort > 0 ? new Candidate(up.Name, up.Port, 0)
				: Aether(up);
		if (upstream != null) upPort = upstream.Port;
		// بدون -nat64 و بدون Psiphon: مستقیمِ واقعی. حافظهٔ روش هر سرویس فایل ندارد (فقط داخل پردازش)؛ -cache فقط برای IPهای تمیز
		// گوگل (اسکن بعدی از همان‌ها شروع می‌کند) و حافظهٔ راهبرد ByeDPI برای هر IP است.
		helperArgs = $"-mode hybrid -listen 127.0.0.1:{HybridPort} -google-listen 127.0.0.1:{HybridGooglePort} -warp "
			+ string.Join(",", warps.Select(w => "127.0.0.1:" + w.Port))
			+ $" -cache \"{od}\\strategy\" -find-timeout {(Level.TotalSec == 0 ? 90 : Level.FindSec)}s -warm-timeout {Level.WarmSec}s -google-keep {Level.GoogleKeep} -google-conc {Level.GoogleConc} -google-samples {Level.GoogleSamples} -direct-strategy auto -ciadpi \"{Paths.Engine("ciadpi.exe")}\""
			+ (upPort > 0 ? $" -direct-upstream 127.0.0.1:{upPort}" : "")
			// 0.12.0-test: Cloudflare route (CF-hosted sites → clean Cloudflare edge IP + ByeDPI, WARP on failure); its clean IPs per network
			+ $" -cf-cache \"{od}\\cf-{BpbWarpScan.NetKey(NetWatch.UplinkId)}.txt\"";
	}

	/// <summary>0.12.0-free-configs: «کانفیگ رایگان» (one xray; its config is written by RunFreeAsync after the pick).</summary>
	Candidate(bool free, string name = "free", int port = FreeConfig.EnginePort, int dialVia = 0, bool smartAi = false)
	{
		Name = name; Port = port; Free = free; SmartAi = smartAi; exe = "xray.exe"; freeDialVia = dialVia;
		Foreign = true; // the pick accepts only a verified non-Iranian exit (FreeConfig.ExitOk)
		Directory.CreateDirectory(FreeDir);
	}
	/// <summary>«کانفیگ رایگان هوشمند» candidate (name smartai, SmartAiPlan.Port).</summary>
	static Candidate SmartAiCandidate() => new Candidate(true, "smartai", SmartAiPlan.Port, 0, smartAi: true);
	/// <summary>Ghostunnel xray on a chosen SOCKS port; uplinkPort &gt; 0 = fixed uplink (Direct branch helper), 0 = race uplinks.</summary>
	Candidate(string name, int port, int uplinkPort)
	{
		Name = name; Port = port; Ghost = true; exe = "xray.exe"; Foreign = true; ghostUplinkPort = uplinkPort;
	}
	/// <summary>0.13.0: Tor / «VPN فایرفاکس» (one engine each; its config is written by RunTorAsync / RunFenixAsync).</summary>
	Candidate(Mode kind)
	{
		Foreign = true; // Tor never exits in Iran (ExcludeExitNodes {ir}); Mozilla's servers are abroad — both checked by the trace
		if (kind == Mode.Tor) { Tor = true; Name = "tor"; Port = TorPlan.Port; exe = Path.Combine("tor", "tor.exe"); }
		else if (kind == Mode.Ghostunnel) { Ghost = true; Name = "ghost"; Port = GhostPlan.Port; exe = "xray.exe"; }
		else if (kind == Mode.Veilora) { Veil = true; Name = "veilora"; Port = VeilPlan.Port; exe = "xray.exe"; }
		else if (kind == Mode.VpnGate) { VpnGate = true; Name = "vpngate"; Port = VpnGatePort; exe = "sing-box.exe"; }
		else if (WgConfig.Source.For(kind) is WgConfig.Source ws) { Wg = ws; Name = ws.Id; Port = ws.Port; exe = "xray.exe"; } // batch 2: Windscribe / Proton
		else { Fenix = true; Name = "fenix"; Port = FenixPlan.Port; exe = "xray.exe"; }
	}
	/// <summary>«مرورگرها»: locked country of this browser profile ("" = the method's own auto pick, null = not a
	/// browser engine: read the saved setting as before). Never writes the saved setting.</summary>
	internal string CountryOverride;
	/// <summary>«مرورگرها»: Tor control port / Ghost uplink port base of this profile (0 = the main connection's).</summary>
	internal int ControlPortOverride, UplinkPortBase;
	string TorDir => Path.Combine(Paths.Root, "id", Name);

	/// <summary>Owner 2027-01-01: Tor new identity / exit country change DURING connection, like the
	/// official client: SETCONF ExitNodes + SIGNAL NEWNYM on the running tor's control port.
	/// False when tor is not running (setting then applies from the next connect via torrc).</summary>
	internal static async Task<bool> TorLiveApplyAsync(string exitCountry)
	{
		try
		{
			var (ctl, _) = await TorControl.OpenAsync(TorPlan.ControlPort,
				TorPlan.CookieFile(Path.Combine(Paths.Root, "id", "tor", "data")), 3000,
				System.Threading.CancellationToken.None).ConfigureAwait(false);
			if (ctl == null) return false;
			using (ctl)
				return await ctl.SignalAsync(TorPlan.SetExitLine(exitCountry), System.Threading.CancellationToken.None).ConfigureAwait(false)
					&& await ctl.NewnymAsync(System.Threading.CancellationToken.None).ConfigureAwait(false);
		}
		catch { return false; }
	}

	/// <summary>0.13.0: Tor / Fenix / Windscribe / Proton on a chosen SOCKS port with a chosen name (browser
	/// profile engine: own port, own config/log files, own Tor data directory — never the main connection's).</summary>
	Candidate(Mode kind, int port, string name)
	{
		Foreign = true;
		if (kind == Mode.Tor) { Tor = true; Name = name; Port = port; exe = Path.Combine("tor", "tor.exe"); }
		else if (kind == Mode.VpnGate) { VpnGate = true; Name = name; Port = port; exe = "sing-box.exe"; }
		else if (kind == Mode.Veilora) { Veil = true; Name = name; Port = port; exe = "xray.exe"; }
		else if (WgConfig.Source.For(kind) is WgConfig.Source ws) { Wg = ws; Name = name; Port = port; exe = "xray.exe"; }
		else { Fenix = true; Name = name; Port = port; exe = "xray.exe"; }
	}

	/// <summary>«مرورگرها» (owner item 3): one standalone engine for one browser profile — its locked method on its
	/// own loopback SOCKS port, independent of the system TUN and of the main connection. Null = unknown method.
	/// The caller verifies the exit through this port (BrowserPlan.JudgeOpen) before any browser exists.</summary>
	internal static Candidate ForBrowser(BrowserProfile profile, int port)
	{
		if (profile == null || !BrowserPlan.PortUsable(port)) return null;
		string n = "browser-" + profile.Id;
		Candidate c;
		switch (profile.Method)
		{
			case "warp": c = new Candidate(n + "-wg", "--wg", port, 0); break;
			case "masque": c = new Candidate(n + "-masque", "--masque --h2", port, 0); break;
			case "psiphon":
				string ps = Paths.Engine("psiphon-tunnel-core.exe");
				c = new Candidate(n + "-psiphon", "--psiphon-only --psiphon-bin \"" + ps + "\""
					+ (profile.Country.Length == 2 ? " --psiphon-region " + profile.Country : ""), port, 0);
				break;
			case "tor": c = new Candidate(Mode.Tor, port, n + "-tor") { ControlPortOverride = port + 1 }; break;
			case "fenix": c = new Candidate(Mode.Fenix, port, n + "-fenix"); break;
			case "ghost": c = new Candidate(n + "-ghost", port, 0) { UplinkPortBase = port + 10 }; break;
			case "windscribe": c = new Candidate(Mode.Windscribe, port, n + "-windscribe"); break;
			case "proton": c = new Candidate(Mode.Proton, port, n + "-proton"); break;
			case "free": c = new Candidate(true, n + "-free", port); break;
			case "smartai": c = new Candidate(true, n + "-smartai", port, 0, smartAi: true); break;
			case "vpngate": c = new Candidate(Mode.VpnGate, port, n + "-vpngate"); break;
			case "veilora": c = new Candidate(Mode.Veilora, port, n + "-veilora"); break;
			case "tunnelbear": c = new Candidate(Mode.TunnelBear, port, n + "-tunnelbear"); break; // «کانفیگ رایگان هوشمند» identity
			default: return null;
		}
		c.CountryOverride = profile.Country ?? "";
		return c;
	}

	/// <summary>
	/// 0.13.0-tor: torrc (TorPlan) → tor.exe → «Bootstrapped N%» lines as the stage → the usual trace through its SOCKS (exit not Iran).
	/// </summary>
	async Task<bool> RunTorAsync(CancellationToken ct)
	{
		var sw = Stopwatch.StartNew();
		try
		{
			// 0.13.0-test2: tor runs with WorkingDirectory = engines\tor (Proc: the exe's folder), so the torrc names lyrebird by the relative,
			// unquoted TorPlan.PtExec — the old quoted absolute path never launched (bootstrap stuck at 0%)
			string torExe = Paths.Engine(Path.Combine("tor", "tor.exe"));
			if (!File.Exists(torExe) || !File.Exists(Path.Combine(Path.GetDirectoryName(torExe), TorPlan.PtExec))) { Why = $"[{Err.TorMissing}] tor.exe / lyrebird.exe پیدا نشد (آنتی‌ویروس؟)"; return false; }
			var bridges = TorPlan.Bridges(Methods.TorTransport, Methods.TorBridges);
			if (bridges.Count == 0) { Why = $"[{Err.TorNoBridge}] «پل دستی» انتخاب شده ولی هیچ پل معتبری وارد نشده"; return false; }
			Directory.CreateDirectory(TorDir); var data = Path.Combine(TorDir, "data"); Directory.CreateDirectory(data);
			string geo = Paths.Engine(Path.Combine("tor", "data")); if (!File.Exists(Path.Combine(geo, "geoip"))) geo = null;
			var rc = Path.Combine(TorDir, "torrc");
			lock (pl) { args = $"-f \"{rc}\""; }
			PeerNote = Methods.Find(TorPlan.Transports, Methods.TorTransport).Title + $" • {bridges.Count} پل";
			FreeLog?.Report("Tor: " + PeerNote + " • tor 0.4.9.18 (Expert Bundle 16.0.4)");
			Stage = "Tor: راه‌اندازی پل";
			string logf = Path.Combine(Paths.Logs, "aether-" + Name + ".log"); int last = -1;
			// Tor stability: attempts of a rotating 3-bridge interleaved window (TorPlan.AttemptBridges) under the
			// SAME overall 175 s deadline. A stalled attempt (TorPlan.StallDue) or 4 trace failures is killed, its
			// guard state deleted (consensus cache kept: AvoidDiskWrites 0) and the next window starts.
			for (int attempt = 0; sw.Elapsed.TotalSeconds < TorPlan.DeadlineSec; attempt++)
			{
				var window = TorPlan.AttemptBridges(bridges, attempt);
				File.WriteAllText(rc, TorPlan.Torrc(window, data, geo, Port,
					ControlPortOverride > 0 ? ControlPortOverride : TorPlan.ControlPort, Methods.TorExit), new UTF8Encoding(false));
				if (attempt > 0) Stage = $"Tor: تلاش {attempt + 1} با دستهٔ پل بعدی";
				if (!Spawn(ct)) return false;
				var attemptSw = Stopwatch.StartNew(); double lastProgressAt = 0;
				int attemptLast = -1, irHits = 0, traceFails = 0; bool rotate = false;
				while (sw.Elapsed.TotalSeconds < TorPlan.DeadlineSec)
				{
					await Task.Delay(1000, ct);
					if (proc == null) return false;
					if (proc.Exited) { Why = $"[{Err.EngineExited}] tor بسته شد (لاگ aether-{Name}.log)"; return false; }
					int pct = -1; string ptErr = null;
					try { using var fs = new FileStream(logf, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var rd = new StreamReader(fs); string ln; while ((ln = rd.ReadLine()) != null) { int b = TorPlan.Bootstrap(ln); if (b >= 0) pct = b; if (ptErr == null && TorPlan.PtFailed(ln)) ptErr = ln; } } catch { }
					if (ptErr != null) { Why = $"[{Err.TorBootstrap}] پل Tor (lyrebird) اجرا نشد — آنتی‌ویروس؟ (لاگ aether-{Name}.log)"; FreeLog?.Report("Tor: " + ptErr.Trim()); return false; }
					if (pct > attemptLast) { attemptLast = pct; lastProgressAt = attemptSw.Elapsed.TotalSeconds; }
					if (pct != last && pct >= 0) { last = pct; Stage = $"Tor: بوت {pct}٪"; }
					if (pct < 100)
					{
						if (TorPlan.StallDue(attemptSw.Elapsed.TotalSeconds, attemptSw.Elapsed.TotalSeconds - lastProgressAt, Math.Max(0, pct), sw.Elapsed.TotalSeconds)) { rotate = true; break; }
						continue;
					}
					if (torCtl == null || !torCtl.Live) // a restarted tor has a new cookie: reconnect
					{
						// 0.13.0-test3: stream counter for the post-TUN data check (TunPath.Tor); without it only a T1 exit passes that check
						var (ctl, cwhy) = await TorControl.OpenAsync(
							ControlPortOverride > 0 ? ControlPortOverride : TorPlan.ControlPort, TorPlan.CookieFile(data), 3000, ct);
						lock (pl) { if (disposed) { ctl?.Dispose(); return false; } torCtl?.Dispose(); torCtl = ctl; }
						FreeLog?.Report(ctl != null ? "Tor: درگاه کنترل وصل شد (شمارش جریان‌ها برای آزمون عبور ترافیک)" : "⚠ Tor: درگاه کنترل وصل نشد (" + cwhy + ") — آزمون عبور ترافیک فقط خروجی T1 را می‌پذیرد");
					}
					var t = await ProbeTraceAsync(Port, 15000, ct);
					if (t == null)
					{
						// Tor stability: 2 trace fails = NEWNYM + CLEARDNSCACHE, 4 = next bridge window
						var act = TorPlan.TraceFailAction(++traceFails);
						if (act == TorPlan.TraceAction.Newnym)
						{
							FreeLog?.Report("Tor: آزمون خروجی جواب نداد؛ مدار تازه درخواست شد (NEWNYM)…");
							if (torCtl == null || !await torCtl.NewnymAsync(ct)) FreeLog?.Report("⚠ Tor: درخواست مدار تازه (NEWNYM) فرستاده نشد (درگاه کنترل وصل نیست)");
						}
						else if (act == TorPlan.TraceAction.Rotate) { rotate = true; break; }
						continue;
					}
					if (t.Loc == "IR") { if (++irHits >= 3) { Why = $"[{Err.ExitIran}] خروجی Tor ایران بود"; return false; } continue; }
					Trace = t; Took = sw.Elapsed; return true;
				}
				if (!rotate || TorPlan.DeadlineSec - sw.Elapsed.TotalSeconds <= TorPlan.StallDeadlineGuardSec) break;
				FreeLog?.Report(TorPlan.RotateLog(last, attempt));
				Stage = "Tor: چرخش به دستهٔ پل بعدی…";
				Proc oldTor; TorControl oldCtl;
				lock (pl) { oldTor = proc; proc = null; oldCtl = torCtl; torCtl = null; }
				oldCtl?.Dispose(); oldTor?.Dispose(); // kill the stalled attempt (whole tree) before the next window
				KeepLog("aether-" + Name);
				foreach (var f in TorPlan.GuardStateFiles) try { File.Delete(Path.Combine(data, f)); } catch { } // guard state only; consensus cache stays
				if (disposed || ct.IsCancellationRequested) return false;
				last = -1;
			}
			Why = $"[{Err.TorBootstrap}] Tor در مهلت به ۱۰۰٪ نرسید (آخرین: {Math.Max(0, last)}٪) — پل دیگری امتحان کنید";
		}
		catch (OperationCanceledException) { }
		return false;
	}

	/// <summary>
	/// Tor stability, soft E301 recovery: the tunnel stopped carrying data but tor is alive — ask for fresh
	/// circuits (NEWNYM + CLEARDNSCACHE on the control port) and probe the SOCKS trace again BEFORE any engine
	/// restart. True = data passes again, the restart is skipped. Runs on a pool thread (the recovery caller
	/// is synchronous); never throws.
	/// </summary>
	internal Task<bool> SoftTorRecoverAsync(CancellationToken ct) => Task.Run(async () =>
	{
		try
		{
			if (!Tor || disposed || proc == null || proc.Exited) return false;
			var ctl = torCtl;
			if (ctl == null || !ctl.Live)
			{
				var (c2, cwhy) = await TorControl.OpenAsync(
					ControlPortOverride > 0 ? ControlPortOverride : TorPlan.ControlPort,
					TorPlan.CookieFile(Path.Combine(TorDir, "data")), 3000, ct).ConfigureAwait(false);
				lock (pl) { if (disposed) { c2?.Dispose(); return false; } torCtl?.Dispose(); torCtl = c2; }
				ctl = c2;
				if (ctl == null) { FreeLog?.Report("⚠ Tor: ترمیم نرم نشد؛ درگاه کنترل وصل نیست (" + cwhy + ")"); return false; }
			}
			FreeLog?.Report(TorPlan.SoftLog);
			if (!await ctl.NewnymAsync(ct).ConfigureAwait(false)) return false;
			for (int i = 0; i < 3 && !disposed && !ct.IsCancellationRequested; i++)
			{
				await Task.Delay(2000, ct).ConfigureAwait(false);
				var t = await ProbeTraceAsync(Port, 4000, ct).ConfigureAwait(false);
				if (t != null && t.Loc != "IR") { Trace = t; FreeLog?.Report("Tor: مدار تازه جواب داد؛ داده دوباره رد می‌شود ✓"); return true; }
			}
			FreeLog?.Report("Tor: مدار تازه هم جواب نداد؛ موتور دوباره اجرا می‌شود");
			return false;
		}
		catch { return false; }
	}, ct);

	/// <summary>
	/// 0.13.0-fenix: proxy pass from Guardian (FenixNet) → Fastly server (Remote Settings) → xray SOCKS→HTTPS CONNECT with Bearer → trace.
	/// The pass is renewed in the background before it expires (FenixPlan.RenewDue) and xray restarts on the new one; a failed renewal is retried
	/// after FenixPlan.RenewRetryMs (batch 3).
	/// </summary>
	async Task<bool> RunFenixAsync(CancellationToken ct)
	{
		var sw = Stopwatch.StartNew();
		try
		{
			if (!FenixNet.SignedIn) { Why = Err.Note(Err.FenixLogin, FenixPlan.Text(FenixPlan.LoginNeeded) + " — «" + FenixPlan.SignInButton + "» را بزنید"); return false; }
			Stage = "VPN فایرفاکس: دریافت بلیت";
			var (pass, code) = await FenixNet.PassAsync(ct);
			if (pass == null) { Why = Err.Note(code, FenixPlan.Text(code)); return false; }
			Stage = "VPN فایرفاکس: فهرست سرورها";
			var servers = await FenixNet.ServersAsync(ct);
			string fenixPick = CountryOverride == null ? Methods.FenixCountry
				: CountryOverride.Length == 2 ? CountryOverride : FenixPlan.MozillaPick;
			var lat = FenixPlan.NormalizeCountry(fenixPick) == FenixPlan.FastestPick ? await FenixNet.LatenciesAsync(servers, ct) : null;
			var srv = FenixPlan.Pick(servers, fenixPick, lat);
			if (srv != null) FreeLog?.Report("VPN فایرفاکس: کشور " + FenixPlan.CountryTitle(fenixPick, srv.Name) + " → " + srv.Name + " (" + srv.Cc + ")" + (lat != null && lat.TryGetValue(srv.Host, out var ms) ? $"، تأخیر {ms} ms" : ""));
			if (srv == null) { Why = Err.Note(Err.FenixNoServer, FenixPlan.Text(FenixPlan.NoServer)); return false; }
			Directory.CreateDirectory(FenixNet.Dir);
			var cfg = Path.Combine(FenixNet.Dir, "xray-" + Name + ".json");
			File.WriteAllText(cfg, FenixPlan.XrayConfig(srv, pass, Port), new UTF8Encoding(false));
			lock (pl) { args = $"run -c \"{cfg}\""; }
			PeerNote = $"{srv.Name} ({srv.Cc}) {srv.Host}:{srv.Port}";
			Stage = "VPN فایرفاکس: اتصال به " + srv.Name;
			if (!Spawn(ct)) return false;
			double fenixCap = RaceBudget.FinalCapSec(sw.Elapsed.TotalSeconds, 90); // debug5c: slow API stage must not squeeze the final test (Free rule); race deadline still bounds Auto
			while (sw.Elapsed.TotalSeconds < fenixCap)
			{
				await Task.Delay(700, ct);
				if (proc.Exited) { Why = $"[{Err.EngineExited}] xray (VPN فایرفاکس) بسته شد (لاگ aether-{Name}.log)"; return false; }
				var t = await ProbeTraceAsync(Port, 7000, ct);
				if (t == null) continue;
				Trace = t; Took = sw.Elapsed; FenixPassExp = FenixPlan.Expiry(pass);
				StartFenixRenewal(srv, pass, cfg);
				return true;
			}
			Why = $"[{Err.RaceFailed}] سرور VPN فایرفاکس در مهلت جواب نداد";
		}
		catch (OperationCanceledException) { }
		return false;
	}

	void StartFenixRenewal(FenixPlan.Server srv, string pass, string cfg)
	{
		lock (pl) { if (disposed || fenixRenewing) return; fenixRenewing = true; fenixCts = new CancellationTokenSource(); }
		var token = fenixCts.Token;
		_ = Task.Run(() => FenixRenewLoop(srv, pass, cfg, token));
	}
	async Task FenixRenewLoop(FenixPlan.Server srv, string pass, string cfg, CancellationToken ct)
	{
		try
		{
			bool failed = false;
			while (!ct.IsCancellationRequested && !disposed)
			{
				await Task.Delay(FenixPlan.RenewWaitMs(failed), ct);
				if (!FenixPlan.RenewDue(FenixPlan.Expiry(pass), DateTimeOffset.UtcNow)) continue;
				var (np, code) = await FenixNet.PassAsync(ct); // background: PassAsync never opens a browser page
				failed = np == null; // batch 3: a failed renewal is retried after FenixPlan.RenewRetryMs, not a whole minute later
				if (np == null) { FreeLog?.Report("⚠ VPN فایرفاکس: بلیت تازه دریافت نشد — " + Err.Note(code, FenixPlan.Text(code)) + (FenixNet.LastErrorDetail != null ? " (" + FenixNet.LastErrorDetail + ")" : "") + $"؛ تلاش دوباره {FenixPlan.RenewRetryMs / 1000} ثانیهٔ دیگر"); continue; }
				pass = np; FenixPassExp = FenixPlan.Expiry(pass);
				File.WriteAllText(cfg, FenixPlan.XrayConfig(srv, pass, Port), new UTF8Encoding(false));
				Proc oldFenix; lock (pl) { if (disposed || ct.IsCancellationRequested) return; oldFenix = proc; proc = null; EngineSwapAt = DateTime.UtcNow; }
				oldFenix?.Dispose(); // outside lock: Dispose can wait ~8s (taskkill+WaitForExit)
				lock (pl) { if (disposed || ct.IsCancellationRequested) return; proc = new Proc(Paths.Engine(exe), args, "aether-" + Name); EngineSwapAt = DateTime.UtcNow; }
				FreeLog?.Report("VPN فایرفاکس: بلیت پروکسی نو شد (موتور واسط دوباره اجرا شد)");
			}
		}
		catch (OperationCanceledException) { }
		catch (Exception e) { FreeLog?.Report("⚠ VPN فایرفاکس: حلقهٔ تمدید بلیت خطا داد — " + GhostPlan.ExceptionText(e)); if (!ct.IsCancellationRequested && !disposed) _ = Task.Run(() => FenixRenewLoop(srv, pass, cfg, ct)); } // debug P1: was silent permanent death
		finally { if (ct.IsCancellationRequested || disposed) lock (pl) { if (fenixCts != null && fenixCts.Token == ct) fenixRenewing = false; } }
	}

	/// <summary>
	/// 0.13.0-test5: Ghostunnel با واسط — واسط‌ها هم‌زمان شروع می‌شوند (WARP، Psiphon، کانفیگ رایگان، فنیکس اگر وارد شده)،
	/// اولی که trace سالم داد واسط می‌شود؛ API و تونل Ghostunnel از داخل آن ساخته می‌شود و xray خروجی نهایی را می‌دهد.
	/// </summary>
	async Task<bool> RunGhostAsync(CancellationToken ct)
	{
		ghostServerId = 0;
		bool ok = await RunGhostCoreAsync(ct);
		// items 5 / 7 (owner 2026-12-29): a built Ghostunnel tunnel that did not carry data is not picked again for 10 min (next server next time)
		if (!ok && ghostServerId > 0 && !ct.IsCancellationRequested) GhostNet.MarkDead(ghostServerId, "تونل ساخته شد ولی جواب نداد", FreeLog);
		return ok;
	}
	/// <summary>Items 5 / 7: the Ghostunnel server this candidate's tunnel was built on (0 = none yet).</summary>
	internal int ghostServerId;
	internal int GhostServerId => ghostServerId > 0 ? ghostServerId : GhostUp?.GhostServerId ?? 0;
	async Task<bool> RunGhostCoreAsync(CancellationToken ct)
	{
		var sw = Stopwatch.StartNew();
		try
		{
			if (!GhostNet.SignedIn) { Why = Err.Note(Err.GhostLogin, GhostPlan.Text(GhostPlan.LoginNeeded) + " — «" + GhostPlan.SignInButton + "» را بزنید"); return false; }
			// Batch 3 (Android d72f5f2): «REALITY مستقیم» = only the tunnel data is direct; the API still needs an intermediate (filtered directly in
			// Iran: field log 11:26:44 «REALITY مستقیم، بدون واسط» → SocketException → E191). So the intermediates race in both modes.
			bool ghostDirect = GhostPlan.IsDirect(Methods.GhostTransport);
			int gup = ghostUplinkPort; // a given route uplink (WARP / strategy chain) carries API and tunnel; ConnectAsync splits them per mode
			if (gup > 0)
			{
				Stage = "Ghostunnel: ساخت تونل از داخل راهبرد عبور";
				var (fcfg, ftitle, fcode, fpeer) = await GhostNet.ConnectAsync(gup, FreeLog, ct, Port, CountryOverride);
				if (fcfg == null && GhostPlan.FallThroughFixedUplink(fcode, ct.IsCancellationRequested))
				{
					// fixed direct-ghost uplink (10897) E191: fall through once to the uplink race below, do not return
					FreeLog?.Report($"⚠ Ghostunnel: واسط ثابت راهبرد عبور (پورت {gup}) E191 داد؛ یک بار به مسابقهٔ واسط‌ها (WARP/Psiphon/کانفیگ رایگان/فنیکس) می‌رویم");
				}
				else if (fcfg == null) { Why = Err.Note(fcode ?? Err.GhostTransport, GhostPlan.Text(fcode ?? GhostPlan.TransportDown)); return false; }
				else
				{
				ghostServerId = GhostNet.LastServerId;
				GhostPeerExclude = fpeer;
				Directory.CreateDirectory(GhostNet.Dir);
				var fpath = Path.Combine(GhostNet.Dir, "xray-ghost-" + Name + ".json");
				File.WriteAllText(fpath, fcfg, new UTF8Encoding(false));
				lock (pl) { args = $"run -c \"{fpath}\""; }
				PeerNote = ftitle;
				Stage = "Ghostunnel: اتصال نهایی";
				if (!Spawn(ct)) return false;
				int fir = 0;
				while (sw.Elapsed.TotalSeconds < 210)
				{
					await Task.Delay(700, ct);
					if (proc.Exited) { Why = $"[{Err.EngineExited}] xray (Ghostunnel) بسته شد (لاگ aether-{Name}.log)"; return false; }
					var tr = await ProbeTraceAsync(Port, 7000, ct);
					if (tr == null) continue;
					if (string.Equals(tr.Loc, "IR", StringComparison.OrdinalIgnoreCase)) { if (++fir >= 3) { Why = $"[{Err.ExitIran}] خروجی Ghostunnel ایران بود"; return false; } continue; }
					Trace = tr; Took = sw.Elapsed; return true;
				}
				Why = Err.Note(Err.GhostTransport, GhostPlan.Text(GhostPlan.TransportDown));
				return false;
				}
			}
			var ups = new List<Candidate>();
			string ps = Paths.Engine("psiphon-tunnel-core.exe");
			// «مرورگرها»: a browser Ghost engine races its uplinks on its own ports/names, never the main connection's
			int ub = UplinkPortBase > 0 ? UplinkPortBase : 10886;
			string un = UplinkPortBase > 0 ? Name + "-up" : "ghost-up";
			ups.Add(new Candidate(un + "-wg", "--wg", ub, 0));
			if (File.Exists(ps)) ups.Add(new Candidate(un + "-psiphon", $"--psiphon-only --psiphon-bin \"{ps}\"", ub + 1, 0));
			if (File.Exists(Paths.Engine("xray.exe"))) ups.Add(new Candidate(true, un + "-free", ub + 2));
			if (FenixNet.SignedIn) ups.Add(new Candidate(Mode.Fenix, ub + 3, un + "-fenix")); // debug5c: own port/name always (Android GHOST_FENIX_PORT) — the Auto Fenix candidate may race beside it
			Stage = ghostDirect ? "Ghostunnel: واسط برای API (تونل REALITY مستقیم)" : "Ghostunnel: اتصال واسط";
			FreeLog?.Report((ghostDirect ? "Ghostunnel: REALITY مستقیم — واسط‌ها فقط برای API شروع شدند (" : "Ghostunnel: واسط‌ها شروع شدند (") + string.Join("، ", ups.Select(u => u.Name)) + ")");
			using var upCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
			var tasks = ups.Select(u => Task.Run(async () => (Up: u, Ok: await u.RunAsync(upCts.Token)))).ToList();
			Candidate winner = null;
			while (tasks.Count > 0 && sw.Elapsed.TotalSeconds < 150)
			{
				// debug5c: the uplink stage ends at its absolute second even if every uplink hangs
				// (WhenAny alone waited for the slowest uplink's own fresh budget)
				var done = await Task.WhenAny(tasks.Cast<Task>().Append(Task.Delay(TimeSpan.FromSeconds(Math.Max(0, 150 - sw.Elapsed.TotalSeconds)), ct)));
				if (done is not Task<(Candidate, bool)> dt) break;
				tasks.Remove(dt);
				var (up, ok) = await dt;
				if (ok && up.Trace != null && !string.Equals(up.Trace.Loc, "IR", StringComparison.OrdinalIgnoreCase)) { winner = up; break; }
				FreeLog?.Report("Ghostunnel: واسط " + up.Name + " جواب نداد" + (up.Why != null ? " — " + up.Why : ""));
			}
			upCts.Cancel();
			foreach (var u in ups) if (u != winner) u.Dispose();
			Candidate apiOnly = null;
			if (winner == null)
			{
				// REALITY-direct with no intermediate: Android parity — try with the cached server list (API calls then ride whatever route exists)
				if (!ghostDirect || ct.IsCancellationRequested) { Why = Err.Note(Err.GhostApiDown, "هیچ واسطی برای رسیدن به Ghostunnel وصل نشد"); return false; }
				FreeLog?.Report("Ghostunnel: هیچ واسطی وصل نشد؛ تونل REALITY مستقیم با فهرست ذخیره‌شدهٔ سرورها");
			}
			else if (GhostPlan.KeepUplinkAfterBuild(Methods.GhostTransport))
			{
				chainUp = winner;
				FreeLog?.Report($"Ghostunnel: واسط {winner.Name} وصل شد (خروجی {winner.Trace.Loc})؛ ساخت تونل Ghostunnel…");
			}
			else { apiOnly = winner; FreeLog?.Report($"Ghostunnel: واسط API {winner.Name} وصل شد (خروجی {winner.Trace.Loc})؛ ساخت تونل REALITY مستقیم…"); }
			Stage = ghostDirect ? "Ghostunnel: ساخت تونل REALITY مستقیم" + (winner != null ? " (API از واسط " + winner.Name + ")" : " (بدون واسط API)") : "Ghostunnel: ساخت تونل از داخل واسط";
			var (cfgText, title, code, peerExclude) = await GhostNet.ConnectAsync(winner?.Port ?? 0, FreeLog, ct, Port, CountryOverride);
			// REALITY-direct: the intermediate was needed for the API only; the tunnel no longer depends on it
			apiOnly?.Dispose();
			if (cfgText == null) { Why = Err.Note(code ?? Err.GhostTransport, GhostPlan.Text(code ?? GhostPlan.TransportDown)); return false; }
			ghostServerId = GhostNet.LastServerId;
			GhostPeerExclude = peerExclude;
			Directory.CreateDirectory(GhostNet.Dir);
			var cfg = Path.Combine(GhostNet.Dir, "xray-ghost-" + Name + ".json");
			File.WriteAllText(cfg, cfgText, new UTF8Encoding(false));
			lock (pl) { args = $"run -c \"{cfg}\""; }
			PeerNote = title + (chainUp != null ? " • واسط " + chainUp.Name : " • مستقیم");
			Stage = "Ghostunnel: اتصال نهایی";
			if (!Spawn(ct)) return false;
			int irHits = 0;
			while (sw.Elapsed.TotalSeconds < 210)
			{
				await Task.Delay(700, ct);
				if (proc.Exited) { Why = $"[{Err.EngineExited}] xray (Ghostunnel) بسته شد (لاگ aether-{Name}.log)"; return false; }
				if (chainUp?.proc != null && chainUp.proc.Exited) { Why = Err.Note(Err.GhostTransport, "واسط Ghostunnel قطع شد"); return false; }
				var tr = await ProbeTraceAsync(Port, 7000, ct);
				if (tr == null) continue;
				if (string.Equals(tr.Loc, "IR", StringComparison.OrdinalIgnoreCase)) { if (++irHits >= 3) { Why = $"[{Err.ExitIran}] خروجی Ghostunnel ایران بود"; return false; } continue; }
				Trace = tr; Took = sw.Elapsed; return true;
			}
			Why = Err.Note(Err.GhostTransport, GhostPlan.Text(GhostPlan.TransportDown));
		}
		catch (OperationCanceledException) { }
		return false;
	}

	/// <summary>0.12.0-free-route: one folder (lists, history) for every free-config xray — the mode and each exit that uses one.</summary>
	static string FreeDir => Path.Combine(Paths.Root, "id", "free");
	/// <summary>0.12.0-free-route: hybrid's «مستقیم» part uses the free xray of its WARP part (both chose «کانفیگ رایگان»).</summary>
	bool freeShared;
	bool ghostShared;

	/// <summary>v0.11.1: موتور aether از یک سطر برنامهٔ مسیر (با psiphon-bin و کشور Psiphon اگر لازم است).</summary>
	static Candidate Aether(PlanItem it)
	{
		string a = it.Args;
		if (a.Contains("psiphon")) a += $" --psiphon-bin \"{Paths.Engine("psiphon-tunnel-core.exe")}\"" + (it.Region != null ? " --psiphon-region " + it.Region : "");
		var c = new Candidate(it.Name, a, it.Port, it.Delay) { FallbackNote = it.Fallback };
		// 0.12.0-free-route: WARP through a free config — its xray (picked first) on it.FreePort
		if (it.FreePort > 0) c.FreeUp = new Candidate(true, it.Name + "-xray", it.FreePort);
		if (it.GhostPort > 0) c.GhostUp = new Candidate(it.Name + "-xray", it.GhostPort, 0);
		return c;
	}

	Candidate(string name, string args, int port, int delay)
	{
		Name = name; Port = port; this.delay = delay;
		Psiphon = name.Contains("psiphon");
		Nat64 = name.Contains("nat64");
		// v0.10.6: gool/mim/gool-classic «WARP روی WARP» هستند و کلادفلر به کاربر ایرانی خروجی ایران می‌دهد؛ پس «خارجی» نیستند.
		Foreign = Psiphon || Nat64;
		string id = Path.Combine(Paths.Root, "id", name);
		Directory.CreateDirectory(id);
		// با --psiphon پروکسی خروجی خارجی روی --psiphon-bind است؛ تونل خود aether روی پورت دیگر
		bool chained = args.Contains("--psiphon ");
		Reverse = PlanItem.IsReverse(args);
		// v0.11.1: پوشهٔ Psiphon حالت ترکیبی با همتای خود در حالت جدا یکی است (فهرست سرورها گرم می‌ماند؛ RoutePlan.PsiphonDirKey)
		string psDir = Path.Combine(Paths.Root, "id", RoutePlan.PsiphonDirKey(name));
		// 0.11.6: Psiphon کشور نزدیک با فهرست سرورهای گرم Psiphon معمولی شروع می‌کند (فقط بار اول)
		if (PsiphonPlan.SeedFrom(name) is string seed) SeedPsiphon(Path.Combine(Paths.Root, "id", seed, "psiphon"), Path.Combine(psDir, "psiphon"));
		int psWorkers = PsiphonPairWorkers > 0 && (name == "psiphon" || PsiphonPlan.SeedFrom(name) != null) ? PsiphonPairWorkers : 0;
		string Build(string a)
		{
			if (Psiphon) a += $" --psiphon-dir \"{psDir}\\psiphon\"" + PsiphonTune(id, psWorkers) + (chained ? $" --psiphon-bind 127.0.0.1:{port}" : "")
				// WARP از داخل Psiphon: تونل WARP روی port، پراکسی خود Psiphon روی port+100 (نه پیش‌فرض مشترک)
				+ (Reverse ? $" --psiphon-bind 127.0.0.1:{port + 100}" : "");
			return $"{a} --bind 127.0.0.1:{(chained ? port + 10 : port)} --scan turbo {(Nat64 ? "-6" : "-4")} {(FreshScan ? "--no-quick-reconnect" : "--quick-reconnect")} {(StabilityPlan.FragmentFor(StabilityPlan.CurrentObf) ? "--fragment" : "")} --config \"{id}\\aether.toml\" --masque-config \"{id}\\aether-masque.toml\"";
		}
		rawArgs = args; build = Build;
		BpbEligible = BpbPlan.Eligible(name, args);
		BpbNat64Cc = BpbPlan.Nat64Cc(name, args);
		WsKey = WarpscoutPlan.Key(name, args);
		// 0.11.5-test: نشانی اسکن‌شده (ScanPlan.Inject)؛ اگر تا Level.PeerFallbackSec وصل نشد، همان آرگومان‌های قبلی (اسکن خود موتور)
		var inj = ScanPlan.Inject(name, args, Picks);
		this.args = Build(inj ?? args);
		if (inj != null) { argsNoPeer = Build(args); PeerNote = ScanPlan.PeerOf(inj); ScanKey = ScanPlan.KeyOf(name, args); scanEp = Picks?.Get(ScanKey); }
		if (Reverse && RoutePlan.HasRegion(this.args)) argsAuto = RoutePlan.WithoutRegion(this.args);
		if (BpbEligible && Bpb != null || BpbNat64Cc != null && BpbNat64 != null) PeerNote = "BPB-Warp-Scanner";
		if (WsKey != null && Ws != null && inj == null) PeerNote = "warpscout";
	}

	/// <summary>0.12.0-free-route: pick + connect the free config this WARP engine dials through (once per race); freeFailed when it did not connect.</summary>
	internal async Task PrepareFreeAsync(CancellationToken ct)
	{
		if (FreeUp == null || freeDone) return;
		freeDone = true;
		Stage = "کانفیگ رایگان (پیش از WARP)";
		freeFailed = !await FreeUp.RunFreeAsync(ct);
		if (!freeFailed) { PeerNote = "WARP از داخل " + FreeUp.PeerNote; Stage = "WARP از داخل کانفیگ رایگان"; }
	}
	volatile bool freeDone, freeFailed;
	/// <summary>WARP through Ghostunnel: connect Ghostunnel first (once per race); ghostFailed when it did not connect.</summary>
	internal async Task PrepareGhostAsync(CancellationToken ct)
	{
		if (GhostUp == null || ghostDone) return;
		ghostDone = true;
		Stage = "Ghostunnel (پیش از WARP)";
		ghostFailed = !await GhostUp.RunGhostAsync(ct);
		if (!ghostFailed) { PeerNote = "WARP از داخل " + GhostUp.PeerNote; Stage = "WARP از داخل Ghostunnel"; }
	}
	volatile bool ghostDone, ghostFailed;

	/// <summary>
	/// 0.12.0-test: MASQUE over HTTP/2 on a warpscout endpoint (WarpscoutPlan / WarpscoutScan). Waits for this race's warpscout result
	/// (cache = instant, scan = its batches, capped by WarpscoutPlan.WaitMs); with an endpoint the engine stays aether, given that
	/// endpoint (--peer / NAT64 --peer / mim --mim-outer) and the SNI the scan proved (--masque-sni). No result → aether with its own
	/// scan, as before. Not connected by Level.PeerFallbackSec → DropPeerIfDue: aether's own scan + this key forgotten for the network.
	/// </summary>
	internal async Task PrepareWarpscoutAsync(CancellationToken ct)
	{
		if (FreeUp != null && !Outline) await PrepareFreeAsync(ct); // 0.12.0-free-route: WARP through a free config — that config first
		if (GhostUp != null && !Outline) await PrepareGhostAsync(ct);
		if (WsKey == null || Ws == null || OnWs || peerDropped) return;
		WarpscoutScan.KeyResult r = null;
		Stage = "اسکن warpscout (MASQUE)";
		try
		{
			// 0.12.0-throttle: this key's result as soon as it is known (cache = at once, not after the other keys' scans); the wait cap
			// counts from the scanner's turn on the gate, not from the race start
			var board = WsBoard;
			if (board != null)
			{
				var key = board.For(WsKey);
				await Task.WhenAny(key, Gate?.Started(ScanGate.Warpscout) ?? Task.CompletedTask).ConfigureAwait(false);
				if (await Task.WhenAny(key, Task.Delay(WarpscoutPlan.WaitMs(Level), ct)) == key) r = key.Result;
			}
			else if (await Task.WhenAny(Ws, Task.Delay(WarpscoutPlan.WaitMs(Level), ct)) == Ws) r = Ws.Result.For(WsKey);
		}
		catch (OperationCanceledException) { throw; } catch { }
		Stage = null;
		if (r != null && r.Ranked.Count == 0) r = null;
		var inj = r == null ? null : WarpscoutPlan.EngineArgs(Name, rawArgs, WsKey, r.Best, r.Sni);
		if (inj == null) { if (PeerNote == "warpscout") PeerNote = null; Notice = "warpscout نشانی MASQUE نداد؛ MASQUE با اسکن خود موتور"; return; }
		lock (pl)
		{
			argsNoPeer ??= args; // fallback: the aether args this method had (its own scan)
			args = build(inj); OnWs = true;
			ScanKey = WarpscoutPlan.ScanKey(WsKey); scanEp = ScanPlan.Ep.Parse(r.Best);
			PeerNote = "warpscout " + ScanPlan.PeerOf(inj) + " SNI " + r.Sni + (r.FromCache ? " (حافظهٔ همین شبکه)" : "");
		}
	}

	/// <summary>
	/// 0.12.0-test: WireGuard on BPB-Warp-Scanner endpoints. Waits for this race's BPB result (cache = instant, scan = BPB's own
	/// time, capped by BpbPlan.WaitMs); with endpoints the engine is xray (BpbWarp.EngineConfig: the scan's WARP registration, best 3
	/// endpoints behind a best-ping balancer, the same Iran noise as the scan). No result → aether with its own scan, as before.
	/// If xray does not connect by Level.PeerFallbackSec after it starts, DropPeerIfDue goes back to aether and the network's BPB
	/// cache is forgotten (the next connect scans again).
	/// </summary>
	internal async Task PrepareBpbAsync(CancellationToken ct)
	{
		bool n64 = BpbNat64Cc != null && BpbNat64 != null;
		if (!(BpbEligible && Bpb != null || n64) || OnBpb || peerDropped) return;
		BpbWarpScan.Outcome o = null;
		Stage = "اسکن BPB-Warp-Scanner" + (n64 ? " (NAT64 " + BpbNat64Cc + ")" : "");
		try
		{
			if (n64 && Nat64Board != null)
			{
				// 0.12.0-throttle: this gateway's result as soon as it is known (a cached gateway at once); the cap counts from the scan's turn
				var g = Nat64Board.For(BpbNat64Cc);
				await Task.WhenAny(g, Gate?.Started(ScanGate.BpbNat64) ?? Task.CompletedTask).ConfigureAwait(false);
				if (await Task.WhenAny(g, Task.Delay(BpbPlan.Nat64WaitMs(Level, RoutePlan.Nat64Prefixes.Length), ct)) == g) o = g.Result;
			}
			else if (n64) { var t = BpbNat64; if (await Task.WhenAny(t, Task.Delay(BpbPlan.Nat64WaitMs(Level, RoutePlan.Nat64Prefixes.Length), ct)) == t) o = t.Result.For(BpbNat64Cc); }
			else
			{
				var b = BpbFirst ?? Bpb; // 0.12.0-scan-window: the early hand-over (inside the scan window) or the whole scan
				await Task.WhenAny(b, Gate?.Started(ScanGate.Bpb) ?? Task.CompletedTask).ConfigureAwait(false); if (await Task.WhenAny(b, Task.Delay(BpbPlan.WaitMs(Level), ct)) == b) o = b.Result;
			}
		}
		catch (OperationCanceledException) { throw; } catch { }
		Stage = null;
		if (o == null || !o.Usable || !File.Exists(Paths.Engine("xray.exe"))) { PeerNote = null; Notice = "BPB-Warp-Scanner نشانی نداد؛ WireGuard با اسکن خود موتور"; return; }
		var id = Path.Combine(Paths.Root, "id", Name); Directory.CreateDirectory(id);
		var cfg = Path.Combine(id, "xray-bpb.json");
		File.WriteAllText(cfg, BpbWarp.EngineConfig(o.Endpoints, o.Account, Port), new UTF8Encoding(false));
		lock (pl)
		{
			argsNoPeer ??= args; // fallback: the aether args this method had (its own scan)
			args = $"run -c \"{cfg}\""; exe = "xray.exe"; OnBpb = true;
			bpbEps = o.Endpoints.Take(BpbWarp.EngineEndpoints).ToArray(); // 0.12.0-scan-window: their IPv6 /128s stay outside the TUN (V6Bypass)
			ScanKey = n64 ? BpbPlan.Nat64ScanKey(BpbNat64Cc) : BpbPlan.ScanKey; scanEp = ScanPlan.Ep.Parse(o.Ranked[0].Endpoint);
			PeerNote = "BPB " + string.Join(" ", o.Endpoints.Take(BpbWarp.EngineEndpoints)) + (o.FromCache ? " (حافظهٔ همین شبکه)" : "");
		}
	}

	/// <summary>
	/// v0.11.2: WARP از داخل Psiphon با کشور انتخابی که در RoutePlan.PinnedRegionFallbackSec ثانیه وصل نشد: Psiphon با کشور خودکار
	/// دوباره اجرا می‌شود (همان پوشهٔ داده؛ پردازش قبلی با درختش بسته می‌شود تا قفل پوشه آزاد شود). true اگر اجرا شد.
	/// </summary>
	internal bool DropRegionIfDue(bool connected, double elapsedSec, CancellationToken ct)
	{
		if (!RoutePlan.DropPinnedRegion(Reverse, argsAuto != null, regionDropped, connected, elapsedSec)) return false;
		Proc oldRegion;
		lock (pl)
		{
			if (disposed || ct.IsCancellationRequested) return false;
			regionDropped = true;
			oldRegion = proc; proc = null; args = argsAuto;
		}
		oldRegion?.Dispose(); // outside lock (~8s worst)
		try { File.Copy(Path.Combine(Paths.Logs, $"aether-{Name}.log"), Path.Combine(Paths.Logs, $"aether-{Name}.pinned.log"), true); } catch { }
		lock (pl)
		{
			if (disposed || ct.IsCancellationRequested) return false;
			proc = new Proc(Paths.Engine(exe), args, "aether-" + Name);
		}
		Stage = "کشور Psiphon جواب نداد → خودکار";
		Notice = $"کشور Psiphon انتخابی در {RoutePlan.PinnedRegionFallbackSec} ثانیه وصل نشد؛ Psiphon با کشور خودکار اجرا شد (خروجی همچنان WARP است)";
		return true;
	}

	/// <summary>Seconds before a scanned peer is dropped: warpscout-proven endpoints get the longer floor.</summary>
	internal int DropAfterSec => OnWs ? WarpscoutPlan.DropFloorSec(Level.PeerFallbackSec) : Level.PeerFallbackSec;
	internal bool PeerDropped => peerDropped;
	/// <summary>0.11.5-test: نشانی اسکن‌شده تا DropAfterSec وصل نشد → موتور با اسکن خودش (آرگومان‌های قبلی) دوباره اجرا می‌شود.</summary>
	internal bool DropPeerIfDue(double elapsedSec, CancellationToken ct)
	{
		if (argsNoPeer == null || peerDropped || elapsedSec < DropAfterSec) return false;
		Proc oldPeer;
		lock (pl)
		{
			if (disposed || ct.IsCancellationRequested) return false;
			peerDropped = true;
			oldPeer = proc; proc = null;
			args = argsNoPeer;
			if (OnBpb) bpbEps = null; // 0.12.0-scan-window: back on aether → no xray endpoints to keep outside the TUN
			if (OnBpb) { OnBpb = false; exe = "aether.exe"; string bc = BpbNat64Cc; _ = Task.Run(() => bc != null ? BpbWarpScan.Forget(NetWatch.UplinkId, bc) : BpbWarpScan.Forget(NetWatch.UplinkId)); }
			if (OnWs) { OnWs = false; string wk = WsKey; _ = Task.Run(() => WarpscoutScan.Forget(NetWatch.UplinkId, wk)); }
		}
		oldPeer?.Dispose(); // outside lock (~8s worst)
		try { File.Copy(Path.Combine(Paths.Logs, $"aether-{Name}.log"), Path.Combine(Paths.Logs, $"aether-{Name}.peer.log"), true); } catch { }
		lock (pl)
		{
			if (disposed || ct.IsCancellationRequested) return false;
			proc = new Proc(Paths.Engine(exe), args, "aether-" + Name);
		}
		Stage = "نشانی اسکن‌شده جواب نداد → اسکن موتور";
		Notice = $"نشانی اسکن‌شده ({PeerNote}) در {DropAfterSec} ثانیه وصل نشد؛ موتور با اسکن خودش دوباره اجرا شد";
		return true;
	}

	/// <summary>
	/// v0.10.6 (fix2): اگر یک مسابقه شکست خورد، مسابقهٔ بعد پایهٔ «آخرین اتصال موفق» ذخیره‌شدهٔ aether را کنار می‌گذارد
	/// (--no-quick-reconnect) و از اول اسکن می‌کند؛ بعد از قطع شبکه آن پایه ممکن است همان پایهٔ مرده باشد. بعد از اتصال موفق false.
	/// </summary>
	internal static volatile bool FreshScan;
	/// <summary>0.11.5-test: سطر جدول «زمان اسکن» و بهترین نشانی‌های اسکن همین اتصال (پیش از ساختن نامزدها پر می‌شود؛ خودکار و دستی).</summary>
	internal static ScanLevel Level = ScanLevel.For(ScanLevel.Default);
	internal static ScanPlan.Picks Picks;
	/// <summary>0.11.6: تلاش هم‌زمان هر کدام از دو Psiphon ساده وقتی با هم مسابقه می‌دهند (۰ = جدول).</summary>
	internal static int PsiphonPairWorkers;
	static void SeedPsiphon(string from, string to)
	{
		try
		{
			if (Directory.Exists(to) || !Directory.Exists(from)) return;
			foreach (var d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(d.Replace(from, to));
			Directory.CreateDirectory(to);
			foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories)) File.Copy(f, f.Replace(from, to), true);
		}
		catch { }
	}
	/// <summary>0.11.5-test: Psiphon با تلاش هم‌زمان بیشتر (ConnectionWorkerPoolSize جدول؛ پیش‌فرض خود Psiphon ۱۰). مسیر فایل یا "".</summary>
	internal static string PsiphonTune(string dir, int workers = 0)
	{
		try
		{
			Directory.CreateDirectory(dir);
			var f = Path.Combine(dir, "psiphon-tune.json");
			File.WriteAllText(f, "{\"ConnectionWorkerPoolSize\": " + (workers > 0 ? workers : Level.PsiphonWorkers) + "}");
			return $" --psiphon-config \"{f}\"";
		}
		catch { return ""; }
	}

	internal string Title => BaseTitle;
	internal string BaseTitle => VpnGate ? "VPN Gate" : SmartAi ? "کانفیگ رایگان هوشمند" : Free ? "کانفیگ رایگان" : Veil ? "Veilora" : Wg != null ? Wg.Title : Tor ? "Tor" : Ghost ? "Ghostunnel" : Fenix ? "VPN فایرفاکس" : Hybrid ? MethodTitle : Outline ? MethodTitle + (Psiphon ? " + Psiphon" : Pure ? " (بدون سرور)" : FreeBranch ? " + کانفیگ رایگان" : GhostBranch ? " + Ghostunnel" : " + NAT64") : GhostUp != null ? "WARP از داخل Ghostunnel" : FreeUp != null ? "WARP از داخل کانفیگ رایگان" : Reverse ? "WARP از داخل Psiphon" : Psiphon ? "Psiphon" : Nat64 ? "اتصال با NAT64" : Name == "wg" ? "WireGuard" : Name.StartsWith("gool") || Name == "mim" ? "WARP در WARP" : "MASQUE";

	/// <summary>کاندیداهای یک حالت انتخابی.</summary>
	/// <summary>کشور خروجی Psiphon (کد دوحرفی) یا null برای خودکار؛ فقط در حالت Psiphon.</summary>
	internal static string PsiphonRegion;
	/// <summary>پیشوندهای /96 سرویس عمومی NAT64 (https://v6tools.kasperd.dk/nat64handoff/service).</summary>
	internal static (string, string)[] Nat64Prefixes => RoutePlan.Nat64Prefixes.Select(x => (x.Cc, x.Prefix)).ToArray();
	/// <param name="v6">نتیجهٔ تشخیص IPv6 همین مسابقه (Tunnel.DetectIPv6Async)؛ یک بار برای همهٔ روش‌ها</param>
	internal static List<Candidate> For(Mode m, bool v6)
	{
		if (m == Mode.Auto) m = Mode.Foreign; // Auto deleted: legacy entry races non-Iran only
		string ps = Paths.Engine("psiphon-tunnel-core.exe"), pb = $"--psiphon-bin \"{ps}\"" + (m == Mode.Psiphon && !string.IsNullOrEmpty(PsiphonRegion) ? " --psiphon-region " + PsiphonRegion : "");
		bool hasPs = File.Exists(ps);
		var l = new List<Candidate>();
		// 0.13.0: Tor manual-only; Fenix/Ghost manual + Auto/Foreign when signed in (debug5c, Android parity)
		if (m == Mode.Tor) { l.Add(new Candidate(Mode.Tor)); return l; }
		if (m == Mode.Fenix) { if (File.Exists(Paths.Engine("xray.exe"))) l.Add(new Candidate(Mode.Fenix)); return l; }
		if (m == Mode.Ghostunnel) { if (File.Exists(Paths.Engine("xray.exe"))) l.Add(new Candidate(Mode.Ghostunnel)); return l; }
		if (WgConfig.Source.For(m) != null) { if (File.Exists(Paths.Engine("xray.exe"))) l.Add(new Candidate(m)); return l; } // batch 2: Windscribe / Proton (manual only, like Android)
		if (m == Mode.Veilora) { if (VeiloraFeature.Enabled && File.Exists(Paths.Engine("xray.exe"))) l.Add(new Candidate(Mode.Veilora)); return l; } // Veilora (manual only; deferred = no candidate, cannot connect)
		// 0.12.0-free-configs: «کانفیگ رایگان» manual + always in Auto/Foreign (debug5c, Android parity)
		if (m == Mode.Free)
		{
			if (File.Exists(Paths.Engine("xray.exe"))) l.Add(new Candidate(true));
			return l;
		}
		// «کانفیگ رایگان هوشمند»: manual + delayed in Auto/Foreign like Free (AutoRace.Extras, own ports)
		if (m == Mode.VpnGate) { l.Add(new Candidate(Mode.VpnGate)); return l; }
		if (m == Mode.SmartAi)
		{
			if (File.Exists(Paths.Engine("xray.exe"))) l.Add(SmartAiCandidate());
			return l;
		}
		// v0.12.0: حالت ترکیبی فقط یک موتور دارد (در «خودکار» مسابقه نمی‌دهد)
		if (m == Mode.Hybrid)
		{
			if (File.Exists(Paths.Engine("rah-outline.exe")) && File.Exists(Paths.Engine("ciadpi.exe"))) l.Add(new Candidate(true, v6, hasPs));
			return l;
		}
		void A(Mode[] ms, string n, string a, int port, int d) { if (ms.Contains(m)) l.Add(new Candidate(n, a, port, d)); }
		var auto = Mode.Auto; var fo = Mode.Foreign;
		// v0.11.1: WireGuard / MASQUE با «اتصال WARP» دستی (خودکار حالا NAT64 و WARP از داخل Psiphon را هم مسابقه می‌دهد)
		if (m == Mode.WireGuard || m == Mode.Masque)
		{
			bool wg = m == Mode.WireGuard;
			foreach (var it in RoutePlan.Warp(wg, Methods.Route(wg ? "wg.route" : "masque.route"), Methods.Region(wg ? "wg.region" : "masque.region"), v6, hasPs, File.Exists(Paths.Engine("xray.exe"))))
				l.Add(Aether(it));
			return l;
		}
		// فقط رفع فیلتر (خروجی معمولاً ایران)؛ در حالت «خروجی غیرایرانی» اجرا نمی‌شوند چون آنجا همیشه رد می‌شدند
		// NAT64 عمومی (nat64.net): از IPv6 به اندپوینت IPv4 کلادفلر؛ کلادفلر IP سرور NAT64 (اروپا) را می‌بیند، پس خروجی ایران نیست.
		// فقط اگر اینترنت شما IPv6 داشته باشد. ترافیک داخل WARP رمز شده است و NAT64 فقط بستهٔ رمزشده می‌بیند.
		int np = 10830;
		var n64 = new[] { fo }; // در خودکار فقط وقتی IPv6 هست
		foreach (var (cc, pre) in Nat64Prefixes)
		{
			A(n64, $"wg-nat64-{cc}", $"--wg --peer [{pre}a29f:c001]:2408", np++, 0);        // 162.159.192.1:2408
			A(n64, $"masque-nat64-{cc}", $"--masque --h2 --peer [{pre}a29f:c601]:443", np++, 0); // 162.159.198.1:443
		}
		A(new[] { auto, fo }, "wg", "--wg", 10813, 0); // plain WARP in Foreign too: trace proof rejects an Iran exit
		A(new[] { auto, fo }, "masque", "--masque --h2", 10812, 0);   // HTTP/2 روی TCP؛ QUIC در ایران معمولاً بسته است
		A(new[] { auto, fo }, "masque-h3", "--masque", 10818, 5);
		// v0.11.0: اتصال مستقیم (ByeDPI) با شاخه‌های هم‌زمان: مستقیمِ واقعی، NAT64 (فقط با IPv6) و Psiphon از داخل راهبرد.
		// در خودکار کنار بقیهٔ روش‌ها مسابقه می‌دهد (راهبرد خودکار، بدون مستقیمِ واقعی)؛ در حالت جدا، انتخاب‌های کاربر.
		// Outline removed: no outline-* candidates in Auto or anywhere; the Direct equivalents remain.
		if (m == Mode.Direct && File.Exists(Paths.Engine("rah-outline.exe")) && File.Exists(Paths.Engine("ciadpi.exe")))
		{
			string psb = $"--psiphon-bin \"{ps}\"";
			// v0.11.1: شاخه‌ها از RoutePlan.RahBranches (قابل آزمون)؛ «pure» = مستقیمِ واقعی بدون سرور
			var ports = new Dictionary<string, (int Port, int Helper)> {
				["direct-pure"] = (10856, 10856), ["direct-nat64"] = (10850, 10850), ["direct-psiphon"] = (10854, 10852),
				["direct-free"] = (10858, 10878), ["direct-ghost"] = (10859, 10897) }; // ciadpi روی پورت+1؛ 0.12.0-free-route: xray روی Port، rah-outline روی Helper
			string sel = Methods.DirectBranch;
			string ea = "-direct-strategy " + Methods.DirectStrategy;
			foreach (var branch in RoutePlan.RahBranches(sel, false, v6, hasPs))
			{
				if ((branch == "free" || branch == "ghost") && !File.Exists(Paths.Engine("xray.exe"))) continue; // 0.12.0-free-route + Ghostunnel branch
				// کشور Psiphon فقط وقتی کاربر خودش «Psiphon» را انتخاب کرده
				string rg = branch == "psiphon" && sel == "psiphon" ? Methods.Region("direct.region") : null;
				var pp = ports["direct-" + branch];
				l.Add(new Candidate("direct-" + branch, pp.Port, pp.Helper, v6, ea, psb + (rg != null ? " --psiphon-region " + rg : "")));
			}
		}
		if (hasPs)
		{
			// خروجی واقعاً خارجی (نه IP ایرانیِ WARP): aether → warp → psiphon → اینترنت
			// در حالت «خروجی غیرایرانی» هم: اگر NAT64 وصل نشد، WARP+Psiphon خروجی خارجی می‌دهد
			A(new[] { auto, fo, Mode.Psiphon }, "warp-psiphon", $"--masque --h2 --psiphon {pb}", 10816, 0);
			A(new[] { auto, fo, Mode.Psiphon }, "wg-psiphon", $"--wg --psiphon {pb}", 10819, 0);      // WireGuard در ایران سریع وصل می‌شود
			// 0.11.6: بی کشور انتخابی، Psiphon با کشور نزدیک (PsiphonPlan.NearRegion) کنار Psiphon معمولی مسابقه می‌دهد؛ کم‌تأخیرتر می‌ماند
			var plain = PsiphonPlan.Plain(m == Mode.Psiphon ? PsiphonRegion : null, 10817);
			PsiphonPairWorkers = plain.Count > 1 ? PsiphonPlan.WorkersEach(Level.PsiphonWorkers, plain.Count) : 0;
			foreach (var it in plain)
				A(new[] { Mode.Psiphon }, it.Name, $"--psiphon-only --psiphon-bin \"{ps}\"" + (it.Region != null ? " --psiphon-region " + it.Region : ""), it.Port, 0);
			A(new[] { Mode.Psiphon }, "psiphon-cdn", $"--psiphon-only --psiphon-mode cdn {pb}", 10820, 0); // فقط meek پشت CDN
		}
		// debug5c (Android Plan.specs parity): ready Fenix/Ghost + always Free also race in Auto/Foreign
		// (AutoRace.Extras: account methods only when signed in, wave delays Ghost +10 / Free +12).
		// Ghost's own Fenix uplink keeps its separate port/name (ghost-up-fenix, RunGhostCoreAsync),
		// so it never collides with the Auto Fenix candidate; Free's scan ports are its own too.
		if (m == fo)
			foreach (var (name, d) in AutoRace.Extras(FenixNet.SignedIn, GhostNet.SignedIn, File.Exists(Paths.Engine("xray.exe")), Methods.SmartAiPriority))
			{
				var c = name == "fenix" ? new Candidate(Mode.Fenix) : name == "ghost" ? new Candidate(Mode.Ghostunnel)
					: name == "smartai" ? SmartAiCandidate() : new Candidate(true);
				c.StartAfter(d); l.Add(c);
			}
		return l;
	}

	/// <summary>debug5c: wave delay counted from the race start (RaceBudget.WaveWaitSec), not restarted
	/// when a queued candidate finally starts; no race clock (browser/manual) = the plain delay.</summary>
	async Task WaveDelayAsync(CancellationToken ct)
	{
		double wait = RaceBudget.WaveWaitSec(delay, RaceClock?.Elapsed.TotalSeconds ?? 0);
		if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait), ct);
		Stage = null;
	}
	/// <summary>اجرا و صبر تا وقتی اینترنت واقعاً از داخل این روش کار کند.</summary>
	internal async Task<bool> RunAsync(CancellationToken ct)
	{
		bool ok = await RunOnceAsync(ct);
		if (ok || ct.IsCancellationRequested || rawArgs == null || !StabilityPlan.CurrentRetry) return ok;
		foreach (string prof in StabilityPlan.RetryOrder(StabilityPlan.CurrentObf, true).Skip(1))
		{
			if (ct.IsCancellationRequested) break;
			Stage = "تلاش با پنهان‌کردن " + StabilityPlan.Obf(prof).Title;
			try { proc?.Dispose(); } catch { } proc = null;
			args = StabilityPlan.FragmentFor(prof) ? (args.Contains("--fragment") ? args : args.Replace(" --config", " --fragment --config"))
				: args.Replace(" --fragment", "");
			ok = await RunOnceAsync(ct);
			if (ok) break;
		}
		return ok;
	}
	async Task<bool> RunOnceAsync(CancellationToken ct)
	{
		if (Outline) return await RunRahAsync(ct);
		if (Free || Tor || Fenix || Ghost || Veil || VpnGate || Wg != null) { try { await WaveDelayAsync(ct); } catch (OperationCanceledException) { return false; } } // debug5c: Auto wave delays (Ghost +10, Free +12)
		if (Free) return await RunFreeAsync(ct);
		if (Tor) return await RunTorAsync(ct);
		if (Fenix) return await RunFenixAsync(ct);
		if (Ghost) return await RunGhostAsync(ct);
		if (Veil) return await RunVeilAsync(ct);
		if (VpnGate) return await RunVpnGateAsync(ct);
		if (Wg != null) return await RunWgAsync(ct);
		var sw = Stopwatch.StartNew(); int irHits = 0;
		try
		{
			// 0.12.0-throttle: a delayed fallback (WireGuard on NAT64 for MASQUE on NAT64) counts its delay from the end of its primaries' scans
			if (FallbackNote != null && Primaries != null) { await WaitFallbackAsync(ct); Stage = null; sw.Restart(); }
			else if (delay > 0) { await WaveDelayAsync(ct); sw.Restart(); } // debug5c: wave second is absolute from the race start; Took excludes the queue wait
			// 0.12.0-free-route: «WARP از داخل کانفیگ رایگان» — PrepareWarpscoutAsync picks and connects the free config first (PrepareFreeAsync)
			if (FreeUp != null) { await PrepareFreeAsync(ct); if (freeFailed) { Why = FreeUp.Why ?? $"[{Err.RaceFailed}] کانفیگ رایگان وصل نشد"; return false; } sw.Restart(); }
			if (GhostUp != null) { await PrepareGhostAsync(ct); if (ghostFailed) { Why = GhostUp.Why ?? $"[{Err.RaceFailed}] Ghostunnel وصل نشد"; return false; } sw.Restart(); }
			await PrepareWarpscoutAsync(ct); if (OnWs) sw.Restart(); // 0.12.0-test: MASQUE waits for warpscout; PeerFallbackSec counts from aether start
			await PrepareBpbAsync(ct); if (OnBpb) sw.Restart(); ScanReadyAt = RaceClock?.Elapsed.TotalSeconds ?? 0; // 0.12.0-test: PeerFallbackSec counts from xray start, not the scan; 0.12.0-throttle: ScanReadyAt starts a fallback's clock
			if (!Spawn(ct)) return false;
			int restarts = 0;
			while (sw.Elapsed.TotalSeconds < 180)
			{
				await Task.Delay(400, ct);
				LoopAt = life.Elapsed.TotalSeconds;
				if (proc.Exited)
				{
					// Psiphon بار اول فهرست سرورها را می‌گیرد و گاهی زود می‌بندد؛ دوباره امتحان کن
					if (!Psiphon || ++restarts > 3) { Why = $"[{Err.EngineExited}] موتور بسته شد (لاگ aether-{Name}.log)"; return false; }
					Stage = $"تلاش دوباره {restarts}";
					proc.Dispose(); await Task.Delay(1000, ct);
					if (!Spawn(ct)) return false;
					continue;
				}
				if (FreeUp != null && FreeUp.proc != null && FreeUp.proc.Exited) { Why = $"[{Err.EngineExited}] xray کانفیگ رایگان زیر WARP بسته شد (لاگ aether-{FreeUp.Name}.log)"; return false; }
				if (GhostUp != null && GhostUp.proc != null && GhostUp.proc.Exited) { Why = $"[{Err.EngineExited}] xray ‏Ghostunnel زیر WARP بسته شد (لاگ aether-{GhostUp.Name}.log)"; return false; }
				if (DropRegionIfDue(false, sw.Elapsed.TotalSeconds, ct)) continue;
				if (DropPeerIfDue(sw.Elapsed.TotalSeconds, ct)) continue;
				var t = await ProbeTraceAsync(Port, 7000, ct);
				if (t == null || !(t.IsWarp || Psiphon && !Reverse)) continue; // WARP از داخل Psiphon باید warp=on باشد
				// نشتی: خروجی‌ای که هنوز کشور ایران نشان بدهد برای «تحریم کامل» قبول نیست
				// (WARP عادی IP هم‌منطقهٔ کاربر می‌دهد و سایت‌های تحریمی آن را ایران می‌بینند)
				if ((Foreign || Psiphon) && string.Equals(t.Loc, "IR", StringComparison.OrdinalIgnoreCase))
				{
					Stage = "خروجی ایران";
					if (++irHits >= 3) { Why = $"[{Err.ExitIran}] خروجی ایران بود (برای تحریم رد شد)"; return false; }
					continue;
				}
				Trace = t; Took = sw.Elapsed; return true;
			}
		}
		catch (OperationCanceledException) { }
		return false;
	}

	/// <summary>
	/// 0.12.0-free-configs: fetch the lists, staged pick (FreeConfigScan: handshake → real request + exit country through Xray → 256 KB
	/// download) inside «زمان اسکن» / «مهلت اتصال», then xray with the best + warm backups (FreeConfig.EngineConfig) and the usual trace check.
	/// </summary>
	static int scanSlot;
	async Task<bool> RunFreeAsync(CancellationToken ct)
	{
		var sw = Stopwatch.StartNew();
		try
		{
			var dir = FreeDir; // 0.12.0-free-route: one folder for every free xray (lists + history)
			var io = RealFreeIo(dir);
			int slot = System.Threading.Interlocked.Increment(ref scanSlot) % 20;
			io.ScanBasePort = 46100 + slot * 64; io.ScanId = Name + "-" + slot;
			var budget = FreeConfig.For(Methods.ScanSeconds, connectSec: Methods.ConnectSeconds, full: Methods.FullScan);
			if (Name.StartsWith("browser-", StringComparison.Ordinal)) { budget.TotalMs = Math.Max(budget.TotalMs, 90000); budget.FetchMs = Math.Max(budget.FetchMs, 8000); budget.Stage2Count = Math.Max(budget.Stage2Count, 32); }
			string cc = FreeConfig.Country(CountryOverride ?? (SmartAi ? "" : Methods.FreeCountry));
			Stage = SmartAi ? "دریافت و آزمون کانفیگ‌های AI (meta و google اول)" : "دریافت و آزمون کانفیگ‌های رایگان";
			var o = await FreeConfigScan.RunAsync(io, cc, budget, ct,
				new FreeConfigScan.PickOptions { Hub = Methods.HubSettings(), SmartAi = SmartAi, Priority = Methods.SmartAiPriority });
			foreach (var line in o.Lines) FreeLog?.Report(line);
			if (o.Ranked.Count == 0)
			{
				var w = (o.Why ?? FreeConfig.FreeNoneWorked + "|").Split(new[] { '|' }, 2);
				Why = Err.Note(w[0], w.Length > 1 ? w[1] : null); return false;
			}
			var cfg = Path.Combine(dir, Name == "free" ? "xray-free.json" : $"xray-{Name}.json");
			// SmartAi failover: try the ranked heads in order (meta/google first); a captcha/geo/blocked AI verdict
			// rotates to the next ranked backup and rebuilds the engine config from there. Free = one attempt, as before.
			int attempts = SmartAi ? Math.Min(o.Ranked.Count, SmartAiPlan.MaxAttempts) : 1;
			for (int attempt = 0; attempt < attempts; attempt++)
			{
				ct.ThrowIfCancellationRequested();
				var ranked = o.Ranked.Skip(attempt).ToList();
				File.WriteAllText(cfg, FreeConfig.EngineConfig(ranked, Port, freeDialVia), new UTF8Encoding(false));
				Proc oldFree; lock (pl) { args = $"run -c \"{cfg}\""; oldFree = proc; proc = null; } oldFree?.Dispose(); // outside lock
				PeerNote = $"{ranked[0].Proto} {ranked[0].Host} + {Math.Min(FreeConfig.Backups, ranked.Count - 1)} پشتیبان"
					+ (SmartAi ? $" • منبع {ranked[0].Source}" : "");
				Stage = SmartAi ? "اتصال کانفیگ AI انتخاب‌شده" : "اتصال کانفیگ انتخاب‌شده";
				if (!Spawn(ct)) return false;
				int irHits = 0; bool exited = false; Trace trace = null;
				// debug P1: final stage bounded by selection budget + 30s engine room, not a fresh 180s;
				// SmartAi rotations share that bound (each attempt gets what is left of it)
				double deadline = Math.Min(90, budget.TotalMs / 1000.0 + 30);
				while (sw.Elapsed.TotalSeconds < deadline)
				{
					await Task.Delay(700, ct);
					if (proc.Exited) { exited = true; break; }
					var t = await ProbeTraceAsync(Port, 7000, ct);
					if (t == null) continue;
					if (!FreeConfig.ExitOk(cc, t.Loc))
					{
						Stage = "خروجی کشور دیگر";
						if (++irHits >= 3) { Why = Err.Note(FreeConfig.FreeWrongExit, $"خروجی {t.Loc}"); return false; }
						continue;
					}
					trace = t; break;
				}
				if (trace == null)
				{
					if (!SmartAi || attempt + 1 >= attempts)
					{
						Why = exited ? $"[{Err.EngineExited}] xray بسته شد (لاگ aether-{Name}.log)"
							: $"[{Err.RaceFailed}] کانفیگ رایگان انتخاب‌شده در مهلت جواب نداد";
						return false;
					}
					FreeLog?.Report($"کانفیگ رایگان هوشمند: کانفیگ {attempt + 1} ({ranked[0].Source} {ranked[0].Host}) جواب نداد؛ پشتیبان بعدی");
					continue;
				}
				if (SmartAi)
				{
					// AI probe through the engine SOCKS: Muse + ChatGPT home pages (public, no account). A hard
					// verdict (captcha/geo/blocked) rotates; unknown (probe never answered) keeps the config — the
					// exit already passed the real-request stage, so a dead probe target is not the IP's fault.
					Stage = "آزمون AI روی IP انتخاب‌شده";
					var verdicts = new List<(string Name, SmartAiPlan.AiClass Class, int Status)>();
					foreach (var ep in SmartAiPlan.Endpoints.Take(2))
					{
						var (status, body, ms) = await RaceProbe.HttpsGetViaSocksAsync(Port, ep.Host, ep.Path, 4000, ct);
						verdicts.Add((ep.Name, SmartAiPlan.Classify(status, body), status));
						FreeLog?.Report($"کانفیگ رایگان هوشمند: آزمون {ep.Name} از خروجی {trace.Loc} ({ranked[0].Source}): {SmartAiPlan.ClassText(verdicts[verdicts.Count - 1].Class)} (HTTP {status}، {ms} ms)");
					}
					var ai = SmartAiPlan.Aggregate(verdicts.Select(v => v.Class));
					int score = attempt < o.RankedScores.Count ? o.RankedScores[attempt] : 0;
					FreeLog?.Report("کانفیگ رایگان هوشمند: " + SmartAiPlan.Reason(ranked[0].Source, trace.Loc, ranked[0].Proto, score, ai));
					if (SmartAiPlan.ShouldRotate(ai) && attempt + 1 < attempts)
					{
						FreeLog?.Report($"کانفیگ رایگان هوشمند: {SmartAiPlan.ClassText(ai)}؛ چرخش به پشتیبان بعدی ({o.Ranked[attempt + 1].Source} {o.Ranked[attempt + 1].Host})");
						continue;
					}
					if (SmartAiPlan.ShouldRotate(ai))
						Notice = $"کانفیگ رایگان هوشمند: همهٔ پشتیبان‌ها {SmartAiPlan.ClassText(ai)} دادند؛ بهترینِ موجود وصل شد";
				}
				Trace = trace; Took = sw.Elapsed; return true;
			}
			Why = $"[{Err.RaceFailed}] کانفیگ رایگان انتخاب‌شده در مهلت جواب نداد";
		}
		catch (OperationCanceledException) { }
		return false;
	}

	/// <summary>
	/// Batch 2 (Android runWg parity): Windscribe / Proton VPN. The user's stored configs of this source (WgStore), ranked by the saved country
	/// pick (WgConfig.Ranked: expired / Iranian exits out, a chosen country never replaced) — the pick first, then up to WgConfig.Backups
	/// backups, each one xray + the usual trace (exit not Iran). The peer host is resolved to IPv4 here, before the TUN exists, and that /32
	/// stays outside the TUN. Keys never reach a log (WgConfig.Summary / Redact).
	/// </summary>
	/// <summary>VPN Gate: fetch relay list, equal country sampling, try relays through the
	/// sing-box openvpn-client endpoint until the trace proves a non-Iran exit (real data).</summary>
	async Task<bool> RunVpnGateAsync(CancellationToken ct)
	{
		var sw = Stopwatch.StartNew();
		try
		{
			Stage = "VPN Gate: دریافت فهرست سرورها";
			FreeLog?.Report("VPN Gate: " + VpnGatePlan.Warning);
			string csv = null;
			using (var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(30) })
			{
				http.DefaultRequestHeaders.UserAgent.ParseAdd("RahVPN/0.13.0");
				csv = await http.GetStringAsync(VpnGatePlan.ApiUrl);
			}
			var relays = VpnGatePlan.Parse(csv);
			var picks = VpnGatePlan.Picks(relays, Methods.VpnGateCountry, Methods.VpnGateProto, Methods.VpnGateSort, 12);
			if (picks.Count == 0) { Why = "VPN Gate: سروری با تنظیمات شما پیدا نشد (فهرست خالی یا فیلتر شده)"; return false; }
			foreach (var r in picks)
			{
				ct.ThrowIfCancellationRequested();
				Stage = "VPN Gate: " + VpnGatePlan.RelayLine(r);
				if (await RunOvpnConfigAsync(r.OvpnText, "VPN Gate " + r.Country, sw, ct)) return true;
				FreeLog?.Report("VPN Gate: " + r.Country + " " + r.Host + " جواب نداد؛ سرور بعدی");
			}
			Why = "VPN Gate: هیچ سروری جواب نداد؛ کشور/پروتکل را عوض کنید یا بعداً دوباره بزنید";
		}
		catch (OperationCanceledException) { }
		catch (Exception e) { Why = "VPN Gate: دریافت فهرست نشد (" + e.GetType().Name + ")؛ اول با یک روش دیگر وصل شوید"; }
		return false;
	}

	/// <summary>One OpenVPN config through sing-box openvpn-client; true only on a non-Iran trace.</summary>
	async Task<bool> RunOvpnConfigAsync(string ovpnText, string title, Stopwatch sw, CancellationToken ct)
	{
		var o = OvpnPlan.Parse(ovpnText);
		string cfgText = OvpnPlan.SingBoxConfig(o, Port);
		if (cfgText == null) return false;
		Directory.CreateDirectory(WgStore.Dir);
		var cfgPath = Path.Combine(WgStore.Dir, "singbox-" + Name + ".json");
		File.WriteAllText(cfgPath, cfgText, new UTF8Encoding(false));
		Proc old; lock (pl) { exe = "sing-box.exe"; args = $"run -c \"{cfgPath}\""; old = proc; proc = null; } old?.Dispose();
		PeerNote = title + " openvpn " + o.Host + ":" + o.Port + "/" + o.Proto;
		if (!Spawn(ct)) return false;
		var tsw = Stopwatch.StartNew(); int irHits = 0;
		while (tsw.Elapsed.TotalSeconds < 35)
		{
			await Task.Delay(700, ct);
			if (proc.Exited) break;
			var t = await ProbeTraceAsync(Port, 7000, ct);
			if (t == null) continue;
			if (string.Equals(t.Loc, "IR", StringComparison.OrdinalIgnoreCase)) { if (++irHits >= 3) break; continue; }
			Trace = t; Took = sw.Elapsed; return true;
		}
		Proc dead; lock (pl) { dead = proc; proc = null; } dead?.Dispose();
		return false;
	}

	async Task<bool> RunWgAsync(CancellationToken ct)
	{
		var sw = Stopwatch.StartNew();
		try
		{
			var configs = WgStore.Configs(Wg);
			if (configs.Count == 0)
			{
				// OpenVPN configs connect in-app too (sing-box openvpn-client), not stored-only.
				var ovpns = WgStore.LoadOvpnImports(Wg);
				foreach (var imp in ovpns.Take(4))
					if (await RunOvpnConfigAsync(imp.Text, Wg.Title, sw, ct)) return true;
				Why = Err.Note(Err.FreeNoList, $"کانفیگی برای {Wg.Title} نیست؛ از تنظیمات سایت رسمی را باز کنید تا کانفیگ خودش گرفته شود"); return false;
			}
			var ranked = WgConfig.Ranked(configs, CountryOverride ?? WgStore.Country(Wg), nowSec: WgStore.Now);
			if (ranked.Count == 0) { Why = Err.Note(Err.FreeWrongExit, $"{Wg.Title}: کانفیگ سالم با کشور انتخابی نیست (منقضی یا خروجی ایران)"); return false; }
			var attempts = ranked.Take(1 + WgConfig.Backups).ToList();
			Directory.CreateDirectory(WgStore.Dir);
			var cfgPath = Path.Combine(WgStore.Dir, "xray-" + Name + ".json");
			for (int i = 0; i < attempts.Count; i++)
			{
				ct.ThrowIfCancellationRequested();
				var c = attempts[i];
				Stage = $"{Wg.Title}: {c.Country ?? "??"} ({i + 1}/{attempts.Count})";
				string ip = await WgStore.ResolveV4Async(c.EndpointHost, ct);
				string cfg = WgConfig.XrayConfig(c, Port, 0, ip);
				if (cfg == null) continue;
				WgPeerExclude = WgConfig.PeerExclude(ip);
				File.WriteAllText(cfgPath, cfg, new UTF8Encoding(false));
				Proc oldWg; lock (pl) { args = $"run -c \"{cfgPath}\""; oldWg = proc; proc = null; } oldWg?.Dispose(); // outside lock
				PeerNote = WgConfig.Summary(c);
				FreeLog?.Report(Wg.Title + ": " + PeerNote);
				if (!Spawn(ct)) return false;
				var tsw = Stopwatch.StartNew(); int irHits = 0; bool exited = false;
				while (tsw.Elapsed.TotalSeconds < WgAttemptSec)
				{
					await Task.Delay(700, ct);
					if (proc.Exited) { exited = true; break; }
					var t = await ProbeTraceAsync(Port, 7000, ct);
					if (t == null) continue;
					if (string.Equals(t.Loc, "IR", StringComparison.OrdinalIgnoreCase)) { if (++irHits >= 3) break; continue; }
					Trace = t; Took = sw.Elapsed;
					if (i > 0) Notice = $"{Wg.Title}: کانفیگ اول جواب نداد؛ پشتیبان {c.Country ?? ""} وصل شد";
					return true;
				}
				Why = exited ? $"[{Err.EngineExited}] xray ({Wg.Title}) بسته شد (لاگ aether-{Name}.log)" : irHits >= 3 ? $"[{Err.ExitIran}] خروجی {Wg.Title} ایران بود" : null;
				FreeLog?.Report($"{Wg.Title}: کانفیگ {c.Country ?? "??"} جواب نداد" + (i + 1 < attempts.Count ? "؛ پشتیبان بعدی" : ""));
				Proc deadWg; lock (pl) { deadWg = proc; proc = null; } deadWg?.Dispose(); // outside lock
				WgPeerExclude = null;
			}
			Why ??= Err.Note(Err.FreeNoneWorked, Wg.Title);
		}
		catch (OperationCanceledException) { }
		return false;
	}
	/// <summary>Batch 2: how long one Windscribe / Proton config may take to pass the trace before the next backup (Android XrayRunner.run(22)).</summary>
	internal const int WgAttemptSec = 22;

	/// <summary>
	/// Veilora: fetch the subscription (direct first; on E211 the Ghostunnel-style intermediates race and the fetch
	/// rides the winner's SOCKS, then the intermediate is dropped — the tunnel itself is always direct), build the
	/// xray balancer config (VeilNet.ConnectAsync) and pass the usual trace (exit not Iran).
	/// </summary>
	async Task<bool> RunVeilAsync(CancellationToken ct)
	{
		var sw = Stopwatch.StartNew();
		try
		{
			if (!VeilNet.HasSubscription) { Why = Err.Note(Err.VeilLogin, VeilPlan.Text(VeilPlan.LoginNeeded)); return false; }
			Stage = "Veilora: دریافت اشتراک";
			var (cfgText, title, code, peerExcludes) = await VeilNet.ConnectAsync(0, FreeLog, ct, Port);
			if (cfgText == null && code == VeilPlan.FetchDown && !ct.IsCancellationRequested)
			{
				// direct fetch failed (filtered site): race the intermediates like Ghostunnel's API uplink, fetch through the winner
				var ups = new List<Candidate>();
				string ps = Paths.Engine("psiphon-tunnel-core.exe");
				ups.Add(new Candidate("veil-up-wg", "--wg", 10886, 0));
				if (File.Exists(ps)) ups.Add(new Candidate("veil-up-psiphon", $"--psiphon-only --psiphon-bin \"{ps}\"", 10887, 0));
				if (File.Exists(Paths.Engine("xray.exe"))) ups.Add(new Candidate(true, "veil-up-free", 10888));
				if (FenixNet.SignedIn) ups.Add(new Candidate(Mode.Fenix));
				Stage = "Veilora: واسط برای دریافت اشتراک";
				FreeLog?.Report("Veilora: دریافت مستقیم اشتراک نشد؛ واسط‌ها شروع شدند (" + string.Join("، ", ups.Select(u => u.Name)) + ")");
				using var upCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
				var tasks = ups.Select(u => Task.Run(async () => (Up: u, Ok: await u.RunAsync(upCts.Token)))).ToList();
				Candidate winner = null;
				while (tasks.Count > 0 && sw.Elapsed.TotalSeconds < 150)
				{
					var done = await Task.WhenAny(tasks);
					tasks.Remove(done);
					var (up, ok) = await done;
					if (ok && up.Trace != null && !string.Equals(up.Trace.Loc, "IR", StringComparison.OrdinalIgnoreCase)) { winner = up; break; }
					FreeLog?.Report("Veilora: واسط " + up.Name + " جواب نداد" + (up.Why != null ? " — " + up.Why : ""));
				}
				upCts.Cancel();
				foreach (var u in ups) if (u != winner) u.Dispose();
				if (winner == null)
				{
					if (ct.IsCancellationRequested) return false;
					Why = Err.Note(Err.VeilFetch, "هیچ واسطی برای دریافت اشتراک Veilora وصل نشد");
					return false;
				}
				FreeLog?.Report($"Veilora: واسط {winner.Name} وصل شد (خروجی {winner.Trace.Loc})؛ دریافت اشتراک از داخل واسط…");
				(cfgText, title, code, peerExcludes) = await VeilNet.ConnectAsync(winner.Port, FreeLog, ct, Port);
				winner.Dispose(); // fetch-only intermediate; the Veilora tunnel is direct
			}
			if (cfgText == null) { Why = Err.Note(code ?? Err.VeilTransport, VeilPlan.Text(code ?? VeilPlan.TransportDown)); return false; }
			VeilPeerExcludes = peerExcludes;
			Directory.CreateDirectory(VeilNet.Dir);
			var cfg = Path.Combine(VeilNet.Dir, "xray-" + Name + ".json");
			File.WriteAllText(cfg, cfgText, new UTF8Encoding(false));
			lock (pl) { args = $"run -c \"{cfg}\""; }
			PeerNote = title;
			Stage = "Veilora: اتصال نهایی";
			if (!Spawn(ct)) return false;
			int irHits = 0;
			while (sw.Elapsed.TotalSeconds < 120)
			{
				await Task.Delay(700, ct);
				if (proc.Exited) { Why = $"[{Err.EngineExited}] xray (Veilora) بسته شد (لاگ aether-{Name}.log)"; return false; }
				var t = await ProbeTraceAsync(Port, 7000, ct);
				if (t == null) continue;
				if (string.Equals(t.Loc, "IR", StringComparison.OrdinalIgnoreCase)) { if (++irHits >= 3) { Why = $"[{Err.ExitIran}] خروجی Veilora ایران بود"; return false; } continue; }
				Trace = t; Took = sw.Elapsed; return true;
			}
			Why = Err.Note(Err.VeilTransport, VeilPlan.Text(VeilPlan.TransportDown));
		}
		catch (OperationCanceledException) { }
		return false;
	}

	/// <summary>0.12.0-free-configs: the real network / process side of FreeConfigScan.</summary>
	static FreeConfigScan.Io RealFreeIo(string dir) => new FreeConfigScan.Io
	{
		Dir = dir,
		Get = async (url, ms, ct) =>
		{
			try
			{
				var hh = new System.Net.Http.HttpClientHandler { UseProxy = false }; hh.MaxConnectionsPerServer = FreeConfig.FetchParallel; // batch 1: «خودکار» fetches 66 lists (net48: 2 per host)
				using var h = new System.Net.Http.HttpClient(hh) { Timeout = TimeSpan.FromMilliseconds(Math.Max(500, ms)) };
				h.DefaultRequestHeaders.UserAgent.ParseAdd("RahVPN/" + MainForm.Version);
				using var r = await h.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
				if (!r.IsSuccessStatusCode) return null;
				// fetch size cap: a list body over MaxListBytes is refused while reading, never buffered whole
				using var stream = await r.Content.ReadAsStreamAsync().ConfigureAwait(false);
				var buf = new byte[65536]; var body = new System.IO.MemoryStream();
				int n; while ((n = await stream.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
				{ body.Write(buf, 0, n); if (body.Length > FreeConfig.MaxListBytes) return null; }
				return System.Text.Encoding.UTF8.GetString(body.ToArray());
			}
			catch { return null; }
		},
		Handshake = (host, port, sni, ms, ct) => FreeProbe.HandshakeAsync(host, port, sni, ms, ct),
		StartXray = (cfg, log) => new Proc(Paths.Engine("xray.exe"), $"run -c \"{cfg}\"", log),
		Probe = (port, ms, ct) => FreeProbe.TraceAsync(port, ms, ct),
		Download = (port, ms, ct) => RaceProbe.BandwidthAsync(port, ms, ct),
	};

	/// <summary>0.12.0-throttle: wait until FallbackClock says the delayed fallback may start (its primaries' scans done + its delay).</summary>
	async Task WaitFallbackAsync(CancellationToken ct)
	{
		Stage = "جایگزین: منتظر پایان اسکن روش اصلی";
		while (!FallbackClock.Due(delay, RaceClock?.Elapsed.TotalSeconds ?? double.MaxValue, Primaries.Select(p => p.ScanReadyAt), FallbackCapSec))
			await Task.Delay(250, ct);
		FallbackStarted = true;
	}

	/// <summary>
	/// v0.11.0: روش بدون سرور (اتصال مستقیم) و حالت ترکیبی. اول موتور rah-outline راه عبور را پیدا می‌کند (stats: ready=1)؛
	/// شاخهٔ NAT64: trace واقعی از داخل همان SOCKS و خروجی غیرایرانی. شاخهٔ Psiphon: بعد aether --psiphon-only با
	/// --upstream روی همین موتور اجرا می‌شود (پس اتصال خود Psiphon از راهبرد عبور و NAT64 رد می‌شود) و trace از داخل Psiphon.
	/// تلاش دوبارهٔ راهبردها فقط داخل همین یک اتصال است؛ بعد از وصل شدن یا قطع، هیچ اتصال دوبارهٔ خودکاری نیست.
	/// </summary>
	async Task<bool> RunRahAsync(CancellationToken ct)
	{
		var sw = Stopwatch.StartNew(); int irHits = 0;
		try
		{
			// 0.11.6: موج شروع (StartPlan) — جستجوی راهبرد مستقیم سنگین است و دیرتر شروع می‌شود
			if (delay > 0) { await WaveDelayAsync(ct); sw.Restart(); } // debug5c: absolute wave second
			// 0.12.0-throttle: the ByeDPI strategy search probes hard; it starts when the endpoint scans are done (at most ScanGate.QuietMaxMs later)
			if (!Hybrid && Gate != null) { Stage = "منتظر پایان اسکن نشانی‌ها"; await Gate.QuietAsync(ScanGate.QuietMaxMs, ct); Stage = null; sw.Restart(); }
			lock (pl)
			{
				if (disposed || ct.IsCancellationRequested) return false;
				helper = new Proc(Paths.Engine("rah-outline.exe"), helperArgs, Name);
			}
			// v0.12.0: حالت ترکیبی — موتورهای WARP هم‌زمان با موتور اصلی باز می‌شوند تا از لحظهٔ اتصال گرم باشند
			// 0.12.0-test: hybrid-wg on BPB endpoints, hybrid-masque on warpscout endpoints; each WARP engine starts as soon as its own scan is ready
			// 0.12.0-free-route: a WARP engine through a free config waits for that config's pick inside PrepareWarpscoutAsync (PrepareFreeAsync)
			if (Hybrid) await Task.WhenAll(warps.Select(async w => { await w.PrepareWarpscoutAsync(ct); await w.PrepareBpbAsync(ct); w.Spawn(ct); }));
			if (Hybrid && warps.FirstOrDefault(w => w.freeFailed) is Candidate wf) Notice = Err.Note(Err.HybridWarpDown, "کانفیگ رایگان زیر WARP وصل نشد: " + (wf.FreeUp.Why ?? ""));
			if (Hybrid && warps.FirstOrDefault(w => w.ghostFailed) is Candidate wg2) Notice = Err.Note(Err.HybridWarpDown, "Ghostunnel زیر WARP وصل نشد: " + (wg2.GhostUp.Why ?? ""));
			// 0.11.5-test: موتورهای WARP ترکیبی RunAsync ندارند؛ اگر با نشانی اسکن‌شده تا Level.PeerFallbackSec جواب ندادند، با اسکن خودشان
			if (Hybrid && warps.Any(w => w.PeerNote != null))
				_ = Task.Run(async () =>
				{
					try
					{
						await Task.Delay(warps.Where(x => x.PeerNote != null).Max(w => w.DropAfterSec) * 1000, ct);
						foreach (var w in warps.Where(x => x.PeerNote != null))
							if (await Trace.ViaSocksAsync(w.Port, 3000, ct) == null && w.DropPeerIfDue(w.DropAfterSec, ct)) Notice = w.Notice;
					}
					catch { }
				});
			upstream?.StartBackground(ct); // v0.11.1: بالادست «مستقیم» (NAT64 / Psiphon)
			// ۱) موتور rah-outline آماده شود
			bool firstPoll = true; // first stats check at once, then every 500 ms (was: first check 1 s late)
			while (true)
			{
				await Task.Delay(firstPoll ? 0 : 500, ct); firstPoll = false;
				if (sw.Elapsed.TotalSeconds > OutlineBudget.ReadyCapSec(Hybrid)) { Why = Err.Note(Hybrid ? Err.HybridNoRoute : Err.BypassNoStrategy, $"موتور {MethodTitle} در {OutlineBudget.ReadyCapSec(Hybrid)} ثانیه آماده نشد"); return false; }
				if (helper.Exited)
				{
					int code = helper.ExitCode;
					Why = code == 2 && Hybrid ? Err.Note(Err.HybridNoRoute, "نه اتصال مستقیم (ByeDPI) سایت‌های آزمون را باز کرد و نه WARP بالا آمد")
						: code == 2 ? Err.Note(Err.BypassNoStrategy, $"{MethodTitle}: هیچ راهبردی سایت‌های آزمون را باز نکرد")
						: code == 3 ? Err.Note(Err.BypassNat64Down, "هیچ دروازهٔ عمومی NAT64 جواب نداد")
						: code == 4 ? Err.Note(Err.BypassPort, $"پورت {HelperPort} دست برنامهٔ دیگری است؛ «ترمیم اینترنت سیستم» را بزنید")
						: code == 6 ? Err.Note(Err.DirectEngine, "ciadpi.exe اجرا نشد یا بسته شد (آنتی‌ویروس؟)")
						: $"[{Err.EngineExited}] موتور {MethodTitle} بسته شد (کد {code}، لاگ {Name}.log)";
					return false;
				}
				// 0.11.6 (رفع «WARP از داخل Psiphon» در ترکیبی): موتور WARP که هنگام گرم شدن بسته شد (Psiphon بار اول فهرست سرورها
				// را می‌گیرد و گاهی زود خارج می‌شود — حالت WireGuard/MASQUE همین را تا ۳ بار دوباره اجرا می‌کند) تا حالا فقط بعد از
				// «متصل» (نگهبان) دوباره اجرا می‌شد؛ پس در کل مسابقه WARP هرگز گرم نمی‌شد. حالا همین‌جا دوباره اجرا می‌شود.
				if (Hybrid) foreach (var wn in RespawnDeadWarps()) { Notice = $"موتور WARP ({wn}) هنگام گرم شدن بسته شد؛ دوباره اجرا شد"; Stage = Notice; }
				var st = await OutlineStats.GetAsync(HelperPort, 3000, ct);
				if (st == null) { Stage = "راه‌اندازی"; continue; }
				if (!st.Ready)
				{
					// v0.11.2: WARP از داخل Psiphon با کشور انتخابی که گرم نشد → کشور خودکار (لاگ ایران: GB هرگز گرم نشد)
					if (Hybrid && st.HWarp != 1)
						foreach (var w in warps) if (w.DropRegionIfDue(false, sw.Elapsed.TotalSeconds, ct)) Notice = w.Notice;
					Stage = Hybrid ? $"گرم کردن مسیرها ({DirectLabel} {(st.HDirect == 1 ? "✓" : "…")}، WARP {(st.HWarp == 1 ? "✓" : "…")}، گوگل {(st.HGoogle > 0 ? st.HGoogle + " IP" : "…")})"
						: st.Mode == "nat64" ? $"جستجوی راه عبور (NAT64 {st.Gw})" : "جستجوی راه عبور";
					continue;
				}
				Nat64Active = st.Mode == "nat64"; Gateway = st.Gw;
				if (Hybrid)
				{
					HybridStats = st;
					var notes = new List<string>();
					if (st.HGoogle == 0) notes.Add(Err.Note(Err.HybridGoogleDown, "گوگل با IP همان DNS و شکستن TLS می‌رود"));
					if (st.HWarp == 0) notes.Add(Err.Note(Err.HybridWarpDown, "تا آماده شدن WARP، سایت‌ها با اتصال مستقیم می‌روند"));
					if (st.HDirect == 0) notes.Add(Err.Note(Err.HybridDirectDown, "مستقیم در مسابقه می‌ماند؛ هر سایتی که مستقیم باز نشد با WARP می‌رود"));
					if (notes.Count > 0) Notice = string.Join(" • ", notes);
				}
				break;
			}
			if (Psiphon && !Nat64Active && Tunnel.LastV6)
				Notice = Err.Note(Err.BypassNat64Down, "Psiphon بدون NAT64 (دروازه‌ها جواب ندادند) از راهبرد عبور وصل می‌شود");
			// 0.12.0-free-route: «کانفیگ رایگان» exit — the bypass is ready; the free config is picked and its xray dials through rah-outline
			if (FreeBranch)
			{
				Stage = "کانفیگ رایگان از داخل " + MethodTitle;
				if (!await FreeUp.RunFreeAsync(ct)) { Why = FreeUp.Why ?? $"[{Err.RaceFailed}] کانفیگ رایگان از داخل {MethodTitle} وصل نشد"; return false; }
				if (helper.Exited) { Why = $"[{Err.EngineExited}] موتور {MethodTitle} زیر کانفیگ رایگان بسته شد"; return false; }
				PeerNote = FreeUp.PeerNote; Trace = FreeUp.Trace; Took = sw.Elapsed; return true;
			}
			if (GhostBranch)
			{
				Stage = "Ghostunnel از داخل " + MethodTitle;
				if (!await GhostUp.RunGhostAsync(ct)) { Why = GhostUp.Why ?? $"[{Err.RaceFailed}] Ghostunnel از داخل {MethodTitle} وصل نشد"; return false; }
				if (helper.Exited) { Why = $"[{Err.EngineExited}] موتور {MethodTitle} زیر Ghostunnel بسته شد"; return false; }
				GhostPeerExclude = GhostUp.GhostPeerExclude;
				PeerNote = GhostUp.PeerNote; Trace = GhostUp.Trace; Took = sw.Elapsed; return true;
			}
			// ۲) شاخهٔ NAT64: آزمون واقعی از داخل موتور
			if (!Psiphon)
			{
				while (sw.Elapsed.TotalSeconds < OutlineBudget.TraceCapSec(Hybrid))
				{
					var t = await ProbeTraceAsync(HelperPort, 7000, ct);
					if (helper.Exited) { Why = $"[{Err.EngineExited}] موتور {MethodTitle} بسته شد"; return false; }
					if (t == null) { Stage = "بررسی خروجی"; await Task.Delay(400, ct); continue; }
					// v0.12.0: حالت ترکیبی رفع فیلتر است (مستقیم = IP خود شما، WARP = IP هم‌منطقه)؛ خروجی ایران رد نمی‌شود
					if (!Hybrid && !Pure && string.Equals(t.Loc, "IR", StringComparison.OrdinalIgnoreCase))
					{
						Stage = "خروجی ایران";
						if (++irHits >= 3) { Why = $"[{Err.ExitIran}] خروجی NAT64 ایران بود"; return false; }
						await Task.Delay(400, ct); continue;
					}
					Trace = t; Took = sw.Elapsed; return true;
				}
				Why = Hybrid ? Err.Note(Err.HybridNoRoute, "آزمون از داخل موتور ترکیبی جواب نداد") : Err.Note(Err.BypassNoStrategy, "آزمون خروجی NAT64 جواب نداد");
				return false;
			}
			// ۳) شاخهٔ Psiphon: aether --psiphon-only --upstream socks5://127.0.0.1:HelperPort
			Stage = "Psiphon";
			if (!Spawn(ct)) return false;
			int restarts = 0;
			while (sw.Elapsed.TotalSeconds < OutlineBudget.PsiphonCapSec)
			{
				await Task.Delay(400, ct);
				if (helper.Exited) { Why = $"[{Err.EngineExited}] موتور {MethodTitle} زیر Psiphon بسته شد"; return false; }
				if (proc.Exited)
				{
					// Psiphon بار اول فهرست سرورها را می‌گیرد و گاهی زود می‌بندد؛ داخل همین تلاش اتصال دوباره امتحان می‌شود
					if (++restarts > 3) { Why = $"[{Err.EngineExited}] Psiphon بسته شد (لاگ aether-{Name}.log)"; return false; }
					Stage = $"Psiphon، تلاش {restarts + 1}";
					proc.Dispose(); await Task.Delay(1000, ct);
					if (!Spawn(ct)) return false;
					continue;
				}
				var t = await ProbeTraceAsync(Port, 7000, ct);
				if (t == null) continue;
				if (string.Equals(t.Loc, "IR", StringComparison.OrdinalIgnoreCase))
				{
					Stage = "خروجی ایران";
					if (++irHits >= 3) { Why = $"[{Err.ExitIran}] خروجی Psiphon ایران بود"; return false; }
					continue;
				}
				Trace = t; Took = sw.Elapsed; return true;
			}
			Why = $"[{Err.RaceFailed}] Psiphon از داخل {MethodTitle} در ۱۸۰ ثانیه وصل نشد";
		}
		catch (OperationCanceledException) { }
		return false;
	}

	/// <summary>موتور rah-outline: تعداد اتصال‌هایی که تا الان رد کرده (برای اثبات عبور ترافیک سیستم از موتور)؛ ‎-1 اگر جواب نداد.</summary>
	/// <summary>0.13.0-test3: client streams this tor carried since its control connection opened (TorControl); -1 = unknown.</summary>
	internal Task<long> TorStreamsAsync(CancellationToken ct) => Task.FromResult(torCtl?.Streams ?? -1);
	TorControl torCtl;
	internal async Task<long> OutlineConnsAsync(CancellationToken ct) => (await OutlineStats.GetAsync(HelperPort, 3000, ct))?.Conns ?? -1;
	readonly HashSet<int> socksSeen = new HashSet<int>();
	/// <summary>Colleague-3 review: cumulative distinct loopback TCP connections INTO this candidate's SOCKS port (sing-box → xray).
	/// ForeignExit (Fenix/Ghostunnel) has no engine stats API, so this is the positive «this engine carried it» proof; -1 = unreadable.</summary>
	internal Task<long> SocksConnsAsync(CancellationToken ct)
	{
		try
		{
			lock (socksSeen)
			{
				foreach (var c in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpConnections())
					if (c.RemoteEndPoint.Port == Port && System.Net.IPAddress.IsLoopback(c.RemoteEndPoint.Address)) socksSeen.Add(c.LocalEndPoint.Port);
				return Task.FromResult((long)socksSeen.Count);
			}
		}
		catch { return Task.FromResult(-1L); }
	}

	/// <summary>
	/// v0.10.6: ساخت پردازش زیر قفل؛ اگر مسابقه همزمان این روش را Dispose کرده باشد، پردازش تازه همان‌جا بسته می‌شود
	/// (قبلاً پردازشی که درست بعد از Dispose ساخته می‌شد زنده می‌ماند، پورت را نگه می‌داشت و مسابقهٔ بعد را خراب می‌کرد).
	/// </summary>
	/// <summary>v0.11.1: فقط اجرای پروسه (بدون آزمون): موتور aether، یا rah-outline برای بالادست NAT64 حالت ترکیبی.</summary>
	void StartBackground(CancellationToken ct)
	{
		// 0.12.0-free-route: hybrid «مستقیم» from a free config — pick + xray in the background (the hybrid engine retries its upstream)
		if (Free) { _ = Task.Run(async () => { try { if (!await RunFreeAsync(ct)) FreeLog?.Report("⚠ کانفیگ رایگان (بخش مستقیم ترکیبی) وصل نشد: " + Why); } catch { } }); return; }
		if (Ghost) { _ = Task.Run(async () => { try { if (!await RunGhostAsync(ct)) FreeLog?.Report("⚠ Ghostunnel (بخش مستقیم ترکیبی) وصل نشد: " + Why); } catch { } }); return; }
		if (!Outline) { Spawn(ct); return; }
		lock (pl) { if (!disposed && !ct.IsCancellationRequested) helper = new Proc(Paths.Engine("rah-outline.exe"), helperArgs, Name); }
	}

	bool Spawn(CancellationToken ct)
	{
		lock (pl)
		{
			if (disposed || ct.IsCancellationRequested) return false;
			proc = new Proc(Paths.Engine(exe), args, "aether-" + Name); Spawned = true;
			return true;
		}
	}

	/// <summary>
	/// v0.12.0 (حالت ترکیبی): موتور WARP (aether) که وسط نشست بسته شد دوباره اجرا می‌شود تا WARP در مسابقه و گرم بماند
	/// (موتور ترکیبی خودش هر ۲ ثانیه دوباره بررسی‌اش می‌کند). حداکثر ۲۰ بار برای هر موتور در یک نشست. نام موتورهای اجراشده.
	/// پردازش می‌سازد و taskkill صدا می‌زند؛ خارج از نخ رابط صدا زده شود.
	/// </summary>
	internal List<string> RespawnDeadWarps()
	{
		var r = new List<string>();
		if (warps == null || disposed) return r;
		foreach (var w in warps)
		{
			Proc deadWarp;
			lock (w.pl)
			{
				if (w.disposed || w.proc == null || !w.proc.Exited || w.respawns >= 20) continue;
				deadWarp = w.proc; w.proc = null;
				w.respawns++; // قبل از اجرا: اجرایی که خطا بدهد هم از سقف ۲۰ کم می‌کند
			}
			deadWarp.Dispose(); // outside lock (~8s worst)
			try { File.Copy(Path.Combine(Paths.Logs, $"aether-{w.Name}.log"), Path.Combine(Paths.Logs, $"aether-{w.Name}.prev.log"), true); } catch { }
			lock (w.pl)
			{
				if (w.disposed) continue;
				w.proc = new Proc(Paths.Engine(w.exe), w.args, "aether-" + w.Name);
				r.Add(w.Name);
			}
		}
		return r;
	}
	int respawns;

	/// <summary>
	/// 0.11.6 (ترمیم سریع بعد از شبکهٔ ضعیف): اجرای دوبارهٔ موتور(های) همین روش روی همان پورت‌ها، در حالی که TUN و sing-box
	/// بالا می‌مانند. موتوری که بعد از افت شبکه در backoff خودش گیر کرده یا اتصال‌های مرده نگه داشته، این‌طور در چند ثانیه با همان
	/// نشانی (--quick-reconnect) دوباره وصل می‌شود؛ اتصال‌های گیرکردهٔ برنامه‌ها هم بسته می‌شوند و بی‌درنگ از نو ساخته می‌شوند.
	/// لاگ قبلی هر موتور در *.prev.log می‌ماند. پردازش می‌سازد و taskkill صدا می‌زند؛ خارج از نخ رابط صدا زده شود.
	/// </summary>
	/// <param name="attempt">0.12.0-test: recovery try; 0 reuses the last good endpoint (--quick-reconnect), later tries rescan (EngineRecovery.RestartArgs)</param>
	internal void Restart(int attempt = 0)
	{
		Proc p, h;
		lock (pl) { if (disposed) return; p = proc; h = helper; proc = null; helper = null; }
		// Tor stability: the old control connection dies with the old tor (new cookie on respawn), and the
		// guard state goes too — the consensus cache stays (AvoidDiskWrites 0), so the restart bootstraps fast.
		if (Tor) { torCtl?.Dispose(); torCtl = null; foreach (var f in TorPlan.GuardStateFiles) try { File.Delete(Path.Combine(TorDir, "data", f)); } catch { } }
		var old = new List<IDisposable>(); if (p != null) old.Add(p); if (h != null) old.Add(h);
		var oldPids = new List<int>(); if (p != null) oldPids.Add(p.Pid); if (h != null) oldPids.Add(h.Pid); // 0.13.0-diag
		var dsw = Stopwatch.StartNew();
		bool disposeOk = Cleanup.DisposeAll(old, 8000); long disposeMs = dsw.ElapsedMilliseconds;
		if (warps != null) foreach (var w in warps) w.Restart(attempt);
		upstream?.Restart(attempt);
		FreeUp?.Restart(attempt); // 0.12.0-free-route
		GhostUp?.Restart(attempt);
		chainUp?.Restart(attempt); // Ghostunnel: واسط زنجیره‌ای هم با موتور اصلی برمی‌گردد (همان پورت SOCKS)
		args = EngineRecovery.RestartArgs(args, attempt);
		int waitPort = Outline ? HelperPort : Port; var wsw = Stopwatch.StartNew();
		bool portFree = Tunnel.WaitPortFree(waitPort, 3000); long waitMs = wsw.ElapsedMilliseconds;
		string owners = null; int killed = 0; bool freedAfterKill = false;
		if (!portFree)
		{
			// 0.13.0-portfix: the port is still held — a leftover of OUR engine (never another program) is killed with its tree, then a short wait.
			// Still busy → the new engine is not started on a held port; EngineRecovery's SOCKS check fails fast and the fresh race takes over.
			var own = PortOwners(waitPort); owners = RestartDiag.Owners(own);
			foreach (var id in RestartDiag.OwnEngineListeners(own, Proc.EngineNames, SelfPid)) { Proc.KillTree(id); killed++; }
			if (killed > 0) freedAfterKill = Tunnel.WaitPortFree(waitPort, 1500);
		}
		LastRestartDiag = RestartDiag.Line(waitPort, oldPids, disposeOk, disposeMs, portFree, waitMs, owners, killed, freedAfterKill);
		if (!portFree && !freedAfterKill) { PortHeld = true; return; }
		PortHeld = false;
		lock (pl)
		{
			if (disposed) return;
			if (Outline)
			{
				KeepLog(Name);
				helper = new Proc(Paths.Engine("rah-outline.exe"), helperArgs, Name);
			}
			if (!Outline && args != null || (Psiphon && args != null))
			{
				KeepLog("aether-" + Name);
				proc = new Proc(Paths.Engine(exe), args, "aether-" + Name);
			}
		}
	}
	/// <summary>0.13.0-diag: the last <see cref="Restart"/>'s log line (RestartDiag.Line); null before the first restart.</summary>
	internal volatile string LastRestartDiag;
	/// <summary>0.13.0-portfix: the last Restart left the engine port held by something it may not kill → no new engine was started.</summary>
	internal volatile bool PortHeld;
	static readonly int SelfPid = Process.GetCurrentProcess().Id;
	/// <summary>0.13.0-diag: (pid, process name or null) of each process listening on the port (netstat -ano), only asked when the port stayed busy.</summary>
	static List<KeyValuePair<int, string>> PortOwners(int port)
	{
		var r = new List<KeyValuePair<int, string>>();
		try
		{
			using var n = Process.Start(new ProcessStartInfo("netstat", "-ano -p TCP") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
			// debug: ReadToEnd before WaitForExit made the 3s cap unreachable if netstat hung
			var read = n.StandardOutput.ReadToEndAsync();
			if (!read.Wait(3000)) { try { n.Kill(); } catch { } return r; }
			string o = read.Result; n.WaitForExit(1000);
			foreach (var id in RestartDiag.ListenPids(o, port)) { string nm = null; try { using var q = Process.GetProcessById(id); nm = q.ProcessName; } catch { } r.Add(new KeyValuePair<int, string>(id, nm)); }
		}
		catch { }
		return r;
	}
	static void KeepLog(string n) { try { File.Copy(Path.Combine(Paths.Logs, n + ".log"), Path.Combine(Paths.Logs, n + ".prev.log"), true); } catch { } }

	/// <summary>0.11.6: خروجی UDP را می‌برد؟ پراکسی Psiphon فقط TCP است (WARP از داخل Psiphon، یعنی Reverse، UDP را با MASQUE می‌برد).</summary>
	/// 0.12.0-free-route: the Direct free-config exit relays through rah-outline (TCP only) → no UDP either.
	internal bool UdpOk => !(Psiphon && !Reverse) && !FreeBranch && !GhostBranch && !Tor && !Fenix && !Ghost; // 0.13.0: Tor SOCKS and the HTTPS proxy carry TCP only

	/// <summary>موتور این روش (بعد از برنده شدن) هنوز زنده است؟</summary>
	internal bool EngineAlive => (Outline
		? helper != null && !helper.Exited && (!Psiphon || (proc != null && !proc.Exited))
		: (proc != null && !proc.Exited) || (EngineSwapAt.HasValue && (DateTime.UtcNow - EngineSwapAt.Value).TotalSeconds < 15)) && (FreeUp == null || FreeUp.EngineAlive) && (GhostUp == null || GhostUp.EngineAlive) && (chainUp == null || chainUp.EngineAlive); // 0.12.0-free-route + واسط زنجیره‌ای Ghostunnel
	public void Dispose()
	{
		Proc p, h;
		lock (pl) { if (disposed) return; disposed = true; p = proc; h = helper; proc = null; helper = null; }
		try { fenixCts?.Cancel(); } catch { }
		p?.Dispose(); h?.Dispose(); torCtl?.Dispose();
		if (warps != null) foreach (var w in warps) w.Dispose();
		upstream?.Dispose(); FreeUp?.Dispose(); GhostUp?.Dispose(); chainUp?.Dispose();
	}
	/// <summary>v0.11.0: هنگام قطع، اتصال مستقیم با Ctrl+C بسته می‌شود تا ciadpi حافظهٔ «راه جواب‌داده برای هر سایت» را بنویسد.</summary>
	internal void StopGracefully()
	{
		Proc p, h;
		lock (pl) { if (disposed) return; disposed = true; p = proc; h = helper; proc = null; helper = null; }
		try { fenixCts?.Cancel(); } catch { }
		p?.Dispose(); torCtl?.Dispose();
		// v0.12.0: حالت ترکیبی هم با Ctrl+C بسته می‌شود: موتور پایان نشست (پاک شدن حافظهٔ هر سرویس) را در لاگ می‌نویسد و ciadpi حافظه‌اش را
		if (Direct || Hybrid) h?.StopGracefully(); else h?.Dispose();
		if (warps != null) foreach (var w in warps) w.Dispose();
		upstream?.Dispose(); FreeUp?.Dispose(); GhostUp?.Dispose(); chainUp?.Dispose();
	}
}


/// <summary>v0.11.0: وضعیت موتور rah-outline از SOCKS (CONNECT به rah-stats.invalid:1 → یک خط «ready=1 mode=nat64 gw=de conns=3 …»).</summary>
internal sealed class OutlineStats
{
	internal bool Ready; internal string Mode = "", Gw = ""; internal long Conns;
	/// <summary>v0.12.0 حالت ترکیبی: مسیر مستقیم/WARP گرم است (1/0)، تعداد IP تمیز گوگل، تعداد سرویس‌های به‌خاطرسپرده؛ ‎-1 = گزارش نشد.</summary>
	internal int HDirect = -1, HWarp = -1, HGoogle = -1, Mem = -1;
	internal string Wins = "";
	internal static OutlineStats Parse(string line)
	{
		if (line == null || !line.StartsWith("ready=")) return null;
		var o = new OutlineStats();
		foreach (var tok in line.Trim().Split(' '))
		{
			var kv = tok.Split(new[] { '=' }, 2); if (kv.Length != 2) continue;
			switch (kv[0])
			{
				case "ready": o.Ready = kv[1] == "1"; break; case "mode": o.Mode = kv[1]; break; case "gw": o.Gw = kv[1]; break; case "conns": long.TryParse(kv[1], out o.Conns); break;
				case "direct": int.TryParse(kv[1], out o.HDirect); break; case "warp": int.TryParse(kv[1], out o.HWarp); break;
				case "google": int.TryParse(kv[1], out o.HGoogle); break; case "mem": int.TryParse(kv[1], out o.Mem); break; case "wins": o.Wins = kv[1]; break;
			}
		}
		return o;
	}
	internal static async Task<OutlineStats> GetAsync(int port, int timeoutMs, CancellationToken ct)
	{
		using var c = new TcpClient();
		using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cts.CancelAfter(timeoutMs);
		using var reg = cts.Token.Register(() => { try { c.Close(); } catch { } });
		try
		{
			await c.ConnectAsync("127.0.0.1", port);
			var s = c.GetStream(); var b = new byte[512];
			await s.WriteAsync(new byte[] { 5, 1, 0 }, 0, 3);
			if (await s.ReadAsync(b, 0, 2) < 2) return null;
			byte[] host = Encoding.ASCII.GetBytes("rah-stats.invalid");
			var req = new List<byte> { 5, 1, 0, 3, (byte)host.Length }; req.AddRange(host); req.AddRange(new byte[] { 0, 1 });
			await s.WriteAsync(req.ToArray(), 0, req.Count);
			var sb = new StringBuilder(); int n;
			while (sb.Length < 2048 && (n = await s.ReadAsync(b, 0, b.Length)) > 0) sb.Append(Encoding.ASCII.GetString(b, 0, n));
			string all = sb.ToString();
			return all.Length > 10 && all[1] == (char)0 ? Parse(all.Substring(10)) : null;
		}
		catch { return null; }
	}
}

/// <summary>مسابقهٔ روش‌ها + sing-box TUN.</summary>
internal sealed class Tunnel : IDisposable
{
	Candidate active; Proc singBox;
	// field1 stability stage 2: the held TUN's sing-box, kept blocking (foreign closed, Iran direct) while a
	// fresh race runs under it — own engines dial direct by process path. Swapped only when the winner's TUN starts.
	static Proc blocker; static string blockerName;
	internal bool UnderBlocker;
	internal static bool BlockerHeld => blocker != null && !blocker.Exited;
	internal static void StopBlocker(IProgress<string> log)
	{
		var b = blocker; blocker = null; blockerName = null;
		if (b == null) return;
		try { b.StopGracefully(TunTeardown.StopWaitMs); } catch { }
		log?.Report("kill switch: TUN مسدودکننده برداشته شد");
	}
	// P0 recovery-resurrection fence: Dispose sets dead under tunGate; the sing-box spawn, StopTun and
	// Dispose itself all take tunGate, so a recovery that was cancelled mid-restart can never spawn a
	// sing-box (or restart an engine) behind a teardown/close that already disposed this Tunnel.
	volatile bool dead;
	internal bool Dead => dead;
	readonly object tunGate = new object();
	internal Candidate Active => active;
	internal bool Alive => ProcessHealth() == null;

	/// <summary>
	/// همهٔ روش‌ها هم‌زمان. 0.11.4-test: برنده دیگر «اولین وصل‌شده» نیست؛ مسابقهٔ دو مرحله‌ای RaceJudge (پینگ ۹ ثانیه، بعد آزمون
	/// تأخیر ۵٫۵ ثانیه‌ای سه نامزد برتر). در «خودکار» خروجی غیرایرانی (رفع تحریم) تا ۱٫۵ برابر کندتر هم برنده است.
	/// </summary>
	/// <summary>نتیجهٔ آخرین تشخیص IPv6 مسابقه.</summary>
	internal static volatile bool LastV6;

	/// <summary>
	/// v0.11.0: تشخیص IPv6 برای مسابقه، مقاوم در برابر لحظهٔ قطع/وصل Wi-Fi: تا ۲٫۵ ثانیه (هر نیم ثانیه) دنبال آدرس IPv6 سراسری می‌گردد؛
	/// اگر باز هم نبود، اتصال TCP کوتاه (۱٫۵ ثانیه) به سه مقصد IPv6 مستقل هم‌زمان امتحان می‌شود و یکی کافی است.
	/// </summary>
	internal static async Task<bool> DetectIPv6Async(CancellationToken ct, int maxMs = 4000)
	{
		// 0.11.5-test: در بودجهٔ مسابقه (جدول ScanLevel): نگاه‌های نیم‌ثانیه‌ای تا maxMs منهای آزمون اتصال، بعد آزمون اتصال
		int probeMs = Math.Min(1500, maxMs / 2);
		var sw0 = Stopwatch.StartNew();
		while (true)
		{
			if (HasIPv6()) return true;
			if (sw0.ElapsedMilliseconds + 500 > maxMs - probeMs) break;
			await Task.Delay(500, ct);
		}
		var probes = new[] { "2001:4860:4860::8888", "2620:fe::fe", "2001:67c:2960:6464::808:808" }.Select(a => Task.Run(async () =>
		{
			using var c = new TcpClient(AddressFamily.InterNetworkV6);
			try
			{
				var conn = c.ConnectAsync(System.Net.IPAddress.Parse(a), 443);
				return await Task.WhenAny(conn, Task.Delay(probeMs)) == conn && conn.Status == TaskStatus.RanToCompletion;
			}
			catch { return false; }
		})).ToList();
		while (probes.Count > 0)
		{
			var done = await Task.WhenAny(probes);
			probes.Remove(done);
			if (done.Status == TaskStatus.RanToCompletion && done.Result) return true;
		}
		return false;
	}

	/// <summary>نگاه لحظه‌ای: آدرس IPv6 سراسری (2000::/3) روی کارتی غیر از RahVPN.</summary>
	internal static bool HasIPv6()
	{
		try
		{
			return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
				.Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && !NetWatch.IsOurs(n))
				.SelectMany(n => n.GetIPProperties().UnicastAddresses)
				.Any(u => u.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && !u.Address.IsIPv6LinkLocal && !u.Address.IsIPv6SiteLocal
					&& !System.Net.IPAddress.IsLoopback(u.Address) && (u.Address.GetAddressBytes()[0] & 0xE0) == 0x20);
		}
		catch { return true; }
	}
	/// <summary>
	/// v0.10.6: هر مسابقه وضعیت کاملاً تازه دارد و تا همهٔ موتورهایش واقعاً بسته نشوند برنمی‌گردد.
	/// باگ 0.10.6: تایمر ۹۰ ثانیه (Task.Delay) به توکن لغو وصل بود؛ اگر توکن بیرونی لغو می‌شد (لغو، سقف ۴ دقیقه، یا جریان اتصال دیگری
	/// که هم‌زمان شروع شده بود) همان لحظه «[E102] زمان ۹۰ ثانیه تمام شد» و «۰ ثانیه — هنوز تلاش» چاپ می‌شد؛ و KillStrays مسابقهٔ دوم
	/// موتورهای مسابقهٔ اول را می‌کشت (همهٔ روش‌ها روی پورت‌های ثابت مشترک‌اند)، پس هیچ‌کدام وصل نمی‌شد.
	/// </summary>
	/// <summary>0.11.5-test: بستن بازنده‌های مسابقهٔ قبلی در پس‌زمینه (انتخاب روش منتظرش نمی‌ماند)؛ مسابقهٔ بعدی اول منتظر آن است.</summary>
	static Task pendingCleanup = Task.CompletedTask;
	/// <summary>0.11.5-test: نفرهای بعدی مسابقه (به ترتیب) که زنده نگه داشته می‌شوند تا اگر برنده پیش/پس از TUN رد شد، جایش بیایند (TunGate).</summary>
	internal readonly List<Candidate> Backups = new List<Candidate>();

	/// <summary>0.11.9: تعداد روش‌های آخرین مسابقه پیش از کنارگذاری (RouteCuts)؛ ۱ = روش ثابت بی‌جایگزین (کنارگذاری بی‌معناست).</summary>
	internal static volatile int LastRaceSize;

	internal async Task<Candidate> RaceAsync(Mode mode, IProgress<string> log, CancellationToken ct)
	{
		if (mode == Mode.Auto) mode = Mode.Foreign;
		ct.ThrowIfCancellationRequested();
		try { await Task.WhenAny(Task.WhenAll(pendingCleanup, Cleanup.Pending()), Task.Delay(15000, ct)); } catch (OperationCanceledException) { throw; } catch { } // 0.13.0-test2: every tracked disposal (E404)
		// 0.11.5-test: یک بودجهٔ کل از «اتصال» تا انتخاب روش (تنظیم «زمان اسکن»، جدول ScanLevel)؛ همهٔ حالت‌ها
		var clock = Stopwatch.StartNew();                 // ساعت یکنواخت همین مسابقه (نه DateTime مشترک)
		var budget = new RaceBudget(ScanLevel.For(Methods.ScanSeconds), Methods.ConnectSeconds, Methods.FullScan); // 0.11.6 exit-prefs: «نوع اتصال»
		Candidate.Level = budget.Level; Candidate.Picks = null;
		int strays = Proc.KillStrays(UnderBlocker);
		if (strays > 0) log.Report(Err.Note(Err.StraysKilled, $"{strays} پردازش"));
		// v0.10.6 fix2: هیچ مسابقه‌ای روی باقی‌ماندهٔ تونل قبلی شروع نمی‌شود — مگر مرحلهٔ ۲ زیر TUN مسدودکنندهٔ kill switch
		if (UnderBlocker) log.Report("kill switch مرحلهٔ ۲: مسابقهٔ تازه زیر TUN نگه‌داشته‌شده (ترافیک خارجی بسته، ایران مستقیم؛ موتورهای خودمان مستقیم وصل می‌شوند)");
		else EnsureClean(log);
		if (!File.Exists(Paths.Engine("aether.exe"))) throw new RahException(Err.EngineMissing, "aether.exe"); // Psiphon شاخه‌ها هم aether است
		if ((mode == Mode.Direct || mode == Mode.Hybrid) && !File.Exists(Paths.Engine("rah-outline.exe"))) throw new RahException(Err.EngineMissing, "rah-outline.exe");
		if ((mode == Mode.Direct || mode == Mode.Hybrid) && !File.Exists(Paths.Engine("ciadpi.exe"))) throw new RahException(Err.EngineMissing, "ciadpi.exe");
		if ((mode == Mode.Free || mode == Mode.SmartAi || mode == Mode.Fenix || mode == Mode.Ghostunnel || mode == Mode.Windscribe || mode == Mode.Proton || mode == Mode.Veilora) && !File.Exists(Paths.Engine("xray.exe"))) throw new RahException(Err.EngineMissing, "xray.exe"); // 0.12.0-free-configs; 0.13.0-fenix; کانفیگ رایگان هوشمند
		if (mode == Mode.Tor && !File.Exists(Paths.Engine(Path.Combine("tor", "tor.exe")))) throw new RahException(Err.TorMissing, @"tor\tor.exe"); // 0.13.0-tor
		Candidate.FreeLog = log;
		if (!File.Exists(Paths.Engine("sing-box.exe"))) throw new RahException(Err.EngineMissing, "sing-box.exe");
		var lv = budget.Level;
		log.Report($"زمان اسکن: {lv.Title}" + (budget.Total.HasValue ? $" — انتخاب روش حداکثر تا ثانیهٔ {budget.Total.Value.TotalSeconds:0}" : " — بدون سقف کلی (هر مرحله مهلت خودش را دارد)")
			+ $" • مهلت اتصال: {ConnectWait.Title(budget.ConnectWaitSec)} (تا ثانیهٔ {budget.GiveUpAt(mode).TotalSeconds:0})" + $" • نوع اتصال: {ScanKind.Title(budget.Full)}");
		// v0.11.0: IPv6 یک بار و با چند تلاش تشخیص داده می‌شود؛ 0.11.5: هم‌زمان با اسکن نشانی‌ها و در بودجهٔ جدول
		var v6Task = DetectIPv6Async(ct, (int)budget.DetectV6.TotalMilliseconds);
		// اسکن نشانی‌ها (همان نامزدهای همین حالت؛ کلیدهای لازم از ScanPlan.Inject، پس خودکار و هر روش دستی یکسان)
		HashSet<string> need; bool n64FallbackOnly = false;
		try
		{
			var planned = Candidate.For(mode, true);
			need = ScanPlan.Needed(planned.SelectMany(c => c.ScanItems), RoutePlan.Nat64Prefixes.Select(x => x.Cc));
			// 0.12.0-throttle: WireGuard on NAT64 only as MASQUE on NAT64's delayed fallback → its BPB scan waits for the primaries' scans
			n64FallbackOnly = planned.Any(c => c.BpbNat64Cc != null) && planned.Where(c => c.BpbNat64Cc != null).All(c => c.FallbackNote != null);
		}
		catch { need = new HashSet<string>(); }
		// 0.12.0-throttle: at most ScanGate.Cap fresh scans probe the link at once, in the mode's order; cached keys never wait (ScanGate)
		var gate = Candidate.Gate = new ScanGate(); Candidate.RaceClock = clock; Candidate.WsBoard = null; Candidate.Nat64Board = null;
		var plannedAll = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		Func<CancellationToken, Task<IDisposable>> Turn(string scanner) => async t => { await plannedAll.Task.ConfigureAwait(false); return await gate.EnterAsync(scanner, t).ConfigureAwait(false); };
		// 0.12.0-scan-window (field log 2026-12-21, 10 s: BPB / warpscout scans 11–14 s, pick at 9.5 s): a capped scan time gives each fresh scan a
		// window (ScanWindow) — it fits its size into it and hands endpoints to the engines as they pass / at its end; unlimited = none
		Func<int?> Window = () => ScanWindow.LeftMs(lv, clock.ElapsedMilliseconds);
		if (ScanWindow.DeliverByMs(lv) is int by) log.Report($"پنجرهٔ اسکن: اسکن‌های تازه (BPB، warpscout) نشانی‌ها را تا ثانیهٔ {by / 1000.0:0.0} به موتورها می‌دهند و بعد برای حافظهٔ همین شبکه ادامه می‌دهند");
		// 0.13.0-test2 (S2): every endpoint scanner of this race runs on scanCts, cancelled at the pick (or when the race ends) — before, the
		// scans kept probing the same physical link for up to 150 s after «connected» and made the watchdog's probes fail under that load
		var scanCts = CancellationTokenSource.CreateLinkedTokenSource(ct); var sct = scanCts.Token;
		// 0.12.0-test: WireGuard endpoints come from BPB-Warp-Scanner (BpbWarpScan) instead of the app's handshake scan «wg4».
		// Cached per network → instant; otherwise the scan runs in the background and only the WireGuard engines wait for it.
		Candidate.Bpb = null; Candidate.BpbFirst = null;
		if (need.Contains("wg4") && File.Exists(Paths.Engine("xray.exe")))
		{
			need.Remove("wg4");
			BpbWarpScan.Start = (x, a, n) => new Proc(x, a, n);
			var cachedBpb = Candidate.FreshScan ? null : BpbWarpScan.Cached(NetWatch.UplinkId);
			int bpbCount = BpbWarp.CountFor(lv);
			gate.Plan(ScanGate.Bpb, ScanGate.Priority(ScanGate.Bpb, mode));
			var bpbFirst = new TaskCompletionSource<BpbWarpScan.Outcome>(TaskCreationOptions.RunContinuationsAsynchronously); Candidate.BpbFirst = bpbFirst.Task;
			Candidate.Bpb = Task.Run(async () => { try { return await BpbWarpScan.RunAsync(Paths.Engine("xray.exe"), NetWatch.UplinkId, bpbCount, Candidate.FreshScan, sct, turn: Turn(ScanGate.Bpb), window: Window, onEarly: e => bpbFirst.TrySetResult(e)); } finally { gate.Done(ScanGate.Bpb); } });
			_ = Candidate.Bpb.ContinueWith(t => bpbFirst.TrySetResult(t.Status == TaskStatus.RanToCompletion ? t.Result : null), TaskScheduler.Default); // no early hand-over → the whole scan
			_ = Candidate.Bpb.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) foreach (var line in t.Result.Lines) log.Report(line); }, TaskScheduler.Default);
			log.Report(cachedBpb != null ? $"BPB-Warp-Scanner: نشانی‌های WireGuard این شبکه از اسکن قبلی ({cachedBpb.Ranked.Count} نشانی، بدون اسکن تازه)"
				: $"BPB-Warp-Scanner: اسکن {bpbCount} نشانی WireGuard با نویز UDP ({BpbWarp.NoiseType} {BpbWarp.NoisePacket} بایت، {BpbWarp.NoiseDelay} میلی‌ثانیه ×{BpbWarp.NoiseCount}) و آزمون تأخیر واقعی (Xray)");
		}
		// 0.12.0-test: WireGuard over NAT64 («wg-nat64-<cc>») on BPB endpoints too: the same BPB method with its endpoints embedded in each
		// gateway's /96, one xray for all gateways (BpbWarpScan.RunNat64Async), cached per network + gateway; needs IPv6 (v6Task).
		Candidate.BpbNat64 = null;
		var n64Ccs = need.Where(k => k.StartsWith("wg-nat64-")).Select(k => k.Substring("wg-nat64-".Length)).ToList();
		if (n64Ccs.Count > 0 && File.Exists(Paths.Engine("xray.exe")))
		{
			foreach (var cc in n64Ccs) need.Remove("wg-nat64-" + cc);
			BpbWarpScan.Start = (x, a, n) => new Proc(x, a, n);
			var gws = RoutePlan.Nat64Prefixes.Where(g => n64Ccs.Contains(g.Cc)).ToList();
			int perGw = BpbPlan.Nat64Count(lv, gws.Count);
			string n64Net = NetWatch.UplinkId; bool n64Fresh = Candidate.FreshScan;
			gate.Plan(ScanGate.BpbNat64, ScanGate.Priority(ScanGate.BpbNat64, mode), n64FallbackOnly);
			var n64Board = Candidate.Nat64Board = new ScanBoard<BpbWarpScan.Outcome>();
			Candidate.BpbNat64 = Task.Run(async () =>
			{
				try { return await BpbWarpScan.RunNat64Async(Paths.Engine("xray.exe"), n64Net, gws, perGw, n64Fresh, v6Task, sct, turn: Turn(ScanGate.BpbNat64), onGateway: (cc, o) => n64Board.Set(cc, o), window: Window); }
				finally { gate.Done(ScanGate.BpbNat64); n64Board.Close(); }
			});
			_ = Candidate.BpbNat64.ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion) foreach (var line in t.Result.Lines) log.Report(line); }, TaskScheduler.Default);
			log.Report($"BPB-Warp-Scanner: WireGuard روی NAT64 ({string.Join("، ", gws.Select(g => g.Cc))}) با همان روش BPB — {perGw} نشانی داخل /96 هر دروازه" + (n64Fresh ? " (اسکن تازه)" : " (اول حافظهٔ همین شبکه)"));
		}
		// 0.12.0-test: MASQUE over HTTP/2 endpoints come from warpscout (WarpscoutScan) instead of the app's TCP+TLS scan «masque4» /
		// «masque-nat64-<cc>». Cached per network and key → instant; otherwise warpscout scans in the background and only the MASQUE
		// engines wait for it (WarpscoutPlan.WaitMs).
		Candidate.Ws = null;
		var wsKeys = need.Where(WarpscoutPlan.IsKey).ToList();
		if (wsKeys.Count > 0 && File.Exists(Paths.Engine(WarpscoutPlan.Exe)))
		{
			foreach (var k in wsKeys) need.Remove(k);
			WarpscoutScan.Adopt = p => Job.Add(p);
			var wsJobs = WarpscoutScan.Jobs(wsKeys, RoutePlan.Nat64Prefixes);
			int wsSample = WarpscoutPlan.SampleFor(lv);
			string wsNet = NetWatch.UplinkId; bool wsFresh = Candidate.FreshScan;
			gate.Plan(ScanGate.Warpscout, ScanGate.Priority(ScanGate.Warpscout, mode));
			var wsBoard = Candidate.WsBoard = new ScanBoard<WarpscoutScan.KeyResult>();
			Candidate.Ws = Task.Run(async () =>
			{
				try { return await WarpscoutScan.RunAsync(Paths.Engine(WarpscoutPlan.Exe), wsNet, wsJobs, wsSample, WarpscoutPlan.ScanCapMs(lv), wsFresh, v6Task, sct, Turn(ScanGate.Warpscout), kr => wsBoard.Set(kr.Key, kr), Window); }
				finally { gate.Done(ScanGate.Warpscout); wsBoard.Close(); }
			});
			_ = Candidate.Ws.ContinueWith(t =>
			{
				if (t.Status != TaskStatus.RanToCompletion) return;
				foreach (var line in t.Result.Lines) log.Report(line);
				t.Result.SniSearch?.ContinueWith(s => log.Report(s.Status == TaskStatus.RanToCompletion && s.Result != null
					? $"warpscout find-sni: SNI {s.Result} passes this network → the next connect scans MASQUE with it"
					: "warpscout find-sni: no SNI got a MASQUE endpoint through on this network"), TaskScheduler.Default);
			}, TaskScheduler.Default);
			log.Report($"warpscout {WarpscoutPlan.Version}: MASQUE ({WarpscoutPlan.Proto}) endpoints for {string.Join(", ", wsJobs.Select(j => j.Key))} — in-tunnel check (-P), "
				+ $"{WarpscoutPlan.Targets(wsSample)} endpoints, SNI {WarpscoutScan.SniFor(wsNet)}" + (wsFresh ? " (fresh scan)" : " (this network's cache first)"));
		}
		plannedAll.TrySetResult(true); // every scanner of this race is planned: turns are handed out from here
		var scanTask = EndpointScan.RunAsync(need, RoutePlan.Nat64Prefixes, lv, ct);
		bool v6 = LastV6 = await v6Task;
		try
		{
			if (await Task.WhenAny(scanTask, Task.Delay(lv.ScanMs + 700, ct)) == scanTask)
			{
				var sr = scanTask.Result; Candidate.Picks = sr.Picks;
				// 0.12.0-test: cached BPB best also feeds the WireGuard outer hop of «WARP in WARP» (gool-classic --wiw-outer)
				if (Candidate.Bpb != null && Candidate.Bpb.IsCompleted && Candidate.Bpb.Status == TaskStatus.RanToCompletion && Candidate.Bpb.Result.Usable
					&& ScanPlan.Ep.Parse(Candidate.Bpb.Result.Ranked[0].Endpoint) is ScanPlan.Ep bb) sr.Picks.Best["wg4"] = bb;
				foreach (var line in sr.Lines) log.Report(line);
			}
			else log.Report("اسکن نشانی‌ها در مهلتش تمام نشد؛ موتورها خودشان اسکن می‌کنند");
		}
		catch (OperationCanceledException) { throw; }
		catch (Exception ex) { log.Report("اسکن نشانی‌ها: " + ex.GetType().Name); }
		var all = Candidate.For(mode, v6);
		// 0.11.9 fix (E301 میدانی): روشی که مسیر خارجش همین تازگی قطع شد (DropDiag Route) ۱۰ دقیقه روی همین شبکه کنار می‌رود (RouteCuts)؛
		// همه کنار رفته = همه اجرا (هرگز بی‌اتصال)؛ مسابقهٔ تک‌روشی دست نمی‌خورد
		LastRaceSize = all.Count;
		{
			var cutNow = RouteCuts.Shared.Active(NetWatch.UplinkId, RouteCuts.Now);
			var kept = RouteCuts.Filter(all, c => c.Name, cutNow, out var skipped, out bool allCut);
			if (skipped.Count > 0)
			{
				log.Report($"مسیر خارج این روش‌ها تازه قطع شد (عیب‌یابی E301) → در این مسابقه اجرا نمی‌شوند (تا {RouteCuts.CooldownSec / 60:0} دقیقه): " + string.Join("، ", skipped));
				foreach (var c in all.Where(c => !kept.Contains(c))) { try { c.Dispose(); } catch { } }
			}
			else if (allCut) log.Report("مسیر خارج همهٔ روش‌های این حالت تازه قطع شده بود → همه دوباره امتحان می‌شوند (بی‌اتصال نمی‌مانید)");
			all = kept;
		}
		// 0.13.0-test2 (C1): Auto runs at most MethodHistory.MaxConcurrent methods at once — this network's past winners first, then quick
		// starters (scanned endpoint / Psiphon), delayed fallbacks last; the rest wait and start one by one as running methods fail
		var queued = new List<Candidate>();
		if (mode == Mode.Foreign && all.Count > MethodHistory.MaxConcurrent)
		{
			var pre = all.Select((c, i) => (c, i)).OrderBy(x => x.c.FallbackNote != null ? 1 : 0)
				.ThenBy(x => StartPlan.Wave(new StartPlan.Item(x.c.Name, x.c.PeerNote != null, x.c.Outline, x.c.Delay))).ThenBy(x => x.i).Select(x => x.c).ToList();
			var order = MethodHistory.Rank(pre.Select(c => c.Name).ToList(), WinLines(), NetWatch.UplinkId);
			var byName = pre.GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First());
			var split = MethodHistory.Split(order.Select(n => byName[n]).ToList(), true);
			all = split.Now; queued = split.Queue;
			log.Report($"خروجی غیرایرانی: حداکثر {MethodHistory.MaxConcurrent} روش هم‌زمان (اول روش‌هایی که روی این شبکه وصل شده‌اند)؛ در صف: " + string.Join("، ", queued.Select(c => c.Name)));
		}
		if (all.Count == 0)
			throw new RahException(mode == Mode.Psiphon ? Err.PsiphonMissing : Err.NoCandidates,
				mode == Mode.Direct && !v6 ? "راه خروج «NAT64» بدون IPv6 اجرا نمی‌شود؛ «Psiphon» یا «خودکار» را انتخاب کنید" : mode.ToString());
		if (mode == Mode.Direct && !v6 && all.Any(c => c.Outline && !c.Pure && !c.Hybrid))
			log.Report("اینترنت IPv6 ندارد؛ شاخهٔ NAT64 اتصال مستقیم اجرا نمی‌شود و فقط شاخهٔ Psiphon مسابقه می‌دهد.");
		// 0.11.6 رفع E102 زیر بار: موج‌های شروع (StartPlan) — اول روش‌های با نشانی اسکن‌شده و Psiphon ساده، بعد بقیه
		var starts = StartPlan.Delays(all.Select(c => new StartPlan.Item(c.Name, c.PeerNote != null, c.Outline, c.Delay)).ToList());
		// 0.12.0-throttle: a delayed fallback's clock starts when its primaries' scans are done (FallbackClock), not at the race start
		foreach (var c in all.Where(c => c.FallbackNote != null))
		{
			c.Primaries = all.Where(p => p.FallbackNote == null).ToList();
			c.FallbackCapSec = (ScanGate.MaxWaitMs + WarpscoutPlan.WaitMs(lv)) / 1000.0;
		}
		foreach (var c in all) c.StartAfter(starts[c.Name]);
		await WaitPortsFreeAsync(all, log, ct);
		if (all.Any(c => c.Nat64 && !c.Outline) && !v6)
			log.Report("⚠ " + Err.Note(Err.NoIPv6, "روش‌های NAT64 احتمالاً وصل نمی‌شوند (اینترنت همراه معمولاً IPv6 دارد)"));
		log.Report($"اجرای هم‌زمان {all.Count} روش (حالت {mode}{(Candidate.FreshScan ? "، اسکن تازه" : "")}، ثانیهٔ {clock.Elapsed.TotalSeconds:0.0}): "
			+ string.Join("، ", all.Select(c => (c.PeerNote != null ? $"{c.Name} [{c.PeerNote}]" : c.Name) + (c.Delay > 0 ? $" (+{c.Delay} ث)" : ""))));
		// 0.11.5-test رفع E102: هر موتور تا ۲ نخ thread pool مسدود نگه می‌دارد (خواندن خروجی در .NET Framework)؛ پیش از اجرا کافی شود
		PoolTune.Ensure(all.Count + all.Count(c => c.Outline) * 2 + (all.Any(c => c.Hybrid) ? 8 : 0));
		var race = CancellationTokenSource.CreateLinkedTokenSource(ct);
		var tasks = all.ToDictionary(c => c.RunAsync(race.Token), c => c);
		var started = new List<Candidate>(all); // 0.13.0-test2: + queued methods started later (cleanup covers every started one)
		var pending = tasks.Keys.ToList();
		Candidate winner = null;
		TimeSpan deadline = budget.GiveUpAt(mode, started.Concat(queued).Any(c => c.Fenix || c.Ghost)), selectBy = budget.ConnectDeadline(mode); bool overNoted = false; // debug5c: ready Fenix/Ghost in Auto/Foreign → 150 s absolute (Android raceDeadline)
		var cancelled = Task.Delay(Timeout.Infinite, ct);
		var fbNoted = new HashSet<string>(); var lastProgress = TimeSpan.Zero; double nextQueueAt = MethodHistory.QueueAgeSec; // axis6 E120: queue aging
		// 0.11.6 exit-prefs: ترجیح خروجی خارجی در خودکار و در «اتصال مستقیم» با راه خروج «خودکار»
		var judge = new RaceJudge(RaceJudge.PrefersForeign(mode, Methods.DirectBranch, Methods.AutoStylePick), budget, RaceJudge.PsiphonHandicap(mode, Methods.DirectBranch, Methods.AutoStylePick), false); // 0.11.9: حاشیهٔ ۶۰٪ سایفون مستقیم جز با انتخاب صریح کاربر
		var byEntry = new Dictionary<RaceJudge.Entry, Candidate>();
		var pings = new Dictionary<RaceJudge.Entry, RaceProbe.PingProbe>();
		var early = new List<Candidate>(); var earlyJobs = new List<Task>(); // موتورهایی که پیش از انتخاب بسته شدند (پهنای باند مرحلهٔ ۲ را نگیرند)
		void Drop(List<Candidate> l) { if (l.Count == 0) return; early.AddRange(l); earlyJobs.Add(Cleanup.Background(l, 15000)); }
		try
		{
			while (pending.Count > 0)
			{
				ct.ThrowIfCancellationRequested();
				var p1 = judge.Phase1End;
				var until = p1.HasValue && p1.Value < deadline ? p1.Value : deadline;
				var left = until - clock.Elapsed;
				if (!overNoted && judge.Entries.Count == 0 && budget.Total.HasValue && clock.Elapsed >= selectBy)
				{
					overNoted = true;
					log.Report($"⚠ تا سقف {budget.Total.Value.TotalSeconds:0} ثانیه هیچ روشی وصل نشد (اینترنت کند)؛ تا ثانیهٔ {deadline.TotalSeconds:0} منتظر اولین اتصال می‌مانم و همان را بی‌درنگ انتخاب می‌کنم");
				}
				if (left <= TimeSpan.Zero)
				{
					if (judge.Entries.Count == 0)
					{
						log.Report($"[{Err.RaceFailed}] زمان {deadline.TotalSeconds:0} ثانیه تمام شد؛ این روش‌ها روی اینترنت شما وصل نشدند: " + string.Join("، ", pending.Select(t => tasks[t].Name))
							+ (budget.Total.HasValue ? $" (زمان اسکن {lv.Title}؛ با گزینهٔ بلندتر فرصت بیشتری دارند)" : ""));
						// آخرین خط لاگ هر موتور: چرا وصل نشد (اسکن، پایهٔ ذخیره‌شده، Psiphon…) — برای گزارش کاربر
						foreach (var t in pending) { var x = tasks[t]; var l = Tunnel.LastLines(x.LogName, 1); if (l.Length > 0) log.Report($"   {x.Name}: {(l.Length > 160 ? l.Substring(l.Length - 160) : l)}"); }
						// 0.11.5: آزمون‌های خود برنامه از داخل SOCKS هر روش (تعداد و آخرین نتیجه) — برای جدا کردن «موتور وصل نشد» از «برنامه نفهمید»
						log.Report("   " + PoolTune.Describe());
						foreach (var t in pending) { var x = tasks[t]; log.Report($"   {x.Name}: آزمون trace برنامه {x.Probes}/{x.ProbeStarts} بار، حلقه t={x.LoopAt:0.0}s، اکنون t={x.Age:0.0}s، آخرین: {x.LastProbe ?? "هیچ"}"); }
						// v0.11.1: aether با دروازهٔ بسته خارج نمی‌شود؛ علت هر موتور WARP از لاگ خودش (E119–E122)
						foreach (var t in pending)
						foreach (var x in tasks[t].WarpDiagTargets)
						{
							if (!x.Spawned) continue; // still waiting for its scan/wave: the log file is a previous race's
							var d = RoutePlan.WarpDiag(Tunnel.LastLines(x.LogName, 80).Split(new[] { " | " }, StringSplitOptions.None), x.Name, x.OnWs, x.PeerDropped, NetWatch.ForeignVpnName());
							if (d.HasValue) log.Report($"✗ {x.Name}: " + Err.Note(d.Value.Code, d.Value.Detail));
						}
					}
					break;
				}
				// axis6 E120: nobody connected and the running engines are not exiting (blocked WARP gateways retry inside
				// aether) — start one queued method per QueueAgeSec, else the queue never runs in a failing race
				if (MethodHistory.QueueDue(clock.Elapsed.TotalSeconds, nextQueueAt, judge.Entries.Count, queued.Count) && !race.IsCancellationRequested)
				{
					nextQueueAt += MethodHistory.QueueAgeSec;
					var nx = queued[0]; queued.RemoveAt(0); started.Add(nx);
					nx.StartAfter(0); var nt = nx.RunAsync(race.Token); tasks[nt] = nx; pending.Add(nt);
					log.Report($"↪ {nx.Name} از صف شروع شد (ثانیهٔ {clock.Elapsed.TotalSeconds:0}، هنوز هیچ روشی وصل نشده)");
				}
				// v0.11.2: جایگزین‌های تأخیری (WireGuard روی NAT64 برای MASQUE روی NAT64) لحظهٔ شروعشان در لاگ می‌آید
				foreach (var t in pending)
				{
					var x = tasks[t];
					if (x.FallbackNote != null && !fbNoted.Contains(x.FallbackNote) && x.FallbackStarted) { fbNoted.Add(x.FallbackNote); log.Report("↪ " + x.FallbackNote); }
				}
				var tick = left < TimeSpan.FromSeconds(10) ? left : TimeSpan.FromSeconds(10);
				// 0.12.0-throttle: a fallback starts when its primaries' scans are done + its delay (not a fixed second): look every 0.5 s
				bool fbWatch = pending.Any(t => tasks[t].FallbackNote != null && !fbNoted.Contains(tasks[t].FallbackNote)) && tick > TimeSpan.FromMilliseconds(500);
				if (fbWatch) tick = TimeSpan.FromMilliseconds(500);
				if (queued.Count > 0 && judge.Entries.Count == 0 && tick > TimeSpan.FromSeconds(5)) tick = TimeSpan.FromSeconds(5); // axis6: notice QueueDue promptly
				// تایمرها به توکن وصل نیستند؛ لغو با یک Task جدا فهمیده می‌شود تا هرگز «زمان تمام شد» کاذب چاپ نشود
				var wait = Task.Delay(tick);
				var done = await Task.WhenAny(pending.Cast<Task>().Append(wait).Append(cancelled));
				if (done == cancelled) break;
				if (done == wait)
				{
					if (fbWatch && clock.Elapsed < lastProgress + TimeSpan.FromSeconds(10)) continue; // no «still trying» line every 0.5 s
					lastProgress = clock.Elapsed;
					if (clock.Elapsed < until && judge.Entries.Count == 0)
						log.Report($"… {clock.Elapsed.TotalSeconds:0} ثانیه — هنوز تلاش: " + string.Join("، ", pending.Select(t => tasks[t]).Select(x => x.Stage == null ? x.Name : $"{x.Name} ({x.Stage})")));
					continue;
				}
				var dt = (Task<bool>)done;
				pending.Remove(dt);
				var c = tasks[dt];
				bool okc; try { okc = await dt; } catch (Exception ex) { okc = false; c.Why ??= $"[{Err.EngineExited}] {ex.GetType().Name}: {ex.Message}"; }
				if (!okc)
				{
					log.Report($"✗ {c.Name}: {c.Why ?? "وصل نشد"}");
					// 0.13.0-test2: a slot is free → the next queued method starts now (Auto cap)
					if (queued.Count > 0 && !race.IsCancellationRequested)
					{
						var nx = queued[0]; queued.RemoveAt(0); started.Add(nx);
						nx.StartAfter(0); var nt = nx.RunAsync(race.Token); tasks[nt] = nx; pending.Add(nt);
						log.Report($"↪ {nx.Name} از صف شروع شد (جای {c.Name})");
					}
					continue;
				}
				log.Report($"✓ {c.Name} در {c.Took.TotalSeconds:0} ثانیه وصل شد ({c.Trace.Loc}، {c.Trace.Colo}، ثانیهٔ {clock.Elapsed.TotalSeconds:0.0} از «اتصال»)" + RoutePlan.RaceNote(c.Outline, c.Psiphon, c.Nat64Active, c.Gateway)
					+ (c.FallbackNote != null ? " — جایگزین خودکار" : "") + (c.PeerNote != null ? $" [نشانی اسکن: {c.PeerNote}]" : ""));
				if (c.Notice != null) log.Report("⚠ " + c.Notice);
				bool firstOne = judge.Entries.Count == 0;
				// 0.11.6: «خارجی» از خروجی واقعی همین اتصال (loc)، نه فقط برچسب روش
				var en = judge.Connected(c.Name, RaceJudge.IsForeignExit(c.Foreign, c.Trace?.Loc), clock.Elapsed, c.Trace?.IsWarp == true);
				byEntry[en] = c;
				pings[en] = RaceProbe.StartPing(c.Port, ct); // پینگ همان لحظهٔ وصل شدن، هم‌زمان با بقیهٔ مسابقه
				if (firstOne && pending.Count > 0)
					log.Report($"مرحلهٔ ۱ (پینگ): تا ثانیهٔ {judge.Phase1End.Value.TotalSeconds:0} روش‌های دیگر هم فرصت دارند");
				// 0.12.0-conn-time: a second family connected → phase 1 ends earlier to leave room for phase 2 (full scan / pick floor)
				else if (!firstOne && pending.Count > 0 && p1.HasValue && judge.Phase1End.Value < p1.Value - TimeSpan.FromMilliseconds(50))
					log.Report($"مرحلهٔ ۱: روش خانوادهٔ دیگری هم وصل شد؛ مرحلهٔ ۱ تا ثانیهٔ {Math.Max(judge.Phase1End.Value.TotalSeconds, clock.Elapsed.TotalSeconds):0} (جای مرحلهٔ ۲ برای مقایسه)");
			}
			if (judge.Entries.Count > 0 && !ct.IsCancellationRequested)
			{
				// پایان مرحلهٔ ۱: روش‌های هنوز وصل‌نشده کنار می‌روند (پهنای باند آزمون مرحلهٔ ۲ را نگیرند)
				race.Cancel();
				var stillPending = pending.Select(t => tasks[t]).ToList();
				if (stillPending.Count > 0)
				{
					log.Report($"مرحلهٔ ۱ در ثانیهٔ {clock.Elapsed.TotalSeconds:0} تمام شد؛ این روش‌ها تا این لحظه وصل نشدند و کنار رفتند: " + string.Join("، ", stillPending.Select(x => x.Name)));
					Drop(stillPending);
				}
				int groups = judge.Entries.Select(e => e.Group).Distinct().Count();
				var plan = budget.After(clock.Elapsed, Math.Min(groups, budget.Finalists), judge.Entries.Count);
				// هر انتظار این بخش به باقی‌ماندهٔ بودجه بسته است (سقف سخت؛ چندورودی: کف صبر پینگ)
				var hard = CancellationTokenSource.CreateLinkedTokenSource(ct);
				var hardLeft = budget.HardLeft(clock.Elapsed, judge.Entries.Count);
				if (budget.Total.HasValue) hard.CancelAfter(hardLeft);
				try { await Task.WhenAny(Task.WhenAll(pings.Values.Select(p => p.Task)), Task.Delay(Math.Max((int)plan.PingWait.TotalMilliseconds, judge.Entries.Count >= 2 ? 1200 : 0), hard.Token)); } catch (OperationCanceledException) { }
				// 0.12.0-throttle: a ping still in flight (no ping wait left after the scan-time cap) is «not measured», not «no answer»
				foreach (var kv in pings) kv.Key.Ping = RaceJudge.PingResult(kv.Value.Task.Status == TaskStatus.RanToCompletion, kv.Value.Task.Status == TaskStatus.RanToCompletion ? kv.Value.Task.Result : kv.Value.Best);
				if (judge.Entries.Count >= 2)
					log.Report("پینگ: " + string.Join("، ", judge.Entries.OrderBy(e => e.Ping < 0 ? int.MaxValue : e.Ping).Select(e => $"{e.Name} {RaceJudge.PingText(e.Ping) ?? Latency.Format(e.Ping)}")));
				var finalists = judge.PickFinalists();
				var losers = judge.Entries.Where(e => !finalists.Contains(e)).Select(e => byEntry[e]).ToList();
				Drop(losers);
				if (finalists.Count == 1 || !plan.Phase2)
				{
					// 0.11.6: بدون مرحلهٔ ۲ هم ترجیح خروجی خارجی در خودکار (PingWinner)
					var pw = judge.PingWinner(finalists);
					winner = byEntry[pw];
					Backups.AddRange(finalists.Where(e => e != pw).Take(2).Select(e => byEntry[e]));
					if (finalists.Count > 1) log.Report("⚠ برای آزمون تأخیر و پهنای باند وقت نماند؛ بهترین پینگ انتخاب شد");
				}
				else
				{
					int dMs = (int)plan.Delay.TotalMilliseconds, bMs = (int)plan.Bandwidth.TotalMilliseconds;
					log.Report($"مرحلهٔ ۲ (آزمون تأخیر HTTPS {dMs / 1000.0:0.#} ثانیه، بعد دانلود {RaceJudge.BwBytes / 1000} کیلوبایت تا {bMs / 1000.0:0.#} ثانیه): " + string.Join("، ", finalists.Select(e => e.Name)));
					// 0.13.0-test2 (C1): the light HTTPS delay tests run side by side, the 256 KB downloads one finalist at a time (each gets
					// its share of the bandwidth time) — before, every finalist downloaded at once over the same weak link and they slowed each other
					var delays = finalists.ToDictionary(e => e, e => Task.Run(() => RaceProbe.DelayTestAsync(byEntry[e].Port, dMs, hard.Token)));
					var bws = new System.Collections.Concurrent.ConcurrentDictionary<RaceJudge.Entry, (long Bytes, int Ms)>();
					int slice = RaceJudge.BwSliceMs(bMs, finalists.Count);
					var phase2 = Task.Run(async () =>
					{
						try { await Task.WhenAll(delays.Values); } catch { }
						foreach (var e in finalists) { if (hard.IsCancellationRequested) break; try { bws[e] = await RaceProbe.BandwidthAsync(byEntry[e].Port, slice, hard.Token); } catch { } }
					});
					var cap = budget.Total.HasValue ? budget.Left(clock.Elapsed) : plan.Delay + plan.Bandwidth + TimeSpan.FromSeconds(3);
					try { await Task.WhenAny(phase2, Task.Delay(cap, ct)); } catch (OperationCanceledException) { }
					foreach (var kv in delays)
					{
						var d = kv.Value.Status == TaskStatus.RanToCompletion ? kv.Value.Result : new List<int>();
						if (bws.TryGetValue(kv.Key, out var b)) judge.Scored(kv.Key, d, b.Bytes, b.Ms);
						else judge.Scored(kv.Key, d, 0, slice);
					}
					foreach (var e in finalists)
						log.Report(e.Stable ? $"   {e.Name}: میانه {Latency.Format(e.Median)}، موفق {e.Ok} از {e.Total}، دانلود {e.KBps:0} کیلوبایت بر ثانیه ({e.BwBytesGot / 1000} کیلوبایت در {e.BwMs / 1000.0:0.0} ثانیه)، امتیاز {e.Score:0} (تأخیر {e.DelayPart:0} + پهنای باند {e.BwPart:0})" + (RaceJudge.Unstable(e.Name) && RaceJudge.PsiphonHandicap(mode, Methods.DirectBranch) ? $" — سایفون مستقیم: فقط با امتیاز دست‌کم {RaceJudge.PsiphonPhase2Margin * 100:0}٪ بهتر از بهترین روش دیگر برنده می‌شود" : "")
							: $"   {e.Name}: ناپایدار (موفق {e.Ok} از {e.Total}، دانلود {e.KBps:0} کیلوبایت بر ثانیه)");
					hard.Cancel(); // هر سنجش نیمه‌کاره همین‌جا تمام می‌شود
					var w = judge.Winner(finalists);
					if (judge.PsiphonHeldBack != null) log.Report($"   {judge.PsiphonHeldBack.Name} امتیاز بهتری داشت ولی کمتر از {RaceJudge.PsiphonPhase2Margin * 100:0}٪ بهتر از بهترین روش دیگر بود؛ کنار رفت");
					if (!w.Stable) log.Report("⚠ آزمون تأخیر روی هیچ نامزدی پایدار نبود؛ بهترین پینگ انتخاب شد");
					winner = byEntry[w]; winner.RaceKBps = w.KBps;
					Backups.AddRange(finalists.Where(e => e != w).OrderBy(e => e.Stable ? 0 : 1).ThenBy(e => e.Score).ThenBy(e => e.Ping < 0 ? int.MaxValue : e.Ping).Take(2).Select(e => byEntry[e]));
				}
				// 0.12.0-conn-time (field log 2026-12-21: full scan + 10 s picked at 6.5 s): the pick is never made before the scan time in
				// «اسکن کامل تا زمان تعیین‌شده», nor before second 10 with «خودکار (حداقل ۱۰ ثانیه)»; nothing connected until then = picked at once
				var holdPick = budget.HoldBeforePick(clock.Elapsed);
				if (holdPick > TimeSpan.Zero)
				{
					log.Report($"انتخاب تا ثانیهٔ {budget.PickNotBefore.TotalSeconds:0.#} نگه داشته می‌شود ({(budget.Full && budget.Total.HasValue ? "نوع اتصال: " + ScanKind.Title(true) : "مهلت اتصال: " + ConnectWait.Title(budget.ConnectWaitSec))})");
					try { await Task.Delay(holdPick, ct); } catch (OperationCanceledException) { }
				}
				log.Report($"انتخاب: {winner.Name} در ثانیهٔ {clock.Elapsed.TotalSeconds:0.0} از «اتصال»" + (budget.Total.HasValue ? $" (سقف {budget.Total.Value.TotalSeconds:0})" : ""));
			}
			if (ct.IsCancellationRequested) { winner = null; Backups.Clear(); } // برنده هم جا نماند (E404)
		}
		finally
		{
			// 0.13.0-test2 (S2): the pick (or the end of the race) stops every endpoint scan of this race
			try { scanCts.Cancel(); } catch { }
			// 0.11.5-test: پاک‌سازی بازنده‌ها در پس‌زمینه (هم‌زمان، هر کدام taskkill /T)؛ انتخاب روش منتظرش نمی‌ماند و مسابقهٔ بعد اول منتظر آن است
			race.Cancel();
			var keep = new HashSet<Candidate>(Backups); if (winner != null) keep.Add(winner); var allTasks = tasks.Keys.ToList(); var jobs = earlyJobs.ToList(); var gone = early.ToList();
			pendingCleanup = Cleanup.Track(Task.Run(async () =>
			{
				try { await Task.WhenAny(Task.WhenAll(allTasks), Task.Delay(5000)); } catch { }
				Cleanup.DisposeAll(started.Concat(queued).Distinct().Where(c => !keep.Contains(c) && !gone.Contains(c)), 15000);
				try { await Task.WhenAny(Task.WhenAll(jobs), Task.Delay(15000)); } catch { }
				race.Dispose();
			}));
			if (winner == null) { try { await Task.WhenAny(pendingCleanup, Task.Delay(15000)); } catch { } }
		}
		ct.ThrowIfCancellationRequested();
		return winner;
	}

	/// <summary>v0.10.6: پورت‌های ثابت روش‌ها باید آزاد باشند (پردازش قبلی کامل بسته شده باشد).</summary>
	static async Task WaitPortsFreeAsync(List<Candidate> all, IProgress<string> log, CancellationToken ct)
	{
		// 0.11.6: پورت پراکسی Psiphon موتورهای «WARP از داخل Psiphon» (پورت + ۱۰۰) هم باید آزاد باشد
		var ports = new HashSet<int>(all.SelectMany(c => c.Hybrid ? new[] { c.Port, c.Port + 1, c.GooglePort }.Concat(RoutePlan.HybridWarpPorts).Concat(RoutePlan.HybridWarpPorts.Select(p => p + 100)).Concat(new[] { RoutePlan.HybridUpNat64Port, RoutePlan.HybridUpNat64Port + 1, RoutePlan.HybridUpPsiphonPort }).ToArray()
			: c.Outline ? new[] { c.Port, c.HelperPort, c.HelperPort + 1 } : c.Reverse ? new[] { c.Port, c.Port + 100 } : new[] { c.Port, c.Port + 10 }));
		List<int> busy = null;
		for (int i = 0; i < 10; i++)
		{
			try { busy = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(e => ports.Contains(e.Port)).Select(e => e.Port).Distinct().ToList(); }
			catch { return; }
			if (busy.Count == 0) return;
			if (i == 2) Proc.KillStrays(BlockerHeld); // never kill the stage-2 blocker TUN
			await Task.Delay(500, ct);
		}
		log.Report("⚠ " + Err.Note(Err.PortsBusy, string.Join("، ", busy)));
	}

	/// <summary>0.11.6: TUN for this method is up (0.12.0-test: the UI says «checking data», not «connected») / the post-TUN data check failed and the next method is tried.</summary>
	internal Action<Candidate> TunReady, TunSwitch;
	/// <summary>0.12.0-test: the irDirect choice of this connection (the engine recovery brings the TUN back with the same config).</summary>
	bool connIrDirect;

	internal async Task<Trace> ConnectAsync(Mode mode, bool irDirect, IProgress<string> log, CancellationToken ct)
	{
		connIrDirect = irDirect;
		// IP واقعی قبل از تونل (Pass 5: دو مقصد، بدون پروکسی سیستم)؛ برای Psiphon/NAT64. 0.12.0-proxy-conflict: فقط بعد از پاک شدن باقی‌ماندهٔ
		// خود RahVPN (کارت/مسیر/موتور اجرای قبلی)؛ قبلاً از داخل تونل جامانده اندازه گرفته می‌شد و خروجی همان روش «IP واقعی شما» دیده می‌شد → E203 «پروکسی دیگر را ببندید»
		try { await Task.WhenAny(Cleanup.Pending(), Task.Delay(15000)); } catch { } // 0.13.0-test2: a reconnect waits for our own background disposals (E404)
		// 0.13.0 foreign VPN (ExpressVPN / Firefox VPN already up, undetected before): name it before the race, and attribute the
		// pre-tunnel baseline exit to it (Baseline.ForeignExit), never to the user's real IP. It is left running, never touched.
		string foreignVpn = NetWatch.ForeignVpnName();
		if (foreignVpn != null) log.Report($"⚠ VPN خارجی «{foreignVpn}» از قبل فعال است؛ خروجی پیش از اتصال از آن است، نه IP واقعی شما — برای نتیجهٔ درست اول آن را ببندید");
		var beforeTask = UnderBlocker ? Task.FromResult<Trace>(null)
			: OwnLeftovers.MeasureAfterCleanup(() => Leftovers() != null, () => { int k0 = Proc.KillStrays(); if (k0 > 0) log.Report(Err.Note(Err.StraysKilled, $"{k0} پردازش (پیش از سنجش IP واقعی)")); EnsureClean(log); }, () => TunProbe.RealIpAsync(6000));
		var winner = await RaceAsync(mode, log, ct) ?? throw new RahException(Err.RaceFailed, "لاگ‌ها: " + Paths.Logs);
		SingBoxConfig.RuleDir = Paths.Engines;
		if (irDirect && !(File.Exists(Paths.Engine("geoip-ir.srs")) && File.Exists(Paths.Engine("geosite-ir.srs"))))
			log.Report("⚠ " + Err.Note(Err.RulesMissing, "فقط دامنه‌های .ir مستقیم می‌روند"));
		Trace before = null, foreignExit = null; TunVerify lastV = null; TunPath lastPath = TunPath.Warp;
		var ranked = new List<Candidate> { winner }; ranked.AddRange(Backups); var dropped = new HashSet<Candidate>();
		// 0.11.5-test: TunGate — TUN فقط برای روشی بالا می‌آید که از داخل SOCKS خودش سرتاسری جواب داد؛ آزمون بعد از TUN حداکثر PostTun.WindowMs (0.12.0-e203: ۱۲ تا ۲۰ ثانیه؛ قبلاً ۸)
		// و رد = TUN همان لحظه پایین (اینترنت مستقیم برمی‌گردد)، بعد نفر بعدی مسابقه. در کل این مدت اینترنت سیستم قطع نمی‌شود.
		var gate = new TunGate<Candidate, Trace>
		{
			Log = m => log.Report(m),
			PreVerify = (c, t) => RaceProbe.EndToEndAsync(c.Port, TunGate<Candidate, Trace>.PreVerifyMs, t),
			StartTun = async (c, t) =>
			{
				active = c;
				log.Report($"برنده: {c.Name} ({c.Title}) — راه‌اندازی تونل سراسری…");
				await StartTunAsync(c, irDirect, log, t);
			},
			// 0.11.6 fix: صبر برای IP واقعی پیش از تونل بعد از اعلام «متصل» (TunGate.AfterTunUp)، نه داخل StartTun
			AfterTunUp = async (c, t) =>
			{
				// v0.11.2: IP واقعی پیش از تونل حداکثر ۳ ثانیه دیگر (مهلت خودش ۶ ثانیه است)
				// 0.13.0: the measured baseline is split — real IP only with no foreign VPN up, else that VPN's exit (Baseline.Of)
				if (before == null && foreignExit == null) try { if (await Task.WhenAny(beforeTask, Task.Delay(3000, t)) == beforeTask) { var bl = Baseline.Of(beforeTask.Result, foreignVpn); before = bl.Real; foreignExit = bl.ForeignExit; } } catch (OperationCanceledException) { throw; } catch { }
			},
			PostVerify = async (c, windowMs, t) =>
			{
				bool engineDirect = c.EngineDirect; // 0.12.0-free-route: not the free-config exit (traffic enters xray)
				// v0.11.2: WARP از داخل Psiphon خروجی WARP دارد → مسیر Warp، نه Psiphon
				// 0.13.0-test3: Tor has its own rule (a T1 / race-IP exit + this tor's stream counter), and the log says «Tor», not «Warp»
				var path = lastPath = TunCheck.PathFor(c.Hybrid, engineDirect, c.Psiphon, c.Reverse, c.Free || c.FreeBranch || c.Wg != null || c.Veil, c.Tor, c.Fenix || c.Ghost || c.GhostBranch);
				var sb = singBox;
				// Pass 5: آزمون وابسته به روش و مقاوم (TunVerify): هر دور سه مقصد مستقل هم‌زمان + DNS سیستم، بدون پروکسی سیستم.
				// 0.11.5: پنجره حداکثر ۸ ثانیه (قبلاً ۲۵ تا ۶۰ ثانیه که اینترنت سیستم در آن قطع می‌ماند)؛ عبور پیش از TUN از داخل SOCKS آزموده شده
				var v = lastV = new TunVerify
				{
					Path = path, Foreign = c.Foreign, Nat64 = c.Nat64Active, Race = c.Trace, Before = before, ForeignExit = foreignExit,
					Targets = TunProbe.TargetsFor(c.Tor || c.Fenix || c.Ghost || c.GhostBranch), // domainProxy: no 1.1.1.1 IP-literal target (CONNECT/VLESS/Tor by domain)
					Conns = engineDirect ? (x => c.OutlineConnsAsync(x)) : c.Tor ? (x => c.TorStreamsAsync(x)) : c.Fenix || c.Ghost || c.GhostBranch ? (x => c.SocksConnsAsync(x)) : null,
					Dead = () => sb.Exited,
					WindowMs = Math.Min(TunCheck.WindowMs(path), windowMs),
					Progress = m => log.Report("… " + m),
				};
				var got = await v.RunAsync(t);
				log.Report($"آزمون عبور ترافیک سیستم ({path}{(c.Nat64Active ? "، NAT64" : "")}): {v.Summary()}");
				// domainProxy runs sing-box at info level; on a failed data check its last lines (DNS/fake-IP/routing) go to the log
				if (got == null && (c.Tor || c.Fenix || c.Ghost || c.GhostBranch)) { string sbLog = LastLines("sing-box", 4); if (sbLog.Length > 0) log.Report("sing-box (info): " + sbLog); }
				return got;
			},
			StopTun = () => Task.Run(() => StopTun(log)),
			Drop = c => { dropped.Add(c); if (active == c) active = null; Cleanup.Background(new[] { c }, 15000); },
			OnTunUp = c => TunReady?.Invoke(c), OnSwitch = c => TunSwitch?.Invoke(c),
			// 0.12.0-e203: data-check window by method type and measured speed (12–20 s, was a fixed 8 s); a method that got a TUN but failed
			// the data check is demoted on this network (scan cache forgotten on disk — it survived reboots —, 10 min out of the races)
			FloorMs = c => PostTun.FloorMs(c.Psiphon, c.Hybrid || (c.Outline && !c.Psiphon), c.Tor), // Tor: 55 s post-TUN window (slow circuits)
			OnDataFail = c => DemoteAfterDataFail(c, ranked.Count > 1 || LastRaceSize > 1, NetWatch.UplinkId, log),
			// 0.13.0-test2 (C2): never drop the last remaining method whose own SOCKS test passed — the TUN stays, the watchdog starts in
			// «connected, no data» (LinkHealth startNoData) and the method gets its chance; a leak (exit = own IP / Iran) is never kept
			KeepLast = c => (lastV?.Why ?? "").StartsWith(TunCheck.CritExit, StringComparison.Ordinal) ? null : (lastV?.Last ?? c.Trace),
		};
		try
		{
			var (cand, got) = await gate.RunAsync(ranked, TunGate<Candidate, Trace>.PostTunMaxMs, ct);
			if (got != null)
			{
				active = cand;
				// 0.13.0-test2: this method carried data on this network → its strikes are forgiven and its win ranks it first next time (Auto cap)
				CacheStrikes.Shared.Ok(cand.Name, NetWatch.UplinkId);
				if (!gate.KeptWithoutData) RecordWin(NetWatch.UplinkId, cand.Name);
				StartedNoData = gate.KeptWithoutData;
				return got;
			}
		}
		finally
		{
			// نفرهای بعدی که استفاده نشدند (یا ردشده‌ها که Drop قبلاً بست) در پس‌زمینه بسته می‌شوند
			var unused = Backups.Where(x => x != active && !dropped.Contains(x)).ToList();
			Backups.Clear();
			if (unused.Count > 0) Cleanup.Background(unused, 15000);
		}
		StartedNoData = false;
		var last = lastV?.Last;
		string exit = $"خروجی {(string.IsNullOrEmpty(last?.Loc) ? "?" : last.Loc)}/{(string.IsNullOrEmpty(last?.Colo) ? "?" : last.Colo)}";
		// پیام E203 اول معیار ردشده را می‌گوید، بعد خلاصهٔ آزمون؛ TUN در این لحظه پایین است (اینترنت مستقیم کار می‌کند)
		// 0.12.0-e203: the hint comes first (the short error banner shows only the start) and names the real cause; «close other VPN/proxy»
		// only when the check saw a leak (exit = own IP / Iran), never for a data-check timeout
		bool leak = (lastV?.Why ?? "").StartsWith(TunCheck.CritExit, StringComparison.Ordinal);
		throw new RahException(Err.NoSystemTraffic, $"{PostTun.E203Hint(gate.AnyTunUp, leak, gate.LastWindowMs)}؛ {lastV?.Why ?? gate.LastWhy}؛ {exit}؛ {(lastV != null ? lastV.Summary() : "هیچ روشی از داخل خودش جواب سرتاسری نداد")}" + (foreignVpn != null ? $"؛ VPN خارجی «{foreignVpn}» پیش از اتصال فعال بود و خروجی پایه از آن سنجیده شد، نه IP واقعی — آن را ببندید و دوباره امتحان کنید" : ""));
	}

	/// <summary>0.13.0-test2: the TunGate kept the last method up although its first data check failed (the watchdog starts in «no data»).</summary>
	internal bool StartedNoData { get; private set; }
	static string WinsFile => Path.Combine(Paths.Root, "id", "method-wins.txt");
	static readonly object winsLock = new object();
	static void RecordWin(string uplink, string name)
	{
		try { lock (winsLock) { var l = File.Exists(WinsFile) ? File.ReadAllLines(WinsFile) : new string[0]; Directory.CreateDirectory(Path.GetDirectoryName(WinsFile)); File.WriteAllLines(WinsFile, MethodHistory.Won(l, uplink, name, DateTimeOffset.UtcNow.ToUnixTimeSeconds())); } }
		catch { }
	}
	static string[] WinLines() { try { lock (winsLock) return File.Exists(WinsFile) ? File.ReadAllLines(WinsFile) : new string[0]; } catch { return new string[0]; } }

	/// <summary>
	/// 0.12.0-e203: a method whose TUN came up but whose in-tunnel data check failed. Its scanned endpoints for this network are forgotten
	/// on disk (BPB / BPB-NAT64 / warpscout / scan-cache.txt — before, only the in-memory FreshScan flag was set, so after an app restart or a
	/// reboot the same cached endpoints were picked again), and when the race had alternatives it sits out the races on this network for
	/// <see cref="RouteCuts.CooldownSec"/> (same rule as a route cut; all cut → all run).
	/// </summary>
	internal static void DemoteAfterDataFail(Candidate c, bool alternatives, string uplink, IProgress<string> log)
	{
		if (c == null) return;
		// items 5 / 7: its Ghostunnel server carried no data through the TUN → the next connect / auto fallback takes another server
		int gid = c.ghostServerId > 0 ? c.ghostServerId : c.GhostUp?.ghostServerId ?? 0;
		if (gid > 0) GhostNet.MarkDead(gid, "آزمون داده داخل تونل رد شد", log);
		if (alternatives) { RouteCuts.Shared.Cut(c.Name, uplink, RouteCuts.Now); log?.Report($"{c.Name} آزمون داده داخل تونل را رد کرد → {RouteCuts.CooldownSec:0} ثانیه روی این شبکه در مسابقه نیست"); }
		// 0.13.0-test2: saved endpoints are forgotten only after the second failure on this network (CacheStrikes), never on one
		if (CacheStrikes.Shared.Hit(c.Name, uplink, RouteCuts.Now)) _ = Task.Run(() => { var m = ForgetScanCache(c, uplink); if (m != null) log?.Report(m); });
		else log?.Report($"{c.Name}: نشانی‌های ذخیره‌شدهٔ این شبکه می‌مانند (اولین رد؛ پاک شدن فقط بعد از {CacheStrikes.Need} رد)");
	}

	/// <summary>0.12.0-e203: forget this method's scanned endpoints for the network (null = nothing cached). Same stores as the route-cut path in MainForm.</summary>
	internal static string ForgetScanCache(Candidate a, string uplink)
	{
		if (a?.ScanPeer == null) return null;
		const string tail = " با رد آزمون داده کنار رفت؛ اتصال بعدی دوباره اسکن می‌کند";
		if (a.ScanKey == BpbPlan.ScanKey) return BpbWarpScan.Forget(uplink) ? "نشانی‌های BPB-Warp-Scanner این شبکه" + tail : null;
		if (BpbPlan.Nat64CcOfScanKey(a.ScanKey) is string cc) return BpbWarpScan.Forget(uplink, cc) ? $"نشانی‌های BPB-Warp-Scanner دروازهٔ NAT64 {cc} این شبکه" + tail : null;
		if (WarpscoutPlan.KeyOfScanKey(a.ScanKey) is string ws) return WarpscoutScan.Forget(uplink, ws) ? $"نشانی‌های MASQUE (warpscout، {ws}) این شبکه" + tail : null;
		if (a.ScanKey != null && a.ScanPeer is ScanPlan.Ep ep) return EndpointScan.ForgetPeer(a.ScanKey, ep) ? $"نشانی {ep} ({a.ScanKey})" + tail : null;
		return null;
	}

	/// <summary>0.11.5-test: نوشتن پیکربندی sing-box برای این روش، اجرای آن و صبر تا کارت TUN بالا بیاید (حداکثر ۲۰ ثانیه).</summary>
	async Task StartTunAsync(Candidate c, bool irDirect, IProgress<string> log, CancellationToken ct, bool recovery = false)
	{
		string cfg = Path.Combine(Paths.Root, "sing-box.json");
		// v0.11.0 (رفع E203 کاذب NAT64): شاخهٔ NAT64 اتصال مستقیم — sing-box مستقیم به SOCKS موتور rah-outline وصل است:
		// ۱) DNS سیستم با UDP از داخل همان SOCKS به خود موتور می‌رود؛ ۲) پیشوندهای /96 دروازه‌های NAT64 از TUN بیرون می‌مانند.
		bool engineDirect = c.EngineDirect;
		bool hybrid = c.Hybrid;
		// 0.12.0-scan-window: + every IPv6 endpoint the method's own engines dial (xray BPB / aether over NAT64) as /128 (V6Bypass)
		string[] v6Exclude = SingBoxConfig.MergeExcludes(engineDirect && c.Nat64Active ? Methods.Nat64Book.Select(x => x.Prefix + "/96").ToArray() : null, c.V6Bypass(),
			(c.Ghost || c.GhostBranch) && c.GhostPeerExclude != null ? new[] { c.GhostPeerExclude } : null, // Ghost peer IPv4 /32 stays outside the TUN
			c.Wg != null && c.WgPeerExclude != null ? new[] { c.WgPeerExclude } : null, // batch 2: the WireGuard peer (UDP) of Windscribe / Proton too
			c.Veil ? c.VeilPeerExcludes : null, // Veilora IPv4 server hosts stay outside the TUN
			c.V4Bypass()); // 0.13.0-tunfix: + every public IPv4 endpoint the engines dial (BPB xray WireGuard) as /32 — its UDP looped into the TUN

		// 0.11.6 (رفع «اتصال فوری بعد از قطع شکست می‌خورد/اینترنت را می‌برد»): sing-box شناسهٔ کارت را از نامش می‌سازد و اگر کارت
		// هم‌نامِ در حال حذف هنوز باشد همان را باز می‌کند (مسیرهای کهنه، «already exists»). هر TUN تازه نامی می‌گیرد که الان نیست.
		string tunName = TunTeardown.PickName(OurAdapterNames(), lastTunName);
		var goneSw = Stopwatch.StartNew();
		while (OurAdapterNames().Contains(tunName, StringComparer.OrdinalIgnoreCase) && goneSw.ElapsedMilliseconds < TunTeardown.GoneWaitMs) await Task.Delay(150, ct);
		if (goneSw.ElapsedMilliseconds > 300) log.Report($"… صبر برای حذف کامل کارت قبلی ({goneSw.Elapsed.TotalSeconds:0.0} ثانیه)");
		NetFix.SnapshotDns(log); // exact DNS restore on every disconnect path
		lastTunName = tunName; currentTunName = tunName;
		if (c.Tor || c.Fenix || c.Ghost || c.GhostBranch) Directory.CreateDirectory(Path.Combine(Paths.Root, "id")); // sing-box cache_file (store_fakeip) lives there
		try { File.WriteAllText(cfg, SingBoxConfig.Build(c.Port, irDirect, System.IO.Path.GetFileName(System.Windows.Forms.Application.ExecutablePath), Split.Apps.ToArray(), Split.Domains.ToArray(), Split.OnlyMode, dnsViaProxyUdp: engineDirect, excludeRoutes: v6Exclude, hybridGooglePort: hybrid ? c.GooglePort : 0, tunName: tunName, engineDns: SingBoxConfig.PickEngineDns(NetFix.UplinkDns()), udpOk: c.UdpOk, cacheFile: Path.Combine(Paths.Root, "id", "sing-box-cache.db"), killSwitch: Methods.KillSwitch, domainProxy: c.Tor || c.Fenix || c.Ghost || c.GhostBranch), new UTF8Encoding(false)); } // Tor stability: fake-IP DNS, so Tor gets domain names (not IP literals / UDP DNS it cannot carry)
		catch (Exception ex) { throw new RahException(Err.ConfigWrite, ex.Message); }
		if (UnderBlocker && BlockerHeld) { log.Report("kill switch: برنده آماده است؛ TUN مسدودکننده با TUN برنده عوض می‌شود"); StopBlocker(log); UnderBlocker = false; }
		NetFix.EnsureSingBoxFirewall(log);
		Proc sb;
		lock (tunGate) // spawn fence: dead/ct checked and singBox assigned atomically vs Dispose/StopTun
		{
			if (dead) throw new OperationCanceledException("tunnel disposed");
			ct.ThrowIfCancellationRequested();
			sb = singBox = new Proc(Paths.Engine("sing-box.exe"), $"run -c \"{cfg}\"", "sing-box");
		}
		var tunSw = Stopwatch.StartNew();
		// 0.11.6 fix: هر ۱۵۰ میلی‌ثانیه (قبلاً ۵۰۰) تا «متصل» بی‌درنگ بعد از بالا آمدن کارت نشان داده شود؛ سقف همان ۲۰ ثانیه
		while (tunSw.ElapsedMilliseconds < 20000 && !TunUp())
		{
			if (dead) throw new OperationCanceledException("tunnel disposed"); // Dispose captured sb under tunGate and is stopping it
			if (sb.Exited) throw new RahException(Err.SingBoxExited, LastLines("sing-box", 2) + " — لاگ: " + Path.Combine(Paths.Logs, "sing-box.log"));
			long el = tunSw.ElapsedMilliseconds;
			if ((el >= 5000 && el < 5150) || (el >= 15000 && el < 15150)) log.Report($"… منتظر کارت TUN (sing-box) — {tunSw.Elapsed.TotalSeconds:0} از ۲۰ ثانیه");
			await Task.Delay(150, ct);
		}
		if (dead) throw new OperationCanceledException("tunnel disposed");
		if (!TunUp()) throw new RahException(Err.TunMissing, "اجرای برنامه به‌عنوان Administrator و وجود wintun.dll را بررسی کنید");
		NetFix.FlushDns(); // drop pre-TUN cached answers: apps re-ask through the TUN (fake-IP in domainProxy) instead of dialing a stale real IP
		log.Report($"کارت TUN بالا آمد («{tunName}»، {tunSw.Elapsed.TotalSeconds:0.0} ثانیه)؛ آزمون عبور ترافیک سیستم…");
	}

	/// <summary>
	/// 0.11.5-test: پایین آوردن فوری TUN بدون بستن موتور روش (پیش از امتحان نامزد بعدی): sing-box با Ctrl+C (مسیرها و کارت را خودش پاک
	/// می‌کند)، بعد پاک‌سازی سبک (مسیر/NRPT/کارت جامانده) و صبر تا کارت RahVPN واقعاً رفته باشد (حداکثر ۵ ثانیه).
	/// </summary>
	void StopTun(IProgress<string> log)
	{
		lock (tunGate) // serialized with the sing-box spawn and Dispose: no spawn can slip between capture and stop
		{
			var sw = Stopwatch.StartNew();
			var sb = singBox; singBox = null;
			bool forced = sb != null && !sb.StopGracefully(TunTeardown.StopWaitMs);
			// 0.11.6: پاک‌سازی سنگین فقط اگر کارت بعد از مهلت حذفِ خود درایور هنوز مانده باشد (NetFix.AfterStop)؛ کشته شد → پاک‌سازی DNS/مسیر
			NetFix.AfterStop(log, sw, probe: false, forced: forced);
			log?.Report($"TUN پایین آمد ({sw.Elapsed.TotalSeconds:0.0} ثانیه){(TunPresent() ? " ⚠ کارت هنوز هست" : "")}؛ اینترنت مستقیم سیستم برگشت");
		}
	}

	/// <summary>0.11.6: نام کارت‌های RahVPN موجود (هر نام فقط یک بار).</summary>
	internal static List<string> OurAdapterNames()
	{
		try { return NetworkInterface.GetAllNetworkInterfaces().Where(NetWatch.IsOurs).Select(n => n.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }
		catch { return new List<string>(); }
	}
	static string lastTunName; volatile string currentTunName;

	/// <summary>0.11.6: صبر تا پورت محلی آزاد شود (پردازش قبلی واقعاً بسته شده باشد)؛ true اگر آزاد شد.</summary>
	internal static bool WaitPortFree(int port, int maxMs)
	{
		var sw = Stopwatch.StartNew();
		while (true)
		{
			try { if (!IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port)) return true; } catch { return true; }
			if (sw.ElapsedMilliseconds >= maxMs) return false;
			Thread.Sleep(150);
		}
	}

	// ── 0.12.0-test engine recovery steps (EngineRecovery): TUN down → engine restarted outside the tunnel → data through its SOCKS → TUN back → data through it ──
	// 0.13.0 kill switch holder: with the kill switch on the TUN is instead HELD through the recovery (EngineRecovery
	// holdTun): sing-box keeps foreign traffic closed (proxy = the dead/restarting engine) and Iran direct by its rules,
	// while our own engines dial direct by process path, so the restart below works under the held TUN too.
	/// <summary>Kill switch holder: the TUN is really up right now (sing-box alive and its adapter up).</summary>
	internal bool TunHeld => singBox != null && !singBox.Exited && TunUp();
	/// <summary>The TUN and its routes come down; the method's engine keeps running. (Kill switch off / user teardown.)</summary>
	internal Task StopTunForRecovery(IProgress<string> log) => Task.Run(() => StopTun(log));
	/// <summary>Restart the active method's engine (TUN down, or held by the kill switch: own engines dial direct by
	/// process path either way). False if no method.</summary>
	internal bool RestartEngineOutside(IProgress<string> log, int attempt = 0)
	{
		var a = active; if (a == null || dead) return false;
		// Tor stability, soft E301: before restarting tor, fresh circuits (NEWNYM) often heal a dead circuit
		// in seconds; only when the soft recovery fails does the engine restart below run.
		if (attempt == 0 && a.Tor)
		{
			bool soft = false;
			try { soft = a.SoftTorRecoverAsync(CancellationToken.None).GetAwaiter().GetResult(); } catch { }
			if (dead) { try { a.StopGracefully(); } catch { } return false; }
			if (soft) { log?.Report("Tor: ترمیم نرم (NEWNYM) جواب داد؛ موتور دوباره اجرا نشد"); return true; }
		}
		var sw = Stopwatch.StartNew();
		a.Restart(attempt);
		if (dead) { try { a.StopGracefully(); } catch { } return false; } // disposed mid-restart: the respawned engine must not outlive the Tunnel
		log?.Report($"موتور {a.Name} دوباره اجرا شد ({sw.Elapsed.TotalSeconds:0.0} ثانیه، {(attempt == 0 ? "آخرین نشانی سالم" : "اسکن تازه")}) {a.LastRestartDiag}");
		if (a.PortHeld) throw new InvalidOperationException("engine port held by another program, engine not started"); // 0.13.0-portfix: next try / fresh race at once
		return true;
	}
	/// <summary>One end-to-end HTTPS request through the active engine's SOCKS (no TUN).</summary>
	internal Task<bool> EngineSocksPassesAsync(CancellationToken ct)
	{
		var a = active; if (a == null) return Task.FromResult(false);
		return RaceProbe.EndToEndAsync(a.Port, TunGate<Candidate, Trace>.PreVerifyMs, ct);
	}
	/// <summary>Bring the TUN back for the active engine (same split/irDirect settings as the connection).</summary>
	internal Task StartTunForRecovery(IProgress<string> log, CancellationToken ct)
	{
		var a = active ?? throw new InvalidOperationException("no active method");
		return StartTunAsync(a, connIrDirect, log, ct, recovery: true);
	}
	/// <summary>
	/// In-tunnel data check after the recovery: system traffic through the TUN within <see cref="RecoveryTunWindowMs"/> (0.12.0-e203; was 8 s).
	/// 0.12.0-test fast recovery: hedged (EngineRecovery.FirstTrueAsync) — a new 2.5 s check every 500 ms, two at once, first success wins;
	/// was one 3 s check, then 500 ms pause, one after the other. Stops at once when sing-box is gone.
	/// </summary>
	internal const int TunCheckEveryMs = 500, TunCheckMs = 2500, TunCheckInFlight = 2;
	/// <summary>
	/// 0.13.0-tunfix (owner: fail fast after a repair): the recovery's in-tunnel check gets a short budget (RecoveryTun: 6 s, Psiphon 12 s;
	/// was the connect's 25 s / 60 s floor, CI 52520540992: 25-27 s of waiting before the fresh race).
	/// </summary>
	internal static int RecoveryTunWindowMs(Candidate a) => RecoveryTun.WindowMs(a != null && (a.Psiphon || a.Outline));
	internal Task<bool> TunPassesAsync(CancellationToken ct)
		=> EngineRecovery.FirstTrueAsync(c => PassesDataAsync(TunCheckMs), TunCheckEveryMs, TunCheckMs, RecoveryTunWindowMs(active), TunCheckInFlight, null, ct,
			stop: () => { var sb = singBox; return sb == null || sb.Exited; });

	/// <summary>v0.12.0: وضعیت مسیرهای موتور ترکیبی برای لاگ و پیام خطا.</summary>
	internal static async Task<string> HybridLine(Candidate c, CancellationToken ct)
	{
		var st = await OutlineStats.GetAsync(c.HelperPort, 3000, ct) ?? c.HybridStats;
		if (st == null) return "(وضعیت موتور خوانده نشد)";
		string B(int v) => v < 0 ? "?" : v == 1 ? "✓" : "✗";
		return $"({c.DirectLabel} {B(st.HDirect)}، WARP {B(st.HWarp)}، IP تمیز گوگل {(st.HGoogle < 0 ? "?" : st.HGoogle.ToString())}، سرویس‌های به‌خاطرسپرده {(st.Mem < 0 ? "?" : st.Mem.ToString())}"
			+ (string.IsNullOrEmpty(st.Wins) ? "" : $"، برنده‌ها {st.Wins}") + ")";
	}

	/// <summary>آخرین خط‌های غیرخالی لاگ یک موتور (برای جزئیات کد خطا).</summary>
	internal static string LastLines(string name, int n)
	{
		try
		{
			string f = Path.Combine(Paths.Logs, name + ".log");
			using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
			using var r = new StreamReader(fs);
			var l = r.ReadToEnd().Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
			return string.Join(" | ", l.Skip(Math.Max(0, l.Count - n))).Replace("\r", "");
		}
		catch { return ""; }
	}

	/// <summary>
	/// 0.13.0-test2 (X2): is this process exit (Proc log name) one the watchdog must look at at once — sing-box or the
	/// active method's own engines? Race losers, scanners and backups exit all the time and wait for the normal tick.
	/// </summary>
	internal bool IsActiveProc(string logName)
	{
		if (string.IsNullOrEmpty(logName)) return false;
		if (logName == "sing-box") return true;
		var a = active;
		return a != null && (logName == a.LogName || logName.IndexOf(a.Name, StringComparison.Ordinal) >= 0);
	}

	/// <summary>سلامت پردازش‌ها؛ null یعنی سالم، وگرنه کد خطا.</summary>
	internal string ProcessHealth()
	{
		if (active == null || singBox == null) return Err.SingBoxDied;
		if (singBox.Exited) return Err.SingBoxDied;
		if (!active.EngineAlive) return Err.EngineDied;
		return null;
	}

	/// <summary>
	/// آیا داده واقعاً از تونل رد می‌شود؟ (درخواست واقعی از خود برنامه که همیشه از تونل می‌رود)
	/// v0.10.6: دو مقصد مستقل هم‌زمان (نه پشت‌سرهم) و مهلت کوتاه‌تر؛ یکی کافی است.
	/// </summary>
	internal static async Task<bool> PassesDataAsync(int timeoutMs = 4000)
	{
		// hard deadline: a probe stage without its own timeout (DNS through a dead TUN) must never hang the watchdog —
		// probing stayed true and no recovery ever ran (tunnel dead 10-40 min, manual reconnect only)
		var inner = PassesDataInnerAsync(timeoutMs);
		var done = await Task.WhenAny(inner, Task.Delay(timeoutMs + 2000)).ConfigureAwait(false);
		return done == inner && inner.Result;
	}
	static int probeFlip;
	static async Task<bool> PassesDataInnerAsync(int timeoutMs)
	{
		// speed S2: one target at a time, alternating per call (was: both fresh HTTPS conns in parallel every
		// watchdog tick). The second target runs only if the first fails fast (blocked host, not dead tunnel:
		// a full-timeout failure already proved nothing passed, the next tick tries the other target).
		int first = Interlocked.Increment(ref probeFlip) & 1;
		var sw = Stopwatch.StartNew();
		if (await ProbeOne(first, timeoutMs)) return true;
		int left = timeoutMs - (int)sw.ElapsedMilliseconds;
		return left >= 1000 && await ProbeOne(1 - first, left);
	}
	static async Task<bool> ProbeOne(int i, int timeoutMs)
	{
		try
		{
			// دومین مقصد مستقل (اگر فقط کلادفلر مشکل داشت، تونل را مرده حساب نکن)؛ Pass 5: بدون پروکسی سیستم
			return i == 0 ? await Trace.DirectAsync(timeoutMs, TunProbe.WatchTargets[0]) != null
				: (await TunProbe.OneAsync(TunProbe.WatchTargets[1], false, timeoutMs, CancellationToken.None)).Answered;
		}
		catch { return false; }
	}

	bool TunUp() { var want = currentTunName; return NetworkInterface.GetAllNetworkInterfaces().Any(n => (want == null ? NetWatch.IsOurs(n) : string.Equals(n.Name, want, StringComparison.OrdinalIgnoreCase)) && n.OperationalStatus == OperationalStatus.Up); }

	/// <summary>قطع کامل. اول sing-box (تا مسیرها و TUN را خودش پاک کند)، بعد موتور، بعد پاک‌سازی و آزمون اینترنت مستقیم.</summary>
	/// <param name="repair">false هنگام بستن برنامه: فقط پاک‌سازی سبک، بدون ری‌استارت کارت شبکه</param>
	internal void Dispose(IProgress<string> log, bool repair = true)
	{
		lock (tunGate) // dead is set and singBox/active captured atomically vs a recovery spawn (see tunGate)
		{
			dead = true;
			// 0.11.6: قطع موازی — sing-box (Ctrl+C، حداکثر ۳ ثانیه، بعد اجباری) و موتور روش هم‌زمان بسته می‌شوند (قبلاً پشت‌سرهم، تا ۱۲+۸ ثانیه)
			var sw = Stopwatch.StartNew();
			var sb = singBox; var a = active; singBox = null; active = null; currentTunName = null;
			bool had = sb != null;
			var jobs = new List<Task>(); bool forced = false;
			if (sb != null) jobs.Add(Task.Run(() => { if (!sb.StopGracefully(TunTeardown.StopWaitMs)) forced = true; }));
			if (a != null) jobs.Add(Task.Run(() => a.StopGracefully()));
			try { Task.WaitAll(jobs.ToArray(), 15000); } catch { }
			if (!had && !TunPresent()) return;
			NetFix.AfterStop(log, sw, probe: repair, forced: forced);
		}
	}
	public void Dispose() => Dispose(null);

	/// <summary>
	/// v0.10.6: پاک‌سازی کامل بین دو تلاش: تونل و موتور، بعد هر موتور جامانده از پوشهٔ engines (تا پورت‌ها آزاد شوند).
	/// فقط از جریان اتصالِ تکی (MainForm) صدا زده می‌شود، پس موتور تلاش دیگری را نمی‌کشد.
	/// </summary>
	internal void Teardown(IProgress<string> log, bool repair, bool keepBlocker = false)
	{
		if (keepBlocker && singBox != null && !singBox.Exited)
		{
			// stage 2: engines die, the TUN stays blocking under the fresh race (no open traffic, no leak window)
			Candidate a; lock (tunGate) { dead = true; blocker = singBox; blockerName = currentTunName; singBox = null; a = active; active = null; }
			try { a?.StopGracefully(); } catch { }
			foreach (var b in Backups) try { b.Dispose(); } catch { }
			int kk = Proc.KillStrays(keepSingBox: true);
			if (kk > 0) log?.Report(Err.Note(Err.StraysKilled, $"{kk} پردازش"));
			log?.Report("kill switch: موتورها بسته شدند؛ TUN مسدود می‌ماند تا مسابقهٔ تازه زیر آن انجام شود");
			return;
		}
		StopBlocker(log);
		Dispose(log, repair);
		try { Cleanup.Pending().Wait(15000); } catch { } // 0.13.0-test2: our own background disposals are not strays (E404)
		int k = Proc.KillStrays();
		if (k > 0) log?.Report(Err.Note(Err.StraysKilled, $"{k} پردازش"));
		EnsureClean(log);
	}

	/// <summary>کارت مجازی RahVPN (Wintun) هنوز در سیستم هست؟</summary>
	internal static bool TunPresent()
	{
		try { return NetworkInterface.GetAllNetworkInterfaces().Any(NetWatch.IsOurs); } catch { return false; }
	}

	/// <summary>باقی‌ماندهٔ تونل قبلی: موتورها، کارت RahVPN و مسیرهای آن؛ null یعنی تمیز.</summary>
	internal static string Leftovers()
	{
		var l = new List<string>();
		int e = Proc.CountOurs(); if (e > 0) l.Add($"{e} موتور");
		if (TunPresent())
		{
			l.Add("کارت RahVPN");
			int r = NetFix.OurRoutes(); if (r > 0) l.Add($"{r} مسیر RahVPN");
		}
		return l.Count == 0 ? null : string.Join("، ", l);
	}

	/// <summary>
	/// v0.10.6 fix2: پاک‌سازی تأییدشده. بعد از هر قطع/شکست (E301–E306، مهلت، لغو، قطع کاربر) و قبل از هر مسابقه بررسی می‌شود
	/// که هیچ موتور، کارت RahVPN یا مسیری از تونل قبلی نمانده؛ اگر مانده، دوباره پاک می‌شود و نتیجه با E405 در لاگ می‌آید.
	/// </summary>
	internal static bool EnsureClean(IProgress<string> log)
	{
		// 0.13.0-test2: E405 only for what is still left after the adapter's teardown grace and our own tracked disposals
		var left = OwnLeftovers.Settle(Leftovers, () => Cleanup.Busy, Thread.Sleep, TunTeardown.GraceMs, 15000, 250);
		if (left == null) return true;
		log?.Report(Err.Note(Err.TeardownIncomplete, left + " → پاک‌سازی دوباره"));
		for (int i = 0; i < 2 && left != null; i++)
		{
			Proc.KillStrays();
			NetFix.Cleanup(false, log);
			Thread.Sleep(1000);
			left = Leftovers();
		}
		if (left != null) { log?.Report("⚠ " + Err.Note(Err.TeardownIncomplete, "هنوز مانده: " + left)); return false; }
		log?.Report("پاک‌سازی تونل قبلی کامل شد ✓");
		return true;
	}
}

/// <summary>
/// پاک‌سازی شبکه بعد از قطع یا کرش (v0.10.6).
/// باگ 0.10.5: اگر تونل داده رد نمی‌کرد و قطع می‌شد، sing-box به Ctrl+C جواب نمی‌داد، کشته می‌شد و کارت RahVPN
/// با مسیرهای پیش‌فرض و DNS خودش جا می‌ماند؛ «ترمیم اینترنت» فقط مسیرها را پاک می‌کرد و تنها راه، ریستارت بود.
/// حالا: ۱) مسیرها + NRPT + DNS ۲) حذف کارت جامانده (pnputil) ۳) آزمون اینترنت مستقیم ۴) در صورت نیاز راه‌اندازی دوبارهٔ کارت فیزیکی.
/// </summary>
internal static class NetFix
{
	/// <summary>
	/// 0.11.6: بعد از بستن sing-box (قطع، یا پایین آوردن TUN بین نامزدها). کارت Wintun را خود درایور ناهم‌زمان حذف می‌کند؛ تا
	/// TunTeardown.GraceMs فقط صبر (بدون PowerShell/pnputil/netsh). اگر رفت: فقط پاک کردن کش DNS (بدون پردازش) و یک آزمون سریع؛
	/// اگر ماند: همان پاک‌سازی کامل قبلی. probe=false (بین نامزدهای TunGate): بدون آزمون اینترنت.
	/// </summary>
	internal static void AfterStop(IProgress<string> log, Stopwatch sinceStop, bool probe, bool forced = false)
	{
		while (true)
		{
			var step = TunTeardown.Decide(Tunnel.TunPresent(), false, Proc_SingBoxRunning(), (int)sinceStop.ElapsedMilliseconds, forced);
			if (step == TunTeardown.Step.Done) break;
			if (step == TunTeardown.Step.DnsCleanup)
			{
				// 0.11.6 fix (مورد ۵): sing-box کشته شد (به Ctrl+C جواب نداد) → مسیرها/NRPT/کش DNS پیش از هر مسابقهٔ تازه پاک می‌شوند
				log?.Report("sing-box مؤدبانه بسته نشد؛ پاک‌سازی مسیرها و DNS سیستم پیش از ادامه");
				CleanupDns();
				RestoreDns(log);
				break;
			}
			if (step == TunTeardown.Step.HeavyCleanup)
			{
				log?.Report(Err.Note(Err.AdapterLeft, $"کارت RahVPN بعد از {TunTeardown.GraceMs / 1000} ثانیه هنوز هست → پاک‌سازی کامل"));
				if (probe) AfterDisconnect(log); else Cleanup(false, log);
				return;
			}
			Thread.Sleep(100);
		}
		RestoreDns(log);
		FlushDns();
		if (!probe) return;
		if (Probe()) return;
		AfterDisconnect(log); // اینترنت مستقیم جواب نداد: مسیر قبلی (چند آزمون، پاک‌سازی، در صورت باقی‌مانده ترمیم عمیق)
	}

	static string DnsSnapshotFile => Path.Combine(Paths.Root, "id", "dns-snapshot.txt");
	/// <summary>Snapshot physical-interface DNS before the TUN rises (file survives a crash).</summary>
	internal static void SnapshotDns(IProgress<string> log = null)
	{
		try
		{
			if (File.Exists(DnsSnapshotFile)) return; // crash leftover: keep the original snapshot
			var entries = DnsSnapshot.Parse(Ps(DnsSnapshot.SnapshotPs, 15000));
			if (entries.Count == 0) return;
			Directory.CreateDirectory(Path.GetDirectoryName(DnsSnapshotFile));
			File.WriteAllText(DnsSnapshotFile, DnsSnapshot.Serialize(entries) + "\n" + ProxySnapshot.Serialize(ReadProxy()), new UTF8Encoding(false));
		}
		catch { }
	}
	/// <summary>Restore exactly the snapshotted DNS (DHCP/manual per interface); no-op without a snapshot.</summary>
	internal static void RestoreDns(IProgress<string> log = null)
	{
		try
		{
			if (!File.Exists(DnsSnapshotFile)) return;
			string snapText = File.ReadAllText(DnsSnapshotFile);
			var entries = DnsSnapshot.Parse(snapText);
			var proxy = snapText.Split('\n').Select(ProxySnapshot.Parse).FirstOrDefault(x => x != null);
			if (proxy != null) WriteProxy(proxy);
			File.Delete(DnsSnapshotFile);
			if (entries.Count == 0) return;
			Ps(DnsSnapshot.RestorePs(entries) + "; Clear-DnsClientCache -ErrorAction SilentlyContinue", 20000);
			log?.Report("DNS سیستم دقیقاً به حالت قبل از اتصال برگشت (" + entries.Count + " کارت شبکه)");
		}
		catch { }
	}

	static ProxySnapshot.State ReadProxy()
	{
		try
		{
			using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
			return new ProxySnapshot.State
			{
				Enabled = Convert.ToInt32(k?.GetValue("ProxyEnable", 0) ?? 0) != 0,
				Server = k?.GetValue("ProxyServer", "")?.ToString() ?? "",
				Pac = k?.GetValue("AutoConfigURL", "")?.ToString() ?? "",
			};
		}
		catch { return new ProxySnapshot.State(); }
	}
	static void WriteProxy(ProxySnapshot.State s)
	{
		try
		{
			using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
			k.SetValue("ProxyEnable", s.Enabled ? 1 : 0, Microsoft.Win32.RegistryValueKind.DWord);
			if (string.IsNullOrEmpty(s.Server)) k.DeleteValue("ProxyServer", false); else k.SetValue("ProxyServer", s.Server);
			if (string.IsNullOrEmpty(s.Pac)) k.DeleteValue("AutoConfigURL", false); else k.SetValue("AutoConfigURL", s.Pac);
		}
		catch { }
	}
	/// <summary>Explicit repair only: clear a dead localhost system proxy (stuck 127.0.0.1:20809
	/// from another VPN); a live or remote proxy is never touched.</summary>
	internal static void ClearStaleProxy(IProgress<string> log)
	{
		var s = ReadProxy();
		bool Listening(int port)
		{
			try { using var c = new TcpClient(); return c.ConnectAsync("127.0.0.1", port).Wait(400) && c.Connected; }
			catch { return false; }
		}
		if (!ProxySnapshot.IsStale(s, Listening)) return;
		WriteProxy(new ProxySnapshot.State { Enabled = false, Server = s.Server, Pac = s.Pac });
		log?.Report("پروکسی جاماندهٔ سیستم (" + s.Server + ") هیچ‌کس روی آن گوش نمی‌داد؛ خاموش شد تا اینترنت برگردد");
	}

	/// <summary>0.11.6: DNSهای IPv4 کارت(های) فیزیکی مسیر پیش‌فرض (بدون کارت RahVPN)، به ترتیب.</summary>
	internal static List<string> UplinkDns()
	{
		var l = new List<string>();
		try
		{
			foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
			{
				if (n.OperationalStatus != OperationalStatus.Up || NetWatch.IsOurs(n) || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
				var ip = n.GetIPProperties();
				if (!ip.GatewayAddresses.Any(g => g.Address != null && g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any))) continue;
				foreach (var d in ip.DnsAddresses) if (d.AddressFamily == AddressFamily.InterNetwork) l.Add(d.ToString());
			}
		}
		catch { }
		return DnsSnapshot.UsableUplinkDns(l);
	}

	[DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")] static extern uint DnsFlushResolverCacheNative();
	/// <summary>پاک کردن کش DNS ویندوز بدون اجرای ipconfig.</summary>
	internal static void FlushDns() { try { DnsFlushResolverCacheNative(); } catch { Run("ipconfig", "/flushdns"); } }

	/// <summary>بعد از هر قطع: پاک‌سازی سبک، و اگر اینترنت برنگشت، مرحله‌های عمیق‌تر.</summary>
	internal static void AfterDisconnect(IProgress<string> log)
	{
		Cleanup(false, log);
		// Pass 5: چند آزمون با فاصله (مسیرها/کش بعد از حذف کارت چند ثانیه طول می‌کشد)، و ری‌استارت کارت فیزیکی فقط اگر
		// باقی‌ماندهٔ تونل هنوز هست (RepairPolicy) — قبلاً با یک آزمون ناموفق Wi-Fi/کابل خودکار ری‌استارت می‌شد.
		bool ok = false;
		for (int i = 0; i < RepairPolicy.AutoProbes && !ok; i++)
		{
			if (i > 0) Thread.Sleep(RepairPolicy.AutoProbeGapMs);
			ok = Probe();
		}
		if (ok) return;
		string left = Tunnel.Leftovers();
		if (left != null) { Tunnel.EnsureClean(log); left = Tunnel.Leftovers(); }
		if (!RepairPolicy.RestartPhysicalAdapter(ok, left != null, manual: false))
		{
			log?.Report(Err.Note(Err.NetNotRestored, "چیزی از تونل نمانده؛ کارت شبکه خودکار ری‌استارت نشد. اگر اینترنت کار نمی‌کند «ترمیم اینترنت سیستم» را بزنید"));
			return;
		}
		log?.Report(Err.Note(Err.NetNotRestored, "باقی‌ماندهٔ تونل: " + left + " — مرحلهٔ عمیق‌تر ترمیم…"));
		Deep(log);
	}

	/// <summary>full = دکمهٔ «ترمیم اینترنت سیستم» (موتورهای جامانده، پروکسی WinHTTP، و همیشه مرحلهٔ عمیق اگر لازم شد).</summary>
	internal static void Cleanup(bool full, IProgress<string> log = null)
	{
		RestoreDns(log);
		if (full) { int k = Proc.KillStrays(); if (k > 0) log?.Report(Err.Note(Err.StraysKilled, $"{k} پردازش")); }
		// مسیرهای جامانده (IPv4 و IPv6)، قواعد NRPT که sing-box برای DNS می‌سازد، و کش DNS
		Ps("Get-NetRoute -InterfaceAlias 'RahVPN*' -ErrorAction SilentlyContinue | Remove-NetRoute -Confirm:$false -ErrorAction SilentlyContinue; "
			+ "Get-DnsClientNrptRule -ErrorAction SilentlyContinue | Where-Object { $_.Comment -like '*sing-box*' -or $_.Comment -like '*RahVPN*' } | Remove-DnsClientNrptRule -Force -ErrorAction SilentlyContinue; "
			+ "Clear-DnsClientCache -ErrorAction SilentlyContinue");
		if (RemoveLeftoverAdapter()) log?.Report(Err.Note(Err.AdapterLeft));
		FlushDns();
		Run("netsh", "interface ip delete destinationcache");
		Run("netsh", "interface ipv6 delete destinationcache");
		// 0.11.6: ARP کارت فیزیکی فقط در ترمیم دستی پاک می‌شود (پاک شدنش بعد از هر قطع، چند لحظه اینترنت سیستم را می‌برید)
		if (full) Run("netsh", "interface ip delete arpcache");
		if (full)
		{
			ClearStaleProxy(log);
			Run("netsh", "winhttp reset proxy");
			if (!Probe()) { log?.Report(Err.Note(Err.NetNotRestored, "ترمیم دستی")); Deep(log, true); }
		}
	}

	/// <summary>0.11.6 fix (مورد ۵): فقط مسیرها، قواعد NRPT sing-box و کش DNS (بدون pnputil/کارت فیزیکی).</summary>
	internal static void CleanupDns()
	{
		Ps("Get-NetRoute -InterfaceAlias 'RahVPN*' -ErrorAction SilentlyContinue | Remove-NetRoute -Confirm:$false -ErrorAction SilentlyContinue; "
			+ "Get-DnsClientNrptRule -ErrorAction SilentlyContinue | Where-Object { $_.Comment -like '*sing-box*' -or $_.Comment -like '*RahVPN*' } | Remove-DnsClientNrptRule -Force -ErrorAction SilentlyContinue; "
			+ "Clear-DnsClientCache -ErrorAction SilentlyContinue");
		FlushDns();
		Run("netsh", "interface ip delete destinationcache");
		Run("netsh", "interface ipv6 delete destinationcache"); // parity with Cleanup: v6 leftovers broke recovery
	}

	/// <summary>تعداد مسیرهای (IPv4/IPv6) روی کارت RahVPN.</summary>
	internal static int OurRoutes()
	{
		var o = Ps("(Get-NetRoute -InterfaceAlias 'RahVPN*' -ErrorAction SilentlyContinue | Measure-Object).Count", 15000);
		return int.TryParse((o ?? "").Trim(), out int n) ? n : 0;
	}

	/// <summary>
	/// v0.10.6 fix2: اینترنت واقعاً آماده است؟ (نه فقط بالا بودن کارت): DNS سیستم یک نام را حل کند و یک مقصد خارجی
	/// (کلادفلر/گوگل) با TCP جواب بدهد. بلافاصله بعد از وصل شدن Wi-Fi معمولاً DHCP/DNS هنوز کامل نیست.
	/// </summary>
	internal static bool Ready()
	{
		var dns = Task.Run(() => { try { return System.Net.Dns.GetHostAddresses("www.cloudflare.com").Length > 0; } catch { return false; } });
		var tcp = Task.Run(() => Tcp("1.1.1.1", 443) || Tcp("8.8.8.8", 53) || Tcp("1.0.0.1", 443));
		try { Task.WaitAll(new Task[] { dns, tcp }, 7000); } catch { }
		return dns.IsCompleted && dns.Result && tcp.IsCompleted && tcp.Result;
	}
	static bool Tcp(string host, int port)
	{
		try
		{
			using var c = new TcpClient();
			var ar = c.BeginConnect(host, port, null, null);
			bool ok = ar.AsyncWaitHandle.WaitOne(3000) && c.Connected;
			try { c.EndConnect(ar); } catch { }
			return ok;
		}
		catch { return false; }
	}

	/// <summary>کارت RahVPN اگر بعد از بسته شدن sing-box هنوز هست (Wintun جامانده) حذف می‌شود.</summary>
	static bool RemoveLeftoverAdapter()
	{
		if (Proc_SingBoxRunning()) return false; // نسخهٔ در حال اجرا را دست نزن
		bool present = NetworkInterface.GetAllNetworkInterfaces().Any(n => n.Name.StartsWith("RahVPN", StringComparison.OrdinalIgnoreCase));
		string o = Ps("$a = Get-NetAdapter -IncludeHidden -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'RahVPN*' }; "
			+ "foreach ($x in $a) { Disable-NetAdapter -InputObject $x -Confirm:$false -ErrorAction SilentlyContinue; if ($x.PnPDeviceID) { pnputil /remove-device \"$($x.PnPDeviceID)\" | Out-Null; 'removed' } }");
		return present || (o?.Contains("removed") ?? false);
	}
	static bool Proc_SingBoxRunning()
	{
		foreach (var x in Process.GetProcessesByName("sing-box"))
			try { if (x.MainModule.FileName.StartsWith(Paths.Engine(""), StringComparison.OrdinalIgnoreCase)) return true; } catch { } finally { x.Dispose(); }
		return false;
	}

	/// <summary>مرحلهٔ عمیق: تجدید DHCP و راه‌اندازی دوبارهٔ کارت(های) فیزیکی فعال — همان کاری که ریستارت لپ‌تاپ می‌کرد.</summary>
	static DateTime lastDeep = DateTime.MinValue;
	static void Deep(IProgress<string> log, bool force = false)
	{
		// خودکار حداکثر هر ۱۰ دقیقه یک بار (اگر اینترنت خود کاربر قطع است، کارت را مدام ری‌استارت نکن)
		if (!force && (DateTime.UtcNow - lastDeep).TotalMinutes < 10) { log?.Report("ترمیم عمیق اخیراً انجام شده؛ این بار رد شد."); return; }
		// v0.10.6: وقتی Wi-Fi/کابل خاموش است ری‌استارت کارت فایده ندارد (قبلاً E402 و E403 بیهوده و ۳۰ ثانیه تأخیر)
		if (!force && !NetWatch.EvaluateNotDown()) { log?.Report("شبکهٔ فیزیکی قطع است؛ ترمیم عمیق لازم نیست — منتظر برگشت شبکه."); return; }
		lastDeep = DateTime.UtcNow;
		log?.Report("راه‌اندازی دوبارهٔ کارت شبکه (چند ثانیه اینترنت قطع می‌شود)…");
		Ps("Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.Status -eq 'Up' } | Restart-NetAdapter -Confirm:$false -ErrorAction SilentlyContinue", 40000);
		Run("ipconfig", "/renew", 30000);
		for (int i = 0; i < 10; i++) { if (Probe()) { log?.Report("اینترنت مستقیم برگشت ✓"); return; } Thread.Sleep(2000); }
		log?.Report(Err.Note(Err.NetRestartFail, "اتصال Wi-Fi/کابل یا مودم را بررسی کنید"));
	}

	/// <summary>اینترنت مستقیم (بدون تونل) کار می‌کند؟ چند مقصد داخلی و خارجی؛ یکی کافی است.</summary>
	internal static bool Probe()
	{
		var targets = new (string Host, int Port)[] { ("1.1.1.1", 443), ("8.8.8.8", 53), ("178.22.122.100", 53), ("www.aparat.com", 443) };
		// 0.11.6: اولین مقصدِ جواب‌داده کافی است (قبلاً Task.WaitAll منتظر کندترین/بسته‌ترین مقصد می‌ماند: هر آزمون ۴ ثانیه)
		return TunTeardown.AnyTrue(targets.Select(t => (Func<bool>)(() =>
		{
			using var c = new TcpClient();
			var ar = c.BeginConnect(t.Host, t.Port, null, null);
			bool ok = ar.AsyncWaitHandle.WaitOne(4000) && c.Connected;
			try { c.EndConnect(ar); } catch { }
			return ok;
		})), TunTeardown.ProbeCapMs);
	}

	static string Ps(string script, int timeout = 20000) =>
		Run("powershell", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"" + script.Replace("\"", "\\\"") + "\"", timeout);

	static volatile bool fwChecked;
	/// <summary>2026-12-29: inbound allow rule for our sing-box.exe (SingBoxFirewall), checked once per app run before the first TUN.</summary>
	internal static void EnsureSingBoxFirewall(IProgress<string> log)
	{
		if (fwChecked) return; fwChecked = true;
		string exe = Paths.Engine("sing-box.exe");
		if (!SingBoxFirewall.Needed(Run("netsh", SingBoxFirewall.ShowArgs, 5000), exe)) return;
		Run("netsh", SingBoxFirewall.DeleteArgs, 5000);
		Run("netsh", SingBoxFirewall.AddArgs(exe), 5000);
		bool ok = !SingBoxFirewall.Needed(Run("netsh", SingBoxFirewall.ShowArgs, 5000), exe);
		log?.Report(ok ? "فایروال ویندوز: اجازهٔ ورودی برای sing-box (کارت TUN تازه) ثبت شد" : "⚠ فایروال ویندوز: قانون sing-box ثبت نشد؛ آزمون داده ممکن است کند باشد");
	}

	static string Run(string exe, string args, int timeout = 15000)
	{
		try
		{
			using var k = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
			var o = k.StandardOutput.ReadToEndAsync();
			var e = k.StandardError.ReadToEndAsync(); // v0.11.2: stderr هم خوانده می‌شود (لولهٔ پرشده پردازش را تا مهلت نگه می‌داشت)
			// v0.11.2: پردازشی که از مهلت گذشت (powershell/netsh گیرکرده) کشته می‌شود؛ قبلاً یتیم می‌ماند و پاک‌سازی بعدی را کند می‌کرد
			if (!k.WaitForExit(timeout)) { try { k.Kill(); } catch { } }
			return o.Wait(1000) ? o.Result : "";
		}
		catch { return ""; }
	}
}

/// <summary>Job Object با KILL_ON_JOB_CLOSE: موتورها با بسته شدن برنامه حتماً بسته می‌شوند.</summary>
internal static class Job
{
	[DllImport("kernel32")] static extern IntPtr CreateJobObject(IntPtr a, string n);
	[DllImport("kernel32")] static extern bool SetInformationJobObject(IntPtr j, int c, ref Info i, int l);
	[DllImport("kernel32")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
	[StructLayout(LayoutKind.Sequential)] struct Basic { public long a, b; public uint Flags; public UIntPtr c, d; public uint e; public UIntPtr f; public uint g, h; }
	[StructLayout(LayoutKind.Sequential)] struct Info { public Basic B; public ulong i1, i2, i3, i4, i5, i6; public UIntPtr m1, m2, m3, m4; }
	static readonly IntPtr h = Create();
	static IntPtr Create()
	{
		IntPtr j = CreateJobObject(IntPtr.Zero, null);
		var i = new Info(); i.B.Flags = 0x2000;
		SetInformationJobObject(j, 9, ref i, Marshal.SizeOf(typeof(Info)));
		return j;
	}
	internal static void Add(Process p) { try { AssignProcessToJobObject(h, p.Handle); } catch { } }
}
