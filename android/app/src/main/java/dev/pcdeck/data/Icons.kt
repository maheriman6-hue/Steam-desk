package dev.pcdeck.data

import android.util.Base64
import java.security.MessageDigest

data class KeyIcon(val hash: String, val png: ByteArray) {
    companion object {
        private const val Limit = 32 * 1024
        private val hashFormat = Regex("[0-9a-f]{64}")

        fun decode(hash: String, encoded: String): KeyIcon? {
            if (!hashFormat.matches(hash) || encoded.length > 44 * 1024) return null
            val bytes = runCatching { Base64.decode(encoded, Base64.DEFAULT) }.getOrNull() ?: return null
            if (bytes.size > Limit || digest(bytes) != hash) return null
            return KeyIcon(hash, bytes)
        }

        private fun digest(bytes: ByteArray): String =
            MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02x".format(it.toInt() and 255) }
    }
}
