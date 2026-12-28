namespace Rah;

/// <summary>
/// Batch 1 (Android parity, e2ec35d ModeUiPlan.connectGate): an account / bridge method that is not set up must not start a race on the
/// connect click and then fail with E187 / E180 / E171; the click is refused and the Persian reason shows under the sun / power button.
/// null = connecting is allowed. Fenix and Ghostunnel need their sign-in; Tor needs at least one valid bridge for «پل دستی» / WebTunnel
/// (the same list RunTorAsync uses, TorPlan.Bridges). Batch 2: Windscribe / Proton (Android modes 12 / 13) need at least one usable
/// WireGuard config of their own source (wgCount = WgStore.Count of that source, configs WgConfig.Parse accepts), like Android's wgCount.
/// Every other method (Auto, free configs, …) needs nothing, so it is never gated.
/// </summary>
internal static class ConnectGate
{
	internal const string FenixText = "برای «VPN فایرفاکس» اول از تنظیمات وارد حساب فایرفاکس شوید";
	internal const string GhostText = "برای Ghostunnel اول از تنظیمات وارد حساب شوید";
	internal const string TorText = "برای این پل Tor اول پل معتبر وارد کنید";
	internal const string WindscribeText = "برای Windscribe اول کانفیگ WireGuard وارد کنید";
	internal const string ProtonText = "برای Proton VPN اول کانفیگ WireGuard وارد کنید";

	internal static string For(Mode m, bool fenixSignedIn, bool ghostSignedIn, string torTransport, string torBridges, int wgCount = 0) => m switch
	{
		Mode.Fenix => fenixSignedIn ? null : FenixText,
		Mode.Ghostunnel => ghostSignedIn ? null : GhostText,
		Mode.Tor => TorPlan.Bridges(torTransport, torBridges).Count == 0 ? TorText : null,
		Mode.Windscribe => wgCount > 0 ? null : WindscribeText,
		Mode.Proton => wgCount > 0 ? null : ProtonText,
		_ => null,
	};
	/// <summary>Is this line one of the gate reasons (so the form can clear it once the gate opens, and never hide another error)?</summary>
	internal static bool IsGateText(string s) => s == FenixText || s == GhostText || s == TorText || s == WindscribeText || s == ProtonText;
}
