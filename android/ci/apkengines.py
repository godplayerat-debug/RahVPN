#!/usr/bin/env python3
# 0.12.0 guard (Verify APK step): every release APK carries every engine for its ABI(s) — including the new libxray.so (Xray-core,
# «کانفیگ رایگان» + BPB WireGuard engine) and libwarpscout.so (warpscout MASQUE scan) — and the licence text of every bundled
# component in assets/licenses (the in-app «درباره و مجوزها» list, Licenses.kt). Usage: python3 android/ci/apkengines.py APK...
import re, sys, zipfile
ENGINES = ["libaether.so", "libpsiphon.so", "libxray.so", "libwarpscout.so", "libhev-socks5-tunnel.so", "librahoutline.so", "libciadpi.so", "libopera.so"]  # 0.12.1-opera: + libopera.so (opera-proxy)
src = open("android/app/src/main/java/com/rahvpn/app/Licenses.kt", encoding="utf-8").read()
files = re.findall(r'"([A-Za-z0-9._-]+\.(?:txt|md))" to "', src)
bad = []
if len(files) < 15: bad.append(f"Licenses.kt lists only {len(files)} licence files")
for apk in sys.argv[1:]:
    names = set(zipfile.ZipFile(apk).namelist())
    abis = sorted({n.split("/")[1] for n in names if n.startswith("lib/") and n.count("/") == 2})
    if not abis: bad.append(f"{apk}: no lib/<abi>/")
    for abi in abis:
        for e in ENGINES:
            if f"lib/{abi}/{e}" not in names: bad.append(f"{apk}: lib/{abi}/{e} missing")
    for f in files:
        if f"assets/licenses/{f}" not in names: bad.append(f"{apk}: assets/licenses/{f} missing")
    print(f"{apk}: ABIs {','.join(abis)}; {len(ENGINES)} engines each; {len(files)} licence files")
for b in bad: print("ERROR", b)
sys.exit(1 if bad else 0)
