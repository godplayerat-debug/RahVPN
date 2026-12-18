package com.rahvpn.app

import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageInstaller
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.provider.Settings
import java.io.File
import java.io.FileOutputStream
import java.security.MessageDigest

/**
 * 0.11.2a: Android in-app update — IO side of UpdatePlan.kt. check() (hourly with the remote check) → banner → user confirms
 * (changelog) → download(): cacheDir/update/<apk>, resumable (Range), through the winner's SOCKS when connected → sha256 + size →
 * getPackageArchiveInfo: package, versionCode > installed, same signing certificates → VPN stopped → PackageInstaller session; the
 * system asks the user to confirm. UpdateReceiver gets the result (failure → E605). Codes: E601 check, E602 no APK for this
 * device's ABIs, E603 download, E604 verification, E605 install. Needs REQUEST_INSTALL_PACKAGES + "install unknown apps" for us.
 */
object Updater {
    private const val RELEASES_API = "https://api.github.com/repos/godplayerat-debug/RahVPN/releases?per_page=30"
    @Volatile var offer: UpdatePlan.Pick? = null
    @Volatile var busy = false

    /** Background thread. Sets [offer] when a newer android release has an APK for this device. */
    fun check() {
        val json = try { Remote.getText(RELEASES_API, 20000) } catch (e: Exception) { report(TelCodes.UpdateCheck, e.javaClass.simpleName + ": " + e.message); return }
        val r = UpdatePlan.newest(UpdatePlan.parseReleases(json), VERSION) ?: run { offer = null; return }
        val p = UpdatePlan.pick(r, Build.SUPPORTED_ABIS.toList())
        if (p == null) { report(TelCodes.UpdateNoAsset, Build.SUPPORTED_ABIS.joinToString(",") + " " + r.version); offer = null; return }
        offer = p
    }

    /** Can we hand an APK to the installer? false → the caller opens [unknownSourcesIntent]. */
    fun canInstall(c: Context) = Build.VERSION.SDK_INT < 26 || c.packageManager.canRequestPackageInstalls()
    fun unknownSourcesIntent(c: Context) = Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + c.packageName))

    /** Background thread: download + verify + start the installer. Returns null when the system installer took over, else a short Persian error. */
    fun run(c: Context, p: UpdatePlan.Pick, progress: (Int) -> Unit): String? {
        if (busy) return null
        busy = true
        try {
            val a = p.asset
            if (a.size <= 0 || a.size > UpdatePlan.MAX_APK_BYTES) { report(TelCodes.UpdateVerify, "size ${a.size}"); return "فایل نسخهٔ جدید معتبر نیست" }
            val sums = UpdatePlan.sumsAsset(p.release)?.let { try { Remote.getText(it.url, 30000) } catch (_: Exception) { null } }
            val (expected, why) = UpdatePlan.expectedSha(a.sha256, UpdatePlan.fromSums(sums, a.name))
            if (expected == null) { report(TelCodes.UpdateVerify, why ?: "no sha"); return "فایل نسخهٔ جدید قابل بررسی نیست" }
            val dir = File(c.cacheDir, "update").apply { mkdirs() }
            dir.listFiles()?.filter { it.name != a.name }?.forEach { it.delete() }
            val f = File(dir, a.name)
            try { download(a.url, f, a.size, progress) } catch (e: Exception) { report(TelCodes.UpdateDownload, e.javaClass.simpleName + ": " + e.message); return "دانلود نسخهٔ جدید نشد" }
            val bad = UpdatePlan.verify(sha256(f), f.length(), expected, a.size)
            if (bad != null) { f.delete(); report(TelCodes.UpdateVerify, bad); return "فایل دانلودشده سالم نبود" }
            val pm = c.packageManager
            val apk = archiveInfo(pm, f) ?: run { report(TelCodes.UpdateVerify, "not an apk"); return "فایل دانلودشده سالم نبود" }
            val me = installedInfo(pm, c.packageName)
            val bad2 = UpdatePlan.apkProblem(apk.packageName, code(apk), code(me), certs(apk), certs(me))
            if (bad2 != null) { f.delete(); report(TelCodes.UpdateVerify, bad2); return "این فایل برای به‌روزرسانی همین برنامه نیست" }
            RahVpnService.stop(c)
            try { install(c, f) } catch (e: Exception) { report(TelCodes.UpdateInstall, e.javaClass.simpleName + ": " + e.message); return "نصب شروع نشد" }
            return null
        } finally { busy = false }
    }

    private fun download(url: String, f: File, size: Long, progress: (Int) -> Unit) {
        var tries = 0
        while (true) {
            var have = if (f.exists()) f.length() else 0L
            if (have > size) { f.delete(); have = 0 }
            if (have == size) return
            if (++tries > 25) throw java.io.IOException("incomplete after 25 tries")
            try {
                val cn = Remote.connection(url)
                cn.connectTimeout = 20000; cn.readTimeout = 60000; cn.instanceFollowRedirects = true
                cn.setRequestProperty("User-Agent", "RahVPN-Android/$VERSION")
                if (have > 0) cn.setRequestProperty("Range", "bytes=$have-")
                try {
                    val append = have > 0 && cn.responseCode == 206
                    if (cn.responseCode !in 200..299) throw java.io.IOException("HTTP ${cn.responseCode}")
                    if (!append) have = 0
                    cn.inputStream.use { inp -> FileOutputStream(f, append).use { out ->
                        val buf = ByteArray(65536); var done = have
                        while (true) { val n = inp.read(buf); if (n < 0) break; out.write(buf, 0, n); done += n; progress((done * 100 / size).toInt()) }
                    } }
                } finally { cn.disconnect() }
            } catch (e: Exception) { if (tries >= 25) throw e; Thread.sleep(minOf(30, 2 + tries * 3) * 1000L) }
        }
    }

    private fun sha256(f: File): String {
        val md = MessageDigest.getInstance("SHA-256")
        f.inputStream().use { s -> val b = ByteArray(65536); while (true) { val n = s.read(b); if (n < 0) break; md.update(b, 0, n) } }
        return md.digest().joinToString("") { "%02x".format(it) }
    }

    @Suppress("DEPRECATION")
    private fun archiveInfo(pm: PackageManager, f: File): PackageInfo? =
        // both flags: on some API 28 builds an archive's signingInfo stays null; then the v1/v2 «signatures» are used
        pm.getPackageArchiveInfo(f.path, (if (Build.VERSION.SDK_INT >= 28) PackageManager.GET_SIGNING_CERTIFICATES else 0) or PackageManager.GET_SIGNATURES)

    @Suppress("DEPRECATION")
    private fun installedInfo(pm: PackageManager, pkg: String): PackageInfo =
        pm.getPackageInfo(pkg, (if (Build.VERSION.SDK_INT >= 28) PackageManager.GET_SIGNING_CERTIFICATES else 0) or PackageManager.GET_SIGNATURES)

    @Suppress("DEPRECATION")
    private fun code(p: PackageInfo): Long = if (Build.VERSION.SDK_INT >= 28) p.longVersionCode else p.versionCode.toLong()

    @Suppress("DEPRECATION")
    private fun certs(p: PackageInfo): Set<String> {
        val si = if (Build.VERSION.SDK_INT >= 28) p.signingInfo else null
        val sigs = si?.let { if (it.hasMultipleSigners()) it.apkContentsSigners else it.signingCertificateHistory?.takeLast(1)?.toTypedArray() } ?: p.signatures
        val md = MessageDigest.getInstance("SHA-256")
        return sigs.orEmpty().map { s -> md.digest(s.toByteArray()).joinToString("") { "%02x".format(it) } }.toSet()
    }

    private fun install(c: Context, f: File) {
        val pi = c.packageManager.packageInstaller
        val params = PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL).apply {
            setAppPackageName(c.packageName)
            if (Build.VERSION.SDK_INT >= 31) setRequireUserAction(PackageInstaller.SessionParams.USER_ACTION_REQUIRED)
        }
        val id = pi.createSession(params)
        pi.openSession(id).use { s ->
            s.openWrite("base.apk", 0, f.length()).use { out -> f.inputStream().use { it.copyTo(out) }; s.fsync(out) }
            val flags = PendingIntent.FLAG_UPDATE_CURRENT or (if (Build.VERSION.SDK_INT >= 31) PendingIntent.FLAG_MUTABLE else 0)
            val intent = Intent(c, UpdateReceiver::class.java).setAction(UpdateReceiver.ACTION)
            s.commit(PendingIntent.getBroadcast(c, id, intent, flags).intentSender)
        }
    }

    internal fun report(code: String, detail: String) { try { TelClient.report(code, detail); State.log(Err.note(code, detail)) } catch (_: Exception) { } }
}

/** PackageInstaller result: asks the user to confirm (pending user action) or reports E605 on failure. */
class UpdateReceiver : BroadcastReceiver() {
    companion object { const val ACTION = "com.rahvpn.app.UPDATE_STATUS" }
    override fun onReceive(c: Context, i: Intent) {
        val st = i.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE)
        if (st == PackageInstaller.STATUS_PENDING_USER_ACTION) {
            @Suppress("DEPRECATION") val confirm = i.getParcelableExtra<Intent>(Intent.EXTRA_INTENT)
            if (confirm != null) try { c.startActivity(confirm.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) } catch (e: Exception) { Updater.report(TelCodes.UpdateInstall, "confirm " + e.javaClass.simpleName) }
            return
        }
        UpdatePlan.installProblem(st, i.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE))?.let { Updater.report(TelCodes.UpdateInstall, it) }
    }
}
