package com.rahvpn.app

import android.content.Context
import java.io.File
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.security.SecureRandom

/**
 * «مرورگرها» (owner item 3): profile persistence on Android. One strict line per profile
 * (BrowserPlan.serialize) in filesDir/browsers/profiles.txt. Identity is the WebView data directory of the
 * dedicated :browser process (setDataDirectorySuffix(profile id) → app_webview_<id> plus its cache dir),
 * deleted whole with the profile. A corrupt/tampered line is dropped with its reason, never repaired into a
 * different method.
 */
object BrowserStore {
    private fun dir(ctx: Context) = File(ctx.filesDir, "browsers").apply { mkdirs() }
    private fun file(ctx: Context) = File(dir(ctx), "profiles.txt")

    /** WebView identity directories of one profile (data + cache), relative to the app data dir. */
    fun identityDirs(ctx: Context, p: BrowserProfile): List<File> {
        val base = ctx.filesDir.parentFile ?: ctx.filesDir
        return listOf(File(base, "app_webview_" + p.id), File(ctx.cacheDir, "WebView_" + p.id),
            File(base, "cache/WebView_" + p.id))
    }

    fun load(ctx: Context): Pair<List<BrowserProfile>, List<String>> {
        val problems = ArrayList<String>()
        val list = ArrayList<BrowserProfile>()
        try {
            val f = file(ctx)
            if (!f.exists()) return list to problems
            for (line in f.readLines(Charsets.UTF_8)) {
                if (line.isBlank()) continue
                val (p, why) = BrowserPlan.tryParse(line)
                if (p == null) problems.add(why)
                else if (list.any { it.id == p.id }) problems.add("پروفایل تکراری کنار گذاشته شد: " + p.name)
                else list.add(p)
            }
        } catch (e: Exception) {
            problems.add("خواندن پروفایل‌های مرورگر نشد: " + e.javaClass.simpleName)
        }
        return list to problems
    }

    private fun save(ctx: Context, list: List<BrowserProfile>) {
        val tmp = File(dir(ctx), "profiles.txt.tmp")
        tmp.writeText(list.mapNotNull { BrowserPlan.serialize(it) }.joinToString("\n") + "\n", Charsets.UTF_8)
        if (!tmp.renameTo(file(ctx))) { file(ctx).writeText(tmp.readText(Charsets.UTF_8), Charsets.UTF_8); tmp.delete() }
    }

    private fun hex(bytes: Int): String {
        val b = ByteArray(bytes); SecureRandom().nextBytes(b)
        return b.joinToString("") { "%02x".format(it) }
    }

    /** Create a profile: fresh random id + fingerprint seed, method/country locked from now on. */
    fun create(ctx: Context, name: String, method: String, country: String): Pair<BrowserProfile?, String> {
        val (list, problems) = load(ctx)
        if (BrowserPlan.storeWriteBlocked(problems)) // debug 5b: corrupt store is not absent; never rewrite it away
            return null to (problems.joinToString("\n") +
                "\nساخت مرورگر تازه تا روشن شدن ذخیره‌گاه پروفایل‌ها انجام نمی‌شود (فایل دست نخورد)")
        val now = System.currentTimeMillis() / 1000
        repeat(8) {
            val (p, why) = BrowserPlan.tryCreate(hex(8), name, method, country, hex(16), now)
            if (p == null) return null to why
            if (list.any { it.id == p.id }) return@repeat
            return try {
                save(ctx, list + p)
                p to ""
            } catch (e: Exception) {
                null to ("ذخیرهٔ پروفایل نشد: " + e.javaClass.simpleName)
            }
        }
        return null to "شناسهٔ یکتا برای مرورگر ساخته نشد؛ دوباره تلاش کنید"
    }

    fun changeMethod(ctx: Context, p: BrowserProfile, method: String): Pair<Boolean, String> {
        val (list, problems) = load(ctx)
        if (BrowserPlan.storeWriteBlocked(problems)) return false to problems.joinToString("\n")
        val cc = if (BrowserPlan.countryLockable(method)) p.country else ""
        val (changed, why) = BrowserPlan.tryCreate(p.id, p.name, method, cc, p.seed, p.createdUnix)
        if (changed == null) return false to why
        if (list.none { it.id == p.id }) return false to "پروفایل پیدا نشد"
        return try { save(ctx, list.map { if (it.id == p.id) changed else it }); true to "" }
        catch (e: Exception) { false to ("ذخیره نشد: " + e.javaClass.simpleName) }
    }
    /**
     * Delete a profile and its whole identity. The caller closes its browser/engine first
     * (BrowserPlan.deleteSteps order); a directory that cannot be deleted is reported, not hidden.
     */
    fun delete(ctx: Context, p: BrowserProfile): Pair<Boolean, String> {
        val (list, problems) = load(ctx)
        if (BrowserPlan.storeWriteBlocked(problems)) // debug 5b: deleting would rewrite away the corrupt lines too
            return false to (problems.joinToString("\n") +
                "\nحذف تا روشن شدن ذخیره‌گاه پروفایل‌ها انجام نمی‌شود (فایل دست نخورد)")
        try {
            save(ctx, list.filter { it.id != p.id })
        } catch (e: Exception) {
            return false to ("حذف پروفایل از فهرست نشد: " + e.javaClass.simpleName)
        }
        var ok = true
        for (d in identityDirs(ctx, p)) {
            try { if (d.exists() && !d.deleteRecursively()) ok = false } catch (_: Exception) { ok = false }
        }
        // engine identity of this profile (aether/tor config dirs named browser-<id>-*)
        try {
            File(ctx.filesDir, "id").listFiles()
                ?.filter { it.name.startsWith("browser-" + p.id) }
                ?.forEach { if (!it.deleteRecursively()) ok = false }
        } catch (_: Exception) { ok = false }
        return if (ok) true to ""
        else false to "پروفایل حذف شد ولی بخشی از هویتش پاک نشد؛ مرورگرش را ببندید و دوباره حذف کنید"
    }

    /** First free loopback port for a browser engine (10901+, never reserved; neighbours free too). 0 = none. */
    fun allocatePort(): Int {
        var port = 10901
        while (port < 11000) {
            if (BrowserPlan.portUsable(port) && free(port) && free(port + 1) && free(port + 10) && free(port + 13))
                return port
            port += 20
        }
        return 0
    }

    private fun free(port: Int): Boolean = try {
        ServerSocket().use { it.bind(InetSocketAddress("127.0.0.1", port)); true }
    } catch (_: Exception) { false }

    /** Is the locked method's account/config ready? (Only the open button greys, with the reason.) */
    fun methodConfigured(ctx: Context, p: BrowserProfile): Boolean = when (p.method) {
        "fenix" -> try { FenixNet.signedIn(ctx) } catch (_: Exception) { false }
        "ghost" -> try { GhostNet.signedIn(ctx) } catch (_: Exception) { false }
        "windscribe" -> try { WgStore.configs(ctx, WgConfigPlan.Source.Windscribe).isNotEmpty() } catch (_: Exception) { false }
        "proton" -> try { WgStore.configs(ctx, WgConfigPlan.Source.Proton).isNotEmpty() } catch (_: Exception) { false }
        else -> true
    }

    /** Persian reason a profile cannot open right now ("" = ready to try). */
    fun notReadyReason(ctx: Context, p: BrowserProfile): String {
        val m = BrowserPlan.methodOf(p.method)
        return if (m != null && m.needsAccount && !methodConfigured(ctx, p))
            "برای روش «${m.title}» اول از تنظیمات همان روش وارد حساب شوید / کانفیگ را آماده کنید"
        else ""
    }
}
