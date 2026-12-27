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
mut ghost-direct-via-uplink "$G" 's/if (isDirect(pref)) 0 else uplinkPort/uplinkPort/' 'Int = uplinkPort' GhostPlanTest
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
echo "port mutants done, $bad problems"
[ "$bad" -eq 0 ]
