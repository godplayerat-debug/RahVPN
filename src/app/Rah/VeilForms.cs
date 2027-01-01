using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Rah;

/// <summary>
/// Veilora official site inside RahVPN (WebView2, its own profile under id\veilora\web — the WgSiteForm pattern):
/// the user signs in on my.veilora.net with their own account and the account's subscription link is captured
/// automatically, stored DPAPI-encrypted (VeilNet.SaveLink) and the window closes by itself, back to the app
/// ready to connect. NO manual import section, NO private API, NO password is read or stored, no UA is spoofed,
/// password autosave/autofill are off. Only veilora.net loads in the window (VeilPlan.OfficialUrl); other links
/// open in the user's own browser and a Google/Apple sign-in is refused with VeilPlan.SocialText plus the
/// «مرورگر خارجی» button. Capture paths, all validated by VeilPlan.IsSubscriptionUrl in C# before storing:
/// a navigation to the subscription URL itself, and the injected CaptureJs, which forwards ONLY strings that
/// already look like a veilora.net subscription URL (from link hrefs, non-password input/textarea values, data-*
/// attributes, visible text, or a clipboard write the user triggered with the site's copy button) — never
/// password fields, never other page content. The link is never logged. No WebView2 runtime → the site opens in
/// the user's browser, where the link cannot be handed back automatically; that is said plainly in the log.
/// </summary>
internal static class VeilForms
{
	/// <summary>Opens the official-site window; false when WebView2 is not usable here (caller opens the browser).</summary>
	internal static bool TryOpenSite(IWin32Window owner, Action<string> captured, Action<string> log)
	{
		try { OpenSite(owner, captured, log); return true; }
		catch (Exception ex) when (ex is FileNotFoundException || ex is FileLoadException || ex is DllNotFoundException || ex is BadImageFormatException || ex is TypeLoadException)
		{ log?.Invoke("Veilora: WebView2 در دسترس نیست (" + ex.GetType().Name + ")"); return false; }
	}
	[MethodImpl(MethodImplOptions.NoInlining)] // the WebView2 assemblies load here, so a missing one is caught by TryOpenSite
	static void OpenSite(IWin32Window owner, Action<string> captured, Action<string> log)
	{
		var f = new VeilSiteForm(captured, log);
		f.Show(owner);
	}

	/// <summary>The user's own browser on the official site (WebView2 missing / Google-Apple sign-in): a link there cannot be captured automatically.</summary>
	internal static void OpenInBrowser()
	{
		try { Process.Start(new ProcessStartInfo(VeilPlan.Site) { UseShellExecute = true }); } catch { }
	}
}

/// <summary>The Veilora official site in WebView2 (see VeilForms). Non-modal; one window.</summary>
internal sealed class VeilSiteForm : Form
{
	static VeilSiteForm open;
	readonly Action<string> captured; readonly Action<string> log;
	readonly WebView2 web; readonly Label status; bool _captured;

	internal VeilSiteForm(Action<string> captured, Action<string> log)
	{
		this.captured = captured; this.log = log;
		if (open != null && !open.IsDisposed) { open.Activate(); Shown += (o, e) => Close(); return; }
		open = this;
		Text = "سایت رسمی Veilora — ورود با حساب خودتان"; ClientSize = new Size(1100, 780); StartPosition = FormStartPosition.CenterScreen;
		RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; BackColor = Theme.Bg; ForeColor = Theme.Fg; Font = Theme.F(9.5f); Icon = (Owner ?? Form.ActiveForm)?.Icon;
		var steps = new Label { Text = VeilPlan.SiteSteps, Dock = DockStyle.Top, Height = 112, Padding = new Padding(12, 8, 12, 4), Font = Theme.F(9.5f) };
		status = new Label { Dock = DockStyle.Fill, Padding = new Padding(12, 6, 12, 4), Font = Theme.F(9.5f, FontStyle.Bold), ForeColor = Theme.Dim, Text = "در حال باز کردن سایت رسمی…" };
		var ext = new Button { Text = "مرورگر خارجی", Dock = DockStyle.Right, Width = 150, FlatStyle = FlatStyle.Flat, Font = Theme.F(9.5f, FontStyle.Bold), BackColor = Theme.Surface, ForeColor = Theme.Fg };
		ext.FlatAppearance.BorderColor = Theme.Line;
		ext.Click += (o, e) => { VeilForms.OpenInBrowser(); Say("سایت رسمی در مرورگر خارجی باز شد؛ لینک اشتراک فقط از همین پنجرهٔ داخل برنامه خودش گرفته می‌شود"); };
		var bottom = new Panel { Dock = DockStyle.Bottom, Height = 42, BackColor = Theme.Bg };
		bottom.Controls.Add(status); bottom.Controls.Add(ext);
		web = new WebView2 { Dock = DockStyle.Fill, RightToLeft = RightToLeft.No };
		Controls.Add(web); Controls.Add(bottom); Controls.Add(steps);
		HandleCreated += (o, e) => Theme.TitleBar(Handle);
		FormClosed += (o, e) => { if (open == this) open = null; };
		Shown += async (o, e) => await StartAsync();
	}

	void Say(string t) { if (!IsDisposed) status.Text = t; }

	async Task StartAsync()
	{
		try
		{
			string webDir = Path.Combine(VeilNet.Dir, "web");
			Directory.CreateDirectory(webDir);
			var env = await CoreWebView2Environment.CreateAsync(null, webDir);
			await web.EnsureCoreWebView2Async(env);
			var cw = web.CoreWebView2;
			cw.Settings.IsPasswordAutosaveEnabled = false; cw.Settings.IsGeneralAutofillEnabled = false; cw.Settings.AreDevToolsEnabled = false;
			cw.NavigationStarting += (o, e) =>
			{
				if (VeilPlan.IsSubscriptionUrl(e.Uri)) { e.Cancel = true; CaptureLink(e.Uri); return; } // the link itself was clicked
				if (VeilPlan.SocialBlocked(e.Uri)) { e.Cancel = true; Say(VeilPlan.SocialText); return; }
				if (VeilPlan.OfficialUrl(e.Uri)) return;
				e.Cancel = true; log?.Invoke("Veilora: ناوبری به میزبان غیررسمی در مرورگر خارجی باز شد (" + (Uri.TryCreate(e.Uri, UriKind.Absolute, out var bu) ? bu.Host : "?") + ")"); External(e.Uri);
			};
			cw.NewWindowRequested += (o, e) =>
			{
				e.Handled = true;
				if (VeilPlan.IsSubscriptionUrl(e.Uri)) CaptureLink(e.Uri);
				else if (VeilPlan.SocialBlocked(e.Uri)) Say(VeilPlan.SocialText);
				else if (VeilPlan.OfficialUrl(e.Uri)) cw.Navigate(e.Uri);
				else External(e.Uri);
			};
			cw.NavigationCompleted += (o, e) => Say(e.IsSuccess ? "سایت رسمی باز است؛ بعد از ورود، لینک اشتراک خودش گرفته می‌شود"
				: "سایت باز نشد (" + e.WebErrorStatus + ")؛ اگر فیلتر است اول RahVPN را با روش دیگری وصل کنید");
			cw.DownloadStarting += (o, e) => { e.Cancel = true; Say("دانلود لازم نیست؛ لینک اشتراک خودش از صفحه گرفته می‌شود"); };
			cw.WebMessageReceived += OnWebMessage;
			await cw.AddScriptToExecuteOnDocumentCreatedAsync(CaptureJs);
			cw.Navigate(VeilPlan.Site);
		}
		catch (Exception ex)
		{
			log?.Invoke("Veilora: WebView2 باز نشد (" + ex.GetType().Name + ")؛ سایت رسمی در مرورگر باز شد ولی لینک اشتراک از آن‌جا خودکار گرفته نمی‌شود — WebView2 را نصب/فعال کنید و دوباره از تنظیمات سایت رسمی را باز کنید");
			VeilForms.OpenInBrowser();
			Close();
		}
	}

	void External(string uri)
	{
		if (!Uri.TryCreate(uri ?? "", UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) return;
		try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); } catch { }
	}

	// Forwards ONLY veilora.net subscription-shaped URLs (the C# side re-validates with VeilPlan.IsSubscriptionUrl):
	// link hrefs, non-password input/textarea values, data-* attributes, visible text, and a clipboard write the
	// user triggered. Password fields are never read; no other page content leaves the page.
	const string CaptureJs = @"(() => {
  if (window.__rahVeilHook) return; window.__rahVeilHook = true;
  const re = /https:\/\/(?:sub\.veilora\.net\/[^\s""'<>\]\)]+|my\.veilora\.net\/(?:sub|subscription)\/[^\s""'<>\]\)]+)/gi;
  const sent = {};
  const send = u => { try { u = String(u || '').trim().replace(/[.,;:!?]+$/, ''); if (!u || sent[u]) return; sent[u] = 1;
    window.chrome.webview.postMessage(JSON.stringify({ kind: 'rah-veil-sub', url: u })); } catch (e) {} };
  const scanText = t => { if (!t) return; const m = String(t).match(re); if (m) m.forEach(send); };
  const scan = () => { try {
    document.querySelectorAll('a[href]').forEach(a => scanText(a.href));
    document.querySelectorAll('input:not([type=password]), textarea').forEach(i => scanText(i.value));
    document.querySelectorAll('[data-subscription],[data-sub],[data-url],[data-link]').forEach(el =>
      ['data-subscription','data-sub','data-url','data-link'].forEach(k => scanText(el.getAttribute(k))));
    if (document.body) { scanText(document.body.innerText); scanText(document.documentElement.innerHTML.replace(/&amp;/g, '&')); }
  } catch (e) {} };
  try { const w = navigator.clipboard && navigator.clipboard.writeText;
    if (w) navigator.clipboard.writeText = function (t) { scanText(t); return w.call(navigator.clipboard, t); }; } catch (e) {}
  document.addEventListener('click', () => setTimeout(scan, 300), true);
  setInterval(scan, 1500);
  if (document.readyState !== 'loading') scan(); else document.addEventListener('DOMContentLoaded', scan);
})();";

	void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
	{
		string raw;
		try { raw = e.TryGetWebMessageAsString(); } catch { return; }
		if (string.IsNullOrEmpty(raw) || !raw.StartsWith("{\"kind\":\"rah-veil-sub\"")) return;
		try
		{
			if (!(MiniJson.Parse(raw) is Dictionary<string, object> r)) return;
			string url = r.TryGetValue("url", out var uEl) ? uEl as string ?? "" : "";
			if (VeilPlan.IsSubscriptionUrl(url)) CaptureLink(url); // the link itself is never logged
		}
		catch { }
	}

	/// <summary>One capture path for navigation and the page hook; auto-return only on a verified save.</summary>
	void CaptureLink(string url)
	{
		if (_captured) return;
		if (!VeilNet.SaveLink(url)) { Say("این لینک اشتراک Veilora نیست"); return; }
		_captured = true;
		Say(VeilPlan.CapturedText); log?.Invoke(VeilPlan.CapturedText); captured?.Invoke(VeilPlan.CapturedText);
		Close(); // captured → back to the app by itself, ready to connect
	}
}
