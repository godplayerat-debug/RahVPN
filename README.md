<p align="center">
  <img src="assets/logo-android.png" width="120" alt="RahVPN Android">
  &nbsp;&nbsp;&nbsp;
  <img src="assets/logo-windows.png" width="120" alt="RahVPN Windows">
</p>

<h1 align="center">RahVPN</h1>
<p align="center">VPN برای ویندوز و اندروید</p>

## دانلود
- [ویندوز 0.10.6](https://github.com/godplayerat-debug/RahVPN/releases/tag/v0.10.6) — Universal، x64 و ARM64
- [اندروید 0.10.6](https://github.com/godplayerat-debug/RahVPN/releases/tag/v0.10.6) — arm64، armv7، x86_64، universal
- [همه نسخه‌ها](https://github.com/godplayerat-debug/RahVPN/releases)

## RahVPN 0.10.6 — اتصال مجدد پایدار

### باگ‌های رفع‌شده (ویندوز)
- بعد از قطع یا خطای یک اتصال، اتصال‌های بعدی دیگر وصل نمی‌شدند تا برنامه دوباره باز شود. رفع شد.
- با قطع Wi-Fi یا کابل، برنامه تا حدود یک دقیقه متوجه نمی‌شد و همچنان عبور داده نشان می‌داد. حالا قطع شبکه همان لحظه تشخیص داده می‌شود.
- چند تلاش اتصال همزمان اجرا می‌شدند و موتورهای همدیگر را می‌بستند. حالا در هر لحظه فقط یک اتصال اجرا می‌شود و قبلی کامل بسته می‌شود.
- با لغو اتصال، خطای اشتباه E102 («۹۰ ثانیه تمام شد») ثبت می‌شد. رفع شد.
- ریست بی‌مورد کارت شبکه وقتی Wi-Fi خاموش بود حذف شد.
- نسخهٔ ARM64 روی کامپیوترهای ARM به‌اشتباه پیام «نسخهٔ نادرست» نشان می‌داد. رفع شد.

### تغییرات
- ویندوز: بعد از برگشت شبکه، برنامه صبر می‌کند تا اینترنت واقعاً آماده شود و بعد خودکار دوباره وصل می‌شود.
- ویندوز: بررسی سلامت تونل سریع‌تر شد؛ تونل مرده در حدود ۱۵ ثانیه شناسایی و جایگزین می‌شود.
- ویندوز: بعد از یک اتصال ناموفق، جست‌وجوی تازهٔ سرور انجام می‌شود و سرور خراب دوباره استفاده نمی‌شود.
- ویندوز: پاک‌سازی کامل آداپتور، مسیرها و موتورها قبل از هر اتصال بررسی می‌شود.
- ویندوز: اگر اتصال مجدد خودکار در حالت WireGuard یا MASQUE دو بار شکست بخورد، یک بار همهٔ روش‌ها امتحان می‌شوند.
- ویندوز: سرعت نمایش‌داده‌شده از ترافیک واقعی محاسبه می‌شود و بدون ترافیک صفر نشان می‌دهد.
- ویندوز: لاگ‌ها روشن‌تر شدند و کدهای خطای جدید اضافه شد: E108، E109، E305، E306، E307، E308، E405، E501.
- ویندوز: بستهٔ Universal (فایل RahVPN-0.10.6-Windows.zip) شامل هر دو نسخهٔ x64 و ARM64 است و RahVPN.cmd نسخهٔ مناسب را خودش اجرا می‌کند.
- اندروید: کلید امضای برنامه عوض شد. **قبل از نصب 0.10.6 نسخهٔ قبلی را حذف کنید.**
  اثر انگشت گواهی جدید (SHA-256):
  `406b9b7c99c7e8a424839d535499b2c79b540b06f401018a2beccf69b5b08fc0`

### فایل‌ها
- ویندوز: Windows.zip (Universal)، Windows-x64.zip، Windows-arm64.zip
- اندروید: universal.apk، arm64-v8a.apk، armeabi-v7a.apk، x86_64.apk
- کد منبع کامل (GPL-3.0) همراه همین نسخه.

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
