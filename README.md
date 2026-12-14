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
- **خودکار** — همهٔ روش‌ها هم‌زمان؛ اولویت با خروجی غیرایرانی (Outline فقط پشتیبان دیر ویندوز است و مسابقه را کند نمی‌کند)
- **WireGuard** و **MASQUE** (WARP)، **Psiphon**، **خروجی غیرایرانی** (NAT64 / Psiphon)
- **Outline (عبور از فیلتر DNS/SNI)** — تازه در 0.11.0: موتور ساخته‌شده با Outline SDK؛ DNS رمزشده (DoH/DoT، مسابقهٔ چند DNS)
  و تکه‌تکه کردن ClientHello (TLS record fragmentation، TCP split/disorder). اگر اینترنت شما IPv6 دارد، مقصدهای IPv4 از
  دروازهٔ عمومی NAT64 خارجی باز می‌شوند و سایت‌ها IP آن دروازه را می‌بینند نه IP شما؛ بدون IPv6 فقط فیلتر DNS/SNI دور زده
  می‌شود و IP عوض نمی‌شود. سایت‌های ایرانی (.ir، بانک‌ها) مثل بقیهٔ روش‌ها مستقیم می‌روند.

## ساخته‌شده با
RahVPN این ابزارهای رایگان و متن‌باز را کنار هم می‌گذارد و بین آن‌ها خودکار جابه‌جا می‌شود. از سازندگانشان سپاسگزاریم:
- [Aether](https://github.com/CluvexStudio/Aether) — اتصال WARP، MASQUE و NAT64
- [Psiphon tunnel-core](https://github.com/Psiphon-Labs/psiphon-tunnel-core) — موتور Psiphon
- [Outline SDK](https://github.com/OutlineFoundation/outline-sdk) (Jigsaw، Apache-2.0؛ sdk v0.1.1 و x v0.4.0) — موتور Outline (rah-outline)
- [sing-box](https://github.com/SagerNet/sing-box) — تونل و مسیریابی تفکیکی
- [hev-socks5-tunnel](https://github.com/heiher/hev-socks5-tunnel) — تونل در اندروید
- [Wintun](https://www.wintun.net/) — درایور تونل در ویندوز
- [Cloudflare WARP](https://one.one.one.one/) — شبکهٔ WARP
- سرویس‌های عمومی NAT64 ([فهرست](https://v6tools.kasperd.dk/nat64handoff/service)) — دروازه‌های NAT64

## مجوز
RahVPN با مجوز GPL-3.0 منتشر می‌شود. موتورهای جانبی مجوز خودشان را دارند (sing-box: GPL-3.0، Outline SDK: Apache-2.0 که با GPL-3.0 سازگار است،
hev-socks5-tunnel: MIT، Wintun: مجوز باینری Wintun، Aether/Psiphon: مجوزهای پروژهٔ خودشان). جزئیات نسخه‌ها در [engines/README.md](engines/README.md).

## سازندگان
- [godplayerat-debug](https://github.com/godplayerat-debug) — طراحی و توسعه
- Hark — همکار در توسعه، ساخت و تست
