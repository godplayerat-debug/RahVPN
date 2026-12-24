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

## Progress
- 18:50 branch started; toolchain in sandbox: dotnet 8 (linux-arm64) + pwsh 7.4.6; git over https blocked → push via GitHub Git Data API.
