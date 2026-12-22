<p align="center">
  <img src="assets/logo-android.png" width="120" alt="RahVPN Android">
  &nbsp;&nbsp;&nbsp;
  <img src="assets/logo-windows.png" width="120" alt="RahVPN Windows">
</p>

<h1 align="center">RahVPN</h1>
<p align="center">VPN برای ویندوز و اندروید</p>

## دانلود
- [ویندوز 0.12.0](https://github.com/godplayerat-debug/RahVPN/releases/tag/windows-v0.12.0) — Universal، x64 و ARM64
- [اندروید 0.12.0](https://github.com/godplayerat-debug/RahVPN/releases/tag/android-v0.12.0) — arm64، armv7، x86_64، universal
- [همه نسخه‌ها](https://github.com/godplayerat-debug/RahVPN/releases)

> **کاربران 0.10.6 و قدیمی‌تر:** بررسی به‌روزرسانی در این نسخه‌ها نسخهٔ جدید را نمی‌بیند. نسخهٔ 0.12.0 را از لینک‌های بالا دستی دانلود و روی همان نصب کنید (کلید امضا یکی است).

## RahVPN 0.12.0 — کانفیگ رایگان، اسکن WARP و ترمیم خودکار موتور

### کانفیگ رایگان
- حالت «کانفیگ رایگان» (فقط دستی، هیچ‌وقت در حالت خودکار): کانفیگ‌های عمومی Xray با آینه‌های jsDelivr، کش، انتخاب مرحله‌ای، بهترین کانفیگ + ۳ پشتیبان گرم و انتخاب «کشور کانفیگ».
- «کانفیگ رایگان» به‌عنوان راه خروج دستی در WireGuard/MASQUE، حالت ترکیبی و Outline/اتصال مستقیم هم هست.

### اسکن و پایداری
- اسکن WARP به روش BPB-Warp-Scanner و اسکن MASQUE با warpscout؛ حداکثر ۲ اسکن هم‌زمان.
- ترمیم خودکار موتور: اگر موتور بسته شود یا گیر کند، تونل پایین می‌آید، موتور دوباره اجرا می‌شود و تونل برمی‌گردد.
- مهلت پیش‌فرض «خودکار (حداقل ۱۰ ثانیه)»؛ تشخیص سریع‌تر قطعی داده؛ رفع E203 اشتباه در کانفیگ رایگان.
- ردیف «مسیر کلادفلر» حذف شد و کش مسیر برای هر شبکه جداست. رفتار Psiphon تغییری نکرده.

### فایل‌ها
- ویندوز: Windows.zip (Universal)، Windows-x64.zip، Windows-arm64.zip (فقط برای کامپیوترهای ARM)
- اندروید: arm64-v8a.apk (گوشی‌های جدید)، armeabi-v7a.apk (قدیمی)، universal.apk (اگر نمی‌دانید)، x86_64.apk (شبیه‌ساز)؛ حداقل اندروید ۷.۰
- اثر انگشت گواهی اندروید (SHA-256): `406b9b7c99c7e8a424839d535499b2c79b540b06f401018a2beccf69b5b08fc0`
- کد منبع کامل (GPL-3.0) در همین مخزن؛ بخش «کد منبع» را ببینید.

## کد منبع

همهٔ کد منبع RahVPN در همین مخزن است و با مجوز GPL-3.0 منتشر می‌شود. هر فایل نسخه‌ها مستقیم از همین کد و با GitHub Actions ساخته می‌شود؛ هر ریلیس به همان تگی اشاره دارد که از آن ساخته شده.

| بخش | مسیر |
|---|---|
| برنامهٔ ویندوز (C# / .NET) | `src/app/` |
| برنامهٔ اندروید (Kotlin) | `android/` |
| ورکر آمار و گزارش خطا (Cloudflare) | `worker/worker.js` |
| ساخت و تست خودکار | `.github/workflows/` |
| اسکریپت اجرای Universal و تست‌ها | `tools/` |

**ساخت:**
- ویندوز: `dotnet build src/app/RahVPN.csproj -c Release --configfile NuGet.Config`
- اندروید: `gradle -p android assembleRelease`
- مراحل کامل (دانلود موتورها، امضا، تست) در `.github/workflows/rahvpn.yml` و `.github/workflows/android.yml` است.

**موتورهای شخص ثالث** در مخزن نگه داشته نمی‌شوند و هنگام ساخت از نسخه‌های رسمی خودشان دانلود می‌شوند (جزئیات در `engines/README.md`):
- [sing-box](https://github.com/SagerNet/sing-box) 1.14.7
- [Aether](https://github.com/CluvexStudio/Aether) 2.4.0 (همراه psiphon-tunnel-core)
- [wintun](https://www.wintun.net/) 0.14.1
- [Xray-core](https://github.com/XTLS/Xray-core) 25.5.16 (کانفیگ رایگان و اسکن WARP)
- [warpscout](https://github.com/vernette/warpscout) (اسکن MASQUE)
- [hev-socks5-tunnel](https://github.com/heiher/hev-socks5-tunnel) 2.20.0 (اندروید)

## ساخته‌شده با
RahVPN این ابزارهای رایگان و متن‌باز را کنار هم می‌گذارد و بین آن‌ها خودکار جابه‌جا می‌شود. از سازندگانشان سپاسگزاریم:
- [Aether](https://github.com/CluvexStudio/Aether) — اتصال WARP، MASQUE و NAT64
- [Psiphon tunnel-core](https://github.com/Psiphon-Labs/psiphon-tunnel-core) — موتور Psiphon
- [sing-box](https://github.com/SagerNet/sing-box) — تونل و مسیریابی تفکیکی
- [hev-socks5-tunnel](https://github.com/heiher/hev-socks5-tunnel) — تونل در اندروید
- [Wintun](https://www.wintun.net/) — درایور تونل در ویندوز
- [Xray-core](https://github.com/XTLS/Xray-core) — کانفیگ رایگان و اسکن WARP
- [BPB-Warp-Scanner](https://github.com/bia-pain-bache/BPB-Warp-Scanner) و [warpscout](https://github.com/vernette/warpscout) — اسکن نشانی‌های WARP و MASQUE
- [Free-v2ray-Configs](https://github.com/0xRadikal/Free-v2ray-Configs) — منبع کانفیگ‌های رایگان
- [Cloudflare WARP](https://one.one.one.one/) — شبکهٔ WARP

## سازندگان
- [godplayerat-debug](https://github.com/godplayerat-debug) — طراحی و توسعه
- Hark — همکار در توسعه، ساخت و تست
