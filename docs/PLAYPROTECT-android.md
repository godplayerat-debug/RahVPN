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
| Cleartext | `usesCleartextTraffic="true"` app-wide | network security config: cleartext only for `www.cloudflare.com` (tunnel trace) | PlayProtectTest.cleartextOnlyForTrace, apkmanifest.py, smoke/insets «CLEARTEXT» checks |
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
