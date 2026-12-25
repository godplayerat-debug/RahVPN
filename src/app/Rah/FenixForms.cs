using System;
using System.Drawing;
using System.Windows.Forms;

namespace Rah;

/// <summary>
/// 0.13.0-test4: the «VPN فایرفاکس» sign-in dialog. Mozilla's sign-in page is open in the user's own browser (password, sign-up or
/// «Continue with Google»); when it reaches Mozilla's success page the user copies its address (Ctrl+L, Ctrl+C) — the dialog watches the
/// clipboard while it is open and takes the code by itself (FenixPlan.ParseRedirect, our state only) — or pastes the address / code into the box.
/// The clipboard is read only while this dialog is open and never logged. Closes by itself at the 15-minute deadline.
/// </summary>
internal sealed class FenixCodeForm : Form
{
	readonly string state; readonly DateTime deadline; readonly Func<bool> reopen;
	readonly TextBox box; readonly Label note, left;
	readonly Timer tick = new Timer { Interval = 500 };
	string lastClip;
	internal string Code { get; private set; }

	FenixCodeForm(string state, DateTime deadline, Func<bool> reopen)
	{
		this.state = state; this.deadline = deadline; this.reopen = reopen;
		Text = "VPN فایرفاکس — ورود با حساب فایرفاکس (یا Google)"; RightToLeft = RightToLeft.Yes; RightToLeftLayout = true;
		FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
		BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.F(9.5f);
		int y = 14;
		Controls.Add(new Label { Text = Steps, AutoSize = false, Bounds = new Rectangle(14, y, 532, 150) }); y += 154;
		box = new TextBox { Bounds = new Rectangle(14, y, 532, 26), RightToLeft = RightToLeft.No, BackColor = Theme.Surface, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle };
		Controls.Add(box); y += 32;
		note = new Label { Text = "منتظر صفحهٔ موفقیت موزیلا…", AutoSize = false, Bounds = new Rectangle(14, y, 532, 36), ForeColor = Theme.Dim }; Controls.Add(note); y += 40;
		var again = new Button { Text = "باز کردن دوبارهٔ صفحهٔ ورود", Bounds = new Rectangle(14, y, 200, 30), FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface, ForeColor = Theme.Fg };
		var no = new Button { Text = "انصراف", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(222, y, 100, 30), FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface, ForeColor = Theme.Fg };
		left = new Label { AutoSize = false, Bounds = new Rectangle(410, y + 6, 136, 22), ForeColor = Theme.Dim };
		Controls.Add(again); Controls.Add(no); Controls.Add(left); CancelButton = no;
		ClientSize = new Size(560, y + 44);
		again.Click += (s, e) => note.Text = reopen() ? "صفحهٔ ورود دوباره در مرورگر باز شد" : "مرورگر باز نشد";
		box.TextChanged += (s, e) => Try(box.Text, true);
		tick.Tick += (s, e) => Poll();
		Shown += (s, e) => { tick.Start(); Poll(); };
		FormClosed += (s, e) => tick.Dispose();
		HandleCreated += (s, e) => Theme.TitleBar(Handle);
	}

	internal const string Steps =
		"۱) صفحهٔ ورود موزیلا در مرورگر شما باز شد. با ایمیل و رمز وارد شوید، یا «Continue with Google» را بزنید (حساب ندارید؟ همان‌جا بسازید).\n" +
		"۲) وقتی صفحهٔ «وارد شدید / Signed in» آمد، نشانی بالای مرورگر را کپی کنید (Ctrl+L و بعد Ctrl+C) — برنامه خودش آن را برمی‌دارد.\n" +
		"یا نشانی (یا کد) را اینجا بچسبانید:";

	void Poll()
	{
		var rest = deadline - DateTime.UtcNow;
		if (rest <= TimeSpan.Zero) { DialogResult = DialogResult.Cancel; Close(); return; }
		left.Text = $"مهلت: {(int)rest.TotalMinutes}:{rest.Seconds:00}";
		string clip = null;
		try { if (Clipboard.ContainsText()) clip = Clipboard.GetText(); } catch { }
		if (clip != null && clip != lastClip) { lastClip = clip; Try(clip, false); }
	}

	void Try(string text, bool pasted)
	{
		var r = FenixPlan.ParseRedirect(text, state, pasted);
		if (r == null) { if (pasted && text.Trim().Length > 0) note.Text = "این نشانی صفحهٔ موفقیت موزیلا نیست"; return; }
		if (r.Error != null) { note.Text = r.Error; return; }
		Code = r.Code; tick.Stop(); DialogResult = DialogResult.OK; Close();
	}

	/// <summary>The authorization code; null = cancelled or the deadline passed.</summary>
	internal static string Wait(IWin32Window owner, string state, DateTime deadline, Func<bool> reopen)
	{
		using var f = new FenixCodeForm(state, deadline, reopen);
		return f.ShowDialog(owner) == DialogResult.OK ? f.Code : null;
	}
}
