# HANDOFF — Android scanners on the Windows 0.12.0 Iran-tuned methods (branch feature/android-scanners)

Branch `feature/android-scanners` from `b57b568` (head of feature/android-playprotect). Not merged, not tagged, not released.
Goal (user request 2026-12-21): the Android app uses the same proven scanners as Windows feature/bpb-scan (docs there:
HANDOFF-bpb-scan.md). Android had no scanner of its own: aether scanned by itself (`--scan turbo`) for WARP WireGuard / MASQUE /
WG-over-NAT64; Hybrid's Google edge scan is in rah-outline (src/outline, shared Go code, Android pins a desktop commit).

## Status (WIP commit, 2026-12-21 ~08:55 Tehran)
1. **WARP WireGuard → BPB-Warp-Scanner** — code + tests DONE locally, CI not yet run:
   - `Bpb.kt` (pure port of Windows BpbWarp.cs/BpbPlan: BPB constants, Iran noise rand 50-100 B / 1-5 ms ×5, endpoint generation,
     3/5/7 network rule, registration body/parse, Xray scan + engine configs (leastPing over best 3, DNS 1.1.1.1), score/rank,
     X25519 + Base64 for the WARP key (API 24), ScanNet per-network key, fallback 3/5/8/12 s by «زمان اسکن», gool-classic --wiw-outer).
   - `BpbScan.kt` (runtime, no Android classes: new registration ∥ network test, one xray, real-delay HEAD generate_204 on BPB's
     100/200 ms schedule, cache per network 7 days in filesDir/bpb-warp, last-registration fallback; NAT64 variant runNat64 written, not wired).
   - `Engines.kt`: race → `startScans` (BPB scan for `wg` / `hybrid-wg`, cached = instant); WireGuard candidates `prepareBpb` (wait ≤ BpbPlan.waitMs)
     then run `libxray.so run -c id/<name>/xray-bpb.json`; not connected by fallbackSec or xray exits → `dropPeerIfDue` back to aether's own
     scan + cache forgotten; Hybrid WARP engines prepare in their own thread; gool-classic gets the cached BPB best as `--wiw-outer`.
   - `Diag.kt` NetWatch.scanNetKey (Wi-Fi/cable = interface + default gateway, mobile = MCC+MNC; no permission).
   - `RahVpnService.kt`: route cut (E301) and «no data after recovery» forget the winner's BPB cache.
   - CI (.github/workflows/android.yml): build xray from bia-pain-bache/Xray-core v25.5.16 (commit e31dfe0, = BPB's xray) with GOOS=android +
     NDK r27 for arm64-v8a / armeabi-v7a / x86_64 → jniLibs/<abi>/libxray.so; host xray `run -test` on the configs BpbTest writes
     (RAH_BPB_CFGOUT); APK must carry libxray.so + assets/licenses (BPB GPL-3.0 + NOTICE, xray MPL-2.0). build.gradle.kts keeps libxray.so unstripped.
   - Tests: `BpbTest` (13 tests incl. fake-xray runtime, fake registration, fake generate_204, wiring, workflow) — all pass locally
     (kotlinc + JUnit, Linux arm64); full suite 143 tests, only the 2 pre-existing env failures (PortTest.flagEmoji, DataShareTest.onSendsAsBefore
     need the Gradle mockable android.jar; they pass in CI). Mutants (android/ci/scanmutants.txt) NOT yet written.
2. **MASQUE → warpscout v0.19.0** — pure port written (docs/wip/Warpscout.kt.txt, to move into app/src/main/java as Warpscout.kt);
   runtime WarpscoutScan, wiring (aether `--peer` / NAT64 peer / mim `--mim-outer` + `--masque-sni`), CI build of warpscout from source
   (commit 2ffee8f, GOOS=android + NDK; armv7 needs cgo), tests, mutants: TODO.
3. **WireGuard over NAT64 → BPB** — BpbScan.runNat64 + BpbPlan.nat64Cc written; wiring/tests/mutants TODO.
4. **Google edge (Hybrid) → SenPai** — plan: pin the Android engine checkout to `8c9792b` (= 55ee3f3 engine + only 72345f5 SenPai + CRLF test
   fix; checked: src/outline diff 55ee3f3..8c9792b is exactly google.go, google_senpai_test.go, hybrid_run.go, hybrid_test.go), enginepin.sh
   check `senpaiProbe`, required `go test -run GoogleSenpai`, SenPai licence + NOTICE in assets. Locally verified: enginepin passes on 8c9792b,
   `go test -run 'GoogleSenpai|HybridSanctioned|ForeignExit|TestGoogleScan|RouteFailover'` ok (Linux). TODO in workflow.
Unchanged by request: Cloudflare clean IP, NAT64 gateway selection, aether fallback scans (still the fallback).

## How to continue
- Push: /workspace/work/ghpush.py <repo> <base> feature/android-scanners (Git Data API, identity godplayerat-debug / godplayerat@gmail.com).
- CI: workflow_dispatch of «RahVPN Android» on feature/android-scanners (push triggers only on dev).
- Local tests: kotlinc/JUnit (sandbox) or the user's InstaBox x86_64 machine (/data/home/rahvpn-android; Android SDK in /opt/rah/sdk,
  Gradle 8.11.1 in /opt/rah/gradle-8.11.1) for `gradle testReleaseUnitTest` and mutants.

## Unverified
Not run on a phone or in Iran; xray on Android 7–16 only via CI emulator (x86_64); live BPB scan from Android not yet observed.
