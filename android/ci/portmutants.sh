#!/usr/bin/env bash
# 0.13.0 Android port (Tor/Fenix/Ghost/Windscribe/Proton/free config): the pure-logic
# plan tests must fail if key ported decisions regress.
# Usage (repo root, gradle on PATH): bash android/ci/portmutants.sh
set -u
. android/ci/mutsel.sh; mut_init port 'android/app/src/test/java/com/rahvpn/app/*' 'android/ci/portmutants.sh'   # CI: changed-files / shard selection (unset = all)
bad=0
mut() { # $1=name $2=file $3=sed-expr $4=grep-pattern-that-must-appear $5=test-class
  mut_want "$2" || return 0
  local F="$2"; cp "$F" /tmp/portmut.bak; sed -i "$3" "$F"
  if ! grep -qF "$4" "$F"; then echo "MUTANT $1: pattern not found"; bad=$((bad+1)); cp /tmp/portmut.bak "$F"; return; fi
  if gradle -p android --no-daemon -q testReleaseUnitTest --tests "com.rahvpn.app.$5" > /tmp/portmut.log 2>&1; then
    echo "MUTANT $1 SURVIVED"; bad=$((bad+1)); else echo "mutant $1 killed"; fi
  cp /tmp/portmut.bak "$F"
}
P=android/app/src/main/java/com/rahvpn/app/Plan.kt
mut ported-modes-dropped "$P" 's/Mode.Tor, Mode.Fenix, Mode.Ghost, Mode.Windscribe, Mode.Proton, Mode.FreeConfig/Mode.Tor/' 'val PORTED = setOf(Mode.Tor, Mode.Veilora)' PlanTest
mut ported-modes-reordered "$P" 's/Hybrid, Tor, Fenix,/Hybrid, Fenix, Tor,/' 'Hybrid, Fenix, Tor,' PlanTest
mut tor-deadline-90 "$P" 's/Mode.Direct, Mode.Tor -> 180/Mode.Direct -> 180/' 'Mode.Direct -> 180' PlanTest
mut mode-migration-outline-kept "$P" 's/old == 7 -> 0/old == 7 -> 7/' 'old == 7 -> 7' PlanTest
# 0.13.0 owner (2026-12-29): TUN data check = overlapping probes, first success wins (not one 8 s probe at a time)
mut tuncheck-serial "$P" 's/const val PROBE_WAVE_MS = 1000L/const val PROBE_WAVE_MS = 100000L/' 'PROBE_WAVE_MS = 100000L' PlanTest
mut tuncheck-one-in-flight "$P" 's/const val PROBE_MAX_IN_FLIGHT = 4/const val PROBE_MAX_IN_FLIGHT = 1/' 'PROBE_MAX_IN_FLIGHT = 1' PlanTest
T=android/app/src/main/java/com/rahvpn/app/TorPlan.kt
mut tor-port-wrong "$T" 's/const val PORT = 10880/const val PORT = 10881/' 'const val PORT = 10881' TorPlanTest
mut tor-exit-ir-allowed "$T" 's/ExcludeExitNodes {ir}/ExcludeExitNodes {de}/' 'ExcludeExitNodes {de}' TorPlanTest
F=android/app/src/main/java/com/rahvpn/app/FenixPlan.kt
mut fenix-doh-not-local "$F" 's|https+local://1.1.1.1|https://1.1.1.1|' 'https://1.1.1.1/dns-query' FenixPlanTest
mut fenix-renew-retry-slow "$F" 's/const val RENEW_RETRY_MS = 15_000L/const val RENEW_RETRY_MS = 60_000L/' 'RENEW_RETRY_MS = 60_000L' FenixPlanTest
mut direct-pure-dropped "$P" 's/if (sel == "race" || sel == "direct") r("pure", 10856, 10856)/if (false) r("pure", 10856, 10856)/' 'if (false) r("pure"' PlanTest
mut direct-pure-foreign "$P" 's/Kind.Rah -> !pure/Kind.Rah -> true/' 'Kind.Rah -> true' PlanTest
mut fenix-quota-due-never "$F" 's/now - quotaAt >= 60/now - quotaAt >= 60000/' '>= 60000' FenixPlanTest
mut fenix-rec-ignored "$F" 's/?: l.firstOrNull { it.cc == "REC" } ?: l\[0\]/?: l[0]/' '?: l[0]' FenixPlanTest
mut fenix-anycast-us "$F" 's/if (name.contains("Anycast", ignoreCase = true)) continue//' 'val name = s(c, "name")' FenixPlanTest
G=android/app/src/main/java/com/rahvpn/app/GhostPlan.kt
mut ghost-direct-via-uplink "$G" 's/fun tunnelUplinkFor(pref: String?, uplinkPort: Int): Int = if (isDirect(pref)) 0 else uplinkPort/fun tunnelUplinkFor(pref: String?, uplinkPort: Int): Int = uplinkPort/' 'tunnelUplinkFor(pref: String?, uplinkPort: Int): Int = uplinkPort' GhostPlanTest
mut ghost-api-direct "$G" 's/fun apiUplinkFor(pref: String?, uplinkPort: Int): Int = uplinkPort/fun apiUplinkFor(pref: String?, uplinkPort: Int): Int = if (isDirect(pref)) 0 else uplinkPort/' 'apiUplinkFor(pref: String?, uplinkPort: Int): Int = if (isDirect(pref)) 0' GhostPlanTest
mut ghost-api-race-direct-loses "$G" 's/directOk -> 0/directOk -> uplinkPort/' 'directOk -> uplinkPort' GhostPlanTest
mut ghost-cache-ignored "$G" 's/if (fresh.isNotEmpty()) fresh else parseServers(cachedJson)/fresh/' 'List<Server> = fresh' GhostPlanTest
mut ghost-apidown-text-wrong "$G" 's/direct -> "API/direct \&\& hasUplink -> "API/' 'direct && hasUplink -> "API ‏Ghostunnel مستقیم' GhostPlanTest
mut ghost-uplink-wait-flat "$G" 's/val UPLINK_WAIT_DELAYS_MS = intArrayOf(0, 500, 1000, 2000)/val UPLINK_WAIT_DELAYS_MS = intArrayOf(0, 0, 0, 0)/' 'intArrayOf(0, 0, 0, 0)' GhostPlanTest
mut ghost-uplink-wait-unbounded "$G" 's/const val UPLINK_PROBE_TIMEOUT_MS = 4000/const val UPLINK_PROBE_TIMEOUT_MS = 30000/' 'UPLINK_PROBE_TIMEOUT_MS = 30000' GhostPlanTest
mut ghost-probe-too-short "$G" 's/const val PROBE_TIMEOUT_MS = 4000/const val PROBE_TIMEOUT_MS = 1200/' 'PROBE_TIMEOUT_MS = 1200' GhostPlanTest
mut ghost-probe-wait-early "$G" 's/const val PROBE_GRACE_MS = 1000/const val PROBE_GRACE_MS = 0/' 'PROBE_GRACE_MS = 0' GhostPlanTest
mut ghost-connect-budget-removed "$G" 's/elapsedMs < CONNECT_BUDGET_MS/true/' 'connectAttemptAllowed(elapsedMs: Long): Boolean = true' GhostPlanTest
mut ghost-uplink-probe-short "$G" 's/const val UPLINK_PROBE_TIMEOUT_MS = 4000/const val UPLINK_PROBE_TIMEOUT_MS = 2500/' 'UPLINK_PROBE_TIMEOUT_MS = 2500' GhostPlanTest
mut outline-trace-cap-150 "$P" 's/fun outlineTraceCapSec(hybrid: Boolean) = if (hybrid) 150 else 180/fun outlineTraceCapSec(hybrid: Boolean) = 150/' 'fun outlineTraceCapSec(hybrid: Boolean) = 150' PlanTest
mut outline-ready-cap-short "$P" 's/fun outlineReadyCapSec(hybrid: Boolean) = if (hybrid) 130 else 110/fun outlineReadyCapSec(hybrid: Boolean) = if (hybrid) 130 else 60/' 'else 60' PlanTest
# 2026-12-29 owner items 5 + 7: next untried server, dead servers last, no hysteria2 attempt, no invented SG/AU, REALITY host from transports
mut ghost-hysteria-attempted "$G" 's/"auto" -> TRANSPORT_ORDER.filter { buildable(it) }/"auto" -> TRANSPORT_ORDER.toList()/' 'TRANSPORT_ORDER.toList()' GhostPlanTest
mut ghost-next-repeats-pair "$G" 's/t in it.transports \&\& tryKey(it, t) !in tried \&\& /t in it.transports \&\& /' 'filter { t in it.transports && (allowDead' GhostPlanTest
mut ghost-dead-ignored "$G" 's/(allowDead || dead == null || !dead(it.id))/true/' 'tried && true }' GhostPlanTest
mut ghost-dead-never-expires "$G" 's/nowSec - it < DEAD_SEC/true/' 'let { true }' GhostPlanTest
mut ghost-sg-au-invented "$G" 's/for ((cc, city) in clean)/for ((cc, city) in clean.ifEmpty { listOf("SG" to "Singapore", "AU" to "Australia") })/' 'clean.ifEmpty { listOf("SG"' GhostPlanTest
mut ghost-host-transports-ignored "$G" 's/for (want in listOf("reality", null))/for (want in listOf<String?>())/' 'listOf<String?>()' GhostPlanTest
W=android/app/src/main/java/com/rahvpn/app/WgConfigPlan.kt
mut wg-redact-keeps-key "$W" 's/(?:PrivateKey|PresharedKey|Password|Token|Secret)/(?:PresharedKey|Password|Token|Secret)/' '(?:PresharedKey|Password|Token|Secret)' WgConfigPlanTest
# Engines wiring (Plan specs for the ported modes): Auto must race only configured
# Fenix/Ghost/Free, ported exits are foreign, ports must not collide.
mut auto-fenix-unconfigured "$P" 's/if (Mode.Fenix in configured) l.add(fenixSpec())/if (true) l.add(fenixSpec())/' 'if (true) l.add(fenixSpec())' PlanTest
mut auto-ghost-unconfigured "$P" 's/if (Mode.Ghost in configured) l.add(ghostSpec().copy(delay = 10))/if (true) l.add(ghostSpec().copy(delay = 10))/' 'if (true) l.add(ghostSpec().copy(delay = 10))' PlanTest
mut ported-not-foreign "$P" 's/Kind.Tor, Kind.Fenix, Kind.Ghost, Kind.Wg, Kind.Veilora -> true/Kind.Tor, Kind.Fenix, Kind.Ghost, Kind.Wg, Kind.Veilora -> false/' 'Kind.Veilora -> false' PlanTest
mut ghost-port-collides-fenix "$P" 's/const val GHOST_PORT = 10885/const val GHOST_PORT = 10884/' 'const val GHOST_PORT = 10884' PlanTest
mut free-source-wrong "$P" 's/Mode.FreeConfig -> wgSpec(WgConfigPlan.Source.Free, FREE_PORT, "free")/Mode.FreeConfig -> wgSpec(WgConfigPlan.Source.Proton, FREE_PORT, "free")/' 'Source.Proton, FREE_PORT' PlanTest
mut ghost-uplink-fenix-same-port "$P" 's/const val GHOST_FENIX_PORT = 10889/const val GHOST_FENIX_PORT = 10884/' 'const val GHOST_FENIX_PORT = 10884' PlanTest
E=android/app/src/main/java/com/rahvpn/app/Errors.kt
mut ghost-login-code-wrong "$E" 's/const val GhostLogin = "E187"/const val GhostLogin = "E180"/' 'GhostLogin = "E180"' PlanTest
mut ported-tun-needs-same-ip "$P" 's/ported -> loc.isNotEmpty()/ported -> traceIp == winnerIp \&\& loc.isNotEmpty()/' 'ported -> traceIp == winnerIp' PlanTest
mut ported-tun-iran-allowed "$P" 's/!loc.equals("IR", true)/true/' 'ported -> loc.isNotEmpty() && true' PlanTest
mut grace-cap-30 "$P" 's/coerceIn(5.0, 10.0)/coerceIn(10.0, 30.0)/' 'coerceIn(10.0, 30.0)' PlanTest
mut dead-engine-one-sample "$P" 's/if (!engineAlive \&\& !dataOk) prev + 1 else 0/if (!engineAlive) prev + 2 else 0/' 'prev + 2' PlanTest
mut masque-h3-no-delay "$P" 's/"masque-h3", "--masque", 10818, 5)/"masque-h3", "--masque", 10818)/' '"masque-h3", "--masque", 10818)' PlanTest
FC=android/app/src/main/java/com/rahvpn/app/FreeConfigPlan.kt
mut free-exit-iran-ok "$FC" 's/return if (c == "") l != "IR" else l == c/return true/' 'return true' FreeConfigPlanTest
mut free-mirror-raw-only "$FC" 's|https://cdn.jsdelivr.net/gh/|https://raw.githubusercontent.com/|' 'raw.githubusercontent.com/$REPO@$BRANCH' FreeConfigPlanTest
mut free-auto-one-country "$FC" 's/val AUTO_CODES = COUNTRIES.map { it.code }/val AUTO_CODES = listOf("DE")/' 'AUTO_CODES = listOf("DE")' FreeConfigPlanTest
mut free-interleave-concat "$FC" 's/if (i < l.size)/if (i == 0 \&\& l.isNotEmpty())/' 'if (i == 0 && l.isNotEmpty())' FreeConfigPlanTest
mut ghost-auto-load-only "$G" 's/\.thenBy { regionRank(it.cc) }/.thenBy { 0 }/' 'thenBy { 0 }' GhostPlanTest
mut ghost-region-before-latency "$G" 's/\.thenBy { it.latencyMs ?: Int.MAX_VALUE }/.thenBy { regionRank(it.cc) }/' 'thenBy { regionRank(it.cc) }' GhostPlanTest
mut ghost-probe-one-region "$G" 's/while (out.size < limit && byRegion.any { it.isNotEmpty() })/while (false)/' 'while (false)' GhostPlanTest
mut ghost-region-au-near "$G" 's/"RU", "MT", "IS" -> 1/"RU", "MT", "IS", "AU" -> 0/' '"AU" -> 0' GhostPlanTest
mut ghost-fastest-ignored "$G" 's/it.latencyMs ?: Int.MAX_VALUE/it.load + 100000/' 'it.load + 100000' GhostPlanTest
mut ghost-unmeasured-fastest "$G" 's/it.latencyMs ?: Int.MAX_VALUE/it.latencyMs ?: 0/' 'it.latencyMs ?: 0' GhostPlanTest
mut ghost-probe-explicit-fills "$G" 's/\.filter { it.server.cc == want }/.filter { true }/' 'filter { true }' GhostPlanTest
mut free-reality-no-pbk "$FC" 's/if (pbk.isEmpty()) return null/if (false) return null/' 'if (false) return null' FreeConfigPlanTest
# Field-test batch 2026-12-28: wave stagger, deadlines, hybrid/masque NAT64, psiphon
# chain TUN verdict, psiphon config/dir/seed, route sniff, watchdog bounds, free-config
# speed caps/waves/dedupe/DoH, official-site allowlist/success/download rules.
mut masque-psiphon-deadline-90 "$P" 's/Mode.Masque, Mode.Psiphon -> 150/Mode.Masque, Mode.Psiphon -> 90/' 'Mode.Masque, Mode.Psiphon -> 90' PlanTest
mut hybrid-nat64-masque-back "$P" 's/hybrid-wg-nat64-${gp.first}/hybrid-masque-nat64-${gp.first}/' 'hybrid-masque-nat64-${gp.first}' PlanTest
mut hybrid-auto-peer-de "$P" 's/NAT64_PREFIXES\[1\]/NAT64_PREFIXES[0]/' 'NAT64_PREFIXES[0].second, true)}", ports[2]' PlanTest
mut masque-nat64-no-wg-fallback "$P" 's/if (!wg \&\& sel == "nat64")/if (false)/' 'if (false) {' PlanTest
mut warp-via-psiphon-no-delay "$P" 's/if (sel == "auto") 5 else 0/if (sel == "auto") 0 else 0/' 'if (sel == "auto") 0 else 0' PlanTest
mut auto-ghost-no-delay "$P" 's/ghostSpec().copy(delay = 10)/ghostSpec().copy(delay = 0)/' 'ghostSpec().copy(delay = 0)' PlanTest
mut auto-free-no-delay "$P" 's/delay = if (prio == SmartAiPlan.PRIORITY_FREE) 0 else 12/delay = 0/' 'copy(delay = 0))' PlanTest
mut auto-psiphon-chain-no-delay "$P" 's/"warp-psiphon", "--masque --h2 --psiphon$pr", 10816, 8)/"warp-psiphon", "--masque --h2 --psiphon$pr", 10816, 0)/' '10816, 0)' PlanTest
mut auto-direct-psiphon-no-delay "$P" 's/if (m == auto \&\& branch == "psiphon") 6 else 0/if (m == auto \&\& branch == "psiphon") 0 else 0/' 'branch == "psiphon") 0 else 0' PlanTest
mut psiphon-tun-needs-ip "$P" 's/psiphon -> loc.isNotEmpty()/psiphon -> traceIp == winnerIp \&\& loc.isNotEmpty()/' 'psiphon -> traceIp == winnerIp' PlanTest
mut reverse-tun-no-warp "$P" 's/reverse -> isWarp \&\&/reverse -> true \&\&/' 'reverse -> true &&' PlanTest
mut psiphon-pool-small "$P" 's/ConnectionWorkerPoolSize\\": 30/ConnectionWorkerPoolSize\\": 3/' 'ConnectionWorkerPoolSize\": 3' PlanTest
mut psiphon-dir-not-shared "$P" 's/"hybrid-warp-via-psiphon" -> "warp-via-psiphon"/"hybrid-warp-via-psiphon" -> "hybrid-warp-via-psiphon"/' '"hybrid-warp-via-psiphon" -> "hybrid-warp-via-psiphon"' PlanTest
mut psiphon-seed-overwrites "$P" 's/name == "psiphon-cdn" \&\& targetEmpty/name == "psiphon-cdn"/' 'Boolean = name == "psiphon-cdn"' PlanTest
mut route-sniff-on "$P" 's/"AETHER_ROUTE_SNIFF" to "0"/"AETHER_ROUTE_SNIFF" to "1"/' '"AETHER_ROUTE_SNIFF" to "1"' PlanTest
mut watchdog-no-cap "$P" 's/attempts < 3/attempts < 99/' 'attempts < 99' PlanTest
mut watchdog-one-sample "$P" 's/deadStreak >= 6/deadStreak >= 1/' 'deadStreak >= 1' PlanTest
mut free-fetch-wait-all "$FC" 's/listsReady >= FETCH_ENOUGH_LISTS/listsReady >= 999/' 'listsReady >= 999' FreeConfigPlanTest
mut free-stage1-wait-all "$FC" 's/handshakes >= STAGE1_ENOUGH/handshakes >= 9999/' 'handshakes >= 9999' FreeConfigPlanTest
mut free-stage2-one-wave "$FC" 's/if (sortedCount > STAGE2_COUNT)/if (false)/' 'return if (false) listOf(first' FreeConfigPlanTest
mut free-score-delay-only "$FC" 's/val dl = if (bytes > 0 && dlMs > 0)/val dl = if (false)/' 'val dl = if (false)' FreeConfigPlanTest
mut free-score-partial-full "$FC" 's|BW_BYTES.toDouble() \* dlMs / bytes|dlMs.toDouble()|' 'maxOf(dlMs.toDouble(), dlMs.toDouble())' FreeConfigPlanTest
mut free-rank-unmeasured-first "$FC" 's/if (bytes == null) 1_000_000.0 + delayMs/if (bytes == null) delayMs.toDouble()/' 'if (bytes == null) delayMs.toDouble()' FreeConfigPlanTest
mut free-hostport-dupes "$FC" 's/seenHostPort.add(link.host.lowercase() + ":" + link.port)/true/' 'seen.add(link.key) && true' FreeConfigPlanTest
mut free-dns-plain "$FC" 's|https://1.1.1.1/dns-query|1.1.1.1|' '1.1.1.1\",\"https://8.8.8.8' FreeConfigPlanTest
OS=android/app/src/main/java/com/rahvpn/app/OfficialSitePlan.kt
mut site-allowlist-open "$OS" 's/return HOSTS\[site\].orEmpty().any/return true || HOSTS[site].orEmpty().any/' 'return true || HOSTS[site]' OfficialSitePlanTest
mut site-recaptcha-whole-google "$OS" 's|path.startsWith("/recaptcha")|true|' 'h == "www.google.com" && true' OfficialSitePlanTest
mut site-http-allowed "$OS" 's/if (!u.scheme.equals("https", true)) null/if (false) null/' 'if (false) null else u.host' OfficialSitePlanTest
mut fenix-success-no-state "$OS" 's/return "code" in params \&\& "state" in params/return "code" in params/' 'return "code" in params' OfficialSitePlanTest
WS=android/app/src/main/java/com/rahvpn/app/WgStore.kt
mut wgstore-corrupt-overwritten "$WS" 's/if (old == null)/if (false)/' 'if (false) { lastStoreError' WgStoreTest
mut blob-capture-oversize-ok "$OS" 's/text.toByteArray(Charsets.UTF_8).size > ModeUiPlan.MAX_IMPORT_BYTES/false/' 'if (text.isEmpty() || false) return null' OfficialSitePlanTest
mut download-gate-any-host "$OS" 's/site.source != null && officialHost(site, url)/site.source != null/' 'site.source != null' OfficialSitePlanTest
mut download-gate-name-back "$OS" 's/site.source != null && officialHost(site, url)/site.source != null \&\& officialHost(site, url) \&\& (url ?: "").endsWith(".conf")/' 'endsWith(".conf")' OfficialSitePlanTest
mut download-redirect-any-host "$OS" 's/resolved.takeIf { officialHost(site, it) }/resolved.takeIf { true }/' 'resolved.takeIf { true }' OfficialSitePlanTest
mut download-redirect-200 "$OS" 's/status in setOf(301,/status in setOf(200, 301,/' 'setOf(200, 301,' OfficialSitePlanTest
mut import-captcha-allowed "$OS" 's/site.source != null && officialHost(site, url)/site.source != null \&\& allowed(site, url)/' 'site.source != null && allowed(site, url)' OfficialSitePlanTest
mut site-generator-url-old "$OS" 's|https://windscribe.com/myaccount/config-generator#wireguard|https://windscribe.com/getconfig/wireguard|' 'getconfig/wireguard' OfficialSitePlanTest
mut blob-poll-clears-capture "$OS" 's/const val BLOB_POLL_JS = "(()=>{const v=window.__rahWgConf/const val BLOB_POLL_JS = "(()=>{const v=window.__rahWgConf=null;window.__rahWgConf/' '__rahWgConf=null;window.__rahWgConf' OfficialSitePlanTest
mut blob-hook-no-fetch-fallback "$OS" 's/else fetch(href)/else miss("x"); \/\/ fetch(href)/' 'miss("x"); // fetch(href)' OfficialSitePlanTest
mut blob-hook-no-detached "$OS" 's/HTMLAnchorElement.prototype.click = function/HTMLAnchorElement.prototype.click0 = function/' 'prototype.click0' OfficialSitePlanTest
mut generator-redirect-never "$OS" 's/if (site.source == null || !officialHost(site, url) || isGeneratorPage(site, url)) return false/if (true) return false/' 'if (true) return false' OfficialSitePlanTest
mut capture-log-no-mime "$OS" 's/${clean(mime)}/na/' 'mime='\''na'\''' OfficialSitePlanTest
mut ovpn-proto-always-udp "$W" 's/low.contains("tcp")/false/' 'proto = if (false)' WgConfigPlanTest
mut openvpn-not-detected "$W" 's/return client && marker/return false/' 'return false' WgConfigPlanTest
mut banner-no-more-download "$OS" 's/می‌توانید باز هم دانلود کنید، یا برگردید/برگردید/' 'برگردید."' OfficialSitePlanTest
mut new-window-any-host "$OS" 's/allowed(site, url) -> NewWindowAction.LoadHere/true -> NewWindowAction.LoadHere/' 'true -> NewWindowAction.LoadHere' OfficialSitePlanTest
mut link-nodata-one-fail "$P" 's/if (it >= 2) Link.NoData/if (it >= 1) Link.NoData/' 'if (it >= 1) Link.NoData' PlanTest
mut link-nodata-never "$P" 's/if (it >= 2) Link.NoData/if (it >= 99) Link.NoData/' 'if (it >= 99) Link.NoData' PlanTest
mut tun-proof-socks-ok "$P" 's/traceAccepted && (viaVpnNetwork || !netTrace)/traceAccepted \/*mut*\//' 'traceAccepted /*mut*/' PlanTest
mut tun-traffic-static-ok "$P" 's/after\[3\] > before\[3\]/after[3] >= before[3]/' 'after[3] >= before[3]' PlanTest
mut initial-nodata-never "$P" 's/if (dataOk) Link.On else Link.NoData/Link.On/' 'initialLink(dataOk: Boolean): Link = Link.On' PlanTest
mut tun-traffic-sent-ok "$P" 's/after\[3\] > before\[3\]/after.sum() > before.sum()/' 'after.sum() > before.sum()' PlanTest
mut site-google-allowed "$OS" 's/Site.Windscribe to listOf("windscribe.com")/Site.Windscribe to listOf("windscribe.com", "accounts.google.com")/' 'accounts.google.com' OfficialSitePlanTest
mut site-captcha-blocked "$OS" 's/private val CAPTCHA_HOSTS = listOf("hcaptcha.com", "challenges.cloudflare.com")/private val CAPTCHA_HOSTS = emptyList<String>()/' 'CAPTCHA_HOSTS = emptyList' OfficialSitePlanTest
mut site-social-message-generic "$OS" 's/if (socialBlocked(url)) socialBlockedMessage(site)/if (false) socialBlockedMessage(site)/' 'if (false) socialBlockedMessage' OfficialSitePlanTest
mut page-error-subresource "$OS" 's/isForMainFrame && (httpStatus/true \&\& (httpStatus/' 'true && (httpStatus' OfficialSitePlanTest
mut page-error-no-external "$OS" 's/«مرورگر خارجی» را بزنید تا از تونل باز شود/دوباره تلاش کنید/' 'دوباره تلاش کنید، یا همین‌جا' OfficialSitePlanTest
mut verify-trace-via-split-proxy "$P" 's/splitProxyPort: Int?): Int = enginePort/splitProxyPort: Int?): Int = splitProxyPort ?: enginePort/' 'Int = splitProxyPort ?: enginePort' PlanTest
SP=android/app/src/main/java/com/rahvpn/app/Split.kt
mut ir-direct-presets-dropped "$SP" 's/"mtnirancell.ir") + PRESETS.flatMap { it.second }).filter/"mtnirancell.ir")).filter/' '"mtnirancell.ir")).filter' SplitTest  # 2026-12-29 item 4: pattern follows the new IRAN_DOMAINS line
mut ir-direct-off-ignored "$SP" 's/if (irDirect \&\& matches(host, iranDomains))/if (matches(host, iranDomains))/' 'if (matches(host, iranDomains)) return true' SplitTest
mut ir-direct-beats-explicit "$SP" 's/if (cfg.matches(host)) return !cfg.only/if (false) return !cfg.only/' 'if (false) return !cfg.only' SplitTest
# 2026-12-29 item 4: Iranian sites direct for every method (front proxy), radiojavan never direct
mut ir-front-proxy-off-default "$SP" 's/if (!active) irDirect else/if (!active) false else/' 'if (!active) false else' SplitTest
mut ir-radiojavan-direct "$SP" 's/val NOT_IRAN_HOSTED = setOf("radiojavan.com")/val NOT_IRAN_HOSTED = setOf<String>()/' 'NOT_IRAN_HOSTED = setOf<String>()' SplitTest
# 2026-12-29 owner item 6: Ghostunnel setting change reconnects a live Ghostunnel connection
UI=android/app/src/main/java/com/rahvpn/app/PortalUi.kt
mut ghost-setting-never-reconnects "$UI" 's/fun reconnectOnSetting(live: Boolean, usesMethod: Boolean): Boolean = live \&\& usesMethod/fun reconnectOnSetting(live: Boolean, usesMethod: Boolean): Boolean = false/' 'Boolean = false' ModeUiPlanTest
mut ghost-setting-reconnects-any "$UI" 's/fun reconnectOnSetting(live: Boolean, usesMethod: Boolean): Boolean = live \&\& usesMethod/fun reconnectOnSetting(live: Boolean, usesMethod: Boolean): Boolean = live \/\/ any/' 'Boolean = live // any' ModeUiPlanTest
MA=android/app/src/main/java/com/rahvpn/app/MainActivity.kt
mut ghost-country-next-only "$MA" 's/GhostNet.setCountry(this, id); updateMode(); ghostSettingChanged(/GhostNet.setCountry(this, id); updateMode(); (/' 'GhostNet.setCountry(this, id); updateMode(); (' ModeUiPlanTest
# 0.13.0 foreign VPN detector + baseline split (ExpressVPN/Firefox VPN already up)
mut foreign-vpn-not-detected "$P" 's/nets.firstOrNull { it.isVpn \&\& it.isInternet }/nets.firstOrNull { false }/' 'nets.firstOrNull { false }' PlanTest
mut foreign-vpn-physical-counted "$P" 's/nets.firstOrNull { it.isVpn \&\& it.isInternet }/nets.firstOrNull { it.isInternet }/' 'nets.firstOrNull { it.isInternet }' PlanTest
mut foreign-vpn-nointernet-counted "$P" 's/nets.firstOrNull { it.isVpn \&\& it.isInternet }/nets.firstOrNull { it.isVpn }/' 'nets.firstOrNull { it.isVpn }' PlanTest
mut baseline-real-conflated "$P" 's/if (detected == null) measuredIp to null else null to measuredIp/measuredIp to null/' 'measuredIp to null' PlanTest
mut baseline-foreign-dropped "$P" 's/if (detected == null) measuredIp to null else null to measuredIp/if (detected == null) measuredIp to null else null to null/' 'else null to null' PlanTest
mut foreign-bypass-accepted "$P" 's/foreign \&\& !foreignExitIp.isNullOrEmpty() \&\& traceIp == foreignExitIp -> false/false \&\& traceIp == foreignExitIp -> false/' 'false && traceIp == foreignExitIp -> false' PlanTest
mut foreign-bypass-own-exit-rejected "$P" 's/foreign \&\& !foreignExitIp.isNullOrEmpty()/!foreignExitIp.isNullOrEmpty()/' '!foreignExitIp.isNullOrEmpty() && traceIp == foreignExitIp -> false' PlanTest
# 2026-12-30 item 2: automatic Proton/Windscribe config, no manual import section
mut site-ready-not-ready "$OS" 's/کانفیگ آمادهٔ اتصال است/کانفیگ ذخیره شده است/' 'کانفیگ ذخیره شده است' OfficialSitePlanTest
mut site-failed-manual "$OS" 's/اول «Create\/ساخت» و بعد «Download\/دانلود» را بزنید/فایل را دستی وارد کنید/' 'دستی وارد کنید' OfficialSitePlanTest
mut ghost-direct-api-fallback-dropped "$G" 's/isDirect(pref) -> 0/isDirect(pref) -> -1/' 'isDirect(pref) -> -1' GhostPlanTest
mut ghost-fallthrough-never "$G" 's/fun fallThroughFixedUplink(code: String?, cancelled: Boolean): Boolean = code == API_DOWN && !cancelled/fun fallThroughFixedUplink(code: String?, cancelled: Boolean): Boolean = false/' 'fallThroughFixedUplink(code: String?, cancelled: Boolean): Boolean = false' GhostPlanTest
mut ghost-probe-stage-generic "$G" 's/"timeout" -> "مهلت تمام شد (blackhole)"/"timeout" -> "مهلت تمام شد"/' '"timeout" -> "مهلت تمام شد"' GhostPlanTest
mut site-windscribe-free-promised "$OS" 's/فقط برای حساب پولی است/برای همهٔ حساب‌ها است/' 'برای همهٔ حساب‌ها است' OfficialSitePlanTest
mut winds-free-route-always-install "$OS" 's/if (installed) WindsFreeRoute.OpenOfficialApp else WindsFreeRoute.InstallOfficialApp/WindsFreeRoute.InstallOfficialApp \/*mut*\//' 'WindsFreeRoute.InstallOfficialApp /*mut*/' OfficialSitePlanTest
mut winds-free-package-wrong "$OS" 's/com.windscribe.vpn/com.windscribe.free/' 'com.windscribe.free' OfficialSitePlanTest
mut winds-free-proxy-promised "$OS" 's/پروکسی رسمی برای برنامهٔ دیگر وجود ندارد/پروکسی رسمی برای برنامهٔ دیگر هست/' 'پروکسی رسمی برای برنامهٔ دیگر هست' OfficialSitePlanTest
mut winds-free-quota-inflated "$OS" 's/بدون حساب ۲ گیگابایت در ماه، با تأیید ایمیل ۱۰ گیگابایت/بدون حساب نامحدود/' 'بدون حساب نامحدود' OfficialSitePlanTest
mut site-social-no-external "$OS" 's/«مرورگر خارجی» را بزنید و آن‌جا برای حسابتان رمز بگذارید/رمز بگذارید/g' 'رمز بگذارید، بعد همین‌جا' OfficialSitePlanTest
# 0.13.0 kill switch holder: TUN held fail-closed through engine death / race / failed race
mut killswitch-hold-without-tun "$P" 's/fun hold(hasTun: Boolean, userWanted: Boolean): Boolean = hasTun && userWanted/fun hold(hasTun: Boolean, userWanted: Boolean): Boolean = userWanted/' 'Boolean = userWanted' PlanTest
mut killswitch-hold-after-stop "$P" 's/fun hold(hasTun: Boolean, userWanted: Boolean): Boolean = hasTun && userWanted/fun hold(hasTun: Boolean, userWanted: Boolean): Boolean = hasTun/' 'Boolean = hasTun' PlanTest
mut killswitch-fail-tears-down "$P" 's/fun afterFail(holding: Boolean): AfterFail = if (holding) AfterFail.KeepHolding else AfterFail.Teardown/fun afterFail(holding: Boolean): AfterFail = AfterFail.Teardown/' 'AfterFail = AfterFail.Teardown' PlanTest
mut killswitch-fail-holds-without-tun "$P" 's/fun afterFail(holding: Boolean): AfterFail = if (holding) AfterFail.KeepHolding else AfterFail.Teardown/fun afterFail(holding: Boolean): AfterFail = AfterFail.KeepHolding/' 'AfterFail = AfterFail.KeepHolding' PlanTest
mut killswitch-no-slow-retry "$P" 's/(deadStreak >= 6 && msSinceLastAttempt >= HOLD_RETRY_MS)/false/' '|| false' PlanTest
mut killswitch-slow-retry-one-probe "$P" 's/(deadStreak >= 6 && msSinceLastAttempt >= HOLD_RETRY_MS)/(msSinceLastAttempt >= HOLD_RETRY_MS)/' '|| (msSinceLastAttempt >= HOLD_RETRY_MS)' PlanTest
mut killswitch-retry-too-soon "$P" 's/const val HOLD_RETRY_MS = 300_000L/const val HOLD_RETRY_MS = 60_000L/' 'HOLD_RETRY_MS = 60_000L' PlanTest
mut killswitch-attempts-not-reset "$P" 's/if (attempts >= 3 && msSinceLastAttempt >= HOLD_RETRY_MS) 1 else attempts + 1/attempts + 1/' 'fun nextAttempts(attempts: Int, msSinceLastAttempt: Long): Int =' PlanTest
VS=android/app/src/main/java/com/rahvpn/app/RahVpnService.kt
mut killswitch-service-tears-down "$VS" 's/teardown(null, keepTun = hold)/teardown(null)/' 'userWanted = false; teardown(null)' PlanTest
mut killswitch-service-foreign-self "$VS" 's/if (!holding) NetWatch.foreignVpn(this)/NetWatch.foreignVpn(this)/' 'NetWatch.foreignVpn(this)?.let' PlanTest
mut killswitch-service-fail-opens "$VS" 's/KillSwitchPlan.AfterFail.KeepHolding/KillSwitchPlan.AfterFail.Teardown/' 'AfterFail.Teardown) {' PlanTest
# P0 lifecycle: teardown off main (life executor), TUN prepare outside the monitor, capture-under-monitor + teardownLock
mut lifecycle-life-cached-pool "$VS" 's/Executors.newSingleThreadExecutor/Executors.newCachedThreadPool/' 'Executors.newCachedThreadPool' PlanTest
mut lifecycle-stop-on-main "$VS" 's/postLife { \/\/ stop/run { \/\/ stop/' 'run { // stop' PlanTest
mut lifecycle-connect-on-main "$VS" 's/postLife { \/\/ connect/run { \/\/ connect/' 'run { // connect' PlanTest
mut lifecycle-revoke-on-main "$VS" 's/postLife { \/\/ revoke/run { \/\/ revoke/' 'run { // revoke' PlanTest
mut lifecycle-destroy-on-main "$VS" 's/postLife { \/\/ destroy/run { \/\/ destroy/' 'run { // destroy' PlanTest
mut lifecycle-stop-kills-next-connect "$VS" 's/stopSelf(startId)/stopSelf()/' 'stopForegroundCompat(); stopSelf()' PlanTest
mut lifecycle-teardown-no-lock "$VS" 's/teardownLock.withLock {/run {/' 'private fun teardown(msg: String?, why: String = "teardown", keepTun: Boolean = false, expectedGen: Int? = null): Boolean {' PlanTest
mut lifecycle-teardown-no-capture "$VS" 's/val cap = synchronized(this) {/val cap = run {/' 'val cap = run {' PlanTest
mut lifecycle-fail-stale-teardown "$VS" 's/teardown(null, expectedGen = my)/teardown(null)/' 'if (!teardown(null)) return' PlanTest
mut lifecycle-tun-prepare-in-monitor "$VS" 's/val b = Builder()/val b = synchronized(this) { Builder() }/' 'val b = synchronized(this) { Builder() }' PlanTest
# P0 SplitProxy: upstream handshake cap + failed-socket cleanup + udpDropped + DNS off the relay thread
mut split-upstream-no-so-timeout "$SP" 's/u.soTimeout = UPSTREAM_HANDSHAKE_TIMEOUT_MS/u.soTimeout = 0/' 'u.soTimeout = 0' SplitTest
mut split-upstream-timeout-zero "$SP" 's/const val UPSTREAM_HANDSHAKE_TIMEOUT_MS = 30_000/const val UPSTREAM_HANDSHAKE_TIMEOUT_MS = 0/' 'UPSTREAM_HANDSHAKE_TIMEOUT_MS = 0' SplitTest
mut split-upstream-failed-socket-leaks "$SP" 's/catch (e: Exception) { q(u); open.remove(u); throw e }/catch (e: Exception) { throw e }/' 'catch (e: Exception) { throw e }' SplitTest
mut split-udp-frag-not-counted "$SP" 's/if (p.length < 4 || buf\[2\].toInt() != 0) { udpDropped.incrementAndGet(); continue }/if (p.length < 4 || buf[2].toInt() != 0) continue/' 'if (p.length < 4 || buf[2].toInt() != 0) continue' SplitTest
mut split-udp-dns-on-relay "$SP" 's/                                pool.execute {/                                run {/' '                                run {' SplitTest
mut split-udp-dns-fail-not-counted "$SP" 's/} catch (_: Exception) { udpDropped.incrementAndGet() } \/\/ dns resolve\/send failure/} catch (_: Exception) { } \/\/ dns resolve\/send failure/' '} catch (_: Exception) { } // dns resolve/send failure' SplitTest
# Owner item 3 «مرورگرها»: locked method, fixed distinct fingerprint, fail-closed gate (BrowserPlan.kt).
# Activation is on only behind the per-launch leak gate; these mutants pin that too.
BP=android/app/src/main/java/com/rahvpn/app/BrowserPlan.kt
mut browser-open-deadline-huge "$BP" 's/const val OPEN_DEADLINE_SEC = 240/const val OPEN_DEADLINE_SEC = 99999/' 'OPEN_DEADLINE_SEC = 99999' BrowserPlanTest
mut browser-leak-gate-off "$BP" 's/const val LEAK_GATE_REQUIRED = true/const val LEAK_GATE_REQUIRED = false/' 'LEAK_GATE_REQUIRED = false' BrowserPlanTest
mut browser-country-lockable-all "$BP" 's/if (cc.length == 2 && !countryLockable(m))/if (false)/' 'if (false)' BrowserPlanTest
mut browser-t1-any-method "$BP" 's/if (cc == "T1" && p.method != "tor")/if (false)/' 'if (false)' BrowserPlanTest
mut browser-leak-dead-proxy-ignored "$BP" 's/if (!f.deadProxyFailed)/if (false)/' 'if (false)' BrowserPlanTest
mut browser-leak-webrtc-unchecked "$BP" 's/if (!f.webRtcChecked)/if (false)/' 'if (false)' BrowserPlanTest
mut browser-leak-webrtc-baseline "$BP" 's/if (!f.baselineIp.isNullOrBlank() && cand.contains(f.baselineIp.trim()))/if (false)/' 'if (false)' BrowserPlanTest
mut browser-leak-webrtc-host "$BP" 's/if (cand.contains(" typ host") && !cand.contains(".local"))/if (false)/' 'if (false)' BrowserPlanTest
mut browser-timezone-invented "$BP" 's/else -> null/else -> "Asia\/Tehran"/' 'Asia/Tehran' BrowserPlanTest
mut browser-direct-lockable "$BP" 's/"direct", "hybrid" ->/"direct" -> null; "hybrid" ->/' '"direct" -> null' BrowserPlanTest
mut browser-uniform-fingerprint "$BP" 's/Rng(hash("rah-browser-fp-v1:".*/Rng(hash("rah-browser-fp-v1:"))/' 'Rng(hash("rah-browser-fp-v1:"))' BrowserPlanTest
mut browser-identity-shared "$BP" 's|"browsers/" + it.id|"browsers/shared"|' '"browsers/shared"' BrowserPlanTest
mut browser-checksum-ignored "$BP" 's/!= f\[7\])/== f[7] \&\& false)/' '== f[7] && false' BrowserPlanTest
mut browser-method-down-opens "$BP" 's/if (!f.methodUp) return BrowserVerdict(BrowserAction.StayClosed/if (false) return BrowserVerdict(BrowserAction.StayClosed/' 'if (false) return BrowserVerdict(BrowserAction.StayClosed, "روش این مرورگر هنوز' BrowserPlanTest
mut browser-local-dns-opens "$BP" 's/if (!f.remoteDns) return BrowserVerdict(BrowserAction.StayClosed/if (false) return BrowserVerdict(BrowserAction.StayClosed/' 'if (false) return BrowserVerdict(BrowserAction.StayClosed, "DNS' BrowserPlanTest
mut browser-iran-exit-opens "$BP" 's/if (cc == "IR") return/if (false) return/' 'if (false) return "خروجی ایران' BrowserPlanTest
mut browser-baseline-exit-opens "$BP" 's/if (!f.baselineIp.isNullOrBlank() && f.exitIp.trim() == f.baselineIp.trim())/if (false)/' 'if (false)' BrowserPlanTest
mut browser-locked-country-ignored "$BP" 's/if (p.country.length == 2 && cc != p.country)/if (false)/' 'if (false)' BrowserPlanTest
mut browser-account-gate-dropped "$BP" 's/if (m.needsAccount && !f.methodConfigured)/if (false)/' 'if (false)' BrowserPlanTest
mut browser-drop-keeps-open "$BP" 's/if (!f.methodUp || !f.proxyListening)/if (false)/' 'if (false)' BrowserPlanTest
mut browser-before-verify "$BP" 's/if (judgeOpen(p, f).allowed) steps.add("create-browser")/steps.add("create-browser")/' 'steps.add("create-browser")' BrowserPlanTest
mut browser-private-host-allowed "$BP" 's/if (privateHost(uri.host))/if (false)/' 'if (false)' BrowserPlanTest
mut browser-smartai-not-lockable "$BP" 's/BrowserMethod("smartai", "کانفیگ رایگان هوشمند", false), \/\/ خروجی تمیز برای AI؛ حساب نمی‌خواهد//' 'BrowserMethod("free", "سرور رایگان (کانفیگ)", false),' BrowserPlanTest
mut browser-smartai-country-not-lockable "$BP" 's/"proton", "free", "smartai"/"proton", "free"/' '"proton", "free")' BrowserPlanTest
# Veilora: official-site capture + subscription parse/pick/quota (VeiloraPlanTest) and Plan wiring
V=android/app/src/main/java/com/rahvpn/app/VeiloraPlan.kt
mut veilora-link-lookalike-host "$V" 's/val host = u.host?.lowercase(Locale.ROOT) ?: return false/val host = SUB_HOST/' 'val host = SUB_HOST' VeiloraPlanTest
mut veilora-link-http-ok "$V" 's/if (!u.scheme.equals("https", true)) return false/if (false) return false/' 'if (false) return false' VeiloraPlanTest
mut veilora-node-tcp-reality-ok "$V" 's/(type == "xhttp" || type == "splithttp") && sec == "reality"/sec == "reality"/' 'if (sec == "reality") return true' VeiloraPlanTest
mut veilora-cdn-undetected "$V" 's/fun isCdn(name: String?, host: String?, sni: String?): Boolean {/fun isCdn(name: String?, host: String?, sni: String?): Boolean { if (true) return false/' 'if (true) return false' VeiloraPlanTest
mut veilora-cdn-auto-direct-first "$V" 's/else -> if (cdn) 0 else 1/else -> if (cdn) 1 else 0/' 'else -> if (cdn) 1 else 0' VeiloraPlanTest
mut veilora-latency-ignored "$V" 's/.thenBy { it.latencyMs ?: Int.MAX_VALUE }/.thenBy { 0 }/' 'thenBy { 0 }' VeiloraPlanTest
mut veilora-quota-download-only "$V" 's/max(0L, up ?: 0L) + max(0L, down ?: 0L)/max(0L, down ?: 0L)/' 'Quota(max(0L, down' VeiloraPlanTest
mut veilora-quota-never-exhausted "$V" 's/val exhausted: Boolean get() = total > 0 && used >= total/val exhausted: Boolean get() = false/' 'get() = false' VeiloraPlanTest
mut veilora-deadlink-is-transport "$V" 's/401, 403, 404 -> Err.VeiloraNoLink/401, 403, 404 -> Err.VeiloraTransport/' '404 -> Err.VeiloraTransport' VeiloraPlanTest
mut veilora-dead-ignored "$V" 's/compareBy<Server> { if (dead?.invoke(it.key) == true) 1 else 0 }/compareBy<Server> { 0 }/' 'compareBy<Server> { 0 }' VeiloraPlanTest
mut veilora-flag-country-ignored "$V" 's/flagCountry(name)?.let { return it }/\/\/ flag ignored/' 'flag ignored' VeiloraPlanTest
mut auto-veilora-unconfigured "$P" 's/if (VeiloraFeature.ENABLED && Mode.Veilora in configured) l.add(veiloraSpec().copy(delay = 8))/if (true) l.add(veiloraSpec().copy(delay = 8))/' 'if (true) l.add(veiloraSpec().copy(delay = 8))' PlanTest
mut veilora-feature-enabled "$P" 's/const val ENABLED = false/const val ENABLED = true/' 'const val ENABLED = true' PlanTest
mut veilora-port-collides-proton "$P" 's/const val VEILORA_PORT = 10893/const val VEILORA_PORT = 10892/' 'const val VEILORA_PORT = 10892' PlanTest
# debug5a: Direct pure selection persists, Direct-race foreign preference, pure -cf-cache, free/ghost exits
mut direct-branch-direct-dropped "$P" 's/Opt("direct", "مستقیم (بدون سرور)"/Opt("pure", "مستقیم (بدون سرور)"/' 'Opt("pure", "مستقیم' PlanTest
mut direct-branch-free-dropped "$P" 's/Opt("free", "از راه کانفیگ رایگان/Opt("free2", "از راه کانفیگ رایگان/' 'Opt("free2", "از راه کانفیگ رایگان' PlanTest
mut prefers-foreign-direct-race-off "$P" 's/m == Mode.Direct && (directBranch.isNullOrEmpty()/m == Mode.Direct \&\& false \&\& (directBranch.isNullOrEmpty()/' 'false && (directBranch.isNullOrEmpty()' PlanTest
mut prefers-foreign-explicit-waits "$P" 's/directBranch == "race")/directBranch != "bogus")/' 'directBranch != "bogus")' PlanTest
mut cf-netkey-no-sanitize "$P" "s/filter { it.isLetterOrDigit() || it == '-' }/filter { true }/" 'filter { true }' PlanTest
mut cf-netkey-no-default "$P" 's/.ifEmpty { "default" }//' 'take(64)' PlanTest
EN=android/app/src/main/java/com/rahvpn/app/Engines.kt
mut cf-cache-all-branches "$EN" 's/if (spec.pure) listOf("-cf-cache"/if (true) listOf("-cf-cache"/' 'if (true) listOf("-cf-cache"' PlanTest
mut race-foreign-pref-ignored "$EN" 's/!Plan.prefersForeign(mode, opts.directBranch, opts.autoStyle)/mode != Mode.Auto/' 'mode != Mode.Auto) winner = c' PlanTest
mut direct-free-branch-dropped "$P" 's/if (sel == "free") r("free", 10858, 10878)/if (false) r("free", 10858, 10878)/' 'if (false) r("free"' PlanTest
mut direct-ghost-helper-port-wrong "$P" 's/r("ghost", 10859, 10897)/r("ghost", 10859, 10896)/' 'r("ghost", 10859, 10896)' PlanTest
mut direct-free-counted-nat64 "$P" 's/!pure && !freeBranch && !ghostBranch/!pure/' '!pure || kind' PlanTest
mut free-dialvia-dropped "$FC" 's/via(outboundOf(l, "f-$i"), dialVia)/outboundOf(l, "f-$i")/' 'mapIndexed { i, l -> outboundOf(l, "f-$i") }' FreeConfigPlanTest
mut ghost-fixed-uplink-ignored "$EN" 's/val fixedUplink = spec.helperPort/val fixedUplink = 0/' 'val fixedUplink = 0' PlanTest
mut free-helper-gets-nat64 "$EN" 's/!spec.pure && !spec.freeBranch/!spec.pure/' 'v6 && !spec.pure) listOf("-nat64"' PlanTest
# Debug 5b: corrupt stores + browser overall deadline (engine + leak gate share 240s)
mut browser-open-stage-fresh-budget "$BP" 's/val left = OPEN_DEADLINE_SEC \* 1000L - maxOf(0L, elapsedMs)/val left = OPEN_DEADLINE_SEC * 1000L/' 'val left = OPEN_DEADLINE_SEC * 1000L' BrowserPlanTest
mut browser-store-write-not-blocked "$BP" 's/fun storeWriteBlocked(problems: Collection<String>?): Boolean = !problems.isNullOrEmpty()/fun storeWriteBlocked(problems: Collection<String>?): Boolean = false/' 'storeWriteBlocked(problems: Collection<String>?): Boolean = false' BrowserPlanTest
BS=android/app/src/main/java/com/rahvpn/app/BrowserStore.kt
mut browser-store-create-rewrites-corrupt "$BS" 's/if (BrowserPlan.storeWriteBlocked(problems)) \/\/ debug 5b: corrupt store is not absent/if (false) \/\/ debug 5b: corrupt store is not absent/' 'if (false) // debug 5b: corrupt store is not absent' BrowserPlanTest
BW=android/app/src/main/java/com/rahvpn/app/BrowserWindowActivity.kt
mut browser-leak-fresh-budget "$BW" 's/done.await(capMs(60_000).coerceAtLeast(1), TimeUnit.MILLISECONDS) \/\/ debug 5b: capped by overall deadline/done.await(60, TimeUnit.SECONDS) \/\/ debug 5b: capped by overall deadline/' 'done.await(60, TimeUnit.SECONDS) // debug 5b' BrowserPlanTest
# debug5c: final stage inside the absolute budget (no fresh stage budget after API/pick)
mut final-stage-restarts "$P" 's/minOf(capSec, maxOf(floorSec, deadlineSec - maxOf(0, elapsedSec)))/capSec/' '        capSec' PlanTest
mut final-stage-no-floor "$P" 's/maxOf(floorSec, deadlineSec - maxOf(0, elapsedSec))/deadlineSec - maxOf(0, elapsedSec)/' 'minOf(capSec, deadlineSec - maxOf(0, elapsedSec))' PlanTest
# field1 stability: escalation ladder, watchdog TUN proof, keepalive floor, global free sources, full Fenix list
mut esc-restart-forever "$P" 's/if (failures <= 0 && !credsExpired) Stage.RestartOnce else Stage.FreshRace/Stage.RestartOnce/' 'Stage.RestartOnce' PlanTest
mut esc-backoff-flat "$P" 's/longArrayOf(2000, 4000, 8000, 15000, 30000, 60000)/longArrayOf(2000, 2000, 2000, 2000, 2000, 2000)/' 'longArrayOf(2000, 2000' PlanTest
mut watchdog-socks-only "$P" 's/socksOk && splitAlive && proofFails < 2/socksOk/' 'fun watchdogDataOk(socksOk: Boolean, splitAlive: Boolean, proofFails: Int): Boolean =' PlanTest
mut watchdog-flap-window-off "$P" 's/const val WINDOW_FAILS = 9/const val WINDOW_FAILS = 99/' 'WINDOW_FAILS = 99' PlanTest
mut watchdog-probe-timeout-fixed "$P" 's/minOf(15000, maxOf(4000, 5 \* rttMs + 1000))/4000/' 'else 4000' PlanTest
mut watchdog-reconnect-quick-same-endpoint android/app/src/main/java/com/rahvpn/app/RahVpnService.kt 's/Candidate.freshScan = true   \/\/ axis4/Candidate.freshScan = false   \/\/ axis4/' 'Candidate.freshScan = false   // axis4' PlanTest
mut splitproxy-alive-socket-only android/app/src/main/java/com/rahvpn/app/Split.kt 's/acceptThread?.isAlive == true/true/' 'alive: Boolean get() = !closed && !server.isClosed && true' SplitTest
mut wg-keepalive-zero-kept "$W" 's/fun keepAlive(sec: Int?): Int = StabilityPlan.engineFixedSeconds(true, StabilityPlan.JITTER_MIN_SEC, StabilityPlan.JITTER_MAX_SEC)/fun keepAlive(sec: Int?): Int = sec ?: DEFAULT_KEEPALIVE/' 'fun keepAlive(sec: Int?): Int = sec' WgConfigPlanTest
STAB=android/app/src/main/java/com/rahvpn/app/StabilityPlan.kt
mut stability-jitter-fixed-10 "$STAB" 's/return f + r \* (t - f)/return 10.0/' 'return 10.0' PlanTest
mut stability-default-scan-turbo "$STAB" 's/const val DEFAULT_SCAN = "thorough"/const val DEFAULT_SCAN = "turbo"/' 'DEFAULT_SCAN = "turbo"' PlanTest
mut free-global-ratio-1-1 "$FC" 's/repeat(3) { if (out.size < cap) any = take(a, false) || any }/repeat(1) { if (out.size < cap) any = take(a, false) || any }/' 'repeat(1)' FreeConfigPlanTest
mut free-global-tgparse-wrong "$FC" 's|Surfboardv2ray/TGParse/main/splitted/mixed|Surfboardv2ray/TGParse/main/splitted/vless|' 'splitted/vless' FreeConfigPlanTest
mut free-list-cap-huge "$FC" 's/const val MAX_LIST_BYTES = 3_000_000/const val MAX_LIST_BYTES = 300_000_000/' 'MAX_LIST_BYTES = 300_000_000' FreeConfigPlanTest
PU=android/app/src/main/java/com/rahvpn/app/PortalUi.kt
mut fenix-list-truncated "$PU" 's/val base = knownCodes/val base = emptyList()/' 'val base = emptyList()' ModeUiPlanTest
mut_summary
PP=android/app/src/main/java/com/rahvpn/app/ProtonPlan.kt
mut proton-expandhash-counter "$PP" 's/sha.update(i.toByte())/sha.update((i + 1).toByte())/' 'sha.update((i + 1).toByte())' ProtonPlanTest
mut proton-tier-filter-off "$PP" 's/it.tier <= accountTier/it.tier <= 99/' 'it.tier <= 99' ProtonPlanTest
mut proton-cert-session "$PP" 's/"Mode":"persistent"/"Mode":"session"/' '"Mode":"session"' ProtonPlanTest
mut proton-wg-clamp-off "$PP" 's/k\[0\] = (k\[0\].toInt() and 248)/k[0] = (k[0].toInt() and 255)/' 'and 255' ProtonPlanTest
mut winds-plan-free-to-paid "$OS" 's/"free" -> WindsPlan.Free/"free" -> WindsPlan.Paid/' '"free" -> WindsPlan.Paid' OfficialSitePlanTest
VG=android/app/src/main/java/com/rahvpn/app/VpnGatePlan.kt
mut vpngate-ir-allowed "$VG" 's/country == "IR"/country == "XX"/' 'country == "XX"' VpnGatePlanTest
echo "port mutants done, $bad problems"
[ "$bad" -eq 0 ]
