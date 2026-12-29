#!/usr/bin/env bash
# 0.11.2a in-app update: UpdatePlanTest must fail with each feature of UpdatePlan.kt removed (android/ci/updmutants.txt).
# Usage (repo root, gradle on PATH): bash android/ci/updmutants.sh    Optional: RUN='cmd' runs the test instead of gradle (exit 0 = pass).
set -u
. android/ci/mutsel.sh; mut_init upd 'android/app/src/test/java/com/rahvpn/app/UpdatePlanTest.kt' 'android/ci/updmutants*'   # CI: changed-files / shard selection (unset = all)
F=android/app/src/main/java/com/rahvpn/app/UpdatePlan.kt
cp "$F" /tmp/UpdatePlan.kt.bak
RUN=${RUN:-"gradle -p android --no-daemon -q testReleaseUnitTest --tests com.rahvpn.app.UpdatePlanTest"}
bad=0; n=0
while IFS= read -r line; do
  [[ -z "$line" || "$line" == \#* ]] && continue
  mut_want "$F" || continue
  name="${line%%|||*}"; rest="${line#*|||}"; n=$((n+1))
  if ! python3 - "$F" "$rest" <<'PY'
import sys
f, rest = sys.argv[1], sys.argv[2]
pat, rep = rest.split("|||", 1)
s = open("/tmp/UpdatePlan.kt.bak", encoding="utf-8").read()
if pat not in s: sys.exit(3)
open(f, "w", encoding="utf-8").write(s.replace(pat, rep, 1))
PY
  then echo "MUTANT $name: pattern not found"; bad=$((bad+1)); continue; fi
  if bash -c "$RUN" > /tmp/updmut.log 2>&1; then echo "MUTANT $name SURVIVED"; bad=$((bad+1))
  elif grep -q "e: file\|Compilation error\|error: " /tmp/updmut.log; then echo "MUTANT $name BROKEN (does not compile)"; grep -m1 "e: \|error: " /tmp/updmut.log; bad=$((bad+1))
  else echo "mutant $name killed"; fi
done < android/ci/updmutants.txt
mut_summary
cp /tmp/UpdatePlan.kt.bak "$F"
echo "$n mutants, $bad problems"
[ "$bad" -eq 0 ]
