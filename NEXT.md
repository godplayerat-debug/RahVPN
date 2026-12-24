# NEXT steps (in order)
1. Mode enum: append `Tor` (=9) and `Fenix` (=10) in Mode.cs; ModeNames in MainForm.cs line ~122.
2. Engines.cs `Candidate.For`: Mode.Tor → one Candidate running tor.exe with torrc from TorPlan (engines/tor/…); RunTorAsync: write torrc,
   Spawn, read Bootstrapped % → Stage, ProbeTraceAsync(Port) until ok; Foreign = true. Mode.Fenix → http-proxy candidate (see HANDOFF).
3. Errors.cs: new codes (E170 no valid manual bridge, E171 tor bootstrap timeout, E180 Mozilla login needed, E181 not entitled,
   E182 quota, E183 region unavailable (451), E184 guardian server error).
4. MainForm: Tor transport combo + bridges textbox (manual); Fenix sign-in button + warning dialog.
5. Methods.Apply/Lines: tor.transport, tor.bridges(base64), fenix token stored DPAPI-protected.
6. CI .github/workflows/rahvpn.yml: fetch Tor Expert Bundle (sha256 pinned above), copy tor/ + licences (docs/*.txt) to engines/tor;
   licenses/SOURCES.md entries; csproj Version 0.13.0; rah-outline -X main.version=0.13.0.
7. tools/tortest + tools/tormutants.ps1 (follow tools/freetest + freemutants.ps1 pattern); add to tools/suite.
8. Push, watch CI, fix to green, report artifacts + sha256.
