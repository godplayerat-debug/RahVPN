# ByeDPI (vendored)

Unmodified source of ByeDPI (`ciadpi`), https://github.com/hufrea/byedpi, commit
`97bdf6b4735ae0d004bed76aee4af0372cd55ab7` (2026-12-04). License: MIT (see `LICENSE`, Copyright (c) 2024 hufrea),
compatible with RahVPN's GPL-3.0; the MIT notice ships next to the binary as `engines/ciadpi.LICENSE-MIT.txt`.

Built in CI for Windows x64 with MinGW-w64 (`make windows`), giving `engines/ciadpi.exe`. RahVPN starts it only through
`rah-outline -mode direct` (see `src/outline/direct.go`), which feeds it IP literals (DoH-resolved, NAT64-synthesized),
so ciadpi runs with `--no-domain --no-udp` on a loopback port.
