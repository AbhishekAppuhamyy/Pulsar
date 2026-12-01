package io.pulsar.dashboard

import com.google.gson.Gson
import com.google.gson.JsonElement
import com.microsoft.signalr.HubConnection
import com.microsoft.signalr.HubConnectionBuilder
import com.microsoft.signalr.HubConnectionState
import com.microsoft.signalr.TransportEnum
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import org.json.JSONObject
import java.security.SecureRandom
import java.time.Instant
import java.util.Base64
import java.util.UUID
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong
import java.util.concurrent.atomic.AtomicReference
import javax.net.ssl.SSLException

interface PulsarSessionListener {
    fun onConnectionState(state: String, hostId: String?, computerName: String?, message: String?)
    fun onPairingProgress(state: String, confirmationCode: String?, message: String?)
    fun onSnapshot(snapshotJson: String)
    fun onMetricsUpdated(envelopeJson: String)
    fun onMediaUpdated(envelopeJson: String)
    fun onSpectrumFrame(envelopeJson: String)
}

/**
 * Native Android pairing + SignalR WSS session coordinator.
 * All HTTPS/WSS calls use PulsarPinnedTls; device secrets and access tokens never leave native memory.
 */
class PulsarNativeSession(
    private val store: PulsarCredentialStore,
    private val listener: PulsarSessionListener
) {
    private val gson = Gson()
    private val executor = Executors.newSingleThreadScheduledExecutor { r ->
        Thread(r, "PulsarNativeSession").apply { isDaemon = true }
    }
    private val generation = AtomicLong(0)
    private val pairingCancelled = AtomicBoolean(false)
    private val pendingSpectrumJson = AtomicReference<String?>(null)
    private val spectrumDispatchQueued = AtomicBoolean(false)

    @Volatile private var activeHostId: String? = null
    @Volatile private var wantConnected = false
    @Volatile private var autoReconnect = true
    @Volatile private var wantSpectrum = false
    @Volatile private var backgrounded = false
    @Volatile private var hub: HubConnection? = null
    @Volatile private var reconnectFuture: ScheduledFuture<*>? = null
    @Volatile private var reconnectAttempt = 0

    fun setAutoReconnect(enabled: Boolean) {
        autoReconnect = enabled
    }

    fun startPairing(rawQr: String, deviceName: String) {
        pairingCancelled.set(false)
        val parsed = PairingInvitationParser.parse(rawQr)
        if (parsed is PairingParseResult.Invalid) {
            listener.onPairingProgress("error", null, parsed.message)
            return
        }
        val inv = (parsed as PairingParseResult.Valid).invitation

        executor.execute {
            try {
                listener.onPairingProgress("connecting", null, "Verifying PC certificate and submitting pairing request…")
                val client = PulsarPinnedTls.buildPinnedClient(inv.address, inv.certSha256)

                val deviceId = UUID.randomUUID().toString()
                val secretBytes = ByteArray(32)
                SecureRandom().nextBytes(secretBytes)
                val deviceSecret = Base64.getUrlEncoder().withoutPadding().encodeToString(secretBytes)
                val confirmationCode = PairingInvitationParser.computeConfirmationCode(deviceSecret)

                val bodyJson = JSONObject().apply {
                    put("deviceId", deviceId)
                    put("deviceSecret", deviceSecret)
                    put("deviceName", deviceName.take(64).ifBlank { "Android Phone" })
                }.toString()

                val claimReq = Request.Builder()
                    .url("https://${inv.address}:${inv.port}/api/v1/pairings")
                    .header("Authorization", "Pairing ${inv.inviteSecret}")
                    .post(bodyJson.toRequestBody("application/json; charset=utf-8".toMediaType()))
                    .build()

                val claimResp = client.newCall(claimReq).execute()
                val claimStatus = claimResp.code
                val claimBody = claimResp.body?.string().orEmpty()
                claimResp.close()

                if (claimStatus != 202) {
                    val reason = when (claimStatus) {
                        401 -> "Pairing invitation expired or already used. Generate a new QR on Pulsar Desktop."
                        409 -> "Device ID conflict. Please try pairing again."
                        429 -> "Too many pairing attempts. Wait a moment and try again."
                        else -> "Pairing request rejected (HTTP $claimStatus)."
                    }
                    listener.onPairingProgress("error", null, reason)
                    return@execute
                }

                val retryAfterMs = try {
                    JSONObject(claimBody).optLong("retryAfterMs", 2000L).coerceIn(1000L, 5000L)
                } catch (_: Exception) {
                    2000L
                }

                // Persist pending credential before polling so a lost response can still recover cleanly.
                val pendingRecord = SavedHostCredential(
                    hostId = inv.hostId,
                    computerName = inv.address,
                    address = inv.address,
                    port = inv.port,
                    certSha256 = inv.certSha256,
                    deviceId = deviceId,
                    deviceSecret = deviceSecret,
                    pairedAtIso = Instant.now().toString(),
                    lastConnectedAtIso = null
                )

                listener.onPairingProgress(
                    "pending",
                    confirmationCode,
                    "Verify code $confirmationCode on Pulsar Desktop and click Approve Device."
                )

                val deadlineMs = System.currentTimeMillis() + 65_000L
                while (!pairingCancelled.get() && System.currentTimeMillis() < deadlineMs) {
                    Thread.sleep(retryAfterMs)
                    if (pairingCancelled.get()) {
                        listener.onPairingProgress("cancelled", null, "Pairing cancelled.")
                        return@execute
                    }

                    val sessReq = Request.Builder()
                        .url("https://${inv.address}:${inv.port}/api/v1/sessions")
                        .header("Authorization", "Device $deviceId.$deviceSecret")
                        .post(ByteArray(0).toRequestBody(null))
                        .build()

                    val sessResp = client.newCall(sessReq).execute()
                    val code = sessResp.code
                    val sessBody = sessResp.body?.string().orEmpty()
                    sessResp.close()

                    if (code == 200) {
                        store.upsert(pendingRecord)
                        listener.onPairingProgress("approved", confirmationCode, "Device approved! Connecting to PC…")
                        connectHost(inv.hostId)
                        return@execute
                    } else if (code == 202) {
                        continue
                    } else if (code == 401) {
                        listener.onPairingProgress("denied", null, "Pairing request was denied or expired on Pulsar Desktop.")
                        return@execute
                    }
                }

                if (!pairingCancelled.get()) {
                    listener.onPairingProgress("expired", null, "Pairing approval timed out. Generate a new QR on Pulsar Desktop.")
                }
            } catch (ssl: SSLException) {
                listener.onPairingProgress(
                    "pinError",
                    null,
                    "Certificate verification failed (${ssl.message ?: "pin mismatch"}). Generate a fresh QR on Pulsar Desktop."
                )
            } catch (ex: Exception) {
                listener.onPairingProgress("error", null, "Could not reach PC: ${ex.message ?: "network error"}")
            }
        }
    }

    fun cancelPairing() {
        pairingCancelled.set(true)
    }

    fun connectHost(hostId: String) {
        val gen = generation.incrementAndGet()
        activeHostId = hostId
        wantConnected = true
        reconnectAttempt = 0
        cancelScheduledReconnect()

        executor.execute {
            stopHubInternal()
            connectInternal(hostId, gen)
        }
    }

    fun disconnect() {
        generation.incrementAndGet()
        wantConnected = false
        cancelScheduledReconnect()
        val prevHost = activeHostId
        activeHostId = null
        executor.execute {
            stopHubInternal()
            listener.onConnectionState("disconnected", prevHost, null, "Disconnected.")
        }
    }

    fun forgetHost(hostId: String) {
        if (activeHostId == hostId) {
            disconnect()
        }
        store.remove(hostId)
    }

    fun setSpectrumEnabled(enabled: Boolean) {
        wantSpectrum = enabled
        executor.execute {
            sendSubscribeIfConnected()
        }
    }

    fun onAppBackgrounded() {
        backgrounded = true
        executor.execute {
            // Suspend spectrum transmission while app is backgrounded to save battery & CPU.
            val currentHub = hub
            if (currentHub != null && currentHub.connectionState == HubConnectionState.CONNECTED) {
                try {
                    currentHub.invoke(JsonElement::class.java, "Subscribe", mapOf("spectrum" to false))
                        .blockingGet()
                } catch (_: Exception) {
                }
            }
        }
    }

    fun onAppResumed() {
        backgrounded = false
        val hostId = activeHostId
        if (wantConnected && hostId != null) {
            val gen = generation.get()
            executor.execute {
                val currentHub = hub
                if (currentHub != null && currentHub.connectionState == HubConnectionState.CONNECTED) {
                    sendSubscribeIfConnected()
                } else {
                    reconnectAttempt = 0
                    connectInternal(hostId, gen)
                }
            }
        }
    }

    fun controlMedia(
        requestId: String,
        epoch: String,
        sessionId: String,
        action: String,
        onComplete: (String) -> Unit
    ) {
        executor.execute {
            val currentHub = hub
            if (currentHub == null || currentHub.connectionState != HubConnectionState.CONNECTED) {
                onComplete("unavailable")
                return@execute
            }
            try {
                val arg = mapOf(
                    "requestId" to requestId,
                    "epoch" to epoch,
                    "sessionId" to sessionId,
                    "action" to action
                )
                val res = currentHub.invoke(JsonElement::class.java, "ControlMedia", arg).blockingGet()
                val status = try {
                    JSONObject(gson.toJson(res)).optString("status", "unavailable")
                } catch (_: Exception) {
                    "unavailable"
                }
                onComplete(status)
            } catch (_: Exception) {
                onComplete("unavailable")
            }
        }
    }

    fun shutdown() {
        generation.incrementAndGet()
        wantConnected = false
        cancelScheduledReconnect()
        executor.execute { stopHubInternal() }
        executor.shutdownNow()
    }

    private fun connectInternal(hostId: String, gen: Long) {
        if (gen != generation.get() || !wantConnected) return
        val host = store.getByHostId(hostId)
        if (host == null) {
            listener.onConnectionState("disconnected", null, null, "Saved PC not found.")
            return
        }

        listener.onConnectionState("connecting", host.hostId, host.computerName, "Connecting to ${host.address}:${host.port}…")

        try {
            val client = PulsarPinnedTls.buildPinnedClient(host.address, host.certSha256)
            val sessReq = Request.Builder()
                .url("https://${host.address}:${host.port}/api/v1/sessions")
                .header("Authorization", "Device ${host.deviceId}.${host.deviceSecret}")
                .post(ByteArray(0).toRequestBody(null))
                .build()

            val sessResp = client.newCall(sessReq).execute()
            val code = sessResp.code
            val body = sessResp.body?.string().orEmpty()
            sessResp.close()

            if (gen != generation.get()) return

            if (code == 401) {
                wantConnected = false
                listener.onConnectionState(
                    "revoked",
                    host.hostId,
                    host.computerName,
                    "Device access was revoked or rejected by PC. Re-pair with a fresh QR code."
                )
                return
            }
            if (code != 200) {
                scheduleReconnect(host, gen, "Session request failed (HTTP $code).")
                return
            }

            val accessToken = JSONObject(body).getString("accessToken")

            val connection = HubConnectionBuilder
                .create("https://${host.address}:${host.port}/hubs/v1/dashboard")
                .withTransport(TransportEnum.WEBSOCKETS)
                .shouldSkipNegotiate(true)
                .withHeader("Authorization", "Bearer $accessToken")
                .setHttpClientBuilderCallback { builder ->
                    PulsarPinnedTls.applyPinnedTls(builder, host.address, host.certSha256)
                }
                .build()

            // Register handlers BEFORE subscribing (per API.md ordering contract).
            connection.on("MetricsUpdated", { payload ->
                if (gen == generation.get()) {
                    listener.onMetricsUpdated(gson.toJson(payload))
                }
            }, JsonElement::class.java)

            connection.on("MediaUpdated", { payload ->
                if (gen == generation.get()) {
                    listener.onMediaUpdated(gson.toJson(payload))
                }
            }, JsonElement::class.java)

            connection.on("SpectrumFrame", { payload ->
                if (gen == generation.get() && !backgrounded) {
                    // Bounded latest-frame coalescing: drop older queued frames if WebView lags.
                    pendingSpectrumJson.set(gson.toJson(payload))
                    if (spectrumDispatchQueued.compareAndSet(false, true)) {
                        executor.execute {
                            spectrumDispatchQueued.set(false)
                            val latest = pendingSpectrumJson.getAndSet(null)
                            if (latest != null && gen == generation.get()) {
                                listener.onSpectrumFrame(latest)
                            }
                        }
                    }
                }
            }, JsonElement::class.java)

            connection.onClosed { ex ->
                if (gen == generation.get() && wantConnected) {
                    scheduleReconnect(host, gen, ex?.message ?: "Connection closed.")
                }
            }

            connection.start().blockingAwait()
            if (gen != generation.get()) {
                try { connection.stop().blockingAwait() } catch (_: Exception) {}
                return
            }

            hub = connection
            reconnectAttempt = 0

            val initialSub = mapOf("spectrum" to (wantSpectrum && !backgrounded))
            val snapEl = connection.invoke(JsonElement::class.java, "Subscribe", initialSub).blockingGet()
            val snapJson = gson.toJson(snapEl)

            val pcName = try {
                JSONObject(snapJson).optString("computerName", host.computerName)
            } catch (_: Exception) {
                host.computerName
            }

            store.updateMetadata(host.hostId, pcName, Instant.now().toString())
            listener.onConnectionState("connected", host.hostId, pcName, "Connected to $pcName")
            listener.onSnapshot(snapJson)
        } catch (ssl: SSLException) {
            wantConnected = false
            listener.onConnectionState(
                "pinError",
                host.hostId,
                host.computerName,
                "PC certificate pin mismatch (${ssl.message ?: "TLS error"}). Re-pair with a fresh desktop QR."
            )
        } catch (ex: Exception) {
            if (gen == generation.get() && wantConnected) {
                scheduleReconnect(host, gen, ex.message ?: "Connection failed.")
            }
        }
    }

    private fun sendSubscribeIfConnected() {
        val currentHub = hub ?: return
        if (currentHub.connectionState != HubConnectionState.CONNECTED) return
        try {
            val snapEl = currentHub.invoke(
                JsonElement::class.java,
                "Subscribe",
                mapOf("spectrum" to (wantSpectrum && !backgrounded))
            ).blockingGet()
            listener.onSnapshot(gson.toJson(snapEl))
        } catch (_: Exception) {
        }
    }

    private fun scheduleReconnect(host: SavedHostCredential, gen: Long, reason: String) {
        if (!autoReconnect || !wantConnected || gen != generation.get()) {
            listener.onConnectionState("disconnected", host.hostId, host.computerName, reason)
            return
        }

        val baseDelayMs = minOf(5000L, 1000L shl minOf(reconnectAttempt, 3))
        val jitterMs = (Math.random() * 400.0).toLong()
        val delayMs = baseDelayMs + jitterMs
        reconnectAttempt++

        listener.onConnectionState(
            "reconnecting",
            host.hostId,
            host.computerName,
            "Reconnecting in ${(delayMs / 1000.0).let { String.format("%.1f", it) }}s ($reason)"
        )

        cancelScheduledReconnect()
        reconnectFuture = executor.schedule({
            if (gen == generation.get() && wantConnected) {
                stopHubInternal()
                connectInternal(host.hostId, gen)
            }
        }, delayMs, TimeUnit.MILLISECONDS)
    }

    private fun cancelScheduledReconnect() {
        reconnectFuture?.cancel(false)
        reconnectFuture = null
    }

    private fun stopHubInternal() {
        val existing = hub
        hub = null
        if (existing != null) {
            try {
                existing.stop().blockingAwait()
            } catch (_: Exception) {
            }
        }
    }
}
