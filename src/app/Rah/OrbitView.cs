using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace Rah;

/// <summary>
/// 0.13.0-ui (owner's choice 2026-12-27, «خورشید و سیاره‌ها»): pure geometry and frame-rate policy of the full-screen main view.
/// No WinForms here so tools/uitest checks it directly. Angles in radians; the ellipse is the orbit the method planets ride on.
/// </summary>
internal static class OrbitMath
{
	/// <summary>One full turn of the planets (owner: «آروم می‌چرخن»).</summary>
	internal const double TurnSeconds = 60;
	/// <summary>Frame interval in ms. Owner asked for less CPU: nothing animates while minimized/hidden; «حرکت کمتر» or a long idle drops to 5 fps.</summary>
	internal static int FrameMs(bool visible, bool reduceMotion, bool busy, double idleSeconds)
	{
		if (!visible) return 0;                 // 0 = timer stopped
		if (reduceMotion) return busy ? 200 : 0; // only the busy pulse, at 5 fps
		if (busy) return 50;                    // 20 fps while connecting
		return idleSeconds > 60 ? 200 : 80; // 12.5 fps is smooth enough for a 60 s orbit (preview: 20 fps ≈ 0.26 core on the owner's PC)
	}
	/// <summary>Orbit ellipse for a client size: centred, wide and flat like the background disc.</summary>
	internal static RectangleF Orbit(Size client)
	{
		float w = client.Width, h = client.Height;
		float cx = w / 2f, cy = h * 0.42f, rx = Math.Min(w * 0.30f, h * 0.62f), ry = rx * 0.31f;
		return new RectangleF(cx - rx, cy - ry, 2 * rx, 2 * ry);
	}
	/// <summary>Sun (connect button) radius for a client size.</summary>
	internal static float SunRadius(Size client) => Math.Max(60f, Math.Min(client.Width, client.Height) * 0.155f);
	/// <summary>Planet i of n at orbit phase (radians). Planets are evenly spaced; the first starts at the top.</summary>
	internal static PointF Planet(RectangleF orbit, int i, int n, double phase)
	{
		double a = -Math.PI / 2 + phase + 2 * Math.PI * i / Math.Max(1, n);
		return new PointF((float)(orbit.X + orbit.Width / 2 + orbit.Width / 2 * Math.Cos(a)), (float)(orbit.Y + orbit.Height / 2 + orbit.Height / 2 * Math.Sin(a)));
	}
	/// <summary>Front half of the orbit (drawn over the sun, larger).</summary>
	internal static bool Front(RectangleF orbit, PointF p) => p.Y >= orbit.Y + orbit.Height / 2;
	internal static float PlanetRadius(Size client, bool front, bool active) => Math.Max(7f, Math.Min(client.Width, client.Height) * (active ? 0.017f : front ? 0.014f : 0.011f));
	/// <summary>Owner 2027-01-01: ready methods (WireGuard/MASQUE) outer + prominent; setup-needed
	/// (Ghostunnel/Firefox) inner + smaller. Scale multiplies orbit offset and radius.</summary>
	internal static bool SetupNeeded(int mode) => mode == (int)Mode.Fenix || mode == (int)Mode.Ghostunnel
		|| mode == (int)Mode.Windscribe || mode == (int)Mode.Proton || mode == (int)Mode.Veilora || mode == (int)Mode.TunnelBear;
	internal static float PlanetScale(int mode) => SetupNeeded(mode) ? 0.85f : 1.1f;
	internal static RectangleF OrbitFor(int mode, Size client)
	{
		var o = Orbit(client); float f = SetupNeeded(mode) ? 0.60f : 1.12f;
		float cx = o.X + o.Width / 2, cy = o.Y + o.Height / 2;
		return new RectangleF(cx - o.Width * f / 2, cy - o.Height * f / 2, o.Width * f, o.Height * f);
	}
	internal static PointF PlanetAt(int i, Size client, double phase)
	{
		int mode = Planets[i].Mode; bool setup = SetupNeeded(mode); int idx = 0, count = 0;
		for (int j = 0; j < Planets.Length; j++) if (SetupNeeded(Planets[j].Mode) == setup) { if (j < i) idx++; count++; }
		return Planet(OrbitFor(mode, client), idx, count, phase + (setup ? 0.35 : 0));
	}
	/// <summary>Index of the planet under the mouse (hit radius at least 18 px for small planets), or -1.</summary>
	internal static int HitPlanet(PointF[] planets, float[] radii, Point m)
	{
		int best = -1; double bd = double.MaxValue;
		for (int i = 0; i < planets.Length; i++)
		{
			double r = Math.Max(18, radii[i] + 8), dx = m.X - planets[i].X, dy = m.Y - planets[i].Y, d = dx * dx + dy * dy;
			if (d <= r * r && d < bd) { bd = d; best = i; }
		}
		return best;
	}
	internal static bool HitSun(Size client, PointF orbitCentre, Point m)
	{
		float r = SunRadius(client); double dx = m.X - orbitCentre.X, dy = m.Y - orbitCentre.Y;
		return dx * dx + dy * dy <= r * r;
	}
	/// <summary>Phase advance for elapsed ms; paused while the mouse is over a planet (owner: «همه می‌ایستن تا کلیک راحت باشه»).</summary>
	internal static double Advance(double phase, double elapsedMs, bool paused) =>
		paused ? phase : (phase + 2 * Math.PI * elapsedMs / (TurnSeconds * 1000)) % (2 * Math.PI);
	/// <summary>Short planet labels (the long ModeNames stay in the settings drawer).</summary>
	internal static readonly (int Mode, string Label)[] AllPlanets =
	{
		(1, "خروجی غیرایرانی"), (2, "WireGuard"), (3, "MASQUE"), (4, "Psiphon"), (7, "کانفیگ رایگان"),
		(5, "رفع فیلتر"), (6, "ترکیبی"), (8, "Tor"), (9, "VPN فایرفاکس"), (10, "Ghostunnel"), (11, "Windscribe"), (12, "Proton"), (13, "Veilora"), (14, "کانفیگ رایگان هوشمند"), (15, "VPN Gate"), (16, "TunnelBear"), // batch 2; Veilora; کانفیگ رایگان هوشمند = 14
	};
	/// <summary>Planets actually shown: Veilora's planet is hidden while the method is deferred (VeiloraFeature).</summary>
	internal static readonly (int Mode, string Label)[] Planets = VeiloraFeature.Enabled ? AllPlanets : Array.FindAll(AllPlanets, x => x.Mode != (int)Mode.Veilora);
	/// <summary>Right-to-left only for text with Persian letters: «84.2 Mb/s» drawn RTL came out «Mb/s 84.2» (preview on the owner's PC 2026-12-27).</summary>
	internal static bool Rtl(string s) { if (s == null) return false; foreach (var ch in s) if (ch >= '\u0600' && ch <= '\u06FF') return true; return false; }
	/// <summary>A back planet whose label would sit on the sun is drawn without its label (it is behind the sun).</summary>
	internal static bool LabelHidden(PointF planet, PointF sun, float sunR, bool front) => !front && Math.Abs(planet.X - sun.X) < sunR * 0.95f && planet.Y > sun.Y - sunR * 1.05f;
	internal static int PlanetOf(int mode) { for (int i = 0; i < Planets.Length; i++) if (Planets[i].Mode == mode) return i; return 0; }
	/// <summary>Planet colours (one per method, stable).</summary>
	internal static readonly int[] Colors = { 0xFFD678, 0x78DCFF, 0xBEA0FF, 0xFF966E, 0xF5C542, 0x6EC8FF, 0xFFB0D0, 0xA0E070, 0xAA78DC, 0xFF8C3C, 0x96E6BE, 0x60A5FA, 0x059669, 0xA78BFA, 0x34D399, 0xF59E0B }; // batch 2: Windscribe blue, Proton dark green (Android PortalUi.methodColor); Veilora violet; کانفیگ رایگان هوشمند mint
}

/// <summary>0.13.0-ui: the full-screen «خورشید» view. Paints everything itself (one double-buffered control, cached layers) and raises events;
/// MainForm keeps all connection logic. The sun is the connect button; each planet is a method (Mode).</summary>
internal sealed class OrbitView : Control
{
	internal event Action SunClicked, LogClicked, SettingsClicked, CloseClicked, MinClicked, FullClicked, BellClicked;
	internal event Action<int, bool> PlanetClicked, PlanetDoubleClicked; // Mode index, planet on the right half (drawer opens opposite it)
	internal string Status = "وصل نیست", Hint = "برای اتصال روی خورشید بزنید", Timer = "", Down = "—", Up = "—", Ping = "—", Exit = "—", Method = "";
	/// <summary>0.13.0-ui fix (owner 2026-12-27 red X «Parameter is not valid» on disconnect): the view keeps its OWN copy of the flag, so the
	/// stats card disposing its flag can never leave the view drawing a disposed image.</summary>
	internal Image ExitFlag
	{
		get => flag;
		set { if (ReferenceEquals(value, flagSrc)) return; flagSrc = value; var old = flag; flag = null; try { if (value != null) flag = new Bitmap(value); } catch { } old?.Dispose(); }
	}
	Image flag, flagSrc;
	internal int ActiveMode; internal bool Busy, Connected, Warn, ReduceMotion, Fullscreen, HasNotes;
	/// <summary>Batch 3 (owner): the connect gate is closed (sign-in / bridge / config missing) — only the sun is drawn grey; the reason is the Hint under it.</summary>
	internal bool Locked;
	internal string[] Ms = new string[OrbitMath.Planets.Length]; // optional per-method latency text (only the active one is shown)

	readonly System.Windows.Forms.Timer anim = new();
	readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
	double phase, lastMs, idleSince; int hover = -1; bool sunHover;
	Bitmap bgSrc, bgCache, barCache; Size cacheSize; Image logo;
	internal bool HasBackground => bgSrc != null; // embedded orbit-bg.jpg actually loaded
	PointF[] pts = new PointF[OrbitMath.Planets.Length]; float[] rad = new float[OrbitMath.Planets.Length];
	Rectangle rClose, rMin, rFull, rGear, rBell, rLog, rBar;

	internal OrbitView()
	{
		// StandardDoubleClick: without it WinForms never sends WM_LBUTTONDBLCLK, so a planet double-click would arrive as two single clicks
		SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
		BackColor = Color.Black; ForeColor = Color.FromArgb(245, 238, 225); TabStop = false; RightToLeft = RightToLeft.No;
		try { using var s = typeof(OrbitView).Assembly.GetManifestResourceStream("Rah.orbit-bg.jpg"); if (s != null) bgSrc = new Bitmap(Image.FromStream(s)); } catch { }
		logo = Theme.Logo();
		anim.Tick += (s, e) => Step();
		VisibleChanged += (s, e) => Retime();
	}
	/// <summary>Called by MainForm when state changes; restarts the timer at the right rate.</summary>
	internal void Retime()
	{
		var f = FindForm();
		bool vis = Visible && f != null && f.WindowState != FormWindowState.Minimized;
		int ms = OrbitMath.FrameMs(vis, ReduceMotion, Busy, (clock.Elapsed.TotalSeconds - idleSince));
		if (ms <= 0) { anim.Stop(); Invalidate(); return; }
		if (anim.Interval != ms) anim.Interval = ms;
		if (!anim.Enabled) { lastMs = clock.Elapsed.TotalMilliseconds; anim.Start(); }
	}
	void Step()
	{
		double now = clock.Elapsed.TotalMilliseconds;
		if (!ReduceMotion) phase = OrbitMath.Advance(phase, now - lastMs, hover >= 0 || sunHover);
		lastMs = now;
		Retime();
		Invalidate();
	}

	static readonly Color Gold = Color.FromArgb(236, 196, 112), Gold2 = Color.FromArgb(255, 224, 150), Dimc = Color.FromArgb(176, 160, 130), White = Color.FromArgb(245, 238, 225);

	void Rebuild()
	{
		cacheSize = ClientSize;
		bgCache?.Dispose(); barCache?.Dispose(); bgCache = barCache = null;
		if (ClientSize.Width < 50 || ClientSize.Height < 50) return;
		bgCache = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
		using (var g = Graphics.FromImage(bgCache))
		{
			g.Clear(Color.Black);
			if (bgSrc != null)
			{
				float s = Math.Max((float)ClientSize.Width / bgSrc.Width, (float)ClientSize.Height / bgSrc.Height);
				int w = (int)(bgSrc.Width * s), h = (int)(bgSrc.Height * s);
				g.InterpolationMode = InterpolationMode.HighQualityBicubic;
				g.DrawImage(bgSrc, (ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h);
			}
			// bottom vignette for the stats bar
			var vb = new Rectangle(0, ClientSize.Height * 3 / 4, ClientSize.Width, ClientSize.Height / 4 + 1);
			using var vg = new LinearGradientBrush(vb, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(105, 0, 0, 0), 90f);
			g.FillRectangle(vg, vb);
		}
		// frosted bar: a 1/8-size copy scaled back up is a cheap blur, built once per resize (never per frame)
		int bw = Math.Min(1200, ClientSize.Width - 80), bh = Math.Max(90, ClientSize.Height / 8);
		rBar = new Rectangle((ClientSize.Width - bw) / 2, ClientSize.Height - bh - 34, bw, bh);
		barCache = new Bitmap(rBar.Width, rBar.Height, PixelFormat.Format32bppPArgb);
		using (var small = new Bitmap(Math.Max(1, rBar.Width / 8), Math.Max(1, rBar.Height / 8)))
		{
			using (var gs = Graphics.FromImage(small)) { gs.InterpolationMode = InterpolationMode.HighQualityBilinear; gs.DrawImage(bgCache, new Rectangle(0, 0, small.Width, small.Height), rBar, GraphicsUnit.Pixel); }
			using var g = Graphics.FromImage(barCache);
			g.InterpolationMode = InterpolationMode.HighQualityBilinear;
			using var path = Theme.Round(new Rectangle(0, 0, rBar.Width - 1, rBar.Height - 1), 26);
			g.SmoothingMode = SmoothingMode.AntiAlias; g.SetClip(path);
			g.DrawImage(small, new Rectangle(0, 0, rBar.Width, rBar.Height));
			using var tint = new SolidBrush(Color.FromArgb(100, 12, 10, 8)); g.FillPath(tint, path);
			g.ResetClip(); using var pen = new Pen(Color.FromArgb(90, Gold), 1.5f); g.DrawPath(pen, path);
		}
	}

	/// <summary>A paint error must never turn the whole window into WinForms' red X: draw what we can and log once.</summary>
	protected override void OnPaint(PaintEventArgs e)
	{
		try { PaintView(e); }
		catch (Exception) { PaintErrors++; try { e.Graphics.Clear(Color.Black); } catch { } }
	}
	internal int PaintErrors;
	/// <summary>Test hook: OnPaint called directly (a paint exception reaches the caller instead of WinForms' error dialog).</summary>
	internal void PaintTo(Graphics g) => OnPaint(new PaintEventArgs(g, ClientRectangle));
	void PaintView(PaintEventArgs e)
	{
		if (cacheSize != ClientSize || bgCache == null) Rebuild();
		var g = e.Graphics;
		if (bgCache == null) { g.Clear(Color.Black); return; }
		g.CompositingQuality = CompositingQuality.HighSpeed; g.InterpolationMode = InterpolationMode.NearestNeighbor;
		g.DrawImageUnscaled(bgCache, 0, 0);
		g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
		var cs = ClientSize; var orbit = OrbitMath.Orbit(cs); var c = new PointF(orbit.X + orbit.Width / 2, orbit.Y + orbit.Height / 2);
		int n = OrbitMath.Planets.Length, act = OrbitMath.PlanetOf(ActiveMode);
		for (int i = 0; i < n; i++)
		{
			pts[i] = OrbitMath.PlanetAt(i, cs, phase);
			float sc = OrbitMath.PlanetScale(OrbitMath.Planets[i].Mode);
			rad[i] = OrbitMath.PlanetRadius(cs, OrbitMath.Front(orbit, pts[i]), i == act) * sc;
		}
		// thin orbit line
		using (var op = new Pen(Color.FromArgb(40, Gold), 1f)) { g.DrawEllipse(op, OrbitMath.OrbitFor((int)Mode.Ghostunnel, cs)); g.DrawEllipse(op, OrbitMath.OrbitFor((int)Mode.WireGuard, cs)); }
		// back planets, sun, front planets
		for (int pass = 0; pass < 2; pass++)
		{
			for (int i = 0; i < n; i++) if (OrbitMath.Front(orbit, pts[i]) == (pass == 1)) DrawPlanet(g, i, i == act, c);
			if (pass == 0) DrawSun(g, cs, c);
		}
		DrawHeader(g, cs);
		DrawBar(g);
		// log tab (left edge)
		rLog = new Rectangle(18, cs.Height / 2 - 20, 70, 40);
		using (var p = Theme.Round(rLog, 18)) { using var b = new SolidBrush(Color.FromArgb(150, 12, 10, 8)); g.FillPath(b, p); using var pen = new Pen(Color.FromArgb(90, Gold), 1.2f); g.DrawPath(pen, p); }
		Text_(g, "گزارش", Theme.F(11f, FontStyle.Bold), Gold2, rLog);
	}

	void DrawSun(Graphics g, Size cs, PointF c)
	{
		float r = OrbitMath.SunRadius(cs);
		// pulse: glow alpha breathes while busy; steady when connected; dim red tint when warning
		double t = clock.Elapsed.TotalSeconds; int a = Busy ? 70 + (int)(50 * (1 + Math.Sin(t * 4)) / 2) : Connected ? 90 : 40;
		if (sunHover) a += 30;
		if (Locked) a = Math.Min(a, 28); // batch 3: greyed connect button while the gate is closed
		var glowC = Locked ? Color.FromArgb(150, 150, 150) : Warn ? Color.FromArgb(240, 90, 70) : Color.FromArgb(255, 200, 90);
		var gr = new RectangleF(c.X - r * 1.5f, c.Y - r * 1.5f, r * 3f, r * 3f);
		using (var gp = new GraphicsPath()) { gp.AddEllipse(gr); using var pb = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(a, glowC), SurroundColors = new[] { Color.FromArgb(0, glowC) } }; g.FillEllipse(pb, gr); }
		// dark core so the text reads on the bright ring of the background art
		var cr = new RectangleF(c.X - r * 0.78f, c.Y - r * 0.78f, r * 1.56f, r * 1.56f);
		using (var gp = new GraphicsPath()) { gp.AddEllipse(cr); using var pb = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(Connected ? 150 : Locked ? 225 : 190, 0, 0, 0), SurroundColors = new[] { Color.FromArgb(0, 0, 0, 0) } }; g.FillEllipse(pb, cr); }
		var tr = new Rectangle((int)(c.X - r), (int)(c.Y - r * 0.55f), (int)(2 * r), (int)(r * 0.55f));
		Text_(g, Status, Theme.F(Math.Max(16f, r * 0.20f), FontStyle.Bold), Locked ? Dimc : Warn ? Color.FromArgb(255, 150, 130) : White, tr);
		if (!string.IsNullOrEmpty(Timer)) Text_(g, Timer, Theme.F(Math.Max(11f, r * 0.11f), FontStyle.Bold), Gold2, new Rectangle(tr.X, tr.Bottom, tr.Width, (int)(r * 0.25f)));
		Text_(g, Hint, Theme.F(Math.Max(9f, r * 0.065f)), Dimc, new Rectangle(tr.X - 40, tr.Bottom + (int)(r * 0.28f), tr.Width + 80, (int)(r * 0.22f)));
	}

	void DrawPlanet(Graphics g, int i, bool active, PointF sunC)
	{
		var p = pts[i]; float r = rad[i] * (i == hover ? 1.25f : 1f);
		var col = Color.FromArgb(OrbitMath.Colors[i % OrbitMath.Colors.Length] | unchecked((int)0xFF000000));
		if (active)
		{
			using var beam = new Pen(Color.FromArgb(150, 255, 225, 150), 2.5f); g.DrawLine(beam, p, sunC);
		}
		var gr = new RectangleF(p.X - r * 2.4f, p.Y - r * 2.4f, r * 4.8f, r * 4.8f);
		using (var gp = new GraphicsPath()) { gp.AddEllipse(gr); using var pb = new PathGradientBrush(gp) { CenterColor = Color.FromArgb(active ? 110 : 50, col), SurroundColors = new[] { Color.FromArgb(0, col) } }; g.FillEllipse(pb, gr); }
		var pr = new RectangleF(p.X - r, p.Y - r, 2 * r, 2 * r);
		using (var gp = new GraphicsPath()) { gp.AddEllipse(pr); using var pb = new PathGradientBrush(gp) { CenterPoint = new PointF(p.X - r * 0.35f, p.Y - r * 0.35f), CenterColor = Theme.Mix(col, Color.White, 0.55f), SurroundColors = new[] { Theme.Mix(col, Color.Black, 0.35f) } }; g.FillEllipse(pb, pr); }
		using (var pen = new Pen(Color.FromArgb(active ? 230 : 120, 255, 245, 220), active ? 2f : 1f)) g.DrawEllipse(pen, pr);
		var lab = OrbitMath.Planets[i].Label;
		var orb = OrbitMath.Orbit(ClientSize);
		if (i != hover && !active && OrbitMath.LabelHidden(p, sunC, OrbitMath.SunRadius(ClientSize), OrbitMath.Front(orb, p))) return;
		using var f = Theme.F(active ? 11.5f : 10f, active ? FontStyle.Bold : FontStyle.Regular);
		var sz = TextRenderer.MeasureText(lab, f);
		var lr = new Rectangle((int)(p.X - sz.Width / 2f - 4), (int)(p.Y + r + 4), sz.Width + 8, sz.Height);
		Text_(g, lab, f, Color.Black, new Rectangle(lr.X + 1, lr.Y + 1, lr.Width, lr.Height)); // shadow: labels stay readable over the bright sun
		Text_(g, lab, f, active ? Gold2 : (i == hover ? Gold2 : White), lr);
		if (active && !string.IsNullOrEmpty(Ms[i])) Text_(g, Ms[i], Theme.F(9f), Color.FromArgb(150, 230, 170), new Rectangle(lr.X - 20, (int)(p.Y - r - 20), lr.Width + 40, 18));
	}

	void DrawHeader(Graphics g, Size cs)
	{
		int w = cs.Width;
		if (logo != null) g.DrawImage(logo, w - 24 - 44, 18, 44, 44);
		using (var f = Theme.F(15f, FontStyle.Bold)) Text_(g, "راه VPN", f, White, new Rectangle(w - 24 - 44 - 10 - 140, 22, 140, 36), TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
		rGear = new Rectangle(w - 24 - 44 - 10 - 140 - 46, 24, 34, 34); rBell = new Rectangle(rGear.X - 42, 24, 34, 34);
		Glyph(g, "⚙", rGear); Glyph(g, HasNotes ? "🔔" : "🔔", rBell);
		if (HasNotes) using (var b = new SolidBrush(Color.FromArgb(245, 158, 11))) g.FillEllipse(b, rBell.Right - 10, rBell.Y + 4, 8, 8);
		rClose = new Rectangle(18, 22, 36, 32); rMin = new Rectangle(rClose.Right + 6, 22, 36, 32); rFull = new Rectangle(rMin.Right + 6, 22, 36, 32);
		Glyph(g, "✕", rClose); Glyph(g, "—", rMin); Glyph(g, Fullscreen ? "❐" : "⛶", rFull);
		if (!string.IsNullOrEmpty(Method)) using (var f = Theme.F(10f)) Text_(g, Method, f, Dimc, new Rectangle(w / 2 - 300, 26, 600, 26));
	}
	void Glyph(Graphics g, string s, Rectangle r)
	{
		using var f = new Font("Segoe UI Symbol", 13f);
		TextRenderer.DrawText(g, s, f, r, Dimc, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
	}

	void DrawBar(Graphics g)
	{
		if (barCache == null) return;
		g.DrawImageUnscaled(barCache, rBar.X, rBar.Y);
		var cells = new[] { ("دانلود", Down), ("آپلود", Up), ("تاخیر", Ping), ("خروجی", Exit) };
		int cw = rBar.Width / 4;
		using var ft = Theme.F(10f); using var fv = Theme.F(Math.Max(14f, rBar.Height / 5.2f), FontStyle.Bold);
		using var sep = new Pen(Color.FromArgb(60, Gold));
		for (int k = 0; k < 4; k++)
		{
			// RTL: first cell at the right
			var cell = new Rectangle(rBar.Right - (k + 1) * cw, rBar.Y, cw, rBar.Height);
			if (k > 0) g.DrawLine(sep, cell.Right, rBar.Y + 14, cell.Right, rBar.Bottom - 14);
			var inner = Rectangle.Inflate(cell, -22, -12);
			Text_(g, cells[k].Item1, ft, Dimc, new Rectangle(inner.X, inner.Y, inner.Width, inner.Height / 3), TextFormatFlags.Right | TextFormatFlags.Top);
			var vr = new Rectangle(inner.X, inner.Y + inner.Height / 3, inner.Width, inner.Height * 2 / 3);
			if (k == 3 && ExitFlag != null)
			{
				int fh = Math.Min(28, vr.Height / 2), fw = ExitFlag.Width * fh / Math.Max(1, ExitFlag.Height);
				g.DrawImage(ExitFlag, vr.X, vr.Y + (vr.Height - fh) / 2, fw, fh);
			}
			Text_(g, cells[k].Item2, fv, Gold2, vr, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
		}
	}

	static void Text_(Graphics g, string s, Font f, Color c, Rectangle r, TextFormatFlags extra = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter) =>
		TextRenderer.DrawText(g, s ?? "", f, r, c, extra | (OrbitMath.Rtl(s) ? TextFormatFlags.RightToLeft : 0) | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

	protected override void OnMouseMove(MouseEventArgs e)
	{
		base.OnMouseMove(e);
		idleSince = clock.Elapsed.TotalSeconds;
		var orbit = OrbitMath.Orbit(ClientSize); var c = new PointF(orbit.X + orbit.Width / 2, orbit.Y + orbit.Height / 2);
		int h = OrbitMath.HitPlanet(pts, rad, e.Location); bool sh = h < 0 && OrbitMath.HitSun(ClientSize, c, e.Location);
		bool hot = h >= 0 || sh || rClose.Contains(e.Location) || rMin.Contains(e.Location) || rFull.Contains(e.Location) || rGear.Contains(e.Location) || rBell.Contains(e.Location) || rLog.Contains(e.Location);
		Cursor = hot ? Cursors.Hand : Cursors.Default;
		if (h != hover || sh != sunHover) { hover = h; sunHover = sh; Invalidate(); Retime(); }
	}
	protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hover >= 0 || sunHover) { hover = -1; sunHover = false; Invalidate(); } }
	protected override void OnMouseClick(MouseEventArgs e)
	{
		base.OnMouseClick(e);
		if (e.Button != MouseButtons.Left) return;
		var m = e.Location;
		if (rClose.Contains(m)) { CloseClicked?.Invoke(); return; }
		if (rMin.Contains(m)) { MinClicked?.Invoke(); return; }
		if (rFull.Contains(m)) { FullClicked?.Invoke(); return; }
		if (rGear.Contains(m)) { SettingsClicked?.Invoke(); return; }
		if (rBell.Contains(m)) { BellClicked?.Invoke(); return; }
		if (rLog.Contains(m)) { LogClicked?.Invoke(); return; }
		int h = OrbitMath.HitPlanet(pts, rad, m);
		if (h >= 0) { PlanetClicked?.Invoke(OrbitMath.Planets[h].Mode, pts[h].X > ClientSize.Width / 2f); return; }
		var orbit = OrbitMath.Orbit(ClientSize);
		if (OrbitMath.HitSun(ClientSize, new PointF(orbit.X + orbit.Width / 2, orbit.Y + orbit.Height / 2), m)) SunClicked?.Invoke();
	}
	/// <summary>Second click of a planet double-click (the first already fired OnMouseClick = select + settings). With StandardDoubleClick
	/// WinForms raises this instead of a second MouseClick, so the sun / header glyphs are not toggled twice by a double-click either.</summary>
	protected override void OnMouseDoubleClick(MouseEventArgs e)
	{
		base.OnMouseDoubleClick(e);
		if (e.Button != MouseButtons.Left) return;
		int h = OrbitMath.HitPlanet(pts, rad, e.Location);
		if (h >= 0) PlanetDoubleClicked?.Invoke(OrbitMath.Planets[h].Mode, pts[h].X > ClientSize.Width / 2f);
	}
	protected override void Dispose(bool disposing)
	{
		if (disposing) { anim.Dispose(); flag?.Dispose(); bgCache?.Dispose(); barCache?.Dispose(); bgSrc?.Dispose(); logo?.Dispose(); }
		base.Dispose(disposing);
	}
}
