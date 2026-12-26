using System;
using System.Drawing;
using System.Windows.Forms;

namespace Rah;

/// <summary>
/// ورود Ghostunnel: صفحهٔ راهنمای قدم‌به‌قدم (اول واسط غیرایرانی، بعد ورود)، ایمیل/رمز/کد دومرحله‌ای،
/// نمایش/پنهان‌کردن رمز و بررسی سادهٔ ورودی. رمز فقط در حافظه می‌ماند و ذخیره نمی‌شود؛ فقط توکن‌ها رمزگذاری‌شده می‌مانند.
/// </summary>
internal static class GhostForms
{
	internal const string Steps =
		"۱) Ghostunnel در ایران مستقیم فیلتر است؛ اول RahVPN (هر روشی) یا یک VPN با خروجی غیرایرانی را وصل کنید.\n" +
		"۲) ایمیل و رمز حساب Ghostunnel را وارد کنید (حساب ندارید؟ در سایت Ghostunnel با همان واسط بسازید).\n" +
		"۳) اگر ورود دومرحله‌ای دارید، کد را هم وارد کنید؛ وگرنه خالی بگذارید.\n" +
		"رمز ذخیره نمی‌شود؛ فقط توکن‌ها رمزگذاری‌شده می‌مانند و سهمیه در برنامه نشان داده می‌شود.";

	internal static bool ValidEmail(string e) => !string.IsNullOrWhiteSpace(e) && e.Trim().Contains("@") && e.Trim().Contains(".");

	internal static (string Email, string Password, string Otp) Ask(IWin32Window owner)
	{
		using var f = new Form
		{
			Text = "ورود به حساب Ghostunnel", ClientSize = new Size(540, 520), FormBorderStyle = FormBorderStyle.FixedDialog,
			StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
			RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, BackColor = Theme.Bg, ForeColor = Theme.Fg, Font = Theme.F(9.5f),
		};
		int y = 16;
		f.Controls.Add(new Label { Text = Steps, Bounds = new Rectangle(20, y, 500, 96), Font = Theme.F(9.5f) }); y += 104;
		Label L(string t) { var l = new Label { Text = t, Bounds = new Rectangle(20, y, 500, 22), Font = Theme.F(9.5f, FontStyle.Bold) }; y += 24; return l; }
		TextBox T(bool pass = false)
		{
			var t = new TextBox { Bounds = new Rectangle(20, y, 500, 32), Font = Theme.F(11f), UseSystemPasswordChar = pass, RightToLeft = RightToLeft.No, BackColor = Theme.Surface, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle };
			y += 40; return t;
		}
		f.Controls.Add(L("ایمیل")); var email = T(); f.Controls.Add(email);
		f.Controls.Add(L("رمز")); var pass = T(true); f.Controls.Add(pass);
		var show = new CheckBox { Text = "نمایش رمز", Bounds = new Rectangle(20, y, 160, 24), Font = Theme.F(9f), ForeColor = Theme.Dim };
		show.CheckedChanged += (s, e) => pass.UseSystemPasswordChar = !show.Checked;
		y += 30;
		f.Controls.Add(L("کد دومرحله‌ای (اگر دارید)")); var otp = T(); f.Controls.Add(otp);
		var err = new Label { Bounds = new Rectangle(20, y, 500, 22), Font = Theme.F(9f), ForeColor = Theme.Dim }; y += 28;
		var ok = new Button { Text = "ورود", Bounds = new Rectangle(20, y, 244, 40), Font = Theme.F(10.5f, FontStyle.Bold), FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Color.White };
		var cancel = new Button { Text = "لغو", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(276, y, 244, 40), Font = Theme.F(10f), FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface, ForeColor = Theme.Fg };
		ok.FlatAppearance.BorderColor = Theme.Line; cancel.FlatAppearance.BorderColor = Theme.Line;
		ok.Click += (s, e) =>
		{
			if (!ValidEmail(email.Text)) { err.Text = "ایمیل درست وارد نشده است"; email.Focus(); return; }
			if (pass.Text.Length == 0) { err.Text = "رمز را وارد کنید"; pass.Focus(); return; }
			f.DialogResult = DialogResult.OK; f.Close();
		};
		f.Controls.AddRange(new Control[] { show, err, ok, cancel });
		f.AcceptButton = ok; f.CancelButton = cancel;
		f.HandleCreated += (s, e) => Theme.TitleBar(f.Handle);
		if (f.ShowDialog(owner) != DialogResult.OK) return (null, null, null);
		return (email.Text.Trim(), pass.Text, otp.Text.Trim());
	}
}
