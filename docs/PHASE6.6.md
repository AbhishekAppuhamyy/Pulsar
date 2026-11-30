# Phase 6.6 — Critical Rendering Performance Optimization

## 1. Last Known Smooth Revision & Baseline Investigation

- **Last known smooth Git revision before UI redesigns**: `7ce3003` (*"Fix GSMTC session identity tracking so playback controls work reliably"*, immediately prior to `36ec862` and `1295cdf`).
- **Profiling methodology**: Detached Git worktree (`7ce3003`) vs. pre-optimization HEAD (`1295cdf`) vs. optimized Phase 6.6, profiled via Chrome DevTools Protocol (`Performance.getMetrics`, `PerformanceObserver('longtask')`, and `requestAnimationFrame` delta distribution over 4,000 ms windows at `2x` DPR) in Microsoft Edge on the reference ASUS ROG Strix (`LAPTOP-VK4BQD08`, Intel Core i7-13650HX, NVIDIA RTX 4060 Laptop GPU, 165 Hz display, Windows 11 x64).
- **System memory context**: Reference laptop was operating at **96.7% physical RAM utilization** during live benchmarks; all measurements reflect real high-memory pressure rather than an unloaded synthetic machine.

---

## 2. Identified Root Causes

1. **Performance Dashboard — 57 Full Browser Layouts & Style Recalculations Per Second (`229` in 4 s, `415 ms` main-thread task time)**:
   - `Dial` in `frontend/src/Performance.tsx` mutated `arc.current.style.strokeDasharray = v + ' 100'` on every animation frame (forcing `RecalcStyle` + `Layout` + full SVG repaint on every frame) and rewrote `number.current.textContent` on every frame even when the rounded integer had not changed (triggering SVG text layout on every frame).
   - `Dial` and `Scope` were not wrapped in `React.memo`, and `themeTokens(...)` allocated a new inline CSS variable object on every render.
   - `repeating-linear-gradient(45deg / -45deg)` carbon-fiber and `repeating-linear-gradient(90deg / 0deg)` brushed-metal textures on top-level containers forced expensive full-area gradient rasterization whenever child instruments repainted.
   - Residual `filter: drop-shadow(...)` remained in `frontend/src/style.css` on `.brand svg` and `.arc`, and `will-change: transform` on inner SVG `<g class="needle-group">` caused extra SVG layerization churn.
   - Missing CSS paint/layout containment (`contain: layout style paint`) allowed a single animating gauge or spectrum canvas to invalidate sibling panels.

2. **Now Playing Dashboard — 384 `fillRect` Calls & 384 `fillStyle` Switches Per Frame (`~63,360` fillRect/s at 165 Hz)**:
   - `Analyzer` in `frontend/src/Analyzer.tsx` was not `React.memo`ized, redrew all 384 unlit background segments from scratch every frame, switched `ctx.fillStyle` up to 384 times per frame, and did not guard `ResizeObserver` against redundant backing-store reallocations.
   - `Player` in `frontend/src/Player.tsx` ran a 500 ms `setInterval(() => setNow(performance.now()), 500)` directly in the `Player` component, re-rendering `Player`, `Analyzer`, `StereoMeters`, and playback buttons twice per second.

3. **React Rendering Coupling & Live Loopback Transport**:
   - `App` in `frontend/src/main.tsx` unconditionally updated `availableGpus`, `availableNics`, `availableMediaSessions`, `liveMedia`, and `liveMediaAnchoredAt` with new object/array references on every 1 Hz poll, and passed an inline `liveMedia={{ ..., onControl: (action) => ... }}` literal — completely defeating `memo(Player)`.
   - `App` kept pushing 1 Hz `history` and `latestSample` React state updates into the hidden off-screen `<Performance>` slide even while Now Playing (`page === 1`) was active.
   - The 1 Hz live poller lacked an in-flight guard against overlapping requests.
   - `LocalDiagnosticPreviewHost.cs` allocated an intermediate `string`, interpolated `string`, and `byte[]` on every 25 Hz SSE audio frame.

---

## 3. Before & After Performance Measurements

### Fixture Mode (`1280×800` @ 2x DPR, 4,000 ms window)

| Metric | Baseline `7ce3003` (`classic` + `vintage`) | Before `1295cdf` (`defi` + `vintage`) | **After Phase 6.6 (`defi` + `vintage`)** | Improvement vs Before | Improvement vs Baseline |
| --- | --- | --- | --- | --- | --- |
| **Performance — FPS / Median / P95** | 164.3 / 6.1 ms / 6.2 ms | 165.0 / 6.1 ms / 6.2 ms | **164.8 / 6.1 ms / 6.2 ms** | 0 dropped / 0 long tasks | 0 dropped / 0 long tasks |
| **Performance — Layout Time (`layoutMs`)** | 31.2 ms | 40.9 ms | **12.1 ms** | **-70.4%** | **-61.2%** |
| **Performance — Style Recalc (`recalcStyleMs`)** | 25.7 ms | 26.3 ms | **10.8 ms** | **-58.9%** | **-58.0%** |
| **Performance — Total Main Thread (`taskMs`)** | 333.9 ms | 415.0 ms | **232.6 ms** | **-44.0%** | **-30.3%** |
| **Performance — JS Execution (`scriptMs`)** | 42.6 ms | 46.8 ms | **36.2 ms** | **-22.6%** | **-15.0%** |
| **Performance — Layout Count** | 167 | 229 | **138** | **-39.7%** | **-17.4%** |
| **Performance — DOM Nodes** | 2,042 | 2,412 | **1,884** | **-21.9%** | **-7.7%** |
| **Now Playing — FPS / Median / P95** | 165.1 / 6.1 ms / 6.2 ms | 165.2 / 6.1 ms / 6.2 ms | **165.0 / 6.1 ms / 6.2 ms** | 0 dropped / 0 long tasks | 0 dropped / 0 long tasks |
| **Now Playing — Portrait (`390×844`) `taskMs` / `scriptMs`** | — | — | **195.0 ms / 50.3 ms** | 0 dropped / 0 long tasks | — |

### Live Mode (`Pulsar.Desktop --live-preview`, Real Hardware + GSMTC + 24 Hz WASAPI SSE, 4,000 ms window)

| Dashboard & Viewport | FPS | Median / P95 / Max | Dropped (>20 ms) / Long Tasks | `scriptMs` | `layoutMs` (`layoutCount`) | `recalcStyleMs` (`recalcStyleCount`) | `taskMs` | JS Heap |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **Performance — Landscape (`1280×800`)** | **165.0** | 6.1 / 6.2 / 6.4 ms | **0 / 0** | **37.8 ms** | **17.1 ms** (169) | **13.9 ms** (172) | **255.9 ms** | 4.92 MiB |
| **Performance — Portrait (`390×844`)** | **165.0** | 6.1 / 6.2 / 6.3 ms | **0 / 0** | **32.7 ms** | **13.2 ms** (154) | **11.0 ms** (159) | **222.4 ms** | 6.91 MiB |
| **Now Playing — Landscape (`1280×800`)** | **165.2** | 6.1 / 6.2 / 6.4 ms | **0 / 0** | **17.7 ms** | **0.0 ms** (**0**) | **0.0 ms** (**0**) | **129.4 ms** | 4.70 MiB |
| **Now Playing — Portrait (`390×844`)** | **165.0** | 6.1 / 6.2 / 6.3 ms | **0 / 0** | **18.8 ms** | **0.0 ms** (**0**) | **0.0 ms** (**0**) | **143.7 ms** | 6.65 MiB |

### Backend & Transport Resource Consumption (Live Mode)

- **Audio SSE stream (`/api/diagnostic/audio`)**: **24.0 Hz**, **378 bytes/frame** (~9.1 KB/s), bounded 1-slot `DropOldest` channel, zero per-frame string/byte[] heap allocations via reusable `ArrayBufferWriter<byte>` + `Utf8JsonWriter`.
- **`Pulsar.Desktop` host CPU**: **0.34%** mean CPU across all cores.
- **`Pulsar.Desktop` private memory**: **113.9 MiB** (at **96.7%** system RAM utilization).

---

## 4. Summary of Optimizations Implemented

### React Rendering Architecture (`main.tsx`, `Player.tsx`, `Performance.tsx`)
- Added shallow/structural equality guards before updating device lists, selected IDs, host metadata, and `MediaData` so unchanged 1 Hz polls preserve object identity.
- Memoized `controlLiveMedia` (`useCallback` + context ref) and `liveMediaProp` (`useMemo`) so `<Player>` never re-renders on hardware-only updates.
- Buffered live telemetry in refs while Now Playing (`page === 1`) is active and flushed immediately on returning to Performance (`page === 0`), suspending hidden Performance renders.
- Extracted `PlaybackTimeline` (`React.memo`) inside `Player.tsx` so the 500 ms clock tick updates only `<progress>` and timestamps without re-rendering `Player`, `Analyzer`, or `StereoMeters`.
- Wrapped `Dial`, `Scope`, `Analyzer`, and `StereoMeters` in `React.memo` and memoized `themeTokens(...)`.

### Canvas, SVG & CSS Optimizations (`Analyzer.tsx`, `StereoMeters.tsx`, `Performance.tsx`, `style.css`, `themes.css`)
- **Analyzer Canvas**: Pre-rendered the static 24×16 unlit segment grid once per resize/style change onto an offscreen canvas and blitted via a single `drawImage`; pre-allocated `Int8Array(24)` buffers; batched lit segments by color (≤4 `fillStyle` switches per frame instead of 384); capped backing DPR at `2`; guarded `ResizeObserver` against redundant reallocations.
- **Performance SVG Dials**: Replaced per-frame `style.strokeDasharray` mutations with static `strokeDasharray="100 100"` + quantized `stroke-dashoffset` attribute updates; skipped `textContent` writes when the rounded integer did not change; quantized needle transform updates (`0.1°` threshold).
- **Stereo VU Meters**: Added `0.05°` angle threshold to avoid redundant SVG attribute writes during silence/settled states.
- **CSS Containment & Visual Effects**: Removed residual `filter: drop-shadow(...)` from `.brand svg` and `.arc`, removed `will-change: transform` from inner SVG `.needle-group`, replaced expensive repeating diagonal/linear gradients with clean static gradients preserving the automotive appearance, and added `contain: layout style paint` to `.instrument`.

### Live Diagnostic Transport (`main.tsx`, `LocalDiagnosticPreviewHost.cs`)
- Added an in-flight request guard to the 1 Hz `/api/diagnostic/telemetry` poller so slow polls can never overlap.
- Reused a per-subscriber `ArrayBufferWriter<byte>` and `Utf8JsonWriter` in `/api/diagnostic/audio` to eliminate per-frame string and byte-array allocations at 25 Hz.
- Preserved loopback-only binding, `X-Pulsar-Preview-Token` authentication, and the production SignalR architecture unchanged.

---

## 5. Verification Results

- `.\scripts\verify.ps1`:
  - `.NET 10` Release build (`Pulsar.Core`, `Pulsar.Server`, `Pulsar.Desktop`, `Pulsar.Tests`): **0 warnings, 0 errors**.
  - Backend xUnit test suite: **81 / 81 passed**.
  - Frontend `npm ci`, `eslint src`, `tsc --noEmit`, `vite build`, `vitest run`: **20 / 20 passed**.
- Zero runtime console/page exceptions across all fixture and live benchmarks.

---

## 6. Remaining Limitations

- On a 165 Hz display, `Dial` transitions (~340 ms once per 1 Hz telemetry update) still animate SVG `transform` and `stroke-dashoffset` at display refresh rate, contributing ~12–17 ms of SVG layout/recalc over 4 s (~0.4% of a single core). This is already 61% faster than the `7ce3003` baseline and produces 0 dropped frames and 0 long tasks.
- Live mode measurements were collected while the reference laptop was at 96.7% physical RAM utilization; foreground applications competing heavily for GPU or system RAM can still affect OS-level compositor scheduling independently of Pulsar.

---

## 7. Manual Testing Startup Instructions

1. **Live PC Telemetry + Media + Audio (Loopback Diagnostic Preview)**:
   ```powershell
   dotnet run --project backend\Pulsar.Desktop\Pulsar.Desktop.csproj -c Release -- --live-preview
   ```
   Open the printed `http://127.0.0.1:48722/#live-preview=<token>` URL in Microsoft Edge or Chrome. Play music in Spotify/YouTube Music/Chrome, test both **Performance** (`Defi Blue & White`) and **Now Playing** (`Vintage VFD`), swipe between screens, switch themes, and resize between landscape and portrait.

2. **Fixture Preview (Development / Isolated UI Check)**:
   ```powershell
   npm --prefix frontend run preview -- --host 127.0.0.1 --port 4173
   ```
   Open `http://127.0.0.1:4173/`.
