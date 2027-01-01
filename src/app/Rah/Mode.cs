namespace Rah;

/// <summary>حالت‌های اتصال (0.11.5: فایل جدا تا آزمون‌های بودجه و اسکن هم آن را داشته باشند).</summary>
/// <remarks>0.12.0-free-configs: Free = «کانفیگ رایگان». 0.13.0: Tor manual-only; Fenix («VPN فایرفاکس») / Ghostunnel / Free also race in Auto/Foreign when ready (debug5c).
/// route64 removed by owner request. Batch 2 (Android parity): Windscribe / Proton, manual only.
/// Veilora = 13 (official site in-app, subscription link captured automatically), manual only; saved indices 0..12 keep their meaning.
/// SmartAi = 14 («کانفیگ رایگان هوشمند», appended after Veilora so every saved index keeps its meaning): clean-IP free configs for AI
/// services (SmartAiPlan), manual + delayed in Auto/Foreign like Free.
/// Outline removed by owner request: Direct = 5 … Proton = 12 now; a settings.txt written before that (no «modes=2» line)
/// is migrated once by <see cref="SavedMode"/> (saved Outline = 5 → Auto, everything after it shifts down one).</remarks>
internal enum Mode { Auto, Foreign, WireGuard, Masque, Psiphon, Direct, Hybrid, Free, Tor, Fenix, Ghostunnel, Windscribe, Proton, Veilora, SmartAi, VpnGate, TunnelBear }

/// <summary>Veilora is deferred to a later version (owner, 2026-12-30): the code stays, but while
/// <see cref="Enabled"/> is false the method is hidden everywhere (planets, chips, mode list, settings
/// drawer) and cannot connect (gate closed, no candidate, saved Veilora mode falls back to Auto).
/// Re-enable by flipping this one flag (Android: VeiloraFeature.ENABLED in Plan.kt).</summary>
internal static class VeiloraFeature { internal const bool Enabled = true; } // owner 2027-01-01: Veilora enabled as a supported method

internal static class SavedMode
{
	/// <summary>Line 4 of settings.txt once the saved index uses the current numbering (no Outline).</summary>
	internal const string Marker = "modes=2";
	/// <summary>Saved mode index → current index. current = the file already carries <see cref="Marker"/>;
	/// otherwise it predates the Outline removal (Outline was 5, Direct 6 … Proton 13).</summary>
	internal static int Migrate(int saved, bool current)
	{
		if (current && saved == (int)Mode.Auto) return (int)Mode.Foreign; // Auto removed (owner 2027-01-01): saved Auto becomes «خروجی غیرایرانی» (fastest real non-Iran race)
		if (current && !VeiloraFeature.Enabled && saved == (int)Mode.Veilora) return (int)Mode.Foreign;
		if (current) return saved >= 0 && saved <= (int)Mode.TunnelBear ? saved : (int)Mode.Foreign; // SmartAi = 14 (appended; 0..13 unchanged)
		if (saved < 0 || saved > 13 || saved == 0) return (int)Mode.Foreign; // legacy Auto deleted too
		if (saved == 5) return (int)Mode.Foreign; // Outline removed → «خروجی غیرایرانی» (its Direct branches still race there)
		return saved > 5 ? saved - 1 : saved;
	}
}
