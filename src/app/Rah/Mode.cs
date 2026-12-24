namespace Rah;

/// <summary>حالت‌های اتصال (0.11.5: فایل جدا تا آزمون‌های بودجه و اسکن هم آن را داشته باشند).</summary>
/// <remarks>0.12.3: the 0.12.2 «کانفیگ‌های BPB» mode (9) is removed with the BPB panel; a saved 9 loads as «خودکار» (MainForm.LoadSettings clamps it).</remarks>
/// <remarks>0.12.0-free-configs: Free = «کانفیگ رایگان» (manual only; appended so saved mode indices 0–7 keep their meaning).</remarks>
internal enum Mode { Auto, Foreign, WireGuard, Masque, Psiphon, Outline, Direct, Hybrid, Free }
