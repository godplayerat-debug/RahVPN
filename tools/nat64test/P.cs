// 0.12.0-nat64gw (user request 2026-12-21): «دروازهٔ NAT64» — a manual NAT64 gateway COUNTRY per mode for every method that leaves through
// NAT64 (default Auto = fastest, unchanged), Auto fallback when the chosen country fails (said in the log, never silent), the WARP/MASQUE
// over NAT64 pool extended with the other operators of rah-outline's book (field: nat64.net de/uk answered 0 in every run, only fi worked),
// and a 10-min sit-out per network for a gateway whose scan answered 0. NAT64 is never «مستقیم».
// Each check fails without the part it covers: tools/nat64mutants.ps1 mutates Nat64Plan.cs / RoutePlan.cs / Methods.cs (compiled) and
// Engines.cs / MainForm.cs / EndpointScan.cs / WarpscoutScan.cs (wiring, read as text; RAH_N64_SRC=«relative path=mutated copy»).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Rah
{
	/// <summary>Methods.cs needs only Paths.Root (methods.txt); the test never saves.</summary>
	internal static class Paths { internal static readonly string Root = Path.Combine(Path.GetTempPath(), "rahvpn-nat64test"); }

	static class P
	{
		static int fail;
		static void Ok(string name, bool cond, string detail = "")
		{
			Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
			if (!cond) fail++;
		}
		static string Root()
		{
			foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
				for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
					if (File.Exists(Path.Combine(d.FullName, "src", "app", "Rah", "Nat64Plan.cs"))) return d.FullName;
			throw new Exception("repo root not found");
		}
		static string Src(string root, string rel)
		{
			var o = Environment.GetEnvironmentVariable("RAH_N64_SRC");
			if (!string.IsNullOrEmpty(o)) { int i = o.IndexOf('='); if (i > 0 && o.Substring(0, i) == rel) return File.ReadAllText(o.Substring(i + 1)).Replace("\r", ""); }
			return File.ReadAllText(Path.Combine(root, rel)).Replace("\r", "");
		}
		static bool NoDirect(string s) => !(s ?? "").Replace("مستقیم نیست", "").Contains("مستقیم");
		static string Names(IEnumerable<PlanItem> l) => string.Join(",", l.Select(x => x.Name));
		static readonly TimeSpan T0 = TimeSpan.FromSeconds(1000);

		static int Main()
		{
			string root = Root();
			var pool = RoutePlan.Nat64Prefixes;

			// ── extended pool: the three nat64.net gateways as before + the other operators of rah-outline's book ──
			Ok("pool keeps the old ids first (caches stay valid)", pool.Length >= 3 && pool[0] == ("de", "2a01:4f8:c2c:123f:64::") && pool[1] == ("fi", "2a01:4f9:c010:3f02:64::") && pool[2] == ("uk", "2a00:1098:2b::"));
			foreach (var (name, pre) in new[] { ("level66-de", "2001:67c:2960:6464::"), ("trex-fi", "2001:67c:2b0:db32:0:1::"), ("nat64net-uk2", "2a00:1098:2c:1::"), ("ztvi-us", "2602:fc59:b0:64::") })
				Ok($"pool has {name}", pool.Any(g => g.Prefix == pre && Nat64Plan.CountryOf(g.Cc) == Nat64Plan.CountryOf(name)) && Methods.Nat64Book.Any(b => b.Name == name && b.Prefix == pre), string.Join(",", pool.Select(g => g.Cc)));
			Ok("pool = Nat64Plan.Pool, ids unique", pool.Length == Nat64Plan.Pool.Length && pool.Select(g => g.Cc).Distinct().Count() == pool.Length);
			foreach (var cc in new[] { "de", "fi", "uk" })
				Ok($"more than one operator in {cc}", pool.Count(g => Nat64Plan.CountryOf(g.Cc) == cc) >= 2);
			Ok("every pool prefix is a book gateway (same operators as rah-outline)", pool.All(g => Methods.Nat64Book.Any(b => b.Prefix == g.Prefix)));

			// ── countries ──
			Ok("country of ids / book names", Nat64Plan.CountryOf("de2") == "de" && Nat64Plan.CountryOf("nat64net-uk2") == "uk" && Nat64Plan.CountryOf("level66-de") == "de"
				&& Nat64Plan.CountryOf("ztvi-us") == "us" && Nat64Plan.CountryOf("fi") == "fi" && Nat64Plan.CountryOf("trex-fi") == "fi");
			Ok("picker countries from the extended WARP pool", string.Join(",", Methods.Nat64Countries(Mode.WireGuard)) == "de,fi,uk,us" && string.Join(",", Methods.Nat64Countries(Mode.Masque)) == "de,fi,uk,us"
				&& string.Join(",", Methods.Nat64Countries(Mode.Foreign)) == "de,fi,uk,us", string.Join(",", Methods.Nat64Countries(Mode.WireGuard)));
			Ok("Outline/Direct countries from rah-outline's book", string.Join(",", Methods.Nat64Countries(Mode.Outline)) == "de,fi,uk,us" && string.Join(",", Methods.Nat64Countries(Mode.Direct)) == "de,fi,uk,us");
			Ok("gateway list per mode: Outline/Direct = rah-outline's book, WARP modes = pool, Hybrid = both", Nat64Plan.GatewaysOf(Mode.Outline, new[] { "x-se" }).SequenceEqual(new[] { "x-se" })
				&& Nat64Plan.GatewaysOf(Mode.Direct, new[] { "x-se" }).SequenceEqual(new[] { "x-se" }) && !Nat64Plan.GatewaysOf(Mode.WireGuard, new[] { "x-se" }).Contains("x-se")
				&& Nat64Plan.GatewaysOf(Mode.Hybrid, new[] { "x-se" }).Contains("x-se") && Nat64Plan.GatewaysOf(Mode.Hybrid, new[] { "x-se" }).Contains("de2") && !Nat64Plan.GatewaysOf(Mode.Auto, new[] { "x-se" }).Any());
			Ok("only countries a list really has", string.Join(",", Nat64Plan.CountriesIn(new[] { "de", "uk2" })) == "de,uk" && Nat64Plan.CountriesIn(new string[0]).Length == 0);

			// ── offered per mode; never Auto (unchanged) / Psiphon (no NAT64) ──
			var offered = new[] { Mode.Foreign, Mode.WireGuard, Mode.Masque, Mode.Outline, Mode.Direct, Mode.Hybrid };
			foreach (Mode m in Enum.GetValues(typeof(Mode))) Ok($"offered {m}", Nat64Plan.Offered(m) == offered.Contains(m));
			Ok("keys per mode", Nat64Plan.Key(Mode.WireGuard) == "nat64.wireguard" && Nat64Plan.Key(Mode.Hybrid) == "nat64.hybrid" && Nat64Plan.Key(Mode.Auto) == null && Nat64Plan.Keys.Length == 6);
			foreach (var m in offered)
			{
				var o = Methods.Nat64Gateways(m);
				Ok($"options {m}: Auto first + countries", o[0].Id == Nat64Plan.Auto && o.Skip(1).Select(x => x.Id).SequenceEqual(Methods.Nat64Countries(m)), string.Join(",", o.Select(x => x.Id)));
				Ok($"options {m} never «مستقیم»", o.All(x => NoDirect(x.Title) && NoDirect(x.Desc) && NoDirect(x.Hint)));
			}

			// ── settings: default Auto, per mode, saved ──
			Methods.Apply(new string[0]);
			Ok("default Auto everywhere", offered.All(m => Methods.Nat64Country(m) == null && Methods.Route(Nat64Plan.Key(m)) == Nat64Plan.Auto));
			Methods.Apply(new[] { "nat64.wireguard=de", "nat64.outline=us", "nat64.masque=xx" });
			Ok("choice per mode", Methods.Nat64Country(Mode.WireGuard) == "de" && Methods.Nat64Country(Mode.Outline) == "us" && Methods.Nat64Country(Mode.Direct) == null);
			Ok("unknown country → Auto", Methods.Nat64Country(Mode.Masque) == null);
			Ok("Auto mode never takes a country", Methods.Nat64Country(Mode.Auto) == null && Methods.Nat64Country(Mode.Psiphon) == null);
			Ok("saved in methods.txt", Methods.Lines().Contains("nat64.wireguard=de") && Methods.Lines().Contains("nat64.outline=us"), string.Join(" ", Methods.Lines()));
			Ok("Choice: only a covered country", Nat64Plan.Choice("de", new[] { "de", "fi" }) == "de" && Nat64Plan.Choice("us", new[] { "de" }) == null && Nat64Plan.Choice("auto", new[] { "auto" }) == null && Nat64Plan.Choice(null, new[] { "de" }) == null);
			Methods.Apply(new[] { "nat64.wireguard=auto", "nat64.outline=auto" });
			Ok("rah-outline flag", Nat64Plan.RahArg("de") == " -nat64-country de" && Nat64Plan.RahArg(null) == "" && Nat64Plan.RahArg("") == "");

			// ── ports: one per gateway and family, clear of every other engine ──
			var ports = pool.SelectMany(g => new[] { Nat64Plan.PortOf(g.Cc, true), Nat64Plan.PortOf(g.Cc, false) }).ToList();
			var taken = Enumerable.Range(10811, 11).Concat(Enumerable.Range(10840, 27)).Concat(new[] { 10870, 10871, 10872, 10880, 10881 })
				.Concat(RoutePlan.HybridWarpPorts).Concat(RoutePlan.HybridWarpPorts.Select(p => p + 100)).ToHashSet();
			Ok("NAT64 engine ports unique and free", ports.Distinct().Count() == ports.Count && ports.All(p => p >= 10900 && !taken.Contains(p) && !taken.Contains(p + 10) && !ports.Contains(p + 10)), string.Join(",", ports));
			Ok("unknown gateway has no port", Nat64Plan.PortOf("zz", true) < 0);

			// ── Choose: Auto / sit-out / chosen country / fallback ──
			var a = Nat64Plan.Choose(pool, null, null);
			Ok("Auto: whole pool, no fallback", a.Primary.Count == pool.Length && a.Fallback.Count == 0 && a.Country == null && !a.FellBack);
			var so = Nat64Plan.Choose(pool, new HashSet<string> { "de", "uk" }, null);
			Ok("sit-out gateways left out", !so.Primary.Any(g => g.Cc == "de" || g.Cc == "uk") && so.Primary.Count == pool.Length - 2 && so.SatOut.SequenceEqual(new[] { "de", "uk" }));
			var allOut = Nat64Plan.Choose(pool, pool.Select(g => g.Cc).ToList(), null);
			Ok("all sitting out → all run (never nothing)", allOut.Primary.Count == pool.Length && allOut.AllSatOut && allOut.SatOut.Count == 0);
			var de = Nat64Plan.Choose(pool, null, "de");
			Ok("Germany: its gateways first", de.Country == "de" && de.Primary.Select(g => g.Cc).SequenceEqual(new[] { "de", "de2" }), string.Join(",", de.Primary.Select(g => g.Cc)));
			Ok("Germany: the rest is the Auto fallback", de.Fallback.Count == pool.Length - 2 && !de.Fallback.Any(g => Nat64Plan.CountryOf(g.Cc) == "de") && !de.FellBack);
			var deOut = Nat64Plan.Choose(pool, new HashSet<string> { "de" }, "de");
			Ok("Germany with nat64.net de sitting out: level66 de2 still Germany", deOut.Primary.Select(g => g.Cc).SequenceEqual(new[] { "de2" }) && !deOut.FellBack);
			var gone = Nat64Plan.Choose(pool, new HashSet<string> { "de", "de2" }, "de");
			Ok("Germany all out → Auto, said (FellBack)", gone.FellBack && gone.Country == null && gone.Fallback.Count == 0 && gone.Primary.Count == pool.Length - 2);
			Ok("fallback line says Auto, never «مستقیم»", Nat64Plan.Lines("WireGuard", "de", gone).Any(l => l.Contains("خودکار") && l.Contains(Nat64Plan.CountryName("de"))) && Nat64Plan.Lines("WireGuard", "de", gone).All(NoDirect));
			Ok("choice line names the country and the fallback", Nat64Plan.Lines("WireGuard", "de", de).Any(l => l.Contains(Nat64Plan.CountryName("de")) && l.Contains("de2") && l.Contains("خودکار")));
			Ok("sit-out line", Nat64Plan.Lines("MASQUE", null, so).Any(l => l.Contains("۰ جواب") && l.Contains("de") && l.Contains("uk")) && Nat64Plan.Lines("MASQUE", null, a).Count == 0);
			Ok("engine fallback line", Nat64Plan.EngineFallbackLine("de", "trex-fi").Contains("trex-fi") && Nat64Plan.EngineFallbackLine("de", "trex-fi").Contains("خودکار") && NoDirect(Nat64Plan.EngineFallbackLine("de", "trex-fi")));
			Ok("spread over countries", string.Join(",", Nat64Plan.Spread(new[] { ("de", "a"), ("de2", "b"), ("fi", "c"), ("uk", "d") }).Select(g => g.Cc)) == "de,fi,uk,de2");
			Ok("sit-out ids per family", Nat64Plan.IdsOf(new[] { "wg-nat64-de", "masque-nat64-uk", "wg4" }, true).SetEquals(new[] { "de" }) && Nat64Plan.IdsOf(new[] { "wg-nat64-de", "masque-nat64-uk" }, false).SetEquals(new[] { "uk" }));

			// ── sit-out book (10 min per network; any answer ends it) ──
			var book = new Nat64Plan.SitOut();
			Ok("0 answered → sits out", book.Report("wg-nat64-de", 14, 0, "wifi", T0) && book.Active("wifi", T0 + TimeSpan.FromSeconds(1)).Contains("wg-nat64-de"));
			Ok("other network not affected; unknown uplink = same", !book.Active("mobile", T0).Contains("wg-nat64-de") && book.Active(null, T0).Contains("wg-nat64-de"));
			Ok("10 minutes: out at 9:59, back at 10:00", Nat64Plan.SitOut.CooldownSec == 600 && book.Active("wifi", T0 + TimeSpan.FromSeconds(599)).Contains("wg-nat64-de") && !book.Active("wifi", T0 + TimeSpan.FromSeconds(600)).Contains("wg-nat64-de"));
			book.Report("masque-nat64-uk", 13, 0, "wifi", T0);
			Ok("an answer ends it", !book.Report("masque-nat64-uk", 13, 2, "wifi", T0 + TimeSpan.FromSeconds(5)) && !book.Active("wifi", T0 + TimeSpan.FromSeconds(6)).Contains("masque-nat64-uk"));
			Ok("nothing scanned / not a NAT64 key → no sit-out", !book.Report("wg-nat64-fi", 0, 0, "wifi", T0) && !book.Report("wg4", 50, 0, "wifi", T0) && !book.Active("wifi", T0).Contains("wg4"));

			// ── WireGuard / MASQUE plans ──
			var wgAuto = RoutePlan.Warp(true, "nat64", null, true, true);
			Ok("WireGuard on NAT64 (Auto): every gateway of the pool at once", wgAuto.Count == pool.Length && wgAuto.All(x => x.Delay == 0 && x.Name.StartsWith("wg-nat64-") && !x.GwFallback)
				&& wgAuto.Select(x => x.Port).SequenceEqual(pool.Select(g => Nat64Plan.PortOf(g.Cc, true))), Names(wgAuto));
			Ok("WireGuard peer embeds each prefix", wgAuto.All(x => x.Args.Contains(pool.First(g => "wg-nat64-" + g.Cc == x.Name).Prefix + "a29f:c001")));
			var wgDe = RoutePlan.Warp(true, "nat64", null, true, true, Nat64Plan.Choose(pool, null, "de"));
			Ok("WireGuard Germany: de gateways at once", wgDe.Where(x => x.Delay == 0).Select(x => x.Name).SequenceEqual(new[] { "wg-nat64-de", "wg-nat64-de2" }), Names(wgDe));
			Ok("WireGuard Germany: others after the fallback delay, marked and noted", wgDe.Where(x => x.Delay > 0).All(x => x.GwFallback && x.Delay == Nat64Plan.FallbackSec && x.Fallback != null && x.Fallback.Contains("خودکار"))
				&& wgDe.Count(x => x.Delay > 0) == pool.Length - 2);
			var msDe = RoutePlan.Warp(false, "nat64", null, true, true, Nat64Plan.Choose(pool, null, "de"), Nat64Plan.Choose(pool, null, "de"));
			Ok("MASQUE Germany: masque de at once, WireGuard de at 15 s (old fallback), others later", msDe.Where(x => x.Delay == 0).Select(x => x.Name).SequenceEqual(new[] { "masque-nat64-de", "masque-nat64-de2" })
				&& msDe.Where(x => x.Delay == RoutePlan.MasqueNat64FallbackSec && !x.GwFallback).Select(x => x.Name).SequenceEqual(new[] { "wg-nat64-de", "wg-nat64-de2" })
				&& msDe.Where(x => x.GwFallback).All(x => x.Delay == Nat64Plan.FallbackSec || x.Delay == Nat64Plan.FallbackSec + RoutePlan.MasqueNat64FallbackSec), Names(msDe));
			Ok("MASQUE plan ports unique", msDe.Select(x => x.Port).Distinct().Count() == msDe.Count && RoutePlan.Warp(false, "auto", null, true, true).Select(x => x.Port).Distinct().Count() == RoutePlan.Warp(false, "auto", null, true, true).Count);
			Ok("MASQUE fallback uses the WireGuard family's own pick", RoutePlan.Warp(false, "nat64", null, true, true, Nat64Plan.Choose(pool, null, null), Nat64Plan.Choose(pool, new HashSet<string> { "uk" }, null))
				.Where(x => x.Name.StartsWith("wg-nat64-")).All(x => x.Name != "wg-nat64-uk"));
			Ok("WARP direct: no NAT64", !RoutePlan.Warp(true, "direct", null, true, true, Nat64Plan.Choose(pool, null, "de")).Any(x => x.Name.Contains("nat64")));
			Ok("WARP auto without IPv6: no NAT64", !RoutePlan.Warp(true, "auto", null, false, true).Any(x => x.Name.Contains("nat64")));
			var fx = RoutePlan.ForeignNat64(Nat64Plan.Choose(pool, null, "fi"), Nat64Plan.Choose(pool, new HashSet<string> { "fi" }, "fi"));
			Ok("Non-Iranian exit: WireGuard + MASQUE per gateway, chosen first", fx.Count(x => x.Delay == 0) == 3 && fx.Where(x => x.Delay == 0).Select(x => x.Name).SequenceEqual(new[] { "wg-nat64-fi", "wg-nat64-fi2", "masque-nat64-fi2" })
				&& fx.Count == 2 * pool.Length - 1 && fx.Select(x => x.Port).Distinct().Count() == fx.Count, Names(fx));

			// ── Hybrid WARP slots ──
			var hn = RoutePlan.HybridWarps("nat64", null, true, true);
			Ok("Hybrid on NAT64 (Auto): three gateways over three countries", Names(hn) == "hybrid-wg-nat64-de,hybrid-wg-nat64-fi,hybrid-wg-nat64-uk", Names(hn));
			var hd = RoutePlan.HybridWarps("nat64", null, true, true, Nat64Plan.Choose(pool, null, "fi"));
			Ok("Hybrid Finland: fi gateways first, then the others", Names(hd) == "hybrid-wg-nat64-fi,hybrid-wg-nat64-fi2,hybrid-wg-nat64-de", Names(hd));
			Ok("Hybrid auto default: fi third engine as before", Names(RoutePlan.HybridWarps("auto", null, true, true)) == "hybrid-wg,hybrid-masque,hybrid-wg-nat64-fi");
			Ok("Hybrid auto with Germany chosen", Names(RoutePlan.HybridWarps("auto", null, true, true, Nat64Plan.Choose(pool, null, "de"))) == "hybrid-wg,hybrid-masque,hybrid-wg-nat64-de");
			Ok("Hybrid auto with fi sitting out: another gateway", Names(RoutePlan.HybridWarps("auto", null, true, true, Nat64Plan.Choose(pool, new HashSet<string> { "fi" }, null))) == "hybrid-wg,hybrid-masque,hybrid-wg-nat64-de");
			Ok("Hybrid direct: no NAT64", Names(RoutePlan.HybridWarps("direct", null, true, true)) == "hybrid-wg,hybrid-masque");

			// ── app wiring (Engines.cs / MainForm.cs / scans read as text) ──
			string eng = Src(root, "src/app/Rah/Engines.cs"), mf = Src(root, "src/app/Rah/MainForm.cs"), es = Src(root, "src/app/Rah/EndpointScan.cs"), ws = Src(root, "src/app/Rah/WarpscoutScan.cs");
			Ok("wiring: For() reads the mode's country", eng.Contains("string n64cc = Methods.Nat64Country(m);"));
			Ok("wiring: sit-out removes gateways from both families", eng.Contains("var n64Out = Nat64Plan.SitOut.Shared.Active(NetWatch.UplinkId, RouteCuts.Now);")
				&& eng.Contains("var wgPick = Nat64Plan.Choose(RoutePlan.Nat64Prefixes, Nat64Plan.IdsOf(n64Out, true), n64cc);") && eng.Contains("var msPick = Nat64Plan.Choose(RoutePlan.Nat64Prefixes, Nat64Plan.IdsOf(n64Out, false), n64cc);"));
			Ok("wiring: WireGuard / MASQUE plan gets the picks", eng.Contains("v6, hasPs, wg ? wgPick : msPick, wgPick))"));
			Ok("wiring: Auto / Non-Iranian exit NAT64 from the pick", eng.Contains("foreach (var it in RoutePlan.ForeignNat64(wgPick, msPick)) l.Add(Aether(it));") && eng.Contains("if (m == fo || m == auto && v6)"));
			Ok("wiring: Hybrid WARP + upstream get the choice", eng.Contains("l.Add(new Candidate(true, v6, hasPs, wgPick, n64cc));") && eng.Contains("v6, hasPs, n64Pick).Select(Aether).ToArray();")
				&& eng.Contains("? new Candidate(up.Name, up.Port, up.Port, v6, up.Args, \"\", n64Country)"));
			Ok("wiring: Outline / Direct engines get -nat64-country", eng.Contains("psb + (rg != null ? \" --psiphon-region \" + rg : \"\"), n64cc));") && eng.Contains("$\" -nat64 {Methods.Nat64Arg}\" + Nat64Plan.RahArg(n64Country) +"));
			Ok("wiring: engine Auto fallback shown (stats n64fb)", eng.Contains("Nat64FellBack = Nat64Active && Nat64Country != null && st.N64Fallback;") && eng.Contains("if (Nat64FellBack) Notice = Nat64Plan.EngineFallbackLine(Nat64Country, st.Gw);")
				&& eng.Contains("case \"n64fb\": o.N64Fallback = kv[1] == \"1\"; break;"));
			Ok("wiring: fallback flag carried to the engine", eng.Contains("FallbackNote = it.Fallback, GwFallback = it.GwFallback };"));
			Ok("wiring: Auto fallback gateways leave the race once the choice connected", eng.Contains("if (!c.GwFallback)") && eng.Contains("var gwFb = pending.Where(t => tasks[t].GwFallback && clock.Elapsed.TotalSeconds < tasks[t].Delay).ToList();")
				&& eng.Contains("foreach (var t in gwFb) pending.Remove(t);"));
			Ok("wiring: race logs the NAT64 plan", eng.Contains("foreach (var line in Nat64Plan.Lines(\"WireGuard\", n64cc, wgP)) log.Report(line);") && eng.Contains("foreach (var line in Nat64Plan.Lines(\"MASQUE\", n64cc, msP)) log.Report(line);"));
			Ok("wiring: BPB / warpscout / own scan results feed the sit-out", eng.Contains("Nat64Report(\"wg-nat64-\" + kv.Key, kv.Value.Scanned, kv.Value.Ranked.Count, n64Net, log);")
				&& eng.Contains("Nat64Report(kv.Key, kv.Value.Scanned, kv.Value.Ranked.Count, wsNet, log);") && eng.Contains("Nat64Report(kv.Key, kv.Value.Scanned, kv.Value.Answered, NetWatch.UplinkId, log);")
				&& eng.Contains("if (Nat64Plan.SitOut.Shared.Report(key, scanned, answered, uplink, RouteCuts.Now))"));
			Ok("wiring: own scan counts NAT64 answers", es.Contains("if (cc != null) res.Nat64[key] = (pool.Count, ok1);"));
			Ok("wiring: warpscout counts scanned endpoints", ws.Contains("Scanned = res?.Total ?? 0 };"));
			Ok("wiring: UI row shown when the routes use NAT64", mf.Contains("n64Shown = n64Combo != null && Nat64Plan.Offered(m) && UsesNat64(m);"));
			Ok("wiring: UI row laid out", mf.Contains("if (n64Combo != null && n64Shown) Row(n64Lbl, n64Combo, n64Desc);"));
			Ok("wiring: UI lists this mode's countries and shows its saved choice", mf.Contains("var opts = Methods.Nat64Gateways(m);") && mf.Contains("var ns = Methods.Find(opts, Methods.Route(Nat64Plan.Key(m)));"));
			Ok("wiring: UI saves per mode", mf.Contains("Methods.SetRoute(key, (n64Combo.SelectedItem as Opt)?.Id ?? Nat64Plan.Auto);"));
			Ok("wiring: UI locked while connecting", mf.Contains("new Control[] { optBranch, optStrat, optDns, cfCombo, n64Combo }"));
			Ok("wiring: connect log names the choice", mf.Contains("Log(\"دروازهٔ NAT64: \" + (Methods.Nat64Country((Mode)mi) is string n64c"));
			Ok("wiring: row only where NAT64 is used", mf.Contains("Mode.WireGuard => Methods.Route(\"wg.route\") is \"auto\" or \"nat64\",") && mf.Contains("Mode.Outline => Methods.OutlineBranch != \"direct\","));

			Console.WriteLine(fail == 0 ? "ALL NAT64 GATEWAY CHECKS PASSED" : $"{fail} NAT64 GATEWAY CHECK(S) FAILED");
			return fail == 0 ? 0 : 1;
		}
	}
}
