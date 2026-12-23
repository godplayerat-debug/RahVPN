# HANDOFF — Pro options + Panels (BPB) — ANDROID — branch feature/pro-panels-0.12.2-android

Branch created 2026-12-22 22:38 Tehran from feature/pro-panels-0.12.2 @ 13eee9a (= 0.12.0 release code, no Opera).
Scope: android/** and .github/workflows/android.yml only (Windows side = feature/pro-panels-0.12.2, other worker). Merged into
feature/pro-panels-0.12.2 at the end by the owner / last worker. Test build only: versionName 0.12.2, versionCode 1112; NO release, NO tags,
never main / notifications / README / Telegram. Git identity godplayerat-debug <godplayerat@gmail.com>; push via Git Data API.
Follows docs/HANDOFF-pro-panels-0.12.2.md «Shared decisions» (on feature/pro-panels-0.12.2 @ 22bbfd7) exactly; Android error codes E140–E145.

## STATUS LOG (newest first, Tehran +03:30)
- 2026-12-23 17:55 (Android agent, CI green): FINAL = 2b7d4de (app code = d10c4e1; only android/ci/smoke.sh changed since).
  d10c4e1 «RahVPN Android» 51334594289 failed ONLY at emulator-test: SPLIT_SITES_ONLY_NOT_VERIFIED, winner 104.28.196.78 vs ipify 104.28.196.77 =
  Cloudflare WARP gives every new flow its own egress inside 104.28.0.0/16 (same class as run 51316623417 SPLIT_APP_ONLY 104.28.195.105 vs
  104.28.227.106) — test flake, not the app. FIX smoke.sh same_exit(): exact match, except two WARP exits (104.28.*) match; empty never matches;
  used by TUNNEL/RECONNECT/all 5 SPLIT checks (app-bypass uses its negation). Built-in self-check at smoke start (8 cases, exits with
  SMOKE_SELFTEST_FAIL); 4 hand mutants of same_exit (any-match, always-equal, WARP never matches, no empty guard) all killed locally.
  e6b9c98 = same fix pushed as a quick APK build → runs cancelled (owner: no Android field test, no quick build). fcaa67f's message quoted the
  quick-build marker by mistake → quick build, cancelled; 2b7d4de (empty commit, clean message) + workflow_dispatch apk_only=false (an empty commit
  does not match the android.yml path filter).
  «RahVPN Android» 51346409371 (dispatch, 2b7d4de) = ALL GREEN: build ✓ (unit tests, xray -test, apkversion 0.12.2·1112), mutants 8/8 ✓, emulator-test ✓
  (SMOKE_FAIL=0: TUNNEL/RECONNECT/5 SPLIT/PSIPHON/GOOL/DIRECT/HYBRID/CANCEL/WATCHDOG/NOTIF/PRO_PANELS incl. the «انتخاب کانفیگ» choice block and the chosen-
  config connect with «بدون انتخاب خودکار»; OUTLINE_TUNNEL_NOT_VERIFIED = informational, as before), cycles before/after ✓. App log version 0.12.2+2b7d4de.
  «RahVPN build and test» 51346240532 (push, 2b7d4de) = ALL GREEN (unit-cf/-free/-go/-race/-stab, worker-test, build-test, windows-arm64/-universal, suite-report).
  APKs (artifact RahVPN-Android-apk of 51346409371, /workspace/work/pro-panels-0.12.2/android-final/):
  arm64-v8a 37715637 B a526e2a2fe631bfc0ee1c1d45e81693444266bac7f809a09dbea035d2120c69b, armeabi-v7a 37957123 B aa2ab1b7ed2c1b8d9672bdd3f202c3d05b782fca69c660d6aca163309399efcd,
  x86_64 40610956 B efe9d32f3e6abd4cbd7ccca6a137b2b9db08075a64e1b0e2c2ba3c9972e3f8b8, universal 113235324 B 2cf8f7e2a8c8e1cade6e400a4f79bbe8abbe809caf0b242845185b8f840384ea.
  Windows field log 2e8a579 (BPB connects, TUN 0/3, DNS no, Cloudflare targets time out): Android already covered by d10c4e1 (BPB engine answers
  port-53 DNS via DoH 8.8.8.8 through the tunnel, other UDP blocked, TUN check accepts a 204 by name / via SOCKS when the CF trace fails).
  NOT verified live: real phone + real BPB panel (system DNS/browsing through the TUN with Trojan configs, the 204 TUN check, panel-settings save
  on a real Workers KV). Owner does not field-test Android.
- 2026-12-23 16:10 (Android agent, final): BPB SYSTEM TRAFFIC THROUGH THE TUN (owner field log 15:47 on Windows 2e8a579: engine + in-method e2e OK,
  TUN 0/3 + «DNS نه» → E203; Windows fix = docs/HANDOFF-pro-panels-0.12.2.md shared decision 16:00, followed here). Android path checked:
  (a) routing loop: NOT present — the app and its engine processes (xray) are excluded with addDisallowedApplication(packageName), so the xray
  outbound sockets and its server-name lookups (*.workers.dev, clean IPs/domains; system resolver of the excluded app) never enter the TUN.
  (b) DNS: PRESENT. The TUN gives the system DNS 1.1.1.1 (plain UDP/53) → hev-socks5-tunnel → SOCKS5 UDP → the BPB engine xray → balancer of the
  user's BPB configs. worker.js v5.1.1: Trojan has NO UDP («unsupported command, only TCP (CONNECT) is allowed»), VLESS only UDP to port 53 (the
  worker's own DoH to cloudflare-dns.com); every other UDP (QUIC) fails on both. With Trojan configs in the balancer the phone had no DNS at all.
  Reproduced offline (workerd + bundled worker.js with REAL outbound sockets for non-Cloudflare hosts, xray 25.5.16, SOCKS5 UDP ASSOCIATE like hev):
  old trojan engine = UDP DNS «no answer (8 s)», TCP 204 OK. FIX (FreeConfig.engineConfig(…, bpb = true), only for «کانفیگ‌های BPB», Engines passes
  bpb; «کانفیگ رایگان» unchanged): dns {servers [https://8.8.8.8/dns-query], queryStrategy UseIPv4, tag dns-q}; outbounds + {protocol dns, tag
  dns-out} + {blackhole, tag block}; rules: socks-in port 53 (TCP+UDP) → dns-out, dns-q → balancer «free» (DoH through the tunnel; 8.8.8.8 because a
  Worker cannot open sockets to Cloudflare IPs = BPB's own remoteDNS default), socks-in UDP → block (QUIC falls back to TCP at once), then
  socks-in → balancer. Same offline rig after the fix: trojan AND vless engine → UDP DNS to 1.1.1.1:53 answered (≈ 50 ms) and to 8.8.4.4:53
  (≈ 15 ms), TCP 204 OK; xray -test OK for all generated configs (new bpb-engine-dns.json + bpb-engine / -real / builder configs now with bpb).
  (c) TUN check (verifyTunnel): the Cloudflare trace through BPB only answers via the panel's Proxy IP (slow / dead → the «CF» exit case). New
  BpbVerify (= Windows TunCheck BPB): when no trace came, BPB accepts a non-Cloudflare 204 — first GET http://www.gstatic.com/generate_204 BY NAME on
  the VPN network (proves DNS inside the tunnel), else a SOCKS 204 through the engine (same condition as the existing SOCKS-trace fallback);
  exit = the engine trace if it had an IP, else «CF». Log «تونل تأیید شد (BPB: …)». Android has no «Psiphon» label on this check (Windows-only bug).
  Health probe (LinkHealth) already falls back to a gstatic 204 → unchanged.
  Tests: BpbProTest.bpbEngineDnsThroughTunnel + bpbTunVerify204, FreeConfigTest wiring string updated; dbgmutants +13 (8 DNS: bpb-engine-dns-not-wired,
  bpb-dns-cloudflare, bpb-dns-direct, bpb-dns-udp-only, bpb-udp-not-blocked, bpb-dns-rules-missing, bpb-dns-for-free-too, bpb-dns-outbounds-missing;
  5 verify: bpb-verify-socks-first / -no-socks / -trace-always-cf / -204-off / -204-any-code) → 11 killed locally, the 2 RahVpnService ones only
  compile in gradle (hev classes; killed by the source checks in bpbTunVerify204). Local unit tests 175, only PortTest.flagEmoji (local-only).
  NOT verified live: a real phone in «کانفیگ‌های BPB» (system DNS + browsing through the TUN, especially with Trojan configs; the 204 TUN check).
- 2026-12-23 15:52 (Android agent, final): CI run 2 on ecc0f84: «RahVPN Android» 51324130897 = build ✓, mutants 8/8 ✓ (no survivors, no Maven 429),
  emulator-test ✓ (incl. the scrolled «پنل‌ها» choice block; SPLIT_APP_ONLY_NOT_VERIFIED did not repeat), cycles (before) ✓, cycles (after) still
  running at push time; «RahVPN build and test» 51324130933: worker-test / unit-cf / unit-free / unit-go ✓, unit-stab ✗ = Windows stability timing
  check «REPRO: direct-internet probe returns at the first answer … old 3005 ms, new 2183 ms» on the hosted runner (Windows code, untouched by this
  branch) — runner timing, rerun on the final commit.
  BPB PANEL SETTINGS SAVE «200 but re-read shows old values» = OFFLINE HARNESS BUG, NOT the app and NOT the panel. worker.js v5.1.1 nn()
  (PUT /panel/update-settings): validate lr() → Promise.all([de(env, body) = merge body over KV proxySettings over defaults, per key list of 75 keys,
  + panelVersion "5.1.1", kv.put("proxySettings"); oe(body) = redeploy via api.cloudflare.com ONLY when one of vlUUID/trPass/securePath/proxyIpMode/
  proxyIPs/prefixes/fallback/dohUrl changed (se() compares EMBEDED_SETTINGS)]). GET /panel/settings = ue(): kv.get("proxySettings", {type:"json"}) and
  `if (t.panelVersion !== "5.1.1") t = de(env)` (= reset to defaults), returned as {...KV settings, ...EMBEDED_SETTINGS minus account keys}. The
  harness KV stub (main.js in /tmp/andwd and /workspace/work/bpbe2e) only parsed JSON for get(k, "json"), not get(k, {type:"json"}) → the worker got
  a STRING, panelVersion undefined → every GET rewrote proxySettings with the defaults (also why plain curl showed it). Real Workers KV accepts
  {type:"json"}. With the stub fixed (t === "json" || t?.type === "json"; copy /workspace/work/and/e2e/harness-main-fixed.js) curl PUT → GET
  shows the new values, and the APP code (BpbPanelApi.Session/read/save, /workspace/work/and/e2e/Api3.kt) round-trips cleanIPs/bypassIran/ports/
  fingerprint correctly → no app change needed (body = full proxySettings minus DERIVED, application/json, jwtToken cookie = what the panel expects).
  Real-panel notes: the 8 embedded keys above only change after BPB's own redeploy (needs the panel's stored apiToken; app already warns); Workers KV is
  eventually consistent (a re-read from another edge can lag up to ~60 s). RESET-SETTINGS 500 offline = harness only: an() always runs oe(null) =
  redeploy through api.cloudflare.com (blocked offline → "offline" is not JSON); on a real panel it resets KV to defaults and redeploys with
  proxyIpMode proxyip / proxyIPs [] / prefixes [] / fallback "" / dohUrl "" (keeps vlUUID, trPass, securePath → sub URL unchanged). Note: de() runs in
  parallel, so if the real redeploy fails the KV part is already reset while the app shows E150.
  COSMETIC FIX: BPB 400 «Validation Error» sends the panel's English label as field («Ports», «Clean IPs - Domains», …), not the key → the app showed
  «Ports (Ports)». BpbFields.errLabel(): known key → «label (key)», BPB label (all 25 names in worker.js v5.1.1, BpbFields.ERR_LABELS) → «Persian label
  (BPB name)», unknown → the name once. E.g. «پورت‌ها (Ports): At least one TLS port should be selected.». BpbProTest extended (real BPB body, unknown
  name, every BPB field name mapped); dbgmutants +3 (bpb-err-field-doubled / -no-persian / -key-ignored) → 3/3 killed locally (kmut.py); local unit
  tests 173 green (only PortTest.flagEmoji, local-only). Final commit + its CI ids: see the next entry / report.
- 2026-12-23 15:45 (Android agent): CI run 1 «RahVPN Android» 51316623417 (41605d0) = failure, fixed and pushed again (run 2 id in the next entry):
  build ✓ (unit tests incl. BpbProTest, xray -test OK for bpb-builder-frag / -plain / -scan + all older configs), cycles before ✓, mutants 5 of 8 ✓;
  (a) mutants (2/8): Maven Central 429 «Too Many Requests» while gradle resolved deps = infra, not code; (b) mutants (6/8): bpb-panel-no-creds +
  pro-ui-no-builder SURVIVED, (1/8): pro-scan-free-records SURVIVED → tests strengthened (deploy keeps vlUUID/trPass in the panel; all «پنل‌ها»
  buttons wired; the Free-pick check now really reaches stage 2); local runner also found bpb-why-not-scanwhy (string check now exact) and
  pro-chosen-never-gives-up (replacement did not compile → now «++misses >= 1_000_000»); (c) emulator-test: new choice block failed because
  uiautomator dumps only the visible part of «پنل‌ها» (rows are below the token box) → smoke now scrolls 3× and appends the dumps; the chosen-config
  connect check («بدون انتخاب خودکار», no stage 1, no xray left) PASSED; SPLIT_APP_ONLY_NOT_VERIFIED = WARP egress IP changed between the two
  connections (cloudflare_ip 104.28.195.105 vs winner 104.28.227.106) — unrelated to this change (split code untouched), rerun if it repeats.
  Local: 173 unit tests green (PortTest.flagEmoji local-only); fast mutant runner (kotlinc single-file, /workspace/work/and/kmut.py): 74/74 of the
  new block + 3 re-pointed killed or harness-only (MainActivity smart-cast across modules = compiles in gradle).
  OFFLINE END-TO-END (Android code, real BPB worker): the Windows worker's workerd 2026-12-17 harness (/workspace/work/bpbe2e, bundled worker.js
  v5.1.1, Cloudflare hosts refused → BPB retries via a slow «proxy IP») + Xray 25.5.16 + the app classes (/workspace/work/and/e2e/E2e.kt): all 8
  subscription links (4 vless + 4 trojan, real BPB format, pointed at the local worker, security none) and 4 builder links (vless/trojan, ed 2560/0,
  fragment 1-3/10-20/1-2 and 1-1/100-200/1-1) → engine Trace.viaSocks DE ≈ 1.54 s (worker never closes), gen204 5–40 ms, engine check DE ≈ 1.54 s,
  stage-2 FreeProbe.bpb DE ≈ 1.54 s → «E2E ALL OK (12 links)».
- 2026-12-23 15:20 (Android agent pro-final): FINAL CODE pushed WITHOUT [apk-only] / [skip ci] → full «RahVPN Android» (unit tests incl. new BpbProTest,
  xray -test of the new builder/fragment configs, 8 mutant shards, emulator smoke incl. the new choice block, cycles). Matches Windows «Shared decisions —
  pro features» + its UPDATE 14:50 (8c45bf9). What changed since 64a1866 (hang fix [apk-only]):
  (1) BPB connect path: Trace.viaSocks stops at a complete HTTP response (64a1866) — now covered by tests against a fake SOCKS server that NEVER closes
  (BPB v5.1.1 behaviour): returns in ms with Content-Length, 1.2 s fallback with a full warp= trace, partial = null. NEW (= Windows BpbCheckAsync /
  FreeProbe.BpbAsync): every BPB check (stage 2 AND the engine check) runs the Cloudflare trace (reachable through the worker only via BPB's proxy IP)
  and a non-Cloudflare GET http://www.gstatic.com/generate_204 at once; trace wins with its loc; a 204 alone passes after ≤ 2.5 s grace with exit
  «CF» (BpbPanel.WORKER_LOC, passes exitOk) and logs BpbPanel.PROXY_IP_SLOW. Stage-2 tries per BPB config 6 (Own.tries; Free 3). The lead «proxyIPs []
  breaks Cloudflare targets» checked: worker.js v5.1.1 replaces an empty proxyIPs with its public default (atob → bpb.yousef.isegaro.com), so the trace
  works but is slow / depends on that host — the 204 path removes the dependency; deploy keeps proxyIPs [] (same as Windows). E145 detail = BPB wording
  (scanWhy) + « (N کانفیگ)».
  (2) Email/token TODOs aligned with Windows: PERMISSIONS = workers_scripts:edit + workers_kv_storage:edit only (no account_settings), hint
  BpbPanel.TOKEN_HINT «توکن با دسترسی Workers Scripts و Workers KV (ویرایش)؛ ایمیل حساب کلادفلر را هم کنار توکن وارد کنید», label «ایمیل حساب Cloudflare
  (نام کاربری پنل BPB)», E141 «ایمیل حساب Cloudflare را وارد کنید (کنار توکن؛ همان نام کاربری پنل BPB)», no-account text «این توکن به هیچ حساب
  کلادفلری دسترسی ندارد». Configs dedupe = Windows AddConfigs: BpbChoice.serverKey (no #name, no path=, sorted, sni lower) replaces IN PLACE (the old
  «same SNI host replaces all» rule is gone: it deleted builder-made configs); «کانفیگ تازه‌ای پیدا نشد (مجموع N)».
  (3) Features (new BpbPro.kt; UI in MainActivity «پنل‌ها»): «انتخاب کانفیگ» list («خودکار (بهترین کانفیگ)» + one row per config «{name} • {proto}
  {addr}:{port} • ✓ loc ms (hh:mm) / ✗ why / آزمون نشده»), tap = «اتصال با این کانفیگ» / «آزمون» (BpbTester.test: staged pick of that link, 15 s floor,
  trace-or-204) / «تغییر نام» / «کپی لینک» / «حذف»; prefs bpb.chosen (ServerKey, "" = auto) + bpb.results (Windows line format). Mode.Bpb with a chosen
  config: no pick, xray with that link only, E145 «کانفیگ انتخاب‌شده جواب نداد» after 3 misses and ≥ 25 s, never another config. Every BPB pick records
  ok/fail per tried config. «ساخت کانفیگ» (BpbBuilder: vless/trojan, address/clean IP, port 1–65535 with TLS auto from port, SNI (empty → Host), Host,
  ws path (random /vl|tr/…), early data ?ed=, fp incl. none, ALPN, allowInsecure, fragment packets/length/interval, name; UUID / trojan pass from panel
  settings → stored panel uuid/trpass (NEW keys bpb.panel.uuid / .trpass, written by deploy) → a saved link) → E151 on bad values. fragment= honoured only
  in the BPB list: sockopt.dialerProxy → freedom.fragment outbound tagged «frag-<tag>». «تنظیمات پنل BPB» (BpbPanelApi): login /login/authenticate
  (jwtToken cookie sent by hand), GET panel/settings, form of all 90 editable BPB v5.1.1 keys by section (BpbFields = Shared decisions list, each checked against worker.js; unknown keys kept), PUT panel/update-settings
  without remoteDnsHost/upstreamParams/chainProxyParams/panelVersion, 400 → «label (field): messages», redeploy warning for vlUUID/trPass/securePath/
  proxyIpMode/proxyIPs/prefixes/fallback/dohUrl, then re-fetch of the (new) sub URL; reset-settings, update-warp, reset-password (≥ 8, upper+lower+digit,
  not the old), 401 → one re-login. Errors E149 ورود / E150 ذخیره / E151 ساخت کانفیگ.
  Tests: BpbProTest (18 tests: Trace.complete/bodyDone + never-closing SOCKS, gen204 + trace-or-204, tries, scanFloor/scanWhy, serverKey, choice/results/
  rename/delete, pick results, builder + rejects, fragment engine/scan configs → RAH_XRAY_CFGOUT, panel API with a fake panel, session re-login, settings
  form vs worker.js keys, E149–E151) + BpbPanelTest updated → local 173 tests green (only PortTest.flagEmoji, known local-only). dbgmutants.txt: 3 old
  patterns re-pointed + 74 new «0.12.2 final» mutants (347 total, 8 shards); BpbProTest added to dbgmutants.sh RUN. smoke.sh PRO block: new email label,
  no «Account Settings», test hook TEST_BPB (debug only) stores 2 TEST-NET configs + chosen → «انتخاب کانفیگ» / «خودکار (بهترین کانفیگ)» / rows /
  «آزمون نشده» / «ساخت کانفیگ» present; chosen config connects with «بدون انتخاب خودکار» and no stage 1; no xray left after disconnect.
  NOT verified live: a real BPB panel + real Cloudflare from an Android device (owner field test), the panel-settings dialogs on a device.
- 2026-12-23 13:16: QUICK TEST BUILD DONE — commit a46f260 ([apk-only]); «RahVPN Android» run 51300309840 = success (build job only:
  assembleRelease + Verify APK incl. release signer / apkversion 0.12.2·1112 / apkmanifest / apkengines; mutants, emulator-test, cycles
  SKIPPED by design). «RahVPN build and test» 51300309914 not waited for (owner). APKs (artifact RahVPN-Android-apk) sha256:
  arm64-v8a 4a53a2ba8e42086aa570240f4d28944453c0a56a51412bd9f0b9de1d3ce19f7a, armeabi-v7a 5cc2c204d275c1d6fedb97409bba1c9827f008ba335738088a48d87e531d361c,
  x86_64 9147610aa507c2d15b78d20d3e9a0bd7528ad63d82db242307770bdd8131750e, universal da6099a8c0d043738a8ed11b7094ad00ed15b2d5d03d7a73c61059091db7ba7c.
  Not verified live: the email field on a device, a real cfut_ token end to end (verify → deploy → panel login with the typed email).
- 2026-12-23 13:20: cfut_ EMAIL FIX (owner: «فقط ایمیل کنار توکن داشته باشه»). Cloudflare account-owned tokens (cfut_…) cannot carry
  User Details: Read → GET /user = 9109, so 0.12.2 stopped at E141. Now: «پنل‌ها» has an email field (label «ایمیل حساب کلادفلر (نام کاربری
  پنل BPB)», hint «ایمیل حساب Cloudflare») right under the token field; BpbCloud.verify(h, token, email): token shape → typed email
  (trim+lowercase) must be email-like (@ + a dot after it, no spaces) else E141 «ایمیل حساب Cloudflare را وارد کنید» BEFORE any network →
  /user/tokens/verify → /accounts → GET /user ONLY when the email field is empty (prefill; BpbCloud.userEmail, any failure = null, never
  blocks — empty + no /user email = same E141 text). Stored as cf.email (= BPB panel username) as before. user_details removed from
  PERMISSIONS / token-create link / Persian help line; E141 title now «حساب یا ایمیل کلادفلر پذیرفته نشد». Psiphon / pro OFF unchanged.
  Tests: BpbPanelTest updated (cfut fake /user=9109 + typed email → OK and /user not called; typed beats /user; empty → prefill; empty +
  9109/no-email → E141; bad email → E141 with no request; emailShape) — 14/14 green LOCALLY (kotlinc runner). dbgmutants.txt 0.12.2 block:
  dropped bpb-token-no-user-details/old bpb-email-optional/old bpb-email-case, added 8 (bpb-token-asks-user-details, bpb-email-optional,
  bpb-email-case, bpb-email-shape-loose, bpb-typed-email-ignored, bpb-requires-user-again, bpb-bad-email-sent, bpb-user-overrides-typed)
  → 8/8 killed LOCALLY (kmut.py). smoke.sh PRO block: + email label present, no «User Details» on the panels page.
  android.yml: new quick switch «[apk-only]» in the commit message (or workflow_dispatch apk_only) = only the 4 signed release APKs
  (no unit tests / xray cfg check / mutation steps / debug APK / mutant shards / emulator / cycles); full suite unchanged otherwise.
  Owner (2026-12-23 13:04): this small fix ships as a quick test build — pushed WITH [apk-only].
  TODO for the final version (push WITHOUT [apk-only]): full CI — testReleaseUnitTest incl. new BpbPanelTest, all 8 mutant shards
  (new BPB email mutants), emulator smoke (new email-field check) and cycles; «RahVPN build and test» too. EMULATOR SUITE NOT RUN FOR THIS CHANGE.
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
