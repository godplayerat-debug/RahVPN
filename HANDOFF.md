# HANDOFF — START HERE (updated 2026-12-27 21:00 Tehran by Aston)

## Android full port stage 2 (local commit on 13aa3a1, NOT pushed — owner approval + card needed; workflow file may need Hark token route, connector 403)
- All Windows methods now wired on Android: Tor (libtor.so tor-android 0.4.9.18.1 + liblyrebird.so 0.6.2, sha256-pinned in android.yml, geoip assets, TorEngine.kt), Fenix (FenixNet.kt browser OAuth/PKCE paste-URL, Guardian pass/quota/accounts, xray domain CONNECT), Ghost (GhostNet.kt sign-in/quota/countries/transport incl. reality-direct, API+tunnel via uplink race wg/psiphon/free/fenix), Windscribe/Proton/FreeConfig (WgStore.kt official-site open + config import file/paste, country pick, xray WG; NO hidden sign-in impersonation). SecureStore.kt = AndroidKeyStore AES-GCM for tokens/configs, no password storage.
- Engines.kt/Plan.kt: direct modes 9-14 run; Auto/Foreign add Fenix/Ghost/FreeConfig only when configured. MainActivity/PortalUi: Persian settings section per mode + Settings summary rows.
- Basic tests: 180 @Test total; new FenixNet/GhostNet/WgStore/TorEngine/ModeUiPlan tests; mutants netmutants(22)+tormutants(9)+uimutants(16)+portmutants(16) all wired in android.yml. Local: TorEngineTest 8/8 + 9 mutants killed (stub compile); rest static/symbol/mutant-pattern verified only — NO JDK/Gradle on VM, full proof = one Android CI after push approval. Then owner field test from Iran per method (log without config/key/password).
- APK size: universal +~72MB libs +~27MB geoip pre-compression.

# HANDOFF — START HERE (updated 2026-12-27 19:15 Tehran by Hark)

Branch `feature/0.13.0-fenix-tor` (repo godplayerat-debug/RahVPN, private). No release/tag/issue/PR.
Owner rules: every change = unit tests + mutants + one full green CI; app log `0.13.0+<sha>`; same CI failure > 2 times → stop and report;
desktop builds = Windows x64 + ARM64 + universal (owner 2026-12-27 18:26); Android 0.13.0 too (owner 18:35).

## Who owns what (owner decision 2026-12-27 18:36 / 19:05)
- Windows: Hark. Done today: «خورشید» full-screen UI (OrbitView.cs), Ghostunnel «REALITY مستقیم» (GhostPlan.DirectReality/UplinkFor),
  orbit red-X fix (own flag copy, paint errors caught). Aston: Firefox quota refresh (f8df6d4). Windows code last changed at 5911a83;
  Windows reference CI = run 52128840623 (5911a83). Later commits are Android-only, so their Windows runs were cancelled as duplicates.
- Android UI + pure logic: Aston (portal UI = owner option 4, PortalUi.kt; stage-1 port of Tor/Fenix/Ghost/Windscribe/Proton/free-config plans, modes 9-14).
- Android engines: Hark. Android had NO xray and NO tor binary (jniLibs: aether, psiphon, rahoutline, ciadpi, hev-socks5-tunnel).

## Android engines — state
- Step 1 (this commit): Xray-core v25.5.16 from the XTLS release zips (sha256-pinned in android.yml) → jniLibs/<abi>/libxray.so;
  `XrayEngine.kt`: XrayPlan.config (SOCKS 127.0.0.1:<port> UDP on → outbound, optional SOCKS uplink like Windows GhostPlan.XrayConfig),
  argv, geo check, trace judge; XrayRunner (writes filesDir/xray/xray-<name>.json, runs it, waits for a non-IR trace). Tests XrayPlanTest,
  mutants android/ci/xraymutants.{sh,txt} (7). No geoip/geosite files ship → configs must not use geo rules.
- NEXT (Hark): wire XrayRunner into Engines.kt race for Mode.FreeConfig → Ghost (API calls via uplink, like Windows GhostNet) → Fenix
  (pass token + Fastly proxy, Windows FenixNet/RunFenixAsync). Then Tor (tor-android binary + lyrebird/snowflake), ports from TorPlan.kt.
- Sign-in UIs (Mozilla, Ghostunnel) are Aston's side; the engine reads tokens from the stores the UI writes.

# HANDOFF — 0.13.0 (Firefox VPN «Fenix» + Tor), Windows only

Base: tag `windows-v0.12.0` (commit 0f5f22e). Branch: `feature/0.13.0-fenix-tor`.
Owner rules: only these two features; Windows only; no issues/PRs/comments; full tests + mutants + one full green CI;
app log must show `0.13.0+<sha>`; before Mozilla sign-in show Persian warning that sign-up/sign-in must be done
over a VPN with a non-Iranian exit.

## Done
- App wiring (builds on Linux: `dotnet build src/app/RahVPN.csproj -c Release -p:EnableWindowsTargeting=true` with dotnet 8 SDK): Engines.cs Candidate(Mode) + RunTorAsync/RunFenixAsync/FenixRenewLoop, For() Tor/Fenix, UdpOk off, BaseTitle, engine checks; FenixNet.cs (DPAPI token, sign-in via browser+HttpListener, PassAsync, ServersAsync); Methods keys tor.transport/tor.bridges(b64)/fenix.country; MainForm chips row 3 (Tor, VPN فایرفاکس), Tor transport combo + manual bridges box, Mozilla sign-in button with SignInWarning dialog; UiText; RaceJudge Legacy Tor=180s; csproj System.Security.
- `src/app/Rah/FenixPlan.cs`: pure logic Firefox VPN (status→E180..E185, server list parse, pick, JWT pass/expiry/renew, xray SOCKS→HTTPS CONNECT+Bearer config, PKCE login helpers using Mozilla VPN Windows flow /api/v2/vpn/login/windows + /verify).
- Errors.cs E170-E172 (Tor), E180-E185 (Fenix); Mode.cs Tor=9, Fenix=10; MainForm ModeNames; csproj + workflow version 0.13.0.
- `tools/fenixtortest` (net8 console; `dotnet run` in tools/fenixtortest): all pure checks pass; wiring checks (engines/methods/warning/workflow) FAIL until done.
- RISK: unverified whether Guardian /api/v1/fpn/token accepts the Mozilla VPN desktop-login token (Firefox uses FxA OAuth token service=vpn). If 401 → E180.
- 0.13.0-test3: sign-in replaced by the FREE Firefox VPN route (FxA /account/login + authPW, emailed code /session/verify_code (Hawk),
  /oauth/token client 5882386c6d801776 scope «profile https://identity.mozilla.com/apps/vpn», Guardian /api/v1/fpn activate/status/token);
  the paid /api/v2/vpn/login flow is gone. Pure part in FenixPlan.cs, network in FenixNet.cs, dialogs in FenixForms.cs. 406 → E186.
- 0.13.0-test4 (38e67e6, CI 51787047559 CANCELLED at owner handoff — no green run yet; full research + next steps in NEXT.md): field test of test3 — every non-browser POST api.accounts.firefox.com/v1/account/login gets Fastly 406 (curl, any UA), so the
  in-app password sign-in is gone. Sign-in now = OAuth code + PKCE in the user's default browser (Google works there), client a2270f727f45f648
  (Firefox for Android), redirect https://accounts.firefox.com/oauth/success/a2270f727f45f648, code taken from the copied success URL
  (clipboard watch while FenixCodeForm is open) or pasted; token/refresh at https://oauth.accounts.firefox.com/v1/token; API agent
  MozillaVPN/2.35.0 (never «Mozilla/5.0…», which Fastly 406s), one retry with RahVPN/0.13.0 on 406, then E186 (no browser opened).
- 0.13.0-test3: Tor E203 rule TunPath.Tor (T1 / race-IP exit + stream counter via tor ControlPort 10881, TorControl.cs); tools/tunmutants.*.

## Done (first commit)
- `src/app/Rah/TorPlan.cs`: pure logic for Tor — transports (snowflake/obfs4/meek/manual), built-in bridges copied
  from Expert Bundle 16.0.4 `pt_config.json`, `ParseBridges`, `Bridges`, `Torrc(...)`, `Bootstrap(line)`.
  Port 10880. methods.txt keys `tor.transport`, `tor.bridges`.

## Facts gathered
### Tor
- Tor Expert Bundle 16.0.4 (tor 0.4.9.18) Windows x86_64:
  https://dist.torproject.org/torbrowser/16.0.4/tor-expert-bundle-windows-x86_64-16.0.4.tar.gz
  sha256 a604c095282582fb7a466a47c945715f0ea148cbe8bbfe71a070970c702dbbd9 (matches sha256sums-signed-build.txt)
  i686: 321a3a27026edbf40d0576515ea0c133b9848e36dd0e4c0e3c318d1704ce9db9
- Layout: tor/tor.exe, tor/pluggable_transports/{lyrebird.exe,conjure-client.exe,pt_config.json}, data/{geoip,geoip6,torrc-defaults}, docs/*.txt (licences).
- lyrebird handles meek_lite,obfs4,webtunnel AND snowflake.
- 0.13.0-test2: ClientTransportPlugin exec path must be UNQUOTED and without spaces — tor splits that value on whitespace and keeps
  quotes (config.c pt_parse_transport_line); only a value that starts with a quote (DataDirectory "…", GeoIPFile "…") is unescaped.
  TorPlan.PtExec = `pluggable_transports\lyrebird.exe`, relative to tor.exe's folder (Proc WorkingDirectory), like Tor Browser's torrc-defaults.
  CI tools/torlive.ps1 really runs tor with the app's torrc (obfs4, snowflake) — `--verify-config` never launches PTs.

### Firefox VPN (IP Protection) — source: mozilla-firefox/firefox toolkit/components/ipprotection
- Guardian endpoint `https://vpn.mozilla.org`.
  - `GET /api/v1/fpn/token` with `Authorization: Bearer <FxA OAuth token>` → ProxyPass (JWT) ; status 401 unauthorized,
    403 not entitled, 429 quota (Retry-After), 451 region unavailable, 5xx server.
  - `POST /api/v1/fpn/activate` (enroll), `GET /api/v1/fpn/status`, browser enroll flow `/api/v1/fpn/auth?experiment=alpha`
    → success `/oauth/success?code=...`, error `/api/v1/fpn/error`.
  - FxA token: `fxAccounts.getOAuthToken({service:"vpn"})`, scopes SCOPE_IPPROTECTION + profile (android IPProtectionFxaAuthFlow.kt).
- Server list: Remote Settings `https://firefox.settings.services.mozilla.com/v1/buckets/main/collections/vpn-serverlist/records`
  → countries → cities → servers `{hostname: *.m1.fastly-masque.net, port: 2499, quarantined?}`; protocols default "connect"
  (HTTPS CONNECT proxy, `Proxy-Authorization: Bearer <pass>`), optionally "masque".
- Plan: sing-box `http` outbound with `tls` (server_name = hostname) + `headers: {Proxy-Authorization: "Bearer <pass>"}`
  to hostname:2499; renew pass before expiry.
- Sign-in plan: open system browser to vpn.mozilla.org/api/v1/fpn/auth (or FxA OAuth PKCE), user signs in; capture token.
  Show warning first (Persian, non-Iranian exit VPN required). Error codes for 401/403/429/451.

## Next
See NEXT.md.

- 2026-12-28 (Hark): android.yml build job timeout 40 → 75 min (CI 52189243874 on 4a5ba01 cancelled at 40 min during Net mutation check; not a test failure). Windows CI 52189243910 on 4a5ba01 green.
- 2026-12-28 (Hark) Windows batch 1 = Android parity of e2ec35d/d72f5f2: connect gate (ConnectGate.cs: Fenix/Ghostunnel need sign-in, Tor manual/webtunnel needs a valid bridge; click refused before any race, Persian reason under the sun/power button), free-config «خودکار» = all 66 country lists sampled round-robin (FreeConfig.Interleave, FetchParallel 12 per host), Ghostunnel Auto/FAST = measured RTT first (pre-tunnel TLS probe of ≤6 servers spread across regions, GhostNet.ProbeHostsAsync), then nearest region (GhostPlan.RegionRank), then load. Tests in fenixtortest/freetest; 25 + 7 new mutants. Pending: batch 2 Windscribe/Proton on Windows, batch 3 Fenix renew vs Ghost E301/E184 + REALITY-direct API via intermediate (d72f5f2).
- 2026-12-28 (Hark) Windows batch 2 = Android parity of Windscribe (Mode 12) / Proton VPN (Mode 13): WgConfig.cs (pure port of WgConfigPlan.kt + WgStore pure core: parse/validate full-tunnel single-peer .conf, no scripts, country from hint/name/comment/endpoint, ranked pick with exact country / no IR / no expired, redaction, xray WireGuard config, RAHWG1 blob), WgStore.cs (DPAPI per source in id\wg, country in methods.txt windscribe.country / proton.country, peer resolved to IPv4 before the TUN), WgForms.cs (official site in WebView2 with its own profile; user signs in on the provider's page and uses the provider's own WireGuard config generator; its download is taken and stored; only provider hosts in the window; no script / no private API / no header change / password autosave off; no WebView2 → user's browser + import; .conf file and pasted-text import as fallback). Engines: Candidate(Mode.Windscribe/Proton) → RunWgAsync (pick + 3 backups, 22 s each, trace not IR, peer /32 outside the TUN), manual only, ports 10891 / 10893 (10892 is FreeWarpXrayPort on Windows). ConnectGate: Windscribe/Proton gated until ≥1 usable config (Android texts). UI: chips row 3 = five (Tor, VPN فایرفاکس, Ghostunnel, Windscribe, Proton), orbit planets 12/13, settings rows (country, official site, import file|paste, delete all). Package ships Microsoft.Web.WebView2 1.0.4443.33 (Core + WinForms + runtimes\win-x64\native\WebView2Loader.dll + licence). Tests in fenixtortest (+ freetest/uitest updates); 53 new fenixtor mutants + 1 ui mutant. Pending: batch 3 (Fenix renew vs Ghost E301/E184, REALITY-direct API via intermediate like Android d72f5f2; no Fragment option).
