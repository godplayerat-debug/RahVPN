# Third-party components in this package — licences and source

Each binary in `engines/` is shipped unmodified, with its licence text next to it. Source code:

| File | Licence | Source (exact version) |
|---|---|---|
| aether.exe | AGPL-3.0 (`aether.LICENSE-AGPL-3.0.txt`, notices `aether.THIRD-PARTY-NOTICES.txt`) | https://github.com/CluvexStudio/Aether/tree/v2.4.0 |
| psiphon-tunnel-core.exe | GPL-3.0 (`psiphon-tunnel-core.LICENSE-GPL-3.0.txt`) | https://github.com/Psiphon-Labs/psiphon-tunnel-core (as built by Aether v2.4.0) |
| sing-box.exe | GPL-3.0-or-later (`sing-box.LICENSE-GPL-3.0.txt`) | https://github.com/SagerNet/sing-box/tree/v1.14.7 |
| wintun.dll | Wintun prebuilt-binaries licence (`wintun.LICENSE.txt`); used only through its API by sing-box | https://www.wintun.net/ (0.14.1) |
| xray.exe | MPL-2.0 (`xray.LICENSE-MPL-2.0.txt`) | https://github.com/bia-pain-bache/BPB-Warp-Scanner/releases/tag/v1.1.1 (core/xray.exe) |
| warpscout.exe | MIT (`warpscout.LICENSE-MIT.txt`, `warpscout.NOTICE.md`) | https://github.com/vernette/warpscout/tree/v0.19.0 |
| ciadpi.exe | MIT (`ciadpi.LICENSE-MIT.txt`) | ByeDPI https://github.com/hufrea/byedpi (commit 97bdf6b), vendored in RahVPN `src/byedpi` |
| rah-outline.exe | RahVPN GPL-3.0 + Outline SDK Apache-2.0 (`rah-outline.LICENSE-Apache-2.0.txt`) | RahVPN `src/outline`; https://github.com/OutlineFoundation/outline-sdk |
| tor/tor.exe | BSD-3-Clause (`tor/docs/tor.txt`; bundled libevent / OpenSSL / zlib: `tor/docs/libevent.txt`, `openssl.txt`, `zlib.txt`) | Tor Expert Bundle 16.0.4, tor 0.4.9.18 — https://dist.torproject.org/tor-0.4.9.18.tar.gz |
| tor/pluggable_transports/lyrebird.exe | BSD-2-Clause + GPL-3.0 parts (`tor/docs/lyrebird.txt`) | https://gitlab.torproject.org/tpo/anti-censorship/pluggable-transports/lyrebird (as built in Tor Expert Bundle 16.0.4) |

RahVPN itself: GPL-3.0 (`LICENSE-RahVPN-GPL-3.0.txt`), source https://github.com/godplayerat-debug/RahVPN.
Font Vazirmatn: SIL OFL 1.1 (`Vazirmatn-font.LICENSE-OFL-1.1.txt`).
Iran rule-sets `geoip-ir.srs` / `geosite-ir.srs`: Chocolate4U/Iran-sing-box-rules (GPL-3.0), branch `rule-set`
(https://github.com/Chocolate4U/Iran-sing-box-rules); geosite-ir.srs is byte-identical to it, geoip-ir.srs an earlier build.
Country flags (`flags/*.png`, 80 px): flagcdn.com / Flagpedia.net, public domain (https://flagpedia.net/about).
Ported methods / lists: BPB-Warp-Scanner (GPL-3.0), SenPaiScanner (MIT), Free-v2ray-Configs (MIT) — see their NOTICE files.

Service terms are separate from code licences: the Psiphon network (Psiphon Inc.) and Cloudflare WARP are third-party services,
the «کانفیگ رایگان» servers belong to other people, Tor is run by volunteers (The Tor Project), and «VPN فایرفاکس» is Mozilla's
service (Mozilla account and terms; logic ported from Firefox's IP Protection, MPL-2.0; the free-VPN sign-in follows FoxyVPN (MIT) /
firefox-vpn-client — see `tor/Tor.NOTICE.md` / NOTICE).
