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
/// config generator; each download (.conf, ≤ 256 KB) is taken by DownloadStarting/blob hook, stored with WgStore.Add and the window
/// STAYS OPEN for more downloads; after the first success a small banner offers returning to RahVPN (closing also returns) (item 2 — no manual file/paste import section exists). Only the provider's hosts load
/// in the window (WgConfig.OfficialUrl); any other link opens in the user's own browser, and a Google/Apple sign-in (blocked by
/// Google/Apple inside embedded views) is refused with WgConfig.SocialText plus the «مرورگر خارجی» button — no UA is spoofed, no
/// request is made by RahVPN; the only injected script (BlobHookJs) reads the text of a blob/data .conf the user
/// themselves clicks Download on, because such downloads may never reach DownloadStarting — it never reads passwords or page content, no header is changed, password autosave/autofill are off. No WebView2 runtime →
/// the site opens in the user's browser, where a download cannot be handed back automatically; that is said plainly in the log.
/// </summary>
internal static class WgForms
{
	/// <summary>Opens the official-site window; false when WebView2 is not usable here (the caller then opens the user's browser).</summary>
	internal static bool TryOpenSite(IWin32Window owner, WgConfig.Source s, Action<int, string> imported, Action<string> log, bool signup = false)
	{
		try { OpenSite(owner, s, imported, log, signup); return true; }
		catch (Exception ex) when (ex is FileNotFoundException || ex is FileLoadException || ex is DllNotFoundException || ex is BadImageFormatException || ex is TypeLoadException)
		{ log?.Invoke(s.Title + ": WebView2 در دسترس نیست (" + ex.GetType().Name + ")"); return false; }
	}
	[MethodImpl(MethodImplOptions.NoInlining)] // the WebView2 assemblies load here, so a missing one is caught by TryOpenSite
	static void OpenSite(IWin32Window owner, WgConfig.Source s, Action<int, string> imported, Action<string> log, bool signup)
	{
		var f = new WgSiteForm(s, imported, log, signup);
		f.Show(owner);
	}

	/// <summary>The user's own browser on the generator page (WebView2 missing / Google-Apple sign-in): a download there cannot be captured automatically.</summary>
	internal static void OpenInBrowser(WgConfig.Source s, bool signup = false)
	{
		try { Process.Start(new ProcessStartInfo(signup ? WgConfig.SignupUrl(s) : s.GeneratorUrl) { UseShellExecute = true }); } catch { }
	}

}

/// <summary>The provider's official site in WebView2 (see WgForms). Non-modal so the log keeps running; one window per source.</summary>
internal sealed class WgSiteForm : Form
{
	static readonly Dictionary<string, WgSiteForm> open = new();
	readonly WgConfig.Source src; readonly Action<int, string> imported; readonly Action<string> log;
	readonly WebView2 web; readonly Label status; readonly Panel banner; readonly Label bannerText; readonly bool signup; int _added; bool _generatorReached; bool _generatorRedirected;

	internal WgSiteForm(WgConfig.Source s, Action<int, string> imported, Action<string> log, bool signup = false)
	{
		src = s; this.imported = imported; this.log = log; this.signup = signup;
		if (signup && open.TryGetValue(s.Id + ":signup", out var oldSignup) && !oldSignup.IsDisposed) oldSignup.Close();
		if (!signup && open.TryGetValue(s.Id, out var old) && !old.IsDisposed)
		{
			log?.Invoke(s.Title + ": پنجرهٔ سایت رسمی از قبل باز بود؛ همان پنجره جلو آمد (تازه باز نشد) — در سازندهٔ کانفیگ " + WgConfig.CreateDownloadHint);
			if (old.WindowState == FormWindowState.Minimized) old.WindowState = FormWindowState.Normal; // restore minimized, else Activate looks like nothing happened
			old.Activate(); Shown += (o, e) => Close(); return;
		}
		open[s.Id + (signup ? ":signup" : "")] = this;
		Text = signup ? "ساخت حساب رایگان " + s.Title : "سایت " + s.Title + " — گرفتن کانفیگ"; ClientSize = new Size(1100, 780); StartPosition = FormStartPosition.CenterScreen;
		RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.F(9.5f); Icon = (Owner ?? Form.ActiveForm)?.Icon;
		var steps = new Label { Text = signup ? WgConfig.SignupSteps(s) : WgConfig.SiteSteps(s), Dock = DockStyle.Top, Height = 112, Padding = new Padding(12, 8, 12, 4), Font = Theme.F(9.5f) };
		status = new Label { Dock = DockStyle.Fill, Padding = new Padding(12, 6, 12, 4), Font = Theme.F(9.5f, FontStyle.Bold), ForeColor = Theme.Dim, Text = signup ? "در حال باز کردن صفحهٔ ساخت حساب…" : "در حال باز کردن سایت…" };
		var ext = new Button { Text = "باز کردن در مرورگر", Dock = DockStyle.Right, Width = 150, FlatStyle = FlatStyle.Flat, Font = Theme.F(9.5f, FontStyle.Bold), BackColor = Theme.Surface, ForeColor = Theme.Fg };
		ext.FlatAppearance.BorderColor = Theme.Line;
		ext.Visible = !signup; ext.Click += (o, e) => { WgForms.OpenInBrowser(src, signup); Say(signup ? "صفحهٔ ساخت حساب در مرورگر شما باز شد؛ بعد از ساخت حساب به راه برگردید و وارد شوید" : "سایت در مرورگر شما باز شد؛ کانفیگ فقط از همین پنجرهٔ داخل برنامه خودش گرفته می‌شود"); };
		var bottom = new Panel { Dock = DockStyle.Bottom, Height = 42, BackColor = Theme.Bg };
		bottom.Controls.Add(status); bottom.Controls.Add(ext);
		bannerText = new Label { Dock = DockStyle.Fill, Padding = new Padding(12, 8, 12, 4), Font = Theme.F(10f, FontStyle.Bold), ForeColor = Theme.Fg };
		var back = new Button { Text = WgConfig.ReturnButton, Dock = DockStyle.Right, Width = 260, FlatStyle = FlatStyle.Flat, Font = Theme.F(9.5f, FontStyle.Bold), BackColor = Theme.Surface, ForeColor = Theme.Fg };
		back.FlatAppearance.BorderColor = Theme.Amber; back.Click += (o, e) => Close();
		banner = new Panel { Dock = DockStyle.Top, Height = 52, BackColor = Theme.Surface2, Visible = false };
		banner.Controls.Add(bannerText); banner.Controls.Add(back);
		web = new WebView2 { Dock = DockStyle.Fill, RightToLeft = RightToLeft.No };
		Controls.Add(web); Controls.Add(bottom); Controls.Add(banner); Controls.Add(steps);
		HandleCreated += (o, e) => Theme.TitleBar(Handle);
		FormClosed += (o, e) => { string k = src.Id + (signup ? ":signup" : ""); if (open.TryGetValue(k, out var w) && w == this) open.Remove(k); };
		Shown += async (o, e) => await StartAsync();
	}

	void Say(string t) { if (!IsDisposed) status.Text = t; }

	async Task StartAsync()
	{
		log?.Invoke(signup ? src.Title + ": صفحهٔ ساخت حساب با نمایهٔ کاملاً تازه باز شد؛ رمز فقط همان‌جا زده می‌شود و راه آن را نمی‌بیند" : src.Title + ": پنجرهٔ تازهٔ سایت باز شد؛ با حساب خودتان وارد شوید و در سازندهٔ کانفیگ WireGuard " + WgConfig.CreateDownloadHint);
		try
		{
			string profileDir = signup ? Path.Combine(WgStore.Dir, "signup-" + src.Id + "-" + Guid.NewGuid().ToString("N")) : WgStore.WebDir(src);
			if (signup) { try { foreach (var d in Directory.GetDirectories(WgStore.Dir, "signup-*")) try { Directory.Delete(d, true); } catch { } } catch { } }
			Directory.CreateDirectory(profileDir);
			var env = await CoreWebView2Environment.CreateAsync(null, profileDir);
			if (signup) FormClosed += (o2, e2) => { try { web.Dispose(); } catch { } try { Directory.Delete(profileDir, true); } catch { } };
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
				else if (e.Uri != null && e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) CaptureDataUri(e.Uri);
				else if (e.Uri != null && e.Uri.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)) CaptureBlobUri(cw, e.Uri);
				else if (WgConfig.OfficialUrl(src, e.Uri)) cw.Navigate(e.Uri); else External(e.Uri);
			};
			cw.SourceChanged += (o, e) => MaybeRedirectToGenerator(cw); // SPA sign-in route change: no NavigationCompleted fires
			cw.NavigationCompleted += (o, e) =>
			{
				string host = Uri.TryCreate(cw.Source ?? "", UriKind.Absolute, out var nu) ? nu.Host : "?";
				string path = Uri.TryCreate(cw.Source ?? "", UriKind.Absolute, out var pu) ? pu.AbsolutePath : "?";
				log?.Invoke(src.Title + ": ناوبری سایت رسمی تمام شد host=" + host + " path=" + path + " ok=" + e.IsSuccess + (e.IsSuccess ? "" : " (" + e.WebErrorStatus + ")"));
				if (e.IsSuccess) { MaybeRedirectToGenerator(cw); if (WgConfig.IsGeneratorPage(src, cw.Source ?? "")) _ = cw.ExecuteScriptAsync(WgConfig.WireGuardScrollJs); }
				Say(e.IsSuccess ? signup ? "صفحهٔ ساخت حساب باز است؛ حساب را بسازید، بعد این پنجره را ببندید و در راه وارد شوید"
					: "سایت باز است؛ بعد از ورود، در سازندهٔ کانفیگ WireGuard " + WgConfig.CreateDownloadHint
					: "سایت باز نشد (" + e.WebErrorStatus + ")؛ اگر فیلتر است اول راه را با روش دیگری مثل «خودکار» وصل کنید");
			};
			cw.DownloadStarting += OnDownload;
			cw.WebMessageReceived += OnWebMessage;
			await cw.AddScriptToExecuteOnDocumentCreatedAsync(BlobHookJs);
			if (signup) cw.Navigate(WgConfig.SignupUrl(src)); else cw.Navigate(src.GeneratorUrl);
		}
		catch (Exception ex)
		{
			// WebView2 runtime missing / failed: the site opens in the user's browser, but a download there cannot be captured automatically (no manual import section)
			log?.Invoke(signup ? src.Title + ": WebView2 باز نشد (" + ex.GetType().Name + ")؛ برای حفظ نمایهٔ تازه، ساخت حساب در مرورگر خارجی باز نشد"
				: src.Title + ": WebView2 باز نشد (" + ex.GetType().Name + ")؛ سایت در مرورگر باز شد ولی کانفیگ از آن‌جا خودکار گرفته نمی‌شود — WebView2 را نصب/فعال کنید و دوباره از تنظیمات باز کنید");
			if (!signup) WgForms.OpenInBrowser(src, signup);
			Close();
		}
	}

	/// <summary>Sign-in landed on account Home instead of the generator: go there ourselves, once,
	/// and never again after the generator was reached (the user may browse Home afterwards).</summary>
	void MaybeRedirectToGenerator(CoreWebView2 cw)
	{
		string url = cw.Source ?? "";
		if (WgConfig.IsGeneratorPage(src, url)) { _generatorReached = true; return; }
		if (signup || _generatorReached || _generatorRedirected || !WgConfig.NeedsGeneratorRedirect(src, url)) return; // signup never jumps to the paid generator
		_generatorRedirected = true;
		string host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "?";
		string path = Uri.TryCreate(url, UriKind.Absolute, out var v) ? v.AbsolutePath : "?";
		log?.Invoke(src.Title + ": ورود تمام شد ولی صفحهٔ خانهٔ حساب آمد (host=" + host + " path=" + path + ")؛ خودکار به سازندهٔ کانفیگ WireGuard می‌روم");
		Say("ورود انجام شد؛ در حال رفتن به سازندهٔ کانفیگ WireGuard…");
		cw.Navigate(src.GeneratorUrl);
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
		string dlHost = Uri.TryCreate(op.Uri ?? "", UriKind.Absolute, out var du) ? du.Host : "?";
		string dlPath = (op.Uri ?? "").StartsWith("blob:", StringComparison.OrdinalIgnoreCase) ? "blob"
			: (op.Uri ?? "").StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? "data" : "https";
		log?.Invoke(src.Title + ": " + WgConfig.CaptureLog(dlPath, name, op.MimeType, null, dlHost)
			+ " bytes=" + (op.TotalBytesToReceive?.ToString() ?? "?"));
		if (!WgConfig.DownloadSizeOk(op.TotalBytesToReceive)) { e.Cancel = true; Say("این فایل کانفیگ WireGuard نیست (بزرگ‌تر از ۲۵۶ کیلوبایت)"); log?.Invoke(src.Title + ": دانلود لغو شد؛ حجم شناخته‌شده بزرگ‌تر از ۲۵۶ کیلوبایت بود"); return; }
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
				if (op.State != CoreWebView2DownloadState.Completed) { Say("دانلود کانفیگ کامل نشد (" + op.InterruptReason + ")؛ دوباره " + WgConfig.CreateDownloadHint); log?.Invoke(src.Title + ": دانلود کانفیگ کامل نشد، دلیل قطع: " + op.InterruptReason); return; }
				var fi = new FileInfo(tmp);
				if (!fi.Exists || !WgConfig.ImportSizeOk(fi.Length)) { Say("این فایل کانفیگ WireGuard نیست؛ دوباره " + WgConfig.CreateDownloadHint); log?.Invoke(src.Title + ": فایل دانلودشده کانفیگ معتبر نبود (حجم " + (fi.Exists ? fi.Length : 0) + ")"); return; }
				ImportOne(name, File.ReadAllText(tmp, Encoding.UTF8));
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
  const post = o => { try { window.chrome.webview.postMessage(JSON.stringify(o)); } catch (e) {} };
  const send = (nm, txt) => { if (txt && txt.length <= 262144) post({ kind: 'rah-wg-conf', name: nm, text: txt }); else post({ kind: 'rah-wg-miss', reason: txt ? 'too-large' : 'empty' }); };
  const miss = r => post({ kind: 'rah-wg-miss', reason: r });
  const grab = (href, nm) => {
    if (!href) return false;
    if (href.startsWith('blob:')) {
      const b = blobs[href];
      if (b) { if (b.size <= 262144) b.text().then(t => send(nm, t)).catch(() => miss('blob-read-failed')); else miss('too-large'); }
      else fetch(href).then(r => r.text()).then(t => send(nm, t)).catch(() => miss('blob-map-miss-fetch-failed'));
      return true;
    }
    if (href.startsWith('data:')) {
      try {
        const comma = href.indexOf(','), meta = href.slice(5, comma), body = href.slice(comma + 1);
        send(nm, meta.endsWith(';base64') ? new TextDecoder().decode(Uint8Array.from(atob(body), c => c.charCodeAt(0))) : decodeURIComponent(body));
      } catch (e) { miss('data-decode-failed'); }
      return true;
    }
    return false;
  };
  document.addEventListener('click', ev => {
    const t = ev.target;
    const a = t && t.closest ? t.closest('a[download], a[href^=""blob:""], a[href^=""data:""]') : null;
    if (a) grab(a.getAttribute('href') || '', a.getAttribute('download') || '');
  }, true);
  // detached anchor (never in the document, so no click event reaches the listener above)
  const anchorClick = HTMLAnchorElement.prototype.click;
  HTMLAnchorElement.prototype.click = function () {
    if (grab(this.getAttribute('href') || this.href || '', this.getAttribute('download') || '')) return;
    return anchorClick.call(this);
  };
  const open0 = window.open;
  window.open = function (url) {
    if (typeof url === 'string' && grab(url, '')) return null;
    return open0.apply(window, arguments);
  };
})();";

	void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
	{
		string raw;
		try { raw = e.TryGetWebMessageAsString(); } catch { return; }
		if (string.IsNullOrEmpty(raw)) return;
		if (raw.StartsWith("{\"kind\":\"rah-wg-miss\""))
		{
			string reason = "?";
			try { if (MiniJson.Parse(raw) is Dictionary<string, object> mr && mr.TryGetValue("reason", out var rv)) reason = rv as string ?? "?"; } catch { }
			log?.Invoke(src.Title + ": wg blob miss reason=" + reason + "؛ کانفیگ گرفته نشد، دوباره " + WgConfig.CreateDownloadHint);
			Say("کانفیگ گرفته نشد (" + reason + ")؛ دوباره " + WgConfig.CreateDownloadHint);
			return;
		}
		if (!raw.StartsWith("{\"kind\":\"rah-wg-conf\"")) return;
		try
		{
			if (!(MiniJson.Parse(raw) is Dictionary<string, object> r)) return;
			string name = r.TryGetValue("name", out var nEl) ? nEl as string ?? "" : "";
			string text = r.TryGetValue("text", out var tEl) ? tEl as string ?? "" : "";
			log?.Invoke(src.Title + ": " + WgConfig.CaptureLog("blob", name, null, null,
				Uri.TryCreate(web.Source?.ToString() ?? "", UriKind.Absolute, out var bu) ? bu.Host : "?") + " chars=" + text.Length);
			if (text.Length > 0 && WgConfig.ImportSizeOk(Encoding.UTF8.GetByteCount(text))) ImportOne(name, text);
			else { Say("این فایل کانفیگ WireGuard نیست"); log?.Invoke(src.Title + ": wg blob capture rejected (size)"); }
		}
		catch (Exception ex) { Say("خواندن کانفیگ ناموفق بود: " + ex.GetType().Name); log?.Invoke(src.Title + ": wg blob capture failed: " + ex.GetType().Name); }
	}

	/// <summary>New-window data: download captured here (base64 or percent-encoded), not dropped.</summary>
	void CaptureDataUri(string uri)
	{
		try
		{
			int comma = uri.IndexOf(',');
			if (comma < 0) { log?.Invoke(src.Title + ": wg blob miss reason=data-no-comma"); return; }
			string meta = uri.Substring(5, comma - 5), body = uri.Substring(comma + 1);
			string text = meta.EndsWith(";base64", StringComparison.OrdinalIgnoreCase)
				? Encoding.UTF8.GetString(Convert.FromBase64String(body)) : Uri.UnescapeDataString(body);
			log?.Invoke(src.Title + ": " + WgConfig.CaptureLog("data", null, null, null,
				Uri.TryCreate(web.Source?.ToString() ?? "", UriKind.Absolute, out var du2) ? du2.Host : "?") + " chars=" + text.Length);
			if (text.Length > 0 && WgConfig.ImportSizeOk(Encoding.UTF8.GetByteCount(text))) ImportOne("", text);
			else { Say("این فایل کانفیگ WireGuard نیست؛ دوباره " + WgConfig.CreateDownloadHint); log?.Invoke(src.Title + ": wg data capture rejected (size)"); }
		}
		catch (Exception ex) { log?.Invoke(src.Title + ": wg blob miss reason=data-decode-failed (" + ex.GetType().Name + ")"); Say("کانفیگ گرفته نشد؛ دوباره " + WgConfig.CreateDownloadHint); }
	}

	/// <summary>New-window blob: fetch it inside the page that created it and post the text back (same message as the hook).</summary>
	void CaptureBlobUri(CoreWebView2 cw, string uri)
	{
		log?.Invoke(src.Title + ": دانلود blob در پنجرهٔ جدید؛ از داخل همان صفحه گرفته می‌شود");
		string js = "fetch(" + WgConfig.J(uri) + ").then(r=>r.text()).then(t=>window.chrome.webview.postMessage(JSON.stringify({kind:'rah-wg-conf',name:'',text:t})))"
			+ ".catch(()=>window.chrome.webview.postMessage(JSON.stringify({kind:'rah-wg-miss',reason:'new-window-blob-fetch-failed'})))";
		try { _ = cw.ExecuteScriptAsync(js); }
		catch (Exception ex) { log?.Invoke(src.Title + ": wg blob miss reason=new-window-blob-script-failed (" + ex.GetType().Name + ")"); }
	}

	/// <summary>One import path for DownloadStarting and blob/data capture. Multi-download: every
	/// successful config is added and the window STAYS OPEN (small banner after the first success);
	/// returning is the banner button or closing the window. OpenVPN downloads are named as such.</summary>
	void ImportOne(string name, string text)
	{
		try
		{
			var imp = new WgConfig.Import(text, name, fetchedAtSec: WgStore.Now);
			if (WgConfig.LooksOpenVpn(text))
			{
				int ov = WgStore.AddOvpn(src, imp);
				string oline = ov > 0 ? WgConfig.OvpnSavedText(src, ov) : WgConfig.OpenVpnText(src);
				Say(oline); log?.Invoke(oline + " " + (WgConfig.ParseOvpn(text, name) is WgConfig.OvpnConfig oc ? WgConfig.OvpnSummary(oc) : ""));
				if (ov > 0) { _added++; bannerText.Text = WgConfig.BannerText(src, _added, ov); banner.Visible = true; }
				return;
			}
			int n = WgStore.Add(src, new[] { imp });
			string line = WgConfig.ImportedText(src, n, n == -1 ? WgConfig.FirstProblem(src, new[] { imp }) : null);
			Say(line); log?.Invoke(line); imported?.Invoke(n, line);
			if (n > 0)
			{
				_added++;
				bannerText.Text = WgConfig.BannerText(src, _added, n);
				banner.Visible = true; // noticeable, small, non-modal: more downloads still work underneath
				log?.Invoke(src.Title + ": wg multi-download added=" + _added + " total=" + n + "؛ پنجره باز می‌ماند");
			}
			else
			{
				log?.Invoke(src.Title + ": wg import rejected (n=" + n + "): " + line);
				if (WgConfig.LooksOpenVpn(text) && web.CoreWebView2 != null) _ = web.CoreWebView2.ExecuteScriptAsync(WgConfig.WireGuardScrollJs); // back to the WireGuard section
			}
		}
		catch (Exception ex) { Say("کانفیگ ذخیره نشد: " + ex.GetType().Name); log?.Invoke(src.Title + ": wg save failed: " + ex.GetType().Name); }
	}

}
