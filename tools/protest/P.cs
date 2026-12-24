// 0.12.2-pro-panels (owner's request 2026-12-22): «گزینه‌های حرفه‌ای» (default off) → «پنل‌ها» (Cloudflare token → «ساخت پنل BPB» = the bundled
// BPB-Worker-Panel v5.1.1 deployed to the user's own Cloudflare account) and the manual mode «کانفیگ‌های BPB». Each check fails without the part it
// covers: tools/promutants.ps1 mutates BpbPanel.cs / FreeConfigScan.cs (compiled in) and Engines.cs / MainForm.cs / ProPanels.cs / UiText.cs /
// Errors.cs / RahVPN.csproj / the workflow (read as text; RAH_PRO_SRC=«relative path=mutated copy»). The Cloudflare API is a fake (BpbPanel.Io):
// no network is used.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Rah
{
	internal static class Paths { internal static readonly string Root = Path.Combine(Path.GetTempPath(), "rahvpn-protest"); }
	internal static class MainForm { internal const string Version = "0.12.2-test"; }

	static partial class P
	{
		static int fail;
		static void Ok(string name, bool cond, string detail = "")
		{
			Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
			if (!cond) fail++;
			if (!cond && Environment.GetEnvironmentVariable("RAH_PRO_STOPFIRST") == "1") { Console.WriteLine("STOP at first FAIL"); Environment.Exit(1); }
		}
		static string Root()
		{
			foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
				for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
					if (File.Exists(Path.Combine(d.FullName, "src", "app", "Rah", "BpbPanel.cs"))) return d.FullName;
			throw new Exception("repo root not found");
		}
		static string Src(string root, string rel)
		{
			var o = Environment.GetEnvironmentVariable("RAH_PRO_SRC");
			if (!string.IsNullOrEmpty(o)) { int i = o.IndexOf('='); if (i > 0 && o.Substring(0, i) == rel) return File.ReadAllText(o.Substring(i + 1)).Replace("\r", ""); }
			return File.ReadAllText(Path.Combine(root, rel)).Replace("\r", "");
		}
		static string Tmp(string n) { var d = Path.Combine(Path.GetTempPath(), "rahvpn-protest-" + n + "-" + Guid.NewGuid().ToString("N").Substring(0, 6)); Directory.CreateDirectory(d); return d; }

		/// <summary>Fake Cloudflare: routes by «METHOD path», records every request.</summary>
		sealed class FakeCf
		{
			internal readonly List<BpbPanel.Req> Log = new();
			internal readonly Dictionary<string, (int, string)> Routes = new();
			internal BpbPanel.Io Io(int seed = 7)
			{
				var rnd = new Random(seed);
				return new BpbPanel.Io
				{
					Send = (q, ct) =>
					{
						lock (Log) Log.Add(q);
						var key = q.Method + " " + q.Url.Replace(BpbPanel.Api, "");
						var r = Routes.TryGetValue(key, out var v) ? v : (404, "{\"success\":false,\"errors\":[{\"code\":10000,\"message\":\"no route " + key + "\"}],\"result\":null}");
						return Task.FromResult(new BpbPanel.Resp { Status = r.Item1, Body = r.Item2 });
					},
					Rand = n => rnd.Next(n),
					UtcNow = () => new DateTime(2026, 12, 22, 19, 5, 0, DateTimeKind.Utc),
				};
			}
			internal static string OkJson(string result) => "{\"success\":true,\"errors\":[],\"messages\":[],\"result\":" + result + "}";
			internal void Good()
			{
				Routes["GET /user/tokens/verify"] = (200, OkJson("{\"id\":\"t1\",\"status\":\"active\"}"));
				Routes["GET /accounts"] = (200, OkJson("[{\"id\":\"acc1\",\"name\":\"Main\"},{\"id\":\"acc2\",\"name\":\"Second\"}]"));
				Routes["GET /user"] = (200, OkJson("{\"id\":\"u1\",\"email\":\"Me@Example.COM\"}"));
				Routes["GET /accounts/acc1/workers/subdomain"] = (200, OkJson("{\"subdomain\":\"mysub\"}"));
				Routes["POST /accounts/acc1/storage/kv/namespaces"] = (200, OkJson("{\"id\":\"kv123\",\"title\":\"x\"}"));
				Routes["POST /accounts/acc1/storage/kv/namespaces/kv123/values/pwd"] = (405, "{}");
				Routes["PUT /accounts/acc1/storage/kv/namespaces/kv123/values/pwd"] = (200, OkJson("null"));
			}
			internal void Script(string name)
			{
				Routes["PUT /accounts/acc1/workers/scripts/" + name] = (200, OkJson("{\"id\":\"" + name + "\"}"));
				Routes["POST /accounts/acc1/workers/scripts/" + name + "/subdomain"] = (200, OkJson("{\"enabled\":true}"));
			}
		}

		static byte[] tampered2() { var b = File.ReadAllBytes(Path.Combine(Root(), "src/app/bpb/worker.js")); b[200] ^= 2; return b; }
		static async Task<int> Main()
		{
			string root = Root();
			const string Tok = "abcdefghijklmnopqrstuvwxyz0123456789ABCD";

			Console.WriteLine("── pins + licence ──");
			var wbytes = File.ReadAllBytes(Path.Combine(root, "src/app/bpb/worker.js"));
			string sha = string.Concat(SHA256.HashData(wbytes).Select(b => b.ToString("x2")));
			Ok("release pinned v5.1.1 of bia-pain-bache/BPB-Worker-Panel", BpbPanel.Release == "v5.1.1" && BpbPanel.Repo == "bia-pain-bache/BPB-Worker-Panel");
			Ok("bundled worker.js = the pinned sha256 / size", sha == "5f411c31573542a609d5172a3d2230cd8c84e709166e68dfe7211504d7634598" && BpbPanel.ScriptSha256 == sha && wbytes.Length == 404293 && BpbPanel.ScriptBytes == wbytes.Length, sha);
			Ok("pin check accepts the bundled file", BpbPanel.PinOk(wbytes));
			var tampered = (byte[])wbytes.Clone(); tampered[100] ^= 1;
			Ok("bundled script read back only when pinned", BpbPanel.BundledWorker() == Encoding.UTF8.GetString(wbytes) && BpbPanel.Checked(wbytes) != null && BpbPanel.Checked(tampered2()) == null);
			Ok("pin check rejects a changed file", !BpbPanel.PinOk(tampered) && !BpbPanel.PinOk(null) && !BpbPanel.PinOk(wbytes.Take(1000).ToArray()));
			string csproj = Src(root, "src/app/RahVPN.csproj");
			Ok("worker.js embedded under the name BundledWorker reads", csproj.Contains("<EmbeddedResource Include=\"bpb\\worker.js\" LogicalName=\"Rah.bpb.worker.js\" />") && BpbPanel.ResourceName == "Rah.bpb.worker.js");
			Ok("version 0.12.2", csproj.Contains("<Version>0.12.2</Version>"));
			string lic = File.ReadAllText(Path.Combine(root, "licenses/BPB-Worker-Panel-LICENSE.txt")), notice = File.ReadAllText(Path.Combine(root, "licenses/BPB-Worker-Panel-NOTICE.md")), sources = File.ReadAllText(Path.Combine(root, "licenses/SOURCES.md"));
			Ok("GPL-3.0 licence text + NOTICE + SOURCES entry", lic.Contains("GNU GENERAL PUBLIC LICENSE") && lic.Contains("Version 3") && notice.Contains("v5.1.1") && notice.Contains(BpbPanel.ScriptSha256) && sources.Contains("BPB-Worker-Panel v5.1.1"));

			Console.WriteLine("── «گزینه‌های حرفه‌ای» switch ──");
			var pr = Tmp("pro");
			Ok("default off (no file)", !BpbPanel.LoadPro(pr));
			BpbPanel.SavePro(pr, true);
			Ok("on is saved as pro.enabled=1 and read back", BpbPanel.LoadPro(pr) && File.ReadAllText(BpbPanel.ProFile(pr)).Trim() == "pro.enabled=1");
			BpbPanel.SavePro(pr, false);
			Ok("off is saved and read back", !BpbPanel.LoadPro(pr) && File.ReadAllText(BpbPanel.ProFile(pr)).Trim() == "pro.enabled=0");
			File.WriteAllText(BpbPanel.ProFile(pr), "garbage\n"); Ok("unknown content = off", !BpbPanel.LoadPro(pr));
			Ok("titles", BpbPanel.ProTitle == "گزینه‌های حرفه‌ای" && BpbPanel.PanelsTitle == "پنل‌ها" && BpbPanel.ModeTitle == "کانفیگ‌های BPB" && !BpbPanel.ModeName.Contains("مستقیم") && BpbPanel.ProHint.Contains("پیش‌فرض: خاموش"));
			Ok("Mode.Bpb appended (saved indices 0–8 unchanged)", (int)Mode.Bpb == 9 && (int)Mode.Free == 8 && (int)Mode.Hybrid == 7 && Enum.GetValues(typeof(Mode)).Length == 10);
			Ok("saved BPB mode with the switch off → «خودکار»", BpbPanel.Effective(9, false, 10) == Mode.Auto);
			Ok("saved BPB mode with the switch on → BPB", BpbPanel.Effective(9, true, 10) == Mode.Bpb);
			Ok("other saved modes unchanged by the switch", BpbPanel.Effective(8, false, 10) == Mode.Free && BpbPanel.Effective(2, true, 10) == Mode.WireGuard && BpbPanel.Effective(77, true, 10) == Mode.Auto && BpbPanel.Effective(-1, false, 10) == Mode.Auto);
			Ok("not offered the Cloudflare route combination (own engine)", !CfPlan.Offered(Mode.Bpb));
			Ok("own engine port, clear of the free-config ports", BpbPanel.EnginePort == 10898 && !new[] { FreeConfig.EnginePort, 10892, 10894, 10876, 10878 }.Contains(BpbPanel.EnginePort));

			Console.WriteLine("── JSON + token link ──");
			var j = BpbPanel.Json("{\"a\":[1,2.5,{\"b\":\"x\\\"y\\u00e9\\n\"}],\"t\":true,\"f\":false,\"n\":null,\"s\":\"\"}");
			Ok("json: nested object / array / escapes / literals", BpbPanel.Get(j, "a") is List<object> la && la.Count == 3 && (double)la[1] == 2.5 && (string)BpbPanel.Get(la[2], "b") == "x\"yé\n" && BpbPanel.Get(j, "t") is true && BpbPanel.Get(j, "f") is false && BpbPanel.Get(j, "n") == null && (string)BpbPanel.Get(j, "s") == "");
			Ok("json: garbage → null", BpbPanel.Json("{\"a\":") == null && BpbPanel.Json("") == null);
			Ok("json string escaping", BpbPanel.J("a\"b\\c\n") == "\"a\\\"b\\\\c\\u000a\"");
			var tu = Uri.UnescapeDataString(BpbPanel.TokenUrl());
			Ok("token link asks Workers Scripts + KV edit, no User Details (account tokens cannot have it)", tu.StartsWith("https://dash.cloudflare.com/profile/api-tokens?") && tu.Contains("{\"key\":\"workers_scripts\",\"type\":\"edit\"}") && tu.Contains("{\"key\":\"workers_kv_storage\",\"type\":\"edit\"}") && !tu.Contains("user_details"), tu);

			Console.WriteLine("── verify token ──");
			{
				var cf = new FakeCf(); cf.Good();
				var v = await BpbPanel.VerifyAsync(cf.Io(), "  " + Tok + " ", " Me@Example.COM ", CancellationToken.None);
				Ok("active token → accounts + email", v.Ok && v.Accounts.Count == 2 && v.Accounts[0].Id == "acc1" && v.Accounts[1].Name == "Second" && v.Email == "me@example.com", v.Why ?? "");
				Ok("calls verify → accounts (no /user when the email is typed) with the trimmed token as Bearer", cf.Log.Select(q => q.Method + " " + q.Url).SequenceEqual(new[] { "GET " + BpbPanel.Api + "/user/tokens/verify", "GET " + BpbPanel.Api + "/accounts" }) && cf.Log.All(q => q.Token == Tok));
				var cf2 = new FakeCf(); cf2.Good(); cf2.Routes["GET /user/tokens/verify"] = (200, FakeCf.OkJson("{\"id\":\"t1\",\"status\":\"disabled\"}"));
				var v2 = await BpbPanel.VerifyAsync(cf2.Io(), Tok, " Me@Example.COM ", CancellationToken.None);
				Ok("inactive token → E134, no further calls", !v2.Ok && v2.Why.StartsWith("E134|") && cf2.Log.Count == 1, v2.Why);
				var cf3 = new FakeCf(); cf3.Good(); cf3.Routes["GET /user/tokens/verify"] = (401, "{\"success\":false,\"errors\":[{\"code\":1000,\"message\":\"Invalid API Token\"}]}");
				var v3 = await BpbPanel.VerifyAsync(cf3.Io(), Tok, " Me@Example.COM ", CancellationToken.None);
				Ok("rejected token → E134 with Cloudflare's message", !v3.Ok && v3.Why.StartsWith("E134|") && v3.Why.Contains("1000: Invalid API Token"), v3.Why);
				var cf4 = new FakeCf(); var v4 = await BpbPanel.VerifyAsync(cf4.Io(), "short", " Me@Example.COM ", CancellationToken.None);
				Ok("empty / short token → E134 without a request", !v4.Ok && v4.Why.StartsWith("E134|") && cf4.Log.Count == 0);
				var cf5 = new FakeCf(); cf5.Good(); cf5.Routes["GET /accounts"] = (200, FakeCf.OkJson("[]"));
				var v5 = await BpbPanel.VerifyAsync(cf5.Io(), Tok, " Me@Example.COM ", CancellationToken.None);
				Ok("no account → E135", !v5.Ok && v5.Why.StartsWith("E135|"), v5.Why);
				var cf6 = new FakeCf(); cf6.Good(); cf6.Routes["GET /user"] = (403, "{\"success\":false,\"errors\":[{\"code\":9109,\"message\":\"Unauthorized\"}]}");
				var v6 = await BpbPanel.VerifyAsync(cf6.Io(), Tok, " Me@Example.COM ", CancellationToken.None);
				Ok("account token (/user → 9109) + typed email → accepted, email = typed (lower-cased)", v6.Ok && v6.Email == "me@example.com" && !v6.Prefilled, v6.Why ?? "");
				var cf6b = new FakeCf(); cf6b.Good(); cf6b.Routes["GET /user"] = (403, "{\"success\":false,\"errors\":[{\"code\":9109,\"message\":\"Unauthorized\"}]}");
				var v6b = await BpbPanel.VerifyAsync(cf6b.Io(), Tok, "  ", CancellationToken.None);
				Ok("no email typed + /user 9109 → E135 asking for the email", !v6b.Ok && v6b.Why == "E135|" + BpbPanel.EmailMissing, v6b.Why);
				var cf6c = new FakeCf(); cf6c.Good();
				var v6c = await BpbPanel.VerifyAsync(cf6c.Io(), Tok, "", CancellationToken.None);
				Ok("no email typed + /user ok → prefilled from /user", v6c.Ok && v6c.Prefilled && v6c.Email == "me@example.com", v6c.Why ?? "");
				foreach (var bad in new[] { "me", "me@", "@example.com", "me@example", "me@.com", "me@example.", "m e@example.com", "a@b@c.com" })
				{
					var cfb = new FakeCf(); cfb.Good();
					var vb = await BpbPanel.VerifyAsync(cfb.Io(), Tok, bad, CancellationToken.None);
					Ok("invalid typed email «" + bad + "» → E135", !vb.Ok && vb.Why.StartsWith("E135|") && !cfb.Log.Any(q => q.Url.EndsWith("/user")), vb.Why ?? "");
				}
				var io0 = new BpbPanel.Io { Send = (q, ct) => Task.FromResult(new BpbPanel.Resp { Status = 0, Body = "timeout" }) };
				var v7 = await BpbPanel.VerifyAsync(io0, Tok, " Me@Example.COM ", CancellationToken.None);
				Ok("no network → E134 saying api.cloudflare.com was not reached", !v7.Ok && v7.Why.StartsWith("E134|") && v7.Why.Contains("api.cloudflare.com"), v7.Why);
			}

			Console.WriteLine("── generators ──");
			{
				var io = new FakeCf().Io(3);
				var ids = Enumerable.Range(0, 200).Select(_ => BpbPanel.Uuid4(io)).ToList();
				var re = new Regex("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$");
				Ok("UUID v4 (BPB's isValidUUID)", ids.All(re.IsMatch) && ids.Distinct().Count() == 200, ids[0]);
				var pw = Enumerable.Range(0, 200).Select(_ => BpbPanel.PanelPassword(io)).ToList();
				Ok("panel password: 14 chars with upper, lower and digit", pw.All(p => p.Length == 14 && p.Any(char.IsUpper) && p.Any(char.IsLower) && p.Any(char.IsDigit) && p.All(char.IsLetterOrDigit)), pw[0]);
				var paths = Enumerable.Range(0, 200).Select(_ => BpbPanel.Rnd(io, BpbPanel.PathChars, 16, 32)).ToList();
				Ok("secure path: 16–32 URL-safe chars, both ends reached", paths.All(p => p.Length >= 16 && p.Length <= 32 && p.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_')) && paths.Any(p => p.Length == 16) && paths.Any(p => p.Length == 32));
				var names = Enumerable.Range(0, 50).Select(_ => BpbPanel.WorkerName(io)).ToList();
				Ok("worker name rah-bpb-xxxxxxxx (valid script / DNS label)", names.All(n => Regex.IsMatch(n, "^rah-bpb-[a-z0-9]{8}$")) && names.Distinct().Count() > 45);
				Ok("new workers.dev subdomain: rah + 12 [a-z0-9]", Regex.IsMatch(BpbPanel.NewSubdomain(io), "^rah[a-z0-9]{12}$"));
				Ok("real random spans its range", Enumerable.Range(0, 400).Select(_ => BpbPanel.RandomInt(4)).Distinct().Count() == 4 && BpbPanel.RandomInt(1) == 0);
			}

			Console.WriteLine("── deploy (fake Cloudflare) ──");
			string worker = Encoding.UTF8.GetString(wbytes);
			{
				var cf = new FakeCf(); cf.Good();
				// worker name is the first random draw after the subdomain step → find it by replaying the same seed
				var probe = cf.Io(11); string name = BpbPanel.WorkerName(probe); cf.Script(name);
				var steps = new List<string>();
				var d = await BpbPanel.DeployAsync(cf.Io(11), Tok, new BpbPanel.Account { Id = "acc1", Name = "Main" }, "me@example.com", worker, steps.Add, CancellationToken.None);
				Ok("deploy succeeds on a good account", d.Panel != null && d.Why == null, d.Why ?? "");
				var seq = cf.Log.Select(q => q.Method + " " + q.Url.Replace(BpbPanel.Api, "")).ToList();
				Ok("API order: subdomain → KV → script → workers.dev on → panel password", seq.SequenceEqual(new[] { "GET /accounts/acc1/workers/subdomain", "POST /accounts/acc1/storage/kv/namespaces", "PUT /accounts/acc1/workers/scripts/" + name, "POST /accounts/acc1/workers/scripts/" + name + "/subdomain", "PUT /accounts/acc1/storage/kv/namespaces/kv123/values/pwd" }), string.Join(" | ", seq));
				Ok("every call carries the token", cf.Log.All(q => q.Token == Tok));
				Ok("progress steps reported", steps.Count == 5 && steps[0].Contains("workers.dev") && steps[2] == "بارگذاری اسکریپت");
				var kvReq = cf.Log[1]; var kvJs = JsonDocument.Parse(Encoding.UTF8.GetString(kvReq.Body)).RootElement;
				Ok("KV namespace titled after the worker", kvJs.GetProperty("title").GetString() == name + "-kv" && kvReq.ContentType == "application/json");
				var up = cf.Log[2]; string body = Encoding.UTF8.GetString(up.Body);
				var bm = Regex.Match(up.ContentType ?? "", "^multipart/form-data; boundary=(.+)$");
				Ok("script upload is multipart with its boundary", bm.Success && body.StartsWith("--" + bm.Groups[1].Value + "\r\n") && body.TrimEnd().EndsWith("--" + bm.Groups[1].Value + "--"));
				var meta = Regex.Match(body, "name=\"metadata\"[^\r]*\r\nContent-Type: application/json\r\n\r\n(\\{.*?\\})\r\n--", RegexOptions.Singleline);
				Ok("metadata part present", meta.Success);
				if (meta.Success)
				{
					var m = JsonDocument.Parse(meta.Groups[1].Value).RootElement;
					var bd = m.GetProperty("bindings")[0];
					Ok("metadata: ES module worker.js, nodejs_compat, today's date", m.GetProperty("main_module").GetString() == "worker.js" && m.GetProperty("compatibility_flags")[0].GetString() == "nodejs_compat" && m.GetProperty("compatibility_date").GetString() == "2026-12-22");
					Ok("metadata: KV bound as «kv» (BPB reads env.kv)", bd.GetProperty("type").GetString() == "kv_namespace" && bd.GetProperty("name").GetString() == "kv" && bd.GetProperty("namespace_id").GetString() == "kv123" && m.GetProperty("bindings").GetArrayLength() == 1);
				}
				var part = Regex.Match(body, "name=\"worker.js\"; filename=\"worker.js\"\r\nContent-Type: application/javascript\\+module\r\n\r\n(.*)\r\n--", RegexOptions.Singleline);
				Ok("script part is an ES module named worker.js", part.Success);
				string script = part.Success ? part.Groups[1].Value : "";
				if (Environment.GetEnvironmentVariable("RAH_PRO_SCRIPTOUT") is string so && so != "") { File.WriteAllText(so, script); File.WriteAllText(so + ".txt", name + ".mysub.workers.dev\n" + d.Panel?.Path + "\n" + d.Panel?.Password); }
				Ok("script = settings block + the pinned worker.js unchanged", script.EndsWith(worker) && script.IndexOf("const EMBEDED_SETTINGS = ") < script.Length - worker.Length);
				Ok("no env vars UUID / TR_PASS (BPB v5 refuses them)", !body.Contains("\"plain_text\"") && !body.Contains("\"UUID\""));
				var sm = Regex.Match(script, "const EMBEDED_SETTINGS = (\\{.*?\\});", RegexOptions.Singleline);
				Ok("settings block found", sm.Success);
				if (sm.Success)
				{
					var s = JsonDocument.Parse(sm.Groups[1].Value).RootElement;
					var keys = s.EnumerateObject().Select(p => p.Name).ToArray();
					Ok("settings keys = BPB-Wizard v3 (accID … mainDomain)", keys.SequenceEqual(new[] { "accID", "accEmail", "apiToken", "vlUUID", "trPass", "securePath", "proxyIpMode", "proxyIPs", "prefixes", "fallback", "dohUrl", "mainDomain" }), string.Join(",", keys));
					Ok("settings: account, email (= panel username), token", s.GetProperty("accID").GetString() == "acc1" && s.GetProperty("accEmail").GetString() == "me@example.com" && s.GetProperty("apiToken").GetString() == Tok);
					Ok("settings: proxyip mode, empty lists", s.GetProperty("proxyIpMode").GetString() == "proxyip" && s.GetProperty("proxyIPs").GetArrayLength() == 0 && s.GetProperty("prefixes").GetArrayLength() == 0);
					Ok("settings: main domain = worker on the account's workers.dev", s.GetProperty("mainDomain").GetString() == name + ".mysub.workers.dev" && d.Panel?.Host == name + ".mysub.workers.dev");
					Ok("panel keeps the UUID / Trojan password (config builder)", d.Panel?.Uuid == s.GetProperty("vlUUID").GetString() && d.Panel.TrPass == s.GetProperty("trPass").GetString() && d.Panel.Uuid != "");
					Ok("settings: fresh UUID v4 + Trojan password + secure path", Regex.IsMatch(s.GetProperty("vlUUID").GetString(), "^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$") && s.GetProperty("trPass").GetString().Length >= 16 && s.GetProperty("securePath").GetString() == d.Panel?.Path);
				}
				Ok("script header: email + @ts-nocheck + junk vars before the settings", script.StartsWith("// me@example.com\n") && script.Contains("// @ts-nocheck\n") && Regex.Matches(script.Substring(0, Math.Max(0, script.IndexOf("const EMBEDED_SETTINGS"))), "^let __v_[a-z0-9]+_\\d+ = \\d+;$", RegexOptions.Multiline).Count >= 50);
				var on = JsonDocument.Parse(Encoding.UTF8.GetString(cf.Log[3].Body)).RootElement;
				Ok("workers.dev route turned on", on.GetProperty("enabled").GetBoolean());
				var pw = cf.Log[4];
				Ok("panel password written to KV «pwd» as plain text", Encoding.UTF8.GetString(pw.Body) == d.Panel?.Password && pw.ContentType == "text/plain" && d.Panel.Password.Length == 14);
				Ok("panel URL / subscription URL", d.Panel?.Url == "https://" + name + ".mysub.workers.dev/" + Uri.EscapeDataString(d.Panel.Path) + "/panel" && d.Panel.SubUrl == "https://" + name + ".mysub.workers.dev/" + Uri.EscapeDataString(d.Panel.Path) + "/sub/raw?app=xray");
				Ok("panel record keeps username, KV and account", d.Panel?.Email == "me@example.com" && d.Panel.Kv == "kv123" && d.Panel.Account == "acc1" && d.Panel.Name == name);
			}
			{
				// fresh account: no workers.dev subdomain yet → one is created
				var cf = new FakeCf(); cf.Good(); cf.Routes["GET /accounts/acc1/workers/subdomain"] = (404, "{\"success\":false,\"errors\":[{\"code\":10007,\"message\":\"This account does not have a workers.dev subdomain\"}]}");
				cf.Routes["PUT /accounts/acc1/workers/subdomain"] = (200, FakeCf.OkJson("{\"subdomain\":\"rahnew\"}"));
				var probe = cf.Io(5); BpbPanel.NewSubdomain(probe); string name = BpbPanel.WorkerName(probe); cf.Script(name);
				var d = await BpbPanel.DeployAsync(cf.Io(5), Tok, new BpbPanel.Account { Id = "acc1" }, "me@example.com", worker, null, CancellationToken.None);
				var put = cf.Log.FirstOrDefault(q => q.Method == "PUT" && q.Url.EndsWith("/workers/subdomain"));
				Ok("no subdomain → one is created (PUT) and used", d.Panel?.Host == name + ".rahnew.workers.dev" && put != null && Regex.IsMatch(JsonDocument.Parse(Encoding.UTF8.GetString(put.Body)).RootElement.GetProperty("subdomain").GetString(), "^rah[a-z0-9]{12}$"), d.Why ?? "");
			}
			{
				var steps = new[] { ("PUT /accounts/acc1/workers/subdomain", "زیردامنهٔ workers.dev", true), ("POST /accounts/acc1/storage/kv/namespaces", "فضای KV", false), ("PUT script", "بارگذاری اسکریپت", false), ("POST sub", "روشن کردن workers.dev", false), ("PUT /accounts/acc1/storage/kv/namespaces/kv123/values/pwd", "رمز پنل", false) };
				foreach (var (route, label, noSub) in steps)
				{
					var cf = new FakeCf(); cf.Good();
					var probe = cf.Io(9); string name = BpbPanel.WorkerName(probe); cf.Script(name);
					if (noSub) cf.Routes["GET /accounts/acc1/workers/subdomain"] = (200, FakeCf.OkJson("{\"subdomain\":\"\"}"));
					string key = route == "PUT script" ? "PUT /accounts/acc1/workers/scripts/" + name : route == "POST sub" ? "POST /accounts/acc1/workers/scripts/" + name + "/subdomain" : route;
					if (noSub) cf.Routes.Remove(key); else cf.Routes[key] = (400, "{\"success\":false,\"errors\":[{\"code\":10021,\"message\":\"boom\"}]}");
					var d = await BpbPanel.DeployAsync(cf.Io(9), Tok, new BpbPanel.Account { Id = "acc1" }, "me@example.com", worker, null, CancellationToken.None);
					Ok($"failure at «{label}» → E136 naming the step, no panel", d.Panel == null && d.Why != null && d.Why.StartsWith("E136|" + label), d.Why ?? "");
				}
				var cfn = new FakeCf(); cfn.Good();
				var dn = await BpbPanel.DeployAsync(cfn.Io(), Tok, new BpbPanel.Account { Id = "acc1" }, "me@example.com", null, null, CancellationToken.None);
				Ok("missing / unpinned bundled script → E136 before any request", dn.Panel == null && dn.Why.StartsWith("E136|") && cfn.Log.Count == 0);
			}

			Console.WriteLine("── saved panel, token, configs ──");
			{
				var dir = Tmp("store");
				var p = new BpbPanel.Panel { Name = "rah-bpb-abc", Account = "acc1", Email = "me@example.com", Host = "rah-bpb-abc.s.workers.dev", Path = "Pa-th_1", Password = "Pw1aaaaaaaaaaa", Kv = "kv1", Created = "c" };
				BpbPanel.SavePanel(dir, p); var p2 = BpbPanel.LoadPanel(dir);
				Ok("panel saved and read back", p2 != null && p2.Host == p.Host && p2.Path == p.Path && p2.Password == p.Password && p2.Email == p.Email && p2.Url == p.Url && p2.SubUrl.EndsWith("/Pa-th_1/sub/raw?app=xray"));
				Ok("no panel file → none", BpbPanel.LoadPanel(Tmp("none")) == null);
				BpbPanel.SaveCf(dir, Tok, "acc1", "me@example.com"); var c = BpbPanel.LoadCf(dir);
				Ok("token + account + email saved and read back", c.Token == Tok && c.Account == "acc1" && c.Email == "me@example.com");
				BpbPanel.ForgetCf(dir); Ok("«حذف توکن» removes it", BpbPanel.LoadCf(dir).Token == null);
				Ok("files live in …\\RahVPN\\id\\bpb", BpbPanel.Dir("R").Replace('\\', '/') == "R/id/bpb");

				string l1 = "vless://11111111-2222-4333-8444-555555555555@104.16.1.1:443?encryption=none&security=tls&sni=w.example.workers.dev&type=ws&host=w.example.workers.dev&path=%2Fabc#BPB-1";
				string l2 = "trojan://pass@104.16.1.2:8443?security=tls&sni=w.example.workers.dev&type=ws&host=w.example.workers.dev&path=%2Ftr#BPB-2";
				var (a1, t1) = BpbPanel.AddConfigs(dir, l1 + "\n" + l2 + "\nnot a link\nhttp://x\n");
				Ok("paste: supported links added, junk ignored", a1 == 2 && t1 == 2);
				var (a2, t2) = BpbPanel.AddConfigs(dir, l1.Replace("#BPB-1", "#renamed"));
				Ok("same config under another name is not added twice", a2 == 0 && t2 == 2);
				string l3 = l1.Replace("104.16.1.1", "104.16.1.3");
				var (a3, t3) = BpbPanel.AddConfigs(dir, Convert.ToBase64String(Encoding.UTF8.GetBytes(l3 + "\n" + l2)));
				Ok("base64 subscription body accepted", a3 == 1 && t3 == 3);
				var all = BpbPanel.LoadConfigs(dir);
				Ok("saved list keeps order (first added first)", all.Count == 3 && all[0].Host == "104.16.1.1" && all[1].Proto == "trojan" && all[2].Host == "104.16.1.3");
				Ok("added text", BpbPanel.AddedText(2, 5) == "2 کانفیگ تازه اضافه شد (مجموع 5)" && BpbPanel.AddedText(0, 5).Contains("پیدا نشد"));

				var io = new BpbPanel.Io();
				var reqs = new List<string>();
				io.Send = (q, ct) => { reqs.Add(q.Url); return Task.FromResult(q.Url.Contains("good") ? new BpbPanel.Resp { Status = 200, Body = Convert.ToBase64String(Encoding.UTF8.GetBytes(l1.Replace("104.16.1.1", "104.16.1.9"))) } : q.Url.Contains("empty") ? new BpbPanel.Resp { Status = 200, Body = "hello" } : new BpbPanel.Resp { Status = 404, Body = l3.Replace("104.16.1.3", "104.16.9.9") }); };
				var f1 = await BpbPanel.FetchSubAsync(io, dir, "https://p.example/good/sub/raw?app=xray", CancellationToken.None);
				Ok("«دریافت از پنل» adds the subscription's links", f1.Why == null && f1.Added == 1 && f1.Total == 4 && reqs.Last().Contains("good"));
				var f2 = await BpbPanel.FetchSubAsync(io, dir, "https://p.example/missing", CancellationToken.None);
				Ok("subscription HTTP error → E137", f2.Why != null && f2.Why.StartsWith("E137|") && f2.Added == 0 && f2.Total == 4);
				var f3 = await BpbPanel.FetchSubAsync(io, dir, "https://p.example/empty", CancellationToken.None);
				Ok("subscription without links → E137", f3.Why != null && f3.Why.StartsWith("E137|"));
				int before = reqs.Count;
				var f4 = await BpbPanel.FetchSubAsync(io, dir, "http://p.example/good", CancellationToken.None);
				Ok("non-https subscription refused without a request", f4.Why != null && f4.Why.StartsWith("E137|") && reqs.Count == before);
				BpbPanel.ClearConfigs(dir); Ok("«پاک کردن» empties the list", BpbPanel.LoadConfigs(dir).Count == 0);
				// a real BPB-Worker-Panel v5.1.1 «sub/raw?app=xray» answer (the pinned worker.js run under node with a fake KV): 4 VLESS + 4 Trojan over ws/tls
				var real = new[] {
					"vless://56033ae7-df94-4dec-b689-f35b4732e33f@rah-bpb-bq6gg48m.mysub.workers.dev:443?encryption=none&host=rah-bpb-bq6gg48m.mysub.workers.dev&type=ws&security=tls&path=%2Fvl%2Fw2hUo22EeFXGKMzQxrEO62C%3Fed%3D2560&sni=rah-bpb-bq6GG48M.mysub.wORkERs.dev&fp=chrome&alpn=http%2F1.1#%F0%9F%92%A6%201.%20VLESS%20-%20Domain%20:%20443",
					"vless://56033ae7-df94-4dec-b689-f35b4732e33f@172.67.221.13:443?encryption=none&host=rah-bpb-bq6gg48m.mysub.workers.dev&type=ws&security=tls&path=%2Fvl%2FGYVdqQjIfPeH2DZzko7jqTS33jBWqZ%3Fed%3D2560&sni=rAh-bPB-BQ6gG48m.mysUb.WoRKeRS.dEv&fp=chrome&alpn=http%2F1.1#%F0%9F%92%A6%202.%20VLESS%20-%20IPv4%20:%20443",
					"vless://56033ae7-df94-4dec-b689-f35b4732e33f@104.21.62.67:443?encryption=none&host=rah-bpb-bq6gg48m.mysub.workers.dev&type=ws&security=tls&path=%2Fvl%2FPcQIu5fxauGytFln4a%3Fed%3D2560&sni=rAh-Bpb-Bq6Gg48M.mysuB.WorkERs.Dev&fp=chrome&alpn=http%2F1.1#%F0%9F%92%A6%203.%20VLESS%20-%20IPv4%20:%20443",
					"vless://56033ae7-df94-4dec-b689-f35b4732e33f@www.speedtest.net:443?encryption=none&host=rah-bpb-bq6gg48m.mysub.workers.dev&type=ws&security=tls&path=%2Fvl%2FGQJ60nBzk4SQB9wtm%3Fed%3D2560&sni=RAH-bPB-BQ6gG48M.mysuB.worKERs.DEV&fp=chrome&alpn=http%2F1.1#%F0%9F%92%A6%204.%20VLESS%20-%20Clean%20IP%20:%20443",
					"trojan://m0jFuQxyyt1d-OrJq5YbdGD@rah-bpb-bq6gg48m.mysub.workers.dev:443?host=rah-bpb-bq6gg48m.mysub.workers.dev&type=ws&security=tls&path=%2Ftr%2FDPLy2X12VzJwzBGr1%3Fed%3D2560&sni=rah-bpb-bq6GG48M.mysub.wORkERs.dev&fp=chrome&alpn=http%2F1.1#%F0%9F%92%A6%201.%20Trojan%20-%20Domain%20:%20443",
					"trojan://m0jFuQxyyt1d-OrJq5YbdGD@172.67.221.13:443?host=rah-bpb-bq6gg48m.mysub.workers.dev&type=ws&security=tls&path=%2Ftr%2Fz3Le5kVwzV5bWSPzE%3Fed%3D2560&sni=rAh-bPB-BQ6gG48m.mysUb.WoRKeRS.dEv&fp=chrome&alpn=http%2F1.1#%F0%9F%92%A6%202.%20Trojan%20-%20IPv4%20:%20443",
					"trojan://m0jFuQxyyt1d-OrJq5YbdGD@104.21.62.67:443?host=rah-bpb-bq6gg48m.mysub.workers.dev&type=ws&security=tls&path=%2Ftr%2F9puvPFSfNhYqGg5Dqa52PA3fHJ%3Fed%3D2560&sni=rAh-Bpb-Bq6Gg48M.mysuB.WorkERs.Dev&fp=chrome&alpn=http%2F1.1#%F0%9F%92%A6%203.%20Trojan%20-%20IPv4%20:%20443",
					"trojan://m0jFuQxyyt1d-OrJq5YbdGD@www.speedtest.net:443?host=rah-bpb-bq6gg48m.mysub.workers.dev&type=ws&security=tls&path=%2Ftr%2FuR2hlHqZ5hITDv8hYGPqJqdkuhf%3Fed%3D2560&sni=RAH-bPB-BQ6gG48M.mysuB.worKERs.DEV&fp=chrome&alpn=http%2F1.1#%F0%9F%92%A6%204.%20Trojan%20-%20Clean%20IP%20:%20443" };
				var (r1, rt1) = BpbPanel.AddConfigs(dir, Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\n", real))));
				Ok("real BPB subscription: all 8 configs parsed (ws + tls, random-case sni)", r1 == 8 && rt1 == 8 && BpbPanel.LoadConfigs(dir).All(l => l.TlsSni != null && l.Port == 443), $"{r1}/{rt1}");
				// the panel gives every config a fresh ws path on each fetch → a re-fetch must update, not duplicate
				var again = real.Select(l => System.Text.RegularExpressions.Regex.Replace(l, "path=%2F(vl|tr)%2F[A-Za-z0-9]+", m => m.Value + "X")).Select(l => l.Replace("sni=rAh", "sni=RAH")).ToArray();
				var (r2, rt2) = BpbPanel.AddConfigs(dir, string.Join("\n", again));
				Ok("re-fetch of the same panel updates its configs (no copies)", r2 == 0 && rt2 == 8 && BpbPanel.LoadConfigs(dir).All(l => l.Raw.Contains("X%3Fed")), $"{r2}/{rt2}");
				var (r3, rt3) = BpbPanel.AddConfigs(dir, real[1].Replace("172.67.221.13", "172.67.221.14"));
				Ok("another server is still added", r3 == 1 && rt3 == 9);
				var (r4, rt4) = BpbPanel.AddConfigs(dir, real[0].Replace("#%F0", "#renamed%F0"));
				Ok("the same server under another name is not added", r4 == 0 && rt4 == 9);
				BpbPanel.ClearConfigs(dir);
			}

			Console.WriteLine("── «کانفیگ‌های BPB» pick runs on the given links only ──");
			{
				var dir = Tmp("scan"); int gets = 0, hs = 0;
				var sio = new FreeConfigScan.Io
				{
					Dir = dir,
					Get = (u, ms, ct) => { Interlocked.Increment(ref gets); return Task.FromResult<string>(null); },
					Handshake = (h, p, sni, ms, ct) => { Interlocked.Increment(ref hs); return Task.FromResult(-1); },
					StartXray = (c, l) => null, Probe = (p, ms, ct) => Task.FromResult((-1, (string)null)), Download = (p, ms, ct) => Task.FromResult((0L, 0)),
				};
				var given = FreeConfig.ParseAll("vless://11111111-2222-4333-8444-555555555555@104.16.1.1:443?encryption=none&security=tls&sni=a.workers.dev&type=ws&host=a.workers.dev&path=%2Fx#1\ntrojan://p@104.16.1.2:443?security=tls&sni=a.workers.dev&type=ws&host=a.workers.dev#2");
				var o = await FreeConfigScan.RunAsync(sio, "", FreeConfig.For(10, 0, false), CancellationToken.None, given);
				Ok("no list download for given links", gets == 0, $"gets={gets}");
				Ok("every given link tested (stage 1)", o.Parsed == 2 && hs == 2, $"parsed={o.Parsed} hs={hs}");
				Ok("log line names the BPB configs", o.Lines.Count > 0 && o.Lines[0].StartsWith("کانفیگ‌های BPB: 2"));
				Ok("none reached → no pick", o.Ranked.Count == 0 && o.Why != null);
			}

			Console.WriteLine("── app wiring (text) ──");
			string eng = Src(root, "src/app/Rah/Engines.cs"), mf = Src(root, "src/app/Rah/MainForm.cs"), pp = Src(root, "src/app/Rah/ProPanels.cs"), ui = Src(root, "src/app/Rah/UiText.cs"), err = Src(root, "src/app/Rah/Errors.cs"), yml = Src(root, ".github/workflows/rahvpn.yml");
			Ok("engine: Mode.Bpb = one xray candidate on its own port, never in Auto", eng.Contains("if (m == Mode.Bpb)\n\t\t{\n\t\t\tif (File.Exists(Paths.Engine(\"xray.exe\"))) l.Add(new Candidate(true, \"bpb\", BpbPanel.EnginePort) { BpbConfigs = true });\n\t\t\treturn l;\n\t\t}") && !eng.Contains("Mode.Auto, Mode.Bpb") && !eng.Contains("auto, Mode.Bpb"));
			Ok("engine: RunAsync → RunBpbAsync before the free path", eng.Contains("\t\tif (BpbConfigs) return await RunBpbAsync(ct);\n\t\tif (Free) return await RunFreeAsync(ct);"));
			Ok("engine: no saved configs → E138", eng.Contains("if (links.Count == 0) { Why = Err.Note(BpbPanel.NoConfigs,"));
			Ok("engine: pick over the saved links only (no country)", eng.Contains("var links = BpbPanel.LoadConfigs(dir);") && eng.Contains("var o = await FreeConfigScan.RunAsync(io, \"\", budget, ct, links, BpbPanel.ProbeTries);") && eng.Contains("var dir = BpbPanel.Dir(Paths.Root);"));
			Ok("engine: nothing worked → E139", eng.Contains("Why = Err.Note(BpbPanel.NoneWorked, BpbPanel.ScanWhy(o.Why)"));
			Ok("engine: best + backups on the BPB port, own config file", eng.Contains("var cfg = Path.Combine(dir, Name == \"bpb\" ? \"xray-bpb.json\" : $\"xray-{Name}.json\");") && eng.Contains("File.WriteAllText(cfg, FreeConfig.EngineConfig(use, Port, freeDialVia), new UTF8Encoding(false));") && eng.Contains("use = o.Ranked;"));
			Ok("engine: non-Iranian exit re-checked through the engine", eng.Contains("if (!FreeConfig.ExitOk(\"\", t.Loc))"));
			Ok("engine: xray.exe required for the mode", eng.Contains("if (mode == Mode.Bpb && !File.Exists(Paths.Engine(\"xray.exe\"))) throw new RahException(Err.EngineMissing, \"xray.exe\");"));
			Ok("engine: title «کانفیگ‌های BPB», never «مستقیم»", eng.Contains("internal string BaseTitle => BpbConfigs ? BpbPanel.ModeTitle : Free ? \"کانفیگ رایگان\""));
			Ok("ui: switch in the settings menu, default unchecked", mf.Contains("proItem = new ToolStripMenuItem(BpbPanel.ProTitle) { CheckOnClick = true, Checked = false,") && mf.Contains("kindMenu, proItem, new ToolStripSeparator()") && mf.Contains("proItem.Click += (s, e) => SetPro(proItem.Checked, true);"));
			Ok("ui: switch read before the saved mode", mf.Contains("SetPro(BpbPanel.LoadPro(Paths.Root), false);\n\t\tLoadSettings();"));
			Ok("ui: off hides chip + tabs and leaves the BPB mode / «پنل‌ها»", mf.Contains("bpbChip.Visible = on; tabMain.Visible = tabPanels.Visible = on;") && mf.Contains("if (!on && mode.SelectedIndex == (int)Mode.Bpb) mode.SelectedIndex = 0;") && mf.Contains("if (!on) ShowSection(0);"));
			Ok("ui: switch saved only on a user click", mf.Contains("if (save) BpbPanel.SavePro(Paths.Root, on);"));
			Ok("ui: BPB chip hidden by default, third row", mf.Contains("bpbChip = new Chip { Text = BpbPanel.ModeTitle, Index = (int)Mode.Bpb, Bounds = new Rectangle(18, 610, W - 36, 34), Font = Theme.F(9.5f, FontStyle.Bold), Visible = false"));
			Ok("ui: 0.12.0 chip rows unchanged when off", mf.Contains("var r = k < 5 ? new Rectangle(18 + k * (c5 + 8), 530, c5, 34) : new Rectangle(18 + (k - 5) * (c4 + 8), 570, c4, 34);") && mf.Contains("design[pro ? chips[chips.Length - 1] : chips[chips.Length - 2]].Bottom"));
			Ok("ui: mode list item (Mode.Bpb = 9) + saved BPB mode only with the switch", mf.Contains("mode.Items.Add(BpbPanel.ModeName);") && mf.Contains("mode.SelectedIndex = (int)BpbPanel.Effective(int.Parse(s[0]), pro, mode.Items.Count);"));
			Ok("ui: tabs switch between the main body and «پنل‌ها»", mf.Contains("tabMain.Click += (s, e) => ShowSection(0); tabPanels.Click += (s, e) => ShowSection(1);") && mf.Contains("panels.Visible = section == 1;") && mf.Contains("body.Visible = section == 0;") && mf.Contains("section = pro ? k : 0;"));
			Ok("ui: «پنل‌ها» takes the body's place on resize", mf.Contains("if (panels != null) panels.Bounds = body.Bounds;"));
			Ok("ui: mode note for BPB (count, never «مستقیم»)", mf.Contains("if (bp) { int nb = BpbPanel.LoadConfigs(BpbPanel.Dir(Paths.Root)).Count; outlineNote.Text = BpbPanel.ModeNote") && BpbPanel.ModeNote.Contains("مستقیم نیست"));
			Ok("ui: diag report names the mode from the list (index 9 safe)", mf.Contains("sb.AppendLine($\"حالت: {mode.Items[Math.Max(0, mode.SelectedIndex)]} •") && !mf.Contains("ModeNames[Math.Max(0, mode.SelectedIndex)]"));
			Ok("ui: connecting text", ui.Contains("Mode.Bpb => \"کانفیگ‌های BPB: آزمون کانفیگ‌های پنل شما…\""));
			Ok("panels: token → verify → save", pp.Contains("var v = await BpbPanel.VerifyAsync(BpbPanel.RealIo(), token.Text, email.Text, CancellationToken.None);") && pp.Contains("BpbPanel.SaveCf(Dir, token.Text.Trim(), v.Accounts[0].Id, v.Email);"));
			Ok("panels: «ساخت پنل BPB» only after the account is accepted", pp.Contains("deployBtn.Visible = deployState.Visible = accepted;") && pp.Contains("bool accepted = cf.Token != null || verified?.Ok == true;"));
			Ok("panels: deploy with the pinned bundled script, panel saved and shown", pp.Contains("BpbPanel.DeployAsync(BpbPanel.RealIo(), cf.Token, acc, cf.Email, BpbPanel.BundledWorker(),") && pp.Contains("BpbPanel.SavePanel(Dir, d.Panel);") && pp.Contains("urlBox.Text = p.Url; userBox.Text = p.Email; passBox.Text = p.Password; subBox.Text = p.SubUrl;"));
			Ok("panels: add configs any time (subscription or paste)", pp.Contains("BpbPanel.FetchSubAsync(BpbPanel.RealIo(), Dir, url, CancellationToken.None)") && pp.Contains("var (added, total) = BpbPanel.AddConfigs(Dir, text ?? \"\");"));
			Ok("panels: the token stays in the user's account script (said in the UI)", pp.Contains("BpbPanel.TokenNote") && BpbPanel.TokenNote.Contains("توکن کلادفلر داخل اسکریپت پنل"));
			Ok("errors E134–E139 with Persian text", new[] { "CfTokenBad", "CfAccountBad", "BpbDeployFailed", "BpbSubFailed", "BpbNoConfigs", "BpbNoneWorked" }.All(k => err.Contains("[" + k + "] = \"")) && BpbPanel.TokenBad == "E134" && BpbPanel.AccountBad == "E135" && BpbPanel.DeployFailed == "E136" && BpbPanel.SubFailed == "E137" && BpbPanel.NoConfigs == "E138" && BpbPanel.NoneWorked == "E139");
			Ok("CI: licence + NOTICE shipped and checked in the package", yml.Contains("Copy-Item licenses/BPB-Worker-Panel-LICENSE.txt engines/BPB-Worker-Panel.LICENSE-GPL-3.0.txt -Force") && yml.Contains("'BPB-Worker-Panel.LICENSE-GPL-3.0.txt','BPB-Worker-Panel.NOTICE.md'"));
			Ok("CI: unit-pro job gates the universal zip", yml.Contains("unit-pro:") && yml.Contains("./tools/promutants.ps1") && Regex.IsMatch(yml, "windows-universal:[^\\n]*\\n[^\\n]*\\n\\s*needs: \\[[^\\]]*unit-pro"));
			Ok("CI: 0.12.2 test build names", yml.Contains("RahVPN-0.12.2-test-Windows-x64.zip") && yml.Contains("-like '0.12.2*'") && !yml.Contains("RahVPN-0.12.0-test"));

			await Pro2(root);
			await Pro3(root);
			await Pro4(root);
			await Pro5(root); // 0.12.2-ui round
			Console.WriteLine(fail == 0 ? "ALL PRO CHECKS OK" : $"{fail} PRO CHECK(S) FAILED");
			return fail == 0 ? 0 : 1;
		}
	}
}
