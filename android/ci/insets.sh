#!/usr/bin/env bash
# 0.11.10 (targetSdk 36): runs on an API 36 emulator (and API 30 for comparison). Android 15/16 draw a targetSdk-36 app edge-to-edge
# and Android 16 ignores the old opt-out, so:
#   1) each screen logs RAH_INSETS (EdgeToEdge.report): the first row must start below the status bar and the last row must end above
#      the navigation bar (clear=true) — main screen and the split-tunnel screen; screenshots kept;
#   2) the VPN service starts as a specialUse foreground service on this API level (no ForegroundServiceTypeException / FATAL), and
#      Auto connects (RAH_CONNECTED, informational: the CI network decides how fast);
#   3) no «CLEARTEXT communication … not permitted» from the network security config.
# Usage: bash android/ci/insets.sh APK   (exit 1 = fail)
set -x
APK="$1"; PKG=com.rahvpn.app; OUT=insets; mkdir -p $OUT; R=$OUT/result.txt; : > $R
SDK=$(adb shell getprop ro.build.version.sdk | tr -d '\r'); echo "device sdk=$SDK" | tee -a $R
adb logcat -G 16M || true
adb install -r "$APK" 2>&1 | tee $OUT/install.txt
adb shell appops set $PKG ACTIVATE_VPN allow
[ "$SDK" -ge 33 ] && adb shell pm grant $PKG android.permission.POST_NOTIFICATIONS
adb logcat -c
fail=0

line() { adb logcat -d -s RahVPN:I | grep "RAH_INSETS where=$1" | tail -1; }
check() { # $1 = where
  local l=""; for i in $(seq 1 15); do sleep 2; l=$(line $1); [ -n "$l" ] && break; done
  echo "$1: ${l:-no RAH_INSETS line}" | tee -a $R
  echo "$l" | grep -q "clear=true" || { echo "FAIL: $1 screen content under the system bars (or no RAH_INSETS)"; fail=1; }
}

adb shell am start -n $PKG/.MainActivity --ei mode 0
check main; adb exec-out screencap -p > $OUT/main-sdk$SDK.png
adb shell am start -n $PKG/.MainActivity --ez open_split true
check split; adb exec-out screencap -p > $OUT/split-sdk$SDK.png
adb shell input keyevent 4; sleep 2

# VPN service as a foreground service (specialUse) on this API level, Auto mode
adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode 0
ok=0
for i in $(seq 1 90); do sleep 2; if adb logcat -d -s RahVPN:I | grep -q RAH_CONNECTED; then ok=1; break; fi; done
adb logcat -d > $OUT/logcat.txt
adb shell dumpsys activity services $PKG > $OUT/services.txt 2>&1
grep -E "isForeground=true|foregroundServiceType" $OUT/services.txt | head -5 | sed 's/^/  /' | tee -a $R
echo "AUTO_CONNECTED=$ok (informational)" | tee -a $R
adb exec-out screencap -p > $OUT/connected-sdk$SDK.png
if grep -E "ForegroundServiceTypeException|MissingForegroundServiceTypeException|ForegroundServiceStartNotAllowed|InvalidForegroundServiceTypeException" $OUT/logcat.txt; then
  echo "FAIL: foreground service type rejected on sdk $SDK"; fail=1; fi
if grep -E "FATAL EXCEPTION" -A3 $OUT/logcat.txt | grep -q "$PKG\|com.rahvpn"; then echo "FAIL: app crashed"; grep -A12 "FATAL EXCEPTION" $OUT/logcat.txt | head -30; fail=1; fi
if grep -q "CLEARTEXT communication" $OUT/logcat.txt; then echo "FAIL: cleartext refused by the network security config"; grep "CLEARTEXT" $OUT/logcat.txt | head -3; fail=1; fi
grep -q "how=direct trace via VPN network" $OUT/logcat.txt && echo "TRACE_OVER_VPN_NETWORK=1 (http://www.cloudflare.com allowed by the NSC)" | tee -a $R
adb shell am start -n $PKG/.MainActivity --ez disconnect true; sleep 4
echo "INSETS_FAIL=$fail" | tee -a $R
exit $fail
