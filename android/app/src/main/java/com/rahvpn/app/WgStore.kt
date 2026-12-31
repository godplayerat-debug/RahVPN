package com.rahvpn.app

import android.content.Context

/**
 * Storage for Windscribe / Proton VPN / «کانفیگ رایگان» WireGuard configs (pure parsing, ranking
 * and xray shapes live in [WgConfigPlan]).
 *
 * Sign-in routes: Proton (and paid Windscribe) sign in on the provider's OFFICIAL site
 * ([signInUrl] — opened inside RahVPN by the UI) and the downloaded configs land here.
 * Windscribe free/paid also signs in inside RahVPN like the official app (owner 2026-12-31,
 * WindsNet): the built WireGuard configs land here via [saveImportsDetailed] and the OpenVPN
 * fallback via [saveOvpnImports]. No account password is ever stored anywhere.
 *
 * Configs contain private keys, so the raw import texts are kept in [SecureStore]
 * (AndroidKeyStore AES-GCM), one blob per source. Only configs that [WgConfigPlan.parse]
 * accepts are stored; the return value says how many usable configs are now stored, so the UI
 * can warn when an import/fetch produced none.
 *
 * All calls are synchronous disk work; safe from any thread, no network here.
 */
object WgStore {
    /** Corrupt/unreadable store is not "no configs" (Windows LastStoreError parity). */
    @Volatile var lastStoreError: String? = null
        private set
    private fun key(source: WgConfigPlan.Source) = "wg." + source.id + ".imports"
    private fun nowSec() = System.currentTimeMillis() / 1000

    /** Official sign-in page for this source (null for free configs: manual import only). */
    fun signInUrl(source: WgConfigPlan.Source): String? = source.officialSite

    // ── save / load ──
    /**
     * Replace the stored set for [source] with this fetch/import batch (the official-site fetch
     * semantics: providers rotate country configs together, so the new batch supersedes the old).
     * Returns how many usable configs are now stored (unusable texts are dropped, never repaired).
     */
    fun saveImports(ctx: Context, source: WgConfigPlan.Source, texts: List<String>): Int =
        saveImports(SecureStore(ctx), source, texts.map { WgConfigPlan.Import(it, fetchedAtSec = nowSec()) })

    /** [saveImports] with names/countries/times known from the fetch or file picker. */
    fun saveImportsDetailed(ctx: Context, source: WgConfigPlan.Source, imports: List<WgConfigPlan.Import>): Int =
        saveImports(SecureStore(ctx), source, imports)

    /**
     * Merge a batch into the stored set instead of replacing it (manual .conf import, one file at
     * a time): same server (same [WgConfigPlan.Config.id]) keeps the newest fetch, so a rotated
     * key replaces the old one. Returns how many usable configs are now stored.
     */
    fun addImports(ctx: Context, source: WgConfigPlan.Source, texts: List<String>): Int =
        addImports(SecureStore(ctx), source, texts.map { WgConfigPlan.Import(it, fetchedAtSec = nowSec()) })

    fun addImportsDetailed(ctx: Context, source: WgConfigPlan.Source, imports: List<WgConfigPlan.Import>): Int =
        addImports(SecureStore(ctx), source, imports)

    // ── OpenVPN config store (same encrypted blob format, separate key per source) ──
    private fun ovpnKey(source: WgConfigPlan.Source) = "wg." + source.id + ".ovpn"
    fun addOvpn(ctx: Context, source: WgConfigPlan.Source, imp: WgConfigPlan.Import): Int {
        val parsed = WgConfigPlan.parseOvpn(imp.text, imp.name) ?: return -1
        val store = SecureStore(ctx)
        val old = decodeImportsOrNull(store.get(ovpnKey(source))) ?: emptyList()
        val list = old.filter { WgConfigPlan.parseOvpn(it.text, it.name)?.id != parsed.id } + imp
        store.put(ovpnKey(source), encodeImports(list))
        return list.size
    }
    fun ovpnCount(ctx: Context, source: WgConfigPlan.Source): Int =
        (decodeImportsOrNull(SecureStore(ctx).get(ovpnKey(source))) ?: emptyList()).size

    /** Stored OpenVPN imports for [source] (only ones that still parse as OpenVPN). */
    fun ovpnImports(ctx: Context, source: WgConfigPlan.Source): List<WgConfigPlan.Import> =
        ovpnImports(SecureStore(ctx), source)

    fun ovpnImports(store: KeyValueStore, source: WgConfigPlan.Source): List<WgConfigPlan.Import> =
        (decodeImportsOrNull(store.get(ovpnKey(source))) ?: emptyList())
            .filter { WgConfigPlan.parseOvpn(it.text, it.name) != null }

    /**
     * Replace the OpenVPN set with a fresh fetch batch (Windscribe ServerConfigs sync semantics,
     * like [saveImports] for WireGuard). Returns how many usable configs are now stored; -2 =
     * the existing store is corrupt and was left untouched (debug 5b), -1 = batch had none usable
     * and the old set was kept (a failed fetch must not erase a working fallback).
     */
    fun saveOvpnImports(ctx: Context, source: WgConfigPlan.Source, imports: List<WgConfigPlan.Import>): Int =
        saveOvpnImports(SecureStore(ctx), source, imports)

    fun saveOvpnImports(store: KeyValueStore, source: WgConfigPlan.Source, imports: List<WgConfigPlan.Import>): Int {
        if (store.isCorrupt(ovpnKey(source)) || decodeImportsOrNull(store.get(ovpnKey(source))) == null) {
            lastStoreError = "ذخیره‌گاه کانفیگ خوانا نیست؛ دست نخورد"; return -2
        }
        val usable = imports.filter { WgConfigPlan.parseOvpn(it.text, it.name) != null }
            .distinctBy { WgConfigPlan.parseOvpn(it.text, it.name)!!.id }
        if (usable.isEmpty()) return -1
        lastStoreError = null
        store.put(ovpnKey(source), encodeImports(usable))
        return usable.size
    }

    fun clearOvpn(ctx: Context, source: WgConfigPlan.Source) = SecureStore(ctx).remove(ovpnKey(source))

    /** Every usable stored config for [source], in stored order. Empty = nothing imported/fetched yet. */
    fun configs(ctx: Context, source: WgConfigPlan.Source): List<WgConfigPlan.Config> =
        configs(SecureStore(ctx), source)

    fun hasConfigs(ctx: Context, source: WgConfigPlan.Source): Boolean = configs(ctx, source).isNotEmpty()

    /** Forget every stored config for [source] (other sources untouched). */
    fun clear(ctx: Context, source: WgConfigPlan.Source) = clear(SecureStore(ctx), source)

    // ── country pick (persisted beside the method, like fenix.country / ghost.country) ──
    /** Saved pick for [source]: "" (auto), "FAST", or a country code. */
    fun country(ctx: Context, source: WgConfigPlan.Source): String =
        WgConfigPlan.normalizePick(App.prefs(ctx).getString(source.countryKey, null))

    fun setCountry(ctx: Context, source: WgConfigPlan.Source, pick: String?) {
        App.prefs(ctx).edit().putString(source.countryKey, WgConfigPlan.normalizePick(pick)).apply()
    }

    /** Countries actually present in the stored set (for the picker beside the method), sorted. */
    fun countries(ctx: Context, source: WgConfigPlan.Source): List<String> =
        WgConfigPlan.countries(configs(ctx, source))

    /**
     * The config to connect with: stored set ranked by the saved country pick
     * (expired and Iranian-exit configs out, a chosen country matched exactly — never silently
     * replaced). Null = nothing usable stored for that pick.
     */
    fun picked(ctx: Context, source: WgConfigPlan.Source): WgConfigPlan.Config? =
        picked(SecureStore(ctx), source, country(ctx, source), nowSec())

    /** True when the stored set is empty or any config is due a re-fetch/re-import. */
    fun refreshDue(ctx: Context, source: WgConfigPlan.Source): Boolean =
        WgConfigPlan.refreshDue(configs(ctx, source), nowSec())

    /**
     * Whole xray config for the picked config: SOCKS on [port] → WireGuard exit, dialed through
     * the intermediate method's SOCKS [uplinkPort] when > 0. Null = no usable picked config.
     * Contains the private key: hand it to the engine, never to a log.
     */
    fun xrayConfig(ctx: Context, source: WgConfigPlan.Source, port: Int, uplinkPort: Int = 0): String? =
        WgConfigPlan.xrayConfig(picked(ctx, source), port, uplinkPort)

    // ── store-level core (also what the unit tests drive with an in-memory fake) ──
    fun saveImports(store: KeyValueStore, source: WgConfigPlan.Source, imports: List<WgConfigPlan.Import>): Int {
        // debug 5b: corrupt/unreadable store is not absent; a replace must not erase it on a read error
        if (store.isCorrupt(key(source)) || decodeImportsOrNull(store.get(key(source))) == null) {
            lastStoreError = "ذخیره‌گاه کانفیگ خوانا نیست؛ دست نخورد"; return -2
        }
        lastStoreError = null
        val usable = usableImports(source, imports)
        if (usable.isEmpty()) store.remove(key(source)) else store.put(key(source), encodeImports(usable))
        return usable.size
    }

    fun addImports(store: KeyValueStore, source: WgConfigPlan.Source, imports: List<WgConfigPlan.Import>): Int {
        if (store.isCorrupt(key(source))) { lastStoreError = "ذخیره‌گاه کانفیگ خوانا نیست؛ دست نخورد"; return -2 } // debug 5b
        val old = decodeImportsOrNull(store.get(key(source)))
        if (old == null) { lastStoreError = "ذخیره‌گاه کانفیگ خوانا نیست؛ دست نخورد"; return -2 } // never merge-over a corrupt store
        lastStoreError = null
        val merged = mergeImports(source, old, imports)
        if (merged.isEmpty()) store.remove(key(source)) else store.put(key(source), encodeImports(merged))
        return merged.size
    }

    fun configs(store: KeyValueStore, source: WgConfigPlan.Source): List<WgConfigPlan.Config> {
        val raw = store.get(key(source))
        val decoded = decodeImportsOrNull(raw)
        lastStoreError = if (store.isCorrupt(key(source)) || decoded == null)
            "ذخیره‌گاه کانفیگ خوانا نیست؛ دست نخورد" else null // debug 5b: surface, corrupt != absent
        return WgConfigPlan.parseAll(decoded ?: emptyList(), source)
    }

    fun picked(store: KeyValueStore, source: WgConfigPlan.Source, pick: String?, nowSec: Long): WgConfigPlan.Config? =
        WgConfigPlan.pick(configs(store, source), pick, nowSec = nowSec)

    fun clear(store: KeyValueStore, source: WgConfigPlan.Source) = store.remove(key(source))

    /** Only the imports [WgConfigPlan.parse] accepts, duplicates by config id removed (newest fetch wins). */
    fun usableImports(source: WgConfigPlan.Source, imports: List<WgConfigPlan.Import>): List<WgConfigPlan.Import> {
        val byId = LinkedHashMap<String, WgConfigPlan.Import>()
        val fetched = HashMap<String, Long>()
        for (imp in imports) {
            val r = WgConfigPlan.parse(imp.text, source, imp.name, imp.country, imp.fetchedAtSec, imp.expiresAtSec)
            val c = r.config ?: continue
            if (!r.ok) continue
            val oldAt = fetched[c.id]
            if (oldAt == null || imp.fetchedAtSec >= oldAt) { byId[c.id] = imp; fetched[c.id] = imp.fetchedAtSec }
        }
        return byId.values.toList()
    }

    /** [old] + [new] merged with the same rule as [usableImports]: newest fetch of a server wins. */
    fun mergeImports(
        source: WgConfigPlan.Source,
        old: List<WgConfigPlan.Import>,
        new: List<WgConfigPlan.Import>
    ): List<WgConfigPlan.Import> = usableImports(source, old + new)

    // ── blob format (pure; length-prefixed so config text needs no escaping) ──
    // RAHWG1\n<count>\n then per import: name\tcountry\tfetchedAt\texpiresAt\ttextLength\n<text>\n
    fun encodeImports(imports: List<WgConfigPlan.Import>): String {
        val sb = StringBuilder("RAHWG1\n").append(imports.size).append('\n')
        for (imp in imports) {
            sb.append(clean(imp.name)).append('\t').append(clean(imp.country)).append('\t')
                .append(imp.fetchedAtSec).append('\t').append(imp.expiresAtSec).append('\t')
                .append(imp.text.length).append('\n').append(imp.text).append('\n')
        }
        return sb.toString()
    }

    /** Inverse of [encodeImports]; malformed reads as no imports, never a crash. */
    fun decodeImports(blob: String?): List<WgConfigPlan.Import> = decodeImportsOrNull(blob) ?: emptyList()

    /** Null = non-empty but corrupt (distinct from absent/empty); callers must not overwrite it. */
    fun decodeImportsOrNull(blob: String?): List<WgConfigPlan.Import>? {
        if (blob.isNullOrEmpty()) return emptyList()
        var pos = 0
        fun line(): String? {
            if (pos >= blob.length) return null
            val e = blob.indexOf('\n', pos)
            if (e < 0) return null
            val s = blob.substring(pos, e); pos = e + 1; return s
        }
        if (line() != "RAHWG1") return null
        val count = line()?.toIntOrNull() ?: return null
        if (count < 0 || count > 10000) return null
        val out = ArrayList<WgConfigPlan.Import>(count)
        repeat(count) {
            val head = line() ?: return null
            val f = head.split('\t')
            if (f.size != 5) return null
            val len = f[4].toIntOrNull() ?: return null
            if (len < 0 || pos + len > blob.length) return null
            val text = blob.substring(pos, pos + len); pos += len
            if (pos < blob.length && blob[pos] == '\n') pos++
            out.add(
                WgConfigPlan.Import(
                    text, f[0], f[1],
                    f[2].toLongOrNull() ?: 0, f[3].toLongOrNull() ?: 0
                )
            )
        }
        return out
    }

    private fun clean(v: String): String = v.replace('\t', ' ').replace('\n', ' ').replace('\r', ' ')
}
