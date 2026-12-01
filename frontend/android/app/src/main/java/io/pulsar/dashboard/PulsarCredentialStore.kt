package io.pulsar.dashboard

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

data class SavedHostCredential(
    val hostId: String,
    val computerName: String,
    val address: String,
    val port: Int,
    val certSha256: String,
    val deviceId: String,
    val deviceSecret: String,
    val pairedAtIso: String,
    val lastConnectedAtIso: String?
)

/**
 * Android Keystore-backed AES-256-GCM credential store for paired PCs.
 * Private secrets stay strictly inside native encrypted app-internal storage
 * (with android:allowBackup="false") and are never exposed to JavaScript or WebView storage.
 */
class PulsarCredentialStore(private val context: Context) {
    private val keyAlias = "PulsarCredentialMasterKeyV1"
    private val storageFile: File get() = File(context.filesDir, "pulsar_hosts.gcm")
    private val lock = Any()

    fun loadAll(): List<SavedHostCredential> = synchronized(lock) {
        if (!storageFile.exists()) return emptyList()
        return try {
            val raw = storageFile.readBytes()
            if (raw.size <= 13) return emptyList()
            val iv = raw.copyOfRange(0, 12)
            val ciphertext = raw.copyOfRange(12, raw.size)
            val cipher = Cipher.getInstance("AES/GCM/NoPadding")
            cipher.init(Cipher.DECRYPT_MODE, getOrCreateMasterKey(), GCMParameterSpec(128, iv))
            val plaintext = cipher.doFinal(ciphertext).toString(Charsets.UTF_8)
            val arr = JSONArray(plaintext)
            val result = ArrayList<SavedHostCredential>(arr.length())
            for (i in 0 until arr.length()) {
                val obj = arr.getJSONObject(i)
                result.add(
                    SavedHostCredential(
                        hostId = obj.getString("hostId"),
                        computerName = obj.optString("computerName", obj.getString("address")),
                        address = obj.getString("address"),
                        port = obj.getInt("port"),
                        certSha256 = obj.getString("certSha256"),
                        deviceId = obj.getString("deviceId"),
                        deviceSecret = obj.getString("deviceSecret"),
                        pairedAtIso = obj.optString("pairedAtIso", ""),
                        lastConnectedAtIso = obj.optString("lastConnectedAtIso", "").ifBlank { null }
                    )
                )
            }
            result
        } catch (_: Exception) {
            emptyList()
        }
    }

    fun getByHostId(hostId: String): SavedHostCredential? =
        loadAll().firstOrNull { it.hostId == hostId }

    fun upsert(record: SavedHostCredential) = synchronized(lock) {
        val current = loadAll().filterNot { it.hostId == record.hostId }.toMutableList()
        current.add(0, record)
        saveAllLocked(current)
    }

    fun updateMetadata(hostId: String, computerName: String?, lastConnectedAtIso: String?) = synchronized(lock) {
        val current = loadAll().map { host ->
            if (host.hostId != hostId) host
            else host.copy(
                computerName = computerName?.takeIf { it.isNotBlank() } ?: host.computerName,
                lastConnectedAtIso = lastConnectedAtIso ?: host.lastConnectedAtIso
            )
        }
        saveAllLocked(current)
    }

    fun remove(hostId: String): Boolean = synchronized(lock) {
        val current = loadAll()
        val filtered = current.filterNot { it.hostId == hostId }
        if (filtered.size == current.size) return false
        saveAllLocked(filtered)
        true
    }

    /**
     * Returns only sanitized metadata safe to pass to JavaScript (never includes deviceSecret).
     */
    fun toSanitizedJsonArray(): JSONArray {
        val arr = JSONArray()
        for (h in loadAll()) {
            arr.put(
                JSONObject().apply {
                    put("hostId", h.hostId)
                    put("computerName", h.computerName)
                    put("address", h.address)
                    put("port", h.port)
                    put("pairedAt", h.pairedAtIso)
                    put("lastConnectedAt", h.lastConnectedAtIso ?: JSONObject.NULL)
                }
            )
        }
        return arr
    }

    private fun saveAllLocked(hosts: List<SavedHostCredential>) {
        val arr = JSONArray()
        for (h in hosts) {
            arr.put(
                JSONObject().apply {
                    put("hostId", h.hostId)
                    put("computerName", h.computerName)
                    put("address", h.address)
                    put("port", h.port)
                    put("certSha256", h.certSha256)
                    put("deviceId", h.deviceId)
                    put("deviceSecret", h.deviceSecret)
                    put("pairedAtIso", h.pairedAtIso)
                    put("lastConnectedAtIso", h.lastConnectedAtIso ?: "")
                }
            )
        }
        val plaintext = arr.toString().toByteArray(Charsets.UTF_8)
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, getOrCreateMasterKey())
        val iv = cipher.iv
        val ciphertext = cipher.doFinal(plaintext)

        val out = ByteArray(iv.size + ciphertext.size)
        System.arraycopy(iv, 0, out, 0, iv.size)
        System.arraycopy(ciphertext, 0, out, iv.size, ciphertext.size)

        val tmp = File(context.filesDir, "pulsar_hosts.gcm.tmp")
        tmp.writeBytes(out)
        if (!tmp.renameTo(storageFile)) {
            storageFile.writeBytes(out)
            tmp.delete()
        }
    }

    private fun getOrCreateMasterKey(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        val existing = ks.getKey(keyAlias, null) as? SecretKey
        if (existing != null) return existing

        val keyGen = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        val spec = KeyGenParameterSpec.Builder(
            keyAlias,
            KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT
        )
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .setKeySize(256)
            .build()
        keyGen.init(spec)
        return keyGen.generateKey()
    }
}
