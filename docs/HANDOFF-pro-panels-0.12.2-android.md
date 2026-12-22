# HANDOFF — Pro options + Panels (BPB) — ANDROID — branch feature/pro-panels-0.12.2-android

Branch created 2026-12-22 22:38 Tehran from feature/pro-panels-0.12.2 @ 13eee9a (= 0.12.0 release code, no Opera).
Scope: android/** and .github/workflows/android.yml only (Windows side = feature/pro-panels-0.12.2, other worker). Merged into
feature/pro-panels-0.12.2 at the end by the owner / last worker. Test build only: versionName 0.12.2, versionCode 1112; NO release, NO tags,
never main / notifications / README / Telegram. Git identity godplayerat-debug <godplayerat@gmail.com>; push via Git Data API.
Follows docs/HANDOFF-pro-panels-0.12.2.md «Shared decisions» (on feature/pro-panels-0.12.2 @ 22bbfd7) exactly; Android error codes E140–E145.

## STATUS LOG (newest first, Tehran +03:30)
- 2026-12-23 00:35: CI «RahVPN Android» 51152985587 (f2201dd): build ✓ (unit tests, APKs, apkversion/apkengines, xray -test incl.
  bpb-engine.json), mutants 8/8 ✓ (268), cycles before/after ✓, emulator-test ✗ on two smoke checks: (1) watchdog «killed_pid= E303=0»
  = the known 0.12.0 smoke gap (WireGuard winner ran on the BPB xray engine, smoke only killed libaether; same fix as the abandoned
  0.12.1 branch ported: kill libaether OR libxray); (2) PRO block: the screenshot shows the swipe DID return to «اتصال», but
  uiautomator cannot dump the home page (orb animation never idle) so the check read a stale ui.xml → page checks now use a
  «RAH_PAGE page= pro= modes=» log line from MainActivity.show(); added a tap on the «پنل‌ها» section icon. Panels page,
  section icons and E144 (BPB mode without configs, no xray left) passed. Also fixed the dbgmutants pattern of bpb-configs-no-dedup
  (code changed in the refresh commit). Test-hook «page» extra now uses ProSections.page (3 only with pro). Pushed → new CI run.
- 2026-12-22 23:50: local end-to-end check of the panel script: the exact prefix format + pinned worker.js run under node 22
  (cloudflare:sockets stubbed, in-memory KV): /<path>/sub/raw?app=xray → 200 with 2 vless + 2 trojan (ws+tls, random path per
  fetch, mixed-case SNI); /panel with KV «pwd» → 302 to login; POST /login/authenticate {username: email, password: KV pwd} → 200
  (so «نام کاربری = ایمیل» + «رمز پنل» work). Two real lines are now test fixtures; the engine config from them passes real
  `xray run -test` (v25.5.16). Because BPB re-randomises paths, «دریافت از پنل» now REPLACES that panel's older links (same SNI host)
  instead of piling them up (+1 mutant bpb-refetch-accumulates, killed). CI run 51152985587 («RahVPN Android», f2201dd) in progress.
- 2026-12-22 23:35: BpbPanelTest (14 tests) + PlanTest Mode list; all local unit tests green (155; only the known PortTest.flagEmoji
  fails locally — needs gradle's mockable android.jar). dbgmutants.txt «0.12.2» block = 46 mutants, ALL killed locally (fast runner:
  /workspace/work/and/tools/kmut.py); BpbPanelTest added to dbgmutants.sh RUN; mutants job 6 → 8 shards (268 mutants). smoke.sh:
  new required block PRO_PANELS_VERIFIED (OFF hides panels/BPB chip; ON shows «پنل‌ها» token step + section icons; swipe → «اتصال»;
  «کانفیگ‌های BPB» without configs → E144, no xray left; OFF again). Pushed WITHOUT [skip ci] → first CI run (id in next entry).
- 2026-12-22 23:05: WIP code pushed [skip ci] — BpbPanel.kt (BpbPanel / BpbConfigs / BpbCloud / NetHttp / ProSections), Mode.Bpb (=10,
  Spec xray "bpb" port 10898), FreeConfigScan.pick(own=…) for saved links (E144/E145), Engines.runFree bpb branch (id/bpb, any non-IR exit),
  RahVpnService mode fallback, MainActivity (pro switch, section bar «اتصال»/«پنل‌ها» + SwipeFrame, panels page, BPB chip/mode row),
  NeonUi (Glyph.Bpb, NavIcon.PANELS), Errors E140–E145, assets/bpb/worker.js (v5.1.1 pin) + licences, versionName 0.12.2 / 1112,
  apkversion HIGHEST_SHIPPED 1111, android.yml trigger = this branch. Compiles locally. Tests + mutants next.
- 2026-12-22 22:43: branch created, groundwork done (BPB v5.1.1 worker.js studied: settings via EMBEDED_SETTINGS prefix, panel login =
  accEmail + KV «pwd», raw subscription /<securePath>/sub/raw?app=xray). Local Kotlin runner rebuilt (baseline 141 tests, only the known
  PortTest.flagEmoji fails locally). Code starts now.
