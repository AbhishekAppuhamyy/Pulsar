# Phase 8 — Android Mobile Application

Phase 8 packages the approved Pulsar Canvas frontend (`frontend/`) into a native Android mobile application (`io.pulsar.dashboard`) using **Capacitor 7.6.11** and a native Kotlin security/transport bridge (`PulsarBridgePlugin`), producing a reproducible debug-signed testing APK at `artifacts/android/Pulsar.apk`.

## 1. Capacitor & Android SDK Version Decision

- **Installed workstation SDK**: Android Studio Meerkat with embedded JBR **OpenJDK 21.0.5** (`C:\Program Files\Android\Android Studio\jbr`), Android SDK `platforms: android-34, android-35`, `build-tools: 34.0.0, 35.0.0`.
- **Selected Capacitor**: `@capacitor/core@7.6.11`, `@capacitor/android@7.6.11`, `@capacitor/cli@7.6.11` (AGP `8.7.2`, Gradle `8.11.1`, Kotlin `2.0.21`).
- **Rationale**: Capacitor 7 natively targets **Android SDK 35** (`compileSdkVersion = 35`, `targetSdkVersion = 35`, `minSdkVersion = 26`), matching the exact installed SDK without requiring an Android Studio / SDK 36 upgrade.
- **Preserved Frontend**: The exact approved Codex Canvas frontend (all 7 Performance themes including `Defi Blue & White`, all 5 Music themes including `Winamp Classic`, `AnimationEngine` 240/250 ms damping, 75/200 ms spectrum attack/release, continuous peak markers, and 70/300 ms independent Analog Hi-Fi stereo needles) is bundled verbatim into `frontend/android/app/src/main/assets/public`.

## 2. Native Android Architecture

All cryptographic trust, credential storage, QR scanning, and network transport run in native Kotlin (`frontend/android/app/src/main/java/io/pulsar/dashboard/`):

| Component | File | Responsibility |
| --- | --- | --- |
| QR Payload Validator | `PairingInvitationParser.kt` | Strict V1 QR parser rejecting unknown versions, malformed JSON, non-RFC1918 targets, invalid SHA-256 fingerprints, and expired invitations. Computes `XXXX-XXXX` confirmation code matching `Pulsar.Core.CryptoHelpers`. |
| Pinned TLS Builder | `PulsarPinnedTls.kt` | Strict TLS 1.2/1.3 (`ConnectionSpec.MODERN_TLS`) for both OkHttp HTTPS and SignalR WSS. Verifies exact leaf SHA-256 fingerprint (constant-time), certificate validity window, IP SAN match, and Server Auth EKU. Disables redirects and proxies. Zero trust-all, zero WebView bypass, zero cleartext. |
| Encrypted Storage | `PulsarCredentialStore.kt` | Encrypts paired host credentials (`deviceId`, `deviceSecret`, `certSha256`) at rest using Android Keystore **AES-256-GCM** (`pulsar_hosts.gcm`). Exposes only sanitized `SavedHostInfo` (`hostId`, `computerName`, `address`, `port`, timestamps) to JavaScript. |
| Native Session & Hub | `PulsarNativeSession.kt` | Executes `POST /api/v1/pairings` + `202` polling, `POST /api/v1/sessions` ticket minting, and pinned SignalR WSS (`TransportEnum.WEBSOCKETS`, `shouldSkipNegotiate(true)`). Enforces bounded latest-frame spectrum coalescing, bounded exponential backoff reconnection (stopping immediately on `401` revoked or TLS pin mismatch), and background/resume lifecycle handling. |
| Offline QR Scanner | `QrScannerActivity.kt` | Offline CameraX + ZXing Core scanner (zero Google Play Services required). Requests `CAMERA` permission only when scanning, guards against duplicate frames, and releases the camera immediately on scan/cancel/destroy. |
| Capacitor Bridge | `PulsarBridgePlugin.kt` | Exposes typed actions (`getSavedHosts`, `scanQr`, `startPairing`, `cancelPairing`, `connectHost`, `disconnect`, `forgetHost`, `setAutoReconnect`, `setSpectrumEnabled`, `controlMedia`, `setDisplayOptions`, `getAppInfo`) and events (`connectionState`, `pairingProgress`, `snapshot`, `metricsUpdated`, `mediaUpdated`, `spectrumFrame`). Also implements immersive fullscreen, orientation lock, keep-screen-awake (default off, released on pause), and window-scoped dashboard brightness. |

## 3. Security & Permissions Verification

- **Manifest (`AndroidManifest.xml`)**:
  - `android:allowBackup="false"`
  - `android:usesCleartextTraffic="false"`
  - `android:networkSecurityConfig="@xml/network_security_config"` (`cleartextTrafficPermitted="false"`)
  - Minimal permissions only: `INTERNET`, `ACCESS_NETWORK_STATE`, `CAMERA` (runtime-only on QR scan; `android.hardware.camera` declared `required="false"`).
  - Zero microphone, location, contacts, SMS, or external storage permissions.
- **Credentials**: Never written to `localStorage`, never passed to WebView JavaScript, never logged, and excluded from Android backups.

## 4. Packaging & APK Output

Run the reproducible build script from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\package-android.ps1
```

This builds `frontend/`, runs `npx cap sync android`, runs Gradle `testDebugUnitTest` + `assembleDebug` using Android Studio's OpenJDK 21 JBR, and writes:

- **APK Path**: `artifacts/android/Pulsar.apk`
- **APK Size**: `6.96 MiB`
- **Package ID**: `io.pulsar.dashboard` (`versionName "0.8.0"`, `versionCode 1`)
- **Signing Status**: **Debug-signed for local device testing** (not Play Store release-signed).

## 5. Automated Verification Results

| Suite | Command | Result |
| --- | --- | --- |
| Android JVM unit tests | `.\gradlew.bat testDebugUnitTest` (via `package-android.ps1`) | **8/8 passed** (7 `PulsarSecurityAndPairingTest` + 1 baseline) |
| Android APK assembly | `.\gradlew.bat assembleDebug` (via `package-android.ps1`) | **Succeeded** (`artifacts/android/Pulsar.apk`, `6.96 MiB`) |
| .NET 10 Release build | `.\scripts\verify.ps1` | **0 warnings, 0 errors** |
| Backend xUnit suite | `.\scripts\verify.ps1` | **89/89 passed** |
| Frontend TypeScript + ESLint + Vite | `.\scripts\verify.ps1` | **0 warnings, 0 errors** |
| Frontend Vitest suite | `.\scripts\verify.ps1` | **31/31 passed** (8 test files, including 4 new `androidBridge.test.ts` tests) |

## 6. Physical Device Verification Status

- **ADB check (`adb devices -l`)**: **0 physical Android devices attached** during this automated build session.
- **Status**: Physical handset installation, camera QR scanning, live Private LAN pairing, 1 Hz telemetry, 25 Hz audio spectrum, remote media playback controls, rotation/fullscreen/keep-awake, and desktop revocation remain **pending physical handset testing** by the repository owner.

### How to Install and Test on Your Android Phone

1. **Install via ADB (USB debugging enabled)**:
   ```powershell
   & "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" install -r .\artifacts\android\Pulsar.apk
   ```
   *Or copy `artifacts\android\Pulsar.apk` to your phone and open it to install (allow "Install unknown apps" for your file manager).*
2. **Start Pulsar Desktop** on Windows (`Pulsar.Desktop` or installed `Pulsar-Setup.exe`):
   - Connect PC and phone to the **same private Wi-Fi/LAN** (ensure Windows network profile is **Private**).
   - In Pulsar Desktop → **Overview**, click **Start Server** on your private LAN adapter.
   - Open **Pair Device** and click **Generate Pairing QR**.
3. **Pair from Pulsar Android**:
   - Launch **Pulsar** on your phone and tap **Scan Pulsar Desktop QR Code**.
   - Grant camera permission and scan the QR on Pulsar Desktop.
   - Verify the `XXXX-XXXX` confirmation code matches on both phone and PC, then click **Approve** on Pulsar Desktop.
4. **Verify**:
   - **Performance**: Confirm live CPU/GPU/RAM/LAN metrics and smooth 60 FPS needle movement across themes (including `Defi Blue & White`).
   - **Now Playing**: Swipe to Now Playing, confirm live song metadata, 24-band spectrum visualizer (`Winamp Classic` + others), independent Analog Hi-Fi stereo needles, and Previous / Play-Pause / Next controls.
   - **Mobile Controls**: Open Settings → test Orientation lock, Immersive fullscreen, Keep screen awake, Brightness, and Default screen.
   - **Lifecycle & Revocation**: Background/resume app, toggle Wi-Fi to verify auto-reconnect, then click **Revoke** on Pulsar Desktop and confirm the phone disconnects immediately and displays the revoked notice.

## 7. Next Phase (Deferred Pending Handset Approval)

Phase 9 (Release hardening, production release signing configuration, long-run battery/thermal/latency profiling, and final distribution polish) is **not started** and awaits user approval after physical-phone verification of Phase 8.
