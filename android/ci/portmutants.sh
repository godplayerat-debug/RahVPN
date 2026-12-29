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
mut ported-modes-dropped "$P" 's/Mode.Tor, Mode.Fenix, Mode.Ghost, Mode.Windscribe, Mode.Proton, Mode.FreeConfig/Mode.Tor/' 'val PORTED = setOf(Mode.Tor)' PlanTest
mut ported-modes-reordered "$P" 's/Hybrid, Tor, Fenix,/Hybrid, Fenix, Tor,/' 'Hybrid, Fenix, Tor,' PlanTest
mut tor-deadline-90 "$P" 's/Mode.Outline, Mode.Direct, Mode.Tor -> 180/Mode.Outline, Mode.Direct -> 180/' 'Mode.Outline, Mode.Direct -> 180' PlanTest
# 0.13.0 owner (2026-12-29): TUN data check = overlapping probes, first success wins (not one 8 s probe at a time)
mut tuncheck-serial "$P" 's/const val PROBE_WAVE_MS = 1000L/const val PROBE_WAVE_MS = 100000L/' 'PROBE_WAVE_MS = 100000L' PlanTest
mut tuncheck-one-in-flight "$P" 's/const val PROBE_MAX_IN_FLIGHT = 4/const val PROBE_MAX_IN_FLIGHT = 1/' 'PROBE_MAX_IN_FLIGHT = 1' PlanTest
T=android/app/src/main/java/com/rahvpn/app/TorPlan.kt
mut tor-port-wrong "$T" 's/const val PORT = 10880/const val PORT = 10881/' 'const val PORT = 10881' TorPlanTest
mut tor-exit-ir-allowed "$T" 's/ExcludeExitNodes {ir}/ExcludeExitNodes {de}/' 'ExcludeExitNodes {de}' TorPlanTest
F=android/app/src/main/java/com/rahvpn/app/FenixPlan.kt
mut fenix-doh-not-local "$F" 's|https+local://1.1.1.1|https://1.1.1.1|' 'https://1.1.1.1/dns-query' FenixPlanTest
mut fenix-quota-due-never "$F" 's/now - quotaAt >= 60/now - quotaAt >= 60000/' '>= 60000' FenixPlanTest
G=android/app/src/main/java/com/rahvpn/app/GhostPlan.kt
mut ghost-direct-via-uplink "$G" 's/fun tunnelUplinkFor(pref: String?, uplinkPort: Int): Int = if (isDirect(pref)) 0 else uplinkPort/fun tunnelUplinkFor(pref: String?, uplinkPort: Int): Int = uplinkPort/' 'tunnelUplinkFor(pref: String?, uplinkPort: Int): Int = uplinkPort' GhostPlanTest
mut ghost-api-direct "$G" 's/fun apiUplinkFor(pref: String?, uplinkPort: Int): Int = uplinkPort/fun apiUplinkFor(pref: String?, uplinkPort: Int): Int = if (isDirect(pref)) 0 else uplinkPort/' 'apiUplinkFor(pref: String?, uplinkPort: Int): Int = if (isDirect(pref)) 0' GhostPlanTest
mut ghost-cache-ignored "$G" 's/if (fresh.isNotEmpty()) fresh else parseServers(cachedJson)/fresh/' 'List<Server> = fresh' GhostPlanTest
mut ghost-apidown-text-wrong "$G" 's/direct -> "API/direct \&\& hasUplink -> "API/' 'direct && hasUplink -> "API ‏Ghostunnel مستقیم' GhostPlanTest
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
mut ported-not-foreign "$P" 's/Kind.Tor, Kind.Fenix, Kind.Ghost, Kind.Wg -> true/Kind.Tor, Kind.Fenix, Kind.Ghost, Kind.Wg -> false/' 'Kind.Wg -> false' PlanTest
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
mut auto-free-no-delay "$P" 's/"free").copy(delay = 12)/"free").copy(delay = 0)/' '"free").copy(delay = 0)' PlanTest
mut auto-psiphon-chain-no-delay "$P" 's/"warp-psiphon", "--masque --h2 --psiphon$pr", 10816, 8)/"warp-psiphon", "--masque --h2 --psiphon$pr", 10816, 0)/' '10816, 0)' PlanTest
mut auto-outline-psiphon-no-delay "$P" 's/if (m == auto \&\& branch == "psiphon") 6 else 0/if (m == auto \&\& branch == "psiphon") 0 else 0/' 'branch == "psiphon") 0 else 0' PlanTest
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
mut free-hostport-dupes "$FC" 's/seenHostPort.add(link.host.lowercase() + ":" + link.port)/true/' 'seen.add(link.key) && true' FreeConfigPlanTest
mut free-dns-plain "$FC" 's|https://1.1.1.1/dns-query|1.1.1.1|' '1.1.1.1\",\"https://8.8.8.8' FreeConfigPlanTest
OS=android/app/src/main/java/com/rahvpn/app/OfficialSitePlan.kt
mut site-allowlist-open "$OS" 's/if (HOSTS\[site\].orEmpty().any/if (true || HOSTS[site].orEmpty().any/' 'if (true || HOSTS[site]' OfficialSitePlanTest
mut site-recaptcha-whole-google "$OS" 's|path.startsWith("/recaptcha")|true|' 'h == "www.google.com" && true' OfficialSitePlanTest
mut site-http-allowed "$OS" 's/if (!u.scheme.equals("https", true)) null/if (false) null/' 'if (false) null else u.host' OfficialSitePlanTest
mut fenix-success-no-state "$OS" 's/return "code" in params \&\& "state" in params/return "code" in params/' 'return "code" in params' OfficialSitePlanTest
mut download-any-file "$OS" 's/if (!name.endsWith(".conf")) return false/if (false) return false/' 'if (false) return false' OfficialSitePlanTest
mut link-nodata-one-fail "$P" 's/if (it >= 2) Link.NoData/if (it >= 1) Link.NoData/' 'if (it >= 1) Link.NoData' PlanTest
mut link-nodata-never "$P" 's/if (it >= 2) Link.NoData/if (it >= 99) Link.NoData/' 'if (it >= 99) Link.NoData' PlanTest
mut tun-proof-socks-ok "$P" 's/traceAccepted && (viaVpnNetwork || !netTrace)/traceAccepted \/*mut*\//' 'traceAccepted /*mut*/' PlanTest
mut tun-traffic-static-ok "$P" 's/after\[3\] > before\[3\]/after[3] >= before[3]/' 'after[3] >= before[3]' PlanTest
mut initial-nodata-never "$P" 's/if (dataOk) Link.On else Link.NoData/Link.On/' 'initialLink(dataOk: Boolean): Link = Link.On' PlanTest
mut tun-traffic-sent-ok "$P" 's/after\[3\] > before\[3\]/after.sum() > before.sum()/' 'after.sum() > before.sum()' PlanTest
mut site-google-allowed "$OS" 's/Site.Windscribe to listOf("windscribe.com")/Site.Windscribe to listOf("windscribe.com", "accounts.google.com")/' 'accounts.google.com' OfficialSitePlanTest
mut site-captcha-blocked "$OS" 's/private val CAPTCHA_HOSTS = listOf("hcaptcha.com", "challenges.cloudflare.com")/private val CAPTCHA_HOSTS = emptyList<String>()/' 'CAPTCHA_HOSTS = emptyList' OfficialSitePlanTest
mut site-social-message-generic "$OS" 's/if (socialBlocked(url)) socialBlockedMessage(site)/if (false) socialBlockedMessage(site)/' 'if (false) socialBlockedMessage' OfficialSitePlanTest
mut verify-trace-via-split-proxy "$P" 's/splitProxyPort: Int?): Int = enginePort/splitProxyPort: Int?): Int = splitProxyPort ?: enginePort/' 'Int = splitProxyPort ?: enginePort' PlanTest
SP=android/app/src/main/java/com/rahvpn/app/Split.kt
mut ir-direct-presets-dropped "$SP" 's/val IRAN_DOMAINS: List<String> = listOf("ir", "xn--mgba3a4f16a") + PRESETS.flatMap { it.second }/val IRAN_DOMAINS: List<String> = listOf("ir", "xn--mgba3a4f16a")/' 'val IRAN_DOMAINS: List<String> = listOf("ir", "xn--mgba3a4f16a")' SplitTest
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
mut_summary
echo "port mutants done, $bad problems"
[ "$bad" -eq 0 ]
