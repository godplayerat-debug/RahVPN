# Free-v2ray-Configs (subscription lists used)

RahVPN's manual method «کانفیگ رایگان» (Windows, src/app/Rah/FreeConfig.cs + FreeConfigScan.cs) downloads the public
per-country subscription lists of **Free-v2ray-Configs** by 0xRadikal (@Raydikalx) —
https://github.com/0xRadikal/Free-v2ray-Configs — folder `Countries/` (one file per server country, e.g.
`Countries/Germany.txt`), licensed **MIT** (full text: Free-v2ray-Configs-LICENSE.txt, "Copyright (c) 2026 0xRadikal").

The lists are fetched at connect time from raw.githubusercontent.com, with the jsDelivr mirror
(cdn.jsdelivr.net/gh/0xRadikal/Free-v2ray-Configs@main/...) as fallback, and cached on the user's disk. No list is bundled.
The configs are third-party public servers run by unknown operators: RahVPN tests them (TCP/TLS reach, a real HTTP request
through Xray with an exit-country check, a 256 KB download) before use, but does not vouch for them. RahVPN itself is GPL-3.0.
