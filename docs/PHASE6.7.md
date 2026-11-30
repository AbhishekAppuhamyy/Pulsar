# Phase 6.7 — Smooth Instrument Animation

## 1. Objective & Design

Phase 6.7 upgrades motion quality across both dashboards while preserving the approved realistic automotive UI, all existing presets, all Phase 6.6 performance optimizations, and all live Windows hardware/media/audio integrations:

- **Performance dashboard**: Continuous floating-point mechanical needle & RAM damping (`alpha = 1 - exp(-dt / tau)`).
- **Music dashboard**: Persistent `Float32Array` attack/release spectrum interpolation with partial top-segment illumination and smooth time-based peak decay.
- **Analog Hi-Fi stereo meters**: Independent asymmetric left/right channel attack/release damping.

No backend sampling rates were changed (hardware telemetry remains ~1 Hz, WASAPI loopback spectrum remains ~25 Hz).

---

## 2. Animation Architecture & Time Constants

### Performance Dashboard (`frontend/src/Performance.tsx`)
- Replaced finite per-update `motion` tweens (`animate()`) with a persistent floating-point `requestAnimationFrame` exponential damping loop:
  ```ts
  alpha = 1 - Math.exp(-dt / smoothingMs)
  displayValue += (targetValue - displayValue) * alpha
  ```
- **Time constants**:
  - CPU needle & utilization arc: **220 ms**
  - GPU needle & utilization arc: **220 ms**
  - Physical RAM 40-segment bar (`MemoryBar`): **250 ms**
- **Behavior guarantees**:
  - Incoming 1 Hz telemetry updates write only `targetRef.current` and wake the rAF loop if idle; they never cancel or restart an active animation loop.
  - Theme changes never reset `displayedRef.current`.
  - Removed the `0 → 100 → value` startup overshoot sweep and removed angle/offset quantization so needle motion has full floating-point sub-degree smoothness with zero overshoot and zero oscillation.
  - Integer-change guard is kept only on `number.current.textContent` so numeric readouts remain crisp without redundant SVG text reflows.
  - Loops automatically settle and stop at `|target - display| < 0.005` (zero idle CPU), snap immediately under Reduced Motion or unavailable sensors, and clean up cleanly on unmount.
  - Removing `motion` from `Performance.tsx` also reduced the production JS bundle by **~60 kB** (`407.12 kB` → `347.48 kB`).

### Music Dashboard Spectrum (`frontend/src/spectrum.ts`, `frontend/src/Analyzer.tsx`)
- Replaced integer per-frame buffers (`Int8Array`) and 80 ms stepped peak drops with persistent **`Float32Array(24)`** animation state (`targets`, `levels`, `peaks`) + `Float64Array(24)` (`holdUntil`) preserved across theme changes.
- **Time constants**:
  - Attack: **40 ms** (`target > display`)
  - Release: **180 ms** (`target <= display`)
  - Peak hold: **220 ms**
  - Peak decay: continuous time-based linear glide (**0.85** full-scale/sec)
- **Visual smoothness**:
  - Persistent display-rate rAF loop; incoming ~25 Hz frames update `bank.targets` in-place without restarting the loop.
  - Full lit segments remain batched by color (≤3 `fillStyle` switches) over the cached offscreen unlit grid, plus **partial top-segment illumination** (`globalAlpha = frac`) and continuous floating-point peak-cap Y-coordinates to eliminate 1/16th visual stair-stepping while preserving the segmented VFD/LED look.

### Analog Hi-Fi Stereo Meters (`frontend/src/StereoMeters.tsx`)
- Independent `Float32Array(2)` L/R channel state with asymmetric attack/release:
  - Attack: **70 ms**
  - Release: **300 ms**
- Removed `0.05°` quantization so needles glide smoothly with full floating-point precision and return smoothly to `-48°` during silence.

---

## 3. Consecutive-Frame Motion & Live SSE Verification

Measured in headless Microsoft Edge (`1280×800` @ 2x DPR, 165 Hz display) against both Fixture mode and Live `Pulsar.Desktop --live-preview`:

| Check | Mode | Result |
| --- | --- | --- |
| **Performance CPU needle (2.5 s trace)** | Fixture | `366 / 392` moving frames · `minStep: 0.0014°` · `medianStep: 0.0244°` · `maxStep: 0.5494°` |
| **Performance CPU needle (2.5 s trace)** | Live | `412 / 413` moving frames · `minStep: 0.0103°` · `medianStep: 0.1713°` · `maxStep: 1.6853°` (smooth monotonic glide: `306.23° → 306.40° → 306.56° → 306.73° → 306.88° → 307.03° → 307.18° → 307.33°`) |
| **Now Playing spectrum (1.5 s trace)** | Fixture | `87` distinct interpolated canvas frames (continuous interpolation between 25 Hz updates) |
| **Analog Hi-Fi stereo VU (1.5 s trace)** | Fixture / Live | `232/233` moving frames (`maxStep: 2.45° L / 1.35° R`) · Live: `248/249` (`maxStep: 1.02° L / 1.01° R`) |
| **Live SSE `/api/diagnostic/audio` (3 s)** | Live | `72` intervals (~24–25 Hz) · `mean: 39.5 ms` · `median: 45.4 ms` · `p95: 47.8 ms` · `max: 49.8 ms` (zero stalls) |
| **Frame-rate independence (60 Hz vs 165 Hz)** | Unit test | Verified in `src/spectrum.test.ts` (`toBeCloseTo(..., 4)`) |

---

## 4. Verification Results

- `.\scripts\verify.ps1`:
  - `.NET 10` Release build (`Pulsar.Core`, `Pulsar.Server`, `Pulsar.Desktop`, `Pulsar.Tests`): **0 warnings, 0 errors**.
  - Backend xUnit: **81 / 81 passed**.
  - Frontend ESLint, `tsc --noEmit`, Vite build, Vitest: **22 / 22 passed** (including 2 new `Float32Array` `SpectrumBank` tests).

---

## 5. Manual Testing Startup Instructions

1. **Live PC Telemetry + Media + Audio**:
   ```powershell
   dotnet run --project backend\Pulsar.Desktop\Pulsar.Desktop.csproj -c Release -- --live-preview
   ```
   Open the printed `http://127.0.0.1:48722/#live-preview=<token>` URL in Edge or Chrome.
2. **Fixture Preview**:
   ```powershell
   npm --prefix frontend run preview -- --host 127.0.0.1 --port 4173
   ```
   Open `http://127.0.0.1:4173/`.
