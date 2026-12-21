# 0.12.0-nat64gw: each «دروازهٔ NAT64» check (tools/nat64test) must fail without the part it covers. Nat64Plan.cs / RoutePlan.cs / Methods.cs
# are compiled into nat64test from a mutated copy (-p:<Prop>=copy); Engines.cs / MainForm.cs / EndpointScan.cs / WarpscoutScan.cs wiring is read
# as text (RAH_N64_SRC=<rel>=<copy>, no rebuild).
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
$files = @{ plan = 'src/app/Rah/Nat64Plan.cs'; route = 'src/app/Rah/RoutePlan.cs'; methods = 'src/app/Rah/Methods.cs'; eng = 'src/app/Rah/Engines.cs'; mf = 'src/app/Rah/MainForm.cs'; es = 'src/app/Rah/EndpointScan.cs'; ws = 'src/app/Rah/WarpscoutScan.cs' }
$props = @{ plan = 'Nat64PlanSrc'; route = 'RoutePlanSrc'; methods = 'MethodsSrc' }
$mutants = [ordered]@{
  'n64-pool-not-extended' = @('plan', ("`t`t(`"de2`", `"2001:67c:2960:6464::`", `"level66، آلمان`"),`n"), '')
  'n64-pool-no-trex' = @('plan', ("`t`t(`"fi2`", `"2001:67c:2b0:db32:0:1::`", `"Trex، تامپره`"),`n"), '')
  'n64-pool-no-us' = @('plan', ("`t`t(`"us`", `"2602:fc59:b0:64::`", `"ZTVI، فرمونت`"),`n"), '')
  'n64-country-keeps-digit' = @('plan', 'return s.TrimEnd(''0'', ''1'', ''2'', ''3'', ''4'', ''5'', ''6'', ''7'', ''8'', ''9'');', 'return s;')
  'n64-offered-in-auto' = @('plan', 'Offered(Mode m) => m is Mode.Foreign or', 'Offered(Mode m) => m is Mode.Auto or Mode.Foreign or')
  'n64-offered-in-psiphon' = @('plan', 'Offered(Mode m) => m is Mode.Foreign or', 'Offered(Mode m) => m is Mode.Psiphon or Mode.Foreign or')
  'n64-hybrid-not-offered' = @('plan', ' or Mode.Direct or Mode.Hybrid;', ' or Mode.Direct;')
  'n64-countries-not-filtered' = @('plan', 'return Countries.Where(c => have.Contains(c.Cc)).Select(c => c.Cc).ToArray();', 'return Countries.Select(c => c.Cc).ToArray();')
  'n64-outline-uses-warp-pool' = @('plan', '=> m is Mode.Outline or Mode.Direct ? bookNames', '=> m is Mode.Outline or Mode.Direct ? Pool.Select(p => p.Id)')
  'n64-no-auto-option' = @('plan', 'new[] { (Auto, "خودکار (سریع‌ترین)",', 'new[] { ("de", "خودکار (سریع‌ترین)",')
  'n64-choice-not-checked' = @('plan', '!string.IsNullOrEmpty(saved) && saved != Auto && countries != null && countries.Contains(saved) ? saved : null;', '!string.IsNullOrEmpty(saved) && saved != Auto ? saved : null;')
  'n64-rah-arg-missing' = @('plan', 'string.IsNullOrEmpty(cc) ? "" : " -nat64-country " + cc;', '"";')
  'n64-port-clash-outline' = @('plan', 'internal const int PortBase = 10900;', 'internal const int PortBase = 10840;')
  'n64-port-same-family' = @('plan', 'PortBase + i + (wg ? 0 : 20);', 'PortBase + i;')
  'n64-sitout-ignored' = @('plan', 'var live = pool.Where(g => sitOutIds == null || !sitOutIds.Contains(g.Cc)).ToList();', 'var live = pool.ToList();')
  'n64-all-out-nothing-runs' = @('plan', 'if (live.Count == 0) { live = pool.ToList(); p.AllSatOut = p.SatOut.Count > 0; p.SatOut.Clear(); }', '')
  'n64-country-ignored' = @('plan', 'if (string.IsNullOrEmpty(country)) { p.Primary = live; return p; }', '{ p.Primary = live; return p; }')
  'n64-silent-fallback' = @('plan', 'if (mine.Count == 0) { p.Primary = live; p.FellBack = true; return p; }', 'if (mine.Count == 0) { p.Primary = live; return p; }')
  'n64-no-auto-fallback' = @('plan', 'p.Fallback = live.Where(g => !mine.Contains(g)).ToList();', 'p.Fallback = new List<(string, string)>();')
  'n64-fallback-in-primary' = @('plan', 'p.Country = country; p.Primary = mine;', 'p.Country = country; p.Primary = live;')
  'n64-spread-not-round-robin' = @('plan', 'for (int i = 0; groups.Any(g => i < g.Count); i++) foreach (var g in groups) if (i < g.Count) l.Add(g[i]);', 'foreach (var g in groups) l.AddRange(g);')
  'n64-ids-mix-families' = @('plan', 'string pre = wg ? "wg-nat64-" : "masque-nat64-";', 'string pre = "wg-nat64-";')
  'n64-sitout-cooldown-short' = @('plan', 'internal const double CooldownSec = 600;', 'internal const double CooldownSec = 60;')
  'n64-answer-does-not-end-sitout' = @('plan', 'if (answered > 0) { outs.Remove(key); return false; }', 'if (answered > 0) return false;')
  'n64-sitout-without-scan' = @('plan', 'if (scanned <= 0) return false;', '')
  'n64-sitout-every-network' = @('plan', 'if (kv.Value.Uplink == null || uplink == null || kv.Value.Uplink == uplink) r.Add(kv.Key);', 'r.Add(kv.Key);')
  'n64-sitout-never-expires' = @('plan', 'foreach (var k in outs.Where(kv => now - kv.Value.At >= TimeSpan.FromSeconds(CooldownSec)).Select(kv => kv.Key).ToList()) outs.Remove(k);', '')
  'n64-fallback-line-silent' = @('plan', ("`t`t`t`t? `$`"⚠ دروازهٔ NAT64 {CountryName(chosen)} ({family}): هیچ دروازهٔ {CountryName(chosen)} قابل اجرا نیست → خودکار (سریع‌ترین): `""), ("`t`t`t`t? `$`"دروازهٔ NAT64 ({family}): `""))
  'n64-sitout-not-logged' = @('plan', ("`t`tif (p.SatOut.Count > 0)`n"), ("`t`tif (false)`n"))
  'n64-engine-fallback-says-direct' = @('plan', '(NAT64 عمومی؛ مستقیم نیست)";', '(مستقیم)";')
  'n64-route-old-pool' = @('route', 'internal static readonly (string Cc, string Prefix)[] Nat64Prefixes = Nat64Plan.Pool.Select(p => (p.Id, p.Prefix)).ToArray();', 'internal static readonly (string Cc, string Prefix)[] Nat64Prefixes = Nat64Plan.Pool.Take(3).Select(p => (p.Id, p.Prefix)).ToArray();')
  'n64-route-pick-ignored' = @('route', ("`t`t`tl.AddRange(Nat64Items(wg, pick, 0));"), ("`t`t`tl.AddRange(Nat64Items(wg, Nat64Plan.Choose(Nat64Prefixes, null, null), 0));"))
  'n64-route-fallback-at-once' = @('route', 'var it = It(g, delay + Nat64Plan.FallbackSec);', 'var it = It(g, delay);')
  'n64-route-fallback-not-marked' = @('route', 'it.GwFallback = true; it.Fallback', 'it.Fallback')
  'n64-route-fallback-not-noted' = @('route', 'it.GwFallback = true; it.Fallback = Nat64Plan.FallbackNote(pick.Country, wg);', 'it.GwFallback = true;')
  'n64-route-masque-wg-fallback-wrong-pick' = @('route', 'foreach (var it in Nat64Items(true, wgPick, MasqueNat64FallbackSec))', 'foreach (var it in Nat64Items(true, pick, MasqueNat64FallbackSec))')
  'n64-route-masque-wg-fallback-gone' = @('route', ("`t`t`t`tforeach (var it in Nat64Items(true, wgPick, MasqueNat64FallbackSec))"), ("`t`t`t`tforeach (var it in new List<PlanItem>())"))
  'n64-route-old-ports' = @('route', 'Nat64Plan.PortOf(g.Cc, true), d)', '10830, d)')
  'n64-route-foreign-no-masque' = @('route', '=> Nat64Items(true, wgPick, 0).Concat(Nat64Items(false, masquePick, 0)).ToList();', '=> Nat64Items(true, wgPick, 0).ToList();')
  'n64-route-hybrid-choice-ignored' = @('route', 'var order = pick.Country != null ? pick.Primary.Concat(Nat64Plan.Spread(pick.Fallback)).ToList() : Nat64Plan.Spread(pick.Primary);', 'var order = Nat64Plan.Spread(pick.All);')
  'n64-route-hybrid-default-always-fi' = @('route', 'var g = pick.Country != null ? order[0] : order.Where(x => x.Cc == "fi").DefaultIfEmpty(order[0]).First();', 'var g = Nat64Prefixes[1];')
  'n64-methods-not-saved' = @('methods', ("`t`t`t.Concat(Nat64Plan.Keys.Select(k => (k, Nat64Gateways(Enum.GetValues(typeof(Mode)).Cast<Mode>().First(m => Nat64Plan.Key(m) == k))))).ToArray();"), ("`t`t`t.ToArray();"))
  'n64-eng-country-not-read' = @('eng', 'string n64cc = Methods.Nat64Country(m);', 'string n64cc = null;')
  'n64-eng-sitout-not-applied' = @('eng', 'var n64Out = Nat64Plan.SitOut.Shared.Active(NetWatch.UplinkId, RouteCuts.Now);', 'var n64Out = new HashSet<string>();')
  'n64-eng-warp-plan-no-pick' = @('eng', 'v6, hasPs, wg ? wgPick : msPick, wgPick))', 'v6, hasPs))')
  'n64-eng-foreign-old-loop' = @('eng', 'foreach (var it in RoutePlan.ForeignNat64(wgPick, msPick)) l.Add(Aether(it));', 'foreach (var it in RoutePlan.ForeignNat64(Nat64Plan.Choose(RoutePlan.Nat64Prefixes, null, null), Nat64Plan.Choose(RoutePlan.Nat64Prefixes, null, null))) l.Add(Aether(it));')
  'n64-eng-hybrid-no-choice' = @('eng', 'l.Add(new Candidate(true, v6, hasPs, wgPick, n64cc));', 'l.Add(new Candidate(true, v6, hasPs));')
  'n64-eng-hybrid-upstream-no-country' = @('eng', '? new Candidate(up.Name, up.Port, up.Port, v6, up.Args, "", n64Country)', '? new Candidate(up.Name, up.Port, up.Port, v6, up.Args, "")')
  'n64-eng-rah-no-country' = @('eng', '$" -nat64 {Methods.Nat64Arg}" + Nat64Plan.RahArg(n64Country) +', '$" -nat64 {Methods.Nat64Arg}" +')
  'n64-eng-outline-no-country' = @('eng', 'psb + (rg != null ? " --psiphon-region " + rg : ""), n64cc));', 'psb + (rg != null ? " --psiphon-region " + rg : "")));')
  'n64-eng-fallback-silent' = @('eng', ("`t`t`t`tif (Nat64FellBack) Notice = Nat64Plan.EngineFallbackLine(Nat64Country, st.Gw);`n"), '')
  'n64-eng-stats-not-parsed' = @('eng', 'case "n64fb": o.N64Fallback = kv[1] == "1"; break;', '')
  'n64-eng-gwfallback-lost' = @('eng', 'FallbackNote = it.Fallback, GwFallback = it.GwFallback };', 'FallbackNote = it.Fallback };')
  'n64-eng-fallbacks-not-dropped' = @('eng', ("`t`t`t`tif (!c.GwFallback)`n"), ("`t`t`t`tif (false)`n"))
  'n64-eng-plan-not-logged' = @('eng', 'foreach (var line in Nat64Plan.Lines("WireGuard", n64cc, wgP)) log.Report(line);', '{ }')
  'n64-eng-bpb-no-sitout' = @('eng', ("`t`t`t`tforeach (var kv in t.Result.ByCc) Nat64Report(`"wg-nat64-`" + kv.Key, kv.Value.Scanned, kv.Value.Ranked.Count, n64Net, log);`n"), '')
  'n64-eng-ws-no-sitout' = @('eng', ("`t`t`t`tforeach (var kv in t.Result.Keys) Nat64Report(kv.Key, kv.Value.Scanned, kv.Value.Ranked.Count, wsNet, log);`n"), '')
  'n64-eng-scan-no-sitout' = @('eng', ("`t`t`t`tforeach (var kv in sr.Nat64) Nat64Report(kv.Key, kv.Value.Scanned, kv.Value.Answered, NetWatch.UplinkId, log);`n"), '')
  'n64-es-no-counts' = @('es', ("`t`t`t`tif (cc != null) res.Nat64[key] = (pool.Count, ok1);`n"), '')
  'n64-ws-no-scanned' = @('ws', 'Scanned = res?.Total ?? 0 };', '};')
  'n64-ui-row-hidden' = @('mf', 'n64Shown = n64Combo != null && Nat64Plan.Offered(m) && UsesNat64(m);', 'n64Shown = false;')
  'n64-ui-row-not-laid-out' = @('mf', ("`t`tif (n64Combo != null && n64Shown) Row(n64Lbl, n64Combo, n64Desc);"), ("`t`tif (false) Row(n64Lbl, n64Combo, n64Desc);"))
  'n64-ui-all-countries' = @('mf', 'var opts = Methods.Nat64Gateways(m);', 'var opts = Methods.Nat64Gateways(Mode.Hybrid);')
  'n64-ui-shows-auto' = @('mf', 'var ns = Methods.Find(opts, Methods.Route(Nat64Plan.Key(m)));', 'var ns = opts[0];')
  'n64-ui-not-saved' = @('mf', ("`t`tMethods.SetRoute(key, (n64Combo.SelectedItem as Opt)?.Id ?? Nat64Plan.Auto);`n"), '')
  'n64-ui-not-locked' = @('mf', 'new Control[] { optBranch, optStrat, optDns, cfCombo, n64Combo }', 'new Control[] { optBranch, optStrat, optDns, cfCombo }')
  'n64-ui-no-log' = @('mf', 'Log("دروازهٔ NAT64: " + (Methods.Nat64Country((Mode)mi) is string n64c', 'Log("NAT64: " + (Methods.Nat64Country((Mode)mi) is string n64c')
  'n64-ui-row-on-direct-branch' = @('mf', 'Mode.Outline => Methods.OutlineBranch != "direct",', 'Mode.Outline => true,')
}
$proj = 'tools/nat64test/nat64test.csproj'
$cfg = 'NuGet.Config'
dotnet build $proj --configfile $cfg -nologo -v q 2>&1 | Out-Null   # real sources: the wiring mutants run this build (--no-build)
$base = dotnet run --no-build --project $proj 2>&1
if ($LASTEXITCODE -ne 0) { "REAL SOURCE FAILS nat64test:"; $base | Select-String 'FAIL'; exit 1 }
$bad = 0; $done = 0
$tmp = Join-Path ([IO.Path]::GetTempPath()) 'rah-n64mut'; New-Item -ItemType Directory $tmp -Force | Out-Null
# wiring mutants first (no rebuild), then compiled ones (each rebuilds cftest; the build is restored at the end)
$order = @($mutants.GetEnumerator() | Where-Object { -not $props[$_.Value[0]] }) + @($mutants.GetEnumerator() | Where-Object { $props[$_.Value[0]] })
foreach ($m in $order) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8  # UTF-8 also on Windows PowerShell 5.1 (Persian patterns)
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path $tmp "N64-$($m.Key).cs"
  Set-Content -Path $f -Value $src.Replace($pat, $m.Value[2]) -NoNewline -Encoding utf8
  $done++
  if ($props[$kind]) {
    $env:RAH_N64_SRC = ''
    $out = dotnet run --project $proj --configfile $cfg "-p:$($props[$kind])=$f" 2>&1
    if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  } else {
    $env:RAH_N64_SRC = "$($files[$kind])=$f"
    $out = dotnet run --no-build --project $proj 2>&1
    $env:RAH_N64_SRC = ''
  }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String '^FAIL ' | Select-Object -First 1))" }
}
dotnet build $proj --configfile $cfg -nologo -v q 2>&1 | Out-Null
Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
if ($bad -gt 0) { "$bad NAT64 MUTANT(S) NOT KILLED"; exit 1 }
"ALL $done NAT64 MUTANTS KILLED"
exit 0
