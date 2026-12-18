# RahVPN 0.11.6 — handoff (branch `feature/stability-0.11.6`)

Kept up to date with each push so another person/AI can continue. Doc-only pushes use `[skip ci]`; the CI result
that counts is the last code commit's run (listed below).

## Rules (from the owner)
- Push only to `feature/stability-0.11.6`. No merge, tag, release or deploy without the owner's explicit order. Never touch `dev`.
- Every bug fix has a test that fails without it (REPRO) + mutants in `tools/*mutants.ps1` that the tests kill.
- Windows test builds: x64 only. 150 s connect watchdog in field tests. Keep PcBridge.exe bypassed (split.txt).
- Don't touch 0.11.3, MLM VPN, Mozilla VPN, Tailscale, warp-svc, xray on the owner's PC.
- Always record a no-VPN speed baseline in the same field session. After testing: app closed, disconnected,
  no leftover scheduled tasks, direct internet works.
- Never print tokens/keys. Talk to the owner in short Persian.

## Commits on this branch (newest first)
| remote | what | tests |
|---|---|---|
| 6f0d008 (local 9266bbd) | Auto E102 under load: race engines start in waves (StartPlan in ScanPlan.cs). Wave 0 = methods with an answering scanned endpoint + plain Psiphon pair; wave 1 (+5 s) = other WARP engines; wave 2 (+10 s) = Outline/Direct strategy search, gool/mim/gool-classic, psiphon-cdn, masque-h3. Only with ≥ 8 methods and ≥ 1 fast one (manual modes unchanged). | scantest REPRO + 6 scanmutants |
| a7d7805 | LinkHealth restart gap for Psiphon engines = max(10, 1.5×connect+5) cap 60 s; auto-reconnect waits too | stabtest REPRO + 3 mutants |
| 1cb3e55 | stabmutants pattern fix | — |
| b8917b7 | Psiphon races a second plain Psiphon pinned to NL (psiphon-nl, port 10822), half tries each | scantest + 4 mutants |
| 88eff3e | watchdog probe timeout follows tunnel RTT (Psiphon false E301) | stabtest + 3 mutants |
| earlier | 0cb9a82 engines' TCP 53 not hijacked; 877487b speed meter backlog; f1426c6 DNS over TCP 53 when DoH blocked; 58bb870 layouttest fixes; 614c60c…642dfc2 (E301 diag, Direct=direct-pure, route/DNS cleanup, UI) | see commit messages |

## CI
- 50302427673 (a7d7805): in progress at 17:08 (superseded by 6f0d008).
- 50306052687 (6f0d008 = latest code): in progress at 17:20. Need: green + x64 test artifact + sha256 (check ≤ 3 times, ≥ 15 min apart; a run takes 35-60 min). If red: fix with test.

## Field results (owner's PC DESKTOP-V2ORS14, via PC Bridge, local builds)
No-VPN baseline 16:52: down 497-844 KB/s, up 314-378 KB/s; 17:00-17:03: down 682-993, up 251-606 KB/s.

| run (build) | connect | winner / exit | TUN down / up KB/s | stalls (60 s) | E301 |
|---|---|---|---|---|---|
| Auto 16:25 (b8917b7, before waves) | E102 after 90 s | — | — | — | — |
| w-auto1 (9266bbd) | 16.6 s | psiphon FR/CDG | 173-455 / 257-333 | 0 fail, max gap 3.5 s | 0 |
| w-auto2 (9266bbd) | 15.3 s | psiphon FR/CDG | 378-382 / 210-389 | 0 fail, gap 2.5 s | 0 |
| w-auto3 (9266bbd) | 15.3 s | psiphon FR/CDG | 397-423 / 147-205 | (run cut short? see run.txt) | 0 |
| p-nofix Psiphon (9266bbd) | 10.2 s | psiphon FR/CDG | 408-410 / 312-317 | see run.txt | 0 |
| p-fix1 Psiphon (9266bbd) | 16.3 s | psiphon FR/CDG | 432-437 / 304-324; again at age 10 min: 358-454 / 336-401 | 180 s at age 10-13 min: 87 ok, 0 fail, max gap 2.5 s | 0 in 13 min, no engine restart |
| p-fix2 Psiphon (9266bbd), 17:19-17:24 | 15.5 s | psiphon FR/CDG | 366-384 / 322-342 (after 3 min: 384 / 342) | 180 s: 85 ok, 0 fail, max gap 2.8 s | 0 |
| p-fix3 | not run (quota) | | | | |
With waves, 5 methods connected in 2-6 s (psiphon, masque-nat64-fi, wg-nat64-fi, wg, gool-classic) vs 0 in 90 s before.

## Investigations
### Auto E102 under load (fixed in 6f0d008)
Evidence: `C:\RahVPN-test\field118\auto-nl\app-new.log`, `C:\RahVPN-test\nodata1634\aether-wg.peer.log`, `aether-wg-nat64-fi.peer.log`:
the app scan had measured WG 188.114.97.133:3138 at 95 ms, but with 21 engines starting at once the same peer
handshook with rtt 6.2-6.5 s, missed PeerFallbackSec (8 s) and fell back to a full engine scan → more load → nothing.
### Psiphon «no data» right after TUN (open)
Hypothesis "TUN/route change cuts Psiphon's open server connections" was tested with `psiconn.ps1` (logs established
TCP remotes of psiphon-tunnel-core/aether every 0.7 s + TUN up/down): run p-nofix, `C:\RahVPN-test\field118\p-nofix\conns.txt`.
Result: the WINNER's connection (psiphon-tunnel-core 30480 → 172.232.53.100:443) stayed ESTABLISHED from before TUN up
(17:01:24.9) until disconnect (17:03:19) and data flowed (≈410 KB/s). Connections that vanished right after TUN up
belonged to race losers being cleaned up. → Hypothesis NOT confirmed; a route_exclude fix for engine flows was written
(patch kept locally, not pushed: `/workspace/work/stab116/0001-0.11.6-fix-engines-open-TCP-connections-stay-outside.patch`).
The earlier no-data cases (16:15-16:34) were long Psiphon re-establish + restarts 10 s apart; a7d7805 addresses that.
Still unexplained: 16:42:27 psiphon after TUN got 0/3 in 11 s (run was cancelled at 16:42:38, `field118\psigap2\app-new.log`).
### Second race at 16:42 (psigap2)
No automatic path logs nothing: at 16:41:31 «قطع شد» without a reason and a new connect 33 s later = manual
Disconnect/Connect clicks (most likely the owner at the PC). That race picked plain psiphon by score (120 ms, 355 KB/s
vs wg-psiphon 152 ms, 280 KB/s) — correct by the rules.

## Open issues
1. Psiphon long runs: 2 of 3 done (p-fix1 13 min, p-fix2 4 min, both clean). Run 1 more ×≥3 min (`run121.ps1 -List 'p2:4,p3:4' -StallSec 180`). The a7d7805 restart-gap path was NOT exercised (no E301 happened).
   Field-task gotcha: the laptop runs on battery; scheduled tasks need `New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries`, otherwise they stay Queued or get killed (RahSeq122 died 0x8007042B at ~17:05).
2. Auto picks Psiphon (FR) over WG (IR exit, better score) because Auto prefers a foreign exit; masque-nat64-fi/wg-nat64-fi (FI exit)
   were not finalists since phase 2 takes the top 3 by ping. Consider: foreign NAT64 WARP into phase 2.
3. Psiphon upload: in these runs 147-389 KB/s (baseline 251-606), not failing; earlier SOCKS upload 0 in psigap2 was the manual disconnect.
4. CI green + artifact for the newest code commit.

## How to build / test
- Sandbox: `export PATH=/tmp/dotnet:$PATH` (dotnet 8 SDK). App: `dotnet build src/app/RahVPN.csproj -c Release --configfile NuGet.Config -o OUT` (net48 exe, version 0.11.6+<commit>).
- Tests: `dotnet run --project tools/{scantest,stabtest,racetest,tuntest,latencytest} --configfile NuGet.Config -f net8.0`.
- Mutants: `tools/*mutants.ps1` (pwsh, CI). Without pwsh: `/workspace/work/stab116/mut.sh PROJ PROP SRC 'pattern' 'replacement' NAME`.
- Push: GitHub API commit builder `/workspace/work/stab116/apipush.py feature/stability-0.11.6 <expected remote prefix> <local commit>`.

## How to field-test (owner's PC through PC Bridge; terminal only, no GUI clicking by Hark)
- `/workspace/work/pcbridge/pcb.sh TOOL 'JSON'` (key from upload; never print). Upload: `/workspace/work/stab116/up.sh LOCAL 'C:\path'`.
- Scripts on PC: `C:\RahVPN-test\run121.ps1 -List 'name:modeIdx,…' -Dir <copy dir> -Exe <exe> [-StallSec 180] [-Conns]` (no-VPN baseline,
  then per run `field121.ps1`: connect, trace, http, 2× speed TUN/SOCKS, stall monitor, disconnect, leftovers). Mode index: 0 Auto, 4 Psiphon.
  The app is elevated, so run via a scheduled task with RunLevel Highest (e.g. RahSeq121/RahSeq122) and DELETE the task afterwards.
- Results: `C:\RahVPN-test\field118\seq.log` and `field118\<name>\{run.txt,app-new.log,conns.txt,*.png}`.

## State at end of session (17:25)
- PC: RahVPN closed, no engines, no RahVPN adapters, all Rah* scheduled tasks removed (incl. old RahField116), settings restored, direct internet OK (IP 5.121.239.128).
- Next steps: (1) CI 50306052687 result + artifact sha256; (2) 1 more Psiphon long run; (3) Auto finalists: let a foreign-exit NAT64 WARP reach phase 2;
  (4) only if a no-data-after-TUN case reproduces with conns.txt evidence, revisit the engine-flow route-exclude patch.
