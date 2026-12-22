# HANDOFF — Pro options + Panels (BPB) — branch feature/pro-panels-0.12.2

Created 2026-12-22 22:27 Tehran (+03:30). Base = feature/android-0.12.0 head (= 0.12.0 release code: Windows 0f5f22e content, Android ea4ffcd).
STATUS: NOTHING IMPLEMENTED YET. Only this file exists. Next agent starts here.

## Owner request (2026-12-22, verbatim intent)
1. Drop Opera. The Opera work (feature/opera-exit-0.12.1, green c873a04) is ABANDONED — do not merge it; this branch is based on 0.12.0 without Opera.
2. Settings: add an on/off switch «گزینه‌های حرفه‌ای» (default OFF). OFF = app exactly as 0.12.0.
3. ON = a new section «پنل‌ها» is added; user switches between the main screen and «پنل‌ها» by swiping left/right (Android ViewPager2/TabLayout style) or by tapping the section icon (both platforms; Windows: clickable icon tabs).
4. «پنل‌ها» supports BPB panel (bia-pain-bache / BPB-Worker-Panel, GPL-3.0) + Cloudflare token:
   a. First asks the user for a Cloudflare API token (account token with Workers Scripts/KV/D1 edit + Account read; verify with /user/tokens/verify, list accounts).
   b. After the Cloudflare account is accepted, a «ساخت پنل BPB» option appears: deploy the BPB worker to the user's account via Cloudflare API (upload script, KV binding, workers.dev subdomain, set UUID/TR password), show panel URL + password.
   c. A new mode «کانفیگ‌های BPB» is added to the modes list; the user can add new configs (fetch subscription from their BPB panel or paste) whenever they want.
5. Both Windows and Android. TEST BUILD ONLY: version 0.12.2-test (Android versionCode 1112), NO release, NO tags, never touch main / notifications / README / Telegram.

## Rules (from earlier HANDOFFs, still apply)
- Git identity godplayerat-debug <godplayerat@gmail.com>. git over https is blocked in sandbox → push via GitHub Git Data API.
- Every feature needs tests + mutants (Windows tools/*test + *mutants.ps1, Android dbgmutants.txt block); CI «RahVPN build and test» and «RahVPN Android» must be green. Engine-kill gate / bpbtest timing flakes: rerun failed jobs once.
- Psiphon behaviour unchanged. New error codes continue after E133 (E134–E136 were used only by the abandoned Opera branch; reuse is fine).
- Deliver: Windows x64/arm64/universal zips + 4 APKs with SHA256, Persian changelog docs/CHANGELOG-0.12.2.fa.md.
- Owner should rotate GitHub token, Telegram bot token and 3x-ui panel password (they were pasted in chat).

## STATUS LOG (newest first)
- 2026-12-22 22:27: branch + this file created. Estimate 6–10 h. Nothing else done.
