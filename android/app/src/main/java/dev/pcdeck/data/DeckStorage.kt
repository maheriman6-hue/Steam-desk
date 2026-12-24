package dev.pcdeck.data

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import dev.pcdeck.domain.Layout
import dev.pcdeck.domain.Preferences
import dev.pcdeck.domain.SavedPc
import dev.pcdeck.net.deckJson
import kotlinx.coroutines.flow.first
import kotlinx.serialization.encodeToString
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

private val Context.deckStorage by preferencesDataStore("pc-deck")

class DeckStorage(context: Context) {
    private val data = context.deckStorage
    private val pcsKey = stringPreferencesKey("paired")
    private val activeKey = stringPreferencesKey("active")
    private val settingsKey = stringPreferencesKey("settings")
    private fun cachedLayout(id: String) = stringPreferencesKey("layout-$id")

    suspend fun load(): Triple<List<SavedPc>, String?, Preferences> {
        val values = data.data.first()
        return Triple(
            values[pcsKey]?.let { deckJson.decodeFromString(it) } ?: emptyList(),
            values[activeKey],
            values[settingsKey]?.let { deckJson.decodeFromString(it) } ?: Preferences(),
        )
    }

    suspend fun savePcs(pcs: List<SavedPc>, active: String?, removed: String? = null) {
        data.edit { values ->
            values[pcsKey] = deckJson.encodeToString(pcs)
            if (active == null) values.remove(activeKey) else values[activeKey] = active
            if (removed != null) values.remove(cachedLayout(removed))
        }
    }

    suspend fun readLayout(id: String): Layout? =
        data.data.first()[cachedLayout(id)]?.let { deckJson.decodeFromString(it) }

    suspend fun saveLayout(id: String, layout: Layout) {
        data.edit { it[cachedLayout(id)] = deckJson.encodeToString(layout) }
    }

    suspend fun savePreferences(preferences: Preferences) {
        data.edit { it[settingsKey] = deckJson.encodeToString(preferences) }
    }
}

object TokenVault {
    private const val Alias = "pcdeck-pairing"
    private const val Algorithm = "AES/GCM/NoPadding"

    @Synchronized
    private fun key(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        return (store.getKey(Alias, null) as? SecretKey)
            ?: KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore").run {
                init(KeyGenParameterSpec.Builder(Alias, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                    .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                    .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                    .build())
                generateKey()
            }
    }

    fun seal(token: String, deviceId: String): String {
        val cipher = Cipher.getInstance(Algorithm).apply {
            init(Cipher.ENCRYPT_MODE, key())
            updateAAD(deviceId.encodeToByteArray())
        }
        return Base64.encodeToString(cipher.iv + cipher.doFinal(token.encodeToByteArray()), Base64.NO_WRAP)
    }

    fun open(sealed: String, deviceId: String): String {
        val bytes = Base64.decode(sealed, Base64.NO_WRAP)
        val cipher = Cipher.getInstance(Algorithm).apply {
            init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, bytes.copyOfRange(0, 12)))
            updateAAD(deviceId.encodeToByteArray())
        }
        return cipher.doFinal(bytes.copyOfRange(12, bytes.size)).decodeToString()
    }
}
