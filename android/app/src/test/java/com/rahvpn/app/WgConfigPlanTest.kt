package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** 0.13.0 Windscribe/Proton/free WireGuard configs (WgConfigPlan.kt). Keys below are format-valid fakes, never real. */
class WgConfigPlanTest {
    private val priv = "A".repeat(43) + "="
    private val pub = "B".repeat(43) + "="
    private val pub2 = "C".repeat(43) + "="
    private val psk = "D".repeat(43) + "="

    private fun conf(
        endpoint: String = "de-fra-001.example.net:51820", allowed: String = "0.0.0.0/0, ::/0",
        address: String = "10.64.0.2/32", extraIface: String = "", extraPeer: String = "",
        privateKey: String = priv, publicKey: String = pub, head: String = ""
    ) = """
        $head
        [Interface]
        PrivateKey = $privateKey
        Address = $address
        DNS = 10.255.255.1
        $extraIface
        [Peer]
        PublicKey = $publicKey
        $extraPeer
        AllowedIPs = $allowed
        Endpoint = $endpoint
        PersistentKeepalive = 25
    """.trimIndent()

    private fun ok(text: String, source: WgConfigPlan.Source = WgConfigPlan.Source.Windscribe,
                   name: String = "", country: String = "", fetched: Long = 0, expires: Long = 0): WgConfigPlan.Config {
        val r = WgConfigPlan.parse(text, source, name, country, fetched, expires)
        assertEquals(r.problems.toString(), emptyList<String>(), r.problems)
        return r.config!!
    }

    @Test fun sourcesAreOfficialSiteOnly() {
        assertEquals("https://windscribe.com", WgConfigPlan.Source.Windscribe.officialSite)
        assertEquals("https://protonvpn.com", WgConfigPlan.Source.Proton.officialSite)
        assertNull(WgConfigPlan.Source.Free.officialSite)   // manual import only, no account
        assertEquals("windscribe.country", WgConfigPlan.Source.Windscribe.countryKey)
        assertEquals("proton.country", WgConfigPlan.Source.Proton.countryKey)
        assertEquals(WgConfigPlan.Source.Proton, WgConfigPlan.Source.of(" Proton "))
        assertEquals(WgConfigPlan.Source.Free, WgConfigPlan.Source.of("whatever"))
    }

    @Test fun looksOpenVpnDetect() {
        val ovpn = "client\ndev tun\nproto udp\nremote ca-free-4.protonvpn.udp.ovpn 1194\nauth-user-pass\n<ca>\nx\n</ca>\n"
        assertTrue(WgConfigPlan.looksOpenVpn(ovpn))
        assertFalse(WgConfigPlan.looksOpenVpn(conf()))
        assertFalse(WgConfigPlan.looksOpenVpn("client\n"))
        assertFalse(WgConfigPlan.looksOpenVpn(null))
        val oc = WgConfigPlan.parseOvpn(ovpn, "ca-free-4.protonvpn.udp.ovpn")!!
        assertEquals("ca-free-4.protonvpn.udp.ovpn", oc.remoteHost)
        assertEquals("udp", oc.proto); assertTrue(oc.authUserPass)
        assertEquals("tcp", WgConfigPlan.parseOvpn(ovpn.replace("proto udp", "proto tcp-client"))!!.proto)
        assertNull(WgConfigPlan.parseOvpn(conf()))
        assertTrue(WgConfigPlan.ovpnSummary(oc).contains("/udp"))
    }

    @Test fun parseWindscribeLike() {
        val c = ok(conf(extraIface = "MTU = 1280"), name = "Windscribe-DE-Frankfurt.conf", fetched = 1000)
        assertEquals("DE", c.country); assertEquals("Windscribe-DE-Frankfurt", c.name)
        assertEquals("de-fra-001.example.net", c.endpointHost); assertEquals(51820, c.endpointPort)
        assertEquals(listOf("10.64.0.2/32"), c.addresses); assertEquals(listOf("10.255.255.1"), c.dns)
        assertEquals(1280, c.mtu); assertEquals(25, c.peers[0].keepAliveSec); assertNull(c.peers[0].presharedKey)
        assertEquals(1000L, c.fetchedAtSec); assertEquals(0L, c.expiresAtSec)
    }

    @Test fun parseProtonLikeIpEndpointCountryFromFileName() {
        val text = conf(
            endpoint = "185.159.157.10:51820", address = "10.2.0.2/32",
            head = "# Key for RahVPN\n# Bouncing = 0\n# NetShield = 0\n# Moderate NAT = off"
        ).replace("DNS = 10.255.255.1", "DNS = 10.2.0.1")
        val c = ok(text, WgConfigPlan.Source.Proton, name = "wg-NL-FREE-1.conf")
        assertEquals("NL", c.country)   // endpoint is a bare IP: the file name carries the country
        assertEquals("185.159.157.10", c.endpointHost)
        // the fetch hint beats the file name, and a hint is normalized
        assertEquals("JP", ok(text, WgConfigPlan.Source.Proton, name = "wg-NL-FREE-1.conf", country = "jp").country)
    }

    @Test fun parseFreeWithPresharedAndV6() {
        val c = ok(
            conf(endpoint = "[2001:db8::1]:51820", address = "10.0.0.2/32, fd00::2/128",
                extraPeer = "PresharedKey = $psk"),
            WgConfigPlan.Source.Free, name = "my free config"
        )
        assertEquals("2001:db8::1", c.endpointHost); assertEquals(psk, c.peers[0].presharedKey)
        assertNull(c.country)   // nothing says where it exits: unknown, not guessed
    }

    @Test fun validationRefusesUnusable() {
        fun problems(text: String) = WgConfigPlan.parse(text, WgConfigPlan.Source.Free).problems
        assertFalse(WgConfigPlan.parse("", WgConfigPlan.Source.Free).ok)
        assertNull(WgConfigPlan.parse("hello", WgConfigPlan.Source.Free).config)
        assertTrue(problems(conf(privateKey = "short")).any { it.contains("PrivateKey") })
        assertTrue(problems(conf(publicKey = "B".repeat(44))).any { it.contains("PublicKey") })   // no '=' pad
        assertTrue(problems(conf(endpoint = "host.example.net:0")).any { it.contains("Endpoint") })
        assertTrue(problems(conf(endpoint = "host.example.net:99999")).any { it.contains("Endpoint") })
        assertTrue(problems(conf(endpoint = "bad_host!.example.net:51820")).any { it.contains("Endpoint") })
        assertTrue(problems(conf(address = "10.64.0.2")).any { it.contains("Address") })          // no prefix
        assertTrue(problems(conf(address = "999.64.0.2/32")).any { it.contains("Address") })
        assertTrue(problems(conf(extraIface = "MTU = 100")).any { it.contains("MTU") })
        assertTrue(problems(conf().replace("DNS = 10.255.255.1", "DNS = dns.example.net")).any { it.contains("DNS") })
        assertTrue(problems(conf() + "\n[Interface]\nPrivateKey = $priv\nAddress = 10.0.0.3/32")
            .any { it.contains("more than one") })
        assertTrue(problems(conf(extraIface = "PrivateKey = $priv")).any { it.contains("duplicate") })
        assertTrue(problems(conf(extraIface = "PostUp = rm -rf /")).any { it.contains("script key") })
        assertTrue(problems(conf() + "\n[Peer]\nPublicKey = $pub2\nAllowedIPs = 0.0.0.0/0\nEndpoint = nl-ams-001.example.net:51820")
            .any { it.contains("more than one [Peer]") })
        // unknown provider keys are ignored, section/key case does not matter, CRLF + BOM are fine
        val messy = "\uFEFF" + conf(extraIface = "Jc = 4\nJmin = 40").replace("[Interface]", "[interface]")
            .replace("PrivateKey", "privatekey").replace("\n", "\r\n")
        assertTrue(WgConfigPlan.parse(messy, WgConfigPlan.Source.Free).ok)
    }

    @Test fun splitTunnelIsRefused() {
        // not a full tunnel: traffic would leak outside the exit
        val split = WgConfigPlan.parse(conf(allowed = "10.0.0.0/8"), WgConfigPlan.Source.Free)
        assertFalse(split.ok); assertTrue(split.problems.any { it.contains("full tunnel") })
        // IPv6 interface address without ::/0 leaks IPv6 the same way
        val v6leak = WgConfigPlan.parse(conf(allowed = "0.0.0.0/0", address = "10.0.0.2/32, fd00::2/128"), WgConfigPlan.Source.Free)
        assertFalse(v6leak.ok); assertTrue(v6leak.problems.any { it.contains("::/0") })
        // IPv4-only interface needs no ::/0; odd spellings of the default route still count
        assertTrue(WgConfigPlan.parse(conf(allowed = "0.0.0.0/0"), WgConfigPlan.Source.Free).ok)
        assertTrue(WgConfigPlan.parse(conf(allowed = "0.0.0.0/00, 0:0:0:0:0:0:0:0/0",
            address = "10.0.0.2/32, fd00::2/128"), WgConfigPlan.Source.Free).ok)
    }

    @Test fun keysAndAddresses() {
        assertTrue(WgConfigPlan.isKey(priv)); assertFalse(WgConfigPlan.isKey(priv.dropLast(1)))
        assertFalse(WgConfigPlan.isKey("A".repeat(42) + "==")); assertFalse(WgConfigPlan.isKey("!".repeat(43) + "="))
        assertFalse(WgConfigPlan.isKey(null))
        assertTrue(WgConfigPlan.isIpv4("185.159.157.10")); assertFalse(WgConfigPlan.isIpv4("185.159.157.300"))
        assertFalse(WgConfigPlan.isIpv4("010.0.0.1")); assertTrue(WgConfigPlan.isIpv6("fd00::2"))
        assertTrue(WgConfigPlan.isIpv6("2001:db8:0:0:0:0:0:1")); assertFalse(WgConfigPlan.isIpv6("2001:db8:::1"))
        assertTrue(WgConfigPlan.isCidr("0.0.0.0/0")); assertTrue(WgConfigPlan.isCidr("::/0"))
        assertFalse(WgConfigPlan.isCidr("10.0.0.2/33")); assertFalse(WgConfigPlan.isCidr("fd00::2/129"))
        assertEquals("host.example.net" to 51820, WgConfigPlan.endpointOf("host.example.net:51820"))
        assertEquals("2001:db8::1" to 51820, WgConfigPlan.endpointOf("[2001:db8::1]:51820"))
        assertNull(WgConfigPlan.endpointOf("host.example.net")); assertNull(WgConfigPlan.endpointOf(":51820"))
    }

    @Test fun countryHeuristics() {
        assertEquals("GB", WgConfigPlan.countryCode("uk")); assertEquals("DE", WgConfigPlan.countryCode(" de "))
        assertNull(WgConfigPlan.countryCode("XX")); assertNull(WgConfigPlan.countryCode("DEU"))
        assertEquals("", WgConfigPlan.normalizePick("junk")); assertEquals("FAST", WgConfigPlan.normalizePick("fast"))
        assertEquals("GB", WgConfigPlan.normalizePick("UK"))
        // name: country name, city, upper-case code; a lower-case two-letter word is not a country
        assertEquals("DE", WgConfigPlan.countryOf("", "Germany-Frankfurt", emptyList(), "1.2.3.4"))
        assertEquals("NL", WgConfigPlan.countryOf("", "amsterdam-01", emptyList(), "1.2.3.4"))
        assertEquals("CH", WgConfigPlan.countryOf("", "wg-CH-2", emptyList(), "1.2.3.4"))
        assertNull(WgConfigPlan.countryOf("", "my-config", emptyList(), "1.2.3.4"))
        assertEquals("DE", WgConfigPlan.countryOf("", "MADE IN GERMANY", emptyList(), "1.2.3.4"))
        // endpoint host labels, TLD never read
        assertEquals("NL", WgConfigPlan.countryOf("", "", emptyList(), "nl-ams-001.example.net"))
        assertEquals("CH", WgConfigPlan.countryOf("", "", emptyList(), "zrh2.example.net"))
        assertNull(WgConfigPlan.countryOf("", "", emptyList(), "server.example.io"))
        assertNull(WgConfigPlan.countryOf("", "", emptyList(), "185.159.157.10"))
        // comment tag
        assertEquals("JP", WgConfigPlan.countryOf("", "", listOf("Country = JP"), "1.2.3.4"))
    }

    @Test fun pickFastestCountryAndNoSilentFallback() {
        val de = ok(conf(endpoint = "de-fra-001.example.net:51820"), name = "DE")
        val nl = ok(conf(endpoint = "nl-ams-001.example.net:51820", publicKey = pub2), name = "NL")
        val us = ok(conf(endpoint = "us-east-001.example.net:51820", publicKey = psk), name = "US")
        val all = listOf(de, nl, us)
        val rtt = mapOf(de.id to 180, nl.id to 90, us.id to 240)
        assertEquals(nl.id, WgConfigPlan.pick(all, "FAST", rtt)?.id)       // fastest measured
        assertEquals(nl.id, WgConfigPlan.pick(all, "", rtt)?.id)           // auto = fastest too
        assertEquals(de.id, WgConfigPlan.pick(all, "DE", rtt)?.id)         // chosen country, exactly it
        assertNull(WgConfigPlan.pick(all, "JP", rtt))                      // no JP config: never another country
        assertEquals(listOf(nl.id, de.id, us.id), WgConfigPlan.ranked(all, "FAST", rtt).map { it.id })
        // unmeasured configs rank after measured ones, in input order; a failed probe (-1) is unmeasured
        assertEquals(listOf(nl.id, de.id, us.id),
            WgConfigPlan.ranked(all, "FAST", mapOf(nl.id to 90, de.id to -1)).map { it.id })
        assertEquals(de.id, WgConfigPlan.pick(all, "FAST")?.id)            // nothing measured: input order
        assertEquals(listOf("DE", "NL", "US"), WgConfigPlan.countries(all))
    }

    @Test fun pickExcludesIranAndExpired() {
        val ir = ok(conf(endpoint = "ir-thr-001.example.net:51820"), name = "IR")
        val de = ok(conf(endpoint = "de-fra-001.example.net:51820", publicKey = pub2), name = "DE", expires = 2000)
        assertEquals(de.id, WgConfigPlan.pick(listOf(ir, de), "FAST", mapOf(ir.id to 10, de.id to 300), nowSec = 1000)?.id)
        assertNull(WgConfigPlan.pick(listOf(ir), "IR"))                     // an IR exit is no exit
        assertNull(WgConfigPlan.pick(listOf(de), "DE", nowSec = 2000))     // expired at its expiry second
        assertNotNull(WgConfigPlan.pick(listOf(de), "DE", nowSec = 1999))
    }

    @Test fun parseAllDedupesNewestWins() {
        val old = WgConfigPlan.Import(conf(), "DE-old", fetchedAtSec = 100)
        val rotated = WgConfigPlan.Import(conf(privateKey = pub), "DE-new", fetchedAtSec = 200)
        val broken = WgConfigPlan.Import(conf(endpoint = "bad"), "broken", fetchedAtSec = 300)
        val nl = WgConfigPlan.Import(conf(endpoint = "nl-ams-001.example.net:51820", publicKey = pub2), "NL", fetchedAtSec = 100)
        val all = WgConfigPlan.parseAll(listOf(old, broken, nl, rotated), WgConfigPlan.Source.Windscribe)
        assertEquals(2, all.size)
        assertEquals(pub, all.first { it.country == "DE" }.privateKey)     // same server, rotated key replaces
        assertEquals(listOf("DE", "NL"), WgConfigPlan.countries(all))
        // id is stable across a key rotation and carries no secret
        assertEquals(ok(conf()).id, ok(conf(privateKey = pub)).id)
        assertFalse(ok(conf()).id.contains(priv.take(8)))
    }

    @Test fun expiryAndRefreshDue() {
        val day = 86400L
        val expiring = ok(conf(head = "# Expires: 2027-01-31"), fetched = 1000)
        assertEquals(1801353600L, expiring.expiresAtSec)                   // 2027-01-31 00:00 UTC
        assertFalse(WgConfigPlan.expired(expiring, 1801353599L)); assertTrue(WgConfigPlan.expired(expiring, 1801353600L))
        assertFalse(WgConfigPlan.refreshDue(expiring, 1801353600L - day - 1))
        assertTrue(WgConfigPlan.refreshDue(expiring, 1801353600L - day))   // refresh a day ahead, not at death
        assertEquals(0L, WgConfigPlan.expiryOf(listOf("Expires: 2027-02-31")))   // no such date
        assertEquals(0L, WgConfigPlan.expiryOf(listOf("Created: 2027-01-31")))
        // no expiry: age decides; unknown age is due; a set is due when any member is (or it is empty)
        val fresh = ok(conf(), fetched = 1_000_000)
        assertFalse(WgConfigPlan.refreshDue(fresh, 1_000_000 + 29 * day))
        assertTrue(WgConfigPlan.refreshDue(fresh, 1_000_000 + 30 * day))
        assertTrue(WgConfigPlan.refreshDue(ok(conf()), 1_000_000))
        assertTrue(WgConfigPlan.refreshDue(emptyList(), 1_000_000))
        assertFalse(WgConfigPlan.refreshDue(listOf(fresh), 1_000_000 + day))
    }

    @Test fun redactRemovesEverySecret() {
        val text = conf(extraPeer = "PresharedKey = $psk") + "\nPassword = hunter2\n" +
            "{\"secretKey\":\"$priv\",\"preSharedKey\":\"$psk\",\"endpoint\":\"de-fra-001.example.net:51820\"}\n" +
            "GET https://example.net/config?token=abc123&country=DE\nbare key $pub in a line"
        val safe = WgConfigPlan.redact(text)
        for (secret in listOf(priv, pub, psk, "hunter2", "abc123")) assertFalse(secret, safe.contains(secret))
        assertTrue(safe.contains("PrivateKey = ***")); assertTrue(safe.contains("de-fra-001.example.net:51820"))
        assertTrue(safe.contains("country=DE"))
        assertEquals("", WgConfigPlan.redact(null))
        // a PrivateKey line is redacted by name, not only when the value happens to be key-shaped
        assertFalse(WgConfigPlan.redact("PrivateKey = notAKeyButStillSecret").contains("notAKeyButStillSecret"))
        val c = ok(conf(extraPeer = "PresharedKey = $psk"), name = "DE")
        val line = WgConfigPlan.summary(c)
        assertFalse(line.contains(priv)); assertFalse(line.contains(psk))
        assertTrue(line.startsWith("windscribe DE de-fra-001.example.net:51820"))
    }

    @Test fun xrayOutboundShape() {
        val c = ok(conf(extraPeer = "PresharedKey = $psk"), name = "DE")
        val out = WgConfigPlan.xrayOutbound(c, "windscribe")!!
        assertTrue(out.startsWith("{\"protocol\":\"wireguard\",\"tag\":\"windscribe\""))
        assertTrue(out.contains("\"secretKey\":\"$priv\""))
        assertTrue(out.contains("\"address\":[\"10.64.0.2/32\"]"))
        assertTrue(out.contains("\"publicKey\":\"$pub\"")); assertTrue(out.contains("\"preSharedKey\":\"$psk\""))
        assertTrue(out.contains("\"endpoint\":\"de-fra-001.example.net:51820\""))
        assertTrue(out.contains("\"keepAlive\":8")) // jitter floor; assertTrue(out.contains("\"mtu\":1280"))   // default MTU
        assertTrue(out.contains("\"noKernelTun\":true"))
        // no preshared key / explicit MTU / no keepalive in the config
        val plain = ok(conf(extraIface = "MTU = 1420").replace("PersistentKeepalive = 25", ""), name = "DE")
        val plainOut = WgConfigPlan.xrayOutbound(plain, "wg")!!
        assertFalse(plainOut.contains("preSharedKey")); assertTrue(plainOut.contains("\"mtu\":1420"))
        assertTrue(plainOut.contains("\"keepAlive\":8"))
        // stability: default jitter 8-12, engine fixed floor 8; manual fixed 1 allowed
        assertEquals(8, WgConfigPlan.keepAlive(0)); assertEquals(1, WgConfigPlan.keepAlive(25, 1))
        val zero = ok(conf().replace("PersistentKeepalive = 25", "PersistentKeepalive = 0"), name = "DE")
        assertTrue(WgConfigPlan.xrayOutbound(zero, "wg")!!.contains("\"keepAlive\":8"))
        // dialed through the intermediate method's SOCKS port
        val via = WgConfigPlan.xrayOutbound(c, "windscribe", uplinkPort = 10890)!!
        assertTrue(via.startsWith("{\"proxySettings\":{\"tag\":\"uplink\",\"transportLayer\":true},\"protocol\":\"wireguard\""))
        assertNull(WgConfigPlan.xrayOutbound(null, "wg"))
        val broken = WgConfigPlan.parse(conf(privateKey = "short"), WgConfigPlan.Source.Free).config
        assertNull(WgConfigPlan.xrayOutbound(broken, "wg"))
    }

    @Test fun xrayConfigEngineShape() {
        val c = ok(conf(), WgConfigPlan.Source.Proton, name = "NL")
        val cfg = WgConfigPlan.xrayConfig(c, 10891)!!
        assertTrue(cfg.contains("\"port\":10891")); assertTrue(cfg.contains("\"protocol\":\"socks\""))
        assertTrue(cfg.contains("\"servers\":[\"10.255.255.1\"]"))          // provider DNS
        assertTrue(cfg.contains("\"tag\":\"proton\""))
        assertFalse(cfg.contains("\"tag\": \"uplink\"") or contains("\"tag\":\"uplink\""))
        val via = WgConfigPlan.xrayConfig(c, 10891, uplinkPort = 10890)!!
        assertTrue(via.contains("\"tag\":\"uplink\"")); assertTrue(via.contains("\"port\":10890"))
        assertNull(WgConfigPlan.xrayConfig(c, 0)); assertNull(WgConfigPlan.xrayConfig(c, 10891, 10891))
        assertNull(WgConfigPlan.xrayConfig(null, 10891))
        // the whole engine config is log-safe only after redaction
        assertFalse(WgConfigPlan.redact(cfg).contains(priv))
    }
}
