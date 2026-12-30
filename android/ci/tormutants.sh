#!/usr/bin/env bash
# 0.13.0-android Tor: TorEngineTest must fail with each feature of TorEngine.kt removed (list below, name|||find|||replace).
# Usage (repo root, gradle on PATH): bash android/ci/tormutants.sh    Optional: RUN='cmd' runs the test instead of gradle (exit 0 = pass).
set -u
. android/ci/mutsel.sh; mut_init tor 'android/app/src/test/java/com/rahvpn/app/TorEngineTest.kt' 'android/ci/tormutants.sh'   # CI: changed-files / shard selection (unset = all)
F=android/app/src/main/java/com/rahvpn/app/TorEngine.kt
cp "$F" /tmp/TorEngine.kt.bak
RUN=${RUN:-"gradle -p android --no-daemon -q testReleaseUnitTest --tests com.rahvpn.app.TorEngineTest"}
bad=0; n=0
while IFS= read -r line; do
  [[ -z "$line" || "$line" == \#* ]] && continue
  mut_want "$F" || continue
  name="${line%%|||*}"; rest="${line#*|||}"; n=$((n+1))
  if ! python3 - "$F" "$rest" <<'PY'
import sys
f, rest = sys.argv[1], sys.argv[2]
pat, rep = rest.split("|||", 1)
s = open("/tmp/TorEngine.kt.bak", encoding="utf-8").read()
if pat not in s: sys.exit(3)
open(f, "w", encoding="utf-8").write(s.replace(pat, rep, 1))
PY
  then echo "MUTANT $name: pattern not found"; bad=$((bad+1)); continue; fi
  if bash -c "$RUN" > /tmp/tormut.log 2>&1; then echo "MUTANT $name SURVIVED"; bad=$((bad+1))
  elif grep -q "e: file\|Compilation error\|error: " /tmp/tormut.log; then echo "MUTANT $name BROKEN (does not compile)"; grep -m1 "e: \|error: " /tmp/tormut.log; bad=$((bad+1))
  else echo "mutant $name killed"; fi
done <<'MUTANTS'
argv-no-torrc-flag|||listOf(File(libDir, LIB_TOR).path, "-f", torrcPath)|||listOf(File(libDir, LIB_TOR).path, torrcPath)
lyrebird-is-libtor|||const val LIB_LYREBIRD = "liblyrebird.so"|||const val LIB_LYREBIRD = "libtor.so"
manual-empty-accepted|||.takeIf { it.isNotEmpty() }|||
bootstrap-gate-99|||fun bootstrapReady(pct: Int) = pct >= 100|||fun bootstrapReady(pct: Int) = pct >= 99
iran-accepted|||t.loc.equals("IR", ignoreCase = true) -> Probe.Iran|||false -> Probe.Iran
scan-last-not-max|||val b = TorPlan.bootstrap(ln); if (b > pct) pct = b|||val b = TorPlan.bootstrap(ln); if (b >= 0) pct = b
pt-failed-ignored|||if (TorPlan.ptFailed(ln)) pt = true|||if (false) pt = true
geo-dir-dropped|||TorPlan.torrc(bridges, dataDir, geoDir, lyrebirdPath(libDir), port, control)|||TorPlan.torrc(bridges, dataDir, null, lyrebirdPath(libDir), port, control)
geo-never-extract|||fun needsExtract(onDiskSize: Long, assetSize: Long) = onDiskSize != assetSize|||fun needsExtract(onDiskSize: Long, assetSize: Long) = false
MUTANTS
mut_summary
cp /tmp/TorEngine.kt.bak "$F"
echo "$n mutants, $bad problems"
[ "$bad" -eq 0 ]
