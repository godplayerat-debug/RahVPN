#!/usr/bin/env python3
# 0.11.9 (Play Protect «harmful app» warning reduction) guard, Verify APK step: reads each APK's binary AndroidManifest.xml (no aapt needed).
#   release APKs: targetSdkVersion = TARGET, and NO exported test receiver (com.rahvpn.app.TestHook) and NO android.permission.DUMP entry
#                 (the CI test hook is debug-only: android/app/src/debug/AndroidManifest.xml);
#   debug APK:    the test hook IS there (exported, guarded by DUMP) so the emulator smoke test can drive split tunnel / notifications.
# Both: no dex call to a Java 21 SequencedCollection member (Android 15+ only; see check_api35).
# Also prints the permissions (REQUEST_INSTALL_PACKAGES = in-app self-update, kept on purpose; owner decides later).
# 0.11.10: + no app-wide cleartext (network security config), VPN service BIND_VPN_SERVICE-only, specialUse subtype explained,
#   com.android.shell visibility only in debug.
# Usage: python3 android/ci/apkmanifest.py release|debug TARGET APK...
import struct, sys, zipfile

def elements(apk):
    d = zipfile.ZipFile(apk).read("AndroidManifest.xml"); off = 8; s = []; out = []
    while off + 8 <= len(d):
        t, hs, sz = struct.unpack_from("<HHI", d, off)
        if t == 0x0001:  # string pool
            n, _, fl, so, _ = struct.unpack_from("<IIIII", d, off + 8); utf8 = fl & 0x100
            for i in range(n):
                p = off + so + struct.unpack_from("<I", d, off + hs + 4 * i)[0]
                if utf8:
                    p += 2 if d[p] & 0x80 else 1
                    k = d[p]
                    if k & 0x80: k = ((k & 0x7f) << 8) | d[p + 1]; p += 2
                    else: p += 1
                    s.append(d[p:p + k].decode("utf8", "replace"))
                else:
                    k = struct.unpack_from("<H", d, p)[0]; s.append(d[p + 2:p + 2 + 2 * k].decode("utf-16-le"))
        elif t == 0x0102:  # start tag
            tag = s[struct.unpack_from("<I", d, off + 20)[0]]
            astart, asize, acount = struct.unpack_from("<HHH", d, off + 24)
            attrs = {}
            for i in range(acount):
                a = off + 16 + astart + asize * i
                name = s[struct.unpack_from("<I", d, a + 4)[0]]
                raw = struct.unpack_from("<i", d, a + 8)[0]
                attrs[name] = s[raw] if raw >= 0 else struct.unpack_from("<I", d, a + 16)[0]
            out.append((tag, attrs))
        off += sz
    return out, s

# 0.11.9 fix (emulator smoke: every race crashed «race-drop» with NoSuchMethodError LinkedHashSet.reversed()): compileSdk 35 exposes the
# Java 21 SequencedCollection members (reversed/getFirst/getLast/removeFirst/removeLast/addFirst/addLast/putFirst/putLast/sequenced*),
# and Kotlin binds `x.reversed()` / `list.removeFirst()` to them instead of the stdlib extensions. They exist only on Android 15+
# (minSdk is lower), so any such call crashes older phones. Scan every classes*.dex method reference for them.
SEQ_NAMES = {"reversed", "getFirst", "getLast", "removeFirst", "removeLast", "addFirst", "addLast", "putFirst", "putLast",
             "sequencedKeySet", "sequencedValues", "sequencedEntrySet", "firstEntry", "lastEntry", "pollFirstEntry", "pollLastEntry"}
# types that had these members long before API 35 (Deque / NavigableMap / NavigableSet families)
OLD_OK = {"Ljava/util/Deque;", "Ljava/util/ArrayDeque;", "Ljava/util/LinkedList;", "Ljava/util/concurrent/BlockingDeque;",
          "Ljava/util/concurrent/LinkedBlockingDeque;", "Ljava/util/concurrent/ConcurrentLinkedDeque;", "Ljava/util/NavigableMap;",
          "Ljava/util/TreeMap;", "Ljava/util/concurrent/ConcurrentSkipListMap;", "Ljava/util/concurrent/ConcurrentNavigableMap;"}
SEQ_TYPES = ("Ljava/util/List;", "Ljava/util/ArrayList;", "Ljava/util/AbstractList;", "Ljava/util/Vector;", "Ljava/util/Stack;",
             "Ljava/util/Collection;", "Ljava/util/Set;", "Ljava/util/LinkedHashSet;", "Ljava/util/SortedSet;", "Ljava/util/NavigableSet;",
             "Ljava/util/TreeSet;", "Ljava/util/Map;", "Ljava/util/LinkedHashMap;", "Ljava/util/SortedMap;", "Ljava/util/concurrent/CopyOnWriteArrayList;")

def dex_api35_refs(d):
    def u(o): return struct.unpack_from("<I", d, o)[0]
    def sstr(i):
        p = u(u(0x3C) + 4 * i)
        while d[p] & 0x80: p += 1          # skip uleb128 utf16 length
        p += 1; e = d.index(b"\0", p); return d[p:e].decode("utf8", "replace")
    tid = u(0x44); mn, mo = u(0x58), u(0x5C); out = set()
    def tname(i): return sstr(u(tid + 4 * i))
    for k in range(mn):
        cls, _, name = struct.unpack_from("<HHI", d, mo + 8 * k)
        c = tname(cls); n = sstr(name)
        if c.startswith("Ljava/util/Sequenced") or (n in SEQ_NAMES and c in SEQ_TYPES and c not in OLD_OK):
            out.add(f"{c}->{n}")
    return sorted(out)

def check_api35(apk):
    z = zipfile.ZipFile(apk); bad = []
    for n in z.namelist():
        if n.startswith("classes") and n.endswith(".dex"):
            for r in dex_api35_refs(z.read(n)): bad.append(f"{apk}: {n} calls {r} (Java 21 SequencedCollection member, Android 15+ only → NoSuchMethodError on older phones; use asReversed()/first()/last()/removeAt(0))")
    return bad

def check(kind, target, apk):
    els, strings = elements(apk)
    bad = []
    sdk = next((a for t, a in els if t == "uses-sdk"), {})
    perms = sorted(a.get("name", "") for t, a in els if t == "uses-permission")
    hooks = [a for t, a in els if t == "receiver" and str(a.get("name", "")).endswith("TestHook")]
    dump = "android.permission.DUMP" in strings
    print(f"{apk}: {kind} targetSdk={sdk.get('targetSdkVersion')} minSdk={sdk.get('minSdkVersion')} test_hook={len(hooks)} dump_entry={dump}")
    print("  permissions: " + ", ".join(perms))
    if sdk.get("targetSdkVersion") != target: bad.append(f"{apk}: targetSdkVersion {sdk.get('targetSdkVersion')} != {target}")
    if kind == "release":
        if hooks: bad.append(f"{apk}: release APK ships the exported test receiver TestHook")
        if dump: bad.append(f"{apk}: release APK still names android.permission.DUMP")
    else:
        if not hooks or hooks[0].get("permission") != "android.permission.DUMP": bad.append(f"{apk}: debug APK lacks the DUMP-guarded TestHook the smoke test needs")
    # 0.11.10 (Play Protect): no app-wide cleartext (network security config instead), the specialUse FGS explains itself,
    # the VPN service is only bindable by the system, and adb shell visibility (com.android.shell) only in the debug build
    app = next((a for t, a in els if t == "application"), {})
    clear = app.get("usesCleartextTraffic"); nsc = "networkSecurityConfig" in app
    svc = next((a for t, a in els if t == "service" and str(a.get("name", "")).endswith("RahVpnService")), {})
    sub = next((str(a.get("value", "")) for t, a in els if t == "property" and a.get("name") == "android.app.PROPERTY_SPECIAL_USE_FGS_SUBTYPE"), "")
    shell = any(t == "package" and a.get("name") == "com.android.shell" for t, a in els)
    print(f"  cleartext_attr={clear} network_security_config={nsc} vpn_service_permission={svc.get('permission')} exported={svc.get('exported')} shell_query={shell}")
    print(f"  specialUse subtype: {sub}")
    if clear not in (None, 0): bad.append(f"{apk}: android:usesCleartextTraffic is set (app-wide cleartext)")
    if not nsc: bad.append(f"{apk}: no android:networkSecurityConfig")
    if svc.get("permission") != "android.permission.BIND_VPN_SERVICE" or svc.get("exported") not in (0, None): bad.append(f"{apk}: RahVpnService not BIND_VPN_SERVICE-only")
    if len(sub) < 40 or "VpnService" not in sub: bad.append(f"{apk}: specialUse FGS subtype does not explain the use: {sub!r}")
    if kind == "release" and shell: bad.append(f"{apk}: release APK asks to see com.android.shell (test-only)")
    if kind == "debug" and not shell: bad.append(f"{apk}: debug APK lacks com.android.shell visibility (split-tunnel emulator test)")
    api = check_api35(apk); print(f"  API-35-only collection calls in dex: {len(api)}")
    return bad + api

if __name__ == "__main__":
    if len(sys.argv) < 4 or sys.argv[1] not in ("release", "debug"):
        print("usage: apkmanifest.py release|debug TARGET APK..."); sys.exit(2)
    bad = []
    for apk in sys.argv[3:]: bad += check(sys.argv[1], int(sys.argv[2]), apk)
    for b in bad: print("::error::" + b)
    sys.exit(1 if bad else 0)
