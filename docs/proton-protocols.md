# Proton VPN protocols in RahVPN — audit (2026-12-31)

Official Proton client protocols (protonvpn.com/support/how-to-change-vpn-protocols):
Smart Protocol (auto-select), WireGuard UDP, WireGuard TCP, Stealth (WireGuard over
obfuscated TLS/TCP), OpenVPN (Linux app; servers still accept .ovpn from other
clients), IKEv2 (macOS only, being phased out).

| Protocol | In RahVPN | How |
|---|---|---|
| WireGuard UDP | ✅ connect | In-app login (like Windscribe: servers auto-fetched, method ready) + official-site generator fallback (multi-download, stay-open banner), xray WireGuard outbound, both platforms |
| OpenVPN UDP/TCP | ✅ connect in-app | sing-box ≥1.14 native openvpn-client endpoint (OvpnPlan): .ovpn configs (Proton/Windscribe/VPN Gate) connect inside RahVPN on both platforms, trace-proven non-Iran exit |
| WireGuard TCP | ❌ | Proton-proprietary transport; no config file is issued for it, downloaded WireGuard configs are UDP endpoints |
| Stealth | ❌ | Proton-proprietary obfuscated TLS encapsulation; only the official client can speak it |
| IKEv2 | ❌ | macOS-only in official client and being phased out; no config issued for Windows/Android |
| Smart Protocol | ≈ | RahVPN equivalent is its own race/failover across methods, not Proton's selector |

Honest limit: "every protocol the official client supports" cannot be fully
replicated without Proton's proprietary client code. WireGuard and OpenVPN
connect in-app; Stealth/WireGuard-TCP/IKEv2 are proprietary, issue no config,
and need the official Proton app. VPN Gate volunteer relays connect through
the same OpenVPN engine with a log warning (never for sensitive accounts).
