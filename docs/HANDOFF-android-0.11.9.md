# Handoff: Android 0.11.9 (branch feature/android-0.11.9, from feature/exit-prefs-0.11.6 @ 54d2e05)

Rules: no merge / tag / release / publish; git identity godplayerat-debug only; commits pushed through the git-data API; release key only
from CI secrets (no keystore in git). Nothing here has been tested on a real phone.

## Base
- `feature/exit-prefs-0.11.6` @ 54d2e05 (Windows 0.11.9) + merge of `feature/android-debug-0.11.6` @ f10fc43 (Android 0.11.6a: LinkHealth
  watchdog + quick repair, connected-first, «مهلت اتصال», system repair, start waves, Psiphon dir seeding, port wait, VerifyRule, foreign 2x+200,
  Disposer, RaceSummary, engine pin 53972d0, dbgmutants/cycles CI). That branch was never merged anywhere; the merge was clean (no Android file
  had changed on the Windows side since 53972d0). `feature/android-google-fix` and `feature/android-ui-neon` are already fully contained
  (0 commits ahead of this base) — nothing to reuse.

## Inventory — Windows user-facing changes since Android last matched it (Windows 0.11.4 … 0.11.9 vs Android 0.11.6/0.11.6a)
| Windows feature (commit) | Android 0.11.9 |
|---|---|
| Two-phase race instead of first-connected-wins: phase 1 ping per family + finalists, phase 2 HTTPS delay (6685302, 0.11.4) | **ported** (RaceJudge.kt / RaceProbe.kt, Engines.race) |
| «زمان اسکن» 10/20/30 s/unlimited budget, bandwidth-aware score (256 KB), loss/jitter/tie rules, slow-net E102 grace (6113c57, b80ea70) | **ported** (ScanLevel race columns, RaceBudget, settings row «زمان اسکن») |
| App-side endpoint scan (EndpointScan/WgHandshake/ScanPlan: 50 WG handshakes, MASQUE TLS, NAT64 per-gateway endpoints, scan-cache, peer fallback) (6113c57, 98f328e) | **not ported** — aether scans by itself on Android (`--scan turbo`); a port is a crypto/handshake subsystem (X25519/BLAKE2s/ChaCha20) that cannot be verified without a phone in Iran. The scan-level engine sizes (WgPool, PsiphonWorkers, Google pool…) therefore do not apply. |
| TunGate: TUN only after the method's own end-to-end HTTPS test, next finalist on failure, 2 warm backups (6113c57, 0.11.6) | **not ported** — Android verifies after TUN and keeps the tunnel («متصل ولی داده رد نمی‌کند» + LinkHealth repair, already in 0.11.6a); keeping 2 extra engines warm costs phone RAM/CPU/battery. |
| 0.11.6 stability: connected at TUN up, red no-data, LinkHealth (RTT-scaled probe, TUN-traffic override, engine restart, fresh race, cap 3/5 min), dead-engine respawn (5b378d4, 6cbe00b, 88eff3e, a7d7805, 46990c8) | already present (0.11.6a, merged) |
| «مهلت اتصال» (ConnectWait), «ترمیم اینترنت سیستم», start waves (92a058c) | already present (0.11.6a) |
| «نوع اتصال» quick / full scan (55ee3f3 item 4) | **ported** (ScanKind, RaceBudget.full, 5 finalists, settings row «نوع اتصال») |
| Direct «راه خروج» restored: «خودکار (پیشنهادی)» default / «مستقیم (بدون سرور)» / «از راه Psiphon (با سرور)» / «از راه NAT64 (دروازهٔ عمومی)» (55ee3f3 item 1; replaces 07d1fd2 Direct=pure-only) | **ported** (Routes.DIRECT_EXIT, Plan.rahBranches) + fix: saved outline/direct exit was read from Methods.BRANCHES (no «direct» id) so «مستقیم» never persisted |
| Foreign-exit preference in Auto and Direct «خودکار» (55ee3f3) | **ported** (Plan.prefersForeign) |
| Direct/Outline family: foreign sibling replaces the Iranian one within 2x+200 (55ee3f3 item 5) | **ported** (RaceJudge.FOREIGN_FIRST_FAMILIES) |
| direct-psiphon demoted 1.5x+300 on phase-1 ping (55ee3f3 item 2) | **ported** |
| direct-psiphon phase-2 margin: wins only if score <= 0.40 x best other healthy finalist, only-healthy still wins, off for Direct + «از راه Psiphon» (e152b71, c5b201a) | **ported** |
| Hybrid sanctioned Google (Play/Firebase/Gemini/SDK) WARP only, no fallback (55ee3f3 item 3, engine) | **ported** (engine pin 53972d0 → 55ee3f3 + required Go test step). The Windows sing-box rule (ForeignExitDomains ahead of Iran-direct) has no Android counterpart: there is no sing-box; every non-Iranian IP enters the TUN and the Hybrid engine applies the rule itself. |
| E301 route cut: DropDiag Route verdict → no same-engine restarts, fresh race at 6 s, method excluded 10 min on the same network, all-cut fallback, single method untouched (54d2e05) | **ported** (DropDiag.verdictOf/verdict callback, LinkHealth.routeCut, RouteCuts, NetWatch.uplinkId). Scan-cache endpoint forget: n/a (no app scan cache). |
| In-tunnel latency over HTTPS for engine methods, 6 s first sample, watchdog does not wait (ff4c914, 4901008) | **ported** (Latency.measure tls/firstMs, Outline/Direct/Hybrid). Windows «جواب نداد» text for -1 not changed on Android (the card shows «—» for both «not measured» and «no answer»). |
| Probe byte ledger (4901008) | n/a — the app is excluded from the VPN, its probes never enter hev's TUN counters |
| Psiphon near-exit pair «psiphon-nl» (b8917b7) | **ported** (Plan.PSIPHON_NEAR_*); halved worker count n/a (Android keeps Psiphon's default 10 tries) |
| E301 domestic probe over HTTPS 443 (614c60c), DNS TCP 53 not hijacked (9971711), MTU 9000 (98f328e), DNS/routes restored before reconnect (f727f26), upload speed meter (9792c05) | n/a — sing-box / Windows-network specific; Android uses hev, binds the probe to the physical network, and the system restores routes when the TUN closes |
| Windows UI fixes (b4ab618, bdefb49), update-helper fixes (d0f3795, 913d75f, d62d1ce), thread-pool starvation (b80ea70 part), telemetry build id (dafc886) | n/a (Windows UI / .NET / Windows updater); Android has its own telemetry + updater (0.11.2a) |

## Commits (each feature with its tests; all on feature/android-0.11.9)
e89b4c9 merge android-debug 0.11.6a · 8eafe30 engine pin 55ee3f3 · 0c8f2a9 two-phase race + «زمان اسکن» + «نوع اتصال» · 2702771 exit-prefs
(Direct «راه خروج», foreign preference, family foreign-first) · 30c4cba direct-psiphon demotion + 60% margin · 53b6183 E301 route cut ·
47ad3e6 latency HTTPS · 98ed610 Play Protect (API 35, TestHook debug-only) · 02b2232 version 0.11.9 · d16fe97 hard-cap test + mutants CI job ·
f3418f2 workflow YAML fix · 7b2053a Hybrid latency HTTPS · db8fed7 Psiphon NL pair · later: test fixes / CI rounds (see git log).

## Tests
New: RaceJudgeTest (port of tools/racetest: REPROs, budget never exceeded for 10/20/30 s, unlimited, connect wait, full scan, family,
foreign 2x+200, exit-prefs, direct-psiphon demotion + 60% margin, probes through a local SOCKS + HTTP server, app wiring), RouteCutTest
(stabtest/racetest route-cut blocks, DropDiag verdict), LatencyTest, PlayProtectTest; PlanTest.psiphonNearPair. Updated (owner decision
07d1fd2 → 55ee3f3, not loosened): PlanTest/DebugFixTest Direct expectations; WiringTest lines that pinned the replaced grace-window race.
Mutants: android/ci/dbgmutants.txt (+~50 for 0.11.9), CI job «mutants» (3 shards). android/ci/apkmanifest.py (release: targetSdk 35, no
TestHook/DUMP; debug: hook present) — REPRO: fails on the android-v0.11.0 release APK. Local runner used: kotlinc 1.9.24 + JUnit 4 against
android-35 android.jar (PortTest.flagEmoji needs the gradle mockable jar, fails only locally).

## Play Protect
compileSdk/targetSdk 35 (AGP 8.6.1), Android 15 edge-to-edge opted out (values-v35) so the code-built UI keeps its layout; VPN FGS type
specialUse unchanged. Exported `TestHook` receiver + DUMP permission entry only in `src/debug`; the emulator smoke test runs the debug APK
(artifact RahVPN-Android-debug-apk-ci-only, never for users); cycles job uses the release APK. Same release signing (CI secret).
REQUEST_INSTALL_PACKAGES (in-app self-update) kept — owner to decide; it is a classic Play Protect signal for sideloaded apps.

## Not verified
No real phone. The emulator (US, no IPv6, no DPI) cannot show NAT64, Psiphon from Iran, DPI strategies, a real route cut, or how the
two-phase race times compare to the old first-connected race on a phone (phase 1 now ends 3 s after the first connect with a 9 s minimum
at the default 30 s scan budget; late methods are dropped, as on Windows).
