package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** WgStore: blob roundtrip + save/configs/picked/clear over an in-memory fake store. */
class WgStoreTest {
    private class MemStore : KeyValueStore {
        val m = HashMap<String, String>()
        val corrupt = HashSet<String>() // debug 5b: exists but unreadable (SecureStore decrypt failure)
        override fun put(key: String, value: String) { m[key] = value }
        override fun get(key: String): String? = if (key in corrupt) null else m[key]
        override fun remove(key: String) { m.remove(key); corrupt.remove(key) }
        override fun isCorrupt(key: String): Boolean = key in corrupt
    }

    // Format-valid fake keys, never real (same convention as WgConfigPlanTest).
    private val priv = "A".repeat(43) + "="
    private val pub = "B".repeat(43) + "="
    private val pub2 = "C".repeat(43) + "="

    private fun conf(endpoint: String, publicKey: String = pub, privateKey: String = priv) = """
        [Interface]
        PrivateKey = $privateKey
        Address = 10.64.0.2/32
        DNS = 10.255.0.1
        [Peer]
        PublicKey = $publicKey
        AllowedIPs = 0.0.0.0/0, ::/0
        Endpoint = $endpoint
        PersistentKeepalive = 25
    """.trimIndent()

    private val deConf = conf("de-fra-001.example.net:51820")
    private val nlConf = conf("nl-ams-001.example.net:51820", publicKey = pub2)

    @Test fun officialSiteOnlySignIn() {
        assertEquals("https://windscribe.com", WgStore.signInUrl(WgConfigPlan.Source.Windscribe))
        assertEquals("https://protonvpn.com", WgStore.signInUrl(WgConfigPlan.Source.Proton))
        assertNull(WgStore.signInUrl(WgConfigPlan.Source.Free))   // manual import only, no account
    }

    @Test fun encodeDecodeRoundtrip() {
        val imports = listOf(
            WgConfigPlan.Import(deConf, "DE Frankfurt.conf", "DE", 1_700_000_000, 1_800_000_000),
            WgConfigPlan.Import(nlConf + "\n# trailing comment\twith tab\n", "nl", "", 0, 0),
            WgConfigPlan.Import("", "", "", 0, 0)
        )
        val back = WgStore.decodeImports(WgStore.encodeImports(imports))
        assertEquals(3, back.size)
        assertEquals(deConf, back[0].text)
        assertEquals("DE Frankfurt.conf", back[0].name); assertEquals("DE", back[0].country)
        assertEquals(1_700_000_000L, back[0].fetchedAtSec); assertEquals(1_800_000_000L, back[0].expiresAtSec)
        assertEquals(imports[1].text, back[1].text)               // tabs/newlines inside text survive
        assertEquals("", back[2].text)
        assertTrue(WgStore.decodeImports(WgStore.encodeImports(emptyList())).isEmpty())
    }

    @Test fun decodeGarbageIsEmpty() {
        assertTrue(WgStore.decodeImports(null).isEmpty())
        assertTrue(WgStore.decodeImports("").isEmpty())
        assertTrue(WgStore.decodeImports("RAHWG1").isEmpty())
        assertTrue(WgStore.decodeImports("RAHWG1\nnotanumber\n").isEmpty())
        assertTrue(WgStore.decodeImports("RAHWG1\n1\nname\tDE\t0\t0\t99999\nshort").isEmpty())  // length lies
        assertTrue(WgStore.decodeImports("OTHER\n0\n").isEmpty())
        assertTrue(WgStore.decodeImports("RAHWG1\n-1\n").isEmpty())
    }

    @Test fun saveConfigsPickedClear() {
        val store = MemStore()
        val src = WgConfigPlan.Source.Windscribe
        assertTrue(WgStore.configs(store, src).isEmpty())
        assertNull(WgStore.picked(store, src, "", 0))

        val saved = WgStore.saveImports(store, src, listOf(
            WgConfigPlan.Import(deConf, "de.conf", "", 1000, 0),
            WgConfigPlan.Import(nlConf, "nl.conf", "", 1000, 0),
            WgConfigPlan.Import("not a config", "junk.conf", "", 1000, 0)   // dropped, never repaired
        ))
        assertEquals(2, saved)
        val configs = WgStore.configs(store, src)
        assertEquals(2, configs.size)
        assertEquals(listOf("DE", "NL"), configs.map { it.country })
        assertEquals("de-fra-001.example.net", WgStore.picked(store, src, "", 2000)!!.endpointHost)
        assertEquals("nl-ams-001.example.net", WgStore.picked(store, src, "NL", 2000)!!.endpointHost)
        assertNull(WgStore.picked(store, src, "FR", 2000))       // chosen country never silently replaced

        // a fresh fetch replaces the whole set (providers rotate country configs together)
        assertEquals(1, WgStore.saveImports(store, src, listOf(WgConfigPlan.Import(nlConf, "nl.conf", "", 3000, 0))))
        assertEquals(listOf("NL"), WgStore.configs(store, src).map { it.country })

        // saving only junk clears the set and reports 0 usable
        assertEquals(0, WgStore.saveImports(store, src, listOf(WgConfigPlan.Import("junk"))))
        assertTrue(WgStore.configs(store, src).isEmpty())
        assertTrue(store.m.isEmpty())
    }

    @Test fun sourcesAreSeparateAndClearIsScoped() {
        val store = MemStore()
        WgStore.saveImports(store, WgConfigPlan.Source.Windscribe,
            listOf(WgConfigPlan.Import(deConf, "de.conf", "", 1000, 0)))
        WgStore.saveImports(store, WgConfigPlan.Source.Proton,
            listOf(WgConfigPlan.Import(nlConf, "nl.conf", "", 1000, 0)))
        assertEquals("DE", WgStore.configs(store, WgConfigPlan.Source.Windscribe).single().country)
        assertEquals("NL", WgStore.configs(store, WgConfigPlan.Source.Proton).single().country)
        assertTrue(WgStore.configs(store, WgConfigPlan.Source.Free).isEmpty())

        WgStore.clear(store, WgConfigPlan.Source.Windscribe)
        assertTrue(WgStore.configs(store, WgConfigPlan.Source.Windscribe).isEmpty())
        assertEquals(1, WgStore.configs(store, WgConfigPlan.Source.Proton).size)   // other source untouched
    }

    @Test fun addImportsMergesAndNewestWins() {
        val store = MemStore()
        val src = WgConfigPlan.Source.Free
        assertEquals(1, WgStore.addImports(store, src,
            listOf(WgConfigPlan.Import(deConf, "de.conf", "", 1000, 0))))
        // manual import of a second file keeps the first
        assertEquals(2, WgStore.addImports(store, src,
            listOf(WgConfigPlan.Import(nlConf, "nl.conf", "", 1000, 0))))
        // same server re-imported with a rotated private key: newest fetch replaces it
        val rotated = conf("de-fra-001.example.net:51820", privateKey = "D".repeat(43) + "=")
        assertEquals(2, WgStore.addImports(store, src,
            listOf(WgConfigPlan.Import(rotated, "de2.conf", "", 2000, 0))))
        val de = WgStore.configs(store, src).first { it.country == "DE" }
        assertEquals("D".repeat(43) + "=", de.privateKey)
        assertEquals(2000L, de.fetchedAtSec)
        // an older copy of the same server does not roll the key back
        assertEquals(2, WgStore.addImports(store, src,
            listOf(WgConfigPlan.Import(deConf, "de-old.conf", "", 500, 0))))
        assertEquals("D".repeat(43) + "=",
            WgStore.configs(store, src).first { it.country == "DE" }.privateKey)
    }

    @Test fun mergeImportsPure() {
        val src = WgConfigPlan.Source.Proton
        val merged = WgStore.mergeImports(src,
            listOf(WgConfigPlan.Import(deConf, "de", "", 100, 0)),
            listOf(WgConfigPlan.Import(deConf, "de-again", "", 200, 0),
                   WgConfigPlan.Import("junk", "junk", "", 200, 0)))
        assertEquals(1, merged.size)
        assertEquals(200L, merged[0].fetchedAtSec)
        assertTrue(WgStore.usableImports(src, listOf(WgConfigPlan.Import("junk"))).isEmpty())
    }

    @Test fun pickedSkipsExpiredAndIranian() {
        val store = MemStore()
        val src = WgConfigPlan.Source.Proton
        val irConf = conf("ir-teh-001.example.net:51820", publicKey = pub2)
        WgStore.saveImports(store, src, listOf(
            WgConfigPlan.Import(deConf, "de.conf", "DE", 1000, 5000),   // expires at 5000
            WgConfigPlan.Import(irConf, "ir.conf", "IR", 1000, 0)       // Iranian exit is no exit
        ))
        assertEquals("DE", WgStore.picked(store, src, "", 4000)!!.country)
        assertNull(WgStore.picked(store, src, "", 6000))                // DE expired, IR never picked
    }

    @Test fun corruptStoreNotOverwritten() {
        val store = MemStore(); val src = WgConfigPlan.Source.Proton
        store.put("wg.proton.imports", "RAHWG1\nnot-a-count\n")
        assertNull(WgStore.decodeImportsOrNull(store.get("wg.proton.imports")))
        assertEquals(-2, WgStore.addImports(store, src, listOf(WgConfigPlan.Import(deConf, "de.conf", "DE", 100, 0))))
        assertEquals("RAHWG1\nnot-a-count\n", store.get("wg.proton.imports")) // untouched
        assertTrue(WgStore.lastStoreError != null)
        assertEquals(emptyList<WgConfigPlan.Import>(), WgStore.decodeImportsOrNull(null))
        assertEquals(emptyList<WgConfigPlan.Import>(), WgStore.decodeImportsOrNull(""))
    }

    @Test fun unreadableStoreNotOverwrittenBySaveOrAdd() {
        // debug 5b: SecureStore decrypt failure reads null like absent, but isCorrupt says otherwise
        val store = MemStore(); val src = WgConfigPlan.Source.Proton
        store.m["wg.proton.imports"] = "enc:broken"; store.corrupt.add("wg.proton.imports")
        assertEquals(-2, WgStore.addImports(store, src, listOf(WgConfigPlan.Import(deConf, "de.conf", "DE", 100, 0))))
        assertEquals("enc:broken", store.m["wg.proton.imports"])
        assertEquals(-2, WgStore.saveImports(store, src, listOf(WgConfigPlan.Import(deConf, "de.conf", "DE", 100, 0))))
        assertEquals("enc:broken", store.m["wg.proton.imports"]) // replace must not erase it either
        assertTrue(WgStore.configs(store, src).isEmpty()); assertTrue(WgStore.lastStoreError != null)
        // corrupt blob (readable but malformed): saveImports replace is blocked too
        val store2 = MemStore(); store2.put("wg.proton.imports", "RAHWG1\nnot-a-count\n")
        assertEquals(-2, WgStore.saveImports(store2, src, listOf(WgConfigPlan.Import(deConf, "de.conf", "DE", 100, 0))))
        assertEquals("RAHWG1\nnot-a-count\n", store2.get("wg.proton.imports"))
    }
}
