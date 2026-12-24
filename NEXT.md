# NEXT steps (in order)
1. Workflow: fetch Tor Expert Bundle (pinned) → engines/tor/{tor.exe,pluggable_transports/*,data/geoip*} + licences engines/tor/docs; run tools/fenixtortest; add tor licences to licenses/SOURCES.md.
2. freetest regex «ui: mode name» expects ModeNames to end with the free entry → update to allow Tor/Fenix after it; layouttest/uitest chip rows (5+4 → 5+4+2) update.
3. tools/fenixtormutants.ps1 + CI step.
4. Push, watch CI, fix to green, report artifacts + sha256.
