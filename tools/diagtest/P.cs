// Redacted diagnostics (DiagPlan) + free clean-exit scoring (CleanExitPlan): pure-logic checks.
// Each check fails without the part it covers (swap sources with -p:DiagSrc=… / -p:CleanExitSrc=… for mutants).
using System;
using System.Collections.Generic;
using System.Linq;

namespace Rah
{
	static class P
	{
		static int fail;
		static void Ok(string name, bool cond, string detail = "")
		{
			Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
			if (!cond) fail++;
		}
		static ExitCandidate C(string id, string method, string cc, int ms, bool flagged, long lastUsed, int quota, long flaggedAt = 0)
			=> new ExitCandidate(id, method, cc, ms, flagged, lastUsed, quota, flaggedAt);

		static int Main()
		{
			const long Now = 1000000;

			// ---------- DiagPlan.Redact: addresses ----------
			Ok("ipv4 public + port, country tag", DiagPlan.Redact("exit 185.10.20.30:443 ok", "de") == "exit [آی‌پی-DE]:443 ok");
			Ok("ipv4 public, no country", DiagPlan.Redact("exit 185.10.20.30 ok") == "exit [آی‌پی] ok");
			Ok("ipv4 private/loopback/cgnat = local", DiagPlan.Redact("192.168.1.5 10.0.0.2 172.16.0.9 127.0.0.1:10880 100.64.1.1 169.254.1.1")
				== "[آی‌پی محلی] [آی‌پی محلی] [آی‌پی محلی] [آی‌پی محلی]:10880 [آی‌پی محلی] [آی‌پی محلی]");
			Ok("172.32 is public (outside /12)", DiagPlan.Redact("172.32.0.1") == "[آی‌پی]");
			Ok("invalid ipv4 kept", DiagPlan.Redact("999.1.1.1 and 1.2.3.4/33") == "999.1.1.1 and 1.2.3.4/33");
			Ok("cidr prefix kept", DiagPlan.Redact("range 104.16.0.0/13") == "range [آی‌پی]/13");
			Ok("ipv6 bracketed + port", DiagPlan.Redact("dial [2001:db8::1]:443", "NL") == "dial [آی‌پی-NL]:443");
			Ok("ipv6 loopback/link-local/ula = local", DiagPlan.Redact("::1 fe80::1%eth0 fd00::5 ::")
				== "[آی‌پی محلی] [آی‌پی محلی] [آی‌پی محلی] [آی‌پی محلی]");
			Ok("ipv6 full form", DiagPlan.Redact("2001:0db8:0000:0000:0000:ff00:0042:8329") == "[آی‌پی]");
			Ok("ipv6 v4-mapped", DiagPlan.Redact("::ffff:185.10.20.30") == "[آی‌پی]");
			Ok("time is not ipv6", DiagPlan.Redact("at 12:34:56 done") == "at 12:34:56 done");
			Ok("mac masked", DiagPlan.Redact("adapter aa:bb:cc:dd:ee:ff up") == "adapter [مک حذف شد] up");

			// ---------- DiagPlan.Redact: secrets / identity ----------
			Ok("email + uuid", DiagPlan.Redact("user ali.reza+vpn@example.com id {123e4567-e89b-12d3-a456-426614174000}")
				== "user [ایمیل] id {[شناسه حذف شد]}");
			Ok("bearer", DiagPlan.Redact("Proxy-Authorization: Bearer abcDEF123456._-xyz") == "Proxy-Authorization: [حذف شد]");
			Ok("authorization basic", DiagPlan.Redact("Authorization: Basic dXNlcjpwYXNz") == "Authorization: [حذف شد]");
			Ok("wg keys", DiagPlan.Redact("PrivateKey = aB3dF6hJkLmNoPqRsTuVwXyZ0123456789abcdEF= PresharedKey=xyz")
				== "PrivateKey = [حذف شد] PresharedKey=[حذف شد]");
			Ok("password / json token", DiagPlan.Redact("password: hunter2 {\"refresh_token\":\"r3fr3sh\",\"code\":200}")
				== "password: [حذف شد] {\"refresh_token\":[حذف شد],\"code\":200}");
			Ok("short code kept, long code masked", DiagPlan.Redact("code=200 code=" + new string('a', 60) + "1")
				== "code=200 code=[حذف شد]");
			Ok("cookie line whole", DiagPlan.Redact("Cookie: session=abc; other=def\nnext") == "Cookie: [حذف شد]\nnext");
			Ok("jwt", DiagPlan.Redact("tok eyJhbGciOiJIUzI1NiJ9.eyJleHAiOjE4MDAwMDAwMDB9.sig_-x end") == "tok [حذف شد] end");
			Ok("long hex masked", DiagPlan.Redact("sha " + new string('9', 64)) == "sha [حذف شد]");
			Ok("long base64 key masked", DiagPlan.Redact("k aB3dF6hJkLmNoPqRsTuVwXyZ0123456789abcdEF= end") == "k [حذف شد] end");
			Ok("long lower-case slug kept", DiagPlan.Redact("a-very-long-lower-case-setting-name-2")
				== "a-very-long-lower-case-setting-name-2");
			Ok("url credentials", DiagPlan.Redact("https://ali:s3cret@example.com/x?token=abc123")
				== "https://[کاربر]@example.com/x?token=[حذف شد]");
			Ok("config uri payload masked", !DiagPlan.Redact("vmess://aB3dF6hJkLmNoPqRsTuVwXyZ0123456789abcdEF").Contains("aB3dF6"));
			Ok("pem block", DiagPlan.Redact("-----BEGIN PRIVATE KEY-----\nabc123\n-----END PRIVATE KEY-----\nafter")
				== "[کلید حذف شد]\nafter");
			Ok("windows home (spaced name)", DiagPlan.Redact(@"C:\Users\Ali Reza\AppData\Local\Rah\app.log")
				== @"C:\Users\[کاربر]\AppData\Local\Rah\app.log");
			Ok("unix homes", DiagPlan.Redact("/home/ali/.config/rah /Users/sara/Library/x")
				== "/home/[کاربر]/.config/rah /Users/[کاربر]/Library/x");
			Ok("unc server", DiagPlan.Redact(@"\\DESKTOP-ABC\share\file") == @"\\[سرور]\share\file");
			Ok("username kv", DiagPlan.Redact("username=ali.reza login: ali") == "username=[کاربر] login: [کاربر]");

			// ---------- DiagPlan.Redact: preservation / shape ----------
			string keep = "[E102] 2026-12-25 20:27:35 Tor snowflake 45% exit DE quota 40";
			Ok("diagnostics kept verbatim", DiagPlan.Redact(keep, "DE") == keep);
			string sink = "E171 185.10.20.30 ali@example.com Bearer abcDEF123456 C:\\Users\\Ali\\x "
				+ "123e4567-e89b-12d3-a456-426614174000 password=hunter2 [2001:db8::1]:443";
			string once = DiagPlan.Redact(sink, "DE");
			Ok("idempotent", DiagPlan.Redact(once, "DE") == once, once);
			Ok("no secret survives", !once.Contains("185.10") && !once.Contains("ali@example") && !once.Contains("abcDEF")
				&& !once.Contains("hunter2") && !once.Contains("123e4567") && once.Contains("E171"));
			Ok("null/empty", DiagPlan.Redact(null) == "" && DiagPlan.Redact("") == "");
			Ok("country validation", DiagPlan.Country(" de ") == "DE" && DiagPlan.Country("IRN") == null
				&& DiagPlan.Country("I1") == null && DiagPlan.Country("") == null && DiagPlan.Country(null) == null);
			Ok("ip mark for", DiagPlan.IpMarkFor("de") == "[آی‌پی-DE]" && DiagPlan.IpMarkFor("xx1") == "[آی‌پی]");

			// ---------- DiagPlan header / report ----------
			Ok("error codes in log", DiagPlan.ErrorCodesIn("[E102] x E171 [E102] E99 E1234").SequenceEqual(new[] { "E102", "E171" }));
			string h = DiagPlan.Header("0.13.0+abc1234", "Tor", "snowflake", "de", new[] { "E171", "junk", "E171", "E102" });
			Ok("header persian labels + values", h == "گزارش تشخیصی راه‌وی‌پی‌ان\nنسخه: 0.13.0+abc1234\nحالت: Tor\nروش: snowflake\nکشور خروجی: DE\nکدهای خطا: E171، E102", h);
			string h2 = DiagPlan.Header(null, "Tor\nنسخه: جعلی", "x 185.10.20.30 password=hunter2", "IRN", null);
			Ok("header fields single-lined + redacted", h2.Split('\n').Length == 6 && h2.Contains("نسخه: نامشخص")
				&& h2.Contains("حالت: Tor") && !h2.Contains("185.10") && !h2.Contains("hunter2")
				&& h2.Contains("کشور خروجی: نامشخص") && h2.Contains("کدهای خطا: ندارد"), h2);
			string rep = DiagPlan.Report("0.13.0", "VPN فایرفاکس", "fenix", "NL", "[E182] exit 185.10.20.30 ali@example.com");
			Ok("report = header + redacted log + note", rep.Contains("کدهای خطا: E182") && rep.Contains("[آی‌پی-NL]")
				&& !rep.Contains("185.10") && !rep.Contains("ali@example") && rep.Contains(DiagPlan.ShareNote)
				&& rep.Contains("لاگ (اطلاعات شخصی و کلیدها حذف شده‌اند):"), rep);
			Ok("report empty log", DiagPlan.Report("0.13.0", "Tor", "obfs4", "", "").Contains("(لاگی ثبت نشده است)"));

			// ---------- CleanExitPlan: tiers & score ----------
			var clean = C("a", "fenix", "DE", 100, false, 0, 80);
			Ok("eligible clean foreign", CleanExitPlan.Eligible(clean, Now) && CleanExitPlan.Tier(clean, Now) == 1);
			Ok("score exact", CleanExitPlan.Score(clean, Now) == 500780, CleanExitPlan.Score(clean, Now).ToString());
			Ok("ir never eligible, tier 5", !CleanExitPlan.Eligible(C("i", "fenix", "ir", 10, false, 0, 100), Now)
				&& CleanExitPlan.Tier(C("i", "fenix", "IR", 10, false, 0, 100), Now) == 5);
			Ok("unknown country tier 2, not eligible", CleanExitPlan.Tier(C("u", "free", "", 100, false, 0, 50), Now) == 2
				&& !CleanExitPlan.Eligible(C("u", "free", "??", 100, false, 0, 50), Now));
			Ok("flagged foreign tier 3", CleanExitPlan.Tier(C("f", "free", "DE", 10, true, 0, 100), Now) == 3);
			Ok("unknown+flagged / exhausted tier 4", CleanExitPlan.Tier(C("f", "free", "", 10, true, 0, 100), Now) == 4
				&& CleanExitPlan.Tier(C("q", "fenix", "DE", 10, false, 0, 0), Now) == 4
				&& !CleanExitPlan.Eligible(C("q", "fenix", "DE", 10, false, 0, 0), Now));
			Ok("flag cooldown boundary", CleanExitPlan.FlaggedNow(C("f", "free", "DE", 10, true, 0, 50, Now - CleanExitPlan.FlaggedCooldownSec + 1), Now)
				&& !CleanExitPlan.FlaggedNow(C("f", "free", "DE", 10, true, 0, 50, Now - CleanExitPlan.FlaggedCooldownSec), Now)
				&& CleanExitPlan.FlaggedNow(C("f", "free", "DE", 10, true, 0, 50, 0), Now)
				&& CleanExitPlan.FlaggedNow(C("f", "free", "DE", 10, true, 0, 50, Now - 999999), 0));
			Ok("cooled flag eligible again (probation)", CleanExitPlan.Eligible(C("f", "free", "DE", 100, true, 0, 50, Now - CleanExitPlan.FlaggedCooldownSec), Now)
				&& CleanExitPlan.Score(C("f", "free", "DE", 100, true, 0, 50, Now - CleanExitPlan.FlaggedCooldownSec), Now)
					< CleanExitPlan.Score(C("g", "free", "DE", 100, false, 0, 50), Now));

			// within-tier factors, one at a time
			Ok("latency wins", CleanExitPlan.Score(C("a", "free", "DE", 80, false, 0, 50), Now)
				> CleanExitPlan.Score(C("b", "free", "DE", 800, false, 0, 50), Now));
			Ok("unmeasured latency between fast and very slow",
				CleanExitPlan.Score(C("a", "free", "DE", 100, false, 0, 50), Now) > CleanExitPlan.Score(C("b", "free", "DE", 0, false, 0, 50), Now)
				&& CleanExitPlan.Score(C("b", "free", "DE", 0, false, 0, 50), Now) > CleanExitPlan.Score(C("c", "free", "DE", 3000, false, 0, 50), Now));
			Ok("quota wins; unknown quota is neutral",
				CleanExitPlan.Score(C("a", "free", "DE", 100, false, 0, 90), Now) > CleanExitPlan.Score(C("b", "free", "DE", 100, false, 0, -1), Now)
				&& CleanExitPlan.Score(C("b", "free", "DE", 100, false, 0, -1), Now) > CleanExitPlan.Score(C("c", "free", "DE", 100, false, 0, 10), Now));
			Ok("freshness wins", CleanExitPlan.Score(C("a", "free", "DE", 100, false, 0, 50), Now)
				> CleanExitPlan.Score(C("b", "free", "DE", 100, false, Now - 60, 50), Now));
			Ok("method bonus", CleanExitPlan.MethodBonus("Fenix") == 50 && CleanExitPlan.MethodBonus("tor") == 0
				&& CleanExitPlan.MethodBonus("direct") == -50 && CleanExitPlan.MethodBonus("outline") == 0 && CleanExitPlan.MethodBonus("???") == 0
				&& CleanExitPlan.Score(C("a", "fenix", "DE", 100, false, 0, 50), Now) > CleanExitPlan.Score(C("b", "tor", "DE", 100, false, 0, 50), Now));

			// ---------- CleanExitPlan: rank / pick / rotate ----------
			var pool = new List<ExitCandidate>
			{
				C("ir-fast", "fenix", "IR", 10, false, 0, 100),
				C("flagged-fast", "fenix", "DE", 10, true, 0, 100),
				C("unknown-clean", "free", "", 100, false, 0, 50),
				C("clean-slow", "free", "NL", 900, false, 0, 50),
				C("clean-fast", "fenix", "DE", 100, false, 0, 80),
				C("exhausted", "fenix", "DE", 10, false, 0, 0),
			};
			var ranked = CleanExitPlan.Rank(pool, Now).Select(c => c.Id).ToArray();
			Ok("rank order (tier dominates speed)", ranked.SequenceEqual(
				new[] { "clean-fast", "clean-slow", "unknown-clean", "flagged-fast", "exhausted", "ir-fast" }),
				string.Join(",", ranked));
			var shuffled = pool.AsEnumerable().Reverse().ToList();
			Ok("rank deterministic under shuffle", CleanExitPlan.Rank(shuffled, Now).Select(c => c.Id).SequenceEqual(ranked));
			Ok("rank does not mutate input", pool[0].Id == "ir-fast" && pool.Count == 6);
			Ok("rank null/empty/nulls", CleanExitPlan.Rank(null, Now).Count == 0
				&& CleanExitPlan.Rank(new List<ExitCandidate> { null }, Now).Count == 0);
			Ok("pick / pick eligible", CleanExitPlan.Pick(pool, Now).Id == "clean-fast"
				&& CleanExitPlan.Pick(pool, Now, true).Id == "clean-fast"
				&& CleanExitPlan.Pick(pool.Where(c => c.Id == "ir-fast" || c.Id == "flagged-fast"), Now, true) == null
				&& CleanExitPlan.Pick(pool.Where(c => c.Id == "ir-fast"), Now).Id == "ir-fast"
				&& CleanExitPlan.Pick(null, Now) == null);
			Ok("rotate excludes current", CleanExitPlan.Rotate(pool, pool.First(c => c.Id == "clean-fast"), Now).Id == "clean-slow");
			Ok("rotate falls back to flagged over IR", CleanExitPlan.Rotate(
				pool.Where(c => c.Id == "clean-fast" || c.Id == "flagged-fast" || c.Id == "ir-fast"),
				pool.First(c => c.Id == "clean-fast"), Now).Id == "flagged-fast");
			Ok("rotate with no alternative", CleanExitPlan.Rotate(pool.Take(1), pool[0], Now) == null
				&& CleanExitPlan.Rotate(pool, null, Now).Id == "clean-fast");
			Ok("same exit by method+country when no id", CleanExitPlan.SameExit(C("", "Free", "de", 1, false, 0, 1), C(null, "free", "DE", 2, false, 0, 1))
				&& !CleanExitPlan.SameExit(C("a", "free", "DE", 1, false, 0, 1), C("b", "free", "DE", 1, false, 0, 1))
				&& !CleanExitPlan.SameExit(null, clean));

			// ---------- CleanExitPlan: stickiness ----------
			var cur = C("a", "free", "DE", 5000, false, Now - 60, 50);
			Ok("stick: keep despite latency", CleanExitPlan.Stick("example.com", cur, true, Now) == StickDecision.Keep
				&& CleanExitPlan.ShouldKeep("https://www.example.com/login", cur, true, Now));
			Ok("stick: unknown country kept mid-session",
				CleanExitPlan.Stick("example.com", C("a", "free", "", 100, false, 0, 50), true, Now) == StickDecision.Keep);
			Ok("stick: flagged rotates", CleanExitPlan.Stick("example.com", C("a", "free", "DE", 100, true, 0, 50), true, Now) == StickDecision.RotateCaptcha);
			Ok("stick: cooled flag keeps", CleanExitPlan.Stick("example.com",
				C("a", "free", "DE", 100, true, 0, 50, Now - CleanExitPlan.FlaggedCooldownSec), true, Now) == StickDecision.Keep);
			Ok("stick: dead beats flagged", CleanExitPlan.Stick("example.com", C("a", "free", "DE", 100, true, 0, 50), false, Now) == StickDecision.RotateDead);
			Ok("stick: IR / quota rotate", CleanExitPlan.Stick("example.com", C("a", "free", "IR", 100, false, 0, 50), true, Now) == StickDecision.RotateIran
				&& CleanExitPlan.Stick("example.com", C("a", "fenix", "DE", 100, false, 0, 0), true, Now) == StickDecision.RotateQuota);
			Ok("stick: no site / no current", CleanExitPlan.Stick("", cur, true, Now) == StickDecision.PickNew
				&& CleanExitPlan.Stick("example.com", null, true, Now) == StickDecision.PickNew);
			Ok("reason fa", CleanExitPlan.ReasonFa(StickDecision.Keep).Contains("می‌ماند")
				&& CleanExitPlan.ReasonFa(StickDecision.RotateCaptcha).Contains("کپچا")
				&& CleanExitPlan.ReasonFa(StickDecision.RotateDead).Contains("از کار افتاده"));
			Ok("site key", CleanExitPlan.SiteKey("https://www.Example.com:8443/login?x=1") == "example.com"
				&& CleanExitPlan.SiteKey("login.example.com/path") == "login.example.com"
				&& CleanExitPlan.SiteKey("example.com.") == "example.com"
				&& CleanExitPlan.SiteKey("localhost:8080") == "localhost"
				&& CleanExitPlan.SiteKey("not a site") == null && CleanExitPlan.SiteKey("word") == null
				&& CleanExitPlan.SiteKey("") == null && CleanExitPlan.SiteKey(null) == null);
			Ok("explain fa", CleanExitPlan.ExplainFa(clean, Now).Contains("خروجی غیرایرانی (DE)")
				&& CleanExitPlan.ExplainFa(clean, Now).Contains("تاخیر 100 میلی‌ثانیه")
				&& CleanExitPlan.ExplainFa(C("i", "free", "IR", 0, true, 0, 0), Now).Contains("خروجی ایران است")
				&& CleanExitPlan.ExplainFa(null, Now) == "نامشخص");

			Console.WriteLine(fail == 0 ? "ALL OK" : $"{fail} FAILED");
			return fail == 0 ? 0 : 1;
		}
	}
}
