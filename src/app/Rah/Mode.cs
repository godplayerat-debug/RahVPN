namespace Rah;

/// <summary>حالت‌های اتصال (0.11.5: فایل جدا تا آزمون‌های بودجه و اسکن هم آن را داشته باشند).</summary>
/// <remarks>0.12.2-pro-panels: Bpb = «کانفیگ‌های BPB» (manual only, only with «گزینه‌های حرفه‌ای»; appended so 0–8 keep their meaning).</remarks>
/// <remarks>0.12.0-free-configs: Free = «کانفیگ رایگان» (manual only; appended so saved mode indices 0–7 keep their meaning).</remarks>
internal enum Mode { Auto, Foreign, WireGuard, Masque, Psiphon, Outline, Direct, Hybrid, Free, Bpb }
