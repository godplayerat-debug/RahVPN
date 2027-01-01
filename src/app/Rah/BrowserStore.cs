using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Rah;

/// <summary>
/// «مرورگرها» (owner item 3): profile persistence on Windows. One strict line per profile
/// (BrowserPlan.Serialize) in id\browsers\profiles.txt; identity (WebView2 user-data folder, cookies, cache,
/// history, logins, downloads) lives in id\browsers\&lt;id&gt; and is deleted whole with the profile.
/// A corrupt/tampered line is dropped with its reason, never repaired into a different method.
/// </summary>
internal static class BrowserStore
{
	internal static string Dir => Path.Combine(Paths.Root, "id", "browsers");
	static string FilePath => Path.Combine(Dir, "profiles.txt");

	/// <summary>Identity directory of one profile (WebView2 user-data folder).</summary>
	internal static string IdentityPath(BrowserProfile p)
		=> p == null ? null : Path.Combine(Paths.Root, "id", BrowserPlan.IdentityDir(p).Replace('/', Path.DirectorySeparatorChar));

	internal static List<BrowserProfile> Load(out List<string> problems)
	{
		problems = new List<string>();
		var list = new List<BrowserProfile>();
		try
		{
			if (!File.Exists(FilePath)) return list;
			foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
			{
				if (string.IsNullOrWhiteSpace(line)) continue;
				if (BrowserPlan.TryParse(line, out var p, out var why))
				{
					if (list.Any(x => x.Id == p.Id)) { problems.Add("پروفایل تکراری کنار گذاشته شد: " + p.Name); continue; }
					list.Add(p);
				}
				else problems.Add(why);
			}
		}
		catch (Exception ex) { problems.Add("خواندن پروفایل‌های مرورگر نشد: " + ex.GetType().Name); }
		return list;
	}

	static void Save(List<BrowserProfile> list)
	{
		Directory.CreateDirectory(Dir);
		string tmp = FilePath + ".tmp";
		File.WriteAllLines(tmp, list.Select(BrowserPlan.Serialize), new UTF8Encoding(false));
		if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
	}

	static string Hex(int bytes)
	{
		var b = new byte[bytes];
		using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
		return string.Concat(b.Select(x => x.ToString("x2")));
	}

	/// <summary>Create a profile: fresh random id + fingerprint seed, method/country locked from now on.</summary>
	internal static bool Create(string name, string method, string country,
		out BrowserProfile profile, out string reasonFa)
	{
		var list = Load(out var problems);
		if (BrowserPlan.StoreWriteBlocked(problems)) // debug 5b: corrupt store is not absent; never rewrite it away
		{ profile = null; reasonFa = string.Join("\n", problems) + "\nساخت مرورگر تازه تا روشن شدن ذخیره‌گاه پروفایل‌ها انجام نمی‌شود (فایل دست نخورد)"; return false; }
		long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		for (int i = 0; i < 8; i++)
		{
			if (!BrowserPlan.TryCreate(Hex(8), name, method, country, Hex(16), now, out var created, out reasonFa))
			{ profile = null; return false; }
			if (list.Any(x => x.Id == created.Id)) continue; // id collision: new random id
			profile = created;
			list.Add(created);
			try { Save(list); Directory.CreateDirectory(IdentityPath(created)); }
			catch (Exception ex) { reasonFa = "ذخیرهٔ پروفایل نشد: " + ex.GetType().Name; profile = null; return false; }
			reasonFa = "";
			return true;
		}
		profile = null; reasonFa = "شناسهٔ یکتا برای مرورگر ساخته نشد؛ دوباره تلاش کنید";
		return false;
	}

	internal static bool ChangeMethod(BrowserProfile p, string method, string country, out string reasonFa)
	{
		reasonFa = "";
		if (p == null) { reasonFa = "پروفایل نیست"; return false; }
		var list = Load(out var problems);
		if (BrowserPlan.StoreWriteBlocked(problems)) { reasonFa = string.Join("\n", problems); return false; }
		string cc = BrowserPlan.CountryLockable(method) ? (country ?? "").Trim().ToUpperInvariant() : "";
		if (!BrowserPlan.TryCreate(p.Id, p.Name, method, cc, p.Seed, p.CreatedUnix, out var changed, out reasonFa)) return false;
		int i = list.FindIndex(x => x.Id == p.Id); if (i < 0) { reasonFa = "پروفایل پیدا نشد"; return false; }
		list[i] = changed;
		try { Save(list); } catch (Exception ex) { reasonFa = "ذخیره نشد: " + ex.GetType().Name; return false; }
		return true;
	}
	/// <summary>Delete a profile and its whole identity directory. The caller closes its browser/engine first
	/// (BrowserPlan.DeleteSteps order); a directory that cannot be deleted is reported, not hidden.</summary>
	internal static bool Delete(BrowserProfile p, out string reasonFa)
	{
		reasonFa = "";
		if (p == null) { reasonFa = "پروفایل نیست"; return false; }
		var loaded = Load(out var problems);
		if (BrowserPlan.StoreWriteBlocked(problems)) // debug 5b: deleting would rewrite away the corrupt lines too
		{ reasonFa = string.Join("\n", problems) + "\nحذف تا روشن شدن ذخیره‌گاه پروفایل‌ها انجام نمی‌شود (فایل دست نخورد)"; return false; }
		var list = loaded.Where(x => x.Id != p.Id).ToList();
		try { Save(list); }
		catch (Exception ex) { reasonFa = "حذف پروفایل از فهرست نشد: " + ex.GetType().Name; return false; }
		try
		{
			string dir = IdentityPath(p);
			if (Directory.Exists(dir)) Directory.Delete(dir, true);
		}
		catch (Exception ex)
		{
			reasonFa = "پروفایل حذف شد ولی پوشهٔ هویتش پاک نشد (" + ex.GetType().Name
				+ ")؛ مرورگرش را ببندید و پوشهٔ id\\browsers\\" + p.Id + " را دستی پاک کنید";
			return false;
		}
		return true;
	}

	/// <summary>First free loopback port for a browser engine (10901+, never a reserved engine port, and the
	/// +1/+10 neighbours the Tor control / Ghost uplinks use are free too). 0 = none found.</summary>
	internal static int AllocatePort(ICollection<int> inUse)
	{
		for (int port = 10901; port < 11000; port += 20)
		{
			if (!BrowserPlan.PortUsable(port) || (inUse != null && inUse.Contains(port))) continue;
			if (Free(port) && Free(port + 1) && Free(port + 10) && Free(port + 13)) return port;
		}
		return 0;
	}

	static bool Free(int port)
	{
		try
		{
			var l = new TcpListener(IPAddress.Loopback, port);
			l.Start(); l.Stop(); return true;
		}
		catch { return false; }
	}

	/// <summary>Is the locked method's account/config ready? (ConnectGate rule: only the open button greys.)</summary>
	internal static bool MethodConfigured(BrowserProfile p)
	{
		if (p == null) return false;
		switch (p.Method)
		{
			case "fenix": return FenixNet.SignedIn;
			case "ghost": return GhostNet.SignedIn;
			case "windscribe": return WgStore.Count(WgConfig.Source.Windscribe) > 0;
			case "proton": return WgStore.Count(WgConfig.Source.Proton) > 0;
			default: return true;
		}
	}

	/// <summary>Persian reason a profile cannot open right now ("" = ready to try).</summary>
	internal static string NotReadyReason(BrowserProfile p)
	{
		if (p == null) return "پروفایل نیست";
		var m = BrowserPlan.MethodOf(p.Method);
		if (m != null && m.NeedsAccount && !MethodConfigured(p))
			return "برای روش «" + m.Title + "» اول از تنظیمات همان روش وارد حساب شوید / کانفیگ را آماده کنید";
		return "";
	}
}
