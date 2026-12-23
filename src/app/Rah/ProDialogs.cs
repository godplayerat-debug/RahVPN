using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Rah;

/// <summary>
/// 0.12.2-pro-panels (owner request 2026-12-23): dialogs of «پنل‌ها» — «ساخت کانفیگ» (BpbPro.Build) and «تنظیمات پنل BPB» (the panel's own
/// settings API, BpbPro.LoginAsync / GetSettingsAsync / SaveSettingsAsync …). Logic lives in BpbPro (tested by tools/protest).
/// </summary>
internal static class ProUi
{
	internal static Form NewForm(string title, int w, int h) => new Form
	{
		Text = title, Width = w, Height = h, StartPosition = FormStartPosition.CenterParent, RightToLeft = RightToLeft.Yes, RightToLeftLayout = true,
		BackColor = Theme.Bg, ForeColor = Theme.Fg, Font = Theme.F(9f), MinimizeBox = false, MaximizeBox = false, ShowIcon = false, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.Sizable,
	};
	[System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string idList);
	/// <summary>
	/// 0.12.2-pro-panels (owner screenshot: light boxes in the dark theme): a list / multi-line box's native scrollbar in the theme's colours
	/// (Windows 10 1809+ «DarkMode_Explorer»; light theme = the normal look). Applied now or when the window handle is made; no-op elsewhere.
	/// </summary>
	internal static void DarkScroll(Control c)
	{
		if (c == null) return;
		void Apply() { try { SetWindowTheme(c.Handle, Theme.Dark ? "DarkMode_Explorer" : "Explorer", null); } catch { } }
		if (c.IsHandleCreated) Apply();
		else if (!(c.Tag is string t && t == DarkTag)) { c.Tag = DarkTag; c.HandleCreated += (s, e) => Apply(); }
	}
	const string DarkTag = "rah-dark-scroll";
	internal static FlowLayoutPanel Flow() => new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, RightToLeft = RightToLeft.Yes, Padding = new Padding(12, 8, 12, 8), BackColor = Theme.Bg };
	internal static Label Label(Control p, string t, bool bold = false, int w = 0)
	{
		var l = new Label { Text = t, AutoSize = true, Font = Theme.F(bold ? 9.5f : 8.5f, bold ? FontStyle.Bold : FontStyle.Regular), ForeColor = bold ? Theme.Fg : Theme.Dim, Margin = new Padding(0, bold ? 8 : 4, 0, 1) };
		if (w > 0) l.MaximumSize = new Size(w, 0);
		p.Controls.Add(l); return l;
	}
	internal static TextBox Box(Control p, int w, bool multi = false, bool ltr = true)
	{
		var b = new TextBox { Width = w, Multiline = multi, Height = multi ? 64 : 24, ScrollBars = multi ? ScrollBars.Vertical : ScrollBars.None, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Surface, ForeColor = Theme.Fg, Font = Theme.F(9f), Margin = new Padding(0, 1, 0, 2), RightToLeft = ltr ? RightToLeft.No : RightToLeft.Yes };
		p.Controls.Add(b); return b;
	}
	internal static ComboBox Combo(Control p, int w, IEnumerable<string> items, bool editable = false)
	{
		var c = new ComboBox { Width = w, DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList, BackColor = Theme.Surface, ForeColor = Theme.Fg, FlatStyle = FlatStyle.Flat, Font = Theme.F(9f), RightToLeft = RightToLeft.No, Margin = new Padding(0, 1, 0, 2) };
		c.Items.AddRange(items.Cast<object>().ToArray());
		p.Controls.Add(c); return c;
	}
	internal static CheckBox Check(Control p, string t)
	{
		var c = new CheckBox { Text = t, AutoSize = true, ForeColor = Theme.Fg, Font = Theme.F(9f), Margin = new Padding(0, 3, 0, 2) };
		p.Controls.Add(c); return c;
	}
	internal static FlowLayoutPanel Row(Control p)
	{
		var r = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = true, BackColor = Theme.Bg, RightToLeft = RightToLeft.No, Margin = new Padding(0, 4, 0, 2), MaximumSize = new Size(420, 0) };
		p.Controls.Add(r); return r;
	}
	internal static Button Btn(Control p, string t, Func<Task> click, Action<string> log)
	{
		var b = new Button { Text = t, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface2, ForeColor = Theme.Fg, Font = Theme.F(9f, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0, 2, 6, 2), Height = 30, UseMnemonic = false };
		b.FlatAppearance.BorderColor = Theme.Line;
		b.Click += async (s, e) => { b.Enabled = false; try { await click(); } catch (Exception ex) { log(Err.Note(Err.Unexpected, "پنل‌ها: " + ex.GetType().Name + ": " + ex.Message)); } finally { b.Enabled = true; } };
		p.Controls.Add(b); return b;
	}
	internal static void Say(Label l, string why, string ok)
	{
		if (why != null) { var w = why.Split(new[] { '|' }, 2); l.ForeColor = Theme.Red; l.Text = Err.Note(w[0], w.Length > 1 ? w[1] : null); }
		else { l.ForeColor = Theme.Green; l.Text = ok; }
	}
	/// <summary>One-line input (rename, new password) → text or null when cancelled.</summary>
	internal static string Prompt(IWin32Window owner, string title, string label, string value, bool password = false)
	{
		using var f = NewForm(title, 380, 170);
		f.FormBorderStyle = FormBorderStyle.FixedDialog;
		var fl = Flow(); f.Controls.Add(fl);
		Label(fl, label, true);
		var b = Box(fl, 330); b.Text = value ?? ""; b.UseSystemPasswordChar = password;
		var r = Row(fl);
		var ok = new Button { Text = "تأیید", DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface2, ForeColor = Theme.Fg, AutoSize = true };
		var no = new Button { Text = "انصراف", DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface2, ForeColor = Theme.Fg, AutoSize = true };
		r.Controls.Add(ok); r.Controls.Add(no); f.AcceptButton = ok; f.CancelButton = no;
		return f.ShowDialog(owner) == DialogResult.OK ? b.Text : null;
	}
	internal static bool Confirm(IWin32Window owner, string text) =>
		MessageBox.Show(owner, text, "RahVPN", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign) == DialogResult.Yes;
}

/// <summary>«ساخت کانفیگ»: every setting of a BPB vless / trojan ws config; «ذخیره در کانفیگ‌های BPB» / «کپی لینک».</summary>
internal sealed class BuilderForm : Form
{
	readonly ComboBox proto, port, fp, alpn, fragPackets;
	readonly TextBox cred, addr, sni, host, path, ed, fragLen, fragInt, name, linkBox;
	readonly CheckBox tls, insecure, frag;
	readonly Label state;
	readonly Action<string> log; readonly Action changed;
	readonly BpbPanel.Panel panel; readonly Dictionary<string, object> settings;

	internal BuilderForm(Action<string> log, Action changed, Dictionary<string, object> settings)
	{
		this.log = log; this.changed = changed; this.settings = settings;
		Text = "ساخت کانفیگ"; Width = 470; Height = 720; StartPosition = FormStartPosition.CenterParent; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
		BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.F(9f); MinimizeBox = MaximizeBox = ShowIcon = ShowInTaskbar = false;
		var fl = ProUi.Flow(); Controls.Add(fl);
		int w = 410;
		var dir = PanelsPage.Dir;
		panel = BpbPanel.LoadPanel(dir);
		var saved = BpbPanel.LoadConfigs(dir);
		var d = BpbPro.Defaults(BpbPanel.RealIo(), "vless", panel, settings, saved);
		ProUi.Label(fl, "کانفیگ دلخواه برای پنل BPB خودتان؛ هر مقدار را می‌توانید عوض کنید.", false, w);
		ProUi.Label(fl, "پروتکل", true); proto = ProUi.Combo(fl, w, new[] { "vless", "trojan" }); proto.SelectedIndex = 0;
		ProUi.Label(fl, "UUID / رمز Trojan پنل", true); cred = ProUi.Box(fl, w); cred.Text = d.Cred;
		ProUi.Label(fl, "نشانی (IP تمیز یا دامنه)", true); addr = ProUi.Box(fl, w); addr.Text = d.Address;
		ProUi.Label(fl, "پورت", true); port = ProUi.Combo(fl, w, BpbPro.TlsPorts.Concat(BpbPro.PlainPorts).Select(p => p.ToString()), editable: true); port.Text = "443";
		tls = ProUi.Check(fl, "TLS"); tls.Checked = true;
		ProUi.Label(fl, "SNI", true); sni = ProUi.Box(fl, w); sni.Text = d.Sni;
		ProUi.Label(fl, "Host", true); host = ProUi.Box(fl, w); host.Text = d.Host;
		ProUi.Label(fl, "مسیر ws", true); path = ProUi.Box(fl, w); path.Text = d.Path;
		ProUi.Label(fl, "Early data (0 = خاموش)", true); ed = ProUi.Box(fl, w); ed.Text = d.Ed.ToString();
		ProUi.Label(fl, "اثر انگشت", true); fp = ProUi.Combo(fl, w, BpbPro.Fingerprints.Select(x => x == "" ? "none" : x)); fp.SelectedItem = d.Fp == "" ? "none" : d.Fp;
		ProUi.Label(fl, "ALPN", true); alpn = ProUi.Combo(fl, w, BpbPro.Alpns.Select(x => x == "" ? "none" : x)); alpn.SelectedIndex = 0;
		insecure = ProUi.Check(fl, "allowInsecure (گواهی بررسی نشود)");
		frag = ProUi.Check(fl, "فرگمنت");
		ProUi.Label(fl, "فرگمنت — بسته‌ها / طول / تأخیر", true);
		fragPackets = ProUi.Combo(fl, w, BpbPro.FragPackets); fragPackets.SelectedIndex = 0;
		fragLen = ProUi.Box(fl, w); fragLen.Text = d.FragLength; fragInt = ProUi.Box(fl, w); fragInt.Text = d.FragInterval;
		ProUi.Label(fl, "نام کانفیگ", true); name = ProUi.Box(fl, w, ltr: false); name.Text = d.Name;
		var r = ProUi.Row(fl);
		ProUi.Btn(r, "ذخیره در کانفیگ‌های BPB", () => { Save(); return Task.CompletedTask; }, log);
		ProUi.Btn(r, "کپی لینک", () => { var l = Build(); if (l != null) try { Clipboard.SetText(l); state.Text = "لینک کپی شد"; } catch { } return Task.CompletedTask; }, log);
		state = ProUi.Label(fl, "", false, w);
		linkBox = ProUi.Box(fl, w, multi: true); linkBox.ReadOnly = true;
		proto.SelectedIndexChanged += (s, e) =>
		{
			var p = proto.SelectedItem as string ?? "vless";
			cred.Text = BpbPro.Credential(p, settings, panel, saved) ?? "";
			path.Text = BpbPro.RandomPath(BpbPanel.RealIo(), p);
		};
		port.TextChanged += (s, e) => { if (int.TryParse(port.Text.Trim(), out int n)) tls.Checked = BpbPro.TlsFor(n); };
		if (d.Cred == "") { state.ForeColor = Theme.Amber; state.Text = "UUID / رمز پنل پیدا نشد؛ اول «دریافت از پنل» یا «تنظیمات پنل BPB» → «ورود به پنل»"; }
	}

	BpbPro.Spec Spec()
	{
		int.TryParse(port.Text.Trim(), out int pn);
		int en = ed.Text.Trim() == "" ? 0 : int.TryParse(ed.Text.Trim(), out int e2) ? e2 : -1;
		return new BpbPro.Spec
		{
			Proto = proto.SelectedItem as string ?? "vless", Cred = cred.Text, Address = addr.Text, Port = pn, Tls = tls.Checked, Sni = sni.Text, Host = host.Text, Path = path.Text,
			Ed = en,
			Fp = (fp.SelectedItem as string) == "none" ? "" : fp.SelectedItem as string ?? "", Alpn = (alpn.SelectedItem as string) == "none" ? "" : alpn.SelectedItem as string ?? "",
			Insecure = insecure.Checked, Fragment = frag.Checked, FragPackets = fragPackets.SelectedItem as string ?? "tlshello", FragLength = fragLen.Text.Trim(), FragInterval = fragInt.Text.Trim(), Name = name.Text,
		};
	}
	string Build()
	{
		var (link, why) = BpbPro.Build(Spec());
		ProUi.Say(state, why, "کانفیگ ساخته شد");
		linkBox.Text = link ?? "";
		return link;
	}
	void Save()
	{
		var link = Build(); if (link == null) return;
		var (added, total) = BpbPanel.AddConfigs(PanelsPage.Dir, link);
		state.ForeColor = Theme.Green; state.Text = (added > 0 ? "در کانفیگ‌های BPB ذخیره شد" : "همین کانفیگ از قبل بود (به‌روز شد)") + $" (مجموع {total})";
		log("کانفیگ‌های BPB: کانفیگ ساخته‌شده ذخیره شد • " + BpbPanel.AddedText(added, total));
		changed?.Invoke();
	}
}

/// <summary>«تنظیمات پنل BPB»: every proxy setting of the user's BPB panel through its own API (login → read → edit → save).</summary>
internal sealed class SettingsForm : Form
{
	readonly Action<string> log; readonly Action changed;
	readonly Label state; readonly TabControl tabs;
	readonly Dictionary<string, Control> inputs = new();
	BpbPanel.Panel panel; BpbPro.Session session; Dictionary<string, object> settings;
	/// <summary>The settings read last (config builder defaults: UUID, Trojan password, fingerprint).</summary>
	internal static Dictionary<string, object> Last;

	internal SettingsForm(Action<string> log, Action changed)
	{
		this.log = log; this.changed = changed;
		Text = "تنظیمات پنل BPB"; Width = 520; Height = 760; StartPosition = FormStartPosition.CenterParent; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
		BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.F(9f); MinimizeBox = MaximizeBox = ShowIcon = ShowInTaskbar = false;
		panel = BpbPanel.LoadPanel(PanelsPage.Dir);
		var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, RightToLeft = RightToLeft.Yes, Padding = new Padding(10, 6, 10, 4), BackColor = Theme.Bg };
		ProUi.Label(top, panel == null ? "پنلی ذخیره نشده؛ اول «ساخت پنل BPB»" : "پنل: " + panel.Host + " • همهٔ تنظیمات صفحهٔ پنل (به جز ربات تلگرام)", false, 470);
		var r1 = ProUi.Row(top);
		ProUi.Btn(r1, "ورود به پنل", LoadAsync, log);
		ProUi.Btn(r1, "ذخیرهٔ تنظیمات", SaveAsync, log);
		ProUi.Btn(r1, "باز کردن پنل در مرورگر", () => { try { if (panel != null) System.Diagnostics.Process.Start(panel.Url); } catch { } return Task.CompletedTask; }, log);
		var r2 = ProUi.Row(top);
		ProUi.Btn(r2, "بازگردانی تنظیمات پیش‌فرض", ResetAsync, log);
		ProUi.Btn(r2, "تغییر رمز پنل", PasswordAsync, log);
		ProUi.Btn(r2, "تازه‌سازی حساب‌های Warp", WarpAsync, log);
		state = ProUi.Label(top, "«ورود به پنل» تنظیمات فعلی پنل را می‌خواند. تغییر UUID، رمز Trojan، مسیر، Proxy IP، NAT64، fallback یا DoH پنل را دوباره روی کلادفلر می‌سازد.", false, 470);
		tabs = new TabControl { Dock = DockStyle.Fill, RightToLeftLayout = true, RightToLeft = RightToLeft.Yes, Font = Theme.F(8.5f) };
		foreach (var sec in BpbPro.Fields.Select(x => x.Section).Distinct())
		{
			var page = new TabPage(sec) { BackColor = Theme.Bg, ForeColor = Theme.Fg };
			var fl = ProUi.Flow(); page.Controls.Add(fl);
			foreach (var fd in BpbPro.Fields.Where(x => x.Section == sec))
			{
				Control c;
				if (fd.Kind == BpbPro.Kind.Bool) c = ProUi.Check(fl, fd.Label);
				else
				{
					ProUi.Label(fl, fd.Label + " (" + fd.Key + ")", true);
					c = fd.Kind == BpbPro.Kind.Choice ? ProUi.Combo(fl, 440, fd.Options)
						: ProUi.Box(fl, 440, multi: fd.Kind == BpbPro.Kind.Lines || fd.Kind == BpbPro.Kind.Noises);
				}
				c.Enabled = false; inputs[fd.Key] = c;
			}
			tabs.TabPages.Add(page);
		}
		Controls.Add(tabs); Controls.Add(top);
		Shown += async (s, e) => { if (panel != null) await LoadAsync(); };
	}

	async Task<bool> SessionAsync()
	{
		if (panel == null) { state.ForeColor = Theme.Red; state.Text = Err.Note(BpbPro.LoginFailed, "پنلی ذخیره نشده"); return false; }
		if (session != null) return true;
		state.ForeColor = Theme.Dim; state.Text = "ورود به پنل…";
		var (s, why) = await BpbPro.LoginAsync(BpbPanel.RealIo(), panel, CancellationToken.None);
		if (s == null) { ProUi.Say(state, why, ""); log(state.Text); return false; }
		session = s; return true;
	}

	async Task LoadAsync()
	{
		session = null;
		if (!await SessionAsync()) return;
		state.ForeColor = Theme.Dim; state.Text = "دریافت تنظیمات…";
		var (d, why) = await BpbPro.GetSettingsAsync(BpbPanel.RealIo(), panel, session, CancellationToken.None);
		if (d == null) { ProUi.Say(state, why, ""); log(state.Text); return; }
		settings = d; Last = d;
		foreach (var fd in BpbPro.Fields)
		{
			if (!inputs.TryGetValue(fd.Key, out var c)) continue;
			bool has = d.TryGetValue(fd.Key, out var v);
			c.Enabled = has;
			var text = BpbPro.ToText(v, fd.Kind);
			if (c is CheckBox cb) cb.Checked = text == "1";
			else if (c is ComboBox co) { if (!co.Items.Contains(text) && text != "") co.Items.Add(text); co.SelectedItem = text; }
			else if (c is TextBox tb) tb.Text = text.Replace("\n", "\r\n");
		}
		state.ForeColor = Theme.Green; state.Text = "تنظیمات پنل خوانده شد (نسخهٔ پنل " + (d.TryGetValue("panelVersion", out var pv) ? pv : "?") + ")";
	}

	async Task SaveAsync()
	{
		if (settings == null) { state.ForeColor = Theme.Amber; state.Text = "اول «ورود به پنل»"; return; }
		var edited = new Dictionary<string, object>(settings);
		var bad = new List<string>();
		foreach (var fd in BpbPro.Fields)
		{
			if (!inputs.TryGetValue(fd.Key, out var c) || !c.Enabled) continue;
			string text = c is CheckBox cb ? (cb.Checked ? "1" : "0") : c is ComboBox co ? co.SelectedItem as string ?? co.Text : c.Text;
			var (v, why) = BpbPro.FromText(fd, text);
			if (why != null) bad.Add(why); else edited[fd.Key] = v;
		}
		if (bad.Count > 0) { state.ForeColor = Theme.Red; state.Text = Err.Note(BpbPro.SaveFailed, string.Join("؛ ", bad)); return; }
		if (!await SessionAsync()) return;
		state.ForeColor = Theme.Dim; state.Text = "ذخیرهٔ تنظیمات…";
		var w = await BpbPro.SaveSettingsAsync(BpbPanel.RealIo(), panel, session, edited, CancellationToken.None);
		if (w != null) { ProUi.Say(state, w, ""); log(state.Text); return; }
		settings = edited; Last = edited;
		await AfterChangeAsync(edited);
	}

	/// <summary>New secure path / UUID / Trojan password into panel.txt, then the subscription again (the worker may need a few seconds after a redeploy).</summary>
	async Task AfterChangeAsync(Dictionary<string, object> now)
	{
		panel = BpbPro.Applied(panel, now);
		BpbPanel.SavePanel(PanelsPage.Dir, panel);
		state.ForeColor = Theme.Dim; state.Text = "تنظیمات ذخیره شد؛ دریافت دوبارهٔ کانفیگ‌ها…";
		(int Added, int Total, string Why) got = (0, 0, null);
		for (int i = 0; i < 4; i++)
		{
			got = await BpbPanel.FetchSubAsync(BpbPanel.RealIo(), PanelsPage.Dir, panel.SubUrl, CancellationToken.None);
			if (got.Why == null) break;
			await Task.Delay(3000);
		}
		changed?.Invoke();
		if (got.Why != null) { ProUi.Say(state, got.Why, ""); log("تنظیمات پنل BPB ذخیره شد ولی " + state.Text); return; }
		state.ForeColor = Theme.Green; state.Text = $"تنظیمات ذخیره شد؛ کانفیگ‌ها دوباره دریافت شدند ({got.Total})";
		log("پنل‌ها: " + state.Text);
	}

	async Task ResetAsync()
	{
		if (!ProUi.Confirm(this, "همهٔ تنظیمات پنل BPB به پیش‌فرض برگردد؟")) return;
		if (!await SessionAsync()) return;
		var w = await BpbPro.ResetSettingsAsync(BpbPanel.RealIo(), panel, session, CancellationToken.None);
		if (w != null) { ProUi.Say(state, w, ""); log(state.Text); return; }
		await LoadAsync();
		if (settings != null) await AfterChangeAsync(settings);
	}

	async Task WarpAsync()
	{
		if (!await SessionAsync()) return;
		var w = await BpbPro.UpdateWarpAsync(BpbPanel.RealIo(), panel, session, CancellationToken.None);
		ProUi.Say(state, w, "حساب‌های Warp پنل تازه شد");
	}

	async Task PasswordAsync()
	{
		if (panel == null) return;
		var pw = ProUi.Prompt(this, "تغییر رمز پنل", "رمز تازهٔ پنل (دست‌کم ۸ نویسه با حرف بزرگ، کوچک و رقم)", "", password: true);
		if (pw == null) return;
		if (BpbPro.PasswordWhy(pw, panel.Password) is string bad) { state.ForeColor = Theme.Red; state.Text = Err.Note(BpbPro.SaveFailed, bad); return; }
		if (!await SessionAsync()) return;
		var w = await BpbPro.ResetPasswordAsync(BpbPanel.RealIo(), panel, session, pw, CancellationToken.None);
		if (w != null) { ProUi.Say(state, w, ""); log(state.Text); return; }
		panel.Password = pw; BpbPanel.SavePanel(PanelsPage.Dir, panel); session = null;
		changed?.Invoke();
		state.ForeColor = Theme.Green; state.Text = "رمز پنل عوض شد و ذخیره شد";
		log("پنل‌ها: رمز پنل BPB عوض شد");
	}
}
