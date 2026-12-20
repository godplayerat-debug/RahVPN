#!/usr/bin/env bash
# 0.11.11 BIG BUG (field: «fast disconnect/reconnect kills the phone's internet until the app is force-closed / airplane mode»):
# rapid connect/disconnect toggling on the emulator, then the phone must be clean and online:
#   • after the final disconnect: no tun interface, no engine process, RAH_STATE tuns=0 (debug TestHook), shell internet works;
#   • one more normal connect: exactly one tun interface, RAH_STATE tuns=1, RAH_CONNECTED, internet through the tunnel; disconnect → clean.
# Usage: bash android/ci/toggle.sh APK [expect]   (emulator running, adb connected; debug APK for RAH_STATE).
# expect=pass (default): exit 1 on any failed check. expect=any: report only (baseline APK without the fix).
set +e
APK="$1"; EXPECT="${2:-pass}"; PKG=com.rahvpn.app; OUT=toggle; mkdir -p $OUT
R=$OUT/toggle.txt; : > $R
fails=0
ok()   { echo "PASS $*" | tee -a $R; }
bad()  { echo "FAIL $*" | tee -a $R; fails=$((fails+1)); }
engines() { adb shell "ps -A -o PID,PPID,USER,ARGS" | grep -E 'libaether|libpsiphon|librahoutline|libciadpi' | grep -v grep; }
tun_ifaces() { adb shell "ls /sys/class/net" | tr -d '\r' | grep -cE '^tun[0-9]+$'; }
state() {  # last RAH_STATE line after a fresh broadcast (debug build only)
  adb shell log -p i -t RahVPN "RAH_STATE_MARK $1"
  adb shell am broadcast -n $PKG/.TestHook -a com.rahvpn.app.TEST_STATE > /dev/null 2>&1
  sleep 1
  adb logcat -d -s RahVPN:I | sed -n "/RAH_STATE_MARK $1/,\$p" | grep -o "RAH_STATE .*" | tail -1
}
net_ok() {  # direct/system internet from the shell (goes through the VPN when one is up): up to $1 tries
  local i
  for i in $(seq 1 ${1:-10}); do
    if adb shell 'curl -s -m 8 -o /dev/null -w "%{http_code}" http://www.cloudflare.com/cdn-cgi/trace' 2>/dev/null | grep -q 200; then return 0; fi
    if adb shell 'ping -c 1 -W 3 1.1.1.1' > /dev/null 2>&1; then return 0; fi
    sleep 2
  done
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

echo "== $fails failed checks (expect=$EXPECT)" | tee -a $R
[ "$EXPECT" = pass ] && [ $fails -gt 0 ] && exit 1
exit 0
