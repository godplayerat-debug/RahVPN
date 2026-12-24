using System;
using System.Drawing;
using System.Windows.Forms;

namespace Rah;

/// <summary>
/// 0.12.2-pro-panels: the «پنل‌ها» section (only with «گزینه‌های حرفه‌ای»; icon tabs «اتصال» / «پنل‌ها» in MainForm).
/// 0.12.3 (owner order 2026-12-24: remove everything related to BPB from Windows): the BPB panel (Cloudflare token, «ساخت پنل BPB», Proxy IP,
/// «دریافت از پنل», «ساخت کانفیگ», «تنظیمات پنل BPB», the saved BPB config list) is gone. The section stays as the home of future panels
/// (owner list for a later round: LAN sharing, Apps Script relay, manual Tor …) and shows what it holds now: nothing yet, said plainly.
/// </summary>
internal sealed class PanelsPage : Panel
{
	readonly FlowLayoutPanel flow;
	// 0.12.2-pro-panels: the page scrolls in the app's own themed ScrollBody (no native light scrollbar)
	readonly ScrollBody scroll;
	bool fitting;
	internal const string Title = "پنل‌ها", MainTitle = "اتصال";
	internal const string EmptyNote = "فعلاً پنلی در این بخش نیست؛ پنل‌های تازه در نسخه‌های بعد همین‌جا اضافه می‌شوند.";

	internal PanelsPage()
	{
		RightToLeft = RightToLeft.Yes; BackColor = Theme.Bg; Visible = false; Name = "panelsPage";
		scroll = new ScrollBody { Dock = DockStyle.Fill, BackColor = Theme.Bg, RightToLeft = RightToLeft.No, TabStop = false, Name = "panelsScroll" };
		Controls.Add(scroll);
		flow = new FlowLayoutPanel { Location = Point.Empty, Width = PageWidth, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = false, RightToLeft = RightToLeft.Yes, Padding = new Padding(PagePad, 6, PagePad, 12), BackColor = Theme.Bg, Name = "panelsFlow" };
		scroll.Content.Controls.Add(flow);
		flow.Layout += (s, e) => Fit();
		Head(Title, 12f);
		var note = new Label { Text = EmptyNote, AutoSize = true, MinimumSize = new Size(RowWidth, 0), MaximumSize = new Size(RowWidth, 0), // full row width (same margins as later panel rows)
			 Font = Theme.F(9f), ForeColor = Theme.Dim, Margin = new Padding(0, 6, 0, 4), Name = "panelsEmpty" };
		flow.Controls.Add(note);
	}

	const int MainFormWidth = 380;
	/// <summary>Width of the page (the main window's body: MainForm W − 2).</summary>
	internal const int PageWidth = MainFormWidth - 2;
	/// <summary>Width of every full-width row. The RTL top-down flow puts a full-width row at x = page − padding (left + right) − width
	/// (CI uitest: 8..346 with padding 16 + 16, 8..338 with padding 24 + 16). 0.12.2-ui polish (gui shots 51530504359: 40 px empty on the right,
	/// 16 on the left): padding 8 + 8 and «− 16» → rows at x 16..362, the same 16 px margin on both sides, clear of the thumb at x 5..11.</summary>
	internal const int PagePad = 8;
	internal const int RowWidth = PageWidth - 2 * PagePad - 16;
	/// <summary>The flow is as tall as its content; the ScrollBody scrolls it (wheel, themed thumb, WM_VSCROLL).</summary>
	void Fit()
	{
		if (fitting) return;
		fitting = true;
		try
		{
			int wd = scroll.ClientSize.Width > 0 ? scroll.ClientSize.Width : PageWidth;
			int h = flow.GetPreferredSize(new Size(wd, 0)).Height;
			if (flow.Width != wd || flow.Height != h) flow.Bounds = new Rectangle(0, 0, wd, h);
			if (scroll.ContentHeight != h) scroll.ContentHeight = h;
		}
		finally { fitting = false; }
	}
	protected override void OnResize(EventArgs e) { base.OnResize(e); if (scroll != null) Fit(); }

	void Head(string t, float size) => flow.Controls.Add(new Label { Text = t, AutoSize = true, Font = Theme.F(size, FontStyle.Bold), ForeColor = Theme.Fg, Margin = new Padding(0, 10, 0, 2) });

	/// <summary>Theme change: repaint every child with the current palette.</summary>
	internal void ApplyTheme()
	{
		BackColor = flow.BackColor = scroll.BackColor = Theme.Bg;
		void Walk(Control c)
		{
			foreach (Control x in c.Controls)
			{
				if (x is TextBox t) { t.BackColor = Theme.Surface; t.ForeColor = Theme.Fg; }
				else if (x is Button b) { b.BackColor = Theme.Surface2; b.ForeColor = Theme.Fg; b.FlatAppearance.BorderColor = Theme.Line; }
				else if (x is ComboBox cb) { cb.BackColor = Theme.Surface; cb.ForeColor = Theme.Fg; }
				else if (x is LinkLabel) { }
				else if (x is Label l) { if (l.ForeColor != Theme.Green && l.ForeColor != Theme.Red && l.ForeColor != Theme.Amber) l.ForeColor = l.Font.Bold ? Theme.Fg : Theme.Dim; }
				else x.BackColor = Theme.Bg;
				Walk(x);
			}
		}
		Walk(this);
	}
}
