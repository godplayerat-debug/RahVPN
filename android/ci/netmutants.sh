#!/usr/bin/env bash
# 0.13.0 Android net layer (FenixNet/GhostNet/WgStore/VeiloraNet/WindsPlan/WindsNet): the pure-part tests must fail with each
# decision removed. SecureStore has no mutants: AndroidKeyStore does not exist in JVM unit tests,
# so it is covered by on-device/CI smoke only.
# Usage: bash android/ci/netmutants.sh  (from repo root, gradle on PATH)
set -u
. android/ci/mutsel.sh; mut_init net 'android/app/src/test/java/com/rahvpn/app/*Net*Test.kt' 'android/app/src/test/java/com/rahvpn/app/WgStoreTest.kt' 'android/app/src/test/java/com/rahvpn/app/WindsPlanTest.kt' 'android/ci/netmutants.sh'   # CI: changed-files / shard selection (unset = all)
D=android/app/src/main/java/com/rahvpn/app
for f in FenixNet GhostNet WgStore VeiloraNet WindsPlan WindsNet; do cp "$D/$f.kt" "/tmp/$f.kt.netmut.bak"; done
bad=0; n=0
while IFS= read -r line; do
  [[ -z "$line" || "$line" == \#* ]] && continue
  name="${line%%|||*}"; rest="${line#*|||}"
  file="${rest%%|||*}"; rest="${rest#*|||}"
  pat="${rest%%|||*}"; rest="${rest#*|||}"
  rep="${rest%%|||*}"; test="${rest#*|||}"
  mut_want "$D/$file.kt" || continue
  n=$((n+1))
  if ! python3 - "$D/$file.kt" "/tmp/$file.kt.netmut.bak" "$pat" "$rep" <<'PY'
import sys
f, bak, pat, rep = sys.argv[1:5]
s = open(bak, encoding="utf-8").read()
if s.count(pat) != 1: sys.exit(3)
open(f, "w", encoding="utf-8").write(s.replace(pat, rep, 1))
PY
  then echo "MUTANT $name: pattern not found (or not unique)"; bad=$((bad+1)); cp "/tmp/$file.kt.netmut.bak" "$D/$file.kt"; continue; fi
  if gradle -p android --no-daemon -q testReleaseUnitTest --tests "com.rahvpn.app.$test" > /tmp/netmut.log 2>&1; then
    echo "MUTANT $name SURVIVED"; bad=$((bad+1))
  elif grep -q "e: file\|Compilation error" /tmp/netmut.log; then echo "MUTANT $name BROKEN (does not compile)"; grep -m1 "e: file" /tmp/netmut.log; bad=$((bad+1))
  else echo "mutant $name killed: $(grep -m1 -o "$test > [a-zA-Z]* FAILED" /tmp/netmut.log)"; fi
  cp "/tmp/$file.kt.netmut.bak" "$D/$file.kt"
done <<'LIST'
pending-window-exclusive|||FenixNet|||nowSec - p.atSec <= FenixPlan.SIGN_IN_TIMEOUT_SEC|||nowSec - p.atSec < FenixPlan.SIGN_IN_TIMEOUT_SEC|||FenixNetTest
signin-url-leaks-verifier|||FenixNet|||FenixPlan.authUrl(p.state, FenixPlan.challenge(p.verifier))|||FenixPlan.authUrl(p.state, p.verifier)|||FenixNetTest
pending-parse-wrong-field|||FenixNet|||val at = f[2].toLongOrNull() ?: return null|||val at = f[1].toLongOrNull() ?: return null|||FenixNetTest
accounts-saved-under-pending-key|||FenixNet|||store.put(KEY_ACCOUNTS, FenixPlan.accountsText(acc))|||store.put(KEY_PENDING, FenixPlan.accountsText(acc))|||FenixNetTest
header-case-sensitive|||FenixNet|||it.key.equals(name, ignoreCase = true)|||it.key == name|||FenixNetTest
auth-email-not-lowercased|||GhostNet|||j(email.trim().lowercase(Locale.ROOT))|||j(email.trim())|||GhostNetTest
auth-otp-dropped|||GhostNet|||(if (otp.isNullOrBlank()) "" else ",\"otp_code\":" + j(otp.trim()))|||""|||GhostNetTest
status-quota-mapped-wrong|||GhostNet|||"data_limit" -> QUOTA|||"data_limit" -> API_DOWN|||GhostNetTest
signin-no-google-hint|||GhostNet|||if (apiCode(json) == "invalid_credentials")|||if (apiCode(json) == "never")|||GhostNetTest
access-due-late|||GhostNet|||e == null || e - 120 <= nowSec|||e == null || e + 120 <= nowSec|||GhostNetTest
reality-flow-default-dropped|||GhostNet|||j(s(c, "flow") ?: "xtls-rprx-vision")|||j(s(c, "flow") ?: "")|||GhostNetTest
wg-keepalive-zero|||GhostNet|||keepAlive\":8|||keepAlive\":0|||GhostNetTest
peer-exclude-loopback|||GhostNet|||nums[0] == 0 || nums[0] == 127|||nums[0] == 0|||GhostNetTest
xray-uplink-not-proxied|||GhostNet|||"{\"proxySettings\":{\"tag\":\"uplink\",\"transportLayer\":true},"|||"{"|||GhostNetTest
x25519-wrong-a24|||GhostNet|||BigInteger.valueOf(121665)|||BigInteger.valueOf(121666)|||GhostNetTest
proxy-always-direct|||GhostNet|||if (uplinkPort in 1..65535) Proxy(Proxy.Type.SOCKS|||if (uplinkPort in 1..0) Proxy(Proxy.Type.SOCKS|||GhostNetTest
encode-drops-fetched-at|||WgStore|||.append(imp.fetchedAtSec)|||.append(0)|||WgStoreTest
decode-ignores-length|||WgStore|||val text = blob.substring(pos, pos + len); pos += len|||val text = blob.substring(pos); pos += len|||WgStoreTest
merge-oldest-wins|||WgStore|||if (oldAt == null || imp.fetchedAtSec >= oldAt)|||if (oldAt == null || imp.fetchedAtSec < oldAt)|||WgStoreTest
picked-ignores-country|||WgStore|||WgConfigPlan.pick(configs(store, source), pick, nowSec = nowSec)|||WgConfigPlan.pick(configs(store, source), "", nowSec = nowSec)|||WgStoreTest
clear-wrong-source|||WgStore|||fun clear(store: KeyValueStore, source: WgConfigPlan.Source) = store.remove(key(source))|||fun clear(store: KeyValueStore, source: WgConfigPlan.Source) = store.remove(key(WgConfigPlan.Source.Free))|||WgStoreTest
ghost-api-ignores-connected-socks|||GhostNet|||systemSocks != null && systemSocks in 1..65535 -> systemSocks|||systemSocks != null && false -> systemSocks|||GhostNetTest
save-merges-instead-of-replacing|||WgStore|||val usable = usableImports(source, imports)|||val usable = usableImports(source, decodeImports(store.get(key(source))) + imports)|||WgStoreTest
veilora-header-case-sensitive|||VeiloraNet|||it.key?.equals(name, ignoreCase = true) == true|||it.key == name|||VeiloraNetTest
veilora-proxy-always-direct|||VeiloraNet|||if (socksPort in 1..65535) Proxy|||if (socksPort in 1..0) Proxy|||VeiloraNetTest
veilora-stored-link-unvalidated|||VeiloraNet|||store.get(KEY_LINK)?.takeIf { VeiloraPlan.isSubscriptionLink(it) }|||store.get(KEY_LINK)|||VeiloraNetTest
veilora-known-cdn-dropped|||VeiloraNet|||if (s.cdn) "1" else "0"|||"0"|||VeiloraNetTest
5b-fenix-corrupt-overwritten|||FenixNet|||if (lastStoreError != null) return false // debug 5b: corrupt fenix store kept untouched|||if (false) return false // debug 5b: corrupt fenix store kept untouched|||FenixNetTest
5b-ghost-corrupt-overwritten|||GhostNet|||if (lastStoreError != null) return false // debug 5b: corrupt ghost store kept untouched|||if (false) return false // debug 5b: corrupt ghost store kept untouched|||GhostNetTest
5b-wg-save-corrupt-overwritten|||WgStore|||if (store.isCorrupt(key(source)) || decodeImportsOrNull(store.get(key(source))) == null) {|||if (false) {|||WgStoreTest
5b-wg-add-unreadable-overwritten|||WgStore|||if (store.isCorrupt(key(source))) { lastStoreError|||if (false) { lastStoreError|||WgStoreTest
ghost-probe-resolves-locally|||GhostNet|||InetSocketAddress.createUnresolved(host, port)|||InetSocketAddress(host, port)|||GhostNetTest
p1-ghost-quota-on-path|||GhostNet|||name = "ghost-quota"|||name = "ghost-quota-x"|||GhostNetTest
winds-free-premium-location|||WindsPlan|||locations.filter { it.cc != "IR" && (premium || !it.premiumOnly) }|||locations.filter { it.cc != "IR" }|||WindsPlanTest
winds-free-premium-group|||WindsPlan|||.flatMap { l -> l.groups.filter { premium || !it.premiumOnly }.map { l to it } }|||.flatMap { l -> l.groups.map { l to it } }|||WindsPlanTest
winds-ir-exit-allowed|||WindsPlan|||it.cc != "IR"|||true|||WindsPlanTest
winds-health-zero-kept|||WindsPlan|||.filter { it.health != 0 }|||.filter { true }|||WindsPlanTest
winds-endpoints-weight-desc|||WindsPlan|||compareBy<Node> { it.weight }|||compareByDescending<Node> { it.weight }|||WindsPlanTest
winds-port-not-443-first|||WindsPlan|||listOf(443, 80, 53, 123, 1194)|||listOf(1194, 80, 53, 123, 443)|||WindsPlanTest
winds-login-lowercases-username|||WindsPlan|||"username" to username.trim()|||"username" to username.trim().lowercase()|||WindsPlanTest
winds-captcha-solution-dropped|||WindsPlan|||"captcha_solution" to captchaSolution?.trim()?.takeIf { it.isNotEmpty() }|||"captcha_solution" to null|||WindsPlanTest
winds-secure-sig-ignores-token|||WindsPlan|||(token + SIG_CONSTANT)|||(SIG_CONSTANT)|||WindsPlanTest
winds-refresh-drops-token|||WindsPlan|||val token = strAny(d, "session_auth_hash", "sessionAuthHash", "auth_token", "token") ?: old?.token|||val token = strAny(d, "session_auth_hash", "sessionAuthHash", "auth_token", "token")|||WindsPlanTest
winds-address-no-host-prefix|||WindsPlan|||WgConfigPlan.isIpv4(v) -> "$v/32"|||WgConfigPlan.isIpv4(v) -> v|||WindsPlanTest
winds-allowedips-no-v6|||WindsPlan|||if (hasV6) ", ::/0" else ""|||""|||WindsPlanTest
winds-build-cap-ignored|||WindsPlan|||if (out.size >= cap) return out|||if (out.size >= cap + 1000) return out|||WindsPlanTest
winds-ovpn-duplicate-country|||WindsPlan|||if (!seen.add(lg.first.cc)) continue|||if (false) continue|||WindsPlanTest
winds-redact-password-kept|||WindsPlan|||\b(password|session_auth_hash|||\b(session_auth_hash|||WindsPlanTest
winds-login-200-no-session-ok|||WindsPlan|||if (session != null) return Outcome(OutcomeKind.Ok, session = session)|||if (status in 200..299) return Outcome(OutcomeKind.Ok, session = session)|||WindsPlanTest
winds-quota-used-not-subtracted|||WindsPlan|||s.trafficMax - s.trafficUsed|||s.trafficMax|||WindsPlanTest
winds-captcha-not-detected|||WindsPlan|||if (!captcha.isNullOrEmpty() || "captcha" in low)|||if (false)|||WindsPlanTest
5b-winds-session-corrupt-overwritten|||WindsNet|||if (lastStoreError != null) return false // debug 5b: corrupt winds session kept untouched|||if (false) return false // debug 5b: corrupt winds session kept untouched|||WindsNetTest
winds-proxy-always-direct|||WindsNet|||fun proxyFor(uplinkPort: Int): Proxy = GhostNet.proxyFor(uplinkPort)|||fun proxyFor(uplinkPort: Int): Proxy = Proxy.NO_PROXY|||WindsNetTest
winds-ovpn-empty-batch-erases|||WgStore|||if (usable.isEmpty()) return -1|||if (usable.isEmpty()) { store.remove(ovpnKey(source)); return -1 }|||WindsNetTest
LIST
mut_summary
for f in FenixNet GhostNet WgStore VeiloraNet WindsPlan WindsNet; do cp "/tmp/$f.kt.netmut.bak" "$D/$f.kt"; done
echo "$n mutants, $bad problems"
[ "$bad" -eq 0 ]
