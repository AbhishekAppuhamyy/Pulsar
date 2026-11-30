# Phase 6 · Real Audio Visualization

Phase 6 replaces the placeholder unavailable audio state in live mode with real-time **Windows WASAPI render loopback capture**, a deterministic **4,096-sample Hann-windowed 24-band FFT**, and **independent left/right stereo dBFS RMS & peak measurements** driving all five music styles (`Vintage VFD`, `Amber Stereo`, `Winamp Classic`, `Alpine Stereo`, `Analog Hi-Fi`) over both the authenticated SignalR hub and the loopback-only live graphical preview.

## Audio capture architecture

- **Windows WASAPI render loopback (`backend/Pulsar.Desktop/WindowsAudioCaptureProvider.cs`)**:
  - Uses the already-pinned `NAudio.Wasapi` (`3.3.0`) `WasapiRecorderBuilder().WithDevice(device).WithLoopbackCapture().Build()` on the default `DataFlow.Render` / `Role.Multimedia` playback endpoint (never microphone input).
  - Captures actual Windows PC playback output independently of the selected GSMTC media session (music players, browsers, games and system audio all drive the visualizer).
  - Handles IEEE float32 (`WAVE_FORMAT_EXTENSIBLE` / `IeeeFloat`) and 16-bit integer PCM mix formats dynamically across mono, stereo and multi-channel layouts.
  - **Zero-copy, non-blocking callback**: `OnDataAvailable(ReadOnlySpan<byte>, AudioClientBufferFlags, long, long)` copies directly into pre-allocated ring buffers in `AudioSpectrumProcessor` with zero heap allocations and immediately handles `AudioClientBufferFlags.Silent`.
  - **Automatic device-change recovery**: checks the default render endpoint ID once per second and handles `RecordingStopped` events; on device switch (speakers ↔ wired headphones ↔ Bluetooth) or disconnect, clears old ring buffers and reopens with bounded backoff (1s → 2s → 5s).
  - **On-demand capture lifecycle**: WASAPI capture starts only when at least one SignalR `Subscribe(spectrum: true)` client or live preview Now Playing view is active, and stops/disposes the capture device when the last consumer disconnects.
  - **Silence tail draining**: because Windows WASAPI loopback stops firing callbacks when no audio is playing, the 25 Hz DSP loop feeds silent frames after 60 ms without callbacks so bars and needles smoothly settle to `state: "silence"` (`0`).
  - **Privacy & security**: raw PCM is processed strictly in memory and discarded; only 24 bounded integers (`0–255`) and scalar stereo dBFS/level fields are transmitted over SignalR or the token-protected loopback SSE route (`GET /api/diagnostic/audio`).

## FFT implementation details (`backend/Pulsar.Core/AudioDsp.cs`)

- **Algorithm**: Iterative radix-2 Cooley-Tukey FFT (`FftSize = 4096`) with precomputed Hann window (`0.5 * (1 - cos(2πn / (N - 1)))`).
- **Resolution & window latency**:
  - At `48,000 Hz`: `85.33 ms` analysis window, `11.72 Hz` bin spacing, `40 ms` (25 Hz) output cadence.
  - At `44,100 Hz`: `92.88 ms` analysis window, `10.77 Hz` bin spacing.
- **Normalization & dB scaling**:
  - Single-sided Hann coherent-gain amplitude scaling (`4.0 / 4096`), fractional bin overlap across band edges, RMS power aggregation per band, converted to `dBFS = 20 * log10(amplitude)`, linearly mapped from `[-72 dBFS, 0 dBFS]` into integers `[0, 255]` and clamped.
  - Non-finite samples (`NaN`, `±Infinity`) are sanitized to `0`; out-of-range samples are clamped to `[-1.0, 1.0]`.

### 24 logarithmically spaced frequency bands (48 kHz example: 30 Hz – 18,000 Hz, constrained by Nyquist)

| Band | Low (Hz) | High (Hz) | Band | Low (Hz) | High (Hz) | Band | Low (Hz) | High (Hz) |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 0 | 30.0 | 39.2 | 8 | 253.2 | 330.7 | 16 | 2,136.6 | 2,790.5 |
| 1 | 39.2 | 51.2 | 9 | 330.7 | 431.9 | 17 | 2,790.5 | 3,644.6 |
| 2 | 51.2 | 66.8 | 10 | 431.9 | 564.0 | 18 | 3,644.6 | 4,760.1 |
| 3 | 66.8 | 87.3 | 11 | 564.0 | 736.7 | 19 | 4,760.1 | 6,217.0 |
| 4 | 87.3 | 114.0 | 12 | 736.7 | 962.2 | 20 | 6,217.0 | 8,119.9 |
| 5 | 114.0 | 148.9 | 13 | 962.2 | 1,256.7 | 21 | 8,119.9 | 10,605.2 |
| 6 | 148.9 | 194.5 | 14 | 1,256.7 | 1,641.3 | 22 | 10,605.2 | 13,851.3 |
| 7 | 194.5 | 253.2 | 15 | 1,641.3 | 2,136.6 | 23 | 13,851.3 | 18,000.0 |

## Production stereo measurement contract (`StereoMeterData`)

Added as an optional V1 field `stereo` on `SpectrumFrameData` (preserving 100% compatibility with the 24-band `SpectrumFrame` contract):

| Field | Type / Units | Meaning |
| --- | --- | --- |
| `channelLayout` | `"stereo" \| "mono" \| "unsupported"` | Explicit channel layout; mono is never misrepresented as independent stereo |
| `leftRmsDbfs`, `rightRmsDbfs` | `number \| null` (dBFS, `-72.0` to `0.0`) | Independent per-channel RMS over the `integrationWindowMs` window (`~85 ms` at 48 kHz), computed directly from L/R ring buffers (never from mono FFT) |
| `leftPeakDbfs`, `rightPeakDbfs` | `number \| null` (dBFS, `-72.0` to `0.0`) | Independent per-channel sample peak over the same window |
| `leftLevel`, `rightLevel` | `number` (`0.0` to `1.0`) | Normalized display level mapped from `[-60.0 dBFS, 0.0 dBFS]` with `-60.0 dBFS` silence floor |
| `integrationWindowMs` | `number` (ms) | Actual integration window (`4096 / sampleRate * 1000`) |
| `silenceFloorDbfs` | `number` (`-60.0`) | Silence floor below which display level settles to `0.0` |

In live mode, `Analog Hi-Fi` labels its meters **`PC output · L/R dBFS RMS`** (or **`PC output · Mono dBFS RMS`** for mono endpoints, or **`Audio output unavailable`** when no endpoint is active) and does not claim calibrated analog VU ballistics.

## Verification results & benchmarks (`LAPTOP-VK4BQD08`, Standard User)

- **Automated build & tests (`.\scripts\verify.ps1`)**:
  - Locked NuGet restore & all 4 `.NET 10` Release builds (`-warnaserror`): **0 warnings, 0 errors**, zero new NuGet or npm packages.
  - **xUnit**: **80 / 80 passed** (including 10 new DSP & stereo tests in [AudioDspTests.cs](../backend/Pulsar.Tests/AudioDspTests.cs) verifying 100 Hz / 1 kHz / 8 kHz sine placement across 44.1 / 48 / 96 kHz, silence draining, `NaN`/`Infinity`/clipping safety, independent L/R stereo separation, mono layout, PCM16 ingestion and unavailable frames).
  - **Frontend**: `npm ci`, ESLint, strict `tsc --noEmit`, Vite production build, and **19 / 19 Vitest tests** passed (including [Player.test.tsx](../frontend/src/Player.test.tsx) covering all 5 music styles, stereo/mono/unavailable `Analog Hi-Fi` labels and 24-band spectrum payload validation).
- **Live Windows WASAPI diagnostic (`--audio-check 3`)**:
  - Detected endpoint: **`Speakers (Realtek(R) Audio)`**, `WAVE_FORMAT_EXTENSIBLE IEEE_FLOAT 48000Hz 2 channels 32 bit`.
  - Capture active (`IsCapturing: True`), clean `state: "silence"` with 24 zero bands and `channelLayout: "stereo"` (`integrationWindowMs: 85`, `silenceFloorDbfs: -60`) during silence.
  - **CPU & memory benchmark**: **`MeanHostCpu = 0.67%`** (`≤ 3%` active spectrum budget), **`PrivateMem = 99.6 MiB`** (`≤ 150 MiB` budget), `WorkingSet = 137.0 MiB`.
- **Interactive music playback & device-switching checks**:
  - No active Spotify / YouTube Music audio playback or physical headphone switching occurred during automated execution; interactive verification steps are provided below.

## Exact startup and testing instructions

```powershell
# 1. Full repository verification
.\scripts\verify.ps1

# 2. Launch live graphical dashboard (Performance + Now Playing with real WASAPI FFT & stereo)
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
dotnet run --project backend/Pulsar.Desktop -c Release -- --live-preview

# 3. Swipe to "Now Playing", play music in Spotify / YouTube Music / browser / games,
#    verify all 5 music styles (Vintage VFD, Amber Stereo, Winamp Classic, Alpine Stereo, Analog Hi-Fi),
#    stop playback to verify silence decay, and switch output device (speakers <-> headphones).

# 4. Run 3-second WASAPI endpoint & CPU/memory diagnostic
dotnet run --project backend/Pulsar.Desktop -c Release -- --audio-check 3 audio-report.txt
```

## Remaining limitations

- **Exclusive-mode / DRM audio**: Applications using exclusive-mode WASAPI or hardware-protected DRM paths may yield silence on shared-mode loopback.
- **Physical handset audio streaming**: SignalR already carries the 24-band + stereo `SpectrumFrame` over authenticated TLS/WSS; Android native rendering and physical LAN latency proof remain scheduled for Phase 8.
