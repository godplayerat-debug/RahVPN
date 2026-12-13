using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Rah;

/// <summary>جداسازی تونل: برنامه‌ها و سایت‌هایی که مستقیم (بدون تونل) می‌روند، یا برعکس فقط آن‌ها از تونل.</summary>
internal static class Split
{
	internal static bool OnlyMode;                 // false: فهرست = مستقیم؛ true: فقط فهرست از تونل
	internal static readonly List<string> Apps = new();    // نام exe، مثل chrome.exe
	internal static readonly List<string> Domains = new(); // دامنه، مثل aparat.com
	static string FilePath => Path.Combine(Paths.Root, "split.txt");

	internal static bool Active => Apps.Count > 0 || Domains.Count > 0;

	internal static void Load()
	{
		Apps.Clear(); Domains.Clear(); OnlyMode = false;
		try
		{
			foreach (var l in File.ReadAllLines(FilePath))
			{
				if (l == "mode=only") OnlyMode = true;
				else if (l.StartsWith("app:")) Add(Apps, l.Substring(4));
				else if (l.StartsWith("dom:")) Add(Domains, l.Substring(4));
			}
		}
		catch { }
	}
	internal static void Save()
	{
		try
		{
			Directory.CreateDirectory(Paths.Root);
			var l = new List<string> { OnlyMode ? "mode=only" : "mode=bypass" };
			l.AddRange(Apps.Select(a => "app:" + a)); l.AddRange(Domains.Select(d => "dom:" + d));
			File.WriteAllLines(FilePath, l, new UTF8Encoding(false));
		}
		catch { }
	}
	static void Add(List<string> l, string v) { v = v.Trim(); if (v.Length > 0 && !l.Contains(v, StringComparer.OrdinalIgnoreCase)) l.Add(v); }

	internal static string NormalizeDomain(string s)
	{
		s = (s ?? "").Trim().ToLowerInvariant();
		if (s.Contains("://")) s = s.Substring(s.IndexOf("://") + 3);
		int i = s.IndexOfAny(new[] { '/', '?', '#', ':' }); if (i >= 0) s = s.Substring(0, i);
		s = s.TrimStart('*', '.');
		if (s.StartsWith("www.")) s = s.Substring(4);
		return s.Contains('.') && s.All(c => char.IsLetterOrDigit(c) || c == '.' || c == '-') ? s : null;
	}

	static string Json(IEnumerable<string> l) => "[" + string.Join(", ", l.Select(x => "\"" + x.Replace("\\", "").Replace("\"", "") + "\"")) + "]";
	internal static string AppsJson => Json(Apps);
	internal static string DomainsJson => Json(Domains);

	// ── پیشنهادهای هوشمند ──
	/// <summary>برنامه‌هایی که بهتر است مستقیم بروند، با دلیل.</summary>
	internal static readonly (string Exe, string Why)[] Suggest =
	{
		("v2rayN.exe", "VPN دیگر — تونل در تونل کند و ناپایدار است"), ("xray.exe", "VPN دیگر"), ("nekoray.exe", "VPN دیگر"), ("nekobox.exe", "VPN دیگر"),
		("Hiddify.exe", "VPN دیگر"), ("HiddifyCli.exe", "VPN دیگر"), ("v2ray.exe", "VPN دیگر"), ("clash-verge.exe", "VPN دیگر"), ("mihomo.exe", "VPN دیگر"),
		("psiphon3.exe", "VPN دیگر"), ("openvpn.exe", "VPN دیگر"), ("openvpn-gui.exe", "VPN دیگر"), ("wireguard.exe", "VPN دیگر"),
		("Cloudflare WARP.exe", "VPN دیگر"), ("warp-svc.exe", "VPN دیگر"), ("windscribe.exe", "VPN دیگر"), ("ProtonVPN.exe", "VPN دیگر"),
		("IDMan.exe", "دانلود منیجر — دانلودهای داخلی بدون مصرف تونل"), ("FDM.exe", "دانلود منیجر"), ("fdm.exe", "دانلود منیجر"),
		("qbittorrent.exe", "تورنت — ترافیک سنگین"), ("uTorrent.exe", "تورنت"), ("BitTorrent.exe", "تورنت"),
		("AnyDesk.exe", "ریموت — مستقیم سریع‌تر است"), ("TeamViewer.exe", "ریموت"), ("RustDesk.exe", "ریموت"),
		("Bale.exe", "پیام‌رسان ایرانی"), ("Eitaa.exe", "پیام‌رسان ایرانی"), ("Rubika.exe", "پیام‌رسان ایرانی"), ("Soroush.exe", "پیام‌رسان ایرانی"),
		("Shad.exe", "پیام‌رسان ایرانی"), ("iGap.exe", "پیام‌رسان ایرانی"),
		("Skyroom.exe", "کلاس آنلاین ایرانی"), ("adobeconnect.exe", "کلاس آنلاین (Adobe Connect دانشگاه‌ها)"), ("connect.exe", "کلاس آنلاین"),
		("steam.exe", "دانلود بازی — ترافیک سنگین"), ("steamwebhelper.exe", "دانلود بازی"), ("EpicGamesLauncher.exe", "دانلود بازی"),
	};
	internal static readonly (string Title, string[] Domains)[] DomainPresets =
	{
		("سایت‌های ایرانی با دامنهٔ غیر .ir", new[] { "aparat.com", "digikala.com", "filimo.com", "namava.ir", "telewebion.com", "varzesh3.com", "torob.com", "divar.ir", "snapp.ir", "tapsi.ir", "emalls.ir", "sheypoor.com", "zoomit.ir", "digiato.com", "cafebazaar.ir", "myket.ir", "isna.ir", "irna.ir", "tasnimnews.com", "farsnews.ir", "khabaronline.ir", "shaparak.ir", "eghtesadnews.com", "jobinja.ir", "e-estekhdam.com", "alibaba.ir", "snapptrip.com", "flightio.com", "upera.tv", "tamasha.com", "radiojavan.com" }),
		("بانک‌ها و درگاه‌های پرداخت", new[] { "shaparak.ir", "bmi.ir", "bankmellat.ir", "bpi.ir", "tejaratbank.ir", "bsi.ir", "banksepah.ir", "bki.ir", "sb24.ir", "enbank.ir", "postbank.ir", "zarinpal.com", "idpay.ir", "pay.ir", "asanpardakht.ir", "sep.ir", "irkish.com", "pec.ir" }),
		("سامانه‌های دانشگاهی و آموزشی", new[] { "ac.ir", "skyroom.online", "golestan.ir", "lms.ir", "maktabkhooneh.org", "faradars.org" }),
	};

	/// <summary>پردازش‌هایی که همین الان اتصال اینترنتی دارند (از netstat)، با تعداد اتصال.</summary>
	internal static Dictionary<int, int> ConnectedPids()
	{
		var d = new Dictionary<int, int>();
		try
		{
			var si = new ProcessStartInfo("netstat", "-ano") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
			using var n = Process.Start(si);
			string all = n.StandardOutput.ReadToEnd(); n.WaitForExit(5000);
			foreach (var line in all.Split('\n'))
			{
				var f = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
				if (f.Length < 4) continue;
				string remote = f[2]; if (remote.StartsWith("127.") || remote.StartsWith("[::1]") || remote.StartsWith("0.0.0.0") || remote.StartsWith("*") || remote.StartsWith("[::]")) continue;
				if (f[0] == "TCP" && (f.Length < 5 || f[3] != "ESTABLISHED")) continue;
				if (int.TryParse(f[f.Length - 1], out int pid) && pid > 4) d[pid] = d.TryGetValue(pid, out int c) ? c + 1 : 1;
			}
		}
		catch { }
		return d;
	}
}

/// <summary>پنجرهٔ تنظیمات جداسازی تونل.</summary>
internal sealed class SplitForm : Form
{
	static readonly Color Bg = Color.FromArgb(15, 23, 42), Card = Color.FromArgb(30, 41, 59), Fg = Color.FromArgb(226, 232, 240),
		Dim = Color.FromArgb(148, 163, 184), Blue = Color.FromArgb(59, 130, 246), Amber = Color.FromArgb(245, 158, 11);
	readonly ListView apps, sugg, doms;
	readonly ImageList icons = new() { ImageSize = new Size(20, 20), ColorDepth = ColorDepth.Depth32Bit };
	readonly RadioButton rBypass, rOnly;
	readonly TextBox search, domIn;
	List<(string Exe, string Path, string Title, int Conns)> running = new();
	internal bool Changed;

	internal SplitForm()
	{
		Text = "جداسازی تونل"; Font = new Font("Segoe UI", 9.5f); BackColor = Bg; ForeColor = Fg;
		RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
		ClientSize = new Size(560, 600); StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;

		rBypass = new RadioButton { Text = "موارد انتخاب‌شده مستقیم بروند (بدون تونل)", Bounds = new Rectangle(16, 10, 520, 24), Checked = !Split.OnlyMode, ForeColor = Fg };
		rOnly = new RadioButton { Text = "فقط موارد انتخاب‌شده از تونل بروند (بقیه مستقیم)", Bounds = new Rectangle(16, 34, 520, 24), Checked = Split.OnlyMode, ForeColor = Fg };
		Controls.Add(rBypass); Controls.Add(rOnly);

		var tabs = new TabControl { Bounds = new Rectangle(12, 66, 536, 480), RightToLeftLayout = true };
		var tApps = new TabPage("برنامه‌ها") { BackColor = Bg, ForeColor = Fg };
		var tDoms = new TabPage("سایت‌ها") { BackColor = Bg, ForeColor = Fg };
		tabs.TabPages.Add(tApps); tabs.TabPages.Add(tDoms); Controls.Add(tabs);

		// ── برنامه‌ها ──
		search = new TextBox { Bounds = new Rectangle(8, 8, 300, 24), BackColor = Card, ForeColor = Fg, BorderStyle = BorderStyle.FixedSingle };
		SetCue(search, "جستجوی برنامه…");
		search.TextChanged += (s, e) => FillApps();
		var browse = Btn("افزودن فایل exe…", 316, 7, 120);
		browse.Click += (s, e) =>
		{
			using var d = new OpenFileDialog { Filter = "برنامه (*.exe)|*.exe", Title = "انتخاب برنامه" };
			if (d.ShowDialog(this) == DialogResult.OK) { AddApp(Path.GetFileName(d.FileName)); FillApps(); FillSugg(); }
		};
		var refresh = Btn("تازه‌سازی", 442, 7, 78);
		refresh.Click += async (s, e) => await ScanAsync();
		tApps.Controls.Add(search); tApps.Controls.Add(browse); tApps.Controls.Add(refresh);

		tApps.Controls.Add(new Label { Text = "پیشنهاد هوشمند (روی سیستم شما پیدا شد):", Bounds = new Rectangle(8, 38, 500, 20), ForeColor = Amber });
		sugg = List(new Rectangle(8, 58, 512, 110), ("برنامه", 170), ("چرا", 320));
		tApps.Controls.Add(sugg);
		tApps.Controls.Add(new Label { Text = "برنامه‌های در حال اجرا (پرمصرف‌ترها بالاتر) و انتخاب‌شده‌ها:", Bounds = new Rectangle(8, 172, 500, 20), ForeColor = Dim });
		apps = List(new Rectangle(8, 192, 512, 250), ("برنامه", 170), ("پنجره / مسیر", 250), ("اتصال", 70));
		tApps.Controls.Add(apps);
		sugg.ItemChecked += (s, e) => { if (filling) return; Toggle(App(e.Item), e.Item.Checked); FillApps(); };
		apps.ItemChecked += (s, e) => { if (filling) return; Toggle(App(e.Item), e.Item.Checked); FillSugg(); };

		// ── سایت‌ها ──
		domIn = new TextBox { Bounds = new Rectangle(8, 8, 340, 24), BackColor = Card, ForeColor = Fg, BorderStyle = BorderStyle.FixedSingle };
		SetCue(domIn, "مثلاً aparat.com یا لینک کامل سایت");
		var addD = Btn("افزودن", 356, 7, 70);
		void AddDom() { var d = Split.NormalizeDomain(domIn.Text); if (d == null) { domIn.BackColor = Color.FromArgb(80, 30, 30); return; } domIn.BackColor = Card; if (!Has(Split.Domains, d)) Split.Domains.Add(d); domIn.Clear(); FillDoms(); }
		addD.Click += (s, e) => AddDom();
		domIn.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { AddDom(); e.SuppressKeyPress = true; } };
		var delD = Btn("حذف", 432, 7, 88);
		delD.Click += (s, e) => { foreach (ListViewItem i in doms.SelectedItems) Split.Domains.RemoveAll(x => x == i.Text); FillDoms(); };
		tDoms.Controls.Add(domIn); tDoms.Controls.Add(addD); tDoms.Controls.Add(delD);
		tDoms.Controls.Add(new Label { Text = "زیردامنه‌ها هم شامل می‌شوند (aparat.com ← www.aparat.com و …). افزودن سریع:", Bounds = new Rectangle(8, 38, 512, 20), ForeColor = Dim });
		int y = 60;
		foreach (var p in Split.DomainPresets)
		{
			var b = Btn("+ " + p.Title, 8, y, 512); var ds = p.Domains;
			b.Click += (s, e) => { foreach (var d in ds) if (!Has(Split.Domains, d)) Split.Domains.Add(d); FillDoms(); };
			tDoms.Controls.Add(b); y += 32;
		}
		doms = List(new Rectangle(8, y + 4, 512, 440 - y - 4), ("دامنه", 480));
		doms.CheckBoxes = false; doms.MultiSelect = true;
		doms.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) delD.PerformClick(); };
		tDoms.Controls.Add(doms);

		// ── پایین ──
		var note = new Label { Text = "سایت‌های .ir از گزینهٔ صفحهٔ اصلی کنترل می‌شوند. تغییرات با ذخیره روی اتصال فعلی هم اعمال می‌شود.", Bounds = new Rectangle(16, 550, 330, 40), ForeColor = Dim, Font = new Font("Segoe UI", 8.5f) };
		var save = Btn("ذخیره", 450, 556, 96); save.BackColor = Blue; save.ForeColor = Color.White;
		var cancel = Btn("انصراف", 350, 556, 90);
		var clear = Btn("پاک کردن همه", 16, 556, 0); clear.Visible = false;
		save.Click += (s, e) => { Split.OnlyMode = rOnly.Checked; Split.Save(); Changed = true; Close(); };
		cancel.Click += (s, e) => { Split.Load(); Close(); };
		FormClosing += (s, e) => { if (!Changed) Split.Load(); };
		Controls.Add(note); Controls.Add(save); Controls.Add(cancel);
		AcceptButton = null; CancelButton = cancel;

		apps.SmallImageList = icons; sugg.SmallImageList = icons;
		FillDoms(); FillApps(); FillSugg();
		Shown += async (s, e) => await ScanAsync();
	}

	bool filling;
	static bool Has(List<string> l, string v) => l.Contains(v, StringComparer.OrdinalIgnoreCase);
	static string App(ListViewItem i) => (string)i.Tag;
	static void Toggle(string exe, bool on) { if (on) { if (!Has(Split.Apps, exe)) Split.Apps.Add(exe); } else Split.Apps.RemoveAll(x => string.Equals(x, exe, StringComparison.OrdinalIgnoreCase)); }
	void AddApp(string exe) => Toggle(exe, true);

	Button Btn(string t, int x, int y, int w) => new Button { Text = t, Bounds = new Rectangle(x, y, w, 26), FlatStyle = FlatStyle.Flat, BackColor = Card, ForeColor = Fg, Cursor = Cursors.Hand };
	ListView List(Rectangle r, params (string, int)[] cols)
	{
		var l = new ListView { Bounds = r, View = View.Details, CheckBoxes = true, FullRowSelect = true, BackColor = Card, ForeColor = Fg, BorderStyle = BorderStyle.None, HeaderStyle = ColumnHeaderStyle.Nonclickable, RightToLeftLayout = true };
		foreach (var (t, w) in cols) l.Columns.Add(t, w);
		return l;
	}
	[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
	static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
	static void SetCue(TextBox t, string cue) => t.HandleCreated += (s, e) => SendMessage(t.Handle, 0x1501, (IntPtr)1, cue);

	string IconKey(string exe, string path)
	{
		if (icons.Images.ContainsKey(exe)) return exe;
		try { if (path != null && File.Exists(path)) { var ic = Icon.ExtractAssociatedIcon(path); if (ic != null) { icons.Images.Add(exe, ic.ToBitmap()); return exe; } } } catch { }
		return null;
	}

	async Task ScanAsync()
	{
		Cursor = Cursors.WaitCursor;
		running = await Task.Run(() =>
		{
			var conns = Split.ConnectedPids();
			var self = new HashSet<string>(new[] { "aether.exe", "sing-box.exe", "psiphon-tunnel-core.exe", Path.GetFileName(Application.ExecutablePath) }, StringComparer.OrdinalIgnoreCase);
			var res = new Dictionary<string, (string Exe, string Path, string Title, int Conns)>(StringComparer.OrdinalIgnoreCase);
			foreach (var p in Process.GetProcesses())
			{
				try
				{
					string exe = p.ProcessName + ".exe"; if (self.Contains(exe) || p.Id <= 4) continue;
					conns.TryGetValue(p.Id, out int c);
					string title = ""; try { title = p.MainWindowTitle; } catch { }
					if (c == 0 && string.IsNullOrEmpty(title)) continue;   // فقط برنامه‌های پنجره‌دار یا متصل به اینترنت
					string path = null; try { path = p.MainModule?.FileName; } catch { }
					if (path != null && path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase) && c == 0) continue;
					if (res.TryGetValue(exe, out var old)) res[exe] = (exe, old.Path ?? path, string.IsNullOrEmpty(old.Title) ? title : old.Title, old.Conns + c);
					else res[exe] = (exe, path, title, c);
				}
				catch { }
				finally { p.Dispose(); }
			}
			return res.Values.OrderByDescending(x => x.Conns).ThenBy(x => x.Exe).ToList();
		});
		Cursor = Cursors.Default;
		FillApps(); FillSugg();
	}

	void FillApps()
	{
		filling = true; apps.BeginUpdate(); apps.Items.Clear();
		string q = search.Text.Trim();
		var rows = new List<(string Exe, string Path, string Title, int Conns)>();
		foreach (var a in Split.Apps) if (!running.Any(r => string.Equals(r.Exe, a, StringComparison.OrdinalIgnoreCase))) rows.Add((a, null, "(اجرا نمی‌شود)", 0));
		rows.AddRange(running);
		foreach (var r in rows)
		{
			if (q.Length > 0 && r.Exe.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && (r.Title ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
			var it = new ListViewItem(r.Exe) { Tag = r.Exe, Checked = Has(Split.Apps, r.Exe), ImageKey = IconKey(r.Exe, r.Path) };
			it.SubItems.Add(string.IsNullOrEmpty(r.Title) ? r.Path ?? "" : r.Title);
			it.SubItems.Add(r.Conns > 0 ? r.Conns.ToString() : "");
			if (it.Checked) it.ForeColor = Blue;
			apps.Items.Add(it);
		}
		apps.EndUpdate(); filling = false;
	}

	void FillSugg()
	{
		filling = true; sugg.BeginUpdate(); sugg.Items.Clear();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var (exe, why) in Split.Suggest)
		{
			var r = running.FirstOrDefault(x => string.Equals(x.Exe, exe, StringComparison.OrdinalIgnoreCase));
			string path = r.Path ?? InstalledPath(exe);
			if (r.Exe == null && path == null) continue;       // فقط چیزهایی که روی همین سیستم هست
			if (!seen.Add(exe)) continue;
			var it = new ListViewItem(exe) { Tag = r.Exe ?? exe, Checked = Has(Split.Apps, exe), ImageKey = IconKey(exe, path) };
			it.SubItems.Add(why); sugg.Items.Add(it);
		}
		if (sugg.Items.Count == 0) sugg.Items.Add(new ListViewItem("— برنامهٔ پیشنهادی پیدا نشد —") { Tag = "", ForeColor = Dim });
		sugg.EndUpdate(); filling = false;
	}

	static readonly Dictionary<string, string> installed = new(StringComparer.OrdinalIgnoreCase);
	static string InstalledPath(string exe)
	{
		lock (installed)
		{
			if (installed.Count == 0) IndexInstalled();
			return installed.TryGetValue(exe, out var p) ? p : null;
		}
	}
	/// <summary>میان‌برهای منوی استارت را می‌گردد تا برنامه‌های نصب‌شده را بشناسد.</summary>
	static void IndexInstalled()
	{
		installed["__"] = "";
		foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), Environment.GetFolderPath(Environment.SpecialFolder.StartMenu) })
		{
			try
			{
				foreach (var lnk in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
				{
					string t = LnkTarget(lnk);
					if (t != null && t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !installed.ContainsKey(Path.GetFileName(t))) installed[Path.GetFileName(t)] = t;
				}
			}
			catch { }
		}
	}
	static string LnkTarget(string lnk)
	{
		try
		{
			var t = Type.GetTypeFromProgID("WScript.Shell"); object sh = Activator.CreateInstance(t);
			object sc = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
			string p = (string)sc.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, sc, null);
			System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sc); System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sh);
			return string.IsNullOrEmpty(p) ? null : p;
		}
		catch { return null; }
	}

	void FillDoms()
	{
		doms.BeginUpdate(); doms.Items.Clear();
		foreach (var d in Split.Domains) doms.Items.Add(new ListViewItem(d));
		if (Split.Domains.Count == 0) doms.Items.Add(new ListViewItem("— هنوز سایتی اضافه نشده —") { ForeColor = Dim });
		doms.EndUpdate();
	}
}
