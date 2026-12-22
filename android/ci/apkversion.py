#!/usr/bin/env python3
# 0.11.6a version guard (Verify APK step): every built APK must carry versionName = build.gradle.kts versionName, the same
# versionCode as build.gradle.kts, and a versionCode HIGHER than any Android build shipped before (releases android-v0.10.5/0.10.6/0.11.0
# = 1005/1006/1100, test builds 0.11.1 = 1101, 0.11.2 = 1102, 0.11.6a = 1106), so the APK installs as an update over all of them.
# Usage: python3 android/ci/apkversion.py GRADLE_FILE APK...   (reads the binary AndroidManifest.xml itself: no aapt needed)
import re, struct, sys, zipfile
HIGHEST_SHIPPED = 1109  # 0.12.0: the 0.11.9 test APKs (versionCode 1109) went to the owner (before: 1106 = 0.11.6a)

def manifest(apk):
    d = zipfile.ZipFile(apk).read("AndroidManifest.xml"); off = 8; s = []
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
        elif t == 0x0102 and s[struct.unpack_from("<I", d, off + 20)[0]] == "manifest":  # start tag <manifest>
            r = {}
            for i in range(struct.unpack_from("<H", d, off + 28)[0]):
                a = off + 36 + 20 * i
                raw = struct.unpack_from("<i", d, a + 8)[0]
                r[s[struct.unpack_from("<I", d, a + 4)[0]]] = s[raw] if raw >= 0 else struct.unpack_from("<I", d, a + 16)[0]
            return r
        off += sz
    return {}

g = open(sys.argv[1], encoding="utf8").read()
name = re.search(r'versionName\s*=\s*"([^"]+)"', g).group(1); code = int(re.search(r'versionCode\s*=\s*(\d+)', g).group(1))
bad = [] if code > HIGHEST_SHIPPED else [f"build.gradle.kts versionCode {code} <= {HIGHEST_SHIPPED} (highest shipped)"]
for apk in sys.argv[2:]:
    m = manifest(apk); vc, vn = m.get("versionCode"), m.get("versionName")
    print(f"{apk}: package={m.get('package')} versionCode={vc} versionName={vn}")
    if m.get("package") != "com.rahvpn.app": bad.append(f"{apk}: package {m.get('package')}")
    if vn != name: bad.append(f"{apk}: versionName {vn} != {name}")
    if vc != code: bad.append(f"{apk}: versionCode {vc} != {code}")
    if not isinstance(vc, int) or vc <= HIGHEST_SHIPPED: bad.append(f"{apk}: versionCode {vc} <= {HIGHEST_SHIPPED} (would not install over shipped builds)")
if len(sys.argv) < 3: bad.append("no APK given")
for b in bad: print("::error::" + b)
sys.exit(1 if bad else 0)
