# HANDOFF — RahVPN 0.12.3 (branch feature/0.12.3) — STATUS LOG, newest at the bottom

Scope, status table and remaining steps: docs/NEXT-0.12.3.md. Earlier history: docs/HANDOFF-pro-panels-0.12.2.md.

## Shared decisions
- 0.12.3 starts from 97324b8 (code 9fee16c, last green Windows build 0.12.2+9fee16c, CI 51595839519).
- «BPB» removed = the BPB **panel** feature of 0.12.2 (Cloudflare deploy, «پنل‌ها», «کانفیگ‌های BPB» mode 9, BPB exits in every «راه خروج» list,
  «کانفیگ BPB» picker, «گزینه‌های حرفه‌ای» switch which gated only that, protest / promutants / unit-pro CI job, bundled worker.js + its licence).
  Kept: BPB-Warp-Scanner (WARP endpoint scan of WireGuard; GPL-3.0 port), pending the owner's word.
- Saved 0.12.2 state stays safe: settings mode 9 → «خودکار» (MainForm.SavedMode, was clamped to «کانفیگ رایگان»); a saved «bpb» exit in
  methods.txt runs as the list's first option (Methods.Effective → Find(l, id)); id\bpb\ and pro.txt are simply no longer read.
- Error codes E134–E139 / E146–E148 retired with the panel (not reused).

## Firefox built-in VPN — feasibility (research 2026-12-24, sources read)
- Firefox source toolkit/components/ipprotection: GuardianClient (endpoint https://vpn.mozilla.com, GET /api/v1/fpn/token with
  `Authorization: Bearer <FxA OAuth token>` → JSON {token: JWT}; 401 / 403 not entitled / 429 quota / 451 region unavailable),
  IPPFxaActivateAuthProvider (token = fxAccounts.getOAuthToken({service: "vpn"}) — Firefox's own signed-in Mozilla account; enrolment
  POST /api/v1/fpn/activate or the hidden-browser /api/v1/fpn/auth flow), server list = Remote Settings collection «vpn-serverlist»
  (public: 35 records, e.g. REC p.m1.fastly-masque.net:2499, DE muc139.m1.fastly-masque.net:2499), protocol «connect» (HTTPS CONNECT) or «masque».
- Checked live from the sandbox: `CONNECT example.com:443` to https://p.m1.fastly-masque.net:2499 without a token → `400 Bad Request (JWT)`,
  `x-fastly-proxy-auth-failed: parse_failure` — so the data path is a plain HTTPS proxy with a bearer JWT (sing-box http outbound + tls + headers can carry it; TCP only).
- Blocker: the JWT. Guardian accepts only OAuth tokens of Mozilla's own Firefox client (scope of the «vpn» service). A third-party app has no
  registered client; doing it would mean impersonating Firefox's OAuth client (sign-in with the Mozilla-accounts protocol under Firefox's client id),
  which is against Mozilla's terms and can break any day. Iran: Guardian answers 451 by region (activation from an Iranian IP is expected to fail;
  a sign-in through another RahVPN method first may pass). Not implemented; decision needed from the owner (see NEXT step 6).

## STATUS LOG
- 2026-12-24 (agent 0.12.3-stage1): BPB panel removed (app, tests, CI, licences), version 0.12.3, WhereText test + 3 mutants moved to racetest,
  2 new ui mutants (saved BPB mode / exit). Local (linux, dotnet 8 + pwsh 7.4): app + uitest + every tool project build; racetest, tuntest,
  freetest, stabtest, cftest OK; workflowtest ALL OK; 3 new race mutants killed. wstest has the same 3–4 Linux-only path FAILs as the
  unmodified 9fee16c (Windows paths), not a regression. ci-gate EXPECTED_MUTANTS_TOTAL 1224 → 871 (pro −348, race −2+3, ui −8+2).
  Full CI: see the next entry.

## ⚠ TWO AGENTS ON THIS BRANCH (2026-12-24 19:25, agent «0.12.3-bpb-full», Windows) — read before pushing
- Two agents were dispatched on feature/0.12.3 at the same time: «0.12.3-stage1» (commit fa6cd57, scope above) and «0.12.3-bpb-full»
  (commits e594ca9, c99b3f7 and the one after this entry). fa6cd57 was built on c99b3f7 but its tree is inconsistent: its Engines.cs still
  calls BpbWarpScan / BpbWarp / BpbPlan while c99b3f7 had already deleted BpbWarp.cs / BpbWarpScan.cs → its full CI 51615262442 cannot build.
- Owner order given to «0.12.3-bpb-full» (latest, verbatim intent): «REMOVE EVERYTHING RELATED TO BPB from the WINDOWS app» incl. **BPB-Warp-Scanner**
  (and rah-bpb workers), keep «پنل‌ها» for later rounds (owner list: «better UI on connect screen and «پنل‌ها»»), keep fast reconnect, Android untouched.
  So from here the branch follows that scope: BPB-Warp-Scanner removed too (WireGuard / WireGuard-over-NAT64 endpoints come from the app's own
  handshake scan EndpointScan «wg4» / «wg-nat64-<cc>» again — the pre-0.12.0-test path, still present and tested by scantest), xray.exe taken
  from upstream XTLS/Xray-core v25.5.16 (same version; was the bia-pain-bache fork), the «گزینه‌های حرفه‌ای» switch + an empty «پنل‌ها» page kept
  (ProSwitch.cs + ProPanels.cs), protest kept for the non-BPB checks it carried (free-config scan reasons / ports, TunCheck.Complete, sleep note,
  stamped log, WhereText, Q1 wait …) + its mutants. fa6cd57's Firefox research and remaining-steps list are kept (NEXT «Later rounds»).
- Whoever pushes next: fetch the head first; never overwrite the other agent's commit blindly (Git Data API, parent = current head).
- 2026-12-24 ~20:00 (agent «0.12.3-bpb-full», continued): protest P2–P5 cleaned of BPB (non-BPB checks kept), promutants 277 → 99 (all killed
  locally), uitest «پنل‌ها» check without the BPB list, uimutants 27 → 24, uishots / guitest / hybridapptest / licenses/SOURCES.md without BPB,
  EXPECTED_MUTANTS_TOTAL 907. Local (linux, dotnet 8 + pwsh 7.4): app + uitest build; protest, racetest, tuntest, freetest, cfgtest, cftest,
  stabtest, scantest, pooltest, latencytest, teltest OK; workflowtest ALL OK; wstest only the known 4 Linux-path FAILs. Full CI: next entry.
- 2026-12-24 ~20:20: full CI «RahVPN build and test» run 51619460460 on 6d62374 = **success** on the first try (every job green, ci-gate:
  mutant lines killed 907, problems 0; app log shows 0.12.3+6d62374; no BPB file / worker.js in the packages). Zips (CI artifacts, retention per repo setting):
  - RahVPN-0.12.3-test-Windows-x64.zip — sha256 af92a0b4ec9af095b13df31f4e40f426d6a1319baabd3b96b465c8721464b236 — https://github.com/godplayerat-debug/RahVPN/actions/runs/51619460460/artifacts/17782411307
  - RahVPN-0.12.3-test-Windows-arm64.zip — sha256 288fe6913222067d842fb30c06d830373f378691dc47e085ee494007937f883f — https://github.com/godplayerat-debug/RahVPN/actions/runs/51619460460/artifacts/17781509196
  - RahVPN-0.12.3-test-Windows.zip (universal) — sha256 9162890dd519849cfe9b64513b3ca6af7fbdbedea24f5b2c91517766e7edff3a — https://github.com/godplayerat-debug/RahVPN/actions/runs/51619460460/artifacts/17783302201
  (sha256 of the inner zip; GitHub's artifact wrapper zips differ.) BPB removal round DONE for Windows; Android untouched.
