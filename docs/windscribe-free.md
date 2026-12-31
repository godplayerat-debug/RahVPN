# Windscribe رایگان در RahVPN

شاهد میدانی 2026-12-31: حساب رایگان روی Config Generator با قفل Pro روبه‌رو شد.

## نتیجهٔ بررسی منابع رسمی Windscribe
- سازندهٔ کانفیگ WireGuard/OpenVPN/IKEv2 فقط برای حساب پولی Pro یا Build-A-Plan است؛ حساب رایگان کانفیگ دستی نمی‌دهد.
  - https://windscribe.com/knowledge-base/articles/where-do-i-access-my-wireguard-configs
  - https://windscribe.com/blog/free-vs-pro-accounts/
  - https://windscribe.com/knowledge-base/articles/what-routers-are-supported-by-windscribe
- سهمیهٔ رایگان: بدون حساب ۲ گیگابایت/ماه، با تأیید ایمیل ۱۰ گیگابایت/ماه.

## مسیر فعلی (تصمیم مالک، 2026-12-31)
- دکمهٔ Windscribe اول نوع حساب را می‌پرسد.
- **رایگان**: ورود داخل خود RahVPN باز می‌شود — نام کاربری/رمز/کد دومرحله‌ای و کپچای ASCII خود Windscribe
  (`AuthToken/login` با `captcha_type=ascii`، بعد `Session`). رمز فقط در همان یک درخواست ورود است؛ ذخیره و
  لاگ نمی‌شود و فقط نشست (session hash) با DPAPI روی همان کامپیوتر می‌ماند.
- بعد از ورود، از API رسمی کلاینت Windscribe (`https://api.windscribe.com/`؛ شکل درخواست‌ها از سورس عمومی
  wsnet/Desktop-App) این‌ها گرفته می‌شوند: `Session` (وضعیت/سهمیه)، `Inventory/locations` و
  `Inventory/servers`، `PortMap`، `WgConfigs/init` با کلید عمومی X25519 ساخته‌شده روی دستگاه (کلید خصوصی
  از دستگاه بیرون نمی‌رود) → کانفیگ‌های WireGuard در WgStore، و `ServerCredentials` + `ServerConfigs` →
  کانفیگ‌های OpenVPN در WgStore (AddOvpn). تازه‌کردن فقط کانفیگ‌های همین مسیر (`ws-api-`) را جایگزین می‌کند.
- **پولی**: سازندهٔ کانفیگ سایت رسمی مثل قبل باز می‌شود و کانفیگ داخل RahVPN گرفته می‌شود؛ دست نخورده مانده است.
- افزونهٔ رسمی مرورگر هم مثل قبل یک ردیف جدا دارد (فقط ترافیک همان مرورگر).

Android: same in-app login (SecureStore session, SOCKS uplink when connected).
