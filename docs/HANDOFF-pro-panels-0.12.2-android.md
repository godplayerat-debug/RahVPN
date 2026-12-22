# HANDOFF — Pro options + Panels (BPB) — ANDROID — branch feature/pro-panels-0.12.2-android

Branch created 2026-12-22 22:38 Tehran from feature/pro-panels-0.12.2 @ 13eee9a (= 0.12.0 release code, no Opera).
Scope: android/** and .github/workflows/android.yml only (Windows side = feature/pro-panels-0.12.2, other worker). Merged into
feature/pro-panels-0.12.2 at the end by the owner / last worker. Test build only: versionName 0.12.2, versionCode 1112; NO release, NO tags,
never main / notifications / README / Telegram. Git identity godplayerat-debug <godplayerat@gmail.com>; push via Git Data API.
Follows docs/HANDOFF-pro-panels-0.12.2.md «Shared decisions» (on feature/pro-panels-0.12.2 @ 22bbfd7) exactly; Android error codes E140–E145.

## STATUS LOG (newest first, Tehran +03:30)
- 2026-12-22 22:43: branch created, groundwork done (BPB v5.1.1 worker.js studied: settings via EMBEDED_SETTINGS prefix, panel login =
  accEmail + KV «pwd», raw subscription /<securePath>/sub/raw?app=xray). Local Kotlin runner rebuilt (baseline 141 tests, only the known
  PortTest.flagEmoji fails locally). Code starts now.
