# test8 — GREEN (2026-12-27)
- CI run 52053860916 on e10d5c9: all 11 jobs success (worker-test, unit-fenixtor, unit-stab, unit-cf, unit-free, unit-race, build-test, unit-go, windows-arm64, windows-universal, suite-report).
- App log: `نسخهٔ برنامه: 0.13.0+e10d5c9`.
- RahVPN-0.13.0-test8-Windows-x64.zip, 86286171 bytes, sha256 8f5438223040d318a28b8661fc2675bcac0ac6388d2b269e56ceb09821301a63.
- Contents: fake-IP Fenix/Ghost, route64 in-app login, Hark 16 fixes. Open: owner field test Fenix TUN, Ghost TUN, route64 login/handshake from Iran.

# test5 — GREEN (updated 2026-12-26 07:45 Tehran)
- CI run https://github.com/godplayerat-debug/RahVPN/actions/runs/51889489907 on 268f5a1 (branch feature/0.13.0-fenix-tor): all 11 jobs success (unit-free, unit-stab, unit-race, worker-test, unit-go, build-test, unit-fenixtor, unit-cf, windows-arm64, windows-universal, suite-report).
- App log (test-logs artifact 17890627321): `نسخهٔ برنامه: 0.13.0+268f5a1`.
- RahVPN-0.13.0-test5-Windows-x64.zip unwrapped from artifact RahVPN-0.13.0-Windows-x64 (17890941584), 86254970 bytes, sha256 aeffde8a83eb2279a94824df3faaa68c403f22a3e1d8b8c5598a2fe13ba21f0e. Delivered to owner 2026-12-26.
- test5 contents: Ghostunnel via intermediate + kill switch + Tor auto bridges/WebTunnel + redacted diagnostics + clean-exit plan. Previous failed runs: 51836708533, 51881317513 (fixed in 268f5a1).
- Open: owner field test (Ghostunnel account via intermediate, kill switch, Tor bridges, Firefox/Google sign-in). Not a proven final release until field-tested.

# NEXT steps — 0.13.0-test4 HANDOFF (updated 2026-12-25 16:50 Tehran) — owner handed off to another AI
Branch feature/0.13.0-fenix-tor only.

## Standing rules (owner)
- Windows only; test builds only (zip name has -test); NO release / tag / issue / PR / comment; never revert old versions; touch only this branch.
- Every code change = unit tests + mutants (tools/*mutants.json/.ps1; kill all new ones; retire only truly equivalent/obsolete ones) + ONE full green CI
  (all 11 jobs incl. unit-race, windows-arm64, windows-universal, suite-report). App log must show `نسخهٔ برنامه: 0.13.0+<sha>`.
- Same CI failure > 2 times → stop and report. Small follow-up commits for CI fixes. Cancel superseded runs you start.
- Write access: GitHub REST git-data API (blobs → tree → commit → PATCH ref) or contents API; git push does not work.
- Keep: 15-min sign-in timeout, Persian log line per step, no password stored/logged, DPAPI tokens only, E18x codes (E186 = 406 check).

## State
- 38e67e6 = test4 code (sign-in in the user's browser). CI run https://github.com/godplayerat-debug/RahVPN/actions/runs/51787047559
  was CANCELLED at the handoff (not a failure): unit-go, unit-stab, unit-cf, unit-free, worker-test and unit-fenixtor (fenixtortest ALL OK +
  all 137 fenix/tor mutants) were already SUCCESS; build-test (12 steps left, real-app tests) and unit-race were still running; arm64 / universal /
  suite-report never started. So test4 has NO full green CI yet and no -test4 zip.
- This commit: NEXT.md / HANDOFF.md only ([skip ci]).

## Research (2026-12-25, curl from a non-Iran IP)
- 406 cause: Fastly bot check. POST https://api.accounts.firefox.com/v1/account/login → 406 for EVERY User-Agent (any non-browser client) ⇒ in-app
  email/password (onepw) login is impossible without solving Fastly's JS challenge (FoxyVPN has FastlyChallengeSolver.kt, MIT: pow/pat/clientmetrics).
  api.accounts.firefox.com/v1/oauth/token → 406 when UA starts with «Mozilla» (incl. «MozillaVPN/…»), 400 (normal) otherwise.
  https://oauth.accounts.firefox.com/v1/token → never 406 (any UA). vpn.mozilla.org /api/v1/fpn/{status,token,activate} → 406 with «Mozilla/5.0 …»
  UA, 401 (normal, bad bearer) with «MozillaVPN/2.35.0 (sys:windows; iap:false)», «RahVPN/0.13.0», empty, Go UA.
  ⇒ test3 sent a Firefox browser UA to FxA → 406 → opened Chrome (dead end).
- tututu-patch/firefox-vpn-proxy (NO licence → facts only) vpnclient/auth_browser.go: authorization https://oauth.accounts.firefox.com/v1/authorization
  (302 → https://accounts.firefox.com/authorization), client_id a2270f727f45f648 (Firefox for Android, public, trusted), redirect_uri
  https://accounts.firefox.com/oauth/success/a2270f727f45f648, scope «profile https://identity.mozilla.com/apps/vpn», response_type=code,
  access_type=offline, state, PKCE S256 (required for public clients, errno 169). It does NOT receive the code automatically: the user copies
  the code / success URL and pastes it. Token: POST oauth.accounts.firefox.com/v1/token {client_id, grant_type authorization_code, code,
  code_verifier[, redirect_uri]} (form or JSON; both pass schema — verified with a fake code → errno 105 «Unknown code»).
- FxA clients (GET https://oauth.accounts.firefox.com/v1/client/<id>): 5882386c6d801776 Firefox desktop redirect urn:ietf:wg:oauth:2.0:oob:oauth-redirect-webchannel;
  a2270f727f45f648 / 1b1a3e44c54fbb58 (iOS) / 3c49430b43dfba77 / 85da77264642d6a1 all redirect to accounts.firefox.com/oauth/success/<id>.
  No loopback redirect exists ⇒ no fully automatic system-browser flow.
- FoxyVPN (https://github.com/vauth/foxyvpn, MIT): Android WebView on https://accounts.firefox.com/?context=fx_desktop_v3&service=sync&action=email
  with Firefox UA + JS hook on WebChannel «fxaccounts:login» → sessionToken → /oauth/token grant fxa-credentials client 5882386c6d801776.
  Live config https://raw.githubusercontent.com/Vauth/FoxyConfig/main/config.json: control-plane/guardian UA «MozillaVPN/2.24.0 (sys:android …)»,
  oauthToken https://oauth.accounts.firefox.com/v1/token, fallback api.accounts…/v1/oauth/token, failoverCodes [406,451] → relayers.
- mlmvpn_android (GPL-3, not read for code): signInWithSession = same WebView sessionToken idea.
- Google-created accounts: work in the user's own browser on Mozilla's page («Continue with Google»); Google blocks embedded web views, so a
  WebView2 design would likely fail for them. The project is net48 WinForms with no NuGet runtime deps (no WebView2).

## Chosen design (in 38e67e6)
- One button «ورود با حساب فایرفاکس (یا Google)» → warning (non-Iranian exit VPN) → FenixPlan.AuthUrl (accounts.firefox.com/authorization,
  client a2270f727f45f648, PKCE S256, state 32 hex, offline) opened ONCE in the default browser → FenixCodeForm: watches the clipboard every
  500 ms while open (only a success URL of OUR client with OUR state; bare 64-hex code accepted only when pasted) + paste box + «re-open page»
  button (user only) + 15-min deadline → POST https://oauth.accounts.firefox.com/v1/token CodeBody → VPN scope checked → DPAPI store
  {access, refresh, client, exp} → Guardian /activate + /token as in test3.
- All API calls: UA FenixPlan.ApiAgent «MozillaVPN/2.35.0 (sys:windows; iap:false)»; 406 → one retry with AltAgent «RahVPN/0.13.0 (Windows)» → E186
  text «…سرور VPN خارجی را عوض کنید»; the browser is NEVER opened for a 406 (no loop). Refresh uses the token's stored client
  (test3 tokens without client → 5882386c6d801776).
- Retired: password dialog, onepw/PBKDF2/HKDF/Hawk code, FxaAgent, AccountsUrl/SignupUrl, PassAsync(interactive) and their 29 mutants.
  57 new mutants (fx4-*, fnet4-*, forms4-*, mf4-*, eng4-*), all killed locally and in CI unit-fenixtor.

## Untested / open
1. Live: real FxA account + Google-created account through the browser flow; whether accounts.firefox.com really grants the VPN scope to
   a2270f727f45f648 for a free account; exact success-page URL shape (assumed ?code=…&state=…; parser also accepts the fragment).
2. Whether users find «copy the address bar» easy; the dialog text is in FenixCodeForm.Steps.
3. 406 on refresh / Guardian from Iran-adjacent exits (IP-based Fastly checks) — then E186; a fix would be FoxyVPN's Fastly challenge solver
   (MIT, can be ported with attribution) or a relay.
4. FenixCodeForm layout (560 px wide) never seen on a real screen.

## Exact next steps
1. Start ONE CI run on the branch head (any non-[skip ci] commit, e.g. an empty-tree NEXT.md touch without [skip ci]) and watch all 11 jobs.
2. Fix real failures with small commits (≤ 2 repeats of the same failure).
3. When green: check test-logs for `نسخهٔ برنامه: 0.13.0+<sha>`; download artifact RahVPN-0.13.0-Windows-x64, unwrap the inner zip →
   RahVPN-0.13.0-test4-Windows-x64.zip, sha256; add a short «test4 — GREEN» section here with [skip ci].
4. Owner field test: sign in with a Google-created Firefox account; report log lines «VPN فایرفاکس: …».

## Previous: NEXT steps — 0.13.0-test3 (updated 2026-12-25 15:15 Tehran)
Branch feature/0.13.0-fenix-tor only. Owner rules: only this branch (never touch feature/0.10.7-stable or others); Windows only;
no issues/PRs/comments/releases/tags; full tests + mutants + ONE full green CI; app log must show `نسخهٔ برنامه: 0.13.0+<sha>`.
Write access: GitHub REST git-data API (blobs → tree → commit → PATCH ref) or contents API; git push with token does not work.

## test3 — GREEN
- Run https://github.com/godplayerat-debug/RahVPN/actions/runs/51772492085 (commit 05e4ca5), all 11 jobs success. App log: `نسخهٔ برنامه: 0.13.0+05e4ca5`.
- RahVPN-0.13.0-test3-Windows-x64.zip (unwrapped from artifact 17845960330), sha256 b8a7fb2ffd78e5f565f78fd1bde6097e38d6bdbf3ae013cb4c004ca8c9321647, 86229610 bytes.
- torlive: obfs4 100%, snowflake 100% (10% at 2 s, 32 s); REPRO quoted path still 0%.
- 05e4ca5 changes:
  1) Tor false E203 (field log 0d9a69d: 26/30 answers, exit T1, E203): TunPath.Tor; accept only with a positive Tor signal (loc T1 or race IP),
     never IR / real IP, AND tor's own stream counter (ControlPort 127.0.0.1:10881 + cookie, TorControl.cs) grew after TUN up.
     Counter unavailable → only T1 passes. Second reviewer asked for this positive signal. tuntest Tor section + 13 tun mutants.
  2) Firefox VPN sign-in: paid /api/v2/vpn/login (free accounts got the subscribe page, no redirect) → free route FxA /account/login (onepw,
     email-2fa, errno 107 retry) → /session/verify_code (Hawk) → /oauth/token (VPN scope, offline, refresh) → Guardian /api/v1/fpn activate/status/token.
     401/403 refresh once → E180; 429 → E182; 406 → E186 (opens the check page). Password never stored; DPAPI tokens only; 15 min timeout;
     Persian log per step. Protocol after FoxyVPN / firefox-vpn-client (MIT), no code copied (licenses/Tor-NOTICE.md). fenixtor mutants 62 → 109.
- Open: live FxA sign-in + email code + 406 check untested on a real account; Tor counter path untested from Iran.

## Previous: NEXT steps — 0.13.0-test2 (updated 2026-12-25 12:40 Tehran)
Branch feature/0.13.0-fenix-tor only. Owner rules: only this branch (never touch feature/0.10.7-stable or others); Windows only;
no issues/PRs/comments/releases/tags; full tests + mutants + ONE full green CI; app log must show `نسخهٔ برنامه: 0.13.0+<sha>`.
Write access: GitHub REST git-data API (blobs → tree → commit → PATCH ref) or contents API; git push with token does not work.

## test2 — GREEN
- Green run (all 11 jobs success, incl. arm64, universal, suite-report): https://github.com/godplayerat-debug/RahVPN/actions/runs/51753628380 (commit 0d9a69d). App log: `نسخهٔ برنامه: 0.13.0+0d9a69d`.
- RahVPN-0.13.0-test2-Windows-x64.zip (unwrapped from artifact RahVPN-0.13.0-Windows-x64, id 17837453085)
  sha256 2c17f1e5095215e2e81035ad7536e4a6bc380a43c25f878e8317ea5250568623, 86218441 bytes.
- torlive (runner): obfs4 100% (10% at 4 s, 16 s), snowflake 100% (10% at 2 s, 38 s); REPRO old quoted exec path → «Managed proxy … failed at launch», 0%.
- guardian-reach: vpn.mozilla.org/__heartbeat__ 200, /api/v1/vpn/versions 200, vpn.mozilla.com NXDOMAIN.

## Fix history after 06548f8 (each found by CI)
- 724acba: bpbtest wiring expected scan token `ct`; S2 made it `sct`.
- 04cefc5: race mutants e203-no-engine-floor / conntime-min10-no-upper-limits were equivalent → e203-engine-floor-psiphon, conntime-min10-kept.
- 249e7e5: torlive.ps1 read $env:RAH_FT_CFGOUT after clearing it (Join-Path empty path) → `$cfg`.
- 5562139: E404/E405 + Tor (reviewed with a second agent):
  * every background disposal tracked (Cleanup.Track/Background/Pending/Busy in Policy.cs: TunGate Drop, unused backups, early drops,
    race losers); RaceAsync, ConnectAsync (before the real-IP measure) and Teardown wait for them (cap 15 s) before KillStrays → no E404
    for our own exiting engines;
  * EnsureClean → OwnLeftovers.Settle: re-check every 250 ms up to TunTeardown.GraceMs (4 s), longer (≤15 s) only while tracked disposals run;
    E405 only for what is still left;
  * tor / lyrebird: in Proc.EngineNames; OwnLeftovers.EnginesDirOf maps engines\tor\tor.exe and engines\tor\pluggable_transports\lyrebird.exe
    to the engines folder (stray tor kept port 10880); SingBoxConfig.OwnEngines += tor\tor.exe, tor\pluggable_transports\lyrebird.exe
    (Tor mode: tor's own bridge/broker traffic went back into the TUN → loop);
  * wstest wiring followed sct + new names. Tests: racetest (15 checks, REPROs), tuntest, wstest REPRO; 14 race + 3 ws mutants, all killed.
- 0d9a69d: UI mutants conntime-old-wait-default / conntime-old-kind-default / conntime-saved-auto-migrated were equivalent → conntime-wait-default-30,
  conntime-kind-default-full, conntime-migration-lost, conntime-saved-wait-not-validated.

## Still open
- E404 from a genuinely dirty exit (crash / kill) — needs dirty-exit telemetry; orphans of another install folder rely on the 4 s grace only.
- StopFront (Cloudflare front) is a synchronous dispose — watch for hangs, not a stray/leftover miscount.
- Untested on a real network: Tor from Iran (now with the TUN-loop fix), Mozilla sign-in, Guardian token (401→E180, 403, 451).
- Cosmetic: «Bearer» in the unit-fenixtor step name is masked by GitHub → suite-report shows it NOT RUN.

## Previous handoff (10:35)
### State
- 68749e9 (pushed): Tor PT exec path unquoted + relative (`pluggable_transports\lyrebird.exe`, cwd = tor folder), PtFailed fast fail,
  Guardian host vpn.mozilla.org (vpn.mozilla.com is NXDOMAIN), tools/torlive.ps1 live Tor bootstrap CI step + Guardian reachability step.
- CI 51735888523 on 68749e9: all unit jobs green; build-test FAILED only at «Tor live bootstrap on the runner» — NOT a Tor/lyrebird
  problem: tools/torlive.ps1 line 41 had `"---- $name: torrc …"` → PowerShell ParserError (`$name:` read as a drive-scoped variable),
  the script never started tor, no torlive.log. Steps after it (Guardian, warpscout, real-app tests, zip) were skipped.
- THIS commit (wip, [skip ci], NOT yet CI-tested) contains:
  * torlive.ps1 fix: `${name}:`; pass criterion = lyrebird launched (process or conn_done_pt) + no «Managed proxy … failed»;
    bootstrap % is now a ::warning:: only (runner network); workflow step name updated. All tools/*.ps1 parse with pwsh 7.
  * the 8 stability fixes below, their unit tests (racetest / stabtest / tuntest / fenixtortest / uitest updated),
  * mutant updates (see «Mutants»), scankindtest.ps1 for quick-scan default.

## 8 stability fixes (owner 2026-12-25; telemetry 0.12.x–0.13.0w)
1. Stall recovery: 30 s confirmed outage (failed probes AND no tunnel traffic AND network up) → ONE in-place engine restart, TUN stays up
   (EngineRecovery.RunAsync keepTun); fresh race only after 75 s; one shared RecoveryBudget 3 per 5 min (now in LinkHealth.cs) for death,
   stall and fresh race; no instant restart on network return (outage counted from the return). Engine death path unchanged (TUN down first).
2. Keepalives back to aether defaults: MASQUE 15 s + 20 s timeout, WG stale 10 s, redial 2 s (was 5+8 / 8 / 1).
3. Quick scan default again, first good method wins at once (Finalists 1, no phase 2, no 10 s floor, AutoMin10 removed → saved ‎-10 = «خودکار»);
   one-time migration of 0.12.x methods.txt (no `defaults=13`: scan.kind=full → quick); full scan compares ≤ 3 finalists.
4. Auto runs ≤ 6 methods at once (MethodHistory: this network's past winners first, id/method-wins.txt), rest queued; phase-2 downloads
   one finalist at a time (RaceJudge.BwSliceMs); scans cancelled at the pick (BPB cache written from what was found).
5. TunGate data-check window 25 s / Psiphon 60 s (PostTun); KeepLast keeps the last SOCKS-passing method («متصل، داده رد نمی‌کند»).
6. Bench 90 s (was 10 min); saved endpoints wiped only after the 2nd failure in 30 min (CacheStrikes).
7. Free-config / engine trace probe stops when the trace is complete (TunCheck.Complete) — was waiting for server close → E102.
8. Process.Exited watchdog only for the active engine; PoolTune check.

## User-report table
| Code | Meaning | Status in test2 |
|---|---|---|
| E316 | connect > 30 s (15 % → 35 % of events) | fixed: quick default, first wins, no floor, ≤6 concurrent, migration |
| E312/E313 | restart after 3 s no-data / recovery CapReached | fixed: 30 s confirmed stall, one in-place restart, one shared budget |
| E301 | dead tunnel | mitigated: aether keepalive defaults, no restart on network return, traffic counts as alive |
| E404 | strays killed (dirty exit) | OPEN: needs dirty-exit telemetry to find the cause |
| E203 | TUN up, no system traffic | fixed: 25/60 s windows, KeepLast SOCKS-passing method |
| E405 | teardown incomplete | OPEN: teardown wait not changed |
| E302/E303 | sing-box / engine died | watchdog only for active engine; death recovery unchanged |
| E110 | Outline/Direct no strategy | unchanged (free-config E102 trace fix is related only by symptom) |

## Mutants (local results, net8, sandbox)
- 27 stale (pattern not found) were updated: racemutants.ps1 21 (recovery-*/e203c-* → file key `lh` = LinkHealth.cs via new
  racetest LinkHealthSrc property; recovery-tun-stays-up/cap-keeps-tun/wait-before-tun-down/no-socks-check retargeted to the death path;
  e203-* to 25/60 s; conntime-* retargeted or retired with killed replacements), stabmutants.ps1 4, uimutants.ps1 2.
- Full runs then showed survivors caused by the new code; fixed: stab reconnect-cuts-psiphon-reestablish, route-cut-ignores-restart-gap,
  route-cut-uncapped, stall-repair-on-one-failure (new/stricter stabtest checks; CutDue no longer double-checks the cap);
  race phase1-*/no-phase1-cap/e102-late-first-waits/conntime-quick-floor-missing (unreachable quick-path code removed from
  RaceJudge.Phase1End, replaced by quick-*-back mutants), e203-gate-ignores-speed (racetest slow SOCKS 8 s), conntime-quick-not-parsed,
  conntime-min10-title (equivalent, replaced). ALL STABILITY MUTANTS KILLED locally; the 6 new race mutants killed; a full race re-run was
  in progress at handoff. uimutants (net48 WinForms) only runnable in CI. Other suites (bpb/cf/free/fenixtor/pool/…) not re-run locally.

## Remaining steps
1. 888cdc2 = the wip code ([skip ci]); the next commit (NEXT.md only, no [skip ci]) triggers the first CI of test2 — find it under
   Actions for this branch and watch ALL jobs (build-test real-app steps, unit-race/stab/ui mutants, torlive).
2. Fix real failures with minimal commits; if the same failure loops more than twice, stop and report.
3. Real-app checks to watch: scankindtest.ps1 (quick: X ≈ T1, pick ≤ T1 + 4 s, no phase 2; full: ≤ 3 finalists; methods.txt gets
   `defaults=13`), guitest (now runs with quick default; dead-tunnel check relies on E301 text), uitest (quick default + migration),
   torlive (lyrebird launched; report obfs4/snowflake bootstrap %), Guardian reachability log (guardian-reach.log in test-logs).
4. When green: app log must show 0.13.0+<sha>; unwrap artifact RahVPN-0.13.0-Windows-x64 → RahVPN-0.13.0-test2-Windows-x64.zip,
   give sha256; update this file with [skip ci] (run URL, sha, torlive %, Guardian result).

## Previous (0.13.0 first green)
State: 0.13.0 DONE — one full green CI.
- Green run: https://github.com/godplayerat-debug/RahVPN/actions/runs/51725479687 (commit fa7c641, 2026-12-25 08:05–09:00 Tehran).
  All 11 jobs success: build-test, unit-go, unit-race, unit-stab, unit-cf, unit-free, unit-fenixtor, worker-test, windows-arm64, windows-universal, suite-report.
  App log: `نسخهٔ برنامه: 0.13.0+fa7c641`; built ProductVersion 0.13.0+fa7c64141dbe2c879b98ad3c1fedcabb2585035c.
  fenixtortest ALL OK; ALL 53 FENIX/TOR MUTANTS KILLED (tools/fenixtormutants.json has 53); suite report: mutant lines killed 830, problems 0.
  Real engines: torrc-meek/obfs4/snowflake pass tor 0.4.9.18 --verify-config; xray-fenix.json passes xray 25.5.16 run -test.
- Artifacts: RahVPN-0.13.0-Windows-x64 (id 17827126282), RahVPN-0.13.0-Windows-arm64 (id 17827657757), RahVPN-0.13.0-Windows universal (id 17827367132).
  Inner x64 zip sha256 2c3c3eed0b24051b14be842ad4787f09c18d1721515f6d943e60363328999f66.
- Fix history: 3beb756 run 51634481715 failed (Fetch engines listing hit engines\tor folder) → fa7c641 Get-ChildItem -File.

Cosmetic, not fixed (would need a new full run): GitHub masks "Bearer config," in the unit-fenixtor step name as "***",
so suite-report cannot match the step and shows it «NOT RUN» (48/50; the other one is the report step itself). The job and step are success.
Fix if ever re-running: drop the word "Bearer" from that step name (check tools/fenixtortest workflow-wiring checks first).
Harmless: tor warns "Path ... is relative" for D:/a/... forward-slash paths in torrc but resolves them correctly.

Untested on a real network:
1. Tor bootstrap from Iran through snowflake / obfs4 / meek / manual bridges (CI only verifies configs, no bootstrap).
2. Mozilla sign-in (Mozilla VPN Windows login flow /api/v2/vpn/login/windows + /verify) end-to-end with a real account, incl. the Persian warning flow.
3. Whether Guardian /api/v1/fpn/token accepts that token (if 401 → E180; then switch to FxA OAuth with Firefox's VPN scope), entitlement (403/451 from Iran exit), and proxy-pass renewal + real traffic via *.fastly-masque.net:2499.

## 0.13.0-test4 GREEN (2026-12-25)
- CI run 51805303685 on d3e14c6: all 11 jobs green. Fix: cleancheck scenario 2 follows KeepLast (kept-no-data/E301/recovery, disconnect before clean check) + wiring test + 2 mutants killed.
- Zip: RahVPN-0.13.0-test4-Windows-x64.zip sha256 b4e4c4929a4718bd0716a69915b126a28c649a5dff592e0715fb1eef44d36c65. Version line 0.13.0+d3e14c6 confirmed in test-logs.
- Owner next: test sign-in with a Google-created Firefox account, send log.
- Roadmap (owner approved, fast combined versions): Ghostunnel method via intermediate tunnel (like Psiphon/NAT64/free non-Iranian exits; API also via intermediate since filtered in Iran) + health monitor/auto-reconnect/failover + kill switch; then Tor bridges/WebTunnel + redacted diagnostics + update check + free clean-exit mode. Proton/Windscribe not now; Fenix stays.

## 0.13.0-test5 (local, not pushed yet)
- Ghostunnel mode (11) via intermediate: uplinks race (WARP/Psiphon/free/Fenix), API + tunnel via uplink SOCKS, reality>hysteria2(skipped: no core)>amneziawg/wireguard, DPAPI tokens, E187-E194.
- Kill switch default on (kill.switch): no direct/IR escape while TUN up. Health/watchdog unchanged (KeepLast preserved).
- Tor: auto (all built-in) + WebTunnel (manual box) transports; TorBridgePlan (BridgeDB/Moat plan, parse/validate).
- Redacted diagnostics (DiagPlan in copy-report), CleanExitPlan scoring/stickiness, diagtest in CI unit-fenixtor.
- Update check already existed (UpdateClient). Deferred: Hysteria2 core, Moat live fetch in app, Ghostunnel terms permission for public distribution.

## route64 (local, not pushed; owner request 2026-12-26)
- Mode 12 «route64 (خروجی IPv6 با واسط)»: user imports the WireGuard .conf from manager.route64.org (Persian step guide,
  paste or file; Route64Forms). Config stored DPAPI only (id\route64\route64.bin); private key never logged; the xray
  config file holding it is deleted on disconnect/failure.
- Direct route64 handshake failed on the owner's network, so WireGuard is chained via an intermediate that relays UDP
  (WARP wg/masque or free config race; Psiphon/Fenix are TCP-only and are NOT uplinks here). Uplink exit may be IR —
  final exit is the route64 IPv6. xray routing by destination family: ::/0 → route64 WG (proxySettings via uplink),
  0.0.0.0/0 → uplink or blackhole (route64.ipv4 = uplink|block, default uplink). xray DNS via route64 (dns tag);
  block mode queries AAAA only. sing-box for this mode: dns prefer_ipv6, no ip_version-6 reject, DoH over IPv6 via proxy
  (otherwise the IPv6 exit would never be used). Ghost/route64 legacy connect cap 210 s; chainUp watched by EngineAlive
  and restarted with the engine (recovery). Post-TUN data check has its own TunPath.Route64 rule (IPv6 exit must be the
  route64 address; IPv4 intermediate exit may be loc=IR, never the real IP) — the Warp rule would E203 a working tunnel.
- Leak test before connected (E199 on real leak, E198 handshake timeout, E195 no config, E196 bad config, E197 no uplink):
  api6.ipify.org exit must equal the assigned route64 address; api4.ipify.org must not be the user's real IP
  (uplink mode) / must not answer (block mode). Persian logs per step.
- Tests: fenixtortest route64 section + 22 new mutants, tuntest route64 rule + 5 mutants, killed locally;
  freetest/cftest wiring updated; CI xray -test
  now covers ftcfg/xray-*.json (fenix + route64 + route64-block). NOT field-tested: handshake via WARP/free uplink from
  Iran, xray WG allowedIPs/domainStrategy on the bundled fork, sing-box prefer_ipv6 TUN path. Next: owner field test
  with their route64 config (report only handshake/leak-test/log lines, never the config or keys), then push + full CI.
