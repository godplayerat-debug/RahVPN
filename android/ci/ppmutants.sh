#!/usr/bin/env bash
# 0.11.10 (Play Protect: targetSdk 36 + edge-to-edge, v1/v2/v3 signing, specialUse subtype, no app-wide cleartext, shell visibility
# debug-only, engines only from nativeLibraryDir, pid without reflection, data-sharing switch): PlayProtectTest / EdgeToEdgeTest /
# DataShareTest must FAIL with each change removed (android/ci/ppmutants.txt; line = file under android/app|||name|||pattern|||replacement,
# «\n» = newline). Usage (repo root, gradle on PATH): bash android/ci/ppmutants.sh   Optional RUN='cmd' (exit 0 = pass), SHARD=k/m.
set -u
D=android/app
RUN=${RUN:-"gradle -p android -q testReleaseUnitTest --tests com.rahvpn.app.PlayProtectTest --tests com.rahvpn.app.EdgeToEdgeTest --tests com.rahvpn.app.DataShareTest --tests com.rahvpn.app.VpnValidatedTest"}
SHARD=${SHARD:-0/1}; SK=${SHARD%/*}; SM=${SHARD#*/}
bad=0; n=0; i=0
while IFS= read -r line; do
  [[ -z "$line" || "$line" == \#* ]] && continue
  i=$((i+1)); [ $(( (i - 1) % SM )) -eq "$SK" ] || continue
  f="${line%%|||*}"; rest="${line#*|||}"; name="${rest%%|||*}"; rest="${rest#*|||}"; n=$((n+1))
  cp "$D/$f" /tmp/ppmut.bak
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
  if bash -c "$RUN" > /tmp/ppmut.log 2>&1; then echo "MUTANT $name SURVIVED"; bad=$((bad+1))
  elif grep -q "e: file\|Compilation error\|error: " /tmp/ppmut.log; then echo "MUTANT $name BROKEN (does not compile)"; grep -m1 "e: \|error: " /tmp/ppmut.log; bad=$((bad+1))
  else echo "mutant $name killed"; fi
  cp /tmp/ppmut.bak "$D/$f"
done < android/ci/ppmutants.txt
echo "$n mutants, $bad problems"
[ "$bad" -eq 0 ]
