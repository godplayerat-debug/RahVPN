#!/usr/bin/env bash
# 0.11.10 VALIDATED fix (owner: while RahVPN is connected and data flows, Android / Google apps / the Wi-Fi icon say «no internet»).
# Root cause on e745936: the VPN LinkProperties carried every Iranian range (excludeRoute «throw» routes on API 33+, ~8k complement
# routes before) → ConnectivityService «TransactionTooLargeException ... notifyNetworkConnected» → NetworkMonitor never ran on the VPN
# network → never VALIDATED. After connect this script checks:
#   1. `dumpsys connectivity`: the VPN network (Transports …|VPN) has capabilities INTERNET and VALIDATED;
#   2. generate_204 (http://connectivitycheck.gstatic.com + http://www.google.com) answers 204 from the shell (uid 2000 → VPN),
#      and tun0 tx/rx bytes grow during the request (it went through the tunnel);
#   3. no TransactionTooLargeException from NetworkMonitorManager in logcat since the connect.
# Usage: bash android/ci/validated.sh APK [expect]   expect=pass (default): exit 1 on any failure.
#        expect=fail (baseline e745936 APK): exit 0 only if it connected and the VPN network is NOT validated (bug reproduced).
set +e
APK="$1"; EXPECT="${2:-pass}"; PKG=com.rahvpn.app; OUT=validated; mkdir -p $OUT
R=$OUT/result.txt; : > $R
fails=0
ok()  { echo "PASS $*" | tee -a $R; }
bad() { echo "FAIL $*" | tee -a $R; fails=$((fails+1)); }
connect()    { adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode ${1:-0} > /dev/null 2>&1; }
disconnect() { adb shell am start -n $PKG/.MainActivity --ez disconnect true > /dev/null 2>&1; }
sdk=$(adb shell getprop ro.build.version.sdk | tr -d '\r'); echo "sdk=$sdk expect=$EXPECT" | tee -a $R
adb logcat -G 16M || true
adb install -r "$APK" > $OUT/install.txt 2>&1
adb shell appops set $PKG ACTIVATE_VPN allow
adb shell dumpsys package $PKG | grep -m1 versionName | tee -a $R
adb logcat -c
res=fail
for mode in 2 0; do
  connect $mode
  for t in $(seq 1 200); do sleep 1; L=$(adb logcat -d -s RahVPN:I); echo "$L" | grep -q RAH_CONNECTED && { res=ok; break; }; echo "$L" | grep -q RAH_FAILED && break; done
  [ $res = ok ] && break
  echo "mode $mode did not connect; next" | tee -a $R; disconnect; sleep 5; adb logcat -c
done
adb logcat -d -s RahVPN:I | grep -E "RAH_ROUTES|RAH_TUN_UP|RAH_VERIFY|RAH_CONNECTED|vpn-network" | tee -a $R
if [ $res != ok ]; then bad "did not connect (emulator network?)"; adb logcat -d > $OUT/logcat.txt; exit 1; fi
ok "connected"

caps() {  # prints «<transports> <capabilities>» of each VPN NetworkAgentInfo
  adb shell dumpsys connectivity > $OUT/dumpsys-connectivity.txt 2>&1
  python3 - $OUT/dumpsys-connectivity.txt <<'PY'
import re, sys
seen = set()
for line in open(sys.argv[1], errors="replace"):
    if "NetworkAgentInfo" not in line: continue
    m = re.search(r"nc\{\[ Transports: (\S+) Capabilities: (\S+)", line)
    net = re.search(r"network\{(\d+)\}", line)
    if not m or "VPN" not in m.group(1).split("|"): continue
    k = (net.group(1) if net else "?", m.group(1), m.group(2))
    if k in seen: continue
    seen.add(k); c = k[2].split("&")
    print("net=%s transports=%s caps=%s %s" % (k + ("VALID" if "VALIDATED" in c and "INTERNET" in c else "NOT_VALIDATED",)))
PY
}
validated=no
for i in $(seq 1 45); do
  C=$(caps)
  if echo "$C" | grep -q " VALID$"; then validated=yes; break; fi
  sleep 1
done
echo "$C" | tee -a $R
grep -E "Active default network|^  *NetworkAgentInfo.*VPN" $OUT/dumpsys-connectivity.txt | cut -c1-400 > $OUT/vpn-nai.txt
grep -m1 "Active default network" $OUT/dumpsys-connectivity.txt | tee -a $R
if [ -z "$C" ]; then bad "no VPN network in dumpsys connectivity"
elif [ $validated = yes ]; then ok "VPN network VALIDATED + INTERNET (dumpsys connectivity)"
else bad "VPN network NOT VALIDATED (dumpsys connectivity)"; fi

tun_bytes() {  # tx+rx of tun0 (/sys statistics are not readable by shell on some images → /proc/net/dev, then ip -s link)
  local v
  v=$(adb shell "cat /proc/net/dev 2>/dev/null" | tr -d '\r' | awk -F'[: ]+' '{for (i = 1; i <= NF; i++) if ($i == "tun0") { print $(i+1) + $(i+9); exit }}')
  [ -z "$v" ] && v=$(adb shell "cat /sys/class/net/tun0/statistics/tx_bytes /sys/class/net/tun0/statistics/rx_bytes 2>/dev/null" | tr -d '\r' | awk 'NF{s+=$1; n++} END{if (n) print s}')
  [ -z "$v" ] && v=$(adb shell "ip -s link show dev tun0 2>/dev/null" | tr -d '\r' | awk '/RX:|TX:/{getline; s+=$1} END{if (s) print s}')
  echo "$v"
}
# exit IP of shell (uid 2000) traffic: same path as the generate_204 requests; must be the tunnel's exit (RAH_VERIFY ip)
VIP=$(adb logcat -d -s RahVPN:I | grep -o "RAH_VERIFY .* ip=[0-9.]*" | tail -1 | grep -o "ip=[0-9.]*" | head -1 | cut -d= -f2)
SIP=$(adb shell '(printf "GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n"; sleep 5) | nc www.cloudflare.com 80' | tr -d '\r' | grep "^ip=" | cut -d= -f2)
echo "shell exit ip=${SIP:-none} tunnel exit ip=${VIP:-none}" | tee -a $R
via=no; [ -n "$SIP" ] && [ "$SIP" = "$VIP" ] && via=yes
g204() {  # host path → HTTP status line
  adb shell "(printf 'GET $2 HTTP/1.1\r\nHost: $1\r\nUser-Agent: rahvpn-ci\r\nConnection: close\r\n\r\n'; sleep 5) | nc $1 80 2>&1" | tr -d '\r' | head -1
}
for hp in "connectivitycheck.gstatic.com /generate_204" "www.google.com /generate_204"; do
  set -- $hp; got=""
  for k in 1 2 3 4 5; do
    b0=$(tun_bytes); st=$(g204 $1 $2); b1=$(tun_bytes)
    echo "  $1$2: '$st' tun0 bytes ${b0:-?} -> ${b1:-?}" >> $R
    if echo "$st" | grep -q " 204"; then got=$st; break; fi
    sleep 2
  done
  grew=no; [ -n "$b0" ] && [ -n "$b1" ] && [ "$b1" -gt "$b0" ] && grew=yes
  if [ -n "$got" ] && { [ $grew = yes ] || [ $via = yes ]; }; then ok "$1$2 → 204 through the tunnel (tun0 bytes ${b0:-?} → ${b1:-?}; shell exit ip = tunnel exit: $via)"
  elif [ -n "$got" ]; then bad "$1$2 → 204 but not shown through the tunnel (tun0 bytes ${b0:-?} → ${b1:-?}, shell ip ${SIP:-none} vs ${VIP:-none})"
  else bad "$1$2 did not return 204 (last: '$st')"; fi
done
if adb shell 'command -v curl' > /dev/null 2>&1 && [ "$(adb shell 'command -v curl' | tr -d '\r')" != "" ]; then
  code=$(adb shell "curl -s -o /dev/null -m 15 -w '%{http_code}' https://www.google.com/generate_204" | tr -d '\r')
  [ "$code" = 204 ] && ok "https://www.google.com/generate_204 → 204" || bad "https://www.google.com/generate_204 → '$code'"
fi
adb logcat -d > $OUT/logcat.txt
ttl=$(grep -c "TransactionTooLargeException" $OUT/logcat.txt)
nmt=$(grep -c "NetworkMonitorManager.*TransactionTooLargeException" $OUT/logcat.txt)
echo "TransactionTooLargeException lines: $ttl (NetworkMonitorManager: $nmt)" | tee -a $R
[ "$nmt" = 0 ] && ok "no NetworkMonitor TransactionTooLargeException" || bad "NetworkMonitor TransactionTooLargeException x$nmt"
c=$(grep -c "vpn-network trace" $OUT/logcat.txt); echo "vpn-network trace (EPERM bind) lines: $c" | tee -a $R
[ "$c" = 0 ] && ok "no EPERM bind to the VPN network" || bad "EPERM bind attempts: $c"
disconnect; sleep 5
echo "fails=$fails" | tee -a $R
if [ "$EXPECT" = fail ]; then
  if [ $validated = no ] && [ -n "$C" ]; then echo "BASELINE: bug reproduced (VPN not validated)" | tee -a $R; exit 0; fi
  echo "BASELINE: bug NOT reproduced" | tee -a $R; exit 1
fi
[ $fails = 0 ]
