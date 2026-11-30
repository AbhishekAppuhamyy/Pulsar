# Phase 6.5 — Realistic Automotive Instrument Redesign (Prototypes)

## Scope & Approval Checkpoint

Phase 6.5 shifts Pulsar's visual direction away from glassmorphic/iOS styling (`36ec862`) to **photorealistic automotive skeuomorphism** while resolving the rendering performance regression and preserving strict 60+ FPS operation.

Per the approval workflow, this milestone delivers:

1. **Performance Regression Fix**: Removal of all `backdrop-filter: blur(...)` layers and animated `filter: drop-shadow(...)` passes.
2. **4-Layer 2.5D Rendering Architecture**: Static hardware housings and dial faces separated from GPU-composited dynamic needles and lightweight static lens reflections.
3. **Two High-Craft Automotive Prototypes** (portrait and landscape verified):
   - **Prototype 1 — Defi Blue & White** (`defi`, Performance dashboard)
   - **Prototype 2 — Vintage VFD** (`vintage`, Now Playing automotive stereo deck)
4. **Full Compatibility**: All other existing Performance (`classic`, `jdm`, `chrono`, `digital`, `formula`, `cyber`) and Now Playing (`amber`, `winamp`, `alpine`, `analog`) themes, live hardware telemetry, ASUS `ATKACPI` CPU temperature, Windows GSMTC playback controls, and WASAPI loopback FFT/stereo meters remain intact.

Applying the realistic automotive design language to the remaining themes and starting Phase 7 remain gated on user approval of these two prototypes.

---

## Performance Regression Root Cause & Fix

### Root Cause (from commit `36ec862`)

- `backdrop-filter: blur(12px–26px)` on top-level chrome (`nav`, `.badge`, `.host`, `dialog`) forced continuous compositor backdrop readbacks whenever SVG dials or the 25 Hz audio spectrum canvas updated underneath.
- CSS `filter: drop-shadow(...)` on animated SVG paths (`.arc`, `.pointer`) and live `<canvas>` forced per-frame filter re-rasterization.
- Multi-layer box-shadows and transitions on top-level `.performance` and `.media-grid` containers increased paint cost on layout/state updates.

### Fix Applied

- Removed **all** `backdrop-filter` rules (`0` computed blurred elements across both dashboards).
- Removed **all** `filter: drop-shadow(...)` rules from animated SVG arcs, needles, bezels, and live spectrum canvases.
- Isolated moving needle geometry inside `<g className="needle-group">` with `will-change: transform`, animating only SVG `transform="rotate(...)"` via `motion/react` `animate()`.
- Replaced translucent chrome with matte-black automotive cockpit hardware (brushed dark metal switches and recessed bezels using static CSS linear gradients).

### Measured Rendering Performance

Measured in headless Microsoft Edge (120 `requestAnimationFrame` samples per dashboard on the reference ASUS ROG Strix `LAPTOP-VK4BQD08`, Windows 11 x64, 165 Hz display, `2x` DPR):

| Prototype | Computed `backdrop-filter` Elements | Mean Frame Time | P95 Frame Time | Max Frame Time | Effective FPS | Runtime Errors |
| --- | --- | --- | --- | --- | --- | --- |
| **Defi Blue & White** (`844×390` @ 2x) | `0` | **6.02 ms** | **6.20 ms** | **6.30 ms** | **166.1 FPS** | `0` |
| **Vintage VFD** (`844×390` @ 2x) | `0` | **6.01 ms** | **6.20 ms** | **6.20 ms** | **166.3 FPS** | `0` |

Both prototypes lock smoothly to the display refresh ceiling with zero frame drops and well over 2.5× headroom below the 16.67 ms (60 FPS) budget.

---

## 4-Layer 2.5D Instrument Architecture

| Layer | Responsibility | Implementation |
| --- | --- | --- |
| **Layer 1 — Static Housing & Materials** | Matte-black cockpit binnacle, static diagonal carbon-fiber weave, brushed dark-titanium DIN faceplate | Static CSS gradients (`themes.css`) — zero per-frame repaints |
| **Layer 2 — Static Instrument Face & Bezel** | Machined aluminum bezel gradient, recessed porcelain white Defi dial face, blue luminous perimeter ring, dark-blue scale graduations, recessed dark-glass VFD aperture | Static SVG `<defs>` gradients and recessed borders |
| **Layer 3 — Dynamic Mechanical & Digital Readouts** | Deep-blue illuminated mechanical needle + cobalt highlight spine (`needle-group`), 3D central hub, recessed dark-blue LCD readout, temperature LCD, 24-band VFD spectrum canvas | Transform-only SVG rotation (`will-change: transform`), one-time restrained ignition startup sweep (`0 → 100 → value`, disabled when Reduced Motion is active), and direct 2D canvas draw |
| **Layer 4 — Static Lens Glare & Physical Hardware Controls** | Subtle static sapphire top-arc glass reflection above the Defi needle; sculpted physical `PREV` / `PLAY-PAUSE` / `NEXT` deck buttons with cyan LED rim and `translateY(1px)` press depression | Static non-interactive SVG `<path className="lens-glare">` (`pointer-events: none`) and hardware button bevels |

---

## Prototype Screenshots (Portrait & Landscape)

All 4 viewports verified with **zero horizontal or vertical overflow** (`scrollWidth === viewportWidth`, `scrollHeight === viewportHeight`):

### Prototype 1 — Defi Blue & White (Performance)

- Landscape (`844×390` @ 2x, exact fit `844×390`): [defi-landscape.png](phase6.5/defi-landscape.png)
- Portrait (`390×844` @ 2x, exact fit `390×844`): [defi-portrait.png](phase6.5/defi-portrait.png)

### Prototype 2 — Vintage VFD (Now Playing)

- Landscape (`844×390` @ 2x, exact fit `844×390`): [vintage-landscape.png](phase6.5/vintage-landscape.png)
- Portrait (`390×844` @ 2x, exact fit `390×844`): [vintage-portrait.png](phase6.5/vintage-portrait.png)

---

## Verification

- `frontend`: `npm run lint` (ESLint), `npm run typecheck` (`tsc --noEmit`), `vite build`, `vitest run` (20 / 20 tests passing).
- Full repository check: `.\scripts\verify.ps1` (all `.NET 10` builds, 81 / 81 xUnit tests, and 20 / 20 Vitest tests).
- Next step: Await user approval of **Defi Blue & White** and **Vintage VFD** before extending the realistic automotive instrument design language to remaining themes or proceeding to Phase 7.
