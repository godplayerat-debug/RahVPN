namespace Rah;

/// <summary>حالت‌های اتصال (0.11.5: فایل جدا تا آزمون‌های بودجه و اسکن هم آن را داشته باشند).</summary>
/// <remarks>0.12.0-free-configs: Free = «کانفیگ رایگان» (manual only; appended so saved mode indices 0–7 keep their meaning). 0.13.0: Tor = 9, Fenix = 10 («VPN فایرفاکس»), Ghostunnel = 11, all manual only. route64 (was 12) removed by owner request. Batch 2 (Android parity): Windscribe = 12, Proton = 13 (same numbers as Android Plan.kt Mode), manual only; an old saved 12 (route64) now opens Windscribe, which the connect gate holds until a config is imported.</remarks>
internal enum Mode { Auto, Foreign, WireGuard, Masque, Psiphon, Outline, Direct, Hybrid, Free, Tor, Fenix, Ghostunnel, Windscribe, Proton }
