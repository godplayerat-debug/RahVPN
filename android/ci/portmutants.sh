#!/usr/bin/env bash
# 0.13.0 Android port (Tor/Fenix/Ghost/Windscribe/Proton/free config): the pure-logic
# plan tests must fail if key ported decisions regress.
# Usage (repo root, gradle on PATH): bash android/ci/portmutants.sh
set -u
bad=0
mut() { # $1=name $2=file $3=sed-expr $4=grep-pattern-that-must-appear $5=test-class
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
W=android/app/src/main/java/com/rahvpn/app/WgConfigPlan.kt
mut wg-redact-keeps-key "$W" 's/(?:PrivateKey|PresharedKey|Password|Token|Secret)/(?:PresharedKey|Password|Token|Secret)/' '(?:PresharedKey|Password|Token|Secret)' WgConfigPlanTest
# Engines wiring (Plan specs for the ported modes): Auto must race only configured
# Fenix/Ghost/Free, ported exits are foreign, ports must not collide.
mut auto-fenix-unconfigured "$P" 's/if (Mode.Fenix in configured) l.add(fenixSpec())/if (true) l.add(fenixSpec())/' 'if (true) l.add(fenixSpec())' PlanTest
mut auto-ghost-unconfigured "$P" 's/if (Mode.Ghost in configured) l.add(ghostSpec())/if (true) l.add(ghostSpec())/' 'if (true) l.add(ghostSpec())' PlanTest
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
mut masque-h3-delay-back "$P" 's/"masque-h3", "--masque", 10818)/"masque-h3", "--masque", 10818, 5)/' '"masque-h3", "--masque", 10818, 5)' PlanTest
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
echo "port mutants done, $bad problems"
[ "$bad" -eq 0 ]
