#!/usr/bin/env bash
# 0.11.6a android-debug (+0.11.9 RaceJudgeTest, +0.12.0 BpbWarpTest/WarpscoutTest/ScanGateTest/EngineRecoveryTest/ConnTimeTest/LicensesTest/RaceScansTest/FreeConfigTest, +0.12.2 BpbPanelTest, BpbProTest): DebugFixTest / PlanTest / WiringTest / RaceJudgeTest must fail with each fix removed (android/ci/dbgmutants.txt;
# line = file|||name|||pattern|||replacement, «\n» = newline). Usage (repo root, gradle on PATH): bash android/ci/dbgmutants.sh
# Optional: RUN='cmd' runs the tests instead of gradle (exit 0 = pass). 0.11.9: SHARD=k/m runs every m-th mutant from the k-th (CI matrix).
set -u
D=android/app/src/main/java/com/rahvpn/app
RUN=${RUN:-"gradle -p android -q testReleaseUnitTest --tests com.rahvpn.app.DebugFixTest --tests com.rahvpn.app.PlanTest --tests com.rahvpn.app.WiringTest --tests com.rahvpn.app.RaceJudgeTest --tests com.rahvpn.app.RouteCutTest --tests com.rahvpn.app.LatencyTest --tests com.rahvpn.app.BpbWarpTest --tests com.rahvpn.app.WarpscoutTest --tests com.rahvpn.app.ScanGateTest --tests com.rahvpn.app.EngineRecoveryTest --tests com.rahvpn.app.ConnTimeTest --tests com.rahvpn.app.LicensesTest --tests com.rahvpn.app.RaceScansTest --tests com.rahvpn.app.FreeConfigTest --tests com.rahvpn.app.BpbPanelTest --tests com.rahvpn.app.BpbProTest"}
SHARD=${SHARD:-0/1}; SK=${SHARD%/*}; SM=${SHARD#*/}
bad=0; n=0; i=0
while IFS= read -r line; do
  [[ -z "$line" || "$line" == \#* ]] && continue
  i=$((i+1)); [ $(( (i - 1) % SM )) -eq "$SK" ] || continue
  f="${line%%|||*}"; rest="${line#*|||}"; name="${rest%%|||*}"; rest="${rest#*|||}"; n=$((n+1))
  cp "$D/$f" /tmp/dbgmut.bak
  if ! python3 - "$D/$f" "$rest" <<'PY'
import sys
f, rest = sys.argv[1], sys.argv[2]
pat, rep = rest.split("|||", 1)
pat = pat.replace("\\n", "\n"); rep = rep.replace("\\n", "\n")
s = open(f, encoding="utf-8").read()
if pat not in s: sys.exit(3)
open(f, "w", encoding="utf-8").write(s.replace(pat, rep, 1))
PY
  then echo "MUTANT $name: pattern not found in $f"; bad=$((bad+1)); continue; fi
  if bash -c "$RUN" > /tmp/dbgmut.log 2>&1; then echo "MUTANT $name SURVIVED"; bad=$((bad+1))
  elif grep -q "e: file\|Compilation error\|error: " /tmp/dbgmut.log; then echo "MUTANT $name BROKEN (does not compile)"; grep -m1 "e: \|error: " /tmp/dbgmut.log; bad=$((bad+1))
  else echo "mutant $name killed"; fi
  cp /tmp/dbgmut.bak "$D/$f"
done < android/ci/dbgmutants.txt
echo "$n mutants, $bad problems"
[ "$bad" -eq 0 ]
