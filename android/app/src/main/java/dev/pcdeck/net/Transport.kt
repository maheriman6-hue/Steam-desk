package dev.pcdeck.net

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import okhttp3.HttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import java.security.MessageDigest
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.UUID
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager

val deckJson = Json { ignoreUnknownKeys = true; encodeDefaults = true; explicitNulls = false }

@Serializable
data class Envelope(
    val v: Int = 1,
    val type: String,
    val id: String = UUID.randomUUID().toString(),
    val payload: JsonObject = JsonObject(emptyMap()),
)

class Transport(host: String, port: Int, fingerprint: String, listener: WebSocketListener) : AutoCloseable {
    private val expected = fingerprint.chunked(2).map { it.toInt(16).toByte() }.toByteArray()
    private val trust = object : X509TrustManager {
        override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) {
            throw CertificateException("Client certificates are unsupported")
        }
        override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
            val leaf = chain.firstOrNull() ?: throw CertificateException("Missing PC certificate")
            leaf.checkValidity()
            val seen = MessageDigest.getInstance("SHA-256").digest(leaf.encoded)
            if (!MessageDigest.isEqual(seen, expected)) throw CertificateException("PC fingerprint mismatch")
        }
        override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
    }
    private val ssl = SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), null) }
    private val client = OkHttpClient.Builder()
        .proxy(java.net.Proxy.NO_PROXY)
        .sslSocketFactory(ssl.socketFactory, trust)
        // The QR code pins the exact certificate, even as the PC's IP address changes.
        .hostnameVerifier { _, _ -> true }
        .pingInterval(60, TimeUnit.SECONDS)
        .connectTimeout(8, TimeUnit.SECONDS)
        .writeTimeout(60, TimeUnit.SECONDS)
        .build()

    val socket: WebSocket = client.newWebSocket(Request.Builder().url(
        HttpUrl.Builder().scheme("https").host(host.removeSurrounding("[", "]")).port(port)
            .addPathSegment("deck").build()
    ).build(), listener)

    override fun close() {
        socket.cancel()
        client.connectionPool.evictAll()
        client.dispatcher.executorService.shutdown()
    }
}
