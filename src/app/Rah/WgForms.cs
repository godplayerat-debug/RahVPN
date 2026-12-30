using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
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
/// config generator; its download (.conf, ≤ 256 KB) is taken by DownloadStarting, stored with WgStore.Add and the window then closes
/// by itself, back to the app ready to connect (item 2 — no manual file/paste import section exists). Only the provider's hosts load
/// in the window (WgConfig.OfficialUrl); any other link opens in the user's own browser, and a Google/Apple sign-in (blocked by
/// Google/Apple inside embedded views) is refused with WgConfig.SocialText plus the «مرورگر خارجی» button — no UA is spoofed, no
/// request is made by RahVPN; the only injected script (BlobHookJs) reads the text of a blob/data .conf the user
/// themselves clicks Download on, because such downloads may never reach DownloadStarting — it never reads passwords or page content, no header is changed, password autosave/autofill are off. No WebView2 runtime →
/// the site opens in the user's browser, where a download cannot be handed back automatically; that is said plainly in the log.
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

	/// <summary>The user's own browser on the generator page (WebView2 missing / Google-Apple sign-in): a download there cannot be captured automatically.</summary>
	internal static void OpenInBrowser(WgConfig.Source s)
	{
		try { Process.Start(new ProcessStartInfo(s.GeneratorUrl) { UseShellExecute = true }); } catch { }
	}

}

/// <summary>The provider's official site in WebView2 (see WgForms). Non-modal so the log keeps running; one window per source.</summary>
internal sealed class WgSiteForm : Form
{
	static readonly Dictionary<string, WgSiteForm> open = new();
	readonly WgConfig.Source src; readonly Action<int, string> imported; readonly Action<string> log;
	readonly WebView2 web; readonly Label status; bool _imported;

	internal WgSiteForm(WgConfig.Source s, Action<int, string> imported, Action<string> log)
	{
		src = s; this.imported = imported; this.log = log;
		if (open.TryGetValue(s.Id, out var old) && !old.IsDisposed) { old.Activate(); Shown += (o, e) => Close(); return; }
		open[s.Id] = this;
		Text = "سایت رسمی " + s.Title + " — ورود با حساب خودتان"; ClientSize = new Size(1100, 780); StartPosition = FormStartPosition.CenterScreen;
		RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.F(9.5f); Icon = (Owner ?? Form.ActiveForm)?.Icon;
		var steps = new Label { Text = WgConfig.SiteSteps(s), Dock = DockStyle.Top, Height = 112, Padding = new Padding(12, 8, 12, 4), Font = Theme.F(9.5f) };
		status = new Label { Dock = DockStyle.Fill, Padding = new Padding(12, 6, 12, 4), Font = Theme.F(9.5f, FontStyle.Bold), ForeColor = Theme.Dim, Text = "در حال باز کردن سایت رسمی…" };
		var ext = new Button { Text = "مرورگر خارجی", Dock = DockStyle.Right, Width = 150, FlatStyle = FlatStyle.Flat, Font = Theme.F(9.5f, FontStyle.Bold), BackColor = Theme.Surface, ForeColor = Theme.Fg };
		ext.FlatAppearance.BorderColor = Theme.Line;
		ext.Click += (o, e) => { WgForms.OpenInBrowser(src); Say("سایت رسمی در مرورگر خارجی باز شد؛ کانفیگ فقط از همین پنجرهٔ داخل برنامه خودش گرفته می‌شود"); };
		var bottom = new Panel { Dock = DockStyle.Bottom, Height = 42, BackColor = Theme.Bg };
		bottom.Controls.Add(status); bottom.Controls.Add(ext);
		web = new WebView2 { Dock = DockStyle.Fill, RightToLeft = RightToLeft.No };
		Controls.Add(web); Controls.Add(bottom); Controls.Add(steps);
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
				if (WgConfig.SocialBlocked(e.Uri)) { e.Cancel = true; Say(WgConfig.SocialText(src)); return; } // Google/Apple block embedded views; no UA spoofing
				if (WgConfig.OfficialUrl(src, e.Uri)) return;
				e.Cancel = true; log?.Invoke(src.Title + ": ناوبری به میزبان غیررسمی در مرورگر خارجی باز شد (" + (Uri.TryCreate(e.Uri, UriKind.Absolute, out var bu) ? bu.Host : "?") + ")"); External(e.Uri);
			};
			cw.NewWindowRequested += (o, e) =>
			{
				e.Handled = true;
				if (WgConfig.SocialBlocked(e.Uri)) Say(WgConfig.SocialText(src));
				else if (e.Uri != null && (e.Uri.StartsWith("blob:", StringComparison.OrdinalIgnoreCase) || e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)))
					log?.Invoke(src.Title + ": دانلود blob/data در پنجرهٔ جدید؛ از راه هوک دانلود گرفته می‌شود");
				else if (WgConfig.OfficialUrl(src, e.Uri)) cw.Navigate(e.Uri); else External(e.Uri);
			};
			cw.NavigationCompleted += (o, e) => Say(e.IsSuccess ? "سایت رسمی باز است؛ بعد از ورود، در سازندهٔ کانفیگ WireGuard دانلود را بزنید"
				: "سایت باز نشد (" + e.WebErrorStatus + ")؛ اگر فیلتر است اول RahVPN را با روش دیگری وصل کنید");
			cw.DownloadStarting += OnDownload;
			cw.WebMessageReceived += OnWebMessage;
			await cw.AddScriptToExecuteOnDocumentCreatedAsync(BlobHookJs);
			cw.Navigate(src.GeneratorUrl);
		}
		catch (Exception ex)
		{
			// WebView2 runtime missing / failed: the site opens in the user's browser, but a download there cannot be captured automatically (no manual import section)
			log?.Invoke(src.Title + ": WebView2 باز نشد (" + ex.GetType().Name + ")؛ سایت رسمی در مرورگر باز شد ولی کانفیگ از آن‌جا خودکار گرفته نمی‌شود — WebView2 را نصب/فعال کنید و دوباره از تنظیمات سایت رسمی را باز کنید");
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
		log?.Invoke(src.Title + ": wg dl start name='" + name + "' bytes=" + (op.TotalBytesToReceive?.ToString() ?? "?"));
		if (!WgConfig.DownloadSizeOk(op.TotalBytesToReceive)) { e.Cancel = true; Say("این فایل کانفیگ WireGuard نیست (بزرگ‌تر از ۲۵۶ کیلوبایت)"); return; }
		Say("دانلود کانفیگ شروع شد؛ خودش گرفته و ذخیره می‌شود…");
		log?.Invoke(src.Title + ": دانلود کانفیگ در پنجرهٔ سایت رسمی شروع شد (" + name + ")");
		Directory.CreateDirectory(WgStore.Dir);
		string tmp = Path.Combine(WgStore.Dir, "dl-" + Guid.NewGuid().ToString("N") + ".conf");
		e.ResultFilePath = tmp; e.Handled = true; // no download bar, no copy in the user's Downloads folder
		op.StateChanged += (o, a) =>
		{
			if (op.State == CoreWebView2DownloadState.InProgress) return;
			try
			{
				if (op.State != CoreWebView2DownloadState.Completed) { Say("دانلود کانفیگ کامل نشد (" + op.InterruptReason + ")"); log?.Invoke(src.Title + ": دانلود کانفیگ کامل نشد (" + op.InterruptReason + ")"); return; }
				var fi = new FileInfo(tmp);
				if (!fi.Exists || !WgConfig.ImportSizeOk(fi.Length)) { Say("این فایل کانفیگ WireGuard نیست"); log?.Invoke(src.Title + ": فایل دانلودشده کانفیگ معتبر نبود (حجم " + (fi.Exists ? fi.Length : 0) + ")"); return; }
				var imp = new WgConfig.Import(File.ReadAllText(tmp, Encoding.UTF8), name, fetchedAtSec: WgStore.Now);
				int n = WgStore.Add(src, new[] { imp });
				string line = WgConfig.ImportedText(src, n, n < 0 ? WgConfig.FirstProblem(src, new[] { imp }) : null);
				Say(line); log?.Invoke(line); imported?.Invoke(n, line);
				if (n >= 0) Close(); // item 2: config captured → back to the app by itself, ready to connect
			}
			catch (Exception ex) { Say("کانفیگ ذخیره نشد: " + ex.GetType().Name); log?.Invoke(src.Title + ": کانفیگ ذخیره نشد: " + ex.GetType().Name); }
			finally { try { File.Delete(tmp); } catch { } }
		};
	}

	// Proton's generator may build the .conf client-side: a blob/data download can bypass DownloadStarting entirely.
	// This hook only forwards the text of a download link the user clicks; no passwords, no page scraping.
	const string BlobHookJs = @"(() => {
  if (window.__rahWgHook) return; window.__rahWgHook = true;
  const mk = URL.createObjectURL.bind(URL), blobs = {};
  URL.createObjectURL = b => { const u = mk(b); try { blobs[u] = b; } catch (e) {} return u; };
  document.addEventListener('click', ev => {
    const t = ev.target;
    const a = t && t.closest ? t.closest('a[download], a[href^=""blob:""], a[href^=""data:""]') : null;
    if (!a) return;
    const href = a.getAttribute('href') || '', nm = a.getAttribute('download') || '';
    const send = txt => window.chrome.webview.postMessage(JSON.stringify({ kind: 'rah-wg-conf', name: nm, text: txt }));
    const b = blobs[href];
    if (b) b.text().then(send).catch(() => {});
    else if (href.startsWith('data:')) { try { send(decodeURIComponent(href.split(',').slice(1).join(',') || '')); } catch (e) {} }
  }, true);
})();";

	void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
	{
		string raw;
		try { raw = e.TryGetWebMessageAsString(); } catch { return; }
		if (string.IsNullOrEmpty(raw) || !raw.StartsWith("{\"kind\":\"rah-wg-conf\"")) return;
		try
		{
			using var doc = System.Text.Json.JsonDocument.Parse(raw);
			var r = doc.RootElement;
			string name = r.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
			string text = r.TryGetProperty("text", out var tEl) ? tEl.GetString() ?? "" : "";
			log?.Invoke(src.Title + ": wg blob capture name='" + name + "' chars=" + text.Length);
			if (text.Length > 0 && WgConfig.ImportSizeOk(Encoding.UTF8.GetByteCount(text))) ImportAndClose(name, text);
			else { Say("این فایل کانفیگ WireGuard نیست"); log?.Invoke(src.Title + ": wg blob capture rejected (size)"); }
		}
		catch (Exception ex) { Say("خواندن کانفیگ ناموفق بود: " + ex.GetType().Name); log?.Invoke(src.Title + ": wg blob capture failed: " + ex.GetType().Name); }
	}

	/// <summary>One import path for DownloadStarting and blob capture; auto-return only on a verified save.</summary>
	void ImportAndClose(string name, string text)
	{
		if (_imported) return;
		try
		{
			var imp = new WgConfig.Import(text, name, fetchedAtSec: WgStore.Now);
			int n = WgStore.Add(src, new[] { imp });
			string line = WgConfig.ImportedText(src, n, n < 0 ? WgConfig.FirstProblem(src, new[] { imp }) : null);
			Say(line); log?.Invoke(line); imported?.Invoke(n, line);
			if (n >= 0) { _imported = true; Close(); } // item 2: config captured → back to the app by itself, ready to connect
			else log?.Invoke(src.Title + ": wg import rejected: " + line);
		}
		catch (Exception ex) { Say("کانفیگ ذخیره نشد: " + ex.GetType().Name); log?.Invoke(src.Title + ": wg save failed: " + ex.GetType().Name); }
	}
}
