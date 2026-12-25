using System;
using System.Drawing;
using System.Windows.Forms;

namespace Rah;

/// <summary>0.13.0-test5: پنجرهٔ ورود Ghostunnel (ایمیل/رمز/کد دومرحله‌ای). رمز فقط در حافظه می‌ماند و ذخیره نمی‌شود.</summary>
internal static class GhostForms
{
	internal static (string Email, string Password, string Otp) Ask(IWin32Window owner)
	{
		using var f = new Form
		{
			Text = "ورود به حساب Ghostunnel", Width = 420, Height = 330, FormBorderStyle = FormBorderStyle.FixedDialog,
			StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, RightToLeft = RightToLeft.Yes,
		};
		var note = new Label
		{
			Text = "API ‏Ghostunnel در ایران مستقیم فیلتر است؛ اول RahVPN (هر روشی) یا یک VPN با خروجی غیرایرانی را وصل کنید، بعد وارد شوید.\nرمز ذخیره نمی‌شود؛ فقط توکن‌ها رمزگذاری‌شده می‌مانند.",
			Bounds = new Rectangle(16, 12, 372, 52), Font = Theme.F(9f),
		};
		Label L(string t, int y) => new Label { Text = t, Bounds = new Rectangle(16, y, 372, 20), Font = Theme.F(9f, FontStyle.Bold) };
		TextBox T(int y, bool pass = false) => new TextBox { Bounds = new Rectangle(16, y, 372, 28), Font = Theme.F(10f), UseSystemPasswordChar = pass, RightToLeft = RightToLeft.No };
		var email = T(88); var pass = T(148, true); var otp = T(208);
		var ok = new Button { Text = "ورود", Bounds = new Rectangle(16, 252, 180, 36), DialogResult = DialogResult.OK, Font = Theme.F(10f, FontStyle.Bold) };
		var cancel = new Button { Text = "لغو", Bounds = new Rectangle(208, 252, 180, 36), DialogResult = DialogResult.Cancel, Font = Theme.F(10f) };
		f.Controls.AddRange(new Control[] { note, L("ایمیل", 66), email, L("رمز", 126), pass, L("کد دومرحله‌ای (اگر دارید)", 186), otp, ok, cancel });
		f.AcceptButton = ok; f.CancelButton = cancel;
		if (f.ShowDialog(owner) != DialogResult.OK) return (null, null, null);
		return (email.Text.Trim(), pass.Text, otp.Text.Trim());
	}
}
