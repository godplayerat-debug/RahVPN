# NEXT — RahVPN pro-panels 0.12.2 (state at 2026-12-23 13:40 Tehran)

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
