#!/usr/bin/env bash
# 0.11.6a (android-debug): repeated connect/disconnect cycles per mode, with and without a slow emulated network
# (emulator console «network delay/speed» ≈ a congested Iranian link). Informational: prints success rate and
# time-to-connect per mode, the failure codes, and engines left after each disconnect. Never fails the job.
# Usage: bash android/ci/cycles.sh APK   (emulator running, adb connected)
set +e
APK="$1"; PKG=com.rahvpn.app; OUT=cycles; mkdir -p $OUT
R=$OUT/cycles.txt; : > $R
engines() { adb shell "ps -A -o PID,PPID,USER,ARGS" | grep -E 'libaether|libpsiphon|librahoutline|libciadpi|libxray|libwarpscout' | grep -v grep; }
adb logcat -G 16M || true
adb install -r "$APK" > $OUT/install.txt 2>&1
adb shell appops set $PKG ACTIVATE_VPN allow
adb shell dumpsys package $PKG | grep -m1 versionName | tee -a $R

# one cycle: $1 mode index, $2 label, $3 max seconds. Prints «label ok|fail seconds codes winner»
cycle() {
  local n=$1 label=$2 max=$3 t0 t res="fail" w="" codes
  adb logcat -c
  # only lines after this marker count (CI 50339828320: a late line of the previous cycle survived «logcat -c» → «ok 1s» with the old winner)
  adb shell log -p i -t RahVPN "RAH_CYCLE_START $PROFILE-$label-$CYC"
  t0=$(date +%s)
  adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode $n > /dev/null
  while :; do
    sleep 1
    t=$(( $(date +%s) - t0 ))
    adb logcat -d -s RahVPN:I | sed -n "/RAH_CYCLE_START $PROFILE-$label-$CYC/,\$p" > $OUT/cur.txt
    if grep -q RAH_CONNECTED $OUT/cur.txt; then res=ok; break; fi
    if grep -q "RAH_FAILED" $OUT/cur.txt; then break; fi
    [ $t -ge $max ] && break
  done
  w=$(grep -o "RAH_CONNECTED method=[^ ]*" $OUT/cur.txt | head -1 | cut -d= -f2)
  codes=$(grep -oE "\[E[0-9]{3}\]" $OUT/cur.txt | sort | uniq -c | awk '{printf "%s×%s ", $2, $1}')
  # 0.11.6a round 2: connected-first — TUN up time (RAH_TUN_UP after_ms) and red no-data state (RAH_NODATA); «ok» stays = data verified
  local tun nd; tun=$(grep -o "RAH_TUN_UP method=[^ ]* after_ms=[0-9]*" $OUT/cur.txt | head -1 | grep -o "[0-9]*$"); nd=$(grep -c RAH_NODATA $OUT/cur.txt)
  adb logcat -d > $OUT/logcat-$label-$CYC.txt
  # trace from the shell (system traffic) while connected
  local tr=""
  if [ $res = ok ]; then tr=$(adb shell 'curl -s -m 15 http://www.cloudflare.com/cdn-cgi/trace 2>/dev/null | grep -E "^(ip|loc)=" | tr "\n" " "'); fi
  adb shell am start -n $PKG/.MainActivity --ez disconnect true > /dev/null
  sleep 6
  local left; left=$(engines | wc -l)
  echo "$PROFILE $label #$CYC: $res ${t}s winner=${w:-none} tun_up_ms=${tun:-none} nodata=$nd codes=[${codes}] sys_trace=[${tr}] engines_left=$left" | tee -a $R
  grep -E "اجرای هم‌زمان|✓|✗|خطا:|موج|RAH_FAILED" $OUT/cur.txt | sed 's/^.*RahVPN *: /    /' | head -40 >> $R
  # every engine must be gone before the next cycle (stale state is one suspected cause of flaky connects)
  if [ "$left" != 0 ]; then engines | sed 's/^/    LEFT: /' >> $R; fi
}

run_profile() {
  PROFILE=$1
  for m in "0 auto 150 3" "2 wireguard 120 2" "3 masque 120 2" "4 psiphon 150 2" "5 gool 120 1" "6 direct 200 2" "7 outline 200 1" "8 hybrid 180 1"; do
    set -- $m
    for CYC in $(seq 1 $4); do cycle $1 $2 $3; done
  done
}

run_profile fast
# slow link: 250-600 ms extra latency each way, ~2 Mbit/s. CI 50339828320: «adb emu network delay» had no visible effect
# (slow == fast times), so also try netem inside the (rootable google_apis) emulator and record the RTT actually seen.
rtt() { adb shell "ping -c 3 -W 3 1.1.1.1 2>&1 | tail -1"; }
echo "rtt before shaping: $(rtt)" | tee -a $R
adb emu network delay 250:600; adb emu network speed 2000:2000
for dev in eth0 wlan0 radio0; do adb shell "su 0 tc qdisc replace dev $dev root netem delay 400ms 150ms rate 2mbit" 2>&1 | head -1 | sed "s/^/tc $dev: /" | tee -a $R; done
echo "rtt after shaping: $(rtt)" | tee -a $R
run_profile slow
adb emu network delay none; adb emu network speed full
for dev in eth0 wlan0 radio0; do adb shell "su 0 tc qdisc del dev $dev root" > /dev/null 2>&1; done

echo "== summary (mode: ok/total, connect seconds of the ok ones)" | tee -a $R
for p in fast slow; do
  grep "^$p " $R | awk -v p=$p '{split($2,a," "); m=$2; ok=($4=="ok"); tot[m]++; if(ok){n[m]++; s[m]=s[m] " " $5}} END {for (m in tot) printf "%s %s: %d/%d [%s ]\n", p, m, n[m], tot[m], s[m]}' | sort | tee -a $R
done
exit 0
