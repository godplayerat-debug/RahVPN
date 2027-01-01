namespace Rah;

/// <summary>
/// Batch 1 (Android parity, e2ec35d ModeUiPlan.connectGate): an account / bridge method that is not set up must not start a race on the
/// connect click and then fail with E187 / E180 / E171; the click is refused and the Persian reason shows under the sun / power button.
/// null = connecting is allowed. Fenix and Ghostunnel need their sign-in; Tor needs at least one valid bridge for «پل دستی» / WebTunnel
/// (the same list RunTorAsync uses, TorPlan.Bridges). Batch 2: Windscribe / Proton need at least one usable
/// WireGuard config of their own source (wgCount = WgStore.Count of that source, configs WgConfig.Parse accepts), like Android's wgCount.
/// Every other method (Auto, free configs, …) needs nothing, so it is never gated.
/// </summary>
internal static class ConnectGate
{
	internal const string FenixText = "برای «VPN فایرفاکس» اول از تنظیمات وارد حساب فایرفاکس شوید";
	internal const string GhostText = "برای Ghostunnel اول از تنظیمات وارد حساب شوید";
	internal const string TorText = "برای این پل Tor اول پل معتبر وارد کنید";
	internal const string WindscribeText = "برای Windscribe اول از تنظیمات وارد حساب رایگان شوید (حساب ندارید؟ «ساخت حساب رایگان») یا با حساب پولی از سایت کانفیگ بگیرید";
	internal const string ProtonText = "برای Proton VPN اول از تنظیمات «گرفتن کانفیگ از سایت» را بزنید تا کانفیگ خودش گرفته شود";
	internal const string TunnelBearText = "برای TunnelBear اول از تنظیمات وارد حساب شوید تا سرورها آماده شوند";
	internal const string VeilText = "برای Veilora اول از تنظیمات وارد حساب شوید تا اشتراک خودش گرفته شود";

	internal static string For(Mode m, bool fenixSignedIn, bool ghostSignedIn, string torTransport, string torBridges, int wgCount = 0, bool veilReady = false) => m switch
	{
		Mode.Fenix => fenixSignedIn ? null : FenixText,
		Mode.Ghostunnel => ghostSignedIn ? null : GhostText,
		Mode.Tor => TorPlan.Bridges(torTransport, torBridges).Count == 0 ? TorText : null,
		Mode.Windscribe => wgCount > 0 ? null : WindscribeText,
		Mode.Proton => wgCount > 0 ? null : ProtonText,
		Mode.Veilora => VeiloraFeature.Enabled && veilReady ? null : VeilText,
		Mode.TunnelBear => wgCount > 0 ? null : TunnelBearText, // deferred: gate stays closed even with a captured subscription
		_ => null,
	};
	/// <summary>Is this line one of the gate reasons (so the form can clear it once the gate opens, and never hide another error)?</summary>
	internal static bool IsGateText(string s) => s == FenixText || s == GhostText || s == TorText || s == WindscribeText || s == ProtonText || s == VeilText || s == TunnelBearText;
}

/// <summary>
/// Batch 3 (owner field log 2026-12-28: tapping the Windscribe planet while connected logged «این روش تنظیم جداگانه ندارد» and showed an empty
/// dark drawer — the Windscribe/Proton rows were never moved into the drawer). Every selectable method maps to its own settings section; only
/// Auto and «خروجی خارجی» truly have none. A route that goes through «کانفیگ رایگان» or Ghostunnel (WARP / Direct / Hybrid exits —
/// the «supported methods» lists, Methods.*Routes) also opens that method's section, so Ghostunnel's sign-in / protocol / country are reachable
/// wherever Ghostunnel is offered. Android ModeUiPlan.sectionFor has the account sections; Windows adds the route / region / option sections.
/// </summary>
internal static class ModeSettings
{
	internal const string None = "none", Routes = "routes", Region = "region", Opts = "opts", Free = "free", Tor = "tor", Fenix = "fenix", Ghost = "ghost", Wg = "wg", Veil = "veil", VpnGate = "vpngate";
	internal static string SectionFor(Mode m) => m switch
	{
		Mode.WireGuard or Mode.Masque or Mode.Hybrid => Routes,
		Mode.Psiphon => Region,
		Mode.Direct => Opts,
		Mode.Free or Mode.SmartAi => Free, // کانفیگ رایگان هوشمند shares the free-config hub settings section
		Mode.Tor => Tor,
		Mode.Fenix => Fenix,
		Mode.Ghostunnel => Ghost,
		Mode.Windscribe or Mode.Proton or Mode.TunnelBear => Wg,
		Mode.Veilora => VeiloraFeature.Enabled ? Veil : None,
		Mode.VpnGate => VpnGate, // deferred: no settings section
		_ => None, // Auto, Foreign
	};
	/// <summary>Sections the drawer shows for mode m whose exits / branches are routeIds: its own, plus «کانفیگ رایگان» / Ghostunnel when an exit goes through them.</summary>
	internal static System.Collections.Generic.List<string> Sections(Mode m, System.Collections.Generic.IEnumerable<string> routeIds)
	{
		var l = new System.Collections.Generic.List<string>();
		var own = SectionFor(m); if (own != None) l.Add(own);
		foreach (var id in routeIds ?? new string[0])
		{
			if (id == Methods.FreeRoute && !l.Contains(Free)) l.Add(Free);
			if (id == GhostPlan.Id && !l.Contains(Ghost)) l.Add(Ghost);
		}
		return l;
	}
	internal static bool HasSettings(Mode m) => SectionFor(m) != None;
	/// <summary>
	/// Owner rule (batch 3, Android d368676): methods, chips and menus are never disabled — not while connecting, connected or disconnecting; only the
	/// connect button is gated. Planet clicks (owner 2027-01-01): a SINGLE click only selects the method and opens its settings drawer — it never
	/// switches or disconnects a live connection, and never connects while idle. A DOUBLE click is the quick action: while live it switches at once
	/// (the old connection goes, the new method connects), while idle it connects at once; a closed gate (sign-in / bridge / config missing) keeps
	/// any current connection and only selects (SelectKeep: Ghostunnel / Fenix sign-in needs a non-Iranian exit). Double-clicking the method that is
	/// already live is Already (no pointless reconnect). Note same (already selected — the first click of a double-click selects it) must NOT block
	/// Quick: only sameLive (the live tunnel is this method) does. Classic-UI chips keep the batch-3 rule (Legacy): another chip while live switches.
	/// </summary>
	internal enum PickIntent { Legacy, Single, Quick }
	internal enum PickAction { ToggleDrawer, Select, Switch, SelectKeep, Connect, Already }
	internal static PickAction OnPick(bool same, bool live, bool gateOpen) => OnPick(PickIntent.Legacy, same, live, gateOpen);
	internal static PickAction OnPick(PickIntent intent, bool same, bool live, bool gateOpen, bool sameLive = false) =>
		intent == PickIntent.Single ? (same ? PickAction.ToggleDrawer : PickAction.Select)
		: intent == PickIntent.Quick ? (live && sameLive ? PickAction.Already : !gateOpen ? PickAction.SelectKeep : live ? PickAction.Switch : PickAction.Connect)
		: same ? PickAction.ToggleDrawer : !live ? PickAction.Select : gateOpen ? PickAction.Switch : PickAction.SelectKeep;
	/// <summary>2026-12-29 owner item 6: changing Ghostunnel's country / protocol while connecting or connected reconnects at once when the live
	/// connection uses Ghostunnel (was: «از اتصال بعدی» — the old server stayed until a manual reconnect); otherwise it applies to the next connect.</summary>
	internal static bool ReconnectOnSetting(bool live, bool usesMethod) => live && usesMethod;
	/// <summary>Sun / power button greyed only while idle with a closed gate; never while connecting / connected (it is the cancel / disconnect button then).</summary>
	internal static bool SunLocked(string gate, bool idle) => gate != null && idle;
	/// <summary>Header title while connected: the connected method, plus the selected method when it differs (a pick whose gate is closed keeps the
	/// current connection: PickAction.SelectKeep) — field: header «Ghostunnel» while the Windscribe planet was the selected one, nothing said which was which.</summary>
	internal static string HeaderTitle(string connectedMethod, int connectedMode, int selectedMode, string selectedLabel) =>
		string.IsNullOrEmpty(connectedMethod) ? "" : connectedMode >= 0 && selectedMode != connectedMode && !string.IsNullOrEmpty(selectedLabel)
			? connectedMethod + " • اتصال بعدی: " + selectedLabel : connectedMethod;
}
