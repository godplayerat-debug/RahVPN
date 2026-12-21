# HANDOFF — feature/scan-window (from feature/conn-time 44003b5)

Owner's field log 2026-12-21 (scan time 10 s, «اسکن کامل تا زمان تعیین‌شده»). Two bugs. Rules: git identity godplayerat-debug <godplayerat@gmail.com>;
never touch dev/main; no merge/tag/release; every fix = a test that fails without it + mutants (all killed); push via GitHub Git Data API
(sandbox helper /workspace/work/scanwin/push.py); CI poll ≤ every 20–30 min, same failure twice → stop and report.

## A) Scans longer than the 10 s scan window
BPB-Warp-Scanner and warpscout (MASQUE) fresh scans take 11–14 s; the pick is at 9.5 s, so good results (masque4 117 ms) came after it.
Plan:
1. `ScanWindow` (ScanGate.cs): a capped scan time gives every fresh scan a «deliver by» moment = 65 % of (scan time − 0.5 s) from «اتصال»
   (10 s → 6.2 s); unlimited = none (unchanged behaviour).
2. BPB (BpbWarp/BpbWarpScan): network test / registration caps and the endpoint count / tries scaled to fit before «deliver by»
   (BPB schedule: last start + 2 s timeout); endpoints handed to the engine as soon as 3 answered or at «deliver by» with ≥ 1
   (the scan keeps running and writes the full ranking to the per-network cache).
3. warpscout: `-stream-json` instead of `-json`; proven (non-torn) endpoints handed over when 3 passed or at «deliver by» with ≥ 1;
   the process keeps running to fill the cache.

## B) wg-nat64-fi passes in-method e2e, then TUN data test 0/3 (DNS too)
Root cause in code: Engines.cs StartTun passed `route_exclude_address` (NAT64 /96s) only for Outline NAT64 (`engineDirect && c.Nat64Active`).
xray (BPB WireGuard over NAT64) and aether (MASQUE over NAT64) relied only on sing-box's process_path rule; their IPv6 packets to the gateway
enter the TUN (address fdfe:dcba:9876::1/126, auto_route) and any miss of the process lookup (UDP on Windows) hits `ip_version 6 → reject`.
Fix: every engine's IPv6 endpoint (aether `--peer [v6]:port`, xray's BPB endpoints) gets a /128 route_exclude_address (gateway /96 when a
NAT64 method has no literal endpoint), merged with the Outline /96 list; hybrid's WARP engines and upstream included.

## Status
- [ ] A implemented + tests + mutants
- [ ] B implemented + tests + mutants
- [ ] CI green, Windows x64 zip size + sha256
