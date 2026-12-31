#!/usr/bin/env bash
# 0.13.0 Android «پورتال» UI (owner option 4): PortalPlanTest must fail if the ring
# spin period, counter-rotation, reduced-motion freeze, ring radii, chosen-chip
# size or stage clamp regress. ModeUiPlanTest must fail if the new-mode settings
# sections (Tor/Fenix/Ghost/Windscribe/Proton/Free), bridge warning, sign-in form
# validation, config-paste check, import cap or country options regress.
# Usage (repo root, gradle on PATH): bash android/ci/uimutants.sh
set -u
. android/ci/mutsel.sh; mut_init ui 'android/app/src/test/java/com/rahvpn/app/*Ui*Test.kt' 'android/app/src/test/java/com/rahvpn/app/PortalPlanTest.kt' 'android/ci/uimutants.sh'   # CI: changed-files / shard selection (unset = all)
F=android/app/src/main/java/com/rahvpn/app/PortalUi.kt
cp "$F" /tmp/PortalUi.kt.bak
bad=0
mut() { # $1=name $2=sed-expr $3=grep-pattern-that-must-appear $4=test-class (default PortalPlanTest)
  mut_want "$F" || return 0
  cp /tmp/PortalUi.kt.bak "$F"; sed -i "$2" "$F"
  if ! grep -qF "$3" "$F"; then echo "MUTANT $1: pattern not found"; bad=$((bad+1)); return; fi
  if gradle -p android --no-daemon -q testReleaseUnitTest --tests "com.rahvpn.app.${4:-PortalPlanTest}" > /tmp/uimut.log 2>&1; then
    echo "MUTANT $1 SURVIVED"; bad=$((bad+1)); else echo "mutant $1 killed"; fi
}
mut spin-period-3s    's/const val SPIN_MS = 30_000L/const val SPIN_MS = 3_000L/'              'SPIN_MS = 3_000L'
mut reduced-ignored   's/if (reducedMotion) return base/if (false) return base/'               'if (false) return base'
mut rings-same-dir    's/if (ring % 2 == 0) 1.0 else -1.0/if (ring % 2 == 0) 1.0 else 1.0/'    'else 1.0'
mut ring-radius-flat  's/1 -> 0.84;/1 -> 1.0;/'                                                '1 -> 1.0;'
mut chosen-same-size  's/if (chosen) 30 else 26/if (chosen) 26 else 26/'                       'if (chosen) 26 else 26'
mut stage-unclamped   's/coerceIn(280, 360)/coerceIn(280, 9999)/'                              'coerceIn(280, 9999)'
mut portal-unclamped  's/coerceIn(250, 335)/coerceIn(250, 9999)/'                              'coerceIn(250, 9999)'
# ModeUiPlan (new-mode settings sections)
M=ModeUiPlanTest
mut tor-section-none   's/Mode.Tor -> Section.Tor/Mode.Tor -> Section.None/'                   'Mode.Tor -> Section.None' $M
mut bridge-warn-off    's/needsManualBridges(transport) \&\& n == 0/false \&\& n == 0/'        'false && n == 0' $M
mut otp-any-length     's/s.length in 6..8/s.length in 1..99/'                                  's.length in 1..99' $M
mut fenix-code-short   's/s.length >= 8/s.length >= 2/'                                        's.length >= 2' $M
mut import-cap-huge    's/MAX_IMPORT_BYTES = 256 \* 1024/MAX_IMPORT_BYTES = 256 * 1024 * 1024/' 'MAX_IMPORT_BYTES = 256 * 1024 * 1024' $M
mut config-peer-skip   's/|| !s.contains("\[peer\]")//'                                        'contains("[interface]") )' $M
mut summary-dupes      's/}.distinct().sorted()/}.sorted()/'                                    '}.sorted()' $M
mut fenix-saved-lost   's/(base + listOfNotNull(cur.takeIf { it.length == 2 }))/(base)/' '(base).distinct()' $M
mut quota-blank-shown  's/if (quota.isNullOrBlank()) "حجم باقی‌مانده هنوز خوانده نشده"/if (false) "حجم باقی‌مانده هنوز خوانده نشده"/' 'if (false) "حجم باقی‌مانده هنوز خوانده نشده"' $M
mut gate-fenix-open    's/Mode.Fenix -> if (fenixSignedIn) null/Mode.Fenix -> if (true) null/' 'Mode.Fenix -> if (true) null' $M
mut gate-wg-open       's/Mode.Proton -> if (wgCount > 0) null/Mode.Proton -> if (true) null/' 'Mode.Proton -> if (true) null' $M
mut gate-ghost-open    's/Mode.Ghost -> if (ghostSignedIn) null/Mode.Ghost -> if (true) null/' 'Mode.Ghost -> if (true) null' $M
mut chip-tap-connected-blocked 's/else -> ChipTap.Switch/else -> ChipTap.Already/' 'else -> ChipTap.Already' $M
mut ghost-country-dirty     's/known.mapNotNull { WgConfigPlan.countryCode(it) }.distinct()/known.distinct()/' 'val knownCodes = known.distinct()' $M
mut settings-connected-locked 's/!destructive || confirmed/!connected \&\& (!destructive || confirmed)/' '!connected && (!destructive' $M
mut tap-gap-zero      's/TAP_GAP_MS = 800L/TAP_GAP_MS = 0L/' 'TAP_GAP_MS = 0L' $M
mut gate-veilora-open    's/Mode.Veilora -> if (VeiloraFeature.ENABLED && veiloraHasLink) null/Mode.Veilora -> if (true) null/' 'Mode.Veilora -> if (true) null' $M
mut veilora-section-shown 's/Mode.Veilora -> if (VeiloraFeature.ENABLED) Section.Veilora else Section.None/Mode.Veilora -> Section.Veilora/' 'Mode.Veilora -> Section.Veilora' $M
mut_summary
cp /tmp/PortalUi.kt.bak "$F"
echo "25 mutants, $bad problems"
[ "$bad" -eq 0 ]
