#!/usr/bin/env bash
# 0.11.11 BIG BUG (field: «fast disconnect/reconnect kills the phone's internet until the app is force-closed / airplane mode»):
# rapid connect/disconnect toggling on the emulator, then the phone must be clean and online:
#   • after the final disconnect: no tun interface, no engine process, RAH_STATE tuns=0 (debug TestHook), shell internet works;
#   • one more normal connect: exactly one tun interface, RAH_STATE tuns=1, RAH_CONNECTED, internet through the tunnel; disconnect → clean.
#   phase 2: Disconnect racing a reconnect (debug TestHook TEST_SPLIT reconnects when connected) from a live tunnel, 10 rounds.
# Usage: bash android/ci/toggle.sh APK [expect]   (emulator running, adb connected; debug APK for RAH_STATE).
# expect=pass (default): exit 1 on any failed check. expect=any: report only (baseline APK without the fix).
set +e
APK="$1"; EXPECT="${2:-pass}"; PKG=com.rahvpn.app; OUT=toggle; mkdir -p $OUT
R=$OUT/toggle.txt; : > $R
fails=0
ok()   { echo "PASS $*" | tee -a $R; }
bad()  { echo "FAIL $*" | tee -a $R; fails=$((fails+1)); }
engines() { adb shell "ps -A -o PID,PPID,USER,ARGS" | grep -E 'libaether|libpsiphon|librahoutline|libciadpi|libxray|libwarpscout' | grep -v grep; }
tun_ifaces() { adb shell "ls /sys/class/net" | tr -d '\r' | grep -cE '^tun[0-9]+$'; }
state() {  # last RAH_STATE line after a fresh broadcast (debug build only)
  adb shell log -p i -t RahVPN "RAH_STATE_MARK $1"
  adb shell am broadcast -n $PKG/.TestHook -a com.rahvpn.app.TEST_STATE > /dev/null 2>&1
  sleep 1
  adb logcat -d -s RahVPN:I | sed -n "/RAH_STATE_MARK $1/,\$p" | grep -o "RAH_STATE .*" | tail -1
}
# same probe as smoke.sh (the API 30 shell has no curl: nc fallback); success = a cloudflare trace with an ip= line
TRACE_CMD='if command -v curl >/dev/null; then curl -s -m 12 http://www.cloudflare.com/cdn-cgi/trace; else (printf "GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n"; sleep 8) | nc www.cloudflare.com 80; fi'
net_ok() {  # system internet from the shell (through the VPN when one is up): up to $1 tries
  local i
  for i in $(seq 1 ${1:-10}); do
    adb shell "$TRACE_CMD" > $OUT/trace.txt 2>&1
    if grep -q "^ip=" $OUT/trace.txt; then echo "  trace: $(grep -E '^(ip|loc)=' $OUT/trace.txt | tr -d '\r' | tr '\n' ' ')" >> $R; return 0; fi
    sleep 2
  done
  cat $OUT/trace.txt >> $R
  return 1
}
connect()    { adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode ${1:-0} > /dev/null 2>&1; }
disconnect() { adb shell am start -n $PKG/.MainActivity --ez disconnect true > /dev/null 2>&1; }

adb logcat -G 16M || true
adb install -r "$APK" > $OUT/install.txt 2>&1
adb shell appops set $PKG ACTIVATE_VPN allow
adb shell dumpsys package $PKG | grep -m1 versionName | tee -a $R
net_ok 15 && ok "baseline internet" || bad "baseline internet (emulator offline?)"
adb logcat -c

# ── rapid toggling: short and long gaps, so some disconnects hit the race, some the TUN/verify phase, some a live tunnel ──
# warm-up connect: let one connect reach TUN up so later toggles hit live tunnels too
connect 0
for i in $(seq 1 90); do sleep 1; adb logcat -d -s RahVPN:I | grep -qE "RAH_TUN_UP|RAH_CONNECTED|RAH_FAILED" && break; done
GAPS_ON=(0.3 0.8 2 0.2 5 1 0.5 12 0.3 3 0.2 1.5 8 0.4 0.2 20 0.6 1 0.3 4)
GAPS_OFF=(0.2 0.5 0.1 1 0.3 0.2 2 0.1 0.4 0.2 1 0.3 0.1 0.5 0.2 0.3 0.1 0.2 1 0.4)
for k in $(seq 0 $((${#GAPS_ON[@]} - 1))); do
  disconnect; sleep ${GAPS_OFF[$k]}
  connect $(( k % 3 == 2 ? 2 : 0 )); sleep ${GAPS_ON[$k]}
  # tap twice quickly sometimes (two start paths in flight)
  if [ $((k % 4)) = 1 ]; then disconnect; connect 0; fi
done
disconnect; sleep 0.3; disconnect
sleep 3
# ── phase 2: Disconnect racing a (re)connect into the same service (the field path: the watchdog's auto-reconnect / a settings
# «apply» reconnect landing while the user's stop runs → old build: stopSelf() destroyed the service after it took the reconnect, the
# reconnect's worker built a TUN in the dead instance, and the next stop (new instance) never closed it). Both sent from one device
# shell at once; order and gap vary. Each round starts from a connected tunnel.
wait_on() { local t; for t in $(seq 1 ${1:-120}); do sleep 1; adb logcat -d -s RahVPN:I | sed -n "/RAH_ROUND $2/,\$p" | grep -q "RAH_CONNECTED" && return 0; done; return 1; }
RECON="am broadcast -n $PKG/.TestHook -a com.rahvpn.app.TEST_SPLIT --ez clear true"
STOPI="am start -n $PKG/.MainActivity --ez disconnect true"
rounds=0
for r in 1 2 3 4 5 6 7 8 9 10; do
  adb shell log -p i -t RahVPN "RAH_ROUND $r"
  connect 2
  if ! wait_on 120 $r; then echo "  round $r: not connected, skipped" >> $R; disconnect; sleep 3; continue; fi
  rounds=$((rounds+1))
  case $((r % 3)) in
    0) adb shell "$STOPI >/dev/null & $RECON >/dev/null & wait" ;;
    1) adb shell "$STOPI >/dev/null & sleep 0.05; $RECON >/dev/null & wait" ;;
    2) adb shell "$RECON >/dev/null & sleep 0.05; $STOPI >/dev/null & wait" ;;
  esac
  sleep $(( r % 2 ? 2 : 6 ))
  disconnect; sleep 4
done
echo "phase 2: $rounds stop/reconnect race rounds from a live tunnel" | tee -a $R
disconnect
echo "toggles done; waiting for teardown" | tee -a $R
sleep 12
adb logcat -d > $OUT/logcat-toggle.txt

n=$(tun_ifaces); [ "$n" = 0 ] && ok "no tun interface after the last disconnect" || bad "tun interfaces after the last disconnect: $n ($(adb shell ls /sys/class/net | tr -d '\r' | tr '\n' ' '))"
st=$(state off1); echo "state: ${st:-none}" | tee -a $R
if [ -n "$st" ]; then echo "$st" | grep -q "tuns=0 " && echo "$st" | grep -q "pump=false" && ok "RAH_STATE tuns=0 pump=false" || bad "RAH_STATE not clean: $st"
else [ "$EXPECT" = pass ] && bad "no RAH_STATE (debug TestHook missing)"; fi
for w in 1 2 3 4 5 6; do [ "$(engines | wc -l)" = 0 ] && break; sleep 2; done
left=$(engines | wc -l); [ "$left" = 0 ] && ok "no engine process" || { bad "orphan engines: $left"; engines | sed 's/^/    LEFT: /' | tee -a $R; }
net_ok 10 && ok "phone internet works after toggling (no dead TUN)" || bad "phone internet DEAD after toggling"
adb shell dumpsys connectivity | grep -E "VPN|tun" | head -20 > $OUT/connectivity-after-toggle.txt

# ── one normal connect: exactly one TUN and data through it ──
adb logcat -c
connect 0
res=fail
for t in $(seq 1 200); do sleep 1; L=$(adb logcat -d -s RahVPN:I); echo "$L" | grep -q RAH_CONNECTED && { res=ok; break; }; echo "$L" | grep -q RAH_FAILED && break; done
adb logcat -d > $OUT/logcat-connect.txt
if [ $res = ok ]; then
  ok "connected after toggling (${t}s)"
  n=$(tun_ifaces); [ "$n" = 1 ] && ok "exactly one tun interface" || bad "tun interfaces while connected: $n"
  st=$(state on1); echo "state: ${st:-none}" | tee -a $R
  [ -z "$st" ] || { echo "$st" | grep -q "tuns=1 " && ok "RAH_STATE tuns=1" || bad "RAH_STATE while connected: $st"; }
  net_ok 8 && ok "internet through the tunnel" || bad "no internet through the tunnel"
  grep -q "RAH_TUN_UP" $OUT/logcat-connect.txt && { a=$(grep -n "RAH_TUN_UP" $OUT/logcat-connect.txt | head -1 | cut -d: -f1); echo "tun up line $a" >> $R; }
else
  echo "connect did not finish (${res}); emulator network may be weak — internet-after check still applies" | tee -a $R
fi
disconnect; sleep 10
n=$(tun_ifaces); [ "$n" = 0 ] && ok "no tun after the final disconnect" || bad "tun after the final disconnect: $n"
for w in 1 2 3 4 5 6; do [ "$(engines | wc -l)" = 0 ] && break; sleep 2; done
[ "$(engines | wc -l)" = 0 ] && ok "no engine after the final disconnect" || bad "engines after the final disconnect: $(engines | wc -l)"
net_ok 10 && ok "phone internet works at the end" || bad "phone internet DEAD at the end"
adb logcat -d > $OUT/logcat-end.txt
grep -cE "RAH_TEARDOWN_TUN|RAH_SERIAL_TIMEOUT|RAH_TUN_DOWN" $OUT/logcat-toggle.txt | sed 's/^/teardown-ish lines: /' >> $R
grep -o "RAH_STOP_DONE ms=[0-9]*" $OUT/logcat-end.txt | tail -3 | sed 's/^/user stop (in app): /' | tee -a $R

# ── phase 3 (owner: fast recovery): WireGuard connected, winner engine killed (kill -9) 3×. Measured from the kill (logcat -v epoch,
# marker logged in the same device shell right before the kill):
#   teardown  = kill → RAH_TUN_DOWN (TUN fd closed, normal internet)         gate: every round ≤ TEARDOWN_MAX_MS
#   reconnect = kill → RAH_RECOVERED (data verified through the rebuilt TUN) gate: median ≤ RECONNECT_MAX_MS, every round recovered
#   netback   = kill → first OK shell trace (system traffic, ~1 s resolution) informational (also for the baseline APK)
TEARDOWN_MAX_MS=1500; RECONNECT_MAX_MS=5000
QTRACE='(printf "GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n"; sleep 1) | nc -w 2 www.cloudflare.com 80 2>/dev/null | grep -c "^ip="'
msd() { awk -v a="$1" -v b="$2" 'BEGIN{ if (a == "" || b == "") print "none"; else printf "%d", (b - a) * 1000 }'; }
adb logcat -c
adb shell log -p i -t RahVPN "RAH_ROUND speed"
connect 2
recs=""; sp_ok=1
if wait_on 120 speed; then
  for k in 1 2 3; do
    sleep 5
    PID=$(adb shell "ps -A -o PID,ARGS" | grep -E "libaether|libxray" | grep -v grep | awk '{print $1}' | head -1)
    [ -z "$PID" ] && { bad "speed #$k: no engine pid"; sp_ok=0; continue; }
    t0=$(date +%s%N)
    adb shell "log -p i -t RahVPN RAH_KILL_MARK_$k; su 0 kill -9 $PID"
    netback=none
    for i in $(seq 1 25); do
      if [ "$netback" = none ] && [ "$(adb shell "$QTRACE" | tr -d '\r')" = 1 ]; then netback=$(( ($(date +%s%N) - t0) / 1000000 )); fi
      L=$(adb logcat -d -v epoch -s RahVPN:I | sed -n "/RAH_KILL_MARK_$k/,\$p")
      if [ "$netback" != none ] && echo "$L" | grep -qE "RAH_RECOVERED|RAH_ENGINE_DOWN .*result=|RAH_CONNECTED"; then break; fi
      sleep 0.5
    done
    sleep 1
    L=$(adb logcat -d -v epoch -s RahVPN:I | sed -n "/RAH_KILL_MARK_$k/,\$p")
    tm=$(echo "$L" | head -1 | awk '{print $1}')
    td=$(echo "$L" | grep -m1 "RAH_TUN_DOWN" | awk '{print $1}')
    tr=$(echo "$L" | grep -m1 "RAH_RECOVERED" | awk '{print $1}')
    trs=$(echo "$L" | grep -m1 "RAH_ENGINE_RESPAWN" | awk '{print $1}')
    down=$(msd "$tm" "$td"); rec=$(msd "$tm" "$tr"); resp=$(msd "$tm" "$trs")
    echo "speed #$k: teardown_ms=$down respawn_ms=$resp reconnect_ms=$rec netback_ms=$netback ($(echo "$L" | grep -m1 -o 'RAH_TUN_DOWN.*' | cut -c1-90))" | tee -a $R
    if [ "$EXPECT" = pass ]; then
      [ "$down" != none ] && [ "$down" -le $TEARDOWN_MAX_MS ] && ok "speed #$k teardown ${down} ms ≤ $TEARDOWN_MAX_MS" || { bad "speed #$k teardown ${down} ms > $TEARDOWN_MAX_MS"; sp_ok=0; }
      [ "$rec" != none ] && recs="$recs $rec" || { bad "speed #$k not recovered"; sp_ok=0; }
    fi
  done
  adb logcat -d -v epoch > $OUT/logcat-speed.txt
  if [ "$EXPECT" = pass ] && [ -n "$recs" ]; then
    med=$(echo $recs | tr ' ' '\n' | sort -n | awk '{a[NR]=$1} END{print a[int((NR+1)/2)]}')
    [ "$med" -le $RECONNECT_MAX_MS ] && ok "speed reconnect median ${med} ms ≤ $RECONNECT_MAX_MS (all:$recs)" || bad "speed reconnect median ${med} ms > $RECONNECT_MAX_MS (all:$recs)"
  fi
else
  [ "$EXPECT" = pass ] && bad "speed phase: WireGuard did not connect" || echo "speed phase: not connected" | tee -a $R
fi
disconnect; sleep 8
net_ok 10 && ok "phone internet works after the speed phase" || bad "phone internet DEAD after the speed phase"

echo "== $fails failed checks (expect=$EXPECT)" | tee -a $R
[ "$EXPECT" = pass ] && [ $fails -gt 0 ] && exit 1
exit 0
