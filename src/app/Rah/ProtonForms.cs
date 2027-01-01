using System;
using System.Drawing;
using System.Windows.Forms;

namespace Rah;

/// <summary>ورود Proton داخل راه: نام کاربری/رمز (+ کد دومرحله‌ای). رمز فقط در همین پنجره و محاسبهٔ SRP است؛ ذخیره و لاگ نمی‌شود.</summary>
internal static class ProtonForms
{
	internal const string Steps =
		"۱) نام کاربری و رمز حساب Proton را وارد کنید. حساب ندارید؟ این پنجره را ببندید و «ساخت حساب رایگان Proton» را بزنید.\n" +
		"۲) اگر ورود دومرحله‌ای دارید کدش را هم وارد کنید؛ وگرنه خالی بگذارید.\n" +
		"رمز ذخیره و لاگ نمی‌شود و برای Proton هم ارسال نمی‌شود؛ فقط نشست رمزگذاری‌شده می‌ماند و سرورها خودشان گرفته می‌شوند، بدون دانلود کانفیگ.";

	internal static (string User, string Password, string Code2fa) Ask(IWin32Window owner)
	{
		using var f = new Form
		{
			Text = "ورود به Proton", ClientSize = new Size(560, 470),
			FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
			MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
			RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, BackColor = Theme.Bg, ForeColor = Theme.Fg, Font = Theme.F(9.5f),
		};
		int y = 16;
		f.Controls.Add(new Label { Text = Steps, Bounds = new Rectangle(20, y, 520, 92), Font = Theme.F(9.5f) }); y += 100;
		Label L(string t) { var l = new Label { Text = t, Bounds = new Rectangle(20, y, 520, 22), Font = Theme.F(9.5f, FontStyle.Bold) }; y += 24; return l; }
		TextBox T(bool pass = false)
		{
			var t = new TextBox { Bounds = new Rectangle(20, y, 520, 32), Font = Theme.F(11f), UseSystemPasswordChar = pass, RightToLeft = RightToLeft.No, BackColor = Theme.Surface, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle };
			y += 40; return t;
		}
		f.Controls.Add(L("نام کاربری یا ایمیل Proton")); var user = T(); f.Controls.Add(user);
		f.Controls.Add(L("رمز")); var pass = T(true); f.Controls.Add(pass);
		var show = new CheckBox { Text = "نمایش رمز", Bounds = new Rectangle(20, y, 160, 24), Font = Theme.F(9f), ForeColor = Theme.Dim };
		show.CheckedChanged += (s, e) => pass.UseSystemPasswordChar = !show.Checked;
		f.Controls.Add(show); y += 30;
		f.Controls.Add(L("کد دومرحله‌ای (اگر دارید)")); var otp = T(); f.Controls.Add(otp);
		var err = new Label { Bounds = new Rectangle(20, y, 520, 30), Font = Theme.F(9f), ForeColor = Theme.Dim }; f.Controls.Add(err); y += 36;
		var ok = new Button { Text = "ورود و آماده‌کردن سرورها", Bounds = new Rectangle(20, y, 254, 40), Font = Theme.F(10.5f, FontStyle.Bold), FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Color.White };
		var cancel = new Button { Text = "لغو", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(286, y, 254, 40), Font = Theme.F(10f), FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface, ForeColor = Theme.Fg };
		ok.FlatAppearance.BorderColor = Theme.Line; cancel.FlatAppearance.BorderColor = Theme.Line;
		f.Controls.AddRange(new Control[] { ok, cancel });
		f.AcceptButton = ok; f.CancelButton = cancel;
		f.HandleCreated += (s, e) => Theme.TitleBar(f.Handle);
		ok.Click += (s, e) =>
		{
			if (!ProtonPlan.ValidUsername(user.Text)) { err.Text = "نام کاربری درست وارد نشده است"; user.Focus(); return; }
			if (pass.Text.Length == 0) { err.Text = "رمز را وارد کنید"; pass.Focus(); return; }
			f.DialogResult = DialogResult.OK; f.Close();
		};
		var result = f.ShowDialog(owner);
		var answer = result == DialogResult.OK ? (user.Text.Trim(), pass.Text, otp.Text.Trim()) : (null, null, null);
		pass.Text = ""; otp.Text = "";
		return answer;
	}
}
