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
	readonly Button openBtn = new Button(), deleteBtn = new Button(), createBtn = new Button();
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
		foreach (var b in new[] { openBtn, deleteBtn, createBtn })
		{
			b.BackColor = Theme.Surface2; b.ForeColor = Theme.Fg; b.FlatStyle = FlatStyle.Flat;
			b.FlatAppearance.BorderColor = Theme.Line; b.Font = Theme.F(10f); b.Cursor = Cursors.Hand;
			Controls.Add(b);
		}
		openBtn.Click += (s, e) => OpenSelected();
		deleteBtn.Click += (s, e) => DeleteSelected();

		var createTitle = new Label { Text = "مرورگر تازه (روش و کشور هنگام ساخت قفل می‌شوند و بعد عوض نمی‌شوند)",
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
	readonly Button backBtn = new Button(), fwdBtn = new Button(), reloadBtn = new Button(), goBtn = new Button(), homeBtn = new Button();
	WebView2 web;
	System.Diagnostics.Process externalBrowser;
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
		homeBtn.Bounds = new Rectangle(1000, 8, 36, 32); homeBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
		foreach (var b in new[] { backBtn, fwdBtn, reloadBtn, goBtn, homeBtn })
		{
			b.BackColor = Theme.Surface2; b.ForeColor = Theme.Fg; b.FlatStyle = FlatStyle.Flat;
			b.FlatAppearance.BorderColor = Theme.Line; b.Cursor = Cursors.Hand; b.Enabled = false;
			Controls.Add(b);
		}
		address.Bounds = new Rectangle(136, 8, 896, 32);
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
		backBtn.Click += (s, e) => { if (healthy && web?.CoreWebView2?.CanGoBack == true) web.CoreWebView2.GoBack(); };
		fwdBtn.Click += (s, e) => { if (healthy && web?.CoreWebView2?.CanGoForward == true) web.CoreWebView2.GoForward(); };
		reloadBtn.Click += (s, e) => { if (healthy) web?.CoreWebView2?.Reload(); };
		goBtn.Click += (s, e) => Navigate(address.Text);
		homeBtn.Click += (s, e) => Navigate(BrowserPlan.HomeUrl);

		Shown += async (s, e) => await StartAsync();
		FormClosing += (s, e) => Shutdown();
	}

	void Say(string text, bool bad = false)
	{
		if (closing) return;
		status.Text = text;
		status.ForeColor = bad ? Theme.Red : Theme.Amber;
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
			Say("خروجی روش ثابت شد (" + facts.ExitCountry + ")؛ آزمون نشت داخل مرورگر…");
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
			healthy = true;
			address.Enabled = true;
			foreach (var b in new[] { backBtn, fwdBtn, reloadBtn, goBtn, homeBtn }) b.Enabled = true;
			Say("متصل از روش «" + BrowserPlan.MethodOf(profile.Method).Title + "» — خروجی "
				+ leak.LiveExitCountry + " (" + leak.LiveExitIp + ")؛ آزمون نشت قبول شد");
			StartWatchdog();
			if (!TryLaunchExternalBrowser()) web.CoreWebView2.NavigateToString(StartPage(leak));
		}
		catch (Exception ex)
		{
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
			bool? ok = Cap(12000) == 0 ? null : await NavigateAndWait(dead.CoreWebView2, "https://www.cloudflare.com/cdn-cgi/trace", Cap(12000));
			leak.DeadProxyFailed = ok != true;
			Controls.Remove(dead);
		}
		if (!leak.DeadProxyFailed) return leak;

		// (2) live proxy: the real browser control + identity folder
		var fp = BrowserPlan.Fingerprint(profile);
		web = new WebView2 { Bounds = new Rectangle(0, 76, ClientSize.Width, ClientSize.Height - 76),
			Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
			RightToLeft = RightToLeft.No };
		Controls.Add(web);
		var env = await Within(CoreWebView2Environment.CreateAsync(null, identity,
			new CoreWebView2EnvironmentOptions(BrowserPlan.WebView2Args(port))
			{ Language = fp.Language.Split(',')[0].Trim() }), 30000);
		if (env == null) return leak;
		if (!await Within(Ensure(web, env), 30000)) return leak;
		var cw = web.CoreWebView2;
		cw.Settings.UserAgent = fp.UserAgent;
		cw.Settings.AreDevToolsEnabled = false;
		cw.Settings.IsStatusBarEnabled = false;
		cw.Settings.IsPasswordAutosaveEnabled = true;   // this profile's own login memory
		cw.Settings.IsGeneralAutofillEnabled = true;
		if (await Within(cw.AddScriptToExecuteOnDocumentCreatedAsync(BrowserPlan.NavigatorScript(fp)), 10000) == null && Cap(1) == 0) return leak;
		cw.NavigationStarting += OnNavigationStarting;
		cw.NewWindowRequested += OnNewWindowRequested;
		cw.PermissionRequested += (s, e) => e.State = CoreWebView2PermissionState.Deny;
		cw.DownloadStarting += OnDownloadStarting;
		cw.ProcessFailed += (s, e) => FailClosed("موتور مرورگر از کار افتاد؛ مرورگر بسته شد تا داده‌ای مستقیم نرود");
		cw.SourceChanged += (s, e) => { if (healthy) address.Text = cw.Source; };

		bool? liveOk = Cap(30000) == 0 ? null : await NavigateAndWait(cw, "https://www.cloudflare.com/cdn-cgi/trace", Cap(30000));
		if (liveOk == true)
		{
			string body = await Within(cw.ExecuteScriptAsync("document.body ? document.body.innerText : ''"), 10000);
			var t = Trace.Parse(Unquote(body));
			leak.LiveExitIp = t?.Ip; leak.LiveExitCountry = t?.Loc;
		}
		// clock must match the exit country, not Tehran (best effort: unknown country = no override invented)
		string tz = BrowserPlan.TimezoneFor(leak.LiveExitCountry);
		if (tz != null)
		{
			try { await Within(cw.CallDevToolsProtocolMethodAsync("Emulation.setTimezoneOverride",
				"{\"timezoneId\":\"" + tz + "\"}"), 10000); }
			catch { }
		}
		// (3) WebRTC candidates on the https trace page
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

	void OnNavigationStarting(object s, CoreWebView2NavigationStartingEventArgs e)
	{
		// during the leak test only the trace page may load; afterwards only while healthy + public http(s)
		if (!healthy)
		{
			if (e.Uri == "about:blank" || e.Uri.StartsWith("https://www.cloudflare.com/cdn-cgi/trace")) return;
			e.Cancel = true;
			return;
		}
		var v = BrowserPlan.JudgeNavigation(true, e.Uri);
		if (!v.Allowed)
		{
			e.Cancel = true;
			Say(v.ReasonFa, true);
		}
	}

	void OnNewWindowRequested(object s, CoreWebView2NewWindowRequestedEventArgs e)
	{
		e.Handled = true; // never a system-browser window, never an unproxied one
		if (healthy && BrowserPlan.JudgeNavigation(true, e.Uri).Allowed)
			web.CoreWebView2.Navigate(e.Uri);
	}

	void OnDownloadStarting(object s, CoreWebView2DownloadStartingEventArgs e)
	{
		try
		{
			string dir = Path.Combine(BrowserStore.IdentityPath(profile), "Downloads");
			Directory.CreateDirectory(dir);
			string name = Path.GetFileName(e.ResultFilePath);
			if (string.IsNullOrEmpty(name)) name = "download";
			e.ResultFilePath = Path.Combine(dir, name);
			e.Handled = true;
			log?.Invoke("مرورگر «" + profile.Name + "»: دانلود در پوشهٔ هویت خودش ذخیره می‌شود (" + name + ")");
		}
		catch { e.Cancel = true; }
	}

	/// <summary>Real shared browser (Mullvad/LibreWolf/Firefox/Chromium…) with this identity's own
	/// profile dir and the locked method proxy; same executable for every identity. False = none
	/// installed, the built-in WebView2 identity window is used instead (said in the log).</summary>
	bool TryLaunchExternalBrowser()
	{
		try
		{
			string[] roots = { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
				Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
				Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) };
			string exe = null;
			foreach (var rel in BrowserPlan.ExternalBrowserCandidates)
			{
				exe = roots.Select(r => Path.Combine(r, rel)).FirstOrDefault(File.Exists);
				if (exe != null) break;
			}
			if (exe == null) { log?.Invoke("مرورگر «" + profile.Name + "»: مرورگر واقعی (Firefox/LibreWolf/Mullvad/Chromium) نصب نیست؛ پنجرهٔ داخلی استفاده می‌شود"); return false; }
			string dir = Path.Combine(BrowserStore.IdentityPath(profile), "external-profile");
			Directory.CreateDirectory(dir);
			if (BrowserPlan.IsFirefoxFamily(exe))
				File.WriteAllText(Path.Combine(dir, "user.js"), BrowserPlan.FirefoxUserJs(port), new System.Text.UTF8Encoding(false));
			externalBrowser = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe,
				BrowserPlan.ExternalBrowserArgs(exe, dir, port, BrowserPlan.HomeUrl)) { UseShellExecute = false });
			Say("مرورگر واقعی " + Path.GetFileNameWithoutExtension(exe) + " با هویت «" + profile.Name + "» و روش قفل‌شده باز شد؛ این پنجره نگهبان اتصال است، بستنش مرورگر را می‌بندد");
			return externalBrowser != null;
		}
		catch (Exception ex) { log?.Invoke("مرورگر خارجی باز نشد: " + ex.GetType().Name); return false; }
	}

	void Navigate(string text)
	{
		if (!healthy || web?.CoreWebView2 == null) return;
		string u = BrowserPlan.NormalizeAddress(text);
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
		address.Enabled = false;
		foreach (var b in new[] { backBtn, fwdBtn, reloadBtn, goBtn, homeBtn }) b.Enabled = false;
		try { web?.CoreWebView2?.Navigate("about:blank"); } catch { }
		Say(reason, true);
		ShutdownEngine();
	}

	void ShutdownEngine()
	{
		try { if (externalBrowser != null && !externalBrowser.HasExited) externalBrowser.Kill(); } catch { }
		externalBrowser = null;
		try { cts.Cancel(); } catch { }
		var e = engine; engine = null;
		if (e != null) Task.Run(() => { try { e.Dispose(); } catch { } });
	}

	void Shutdown()
	{
		closing = true;
		healthy = false;
		watchdog?.Stop(); watchdog?.Dispose();
		ShutdownEngine();
		try { web?.Dispose(); } catch { }
	}

	string StartPage(BrowserPlan.BrowserLeakFacts leak)
	{
		var m = BrowserPlan.MethodOf(profile.Method);
		return "<!doctype html><html lang=\"fa\" dir=\"rtl\"><meta charset=\"utf-8\">"
			+ "<body style=\"font-family:sans-serif;background:#0a0d16;color:#ecf0f8;padding:40px\">"
			+ "<h2>" + System.Net.WebUtility.HtmlEncode(profile.Name) + "</h2>"
			+ "<p>روش قفل‌شده: " + System.Net.WebUtility.HtmlEncode(m?.Title ?? profile.Method)
			+ " — خروجی: " + System.Net.WebUtility.HtmlEncode(leak.LiveExitCountry ?? "?")
			+ " (" + System.Net.WebUtility.HtmlEncode(leak.LiveExitIp ?? "?") + ")</p>"
			+ "<p>نشانی سایت را در نوار بالا بنویسید. اگر روش بیفتد، این مرورگر بسته می‌شود و هیچ داده‌ای مستقیم نمی‌رود.</p>"
			+ "</body></html>";
	}
}
