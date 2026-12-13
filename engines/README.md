# engines

Third-party engine binaries are NOT stored in this repository. The CI workflow (`ci/workflows/rahvpn.yml`) downloads them from their official releases:

| File | Source | Version |
|---|---|---|
| sing-box.exe | https://github.com/SagerNet/sing-box/releases | 1.14.7 |
| aether.exe, psiphon-tunnel-core.exe | https://github.com/CluvexStudio/Aether/releases | 2.4.0 |
| wintun.dll | https://www.wintun.net/ | 0.14.1 |

`geoip-ir.srs` and `geosite-ir.srs` are Iran rule-sets used for split tunnelling (Iranian sites go direct).
