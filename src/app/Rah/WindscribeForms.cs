using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Rah;

/// <summary>
/// ورود Windscribe داخل راه: نام کاربری/رمز/کد دومرحله‌ای و کپچای ASCII خود Windscribe (AuthToken/login با
/// captcha_type=ascii). رمز فقط در همین پنجره و در یک درخواست ورود است؛ ذخیره و لاگ نمی‌شود و پنجره بعد از
/// بستن پاکش می‌کند. فقط نشست (WindscribeNet) رمزگذاری‌شده می‌ماند.
/// </summary>
internal static class WindscribeForms
{
	internal const string Steps =
		"۱) نام کاربری و رمز حساب Windscribe را وارد کنید (ایمیل نیست؛ همان نام کاربری). حساب ندارید؟ این پنجره را ببندید و «ساخت حساب رایگان Windscribe» را بزنید.\n" +
		"۲) «گرفتن کپچا» را بزنید؛ حروف کپچای ASCII را همان‌طور که می‌بینید تایپ کنید (اگر کپچا نیامد، مستقیم وارد می‌شوید).\n" +
		"۳) اگر ورود دومرحله‌ای دارید کدش را هم وارد کنید؛ وگرنه خالی بگذارید.\n" +
		"رمز ذخیره و لاگ نمی‌شود؛ فقط نشست Windscribe رمزگذاری‌شده روی همین کامپیوتر می‌ماند و کانفیگ‌ها خودشان گرفته می‌شوند.";

	/// <summary>
	/// The sign-in dialog. getToken(username) fetches the secure token + ASCII captcha (WindscribeNet);
	/// returns (username, password, code2fa, secureToken, captchaSolution), all null = cancelled.
	/// </summary>
	internal static (string User, string Password, string Code2fa, string Token, string Captcha) Ask(
		IWin32Window owner, Func<string, Task<(WindscribePlan.AuthToken Token, string Error)>> getToken)
	{
		using var f = new Form
		{
			Text = "ورود به حساب رایگان Windscribe", ClientSize = new Size(560, 640),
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
		f.Controls.Add(L("نام کاربری Windscribe")); var user = T(); f.Controls.Add(user);
		f.Controls.Add(L("رمز")); var pass = T(true); f.Controls.Add(pass);
		var show = new CheckBox { Text = "نمایش رمز", Bounds = new Rectangle(20, y, 160, 24), Font = Theme.F(9f), ForeColor = Theme.Dim };
		show.CheckedChanged += (s, e) => pass.UseSystemPasswordChar = !show.Checked;
		f.Controls.Add(show); y += 30;
		f.Controls.Add(L("کد دومرحله‌ای (اگر دارید)")); var otp = T(); f.Controls.Add(otp);
		var capBtn = new Button { Text = "گرفتن کپچا", Bounds = new Rectangle(20, y, 200, 34), Font = Theme.F(10f, FontStyle.Bold), FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface, ForeColor = Theme.Fg };
		capBtn.FlatAppearance.BorderColor = Theme.Line; f.Controls.Add(capBtn); y += 42;
		var art = new Label
		{
			Bounds = new Rectangle(20, y, 520, 110), Font = new Font("Consolas", 8f), RightToLeft = RightToLeft.No,
			BackColor = Theme.Surface, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle,
			Text = "کپچا هنوز گرفته نشده است", TextAlign = ContentAlignment.MiddleCenter,
		};
		f.Controls.Add(art); y += 118;
		f.Controls.Add(L("حروف کپچا")); var cap = T(); f.Controls.Add(cap);
		var err = new Label { Bounds = new Rectangle(20, y, 520, 36), Font = Theme.F(9f), ForeColor = Theme.Dim }; f.Controls.Add(err); y += 42;
		var ok = new Button { Text = "ورود و گرفتن کانفیگ‌ها", Bounds = new Rectangle(20, y, 254, 40), Font = Theme.F(10.5f, FontStyle.Bold), FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Color.White, Enabled = false };
		var cancel = new Button { Text = "لغو", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(286, y, 254, 40), Font = Theme.F(10f), FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface, ForeColor = Theme.Fg };
		ok.FlatAppearance.BorderColor = Theme.Line; cancel.FlatAppearance.BorderColor = Theme.Line;
		f.Controls.AddRange(new Control[] { ok, cancel });
		f.AcceptButton = ok; f.CancelButton = cancel;
		f.HandleCreated += (s, e) => Theme.TitleBar(f.Handle);

		string token = null; bool captchaNeeded = false;
		async void FetchCaptcha()
		{
			if (!WindscribePlan.ValidUsername(user.Text)) { err.Text = "نام کاربری درست وارد نشده است (ایمیل نیست)"; user.Focus(); return; }
			capBtn.Enabled = false; ok.Enabled = false; err.Text = "در حال گرفتن کپچا از Windscribe…";
			try
			{
				var (t, why) = await getToken(user.Text.Trim());
				if (t == null) { err.Text = why ?? "کپچا گرفته نشد"; token = null; return; }
				token = t.Token; captchaNeeded = t.CaptchaRequired;
				if (captchaNeeded)
				{
					art.Text = t.AsciiArt; art.TextAlign = ContentAlignment.TopLeft;
					err.Text = "حروف کپچا را تایپ کنید، بعد «ورود» را بزنید";
					cap.Focus();
				}
				else
				{
					art.Text = "این بار کپچا لازم نیست"; art.TextAlign = ContentAlignment.MiddleCenter;
					err.Text = "حالا «ورود و گرفتن کانفیگ‌ها» را بزنید";
				}
				ok.Enabled = true;
			}
			catch (Exception ex) { err.Text = "کپچا گرفته نشد (" + ex.GetType().Name + ")"; }
			finally { capBtn.Enabled = true; }
		}
		capBtn.Click += (s, e) => FetchCaptcha();
		user.TextChanged += (s, e) => { token = null; ok.Enabled = false; }; // the token is bound to the username
		ok.Click += (s, e) =>
		{
			if (!WindscribePlan.ValidUsername(user.Text)) { err.Text = "نام کاربری درست وارد نشده است (ایمیل نیست)"; user.Focus(); return; }
			if (pass.Text.Length == 0) { err.Text = "رمز را وارد کنید"; pass.Focus(); return; }
			if (token == null) { err.Text = "اول «گرفتن کپچا» را بزنید"; return; }
			if (captchaNeeded && cap.Text.Trim().Length == 0) { err.Text = "حروف کپچا را تایپ کنید"; cap.Focus(); return; }
			f.DialogResult = DialogResult.OK; f.Close();
		};
		var result = f.ShowDialog(owner);
		var answer = result == DialogResult.OK
			? (user.Text.Trim(), pass.Text, otp.Text.Trim(), token, cap.Text.Trim())
			: (null, null, null, null, null);
		pass.Text = ""; cap.Text = ""; otp.Text = ""; // the password does not outlive the dialog
		return answer;
	}
}
