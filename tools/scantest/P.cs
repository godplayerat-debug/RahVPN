// 0.11.5-test: آزمون اسکن عمیق نشانی‌ها (ScanPlan + WgHandshake + EndpointScan) برای خودکار و هر روش دستی.
// REPRO: قبلاً هر روش اولین جواب‌دهنده را (بدون مقایسه) یا یک نشانی ثابت (NAT64) می‌گرفت؛ این آزمون با آن منطق شکست می‌خورد
// (جهش‌ها در tools/scanmutants.ps1). آزمون زنده با کلید واقعی WARP فقط با RAH_WG_TOML=<مسیر aether.toml>.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rah {
	/// <summary>جایگزین Paths برنامه (Engines.cs) برای آزمون.</summary>
	internal static class Paths { internal static readonly string Root = Path.Combine(Path.GetTempPath(), "rah-scantest-" + Guid.NewGuid().ToString("N")); }

static class P {
	static int fail;
	static void Ok(string name, bool cond, string detail = "")
	{
		Console.WriteLine($"{(cond ? "OK  " : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
		if (!cond) fail++;
	}
	static byte[] H(string hex) => Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
	static string X(byte[] b) => string.Concat(b.Select(x => x.ToString("x2")));
	static ScanPlan.Ep E(string s) => ScanPlan.Ep.Parse(s);
	static KeyValuePair<ScanPlan.Ep, int> KV(string ep, int ms) => new KeyValuePair<ScanPlan.Ep, int>(E(ep), ms);

	/// <summary>پاسخ‌دهندهٔ WireGuard ساختگی روی loopback: به هر آغاز ۱۴۸ بایتی بعد از delayMs یک پیام نوع ۲ با همان شاخص می‌دهد.</summary>
	static int FakeWg(int delayMs, bool silent, CancellationToken ct, bool dpi = false)
	{
		var u = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
		ct.Register(() => { try { u.Close(); } catch { } });
		var junkFrom = new HashSet<string>();
		_ = Task.Run(async () =>
		{
			while (!ct.IsCancellationRequested)
			{
				UdpReceiveResult r; try { r = await u.ReceiveAsync(); } catch { return; }
				bool init = r.Buffer.Length == WgHandshake.InitLen && r.Buffer[0] == 1;
				// dpi: مثل فیلتر ایران — آغاز WireGuard فقط اگر پیش از آن از همان سوکت بستهٔ آشغال آمده بود (aethernoize) رد می‌شود
				if (!init) { junkFrom.Add(r.RemoteEndPoint.ToString()); continue; }
				if (dpi && !junkFrom.Contains(r.RemoteEndPoint.ToString())) continue;
				if (silent) continue;
				var resp = new byte[WgHandshake.ResponseLen]; resp[0] = 2; Array.Copy(r.Buffer, 4, resp, 8, 4); Array.Copy(new byte[] { 9, 9, 9 }, 0, resp, 1, 3);
				var to = r.RemoteEndPoint; _ = Task.Run(async () => { await Task.Delay(delayMs); try { await u.SendAsync(resp, resp.Length, to); } catch { } });
			}
		});
		return ((IPEndPoint)u.Client.LocalEndPoint).Port;
	}

	static int Main()
	{
		// ── رمزنگاری: بردارهای آزمون استاندارد ──
		Ok("X25519 RFC 7748 5.2", X(WgHandshake.X25519(H("a546e36bf0527c9d3b16154b82465edd62144c0ac1fc5a18506a2244ba449ac4"), H("e6db6867583030db3594c1a424b15f7c726624ec26b3353b10a903a6d0ab1c4c")))
			== "c3da55379de9c6908e94ea4df28d084f32eccf03491c71f754b4075577a28552");
		Ok("X25519 RFC 7748 6.1 public key", X(WgHandshake.PublicKey(H("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a"))) == "8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a");
		Ok("BLAKE2s-256(abc)", X(WgHandshake.Blake2s(Encoding.ASCII.GetBytes("abc"))) == "508c5e8c327c14e2e1a72ba34eeb452f37458b209ed63a294d999b4c86675982");
		Ok("BLAKE2s keyed KAT (empty)", X(WgHandshake.Blake2s(new byte[0], 32, Enumerable.Range(0, 32).Select(i => (byte)i).ToArray())) == "48a8997da407876b3d79c0d92325ad3b89cbb754d86ab71aee047ad345fd2c49");
		var big = Enumerable.Range(0, 200).Select(i => (byte)i).ToArray();
		Ok("BLAKE2s multi-block = split hash differs from single", WgHandshake.Blake2s(big).Length == 32 && X(WgHandshake.Blake2s(big)) != X(WgHandshake.Blake2s(big.Take(64).ToArray())));
		Ok("Poly1305 RFC 8439 2.5.2", X(WgHandshake.Poly1305(H("85d6be7857556d337f4452fe42d506a80103808afb0db2fd4abff6af4149f51b"), Encoding.ASCII.GetBytes("Cryptographic Forum Research Group"))) == "a8061dc1305136c6c22b8baf0c0127a9");
		var aead = WgHandshake.SealNonce(H("808182838485868788898a8b8c8d8e8f909192939495969798999a9b9c9d9e9f"), H("070000004041424344454647"),
			Encoding.ASCII.GetBytes("Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it."), H("50515253c0c1c2c3c4c5c6c7"));
		Ok("ChaCha20-Poly1305 RFC 8439 2.8.2", X(aead).StartsWith("d31a8d34648e60db7b86afbc53ef7ec2") && X(aead).EndsWith("1ae10b594f09e26a7e902ecbd0600691"), X(aead).Substring(X(aead).Length - 32));
		var tai = WgHandshake.Tai64n(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc));
		Ok("TAI64N base = boringtun 2^62+37 (aether)", X(tai.Take(8).ToArray()) == "4000000000000025", X(tai));
		var st1 = WgHandshake.NextStamp(); var st2 = WgHandshake.NextStamp();
		Ok("handshake timestamps strictly increase", st2 > st1);

		// ── پیام آغاز: پاسخ‌دهنده (با کلید سرور) باید آن را باز کند؛ mac1 و client_id درست ──
		{
			var sPriv = H("c8a5ffd84bb8db6d3a7a3b2a1f0e9d8c7b6a5948372615049382716051423340"); var rPriv = H("1122334455667788990011223344556677889900112233445566778899001122");
			var rPub = WgHandshake.PublicKey(rPriv); var sPub = WgHandshake.PublicKey(sPriv);
			var cid = new byte[] { 0xAB, 0xCD, 0xEF };
			var msg = WgHandshake.BuildInit(sPriv, rPub, cid, 0x01020304, DateTime.UtcNow);
			Ok("init is 148 bytes, type 1, sender index", msg.Length == 148 && msg[0] == 1 && BitConverter.ToUInt32(msg, 4) == 0x01020304);
			Ok("client_id in reserved bytes (Cloudflare)", msg[1] == 0xAB && msg[2] == 0xCD && msg[3] == 0xEF);
			// پاسخ‌دهنده
			var c = WgHandshake.Hash(WgHandshake.Construction); var h = WgHandshake.Hash(c, WgHandshake.Identifier); h = WgHandshake.Hash(h, rPub);
			var ePub = msg.Skip(8).Take(32).ToArray();
			c = WgHandshake.Hmac(WgHandshake.Hmac(c, ePub), new byte[] { 1 }); h = WgHandshake.Hash(h, ePub);
			var (c1, k1) = WgHandshake.Kdf2(c, WgHandshake.X25519(rPriv, ePub));
			var encS = msg.Skip(40).Take(48).ToArray();
			var nonce0 = new byte[12];
			var decS = WgHandshake.ChaCha20(k1, 1, nonce0, encS.Take(32).ToArray());
			Ok("responder decrypts initiator static key", X(decS) == X(sPub));
			Ok("static tag verifies", X(WgHandshake.SealNonce(k1, nonce0, decS, h)) == X(encS));
			h = WgHandshake.Hash(h, encS);
			var (c2, k2) = WgHandshake.Kdf2(c1, WgHandshake.X25519(rPriv, sPub));
			var ts = WgHandshake.ChaCha20(k2, 1, nonce0, msg.Skip(88).Take(12).ToArray());
			Ok("responder decrypts TAI64N timestamp", ts[0] == 0x40 && X(WgHandshake.SealNonce(k2, nonce0, ts, h)) == X(msg.Skip(88).Take(28).ToArray()));
			var zeroed = (byte[])msg.Clone(); zeroed[1] = zeroed[2] = zeroed[3] = 0;
			var mac1 = WgHandshake.Blake2s(zeroed.Take(116).ToArray(), 16, WgHandshake.Hash(WgHandshake.LabelMac1, rPub));
			Ok("mac1 over message with zero reserved bytes (aether injects client_id after)", X(mac1) == X(msg.Skip(116).Take(16).ToArray()));
			Ok("mac2 zero (no cookie)", msg.Skip(132).All(b => b == 0));
			var resp = new byte[92]; resp[0] = 2; BitConverter.GetBytes(0x01020304u).CopyTo(resp, 8);
			Ok("response matches own index only", WgHandshake.IsResponse(resp, 92, 0x01020304) && !WgHandshake.IsResponse(resp, 92, 7) && !WgHandshake.IsResponse(resp, 60, 0x01020304));
			var tomlText = "device_id = \"x\"\nwg_private_key = \"" + Convert.ToBase64String(sPriv) + "\"\nwg_peer_public_key = \"" + Convert.ToBase64String(rPub) + "\"\nclient_id = \"q83v\"\n";
			var k = WgHandshake.Keys.FromToml(tomlText);
			Ok("keys from aether.toml", k != null && X(k.Priv) == X(sPriv) && X(k.ClientId) == "abcdef");
			Ok("zero key rejected", WgHandshake.Keys.FromToml("wg_private_key = \"" + Convert.ToBase64String(new byte[32]) + "\"\nwg_peer_public_key = \"" + Convert.ToBase64String(rPub) + "\"") == null);
		}

		// ── جدول سطح‌ها (۱۰/۲۰/۳۰/بدون محدودیت): ۳۰ ثانیه حداقل ده برابر قبل (قبلاً اولین جواب = ۱ نامزد؛ ۵۰ نشانی، ۱۰ آزمون) ──
		{
			var l30 = ScanLevel.For(30); var l10 = ScanLevel.For(10); var l20 = ScanLevel.For(20); var lu = ScanLevel.For(0);
			Ok("30 s: 50 WireGuard / 50 MASQUE endpoints, top 10 delay-tested", l30.WgPool >= 50 && l30.WgTop >= 10 && l30.MasquePool >= 50 && l30.MasqueTop >= 10 && l30.WgSamples >= 3);
			Ok("NAT64: many endpoints per gateway (was 1 fixed)", l30.Nat64WgPerPrefix * 3 >= 50 && l30.Nat64WgTop >= 2 && l30.Nat64MasquePerPrefix >= 6);
			Ok("levels scale 10 < 20 < 30 < unlimited", l10.WgPool < l20.WgPool && l20.WgPool < l30.WgPool && l30.WgPool < lu.WgPool && l10.ScanMs < l20.ScanMs && l20.ScanMs < l30.ScanMs && l30.ScanMs < lu.ScanMs
				&& l10.GoogleSamples < l20.GoogleSamples && l20.GoogleSamples < l30.GoogleSamples && l30.GoogleSamples < lu.GoogleSamples);
			Ok("Hybrid Google edge scan 10x the old 48 samples at 30 s", l30.GoogleSamples >= 480 && l30.GoogleConc > 16);
			Ok("scan stage fits in 15% of capped budgets", ScanLevel.Table.Where(x => x.TotalSec > 0).All(x => x.ScanMs <= x.TotalSec * 150));
			Ok("strategy search fits the capped budget", ScanLevel.Table.Where(x => x.TotalSec > 0).All(x => x.FindSec < x.TotalSec && x.WarmSec < x.TotalSec && x.PeerFallbackSec < x.TotalSec / 2));
			Ok("unknown setting → 30 s default", ScanLevel.For(7).TotalSec == 30 && ScanLevel.For(ScanLevel.Default).TotalSec == 30);
			Ok("Psiphon more parallel tries than its default 10", ScanLevel.Table.All(x => x.PsiphonWorkers > 10));
		}

		// ── صف نشانی‌ها ──
		{
			var rnd = new Random(1);
			var cached = new[] { E("188.114.98.77:7559"), E("162.159.195.9:2408") };
			var wg = ScanPlan.WgPoolV4(50, cached, rnd);
			Ok("WireGuard pool = 50 distinct, cache first", wg.Count == 50 && wg.Distinct().Count() == 50 && wg[0].Equals(cached[0]) && wg[1].Equals(cached[1]));
			Ok("pool covers all 7 Cloudflare WireGuard ranges", ScanPlan.WgPrefixesV4.All(pr => wg.Any(e => e.Ip.ToString().StartsWith(pr.Substring(0, pr.LastIndexOf('.') + 1)))));
			Ok("pool uses many ports, starting 2408", wg.Select(e => e.Port).Distinct().Count() >= 20 && wg.Skip(2).First().Port == 2408);
			var n64 = ScanPlan.Nat64WgPool("2a01:4f9:c010:3f02:64::", 17, null, new Random(2));
			Ok("NAT64 pool: old fixed endpoint first, 17 per gateway, all inside the prefix", n64.Count == 17 && n64[0].Equals(E("[2a01:4f9:c010:3f02:64::a29f:c001]:2408"))
				&& n64.All(e => e.Ip.GetAddressBytes().Take(12).SequenceEqual(IPAddress.Parse("2a01:4f9:c010:3f02:64::").GetAddressBytes().Take(12))), n64[0].ToString());
			Ok("embed IPv4 in /96", ScanPlan.Embed("2a00:1098:2b::", IPAddress.Parse("188.114.97.1")).ToString() == "2a00:1098:2b::bc72:6101");
			var mq = ScanPlan.MasquePoolV4(50, null, new Random(3));
			// 0.11.6 REPRO (آزمون میدانی 0.11.5): IPهای تصادفی بازه TLS جواب می‌دهند ولی CONNECT-IP «status 400»؛ فقط دروازه‌های MASQUE
			Ok("REPRO 0.11.6: MASQUE pool = real MASQUE gateways only (random range IPs answered TLS but connect-ip 400)", mq.Count == 2 && mq.All(e => e.Port == 443 && ScanPlan.IsMasqueGateway(e.Ip)) && mq[0].ToString() == "162.159.198.1:443", string.Join(",", mq));
			var mqc = ScanPlan.MasquePoolV4(50, new[] { E("162.159.198.37:443"), E("162.159.198.2:443") }, new Random(3));
			Ok("REPRO 0.11.6: a cached non-gateway (connect-ip 400) is dropped; a cached gateway stays first", mqc.Count == 2 && mqc[0].ToString() == "162.159.198.2:443" && !mqc.Any(e => e.ToString() == "162.159.198.37:443"));
			var mqn = ScanPlan.Nat64MasquePool("2a01:4f8:c2c:123f:64::", 6, new[] { E("[2a01:4f8:c2c:123f:64::a29f:c625]:443") }, new Random(3));
			Ok("NAT64 MASQUE pool: gateways inside the prefix only", mqn.All(e => ScanPlan.IsMasqueGateway(e.Ip)) && mqn.Count == 2, string.Join(",", mqn));
		}

		// ── انتخاب: REPRO اولین جواب‌دهنده ≠ سریع‌ترین ──
		{
			// به ترتیب رسیدن: اولی کند (aether turbo همین را برمی‌داشت)
			var s1 = new List<KeyValuePair<ScanPlan.Ep, int>> { KV("162.159.192.1:2408", 600), KV("188.114.97.3:500", 90), KV("188.114.97.3:4500", 85), KV("162.159.195.7:854", -1), KV("188.114.99.20:2408", 120) };
			var top = ScanPlan.Top(s1, 10);
			Ok("stage 1 keeps answering, fastest first, one per IP", top.Count == 3 && top[0].ToString() == "188.114.97.3:4500" && top[1].ToString() == "188.114.99.20:2408", string.Join(",", top));
			Ok("stage 1 cut to top k", ScanPlan.Top(s1, 2).Count == 2);
			var s2 = new Dictionary<ScanPlan.Ep, List<int>> {
				[E("188.114.97.3:4500")] = new List<int> { 85, 400, 390 },   // یک بار سریع، بعد کند
				[E("188.114.99.20:2408")] = new List<int> { 120, 110, 115 },
				[E("162.159.192.1:2408")] = new List<int> { 60, -1, -1 } };  // ناپایدار
			var rk = ScanPlan.Rank(s2);
			Ok("REPRO stage 2: median of repeated handshakes picks the steady one, not the first-lucky", rk.Count == 2 && rk[0].Key.ToString() == "188.114.99.20:2408" && rk[0].Value == 115, string.Join(",", rk.Select(x => x.Key + "=" + x.Value)));
			Ok("unstable (<2/3 answers) dropped", rk.All(x => x.Key.ToString() != "162.159.192.1:2408"));
		}

		// ── حافظه ──
		{
			long now = 1_800_000_000;
			var rows = ScanPlan.ParseCache(new[] { "wg4|188.114.97.3:4500|90|" + (now - 100), "wg4|162.159.192.9:2408|50|" + (now - 9 * 86400), "masque4|162.159.198.2:443|70|" + now, "bad line" });
			Ok("cache parse", rows.Count == 3);
			Ok("cache ignores entries older than 7 days", ScanPlan.Cached(rows, "wg4", now).Select(e => e.ToString()).SequenceEqual(new[] { "188.114.97.3:4500" }));
			var merged = ScanPlan.Merge(rows, "wg4", new[] { KV("188.114.96.5:1701", 70), KV("188.114.97.3:4500", 95) }, now);
			Ok("merge replaces the key with fresh results, keeps others, drops stale", merged.Count(r => r.Key == "wg4") == 2 && merged.Any(r => r.Key == "masque4") && !merged.Any(r => r.Ms == 50));
			Ok("cache roundtrip", ScanPlan.ParseCache(ScanPlan.FormatCache(merged)).Count == merged.Count);
			var ipv6 = ScanPlan.ParseCache(ScanPlan.FormatCache(new[] { new ScanPlan.CacheRow { Key = "wg-nat64-fi", Ep = E("[2a01:4f9:c010:3f02:64::bc72:6101]:2408"), Ms = 80, At = now } }));
			Ok("IPv6 endpoint roundtrip", ipv6.Count == 1 && ipv6[0].Ep.Port == 2408);
			// 0.11.9 (E301 میدانی ۲۰۲۶-۱۲-۱۹): نشانی‌ای که مسیرش قطع شد (DropDiag Route) از کلید خودش برداشته می‌شود؛ بقیه می‌مانند
			var dead = E("[2a01:4f9:c010:3f02:64::bc72:6101]:2408");
			var cut = ScanPlan.Forget(ipv6.Concat(new[] { new ScanPlan.CacheRow { Key = "wg-nat64-de", Ep = dead, Ms = 60, At = now } }).Concat(merged), "wg-nat64-fi", dead);
			Ok("REPRO route cut: dead endpoint dropped from its own key only (next scan does not put it first again)", !cut.Any(r => r.Key == "wg-nat64-fi") && cut.Any(r => r.Key == "wg-nat64-de" && r.Ep.Equals(dead)) && cut.Count == merged.Count + 1
				&& ScanPlan.Cached(cut, "wg-nat64-fi", now).Count == 0, string.Join(" ", ScanPlan.FormatCache(cut)));
			Ok("scan-cache key of a NAT64 WireGuard method is its own name", ScanPlan.KeyOf("wg-nat64-fi", "--wg --peer [2a01:4f9:c010:3f02:64::a29f:c001]:2408") == "wg-nat64-fi" && ScanPlan.KeyOf("wg", "--wg") == "wg4");
		}

		// ── تحویل به موتور: خودکار و دستی ──
		{
			var picks = new ScanPlan.Picks();
			picks.Best["wg4"] = E("188.114.97.3:4500"); picks.Best["masque4"] = E("162.159.199.9:443");
			picks.Best["wg-nat64-fi"] = E("[2a01:4f9:c010:3f02:64::bc72:6101]:500"); picks.Best["masque-nat64-de"] = E("[2a01:4f8:c2c:123f:64::a29f:c602]:443");
			// خودکار (همان آرگومان‌های Candidate.For)
			Ok("auto wg gets --peer", ScanPlan.Inject("wg", "--wg", picks) == "--wg --peer 188.114.97.3:4500");
			Ok("auto masque h2 gets --peer", ScanPlan.Inject("masque", "--masque --h2", picks) == "--masque --h2 --peer 162.159.199.9:443");
			Ok("masque h3 (QUIC) untouched", ScanPlan.Inject("masque-h3", "--masque", picks) == null);
			Ok("gool (QUIC outer) untouched", ScanPlan.Inject("gool", "--gool", picks) == null);
			Ok("gool-classic outer hop = scanned WireGuard", ScanPlan.Inject("gool-classic", "--gool-classic", picks) == "--gool-classic --wiw-outer 188.114.97.3:4500");
			Ok("mim h2 outer hop = scanned MASQUE", ScanPlan.Inject("mim", "--mim --h2", picks) == "--mim --h2 --mim-outer 162.159.199.9:443");
			Ok("wg-psiphon (WARP then Psiphon) WireGuard hop scanned", ScanPlan.Inject("wg-psiphon", "--wg --psiphon --psiphon-bin x", picks) == "--wg --psiphon --psiphon-bin x --peer 188.114.97.3:4500");
			Ok("warp via Psiphon (reverse) never", ScanPlan.Inject("warp-via-psiphon", "--masque --h2 --psiphon-reverse", picks) == null);
			Ok("psiphon-only never", ScanPlan.Inject("psiphon", "--psiphon-only --psiphon-bin x", picks) == null);
			Ok("no picks = unchanged", ScanPlan.Inject("wg", "--wg", new ScanPlan.Picks()) == null && ScanPlan.Inject("wg", "--wg", null) == null);
			// دستی: آرگومان‌های واقعی RoutePlan (WireGuard / MASQUE با «اتصال WARP» خودکار، NAT64، ترکیبی)
			var wgAuto = RoutePlan.Warp(true, "auto", null, true, true);
			var inj = wgAuto.Select(it => (it.Name, A: ScanPlan.Inject(it.Name, it.Args, picks))).ToList();
			Ok("manual WireGuard: wg gets scanned peer", inj.First(x => x.Name == "wg").A == "--wg --peer 188.114.97.3:4500");
			Ok("manual WireGuard: wg-nat64-fi fixed peer replaced by scanned one", inj.First(x => x.Name == "wg-nat64-fi").A == "--wg --peer " + picks.Best["wg-nat64-fi"], inj.First(x => x.Name == "wg-nat64-fi").A ?? "null");
			Ok("manual WireGuard: gateway without scan result keeps its fixed peer", inj.First(x => x.Name == "wg-nat64-de").A == null);
			var mqNat = RoutePlan.Warp(false, "nat64", null, true, true);
			Ok("manual MASQUE NAT64 de scanned", ScanPlan.Inject("masque-nat64-de", mqNat.First(x => x.Name == "masque-nat64-de").Args, picks) == "--masque --h2 --peer " + picks.Best["masque-nat64-de"]);
			var hy = RoutePlan.HybridWarps("auto", null, true, true);
			Ok("Hybrid WARP engines scanned too", ScanPlan.Inject("hybrid-wg", hy.First(x => x.Name == "hybrid-wg").Args, picks) != null && ScanPlan.Inject("hybrid-masque", hy.First(x => x.Name == "hybrid-masque").Args, picks) != null
				&& ScanPlan.Inject("hybrid-wg-nat64-fi", hy.First(x => x.Name == "hybrid-wg-nat64-fi").Args, picks) != null);
			var need = ScanPlan.Needed(wgAuto.Select(x => (x.Name, x.Args)), RoutePlan.Nat64Prefixes.Select(x => x.Cc));
			Ok("manual WireGuard needs only WireGuard scans (no MASQUE)", need.SetEquals(new[] { "wg4", "wg-nat64-de", "wg-nat64-fi", "wg-nat64-uk" }), string.Join(",", need));
			var needPs = ScanPlan.Needed(new[] { ("psiphon", "--psiphon-only"), ("warp-psiphon", "--masque --h2 --psiphon") }, new string[0]);
			Ok("Psiphon mode: only the WARP+Psiphon MASQUE hop is scanned", needPs.SetEquals(new[] { "masque4" }), string.Join(",", needPs));
			Ok("peer note for log", ScanPlan.PeerOf("--wg --peer [2a01::1]:500 --bind x") == "--peer [2a01::1]:500");
		}

		// ── شبکه: پروب WireGuard و TCP روی loopback، و لغو ──
		using (var cts = new CancellationTokenSource())
		{
			var ct = cts.Token;
			var keys = new WgHandshake.Keys { Priv = H("c8a5ffd84bb8db6d3a7a3b2a1f0e9d8c7b6a5948372615049382716051423340"), PeerPub = WgHandshake.PublicKey(H("1122334455667788990011223344556677889900112233445566778899001122")), ClientId = new byte[3] };
			int fast = FakeWg(20, false, ct), slow = FakeWg(250, false, ct), dead = FakeWg(0, true, ct);
			int rf = EndpointScan.WgProbeAsync(new ScanPlan.Ep(IPAddress.Loopback, fast), keys, 1000, ct).Result;
			int rs = EndpointScan.WgProbeAsync(new ScanPlan.Ep(IPAddress.Loopback, slow), keys, 1000, ct).Result;
			var sw = Stopwatch.StartNew();
			int rd = EndpointScan.WgProbeAsync(new ScanPlan.Ep(IPAddress.Loopback, dead), keys, 400, ct).Result;
			// REPRO میدانی: مرحلهٔ ۲ بدون آشغال در برابر DPI هیچ جوابی نمی‌گرفت (همهٔ اسکن‌های WireGuard «→ هیچ»)
			int dpiPort = FakeWg(20, false, ct, dpi: true);
			Ok("REPRO stage-2 WireGuard sample passes junk-filtering DPI (same junk as stage 1)", EndpointScan.WgSampleAsync(new ScanPlan.Ep(IPAddress.Loopback, dpiPort), keys, 1000, ct).Result >= 0);
			Ok("DPI fake really drops a bare handshake (control)", EndpointScan.WgProbeAsync(new ScanPlan.Ep(IPAddress.Loopback, dpiPort), keys, 500, ct, 0).Result < 0);
			Ok("WireGuard probe measures handshake answer", rf >= 15 && rf < 200 && rs >= 240 && rs > rf, $"{rf} / {rs}");
			long rdMs = sw.ElapsedMilliseconds;
			Ok("silent endpoint = -1 within its timeout", rd == -1 && rdMs < 1200, $"{rd} in {rdMs}");
			if (!(rd == -1 && rdMs < 1200))
			{
				// diagnostic only (the verdict above stands): CI 50445044141 saw 1496 ms once on net48 — is it systematic or a machine stall?
				ThreadPool.GetAvailableThreads(out int aw, out int aio); ThreadPool.GetMinThreads(out int mw, out int mio);
				var again = Enumerable.Range(0, 3).Select(_ => { var s2 = Stopwatch.StartNew(); int r2 = EndpointScan.WgProbeAsync(new ScanPlan.Ep(IPAddress.Loopback, dead), keys, 400, ct).Result; return $"{r2}/{s2.ElapsedMilliseconds}ms"; });
				Console.WriteLine($"     diag: same probe again: {string.Join(", ", again)}; pool available {aw}/{aio}, min {mw}/{mio}, cpus {Environment.ProcessorCount}");
			}
			var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int tp = ((IPEndPoint)l.LocalEndpoint).Port;
			Ok("TCP probe", EndpointScan.TcpProbeAsync(new ScanPlan.Ep(IPAddress.Loopback, tp), 1000, ct).Result >= 0);
			l.Stop();
			Ok("TCP probe closed port = -1", EndpointScan.TcpProbeAsync(new ScanPlan.Ep(IPAddress.Loopback, tp), 1000, ct).Result == -1);
			// لغو کل اسکن (بدون محدودیت: ۶ ثانیه) زود تمام می‌شود
			using var c2 = new CancellationTokenSource(400);
			sw.Restart();
			var r = EndpointScan.RunAsync(new HashSet<string> { "masque4" }, new (string, string)[0], ScanLevel.For(0), c2.Token).Result;
			Ok("unlimited scan stays cancellable", sw.ElapsedMilliseconds < 2500, $"{sw.ElapsedMilliseconds} ms");
			sw.Restart();
			r = EndpointScan.RunAsync(new HashSet<string> { "masque4" }, new (string, string)[0], ScanLevel.For(10), ct).Result;
			Ok("10 s level: scan respects its 1.2 s budget", sw.ElapsedMilliseconds < ScanLevel.For(10).ScanMs + 900, $"{sw.ElapsedMilliseconds} ms; " + string.Join(" | ", r.Lines));
			cts.Cancel();
		}

		// ── 0.11.6: Psiphon ساده + Psiphon کشور نزدیک (آزمون میدانی 2026-12-18: خروج تصادفی US 1.1-1.6 s، NL 0.45 s) ──
		{
			var auto = PsiphonPlan.Plain(null, 10817);
			Ok("REPRO Psiphon without a chosen country: a nearby-country Psiphon races the random-exit one",
				auto.Count == 2 && auto[0].Name == "psiphon" && auto[0].Region == null && auto[0].Port == 10817
				&& auto[1].Region == PsiphonPlan.NearRegion && auto[1].Port == PsiphonPlan.NearPort && auto[1].Name.StartsWith("psiphon-") && auto[1].Port != auto[0].Port,
				string.Join(",", auto.Select(x => x.Name + "/" + x.Region + "/" + x.Port)));
			Ok("near country is a nearby European exit (NL/DE)", PsiphonPlan.NearRegion == "NL" || PsiphonPlan.NearRegion == "DE");
			var mine = PsiphonPlan.Plain(" US ", 10817);
			Ok("user's own Psiphon country wins: one candidate, that country", mine.Count == 1 && mine[0].Name == "psiphon" && mine[0].Region == "US", string.Join(",", mine.Select(x => x.Name + "/" + x.Region)));
			Ok("blank country = automatic (pair)", PsiphonPlan.Plain("  ", 10817).Count == 2);
			Ok("REPRO pair: fewer parallel tries each (30 → 15; Psiphon ready 7-9 s with 0 or 30)", PsiphonPlan.WorkersEach(30, 2) == 15 && PsiphonPlan.WorkersEach(40, 2) == 20, PsiphonPlan.WorkersEach(30, 2).ToString());
			Ok("pair floor 10 tries; single instance keeps the table", PsiphonPlan.WorkersEach(20, 3) == 10 && PsiphonPlan.WorkersEach(30, 1) == 30);
			Ok("near Psiphon starts from the warm plain-Psiphon server list", PsiphonPlan.SeedFrom(auto[1].Name) == "psiphon" && PsiphonPlan.SeedFrom("psiphon") == null && PsiphonPlan.SeedFrom("warp-psiphon") == null);
			var d = new DirectoryInfo(Directory.GetCurrentDirectory());
			while (d != null && !File.Exists(Path.Combine(d.FullName, "src/app/Rah/Engines.cs"))) d = d.Parent;
			string eng = d == null ? "" : File.ReadAllText(Path.Combine(d.FullName, "src/app/Rah/Engines.cs"));
			Ok("wiring: Engines builds plain Psiphon from PsiphonPlan, seeds its dir, halves tries", eng.Contains("PsiphonPlan.Plain(m == Mode.Psiphon ? PsiphonRegion : null, 10817)")
				&& eng.Contains("PsiphonPlan.SeedFrom(name) is string seed) SeedPsiphon(") && eng.Contains("PsiphonTune(id, psWorkers)") && !eng.Contains("\"psiphon\", $\"--psiphon-only {pb}\""));
		}

		// ── 0.11.6: موج‌های شروع مسابقهٔ خودکار (StartPlan) — رفع E102 زیر بار ──
		{
			// REPRO آزمون میدانی 2026-12-18 16:25 (همان ۲۱ روش؛ نشانی اسکن‌شده: gool-classic، wg-nat64-fi، masque-nat64-fi، wg): همه در ثانیهٔ ۰
			// شروع شدند، نشانی‌های ۹۵/۲۲۱ میلی‌ثانیه‌ای زیر بار با rtt ۶ ثانیه دست دادند و ۹۰ ثانیه هیچ روشی وصل نشد
			string[] names = { "gool", "mim", "gool-classic", "wg-nat64-de", "masque-nat64-de", "wg-nat64-fi", "masque-nat64-fi", "wg-nat64-uk", "masque-nat64-uk", "wg", "masque", "masque-h3",
				"direct-nat64", "direct-psiphon", "warp-psiphon", "wg-psiphon", "psiphon", "psiphon-nl", "psiphon-cdn" };
			var peers = new HashSet<string> { "gool-classic", "wg-nat64-fi", "masque-nat64-fi", "wg" };
			var items = names.Select(n => new StartPlan.Item(n, peers.Contains(n), n.StartsWith("direct-"), n == "masque-h3" ? 5 : 0)).ToList();
			var dl = StartPlan.Delays(items);
			var first = dl.Where(kv => kv.Value == 0).Select(kv => kv.Key).ToList();
			Ok("REPRO E102 under load: not all 19 engines start at once (≤ 6 at second 0)", first.Count <= 6 && first.Count >= 4, string.Join(",", first));
			Ok("engines with an answering scanned endpoint start first", peers.All(p => dl[p] == 0), string.Join(",", peers.Select(p => p + "=" + dl[p])));
			Ok("plain Psiphon pair starts first (light, often fastest)", dl["psiphon"] == 0 && dl["psiphon-nl"] == 0);
			Ok("WARP engines that scan by themselves wait one wave", new[] { "wg-nat64-de", "masque-nat64-uk", "masque", "wg-psiphon", "warp-psiphon" }.All(n => dl[n] == StartPlan.WaveSec), string.Join(",", dl.Select(kv => kv.Key + "=" + kv.Value)));
			Ok("heavy ones (Direct strategy search, WARP-in-WARP, CDN Psiphon, QUIC) start last", new[] { "direct-nat64", "direct-psiphon", "gool", "mim", "psiphon-cdn", "masque-h3" }.All(n => dl[n] == 2 * StartPlan.WaveSec), string.Join(",", dl.Select(kv => kv.Key + "=" + kv.Value)));
			Ok("waves stay early (last wave ≤ 12 s of a 90 s connect window)", 2 * StartPlan.WaveSec <= 12 && StartPlan.WaveSec >= 3);
			var own = StartPlan.Delays(names.Select(n => new StartPlan.Item(n, false, false, n == "wg" ? 15 : 0)).Concat(new[] { new StartPlan.Item("x-peer", true, false, 0) }).ToList());
			Ok("a method's own later delay is kept", own["wg"] == 15);
			var manual = new List<StartPlan.Item> { new StartPlan.Item("wg-nat64-de", false, false, 0), new StartPlan.Item("wg-nat64-fi", true, false, 0), new StartPlan.Item("wg-nat64-uk", false, false, 0) };
			Ok("manual modes (few methods) unchanged: all at once", StartPlan.Delays(manual).Values.All(v => v == 0));
			var psMode = new[] { "warp-psiphon", "wg-psiphon", "psiphon", "psiphon-nl", "psiphon-cdn" }.Select(n => new StartPlan.Item(n, false, false, 0)).ToList();
			Ok("Psiphon mode (5 methods) unchanged", StartPlan.Delays(psMode).Values.All(v => v == 0));
			var none = StartPlan.Delays(names.Where(n => !n.StartsWith("psiphon")).Select(n => new StartPlan.Item(n, false, n.StartsWith("direct-"), 0)).ToList());
			Ok("nothing fast to start first → all at once (no idle seconds)", none.Values.All(v => v == 0));
			var d = new DirectoryInfo(Directory.GetCurrentDirectory());
			while (d != null && !File.Exists(Path.Combine(d.FullName, "src/app/Rah/Engines.cs"))) d = d.Parent;
			string eng = d == null ? "" : File.ReadAllText(Path.Combine(d.FullName, "src/app/Rah/Engines.cs"));
			Ok("wiring: RaceAsync applies StartPlan before the engines run; Direct honours it", eng.Contains("StartPlan.Delays(all.Select(c => new StartPlan.Item(c.Name, c.PeerNote != null, c.Outline, c.Delay)).ToList())")
				&& eng.Contains("foreach (var c in all) c.StartAfter(starts[c.Name]);") && eng.IndexOf("c.StartAfter(starts[c.Name])") < eng.IndexOf("var tasks = all.ToDictionary(c => c.RunAsync(race.Token), c => c);")
				&& eng.IndexOf("async Task<bool> RunRahAsync") is int rr && rr > 0 && eng.Substring(rr, Math.Min(700, eng.Length - rr)).Contains("if (delay > 0) { await WaveDelayAsync(ct); sw.Restart(); }"));
		}

		// ── زنده (اختیاری): کلید واقعی WARP، نشانی‌های واقعی کلادفلر ──
		var toml = Environment.GetEnvironmentVariable("RAH_WG_TOML");
		if (!string.IsNullOrEmpty(toml) && File.Exists(toml))
		{
			var k = WgHandshake.Keys.FromToml(File.ReadAllText(toml));
			Ok("live: keys", k != null);
			var pool = ScanPlan.WgPoolV4(50, null, new Random());
			var sw = Stopwatch.StartNew();
			var res = Task.WhenAll(pool.Select(async (e, i) => { await Task.Delay(i * 3); return new KeyValuePair<ScanPlan.Ep, int>(e, await EndpointScan.WgProbeAsync(e, k, 1400, CancellationToken.None)); })).Result.ToList();
			int ok = res.Count(x => x.Value >= 0);
			Console.WriteLine($"live: {ok}/{pool.Count} answered in {sw.ElapsedMilliseconds} ms; best: " + string.Join(", ", ScanPlan.Top(res, 5).Select(e => e + "=" + res.First(x => x.Key.Equals(e)).Value)));
			Ok("live: real Cloudflare answers our WireGuard handshake", ok > 0);
			var mq = ScanPlan.MasquePoolV4(20, null, new Random());
			var tl = mq.Take(5).Select(e => EndpointScan.TlsProbeAsync(e, "www.cloudflare.com", 2000, CancellationToken.None).Result).ToList();
			Console.WriteLine("live TLS: " + string.Join(",", tl));
		}

		// MLM stability settings
		Ok("stability defaults: scan کامل, obfuscation تهاجمی, keepalive از 8 تا 12",
			StabilityPlan.DefaultScan == "thorough" && StabilityPlan.DefaultObfuscation == "aggressive"
			&& StabilityPlan.CurrentKeepaliveFrom == 8 && StabilityPlan.CurrentKeepaliveTo == 12);
		Ok("stability scan semantics: turbo fewest, thorough most, stealth quiet gap, ironclad real data",
			StabilityPlan.ScalePool(100, "turbo") < StabilityPlan.ScalePool(100, "balanced")
			&& StabilityPlan.ScalePool(100, "thorough") > StabilityPlan.ScalePool(100, "balanced")
			&& StabilityPlan.Scan("stealth").ProbeGapMs > StabilityPlan.Scan("balanced").ProbeGapMs
			&& StabilityPlan.Scan("ironclad").RequireRealData);
		Ok("stability obfuscation junk: off 0 < light < balanced < aggressive",
			StabilityPlan.Obf("off").JunkPackets == 0 && StabilityPlan.Obf("light").JunkPackets < StabilityPlan.Obf("balanced").JunkPackets
			&& StabilityPlan.Obf("balanced").JunkPackets < StabilityPlan.Obf("aggressive").JunkPackets);
		Ok("stability retry order chosen first then others; off = only chosen",
			StabilityPlan.RetryOrder("light", true)[0] == "light" && StabilityPlan.RetryOrder("light", true).Length == 4
			&& StabilityPlan.RetryOrder("light", false).Length == 1);
		Ok("keepalive jitter bounds 8..12, equal = fixed, 1 allowed, invalid range rejected",
			StabilityPlan.JitterSeconds(() => 0, 8, 12) == 8 && StabilityPlan.JitterSeconds(() => 0.999999, 8, 12) < 12.01
			&& StabilityPlan.JitterSeconds(() => 0.5, 8, 12) == 10 && StabilityPlan.JitterSeconds(() => 0.9, 1, 1) == 1
			&& StabilityPlan.ValidRange(1, 1) && !StabilityPlan.ValidRange(12, 8) && !StabilityPlan.ValidRange(0, 5));
		Ok("keepalive engine fixed = از floor; off = 0",
			StabilityPlan.EngineFixedSeconds(true, 8, 12) == 8 && StabilityPlan.EngineFixedSeconds(true, 1, 1) == 1
			&& StabilityPlan.EngineFixedSeconds(false, 8, 12) == 0);

		Console.WriteLine(fail == 0 ? "ALL SCAN TESTS PASSED" : $"{fail} FAILED");
		return fail == 0 ? 0 : 1;
	}
} }
