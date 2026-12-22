# BPB-Worker-Panel (bundled, deployed to the user's own Cloudflare account)

RahVPN 0.12.2 «گزینه‌های حرفه‌ای» → «پنل‌ها» → «ساخت پنل BPB» uploads **BPB-Worker-Panel** by bia-pain-bache
(https://github.com/bia-pain-bache/BPB-Worker-Panel) to the user's OWN Cloudflare account with the user's own API token.
Version **v5.1.1** (tag commit ef09bd95d251cef6c47eff023ba7e48225a2db30), release asset `worker.js`, 404293 bytes,
sha256 5f411c31573542a609d5172a3d2230cd8c84e709166e68dfe7211504d7634598
(https://github.com/bia-pain-bache/BPB-Worker-Panel/releases/download/v5.1.1/worker.js), licensed GPL-3.0
(full text: BPB-Worker-Panel.LICENSE-GPL-3.0.txt). It is bundled unmodified as assets/bpb/worker.js; the app checks size + sha256
before every upload. Corresponding source: the v5.1.1 tag of the repository above (src/, scripts/, package.json).

Like BPB-Wizard v3 (https://github.com/bia-pain-bache/BPB-Wizard), RahVPN prepends a settings block
(`const EMBEDED_SETTINGS = {...};` with the account id / email / API token, a random VLESS UUID, Trojan password and secure path,
plus 50–150 inert `let` lines) to the unmodified worker; the worker itself is not changed. The API token is therefore stored inside
the user's worker script (BPB's own design: the panel redeploys itself when its settings change). RahVPN never sends the token anywhere
except api.cloudflare.com. RahVPN itself is GPL-3.0.
