using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Rah;

/// <summary>
/// 0.12.2-pro-panels: the «پنل‌ها» section (only with «گزینه‌های حرفه‌ای»). Steps: Cloudflare API token («بررسی توکن») → «ساخت پنل BPB»
/// (BpbPanel.DeployAsync on the chosen account) → panel URL / username / password / subscription with copy buttons → «افزودن کانفیگ BPB»
/// («دریافت از پنل» or «چسباندن کانفیگ») into the list used by the «کانفیگ‌های BPB» mode. Logic lives in BpbPanel (tested by tools/protest).
/// </summary>
internal sealed class PanelsPage : Panel
{
	readonly FlowLayoutPanel flow;
	// 0.12.2-pro-panels (owner screenshot 15:5x, dark theme: rows and the panel URL cut on the left/right, light boxes): the page scrolls in the
	// app's own themed ScrollBody (no native 17 px light scrollbar eating the width the rows were sized for — 334 px rows in 329 px)
	readonly ScrollBody scroll;
	bool fitting;
	readonly TextBox token, email, pasteBox, urlBox, userBox, passBox, subBox;
	readonly Label tokenState, deployState, panelTitle, cfgState, pickState;
	// 0.12.2-pro-panels (owner request 13:4x): «انتخاب کانفیگ» list (row 0 = «خودکار»), «ساخت کانفیگ», «تنظیمات پنل BPB»
	readonly ConfigList cfgList;
	readonly Button chooseBtn, testBtn, renameBtn, deleteBtn, buildBtn, settingsBtn;
	List<FreeConfig.Link> shown = new();
	readonly ComboBox accounts;
	readonly Button checkBtn, forgetBtn, deployBtn, fetchBtn, pasteBtn, clearBtn, openBtn;
	readonly Panel panelBox;
	readonly Action<string> log;
	BpbPanel.Verified verified; bool busy;
	internal static string Root => Paths.Root;
	internal static string Dir => BpbPanel.Dir(Paths.Root);
	/// <summary>Raised after the saved BPB configs changed (count for the mode note).</summary>
	internal event Action ConfigsChanged;

	internal PanelsPage(Action<string> log)
	{
		this.log = log;
		RightToLeft = RightToLeft.Yes; BackColor = Theme.Bg; Visible = false; Name = "panelsPage";
		scroll = new ScrollBody { Dock = DockStyle.Fill, BackColor = Theme.Bg, RightToLeft = RightToLeft.No, TabStop = false, Name = "panelsScroll" };
		Controls.Add(scroll);
		flow = new FlowLayoutPanel { Location = Point.Empty, Width = PageWidth, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = false, RightToLeft = RightToLeft.Yes, Padding = new Padding(PagePad, 6, PagePad, 12), BackColor = Theme.Bg, Name = "panelsFlow" };
		scroll.Content.Controls.Add(flow);
		flow.Layout += (s, e) => Fit();
		int w = RowWidth;

		Head(BpbPanel.PanelsTitle, 12f);
		Head("توکن API کلادفلر", 10f);
		Hint("توکن با دسترسی Workers Scripts و Workers KV (ویرایش)؛ ایمیل حساب کلادفلر را هم کنار توکن وارد کنید", w);
		var link = new LinkLabel { Text = "ساخت توکن در کلادفلر", AutoSize = true, LinkColor = Theme.Accent, ActiveLinkColor = Theme.Fg, Font = Theme.F(9f), Margin = new Padding(0, 2, 0, 4) };
		link.LinkClicked += (s, e) => { try { System.Diagnostics.Process.Start(BpbPanel.TokenUrl()); } catch { } };
		flow.Controls.Add(link);
		token = Box(w, false); token.UseSystemPasswordChar = true; token.RightToLeft = RightToLeft.No; token.Name = "cfToken";
		// email next to the token (= BPB panel username): account-owned tokens (cfut_) cannot read it from GET /user
		Hint("ایمیل حساب Cloudflare (نام کاربری پنل BPB)", w);
		email = Box(w, false); email.RightToLeft = RightToLeft.No; email.Name = "cfEmail";
		var row = Row();
		checkBtn = Btn("بررسی توکن", row, async () => await CheckAsync());
		forgetBtn = Btn("حذف توکن", row, () => { BpbPanel.ForgetCf(Dir); verified = null; token.Text = ""; email.Text = ""; tokenState.Text = ""; accounts.Visible = false; Refresh2(); return Task.CompletedTask; });
		tokenState = Hint("", w); tokenState.Name = "cfState";
		accounts = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = w, Visible = false, BackColor = Theme.Surface, ForeColor = Theme.Fg, FlatStyle = FlatStyle.Flat, Font = Theme.F(9.5f) };
		flow.Controls.Add(accounts);

		deployBtn = Btn("ساخت پنل BPB", null, async () => await DeployAsync());
		deployBtn.Width = w; deployBtn.Name = "bpbDeploy";
		deployState = Hint(BpbPanel.TokenNote, w);

		panelBox = new Panel { Width = w, Height = 10, BackColor = Theme.Bg, Visible = false, Margin = new Padding(0, 6, 0, 0) };
		var pf = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, RightToLeft = RightToLeft.Yes, BackColor = Theme.Bg };
		panelBox.Controls.Add(pf);
		panelTitle = new Label { Text = "پنل BPB ساخته شد", AutoSize = true, Font = Theme.F(10f, FontStyle.Bold), ForeColor = Theme.Green };
		pf.Controls.Add(panelTitle);
		urlBox = Field(pf, "نشانی پنل", w); userBox = Field(pf, "نام کاربری", w); passBox = Field(pf, "رمز پنل", w); subBox = Field(pf, "نشانی اشتراک", w);
		var pr = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Theme.Bg, RightToLeft = RightToLeft.No };
		openBtn = Btn("باز کردن پنل", pr, () => { try { System.Diagnostics.Process.Start(urlBox.Text); } catch { } return Task.CompletedTask; });
		pf.Controls.Add(pr);
		flow.Controls.Add(panelBox);

		Head("افزودن کانفیگ BPB", 10f);
		cfgState = Hint("", w); cfgState.Name = "bpbCount";
		pasteBox = Box(w, true); pasteBox.RightToLeft = RightToLeft.No; pasteBox.Name = "bpbPaste";
		var row2 = Row();
		fetchBtn = Btn("دریافت از پنل", row2, async () => await FetchAsync());
		pasteBtn = Btn("چسباندن کانفیگ", row2, () => { Paste(); return Task.CompletedTask; });
		clearBtn = Btn("پاک کردن همهٔ کانفیگ‌های BPB", null, () =>
		{
			if (MessageBox.Show(this, "همهٔ کانفیگ‌های BPB ذخیره‌شده پاک شوند؟", "RahVPN", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign) == DialogResult.Yes)
			{ BpbPanel.ClearConfigs(Dir); log("کانفیگ‌های BPB پاک شدند"); Refresh2(); ConfigsChanged?.Invoke(); }
			return Task.CompletedTask;
		});
		clearBtn.Width = w;

		Head("انتخاب کانفیگ", 10f);
		Hint("حالت «کانفیگ‌های BPB» با کانفیگ انتخاب‌شده وصل می‌شود؛ «" + BpbPro.AutoTitle + "» همه را آزمون می‌کند و بهترین را برمی‌دارد", w);
		cfgList = new ConfigList { Width = w, Height = 4 * ConfigList.RowH + 2, BackColor = Theme.Surface, ForeColor = Theme.Fg, Font = Theme.F(8.5f), Name = "bpbList", Margin = new Padding(0, 2, 0, 2) };
		flow.Controls.Add(cfgList);
		var row3 = Row();
		chooseBtn = Btn("اتصال با این کانفیگ", row3, () => { Choose(); return Task.CompletedTask; });
		testBtn = Btn("آزمون", row3, async () => await TestAsync());
		var row4 = Row();
		renameBtn = Btn("تغییر نام", row4, () => { Rename(); return Task.CompletedTask; });
		deleteBtn = Btn("حذف", row4, () => { Delete(); return Task.CompletedTask; });
		pickState = Hint("", w); pickState.Name = "bpbPick";
		Head("ساخت کانفیگ و تنظیمات پنل", 10f);
		var row5 = Row();
		buildBtn = Btn("ساخت کانفیگ", row5, () => { using (var f = new BuilderForm(log, AfterChange, SettingsForm.Last)) f.ShowDialog(FindForm()); return Task.CompletedTask; });
		settingsBtn = Btn("تنظیمات پنل BPB", row5, () => { using (var f = new SettingsForm(log, AfterChange)) f.ShowDialog(FindForm()); return Task.CompletedTask; });

		var cf = BpbPanel.LoadCf(Dir);
		if (cf.Token != null) { token.Text = cf.Token; email.Text = cf.Email ?? ""; tokenState.Text = "حساب کلادفلر پذیرفته شد: " + cf.Email; tokenState.ForeColor = Theme.Green; }
		Refresh2();
	}

	const int MainFormWidth = 380;
	/// <summary>Width of the page (the main window's body: MainForm W − 2).</summary>
	internal const int PageWidth = MainFormWidth - 2;
	/// <summary>Width of every full-width row. The RTL top-down flow puts a full-width row at x = page − padding (left + right) − width
	/// (CI uitest: 8..346 with padding 16 + 16, 8..338 with padding 24 + 16). 0.12.2-ui polish (gui shots 51530504359: 40 px empty on the right,
	/// 16 on the left): padding 8 + 8 and «− 16» → rows at x 16..362, the same 16 px margin on both sides, clear of the thumb at x 5..11.</summary>
	internal const int PagePad = 8;
	internal const int RowWidth = PageWidth - 2 * PagePad - 16;
	/// <summary>The flow is as tall as its content; the ScrollBody scrolls it (wheel, themed thumb, WM_VSCROLL).</summary>
	void Fit()
	{
		if (fitting) return;
		fitting = true;
		try
		{
			int wd = scroll.ClientSize.Width > 0 ? scroll.ClientSize.Width : PageWidth;
			int h = flow.GetPreferredSize(new Size(wd, 0)).Height;
			if (flow.Width != wd || flow.Height != h) flow.Bounds = new Rectangle(0, 0, wd, h);
			if (scroll.ContentHeight != h) scroll.ContentHeight = h;
		}
		finally { fitting = false; }
	}
	protected override void OnResize(EventArgs e) { base.OnResize(e); if (scroll != null) Fit(); }

	void Head(string t, float size) => flow.Controls.Add(new Label { Text = t, AutoSize = true, Font = Theme.F(size, FontStyle.Bold), ForeColor = Theme.Fg, Margin = new Padding(0, 10, 0, 2) });
	/// <summary>A dim hint / status line. 0.12.2-ui polish: an empty one is hidden (an empty AutoSize label still took a line + margins: a gap under
	/// «بررسی توکن» and «حذف»); it shows again as soon as it gets a text.</summary>
	Label Hint(string t, int w)
	{
		var l = new Label { Text = t, AutoSize = true, MaximumSize = new Size(w, 0), Font = Theme.F(8.5f), ForeColor = Theme.Dim, Margin = new Padding(0, 2, 0, 4), Visible = t != "" };
		l.TextChanged += (s, e) => l.Visible = l.Text != "";
		flow.Controls.Add(l); return l;
	}
	TextBox Box(int w, bool multi)
	{
		var b = new TextBox { Width = w, Multiline = multi, Height = multi ? 70 : 26, ScrollBars = multi ? ScrollBars.Vertical : ScrollBars.None, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Surface, ForeColor = Theme.Fg, Font = Theme.F(9f), Margin = new Padding(0, 2, 0, 2) };
		if (multi) ProUi.DarkScroll(b); // 0.12.2-pro-panels: its scrollbar follows the theme too
		flow.Controls.Add(b); return b;
	}
	FlowLayoutPanel Row() { var r = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Theme.Bg, RightToLeft = RightToLeft.No, Margin = new Padding(0, 2, 0, 2) }; flow.Controls.Add(r); return r; }
	Button Btn(string t, Control parent, Func<Task> click)
	{
		var b = new Button { Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface2, ForeColor = Theme.Fg, Font = Theme.F(9f, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0, 2, 6, 2), Height = 30, UseMnemonic = false };
		b.FlatAppearance.BorderColor = Theme.Line;
		b.Click += async (s, e) => { try { await click(); } catch (Exception ex) { log(Err.Note(Err.Unexpected, "پنل‌ها: " + ex.GetType().Name + ": " + ex.Message)); } };
		(parent ?? flow).Controls.Add(b); return b;
	}
	TextBox Field(FlowLayoutPanel pf, string label, int w)
	{
		pf.Controls.Add(new Label { Text = label, AutoSize = true, Font = Theme.F(8.5f, FontStyle.Bold), ForeColor = Theme.Dim, Margin = new Padding(0, 4, 0, 0) });
		var r = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = Theme.Bg, RightToLeft = RightToLeft.No };
		var copy = new Button { Text = "کپی", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface2, ForeColor = Theme.Fg, Font = Theme.F(8.5f), Height = 26 };
		var b = new TextBox { Width = w - 60, ReadOnly = true, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Surface, ForeColor = Theme.Fg, Font = Theme.F(9f), RightToLeft = RightToLeft.No };
		copy.Click += (s, e) => { try { if (b.Text != "") Clipboard.SetText(b.Text); } catch { } };
		r.Controls.Add(copy); r.Controls.Add(b); pf.Controls.Add(r);
		return b;
	}

	/// <summary>Shows what is saved: token accepted → «ساخت پنل BPB»; saved panel → its fields; config count.</summary>
	internal void Refresh2()
	{
		var cf = BpbPanel.LoadCf(Dir);
		bool accepted = cf.Token != null || verified?.Ok == true;
		deployBtn.Visible = deployState.Visible = accepted;
		forgetBtn.Visible = cf.Token != null;
		var p = BpbPanel.LoadPanel(Dir);
		panelBox.Visible = p != null;
		if (p != null)
		{
			urlBox.Text = p.Url; userBox.Text = p.Email; passBox.Text = p.Password; subBox.Text = p.SubUrl;
			panelTitle.Text = "پنل BPB: " + p.Host;
			panelBox.Height = panelBox.Controls[0].Controls.Cast<Control>().Sum(c => c.Height + c.Margin.Vertical) + 8;
		}
		int n = BpbPanel.LoadConfigs(Dir).Count;
		cfgState.Text = n == 0 ? "هنوز کانفیگ BPB ذخیره نشده" : $"{n} کانفیگ BPB ذخیره شده؛ حالت «{BpbPanel.ModeTitle}» از آن‌ها استفاده می‌کند";
		foreach (var b in new[] { checkBtn, deployBtn, fetchBtn, pasteBtn, clearBtn, chooseBtn, testBtn, renameBtn, deleteBtn, buildBtn, settingsBtn }) if (b != null) b.Enabled = !busy;
		if (cfgList != null) FillList();
		if (scroll != null) Fit();
	}

	/// <summary>«انتخاب کانفیگ» rows: «خودکار» then every saved config with its last result; the chosen one marked ●.</summary>
	void FillList()
	{
		var links = BpbPanel.LoadConfigs(Dir); var res = BpbPro.LoadResults(Dir); var chosen = BpbPro.Chosen(Dir, links);
		int sel = cfgList.SelectedIndex;
		shown = links;
		cfgList.BeginUpdate(); cfgList.Items.Clear();
		cfgList.Items.Add((chosen == null ? "● " : "○ ") + BpbPro.AutoTitle);
		var off = DateTimeOffset.Now.Offset;
		// 0.12.2-pro-panels (owner screenshot): short two-line rows (number, protocol, address:port / ✓ exit ms or ✗), name + whole link in the tooltip
		int num = 0;
		foreach (var l in links)
		{
			var r = res.TryGetValue(BpbPanel.ServerKey(l), out var rr) ? rr : null;
			var (top, bottom) = BpbPro.RowLines(++num, l, r, off);
			cfgList.Items.Add(new ConfigList.Row { Top = top, Bottom = bottom, Tip = BpbPro.RowTip(l), Chosen = chosen != null && BpbPanel.ServerKey(l) == BpbPanel.ServerKey(chosen), Tone = r == null ? 0 : r.Ok ? 1 : -1 });
		}
		cfgList.SelectedIndex = sel >= 0 && sel < cfgList.Items.Count ? sel : (chosen == null ? 0 : links.FindIndex(l => BpbPanel.ServerKey(l) == BpbPanel.ServerKey(chosen)) + 1);
		cfgList.EndUpdate();
		pickState.ForeColor = Theme.Dim;
		pickState.Text = "اتصال با: " + (chosen == null ? BpbPro.AutoTitle : chosen.Name + " (" + chosen.Host + ":" + chosen.Port + ")");
	}
	FreeConfig.Link Selected() => cfgList.SelectedIndex >= 1 && cfgList.SelectedIndex - 1 < shown.Count ? shown[cfgList.SelectedIndex - 1] : null;
	void AfterChange() { if (InvokeRequired) { BeginInvoke(new Action(AfterChange)); return; } Refresh2(); ConfigsChanged?.Invoke(); }

	void Choose()
	{
		var l = Selected();
		BpbPro.SaveChosen(Dir, l == null ? "" : BpbPanel.ServerKey(l));
		log(BpbPro.PickLog(l));
		AfterChange(); // 0.12.2-ui: the «کانفیگ BPB» row of the connect page follows
	}
	async Task TestAsync()
	{
		var l = Selected();
		if (l == null) { pickState.ForeColor = Theme.Amber; pickState.Text = "یک کانفیگ را از فهرست انتخاب کنید"; return; }
		if (busy) return;
		SetBusy(true); pickState.ForeColor = Theme.Dim; pickState.Text = "آزمون «" + l.Name + "»…";
		try
		{
			var r = await Candidate.TestBpbAsync(l, CancellationToken.None);
			log($"{BpbPanel.ModeTitle}: آزمون «{l.Name}» — " + BpbPro.RowText(l, r, DateTimeOffset.Now.Offset).Split('•').Last().Trim());
		}
		finally { SetBusy(false); ConfigsChanged?.Invoke(); } // 0.12.2-ui: the connect page's «کانفیگ BPB» row shows the new result
	}
	void Rename()
	{
		var l = Selected(); if (l == null) return;
		var n = ProUi.Prompt(FindForm(), "تغییر نام", "نام تازهٔ کانفیگ", l.Name);
		if (n == null || n.Trim() == "") return;
		if (BpbPro.Rename(Dir, BpbPanel.ServerKey(l), n)) { log("کانفیگ‌های BPB: نام «" + l.Name + "» → «" + n.Trim() + "»"); AfterChange(); }
	}
	void Delete()
	{
		var l = Selected(); if (l == null) return;
		if (!ProUi.Confirm(FindForm(), "کانفیگ «" + l.Name + "» حذف شود؟")) return;
		if (BpbPro.Delete(Dir, BpbPanel.ServerKey(l))) { log("کانفیگ‌های BPB: «" + l.Name + "» حذف شد"); AfterChange(); }
	}

	void SetBusy(bool on) { busy = on; Refresh2(); }

	async Task CheckAsync()
	{
		if (busy) return;
		SetBusy(true); tokenState.ForeColor = Theme.Dim; tokenState.Text = "بررسی توکن…";
		try
		{
			var v = await BpbPanel.VerifyAsync(BpbPanel.RealIo(), token.Text, email.Text, CancellationToken.None);
			verified = v;
			if (!v.Ok)
			{
				var w = v.Why.Split(new[] { '|' }, 2);
				tokenState.ForeColor = Theme.Red; tokenState.Text = Err.Note(w[0], w.Length > 1 ? w[1] : null); log(tokenState.Text);
				return;
			}
			email.Text = v.Email;
			accounts.Items.Clear(); accounts.Items.AddRange(v.Accounts.Cast<object>().ToArray()); accounts.SelectedIndex = 0; accounts.Visible = v.Accounts.Count > 1;
			BpbPanel.SaveCf(Dir, token.Text.Trim(), v.Accounts[0].Id, v.Email);
			tokenState.ForeColor = Theme.Green; tokenState.Text = "حساب کلادفلر پذیرفته شد: " + v.Email;
			log("پنل‌ها: " + tokenState.Text + $" ({v.Accounts.Count} حساب)");
		}
		finally { SetBusy(false); }
	}

	async Task DeployAsync()
	{
		if (busy) return;
		var cf = BpbPanel.LoadCf(Dir);
		if (cf.Token == null) { tokenState.Text = "اول توکن را بررسی کنید"; return; }
		var acc = accounts.SelectedItem as BpbPanel.Account ?? new BpbPanel.Account { Id = cf.Account, Name = cf.Account };
		if (accounts.SelectedItem is BpbPanel.Account a2) BpbPanel.SaveCf(Dir, cf.Token, a2.Id, cf.Email);
		SetBusy(true);
		try
		{
			var d = await BpbPanel.DeployAsync(BpbPanel.RealIo(), cf.Token, acc, cf.Email, BpbPanel.BundledWorker(),
				s => BeginInvoke(new Action(() => { deployState.ForeColor = Theme.Dim; deployState.Text = $"در حال ساخت پنل BPB… ({s})"; })), CancellationToken.None);
			if (d.Panel == null)
			{
				var w = d.Why.Split(new[] { '|' }, 2);
				deployState.ForeColor = Theme.Red; deployState.Text = Err.Note(w[0], w.Length > 1 ? w[1] : null); log(deployState.Text);
				return;
			}
			BpbPanel.SavePanel(Dir, d.Panel);
			deployState.ForeColor = Theme.Green; deployState.Text = "پنل BPB ساخته شد • " + BpbPanel.TokenNote + " • زیردامنهٔ تازه ممکن است تا چند دقیقه باز نشود";
			log($"پنل BPB ساخته شد: {d.Panel.Url} (نام کاربری {d.Panel.Email}) • BPB-Worker-Panel {BpbPanel.Release} (GPL-3.0)");
		}
		finally { SetBusy(false); }
	}

	async Task FetchAsync()
	{
		if (busy) return;
		string url = pasteBox.Text.Trim();
		if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.Contains("\n")) url = BpbPanel.LoadPanel(Dir)?.SubUrl;
		if (url == null) { cfgState.ForeColor = Theme.Red; cfgState.Text = "پنلی ساخته نشده؛ نشانی اشتراک پنل را در کادر بچسبانید"; return; }
		SetBusy(true); cfgState.ForeColor = Theme.Dim; cfgState.Text = "دریافت از پنل…";
		try
		{
			var (added, total, why) = await BpbPanel.FetchSubAsync(BpbPanel.RealIo(), Dir, url, CancellationToken.None);
			if (why != null) { var w = why.Split(new[] { '|' }, 2); log(Err.Note(w[0], w.Length > 1 ? w[1] : null)); }
			else { log("کانفیگ‌های BPB: " + BpbPanel.AddedText(added, total)); if (pasteBox.Text.Trim() == url) pasteBox.Text = ""; ConfigsChanged?.Invoke(); }
			SetBusy(false);
			cfgState.ForeColor = why == null ? Theme.Green : Theme.Red;
			cfgState.Text = why == null ? BpbPanel.AddedText(added, total) : Err.Note(why.Split('|')[0], why.Split(new[] { '|' }, 2).ElementAtOrDefault(1));
		}
		finally { if (busy) SetBusy(false); }
	}

	void Paste()
	{
		string text = pasteBox.Text;
		if (string.IsNullOrWhiteSpace(text)) try { text = Clipboard.GetText(); } catch { }
		var (added, total) = BpbPanel.AddConfigs(Dir, text ?? "");
		log("کانفیگ‌های BPB: " + BpbPanel.AddedText(added, total));
		if (added > 0) { pasteBox.Text = ""; ConfigsChanged?.Invoke(); }
		Refresh2();
		cfgState.ForeColor = added > 0 ? Theme.Green : Theme.Amber; cfgState.Text = BpbPanel.AddedText(added, total);
	}

	/// <summary>Theme change: repaint every child with the current palette.</summary>
	internal void ApplyTheme()
	{
		BackColor = flow.BackColor = scroll.BackColor = Theme.Bg;
		void Walk(Control c)
		{
			foreach (Control x in c.Controls)
			{
				if (x is TextBox t) { t.BackColor = Theme.Surface; t.ForeColor = Theme.Fg; if (t.Multiline) ProUi.DarkScroll(t); }
				else if (x is Button b) { b.BackColor = Theme.Surface2; b.ForeColor = Theme.Fg; b.FlatAppearance.BorderColor = Theme.Line; }
				else if (x is ComboBox cb) { cb.BackColor = Theme.Surface; cb.ForeColor = Theme.Fg; }
				else if (x is ListBox lb) { lb.BackColor = Theme.Surface; lb.ForeColor = Theme.Fg; ProUi.DarkScroll(lb); lb.Invalidate(); }
				else if (x is LinkLabel) { }
				else if (x is Label l) { if (l.ForeColor != Theme.Green && l.ForeColor != Theme.Red && l.ForeColor != Theme.Amber) l.ForeColor = l.Font.Bold ? Theme.Fg : Theme.Dim; }
				else x.BackColor = Theme.Bg;
				Walk(x);
			}
		}
		Walk(this);
	}
}

/// <summary>
/// 0.12.2-pro-panels (owner screenshot 15:5x, «انتخاب کانفیگ» in the dark theme: long rows cut on the left and right, light background):
/// the list draws its own rows in the theme's colours — two lines each, nothing wider than the list (an address that still does not fit
/// ends with «…»), no horizontal scrollbar; the full name + link in a tooltip; its vertical scrollbar follows the theme (ProUi.DarkScroll).
/// Row 0 «خودکار» is a plain string; config rows are <see cref="Row"/>.
/// </summary>
internal sealed class ConfigList : ListBox
{
	internal sealed class Row
	{
		internal string Top, Bottom, Tip; internal bool Chosen;
		/// <summary>1 = last test ok, −1 = failed, 0 = not tested.</summary>
		internal int Tone;
		public override string ToString() => (Chosen ? "● " : "○ ") + Top + " • " + Bottom;
	}
	internal const int RowH = 38, Pad = 6;
	readonly ToolTip tip = new() { AutoPopDelay = 20000, InitialDelay = 400, ReshowDelay = 200 };
	int tipAt = -1;
	public ConfigList()
	{
		DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = RowH; IntegralHeight = false; HorizontalScrollbar = false; BorderStyle = BorderStyle.FixedSingle;
		RightToLeft = RightToLeft.No; // rows are drawn right-aligned here; the address line is left-to-right text
		ProUi.DarkScroll(this);
	}
	protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); ItemHeight = RowH; }
	/// <summary>The two lines of item i (row 0 «خودکار»: one line) and their colours.</summary>
	internal (string Top, string Bottom, Color Bottomc) Lines(int i)
	{
		var it = i >= 0 && i < Items.Count ? Items[i] : null;
		if (it is Row r) return ((r.Chosen ? "● " : "○ ") + r.Top, r.Bottom, r.Tone > 0 ? Theme.Green : r.Tone < 0 ? Theme.Red : Theme.Dim);
		return (it?.ToString() ?? "", null, Theme.Dim);
	}
	protected override void OnDrawItem(DrawItemEventArgs e)
	{
		var g = e.Graphics; var b = e.Bounds;
		bool sel = (e.State & DrawItemState.Selected) != 0;
		using (var bg = new SolidBrush(sel ? Theme.Mix(Theme.Surface, Theme.Accent, 0.35f) : Theme.Surface)) g.FillRectangle(bg, b);
		if (e.Index < 0) return;
		var (top, bottom, bc) = Lines(e.Index);
		var f = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.Right | TextFormatFlags.VerticalCenter;
		var inner = new Rectangle(b.X + Pad, b.Y, Math.Max(1, b.Width - 2 * Pad), b.Height);
		if (bottom == null) { TextRenderer.DrawText(g, top, Font, inner, Theme.Fg, f | TextFormatFlags.RightToLeft); }
		else
		{
			// 0.12.2-ui polish (uitest render: «● 1. vless …» put the chosen mark on the LEFT of the left-to-right address, the ✓ / ✗ line on the
			// right): the mark sits at the right edge (where «● خودکار» has it), both lines right-aligned next to it
			int half = b.Height / 2;
			var r = (Row)Items[e.Index];
			string mark = r.Chosen ? "●" : "○";
			int mw = TextRenderer.MeasureText(mark + " ", Font, Size.Empty, TextFormatFlags.NoPadding).Width + 2;
			TextRenderer.DrawText(g, mark, Font, new Rectangle(inner.Right - mw, b.Y + 1, mw, half), r.Chosen ? Theme.Accent : Theme.Dim, f);
			var text = new Rectangle(inner.X, b.Y, Math.Max(1, inner.Width - mw), b.Height);
			TextRenderer.DrawText(g, r.Top, Font, new Rectangle(text.X, b.Y + 1, text.Width, half), Theme.Fg, f);
			TextRenderer.DrawText(g, bottom, Font, new Rectangle(text.X, b.Y + half - 1, text.Width, half), bc, f | TextFormatFlags.RightToLeft);
		}
		using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, b.Left, b.Bottom - 1, b.Right, b.Bottom - 1);
	}
	protected override void OnPaintBackground(PaintEventArgs e) { using var bg = new SolidBrush(Theme.Surface); e.Graphics.FillRectangle(bg, ClientRectangle); }
	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		int i = IndexFromPoint(e.Location);
		if (i == tipAt) return;
		tipAt = i;
		tip.SetToolTip(this, i >= 0 && i < Items.Count && Items[i] is Row r ? r.Tip : "");
	}
	protected override void Dispose(bool disposing) { if (disposing) tip.Dispose(); base.Dispose(disposing); }
}
