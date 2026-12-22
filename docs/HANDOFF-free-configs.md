# HANDOFF — feature/free-configs (Windows manual «کانفیگ رایگان»)

Branch `feature/free-configs` from `feature/conn-time` 44003b5. Owner rules: see /workspace/rahvpn-handoff (git identity
godplayerat-debug <godplayerat@gmail.com>; never touch dev/main; no merge/tag/release; every behaviour has a test that fails
without it + mutants in the matching *mutants file, all killed; Windows test build x64 only; poll CI ≤ every 20–30 min;
same CI failure twice → stop and report).

## Feature (owner's spec, 2026-12-21)
- Windows only, manual mode «کانفیگ رایگان» (chip «رایگان»), NOT in Auto, never labelled «مستقیم».
- Source: 0xRadikal/Free-v2ray-Configs `Countries/` (~67 per-country files, MIT; attribution in licenses/Free-v2ray-Configs-*).
- User picks a country or «خودکار». Fetch raw GitHub, jsDelivr mirror fallback, disk cache (used when offline / fetch fails).
- Parse vless / vmess / trojan / ss links into Xray outbounds (bundled bia-pain-bache Xray v25.5.16).
- Staged smart pick: 1) quick TCP/TLS handshake on many in parallel; 2) real HTTP request through Xray (one xray, one SOCKS
  inbound per config) with exit-country check (= chosen country; «خودکار» = any non-IR); 3) 256 KB download on the top few.
  Connect the best; 2–3 warm backups in the same xray (leastLoad balancer + observatory, cost-weighted so the best carries
  traffic while alive). Per-config success history (prefer previously working ones). All inside the scan-time /
  connect-timeout settings.

## Status
(updated with every push — newest first)
- DONE 20:13: CI 50839017431 on 62a8956 fully GREEN (all 10 jobs). Test zip RahVPN-0.12.0-test-Windows-x64.zip = 70,117,087 bytes,
  sha256 39c11592576077ca9e857a473457d0435910f050940c11b26441827322a06c19 (contains engines/Free-v2ray-Configs.LICENSE-MIT.txt +
  NOTICE). CI live pick on the runner: «خودکار» 825 configs → 287/300 reached → 32/32 verified → best ss US 602 ms, 6.2 s;
  engine through 10890 99 ms exit US. NOT field-tested in Iran. Nothing merged/tagged/released.
- 19:40 CI run 50839017431 on 62a8956 (https://github.com/godplayerat-debug/RahVPN/actions/runs/50839017431): unit-free GREEN
  (131 checks, ALL 102 FREE MUTANTS KILLED), unit-cf / unit-go / worker-test green, build-test past «Free configs on the real
  xray.exe» (passed), still running GUI/app steps; unit-race / unit-stab still running (slow runners today).
  LEFT: wait for the whole run green → download artifact RahVPN-0.12.0-test-Windows-x64 → report zip size + sha256 + run link.
  If a job fails: fix with a test, push; same failure twice → stop and report.

## How to test (locally, Linux sandbox)
- `export PATH=/workspace/work/dotnet:$PATH`; `dotnet run --project tools/freetest/freetest.csproj --configfile NuGet.Config` → «ALL FREE CHECKS OK».
- Mutants: `pwsh -NoProfile -Command "& ./tools/freemutants.ps1 -Only @('name1','name2')"` (whole set ≈ 10 min; run in batches
  when a shell call is limited to 2 min). pwsh 7.4 arm64 is in /workspace/work/freecfg/pwsh.
- xray configs: `RAH_FREE_CFGOUT=/tmp/freecfg RAH_FREE_LIST="a.txt;b.txt" dotnet run --no-build --project tools/freetest/freetest.csproj`
  then `xray run -test -c` each (Linux arm64 xray 25.5.16 in /workspace/work/freecfg/xl).
- Live pick: `RAH_FREE_LIVE=DE|auto RAH_XRAY=<xray> dotnet run --no-build --project tools/freetest/freetest.csproj`.
- Other suites touched by the UI change: cftest, stabtest, racetest (net8) pass locally; uitest/layouttest/appmutants are Windows-only (CI).
- App build check: `dotnet build src/app/RahVPN.csproj -c Release --configfile NuGet.Config -p:EnableWindowsTargeting=true`.
- FIX after CI 50837740741 (unit-cf failed: cftest wiring check «locked while connecting» looked for the exact text
  `new Control[] { optBranch, optStrat, optDns, cfCombo }`): free combo now added with `.Append(freeCombo)`; Methods.Lines keeps the
  `"scan.kind=" + ScanKind.Format(FullScan) }` text uimutants needs (free.country via `.Append`); Engines budget line uses named args so
  appmutants' first-match `Methods.ConnectSeconds, Methods.FullScan);` still hits the race budget. Checked every other *mutants.ps1
  pattern still exists; cftest/stabtest/racetest pass locally. Run 50837740741 cancelled.
- FINAL (CI on): 131 freetest checks OK; all 102 mutants in tools/freemutants.ps1 killed locally (run in batches with
  `-Only @(...)`, pwsh 7.4 on Linux; RAH_FREE_STOPFIRST=1 makes a mutant stop at its first FAIL). Added checks for stage time caps
  when a socket ignores its timeout, the pool cap keeping previously working configs, and the real SOCKS5 trace probe
  (FreeProbe.TraceAsync answers at the loc= line; the app's Trace.ProbeAsync reads until close → ~2.3 s on ss in the live run).
  App builds (net48). NEXT: watch CI (jobs build-test incl. «Free configs on the real xray.exe», unit-free, unit-stab uitest with
  the new country-hint check); when green give the owner RahVPN-0.12.0-test-Windows-x64.zip size + sha256 + run link.
  Not done / owner decisions: worker titles for E130–E133 (needs worker deploy); Android port; field test in Iran (raw GitHub
  often filtered → jsDelivr; first connect without cache needs one of them reachable directly).
- WIP 3: tools/freetest (≈100 checks, fake network/xray; RAH_FREE_CFGOUT writes configs for xray -test; RAH_FREE_LIVE=auto|CC +
  RAH_XRAY runs a real pick), tools/freemutants.ps1 (~100 mutants), CI: job unit-free, build-test step «Free configs on the real
  xray.exe», licence in package check, uitest hint check for the country list. Locally (Linux arm64, xray 25.5.16 linux build):
  freetest all OK; every parsed link of 14 real country lists (~2400 configs, incl. US 1368/1370) accepted by `xray run -test`;
  live pick from the sandbox: DE 159 configs → 157 reached → 32/32 verified → best ss DE 295 ms, engine via 10890 OK in ~10 s.
  Mutants not yet run locally at this point.
- WIP 2: app code written, compiles (net48 build on Linux with -p:EnableWindowsTargeting=true):
  FreeConfig.cs (parse/configs/budget/history), FreeConfigScan.cs (fetch+cache, stages, FreeProbe), Mode.Free=8, Engines.cs
  (Candidate(bool free), RunFreeAsync, RealFreeIo, xray.exe required), MainForm (9th chip «رایگان» in row 1 = 5 chips,
  «کشور کانفیگ» row, log lines), Methods free.country, Errors E130–E133 (worker titles NOT added — worker deploy is separate),
  UiText. NOT yet: tools/freetest + freemutants.ps1, CI job, xray -test step, package check, local run against real lists.
- WIP 1: branch created, licence + notice, this doc.

## Plan / files
- src/app/Rah/FreeConfig.cs — pure logic: country table, URLs, link parsing → Xray outbound JSON, scan/engine configs,
  budget split, ranking, history format, exit check. Tested by tools/freetest (+ tools/freemutants.ps1).
- src/app/Rah/FreeConfigScan.cs — runtime: fetch+cache, stages 1–3 with injectable probes (fakes in freetest).
- Engines.cs: Mode.Free candidate (xray on port 10890), RunFreeAsync; MainForm: chip + country row; Methods: free.country.
- CI: job unit-free (freetest + freemutants), build-test step `xray run -test` on generated configs, package check for the licence.
