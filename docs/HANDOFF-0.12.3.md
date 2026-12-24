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
