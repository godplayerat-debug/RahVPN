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
			var lists = new (string N, Opt[] L)[] { ("DirectModeBranches", Methods.DirectModeBranches), ("WarpRoutes", Methods.WarpRoutes), ("HybridDirectRoutes", Methods.HybridDirectRoutes), ("DirectStrategies", Methods.DirectStrategies), ("FreeCountries", MainForm.FreeCountries) }; // 0.12.0-free-configs: + «کشور کانفیگ»
			var longOnes = lists.SelectMany(x => x.L.Select(o => (x.N, o, w: TextRenderer.MeasureText(o.Hint, f8).Width))).Where(x => x.w > width - 4).ToList();
			Ok("REPRO every hint under a combo fits one line (0.11.3: four were cut with «…»)", longOnes.Count == 0, string.Join("; ", longOnes.Select(x => $"{x.N}/{x.o.Id} {x.w}px")));
			Ok("full descriptions kept for the open list/tooltip", lists.All(x => x.L.All(o => o.Desc.Length >= o.Hint.Length)));
		}

		Console.WriteLine("── exit-prefs 1: Direct mode «راه خروج» has its four options back, default «خودکار» ──");
		{
			var d = Methods.DirectModeBranches;
			// 0.12.0-free-route (owner's request 2026-12-22): + «از راه کانفیگ رایگان» after NAT64
			Ok("REPRO Direct mode offers its exits (0.11.6 07d1fd2 cut it to one) + «کانفیگ رایگان» + Ghostunnel", d.Length == 6 && d.Select(o => o.Id).SequenceEqual(new[] { "race", "direct", "psiphon", "nat64", "free", "ghost" }), string.Join(",", d.Select(o => o.Id)));
			Ok("first option is «خودکار (پیشنهادی)» (race)", d.Length > 0 && d[0].Id == "race" && d[0].Title == "خودکار (پیشنهادی)", d.Length > 0 ? d[0].Id + " " + d[0].Title : "");
			Ok("default Direct exit is «خودکار» (race)", Methods.DirectBranch == "race", Methods.DirectBranch);
			var dishonest = d.Where(o => o.Id != "direct" && (o.Title.Contains("مستقیم") || o.Title.Contains("بدون سرور"))).ToList();
			Ok("only the serverless option is titled «مستقیم/بدون سرور» (NAT64/Psiphon use servers)", dishonest.Count == 0, string.Join("; ", dishonest.Select(o => o.Id + " «" + o.Title + "»")));
			Methods.Apply(new[] { "direct.branch=nat64" });
			Ok("a saved Direct exit is kept (direct.branch=nat64)", Methods.DirectBranch == "nat64" && Methods.Lines().Contains("direct.branch=nat64"));
			Methods.Apply(new[] { "direct.branch=race" });
		}

		Console.WriteLine("── Outline removed: saved mode index migrates once (modes=2), legacy outline.* keys dropped ──");
		{
			Ok("mode numbering: Direct = 5 … Proton = 12, Veilora = 13, SmartAi = 14, 15 modes", (int)Mode.Direct == 5 && (int)Mode.Hybrid == 6 && (int)Mode.Free == 7 && (int)Mode.Tor == 8
				&& (int)Mode.Fenix == 9 && (int)Mode.Ghostunnel == 10 && (int)Mode.Windscribe == 11 && (int)Mode.Proton == 12 && (int)Mode.Veilora == 13 && (int)Mode.SmartAi == 14
				&& Enum.GetValues(typeof(Mode)).Length == 17 && SavedMode.Marker == "modes=2");
			Ok("old settings.txt (no marker): Outline 5 → Auto, everything after shifts down one",
				SavedMode.Migrate(0, false) == (int)Mode.Foreign && SavedMode.Migrate(4, false) == 4 && SavedMode.Migrate(5, false) == (int)Mode.Foreign
				&& SavedMode.Migrate(6, false) == (int)Mode.Direct && SavedMode.Migrate(7, false) == (int)Mode.Hybrid
				&& SavedMode.Migrate(8, false) == (int)Mode.Free && SavedMode.Migrate(13, false) == (int)Mode.Proton);
			Ok("old settings.txt: out-of-range → Foreign", SavedMode.Migrate(-1, false) == (int)Mode.Foreign && SavedMode.Migrate(14, false) == (int)Mode.Foreign);
			Ok("current settings.txt (modes=2): index kept as-is (SmartAi 14 kept), 15 out of range → Auto; saved Veilora (13, deferred) → Auto",
				SavedMode.Migrate(5, true) == (int)Mode.Direct && SavedMode.Migrate(12, true) == (int)Mode.Proton && SavedMode.Migrate(13, true) == (int)Mode.Veilora
				&& SavedMode.Migrate(14, true) == (int)Mode.SmartAi && SavedMode.Migrate(15, true) == (int)Mode.VpnGate && SavedMode.Migrate(-1, true) == (int)Mode.Foreign && SavedMode.Migrate(16, true) == (int)Mode.TunnelBear && VeiloraFeature.Enabled);
			Methods.Apply(new[] { "direct.branch=psiphon", "defaults=13" });
			bool resave = Methods.Apply(new[] { "outline.branch=nat64", "outline.tls=split:1", "outline.dns=auto", "outline.ss=ss://x", "outline.region=DE", "cf.outline=on", "cf.wireguard=on", "cf.direct=on", "defaults=13" });
			Ok("legacy outline.* / cf.* keys ignored, dropped on save, resave asked; Direct choice kept",
				resave && Methods.DirectBranch == "psiphon" && !Methods.Lines().Any(l => l.StartsWith("outline.") || l.StartsWith("cf."))
				&& !Methods.RegionKeys.Contains("outline.region"), string.Join(" ", Methods.Lines()));
			Methods.SetRoute("outline.region", "DE"); // a route dict filled before the removal (same process)
			Ok("a pre-filled outline.region route is dropped too", Methods.Apply(new[] { "defaults=13" }) && !Methods.Lines().Any(l => l.StartsWith("outline.")));
			Methods.Apply(new[] { "direct.branch=race", "defaults=13" });
		}

		Console.WriteLine("── exit-prefs 4: «نوع اتصال» (scan.kind) is saved and loaded ──");
		{
			// 0.13.0-test2 (owner 2026-12-25; E316 15 % → 35 % of events): quick scan and plain «خودکار» are the defaults again; no 10 s floor
			Ok("default is quick scan («پیش‌فرض: اسکن سریع و اتصال سریع»)", !Methods.FullScan && ScanKind.MenuTitle(false).StartsWith(SettingLabel.DefaultPrefix));
			Ok("default connect wait is «خودکار» (connect.wait=0), no «حداقل ۱۰ ثانیه» option", Methods.ConnectSeconds == ConnectWait.Auto && Methods.Lines().Contains("connect.wait=0") && !ConnectWait.Options.Contains(ConnectWait.AutoMin10), string.Join(" ", Methods.Lines().Where(l => l.StartsWith("connect."))));
			Methods.Apply(new[] { "outline.branch=race", "defaults=13" });
			Ok("a methods.txt without scan.kind / connect.wait keeps the new defaults", !Methods.FullScan && Methods.ConnectSeconds == ConnectWait.Auto);
			Ok("REPRO a 0.12.x methods.txt (scan.kind=full saved as the old default, no «defaults=13») migrates once to quick scan and asks to be saved",
				Methods.Apply(new[] { "scan.kind=full", "connect.wait=-10" }) && !Methods.FullScan && Methods.ConnectSeconds == ConnectWait.Auto && Methods.Lines().Contains("defaults=13") && Methods.Lines().Contains("connect.wait=0"));
			Methods.Apply(new[] { "connect.wait=0", "scan.kind=quick", "defaults=13" });
			Ok("a saved «خودکار» (connect.wait=0) and quick scan are kept", Methods.ConnectSeconds == 0 && !Methods.FullScan && Methods.Lines().Contains("connect.wait=0") && Methods.Lines().Contains("scan.kind=quick"));
			foreach (var w in new[] { 10, 15 })
			{
				Methods.Apply(new[] { "connect.wait=" + w, "defaults=13" });
				Ok($"connect.wait={w} loads and saves back", Methods.ConnectSeconds == w && Methods.Lines().Contains("connect.wait=" + w));
			}
			Methods.Apply(new[] { "connect.wait=-10", "defaults=13" });
			Ok("REPRO a saved ‎-10 («خودکار (حداقل ۱۰ ثانیه)») reads as «خودکار» (no pick floor)", Methods.ConnectSeconds == ConnectWait.Auto && ConnectWait.MinPickSec(-10) == 0);
			Methods.Apply(new[] { "connect.wait=45", "defaults=13" });
			Ok("an invalid connect.wait falls back to the new default", Methods.ConnectSeconds == ConnectWait.Auto);
			Methods.Apply(new[] { "scan.kind=quick", "defaults=13" });
			Methods.Apply(new[] { "scan.kind=full", "defaults=13" });
			Ok("a full scan chosen after the migration loads as full scan", Methods.FullScan);
			Ok("full scan is written back to methods.txt (scan.kind=full)", Methods.Lines().Contains("scan.kind=full"), string.Join(" ", Methods.Lines().Where(l => l.StartsWith("scan."))));
			Methods.Apply(new[] { "scan.kind=quick", "defaults=13" });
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


		Console.WriteLine("── 0.13.0-ui: «خورشید» view (OrbitMath + OrbitView) ──");
		{
			Ok("orbit: no frames while hidden/minimized", OrbitMath.FrameMs(false, false, true, 0) == 0);
			Ok("orbit: «حرکت کمتر» idle = timer stopped, busy = 5 fps", OrbitMath.FrameMs(true, true, false, 0) == 0 && OrbitMath.FrameMs(true, true, true, 0) == 200);
			Ok("orbit: connecting 20 fps, normal 12.5 fps, idle > 60 s 5 fps", OrbitMath.FrameMs(true, false, true, 0) == 50 && OrbitMath.FrameMs(true, false, false, 5) == 80 && OrbitMath.FrameMs(true, false, false, 61) == 200);
			Ok("orbit: numbers left-to-right, Persian right-to-left", !OrbitMath.Rtl("84.2 Mb/s") && !OrbitMath.Rtl("23 ms") && OrbitMath.Rtl("آلمان") && OrbitMath.Rtl("VPN فایرفاکس"));
			var modes = OrbitMath.Planets.Select(x => x.Mode).OrderBy(x => x).ToArray();
			// Veilora deferred: every method except Veilora (13) has a planet, none twice, no Veilora planet/label
			Ok("orbit: one planet for every visible method (Veilora enabled), none twice",
				modes.SequenceEqual(Enumerable.Range(0, Enum.GetValues(typeof(Mode)).Length).Where(x => x != (int)Mode.Auto)) && OrbitMath.PlanetScale((int)Mode.WireGuard) > 1f && OrbitMath.PlanetScale((int)Mode.Ghostunnel) < 1f
				&& OrbitMath.Planets.Any(x => x.Label == "Veilora"));
			var orb = OrbitMath.Orbit(new Size(1920, 1080)); var top = OrbitMath.Planet(orb, 0, 12, 0);
			Ok("orbit: first planet starts at the top centre", Math.Abs(top.X - 960) < 0.5 && Math.Abs(top.Y - orb.Y) < 0.5);
			Ok("orbit: ready outer, setup inner separate", OrbitMath.OrbitFor((int)Mode.WireGuard, new Size(1920,1080)).Width > OrbitMath.OrbitFor((int)Mode.Ghostunnel, new Size(1920,1080)).Width * 1.5f && OrbitMath.SetupNeeded((int)Mode.Proton) && !OrbitMath.SetupNeeded((int)Mode.Masque));
			Ok("orbit: paused on hover, one turn in 60 s", OrbitMath.Advance(1.0, 5000, true) == 1.0 && Math.Abs(OrbitMath.Advance(0, 60000, false)) < 1e-9 && OrbitMath.Advance(0, 15000, false) > 1.5);
			Ok("orbit: small planets still clickable (18 px)", OrbitMath.HitPlanet(new[] { new PointF(100, 100) }, new[] { 4f }, new Point(115, 100)) == 0 && OrbitMath.HitPlanet(new[] { new PointF(100, 100) }, new[] { 4f }, new Point(130, 100)) == -1);
			var sun = new PointF(960, 450);
			Ok("orbit: a back planet behind the sun has no label, a front one keeps it", OrbitMath.LabelHidden(new PointF(1000, 300), sun, 160, false) && !OrbitMath.LabelHidden(new PointF(1000, 300), sun, 160, true) && !OrbitMath.LabelHidden(new PointF(1500, 300), sun, 160, false));
			Ok("orbit: sun click inside, not outside", OrbitMath.HitSun(new Size(1920, 1080), sun, new Point(1000, 450)) && !OrbitMath.HitSun(new Size(1920, 1080), sun, new Point(1300, 450)));
			using var v = new OrbitView { Bounds = new Rectangle(0, 0, 1280, 720), Connected = true, Status = "وصل است", Timer = "00:01:02", Down = "84.2 Mb/s", Up = "41.5 Mb/s", Ping = "23 ms", Exit = "آلمان", ActiveMode = 2 };
			using var bmp = new Bitmap(1280, 720); v.DrawToBitmap(bmp, new Rectangle(0, 0, 1280, 720)); bmp.Save(Path.Combine(Out, "orbit.png"));
			int lit = 0; for (int y = 200; y < 420; y += 8) for (int x = 480; x < 800; x += 8) if (Lum(bmp.GetPixel(x, y)) > 140) lit++;
			Ok("orbit: renders the sun art (embedded orbit-bg.jpg) in the middle", lit > 40 && v.HasBackground);
			// owner 2026-12-27: red X «Parameter is not valid» on disconnect — the stats card disposed the flag the view was still drawing
			var card = new Bitmap(24, 16); using (var gg = Graphics.FromImage(card)) gg.Clear(Color.Red);
			v.ExitFlag = card; card.Dispose(); // what MainForm does on disconnect (stExit.Flag?.Dispose())
			bool threw = false; try { using var pg = Graphics.FromImage(bmp); v.PaintTo(pg); } catch { threw = true; }
			Ok("orbit: flag disposed by the card after hand-over still draws (own copy, no paint error)", !threw && v.PaintErrors == 0 && v.ExitFlag != null && v.ExitFlag.Width == 24);
			var dead = new Bitmap(4, 4); dead.Dispose();
			typeof(OrbitView).GetField("flag", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(v, dead);
			threw = false; try { using var pg = Graphics.FromImage(bmp); v.PaintTo(pg); } catch { threw = true; }
			Ok("orbit: a paint error never escapes (no red X), it is counted", !threw && v.PaintErrors >= 1);
		}
		Console.WriteLine("── planet clicks: single = select + settings, double = quick switch / connect ──");
		{
			var S = ModeSettings.PickIntent.Single; var Q = ModeSettings.PickIntent.Quick; var L = ModeSettings.PickIntent.Legacy;
			Ok("planet single while connected only selects (never switches)", ModeSettings.OnPick(S, same: false, live: true, gateOpen: true) == ModeSettings.PickAction.Select);
			Ok("planet single while idle only selects (never connects)", ModeSettings.OnPick(S, same: false, live: false, gateOpen: true) == ModeSettings.PickAction.Select);
			Ok("planet single on the selected method toggles its drawer", ModeSettings.OnPick(S, same: true, live: true, gateOpen: true, sameLive: true) == ModeSettings.PickAction.ToggleDrawer);
			Ok("planet double while connected switches at once", ModeSettings.OnPick(Q, same: false, live: true, gateOpen: true) == ModeSettings.PickAction.Switch);
			Ok("planet double while idle connects at once", ModeSettings.OnPick(Q, same: false, live: false, gateOpen: true) == ModeSettings.PickAction.Connect);
			// the first click of the double-click already selected it: same=true must not block the quick switch / connect
			Ok("planet double on the just-selected method still switches", ModeSettings.OnPick(Q, same: true, live: true, gateOpen: true, sameLive: false) == ModeSettings.PickAction.Switch);
			Ok("planet double on the selected method while idle still connects", ModeSettings.OnPick(Q, same: true, live: false, gateOpen: true) == ModeSettings.PickAction.Connect);
			Ok("planet double on the live method does not reconnect", ModeSettings.OnPick(Q, same: true, live: true, gateOpen: true, sameLive: true) == ModeSettings.PickAction.Already);
			Ok("planet double with a closed gate keeps the live connection", ModeSettings.OnPick(Q, same: false, live: true, gateOpen: false) == ModeSettings.PickAction.SelectKeep);
			Ok("planet double with a closed gate while idle does not connect", ModeSettings.OnPick(Q, same: false, live: false, gateOpen: false) == ModeSettings.PickAction.SelectKeep);
			Ok("classic chip pick while live still switches (unchanged)", ModeSettings.OnPick(L, same: false, live: true, gateOpen: true) == ModeSettings.PickAction.Switch
				&& ModeSettings.OnPick(L, same: false, live: false, gateOpen: true) == ModeSettings.PickAction.Select);
		}
		Console.WriteLine("── beginner names: short planet + plain connecting texts ──");
		{
			Ok("planet 1 is «خروجی غیرایرانی» (unified name, Auto planet gone)",
				OrbitMath.AllPlanets.First(x => x.Mode == 1).Label == "خروجی غیرایرانی" && OrbitMath.AllPlanets.All(x => x.Mode != 0));
			Ok("planet 5 (Direct) is «رفع فیلتر», not «مستقیم»",
				OrbitMath.AllPlanets.First(x => x.Mode == 5).Label == "رفع فیلتر");
			Ok("connecting texts are plain Persian, no engine jargon",
				UiText.Connecting(Mode.Foreign).StartsWith("خروجی غیرایرانی") && UiText.Connecting(Mode.Direct).StartsWith("رفع فیلتر")
				&& UiText.Connecting(Mode.Windscribe).StartsWith("Windscribe") && !UiText.Connecting(Mode.Windscribe).Contains("WireGuard")
				&& UiText.Look(UiText.State.Verifying).Badge.Contains("بررسی اتصال"));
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
