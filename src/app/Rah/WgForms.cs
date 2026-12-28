using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Rah;

/// <summary>
/// Batch 2: Windscribe / Proton VPN windows. WgSiteForm = the provider's OFFICIAL site inside RahVPN (WebView2, its own profile per
/// source under id\wg\web-&lt;source&gt;): the user signs in there with their own account and makes a WireGuard config with the site's own
/// config generator; the generator's download (.conf, ≤ 256 KB) is taken by DownloadStarting and stored with WgStore.Add. Only the
/// provider's hosts load in the window (WgConfig.OfficialUrl); any other link opens in the user's own browser. No script is injected,
/// no request is made by RahVPN, no header is changed, password autosave/autofill are off. No WebView2 runtime → the site opens in the
/// user's browser and the .conf is imported by hand (WgForms.PickFiles / AskPaste), the fallback the owner approved.
/// </summary>
internal static class WgForms
{
	/// <summary>Opens the official-site window; false when WebView2 is not usable here (the caller then opens the user's browser).</summary>
	internal static bool TryOpenSite(IWin32Window owner, WgConfig.Source s, Action<int, string> imported, Action<string> log)
	{
		try { OpenSite(owner, s, imported, log); return true; }
		catch (Exception ex) when (ex is FileNotFoundException || ex is FileLoadException || ex is DllNotFoundException || ex is BadImageFormatException || ex is TypeLoadException)
		{ log?.Invoke(s.Title + ": WebView2 در دسترس نیست (" + ex.GetType().Name + ")"); return false; }
	}
	[MethodImpl(MethodImplOptions.NoInlining)] // the WebView2 assemblies load here, so a missing one is caught by TryOpenSite
	static void OpenSite(IWin32Window owner, WgConfig.Source s, Action<int, string> imported, Action<string> log)
	{
		var f = new WgSiteForm(s, imported, log);
		f.Show(owner);
	}

	/// <summary>The user's own browser on the generator page (WebView2 missing / failed): sign in there, download, then import the file.</summary>
	internal static void OpenInBrowser(WgConfig.Source s)
	{
		try { Process.Start(new ProcessStartInfo(s.GeneratorUrl) { UseShellExecute = true }); } catch { }
	}

	/// <summary>Pick one or more .conf files; each ≤ 256 KB (bigger / unreadable files are skipped). Empty = cancelled.</summary>
	internal static List<WgConfig.Import> PickFiles(IWin32Window owner)
	{
		var l = new List<WgConfig.Import>();
		using var d = new OpenFileDialog { Title = "وارد کردن کانفیگ WireGuard", Filter = "کانفیگ WireGuard (*.conf)|*.conf|همهٔ فایل‌ها (*.*)|*.*", Multiselect = true, CheckFileExists = true };
		if (d.ShowDialog(owner) != DialogResult.OK) return l;
		foreach (var path in d.FileNames)
		{
			try
			{
				var fi = new FileInfo(path);
				if (!WgConfig.ImportSizeOk(fi.Length)) continue;
				l.Add(new WgConfig.Import(File.ReadAllText(path, Encoding.UTF8), fi.Name, fetchedAtSec: WgStore.Now));
			}
			catch { }
		}
		return l;
	}

	/// <summary>Pasted config text (Android «چسباندن متن کانفیگ»); null = cancelled. The text is checked by WgConfig.PasteError first.</summary>
	internal static string AskPaste(IWin32Window owner, WgConfig.Source s)
	{
		using var f = new Form
		{
			Text = "وارد کردن کانفیگ " + s.Title, ClientSize = new Size(560, 420), FormBorderStyle = FormBorderStyle.FixedDialog,
			StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false,
			RightToLeft = RightToLeft.Yes, RightToLeftLayout = true, BackColor = Theme.Bg, ForeColor = Theme.Fg, Font = Theme.F(9.5f),
		};
		f.Controls.Add(new Label { Text = "متن کامل کانفیگ WireGuard (بخش‌های [Interface] و [Peer]) را بچسبانید:", Bounds = new Rectangle(20, 14, 520, 24) });
		var box = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, WordWrap = false, Bounds = new Rectangle(20, 42, 520, 290), Font = new Font("Consolas", 9f),
			RightToLeft = RightToLeft.No, BackColor = Theme.Surface, ForeColor = Theme.Fg, BorderStyle = BorderStyle.FixedSingle, MaxLength = WgConfig.MaxImportBytes };
		var err = new Label { Bounds = new Rectangle(20, 336, 520, 22), Font = Theme.F(9f), ForeColor = Theme.Dim };
		var ok = new Button { Text = "وارد کردن", Bounds = new Rectangle(20, 364, 254, 40), Font = Theme.F(10.5f, FontStyle.Bold), FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Color.White };
		var cancel = new Button { Text = "لغو", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(286, 364, 254, 40), Font = Theme.F(10f), FlatStyle = FlatStyle.Flat, BackColor = Theme.Surface, ForeColor = Theme.Fg };
		ok.FlatAppearance.BorderColor = Theme.Line; cancel.FlatAppearance.BorderColor = Theme.Line;
		ok.Click += (o, e) => { var pe = WgConfig.PasteError(box.Text); if (pe != null) { err.Text = pe; return; } f.DialogResult = DialogResult.OK; f.Close(); };
		f.Controls.AddRange(new Control[] { box, err, ok, cancel });
		f.CancelButton = cancel;
		f.HandleCreated += (o, e) => Theme.TitleBar(f.Handle);
		return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
	}
}

/// <summary>The provider's official site in WebView2 (see WgForms). Non-modal so the log keeps running; one window per source.</summary>
internal sealed class WgSiteForm : Form
{
	static readonly Dictionary<string, WgSiteForm> open = new();
	readonly WgConfig.Source src; readonly Action<int, string> imported; readonly Action<string> log;
	readonly WebView2 web; readonly Label status;

	internal WgSiteForm(WgConfig.Source s, Action<int, string> imported, Action<string> log)
	{
		src = s; this.imported = imported; this.log = log;
		if (open.TryGetValue(s.Id, out var old) && !old.IsDisposed) { old.Activate(); Shown += (o, e) => Close(); return; }
		open[s.Id] = this;
		Text = "سایت رسمی " + s.Title + " — ورود با حساب خودتان"; ClientSize = new Size(1100, 780); StartPosition = FormStartPosition.CenterScreen;
		RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.F(9.5f); Icon = (Owner ?? Form.ActiveForm)?.Icon;
		var steps = new Label { Text = WgConfig.SiteSteps(s), Dock = DockStyle.Top, Height = 92, Padding = new Padding(12, 8, 12, 4), Font = Theme.F(9.5f) };
		status = new Label { Dock = DockStyle.Bottom, Height = 30, Padding = new Padding(12, 6, 12, 4), Font = Theme.F(9.5f, FontStyle.Bold), ForeColor = Theme.Dim, Text = "در حال باز کردن سایت رسمی…" };
		web = new WebView2 { Dock = DockStyle.Fill, RightToLeft = RightToLeft.No };
		Controls.Add(web); Controls.Add(status); Controls.Add(steps);
		HandleCreated += (o, e) => Theme.TitleBar(Handle);
		FormClosed += (o, e) => { if (open.TryGetValue(src.Id, out var w) && w == this) open.Remove(src.Id); };
		Shown += async (o, e) => await StartAsync();
	}

	void Say(string t) { if (!IsDisposed) status.Text = t; }

	async Task StartAsync()
	{
		try
		{
			Directory.CreateDirectory(WgStore.WebDir(src));
			var env = await CoreWebView2Environment.CreateAsync(null, WgStore.WebDir(src));
			await web.EnsureCoreWebView2Async(env);
			var cw = web.CoreWebView2;
			cw.Settings.IsPasswordAutosaveEnabled = false; cw.Settings.IsGeneralAutofillEnabled = false; cw.Settings.AreDevToolsEnabled = false;
			cw.NavigationStarting += (o, e) =>
			{
				if (WgConfig.OfficialUrl(src, e.Uri)) return;
				e.Cancel = true; External(e.Uri);
			};
			cw.NewWindowRequested += (o, e) =>
			{
				e.Handled = true;
				if (WgConfig.OfficialUrl(src, e.Uri)) cw.Navigate(e.Uri); else External(e.Uri);
			};
			cw.NavigationCompleted += (o, e) => Say(e.IsSuccess ? "سایت رسمی باز است؛ بعد از ورود، در سازندهٔ کانفیگ WireGuard دانلود را بزنید"
				: "سایت باز نشد (" + e.WebErrorStatus + ")؛ اگر فیلتر است اول RahVPN را با روش دیگری وصل کنید");
			cw.DownloadStarting += OnDownload;
			cw.Navigate(src.GeneratorUrl);
		}
		catch (Exception ex)
		{
			// WebView2 runtime missing / failed: the approved fallback — the user's own browser + manual import
			log?.Invoke(src.Title + ": WebView2 باز نشد (" + ex.GetType().Name + ")؛ سایت رسمی در مرورگر باز شد — فایل .conf را بعد از دانلود با «وارد کردن از فایل» وارد کنید");
			WgForms.OpenInBrowser(src);
			Close();
		}
	}

	void External(string uri)
	{
		if (!Uri.TryCreate(uri ?? "", UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) return;
		try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); } catch { }
	}

	/// <summary>The official generator's download: kept only when it is a small file; read, stored (WgStore.Add), deleted — never left on disk.</summary>
	void OnDownload(object sender, CoreWebView2DownloadStartingEventArgs e)
	{
		var op = e.DownloadOperation;
		string name = Path.GetFileName(e.ResultFilePath ?? "") ?? "";
		ulong? size = op.TotalBytesToReceive;
		if (size.HasValue && (size.Value > (ulong)WgConfig.MaxImportBytes || !WgConfig.ImportSizeOk((long)size.Value))) { e.Cancel = true; Say("این فایل کانفیگ WireGuard نیست (بزرگ‌تر از ۲۵۶ کیلوبایت)"); return; }
		Directory.CreateDirectory(WgStore.Dir);
		string tmp = Path.Combine(WgStore.Dir, "dl-" + Guid.NewGuid().ToString("N") + ".conf");
		e.ResultFilePath = tmp; e.Handled = true; // no download bar, no copy in the user's Downloads folder
		op.StateChanged += (o, a) =>
		{
			if (op.State == CoreWebView2DownloadState.InProgress) return;
			try
			{
				if (op.State != CoreWebView2DownloadState.Completed) { Say("دانلود کانفیگ کامل نشد (" + op.InterruptReason + ")"); return; }
				var fi = new FileInfo(tmp);
				if (!fi.Exists || !WgConfig.ImportSizeOk(fi.Length)) { Say("این فایل کانفیگ WireGuard نیست"); return; }
				var imp = new WgConfig.Import(File.ReadAllText(tmp, Encoding.UTF8), name, fetchedAtSec: WgStore.Now);
				int n = WgStore.Add(src, new[] { imp });
				string line = WgConfig.ImportedText(src, n, n < 0 ? WgConfig.FirstProblem(src, new[] { imp }) : null);
				Say(line); imported?.Invoke(n, line);
			}
			catch (Exception ex) { Say("کانفیگ ذخیره نشد: " + ex.GetType().Name); }
			finally { try { File.Delete(tmp); } catch { } }
		};
	}
}
