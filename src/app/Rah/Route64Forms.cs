using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Rah;

/// <summary>
/// وارد کردن کانفیگ route64: راهنمای قدم‌به‌قدم فارسی (manager.route64.org ← ساخت تونل WireGuard ← دانلود ‎.conf)،
/// چسباندن متن یا انتخاب فایل، و حذف کانفیگ ذخیره‌شده. کلید خصوصی فقط رمزگذاری‌شده (DPAPI) می‌ماند و لاگ نمی‌شود.
/// </summary>
internal static class Route64Forms
{
	internal const string Steps =
		"حساب route64 را وارد کنید؛ RahVPN خودش وارد می‌شود، تونل WireGuard می‌سازد و کانفیگ را می‌گیرد. رمز ذخیره نمی‌شود.\n" +
		"اگر manager مستقیم باز نمی‌شود، اول یک روش دیگر (خودکار/WARP) را وصل کنید و بعد این دکمه را بزنید.\n" +
		"حساب ندارید؟ در manager.route64.org رایگان بسازید و برگردید. وارد کردن دستی کانفیگ پایین پنجره فقط پشتیبان است.";

	/// <summary>true اگر کانفیگ ذخیره یا حذف شد (رابط تازه شود).</summary>
	internal static bool Ask(IWin32Window owner, IProgress<string> log)
	{
		using var f = new Form
		{
			Text = "route64 (خروجی IPv6)", ClientSize = new Size(560, 660), FormBorderStyle = FormBorderStyle.FixedDialog,
			StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
			RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, BackColor = Theme.Bg, ForeColor = Theme.Fg, Font = Theme.F(9.5f),
		};
		int y = 16;
		f.Controls.Add(new Label { Text = Steps, Bounds = new Rectangle(20, y, 520, 84), Font = Theme.F(9.5f) }); y += 92;
		var userBox = new TextBox { Bounds = new Rectangle(20, y, 256, 34), Font = Theme.F(10f), BackColor = Theme.Surface, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle, RightToLeft = RightToLeft.No };
		var passBox = new TextBox { Bounds = new Rectangle(284, y, 256, 34), Font = Theme.F(10f), BackColor = Theme.Surface, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle, RightToLeft = RightToLeft.No, UseSystemPasswordChar = true };
		f.Controls.Add(new Label { Text = "نام کاربری / ایمیل", Bounds = new Rectangle(20, y - 22, 256, 20), Font = Theme.F(9f), ForeColor = Theme.Dim });
		f.Controls.Add(new Label { Text = "رمز", Bounds = new Rectangle(284, y - 22, 256, 20), Font = Theme.F(9f), ForeColor = Theme.Dim });
		f.Controls.AddRange(new Control[] { userBox, passBox }); y += 46;
		var auto = new Button { Text = Route64Plan.LoginButton, Bounds = new Rectangle(20, y, 520, 44), Font = Theme.F(10f, FontStyle.Bold), FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Color.White };
		auto.FlatAppearance.BorderColor = Theme.Line; f.Controls.Add(auto); y += 56;
		var box = new TextBox
		{
			Multiline = true, ScrollBars = ScrollBars.Vertical, WordWrap = false, Bounds = new Rectangle(20, y, 520, 180),
			Font = new Font("Consolas", 8.5f), BackColor = Theme.Surface, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle, RightToLeft = RightToLeft.No,
		};
		y += 188;
		var err = new Label { Bounds = new Rectangle(20, y, 520, 36), Font = Theme.F(9f), ForeColor = Theme.Dim }; y += 42;
		Button B(string t, int x, int w, bool accent = false) => new Button
		{
			Text = t, Bounds = new Rectangle(x, y, w, 40), Font = Theme.F(9.5f, accent ? FontStyle.Bold : FontStyle.Regular),
			FlatStyle = FlatStyle.Flat, BackColor = accent ? Theme.Accent : Theme.Surface, ForeColor = accent ? Color.White : Theme.Fg,
		};
		var save = B("ذخیرهٔ کانفیگ", 20, 164, true);
		var file = B("انتخاب فایل ‎.conf", 192, 164);
		var site = B("باز کردن manager.route64.org", 364, 176);
		foreach (var b in new[] { save, file, site }) b.FlatAppearance.BorderColor = Theme.Line;
		y += 48;
		var del = B("حذف کانفیگ ذخیره‌شده", 20, 164); del.FlatAppearance.BorderColor = Theme.Line;
		del.Enabled = Route64Net.HasConfig;
		var cancel = B("لغو", 376, 164); cancel.DialogResult = DialogResult.Cancel; cancel.FlatAppearance.BorderColor = Theme.Line;
		bool changed = false;
		System.Threading.CancellationTokenSource setupCts = null;
		bool closing = false;
		// بستن پنجره وسط ورود، درخواست را لغو می‌کند؛ بعد از بسته‌شدن هیچ کنترلی دست نمی‌خورد.
		f.FormClosing += (s, e) => { closing = true; try { setupCts?.Cancel(); } catch { } };
		// Enter وقتی فوکوس روی نام کاربری/رمز است یعنی ورود، نه ذخیرهٔ کانفیگ دستی.
		void EnterSignIn(object s, KeyEventArgs e)
		{
			if (e.KeyCode != Keys.Enter) return;
			e.SuppressKeyPress = true;
			if (auto.Enabled) auto.PerformClick();
		}
		userBox.KeyDown += EnterSignIn;
		passBox.KeyDown += EnterSignIn;
		auto.Click += async (s2, e2) =>
		{
			if (setupCts != null) return;
			string user = userBox.Text, pass = passBox.Text;
			passBox.Clear(); // رمز پیش از هر await از صفحه پاک می‌شود؛ فقط در متغیر محلی تا پایان درخواست می‌ماند
			auto.Enabled = false; userBox.Enabled = false; passBox.Enabled = false;
			err.Text = "در حال ورود و ساخت تونل…";
			var cts = new System.Threading.CancellationTokenSource();
			setupCts = cts;
			cts.CancelAfter(TimeSpan.FromSeconds(90)); // سقف کل ورود و ساخت تونل
			string why;
			try { why = await Route64Net.SetupAsync(user, pass, log, cts.Token); }
			catch (OperationCanceledException) { why = closing ? Route64Plan.CancelledError : Route64Plan.TimeoutError; }
			catch (Exception ex) { why = "ورود route64 ناموفق بود (" + ex.GetType().Name + ")"; }
			finally { if (setupCts == cts) setupCts = null; cts.Dispose(); }
			if (closing || f.IsDisposed) return;
			auto.Enabled = true; userBox.Enabled = true; passBox.Enabled = true;
			if (why != null) { err.Text = why; passBox.Focus(); return; }
			changed = true; f.DialogResult = DialogResult.OK; f.Close();
		};
		save.Click += (s, e) =>
		{
			var (cfg, perr) = Route64Plan.Parse(box.Text);
			if (cfg == null) { err.Text = "[" + Route64Plan.BadConfig + "] " + perr; box.Focus(); return; }
			var serr = Route64Net.Save(box.Text);
			if (serr != null) { err.Text = "[" + Route64Plan.BadConfig + "] " + serr; return; }
			foreach (var w in cfg.Warnings) log?.Report("⚠ route64: " + w);
			log?.Report("route64: کانفیگ ذخیره شد (رمزگذاری‌شده) — " + cfg.Summary + "؛ «اتصال» را بزنید");
			changed = true; f.DialogResult = DialogResult.OK; f.Close();
		};
		file.Click += (s, e) =>
		{
			using var dlg = new OpenFileDialog { Filter = "WireGuard config (*.conf)|*.conf|همهٔ فایل‌ها (*.*)|*.*", Title = "کانفیگ route64" };
			if (dlg.ShowDialog(f) != DialogResult.OK) return;
			try { box.Text = File.ReadAllText(dlg.FileName); err.Text = "فایل خوانده شد؛ «ذخیرهٔ کانفیگ» را بزنید"; }
			catch (Exception ex) { err.Text = "فایل خوانده نشد: " + ex.GetType().Name; }
		};
		site.Click += (s, e) => { try { System.Diagnostics.Process.Start(Route64Plan.ManagerUrl); } catch { err.Text = Route64Plan.ManagerUrl; } };
		del.Click += (s, e) =>
		{
			Route64Net.Clear();
			log?.Report("route64: کانفیگ ذخیره‌شده حذف شد");
			changed = true; f.DialogResult = DialogResult.OK; f.Close();
		};
		f.Controls.AddRange(new Control[] { box, err, save, file, site, del, cancel });
		f.AcceptButton = save; f.CancelButton = cancel;
		f.HandleCreated += (s, e) => Theme.TitleBar(f.Handle);
		f.ShowDialog(owner);
		return changed;
	}
}
