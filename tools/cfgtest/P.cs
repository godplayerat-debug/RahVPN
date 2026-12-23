namespace Rah { static class P { static void Main(string[] a) {
	// «dotnet run --configfile X -- split» آرگومان‌های --configfile را هم به برنامه می‌دهد؛ پس دنبال کلمهٔ حالت بگرد
	string m = System.Linq.Enumerable.FirstOrDefault(a, x => x == "split" || x == "only" || x == "wgnat64" || x == "full" || x == "nat64" || x == "hybrid" || x == "hybridonly" || x == "googlelist" || x == "psiphon" || x == "cf" || x == "cfonly" || x == "cfranges" || x == "bpb" || x == "free") ?? "";
	// v0.10.6: قواعد ایران (geoip-ir / geosite-ir) از پوشهٔ engines
	string dir = null;
	foreach (var start in new[] { System.IO.Directory.GetCurrentDirectory(), System.AppContext.BaseDirectory })
		for (var d = new System.IO.DirectoryInfo(start); d != null && dir == null; d = d.Parent)
			if (System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "engines", "geoip-ir.srs"))) dir = System.IO.Path.Combine(d.FullName, "engines");
	System.Console.Error.WriteLine("rule dir: " + (dir ?? "NOT FOUND"));
	SingBoxConfig.RuleDir = dir;
	// 0.12.0-e203b: engines go around the TUN by full path; the CI/tests run them from this same «engines» folder
	SingBoxConfig.EngineDir = dir;
	if (m == "split" || m == "only") System.Console.Write(SingBoxConfig.Build(10801, true, "VPN-Engine-v8.exe", new[] { "chrome.exe", "IDMan.exe" }, new[] { "aparat.com", "digikala.com" }, m == "only"));
	// v0.11.0: برندهٔ شاخهٔ NAT64 روش‌های Outline/اتصال مستقیم: DNS با UDP به خود موتور، /96 دروازه‌ها بیرون از TUN
	else if (m == "nat64") System.Console.Write(SingBoxConfig.Build(10850, true, "VPN-Engine-v8.exe", null, null, false, dnsViaProxyUdp: true,
		excludeRoutes: new[] { "2001:67c:2960:6464::/96", "2a01:4f8:c2c:123f:64::/96" }));
	// 0.12.0-scan-window: WireGuard over NAT64 (xray BPB) — its IPv6 endpoints stay outside the TUN as /128 (SingBoxConfig.EngineV6Bypass)
	else if (m == "wgnat64") System.Console.Write(SingBoxConfig.Build(10834, true, "VPN-Engine-v8.exe", null, null, false,
		excludeRoutes: SingBoxConfig.MergeExcludes(SingBoxConfig.EngineV6Bypass("run -c x", new[] { "[2a01:4f9:c010:3f02:64:0:82f:457a]:2371", "[2a01:4f9:c010:3f02:64:0:823:d34c]:946" }))));
	// v0.12.0: حالت ترکیبی — DNS با UDP به موتور، دامنه‌های گوگل به SOCKS «مسیر گوگل» (10862)، QUIC رد، بقیه به مسابقهٔ موتور (10860)
	else if (m == "hybrid") System.Console.Write(SingBoxConfig.Build(10860, true, "VPN-Engine-v8.exe", null, null, false, dnsViaProxyUdp: true, hybridGooglePort: 10862));
	else if (m == "hybridonly") System.Console.Write(SingBoxConfig.Build(10860, true, "VPN-Engine-v8.exe", new[] { "chrome.exe" }, new[] { "example.com" }, true, dnsViaProxyUdp: true, hybridGooglePort: 10862));
	// 0.11.6: خروجی فقط-TCP (Psiphon): UDP رد، کارت با نام دوم، DNS موتورها = DNS شبکهٔ کاربر
	else if (m == "psiphon") System.Console.Write(SingBoxConfig.Build(10817, true, "VPN-Engine-v8.exe", tunName: "RahVPN2", engineDns: "192.168.1.1", udpOk: false));
	// 0.12.0-cf: a manual method (WireGuard 10813) combined with «مسیر کلادفلر»: Cloudflare ranges TCP 80/443 → the front (CfPlan.FrontPort)
	else if (m == "cf") System.Console.Write(SingBoxConfig.Build(10813, true, "VPN-Engine-v8.exe", cfPort: CfPlan.FrontPort));
	else if (m == "cfonly") System.Console.Write(SingBoxConfig.Build(10813, true, "VPN-Engine-v8.exe", new[] { "chrome.exe" }, new[] { "example.com" }, true, cfPort: CfPlan.FrontPort));
	// 0.12.2-pro-panels (owner field log 15:47, E203 in «کانفیگ‌های BPB»): the BPB xray (10898) — system DNS = DoH 8.8.8.8 through it (not 1.1.1.1:
	// a Cloudflare IP the worker sends to its proxy IP), its server names resolved outside the TUN, UDP rejected (the worker carries no UDP)
	else if (m == "bpb") System.Console.Write(SingBoxConfig.Build(10898, true, "VPN-Engine-v8.exe", udpOk: false, remoteDns: SingBoxConfig.BpbRemoteDns,
		engineHosts: new[] { "ja3sax9x.godplayerat.workers.dev", "104.21.76.172", "www.speedtest.net", "[2606:4700::6810:84e5]", "JA3SAX9X.godplayerat.workers.dev." }));
	// free configs (10891): Cloudflare DoH stays, the servers' names are resolved outside the TUN
	else if (m == "free") System.Console.Write(SingBoxConfig.Build(10891, true, "VPN-Engine-v8.exe", engineHosts: new[] { "de1.example-free.net", "185.1.2.3" }));
	else if (m == "cfranges") System.Console.Write(string.Join("\n", CfPlan.Ranges) + "\n");
	else if (m == "googlelist") System.Console.Write(string.Join("\n", SingBoxConfig.GoogleDomains) + "\n");
	else System.Console.Write(SingBoxConfig.Build(10801, m != "full"));
} } }
