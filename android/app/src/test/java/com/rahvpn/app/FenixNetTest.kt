package com.rahvpn.app

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/** FenixNet pure parts: pending sign-in, URL building, account store roundtrip (in-memory fake). */
class FenixNetTest {
    private class MemStore : KeyValueStore {
        val m = HashMap<String, String>()
        val corrupt = HashSet<String>() // debug 5b: exists but unreadable (SecureStore decrypt failure)
        override fun put(key: String, value: String) { m[key] = value }
        override fun get(key: String): String? = if (key in corrupt) null else m[key]
        override fun remove(key: String) { m.remove(key); corrupt.remove(key) }
        override fun isCorrupt(key: String): Boolean = key in corrupt
    }

    @Test fun pendingRoundtrip() {
        val p = FenixNet.Pending("abc123", "verifier-xyz", 1_700_000_000)
        val back = FenixNet.parsePending(FenixNet.pendingText(p))!!
        assertEquals("abc123", back.state); assertEquals("verifier-xyz", back.verifier)
        assertEquals(1_700_000_000L, back.atSec)
        assertNull(FenixNet.parsePending(null)); assertNull(FenixNet.parsePending(""))
        assertNull(FenixNet.parsePending("only-one-field"))
        assertNull(FenixNet.parsePending("a\tb\tnotanumber"))
        assertNull(FenixNet.parsePending("\tverifier\t123"))
    }

    @Test fun pendingFreshWindow() {
        val p = FenixNet.Pending("s", "v", 1000)
        assertTrue(FenixNet.pendingFresh(p, 1000))
        assertTrue(FenixNet.pendingFresh(p, 1000 + FenixPlan.SIGN_IN_TIMEOUT_SEC))       // exactly 15 min: still ok
        assertFalse(FenixNet.pendingFresh(p, 1000 + FenixPlan.SIGN_IN_TIMEOUT_SEC + 1))  // past the owner's window
        assertFalse(FenixNet.pendingFresh(p, 999))                                      // clock before start
        assertEquals(15L * 60, FenixPlan.SIGN_IN_TIMEOUT_SEC)
    }

    @Test fun newPendingIsRandomAndWellFormed() {
        val a = FenixNet.newPending(42); val b = FenixNet.newPending(42)
        assertEquals(42L, a.atSec)
        assertEquals(32, a.state.length)          // 16 random bytes as hex
        assertEquals(43, a.verifier.length)       // 32 random bytes base64url (PKCE)
        assertNotEquals(a.state, b.state); assertNotEquals(a.verifier, b.verifier)
    }

    @Test fun signInUrlBuilding() {
        val p = FenixNet.Pending("state42", "verifier42", 0)
        val url = FenixNet.authUrlFor(p)
        assertTrue(url, url.startsWith(FenixPlan.AUTHORIZE_URL + "?"))
        assertTrue(url, url.contains("client_id=" + FenixPlan.CLIENT_ID))
        assertTrue(url, url.contains("response_type=code"))
        assertTrue(url, url.contains("access_type=offline"))
        assertTrue(url, url.contains("state=state42"))
        // PKCE S256: the challenge, never the verifier itself, goes in the URL
        assertTrue(url, url.contains("code_challenge=" + FenixPlan.challenge("verifier42")))
        assertTrue(url, url.contains("code_challenge_method=S256"))
        assertFalse(url, url.contains("verifier42"))
        // scope and redirect are percent-encoded
        assertTrue(url, url.contains("scope=profile%20https%3A%2F%2Fidentity.mozilla.com%2Fapps%2Fvpn"))
        assertTrue(url, url.contains("redirect_uri=https%3A%2F%2Faccounts.firefox.com%2Foauth%2Fsuccess%2F" + FenixPlan.CLIENT_ID))
    }

    @Test fun accountsStoreRoundtrip() {
        val store = MemStore()
        assertTrue(FenixNet.loadAccounts(store).list.isEmpty())
        assertNull(FenixNet.loadAccounts(store).active)

        val acc = FenixPlan.Accounts()
        val tok = FenixPlan.Tokens("access-1", "refresh-1", FenixPlan.CLIENT_ID, 1_800_000_000)
        val acct = FenixPlan.upsert(acc, "user@example.com", tok)
        acct.quotaLimit = 10737418240; acct.quotaRemaining = 5368709120; acct.quotaAt = 1_700_000_000
        FenixNet.saveAccounts(store, acc)

        val back = FenixNet.loadAccounts(store)
        assertEquals(1, back.list.size)
        assertEquals("user@example.com", back.active!!.label)
        assertEquals(acct.id, back.active!!.id)
        assertEquals("access-1", back.active!!.tok.access)
        assertEquals("refresh-1", back.active!!.tok.refresh)
        assertEquals(1_800_000_000L, back.active!!.tok.exp)
        assertEquals(10737418240L, back.active!!.quotaLimit)
        assertEquals(5368709120L, back.active!!.quotaRemaining)
        assertEquals("5 گیگابایت از 10 گیگابایت مانده", back.active!!.quotaLine)
    }

    @Test fun accountsStoreEmptyRemovesAndGarbageReadsEmpty() {
        val store = MemStore()
        val acc = FenixPlan.Accounts()
        FenixPlan.upsert(acc, "a@example.com", FenixPlan.Tokens("x", "y", FenixPlan.CLIENT_ID, 1))
        FenixNet.saveAccounts(store, acc)
        assertTrue(store.m.isNotEmpty())
        FenixNet.saveAccounts(store, FenixPlan.Accounts())   // last account removed: blob deleted
        assertTrue(store.m.isEmpty())
        assertTrue(FenixNet.loadAccounts(store).list.isEmpty())

        store.put("fenix.accounts", "not json at all {{{")
        assertTrue(FenixNet.loadAccounts(store).list.isEmpty())   // corrupt store = signed out, not a crash
        assertTrue(FenixNet.lastStoreError != null)               // debug 5b: corrupt != absent, surfaced
    }

    @Test fun corruptAccountsStoreNotOverwritten() {
        val store = MemStore()
        store.put("fenix.accounts", "not json at all {{{")
        val acc = FenixPlan.Accounts()
        FenixPlan.upsert(acc, "new@example.com", FenixPlan.Tokens("x", "y", FenixPlan.CLIENT_ID, 1))
        assertFalse(FenixNet.saveAccounts(store, acc))            // debug 5b: never merge-over a corrupt store
        assertEquals("not json at all {{{", store.m["fenix.accounts"]) // untouched
        assertTrue(FenixNet.lastStoreError != null)
        // unreadable (decrypt-failed) value: same, even though get() reads null like absent
        val store2 = MemStore(); store2.m["fenix.accounts"] = "enc:broken"; store2.corrupt.add("fenix.accounts")
        assertTrue(FenixNet.loadAccounts(store2).list.isEmpty())
        assertTrue(FenixNet.lastStoreError != null)
        assertFalse(FenixNet.saveAccounts(store2, acc))
        assertEquals("enc:broken", store2.m["fenix.accounts"])
        // absent store: no error, save works
        val store3 = MemStore()
        assertTrue(FenixNet.loadAccounts(store3).list.isEmpty()); assertNull(FenixNet.lastStoreError)
        assertTrue(FenixNet.saveAccounts(store3, acc)); assertNull(FenixNet.lastStoreError)
    }

    @Test fun headerLookupIsCaseInsensitive() {
        val h = mapOf("x-quota-limit" to "100", "X-Quota-Remaining" to "40")
        assertEquals("100", FenixNet.header(h, "X-Quota-Limit"))
        assertEquals("40", FenixNet.header(h, "x-quota-remaining"))
        assertNull(FenixNet.header(h, "X-Quota-Used"))
        assertNull(FenixNet.header(emptyMap(), "X-Quota-Limit"))
    }

    @Test fun portMatchesPlan() {
        assertEquals(FenixPlan.PORT, FenixNet.PORT)
        assertEquals(10884, FenixNet.PORT)
    }
}
