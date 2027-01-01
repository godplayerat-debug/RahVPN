using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Rah;

/// <summary>
/// «مرورگرها» (owner item 3) on Windows: profile list + create/delete, and one window per open profile.
/// A window starts the profile's locked method as a standalone engine (Candidate.ForBrowser, own SOCKS port,
/// no system TUN), verifies the foreign exit through that proxy (BrowserPlan.JudgeOpen), then runs the runtime
/// leak self-test inside WebView2 (dead-proxy navigation must fail, in-browser trace must show the method exit,
/// WebRTC must not expose the baseline) — only then may a user page load. If the method drops while open, the
/// page is blanked and the engine stopped: never direct, never the system route. No WebView2 runtime = no
/// browser (never the user's system browser, which would leak identity and bypass the locked method).
/// </summary>
internal sealed class BrowsersForm : Form
{
	readonly Action<string> log;
	readonly ListBox list = new ListBox();
	readonly TextBox nameBox = new TextBox(), countryBox = new TextBox();
	readonly ComboBox methodBox = new ComboBox();
	readonly Label status = new Label();
	readonly Button openBtn = new Button(), deleteBtn = new Button(), createBtn = new Button(), changeBtn = new Button();
	List<BrowserProfile> profiles = new List<BrowserProfile>();

	internal BrowsersForm(Action<string> log)
	{
		this.log = log;
		Text = "مرورگرها"; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
		BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.F(10f);
		ClientSize = new Size(560, 520); MinimumSize = new Size(480, 440);
		StartPosition = FormStartPosition.CenterParent;

		var title = new Label { Text = "مرورگرها — هر مرورگر هویت، امضا و روش خارجی قفل‌شدهٔ خودش را دارد",
			AutoSize = false, Bounds = new Rectangle(16, 12, 528, 26), Font = Theme.F(11f, FontStyle.Bold) };
		Controls.Add(title);
		list.Bounds = new Rectangle(16, 46, 528, 150);
		list.BackColor = Theme.Surface; list.ForeColor = Theme.Fg; list.Font = Theme.F(10.5f);
		list.BorderStyle = BorderStyle.FixedSingle;
		list.SelectedIndexChanged += (s, e) => RefreshButtons();
		list.DoubleClick += (s, e) => OpenSelected();
		Controls.Add(list);

		openBtn.Text = "باز کردن"; openBtn.Bounds = new Rectangle(16, 206, 120, 36);
		deleteBtn.Text = "حذف مرورگر و هویتش"; deleteBtn.Bounds = new Rectangle(146, 206, 190, 36);
		foreach (var b in new[] { openBtn, deleteBtn, createBtn, changeBtn })
		{
			b.BackColor = Theme.Surface2; b.ForeColor = Theme.Fg; b.FlatStyle = FlatStyle.Flat;
			b.FlatAppearance.BorderColor = Theme.Line; b.Font = Theme.F(10f); b.Cursor = Cursors.Hand;
			Controls.Add(b);
		}
		openBtn.Click += (s, e) => OpenSelected();
		deleteBtn.Click += (s, e) => DeleteSelected();
		changeBtn.Text = "عوض کردن روش مرورگر انتخاب‌شده"; changeBtn.Bounds = new Rectangle(316, 206, 228, 36);
		changeBtn.Click += (s, e) => ChangeMethodSelected();

		var createTitle = new Label { Text = "مرورگر تازه (روش بعداً فقط با تأیید شما عوض می‌شود)",
			AutoSize = false, Bounds = new Rectangle(16, 258, 528, 24), Font = Theme.F(10.5f, FontStyle.Bold) };
		Controls.Add(createTitle);
		AddLabel("نام:", 16, 292); nameBox.Bounds = new Rectangle(90, 288, 180, 28);
		AddLabel("روش:", 286, 292); methodBox.Bounds = new Rectangle(340, 288, 204, 28);
		methodBox.DropDownStyle = ComboBoxStyle.DropDownList;
		methodBox.Items.AddRange(BrowserPlan.Methods.Select(m => (object)m.Title).ToArray());
		methodBox.SelectedIndex = 3; // Tor: no account needed
		methodBox.SelectedIndexChanged += (s, e) => RefreshCountry();
		AddLabel("کشور خروج (دوحرفی، خالی = خودکار همان روش):", 16, 330);
		countryBox.Bounds = new Rectangle(330, 326, 70, 28); countryBox.MaxLength = 2;
		countryBox.CharacterCasing = CharacterCasing.Upper;
		foreach (var t in new[] { nameBox, countryBox })
		{
			t.BackColor = Theme.Surface; t.ForeColor = Theme.Fg; t.Font = Theme.F(10.5f);
			t.BorderStyle = BorderStyle.FixedSingle; Controls.Add(t);
		}
		methodBox.BackColor = Theme.Surface; methodBox.ForeColor = Theme.Fg; methodBox.Font = Theme.F(10.5f);
		Controls.Add(methodBox);
		createBtn.Text = "ساختن مرورگر"; createBtn.Bounds = new Rectangle(416, 322, 128, 36);
		createBtn.Click += (s, e) => CreateProfile();

		status.Bounds = new Rectangle(16, 370, 528, 64); status.AutoSize = false;
		status.ForeColor = Theme.Amber; status.Font = Theme.F(9.5f);
		Controls.Add(status);
		var notes = new Label
		{
			Text = string.Join("\n", BrowserPlan.UnprovenNotes.Select(n => "• " + n)),
			AutoSize = false, Bounds = new Rectangle(16, 440, 528, 72),
			ForeColor = Theme.Dim, Font = Theme.F(8.5f),
		};
		Controls.Add(notes);
		RefreshCountry();
		Reload();
	}

	void AddLabel(string text, int x, int y)
		=> Controls.Add(new Label { Text = text, AutoSize = true, Location = new Point(x, y + 4), ForeColor = Theme.Dim });

	BrowserProfile Selected => list.SelectedIndex >= 0 && list.SelectedIndex < profiles.Count
		? profiles[list.SelectedIndex] : null;

	void RefreshCountry()
	{
		var m = BrowserPlan.Methods[Math.Max(0, methodBox.SelectedIndex)];
		bool can = BrowserPlan.CountryLockable(m.Id);
		countryBox.Enabled = can;
		if (!can) countryBox.Text = "";
	}

	void Reload()
	{
		profiles = BrowserStore.Load(out var problems);
		list.Items.Clear();
		foreach (var p in profiles)
		{
			var m = BrowserPlan.MethodOf(p.Method);
			string ready = BrowserStore.NotReadyReason(p);
			list.Items.Add(p.Name + " — " + (m?.Title ?? p.Method)
				+ (p.Country.Length == 2 ? " (" + p.Country + ")" : "")
				+ (BrowserWindowForm.IsOpen(p.Id) ? " • باز است" : "")
				+ (ready.Length > 0 ? " • " + ready : ""));
		}
		if (problems.Count > 0) status.Text = string.Join("\n", problems);
		else if (profiles.Count == 0) status.Text = "هنوز مرورگری ساخته نشده است.";
		RefreshButtons();
	}

	void RefreshButtons()
	{
		var p = Selected;
		// owner rule: only the open button of an unconfigured account method greys, with the reason shown
		string ready = p == null ? "پروفایل نیست" : BrowserStore.NotReadyReason(p);
		openBtn.Enabled = p != null && ready.Length == 0;
		deleteBtn.Enabled = p != null;
		if (p != null && ready.Length > 0) status.Text = ready;
	}

	void ChangeMethodSelected()
	{
		var p = Selected; if (p == null) return;
		if (BrowserWindowForm.IsOpen(p.Id)) { status.Text = "اول این مرورگر را ببندید، بعد روشش را عوض کنید."; return; }
		var m = BrowserPlan.Methods[Math.Max(0, methodBox.SelectedIndex)];
		if (m.Id == p.Method) { status.Text = "روش تازه را از فهرست «روش» انتخاب کنید."; return; }
		var old = BrowserPlan.MethodOf(p.Method);
		if (MessageBox.Show(this, "روش مرورگر «" + p.Name + "» از «" + (old?.Title ?? p.Method) + "» به «" + m.Title + "» عوض شود؟\nهویت و کوکی‌هایش می‌مانند؛ خروجی از این به بعد با روش تازه است.", "تأیید عوض کردن روش مرورگر", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
		if (!BrowserStore.ChangeMethod(p, m.Id, countryBox.Text.Trim(), out var why)) { status.Text = why; return; }
		log?.Invoke("روش مرورگر «" + p.Name + "» با تأیید کاربر به " + m.Title + " عوض شد"); Reload();
	}
	void CreateProfile()
	{
		var m = BrowserPlan.Methods[Math.Max(0, methodBox.SelectedIndex)];
		string name = nameBox.Text.Trim();
		if (name.Length == 0) name = m.Title + " " + (profiles.Count + 1);
		if (!BrowserStore.Create(name, m.Id, countryBox.Text.Trim(), out var p, out var why))
		{ status.Text = why; return; }
		log?.Invoke("مرورگر «" + p.Name + "» ساخته شد (روش قفل‌شده: " + m.Title
			+ (p.Country.Length == 2 ? "، کشور " + p.Country : "") + ")");
		nameBox.Text = ""; countryBox.Text = "";
		Reload();
		list.SelectedIndex = profiles.FindIndex(x => x.Id == p.Id);
	}

	void OpenSelected()
	{
		var p = Selected;
		if (p == null) return;
		string ready = BrowserStore.NotReadyReason(p);
		if (ready.Length > 0) { status.Text = ready; return; }
		BrowserWindowForm.Open(p, log);
		Reload();
	}

	void DeleteSelected()
	{
		var p = Selected;
		if (p == null) return;
		if (MessageBox.Show(this, "مرورگر «" + p.Name + "» و همهٔ هویتش (کوکی، کش، تاریخچه، ورودها) حذف شود؟",
			"حذف مرورگر", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
		BrowserWindowForm.CloseProfile(p.Id); // close-browser, stop-locked-method (DeleteSteps order)
		if (!BrowserStore.Delete(p, out var why)) status.Text = why;
		else { status.Text = "مرورگر «" + p.Name + "» حذف شد."; log?.Invoke("مرورگر «" + p.Name + "» و هویتش حذف شد"); }
		Reload();
	}
}

/// <summary>One open browser profile: standalone locked-method engine + WebView2 identity folder.</summary>
internal sealed class BrowserWindowForm : Form
{
	static readonly Dictionary<string, BrowserWindowForm> OpenWindows = new Dictionary<string, BrowserWindowForm>();
	internal static bool IsOpen(string id) => OpenWindows.ContainsKey(id);
	internal static void CloseProfile(string id)
	{ if (OpenWindows.TryGetValue(id, out var f)) f.Close(); }

	internal static void Open(BrowserProfile p, Action<string> log)
	{
		if (OpenWindows.TryGetValue(p.Id, out var existing))
		{ existing.Activate(); return; }
		var f = new BrowserWindowForm(p, log);
		OpenWindows[p.Id] = f;
		f.FormClosed += (s, e) => OpenWindows.Remove(p.Id);
		f.Show();
	}

	readonly BrowserProfile profile;
	readonly Action<string> log;
	readonly TextBox address = new TextBox();
	readonly Label status = new Label();
	readonly Label placeholder = new Label(); // E132: never a blank/black window while the method starts
	readonly Button backBtn = new Button(), fwdBtn = new Button(), reloadBtn = new Button(), goBtn = new Button(), homeBtn = new Button(), newTabBtn = new Button(), starBtn = new Button(), histBtn = new Button(), dlBtn = new Button();
	readonly TabControl tabs = new TabControl();
	readonly List<WebView2> tabViews = new List<WebView2>();
	CoreWebView2Environment browserEnv; BrowserFingerprint fp;
	string exitCountry, exitTimezone;
	// host-armed internal-home navigations (NavigateToString / back / forward to the home entry), per tab;
	// consumed by the first navigation that follows, stale after 15 s — see BrowserPlan.DecideNavigation
	readonly Dictionary<CoreWebView2, DateTime> pendingHome = new Dictionary<CoreWebView2, DateTime>();
	readonly HashSet<CoreWebView2> homeTabs = new HashSet<CoreWebView2>();
	WebView2 web;
	Candidate engine;
	int port;
	string baselineIp;
	bool healthy, closing;
	CancellationTokenSource cts = new CancellationTokenSource();
	System.Windows.Forms.Timer watchdog;
	int probeTick;

	BrowserWindowForm(BrowserProfile p, Action<string> log)
	{
		profile = p; this.log = log;
		var m = BrowserPlan.MethodOf(p.Method);
		Text = p.Name + " — " + (m?.Title ?? p.Method) + (p.Country.Length == 2 ? " (" + p.Country + ")" : "");
		RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
		BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.F(10f);
		ClientSize = new Size(1100, 760); MinimumSize = new Size(640, 480);
		StartPosition = FormStartPosition.CenterScreen;

		backBtn.Text = "›"; fwdBtn.Text = "‹"; reloadBtn.Text = "⟳"; goBtn.Text = "برو"; homeBtn.Text = "⌂";
		backBtn.Bounds = new Rectangle(12, 8, 36, 32); fwdBtn.Bounds = new Rectangle(52, 8, 36, 32);
		reloadBtn.Bounds = new Rectangle(92, 8, 36, 32); goBtn.Bounds = new Rectangle(1040, 8, 48, 32);
		goBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
		homeBtn.Bounds = new Rectangle(760, 8, 36, 32); homeBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
		starBtn.Text = "☆"; histBtn.Text = "تاریخچه"; dlBtn.Text = "دانلودها"; newTabBtn.Text = "+ تب";
		starBtn.Bounds = new Rectangle(800, 8, 36, 32); histBtn.Bounds = new Rectangle(840, 8, 84, 32);
		dlBtn.Bounds = new Rectangle(928, 8, 68, 32); newTabBtn.Bounds = new Rectangle(12, 72, 64, 28);
		foreach (var b in new[] { starBtn, histBtn, dlBtn }) b.Anchor = AnchorStyles.Top | AnchorStyles.Right;
		foreach (var b in new[] { backBtn, fwdBtn, reloadBtn, goBtn, homeBtn, starBtn, histBtn, dlBtn, newTabBtn })
		{
			b.BackColor = Theme.Surface2; b.ForeColor = Theme.Fg; b.FlatStyle = FlatStyle.Flat;
			b.FlatAppearance.BorderColor = Theme.Line; b.Cursor = Cursors.Hand; b.Enabled = false;
			Controls.Add(b);
		}
		address.Bounds = new Rectangle(136, 8, 616, 32);
		address.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
		address.BackColor = Theme.Surface; address.ForeColor = Theme.Fg; address.Font = Theme.F(10.5f);
		address.BorderStyle = BorderStyle.FixedSingle; address.RightToLeft = RightToLeft.No;
		address.Enabled = false;
		address.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Navigate(address.Text); } };
		Controls.Add(address);
		status.Bounds = new Rectangle(12, 46, 1076, 24); status.AutoSize = false;
		status.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
		status.ForeColor = Theme.Amber; status.Font = Theme.F(9.5f);
		Controls.Add(status);
		placeholder.Bounds = new Rectangle(12, 110, 1076, 300); placeholder.AutoSize = false;
		placeholder.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
		placeholder.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
		placeholder.ForeColor = Theme.Fg; placeholder.Font = Theme.F(14f, FontStyle.Bold);
		placeholder.Text = "در حال بالا آمدن روش این مرورگر…\nتا خروجی ثابت نشود هیچ صفحه‌ای باز نمی‌شود.";
		Controls.Add(placeholder); placeholder.BringToFront();
		backBtn.Click += (s, e) => { if (healthy && web?.CoreWebView2?.CanGoBack == true) { ArmPendingHome(web.CoreWebView2); web.CoreWebView2.GoBack(); } };
		fwdBtn.Click += (s, e) => { if (healthy && web?.CoreWebView2?.CanGoForward == true) { ArmPendingHome(web.CoreWebView2); web.CoreWebView2.GoForward(); } };
		reloadBtn.Click += (s, e) => { if (!healthy || web?.CoreWebView2 == null) return; if (homeTabs.Contains(web.CoreWebView2)) ShowHome(web.CoreWebView2); else web.CoreWebView2.Reload(); };
		goBtn.Click += (s, e) => Navigate(address.Text);
		homeBtn.Click += (s, e) => ShowHome(web?.CoreWebView2);
		newTabBtn.Click += async (s, e) => { if (healthy) await NewTabAsync(null); };
		starBtn.Click += (s, e) => ToggleBookmark();
		histBtn.Click += (s, e) => ShowListMenu(histBtn, "history.txt", true);
		dlBtn.Click += (s, e) => ShowDownloads();
		tabs.Bounds = new Rectangle(84, 72, 1004, 28); tabs.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
		tabs.RightToLeft = RightToLeft.No; Controls.Add(tabs);
		tabs.SelectedIndexChanged += (s, e) => { if (tabs.SelectedIndex >= 0 && tabs.SelectedIndex < tabViews.Count) { web = tabViews[tabs.SelectedIndex]; ShowActive(); address.Text = BrowserPlan.AddressDisplay(web.CoreWebView2?.Source, web.CoreWebView2 != null && homeTabs.Contains(web.CoreWebView2)); RefreshStar(); } };
		tabs.DoubleClick += (s, e) => CloseTab(tabs.SelectedIndex);

		Shown += async (s, e) => await StartAsync();
		FormClosing += (s, e) => Shutdown();
	}

	void Say(string text, bool bad = false)
	{
		if (closing) return;
		status.Text = text;
		status.ForeColor = bad ? Theme.Red : Theme.Amber;
		if (!healthy) { placeholder.Text = text; placeholder.ForeColor = bad ? Theme.Red : Theme.Fg; }
		log?.Invoke("مرورگر «" + profile.Name + "»: " + text);
	}

	async Task StartAsync()
	{
		var openSw = System.Diagnostics.Stopwatch.StartNew(); // debug 5b: ONE 240s deadline for engine + leak gate
		try
		{
			port = BrowserStore.AllocatePort(OpenWindows.Values.Select(f => f.port).ToList());
			if (port == 0) { Say("پورت آزاد برای موتور مرورگر پیدا نشد؛ مرورگر باز نمی‌شود", true); return; }
			// baseline exit without the profile proxy (real IP, or the system VPN/TUN exit when one is up)
			var baselineTask = Trace.DirectAsync(6000);
			engine = Candidate.ForBrowser(profile, port);
			if (engine == null) { Say("روش قفل‌شدهٔ این مرورگر شناخته‌شده نیست؛ باز نمی‌شود", true); return; }
			Say("روش «" + BrowserPlan.MethodOf(profile.Method).Title + "» در حال بالا آمدن است؛ مرورگر هنوز ساخته نشده…");
			var runTask = Task.Run(() => engine.RunAsync(cts.Token));
			while (!runTask.IsCompleted && !closing)
			{
				if (BrowserPlan.OpenStageTimeoutMs(openSw.ElapsedMilliseconds, 1) == 0) { try { cts.Cancel(); } catch { } break; }
				if (engine.Stage != null) status.Text = engine.Stage + "…";
				await Task.Delay(500);
			}
			if (!runTask.IsCompleted)
			{
				var done = await Task.WhenAny(runTask, Task.Delay(10000));
				if (done != runTask) { Say($"روش این مرورگر در {BrowserPlan.OpenDeadlineSec} ثانیه بالا نیامد — مرورگر باز نشد", true); ShutdownEngine(); return; }
			}
			bool up = await runTask;
			var baseline = await baselineTask;
			baselineIp = baseline?.Ip;
			if (closing) return;
			if (!up)
			{
				Say("روش این مرورگر بالا نیامد" + (engine.Why != null ? ": " + engine.Why : "") + " — مرورگر باز نشد", true);
				ShutdownEngine();
				return;
			}
			var facts = Facts(engine.Trace);
			var verdict = BrowserPlan.JudgeOpen(profile, facts);
			if (!verdict.Allowed) { Say(verdict.ReasonFa, true); ShutdownEngine(); return; }
			Say("خروجی روش ثابت شد (" + BrowserPlan.ExitCountryDisplay(facts.ExitCountry) + ")؛ آزمون نشت داخل مرورگر…");
			var leak = await LeakTestAsync(facts, openSw); // debug 5b: leak stage shares the same deadline, no fresh budget
			if (closing) return;
			if (BrowserPlan.OpenStageTimeoutMs(openSw.ElapsedMilliseconds, 1) == 0)
			{ Say($"مرورگر در {BrowserPlan.OpenDeadlineSec} ثانیه (موتور + آزمون نشت) آماده نشد — باز نشد", true); ShutdownEngine(); return; }
			var leakVerdict = BrowserPlan.JudgeLeakTest(profile, leak);
			if (!leakVerdict.Allowed)
			{
				Say(leakVerdict.ReasonFa, true);
				ShutdownEngine();
				return;
			}
			healthy = true; placeholder.Visible = false;
			exitCountry = leak.LiveExitCountry;
			exitTimezone = BrowserPlan.TimezoneFor(exitCountry);
			Say("متصل از روش «" + BrowserPlan.MethodOf(profile.Method).Title + "» — خروجی " + BrowserPlan.ExitCountryDisplay(exitCountry) + "؛ مرورگر داخل RahVPN آماده است");
			// first VISIBLE tab, created only now: its first document is the internal home page.
			// The leak-test trace ran in a separate covered control, so it is neither on screen nor in Back history.
			await NewTabAsync(null);
			if (closing) return;
			address.Enabled = true;
			foreach (var b in new[] { backBtn, fwdBtn, reloadBtn, goBtn, homeBtn, starBtn, histBtn, dlBtn, newTabBtn }) b.Enabled = true;
			StartWatchdog();
		}
		catch (Exception ex)
		{
			healthy = false;
			Say("مرورگر باز نشد: " + ex.GetType().Name + " — " + ex.Message, true);
			ShutdownEngine();
		}
	}

	BrowserFacts Facts(Trace t) => new BrowserFacts
	{
		MethodConfigured = BrowserStore.MethodConfigured(profile),
		MethodUp = engine != null && engine.EngineAlive,
		ProxyListening = Listening(port),
		RemoteDns = true, // SOCKS5 hostname form: the engine resolves names, never this machine
		ProxyPort = port,
		ExitIp = t?.Ip, ExitCountry = t?.Loc, BaselineIp = baselineIp,
		SystemVpnUp = NetWatch.ForeignVpnName() != null,
	};

	static bool Listening(int p)
	{
		try { using var c = new TcpClient(); c.Connect("127.0.0.1", p); return true; }
		catch { return false; }
	}

	/// <summary>Runtime leak self-test in the real WebView2: (1) a dead-proxy environment must fail to load the
	/// trace page (no direct fallback, local DNS killed by host-resolver-rules), (2) the live environment must
	/// load it through the profile proxy and show the method exit, (3) WebRTC candidates must expose nothing.</summary>
	async Task<BrowserPlan.BrowserLeakFacts> LeakTestAsync(BrowserFacts facts, System.Diagnostics.Stopwatch openSw)
	{
		int Cap(int ms) => (int)BrowserPlan.OpenStageTimeoutMs(openSw.ElapsedMilliseconds, ms); // debug 5b
		async Task<T> Within<T>(Task<T> t, int ms)
		{ var done = await Task.WhenAny(t, Task.Delay(Math.Max(1, Cap(ms)))); return done == t ? await t : default(T); }

		async Task<bool> Ensure(WebView2 w, CoreWebView2Environment e) { await w.EnsureCoreWebView2Async(e); return true; }
		var leak = new BrowserPlan.BrowserLeakFacts { BaselineIp = baselineIp };
		string identity = BrowserStore.IdentityPath(profile);
		Directory.CreateDirectory(identity);

		// (1) dead proxy
		int deadPort = port + 19;
		using (var dead = new WebView2 { Bounds = new Rectangle(0, 76, 10, 10), Visible = false })
		{
			Controls.Add(dead);
			var deadEnv = await Within(CoreWebView2Environment.CreateAsync(null,
				Path.Combine(identity, "leaktest"),
				new CoreWebView2EnvironmentOptions(BrowserPlan.WebView2Args(deadPort))), 30000);
			if (deadEnv == null) { Controls.Remove(dead); return leak; } // deadline spent: leak gate unproven, stays closed
			if (!await Within(Ensure(dead, deadEnv), 30000))
			{ Controls.Remove(dead); return leak; }
			bool? ok = Cap(12000) == 0 ? null : await NavigateAndWait(dead.CoreWebView2, BrowserPlan.TraceUrl, Cap(12000));
			leak.DeadProxyFailed = ok != true;
			Controls.Remove(dead);
		}
		if (!leak.DeadProxyFailed) return leak;

		// (2) live proxy: a SEPARATE control under an opaque cover — never a tab, never visible, and
		// disposed before the first visible tab exists, so the raw trace (exit IP) cannot be seen or
		// reached with Back. It keeps the real size/visibility Chromium had before, so timers/WebRTC
		// behave exactly as in the previously field-run test; only the user's view of it is removed.
		fp = BrowserPlan.Fingerprint(profile);
		var leakView = new WebView2 { Bounds = new Rectangle(0, 104, ClientSize.Width, ClientSize.Height - 104),
			Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
			RightToLeft = RightToLeft.No };
		var cover = new Panel { Bounds = leakView.Bounds, Anchor = leakView.Anchor, BackColor = Theme.Bg };
		cover.Controls.Add(new Label { Text = "آزمون نشت در حال انجام است؛ صفحهٔ آزمون نمایش داده نمی‌شود…",
			AutoSize = false, Bounds = new Rectangle(24, 24, 720, 32), ForeColor = Theme.Amber,
			Font = Theme.F(11f), TextAlign = ContentAlignment.MiddleLeft });
		Controls.Add(leakView); Controls.Add(cover); cover.BringToFront();
		try
		{
			var env = await Within(CoreWebView2Environment.CreateAsync(null, identity,
				new CoreWebView2EnvironmentOptions(BrowserPlan.WebView2Args(port))
				{ Language = fp.Language.Split(',')[0].Trim() }), 30000);
			browserEnv = env; if (env == null) return leak;
			if (!await Within(Ensure(leakView, env), 30000)) return leak;
			cover.BringToFront(); // creating the CoreWebView2 HWND must not raise the trace above the cover
			var cw = leakView.CoreWebView2;
			cw.Settings.UserAgent = fp.UserAgent;
			cw.Settings.AreDevToolsEnabled = false;
			cw.Settings.IsStatusBarEnabled = false;
			cw.Settings.IsPasswordAutosaveEnabled = false;
			cw.Settings.IsGeneralAutofillEnabled = false;
			if (await Within(cw.AddScriptToExecuteOnDocumentCreatedAsync(BrowserPlan.NavigatorScript(fp)), 10000) == null && Cap(1) == 0) return leak;
			cw.NavigationStarting += OnLeakNavigationStarting;
			cw.FrameNavigationStarting += OnLeakNavigationStarting;
			cw.NewWindowRequested += (s, e) => { e.Handled = true; };
			cw.PermissionRequested += (s, e) => e.State = CoreWebView2PermissionState.Deny;
			cw.DownloadStarting += (s, e) => { e.Cancel = true; };

			bool? liveOk = Cap(30000) == 0 ? null : await NavigateAndWait(cw, BrowserPlan.TraceUrl, Cap(30000));
			if (liveOk == true)
			{
				string body = await Within(cw.ExecuteScriptAsync("document.body ? document.body.innerText : ''"), 10000);
				var t = Trace.Parse(Unquote(body));
				leak.LiveExitIp = t?.Ip; leak.LiveExitCountry = t?.Loc; // IP stays internal; UI shows country only
			}
			// (3) WebRTC candidates on the https trace page (timezone override goes on visible tabs, NewTabAsync)
			await Within(cw.ExecuteScriptAsync(BrowserPlan.WebRtcProbeScript), 10000);
			for (int i = 0; i < 24 && !closing && Cap(1) > 0; i++)
			{
				await Task.Delay(Math.Max(1, Cap(500)));
				string r = Unquote(await Within(cw.ExecuteScriptAsync("window.__rahLeak || ''"), 5000));
				if (string.IsNullOrEmpty(r)) continue;
				leak.WebRtcChecked = true;
				leak.WebRtcCandidates = r.Trim('[', ']')
					.Split(new[] { "\",\"" }, StringSplitOptions.RemoveEmptyEntries)
					.Select(x => x.Trim('"')).Where(x => x.Length > 0).ToArray();
				break;
			}
			return leak;
		}
		finally
		{
			Controls.Remove(cover); Controls.Remove(leakView);
			try { cover.Dispose(); } catch { }
			try { leakView.Dispose(); } catch { }
		}
	}

	/// <summary>Leak-test control only: the trace page (and blank) may load, nothing else, silently.</summary>
	void OnLeakNavigationStarting(object s, CoreWebView2NavigationStartingEventArgs e)
	{
		if (e.Uri == "about:blank") return;
		if (e.Uri != null && e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
			&& BrowserPlan.IsTraceUrl(e.Uri)) return;
		e.Cancel = true;
	}

	static string Unquote(string json)
	{
		if (string.IsNullOrEmpty(json) || json == "null") return "";
		try { return System.Text.RegularExpressions.Regex.Unescape(json.Trim().Trim('"')); }
		catch { return json.Trim().Trim('"'); }
	}

	static async Task<bool?> NavigateAndWait(CoreWebView2 cw, string url, int timeoutMs)
	{
		var tcs = new TaskCompletionSource<bool?>();
		void Handler(object s, CoreWebView2NavigationCompletedEventArgs e) => tcs.TrySetResult(e.IsSuccess);
		cw.NavigationCompleted += Handler;
		try
		{
			cw.Navigate(url);
			var done = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
			return done == tcs.Task ? await tcs.Task : (bool?)null;
		}
		finally { cw.NavigationCompleted -= Handler; }
	}

	void ArmPendingHome(CoreWebView2 cw) { if (cw != null) pendingHome[cw] = DateTime.UtcNow; }

	/// <summary>Render the internal home page in a tab. Arms the one host-initiated internal navigation
	/// first — without that, the http/https gate cancels NavigateToString and whatever page was showing
	/// (the field screenshot's raw trace) stays on screen with «فقط نشانی http/https باز می‌شود».</summary>
	void ShowHome(CoreWebView2 cw)
	{
		if (!healthy || cw == null) return;
		ArmPendingHome(cw);
		homeTabs.Add(cw);
		cw.NavigateToString(StartPage());
		if (web?.CoreWebView2 == cw) address.Text = "";
		RefreshStar();
	}

	bool PendingHomeFresh(CoreWebView2 cw)
	{
		if (cw == null || !pendingHome.TryGetValue(cw, out var at)) return false;
		if ((DateTime.UtcNow - at).TotalSeconds <= 15) return true;
		pendingHome.Remove(cw);
		return false;
	}

	void OnNavigationStarting(object s, CoreWebView2NavigationStartingEventArgs e)
	{
		var cw = (CoreWebView2)s;
		var d = BrowserPlan.DecideNavigation(healthy, e.Uri, PendingHomeFresh(cw));
		pendingHome.Remove(cw); // consumed by this navigation, or superseded by it — never carries over
		if (d == BrowserPlan.BrowserNavDecision.AllowInternalHome)
		{
			homeTabs.Add(cw);
			if (web?.CoreWebView2 == cw) address.Text = "";
			return;
		}
		if (d == BrowserPlan.BrowserNavDecision.AllowBlank)
		{
			if (healthy) homeTabs.Add(cw); else homeTabs.Remove(cw); // back-to-home entry, or fail-closed blanking
			return;
		}
		if (d == BrowserPlan.BrowserNavDecision.AllowPublic) { homeTabs.Remove(cw); return; }
		e.Cancel = true;
		if (healthy) Say(BrowserPlan.JudgeNavigation(true, e.Uri).ReasonFa, true);
	}

	/// <summary>Embedded frames: public http(s) only — a frame must not show the trace either.
	/// blank/srcdoc/data frames supplied by the page itself carry no navigation of their own.</summary>
	void OnFrameNavigationStarting(object s, CoreWebView2NavigationStartingEventArgs e)
	{
		if (!string.IsNullOrEmpty(e.Uri) && BrowserPlan.IsInternalHomeUri(e.Uri)
			&& !e.Uri.Equals(BrowserPlan.InternalHomeUrl, StringComparison.OrdinalIgnoreCase)) return;
		if (BrowserPlan.DecideNavigation(healthy, e.Uri, false) != BrowserPlan.BrowserNavDecision.AllowPublic)
			e.Cancel = true;
	}

	void OnSourceChanged(CoreWebView2 cw)
	{
		if (!healthy || web?.CoreWebView2 != cw) return;
		address.Text = BrowserPlan.AddressDisplay(cw.Source, homeTabs.Contains(cw));
		RefreshStar();
	}

	void OnNavigationCompleted(CoreWebView2 cw, bool success)
	{
		// only the home document itself disarms: a superseded page completing after ShowHome/Back armed
		// the pending home navigation must not cancel it (that was the field bug's shape)
		if (BrowserPlan.IsInternalHomeUri(cw.Source)) pendingHome.Remove(cw);
		if (healthy && success) RecordHistory(cw.Source);
		UpdateTabTitle(cw);
		RefreshStar();
	}

	void RefreshStar()
	{
		string u = web?.CoreWebView2?.Source;
		starBtn.Text = healthy && BrowserPlan.IsRecordableUrl(u) && ReadLines("bookmarks.txt", int.MaxValue).Contains(u) ? "★" : "☆";
	}

	async void OnNewWindowRequested(object s, CoreWebView2NewWindowRequestedEventArgs e)
	{
		// Popup with opener (login flows): hand WebView2 the new tab itself, do not navigate it ourselves.
		bool blank = string.IsNullOrEmpty(e.Uri) || e.Uri == "about:blank";
		if (!healthy || (!blank && !BrowserPlan.JudgeNavigation(true, e.Uri).Allowed))
		{ e.Handled = true; Say(BrowserPlan.JudgeNavigation(true, e.Uri).ReasonFa, true); return; }
		var deferral = e.GetDeferral();
		try { var cw = await NewTabAsync(null, popup: true); if (cw != null) { e.NewWindow = cw; e.Handled = true; } }
		catch { e.Handled = true; }
		finally { deferral.Complete(); }
	}

	void OnDownloadStarting(object s, CoreWebView2DownloadStartingEventArgs e)
	{
		try
		{
			// proactive A: a download is judged like a navigation; never ship it unjudged, never overwrite.
			if (!healthy || !BrowserPlan.JudgeNavigation(true, e.DownloadOperation?.Uri).Allowed)
			{ e.Cancel = true; Say("دانلود به نشانی نامجاز انجام نمی‌شود", true); return; }
			string dir = Path.Combine(BrowserStore.IdentityPath(profile), "Downloads");
			Directory.CreateDirectory(dir);
			string name = BrowserPlan.UniqueDownloadName(Path.GetFileName(e.ResultFilePath),
				Directory.GetFiles(dir).Select(Path.GetFileName).ToArray());
			e.ResultFilePath = Path.Combine(dir, name);
			e.Handled = true;
			log?.Invoke("مرورگر «" + profile.Name + "»: دانلود در پوشهٔ هویت خودش ذخیره می‌شود (" + name + ")");
		}
		catch { e.Cancel = true; }
	}

	void Navigate(string text)
	{
		if (!healthy || web?.CoreWebView2 == null) return;
		string u = BrowserPlan.NormalizeAddress(text);
		if (u == BrowserPlan.InternalHomeUrl) { ShowHome(web.CoreWebView2); return; }
		var v = BrowserPlan.JudgeNavigation(true, u);
		if (!v.Allowed) { Say(v.ReasonFa, true); return; }
		web.CoreWebView2.Navigate(u);
	}

	void StartWatchdog()
	{
		watchdog = new System.Windows.Forms.Timer { Interval = 1000 };
		watchdog.Tick += async (s, e) =>
		{
			if (closing || !healthy) return;
			if (engine == null || !engine.EngineAlive)
			{ FailClosed("روش این مرورگر افتاد؛ مرورگر بسته شد تا هیچ داده‌ای مستقیم نرود"); return; }
			if (++probeTick < 20) return;
			probeTick = 0;
			var t = await Trace.ViaSocksAsync(port, 7000, CancellationToken.None);
			if (closing || !healthy) return;
			var v = BrowserPlan.JudgeWhileOpen(profile, Facts(t));
			if (!v.Allowed) FailClosed(v.ReasonFa);
		};
		watchdog.Start();
	}

	/// <summary>Fail closed: blank the page first, then stop the engine. No direct fallback, ever.</summary>
	void FailClosed(string reason)
	{
		if (closing) return;
		healthy = false;
		pendingHome.Clear(); homeTabs.Clear();
		address.Text = ""; address.Enabled = false;
		starBtn.Text = "☆"; histBtn.Text = "تاریخچه"; dlBtn.Text = "دانلودها"; newTabBtn.Text = "+ تب";
		starBtn.Bounds = new Rectangle(800, 8, 36, 32); histBtn.Bounds = new Rectangle(840, 8, 84, 32);
		dlBtn.Bounds = new Rectangle(928, 8, 68, 32); newTabBtn.Bounds = new Rectangle(12, 72, 64, 28);
		foreach (var b in new[] { starBtn, histBtn, dlBtn }) b.Anchor = AnchorStyles.Top | AnchorStyles.Right;
		foreach (var b in new[] { backBtn, fwdBtn, reloadBtn, goBtn, homeBtn, starBtn, histBtn, dlBtn, newTabBtn }) b.Enabled = false;
		foreach (var v in tabViews) try { v.CoreWebView2?.Navigate("about:blank"); } catch { }
		Say(reason, true);
		ShutdownEngine();
	}

	void ShutdownEngine()
	{
				try { cts.Cancel(); } catch { }
		var e = engine; engine = null;
		if (e != null) Task.Run(() => { try { e.Dispose(); } catch { } });
	}

	void Shutdown()
	{
		closing = true;
		healthy = false;
		pendingHome.Clear(); homeTabs.Clear();
		watchdog?.Stop(); watchdog?.Dispose();
		ShutdownEngine();
		foreach (var v in tabViews) try { v.Dispose(); } catch { }
	}

	string StartPage() => BrowserPlan.EmbeddedHomeHtml(profile.Name, BrowserPlan.MethodOf(profile.Method)?.Title ?? profile.Method, exitCountry, ReadLines("bookmarks.txt"), ReadLines("history.txt"));
	string IdentityFile(string n) => Path.Combine(BrowserStore.IdentityPath(profile), n);
	string[] ReadLines(string n, int take = 12) { try { return File.Exists(IdentityFile(n)) ? File.ReadAllLines(IdentityFile(n)).Where(x => x.Length > 0).Reverse().Take(take).ToArray() : new string[0]; } catch { return new string[0]; } }
	void RecordHistory(string u) { if (!BrowserPlan.IsRecordableUrl(u)) return; try { File.AppendAllText(IdentityFile("history.txt"), u + "\n"); } catch { } }
	void ToggleBookmark() { string u = web?.CoreWebView2?.Source; if (!healthy || !BrowserPlan.IsRecordableUrl(u)) return; var all = ReadLines("bookmarks.txt", int.MaxValue).Where(x => BrowserPlan.IsRecordableUrl(x)).ToList(); if (all.Contains(u)) { all.Remove(u); Say("نشانک حذف شد"); } else { all.Insert(0, u); Say("نشانک اضافه شد"); } try { File.WriteAllLines(IdentityFile("bookmarks.txt"), all.AsEnumerable().Reverse()); } catch { } RefreshStar(); }
	void ShowListMenu(Button b, string file, bool history)
	{ var menu = new ContextMenuStrip(); var items = ReadLines(file).Where(u => BrowserPlan.IsRecordableUrl(u)).ToArray(); if (items.Length == 0) menu.Items.Add("خالی است").Enabled = false;
	  foreach (string u in items) { var it = menu.Items.Add(u.Length > 80 ? u.Substring(0, 80) + "…" : u); it.Click += (s, e) => Navigate(u); }
	  if (history && items.Length > 0) { menu.Items.Add(new ToolStripSeparator()); var c = menu.Items.Add("پاک کردن تاریخچه"); c.Click += (s, e) => { try { File.Delete(IdentityFile(file)); } catch { } }; }
	  menu.Show(b, new Point(0, b.Height)); }
	void ShowDownloads() { string dir = Path.Combine(BrowserStore.IdentityPath(profile), "Downloads"); Directory.CreateDirectory(dir); var menu = new ContextMenuStrip(); var files = Directory.GetFiles(dir).OrderByDescending(File.GetLastWriteTime).Take(12).ToArray(); if (files.Length == 0) menu.Items.Add("دانلودی نیست").Enabled = false; foreach (string f in files) menu.Items.Add(Path.GetFileName(f)).Enabled = false; menu.Show(dlBtn, new Point(0, dlBtn.Height)); }
	void ShowActive() { foreach (var v in tabViews) v.Visible = v == web; if (web != null) web.BringToFront(); }
	void UpdateTabTitle(CoreWebView2 cw) { int i = tabViews.FindIndex(v => v.CoreWebView2 == cw); if (i >= 0 && i < tabs.TabPages.Count) { string t = cw.DocumentTitle; tabs.TabPages[i].Text = homeTabs.Contains(cw) ? "خانه" : string.IsNullOrEmpty(t) ? "تب" : (t.Length > 24 ? t.Substring(0, 24) + "…" : t); } }
	void CloseTab(int i) { if (i < 0 || tabViews.Count <= 1) return; var v = tabViews[i]; if (v.CoreWebView2 != null) { pendingHome.Remove(v.CoreWebView2); homeTabs.Remove(v.CoreWebView2); } tabViews.RemoveAt(i); tabs.TabPages.RemoveAt(i); try { v.Dispose(); } catch { } web = tabViews[Math.Min(i, tabViews.Count - 1)]; tabs.SelectedIndex = tabViews.IndexOf(web); ShowActive(); }
	async Task<CoreWebView2> NewTabAsync(string url, bool popup = false)
	{ if (browserEnv == null || closing) return null; var v = new WebView2 { Bounds = new Rectangle(0, 104, ClientSize.Width, ClientSize.Height - 104), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, RightToLeft = RightToLeft.No };
	  Controls.Add(v); tabViews.Add(v); tabs.TabPages.Add(url == null ? "خانه" : "تب تازه"); await v.EnsureCoreWebView2Async(browserEnv); var cw = v.CoreWebView2;
	  cw.Settings.UserAgent = fp.UserAgent; cw.Settings.AreDevToolsEnabled = false; cw.Settings.IsStatusBarEnabled = false; cw.Settings.IsPasswordAutosaveEnabled = true; cw.Settings.IsGeneralAutofillEnabled = true;
	  try { await cw.AddScriptToExecuteOnDocumentCreatedAsync(BrowserPlan.NavigatorScript(fp)); } catch { }
	  // clock must match the exit country, not Tehran, in every tab (best effort: unknown country = no override invented)
	  if (exitTimezone != null) try { await cw.CallDevToolsProtocolMethodAsync("Emulation.setTimezoneOverride", "{\"timezoneId\":\"" + exitTimezone + "\"}"); } catch { }
	  cw.NavigationStarting += OnNavigationStarting; cw.FrameNavigationStarting += OnFrameNavigationStarting; cw.NewWindowRequested += OnNewWindowRequested; cw.PermissionRequested += (s, e) => e.State = CoreWebView2PermissionState.Deny; cw.DownloadStarting += OnDownloadStarting;
	  cw.ProcessFailed += (s, e) => FailClosed("موتور مرورگر از کار افتاد؛ مرورگر بسته شد تا داده‌ای مستقیم نرود");
	  cw.SourceChanged += (s, e) => OnSourceChanged(cw);
	  cw.NavigationCompleted += (s, e) => OnNavigationCompleted(cw, e.IsSuccess);
	  web = v;
	  if (!popup) { if (url == null || !BrowserPlan.JudgeNavigation(true, url).Allowed) ShowHome(cw); else cw.Navigate(url); }
	  tabs.SelectedIndex = tabViews.Count - 1; ShowActive(); return cw; }
}
