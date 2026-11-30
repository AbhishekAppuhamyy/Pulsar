# Phase 6.8 frontend recovery

The Windows dashboard is ready for owner visual review. The reference comparisons exercise the same gauge and spectrum renderers that the fixture and live application mount. The clips are silent captures of the production instrument canvases during real PC playback. They are encoded at up to 30 FPS. Judge high-refresh motion in the running dashboard.

[Live CPU needle recording](phase6.8/live-cpu.webm) · [Live Winamp recording](phase6.8/live-winamp.webm) · [Live Performance](phase6.8/live-defi.png) · [Live Now Playing](phase6.8/live-winamp.png) · [Live stereo meters](phase6.8/live-stereo.png)

## Phase 6.8.1 — graphical preview parity

**Open the live dashboard.** From the repository root, install dependencies on first setup, then launch the graphical preview. Stop any running Vite dev server before reinstalling dependencies on Windows because it can hold a native module open.

```powershell
npm.cmd --prefix frontend ci
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
dotnet run --project backend/Pulsar.Desktop -c Release -- --live-preview
```

The browser opens with a session token and shows **Live** in the header. The desktop manager opens the same dashboard from **Live Telemetry → Open Live Graphical Preview (Loopback)**. The Live Telemetry tab itself is a native WPF sensor readout. For a fixture comparison, run this in a second terminal and open the printed loopback URL.

```powershell
npm.cmd --prefix frontend run preview -- --port 4173 --strictPort
```

**Diagnosis.** Before editing, the fixture dev server loaded `/src/main.tsx`. Both running diagnostic hosts loaded `index-eZp6tRLc.js`. A production rebuild reproduced that JS filename and `index-CClIyTFc.css`. The checkout already had one React entry point, shell, settings dialog, theme registry and set of instruments. The previous launch instructions directed the owner to the native WPF tab. We could not reproduce an older graphical bundle on the existing hosts. Appearance preferences are origin-specific, so select the same presets and reduced-motion setting when comparing ports.

**Build defect and fix.** Desktop previously searched ancestors of its working directory for `frontend/dist/index.html`. Its build never ran Vite, and the host sent HTML without an explicit cache policy. That allowed an unrelated or stale build to be served. Desktop now type-checks and builds the frontend during every regular build and records that checkout's absolute dist path in assembly metadata. Both previews serve the same Vite output directly. Vite clears its output and emits content-hashed assets. The live host sends `no-store` for HTML and immutable caching for generated assets. Reload the live tab after a standalone frontend rebuild. Moving the checkout requires rebuilding Desktop.

**Verification on the reference PC.** The two HTTP origins returned byte-identical HTML, JavaScript and CSS. Both settings dialogs exposed seven performance presets and five music presets. At 915 × 412, the screenshots show matching gauge geometry, navigation, history panels, controls and spectrum layout. Live history fills as samples arrive.

| Screen | Fixture | Live |
| --- | --- | --- |
| Defi Blue & White | [Fixture performance](phase6.8/681-fixture-performance.png) | [Windows performance](phase6.8/681-live-performance.png) |
| Winamp Classic | [Fixture music](phase6.8/681-fixture-music.png) | [Windows music](phase6.8/681-live-music.png) |

The live dashboard showed CPU and GPU utilization and temperatures, memory, network throughput, Chrome media metadata and playback progress. All 100 sampled WASAPI frames were active and carried unequal stereo levels. The UI received `applied` for Play, Pause, Next and Previous. Play and Pause changed playback status, Next changed the title, and Previous could retain it. Connection loss cleared the displayed CPU reading and reconnection restored it. A diagnostic request without the token returned 401.

Source inspection confirmed 240 ms CPU/GPU smoothing and 250 ms RAM smoothing, 75/200 ms spectrum attack/release, 220 ms peak hold and 70/300 ms stereo attack/release. Both adapters feed targets to the existing engine. Three-second samples on each screen in each mode had 6.1 ms median and 6.2 ms p95 browser frame intervals. The longest fixture performance interval was 60.6 ms. Physical presentation still needs owner review.

The complete `scripts/verify.ps1` passed with zero build warnings, 81 backend tests and 27 frontend tests. The normal Release executable was running, so verification used separate output. To reopen this exact build from the repository root:

```powershell
& '.\.local\phase681-build\bin\Pulsar.Desktop\release\Pulsar.Desktop.exe' --live-preview
```

**Acceptance remains pending until the owner verifies the live UI.**

## What reproduced in the earlier Phase 6.8 recovery

The starting point was the owner's uncommitted Phase 6.8 Canvas rebuild, on top of `915b245`. Read-only history confirmed `7ce3003`, `1295cdf` and `8ad013d`. The earlier rebuild had already replaced the SVG performance cluster, analyzer, stereo meters, player, theme styles and animation libraries. Its predecessor is backed up under `.local/frontend-backup-pre68/`. A second backup, `.local/recovery-20261201-025521/`, preserves the incoming uncommitted source, packages, report and screenshots.

| Finding in the incoming code | Reproduction and correction |
| --- | --- |
| A zero-time frame snapped a moving needle to its target | In the controlled 0 to 100 step the engine returned 100 while the reference returned 0. The first frame after navigation or visibility resumption can have zero elapsed time. It now retains the previous display position. |
| Winamp painted a different instrument | At 60 Hz the first compared frame emitted 70 lit or peak rectangles versus 76 in the reference. Row count, pitch, thresholds, dim-segment cutoffs, palette and peak position differed. The renderer now uses the supplied 20-row geometry, continuous intensity and floating-point peak coordinates. |
| Peak and release arithmetic diverged | The incoming code snapped small differences, refreshed hold on equality and decayed at 0.85 full scale per second. It now compares the stored float level, uses a strict rise and hold deadline, and decays at 0.8 per second. |
| Live audio could freeze after a clean stream close | EOF exited without reporting loss or retrying. The client now signals unavailable, retries and rejects replayed sequence numbers in the same epoch. A watchdog handles stalled streams. Tests cover EOF, duplicate delivery, reconnect and teardown. |
| Disconnected hardware retained its last readings | The poller appended a gap but kept the previous sample and targets. It now clears unavailable readings and leaves a gap in the history. In browser offline testing the dashboard showed “Stale 5s” and CPU unavailable. Reconnection restored a measured 20% reading. |
| Animated canvases read layout on every frame | The three instrument renderers read client dimensions on every draw. ResizeObserver now supplies cached logical dimensions. Static artwork follows size, pixel ratio and theme changes. Changing palette alone no longer reallocates the visible canvas. |

These tests establish specific defects and their corrections. The earlier reports' FPS numbers alone cannot identify which defect the owner perceived. A physical display assessment remains open.

## Rendering and data flow

React owns navigation, settings, connection state, metadata and the bounded 60-sample history. Hardware and media snapshots are independent of the mutable animation buffers. Live telemetry is polled approximately once per second. Audio arrives through authenticated loopback SSE. Audio frames update targets directly, and the audio handler dispatches React state only when availability or channel layout changes. Fixture generation is gated separately. Both sources use the same production renderers.

One visible-screen requestAnimationFrame scheduler owns persistent CPU, GPU, RAM, 24 band and two stereo states. Hidden documents stop scheduling. Reduced motion updates directly on samples. Per-frame elapsed time is bounded at 50 ms. For a gauge, the displayed position advances by `(target - displayed) * (1 - exp(-dt / tau))`. CPU and GPU use 240 ms and RAM uses 250 ms. The needle sweeps from 135 to 405 degrees while the numerical dial shows the measured utilization.

Spectrum attack and release use 75 and 200 ms. Peaks hold for 220 ms. The brightness of row j is `clamp(level * 20 - j, 0, 1)`. Cached unlit rows sit underneath the illuminated rows, and the peak has an independent continuous position. Analog Hi-Fi uses the two normalized RMS meter fields, each with 70 ms attack and 300 ms release. Missing stereo data has its own unavailable state.

The desktop diagnostic response gained one optional processor display name read from Windows at host startup. The secure LAN protocol, authentication, capture providers, media command path, sample rates and DSP retain their existing contracts. [Wire and diagnostic contract](API.md)

## Audio investigation

The Realtek render endpoint reported 48 kHz stereo, 32-bit IEEE float. Windows retains a rolling 4,096-sample window, approximately 85 ms on this endpoint. A 40 ms publication timer analyzes the latest window, so the effective hop depends on elapsed time and arriving samples. The Hann-windowed FFT aggregates overlapping bin power into 24 logarithmic bands spanning 30 Hz to 18 kHz here. The DSP maps -72 to 0 dBFS to integer levels 0 through 255. The frontend divides by 255 exactly once. Stereo levels have a separate -60 to 0 dBFS RMS display mapping.

The diagnostic transport uses a one-frame latest-value channel and flushes each SSE message. In the active test, 100 of 100 frames were active, 98 carried unequal stereo levels, and no sequence number repeated. Browser-observed arrival intervals had a 45.4 ms median and 48.3 ms p95. In a separate paused sample all 100 frames were silent. The real signal and measured arrival times were passed to the independent reference renderer in the browser. There was no evidence supporting a change to backend normalization or smoothing. No captured PCM was stored, transmitted or included in either clip.

## Controlled and live verification

| Test | Evidence |
| --- | --- |
| A. Approved demonstration | An independent test-only copy runs the supplied gauge algorithm, analyzer and synthetic formula on timestamped targets. |
| B. Production instruments | Identical target changes at 60, 120 and 165 Hz. Tests check the actual Canvas needle rotation throughout a 0 to 100 to 10 utilization sequence. Spectrum levels and peaks match the reference at every tested frame. |
| C. Controlled normalized spectrum | Both renderers receive the same 40 ms target sequence, controlled full-scale transient and subsequent silence. Sampled Canvas draw commands match by column for rectangle geometry, color, fractional alpha and peak position. The comparison covers drawing commands, not physical pixels. |
| D. Reference on real Windows frames | During playback the independent browser reference reached a maximum normalized level of 0.767 across the active sample window. During the separate silent run its maximum was zero. |
| E. Complete application | Actual CPU/GPU movement, processor identification, ASUS read-only CPU temperature, live spectrum, independent stereo data and GSMTC playback were exercised. Play and Pause changed the reported state. Next changed the title. Previous was accepted on a capable session and retained the same title. In a separate session state it was disabled. Playback was left paused. Fullscreen, phone viewport rotation, theme switching and network loss/recovery were exercised. |

The full `scripts/verify.ps1` passed with a Release build, zero warnings, 81 backend tests and 27 frontend tests. It ran with `UseArtifactsOutput=true` and `ArtifactsPath=.local/recovery-build` (absolute path) because an already-running owner instance held the standard Release executable open. The script includes locked dependency installation, lint, type checking and the Vite production build.

## Timing and resources

Reference machine: Windows 11, Core i7-13650HX, RTX 4060 Laptop GPU, 16 GB, 165 Hz panel. Edge 158.0.4370.45. .NET SDK 10.0.404. Node 22.13.0. Browser checks used the built app in an isolated Edge process, 915 × 412 and 412 × 915 CSS pixels, DPR 1. Windows reported approximately 94% memory utilization during the live UI run.

| Measurement | Result |
| --- | --- |
| Fixture Defi and Winamp, separate 3 s windows | 496 rAF intervals each, median 6.1 ms, p95 6.2 ms, maximum 6.3 ms |
| Live Winamp, 3 s | 496 intervals, median 6.1 ms, p95 6.2 ms, maximum 6.5 ms |
| Browser renderer during that live window | 267 ms main-thread task time, 3.27 MiB used JS heap, 6 layouts, 6 React root commits, zero observed long tasks. The p95 instrumented rAF callback duration was 0.2 ms across application and measurement callbacks. JS heap excludes canvas backing stores and GPU allocations. |
| Separate headless fixture compositor trace, 3.1 s | 496 display draw-and-swap events, 6.06 ms median and 6.16 ms p95 between swaps. Trace also emitted 29 DroppedFrame events and 8 FramePresented events. These event streams have different scopes. A physical dropped-frame percentage cannot be derived from these counts. |
| Windows provider process, separate quiet-output probe | 0.36% mean host CPU, 98.9 MiB private memory, 130.1 MiB working set, 149 spectrum frames during the six-second check. This is a short quiet-load measurement. |

Hardware display presentation, sustained playback resource use, Android WebView timing and the owner's assessment of the movement remain independent acceptance gates. There is no Android package or Phase 7 installer in this recovery.

## Theme evidence

| Performance | Music |
| --- | --- |
| [Defi Blue & White](phase6.8/perf-defi-landscape.png) · white face, blue sweep and metallic bezel | [Winamp Classic](phase6.8/music-winamp-landscape.png) · green, yellow and red segmented LEDs |
| [Classic Pulsar](phase6.8/perf-classic-landscape.png) · blue cockpit dials | [Vintage VFD](phase6.8/music-vintage-landscape.png) · cyan fluorescent segments |
| [JDM Racing](phase6.8/perf-jdm-landscape.png) · dark dial and red needle | [Amber Stereo](phase6.8/music-amber-landscape.png) · amber head unit |
| [Sport Chrono](phase6.8/perf-chrono-landscape.png) · metallic chronograph and yellow needle | [Alpine Stereo](phase6.8/music-alpine-landscape.png) · blue, cyan and lime spectrum |
| [M Digital](phase6.8/perf-digital-landscape.png) · angular digital load rail | [Analog Hi-Fi](phase6.8/music-analog-landscape.png) · twin RMS dBFS needles |
| [Formula Racing](phase6.8/perf-formula-landscape.png) · segmented shift-light rail | |
| [Cyberpunk](phase6.8/perf-cyber-landscape.png) · octagonal cyan cockpit | |

[Defi portrait](phase6.8/perf-defi-portrait.png) · [Winamp portrait](phase6.8/music-winamp-portrait.png)

## Earlier recovery launch

From the repository root, the normal live launch is

```powershell
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
dotnet run --project backend/Pulsar.Desktop/Pulsar.Desktop.csproj -c Release -- --live-preview
```

Use the private URL printed by that instance. If the standard executable is still held open, the independently verified build can be launched directly from the repository root

```powershell
& '.\.local\recovery-build\bin\Pulsar.Desktop\release\Pulsar.Desktop.exe' --live-preview
```

For the fixture preview

```powershell
npm.cmd --prefix frontend run build
npm.cmd --prefix frontend run preview -- --port 4173
```

Open the fixture address printed by Vite. In the live browser tab, select Defi and Winamp with original colors and reduced motion off. Watch a real CPU load change, play a familiar track, and compare the needle sweep, leading LED brightness and peak return to the demonstrations. Switch to Analog Hi-Fi, pause all PC playback to inspect decay, and resume. Try a second media session or GPU if available. Rotate the viewport, switch presets, enable reduced motion and reload to check saved preferences. Use the visible application for the final high-refresh judgment.
