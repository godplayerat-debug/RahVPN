# warpscout (bundled, unmodified)

RahVPN (Windows) bundles **warpscout** by Nikita S. (vernette) — https://github.com/vernette/warpscout — release
**v0.19.0** (commit 2ffee8fe30466cd08e3e4a840df8b4252ef9b287, 2026-12-06), licensed **MIT** (full text: warpscout-LICENSE.txt).
The binary is the official release asset `warpscout_0.19.0_windows_amd64.zip`, unmodified:
zip sha256 `94116bf3a5f1a27e9c042693254b1461c90fb97e699bbc9649a730955343f804`,
`warpscout.exe` sha256 `232597a2bb66c687b8a1ed60edf370fdf6cd996e3d932f7af45c71dc61d90703` (both checked in CI).

What RahVPN uses it for: finding WARP MASQUE endpoints that really pass data from the user's network, in place of RahVPN's
own MASQUE scan. RahVPN runs `warpscout register` once (its own account file under %LOCALAPPDATA%\RahVPN\warpscout) and
`warpscout scan -p masque-h2 -P -json -no-report -masque-sni <sni> -masque-attempts 3 -t 2 -jt 14 [-target <NAT64 /120s>] -n <N>`;
when no endpoint passes, `warpscout find-sni -p masque-h2` (warpscout's documented DPI step) picks the SNI for that network.
The best endpoint and the same SNI are given to the MASQUE tunnel engine (Aether: `--peer`, `--masque-sni`); warpscout does
not carry user traffic. RahVPN itself is GPL-3.0 (MIT is compatible).

warpscout's release binary is built from its Go module, which includes (go.mod at v0.19.0, each under its own license):
Diniboy1123/usque and Diniboy1123/connect-ip-go (MASQUE client), quic-go/quic-go, amnezia-vpn/amneziawg-go/v3,
charmbracelet/bubbletea, bubbles, lipgloss, x/term, muesli/termenv, golang.org/x/crypto, x/net, x/sys and their indirect
dependencies (see https://github.com/vernette/warpscout/blob/v0.19.0/go.mod and go.sum). warpscout's own credits:
Cloudflare WARP, puzige/CloudflareWarpSpeedTest, ampetelin/warp-endpoint-checker, TheyCallMeSecond/WARP-Endpoint-IP,
SagePtr/mini_quic_generator, Diniboy1123/usque, nellimonix/base-relay (its registration fallback relay), amnezia-vpn/amneziawg-go,
charmbracelet/bubbletea.

## Android (0.12.0 scanners)

RahVPN for Android ships warpscout as `lib/<abi>/libwarpscout.so` (an executable in nativeLibraryDir, like the other engines),
built in CI from the same source — tag **v0.19.0**, commit 2ffee8fe30466cd08e3e4a840df8b4252ef9b287, unmodified — with
`GOOS=android` and the Android NDK r27 clang for arm64-v8a, armeabi-v7a and x86_64 (upstream publishes only android/arm64).
Same use and settings as on Windows; the account file and per-network cache live in the app's private files
(`files/warpscout/`). This notice and warpscout-LICENSE.txt are in the APK under `assets/licenses/`.
