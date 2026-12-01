# Pulsar-
 A futuristic, real-time PC monitoring and media control dashboard that transforms your Android phone into a secondary display, featuring animated hardware metrics, swipeable screens, and a retro audio-reactive LED spectrum visualizer.

**Feel Your System.**

## V1 status

Phases 1–8 are implemented:

- **Windows Desktop (`backend/Pulsar.Desktop`)**: Branded dark WPF Control Center with embedded ASP.NET Core / SignalR server, real 1 Hz Windows hardware telemetry (CPU, multi-GPU, RAM, LAN, read-only ASUS ATKACPI CPU temp fallback), Windows GSMTC media control, real 25 Hz WASAPI loopback 24-band FFT + independent stereo dBFS meters, QR pairing, device management/revocation, native system tray, single-instance, per-user startup toggle, and Inno Setup installer (`artifacts/installer/Pulsar-Setup.exe`).
- **Frontend (`frontend/`)**: Approved Canvas automotive dashboard with 7 Performance themes (`Defi Blue & White` + 6 others), 5 Music themes (`Winamp Classic` + 4 others), and dedicated `AnimationEngine`.
- **Android Mobile App (`frontend/android/`)**: Capacitor 7.6.11 Android app (`io.pulsar.dashboard`) bundling the exact approved Canvas frontend with a native Kotlin bridge (`PulsarBridgePlugin`) for pinned TLS 1.2/1.3 HTTPS/WSS SignalR, Android Keystore AES-256-GCM encrypted credentials, offline CameraX + ZXing QR scanning, and mobile display controls. Packaged via `.\scripts\package-android.ps1` to `artifacts/android/Pulsar.apk` (debug-signed for local device testing; physical handset verification pending).

See [Phase 7 Windows Desktop](docs/PHASE7.md) and [Phase 8 Android Mobile App](docs/PHASE8.md) for packaging, installation, and verification details.

From the repository root in PowerShell:

```powershell
npm.cmd --prefix frontend ci
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
dotnet run --project backend/Pulsar.Desktop -c Release -- --live-preview
```

This builds the dashboard and opens it with real Windows telemetry. For the WPF Connection Manager, omit `-- --live-preview`. Its Live Telemetry tab has an **Open Live Graphical Preview (Loopback)** button.

To compare the same build with fixture data, run this in a second PowerShell terminal and open `http://127.0.0.1:4173/`:

```powershell
npm.cmd --prefix frontend run preview -- --host 127.0.0.1 --port 4173 --strictPort
```

See [Phase 1 results](docs/PHASE1.md), [Phase 2.2 theme engine](docs/PHASE2.2.md) and [Phase 3 secure connection report](docs/PHASE3.md) for implementation details, verification results and deferred Android handset gates.

A WPF desktop application will sample the PC, follow the current Windows media session and process audio from the playback endpoint. Its embedded ASP.NET Core server will send hardware snapshots at about 1 Hz and 24 processed audio levels at about 25 Hz over SignalR. The Android app will package a React dashboard with Capacitor, with two swipeable screens, Performance and Now Playing.

Pairing begins with a QR on the PC and confirmation on the desktop. A native Android bridge will validate the PC's certificate, store the device credential and carry HTTPS/WSS traffic on the private LAN. Media controls will use Windows' active session, including compatible Spotify and YouTube Music sessions.

## Planning documents

| Document | What to review |
| --- | --- |
| [Requirements and compatibility](docs/REQUIREMENTS.md) | V1 scope, installed versions, dependency choices and Android build blocker |
| [Architecture](docs/ARCHITECTURE.md) | Monorepo layout, Windows integration limits, processing and application lifetime |
| [Dashboard design](docs/DESIGN.md) | Both screens, visual system, accessibility and desktop interactions |
| [API and events](docs/API.md) | Pairing routes, snapshot types, SignalR messages and media command behavior |
| [Security](docs/SECURITY.md) | LAN binding, certificate trust, enrollment, credential storage and revocation |
| [Roadmap](docs/ROADMAP.md) | Phases, blockers and approval gates |
| [Testing](docs/TESTING.md) | Automated and physical-device checks, timing and resource budgets |
| [Contributor guidance](AGENTS.md) | Working agreements and project boundaries |

## Environment summary

Node 22.13.0, npm 11.6.2 and .NET SDK 10.0.404 are present. The selected Capacitor 8 Android build needs Studio Otter 2025.2.1 or newer and Android platform 36. This workstation has Studio Meerkat and platforms 34 and 35. Android upgrades are deferred. [Capacitor Android requirements](https://capacitorjs.com/docs/updating/8-0)
