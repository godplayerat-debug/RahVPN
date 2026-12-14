<p align="center">
  <img src="assets/logo-android.png" width="120" alt="RahVPN Android">
  &nbsp;&nbsp;&nbsp;
  <img src="assets/logo-windows.png" width="120" alt="RahVPN Windows">
</p>

<h1 align="center">RahVPN</h1>
<p align="center">VPN برای ویندوز و اندروید</p>

## دانلود
- [ویندوز 0.10.6](https://github.com/godplayerat-debug/RahVPN/releases/tag/windows-v0.10.6) — Universal، x64 و ARM64
- [اندروید 0.10.6](https://github.com/godplayerat-debug/RahVPN/releases/tag/android-v0.10.6) — arm64، armv7، x86_64، universal
- [همه نسخه‌ها](https://github.com/godplayerat-debug/RahVPN/releases)

## RahVPN 0.10.6 — اتصال پایدارتر

### باگ‌های رفع‌شده (ویندوز)
- بعد از قطع یا خطای یک اتصال، اتصال‌های بعدی دیگر وصل نمی‌شدند تا برنامه دوباره باز شود. رفع شد.
- چند تلاش اتصال همزمان اجرا می‌شدند و موتورهای همدیگر را می‌بستند. حالا در هر لحظه فقط یک اتصال اجرا می‌شود و قبلی کامل بسته می‌شود.
- با لغو اتصال، خطای اشتباه E102 («۹۰ ثانیه تمام شد») ثبت می‌شد. رفع شد.
- ریست بی‌مورد کارت شبکه وقتی Wi-Fi خاموش بود حذف شد.
- نسخهٔ ARM64 روی کامپیوترهای ARM به‌اشتباه پیام «نسخهٔ نادرست» نشان می‌داد. رفع شد.

### تغییرات
- ویندوز و اندروید: اتصال مجدد خودکار حذف شد. اگر اتصال افتاد، برنامه قطع را نشان می‌دهد (یا در لاگ اعلام می‌کند) و با زدن «اتصال» دوباره وصل می‌شوید.
- ویندوز و اندروید: بخش اعلان‌ها اضافه شد؛ دکمهٔ کوچک زنگوله با عدد قرمز اعلان‌های جدید را نشان می‌دهد.
- ویندوز: هر اتصال تازه با جست‌وجوی تازهٔ سرور شروع می‌شود و سرور خراب دوباره استفاده نمی‌شود.
- ویندوز: پاک‌سازی کامل آداپتور، مسیرها و موتورها قبل از هر اتصال بررسی می‌شود.
- ویندوز: سرعت نمایش‌داده‌شده از ترافیک واقعی محاسبه می‌شود و بدون ترافیک صفر نشان می‌دهد.
- ویندوز: لاگ‌ها روشن‌تر شدند و کدهای خطای جدید اضافه شد.
- ویندوز: بستهٔ Universal (فایل RahVPN-0.10.6-Windows.zip) شامل هر دو نسخهٔ x64 و ARM64 است و RahVPN.cmd نسخهٔ مناسب را خودش اجرا می‌کند.
- اندروید: کلید امضای برنامه عوض شد. **قبل از نصب 0.10.6 نسخهٔ قبلی را حذف کنید.**
  اثر انگشت گواهی جدید (SHA-256):
  `406b9b7c99c7e8a424839d535499b2c79b540b06f401018a2beccf69b5b08fc0`

### فایل‌ها
- ویندوز: Windows.zip (Universal)، Windows-x64.zip، Windows-arm64.zip
- اندروید: universal.apk، arm64-v8a.apk، armeabi-v7a.apk، x86_64.apk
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
