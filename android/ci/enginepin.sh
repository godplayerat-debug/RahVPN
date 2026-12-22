#!/usr/bin/env bash
# 0.11.6a/0.12.0: the Android rah-outline engine must carry the desktop engine fixes of 0.11.2-0.11.6 (Android was pinned to 2303812,
# Dec 16, without any of them). Usage: bash android/ci/enginepin.sh DIR   (DIR = checked-out src/outline). Exit 1 = a fix is missing.
D="${1:-desktop/src/outline}"; bad=0
chk() { grep -q "$2" "$D/$1" 2>/dev/null && echo "ok   $3" || { echo "MISSING $3 ($1: $2)"; bad=1; }; }
chk resolver.go 'tcpDNSServers'                     '7db5b0f DNS over TCP 53 when every DoH handshake is cut (Direct E110 / Hybrid E118)'
chk socks.go    'func relayPair'                    '109fd40 relays end when one side fails (leaked socket pairs on a dead tunnel)'
chk resolver.go 'singleflight\|inflight\|flight'    'b451d4e concurrent lookups of one name share one DoH race'
chk hybrid_run.go 'warmTimeout'                     '3413a30 Hybrid warm-up never hangs'
chk hybrid.go   'googleForeignExitSuffixes'         '581b9de sanctioned Google services leave on WARP'
chk hybrid.go   'foreignExitFail'                   '55ee3f3 sanctioned Google services WARP only, no fallback to the Iranian Google route (0.11.6 exit-prefs)'
chk hybrid.go   'identitytoolkit.googleapis.com'    '55ee3f3 sanctioned list: Firebase auth/app check, Gemini web API, SDK downloads'
chk hybrid_run.go 'directUpstream'                  'Android -direct-upstream (was engine-patches/0001)'
# 0.12.0 (Windows 0.12.0 combined 0f5f22e): Cloudflare route (Hybrid built-in, serverless Direct with -cf-cache), SenPaiScanner Google scan
chk main.go     'cfCache := flag.String("cf-cache"'  '0.12.0 -cf-cache (clean Cloudflare IPs per network, Hybrid + serverless Direct)'
chk cfroute.go  'func startDirectCloudflare'        '0.12.0 Direct-mode Cloudflare route (only with -cf-cache, no NAT64)'
chk google.go   'senpaiProbe'                       '72345f5 Google edge scan with SenPaiScanner method'
chk hybrid.go   'cfFallback'                        'cf-route: edge → WARP → Direct last resort, never breaks a site'
exit $bad
