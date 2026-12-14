#!/usr/bin/env bash
# Emulator smoke test: install, grant VPN consent via appops, Auto connect, verify system traffic exits via the winner,
# disconnect (no engine processes may survive), reconnect Auto (verify again), split tunnel (sites bypass / sites only /
# app bypass / app only, each applied while connected -> automatic reconnect), then Psiphon mode with a region (informational).
set -x
APK="$1"; PKG=com.rahvpn.app; OUT=smoke; mkdir -p $OUT
# shell (uid 2000) traffic goes through the VPN, unlike the app itself (excluded so aether doesn't loop)
TRACE_CMD='if command -v curl >/dev/null; then curl -s -m 20 http://www.cloudflare.com/cdn-cgi/trace; else (printf "GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n"; sleep 12) | nc www.cloudflare.com 80; fi; echo "rc=$?"'
engines() { adb shell "ps -A -o PID,PPID,USER,ARGS" | grep -E 'libaether|libpsiphon|librahoutline' | grep -v grep; }
R=$OUT/result.txt; : > $R

# wait for RAH_CONNECTED, print seconds taken; $1 = max seconds
wait_connected() {
  local t0=$(date +%s)
  for i in $(seq 1 $(( $1 / 2 ))); do
    sleep 2
    if adb logcat -d -s RahVPN:I | grep -q RAH_CONNECTED; then echo $(( $(date +%s) - t0 )); return 0; fi
  done
  echo -1; return 1
}
# trace through the tunnel from the shell; $1 = output file
trace_to() { for t in 1 2 3; do adb shell "$TRACE_CMD" > "$1" 2>&1; grep -q "^ip=" "$1" && break; sleep 3; done; }
# plain-text IP from api.ipify.org (the split tests use ipify.org as the "selected site", cloudflare trace as the "other site")
IPIFY_CMD='if command -v curl >/dev/null; then curl -s -m 20 http://api.ipify.org; else (printf "GET / HTTP/1.1\r\nHost: api.ipify.org\r\nConnection: close\r\n\r\n"; sleep 10) | nc api.ipify.org 80; fi; echo; echo "rc=$?"'
ipify_to() { for t in 1 2 3; do adb shell "$IPIFY_CMD" > "$1" 2>&1; grep -qE '^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+' "$1" && break; sleep 3; done; }
ipifyof() { grep -oE '^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+' "$1" | tail -1; }
# set split via the DUMP-guarded test receiver (same save path as the settings screen: save + reconnect if connected)
split_set() { adb shell am broadcast -n $PKG/.TestHook -a com.rahvpn.app.TEST_SPLIT "$@" | tee -a $OUT/split-broadcasts.txt; }
ipof() { grep "^ip=" "$1" | cut -d= -f2 | tr -d '\r'; }
locof() { grep "^loc=" "$1" | cut -d= -f2 | tr -d '\r'; }

adb logcat -G 16M || true
adb install -r "$APK" 2>&1 | tee $OUT/install.txt
adb shell dumpsys package $PKG | grep -E "versionName|versionCode" | tee $OUT/version.txt
adb shell appops set $PKG ACTIVATE_VPN allow
adb shell appops get $PKG ACTIVATE_VPN | tee $OUT/appops.txt
adb shell "$TRACE_CMD" > $OUT/trace-before.txt 2>&1
BEFORE_IP=$(ipof $OUT/trace-before.txt)
ipify_to $OUT/ipify-before.txt
IPIFY_BEFORE=$(ipifyof $OUT/ipify-before.txt)
echo "direct (no VPN): cloudflare_ip=$BEFORE_IP ipify_ip=$IPIFY_BEFORE" | tee -a $R

# main screen (idle)
adb shell am start -n $PKG/.MainActivity --ei mode 0
sleep 4; adb exec-out screencap -p > $OUT/screen-main.png

# ---------- v0.10.6 notifications (bell): local test configs via the DUMP-guarded test receiver ----------
NJSON='{ "announcement": { "id": "a-test", "title": "اعلان قدیمی (announcement)", "message": "قالب قدیمی هم یک اعلان حساب می‌شود." },
  "notifications": [
    { "id": "n1", "title": "سرورهای جدید", "message": "سرورهای تازه اضافه شد.", "date": "2026-12-10" },
    { "id": "n2", "title": "نسخهٔ 0.10.6", "message": "اتصال پایدارتر و بخش اعلان‌ها. متن با [کروشه] و {آکولاد}.", "url": "https://github.com/godplayerat-debug/RahVPN/releases", "date": "2026-12-14" },
    { "id": "n3", "title": "کانال تلگرام", "message": "اخبار را در کانال تلگرام ببینید.", "url": "https://t.me/rahvpnconnect", "date": "2026-12-12" } ] }'
NB64=$(printf '%s' "$NJSON" | base64 -w0)
adb logcat -c
adb shell am broadcast -n $PKG/.TestHook -a com.rahvpn.app.TEST_NOTIFS --es json_b64 "$NB64" --ez reset_seen true | tee $OUT/notif-broadcast.txt
sleep 2; adb shell am start -n $PKG/.MainActivity
sleep 3; adb exec-out screencap -p > $OUT/screen-notif-1-unread.png
adb shell am start -n $PKG/.MainActivity --ez open_notifs true
sleep 3; adb exec-out screencap -p > $OUT/screen-notif-2-list.png
adb shell uiautomator dump /sdcard/ui-notif.xml >/dev/null 2>&1; adb shell cat /sdcard/ui-notif.xml > $OUT/ui-notif.xml 2>/dev/null
adb shell input keyevent 4; sleep 2
adb exec-out screencap -p > $OUT/screen-notif-3-read.png
adb logcat -d -s RahVPN:I | grep RAH_NOTIFS | tee $OUT/notif-log.txt
NSET=$(grep -o 'RAH_NOTIFS_SET count=[0-9]* unread=[0-9]*' $OUT/notif-log.txt | tail -1)
NLAST=$(grep -o 'RAH_NOTIFS unread=[0-9]*' $OUT/notif-log.txt | tail -1)
NLIST=0; for t in 'نسخهٔ 0.10.6' 'کانال تلگرام' 'سرورهای جدید' 'اعلان قدیمی (announcement)'; do grep -q "$t" $OUT/ui-notif.xml && NLIST=$((NLIST+1)); done
NBADGE4=$(grep -c 'RAH_NOTIFS unread=4' $OUT/notif-log.txt)
NOTIF_OK=0; [ "$NSET" = "RAH_NOTIFS_SET count=4 unread=4" ] && [ "$NBADGE4" -ge 1 ] && [ "$NLAST" = "RAH_NOTIFS unread=0" ] && [ "$NLIST" = 4 ] && NOTIF_OK=1
echo "notifications: set='$NSET' badge4_seen=$NBADGE4 last='$NLAST' list_items_found=$NLIST NOTIF_OK=$NOTIF_OK" | tee -a $R

# ---------- pass 1: Auto ----------
adb logcat -c
adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode 0
sleep 3; adb exec-out screencap -p > $OUT/screen-start.png
T1=$(wait_connected 150); ok=$([ "$T1" -ge 0 ] && echo 1 || echo 0)
sleep 4
adb exec-out screencap -p > $OUT/screen.png
engines > $OUT/engines-connected.txt
trace_to $OUT/trace-after.txt
adb logcat -d > $OUT/logcat.txt
adb logcat -d -s RahVPN:* > $OUT/rahvpn-log.txt
WIN=$(grep -o "RAH_CONNECTED .*" $OUT/rahvpn-log.txt | head -1)
WIN_IP=$(echo "$WIN" | grep -o "ip=[^ ]*" | cut -d= -f2); WIN_M=$(echo "$WIN" | grep -o "method=[^ ]*" | cut -d= -f2)
AFTER_IP=$(ipof $OUT/trace-after.txt)
echo "auto: connected_in_app=$ok connect_s=$T1 winner=$WIN_M winner_ip=$WIN_IP before_ip=$BEFORE_IP after_ip=$AFTER_IP after_loc=$(locof $OUT/trace-after.txt)" | tee -a $R
grep -E "اجرای هم‌زمان|✓|✗|ثانیه —|برنده|RAH_" $OUT/rahvpn-log.txt | sed 's/^/  /' | tee -a $R
if [ -n "$AFTER_IP" ] && [ "$AFTER_IP" = "$WIN_IP" ] && [ "$AFTER_IP" != "$BEFORE_IP" ]; then echo "TUNNEL_VERIFIED (system traffic exits via winner $WIN_IP)" | tee -a $R; else echo "TUNNEL_NOT_VERIFIED" | tee -a $R; fi
echo "engines while connected: $(wc -l < $OUT/engines-connected.txt)" | tee -a $R

# ---------- disconnect: every engine must be gone ----------
adb shell am start -n $PKG/.MainActivity --ez disconnect true
sleep 8
engines > $OUT/engines-after-disconnect.txt
NLEFT=$(wc -l < $OUT/engines-after-disconnect.txt)
echo "engines after disconnect: $NLEFT" | tee -a $R
cat $OUT/engines-after-disconnect.txt | tee -a $R

# ---------- pass 2: reconnect Auto ----------
adb logcat -c
adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode 0
T2=$(wait_connected 150); rok=$([ "$T2" -ge 0 ] && echo 1 || echo 0)
sleep 4
trace_to $OUT/trace-reconnect.txt
adb logcat -d > $OUT/logcat-reconnect.txt
RW=$(grep -o "RAH_CONNECTED .*" $OUT/logcat-reconnect.txt | head -1)
R_IP=$(echo "$RW" | grep -o "ip=[^ ]*" | cut -d= -f2); R_M=$(echo "$RW" | grep -o "method=[^ ]*" | cut -d= -f2)
R_AFTER=$(ipof $OUT/trace-reconnect.txt)
echo "reconnect: connected_in_app=$rok connect_s=$T2 winner=$R_M winner_ip=$R_IP after_ip=$R_AFTER after_loc=$(locof $OUT/trace-reconnect.txt)" | tee -a $R
grep " RahVPN" $OUT/logcat-reconnect.txt | grep -E "RAH_|✓|✗" | sed 's/^/  /' | tee -a $R
if [ -n "$R_AFTER" ] && [ "$R_AFTER" = "$R_IP" ] && [ "$R_AFTER" != "$BEFORE_IP" ]; then echo "RECONNECT_VERIFIED ($R_IP)" | tee -a $R; else echo "RECONNECT_NOT_VERIFIED" | tee -a $R; fi

# ---------- split tunnel: each setting is applied while connected (=> automatic reconnect) ----------
# $1 = label, rest = broadcast extras. Sets CUR_WIN (winner ip after reconnect), CF (cloudflare trace ip), IPF (ipify ip), SOK
split_pass() {
  local label=$1; shift
  adb logcat -c
  split_set "$@"
  local t; t=$(wait_connected 150); SOK=$([ "$t" -ge 0 ] && echo 1 || echo 0)
  sleep 4
  adb logcat -d > $OUT/logcat-split-$label.txt
  CUR_WIN=$(grep -o "RAH_CONNECTED .*" $OUT/logcat-split-$label.txt | head -1 | grep -o "ip=[^ ]*" | cut -d= -f2)
  trace_to $OUT/trace-split-$label.txt; ipify_to $OUT/ipify-split-$label.txt
  CF=$(ipof $OUT/trace-split-$label.txt); IPF=$(ipifyof $OUT/ipify-split-$label.txt)
  echo "split[$label]: reconnected=$SOK connect_s=$t winner_ip=$CUR_WIN cloudflare_ip=$CF ipify_ip=$IPF" | tee -a $R
  grep " RahVPN" $OUT/logcat-split-$label.txt | grep -E "RAH_SPLIT|RAH_VERIFY|RAH_CONNECTED|جداسازی" | sed 's/^/  /' | tee -a $R
}
# 1) sites bypass: ipify.org direct, everything else via tunnel
split_pass sites-bypass --es split_mode bypass --es split_domains ipify.org
if [ "$SOK" = 1 ] && [ -n "$CF" ] && [ "$CF" = "$CUR_WIN" ] && [ "$CF" != "$BEFORE_IP" ] && [ -n "$IPF" ] && [ "$IPF" = "$IPIFY_BEFORE" ]; then echo "SPLIT_SITES_BYPASS_VERIFIED" | tee -a $R; else echo "SPLIT_SITES_BYPASS_NOT_VERIFIED" | tee -a $R; fi
# 2) sites only: only ipify.org via tunnel, everything else direct
split_pass sites-only --es split_mode only --es split_domains ipify.org
if [ "$SOK" = 1 ] && [ -n "$IPF" ] && [ "$IPF" = "$CUR_WIN" ] && [ "$IPF" != "$IPIFY_BEFORE" ] && [ -n "$CF" ] && [ "$CF" = "$BEFORE_IP" ]; then echo "SPLIT_SITES_ONLY_VERIFIED" | tee -a $R; else echo "SPLIT_SITES_ONLY_NOT_VERIFIED" | tee -a $R; fi
# 3) app bypass: adb shell (uid 2000 = com.android.shell) goes direct while the VPN stays up and verified
split_pass app-bypass --es split_mode bypass --es split_apps com.android.shell
if [ "$SOK" = 1 ] && [ -n "$CUR_WIN" ] && [ -n "$CF" ] && [ "$CF" = "$BEFORE_IP" ] && [ "$CF" != "$CUR_WIN" ]; then echo "SPLIT_APP_BYPASS_VERIFIED" | tee -a $R; else echo "SPLIT_APP_BYPASS_NOT_VERIFIED" | tee -a $R; fi
# 4) app only: only adb shell goes through the tunnel
split_pass app-only --es split_mode only --es split_apps com.android.shell
if [ "$SOK" = 1 ] && [ -n "$CF" ] && [ "$CF" = "$CUR_WIN" ] && [ "$CF" != "$BEFORE_IP" ]; then echo "SPLIT_APP_ONLY_VERIFIED" | tee -a $R; else echo "SPLIT_APP_ONLY_NOT_VERIFIED" | tee -a $R; fi
# clear -> back to full tunnel
split_pass cleared --ez clear true
if [ "$SOK" = 1 ] && [ -n "$CF" ] && [ "$CF" = "$CUR_WIN" ] && [ "$CF" != "$BEFORE_IP" ]; then echo "SPLIT_CLEARED_FULL_TUNNEL_VERIFIED" | tee -a $R; else echo "SPLIT_CLEARED_FULL_TUNNEL_NOT_VERIFIED" | tee -a $R; fi

adb shell am start -n $PKG/.MainActivity --ez disconnect true
sleep 8

# ---------- pass 3 (informational): Psiphon mode, region DE ----------
adb logcat -c
adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode 4 --es region DE
sleep 3; adb exec-out screencap -p > $OUT/screen-psiphon-mode.png
T3=$(wait_connected 160); pok=$([ "$T3" -ge 0 ] && echo 1 || echo 0)
sleep 4
adb exec-out screencap -p > $OUT/screen-psiphon.png
trace_to $OUT/trace-psiphon.txt
adb logcat -d > $OUT/logcat-psiphon.txt
P=$(grep -o "RAH_CONNECTED .*" $OUT/logcat-psiphon.txt | head -1)
P_WIN=$(echo "$P" | grep -o "ip=[^ ]*" | cut -d= -f2); P_AFTER=$(ipof $OUT/trace-psiphon.txt)
echo "psiphon(DE): connected_in_app=$pok connect_s=$T3 $P after_ip=$P_AFTER after_loc=$(locof $OUT/trace-psiphon.txt)" | tee -a $R
grep " RahVPN" $OUT/logcat-psiphon.txt | grep -E "اجرای هم‌زمان|کشور|RAH_|✓|✗" | sed 's/^/  /' | tee -a $R
adb shell "run-as $PKG sh -c 'head -1 files/logs/aether-psiphon.log'" 2>&1 | sed 's/^/  psiphon argv: /' | tee -a $R
if [ -n "$P_AFTER" ] && [ "$P_AFTER" = "$P_WIN" ] && [ "$P_AFTER" != "$BEFORE_IP" ]; then echo "PSIPHON_TUNNEL_VERIFIED ($P_WIN)" | tee -a $R; else echo "PSIPHON_TUNNEL_NOT_VERIFIED" | tee -a $R; fi
adb shell am start -n $PKG/.MainActivity --ez disconnect true
sleep 8

# ---------- pass 4 (v0.11.0): Outline mode (5). The emulator has no IPv6, so the engine runs its DNS/TLS strategies
# directly (IP does not change) — verified by the app's engine connection counter (RAH_VERIFY) and a trace through the VPN.
adb logcat -c
adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode 5
sleep 3; adb exec-out screencap -p > $OUT/screen-outline-mode.png
T4=$(wait_connected 150); ook=$([ "$T4" -ge 0 ] && echo 1 || echo 0)
sleep 4
adb exec-out screencap -p > $OUT/screen-outline.png
engines > $OUT/engines-outline.txt
trace_to $OUT/trace-outline.txt
adb logcat -d > $OUT/logcat-outline.txt
O=$(grep -o "RAH_CONNECTED .*" $OUT/logcat-outline.txt | head -1)
echo "outline: connected_in_app=$ook connect_s=$T4 $O after_ip=$(ipof $OUT/trace-outline.txt) engines=$(grep -c librahoutline $OUT/engines-outline.txt)" | tee -a $R
grep " RahVPN" $OUT/logcat-outline.txt | grep -E "اجرای هم‌زمان|Outline|RAH_|✓|✗|⚠" | sed 's/^/  /' | tee -a $R
adb shell "run-as $PKG sh -c 'grep -E \"RAH_|selected\" files/logs/outline.log'" 2>&1 | sed 's/^/  outline.log: /' | tee -a $R
if [ "$ook" = 1 ] && grep -q "RAH_VERIFY" $OUT/logcat-outline.txt && grep -q "method=outline" $OUT/logcat-outline.txt && [ -n "$(ipof $OUT/trace-outline.txt)" ]; then echo "OUTLINE_TUNNEL_VERIFIED" | tee -a $R; else echo "OUTLINE_TUNNEL_NOT_VERIFIED" | tee -a $R; fi
adb shell am start -n $PKG/.MainActivity --ez disconnect true
sleep 8
engines > $OUT/engines-final.txt
echo "engines after final disconnect: $(wc -l < $OUT/engines-final.txt)" | tee -a $R
adb shell "run-as $PKG sh -c 'for f in files/logs/*.log; do echo == \$f; tail -40 \$f; done'" > $OUT/aether-logs.txt 2>&1

# ---------- screenshots: split settings (apps tab, sites tab), gear menu, main screen with split summary ----------
split_set --es split_mode bypass --es split_apps com.android.settings,com.android.shell --es split_domains aparat.com,digikala.com,ac.ir
adb shell am start -n $PKG/.MainActivity --ei mode 0
sleep 3; adb exec-out screencap -p > $OUT/screen-main-split.png
adb shell am start -n $PKG/.MainActivity --ez show_menu true
sleep 3; adb exec-out screencap -p > $OUT/screen-gear-menu.png
adb shell input keyevent 4; sleep 1
adb shell am start -n $PKG/.MainActivity --ez open_split true
sleep 5; adb exec-out screencap -p > $OUT/screen-split-apps.png
adb shell input keyevent 4; sleep 2
adb shell am start -n $PKG/.MainActivity --ez open_split true --es tab sites
sleep 4; adb exec-out screencap -p > $OUT/screen-split-sites.png
adb shell input keyevent 4; sleep 2
adb shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1; adb shell cat /sdcard/ui.xml > $OUT/ui-last.xml 2>/dev/null
split_set --ez clear true
adb shell am start -n $PKG/.MainActivity --ei mode 0
sleep 2

fail=0
[ "$ok" = 1 ] || { echo "FAIL: auto did not connect"; fail=1; }
grep -q "^TUNNEL_VERIFIED" $R || { echo "FAIL: tunnel not verified"; fail=1; }
[ "$NLEFT" = 0 ] || { echo "FAIL: engines survived disconnect"; fail=1; }
[ "$rok" = 1 ] || { echo "FAIL: reconnect did not connect"; fail=1; }
grep -q "^RECONNECT_VERIFIED" $R || { echo "FAIL: reconnect tunnel not verified"; fail=1; }
for g in SPLIT_SITES_BYPASS SPLIT_SITES_ONLY SPLIT_APP_BYPASS SPLIT_APP_ONLY SPLIT_CLEARED_FULL_TUNNEL; do
  grep -q "^${g}_VERIFIED" $R || { echo "FAIL: $g not verified"; fail=1; }
done
[ "$NOTIF_OK" = 1 ] || { echo "FAIL: notifications bell/list"; fail=1; }
grep -q "^OUTLINE_TUNNEL_VERIFIED" $R || { echo "FAIL: outline mode not verified"; fail=1; }
[ "$(grep -c librahoutline $OUT/engines-final.txt)" = 0 ] || { echo "FAIL: outline engine survived disconnect"; fail=1; }
echo "SMOKE_FAIL=$fail" | tee -a $R
exit $fail
