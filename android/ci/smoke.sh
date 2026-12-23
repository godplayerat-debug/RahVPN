#!/usr/bin/env bash
# Emulator smoke test: install, grant VPN consent via appops, Auto connect, verify system traffic exits via the winner,
# disconnect (no engine processes may survive), reconnect Auto (verify again), split tunnel (sites bypass / sites only /
# app bypass / app only, each applied while connected -> automatic reconnect), then Psiphon mode with a region and
# v0.11.0 Gool / Direct (ByeDPI) / Outline / Hybrid (informational, one pass each).
# 0.11.9: run on the DEBUG universal APK (CI artifact RahVPN-Android-debug-apk-ci-only): the DUMP-guarded TestHook used below
# exists only in debug builds; release APKs no longer ship it (Play Protect), android/ci/apkmanifest.py checks both.
set -x
APK="$1"; PKG=com.rahvpn.app; OUT=smoke; mkdir -p $OUT
# shell (uid 2000) traffic goes through the VPN, unlike the app itself (excluded so aether doesn't loop)
TRACE_CMD='if command -v curl >/dev/null; then curl -s -m 20 http://www.cloudflare.com/cdn-cgi/trace; else (printf "GET /cdn-cgi/trace HTTP/1.1\r\nHost: www.cloudflare.com\r\nConnection: close\r\n\r\n"; sleep 12) | nc www.cloudflare.com 80; fi; echo "rc=$?"'
engines() { adb shell "ps -A -o PID,PPID,USER,ARGS" | grep -E 'libaether|libpsiphon|librahoutline|libciadpi' | grep -v grep; }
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
# same_exit A B: A is the tunnel exit B. Cloudflare WARP gives each new flow its own egress from its 104.28.0.0/16 pool
# (seen in CI: winner 104.28.196.78 vs ipify 104.28.196.77 on one WARP connection; 104.28.195.105 vs 104.28.227.106 in run
# 51316623417), so two WARP exits (104.28.x.y) match; every other exit must be equal. Both must be non-empty.
same_exit() { [ -n "$1" ] && [ -n "$2" ] || return 1; [ "$1" = "$2" ] && return 0
  case "$1/$2" in 104.28.*/104.28.*) return 0 ;; *) return 1 ;; esac; }
# self-check (fails the smoke at once if the exit comparison is ever loosened or broken)
same_exit 104.28.196.77 104.28.196.78 && same_exit 104.28.195.105 104.28.227.106 && same_exit 40.88.15.195 40.88.15.195 \
  && ! same_exit 40.88.15.195 40.88.15.196 && ! same_exit 40.88.15.195 104.28.1.1 && ! same_exit 104.28.1.1 40.88.15.195 \
  && ! same_exit "" 104.28.1.1 && ! same_exit 104.28.1.1 "" && ! same_exit "" "" || { echo "SMOKE_SELFTEST_FAIL: same_exit"; exit 1; }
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
# v0.11 neon UI: settings and log pages (bottom navigation), then back to home
adb shell am start -n $PKG/.MainActivity --ei page 2
sleep 2; adb exec-out screencap -p > $OUT/screen-settings.png
adb shell am start -n $PKG/.MainActivity --ei page 1
sleep 2; adb exec-out screencap -p > $OUT/screen-log.png
adb shell am start -n $PKG/.MainActivity --ei page 0
sleep 2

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
if [ -n "$AFTER_IP" ] && same_exit "$AFTER_IP" "$WIN_IP" && [ "$AFTER_IP" != "$BEFORE_IP" ]; then echo "TUNNEL_VERIFIED (system traffic exits via winner $WIN_IP)" | tee -a $R; else echo "TUNNEL_NOT_VERIFIED" | tee -a $R; fi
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
if [ -n "$R_AFTER" ] && same_exit "$R_AFTER" "$R_IP" && [ "$R_AFTER" != "$BEFORE_IP" ]; then echo "RECONNECT_VERIFIED ($R_IP)" | tee -a $R; else echo "RECONNECT_NOT_VERIFIED" | tee -a $R; fi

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
if [ "$SOK" = 1 ] && [ -n "$CF" ] && same_exit "$CF" "$CUR_WIN" && [ "$CF" != "$BEFORE_IP" ] && [ -n "$IPF" ] && [ "$IPF" = "$IPIFY_BEFORE" ]; then echo "SPLIT_SITES_BYPASS_VERIFIED" | tee -a $R; else echo "SPLIT_SITES_BYPASS_NOT_VERIFIED" | tee -a $R; fi
# 2) sites only: only ipify.org via tunnel, everything else direct
split_pass sites-only --es split_mode only --es split_domains ipify.org
if [ "$SOK" = 1 ] && [ -n "$IPF" ] && same_exit "$IPF" "$CUR_WIN" && [ "$IPF" != "$IPIFY_BEFORE" ] && [ -n "$CF" ] && [ "$CF" = "$BEFORE_IP" ]; then echo "SPLIT_SITES_ONLY_VERIFIED" | tee -a $R; else echo "SPLIT_SITES_ONLY_NOT_VERIFIED" | tee -a $R; fi
# 3) app bypass: adb shell (uid 2000 = com.android.shell) goes direct while the VPN stays up and verified
split_pass app-bypass --es split_mode bypass --es split_apps com.android.shell
if [ "$SOK" = 1 ] && [ -n "$CUR_WIN" ] && [ -n "$CF" ] && [ "$CF" = "$BEFORE_IP" ] && ! same_exit "$CF" "$CUR_WIN"; then echo "SPLIT_APP_BYPASS_VERIFIED" | tee -a $R; else echo "SPLIT_APP_BYPASS_NOT_VERIFIED" | tee -a $R; fi
# 4) app only: only adb shell goes through the tunnel
split_pass app-only --es split_mode only --es split_apps com.android.shell
if [ "$SOK" = 1 ] && [ -n "$CF" ] && same_exit "$CF" "$CUR_WIN" && [ "$CF" != "$BEFORE_IP" ]; then echo "SPLIT_APP_ONLY_VERIFIED" | tee -a $R; else echo "SPLIT_APP_ONLY_NOT_VERIFIED" | tee -a $R; fi
# clear -> back to full tunnel
split_pass cleared --ez clear true
if [ "$SOK" = 1 ] && [ -n "$CF" ] && same_exit "$CF" "$CUR_WIN" && [ "$CF" != "$BEFORE_IP" ]; then echo "SPLIT_CLEARED_FULL_TUNNEL_VERIFIED" | tee -a $R; else echo "SPLIT_CLEARED_FULL_TUNNEL_NOT_VERIFIED" | tee -a $R; fi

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
engines > $OUT/engines-final.txt
echo "engines after final disconnect: $(wc -l < $OUT/engines-final.txt)" | tee -a $R
# ---------- v0.11.0 (informational): Gool=5, Direct=6, Outline=7, Hybrid=8 — connect, exit via cloudflare trace, disconnect, no engine left ----------
# $1 = mode index, $2 = label, $3 = max seconds to wait for RAH_CONNECTED
mode_pass() {
  local n=$1 label=$2 max=$3
  adb logcat -c
  adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode $n
  local t; t=$(wait_connected $max); local mok=$([ "$t" -ge 0 ] && echo 1 || echo 0)
  sleep 4
  adb exec-out screencap -p > $OUT/screen-$label.png
  # home scrolled down: speed / ping / exit / uptime cards while connected
  adb shell input swipe 160 520 160 100 400; sleep 2
  adb exec-out screencap -p > $OUT/screen-$label-stats.png
  adb shell input swipe 160 150 160 600 400; sleep 1
  trace_to $OUT/trace-$label.txt
  adb logcat -d > $OUT/logcat-$label.txt
  local w; w=$(grep -o "RAH_CONNECTED .*" $OUT/logcat-$label.txt | head -1)
  local wip; wip=$(echo "$w" | grep -o "ip=[^ ]*" | cut -d= -f2); local aip; aip=$(ipof $OUT/trace-$label.txt)
  echo "$label(mode $n): connected_in_app=$mok connect_s=$t $w after_ip=$aip after_loc=$(locof $OUT/trace-$label.txt)" | tee -a $R
  grep " RahVPN" $OUT/logcat-$label.txt | grep -E "اجرای هم‌زمان|Outline:|اتصال مستقیم|Hybrid|RAH_|✓|✗|⚠|E1[0-9][0-9]|برنده|مسیرهای" | sed 's/^/  /' | tee -a $R
  engines > $OUT/engines-$label-connected.txt
  echo "  engines while connected: $(wc -l < $OUT/engines-$label-connected.txt) ($(awk '{print $4}' $OUT/engines-$label-connected.txt | xargs -n1 basename 2>/dev/null | sort | uniq -c | xargs))" | tee -a $R
  if [ "$mok" = 1 ] && [ -n "$aip" ]; then
    if [ "$label" = hybrid ]; then echo "${label^^}_TRAFFIC_VERIFIED (exit $aip; per-service route, direct may show the runner IP)" | tee -a $R
    # 0.11.6a: «اتصال مستقیم» = direct-pure (بدون سرور): خروجی همان IP خود اینترنت (runner) است
    elif [ "$label" = direct ] && [ "$aip" = "$wip" ] && echo "$w" | grep -q "method=direct-pure"; then echo "${label^^}_PURE_VERIFIED (serverless, exit = own IP $aip)" | tee -a $R
    elif [ "$aip" = "$wip" ] && [ "$aip" != "$BEFORE_IP" ]; then echo "${label^^}_TUNNEL_VERIFIED ($aip)" | tee -a $R
    else echo "${label^^}_TUNNEL_NOT_VERIFIED" | tee -a $R; fi
  else echo "${label^^}_NOT_CONNECTED" | tee -a $R; fi
  adb shell am start -n $PKG/.MainActivity --ez disconnect true
  sleep 9
  engines > $OUT/engines-$label-after.txt
  echo "  engines after disconnect: $(wc -l < $OUT/engines-$label-after.txt)" | tee -a $R
  cat $OUT/engines-$label-after.txt | sed 's/^/  left: /' | tee -a $R
}
mode_pass 5 gool 120
mode_pass 6 direct 220
mode_pass 7 outline 220
mode_pass 8 hybrid 200
adb shell am start -n $PKG/.MainActivity --ei mode 7
sleep 3; adb exec-out screencap -p > $OUT/screen-outline-options.png
adb shell am start -n $PKG/.MainActivity --ei mode 0
sleep 2
# ---------- v0.11.0: cancel while connecting (E501) — every engine must be gone ----------
adb logcat -c
adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode 0
sleep 6
adb shell am start -n $PKG/.MainActivity --ez disconnect true
sleep 8
adb logcat -d -s RahVPN:* > $OUT/logcat-cancel.txt
engines > $OUT/engines-cancel.txt
CANCEL_OK=0; grep -q "E501" $OUT/logcat-cancel.txt && [ "$(wc -l < $OUT/engines-cancel.txt)" = 0 ] && CANCEL_OK=1
echo "cancel: E501_logged=$(grep -c E501 $OUT/logcat-cancel.txt) engines_left=$(wc -l < $OUT/engines-cancel.txt) CANCEL_OK=$CANCEL_OK" | tee -a $R

# ---------- watchdog — winner engine killed while connected (WireGuard) => E303, engine restarted, tunnel kept (0.11.6a; was: tunnel closed) ----------
adb logcat -c
adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode 2
TW=$(wait_connected 120)
WD_OK=0
if [ "$TW" -ge 0 ]; then
  sleep 3
  # 0.12.2 (same fix as the abandoned 0.12.1 branch, CI 51085627706 / 51152985587): WireGuard runs on the BPB xray engine (libxray.so)
  # whenever this network's BPB cache has endpoints (an earlier connect of this smoke run scanned them) — the winner is either engine
  WPID=$(adb shell "ps -A -o PID,ARGS" | grep -E 'libaether|libxray' | grep -v grep | awk '{print $1}' | head -1)
  adb shell "su 0 kill -9 $WPID" 2>&1 | tee -a $OUT/watchdog-kill.txt
  sleep 12
  adb logcat -d -s RahVpn:* RahVPN:* > $OUT/logcat-watchdog.txt
  adb exec-out screencap -p > $OUT/screen-watchdog-error.png
  { engines; adb shell "ps -A -o PID,PPID,USER,ARGS" | grep libxray | grep -v grep; } > $OUT/engines-watchdog.txt
  # 0.11.6a (Windows 0.11.6 parity): a dead winner engine is restarted with the TUN kept (max 3 per 5 min), not torn down.
  # (the connect's own pre-teardown logs RAH_TEARDOWN too — only a teardown AFTER the respawn counts; CI 50339828320)
  grep -q "E303" $OUT/logcat-watchdog.txt && grep -q "RAH_ENGINE_RESPAWN" $OUT/logcat-watchdog.txt && ! sed -n '/RAH_ENGINE_RESPAWN/,$p' $OUT/logcat-watchdog.txt | grep -q "RAH_TEARDOWN" && [ "$(wc -l < $OUT/engines-watchdog.txt)" -gt 0 ] && WD_OK=1
fi
echo "watchdog: connect_s=$TW killed_pid=$WPID E303=$(grep -c E303 $OUT/logcat-watchdog.txt 2>/dev/null) engines_left=$(wc -l < $OUT/engines-watchdog.txt 2>/dev/null) WATCHDOG_OK=$WD_OK" | tee -a $R
grep -E "E30[0-9]|نگهبان|تاخیر" $OUT/logcat-watchdog.txt 2>/dev/null | sed 's/^/  /' | tee -a $R
adb shell am start -n $PKG/.MainActivity --ez disconnect true
sleep 4
engines > $OUT/engines-final2.txt
echo "engines after all mode passes: $(wc -l < $OUT/engines-final2.txt)" | tee -a $R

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

# 0.12.2 «گزینه‌های حرفه‌ای»: OFF (default) = no «پنل‌ها» section / BPB chip; ON = «پنل‌ها» renders (token step), a horizontal swipe
# goes back to «اتصال», tapping the «پنل‌ها» section icon opens it again, and «کانفیگ‌های BPB» with no saved config fails fast with E144
# (no network needed), leaving no engine behind; then OFF again. Page changes are checked by the app's «RAH_PAGE page= pro= modes=» log
# line (uiautomator cannot dump the home page: the orb animation never lets the UI go idle, CI 51152985587 got a stale ui.xml).
uidump() { adb shell rm -f /sdcard/ui.xml; adb shell uiautomator dump /sdcard/ui.xml >/dev/null 2>&1; adb shell cat /sdcard/ui.xml 2>/dev/null; }
page_is() { for i in $(seq 1 10); do adb logcat -d -s RahVPN:I | grep "RAH_PAGE" | tail -1 | grep -q "$1" && return 0; sleep 1; done; adb logcat -d -s RahVPN:I | grep "RAH_PAGE" | tail -3; return 1; }
PRO_OK=1
adb logcat -c
adb shell am start -n $PKG/.MainActivity --ei page 3
sleep 3; adb exec-out screencap -p > $OUT/screen-pro-off.png
page_is "RAH_PAGE page=0 pro=false modes=10" || { echo "PRO: page 3 / BPB chip reachable with the switch OFF"; PRO_OK=0; }
adb logcat -c
adb shell am start -n $PKG/.MainActivity --ez pro true --ei page 3
sleep 3; adb exec-out screencap -p > $OUT/screen-pro-panels.png; uidump > $OUT/ui-pro-panels.xml
page_is "RAH_PAGE page=3 pro=true modes=11" || { echo "PRO: panels page not opened with the switch ON"; PRO_OK=0; }
grep -q 'توکن API کلادفلر' $OUT/ui-pro-panels.xml || { echo "PRO: panels page has no token step"; PRO_OK=0; }
grep -q 'ایمیل حساب Cloudflare (نام کاربری پنل BPB)' $OUT/ui-pro-panels.xml || { echo "PRO: panels page has no email field next to the token (0.12.2 cfut_ fix)"; PRO_OK=0; }
grep -q 'Account Settings' $OUT/ui-pro-panels.xml && { echo "PRO: token help still asks for Account Settings (Windows: Workers Scripts + KV only)"; PRO_OK=0; }
grep -q 'User Details' $OUT/ui-pro-panels.xml && { echo "PRO: panels page still asks for User Details"; PRO_OK=0; }
grep -q 'section panels' $OUT/ui-pro-panels.xml || { echo "PRO: section icons missing"; PRO_OK=0; }
SZ=$(adb shell wm size | grep -o '[0-9]*x[0-9]*' | tail -1); SW=${SZ%x*}; SH=${SZ#*x}
adb logcat -c
adb shell input swipe $(( SW * 8 / 10 )) $(( SH / 2 )) $(( SW * 2 / 10 )) $(( SH / 2 )) 250   # finger left → «اتصال» (RTL)
sleep 3; adb exec-out screencap -p > $OUT/screen-pro-swiped-home.png
page_is "RAH_PAGE page=0 pro=true" || { echo "PRO: swipe did not return to «اتصال»"; PRO_OK=0; }
# tap the «پنل‌ها» section icon (bounds from the panels dump)
B=$(grep -o 'content-desc="section panels"[^>]*bounds="\[[0-9]*,[0-9]*\]\[[0-9]*,[0-9]*\]"' $OUT/ui-pro-panels.xml | grep -o '\[[0-9]*,[0-9]*\]\[[0-9]*,[0-9]*\]' | tr '[],' '   ')
set -- $B; adb logcat -c
[ -n "$4" ] && adb shell input tap $(( ($1 + $3) / 2 )) $(( ($2 + $4) / 2 ))
sleep 3; adb exec-out screencap -p > $OUT/screen-pro-tapped-panels.png
page_is "RAH_PAGE page=3 pro=true" || { echo "PRO: tapping the «پنل‌ها» section icon did not open it (bounds: $B)"; PRO_OK=0; }
adb shell am start -n $PKG/.MainActivity --ei page 0; sleep 2
adb logcat -c
adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode 10
for i in $(seq 1 20); do sleep 2; adb logcat -d | grep -q "E144" && break; done
adb logcat -d > $OUT/logcat-bpb-empty.txt
grep -q "E144" $OUT/logcat-bpb-empty.txt || { echo "PRO: BPB mode without configs did not report E144"; PRO_OK=0; }
adb exec-out screencap -p > $OUT/screen-pro-bpb-e144.png
adb shell am start -n $PKG/.MainActivity --ez disconnect true; sleep 5
[ -n "$(adb shell pidof $PKG)" ] || { echo "PRO: app died"; PRO_OK=0; }
adb shell "ps -A -o ARGS" | grep -q "[l]ibxray" && { echo "PRO: xray left after BPB failure"; PRO_OK=0; }
adb logcat -c
adb shell am start -n $PKG/.MainActivity --ez pro false --ei mode 0 --ei page 0
sleep 2; page_is "RAH_PAGE page=0 pro=false modes=10" || { echo "PRO: switch OFF did not restore the 0.12.0 screen"; PRO_OK=0; }
# 0.12.2 pro features: two saved BPB configs (test hook) → «پنل‌ها» lists «انتخاب کانفیگ» with «خودکار (بهترین کانفیگ)» + each row
# («آزمون نشده») + «ساخت کانفیگ»; a CHOSEN config connects with no automatic pick (log «بدون انتخاب خودکار»), and an unreachable
# chosen config never falls back to another one. Links point at TEST-NET (192.0.2.x, never routed): no network needed.
L1='vless://0e7c0d4a-1f5b-4d6c-9a3b-2f1e0d9c8b7a@192.0.2.1:443?encryption=none&type=ws&host=rah.example&path=%2Fvl%2Fa&security=tls&sni=rah.example&fp=chrome#rah-one'
L2='trojan://pw@192.0.2.2:443?type=ws&host=rah.example&path=%2Ftr%2Fb&security=tls&sni=rah.example&fp=chrome#rah-two'
adb logcat -c
adb shell am broadcast -n $PKG/.TestHook -a com.rahvpn.app.TEST_BPB --es links_b64 "$(printf '%s\n%s\n' "$L1" "$L2" | base64 -w0)" --ei chosen 1 >/dev/null
sleep 1; adb logcat -d -s RahVPN:I | grep -q "RAH_BPB_SET configs=2 chosen=1" || { echo "PRO: test hook did not store the BPB configs"; PRO_OK=0; }
adb shell am start -n $PKG/.MainActivity --ez pro true --ei page 3
sleep 3; adb exec-out screencap -p > $OUT/screen-pro-choice.png; uidump > $OUT/ui-pro-choice.xml
# uiautomator dumps only what is on screen: the list sits below the token box → scroll the «پنل‌ها» page (vertical swipes never change the section)
for k in 1 2 3; do adb shell input swipe $(( SW / 2 )) $(( SH * 3 / 4 )) $(( SW / 2 )) $(( SH / 4 )) 400; sleep 1; uidump >> $OUT/ui-pro-choice.xml; done
adb exec-out screencap -p > $OUT/screen-pro-choice-scrolled.png
for t in 'انتخاب کانفیگ' 'خودکار (بهترین کانفیگ)' 'rah-one' 'rah-two' 'آزمون نشده' 'ساخت کانفیگ'; do
  grep -q "$t" $OUT/ui-pro-choice.xml || { echo "PRO: panels page has no «$t» (config choice)"; PRO_OK=0; }
done
adb shell am start -n $PKG/.MainActivity --ei page 0; sleep 2
adb logcat -c
adb shell am start -n $PKG/.MainActivity --ez autoconnect true --ei mode 10
for i in $(seq 1 15); do sleep 2; adb logcat -d | grep -q "بدون انتخاب خودکار" && break; done
adb logcat -d > $OUT/logcat-bpb-chosen.txt
grep -q "rah-two.*بدون انتخاب خودکار" $OUT/logcat-bpb-chosen.txt || { echo "PRO: the chosen BPB config was not used as-is (no automatic pick)"; PRO_OK=0; }
grep -q "مرحلهٔ ۱ (دست‌دهی" $OUT/logcat-bpb-chosen.txt && { echo "PRO: a chosen BPB config still ran the automatic pick"; PRO_OK=0; }
adb shell am start -n $PKG/.MainActivity --ez disconnect true; sleep 5
[ -n "$(adb shell pidof $PKG)" ] || { echo "PRO: app died (chosen config)"; PRO_OK=0; }
adb shell "ps -A -o ARGS" | grep -q "[l]ibxray" && { echo "PRO: xray left after the chosen-config disconnect"; PRO_OK=0; }
adb shell am broadcast -n $PKG/.TestHook -a com.rahvpn.app.TEST_BPB --es links_b64 "" --ei chosen -1 >/dev/null
adb logcat -c
adb shell am start -n $PKG/.MainActivity --ez pro false --ei mode 0 --ei page 0
sleep 2; page_is "RAH_PAGE page=0 pro=false modes=10" || { echo "PRO: switch OFF (after choice) did not restore the 0.12.0 screen"; PRO_OK=0; }
[ "$PRO_OK" = 1 ] && echo "PRO_PANELS_VERIFIED" >> $R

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
# regression (0.11.0 first build): rah-outline built as GOOS=linux was killed by Android seccomp (SIGSYS) when it started ciadpi
grep -qE "^DIRECT_(PURE|TUNNEL)_VERIFIED" $R || { echo "FAIL: Direct (ByeDPI) did not connect"; fail=1; }
# 0.11.6a: Direct must be truly serverless (no NAT64, no Psiphon)
grep -q "^DIRECT_PURE_VERIFIED" $R || { echo "FAIL: Direct is not serverless (direct-pure)"; fail=1; }
grep -q "^HYBRID_TRAFFIC_VERIFIED" $R || { echo "FAIL: Hybrid did not connect"; fail=1; }
grep -q "SIGSYS" $OUT/logcat-direct.txt $OUT/logcat-hybrid.txt && { echo "FAIL: engine killed by seccomp (SIGSYS)"; fail=1; }
[ "$CANCEL_OK" = 1 ] || { echo "FAIL: cancel while connecting (E501 / engines left)"; fail=1; }
[ "$WD_OK" = 1 ] || { echo "FAIL: watchdog did not restart the dead engine with the tunnel kept (E303 + RAH_ENGINE_RESPAWN)"; fail=1; }
grep -q "^PRO_PANELS_VERIFIED" $R || { echo "FAIL: 0.12.2 pro options / panels / BPB mode (see PRO: lines)"; fail=1; }
echo "SMOKE_FAIL=$fail" | tee -a $R
exit $fail
