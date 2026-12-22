# Third-party components in this package — licences and source

Each binary in `engines/` is shipped unmodified, with its licence text next to it. Source code:

| File | Licence | Source (exact version) |
|---|---|---|
| aether.exe | AGPL-3.0 (`aether.LICENSE-AGPL-3.0.txt`, notices `aether.THIRD-PARTY-NOTICES.txt`) | https://github.com/CluvexStudio/Aether/tree/v2.4.0 |
| psiphon-tunnel-core.exe | GPL-3.0 (`psiphon-tunnel-core.LICENSE-GPL-3.0.txt`) | https://github.com/Psiphon-Labs/psiphon-tunnel-core (as built by Aether v2.4.0) |
| sing-box.exe | GPL-3.0-or-later (`sing-box.LICENSE-GPL-3.0.txt`) | https://github.com/SagerNet/sing-box/tree/v1.14.7 |
| wintun.dll | Wintun prebuilt-binaries licence (`wintun.LICENSE.txt`); used only through its API by sing-box | https://www.wintun.net/ (0.14.1) |
| xray.exe | MPL-2.0 (`xray.LICENSE-MPL-2.0.txt`) | https://github.com/bia-pain-bache/Xray-core/tree/v25.5.16 |
| warpscout.exe | MIT (`warpscout.LICENSE-MIT.txt`, `warpscout.NOTICE.md`) | https://github.com/vernette/warpscout/tree/v0.19.0 |
| ciadpi.exe | MIT (`ciadpi.LICENSE-MIT.txt`) | ByeDPI https://github.com/hufrea/byedpi (commit 97bdf6b), vendored in RahVPN `src/byedpi` |
| opera-proxy.exe | MIT (`opera-proxy.LICENSE-MIT.txt`, `opera-proxy.NOTICE.md`) | https://github.com/Alexey71/opera-proxy/tree/v1.33.0 (fork of Snawoot/opera-proxy; release opera-proxy.windows-amd64.exe / windows-arm64.exe, sha256-pinned) |
| rah-outline.exe | RahVPN GPL-3.0 + Outline SDK Apache-2.0 (`rah-outline.LICENSE-Apache-2.0.txt`) | RahVPN `src/outline`; https://github.com/OutlineFoundation/outline-sdk |

RahVPN itself: GPL-3.0 (`LICENSE-RahVPN-GPL-3.0.txt`), source https://github.com/godplayerat-debug/RahVPN.
Font Vazirmatn: SIL OFL 1.1 (`Vazirmatn-font.LICENSE-OFL-1.1.txt`).
Iran rule-sets `geoip-ir.srs` / `geosite-ir.srs`: Chocolate4U/Iran-sing-box-rules (GPL-3.0), branch `rule-set`
(https://github.com/Chocolate4U/Iran-sing-box-rules); geosite-ir.srs is byte-identical to it, geoip-ir.srs an earlier build.
Country flags (`flags/*.png`, 80 px): flagcdn.com / Flagpedia.net, public domain (https://flagpedia.net/about).
Ported methods / lists: BPB-Warp-Scanner (GPL-3.0), SenPaiScanner (MIT), Free-v2ray-Configs (MIT) — see their NOTICE files.

Service terms are separate from code licences: the Psiphon network (Psiphon Inc.) and Cloudflare WARP are third-party services,
the «کانفیگ رایگان» servers belong to other people, and the «Opera» exit uses Opera's free proxy service (Opera / SurfEasy).
