<p align="center">
  <img src="assets/logo-android.png" width="120" alt="RahVPN Android">
  &nbsp;&nbsp;&nbsp;
  <img src="assets/logo-windows.png" width="120" alt="RahVPN Windows">
</p>

<h1 align="center">RahVPN</h1>
<p align="center">VPN برای ویندوز و اندروید</p>

## دانلود
- [ویندوز 0.10.5](https://github.com/godplayerat-debug/RahVPN/releases/tag/windows-v0.10.5) — x64 و ARM64
- [اندروید 0.10.5](https://github.com/godplayerat-debug/RahVPN/releases/tag/android-v0.10.5) — arm64، armv7، x86_64، universal
- [همه نسخه‌ها](https://github.com/godplayerat-debug/RahVPN/releases)

## روش‌های اتصال
- **خودکار** — همهٔ روش‌ها هم‌زمان مسابقه می‌دهند (از 0.11.0 Outline و اتصال مستقیم هم)؛ اولویت با خروجی غیرایرانی
- **WireGuard** و **MASQUE** (WARP)، **Psiphon**، **خروجی غیرایرانی** (NAT64 / Psiphon)
- **Outline** (تازه در 0.11.0، ویندوز x64) — بدون سرور، با Outline SDK: جستجوی خودکار DNS رمزشده (DoH/DoT از چند اپراتور)
  و تکه‌تکه کردن ClientHello (رکورد TLS، برش/جابه‌جایی TCP)، یا انتخاب دستی یک راهبرد DNS/TLS؛ کلید Shadowsocks اختیاری.
- **اتصال مستقیم** (تازه در 0.11.0، ویندوز x64) — بدون سرور، با ByeDPI: خودکار (امتحان ترکیب‌ها برای هر سایت و به خاطر
  سپردن راه جواب‌داده)، دو رکورد TLS پیش از حرف آخر SNI، برش بعد از حرف اول SNI، برش بسته + رکورد TLS، disorder، بایت OOB،
  برش وسط SNI، چندبرشی، یا فقط DNS رمزشده (DoH).
- Outline و اتصال مستقیم هر کدام دو شاخه دارند که با هم مسابقه می‌دهند (یا یکی را دستی انتخاب کنید):
  **NAT64** — با IPv6، مقصدهای IPv4 از دروازهٔ عمومی NAT64 خارجی (level66، Trex، nat64.net، ZTVI) باز می‌شوند و سایت IP دروازه را
  می‌بیند؛ بدون IPv6 این شاخه اجرا نمی‌شود. **Psiphon** — اتصال خود Psiphon از داخل همان راهبرد عبور (و با IPv6 از NAT64) می‌رود.
  اولین شاخه‌ای که آزمون واقعی اینترنت را رد کند می‌ماند و بقیه بسته می‌شوند. اتصال دوبارهٔ خودکار نیست: بعد از قطع، خودتان «اتصال» را بزنید.
- **ترکیبی** (در دست ساخت برای 0.12.0، ویندوز x64) — گوگل و یوتیوب فقط از «مسیر گوگل» (اتصال مستقیم و بی‌سرور به IPهای تمیز لبهٔ
  گوگل با شکستن TLS از ByeDPI)؛ برای بقیهٔ سایت‌ها هر اتصال تازه هم‌زمان از اتصال مستقیم (ByeDPI، بی‌سرور، بدون NAT64/Psiphon) و
  WARP شروع می‌شود و راهی که زودتر واقعاً جواب داد برای آن سرویس تا پایان همان اتصال به خاطر سپرده می‌شود.

## ساخته‌شده با
RahVPN این ابزارهای رایگان و متن‌باز را کنار هم می‌گذارد و بین آن‌ها خودکار جابه‌جا می‌شود. از سازندگانشان سپاسگزاریم:
- [Aether](https://github.com/CluvexStudio/Aether) — اتصال WARP، MASQUE و NAT64
- [Psiphon tunnel-core](https://github.com/Psiphon-Labs/psiphon-tunnel-core) — موتور Psiphon
- [Outline SDK](https://github.com/OutlineFoundation/outline-sdk) (Jigsaw، Apache-2.0؛ sdk v0.1.1 و x v0.4.0) — موتور Outline (rah-outline)
- [ByeDPI](https://github.com/hufrea/byedpi) (MIT) — راهبردهای اتصال مستقیم (ciadpi)
- [BPB-Warp-Scanner](https://github.com/bia-pain-bache/BPB-Warp-Scanner) (bia-pain-bache، GPL-3.0) — روش اسکن نشانی‌های WARP (نسخهٔ ویندوز؛ licenses/BPB-Warp-Scanner-NOTICE.md)
- [Xray-core](https://github.com/XTLS/Xray-core) (MPL-2.0؛ از BPB-Warp-Scanner v1.1.1 (core/xray.exe)) — اسکن و اتصال WireGuard با نویز UDP
- [warpscout](https://github.com/vernette/warpscout) (vernette، MIT؛ v0.19.0) — اسکن نشانی‌های MASQUE روی HTTP/2 با آزمون داده از داخل تونل (نسخهٔ ویندوز؛ licenses/warpscout-NOTICE.md)
- [SenPaiScanner](https://github.com/MatinSenPai/SenPaiScanner) (MatinSenPai، MIT؛ v1.1.1) — روش اسکن IPهای تمیز (۴ تلاش HTTPS واقعی + آزمون نگه‌داشتن اتصال بی‌کار در برابر DPI) برای IPهای لبهٔ گوگل و کلادفلر در حالت ترکیبی (licenses/SenPaiScanner-NOTICE.md)
- [sing-box](https://github.com/SagerNet/sing-box) — تونل و مسیریابی تفکیکی
- [hev-socks5-tunnel](https://github.com/heiher/hev-socks5-tunnel) — تونل در اندروید
- [Wintun](https://www.wintun.net/) — درایور تونل در ویندوز
- [Cloudflare WARP](https://one.one.one.one/) — شبکهٔ WARP
- سرویس‌های عمومی NAT64 ([فهرست nat64.xyz](https://nat64.xyz/): level66.network، Trex، nat64.net، ZTVI) — دروازه‌های NAT64

## مجوز
RahVPN با مجوز GPL-3.0 منتشر می‌شود. موتورهای جانبی مجوز خودشان را دارند (sing-box: GPL-3.0، Outline SDK: Apache-2.0 که با GPL-3.0 سازگار است، ByeDPI: MIT،
hev-socks5-tunnel: MIT، Wintun: مجوز باینری Wintun، Aether/Psiphon: مجوزهای پروژهٔ خودشان). جزئیات نسخه‌ها در [engines/README.md](engines/README.md).

## سازندگان
- [godplayerat-debug](https://github.com/godplayerat-debug) — طراحی و توسعه
- Hark — همکار در توسعه، ساخت و تست
