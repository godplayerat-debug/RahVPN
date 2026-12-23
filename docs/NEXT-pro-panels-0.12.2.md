# NEXT — RahVPN pro-panels 0.12.2 (state at 2026-12-23 13:40 Tehran)

Read with docs/HANDOFF-pro-panels-0.12.2.md (Shared decisions + STATUS LOG) on both branches.

## Branches
- Windows: feature/pro-panels-0.12.2 (code 883a5a9 email field, quick zips run 51300085828 green).
- Android: feature/pro-panels-0.12.2-android — FINAL 2b7d4de (app code d10c4e1), full «RahVPN Android» 51346409371 + «RahVPN build and test» 51346240532 ALL GREEN; APKs in /workspace/work/pro-panels-0.12.2/android-final/ (see HANDOFF-pro-panels-0.12.2-android.md 17:55).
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

## Android update 2026-12-23 17:55 (Android agent)
- DONE: 3 owner features (manual BPB config choice, in-app config builder, full BPB panel settings incl. save) + BPB DNS/TUN fix (d10c4e1) + smoke WARP-exit flake fix; full CI green (see HANDOFF-pro-panels-0.12.2-android.md). Version in log 0.12.2+2b7d4de, versionCode 1112.
- Open: no real-device test of BPB mode / panel settings (owner does not field-test Android); branch not merged with the Windows branch; no tags/release.
