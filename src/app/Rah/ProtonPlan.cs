using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Rah;

/// <summary>
/// Proton in-app account (owner, 2027-01-01): like Windscribe, sign in inside RahVPN and the method is
/// ready — no manual config download. Proton has no public third-party API; this speaks the official
/// clients' internal API (vpn-api.proton.me): SRP login (password never sent, never stored, never logged),
/// optional TOTP 2FA, session refresh, logicals server list, WireGuard certificate registration for an
/// on-device Ed25519 key (WireGuard private key derived locally, never leaves the device), configs built
/// locally into WgStore. Signup itself is Proton's official page inside the app window (even the official
/// Windows app sends signup to the web; human verification is Proton's step), then this login makes the
/// method hot. The official-site multi-download route stays as fallback. Pure logic (no network/disk)
/// so fenixtortest checks it; ProtonNet is the network/disk side.
/// SRP variant (ProtonMail/go-srp): g=2, 2048-bit modulus, little-endian integers, expandHash =
/// SHA512(data||0)..SHA512(data||3), k=expandHash(g||N) mod N, u=expandHash(A||B),
/// x=expandHash(bcrypt$2y$10$(password, salt+"proton") || N), M1=expandHash(A||B||S), M2=expandHash(A||M1||S).
/// The modulus arrives PGP clear-signed; the base64 body is extracted and the server proof is verified.
/// </summary>
internal static class ProtonPlan
{
	internal const string Api = "https://vpn-api.proton.me";
	// Client identity selects the API contract; Proton rejects aged versions with code 5003.
	internal const string AppVersion = "linux-vpn-gui@6.1.2+x86-64";
	internal const string UserAgent = "ProtonVPN/6.1.2 (Linux; ubuntu/26.04)";
	internal const string ApiNamePrefix = "proton-api-";
	internal const int MaxConfigs = 80;
	internal const int WgPort = 51820;
	internal const string LoginButton = "ورود به Proton";
	internal const string SignupButton = "ساخت حساب رایگان Proton";
	internal const string SignupUrl = "https://account.protonvpn.com/signup";
	internal const string LoginDesc = "نام کاربری و رمزتان را همین‌جا بزنید تا سرورهای حسابتان خودشان گرفته شوند؛ بعد فقط «اتصال» را می‌زنید. رمز ذخیره نمی‌شود و کانفیگی دانلود نمی‌کنید. اگر ورود مستقیم جواب نداد، اول یک روش دیگر را وصل کنید و بعد وارد شوید.";
	internal const string SignupSteps = "۱) در صفحهٔ رسمی Proton یک نام کاربری و رمز انتخاب کنید (ایمیل بازیابی اختیاری است).\n" +
		"۲) اگر کپچا یا تأیید خواست، همان‌جا انجامش دهید. رمز را فقط در همین صفحهٔ Proton می‌زنید؛ راه آن را نمی‌بیند.\n" +
		"۳) حساب که ساخته شد، این پنجره را ببندید و در راه «ورود به Proton» را بزنید تا سرورها خودشان گرفته شوند و روش آماده شود.";
	internal const string SignupDesc = "حساب ندارید؟ همین‌جا در صفحهٔ رسمی Proton بسازید؛ بعد برگردید و «ورود به Proton» را بزنید تا روش خودش آماده شود.";

	// ───── JSON helpers (MiniJson shapes) ─────
	static Dictionary<string, object> Obj(object o) => o as Dictionary<string, object>;
	static List<object> Arr(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) && v is List<object> l ? l : new List<object>();
	static Dictionary<string, object> Sub(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) ? Obj(v) : null;
	static string S(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) ? v as string : null;
	static double? N(object o, string k) => Obj(o) != null && Obj(o).TryGetValue(k, out var v) && v is double d ? d : (double?)null;
	static object Root(string json) { try { return MiniJson.Parse((json ?? "").Trim()); } catch { return null; } }
	internal static int Code(string json) => (int)(N(Root(json), "Code") ?? 0);
	static string J(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "") + "\"";

	internal static string ErrorText(int code, string json = null) => code switch
	{
		8002 => "نام کاربری یا رمز Proton درست نیست",
		9001 => "Proton تأیید انسانی (کپچا) خواست؛ یک بار در صفحهٔ رسمی Proton وارد شوید یا کمی بعد دوباره تلاش کنید",
		5003 or 5005 => "نسخهٔ کلاینت Proton در راه قدیمی شده است؛ راه را به‌روز کنید",
		9100 => "برای گرفتن سرورهای Proton ورود دومرحله‌ای لازم است",
		10013 => "حساب Proton رمز دوم (صندوق پستی) می‌خواهد؛ این حالت در راه پشتیبانی نمی‌شود",
		_ => "Proton جواب درستی نداد" + (code > 0 ? " (کد " + code + ")" : ""),
	};

	// ───── request bodies ─────
	internal static string AuthInfoBody(string username) => "{\"Username\":" + J((username ?? "").Trim()) + "}";
	internal static string AuthBody(string username, string clientEphemeral, string clientProof, string srpSession) =>
		"{\"Username\":" + J(username) + ",\"ClientEphemeral\":" + J(clientEphemeral) + ",\"ClientProof\":" + J(clientProof) + ",\"SRPSession\":" + J(srpSession) + "}";
	internal static string TwoFaBody(string code) => "{\"TwoFactorCode\":" + J((code ?? "").Trim()) + "}";
	internal static string RefreshBody(string refreshToken) =>
		"{\"ResponseType\":\"token\",\"GrantType\":\"refresh_token\",\"RefreshToken\":" + J(refreshToken) + ",\"RedirectURI\":\"http://protonmail.ch\"}";
	internal static string CertificateBody(string publicKeyPem, string deviceName) =>
		"{\"ClientPublicKey\":" + J(publicKeyPem) + ",\"ClientPublicKeyMode\":\"EC\",\"Mode\":\"persistent\",\"DeviceName\":" + J(deviceName) +
		",\"Duration\":\"365 days\",\"Features\":{\"NetShieldLevel\":0,\"RandomNAT\":false,\"PortForwarding\":false,\"SplitTCP\":true}}";

	// ───── SRP ─────
	internal sealed class AuthInfo
	{
		internal int Version, Error; internal string Modulus, ServerEphemeral, Salt, SrpSession, Username;
		internal bool Ok => Error == 0 && Modulus != null && ServerEphemeral != null && Salt != null && SrpSession != null;
	}
	internal static AuthInfo ParseAuthInfo(string json, string username)
	{
		var r = Root(json); int code = (int)(N(r, "Code") ?? 0);
		if (code != 0 && code != 1000) return new AuthInfo { Error = code };
		return new AuthInfo
		{
			Version = (int)(N(r, "Version") ?? 4), Modulus = S(r, "Modulus"), ServerEphemeral = S(r, "ServerEphemeral"),
			Salt = S(r, "Salt"), SrpSession = S(r, "SRPSession"), Username = S(r, "Username") ?? (username ?? "").Trim(),
		};
	}
	/// <summary>Modulus body out of the PGP clear-signed envelope (or the raw base64 itself).</summary>
	internal static byte[] ModulusBytes(string modulus)
	{
		if (string.IsNullOrWhiteSpace(modulus)) return null;
		foreach (var line in modulus.Split('\n'))
		{
			var t = line.Trim();
			if (t.Length < 100) continue;
			try { var b = Convert.FromBase64String(t); if (b.Length >= 128) return b; } catch { }
		}
		try { return Convert.FromBase64String(modulus.Trim()); } catch { return null; }
	}
	internal static byte[] ExpandHash(byte[] data)
	{
		var outB = new byte[256];
		using (var sha = SHA512.Create())
			for (int i = 0; i < 4; i++)
			{
				var buf = new byte[data.Length + 1]; Array.Copy(data, buf, data.Length); buf[data.Length] = (byte)i;
				Array.Copy(sha.ComputeHash(buf), 0, outB, i * 64, 64);
			}
		return outB;
	}
	static readonly char[] BcryptAlphabet = "./ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789".ToCharArray();
	/// <summary>bcrypt base64 (non-standard alphabet/order) of the 16-byte salt, 22 chars.</summary>
	internal static string BcryptSaltEncode(byte[] salt16)
	{
		var sb = new StringBuilder(); int off = 0;
		while (off < salt16.Length)
		{
			int c1 = salt16[off++] & 0xff; sb.Append(BcryptAlphabet[(c1 >> 2) & 0x3f]); c1 = (c1 & 0x03) << 4;
			if (off >= salt16.Length) { sb.Append(BcryptAlphabet[c1 & 0x3f]); break; }
			int c2 = salt16[off++] & 0xff; c1 |= (c2 >> 4) & 0x0f; sb.Append(BcryptAlphabet[c1 & 0x3f]); c1 = (c2 & 0x0f) << 2;
			if (off >= salt16.Length) { sb.Append(BcryptAlphabet[c1 & 0x3f]); break; }
			c2 = salt16[off++] & 0xff; c1 |= (c2 >> 6) & 0x03; sb.Append(BcryptAlphabet[c1 & 0x3f]); sb.Append(BcryptAlphabet[c2 & 0x3f]);
		}
		return sb.ToString();
	}
	/// <summary>Proton password hash x (256 bytes): expandHash(bcrypt$2y$10$ || modulusLE).</summary>
	internal static byte[] HashPassword(string password, byte[] rawSalt, byte[] modulusLe)
	{
		var saltFull = new byte[rawSalt.Length + 6];
		Array.Copy(rawSalt, saltFull, rawSalt.Length);
		Array.Copy(Encoding.ASCII.GetBytes("proton"), 0, saltFull, rawSalt.Length, 6);
		var salt16 = new byte[16]; Array.Copy(saltFull, salt16, Math.Min(16, saltFull.Length));
		string hashed = BCrypt.Net.BCrypt.HashPassword(password ?? "", "$2y$10$" + BcryptSaltEncode(salt16));
		var hb = Encoding.ASCII.GetBytes(hashed);
		var concat = new byte[hb.Length + modulusLe.Length];
		Array.Copy(hb, concat, hb.Length); Array.Copy(modulusLe, 0, concat, hb.Length, modulusLe.Length);
		return ExpandHash(concat);
	}
	static BigInteger FromLe(byte[] b) { var t = new byte[b.Length + 1]; Array.Copy(b, t, b.Length); return new BigInteger(t); }
	static byte[] ToLe(BigInteger v, int len)
	{
		var b = v.ToByteArray(); var r = new byte[len];
		Array.Copy(b, r, Math.Min(len, b.Length)); return r;
	}
	internal sealed class Proofs { internal string ClientEphemeral, ClientProof, ExpectedServerProof; }
	/// <summary>SRP client proofs; secretA injectable for tests (null = fresh random).</summary>
	internal static Proofs GenerateProofs(AuthInfo info, string password, byte[] secretA = null)
	{
		var modulusLe = ModulusBytes(info?.Modulus); if (modulusLe == null) return null;
		byte[] salt, serverEph;
		try { salt = Convert.FromBase64String(info.Salt); serverEph = Convert.FromBase64String(info.ServerEphemeral); }
		catch { return null; }
		int len = modulusLe.Length;
		var n = FromLe(modulusLe); var g = new BigInteger(2);
		var x = FromLe(HashPassword(password, salt, modulusLe));
		var aBytes = secretA ?? RandomBytes(32);
		var a = FromLe(aBytes) % (n - 1); if (a <= 1) a += 2;
		var bigA = BigInteger.ModPow(g, a, n);
		var aLe = ToLe(bigA, len); var bLe = ToLe(FromLe(serverEph), len);
		var gLe = ToLe(g, len);
		var k = FromLe(ExpandHash(gLe.Concat(modulusLe).ToArray())) % n;
		var u = FromLe(ExpandHash(aLe.Concat(bLe).ToArray()));
		var v = BigInteger.ModPow(g, x, n);
		var bMinusKv = (FromLe(serverEph) - k * v) % n; if (bMinusKv.Sign < 0) bMinusKv += n;
		var s = BigInteger.ModPow(bMinusKv, (a + u * x) % (n - 1), n);
		var sLe = ToLe(s, len);
		var m1 = ExpandHash(aLe.Concat(bLe).Concat(sLe).ToArray());
		var m2 = ExpandHash(aLe.Concat(m1).Concat(sLe).ToArray());
		return new Proofs
		{
			ClientEphemeral = Convert.ToBase64String(aLe),
			ClientProof = Convert.ToBase64String(m1),
			ExpectedServerProof = Convert.ToBase64String(m2),
		};
	}
	internal static byte[] RandomBytes(int n)
	{
		var b = new byte[n];
		using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
		return b;
	}

	// ───── session ─────
	internal sealed class Session
	{
		internal string Uid, AccessToken, RefreshToken, ServerProof; internal int Error, TwoFactor;
		internal bool Ok => Error == 0 && !string.IsNullOrEmpty(AccessToken) && !string.IsNullOrEmpty(Uid);
		internal bool NeedTwoFa => (TwoFactor & 1) != 0;
		internal bool NeedFido => (TwoFactor & 2) != 0;
	}
	internal static Session ParseSession(string json)
	{
		var r = Root(json); int code = (int)(N(r, "Code") ?? 0);
		if (code != 0 && code != 1000) return new Session { Error = code };
		var tf = Sub(r, "2FA");
		return new Session
		{
			Uid = S(r, "UID"), AccessToken = S(r, "AccessToken"), RefreshToken = S(r, "RefreshToken"),
			ServerProof = S(r, "ServerProof"), TwoFactor = (int)(N(tf, "Enabled") ?? 0),
		};
	}
	/// <summary>Stored session + our Ed25519 seed (DPAPI/SecureStore at rest; password never stored).</summary>
	internal sealed class Stored
	{
		internal string Username = "", Uid = "", AccessToken = "", RefreshToken = "", EdSeed = "";
		internal long CertExpiresAt;
	}
	internal static string StoredText(Stored s) => "{\"username\":" + J(s.Username) + ",\"uid\":" + J(s.Uid) +
		",\"access\":" + J(s.AccessToken) + ",\"refresh\":" + J(s.RefreshToken) + ",\"seed\":" + J(s.EdSeed) +
		",\"certExp\":" + s.CertExpiresAt + "}";
	internal static Stored ParseStored(string json)
	{
		var r = Root(json); if (Obj(r) == null) return null;
		var s = new Stored
		{
			Username = S(r, "username") ?? "", Uid = S(r, "uid") ?? "", AccessToken = S(r, "access") ?? "",
			RefreshToken = S(r, "refresh") ?? "", EdSeed = S(r, "seed") ?? "", CertExpiresAt = (long)(N(r, "certExp") ?? 0),
		};
		return s.Uid.Length > 0 && s.AccessToken.Length > 0 ? s : null;
	}

	// ───── Ed25519 → WireGuard key ─────
	static BigInteger P25519 => (BigInteger.One << 255) - 19;
	static BigInteger ModP(BigInteger x) { var p = P25519; x %= p; return x.Sign < 0 ? x + p : x; }
	/// <summary>Ed25519 public key from a 32-byte seed (RFC 8032).</summary>
	internal static byte[] EdPublicKey(byte[] seed)
	{
		byte[] h; using (var sha = SHA512.Create()) h = sha.ComputeHash(seed);
		var aBytes = new byte[32]; Array.Copy(h, aBytes, 32);
		aBytes[0] &= 248; aBytes[31] &= 63; aBytes[31] |= 64;
		var a = FromLe(aBytes); var p = P25519;
		var d = ModP(-121665 * BigInteger.ModPow(121666, p - 2, p));
		var by = ModP(4 * BigInteger.ModPow(5, p - 2, p));
		// Bx = sqrt((By^2-1)/(d*By^2+1)), even x
		var xx = ModP((by * by - 1) * BigInteger.ModPow(ModP(d * by * by + 1), p - 2, p));
		var bx = BigInteger.ModPow(xx, (p + 3) / 8, p);
		if (ModP(bx * bx - xx) != 0) bx = ModP(bx * BigInteger.ModPow(2, (p - 1) / 4, p));
		if (!bx.IsEven) bx = p - bx;
		BigInteger rx = 0, ry = 1, qx = bx, qy = by;
		for (int i = 0; i < 256; i++)
		{
			if (((a >> i) & 1) == 1) (rx, ry) = EdAdd(rx, ry, qx, qy, d);
			(qx, qy) = EdAdd(qx, qy, qx, qy, d);
		}
		var outB = ToLe(ry, 32);
		if (!rx.IsEven) outB[31] |= 0x80;
		return outB;
	}
	static (BigInteger, BigInteger) EdAdd(BigInteger x1, BigInteger y1, BigInteger x2, BigInteger y2, BigInteger d)
	{
		var p = P25519;
		var t = ModP(d * x1 * x2 * y1 * y2);
		var x = ModP((x1 * y2 + y1 * x2) * BigInteger.ModPow(ModP(1 + t), p - 2, p));
		var y = ModP((y1 * y2 + x1 * x2) * BigInteger.ModPow(ModP(1 - t), p - 2, p));
		return (x, y);
	}
	/// <summary>WireGuard private key derived from the Ed25519 seed: clamp(SHA512(seed)[0:32]).</summary>
	internal static string WgPrivateKey(byte[] seed)
	{
		byte[] h; using (var sha = SHA512.Create()) h = sha.ComputeHash(seed);
		var k = new byte[32]; Array.Copy(h, k, 32);
		k[0] &= 248; k[31] &= 127; k[31] |= 64;
		return Convert.ToBase64String(k);
	}
	/// <summary>SPKI PEM of the Ed25519 public key, as the certificate endpoint wants it.</summary>
	internal static string PublicKeyPem(byte[] seed)
	{
		var prefix = new byte[] { 0x30, 0x2a, 0x30, 0x05, 0x06, 0x03, 0x2b, 0x65, 0x70, 0x03, 0x21, 0x00 };
		var der = prefix.Concat(EdPublicKey(seed)).ToArray();
		return "-----BEGIN PUBLIC KEY-----\n" + Convert.ToBase64String(der) + "\n-----END PUBLIC KEY-----";
	}
	internal static long ParseCertExpiry(string json) => (long)(N(Root(json), "ExpirationTime") ?? 0);

	// ───── logicals → configs ─────
	internal sealed class Logical
	{
		internal string Name, ExitCountry, Domain, ServerPublicKey, EntryIp;
		internal int Tier, Status, Load; internal double Score;
	}
	internal static List<Logical> ParseLogicals(string json)
	{
		var list = new List<Logical>();
		foreach (var item in Arr(Root(json), "LogicalServers"))
		{
			var servers = Arr(item, "Servers");
			var first = servers.FirstOrDefault(sv => (int)(N(sv, "Status") ?? 1) == 1) ?? servers.FirstOrDefault();
			if (first == null) continue;
			list.Add(new Logical
			{
				Name = S(item, "Name") ?? "", ExitCountry = (S(item, "ExitCountry") ?? "").ToUpperInvariant(),
				Domain = S(first, "Domain") ?? S(item, "Domain") ?? "", EntryIp = S(first, "EntryIP") ?? "",
				ServerPublicKey = S(first, "X25519PublicKey") ?? "",
				Tier = (int)(N(item, "Tier") ?? 0), Status = (int)(N(item, "Status") ?? 0),
				Load = (int)(N(item, "Load") ?? 0), Score = N(item, "Score") ?? 0,
			});
		}
		return list;
	}
	/// <summary>Usable logicals for the account tier (free = tier 0), best score first, one per server name.</summary>
	internal static List<Logical> Picks(List<Logical> all, int accountTier)
	{
		return (all ?? new List<Logical>())
			.Where(l => l.Status == 1 && l.Tier <= accountTier && l.ServerPublicKey.Length > 0 &&
				(l.Domain.Length > 0 || l.EntryIp.Length > 0) && WgConfig.CountryCode(l.ExitCountry) != null)
			.GroupBy(l => l.Name).Select(g => g.OrderBy(l => l.Score).First())
			.OrderBy(l => l.Score).ThenBy(l => l.Load).Take(MaxConfigs).ToList();
	}
	internal static List<WgConfig.Import> Imports(List<Logical> picks, string wgPrivateKey, long now, long expiresAt)
	{
		var list = new List<WgConfig.Import>();
		foreach (var l in picks ?? new List<Logical>())
		{
			string host = l.Domain.Length > 0 ? l.Domain : l.EntryIp;
			string text = "[Interface]\nPrivateKey = " + wgPrivateKey + "\nAddress = 10.2.0.2/32\nDNS = 10.2.0.1\n" +
				"[Peer]\nPublicKey = " + l.ServerPublicKey + "\nAllowedIPs = 0.0.0.0/0, ::/0\nEndpoint = " + host + ":" + WgPort +
				"\nPersistentKeepalive = 25\n";
			string name = ApiNamePrefix + l.ExitCountry + "-" + l.Name.Replace(" ", "-");
			list.Add(new WgConfig.Import(text, name, l.ExitCountry, now, expiresAt));
		}
		return list;
	}
	internal static bool ValidUsername(string u) => !string.IsNullOrWhiteSpace(u) && u.Trim().Length >= 3 && !u.Contains(" ");
}
