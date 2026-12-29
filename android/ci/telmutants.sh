#!/usr/bin/env bash
# 0.11.2: TelemetryTest must fail with each telemetry feature removed. Usage: bash android/ci/telmutants.sh  (from repo root, gradle on PATH)
set -u
. android/ci/mutsel.sh; mut_init tel 'android/app/src/test/java/com/rahvpn/app/TelemetryTest.kt' 'android/ci/telmutants.sh'   # CI: changed-files / shard selection (unset = all)
F=android/app/src/main/java/com/rahvpn/app/Telemetry.kt
cp "$F" /tmp/Telemetry.kt.bak
bad=0; n=0
while IFS= read -r line; do
  [[ -z "$line" || "$line" == \#* ]] && continue
  name="${line%%|||*}"; rest="${line#*|||}"
  mut_want "$F" || continue
  n=$((n+1))
  if ! python3 - "$F" "$rest" <<'PY'
import sys
f, rest = sys.argv[1], sys.argv[2]
pat, rep = rest.split("|||", 1)
s = open("/tmp/Telemetry.kt.bak", encoding="utf-8").read()
if pat not in s: sys.exit(3)
open(f, "w", encoding="utf-8").write(s.replace(pat, rep, 1))
PY
  then echo "MUTANT $name: pattern not found"; bad=$((bad+1)); continue; fi
  if gradle -p android --no-daemon -q testReleaseUnitTest --tests 'com.rahvpn.app.TelemetryTest' > /tmp/telmut.log 2>&1; then
    echo "MUTANT $name SURVIVED"; bad=$((bad+1))
  elif grep -q "e: file\|Compilation error" /tmp/telmut.log; then echo "MUTANT $name BROKEN (does not compile)"; grep -m1 "e: file" /tmp/telmut.log; bad=$((bad+1))
  else echo "mutant $name killed: $(grep -m1 -o 'TelemetryTest > [a-zA-Z]* FAILED' /tmp/telmut.log)"; fi
done <<'LIST'
build-no-suffix|||        return v + platform|||        return v
no-dedupe|||            val same = pending.firstOrNull { it.key == e.key && now - it.firstAt < DEDUPE_SEC }|||            val same: TelEvent? = null
no-rate-limit|||            if (hour.size >= MAX_NEW_PER_HOUR) { dropped++; return false }|||
no-queue-cap|||            if (pending.size >= MAX_EVENTS) { pending.removeAt(0); dropped++ }|||
no-e701|||        if (dropped > 0) { pending.add(TelEvent(TelCodes.TelemetryDropped, firstAt = now, lastAt = now, count = dropped)); dropped = 0 }|||
lost-on-failure|||            pending.addAll(0, b)|||
no-backoff|||            fails++; nextTry = now + minOf(MAX_BACKOFF_SEC, 60L shl minOf(fails - 1, 6))|||            fails++
crash-waits|||            if (e.code == TelCodes.Crash || e.code == TelCodes.UiException) flushNow = true|||
sanitize-no-ip|||        s = ipv4.replace(s, "<ip>")|||
sanitize-no-host|||        s = host.replace(s) { m -> if (m.value.lowercase() in allowed) m.value else "<host>" }|||
sanitize-no-path|||        s = unixUser.replace(s, "<path>")|||
silent-ignores-codes|||        return if (wasUp && userWanted && now - lastCodeAt > Telemetry.SILENT_GAP_SEC) TelCodes.SilentDrop else null|||        return if (wasUp && userWanted) TelCodes.SilentDrop else null
json-no-build|||s("build", m.build); |||
LIST
mut_summary
cp /tmp/Telemetry.kt.bak "$F"
echo "$n mutants, $bad problems"
[ "$bad" -eq 0 ]
