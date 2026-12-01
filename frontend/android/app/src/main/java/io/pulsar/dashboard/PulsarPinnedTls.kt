package io.pulsar.dashboard

import okhttp3.ConnectionSpec
import okhttp3.OkHttpClient
import okhttp3.TlsVersion
import java.net.Proxy
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.Base64
import java.util.concurrent.TimeUnit
import javax.net.ssl.HostnameVerifier
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLPeerUnverifiedException
import javax.net.ssl.X509TrustManager

/**
 * Native pinned TLS 1.2/1.3 builder for both OkHttp HTTPS routes and SignalR WSS.
 * Enforces exact leaf SHA-256 fingerprint match, validity window, IP SAN match,
 * server-auth EKU, no redirects, no proxy, and no cleartext fallback.
 */
object PulsarPinnedTls {
    private const val SERVER_AUTH_EKU_OID = "1.3.6.1.5.5.7.3.1"

    fun computeCertSha256Base64Url(cert: X509Certificate): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(cert.encoded)
        return Base64.getUrlEncoder().withoutPadding().encodeToString(digest)
    }

    fun verifyLeafCertificate(
        cert: X509Certificate,
        expectedIp: String,
        expectedCertSha256Base64Url: String
    ) {
        cert.checkValidity()

        val actualPin = computeCertSha256Base64Url(cert)
        if (!constantTimeEquals(actualPin, expectedCertSha256Base64Url)) {
            throw CertificateException("Server certificate fingerprint does not match the pinned Pulsar host certificate.")
        }

        val eku = cert.extendedKeyUsage
        if (eku != null && !eku.contains(SERVER_AUTH_EKU_OID)) {
            throw CertificateException("Server certificate lacks Server Authentication EKU.")
        }

        val sans = cert.subjectAlternativeNames
        var ipMatched = false
        if (sans != null) {
            for (san in sans) {
                if (san.size >= 2 && (san[0] as? Int) == 7 && expectedIp == (san[1] as? String)) {
                    ipMatched = true
                    break
                }
            }
        }
        if (!ipMatched) {
            throw CertificateException("Server certificate IP SAN does not match $expectedIp.")
        }
    }

    fun applyPinnedTls(
        builder: OkHttpClient.Builder,
        expectedIp: String,
        expectedCertSha256Base64Url: String
    ): OkHttpClient.Builder {
        val trustManager = object : X509TrustManager {
            override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) {
                throw CertificateException("Client certificates are not used.")
            }

            override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
                if (chain.isNullOrEmpty()) {
                    throw CertificateException("Server presented an empty certificate chain.")
                }
                verifyLeafCertificate(chain[0], expectedIp, expectedCertSha256Base64Url)
            }

            override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
        }

        val sslContext = SSLContext.getInstance("TLS")
        sslContext.init(null, arrayOf(trustManager), SecureRandom())

        val modernTls = ConnectionSpec.Builder(ConnectionSpec.MODERN_TLS)
            .tlsVersions(TlsVersion.TLS_1_3, TlsVersion.TLS_1_2)
            .build()

        val verifier = HostnameVerifier { hostname, session ->
            if (hostname != expectedIp) return@HostnameVerifier false
            val peerCerts = try {
                session.peerCertificates
            } catch (_: SSLPeerUnverifiedException) {
                return@HostnameVerifier false
            }
            val leaf = peerCerts.firstOrNull() as? X509Certificate ?: return@HostnameVerifier false
            try {
                verifyLeafCertificate(leaf, expectedIp, expectedCertSha256Base64Url)
                true
            } catch (_: Exception) {
                false
            }
        }

        return builder
            .sslSocketFactory(sslContext.socketFactory, trustManager)
            .hostnameVerifier(verifier)
            .connectionSpecs(listOf(modernTls))
            .followRedirects(false)
            .followSslRedirects(false)
            .proxy(Proxy.NO_PROXY)
            .connectTimeout(6, TimeUnit.SECONDS)
            .readTimeout(15, TimeUnit.SECONDS)
            .writeTimeout(10, TimeUnit.SECONDS)
    }

    fun buildPinnedClient(expectedIp: String, expectedCertSha256Base64Url: String): OkHttpClient {
        return applyPinnedTls(OkHttpClient.Builder(), expectedIp, expectedCertSha256Base64Url).build()
    }

    private fun constantTimeEquals(a: String, b: String): Boolean {
        val ba = a.toByteArray(Charsets.UTF_8)
        val bb = b.toByteArray(Charsets.UTF_8)
        return MessageDigest.isEqual(ba, bb)
    }
}
