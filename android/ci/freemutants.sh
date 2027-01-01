#!/usr/bin/env bash
# FreeConfig hub settings (free.list/protocol/format/mirror) + SmartAi clean-IP method:
# FreeConfigPlanTest/SmartAiPlanTest/PlanTest must fail with each decision removed.
# Usage: bash android/ci/freemutants.sh  (from repo root, gradle on PATH)
set -u
. android/ci/mutsel.sh; mut_init free 'android/app/src/test/java/com/rahvpn/app/FreeConfigPlanTest.kt' 'android/app/src/test/java/com/rahvpn/app/SmartAiPlanTest.kt' 'android/app/src/test/java/com/rahvpn/app/PlanTest.kt' 'android/ci/freemutants.sh'   # CI: changed-files / shard selection (unset = all)
D=android/app/src/main/java/com/rahvpn/app
for f in FreeConfigPlan SmartAiPlan Plan; do cp "$D/$f.kt" "/tmp/$f.kt.freemut.bak"; done
bad=0; n=0
while IFS= read -r line; do
  [[ -z "$line" || "$line" == \#* ]] && continue
  name="${line%%|||*}"; rest="${line#*|||}"
  file="${rest%%|||*}"; rest="${rest#*|||}"
  pat="${rest%%|||*}"; rest="${rest#*|||}"
  rep="${rest%%|||*}"; test="${rest#*|||}"
  mut_want "$D/$file.kt" || continue
  n=$((n+1))
  if ! python3 - "$D/$file.kt" "/tmp/$file.kt.freemut.bak" "$pat" "$rep" <<'PY'
import sys
f, bak, pat, rep = sys.argv[1:5]
s = open(bak, encoding="utf-8").read()
if s.count(pat) != 1: sys.exit(3)
open(f, "w", encoding="utf-8").write(s.replace(pat, rep, 1))
PY
  then echo "MUTANT $name: pattern not found (or not unique)"; bad=$((bad+1)); cp "/tmp/$file.kt.freemut.bak" "$D/$file.kt"; continue; fi
  if gradle -p android --no-daemon -q testReleaseUnitTest --tests "com.rahvpn.app.$test" > /tmp/freemut.log 2>&1; then
    echo "MUTANT $name SURVIVED"; bad=$((bad+1))
  elif grep -q "e: file\|Compilation error" /tmp/freemut.log; then echo "MUTANT $name BROKEN (does not compile)"; grep -m1 "e: file" /tmp/freemut.log; bad=$((bad+1))
  else echo "mutant $name killed: $(grep -m1 -o "$test > [a-zA-Z]* FAILED" /tmp/freemut.log)"; fi
  cp "/tmp/$file.kt.freemut.bak" "$D/$file.kt"
done <<'LIST'
hub-default-list-verified|||FreeConfigPlan|||?: "country"|||?: "verified"|||FreeConfigPlanTest
hub-base64-path-plain|||FreeConfigPlan|||"configs_base64.txt" else "configs.txt"|||"configs.txt" else "configs.txt"|||FreeConfigPlanTest
hub-top100-base64-invented|||FreeConfigPlan|||"top100" -> "top100.txt"|||"top100" -> "top100_base64.txt"|||FreeConfigPlanTest
hub-protocol-file-dropped|||FreeConfigPlan|||protocolPath(s.protocol, s.format)?.let {|||protocolPath("all", s.format)?.let {|||FreeConfigPlanTest
hub-mirror-raw-ignored|||FreeConfigPlan|||"raw" -> raw; "jsdelivr" -> cdn|||"raw" -> raw + cdn; "jsdelivr" -> cdn|||FreeConfigPlanTest
hub-hysteria2-supported|||FreeConfigPlan|||listOf("all", "vless", "vmess", "trojan", "shadowsocks")|||listOf("all", "vless", "vmess", "trojan", "shadowsocks", "hysteria2", "socks")|||FreeConfigPlanTest
hub-filter-ignored|||FreeConfigPlan|||else -> links.filter { it.proto == p }|||else -> links|||FreeConfigPlanTest
hub-iran-exit-foreign|||FreeConfigPlan|||if (s.list == "iran") return l == "IR"|||if (s.list == "iran") return l != "IR"|||FreeConfigPlanTest
hub-weighted-equal|||FreeConfigPlan|||var take = maxOf(1, weights.getOrElse(s) { 1 })|||var take = 1|||FreeConfigPlanTest
smartai-meta-weight-low|||SmartAiPlan|||"meta" to 4, "google" to 3|||"meta" to 1, "google" to 3|||SmartAiPlanTest
smartai-google-bonus-low|||SmartAiPlan|||"google" to 2000.0|||"google" to 100.0|||SmartAiPlanTest
smartai-captcha-ok|||SmartAiPlan|||if (CAPTCHA.any { it in t }) return Verdict.Captcha|||if (CAPTCHA.any { it in t }) return Verdict.Ok|||SmartAiPlanTest
smartai-geo-unknown|||SmartAiPlan|||if (status == 451 || GEO.any { it in t }) return Verdict.Geo|||if (status == 451 || GEO.any { it in t }) return Verdict.Unknown|||SmartAiPlanTest
smartai-muse-ok-not-enough|||SmartAiPlan|||if (byService["muse"] == Verdict.Ok || ok >= 2) return Verdict.Ok|||if (ok >= 2) return Verdict.Ok|||SmartAiPlanTest
smartai-no-rotate-captcha|||SmartAiPlan|||v == Verdict.Captcha || v == Verdict.Blocked || v == Verdict.Geo|||v == Verdict.Blocked || v == Verdict.Geo|||SmartAiPlanTest
smartai-mode-index-shifted|||Plan|||FreeConfig, Veilora, SmartAi }|||FreeConfig, SmartAi, Veilora }|||PlanTest
smartai-not-in-auto|||Plan|||l.add(smartAiSpec().copy(delay = if (prio == SmartAiPlan.PRIORITY_AI) 0 else 16))|||l.add(smartAiSpec().copy(delay = 16)).also { l.removeAt(l.size - 1) }|||PlanTest
smartai-priority-ignored|||Plan|||l.add(smartAiSpec().copy(delay = if (prio == SmartAiPlan.PRIORITY_AI) 0 else 16))|||l.add(smartAiSpec().copy(delay = 16))|||PlanTest
smartai-priority-default-none|||SmartAiPlan|||PRIORITY_FREE -> PRIORITY_FREE; PRIORITY_NONE -> PRIORITY_NONE; else -> PRIORITY_AI|||PRIORITY_FREE -> PRIORITY_FREE; PRIORITY_NONE -> PRIORITY_NONE; else -> PRIORITY_NONE|||SmartAiPlanTest
smartai-priority-none-keeps-bonus|||SmartAiPlan|||if (normalizePriority(priority) == PRIORITY_NONE) 0.0 else BONUS[source] ?: 0.0|||BONUS[source] ?: 0.0|||SmartAiPlanTest
smartai-score-bonus-added|||SmartAiPlan|||base - bonusOf(source, priority) + verdictDelta(verdict)|||base + bonusOf(source, priority) + verdictDelta(verdict)|||SmartAiPlanTest
auto-best-still-prefers-foreign|||Plan|||(m == Mode.Auto && !trulyBest(autoStyle))|||(m == Mode.Auto)|||PlanTest
smartai-saved-index-invalid|||Plan|||if (i in Mode.values().indices && effectiveMode(Mode.values()[i]) == Mode.values()[i]) i else 0|||if (i in 0 until Mode.SmartAi.ordinal && effectiveMode(Mode.values()[i]) == Mode.values()[i]) i else 0|||PlanTest
LIST
mut_summary
for f in FreeConfigPlan SmartAiPlan Plan; do cp "/tmp/$f.kt.freemut.bak" "$D/$f.kt"; done
echo "$n mutants, $bad problems"
[ "$bad" -eq 0 ]
