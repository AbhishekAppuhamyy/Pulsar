# Premium UI Refresh & Defi Gauge Style

This visual refinement pass upgrades Pulsar's Performance and Now Playing dashboards with an Apple StandBy-inspired automotive aesthetic—calmer spacing, layered glass surfaces, specular edge highlights, refined typography, smoother cubic-bezier motion, and a new **Defi Gauge** style—while preserving 100% of existing hardware telemetry, Phase 4.1 ASUS ATKACPI CPU temperature monitoring, Phase 5 Windows GSMTC media controls, Phase 6 WASAPI FFT & stereo dBFS metering, and Phase 3 security architecture.

## Design goals

- **Visual calm and depth**: layered ambient radial backdrop (`#102647` → `#030914`), sculpted rounded instrument decks (`22px` radius, hairline top specular highlights, deep soft elevation shadows), and frosted glass navigation/status chips (`backdrop-filter: blur`).
- **Stronger typographic hierarchy**: gradient-sheen display titles, high-contrast tabular monospace readouts, pill-framed status badges (`Live PC telemetry` / `Fixture data`), and a frosted host status card (`LAPTOP-VK4BQD08` · `Connected`).
- **Tactile controls & refined motion**: segmented glass navigation pill, smooth cubic-bezier gauge needle/arc easing (`[0.22, 1, 0.36, 1]`, `380 ms`), hover/press micro-feedback (`scale(0.96)`), and full `prefers-reduced-motion` / manual reduced-motion compliance.

## New Performance style · Defi Gauge (`defi`)

Added to [themes.ts](../frontend/src/themes.ts), [Performance.tsx](../frontend/src/Performance.tsx), [AppearanceSettings.tsx](../frontend/src/AppearanceSettings.tsx), and [themes.css](../frontend/src/themes.css):

- **Porcelain white inner dial face** (`radialGradient` `#FFFFFF` → `#F1F6FD` → `#D7E5F7`) set inside a dark anodized metallic outer housing (`#0B1322` / `#24395C`).
- **Signature Defi sapphire-blue illumination** (`#0B66FF` outer accent ring with adjustable glow intensity + `#2F89FF` inner trim ring).
- **High-contrast blue tick & numeral emphasis**: deep sapphire major ticks (`#08398A`), vivid blue midpoint ticks (`#1B5FD1`), bold deep-navy graduations (`#0B2D66`), and crisp amber/crimson caution & critical warning zones.
- **Refined pointer & glass lens glare**: sculpted rich-blue needle with dark-blue edge shadow, metallic dark-blue spindle hub with white center pin, and a subtle curved sapphire lens reflection (`lens-glare`).
- **Cohesive RAM & telemetry scopes**: angled blue-gradient segmented RAM bars and matching ice-blue/white dual-trace history plots.

## Refinements across existing themes

| Theme | Key refinements |
| --- | --- |
| **Classic Pulsar** | Radial sapphire depth in the dial hood, subtle glass gradient on Physical Memory and scope cards, pill-framed temperature readout, rounded RAM micro-segments. |
| **JDM Racing** | Warmer amber digital odometer contrast, brushed silver-gradient raked RAM segments, cleaner outer bezel framing. |
| **Sport Chrono** | Refined champagne-silver concentric face contrast, crisp serif graduations, dark warning-state odometer flip, tighter needle shadow. |
| **M Digital** | Motorsport tri-accent left edge on Physical Memory (cyan/blue/crimson), bold italic telemetry numerals, glowing angular load track. |
| **Formula Racing** | High-contrast pit-wall segmented load strips inside rounded sculpted deck housing with crisp oversized numerals. |
| **Cyberpunk** | Cleaner violet-neon faceted hull framing with balanced cyan-to-magenta gradient rim and restrained optical glow. |
| **Vintage VFD** | Recessed dark phosphor glass well (`14px` radius, inner depth shadow), rounded pill status badge, smooth 6 px pill progress bar, tactile transport keys. |
| **Amber Stereo** | Warm champagne-gold scanlined lettering, double-bordered recessed analyzer well, rounded amber transport rail. |
| **Winamp Classic** | Preserved authentic retro studio bevels with cleaner title bar framing and crisp tactile buttons. |
| **Alpine Stereo** | Angled cyan-blue display aperture with lime peak caps and sculpted sport transport keys. |
| **Analog Hi-Fi** | Recessed illuminated glass meter wells (`12px` radius, subtle inner shadow), crisp `dBFS` scale for live WASAPI RMS metering, refined serif amplifier typography. |

## Motion, UX & settings upgrades

- **Settings dialog**: frosted glass modal (`backdrop-filter: blur(26px)`), 12 px rounded preset preview cards (now displaying all **7 Performance styles** including the white-and-blue **Defi Gauge** preview and all **5 Music styles**) with hover lift and glowing active border.
- **Navigation & pager**: floating glass segmented tabs in the header and smooth expanding pill pager dots in the footer.
- **Reduced motion**: `[data-reduced='true']` disables CSS transitions and gauge tweening cleanly.

## Verification results

- **Full `.\scripts\verify.ps1`**:
  - Locked NuGet restore & all 4 `.NET 10` Release builds (`-warnaserror`): **0 warnings, 0 errors**.
  - **xUnit**: **81 / 81 passed**.
  - **Frontend**: `npm ci`, ESLint, strict `tsc --noEmit`, Vite production build (`39.54 kB` CSS / `9.51 kB` gzip; `402.00 kB` JS / `128.38 kB` gzip), and **20 / 20 Vitest tests** passed (including the new **Defi Gauge** render test in [Performance.test.tsx](../frontend/src/Performance.test.tsx) and all 7 Performance presets verified with real V1 hardware telemetry payloads in [protocol.test.tsx](../frontend/src/transport/protocol.test.tsx)).
- **Browser screenshot verification**: verified rendered build in headless Edge (`docs/ui-refresh/`).

## Launch instructions

```powershell
# Live graphical dashboard (real CPU/temp, multi-GPU, RAM, Wi-Fi, Windows GSMTC media, WASAPI FFT & stereo)
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
dotnet run --project backend/Pulsar.Desktop -c Release -- --live-preview

# Open Settings (gear icon) -> Appearance -> Performance style -> "Defi Gauge"

# Separate fixture preview (simulated data only)
npm.cmd --prefix frontend run preview -- --host 127.0.0.1 --port 4173 --strictPort
```

## Remaining polish opportunities

- Native Android edge-to-edge system bar blending and haptic feedback on transport taps during Phase 8 Android packaging.
- Optional ambient theme tinting of the outer backdrop to subtly echo the currently active Performance or Music preset.
