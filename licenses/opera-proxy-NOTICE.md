# opera-proxy (bundled, unmodified) — RahVPN «Opera» exit

RahVPN bundles **opera-proxy** — https://github.com/Alexey71/opera-proxy (a fork of https://github.com/Snawoot/opera-proxy by
Snawoot) — release **v1.33.0** (tag commit cb98a6d50f39dc6af13df446d6064aa083aefcf9, 2026-12-16), licensed **MIT**
(full text: opera-proxy LICENSE, «Copyright (c) 2021 Snawoot»). MIT is compatible with RahVPN's GPL-3.0.

Binaries (official release assets, unmodified, sha256 checked in CI):
- Windows x64 `opera-proxy.windows-amd64.exe` sha256 `7ac851f4836b5c94e73543e48cf0032987b86ac5c63f98952a81c5a05ddcaf4e`
- Windows arm64 `opera-proxy.windows-arm64.exe` sha256 `418784e5e70b67ae5af4dba08233ecd54bb515ae4c7287f808b7b0179466053b`
- Android arm64-v8a `opera-proxy.android-arm64` sha256 `9ea31f1d1d0bea072da30ae18bd2c29b18332e18d47ada2bcf63d3acf94b4e54`
- Android armeabi-v7a `opera-proxy.android-arm` sha256 `b1f88cabc69edd10ce89a12183724b311b33a46c9e573a0c5f8641de83befb40`
- Android x86_64 (no official build): built in CI from the same tag commit with GOOS=android GOARCH=amd64 + NDK r27 clang.

What RahVPN uses it for: the manual «Opera» exit (never in «خودکار»). opera-proxy signs in anonymously to Opera's free proxy
service (SurfEasy) and serves it as a local SOCKS5 proxy. RahVPN always starts it INSIDE the method the user chose:
`-socks-mode -bind-address 127.0.0.1:<port> -proxy socks5://127.0.0.1:<the method's SOCKS> -bootstrap-dns= -country EU|AS|AM`,
so the API sign-in, the server list and every proxied connection go through WARP / the Outline or ByeDPI bypass and the filter never
sees a direct Opera connection; its own DoH bootstrap is switched off (`-bootstrap-dns=`), names are resolved by the method.

opera-proxy's Go module includes (go.mod at v1.33.0, each under its own license): Alexey71/go-http-digest-auth-client,
Alexey71/go-multierror, ncruces/go-dns, things-go/go-socks5, golang.org/x/crypto, golang.org/x/net and their dependencies.

Service terms are separate from code licences: the Opera proxy service belongs to Opera / SurfEasy; its servers are not RahVPN's.
