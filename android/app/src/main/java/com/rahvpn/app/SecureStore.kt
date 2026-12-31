package com.rahvpn.app

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** Minimal string key/value store. [SecureStore] is the on-device one; unit tests use an in-memory fake. */
interface KeyValueStore {
    fun put(key: String, value: String)
    fun get(key: String): String?
    fun remove(key: String)
    /** Debug 5b: true = a value EXISTS but cannot be read back (decrypt failed / unknown format).
     *  Corrupt is not absent: callers must not overwrite it on a read error. */
    fun isCorrupt(key: String): Boolean = false
}

/**
 * Encrypted storage for account tokens and imported WireGuard configs (which contain private keys):
 * the Android equivalent of the Windows DPAPI files (id\fenix\fxa.bin, id\ghost\ghost.bin).
 *
 * Values are AES-256-GCM encrypted with a key that never leaves the AndroidKeyStore
 * (alias [KEY_ALIAS]); the ciphertext (IV + cipher bytes, Base64, "enc:" prefix) lives in the
 * private "rah-secure" SharedPreferences file.
 *
 * Fallback, deliberately narrow: only if the keystore itself fails (key generation, encrypt or
 * decrypt throws — e.g. a broken OEM keystore) is a value stored as plain text with a "plain:"
 * prefix, so sign-in still works on such a device; [plainFallbackUsed] then reports true and the
 * caller/UI can warn. A value that fails to decrypt (key invalidated, e.g. lock-screen reset)
 * reads back as null, never as garbage — but [isCorrupt] reports it as corrupt, not absent
 * (debug 5b), so no caller overwrites it on a read error; explicit sign-out/clear is the recovery.
 *
 * Passwords are never stored anywhere in RahVPN; only OAuth/API tokens and configs go here.
 * All calls are synchronous and cheap (no network); safe from any thread.
 */
class SecureStore(ctx: Context) : KeyValueStore {
    private val prefs = ctx.applicationContext.getSharedPreferences(PREFS, Context.MODE_PRIVATE)

    /** True once any value had to be stored unencrypted because the keystore failed. */
    @Volatile var plainFallbackUsed: Boolean = false
        private set

    @Synchronized
    override fun put(key: String, value: String) {
        val stored = try {
            ENC_PREFIX + Base64.encodeToString(encrypt(value.toByteArray(Charsets.UTF_8)), Base64.NO_WRAP)
        } catch (_: Exception) {
            plainFallbackUsed = true
            PLAIN_PREFIX + value
        }
        prefs.edit().putString(key, stored).apply()
    }

    @Synchronized
    override fun get(key: String): String? {
        val stored = prefs.getString(key, null) ?: return null
        return when {
            stored.startsWith(PLAIN_PREFIX) -> stored.substring(PLAIN_PREFIX.length)
            stored.startsWith(ENC_PREFIX) -> try {
                String(decrypt(Base64.decode(stored.substring(ENC_PREFIX.length), Base64.NO_WRAP)), Charsets.UTF_8)
            } catch (_: Exception) { null }   // key gone/invalidated: treat as absent, not as a crash
            else -> null
        }
    }

    @Synchronized
    override fun isCorrupt(key: String): Boolean {
        val stored = prefs.getString(key, null) ?: return false // absent
        return when {
            stored.startsWith(PLAIN_PREFIX) -> false
            stored.startsWith(ENC_PREFIX) -> try {
                decrypt(Base64.decode(stored.substring(ENC_PREFIX.length), Base64.NO_WRAP)); false
            } catch (_: Exception) { true }   // exists but unreadable: corrupt, not absent
            else -> true                       // unknown format: corrupt, not absent
        }
    }

    @Synchronized
    override fun remove(key: String) {
        prefs.edit().remove(key).apply()
    }

    fun contains(key: String): Boolean = get(key) != null

    private fun encrypt(plain: ByteArray): ByteArray {
        val cipher = Cipher.getInstance(TRANSFORM)
        cipher.init(Cipher.ENCRYPT_MODE, key())
        val iv = cipher.iv
        require(iv != null && iv.size == IV_BYTES) { "unexpected GCM IV" }
        return iv + cipher.doFinal(plain)
    }

    private fun decrypt(blob: ByteArray): ByteArray {
        require(blob.size > IV_BYTES) { "ciphertext too short" }
        val cipher = Cipher.getInstance(TRANSFORM)
        cipher.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(TAG_BITS, blob.copyOfRange(0, IV_BYTES)))
        return cipher.doFinal(blob.copyOfRange(IV_BYTES, blob.size))
    }

    private fun key(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getEntry(KEY_ALIAS, null) as? KeyStore.SecretKeyEntry)?.let { return it.secretKey }
        val gen = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        gen.init(
            KeyGenParameterSpec.Builder(
                KEY_ALIAS,
                KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT
            )
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256)
                .build()
        )
        return gen.generateKey()
    }

    companion object {
        const val PREFS = "rah-secure"
        const val KEY_ALIAS = "rahvpn.secure.v1"
        private const val TRANSFORM = "AES/GCM/NoPadding"
        private const val IV_BYTES = 12
        private const val TAG_BITS = 128
        private const val ENC_PREFIX = "enc:"
        private const val PLAIN_PREFIX = "plain:"
    }
}
