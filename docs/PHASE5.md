# Phase 5 · Windows Media Integration

Phase 5 replaces simulated Now Playing metadata and playback commands in Pulsar Desktop and the live loopback graphical preview with real **Windows Global System Media Transport Controls (GSMTC)** integration. All five music display styles, all six hardware Performance styles, Phase 4.1 read-only ASUS ATKACPI CPU temperature monitoring, and Phase 3 authentication/TLS security are preserved untouched.

## Implementation summary

- **Core media models & deterministic timeline helpers (`backend/Pulsar.Core/`)**:
  - `ProtocolModels.cs`: extended `MediaData` with optional V1 field `album` (preserving full backward compatibility with V1 fields).
  - `MediaModels.cs`: added `MediaSessionSummary`, `MediaStateSnapshot`, canonical `NoSessionData` / `UnavailableData` states, `MediaTimelineHelper.ProjectPositionMs` (projects playback position to `sampledAt` while playing, clamps to duration, and stays frozen when paused/stopped/unknown) and `MediaTimelineHelper.FormatSourceAppName` (maps common Windows AppUserModelIds such as Spotify, Edge, Chrome, Firefox, Brave, Opera, VLC and Windows Media Player to readable labels without external APIs).
- **Windows GSMTC provider (`backend/Pulsar.Desktop/WindowsMediaProvider.cs`)**:
  - Uses `GlobalSystemMediaTransportControlsSessionManager.RequestAsync()` in the interactive standard-user session.
  - Subscribes to `CurrentSessionChanged`, `SessionsChanged`, `MediaPropertiesChanged`, `PlaybackInfoChanged` and `TimelinePropertiesChanged`.
  - Assigns each live GSMTC session an opaque UUID `SessionId` and prunes closed sessions so stale commands can never redirect to a different session (`sessionChanged`).
  - Supports multiple concurrent media sessions with automatic active-session tracking (`GetCurrentSession()`) and explicit manual session selection (`SelectSession(sessionId)` / `"auto"`).
  - Runs a 5-second periodic position-correction timer while playing.
  - Executes serialized capability-aware playback commands (`TryPlayAsync`, `TryPauseAsync`, `TryTogglePlayPauseAsync`, `TrySkipPreviousAsync`, `TrySkipNextAsync`), returning `applied`, `unsupported`, `sessionChanged`, `unavailable` or `invalidRequest`.
- **Desktop, SignalR & live diagnostic integration (`backend/Pulsar.Desktop/`)**:
  - `WindowsTelemetryProvider.cs`: wires `WindowsMediaProvider` into `IPulsarDataProvider` (`LatestMedia`, `MediaPublished`, `ExecuteMediaCommandAsync`) so authenticated SignalR clients (`DashboardHub.ControlMedia` via `MediaCommandCoordinator`) control real Windows media sessions under Phase 3 Bearer auth, revocation, rate limiting and 2-minute `(deviceId, requestId)` idempotency.
  - **Audio visualization boundary (Phase 6 pending)**: `WindowsTelemetryProvider` emits `SpectrumFrameData(state: "unavailable", bands: 24 zeros)` in live mode—never sending simulated spectrum as live audio.
  - `LocalDiagnosticPreviewHost.cs`: extends `/api/diagnostic/telemetry` with real `snapshot.media`, `availableMediaSessions` and `selectedMediaSessionId`, and adds token-protected loopback-only routes `POST /api/diagnostic/media/session` and `POST /api/diagnostic/media/control`.
  - `ConnectionWindow.cs` & `Program.cs`: displays live Windows media summary in the **Live Telemetry** tab and adds a read-only `--media-check <output>` CLI diagnostic.
- **Now Playing dashboard (`frontend/src/`)**:
  - `transport/protocol.ts`, `Player.tsx`, `main.tsx`: connects all five music styles (`Vintage VFD`, `Amber Stereo`, `Winamp Classic`, `Alpine Stereo`, `Analog Hi-Fi`) to live GSMTC metadata, album info, client-side timeline interpolation, capability-aware Play/Pause/Prev/Next buttons and a **Media session** selector in live mode.
  - Explicitly displays unavailable audio visualization (`Audio visualizer pending Phase 6` / parked Analog Hi-Fi needles with `Audio output unavailable`) in live mode until Phase 6.
  - Preserves the separate fixture preview (`http://127.0.0.1:4173/` and `http://127.0.0.1:5173/`) with simulated tracks and fixture spectrum animations completely unchanged.

## Supported media applications

Any Windows application exposing standard GSMTC sessions works without API keys or cloud services, including:
- Spotify desktop app (`Spotify`)
- YouTube Music / web players in Microsoft Edge, Google Chrome, Firefox, Brave and Opera
- Windows Media Player, VLC, foobar2000, Apple Music and TIDAL

## Verification results

- **Automated build & tests (`.\scripts\verify.ps1`)**:
  - Locked NuGet restore & all 4 `.NET 10` Release builds (`-warnaserror`): **0 warnings, 0 errors**, zero new dependencies.
  - **xUnit**: **70 / 70 passed** (including 11 new tests in [MediaTimelineHelperTests.cs](../backend/Pulsar.Tests/MediaTimelineHelperTests.cs) plus all Phase 3 unauthorized/revoked `ControlMedia` rejection tests in [SecureConnectionTests.cs](../backend/Pulsar.Tests/SecureConnectionTests.cs)).
  - **Frontend**: `npm ci`, ESLint, strict `tsc --noEmit`, Vite production build, and **17 / 17 Vitest tests** passed (including [Player.test.tsx](../frontend/src/Player.test.tsx) covering all 5 music styles, `noSession`, `paused`, missing metadata, unknown duration, unsupported commands, disconnected state and the Phase 6 audio boundary).
- **Live PC diagnostics on `LAPTOP-VK4BQD08` (standard user)**:
  - `Pulsar.Desktop --media-check`: unpackaged WPF initialized GSMTC cleanly and verified `availability: "noSession"`, `AvailableSessions (0)` and all capabilities disabled when no player was open.
  - `Pulsar.Desktop --telemetry-check 3`: verified Phase 4.1 hardware telemetry intact (`CPU=12.9%–16.3%`, `Temp=64.0–74.0 °C` via `ASUS System Control Interface (ATKACPI Read-Only)`, `RTX 4060 26%–29% / 44.0 °C`, `Intel UHD` detected, `RAM 14.53 / 15.63 GiB`, `Wi-Fi` throughput, `Unavailable: {}`).
  - **Resource footprint**: `MeanHostCpu = 0.78%` (`≤ 1%` budget), `PrivateMem = 99.9 MiB` (`≤ 150 MiB` budget), `WorkingSet = 136.9 MiB`.
- **Manual interactive playback verification required**:
  - No active Spotify or YouTube Music playback was running during automated execution. Active Spotify / YouTube Music track changes, Play/Pause/Prev/Next dispatch, multi-session switching and closing a live player require interactive playback by the owner using the commands below.

## Known media session limitations

- Browser tabs (e.g., YouTube Music in Edge or Chrome) identify the browser (`Microsoft Edge` / `Google Chrome`) via `SourceAppUserModelId`; GSMTC does not expose browser tab URLs.
- Individual players control which capabilities (`canPrevious`, `canPlay`, `canPause`, `canNext`) and timeline properties (`durationMs`, `positionMs`) they publish; Pulsar strictly reflects those reported capabilities and displays `—` for unavailable timeline values.

## Exact startup and testing instructions

```powershell
# 1. Full repository verification
.\scripts\verify.ps1

# 2. Launch live graphical dashboard (Performance + Now Playing with real Windows GSMTC)
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
dotnet run --project backend/Pulsar.Desktop -c Release -- --live-preview

# 3. Start playback in Spotify and/or YouTube Music (Edge/Chrome), swipe to "Now Playing",
#    test Play/Pause/Prev/Next, switch between all 5 music styles, and switch active sessions
#    in Settings -> Media session.

# 4. Read-only GSMTC snapshot check from PowerShell
dotnet run --project backend/Pulsar.Desktop -c Release -- --media-check media-report.txt
```

## Bug fix · Playback controls (Previous / Play / Pause / Next) not controlling active media

- **Root cause**: `WindowsMediaProvider` originally mapped `GlobalSystemMediaTransportControlsSession` instances to opaque UUID `SessionId`s using `Dictionary<GlobalSystemMediaTransportControlsSession, string>(ReferenceEqualityComparer.Instance)`. In C#/WinRT (`CsWinRT`), every call to `_manager.GetSessions()` and `_manager.GetCurrentSession()` returns a new managed RCW wrapper instance for the same underlying Windows session. As a result, `SelectedSessionId` differed from `AvailableSessions[0].SessionId` even within the same refresh, and `FindLiveSessionById(request.SessionId)` pruned the previous wrapper and returned `null` (`sessionChanged`) on every command. In addition, the frontend `controlLiveMedia()` handler did not surface non-`applied` command results to the user.
- **Fix**:
  - Added deterministic [MediaSessionIdentityTracker](../backend/Pulsar.Core/MediaModels.cs) keyed by stable `(SourceAppUserModelId, occurrenceIndex)` so live Windows sessions retain a consistent opaque UUID `SessionId` across WinRT wrapper recreations while still pruning closed sessions immediately so stale commands return `sessionChanged`.
  - Updated [WindowsMediaProvider.cs](../backend/Pulsar.Desktop/WindowsMediaProvider.cs) to use `MediaSessionIdentityTracker`, resolve `GetCurrentSession()` cleanly by app/metadata identity, avoid churning event subscriptions on refresh, and fall back from `TryPlayAsync` / `TryPauseAsync` to `TryTogglePlayPauseAsync` when advertised by a player.
  - Updated [main.tsx](../frontend/src/main.tsx) and [Player.tsx](../frontend/src/Player.tsx) to inspect `ControlMediaResult.status`, display a clear `role="status"` error message when a command fails or is unsupported without falsely changing local playback state, and refresh from confirmed Windows GSMTC state after `applied`.
  - Added regression tests in [MediaTimelineHelperTests.cs](../backend/Pulsar.Tests/MediaTimelineHelperTests.cs) and [Player.test.tsx](../frontend/src/Player.test.tsx).
- **Live active playback verification (`LAPTOP-VK4BQD08`, Google Chrome session `Movin' To The Sun — Ultra Naté`)**:
  - `SelectedSessionId` matched `AvailableSessions[0].SessionId` (`[Active]`).
  - Unauthenticated `POST /api/diagnostic/media/control`: rejected with **`401`**.
  - Stale `sessionId`: rejected with **`sessionChanged`**.
  - `play`: returned **`applied`** and transitioned actual Chrome playback from `paused` (`77,046 ms`) to **`playing`** (`80,855 ms`).
  - `pause`: returned **`applied`** and transitioned actual Chrome playback back to **`paused`** (`82,100 ms`, `canPlay=True`, `canPause=False`).

## Remaining Phase 6 requirements

- Implement WASAPI shared-mode render loopback capture (`NAudio.Wasapi`), 4,096-sample Hann-windowed FFT, 24 log-spaced bands (40 Hz–16 kHz, 0–255 at 25 Hz) and an approved independent stereo amplitude contract for Analog Hi-Fi without transmitting or persisting raw PCM.
