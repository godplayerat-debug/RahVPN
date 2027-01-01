using System;
using System.Drawing;
using System.Windows.Forms;

namespace Rah;

/// <summary>TunnelBear in-app login dialog: email + password, password cleared on close,
/// never stored or logged.</summary>
internal static class TunnelBearForms
{
	internal static (string Email, string Password) Ask(IWin32Window owner)
	{
		using var f = new Form
		{
			Text = "ورود به TunnelBear", RightToLeft = RightToLeft.Yes, RightToLeftLayout = true,
			FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false,
			ClientSize = new Size(460, 300), StartPosition = FormStartPosition.CenterParent,
			BackColor = Theme.Bg, ForeColor = Theme.Fg, Font = Theme.F(10.5f),
		};
		var info = new Label { Text = TunnelBearPlan.Desc + "\n" + TunnelBearPlan.GhostNote, AutoSize = false, Bounds = new Rectangle(16, 12, 428, 72), ForeColor = Theme.Dim };
		var emailLbl = new Label { Text = "ایمیل حساب TunnelBear:", AutoSize = false, Bounds = new Rectangle(16, 92, 428, 24) };
		var email = new TextBox { Bounds = new Rectangle(16, 118, 428, 30), RightToLeft = RightToLeft.No };
		var passLbl = new Label { Text = "رمز حساب:", AutoSize = false, Bounds = new Rectangle(16, 156, 428, 24) };
		var pass = new TextBox { Bounds = new Rectangle(16, 182, 428, 30), UseSystemPasswordChar = true, RightToLeft = RightToLeft.No };
		var ok = new Button { Text = "ورود و آماده‌سازی سرورها", Bounds = new Rectangle(16, 232, 210, 40), DialogResult = DialogResult.OK };
		var cancel = new Button { Text = "لغو", Bounds = new Rectangle(238, 232, 120, 40), DialogResult = DialogResult.Cancel };
		foreach (var t in new[] { email, pass }) { t.BackColor = Theme.Surface; t.ForeColor = Theme.Fg; t.BorderStyle = BorderStyle.FixedSingle; }
		f.Controls.AddRange(new Control[] { info, emailLbl, email, passLbl, pass, ok, cancel });
		f.AcceptButton = ok; f.CancelButton = cancel;
		var result = f.ShowDialog(owner);
		string e = email.Text, p = pass.Text;
		pass.Clear();
		return result == DialogResult.OK ? (e, p) : (null, null);
	}
}
