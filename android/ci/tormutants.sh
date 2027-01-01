#!/usr/bin/env bash
# 0.13.0-android Tor: TorEngineTest / TorPlanTest / SplitTest must fail with each Tor feature removed
# (list below, name|||repo-relative-file|||find|||replace). Tor stability: torrc lines, stall rotation,
# trace-failure NEWNYM/rotate, guard-state delete, soft E301, forced domainProxy, 55 s post-TUN window.
# Usage (repo root, gradle on PATH): bash android/ci/tormutants.sh    Optional: RUN='cmd' runs the tests instead of gradle (exit 0 = pass).
set -u
. android/ci/mutsel.sh; mut_init tor 'android/app/src/test/java/com/rahvpn/app/TorEngineTest.kt' 'android/app/src/test/java/com/rahvpn/app/TorPlanTest.kt' 'android/app/src/test/java/com/rahvpn/app/SplitTest.kt' 'android/ci/tormutants.sh'   # CI: changed-files / shard selection (unset = all)
SRC=android/app/src/main/java/com/rahvpn/app
FILES="$SRC/TorEngine.kt $SRC/TorPlan.kt $SRC/Split.kt $SRC/RahVpnService.kt $SRC/Engines.kt"
for f in $FILES; do cp "$f" "/tmp/$(basename "$f").bak"; done
RUN=${RUN:-"gradle -p android --no-daemon -q testReleaseUnitTest --tests com.rahvpn.app.TorEngineTest --tests com.rahvpn.app.TorPlanTest --tests com.rahvpn.app.SplitTest"}
bad=0; n=0
while IFS= read -r line; do
  [[ -z "$line" || "$line" == \#* ]] && continue
  name="${line%%|||*}"; rest="${line#*|||}"; file="${rest%%|||*}"; rest="${rest#*|||}"
  mut_want "$file" || continue
  n=$((n+1))
  if ! python3 - "$file" "$rest" <<'PY'
import os, sys
f, rest = sys.argv[1], sys.argv[2]
pat, rep = rest.split("|||", 1)
s = open("/tmp/" + os.path.basename(f) + ".bak", encoding="utf-8").read()
if pat not in s: sys.exit(3)
open(f, "w", encoding="utf-8").write(s.replace(pat, rep, 1))
PY
  then echo "MUTANT $name: pattern not found"; bad=$((bad+1)); cp "/tmp/$(basename "$file").bak" "$file"; continue; fi
  if bash -c "$RUN" > /tmp/tormut.log 2>&1; then echo "MUTANT $name SURVIVED"; bad=$((bad+1))
  elif grep -q "e: file\|Compilation error\|error: " /tmp/tormut.log; then echo "MUTANT $name BROKEN (does not compile)"; grep -m1 "e: \|error: " /tmp/tormut.log; bad=$((bad+1))
  else echo "mutant $name killed"; fi
  cp "/tmp/$(basename "$file").bak" "$file"
done <<'MUTANTS'
argv-no-torrc-flag|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||listOf(File(libDir, LIB_TOR).path, "-f", torrcPath)|||listOf(File(libDir, LIB_TOR).path, torrcPath)
lyrebird-is-libtor|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||const val LIB_LYREBIRD = "liblyrebird.so"|||const val LIB_LYREBIRD = "libtor.so"
manual-empty-accepted|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||.takeIf { it.isNotEmpty() }|||
bootstrap-gate-99|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||fun bootstrapReady(pct: Int) = pct >= 100|||fun bootstrapReady(pct: Int) = pct >= 99
iran-accepted|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||t.loc.equals("IR", ignoreCase = true) -> Probe.Iran|||false -> Probe.Iran
scan-last-not-max|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||val b = TorPlan.bootstrap(ln); if (b > pct) pct = b|||val b = TorPlan.bootstrap(ln); if (b >= 0) pct = b
pt-failed-ignored|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||if (TorPlan.ptFailed(ln)) pt = true|||if (false) pt = true
geo-dir-dropped|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||TorPlan.torrc(bridges, dataDir, geoDir, lyrebirdPath(libDir), port, control, exitCountry)|||TorPlan.torrc(bridges, dataDir, null, lyrebirdPath(libDir), port, control, exitCountry)
geo-never-extract|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||fun needsExtract(onDiskSize: Long, assetSize: Long) = onDiskSize != assetSize|||fun needsExtract(onDiskSize: Long, assetSize: Long) = false
torrc-avoid-disk-writes|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||AvoidDiskWrites 0\nUseEntryGuards 1\n|||AvoidDiskWrites 1\nUseEntryGuards 1\n
torrc-no-entry-guards|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||UseEntryGuards 1\nKeepalivePeriod 30\n|||UseEntryGuards 0\nKeepalivePeriod 30\n
torrc-keepalive-off|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||KeepalivePeriod 30\nMaxCircuitDirtiness 300\n|||KeepalivePeriod 0\nMaxCircuitDirtiness 300\n
torrc-circuit-dirtiness-long|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||MaxCircuitDirtiness 300\nNewCircuitPeriod 30\n|||MaxCircuitDirtiness 6000\nNewCircuitPeriod 30\n
torrc-new-circuit-slow|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||NewCircuitPeriod 30\nFetchDirInfoEarly 1\n|||NewCircuitPeriod 600\nFetchDirInfoEarly 1\n
torrc-no-early-dirinfo|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||FetchDirInfoEarly 1\nUseMicrodescriptors 1\n|||FetchDirInfoEarly 0\nUseMicrodescriptors 1\n
torrc-no-microdescriptors|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||UseMicrodescriptors 1\nSocksTimeout 90\n|||UseMicrodescriptors 0\nSocksTimeout 90\n
torrc-socks-timeout-short|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||SocksTimeout 90\nClientOnly 1\n|||SocksTimeout 10\nClientOnly 1\n
stall-no-progress-400|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||const val STALL_NO_PROGRESS_SEC = 40|||const val STALL_NO_PROGRESS_SEC = 400
stall-slow-900|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||const val STALL_SLOW_SEC = 90|||const val STALL_SLOW_SEC = 900
stall-slow-pct-5|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||const val STALL_SLOW_PCT = 50|||const val STALL_SLOW_PCT = 5
stall-deadline-guard-0|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||const val STALL_DEADLINE_GUARD_SEC = 25|||const val STALL_DEADLINE_GUARD_SEC = 0
stall-at-100|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||if (pct >= 100) return false|||if (false) return false
deadline-600|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||const val DEADLINE_SEC = 175|||const val DEADLINE_SEC = 600
attempt-window-1|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||const val ATTEMPT_BRIDGE_COUNT = 3|||const val ATTEMPT_BRIDGE_COUNT = 1
attempt-no-rotate|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||val start = ((attempt % n) + n) % n * ATTEMPT_BRIDGE_COUNT % n|||val start = 0
attempt-no-wrap|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||return (0 until take).map { mixed[(start + it) % n] }|||return (0 until take).map { mixed[minOf(start + it, n - 1)] }
trace-newnym-at-3|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||fails == 2 -> TraceAction.Newnym|||fails == 3 -> TraceAction.Newnym
trace-rotate-at-9|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||fails >= 4 -> TraceAction.Rotate|||fails >= 9 -> TraceAction.Rotate
guard-deletes-consensus|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||val GUARD_STATE_FILES = listOf("state")|||val GUARD_STATE_FILES = listOf("state", "cached-microdesc-consensus", "cached-microdescs")
guard-state-kept|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||val GUARD_STATE_FILES = listOf("state")|||val GUARD_STATE_FILES = emptyList<String>()
newnym-line-wrong|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||const val NEWNYM_LINE = "SIGNAL NEWNYM\r\n"|||const val NEWNYM_LINE = "SIGNAL RELOAD\r\n"
clear-dns-line-wrong|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||const val CLEAR_DNS_LINE = "SIGNAL CLEARDNSCACHE\r\n"|||const val CLEAR_DNS_LINE = "SIGNAL DUMP\r\n"
rotate-log-english|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||پل‌ها گیر کردند (بوت |||bridges stalled (boot
soft-log-no-newnym|||android/app/src/main/java/com/rahvpn/app/TorPlan.kt|||پیش از راه‌اندازی دوباره، مدار تازه درخواست شد (NEWNYM)…|||موتور دوباره اجرا می‌شود…
eng-no-stall-rotation|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||if (TorEnginePlan.stallDue(attemptSec()|||if (false && TorEnginePlan.stallDue(attemptSec()
eng-all-bridges-every-attempt|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||val window = TorEnginePlan.attemptBridges(bridges, attempt)|||val window = bridges
eng-guard-state-kept|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||for (f in TorEnginePlan.guardStateFiles) try { File(dataDir, f).delete() } catch (_: Exception) { }|||
eng-signal-not-sent|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||cmd(auth) && cmd(TorPlan.NEWNYM_LINE) && cmd(TorPlan.CLEAR_DNS_LINE)|||cmd(auth)
eng-no-soft-recover|||android/app/src/main/java/com/rahvpn/app/TorEngine.kt|||State.log(TorPlan.SOFT_LOG)|||
split-tor-not-forced|||android/app/src/main/java/com/rahvpn/app/Split.kt|||tor || (if (!active)|||false || (if (!active)
split-app-only-leaks-direct|||android/app/src/main/java/com/rahvpn/app/Split.kt|||if (cfg.only && cfg.apps.isNotEmpty()) return host != null && irDirect && matches(host, iranDomains)|||
svc-tor-domain-proxy-not-wired|||android/app/src/main/java/com/rahvpn/app/RahVpnService.kt|||applySplit(b, split, irDirect, winner.spec.kind == Spec.Kind.Tor)|||applySplit(b, split, irDirect)
svc-tor-post-tun-25|||android/app/src/main/java/com/rahvpn/app/RahVpnService.kt|||else if (w.outline || w.spec.kind == Spec.Kind.Tor) 55_000|||else if (w.outline) 55_000
svc-no-soft-e301|||android/app/src/main/java/com/rahvpn/app/RahVpnService.kt|||if (w.spec.kind == Spec.Kind.Tor) w.softTorRecover()|||
cand-soft-tor-not-wired|||android/app/src/main/java/com/rahvpn/app/Engines.kt|||fun softTorRecover(): Boolean = tor?.softRecover() ?: false|||fun softTorRecover(): Boolean = false
MUTANTS
mut_summary
for f in $FILES; do cp "/tmp/$(basename "$f").bak" "$f"; done
echo "$n mutants, $bad problems"
[ "$bad" -eq 0 ]
