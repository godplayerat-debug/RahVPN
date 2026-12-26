namespace Rah;

/// <summary>حالت‌های اتصال (0.11.5: فایل جدا تا آزمون‌های بودجه و اسکن هم آن را داشته باشند).</summary>
/// <remarks>0.12.0-free-configs: Free = «کانفیگ رایگان» (manual only; appended so saved mode indices 0–7 keep their meaning). 0.13.0: Tor = 9, Fenix = 10 («VPN فایرفاکس»), Ghostunnel = 11, Route64 = 12 («route64» خروجی IPv6 با واسط), all manual only.</remarks>
internal enum Mode { Auto, Foreign, WireGuard, Masque, Psiphon, Outline, Direct, Hybrid, Free, Tor, Fenix, Ghostunnel, Route64 }
