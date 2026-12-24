# NEXT — RahVPN 0.12.3 (Windows) — remove BPB (keep this file current; newest update at the bottom)

Branch: feature/0.12.3 (from feature/pro-panels-0.12.2 97324b8 = code 9fee16c, last green Windows 0.12.2+9fee16c).
Read with docs/HANDOFF-0.12.3.md (STATUS LOG) and the older docs/HANDOFF-pro-panels-0.12.2.md / NEXT-pro-panels-0.12.2.md.

## Owner order (2026-12-24 ~18:40 Tehran) — THIS ROUND
REMOVE EVERYTHING RELATED TO BPB from the WINDOWS app. Windows only; Android (android/**, .github/workflows/android.yml) NOT touched this round.
Remove: BPB method/engine + its scanner (BPB-Warp-Scanner, rah-bpb workers), BPB manual method entry + chip, BPB config picker on the connect
screen, «پنل‌ها» → BPB panel (token, deploy, Proxy IP, fetch from panel, config builder, panel settings), BPB exits (Outline / direct / WARP / hybrid),
BPB warnings (Proxy IP), BPB in auto race / warm backups / fast reconnect, BPB log lines, BPB tests + mutants (+ their CI jobs/shards, ci-gate totals),
stored BPB settings (ignore / clean old saved data safely on upgrade, no crash). Keep every other method (Psiphon, NAT64/MASQUE, WireGuard/WARP,
free configs, Outline, direct, hybrid) and fast reconnect working. Version 0.12.3 (log «0.12.3+<shortsha>»).
Rules: local tests + mutants first, then ONE full «RahVPN build and test» run green; push HANDOFF/NEXT after each step; deliver x64/arm64/universal zips + sha256.

## Owner list for a LATER round (do NOT implement in 0.12.3)
1. Empty fields in «وصل شد (…)» (e.g. «CF، ، ثانیهٔ …») — drop empty parts everywhere.
2. Wi-Fi: another SSID on the same adapter is counted as the same network (network key must include the SSID / gateway).
3. Warm backup wasted when Wi-Fi is down (do not spend backups while the link is down).
4. First check after Wi-Fi returns runs before DHCP/DNS are ready (wait for ready first).
5. Exact usage (traffic) from sing-box stats (clash/v2ray API) instead of estimates.
6. Manual method + chosen config / endpoint saved, with NO silent switch to another method / config.
7. LAN sharing: HTTP + SOCKS on the LAN, show IP:port in the UI, add the Windows firewall rule.
8. Google Apps Script relay with multiple Script IDs.
9. Manual Tor (Snowflake first, then obfs4 / meek).
10. «0 of 0» (stage-2 «موفق 0 از 0») fix + wait after disconnect before the next connect.
11. Better UI on the connect screen and «پنل‌ها».

## Two agents (see HANDOFF-0.12.3.md «TWO AGENTS»): this file now follows the full-removal scope above; the other agent's notes are kept below
under «Notes from agent 0.12.3-stage1 (fa6cd57)» (its BPB-Warp-Scanner «kept» decision is superseded by the owner order above).

## Progress
- 18:50 branch started; toolchain in sandbox: dotnet 8 (linux-arm64) + pwsh 7.4.6; git over https blocked → push via GitHub Git Data API.
- 19:25 c99b3f7 app without BPB builds (linux dotnet 8, EnableWindowsTargeting); racetest ALL OK; bpbtest / bpbmutants / bpb CI legs removed; racemutants
  277 → 259 (−19 BPB, +1 «throttle-priority-warpscout-not-first»); workflow: no BPB licence copies, xray from XTLS (zip e76d9f73…, exe 9cf40486…), the
  GUI «BPB-Warp-Scanner configs» step removed, 0.12.3-test zip names. Next: protest without BPB + promutants, uitest/uimutants, guitest/uishots,
  local runs of every test + mutants, EXPECTED_MUTANTS_TOTAL, ONE full CI, zips.
- 19:5x protest without BPB: P2–P5 keep only the non-BPB checks (never-closing proxy / Trace.Complete, 204 check, stage-2 tries and reasons,
  scan port range moving, sleep note, stamped log, «وصل شد» WhereText, Q1 wait, Methods.Branch); P.cs checks nothing BPB is left + saved 0.12.2
  BPB data handled safely; protest 151 checks ALL OK. promutants 277 → 99 (74 still-valid + 25 new for ProSwitch / legacy BPB / text wiring),
  all killed locally. uitest: «پنل‌ها» page check without the BPB list (note row full width, no native scrollbar, inside the page); uimutants
  27 → 24 (5 BPB-list mutants dropped, direct-branch pattern fixed, 2 new). uishots / guitest / hybridapptest / licenses/SOURCES.md without BPB.
  EXPECTED_MUTANTS_TOTAL 1224 → 907 (bpb −47, pro 348 → 99, race 277 → 259, ui 27 → 24).

## Notes from agent 0.12.3-stage1 (fa6cd57), kept verbatim
# NEXT — RahVPN 0.12.3 (Windows first) — keep this file current; newest update at the bottom

Branch: **feature/0.12.3** (from feature/pro-panels-0.12.2 head 97324b8 = code 9fee16c + docs). Version 0.12.3 (log shows 0.12.3+<sha>).
Read with docs/HANDOFF-0.12.3.md. Never touch main / README / in-app notifications / Telegram; no tags / releases.
Push: GitHub Git Data API only (git https does not authenticate). Full CI «RahVPN build and test» (no [skip ci]) before handing over zips.
Tests + mutants for every new piece of code; raise EXPECTED_MUTANTS_TOTAL in the ci-gate step by the mutants added.

## Owner scope for 0.12.3 (2026-12-24) and honest status at the start (code read at 9fee16c)
| # | Item | Status at 9fee16c (before this round) |
|---|------|------|
| 1 | Remove BPB entirely (panel, configs, manual mode / exits, pro-panels UI, tests) | NOT DONE — the whole BPB panel feature was present |
| 2 | Tor method (Snowflake → obfs4 / meek-cdn77; webtunnel only with the user's bridge) | NOT DONE — no Tor code, no Tor binary in the repo or the engine fetch (the «Tor Expert Bundle 16.0.4 verified» claim is not in the repo) |
| 3 | Firefox free built-in VPN (Fenix; Guardian + Fastly proxy) | NOT DONE |
| 4 | No empty fields in «✓ … وصل شد (…)» | DONE (RaceProbe.WhereText + test + mutant, 0.12.2-ui) — its test lived in tools/protest, now moved to racetest |
| 5a | Other Wi-Fi on the same adapter = same network (no SSID check) | NOT DONE — NetWatch compares adapter Id only |
| 5b | Warm backup wasted while Wi-Fi is down | PARTLY — FastNetReadyAsync waits for the link + DNS before spending backups; runner-ups are tied to the adapter Id, so 5a breaks it on a different Wi-Fi |
| 5c | First check after Wi-Fi returns fires before DHCP/DNS | PARTLY — reconnect paths wait for NetFix.Ready; the watchdog is re-armed 1.5 s after «up» (NetChangedUi) with no readiness gate |
| 5d | Data usage estimated from the adapter | NOT DONE — MainForm.Tick reads TUN/physical adapter counters; no sing-box stats |
| 6 | Manual method + config/endpoint pick, saved, never silently switched | PARTLY — modes / exits / countries are manual and saved; WarmPlan.Usable keeps fast reconnect inside the choice; no config / endpoint picker for WireGuard / MASQUE / free configs (the only picker was BPB's, removed) |
| 7 | Share on local network (HTTP + SOCKS on LAN, IP:port, firewall rule) | NOT DONE |
| 8 | Google Apps Script relay (several Script IDs, rotation, local cert only with permission) | NOT DONE |
| — | Fast reconnect to warm backup | present (FastReconnect / WarmPlan), kept |

## Stage 1 — BPB panel removed (this round)
See HANDOFF STATUS LOG. Kept on purpose: **BPB-Warp-Scanner** (BpbWarp / BpbWarpScan / bpbtest / bpbmutants) — it is the WARP endpoint
scanner of WireGuard, not the BPB panel; removing it would degrade WireGuard. Owner to confirm; removal = separate stage.
Leftover (dead, harmless): FreeConfig «fragment=» parsing (only BPB links used it; ParseAll(text) passes false).

## Remaining steps (in order)
1. Wait for / fix the full CI of stage 1; ci-gate total 871 (if the count differs, read «mutant lines killed N» in ci-gate and correct it once).
2. Item 5 (Wi-Fi): NetWatch keeps SSID (netsh wlan show interfaces / WlanQueryInterface) → network key = adapter Id + SSID (wired: Id + gateway MAC);
   WarmPlan.Order / FastAsync use that key; NetChangedUi on «up» waits NetFix.Ready before the watchdog probe; usage from sing-box
   (experimental.clash_api on 127.0.0.1:<port> with secret, GET /connections → downloadTotal / uploadTotal) instead of adapter counters. Tests in stabtest / racetest + mutants.
3. Item 7 LAN share: sing-box mixed inbound on 0.0.0.0:<port> (HTTP+SOCKS) only when the user turns it on; show «IP:port» of the uplink;
   `netsh advfirewall firewall add rule name="RahVPN LAN share" dir=in action=allow protocol=TCP localport=<port> profile=private` on, delete on off/exit. cfgtest + workflow check.
4. Item 6: config / endpoint picker row (generalise the removed BPB picker: «خودکار (بهترین)» + saved candidates; chosen → no fallback, E-code + log).
5. Item 2 Tor: pin tor-expert-bundle-windows-x86_64-<ver>.tar.gz (+ arm64 if published) by sha256 in the engine fetch; tor.exe with
   lyrebird (snowflake / obfs4 / meek) ClientTransportPlugin; Snowflake broker via cdn77 front (from Tor Browser's default bridges); webtunnel only from a user-pasted line.
   tor SocksPort → sing-box socks outbound; bootstrap progress parsed from tor's log into the Persian log.
6. Item 3 Firefox VPN: see the feasibility note in HANDOFF (data path = HTTPS CONNECT to <host>.m1.fastly-masque.net:2499 with Proxy-Authorization: Bearer <JWT>, works in sing-box http outbound + tls + headers;
   blocker = getting the JWT: Guardian /api/v1/fpn/token needs a Mozilla-accounts OAuth token for Firefox's own client with the «vpn» service).
7. Item 8 GAS relay.
8. Android parity for everything above.

- 20:20 DONE: 6d62374 full CI 51619460460 green (907 mutants killed); x64 / arm64 / universal zips + sha256 in HANDOFF STATUS LOG.
  Next round = «Owner list for a LATER round» above (+ the other agent's Firefox / Tor notes). Left as is on purpose: the legacy-migration code
  (ProSwitch.SavedMode / CleanLegacyBpb, Methods.IsLegacyBpb) and historical «BPB» comments; Android still has its own BPB code (not touched).
