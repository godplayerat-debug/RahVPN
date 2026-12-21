# HANDOFF — Android scanners on the Windows 0.12.0 Iran-tuned methods (branch feature/android-scanners)

Branch `feature/android-scanners` from `b57b568` (head of feature/android-playprotect). Not merged, not tagged, not released.
Goal (user request 2026-12-21): the Android app uses the same proven scanners as Windows feature/bpb-scan (docs there:
HANDOFF-bpb-scan.md). Android had no scanner of its own: aether scanned by itself (`--scan turbo`) for WARP WireGuard / MASQUE /
WG-over-NAT64; Hybrid's Google edge scan is in rah-outline (src/outline, shared Go code, Android pins a desktop commit).

## Status (2026-12-21 ~10:00 Tehran) — all four methods ported; CI see below
1. **WARP WireGuard → BPB-Warp-Scanner** — `Bpb.kt` (pure port of Windows BpbWarp.cs/BpbPlan), `BpbScan.kt` (runtime), wiring in `Engines.kt`
   (`startScans` → `BpbScan.run` for `wg` / `hybrid-wg`; `prepareBpb` → xray `libxray.so run -c id/<name>/xray-bpb.json`; `dropPeerIfDue` → aether's
   own scan + cache forgotten), `Diag.kt` NetWatch.scanNetKey, `RahVpnService.kt` (route cut / no data → `forgetScanned`). xray v25.5.16 (BPB's
   bia-pain-bache/Xray-core e31dfe0) built in CI for 3 ABIs, `xray run -test` on the generated configs.
   Fixes after the WIP commit: e74411e — BpbTest used com.sun.net.httpserver (not on the Android unit-test classpath → CI 50735572829 compile
   error) → `FakeHttp.kt` (plain loopback HTTP); the xray config test used a 4-byte private key, which the real `xray run -test` rejects (CI
   50737031765) → real 32-byte key in the test.
2. **WireGuard over NAT64 → BPB** (Windows a97d4e6) — `BpbScan.runNat64` wired: `Candidate.bpbNat64Cc` (BpbPlan.nat64Cc: `wg-nat64-<cc>`,
   `hybrid-wg-nat64`), `startBpbNat64` (gateways of this race's methods only, BpbPlan.nat64Count shared, own port ranges, only with IPv6,
   cache per network + gateway), `prepareBpb` takes its gateway's result (`BpbPlan.nat64WaitMs`); same xray engine config (best 3, leastPing,
   Iran noise); fallback / route cut forget only that gateway. Test: `BpbNat64Test`.
3. **MASQUE → warpscout v0.19.0** (Windows c7bede9) — `Warpscout.kt` (WarpscoutPlan, moved from docs/wip; JSON via UpdatePlan's MiniJson),
   `WarpscoutScan.kt` (register once into files/warpscout/warpscout-account.json, one `scan -p masque-h2 -P -json -no-report -masque-sni <sni>
   -masque-attempts 3 -t 2 -jt 14 [-target NAT64 /120s] -n <1|1|2|5>` per key at once, cache per network + key 7 d, find-sni in the background
   when nothing passed → SNI kept per network). Engines: `Candidate.wsKey` (masque, hybrid-masque, warp-psiphon, mim outer → masque4;
   masque-nat64-<cc>, hybrid-masque-nat64 → masque-nat64-<cc>; never QUIC/gool/WireGuard/WARP-from-inside-Psiphon), `prepareWarpscout`
   (waits ≤ WarpscoutPlan.waitMs; aether stays the engine with `--peer` / NAT64 `--peer` / `--mim-outer` + the proven `--masque-sni`),
   fallback / route cut / no data forget that key. CI builds warpscout from source (2ffee8f, tag check, GOOS=android + NDK r27, 3 ABIs →
   `libwarpscout.so`, kept unstripped), checks every flag the app passes against the real binary's help, APK must carry it + licence/notice.
   Test: `WarpscoutTest`.
4. **Google edge (Hybrid) → SenPai** (Windows 72345f5) — Android engine checkout pinned to `8c9792b` (= 55ee3f3 + 72345f5 + CRLF test fix);
   `enginepin.sh` checks `func senpaiProbe` + `TestGoogleSenpai`; required step `go test -run 'GoogleSenpai|TestGoogleScan|RouteFailover'`;
   SenPaiScanner licence + notice in the APK. Test: `WarpscoutTest.senpaiPin`.
- Android 7.0/7.1 fix (found while porting): the WIP BpbScan used ProcessBuilder.redirectOutput / Process.waitFor(timeout) / destroyForcibly —
  API 26, NoSuchMethodError on minSdk 24/25 (an Error, so the scan silently never ran there). Scanner processes now go through `Api24Proc`
  (exitValue polling, destroy, stream threads); `WarpscoutTest.api24Processes` also bans those calls in all app sources.
- Mutants: `android/ci/scanmutants.txt` (+ `scanmutants.sh`, run sharded in the CI `mutants` job) — BPB, NAT64-on-BPB, warpscout, wiring,
  workflow/gradle/pin. All killed locally (kotlinc + JUnit, scanner subset; text-only mutants on the compiled tests).
- "Direct" untouched: no scanner touches the Rah (serverless) engine (`WarpscoutTest.wiring` asserts it). NAT64 / Psiphon variants stay non-Direct.
- Disconnect kills warpscout (fix after 2e2db19): `WarpscoutScan.exec` / `runProcess` take the race's `cancelled`; register, every scan and the
  background find-sni are killed as soon as the connection is cancelled (before: they ran to their cap, up to minutes, after a disconnect).
  `Exec.cancelled` marks it. Test: `WarpscoutTest.api24Processes` (runProcess killed on cancel, run() hands the cancel to every process);
  mutants `ws-cancel-ignored`, `ws-scan-not-cancelled`; `api24-ws-api26-wait` / `api24-ws-no-cap` / `wss-no-account-scans`
  reworked for the new code.
- CI 50740668094 (2e2db19) fixes: `api24Processes` regex missed `waitFor(x.toLong(), TimeUnit…)` (now `\.waitFor\([^;\n]*TimeUnit`), so
  mutant api24-ws-api26-wait survived; emulator smoke (engine-down watchdog) and toggle (speed phase) killed `libaether` only, but WireGuard
  mode now runs xray → `smoke.sh` / `toggle.sh` pick the engine pid from `libaether|libxray`, and the leftover-engine checks in
  `smoke.sh` / `toggle.sh` / `cycles.sh` also count `libxray` and `libwarpscout`.
Unchanged by request: Cloudflare clean IP, NAT64 gateway selection, aether fallback scans (still the fallback).

## How to continue
- Push: Git Data API (blobs → tree on the parent's tree → commit → fast-forward ref), identity godplayerat-debug / godplayerat@gmail.com.
- CI: workflow_dispatch of «RahVPN Android» on feature/android-scanners (push triggers only on dev).
- Local tests: kotlinc 1.9.24 + JUnit 4.13.2 + platform-36 android.jar (sandbox; PortTest.flagEmoji and DataShareTest.onSendsAsBefore
  need Gradle's mockable android.jar and fail only there) or the user's InstaBox x86_64 machine (/data/home/rahvpn-android; Android SDK in /opt/rah/sdk,
  Gradle 8.11.1 in /opt/rah/gradle-8.11.1) for `gradle testReleaseUnitTest` and mutants.

## Unverified
Not run on a phone or in Iran; xray / warpscout on Android only via the CI emulator (x86_64, smoke / cycles / toggle do not force a scanner
method); no live BPB, NAT64-BPB or warpscout scan from Android observed yet (warpscout's endpoint ICMP ping may be unavailable to an app uid —
the tunnel ping (-P) is what ranks). Release / tag / merge: not done, waits for the owner.
