package io.pulsar.dashboard

import org.json.JSONObject
import java.security.MessageDigest
import java.time.Instant
import java.util.UUID

data class ValidatedPairingInvitation(
    val protocolVersion: Int,
    val hostId: String,
    val address: String,
    val port: Int,
    val certSha256: String,
    val inviteSecret: String,
    val expiresAtIso: String,
    val expiresAtEpochMs: Long
)

sealed class PairingParseResult {
    data class Valid(val invitation: ValidatedPairingInvitation) : PairingParseResult()
    data class Invalid(val code: String, val message: String) : PairingParseResult()
}

/**
 * Strict validator for Pulsar V1 desktop pairing QR payloads.
 * Rejects unknown versions, malformed JSON, non-RFC1918 targets, invalid fingerprints, and expired invitations.
 */
object PairingInvitationParser {
    private val BASE64URL_REGEX = Regex("^[A-Za-z0-9_-]{32,128}$")

    fun parse(rawQr: String?, nowEpochMs: Long = System.currentTimeMillis()): PairingParseResult {
        if (rawQr.isNullOrBlank() || rawQr.length > 2048) {
            return PairingParseResult.Invalid("malformed", "QR payload is empty or oversized.")
        }

        val json = try {
            JSONObject(rawQr)
        } catch (_: Exception) {
            return PairingParseResult.Invalid("malformed", "QR code is not a valid Pulsar pairing invitation.")
        }

        // Accept either "v" (compact security spec) or "protocolVersion" (C# PairingQrPayload)
        val version = when {
            json.has("v") -> json.optInt("v", -1)
            json.has("protocolVersion") -> json.optInt("protocolVersion", -1)
            else -> -1
        }
        if (version != 1) {
            return PairingParseResult.Invalid("unsupportedVersion", "Unsupported Pulsar protocol version ($version).")
        }

        val hostId = json.optString("hostId", "").trim()
        if (!isValidUuid(hostId)) {
            return PairingParseResult.Invalid("malformed", "Invalid host identifier in pairing QR.")
        }

        val address = json.optString("address", "").trim()
        if (!isPrivateRfc1918Ipv4(address)) {
            return PairingParseResult.Invalid(
                "nonLocalAddress",
                "Pairing address must be a private LAN IPv4 address (10.x, 172.16-31.x, or 192.168.x)."
            )
        }

        val port = json.optInt("port", -1)
        if (port !in 1024..65535) {
            return PairingParseResult.Invalid("malformed", "Invalid listening port ($port).")
        }

        val certSha256 = (json.optString("certSha256", "").ifBlank {
            json.optString("certSha256Base64Url", "")
        }).trim()
        if (certSha256.length != 43 || !BASE64URL_REGEX.matches(certSha256)) {
            return PairingParseResult.Invalid("malformed", "Invalid pinned certificate SHA-256 fingerprint.")
        }

        val inviteSecret = json.optString("inviteSecret", "").trim()
        if (!BASE64URL_REGEX.matches(inviteSecret)) {
            return PairingParseResult.Invalid("malformed", "Invalid pairing invitation secret.")
        }

        val expiresAtIso = json.optString("expiresAt", "").trim()
        val expiresAtMs = try {
            Instant.parse(expiresAtIso).toEpochMilli()
        } catch (_: Exception) {
            return PairingParseResult.Invalid("malformed", "Invalid invitation expiration timestamp.")
        }

        if (expiresAtMs <= nowEpochMs) {
            return PairingParseResult.Invalid("expired", "This pairing invitation has expired. Generate a new QR on Pulsar Desktop.")
        }

        return PairingParseResult.Valid(
            ValidatedPairingInvitation(
                protocolVersion = version,
                hostId = hostId,
                address = address,
                port = port,
                certSha256 = certSha256,
                inviteSecret = inviteSecret,
                expiresAtIso = expiresAtIso,
                expiresAtEpochMs = expiresAtMs
            )
        )
    }

    fun isValidUuid(value: String): Boolean {
        return try {
            UUID.fromString(value)
            value.length == 36
        } catch (_: Exception) {
            false
        }
    }

    fun isPrivateRfc1918Ipv4(ip: String): Boolean {
        val parts = ip.split('.')
        if (parts.size != 4) return false
        val octets = IntArray(4)
        for (i in 0..3) {
            val v = parts[i].toIntOrNull() ?: return false
            if (v !in 0..255) return false
            octets[i] = v
        }
        return when {
            octets[0] == 10 -> true
            octets[0] == 172 && octets[1] in 16..31 -> true
            octets[0] == 192 && octets[1] == 168 -> true
            else -> false
        }
    }

    /**
     * Computes the 8-character uppercase hex confirmation code grouped XXXX-XXXX
     * from SHA-256(UTF-8(deviceSecret)), matching Pulsar.Core.CryptoHelpers.ComputeConfirmationCode.
     */
    fun computeConfirmationCode(deviceSecret: String): String {
        val digest = MessageDigest.getInstance("SHA-256").digest(deviceSecret.toByteArray(Charsets.UTF_8))
        val hex = StringBuilder(8)
        for (i in 0 until 4) {
            hex.append(String.format("%02X", digest[i]))
        }
        return "${hex.substring(0, 4)}-${hex.substring(4, 8)}"
    }
}
