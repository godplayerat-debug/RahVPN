// v0.11.0: آزمون واحد داوری E203 (TunCheck.Judge) — به‌ویژه خروجی NAT64 که IP آن با IP مسابقه فرق می‌کند.
namespace Rah { static class P {
	static int fail;
	static void Ok(string name, string got, bool wantPass)
	{
		bool pass = got == null;
		System.Console.WriteLine($"{(pass == wantPass ? "OK  " : "FAIL")} {name}: {(got ?? "pass")}");
		if (pass != wantPass) fail++;
	}
	static Trace T(string ip, string loc, string colo = "FRA", string warp = "off") => Trace.Parse($"fl=1\nip={ip}\nloc={loc}\ncolo={colo}\nwarp={warp}\n");
	static int Main()
	{
		var user = T("5.120.10.20", "IR", "IKA");             // IP واقعی کاربر ایرانی
		var race = T("185.10.20.30", "DE");                     // آزمون مسابقه از دروازهٔ NAT64 (level66)
		var gwOther = T("185.10.20.31", "DE");                  // همان دروازه، IPv4 دیگری از استخر خروجی
		var gwSwitched = T("46.4.10.11", "FI", "HEL");          // موتور به دروازهٔ بعدی رفت
		var e = TunPath.Engine;

		// ── NAT64 (Outline/اتصال مستقیم): تونل سالم ──
		Ok("nat64 same IP as race", TunCheck.Judge(e, true, true, race, user, race, 10, 12), true);
		Ok("nat64 other IPv4 of the gateway pool (the 0.11.0 test-build E203)", TunCheck.Judge(e, true, true, race, user, gwOther, 10, 12), true);
		Ok("nat64 engine switched gateway", TunCheck.Judge(e, true, true, race, user, gwSwitched, 10, 11), true);
		Ok("nat64 real IP unknown (pre-tunnel trace failed)", TunCheck.Judge(e, true, true, race, null, gwOther, 0, 3), true);
		// ── NAT64: تونل خراب همچنان رد می‌شود ──
		Ok("nat64 no answer through the tun", TunCheck.Judge(e, true, true, race, user, null, 10, 10), false);
		Ok("nat64 leak: Iranian exit", TunCheck.Judge(e, true, true, race, user, user, 10, 12), false);
		Ok("nat64 leak: user's own IPv6", TunCheck.Judge(e, true, true, race, user, T("2a01:5ec0:1000::1", "DE"), 10, 12), false);
		Ok("nat64 leak: exit = real IP (non-IR geo)", TunCheck.Judge(e, true, true, race, T("91.1.2.3", "TR"), T("91.1.2.3", "TR"), 10, 12), false);
		Ok("nat64 engine got no connection (traffic bypassed the tun)", TunCheck.Judge(e, true, true, race, user, gwOther, 10, 10), false);
		Ok("nat64 engine stats unreadable", TunCheck.Judge(e, true, true, race, user, gwOther, -1, -1), false);
		Ok("nat64 another VPN in front (foreign exit, engine idle)", TunCheck.Judge(e, true, true, race, user, T("104.28.1.1", "NL"), 10, 10), false);
		// ── شاخهٔ موتور بدون NAT64: IP باید همان IP آزمون موتور باشد ──
		Ok("engine direct same IP", TunCheck.Judge(e, false, false, user, user, user, 1, 2), true);
		Ok("engine direct other IP", TunCheck.Judge(e, false, false, user, user, gwOther, 1, 2), false);
		// ── Psiphon و WARP: رفتار قبلی ──
		Ok("psiphon new server", TunCheck.Judge(TunPath.Psiphon, true, false, T("1.2.3.4", "NL"), user, T("5.6.7.8", "DE"), 0, 0), true);
		Ok("psiphon exit = real IP", TunCheck.Judge(TunPath.Psiphon, true, false, T("1.2.3.4", "NL"), T("9.9.9.1", "TR"), T("9.9.9.1", "TR"), 0, 0), false);
		Ok("psiphon Iranian exit", TunCheck.Judge(TunPath.Psiphon, true, false, T("1.2.3.4", "NL"), user, user, 0, 0), false);
		Ok("warp exit", TunCheck.Judge(TunPath.Warp, false, false, T("1.2.3.4", "IR"), user, T("104.28.0.9", "IR", "IKA", "on"), 0, 0), true);
		Ok("warp no warp, other IP", TunCheck.Judge(TunPath.Warp, false, false, T("1.2.3.4", "IR"), user, user, 0, 0), false);
		Ok("trace parse needs ip=", Trace.Parse("<html>blocked</html>") == null ? null : "parsed", true);
		System.Console.WriteLine(fail == 0 ? "TUNCHECK TEST OK" : $"TUNCHECK TEST FAILED ({fail})");
		return fail == 0 ? 0 : 1;
	}
} }
