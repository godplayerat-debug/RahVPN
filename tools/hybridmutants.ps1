# RahVPN 0.12.0 — "every hybrid test must fail without the feature and pass with it".
# Each mutant removes one part of the hybrid mode from the engine source (src/outline); the hybrid test suite must then FAIL
# (at least the named tests), and pass again on the real source. A mutant that does not compile counts as a broken mutant
# (script error), not as a pass. Writes hybrid-mutants.log; exit 1 if any mutant survives.
$ErrorActionPreference = 'Continue'
. (Join-Path $PSScriptRoot 'suite/mutsel.ps1'); Mut-Init 'hybrid' @('src/outline/*_test.go', 'tools/hybridmutants.ps1')   # CI: changed-files / shard selection (unset = all)
$log = Join-Path (Get-Location) 'hybrid-mutants.log'
function Log($m) { $m | Tee-Object -Append -FilePath $log }
$mutants = @(
  # 2026-12-30 direct test sets: -test2 fallback walked like runOutline, first set cannot starve it
  @{ n = 'direct: -test2 fallback never tried'; f = 'main.go'; o = 'for i, domains := range sets {'; r = 'for i, domains := range sets[:1] {'; t = 'TestHybridDirectSetsWalkFallback' },
  @{ n = 'direct: no reserve for the fallback set'; f = 'main.go'; o = 'reserve := 20 * time.Second * time.Duration(later)'; r = 'reserve := time.Duration(0)'; t = 'TestHybridDirectSetBudget' },
  @{ n = 'direct: fallback reserve uncapped (first set starved)'; f = 'main.go'; o = 'if reserve > remaining/2 {'; r = 'if false {'; t = 'TestHybridDirectSetBudget' },
  @{ n = '0.11.5: Google edge scan ignores the app scan-time level'; f = 'hybrid_run.go'; o = '	if o.googleConc > 0 {'; r = '	if false {'; t = 'TestGoogleScanSizeFromLevel' },
  @{ n = 'no Google route (Google hosts raced like any site)'; f = 'hybrid.go'; o = 'if forceGoogle || isGoogleHost(host) {'; r = 'if false {'; t = 'TestHybridGoogleOnlyGoogleRoute' },
  @{ n = 'Google domain list empty'; f = 'hybrid.go'; o = 'if hasSuffix(host, googleSuffixes) {'; r = 'if false {'; t = 'TestHybridGoogleDomains' },
  @{ n = 'first request waits for a Direct/WARP race instead of WARP at once'; f = 'hybrid.go'; o = '[]start{{routeWarp, 0}, {routeDirect, h.rememberedGrace}}'; r = '[]start{{routeDirect, 0}, {routeWarp, 0}}'; t = 'TestHybridServedOnWarpAtOnce' },
  @{ n = 'WARP down: first request not covered by Direct'; f = 'hybrid.go'; o = '[]start{{routeWarp, 0}, {routeDirect, h.rememberedGrace}}'; r = '[]start{{routeWarp, 0}}'; t = 'TestHybridWarpDownServedByDirect' },
  @{ n = 'measurement ignores stability'; f = 'hybrid.go'; o = '	if a.ok != b.ok {'; r = '	if false {'; t = 'TestHybridMeasureStabilityBeatsSpeed' },
  @{ n = 'measurement is a single round'; f = 'hybrid.go'; o = 'for i := 0; i < h.probeRounds; i++ {'; r = 'for i := 0; i < 1; i++ {'; t = 'TestHybridMeasureStabilityBeatsSpeed' },
  @{ n = 'measurement ignores jitter'; f = 'hybrid.go'; o = 'return a.med+a.jitter/2 < b.med+b.jitter/2'; r = 'return a.med < b.med'; t = 'TestHybridMeasureBetter' },
  @{ n = 'winner = first TCP connect, not the first real answer'; f = 'hybrid.go'; o = '	send := replayable(first)'; r = '	send := false'; t = 'TestHybridRacePicksFirstRealAnswer' },
  @{ n = 'loser not closed'; f = 'hybrid.go'; o = '			cancel() // the other route'; r = '			// cancel() // the other route'; t = 'TestHybridRememberedRouteHangs' },
  @{ n = 'block page accepted as an answer'; f = 'hybrid.go'; o = '		if blockPage(resp) {'; r = '		if false {'; t = 'TestHybridFallbackToWarpWhenDirectBlocked' },
  @{ n = 'measured winner not remembered'; f = 'hybrid.go'; o = '	h.mem.Put(key, best.kind)'; r = ''; t = 'TestHybridMemoryPerService' },
  @{ n = 'new winner after a dead remembered route not remembered'; f = 'hybrid.go'; o = '	h.mem.Put(key, win.kind)'; r = ''; t = 'TestHybridRememberedRouteDiesReraces' },
  @{ n = 'memory keyed by full host instead of eTLD+1'; f = 'hybrid.go'; o = '	key := serviceKey(host)'; r = '	key := normHost(host)'; t = 'TestHybridMemoryPerService' },
  @{ n = 'dead remembered route not raced again'; f = 'hybrid.go'; o = 'starts := []start{{mk, 0}, {other(mk), h.rememberedGrace}}'; r = 'starts := []start{{mk, 0}}'; t = 'TestHybridRememberedRouteDiesReraces' },
  @{ n = 'hanging remembered route waits for the full timeout'; f = 'hybrid.go'; o = '{other(mk), h.rememberedGrace}'; r = '{other(mk), h.dialTimeout + h.respTimeout}'; t = 'TestHybridRememberedRouteHangs' },
  @{ n = 'winner waits for the losers'; f = 'hybrid.go'; o = '			go func(left int) {'; r = '			func(left int) {'; t = 'TestHybridRaceDoesNotWaitForLoser' },
  @{ n = 'bare-connect winner remembered'; f = 'hybrid.go'; o = "	if send {`n		h.probeService"; r = "	if true {`n		h.probeService"; t = 'TestHybridConnectOnlyWinnerNotRemembered' },
  @{ n = 'google.<private suffix> taken as Google'; f = 'hybrid.go'; o = 'if _, icann := publicsuffix.PublicSuffix(host); icann {'; r = 'if true {'; t = 'TestHybridGoogleDomains' },
  @{ n = 'clean edge IPs used for every port'; f = 'google.go'; o = '(port == "443" || port == "80")'; r = 'true'; t = 'TestHybridGoogleRouteFailover' },
  @{ n = 'memory not cleared at disconnect'; f = 'hybrid.go'; o = '	h.mem.Reset()'; r = ''; t = 'TestHybridMemoryClearedOnDisconnect' },
  @{ n = 'POST sent on both routes'; f = 'hybrid.go'; o = "	case `"GET`", `"HEAD`", `"OPTIONS`":"; r = "	case `"GET`", `"HEAD`", `"OPTIONS`", `"POST`":"; t = 'TestHybridNonReplayableSentOnce' },
  @{ n = 'failed clean edge IP not demoted'; f = 'google.go'; o = "func (p *googlePool) demote(ip netip.Addr) {`n"; r = "func (p *googlePool) demote(ip netip.Addr) {`n`tif true {`n`t`treturn`n`t}`n"; t = 'TestHybridGoogleRouteFailover' },
  @{ n = 'Google route loses TCP half-close'; f = 'google.go'; o = 'if cw, ok := c.Conn.(interface{ CloseWrite() error }); ok {'; r = 'if cw, ok := c.Conn.(interface{ CloseWrite() error }); ok && false {'; t = 'TestHybridEdgeConnHalfClose' },
  @{ n = 'expired idle Google connections never closed'; f = 'google.go'; o = "		if time.Since(x.at) > w.maxAge {`n			x.c.Close()"; r = "		if time.Since(x.at) > w.maxAge {`n			_ = x.c"; t = 'TestGoogleWarmIdleExpiredClosed' },
  @{ n = 'scan keeps slow IPs first'; f = 'google.go'; o = 'return edgeLess(good[a], good[b])'; r = 'return edgeLess(good[b], good[a])'; t = 'TestGoogleScan' },
  # 0.12.0-test: Google edge scan = SenPaiScanner's Phase-1 method (google.go senpaiProbe)
  @{ n = 'SenPai: one try per IP instead of 4'; f = 'google.go'; o = '	senpaiTries     = 4'; r = '	senpaiTries     = 1'; t = 'TestGoogleSenpaiRules' },
  @{ n = 'SenPai: no idle hold (DPI that resets idle TLS not caught)'; f = 'google.go'; o = 'if l > 0 && !idleHoldSurvives(ctx, d, ip, o, t.host) {'; r = 'if false {'; t = 'TestGoogleSenpaiProbe' },
  @{ n = 'SenPai: idle hold 0 s'; f = 'google.go'; o = '	senpaiIdleHold  = 1500 * time.Millisecond'; r = '	senpaiIdleHold  = 0'; t = 'TestGoogleSenpaiRules' },
  @{ n = 'SenPai: any HTTP answer accepted (block page = Google)'; f = 'google.go'; o = 'return strings.HasPrefix(line, "HTTP/1.1 204") || strings.HasPrefix(line, "HTTP/1.0 204")'; r = 'return strings.HasPrefix(line, "HTTP/")'; t = 'TestGoogleSenpaiProbe' },
  @{ n = 'SenPai: identity URL not generate_204'; f = 'google.go'; o = '	googleProbePath = "/generate_204"'; r = '	googleProbePath = "/"'; t = 'TestGoogleSenpaiProbe' },
  @{ n = 'SenPai: certificate not verified (hijack accepted)'; f = 'google.go'; o = 'RootCAs: o.roots, MinVersion: tls.VersionTLS12'; r = 'InsecureSkipVerify: true, MinVersion: tls.VersionTLS12'; t = 'TestGoogleSenpaiProbe' },
  @{ n = 'SenPai: healthy with one answer'; f = 'google.go'; o = 'return len(lat) >= 2 && n >= 2 && s.Loss < 50 && s.Avg > 0'; r = 'return n >= 1 && s.Avg > 0'; t = 'TestGoogleSenpaiRules' },
  @{ n = 'SenPai: rank ignores loss'; f = 'google.go'; o = '	if a.Loss != b.Loss {'; r = '	if false {'; t = 'TestGoogleSenpaiRules' },
  @{ n = 'SenPai: jitter not the stddev of the successes'; f = 'google.go'; o = 's.Jitter = time.Duration(math.Sqrt(v / float64(n)))'; r = 's.Jitter = time.Duration(math.Abs(v / float64(n) / 1e9))'; t = 'TestGoogleSenpaiRules' },
  @{ n = 'SenPai: dead IP probed 4 times (no stop once healthy is impossible)'; f = 'google.go'; o = 'break // healthy needs loss < 50 %: no longer reachable'; r = '_ = 0'; t = 'TestGoogleSenpaiProbe' },
  @{ n = 'SenPai: healthy IP not handed to the route during the scan'; f = 'google.go'; o = "			if onGood != nil {`n				onGood(e)"; r = "			if false {`n				onGood(e)"; t = 'TestGoogleSenpaiScan' },
  @{ n = 'SenPai: pool takes IPs unordered during the scan'; f = 'google.go'; o = 'if r, ok := rank[x]; ok && edgeLess(e, r) {'; r = 'if r, ok := rank[x]; ok && false && edgeLess(e, r) {'; t = 'TestGoogleSenpaiScan' },
  @{ n = 'SenPai: hybrid waits for the whole Google scan'; f = 'hybrid_run.go'; o = "			googleReadyOnce.Do(func() { close(googleReady) })`n		})"; r = "		})"; t = 'TestGoogleSenpaiWiring' },
  @{ n = 'SenPai: background rescan with another probe'; f = 'hybrid_run.go'; o = 'g := scanGoogle(sctx, senpaiProbe(dpi, defaultSenpaiOpts()), nil,'; r = 'g := scanGoogle(sctx, senpaiProbe(dpi, senpaiOpts{tries: 1, timeout: 5 * time.Second}), nil,'; t = 'TestGoogleSenpaiWiring' },
  # 0.12.0-test: Cloudflare route (cloudflare.go; CF-hosted sites → clean Cloudflare edge IP + ByeDPI, WARP on failure, never Direct)
  @{ n = 'CF: no Cloudflare route (CF sites raced Direct/WARP)'; f = 'hybrid.go'; o = 'if h.cloudflareReady() && isCloudflareIP(ip) && cloudflareWebPort(port) {'; r = 'if false {'; t = 'TestHybridCloudflareRouteChosen' },
  @{ n = 'CF: every address taken as Cloudflare'; f = 'hybrid.go'; o = 'if h.cloudflareReady() && isCloudflareIP(ip) && cloudflareWebPort(port) {'; r = 'if h.cloudflareReady() && cloudflareWebPort(port) {'; t = 'TestHybridCloudflareOthersUnaffected' },
  @{ n = 'CF: published range 104.16.0.0/13 missing'; f = 'cloudflare.go'; o = '"162.158.0.0/15", "104.16.0.0/13",'; r = '"162.158.0.0/15",'; t = 'TestHybridCloudflareRanges' },
  @{ n = 'CF: IPv6 ranges missing'; f = 'cloudflare.go'; o = '"2400:cb00::/32", "2606:4700::/32",'; r = ''; t = 'TestHybridCloudflareRanges' },
  @{ n = 'CF: edge IPs used for every port'; f = 'cloudflare.go'; o = 'return port == "443" || port == "80" }'; r = 'return true }'; t = 'TestHybridCloudflareOthersUnaffected' },
  @{ n = 'CF: no WARP fallback when the edge fails'; f = 'hybrid.go'; o = 'starts := []start{{routeCloudflare, 0}, {alt, h.rememberedGrace}}'; r = 'starts := []start{{routeCloudflare, 0}}'; t = 'TestHybridCloudflareFallbackToWarp' },
  @{ n = 'CF: falls back to plain Direct (blocked answer) instead of WARP'; f = 'hybrid.go'; o = 'for _, k := range []routeKind{routeWarp, routeTunnel, routeDirect} {'; r = 'for _, k := range []routeKind{routeDirect, routeWarp, routeTunnel} {'; t = 'TestHybridCloudflareFallbackToWarp' },
  @{ n = 'CF: silent edge waits for the full timeout before WARP'; f = 'hybrid.go'; o = '{alt, h.rememberedGrace}}'; r = '{alt, h.dialTimeout + h.respTimeout}}'; t = 'TestHybridCloudflareFallbackToWarp' },
  @{ n = 'CF: WARP winner not remembered'; f = 'hybrid.go'; o = '			h.mem.Put(key, alt)'; r = ''; t = 'TestHybridCloudflareFallbackToWarp' },
  @{ n = 'CF: remembered WARP ignored (edge dialed first again)'; f = 'hybrid.go'; o = 'if mk, ok := h.mem.Get(key); ok && mk == alt {'; r = 'if false {'; t = 'TestHybridCloudflareFallbackToWarp' },
  @{ n = 'CF: WARP memory kept after the edge served'; f = 'hybrid.go'; o = '			h.mem.Forget(key, alt)'; r = ''; t = 'TestHybridCloudflareEdgeBackAfterWarp' },
  @{ n = 'CF: Cloudflare route decided before sanctioned Google / Google route'; f = 'hybrid.go'; o = "		return h.openFront(ctx, host, ip, port, first, send)`n	}`n	if needsForeignExit(host) {"; r = "		return h.openFront(ctx, host, ip, port, first, send)`n	}`n	if h.cloudflareReady() && isCloudflareIP(ip) && cloudflareWebPort(port) {`n		return h.cloudflare(ctx, host, ip, port, first, send)`n	}`n	if needsForeignExit(host) {"; t = 'TestHybridCloudflareSanctionedStillWarpOnly' },
  @{ n = 'CF: route used before any clean IP (empty pool)'; f = 'hybrid.go'; o = 'return h.routes[routeCloudflare] != nil && (h.cfpool == nil || h.cfpool() > 0)'; r = 'return h.routes[routeCloudflare] != nil'; t = 'TestHybridCloudflareOthersUnaffected' },
  @{ n = 'CF: dialer falls back to the real address (plain Direct)'; f = 'google.go'; o = '	if !usePool && g.poolOnly {'; r = '	if false {'; t = 'TestHybridCloudflareRouteDial' },
  @{ n = 'CF: dialer keeps cache-node rule (real address for googlevideo-like hosts)'; f = 'google.go'; o = 'usePool := (g.poolOnly || !googleNeedsRealIP(host)) && (port == "443" || port == "80")'; r = 'usePool := (!googleNeedsRealIP(host)) && (port == "443" || port == "80") && !g.poolOnly'; t = 'TestHybridCloudflareRouteDial' },
  @{ n = 'CF: probe accepts an answer without colo= (not a Cloudflare edge)'; f = 'cloudflare.go'; o = 'return strings.Contains(string(body), "colo=")'; r = 'return true'; t = 'TestHybridCloudflareSenpaiProbe' },
  @{ n = 'CF: probe accepts 4xx'; f = 'cloudflare.go'; o = "f[1][0] < '2' || f[1][0] > '3'"; r = "f[1][0] < '2'"; t = 'TestHybridCloudflareSenpaiProbe' },
  @{ n = 'CF: probe path not /cdn-cgi/trace'; f = 'cloudflare.go'; o = 'path: "/cdn-cgi/trace"'; r = 'path: "/"'; t = 'TestHybridCloudflareSenpaiProbe' },
  @{ n = 'CF: probe does not read the trace body'; f = 'cloudflare.go'; o = 'body: true,'; r = 'body: false,'; t = 'TestHybridCloudflareSenpaiProbe' },
  @{ n = 'CF: network cache does not seed the pool (route waits for the scan)'; f = 'hybrid_run.go'; o = "		cfPool.set(cached)`n"; r = ''; t = 'TestHybridCloudflareCachedPoolReadyAtOnce' },
  @{ n = 'CF: non-Cloudflare cached IPs accepted'; f = 'hybrid_run.go'; o = "		if isCloudflareIP(ip) {`n			cached = append"; r = "		if true {`n			cached = append"; t = 'TestHybridCloudflareCachedPoolReadyAtOnce' },
  @{ n = 'CF: scan blocks the engine (not in the background)'; f = 'hybrid_run.go'; o = 'go runCloudflareScan(wctx, dpi, cfPool, h, cloudflareCacheFile(o))'; r = 'runCloudflareScan(wctx, dpi, cfPool, h, cloudflareCacheFile(o))'; t = 'TestHybridCloudflareWiring' },
  @{ n = 'CF: scan with the Google target'; f = 'hybrid_run.go'; o = 'senpaiProbeFor(dpi, defaultSenpaiOpts(), cfTarget)'; r = 'senpaiProbe(dpi, defaultSenpaiOpts())'; t = 'TestHybridCloudflareWiring' },
  @{ n = 'CF: route not registered in the engine'; f = 'hybrid_run.go'; o = '		routes[routeCloudflare] = cfr.dial'; r = '		_ = cfr.dial'; t = 'TestHybridCloudflareWiring' },
  @{ n = 'CF: app cache not per network'; f = '../app/Rah/Engines.cs'; o = 'cf-{BpbWarpScan.NetKey(NetWatch.UplinkId)}.txt\"";'; r = 'cf.txt\"";'; t = 'TestHybridCloudflareWiring' },
  @{ n = 'CF: per-network cache flag ignored'; f = 'hybrid_run.go'; o = "	if o.cfCache != `"`" {`n		return o.cfCache"; r = "	if false {`n		return o.cfCache"; t = 'TestHybridCloudflareCachedPoolReadyAtOnce' },
  # 0.12.0-cf: edge and WARP both failed → Direct as the last resort (never while WARP answers, never remembered); Direct mode's Cloudflare route
  @{ n = 'CF: no last-resort Direct (edge + WARP down breaks the site)'; f = 'hybrid.go'; o = 'if win.err != nil && alt == routeWarp && h.routes[routeDirect] != nil && ctx.Err() == nil {'; r = 'if false {'; t = 'TestHybridCloudflareLastResortDirect' },
  @{ n = 'CF: Direct joins together with WARP (not a last resort)'; f = 'hybrid.go'; o = 'starts := []start{{routeCloudflare, 0}, {alt, h.rememberedGrace}}'; r = 'starts := []start{{routeCloudflare, 0}, {alt, h.rememberedGrace}, {routeDirect, h.rememberedGrace}}'; t = 'TestHybridCloudflareLastResortDirect' },
  @{ n = 'CF: last-resort Direct remembered (edge skipped next time)'; f = 'hybrid.go'; o = '			h.cfToDirect.Add(1)'; r = "			h.cfToDirect.Add(1)`n			h.mem.Put(key, routeDirect)"; t = 'TestHybridCloudflareLastResortDirect' },
  @{ n = 'CF direct: Direct mode never consults the Cloudflare route'; f = 'socks.go'; o = 'if s.cf != nil && s.st.ready.Load() && s.cf.wantsCloudflare(ctx, addr) {'; r = 'if false {'; t = 'TestHybridCloudflareDirectMode' },
  @{ n = 'CF direct: DNS answer in Cloudflare ranges ignored (names never on the edge)'; f = 'hybrid.go'; o = 'return err == nil && len(ips) > 0 && isCloudflareIP(ips[0])'; r = 'return err == nil && len(ips) > 0 && false'; t = 'TestHybridCloudflareDirectMode' },
  @{ n = 'CF direct: every address taken as Cloudflare'; f = 'hybrid.go'; o = "		return isCloudflareIP(ip)`n	}"; r = "		return ip.IsValid()`n	}"; t = 'TestHybridCloudflareDirectMode' },
  @{ n = 'CF direct: used before any clean IP'; f = 'hybrid.go'; o = 'if err != nil || !cloudflareWebPort(port) || !h.cloudflareReady() {'; r = 'if err != nil || !cloudflareWebPort(port) {'; t = 'TestHybridCloudflareDirectMode' },
  @{ n = 'CF direct: every port taken'; f = 'hybrid.go'; o = 'if err != nil || !cloudflareWebPort(port) || !h.cloudflareReady() {'; r = 'if err != nil || port == "" || !h.cloudflareReady() {'; t = 'TestHybridCloudflareDirectMode' },
  @{ n = 'CF direct: edge failure not covered by Direct'; f = 'cfroute.go'; o = 'h, cfPool := newCloudflareFront(dpi, routeDirect, socksIP(dpiAddr), hc.lookup4)'; r = 'h, cfPool := newCloudflareFront(dpi, routeTunnel, socksIP(dpiAddr), hc.lookup4)'; t = 'TestHybridCloudflareModesWiring' },
  @{ n = 'CF direct: front engine falls back to nothing'; f = 'cfroute.go'; o = "		fbKind: func(ctx context.Context, host string, ip netip.Addr, port string, n int) (net.Conn, error) {`n			return fb(ctx, ip, port)`n		},"; r = ''; t = 'TestHybridCloudflareDirectMode' },
  @{ n = 'CF direct: scan blocks the engine'; f = 'cfroute.go'; o = 'go runCloudflareScan(ctx, dpi, cfPool, h, cacheFile)'; r = 'runCloudflareScan(ctx, dpi, cfPool, h, cacheFile)'; t = 'TestHybridCloudflareModesWiring' },
  @{ n = 'CF direct: route also over NAT64 (not Direct)'; f = 'main.go'; o = 'if *modeFlag == "direct" && nat == nil && *cfCache != ""'; r = 'if *modeFlag == "direct" && *cfCache != ""'; t = 'TestHybridCloudflareModesWiring' },
  @{ n = 'CF direct: route without the app asking (Psiphon branch helper too)'; f = 'main.go'; o = 'if *modeFlag == "direct" && nat == nil && *cfCache != ""'; r = 'if *modeFlag == "direct" && nat == nil'; t = 'TestHybridCloudflareModesWiring' },
  @{ n = 'CF direct: route never started'; f = 'main.go'; o = '		startDirectCloudflare(ctx, srv, ciadpiAddr(*listen), resolver, *cfCache)'; r = ''; t = 'TestHybridCloudflareModesWiring' },
  @{ n = 'CF direct: app gives -cf-cache to NAT64/Psiphon branches too'; f = '../app/Rah/Engines.cs'; o = '+ (Direct && Pure ? $" -cf-cache'; r = '+ (Direct ? $" -cf-cache'; t = 'TestHybridCloudflareModesWiring' },
  @{ n = 'CF direct: app never asks for the route'; f = '../app/Rah/Engines.cs'; o = '+ (Direct && Pure ? $" -cf-cache'; r = '+ (false ? $" -cf-cache'; t = 'TestHybridCloudflareModesWiring' },
  # 0.12.0-cf stage 2: the Cloudflare front (-mode cf) of a combined manual method — edge for Cloudflare's ranges, the method's tunnel for the rest, never Direct
  @{ n = 'CF front: runs without -cf-fallback'; f = 'cfroute.go'; o = '	if o.fallback == "" {'; r = '	if false {'; t = 'TestHybridCloudflareFrontFlags' },
  @{ n = 'CF front: edge without desync (dns strategy kept)'; f = 'cfroute.go'; o = '	if s == "" || s == "dns" {'; r = '	if s == "" {'; t = 'TestHybridCloudflareFrontFlags' },
  @{ n = 'CF front: -mode cf rejected by main'; f = 'main.go'; o = ' && *modeFlag != "hybrid" && *modeFlag != "cf" {'; r = ' && *modeFlag != "hybrid" {'; t = 'TestHybridCloudflareModesWiring' },
  @{ n = 'CF front: edge failure falls back to Direct instead of the method'; f = 'cfroute.go'; o = 'h, cfPool := newCloudflareFront(dpi, routeTunnel, tunnel, hc.lookup4)'; r = 'h, cfPool := newCloudflareFront(dpi, routeDirect, tunnel, hc.lookup4)'; t = 'TestHybridCloudflareModesWiring' },
  @{ n = 'CF front: names resolved on the user line, not through the method'; f = 'cfroute.go'; o = 'hc := newHostCache(newDoHResolverMulti(ipStreamDialer(tunnel)))'; r = 'hc := newHostCache(newDoHResolverMulti(ipStreamDialer(socksIP(dpiAddr))))'; t = 'TestHybridCloudflareModesWiring' },
  @{ n = 'CF front: not ready until the scan'; f = 'cfroute.go'; o = '	st.ready.Store(true) // ready at once'; r = '	// ready at once'; t = 'TestHybridCloudflareModesWiring' },
  @{ n = 'CF front: scan blocks the front'; f = 'cfroute.go'; o = 'go runCloudflareScan(ctx, dpi, cfPool, h, o.cfCache)'; r = 'runCloudflareScan(ctx, dpi, cfPool, h, o.cfCache)'; t = 'TestHybridCloudflareModesWiring' },
  @{ n = 'CF front: front mode raced like hybrid'; f = 'hybrid.go'; o = "	if h.front {`n		return h.openFront"; r = "	if false {`n		return h.openFront"; t = 'TestHybridCloudflareFrontCombined' },
  @{ n = 'CF front: sanctioned Google service sent to the edge (Iranian IP)'; f = 'hybrid.go'; o = 'if !needsForeignExit(host) && !isGoogleHost(host) && h.cloudflareReady()'; r = 'if !isGoogleHost(host) && h.cloudflareReady()'; t = 'TestHybridCloudflareFrontCombined' },
  @{ n = 'CF front: Google host sent to the edge'; f = 'hybrid.go'; o = 'if !needsForeignExit(host) && !isGoogleHost(host) && h.cloudflareReady()'; r = 'if !needsForeignExit(host) && h.cloudflareReady()'; t = 'TestHybridCloudflareFrontCombined' },
  @{ n = 'CF front: every port sent to the edge'; f = 'hybrid.go'; o = '!isGoogleHost(host) && h.cloudflareReady() && isCloudflareIP(ip) && cloudflareWebPort(port) {'; r = '!isGoogleHost(host) && h.cloudflareReady() && isCloudflareIP(ip) {'; t = 'TestHybridCloudflareFrontCombined' },
  @{ n = 'CF front: every address sent to the edge'; f = 'hybrid.go'; o = '!isGoogleHost(host) && h.cloudflareReady() && isCloudflareIP(ip) && cloudflareWebPort(port) {'; r = '!isGoogleHost(host) && h.cloudflareReady() && cloudflareWebPort(port) {'; t = 'TestHybridCloudflareFrontCombined' },
  @{ n = 'CF front: the method tunnel is never the fallback'; f = 'hybrid.go'; o = 'for _, k := range []routeKind{routeWarp, routeTunnel, routeDirect} {'; r = 'for _, k := range []routeKind{routeWarp, routeDirect} {'; t = 'TestHybridCloudflareFrontCombined' },
  # 0.12.0-cf-leak (field 2026-12-21): IP checks / sanctioned services / /cdn-cgi/trace never on the edge (the user's Iranian address)
  @{ n = 'CF leak: tunnel-only hosts sent to the edge'; f = 'hybrid.go'; o = '		if cfTunnelOnly(host, first) {'; r = '		if false {'; t = 'TestHybridCloudflareFrontKeepsIPChecksOnTunnel' },
  @{ n = 'CF leak: tunnel-only list ignored'; f = 'cloudflare.go'; o = 'err != nil && hasSuffix(host, cfTunnelOnlySuffixes) {'; r = 'err != nil && false {'; t = 'TestHybridCloudflareFrontKeepsIPChecksOnTunnel' },
  @{ n = 'CF leak: IP checks missing from the list'; f = 'cloudflare.go'; o = '	"cloudflare.com", "one.one.one.one", "icanhazip.com", "ip.sb",'; r = '	"one.one.one.one",'; t = 'TestHybridCloudflareFrontKeepsIPChecksOnTunnel' },
  @{ n = 'CF leak: sanctioned AI services missing from the list'; f = 'cloudflare.go'; o = '	"openai.com", "chatgpt.com", "oaistatic.com", "oaiusercontent.com", "sora.com", "claude.ai", "claude.com", "anthropic.com",'; r = ''; t = 'TestHybridCloudflareFrontKeepsIPChecksOnTunnel' },
  @{ n = 'CF leak: /cdn-cgi/trace over plain HTTP sent to the edge'; f = 'cloudflare.go'; o = 'len(f) >= 2 && strings.Contains(strings.ToLower(f[1]), "/cdn-cgi/trace")'; r = 'len(f) >= 2 && false'; t = 'TestHybridCloudflareFrontKeepsIPChecksOnTunnel' },
  @{ n = 'CF leak: trace path matched case-sensitively'; f = 'cloudflare.go'; o = 'strings.Contains(strings.ToLower(f[1]), "/cdn-cgi/trace")'; r = 'strings.Contains(f[1], "/cdn-cgi/trace")'; t = 'TestHybridCloudflareTunnelOnlyMatch' },
  @{ n = 'CF leak: lookalike suffix matched (xchatgpt.com)'; f = 'hybrid.go'; o = 'if host == s || strings.HasSuffix(host, "."+s) {'; r = 'if strings.HasSuffix(host, s) {'; t = 'TestHybridCloudflareTunnelOnlyMatch' },
  @{ n = 'CF leak: kept connections not counted (cfkeep)'; f = 'hybrid.go'; o = '			h.cfKept.Add(1)'; r = '			_ = 0'; t = 'TestHybridCloudflareFrontKeepsIPChecksOnTunnel' },
  @{ n = '0.11.2: WARP warm check waits for DNS (no fixed Cloudflare address)'; f = 'hybrid_run.go'; o = 'netip.MustParseAddr("104.16.123.96"), netip.MustParseAddr("104.16.124.96")'; r = ''; t = 'TestHybridWarpWarmWithoutDNS' },
  @{ n = '0.11.2: no warm deadline (ready only when Direct or WARP works)'; f = 'hybrid_run.go'; o = "		case <-warmT:`n			if anyUp() {"; r = "		case <-warmT:`n			if false {"; t = 'TestHybridReadyAtWarmDeadline' },
  @{ n = '0.11.2: warm-up never gives up'; f = 'hybrid_run.go'; o = "		case <-deadline:`n			return anyUp()"; r = "		case <-deadline:`n			continue"; t = 'TestHybridWarmGivesUpWhenNothingWorks' },
  @{ n = '0.11.2: relay waits for both directions after a reset (leak)'; f = 'socks.go'; o = "	if err := <-errc; err != nil {`n		c.Close()`n		up.Close()`n	}"; r = "	<-errc"; t = 'TestHybridRelayResetClosesBoth' },
  @{ n = '0.11.2: no cap on concurrent per-service measurements'; f = 'hybrid.go'; o = 'if h.probeN.Add(1) > h.probeMax {'; r = 'if h.probeN.Add(1) > 1<<30 {'; t = 'TestHybridProbeConcurrencyCapped' },
  @{ n = '0.11.3: sanctioned Google services take the serverless Google route (Iranian IP)'; f = 'hybrid.go'; o = '	if needsForeignExit(host) {'; r = '	if false {'; t = 'TestHybridSanctionedGoogleUsesWarp' },
  @{ n = '0.11.6 exit-prefs: sanctioned Google service falls back to the Google route (Iranian IP) when WARP fails'; f = 'hybrid.go'; o = '		h.foreignExitFail.Add(1)'; r = "		if g := h.only(ctx, routeGoogle, host, ip, port, first, send); g.err == nil {`n			return g, nil`n		}`n		h.foreignExitFail.Add(1)"; t = 'TestHybridSanctionedGoogleUsesWarp' },
  @{ n = '0.11.6 exit-prefs: added sanctioned endpoints (Firebase auth, Gemini web API, SDK downloads) missing'; f = 'hybrid.go'; o = '"identitytoolkit.googleapis.com", "securetoken.googleapis.com", "alkalimakersuite-pa.clients6.google.com",'; r = '"securetoken.googleapis.com",'; t = 'TestHybridForeignExitDomains' },
  @{ n = '0.11.6: Direct resolver has no DNS-over-TCP-53 fallback (DoH blocked → E110)'; f = 'resolver.go'; o = "	for _, a := range tcpDNSServers {`n		r.rs = append(r.rs, dns.NewTCPResolver(d, a))"; r = "	for _, a := range tcpDNSServers[:0] {`n		r.rs = append(r.rs, dns.NewTCPResolver(d, a))"; t = 'TestDNSFallbackTCP53WhenDoHBlocked' },
  @{ n = '0.11.6: Hybrid resolver has no DNS-over-TCP-53 fallback (DoH blocked → E118)'; f = 'hybrid_run.go'; o = 'for _, a := range tcpDNSServers { // 0.11.6'; r = 'for _, a := range tcpDNSServers[:0] { // 0.11.6'; t = 'TestDNSFallbackTCP53HybridMulti' }
)
Push-Location src/outline
$survived = 0
$base = go test -count=1 -run 'Hybrid|Google|DNSFallback' . 2>&1
if ($LASTEXITCODE -ne 0) { Log "real source: hybrid tests FAIL`n$($base -join "`n")"; Pop-Location; exit 1 }
Log 'real source: hybrid tests pass'
foreach ($m in $mutants) {
  if (-not (Mut-Want "src/outline/$($m.f)")) { continue }
  if ($m.t -notmatch 'Hybrid|Google|DNSFallback') { Log "BROKEN MUTANT (its test $($m.t) is outside -run 'Hybrid|Google|DNSFallback'): $($m.n)"; $survived++; continue }
  $orig = [IO.File]::ReadAllText((Resolve-Path $m.f))
  $nl = if ($orig.Contains("`r`n")) { "`r`n" } else { "`n" }   # checkout on Windows may use CRLF
  $o = $m.o.Replace("`r", '').Replace("`n", $nl); $rep = $m.r.Replace("`n", $nl)
  if (-not $orig.Contains($o)) { Log "BROKEN MUTANT (pattern not found): $($m.n)"; $survived++; continue }
  $idx = $orig.IndexOf($o)
  [IO.File]::WriteAllText((Resolve-Path $m.f), $orig.Substring(0, $idx) + $rep + $orig.Substring($idx + $o.Length))
  $out = go test -count=1 -run "^$($m.t)`$" . 2>&1   # 0.12.0-test: only the mutant's own test (70+ mutants × the whole suite exceeded the step budget)
  $rc = $LASTEXITCODE
  [IO.File]::WriteAllText((Resolve-Path $m.f), $orig)
  $failed = @($out | Select-String '^--- FAIL: (\S+)' | ForEach-Object { $_.Matches[0].Groups[1].Value })
  $built = -not ($out -match '\[build failed\]|cannot use|declared and not used|undefined:')
  if (-not $built) { Log "BROKEN MUTANT (does not compile): $($m.n)"; $out | Select-Object -First 5 | ForEach-Object { Log "    $_" }; $survived++ }
  elseif ($rc -eq 0) { Log "SURVIVED: $($m.n) — the tests pass without this part"; $survived++ }
  elseif ($failed -notcontains $m.t) { Log "WEAK: $($m.n) — caught by $($failed -join ', ') but not by $($m.t)"; $survived++ }
  else { Log "killed: $($m.n) → failing: $($failed -join ', ')" }
}
Mut-Summary
$after = go test -count=1 -run 'Hybrid|Google|DNSFallback' . 2>&1
Pop-Location
if ($LASTEXITCODE -ne 0) { Log 'source not restored correctly'; exit 1 }
if ($survived -gt 0) { Log "MUTATION CHECK FAILED ($survived)"; exit 1 }
Log "MUTATION CHECK OK ($($mutants.Count) mutants, each caught by its test)"
