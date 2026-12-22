# RahVPN for Android — third-party components, licences and source

Each engine in the APK (`lib/<abi>/*.so`; they are executables extracted to the app's native library folder) is shipped
unmodified unless noted, with its licence text in `assets/licenses/`:

| File in the APK | Licence | Source (exact version) |
|---|---|---|
| libaether.so | AGPL-3.0 (`aether.LICENSE-AGPL-3.0.txt`, `aether.THIRD-PARTY-NOTICES.txt`) | https://github.com/CluvexStudio/Aether/tree/v2.4.0 (release aether-android-*.tar.gz, sha256-pinned in CI) |
| libpsiphon.so | GPL-3.0 (`psiphon-tunnel-core.LICENSE-GPL-3.0.txt`, notices) | https://github.com/Psiphon-Labs/psiphon-tunnel-core (as built by Aether v2.4.0) |
| libxray.so | MPL-2.0 (`xray.LICENSE-MPL-2.0.txt`) | https://github.com/XTLS/Xray-core/tree/v25.5.16 (arm64-v8a / x86_64: official release Xray-android-arm64-v8a.zip / Xray-android-amd64.zip, sha256-pinned; armeabi-v7a: built from the same tag, commit 800b8b50cc01e7c8904e6f58a682db0e9b4f795c, GOOS=android + NDK r27) |
| libwarpscout.so | MIT (`warpscout.LICENSE-MIT.txt`, `warpscout.NOTICE.md`) | https://github.com/vernette/warpscout/tree/v0.19.0 (arm64-v8a: official release warpscout_0.19.0_android_arm64.tar.gz, sha256-pinned; armeabi-v7a / x86_64: built from commit 2ffee8fe30466cd08e3e4a840df8b4252ef9b287, GOOS=android + NDK r27) |
| libhev-socks5-tunnel.so | MIT (`hev-socks5-tunnel.LICENSE-MIT.txt`) | https://github.com/heiher/hev-socks5-tunnel/tree/2.20.0 (ndk-build) |
| librahoutline.so | RahVPN GPL-3.0 + Outline SDK Apache-2.0 (`rah-outline.Outline-SDK.LICENSE-Apache-2.0.txt`) | RahVPN `src/outline`; https://github.com/OutlineFoundation/outline-sdk |
| libopera.so | MIT (`opera-proxy.LICENSE-MIT.txt`, `opera-proxy.NOTICE.md`) | https://github.com/Alexey71/opera-proxy/tree/v1.33.0 (fork of Snawoot/opera-proxy; arm64-v8a / armeabi-v7a: official release opera-proxy.android-arm64 / opera-proxy.android-arm, sha256-pinned; x86_64: built from tag commit cb98a6d50f39dc6af13df446d6064aa083aefcf9, GOOS=android + NDK r27) |
| libciadpi.so | MIT (`ciadpi.ByeDPI.LICENSE-MIT.txt`) | ByeDPI https://github.com/hufrea/byedpi (commit 97bdf6b) |

RahVPN itself: GPL-3.0 (`RahVPN.LICENSE-GPL-3.0.txt`), source https://github.com/godplayerat-debug/RahVPN.
Ported methods / lists: BPB-Warp-Scanner (GPL-3.0, WireGuard endpoint scan in the app), SenPaiScanner (MIT, Google / Cloudflare clean-IP
scan in rah-outline), Free-v2ray-Configs (MIT, «کانفیگ رایگان» lists, downloaded at connect time, none bundled) — see their NOTICE files.
Font Vazirmatn (OFL-1.1) is bundled only by the Windows app; its licence text is here for completeness. sing-box is not bundled on
Android (CI uses it only to decompile the Iran rule-set into assets/ir-cidr.txt).

Service terms are separate from code licences: the Psiphon network (Psiphon Inc.) and Cloudflare WARP are third-party services,
the «کانفیگ رایگان» servers belong to other people, and the «Opera» exit uses Opera's free proxy service (Opera / SurfEasy).
