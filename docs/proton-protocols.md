# Proton VPN protocols in RahVPN — audit (2026-12-31)

Official Proton client protocols (protonvpn.com/support/how-to-change-vpn-protocols):
Smart Protocol (auto-select), WireGuard UDP, WireGuard TCP, Stealth (WireGuard over
obfuscated TLS/TCP), OpenVPN (Linux app; servers still accept .ovpn from other
clients), IKEv2 (macOS only, being phased out).

| Protocol | In RahVPN | How |
|---|---|---|
| WireGuard UDP | ✅ connect | Official-site generator download (multi-download, stay-open banner), xray WireGuard outbound, both platforms |
| OpenVPN UDP/TCP | ⚠️ capture/store, official-app connect | Server-list .ovpn downloads are captured multi-download, parsed (remote/proto/port/auth), stored encrypted (DPAPI/SecureStore). No OpenVPN engine exists in xray/sing-box, so connection runs in the official OpenVPN app with the account's OpenVPN username/password. Not an in-app tunnel yet |
| WireGuard TCP | ❌ | Proton-proprietary transport; no config file is issued for it, downloaded WireGuard configs are UDP endpoints |
| Stealth | ❌ | Proton-proprietary obfuscated TLS encapsulation; only the official client can speak it |
| IKEv2 | ❌ | macOS-only in official client and being phased out; no config issued for Windows/Android |
| Smart Protocol | ≈ | RahVPN equivalent is its own race/failover across methods, not Proton's selector |

Honest limit: "every protocol the official client supports" cannot be fully
replicated without Proton's proprietary client code. What is feasible from
official downloads — WireGuard (in-app connect) and OpenVPN (capture/store +
official-app connect) — is implemented. Stealth/WireGuard-TCP/IKEv2 need the
official Proton app.
