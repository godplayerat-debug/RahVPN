package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Base64

/** Proton in-app login (SRP) pure logic: vectors mirror Windows fenixtortest. */
class ProtonPlanTest {
    private fun hex(b: ByteArray) = b.joinToString("") { "%02x".format(it) }
    private fun unhex(s: String) = ByteArray(s.length / 2) { s.substring(it * 2, it * 2 + 2).toInt(16).toByte() }

    @Test fun apiShapeAndErrors() {
        assertEquals("https://vpn-api.proton.me", ProtonPlan.API)
        assertTrue(ProtonPlan.APP_VERSION.startsWith("linux-vpn-gui@"))
        assertEquals("{\"Username\":\"user\"}", ProtonPlan.authInfoBody(" user "))
        assertTrue(ProtonPlan.certificateBody("PEM", "RahVPN").contains("\"ClientPublicKeyMode\":\"EC\""))
        assertTrue(ProtonPlan.certificateBody("PEM", "RahVPN").contains("\"Mode\":\"persistent\""))
        assertTrue(ProtonPlan.errorText(8002).contains("درست نیست"))
        assertTrue(ProtonPlan.errorText(9001).contains("کپچا"))
        assertTrue(ProtonPlan.errorText(5003).contains("قدیمی"))
    }

    @Test fun expandHashAndBcryptSalt() {
        assertTrue(hex(ProtonPlan.expandHash("rah".toByteArray())).startsWith("28d89ab11d3d21cd"))
        assertEquals(256, ProtonPlan.expandHash(ByteArray(0)).size)
        assertEquals("......................", ProtonPlan.bcryptSaltEncode(ByteArray(16)))
        assertEquals(22, ProtonPlan.bcryptSaltEncode(ByteArray(16) { it.toByte() }).length)
    }

    @Test fun ed25519VectorAndWgDerivation() {
        val seed = unhex("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60")
        assertEquals("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a",
            hex(ProtonPlan.edPublicKey(seed)))
        assertEquals("MHyDhk8oM8tCei7xwAoBPP3/J2jZgMCjpSDwBpBN6U8=", ProtonPlan.wgPrivateKey(seed))
        assertTrue(ProtonPlan.publicKeyPem(seed).startsWith("-----BEGIN PUBLIC KEY-----\nMCowBQYDK2VwAyEA"))
    }

    @Test fun srpProofsDeterministicAndPasswordBound() {
        val enc = Base64.getEncoder()
        val info = ProtonPlan.parseAuthInfo(
            "{\"Code\":1000,\"Version\":4,\"Username\":\"canon\",\"Salt\":\"" + enc.encodeToString(ByteArray(10)) +
                "\",\"SRPSession\":\"sess\",\"ServerEphemeral\":\"" +
                enc.encodeToString(ByteArray(256) { (it % 251).toByte() }) +
                "\",\"Modulus\":\"-----BEGIN PGP SIGNED MESSAGE-----\\nHash: SHA256\\n\\n" +
                enc.encodeToString(ByteArray(256) { (255 - it % 251).toByte() }) +
                "\\n-----BEGIN PGP SIGNATURE-----\\nx\\n-----END PGP SIGNATURE-----\"}", "typed")
        assertTrue(info.ok); assertEquals("canon", info.username)
        val secret = ByteArray(32) { (it + 1).toByte() }
        val p1 = ProtonPlan.generateProofs(info, "password", secret)!!
        val p2 = ProtonPlan.generateProofs(info, "password", secret)!!
        assertEquals(256, Base64.getDecoder().decode(p1.clientEphemeral).size)
        assertEquals(256, Base64.getDecoder().decode(p1.clientProof).size)
        assertEquals(p1.clientProof, p2.clientProof)
        assertEquals(p1.expectedServerProof, p2.expectedServerProof)
        assertFalse(p1.clientProof == ProtonPlan.generateProofs(info, "wrong", secret)!!.clientProof)
        assertEquals(9001, ProtonPlan.parseAuthInfo("{\"Code\":9001}", "u").error)
    }

    @Test fun sessionAndStored() {
        val sess = ProtonPlan.parseSession(
            "{\"Code\":1000,\"UID\":\"uid1\",\"AccessToken\":\"at\",\"RefreshToken\":\"rt\",\"ServerProof\":\"sp\",\"2FA\":{\"Enabled\":1}}")
        assertTrue(sess.ok); assertTrue(sess.needTwoFa); assertFalse(sess.needFido)
        assertEquals(8002, ProtonPlan.parseSession("{\"Code\":8002}").error)
        val stored = ProtonPlan.Stored("u", "uid1", "at", "rt", "seed", 0)
        assertEquals("uid1", ProtonPlan.parseStored(ProtonPlan.storedText(stored))!!.uid)
        assertFalse(ProtonPlan.storedText(stored).lowercase().contains("pass"))
    }

    @Test fun logicalsFreeTierAndConfigParses() {
        val pub = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8="
        val json = "{\"Code\":1000,\"LogicalServers\":[" +
            "{\"Name\":\"NL-FREE#1\",\"ExitCountry\":\"NL\",\"Tier\":0,\"Status\":1,\"Load\":40,\"Score\":2.5,\"Servers\":[{\"Domain\":\"nl-free-01.protonvpn.net\",\"X25519PublicKey\":\"$pub\",\"Status\":1}]}," +
            "{\"Name\":\"US-FREE#1\",\"ExitCountry\":\"US\",\"Tier\":0,\"Status\":1,\"Load\":80,\"Score\":1.5,\"Servers\":[{\"Domain\":\"us-free-01.protonvpn.net\",\"X25519PublicKey\":\"$pub\",\"Status\":1}]}," +
            "{\"Name\":\"CH-PLUS#1\",\"ExitCountry\":\"CH\",\"Tier\":2,\"Status\":1,\"Load\":10,\"Score\":0.5,\"Servers\":[{\"Domain\":\"ch-plus-01.protonvpn.net\",\"X25519PublicKey\":\"$pub\",\"Status\":1}]}," +
            "{\"Name\":\"DE-DOWN#1\",\"ExitCountry\":\"DE\",\"Tier\":0,\"Status\":0,\"Load\":0,\"Score\":0.1,\"Servers\":[{\"Domain\":\"de.protonvpn.net\",\"X25519PublicKey\":\"$pub\",\"Status\":1}]}]}"
        val picks = ProtonPlan.picks(ProtonPlan.parseLogicals(json), 0)
        assertEquals(2, picks.size); assertEquals("US", picks[0].exitCountry)
        val seed = unhex("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60")
        val imps = ProtonPlan.imports(picks, ProtonPlan.wgPrivateKey(seed), 1234, 9999)
        assertEquals(2, imps.size)
        assertTrue(imps[0].name.startsWith("proton-api-US-"))
        assertTrue(WgConfigPlan.parse(imps[0].text, WgConfigPlan.Source.Proton, imps[0].name, imps[0].country).ok)
        assertTrue(imps[0].text.contains("Address = 10.2.0.2/32"))
        assertTrue(imps[0].text.contains("Endpoint = us-free-01.protonvpn.net:51820"))
    }

    @Test fun signupSite() {
        assertEquals(OfficialSitePlan.Site.ProtonSignup, OfficialSitePlan.Site.of("proton-signup"))
        assertEquals("https://account.protonvpn.com/signup", OfficialSitePlan.Site.ProtonSignup.startUrl)
        assertEquals(null, OfficialSitePlan.Site.ProtonSignup.source)
        assertTrue(OfficialSitePlan.allowed(OfficialSitePlan.Site.ProtonSignup, "https://account.protonvpn.com/signup"))
        assertFalse(OfficialSitePlan.allowed(OfficialSitePlan.Site.ProtonSignup, "https://evil.example/signup"))
    }
}
