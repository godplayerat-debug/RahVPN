using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using State = Rah.UiText.State;

namespace Rah;

/// <summary>رنگ‌ها و فونت‌های رابط (v0.10.6: ساده‌تر و مدرن‌تر، فونت وزیرمتن).</summary>
internal static class Theme
{
	// پالت فعلی (با تغییر تم عوض می‌شود؛ همهٔ کنترل‌های نقاشی‌شده هنگام رسم از این‌ها می‌خوانند)
	internal static Color Bg, Surface, Surface2, Line, Fg, Dim;
	internal static bool Dark = true;
	internal static readonly Color Green = Color.FromArgb(16, 185, 129), Red = Color.FromArgb(244, 63, 94), Amber = Color.FromArgb(245, 158, 11),
		Teal = Color.FromArgb(20, 184, 166), Sky = Color.FromArgb(6, 182, 212), Indigo = Color.FromArgb(99, 102, 241), Violet = Color.FromArgb(139, 92, 246);
	internal static Color Accent => Indigo;
	static Theme() => Set(true);
	internal static void Set(bool dark)
	{
		Dark = dark;
		if (dark) { Bg = Color.FromArgb(10, 13, 22); Surface = Color.FromArgb(20, 24, 38); Surface2 = Color.FromArgb(28, 33, 51); Line = Color.FromArgb(40, 46, 68); Fg = Color.FromArgb(236, 240, 248); Dim = Color.FromArgb(139, 148, 170); }
		else { Bg = Color.FromArgb(244, 246, 251); Surface = Color.White; Surface2 = Color.FromArgb(238, 241, 248); Line = Color.FromArgb(222, 227, 238); Fg = Color.FromArgb(17, 24, 39); Dim = Color.FromArgb(100, 112, 135); }
	}
	/// <summary>تم ویندوز (برای حالت «هماهنگ با سیستم»).</summary>
	internal static bool SystemDark()
	{
		try { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue("AppsUseLightTheme") is int v && v == 0; }
		catch { return true; }
	}
	[DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);
	/// <summary>نوار عنوان ویندوز هم با تم هماهنگ شود (ویندوز ۱۰ ۲۰H1+ و ۱۱).</summary>
	internal static void TitleBar(IntPtr h)
	{
		try { int v = Dark ? 1 : 0; if (DwmSetWindowAttribute(h, 20, ref v, 4) != 0) DwmSetWindowAttribute(h, 19, ref v, 4); } catch { }
		try { int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4); } catch { } // گوشه‌های گرد ویندوز ۱۱
	}
	internal static Color Mix(Color a, Color b, float t) =>
		Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

	static readonly PrivateFontCollection pfc = new();
	static readonly FontFamily family = LoadFamily();
	[DllImport("gdi32.dll")] static extern IntPtr AddFontMemResourceEx(IntPtr pb, uint cb, IntPtr pdv, ref uint pc);
	static FontFamily LoadFamily()
	{
		try
		{
			foreach (var n in new[] { "Rah.Vazirmatn-Regular.ttf", "Rah.Vazirmatn-Bold.ttf" })
			{
				using var s = typeof(Theme).Assembly.GetManifestResourceStream(n);
				if (s == null) continue;
				var b = new byte[s.Length]; s.Read(b, 0, b.Length);
				IntPtr p = Marshal.AllocCoTaskMem(b.Length); Marshal.Copy(b, 0, p, b.Length);
				uint c = 0; AddFontMemResourceEx(p, (uint)b.Length, IntPtr.Zero, ref c); // برای رندر GDI (Label/TextRenderer)
				pfc.AddMemoryFont(p, b.Length);                                         // برای GDI+
			}
			if (pfc.Families.Length > 0) return pfc.Families[0];
		}
		catch { }
		return new FontFamily("Segoe UI");
	}
	internal static Font F(float size, FontStyle st = FontStyle.Regular)
	{
		try { return new Font(family, size, st); } catch { return new Font("Segoe UI", size, st); }
	}
	internal static Image Logo()
	{
		try { using var s = typeof(Theme).Assembly.GetManifestResourceStream("Rah.logo.png"); return s == null ? null : new Bitmap(Image.FromStream(s)); } catch { return null; }
	}
	/// <summary>پرچم کشور از منابع داخلی (کد دوحرفی ISO).</summary>
	internal static Image Flag(string cc)
	{
		if (string.IsNullOrEmpty(cc) || cc.Length != 2) return null;
		try { using var s = typeof(Theme).Assembly.GetManifestResourceStream("Rah.flag." + cc.ToLowerInvariant()); return s == null ? null : new Bitmap(Image.FromStream(s)); } catch { return null; }
	}
	internal static string CountryName(string cc)
	{
		try { return new System.Globalization.RegionInfo(cc).EnglishName; } catch { return cc; }
	}
	internal static GraphicsPath Round(Rectangle r, int rad)
	{
		var p = new GraphicsPath(); int d = rad * 2;
		p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
		p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
		return p;
	}
}

internal sealed class MainForm : Form
{
	/// <summary>
	/// v0.11.2: نسخه از خود فایل (InformationalVersion = &lt;Version&gt; فایل csproj). باگ: ثابت دستی "0.11.0" در ساخت 0.11.1 جا مانده بود؛
	/// عنوان پنجره و برچسب «نسخهٔ …» 0.11.0 نشان می‌دادند و بررسی به‌روزرسانی/heartbeat نسخهٔ اشتباه می‌فرستاد (0.11.1 «جدیدتر» دیده می‌شد).
	/// </summary>
	internal static readonly string Version = VersionCmp.Plain(InfoVersion(), "0.11.3");
	static string InfoVersion()
	{
		try { return ((System.Reflection.AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(typeof(MainForm).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute)))?.InformationalVersion; }
		catch { return null; }
	}
	/// <summary>Pass 5: نسخه + commit ساخت (InformationalVersion، در CI با SourceRevisionId پر می‌شود).</summary>
	internal static string Build
	{
		get
		{
			try
			{
				var a = (System.Reflection.AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(typeof(MainForm).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute));
				var v = a?.InformationalVersion ?? Version; int i = v.IndexOf('+');
				return i > 0 && v.Length > i + 8 ? v.Substring(0, i + 8) : v;
			}
			catch { return Version; }
		}
	}
	const string Telegram = "https://t.me/rahvpnconnect";
	static readonly string[] AllModeNames = { "خروجی غیرایرانی", "خروجی غیرایرانی", "WireGuard (سریع)", "MASQUE (پایدار)", "Psiphon",
		"رفع فیلتر", "ترکیبی (گوگل جدا)",
		"کانفیگ رایگان", "Tor", "VPN فایرفاکس", "Ghostunnel", "Windscribe", "Proton VPN", "Veilora", "کانفیگ رایگان هوشمند", "VPN Gate", "TunnelBear" }; // beginner names; technical detail lives in each method's settings/description // Outline removed: Direct = 5 … Proton = 12, Veilora = 13, SmartAi = 14 (Mode.cs, SavedMode migration)
	/// <summary>Mode names by Mode value (index = Mode). The combo holding them is hidden (chips/planets are the UI and
	/// Veilora has neither while deferred); filtering Veilora out here would shift SmartAi (14) onto Veilora's index.</summary>
	static readonly string[] ModeNames = AllModeNames;
	/// <summary>v0.12.0: توضیح گزینهٔ «ترکیبی» زیر تراشه‌ها.</summary>
	internal const string HybridNote = "گوگل/یوتیوب: مستقیم به IP تمیز گوگل. بقیه: مستقیم و WARP هم‌زمان؛ برنده تا پایان اتصال می‌ماند.";

	readonly Label badge, method, info, uptime, errLine, methodNote;
	// v0.11.0: گزینه‌های اتصال مستقیم (راه خروج، راهبرد ByeDPI) — هر گزینه با توضیح یک‌خطی
	readonly Label optBranchLbl, optStratLbl, optBranchDesc, optStratDesc;
	readonly ComboBox optBranch, optStrat;
	// v0.11.1 (از اندروید 2ad889b): راه خروج دستی — دو ردیف مسیر (WireGuard/MASQUE: اتصال WARP؛ ترکیبی: WARP و بخش مستقیم)
	// و سه انتخاب‌گر کشور Psiphon (۰: راه خروج مستقیم، ۱ و ۲: همان دو ردیف مسیر) که فقط با گزینهٔ Psiphon دیده می‌شوند
	readonly Label[] rtLbl, rtDesc, rgLbl; readonly ComboBox[] rt, rg;
	readonly bool[] rtShown = new bool[2], rgShown = new bool[3];
	bool optLoading;
	// v0.11.0: Visible پیش از نمایش فرم همیشه false برمی‌گرداند؛ چیدمان از این پرچم‌ها می‌خواند (نه از Visible)
	bool optShown, noteShown;
	// 0.12.0-free-configs: «کانفیگ رایگان» country row (only in Mode.Free; methods.txt free.country)
	readonly Label freeLbl, freeDesc; readonly ComboBox freeCombo; bool freeShown, freeCountryShown;
	// hub rows next to it (Mode.Free + Mode.SmartAi): free.list / free.protocol / free.format / free.mirror
	readonly Label freeListLbl, freeListDesc, freeProtoLbl, freeProtoDesc, freeFmtLbl, freeFmtDesc, freeMirrorLbl, freeMirrorDesc, prioLbl, prioDesc;
	readonly ComboBox freeListCombo, freeProtoCombo, freeFmtCombo, freeMirrorCombo, prioCombo;
	// 0.13.0-tor: «پل Tor» row (+ manual bridges box); 0.13.0-fenix: Mozilla sign-in row («VPN فایرفاکس»)
	readonly Label torLbl, torDesc, torBrLbl, torExitLbl, torExitDesc, vgCountryLbl, vgCountryDesc, vgProtoLbl, vgProtoDesc, vgSortLbl, vgSortDesc, fxLbl, fxDesc, fxCountryLbl, fxCountryDesc, fxAcctLbl, fxBtnLbl, ghLbl, ghDesc, ghCountryLbl, ghCountryDesc, ghTransportLbl, ghTransportDesc, ghQuotaLbl; readonly ComboBox torCombo, torExitCombo, vgCountryCombo, vgProtoCombo, vgSortCombo, fxCountry, fxAcct, ghCountry, ghTransport; readonly TextBox torBridges; readonly Button fxLogin, fxQuota, fxRemove, ghLogin, ghQuota; bool torShown, torBrShown, torExitShown, vgShown, fxShown, ghShown, fxCountriesLoaded, ghCountriesLoaded, fxQuotaBusy; DateTime fxCountriesAt;
	// batch 2 + item 2: Windscribe / Proton VPN rows (one set, texts of the chosen source): exit country, official site (config captured automatically), config status + delete all — NO manual import row
	readonly Label wgCountryLbl, wgCountryDesc, wgSiteLbl, wgSiteDesc, wgImpLbl, wgImpDesc, wgFreeLbl, wgFreeDesc, wgSignupLbl, wgSignupDesc; readonly ComboBox wgCountry; readonly Button wgSite, wgClear, wgFree, wgSignup; bool wgShown, wgFreeShown, wgSignupShown; // signup row only while signed out
	// Veilora rows: server/country pick, CDN-mode toggle, official site (subscription link captured automatically), quota, status + delete — NO manual import row
	readonly Label vlPickLbl, vlPickDesc, vlCdnLbl, vlCdnDesc, vlSiteLbl, vlSiteDesc, vlQuotaLbl, vlImpLbl, vlImpDesc; readonly ComboBox vlPick; readonly Button vlCdn, vlSite, vlQuota, vlClear; bool vlShown;
	/// <summary>0.12.0-free-configs: «خودکار» + every country of the source (FreeConfig.Countries).</summary>
	internal static readonly Opt[] FreeCountries = new[] { new Opt("", FreeConfig.Title(""), "همهٔ ۶۶ کشور با سهم مساوی (نوبتی)؛ هر خروجی خارجی قبول است", "۶۶ کشور نوبتی؛ هر خروجی خارجی") }
		.Concat(FreeConfig.Countries.Select(c => new Opt(c.Code, FreeConfig.Title(c.Code), $"فقط کانفیگ‌هایی که خروجی واقعی‌شان {c.Name} است (آزمون شده)", $"فقط خروجی {c.Name} (آزمون می‌شود)"))).ToArray();
	readonly ToolTip optTip = new();
	readonly LinkLabel banner, details;
	readonly System.Windows.Forms.Timer remoteTimer = new() { Interval = 3600_000 }, beatTimer = new() { Interval = 600_000 };
	readonly System.Windows.Forms.Timer watch = new() { Interval = 5000 }, clock = new() { Interval = 1000 };
	Remote.Info remote; string bannerUrl; readonly System.Collections.Generic.HashSet<string> seen = new();
	readonly PowerOrb power;
	readonly ComboBox mode, region;
	readonly RoundPanel statsCard, infoCard;
	readonly StatCell stDown, stUp, stPing, stExit, stTime;
	readonly Chip[] chips;
	long lastRx = -1, lastTx = -1, lastPRx = -1, lastPTx = -1; int pingMs = -1;
	readonly SpeedMeter meter = new(); // 0.11.6 fix: backlog of TUN bytes not yet on the wire (upload buffered by the engine)
	readonly System.Diagnostics.Stopwatch rateSw = new();
	readonly TextBox logBox;
	readonly ToolStripMenuItem irItem, thSys, thLight, thDark;
	ToolStripMenuItem[] scanItems, waitItems, kindItems;
	/// <summary>0.11.6 exit-prefs: تنظیم «نوع اتصال» (اسکن کامل تا زمان تعیین‌شده / اسکن سریع و اتصال سریع)؛ ذخیره در methods.txt (scan.kind).</summary>
	void SetFullScan(bool full)
	{
		Methods.FullScan = full;
		Methods.Save();
		if (kindItems != null) foreach (var it in kindItems) it.Checked = (bool)it.Tag == Methods.FullScan;
		Log("سریع یا بهترین: " + ScanKind.Title(Methods.FullScan) + " (از اتصال بعدی)");
	}
	/// <summary>0.11.6: تنظیم «مهلت اتصال» (درخواست کاربر): حداکثر انتظار برای وصل شدن؛ ذخیره در methods.txt (connect.wait).</summary>
	void SetConnectSeconds(int sec)
	{
		Methods.ConnectSeconds = ConnectWait.Valid(sec);
		Methods.Save();
		if (waitItems != null) foreach (var it in waitItems) it.Checked = (int)it.Tag == Methods.ConnectSeconds;
		Log("حداکثر انتظار برای اتصال: " + ConnectWait.Title(Methods.ConnectSeconds) + " (از اتصال بعدی)");
	}
	/// <summary>0.11.5-test: تنظیم «زمان اسکن» ذخیره می‌شود (methods.txt، کلید scan.budget) و از اتصال بعدی اعمال می‌شود.</summary>
	void SetScanSeconds(int sec)
	{
		Methods.ScanSeconds = ScanLevel.Options.Contains(sec) ? sec : ScanLevel.Default;
		Methods.Save();
		if (scanItems != null) foreach (var it in scanItems) it.Checked = (int)it.Tag == Methods.ScanSeconds;
		Log("زمان جست‌وجوی روش: " + ScanLevel.For(Methods.ScanSeconds).Title + " (از اتصال بعدی)");
	}
	readonly Label nameLbl, verLbl, modeLbl;
	readonly Button gear; readonly ThemeToggle themeBtn; readonly LinkLabel about;
	// v0.10.6: بخش اعلان‌ها (دکمهٔ زنگوله در سربرگ)
	readonly BellButton bell; System.Collections.Generic.List<Remote.Note> notes = new();
	string themePref = "system"; // system | light | dark
	static readonly (string Code, string Name)[] Regions = {
		("", "کشور: خودکار"), ("DE", "آلمان"), ("NL", "هلند"), ("GB", "انگلستان"), ("FR", "فرانسه"), ("US", "آمریکا"), ("CA", "کانادا"),
		("SE", "سوئد"), ("FI", "فنلاند"), ("NO", "نروژ"), ("DK", "دانمارک"), ("CH", "سوئیس"), ("AT", "اتریش"), ("BE", "بلژیک"),
		("IE", "ایرلند"), ("ES", "اسپانیا"), ("IT", "ایتالیا"), ("PL", "لهستان"), ("CZ", "چک"), ("RO", "رومانی"), ("RS", "صربستان"),
		("LT", "لیتوانی"), ("JP", "ژاپن"), ("SG", "سنگاپور"), ("IN", "هند"), ("ID", "اندونزی"), ("AU", "استرالیا") };

	Tunnel tunnel; bool busy, stopping;
	bool closing, closeReady; // P0 FormClosing: first close is cancelled and cleanup runs async; closeReady lets the real close through
	// v0.10.6: فقط یک جریان اتصال/مسابقه/ترمیم در هر لحظه (ماشین حالت سریالی). درخواست تازه جریان قبلی را لغو می‌کند
	// و تا پاک‌سازی کامل آن (موتورها، پورت‌ها، sing-box) صبر می‌کند؛ بعد شروع می‌شود.
	readonly SemaphoreSlim flowGate = new(1, 1);
	// Manual-connect gate (batch 2): ONLY the power-button connect entry takes it, so a double-click race cannot
	// start two manual connects. Cancel/disconnect, method switch (PickMethod) and internal recovery/reconnect
	// (Reconnect, Watchdog, ConnectionDropped) never take it and are never blocked by it.
	static int _manualConnect;
	CancellationTokenSource flowCts; int flowGen, connGen; string connUplink;
	bool irDirect = true;
	// نگهبان اتصال
	bool wantConnected, probing, dropNoted, recovering; int deadProbes, okTicks; // speed S2: MeasurePing every 4th ok tick
	DateTime connectedAt; DateTime probingSince;
	int holdFailures; // field1 escalation: stage-1 restart failures in this outage (stage 2 = fresh race under blocker)
	// 0.11.6: پایش پیوستهٔ عبور داده و ترمیم سریع (LinkHealth)؛ ساعت یکنواخت برای آن
	readonly LinkHealth health = new LinkHealth(); readonly System.Diagnostics.Stopwatch healthClock = System.Diagnostics.Stopwatch.StartNew();
	// 2026-12-30 grace: TUN-up moment + the connGen that will own the watchdog (connGen++ runs after ConnectAsync returns)
	TimeSpan tunReadyAt; int tunReadyGen = -1;
	// گزارش خطا به ورکر: حداکثر ۲۰ بار در هر اجرا و هر کد حداکثر یک بار در دقیقه
	static readonly string SettingsFile = Path.Combine(Paths.Root, "settings.txt");
	const int W = 380, HCompact = 640;
	// v0.11.0: همه‌چیز زیر سربرگ داخل یک پنل قابل پیمایش است؛ پانویس (جزئیات/تلگرام) همیشه پایین پنجره می‌ماند.
	// روی صفحه‌های ۷۶۸ پیکسلی با گزینه‌های مستقیم، پنجره به اندازهٔ ناحیهٔ کاری محدود می‌شود و بقیه با پیمایش دیده می‌شود.
	// 0.11.6 fix (مورد ۱): نشان وضعیت (و نوار نسخهٔ جدید) بیرون پنل پیمایش و ثابت بالای آن؛ پیمایش آن را از دید بیرون نمی‌برد
	const int BodyTop = 100, FooterH = 36, MinH = 360;
	ScrollBody body;
	/// <summary>0.11.6 fix (مورد ۳): گزارش داخل خود پنجره (سمت چپ)، نه پنجرهٔ جدا.</summary>
	Panel logPanel; bool detailsOn; WinButton closeBtn, minBtn;
	internal const int LogW = 360;
	int CurW => W + (detailsOn ? LogW : 0);

	internal MainForm()
	{
		Text = "راه VPN " + Version;
		themePref = ReadThemePref(); Theme.Set(themePref == "system" ? Theme.SystemDark() : themePref == "dark");
		Font = Theme.F(10f);
		BackColor = Theme.Bg; ForeColor = Theme.Fg;
		RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
		FormBorderStyle = FormBorderStyle.None; MaximizeBox = false; DoubleBuffered = true;
		ClientSize = new Size(W, HCompact); StartPosition = FormStartPosition.CenterScreen;
		try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

		// ── سربرگ: لوگو، نام، نسخه، چرخ‌دنده ──
		// پنجرهٔ بدون قاب: نوار عنوان خودمان (کشیدن، کوچک‌کردن، بستن)
		var logo = new PictureBox { Image = Theme.Logo(), SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(16, 12, 34, 34), BackColor = Color.Transparent };
		Controls.Add(logo);
		nameLbl = Lbl("راه VPN", Theme.F(12f, FontStyle.Bold), Theme.Fg, 58, 9, 108, 22); Controls.Add(nameLbl);
		verLbl = Lbl("نسخهٔ " + Version, Theme.F(7.5f), Theme.Dim, 58, 31, 108, 14); Controls.Add(verLbl);
		// زنگولهٔ اعلان‌ها: کنار نام برنامه، در فضای خالی سربرگ (بقیهٔ چیدمان دست نمی‌خورد)
		bell = new BellButton { AccessibleName = "اعلان‌ها" };
		bell.Click += (s, e) => OpenNotes();
		new ToolTip().SetToolTip(bell, "اعلان‌ها");
		Controls.Add(bell); UpdateBell();
		foreach (Control c in new Control[] { this, logo, nameLbl, verLbl }) c.MouseDown += DragWindow;
		var close = closeBtn = new WinButton { Glyph = WinButton.Kind.Close, Bounds = new Rectangle(W - 46, 14, 30, 30), AccessibleName = "بستن" };
		close.Click += (s, e) => Close();
		var minimize = minBtn = new WinButton { Glyph = WinButton.Kind.Min, Bounds = new Rectangle(W - 78, 14, 30, 30), AccessibleName = "کوچک کردن" };
		minimize.Click += (s, e) => WindowState = FormWindowState.Minimized;
		Controls.Add(close); Controls.Add(minimize);

		var settingsMenu = new ContextMenuStrip { RightToLeft = RightToLeft.Yes, Font = Theme.F(9.5f), ShowCheckMargin = true, ShowImageMargin = false };
		irItem = new ToolStripMenuItem("سایت‌های ایرانی مستقیم بروند") { CheckOnClick = true, Checked = true, ToolTipText = "سایت‌ها و IPهای ایرانی از تونل رد نمی‌شوند (سریع‌تر و بی‌مشکل با بانک و دولت)" };
		irItem.CheckedChanged += async (s, e) =>
		{
			irDirect = irItem.Checked; SaveSettings();
			Log(irDirect ? "سایت‌های ایرانی مستقیم می‌روند (دامنه‌های ایرانی + IPهای ایران)" : "همهٔ سایت‌ها از تونل می‌روند");
			if (tunnel != null && !busy) { Log("اعمال روی اتصال فعلی…"); await Reconnect(); }
		};
		var split = new ToolStripMenuItem("کدام برنامه‌ها از تونل بروند؟…") { ToolTipText = "جداسازی تونل: برنامه یا سایت مشخصی مستقیم برود یا فقط همان از تونل برود" };
		split.Click += async (s, e) =>
		{
			using var f = new SplitForm();
			f.ShowDialog(this);
			if (!f.Changed) return;
			Log(Split.Active ? $"جداسازی تونل: {Split.Apps.Count} برنامه، {Split.Domains.Count} سایت ({(Split.OnlyMode ? "فقط این‌ها از تونل" : "این‌ها مستقیم")})" : "جداسازی تونل خاموش شد");
			if (tunnel != null && !busy) { Log("اعمال روی اتصال فعلی…"); await Reconnect(); }
		};
		var fix = new ToolStripMenuItem("درست‌کردن اینترنت") { ToolTipText = "ترمیم شبکه: اگر بعد از قطع، اینترنت یا VPNهای دیگر مختل شدند" };
		fix.Click += async (s, e) =>
		{
			if (busy) return;
			wantConnected = false;
			fix.Enabled = false;
			// v0.10.6: ترمیم هم داخل همان جریان تکی اجرا می‌شود (هم‌زمان با مسابقه یا اتصال دوباره اجرا نمی‌شود)
			await Exclusive(async ct =>
			{
				await TeardownAsync(quiet: tunnel == null);
				Log("ترمیم شبکه: موتورهای جامانده، مسیرها، DNS، کارت مجازی و در صورت نیاز کارت شبکه…");
				await Task.Run(() => NetFix.Cleanup(true, new Progress<string>(Log)));
				Log(await Task.Run(() => NetFix.Probe()) ? "ترمیم شبکه انجام شد؛ اینترنت مستقیم کار می‌کند ✓" : Err.Note(Err.NetRestartFail));
			});
			fix.Enabled = true;
		};
		var copy = new ToolStripMenuItem("کپی گزارش برای پشتیبانی");
		copy.Click += (s, e) => { try { Clipboard.SetText(DiagReport()); Log("گزارش عیب‌یابی کپی شد؛ در تلگرام برای ما بفرستید."); } catch { } };
		var logs = new ToolStripMenuItem("پوشهٔ گزارش‌ها");
		logs.Click += (s, e) => { try { Directory.CreateDirectory(Paths.Logs); System.Diagnostics.Process.Start("explorer.exe", Paths.Logs); } catch { } };
		var look = new ToolStripMenuItem("رنگ برنامه");
		thSys = new ToolStripMenuItem("مثل ویندوز"); thLight = new ToolStripMenuItem("روشن"); thDark = new ToolStripMenuItem("تیره");
		thSys.Click += (s, e) => SetThemePref("system"); thLight.Click += (s, e) => SetThemePref("light"); thDark.Click += (s, e) => SetThemePref("dark");
		look.DropDownItems.AddRange(new ToolStripItem[] { thSys, thLight, thDark });
		look.DropDown.RightToLeft = RightToLeft.Yes; ((ToolStripDropDownMenu)look.DropDown).ShowCheckMargin = true; ((ToolStripDropDownMenu)look.DropDown).ShowImageMargin = false;
		look.DropDown.Renderer = new DarkRenderer();
		// 0.11.5-test: «زمان اسکن» (۱۰ / ۲۰ / ۳۰ ثانیه / بدون محدودیت): سقف اتصال تا انتخاب روش، در خودکار و هر روش دستی (جدول ScanLevel)
		var scanTime = new ToolStripMenuItem("زمان جست‌وجوی روش") { ToolTipText = "چقدر برای پیدا کردن و سنجیدن روش‌ها وقت بگذارد (اسکن)" };
		scanItems = ScanLevel.Options.Select(o => { var it = new ToolStripMenuItem(SettingLabel.Of(ScanLevel.For(o).Title, o == ScanLevel.Default)) { Tag = o }; it.Click += (s, e) => SetScanSeconds((int)((ToolStripMenuItem)s).Tag); return it; }).ToArray();
		scanTime.DropDownItems.AddRange(scanItems);
		scanTime.DropDown.RightToLeft = RightToLeft.Yes; ((ToolStripDropDownMenu)scanTime.DropDown).ShowCheckMargin = true; ((ToolStripDropDownMenu)scanTime.DropDown).ShowImageMargin = false;
		scanTime.DropDown.Renderer = new DarkRenderer();
		scanTime.DropDownOpening += (s, e) => { foreach (var it in scanItems) it.Checked = (int)it.Tag == Methods.ScanSeconds; };
		// 0.11.6: «مهلت اتصال» (خودکار / ۳۰ / ۶۰ / ۹۰ / ۱۲۰ / ۱۸۰ ثانیه): سقف وصل شدن اولین روش، جدا از زمان اسکن
		// 0.12.0-conn-time: + «پیش‌فرض: خودکار (حداقل ۱۰ ثانیه)» (انتخاب نه پیش از ثانیهٔ ۱۰)، ۱۰ و ۱۵ ثانیه؛ گزینهٔ پیش‌فرض هر منو «پیش‌فرض: …»
		var waitTime = new ToolStripMenuItem("حداکثر انتظار برای اتصال") { ToolTipText = "مهلت اتصال: اگر تا این وقت وصل نشد، روش بعدی را امتحان می‌کند" };
		waitItems = ConnectWait.Options.Select(o => { var it = new ToolStripMenuItem(ConnectWait.MenuTitle(o)) { Tag = o }; it.Click += (s, e) => SetConnectSeconds((int)((ToolStripMenuItem)s).Tag); return it; }).ToArray();
		waitTime.DropDownItems.AddRange(waitItems);
		waitTime.DropDown.RightToLeft = RightToLeft.Yes; ((ToolStripDropDownMenu)waitTime.DropDown).ShowCheckMargin = true; ((ToolStripDropDownMenu)waitTime.DropDown).ShowImageMargin = false;
		waitTime.DropDown.Renderer = new DarkRenderer();
		waitTime.DropDownOpening += (s, e) => { foreach (var it in waitItems) it.Checked = (int)it.Tag == Methods.ConnectSeconds; };
		// 0.11.6 exit-prefs (درخواست کاربر): «نوع اتصال» — اسکن کامل تا پایان زمان اسکن و بعد بهترین (0.12.0-conn-time: پیش‌فرض)، یا اسکن سریع و اتصال سریع
		var kindMenu = new ToolStripMenuItem("سریع وصل شو یا بهترین را پیدا کن؟") { ToolTipText = "نوع اتصال: اسکن سریع و اتصال سریع، یا اسکن کامل و انتخاب بهترین" };
		kindItems = new[] { false, true }.Select(f => { var it = new ToolStripMenuItem(ScanKind.MenuTitle(f)) { Tag = f }; it.Click += (s, e) => SetFullScan((bool)((ToolStripMenuItem)s).Tag); return it; }).ToArray();
		kindMenu.DropDownItems.AddRange(kindItems);
		kindMenu.DropDown.RightToLeft = RightToLeft.Yes; ((ToolStripDropDownMenu)kindMenu.DropDown).ShowCheckMargin = true; ((ToolStripDropDownMenu)kindMenu.DropDown).ShowImageMargin = false;
		kindMenu.DropDown.Renderer = new DarkRenderer();
		kindMenu.DropDownOpening += (s, e) => { foreach (var it in kindItems) it.Checked = (bool)it.Tag == Methods.FullScan; };
		// manual priority (smartai.priority): default AI advantage, user can give it to Free or turn it off
		var prioMenu = new ToolStripMenuItem("اولویت در خروجی غیرایرانی") { ToolTipText = "پیش‌فرض: کانفیگ رایگان هوشمند زودتر شروع می‌شود و فهرست‌های AI اول‌اند؛ اختیاری است" };
		foreach (var o in Methods.SmartAiPriorities) { var it = new ToolStripMenuItem(o.Title + " — " + o.Hint) { Tag = o.Id }; it.Click += (s2, e2) => { Methods.SmartAiPriority = (string)((ToolStripMenuItem)s2).Tag; Methods.Save(); Log("اولویت در خروجی غیرایرانی: " + Methods.Find(Methods.SmartAiPriorities, Methods.SmartAiPriority).Title + " (از اتصال بعدی)"); LoadRoutes(); }; prioMenu.DropDownItems.Add(it); }
		prioMenu.DropDown.RightToLeft = RightToLeft.Yes; ((ToolStripDropDownMenu)prioMenu.DropDown).ShowCheckMargin = true; ((ToolStripDropDownMenu)prioMenu.DropDown).ShowImageMargin = false;
		prioMenu.DropDown.Renderer = new DarkRenderer();
		prioMenu.DropDownOpening += (s2, e2) => { foreach (ToolStripMenuItem it in prioMenu.DropDownItems) it.Checked = (string)it.Tag == Methods.SmartAiPriority; };
		var motion = new ToolStripMenuItem("حرکت کمتر سیاره‌ها") { CheckOnClick = true, Checked = OrbitPrefs.ReduceMotion, ToolTipText = "مصرف کمتر پردازنده و باتری" };
		motion.CheckedChanged += (s, e) => { OrbitPrefs.ReduceMotion = motion.Checked; OrbitPrefs.Save(); if (orbit != null) { orbit.ReduceMotion = motion.Checked; orbit.Retime(); } };
		var classic = new ToolStripMenuItem("نمای ساده (پنجرهٔ کوچک)") { CheckOnClick = true, Checked = OrbitPrefs.Classic };
		classic.CheckedChanged += (s, e) => { OrbitPrefs.Classic = classic.Checked; OrbitPrefs.Save(); Log("رابط " + (classic.Checked ? "کلاسیک" : "خورشید") + " از اجرای بعدی برنامه"); };
		var browsers = new ToolStripMenuItem("مرورگرهای جدا…") { ToolTipText = "هر مرورگر هویت و روش اتصال خودش را دارد؛ بدون روشش هیچ داده‌ای نمی‌رود" };
		browsers.Click += (s2, e2) => { var f = new BrowsersForm(Log); f.Show(this); };

		// MLM stability settings: main connection settings, all methods/routes
		var stab = new ToolStripMenuItem("پایداری اتصال");
		var scanMode = new ToolStripMenuItem("جست‌وجوی سرور");
		foreach (var m in StabilityPlan.ScanModes) { var it = new ToolStripMenuItem(m.Title + " — " + m.Hint) { Tag = m.Id }; it.Click += (s2, e2) => { Methods.StabilityScan = (string)((ToolStripMenuItem)s2).Tag; Methods.Save(); Log("جست‌وجوی سرور: " + StabilityPlan.Scan(Methods.StabilityScan).Title + " (از اتصال بعدی)"); }; scanMode.DropDownItems.Add(it); }
		scanMode.DropDownOpening += (s2, e2) => { foreach (ToolStripMenuItem it in scanMode.DropDownItems) it.Checked = (string)it.Tag == Methods.StabilityScan; };
		var obfMode = new ToolStripMenuItem("پنهان‌کردن اتصال");
		foreach (var o in StabilityPlan.Obfuscations) { var it = new ToolStripMenuItem(o.Title + " — " + o.Hint) { Tag = o.Id }; it.Click += (s2, e2) => { Methods.StabilityObf = (string)((ToolStripMenuItem)s2).Tag; Methods.Save(); Log("پنهان‌کردن اتصال: " + StabilityPlan.Obf(Methods.StabilityObf).Title + " (از اتصال بعدی)"); }; obfMode.DropDownItems.Add(it); }
		obfMode.DropDownOpening += (s2, e2) => { foreach (ToolStripMenuItem it in obfMode.DropDownItems) it.Checked = (string)it.Tag == Methods.StabilityObf; };
		var retryIt = new ToolStripMenuItem("اگر وصل نشد، راه دیگر را امتحان کن") { CheckOnClick = true, Checked = Methods.StabilityRetry };
		retryIt.CheckedChanged += (s2, e2) => { Methods.StabilityRetry = retryIt.Checked; Methods.Save(); };
		var kaIt = new ToolStripMenuItem("زنده نگه‌داشتن اتصال") { CheckOnClick = true, Checked = Methods.KeepaliveOn, ToolTipText = "Keepalive: پیام‌های کوچک دوره‌ای تا اتصال خوابش نبرد و قطع نشود" };
		kaIt.CheckedChanged += (s2, e2) => { Methods.KeepaliveOn = kaIt.Checked; Methods.Save(); Log("زنده نگه‌داشتن اتصال " + (kaIt.Checked ? "روشن" : "خاموش") + " (از اتصال بعدی)"); };
		var kaMode = new ToolStripMenuItem("فاصلهٔ پیام زنده‌ماندن…") { ToolTipText = "فاصلهٔ Keepalive، از تا ثانیه (تصادفی بین این دو)" };
		kaMode.Click += (s2, e2) =>
		{
			using var f = new Form { Text = "فاصلهٔ پیام زنده‌ماندن", RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(300, 150), StartPosition = FormStartPosition.CenterParent };
			var fromBox = new NumericUpDown { Minimum = 1, Maximum = 3600, Value = Methods.KeepaliveFrom, Bounds = new Rectangle(170, 20, 80, 28) };
			var toBox = new NumericUpDown { Minimum = 1, Maximum = 3600, Value = Methods.KeepaliveTo, Bounds = new Rectangle(170, 60, 80, 28) };
			f.Controls.AddRange(new Control[] { new Label { Text = "از (ثانیه)", Bounds = new Rectangle(20, 24, 130, 24) }, fromBox,
				new Label { Text = "تا (ثانیه)", Bounds = new Rectangle(20, 64, 130, 24) }, toBox,
				new Label { Text = "برابر = فاصلهٔ ثابت؛ پیش‌فرض ۸ تا ۱۲", Bounds = new Rectangle(20, 96, 260, 24) } });
			var ok = new Button { Text = "ذخیره", DialogResult = DialogResult.OK, Bounds = new Rectangle(170, 118, 80, 28) };
			f.Controls.Add(ok); f.AcceptButton = ok;
			if (f.ShowDialog(this) != DialogResult.OK) return;
			int from = (int)fromBox.Value, to = (int)toBox.Value;
			if (!StabilityPlan.ValidRange(from, to)) { Log("پیام زنده‌ماندن: «از» باید کمتر یا برابر «تا» باشد"); return; }
			Methods.KeepaliveFrom = from; Methods.KeepaliveTo = to; Methods.Save();
			Log($"پیام زنده‌ماندن: از {from} تا {to} ثانیه" + (from == to ? " (ثابت)" : " (تصادفی)") + " (از اتصال بعدی)");
		};
		foreach (var sub in new[] { scanMode, obfMode }) { sub.DropDown.RightToLeft = RightToLeft.Yes; ((ToolStripDropDownMenu)sub.DropDown).ShowCheckMargin = true; ((ToolStripDropDownMenu)sub.DropDown).ShowImageMargin = false; sub.DropDown.Renderer = new DarkRenderer(); }
		stab.DropDownItems.AddRange(new ToolStripItem[] { scanMode, obfMode, retryIt, kaIt, kaMode });
		stab.DropDown.RightToLeft = RightToLeft.Yes; ((ToolStripDropDownMenu)stab.DropDown).ShowCheckMargin = true; ((ToolStripDropDownMenu)stab.DropDown).ShowImageMargin = false; stab.DropDown.Renderer = new DarkRenderer();
		// grouped, beginner order: اتصال، مرورگرها، پایداری، ظاهر، گزارش و ترمیم، درباره (same items, logical homes)
		ToolStripMenuItem Group(string title, params ToolStripItem[] items)
		{
			var g = new ToolStripMenuItem(title);
			g.DropDownItems.AddRange(items);
			g.DropDown.RightToLeft = RightToLeft.Yes; ((ToolStripDropDownMenu)g.DropDown).ShowCheckMargin = true; ((ToolStripDropDownMenu)g.DropDown).ShowImageMargin = false;
			g.DropDown.Renderer = new DarkRenderer();
			return g;
		}
		var aboutItem = new ToolStripMenuItem("دربارهٔ راه — نسخهٔ " + Version);
		aboutItem.Click += (s, e) => { try { System.Diagnostics.Process.Start(Telegram); } catch { try { Clipboard.SetText(Telegram); } catch { } } };
		var killIt = new ToolStripMenuItem("kill switch — هنگام قطع، ترافیک خارجی بسته بماند") { CheckOnClick = true, Checked = Methods.KillSwitch };
		killIt.CheckedChanged += (s2, e2) => { Methods.KillSwitch = killIt.Checked; Methods.Save(); Log("kill switch " + (killIt.Checked ? "روشن" : "خاموش") + " (از قطع بعدی)"); };
		var connGroup = Group("اتصال", irItem, split, new ToolStripSeparator(), kindMenu, scanTime, waitTime, prioMenu, killIt);
		var lookGroup = Group("ظاهر", look, motion, classic);
		var reportGroup = Group("گزارش و ترمیم", copy, logs, new ToolStripSeparator(), fix);
		settingsMenu.Items.AddRange(new ToolStripItem[] { connGroup, browsers, stab, lookGroup, reportGroup, new ToolStripSeparator(), aboutItem });
		this.settingsMenu = settingsMenu;
		settingsMenu.Renderer = new DarkRenderer();
		gear = new Button { Text = "⚙", Font = new Font("Segoe UI Symbol", 13f), ForeColor = Theme.Dim, BackColor = Theme.Bg, FlatStyle = FlatStyle.Flat, Bounds = new Rectangle(W - 118, 14, 30, 30), TabStop = false, Cursor = Cursors.Hand };
		gear.FlatAppearance.BorderSize = 0; gear.FlatAppearance.MouseOverBackColor = Theme.Surface2; gear.AccessibleName = "تنظیمات";
		// کلید تم: یک کلیک بین روشن و تیره جابه‌جا می‌کند
		themeBtn = new ThemeToggle { Bounds = new Rectangle(W - 176, 16, 52, 26) };
		themeBtn.Click += (s, e) => SetThemePref(Theme.Dark ? "light" : "dark");
		new ToolTip().SetToolTip(themeBtn, "تم روشن / تیره");
		Controls.Add(themeBtn);
		new ToolTip().SetToolTip(gear, "تنظیمات");
		gear.Click += (s, e) => settingsMenu.Show(gear, new Point(0, gear.Height));
		Controls.Add(gear);

		banner = new LinkLabel { Visible = false, Bounds = new Rectangle(20, 60, W - 40, 20), TextAlign = ContentAlignment.MiddleCenter, LinkColor = Theme.Amber, ActiveLinkColor = Theme.Fg, Font = Theme.F(9f, FontStyle.Bold) };
		banner.LinkClicked += async (s, e) =>
		{
			if (upd?.Pick != null) { await Guard("به‌روزرسانی", RunUpdate); return; }
			if (bannerUrl != null) try { System.Diagnostics.Process.Start(ArchUrl.For(bannerUrl)); } catch { }
		};
		Controls.Add(banner);

		// ── وضعیت + دکمهٔ اصلی ──
		badge = new Pill { Text = UiText.Look(State.Off).Badge, Font = Theme.F(9.5f, FontStyle.Bold), ForeColor = ToneColor(UiText.Look(State.Off).Tone), Bounds = new Rectangle((W - 176) / 2, 70, 176, 26), UseMnemonic = false };
		power = new PowerOrb { Text = "اتصال", Bounds = new Rectangle((W - 196) / 2, 102, 196, 196) };
		power.Click += async (s, e) => await Toggle();
		Controls.Add(power);
		method = Lbl("", Theme.F(13f, FontStyle.Bold), Theme.Fg, 20, 300, W - 40, 28); method.TextAlign = ContentAlignment.MiddleCenter;
		info = Lbl("برای اتصال روی دکمه بزنید", Theme.F(9f), Theme.Dim, 20, 328, W - 40, 20); info.TextAlign = ContentAlignment.MiddleCenter;
		errLine = Lbl("", Theme.F(8.5f), Theme.Red, 20, 328, W - 40, 20); errLine.TextAlign = ContentAlignment.MiddleCenter; errLine.Visible = false;
		uptime = Lbl("", Theme.F(9f), Theme.Dim, 0, 0, 1, 1); uptime.Visible = false;
		Controls.AddRange(new Control[] { badge, method, info, errLine });

		// ── کارت آمار زنده: دانلود، آپلود، تاخیر ──
		statsCard = new RoundPanel { Bounds = new Rectangle(18, 356, W - 36, 74), BackColor = Theme.Surface };
		int cw = (W - 36 - 16) / 3;
		stDown = new StatCell { Title = "دانلود", Icon = StatCell.Ico.Down, Bounds = new Rectangle(8, 8, cw, 58) };
		stUp = new StatCell { Title = "آپلود", Icon = StatCell.Ico.Up, Bounds = new Rectangle(8 + cw, 8, cw, 58) };
		stPing = new StatCell { Title = "تاخیر", Icon = StatCell.Ico.Ping, Bounds = new Rectangle(8 + 2 * cw, 8, cw, 58) };
		statsCard.Controls.AddRange(new Control[] { stDown, stUp, stPing });
		Controls.Add(statsCard);
		infoCard = new RoundPanel { Bounds = new Rectangle(18, 438, W - 36, 62), BackColor = Theme.Surface };
		int hw = (W - 36 - 16) / 2;
		stExit = new StatCell { Title = "خروجی", Icon = StatCell.Ico.Globe, Bounds = new Rectangle(8, 6, hw, 50), Small = true };
		stTime = new StatCell { Title = "مدت اتصال", Icon = StatCell.Ico.Clock, Bounds = new Rectangle(8 + hw, 6, hw, 50), Small = true };
		infoCard.Controls.AddRange(new Control[] { stExit, stTime });
		Controls.Add(infoCard);
		ResetStats();

		// ── انتخاب حالت با تراشه‌ها (کومبو پنهان فقط نگه‌دارندهٔ مقدار است) ──
		modeLbl = Lbl("روش اتصال", Theme.F(9f, FontStyle.Bold), Theme.Dim, 22, 508, 160, 20); Controls.Add(modeLbl);
		mode = Combo(new Rectangle(0, 0, 10, 10)); mode.Visible = false;
		mode.Items.AddRange(ModeNames);
		Controls.Add(mode);
		// v0.11.0: تراشهٔ «رفع فیلتر» (ByeDPI)؛ v0.12.0: «ترکیبی»
		// 0.12.0-free-configs: «رایگان» (کانفیگ رایگان) is a ninth chip — first row five, second row four (same height, no new row)
		// 0.12.0-free-route (owner's request 2026-12-22): the chip reads «کانفیگ رایگان» (the mode's own name) and moves to the wider second row
		var chipDefs = new (string T, int M)[] { ("خروجی غیرایرانی", 1), ("WireGuard", 2), ("MASQUE", 3), ("Psiphon", 4), ("کانفیگ رایگان", 7), ("رفع فیلتر", 5), ("ترکیبی", 6), ("Tor", 8), ("VPN فایرفاکس", 9), ("Ghostunnel", 10), ("Windscribe", 11), ("Proton", 12), ("Veilora", 13), ("کانفیگ رایگان هوشمند", 14), ("VPN Gate", 15), ("TunnelBear", 16) }; // Outline removed (no chip); rows 5 / 4 / 5 (Veilora hidden)
		if (!VeiloraFeature.Enabled) chipDefs = chipDefs.Where(d => d.M != (int)Mode.Veilora).ToArray(); // Veilora deferred: no chip
		chips = new Chip[chipDefs.Length];
		int c4 = (W - 36 - 24) / 4, c5 = (W - 36 - 32) / 5;
		for (int k = 0; k < chipDefs.Length; k++)
		{
			var d = chipDefs[k];
			var r = k < 5 ? new Rectangle(18 + k * (c5 + 8), 530, c5, 34) : k < 9 ? new Rectangle(18 + (k - 5) * (c4 + 8), 570, c4, 34) : new Rectangle(18 + (k - 9) * (c5 + 8), 610, c5, 34); // ردیف سوم تراشه‌ها (batch 2: پنج‌تایی؛ متن بلند خودش کوچک می‌شود)
			var ch = new Chip { Text = d.T, Index = d.M, Bounds = r, Font = Theme.F(9.5f, FontStyle.Bold) };
			ch.Click += async (s, e) => await PickMethod(((Chip)s).Index, false); // batch 3: chips never disabled; a pick while connected switches (PickMethod)
			chips[k] = ch; Controls.Add(ch);
		}
		mode.EnabledChanged += (s, e) => { foreach (var ch in chips) { ch.Enabled = mode.Enabled; ch.Invalidate(); } };
		// آماده‌ها اول؛ روش‌های نیازمند تنظیم زیر «بیشتر» (owner 2027-01-01)
		var moreBtn = new Button { Text = "بیشتر ▾", Bounds = new Rectangle(18, 610, c5, 34), FlatStyle = FlatStyle.Flat, Font = Theme.F(9.5f, FontStyle.Bold), BackColor = Theme.Surface, ForeColor = Theme.Fg };
		moreBtn.FlatAppearance.BorderColor = Theme.Line;
		bool moreShown = false;
		for (int k = 9; k < chips.Length; k++) chips[k].Visible = false;
		moreBtn.Click += (s, e) => { moreShown = !moreShown; for (int k = 9; k < chips.Length; k++) chips[k].Visible = moreShown; moreBtn.Text = moreShown ? "کمتر ▴" : "بیشتر ▾"; moreBtn.Top = moreShown ? 650 : 610; };
		Controls.Add(moreBtn);
		region = Combo(new Rectangle(18, 676, W - 36, 30)); region.Visible = false;
		foreach (var rg in Regions) region.Items.Add(rg.Code == "" ? rg.Name : $"{rg.Name} ({rg.Code})");
		region.SelectedIndex = 0;
		mode.SelectedIndexChanged += (s, e) => { foreach (var ch in chips) { ch.Selected = ch.Index == mode.SelectedIndex; ch.Invalidate(); } UpdateRegion(); SaveSettings(); };
		region.SelectedIndexChanged += (s, e) => SaveSettings();
		Controls.Add(region);
		// v0.11.0: توضیح اتصال مستقیم / ترکیبی زیر تراشه‌ها
		// v0.12.0: ارتفاع ۴۲ تا دو خط کامل جا شود (با ۳۴ خط دوم توضیح «ترکیبی» بریده می‌شد)
		methodNote = Lbl("", Theme.F(8.5f), Theme.Amber, 18, 676, W - 36, 42); methodNote.Visible = false;
		methodNote.RightToLeft = RightToLeft.Yes; methodNote.TextAlign = ContentAlignment.MiddleRight;
		Controls.Add(methodNote);
		// v0.11.0: گزینه‌های اتصال مستقیم (برچسب سمت راست، کومبو، توضیح یک‌خطی گزینهٔ انتخاب‌شده زیر آن)
		Methods.Load();
		int lw = 92, cx = 18 + lw + 6, cw2 = W - 36 - lw - 6;
		Label OL(string t) { var l = Lbl(t, Theme.F(9f, FontStyle.Bold), Theme.Dim, 18, 0, lw, 30); l.TextAlign = ContentAlignment.MiddleRight; l.Visible = false; Controls.Add(l); return l; }
		Label OD() { var l = Lbl("", Theme.F(8f), Theme.Dim, cx, 0, cw2, 16); l.TextAlign = ContentAlignment.TopRight; l.AutoEllipsis = false; l.Visible = false; Controls.Add(l); return l; } // 0.11.6 fix: توضیح کوتاه؛ اگر باز هم بلند بود دو خط (نه «…»)
		optBranchLbl = OL("راه خروج"); optStratLbl = OL("روش عبور");
		optBranch = OptCombo(new Rectangle(cx, 0, cw2, 30), Methods.DirectModeBranches);
		optStrat = OptCombo(new Rectangle(cx, 0, cw2, 30), Methods.DirectStrategies);
		optBranchDesc = OD(); optStratDesc = OD();
		optBranch.SelectedIndexChanged += (s, e) => OptChanged();
		optStrat.SelectedIndexChanged += (s, e) => OptChanged();
		rtLbl = new[] { OL("مسیر WARP"), OL("بخش مستقیم") };
		rt = new[] { OptCombo(new Rectangle(cx, 0, cw2, 30), Methods.WarpRoutes), OptCombo(new Rectangle(cx, 0, cw2, 30), Methods.HybridDirectRoutes) };
		rtDesc = new[] { OD(), OD() };
		rgLbl = new[] { OL("کشور Psiphon"), OL("کشور Psiphon"), OL("کشور Psiphon") };
		rg = new ComboBox[3];
		for (int k = 0; k < 3; k++)
		{
			var rgc = Combo(new Rectangle(cx, 0, cw2, 30)); rgc.Visible = false; rgc.Font = Theme.F(9.5f, FontStyle.Bold);
			foreach (var rgx in Regions) rgc.Items.Add(rgx.Code == "" ? "خودکار (هر کشوری)" : $"{rgx.Name} ({rgx.Code})");
			rgc.SelectedIndex = 0; Controls.Add(rgc); rg[k] = rgc;
			int ki = k; rgc.SelectedIndexChanged += (s, e) => PsRegionChanged(ki);
		}
		for (int k = 0; k < 2; k++) { int kj = k; rt[k].SelectedIndexChanged += (s, e) => RouteChanged(kj); }
		freeLbl = OL("کشور خروجی"); freeCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), FreeCountries); freeDesc = OD();
		freeCombo.SelectedIndexChanged += (s, e) => FreeChanged();
		freeListLbl = OL("منبع سرورها"); freeListCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), Methods.FreeLists); freeListDesc = OD();
		freeListCombo.SelectedIndexChanged += (s, e) => FreeHubChanged("list");
		freeProtoLbl = OL("نوع اتصال"); freeProtoCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), Methods.FreeProtocols); freeProtoDesc = OD();
		freeProtoCombo.SelectedIndexChanged += (s, e) => FreeHubChanged("protocol");
		freeFmtLbl = OL("قالب منبع"); freeFmtCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), Methods.FreeFormats); freeFmtDesc = OD();
		freeFmtCombo.SelectedIndexChanged += (s, e) => FreeHubChanged("format");
		freeMirrorLbl = OL("راه دریافت"); freeMirrorCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), Methods.FreeMirrors); freeMirrorDesc = OD();
		freeMirrorCombo.SelectedIndexChanged += (s, e) => FreeHubChanged("mirror");
		prioLbl = OL("اولویت در خروجی غیرایرانی"); prioCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), Methods.SmartAiPriorities); prioDesc = OD();
		prioCombo.SelectedIndexChanged += (s, e) => PriorityChanged();
		torLbl = OL("روش Tor"); torCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), TorPlan.Transports); torDesc = OD();
		torCombo.SelectedIndexChanged += (s, e) => TorChanged();
		torExitLbl = OL("کشور خروجی Tor"); torExitCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), TorPlan.ExitCountries); torExitDesc = OD();
		torExitCombo.SelectedIndexChanged += async (s, e) => await TorExitChangedAsync();
		vgCountryLbl = OL("کشور خروجی"); vgCountryCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), FreeCountries); vgCountryDesc = OD();
		vgCountryCombo.SelectedIndexChanged += (s, e) => VpnGateChanged();
		vgProtoLbl = OL("VPN Gate"); vgProtoCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), VpnGatePlan.Protos); vgProtoDesc = OD();
		vgProtoCombo.SelectedIndexChanged += (s, e) => VpnGateChanged();
		vgSortLbl = OL("مرتب‌سازی"); vgSortCombo = OptCombo(new Rectangle(cx, 0, cw2, 30), VpnGatePlan.Sorts); vgSortDesc = OD();
		vgSortCombo.SelectedIndexChanged += (s, e) => VpnGateChanged();
		torBrLbl = OL("پل دستی");
		torBridges = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, WordWrap = false, Bounds = new Rectangle(cx, 0, cw2, 64), Visible = false,
			Font = new Font("Consolas", 8f), BackColor = Theme.Surface, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle, RightToLeft = RightToLeft.No };
		torBridges.Leave += (s, e) => TorBridgesChanged(); Controls.Add(torBridges);
		fxLbl = OL("حساب موزیلا");
		fxLogin = new Button { Text = FenixPlan.SignInButton, Bounds = new Rectangle(cx, 0, cw2, 30), Visible = false, FlatStyle = FlatStyle.Flat, Font = Theme.F(9.5f, FontStyle.Bold), BackColor = Theme.Surface, ForeColor = Theme.Fg };
		fxLogin.FlatAppearance.BorderColor = Theme.Line; fxLogin.Click += async (s, e) => await FenixSignInAsync(); Controls.Add(fxLogin);
		fxDesc = OD();
		fxCountryLbl = OL("کشور خروجی");
		fxCountry = Combo(new Rectangle(cx, 0, cw2, 30)); fxCountry.Visible = false; fxCountry.Font = Theme.F(9.5f, FontStyle.Bold);
		fxCountry.Items.AddRange(new object[] { FenixPlan.CountryTitle(FenixPlan.MozillaPick), FenixPlan.CountryTitle(FenixPlan.FastestPick) });
		fxCountry.SelectedIndex = 0; Controls.Add(fxCountry);
		fxCountry.SelectedIndexChanged += (s, e) => FenixCountryChanged();
		fxCountryDesc = OD();
		fxAcctLbl = OL("حساب"); fxBtnLbl = OL("سهمیه");
		fxAcct = Combo(new Rectangle(cx, 0, cw2, 30)); fxAcct.Visible = false; fxAcct.Font = Theme.F(9.5f, FontStyle.Bold); Controls.Add(fxAcct);
		fxAcct.SelectedIndexChanged += (s, e) => FenixAccountChanged();
		fxQuota = new Button { Text = "تازه‌کردن سهمیه", Bounds = new Rectangle(cx, 0, cw2 / 2 - 4, 30), Visible = false, FlatStyle = FlatStyle.Flat, Font = Theme.F(9f), BackColor = Theme.Surface, ForeColor = Theme.Fg };
		fxQuota.FlatAppearance.BorderColor = Theme.Line; fxQuota.Click += async (s, e) => { fxQuota.Enabled = false; try { await FenixNet.RefreshQuotasAsync(new Progress<string>(Log), System.Threading.CancellationToken.None); } finally { fxQuota.Enabled = true; UpdateRegion(); } }; Controls.Add(fxQuota);
		fxRemove = new Button { Text = "حذف این حساب", Bounds = new Rectangle(cx + cw2 / 2 + 4, 0, cw2 / 2 - 4, 30), Visible = false, FlatStyle = FlatStyle.Flat, Font = Theme.F(9f), BackColor = Theme.Surface, ForeColor = Theme.Fg };
		fxRemove.FlatAppearance.BorderColor = Theme.Line; fxRemove.Click += (s, e) => { var id = FenixNet.ActiveId; if (id != null && FenixNet.RemoveAccount(id)) Log("VPN فایرفاکس: حساب حذف شد"); UpdateRegion(); }; Controls.Add(fxRemove);
		ghLbl = OL("حساب");
		ghLogin = new Button { Text = GhostPlan.SignInButton, Bounds = new Rectangle(cx, 0, cw2, 30), Visible = false, FlatStyle = FlatStyle.Flat, Font = Theme.F(9.5f, FontStyle.Bold), BackColor = Theme.Surface, ForeColor = Theme.Fg };
		ghLogin.FlatAppearance.BorderColor = Theme.Line; ghLogin.Click += async (s, e) => await GhostSignInAsync(); Controls.Add(ghLogin);
		ghDesc = OD();
		ghCountryLbl = OL("کشور خروجی");
		ghCountry = OptCombo(new Rectangle(cx, 0, cw2, 30), GhostPlan.CountryOptions(GhostNet.KnownCountries())); ghCountryDesc = OD();
		ghCountry.SelectedIndexChanged += (s, e) => GhostCountryChanged();
		ghTransportLbl = OL("نوع اتصال");
		ghTransport = OptCombo(new Rectangle(cx, 0, cw2, 30), GhostPlan.TransportOptions); ghTransportDesc = OD();
		ghTransport.SelectedIndexChanged += (s, e) => GhostTransportChanged();
		ghQuotaLbl = OL("سهمیه");
		ghQuota = new Button { Text = "دیدن سهمیه", Bounds = new Rectangle(cx, 0, cw2, 30), Visible = false, FlatStyle = FlatStyle.Flat, Font = Theme.F(9f), BackColor = Theme.Surface, ForeColor = Theme.Fg };
		ghQuota.FlatAppearance.BorderColor = Theme.Line; ghQuota.Click += async (s, e) => { ghQuota.Enabled = false; try { var q = await GhostNet.QuotaAsync(0, System.Threading.CancellationToken.None); Log(q != null ? "Ghostunnel: " + q.Value.Text : "Ghostunnel: سهمیه خوانده نشد (اول با یک روش خروجی خارجی وصل شوید)"); _ = LoadGhostCountriesAsync(); } finally { ghQuota.Enabled = true; UpdateRegion(); } }; Controls.Add(ghQuota);

		// batch 2 (Android wgSection parity): Windscribe / Proton VPN
		wgCountryLbl = OL("کشور خروجی"); wgCountry = OptCombo(new Rectangle(cx, 0, cw2, 30), WgConfig.CountryOptions(null, "", Theme.CountryName)); wgCountryDesc = OD();
		wgCountry.SelectedIndexChanged += (s, e) => WgCountryChanged();
		Button WB(string t, int x, int w) { var b = new Button { Text = t, Bounds = new Rectangle(x, 0, w, 30), Visible = false, FlatStyle = FlatStyle.Flat, Font = Theme.F(9f, FontStyle.Bold), BackColor = Theme.Surface, ForeColor = Theme.Fg }; b.FlatAppearance.BorderColor = Theme.Line; Controls.Add(b); return b; }
		wgSiteLbl = OL("حساب پولی"); wgSite = WB("", cx, cw2); wgSiteDesc = OD(); wgSite.Click += (s, e) => WgOpenSite();
		wgImpLbl = OL("کانفیگ‌ها"); wgImpDesc = OD();
		wgClear = WB("", cx, cw2); wgClear.Click += (s, e) => WgClear();
		wgFreeLbl = OL("حساب رایگان"); wgFree = WB("", cx, cw2); wgFreeDesc = OD(); wgFree.Click += async (s, e) => await WgFreeAsync(); // Windscribe/Proton = in-app login; official-site route kept as fallback
		wgSignupLbl = OL("حساب ندارید؟"); wgSignup = WB(WgConfig.WindscribeFree.SignupButton, cx, cw2); wgSignupDesc = OD(); wgSignup.Click += (s, e) => WgOpenSignup(); // next to the login row

		// Veilora: server/country pick + CDN toggle + official site (link captured automatically) + quota + status/delete
		vlPickLbl = OL("سرور"); vlPick = OptCombo(new Rectangle(cx, 0, cw2, 30), VeilPlan.PickOptions(VeilNet.KnownServers(), Methods.VeilPick)); vlPickDesc = OD();
		vlPick.SelectedIndexChanged += (s, e) => VeilPickChanged();
		vlCdnLbl = OL("سرور CDN"); vlCdn = WB("", cx, cw2); vlCdnDesc = OD(); vlCdn.Click += (s, e) => VeilCdnToggle();
		vlSiteLbl = OL("حساب"); vlSite = WB(VeilPlan.SignInButton, cx, cw2); vlSiteDesc = OD(); vlSite.Click += (s, e) => VeilOpenSite();
		vlQuotaLbl = OL("سهمیه");
		vlQuota = WB("دیدن سهمیه", cx, cw2); vlQuota.Click += async (s, e) => { vlQuota.Enabled = false; try { var q = await VeilNet.QuotaAsync(System.Threading.CancellationToken.None); Log(q != null ? "Veilora: " + q : "Veilora: سهمیه خوانده نشد (اول با یک روش خروجی خارجی وصل شوید؛ هنگام اتصال از واسط خوانده می‌شود)"); } finally { vlQuota.Enabled = true; UpdateRegion(); } };
		vlImpLbl = OL("اشتراک"); vlImpDesc = OD();
		vlClear = WB("حذف اشتراک", cx, cw2); vlClear.Click += (s, e) => VeilClear();

		// ── پایین: جزئیات، تلگرام ──
		details = new LinkLabel { Text = "نمایش جزئیات", LinkColor = Theme.Dim, ActiveLinkColor = Theme.Fg, LinkBehavior = LinkBehavior.HoverUnderline, Font = Theme.F(9f), TextAlign = ContentAlignment.MiddleCenter, Bounds = new Rectangle(W / 2, 0, W / 2 - 20, 22) };
		details.LinkClicked += (s, e) => ToggleDetails();
		Controls.Add(details);
		logBox = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Theme.Surface, ForeColor = Theme.Dim,
			Font = Theme.F(9f), Dock = DockStyle.Fill, RightToLeft = RightToLeft.Yes, Name = "log" };
		logPanel = new Panel { Visible = false, BackColor = Theme.Surface, Padding = new Padding(10), Bounds = new Rectangle(W + 6, 66, LogW - 18, HCompact - 66 - 12), Name = "logPanel" };
		logPanel.Controls.Add(logBox);
		Controls.Add(logPanel);
		about = new LinkLabel { Text = "کانال تلگرام راه", LinkColor = Theme.Accent, ActiveLinkColor = Theme.Fg, LinkBehavior = LinkBehavior.HoverUnderline, Font = Theme.F(9f), Bounds = new Rectangle(20, 0, W / 2 - 20, 22), TextAlign = ContentAlignment.MiddleCenter, Name = "about" };
		about.LinkClicked += (s, e) => { try { System.Diagnostics.Process.Start(Telegram); } catch { Clipboard.SetText(Telegram); } };
		Controls.Add(about);
		BuildBody();
		BuildOrbit(); // 0.13.0-ui: full-screen «خورشید» view (classic UI with RAHVPN_CLASSIC_UI=1 or the settings menu)
		Layout2();
		HandleCreated += (s, e) => Theme.TitleBar(Handle);
		Microsoft.Win32.SystemEvents.UserPreferenceChanged += (s, e) => { if (themePref == "system" && !IsDisposed) try { BeginInvoke(new Action(() => ApplyTheme())); } catch { } };
		ApplyTheme();

		LoadSettings(); Split.Load();
		Err.Reporter = ReportToWorker;
		_ = StartupCleanup();
		NetWatch.Changed += OnNetChanged; NetWatch.Start();
		// v0.11.2: استثنای هر کار زمان‌دار (async void) لاگ می‌شود؛ قبلاً به Application.ThreadException می‌رسید و هر ۵ ثانیه/هر ساعت
		// یک MessageBox باز می‌کرد (مثلاً FormatException مقایسهٔ نسخه با رقم فارسی در CheckRemote)
		watch.Tick += async (s, e) => await Guard("نگهبان", Watchdog);
		Proc.AnyExited += OnProcExited; // 0.12.0-test fast recovery: engine / sing-box exit → watchdog at once (was: next 4 s tick)
		clock.Tick += (s, e) => { try { Tick(); } catch (Exception ex) { Log(Err.Note(Err.Unexpected, "Tick: " + ex.GetType().Name + ": " + ex.Message)); } };
		remoteTimer.Tick += async (s, e) => await Guard("بررسی نسخه", CheckRemote);
		beatTimer.Tick += async (s, e) => await Guard("heartbeat", Beat);
		telTimer.Tick += async (s, e) => await Guard("telemetry", TelTick);
		Shown += async (s, e) => { var ur = UpdateClient.ReportLastResult(); if (ur != null) Log(ur); remoteTimer.Start(); beatTimer.Start(); telTimer.Start(); await Guard("بررسی نسخه", CheckRemote); await Guard("heartbeat", Beat); await Guard("telemetry", TelTick); };
		FormClosing += async (s, e) =>
		{
			if (closeReady) return;
			e.Cancel = true; // P0: never dispose synchronously on the UI thread (it froze the window for seconds)
			if (closing) return;
			closing = true;
			try
			{
			SaveSettings(); wantConnected = false; watch.Stop(); clock.Stop();
			NetWatch.Changed -= OnNetChanged; Proc.AnyExited -= OnProcExited;
			try { flowCts?.Cancel(); } catch { }
			// P0: a running recovery is cancelled too (was not: it could restart the engine / raise the TUN
			// behind the dispose — resurrection after close). Wait for it bounded, like TeardownAsync.
			{ var rc = recCts; recCts = null; try { rc?.Cancel(); } catch { } var rt = recTask; if (!rt.IsCompleted) try { await Task.WhenAny(rt, Task.Delay(15000)); } catch { } } // close: cancel recovery
			var t = tunnel; tunnel = null;
			await Task.Run(() =>
			{
				t?.Dispose(null, false); // Tunnel.dead fences any late sing-box spawn / engine restart behind this
				// بستن وسط «در حال اتصال»: موتورهای مسابقه هنوز تونل ندارند؛ همین‌جا بسته شوند تا بار بعد E404 نشود
				try { if (Proc.KillStrays() > 0) { System.Threading.Thread.Sleep(300); Proc.KillStrays(); NetFix.Cleanup(false); } } catch { }
			});
			}
			finally { closeReady = true; Close(); } // cleanup failure must never trap the window open
		};
	}

	ComboBox Combo(Rectangle r)
	{
		var c = new FlatCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface, ForeColor = Theme.Fg, Bounds = r,
			Font = Theme.F(10f, FontStyle.Bold), DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 24 };
		c.DrawItem += (s, e) =>
		{
			if (e.Index < 0) return;
			bool sel = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
			bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
			using (var b = new SolidBrush(sel ? Theme.Surface2 : edit ? Theme.Surface : Theme.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
			if (sel) using (var a = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(a, e.Bounds.Right - 3, e.Bounds.Y + 4, 3, e.Bounds.Height - 8);
			TextRenderer.DrawText(e.Graphics, c.Items[e.Index].ToString(), c.Font, e.Bounds, Theme.Fg,
				TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.RightToLeft | TextFormatFlags.EndEllipsis);
		};
		return c;
	}

	/// <summary>v0.11.0: کومبوی گزینه با عنوان فارسی و توضیح یک‌خطی زیر هر گزینه در فهرست باز.</summary>
	ComboBox OptCombo(Rectangle r, Opt[] items)
	{
		var c = new FlatCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface, ForeColor = Theme.Fg, Bounds = r,
			Font = Theme.F(9.5f, FontStyle.Bold), DrawMode = DrawMode.OwnerDrawVariable, ItemHeight = 24, DropDownWidth = W - 36, MaxDropDownItems = 9, Visible = false };
		c.Items.AddRange(items);
		c.MeasureItem += (s, e) => e.ItemHeight = 44;
		c.DrawItem += (s, e) =>
		{
			if (e.Index < 0) return;
			var o = (Opt)c.Items[e.Index];
			bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0;
			bool sel = (e.State & DrawItemState.Selected) != 0 && !edit;
			using (var b = new SolidBrush(sel ? Theme.Surface2 : Theme.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
			if (sel) using (var a = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(a, e.Bounds.Right - 3, e.Bounds.Y + 4, 3, e.Bounds.Height - 8);
			var f = TextFormatFlags.Right | TextFormatFlags.RightToLeft | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
			if (edit) { TextRenderer.DrawText(e.Graphics, o.Title, c.Font, e.Bounds, Theme.Fg, f | TextFormatFlags.VerticalCenter); return; }
			var top = new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 3, e.Bounds.Width - 12, 20);
			var bot = new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 23, e.Bounds.Width - 12, 18);
			TextRenderer.DrawText(e.Graphics, o.Title, c.Font, top, Theme.Fg, f);
			using var df = Theme.F(8f);
			TextRenderer.DrawText(e.Graphics, o.Desc, df, bot, Theme.Dim, f);
		};
		Controls.Add(c);
		return c;
	}

	/// <summary>v0.11.0: حالت اتصال مستقیم انتخاب شده است؟</summary>
	bool RahMode => (Mode)mode.SelectedIndex == Mode.Direct;

	/// <summary>کومبوهای گزینه را با تنظیمات روش فعلی پر می‌کند (بدون ذخیره).</summary>
	void LoadOpts()
	{
		if (optBranch == null) return;
		optLoading = true;
		void Sel(ComboBox c, Opt[] l, string id) { if (c.Items.Count != l.Length || c.Items[0] != l[0]) { c.Items.Clear(); c.Items.AddRange(l); } c.SelectedItem = Methods.Find(l, id); }
		// 0.11.6 exit-prefs (درخواست کاربر): «راه خروج» حالت مستقیم دوباره چهار گزینه دارد (پیش‌فرض «خودکار» با ترجیح خروجی خارجی)
		Sel(optBranch, Methods.DirectModeBranches, Methods.DirectBranch);
		Sel(optStrat, Methods.DirectStrategies, Methods.DirectStrategy);
		optLoading = false;
		OptDescs();
	}
	void OptDescs()
	{
		// 0.11.6 fix (مورد ۶): زیر کومبو توضیح کوتاه (Opt.Hint)، توضیح کامل در راهنمای موس
		optBranchDesc.Text = (optBranch.SelectedItem as Opt)?.Hint ?? ""; optTip.SetToolTip(optBranchDesc, (optBranch.SelectedItem as Opt)?.Desc ?? "");
		optStratDesc.Text = (optStrat.SelectedItem as Opt)?.Hint ?? ""; optTip.SetToolTip(optStratDesc, (optStrat.SelectedItem as Opt)?.Desc ?? "");
	}
	void OptChanged()
	{
		if (optLoading || loading) return;
		string b = (optBranch.SelectedItem as Opt)?.Id ?? "race", st = (optStrat.SelectedItem as Opt)?.Id ?? "auto";
		Methods.DirectBranch = b; Methods.DirectStrategy = st;
		Methods.Save();
		OptDescs();
		UpdateRegion();
	}

	static readonly string ThemeFile = Path.Combine(Paths.Root, "theme.txt");
	static string ReadThemePref()
	{
		try { var t = File.ReadAllText(ThemeFile).Trim(); if (t is "light" or "dark" or "system") return t; } catch { }
		return "system";
	}
	void SetThemePref(string p)
	{
		themePref = p;
		try { Directory.CreateDirectory(Paths.Root); File.WriteAllText(ThemeFile, p); } catch { }
		ApplyTheme();
	}

	/// <summary>اعمال پالت فعلی روی همهٔ کنترل‌ها (بدون ساختن دوبارهٔ فرم).</summary>
	void ApplyTheme()
	{
		Theme.Set(themePref == "system" ? Theme.SystemDark() : themePref == "dark");
		SuspendLayout();
		BackColor = Theme.Bg; ForeColor = Theme.Fg;
		if (body != null) body.BackColor = Theme.Bg;
		if (logPanel != null) logPanel.BackColor = Theme.Surface;
		if (badge != null) badge.ForeColor = ToneColor(UiText.Look(shownState).Tone);
		nameLbl.ForeColor = Theme.Fg; verLbl.ForeColor = Theme.Dim; method.ForeColor = Theme.Fg;
		info.ForeColor = Theme.Dim; modeLbl.ForeColor = Theme.Dim;
		gear.BackColor = Theme.Bg; gear.ForeColor = Theme.Dim; gear.FlatAppearance.MouseOverBackColor = Theme.Surface2; gear.FlatAppearance.MouseDownBackColor = Theme.Line;
		statsCard.BackColor = Theme.Surface; infoCard.BackColor = Theme.Surface;
		foreach (var c in new[] { mode, region, optBranch, optStrat }.Concat(rt ?? new ComboBox[0]).Concat(rg ?? new ComboBox[0]).Concat(freeCombo != null ? new[] { freeCombo, freeListCombo, freeProtoCombo, freeFmtCombo, freeMirrorCombo, prioCombo } : new ComboBox[0])) { c.BackColor = Theme.Surface; c.ForeColor = Theme.Fg; c.Invalidate(); }
		foreach (var l in new[] { optBranchLbl, optStratLbl, optBranchDesc, optStratDesc, freeLbl, freeDesc, freeListLbl, freeListDesc, freeProtoLbl, freeProtoDesc, freeFmtLbl, freeFmtDesc, freeMirrorLbl, freeMirrorDesc }) if (l != null) l.ForeColor = Theme.Dim;
		details.LinkColor = Theme.Dim; details.ActiveLinkColor = Theme.Fg;
		logBox.BackColor = Theme.Surface; logBox.ForeColor = Theme.Dim;
		about.LinkColor = Theme.Accent; about.ActiveLinkColor = Theme.Fg;
		thSys.Checked = themePref == "system"; thLight.Checked = themePref == "light"; thDark.Checked = themePref == "dark";
		ResumeLayout();
		if (IsHandleCreated) Theme.TitleBar(Handle);
		foreach (var ch in chips) ch.Invalidate();
		Invalidate(true); Refresh();
	}

	[DllImport("user32.dll")] static extern bool ReleaseCapture();
	[DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
	void DragWindow(object s, MouseEventArgs e)
	{
		if (e.Button != MouseButtons.Left) return;
		ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); // WM_NCLBUTTONDOWN, HTCAPTION
	}
	protected override CreateParams CreateParams
	{
		get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; /* CS_DROPSHADOW */ cp.Style |= 0x20000; /* WS_MINIMIZEBOX: کلیک روی نوار وظیفه */ return cp; }
	}
	protected override void OnPaint(PaintEventArgs e)
	{
		base.OnPaint(e);
		using var pen = new Pen(Theme.Line); e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
		e.Graphics.DrawLine(pen, 16, 58, ClientSize.Width - 17, 58); // جداکنندهٔ نوار عنوان
	}

	// ─────────────── 0.13.0-ui: نمای تمام‌صفحهٔ «خورشید» ───────────────
	// owner (2026-12-27): full screen is the normal mode, Persian, the app's own logo, simple; the sun connects, each planet is a method,
	// the method's options open in a drawer on the right, the log in a drawer on the left; low CPU (OrbitMath.FrameMs).
	OrbitView orbit; ContextMenuStrip settingsMenu; bool drawerOn, drawerLeft, logOn, fullOn; // drawerLeft: settings drawer on the visual left, opposite a right-half planet, so it never covers the planet being double-clicked
	readonly System.Windows.Forms.Timer orbitSync = new() { Interval = 1000 };
	void BuildOrbit()
	{
		OrbitPrefs.Load();
		if (OrbitPrefs.Classic || Environment.GetEnvironmentVariable("RAHVPN_CLASSIC_UI") == "1") return;
		orbit = new OrbitView { Bounds = ClientRectangle, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, ReduceMotion = OrbitPrefs.ReduceMotion, Name = "orbit" };
		Controls.Add(orbit);
		orbit.BringToFront(); body.BringToFront(); logPanel.BringToFront(); banner.BringToFront();
		body.Visible = false;
		orbit.SunClicked += async () => await Toggle();
		// Planet single click = select + its settings only (never switch/connect); double click = quick switch / connect (ModeSettings.OnPick).
		// The drawer opens opposite the clicked planet: on the same side it would cover the planet and swallow the second click.
		orbit.PlanetClicked += async (m, right) => { drawerLeft = right; await PickMethod(m, true, ModeSettings.PickIntent.Single); };
		orbit.PlanetDoubleClicked += async (m, right) => { drawerLeft = right; await PickMethod(m, true, ModeSettings.PickIntent.Quick); };
		orbit.SettingsClicked += () => settingsMenu?.Show(orbit, new Point(Math.Max(0, orbit.Width - 300), 64));
		orbit.BellClicked += () => OpenNotes();
		orbit.LogClicked += () => { logOn = !logOn; PlaceDock(); if (logOn) { logBox.SelectionStart = logBox.TextLength; logBox.ScrollToCaret(); } };
		orbit.CloseClicked += () => Close();
		orbit.MinClicked += () => WindowState = FormWindowState.Minimized;
		orbit.FullClicked += () => SetFull(!fullOn);
		mode.SelectedIndexChanged += (s, e) => SyncOrbit();
		orbitSync.Tick += (s, e) => SyncOrbit(); orbitSync.Start();
		Resize += (s, e) => orbit.Retime();
		Load += (s, e) => SetFull(false);
		KeyPreview = true;
		SyncOrbit();
	}
	/// <summary>Normal = the working area (taskbar visible); F11 = the whole screen.</summary>
	void SetFull(bool full)
	{
		if (orbit == null) return;
		fullOn = full; orbit.Fullscreen = full;
		Rectangle r; try { var sc = Screen.FromControl(this); r = full ? sc.Bounds : sc.WorkingArea; } catch { r = new Rectangle(0, 0, 1280, 720); }
		WindowState = FormWindowState.Normal; Bounds = r;
		Layout2(); orbit.Invalidate();
	}
	protected override bool ProcessCmdKey(ref Message msg, Keys key)
	{
		if (orbit != null && key == Keys.F11) { SetFull(!fullOn); return true; }
		if (orbit != null && key == Keys.Escape)
		{
			if (drawerOn || logOn) { drawerOn = logOn = false; Layout2(); return true; }
			if (fullOn) { SetFull(false); return true; }
		}
		return base.ProcessCmdKey(ref msg, key);
	}
	/// <summary>Options drawer: the classic body without its top part (power, stats, chips — the sun and planets replace them).</summary>
	void OrbitLayout(int y)
	{
		int skip = chips[chips.Length - 1].Bottom + 10, h = ClientSize.Height;
		foreach (Control c in body.Content.Controls) c.Top -= skip;
		int content = Math.Max(0, y - BodyTop - skip), dh = Math.Min(content + 24, Math.Max(120, h - 100 - 170));
		body.Bounds = new Rectangle(drawerLeft ? Math.Max(24, ClientSize.Width - 24 - (W - 2)) : 24, 90, W - 2, dh); // mirrored: x from the right edge; drawerLeft puts it on the visual left
		body.ContentHeight = content + 12;
		body.Visible = drawerOn && content > 0;
		if (drawerOn && content <= 0) { drawerOn = false; body.Visible = false; if (!ModeSettings.HasSettings((Mode)Math.Max(0, mode.SelectedIndex))) Log("این روش تنظیم جداگانه ندارد"); }
		PlaceDock();
		body.Invalidate(true);
	}
	static string PersianCountry(string cc, string fallback)
	{
		if (!string.IsNullOrEmpty(cc)) foreach (var r in Regions) if (string.Equals(r.Code, cc, StringComparison.OrdinalIgnoreCase)) return r.Name;
		return fallback;
	}
	void SyncOrbit()
	{
		if (orbit == null) return;
		var st = shownState; bool on = UiText.ShowsConnected(st);
		orbit.Connected = on; orbit.Warn = st == State.OnNoData;
		orbit.Busy = st == State.Connecting || st == State.Reconnecting || st == State.Stopping || st == State.NoNetwork || st == State.Verifying;
		orbit.Status = st switch { State.On => "وصل است", State.OnNoData => "وصل، بدون داده", State.Verifying => "بررسی اتصال…", State.Connecting => "در حال اتصال…", State.Reconnecting => "اتصال دوباره…", State.Stopping => "در حال قطع…", State.NoNetwork => "منتظر شبکه…", _ => "وصل نیست" };
		orbit.Hint = errLine.Visible && !string.IsNullOrEmpty(errLine.Text) ? errLine.Text : on || st == State.Verifying ? "برای قطع خورشید؛ سوییچ سریع: دوبار روی سیاره" : orbit.Busy ? (string.IsNullOrEmpty(info.Text) ? "برای لغو، روی خورشید بزنید" : info.Text) : "برای اتصال خورشید؛ دوبار روی سیاره = اتصال سریع";
		orbit.Timer = on ? stTime.Value : "";
		orbit.Down = stDown.Value; orbit.Up = stUp.Value; orbit.Ping = stPing.Value; orbit.Exit = PersianCountry(stExit.FlagCode, stExit.Value);
		orbit.ExitFlag = stExit.Flag;
		orbit.ActiveMode = Math.Max(0, mode.SelectedIndex);
		orbit.Method = on ? UiText.Isolate(ModeSettings.HeaderTitle(method.Text, tunnelMode, Math.Max(0, mode.SelectedIndex), OrbitMath.Planets.FirstOrDefault(x => x.Mode == mode.SelectedIndex).Label)) : "";
		orbit.Locked = sunLocked && !on && !orbit.Busy;
		orbit.HasNotes = notes != null && notes.Count > 0;
		int pi = OrbitMath.PlanetOf(orbit.ActiveMode); orbit.Ms[pi] = on && pingMs >= 0 ? pingMs + " ms" : null;
		orbit.Retime(); orbit.Invalidate();
	}


	void ResetStats()
	{
		if (stDown == null) return;
		stDown.Value = "—"; stUp.Value = "—"; stPing.Value = "—"; stExit.Value = "—"; stTime.Value = "00:00:00";
		stExit.Title = "خروجی"; stExit.Flag?.Dispose(); stExit.Flag = null; stExit.FlagCode = null; stExit.Note = null;
		lastRx = lastTx = lastPRx = lastPTx = -1; pingMs = -1; meter.Reset();
		foreach (var c in new[] { stDown, stUp, stPing, stExit, stTime }) c.Invalidate();
	}

	static string Rate(long bytesPerSec)
	{
		double b = bytesPerSec * 8.0; // بیت بر ثانیه
		return b >= 1e6 ? $"{b / 1e6:0.0} Mb/s" : b >= 1e3 ? $"{b / 1e3:0} Kb/s" : $"{b:0} b/s";
	}

	/// <summary>
	/// هر ثانیه: مدت اتصال و سرعت لحظه‌ای.
	/// v0.10.6: سرعت از اختلاف واقعی بایت‌ها حساب می‌شود و حداکثر برابر با چیزی است که از کارت فیزیکی هم رد شده
	/// (قبلاً با Wi-Fi خاموش، بسته‌هایی که فقط به کارت TUN می‌رسیدند «ترافیک» نشان داده می‌شدند). بدون حرکت = 0.
	/// </summary>
	void Tick()
	{
		if (tunnel == null || busy) return;
		stTime.Value = (DateTime.Now - connectedAt).ToString(@"hh\:mm\:ss"); stTime.Invalidate();
		try
		{
			// 0.11.6: نام کارت می‌چرخد (RahVPN / RahVPN2)؛ کارت بالا مقدم است
			var n = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Where(x => x.Name.StartsWith("RahVPN", StringComparison.OrdinalIgnoreCase))
				.OrderByDescending(x => x.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up).FirstOrDefault();
			bool phys = NetWatch.UplinkBytes(out long prx, out long ptx);
			bool capByPhys = connUplink != null; // اگر کارت فیزیکی موقع اتصال تشخیص داده نشده بود، فقط بایت‌های TUN
			if (n == null || n.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up || (capByPhys && !phys))
			{
				stDown.Value = Rate(0); stUp.Value = Rate(0); stDown.Invalidate(); stUp.Invalidate();
				lastRx = lastTx = lastPRx = lastPTx = -1; return;
			}
			var st = n.GetIPStatistics();
			double secs = rateSw.Elapsed.TotalSeconds; rateSw.Restart();
			long probe = ProbeLedger.Take(); // 0.11.6 fix (مورد ۴): بایت آزمون‌های خود برنامه (نگهبان، تاخیر، خروجی) در این بازه
			if (lastRx >= 0 && secs > 0.2 && (!capByPhys || lastPRx >= 0))
			{
				var (tRx, tTx) = ProbeLedger.Exclude(st.BytesReceived - lastRx, st.BytesSent - lastTx, probe);
				// 0.11.6 fix: شمارنده‌های TUN (پشتهٔ system) جهت ندارند؛ جهت از کارت فیزیکی (SpeedMeter)، با بدهی بایت‌های بافرشده (آپلود)
				var (dRx, dTx) = meter.Next(tRx, tTx, capByPhys ? prx - lastPRx : 0, capByPhys ? ptx - lastPTx : 0, capByPhys, secs);
				// 0.11.6 fix: آزمون سلامت ترافیک واقعی تونل را می‌بیند (E301 کاذب زیر بار)؛ وقتی موتور آپلود بافرشده را می‌فرستد
				// شمارندهٔ TUN تقریباً ساکن است، پس بایت‌های روی سیم (dRx/dTx) هم ترافیک تونل حساب می‌شوند
				if (!recovering) health.Traffic(Math.Max(tRx, dRx), Math.Max(tTx, dTx), secs);
				stDown.Value = Rate((long)(dRx / secs)); stUp.Value = Rate((long)(dTx / secs)); stDown.Invalidate(); stUp.Invalidate();
			}
			lastRx = st.BytesReceived; lastTx = st.BytesSent; lastPRx = phys ? prx : -1; lastPTx = phys ? ptx : -1;
		}
		catch { }
	}

	/// <summary>v0.11.0: تاخیر واقعی از داخل تونل (Latency: رفت‌وبرگشت روی اتصال گرم، نه زمان یک اتصال تازه). نتیجهٔ اتصال قبلی نادیده گرفته می‌شود.</summary>
	async Task MeasurePing(bool logIt = false)
	{
		int gen = connGen;
		if (pinging) return;
		pinging = true; pingGen = gen;
		int ms;
		try { ms = await Latency.MeasureAsync(gen, url: PingUrl()); }
		finally { if (pingGen == gen) pinging = false; } // owner-scoped: no wedge after gen change, no overlap with a newer measure
		if (gen != connGen || tunnel == null || busy) return;
		ShowPing(ms);
		if (latWatch.Sample(ms) is string hl) TelClient.Report(hl, null, -1, ms); // 0.11.7: E317
		if (logIt) Log(ms >= 0 ? $"تاخیر از داخل تونل: {Latency.Format(ms)}" : "تاخیر از داخل تونل: جواب نداد");
	}
	/// <summary>0.11.6 fix (مورد ۳): روش‌های موتور rah-outline (اتصال مستقیم/ByeDPI با NAT64 یا Psiphon) با HTTPS.</summary>
	string PingUrl() => Latency.UrlFor(tunnel?.Active?.Outline == true, tunnel?.Active?.Hybrid == true); // 0.11.6 fix: ترکیبی هم HTTPS
	bool pinging; int pingGen = -1;
	void ShowPing(int ms) { pingMs = ms; health.Rtt(ms); stPing.Value = Latency.Format(ms); stPing.Invalidate(); } // 0.11.6: probe timeout follows the tunnel RTT

	/// <summary>
	/// 0.11.6 fix (مورد ۳): در 0.11.3 «نمایش جزئیات» پنجرهٔ جدای «راه — جزئیات» را کنار پنجرهٔ اصلی باز می‌کرد (روی کامپیوتر کاربر باز بود،
	/// [852,15]-[1312,815]، سمت راست پنجرهٔ اصلی [464..844]) ولی ضبط صفحهٔ «فقط این برنامه» آن را نگرفت و کاربر فقط عوض شدن متن پیوند را
	/// دید؛ پنجرهٔ جدا پشت/کنار پنجره‌های دیگر هم گم می‌شود. حالا گزارش داخل همان پنجره: پنجره LogW پیکسل به چپ پهن می‌شود
	/// (UiText.DockLeft: محتوای اصلی سر جایش، هیچ‌وقت بیرون ناحیهٔ کاری) و با «پنهان کردن جزئیات» برمی‌گردد.
	/// </summary>
	void ToggleDetails()
	{
		Rectangle wa;
		try { wa = Screen.FromControl(this).WorkingArea; } catch { wa = new Rectangle(Left - LogW, Top, Width + 2 * LogW, Height); }
		detailsOn = !detailsOn;
		int x = detailsOn ? UiText.DockLeft(Left, Width, LogW, wa.Left, wa.Right) : UiText.UndockLeft(Left, Width, LogW, wa.Left, wa.Right);
		SuspendLayout();
		Bounds = new Rectangle(x, Top, CurW, Height);
		PlaceDock();
		ResumeLayout();
		details.Text = detailsOn ? "پنهان کردن جزئیات" : "نمایش جزئیات";
		if (detailsOn) { logBox.SelectionStart = logBox.TextLength; logBox.ScrollToCaret(); }
		Invalidate(true);
	}
	/// <summary>جای پنل گزارش و دکمه‌های بستن/کوچک کردن (همیشه گوشهٔ چپ پنجره). مختصات فرم آینه‌ای است (x از لبهٔ راست).</summary>
	void PlaceDock()
	{
		int h = ClientSize.Height;
		if (orbit != null) { int lh = Math.Max(110, Math.Min(h - 84 - 230, h * 52 / 100)); logPanel.Bounds = new Rectangle(ClientSize.Width - 18 - 300, 84, 300, lh); logPanel.Visible = logOn; return; } // report stays a side card: sun + lower planets remain visible
		logPanel.Bounds = new Rectangle(W + 6, 66, LogW - 18, Math.Max(100, h - 66 - 12));
		logPanel.Visible = detailsOn;
		closeBtn.Left = CurW - 46; minBtn.Left = CurW - 78;
	}

	/// <summary>v0.11.0: کنترل‌های زیر سربرگ را به پنل قابل پیمایش منتقل می‌کند.
	/// فرم RightToLeftLayout دارد (مختصات فرزندان فرم آینه‌ای است، با WS_EX_NOINHERITLAYOUT)، ولی داخل پنل مختصات چپ‌به‌راست است؛
	/// پس X آینه می‌شود و RightToLeft هر کنترل صریح نگه داشته می‌شود تا ظاهر داخلی آن عوض نشود.</summary>
	readonly System.Collections.Generic.Dictionary<Control, Rectangle> design = new();
	void BuildBody()
	{
		body = new ScrollBody { Bounds = new Rectangle(1, BodyTop, W - 2, HCompact - BodyTop - FooterH), RightToLeft = RightToLeft.No, BackColor = Theme.Bg, TabStop = false };
		body.MouseDown += DragWindow; body.Content.MouseDown += DragWindow;
		var move = new System.Collections.Generic.List<Control> { power, method, info, errLine, statsCard, infoCard, modeLbl, region, methodNote,
			optBranchLbl, optStratLbl, optBranch, optStrat, optBranchDesc, optStratDesc };
		move.AddRange(chips); move.AddRange(rtLbl); move.AddRange(rt); move.AddRange(rtDesc); move.AddRange(rgLbl); move.AddRange(rg);
		move.AddRange(new Control[] { freeLbl, freeCombo, freeDesc, freeListLbl, freeListCombo, freeListDesc, freeProtoLbl, freeProtoCombo, freeProtoDesc, freeFmtLbl, freeFmtCombo, freeFmtDesc, freeMirrorLbl, freeMirrorCombo, freeMirrorDesc, prioLbl, prioCombo, prioDesc, torLbl, torCombo, torDesc, torBrLbl, torBridges, torExitLbl, torExitCombo, torExitDesc, vgCountryLbl, vgCountryCombo, vgCountryDesc, vgProtoLbl, vgProtoCombo, vgProtoDesc, vgSortLbl, vgSortCombo, vgSortDesc, fxLbl, fxLogin, fxDesc, fxCountryLbl, fxCountry, fxCountryDesc, fxAcctLbl, fxAcct, fxBtnLbl, fxQuota, fxRemove, ghLbl, ghLogin, ghDesc, ghCountryLbl, ghCountry, ghCountryDesc, ghTransportLbl, ghTransport, ghTransportDesc, ghQuotaLbl, ghQuota }); // 0.13.0-test5
		// batch 3: the Windscribe / Proton rows live in the drawer too (they were left on the form: empty dark drawer + «تنظیم جداگانه ندارد»)
		move.AddRange(new Control[] { wgCountryLbl, wgCountry, wgCountryDesc, wgSiteLbl, wgSite, wgSiteDesc, wgImpLbl, wgImpDesc, wgClear, wgFreeLbl, wgFree, wgFreeDesc, wgSignupLbl, wgSignup, wgSignupDesc });
		move.AddRange(new Control[] { vlPickLbl, vlPick, vlPickDesc, vlCdnLbl, vlCdn, vlCdnDesc, vlSiteLbl, vlSite, vlSiteDesc, vlQuotaLbl, vlQuota, vlImpLbl, vlImpDesc, vlClear }); // Veilora drawer rows
		SuspendLayout(); body.SuspendLayout();
		foreach (var c in move)
		{
			c.RightToLeft = c.RightToLeft; // مقدار به‌ارث‌رسیده (Yes) را صریح می‌کند
			var r = c.Bounds;
			Controls.Remove(c);
			c.Bounds = new Rectangle(W - r.X - r.Width - 1, Math.Max(0, r.Y - BodyTop), r.Width, r.Height);
			body.Content.Controls.Add(c);
			design[c] = c.Bounds;
		}
		Controls.Add(body);
		body.ResumeLayout(false); ResumeLayout(false);
	}

	/// <summary>چیدمان عمودی بخش پایین (بسته به Psiphon، مستقیم و ارتفاع صفحه). مقادیر y در مختصات طراحی فرم‌اند.
	/// 0.11.6 fix (مورد ۱): اگر محتوا از ارتفاع در دسترس بلندتر است، دکمهٔ اتصال تا UiText.MaxSqueeze کوچک می‌شود و بقیه بالا می‌آیند
	/// (ترکیبی + WARP از داخل Psiphon + کشور + بخش مستقیم روی ناحیهٔ کاری ۸۱۶ بدون پیمایش جا می‌شود).</summary>
	void Layout2()
	{
		if (body == null) return;
		Rectangle wa = Rectangle.Empty; int avail = int.MaxValue;
		try { wa = Screen.FromControl(this).WorkingArea; avail = wa.Height - 16; } catch { }
		int sq = UiText.Squeeze(Arrange(0, false) + FooterH, avail);
		int y = Arrange(sq, true);
		if (orbit != null) { OrbitLayout(y); return; } // 0.13.0-ui: the window keeps its full-screen size; options live in the right drawer
		int need = Math.Max(y + FooterH, sq > 0 ? 0 : HCompact), h = Math.Max(MinH, Math.Min(need, avail));
		ClientSize = new Size(CurW, h);
		body.Bounds = new Rectangle(1, BodyTop, W - 2, h - BodyTop - FooterH);
		body.ContentHeight = y - BodyTop; // محتوای واقعی؛ نوار پیمایش (تیره، سمت چپ) فقط وقتی جا نیست
		details.Top = h - FooterH + 2; var about = Controls["about"]; about.Top = h - FooterH + 2;
		PlaceDock();
		// پنجره بیرون از ناحیهٔ کاری نماند (پایین پنجره زیر نوار وظیفه نرود)
		if (IsHandleCreated && wa.Height > 0 && WindowState == FormWindowState.Normal)
		{
			if (Bottom > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - Height);
			if (Top < wa.Top) Top = wa.Top;
		}
		body.Invalidate(true);
		Invalidate();
	}

	/// <summary>جای کنترل‌های پنل با فشردگی sq؛ apply=false فقط ارتفاع لازم را حساب می‌کند. خروجی: پایین محتوا (مختصات طراحی فرم).</summary>
	int Arrange(int sq, bool apply)
	{
		int Y(int v) => v - BodyTop;
		bool ps = mode != null && (Mode)Math.Max(0, mode.SelectedIndex) == Mode.Psiphon; // Visible پیش از نمایش فرم false است
		if (apply)
		{
			var pr = design[power]; int sz = pr.Width - sq;
			if (power.Width != sz || power.Top != pr.Y) power.Bounds = new Rectangle(pr.X + sq / 2, pr.Y, sz, sz);
			foreach (var c in new Control[] { method, info, errLine, statsCard, infoCard, modeLbl }.Concat(chips)) c.Top = design[c].Y - sq;
			// کنترل‌های پنهان بالای پنل می‌مانند تا محدودهٔ پیمایش را بزرگ نکنند
			foreach (var c in new Control[] { region, methodNote, optBranchLbl, optStratLbl, optBranch, optStrat, optBranchDesc, optStratDesc })
				if (c != null) c.Top = 0;
			if (rt != null) foreach (var c in rtLbl.Concat<Control>(rt).Concat(rtDesc).Concat(rgLbl).Concat(rg)) c.Top = 0;
			if (freeCombo != null) foreach (var c in new Control[] { freeLbl, freeCombo, freeDesc, freeListLbl, freeListCombo, freeListDesc, freeProtoLbl, freeProtoCombo, freeProtoDesc, freeFmtLbl, freeFmtCombo, freeFmtDesc, freeMirrorLbl, freeMirrorCombo, freeMirrorDesc, prioLbl, prioCombo, prioDesc }) c.Top = 0;
			if (torCombo != null) foreach (var c in new Control[] { torLbl, torCombo, torDesc, torBrLbl, torBridges, torExitLbl, torExitCombo, torExitDesc, vgCountryLbl, vgCountryCombo, vgCountryDesc, vgProtoLbl, vgProtoCombo, vgProtoDesc, vgSortLbl, vgSortCombo, vgSortDesc, fxLbl, fxLogin, fxDesc, fxCountryLbl, fxCountry, fxCountryDesc, fxAcctLbl, fxAcct, fxBtnLbl, fxQuota, fxRemove, ghLbl, ghLogin, ghDesc, ghCountryLbl, ghCountry, ghCountryDesc, ghTransportLbl, ghTransport, ghTransportDesc, ghQuotaLbl, ghQuota, wgCountryLbl, wgCountry, wgCountryDesc, wgSiteLbl, wgSite, wgSiteDesc, wgImpLbl, wgImpDesc, wgClear, wgFreeLbl, wgFree, wgFreeDesc, wgSignupLbl, wgSignup, wgSignupDesc, vlPickLbl, vlPick, vlPickDesc, vlCdnLbl, vlCdn, vlCdnDesc, vlSiteLbl, vlSite, vlSiteDesc, vlQuotaLbl, vlQuota, vlImpLbl, vlImpDesc, vlClear }) c.Top = 0; // 0.13.0-test5; batch 2; Veilora
		}
		int y = design[chips[chips.Length - 1]].Bottom + BodyTop - sq + 10;
		void Row(Label l, Control c, Label d)
		{
			if (apply) { l.Top = Y(y); c.Top = Y(y); }
			y += c.Height + 1;
			if (d != null) { d.Height = HintH(d); if (apply) d.Top = Y(y); y += d.Height; }
			y += 4;
		}
		if (ps) { if (apply) region.Top = Y(y); y += region.Height + 10; }
		if (optBranch != null && optShown)
		{
			// ردیف: برچسب + کومبو + توضیح کوتاه گزینهٔ انتخاب‌شده
			Row(optBranchLbl, optBranch, optBranchDesc);
			if (rgShown[0]) Row(rgLbl[0], rg[0], null);
			Row(optStratLbl, optStrat, optStratDesc);
		}
		// v0.11.1: در ترکیبی یادداشت پیش از ردیف‌های مسیر می‌آید تا بدون پیمایش دیده شود (تست چیدمان)
		bool noteFirst = rt != null && rtShown[0];
		if (noteFirst && methodNote != null && noteShown) { if (apply) methodNote.Top = Y(y); y += methodNote.Height + 6; }
		if (rt != null)
			for (int k = 0; k < 2; k++)
				if (rtShown[k]) { Row(rtLbl[k], rt[k], rtDesc[k]); if (rgShown[k + 1]) Row(rgLbl[k + 1], rg[k + 1], null); }
		if (freeCombo != null && freeShown) { if (freeCountryShown) Row(freeLbl, freeCombo, freeDesc); if (freeCountryShown) Row(freeListLbl, freeListCombo, freeListDesc); Row(freeProtoLbl, freeProtoCombo, freeProtoDesc); Row(freeFmtLbl, freeFmtCombo, freeFmtDesc); Row(freeMirrorLbl, freeMirrorCombo, freeMirrorDesc); if (!freeCountryShown) Row(prioLbl, prioCombo, prioDesc); } // 0.12.0-free-configs + hub rows + manual priority
		if (torCombo != null && torShown) Row(torLbl, torCombo, torDesc); // 0.13.0-tor
		if (torBridges != null && torBrShown) Row(torBrLbl, torBridges, null);
		if (torExitCombo != null && torExitShown) Row(torExitLbl, torExitCombo, torExitDesc);
		if (vgProtoCombo != null && vgShown) { Row(vgCountryLbl, vgCountryCombo, vgCountryDesc); Row(vgProtoLbl, vgProtoCombo, vgProtoDesc); Row(vgSortLbl, vgSortCombo, vgSortDesc); }
		if (fxLogin != null && fxShown) { Row(fxCountryLbl, fxCountry, fxCountryDesc); Row(fxAcctLbl, fxAcct, null); Row(fxLbl, fxLogin, fxDesc); Row(fxBtnLbl, fxQuota, null); fxRemove.Top = fxQuota.Top; } // انتخاب کشور + چند حساب موزیلا
		if (ghLogin != null && ghShown) { Row(ghCountryLbl, ghCountry, ghCountryDesc); Row(ghTransportLbl, ghTransport, ghTransportDesc); Row(ghLbl, ghLogin, ghDesc); Row(ghQuotaLbl, ghQuota, null); } // Ghostunnel: کشور + پروتکل + حساب + سهمیه
		if (wgSite != null && wgShown) { Row(wgCountryLbl, wgCountry, wgCountryDesc); Row(wgSiteLbl, wgSite, wgSiteDesc); if (wgFreeShown) { Row(wgFreeLbl, wgFree, wgFreeDesc); if (wgSignupShown) Row(wgSignupLbl, wgSignup, wgSignupDesc); } Row(wgImpLbl, wgClear, wgImpDesc); } // item 2: Windscribe / Proton — کشور + سایت رسمی (گرفتن خودکار) + وضعیت/حذف کانفیگ، بدون وارد کردن دستی
		if (vlSite != null && vlShown) { Row(vlPickLbl, vlPick, vlPickDesc); Row(vlCdnLbl, vlCdn, vlCdnDesc); Row(vlSiteLbl, vlSite, vlSiteDesc); Row(vlQuotaLbl, vlQuota, null); Row(vlImpLbl, vlClear, vlImpDesc); } // Veilora: سرور/کشور + CDN + سایت رسمی (گرفتن خودکار لینک) + سهمیه + وضعیت/حذف، بدون وارد کردن دستی
		if (!noteFirst && methodNote != null && noteShown) { if (apply) methodNote.Top = Y(y); y += methodNote.Height + 6; }
		return y;
	}
	/// <summary>ارتفاع توضیح زیر کومبو: یک خط؛ اگر متن (با وجود توضیح کوتاه) جا نشد دو خط، نه «…».</summary>
	static int HintH(Label d)
	{
		if (string.IsNullOrEmpty(d.Text)) return 16;
		int th = TextRenderer.MeasureText(d.Text, d.Font, new Size(d.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.RightToLeft).Height;
		return Math.Max(16, th + 1);
	}

	// ─────────────── ورکر و دستورات از راه دور ───────────────
	async Task Guard(string what, Func<Task> f)
	{
		try { await f(); }
		catch (Exception ex) { Log(Err.Note(Err.Unexpected, what + ": " + ex.GetType().Name + ": " + ex.Message)); }
	}

	Task Beat() => Remote.HeartbeatAsync(remote?.WorkerUrl ?? Remote.DefaultWorker, tunnel != null && tunnel.Alive, tunnel?.Active?.Name);

	/// <summary>
	/// 0.11.7: every error code goes into the telemetry queue (TelClient → /api/v2/events, batched, deduped, offline-safe)
	/// with engine, mode and exit country. Replaces the old per-error POST /api/v1/errors (max 20 per run).
	/// </summary>
	void ReportToWorker(string code, string detail)
	{
		if (code == Err.Cancelled) return;
		session.Noted(code, TelNow);
		TelClient.Mode = ((Mode)Math.Max(0, CurrentModeIndex)).ToString(); TelClient.Engine = tunnel?.Active?.Name ?? TelClient.Engine;
		TelClient.Report(code, detail);
	}
	readonly SessionWatch session = new(); readonly LatencyWatch latWatch = new();
	static long TelNow => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
	readonly System.Windows.Forms.Timer telTimer = new() { Interval = 60_000 };
	Task TelTick() => TelClient.TickAsync(remote?.WorkerUrl ?? Remote.DefaultWorker);
	volatile int CurrentModeIndex;

	async Task CheckRemote()
	{
		var r = await Remote.CheckAsync(); remote = r;
		// اعلان‌ها: اگر فایل دستورات خوانده نشد (اینترنت نبود)، فهرست قبلی می‌ماند
		if (r.ManifestOk) { notes = r.Notes; UpdateBell(); }
		if (r.Deprecated)
		{
			wantConnected = false;
			await DisconnectAsync(); power.Enabled = false;
			ShowBanner("این نسخه منسوخ شده؛ برای دریافت نسخهٔ جدید بزنید", r.Download);
			info.Text = r.DeprecatedMsg ?? "این نسخه دیگر پشتیبانی نمی‌شود.";
			if (seen.Add("dep")) MessageBox.Show(this, (r.DeprecatedMsg ?? "این نسخه منسوخ شده است.") + "\n\n" + r.Download, "راه", MessageBoxButtons.OK, MessageBoxIcon.Warning);
			return;
		}
		if (Remote.IsNewer(r.Latest))
		{
			ShowBanner($"نسخهٔ جدید {r.Latest} آمد — دانلود", r.Download);
			if (seen.Add("v" + r.Latest)) Log($"نسخهٔ جدید {r.Latest}: {r.Changelog?.Split('\n').FirstOrDefault()}");
		}
		// 0.11.7: in-app update from the RahVPN repo's Windows releases (asset for this CPU, sha256-checked); the banner click runs it
		if (!updating)
		{
			var o = await UpdateClient.CheckAsync();
			if (o?.Pick != null) { upd = o; ShowBanner($"نسخهٔ جدید {o.Release.Version} آمد — به‌روزرسانی", o.Release.HtmlUrl); if (seen.Add("u" + o.Release.Version)) Log($"به‌روزرسانی {o.Release.Version} آماده است ({o.Pick.Asset.Name})"); }
			else if (o?.Code == TelCodes.UpdateNoAsset && seen.Add("u602" + o.Release.Version)) Log($"نسخهٔ {o.Release.Version} برای این پردازنده ({UpdateClient.OsArch}) ساخته نشده");
		}
		// v0.10.6: announcement قدیمی دیگر پنجرهٔ تک‌باره یا نوار بالا ندارد؛ یکی از اعلان‌های بخش اعلان‌هاست
		if (r.CmdId != null && !Seen("c:" + r.CmdId))
		{
			Log($"دستور از سرور: {r.CmdAction}");
			if (r.CmdAction == "disconnect") { wantConnected = false; await DisconnectAsync(); }
			else if (r.CmdAction == "reconnect" && tunnel != null) await Reconnect();
			else if (r.CmdAction == "message" && r.CmdMsg != null) MessageBox.Show(this, r.CmdMsg, "راه");
		}
	}

	void ShowBanner(string text, string url) { banner.Text = text; bannerUrl = url; banner.Visible = true; }

	UpdateClient.Offer upd; volatile bool updating;
	/// <summary>0.11.7: banner click → changelog + confirm → disconnect → download/verify (progress on the banner) → helper swaps files → close.</summary>
	async Task RunUpdate()
	{
		if (updating || upd?.Pick == null) return;
		var o = upd; string v = o.Release.Version;
		string notes = UpdatePlan.Changelog(o.Release.Body);
		var ok = MessageBox.Show(this, $"نسخهٔ {v} آمده است.\n\n{notes}\n\nدانلود ({o.Pick.Asset.Size / 1048576} مگابایت)، بررسی و نصب شود؟ اتصال قطع می‌شود و برنامه دوباره باز می‌شود.",
			"به‌روزرسانی راه", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
		if (ok != DialogResult.Yes) return;
		updating = true;
		try
		{
			wantConnected = false; await DisconnectAsync();
			var prog = new Progress<int>(p => banner.Text = $"دانلود نسخهٔ {v}… {p}٪");
			string dir = await UpdateClient.DownloadAndStageAsync(o, prog, CancellationToken.None);
			if (dir == null || !UpdateClient.StartHelper(dir, v))
			{
				banner.Text = $"نسخهٔ جدید {v} آمد — به‌روزرسانی";
				if (MessageBox.Show(this, "به‌روزرسانی انجام نشد (فایل دانلود نشد یا بررسی آن رد شد). صفحهٔ دانلود باز شود؟", "به‌روزرسانی راه",
					MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign) == DialogResult.Yes)
					try { System.Diagnostics.Process.Start(o.Release.HtmlUrl ?? Remote.ReleasesPage); } catch { }
				return;
			}
			Log($"نصب نسخهٔ {v}؛ برنامه بسته و دوباره باز می‌شود");
			await TelClient.TickAsync(remote?.WorkerUrl ?? Remote.DefaultWorker);
			Close();
		}
		finally { updating = false; }
	}

	/// <summary>تعداد اعلان‌های خوانده‌نشده روی زنگوله (بزرگ‌تر + دایرهٔ قرمز با عدد، یا کوچک و بدون نشان).</summary>
	void UpdateBell()
	{
		int n = notes.Count(x => !IsSeen(x.SeenKey));
		bell.Unread = n;
		bell.Bounds = n > 0 ? new Rectangle(168, 12, 34, 34) : new Rectangle(171, 15, 28, 28);
		bell.Text = n > 0 ? $"اعلان‌ها ({n})" : "اعلان‌ها";
		bell.Invalidate();
	}

	void OpenNotes()
	{
		var list = notes.ToList();
		MarkSeen(list.Select(x => x.SeenKey));   // باز کردن فهرست = همه خوانده شد؛ نشان قرمز همان لحظه می‌رود
		UpdateBell();
		using var f = new NotesForm(list);
		f.ShowDialog(this);
	}

	/// <summary>هر اعلان/دستور فقط یک بار (بین اجراها هم) نمایش/اجرا می‌شود.</summary>
	static readonly string SeenFile = Path.Combine(Paths.Root, "seen.txt");
	static bool IsSeen(string key)
	{
		try { return File.Exists(SeenFile) && File.ReadAllLines(SeenFile).Contains(key); } catch { return false; }
	}
	static void MarkSeen(System.Collections.Generic.IEnumerable<string> keys)
	{
		try
		{
			Directory.CreateDirectory(Paths.Root);
			var have = File.Exists(SeenFile) ? File.ReadAllLines(SeenFile) : new string[0];
			var add = keys.Where(k => !string.IsNullOrEmpty(k) && !have.Contains(k)).Distinct().ToArray();
			if (add.Length > 0) File.AppendAllLines(SeenFile, add);
		}
		catch { }
	}
	static bool Seen(string key)
	{
		string f = Path.Combine(Paths.Root, "seen.txt");
		try { if (File.Exists(f) && File.ReadAllLines(f).Contains(key)) return true; Directory.CreateDirectory(Paths.Root); File.AppendAllLines(f, new[] { key }); } catch { }
		return false;
	}

	static Label Lbl(string t, Font f, Color c, int x, int y, int w, int h) =>
		new() { Text = t, Font = f, ForeColor = c, BackColor = Color.Transparent, Bounds = new Rectangle(x, y, w, h), UseMnemonic = false };

	void Log(string m)
	{
		// debug P1: closing/disposed must not lose teardown logs — file fallback always
		if (IsDisposed || !IsHandleCreated) { try { Directory.CreateDirectory(Paths.Logs); File.AppendAllText(Path.Combine(Paths.Logs, "app.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {m}\r\n"); } catch { } return; }
		if (InvokeRequired) { try { BeginInvoke(new Action(() => Log(m))); } catch { try { Directory.CreateDirectory(Paths.Logs); File.AppendAllText(Path.Combine(Paths.Logs, "app.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {m}\r\n"); } catch { } } return; }
		if (IsDisposed || logBox.IsDisposed) return;
		logBox.AppendText($"{DateTime.Now:HH:mm:ss}  {m}\r\n");
		try { Directory.CreateDirectory(Paths.Logs); File.AppendAllText(Path.Combine(Paths.Logs, "app.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {m}\r\n"); } catch { }
	}

	string DiagReport()
	{
		var sb = new System.Text.StringBuilder();
		sb.AppendLine($"RahVPN {Version} • {Environment.OSVersion.VersionString} • {(Environment.Is64BitOperatingSystem ? "x64" : "x86")} • {DateTime.Now:yyyy-MM-dd HH:mm}");
		sb.AppendLine($"حالت: {ModeNames[Math.Max(0, mode.SelectedIndex)]} • ایران مستقیم: {irDirect} • جداسازی: {Split.Apps.Count} برنامه/{Split.Domains.Count} سایت • IPv6: {Tunnel.HasIPv6()}");
		sb.AppendLine("— کدهای خطا —"); sb.AppendLine(Err.Report());
		sb.AppendLine("— sing-box —"); sb.AppendLine(Tunnel.LastLines("sing-box", 8));
		sb.AppendLine("— لاگ برنامه —"); sb.AppendLine(string.Join("\r\n", logBox.Lines.Skip(Math.Max(0, logBox.Lines.Length - 40))));
		return DiagPlan.Redact(sb.ToString()); // 0.13.0-test5: گزارش بدون IP/توکن/مسیر کاربر
	}

	// ─────────────── وضعیت و اتصال ───────────────
	/// <summary>0.11.6 fix (مورد ۶): نشان/دکمه از UiText.Look (بیکار = «● وصل نیست» خاکستری؛ قرمز فقط «متصل ولی داده رد نمی‌کند»).</summary>
	void SetState(State st, string sub = null)
	{
		var look = UiText.Look(st); shownState = st;
		badge.Text = look.Badge; badge.ForeColor = ToneColor(look.Tone); power.Text = look.Button;
		power.Mode = st switch { State.Off => PowerOrb.Look.Off, State.On => PowerOrb.Look.On, State.OnNoData => PowerOrb.Look.Warn, _ => PowerOrb.Look.Busy };
		if (sub != null) info.Text = UiText.Isolate(sub); // 0.11.6 fix: متن فارسی/انگلیسی با جداسازی دوجهته
		// 0.11.6 fix (مورد ۶): «در حال قطع» کارت خروجی و مدت اتصال را تا پایان پاک‌سازی نگه می‌دارد (UiText.KeepsStats)
		if (!UiText.KeepsStats(st)) ResetStats();
		power.Invalidate();
		SyncOrbit();
		if (st == State.Off) RefreshGate(); // batch 1: idle again → the gate reason (if any) is back
	}
	State shownState = State.Off;
	static Color ToneColor(UiText.Tone t) => t switch { UiText.Tone.Green => Theme.Green, UiText.Tone.Red => Theme.Red, UiText.Tone.Amber => Theme.Amber, _ => Theme.Dim };

	internal const string NoDataBadge = UiText.NoDataBadge;

	void ShowError(string msg)
	{
		errLine.Text = msg; errLine.Visible = !string.IsNullOrEmpty(msg);
		info.Visible = !errLine.Visible;
	}

	// ─────────────── جریان تکی اتصال (v0.10.6) ───────────────
	// باگ 0.10.6: نگهبان (AutoReconnect)، تلاش دوبارهٔ زمان‌دار (ScheduleRetry، async void)، ترمیم، تغییر تنظیمات و دستور سرور
	// هر کدام مستقل Connect را صدا می‌زدند و فیلدهای مشترک cts/tunnel/busy را بازنویسی می‌کردند؛ دو مسابقه هم‌زمان روی همان پورت‌ها
	// اجرا می‌شد، KillStrays یکی موتورهای دیگری را می‌کشت، و لغو/سقف ۴ دقیقهٔ یک جریان، مسابقهٔ جریان دیگر را با E102 کاذب تمام می‌کرد.

	/// <summary>
	/// اجرای یک جریان به‌صورت انحصاری: جریان فعلی لغو می‌شود، تا پایان کامل (و پاک‌سازی) آن صبر می‌شود، بعد این یکی اجرا می‌شود.
	/// اگر در این فاصله درخواست تازه‌تری آمده باشد، این یکی اصلاً اجرا نمی‌شود. همه روی thread رابط کاربری.
	/// </summary>
	async Task Exclusive(Func<CancellationToken, Task> body)
	{
		int my = ++flowGen;
		flowCts?.Cancel();
		await flowGate.WaitAsync();
		try
		{
			if (my != flowGen) return;
			var c = new CancellationTokenSource(); flowCts = c;
			try { await body(c.Token); }
			catch (OperationCanceledException) { }
			catch (Exception ex) { Log("خطا: " + Err.Note(Err.Unexpected, ex.GetType().Name + ": " + ex.Message)); }
			finally { if (flowCts == c) flowCts = null; c.Dispose(); }
		}
		finally { flowGate.Release(); }
	}

	/// <summary>پاک‌سازی موتورهای جامانده از اجرای قبلی؛ داخل همان قفل تا با اولین مسابقه هم‌زمان نشود.</summary>
	async Task StartupCleanup()
	{
		await flowGate.WaitAsync();
		// Pass 5: بعد از پاک‌سازی، تأیید که از اجرای قبلی (کرش/بستن اجباری) هیچ موتور، کارت یا مسیر RahVPN نمانده (EnsureClean، با لاگ)
		var lg = new Progress<string>(Log);
		try { await Task.Run(() => { int k = Proc.KillStrays(); if (k > 0) ((IProgress<string>)lg).Report(Err.Note(Err.StraysKilled, $"{k} پردازش (بعد از کرش قبلی)")); NetFix.RestoreDns(lg); NetFix.Cleanup(false); Tunnel.EnsureClean(lg); }); }
		catch { }
		finally { flowGate.Release(); }
	}

	async Task Toggle()
	{
		// v0.11.2: لغو و بلافاصله اتصال دوباره — کلیک روی جریانِ در حال لغو/قطع گم نمی‌شود و بعد از پاک‌سازی وصل می‌کند (FlowPolicy)
		var c0 = flowCts;
		var toggleAction = FlowPolicy.Toggle(stopping, c0 != null, c0 != null && c0.IsCancellationRequested, tunnel != null);
		switch (toggleAction)
		{
			case FlowPolicy.ToggleAction.Cancel:
				wantConnected = false; Log(Err.Note(Err.Cancelled, "توسط کاربر (دکمهٔ لغو)")); try { c0.Cancel(); } catch (ObjectDisposedException) { } return;   // لغو اتصال / تلاش بعدی / انتظار شبکه
			case FlowPolicy.ToggleAction.Disconnect:
				wantConnected = false; await DisconnectAsync(); return;
			case FlowPolicy.ToggleAction.QueueConnect:
				Log("اتصال دوباره بعد از پایان پاک‌سازی…");
				break;
		}
		// Batch 1 (Android parity): a sign-in / bridge method that is not set up never starts a race (it would only end in E187 / E180 / E171)
		var gate = Gate();
		if (gate != null) { wantConnected = false; Log(gate); ShowError(gate); SyncOrbit(); return; }
		if (toggleAction != FlowPolicy.ToggleAction.QueueConnect && System.Threading.Interlocked.Exchange(ref _manualConnect, 1) != 0) return; // queued reconnect must not be dropped by gate held by in-flight Toggle // manual attempt already in flight
		try { wantConnected = true; await Exclusive(ct => ConnectLoop(false, ct)); }
		finally { System.Threading.Volatile.Write(ref _manualConnect, 0); }
	}

	Task DisconnectAsync() => Exclusive(ct => TeardownAsync(quiet: false));

	Task Reconnect() => Exclusive(async ct => { session.Noted("reconnect", TelNow); await TeardownAsync(quiet: false); await ConnectLoop(true, ct); });

	/// <summary>
	/// یک اتصال: (اگر کارت شبکه قطع است، انتظار برای شبکه) → یک مسابقهٔ تازه. اتصال دوبارهٔ خودکار حذف شده:
	/// اگر وصل نشد یا بعداً اتصال افتاد، برنامه دوباره تلاش نمی‌کند و کاربر خودش «اتصال» را می‌زند.
	/// </summary>
	async Task ConnectLoop(bool auto, CancellationToken ct)
	{
		try
		{
			if (tunnel != null) await TeardownAsync(quiet: true);
			await WaitForNetworkAsync(ct, force: false);
			if (!await ConnectOnce(auto, ct)) wantConnected = false;
		}
		catch (OperationCanceledException)
		{
			// لغو توسط کاربر (wantConnected=false)؛ اگر جریان تازه‌تری جای این را گرفته، وضعیت را آن تعیین می‌کند
			if (!wantConnected && tunnel == null) SetState(State.Off, "لغو شد");
			throw;
		}
	}

	/// <summary>
	/// اگر کارت فیزیکی قطع است (یا force و اینترنت مستقیم کار نمی‌کند) «قطع — منتظر شبکه» نشان داده می‌شود و تا برگشت شبکه
	/// هیچ مسابقه‌ای شروع نمی‌شود. با رویداد ویندوز بیدار می‌شود و هر ۱۵ ثانیه هم دوباره بررسی می‌کند.
	/// </summary>
	async Task WaitForNetworkAsync(CancellationToken ct, bool force)
	{
		if (!force && NetWatch.EvaluateNotDown()) return;
		bool shown = false;
		while (true)
		{
			ct.ThrowIfCancellationRequested();
			NetWatch.Evaluate();
			if (!NetWatch.Down && await Task.Run(() => NetFix.Probe()))
			{
				if (shown) await WaitReadyAsync(ct);
				if (shown) Log("شبکه برگشت ✓ — یک مسابقهٔ تازه");
				return;
			}
			ct.ThrowIfCancellationRequested();
			if (!shown) { shown = true; SetState(State.NoNetwork, "اتصال شبکه قطع است؛ با برگشت Wi-Fi/کابل خودکار وصل می‌شود"); method.Text = ""; }
			await NetWatch.WaitChangeAsync(15000, ct, NetWatch.ChangeGen);
			if (NetWatch.Online) await Task.Delay(1500, ct); // فرصت به DHCP/DNS
		}
	}

	/// <summary>
	/// v0.10.6 fix2: بعد از برگشت Wi-Fi، مسابقه فقط وقتی شروع می‌شود که اینترنت واقعاً آماده باشد (DNS سیستم + یک مقصد خارجی،
	/// دو بار پشت‌سرهم) — قبلاً مسابقه ۲ ثانیه بعد از وصل شدن کارت شروع می‌شد. حداکثر ۳۰ ثانیه صبر، بعد به هر حال مسابقه.
	/// </summary>
	async Task WaitReadyAsync(CancellationToken ct)
	{
		var sw = System.Diagnostics.Stopwatch.StartNew(); int ok = 0; bool noted = false;
		while (sw.Elapsed.TotalSeconds < 30)
		{
			ct.ThrowIfCancellationRequested();
			if (await Task.Run(() => NetFix.Ready())) { if (++ok >= 2) return; }
			else
			{
				ok = 0;
				if (!noted) { noted = true; Log(Err.Note(Err.NetNotReady, "صبر برای DHCP/DNS قبل از مسابقه")); }
			}
			await Task.Delay(1500, ct);
		}
		Log("⚠ اینترنت پس از ۳۰ ثانیه هم کامل آماده نشد؛ مسابقه به هر حال شروع می‌شود");
	}

	/// <summary>یک تلاش کامل (یک مسابقه + تونل). true یعنی متصل شد. در صورت شکست، همه‌چیز تا آخر پاک می‌شود.</summary>
	async Task<bool> ConnectOnce(bool auto, CancellationToken ct, Mode? over = null, bool underBlocker = false)
	{
		busy = true; ShowError(null);
		SetState(auto ? State.Reconnecting : State.Connecting, UiText.Connecting(over ?? (Mode)Math.Max(0, mode.SelectedIndex))); // 0.11.6 fix: متن بر اساس حالت
		method.Text = "";
		// سقف ۴ دقیقه برای همین تلاش (E502) — جدا از لغو کاربر
		using var cap = CancellationTokenSource.CreateLinkedTokenSource(ct);
		cap.CancelAfter(RaceBudget.Of(Methods.ScanSeconds, Methods.ConnectSeconds).AttemptCap(over ?? (Mode)Math.Max(0, mode.SelectedIndex))); // 0.11.6: با «مهلت اتصال» کاربر
		var t0 = new Tunnel { UnderBlocker = underBlocker && Tunnel.BlockerHeld }; tunnel = t0;
		// مقادیر رابط روی همین thread خوانده می‌شوند (نه داخل Task.Run)
		int mi = over.HasValue ? (int)over.Value : Math.Max(0, mode.SelectedIndex); bool ir = irDirect; var token = cap.Token;
		tunnelMode = mi; // batch 3: header names the connected method (ModeSettings.HeaderTitle); chips / menus are never disabled (Android d368676)
		var started = System.Diagnostics.Stopwatch.StartNew();
		var progress = new Progress<string>(Log);
		try
		{
			CurrentModeIndex = mi;
			Log("نسخهٔ برنامه: " + Build); // Pass 5: هر گزارش نشان می‌دهد با کدام ساخت (commit) اجرا شده
			Candidate.PsiphonRegion = region.SelectedIndex > 0 ? Regions[region.SelectedIndex].Code : null;
			if (Candidate.PsiphonRegion != null && (Mode)mi == Mode.Psiphon) Log($"کشور سایفون: {Regions[region.SelectedIndex].Name}");
			if ((Mode)mi == Mode.Hybrid)
				Log("حالت ترکیبی: گوگل/یوتیوب از IPهای تمیز لبهٔ گوگل با شکستن TLS (بدون سرور)؛ بقیه برای هر سرویس مسابقهٔ «مستقیم» و WARP — برنده تا پایان این اتصال به خاطر سپرده می‌شود");
			if ((Mode)mi == Mode.Direct)
				Log($"اتصال مستقیم (ByeDPI): راه خروج {Methods.Find(Methods.DirectModeBranches, Methods.DirectBranch).Title} • راهبرد {Methods.Find(Methods.DirectStrategies, Methods.DirectStrategy).Title}");
			// v0.11.1: راه خروج دستی و کشور Psiphon هر بخش در لاگ
			{
				var bk = BranchRegionKey((Mode)mi);
				if (bk != null && Methods.DirectBranch == "psiphon")
					Log("کشور Psiphon: " + (Methods.Region(bk) ?? "خودکار"));
				foreach (var (rk, gk) in RouteSlots((Mode)mi))
				{
					var o = Methods.Find(rk == "hybrid.direct" ? Methods.HybridDirectRoutes : Methods.WarpRoutes, Methods.Route(rk));
					Log($"راه خروج ({rk}): {o.Title}" + (o.Id == "psiphon" ? " • کشور Psiphon: " + (Methods.Region(gk) ?? "خودکار") : o.Id == Methods.FreeRoute ? " • کشور کانفیگ رایگان: " + FreeConfig.Title(Methods.FreeCountry) : ""));
				}
				if ((Mode)mi == Mode.Free) Log("کانفیگ رایگان: کشور " + FreeConfig.Title(Methods.FreeCountry) + " • " + Methods.HubSettings().Describe() + $" • منبع github.com/{FreeConfig.Repo} (MIT) • سرورهای عمومی دیگران، مستقیم نیست");
				if ((Mode)mi == Mode.SmartAi) Log("کانفیگ رایگان هوشمند: IP تمیز برای AI از فهرست‌های meta و google اول، بعد secure و verified (کشور " + FreeConfig.Title(Methods.FreeCountry) + " • " + Methods.HubSettings().Describe() + $" • منبع github.com/{FreeConfig.Repo} (MIT) • سرورهای عمومی دیگران، مستقیم نیست");
			}
			// 0.12.0-test (stability rule): TUN up is not «connected» yet — «connected» only after the in-tunnel data check (ConnectAsync returns)
			t0.TunReady = c => UiPost(() => { tunReadyAt = healthClock.Elapsed; tunReadyGen = connGen + 1; if (tunnel != t0 || token.IsCancellationRequested) return; SetState(UiText.OnTunUp(), $"{c.Name} • تونل بالا آمد؛ بررسی اتصال در پس‌زمینه…"); method.Text = c.Title; });
			t0.TunSwitch = c => UiPost(() => { if (tunnel != t0 || token.IsCancellationRequested) return; SetState(auto ? State.Reconnecting : State.Connecting, $"{c.Name} داده رد نکرد؛ روش بعدی…"); method.Text = ""; });
			var t = await Task.Run(() => t0.ConnectAsync((Mode)mi, ir, progress, token));
			token.ThrowIfCancellationRequested();
			var a = t0.Active;
			connectedAt = DateTime.Now; deadProbes = 0; dropNoted = false; probing = false; connGen++; Candidate.FreshScan = false; holdFailures = 0;
			connUplink = NetWatch.UplinkId; lastRx = lastTx = lastPRx = lastPTx = -1; meter.Reset(); rateSw.Restart();
			busy = false;
			// 0.11.6: Psiphon re-establish time; 0.13.0-test2: the last method kept without a passed data check starts in «no data» (TunGate.KeepLast)
			health.Begin(t0.StartedNoData, healthClock.Elapsed, a.Psiphon ? a.Took.TotalSeconds : 0);
			SetState(UiText.AfterTunnel(t0.StartedNoData), $"{a.Name} • {a.Took.TotalSeconds:0} ثانیه • IP {t?.Ip} ({t?.Loc})");
			method.Text = a.Title;
			stExit.Flag?.Dispose(); stExit.Flag = Theme.Flag(t?.Loc); stExit.FlagCode = t?.Loc; stExit.Note = UiText.ExitNote(a.Hybrid); // 0.11.6 fix: ترکیبی → «گوگل/یوتیوب: مستقیم»
			stExit.Value = t?.Loc == null ? "—" : Theme.CountryName(t.Loc); stExit.Title = t?.Ip ?? "خروجی"; stExit.Invalidate(); _ = MeasurePing(logIt: true);
			Log((t0.StartedNoData ? "متصل (تونل بالا؛ آزمون عبور داده هنوز رد نشده، اگر رد شد «وصل، بدون داده»): " : "متصل: ") + $"{a.Title} از طریق {a.Name} — خروجی {t?.Loc}/{t?.Colo}" + RoutePlan.ExitNote(a.Outline, a.Psiphon, a.Nat64Active, a.Gateway, t?.Warp));
			_ = RefreshFenixQuotaAsync(); // سهمیهٔ فایرفاکس تازه (اگر کهنه باشد) + نمایش عدد ذخیره‌شده
			if (a.Hybrid) Log("مسیرهای حالت ترکیبی " + await Tunnel.HybridLine(a, CancellationToken.None));
			watch.Interval = StabilityPlan.ProbeIntervalMs(health.NextDelayMs, Methods.KeepaliveOn && StabilityPlan.CurrentKeepaliveJitter, () => new Random().NextDouble()); watch.Start(); clock.Start(); _ = Beat();
			// 0.11.7 telemetry: context + slow connect (E316) / slow winner (E315)
			TelClient.Engine = a.Name; TelClient.Country = t?.Loc; TelClient.Mode = ((Mode)mi).ToString();
			session.Connected(TelNow); latWatch.Reset();
			if (Telemetry.SlowConnectCode(started.Elapsed.TotalSeconds) is string sc) TelClient.Report(sc, null, (long)started.Elapsed.TotalMilliseconds);
			if (Telemetry.SlowSpeedCode(a.RaceKBps) is string ss) TelClient.Report(ss, null, -1, (long)a.RaceKBps);
			TelClient.Q.FlushSoon();
			return true;
		}
		catch (Exception ex)
		{
			if (tunnel == t0) tunnel = null;
			busy = true; // تا پاک‌سازی تمام شود
			bool online = NetWatch.Evaluate();
			// پاک‌سازی کامل و منتظر ماندن برایش: sing-box، موتور برنده، هر موتور جامانده (پورت‌ها آزاد)
			await Task.Run(() => t0.Teardown(progress, repair: online, keepBlocker: underBlocker && wantConnected && KillSwitchPlan.Hold(Methods.KillSwitch, wantConnected)));
			bool cancelled = ex is OperationCanceledException;
			string code = ex is RahException re ? re.Code : cancelled ? (ct.IsCancellationRequested ? Err.Cancelled : Err.Timeout) : Err.Unexpected;
			// v0.10.6 fix2: مسابقه‌ای که شکست خورد، دفعهٔ بعد پایهٔ ذخیره‌شدهٔ aether را کنار می‌گذارد (اسکن تازه)
			if (code == Err.RaceFailed || code == Err.Timeout || code == Err.NoSystemTraffic) Candidate.FreshScan = true;
			if (ct.IsCancellationRequested)
			{
				// لغو کاربر، یا جریان تازه‌تر (مثلاً قطع شبکه) جای این را گرفته — دیگر بی‌صدا تمام نمی‌شود
				Log($"[{Err.Cancelled}] مسابقه بعد از {started.Elapsed.TotalSeconds:0} ثانیه متوقف شد — " + (!wantConnected ? "لغو توسط کاربر" : "جریان تازه‌تر (قطع/تغییر شبکه یا اتصال دوباره) جای آن را گرفت") + "؛ پاک‌سازی کامل انجام شد");
				if (!wantConnected) SetState(State.Off, "لغو شد");
				return false;
			}
			string msg = ex is RahException ? ex.Message : Err.Note(code, cancelled ? null : ex.GetType().Name + ": " + ex.Message);
			SetState(underBlocker && wantConnected ? State.OnNoData : State.Off, underBlocker && wantConnected ? "kill switch: تونل نگه داشته شده، داده رد نمی‌کند" : "وصل نشد");
			Log("خطا: " + msg); ShowError(msg.Length > 70 ? msg.Substring(0, 70) + "…" : msg);
			return false;
		}
		finally { busy = false; }
	}

	/// <summary>
	/// نگهبان. 0.11.6: پایش پیوستهٔ عبور داده با LinkHealth (هر ۴ ثانیه؛ در وضعیت بد هر ۱٫۵ ثانیه):
	///   • دو آزمون ناموفق پشت‌سرهم → «متصل ولی داده رد نمی‌کند» (دکمهٔ قرمز)؛ اولین آزمون موفق → همان لحظه حالت عادی.
	///   • ترمیم سریع وقتی شبکهٔ فیزیکی بالاست: ۶ ثانیه بی‌داده → ترمیم موتور (0.12.0-test: EngineRecovery — TUN پایین، موتور بیرون از تونل، بعد TUN)؛ ۲۸ ثانیه → مسابقهٔ تازه
	///     (حداکثر ۳ بار در ۵ دقیقه). برگشت شبکه بعد از قطع/تعویض و تونل هنوز بی‌داده → موتور همان لحظه دوباره اجرا می‌شود.
	///   • موتور روش بسته شد → دوباره اجرا می‌شود (نه قطع)؛ sing-box بسته شد → اتصال دوبارهٔ خودکار (با همان سقف)، وگرنه قطع.
	/// </summary>
	DateTime dropAt;
	/// <summary>
	/// 0.12.0-test fast recovery (CI: TUN/routes gone 3.9 s after the engine kill, almost all of it the wait for the next watchdog tick):
	/// a process exit runs the watchdog at once on the UI thread. The watchdog decides only from <see cref="Tunnel.ProcessHealth"/>, so an
	/// exit we caused ourselves (teardown, race, recovery restart: busy / recovering) changes nothing.
	/// </summary>
	/// <remarks>
	/// 0.13.0-test2: Process.Exited fires on a thread-pool thread — everything here goes through UiPost (BeginInvoke) and touches no
	/// control directly. Only the active method's engine or sing-box counts, and only while the watchdog runs (race losers, scanners and
	/// our own restarts exit all the time; each used to start a watchdog run of its own).
	/// </remarks>
	void OnProcExited(string name) => UiPost(() => { if (tunnel != null && wantConnected && !busy && !recovering && watch.Enabled && tunnel.IsActiveProc(name)) _ = Guard("نگهبان", Watchdog); });
	async Task Watchdog()
	{
		if (tunnel == null || busy || recovering) return;
		string h = tunnel.ProcessHealth();
		// 0.12.0-test stability rule: engine died → TUN/routes down at once (normal internet), engine restarted outside the tunnel, TUN back only
		// after data passed through its SOCKS and then through the TUN (EngineRecovery; cap RecoveryBudget.Max per 5 min)
		if (h == Err.EngineDied && tunnel.Active != null)
		{
			TelClient.Report(Err.EngineRestart, "engine exited");
			Log(Err.Note(Err.EngineDied, tunnel.Active.Name) + (KillSwitchPlan.Hold(Methods.KillSwitch, wantConnected)
				? " → kill switch: TUN بالا می‌ماند (ترافیک خارجی بسته، ایران مستقیم) و موتور در جایش دوباره اجرا می‌شود"
				: " → TUN پایین می‌آید (اینترنت عادی) و موتور بیرون از تونل دوباره اجرا می‌شود"));
			await RecoverEngine("موتور بسته شده بود"); return;
		}
		// 0.13.0 kill switch holder: sing-box died = TUN really down. No open fresh race: recovery raises the blocker TUN
		// first, then restarts the engine under it (EngineRecovery holdTun). Kill switch off = the old auto-reconnect.
		if (h == Err.SingBoxDied && KillSwitchPlan.Hold(Methods.KillSwitch, wantConnected) && tunnel.Active != null)
		{
			Log(Err.Note(Err.SingBoxDied, Tunnel.LastLines("sing-box", 2)) + " → kill switch: TUN مسدودکننده بی‌درنگ برمی‌گردد و موتور زیر آن ترمیم می‌شود (مسابقهٔ باز نه)");
			TelClient.Report(Err.EngineRestart, "sing-box exited, kill switch hold");
			await RecoverEngine("sing-box بسته شده بود"); return;
		}
		if (h == Err.SingBoxDied && wantConnected && health.TakeAutoReconnect(healthClock.Elapsed))
		{
			Log(Err.Note(Err.SingBoxDied, Tunnel.LastLines("sing-box", 2)) + " → اتصال دوبارهٔ خودکار");
			TelClient.Report(Err.WatchdogReconnect, "sing-box exited");
			_ = AutoReconnect("sing-box بسته شد"); return;
		}
		if (h != null) { await ConnectionDropped(h, h == Err.SingBoxDied ? Tunnel.LastLines("sing-box", 2) : tunnel.Active?.Name); return; }
		// v0.12.0: حالت ترکیبی — موتور WARP بسته‌شده دوباره اجرا می‌شود (اتصال نمی‌افتد؛ تا برگشتن WARP سایت‌ها با مستقیم می‌روند)
		if (tunnel.Active is { Hybrid: true } hyb)
		{
			int g0 = connGen;
			System.Collections.Generic.List<string> re = null;
			try { re = await Task.Run(() => hyb.RespawnDeadWarps()); }
			catch (Exception ex) { Log(Err.Note(Err.HybridWarpDown, "اجرای دوبارهٔ موتور WARP: " + ex.Message)); }
			if (re != null) foreach (var w in re) Log(Err.Note(Err.HybridWarpDown, $"موتور WARP ({w}) بسته شده بود؛ دوباره اجرا شد"));
			if (g0 != connGen || tunnel == null || busy) return;
		}
		// 0.11.9: داوری Route که وسط آزمون/ترمیم رسید، همین‌جا (بعد از آن) اعمال می‌شود
		if (routeVerdictGen == connGen && !probing) { routeVerdictGen = -1; if (ApplyRouteCut()) return; }
		// stuck-probe guard: a probe past its hard deadline (PassesDataAsync timeout + slack) never blocks the watchdog for ever
		if (probing && (DateTime.Now - probingSince).TotalMilliseconds > health.ProbeTimeoutMs + 5000)
		{ Log("نگهبان: آزمون داده گیر کرده بود؛ نگهبان از نو ادامه می‌دهد (ترمیم خودکار فعال است)"); probing = false; }
		if (probing) return;
		if (WatchdogPolicy.InTunGrace(tunReadyGen, connGen, (healthClock.Elapsed - tunReadyAt).TotalMilliseconds)) return; // grace after TUN up: no data probe yet (false E301)
		probing = true; probingSince = DateTime.Now;
		int gen = connGen; string name = tunnel.Active?.Name;
		try
		{
			var sentAt = healthClock.Elapsed; // 0.12.0-test: a stall counts from when the failed probe was sent (LinkHealth.Probe sentAt)
			bool trafficAlive = health.SkipProbeForTraffic(); // speed S2: traffic proves life, send no probe
			bool okData = trafficAlive || await Tunnel.PassesDataAsync(health.ProbeTimeoutMs);
			if (gen != connGen || tunnel == null || busy || recovering) return; // نتیجهٔ کهنهٔ اتصال قبلی
			var act = health.Probe(okData, healthClock.Elapsed, NetWatch.EvaluateNotDown(false), sentAt, trafficAlive);
			if (okData)
			{
				if (dropNoted)
				{
					Log($"تونل دوباره داده رد می‌کند ✓ (قطعی حدود {(DateTime.Now - dropAt).TotalSeconds:0} ثانیه)");
					double stall = (DateTime.Now - dropAt).TotalSeconds; // 0.11.7: E311 with the stall length
					if (Telemetry.StallCode(stall) is string st) TelClient.Report(st, null, (long)(stall * 1000));
				}
				deadProbes = 0; dropNoted = false;
				if (act == LinkHealth.Act.ShowOk) { if (shownState == State.Verifying) { connectedAt = DateTime.Now; Log($"عبور داده تأیید شد ✓ → متصل ({name})"); } SetState(State.On, shownState == State.Verifying ? $"{name} • عبور داده تأیید شد" : $"{name} • داده دوباره رد می‌شود"); method.Text = tunnel.Active?.Title ?? method.Text; _ = RefreshExit(gen); }
				// تاخیر جدا از آزمون سلامت: آزمون سلامت عمداً اتصال تازه می‌سازد (چند رفت‌وبرگشت)، تاخیر روی اتصال گرم سنجیده می‌شود.
				// 0.11.6 fix: بدون await (نمونهٔ اول تا ۶ ثانیه مهلت دارد و نگهبان نباید منتظر آن بماند)
				if (++okTicks % 4 == 1) _ = MeasurePing(); // speed S2: latency burst at most every 4th ok tick
					return;
			}
			ShowPing(-1);
			if (!dropNoted && health.NoData)
			{
				dropNoted = true; dropAt = DateTime.Now.AddSeconds(-health.Fails * LinkHealth.BadIntervalMs / 1000.0);
				Log(Err.Note(Err.DeadTunnel, $"روش {name}") + " — «متصل ولی داده رد نمی‌کند»؛ پایش پیوسته و ترمیم خودکار" + (tunnel.Active?.ChainNote ?? "")); // batch 3: intermediate state (Ghostunnel)
				int port = tunnel.Active?.Port ?? 0;
				_ = Task.Run(async () => { if (!await TelClient.DnsWorksAsync()) TelClient.Report(Err.DnsFail, "system resolver via TUN, 3 s"); }); // 0.11.7: E314
				// بدون await: نگهبان و رشتهٔ UI منتظر عیب‌یابی نمی‌مانند (گیر GUI test در 9d104df)؛ 0.11.9: داوری به LinkHealth (OnDropVerdict)
				DropDiag.Start(port, Log, verdict: v => UiPost(() => OnDropVerdict(gen, v)));
			}
			if (health.ShowNoData && badge.Text != NoDataBadge && UiText.OnDataLoss(shownState) == State.OnNoData) SetState(State.OnNoData, $"{name} • تونل بالاست ولی داده رد نمی‌کند");
			if (act == LinkHealth.Act.RestartEngine) { TelClient.Report(Err.EngineRestart, "no data", (long)(DateTime.Now - dropAt).TotalMilliseconds); session.Noted(Err.EngineRestart, TelNow); await RecoverEngine($"{(DateTime.Now - dropAt).TotalSeconds:0} ثانیه بی‌داده", stall: true); }
			else if (act == LinkHealth.Act.Reconnect) NoDataReconnect();
		}
		finally
		{
			if (gen == connGen) probing = false;
			if (tunnel != null && watch.Enabled) watch.Interval = StabilityPlan.ProbeIntervalMs(health.NextDelayMs, Methods.KeepaliveOn && StabilityPlan.CurrentKeepaliveJitter, () => new Random().NextDouble());
		}
	}

	/// <summary>
	/// 0.11.9 fix (E301 میدانی ۲۰۲۶-۱۲-۱۹، wg-nat64-fi): داوری DropDiag برای همین قطعی. فقط Route («اینترنت داخلی و موتور سالم‌اند؛ مسیر خارج
	/// قطع است») به LinkHealth.RouteCut می‌رود: دیگر ترمیم بی‌فایدهٔ همان موتور نیست و به محض RestartAfterSec بی‌داده مسابقهٔ تازه، بدون همان
	/// روش (RouteCuts، ۱۰ دقیقه). داوری اتصال قبلی (connGen عوض شده) نادیده؛ WiFi/Isp/Engine/Unknown = رفتار قبلی.
	/// اگر آزمون یا ترمیمی در جریان است، داوری نگه داشته می‌شود و نگهبان بعد از آن اعمالش می‌کند (دو کار هم‌زمان روی یک تونل نه).
	/// </summary>
	int routeVerdictGen = -1;
	void OnDropVerdict(int gen, string verdict)
	{
		if (verdict != DropDiag.Route || gen != connGen || tunnel == null || !wantConnected) return;
		routeVerdictGen = gen;
		if (busy || probing || recovering) { if (watch.Enabled) { watch.Stop(); watch.Interval = 300; watch.Start(); } return; }
		routeVerdictGen = -1;
		ApplyRouteCut();
	}

	/// <summary>داوری Route را به LinkHealth می‌دهد؛ true اگر همین حالا اتصال دوبارهٔ خودکار شروع شد.</summary>
	bool ApplyRouteCut()
	{
		if (tunnel == null || busy || recovering) return false;
		var act = health.RouteCut(healthClock.Elapsed);
		if (!health.RouteCutKnown) return false; // داده در این فاصله برگشت
		Log($"مسیر خارج روش {tunnel.Active?.Name} قطع است (عیب‌یابی E301) → اجرای دوبارهٔ همان موتور بی‌فایده است؛ "
			+ (act == LinkHealth.Act.Reconnect ? "مسابقهٔ تازه" : !health.AutoReconnectAllowed(healthClock.Elapsed) ? "ولی سقف اتصال دوبارهٔ خودکار پر است؛ ترمیم سریع مثل قبل"
				: $"مسابقهٔ تازه پس از {LinkHealth.RestartAfterSec:0} ثانیه بی‌داده"));
		if (act != LinkHealth.Act.Reconnect) { if (watch.Enabled) { watch.Stop(); watch.Interval = LinkHealth.BadIntervalMs; watch.Start(); } return false; }
		NoDataReconnect();
		return true;
	}

	/// <summary>
	/// اتصال دوبارهٔ خودکار نگهبان (تونل بی‌داده). 0.11.9: اگر به‌خاطر مسیر قطع است (LinkHealth.CutReconnect)، روش فعلی ۱۰ دقیقه روی همین
	/// شبکه از مسابقه کنار می‌رود (مگر روش ثابت بی‌جایگزین بوده: Tunnel.LastRaceSize ≤ 1) و نشانی اسکن‌شدهٔ مرده‌اش از scan-cache.txt برداشته می‌شود.
	/// </summary>
	bool MarkGhostDead(string why) { int gid = tunnel?.Active?.GhostServerId ?? 0; if (gid <= 0) return false; GhostNet.MarkDead(gid, why, new Progress<string>(Log)); return true; }
	void NoDataReconnect()
	{
		bool ghostDead = MarkGhostDead("E301: تونل داده رد نمی‌کند");
		TelClient.Report(Err.WatchdogReconnect, "no data", (long)(DateTime.Now - dropAt).TotalMilliseconds); session.Noted(Err.WatchdogReconnect, TelNow);
		bool cut = health.CutReconnect;
		if (cut)
		{
			var a = tunnel?.Active; string n = a?.Name;
			bool single = Tunnel.LastRaceSize <= 1;
			if (!single && n != null && !ghostDead) RouteCuts.Shared.Cut(n, connUplink, RouteCuts.Now);
			Log(single || n == null ? $"مسیر خارج قطع است → بدون ترمیم بی‌فایده، مسابقهٔ تازه با همان روش انتخابی {n} (جایگزینی ندارد)"
				: $"مسیر خارج قطع است → بدون ترمیم بی‌فایده، مسابقهٔ تازه بدون {n} ({RouteCuts.CooldownSec:0} ثانیه)");
			// 0.13.0-test2: saved endpoints of this network are forgotten only at the second failure (CacheStrikes), never on one route cut
			if (n != null && !CacheStrikes.Shared.Hit(n, connUplink, RouteCuts.Now)) Log($"{n}: نشانی‌های ذخیره‌شدهٔ این شبکه می‌مانند (اولین قطعی)");
			else if (a?.ScanKey == BpbPlan.ScanKey && a.ScanPeer != null) // 0.12.0-test: BPB endpoints of this network failed → next connect scans again
				_ = Task.Run(() => { if (BpbWarpScan.Forget(connUplink)) Log("نشانی‌های BPB-Warp-Scanner این شبکه با مسیر قطع کنار رفت؛ اتصال بعدی دوباره اسکن می‌کند"); });
			else if (BpbPlan.Nat64CcOfScanKey(a?.ScanKey) is string bpbCc && a.ScanPeer != null) // 0.12.0-test: BPB endpoints of this NAT64 gateway failed → next connect scans that gateway again
				_ = Task.Run(() => { if (BpbWarpScan.Forget(connUplink, bpbCc)) Log($"نشانی‌های BPB-Warp-Scanner دروازهٔ NAT64 {bpbCc} این شبکه با مسیر قطع کنار رفت؛ اتصال بعدی دوباره اسکن می‌کند"); });
			else if (WarpscoutPlan.KeyOfScanKey(a?.ScanKey) is string wsKey && a.ScanPeer != null) // 0.12.0-test: warpscout MASQUE endpoints of this network failed → next connect scans that key again
				_ = Task.Run(() => { if (WarpscoutScan.Forget(connUplink, wsKey)) Log($"نشانی‌های MASQUE (warpscout، {wsKey}) این شبکه با مسیر قطع کنار رفت؛ اتصال بعدی دوباره اسکن می‌کند"); });
			else if (a?.ScanKey != null && a.ScanPeer is ScanPlan.Ep ep)
			{
				string key = a.ScanKey;
				_ = Task.Run(() => { if (EndpointScan.ForgetPeer(key, ep)) Log($"نشانی {ep} ({key}) با مسیر قطع از حافظهٔ اسکن برداشته شد"); });
			}
		}
		else Log($"⚠ تونل {(DateTime.Now - dropAt).TotalSeconds:0} ثانیه داده رد نکرد → مسابقهٔ تازه (اتصال دوبارهٔ خودکار)");
		// 0.13.0 kill switch holder: no open fresh race while the TUN is held — recovery under the held TUN instead
		// (foreign stays closed, Iran direct); the user disconnect/switch is the deliberate way out.
		if (KillSwitchPlan.Hold(Methods.KillSwitch, wantConnected) && tunnel != null && tunnel.TunHeld)
		{
			// escalation ladder: stage 1 restart once (never with expired credentials), then stage 2 fresh race under the blocker TUN
			if (EscalationPlan.Next(holdFailures, tunnel.Active?.CredsExpired ?? false) == EscalationPlan.Stage.FreshRace)
			{
				Log("kill switch مرحلهٔ ۲: اجرای دوبارهٔ همان موتور کافی نبود/اعتبارش تمام شده؛ مسابقهٔ تازه زیر TUN نگه‌داشته‌شده (ترافیک خارجی بسته، ایران مستقیم)");
				_ = AutoReconnect(cut ? "مسیر خارج قطع بود" : "تونل داده رد نمی‌کرد", underBlocker: true);
			}
			else
			{
				Log("kill switch مرحلهٔ ۱: TUN نگه داشته می‌شود و موتور یک بار در جایش دوباره اجرا می‌شود");
				_ = RecoverEngine(cut ? "مسیر خارج قطع بود" : "تونل داده رد نمی‌کرد", stall: true);
			}
			return;
		}
		_ = AutoReconnect(cut ? "مسیر خارج قطع بود" : "تونل داده رد نمی‌کرد");
	}

	/// <summary>
	/// 0.12.0-test stability rule (engine died or stalled): EngineRecovery — TUN and routes down at once so normal internet works, the engine is
	/// restarted outside the tunnel, data must pass through its SOCKS, then the TUN comes back and data must pass through it; «connected» only
	/// then. Never a TUN without a working engine: any failure (or the RecoveryBudget cap, 3 per 5 min) leaves the TUN down and goes to a fresh
	/// race (auto-reconnect cap) or a clean disconnect. Teardown cancels a running recovery (recCts) and waits for it (recTask).
	/// 0.13.0 kill switch holder: with the kill switch on (KillSwitchPlan.Hold) the TUN is instead held blocking through
	/// the whole recovery and after a failure/cap (foreign closed, Iran direct by the sing-box rules); no open fresh race,
	/// a slow automatic retry (KillSwitchPlan.RetryAfterMs) under the held TUN, user disconnect/switch opens it.
	/// </summary>
	RecoveryBudget recBudget => health.Budget; // 0.13.0-test2: ONE cap for every automatic action (death, stall, fresh race), shared with LinkHealth
	CancellationTokenSource recCts; Task recTask = Task.CompletedTask;
	/// <summary>Kill-switch hold: earliest next automatic recovery retry after a failure/cap (healthClock elapsed).</summary>
	TimeSpan holdRetryAt;
	async Task RecoverEngine(string why, bool stall = false)
	{
		var t = tunnel; if (t == null || recovering) return;
		bool hold = KillSwitchPlan.Hold(Methods.KillSwitch, wantConnected);
		// hold retry cooldown (watchdog ticks only probe meanwhile); bypassed while the TUN is really down, so a dead
		// sing-box gets its blocker TUN back at once instead of waiting out the cooldown with foreign traffic open
		if (hold && t.TunHeld && healthClock.Elapsed < holdRetryAt) return;
		recovering = true; int gen = connGen;
		var a = t.Active; var log = new Progress<string>(Log);
		var cts = new CancellationTokenSource(); recCts = cts;
		if (stall) Log($"ترمیم ({why}، قطعی تأییدشده): اجرای دوبارهٔ موتور {a?.Name} در جای خودش؛ TUN بالا می‌ماند");
		else if (hold)
		{
			Log($"ترمیم ({why}): kill switch TUN را نگه می‌دارد (ترافیک خارجی بسته، ایران مستقیم)، اجرای دوبارهٔ موتور {a?.Name} در جایش، آزمون SOCKS و آزمون داده از داخل TUN");
			SetState(State.Reconnecting, $"{a?.Name} • موتور از کار افتاد؛ kill switch ترافیک خارجی را بسته نگه داشته، اجرای دوبارهٔ موتور…");
		}
		else
		{
			Log($"ترمیم ({why}): TUN پایین، اجرای دوبارهٔ موتور {a?.Name} بیرون از تونل، آزمون SOCKS، بعد TUN و آزمون داده از داخل آن");
			SetState(State.Reconnecting, $"{a?.Name} • موتور از کار افتاد؛ اینترنت عادی برقرار است، اجرای دوبارهٔ موتور…");
		}
		var rec = new EngineRecovery
		{
			StopTun = () => t.StopTunForRecovery(log),
			RestartEngine = (n, c) => Task.Run(() => { if (!t.RestartEngineOutside(log, n)) throw new InvalidOperationException("no active method"); }, c),
			VerifySocks = c => t.EngineSocksPassesAsync(c),
			StartTun = c => Task.Run(() => t.StartTunForRecovery(log, c), c),
			VerifyTun = c => t.TunPassesAsync(c),
			Log = m => ((IProgress<string>)log).Report("ترمیم: " + m),
			SocksWaitMs = RecoveryTun.SocksWaitMsFor((int)Math.Max(15000, health.RestartGap * 1000), a != null && a.Outline),
			SocksProbeMs = Math.Max(EngineRecovery.SocksProbeMinMs, health.RttProbeTimeoutMs), // short per-probe cap; high-RTT engines (Psiphon) get their RTT-based one
			// E301 diagnosis: route abroad cut → no point waiting for the same engine; fresh race now. Under the hold there
			// is no open race to give up to, so the engine still gets its tries under the held TUN.
			GiveUp = () => !hold && routeVerdictGen == gen,
			TunUp = () => t.TunHeld, // kill switch holder: blocker TUN raised again if sing-box itself died
		};
		EngineRecovery.Outcome o;
		var job = rec.RunAsync(recBudget, healthClock.Elapsed, cts.Token, keepTun: stall, holdTun: hold); recTask = job;
		try { o = await job; }
		catch (OperationCanceledException) { if (gen == connGen) recovering = false; return; } // teardown / disconnect took over
		catch (Exception ex) { Log("ترمیم: " + ex.GetType().Name + ": " + ex.Message); o = EngineRecovery.Outcome.EngineDown; }
		finally { if (recCts == cts) recCts = null; cts.Dispose(); }
		if (gen != connGen || tunnel != t) return;
		recovering = false;
		if (o == EngineRecovery.Outcome.Recovered)
		{
			holdRetryAt = TimeSpan.Zero; holdFailures = 0;
			health.Begin(false, healthClock.Elapsed, a != null && a.Psiphon ? a.Took.TotalSeconds : 0); tunReadyAt = healthClock.Elapsed; tunReadyGen = connGen; // TUN re-raised by recovery: same grace
			deadProbes = 0; dropNoted = false;
			Log($"ترمیم کامل ✓: موتور {a?.Name} از داخل SOCKS و سپس از داخل TUN داده رد کرد → متصل");
			SetState(State.On, $"{a?.Name} • ترمیم شد"); method.Text = a?.Title ?? method.Text; _ = RefreshExit(gen);
			return;
		}
		string what = routeVerdictGen == gen && o == EngineRecovery.Outcome.EngineDown ? "مسیر خارج قطع است (عیب‌یابی E301)"
			: o == EngineRecovery.Outcome.CapReached ? $"سقف ترمیم ({RecoveryBudget.Max} بار در {RecoveryBudget.WindowSec / 60:0} دقیقه) پر است"
			: o == EngineRecovery.Outcome.EngineDown ? "موتور داده رد نکرد" : "TUN بعد از ترمیم داده رد نکرد";
		// 0.13.0-tunfix (CI 52520540992: the fresh race after a failed in-TUN check picked the same wg again, 25 s more): a method whose TUN
		// carried no data after its repair sits out this network's races (when there are alternatives), so the fresh race starts on another path
		if (o == EngineRecovery.Outcome.TunDown) Tunnel.DemoteAfterDataFail(a, Tunnel.LastRaceSize > 1, NetWatch.UplinkId, log);
		// 0.13.0 kill switch holder: failure/cap under the hold = stay fail-closed under the held TUN (foreign closed,
		// Iran direct), slow automatic retry; never an open fresh race and never a silent disconnect. Only a TUN that
		// really could not be raised (rec.TunDown) falls through to the old race/disconnect path below.
		if (KillSwitchPlan.After(hold, !rec.TunDown) == KillSwitchPlan.AfterFailure.HoldAndRetry)
		{
			holdFailures++;
			// stage 1 failed (or credentials expired): stage 2 fresh race under the blocker TUN — never loop the same engine for ever
			if (EscalationPlan.Next(holdFailures, a?.CredsExpired ?? false) == EscalationPlan.Stage.FreshRace && wantConnected)
			{
				Log($"ترمیم مرحلهٔ ۱ نشد ({what})؛ kill switch مرحلهٔ ۲: مسابقهٔ تازه زیر TUN نگه‌داشته‌شده (ترافیک خارجی بسته، ایران مستقیم)");
				SetState(State.OnNoData, $"{a?.Name} • kill switch: تونل نگه داشته شده، مسابقهٔ تازه…");
				_ = AutoReconnect("ترمیم موتور نشد", underBlocker: true);
				return;
			}
			holdRetryAt = healthClock.Elapsed + TimeSpan.FromMilliseconds(KillSwitchPlan.RetryAfterMs);
			Log($"ترمیم نشد ({what})؛ kill switch: TUN بالا و مسدود می‌ماند (ترافیک خارجی بسته، ایران مستقیم) — تلاش خودکار بعدی تا {KillSwitchPlan.RetryAfterMs / 1000} ثانیه دیگر؛ برای باز شدن اینترنت «قطع» را بزنید");
			SetState(State.OnNoData, $"{a?.Name} • kill switch: تونل نگه داشته شده، داده رد نمی‌کند");
			if (watch.Enabled) { watch.Stop(); watch.Interval = LinkHealth.BadIntervalMs; watch.Start(); }
			return;
		}
		// 0.13.0-test2: a stall over the shared cap touched nothing (TUN still up): keep watching, «connected, no data» — never a teardown
		if (stall && o == EngineRecovery.Outcome.CapReached && !rec.TunDown)
		{
			Log($"سقف کارهای خودکار ({RecoveryBudget.Max} بار در {RecoveryBudget.WindowSec / 60:0} دقیقه) پر است → تونل دست نمی‌خورد و پایش ادامه دارد");
			return;
		}
		// TUN is down here (kill switch off, or the blocker TUN could not be raised at all)
		watch.Stop(); // no watchdog tick between here and the teardown of the fresh race / disconnect (would see «sing-box gone» and act twice)
		if (wantConnected && health.TakeAutoReconnect(healthClock.Elapsed))
		{
			Log($"ترمیم نشد ({what})؛ TUN پایین است (اینترنت عادی) → مسابقهٔ تازه");
			TelClient.Report(Err.WatchdogReconnect, "recovery " + o);
			_ = AutoReconnect("ترمیم موتور نشد");
		}
		else await ConnectionDropped(Err.EngineDied, $"{a?.Name}: {what}");
	}

	/// <summary>
	/// 0.11.6: اتصال دوبارهٔ خودکار (تونل بی‌داده یا sing-box بسته شد): مسابقهٔ تازه داخل جریان تکی؛ اگر وصل نشد (شبکهٔ ضعیف)،
	/// تلاش دوباره با فاصلهٔ کوتاه (۲، ۴، ۸، ۱۰ ثانیه) تا ۶ بار، مگر کاربر لغو/قطع کند.
	/// </summary>
	async Task AutoReconnect(string why, bool underBlocker = false)
	{
		await Exclusive(async ct =>
		{
			await TeardownAsync(quiet: true, keepState: true, keepBlocker: underBlocker);
			// 0.11.6 fix (مورد ۵): DNS مستقیم پیش از مسابقه برگشته باشد؛ زیر TUN مسدودکننده DNS عمداً بسته است، این صبر نیست
			if (!underBlocker && !await TunTeardown.WaitReadyAsync(NetFix.Ready, TunTeardown.ReadyBeforeRaceMs, TunTeardown.ReadyGapMs, ct))
				Log(Err.Note(Err.NetNotReady, "DNS سیستم بعد از قطع هنوز جواب نمی‌دهد؛ مسابقه به هر حال شروع می‌شود"));
			// field1 stability: never give up while the user wants the connection (was: 6 attempts then terminal
			// disconnect — the 10-40 min death needed a manual reconnect). Backoff caps at 60 s, for ever.
			for (int attempt = 0; EscalationPlan.KeepTrying(wantConnected, ct.IsCancellationRequested); attempt++)
			{
				ct.ThrowIfCancellationRequested();
				if (attempt > 0)
				{
					int d = EscalationPlan.BackoffMs(attempt - 1);
					SetState(underBlocker ? State.OnNoData : State.Reconnecting, $"وصل نشد؛ تلاش دوباره تا {d / 1000} ثانیه دیگر ({why})");
					await Task.Delay(d, ct);
				}
				await WaitForNetworkAsync(ct, force: false);
				if (await ConnectOnce(true, ct, underBlocker: underBlocker)) return;
				if (underBlocker && !Tunnel.BlockerHeld) { Log("kill switch: TUN مسدودکننده دیگر بالا نیست؛ مسابقهٔ عادی ادامه دارد"); underBlocker = false; }
			}
		});
	}

	/// <summary>0.11.6: بعد از برگشت داده، خروجی (IP/کشور) دوباره خوانده می‌شود (اتصالی که بی‌داده شروع شد خروجی نداشت).</summary>
	async Task RefreshExit(int gen)
	{
		try
		{
			var t = await Trace.DirectAsync(5000, TunProbe.WatchTargets[0]);
			if (t == null || gen != connGen || tunnel == null) return;
			stExit.Flag?.Dispose(); stExit.Flag = Theme.Flag(t.Loc); stExit.FlagCode = t.Loc;
			stExit.Value = string.IsNullOrEmpty(t.Loc) ? "—" : Theme.CountryName(t.Loc); stExit.Title = t.Ip ?? "خروجی"; stExit.Invalidate();
		}
		catch { }
	}

	void UiPost(Action a) { if (IsDisposed || !IsHandleCreated) return; try { BeginInvoke(a); } catch { } }

	/// <summary>موتور یا sing-box بسته شد: تونل تمیز بسته می‌شود و «قطع» نشان داده می‌شود؛ بدون اتصال دوبارهٔ خودکار.</summary>
	async Task ConnectionDropped(string code, string detail)
	{
		watch.Stop(); clock.Stop();
		string msg = Err.Note(code, detail);
		// field1 stability: budget spent is not a terminal disconnect while the user wants the connection —
		// escalate to a fresh race with backoff (under the blocker TUN when the kill switch holds one)
		if (wantConnected)
		{
			bool underBlocker = KillSwitchPlan.Hold(Methods.KillSwitch, wantConnected) && tunnel != null && tunnel.TunHeld;
			Log(msg + " → اتصال دوبارهٔ خودکار با فاصلهٔ پلکانی (تا وقتی خودتان قطع نکنید ادامه دارد)");
			await AutoReconnect(msg, underBlocker);
			return;
		}
		Log(msg + " → اتصال قطع شد؛ برای اتصال دوباره «اتصال» را بزنید");
		await Exclusive(ct => TeardownAsync(quiet: false));
		ShowError(msg.Length > 70 ? msg.Substring(0, 70) + "…" : msg);
	}

	// ─────────────── شبکهٔ فیزیکی (v0.10.6) ───────────────
	// فقط گزارش در لاگ؛ قطع یا عوض شدن Wi-Fi/کابل دیگر تونل را خودکار نمی‌بندد و دوباره وصل نمی‌کند.
	void OnNetChanged(bool up, string id)
	{
		if (IsDisposed || !IsHandleCreated) return;
		try { BeginInvoke(new Action(() => NetChangedUi(up))); } catch { }
	}

	void NetChangedUi(bool up)
	{
		if (IsDisposed || tunnel == null) return;
		// 0.11.6: تغییر شبکه → آزمون عبور داده بی‌درنگ (برگشت شبکه و تونل بی‌داده = اجرای دوبارهٔ موتور در LinkHealth)
		if (up) health.NetReturned(); else health.NetChanged(false);
		if (watch.Enabled) { watch.Stop(); watch.Interval = up ? 1500 : 500; watch.Start(); }
		if (!up) Log(Err.Note(Err.NetLost, tunnel.Active?.Name != null ? $"روش {tunnel.Active.Name}" : null) + " — تونل می‌ماند؛ با برگشت شبکه اگر داده رد نشد، موتور خودکار دوباره اجرا می‌شود");
		else Log("شبکه وصل شد" + (NetWatch.UplinkName != null ? $" ({NetWatch.UplinkName})" : ""));
	}

	/// <summary>سهمیهٔ فایرفاکس بعد از اتصال و بعد از قطع تازه می‌شود تا مصرف نشست (مثلاً Ghostunnel از داخل فینیکس) در عدد نشان‌داده‌شده بیاید؛ دکمهٔ سهمیه همیشه همهٔ حساب‌ها را می‌خواند.</summary>
	async Task RefreshFenixQuotaAsync()
	{
		if (fxQuotaBusy || !FenixNet.SignedIn) { UpdateRegion(); return; }
		fxQuotaBusy = true;
		try { await FenixNet.RefreshQuotaAsync(new Progress<string>(Log), System.Threading.CancellationToken.None); }
		finally { fxQuotaBusy = false; UpdateRegion(); }
	}

	/// <summary>قطع کامل تونل فعلی (اگر هست) و پاک‌سازی؛ فقط از داخل جریان تکی صدا زده می‌شود.</summary>
	async Task TeardownAsync(bool quiet, bool repair = true, bool keepState = false, bool keepBlocker = false)
	{
		watch.Stop(); clock.Stop(); deadProbes = 0; dropNoted = false; connGen++; probing = false; routeVerdictGen = -1;
		// 0.12.0-test: a running engine recovery is cancelled and finishes before the tunnel is torn down (no TUN started behind the teardown)
		// P0: recovering stays true through the wait — clearing it first let a watchdog tick start a second
		// recovery / act on the tunnel while this teardown was still waiting for the first one
		{ var rc = recCts; recCts = null; try { rc?.Cancel(); } catch { } var rt = recTask; if (!rt.IsCompleted) try { await Task.WhenAny(rt, Task.Delay(15000)); } catch { } }
		recovering = false; // after the wait, never before it
		var t = tunnel; tunnel = null; Latency.Reset(); pinging = false;
		if (t != null)
		{
			// 0.11.7: E310 — the connection ends while the user still wants it and no error code explains it
			long up = session.ConnectedFor(TelNow);
			if (session.Ended(wantConnected, TelNow) is string sd) TelClient.Report(sd, quiet ? "auto" : "teardown", up >= 0 ? up * 1000 : -1);
		}
		if (t == null) { if (!quiet) SetState(State.Off, "قطع شد"); return; }
		busy = true; stopping = true;
		if (!keepState) SetState(State.Stopping, "بستن تونل و پاک‌سازی شبکه…");
		else ResetStats();
		bool r = repair && NetWatch.Evaluate();
		try { await Task.Run(() => t.Teardown(new Progress<string>(Log), r, keepBlocker)); }
		finally { busy = false; stopping = false; } // batch 3 (owner, Android d368676): methods / chips / menus are never locked, not even while disconnecting
		method.Text = "";
		if (!quiet) { SetState(State.Off, "قطع شد"); Log("قطع شد"); _ = RefreshFenixQuotaAsync(); } // مصرف همین نشست در سهمیهٔ فایرفاکس بیاید
	}

	void UpdateRegion()
	{
		region.Visible = (Mode)mode.SelectedIndex == Mode.Psiphon;
		bool ol = methodNote != null && RahMode;
		if (optBranch != null)
		{
			if (ol && !optLoading) LoadOpts();
			optShown = ol;
			foreach (var c in new Control[] { optBranchLbl, optBranch, optBranchDesc, optStratLbl, optStrat, optStratDesc }) c.Visible = ol;
		}
		if (ol)
		{
			string br = Methods.DirectBranch;
			// 0.11.6 exit-prefs: توضیح حالت مستقیم بر اساس راه خروج انتخاب‌شده (با سرور هرگز «مستقیم» نامیده نمی‌شود)
			methodNote.Text = br == "direct" ? "اتصال مستقیم واقعی: فقط اینترنت خود شما با شکستن فیلتر؛ بی‌هیچ سروری."
				: br == "race" ? "خودکار: مستقیم بی‌سرور، Psiphon و" + (Tunnel.HasIPv6() ? " NAT64" : " (با IPv6) NAT64") + " با هم سنجیده می‌شوند؛ خروجی خارجی ترجیح دارد."
				: br == "psiphon" ? "خروج از سرورهای Psiphon؛ این راه مستقیم نیست. کشور خروج را پایین‌تر انتخاب کنید."
				: br == "nat64" && !Tunnel.HasIPv6() ? "⚠ اینترنت شما IPv6 ندارد؛ «NAT64» اجرا نمی‌شود. «خودکار» یا راه دیگری را انتخاب کنید."
				: br == "nat64" ? "خروج از دروازهٔ عمومی NAT64؛ این راه مستقیم نیست."
				: br == Methods.FreeRoute ? "خروج از کانفیگ رایگان از داخل ByeDPI؛ این راه مستقیم نیست."
				: "خروج از Ghostunnel از داخل ByeDPI؛ این راه مستقیم نیست.";
		}
		// v0.12.0: «ترکیبی» گزینهٔ اضافه ندارد؛ فقط توضیح یک‌خطی زیر تراشه‌ها
		bool hy = methodNote != null && (Mode)mode.SelectedIndex == Mode.Hybrid;
		if (hy) { methodNote.Text = HybridNote; optTip.SetToolTip(methodNote, "حالت ترکیبی: سایت‌ها و سرویس‌های گوگل فقط از مسیر گوگل (اتصال مستقیم و بی‌سرور به IPهای تمیز لبهٔ گوگل با شکستن TLS) می‌روند. برای بقیه، هر اتصال تازه هم‌زمان از مستقیم (ByeDPI، بی‌سرور) و WARP شروع می‌شود و راهی که زودتر واقعاً جواب داد برای آن سرویس تا پایان همین اتصال به خاطر سپرده می‌شود."); }
		if (methodNote != null) { methodNote.Visible = ol || hy; noteShown = ol || hy; }
		LoadRoutes();
		Layout2();
		RefreshGate();
	}

	/// <summary>Batch 1 (Android parity): why the chosen method may not connect yet (ConnectGate: Fenix / Ghostunnel sign-in, Tor bridges); null = allowed.</summary>
	string Gate() => ConnectGate.For((Mode)Math.Max(0, mode.SelectedIndex), FenixNet.SignedIn, GhostNet.SignedIn, Methods.TorTransport, Methods.TorBridges, (WgConfig.Source.For((Mode)Math.Max(0, mode.SelectedIndex)) is WgConfig.Source gs ? WgStore.Count(gs) + WgStore.OvpnCount(gs) : 0), VeilNet.HasSubscription);
	/// <summary>Batch 3: the connect gate is closed while idle — only the sun / power button is drawn grey (ModeSettings.SunLocked).</summary>
	bool sunLocked;
	/// <summary>Batch 1: while idle, the gate reason shows under the sun / power button; it goes away once the sign-in / bridge is there (never hides another error).</summary>
	void RefreshGate()
	{
		if (errLine == null || info == null || mode == null) return;
		string g = shownState == State.Off && tunnel == null && !busy ? Gate() : null;
		bool showingGate = errLine.Visible && ConnectGate.IsGateText(errLine.Text);
		if (g != null && (!errLine.Visible || showingGate)) ShowError(g);
		else if (g == null && showingGate) ShowError(null);
		// batch 3 (owner): a closed gate greys ONLY the sun / power button (reason under it); methods, chips and menus are never greyed by it
		sunLocked = ModeSettings.SunLocked(g, shownState == State.Off && tunnel == null && !busy);
		if (power != null && power.Locked != sunLocked) { power.Locked = sunLocked; power.Invalidate(); }
		SyncOrbit();
	}

	/// <summary>v0.11.1: کلیدهای راه خروج دستی هر حالت (همان کلیدهای اندروید): ردیف مسیر و کشور Psiphon آن.</summary>
	static (string Route, string Region)[] RouteSlots(Mode m) => m switch
	{
		Mode.WireGuard => new[] { ("wg.route", "wg.region") },
		Mode.Masque => new[] { ("masque.route", "masque.region") },
		Mode.Hybrid => new[] { ("hybrid.warp", "hybrid.warpRegion"), ("hybrid.direct", "hybrid.directRegion") },
		_ => new (string, string)[0],
	};
	/// <summary>کلید کشور Psiphon برای «راه خروج» اتصال مستقیم (null در حالت‌های دیگر).</summary>
	static string BranchRegionKey(Mode m) => m == Mode.Direct ? "direct.region" : null;

	void SelRegion(ComboBox c, string code) { int i = code == null ? 0 : Array.FindIndex(Regions, x => x.Code == code); c.SelectedIndex = Math.Max(0, i); }

	/// <summary>ردیف‌های مسیر و کشور را با حالت و تنظیمات فعلی پر می‌کند و نمایش/پنهان می‌کند (بدون ذخیره).</summary>
	void LoadRoutes()
	{
		if (rt == null) return;
		bool was = optLoading; optLoading = true;
		try
		{
			var m = (Mode)Math.Max(0, mode.SelectedIndex);
			var slots = RouteSlots(m);
			for (int k = 0; k < 2; k++)
			{
				rtShown[k] = k < slots.Length;
				rgShown[k + 1] = false;
				if (rtShown[k])
				{
					var opts = k == 1 ? Methods.HybridDirectRoutes : Methods.WarpRoutes;
					var sel = Methods.Find(opts, Methods.Route(slots[k].Route));
					rt[k].SelectedItem = sel;
					rtDesc[k].Text = sel.Hint; optTip.SetToolTip(rtDesc[k], sel.Desc);
					rtLbl[k].Text = m == Mode.Hybrid && k == 0 ? "بخش WARP" : k == 1 ? "بخش مستقیم" : "مسیر WARP";
					rgShown[k + 1] = sel.Id == "psiphon";
					if (rgShown[k + 1]) SelRegion(rg[k + 1], Methods.Region(slots[k].Region));
				}
				rtLbl[k].Visible = rt[k].Visible = rtDesc[k].Visible = rtShown[k];
				rgLbl[k + 1].Visible = rg[k + 1].Visible = rgShown[k + 1];
			}
			string bk = BranchRegionKey(m);
			rgShown[0] = bk != null && Methods.DirectBranch == "psiphon";
			if (rgShown[0]) SelRegion(rg[0], Methods.Region(bk));
			rgLbl[0].Visible = rg[0].Visible = rgShown[0];
			// 0.12.0-free-configs: country row only in «کانفیگ رایگان»
			// 0.12.0-free-route: also when a manual exit of this mode is «کانفیگ رایگان» (its country is the same setting)
			bool freeExit = RouteSlots(m).Any(x => Methods.Route(x.Route) == Methods.FreeRoute)
				|| (m == Mode.Direct && Methods.DirectBranch == Methods.FreeRoute);
			// batch 3: sections from ModeSettings (own section + «کانفیگ رایگان» / Ghostunnel when an exit goes through them)
			var routeIds = RouteSlots(m).Select(x => Methods.Route(x.Route)).ToList();
			if (m == Mode.Direct) routeIds.Add(Methods.DirectBranch);
			var secs = ModeSettings.Sections(m, routeIds);
			freeShown = freeCombo != null && (m == Mode.Free || m == Mode.SmartAi || freeExit); freeCountryShown = freeShown && m != Mode.SmartAi;
			if (freeShown)
			{
				var fs = Methods.Find(FreeCountries, FreeConfig.Country(Methods.FreeCountry));
				freeCombo.SelectedItem = fs;
				freeDesc.Text = fs.Hint; optTip.SetToolTip(freeDesc, fs.Desc + " — منبع: github.com/" + FreeConfig.Repo + " (MIT)");
				var hub = Methods.HubSettings();
				void HubRow(ComboBox c, Label d, Opt[] opts, string id)
				{
					var o = Methods.Find(opts, id); c.SelectedItem = o; d.Text = o.Hint;
					optTip.SetToolTip(d, o.Desc + " — منبع: github.com/" + FreeConfig.Repo + " (MIT)");
				}
				HubRow(freeListCombo, freeListDesc, Methods.FreeLists, hub.List);
				HubRow(freeProtoCombo, freeProtoDesc, Methods.FreeProtocols, hub.Protocol);
				HubRow(freeFmtCombo, freeFmtDesc, Methods.FreeFormats, hub.Format);
				HubRow(freeMirrorCombo, freeMirrorDesc, Methods.FreeMirrors, hub.Mirror);
				HubRow(prioCombo, prioDesc, Methods.SmartAiPriorities, Methods.SmartAiPriority);
				if (m == Mode.SmartAi) freeListDesc.Text = Methods.SmartAiPriority == SmartAiPlan.PriorityNone
					? "در «کانفیگ رایگان هوشمند» بدون مزیت هوش مصنوعی فهرست‌ها سهم برابر دارند؛ این انتخاب نادیده گرفته می‌شود"
					: "در «کانفیگ رایگان هوشمند» فهرست همیشه meta و google اول است؛ این انتخاب نادیده گرفته می‌شود";
			}
			if (freeCombo != null) { freeLbl.Visible = freeCombo.Visible = freeDesc.Visible = freeListLbl.Visible = freeListCombo.Visible = freeListDesc.Visible = freeCountryShown;
				freeProtoLbl.Visible = freeProtoCombo.Visible = freeProtoDesc.Visible = freeFmtLbl.Visible = freeFmtCombo.Visible = freeFmtDesc.Visible
				= freeMirrorLbl.Visible = freeMirrorCombo.Visible = freeMirrorDesc.Visible = freeShown;
				prioLbl.Visible = prioCombo.Visible = prioDesc.Visible = freeShown && !freeCountryShown; }
			// 0.13.0-tor / 0.13.0-fenix: their own rows only in their own mode
			torShown = torCombo != null && secs.Contains(ModeSettings.Tor);
			if (torShown)
			{
				var ts = Methods.Find(TorPlan.Transports, Methods.TorTransport);
				torCombo.SelectedItem = ts; torDesc.Text = ts.Hint; optTip.SetToolTip(torDesc, ts.Desc);
				if (torBridges.Text != (Methods.TorBridges ?? "")) torBridges.Text = Methods.TorBridges ?? "";
			}
			torBrShown = torShown && (Methods.TorTransport == "manual" || Methods.TorTransport == "webtunnel");
			torExitShown = torShown;
			if (torShown && torExitCombo != null) { var te = Methods.Find(TorPlan.ExitCountries, Methods.TorExit); torExitCombo.SelectedItem = te; torExitDesc.Text = te.Hint; optTip.SetToolTip(torExitDesc, te.Desc); }
			if (torCombo != null) { torLbl.Visible = torCombo.Visible = torDesc.Visible = torShown; torBrLbl.Visible = torBridges.Visible = torBrShown; }
			if (torExitCombo != null) torExitLbl.Visible = torExitCombo.Visible = torExitDesc.Visible = torExitShown;
			vgShown = vgProtoCombo != null && secs.Contains(ModeSettings.VpnGate);
			if (vgShown) { var vc = Methods.Find(FreeCountries, Methods.VpnGateCountry); vgCountryCombo.SelectedItem = vc; vgCountryDesc.Text = vc.Hint;
				var vp = Methods.Find(VpnGatePlan.Protos, Methods.VpnGateProto); vgProtoCombo.SelectedItem = vp; vgProtoDesc.Text = VpnGatePlan.Warning; optTip.SetToolTip(vgProtoDesc, VpnGatePlan.Warning);
				var vs = Methods.Find(VpnGatePlan.Sorts, Methods.VpnGateSort); vgSortCombo.SelectedItem = vs; vgSortDesc.Text = vs.Hint; optTip.SetToolTip(vgSortDesc, vs.Desc); }
			if (vgProtoCombo != null) vgCountryLbl.Visible = vgCountryCombo.Visible = vgCountryDesc.Visible = vgProtoLbl.Visible = vgProtoCombo.Visible = vgProtoDesc.Visible = vgSortLbl.Visible = vgSortCombo.Visible = vgSortDesc.Visible = vgShown;
			fxShown = fxLogin != null && secs.Contains(ModeSettings.Fenix);
			if (fxShown)
			{
				var accts = FenixNet.AccountList; var active = accts.FirstOrDefault(a => a.Id == FenixNet.ActiveId);
				fxLogin.Text = accts.Count > 0 ? "افزودن حساب موزیلای تازه" : FenixPlan.SignInButton;
				fxDesc.Text = active != null ? active.Label + " — " + active.QuotaLine : "اول با یک روش خروجی خارجی وارد شوید";
				fxAcct.Items.Clear();
				foreach (var a in accts) fxAcct.Items.Add(a.Label + " — " + a.QuotaLine);
				if (accts.Count == 0) fxAcct.Items.Add("حسابی نیست");
				fxAcct.SelectedIndex = Math.Max(0, accts.FindIndex(a => a.Id == FenixNet.ActiveId));
				fxCountryDesc.Text = FenixPlan.NormalizeCountry(Methods.FenixCountry) switch
				{ FenixPlan.FastestPick => "تأخیر همهٔ کشورها هنگام اتصال اندازه‌گیری می‌شود", FenixPlan.MozillaPick => "اولین سرور فهرست خود موزیلا", var cc => "فقط خروجی " + cc };
				_ = LoadFenixCountriesAsync();
			}
			if (fxLogin != null) fxLbl.Visible = fxLogin.Visible = fxDesc.Visible = fxCountryLbl.Visible = fxCountry.Visible = fxCountryDesc.Visible = fxAcctLbl.Visible = fxAcct.Visible = fxBtnLbl.Visible = fxQuota.Visible = fxRemove.Visible = fxShown;
			ghShown = ghLogin != null && secs.Contains(ModeSettings.Ghost);
			if (ghShown)
			{
				bool inn = GhostNet.SignedIn; ghLogin.Text = inn ? "خروج از حساب Ghostunnel" : GhostPlan.SignInButton;
				ghDesc.Text = inn ? "وارد شده‌اید" + (GhostNet.LastQuota != null ? " — " + GhostNet.LastQuota : "") + "؛ «اتصال» را بزنید (واسط خودکار وصل می‌شود)" : "اول RahVPN یا VPN خارجی را وصل کنید، بعد وارد شوید";
				var copt = Methods.Find(GhostPlan.CountryOptions(GhostNet.KnownCountries()), Methods.GhostCountry);
				ghCountry.SelectedItem = copt; ghCountryDesc.Text = copt.Hint; optTip.SetToolTip(ghCountryDesc, copt.Desc);
				var topt = Methods.Find(GhostPlan.TransportOptions, Methods.GhostTransport);
				ghTransport.SelectedItem = topt; ghTransportDesc.Text = topt.Hint; optTip.SetToolTip(ghTransportDesc, topt.Desc);
				_ = LoadGhostCountriesAsync();
			}
			if (ghLogin != null) ghLbl.Visible = ghLogin.Visible = ghDesc.Visible = ghCountryLbl.Visible = ghCountry.Visible = ghCountryDesc.Visible = ghTransportLbl.Visible = ghTransport.Visible = ghTransportDesc.Visible = ghQuotaLbl.Visible = ghQuota.Visible = ghShown;
			// batch 2: Windscribe / Proton rows only in their own mode (Android ModeUiPlan.sectionFor)
			var ws = WgConfig.Source.For(m);
			wgShown = wgSite != null && ws != null && secs.Contains(ModeSettings.Wg);
			if (wgShown)
			{
				var cfgs = WgStore.Configs(ws);
				var opts = WgConfig.CountryOptions(cfgs.Select(x => x.Country), WgStore.Country(ws), Theme.CountryName);
				wgCountry.Items.Clear(); wgCountry.Items.AddRange(opts);
				var co = Methods.Find(opts, WgStore.Country(ws)); wgCountry.SelectedItem = co; wgCountryDesc.Text = co.Hint; optTip.SetToolTip(wgCountryDesc, co.Desc);
				wgSiteLbl.Text = ws == WgConfig.Source.Windscribe ? "حساب پولی" : "حساب"; wgSite.Text = WgConfig.SiteButton(ws); wgSiteDesc.Text = ws.FreeNote; optTip.SetToolTip(wgSiteDesc, WgConfig.SiteSteps(ws));
				wgImpDesc.Text = WgConfig.ImportSummary(cfgs.Count, cfgs.Select(x => x.Country)) + (WgStore.OvpnCount(ws) > 0 ? " + " + WgStore.OvpnCount(ws) + " کانفیگ OpenVPN" : ""); wgImpDesc.ForeColor = cfgs.Count == 0 ? Theme.Amber : Theme.Dim;
				wgClear.Text = "حذف همهٔ کانفیگ‌های " + ws.Title; wgClear.Enabled = cfgs.Count > 0 && !busy;
				wgFreeShown = ws != null;
				if (wgFreeShown && ws == WgConfig.Source.Proton)
				{
					bool pIn = ProtonNet.SignedIn;
					wgFreeLbl.Text = "حساب Proton";
					wgFree.Text = pIn ? "حساب من: " + ProtonNet.Username + " — تازه‌کردن / خروج" : ProtonPlan.LoginButton;
					wgFreeDesc.Text = pIn ? "وارد شده‌اید؛ «اتصال» را بزنید" : ProtonPlan.LoginDesc;
					optTip.SetToolTip(wgFreeDesc, ProtonPlan.LoginDesc);
					wgSignup.Text = ProtonPlan.SignupButton; wgSignupDesc.Text = ProtonPlan.SignupDesc; optTip.SetToolTip(wgSignupDesc, ProtonPlan.SignupDesc); wgSignupShown = !pIn;
				}
				else if (wgFreeShown && ws == WgConfig.Source.TunnelBear)
				{
					bool tbIn = TunnelBearNet.SignedIn;
					wgFreeLbl.Text = "حساب TunnelBear";
					wgFree.Text = tbIn ? "حساب من: " + TunnelBearNet.Email + " — خروج" : TunnelBearPlan.LoginButton;
					wgFreeDesc.Text = tbIn ? "وارد شده‌اید؛ «اتصال» را بزنید. " + TunnelBearPlan.IranNote : TunnelBearPlan.Desc;
					optTip.SetToolTip(wgFreeDesc, TunnelBearPlan.Desc);
					wgSignup.Text = TunnelBearPlan.SignupButton; wgSignupDesc.Text = "ساخت حساب در صفحهٔ رسمی TunnelBear؛ تأیید ایمیل لازم است"; wgSignupShown = !tbIn;
				}
				else if (wgFreeShown)
				{
					bool wsIn = WindscribeNet.SignedIn;
					wgFreeLbl.Text = "حساب رایگان";
					wgFree.Text = wsIn ? "حساب من: " + WindscribeNet.Username + " — تازه‌کردن / خروج" : WindscribePlan.LoginButton;
					wgFreeDesc.Text = wsIn ? "وارد شده‌اید" + (WindscribeNet.StatusLine != null ? " — " + WindscribeNet.StatusLine : "") + "؛ «اتصال» را بزنید" : WgConfig.WindscribeFree.Desc;
					optTip.SetToolTip(wgFreeDesc, WgConfig.WindscribeFree.Desc);
					wgSignup.Text = WgConfig.WindscribeFree.SignupButton; wgSignupDesc.Text = WgConfig.WindscribeFree.SignupDesc; optTip.SetToolTip(wgSignupDesc, WgConfig.WindscribeFree.SignupDesc); wgSignupShown = !wsIn;
				}
			}
			if (wgSite != null) { wgCountryLbl.Visible = wgCountry.Visible = wgCountryDesc.Visible = wgSiteLbl.Visible = wgSite.Visible = wgSiteDesc.Visible = wgImpLbl.Visible = wgImpDesc.Visible = wgClear.Visible = wgShown; wgFreeLbl.Visible = wgFree.Visible = wgFreeDesc.Visible = wgShown && wgFreeShown; wgSignupLbl.Visible = wgSignup.Visible = wgSignupDesc.Visible = wgShown && wgFreeShown && wgSignupShown; }
			// Veilora rows only in its own mode
			vlShown = vlSite != null && secs.Contains(ModeSettings.Veil);
			if (vlShown)
			{
				var vopts = VeilPlan.PickOptions(VeilNet.KnownServers(), Methods.VeilPick);
				vlPick.Items.Clear(); vlPick.Items.AddRange(vopts);
				var vo = Methods.Find(vopts, Methods.VeilPick); vlPick.SelectedItem = vo; vlPickDesc.Text = vo.Hint; optTip.SetToolTip(vlPickDesc, vo.Desc);
				vlCdn.Text = Methods.VeilCdn ? "حالت CDN: روشن" : "حالت CDN: خاموش";
				vlCdnDesc.Text = Methods.VeilCdn ? "سرورهای CDN اول می‌آیند؛ بقیه پشتیبان گرم" : "سرورهای مستقیم (غیر CDN) اول می‌آیند";
				bool has = VeilNet.HasSubscription;
				vlSiteDesc.Text = has ? "لینک اشتراک گرفته شده است" + (VeilNet.LastQuota != null ? " — " + VeilNet.LastQuota : "") + "؛ «اتصال» را بزنید" : "با حساب خودتان وارد شوید؛ لینک اشتراک خودش گرفته می‌شود";
				optTip.SetToolTip(vlSiteDesc, VeilPlan.SiteSteps);
				vlImpDesc.Text = has ? "لینک اشتراک رمزگذاری‌شده روی همین کامپیوتر است" : "هنوز لینک اشتراکی گرفته نشده است";
				vlImpDesc.ForeColor = has ? Theme.Dim : Theme.Amber;
				vlClear.Enabled = has && !busy;
			}
			if (vlSite != null) vlPickLbl.Visible = vlPick.Visible = vlPickDesc.Visible = vlCdnLbl.Visible = vlCdn.Visible = vlCdnDesc.Visible = vlSiteLbl.Visible = vlSite.Visible = vlSiteDesc.Visible = vlQuotaLbl.Visible = vlQuota.Visible = vlImpLbl.Visible = vlImpDesc.Visible = vlClear.Visible = vlShown;
		}
		finally { optLoading = was; }
	}

	/// <summary>0.13.0-tor: «پل Tor» changed (methods.txt tor.transport; from the next connection).</summary>
	void TorChanged()
	{
		if (optLoading || loading || torCombo == null) return;
		Methods.TorTransport = (torCombo.SelectedItem as Opt)?.Id ?? "snowflake";
		Methods.Save();
		Log("Tor: پل " + Methods.Find(TorPlan.Transports, Methods.TorTransport).Title + " (از اتصال بعدی)");
		UpdateRegion();
	}

	void VpnGateChanged()
	{
		if (optLoading || loading || vgProtoCombo == null) return;
		Methods.VpnGateCountry = (vgCountryCombo.SelectedItem as Opt)?.Id ?? "";
		Methods.VpnGateProto = (vgProtoCombo.SelectedItem as Opt)?.Id ?? "";
		Methods.VpnGateSort = (vgSortCombo.SelectedItem as Opt)?.Id ?? "speed";
		Methods.Save();
		Log("VPN Gate: " + Methods.Find(VpnGatePlan.Protos, Methods.VpnGateProto).Title + "، " + Methods.Find(VpnGatePlan.Sorts, Methods.VpnGateSort).Title + " (از اتصال بعدی)");
		UpdateRegion();
	}

	/// <summary>Tor exit country: saved + applied live (SETCONF+NEWNYM = new identity) when tor runs.</summary>
	async System.Threading.Tasks.Task TorExitChangedAsync()
	{
		if (optLoading || loading || torExitCombo == null) return;
		Methods.TorExit = TorPlan.NormalizeExit((torExitCombo.SelectedItem as Opt)?.Id);
		Methods.Save();
		bool live = await Candidate.TorLiveApplyAsync(Methods.TorExit);
		Log("Tor: کشور خروجی " + Methods.Find(TorPlan.ExitCountries, Methods.TorExit).Title +
			(live ? " — همین حالا اعمال شد و هویت تازه گرفته شد" : " (از اتصال بعدی)"));
		UpdateRegion();
	}

	/// <summary>0.13.0-tor: manual bridges edited (methods.txt tor.bridges, base64).</summary>
	void TorBridgesChanged()
	{
		if (optLoading || loading || torBridges == null) return;
		if (torBridges.Text == (Methods.TorBridges ?? "")) return;
		Methods.TorBridges = torBridges.Text; Methods.Save();
		int n = TorPlan.ParseBridges(Methods.TorBridges).Count;
		Log($"Tor: {n} پل دستی معتبر ذخیره شد");
		torDesc.Text = n > 0 ? $"{n} پل معتبر" : $"[{Err.TorNoBridge}] هیچ پل معتبری وارد نشده";
	}

	async System.Threading.Tasks.Task LoadFenixCountriesAsync()
	{
		// full Mozilla country list, refreshed when the section is shown again after FenixCountriesFreshMin
		// (was: one-shot per run — a list fetched while filtered stayed truncated/empty until restart)
		if (fxCountriesLoaded && (DateTime.Now - fxCountriesAt).TotalMinutes < FenixPlan.CountriesFreshMin) return;
		if (fxCountriesLoading) return; fxCountriesLoading = true;
		try
		{
			var servers = await FenixNet.ServersAsync(System.Threading.CancellationToken.None);
			var cur = FenixPlan.NormalizeCountry(Methods.FenixCountry);
			var countries = FenixPlan.Countries(servers);
			// axis2: rebuilding the combo is not a user pick — FenixCountryChanged must not fire
			// (it persisted "fastest" when the saved country was absent from the fetched list),
			// and a saved country absent from the list stays selectable (Android parity).
			bool wasFx = optLoading; optLoading = true;
			try
			{
				fxCountry.Items.Clear();
				fxCountry.Items.Add(FenixPlan.CountryTitle(FenixPlan.MozillaPick));
				fxCountry.Items.Add(FenixPlan.CountryTitle(FenixPlan.FastestPick));
				foreach (var c in countries) fxCountry.Items.Add(FenixPlan.CountryTitle(c.Cc, c.Name));
				if (cur.Length == 2 && countries.All(c => c.Cc != cur)) fxCountry.Items.Add(FenixPlan.CountryTitle(cur));
				int ci = countries.FindIndex(c => c.Cc == cur);
				fxCountry.SelectedIndex = cur == FenixPlan.MozillaPick ? 0 : cur == FenixPlan.FastestPick ? 1
					: ci >= 0 ? 2 + ci : fxCountry.Items.Count - 1;
			}
			finally { optLoading = wasFx; }
			if (servers.Count == 0) return;
			fxCountriesLoaded = true; fxCountriesAt = DateTime.Now;
			Log($"VPN فایرفاکس: فهرست کامل کشورها ({countries.Count} کشور) تازه شد");
		}
		catch { }
		finally { fxCountriesLoading = false; }
	}
	bool fxCountriesLoading;
	void FenixCountryChanged()
	{
		if (optLoading || loading || fxCountry == null || fxCountry.SelectedIndex < 0) return;
		string t = fxCountry.SelectedItem?.ToString() ?? "";
		Methods.FenixCountry = fxCountry.SelectedIndex == 0 ? FenixPlan.MozillaPick
			: fxCountry.SelectedIndex == 1 ? FenixPlan.FastestPick
			: t.Length >= 3 && t.EndsWith(")") ? t.Substring(t.Length - 3, 2) : FenixPlan.MozillaPick;
		Methods.Save();
		Log("VPN فایرفاکس: کشور " + FenixPlan.CountryTitle(Methods.FenixCountry) + " (از اتصال بعدی)");
		UpdateRegion();
	}
	void FenixAccountChanged()
	{
		if (optLoading || loading || fxAcct == null) return;
		var accts = FenixNet.AccountList; int i = fxAcct.SelectedIndex;
		if (i < 0 || i >= accts.Count || accts[i].Id == FenixNet.ActiveId) return;
		if (FenixNet.SwitchAccount(accts[i].Id)) Log("VPN فایرفاکس: حساب فعال " + accts[i].Label + " — " + accts[i].QuotaLine);
		UpdateRegion();
	}

	/// <summary>
	/// 0.13.0-fenix: Mozilla sign-in. The owner's rule: warn first that sign-up / sign-in must be done over a VPN with a non-Iranian exit.
	/// </summary>
	async Task FenixSignInAsync()
	{
		var ok = MessageBox.Show(this, FenixPlan.SignInWarning, "VPN فایرفاکس — هشدار", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning,
			MessageBoxDefaultButton.Button2, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
		if (ok != DialogResult.OK) return;
		// 0.13.0-test4: sign-in in the user's own browser (Mozilla's page: password, sign-up or «Continue with Google»); the app never sees a password.
		// test3's in-app password dialog is gone: Mozilla's CDN answers 406 to every non-browser /account/login.
		fxLogin.Enabled = false; fxDesc.Text = "منتظر ورود در مرورگر…";
		try
		{
			var why = await FenixNet.SignInAsync((state, deadline, reopen) => Task.FromResult(FenixCodeForm.Wait(this, state, deadline, reopen)),
				new Progress<string>(Log), System.Threading.CancellationToken.None);
			Log(why == null ? "VPN فایرفاکس: ورود به حساب موزیلا انجام شد" : "VPN فایرفاکس: ورود ناموفق — " + why);
			if (why != null) fxDesc.Text = why;
		}
		finally { fxLogin.Enabled = true; UpdateRegion(); }
	}

	/// <summary>Batch 2: Windscribe / Proton of the chosen mode (null in any other mode).</summary>
	WgConfig.Source WgSrc => WgConfig.Source.For((Mode)Math.Max(0, mode.SelectedIndex));
	void WgCountryChanged()
	{
		if (optLoading || loading || wgCountry == null || WgSrc == null) return;
		WgStore.SetCountry(WgSrc, (wgCountry.SelectedItem as Opt)?.Id ?? "");
		Log(WgSrc.Title + ": کشور " + ((wgCountry.SelectedItem as Opt)?.Title ?? "خودکار") + " (از اتصال بعدی)");
		UpdateRegion();
	}
	/// <summary>Item 2: the provider's official site inside RahVPN (WebView2); the user signs in there, the generator's download is captured and the window closes by itself, ready to connect. No WebView2 → the user's browser (a download there cannot be captured; said plainly).</summary>
	async void WgOpenSite()
	{
		var s = WgSrc; if (s == null) return;
		if (s == WgConfig.Source.Windscribe)
		{
			// Free accounts must never be sent to the locked Pro generator (field 2026-12-31).
			using var f = new Form { Text = WgConfig.WindscribePlanTitle, RightToLeft = RightToLeft.Yes, RightToLeftLayout = true,
				FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
				ClientSize = new Size(560, 250), StartPosition = FormStartPosition.CenterParent };
			var text = new Label { Text = WgConfig.WindscribePlanText, Bounds = new Rectangle(20, 18, 520, 130), AutoSize = false };
			var free = new Button { Text = "حساب رایگان دارم — ورود", Bounds = new Rectangle(20, 180, 170, 42), DialogResult = DialogResult.Yes };
			var signup = new Button { Text = "حساب ندارم — ساخت حساب", Bounds = new Rectangle(198, 180, 170, 42), DialogResult = DialogResult.Retry };
			var paid = new Button { Text = "حساب پولی — گرفتن کانفیگ", Bounds = new Rectangle(376, 180, 170, 42), DialogResult = DialogResult.No };
			var cancel = new Button { Text = "لغو", Bounds = new Rectangle(20, 228, 526, 34), DialogResult = DialogResult.Cancel };
			f.ClientSize = new Size(560, 282);
			f.Controls.AddRange(new Control[] { text, free, signup, paid, cancel }); f.AcceptButton = free; f.CancelButton = cancel;
			var choice = WgConfig.WindscribePlanChoice(f.ShowDialog(this) switch
				{ DialogResult.Yes => "free", DialogResult.No => "paid", DialogResult.Retry => "signup", _ => "cancel" });
			if (choice == WgConfig.WindscribePlan.Cancel) { Log("Windscribe: انتخاب لغو شد"); return; }
			if (choice == WgConfig.WindscribePlan.Signup) { WgOpenSignup(); return; }
			if (choice == WgConfig.WindscribePlan.Free) { Log("Windscribe رایگان: صفحهٔ قفل‌شدهٔ حساب پولی باز نشد؛ ورود داخل راه"); await WindscribeLoginAsync(); return; }
			Log("Windscribe پولی: سازندهٔ کانفیگ سایت رسمی باز می‌شود");
		}
		Log(s.Title + ": سایت رسمی باز می‌شود — با حساب خودتان وارد شوید و در سازندهٔ کانفیگ WireGuard " + WgConfig.CreateDownloadHint + "؛ کانفیگ خودش گرفته می‌شود");
		if (!WgForms.TryOpenSite(this, s, (n, line) => { Log(line); UpdateRegion(); }, Log))
		{
			WgForms.OpenInBrowser(s);
			Log(s.Title + ": WebView2 در دسترس نیست؛ سایت رسمی در مرورگر شما باز شد ولی کانفیگ از آن‌جا خودکار گرفته نمی‌شود — WebView2 را نصب/فعال کنید");
		}
	}
	/// <summary>Batch 2: forget every stored config of this source (Android «حذف همهٔ کانفیگ‌های …», confirmed). Batch 3: any time, connected too (owner rule: menus never locked).</summary>
	void WgClear()
	{
		var s = WgSrc; if (s == null) return;
		int n = WgStore.Count(s); if (n == 0) return;
		if (MessageBox.Show(this, $"همهٔ کانفیگ‌های {s.Title} ({n} کانفیگ) حذف شوند؟", "حذف کانفیگ‌ها", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading) != DialogResult.Yes) return;
		WgStore.Clear(s); Log("کانفیگ‌های " + s.Title + " حذف شدند"); UpdateRegion();
	}

	/// <summary>«ساخت حساب»: Windscribe's own signup page inside RahVPN's official-site window (WgForms signup mode).
	/// The password is typed only on that page — RahVPN never sees, stores or logs it; captcha and the optional
	/// email confirmation are Windscribe's own steps. No WebView2 → the user's browser (said plainly).</summary>
	void WgOpenSignup()
	{
		var s = WgSrc; if (s == null) return;
		Log(s.Title + ": صفحهٔ ساخت حساب رایگان باز می‌شود؛ رمز را فقط در سایت " + s.Title + " می‌زنید و راه آن را نمی‌بیند. بعد از ساخت حساب برگردید و «ورود» را بزنید تا سرورها خودشان گرفته شوند");
		if (!WgForms.TryOpenSite(this, s, (n, line) => { Log(line); UpdateRegion(); }, Log, signup: true))
		{
			WgForms.OpenInBrowser(s, signup: true);
			Log(s.Title + ": WebView2 در دسترس نیست؛ صفحهٔ ساخت حساب در مرورگر شما باز شد؛ بعد از ساخت حساب به راه برگردید و وارد شوید");
		}
	}
	async System.Threading.Tasks.Task WgFreeAsync()
	{
		if (WgSrc == WgConfig.Source.Proton) await ProtonFreeAsync();
		else if (WgSrc == WgConfig.Source.TunnelBear) await TunnelBearFreeAsync();
		else await WindscribeFreeAsync();
	}
	async System.Threading.Tasks.Task TunnelBearFreeAsync()
	{
		if (TunnelBearNet.SignedIn)
		{
			var ok = MessageBox.Show(this, "حساب TunnelBear: " + TunnelBearNet.Email + "\n\n«بله» = خروج از حساب (سرورهای گرفته‌شده پاک می‌شوند)، «نه» = ماندن.",
				"حساب TunnelBear", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
				MessageBoxDefaultButton.Button2, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
			if (ok == DialogResult.Yes) { TunnelBearNet.SignOut(); Log("TunnelBear: از حساب خارج شدید"); UpdateRegion(); }
			return;
		}
		var (email, password) = TunnelBearForms.Ask(this);
		if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password)) return;
		wgFree.Enabled = false;
		try
		{
			var (done, msg) = await TunnelBearNet.LoginAndFetchAsync(email, password, new Progress<string>(Log), System.Threading.CancellationToken.None);
			Log(msg);
		}
		finally { wgFree.Enabled = true; UpdateRegion(); }
	}
	/// <summary>Proton row: signed out = in-app SRP login; signed in = refresh servers or sign out.</summary>
	async System.Threading.Tasks.Task ProtonFreeAsync()
	{
		if (WgSrc != WgConfig.Source.Proton) return;
		if (!ProtonNet.SignedIn) { await ProtonLoginAsync(); return; }
		var ok = MessageBox.Show(this,
			"حساب Proton: " + ProtonNet.Username + "\n\n«بله» = سرورها تازه شوند، «نه» = خروج از حساب (سرورهای گرفته‌شده می‌مانند)، «لغو» = هیچ‌کدام.",
			"حساب Proton", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question,
			MessageBoxDefaultButton.Button1, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
		if (ok == DialogResult.Yes)
		{
			wgFree.Enabled = false;
			try
			{
				var why = await ProtonNet.FetchAllAsync(new Progress<string>(Log), System.Threading.CancellationToken.None);
				Log(why == null ? "Proton: سرورها تازه شدند" : "Proton: تازه‌کردن نشد — " + why);
			}
			finally { wgFree.Enabled = true; UpdateRegion(); }
		}
		else if (ok == DialogResult.No)
		{
			ProtonNet.SignOutLocal();
			Log("Proton: از حساب خارج شدید؛ سرورهای گرفته‌شده می‌مانند");
			UpdateRegion();
		}
	}
	async System.Threading.Tasks.Task ProtonLoginAsync()
	{
		if (ProtonNet.SignedIn) { await ProtonFreeAsync(); return; }
		var (user, password, code2fa) = ProtonForms.Ask(this);
		if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(password)) return;
		wgFree.Enabled = false;
		try
		{
			var why = await ProtonNet.LoginAndFetchAsync(user, password, code2fa,
				new Progress<string>(Log), System.Threading.CancellationToken.None);
			password = null;
			Log(why == null ? "Proton: ورود انجام شد و سرورها آماده‌اند؛ «اتصال» را بزنید" : "Proton: ورود ناموفق — " + why);
		}
		finally { wgFree.Enabled = true; UpdateRegion(); }
	}
	/// <summary>Windscribe free row: signed out = in-app login; signed in = refresh the configs or sign out.</summary>
	async System.Threading.Tasks.Task WindscribeFreeAsync()
	{
		if (WgSrc != WgConfig.Source.Windscribe) return;
		if (!WindscribeNet.SignedIn) { await WindscribeLoginAsync(); return; }
		var ok = MessageBox.Show(this,
			"حساب Windscribe: " + WindscribeNet.Username + (WindscribeNet.StatusLine != null ? "\n" + WindscribeNet.StatusLine : "")
			+ "\n\n«بله» = کانفیگ‌ها تازه شوند، «نه» = خروج از حساب (کانفیگ‌ها می‌مانند)، «لغو» = هیچ‌کدام.",
			"حساب Windscribe", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question,
			MessageBoxDefaultButton.Button1, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading);
		if (ok == DialogResult.Yes)
		{
			wgFree.Enabled = false;
			try
			{
				var why = await WindscribeNet.FetchAllAsync(new Progress<string>(Log), System.Threading.CancellationToken.None);
				Log(why == null ? "Windscribe: کانفیگ‌ها تازه شدند" : "Windscribe: تازه‌کردن نشد — " + why);
			}
			finally { wgFree.Enabled = true; UpdateRegion(); }
		}
		else if (ok == DialogResult.No)
		{
			await WindscribeNet.SignOutAsync(new Progress<string>(Log), System.Threading.CancellationToken.None);
			Log("Windscribe: از حساب خارج شدید؛ کانفیگ‌های گرفته‌شده می‌مانند");
			UpdateRegion();
		}
	}
	/// <summary>Windscribe in-app sign-in (free account): username/password/2FA + ASCII captcha in
	/// WindscribeForms; the password goes to the one login request and is dropped, never stored or logged.</summary>
	async System.Threading.Tasks.Task WindscribeLoginAsync()
	{
		if (WindscribeNet.SignedIn) { await WindscribeFreeAsync(); return; }
		var (user, password, code2fa, token, captcha) = WindscribeForms.Ask(this,
			u => WindscribeNet.AuthTokenAsync(u, System.Threading.CancellationToken.None));
		if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(password)) return;
		wgFree.Enabled = false;
		try
		{
			var why = await WindscribeNet.LoginAndFetchAsync(user, password, code2fa, token, captcha,
				new Progress<string>(Log), System.Threading.CancellationToken.None);
			password = null;
			Log(why == null ? "Windscribe: ورود انجام شد و کانفیگ‌ها آماده‌اند؛ «اتصال» را بزنید" : "Windscribe: ورود ناموفق — " + why);
		}
		finally { wgFree.Enabled = true; UpdateRegion(); }
	}

	/// <summary>0.13.0-test5: Ghostunnel sign-in (email/password; password never stored).</summary>
	async Task GhostSignInAsync()
	{
		if (GhostNet.SignedIn) { GhostNet.SignOut(); Log("Ghostunnel: از حساب خارج شدید"); UpdateRegion(); return; }
		var (email, password, otp) = GhostForms.Ask(this);
		if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password)) return;
		ghLogin.Enabled = false; ghDesc.Text = "در حال ورود…";
		try
		{
			var why = await GhostNet.SignInAsync(email, password, otp, new Progress<string>(Log), System.Threading.CancellationToken.None);
			Log(why == null ? "Ghostunnel: ورود انجام شد" : "Ghostunnel: ورود ناموفق — " + why);
			if (why != null) ghDesc.Text = why;
		}
		finally { ghLogin.Enabled = true; UpdateRegion(); }
	}

	void GhostCountryChanged()
	{
		if (optLoading || loading || ghCountry == null) return;
		Methods.GhostCountry = (ghCountry.SelectedItem as Opt)?.Id ?? "";
		Methods.Save();
		UpdateRegion();
		_ = ReconnectForGhostSetting("Ghostunnel: کشور " + ((ghCountry.SelectedItem as Opt)?.Title ?? "خودکار"));
	}
	/// <summary>Item 6 (owner 2026-12-29): a Ghostunnel country / protocol change reconnects a live Ghostunnel connection (ModeSettings.ReconnectOnSetting).</summary>
	async System.Threading.Tasks.Task ReconnectForGhostSetting(string what)
	{
		bool live = wantConnected && !stopping && (tunnel != null || busy || flowCts != null);
		var act = tunnel?.Active;
		bool usesGhost = (Mode)Math.Max(0, mode.SelectedIndex) == Mode.Ghostunnel || (act != null && (act.Ghost || act.GhostBranch || act.GhostUp != null));
		if (!ModeSettings.ReconnectOnSetting(live, usesGhost)) { Log(what + " (از اتصال بعدی)"); return; }
		Log(what + " — اتصال فعلی با تنظیم تازه دوباره وصل می‌شود");
		wantConnected = true; ShowError(null);
		await Exclusive(ct => ConnectLoop(false, ct));
	}
	void GhostTransportChanged()
	{
		if (optLoading || loading || ghTransport == null) return;
		Methods.GhostTransport = GhostPlan.NormalizeTransport((ghTransport.SelectedItem as Opt)?.Id);
		Methods.Save();
		UpdateRegion();
		_ = ReconnectForGhostSetting("Ghostunnel: پروتکل " + Methods.Find(GhostPlan.TransportOptions, Methods.GhostTransport).Title);
	}
	// Veilora settings: pick / CDN change reconnects a live Veilora connection (same rule as Ghostunnel, item 6)
	void VeilPickChanged()
	{
		if (optLoading || loading || vlPick == null) return;
		Methods.VeilPick = VeilPlan.NormalizePick((vlPick.SelectedItem as Opt)?.Id);
		Methods.Save();
		UpdateRegion();
		_ = ReconnectForVeilSetting("Veilora: سرور " + ((vlPick.SelectedItem as Opt)?.Title ?? "خودکار"));
	}
	void VeilCdnToggle()
	{
		Methods.VeilCdn = !Methods.VeilCdn;
		Methods.Save();
		UpdateRegion();
		_ = ReconnectForVeilSetting("Veilora: حالت CDN " + (Methods.VeilCdn ? "روشن" : "خاموش"));
	}
	async System.Threading.Tasks.Task ReconnectForVeilSetting(string what)
	{
		bool live = wantConnected && !stopping && (tunnel != null || busy || flowCts != null);
		var act = tunnel?.Active;
		bool usesVeil = (Mode)Math.Max(0, mode.SelectedIndex) == Mode.Veilora || (act != null && act.Veil);
		if (!ModeSettings.ReconnectOnSetting(live, usesVeil)) { Log(what + " (از اتصال بعدی)"); return; }
		Log(what + " — اتصال فعلی با تنظیم تازه دوباره وصل می‌شود");
		wantConnected = true; ShowError(null);
		await Exclusive(ct => ConnectLoop(false, ct));
	}
	/// <summary>Veilora official site inside RahVPN (WebView2); sign in there, the subscription link is captured and the window closes by itself. No WebView2 → the user's browser (the link cannot be captured there; said plainly).</summary>
	void VeilOpenSite()
	{
		Log("Veilora: سایت رسمی باز شد — با حساب خودتان وارد شوید؛ لینک اشتراک خودش گرفته می‌شود");
		if (!VeilForms.TryOpenSite(this, line => { Log(line); UpdateRegion(); }, Log))
		{
			VeilForms.OpenInBrowser();
			Log("Veilora: WebView2 در دسترس نیست؛ سایت رسمی در مرورگر شما باز شد ولی لینک اشتراک از آن‌جا خودکار گرفته نمی‌شود — WebView2 را نصب/فعال کنید");
		}
	}
	void VeilClear()
	{
		if (!VeilNet.HasSubscription) return;
		if (MessageBox.Show(this, "لینک اشتراک Veilora حذف شود؟ برای اتصال بعدی باید دوباره از سایت رسمی وارد شوید.", "حذف اشتراک", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading) != DialogResult.Yes) return;
		VeilNet.Clear(); Log("Veilora: لینک اشتراک حذف شد"); UpdateRegion();
	}
	async System.Threading.Tasks.Task LoadGhostCountriesAsync()
	{
		if (ghCountriesLoaded || !GhostNet.SignedIn) return; ghCountriesLoaded = true;
		try
		{
			var cs = await GhostNet.CountriesAsync(0, System.Threading.CancellationToken.None);
			if (cs.Count == 0) { ghCountriesLoaded = false; return; }
			bool was = optLoading; optLoading = true;
			try
			{
				ghCountry.Items.Clear();
				foreach (var o in GhostPlan.CountryOptions(cs)) ghCountry.Items.Add(o);
				ghCountry.SelectedItem = Methods.Find(GhostPlan.CountryOptions(cs), Methods.GhostCountry);
			}
			finally { optLoading = was; }
		}
		catch { ghCountriesLoaded = false; }
	}

	/// <summary>0.12.0-free-configs: country of «کانفیگ رایگان» changed (methods.txt free.country; from the next connection).</summary>
	void FreeChanged()
	{
		if (optLoading || loading || freeCombo == null) return;
		Methods.FreeCountry = (freeCombo.SelectedItem as Opt)?.Id ?? "";
		Methods.Save();
		Log("کانفیگ رایگان: کشور " + FreeConfig.Title(Methods.FreeCountry) + " (از اتصال بعدی)");
		UpdateRegion();
	}

	/// <summary>Hub setting changed (free.list / free.protocol / free.format / free.mirror; from the next connection).</summary>
	void FreeHubChanged(string kind)
	{
		if (optLoading || loading || freeCombo == null) return;
		if (kind == "list") Methods.FreeList = (freeListCombo.SelectedItem as Opt)?.Id ?? "country";
		else if (kind == "protocol") Methods.FreeProtocol = (freeProtoCombo.SelectedItem as Opt)?.Id ?? "all";
		else if (kind == "format") Methods.FreeFormat = (freeFmtCombo.SelectedItem as Opt)?.Id ?? "plain";
		else Methods.FreeMirror = (freeMirrorCombo.SelectedItem as Opt)?.Id ?? "auto";
		Methods.Save();
		Log("کانفیگ رایگان: " + Methods.HubSettings().Describe() + " (از اتصال بعدی)");
		UpdateRegion();
	}

	/// <summary>Manual priority changed (smartai.priority; from the next connection).</summary>
	void PriorityChanged()
	{
		if (optLoading || loading || prioCombo == null) return;
		Methods.SmartAiPriority = SmartAiPlan.NormalizePriority((prioCombo.SelectedItem as Opt)?.Id);
		Methods.Save();
		Log("اولویت در خروجی غیرایرانی: " + Methods.Find(Methods.SmartAiPriorities, Methods.SmartAiPriority).Title + " (از اتصال بعدی)");
		UpdateRegion();
	}

	void RouteChanged(int k)
	{
		if (optLoading || loading || rt == null) return;
		var slots = RouteSlots((Mode)Math.Max(0, mode.SelectedIndex));
		if (k >= slots.Length) return;
		Methods.SetRoute(slots[k].Route, (rt[k].SelectedItem as Opt)?.Id ?? "auto");
		Methods.Save();
		UpdateRegion();
	}

	void PsRegionChanged(int k)
	{
		if (optLoading || loading || rg == null) return;
		var m = (Mode)Math.Max(0, mode.SelectedIndex);
		string key = k == 0 ? BranchRegionKey(m) : RouteSlots(m) is var sl && k - 1 < sl.Length ? sl[k - 1].Region : null;
		if (key == null) return;
		int i = rg[k].SelectedIndex;
		Methods.SetRoute(key, i > 0 ? Regions[i].Code : "");
		Methods.Save();
	}
	/// <summary>Batch 3: the method of the current / last tunnel (−1 = none yet), for the header (ModeSettings.HeaderTitle).</summary>
	int tunnelMode = -1;
	/// <summary>
	/// One entry for planet and chip picks (ModeSettings.OnPick). Methods are never disabled. Planet SINGLE click: select + open its settings
	/// drawer only — a live connection is never switched/disconnected and an idle app never connects (picking the selected planet toggles its
	/// drawer). Planet DOUBLE click (Quick): switch at once while connecting / connected, connect at once while idle; a closed gate (sign-in /
	/// bridge / config missing) keeps the current connection — Ghostunnel / Fenix sign-in needs a non-Iranian exit — and says why. Quick must not
	/// take the same-selected drawer-toggle path: the first click of the double-click already selected this method, so same is true on the second.
	/// Classic-UI chips (Legacy, drawer = false) keep the batch-3 rule: another chip while live switches.
	/// </summary>
	async Task PickMethod(int m, bool drawer, ModeSettings.PickIntent intent = ModeSettings.PickIntent.Legacy)
	{
		if (mode == null || m < 0 || m >= mode.Items.Count) return;
		bool same = mode.SelectedIndex == m, has = ModeSettings.HasSettings((Mode)m);
		bool live = wantConnected && !stopping && (tunnel != null || busy || flowCts != null);
		if (ModeSettings.OnPick(intent, same, live, gateOpen: true, tunnelMode == m) == ModeSettings.PickAction.ToggleDrawer)
		{
			if (!drawer) return;
			drawerOn = !drawerOn && has; if (!has) Log("این روش تنظیم جداگانه ندارد");
			Layout2(); return;
		}
		if (drawer) drawerOn = has;
		if (!same) mode.SelectedIndex = m; // UpdateRegion → Layout2 (its settings), SaveSettings; Gate() below reads the new selection
		else { Layout2(); SyncOrbit(); } // Quick on the already-selected method: no SelectedIndexChanged fires, refresh the drawer / orbit by hand
		string label = OrbitMath.Planets.FirstOrDefault(x => x.Mode == m).Label, gate = Gate();
		switch (ModeSettings.OnPick(intent, same, live, gate == null, tunnelMode == m))
		{
			case ModeSettings.PickAction.Switch:
				Log("روش «" + label + "» انتخاب شد؛ اتصال فعلی قطع و با این روش وصل می‌شود");
				wantConnected = true; ShowError(null);
				await Exclusive(ct => ConnectLoop(false, ct));
				break;
			case ModeSettings.PickAction.Connect:
				Log("روش «" + label + "» انتخاب شد؛ وصل می‌شود");
				wantConnected = true; ShowError(null);
				await Exclusive(ct => ConnectLoop(false, ct));
				break;
			case ModeSettings.PickAction.SelectKeep:
				Log("روش «" + label + "» انتخاب شد ولی هنوز وصل نمی‌شود: " + gate + (live ? " — اتصال فعلی ماند (ورود به حساب از همین اتصال می‌رود)؛ بعد از آماده شدن، " : " — بعد از آماده شدن، ") + (intent == ModeSettings.PickIntent.Quick ? "روی سیاره دوبار بزنید" : "خورشید را بزنید"));
				if (!live) ShowError(gate);
				break;
			case ModeSettings.PickAction.Already:
				Log("روش «" + label + "» همین حالا " + (UiText.ShowsConnected(shownState) ? "وصل است" : "در حال اتصال است"));
				break;
			case ModeSettings.PickAction.Select:
				if (live) Log("روش «" + label + "» انتخاب شد؛ اتصال فعلی ماند — برای سوییچ سریع روی سیاره دوبار بزنید");
				break;
		}
	}
	bool loading;
	void LoadSettings()
	{
		// باگ قبلی: مقداردهی اولیهٔ mode رویداد SaveSettings را صدا می‌زد و فایل را پیش از خواندن با «خودکار» بازنویسی می‌کرد
		string[] s0 = null; try { if (File.Exists(SettingsFile)) s0 = File.ReadAllLines(SettingsFile); } catch { }
		loading = true;
		mode.SelectedIndex = (int)Mode.Foreign;
		try
		{
			var s = s0 ?? throw new FileNotFoundException();
			int savedMode = int.Parse(s[0]);
			mode.SelectedIndex = SavedMode.Migrate(savedMode, s.Length > 3 && s[3].Trim() == SavedMode.Marker); // Outline removed: old indices shift (SavedMode)
			irDirect = s[1] == "1";
			if (s.Length > 2) { int i = Array.FindIndex(Regions, x => x.Code == s[2]); if (i >= 0) region.SelectedIndex = i; }
		}
		catch { }
		irItem.Checked = irDirect;
		UpdateRegion();
		loading = false;
	}
	void SaveSettings()
	{
		if (loading) return;
		try { Directory.CreateDirectory(Paths.Root); File.WriteAllLines(SettingsFile, new[] { Math.Max(0, mode.SelectedIndex).ToString(), irDirect ? "1" : "0", Regions[Math.Max(0, region.SelectedIndex)].Code, SavedMode.Marker }); } catch { }
	}
}

/// <summary>
/// v0.11.0: پنل پیمایش بدنهٔ پنجره. 0.11.6 fix (مورد ۱): نوار پیمایش بومی ویندوز (خاکستری روشن روی تم تیره، سمت راست با وجود
/// راست‌به‌چپ، و پهنای ۱۷ پیکسل که لبهٔ کارت‌ها را می‌پوشاند) حذف شد. حالا محتوا داخل <see cref="Content"/> است و پنل خودش آن را
/// جابه‌جا می‌کند: نوار باریک هم‌رنگ تم در حاشیهٔ چپ (سمت انتهای خط راست‌به‌چپ)، چرخ موس، کشیدن نوار، و WM_VSCROLL (برای تست‌ها و
/// دسترس‌پذیری). متن پنجره «scroll» است وقتی محتوا جا نمی‌شود (تست چیدمان). با فوکوس گرفتن یک کنترل خودبه‌خود پیمایش نمی‌شود.
/// </summary>
internal sealed class ScrollBody : Panel
{
	internal readonly Panel Content = new BufferedPanel();
	readonly ScrollThumb thumb = new();
	internal Control Thumb => thumb;
	int contentH, offset;
	internal const int ThumbW = 6, ThumbX = 5, WheelStep = 48;
	public ScrollBody()
	{
		SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
		Content.Location = Point.Empty; Content.RightToLeft = RightToLeft.No;
		Controls.Add(Content); Controls.Add(thumb); thumb.BringToFront(); thumb.Visible = false;
		thumb.Drag += dy => Offset += (int)Math.Round(dy * (double)contentH / Math.Max(1, Height));
	}
	/// <summary>ارتفاع واقعی محتوا.</summary>
	internal int ContentHeight { get => contentH; set { contentH = value; Sync(); } }
	internal int MaxOffset => Math.Max(0, contentH - Height);
	internal bool Scrollable => contentH > Height;
	internal int Offset { get => offset; set { int v = Math.Max(0, Math.Min(MaxOffset, value)); if (v == offset) return; offset = v; Sync(); } }
	protected override void OnResize(EventArgs e) { base.OnResize(e); Sync(); }
	protected override void OnBackColorChanged(EventArgs e) { base.OnBackColorChanged(e); Content.BackColor = BackColor; thumb.Invalidate(); }
	void Sync()
	{
		offset = Math.Max(0, Math.Min(MaxOffset, offset));
		Content.Bounds = new Rectangle(0, -offset, Width, Math.Max(contentH, Height));
		bool sc = Scrollable;
		if (Text != (sc ? "scroll" : "")) Text = sc ? "scroll" : "";
		thumb.Visible = sc;
		if (sc)
		{
			int th = Math.Max(24, Height * Height / Math.Max(1, contentH)), ty = MaxOffset == 0 ? 0 : (Height - th) * offset / MaxOffset;
			thumb.Bounds = new Rectangle(ThumbX, ty, ThumbW, th);
		}
		Invalidate(true);
	}
	protected override void WndProc(ref Message m)
	{
		const int WM_VSCROLL = 0x115, WM_MOUSEWHEEL = 0x20A;
		if (m.Msg == WM_MOUSEWHEEL && Scrollable)
		{
			int delta = (short)((long)m.WParam >> 16);
			Offset -= delta / 120 * WheelStep; m.Result = IntPtr.Zero; return;
		}
		if (m.Msg == WM_VSCROLL)
		{
			switch ((int)((long)m.WParam & 0xFFFF))
			{
				case 0: Offset -= 16; break;            // SB_LINEUP
				case 1: Offset += 16; break;            // SB_LINEDOWN
				case 2: Offset -= Height - 32; break;   // SB_PAGEUP
				case 3: Offset += Height - 32; break;   // SB_PAGEDOWN
				case 6: Offset = 0; break;              // SB_TOP
				case 7: Offset = MaxOffset; break;      // SB_BOTTOM
			}
			m.Result = IntPtr.Zero; return;
		}
		base.WndProc(ref m);
	}
	sealed class BufferedPanel : Panel
	{
		public BufferedPanel() { SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true); }
		protected override void WndProc(ref Message m)
		{
			// چرخ موس روی محتوا به پنل پیمایش برسد (DefWindowProc هم همین را می‌کند؛ صریح برای کنترل‌هایی که پیام را نگه می‌دارند)
			if (m.Msg == 0x20A && Parent != null) { SendMessage(Parent.Handle, m.Msg, m.WParam, m.LParam); m.Result = IntPtr.Zero; return; }
			base.WndProc(ref m);
		}
		[System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
	}
}

/// <summary>0.11.6: نوار پیمایش باریک هم‌رنگ تم (کشیدنی).</summary>
internal sealed class ScrollThumb : Control
{
	internal event Action<int> Drag;
	int lastY = int.MinValue; bool hover;
	public ScrollThumb() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true); Cursor = Cursors.Hand; }
	protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
	protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
	protected override void OnMouseDown(MouseEventArgs e) { lastY = Cursor.Position.Y; Capture = true; base.OnMouseDown(e); }
	protected override void OnMouseUp(MouseEventArgs e) { lastY = int.MinValue; Capture = false; base.OnMouseUp(e); }
	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		if (lastY == int.MinValue || (MouseButtons & MouseButtons.Left) == 0) return;
		int y = Cursor.Position.Y, d = y - lastY; lastY = y;
		if (d != 0) Drag?.Invoke(d);
	}
	protected override void OnPaint(PaintEventArgs e)
	{
		var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
		g.Clear(Parent?.BackColor ?? Theme.Bg);
		using var p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), Math.Max(1, Width / 2 - 1));
		using var b = new SolidBrush(hover ? Theme.Dim : Theme.Line); g.FillPath(b, p);
	}
}

/// <summary>پنل با گوشه‌های گرد.</summary>
internal sealed class RoundPanel : Panel
{
	public RoundPanel() { DoubleBuffered = true; }
	protected override void OnPaintBackground(PaintEventArgs e)
	{
		e.Graphics.Clear(Parent?.BackColor ?? Theme.Bg);
		e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
		using var p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 14);
		using var b = new SolidBrush(BackColor); e.Graphics.FillPath(b, p);
		using var pen = new Pen(Theme.Line); e.Graphics.DrawPath(pen, p);
	}
}

/// <summary>منوی تیره.</summary>
internal sealed class DarkRenderer : ToolStripProfessionalRenderer
{
	public DarkRenderer() : base(new DarkColors()) { }
	protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? Theme.Fg : Theme.Dim; base.OnRenderItemText(e); }
	protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
	{
		if (e.Item.Selected && e.Item.Enabled)
		{
			var r = new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);
			e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
			using var p = Theme.Round(r, 7);
			using var b = new SolidBrush(Theme.Surface2); e.Graphics.FillPath(b, p);
			using var a = new SolidBrush(Theme.Accent); e.Graphics.FillRectangle(a, r.Right - 3, r.Y + 5, 3, r.Height - 10);
			return;
		}
		base.OnRenderMenuItemBackground(e);
	}
	protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
	{
		var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
		var r = new Rectangle(e.ImageRectangle.X + 2, e.ImageRectangle.Y + 2, 14, 14);
		using var b = new SolidBrush(Theme.Teal); g.FillEllipse(b, r);
		using var pen = new Pen(Color.White, 2f);
		g.DrawLines(pen, new[] { new Point(r.X + 3, r.Y + 7), new Point(r.X + 6, r.Y + 10), new Point(r.X + 11, r.Y + 4) });
	}
	sealed class DarkColors : ProfessionalColorTable
	{
		public override Color ToolStripDropDownBackground => Theme.Surface;
		public override Color ImageMarginGradientBegin => Theme.Surface;
		public override Color ImageMarginGradientMiddle => Theme.Surface;
		public override Color ImageMarginGradientEnd => Theme.Surface;
		public override Color MenuBorder => Theme.Line;
		public override Color MenuItemBorder => Theme.Line;
		public override Color MenuItemSelected => Theme.Surface2;
		public override Color SeparatorDark => Theme.Line;
		public override Color SeparatorLight => Theme.Surface;
		public override Color CheckBackground => Theme.Surface;
		public override Color CheckSelectedBackground => Theme.Line;
	}
}

/// <summary>
/// دکمهٔ گرد اصلی (کلاس BUTTON ویندوز حفظ می‌شود تا تست خودکار هم کلیکش کند).
/// خاموش: حلقهٔ خاکستری • در حال اتصال: کمان چرخان • متصل: حلقهٔ گرادیانی سبز با هالهٔ نرم.
/// </summary>
internal sealed class PowerOrb : Button
{
	internal enum Look { Off, Busy, On, Warn }
	internal Look Mode = Look.Off;
	/// <summary>Batch 3: connect gate closed — drawn grey (still clickable: the click shows the reason).</summary>
	internal bool Locked;
	readonly System.Windows.Forms.Timer anim = new() { Interval = 33 };
	float angle, pulse;
	public PowerOrb()
	{
		FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand; TabStop = false;
		SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
		anim.Tick += (s, e) => { angle = (angle + 6) % 360; pulse = (pulse + 0.04f) % 1f; if (Mode != Look.Off) Invalidate(); };
		anim.Start();
	}
	protected override void OnResize(EventArgs e)
	{
		base.OnResize(e);
		using var p = new GraphicsPath(); p.AddEllipse(0, 0, Width, Height); Region = new Region(p);
	}
	protected override void Dispose(bool d) { if (d) anim.Dispose(); base.Dispose(d); }
	protected override void OnPaint(PaintEventArgs e)
	{
		var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
		g.Clear(Parent?.BackColor ?? Theme.Bg);
		int pad = 18;
		var outer = new Rectangle(pad, pad, Width - 2 * pad - 1, Height - 2 * pad - 1);

		// هالهٔ نرم وقتی متصل است (0.11.6: Warn = متصل ولی داده رد نمی‌کند → قرمز)
		bool lit = Mode == Look.On || Mode == Look.Warn;
		Color c1 = Mode == Look.Warn ? Theme.Red : Theme.Indigo, c2 = Mode == Look.Warn ? Color.FromArgb(190, 18, 60) : Theme.Sky;
		if (lit)
		{
			float k = 0.5f + 0.5f * (float)Math.Sin(pulse * Math.PI * 2);
			for (int i = 0; i < 5; i++)
			{
				var gr = Rectangle.Inflate(outer, 3 + i * 3, 3 + i * 3);
				using var hp = new Pen(Color.FromArgb(Math.Max(0, (int)(40 - i * 8 + k * 14)), c1), 3f);
				g.DrawEllipse(hp, gr);
			}
		}
		// بدنه
		if (lit)
			using (var b = new LinearGradientBrush(outer, c1, c2, 45f)) g.FillEllipse(b, outer);
		else
		{
			using (var b = new LinearGradientBrush(outer, Theme.Surface, Theme.Surface2, 90f)) g.FillEllipse(b, outer);
			using var edge = new Pen(Theme.Line, 1.5f); g.DrawEllipse(edge, outer);
		}
		// حلقه
		var ring = Rectangle.Inflate(outer, -10, -10);
		if (lit)
			using (var p = new Pen(Color.FromArgb(70, Color.White), 3f)) g.DrawEllipse(p, ring);
		else
		{
			using (var track = new Pen(Theme.Line, 5f)) g.DrawEllipse(track, ring);
			if (Mode == Look.Busy)
				using (var lg = new LinearGradientBrush(ring, Theme.Indigo, Theme.Sky, 45f)) using (var p = new Pen(lg, 5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
					g.DrawArc(p, ring, angle, 120);
		}
		// آیکون پاور
		Color ic = lit ? Color.White : Mode == Look.Busy ? Theme.Indigo : Locked ? Color.FromArgb(110, Theme.Dim) : Theme.Dim;
		int cx = Width / 2, cy = Height / 2 - 14;
		var icon = new Rectangle(cx - 20, cy - 20, 40, 40);
		using (var pen = new Pen(ic, 4.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
		{
			g.DrawArc(pen, icon, -60, 300);
			g.DrawLine(pen, cx, icon.Top - 6, cx, icon.Top + 15);
		}
		TextRenderer.DrawText(g, Text, Theme.F(13f, FontStyle.Bold), new Rectangle(0, cy + 28, Width, 32), lit ? Color.White : Theme.Fg,
			TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
	}
}

/// <summary>برچسب وضعیت به شکل «قرص» با پس‌زمینهٔ کم‌رنگ از رنگ وضعیت.</summary>
internal sealed class Pill : Label
{
	public Pill() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true); }
	protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
	protected override void OnForeColorChanged(EventArgs e) { base.OnForeColorChanged(e); Invalidate(); }
	protected override void OnPaint(PaintEventArgs e)
	{
		var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
		g.Clear(Parent?.BackColor ?? Theme.Bg);
		var r = new Rectangle(0, 0, Width - 1, Height - 1);
		using var p = Theme.Round(r, Height / 2 - 1);
		using (var b = new SolidBrush(Theme.Mix(Theme.Bg, ForeColor, Theme.Dark ? 0.16f : 0.12f))) g.FillPath(b, p);
		using (var pen = new Pen(Theme.Mix(Theme.Bg, ForeColor, 0.35f))) g.DrawPath(pen, p);
		string t = Text.StartsWith("●") ? Text.Substring(1).Trim() : Text;
		var sz = TextRenderer.MeasureText(t, Font);
		int dot = 8, gap = 8, total = sz.Width + dot + gap;
		int x0 = (Width - total) / 2;
		// راست‌به‌چپ: نقطه سمت راست متن
		var dr = new Rectangle(x0 + sz.Width + gap, Height / 2 - dot / 2, dot, dot);
		using (var db = new SolidBrush(ForeColor)) g.FillEllipse(db, dr);
		TextRenderer.DrawText(g, t, Font, new Rectangle(x0, 0, sz.Width + 2, Height), Theme.Dark ? ForeColor : Theme.Mix(ForeColor, Color.Black, 0.25f),
			TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding);
	}
}

/// <summary>کلید روشن/تیره (خورشید و ماه) با یک دایرهٔ لغزان.</summary>
internal sealed class ThemeToggle : Button
{
	public ThemeToggle()
	{
		FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand; TabStop = false; Text = ""; AccessibleName = "تم";
		SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
	}
	protected override void OnPaint(PaintEventArgs e)
	{
		var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
		g.Clear(Parent?.BackColor ?? Theme.Bg);
		var r = new Rectangle(0, 0, Width - 1, Height - 1);
		using (var p = Theme.Round(r, Height / 2 - 1))
		{
			using var b = new SolidBrush(Theme.Surface2); g.FillPath(b, p);
			using var pen = new Pen(Theme.Line); g.DrawPath(pen, p);
		}
		int d = Height - 6;
		// در فرم راست‌به‌چپ مختصات آینه می‌شوند؛ پس با RightToLeft جای «تیره» و «روشن» را حساب می‌کنیم
		bool knobRight = Theme.Dark;
		var knob = new Rectangle(knobRight ? Width - d - 3 : 3, 3, d, d);
		var other = new Rectangle(knobRight ? 3 : Width - d - 3, 3, d, d);
		using (var kb = new LinearGradientBrush(knob, Theme.Indigo, Theme.Sky, 45f)) g.FillEllipse(kb, knob);
		DrawIcon(g, knob, Theme.Dark, Color.White);
		DrawIcon(g, other, !Theme.Dark, Theme.Dim);
	}
	static void DrawIcon(Graphics g, Rectangle r, bool moon, Color c)
	{
		int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
		if (moon)
		{
			using var path = new GraphicsPath(); path.AddEllipse(cx - 7, cy - 7, 14, 14);
			using var rg = new Region(path); using var cut = new GraphicsPath(); cut.AddEllipse(cx - 2, cy - 10, 13, 13); rg.Exclude(cut);
			using var b = new SolidBrush(c); g.FillRegion(b, rg);
		}
		else
		{
			using var b = new SolidBrush(c); g.FillEllipse(b, cx - 4, cy - 4, 8, 8);
			using var pen = new Pen(c, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
			for (int i = 0; i < 8; i++)
			{
				double t = i * Math.PI / 4;
				g.DrawLine(pen, cx + (float)(Math.Cos(t) * 6.5), cy + (float)(Math.Sin(t) * 6.5), cx + (float)(Math.Cos(t) * 9), cy + (float)(Math.Sin(t) * 9));
			}
		}
	}
}

/// <summary>کومبوباکس تخت: جعبهٔ سفید فلش ویندوز را با فلش ساده و هم‌رنگ تم می‌پوشاند.</summary>
internal sealed class FlatCombo : ComboBox
{
	protected override void WndProc(ref Message m)
	{
		base.WndProc(ref m);
		// 0.11.6 fix (مورد ۶): WM_PRINT/WM_PRINTCLIENT (DrawToBitmap، پیش‌نمایش ویندوز) هم همان ظاهر را بگیرد
		if (m.Msg == 0x0317 || m.Msg == 0x0318) { if (m.WParam != IntPtr.Zero) using (var gp = Graphics.FromHdc(m.WParam)) Chrome(gp); return; }
		if (m.Msg is 0x0201 or 0x0202 or 0x0007 or 0x0008) { Invalidate(); return; } // فشردن/فوکوس: ویندوز قسمت فلش را سفید می‌کشید
		if (m.Msg != 0x000F && m.Msg != 0x0085) return; // WM_PAINT / WM_NCPAINT
		using var g = Graphics.FromHwnd(Handle); Chrome(g);
	}
	/// <summary>
	/// قاب تیره و فلش. 0.11.6 fix (مورد ۶): در حالت غیرفعال (هنگام اتصال/قطع) ظاهر بومی ویندوز زمینه/قاب سفید می‌کشید و کومبوی غیرفعال
	/// از فعال برجسته‌تر بود؛ حالا همان زمینهٔ تیره با متن کم‌رنگ.
	/// </summary>
	internal void Chrome(Graphics g)
	{
		g.SmoothingMode = SmoothingMode.AntiAlias;
		int bw = SystemInformation.VerticalScrollBarWidth + 2;
		bool rtl = RightToLeft == RightToLeft.Yes;
		// در راست‌به‌چپ، فلش سمت چپ است
		var box = rtl ? new Rectangle(0, 0, bw, Height) : new Rectangle(Width - bw, 0, bw, Height);
		if (!Enabled)
		{
			using (var bg = new SolidBrush(BackColor)) g.FillRectangle(bg, 0, 0, Width, Height);
			string t = SelectedItem is Opt o ? o.Title : SelectedItem?.ToString() ?? "";
			var tr = rtl ? new Rectangle(bw + 2, 0, Width - bw - 8, Height) : new Rectangle(6, 0, Width - bw - 8, Height);
			TextRenderer.DrawText(g, t, Font, tr, Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine
				| (rtl ? TextFormatFlags.Right | TextFormatFlags.RightToLeft : TextFormatFlags.Left));
		}
		else using (var b = new SolidBrush(BackColor)) g.FillRectangle(b, box);
		using (var pen = new Pen(Theme.Line)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
		int cx = box.X + box.Width / 2, cy = Height / 2;
		using var ap = new Pen(Enabled ? Theme.Dim : Theme.Line, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
		g.DrawLines(ap, new[] { new Point(cx - 4, cy - 2), new Point(cx, cy + 2), new Point(cx + 4, cy - 2) });
	}
}

/// <summary>دکمه‌های نوار عنوان (بستن/کوچک کردن).</summary>
internal sealed class WinButton : Button
{
	internal enum Kind { Close, Min }
	internal Kind Glyph;
	bool hover;
	public WinButton()
	{
		FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; TabStop = false; Text = ""; Cursor = Cursors.Hand;
		SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
	}
	protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
	protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
	protected override void OnPaint(PaintEventArgs e)
	{
		var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
		g.Clear(Parent?.BackColor ?? Theme.Bg);
		if (hover)
			using (var p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 9))
			using (var b = new SolidBrush(Glyph == Kind.Close ? Theme.Red : Theme.Surface2)) g.FillPath(b, p);
		Color c = hover && Glyph == Kind.Close ? Color.White : Theme.Dim;
		int cx = Width / 2, cy = Height / 2;
		using var pen = new Pen(c, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
		if (Glyph == Kind.Close) { g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5); g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5); }
		else g.DrawLine(pen, cx - 6, cy, cx + 6, cy);
	}
}

/// <summary>یک خانهٔ آمار: آیکون، عنوان کم‌رنگ، مقدار درشت.</summary>
internal sealed class StatCell : Control
{
	internal enum Ico { Down, Up, Ping, Globe, Clock }
	internal Ico Icon; internal string Title = "", Value = "—"; internal bool Small; internal Image Flag;
	/// <summary>0.11.6: کد کشور پرچم (مرکز برش پرچم‌های صلیب نوردیک) و خط کوچک زیر مقدار (ترکیبی: «گوگل/یوتیوب: مستقیم»).</summary>
	internal string FlagCode, Note;
	public StatCell()
	{
		SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
	}
	protected override void OnPaint(PaintEventArgs e)
	{
		var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
		g.Clear(Parent?.BackColor ?? Theme.Surface);
		Color ac = Icon switch { Ico.Down => Theme.Sky, Ico.Up => Theme.Violet, Ico.Ping => Theme.Green, _ => Theme.Indigo };
		// آیکون در دایرهٔ کم‌رنگ
		int d = Small ? 30 : 26;
		var ir = Small ? new Rectangle(Width - d - 4, (Height - d) / 2, d, d) : new Rectangle((Width - d) / 2, 2, d, d);
		if (Flag != null)
		{
			// پرچم در دایرهٔ گرد (برش «cover»)، با حاشیهٔ نازک
			using (var clip = new GraphicsPath()) { clip.AddEllipse(ir); var st = g.Save(); g.SetClip(clip); g.InterpolationMode = InterpolationMode.HighQualityBicubic;
				float sc = Math.Max((float)ir.Width / Flag.Width, (float)ir.Height / Flag.Height); float fw = Flag.Width * sc, fh = Flag.Height * sc;
				// 0.11.6 fix (مورد ۶): مرکز برش = مرکز صلیب در پرچم‌های نوردیک (فنلاند «از چپ بریده» دیده می‌شد)؛ تصویر همیشه دایره را می‌پوشاند
				float fx = ir.X + ir.Width / 2f - fw * UiText.FlagFocusX(FlagCode); fx = Math.Min(ir.X, Math.Max(ir.Right - fw, fx));
				g.DrawImage(Flag, fx, ir.Y + (ir.Height - fh) / 2, fw, fh); g.Restore(st); }
			using (var pen = new Pen(Theme.Line, 1.5f)) g.DrawEllipse(pen, ir);
		}
		else
		using (var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 40 : 28, ac))) g.FillEllipse(b, ir);
		if (Flag == null)
		using (var pen = new Pen(ac, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
		{
			int cx = ir.X + ir.Width / 2, cy = ir.Y + ir.Height / 2;
			switch (Icon)
			{
				case Ico.Down: g.DrawLine(pen, cx, cy - 5, cx, cy + 5); g.DrawLines(pen, new[] { new Point(cx - 4, cy + 1), new Point(cx, cy + 5), new Point(cx + 4, cy + 1) }); break;
				case Ico.Up: g.DrawLine(pen, cx, cy - 5, cx, cy + 5); g.DrawLines(pen, new[] { new Point(cx - 4, cy - 1), new Point(cx, cy - 5), new Point(cx + 4, cy - 1) }); break;
				case Ico.Ping: g.DrawLines(pen, new[] { new Point(cx - 6, cy), new Point(cx - 3, cy), new Point(cx - 1, cy - 5), new Point(cx + 2, cy + 5), new Point(cx + 4, cy), new Point(cx + 6, cy) }); break;
				case Ico.Globe: g.DrawEllipse(pen, cx - 6, cy - 6, 12, 12); g.DrawEllipse(pen, cx - 3, cy - 6, 6, 12); g.DrawLine(pen, cx - 6, cy, cx + 6, cy); break;
				case Ico.Clock: g.DrawEllipse(pen, cx - 6, cy - 6, 12, 12); g.DrawLines(pen, new[] { new Point(cx, cy - 3), new Point(cx, cy), new Point(cx + 3, cy + 2) }); break;
			}
		}
		var fT = Theme.F(8f); var fV = Theme.F(Small ? 10f : 10.5f, FontStyle.Bold);
		var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
		if (Small)
		{
			bool note = !string.IsNullOrEmpty(Note);
			var tr = new Rectangle(0, ir.Y - (note ? 9 : 4), ir.X - 8, 18); var vr = new Rectangle(0, ir.Y + (note ? 6 : 13), ir.X - 8, 20);
			TextRenderer.DrawText(g, Title, fT, tr, Theme.Dim, TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.Right | TextFormatFlags.RightToLeft);
			TextRenderer.DrawText(g, Value, fV, vr, Theme.Fg, flags | TextFormatFlags.Right);
			if (note) using (var fN = Theme.F(7.5f)) TextRenderer.DrawText(g, Note, fN, new Rectangle(0, vr.Bottom - 2, ir.X - 8, 15), Theme.Teal,
				TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.Right | TextFormatFlags.RightToLeft);
		}
		else
		{
			TextRenderer.DrawText(g, Value, fV, new Rectangle(0, 30, Width, 18), Theme.Fg, flags | TextFormatFlags.HorizontalCenter);
			TextRenderer.DrawText(g, Title, fT, new Rectangle(0, 45, Width, 16), Theme.Dim, TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.RightToLeft);
		}
		fT.Dispose(); fV.Dispose();
	}
}

/// <summary>تراشهٔ انتخاب حالت.</summary>
internal sealed class Chip : Button
{
	internal int Index; internal bool Selected; bool hover;
	public Chip()
	{
		FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; TabStop = false; Cursor = Cursors.Hand; UseMnemonic = false;
		SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
	}
	protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
	protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
	protected override void OnPaint(PaintEventArgs e)
	{
		var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
		g.Clear(Parent?.BackColor ?? Theme.Bg);
		var r = new Rectangle(0, 0, Width - 1, Height - 1);
		using var p = Theme.Round(r, 12);
		if (Selected)
		{
			using var b = new LinearGradientBrush(r, Theme.Indigo, Theme.Sky, 0f); g.FillPath(b, p);
		}
		else
		{
			using var b = new SolidBrush(hover && Enabled ? Theme.Surface2 : Theme.Surface); g.FillPath(b, p);
			using var pen = new Pen(hover && Enabled ? Theme.Mix(Theme.Line, Theme.Accent, 0.55f) : Theme.Line, hover && Enabled ? 1.4f : 1f); g.DrawPath(pen, p);
		}
		Color fc = Selected ? Color.White : Enabled ? Theme.Fg : Theme.Dim;
		if (!Enabled && Selected) fc = Color.FromArgb(220, Color.White);
		// v0.11.0: با شش تراشه (سه در هر ردیف) متن بلند مثل «خروجی غیرایرانی» به‌جای بریده شدن کمی کوچک‌تر می‌شود
		var f = Font; Font own = null;
		while (f.Size > 7f && TextRenderer.MeasureText(g, Text, f).Width > r.Width - 8) { var n = new Font(f.FontFamily, f.Size - 0.5f, f.Style); own?.Dispose(); own = n; f = n; }
		TextRenderer.DrawText(g, Text, f, r, fc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
		own?.Dispose();
	}
}

/// <summary>v0.10.6: دکمهٔ کوچک زنگوله؛ با اعلان خوانده‌نشده کمی بزرگ‌تر و با دایرهٔ قرمز شمارنده (۹+ برای بیشتر از ۹).</summary>
internal sealed class BellButton : Button
{
	internal int Unread;
	bool hover;
	public BellButton()
	{
		FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; TabStop = false; Cursor = Cursors.Hand; Text = "اعلان‌ها";
		SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
	}
	protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
	protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
	protected override void OnPaint(PaintEventArgs e)
	{
		var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
		g.Clear(Parent?.BackColor ?? Theme.Bg);
		if (hover)
			using (var p = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 9))
			using (var b = new SolidBrush(Theme.Surface2)) g.FillPath(b, p);
		float k = Height / 28f, cx = Width / 2f, cy = Height / 2f + 1 * k;
		using (var path = new GraphicsPath())
		{
			// گنبد، بدنه و لبهٔ باز زنگوله
			path.AddArc(cx - 6 * k, cy - 9 * k, 12 * k, 12 * k, 180, 180);
			path.AddLine(cx + 6 * k, cy - 3 * k, cx + 6.5f * k, cy + 2 * k);
			path.AddLine(cx + 6.5f * k, cy + 2 * k, cx + 8.5f * k, cy + 4.5f * k);
			path.AddLine(cx + 8.5f * k, cy + 4.5f * k, cx - 8.5f * k, cy + 4.5f * k);
			path.AddLine(cx - 8.5f * k, cy + 4.5f * k, cx - 6.5f * k, cy + 2 * k);
			path.CloseFigure();
			using var b = new SolidBrush(Unread > 0 ? Theme.Fg : Theme.Dim); g.FillPath(b, path);
			g.FillEllipse(b, cx - 2.2f * k, cy + 5.2f * k, 4.4f * k, 4.4f * k);   // زبانه
			g.FillEllipse(b, cx - 1.6f * k, cy - 11 * k, 3.2f * k, 3.2f * k);    // حلقهٔ بالا
		}
		if (Unread <= 0) return;
		string t = Unread > 9 ? "9+" : Unread.ToString();
		using var f = Theme.F(7f, FontStyle.Bold);
		var sz = TextRenderer.MeasureText(t, f, Size.Empty, TextFormatFlags.NoPadding);
		int h = 16, w = Math.Max(h, sz.Width + 7);
		var r = new Rectangle(0, 0, w, h);   // گوشهٔ بالای دکمه
		using (var ring = new SolidBrush(Parent?.BackColor ?? Theme.Bg)) g.FillEllipse(ring, r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2);
		using (var p = Theme.Round(r, h / 2)) using (var red = new SolidBrush(Theme.Red)) g.FillPath(red, p);
		TextRenderer.DrawText(g, t, f, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
	}
}

/// <summary>v0.10.6: فهرست ساده اعلان‌ها (جدیدترین اول): عنوان، تاریخ، متن و لینک (در مرورگر باز می‌شود).</summary>
internal sealed class NotesForm : Form
{
	internal NotesForm(System.Collections.Generic.IList<Remote.Note> list)
	{
		Text = "اعلان‌ها"; Font = Theme.F(9.5f); BackColor = Theme.Bg; ForeColor = Theme.Fg;
		RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; FormBorderStyle = FormBorderStyle.FixedDialog;
		MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(360, 470);
		HandleCreated += (s, e) => Theme.TitleBar(Handle);
		var head = new Label { Text = "اعلان‌ها", Font = Theme.F(12f, FontStyle.Bold), ForeColor = Theme.Fg, Bounds = new Rectangle(16, 10, 328, 28), UseMnemonic = false };
		Controls.Add(head);
		var box = new Panel { Bounds = new Rectangle(10, 44, 340, 372), AutoScroll = true, BackColor = Theme.Bg };
		Controls.Add(box);
		int y = 4, cw = 340 - SystemInformation.VerticalScrollBarWidth - 6;
		if (list.Count == 0)
			box.Controls.Add(new Label { Text = "اعلانی نیست", ForeColor = Theme.Dim, Bounds = new Rectangle(0, 20, cw, 24), TextAlign = ContentAlignment.MiddleCenter });
		foreach (var n in list)
		{
			var card = new RoundPanel { BackColor = Theme.Surface, Bounds = new Rectangle(2, y, cw, 40) };
			int iy = 10, iw = cw - 24;
			var t = new Label { Text = n.Title, Font = Theme.F(10f, FontStyle.Bold), ForeColor = Theme.Fg, BackColor = Color.Transparent, AutoSize = true, MaximumSize = new Size(iw, 0), Location = new Point(12, iy), UseMnemonic = false };
			card.Controls.Add(t); iy += t.GetPreferredSize(new Size(iw, 0)).Height + 2;
			if (!string.IsNullOrEmpty(n.Date))
			{
				var d = new Label { Text = n.Date, Font = Theme.F(8f), ForeColor = Theme.Dim, BackColor = Color.Transparent, AutoSize = true, Location = new Point(12, iy), RightToLeft = RightToLeft.No };
				card.Controls.Add(d); iy += d.PreferredHeight + 4;
			}
			if (!string.IsNullOrEmpty(n.Message))
			{
				var m = new Label { Text = n.Message, Font = Theme.F(9.5f), ForeColor = Theme.Fg, BackColor = Color.Transparent, AutoSize = true, MaximumSize = new Size(iw, 0), Location = new Point(12, iy), UseMnemonic = false };
				card.Controls.Add(m); iy += m.GetPreferredSize(new Size(iw, 0)).Height + 4;
			}
			if (!string.IsNullOrEmpty(n.Url))
			{
				string url = n.Url;
				var l = new LinkLabel { Text = "باز کردن لینک", Font = Theme.F(9f, FontStyle.Bold), LinkColor = Theme.Accent, ActiveLinkColor = Theme.Fg, BackColor = Color.Transparent, AutoSize = true, Location = new Point(12, iy) };
				l.LinkClicked += (s, e) => { try { System.Diagnostics.Process.Start(ArchUrl.For(url)); } catch { } };
				new ToolTip().SetToolTip(l, url);
				card.Controls.Add(l); iy += l.PreferredHeight + 2;
			}
			card.Height = iy + 10;
			box.Controls.Add(card); y += card.Height + 8;
		}
		var close = new Button { Text = "بستن", Bounds = new Rectangle(130, 426, 100, 32), FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface2, ForeColor = Theme.Fg, DialogResult = DialogResult.OK };
		close.FlatAppearance.BorderColor = Theme.Line;
		Controls.Add(close); AcceptButton = close; CancelButton = close;
	}
}

/// <summary>0.13.0-ui: UI preferences («حرکت کمتر», «رابط کلاسیک») in ui.txt, apart from settings.txt (whose line format other tests read).</summary>
internal static class OrbitPrefs
{
	internal static bool ReduceMotion, Classic;
	static string FilePath => Path.Combine(Paths.Root, "ui.txt");
	internal static void Load()
	{
		try { if (!File.Exists(FilePath)) return; var l = File.ReadAllLines(FilePath); ReduceMotion = l.Contains("motion=reduce"); Classic = l.Contains("ui=classic"); } catch { }
	}
	internal static void Save()
	{
		try { Directory.CreateDirectory(Paths.Root); File.WriteAllLines(FilePath, new[] { ReduceMotion ? "motion=reduce" : "motion=full", Classic ? "ui=classic" : "ui=orbit" }); } catch { }
	}
}
