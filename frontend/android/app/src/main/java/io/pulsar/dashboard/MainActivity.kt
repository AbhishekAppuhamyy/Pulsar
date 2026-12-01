package io.pulsar.dashboard

import android.os.Bundle
import com.getcapacitor.BridgeActivity

class MainActivity : BridgeActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        registerPlugin(PulsarBridgePlugin::class.java)
        super.onCreate(savedInstanceState)
    }
}
