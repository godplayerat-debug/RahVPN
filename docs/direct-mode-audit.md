# Direct mode audit (2026-12-31, Ghost first)

Field: direct-ghost intermediate 10897 (ByeDPI) always timed out (4 tries,
19.6 s), API never called, then serial direct API hit E191
NullReferenceException; uplink race (wg/psiphon/free/fenix) eventually won via
Fenix JP, ping probe 0/3 timed out, REALITY Singapore connected in 69 s.

Fixes:
- Ghost API path is now a parallel race from the start: direct API probe vs
  intermediate readiness (Win+Android); first proven TCP+TLS path wins, no
  serial 19.6 s wait. Neither = cached server list in REALITY-direct.
- NRE guards: token refresh and both race arms can no longer throw into the
  connect path (exceptions become a failed arm / cached token).
- Ping probe budget cut 4.5 s -> 3.0 s (timeout 4.0 -> 2.8 s): a 0/3 probe no
  longer burns the full old budget before tunnel creation.
- Ghost WireGuard transport: pick/outbound/peer-exclude covered by unit tests
  (ghost wg outbound, transport order reality->wireguard, WG-only pick).
- MASQUE: WARP routes (wg/masque/hybrid) share WarpRoutes; MASQUE candidate
  construction unchanged, covered by existing race/unit CI.
- Other direct branches (pure/nat64/psiphon/free): fixed ports, ciadpi helper,
  direct-strategy auto; no serial intermediate wait in their path. Their
  field behaviour still needs Iran testing — not claimed fixed.
