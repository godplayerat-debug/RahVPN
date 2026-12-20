# Android — Google Play Protect warning reduction (0.11.10, branch feature/android-playprotect)

Sideloaded APK, no Play Console / Android developer identity verification (owner's decision). Guidance followed:
https://developers.google.com/android/play-protect/warning-dev-guidance

## Changes
| Area | Before (0.11.9) | Now (0.11.10) | Test |
|---|---|---|---|
| targetSdk / compileSdk | 35 / 35 (AGP 8.6.1, Gradle 8.9) | 36 / 36 (AGP 8.10.1, Gradle 8.11.1) — Google's rule for new apps/updates since 2026-08-31 | PlayProtectTest.api36, apkmanifest.py (APK) |
| Edge-to-edge | opted out (values-v35 `windowOptOutEdgeToEdgeEnforcement`; ignored by Android 16 for targetSdk 36) | `EdgeToEdge.apply(root)` pads each screen by bars ∪ cutout (+ keyboard) on Android 15+ | EdgeToEdgeTest, PlayProtectTest.api36, CI job `insets` (API 36 + 30 emulators, RAH_INSETS clear=true) |
| Predictive back (targetSdk 36) | no legacy back handling | unchanged; guard | PlayProtectTest.noLegacyBackHandling |
| APK signatures | v2 only (AGP drops v1 for minSdk ≥ 24, v3 off) | v1 + v2 + v3, same release key, one signer (AGP 8.10 still drops v1 for minSdk ≥ 24 → CI re-signs the release APKs with apksigner, same keystore) | PlayProtectTest.allSignatureSchemes, CI «Verify APK» `sigs` (apksigner) |
| specialUse FGS subtype | `vpn` | sentence explaining the user-started VpnService + notification + Disconnect | PlayProtectTest.vpnServiceDeclaration, apkmanifest.py |
| Cleartext | `usesCleartextTraffic="true"` app-wide | network security config: no cleartext (the `www.cloudflare.com` trace exemption was dropped with the VALIDATED fix, its EPERM bind is gone) | PlayProtectTest.cleartextOnlyForTrace, apkmanifest.py, smoke/insets «CLEARTEXT» checks |
| `<queries>` com.android.shell | release manifest | debug manifest only (split-tunnel emulator test) | PlayProtectTest.shellVisibilityDebugOnly, apkmanifest.py |
| Engine pid | private field reflection (non-SDK interface) | public `Process.toString()` («Process[pid=…»), reflection only as fallback | PlayProtectTest.pidWithoutReflection |
| Data sent to the stats worker | no disclosure, no switch | Settings «ارسال خودکار آمار و گزارش خطا» (default on) + disclosure text; off = no heartbeat, error report or telemetry | DataShareTest |
| In-app updater (owner, 2026-12-19) | banner «— به‌روزرسانی» → dialog «به‌روزرسانی» (behaviour already tap-only) | only a «دانلود» button (banner + dialog). The hourly check reads only the GitHub release list; nothing downloads before the tap; the APK is the one for Build.SUPPORTED_ABIS (arm64-v8a / armeabi-v7a / …, then universal); sha256 + package + versionCode + signer checked; installed only through a PackageInstaller session with USER_ACTION_REQUIRED, the system's confirm screen asks the user (no INSTALL_PACKAGES, no silent install) | PlayProtectTest.updaterOnlyOnTap (+11 `upd-*` mutants), UpdatePlanTest.pickByAbi (+ updmutants universal-first / no-universal / any-apk) |
| Audit guard | — | no DexClassLoader/PathClassLoader/InMemoryDexClassLoader/DexFile/setExecutable/chmod/System.load; engines only `$lib/lib*.so` (nativeLibraryDir, extractNativeLibs); no minify/obfuscation | PlayProtectTest.noDynamicCodeNativeOnlyFromLibDir |

Mutants: android/ci/ppmutants.txt (47 = 36 + 11 updater; run by android/ci/ppmutants.sh in the `mutants` job, shard 0).
versionName 0.11.10, versionCode 1110 (> 1109 = android-v0.11.9). Package com.rahvpn.app. Release certificate SHA-256 unchanged:
406b9b7c99c7e8a424839d535499b2c79b540b06f401018a2beccf69b5b08fc0.

## Kept on purpose (owner decides)
- REQUEST_INSTALL_PACKAGES + in-app updater (owner decision 2026-12-19: keep it, download only when the user taps «دانلود»; PackageInstaller;
  sha256 + package + versionCode + signer checked before install; the system asks the user). Self-installers are a common PUA signal for sideloaded apps. Removing it = a likely smaller risk score,
  but users must update by hand from GitHub/Telegram.
- Telemetry default ON (as before) with disclosure + switch. Default OFF would be stronger for privacy, fewer stats.
- Engines are bundled native executables (aether, psiphon, rah-outline, ciadpi) started from nativeLibraryDir: needed for the app.

## Not done here
- No upload to VirusTotal or Google (appeal is a draft only). Not tagged/released.
- 16 KB page-size alignment of the bundled engines was not changed (separate topic).

## BIG BUG fix: fast disconnect/reconnect killed the phone's internet (same branch, after 252bf48)
Field: toggling Disconnect/Connect quickly left the phone without internet until RahVPN was force-closed (sometimes airplane mode).
Root cause: `ACTION_STOP` called `stopSelf()`, which also destroys the service when a new Connect is already queued; the next start ran
in a **new service instance** while the old instance's connect thread kept going. Generation, TUN fd, hev and the active engine were
per-instance fields, so a stop from the new instance never closed the old instance's TUN, and `killStale` killed its engine → a TUN
without an engine swallowed all traffic. A tap on Disconnect before the service had taken the Connect (State still Off) was also dropped.

| Change | Test |
|---|---|
| `TunGate` (TunSession.kt, one per process in `RahVpnService.gate`): shared generation, one TUN + hev/split-proxy pump + one engine; a stale generation never opens a TUN or adopts an engine; a new TUN closes the old; hev failing closes the TUN; stop/new connect close the TUN fd and hand the engine back to be killed (`stopGracefully` + `killStale` in the Disposer) | TunSessionTest (gate tests, `rapidToggleLeavesNoTunAndNoEngine`) |
| Serialized start/stop: every connect/repair runs in `gate.exclusive(my)`; a new connect waits until the old worker (race/verify/watchdog/teardown) has fully left, then drains the Disposer and kills stale engines before its race | `newConnectWaitsForOldTeardown`, `supersededConnectNeverRuns` |
| `stopSelfResult(startId)` (a queued Connect keeps the service); `onDestroy` cancels any TUN, engine or running connect; `RahVpnService.starting` so Disconnect right after Connect is sent and a fast second tap is a stop, never a second connect | `serviceUsesOneProcessWideGate` |
| Engine-down rule `EngineDown.recover`: engine died, stalled (no data / LinkHealth restart) or the first in-tunnel check failed → TUN removed at once (normal internet), wait for the uplink, backoff 1/2/4 s (cap 8), restart engine outside the tunnel, data through its SOCKS, only then rebuild TUN and check data through it; failed → TUN removed again. Cap 3 recoveries per 5 min (`RecoveryBudget`, shared, cleared on a user connect); then fresh race (auto-reconnect budget) or clean stop. The engine is never restarted under a live TUN | `engineDown*`, `noTunWithoutWorkingEngine`, `tunWithoutDataIsRemovedAgain`, `recoveryCapThreePerFiveMinutes`, `cancelStopsRecoveryWithoutTun`, `networkDownUsesNoBudget`, `serviceEngineDownRule` |
| «متصل» only after the in-tunnel data check (was «connected-first» at TUN up; owner decision for this fix). TUN up shows «در حال اتصال • بررسی عبور داده…» | `serviceEngineDownRule`, WiringTest.stabilityPortWired (updated) |
| Emulator: `android/ci/toggle.sh` (CI job `toggle`, API 30): ~20 fast toggles (incl. double taps, gaps 0.1–20 s), then no tun interface, no engine process, `RAH_STATE tuns=0 pump=false` (debug TestHook `TEST_STATE`), shell internet works; one connect → exactly one tun, `tuns=1`, data; disconnect → clean. `before` leg = 252bf48 debug APK, informational | job `toggle (after)` must pass |

Mutants: android/ci/dbgmutants.txt section «0.11.11 BIG BUG» (28: 18 TunSession, 9 service, 1 UI; TunSessionTest added to dbgmutants.sh).
Removed mutants that encoded the old behaviour: service-no-restart, service-verify-then-on, service-nodata-fails, service-dead-engine-teardown.
versionName/versionCode not changed (still 0.11.10 / 1110).

### Fast recovery (owner, 2026-12-20)
- Engine exit seen at once: every engine `Proc` has an exit-watch thread (`waitFor`) → `Proc.onExit` → `RahVpnService.fastDrop` closes the TUN fd
  on that thread (log `RAH_TUN_DOWN fast=1 ms=<exit→closed>`) and wakes the watchdog (was: noticed at the next 4 s watchdog poll).
- First recovery without backoff (then 1, 2, 4 s, cap 8); cap 3 per 5 min and the safety rule unchanged.
- First restart reuses the last good endpoint (`EngineArgs.reuseLast`: aether `--quick-reconnect` instead of `--no-quick-reconnect`).
- Tight checks: engine SOCKS probe 2 s timeout every 200 ms (was 5 s / 1 s); in-tunnel check after recovery 2.5 s timeout every 150 ms (was 8 s / 1.5 s).
- `RAH_RECOVERED ms=`, `RAH_STOP_DONE ms=` timing logs.
- Emulator gate (toggle.sh phase 3, WireGuard, 3× kill -9 of the engine): kill→TUN closed ≤ 1500 ms every round; kill→data through the rebuilt
  TUN ≤ 5000 ms (median, every round must recover). Baseline leg prints the same numbers for 252bf48.
- Tests: TunSessionTest.firstRecoveryImmediateAndReusesLastEndpoint, fastRecoveryWired; 10 `fast-*` mutants in dbgmutants.txt.
- Emulator evidence (run 50584167199, toggle job): 252bf48 left `tun0` + 1 orphan engine after the toggle/stop-vs-reconnect phases; the fix left none.

## «Connected, no internet» while RahVPN carries data (VPN network never VALIDATED) — same branch, after e745936
Field (owner): with RahVPN connected and data flowing, Android, Google apps and the Wi-Fi icon said «no internet» («!», not validated).
Root cause (CI logcat of e745936, API 30 and 36): right after RAH_TUN_UP, ConnectivityService logged
`NetworkMonitorManager: Error in notifyNetworkConnected … TransactionTooLargeException: data parcel size 321228 bytes` (API 36;
1.3 MB on API 30). «Iranian sites direct» put every Iranian range into the VPN LinkProperties (~2.3k excludeRoute «throw» routes on
Android 13+, ~8k complement routes before), too big for the binder call that starts NetworkMonitor on the VPN network → the VPN network
never got VALIDATED → the default network looked offline to the system. Side clue: `vpn-network trace … Binding socket to network … EPERM`
was the app's own check trying to bind to its own VPN, from which the app is always excluded (harmless, removed). `resolv: Validation
failed` was opportunistic DoT to 1.1.1.1 (does not block VALIDATED). setUnderlyingNetworks was already set (underlying{[100]}).

| Change | Test |
|---|---|
| `RoutePlan.plan`: at most `MAX_ROUTES` = 300 route entries (≈45 KB). Private ranges always direct; Iranian blocks kept largest-first within the budget (real geoip list: ~88% of Iranian addresses direct on Android 13+, ~63% before); the rest of Iran goes through the tunnel. Nothing outside the given ranges is ever excluded. `RAH_ROUTES` log line | VpnValidatedTest (budget both APIs, private always direct, largest first, never excludes foreign, wiring) |
| No bind to the VPN network in `verifyTunnel` (EPERM); the SOCKS trace through hev's upstream is the check | VpnValidatedTest.noBindToOwnVpnNetwork |
| Emulator: `android/ci/validated.sh`, CI job `validated` (API 36 + 30 after; API 36 «before» = e745936 debug APK, expect=fail): VPN network VALIDATED + INTERNET in `dumpsys connectivity`, generate_204 → 204 through tun0, no NetworkMonitor TransactionTooLargeException, no EPERM bind | job `validated` |

Mutants: 9 `val-*` lines in android/ci/ppmutants.txt (VpnValidatedTest added to ppmutants.sh). versionName/versionCode unchanged (0.11.10 / 1110).
Cleartext: with the EPERM bind removed the app opens no http:// URL, so the `www.cloudflare.com` cleartext exemption was removed too
(network security config = no cleartext; PlayProtectTest.cleartextOnlyForTrace: used == allowed == none; mutant nsc-extra-host).
