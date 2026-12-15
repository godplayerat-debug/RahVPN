# حالت ترکیبی (0.12.0) — پیشرفت کار

شاخه: `feature/hybrid-0.12.0` (از head `feature/outline-0.11.0` = 52112c6). فقط ویندوز x64. مرج/تگ/ریلیز ممنوع.
کامیت‌ها با Git Data API ساخته می‌شوند (git push روی github.com احراز نمی‌شود).

## معماری (تصمیم‌ها)
- **یک موتور**: `rah-outline.exe -mode hybrid` (Go، src/outline). sing-box TUN → دو SOCKS موتور:
  - `127.0.0.1:10860` مسابقه (پیش‌فرض/final)، `127.0.0.1:10862` «مسیر گوگل» (sing-box با route rule دامنه‌های گوگل را آنجا می‌فرستد).
  - ciadpi روی 10861 (همان قرارداد پورت+1 اتصال مستقیم). WARP = دو aether: `--wg` روی 10864 و `--masque --h2` روی 10866.
- **مسابقهٔ هر اتصال** (hybrid.go): پاسخ موفق SOCKS فوراً داده می‌شود، اولین بایت‌های کاربر (ClientHello/درخواست HTTP) خوانده و
  روی هر دو راه (مستقیم = ciadpi بدون NAT64/Psiphon، WARP = aether) فرستاده می‌شود؛ اولین جواب واقعی (رکورد handshake TLS / خط وضعیت
  HTTP که صفحهٔ فیلتر 10.10.34.x نباشد) برنده است و دیگری بسته می‌شود. درخواست غیرتکرارپذیر (POST…) فقط روی اتصالِ برنده یک بار فرستاده
  می‌شود (مسابقه روی اتصال). نام سرویس: SNI یا Host، وگرنه نقشهٔ معکوس DNS خود موتور، وگرنه IP.
- **حافظه**: کلید eTLD+1 (golang.org/x/net/publicsuffix)، فقط داخل پردازش موتور؛ `h.close()` در پایان نشست (Ctrl+C قطع اپ) پاک
  می‌کند. راه به‌خاطرسپرده اگر شکست خورد → Forget + یک مسابقهٔ دوباره.
- **مسیر گوگل** (google.go): اسکن سبک IPهای لبهٔ گوگل (۱۰ بلوک AS15169، ۴۸ نمونهٔ تصادفی + IPهای جلسهٔ قبل + DoH)، کاوش = handshake
  TLS تأییدشده برای www.google.com از داخل ciadpi، ۸ تای سریع‌تر نگه داشته می‌شود (فایل `<cache>.google`). IP شکست‌خورده به ته صف
  می‌رود؛ بعد از تمام شدن IPها، IP همان DNS. googlevideo/gvt1/1e100 آدرس واقعی گره را نگه می‌دارند. دو اتصال بیکار ۱۵ ثانیه‌ای به بهترین
  IP از قبل باز است. گوگل هرگز به WARP نمی‌رود.
- **گرم کردن**: READY فقط وقتی اسکن گوگل تمام شده و مستقیم یا WARP کار کرده؛ تا ۲۰ ثانیه برای دومی صبر. بررسی دوره‌ای: مستقیم هر ۶۰ث،
  WARP هر ۳۰ث. وضعیت در خط stats: `direct= warp= google= mem= races= remembered= reraced= gl= wins=`.
- **اپ** (C#): `Mode.Hybrid` (اندیس 7)، تراشهٔ «ترکیبی» (دو ردیف چهارتایی)، توضیح زیر تراشه‌ها. `Candidate(true)` موتور + دو aether را
  هم‌زمان اجرا می‌کند، خروجی IR رد نمی‌شود. sing-box: `hybridGooglePort` → outbound `google`، rule دامنه‌های گوگل + regex
  google.<cc>، رد UDP 443، DNS با UDP به موتور. `TunPath.Hybrid`: فقط شمارندهٔ موتور + جواب واقعی (بدون معیار خروجی) → E203 کاذب نه.
  کدهای E115–E118. نسخه 0.12.0.

## تست‌ها
- Go (src/outline/hybrid_test.go): دامنه‌های گوگل، eTLD+1، SNI/Host، فقط مسیر گوگل برای گوگل (حتی کندتر)، شنوندهٔ گوگل، failover IP لبه،
  اسکن، برندهٔ مسابقه دو طرف + بسته شدن بازنده، POST یک بار، fallback به WARP (reset / blackhole / صفحهٔ فیلتر) زیر ۱ ثانیه، حافظهٔ هر
  سرویس، مسابقهٔ دوباره، پاک شدن حافظه با قطع، رد کردن پیش از READY.
- tools/hybridmutants.ps1: ۱۳ جهش (هر بخش حذف شود) → تست مربوطش باید شکست بخورد (محلی: همه kill شدند).
- tools/tuntest: موارد TunPath.Hybrid + REPRO (داوری به شیوهٔ WARP/NAT64 → E203 کاذب).
- tools/hybridtest.ps1 (CI ویندوز): موتور واقعی + ciadpi + TUN واقعی sing-box؛ فاز A با WARP واقعی (اطلاعاتی)، فاز B با WARP جانشین؛
  فایروال ciadpi را می‌بندد → WARP؛ tunverify hybrid؛ Ctrl+C اپ → حافظه پاک؛ نشست تازه خالی.
- CI: بررسی sb-hybrid.json (sing-box check + فهرست دامنه‌ها برابر `rah-outline -print-google-domains`)، layouttest با تراشهٔ ترکیبی.
- محلی (Linux arm64): go test، اجرای واقعی موتور با ciadpi ساخته‌شده با zig و WARP جانشین — همهٔ مسیرها کار کردند.

## وضعیت
- [x] موتور hybrid + تست‌های Go + جهش‌ها (محلی سبز)
- [x] اپ C# (Mode/UI/Candidate/SingBoxConfig/TunCheck/Errors) — بیلد محلی net48 موفق؛ tuntest محلی سبز
- [x] CHANGELOG-0.12.0 (پیش‌نویس)
- [ ] پوش اول و دنبال کردن CI تا سبز
- [ ] بازبینی کامل diff بعد از سبز شدن

## یادداشت اجرا
- اجرای ۱ (۱۵ دسامبر، از ۱۹:۳۹ تهران): همهٔ بالا؛ پوش اول.
