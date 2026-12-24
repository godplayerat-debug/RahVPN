# HANDOFF — RahVPN 0.12.1 (Windows) — branch feature/0.12.1

Created 2026-12-24 10:05 Tehran (+03:30). Base = released Windows tag **windows-v0.12.0 (0f5f22e)**. Version 0.12.1 (log line «نسخهٔ برنامه: 0.12.1+<sha>»).
Read with docs/NEXT-0.12.1.md (what is left, in order).

## Owner rules (this round)
- Windows only (no Android builds). Complete and clean: unit tests + mutation tests (every mutant killed) for every new/changed logic and a full
  green «RahVPN build and test» before delivery; no quick untested builds. WIP commits carry `[skip ci]`.
- Free config («کانفیگ رایگان») stays manual-only (never in Auto). Psiphon behaviour unchanged. WARP exit «IR» from inside Iran is normal.
- Persian UI text; the name is written «RahVPN».
- NOT in this branch (owner removed them entirely): BPB panel / «پنل‌ها» page / «گزینه‌های حرفه‌ای» pro section (abandoned branch
  feature/pro-panels-0.12.2, head 76acaff). Only general fixes are ported from it, by reading its diffs.
- UI changes: GUI screenshots from CI, looked at for overflow / truncation.
- Something loops more than twice → stop and report.
- Git identity godplayerat-debug <godplayerat@gmail.com>; never touch main / README / tags / releases / notifications / Telegram.

## Batch 1 scope
1. «0 از 0» (stage 2 «ناپایدار (موفق 0 از 0، دانلود 0 …)» in Auto): keep the delay samples when the download runs out of time; download gets
   only the time left before the cap (skipped below 300 ms); a connect too slow for the test = one failed sample.
2. Manual connect within ~10 s of a disconnect waits for the internet like the auto-reconnect; each stage-1 handshake failure classified
   (DNS, refused, route, TLS cut, timeout, other) in the stage-1 log line.
3. Dead scans: warpscout MASQUE keys that return 0 passed on this network again and again are skipped (per-network memory, expires);
   find-sni does not run again on a network where it already failed.
4. Fast resume after sleep / wake or a network change.
5. Instant switch to a warm backup method when the active tunnel drops (no full rescan); full connect only if the backup fails.
6. «بهترین روش روی این شبکه» per network (Wi-Fi SSID / adapter) on the connect screen; tried first.
7. Live speed (already there) + session data-usage counter in the UI.

## STATUS LOG (newest first)
- 2026-12-24 10:40: WIP 22d644b (items 1–7 code, untested) picked up by a new agent; app compiles on Linux (EnableWindowsTargeting, dotnet 8.0.428).
  Next: run racetest/freetest/stabtest/wstest + mutants (net8 locally), write tools/nettest + netmutants.ps1 + CI job unit-net.
- 2026-12-24 ~10:10: WIP commit 22d644b [skip ci] — code for all 7 items + racetest/freetest/stabtest/wstest checks and mutants (previous agent; quota ran out before any test run).
- 2026-12-24 10:05: branch feature/0.12.1 created from windows-v0.12.0; version 0.12.1 (csproj, workflow version check, rah-outline -X main.version,
  zip names RahVPN-0.12.1-test-*). Docs created.
