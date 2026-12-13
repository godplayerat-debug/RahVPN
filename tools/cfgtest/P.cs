namespace Rah { static class P { static void Main(string[] a) {
	// «dotnet run --configfile X -- split» آرگومان‌های --configfile را هم به برنامه می‌دهد؛ پس دنبال کلمهٔ حالت بگرد
	string m = System.Linq.Enumerable.FirstOrDefault(a, x => x == "split" || x == "only" || x == "full") ?? "";
	// v0.10.6: قواعد ایران (geoip-ir / geosite-ir) از پوشهٔ engines
	string dir = null;
	foreach (var start in new[] { System.IO.Directory.GetCurrentDirectory(), System.AppContext.BaseDirectory })
		for (var d = new System.IO.DirectoryInfo(start); d != null && dir == null; d = d.Parent)
			if (System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "engines", "geoip-ir.srs"))) dir = System.IO.Path.Combine(d.FullName, "engines");
	System.Console.Error.WriteLine("rule dir: " + (dir ?? "NOT FOUND"));
	SingBoxConfig.RuleDir = dir;
	if (m == "split" || m == "only") System.Console.Write(SingBoxConfig.Build(10801, true, "VPN-Engine-v8.exe", new[] { "chrome.exe", "IDMan.exe" }, new[] { "aparat.com", "digikala.com" }, m == "only"));
	else System.Console.Write(SingBoxConfig.Build(10801, m != "full"));
} } }
