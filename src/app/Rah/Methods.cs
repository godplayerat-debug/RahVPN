using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Rah;

/// <summary>یک گزینهٔ قابل انتخاب در رابط: شناسهٔ ثابت (برای موتور و تنظیمات)، عنوان فارسی و توضیح یک‌خطی.</summary>
internal sealed class Opt
{
	internal readonly string Id, Title, Desc, Short;
	/// <param name="shortDesc">0.11.6 fix (مورد ۶): توضیح کوتاه زیر کومبو (یک خط ۲۴۶ پیکسلی)؛ توضیح کامل در فهرست باز و راهنمای موس.
	/// قبلاً چهار توضیح زیر کومبو با «…» بریده می‌شدند.</param>
	internal Opt(string id, string title, string desc, string shortDesc = null) { Id = id; Title = title; Desc = desc; Short = shortDesc; }
	/// <summary>متن زیر کومبو.</summary>
	internal string Hint => Short ?? Desc;
	public override string ToString() => Title;
}

/// <summary>
/// v0.11.0: تنظیمات دو روش بدون سرور «Outline» و «اتصال مستقیم» (ByeDPI) و فهرست گزینه‌های رابط.
/// هر روش دو شاخه دارد که با هم مسابقه می‌دهند: Psiphon (اتصال خود Psiphon از راهبرد عبور، و با IPv6 از NAT64، رد می‌شود)
/// و NAT64 (مقصد IP دروازهٔ عمومی NAT64 خارجی را می‌بیند؛ فقط وقتی اینترنت IPv6 دارد).
/// </summary>
internal static class Methods
{
	/// <summary>0.12.0-free-route: id of the «کانفیگ رایگان» exit in every manual route list (Outline / Direct exit, WARP route, hybrid parts).</summary>
	internal const string FreeRoute = "free";
	/// <summary>v0.11.1: «راه خروج» Outline و اتصال مستقیم؛ شناسه‌ها همان شاخه‌های قدیمی (race/psiphon/nat64) تا تنظیمات ذخیره‌شده بماند.</summary>
	internal static readonly Opt[] Branches =
	{
		new("race", "خودکار (پیشنهادی)", "مستقیم واقعی (بدون سرور)، Psiphon و (با IPv6) NAT64 هم‌زمان؛ اولی که واقعاً وصل شد می‌ماند", "مستقیم، Psiphon و NAT64 هم‌زمان؛ اولی می‌ماند"),
		new("direct", "مستقیم (بدون سرور)", "فقط اینترنت خود شما با همین راهبرد عبور؛ بدون NAT64 و بدون Psiphon (خروجی ایران)", "فقط اینترنت خود شما؛ بی NAT64 و Psiphon"),
		new("psiphon", "Psiphon", "خروج با Psiphon از داخل همین راهبرد عبور؛ کشور خروج را پایین‌تر انتخاب کنید", "خروج با Psiphon؛ کشور را پایین انتخاب کنید"),
		new("nat64", "NAT64", "خروج از دروازهٔ عمومی NAT64 (سرور عمومی دیگران؛ مستقیم نیست) — فقط با اینترنت IPv6", "دروازهٔ عمومی NAT64، مستقیم نیست؛ فقط IPv6"),
		// 0.12.0-free-route (owner's request 2026-12-22): «کانفیگ رایگان» as an exit like Psiphon / NAT64 — xray with the picked public config dials through this engine
		new(FreeRoute, "کانفیگ رایگان", "خروج از سرورهای عمومی «کانفیگ رایگان» که از داخل همین راهبرد عبور وصل می‌شوند (مستقیم نیست)؛ کشور در حالت «کانفیگ رایگان»", "کانفیگ رایگان از داخل همین راهبرد؛ مستقیم نیست"),
		new(GhostPlan.Id, "Ghostunnel", "خروج از Ghostunnel که از داخل همین راهبرد عبور وصل می‌شود (مستقیم نیست)؛ کشور و پروتکل در حالت «Ghostunnel»", "Ghostunnel از داخل همین راهبرد؛ مستقیم نیست"),
	};

	/// <summary>
	/// 0.11.6 exit-prefs (درخواست کاربر ۲۰۲۶-۱۲-۱۹، «همون گزینه‌های قبلی حالت مستقیم رو برگردون»): «راه خروج» حالت «اتصال مستقیم» دوباره
	/// چهار گزینه دارد (در 0.11.6 به یک گزینه کم شده بود). پیش‌فرض «خودکار» است: مستقیم بی‌سرور، Psiphon و (با IPv6) NAT64 با هم
	/// می‌سنجند و خروجی خارجی ترجیح دارد (RaceJudge.PrefersForeign، ۲ برابر + ۲۰۰). عنوان گزینه‌های با سرور صادق است: «مستقیم» یا
	/// «بی‌سرور» فقط برای خود اتصال مستقیم. شناسه‌ها همان Branches (race / direct / psiphon / nat64) تا تنظیم ذخیره‌شده بماند.
	/// </summary>
	internal static readonly Opt[] DirectModeBranches =
	{
		new("race", "خودکار (پیشنهادی)", "مستقیم بی‌سرور، Psiphon و (با IPv6) NAT64 با هم سنجیده می‌شوند؛ خروجی خارجی ترجیح دارد", "هر سه با هم؛ خروجی خارجی ترجیح دارد"),
		new("direct", "مستقیم (بدون سرور)", "فقط اینترنت خود شما با همین راهبرد عبور؛ بدون NAT64 و بدون Psiphon (خروجی ایران)", "فقط اینترنت خود شما؛ بی NAT64 و Psiphon"),
		new("psiphon", "از راه Psiphon (با سرور)", "عبور با همین راهبرد و خروج از سرورهای Psiphon (مستقیم نیست)؛ کشور خروج را پایین‌تر انتخاب کنید", "خروج از سرورهای Psiphon؛ مستقیم نیست"),
		new("nat64", "از راه NAT64 (دروازهٔ عمومی)", "خروج از دروازهٔ عمومی NAT64 (سرور عمومی دیگران؛ مستقیم نیست) — فقط با اینترنت IPv6", "دروازهٔ عمومی NAT64، مستقیم نیست؛ فقط IPv6"),
		new(FreeRoute, "از راه کانفیگ رایگان (با سرور)", "خروج از سرورهای عمومی «کانفیگ رایگان» که از داخل ByeDPI وصل می‌شوند (مستقیم نیست)؛ کشور در حالت «کانفیگ رایگان»", "کانفیگ رایگان از داخل ByeDPI؛ مستقیم نیست"),
		new(GhostPlan.Id, "از راه Ghostunnel (با سرور)", "خروج از Ghostunnel که از داخل ByeDPI وصل می‌شود (مستقیم نیست)؛ کشور و پروتکل در حالت «Ghostunnel»", "Ghostunnel از داخل ByeDPI؛ مستقیم نیست"),
	};

	/// <summary>v0.11.1: WireGuard / MASQUE / بخش WARP حالت ترکیبی: WARP از چه راهی وصل شود.</summary>
	internal static readonly Opt[] WarpRoutes =
	{
		new("auto", "خودکار (پیشنهادی)", "WARP مستقیم، WARP روی NAT64 (با IPv6) و WARP از داخل Psiphon هم‌زمان؛ اولی که وصل شد می‌ماند", "WARP مستقیم، روی NAT64 و از Psiphon هم‌زمان"),
		new("direct", "WARP مستقیم", "اتصال معمولی به دروازه‌های WARP کلادفلر روی IPv4"),
		new("nat64", "WARP روی NAT64", "دروازهٔ WARP از راه IPv6 و دروازهٔ عمومی NAT64 (فقط با اینترنت IPv6)", "WARP از راه IPv6 و دروازهٔ NAT64"),
		new("psiphon", "WARP از داخل Psiphon", "اول Psiphon وصل می‌شود و WARP (MASQUE روی HTTP/2) از داخل آن؛ خروجی WARP است", "اول Psiphon، بعد WARP از داخل آن"),
		new(FreeRoute, "WARP از داخل کانفیگ رایگان", "اول «کانفیگ رایگان» وصل می‌شود و WARP (MASQUE روی HTTP/2) از داخل آن؛ خروجی WARP است", "اول کانفیگ رایگان، بعد WARP از داخل آن"),
		new(GhostPlan.Id, "WARP از داخل Ghostunnel", "اول Ghostunnel با واسط وصل می‌شود و WARP (MASQUE روی HTTP/2) از داخل آن؛ خروجی WARP است", "اول Ghostunnel، بعد WARP از داخل آن"),
	};

	/// <summary>v0.11.1: بخش «اتصال مستقیم» حالت ترکیبی.</summary>
	internal static readonly Opt[] HybridDirectRoutes =
	{
		new("auto", "خودکار (پیشنهادی)", "مثل قبل: اتصال مستقیم واقعی با ByeDPI، بدون هیچ سروری", "اتصال مستقیم واقعی با ByeDPI؛ بی‌سرور"),
		new("direct", "مستقیم (ByeDPI)", "فقط اتصال مستقیم خود شما با شکستن TLS؛ بدون سرور", "فقط اتصال مستقیم شما؛ بدون سرور"),
		new("nat64", "روی NAT64", "این سهم دیگر مستقیم نیست: از دروازهٔ عمومی NAT64 خارج می‌شود (فقط با اینترنت IPv6)", "مستقیم نیست: از دروازهٔ NAT64 (فقط IPv6)"),
		new("psiphon", "از داخل Psiphon", "این سهم دیگر مستقیم نیست: از سرورهای Psiphon می‌رود؛ کشور خروج را پایین‌تر انتخاب کنید", "مستقیم نیست: از سرورهای Psiphon"),
		new(FreeRoute, "از داخل کانفیگ رایگان", "این سهم دیگر مستقیم نیست: از سرورهای عمومی «کانفیگ رایگان» می‌رود (کشور در حالت «کانفیگ رایگان»)", "مستقیم نیست: از کانفیگ رایگان"),
		new(GhostPlan.Id, "از داخل Ghostunnel", "این سهم دیگر مستقیم نیست: از Ghostunnel می‌رود (کشور و پروتکل در حالت «Ghostunnel»)", "مستقیم نیست: از Ghostunnel"),
	};

	// 0.12.0-free-route (owner's request 2026-12-22): «مسیر کلادفلر» removed — no option list and no cf.<mode> keys any more (a saved one is
	// dropped on the next save), so CfPlan.Runs never starts the Cloudflare front. Hybrid / the serverless Direct keep their built-in route.

	/// <summary>v0.11.1: کلیدهای راه خروج دستی (همان کلیدهای اندروید) → فهرست گزینه‌ها. 0.12.0-free-route: بدون «مسیر کلادفلر».</summary>
	internal static readonly (string Key, Opt[] Options)[] RouteKeys =
		{ ("wg.route", WarpRoutes), ("masque.route", WarpRoutes), ("hybrid.warp", WarpRoutes), ("hybrid.direct", HybridDirectRoutes) };
	/// <summary>کلیدهای کشور Psiphon هر بخش (کد دوحرفی؛ خالی = خودکار).</summary>
	internal static readonly string[] RegionKeys = { "outline.region", "direct.region", "wg.region", "masque.region", "hybrid.warpRegion", "hybrid.directRegion" };
	static readonly Dictionary<string, string> route = new();
	/// <summary>گزینهٔ یک بخش (پیش‌فرض: اولی = خودکار).</summary>
	internal static string Route(string key)
	{
		var opts = RouteKeys.FirstOrDefault(r => r.Key == key).Options;
		return opts == null ? "auto" : Find(opts, route.TryGetValue(key, out var v) ? v : null).Id;
	}
	/// <summary>کشور Psiphon یک بخش؛ null = خودکار.</summary>
	internal static string Region(string key) => route.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;
	internal static void SetRoute(string key, string id) { if (string.IsNullOrEmpty(id)) route.Remove(key); else route[key] = id; }

	/// <summary>راهبردهای ByeDPI؛ شناسه‌ها همان مقدار -direct-strategy موتور rah-outline است (src/outline/direct.go).</summary>
	internal static readonly Opt[] DirectStrategies =
	{
		new("auto", "خودکار (پیشنهادی)", "برای هر سایت ترکیب‌ها را یکی‌یکی امتحان می‌کند و راهِ جواب‌داده را به خاطر می‌سپارد", "ترکیب‌ها یکی‌یکی؛ جواب‌داده به خاطر می‌ماند"),
		new("tlsrec", "دو رکورد TLS پیش از حرف آخر SNI", "ClientHello در دو رکورد TLS فرستاده می‌شود؛ برش درست قبل از آخرین حرف نام سایت", "دو رکورد TLS؛ برش پیش از حرف آخر SNI"),
		new("split1", "برش بعد از حرف اول SNI", "بستهٔ TCP درست بعد از اولین حرف نام سایت دو تکه می‌شود", "برش TCP بعد از حرف اول نام سایت"),
		new("splitrec", "برش بسته + رکورد TLS", "برش TCP بعد از حرف اول به‌علاوهٔ برش رکورد TLS داخل نام سایت", "برش TCP + برش رکورد TLS در نام سایت"),
		new("disorder", "جابه‌جایی ترتیب (disorder)", "تکهٔ اول با TTL کوتاه می‌رود و بعد از بقیه می‌رسد؛ فیلتر ترتیب را گم می‌کند", "تکهٔ اول با TTL کوتاه، دیرتر می‌رسد"),
		new("oob", "بایت خارج از باند (OOB)", "یک بایت اضافی با پرچم URG وسط نام سایت؛ سرور آن را دور می‌اندازد، فیلتر نه", "یک بایت URG وسط نام سایت"),
		new("snisplit", "برش بسته وسط SNI", "بستهٔ TCP درست وسط نام سایت دو تکه می‌شود"),
		new("multisplit", "چندبرشی", "نام سایت در چند بستهٔ TCP کوچک پخش می‌شود"),
		new("dns", "فقط DNS رمزشده (DoH)", "بدون دستکاری بسته؛ فقط DNS رمزشده تا جواب جعلی فیلتر دور زده شود", "بدون دستکاری؛ فقط DNS رمزشده"),
	};

	/// <summary>راهبرد TLS موتور Outline (مقدار -tls؛ قالب configurl در Outline SDK).</summary>
	internal static readonly Opt[] OutlineTls =
	{
		new("auto", "جستجوی خودکار (پیشنهادی)", "همهٔ ترکیب‌های DNS رمزشده و تکه‌تکه کردن TLS را هم‌زمان امتحان و بهترین را انتخاب می‌کند", "همهٔ ترکیب‌های DoH و برش TLS؛ بهترین"),
		new("tlsfrag:1", "تکه‌تکه کردن رکورد TLS", "ClientHello بعد از بایت اول به دو رکورد TLS شکسته می‌شود", "ClientHello در دو رکورد TLS"),
		new("split:1", "برش بستهٔ TCP", "اولین بستهٔ TCP بعد از بایت اول دو تکه می‌شود"),
		new("split:2,20*5", "چندبرشی TCP", "ClientHello در بیست تکهٔ پنج‌بایتی فرستاده می‌شود"),
		new("disorder:0|split:1", "جابه‌جایی ترتیب (disorder)", "تکهٔ اول با TTL یک می‌رود و دوباره فرستاده می‌شود"),
		new("tlsfrag:1|split:2", "رکورد TLS + برش TCP", "هر دو روش با هم"),
		new("none", "بدون تکه‌تکه کردن", "فقط DNS رمزشده (و NAT64)؛ برای شبکه‌هایی که فقط DNS را فیلتر می‌کنند", "فقط DNS رمزشده (و NAT64)"),
	};

	/// <summary>DNS موتور Outline (مقدار -dns).</summary>
	internal static readonly Opt[] OutlineDns =
	{
		new("auto", "جستجوی خودکار (پیشنهادی)", "چند DoH/DoT از اپراتورهای مختلف مسابقه می‌دهند؛ اولی که جواب درست داد انتخاب می‌شود"),
		new("https:8.8.8.8", "DoH گوگل (8.8.8.8)", "DNS روی HTTPS به آدرس IP، بدون نام قابل فیلتر"),
		new("https:9.9.9.9", "DoH Quad9 (9.9.9.9)", "DNS روی HTTPS؛ اپراتور غیر از کلادفلر"),
		new("https:1.1.1.1", "DoH کلادفلر (1.1.1.1)", "DNS روی HTTPS؛ کلادفلر در ایران ممکن است کند شده باشد"),
		new("https:dns.adguard-dns.com@94.140.14.14:443", "DoH AdGuard", "DNS روی HTTPS از اپراتوری دیگر"),
		new("tls:8.8.8.8", "DoT گوگل (پورت 853)", "DNS روی TLS"),
		new("tcp:8.8.8.8:53", "DNS روی TCP", "بدون رمز؛ فقط وقتی فیلتر فقط UDP را دستکاری می‌کند"),
	};

	/// <summary>
	/// دفتر دروازه‌های عمومی NAT64 برای rah-outline (پیشوند /96؛ فهرست https://nat64.xyz/). اپراتورهای مختلف، چون در آذر ۱۴۰۵
	/// برد Hetzner/OVH/کلادفلر در ایران کند شده است: موتور همه را می‌سنجد و سریع‌ترین جواب‌دهنده را اول می‌گذارد.
	/// </summary>
	internal static readonly (string Name, string Prefix)[] Nat64Book =
	{
		("level66-de", "2001:67c:2960:6464::"),      // level66.network، آلمان (anycast)
		("trex-fi", "2001:67c:2b0:db32:0:1::"),      // Trex، فنلاند (تامپره)
		("nat64net-uk", "2a00:1098:2b::"),           // nat64.net (Kasper Dupont)، لندن روی Mythic Beasts
		("nat64net-uk2", "2a00:1098:2c:1::"),        // nat64.net، Mythic Beasts
		("nat64net-de", "2a01:4f8:c2c:123f:64::"),   // nat64.net، Hetzner نورنبرگ
		("nat64net-fi", "2a01:4f9:c010:3f02:64::"),  // nat64.net، Hetzner هلسینکی
		("ztvi-us", "2602:fc59:b0:64::"),            // ZTVI، فرمونت آمریکا
	};
	internal static string Nat64Arg => string.Join(",", Nat64Book.Select(x => $"{x.Name}={x.Prefix}"));

	/// <summary>0.11.5-test: تنظیم «زمان اسکن» (۱۰ / ۲۰ / ۳۰ ثانیه، ۰ = بدون محدودیت)؛ جدول ScanLevel. پیش‌فرض ۳۰.</summary>
	internal static int ScanSeconds = ScanLevel.Default;
	/// <summary>0.11.6: تنظیم «مهلت اتصال» (۰ = خودکار؛ جدول ConnectWait). کلید connect.wait. 0.12.0-conn-time: پیش‌فرض ‎-10 = «خودکار (حداقل ۱۰ ثانیه)»؛
	/// مقدار ذخیره‌شده (هر چه باشد، از جمله ۰) دست نمی‌خورد.</summary>
	internal static int ConnectSeconds = ConnectWait.Default;
	/// <summary>0.11.6 exit-prefs: تنظیم «نوع اتصال» (true = اسکن کامل تا زمان تعیین‌شده؛ 0.12.0-conn-time: پیش‌فرض اسکن کامل، مقدار ذخیره‌شده دست نمی‌خورد). کلید scan.kind؛ جدول ScanKind.</summary>
	internal static bool FullScan = ScanKind.Default;
	/// <summary>0.12.0-free-configs: country of «کانفیگ رایگان» (code; "" = «خودکار»; validated by FreeConfig.Country at connect). Key free.country.</summary>
	internal static string FreeCountry = "";
	internal const string FreeCountryKey = "free.country";
	/// <summary>0.13.0-tor: «پل Tor» (TorPlan.Transports) و متن پل‌های دستی (در methods.txt به base64).</summary>
	internal static string TorTransport = "snowflake", TorBridges = "";
	/// <summary>0.13.0-fenix: کشور سرور «VPN فایرفاکس» (کد؛ "" = اولی).</summary>
	internal static string FenixCountry = FenixPlan.MozillaPick;
	/// <summary>0.13.0-test5: کشور Ghostunnel (کد؛ "" = سنگاپور) و کلید قطع اضطراری (kill switch).</summary>
	internal static string GhostCountry = "";
	/// <summary>پروتکل Ghostunnel (GhostPlan.TransportOptions؛ کلید ghost.transport).</summary>
	internal static string GhostTransport = "auto";
	/// <summary>Batch 2 (Android WgStore.country parity): exit country of Windscribe / Proton VPN ("" = خودکار, "FAST" = سریع‌ترین, else a code; WgConfig.NormalizePick).</summary>
	internal static string WindscribeCountry = "", ProtonCountry = "";
	internal const string WindscribeCountryKey = "windscribe.country", ProtonCountryKey = "proton.country";
	internal static bool KillSwitch = true;
	internal static string OutlineBranch = "race", DirectBranch = "race", OutlineTlsId = "auto", OutlineDnsId = "auto", DirectStrategy = "auto";

	static readonly string File_ = Path.Combine(Paths.Root, "methods.txt");

	internal static Opt Find(Opt[] l, string id) => l.FirstOrDefault(o => o.Id == id) ?? l[0];

	internal static void Load()
	{
		try
		{
			if (!File.Exists(File_)) return;
			if (Apply(File.ReadAllLines(File_))) Save();
		}
		catch { }
	}

	/// <summary>سطرهای methods.txt را اعمال می‌کند (بدون دیسک؛ قابل آزمون در uitest). خروجی: کلید قدیمی دیده شد (باید دوباره ذخیره شود).</summary>
	internal static bool Apply(IEnumerable<string> lines)
	{
		bool legacySs = false, defaults13 = false, sawFull = false;
		{
			foreach (var line in lines)
			{
				int k = line.IndexOf('='); if (k <= 0) continue;
				string key = line.Substring(0, k), v = line.Substring(k + 1);
				switch (key)
				{
					case "outline.branch": OutlineBranch = Find(Branches, v).Id; break;
					case "direct.branch": DirectBranch = Find(DirectModeBranches, v).Id; break;
					case "outline.tls": OutlineTlsId = Find(OutlineTls, v).Id; break;
					case "outline.dns": OutlineDnsId = Find(OutlineDns, v).Id; break;
					case "direct.strategy": DirectStrategy = Find(DirectStrategies, v).Id; break;
					case "scan.budget": ScanSeconds = int.TryParse(v.Trim(), out int sb) && ScanLevel.Options.Contains(sb) ? sb : ScanLevel.Default; break;
					case "connect.wait": ConnectSeconds = int.TryParse(v.Trim(), out int cw) ? ConnectWait.Valid(cw) : ConnectWait.Default; break;
					case "scan.kind": FullScan = ScanKind.Parse(v); sawFull = FullScan; break;
					case DefaultsKey: defaults13 = v.Trim() == DefaultsVersion; break;
					case FreeCountryKey: FreeCountry = (v ?? "").Trim().ToUpperInvariant(); break;
					case TorPlan.TransportKey: TorTransport = Find(TorPlan.Transports, v.Trim()).Id; break;
					case TorPlan.BridgesKey: try { TorBridges = Encoding.UTF8.GetString(Convert.FromBase64String(v.Trim())); } catch { TorBridges = ""; } break;
					case FenixPlan.CountryKey: FenixCountry = FenixPlan.NormalizeCountry(v); break;
					case GhostPlan.CountryKey: GhostCountry = (v ?? "").Trim().ToUpperInvariant(); break;
					case GhostPlan.TransportKey: GhostTransport = GhostPlan.NormalizeTransport(v); break;
					case WindscribeCountryKey: WindscribeCountry = WgConfig.NormalizePick(v); break; // batch 2
					case ProtonCountryKey: ProtonCountry = WgConfig.NormalizePick(v); break;
					case "kill.switch": KillSwitch = v.Trim() != "0"; break;
					// v0.11.0: کلید Shadowsocks از برنامه حذف شد؛ کلید ذخیره‌شدهٔ قدیمی همین حالا از دیسک پاک می‌شود
					case "outline.ss": legacySs = true; break;
					default:
						if (RouteKeys.Any(r => r.Key == key) || RegionKeys.Contains(key)) SetRoute(key, v.Trim());
						break;
				}
			}
		}
		// 0.13.0-test2: methods.txt written by 0.12.x always holds scan.kind=full (that version's default was saved like a choice), so the
		// quick-scan default would never reach existing users. Once (no «defaults=13» yet): full → quick; a full scan chosen after this sticks.
		bool migrate = !defaults13;
		if (migrate && sawFull) FullScan = ScanKind.Default;
		return legacySs || migrate;
	}
	internal const string DefaultsKey = "defaults", DefaultsVersion = "13";

	internal static void Save()
	{
		try
		{
			Directory.CreateDirectory(Paths.Root);
			File.WriteAllLines(File_, Lines());
		}
		catch { }
	}

	/// <summary>محتوای methods.txt (بدون دیسک؛ قابل آزمون).</summary>
	internal static string[] Lines() => new[] {
		"outline.branch=" + OutlineBranch, "direct.branch=" + DirectBranch, "outline.tls=" + OutlineTlsId,
		"outline.dns=" + OutlineDnsId, "direct.strategy=" + DirectStrategy, "scan.budget=" + ScanSeconds, "connect.wait=" + ConnectSeconds,
		"scan.kind=" + ScanKind.Format(FullScan), DefaultsKey + "=" + DefaultsVersion }
		.Append(FreeCountryKey + "=" + FreeCountry) // 0.12.0-free-configs
		.Append(TorPlan.TransportKey + "=" + TorTransport).Append(TorPlan.BridgesKey + "=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(TorBridges ?? ""))) // 0.13.0-tor
		.Append(FenixPlan.CountryKey + "=" + FenixCountry) // 0.13.0-fenix
		.Append(GhostPlan.CountryKey + "=" + GhostCountry).Append(GhostPlan.TransportKey + "=" + GhostTransport).Append("kill.switch=" + (KillSwitch ? "1" : "0")) // 0.13.0-test5
		.Append(WindscribeCountryKey + "=" + WindscribeCountry).Append(ProtonCountryKey + "=" + ProtonCountry) // batch 2
		.Concat(route.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value)).ToArray();
}
