# HANDOFF — Opera exit 0.12.1 (branch feature/opera-exit-0.12.1, from feature/android-0.12.0 @ ec8f885)

Goal (owner, 2026-12-22): «Opera» as a MANUAL non-Iranian exit (never in «خودکار»), exactly where «کانفیگ رایگان» is an exit:
Outline / Direct «راه خروج», WireGuard / MASQUE «اتصال WARP», Hybrid WARP part and Hybrid «بخش اتصال مستقیم». Opera always connects
INSIDE the chosen method (opera-proxy `-proxy socks5://127.0.0.1:<method SOCKS>`, `-bootstrap-dns=` so its own DoH never goes direct).
Default region EU, AS/AM selectable («منطقهٔ Opera» row). Test build 0.12.1 only: NO release, NO tags, never touch main / notifications /
README / Telegram. Git identity godplayerat-debug <godplayerat@gmail.com>. Branch base ec8f885 = android-0.12.0 head (Windows side =
combined-0.12.0 @ 0f5f22e byte-for-byte, see docs/HANDOFF-android-0.12.0.md for rules and CI structure).

Engine: Alexey71/opera-proxy v1.33.0 (MIT, fork of Snawoot/opera-proxy; tag commit cb98a6d50f39dc6af13df446d6064aa083aefcf9).
Pinned sha256: windows-amd64.exe 7ac851f4…caf4e, windows-arm64.exe 418784e5…053b, android-arm64 9ea31f1d…4e54, android-arm b1f88cab…fb40;
android x86_64 built in CI from the tag commit (GOOS=android + NDK r27). Licence MIT → compatible with GPL-3.0; texts in licenses/ and
android assets/licenses («درباره و مجوزها»), SOURCES.md updated.

## STATUS LOG (newest first)
- 2026-12-22 20:45 (worker 3): CI GREEN on c873a04 (final code commit). «RahVPN build and test» 51095031108 attempt 2 = success
  (all jobs incl. windows-arm64, windows-universal, suite-report). Attempt 1: build-test ✗ only at bpbtest «run-moderate-5-tries»
  (fake 150 ms net measured 35% loss on a loaded runner → «poor» 7 tries instead of 5; runner-load flake, same code green in
  51091172168) → rerun-failed-jobs once → green, no code change. «RahVPN Android» 51095031010 = success (build, mutants 6/6,
  cycles before/after, emulator-test incl. the libxray watchdog fix). Artifacts in /workspace/work/opera-0.12.1/ (sandbox, not in
  repo): RahVPN-0.12.1-test-Windows-x64.zip / -arm64.zip / RahVPN-0.12.1-test-Windows.zip (universal) + APKs arm64-v8a /
  armeabi-v7a / x86_64 / universal, SHA256SUMS.txt; opera-proxy pins re-checked inside them (win x64/arm64, android arm64/arm).
  docs/CHANGELOG-0.12.1.fa.md added. Not verified: a live Opera exit — CI «Opera engine» live start is informational and did not
  reach an exit this run (upstream 500 from Opera + a null-array error in the informational script); no field test from Iran yet.
  Still test build only: NO release, NO tags. LEFT = owner field test (4 paths × EU/AS/AM).
- 2026-12-22 18:54 (worker 2): «RahVPN Android» 51085627706 = build ✓, mutants 6/6 ✓, cycles before/after ✓, emulator-test ✗ only at the
  watchdog step: «killed_pid= E303=0» — the WireGuard winner ran on the BPB xray engine (libxray.so; this network's BPB cache from an
  earlier connect of the same smoke run) and smoke.sh only looked for libaether (not Opera-related; 0.12.0 behaviour). Fix: smoke.sh
  watchdog kills libaether OR libxray and counts libxray as an engine left. APKs of 7206f59 kept in /workspace/work/opera-0.12.1/
  (pins of libopera.so verified); the next Android run rebuilds them (app code unchanged).
- 2026-12-22 18:37 (worker 2): «RahVPN Android» 51085627706: build ✓ (APKs incl. libopera.so), mutants 6/6 ✓ (275 incl. the 53 Opera),
  emulator / cycles still running. Windows run 1 unit-stab ✗ only at uitest «every hint under a combo fits one line: OperaRegions/EU
  250px» → round 3: MainForm hint of the region row drops «نزدیک‌ترین و » (full text unchanged, = Android). Round 2 = 51088425526.
- 2026-12-22 18:25 (worker 2): CI round 1 on 7206f59 — «RahVPN build and test» 51085627814: unit-opera ✓ (82 mutants), unit-go / unit-cf /
  unit-free / worker-test ✓; unit-race ✗ (racetest «NAT64 bypass wiring» expected the old V6Bypass foreach — Opera added
  .SelectMany(c.Under)); build-test ✗ «Build Release» (src/app/RahVPN.csproj still <Version>0.12.0</Version>). Locally also found:
  bpbtest «hybrid-wg on BPB too» regex (w.Under?.Spawn added) and wstest «stray warpscout» (EngineNames now ends with opera-proxy).
  Round 2: Version 0.12.1, the three tests accept the Opera additions (+ operatest check / mutant for the V6 bypass of the engine
  under Opera). «RahVPN Android» 51085627706 still running (no Android change in round 2).
- 2026-12-22 18:12 (worker 2): LEFT item 1 done — tools/operatest/P.cs (≈95 checks: OperaPlan, RoutePlan, Methods/opera.region, Engines /
  MainForm / Errors / workflow wiring as text) + tools/operamutants.ps1 (82 mutants, all killed locally with dotnet 8 + pwsh 7.4 on linux-arm64);
  Android dbgmutants.txt «0.12.1-opera» block (53 mutants of OperaPlan / Plan / Engines / service / UI wiring; all killed by OperaTest
  locally; OperaTest +2 asserts for the MASQUE route key). Pushed WITHOUT [skip ci] → first CI of this branch (ids in next entry).
  Sandbox helpers recreated: /workspace/work/tools-local/{ghpush.py, ktest.sh, kmutp.py} (toolchains in /tmp/tools).
- 2026-12-22 17:40: WIP pushed [skip ci] (see commit list). Code written for both platforms; Windows app builds locally (dotnet 8,
  EnableWindowsTargeting); tuntest / cftest / freetest pass locally; Android: all unit tests incl. new OperaTest pass locally
  (only PortTest.flagEmoji fails locally — needs gradle's mockable android.jar, known). NOT yet in CI.

## Design (both platforms)
- Windows: src/app/Rah/OperaProxy.cs (OperaPlan: ids, regions, ports 10932–10948, Args, StartSec 150, ExtraSec 150, ExitOk, Chosen,
  E134 no start / E135 wrong exit / E136 opera-proxy exited). Candidate gets `Opera` + `Under` (the method under Opera) and
  `OperaBranch` (rah-outline «…-opera-via» bypass: ready = done). RunOperaAsync: Under.RunAsync first, then opera-proxy, trace through
  its SOCKS, non-IR exit. WARP: RoutePlan.Warp("opera") → ordinary wg 10813 / masque(h2) 10812 with OperaPort 10936; hybrid WARP part →
  hybrid-wg 10864 + Opera 10938 (hybrid -warp dials Opera); hybrid «مستقیم» → Opera 10940 through its own rah-outline -mode direct 10948;
  Outline/Direct → rah-outline bypass 10942/10944 under Opera 10932/10934. TunCheck = Psiphon rule (any non-IR exit), UdpOk=false.
  Race deadline + ExtraSec (and MainForm attempt cap). Methods: «Opera» option in all four lists + opera.region setting; MainForm
  «منطقهٔ Opera» row. CI rahvpn.yml: fetch + pin opera-proxy, package check, «Opera engine» step (enforced -version/flags; live start
  informational), new job unit-opera (tools/operatest + tools/operamutants.ps1), arm64 job swaps native arm64 opera-proxy,
  version 0.12.1 / artifacts RahVPN-0.12.1-test-*.
- Android: OperaProxy.kt (OperaPlan), Spec.Kind.Opera + Spec.under, Candidate.runOpera (same order), libopera.so in jniLibs,
  MainActivity «منطقهٔ Opera» row, App prefs key opera.region, Licenses + assets, apkengines.py, versionName 0.12.1 / versionCode 1111,
  apkversion HIGHEST_SHIPPED 1110, android.yml triggers on this branch. Tests: OperaTest.kt (+ added to dbgmutants RUN).

## LEFT (in order)
1. tools/operatest/P.cs + tools/operamutants.ps1 (Windows) and Android dbgmutants.txt «0.12.1-opera» block (mutants of OperaPlan /
   Plan / Engines wiring, each killed by OperaTest).
2. Push without [skip ci]; watch «RahVPN build and test» and «RahVPN Android»; fix until green (expected ~2 rounds). Engine-kill gate
   flake rule from HANDOFF-android-0.12.0 applies (re-run once).
3. Artifacts → /workspace/work/opera-0.12.1/ (Windows x64/arm64/universal zips, APKs arm64-v8a/armeabi-v7a/x86_64/universal) +
   SHA256SUMS.txt; Persian changelog (docs/CHANGELOG-0.12.1.fa.md).

Local helpers (sandbox, not in repo): /workspace/work/tools-local/{ghpush.py (Git Data API push; git over https is blocked),
patcheck.ps1 (all Windows mutant patterns still match), dbgcheck.py (Android dbgmutants patterns), ktest.sh main|test|run (Kotlin
compile + JUnit, needs /tmp/tools: JDK17 aarch64, kotlinc 1.9.24, android-35 android.jar, junit/hamcrest, pwsh, dotnet 8)}.
