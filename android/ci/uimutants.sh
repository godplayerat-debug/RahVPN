#!/usr/bin/env bash
# 0.13.0 Android «پورتال» UI (owner option 4): PortalPlanTest must fail if the ring
# spin period, counter-rotation, reduced-motion freeze, ring radii, chosen-chip
# size or stage clamp regress.
# Usage (repo root, gradle on PATH): bash android/ci/uimutants.sh
set -u
F=android/app/src/main/java/com/rahvpn/app/PortalUi.kt
cp "$F" /tmp/PortalUi.kt.bak
bad=0
mut() { # $1=name $2=sed-expr $3=grep-pattern-that-must-appear
  cp /tmp/PortalUi.kt.bak "$F"; sed -i "$2" "$F"
  if ! grep -qF "$3" "$F"; then echo "MUTANT $1: pattern not found"; bad=$((bad+1)); return; fi
  if gradle -p android --no-daemon -q testReleaseUnitTest --tests com.rahvpn.app.PortalPlanTest > /tmp/uimut.log 2>&1; then
    echo "MUTANT $1 SURVIVED"; bad=$((bad+1)); else echo "mutant $1 killed"; fi
}
mut spin-period-3s    's/const val SPIN_MS = 30_000L/const val SPIN_MS = 3_000L/'              'SPIN_MS = 3_000L'
mut reduced-ignored   's/if (reducedMotion) return base/if (false) return base/'               'if (false) return base'
mut rings-same-dir    's/if (ring % 2 == 0) 1.0 else -1.0/if (ring % 2 == 0) 1.0 else 1.0/'    'else 1.0'
mut ring-radius-flat  's/1 -> 0.84;/1 -> 1.0;/'                                                '1 -> 1.0;'
mut chosen-same-size  's/if (chosen) 30 else 26/if (chosen) 26 else 26/'                       'if (chosen) 26 else 26'
mut stage-unclamped   's/coerceIn(280, 360)/coerceIn(280, 9999)/'                              'coerceIn(280, 9999)'
mut portal-unclamped  's/coerceIn(250, 335)/coerceIn(250, 9999)/'                              'coerceIn(250, 9999)'
cp /tmp/PortalUi.kt.bak "$F"
echo "7 mutants, $bad problems"
[ "$bad" -eq 0 ]
