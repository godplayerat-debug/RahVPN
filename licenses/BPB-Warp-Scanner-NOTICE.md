# BPB-Warp-Scanner (ported)

RahVPN's WARP WireGuard endpoint scan (src/app/Rah/BpbWarp.cs, BpbWarpScan.cs) is a C# port of
**BPB-Warp-Scanner** by bia-pain-bache — https://github.com/bia-pain-bache/BPB-Warp-Scanner
(v1.1.1, commit e03a4d6220cc924643c6262776077823cc371761), licensed GPL-3.0 (full text: BPB-Warp-Scanner-LICENSE.txt).
RahVPN itself is GPL-3.0.

Ported: endpoint generation (14 Cloudflare /24 prefixes × 54 ports), per-scan WARP registration, network-quality test and
3/5/7 retry rule, one Xray-core process with an HTTP inbound per endpoint and a WireGuard outbound dialed through a UDP-noise
freedom outbound (rand 50-100 B, 1-5 ms, ×5), real-delay HEAD http://www.gstatic.com/generate_204 with BPB's 100 ms / 200 ms
staggering and 2 s timeout, ranking by average latency.

The scan and the WireGuard connection run on **Xray-core** v25.5.16 as shipped by BPB-Warp-Scanner
(https://github.com/bia-pain-bache/BPB-Warp-Scanner/releases/download/v1.1.1/BPB-Warp-Scanner-windows-amd64.zip, core/xray.exe), MPL-2.0
(engines/xray.LICENSE-MPL-2.0.txt in the package).
