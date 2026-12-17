using System;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Rah;

/// <summary>
/// 0.11.5-test: پیام آغاز دست‌دهی WireGuard (Noise_IKpsk2_25519_ChaChaPoly_BLAKE2s) برای اسکن نشانی‌های WARP از خود برنامه.
/// سرور WARP فقط به آغازِ معتبرِ یک کلید ثبت‌شده جواب (پیام نوع ۲) می‌دهد، پس زمان تا جواب = تأخیر واقعی دست‌دهی آن نشانی
/// (همان چیزی که اسکن aether با «wg candidate ok … rtt» می‌سنجد). کلیدها از aether.toml همان روش خوانده می‌شوند.
/// .NET Framework 4.8 هیچ‌کدام از X25519 / ChaCha20-Poly1305 / BLAKE2s را ندارد؛ پیاده‌سازی کوچک و بدون وابستگی اینجاست
/// (با بردارهای آزمون RFC 7748، RFC 8439 و BLAKE2s در tools/scantest).
/// </summary>
internal static class WgHandshake
{
	internal static readonly byte[] Construction = Encoding.ASCII.GetBytes("Noise_IKpsk2_25519_ChaChaPoly_BLAKE2s");
	internal static readonly byte[] Identifier = Encoding.ASCII.GetBytes("WireGuard v1 zx2c4 Jason@zx2c4.com");
	internal static readonly byte[] LabelMac1 = Encoding.ASCII.GetBytes("mac1----");
	internal const int InitLen = 148, ResponseLen = 92;

	// ── X25519 (RFC 7748) ──
	static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;
	static BigInteger Mod(BigInteger a) { var r = a % P; return r.Sign < 0 ? r + P : r; }
	static BigInteger Le(byte[] b) { var t = new byte[b.Length + 1]; Array.Copy(b, t, b.Length); return new BigInteger(t); }
	static byte[] ToLe32(BigInteger v)
	{
		var b = v.ToByteArray(); var o = new byte[32];
		Array.Copy(b, o, Math.Min(32, b.Length)); return o;
	}

	internal static byte[] X25519(byte[] scalar, byte[] u)
	{
		var k = (byte[])scalar.Clone(); k[0] &= 248; k[31] &= 127; k[31] |= 64;
		var uu = (byte[])u.Clone(); uu[31] &= 127;
		BigInteger kk = Le(k), x1 = Mod(Le(uu)), x2 = 1, z2 = 0, x3 = x1, z3 = 1; int swap = 0;
		for (int t = 254; t >= 0; t--)
		{
			int kt = (int)((kk >> t) & 1);
			swap ^= kt;
			if (swap == 1) { (x2, x3) = (x3, x2); (z2, z3) = (z3, z2); }
			swap = kt;
			var A = Mod(x2 + z2); var AA = Mod(A * A); var B = Mod(x2 - z2); var BB = Mod(B * B); var E = Mod(AA - BB);
			var C = Mod(x3 + z3); var D = Mod(x3 - z3); var DA = Mod(D * A); var CB = Mod(C * B);
			x3 = Mod((DA + CB) * (DA + CB)); z3 = Mod(x1 * Mod((DA - CB) * (DA - CB)));
			x2 = Mod(AA * BB); z2 = Mod(E * (AA + 121665 * E));
		}
		if (swap == 1) { (x2, x3) = (x3, x2); (z2, z3) = (z3, z2); }
		return ToLe32(Mod(x2 * BigInteger.ModPow(z2, P - 2, P)));
	}
	static readonly byte[] Base9 = Enumerable.Range(0, 32).Select(i => (byte)(i == 0 ? 9 : 0)).ToArray();
	internal static byte[] PublicKey(byte[] priv) => X25519(priv, Base9);

	// ── BLAKE2s (RFC 7693) ──
	static readonly uint[] IV = { 0x6A09E667, 0xBB67AE85, 0x3C6EF372, 0xA54FF53A, 0x510E527F, 0x9B05688C, 0x1F83D9AB, 0x5BE0CD19 };
	static readonly byte[,] Sigma = {
		{ 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 }, { 14, 10, 4, 8, 9, 15, 13, 6, 1, 12, 0, 2, 11, 7, 5, 3 },
		{ 11, 8, 12, 0, 5, 2, 15, 13, 10, 14, 3, 6, 7, 1, 9, 4 }, { 7, 9, 3, 1, 13, 12, 11, 14, 2, 6, 5, 10, 4, 0, 15, 8 },
		{ 9, 0, 5, 7, 2, 4, 10, 15, 14, 1, 11, 12, 6, 8, 3, 13 }, { 2, 12, 6, 10, 0, 11, 8, 3, 4, 13, 7, 5, 15, 14, 1, 9 },
		{ 12, 5, 1, 15, 14, 13, 4, 10, 0, 7, 6, 3, 9, 2, 8, 11 }, { 13, 11, 7, 14, 12, 1, 3, 9, 5, 0, 15, 4, 8, 6, 2, 10 },
		{ 6, 15, 14, 9, 11, 3, 0, 8, 12, 2, 13, 7, 1, 4, 10, 5 }, { 10, 2, 8, 4, 7, 6, 1, 5, 15, 11, 9, 14, 3, 12, 13, 0 } };
	static uint Rotr(uint x, int n) => (x >> n) | (x << (32 - n));

	static void Compress(uint[] h, byte[] block, ulong t, bool last)
	{
		var m = new uint[16]; for (int i = 0; i < 16; i++) m[i] = BitConverter.ToUInt32(block, i * 4);
		var v = new uint[16]; Array.Copy(h, v, 8); Array.Copy(IV, 0, v, 8, 8);
		v[12] ^= (uint)t; v[13] ^= (uint)(t >> 32); if (last) v[14] = ~v[14];
		void G(int a, int b, int c, int d, uint x, uint y)
		{
			v[a] = v[a] + v[b] + x; v[d] = Rotr(v[d] ^ v[a], 16); v[c] = v[c] + v[d]; v[b] = Rotr(v[b] ^ v[c], 12);
			v[a] = v[a] + v[b] + y; v[d] = Rotr(v[d] ^ v[a], 8); v[c] = v[c] + v[d]; v[b] = Rotr(v[b] ^ v[c], 7);
		}
		for (int r = 0; r < 10; r++)
		{
			G(0, 4, 8, 12, m[Sigma[r, 0]], m[Sigma[r, 1]]); G(1, 5, 9, 13, m[Sigma[r, 2]], m[Sigma[r, 3]]);
			G(2, 6, 10, 14, m[Sigma[r, 4]], m[Sigma[r, 5]]); G(3, 7, 11, 15, m[Sigma[r, 6]], m[Sigma[r, 7]]);
			G(0, 5, 10, 15, m[Sigma[r, 8]], m[Sigma[r, 9]]); G(1, 6, 11, 12, m[Sigma[r, 10]], m[Sigma[r, 11]]);
			G(2, 7, 8, 13, m[Sigma[r, 12]], m[Sigma[r, 13]]); G(3, 4, 9, 14, m[Sigma[r, 14]], m[Sigma[r, 15]]);
		}
		for (int i = 0; i < 8; i++) h[i] ^= v[i] ^ v[i + 8];
	}

	internal static byte[] Blake2s(byte[] data, int outLen = 32, byte[] key = null)
	{
		int kl = key?.Length ?? 0;
		var h = (uint[])IV.Clone(); h[0] ^= 0x01010000u ^ ((uint)kl << 8) ^ (uint)outLen;
		byte[] input = data ?? new byte[0];
		if (kl > 0) { var kb = new byte[64]; Array.Copy(key, kb, kl); input = kb.Concat(input).ToArray(); }
		ulong t = 0; int off = 0; var block = new byte[64];
		while (input.Length - off > 64)
		{
			Array.Copy(input, off, block, 0, 64); t += 64; Compress(h, block, t, false); off += 64;
		}
		Array.Clear(block, 0, 64); int rem = input.Length - off; Array.Copy(input, off, block, 0, rem); t += (ulong)rem;
		Compress(h, block, t, true);
		var o = new byte[32]; for (int i = 0; i < 8; i++) BitConverter.GetBytes(h[i]).CopyTo(o, i * 4);
		return o.Take(outLen).ToArray();
	}
	internal static byte[] Hash(params byte[][] parts) => Blake2s(parts.SelectMany(p => p).ToArray());

	internal static byte[] Hmac(byte[] key, byte[] data)
	{
		var k = new byte[64]; Array.Copy(key, k, key.Length);
		var ipad = k.Select(b => (byte)(b ^ 0x36)).ToArray(); var opad = k.Select(b => (byte)(b ^ 0x5c)).ToArray();
		return Hash(opad, Hash(ipad, data));
	}
	internal static (byte[], byte[]) Kdf2(byte[] key, byte[] input)
	{
		var t0 = Hmac(key, input); var t1 = Hmac(t0, new byte[] { 1 }); var t2 = Hmac(t0, t1.Concat(new byte[] { 2 }).ToArray());
		return (t1, t2);
	}

	// ── ChaCha20-Poly1305 (RFC 8439) ──
	static uint Rotl(uint x, int n) => (x << n) | (x >> (32 - n));
	internal static byte[] ChaChaBlock(byte[] key, uint counter, byte[] nonce)
	{
		var s = new uint[16];
		s[0] = 0x61707865; s[1] = 0x3320646e; s[2] = 0x79622d32; s[3] = 0x6b206574;
		for (int i = 0; i < 8; i++) s[4 + i] = BitConverter.ToUInt32(key, i * 4);
		s[12] = counter; for (int i = 0; i < 3; i++) s[13 + i] = BitConverter.ToUInt32(nonce, i * 4);
		var x = (uint[])s.Clone();
		void Q(int a, int b, int c, int d)
		{
			x[a] += x[b]; x[d] = Rotl(x[d] ^ x[a], 16); x[c] += x[d]; x[b] = Rotl(x[b] ^ x[c], 12);
			x[a] += x[b]; x[d] = Rotl(x[d] ^ x[a], 8); x[c] += x[d]; x[b] = Rotl(x[b] ^ x[c], 7);
		}
		for (int i = 0; i < 10; i++) { Q(0, 4, 8, 12); Q(1, 5, 9, 13); Q(2, 6, 10, 14); Q(3, 7, 11, 15); Q(0, 5, 10, 15); Q(1, 6, 11, 12); Q(2, 7, 8, 13); Q(3, 4, 9, 14); }
		var o = new byte[64]; for (int i = 0; i < 16; i++) BitConverter.GetBytes(x[i] + s[i]).CopyTo(o, i * 4);
		return o;
	}
	internal static byte[] ChaCha20(byte[] key, uint counter, byte[] nonce, byte[] data)
	{
		var o = new byte[data.Length];
		for (int off = 0; off < data.Length; off += 64, counter++)
		{
			var ks = ChaChaBlock(key, counter, nonce);
			for (int i = 0; i < 64 && off + i < data.Length; i++) o[off + i] = (byte)(data[off + i] ^ ks[i]);
		}
		return o;
	}
	internal static byte[] Poly1305(byte[] key, byte[] msg)
	{
		var rb = key.Take(16).ToArray();
		rb[3] &= 15; rb[7] &= 15; rb[11] &= 15; rb[15] &= 15; rb[4] &= 252; rb[8] &= 252; rb[12] &= 252;
		BigInteger r = Le(rb), s = Le(key.Skip(16).Take(16).ToArray()), p = BigInteger.Pow(2, 130) - 5, acc = 0;
		for (int off = 0; off < msg.Length; off += 16)
		{
			int n = Math.Min(16, msg.Length - off); var blk = new byte[n + 1]; Array.Copy(msg, off, blk, 0, n); blk[n] = 1;
			acc = (acc + Le(blk)) * r % p;
		}
		acc += s;
		var b = acc.ToByteArray(); var o = new byte[16]; Array.Copy(b, o, Math.Min(16, b.Length)); return o;
	}
	static byte[] Pad16(int n) => new byte[(16 - n % 16) % 16];
	internal static byte[] Seal(byte[] key, ulong counter, byte[] plain, byte[] aad)
	{
		var nonce = new byte[12]; BitConverter.GetBytes(counter).CopyTo(nonce, 4);
		return SealNonce(key, nonce, plain, aad);
	}
	internal static byte[] SealNonce(byte[] key, byte[] nonce, byte[] plain, byte[] aad)
	{
		var otk = ChaChaBlock(key, 0, nonce).Take(32).ToArray();
		var ct = ChaCha20(key, 1, nonce, plain);
		var mac = aad.Concat(Pad16(aad.Length)).Concat(ct).Concat(Pad16(ct.Length))
			.Concat(BitConverter.GetBytes((ulong)aad.Length)).Concat(BitConverter.GetBytes((ulong)ct.Length)).ToArray();
		return ct.Concat(Poly1305(otk, mac)).ToArray();
	}

	/// <summary>
	/// TAI64N با پایهٔ boringtun (۲^۶۲+۳۷، همان موتور aether): سرور آغازی را که زمانش از آخرین آغاز همین کلید جلوتر نباشد دور می‌اندازد،
	/// پس با پایهٔ wireguard-go (+۱۰) تا ۲۷ ثانیه بعد از اتصال aether جوابی نمی‌آمد.
	/// </summary>
	internal static byte[] Tai64n(DateTime utc)
	{
		long secs = (long)Math.Floor((utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);
		ulong t = (1UL << 62) + 37 + (ulong)secs; uint ns = (uint)(utc.Ticks % TimeSpan.TicksPerSecond * 100);
		var o = new byte[12];
		for (int i = 0; i < 8; i++) o[i] = (byte)(t >> (56 - 8 * i));
		for (int i = 0; i < 4; i++) o[8 + i] = (byte)(ns >> (24 - 8 * i));
		return o;
	}

	/// <summary>
	/// پیام آغاز (۱۴۸ بایت). clientId (۳ بایت «reserved» کلادفلر) بعد از mac1 در بایت‌های ۱..۳ گذاشته می‌شود، همان کاری که aether
	/// (inject_client_id بعد از boringtun) می‌کند. ephemeralPriv فقط برای آزمون؛ null = تصادفی.
	/// </summary>
	static long lastTicks;
	/// <summary>زمان یکتا و صعودی برای هر آغاز (ساعت ویندوز ۱ تا ۱۵ میلی‌ثانیه دقت دارد؛ آغازهای هم‌زمان نباید زمان برابر داشته باشند).</summary>
	internal static DateTime NextStamp()
	{
		long now = DateTime.UtcNow.Ticks, prev, next;
		do { prev = System.Threading.Interlocked.Read(ref lastTicks); next = Math.Max(now, prev + 10); }
		while (System.Threading.Interlocked.CompareExchange(ref lastTicks, next, prev) != prev);
		return new DateTime(next, DateTimeKind.Utc);
	}

	internal static byte[] BuildInit(byte[] staticPriv, byte[] peerPub, byte[] clientId, uint senderIndex, DateTime utc, byte[] ephemeralPriv = null)
	{
		var ePriv = ephemeralPriv ?? Random(32);
		var ePub = PublicKey(ePriv); var sPub = PublicKey(staticPriv);
		var c = Hash(Construction); var h = Hash(c, Identifier); h = Hash(h, peerPub);
		c = Hmac(Hmac(c, ePub), new byte[] { 1 }); // KDF1
		h = Hash(h, ePub);
		var (c1, k1) = Kdf2(c, X25519(ePriv, peerPub)); c = c1;
		var encStatic = Seal(k1, 0, sPub, h); h = Hash(h, encStatic);
		var (c2, k2) = Kdf2(c, X25519(staticPriv, peerPub)); c = c2;
		var encTs = Seal(k2, 0, Tai64n(utc), h);
		var msg = new byte[InitLen];
		msg[0] = 1; BitConverter.GetBytes(senderIndex).CopyTo(msg, 4);
		ePub.CopyTo(msg, 8); encStatic.CopyTo(msg, 40); encTs.CopyTo(msg, 88);
		var mac1 = Blake2s(msg.Take(116).ToArray(), 16, Hash(LabelMac1, peerPub));
		mac1.CopyTo(msg, 116);
		if (clientId != null && clientId.Length == 3) Array.Copy(clientId, 0, msg, 1, 3);
		return msg;
	}

	/// <summary>جواب دست‌دهی (نوع ۲، ۹۲ بایت) برای همین آغاز؟ (بایت‌های reserved نادیده؛ کلادفلر آنجا client_id می‌گذارد).</summary>
	internal static bool IsResponse(byte[] pkt, int n, uint senderIndex) =>
		pkt != null && n == ResponseLen && pkt[0] == 2 && BitConverter.ToUInt32(pkt, 8) == senderIndex;

	static byte[] Random(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
	internal static uint RandomIndex() => BitConverter.ToUInt32(Random(4), 0);
	/// <summary>بستهٔ آشغال پیش از دست‌دهی (مثل aethernoize «balanced»: چند بستهٔ ۶۴ تا ۲۵۶ بایتی تصادفی).</summary>
	internal static byte[] Junk(Random rnd) { var b = new byte[rnd.Next(64, 129)]; rnd.NextBytes(b); if (b[0] >= 1 && b[0] <= 4) b[0] = 0x55; return b; }

	internal sealed class Keys
	{
		internal byte[] Priv, PeerPub, ClientId;
		/// <summary>خواندن کلیدهای WireGuard از aether.toml (wg_private_key، wg_peer_public_key، client_id؛ base64). null = نبود/نامعتبر.</summary>
		internal static Keys FromToml(string text)
		{
			if (string.IsNullOrEmpty(text)) return null;
			string Get(string k)
			{
				foreach (var raw in text.Split('\n'))
				{
					var l = raw.Trim(); if (!l.StartsWith(k + " ") && !l.StartsWith(k + "=")) continue;
					int i = l.IndexOf('='); if (i < 0) continue;
					return l.Substring(i + 1).Trim().Trim('"');
				}
				return null;
			}
			try
			{
				var k = new Keys { Priv = Convert.FromBase64String(Get("wg_private_key") ?? ""), PeerPub = Convert.FromBase64String(Get("wg_peer_public_key") ?? "") };
				var cid = Get("client_id"); k.ClientId = string.IsNullOrEmpty(cid) ? new byte[3] : Convert.FromBase64String(cid);
				if (k.Priv.Length != 32 || k.PeerPub.Length != 32 || k.Priv.All(b => b == 0) || k.PeerPub.All(b => b == 0)) return null;
				if (k.ClientId.Length != 3) k.ClientId = new byte[3];
				return k;
			}
			catch { return null; }
		}
	}
}
