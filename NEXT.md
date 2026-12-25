# NEXT steps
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
