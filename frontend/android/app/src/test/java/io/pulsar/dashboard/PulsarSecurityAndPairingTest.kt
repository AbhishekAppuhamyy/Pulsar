package io.pulsar.dashboard

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.Instant

class PulsarSecurityAndPairingTest {
    private val validUuid = "11111111-2222-3333-4444-555555555555"
    private val validPin = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijk012345" // 43 base64url chars
    private val validSecret = "secret_token_0123456789_ABCDEFGHIJKLMNOPQRSTUVWXYZ"
    private val nowMs = Instant.parse("2026-06-01T12:00:00Z").toEpochMilli()
    private val futureIso = "2026-06-01T12:05:00Z"
    private val pastIso = "2026-06-01T11:55:00Z"

    @Test
    fun acceptsValidV1CompactPayload() {
        val raw = """
            {
              "v": 1,
              "hostId": "$validUuid",
              "address": "192.168.1.42",
              "port": 44312,
              "certSha256": "$validPin",
              "inviteSecret": "$validSecret",
              "expiresAt": "$futureIso"
            }
        """.trimIndent()

        val result = PairingInvitationParser.parse(raw, nowMs)
        assertTrue(result is PairingParseResult.Valid)
        val inv = (result as PairingParseResult.Valid).invitation
        assertEquals(1, inv.protocolVersion)
        assertEquals(validUuid, inv.hostId)
        assertEquals("192.168.1.42", inv.address)
        assertEquals(44312, inv.port)
        assertEquals(validPin, inv.certSha256)
        assertEquals(validSecret, inv.inviteSecret)
    }

    @Test
    fun acceptsValidCSharpProtocolVersionPayload() {
        val raw = """
            {
              "protocolVersion": 1,
              "hostId": "$validUuid",
              "address": "10.0.0.15",
              "port": 51923,
              "certSha256Base64Url": "$validPin",
              "inviteSecret": "$validSecret",
              "expiresAt": "$futureIso"
            }
        """.trimIndent()

        val result = PairingInvitationParser.parse(raw, nowMs)
        assertTrue(result is PairingParseResult.Valid)
    }

    @Test
    fun rejectsExpiredInvitation() {
        val raw = """
            {
              "v": 1,
              "hostId": "$validUuid",
              "address": "192.168.1.42",
              "port": 44312,
              "certSha256": "$validPin",
              "inviteSecret": "$validSecret",
              "expiresAt": "$pastIso"
            }
        """.trimIndent()

        val result = PairingInvitationParser.parse(raw, nowMs)
        assertTrue(result is PairingParseResult.Invalid)
        assertEquals("expired", (result as PairingParseResult.Invalid).code)
    }

    @Test
    fun rejectsNonPrivateRfc1918Address() {
        val raw = """
            {
              "v": 1,
              "hostId": "$validUuid",
              "address": "8.8.8.8",
              "port": 44312,
              "certSha256": "$validPin",
              "inviteSecret": "$validSecret",
              "expiresAt": "$futureIso"
            }
        """.trimIndent()

        val result = PairingInvitationParser.parse(raw, nowMs)
        assertTrue(result is PairingParseResult.Invalid)
        assertEquals("nonLocalAddress", (result as PairingParseResult.Invalid).code)
    }

    @Test
    fun rejectsUnsupportedVersionAndMalformedJson() {
        val badVer = """{"v":2,"hostId":"$validUuid","address":"192.168.1.10","port":44312,"certSha256":"$validPin","inviteSecret":"$validSecret","expiresAt":"$futureIso"}"""
        val resVer = PairingInvitationParser.parse(badVer, nowMs)
        assertTrue(resVer is PairingParseResult.Invalid)
        assertEquals("unsupportedVersion", (resVer as PairingParseResult.Invalid).code)

        val resMalformed = PairingInvitationParser.parse("https://example.com/not-pulsar", nowMs)
        assertTrue(resMalformed is PairingParseResult.Invalid)
        assertEquals("malformed", (resMalformed as PairingParseResult.Invalid).code)
    }

    @Test
    fun validatesRfc1918RangesAccurately() {
        assertTrue(PairingInvitationParser.isPrivateRfc1918Ipv4("10.0.0.1"))
        assertTrue(PairingInvitationParser.isPrivateRfc1918Ipv4("172.16.0.1"))
        assertTrue(PairingInvitationParser.isPrivateRfc1918Ipv4("172.31.255.254"))
        assertTrue(PairingInvitationParser.isPrivateRfc1918Ipv4("192.168.0.100"))

        assertFalse(PairingInvitationParser.isPrivateRfc1918Ipv4("172.15.0.1"))
        assertFalse(PairingInvitationParser.isPrivateRfc1918Ipv4("172.32.0.1"))
        assertFalse(PairingInvitationParser.isPrivateRfc1918Ipv4("127.0.0.1"))
        assertFalse(PairingInvitationParser.isPrivateRfc1918Ipv4("169.254.1.1"))
        assertFalse(PairingInvitationParser.isPrivateRfc1918Ipv4("1.1.1.1"))
    }

    @Test
    fun computesConfirmationCodeMatchingDesktopSha256Format() {
        // SHA-256("abc") = BA7816BF 8F01CFEA ... -> "BA78-16BF"
        assertEquals("BA78-16BF", PairingInvitationParser.computeConfirmationCode("abc"))
    }
}
