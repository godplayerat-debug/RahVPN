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
		"۱) در manager.route64.org حساب بسازید (رایگان؛ اگر باز نشد، اول RahVPN یا VPN خارجی را وصل کنید).\n" +
		"۲) «IPv6 Tunnelbroker ← Add tunnelbroker»: شهر نزدیک (مثلاً Frankfurt) و نوع WireGuard را انتخاب کنید.\n" +
		"۳) کانفیگ WireGuard (فایل ‎.conf) را دانلود کنید و متن آن را اینجا بچسبانید یا فایل را انتخاب کنید.\n" +
		"اتصال مستقیم route64 روی بعضی شبکه‌های ایران جواب نمی‌دهد؛ RahVPN آن را از داخل واسط (WARP/کانفیگ رایگان) وصل می‌کند. " +
		"خروجی IPv6 از route64 است و IPv4 از واسط می‌رود یا بسته می‌شود (گزینهٔ زیر دکمه). کلید خصوصی فقط رمزگذاری‌شده روی همین دستگاه می‌ماند.";

	/// <summary>true اگر کانفیگ ذخیره یا حذف شد (رابط تازه شود).</summary>
	internal static bool Ask(IWin32Window owner, IProgress<string> log)
	{
		using var f = new Form
		{
			Text = "کانفیگ route64 (خروجی IPv6)", ClientSize = new Size(560, 560), FormBorderStyle = FormBorderStyle.FixedDialog,
			StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
			RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, BackColor = Theme.Bg, ForeColor = Theme.Fg, Font = Theme.F(9.5f),
		};
		int y = 16;
		f.Controls.Add(new Label { Text = Steps, Bounds = new Rectangle(20, y, 520, 132), Font = Theme.F(9.5f) }); y += 140;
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
