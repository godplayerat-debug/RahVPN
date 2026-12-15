# ByeDPI (vendored)

Source of ByeDPI (`ciadpi`), unmodified in this folder,, https://github.com/hufrea/byedpi, commit
`97bdf6b4735ae0d004bed76aee4af0372cd55ab7` (2026-12-04). License: MIT (see `LICENSE`, Copyright (c) 2024 hufrea),
compatible with RahVPN's GPL-3.0; the MIT notice ships next to the binary as `engines/ciadpi.LICENSE-MIT.txt`.

Built in CI for Windows x64 with MinGW-w64 (`make windows`), giving `engines/ciadpi.exe`. RahVPN starts it only through
`rah-outline -mode direct` (see `src/outline/direct.go`), which feeds it IP literals (DoH-resolved, NAT64-synthesized),
so ciadpi runs with `--no-domain --no-udp` on a loopback port.

## RahVPN patch (applied at build time)

`src/byedpi-patches/0001-windows-ctrl-c-dumps-cache.patch` (same MIT terms) is applied by CI before the Windows build.
On Windows `shutdown()` of a listening socket does not wake `WSAPoll`, so Ctrl+C never ended ciadpi's loop, the app
killed it after 3 s and the `--cache-file` dump ("which strategy worked for each site") was never written. The patch
sets a flag and pokes the listener with a loopback connect; the accept handler then ends the loop and `main()` dumps
the cache exactly as upstream does on Linux. CI runs `TestDirectRememberAfterFirstStrategyFails` against the patched
binary (must pass) and, for information, against an unpatched build.

RahVPN gives every `--auto` group its own `--cache-file <cache>.<N>` (the option is per group in ByeDPI); see
`autoGroupArgs` in `src/outline/direct.go`.
