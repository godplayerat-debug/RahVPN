# NEXT steps
State: all code + tests written; tools/fenixtortest ALL OK locally; all 55 fenix/tor mutants killed locally (python harness = same table tools/fenixtormutants.json).
1. CI run 51634481715 (commit 3beb756) started 2026-12-24 ~20:57 Tehran: https://github.com/godplayerat-debug/RahVPN/actions/runs/51634481715 — watch it for this push (Actions, workflow «RahVPN build and test», branch feature/0.13.0-fenix-tor). Fix any red job; known risks:
   - layouttest (third chip row, 1024x768) ; uitest/notiftest/guitest compile with FenixNet (System.Security ref added in uitest.csproj)
   - tor --verify-config step on the real tor.exe ; xray run -test on xray-fenix.json (http outbound `headers`)
2. When green: report run URL, artifacts RahVPN-0.13.0-Windows-x64 / RahVPN-0.13.0-Windows (universal) / arm64 and sha256 of the x64 zip.
3. Untested on a real network: Tor bootstrap through bridges from Iran; Mozilla sign-in (Mozilla VPN Windows login flow) and whether
   /api/v1/fpn/token accepts that token (if 401 → E180; then switch to FxA OAuth with Firefox's VPN scope).
