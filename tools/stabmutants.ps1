# 0.11.6: each stability test must fail without the part it covers. Builds tools/stabtest against mutated copies of LinkHealth.cs / TunTeardown.cs.
param([string[]]$Only)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'suite/mutsel.ps1'); Mut-Init 'stab' @('tools/stabtest/*', 'tools/stabmutants.ps1')   # CI: changed-files / shard selection (unset = all)
$files = @{ health = 'src/app/Rah/LinkHealth.cs'; down = 'src/app/Rah/TunTeardown.cs'; sb = 'src/app/Rah/SingBoxConfig.cs'; ui = 'src/app/Rah/UiText.cs' }
$props = @{ health = 'LinkHealthSrc'; down = 'TunTeardownSrc'; sb = 'SingBoxSrc'; ui = 'UiTextSrc' }
$mutants = [ordered]@{
  'no-data-state-never-shown' = @('health', 'if (!noData && fails >= NoDataAfterFails) { noData = true; show = true; }', 'if (false) { noData = true; show = true; }')
  'ok-not-reported' = @('health', 'return was ? Act.ShowOk : Act.None;', 'return Act.None;')
  'no-engine-restart' = @('health', 'restarts++; lastRestart = now;' + "`n" + '			return Act.RestartEngine;', 'return Act.None;')
  'no-auto-reconnect' = @('health', ('			badSince = now; restarts = 0; CutReconnect = false;' + "`n" + '			return Act.Reconnect;'), '			return Act.None;')
  'reconnect-uncapped' = @('health', 'internal bool TakeAutoReconnect(TimeSpan now) => Budget.TryTake(now, out _);', 'internal bool TakeAutoReconnect(TimeSpan now) { Budget.TryTake(now, out _); return true; }')  # 0.13.0-test2: the one shared RecoveryBudget
  'repair-while-network-down' = @('health', 'if (!netUp) { netWasDown = true; routeCut = false; return show ? Act.ShowNoData : Act.None; }', '')
  # 0.13.0-test2: 'no-restart-on-network-return' retired (no instant restart on network return is now the rule); replaced by its opposites
  'instant-restart-on-network-return' = @('health', '		if (netWasDown) { netWasDown = false; badSince = now; }', '		if (netWasDown) { netWasDown = false; restarts++; lastRestart = now; badSince = now; return Act.RestartEngine; }')
  'network-return-keeps-old-outage' = @('health', '		if (netWasDown) { netWasDown = false; badSince = now; }', '		if (netWasDown) { netWasDown = false; }')
  'slow-probe-when-failing' = @('health', 'internal int NextDelayMs => noData || fails > 0 ? BadIntervalMs : OkIntervalMs;', 'internal int NextDelayMs => OkIntervalMs;')
  'long-retry-backoff' = @('health', 'Math.Min(10000, 2000 << Math.Min(attempt, 3))', '2000 << Math.Min(attempt, 6)')
  'tun-same-name' = @('down', 'var free = Names.Where(n => !p.Contains(n)).ToList();', 'var free = Names.ToList(); return Names[0];')
  'heavy-cleanup-at-once' = @('down', 'if (singBoxAlive || sinceStopMs < GraceMs) return Step.Wait;', '')
  'masque-default-keepalive' = @('health', '("AETHER_MASQUE_H2_KEEPALIVE_SECS", "15"), ("AETHER_MASQUE_H2_KEEPALIVE_TIMEOUT_SECS", "20"),', '')
  'masque-old-5-8-keepalive' = @('health', '("AETHER_MASQUE_H2_KEEPALIVE_SECS", "15"), ("AETHER_MASQUE_H2_KEEPALIVE_TIMEOUT_SECS", "20"),', '("AETHER_MASQUE_H2_KEEPALIVE_SECS", "5"), ("AETHER_MASQUE_H2_KEEPALIVE_TIMEOUT_SECS", "8"),')  # 0.13.0-test2 REPRO: the old aggressive 5 + 8 s
  # 0.13.0-tunfix (CI 52520540992: «wg» on BPB xray 0/6 through the TUN): public IPv4 endpoints the engines dial → /32 route excludes
  'tunfix-v4-no-endpoints' = @('sb', "if (c > 0 && s.IndexOf(':') == c) Add(s.Substring(0, c));", '')
  'tunfix-v4-no-flag-args' = @('sb', '@"--(?:peer|wiw-outer|mim-outer)[ =]\[?(\d{1,3}(?:\.\d{1,3}){3})\]?:\d+"', '@"(?!)"')
  'tunfix-v4-any-ip-port' = @('sb', '@"--(?:peer|wiw-outer|mim-outer)[ =]\[?(', '@"\[?(')
  'tunfix-v4-private-kept' = @('sb', 'if (!PublicV4(ip.GetAddressBytes())) return;', '')
  'tunfix-v4-cgnat-kept' = @('sb', ' && !(b[0] == 100 && b[1] >= 64 && b[1] < 128)', '')
  'tunfix-v4-172-too-wide' = @('sb', '!(b[0] == 172 && b[1] >= 16 && b[1] < 32)', '!(b[0] == 172)')
  'tunfix-v4-linklocal-kept' = @('sb', '&& !(b[0] == 169 && b[1] == 254)', '')
  'tunfix-v4-twice' = @('sb', 'var r = ip + "/32"; if (!l.Contains(r)) l.Add(r);', 'l.Add(ip + "/32");')
  'tunfix-v4-multicast-kept' = @('sb', '&& b[0] < 224 &&', '&&')
  'engine-dns-cloudflare' = @('sb', 'engineDns = PickEngineDns(new[] { engineDns });', 'engineDns = "1.1.1.1";')
  'psiphon-udp-blackhole' = @('sb', 'string udpReject = udpOk || only ? "" :', 'string udpReject = true ? "" :')
  'udp-reject-in-only-mode' = @('sb', 'string udpReject = udpOk || only ? "" :', 'string udpReject = udpOk ? "" :')
  'traffic-ignored' = @('health', 'bool active = Math.Max(rxWin, txWin) >= AliveBytes;', 'bool active = false;')
  'traffic-override-uncapped' = @('health', 'if (active && netUp && overrides < MaxActiveOverrides)', 'if (active && netUp)')
  'no-busy-timeout' = @('health', 'internal int ProbeTimeoutMs => Math.Max(Busy ? BusyProbeTimeoutMs :', 'internal int ProbeTimeoutMs => Math.Max(false ? BusyProbeTimeoutMs :')
  'speed-tun-caps-each-direction' = @('health', 'if (total <= 0) return (0, 0);', 'return (Math.Min(dTunRx, dPhysRx), Math.Min(dTunTx, dPhysTx));')
  'speed-no-upload-backlog' = @('health', 'long total = tun + credit;', 'long total = tun;')
  'speed-backlog-never-expires' = @('health', 'if (sinceTopUp > CreditLifeSec) credit = 0;', '')
  'speed-backlog-uncapped' = @('health', 'credit = Math.Min(MaxCredit, credit + bytes); sinceTopUp = 0;', 'credit = credit + bytes; sinceTopUp = 0;')
  'no-dns-cleanup-after-kill' = @('down', 'return forcedStop ? Step.DnsCleanup : Step.Done;', 'return Step.Done;')
  'ready-gate-never-waits' = @('down', 'if (ok) return true;', 'return true;')
  'no-bidi-isolation' = @('ui', 'return Latin.Replace(s, x => Rlm + x.Value + Rlm);', 'return s;')
  'bidi-lri-pdi' = @('ui', 'return Latin.Replace(s, x => Rlm + x.Value + Rlm);', 'return Latin.Replace(s, x => "\u2066" + x.Value + "\u2069");')
  'idle-pill-red-qat' = @('ui', '_ => ("● وصل نیست", Tone.Neutral, "اتصال"),', '_ => ("● قطع", Tone.Red, "اتصال"),')
  'stats-cleared-on-disconnect-click' = @('ui', 'internal static bool KeepsStats(State s) => s == State.On || s == State.OnNoData || s == State.Stopping;', 'internal static bool KeepsStats(State s) => s == State.On || s == State.OnNoData;')
  # 0.13.0 field fix: «متصل» only after a passed data check
  # 2026-12-29 owner decision: «متصل» at once on tunnel up; 'kept-tunnel-shown-connected' / 'verified-tunnel-stays-verifying' retired (the rule changed), replaced by:
  'kept-tunnel-verifying' = @('ui', 'internal static State AfterTunnel(bool startedNoData) => State.On;', 'internal static State AfterTunnel(bool startedNoData) => startedNoData ? State.Verifying : State.On;')
  'kept-tunnel-red-at-once' = @('ui', 'internal static State AfterTunnel(bool startedNoData) => State.On;', 'internal static State AfterTunnel(bool startedNoData) => startedNoData ? State.OnNoData : State.On;')
  'red-before-first-check' = @('health', 'internal bool ShowNoData => noData && !unproven;', 'internal bool ShowNoData => noData;')
  'never-red' = @('health', 'internal bool ShowNoData => noData && !unproven;', 'internal bool ShowNoData => false;')
  # 2026-12-30 grace after TUN up (false E301)
  'tun-grace-removed' = @('health', 'readyGen >= 0 && readyGen == currentGen && msSinceReady >= 0 && msSinceReady < graceMs', 'false')
  'tun-grace-not-gen-scoped' = @('health', 'readyGen == currentGen', 'true')
  'tun-grace-boundary' = @('health', 'msSinceReady < graceMs', 'msSinceReady <= graceMs')
  'failed-check-keeps-unproven' = @('health', 'fails++; unproven = false;', 'fails++;')
  'kept-start-proven' = @('health', 'noData = startNoData; unproven = startNoData;', 'noData = startNoData; unproven = false;')
  'tunup-amber-connecting' = @('ui', 'internal static State OnTunUp() => State.On;', 'internal static State OnTunUp() => State.Connecting;')  # 2026-12-29 owner: green at TUN up
  'tunup-verifying' = @('ui', 'internal static State OnTunUp() => State.On;', 'internal static State OnTunUp() => State.Verifying;')
  'unverified-loss-goes-red' = @('ui', 'internal static State OnDataLoss(State cur) => cur == State.Verifying ? State.Verifying : State.OnNoData;', 'internal static State OnDataLoss(State cur) => State.OnNoData;')
  'verified-loss-not-red' = @('ui', 'internal static State OnDataLoss(State cur) => cur == State.Verifying ? State.Verifying : State.OnNoData;', 'internal static State OnDataLoss(State cur) => State.Verifying;')
  'verifying-counts-connected' = @('ui', 'internal static bool ShowsConnected(State s) => s == State.On || s == State.OnNoData;', 'internal static bool ShowsConnected(State s) => s == State.On || s == State.OnNoData || s == State.Verifying;')
  'nodata-not-connected' = @('ui', 'internal static bool ShowsConnected(State s) => s == State.On || s == State.OnNoData;', 'internal static bool ShowsConnected(State s) => s == State.On;')
  'verifying-says-connected' = @('ui', 'State.Verifying => ("● آزمون عبور داده", Tone.Amber, "قطع"),', 'State.Verifying => ("● متصل", Tone.Green, "قطع"),')
  'verifying-button-cancel' = @('ui', 'State.Verifying => ("● آزمون عبور داده", Tone.Amber, "قطع"),', 'State.Verifying => ("● آزمون عبور داده", Tone.Amber, "لغو"),')
  'verifying-keeps-stats' = @('ui', 'internal static bool KeepsStats(State s) => s == State.On || s == State.OnNoData || s == State.Stopping;', 'internal static bool KeepsStats(State s) => s == State.On || s == State.OnNoData || s == State.Stopping || s == State.Verifying;')
  'no-hybrid-exit-note' = @('ui', 'internal static string ExitNote(bool hybrid) => hybrid ? "گوگل/یوتیوب: مستقیم" : null;', 'internal static string ExitNote(bool hybrid) => null;')
  'flag-center-crop' = @('ui', '"fi" or "se" or "no" or "dk" or "is" or "ax" or "fo" => 0.37f,', '')
  'no-layout-squeeze' = @('ui', 'internal static int Squeeze(int need, int avail) => need <= avail ? 0 : Math.Min(MaxSqueeze, need - avail);', 'internal static int Squeeze(int need, int avail) => 0;')
  'dock-off-screen' = @('ui', ('		int x = left - extra, w = width + extra;' + "`n" + '		if (x + w > waRight) x = waRight - w;' + "`n" + '		if (x < waLeft) x = waLeft;'), '		int x = left - extra, w = width + extra;')
  'hybrid-says-all-methods' = @('ui', 'Mode.Hybrid => ', 'Mode.Hybrid when false => ')
  'engine-tcp53-hijacked' = @('sb', '      { "type": "logical", "mode": "and", "rules": [{ {{procs}}, "network": ["tcp", "udp"], "port": 53 }, { "ip_is_private": true, "invert": true }], "outbound": "direct" },' + "`n", '')
  'engine-tcp53-after-hijack' = @('sb', ('      { "type": "logical", "mode": "and", "rules": [{ {{procs}}, "network": ["tcp", "udp"], "port": 53 }, { "ip_is_private": true, "invert": true }], "outbound": "direct" },' + "`n" + '      { "protocol": "dns", "port": 53, "action": "hijack-dns" },'), ('      { "protocol": "dns", "port": 53, "action": "hijack-dns" },' + "`n" + '      { "type": "logical", "mode": "and", "rules": [{ {{procs}}, "network": ["tcp", "udp"], "port": 53 }, { "ip_is_private": true, "invert": true }], "outbound": "direct" },'))
  'restart-gap-ignores-psiphon-setup' = @('health', 'internal double RestartGap => Math.Max(RestartGapSec, SetupSec > 0 ? Math.Min(MaxSetupGapSec, 1.5 * SetupSec + 5) : 0);', 'internal double RestartGap => RestartGapSec;')
  'reconnect-cuts-psiphon-reestablish' = @('health', ' && now - lastRestart >= TimeSpan.FromSeconds(RestartGap) && TakeAutoReconnect(now)', ' && TakeAutoReconnect(now)')  # 0.13.0-test2: the reconnect takes from the shared budget (the old pattern now hit the restart / route-cut lines)
  'psiphon-setup-gap-uncapped' = @('health', 'Math.Min(MaxSetupGapSec, 1.5 * SetupSec + 5)', '(1.5 * SetupSec + 5)')
  'probe-timeout-ignores-rtt' = @('health', 'internal int RttProbeTimeoutMs => rttMs > 0 ? Math.Min(MaxProbeTimeoutMs, RttFactor * rttMs + RttSlackMs) : 0;', 'internal int RttProbeTimeoutMs => 0;')
  'probe-rtt-timeout-uncapped' = @('health', 'Math.Min(MaxProbeTimeoutMs, RttFactor * rttMs + RttSlackMs)', '(RttFactor * rttMs + RttSlackMs)')
  'probe-rtt-lost-on-failed-ping' = @('health', 'internal void Rtt(int ms) { if (ms > 0) rttMs = ms; }', 'internal void Rtt(int ms) { rttMs = ms; }')
  'probe-waits-for-all' = @('down', 'if (t.Status == TaskStatus.RanToCompletion && t.Result) return true;', '')
  # 0.11.6 exit-prefs
  'sanctioned-no-singbox-rule' = @('sb', 'string foreignRoute = hybrid && !only ?', 'string foreignRoute = false ?')
  'sanctioned-after-iran-rules' = @('sb', '{{foreignRoute}}{{splitRoute}}{{irRoute}}', '{{splitRoute}}{{irRoute}}{{foreignRoute}}')
  # 0.11.9 E301 route cut (DropDiag Route → fresh race, no same-engine restarts)
  'route-cut-ignored' = @('health', '		routeCut = true;' + "`n", '')
  'route-cut-still-restarts' = @('health', 'if (routeCut && AutoReconnectAllowed(now))', 'if (false)')
  'route-cut-ignores-restart-gap' = @('health', '&& now - lastRestart >= TimeSpan.FromSeconds(RestartGap); // 0.13.0-test2', '; // 0.13.0-test2')
  'route-cut-uncapped' = @('health', '		if (!TakeAutoReconnect(now)) return Act.None;' + "`n" + '		badSince = now; restarts = 0; CutReconnect = true;', '		TakeAutoReconnect(now);' + "`n" + '		badSince = now; restarts = 0; CutReconnect = true;')  # 0.13.0-test2: the cap is taken here (CutDue no longer checks it twice)
  'route-cut-survives-data' = @('health', 'overrides = 0; routeCut = false;', 'overrides = 0;')
  'route-cut-survives-network-change' = @('health', 'internal void NetChanged(bool up) { if (!up) { netWasDown = true; routeCut = false; } }', 'internal void NetChanged(bool up) { if (!up) { netWasDown = true; } }')
  'route-cut-on-stale-verdict' = @('health', 'if (!noData && fails == 0) return Act.None; // ', '// ')
  'route-cut-reconnect-not-flagged' = @('health', 'badSince = now; restarts = 0; CutReconnect = true;', 'badSince = now; restarts = 0; CutReconnect = false;')
  'route-cut-kept-by-new-tunnel' = @('health', 'lastRestart = TimeSpan.FromDays(-1); routeCut = false; CutReconnect = false;', 'lastRestart = TimeSpan.FromDays(-1);')
  # 0.12.0-test fast stall detection: stall counted from the send time of the first failed probe; repair only in «no data»
  'stall-from-result-time' = @('health', 'badSince ??= sentAt.HasValue && sentAt.Value < now ? sentAt.Value : now;', 'badSince ??= now;')
  'stall-sent-after-result' = @('health', 'badSince ??= sentAt.HasValue && sentAt.Value < now ? sentAt.Value : now;', 'badSince ??= sentAt ?? now;')
  'fenix-ip-literal-connect' = @('sb', 'string fakeServer = domainProxy ?', 'string fakeServer = false ?')
  'fakeip-ttl-long' = @('sb', '\"rewrite_ttl\": 10', '\"rewrite_ttl\": 3600')
  'fakeip-dead-route-back' = @('sb', '{ "ip_is_private": true, "outbound": "direct" }', '{ "ip_cidr": ["198.18.0.0/15"], "outbound": "proxy" }, { "ip_is_private": true, "outbound": "direct" }')
  'dns-https-svcb-not-predefined' = @('sb', ', { "query_type": ["HTTPS", "SVCB"], "action": "predefined", "rcode": "NOERROR" }', '')
  'direct-resolver-local' = @('sb', '"tag": "direct", "domain_resolver": "dns-engine"', '"tag": "direct", "domain_resolver": "dns-local"')
  'fakeip-before-split-ir' = @('sb', 'string dnsTail = (only ? "" : splitDnsRules) + (irDns.Length > 0 ? ", " + irDns : "") + fakeDnsRule + selfDns + (only ? splitDnsRules : "");', 'string dnsTail = fakeDnsRule + selfDns + splitDnsRules + (irDns.Length > 0 ? ", " + irDns : "");')
  'nat64-exclude-dropped' = @('sb', 'string exclude = excludeRoutes != null && excludeRoutes.Length > 0 ?', 'string exclude = false ?')
  'fenix-doh-ip-literal' = @('sb', 'string remoteDns = domainProxy', 'string remoteDns = false')
  # 2026-12-29 Windows firewall rule for the system-stack TUN
  'fw-rule-outbound' = @('down', 'dir=in action=allow', 'dir=out action=allow')
  'fw-rule-public-missing' = @('down', 'enable=yes profile=any', 'enable=yes profile=private')
  'fw-name-ignored' = @('down', ' || showOutput.IndexOf(RuleName, StringComparison.OrdinalIgnoreCase) < 0', '')
  'fw-path-ignored' = @('down', ' || showOutput.IndexOf(exe, StringComparison.OrdinalIgnoreCase) < 0;', ';')
  'stall-repair-on-one-failure' = @('health', '		if (!noData) return show ? Act.ShowNoData : Act.None; // one quiet failure', '		// one quiet failure')
}
$bad = 0
foreach ($m in $mutants.GetEnumerator()) {
  if ($Only -and -not ($Only -contains $m.Key)) { continue }
  if (-not (Mut-Want $files[$m.Value[0]])) { continue }
  $kind = $m.Value[0]; $src = Get-Content $files[$kind] -Raw -Encoding utf8  # UTF-8 also on Windows PowerShell 5.1 (Persian patterns)
  $pat = $m.Value[1] -replace "`r", ''; $src = $src -replace "`r", ''
  if (-not $src.Contains($pat)) { "MUTANT $($m.Key): pattern not found"; $bad++; continue }
  $f = Join-Path ([IO.Path]::GetTempPath()) "Stab-$($m.Key).cs"
  Set-Content -Path $f -Value $src.Replace($pat, $m.Value[2]) -NoNewline -Encoding utf8
  $out = dotnet run --project tools/stabtest/stabtest.csproj --configfile NuGet.Config -f net8.0 "-p:$($props[$kind])=$f" 2>&1
  if ($out | Select-String 'error CS') { "MUTANT $($m.Key) BROKEN (does not compile): $(($out | Select-String 'error CS' | Select-Object -First 1))"; $bad++; continue }
  if ($LASTEXITCODE -eq 0) { "MUTANT $($m.Key) SURVIVED (tests passed without the fix)"; $bad++ } else { "mutant $($m.Key) killed: $(($out | Select-String 'FAIL |error' | Select-Object -First 1))" }
}
Mut-Summary
if ($bad -gt 0) { exit 1 }
"ALL STABILITY MUTANTS KILLED"
exit 0
