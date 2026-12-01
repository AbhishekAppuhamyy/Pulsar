package io.pulsar.dashboard

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.os.Bundle
import android.util.Size
import android.view.Gravity
import android.widget.Button
import android.widget.FrameLayout
import android.widget.LinearLayout
import android.widget.TextView
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageProxy
import androidx.camera.core.Preview
import androidx.camera.core.resolutionselector.ResolutionSelector
import androidx.camera.core.resolutionselector.ResolutionStrategy
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.core.content.ContextCompat
import com.google.zxing.BarcodeFormat
import com.google.zxing.BinaryBitmap
import com.google.zxing.DecodeHintType
import com.google.zxing.MultiFormatReader
import com.google.zxing.PlanarYUVLuminanceSource
import com.google.zxing.common.GlobalHistogramBinarizer
import com.google.zxing.common.HybridBinarizer
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Native offline CameraX + ZXing QR scanner activity.
 * Requests CAMERA permission only when opened, explains denials clearly, prevents duplicate scans,
 * and releases the camera cleanly on completion or cancellation.
 */
class QrScannerActivity : AppCompatActivity() {
    companion object {
        const val EXTRA_QR_TEXT = "pulsar_qr_text"
        const val EXTRA_ERROR = "pulsar_qr_error"
    }

    private lateinit var previewView: PreviewView
    private lateinit var statusText: TextView
    private lateinit var cameraExecutor: ExecutorService
    private val handled = AtomicBoolean(false)
    private var cameraProvider: ProcessCameraProvider? = null

    private val reader = MultiFormatReader().apply {
        setHints(
            mapOf(
                DecodeHintType.POSSIBLE_FORMATS to listOf(BarcodeFormat.QR_CODE),
                DecodeHintType.TRY_HARDER to true,
                DecodeHintType.CHARACTER_SET to "UTF-8"
            )
        )
    }

    private val permissionLauncher =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
            if (granted) {
                startCamera()
            } else {
                statusText.text = "Camera permission denied. Allow Camera access in Android Settings to scan the Pulsar Desktop QR code."
            }
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        cameraExecutor = Executors.newSingleThreadExecutor()

        val root = FrameLayout(this).apply {
            setBackgroundColor(Color.parseColor("#0B1017"))
        }

        previewView = PreviewView(this).apply {
            layoutParams = FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT,
                FrameLayout.LayoutParams.MATCH_PARENT
            )
        }
        root.addView(previewView)

        val overlay = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            gravity = Gravity.BOTTOM or Gravity.CENTER_HORIZONTAL
            setPadding(48, 48, 48, 84)
            layoutParams = FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT,
                FrameLayout.LayoutParams.MATCH_PARENT
            )
        }

        statusText = TextView(this).apply {
            text = "Point your camera at the Pulsar Desktop pairing QR code"
            setTextColor(Color.parseColor("#F1F5F9"))
            textSize = 15f
            gravity = Gravity.CENTER
            setBackgroundColor(Color.parseColor("#B30B1017"))
            setPadding(32, 20, 32, 20)
        }
        overlay.addView(statusText)

        val cancelBtn = Button(this).apply {
            text = "Cancel"
            setTextColor(Color.WHITE)
            setBackgroundColor(Color.parseColor("#192534"))
            setPadding(48, 20, 48, 20)
            setOnClickListener {
                setResult(RESULT_CANCELED)
                finish()
            }
        }
        val lp = LinearLayout.LayoutParams(
            LinearLayout.LayoutParams.WRAP_CONTENT,
            LinearLayout.LayoutParams.WRAP_CONTENT
        ).apply { topMargin = 28 }
        overlay.addView(cancelBtn, lp)

        root.addView(overlay)
        setContentView(root)

        if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
            startCamera()
        } else {
            permissionLauncher.launch(Manifest.permission.CAMERA)
        }
    }

    private fun startCamera() {
        val future = ProcessCameraProvider.getInstance(this)
        future.addListener({
            try {
                val provider = future.get()
                cameraProvider = provider
                val preview = Preview.Builder().build().also {
                    it.surfaceProvider = previewView.surfaceProvider
                }
                val resolutionSelector = ResolutionSelector.Builder()
                    .setResolutionStrategy(
                        ResolutionStrategy(
                            Size(1280, 720),
                            ResolutionStrategy.FALLBACK_RULE_CLOSEST_HIGHER_THEN_LOWER
                        )
                    )
                    .build()
                val analysis = ImageAnalysis.Builder()
                    .setResolutionSelector(resolutionSelector)
                    .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                    .build()
                    .also { it.setAnalyzer(cameraExecutor, ::analyzeImage) }

                provider.unbindAll()
                provider.bindToLifecycle(this, CameraSelector.DEFAULT_BACK_CAMERA, preview, analysis)
            } catch (ex: Exception) {
                statusText.text = "Unable to start camera: ${ex.message ?: "unavailable"}"
            }
        }, ContextCompat.getMainExecutor(this))
    }

    private fun analyzeImage(image: ImageProxy) {
        try {
            if (handled.get()) return
            val plane = image.planes[0]
            val buffer = plane.buffer
            val width = image.width
            val height = image.height
            val rowStride = plane.rowStride

            // Safely pack Y luminance plane row-by-row so padded/short last rows on
            // MediaTek / Samsung Android Go cameras never overflow PlanarYUVLuminanceSource.
            val yBytes = ByteArray(width * height)
            val remaining = buffer.remaining()
            if (rowStride == width && remaining >= width * height) {
                buffer.get(yBytes, 0, width * height)
            } else {
                val raw = ByteArray(remaining)
                buffer.get(raw)
                for (row in 0 until height) {
                    val srcOffset = row * rowStride
                    val dstOffset = row * width
                    val copyLen = minOf(width, raw.size - srcOffset)
                    if (copyLen > 0) {
                        System.arraycopy(raw, srcOffset, yBytes, dstOffset, copyLen)
                    }
                }
            }

            val source = PlanarYUVLuminanceSource(
                yBytes,
                width,
                height,
                0,
                0,
                width,
                height,
                false
            )
            val result = try {
                reader.decodeWithState(BinaryBitmap(HybridBinarizer(source)))
            } catch (_: Exception) {
                try {
                    reader.reset()
                    reader.decodeWithState(BinaryBitmap(GlobalHistogramBinarizer(source)))
                } catch (_: Exception) {
                    null
                }
            } finally {
                reader.reset()
            }

            if (result != null && handled.compareAndSet(false, true)) {
                val data = Intent().putExtra(EXTRA_QR_TEXT, result.text)
                runOnUiThread {
                    setResult(RESULT_OK, data)
                    finish()
                }
            }
        } finally {
            image.close()
        }
    }

    override fun onDestroy() {
        try { cameraProvider?.unbindAll() } catch (_: Exception) {}
        cameraExecutor.shutdownNow()
        super.onDestroy()
    }
}
