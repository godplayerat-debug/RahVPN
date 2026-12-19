#!/usr/bin/env python3
# 0.11.9 (Play Protect «harmful app» warning reduction) guard, Verify APK step: reads each APK's binary AndroidManifest.xml (no aapt needed).
#   release APKs: targetSdkVersion = TARGET, and NO exported test receiver (com.rahvpn.app.TestHook) and NO android.permission.DUMP entry
#                 (the CI test hook is debug-only: android/app/src/debug/AndroidManifest.xml);
#   debug APK:    the test hook IS there (exported, guarded by DUMP) so the emulator smoke test can drive split tunnel / notifications.
# Also prints the permissions (REQUEST_INSTALL_PACKAGES = in-app self-update, kept on purpose; owner decides later).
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
    return bad

if __name__ == "__main__":
    if len(sys.argv) < 4 or sys.argv[1] not in ("release", "debug"):
        print("usage: apkmanifest.py release|debug TARGET APK..."); sys.exit(2)
    bad = []
    for apk in sys.argv[3:]: bad += check(sys.argv[1], int(sys.argv[2]), apk)
    for b in bad: print("::error::" + b)
    sys.exit(1 if bad else 0)
