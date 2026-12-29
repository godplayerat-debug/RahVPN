#!/usr/bin/env bash
# 0.11.2a in-app update: XrayPlanTest must fail with each feature of XrayEngine.kt removed (android/ci/xraymutants.txt).
# Usage (repo root, gradle on PATH): bash android/ci/xraymutants.sh    Optional: RUN='cmd' runs the test instead of gradle (exit 0 = pass).
set -u
. android/ci/mutsel.sh; mut_init xray 'android/app/src/test/java/com/rahvpn/app/XrayPlanTest.kt' 'android/ci/xraymutants*'   # CI: changed-files / shard selection (unset = all)
F=android/app/src/main/java/com/rahvpn/app/XrayEngine.kt
cp "$F" /tmp/XrayEngine.kt.bak
RUN=${RUN:-"gradle -p android --no-daemon -q testReleaseUnitTest --tests com.rahvpn.app.XrayPlanTest"}
bad=0; n=0
while IFS= read -r line; do
  [[ -z "$line" || "$line" == \#* ]] && continue
  mut_want "$F" || continue
  name="${line%%|||*}"; rest="${line#*|||}"; n=$((n+1))
  if ! python3 - "$F" "$rest" <<'PY'
import sys
f, rest = sys.argv[1], sys.argv[2]
pat, rep = rest.split("|||", 1)
s = open("/tmp/XrayEngine.kt.bak", encoding="utf-8").read()
if pat not in s: sys.exit(3)
open(f, "w", encoding="utf-8").write(s.replace(pat, rep, 1))
PY
  then echo "MUTANT $name: pattern not found"; bad=$((bad+1)); continue; fi
  if bash -c "$RUN" > /tmp/xraymut.log 2>&1; then echo "MUTANT $name SURVIVED"; bad=$((bad+1))
  elif grep -q "e: file\|Compilation error\|error: " /tmp/xraymut.log; then echo "MUTANT $name BROKEN (does not compile)"; grep -m1 "e: \|error: " /tmp/xraymut.log; bad=$((bad+1))
  else echo "mutant $name killed"; fi
done < android/ci/xraymutants.txt
mut_summary
cp /tmp/XrayEngine.kt.bak "$F"
echo "$n mutants, $bad problems"
[ "$bad" -eq 0 ]
