# HANDOFF — Android 0.12.0 (branch feature/android-0.12.0, from feature/android-0.11.9 @ d79fbea)

Goal (owner): port Windows 0.12.0 (feature/combined-0.12.0 @ 0f5f22e, CI 50968105330 green) to Android — every feature/fix since
Windows 0.11.9 that makes sense on Android. State: **code written, compiles, local unit tests green; NOT yet run in CI; no APK built.**
Last commits are `[skip ci]`. Nothing merged / tagged / released. Git identity godplayerat-debug <godplayerat@gmail.com>.

## STATUS LOG (newest first; update at every milestone)
- 2026-12-22 (worker 3): pushed ea4ffcd (the fixes below). «RahVPN Android» 51003200292 = ALL GREEN (build, mutants 6/6, emulator-test,
  cycles before/after). APKs (release artifact RahVPN-Android-apk) → /workspace/work/rel/android/ + SHA256SUMS.txt (Android app code
  identical to b0d67a0; ea4ffcd only changed WiringTest + dbgmutants.txt on the Android side).
  «RahVPN build and test» 51003200084 (attempt 1): unit-go / unit-race / unit-stab / unit-free / unit-cf / worker-test ✓; build-test ✗ only at
  the live «Engine-kill timing gate»: routes gone 0.26 s ✓ but connected again after 57.89 s (limit 5 s). Windows code here = 0f5f22e
  exactly; 0f5f22e = 792ccb0 + tools/freetest only, and 792ccb0's run 50966857120 measured 1.45 s (0f5f22e's own green run skipped the
  gate: «no connection on this runner»). → treated as runner-network flake; failed jobs re-run once (attempt 2). If it fails again the
  same way: stop and report (Windows recovery timing is Windows 0.12.0 code, out of this branch's scope).
- 2026-12-22 (worker 3): first CI on b0d67a0 — «RahVPN Android» 50997781410: build ✓, mutants shards 0/1/2/5 ✗ (shards 3/4 ✓):
  4 OLD mutants whose patterns no longer matched the 0.12.0 code (pure-foreign: Spec.foreign got `Kind.Xray -> true`; pure-gets-nat64:
  n64 guard got `&& !spec.freeBranch`; rah-ignores-wave: runRah now has the scan-quiet wait after the wave sleep; service-manual-keeps-history:
  manual connect now also resets recBudget) → patterns re-pointed with the SAME mutation (drop the guard / the wave sleep / reconnects.clear()),
  all killed by WiringTest. 1 survivor service-verify-then-on: WiringTest.stabilityPortWired looked 900 chars before RAH_TUN_UP and now also saw
  recoverEngine's «موتور دوباره اجرا شد» State.S.On → test tightened to look only inside afterTunUp (mutant now killed).
  Windows workflow «RahVPN build and test» 50997781422 ✗ (unit-go TestHybridCloudflareWiring / TestHybridCloudflareModesWiring, then
  build-test «Build rah-outline» + Package): it runs on every feature/** branch and was green on android-0.11.9 (50475007130), so it is not
  scoped out. Cause: src/outline was taken from 0f5f22e but src/app (Windows) was still 0.11.9 — the 0.12.0 Go tests read
  ../app/Rah/Engines.cs and require its per-network -cf-cache. Fix: the whole Windows side of this branch (src/app, tools,
  .github/workflows/rahvpn.yml, engines/README.md) = feature/combined-0.12.0 @ 0f5f22e byte-for-byte (that tree was green in
  50968105330); feature/combined-0.12.0 itself untouched. README.md and docs left as on this branch.
- 2026-12-22: pushed tests + CI fixes WITHOUT [skip ci] → first CI run of «RahVPN Android» on this branch (see next entry for its id/result).
- 2026-12-22 (worker 2): LEFT item 1 done locally — new test classes BpbWarpTest (10), WarpscoutTest (6), ScanGateTest (6),
  EngineRecoveryTest (8, incl. LinkHealth sentAt), ConnTimeTest (5), LicensesTest (3), RaceScansTest (3); FreeConfigTest: valid REALITY
  pbk in test data (xray 25.5.16 rejected «abcDEF123» → CI «xray run -test» would have failed) + «never in Auto even with every exit on
  free». All (+ FreeConfigTest) added to android/ci/dbgmutants.sh RUN; +106 mutants in dbgmutants.txt (0.12.0 block incl. 12 «کانفیگ رایگان»; all 106 killed locally, 222 in total); mutants job
  6 shards. Workflow fix: «Build release APK» step had two `env:` keys (invalid YAML for Actions) → merged. Generated BPB + free xray
  configs pass the real `xray run -test` (v25.5.16) locally. Pinned xray / warpscout sha256 re-checked against the release assets.
  Local runner: /workspace/work/tools/ktest.sh (base build) + /workspace/work/tools/kmut.sh (fast mutants: recompiles only the mutated
  file, + the tests when a `const val` changes). Tools in /tmp/tools: aarch64 JDK 17 (sandbox is arm64!), kotlinc 1.9.24, android-35
  android.jar, junit 4.13.2 + hamcrest 1.3, xray linux-arm64 25.5.16. Push = /workspace/work/tools/ghpush.py (Git Data API).

## Owner rules (must hold)
- Chip/mode «کانفیگ رایگان»: manual only, never in Auto/Foreign, never titled «مستقیم». Source 0xRadikal/Free-v2ray-Configs Countries/
  (MIT, attribution), raw GitHub + jsDelivr cdn/fastly/gcore, disk cache, ≥9 s fetch with no cache + 25 s background refill, staged pick
  (handshake → real request through xray + exit-country → 256 KB), best + 3 warm backups, country selection.
- «کانفیگ رایگان» also as manual exit: WireGuard/MASQUE «اتصال WARP» (aether --masque --h2 --upstream socks5 via free xray), Hybrid WARP part
  and «بخش مستقیم», Outline/Direct «راه خروج» (xray dials every server through rah-outline). Never in Auto.
- «مسیر کلادفلر» row must NOT exist. Hybrid / serverless Direct keep the built-in Cloudflare route (-cf-cache).
- TUN check for free xray = Psiphon rule (any non-IR exit), 60 s window (fixes false E203 with warm backups).
- BPB-Warp-Scanner endpoint scan (GPL-3.0 port), warpscout MASQUE scan, scan window 65 %, max 2 fresh scans at once, engine recovery.
- DO NOT change Psiphon behaviour.
- Licence texts for every bundled binary in assets/licenses + About/licences entry.
- Xray: pinned official XTLS v25.5.16 (android-arm64-v8a, android-amd64; armv7 built from tag commit 800b8b5 with GOOS=android + NDK);
  warpscout: pinned android_arm64 release, armv7/x86_64 built from 2ffee8f with GOOS=android + NDK (seccomp SIGSYS lesson).
- New branch only; never touch main/dev; no tag/release. versionName 0.12.0, versionCode 1110. Every behaviour change has a unit test that
  fails without it; keep PlayProtectTest / apkmanifest / emulator tests green. Persian UI strings = Windows. Poll CI ≥ 5 min apart; same
  failure twice with no new idea → stop and report. When green: download APKs (arm64-v8a, armeabi-v7a, x86_64, universal) to
  /workspace/work/rel/android/, report sizes + sha256 + Persian changelog.

## Ported (code in android/app/src/main/java/com/rahvpn/app)
| Windows | Android file | Wired? |
|---|---|---|
| FreeConfig.cs / FreeConfigScan.cs (parse, configs, budget, history, staged pick, mirrors, cache) | FreeConfig.kt, FreeConfigScan.kt | yes: Mode.Free (appended, index 9), Spec.Kind.Xray, Candidate.runFree / FreeIo |
| free-route exits (warp-via-free 10824/xray 10892, hybrid-warp-via-free 10864/10894, hybrid-up-free 10874, outline-free 10848/10876, direct-free 10858/10878) | Plan.kt (Routes options id "free", Plan.FREE_* ports, rahBranches, warpMode, hybrid), Engines.kt (freeUp, prepareFree, freeBranch) | yes |
| UI: chip «کانفیگ رایگان» (3rd row, wide), «کشور کانفیگ» row (prefs key free.country), FREE_NOTE | MainActivity.kt, NeonUi.kt (Glyph.Free), App.kt | yes |
| Errors E130–E133 | Errors.kt | yes |
| TunCheck.PathFor free → Psiphon rule | Plan.kt VerifyRule.windowMs; Spec.foreign (Xray=true) | yes |
| BpbWarp.cs / BpbWarpScan.cs (+ X25519 key, registration, net test 3/5/7, xray scan, engine config, cache per network, NAT64) | BpbWarp.kt (BpbWarp, BpbPlan, X25519), BpbWarpScan.kt | yes via RaceScans + Candidate.prepareScans (wg / hybrid-wg → xray engine; wg-nat64-cc) |
| Warpscout.cs / WarpscoutScan.cs | Warpscout.kt | yes (masque, masque-nat64-cc, hybrid-masque, warp-psiphon, mim → --peer/--mim-outer + --masque-sni) |
| ScanGate / ScanBoard / FallbackClock / ScanWindow | ScanGate.kt, RaceScans.kt | gate+board+window wired; FallbackClock ported but unused (Android has no delayed MASQUE→WG NAT64 fallback) |
| Peer fallback (DropPeerIfDue, ScanLevel.PeerFallbackSec 3/5/8/12) | Engines.kt dropPeerIfDue, RaceJudge.kt ScanLevel.peerFallbackSec | plain candidates only (not hybrid warps) |
| Outline/Direct wait for scans (QuietAsync ≤ 8 s) | Engines.kt runRah | yes |
| EngineRecovery.cs + RecoveryBudget | EngineRecovery.kt; RahVpnService.recoverEngine / bringTunUp / bringTunDown | yes (engine death + LinkHealth RestartEngine; failure → fresh race) |
| conn-time: ConnectWait AutoMin10 default, 10/15 s, ScanKind default full, PickNotBefore/HoldBeforePick, phase-1 floor, «پیش‌فرض:» labels | Plan.kt ConnectWait, RaceJudge.kt (RaceBudget, ScanKind, SettingLabel), Engines.kt race hold, MainActivity menus | yes |
| PingNotMeasured | RaceJudge.kt, Engines.kt | yes |
| LinkHealth sentAt (fast stall) | LinkHealth.kt, RahVpnService | yes |
| Cloudflare route cache: Hybrid + direct-pure get -cf-cache id/<name>/cf-<net>.txt | Engines.kt (NetWatch.cacheId in Diag.kt = stable per-network id) | yes |
| src/outline (Go) | checked out from 0f5f22e into this branch; CI pin moved to 0f5f22e + diff check | yes |
| Licences | assets/licenses/* (19 files + SOURCES.md), Licenses.kt, «درباره و مجوزها» dialog | yes |
| CI (.github/workflows/android.yml) | push trigger for this branch, xray/warpscout fetch+build, xray run -test on RAH_XRAY_CFGOUT configs, ci/apkengines.py, enginepin.sh 0.12.0 checks, version 0.12.0 / 1110, apkversion HIGHEST_SHIPPED 1109 | written, never run |

## Not applicable on Android (and why)
OwnLeftovers (multi-folder Windows installs; Android killStale already kills every process of our uid), NAT64 /128 TUN exclusion (the app
and its engines are addDisallowedApplication → never in the TUN), proxy-conflict / sing-box / WinINET / UI-layout items, TunGate e203
window (Android has no pre-TUN gate; it uses VerifyRule + LinkHealth).

## Tests
Local runner: /workspace/work/tools/ktest.sh (JDK17 + kotlinc 1.9.24 + android-35 android.jar in /tmp/tools — re-download if /tmp is gone).
Green locally: all old tests (only PortTest.flagEmoji fails locally, as documented before — needs gradle mockable jar) + new **FreeConfigTest**
(10 tests). Updated for owner decisions: PlanTest (Mode list + Free), DebugFixTest (5 exit options, ConnectWait options), RaceJudgeTest
(ScanKind default full, phase-1 with groups), WiringTest (recoverEngine, free branch NAT64), dbgmutants.txt (2 service patterns re-pointed).

## LEFT (next steps, in order)
1. DONE 2026-12-22 (see STATUS LOG). Was: write the remaining unit tests (each must fail without its change): BpbWarpTest (constants, generate/NAT64 embed, network 3/5/7,
   parseReg, X25519 RFC 7748 vectors, scan/engine configs → RAH_XRAY_CFGOUT, fit/early/partial, cache, BpbPlan; runtime with fake
   registration/net servers + probePortFor), WarpscoutTest (key/engineArgs/scanArgs/parseScan/parseFindSni/stream events/cache/scan with
   fake WarpscoutScan.run), ScanGateTest (cap 2, priority per mode, afterPrimary, safety valve, cancel, quiet, board, window),
   EngineRecoveryTest (TUN down first, cap, quiet wait, tries, EngineDown/TunDown, restartArgs, firstTrue), conn-time + ping tests,
   LinkHealth sentAt test, LicensesTest (every Licenses.FILES exists, ENGINES covers all jniLibs), wiring for RaceScans/prepareScans.
   Add new test classes to RUN in android/ci/dbgmutants.sh and add mutants for the new features.
2. Push without [skip ci], watch the android workflow (build, mutants×3, emulator smoke, cycles). Likely first failures: xray armv7 /
   warpscout source builds (go version, cgo), apkengines.py, smoke.sh chip/mode indices (Free = 9, new third chip row), release APK size.
3. Field items not verifiable in CI: real BPB/warpscout scans and free configs from Iran; recovery TUN down/up on a real phone.
4. When green: artifacts → /workspace/work/rel/android/, report per the brief.
