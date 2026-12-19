# Android debug 0.11.6a — handoff (branch `feature/android-debug-0.11.6`)

Base: `feature/telemetry-update` @ 53972d0 (version bump 0.11.6 / versionCode 1106). No push to telemetry-update,
stability-0.11.6, dev or main; no merge/tag/release.

## Evidence
- Worker `https://rahvpn-stats.godplayerat.workers.dev` /api/v2/errors?h=72 (18 Dec 19:08 +0330): Android 159 events, almost all
  build 0.11.0a (legacy rows): E301 49, E110 27, E105 26, E116 14, E119 9, E120 7, E111 5, E122 4, E121 3, E203 3, E404 3, E303 4.
  0.11.2a only E303 ×1 / E316 ×1 (WireGuard). Methods in v1 rows: wg-nat64-fi E301, direct-nat64 E301, masque E301, Auto E110/E119/E120.
- Emulator smoke 50316695663 (1c01f1b, unrestricted US network, no IPv6): every mode connects in 1-10 s → the CI never saw the
  Iranian failure modes (slow RTT, IPv6/NAT64 paths, load). The new `cycles` job repeats each mode on a fast and a slow
  (250-600 ms extra latency, 2 Mbit/s) emulated link.

## Root causes found (shared by all methods first)
1. **Android engine 2 days / 5 fixes behind Windows**: rah-outline (Outline, Direct, Hybrid, outline/direct-psiphon) was built from
   2303812 (16 Dec) + 2 patches. Missing: DNS over TCP 53 when DoH is cut (Direct E110 / Hybrid E118), relays that end when one side
   fails (leaked socket pairs on a dead tunnel → tunnel slowly stops carrying data → E301), DoH lookups sharing one race,
   Hybrid warm-up never hangs, sanctioned Google via WARP. Fix: pin 53972d0, patches folded in, `android/ci/enginepin.sh` guard.
2. **No repair after a stall**: watchdog only logged E301 («اتصال دوبارهٔ خودکار انجام نمی‌شود») with a fixed 4 s probe; on a slow
   exit (Psiphon 1+ s RTT) the probe itself timed out (false E301) and a really stuck engine stayed dead until the user reconnected.
   Fix: LinkHealth.kt = Windows LinkHealth (RTT-scaled timeout, TUN-traffic override, engine restart after 6 s, fresh race after 28 s,
   restart gap ≥ 1.5 × connect + 5 s, immediate restart when the network comes back, max 3 auto reconnects / 5 min).
3. **Auto overload**: 12 (no IPv6) to 20 (IPv6, i.e. most phones) engines started in the same second. Fix: StartPlan waves
   (psiphon/wg/masque at 0 s; other WARP +5 s; Outline/Direct, gool/mim, psiphon-cdn, masque-h3 +10 s); manual modes unchanged.
4. **Stale ports between attempts**: a still-dying engine kept its port → the new engine could not bind → instant E103.
   Fix: wait up to 5 s for every port of the race (E108 if still busy), same before an engine restart.
5. **Psiphon first-run slowness**: every Psiphon-based method had its own data dir (server list fetched from scratch per method;
   Hybrid never shared with its stand-alone twin). Fix: PsiphonDirs (Windows PsiphonDirKey) + seeding new dirs from the warmest one.
6. **Verify after TUN rejected a healthy Psiphon**: the exit IP had to equal the race IP; Psiphon often re-establishes on another
   server when the routes change → up to 60 s wait then E203. Fix: VerifyRule (foreign exit: any non-Iran exit; Iran-exit methods unchanged).
7. **Direct was never serverless on Android** (direct-nat64 / direct-psiphon only). Fix: Direct mode = direct-pure (Windows 07d1fd2);
   Outline «race» also gets outline-pure; Auto keeps the NAT64/Psiphon variants.

## Windows features ported
- «مهلت اتصال» (ConnectWait: auto/30/60/90/120/180 s; attempt cap = wait + 90 s, ≥ 4 min) — Settings row, pref `connectWait`.
- «ترمیم اینترنت سیستم» — Settings row → RahVpnService ACTION_REPAIR: teardown, stray engines (E404), ports (E108), fresh scan,
  hev config, other-VPN warning, direct internet probe ×3 (E402 + airplane-mode hint).
- Error codes E304, E312, E313, E402, E403 added to Errors.kt.

## Not ported (and why)
- Windows NetFix route/NRPT/DNS-cache/ARP/WinHTTP cleanup and adapter restart: Android gives apps no access; the system restores
  routes/DNS when the TUN closes. Repair tells the user to toggle airplane mode instead.
- Windows app-side endpoint scan (EndpointScan/ScanPlan, «زمان اسکن» setting) and two-phase RaceJudge (ping/HTTPS/bandwidth
  scoring): large subsystems; aether does its own scan on Android. Auto keeps first-foreign-wins + grace.
- Psiphon NL pair (b8917b7) and Psiphon worker tune: needs field data on Android first.
- sing-box-specific fixes (TCP 53 hijack, strict_route, MTU 9000): Android uses hev-socks5-tunnel; engines are excluded by UID.
- excludeRoute 127/8 (Android 13+) and IPv4-only TUN (IPv6/Google): already in IranRoutes.excludable / TunPlan (0.11.1).

## Tests
- DebugFixTest (REPRO for each fix), PlanTest (Direct expectations updated), WiringTest (fixes really called from service/race/UI).
- `android/ci/dbgmutants.sh` + `dbgmutants.txt` (39 mutants) — CI step; locally kotlinc+JUnit on InstaBox (RUN=…).
- `android/ci/enginepin.sh` fails on the old pin 2303812 (6 missing), passes on 53972d0.
- `android/ci/cycles.sh` (CI job `cycles`): per-mode connect/disconnect cycles, fast + slow link, time-to-connect, codes, engines left.

## Needs a real phone in Iran
NAT64 paths (emulator has no IPv6), real DPI (Direct/Outline strategy search), Psiphon reconnect after TUN, auto repair on a real
stall, repair button with another VPN app, connect times vs Windows (~15 s Auto).

## Round 2 (18 Dec, 20:00 +0330) — Windows 0.11.6 stability port + CI fix
CI 50333225795 (cf1258b): dbgmutants mutant `psiphon-no-seed` did not compile (`|| true` drops Kotlin's smart cast on `from`) →
step 18 red, emulator/cycles jobs skipped. Mutant rewritten (`if (to.path.isNotEmpty()) return false`).

Root causes found by code reading (each with a REPRO in DebugFixTest + WiringTest wiring + mutants in dbgmutants.txt):
8. **Endless auto-reconnect loop**: each connect builds a new LinkHealth, so «max 3 auto reconnects / 5 min» reset on every
   reconnect → a tunnel that came back dead re-raced every ~30 s forever. Fix: `ReconnectLog` shared by the service
   (`RahVpnService.reconnects`), cleared only by a user connect.
9. **Verify failure tore the tunnel down (E203)** and «متصل» only appeared after up to 60 s of verify (Psiphon). Fix (Windows
   connected-first): «متصل» at TUN up (`RAH_TUN_UP`), verify in the background; failure → red «متصل ولی داده رد نمی‌کند»
   (`State.noData`, MainActivity), LinkHealth starts in no-data (engine restart 6 s, fresh race 28 s); exit IP read when data
   returns (late `RAH_CONNECTED … late=1`). `RAH_CONNECTED` still = data verified (cycles/smoke compare like for like).
10. **Slow disconnect / reconnect stuck**: teardown killed engines on the service main thread (SIGINT wait 4 s + 3 s per process
   + /proc scans; ANR risk) and the next connect queued behind it. Fix: `Disposer` (single-thread queue); TUN/hev closed at once;
   every race/repair `drain(15 s)` first so an old disposal never kills the new race's engines.
11. **Weak network**: a failed auto reconnect ended in «وصل نشد»; network loss/switch only logged. Fix: auto reconnect retries
   6× at 2/4/8/10 s (`retryAuto`, Windows AutoReconnect); `onLost` → `lh.netChanged(false)` (engine restart on the first failed
   probe after the network returns) and network callbacks wake the watchdog (`wake`) instead of a fixed sleep.
12. **Dead winner engine closed the whole connection (E303)**: now restarted with TUN kept, max 3 per 5 min (`RespawnBudget`,
   Windows Watchdog); smoke watchdog check updated (E303 + `RAH_ENGINE_RESPAWN`, no teardown, engine back).
13. **Foreign preference**: any foreign arriving in the grace window won regardless of latency, and «foreign» was the method
   label. Fix: `ForeignPref` (real exit loc; late foreign wins only if ping ≤ 2 × fallback + 200 ms, owner-approved).
Local: DebugFixTest/PlanTest/WiringTest 38/38 (kotlinc+JUnit, InstaBox), dbgmutants 61/61 killed (RUN=kotlinc), full main-source
compile vs android-34 android.jar OK (`/data/home/adcompile.sh` on InstaBox, stubs for R/BuildConfig).

## Round 3 (18 Dec, 20:50 +0330) — live worker data + CI 50339828320 results
Worker (public endpoints, read-only, 20:25): live 51 users (45 connected, 6 online-only; 25 on 0.10.6, 11 on 0.11.2a,
10 on 0.11.0, 3 on 0.11.6a); 72 h codes: Android 214 (E301 54, E110 42, E105 28, E116 14, E601 10, E316 9, E111 9, E119 9,
E120 7, E303 6 …; 0.11.0a = 164 of them), Windows 314 (E301 110, E404 43, E203 23, E102 23, E110 16 …). Full tables:
`/workspace/work/stats/breakdown-2026-12-18.md` (sandbox). Per-method data exists only in the last ~75 «recent» rows.
14. **Android never reported a final connect failure**: «هیچ روشی وصل نشد» was a raw "[E102] …" string, not Err.note → 0 Android
   E102 in 72 h although users stay «online only»; only per-method race failures (E110/E120 …, which happen on successful
   connects too) reached the worker. Fix: `Err.note(Err.RaceFailed, RaceSummary.line(mode, method → code))`.
CI 50339828320 (f718845): build green (61 mutants), cycles before/after 28/28 both (emulator in the US does not reproduce
the Iranian failures; «slow» profile had no effect — now netem + measured RTT), Auto time-to-data 10.7 → 8.7 s, «متصل» at
TUN up ≈ 6.4 s; smoke failed only on the new watchdog check (RAH_TEARDOWN of the connect's own pre-teardown) — fixed.
cycles.sh: per-cycle logcat marker (a stale line gave «ok 1s» twice).
CI 50345614348 (14caed7) **green**: build (65 dbg mutants), smoke SMOKE_FAIL=0 (watchdog respawn OK, cancel OK, Direct = direct-pure;
OUTLINE_TUNNEL_NOT_VERIFIED is informational), cycles before (3b52a4d) vs after: 28/28 vs 28/28, mean time-to-data 10.5 → 8.6 s
(Auto 11.7 → 8.3 s), «متصل» at TUN up ≈ 6 s. netem is not in the emulator kernel and «adb emu network delay» has no effect, so
the «slow» profile is NOT a slow link; the emulator (US, no IPv6, no DPI) cannot reproduce the Iranian failures — a real phone can.
Test APKs (release-signed, versionCode 1106): artifact RahVPN-Android-apk of run 50345614348.
## Left
Real-phone test in Iran; E601 update check gets HTTP 403 from api.github.com (rate limit on shared Iranian IPs) — needs a fallback;
E105 «no IPv6» is a warning but is reported like an error (inflates the dashboard).
