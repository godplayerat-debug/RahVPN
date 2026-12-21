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
(https://github.com/bia-pain-bache/Xray-core/releases/tag/v25.5.16, Xray-windows-amd64.zip), MPL-2.0
(engines/xray.LICENSE-MPL-2.0.txt in the package).

## Android

The Android app uses the same method (android/app/src/main/java/com/rahvpn/app/Bpb.kt, BpbScan.kt — a Kotlin port of the same
BPB-Warp-Scanner v1.1.1 logic, branch feature/android-scanners). Its xray (jniLibs/<abi>/libxray.so) is built in CI from the
source of the same release (bia-pain-bache/Xray-core tag v25.5.16, commit e31dfe0921af80f8e3ffffc685624d12dc2ee194, MPL-2.0)
for arm64-v8a, armeabi-v7a and x86_64 with the Android NDK. The APK carries this notice, the GPL-3.0 text and Xray-core's
MPL-2.0 licence under assets/licenses/.
