# HANDOFF — feature/combined-0.12.0: free-route (2026-12-22)

Branch `feature/combined-0.12.0` = hybrid-0.12.0 + proxy-conflict + scan-window + free-configs (merged 4dc6dae, CI 50947832315 green),
then this change (owner's requests 2026-12-22):

1. Chip «رایگان» → «کانفیگ رایگان» (second, wider row; Outline moved to row one). MainForm chipDefs.
2. «کانفیگ رایگان» as a manual exit next to Psiphon / NAT64 (id `free`, Methods.FreeRoute = RoutePlan.FreeId), never in «خودکار»:
   - WireGuard / MASQUE «اتصال WARP» and hybrid «بخش WARP»: `warp-via-free` / `hybrid-warp-via-free` = aether
     `--masque --h2 --upstream socks5://127.0.0.1:<xray>`; its free xray (Candidate.FreeUp) is picked + connected first
     (PrepareFreeAsync, called from PrepareWarpscoutAsync and RunAsync). Ports: aether 10824 / 10864, xray 10892 / 10894.
   - hybrid «بخش مستقیم»: `hybrid-up-free` = the free xray itself as -direct-upstream (10874); when the WARP part is free too, the same xray.
   - Outline / Direct «راه خروج»: branch `outline-free` / `direct-free` — rah-outline finds the bypass (helper 10876 / 10878), then xray
     (10848 / 10858) with FreeConfig.EngineConfig(dialVia: helper) = every server `proxySettings {tag: via, transportLayer: true}` through it.
     The pick's own tests stay direct. Not EngineDirect (traffic enters xray), UdpOk=false (rah-outline relays TCP).
   - Country = the «کانفیگ رایگان» country setting; its row shows in every mode whose exit is `free`.
3. «مسیر کلادفلر» row removed: no option list, no cf.<mode> keys (old saved ones ignored, not re-saved) → the front never starts.
   CfPlan + front plumbing kept (dead path; hybrid / serverless Direct keep their built-in route). cftest/cfmutants updated.
4. Field log 0.12.0+4dc6dae fixes:
   - false E203 in «کانفیگ رایگان» (24/24 answers, exit NL/FR, «خروجی نه IP روش برنده بود نه وارپ»): xray balances best + 3 backups →
     TunCheck.PathFor(free) = Psiphon rule.
   - E130 for AE / GR (lists exist, 4 / 2 configs, parse fine): no cache → fetch ≥ 9 s (NoCacheFetchMs), fastly + gcore jsDelivr mirrors,
     background refill 25 s.

Local (Linux, dotnet 8, EnableWindowsTargeting): app builds; cftest, freetest, tuntest, racetest, scantest, stabtest, bpbtest pass;
xray v25.5.16 `run -test` accepts free-engine-via.json. wstest path checks fail on Linux only (Windows paths).
