# RahVPN 0.10.7 «پایدار» (Windows) — ساخت آزمایشی

## برای کاربران (فارسی)

نسخهٔ ۰٫۱۰٫۷ همان رفتار ۰٫۱۰٫۶ را دارد که بیشتر شما گفتید پایدارتر است: همان روش‌های اتصال، همان مسابقهٔ «اولین روشی که وصل شد»، و نگهبانی که با یک مکث کوتاه تونل را خراب نمی‌کند. فقط چند اصلاح کوچک و کم‌خطر از نسخه‌های بعدی به آن اضافه شده است:

- **پنجرهٔ خطای تکراری حذف شد.** اگر بررسی نسخه یا نگهبان به خطای غیرمنتظره‌ای بخورد، فقط در لاگ نوشته می‌شود و دیگر هر چند ثانیه پنجرهٔ خطا باز نمی‌شود.
- **«لغو» و بعد بلافاصله «اتصال» درست کار می‌کند.** اگر وسط اتصال «لغو» بزنید و فوراً دوباره «اتصال» را بزنید، یا وسط قطع شدن روی دکمه بزنید، کلیک گم نمی‌شود: بعد از پایان پاک‌سازی، اتصال شروع می‌شود.
- **پیام اشتباه «VPN/پروکسی دیگر را ببندید» (E203) کمتر می‌آید.** IP واقعی شما فقط بعد از پاک شدن باقی‌ماندهٔ خود RahVPN (مثلاً بعد از بسته شدن ناگهانی برنامه) سنجیده می‌شود.
- **اینترنت بعد از قطع زودتر برمی‌گردد.** اگر sing-box به‌موقع بسته نشد و برنامه مجبور شد آن را ببندد، مسیرها و DNS سیستم پاک می‌شوند و پیش از اتصال دوباره تا ۱۰ ثانیه صبر می‌شود تا DNS ویندوز جواب بدهد (خطای DNS_PROBE_FINISHED_NO_INTERNET در مرورگر کمتر پیش می‌آید).
- **برنامه سبک‌تر می‌ماند.** هندل پردازش‌ها بعد از هر اتصال آزاد می‌شود و ابزارهای پاک‌سازی شبکه که گیر کرده‌اند بسته می‌شوند.
- **نسخهٔ دقیق در عنوان پنجره و لاگ.** مثلاً «0.10.7+1a2b3c4»، تا وقتی گزارش خطا می‌فرستید معلوم باشد با کدام ساخت کار کرده‌اید.
- **بی‌خبر به نسخهٔ آزمایشی نمی‌روید.** این نسخه خودش را به‌روز نمی‌کند. نوار «نسخهٔ جدید» فقط نسخهٔ جدیدتر همین خط پایدار (۰٫۱۰٫x) را نشان می‌دهد. وجود نسخه‌های آزمایشی (۰٫۱۱ به بعد) فقط یک بار در لاگ نوشته می‌شود.

## Technical notes (English)

Base: tag `windows-v0.10.6` (f2e6949b26). Branch: `feature/0.10.7-stable`. Test build only.
Scope rule: 0.10.6 behaviour plus small, self-contained backports. Nothing from the 0.11+/0.12 race/recovery subsystem was brought in (LinkHealth, EngineRecovery, RaceJudge, ScanGate, TunGate, PoolTune, TunTeardown). `tools/stabletest` checks that these stay out.

### Backports
| # | Upstream | What 0.10.7 does | Files |
|---|---|---|---|
| 1 | 0ac2d143d | `Proc.Dispose` cancels the async stdout/stderr readers and disposes the `Process`. `NetFix.Run` drains stderr and kills a powershell/netsh helper that runs past its timeout. | Engines.cs |
| 2 | 9c38605f8 | `Guard()` wraps the `watch`, `remoteTimer` and `beatTimer` ticks and `Shown`, and `clock.Tick` is wrapped in a try/catch. Exceptions are logged as E901 and no longer reach the `Application.ThreadException` MessageBox. | MainForm.cs |
| 3 | f4c5945d9 | `FlowPolicy.Toggle` queues a connect when the user clicks on a flow whose cancel was requested, or while disconnecting. `VersionCmp` converts Persian/Arabic digits, caps huge numbers and never throws, and `Remote.Cmp` delegates to it. `MainForm.Version` is read from `AssemblyInformationalVersion` (csproj `<Version>`). | Policy.cs (new), MainForm.cs, Remote.cs |
| 4 | 3fa4c41cc (idea only) | `ConnectAsync` measures the "real IP before tunnel" through `OwnLeftovers.MeasureAfterCleanup`. If RahVPN leftovers exist (engines, TUN, routes), it runs `KillStrays` + `EnsureClean` first and measures afterwards. The full-path `process_path_regex` change and the other-folder orphan logic were not brought in. | Engines.cs, Policy.cs |
| 5 | f727f260b (adapted) | `Proc.StopGracefully` now reports whether sing-box exited on Ctrl+C or was killed. The **0.10.6 wait of 8 s is kept** (`StopPolicy.SingBoxStopWaitMs = 8000`; upstream had 3 s). `Tunnel.Dispose` logs a forced kill and never skips the routes/NRPT/DNS-cache cleanup after one (`StopPolicy.NeedsCleanup`). 0.10.6 already ran that cleanup on every disconnect. The new part is the gate: after a forced stop, the next race (manual connect, server "reconnect" command, retry) waits up to 10 s for `NetFix.Ready` (system DNS + a direct target). 0.10.6 has no auto-reconnect, so the gate is placed in `ConnectLoop`. | Engines.cs, MainForm.cs, Policy.cs |

### Not applied
- **6, Process.Exited → BeginInvoke:** not applicable. 0.10.6 has no `Process.Exited` handler and never sets `EnableRaisingEvents`. Engine and sing-box death is polled by the watchdog on the UI thread, and the NetWatch callback already uses `BeginInvoke`. `tools/stabletest` fails if an `.Exited +=` handler is added.
- **7, telemetry (dafc88616):** skipped. It is 1,159 diff lines across 14 files (Telemetry.cs, TelemetryClient.cs, Engines, MainForm, Program, Remote, Errors, workflow, teltest) and is not self-contained. The existing v1 heartbeat and error reporting are unchanged.

### Update channel
0.10.6 and 0.10.7 have **no in-app updater**. The 0.11.6 `UpdateClient`/`UpdatePlan` was not brought in. The only update UI is the "new version — download" banner, fed by `latestVersion` in configs.json and the my-configs latest release. In 0.10.7, `UpdatePolicy.For(latest, current)` shows the banner only for a newer **0.10.x** version. A newer version on another line (0.11/0.12/0.13, including `windows-v…` tags and Persian digits) is logged once and gets no banner. `minSupportedVersion`/`deprecatedVersions` handling is unchanged and stays under the owner's control.

### Version / CI
- `src/app/RahVPN.csproj` `<Version>0.10.7</Version>`. CI builds with `-p:SourceRevisionId=${{ github.sha }}`, so `InformationalVersion` is `0.10.7+<sha>`. `MainForm.Build` is `0.10.7+<7 chars>`. It is shown in the window title and logged at startup ("نسخهٔ برنامه: …") and at every connect.
- Workflow: runs on push to `feature/0.10.7-stable` (and `dev` as before). The built-version check is `0.10.7+*`. New step: "Stable-line unit tests (tools/stabletest)". The x64 smoke test also checks that the window title contains `0.10.7+<short sha>`. Artifacts are named `RahVPN-0.10.7-test-Windows-x64`, `RahVPN-0.10.7-test-Windows-arm64` and `RahVPN-0.10.7-test-Windows` (universal).

### Tests
`tools/stabletest` (net8, compiles `src/app/Rah/Policy.cs`) runs unit tests for FlowPolicy, VersionCmp, UpdatePolicy, OwnLeftovers and StopPolicy (ready gate: early return, cap, exceptions, cancel). It also runs wiring checks on Engines.cs, MainForm.cs, Remote.cs and the csproj, including REPROs of the 0.10.6 behaviour (for example, the old `Remote.Cmp` throwing on Persian digits). The existing 0.10.6 CI checks (sing-box config check, IR rule-sets, smoke, notifications UI test, GUI test, arm64, universal zip) are unchanged.
