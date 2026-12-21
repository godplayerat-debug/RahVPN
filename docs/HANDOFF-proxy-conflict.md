# HANDOFF — feature/proxy-conflict (from feature/conn-time 44003b5)

Owner report 2026-12-21: E203 «…اگر VPN/پروکسی دیگری روشن است آن را ببندید» and intermittent no-connect, with no other proxy running.
Field state of the owner's PC: HKCU Internet Settings ProxyEnable=0 + stale ProxyServer=127.0.0.1:20809 (MLM VPN; its xray listens
20085/20808/20809), socksproxy.exe on 127.0.0.1:8123, Tailscale adapter up, Cloudflare warp-svc installed. MLM VPN must never be touched.

## What we found
- RahVPN has NO foreign-proxy detector. It never reads ProxyEnable/ProxyServer/AutoConfigURL, never counts local listeners or other
  adapters (Tailscale/warp-svc) — `grep -i "ProxyEnable|ProxyServer|AutoConfigURL" src/app` = nothing. The in-tunnel probes use their own
  socket client (ProbeHttp, no system proxy). Our fixed ports (10811–10880) do not collide with 20085/20808/20809/8123.
- The only «close another VPN/proxy» text is `PostTun.HintLeak` (TunGate.cs), shown when the post-TUN check's verdict is `CritExit`
  (exit = «your real IP before the tunnel», IPv6 own, or Iran).
- Cause 1 (false leak): `ConnectAsync` started `TunProbe.RealIpAsync` («real IP before the tunnel») at its very top, BEFORE RaceAsync's
  KillStrays/EnsureClean. With a leftover RahVPN TUN (previous session, crashed run, incomplete teardown) the probe measured the OLD tunnel's
  exit; the new tunnel of the same method (Psiphon / NAT64 gateway) exits from the same IP → «exit = your real IP» → HintLeak.
- Cause 2 (intermittent no-connect / leftover TUN that cleanup can't remove): `Proc.KillStrays/CountOurs` only matched engines from THIS
  install's engines folder (+ rah-outline). The owner runs builds from several folders (C:\RahVPN-test\…). An orphan aether / sing-box /
  xray / psiphon from another RahVPN folder kept the fixed method ports (E108, engines can't bind) and, for sing-box, the RahVPN TUN.

## Change (WIP commit 1)
- New `src/app/Rah/OwnLeftovers.cs` (pure): `Classify(exe, name, ourEngines, exists, appLive)` → Ours / OrphanRah / LiveRah / Foreign.
  RahVPN engines folder = folder named `engines` containing `rah-outline.exe`. Other RahVPN folder is removable only if no RahVPN app
  (non-engine process) runs from its root; any lookup error → leave it alone. Everything else (MLM xray, socksproxy, tailscaled, warp-svc,
  other sing-box) = Foreign, never killed. `MeasureAfterCleanup(leftovers, cleanup, measure)` = clean RahVPN leftovers first, then probe.
- Engines.cs: KillStrays + CountOurs use `OwnLeftovers.Removable(Whose(x, n))`; ConnectAsync's beforeTask =
  `OwnLeftovers.MeasureAfterCleanup(() => Leftovers() != null, KillStrays + EnsureClean, RealIpAsync)`.
- Tests: tools/racetest/P.cs block «0.12.0-proxy-conflict» (top of Main); racetest.csproj compiles OwnLeftovers.cs (prop OwnLeftoversSrc).
- Mutants: tools/racemutants.ps1 key `own` (+ `own-eng-*` wiring mutants), 22 mutants.

## Not done / decided
- Dynamic port picking (fixed ports are woven through Engines/RoutePlan/configs) NOT done: the ports were held by RahVPN orphans, which
  are now cleaned; a foreign holder still gets E108 as before.

## Verified locally (sandbox, net8)
- racetest: all 19 «own:» checks pass; the only failures seen were the pre-existing real-socket timing checks (different one each run,
  machine under load), unrelated.
- All 22 new mutants killed, each by an «own:» check (run with a python re-implementation of racemutants.ps1, only own-* keys).
- App (net48) compiles.

## Next steps
1. CI on the final commit (.github/workflows/rahvpn.yml): race-test + racemutants must be green.
2. Give owner the Windows x64 zip (size + sha256 + run link). No merge/tag/release without his order.
