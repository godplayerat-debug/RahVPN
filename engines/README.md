# engines

Third-party engine binaries are NOT stored in this repository. The CI workflows (`.github/workflows/rahvpn.yml`, `.github/workflows/android.yml`; copy in `ci/workflows/`) download them from their official releases (sha256-pinned) or build them from pinned sources:

| File | Source | Version | License |
|---|---|---|---|
| sing-box.exe | https://github.com/SagerNet/sing-box/releases | 1.14.7 | GPL-3.0-or-later |
| aether.exe, psiphon-tunnel-core.exe (Android: libaether.so, libpsiphon.so) | https://github.com/CluvexStudio/Aether/releases | 2.4.0 | see upstream |
| wintun.dll | https://www.wintun.net/ | 0.14.1 | Wintun prebuilt-binaries license |
| hev-socks5-tunnel (Android, libhev-socks5-tunnel.so) | https://github.com/heiher/hev-socks5-tunnel | 2.20.0 (built with NDK r27) | MIT |
| rah-outline.exe | built in CI from `src/outline` with Go 1.26.12 (`CGO_ENABLED=0 -trimpath -buildvcs=false -buildid=`) | Outline SDK `golang.getoutline.org/sdk` v0.1.1 + `golang.getoutline.org/sdk/x` v0.4.0 (https://github.com/OutlineFoundation/outline-sdk, formerly Jigsaw-Code/outline-sdk); `x/smart` vendored in `src/outline/third_party/smart` (pure-Go CNAME lookup, see its README) | Outline SDK: Apache-2.0 (compatible with GPL-3.0; license text shipped as `rah-outline.LICENSE-Apache-2.0.txt`); RahVPN code: GPL-3.0 |
| ciadpi.exe | ByeDPI https://github.com/hufrea/byedpi, vendored unmodified in `src/byedpi` (commit 97bdf6b, 2026-12-04), built in CI with zig 0.15.2 `cc -target x86_64-windows-gnu` (sha256-pinned zig) | 97bdf6b | MIT (shipped as `ciadpi.LICENSE-MIT.txt`) |
| warpscout.exe (Windows x64 only) | https://github.com/vernette/warpscout/releases (`warpscout_0.19.0_windows_amd64.zip`, zip sha256 `94116bf3…f804`, exe sha256 `232597a2…0703`; commit 2ffee8f) | 0.19.0 | MIT (shipped as `warpscout.LICENSE-MIT.txt` + `warpscout.NOTICE.md`; bundled Go modules under their own licenses, see the NOTICE) |
| golang.org/x/crypto/x509roots/fallback (in rah-outline) | Go module | v0.0.0-20261211175646-6ecee1051c3c | BSD-3-Clause |

Architectures: Windows x64 and arm64 (no 32-bit); Android arm64-v8a, armeabi-v7a, x86_64. 0.11.0 (branch feature/outline-0.11.0): the new
Outline / Direct engines are built for Windows x64 only for now; Android and Windows arm64 are not part of this pass. Module checksums are pinned in `src/outline/go.sum` and checked with `go mod verify`.

`geoip-ir.srs` and `geosite-ir.srs` are Iran rule-sets used for split tunnelling (Iranian sites go direct), from Chocolate4U/Iran-sing-box-rules (branch `rule-set`, GPL-3.0). Country flags in `src/app/flags` are flagcdn.com w80 PNGs (Flagpedia.net, public domain).
