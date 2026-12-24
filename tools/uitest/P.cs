// 0.11.6: offscreen UI test. Compiles the app's own sources and renders real controls with DrawToBitmap into hidden windows
// (never shown on screen, never constructs MainForm — its constructor kills stray engines and touches the network).
// Each check covers one 0.11.6 UI fix and fails with the 0.11.3 code (tools/uimutants.ps1). Images land in ui-shots/.
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Rah {
static class UiTest
{
	static int fail;
	static void Ok(string name, bool cond, string detail = "")
	{
		Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
		if (!cond) fail++;
	}
	static readonly string Out = Path.Combine(Directory.GetCurrentDirectory(), "ui-shots");
	static Bitmap Render(Control c, Color bg, bool rtlLayout = true)
	{
		// پنجرهٔ میزبان بیرون صفحه، شفاف و بدون گرفتن فوکوس (فرزندان فقط وقتی والد «نمایان» است رسم می‌شوند)
		var host = new Host { RightToLeft = RightToLeft.Yes, RightToLeftLayout = rtlLayout, BackColor = bg, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
			Location = new Point(-32000, -32000), FormBorderStyle = FormBorderStyle.None, Size = new Size(c.Width + 20, c.Height + 20), Opacity = 0 };
		host.Controls.Add(c); host.Show(); Application.DoEvents();
		var b = new Bitmap(c.Width, c.Height); c.DrawToBitmap(b, new Rectangle(0, 0, c.Width, c.Height));
		host.Controls.Remove(c); host.Close();
		return b;
	}
	sealed class Host : Form { protected override bool ShowWithoutActivation => true; protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; return cp; } } } // NOACTIVATE | TOOLWINDOW
	static double Lum(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
	static void Save(Bitmap b, string n, int scale = 3) { using var big = new Bitmap(b, b.Width * scale, b.Height * scale); big.Save(Path.Combine(Out, n + ".png")); }

	[STAThread]
	static int Main(string[] a)
	{
		Directory.CreateDirectory(Out);
		Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
		Theme.Set(true);

		Console.WriteLine("── item 5: bidi marks render as nothing (no «LRI»/«PDI» boxes) ──");
		{
			string sub = "direct-nat64 • 18 ثانیه • IP 141.98.136.76 (DE)", iso = UiText.Isolate(sub);
			using var f = Theme.F(9f);
			int wRaw = TextRenderer.MeasureText(sub, f).Width, wIso = TextRenderer.MeasureText(iso, f).Width;
			// LRI/PDI: GDI draws a dotted box per mark (+72 px for this text on Windows 11); RLM is zero-width
			Ok("REPRO isolated subtitle is as wide as the plain text (0.11.6 LRI/PDI: +72 px of boxes)", Math.Abs(wIso - wRaw) <= 2, $"plain {wRaw} px, isolated {wIso} px");
			foreach (var (n, s) in new[] { ("bidi-plain", sub), ("bidi-isolated", iso) })
			{
				var l = new Label { Text = s, Font = Theme.F(9f), ForeColor = Theme.Fg, BackColor = Theme.Bg, Size = new Size(340, 24), TextAlign = ContentAlignment.MiddleCenter, RightToLeft = RightToLeft.Yes, UseMnemonic = false };
				using var b = Render(l, Theme.Bg); Save(b, n);
			}
			// ترتیب نمایشی: «18» باید کنار «ثانیه» باشد، نه کنار «direct-nat64». رندر تکه‌ها جدا: جای «18» بین «•»های دوم و اول از راست
			var lab = new Label { Text = iso, Font = Theme.F(9f), ForeColor = Color.White, BackColor = Color.Black, Size = new Size(400, 24), TextAlign = ContentAlignment.MiddleRight, RightToLeft = RightToLeft.Yes, UseMnemonic = false };
			using var bm = Render(lab, Color.Black);
			// ستون‌های جوهر از راست: «direct-nat64» راست‌ترین تکه است؛ پهنای آن (اندازه‌گیری جدا) باید اولین گروه جوهر از راست باشد
			int right = InkRight(bm), wName = TextRenderer.MeasureText("direct-nat64", f, Size.Empty, TextFormatFlags.NoPadding).Width;
			int gap = FirstGapLeftOf(bm, right - wName + 3);
			Ok("REPRO visual order: «direct-nat64» is the rightmost run, followed by « • » (0.11.3: «… direct-nat64 • 18»: «18» was rightmost)", right > 0 && gap > 0 && right - gap >= wName - 4 && right - gap <= wName + 6, $"ink right {right}, first gap at {gap}, name {wName} px");
		}

		Console.WriteLine("── item 6: hints fit one line under the combo ──");
		{
			using var f8 = Theme.F(8f);
			int width = 380 - 36 - 92 - 6; // cw2 in MainForm
			var lists = new (string N, Opt[] L)[] { ("Branches", Methods.Branches), ("DirectModeBranches", Methods.DirectModeBranches), ("WarpRoutes", Methods.WarpRoutes), ("HybridDirectRoutes", Methods.HybridDirectRoutes), ("DirectStrategies", Methods.DirectStrategies), ("OutlineTls", Methods.OutlineTls), ("FreeCountries", MainForm.FreeCountries) }; // 0.12.0-free-configs: + «کشور کانفیگ»
			var longOnes = lists.SelectMany(x => x.L.Select(o => (x.N, o, w: TextRenderer.MeasureText(o.Hint, f8).Width))).Where(x => x.w > width - 4).ToList();
			Ok("REPRO every hint under a combo fits one line (0.11.3: four were cut with «…»)", longOnes.Count == 0, string.Join("; ", longOnes.Select(x => $"{x.N}/{x.o.Id} {x.w}px")));
			Ok("full descriptions kept for the open list/tooltip", lists.All(x => x.L.All(o => o.Desc.Length >= o.Hint.Length)));
		}

		Console.WriteLine("── exit-prefs 1: Direct mode «راه خروج» has its four options back, default «خودکار» ──");
		{
			var d = Methods.DirectModeBranches;
			// 0.12.0-free-route (owner's request 2026-12-22): + «از راه کانفیگ رایگان» after NAT64
			Ok("REPRO Direct mode offers its exits (0.11.6 07d1fd2 cut it to one) + «کانفیگ رایگان»", d.Length == 5 && d.Select(o => o.Id).SequenceEqual(new[] { "race", "direct", "psiphon", "nat64", "free" }), string.Join(",", d.Select(o => o.Id)));
			Ok("first option is «خودکار (پیشنهادی)» (race)", d.Length > 0 && d[0].Id == "race" && d[0].Title == "خودکار (پیشنهادی)", d.Length > 0 ? d[0].Id + " " + d[0].Title : "");
			Ok("default Direct exit is «خودکار» (race)", Methods.DirectBranch == "race", Methods.DirectBranch);
			var dishonest = d.Where(o => o.Id != "direct" && (o.Title.Contains("مستقیم") || o.Title.Contains("بدون سرور"))).ToList();
			Ok("only the serverless option is titled «مستقیم/بدون سرور» (NAT64/Psiphon use servers)", dishonest.Count == 0, string.Join("; ", dishonest.Select(o => o.Id + " «" + o.Title + "»")));
			Methods.Apply(new[] { "direct.branch=nat64" });
			Ok("a saved Direct exit is kept (direct.branch=nat64)", Methods.DirectBranch == "nat64" && Methods.Lines().Contains("direct.branch=nat64"));
			Methods.Apply(new[] { "direct.branch=race" });
		}

		Console.WriteLine("── exit-prefs 4: «نوع اتصال» (scan.kind) is saved and loaded ──");
		{
			// 0.12.0-conn-time (user request 2026-12-21): new defaults — full scan and «خودکار (حداقل ۱۰ ثانیه)» — for fresh installs / unset keys only
			Ok("default is full scan («پیش‌فرض: اسکن کامل تا زمان تعیین‌شده»)", Methods.FullScan);
			Ok("default connect wait is «خودکار (حداقل ۱۰ ثانیه)» (connect.wait=-10)", Methods.ConnectSeconds == ConnectWait.AutoMin10 && Methods.Lines().Contains("connect.wait=-10"), string.Join(" ", Methods.Lines().Where(l => l.StartsWith("connect."))));
			Methods.Apply(new[] { "outline.branch=race" });
			Ok("a methods.txt without scan.kind / connect.wait keeps the new defaults", Methods.FullScan && Methods.ConnectSeconds == ConnectWait.AutoMin10);
			Methods.Apply(new[] { "connect.wait=0", "scan.kind=quick" });
			Ok("REPRO a saved old «خودکار» (connect.wait=0) and quick scan are kept, not migrated", Methods.ConnectSeconds == 0 && !Methods.FullScan && Methods.Lines().Contains("connect.wait=0") && Methods.Lines().Contains("scan.kind=quick"));
			foreach (var w in new[] { 10, 15, -10 })
			{
				Methods.Apply(new[] { "connect.wait=" + w });
				Ok($"connect.wait={w} loads and saves back", Methods.ConnectSeconds == w && Methods.Lines().Contains("connect.wait=" + w));
			}
			Methods.Apply(new[] { "connect.wait=45" });
			Ok("an invalid connect.wait falls back to the new default", Methods.ConnectSeconds == ConnectWait.AutoMin10);
			Methods.Apply(new[] { "scan.kind=quick" });
			Methods.Apply(new[] { "scan.kind=full" });
			Ok("REPRO methods.txt «scan.kind=full» loads as full scan", Methods.FullScan);
			Ok("REPRO full scan is written back to methods.txt (scan.kind=full)", Methods.Lines().Contains("scan.kind=full"), string.Join(" ", Methods.Lines().Where(l => l.StartsWith("scan."))));
			Methods.Apply(new[] { "scan.kind=quick" });
			Ok("scan.kind=quick switches back", !Methods.FullScan && Methods.Lines().Contains("scan.kind=quick"));
		}

		Console.WriteLine("── item 6: disabled dropdown keeps the dark look (no white frame) ──");
		{
			var combo = new FlatCombo { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface, ForeColor = Theme.Fg, Size = new Size(246, 30),
				Font = Theme.F(9.5f, FontStyle.Bold), DrawMode = DrawMode.OwnerDrawVariable, ItemHeight = 24, RightToLeft = RightToLeft.Yes };
			combo.Items.Add(Methods.WarpRoutes[3]); combo.SelectedIndex = 0; combo.Enabled = false;
			using var b = Render(combo, Theme.Bg); Save(b, "combo-disabled");
			int bright = 0; for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) if (Lum(b.GetPixel(x, y)) > 200) bright++;
			int ink = 0; for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) if (Lum(b.GetPixel(x, y)) > Lum(Theme.Surface) + 40) ink++;
			Ok("REPRO disabled combo: no white/bright pixels on the dark theme (native disabled look painted white)", bright == 0, $"{bright} bright pixels");
			Ok("disabled combo still shows its (dim) selection text", ink > 30, $"{ink} text pixels");
		}

		Console.WriteLine("── item 6: Finland flag cropped around the cross; hybrid exit note drawn ──");
		{
			var cell = new StatCell { Title = "95.216.219.126", Value = "Finland", Small = true, Size = new Size(164, 50), BackColor = Theme.Surface, Flag = Theme.Flag("fi"), FlagCode = "FI", RightToLeft = RightToLeft.Yes };
			using var b = Render(cell, Theme.Surface, false); Save(b, "flag-fi", 4);
			int d = 30; var ir = new Rectangle(cell.Width - d - 4, (cell.Height - d) / 2, d, d);
			// ردیف بالای نوار افقی صلیب: ستون‌های آبی = نوار عمودی صلیب
			int row = ir.Y + 6, x0 = -1, x1 = -1;
			for (int x = ir.X; x < ir.Right; x++) { var c = b.GetPixel(x, row); if (c.B > 80 && c.R < 60) { if (x0 < 0) x0 = x; x1 = x; } }
			double cx = (x0 + x1) / 2.0, mid = ir.X + ir.Width / 2.0;
			Ok("REPRO Finnish cross centred in the circle (0.11.3: blue bar at the left edge → «clipped on the left»)", x0 >= 0 && Math.Abs(cx - mid) <= 3, $"bar {x0}..{x1}, centre {cx:0.0}, circle centre {mid:0.0}");
			int whiteLeft = 0; for (int x = ir.X + 2; x < x0; x++) if (Lum(b.GetPixel(x, row)) > 200) whiteLeft++;
			Ok("white canton visible left of the cross", whiteLeft >= 3, $"{whiteLeft} px");

			var hy = new StatCell { Title = "104.28.224.60", Value = "United Kingdom", Small = true, Size = new Size(164, 50), BackColor = Theme.Surface, Flag = Theme.Flag("gb"), FlagCode = "GB", Note = UiText.ExitNote(true), RightToLeft = RightToLeft.Yes };
			using var hb = Render(hy, Theme.Surface, false); Save(hb, "exit-hybrid", 4);
			int teal = 0; for (int y = 36; y < hb.Height; y++) for (int x = 0; x < ir.X - 8; x++) { var c = hb.GetPixel(x, y); if (c.G > 120 && c.R < 100) teal++; }
			Ok("REPRO hybrid exit card draws «گوگل/یوتیوب: مستقیم» under the country", hy.Note == "گوگل/یوتیوب: مستقیم" && teal > 20, $"{teal} note pixels");
		}

		Console.WriteLine("── item 1: themed, left-side scroll area ──");
		{
			var sb = new ScrollBody { Size = new Size(378, 300), BackColor = Theme.Bg, RightToLeft = RightToLeft.No };
			for (int k = 0; k < 10; k++) sb.Content.Controls.Add(new Label { Text = "row " + k, Bounds = new Rectangle(20, k * 60, 300, 30), ForeColor = Theme.Fg });
			sb.ContentHeight = 600;
			using (var b = Render(sb, Theme.Bg, false)) Save(b, "scroll-top", 2);
			Ok("REPRO no native (light) scrollbar: the panel has no WS_VSCROLL", (GetWindowLong(sb.Handle, -16) & 0x00200000) == 0);
			Ok("scrollable content marked for the layout test; scrolls with WM_VSCROLL", sb.Text == "scroll" && sb.Scrollable);
			SendMessage(sb.Handle, 0x115, (IntPtr)7, IntPtr.Zero);
			Ok("SB_BOTTOM scrolls to the end", sb.Offset == 300 && sb.Content.Top == -300, $"offset {sb.Offset}");
			using (var b = Render(sb, Theme.Bg, false))
			{
				Save(b, "scroll-bottom", 2);
				int rightSide = 0;
				for (int y = 0; y < b.Height; y++)
				{
					for (int x = b.Width - 20; x < b.Width; x++) if (Lum(b.GetPixel(x, y)) > Lum(Theme.Bg) + 20) rightSide++;
				}
				Ok("nothing drawn in the right-hand scrollbar strip (no light-grey native bar)", rightSide == 0, $"{rightSide} px on the right");
			}
			// DrawToBitmap رسم فرزندان را به ترتیب وارونه انجام می‌دهد (محتوا روی نوار)، پس نوار جدا رسم و جایش بررسی می‌شود
			var th = sb.Thumb;
			using (var tb = new Bitmap(th.Width, th.Height))
			{
				th.DrawToBitmap(tb, new Rectangle(0, 0, th.Width, th.Height));
				var mid = tb.GetPixel(th.Width / 2, th.Height / 2);
				Ok("scroll thumb on the LEFT (RTL), thin, in the theme's line colour, at the bottom after SB_BOTTOM",
					th.Visible && th.Left <= 8 && th.Right <= 14 && th.Width <= 8 && Math.Abs(Lum(mid) - Lum(Theme.Line)) < 6 && th.Bottom == sb.Height,
					$"thumb {th.Bounds}, colour {mid}");
			}
			SendMessage(sb.Handle, 0x115, (IntPtr)6, IntPtr.Zero);
			Ok("SB_TOP back to the start", sb.Offset == 0 && sb.Content.Top == 0);
			sb.ContentHeight = 200;
			Ok("content that fits: no thumb, not marked scrollable", !sb.Scrollable && sb.Text == "" && sb.Offset == 0);
		}

		Console.WriteLine("── 0.12.2-pro-panels (owner screenshot 15:5x, dark theme): «پنل‌ها» rows not cut, themed list ──");
		{
			// «انتخاب کانفیگ»: owner-drawn two-line rows in the theme's colours, nothing wider than the list
			var list = new ConfigList { Size = new Size(PanelsPage.RowWidth, 4 * ConfigList.RowH + 2), BackColor = Theme.Surface, ForeColor = Theme.Fg, Font = Theme.F(8.5f) };
			list.Items.Add("○ " + BpbPro.AutoTitle);
			var lk = new FreeConfig.Link { Proto = "vless", Host = "ja3sax9x.godplayerat.workers.dev", Port = 443, Name = "💦 1. VLESS - Domain : 443", Raw = "vless://u@ja3sax9x.godplayerat.workers.dev:443#x" };
			var (top, bottom) = BpbPro.RowLines(1, lk, new BpbPro.Result { Ok = true, Ms = 412, At = 1798027620, Detail = "DE" }, TimeSpan.FromHours(3.5));
			list.Items.Add(new ConfigList.Row { Top = top, Bottom = bottom, Tip = BpbPro.RowTip(lk), Tone = 1, Chosen = true });
			var lk2 = new FreeConfig.Link { Proto = "trojan", Host = "104.21.76.172", Port = 2096, Name = "IPv4 : 2096", Raw = "trojan://p@104.21.76.172:2096#y" };
			var (top2, bottom2) = BpbPro.RowLines(2, lk2, new BpbPro.Result { Ok = false, Detail = "از داخل Xray جواب نداد" }, TimeSpan.FromHours(3.5));
			list.Items.Add(new ConfigList.Row { Top = top2, Bottom = bottom2, Tip = BpbPro.RowTip(lk2), Tone = -1 });
			using var b = Render(list, Theme.Bg, false); Save(b, "bpb-config-list");
			int inner = list.ClientSize.Width - 2 * ConfigList.Pad;
			int wTop = TextRenderer.MeasureText("● " + top, list.Font).Width, wBot = TextRenderer.MeasureText(bottom2, list.Font).Width;
			Ok("REPRO longest row lines fit the list width (owner: «…workers.dev:443» / «IPv4 : 443 · vless…» cut on both sides)", wTop <= inner && wBot <= inner, $"top {wTop} px, bottom {wBot} px, room {inner} px");
			Ok("rows are two lines high (address / result)", list.ItemHeight == ConfigList.RowH && ConfigList.RowH >= 2 * TextRenderer.MeasureText("Ag", list.Font).Height - 4, $"{list.ItemHeight} px");
			bool darkBg = true; for (int i = 0; i < 3; i++) { var c = b.GetPixel(2, i * ConfigList.RowH + 4); if (Math.Abs(Lum(c) - Lum(Theme.Surface)) > 12) darkBg = false; }
			Ok("REPRO row background is the dark theme surface, not white", darkBg, b.GetPixel(2, ConfigList.RowH + 4).ToString());
			int green = 0; for (int y = ConfigList.RowH + ConfigList.RowH / 2; y < 2 * ConfigList.RowH - 2; y++) for (int x = 0; x < b.Width; x++) { var c = b.GetPixel(x, y); if (c.G > 120 && c.R < 100) green++; }
			int red = 0; for (int y = 2 * ConfigList.RowH + ConfigList.RowH / 2; y < 3 * ConfigList.RowH - 2; y++) for (int x = 0; x < b.Width; x++) { var c = b.GetPixel(x, y); if (c.R > 180 && c.G < 110) red++; }
			Ok("second line drawn: ✓ result green, ✗ result red", green > 20 && red > 20, $"green {green}, red {red}");
			Ok("no horizontal scrollbar on the list", (GetWindowLong(list.Handle, -16) & 0x00100000) == 0);
			// 0.12.2-ui polish: the chosen mark of a config row sits at the RIGHT edge (RTL, like «● خودکار»), not left of the left-to-right address
			int markR = 0, markL = 0;
			for (int y = ConfigList.RowH + 2; y < ConfigList.RowH + ConfigList.RowH / 2; y++)
				for (int x = 0; x < b.Width; x++) { var c = b.GetPixel(x, y); if (Math.Abs(c.R - Theme.Accent.R) < 40 && Math.Abs(c.G - Theme.Accent.G) < 40 && Math.Abs(c.B - Theme.Accent.B) < 40 && Lum(c) > Lum(Theme.Surface) + 30) { if (x >= b.Width - 3 * 24) markR++; else markL++; } }
			Ok("REPRO chosen mark ● at the right edge of its row (uitest render: «● 1. vless …» had it on the left, the ✓ line on the right)", markR > 6 && markR > 3 * markL, $"right {markR} px, elsewhere {markL} px (text fringes)");

			// the whole «پنل‌ها» page at the main window's body size: every control inside the page, no native scrollbar
			var page = new PanelsPage(_ => { }) { Bounds = new Rectangle(0, 0, PanelsPage.PageWidth, 560), Visible = true };
			var host = new Host { RightToLeft = RightToLeft.Yes, BackColor = Theme.Bg, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000), FormBorderStyle = FormBorderStyle.None, Size = new Size(PanelsPage.PageWidth + 20, 580), Opacity = 0 };
			host.Controls.Add(page); host.Show(); page.Refresh2(); Application.DoEvents();
			var pr = page.RectangleToScreen(new Rectangle(Point.Empty, page.Size));
			var outside = new System.Collections.Generic.List<string>(); var native = new System.Collections.Generic.List<string>();
			var fullL = new System.Collections.Generic.List<int>(); var fullR = new System.Collections.Generic.List<int>(); var empty = new System.Collections.Generic.List<string>();
			void Walk(Control c)
			{
				foreach (Control x in c.Controls)
				{
					if (!x.Visible) continue;
					var r = c.RectangleToScreen(x.Bounds); int l = Math.Min(r.Left, r.Right), rt = Math.Max(r.Left, r.Right);
					// inside the page and clear of the themed scroll thumb on the left (ScrollBody.ThumbX..ThumbX+ThumbW)
					if (x.Width > 0 && !(x is ScrollThumb) && !(x is ScrollBody) && !(x.Parent is ScrollBody) && x.Name != "panelsFlow" && (l < pr.Left + ScrollBody.ThumbX + ScrollBody.ThumbW || rt > pr.Right)) outside.Add($"{x.GetType().Name} «{x.Text}» {l - pr.Left}..{rt - pr.Left}");
					if (!(x is ListBox) && !(x is TextBox) && (GetWindowLong(x.Handle, -16) & 0x00300000) != 0) native.Add(x.GetType().Name + " " + x.Name);
					if (x.Width == PanelsPage.RowWidth && x.Parent?.Name == "panelsFlow") { fullL.Add(l - pr.Left); fullR.Add(pr.Right - rt); }
					if (x is Label && !(x is LinkLabel) && x.Text == "") empty.Add(x.Name == "" ? "label" : x.Name);
					Walk(x);
				}
			}
			Walk(page);
			using (var pb = new Bitmap(page.Width, page.Height)) { page.DrawToBitmap(pb, new Rectangle(0, 0, page.Width, page.Height)); Save(pb, "panels-page", 2); }
			Ok("REPRO every «پنل‌ها» control lies inside the page, clear of the scroll thumb (334 px rows in a 329 px area were cut on the left/right)", outside.Count == 0, string.Join("; ", outside.Take(6)));
			Ok("REPRO no native (light) scrollbar on the «پنل‌ها» page (themed ScrollBody)", native.Count == 0, string.Join("; ", native));
			// 0.12.2-ui polish (gui shots 51530504359: rows at x 16..338 = 16 px on the left, 40 px on the right)
			int ml = fullL.Count > 0 ? fullL.Min() : -1, mr = fullR.Count > 0 ? fullR.Min() : -1;
			Ok("REPRO full-width «پنل‌ها» rows have the same margin on both sides (≥ 16 px on the left, clear of the thumb)", fullL.Count >= 3 && ml >= 16 && Math.Abs(ml - mr) <= 2 && fullL.Max() - ml <= 2 && fullR.Max() - mr <= 2,
				$"{fullL.Count} rows, left {ml}..{(fullL.Count > 0 ? fullL.Max() : -1)} px, right {mr}..{(fullR.Count > 0 ? fullR.Max() : -1)} px");
			Ok("REPRO no empty status line takes room on «پنل‌ها» (gap under «بررسی توکن»)", empty.Count == 0, string.Join("; ", empty));
			host.Controls.Remove(page); host.Close();
		}

		Console.WriteLine(fail == 0 ? "UI TEST OK" : $"UI TEST FAILED ({fail})");
		return fail == 0 ? 0 : 1;
	}

	static int InkRight(Bitmap b)
	{
		for (int x = b.Width - 1; x >= 0; x--) for (int y = 0; y < b.Height; y++) if (Lum(b.GetPixel(x, y)) > 90) return x;
		return -1;
	}
	/// <summary>از x به چپ: اولین ستون بی‌جوهر پس از جوهر (فاصلهٔ بعد از یک تکه)؛ فاصله‌های داخل یک کلمه کوتاه‌ترند (≥ ۳ ستون خالی لازم است).</summary>
	static int FirstGapLeftOf(Bitmap b, int x)
	{
		int empty = 0;
		for (; x >= 0; x--)
		{
			bool ink = false; for (int y = 0; y < b.Height; y++) if (Lum(b.GetPixel(x, y)) > 90) { ink = true; break; }
			if (!ink) { if (++empty >= 3) return x + 2; } else empty = 0;
		}
		return -1;
	}
	[System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
	[System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
}
}
