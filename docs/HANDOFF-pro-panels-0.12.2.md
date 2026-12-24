# HANDOFF — Pro options + Panels (BPB) — branch feature/pro-panels-0.12.2

Created 2026-12-22 22:27 Tehran (+03:30). Base = feature/android-0.12.0 head (= 0.12.0 release code: Windows 0f5f22e content, Android ea4ffcd).
STATUS (2026-12-24 18:00): fast reconnect to warm backup round DELIVERED — Windows 0.12.2+9fee16c, full CI 51595839519 GREEN (attempt 2: only windows-arm64 rerun after an artifact-upload hang), zips in /workspace/rahvpn/out/ (sha256 in STATUS LOG). See NEXT «ROUND 2026-12-24 16:05». Next: owner field test (fast reconnect + BPB stage 2); Android still open.

## Shared decisions (Windows worker, 2026-12-22 22:40; Android agent: follow these exactly)
Work split (owner, 22:35): Windows side (src/, tools/, licenses/, .github/workflows/rahvpn.yml, root docs) on THIS branch; Android (android/**,
.github/workflows/android.yml) on feature/pro-panels-0.12.2-android, merged into this branch at the end. Windows deliverable = x64/arm64/universal zips only.

### BPB panel pin
- 2026-12-23 15:40 (Windows): FULL CI 51317857865 on 2e8a579 GREEN (all jobs; unit-pro 240 checks, 184 mutants killed). Zips delivered to owner: x64 e0245b3a06eddfef3f16d5e535db3f051e27ed58ca27b3c0e8d5ed6c73cfcecb, arm64 8d2574ae85f55ff977fcb162fd4f719d17552b4d9be1ef90e27c5061185db64b, universal 1cd4f9dbb13599979ce6bd65a90d438526b8097cb61a69038a84460e05b32eb5. Awaiting owner field test (BPB connect, manual pick, builder, panel settings).
- bia-pain-bache/BPB-Worker-Panel **v5.1.1** (GPL-3.0), asset `worker.js`, 404293 bytes,
  sha256 `5f411c31573542a609d5172a3d2230cd8c84e709166e68dfe7211504d7634598`
  (https://github.com/bia-pain-bache/BPB-Worker-Panel/releases/download/v5.1.1/worker.js). The file is BUNDLED (not downloaded at runtime:
  GitHub is often blocked in Iran). Windows: src/app/bpb/worker.js as EmbeddedResource `Rah.bpb.worker.js`; Android: assets/bpb/worker.js.
  A unit test checks the bundled file's sha256 == pin. Licence: licenses/BPB-Worker-Panel-LICENSE.txt (GPL-3.0) + BPB-Worker-Panel-NOTICE.md
  (Android: assets/licenses/BPB-Worker-Panel.LICENSE-GPL-3.0.txt + .NOTICE.md, SOURCES.md entry).
- v5 has NO env vars (UUID / TR_PASS env => the worker throws). Settings are embedded as a JS prefix, exactly like BPB-Wizard v3 (internal/script.go):
  `// <email>\n// <UTC timestamp>\n// @ts-nocheck\n<junk vars>\nconst EMBEDED_SETTINGS = <json>;<worker.js>`
  json keys in this order: accID, accEmail, apiToken, vlUUID, trPass, securePath, proxyIpMode ("proxyip"), proxyIPs ([]), prefixes ([]),
  fallback (""), dohUrl (""), mainDomain ("<worker>.<sub>.workers.dev"). Junk = 50–150 lines `let __v_<rand>_<i> = <n>;` (wizard does this to
  vary the script hash). NOTE: BPB embeds the user's API token in the script (BPB design: the panel redeploys itself on settings changes) — say so in the UI.
- Generators: vlUUID = random UUID v4; trPass = 16–32 chars of `A-Za-z0-9!@$&*_-+;:,.`; securePath = 16–32 chars of `A-Za-z0-9-_`;
  worker name = `rah-bpb-` + 8 chars `a-z0-9`; panel password = 14 chars, at least one upper, lower, digit (A-Za-z0-9 only);
  new workers.dev subdomain (only if the account has none) = `rah` + 12 chars `a-z0-9`.

### Cloudflare token
- Required permissions: Account → **Workers Scripts: Edit**, Account → **Workers KV Storage: Edit**, Account → **Account Settings: Read**,
  User → **User Details: Read** (email = BPB panel username). Token-create link shown in the UI (BPB-Wizard style):
  `https://dash.cloudflare.com/profile/api-tokens?permissionGroupKeys=[{"key":"workers_scripts","type":"edit"},{"key":"workers_kv_storage","type":"edit"},{"key":"account_settings","type":"read"},{"key":"user_details","type":"read"}]&accountId=*&zoneId=all&name=RahVPN-BPB` (query URL-encoded).
  **UPDATE 2026-12-23 13:20 (owner decision «فقط ایمیل کنار توکن داشته باشه»; supersedes User Details below):** Cloudflare ACCOUNT-owned tokens
  (dash.cloudflare.com/<accountId>/api-tokens, prefix `cfut_`) cannot carry User → User Details: Read: verify = active, /accounts + Workers/KV work,
  but `GET /user` → 9109 Unauthorized (owner verified live). So: «پنل‌ها» has an EMAIL field right under the token field (Windows TextBox `cfEmail`);
  the user types it with the token. `GET /user` is NOT required: it is called only when the email field is empty, only to prefill it, and its
  failure never blocks. Email is trimmed + lower-cased (BPB v5.1.1 compares lower-cased; accEmail is only the panel login username) and must look
  like an email (one @ with text before it, a dot after it not right after @ and not last, no spaces) else **E135 «ایمیل حساب Cloudflare را وارد کنید
  (کنار توکن؛ همان نام کاربری پنل BPB)»** (BpbPanel.EmailMissing). Stored as cf.email (unchanged). Token link + help text: NO user_details
  (BpbPanel.Permissions = workers_scripts:edit, workers_kv_storage:edit). Windows: BpbPanel.VerifyAsync(io, token, email, ct) → Verified{Email, Prefilled}.
  Android must do the same (E141 = its E135).
  UPDATE 23:50: the link carries only workers_scripts:edit, workers_kv_storage:edit, user_details:read (BpbPanel.Permissions; account_settings key not verified as a valid permissionGroupKey — /accounts works without it for account-scoped tokens).
- API base `https://api.cloudflare.com/client/v4`, header `Authorization: Bearer <token>`; every reply `{success, errors[{code,message}], result}`.
- Verify: `GET /user/tokens/verify` → result.status must be "active" (else E134). `GET /accounts` → result[].{id,name} (empty → E135).
  `GET /user` → result.email (fails / empty → E135 «دسترسی User Details: Read لازم است»). First account is selected; a chooser when >1.
- Deploy («ساخت پنل BPB»), account A, worker N:
  1. `GET /accounts/A/workers/subdomain` → result.subdomain; if it fails or is empty: `PUT /accounts/A/workers/subdomain` `{"subdomain":"rah…"}`.
  2. `POST /accounts/A/storage/kv/namespaces` `{"title":"N-kv"}` → result.id = K.
  3. `PUT /accounts/A/workers/scripts/N` multipart/form-data: part `metadata` (application/json)
     `{"main_module":"worker.js","compatibility_date":"<UTC yyyy-MM-dd>","compatibility_flags":["nodejs_compat"],"bindings":[{"type":"kv_namespace","name":"kv","namespace_id":"K"}]}`
     and part `worker.js` (filename worker.js, Content-Type `application/javascript+module`) = built script.
  4. `POST /accounts/A/workers/scripts/N/subdomain` `{"enabled":true}`.
  5. `PUT /accounts/A/storage/kv/namespaces/K/values/pwd` body = panel password (text/plain) → panel login works at once (username = email).
  Any failed step → E136 with the step name + Cloudflare's error message. Result:
  panel URL `https://N.<sub>.workers.dev/<securePath>/panel`, subscription URL `https://N.<sub>.workers.dev/<securePath>/sub/raw?app=xray`
  (plain or base64 vless/trojan links — parsed by the existing FreeConfig parser). A fresh workers.dev subdomain may need 1–5 min to resolve.
- Stored panel: Windows `%LOCALAPPDATA%\RahVPN\id\bpb\panel.txt` (key=value lines: name, account, email, host, path, password, kv, created);
  token `id\bpb\cf.txt` (cf.token, cf.account, cf.email). Android: same keys in SharedPreferences.

### Settings / modes
- `pro.enabled` (default false/0). Windows: `%LOCALAPPDATA%\RahVPN\pro.txt` line `pro.enabled=1`; Android: prefs boolean `pro.enabled`.
  OFF = exactly 0.12.0 (no tabs, no «پنل‌ها», no BPB chip; a saved BPB mode falls back to «خودکار»).
- Mode «کانفیگ‌های BPB»: appended to the Mode enum (Windows Mode.Bpb = 9; Android Mode.Bpb = 10, after Free). Manual only, never in Auto/Foreign.
  Runs like «کانفیگ رایگان» (same staged pick: handshake → real request through xray + non-IR exit → 256 KB, best + 3 warm backups) but the
  links come only from the user's saved BPB configs (Windows `id\bpb\configs.txt`, one link per line, dedup by FreeConfig.KeyOf; Android prefs
  `bpb.configs`). Own xray port **10898**, own history folder id/bpb. Country = any non-Iranian exit. TUN check = Psiphon rule (like Free).
- Adding configs (any time, from «پنل‌ها» and from the BPB mode row): «دریافت از پنل» (GET subscription URL of the saved panel, or a URL the user
  pastes) or «چسباندن کانفیگ» (vless:// trojan:// vmess:// ss:// lines or base64). Unsupported lines ignored; count reported.

### Verified offline (Windows worker, 00:45)
The script built by BpbPanel.BuildScript (pinned worker.js + settings block) was run under node 22 with a fake KV (cloudflare:sockets stubbed):
`/<securePath>/sub/raw?app=xray` → 200, base64 of 8 links (4 VLESS + 4 Trojan, ws+tls, port 443, random-case sni, fresh random ws path on
EVERY fetch); `/<securePath>/login/authenticate` with {username: email, password: KV pwd} → 200 «Successfully generated Auth token».
Consequence: dedupe of saved BPB configs uses a server key = link without #name and without `path=`, query sorted, `sni=` lower-cased;
a re-fetch REPLACES the old link of the same server (Windows BpbPanel.ServerKey / AddConfigs). Android should do the same.

### Error codes
Windows: E134 توکن کلادفلر پذیرفته نشد • E135 حساب/ایمیل کلادفلر خوانده نشد (دسترسی کم) • E136 ساخت پنل BPB ناموفق •
E137 دریافت اشتراک پنل BPB ناموفق • E138 هیچ کانفیگ BPB ذخیره نشده • E139 هیچ کانفیگ BPB جواب نداد. Android: E140–E145 in the same order.

### Persian UI strings (use verbatim)
- Settings switch: «گزینه‌های حرفه‌ای» — hint «بخش «پنل‌ها» و حالت «کانفیگ‌های BPB» (پیش‌فرض: خاموش)».
- Section/tab: «پنل‌ها»; main tab: «اتصال». Chip/mode: «کانفیگ‌های BPB»; Windows mode name «کانفیگ‌های BPB (پنل خودتان روی کلادفلر)».
- Token step (UPDATED 12-23): title «توکن API کلادفلر», hint «توکن با دسترسی Workers Scripts و Workers KV (ویرایش)؛ ایمیل حساب کلادفلر را هم کنار توکن وارد کنید»,
  email field label «ایمیل حساب Cloudflare (نام کاربری پنل BPB)» directly under the token box,
  link «ساخت توکن در کلادفلر», button «بررسی توکن», ok «حساب کلادفلر پذیرفته شد: {email}», button «حذف توکن».
- «ساخت پنل BPB» (button), progress «در حال ساخت پنل BPB… ({step})», done «پنل BPB ساخته شد», labels «نشانی پنل», «نام کاربری»,
  «رمز پنل», «نشانی اشتراک», buttons «کپی», «باز کردن پنل»; note «توکن کلادفلر داخل اسکریپت پنل ذخیره می‌شود (روش خود BPB)».
- Configs: «افزودن کانفیگ BPB», «دریافت از پنل», «چسباندن کانفیگ», «{n} کانفیگ تازه اضافه شد (مجموع {t})», «پاک کردن همهٔ کانفیگ‌های BPB»,
  connecting text «کانفیگ‌های BPB: آزمون کانفیگ‌های پنل شما…», mode note «کانفیگ‌های پنل BPB خودتان (روی حساب کلادفلر شما)؛ مستقیم نیست.»

## Shared decisions — pro features (Windows worker, 2026-12-23 14:05; Android agent: follow these exactly)
Owner request 13:4x: manual config choice, in-app config builder, full BPB panel settings — all inside «پنل‌ها» (pro switch ON only; OFF = 0.12.0).
Verified offline under node (bundled worker.js v5.1.1, fake KV, fetch stubbed): every API shape below.

### 1. Saved configs: choice, last result, rename, delete, test
- List stays `id\bpb\configs.txt` (Android prefs `bpb.configs`), one link per line, ServerKey dedupe (unchanged).
- Chosen config: `id\bpb\chosen.txt` = one line, the **ServerKey** of the chosen link (survives a re-fetch: BPB changes only the ws path); missing/empty = «خودکار».
  Android prefs string `bpb.chosen` ("" = خودکار). A chosen key no longer in the list counts as «خودکار».
- Last result per config: `id\bpb\results.txt` lines `ServerKey<TAB>ok|fail<TAB>ms<TAB>unixUtc<TAB>detail` (detail = exit loc for ok, reason for fail; no tabs/newlines).
  Android prefs string `bpb.results` (same lines, \n). Written by «آزمون» and by every Mode.Bpb pick (ok for the ranked, fail for the rest tested).
- Rename = rewrite the link's `#name` (Uri.EscapeDataString / Uri.encode of the new name); delete = remove the line (and clear chosen/result if it was that key).
- Test single («آزمون»): the same staged FreeConfigScan pick with given = [that link], budget BpbPanel.ScanFloor (≥ 15 s); result → results.txt.
- Mode «کانفیگ‌های BPB» with a chosen config: NO pick; xray engine with only that link (EngineConfig([link])) → the same post-pick trace check; failure = E139
  «کانفیگ انتخاب‌شده جواب نداد» (no silent fallback to other configs). خودکار = current best-pick (unchanged).
- Row text: `{name} • {proto} {address}:{port} • {last}` where last = «✓ {loc} {ms} ms ({hh:mm})» / «✗ {detail}» / «آزمون نشده».

### 2. Config builder («ساخت کانفیگ»)
- Fields (defaults from the stored panel / panel settings): protocol vless|trojan (vless); address (clean IP/domain, default panel host);
  port (443; list 443 8443 2053 2083 2087 2096 = TLS, 80 8080 8880 2052 2082 2086 2095 = no TLS — free number allowed 1–65535);
  TLS on/off (auto from port, user can override); SNI (panel host); host header (panel host); ws path (`/vl/<16 rand A-Za-z0-9>` or `/tr/…`;
  BPB only routes on the first segment vl|tr); early data (2560; 0 = off; written as `?ed=N` inside path, BPB style); fingerprint
  (chrome firefox safari ios android edge 360 qq random randomized, or none); ALPN (http/1.1 default; h2,http/1.1; none);
  allowInsecure off; fragment off|on with packets (tlshello|1-1|1-2|1-3|1-5), length (100-200), interval (1-1); name.
- UUID = panel vlUUID / trojan password = panel trPass: from the logged-in settings (body.proxySettings.vlUUID / trPass), else panel.txt keys
  `uuid` / `trpass` (NEW keys; DeployAsync now stores them), else taken from a saved BPB link of that protocol. None → E148.
- Link format (vless; trojan = `trojan://<%-escaped pass>@…` same query, no encryption):
  `vless://UUID@ADDR:PORT?encryption=none&type=ws&host=HOST&path=<%-escaped /vl/x?ed=2560>&security=tls|none[&sni=SNI&fp=FP&alpn=<%-escaped>]
  [&fragment=<packets>,<length>,<interval>]#<%-escaped name>`. IPv6 address in [ ].
- `fragment=` is honoured ONLY for links loaded from the BPB list (FreeConfig.Parse(line, bpbFragment:true)): xray outbound gets
  `streamSettings.sockopt.dialerProxy = "<tag>-frag"` + an extra `{"protocol":"freedom","settings":{"fragment":{"packets","length","interval"}},"tag":"<tag>-frag"}`
  (Xray v25.5.16 supports it). «کانفیگ رایگان» lists are unchanged (param ignored there).
- Save = AddConfigs (dedupe by ServerKey: same server+settings replaces). Also buttons «کپی لینک».

### 3. BPB panel settings («تنظیمات پنل BPB») — panel's own HTTP API (base = https://<host>/<securePath>)
- Login: `POST base/login/authenticate` JSON `{"username":<cf.email lower>,"password":<panel pwd>}` → 200 + `Set-Cookie: jwtToken=…` (24 h); 401 «Wrong Credentials.»
  All other calls send `Cookie: jwtToken=<v>`. Every reply = `{success,status,message,body}`.
- Read: `GET base/panel/settings` → body.proxySettings (all fields below), body.isPassSet; 401 = session expired → log in again once.
- Save: `PUT base/panel/update-settings` JSON = proxySettings as read, edited, WITHOUT the derived keys remoteDnsHost, upstreamParams, chainProxyParams, panelVersion
  (the web page doesn't send them; the worker recomputes). 200 ok; 400 «Validation Error» body = [{field, message[]}] → show field: messages.
  Changing vlUUID / trPass / securePath / proxyIpMode / proxyIPs / prefixes / fallback / dohUrl makes the worker REDEPLOY ITSELF via the CF API
  (PUT …/workers/scripts/<name>, token in its script) — after 200 store the new path/uuid/trpass in panel.txt (new securePath = new panel + sub URL).
- `POST base/panel/reset-settings` → defaults (confirm first). `POST base/panel/update-warp` → renew Warp accounts.
- Password: `POST base/panel/reset-password` JSON `{"password":new}` (with cookie) → 200, cookie cleared; store new password, log in again.
  App rule = BPB page rule: ≥ 8 chars, upper + lower + digit, not the old one.
- After every successful save/reset: re-fetch the subscription (FetchSubAsync on the (new) SubUrl) and refresh the list.
- Button «باز کردن پنل در مرورگر» (Panel.Url). Telegram bot settings of BPB are NOT shown (out of scope).
- Fields (key → Persian label; type): ── عمومی: remoteDNS «DNS راه دور» (text, DoH/DoT/TCP url, not Cloudflare); localDNS «DNS محلی» (text);
  antiSanctionDNS «DNS ضد تحریم»; fakeDNS «Fake DNS» (bool); enableIPv6 «IPv6» (bool); allowLANConnection «اتصال از شبکهٔ محلی» (bool);
  logLevel «سطح لاگ» (none|warning|error|info|debug); customDomain «دامنهٔ اختصاصی»; dohUrl «DoH زیرین»; securePath «مسیر پنل و اشتراک»;
  fallback «دامنهٔ جایگزین (fallback)»; protocols «پروتکل‌ها» (vless,trojan|vless|trojan); vlUUID «UUID پروتکل VLESS»; trPass «رمز Trojan»;
  upstreamProxy «پراکسی TCP بالادستی»; chainProxy «پراکسی زنجیره‌ای»; cleanIPs «IP / دامنهٔ تمیز» (lines); fingerprint «اثر انگشت TLS»;
  bestPingInterval «فاصلهٔ Best Ping (ثانیه)» (int); enableTFO «TCP Fast Open» (bool); ports «پورت‌ها» (int list; ≥ 1 TLS port).
  ── Proxy IP: proxyIpMode «روش» (proxyip|prefix «NAT64»); proxyIPs «Proxy IP / دامنه» (lines); prefixes «پیشوندهای NAT64» (lines).
  ── ECH: enableECH «ECH» (bool); echServerName «نام سرور ECH». ── CDN اختصاصی: customCdnAddrs «نشانی‌ها» (lines); customCdnHost «Host»; customCdnSni «SNI».
  ── فرگمنت: fragmentMode «حالت» (custom|low|medium|high|severe); fragmentPackets «بسته‌ها» (tlshello|1-1|1-2|1-3|1-5); fragmentLengthMin/Max «طول (کمینه/بیشینه)»;
  fragmentDelayMin/Max «تأخیر»; fragmentMaxSplitMin/Max «بیشینهٔ تکه» (ints).
  ── اشتراک‌ها: customSubs «اشتراک‌های خام بیرونی» (lines); customConfigs «کانفیگ‌های تکی» (lines); remoteSettings «نشانی تنظیمات راه دور».
  ── WARP: warpRemoteDNS «DNS راه دور WARP»; warpEndpoints «Endpointها» (lines); warpBestPingInterval «فاصلهٔ Best Ping WARP» (int);
  warpReservedBytes «Reserved Bytes» (bool); xrayUdpNoises «نویزهای UDP در Xray» (lines `type packet delay count`, type rand|base64|hex|array|str);
  knockerNoiseMode «نویز MahsaNG — حالت» (none|quic|random|hex); knockerNoiseCountMin/Max, knockerNoiseSizeMin/Max, knockerNoiseDelayMin/Max;
  amneziaNoiseCount, amneziaNoiseSizeMin/Max «نویز Amnezia» (ints).
  ── مسیریابی: bypassIran «دور زدن ایران», bypassChina, bypassRussia, bypassOpenAi «ChatGPT», bypassGoogleAi, bypassMicrosoft, bypassOracle,
  bypassDocker, bypassAdobe, bypassEpicGames, bypassIntel, bypassAmd, bypassNvidia, bypassAsus, bypassHp, bypassLenovo (bool);
  blockAds «مسدود: تبلیغات», blockPorn, blockUDP443 «QUIC», blockMalware, blockPhishing, blockCryptominers (bool);
  customBypassRules «IP / دامنهٔ مستقیم» (lines), customBlockRules «IP / دامنهٔ مسدود» (lines), customBypassSanctionRules «دامنه‌های ضد تحریم» (lines).
  Unknown keys returned by the panel are kept and sent back unchanged.

### 4. Error codes + strings
- Windows E146 «ورود به پنل BPB ناموفق» • E147 «ذخیرهٔ تنظیمات پنل BPB ناموفق» • E148 «ساخت کانفیگ ناموفق (مقدار نادرست)». Android E149–E151 same order.
- Persian: «انتخاب کانفیگ», «خودکار (بهترین کانفیگ)», «اتصال با این کانفیگ», «آزمون», «تغییر نام», «حذف», «آزمون نشده»,
  «ساخت کانفیگ», «پروتکل», «نشانی (IP تمیز یا دامنه)», «پورت», «TLS», «SNI», «Host», «مسیر ws», «Early data», «اثر انگشت», «ALPN», «فرگمنت»,
  «نام کانفیگ», «ذخیره در کانفیگ‌های BPB», «کپی لینک», «تنظیمات پنل BPB», «ورود به پنل», «دریافت تنظیمات», «ذخیرهٔ تنظیمات»,
  «بازگردانی تنظیمات پیش‌فرض», «تغییر رمز پنل», «تازه‌سازی حساب‌های Warp», «باز کردن پنل در مرورگر»,
  «تنظیمات ذخیره شد؛ کانفیگ‌ها دوباره دریافت شدند ({n})».

### UPDATE 2026-12-23 14:50 (Windows worker, implemented + verified; Android: please match)
- BPB connect check = Cloudflare trace OR non-Cloudflare 204, both at once (Windows FreeProbe.BpbAsync, Gen204Async; stage 2 AND the engine check):
  trace (www.cloudflare.com/cdn-cgi/trace, reached only through BPB's proxy IP) wins with its loc; if only `http://www.gstatic.com/generate_204`
  answers «204», wait ≤ 2.5 s more for the trace, else the config passes with exit **"CF"** (BpbPanel.WorkerLoc = the worker's Cloudflare egress;
  passes ExitOk). Engine connected on "CF" only → log BpbPanel.ProxyIpSlow («⚠ … Proxy IP دیگری بگذارید»). Stage-2 tries per BPB config = 6
  (BpbPanel.ProbeTries; Free stays 3). Reason (offline repro in workerd with the bundled worker.js, see STATUS LOG): with a slow/dead proxy IP the
  trace fails but the config itself works.
- Chosen config that never answers: E139 «کانفیگ انتخاب‌شده جواب نداد (…)» after ≥ 3 failed engine checks AND ≥ 25 s (BpbPanel.ChosenMisses / ChosenWaitSec).
- Fragment outbound tag = **`frag-<tag>`** (not `<tag>-frag`: the balancer / observatory selector «f-» is a prefix match and would pick `f-0-frag`).
- Builder link query order: `encryption=none&` (vless only) `type=ws&host=…&path=…&security=tls|none[&sni=…][&fp=…][&alpn=…][&allowInsecure=1][&fragment=p%2Cl%2Ci]#name`;
  empty SNI → Host; fp "none" = no fp=; IPv6 in [ ].
- Settings form: xrayUdpNoises is a LIST OF OBJECTS {type, packet, delay, count(number)} in the API; the form shows one per line «type packet delay count».
  BPB panel cookie is `Secure` → send `Cookie: jwtToken=…` by hand (Windows HttpClientHandler UseCookies=false). After password reset the panel clears the cookie.
- Results rows from a pick: stage-1 no answer → fail «دست‌دهی TCP/TLS جواب نداد»; stage 2 no answer → fail «از داخل Xray جواب نداد»; wrong exit → fail «خروجی XX»; ok → loc.

### UPDATE 2026-12-23 16:00 (Windows worker, BPB system-traffic fix; Android: please match)
Owner field log 15:47 (Windows 0.12.2+2e8a579, «کانفیگ‌های BPB», 4 tries, exit CF and exit DE/WAW): engine + in-method e2e OK, TUN up, then system
traffic 0/3 and «DNS نه» → E203. ROOT CAUSE: the TUN's system DNS = DoH to **1.1.1.1** through the method. A Cloudflare Worker cannot open a socket
to a Cloudflare IP; BPB v5.1.1 re-sends it to its proxy IP (another server) → TLS for 1.1.1.1 fails there (field: AuthenticationException /
timeout) → no name resolves inside the tunnel → every name target fails (SocketException). Reproduced offline in workerd with the bundled
worker.js: «DIAL 1.1.1.1:443 (refused) → retry → DIAL bpb.yousef.isegaro.com:443», while «8.8.8.8:443» and «www.gstatic.com:80» are dialed directly.
Decisions (both platforms, BPB mode only unless said):
- System DNS through the BPB engine = DoH **8.8.8.8** (Google; not a Cloudflare IP). Windows: SingBoxConfig.BpbRemoteDns. Android: whatever DNS the
  BPB VPN path sends through xray must not be 1.1.1.1/1.0.0.1 (or any Cloudflare IP) — use 8.8.8.8 (DoH or TCP).
- Server names of the engine xray (BPB and free configs: best + 3 warm backups, e.g. *.workers.dev, clean domains) are resolved OUTSIDE the TUN
  (Windows: sing-box DNS rule domain → dns-engine; SingBoxConfig.ServerDomains, FreeConfig.EngineHosts). Android: the app's own xray is excluded
  from the VPN (addDisallowedApplication) — check its resolver does not go through the tunnel.
- TUN / system check targets for BPB: www.cloudflare.com trace + www.gstatic.com 204 only (no https://1.1.1.1 — never answers via BPB).
  A trace passes with the Psiphon rule (not your own IP, not IR); a 204 **by name** (DNS through the tunnel answered) passes too (the worker's
  own egress, same as the engine check's «CF»). Windows: TunPath.Bpb, TunProbe.BpbTargets / TargetsFor, TunCheck.Accept.
- Log label of the system check = «BPB» (Free configs: «کانفیگ رایگان»), never «Psiphon» (TunCheck.Label).
- Ping of the BPB method: HEAD to **www.gstatic.com:80** (not 1.1.1.1:80, a Cloudflare IP) and at least **5 s** from its connect
  (RaceProbe.BpbPingHost / PingFloorMs / PingFloorWait) — it was always «اندازه‌گیری نشد».
- UDP: rejected in the TUN for BPB (the worker carries only VLESS DNS) so QUIC falls back to TCP at once (Candidate.UdpOk).
- «انتخاب کانفیگ» rows: two lines, top «{n}. {proto} {address}:{port}» (left-to-right, IPv6 in [ ], ends with … if still too long), bottom
  «✓ {exit} · {ms} ms · {HH:mm}» / «✗ {reason}» / «آزمون نشده» (green / red / dim); name + full link in a tooltip (Android: long-press or
  second text line). BpbPro.RowLines / RowTip. Lists / text boxes in the theme's colours (dark scrollbars), no horizontal scroll, nothing cut.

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
- 2026-12-24 18:00 (Windows, agent fast-reconnect-2): full CI «RahVPN build and test» **51595839519** on **9fee16c** GREEN, all 26 jobs (build-test, unit-go/race×5/cf/free/pro×5/stab×3,
  worker-test, gui×4, ci-gate, windows-arm64, windows-universal, suite-report). ci-gate: **1224 mutants killed = 1224**, 0 survivors (race 277 incl. 58 fast-*,
  pro 348, bpb 47, tel 63, …). Attempt 1: every test job green, windows-arm64 tests + GUI ARM connect + package green but actions/upload-artifact of the arm64
  zip hung ~13 min then failed and the job hit its 30-min timeout (cancelled, universal skipped) = infra flake, no code change → «re-run failed jobs» (attempt 2)
  green. Built version 0.12.2+9fee16c1993b47da20453436b0dd061b57b344cc (app log «نسخهٔ برنامه: 0.12.2+9fee16c»). Zips → /workspace/rahvpn/out/ + SHA256SUMS.txt:
  x64 RahVPN-0.12.2-test-Windows-x64.zip a15393c1c6e16bba2870b28e1106568e91303330a58c51c73fded339c8dcc836 (70591883 B);
  arm64 RahVPN-0.12.2-test-Windows-arm64.zip 00c06fe1fab3eafd4f2abcf7af7b7d99515003c3bb83f9bd39f288c1d3bce88d (67388807 B);
  universal RahVPN-0.12.2-test-Windows.zip 272cf1efb9b734375360f999c3a48ae7ae95dd37595c77712632837c3aac8be9 (134783285 B).
- 2026-12-24 18:20 (Windows, agent fast-reconnect): CI 51592487490 on 595992d: every job green except (1) unit-pro 0/5 — promutant eng-bpb-hosts-not-set
  SURVIVED: protest checks eng.Contains("ServerHosts = FreeConfig.EngineHosts(use);") and the new RotateWarm had the same text (x.ServerHosts = …(use)) →
  RotateWarm's list renamed «rot» (killed locally again, protest ALL PRO CHECKS OK); (2) gui (app) hybrid app test «Google through the TUN did not take
  the Google route» (google_204=000 once; hybrid path untouched by this round — hybrid candidates are never kept warm; same test 204 in 51535381186):
  treated as a runner flake, rerun by the new full run. GUI engine job: ENGINE_KILL recovered 1.52 s OK, dead tunnel repaired, sing-box kill reconnected.
  unit-race (race) green with the 58 fast-* mutants. Pushing the fix as a new full run (no [skip ci]).
- 2026-12-24 17:50 (Windows, agent fast-reconnect): full CI «RahVPN build and test» **51592487490** on code 595992d started (the one full run).
- 2026-12-24 17:25 (Windows, agent fast-reconnect): the network wait of the chain now runs on the UI thread (MainForm.OnUi; the chain itself runs off it and
  FastNetReadyAsync calls SetState). racetest ALL OK; full racemutants locally: **277/277 killed** (219 old + 58 fast-*, 798 s, 2 jobs).
  This commit = the ONE full «RahVPN build and test» run of the round (no [skip ci]).
- 2026-12-24 17:05 (Windows, agent fast-reconnect): local racemutants «fast-*» 58/58 killed (each by its own Fast.cs check); racemutants now copies
  tools/racetest/*.cs (P.cs + Fast.cs) into each mutant folder. ci-gate EXPECTED_MUTANTS_TOTAL 1166 → **1224** (race +58). workflowtest ALL OK,
  uitest + app build OK (Linux, EnableWindowsTargeting). Literal scan: no existing mutant pattern / wiring string lost by the edits.
  CHANGELOG-0.12.2.fa.md bullet added. Next: full racemutants (all 277) locally, then ONE full CI.
- 2026-12-24 16:45 (Windows, agent fast-reconnect): «اتصال سریع بدون اسکن به پشتیبان گرم» WIP — src/app/Rah/FastReconnect.cs (WarmPlan + FastReconnect),
  Engines.cs (Tunnel.Warm runner-ups kept running, Candidate.SetWarm / RotateWarm for free/BPB xray, WarmItems / PrepareWarm / WarmSocksAsync /
  StartTunForWarm / WarmTunPassesAsync / CommitWarm / RejectWarm, Dispose closes warm), MainForm.cs (FastAsync / FastNetReadyAsync / FastFailed /
  FastOrRace / ChoiceKey; RecoverEngine, NoDataReconnect, sing-box exit go through it), Errors.cs **E152** (E134–E139 + E146–E148 taken; Android
  E149–E151 → next free Windows code = E152 «اتصال سریع به پشتیبان گرم ناموفق»). Tests: tools/racetest/Fast.cs (44 checks, all OK locally);
  mutants: tools/racemutants.ps1 «fast-*» (57). App builds (dotnet 8 + EnableWindowsTargeting). Mutant run + ci-gate total: see next entry.
- 2026-12-24 11:25 (Windows, UI round DELIVERED): full CI 51535381186 on ae44840 GREEN (all jobs, first attempt; ci-gate 1166 mutants killed). Zips x64 c4629f8b…42cb4, arm64 2afaef93…3328a, universal e558f1f2…03d69 (full sha256 in NEXT). Temp branch tmp/ui-shots-0.12.2 deleted.
- 2026-12-24 12:05 (Windows, agent ui-round-3): local promutants for the 74 pro mutants added since c1f1b01: 73 killed, ui5-me-branch-swapped SURVIVED
  (the only Branch check set both exits to «bpb») → protest P5 «Outline runs outline.branch, Direct runs direct.branch» (psiphon / nat64) → killed.
  Windows temp run 51533326098 on 33abbbd: uitest UI TEST OK, uimutants panels-margins-uneven / panels-empty-hint-shown / list-mark-left /
  panels-rows-too-wide / list-one-line all killed. race q2-* / free q1-* / stab q1-* were killed locally by ui-round-2 (code unchanged since).
  This commit = the ONE full «RahVPN build and test» run of the round (no [skip ci]).
- 2026-12-24 11:30 (Windows, agent ui-round-3): after-shots (temp run 51532629749 on a4fc0ec) → /workspace/work/pro-panels-0.12.2/ui-shots/after/: «کانفیگ BPB»
  row now under the chips / after «راه خروج» and scrolls with the body (02–07), «پنل‌ها» rows x 16..362 (uitest: 5 rows, left 16 / right 16), no empty gap
  under «بررسی توکن», ● at the right edge; uitest on Windows UI TEST OK (3 new checks OK). MERGED origin/feature/ci-speed-0.12.2 (adec71f) → 33abbbd (textual
  merge clean). ci-gate EXPECTED_MUTANTS_TOTAL 1059 → 1166: counted the c1f1b01 logs (run 51383072680 test-logs*) the ci-gate way = 1059 = per-suite
  definition counts (pro 277, free 102, race 209, stab 56, ui 24 …); since then pro +71 (348), free +17 (119), race +10 (219), stab +6 (62), ui +3 (27).
  workflowtest + workflowmutants ALL OK locally; workflowtest now also checks each sharded call (pro 5, bpb 3, tel 2) has matrix legs 0..N-1 once, prints
  the SHARD lines and is gated by ci-gate (checked by hand: shard list [0..3] → FAIL). All 979 mutant patterns of pro/free/race/stab/ui/bpb/scan/cf/ws/
  latency present in the merged tree (AST check). protest ALL OK on the merged tree. Next: ONE full «RahVPN build and test».
- 2026-12-24 10:55 (Windows, agent ui-round-3, resumed after ui-round-2's quota ran out): local toolchain rebuilt (/workspace/work/tools: dotnet 8.0.428 +
  pwsh 7.4.6 linux-arm64; env in tools/env.sh). App compiles (EnableWindowsTargeting). Local net8 tests on 76acaff: protest, racetest, freetest, stabtest,
  cftest, cfgtest, scantest, pooltest, latencytest, teltest, tuntest, bpbtest ALL OK; wstest 4 FAIL = Windows path checks only (backslash / case-insensitive
  process paths; wstest + Warpscout/SingBoxConfig unchanged since c1f1b01, green on Windows CI) — not a regression. Pro mutants new since c1f1b01 (74) running locally.
  Before-shots: temp branch tmp/ui-shots-0.12.2 (own workflow .github/workflows/uishots-tmp.yml, NOT rahvpn.yml; builds the app at a ref, puts it into the
  RahVPN-Windows-x64-build artifact of run 51519368071, runs tools/uishots.ps1 + uitest) run 51530504359 → /workspace/work/pro-panels-0.12.2/ui-shots/before/.
  FOUND (before-shots 02/03/04/06/07): the connect page «کانفیگ BPB» row was never moved into the scrolling body (BuildBody move list) → drawn 100 px too high
  over the mode chips / «راه خروج», not scrolled, under the footer. UI polish (item 3) WIP: row moved into the body + theme repaint; «پنل‌ها» padding 8+8 /
  RowWidth page−32 (rows x 16..362, same margin both sides; was 16 / 40), empty status lines hidden, chosen ● at the right edge of config rows.
  Tests: protest P5 +2 checks (row in body, theme), P3 padding check updated; uitest +3 (mark right, even margins, no empty status line); mutants promutants
  +3 ui6-* (+3 re-pointed pp-*), uimutants +3 (panels-margins-uneven, panels-empty-hint-shown, list-mark-left) + panels-rows-too-wide re-pointed.
  Local: protest ALL OK, the 6 new/re-pointed pro mutants killed; uitest/uimutants need Windows (after-shots run next).
- 2026-12-24 08:58 (Windows, agent ui-round-2): head 855cc08, full CI «RahVPN build and test» 51517426236 started (first full run of the UI round;
  its GUI suite renders tools/uishots.ps1 → gui-shots/ui-shots/app = the «before polish» shots). Done + tested locally (dotnet 8 + pwsh 7.4 linux-arm64):
  item 1 BPB picker (BpbPro.PickItems/PickIndex/PickLog/ChosenFailLog, MainForm row, ProPanels raises ConfigsChanged), item 2 BPB exit (Methods.All/Shown/
  Effective/Branch, RoutePlan Bpb items, Engines BpbExit/RunExitAsync; ports moved to 10900–10908 because 10881 = CF front's ciadpi), item 4 WhereText,
  Q2 «0 از 0» (RaceProbe.Phase2Async keeps delay samples at the cap, bw capped to the time left, slow connect = 1 lost sample), Q1 (FreeProbe stage-1
  failure kinds + «علت جواب نگرفتن» in the stage-1 line; manual connect within 10 s of a teardown waits like the auto-reconnect: TunTeardown.RecentTeardown
  + MainForm.WaitAfterTeardownAsync). Tests: protest P5 (new), racetest/freetest/stabtest Q-checks; mutants killed locally: race q2-* 11/11, free q1-* 17/17,
  stab q1-* 6/6; pro ui5-/q1- (≈68) running locally. CI speed-ups (item 7) are done by another agent on feature/ci-speed-0.12.2 — merge before the final run.
  Still TODO: UI polish (item 6) from the before-shots, after-shots, final full CI, zips → /workspace/rahvpn/out/.
- 2026-12-23 21:20 (Windows worker pro-final-2): FINAL Windows build **c1f1b01** (code 87db9d3 + unit-pro timeout). Full «RahVPN build and test» **51383072680** (https://github.com/godplayerat-debug/RahVPN/actions/runs/51383072680) GREEN
  (all jobs: build-test incl. GUI suite / engine-kill gate, unit-race, unit-pro, unit-stab, unit-cf, unit-free, unit-go, worker-test, windows-arm64, windows-universal, suite-report).
  Version 0.12.2+c1f1b01. Zips (/workspace/work/pro-panels-0.12.2/win-final/):
  x64 RahVPN-0.12.2-test-Windows-x64.zip 49890fa1888aa6d012b830052136fe63e978e3084b73937e830d966883274345 (70580869 B),
  arm64 RahVPN-0.12.2-test-Windows-arm64.zip b1080013af58d412500df42462764fedee9fc40e5ed689947b4ae6e2a622ebb0 (67377793 B),
  universal RahVPN-0.12.2-test-Windows.zip 8db0213ca08348905598c3a24066c46d46c1696d94a95a8bad3e0f71206a75ae (134755491 B); all three unzip -t OK,
  VPN-Engine-v8.exe in each (x64, arm64, universal x64+arm64) carries 0.12.2+c1f1b01bdd786ed715ef067455e5b92bb2af26f8. SHA256SUMS.txt beside them.
  CI results 51383072680: build-test ✓ 60 min (GUI suite; engine-kill gate: routes gone 0.29 s ≤ 1.5, connected again 1.96 s ≤ 5; first attempt, no rerun),
  unit-pro ✓ 42 min (ALL PRO CHECKS OK, ALL 277 PRO MUTANTS KILLED — the 75/70 min timeout held), unit-stab ✓ 23 min (stability / latency / UI mutants all killed),
  unit-race ✓ 51 min, unit-cf ✓, unit-free ✓, unit-go ✓, worker-test ✓, windows-arm64 ✓ 11 min, windows-universal ✓, suite-report ✓ (48/49 steps PASS, the 49th
  is the report step itself; 1059 mutant lines killed, 0 problems). Informational, not enforced: GUI BREAK_TESTS net_break=False (firewall-blocked engines
  did not show E301–E305 within 120 s), same as the earlier green run 51317857865 on 2e8a579.
  What 87db9d3 changes (owner field log 18:10–18:28 on 0b4965a, /workspace/work/fieldlogs/user-log-1810-0b4965a.txt):
  (1) stage-2 failure reasons: FreeProbe.SocksGetAsync / Fail («!code») / WhyText / FreeConfigScan.WhySummary — socks (nothing on the local scan port; a local
  connect not done = socks even on timeout, Windows retries a refused one ≈2 s), xray (SOCKS method / CONNECT refused), closed (server closed without an answer),
  timeout, http NNN (a non-200 status line ends the read at once: a BPB worker keeps the socket open). Log line «   علت جواب نگرفتن مرحلهٔ ۲: n× …» (not for
  probes cut by the early stop with enough configs: enoughStop) and the «انتخاب کانفیگ» row «از داخل Xray جواب نداد (…)». Free mode gets the same line.
  (2) FreeProbe.BpbProbeAsync for BPB stage 2 / «آزمون»: BpbAsync(trace ∥ 204) — the gstatic 204 alone passes (exit «CF» after ≤ 2.5 s grace), trace adds the
  country; both failing → «!204:<code>|trace:<code>». Engine check after the pick unchanged (BpbCheckAsync).
  (3) BPB scan SOCKS range from **46600** (BpbPanel.ScanBasePort, FreeConfigScan.Io.ScanBase; free stays 46100); FreeConfig.PickScanBase(want, count, free):
  first range whose ports are all bindable, steps of 64, 6 tries, else want; log «پورت‌های اسکن A… گرفته بود؛ اسکن روی B…». Ranges never overlap (tested
  with all 6 moved ranges × 48 ports); BPB-Warp-Scanner bases 31080/33080/36080/38080/41080/43080/51080/53080 (≤ 1000 ports) are clear of 46100–46967.
  (4) RaceProbe.BpbBwTargets / BwTargetsFor(bpb): BPB stage-3 download and race phase-2 bandwidth without speed.cloudflare.com (proof.ovh.net, speedtest.tele2.net).
  (5) SuspendWatch (RaceJudge.cs; GetTickCount64 − QueryUnbiasedInterruptTime, injectable clocks): the race loop logs «⚠ رایانه حدود N ثانیه در خواب (Sleep) یا تعلیق
  بود؛ …» once per new sleep ≥ 5 s, before E102. (6) MainForm.LogAt / StampedLog: every engine / connect / repair / teardown IProgress stamps the line when reported
  (was Progress<string>(Log) = stamped when the UI thread ran it). (7) TunCheck Trace.ProbeAsync: a read ended by the timeout's socket close with 0 bytes
  (Linux; Windows throws) is the timeout, never a cut trace taken as an answer (made the P2 «cut trace» check flaky on linux; no mutant: equivalent on Windows).
  Tests: tools/protest/P4.cs (fake SOCKS BadSocks per failure reason, BPB 204-only pass REPRO, real-probe stage 2 → log + row, early stop, PickScanBase, ranges,
  busy-port move of config/probes/download/log, BpbBwTargets, SuspendWatch fake clocks, Engines / MainForm wiring); P2 engine wiring check updated; protest.csproj
  -p:JudgeSrc. promutants.ps1 +50 (scan 26, fc 5, bpb 2, race 2, judge 4, eng 5, mf 6) and eng-trace-only / scan-gen204-any-status re-pointed (236 total by the local count; CI unit-pro 51383072680 printed «ALL 277 PRO MUTANTS KILLED» — difference not reconciled);
  freemutants trace-waits-for-close / stage2-no-early-stop re-pointed. unit-pro timeouts 75/70 min (CI 51373757312 on 87db9d3: step timed out at 35 min with
  every mutant so far killed; build-test there green). Local linux: protest ALL OK (344 checks), freetest, tuntest, racetest, cftest OK; the 52 new / re-pointed
  pro mutants + 2 free mutants all killed (full promutants run only in CI).
  STAGE-2 FINDING (field log 18:26–18:28, 0.12.2+0b4965a, «کانفیگ‌های BPB» ×4: stage 1 8/8 in 3 s, stage 2 0/8 in 6 s → E139; on 2e8a579 the same panel had 8/8):
  NOT a code regression: `git diff 2e8a579 0b4965a -- src/app/Rah/FreeConfigScan.cs` is empty; FreeConfig.cs only adds EngineHosts (engine/TUN, not the scan);
  the stage-2 probe (FreeProbe.BpbAsync = trace ∥ gstatic 204, 6 tries) was byte-identical. Stage 1 = TLS handshake to the clean IP with SNI *.workers.dev
  worked, so the route to Cloudflare was fine; what failed was everything after the TLS (WS upgrade → worker → outbound) or the local scan xray itself.
  The 0b4965a log said only «0 از 8 قبول», so the side could not be told. Candidates, NOT verified: (a) the scan xray of an earlier run still holding
  46100+ (the run came right after a 15-min sleep + E102 and an Auto race; Free and BPB shared 46100) — probes then hit a dead/foreign process;
  (b) worker refusing (wrong UUID/path after a panel settings change, Cloudflare 1101/1102 error, daily request quota on the free plan) → WS closed;
  (c) proxy IP and gstatic both unreachable through the worker at that time. 87db9d3 makes the next field log decisive: per-config reason in the
  log line «علت جواب نگرفتن مرحلهٔ ۲: …» (socks / xray / closed / timeout / http NNN, separately for the 204 and the trace) and in the row; and (a) can no
  longer happen (own range 46600, held ports move the scan up and say so).
  NOT verified: a real BPB worker / real Windows sleep (SuspendWatch only with fake clocks; real clocks on Windows CI = no sleep), the real cause of 0/8.
- 2026-12-23 17:15 (Windows worker bpb-tun-quick): owner asked for a QUICK untested build first. Commit **0b4965a** [quick-zips] = 184e872 (BPB TUN/E203 fix:
  system DNS DoH 8.8.8.8 through BPB, engine server names resolved outside the TUN via dns-engine, BPB check targets cloudflare trace + gstatic 204 by name,
  label «BPB», UDP rejected for BPB, BPB ping www.gstatic.com + 5 s floor) + «پنل‌ها» page padding 24/16 and RowWidth PageWidth−40−8 (CI uitest on 184e872:
  TextBoxes / «پاک کردن…» / ConfigList at x 8..346 overlapped the themed thumb 5..11) + protest Http204 listener dual-stack IPv6Any (CI protest on 184e872:
  «REPRO TunVerify (BPB, proxy IP dead)» failed with «localhost: timeout» = Windows resolves localhost to ::1 first, refused ::1 ≈2 s > TryMs 1500; app code fine).
  Run 51337272820 (184e872) CANCELLED (unit-pro / unit-stab had failed for the two reasons above). Quick run **51345360803** SUCCESS (build-test, windows-arm64,
  windows-universal; tests skipped by design). Built version 0.12.2+0b4965a1518501bfe21854dba1a5a2bec9016557 (log: 0.12.2+0b4965a).
  Zips (/workspace/work/pro-panels-0.12.2/win-quick/): x64 b5d91d8ad660d6d1c97a22f22eafbe20ebc05d9a272e28e2fc279544db2851a4 (70577974 B),
  arm64 efc2cda5baa841c82efa0e40e04bf76d94b91e7a7c960ff363abb8e220f28274 (67374898 B), universal c112caad6c3a12985c81eac024b0ab27eb986c891db17a6c0c7f5eb7259a9b50 (134750247 B).
  Field log 16:55 (2e8a579) Auto: Psiphon also failed its TUN check (0/6, DNS no) on a 57–65 % loss network. Judged NOT a regression: 2e8a579 vs base ec8f885 changes
  in SingBoxConfig/TunGate/RaceProbe = none, TunCheck = only the trace early stop (returns earlier with the same data); 184e872 keeps Psiphon's DNS 1.1.1.1,
  targets, UDP and adds no domain rule when ServerHosts is null (protest «no server names → default config unchanged»). Not verified live.
  NOT RUN for 0b4965a: dotnet was not available in the sandbox (no local compile; CI compiled app only), protest / uitest / promutants / uimutants, full CI.
- 2026-12-23 16:00 (Windows worker bpb-tun-fix): owner field log 15:47 (E203 after TUN up in «کانفیگ‌های BPB», exit CF and DE). Root cause found +
  reproduced offline (see «UPDATE 2026-12-23 16:00» above): system DNS via DoH 1.1.1.1 through the worker → proxy IP. Code (WIP, [skip ci]):
  SingBoxConfig (BpbRemoteDns 8.8.8.8, ServerDomains → dns-engine), TunCheck (TunPath.Bpb, BpbTargets, Label), Engines (path/targets/label,
  ServerHosts, UdpOk, BPB ping host + floor), RaceProbe, FreeConfig.EngineHosts, ProPanels (ScrollBody page, ConfigList two-line owner-drawn rows,
  dark scrollbars), BpbPro.RowLines/RowTip, ProDialogs ProUi.DarkScroll. Next: tests (tuntest/protest/uitest + REPRO) + mutants, full CI.
- 2026-12-23 15:30 (Windows worker pro-final): CI «RahVPN build and test» 51317857865 on 2e8a579 (code commit) running: unit-pro ✓ (ALL PRO CHECKS OK,
  ALL 184 PRO MUTANTS KILLED, 15 min), unit-cf / unit-go / unit-free / worker-test ✓; build-test, unit-race, unit-stab running. Local linux: all 184 killed too.
- 2026-12-23 15:55 (Windows worker pro-final): CI run 51314430939 (8c45bf9) FAILED → cancelled: (a) unit-pro: protest «panel.txt keeps uuid / trpass»
  checked "uuid=nu\n" (Windows writes CRLF) → test reads lines now; (b) build-test: tools/bpbtest «window-nat64-fits / window-nat64-early-per-gateway»
  on a live «network slow/unstable (jitter 10.4 ms)» scan = known BPB-Warp-Scanner timing flake (code untouched); go TestDirectRememberAfterFirstStrategyFails
  (upstream ciadpi Ctrl+C, informational step). Local promutants (linux, all 185): 181 killed, 4 survived → fixed: builder port / fragment errors now
  named (tests), noises type check (test «bad 1 2 3»), pro-json-int-decimal was an equivalent mutant → ToJson uses "R" only, mutant dropped (184 now).
  Re-pushed → full CI again.
- 2026-12-23 15:05 (Windows worker pro-final): tools/promutants.ps1 now 185 mutants (+89: TunCheck Complete/BodyDone, ScanFloor/ScanWhy, trace-or-204,
  tries, fragment, BpbPro choice/results/rename/delete/builder/panel API/schema/JSON, Engines/ProPanels/ProDialogs/Errors wiring; protest.csproj props
  ProSrc / TunSrc / FreeSrc). All 185 patterns present; local run in progress. CHANGELOG-0.12.2.fa.md updated. Pushed WITHOUT [skip ci]/[quick-zips] → full CI.
- 2026-12-23 14:50 (Windows worker pro-final): CODE DONE, local tests green, pushed [skip ci] (WIP before full CI).
  (1) BPB connect path re-verified END TO END OFFLINE: bundled worker.js v5.1.1 + settings block run in **workerd 2026-12-17** (cloudflare:sockets shim:
  Cloudflare hosts refuse like a real Worker → BPB retries via its proxy IP, modelled as a delayed local server), real subscription fetched from it (8 links),
  links pointed at the local worker (security none), Xray 25.5.16 linux-arm64, app sources compiled in a harness. RESULT: new Trace.ProbeAsync 8/8 ok
  at ~1.5 s; OLD 883a5a9 TunCheck.cs: 3/3 «http: timeout (7000 ms)» = exactly the field hang (REPRO confirmed). Proxy IP dead → trace fails, 204 passes
  → «CF». Fragment links and builder links (vless+trojan, «!» in password, custom path, ed on/off) pass `xray run -test` and carry traffic through the worker.
  Panel API shapes (login cookie, settings 84 keys, update 200 / 400 Validation Error / 401, update-warp, reset-password clears cookie) checked live in workerd.
  Harness: /workspace/work/bpbe2e (gen.js, sock.js, main.js, config.capnp, target.js, h/), workerd at /tmp/wd/workerd-bin, xray /tmp/xr/xray (sandbox only).
  (2) Features: src/app/Rah/BpbPro.cs (choice/results/rename/delete, builder, panel API, settings schema), ProDialogs.cs (BuilderForm, SettingsForm),
  ProPanels.cs («انتخاب کانفیگ» list + buttons), Engines.cs (chosen path, results, RealBpbIo, BpbCheckAsync, TestBpbAsync), FreeConfig.cs (fragment),
  FreeConfigScan.cs (Tried, tries, Gen204Async, BpbAsync), BpbPanel.cs (Cookie/SetCookie, uuid/trpass in panel.txt, constants), Errors.cs E146–E148.
  (3) tools/protest: P2.cs (+ fixture bpb-settings-5.1.1.json from workerd) → 239 checks ALL OK locally; freetest ALL OK. Mutants: next.
- 2026-12-23 14:05 (Windows worker, pro features): «Shared decisions — pro features» written (choice / builder / BPB settings API, verified under node). Owner 13:53: tests + mutants + full CI required again; offline end-to-end BPB connect repro first.
- 2026-12-23 14:00 (Windows worker): quick-zips run «RahVPN build and test» 51306484991 on 5ebdb78 = SUCCESS (build-test, windows-arm64,
  windows-universal ✓; tests skipped by design). Zips (sandbox /workspace/work/pro-panels-0.12.2/win3/): x64 7d9494d724e7a75b8f3f6b33d139713e5b9b31ef19f530a09a3bc565fffca7ce,
  arm64 97ece49e4206ef622cb06bcb0f552c4aba704646fd1bda877055bebab8ceca24, universal da0f3f48b6c2dfb21254c9d943858615923739cf35c0bb372f76cf1fd2d8f63e.
  The exe in them has the new strings. Owner to re-test «کانفیگ‌های BPB» on Windows.
- 2026-12-23 13:55 (Windows worker): BPB-MODE HANG FIX (owner field log 13:32, app 0.12.2+883a5a9: pick OK «بهترین: vless … DE» then
  «هنوز تلاش: bpb (اتصال کانفیگ BPB انتخاب‌شده)» forever, no TUN). ROOT CAUSE: the engine check after the pick (Candidate.RunBpbAsync →
  ProbeTraceAsync → Trace.ProbeAsync, TunCheck.cs) read the HTTP trace until the server CLOSED the connection. BPB v5.1.1's worker never closes
  the WebSocket when the remote socket ends (worker.js remote→WS pipe: close() only logs «remoteConnection.readable is close…»), so EOF never
  arrives: every probe timed out at 7 s with the whole trace already received → null → loop until cancel. Stage 2 (FreeProbe.TraceAsync)
  stops at the loc= line, which is why the pick worked. FIX: Trace.ProbeAsync stops once the response is complete (Trace.Complete:
  Content-Length reached or last chunk; Cloudflare's trace sends Content-Length) and, if the time still runs out, a received trace whose
  warp= line ended counts (Trace.BodyDone). Applies to every mode (only returns earlier with the same data). Checked locally with a fake SOCKS
  server that never closes: 33 ms with Content-Length (old code: 7 s timeout → null); 7.0 s fallback without it.
  Stage 2 strictness: BPB links (generated by the bundled v5.1.1 under node: vless/trojan, ws, tls, random-case sni, path «/vl|tr/<rand>?ed=2560»,
  fp=chrome, alpn=http/1.1, trojan password %-escaped) are built correctly by FreeConfig.Vless/Stream (path keeps ?ed=2560 → xray early data,
  sni kept as given, host → wsSettings.host). The slowness is the route: the trace host is Cloudflare, a Worker cannot dial a Cloudflare IP and
  BPB retries via its proxy IP (bpb.yousef.isegaro.com → exit DE). So RunBpbAsync now gives the pick at least BpbPanel.MinScanSec = 15 s
  (BpbPanel.ScanFloor on «زمان اسکن» and «مهلت اتصال»; 0 / negative unchanged) → stage 2 ≈ 6 s instead of 3.5 s.
  E139 detail is BPB-specific (BpbPanel.ScanWhy: no «کانفیگ رایگان» wording). tools/protest text check for E139 updated to the new line.
  Android (feature/pro-panels-0.12.2-android 8f8dd26, read only): SAME BUG — Trace.viaSocks (Engines.kt) reads to EOF with soTimeout 7000 →
  exception → null for BPB; budget has no BPB floor. Not edited (Android agent: port Trace.Complete/BodyDone + floor).
  TODO for the FINAL version (not done now by owner rule): protest checks for Trace.Complete (CL / chunked / partial / no header) + BodyDone
  fallback, ScanFloor (10→15, 0→0, −10→−10, 30→30), ScanWhy per code; mutants: complete-always-false, complete-ignores-length, bodydone-fallback-removed,
  scanfloor-removed, scanwhy-free-wording; tuntest still green with the early stop. NOT verified live: a real BPB worker through xray on Windows.
- 2026-12-23 13:20 (Windows worker): quick-zips run «RahVPN build and test» 51300085828 on 883a5a9 = SUCCESS (build-test, windows-arm64,
  windows-universal ✓; unit-*, worker-test, suite-report skipped by design; all test steps skipped). Zips (sandbox /workspace/work/pro-panels-0.12.2/win2/):
  x64 7deebbf1bdc866146057a55d4f0bded6320e17edaefb2b991f5e85821da44164, arm64 d79efc5f994ab5f964784007617ae83b916eb8ba28c32dd0a31e3628e0b82cd0,
  universal 161131d3c1274fa850ec338f7811aedae05937237085f1786b970f16008a2682. The exe in them has the new email strings and no user_details.
  Full GUI suite NOT run for this change (see TODO in the previous entry).
- 2026-12-23 13:20 (Windows worker): EMAIL-NEXT-TO-TOKEN fix (see Cloudflare token UPDATE 13:20). Code: BpbPanel.cs (VerifyAsync(io, token, email, ct),
  IsEmail, EmailMissing, Permissions without user_details), ProPanels.cs (cfEmail box under the token, hint text, prefill / forget), Errors.cs
  (E135 text). Builds locally (dotnet 8, EnableWindowsTargeting); tools/protest updated (9109 + typed email → ok; empty / 8 invalid emails → E135;
  /user not called when typed; token link without user_details) → ALL PRO CHECKS OK locally. promutants.ps1: token-url-no-user → token-url-user-again,
  verify-email-optional / -case re-pointed, NEW verify-ignores-typed-email, verify-requires-user, verify-user-always-called (96 mutants; patterns
  checked, NOT run). Workflow: QUICK PATH — commit message containing «[quick-zips]» (env RAH_QUICK) skips every test step in build-test, the
  arm64 checks / smoke / GUI test, all unit-* jobs, worker-test and suite-report; windows-universal then needs only build-test + windows-arm64.
  Without the marker the full suite runs exactly as before.
  **NOT RUN for this change (owner 13:04: small test-build fix, zips only): full GUI suite, engine-kill gate, arm64 GUI test, unit-pro / protest
  in CI, promutants, all other unit jobs.** TODO for the FINAL version: push WITHOUT [quick-zips] → full «RahVPN build and test» green, incl.
  unit-pro (protest + 96 mutants: the 3 new ones must be killed), layout test with the extra email row, workflowtest still parsing rahvpn.yml.
- 2026-12-23 01:40 (Windows worker): run 1 «RahVPN build and test» 51148506189 (03fe4af) = SUCCESS (all jobs, first attempt). Run 2 51157993053
  (ccb7d37, final code) running.
- 2026-12-23 01:15 (Windows worker): run 51148506189 (03fe4af): build-test ✓ (incl. layout / GUI / engine-kill gate), unit-* ✓ except unit-race
  still running, windows-arm64 running. Pushing the latest code (ServerKey dedupe, 93 mutants) WITHOUT [skip ci] → run 2 is the final one.
- 2026-12-23 00:50 (Windows worker): run 51148506189 (03fe4af): unit-pro ✓ (89 mutants), unit-go/cf/free/stab/worker ✓, build-test past
  layout/clean-state/hybrid/direct-exit tests, still running. Locally: real BPB v5.1.1 sub checked under node (see Shared decisions), ServerKey
  dedupe + tests (93 mutants, all killed locally). Next push after run 1 finishes.
- 2026-12-23 00:15 (Windows worker): CI «RahVPN build and test» 51148506189 on 03fe4af running. docs/CHANGELOG-0.12.2.fa.md added [skip ci].
- 2026-12-23 00:05 (Windows worker): all 89 pro mutants killed locally (dotnet 8 + pwsh 7.4 linux-arm64; promutants.ps1 parse-checked);
  protest / freetest / cftest / racetest / scantest green locally. BpbPanel.Checked() split out so the pin of the embedded script is testable.
  Pushed WITHOUT [skip ci] → first «RahVPN build and test» run of this branch (id in the next entry).
- 2026-12-22 23:45 (Windows worker): tools/protest (≈95 checks, fake Cloudflare API) + tools/promutants.ps1 (90 mutants) + rahvpn.yml (unit-pro job,
  0.12.2 artifact names, BPB licence copy + package check, unit-pro in windows-universal / suite-report needs). protest ALL OK locally, freetest
  ALL OK; 36 text mutants all killed locally; compiled mutants being checked. Local helpers: /workspace/work/tools-local/{ghpush.py, promut.py, promut.json}.
- 2026-12-22 23:20 (Windows worker): WIP pushed [skip ci] — src/app/Rah/BpbPanel.cs (CF API verify/deploy, script build, store, configs),
  ProPanels.cs («پنل‌ها» page), MainForm (pro switch in settings menu, tabs «اتصال»/«پنل‌ها», BPB chip third row, Mode.Bpb item), Engines
  (Mode.Bpb candidate «bpb» port 10898, RunBpbAsync = FreeConfigScan over saved configs), FreeConfigScan.RunAsync(given), Errors E134–E139,
  UiText, Mode.Bpb=9, csproj 0.12.2 + EmbeddedResource bpb/worker.js, licenses/BPB-Worker-Panel-*. Builds locally (dotnet 8, EnableWindowsTargeting).
  freetest BaseTitle regex + freemutants eng-title-direct pattern adapted. NEXT: tools/protest + promutants.ps1, rahvpn.yml (unit-pro job,
  0.12.2 names, licence copy/package check), run CI.
- 2026-12-22 22:40 (Windows worker): split agreed (Windows here, Android on feature/pro-panels-0.12.2-android). Shared decisions section written (BPB v5.1.1 pin, token permissions, API flow, keys, E134–E139/E140–E145, strings). Windows code starts now.
- 2026-12-22 22:27: branch + this file created. Estimate 6–10 h. Nothing else done.
