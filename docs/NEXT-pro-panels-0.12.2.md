# NEXT — RahVPN pro-panels 0.12.2 (state at 2026-12-23 21:20 Tehran; newest update at the bottom)

Read with docs/HANDOFF-pro-panels-0.12.2.md (Shared decisions + STATUS LOG) on both branches.

## Branches
- Windows: feature/pro-panels-0.12.2 (code 883a5a9 email field, quick zips run 51300085828 green).
- Android: feature/pro-panels-0.12.2-android (code a46f260 email field, APK-only run 51300309840 green, head c3abe1f).
- Not merged into each other yet; no tags/release; never touch main/README/in-app notifications/Telegram.
- Opera branch feature/opera-exit-0.12.1 is ABANDONED.

## Owner rules (current)
- Small test-build fixes: NO tests and NO mutants, just a careful correct build. Windows commit marker `[quick-zips]` (build + 3 zips only); Android `[apk-only]` (4 APKs only). Full suite (tests + mutants + GUI/emulator) only for the final version, where all bugs get fixed.
- Version 0.12.2-test, Android versionCode 1112. Persian UI. Psiphon unchanged. Errors: Windows E134–E139, Android E140–E145.
- Deliver: Windows x64/arm64/universal zips + 4 APKs with SHA256.
- Push via GitHub Git Data API (git https blocked). Identity godplayerat-debug <godplayerat@gmail.com>. Sandbox service rahvpn-gh injects the GitHub token.

## Owner field test 13:28–13:33 (Windows 0.12.2+883a5a9) — log: user-log-1334.txt
- Cloudflare account token (cfut_) + typed email accepted; BPB panel deployed OK; 8 configs fetched.
- BUG: BPB mode picks a config (stage 3 OK) then hangs on «اتصال کانفیگ BPB انتخاب‌شده», never connects. Only 1/8 pass stage 2. E139 text uses Free wording.
- Fix in progress by agent bpb-connect-fix-win (Windows, quick-zips → /workspace/work/pro-panels-0.12.2/win3/), also checking Android read-only for the same bug. If that agent is gone, check branch commits/HANDOFF STATUS LOG.

## Owner requests still TO DO (promised, after the connect fix, both Windows and Android)
1. User can choose the BPB config manually (pick which config to connect with), not only the automatic best.
2. In-app config builder: user builds a config with any settings they want (protocol vless/trojan, port, SNI/host, path, fingerprint, ALPN, clean IP/address, fragment, early data, etc.).
3. Full BPB panel settings from inside the app with complete freedom (everything the BPB v5.1.1 panel web page can set: proxy IPs, clean IPs, ports, protocols, DNS, fragment, warp settings, etc.), via the panel's own login + settings API.
Estimated 3–5 h; told the owner. Quick builds, no tests.

## Secrets
- Cloudflare token for testing saved in vault "Cloudflare API token 2 (RahVPN BPB test)", connected as service cloudflare-bpb (api.cloudflare.com). Account token: /user gives 9109 (no User Details possible).
- Owner should rotate GitHub token, Telegram bot token, 3x-ui password, and the two Cloudflare tokens pasted in chat.

## Update 2026-12-23 13:55 (quota ran out)
- Owner REVERSED no-tests rule at 13:53: tests + mutants + full CI (no [quick-zips]/[apk-only]) required again before delivery.
- Owner's "still doesn't work" log was from OLD build 0.12.2+883a5a9; Windows hang fix 5ebdb78 (zips win3/, x64 sha 7d9494d7…) not yet field-tested.
- Android agent stopped partway: commit 64a1866 on android branch = trace hang fix + 15 s BPB floor + BPB-specific E144/E145 text ([apk-only], CI 51308474006 / 51308473906 were running). Lead: BPB default proxyIpMode "proxyip" with proxyIPs [] → Cloudflare-hosted check targets (cdn-cgi/trace) may fail through the worker; consider non-Cloudflare e2e/TUN check for BPB or default proxy IPs at deploy (match Windows). Offline e2e harness prepared in /workspace/work/bpbe2e/ (ws, CA, certs; xray at /tmp/xr/xray, may be gone). BPB panel API: /login/authenticate, GET /panel/settings, PUT /panel/update-settings; schema /workspace/work/pp4/h/settings.json.
- Android TODO: tests (Trace.complete/bodyDone, scanFloor, scanWhy) + mutants, email-fix TODOs, 3 features, full CI, APKs to android3/.
- Windows agent pro-features-win was still running (features + offline repro + tests); check branch HANDOFF STATUS LOG for its result.

## Update 2026-12-23 17:15 (Windows, quick build of the BPB TUN/E203 fix)
- Code head 0b4965a ([quick-zips] run 51345360803 green, zips in /workspace/work/pro-panels-0.12.2/win-quick/, sha256 in HANDOFF STATUS LOG). Owner to field-test BPB mode
  (expect: check label «BPB», DNS بله, pass on gstatic 204 even with the Proxy IP warning).
- TO DO for the FINAL Windows build (follow-up agent): push a code/test commit WITHOUT [skip ci]/[quick-zips] → full «RahVPN build and test» green.
  Expected fixes already in 0b4965a: unit-pro protest REPRO TunVerify (dual-stack Http204) and unit-stab uitest «every «پنل‌ها» control lies inside the page»
  (padding 24 + RowWidth −8). If uitest still fails, read the x positions in its detail: rows must start ≥ 11 px (ScrollBody.ThumbX+ThumbW) from the page's left.
  Mutants pp-native-scroll / pp-rows-too-wide / panels-rows-too-wide patterns updated to the new strings (not run). Then run promutants + uimutants (in CI),
  confirm 3 owner features (manual pick, builder, panel settings) in the GUI suite, download 3 zips to win-final/ with sha256, HANDOFF entry.
- Android: still needs the same TUN decisions (UPDATE 2026-12-23 16:00 in HANDOFF).

## Update 2026-12-23 21:20 (Windows FINAL build delivered)
- FINAL Windows: head **c1f1b01** (code 87db9d3 + unit-pro timeout 75/70 min). Full «RahVPN build and test» **51383072680** GREEN, every job
  (build-test incl. GUI suite + engine-kill gate 0.29 s / 1.96 s, unit-race, unit-pro 277 mutants killed, unit-stab, unit-cf, unit-free, unit-go, worker-test,
  windows-arm64, windows-universal, suite-report). Version 0.12.2+c1f1b01.
- Zips in /workspace/work/pro-panels-0.12.2/win-final/ (SHA256SUMS.txt there; sha256 + sizes in HANDOFF STATUS LOG 21:20):
  x64 RahVPN-0.12.2-test-Windows-x64.zip 49890fa1888aa6d012b830052136fe63e978e3084b73937e830d966883274345 (70580869 B),
  arm64 RahVPN-0.12.2-test-Windows-arm64.zip b1080013af58d412500df42462764fedee9fc40e5ed689947b4ae6e2a622ebb0 (67377793 B),
  universal RahVPN-0.12.2-test-Windows.zip 8db0213ca08348905598c3a24066c46d46c1696d94a95a8bad3e0f71206a75ae (134755491 B).
- Owner field test to do on 0.12.2+c1f1b01: «کانفیگ‌های BPB» connect. The log now says WHY stage 2 fails («علت جواب نگرفتن مرحلهٔ ۲: n× …»:
  socks / xray / closed / timeout / http NNN, per 204 and trace) — that line decides between the candidates in HANDOFF «STAGE-2 FINDING»
  (old scan xray holding 46100+ is no longer possible: BPB scans from 46600 and moves off busy ports). Also watch for the «⚠ رایانه … در خواب» line before E102.
- NOT verified: real BPB worker end-to-end, real Windows sleep (SuspendWatch only with fake clocks), the real cause of the 0/8 on 0b4965a.
  GUI net_break break-test is informational and stays False on CI runners (same on 2e8a579).
- Android (feature/pro-panels-0.12.2-android) not touched in this step; still needs the TUN decisions (HANDOFF UPDATE 16:00) and the 87db9d3 diagnostics.
- Nothing merged, no tags / releases, main / README untouched.

## ROUND 2026-12-24 (Windows UI round, owner requests 08:09–08:17; agent: ui-round) — keep this section current
Base: head 036765c (code c1f1b01). Version stays 0.12.2-test; Windows error codes E134–E139 for new errors; Psiphon unchanged; never touch main/README/notifications/Telegram/Android branch; no tags/releases.
Owner rule this round: run every local test / mutant first, then ONE full «RahVPN build and test» run (no [skip ci]/[quick-zips]) at the end. WIP commits are [skip ci].
Requests:
1. BPB config picker on the CONNECT page (like «کشور کانفیگ» of «کانفیگ رایگان»): «خودکار (بهترین)» + saved configs (proto, address, last stage-2 result / ms / exit / failure reason); persists (id\bpb\chosen.txt, same as «پنل‌ها»);
   shown in Mode.Bpb and when an exit is «کانفیگ‌های BPB»; no configs → shown disabled with hint. Chosen config fails → E139 + clear log line, NO fallback (same as a chosen country).
   CODE WRITTEN (WIP 2nd commit): BpbPro.PickItems/PickIndex/PickLog/ChosenFailLog, MainForm bpbCombo row (LoadBpbPick/BpbPickChanged/BpbPickOn/BpbPickNote), OptCombo Tone colours.
   TODO: compile check, ProPanels.Choose/Test raise ConfigsChanged, protest checks + promutants, uitest render of the row.
2. BPB as a MANUAL EXIT in every «راه خروج» list where NAT64 / Psiphon / «کانفیگ رایگان» are (Outline, Direct, WARP route of WireGuard/MASQUE, hybrid WARP + direct parts); pro switch only;
   uses the same BPB path + the picker. Ports: outline-bpb 10881/10882, direct-bpb 10883/10884(+ciadpi 10885), warp-via-bpb aether 10886 + xray 10887, hybrid warp xray 10888, hybrid up xray 10889.
   CODE WRITTEN: Methods.BpbRoute/Pro/All/Shown/Effective/Branch + 4 Bpb* Opts; RoutePlan.BpbId + ports + PlanItem.Bpb; Engines (FreeBranch -bpb, RunExitAsync, ExitTitle, BpbExit for TUN DNS/targets/ping/bw, ports, Methods.Branch).
   TODO: compile, tests (scantest/bpbtest compile RoutePlan? — add RoutePlan.cs to protest or check via text), mutants, layouttest exits count for Direct with pro, cfgtest sing-box for BpbExit.
3. UI polish connect page + «پنل‌ها» (spacing, RTL, readable status, no overlap with the scroll thumb, theme); before/after PNGs → /workspace/work/pro-panels-0.12.2/ui-shots/{before,after}/ (GUI shots + uitest renders). — TODO
4. Empty city in «✓ … وصل شد (CF، ، ثانیهٔ …)» → RaceProbe.WhereText drops empty fields. — DONE in code (protest check + mutant TODO)
5. Investigation fixes (report /workspace/work/rahvpn-inv-report.md; lead 08:19 says implement, each with tests + mutants) — TODO:
   Q2 Auto stage-2 «موفق 0 از 0» (real bug, Engines.cs RaceAsync phase 2 ~1634–1647): start DelayTestAsync first, keep its samples when the finalist task misses cap
   (judge.Scored with delays[e].Result, not an empty list), bandwidth capped to time left before capAt (skip if < 300 ms); RaceProbe.DelayTestAsync slow-connect break
   (~line 136 «if (total.ElapsedMilliseconds >= durationMs) break;») records −1 when no sample. Move per-finalist body into RaceProbe.Phase2Async(port,dMs,bMs,capAt,ct,delayFn,bwFn)
   (racetest compiles RaceProbe.cs); racetest: fake delay [100,110,120] @700 ms + bw honouring duration, cap 1500 → Total 3 Ok 3; SOCKS stub with slow connect → [−1].
   Mutants (racemutants.ps1): phase2-drops-delay-on-timeout, phase2-bw-ignores-cap; wiring check RaceAsync calls RaceProbe.Phase2Async.
   Q1 post-disconnect stage-1 0/8: (a) FreeProbe.HandshakeAsync records failure kind per dial (dns / route / refused / timeout / tls from SocketErrorCode / IOException)
   and the stage-1 line prints counts (freetest + mutant handshake-kind-collapsed); (b) manual ConnectOnce (MainForm ~1141) runs
   TunTeardown.WaitReadyAsync(NetFix.Ready, ReadyBeforeRaceMs, ReadyGapMs, token) when the last teardown ended < 10 s ago (new Tunnel.LastTeardownAt stamped at the end of
   Teardown), bounded and logged in Persian (Err.NetNotReady if not ready); wiring check + mutant manual-connect-no-ready-gate. NO stage-1 retry.
6. CI: shard build-test (build once → parallel GUI shards), unit-race + unit-pro matrix shards (disjoint, deterministic), arm64/universal in parallel where possible, suite-report merges shards and checks the SAME step count (48/49) and mutant totals;
   workflowtest.ps1 checks union = full list and shards disjoint; actions/cache (NuGet, Go, engine downloads; sha256 Pin kept after restore); concurrency group cancel-in-progress; report old vs new timings
   (old 51383072680: build-test 60, unit-race 51, unit-pro 42, unit-stab 23, arm64 11 min). Parallel mutants inside one shard: skip if unsafe (shared obj/), use more shards. — TODO
7. Deliver: zips x64/arm64/universal → /workspace/work/pro-panels-0.12.2/win-ui/ + SHA256SUMS.txt; HANDOFF STATUS LOG + this file; Android parity item: BPB picker + BPB exit (pending on Android).
Next steps in order (fresh agent): compile app (dotnet build src/app/RahVPN.csproj -p:EnableWindowsTargeting=true), protest checks + promutants for 1/2/4, items 5 (Q2/Q1),
UI polish (3) + tools/uishots.ps1 (real app, pro on, seeded id\bpb configs, shots of connect page BPB/Outline-BPB/Direct and «پنل‌ها») + before-shots via a temp branch with its own
shots-only workflow (not rahvpn.yml), CI sharding/caching (6), workflowtest, then ONE full CI, zips, HANDOFF/NEXT. Local work notes: /workspace/work/pro-panels-0.12.2/PLAN-ui-round.md.

## Update 2026-12-24 08:58 (agent ui-round-2)
- Items 1, 2, 4, Q1, Q2 implemented + tests + mutants (see HANDOFF STATUS LOG 08:58). BPB exit ports are now 10900/10901 (outline-bpb), 10902/10903
  (+ciadpi 10904, direct-bpb), aether 10905 + xray 10906 (WARP via BPB), xray 10907 (hybrid WARP via BPB), xray 10908 (hybrid up BPB).
- CI 51517426236 on 855cc08 = first full run; download gui-shots → ui-shots/app/*.png = before-polish shots.
- Next: UI polish of connect page + «پنل‌ها» (MainForm / ProPanels only), merge origin/feature/ci-speed-0.12.2 when its HANDOFF says ready (do NOT edit
  .github/workflows yourself), final full CI, zips x64/arm64/universal → /workspace/rahvpn/out/ with sha256.

## Update 2026-12-24 10:55 (agent ui-round-3)
- Toolchain: source /workspace/work/tools/env.sh (dotnet 8 + pwsh 7.4 linux-arm64). Run tests in a /tmp copy (JuiceFS is slow; another agent shares the CPU).
- Shots: branch tmp/ui-shots-0.12.2 (temp workflow; edit shots-refs.txt before=/after=<sha> and push → artifacts ui-shots-before / ui-shots-after with
  app/*.png + uitest/*.png + ui-test.log). Delete the branch at the end of the round.
- Done: before-shots, UI polish WIP (see HANDOFF 10:55). Next: after-shots + uitest on Windows via the temp workflow, merge origin/feature/ci-speed-0.12.2
  (clean textual merge checked; raise EXPECTED_MUTANTS_TOTAL in the ci-gate step by the mutants added since c1f1b01), ONE full CI, zips → /workspace/rahvpn/out/.

## Update 2026-12-24 11:30 (agent ui-round-3)
- UI polish done + after-shots (ui-shots/after/), ci-speed merged (33abbbd), EXPECTED_MUTANTS_TOTAL 1166. Next: full CI (no [skip ci]), zips → /workspace/rahvpn/out/.

## Update 2026-12-24 12:05 (agent ui-round-3)
- Full CI «RahVPN build and test» 51535381186 on ae44840 started (the one full run). If it fails: fix, push without [skip ci] again, rerun until green.
  Then zips x64 / arm64 / universal → /workspace/rahvpn/out/ + SHA256SUMS.txt, HANDOFF entry, delete branch tmp/ui-shots-0.12.2.

## Update 2026-12-24 11:25 (UI round DELIVERED)
- Full CI «RahVPN build and test» 51535381186 on code ae44840 GREEN, every job first attempt; ci-gate 1166/1166 mutants killed (pro 348, bpb 47, tel 63), suite-report 50/51 PASS (51st = report). Wall ≈25 min (old 51383072680 ≈73 min).
- Zips (sandbox /workspace/rahvpn/out/ + SHA256SUMS.txt):
  x64 c4629f8b09e866561bb412d741e0f6c2d7029e8127bcb340f945e5a756442cb4
  arm64 2afaef9314a6dbabb8fc4806077a0e1be39e17c3e9b90c6ad180421df663328a
  universal e558f1f2675c684267e4df9ab069a825d57731bbfc66ba3e5ece8b96e2103d69
- Next: owner field test (BPB picker on connect page, BPB as manual exit, 0-of-0 fix, wait after disconnect). Android parity (picker + BPB exit) still open. NOT verified: real BPB worker end to end.

## ROUND 2026-12-24 16:05 fast reconnect to warm backup (Windows; agent fast-reconnect) — keep this section current
Owner request 16:01: after a drop (engine / sing-box gone) or a stall (no data through the TUN) do NOT start a new full scan first; switch at once to the
warm backups of the last race, verify data (SOCKS, then TUN), only if all fail within a short bound → full scan. Chosen config / country / method: only
backups consistent with the choice. Network down → wait for network ready first, don't spend backups. Persian log with timings. Psiphon unchanged.
Design (code in WIP commit, see HANDOFF STATUS LOG):
- WarmPlan.Order: alive runner-ups of the race on the SAME network (max 2, not Psiphon / hybrid, kept running after the connect = Tunnel.Warm) →
  rotations of the free / BPB xray (ranked configs after the best, max 3; none for a chosen BPB config) → the same engine (last good endpoint, no scan).
  sing-box exit: same engine first. No-data (28 s) / route-cut reconnect: same engine not retried. No real warm backup → old path exactly as before.
- Bounds: SOCKS 5 s (8 s after a restart), TUN 12 s, whole chain 30 s counted from «network ready». All failed → [E152] log → AutoReconnect (full scan) under
  the existing auto-reconnect cap, else a clean disconnect with E152. Shares recovering / recCts / RecoveryBudget (3 per 5 min) with the engine recovery.
- User's choice: ChoiceKey snapshot at connect (mode, Psiphon country, methods.txt choices minus scan-time settings, chosen BPB config) must equal the key
  at the drop (WarmPlan.Usable), else no warm backup.
- Network gate: NetWatch.Down → wait for the link (state NoNetwork), then TunTeardown.WaitReadyAsync(NetFix.Ready) up to 3×10 s; only then the chain's clock starts.
Next steps (fresh agent): run racemutants «fast-*» (pwsh tools/racemutants.ps1 -Only <keys> in a /tmp copy), raise EXPECTED_MUTANTS_TOTAL in
.github/workflows/rahvpn.yml ci-gate by the number of new mutants (base 1166), push ONE commit without [skip ci], fix until green, zips → /workspace/rahvpn/out/.
NOT verified: real network (no Windows here); GUI engine-kill gate (≤ 5 s) must stay green in CI.

## Update 2026-12-24 17:45 (agent fast-reconnect)
- Local: racetest ALL OK, racemutants 277/277 killed (58 new fast-*), workflowtest ALL OK, app + uitest build OK. ci-gate EXPECTED_MUTANTS_TOTAL 1224.
- Full CI «RahVPN build and test» started on the commit after this line's commit (see HANDOFF STATUS LOG for the run id / result). If it fails: fix, push
  without [skip ci], rerun until green; then zips x64 / arm64 / universal → /workspace/rahvpn/out/ + SHA256SUMS.txt.

## Update 2026-12-24 18:00 (agent fast-reconnect-2) — ROUND DELIVERED
- Full CI 51595839519 on 9fee16c GREEN (attempt 2; attempt 1 = arm64 artifact-upload hang only). ci-gate 1224/1224 killed. Zips + SHA256SUMS.txt in
  /workspace/rahvpn/out/ (sha256 in HANDOFF STATUS LOG). App log version: 0.12.2+9fee16c.
- Next: owner field test on a real Windows network — kill sing-box / the engine / stall the tunnel and check the log lines «ترمیم با اتصال سریع بدون اسکن …»,
  «اتصال سریع به پشتیبان گرم i/n … وصل شد ✓», [E152] fallback to the full scan, and Wi-Fi off → «منتظر شبکه» without spending backups.
