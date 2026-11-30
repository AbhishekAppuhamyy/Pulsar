# Architecture

Pulsar runs one Windows process in the signed-in user's session. WPF owns its lifetime and starts an embedded ASP.NET Core host. Each paired phone runs a packaged React dashboard. All Windows acquisition and FFT work is shared across phones.

```mermaid
flowchart LR
    H[Hardware and network counters] --> W[Windows providers]
    M[Windows media session] <--> W
    A[WASAPI render endpoint] --> F[Windowed FFT on PC]
    W <--> S[In-process application services]
    F -->|24 levels| S
    D[WPF and tray] <--> S
    S <--> K[Kestrel and SignalR]
    K <-->|Pinned HTTPS and WSS| B[Android native Capacitor bridge]
    B <-->|Typed events and actions| R[React dashboard]
```

## Planned repository

| Path | Responsibility and dependency direction |
| --- | --- |
| `frontend/` | Vite/TypeScript application. `src/screens/` owns Performance and Now Playing, `src/components/` the gauges, graphs and canvas, `src/transport/` typed bridge and fixture adapters. `android/` contains the Capacitor project and native pairing/SignalR plugin. |
| `backend/Pulsar.Core/` | Plain `net10.0`. Domain snapshots, V1 DTOs, provider interfaces, rate calculations and spectrum aggregation. Receives numeric data through interfaces. |
| `backend/Pulsar.Server/` | `net10.0` hostable library referencing Core and `Microsoft.AspNetCore.App`. Endpoint registration, authentication, hub, subscription fan-out and command dispatch. |
| `backend/Pulsar.Desktop/` | WPF `WinExe`, `net10.0-windows10.0.19041.0`, `UseWPF`. References Core and Server. Owns Windows adapters, per-user protected storage, local approval UI, tray icon and startup preference. The TFM selects a Windows API surface. V1 deployment targets Windows 11 x64. |
| `backend/Pulsar.Tests/` | xUnit v3. Exercise Core and Server with deterministic sources. Windows-targeted integration coverage runs alongside those tests and explicitly selects live adapters. |
| `docs/`, `scripts/` | Product, design, protocol and test decisions. Future PowerShell scripts provide reproducible build and verification entry points. |

After approval, place one solution at the root for the four backend projects, pin the SDK in `global.json`, centralize NuGet package versions and keep npm's lockfile in `frontend/`. Package fonts and web assets in the APK. A browser fixture mode allows UI development before the Android build is available.

## Windows providers

| Input | Acquisition and selection | Behavior at the boundary |
| --- | --- | --- |
| CPU and GPU | LibreHardwareMonitor refresh on one worker every second. CPU package load and temperature where available. Choose the discrete GPU on the reference PC, allow local selection, keep its stable adapter ID and label. Read load and core temperature from the same GPU. | Some sensors require admin rights or a low-level driver such as PawnIO. OEM firmware, drivers and a sleeping dGPU can hide values. Remain a standard user. Use Windows system-time deltas for aggregate CPU load when needed. Missing GPU load or temperature is nullable. [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) |
| RAM | Windows physical total and available bytes from GlobalMemoryStatusEx. Used = total minus available. | Use one sample for total, used and percentage. The OS may reclaim cached memory. [Windows memory API](https://learn.microsoft.com/en-us/windows/win32/api/sysinfoapi/nf-sysinfoapi-globalmemorystatusex) |
| Network | Byte-counter deltas for the selected physical LAN adapter divided by monotonic elapsed seconds. Receive is download, send is upload. | Exclude virtual, loopback and unrelated adapters. First read, counter reset, adapter switch or resume starts a new baseline. Emit null for that interval. |
| Media | Request the GSMTC manager in the interactive session. Follow GetCurrentSession, subscribe to current-session, playback, timeline and metadata changes. Serialize selection and control dispatch. Give each new session an opaque instance ID. | Only participating apps expose SMTC. Browser playback may identify the browser as the source. Titles, artist, duration, timeline updates and individual controls may be absent. Check capabilities and the result of each Try operation. Spotify and YouTube Music need fixture and real-session coverage. The API arrived in Windows 10 1809 and declares globalMediaControl. Verify access from the intended unpackaged WPF deployment. Evaluate package identity and the manifest capability if that test fails. [Manager](https://learn.microsoft.com/en-us/uwp/api/windows.media.control.globalsystemmediatransportcontrolssessionmanager) · [Session API](https://learn.microsoft.com/en-us/uwp/api/windows.media.control.globalsystemmediatransportcontrolssession) |
| Audio | Shared-mode WASAPI loopback on the default multimedia render endpoint. Consume the actual mix format and channels. Downmix and window PCM in memory, then process locally. | The endpoint mix includes system sounds and other apps. Exclusive output, protected playback, remote sessions, unplugging and endpoint changes may yield silence or capture loss. DRM can produce indistinguishable silence. Reopen on device/format change with bounded backoff. [Microsoft loopback semantics](https://learn.microsoft.com/en-us/windows/win32/coreaudio/loopback-recording) |

## Timing and lifetime

- A cancellable worker samples hardware at 1 Hz using a monotonic clock. Publish an immutable snapshot. The phone retains 60 one-second samples for charts. A provider failure leaves other fields live.
- The audio callback copies only into a bounded memory buffer. A DSP worker converts samples to mono and applies a 4,096-sample Hann window to the latest window at 25 Hz. Aggregate power into 24 log-spaced bands from 40 Hz to the lesser of 16 kHz and Nyquist. Normalize against full scale, map −72 to 0 dBFS into 0–255 and clamp. Use fractional bin overlap at band edges. The wire carries only these band levels.
- An open, healthy endpoint with no samples for a window yields silence after its buffered tail drains. A failed endpoint reports unavailable. Clear old buffers on discontinuity. Activate capture for visible Now Playing subscribers and release it when the last leaves. Hold peaks and animate between frames on the phone.
- Cache one metric and one media snapshot. Use bounded, latest-frame delivery per spectrum subscriber. A slow phone may skip frames. Keep reliable control replies independent of the audio producer. Disconnect clients that cannot drain bounded sends. Events carry per-stream sequence numbers and a host epoch.
- On network loss, suspend the listener until the approved interface is eligible. On sleep/resume, re-baseline counters, reopen providers and recheck trust and sessions. On sign-out or Quit, stop accepting clients, cancel workers, detach handlers and release the capture endpoint, tray icon and host. Closing the window keeps the tray process running.
- Store settings, approved device records and certificate references locally per Windows user. Persist changes atomically. Keep telemetry, media snapshots, short-lived tokens, pending approvals and command receipts in memory. Native Android code owns credentials and network connections. React only receives display data and bounded command results.
- Use a per-user single-instance guard so an opt-in startup launch and a manual launch share the same tray host. For the planned unpackaged build, the startup toggle manages Pulsar's own current-user Run entry. Starting in the tray waits for an eligible network before binding.

The signed-in desktop and Android client are the deployment units. The historical graphs cover the active phone session. The desktop can continue hardware monitoring with the window closed (full tray persistence is scheduled for Phase 7).

## Phase 3 implementation status

- `Pulsar.Core` defines the V1 wire contracts (`ProtocolModels.cs`, `ProtocolConstants.cs`), base64url/SHA-256/subnet helpers (`CryptoHelpers.cs`), provider and storage interfaces (`Interfaces.cs`), and `DeterministicFixtureProvider` for deterministic server-side telemetry, media and spectrum streams during Phase 3.
- `Pulsar.Server` implements `PulsarServerHost` (embedded Kestrel with TLS 1.2/1.3, 4 KiB request body cap, `Cache-Control: no-store`, browser `Origin` rejection and on-link IPv4 subnet validation), `TlsCertificateManager`, `DeviceSecurityService`, `ConnectionRegistry`, `PulsarRateLimiter`, `MediaCommandCoordinator`, `DashboardHub` (WebSockets-only SignalR) and `StreamBroadcaster` (bounded latest-frame spectrum channel and idle ticket-expiry sweeper).
- `Pulsar.Desktop` composes `PulsarServerHost` in-process inside WPF with `DpapiDeviceGrantStore` (`CryptProtectData` per-user DPAPI + atomic file replacement + user ACLs), `FileHostIdentityStore`, `WindowsCertificateStore` (non-exportable per-user Windows CNG RSA-2048 key + local `.cer` without touching system trust stores), `WindowsNetworkInterfaceService` (private RFC 1918 IPv4 detection via Windows Network List Manager and fail-closed suspension on network changes) and `ConnectionWindow` (explicit start/stop, pairing window, confirmation code approval/denial, device revocation and Phase 1 provider diagnostics).
