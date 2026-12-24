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
