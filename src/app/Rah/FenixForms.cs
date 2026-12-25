using System;
using System.Drawing;
using System.Windows.Forms;

namespace Rah;

/// <summary>
/// 0.13.0-test3: in-app dialogs of the free Firefox VPN sign-in — Mozilla account email + password (the password is handed to
/// FenixNet.SignInAsync once and never stored or logged) with a «create a free Firefox account» link, and the emailed-code dialog.
/// </summary>
internal sealed class FenixForm : Form
{
	readonly TextBox a, b;
	internal string Value => a.Text.Trim();
	internal string Secret => b?.Text ?? "";

	FenixForm(string title, string note, string label1, bool login)
	{
		Text = title; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
		FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
		BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.F(9.5f); ClientSize = new Size(420, login ? 270 : 190);
		int y = 14;
		var n = new Label { Text = note, AutoSize = false, Bounds = new Rectangle(14, y, 392, 44), ForeColor = Theme.Dim }; Controls.Add(n); y += 48;
		Controls.Add(new Label { Text = label1, AutoSize = false, Bounds = new Rectangle(14, y, 392, 20) }); y += 22;
		a = new TextBox { Bounds = new Rectangle(14, y, 392, 26), RightToLeft = RightToLeft.No, BackColor = Theme.Surface, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle };
		Controls.Add(a); y += 34;
		if (login)
		{
			Controls.Add(new Label { Text = "رمز عبور (ذخیره نمی‌شود)", AutoSize = false, Bounds = new Rectangle(14, y, 392, 20) }); y += 22;
			b = new TextBox { Bounds = new Rectangle(14, y, 392, 26), RightToLeft = RightToLeft.No, UseSystemPasswordChar = true, BackColor = Theme.Surface, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle };
			Controls.Add(b); y += 34;
			var link = new LinkLabel { Text = "حساب موزیلا ندارید؟ ساخت حساب رایگان فایرفاکس", AutoSize = false, Bounds = new Rectangle(14, y, 392, 22), LinkColor = Theme.Sky, ActiveLinkColor = Theme.Teal };
			link.LinkClicked += (s, e) => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(FenixPlan.SignupUrl) { UseShellExecute = true }); } catch { } };
			Controls.Add(link); y += 28;
		}
		var ok = new Button { Text = login ? "ورود" : "تأیید کد", DialogResult = DialogResult.OK, Bounds = new Rectangle(14, y, 120, 30), FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Color.White };
		var no = new Button { Text = "انصراف", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(142, y, 100, 30), FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface, ForeColor = Theme.Fg };
		Controls.Add(ok); Controls.Add(no); AcceptButton = ok; CancelButton = no;
		ClientSize = new Size(420, y + 44);
		HandleCreated += (s, e) => Theme.TitleBar(Handle);
	}

	/// <summary>Email + password; null = cancelled.</summary>
	internal static (string Email, string Password)? AskLogin(IWin32Window owner)
	{
		using var f = new FenixForm("VPN فایرفاکس — ورود به حساب موزیلا",
			"با حساب رایگان موزیلا (Firefox) وارد شوید. رمز عبور فقط برای همین ورود به موزیلا فرستاده می‌شود (به‌صورت مشتق‌شده) و جایی ذخیره نمی‌شود.",
			"ایمیل حساب موزیلا", true);
		return f.ShowDialog(owner) == DialogResult.OK ? (f.Value, f.Secret) : null;
	}

	/// <summary>The code Mozilla emailed; null = cancelled.</summary>
	internal static string AskCode(IWin32Window owner, string note)
	{
		using var f = new FenixForm("VPN فایرفاکس — کد ایمیل", note, "کد", false);
		return f.ShowDialog(owner) == DialogResult.OK && f.Value.Length > 0 ? f.Value : null;
	}
}
