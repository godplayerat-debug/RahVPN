<p align="center">
  <img src="assets/logo-android.png" width="120" alt="RahVPN Android">
  &nbsp;&nbsp;&nbsp;
  <img src="assets/logo-windows.png" width="120" alt="RahVPN Windows">
</p>

<h1 align="center">RahVPN</h1>
<p align="center">VPN برای ویندوز و اندروید</p>

## دانلود
- [ویندوز 0.11.9](https://github.com/godplayerat-debug/RahVPN/releases/tag/windows-v0.11.9) — Universal، x64 و ARM64
- [اندروید 0.11.9](https://github.com/godplayerat-debug/RahVPN/releases/tag/android-v0.11.9) — arm64، armv7، x86_64، universal
- [همه نسخه‌ها](https://github.com/godplayerat-debug/RahVPN/releases)

> **کاربران 0.10.6 و قدیمی‌تر:** بررسی به‌روزرسانی در این نسخه‌ها نسخهٔ جدید را نمی‌بیند. نسخهٔ 0.11.9 را از لینک‌های بالا دستی دانلود و روی همان نصب کنید (کلید امضا یکی است).

## RahVPN 0.11.9 — راه خروج، انتخاب هوشمند روش و اتصال پایدار

### راه خروج و نوع اتصال
- «راه خروج» در اتصال مستقیم: «خودکار (پیشنهادی)»، «مستقیم (بدون سرور)»، «از راه Psiphon (با سرور)» و «از راه NAT64 (دروازهٔ عمومی)». در «خودکار» خروجی خارجی ترجیح دارد.
- «نوع اتصال» در تنظیمات: «اسکن سریع و اتصال سریع» (پیش‌فرض) یا «اسکن کامل تا زمان تعیین‌شده»؛ «زمان اسکن» ۱۰، ۲۰، ۳۰ ثانیه یا بدون محدودیت.
- حالت ترکیبی (Hybrid): سرویس‌های تحریمی گوگل (Play، Firebase، Gemini) فقط از WARP می‌روند و با آی‌پی ایرانی باز نمی‌شوند.

### انتخاب هوشمندتر روش
- مسابقهٔ دومرحله‌ای: اول پینگ هر روش و بهترینِ هر خانواده، بعد آزمون تاخیر HTTPS و سنجش سرعت برای برترین‌ها.
- خروجی خارجی بر خروجی ایرانی ترجیح دارد؛ «سایفون مستقیم» فقط وقتی برنده می‌شود که به‌وضوح بهتر باشد.
- وقتی DNS رمزشده بسته است، DNS روی TCP 53 استفاده می‌شود.

### پایداری اتصال
- پایش پیوستهٔ عبور داده، ترمیم سریع و اتصال دوبارهٔ خودکار (حداکثر ۳ بار در ۵ دقیقه).
- روشی که داده رد نمی‌کند ۱۰ دقیقه روی همان شبکه کنار می‌ماند.
- ویندوز: به‌روزرسانی داخل برنامه. اندروید: رفع بسته شدن ناگهانی روی اندروید ۱۴ و پایین‌تر.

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
- [hev-socks5-tunnel](https://github.com/heiher/hev-socks5-tunnel) 2.20.0 (اندروید)

## ساخته‌شده با
RahVPN این ابزارهای رایگان و متن‌باز را کنار هم می‌گذارد و بین آن‌ها خودکار جابه‌جا می‌شود. از سازندگانشان سپاسگزاریم:
- [Aether](https://github.com/CluvexStudio/Aether) — اتصال WARP، MASQUE و NAT64
- [Psiphon tunnel-core](https://github.com/Psiphon-Labs/psiphon-tunnel-core) — موتور Psiphon
- [sing-box](https://github.com/SagerNet/sing-box) — تونل و مسیریابی تفکیکی
- [hev-socks5-tunnel](https://github.com/heiher/hev-socks5-tunnel) — تونل در اندروید
- [Wintun](https://www.wintun.net/) — درایور تونل در ویندوز
- [Cloudflare WARP](https://one.one.one.one/) — شبکهٔ WARP

## سازندگان
- [godplayerat-debug](https://github.com/godplayerat-debug) — طراحی و توسعه
- Hark — همکار در توسعه، ساخت و تست
