package io.pulsar.dashboard

import android.app.Activity
import android.content.Intent
import android.content.pm.ActivityInfo
import android.os.Build
import android.view.WindowManager
import androidx.activity.result.ActivityResult
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import com.getcapacitor.JSObject
import com.getcapacitor.Plugin
import com.getcapacitor.PluginCall
import com.getcapacitor.PluginMethod
import com.getcapacitor.annotation.ActivityCallback
import com.getcapacitor.annotation.CapacitorPlugin

/**
 * Native Capacitor bridge exposing secure pinned LAN pairing, SignalR streaming,
 * Android Keystore credential management, QR scanning, and mobile display controls.
 */
@CapacitorPlugin(name = "PulsarBridge")
class PulsarBridgePlugin : Plugin(), PulsarSessionListener {
    private lateinit var credentialStore: PulsarCredentialStore
    private lateinit var session: PulsarNativeSession

    private var keepAwakeRequested = false
    private var fullscreenRequested = false

    override fun load() {
        credentialStore = PulsarCredentialStore(context.applicationContext)
        session = PulsarNativeSession(credentialStore, this)
    }

    @PluginMethod
    fun getSavedHosts(call: PluginCall) {
        val ret = JSObject()
        ret.put("hosts", credentialStore.toSanitizedJsonArray())
        call.resolve(ret)
    }

    @PluginMethod
    fun scanQr(call: PluginCall) {
        val intent = Intent(activity, QrScannerActivity::class.java)
        startActivityForResult(call, intent, "onQrScanResult")
    }

    @ActivityCallback
    private fun onQrScanResult(call: PluginCall?, result: ActivityResult) {
        if (call == null) return
        if (result.resultCode != Activity.RESULT_OK) {
            call.resolve(JSObject().put("cancelled", true))
            return
        }
        val qrText = result.data?.getStringExtra(QrScannerActivity.EXTRA_QR_TEXT)
        if (qrText.isNullOrBlank()) {
            call.resolve(JSObject().put("cancelled", true))
            return
        }

        when (val parsed = PairingInvitationParser.parse(qrText)) {
            is PairingParseResult.Invalid -> {
                call.resolve(
                    JSObject()
                        .put("cancelled", false)
                        .put("valid", false)
                        .put("errorCode", parsed.code)
                        .put("errorMessage", parsed.message)
                )
            }
            is PairingParseResult.Valid -> {
                // Keep raw QR in native pairing call; return sanitized preview info + raw QR for immediate startPairing.
                val inv = parsed.invitation
                call.resolve(
                    JSObject()
                        .put("cancelled", false)
                        .put("valid", true)
                        .put("address", inv.address)
                        .put("port", inv.port)
                        .put("expiresAt", inv.expiresAtIso)
                        .put("rawQr", qrText)
                )
            }
        }
    }

    @PluginMethod
    fun startPairing(call: PluginCall) {
        val rawQr = call.getString("rawQr")
        if (rawQr.isNullOrBlank()) {
            call.reject("Missing pairing QR payload.")
            return
        }
        val defaultName = "${Build.MANUFACTURER} ${Build.MODEL}".trim().ifBlank { "Android Phone" }
        val deviceName = call.getString("deviceName")?.takeIf { it.isNotBlank() } ?: defaultName
        session.startPairing(rawQr, deviceName)
        call.resolve()
    }

    @PluginMethod
    fun cancelPairing(call: PluginCall) {
        session.cancelPairing()
        call.resolve()
    }

    @PluginMethod
    fun connectHost(call: PluginCall) {
        val hostId = call.getString("hostId")
        if (hostId.isNullOrBlank()) {
            call.reject("Missing hostId.")
            return
        }
        session.connectHost(hostId)
        call.resolve()
    }

    @PluginMethod
    fun disconnect(call: PluginCall) {
        session.disconnect()
        call.resolve()
    }

    @PluginMethod
    fun forgetHost(call: PluginCall) {
        val hostId = call.getString("hostId")
        if (hostId.isNullOrBlank()) {
            call.reject("Missing hostId.")
            return
        }
        session.forgetHost(hostId)
        val ret = JSObject().put("hosts", credentialStore.toSanitizedJsonArray())
        call.resolve(ret)
    }

    @PluginMethod
    fun setAutoReconnect(call: PluginCall) {
        session.setAutoReconnect(call.getBoolean("enabled", true) ?: true)
        call.resolve()
    }

    @PluginMethod
    fun setSpectrumEnabled(call: PluginCall) {
        session.setSpectrumEnabled(call.getBoolean("enabled", false) ?: false)
        call.resolve()
    }

    @PluginMethod
    fun controlMedia(call: PluginCall) {
        val requestId = call.getString("requestId") ?: return call.reject("Missing requestId")
        val epoch = call.getString("epoch") ?: return call.reject("Missing epoch")
        val sessionId = call.getString("sessionId") ?: return call.reject("Missing sessionId")
        val action = call.getString("action") ?: return call.reject("Missing action")

        session.controlMedia(requestId, epoch, sessionId, action) { status ->
            call.resolve(JSObject().put("requestId", requestId).put("status", status))
        }
    }

    @PluginMethod
    fun setDisplayOptions(call: PluginCall) {
        val fullscreen = call.getBoolean("fullscreen")
        val orientation = call.getString("orientation")
        val keepAwake = call.getBoolean("keepAwake")
        val brightness = call.getDouble("brightness")

        activity?.runOnUiThread {
            val window = activity.window ?: return@runOnUiThread

            if (fullscreen != null) {
                fullscreenRequested = fullscreen
                applyFullscreen(fullscreen)
            }

            if (orientation != null) {
                activity.requestedOrientation = when (orientation) {
                    "portrait" -> ActivityInfo.SCREEN_ORIENTATION_SENSOR_PORTRAIT
                    "landscape" -> ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
                    else -> ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
                }
            }

            if (keepAwake != null) {
                keepAwakeRequested = keepAwake
                if (keepAwake) {
                    window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                } else {
                    window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                }
            }

            if (brightness != null) {
                val attrs = window.attributes
                attrs.screenBrightness = if (brightness < 0.0) {
                    WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE
                } else {
                    brightness.toFloat().coerceIn(0.05f, 1.0f)
                }
                window.attributes = attrs
            }
        }
        call.resolve()
    }

    @PluginMethod
    fun getAppInfo(call: PluginCall) {
        val ret = JSObject()
            .put("platform", "android")
            .put("appId", context.packageName)
            .put("versionName", "0.8.0")
            .put("versionCode", 1)
            .put("androidSdk", Build.VERSION.SDK_INT)
            .put("deviceModel", "${Build.MANUFACTURER} ${Build.MODEL}".trim())
        call.resolve(ret)
    }

    override fun handleOnPause() {
        super.handleOnPause()
        session.onAppBackgrounded()
        activity?.runOnUiThread {
            activity.window?.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        }
    }

    override fun handleOnResume() {
        super.handleOnResume()
        session.onAppResumed()
        activity?.runOnUiThread {
            if (keepAwakeRequested) {
                activity.window?.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            }
            if (fullscreenRequested) {
                applyFullscreen(true)
            }
        }
    }

    override fun handleOnDestroy() {
        session.shutdown()
        super.handleOnDestroy()
    }

    private fun applyFullscreen(enabled: Boolean) {
        val window = activity?.window ?: return
        WindowCompat.setDecorFitsSystemWindows(window, !enabled)
        val controller = WindowInsetsControllerCompat(window, window.decorView)
        if (enabled) {
            controller.hide(WindowInsetsCompat.Type.systemBars())
            controller.systemBarsBehavior =
                WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        } else {
            controller.show(WindowInsetsCompat.Type.systemBars())
        }
    }

    // ===== PulsarSessionListener callbacks -> Capacitor JS events =====
    override fun onConnectionState(state: String, hostId: String?, computerName: String?, message: String?) {
        val payload = JSObject()
            .put("state", state)
            .put("hostId", hostId)
            .put("computerName", computerName)
            .put("message", message)
        notifyListeners("connectionState", payload)
    }

    override fun onPairingProgress(state: String, confirmationCode: String?, message: String?) {
        val payload = JSObject()
            .put("state", state)
            .put("confirmationCode", confirmationCode)
            .put("message", message)
        notifyListeners("pairingProgress", payload)
    }

    override fun onSnapshot(snapshotJson: String) {
        notifyListeners("snapshot", JSObject().put("json", snapshotJson))
    }

    override fun onMetricsUpdated(envelopeJson: String) {
        notifyListeners("metricsUpdated", JSObject().put("json", envelopeJson))
    }

    override fun onMediaUpdated(envelopeJson: String) {
        notifyListeners("mediaUpdated", JSObject().put("json", envelopeJson))
    }

    override fun onSpectrumFrame(envelopeJson: String) {
        notifyListeners("spectrumFrame", JSObject().put("json", envelopeJson))
    }
}
