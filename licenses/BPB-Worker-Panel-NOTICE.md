# BPB-Worker-Panel (bundled worker script)

RahVPN's «پنل‌ها» section (option «گزینه‌های حرفه‌ای», Windows src/app/Rah/BpbPanel.cs) can deploy **BPB-Worker-Panel** by
bia-pain-bache — https://github.com/bia-pain-bache/BPB-Worker-Panel — release **v5.1.1**, asset `worker.js`
(sha256 5f411c31573542a609d5172a3d2230cd8c84e709166e68dfe7211504d7634598), licensed **GPL-3.0**
(full text: BPB-Worker-Panel-LICENSE.txt). Source: https://github.com/bia-pain-bache/BPB-Worker-Panel/tree/v5.1.1

The script is shipped unmodified inside the app (src/app/bpb/worker.js). At deploy time RahVPN prepends the panel's
settings block (`const EMBEDED_SETTINGS = {...}`, the same format BPB-Wizard v3 writes) and uploads it to the user's own
Cloudflare account through the Cloudflare API with the user's own API token. The panel runs on the user's Cloudflare account;
Cloudflare's terms apply. RahVPN itself is GPL-3.0.
